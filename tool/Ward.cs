using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Mindsea;

/// <summary>
/// The shield of qi and the spell that is fed before it flies. In the game the right mouse key raises the shield:
/// a tap keeps it up for half a second, or three when it covers all sides, holding the key for as long as it is held, and the weapons strike on.
/// A shield gathered on one side tires: it pays to raise it when a sword comes, not to leave it up.
/// </summary>
static class Ward
{
    public const string ShieldFile = "shield.self.mind", ChargeFile = "spell.charge.mind";
/// <summary>How long a tap keeps the shield up, in ticks. The game looks at where the shield is gathered, too.</summary>
    public static int Tap(Arena w, int side) => w.ShieldAt[side].Length() > .05f ? 30 : 180;
    const int Rounds = 6, Late = 15;       // ticks to see it and press

    /// <summary>Whether the right key does something to the shield. Its script reads that key as "held".</summary>
    public static bool Hears(Loadout l) => l.Shield != null && Touch.Reads(l.Shield, "held");
    public static bool Hears(string kit) => File.Exists(Path.Combine(kit, ShieldFile)) && Touch.Reads(File.ReadAllText(Path.Combine(kit, ShieldFile)), "held");

    /// <summary>Whether the shield can gather on one side. An even one says "push zero".</summary>
    public static bool Gathers(string kit) => File.Exists(Path.Combine(kit, ShieldFile)) && !File.ReadLines(Path.Combine(kit, ShieldFile)).Any(l => string.Join(" ", l.Split('#')[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries)) == "push zero");

    /// <summary>The spell key of somebody who chose this moment for it: held until the spell is full.</summary>
    public static bool Cast(Arena w, int side, bool wants)
    {
        int spell = w.SpellIndex(side);
        if (spell < 0) return false;
        return w.Feeding(side) ? w.SpellCharge[side] < 1 : wants && w.B[spell] == null && w.Tick >= w.SpellReadyAt[side];
    }

    /// <summary>Something of the other side flies at this person: within fifteen metres, at five metres a second or more.</summary>
    public static bool Coming(Arena w, int side)
    {
        for (int k = 3 - side; k < w.B.Length; k += 2)
        {
            if (w.B[k] == null) continue;
            Vector3 way = w.B[side].P - w.B[k].P;
            float far = way.Length();
            if (far < 15 && Vector3.Dot(w.B[k].Velocity - w.B[side].Velocity, way) > 5 * far) return true;
        }
        return false;
    }

    /// <param name="Saved">The share of the wounds from the other side that the shield took.</param>
    /// <param name="Spent">Qi a second.</param>
    /// <param name="Long">The share of fights that went on to the time limit.</param>
    public readonly record struct Way(double Won, double Saved, double Spent, double Long);

    /// <summary>The same fights with the left key down: without the shield, with it, tapping when a sword sets off at the person, and with the right key down all the time.</summary>
    public static (Way Without, Way With, Way Timed, Way Held, int Fights) Measure(string kit, List<string> foes)
    {
        Loadout mine = Hands.Load(kit), bare = new(mine.Name, mine.Weapons, mine.Body, mine.Spell, mine.Talismans, mine.Field, mine.FieldOnSelf, null, mine.Charged);
        Loadout[] others = foes.Where(f => Kits.Name(f) != Kits.Name(kit)).Select(Hands.Load).ToArray();
        int n = others.Length * Rounds;
        Way Play(Loadout l, bool? right)
        {
            var fights = Engine.Map(Enumerable.Range(0, n).ToArray(), i => Fight(l, others[i / Rounds], i, right));
            double hurt = fights.Sum(f => f.Hurt), saved = fights.Sum(f => f.Saved);
            return new Way(fights.Average(f => f.Won), saved / Math.Max(1, hurt + saved), fights.Sum(f => f.Spent) / fights.Sum(f => f.Seconds), fights.Average(f => f.Long ? 1.0 : 0));
        }
        bool hears = Hears(mine);
        return (Play(bare, false), Play(mine, false), hears ? Play(mine, null) : default, hears ? Play(mine, true) : default, n);
    }

    static (double Won, double Hurt, double Saved, double Spent, double Seconds, bool Long) Fight(Loadout mine, Loadout foe, int seed, bool? right)
    {
        int me = seed & 1;
        Arena w = me == 0 ? new Arena(Laws.Draft02, mine, foe) : new Arena(Laws.Draft02, foe, mine);
        Spawn.Place(w, 8 + seed / 2 % 3 * 4);
        AgentPilot.Reaction own = new(), other = new();
        double hurt = 0;
        int since = 0, tapped = -1000;
        while (!w.Finished)
        {
            InputFrame a = AgentPilot.Read(w, me, 1, own), b = AgentPilot.Read(w, 1 - me, 1, other);
            since = Coming(w, me) ? since + 1 : 0;
            if (since == Late) tapped = w.Tick;
            a.Shield = right ?? (w.Tick < tapped + Tap(w, me) || since >= Late);
            if (me == 0) w.Step(a, b); else w.Step(b, a);
            for (int i = 0; i < w.ImpactCount; i++) if (w.Impacts[i].Body == me && w.Impacts[i].Other % 2 != me && w.Impacts[i].Other >= 0) hurt += w.Impacts[i].Damage;
        }
        return (w.Winner < 0 ? .5 : w.Winner == me ? 1 : 0, hurt, w.ShieldSaved[me], w.ShieldSpent[me], w.Tick / 60.0, w.Tick >= w.Laws.MatchTicks);
    }

    public static IEnumerable<string> Facts((Way Without, Way With, Way Timed, Way Held, int Fights) m, bool hears)
    {
        yield return $"灵盾：和陪练打 {m.Fights} 场，不带盾赢 {m.Without.Won:P0}，打满三分钟的占 {m.Without.Long:P0}";
        string Say(Way w) => $"赢 {w.Won:P0}，挡掉 {w.Saved:P0} 的伤，每秒花 {w.Spent:F0} 灵力，打满三分钟的占 {w.Long:P0}";
        if (m.With.Spent > 1) yield return $"  不按右键：{Say(m.With)}";
        if (hears) yield return $"  剑一朝你飞来就点右键：{Say(m.Timed)}";
        if (hears) yield return $"  一直按住右键：{Say(m.Held)}";
    }

    public static IEnumerable<string> Advice((Way Without, Way With, Way Timed, Way Held, int Fights) m, bool hears)
    {
        Way up = !hears ? m.With : m.Timed.Won > m.Held.Won ? m.Timed : m.Held;
        double most = Math.Max(up.Saved, m.Held.Saved);
        if (most < .1) yield return $"{ShieldFile}：撑着也只挡掉 {most:P0} 的伤，多半堆错了方向，或灵力不够撑";
        if (up.Won < m.Without.Won - .1) yield return $"{ShieldFile}：撑着只赢 {up.Won:P0}，不带盾赢 {m.Without.Won:P0}，灵力都花在盾上了。少堆一点到前面，或让玩家看准了才撑";
        if (up.Long > m.Without.Long + .2) yield return $"{ShieldFile}：撑着时 {up.Long:P0} 的对局打满三分钟，不带盾是 {m.Without.Long:P0}，拖得太久";
    }
}
