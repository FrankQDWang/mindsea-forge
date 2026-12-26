using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Mindsea;
using V = System.Numerics.Vector3;

/// <summary>
/// card.txt: what a person can decide with this loadout, in plain words, and one line that lets the forge check it.
/// The check finds the moments the card speaks of, plays on from each with and without the key, and compares.
/// </summary>
static partial class Card
{
    public const string FileName = "card.txt";
    static readonly string[] Words = { "平时", "选择", "时机", "错过" };
    const int React = Hands.React, Act = Hands.Tap, Window = 60, After = 180;      // ticks
    const int Rounds = 20;

    const string Example = """
        平时：按住左键，剑蓄好了就飞出去
        选择：往台中央的灵脉走
        时机：对手的剑一出手，看到闪光时
        错过：一次看不出，次次错过会吃亏
        核对：按住左键；敌剑出手；去灵脉；离灵脉变近；慢慢吃亏
        """;

    // Reading ----------------------------------------------------------------------------

    sealed record Rule(Func<Bout, bool> Holds, string Before, string Do, string Text, Func<Arena, int, int, float> Gauge, int Sign, float Least, string Cost);

    static Dictionary<string, string> Read(string file) => File.ReadAllLines(file).Select(l => Regex.Match(l.Trim(), @"^(\S\S)[：:]\s*(.+)$")).Where(m => m.Success)
        .GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.Last().Groups[2].Value);

    static readonly string[] Befores = { "不按", "按住左键", "来剑点左键", "按住右键" };
    static readonly string[] Deeds = { "按左键", "松左键", "按右键", "松右键", "后退", "上前", "去灵脉", "横移", "施法" };
    static readonly string[] Costs = { "多挨打", "少打中", "费灵力", "丢灵脉", "慢慢吃亏", "没区别" };

    static float Away(Arena w, int a, int b) => (w.B[a].P - w.B[b].P).Length();
    static float ToVein(Arena w, int side) => (w.Laws.Vein - w.B[side].P).Length();

    static V Flat(V v) { v.Y = 0; return v.LengthSquared() < 1e-6f ? V.Zero : V.Normalize(v); }
    static V Aside(Arena w, int side) => Flat(V.Cross(w.B[1 - side].P - w.B[side].P, V.UnitY));

    static readonly Dictionary<string, (Func<Arena, int, int, float> Read, float Least)> Gauges = new()
    {
        ["剑离身"] = ((w, s, k) => Away(w, k, s), .5f),
        ["剑离敌"] = ((w, s, k) => Away(w, k, 1 - s), .5f),
        ["敌剑离身"] = ((w, s, k) => Enumerable.Range(1, w.WeaponSlots).Select(i => w.B[2 * i + 1 - s]).Where(b => b != null).Select(b => (b.P - w.B[s].P).Length()).DefaultIfEmpty(99).Min(), .5f),
        ["相距"] = ((w, s, k) => Away(w, 0, 1), .5f),
        ["离灵脉"] = ((w, s, k) => ToVein(w, s), .5f),
        ["身速"] = ((w, s, k) => w.B[s].Velocity.Length(), 1),
        ["横飞"] = ((w, s, k) => V.Dot(w.B[s].Velocity, Aside(w, s)), 1),
        ["剑高"] = ((w, s, k) => w.B[k].P.Y - w.B[1 - s].P.Y, .5f),
        ["剑速"] = ((w, s, k) => w.B[k].Velocity.Length(), 2),
        ["灵力"] = ((w, s, k) => w.Qi[s] / w.Laws.Qi * 100, 3),
        ["敌灵力"] = ((w, s, k) => w.Qi[1 - s] / w.Laws.Qi * 100, 3),
    };

    // What a person can see. The strikes are the ones the game shows with a flash, see StrikeWatch in mindsea-arena.
    static readonly Dictionary<string, Func<Bout, bool>> Signs = new()
    {
        ["来剑"] = b => b.W.Echo[b.Side].Valid,
        ["没来剑"] = b => !b.W.Echo[b.Side].Valid,
        ["敌剑出手"] = b => b.FoeStrikes,
        ["敌剑飞来"] = b => Ward.Coming(b.W, b.Side),
        ["敌剑没出手"] = b => !b.FoeStrikes,
        ["我剑出手"] = b => b.Striking[b.Blade],
        ["我剑没出手"] = b => !b.Striking[b.Blade],
        ["血比对手多"] = b => b.W.HP[b.Side] > b.W.HP[1 - b.Side] + 5,
        ["左键按着"] = b => b.LeftWanted,
        ["左键松着"] = b => !b.LeftWanted,
        ["右键按着"] = b => b.RightWanted,
        ["右键松着"] = b => !b.RightWanted,
        ["血比对手少"] = b => b.W.HP[b.Side] < b.W.HP[1 - b.Side] - 5,
    };

    static Rule Parse(string line)
    {
        string[] p = line.Split('；', ';').Select(x => x.Trim()).ToArray();
        string how = $"写法是“平时按键；什么时候；做什么；会怎样；错过会怎样”，例如\n{Example}";
        if (p.Length != 5) throw new Stop($"card.txt 的“核对”要有五段，用分号隔开。{how}");
        if (!Befores.Contains(p[0])) throw new Stop($"第一段是平时怎么按，可以写 {string.Join(" ", Befores)}，不是“{p[0]}”");
        if (!Deeds.Contains(p[2])) throw new Stop($"第三段是做什么，可以写 {string.Join(" ", Deeds)}，不是“{p[2]}”");
        if (!Costs.Contains(p[4])) throw new Stop($"第五段是错过会怎样，可以写 {string.Join(" ", Costs)}，不是“{p[4]}”");
        var tests = p[1].Split('且').Select(x => x.Trim()).Select(Condition).ToArray();
        Match effect = Regex.Match(p[3], $"^({string.Join("|", Gauges.Keys)})变(近|远|快|慢|多|少|高|低)$");
        if (!effect.Success) throw new Stop($"第四段是会怎样，写成“{string.Join("”“", Gauges.Keys)}”加上 变近 变远 变快 变慢 变多 变少 变高 变低，不是“{p[3]}”");
        var gauge = Gauges[effect.Groups[1].Value];
        return new Rule(b => tests.All(t => t(b)), p[0], p[2], p[3], gauge.Read, effect.Groups[2].Value is "远" or "快" or "多" or "高" ? 1 : -1, gauge.Least, p[4]);
    }

    const string Constantly = "一直";

    static Func<Bout, bool> Condition(string text)
    {
        if (text == Constantly) return b => true;
        if (Signs.TryGetValue(text, out var sign)) return sign;
        Match m = Regex.Match(text, $@"^({string.Join("|", Gauges.Keys)})(大于|小于)([\d.]+)$");
        if (!m.Success || !float.TryParse(m.Groups[3].Value, out float limit)) throw new Stop($"第二段是什么时候，可以写 {string.Join(" ", Signs.Keys)}，或 {string.Join(" ", Gauges.Keys)} 加上“大于4”“小于10”，用“且”连接，不是“{text}”");
        var read = Gauges[m.Groups[1].Value].Read;
        bool more = m.Groups[2].Value == "大于";
        return b => more == read(b.W, b.Side, b.Blade) > limit;
    }

    // Playing ----------------------------------------------------------------------------

    /// <summary>One fight that can be played again up to any moment. The person holds weapon 1.</summary>
    sealed class Bout
    {
        readonly Loadout mine, foe;
        readonly int seed;
        readonly Rule rule;
        public readonly int Side;
        public Arena W;
        bool left, right, coming, acted;
        int tapUntil, tapped = -1000;
        readonly Queue<bool> seen = new();

        public Bout(Loadout mine, Loadout foe, int seed, int round, Rule rule)
        {
            (this.mine, this.foe, this.seed, this.rule, Side) = (mine, foe, seed, rule, round & 1);
            W = Side == 0 ? new Arena(Laws.Draft02, mine, foe) : new Arena(Laws.Draft02, foe, mine);
            Striking = new bool[W.B.Length];
            Spawn.Place(W, 8 + round / 2 % 3 * 4);
            var random = new Random(1000 + seed);
            for (int side = 0; side < 2; side++)
            {
                var off = new V((float)random.NextDouble() * 4 - 2, (float)random.NextDouble() * 3, 0);
                for (int b = side; b < W.B.Length; b += 2) if (W.B[b] != null) W.B[b].P += off;
            }
        }

        public int Blade => 2 + Side;
        public bool Holds => rule.Holds(this);
        public readonly bool[] Striking;
        public bool FoeStrikes => Enumerable.Range(1, W.WeaponSlots).Any(i => Striking[2 * i + 1 - Side]);

        void Watch()
        {
            for (int i = 2; i < 2 + 2 * W.WeaponSlots; i++)
            {
                if (W.B[i] == null) continue;
                V to = W.B[1 - i % 2].P - W.B[i].P, approach = W.B[i].Velocity - W.B[1 - i % 2].Velocity;
                float own = (W.B[i].Velocity - W.B[i % 2].Velocity).Length(), closing = to.Length() > .01f ? V.Dot(approach, to) / to.Length() : 0;
                Striking[i] = Striking[i] ? own > 5 && closing > 2 : own > 8 && closing > 7 && closing > .6f * approach.Length();
            }
        }

        public void Step(bool act)
        {
            InputFrame f = Field.Read(W, Side, ref reaction);
            seen.Enqueue(W.Echo[Side].Valid);
            bool now = seen.Count > React && seen.Dequeue();
            if (now && !coming) tapUntil = W.Tick + Act;
            coming = now;
            left = rule.Before == "按住左键" || rule.Before == "来剑点左键" && W.Tick < tapUntil;
            right = rule.Before == "按住右键";
            V to = W.B[1 - Side].P - W.B[Side].P;
            if (act)
                switch (rule.Do)
                {
                    case "按左键": left = true; right = false; break;
                    case "松左键": left = false; tapUntil = 0; break;
                    // As in the game: a newer tap ends an older one, but not a key that is held down.
                    case "按右键": right = true; if (!acted) tapped = W.Tick; if (rule.Before == "来剑点左键") { left = false; tapUntil = 0; } break;
                    case "松右键": right = false; break;
                    case "后退": f.Move = Flat(-to); break;
                    case "上前": f.Move = Flat(to); break;
                    case "去灵脉": f.Move = Flat(W.Laws.Vein - W.B[Side].P); break;
                    case "横移": f.Move = Aside(W, Side); break;
                }
            if (rule.Do == "施法") f.Cast = Ward.Cast(W, Side, act);       // only when the card says so
            acted = act;
            (f.Held, f.Alt, f.Shield, f.Focus) = (left, right, right || W.Tick < tapped + Ward.Tap(W, Side), 1);
            InputFrame g = AgentPilot.Read(W, 1 - Side);
            W.Step(Side == 0 ? f : g, Side == 0 ? g : f);
            Watch();
        }

        /// <summary>How well the opponent plays, a place in Hands.Levels. Only fights played with Drive know it.</summary>
        public int Level = 2;
        // What the person means to press, for conditions that remember it.
        public bool LeftWanted, RightWanted;
        AgentPilot.Reaction reaction;

        /// <summary>One step with the keys as the weapon hears them. No name of a way to go leaves the body to its technique.</summary>
        public void Drive(bool l, bool r, string go)
        {
            InputFrame f = Field.Read(W, Side, ref reaction), g = Hands.Rival(W, 1 - Side, Level);
            V to = W.B[1 - Side].P - W.B[Side].P;
            switch (go)
            {
                case "后退": f.Move = Flat(-to); break;
                case "上前": f.Move = Flat(to); break;
                case "去灵脉": f.Move = Flat(W.Laws.Vein - W.B[Side].P); break;
                case "横移": f.Move = Aside(W, Side); break;
            }
            (f.Held, f.Alt, f.Shield, f.Focus) = (l, r, r, 1);
            W.Step(Side == 0 ? f : g, Side == 0 ? g : f);
            Watch();
        }

        public double Won => W.Winner < 0 ? .5 : W.Winner == Side ? 1 : 0;
    }

    readonly record struct Moment(int Fight, int At, int Lasts);
    readonly record struct Effect(double Change, double Hurt, double Hit, double Qi, double Vein);

    /// <summary>Not better than no judgement; as good when done all the time; as good at other times; the moment itself matters.</summary>
    public enum Worth { Nothing, Always, Often, Timing }

    public sealed class Verdict
    {
        public double PerMinute, Lasts, Happens, Opposite, Hurt, Hit, Qi, Vein, With, Without, Doubt, Slow, Mindless, Margin, Always, Shifted, ShiftDoubt, AlwaysDoubt, NewWith, NewMindless, NewMargin, MeanWith, MeanWithout;
        public string Way;
        public int Moments, Fights;
        public List<string> Problems = new();

        /// <summary>What the choice is worth against the ways of playing that need less judgement.</summary>
        public Worth Worth => With <= Mindless + Margin ? Worth.Nothing : With <= Always + AlwaysDoubt ? Worth.Always : With <= Shifted + ShiftDoubt ? Worth.Often : Worth.Timing;
    }

    /// <summary>The same fights for every rule, so that two ways of playing them can be compared one by one.</summary>
    sealed class Hall
    {
        readonly Loadout mine;
        readonly Loadout[] others;
        readonly int rounds, first;
        public readonly int[] All;

        public Hall(string kit, List<string> foes, int rounds, int first)
        {
            mine = Hands.Load(kit);
            others = foes.Where(f => Kits.Name(f).Split('@')[0] != Kits.Name(kit).Split('@')[0]).Select(Hands.Load).ToArray();
            if (others.Length == 0) throw new Stop("没有可以打的对手，同名的不算");
            (this.rounds, this.first) = (rounds, first);
            All = Enumerable.Range(0, others.Length * rounds).ToArray();
        }

        public int Level = 2;
        public Bout New(int i, Rule rule) => new(mine, others[i / rounds], first + i, i % rounds, rule) { Level = Level };

        /// <summary>Plays as usual, noting when the moment of every rule comes and how long it stays. The rules must share their usual keys.</summary>
        public (List<Moment>[] Moments, double Won, int Ticks)[] Usual(Rule[] rules) => Engine.Map(All, i =>
        {
            Bout b = New(i, rules[0]);
            var moments = rules.Select(_ => new List<Moment>()).ToArray();
            var since = rules.Select(_ => -1).ToArray();
            void Look(bool last)
            {
                for (int k = 0; k < rules.Length; k++)
                {
                    bool holds = !last && rules[k].Holds(b);
                    if (holds && since[k] < 0) since[k] = b.W.Tick;
                    if (!holds && since[k] >= 0) { moments[k].Add(new Moment(i, since[k], b.W.Tick - since[k])); since[k] = -1; }
                }
            }
            while (!b.W.Finished) { Look(false); b.Step(false); }
            Look(true);
            return (moments, b.Won, b.W.Tick);
        }).ToArray();

        /// <summary>Doing it a reaction time after the moment is seen, at least as long as a tap lasts, and for as long as it is seen.</summary>
        public double[] Heeding(Rule rule, int react) => Heeded(rule, react).Select(h => h.Won).ToArray();

        /// <summary>The same, with a note of when the person was doing it.</summary>
        public (double Won, bool[] Did, double Mean)[] Heeded(Rule rule, int react) => Engine.Map(All, i =>
        {
            var did = new List<bool>();
            double sum = 0;
            Bout b = New(i, rule);
            var seen = new Queue<bool>();
            bool on = false;
            int until = 0;
            while (!b.W.Finished)
            {
                int t = b.W.Tick;
                seen.Enqueue(b.Holds);
                bool now = seen.Count > react && seen.Dequeue();
                if (now) until = Math.Max(until, on ? t + 1 : t + Act);
                on = now;
                b.Step(t < until);
                did.Add(t < until);
                sum += rule.Gauge(b.W, b.Side, b.Blade);
            }
            return (b.Won, did.ToArray(), sum / did.Count);
        }).ToArray();

        /// <summary>Doing it all the time, which needs no judgement.</summary>
        public double[] Always(Rule rule) => Engine.Map(All, i => { Bout b = New(i, rule); while (!b.W.Finished) b.Step(true); return b.Won; }).ToArray();

        /// <summary>Doing it as often and as long as before, but at other times of the same fight: a third and two thirds of it later.</summary>
        public double[] Shifted(Rule rule, bool[][] did) => Engine.Map(All, i =>
        {
            double won = 0;
            for (int part = 1; part <= 2; part++)
            {
                Bout b = New(i, rule);
                int late = did[i].Length * part / 3;
                while (!b.W.Finished) b.Step(did[i][(b.W.Tick + late) % did[i].Length]);
                won += b.Won / 2;
            }
            return won;
        }).ToArray();

        /// <summary>The better of the two ways that need no judgement: no keys at all, or the left one held down.</summary>
        public (string Way, double[] Won) Mindless(string deed = "按左键")
        {
            Rule Only(string before) => new((b) => false, before, deed, "", null, 1, 0, "没区别");
            double[] Play(string before) => Engine.Map(All, i => { Bout b = New(i, Only(before)); while (!b.W.Finished) b.Step(false); return b.Won; }).ToArray();
            double[] idle = Play("不按"), held = Play("按住左键");
            return held.Average() >= idle.Average() ? ("一直按住左键", held) : ("什么都不按", idle);
        }
    }

    /// <summary>Two standard errors of the mean difference between the same fights played in two ways.</summary>
    static double Doubt(double[] a, double[] b)
    {
        double[] gain = a.Zip(b, (x, y) => x - y).ToArray();
        double mean = gain.Average();
        return 2 * Math.Sqrt(gain.Average(g => (g - mean) * (g - mean)) / gain.Length);
    }

    static Verdict Judge(Hall hall, Rule rule, (List<Moment> Moments, double Won, int Ticks)[] usual, bool closely, bool controls = false, int known = int.MaxValue)
    {
        var played = hall.Heeded(rule, React);
        double[] heeded = played.Select(h => h.Won).ToArray();
        Bout New(int i) => hall.New(i, rule);

        // From single moments, with and without.
        var picked = !closely ? Array.Empty<Moment>() : usual.SelectMany(u => u.Moments.Where(m => m.Lasts >= 6).Take(3)).ToArray();
        var effects = Engine.Map(picked, m =>
        {
            (double Gauge, double Hurt, double Hit, double Qi, double Vein, int Ticks) Go(bool act)
            {
                Bout b = New(m.Fight);
                int start = m.At + React, count = 0;
                double sum = 0, own = 0, other = 0, vein = 0;
                double Held() => (b.W.VeinHeld[b.Side] - b.W.VeinHeld[1 - b.Side]) / 60.0;
                while (!b.W.Finished && b.W.Tick < start + After)
                {
                    int t = b.W.Tick;
                    if (t == start) (own, other, vein) = (b.W.HP[b.Side], b.W.HP[1 - b.Side], Held());
                    b.Step(act && t >= start && t < start + Act);
                    if (t >= start + Window / 2 && t < start + Window) { sum += rule.Gauge(b.W, b.Side, b.Blade); count++; }
                }
                return (count == 0 ? double.NaN : sum / count, own - b.W.HP[b.Side], other - b.W.HP[1 - b.Side], b.W.Qi[b.Side] / b.W.Laws.Qi * 100, Held() - vein, b.W.Tick);
            }
            var no = Go(false);
            var yes = Go(true);
            return new Effect(yes.Gauge - no.Gauge, yes.Hurt - no.Hurt, yes.Hit - no.Hit, yes.Qi - no.Qi, yes.Vein - no.Vein);
        }).Where(e => !double.IsNaN(e.Change)).ToArray();

        double minutes = usual.Sum(u => u.Ticks) / 3600.0;
        var durations = usual.SelectMany(u => u.Moments).Select(m => m.Lasts / 60.0).OrderBy(x => x).ToArray();
        var v = new Verdict { Fights = hall.All.Length, Doubt = Doubt(heeded, usual.Select(u => u.Won).ToArray()), Moments = effects.Length,
            // Once ignored, a moment such as an empty bar of qi may never end. Whoever heeds it meets it again and again.
            PerMinute = Math.Max(durations.Length / minutes, played.Sum(h => h.Did.Where((d, t) => d && (t == 0 || !h.Did[t - 1])).Count()) * 3600.0 / played.Sum(h => h.Did.Length)), Lasts = durations.Length == 0 ? 0 : durations[durations.Length / 2], With = heeded.Average(), Without = usual.Average(u => u.Won) };
        if (closely || controls)
        {
            // Never seeing the moment: the usual keys all the way.
            v.MeanWith = played.Average(h => h.Mean);
            v.MeanWithout = hall.Heeded(rule with { Holds = _ => false }, React).Average(h => h.Mean);
            double[] always = hall.Always(rule), shifted = hall.Shifted(rule, played.Select(h => h.Did).ToArray());
            (v.Always, v.Shifted) = (always.Average(), shifted.Average());
            (v.AlwaysDoubt, v.ShiftDoubt) = (Math.Max(Matters, Doubt(heeded, always)), Math.Max(Matters, Doubt(heeded, shifted)));
            if (!closely) return v;
            v.Slow = hall.Heeding(rule, 2 * React).Average();
            (v.Way, double[] plain) = hall.Mindless(rule.Do);       // a spell cast by nobody must not count as playing without keys
            (v.Mindless, v.Margin) = (plain.Average(), Math.Max(Matters, Doubt(heeded, plain)));
            if (known < plain.Length)
            {
                double[] now = heeded[known..], before = plain[known..];
                (v.NewWith, v.NewMindless, v.NewMargin) = (now.Average(), before.Average(), Math.Max(Matters, Doubt(now, before)));
            }
        }
        if (effects.Length > 0)
        {
            v.Happens = effects.Average(e => e.Change * rule.Sign > rule.Least ? 1.0 : 0);
            v.Opposite = effects.Average(e => -e.Change * rule.Sign > rule.Least ? 1.0 : 0);
            (v.Vein, v.Hurt, v.Hit, v.Qi) = (effects.Average(e => e.Vein), effects.Average(e => e.Hurt), effects.Average(e => e.Hit), effects.Average(e => e.Qi));
        }
        return v;
    }

    /// <summary>Tries many simple habits, to see which decision of a person is worth anything with this loadout.</summary>
    public static void Search(string kit, List<string> foes)
    {
        if (!Hands.Fit(kit)) throw new Stop($"{Kits.Name(kit)} 还不能上场，先用 forge check 看原因");
        string[] when = { "敌剑出手", "敌剑飞来", "敌剑没出手", "来剑", "我剑出手且敌剑出手", "剑离身大于4且敌剑出手", "剑离身小于3且敌剑没出手", "剑离敌小于4", "剑离敌大于8", "敌剑离身小于6", "相距小于10且敌剑离身小于6", "敌剑离身大于10", "相距小于6", "相距大于12", "灵力小于25", "灵力大于60", "敌灵力小于20", "血比对手多", "血比对手少" };
        // Many habits a few times, then the promising ones again in other fights: the best of many is partly luck.
        var tries = from before in new[] { "按住左键", "来剑点左键", "不按" } from deed in Deeds.Where(d => d != "施法" || Hands.Load(kit).Spell != null) from w in when
                    where deed != "松右键" && !(deed == "松左键" && before != "按住左键") && !(deed == "按左键" && before == "按住左键")
                    select $"{before}；{w}；{deed}；剑离身变近；没区别";
        List<(string Text, Verdict V)> Play(IEnumerable<string> texts, int rounds, int first)
        {
            var hall = new Hall(kit, foes, rounds, first);
            var found = new List<(string, Verdict)>();
            foreach (var group in texts.GroupBy(t => t.Split('；')[0]))
            {
                string[] list = group.ToArray();
                Rule[] rules = list.Select(Parse).ToArray();
                var usual = hall.Usual(rules);
                for (int k = 0; k < list.Length; k++)
                {
                    int n = k;
                    if (usual.Sum(u => u.Moments[n].Count) * 3600.0 / usual.Sum(u => u.Ticks) < 1) continue;
                    found.Add((list[k], Judge(hall, rules[k], usual.Select(u => (u.Moments[n], u.Won, u.Ticks)).ToArray(), false, rounds > 3)));
                }
            }
            return found;
        }
        var some = Play(tries, 3, 200000).Where(r => r.V.Lasts >= .3).ToList();
        var promising = some.Where(r => !r.Text.StartsWith("不按")).OrderByDescending(r => r.V.With - r.V.Without).Take(16)
            .Concat(some.Where(r => r.Text.Contains("；按右键；") || r.Text.Contains("；松左键；")).OrderByDescending(r => r.V.With - r.V.Without).Take(4))
            .Concat(some.Where(r => r.Text.StartsWith("不按")).OrderByDescending(r => r.V.With - r.V.Without).Take(2)).Select(r => r.Text).Distinct();
        var rows = Play(promising, 20, 100000);
        Console.WriteLine($"{Kits.Name(kit)}：试了 {some.Count} 种“看到什么就做什么”，有希望的再各打 {rows.Select(r => r.V.Fights).FirstOrDefault()} 场，先列时机真的有用的");
        var plain = new Hall(kit, foes, 20, 100000).Mindless();
        foreach (var (_, v) in rows) (v.Mindless, v.Margin) = (plain.Won.Average(), Math.Max(Matters, v.Doubt));
        Console.WriteLine($"不动脑的按法里最好的是{plain.Way}，胜率 {plain.Won.Average():P0}。比它高才算判断有用");
        Console.WriteLine("平时 | 看到 | 就 | 胜率 不理会→照做（误差） | 一直做 | 错开时机 | 每分钟几次 | 持续几秒 | 结论");
        foreach (var (text, v) in rows.OrderByDescending(r => r.V.Worth).ThenByDescending(r => r.V.With))
        {
            string[] p = text.Split('；');
            Console.WriteLine($"{p[0]} | {p[1]} | {p[2]} | {v.Without:P0}→{v.With:P0}（±{v.Doubt * 100:F0}） | {v.Always:P0} | {v.Shifted:P0} | {v.PerMinute:F0} | {v.Lasts:F1} | {v.Worth switch { Worth.Timing => "时机有用", Worth.Often => "时不时做就行", Worth.Always => "一直做就行", _ => "没用" }}");
        }
        Console.WriteLine("收益比误差小就不算数。挑一个合你想法的写进 card.txt，再用 forge card 核对。都差不多时，就说明这套不靠临场判断。");
    }

    /// <summary>How much a version wins when the person makes the choice of a card, for compare. Null if the card has none.</summary>
    public static Func<string, double> Choice(string kit, List<string> foes)
    {
        string file = Path.Combine(kit, FileName);
        if (!File.Exists(file) || !Read(file).TryGetValue("核对", out string claim)) return null;
        Rule rule = Parse(claim);
        return version => new Hall(version, foes, 12, 0).Heeding(rule, React).Average();
    }

    // Saying it --------------------------------------------------------------------------

    const double Matters = .05;

    static void Weigh(Verdict v, Rule rule, bool loosely)
    {
        if (v.Moments < 10) { v.Problems.Add($"卡上说的时机几乎遇不到，{v.Fights} 场里只有 {v.Moments} 次。放宽“什么时候”"); return; }
        // Letting go of a key to save qi changes nothing within a second, but it does change the fight.
        bool slowly = (v.MeanWith - v.MeanWithout) * rule.Sign > rule.Least;
        if (v.Happens < .5 && !slowly) v.Problems.Add($"“{rule.Do}”以后“{rule.Text}”只在 {v.Happens:P0} 的时候发生{(v.Opposite > v.Happens ? $"，反过来的占 {v.Opposite:P0}" : "")}。改卡，或改功法");
        if (v.PerMinute < 1) v.Problems.Add($"这个时机平均每分钟只有 {v.PerMinute:F1} 次，玩家多半等不到");
        if (v.Lasts < .3 && !loosely) v.Problems.Add($"这个时机一般只有 {v.Lasts:F1} 秒，人看清再按要 0.25 秒以上，多半来不及。换一个更早的信号");
        bool true_ = rule.Cost switch { "多挨打" => v.Hurt < -.3, "少打中" => v.Hit > .3, "费灵力" => v.Qi > 2, "丢灵脉" => v.Vein > .1, "慢慢吃亏" => v.With > v.Without + Math.Max(Matters, v.Doubt), _ => v.Hurt > -.3 && v.Hit < .3 };
        if (!true_) v.Problems.Add($"“错过{rule.Cost}”不对：照做以后 3 秒内，自己掉血 {v.Hurt:+0.0;-0.0;0}，对手掉血 {v.Hit:+0.0;-0.0;0}，灵力 {v.Qi:+0;-0;0} 个百分点，独占灵脉 {v.Vein:+0.0;-0.0;0} 秒");
        if (v.With < v.Without - Math.Max(Matters, v.Doubt)) v.Problems.Add($"照卡上做反而更容易输：{v.With:P0}，不理会 {v.Without:P0}。换一个时机或选择");
        else if (v.With < v.Mindless - v.Margin) v.Problems.Add($"照卡上做赢 {v.With:P0}，还不如{v.Way}的 {v.Mindless:P0}。改“平时”或换一个选择");
        else if (v.With < Hopeless) v.Problems.Add(Useless(v.With));
    }

    /// <summary>Below this a person who does what the card says learns only that it does not work.</summary>
    const double Hopeless = .2;
    static string Useless(double won) => $"照卡上做只赢 {won:P0}，几乎赢不了，先别给玩家。先改能力，或用 forge exam 找出真正要紧的事写进卡里";

    const string Loosely = "隔|不时|随时|经常|不用等";

    /// <summary>Whether a player would feel the difference: 15 more wins in a hundred, and 10 against opponents the moment was not chosen on.</summary>
    static bool Plainly(Verdict v) => v.With - v.Mindless >= .15 && (v.NewMargin <= 0 || v.NewWith - v.NewMindless >= .1);

    static string Sum(Verdict v)
    {
        string plain = v.Way == "什么都不按" ? "不按键" : "只按住左键";
        return v.With > v.Mindless + v.Margin ? $"照着做赢 {v.With * 100:F0}%，{plain}赢 {v.Mindless * 100:F0}%" :
            v.With < v.Mindless - v.Margin ? $"照着做赢 {v.With * 100:F0}%，还不如{plain}的 {v.Mindless * 100:F0}%" : $"照着做赢 {v.With * 100:F0}%，{plain}也赢 {v.Mindless * 100:F0}%";
    }

    /// <summary>The text of a file, without what the forge itself adds to a card.</summary>
    public static string Unmeasured(string file) => Path.GetFileName(file) != FileName ? File.ReadAllText(file) :
        string.Join("\n", File.ReadAllLines(file).Where(l => !Regex.IsMatch(l.Trim(), "^(实测|详情|印记)[：:]")));

    /// <summary>Changes with the laws, the moves and what the card claims, not with the wording. The version is the last one that changed fights between kits like this one: 13 only added shields and fed spells, 14 forging, 15 changed what a shield gathered on one side costs, 16 made everything above 1 kg need a run-up.</summary>
    static string Seal(string kit, string claim)
    {
        string[] files = Kits.Moves(kit);
        var all = new StringBuilder(Blueprints.Heavy(kit) ? "0.2-draft.16" : Ward.Gathers(kit) ? "0.2-draft.15" : files.Any(f => f.EndsWith(Blueprints.Extension)) ? "0.2-draft.14" : files.Any(f => Path.GetFileName(f) is Ward.ShieldFile or Ward.ChargeFile) ? "0.2-draft.13" : "0.2-draft.12").Append('\n').Append(claim);
        foreach (string f in files)
            all.Append('\n').Append(Path.GetFileName(f)).Append('\n').AppendJoin('\n', File.ReadAllLines(f).Select(l => string.Join(" ", l.Split('#')[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries))).Where(l => l != ""));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())))[..12].ToLowerInvariant();
    }

    /// <summary>What check has to say about the card, without playing.</summary>
    public static IEnumerable<string> Advice(string kit)
    {
        string file = Path.Combine(kit, FileName);
        if (!File.Exists(file)) { yield return $"缺少 {FileName}：告诉玩家平时怎么打、能改变哪一个选择、什么时候做、错过会怎样。写法见手册“操作卡”"; yield break; }
        var card = Read(file);
        bool open = card.ContainsKey(Open), none = open || card.TryGetValue("选择", out string choice) && choice.StartsWith("没有");
        foreach (string w in none ? new[] { "平时", "选择" } : Words)
            if (!card.TryGetValue(w, out string text)) yield return $"{FileName}：缺少“{w}：…”这一行";
            else if (text.Length > 20) yield return $"{FileName}：“{w}”有 {text.Length} 个字，最好不超过 20 个";
        if (open)
        {
            if (!card.ContainsKey("实测") || !card.TryGetValue("印记", out string mark) || mark != Seal(kit, Open)) yield return $"{FileName}：还没体检，或体检后改过能力、换过规则。运行 forge exam {Kits.Name(kit)}";
            yield break;
        }
        if (!none && !card.ContainsKey("核对")) { yield return $"{FileName}：缺少“核对：…”这一行，没法知道卡上说的是不是真的"; yield break; }
        if (!card.ContainsKey("实测") || !card.TryGetValue("印记", out string seal) || seal != Seal(kit, card.GetValueOrDefault("核对", "没有")))
            yield return $"{FileName}：还没核对，或核对后改过能力、换过规则。运行 forge card {Kits.Name(kit)}";
    }

    /// <summary>The works that come with the forge. A habit is searched for against the sparring kits, so it is checked against these too.</summary>
    static readonly string[] Unseen = { "借势", "借壁", "双燕", "回马", "坠岳", "续势", "藏锋", "风轮" };

    public static bool Show(string kit, List<string> foes, bool write)
    {
        string file = Path.Combine(kit, FileName);
        if (!File.Exists(file)) throw new Stop($"{Kits.Name(kit)} 还没有 {FileName}。例如\n{Example}");
        if (!Hands.Fit(kit)) throw new Stop($"{Kits.Name(kit)} 还不能上场，先用 forge check 看原因");
        var card = Read(file);
        foreach (string w in Words) if (card.TryGetValue(w, out string text)) Console.WriteLine($"{w}：{text}");
        if (card.ContainsKey(Open))
        {
            Console.WriteLine($"这张卡只说每个键的效果，时机留给玩家自己找，所以没有可核对的。练起来值不值，用 forge exam {Kits.Name(kit)} 看");
            return true;
        }
        string line, detail;
        bool strong = card.TryGetValue("对手", out string rivals);
        if (strong && rivals != Kits.StrongName) throw new Stop($"{FileName} 的“对手”只能写 {Kits.StrongName}，和平常的陪练打就不写这一行");
        if (strong && write) foes = Kits.Rivals(rivals).ToList();
        var problems = new List<string>();
        // Twice each, so that both groups weigh about the same.
        var fresh = !write || strong ? new() : Kits.Works().Where(d => Unseen.Contains(Kits.Name(d)) && Hands.Fit(d) && Kits.Name(d) != Kits.Name(kit)).ToList();
        int known = foes.Count(f => Kits.Name(f) != Kits.Name(kit)) * Rounds;
        var all = foes.Concat(fresh).Concat(fresh).ToList();
        string against = strong ? "强敌" : !write ? "所选对手" : fresh.Count > 0 ? "陪练和另一批对手" : "陪练";
        string claim = card.GetValueOrDefault("核对", "没有");
        if (card.GetValueOrDefault("选择", "").StartsWith("没有") && card.ContainsKey("核对"))
        {
            // Something that is always worth doing, so there is no moment to wait for.
            string[] parts = claim.Split('；', ';').Select(x => x.Trim()).ToArray();
            if (parts.Length != 5 || parts[1] != Constantly) throw new Stop($"“选择”写了没有，“核对”的第二段就只能是“{Constantly}”，例如“按住左键；{Constantly}；去灵脉；离灵脉变近；丢灵脉”。没有要一直做的事，就删掉“核对”这一行");
            Rule rule = Parse(claim);
            var hall = new Hall(kit, all, Rounds, 0);
            double[] always = hall.Always(rule);
            var (way, plain) = hall.Mindless();
            double margin = Math.Max(Matters, Doubt(always, plain));
            Console.WriteLine($"\n核对：{rule.Before}，一直{rule.Do}，{always.Length} 场赢 {always.Average():P0}；只按键不走位，最好的是{way}，赢 {plain.Average():P0}，误差约 {margin * 100:F0}");
            if (always.Average() <= plain.Average() + margin) problems.Add($"一直{rule.Do}不会多赢，“平时”别这么写，“核对”也删掉");
            else if (always.Average() < Hopeless) problems.Add(Useless(always.Average()));
            line = "一直这样打就好，不用等时机";
            detail = $"{against} {always.Length} 场：这样打赢 {always.Average() * 100:F0}%，{(way == "什么都不按" ? "不按键" : "只按住左键")}赢 {plain.Average() * 100:F0}%";
        }
        else if (card.GetValueOrDefault("选择", "").StartsWith("没有"))
        {
            var (idle, held, best, way) = Hands.Best(kit, all);
            Console.WriteLine($"\n核对：什么都不按 {idle:P0}，一直按住左键 {held:P0}，所有按法里最好的是“{way}” {best:P0}");
            // Resting until some of the bar is back is a habit, not a moment, so it belongs in the line about the usual way.
            bool rest = way == Hands.Saving && best > Math.Max(idle, held) + .1;
            if (rest && !card.GetValueOrDefault("平时", "").Contains("灵力")) problems.Add("省灵力明显更好，写进“平时”，例如“按住左键，灵力快见底就松手歇会”");
            else if (!rest && best > Math.Max(idle, held) + .1) problems.Add($"其实挑时机有用：“{way}”明显更好，把它写成选择");
            if (held > idle + .1 && !card.Values.Any(t => t.Contains("左键"))) problems.Add("要按住左键才打得好，写进“平时”或“选择”");
            line = rest ? "灵力快见底就松手，回一些再打，更容易赢" : held > idle + .1 ? "按住左键，专心走位就好" : "不按键也行，专心走位就好";
            detail = $"{against}：{(rest ? $"省着灵力打赢 {best * 100:F0}%，" : "")}按住左键赢 {held * 100:F0}%，不按键赢 {idle * 100:F0}%";
        }
        else
        {
            if (!card.ContainsKey("核对")) throw new Stop($"{FileName} 缺少“核对：…”这一行。例如\n{Example}");
            Rule rule = Parse(claim);
            var hall = new Hall(kit, all, Rounds, 0);
            Verdict v = Judge(hall, rule, hall.Usual(new[] { rule }).Select(u => (u.Moments[0], u.Won, u.Ticks)).ToArray(), true, false, known);
            bool loosely = Regex.IsMatch(card.GetValueOrDefault("时机", ""), Loosely);
            Weigh(v, rule, loosely);
            problems = v.Problems;
            Console.WriteLine($"\n核对：{claim}");
            Console.WriteLine($"  时机：每分钟约 {v.PerMinute:F0} 次，一般持续 {v.Lasts:F1} 秒");
            Console.WriteLine($"  动作：从同一局面按与不按各走一遍，共 {v.Moments} 次，“{rule.Text}”发生了 {v.Happens:P0}；整场平均从 {v.MeanWithout:F1} 到 {v.MeanWith:F1}");
            Console.WriteLine($"  后果：照做以后 3 秒内，自己掉血 {v.Hurt:+0.0;-0.0;0}，对手掉血 {v.Hit:+0.0;-0.0;0}，灵力 {v.Qi:+0;-0;0} 个百分点，独占灵脉 {v.Vein:+0.0;-0.0;0} 秒");
            Console.WriteLine($"  强不强：{v.Fights} 场，平时那样按、从不临场判断，胜率 {v.Without:P0}");
            Console.WriteLine($"  判断有没有用：每次看到就做，胜率 {v.With:P0}，差 {(v.With - v.Without) * 100:+0;-0;0} 个百分点，误差约 {v.Doubt * 100:F0}；反应慢到 0.5 秒时 {v.Slow:P0}");
            Console.WriteLine($"  不动脑的按法里最好的：{v.Way}，胜率 {v.Mindless:P0}");
            Console.WriteLine($"  对照：一直这样做，胜率 {v.Always:P0}；做同样多次、同样久，但错开时机，胜率 {v.Shifted:P0}");
            if (v.NewMargin > 0)
            {
                Console.WriteLine($"  换一批没拿来找时机的对手：照做赢 {v.NewWith:P0}，不动脑赢 {v.NewMindless:P0}，误差约 {v.NewMargin * 100:F0}");
                if (v.NewWith < v.NewMindless - v.NewMargin) problems.Add("换了对手，照卡上做反而更容易输。这个时机只是碰巧适合那批陪练，换一个");
            }
            // Ordinary kits let a careless press pass, kits that punish it may not.
            bool strict = false;
            if (write && !strong && v.Worth is (Worth.Often or Worth.Always))
            {
                var hard = new Hall(kit, Enumerable.Repeat(Kits.Rivals(Kits.StrongName), 4).SelectMany(f => f).ToList(), Rounds, 0);
                var now = hard.Heeded(rule, React);
                double[] with = now.Select(h => h.Won).ToArray(), off = hard.Shifted(rule, now.Select(h => h.Did).ToArray());
                strict = with.Average() > off.Average() + Math.Max(Matters, Doubt(with, off));
                Console.WriteLine($"  打强敌：照做赢 {with.Average():P0}，错开时机赢 {off.Average():P0}，不动脑赢 {hard.Mindless().Won.Average():P0}{(strict ? "。这时要看准" : "")}");
            }
            Console.WriteLine("  " + v.Worth switch
            {
                Worth.Nothing => "所以这个选择不会多赢。用 --find 换一个，或直说“没有”",
                Worth.Always => "一直这样做也差不多，所以它不用判断，不是要练的技巧",
                Worth.Often => "错开时机也差不多，所以赢在时不时做一下，不在时机准",
                _ => "比一直做和错开时机都好，时机真的有用",
            });
            if (strict && loosely) problems.Add("打强敌时，乱按会吃亏，“时机”要写清看到什么，不能写成随时都行");
            if (v.Worth == Worth.Always && !loosely && !strict) problems.Add($"不用等时机。写进“平时”，“选择”写“没有…”，“核对”写成“{rule.Before}；一直；{rule.Do}；{rule.Text}；{rule.Cost}”；想让玩家省事，也可以把“时机”写成“隔几秒一次，不用等信号”，或让能力自己做");
            if (v.Worth == Worth.Often && !loosely && !strict) problems.Add("时机不用准。“时机”写成“隔几秒一次，不用等信号”之类，别让玩家白白盯着");
            if (v.Worth > Worth.Always && v.Slow < v.Mindless + (v.With - v.Mindless) / 3) Console.WriteLine("  反应慢半拍好处就没了。时机最好换成更早看得到的信号");
            line = v.Worth switch { Worth.Nothing => "看准了做也不会多赢，图个变化", Worth.Often or Worth.Always => strict ? "做了更容易赢，打强敌要看准" : "做了更容易赢，早晚都行", _ => Plainly(v) ? "看准时机做，明显更容易赢" : "看准时机做，会好一点" };
            detail = $"{against} {v.Fights} 场：{Sum(v)}，错开时机赢 {v.Shifted * 100:F0}%";
        }
        foreach (string p in problems) Console.WriteLine("不符  " + p);
        if (problems.Count > 0) { Console.WriteLine("卡片还不能用，改好后再核对一次"); return false; }
        Console.WriteLine($"\n实测：{line}\n详情：{detail}");
        if (write)
        {
            Record(kit, line, detail, claim);
            Console.WriteLine($"已写进 {FileName}，游戏会把它给玩家看");
        }
        return true;
    }

    /// <summary>A card with this line says what the keys do and leaves it to the person to find out when.</summary>
    const string Open = "摸索";

    static void Record(string kit, string line, string detail, string claim)
    {
        string file = Path.Combine(kit, FileName);
        var kept = File.ReadAllLines(file).Where(l => !Regex.IsMatch(l.Trim(), "^(实测|详情|印记)[：:]")).Select(l => l.TrimEnd()).ToList();
        while (kept.Count > 0 && kept[^1] == "") kept.RemoveAt(kept.Count - 1);
        File.WriteAllText(file, string.Join("\n", kept.Append("实测：" + line).Append("详情：" + detail).Append("印记：" + Seal(kit, claim))) + "\n");
    }
}
