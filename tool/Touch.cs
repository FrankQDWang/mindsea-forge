using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mindsea;
using V = System.Numerics.Vector3;

/// <summary>
/// Measures what the keys really change. The same fight is played twice up to one moment, then with and without
/// the key for one more second, so whatever differs afterwards comes from the key.
/// </summary>
static class Touch
{
    const int Window = 60, Long = 150, Moments = 6, First = 90, Between = 110;      // ticks
    const int Nobody = 3;                                               // selects no weapon, so none hears the keys
    const float Apart = .5f;                                            // m, less than this nobody sees

    /// <summary>Shares of the moments, except the hits per minute.</summary>
    public sealed class Weapon
    {
        public string File;
        public bool ReadsLeft, ReadsRight;
        public double Press, Release, Right, RightOnLeft;       // how often the weapon goes somewhere else within a second
        public int Strikes;                                     // moments with the weapon on its way to the foe
        public double HitAfterRelease, HitWhenKept;             // of those, how often it still hits
        public double IdleHits, HeldHits;                       // per minute
        public double Lost;                                     // share of the time too far from its owner to be controlled
        // The right key while the left is down and the weapon is on its way to the foe.
        public double RightWait;                                // seconds until half of the presses show, long if they never do
        public double RightTapLost;                             // share of taps that change nothing at all
    }

    public sealed class Result
    {
        public List<Weapon> Weapons = new();
        public bool HasBody;
        public double Obeys;        // share of the time the pilot is told to go where the movement keys point
    }

    [Flags] enum Key { None = 0, Left = 1, Right = 2 }

    readonly record struct Seen(V[] Path, bool Striking, bool Hit, int Hits, int Ticks);

    public static Result Measure(string kit)
    {
        Loadout mine = Hands.Load(kit);
        Loadout[] foes = Kits.Sparring().Where(f => Kits.Name(f) != Kits.Name(kit)).Select(Hands.Load).ToArray();
        var result = new Result { HasBody = mine.Body != null };
        var spots = (from foe in foes from moment in Enumerable.Range(0, Moments) select (foe, at: First + moment * Between)).ToArray();
        for (int slot = 0; slot < mine.Weapons.Length; slot++)
        {
            string script = mine.Weapons[slot].Technique;
            if (script == null) continue;
            var weapon = new Weapon { File = $"{slot + 1}.{mine.Weapons[slot].Material.Id}.mind", ReadsLeft = Reads(script, "held"), ReadsRight = Reads(script, "alt") };
            result.Weapons.Add(weapon);
            int focus = slot + 1;
            var rows = Engine.Map(spots, s =>
            {
                // The body and the spell hear the keys as well. To see what the weapon itself does with a key, the key
                // stays down in both runs and only one of them has the weapon selected.
                Seen Go(Key down, bool before, bool after) => Play(mine, s.foe, focus, down, down, before, after, s.at);
                Seen idle = Go(Key.Left, false, false), kept = Go(Key.Left, true, true), still = Go(Key.Right, false, false);
                return (idle, kept, still, press: Go(Key.Left, false, true), release: Go(Key.Left, true, false), right: Go(Key.Right, false, true),
                        over: Play(mine, s.foe, focus, Key.Left, Key.Left | Key.Right, true, true, s.at), s);
            }).Where(r => r.idle.Path != null && r.kept.Path != null).ToArray();
            if (rows.Length == 0) continue;
            double Share(IEnumerable<(Seen, Seen)> pairs) => pairs.Select(p => Differ(p.Item1, p.Item2) ? 1.0 : 0).DefaultIfEmpty().Average();
            weapon.Press = Share(rows.Select(r => (r.idle, r.press)));
            weapon.Release = Share(rows.Select(r => (r.kept, r.release)));
            weapon.Right = Share(rows.Where(r => r.still.Path != null).Select(r => (r.still, r.right)));
            weapon.RightOnLeft = Share(rows.Select(r => (r.kept, r.over)));
            var strikes = rows.Where(r => r.kept.Striking).ToArray();
            weapon.Strikes = strikes.Length;
            if (strikes.Length > 0)
            {
                weapon.HitWhenKept = strikes.Average(r => r.kept.Hit ? 1.0 : 0);
                weapon.HitAfterRelease = strikes.Average(r => r.release.Hit ? 1.0 : 0);
                if (weapon.ReadsRight && weapon.ReadsLeft)
                {
                    var late = Engine.Map(strikes, r =>
                    {
                        Seen Go(Key after, int hold) => Play(mine, r.s.foe, focus, Key.Left, after, true, true, r.s.at, Long, hold);
                        Seen plain = Go(Key.Left, Long);
                        return (Held: Apartness(plain, Go(Key.Left | Key.Right, Long)), Tap: Apartness(plain, Go(Key.Left | Key.Right, Hands.Tap)));
                    });
                    weapon.RightWait = late.Select(l => l.Held).OrderBy(t => t).ElementAt(late.Length / 2) / 60.0;
                    weapon.RightTapLost = late.Average(l => l.Tap >= Long ? 1.0 : 0);
                }
            }
            weapon.IdleHits = rows.Sum(r => r.idle.Hits) * 3600.0 / rows.Sum(r => r.idle.Ticks);
            weapon.HeldHits = rows.Sum(r => r.kept.Hits) * 3600.0 / rows.Sum(r => r.kept.Ticks);
        }
        var walks = Engine.Map(foes, foe => Steered(mine, foe));
        if (result.HasBody) result.Obeys = walks.Average(w => w.Obeys);
        for (int i = 0; i < mine.Weapons.Length; i++)
            foreach (Weapon w in result.Weapons.Where(w => w.File.StartsWith($"{i + 1}."))) w.Lost = walks.Average(k => k.Lost[i]);
        return result;
    }

    public static bool Reads(string script, string name) => Regex.IsMatch(Regex.Replace(script, "#.*", ""), $@"\b{name}\b");

    static bool Differ(Seen a, Seen b) => a.Path.Zip(b.Path, (p, q) => (p - q).Length()).Any(d => d > Apart);

    /// <summary>Ticks until two runs are visibly apart, or Long if they never are.</summary>
    static int Apartness(Seen a, Seen b)
    {
        for (int i = 0; i < Math.Min(a.Path.Length, b.Path.Length); i++) if ((a.Path[i] - b.Path[i]).Length() > Apart) return i;
        return Long;
    }

    static Arena Start(Loadout mine, Loadout foe)
    {
        var w = new Arena(Laws.Draft02, mine, foe);
        Spawn.Place(w, 10);
        w.B[2].P += new V(.3f, .5f, 0);
        return w;
    }

    static Seen Play(Loadout mine, Loadout foe, int focus, Key before, Key after, bool heardBefore, bool heardAfter, int at, int window = Window, int hold = int.MaxValue)
    {
        Arena w = Start(mine, foe);
        int blade = 2 * focus, hits = 0;
        bool striking = false, hit = false;
        var path = new List<V>(Window);
        while (w.Tick < at + window && !w.Finished)
        {
            if (w.Tick == at)
            {
                V to = w.B[1].P - w.B[blade].P;
                striking = to.Length() < 10 && V.Dot(V.Normalize(to), w.B[blade].Velocity - w.B[1].Velocity) > 6;
            }
            InputFrame f = AgentPilot.Read(w, 0);
            Key now = w.Tick < at ? before : after;
            f.Held = (now & Key.Left) != 0;
            f.Alt = (now & Key.Right) != 0 && (w.Tick < at || w.Tick - at < hold);
            f.Focus = (w.Tick < at ? heardBefore : heardAfter) ? focus : Nobody;
            bool late = w.Tick >= at;
            w.Step(f, AgentPilot.Read(w, 1));
            for (int i = 0; i < w.ImpactCount; i++)
                if (w.Impacts[i].Body == 1 && w.Impacts[i].Other == blade && w.Impacts[i].Damage > 0) { hits++; hit |= late; }
            if (late) path.Add(w.B[blade].P);
        }
        return new Seen(path.Count == 0 ? null : path.ToArray(), striking, hit, hits, w.Tick);
    }

    /// <summary>Walks about with the left key down.</summary>
    static (double Obeys, double[] Lost) Steered(Loadout mine, Loadout foe)
    {
        Arena w = Start(mine, foe);
        var random = new Random(5);
        V go = V.UnitX;
        int own = 0, all = 0;
        var lost = new double[mine.Weapons.Length];
        while (w.Tick < 900 && !w.Finished)
        {
            if (w.Tick % 90 == 0)
            {
                double turn = random.NextDouble() * Math.Tau;
                go = new V((float)Math.Cos(turn), 0, (float)Math.Sin(turn));
            }
            InputFrame f = AgentPilot.Read(w, 0);
            f.Move = go;
            f.Focus = 1;
            w.Step(f, AgentPilot.Read(w, 1));
            all++;
            if ((w.MoveCommand[0] - go).Length() < .3f) own++;
            for (int i = 0; i < lost.Length; i++) if ((w.B[2 + 2 * i].P - w.B[0].P).Length() > w.Laws.LinkRange) lost[i]++;
        }
        return ((double)own / Math.Max(all, 1), lost.Select(n => n / Math.Max(all, 1)).ToArray());
    }

    // Saying it ------------------------------------------------------------------------

    const double Rare = .05;

    public static IEnumerable<(string Label, string Text)> Facts(Weapon w)
    {
        if (w.ReadsLeft)
        {
            yield return ("左键", $"按下后一秒内，剑路会变的占 {w.Press:P0}；按住时每分钟打中 {w.HeldHits:F0} 次");
            yield return ("松开", $"松手后一秒内，剑路会变的占 {w.Release:P0}；一直不按每分钟打中 {w.IdleHits:F0} 次" +
                (w.Strikes >= 4 ? $"；冲到半路松手，还会打中 {w.HitAfterRelease:P0}（不松手 {w.HitWhenKept:P0}）" : ""));
        }
        if (w.ReadsRight) yield return ("右键", $"单独按，剑路会变的占 {w.Right:P0}；按住左键时加按，占 {w.RightOnLeft:P0}" + (w.ReadsLeft && w.Strikes >= 4 ?
            $"；剑冲到半路时加按，一般要 {(w.RightWait >= Long / 60.0 ? $"超过 {Long / 60.0:F1}" : w.RightWait.ToString("F1"))} 秒才看得出，只点一下则有 {w.RightTapLost:P0} 毫无反应" : ""));
        if (!w.ReadsLeft && !w.ReadsRight) yield return ("自动", $"两个键都不听；每分钟打中 {w.IdleHits:F0} 次");
    }

    const double OftenLost = .12;       // a sword on its way to the foe is out of reach now and then when its owner runs off

    /// <summary>Where the words a player reads do not fit what the keys do, or the keys do nothing.</summary>
    public static IEnumerable<string> Mismatches(Weapon w, Func<string, string> says)
    {
        if (w.ReadsLeft && w.Press < Rare && w.Release < Rare)
            yield return $"{w.File}：写了 held，但实测按不按左键，剑路几乎不变（按下 {w.Press:P0}，松开 {w.Release:P0}）。让左键真正起作用，或改写成“# 自动：…”";
        if (w.Lost > OftenLost)
            yield return $"{w.File}：有 {w.Lost:P0} 的时间离主人超过 24 米，这时它失控，按什么都没用。让它飞远了自己往回飞，写法见手册“别飞丢”";
        if (w.ReadsRight && w.Right < Rare && w.RightOnLeft < Rare)
            yield return $"{w.File}：写了 alt，但实测按右键，剑路几乎不变。检查它的条件是不是从没成立";
        string loose = says("松开") ?? "";
        if (w.ReadsLeft && w.Strikes >= 4 && w.HitWhenKept > 0 && w.HitAfterRelease >= .6 * w.HitWhenKept && !Regex.IsMatch(loose, "完|继续|照样|仍|收不回"))
            yield return $"{w.File}：剑冲到半路时松手，照样会打中（{w.HitAfterRelease:P0}，不松手是 {w.HitWhenKept:P0}），“松开”却没说。例如写成“这一下打完，再……”";
        // A right key that strikes sooner has nothing to change while the weapon already strikes.
        if (w.ReadsLeft && w.ReadsRight && w.Strikes >= 4 && w.RightWait > .4 && !Regex.IsMatch(says("右键") ?? "", "完|提前|不等|主动"))
            yield return $"{w.File}：剑冲到半路时按右键，一般要 {w.RightWait:F1} 秒才起作用{(w.RightTapLost > .3 ? $"，只点一下有 {w.RightTapLost:P0} 毫无反应" : "")}，“右键”却没说。让右键能打断这一下，或写成“先刺完这一下，再……”";
        if (w.ReadsLeft && w.IdleHits >= 3 && w.IdleHits >= .5 * w.HeldHits && !Regex.IsMatch(loose, "[追刺砍砸劈斩切穿撞]|出击|出剑|反击"))
            yield return $"{w.File}：不按键也会自己打人（每分钟 {w.IdleHits:F0} 次，按住是 {w.HeldHits:F0} 次），“松开”却没说";
    }
}
