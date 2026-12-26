using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mindsea;

/// <summary>
/// Weapons forged in the game. Inside a kit the blueprint of weapon 1 is "1.craft" and travels with it.
/// Writing blueprints here waits on the branch "forging" until the new rules of making are settled.
/// </summary>
static class Blueprints
{
    public const string Extension = ".craft";
    static Crafting Rules => Laws.Draft02.Crafting;

    /// <summary>The weapon a slot really holds. Its Material alone only says what the technique was written for.</summary>
    public static Material Made(Mindsea.Weapon w) => w.Blueprint == null ? w.Material : Rules.Make(w.Blueprint);

    /// <summary>The same weapon whatever it is called.</summary>
    public static string Print(string text)
    {
        try { return string.Join("\n", Rules.Read(text).ToString().Split('\n').Skip(1)); }
        catch (FormatException) { return text; }
    }

    // Flying ---------------------------------------------------------------------------

    /// <summary>The share of the time in which the moves ask for far more force than there is, against the sparring partners.</summary>
    public static double Strain(Loadout mine, List<string> foes)
    {
        Loadout[] others = foes.Where(f => Kits.Name(f) != mine.Name).Select(Hands.Load).ToArray();
        return Engine.Map(Enumerable.Range(0, others.Length * 2).ToArray(), i =>
        {
            int me = i & 1;
            Loadout foe = others[i / 2];
            Arena w = me == 0 ? new Arena(Laws.Draft02, mine, foe) : new Arena(Laws.Draft02, foe, mine);
            Spawn.Place(w, 10);
            int over = 0;
            while (!w.Finished)
            {
                w.Step(AgentPilot.Read(w, 0), AgentPilot.Read(w, 1));
                if (w.Strain[me] > 1.5f) over++;
            }
            return (double)over / w.Tick;
        }).DefaultIfEmpty().Average();
    }

    public static IEnumerable<string> Advice(string kit)
    {
        Loadout mine = Hands.Load(kit);
        double strain = Strain(mine, Kits.Sparring());
        if (strain <= .5) yield break;
        int heaviest = Enumerable.Range(0, mine.Weapons.Length).OrderByDescending(i => Made(mine.Weapons[i]).Mass).First();
        yield return $"{heaviest + 1} 号兵器重 {Made(mine.Weapons[heaviest]).Mass:0.#} 公斤，这把剑太重，这套飞法带不动：{strain:P0} 的时间推力不够。照手册“给重剑写飞法”改";
    }
}
