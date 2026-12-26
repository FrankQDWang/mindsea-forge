using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mindsea;
using V = System.Numerics.Vector3;

/// <summary>
/// Plays a loadout the way people press its keys: one weapon selected, taps that count for 0.8 s, one key after
/// or on top of the other, and a quarter of a second to react. The engine's own bench only ever holds the left key.
/// </summary>
sealed class Hands
{
    public const int React = 15, Tap = 48;      // ticks

    /// <summary>The two mouse buttons as the game reads them, see PlayerControl in mindsea-arena.</summary>
    sealed class Keys
    {
        int leftUntil, rightUntil, tapped = -1000;
        public bool LeftDown, RightDown;
        // The newer of two taps counts, but a key that is really held stays on, so both can be on together.
        public void TapLeft(int t) { leftUntil = t + Tap; rightUntil = 0; }
        public void TapRight(int t) { rightUntil = t + Tap; leftUntil = 0; tapped = t; }
        public void DropTaps() { leftUntil = rightUntil = 0; }      // a tap was meant for the weapon in hand then
        public bool Left(int t) => LeftDown || t < leftUntil;
        public bool Right(int t) => RightDown || t < rightUntil;
        public bool Shield(Arena w, int side) => RightDown || w.Tick < tapped + Ward.Tap(w, side);
    }

    sealed class Way
    {
        public string Name;
        public Action<Hands, int> Press;        // called every tick with the time
        public bool Holds;                      // may simply mean not to strike
        public Func<Loadout, bool> Fits = _ => true;
    }

    public const string Saving = "按住左键，灵力快见底就松手";

    static readonly Way[] Ways =
    {
        new() { Name = "一直按住左键", Press = (h, t) => h.keys.LeftDown = true },
        new() { Name = "什么都不按", Press = (h, t) => { } },
        new() { Name = "左键时按时松", Press = (h, t) => h.keys.LeftDown = t % 120 < 72 },
        new() { Name = "来剑才点左键", Press = (h, t) => { if (h.Noticed(t)) h.keys.TapLeft(t); } },
        // Lets go when the bar is nearly empty and waits until a third of it is back.
        new() { Name = Saving, Press = (h, t) =>
        {
            h.saving = h.sawQi < (h.saving ? .35 : .15);
            h.keys.LeftDown = !h.saving;
        } },
        new() { Name = "来剑点左键，再点右键", Press = (h, t) =>
        {
            if (h.Noticed(t)) { h.keys.TapLeft(t); h.next = t + 45; }
            if (t == h.next) h.keys.TapRight(t);
        } },
        new() { Name = "按住左键，不时点右键", Press = (h, t) => { h.keys.LeftDown = true; if (t % 180 == 150) h.keys.TapRight(t); } },
        new() { Name = "按住左键，来剑点右键", Press = (h, t) => { h.keys.LeftDown = true; if (h.Noticed(t)) h.keys.TapRight(t); } },
        new() { Name = "一直按住右键", Holds = true, Press = (h, t) => h.keys.RightDown = true },
        new() { Name = "两个键乱点", Press = (h, t) =>
        {
            if (t < h.next) return;
            h.next = t + h.random.Next(15, 90);
            if (h.random.NextDouble() < .6) h.keys.TapLeft(t); else h.keys.TapRight(t);
        } },
        new() { Name = "点左键，来回换兵器", Fits = l => l.Weapons.Count(w => w.Technique != null && (Touch.Reads(w.Technique, "held") || Touch.Reads(w.Technique, "alt"))) > 1,       // the game does not let others be selected
            Press = (h, t) =>
        {
            if (t % 90 == 0) h.keys.TapLeft(t);
            if (t % 90 == 30) h.Switch();
        } },
    };

    readonly Way way;
    readonly Random random;
    readonly Keys keys = new();
    readonly Queue<bool> seen = new();
    readonly Queue<float> bar = new();
    double sawQi = 1;
    bool coming, noticed, saving;
    int next = -1, focus = 1;
    AgentPilot.Reaction reaction;

    Hands(Way way, int seed) { this.way = way; random = new Random(seed); }

    /// <summary>True once for each new thing that comes in, a reaction time after it could be seen.</summary>
    bool Noticed(int t) => noticed;

    void Switch() { focus = 3 - focus; keys.DropTaps(); }

    InputFrame Read(Arena w, int side)
    {
        InputFrame f = Field.Read(w, side, ref reaction);
        seen.Enqueue(w.Echo[side].Valid);
        bool now = seen.Count > React && seen.Dequeue();
        noticed = now && !coming;
        coming = now;
        bar.Enqueue(w.Qi[side] / w.Laws.Qi);
        if (bar.Count > React) sawQi = bar.Dequeue();
        way.Press(this, w.Tick);
        f.Held = keys.Left(w.Tick);
        f.Alt = keys.Right(w.Tick);
        f.Shield = keys.Shield(w, side);
        f.Focus = focus;
        return f;
    }

    public static Loadout Load(string kit) => Loadout.FromFiles(Kits.Name(kit), Directory.GetFiles(kit).Select(f => new KeyValuePair<string, string>(Path.GetFileName(f), File.ReadAllText(f))));

    public static void Try(string kit, List<string> foes)
    {
        const int rounds = 6;
        Loadout mine = Load(kit);
        if (mine.Problems(Laws.Draft02).Count > 0) throw new Stop($"{Kits.Name(kit)} 还不能上场，先用 forge check 看原因");
        Loadout[] others = foes.Where(f => Kits.Name(f) != Kits.Name(kit)).Select(Load).ToArray();
        if (others.Length == 0) throw new Stop("没有可以打的对手，同名的不算");
        int n = others.Length * rounds;
        Console.WriteLine($"{Kits.Name(kit)}，每种按法 {n} 场，对手是{Level}，只选中 1 号兵器，点一下算按住 0.8 秒，看到来剑后 0.25 秒才按");
        double usual = 0;
        var played = Ways.Where(w => w.Fits(mine)).ToDictionary(w => w, w => Engine.Map(Enumerable.Range(0, n).ToArray(), i => Fight(mine, others[i / rounds], i % rounds, w, i)));
        bool saves = played.First(p => p.Key.Name == Saving).Value.Average(f => f.Won) > Math.Max(played[Ways[0]].Average(f => f.Won), played[Ways[1]].Average(f => f.Won)) + .15;
        foreach (Way way in Ways.Where(w => w.Fits(mine)))
        {
            var fights = played[way];
            double won = fights.Average(f => f.Won), dry = fights.Average(f => f.Dry);
            if (way == Ways[0]) usual = won;
            if (way.Name == Saving && saves) { Console.WriteLine($"  {way.Name}：胜率 {won:P0}，靠灵脉赢 {fights.Average(f => f.Vein):P0}，灵力见底 {dry:P0}  ← 这套要看着灵力条打"); continue; }
            string note = way != Ways[1] && won < usual - .15 ? way.Holds ? "  ← 右键是收招不出手的，这样正常；别的要改" : "  ← 这样按会吃大亏" : way == Ways[1] && won > usual - .05 && !saves ? "  ← 不按也一样，左键没起作用" : "";
            Console.WriteLine($"  {way.Name}：胜率 {won:P0}，靠灵脉赢 {fights.Average(f => f.Vein):P0}，灵力见底 {dry:P0}{note}");
        }
    }

    public static bool Fit(string kit) => Load(kit).Problems(Laws.Draft02).Count == 0;

    /// <summary>The same fights for every loadout given the same opponents, so that versions can be compared.</summary>
    public static (double Steady, double Timed, int Fights) Score(string kit, List<string> foes)
    {
        const int rounds = 12;
        Loadout mine = Load(kit);
        Loadout[] others = foes.Select(Load).ToArray();
        if (others.Length == 0) throw new Stop("没有可以打的对手，同名的不算");
        int n = others.Length * rounds;
        double Won(string name) => Engine.Map(Enumerable.Range(0, n).ToArray(), i => Fight(mine, others[i / rounds], i % rounds, Ways.First(w => w.Name == name), i).Won).Average();
        return (Won("一直按住左键"), Won("来剑才点左键"), n);
    }

    /// <summary>Pressing nothing, holding the left key, and the way of pressing that wins most.</summary>
    public static (double Idle, double Held, double Best, string Way) Best(string kit, List<string> foes)
    {
        const int rounds = 12;
        Loadout mine = Load(kit);
        Loadout[] others = foes.Where(f => Kits.Name(f) != Kits.Name(kit)).Select(Load).ToArray();
        int[] all = Enumerable.Range(0, others.Length * rounds).ToArray();
        var rows = Ways.Where(w => w.Fits(mine)).Select(w => (w, Won: Engine.Map(all, i => Fight(mine, others[i / rounds], i % rounds, w, i).Won).Average())).ToList();
        var best = rows.OrderByDescending(r => r.Won).First();
        return (rows.First(r => r.w == Ways[1]).Won, rows.First(r => r.w == Ways[0]).Won, best.Won, best.w.Name);
    }

    public readonly record struct Feel(double Held, double Loose, double Timed, double Idle, double Vein, double Dry, double Seconds, double Rushed, double Strikes)
    {
        /// <summary>The mean of the ways in which people really press.</summary>
        public double Mean => (Held + Loose + Timed) / 3;
    }

    /// <summary>How a loadout does in the hands of a person: held down, on and off, tapped at a coming sword, and not at all.</summary>
    public static Feel Felt(string kit, List<string> foes, int rounds, int first)
    {
        Loadout mine = Load(kit);
        Loadout[] others = foes.Select(Load).ToArray();
        int[] all = Enumerable.Range(0, others.Length * rounds).ToArray();
        (double Won, double Vein, double Dry, double Seconds, int Hits)[] Go(string name) => Engine.Map(all, i => Fight(mine, others[i / rounds], i % rounds, Ways.First(w => w.Name == name), first + i)).ToArray();
        var held = Go("一直按住左键");
        double[] seconds = held.Select(f => f.Seconds).OrderBy(s => s).ToArray();
        return new Feel(held.Average(f => f.Won), Go("左键时按时松").Average(f => f.Won), Go("来剑才点左键").Average(f => f.Won), Go("什么都不按").Average(f => f.Won),
            held.Average(f => f.Vein), held.Average(f => f.Dry), seconds[seconds.Length / 2], seconds[seconds.Length / 20], held.Sum(f => f.Hits) * 60 / held.Sum(f => f.Seconds));
    }

    public static readonly string[] Levels = { "入门", "普通", "高手" };
    /// <summary>How well the opponent plays, as in the game's menu.</summary>
    public static string Level = "高手";

    // The same numbers as AgentControl in mindsea-arena.
    public static InputFrame Rival(Arena w, int side, int level)
    {
        InputFrame f = AgentPilot.Read(w, side);
        if (level == 2) return f;
        float now = w.Tick * Arena.Dt, since = now - (level == 0 ? 4 : 2);
        f.Held = since >= 0 && since % (level == 0 ? 6 : 3.5f) < (level == 0 ? .7f : 1.4f);
        f.Cast &= level == 1 && now >= 6;
        return f;
    }

    static (double Won, double Vein, double Dry, double Seconds, int Hits) Fight(Loadout mine, Loadout foe, int round, Way way, int seed)
    {
        int seat = round & 1, level = Array.IndexOf(Levels, Level);
        Arena w = seat == 0 ? new Arena(Laws.Draft02, mine, foe) : new Arena(Laws.Draft02, foe, mine);
        Spawn.Place(w, 8 + round / 2 % 3 * 4);
        var random = new Random(1000 + seed);
        for (int side = 0; side < 2; side++)
        {
            var off = new V((float)random.NextDouble() * 4 - 2, (float)random.NextDouble() * 3, 0);
            for (int b = side; b < w.B.Length; b += 2) if (w.B[b] != null) w.B[b].P += off;
        }
        var hands = new Hands(way, seed);
        int empty = 0;
        while (!w.Finished)
        {
            InputFrame a = hands.Read(w, seat), b = Rival(w, 1 - seat, level);
            w.Step(seat == 0 ? a : b, seat == 0 ? b : a);
            if (w.Qi[seat] < Laws.Draft02.Qi * .05f) empty++;
        }
        bool won = w.Winner == seat, vein = won && w.VeinHeld[seat] >= Laws.Draft02.VeinTicks;
        return (won ? 1 : w.Winner < 0 ? .5 : 0, vein ? 1 : 0, (double)empty / w.Tick, w.Tick / 60.0, w.Hits[1 - seat]);
    }
}
