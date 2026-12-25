using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mindsea;
using V = System.Numerics.Vector3;

/// <summary>Plays a loadout the way people press its keys. The engine's own bench only ever holds the left one.</summary>
sealed class Hands
{
    static readonly string[] Ways = { "一直按左键", "左键时按时松", "再加：每三秒点一下右键", "再加：来剑才按右键", "两个键都乱按" };
    const int Rounds = 6;

    readonly int way;
    readonly Random random;
    readonly Queue<bool> seen = new();
    int leftUntil, rightUntil;
    bool left = true, right;

    Hands(int way, int seed) { this.way = way; random = new Random(seed); }

    InputFrame Read(Arena w, int side)
    {
        InputFrame f = AgentPilot.Read(w, side, way == 1 ? .6f : 1);
        int t = w.Tick;
        seen.Enqueue(w.Echo[side].Valid);
        bool noticed = seen.Count > 15 && seen.Dequeue();       // people need a quarter of a second
        if (way == 2) f.Alt = t % 180 >= 160;
        if (way == 3)
        {
            if (noticed) rightUntil = t + 18;
            f.Alt = t < rightUntil;
        }
        if (way == 4)
        {
            if (t >= leftUntil) { left = random.NextDouble() < .65; leftUntil = t + random.Next(12, 90); }
            if (t >= rightUntil) { right = random.NextDouble() < .3; rightUntil = t + random.Next(12, 60); }
            f.Held = left;
            f.Alt = right;
        }
        return f;
    }

    static Loadout Load(string kit) => Loadout.FromFiles(Kits.Name(kit), Directory.GetFiles(kit).Select(f => new KeyValuePair<string, string>(Path.GetFileName(f), File.ReadAllText(f))));

    public static void Try(string kit, List<string> foes)
    {
        Loadout mine = Load(kit);
        if (mine.Problems(Laws.Draft02).Count > 0) throw new Stop($"{Kits.Name(kit)} 还不能上场，先用 forge check 看原因");
        Loadout[] others = foes.Where(f => f != kit).Select(Load).ToArray();
        if (others.Length == 0) throw new Stop("没有对手可打");
        Console.WriteLine($"{Kits.Name(kit)}，每种按法 {others.Length * Rounds} 场");
        double usual = 0;
        for (int way = 0; way < Ways.Length; way++)
        {
            double won = 0, dry = 0;
            object gate = new();
            int current = way;
            Engine.Map(Enumerable.Range(0, others.Length * Rounds).ToArray(), i =>
            {
                var (score, empty) = Fight(mine, others[i / Rounds], i % Rounds, current, i);
                lock (gate) { won += score; dry += empty; }
                return 0;
            });
            won /= others.Length * Rounds;
            dry /= others.Length * Rounds;
            if (way == 0) usual = won;
            string warning = way > 0 && won < usual - .15 ? "  ← 这样按会吃大亏" : "";
            Console.WriteLine($"  {Ways[way]}：胜率 {won:P0}，灵力见底 {dry:P0}{warning}");
        }
    }

    static (double Won, double Dry) Fight(Loadout mine, Loadout foe, int round, int way, int seed)
    {
        int seat = round & 1;
        Arena w = seat == 0 ? new Arena(Laws.Draft02, mine, foe) : new Arena(Laws.Draft02, foe, mine);
        Spawn.Place(w, 8 + round / 2 * 4);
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
            InputFrame a = hands.Read(w, seat), b = AgentPilot.Read(w, 1 - seat, 1);
            w.Step(seat == 0 ? a : b, seat == 0 ? b : a);
            if (w.Qi[seat] < Laws.Draft02.Qi * .05f) empty++;
        }
        return (w.Winner < 0 ? .5 : w.Winner == seat ? 1 : 0, (double)empty / w.Tick);
    }
}
