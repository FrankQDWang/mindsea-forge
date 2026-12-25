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
    public const string PlayName = "play.txt", DraftName = "play-初稿.txt";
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
            if (Script != null) return PlayName;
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

    public static void Exam(string kit, List<string> foes)
    {
        if (!Hands.Fit(kit)) throw new Stop($"{Kits.Name(kit)} 还不能上场，先用 forge check 看原因");
        string all = string.Join("\n", Directory.GetFiles(kit, "*.mind").Select(File.ReadAllText));
        var keys = new[] { ("左键", "held"), ("右键", "alt") }.Where(k => Touch.Reads(all, k.Item2)).Select(k => k.Item1).ToArray();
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
        string file = Path.Combine(kit, PlayName), draft = Path.Combine(kit, DraftName);
        if (File.Exists(draft) && File.Exists(file)) Add("你的初稿", new Style(false, false, null, Array.Empty<Toggle>(), Script: new Script(draft)));
        if (File.Exists(file)) Add("你练好的打法", new Style(false, false, null, Array.Empty<Toggle>(), Script: new Script(file)));
        foreach (var (kind, s, won) in rows) Console.WriteLine($"  {kind}：赢 {won.Average():P0}" + (s.Script != null || kind == "什么都不按" ? "" : $"    {s}"));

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
        if (Of("你练好的打法") is { } mine)
        {
            if (Of("你的初稿") is { } first) Console.WriteLine($"  练习前后：{first.Average():P0} 到 {mine.Average():P0}，{(Better(mine, first) ? "练习有用，换了对手也管用" : "换了对手看不出进步")}");
            if (best != mine) Console.WriteLine("  你写的打法没有明显超过更简单的，可以再练，或就用简单的");
        }
        else Console.WriteLine($"  还没有 {PlayName}：写下你会怎么打，用 forge exam {Kits.Name(kit)} --practice 练几轮，就能看出练习值不值");
    }

    /// <summary>The way of playing in play.txt against each sparring kit, for the one who writes it to learn from.</summary>
    public static void Practice(string kit, List<string> foes)
    {
        string file = Path.Combine(kit, PlayName), draft = Path.Combine(kit, DraftName);
        if (!File.Exists(file)) throw new Stop($"先在 {Kits.Name(kit)} 里写 {PlayName}，说清什么时候按哪个键、往哪走，例如\n        左键：灵力大于40\n        走位：灵力小于30；后退");
        var style = new Style(false, false, null, Array.Empty<Toggle>(), Script: new Script(file));
        if (!File.Exists(draft)) { File.Copy(file, draft); Console.WriteLine($"第一次练，这份打法另存成 {DraftName}，以后用来比较"); }
        const int rounds = 12;
        var hall = new Hall(kit, foes, rounds, 500000);
        var fights = Engine.Map(hall.All, i => Fight(hall.New(i, Nothing), style)).ToArray();
        string[] names = foes.Select(Kits.Name).Where(n => n != Kits.Name(kit)).ToArray();
        Console.WriteLine("对手 | 赢 | 靠灵脉赢 | 灵脉被占满而输 | 灵力低于一成 | 平均几秒 | 自己掉血 | 对手掉血");
        void Row(string name, Fought[] f) => Console.WriteLine($"{name} | {f.Average(x => x.Won):P0} | {f.Average(x => x.Vein):P0} | {f.Average(x => x.Lost):P0} | {f.Average(x => x.Dry):P0} | {f.Average(x => x.Seconds):F0} | {f.Average(x => x.Hurt):F0} | {f.Average(x => x.Hit):F0}");
        for (int n = 0; n < names.Length; n++) Row(names[n], fights.Skip(n * rounds).Take(rounds).ToArray());
        Row("总计", fights);
        Console.WriteLine($"改 {PlayName} 再练。练好后用 forge exam {Kits.Name(kit)}，换没见过的对手看是不是真的学会了");
    }
}
