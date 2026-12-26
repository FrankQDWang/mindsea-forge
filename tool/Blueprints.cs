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

    /// <summary>Whether any weapon is above 1 kg, where the rules for heavy weapons begin.</summary>
    public static bool Heavy(string kit) => Hands.Load(kit).Weapons.Any(w => Made(w).Mass > 1);

    /// <summary>The same weapon whatever it is called.</summary>
    public static string Print(string text)
    {
        try { return string.Join("\n", Rules.Read(text).ToString().Split('\n').Skip(1)); }
        catch (FormatException) { return text; }
    }

    // Flying ---------------------------------------------------------------------------

    /// <summary>From here on a weapon needs a run-up that a technique for flying swords does not take.</summary>
    const float Ponderous = 1.5f;

    /// <summary>How often the kit wins against the sparring partners, when it is flown by the usual pilot.</summary>
    static double Won(Loadout mine, List<string> foes)
    {
        const int rounds = 6;
        Loadout[] others = foes.Where(f => Kits.Name(f) != mine.Name).Select(Hands.Load).ToArray();
        return Engine.Map(Enumerable.Range(0, others.Length * rounds).ToArray(), i =>
        {
            int me = i & 1;
            Loadout foe = others[i / rounds];
            Arena w = me == 0 ? new Arena(Laws.Draft02, mine, foe) : new Arena(Laws.Draft02, foe, mine);
            Spawn.Place(w, 10 + i % rounds / 2);
            while (!w.Finished) w.Step(AgentPilot.Read(w, 0), AgentPilot.Read(w, 1));
            return w.Winner == me ? 1.0 : w.Winner < 0 ? .5 : 0;
        }).DefaultIfEmpty().Average();
    }

    /// <summary>Speaks up when a forged weapon does much worse than the plain sword its technique was written for.</summary>
    public static IEnumerable<string> Advice(string kit)
    {
        Loadout mine = Hands.Load(kit);
        for (int i = 0; i < mine.Weapons.Length; i++)
        {
            var made = mine.Weapons[i];
            if (made.Blueprint == null || made.Material.Mass > 1 || Made(made).Mass < Ponderous) continue;
            string file = $"{i + 1}{Extension}";
            Loadout plain = Loadout.FromFiles(mine.Name, Directory.GetFiles(kit).Where(f => Path.GetFileName(f) != file).Select(f => new KeyValuePair<string, string>(Path.GetFileName(f), File.ReadAllText(f))));
            List<string> foes = Kits.Sparring();
            double now = Won(mine, foes), before = Won(plain, foes);
            if (now < before - .15)
                yield return $"{i + 1} 号兵器重 {Made(made).Mass:0.#} 公斤，这把剑太重，这套飞法带不动：赢 {now:P0}，换成 1 公斤的飞剑赢 {before:P0}。照手册“给重剑写飞法”改";
        }
    }
}
