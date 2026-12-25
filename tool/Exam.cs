using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mindsea;

/// <summary>
/// exam: how strong a loadout is in anybody's hands, and what a person gains by learning it. Plays it with keys that never
/// change, with a fixed beat, with one or two simple rules found by trying, and with the way of playing in play.txt.
/// Everything is chosen against the sparring kits and then measured against others.
/// </summary>
static partial class Card
{
    public const string PlayName = "play.txt", Drafts = "练习", Scores = "成绩.txt";
    const int Look = 12;                                    // ticks between two looks at the fight
    static readonly string[] Ways = { "后退", "上前", "去灵脉", "横移" };

    /// <summary>Does something while a gauge is on one side, and stops only past the second limit.</summary>
    sealed record Toggle(string Do, string Gauge, float On, float Off, bool Below)
    {
        public bool Next(float x, bool on) => Below ? x < (on ? Off : On) : x > (on ? Off : On);
        static string Show(string gauge, float x, bool below) => gauge.StartsWith("敌剑出手") || gauge.StartsWith("来剑") ? (below ? "没" : "") + gauge : $"{gauge}{(below ? "小于" : "大于")}{x:0.#}";
        public override string ToString() => $"{Show(Gauge, On, Below)}就{Do}" + (On == Off ? "" : $"，到{Off:0.#}才停");
    }

    /// <summary>A way of playing. The keys and the way to go hold unless a toggle or a beat says otherwise.</summary>
    sealed record Style(bool Left, bool Right, string Go, Toggle[] Rules, string Beat = null, int Period = 0, int Down = 0, Script Script = null)
    {
        public override string ToString()
        {
            if (Script != null) return "";
            var keys = new List<string>();
            foreach (var (on, name) in new[] { (Left, "左键"), (Right, "右键") })
                if (Beat != name && !Rules.Any(r => r.Do == "按" + name) && on) keys.Add("按住" + name);
            if (Beat != null) keys.Add($"{Beat}每 {Period / 60.0:0.#} 秒按 {Down / 60.0:0.#} 秒");
            if (Go != null) keys.Add("一直" + Go);
            keys.AddRange(Rules.Select(r => r.ToString()));
            return keys.Count == 0 ? "什么都不按" : string.Join("；", keys);
        }
    }

    /// <summary>play.txt: when to press which key and where to go, in the words of the card.</summary>
    sealed class Script
    {
        readonly List<Func<Bout, bool>[]> left = new(), right = new();
        readonly List<(Func<Bout, bool>[] When, string Go)> go = new();

        public Script(string file)
        {
            string how = $"{Path.GetFileName(file)} 每行写一条，例如\n        左键：灵力大于40\n        左键：左键按着且灵力大于15\n        走位：灵力小于30；后退\n        同一个键写几行，有一行成立就按；走位从上往下，用第一条成立的";
            foreach (string line in File.ReadAllLines(file).Select(l => l.Split('#')[0].Trim()).Where(l => l != ""))
            {
                Match m = Regex.Match(line, "^(左键|右键|走位)[：:](.+)$");
                if (!m.Success) throw new Stop($"看不懂“{line}”。{how}");
                string[] parts = m.Groups[2].Value.Split('；', ';').Select(x => x.Trim()).ToArray();
                var when = parts[0].Split('且').Select(x => Condition(x.Trim())).ToArray();
                if (m.Groups[1].Value != "走位") { if (parts.Length != 1) throw new Stop($"“{line}”只写什么时候按。{how}"); (m.Groups[1].Value == "左键" ? left : right).Add(when); }
                else if (parts.Length == 2 && Ways.Contains(parts[1])) go.Add((when, parts[1]));
                else throw new Stop($"“{line}”要写成“走位：什么时候；去哪”，去哪可以写 {string.Join(" ", Ways)}。{how}");
            }
            if (left.Count + right.Count + go.Count == 0) throw new Stop($"{Path.GetFileName(file)} 是空的。{how}");
        }

        public (bool, bool, string) Decide(Bout b)
        {
            bool l = left.Any(r => r.All(c => c(b))), r = right.Any(x => x.All(c => c(b)));
            return (l, r, go.FirstOrDefault(g => g.When.All(c => c(b))).Go);
        }
    }

    static float Measure(Bout b, string gauge) => gauge switch
    {
        "敌剑出手" => b.FoeStrikes ? 1 : 0,
        "来剑" => b.W.Echo[b.Side].Valid ? 1 : 0,
        _ => Gauges[gauge].Read(b.W, b.Side, b.Blade),
    };

    readonly record struct Fought(double Won, double Vein, double Dry, double Seconds, double Hurt, double Hit, double Lost);

    /// <summary>
    /// A quarter of a second passes before a decision reaches the keys. As in the game a press of the left key lasts at least 0.8 s,
    /// one of the right key only if it was a tap, and a new press of the right key is always felt as new.
    /// </summary>
    static Fought Fight(Bout b, Style style)
    {
        var on = new bool[style.Rules.Length];
        var coming = new Queue<(int At, bool L, bool R, string Go)>();
        (bool l, bool r, string go) = (false, false, null);
        int leftFrom = -Act, rightFrom = -Act, rightUntil = 0, dry = 0;
        const int Tapped = 15;
        while (!b.W.Finished)
        {
            int t = b.W.Tick;
            if (t % Look == 0)
            {
                bool wantLeft = style.Left, wantRight = style.Right;
                string where = style.Go;
                if (style.Script != null) (wantLeft, wantRight, where) = style.Script.Decide(b);
                if (style.Beat == "左键") wantLeft = t % style.Period < style.Down;
                if (style.Beat == "右键") wantRight = t % style.Period < style.Down;
                for (int i = 0; i < on.Length; i++)
                {
                    Toggle rule = style.Rules[i];
                    on[i] = rule.Next(Measure(b, rule.Gauge), on[i]);
                    if (rule.Do == "按左键") wantLeft = on[i];
                    else if (rule.Do == "按右键") wantRight = on[i];
                    else if (on[i]) where = rule.Do;
                }
                (b.LeftWanted, b.RightWanted) = (wantLeft, wantRight);
                coming.Enqueue((t + React, wantLeft, wantRight, where));
            }
            if (coming.Count > 0 && coming.Peek().At <= t)
            {
                var next = coming.Dequeue();
                if (next.L && !l) leftFrom = t;
                bool anew = next.R && !r && t < rightUntil;
                if (next.R && !r) rightFrom = anew ? t + 1 : t;
                if (!next.R && r) rightUntil = t - rightFrom <= Tapped ? rightFrom + Act : t;
                if (anew) rightUntil = t;
                (l, r, go) = (next.L, next.R, next.Go);
            }
            b.Drive(l || t < leftFrom + Act, r && t >= rightFrom || !r && t < rightUntil, go);
            if (b.W.Qi[b.Side] < .1f * b.W.Laws.Qi) dry++;
        }
        bool byVein = b.W.VeinHeld[0] >= b.W.Laws.VeinTicks || b.W.VeinHeld[1] >= b.W.Laws.VeinTicks;
        return new Fought(b.Won, byVein && b.Won == 1 ? 1 : 0, (double)dry / b.W.Tick, b.W.Tick / 60.0, 100 - b.W.HP[b.Side], 100 - b.W.HP[1 - b.Side], byVein && b.Won == 0 ? 1 : 0);
    }

    static readonly Rule Nothing = new(_ => false, "不按", "按左键", "", null, 1, 0, "没区别");
    static Style Still(bool l, bool r, string go) => new(l, r, go, Array.Empty<Toggle>());

    /// <summary>Tries all styles in a few fights and the better ones in more, always the same fights for all that are left.</summary>
    static List<(Style Style, double Won)> Pick(string kit, List<string> foes, IEnumerable<Style> styles, int first)
    {
        var left = styles.Select(s => (Style: s, Won: 0.0)).ToList();
        int from = first;
        foreach (var (rounds, keep) in new[] { (1, 120), (4, 24), (12, 6) })
        {
            if (left.Count <= keep && rounds < 12) continue;
            var hall = new Hall(kit, foes, rounds, from);
            from += 10000;
            var jobs = (from s in Enumerable.Range(0, left.Count) from i in hall.All select (s, i)).ToArray();
            var styles_ = left;
            double[] won = Engine.Map(jobs, j => Fight(hall.New(j.i, Nothing), styles_[j.s].Style).Won).ToArray();
            left = left.Select((s, n) => (s.Style, Won: won.Skip(n * hall.All.Length).Take(hall.All.Length).Average())).OrderByDescending(s => s.Won).Take(keep).ToList();
        }
        return left;
    }

    static readonly (string Gauge, float[] Limits)[] Marks =
    {
        ("灵力", new[] { 15f, 30, 50 }), ("敌灵力", new[] { 15f, 30, 60 }), ("剑离敌", new[] { 4f, 7, 11 }), ("剑离身", new[] { 3f, 6, 12 }),
        ("敌剑离身", new[] { 4f, 7, 12 }), ("相距", new[] { 5f, 8, 13 }), ("离灵脉", new[] { 3f, 6, 12 }), ("剑速", new[] { 5f, 11, 18 }),
        ("剑高", new[] { 0f, 3 }), ("敌剑出手", new[] { .5f }), ("来剑", new[] { .5f }),
    };
    static readonly string[] OfFoe = { "敌灵力", "敌剑离身", "敌剑出手", "来剑" };

    static IEnumerable<Toggle> Toggles(IEnumerable<string> deeds)
    {
        foreach (string deed in deeds)
            foreach (var (gauge, limits) in Marks)
                for (int i = 0; i < limits.Length; i++)
                    foreach (bool below in new[] { true, false })
                    {
                        yield return new Toggle(deed, gauge, limits[i], limits[i], below);
                        int next = below ? i + 1 : i - 1;
                        if (next >= 0 && next < limits.Length) yield return new Toggle(deed, gauge, limits[i], limits[next], below);
                    }
    }

    /// <summary>The keys that anything in the loadout listens to.</summary>
    static string[] Heard(string kit)
    {
        string all = string.Join("\n", Directory.GetFiles(kit, "*.mind").Select(File.ReadAllText));
        return new[] { ("左键", "held"), ("右键", "alt") }.Where(k => Touch.Reads(all, k.Item2)).Select(k => k.Item1).ToArray();
    }

    static Style Written(string file) => new(false, false, null, Array.Empty<Toggle>(), Script: new Script(file));

    /// <summary>Every way of playing that was practised, oldest first.</summary>
    static List<(int Number, string File)> Kept(string kit)
    {
        string folder = Path.Combine(kit, Drafts);
        return !Directory.Exists(folder) ? new() : Directory.GetFiles(folder, "*.txt").Select(f => (Number: int.TryParse(Path.GetFileNameWithoutExtension(f), out int n) ? n : 0, File: f))
            .Where(d => d.Number > 0).OrderBy(d => d.Number).ToList();
    }

    /// <summary>Puts play.txt beside the earlier drafts, unless it is one of them. Returns its number.</summary>
    static int Keep(string kit)
    {
        string file = Path.Combine(kit, PlayName), text = File.ReadAllText(file).Trim();
        var kept = Kept(kit);
        int same = kept.FirstOrDefault(d => File.ReadAllText(d.File).Trim() == text).Number;
        if (same > 0) return same;
        int number = kept.Count == 0 ? 1 : kept[^1].Number + 1;
        Directory.CreateDirectory(Path.Combine(kit, Drafts));
        File.Copy(file, Path.Combine(kit, Drafts, number + ".txt"));
        return number;
    }

    /// <summary>The opponents from easy to hard: the sparring kits in three hands, then the optimised ones.</summary>
    static IEnumerable<(string Name, Hall Hall)> Tiers(string kit, List<string> foes, int rounds, int first)
    {
        for (int i = 0; i < Hands.Levels.Length; i++) yield return (Hands.Levels[i], new Hall(kit, foes, rounds, first) { Level = i });
        yield return (Kits.StrongName, new Hall(kit, Kits.Rivals(Kits.StrongName).ToList(), rounds, first));
    }

    /// <summary>What a person does who follows the card to the letter, or null when the card leaves it to them.</summary>
    static double[] ByCard(string kit, Hall hall)
    {
        string file = Path.Combine(kit, FileName);
        if (!File.Exists(file)) return null;
        var card = Read(file);
        if (card.ContainsKey(Open)) return null;
        if (!card.TryGetValue("核对", out string claim)) return Engine.Map(hall.All, i => Fight(hall.New(i, Nothing), Still(card.GetValueOrDefault("平时", "").Contains("按住左键"), false, null)).Won).ToArray();
        Rule rule = Parse(claim);
        return card.GetValueOrDefault("选择", "").StartsWith("没有") ? hall.Always(rule) : hall.Heeding(rule, React);
    }

    public static void Exam(string kit, List<string> foes)
    {
        if (!Hands.Fit(kit)) throw new Stop($"{Kits.Name(kit)} 还不能上场，先用 forge check 看原因");
        string[] keys = Heard(kit);
        bool[] Can(string key) => keys.Contains(key) ? new[] { false, true } : new[] { false };
        var fresh = Kits.Works().Where(d => Unseen.Contains(Kits.Name(d)) && Hands.Fit(d) && Kits.Name(d) != Kits.Name(kit)).ToList();
        if (fresh.Count == 0) throw new Stop("找不到没拿来练的对手，works 里自带的招式至少要留一套");
        Console.WriteLine($"{Kits.Name(kit)} 体检：先和陪练打，挑出每一类最好的打法，再换 {fresh.Count} 套没拿来挑的招式打，只看后面这个成绩。要几分钟");

        var still = Pick(kit, foes, from l in Can("左键") from r in Can("右键") from go in Ways.Prepend(null) select Still(l, r, go), 300000);
        Style plain = still[0].Style;
        var beats = Pick(kit, foes, from s in still.Take(2).Select(s => s.Style) from key in keys from period in new[] { 96, 192, 288, 384 } from part in new[] { 1, 2, 3 }
                                    select s with { Beat = key, Period = period, Down = period * part / 4 }, 340000);
        string[] deeds = keys.Select(k => "按" + k).Concat(Ways).ToArray();
        var ones = Pick(kit, foes, from s in still.Take(2).Select(s => s.Style) from t in Toggles(deeds) select s with { Rules = new[] { t } }, 380000);
        var twos = Pick(kit, foes, from s in ones.Take(2).Select(s => s.Style) from t in Toggles(deeds.Where(d => d != s.Rules[0].Do)) select s with { Rules = s.Rules.Append(t).ToArray() }, 420000);

        var hall = new Hall(kit, fresh, 40, 700000);
        double[] Won(Style s) => Engine.Map(hall.All, i => Fight(hall.New(i, Nothing), s).Won).ToArray();
        var rows = new List<(string Kind, Style Style, double[] Won)>();
        void Add(string kind, Style s) => rows.Add((kind, s, Won(s)));
        Add("什么都不按", Still(false, false, null));
        Add("一直同一种按法", plain);
        if (keys.Length > 0) Add("固定节奏", beats[0].Style);
        Add("只看一个状态", ones[0].Style);
        Add("看两个状态", twos[0].Style);
        if (File.Exists(Path.Combine(kit, PlayName))) Keep(kit);
        var drafts = Kept(kit);
        int chosen = 0;
        if (drafts.Count > 0)
        {
            // Neither the opponents they were practised on nor those that give the final result.
            var judges = Kits.Works().Where(d => Judges.Contains(Kits.Name(d)) && Hands.Fit(d) && Kits.Name(d) != Kits.Name(kit)).ToList();
            var halls = new[] { 1, 2 }.Select(l => new Hall(kit, judges.Count > 0 ? judges : fresh, 40, 600000) { Level = l }).ToArray();
            var tried = drafts.Select(d => (d.Number, d.File, Won: halls.SelectMany(h => Engine.Map(h.All, i => Fight(h.New(i, Nothing), Written(d.File)).Won)).Average())).ToList();
            var top = tried.MaxBy(d => d.Won);
            chosen = top.Number;
            if (drafts.Count > 1) Console.WriteLine($"练习的 {drafts.Count} 稿和另外 {(judges.Count > 0 ? judges.Count : fresh.Count)} 套没练过的对手打：{string.Join("，", tried.Select(d => $"第 {d.Number} 稿赢 {d.Won:P0}"))}。选第 {chosen} 稿");
            if (chosen != drafts[0].Number) Add("你的初稿", Written(drafts[0].File));
            Add("你练好的打法", Written(top.File));
        }
        double[] byCard = ByCard(kit, hall);
        foreach (var (kind, s, won) in rows) Console.WriteLine($"  {kind}：赢 {won.Average():P0}" + (s.Script != null || kind == "什么都不按" ? "" : $"    {s}"));

        if (byCard != null) Console.WriteLine($"  照操作卡打：赢 {byCard.Average():P0}");

        Console.WriteLine("\n结论");
        double[] Of(string kind) => rows.FirstOrDefault(r => r.Kind == kind).Won;
        double[] idle = Of("什么都不按"), fixedKeys = Of("一直同一种按法"), floor = fixedKeys.Average() >= idle.Average() ? fixedKeys : idle;
        double basis = floor.Average();
        Console.WriteLine($"  底子：{(basis >= .65 ? "强" : basis >= .4 ? "中等" : "弱")}。不用临场判断，{(floor == idle ? "什么都不按" : plain.ToString())}就能赢 {basis:P0}" + (idle.Average() > basis - Matters && floor != idle ? "，不按也差不多" : ""));
        bool Better(double[] a, double[] b) => a.Average() > b.Average() + Math.Max(Matters, Doubt(a, b));
        double[] best = floor;
        string level = $"不用练，{(floor == idle ? "放着不按" : "一直同一种按法")}就和会打差不多。{(basis >= .65 ? "适合刚上手的人，或当对手" : "按键还没有带来好处，值得再改改")}";
        if (keys.Length > 0 && Better(Of("固定节奏"), best)) { best = Of("固定节奏"); level = "不用看局面，跟着固定的节奏按就行"; }
        foreach (string kind in new[] { "只看一个状态", "看两个状态", "你练好的打法" })
        {
            double[] won = Of(kind);
            if (won == null || !Better(won, best)) continue;
            best = won;
            Toggle[] rules = rows.First(r => r.Kind == kind).Style.Rules;
            bool foe = rules.Any(r => OfFoe.Contains(r.Gauge));
            level = kind == "你练好的打法" ? "要看好几样东西，比简单规则强，值得慢慢练" : $"{kind}就够了，{(foe ? "要留意对手" : "看的是自己这边或两人的距离，不用猜对手想做什么")}";
        }
        Console.WriteLine($"  怎么才打得好：{level}");
        double gain = best.Average() - basis;
        string card = Path.Combine(kit, FileName);
        if (File.Exists(card) && Read(card).ContainsKey(Open))
            Record(kit, best == floor ? "拿起来就能打，练不练差不多" : gain > .25 ? "很值得练，会打和不会打差别很大" : "练熟了会更好",
                $"没见过的对手 {best.Length} 场：不练赢 {basis * 100:F0}%，会打赢 {best.Average() * 100:F0}%", Open);
        Console.WriteLine($"  值不值得练：{(best == floor ? "练了也不会多赢多少" : $"值得，会打以后从 {basis:P0} 到 {best.Average():P0}{(gain > .25 ? "，差别很大" : "")}")}");
        Style learnt = best == floor ? null : rows.First(r => r.Won == best).Style, unlearnt = rows.First(r => r.Won == floor).Style;
        if (learnt != null)
        {
            Console.WriteLine($"  对手越强，会不会打的差别：{string.Join("；", Tiers(kit, fresh, 20, 800000).Select(t =>
            {
                double Mean(Style s) => Engine.Map(t.Hall.All, i => Fight(t.Hall.New(i, Nothing), s).Won).Average();
                return $"{t.Name} {Mean(unlearnt):P0} 到 {Mean(learnt):P0}";
            }))}");
        }
        if (byCard != null)
        {
            bool left = learnt != null && best.Average() > byCard.Average() + .1 && Better(best, byCard);
            string better = left ? $"。更好的打法赢 {best.Average():P0}：{(learnt.Script != null ? $"你的第 {chosen} 稿" : learnt)}。想想能不能写进卡里" : "";
            Console.WriteLine("  操作卡：" + (byCard.Average() < Hopeless ? Useless(byCard.Average()) : Better(floor, byCard) ? $"照着打赢 {byCard.Average():P0}，还不如不用判断的 {basis:P0}，要改" : $"照着打赢 {byCard.Average():P0}") + better);
        }
        if (Of("你练好的打法") is { } mine)
        {
            if (Of("你的初稿") is not { } first) Console.WriteLine(drafts.Count > 1 ? "  练习前后：后面几稿都没有超过初稿" : "  练习前后：只有一稿，再练几稿才看得出练习值不值");
            else Console.WriteLine($"  练习前后：{first.Average():P0} 到 {mine.Average():P0}，{(Better(mine, first) ? "练习有用，换了对手也管用" : "换了对手看不出进步")}");
            if (best != mine) Console.WriteLine("  你写的打法没有明显超过更简单的，可以再练，或就用简单的");
        }
        else Console.WriteLine($"  还没有 {PlayName}：写下你会怎么打，用 forge exam {Kits.Name(kit)} --practice 练几轮，就能看出练习值不值");
    }

    /// <summary>The works that choose the best draft. They are neither practised on nor used for the final result.</summary>
    static readonly string[] Judges = { "倾山", "回澜坠星诀", "回澜石", "惊弦坠星" };

    /// <summary>
    /// Losing or winning alone does not say what to change. Plays the same opponents in other simple ways: if none wins, the loadout
    /// is to blame and not the keys, and an opponent against whom every way ends alike cannot teach which key to press.
    /// </summary>
    static void Advise(string kit, List<string> foes, Style mine, int focus, string[] names, int rounds)
    {
        string[] keys = Heard(kit);
        bool left = keys.Contains("左键");
        var others = new List<Style> { Still(false, false, null) };
        if (left) others.Add(Still(true, false, null));
        if (keys.Contains("右键")) others.Add(Still(false, true, null));
        if (keys.Length == 2) others.Add(Still(true, true, null));
        foreach (string key in keys) others.Add(Still(left && key != "左键", false, null) with { Beat = key, Period = 192, Down = 96 });
        others.AddRange(Ways.Select(w => Still(left, false, w)));
        for (int level = focus; level < Hands.Levels.Length; level++)
        {
            // Best and worst are chosen in some fights and compared in others, or luck alone would set them apart.
            Hall pick = new(kit, foes, rounds, 520000) { Level = level }, test = new(kit, foes, rounds, 540000) { Level = level };
            Fought[][] Play(Hall hall) => others.Append(mine).Select(s => Engine.Map(hall.All, i => Fight(hall.New(i, Nothing), s)).ToArray()).ToArray();
            Fought[][] first = Play(pick), then = Play(test);
            double Won(Fought[] f, int foe) => f.Skip(foe * rounds).Take(rounds).Average(x => x.Won);
            int own = others.Count, top = Enumerable.Range(0, own).MaxBy(s => first[s].Average(f => f.Won));
            double best = then[top].Average(f => f.Won), now = then[own].Average(f => f.Won);
            if (level == focus && Math.Max(best, now) < .2)
            {
                Fought[] f = best > now ? then[top] : then[own];
                string why = f.Average(x => x.Hit) < 25 ? "几乎打不疼对手，先让兵器碰得到、碰得重" : f.Average(x => x.Dry) > .3 ? "灵力老是见底，先让招式省一点"
                    : f.Average(x => x.Lost) > .4 ? "灵脉总被占满，先让人守得住灵脉" : "挨打太多，先让人躲得开或挡得住";
                Console.WriteLine($"换了 {own} 种简单的打法，最好也只赢 {Math.Max(best, now):P0}。问题多半在招式，不在按法：{why}。招式改好再练");
                return;
            }
            if (level == focus && best > now + .15) Console.WriteLine($"问题在打法：同一套招式，只要{others[top]}就赢 {best:P0}，这一稿只有 {now:P0}。先换思路，再细调"
                + (then[top].Average(f => f.Hit) < 25 ? "。不过那样兵器几乎没打疼对手，别停在这里" : ""));
            var useful = names.Select((n, i) =>
            {
                var order = Enumerable.Range(0, first.Length).OrderBy(s => Won(first[s], i)).ToArray();
                return (Name: n, Now: (Won(first[own], i) + Won(then[own], i)) / 2, Gap: Won(then[order[^1]], i) - Won(then[order[0]], i));
            }).Where(e => e.Gap >= .3 && e.Now < .9).OrderByDescending(e => e.Gap).Select(e => e.Name).Take(4).ToArray();
            if (useful.Length == 0) continue;
            Console.WriteLine($"最值得琢磨的是换种打法就会改变输赢的{(level == focus ? "" : $"，在“{Hands.Levels[level]}”这一层")}：{string.Join(" ", useful)}");
            return;
        }
        Console.WriteLine("和这些陪练打，怎么按、怎么走结果都差不多，练不出按法。想让玩家有事可做，要改招式");
    }

    /// <summary>The way of playing in play.txt against opponents from easy to hard, for the one who writes it to learn from.</summary>
    public static void Practice(string kit, List<string> foes)
    {
        string file = Path.Combine(kit, PlayName), scores = Path.Combine(kit, Drafts, Scores);
        if (!File.Exists(file)) throw new Stop($"先在 {Kits.Name(kit)} 里写 {PlayName}，说清什么时候按哪个键、往哪走，例如\n        左键：灵力大于40\n        走位：灵力小于30；后退");
        if (!Hands.Fit(kit)) throw new Stop($"{Kits.Name(kit)} 还不能上场，先用 forge check 看原因");
        Style style = Written(file);
        int number = Keep(kit);
        const int rounds = 12;
        string[] names = foes.Select(Kits.Name).Where(n => n != Kits.Name(kit)).ToArray();
        var tiers = Tiers(kit, foes, rounds, 500000).Select(t => (t.Name, Fights: Engine.Map(t.Hall.All, i => Fight(t.Hall.New(i, Nothing), style)).ToArray())).ToArray();
        const string columns = " | 赢 | 靠灵脉赢 | 灵脉被占满而输 | 灵力低于一成 | 平均几秒 | 自己掉血 | 对手掉血";
        void Row(string name, Fought[] f) => Console.WriteLine($"{name} | {f.Average(x => x.Won):P0} | {f.Average(x => x.Vein):P0} | {f.Average(x => x.Lost):P0} | {f.Average(x => x.Dry):P0} | {f.Average(x => x.Seconds):F0} | {f.Average(x => x.Hurt):F0} | {f.Average(x => x.Hit):F0}");
        Console.WriteLine($"第 {number} 稿\n对手强弱{columns}");
        foreach (var t in tiers) Row(t.Name, t.Fights);

        // Somebody who always loses or always wins learns nothing, so look closely where both happen.
        int focus = Array.FindIndex(tiers, t => t.Fights.Average(f => f.Won) < .7);
        if (focus < 0) Console.WriteLine("\n每一层都打得过了");
        else if (focus == tiers.Length - 1) Console.WriteLine($"\n前三层都打得过了。{Kits.StrongName}多数招式都打不过，不用勉强");
        else
        {
            Console.WriteLine($"\n先练“{tiers[focus].Name}”这一层，打得过再看上一层\n对手{columns}");
            var each = names.Select((n, i) => (Name: n, Fights: tiers[focus].Fights.Skip(i * rounds).Take(rounds).ToArray())).OrderByDescending(e => e.Fights.Average(f => f.Won)).ToArray();
            foreach (var e in each) Row(e.Name, e.Fights);
            Advise(kit, foes, style, focus, names, rounds);
        }

        // With other opponents the numbers could not be compared.
        if (!foes.SequenceEqual(Kits.Sparring())) return;
        string Line(int n) => $"第 {n} 稿：";
        var lines = (File.Exists(scores) ? File.ReadAllLines(scores) : Array.Empty<string>()).Where(l => l != "" && !l.StartsWith(Line(number))).ToList();
        lines.Add(Line(number) + string.Join("，", tiers.Select(t => $"{t.Name} {t.Fights.Average(f => f.Won) * 100:F0}%")));
        lines = lines.OrderBy(l => int.Parse(Regex.Match(l, "\\d+").Value)).ToList();
        File.WriteAllLines(scores, lines);
        Console.WriteLine("\n" + string.Join("\n", lines));
        double Sum(string l) => Regex.Matches(l, @"(\d+)%").Sum(m => double.Parse(m.Groups[1].Value));
        string top = lines.MaxBy(Sum);
        if (Sum(top) > Sum(lines.First(l => l.StartsWith(Line(number)))) + 20) Console.WriteLine($"这一稿不如{top.Split('：')[0]}，从那一稿（{Drafts}/{Regex.Match(top, "\\d+").Value}.txt）接着改");
        Console.WriteLine($"每一稿都留在 {Drafts} 里。改 {PlayName} 再练。练好后用 forge exam {Kits.Name(kit)}，它会换没练过的对手，从所有稿里挑最好的");
    }
}
