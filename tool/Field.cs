using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mindsea;
using V = System.Numerics.Vector3;

/// <summary>
/// What a field catches and whether raising it pays: the same fights against the partners, once with the spell key and
/// once without. The key goes down a quarter of a second after there is a reason, as it would under a person's finger.
/// </summary>
static class Field
{
    const int Rounds = 6;

    static readonly string[] Caught = { "对手", "对手的兵器", "自己", "自己的兵器" };

    /// <param name="Raised">Fields in a fight.</param>
    /// <param name="Inside">The share of fields that ever held each of the four in Caught.</param>
    /// <param name="Spent">The share that faded early, with nothing left to push with.</param>
    public readonly record struct Result(double Raised, double[] Inside, double Spent, double With, double Without, int Fights);

    public static bool In(string kit) => Directory.GetFiles(kit, "field.*.mind").Length > 0;

    /// <summary>The engine's frame for this side. Somebody with a field, a shield or a spell to feed needs time to see why.</summary>
    public static InputFrame Read(Arena w, int side, ref AgentPilot.Reaction reaction) =>
        w.HasField(side) || w.HasShield(side) || w.Charged(side) ? AgentPilot.Read(w, side, 1, reaction ??= new AgentPilot.Reaction()) : AgentPilot.Read(w, side);

    public static Result Measure(string kit, List<string> foes)
    {
        Loadout mine = Hands.Load(kit);
        Loadout[] others = foes.Where(f => Kits.Name(f) != Kits.Name(kit)).Select(Hands.Load).ToArray();
        int n = others.Length * Rounds;
        var fights = Engine.Map(Enumerable.Range(0, 2 * n).ToArray(), i => Fight(mine, others[i % n / Rounds], i % n, i < n));
        var with = fights.Take(n).ToArray();
        int raised = with.Sum(f => f.Raised);
        return new Result((double)raised / n, Caught.Select((_, k) => raised == 0 ? 0 : (double)with.Sum(f => f.Inside[k]) / raised).ToArray(),
            raised == 0 ? 0 : (double)with.Sum(f => f.Spent) / raised, with.Average(f => f.Won), fights.Skip(n).Average(f => f.Won), n);
    }

    static (double Won, int Raised, int[] Inside, int Spent) Fight(Loadout mine, Loadout foe, int seed, bool cast)
    {
        int me = seed & 1, raised = 0, spent = 0;
        Arena w = me == 0 ? new Arena(Laws.Draft02, mine, foe) : new Arena(Laws.Draft02, foe, mine);
        Spawn.Place(w, 8 + seed / 2 % 3 * 4);
        var random = new Random(3000 + seed);
        for (int side = 0; side < 2; side++)
        {
            var off = new V((float)random.NextDouble() * 4 - 2, (float)random.NextDouble() * 3, 0);
            for (int b = side; b < w.B.Length; b += 2) if (w.B[b] != null) w.B[b].P += off;
        }
        var reactions = new AgentPilot.Reaction[2];
        int[] inside = new int[4];
        bool[] now = new bool[4];
        while (!w.Finished)
        {
            InputFrame a = Read(w, 0, ref reactions[0]), b = Read(w, 1, ref reactions[1]);
            if (!cast) { if (me == 0) a.Cast = false; else b.Cast = false; }
            bool open = w.FieldOpen(me);
            if (open)
                for (int i = 0; i < w.B.Length; i++)
                    if (w.B[i] != null && (w.B[i].P - w.FieldAt[me]).LengthSquared() <= w.Laws.FieldRadius * w.Laws.FieldRadius)
                        now[((i & 1) == me ? 2 : 0) + (i < 2 ? 0 : 1)] = true;
            w.Step(a, b);
            if (open && w.FieldLeft[me] <= 0) spent++;
            if (!open || w.FieldOpen(me) && !w.Finished) continue;
            raised++;
            for (int k = 0; k < 4; k++) { if (now[k]) inside[k]++; now[k] = false; }
        }
        return (w.Winner == me ? 1 : w.Winner < 0 ? .5 : 0, raised, inside, spent);
    }

    public static string Fact(Result r) => $"场：每场放 {r.Raised:F1} 次，罩住过 {string.Join("，", Caught.Select((c, k) => $"{c} {r.Inside[k]:P0}"))}，{r.Spent:P0} 提前用光；" +
        $"和陪练打 {r.Fights} 场，放赢 {r.With:P0}，一直不放赢 {r.Without:P0}";

    public static IEnumerable<string> Advice(Result r)
    {
        if (r.Raised < .5) { yield return "场：几乎没有放出来过，多半是灵力总不够"; yield break; }
        if (r.Inside[0] < .3 && r.Inside[1] < .3) yield return "场：多半罩空了，对手和他的兵器都很少在里面。换个放法（self 或 aim），或配合会把对手留在附近的打法";
        if (r.With < r.Without - .1) yield return $"场：放了反而更容易输（{r.With:P0} 比 {r.Without:P0}）。常见原因是把自己的兵器也推慢了，见手册“场”";
    }
}
