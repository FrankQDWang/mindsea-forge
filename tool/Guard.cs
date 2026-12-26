using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mindsea;
using V = System.Numerics.Vector3;

/// <summary>
/// In every kit the right key protects its owner. This measures whether it does: a partner's flying sword comes fast at a
/// person who stands still. A flying sword is too fast to wait for, so what counts is a guard that is up beforehand;
/// pressing 0.3 s after the sword starts, about as fast as somebody reacts, is only reported.
/// </summary>
static class Guard
{
    public const int Tries = 36;
    const int Start = 60, React = 18, Never = int.MaxValue;       // ticks
    static readonly int[] Speeds = { 16, 20, 26 };
    static readonly string[] Kinds = { "护罩", "自动护身", "手动盾", "让开" };

    public readonly record struct Kept(int Idle, int Raised, int Late);

    const string Partner = """
        mindsea/2
        speed num SPEED
        toward unit foe
        rush scale toward speed
        cut add rush drift
        ease num 3
        spot add home up
        slow scale spot ease
        rest add slow pilot
        want select held cut rest
        error sub want vel
        gain num 14
        force scale error gain
        push force
        """;

    /// <summary>How many of the swords do not reach the person: without the right key, with it down beforehand, and with it pressed late.</summary>
    public static Kept Measure(Loadout mine)
    {
        var tries = (from speed in Speeds from distance in new[] { 8f, 10, 12, 14 } from height in new[] { 0f, 2, 4 } from press in new[] { Never, 20, Start + React } select (speed, distance, height, press)).ToArray();
        var kept = Engine.Map(tries, t => (t.press, Kept: Fly(mine, t.speed, t.distance, t.height, t.press)));
        int Of(int press) => kept.Count(k => k.press == press && k.Kept);
        return new Kept(Of(Never), Of(20), Of(Start + React));
    }

    static bool Fly(Loadout mine, int speed, float distance, float height, int press)
    {
        var partner = new Loadout("陪练", new[] { new Mindsea.Weapon(Material.LightSword, Partner.Replace("SPEED", speed.ToString())) });
        var w = new Arena(Laws.Draft02, mine, partner);
        Spawn.Place(w, distance);
        w.B[0].P += height * V.UnitY;
        while (w.Tick < Start + 360 && !w.Finished)
        {
            V aim = V.Normalize(w.B[1].P - w.B[0].P);
            w.Step(new InputFrame { Aim = aim, Focus = 1, Alt = w.Tick >= press, Shield = w.Tick >= press }, new InputFrame { Aim = -aim, Focus = 1, Held = w.Tick >= Start });
            for (int i = 0; i < w.ImpactCount; i++)
            {
                Impact hit = w.Impacts[i];
                if (hit.Body != 3 && hit.Other != 3) continue;
                int other = hit.Body == 3 ? hit.Other : hit.Body;
                if (other == 0) return false;
                if (other >= 2) return true;
            }
        }
        return true;
    }

    public static string Fact(Kept g) => $"右键护身：提前按住，{Tries} 把飞来的快剑挡住或躲开 {g.Raised} 把；剑飞来 0.3 秒后才按是 {g.Late} 把；不按是 {g.Idle} 把";

    /// <param name="says">What the files say about the right key, or null.</param>
    public static IEnumerable<string> Advice(Kept g, string says)
    {
        if (g.Raised < Tries / 2)
            yield return $"右键：所有招式的右键都是保护自己，这一套按住了却护不住，{Tries} 把飞来的快剑只挡住或躲开 {g.Raised} 把，最好有一半。写法见手册“右键护身”";
        foreach (string s in Kind(says)) yield return s;
    }

    /// <summary>Whether the words about the right key say which kind of defence it is.</summary>
    public static IEnumerable<string> Kind(string says)
    {
        if (says != null && !Kinds.Any(says.Contains))
            yield return "右键：说明里没写是哪一种防御。写清是“护罩”“自动护身”“手动盾”，还是人“让开”，见手册“右键护身”";
    }
}
