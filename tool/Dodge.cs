using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mindsea;
using V = System.Numerics.Vector3;

/// <summary>
/// A heavy blow is meant to be seen and walked away from. This plays the kit, left key down, at a person who only stands
/// there, and then every blow again with that person setting off 0.4 s after the weapon did, in each of ten directions.
/// It counts as avoidable when one of them takes away three quarters of the damage.
/// </summary>
static class Dodge
{
    const int React = 24, Window = 150, Far = 3;       // ticks, ticks, metres
    const float Rush = 3, Heavy = 3, Light = 6;        // m/s towards the person, kg, and the damage below which nobody needs to run

    /// <param name="Damage">Of a blow, the median.</param>
    /// <param name="Seconds">From setting off to the hit, the median.</param>
    public readonly record struct Blows(string File, int Count, double Damage, double Seconds, double Avoided);

    readonly record struct Blow(int Weapon, int Start, int Hit, float Damage);

    static readonly V[] Ways = Enumerable.Range(0, 8).Select(i => new V(MathF.Cos(i * MathF.PI / 4), 0, MathF.Sin(i * MathF.PI / 4))).Append(V.UnitY).Append(-V.UnitY).ToArray();

    public static List<Blows> Measure(Loadout mine)
    {
        int[] heavy = Enumerable.Range(0, mine.Weapons.Length).Where(i => Blueprints.Made(mine.Weapons[i]).Mass >= Heavy).ToArray();
        if (heavy.Length == 0) return new();
        var places = (from d in new[] { 8f, 10, 12, 14 } from h in new[] { 0f, 1.5f, 3 } select (d, h)).ToArray();
        var seen = Engine.Map(places, p => Watch(mine, p.d, p.h)).SelectMany((l, i) => l.Select(b => (Place: places[i], Blow: b))).ToArray();
        var left = Engine.Map(seen, s => Ways.Min(way => Again(mine, s.Place.d, s.Place.h, s.Blow, way)));
        return heavy.Select(i =>
        {
            var own = seen.Zip(left).Where(x => x.First.Blow.Weapon == i).ToArray();
            if (own.Length == 0) return default;
            double Middle(Func<Blow, double> of) => own.Select(x => of(x.First.Blow)).OrderBy(x => x).ElementAt(own.Length / 2);
            return new Blows($"{i + 1}.{mine.Weapons[i].Material.Id}.mind", own.Length, Middle(b => b.Damage), Middle(b => (b.Hit - b.Start) / 60.0), own.Average(x => x.Second <= x.First.Blow.Damage / 4 ? 1.0 : 0));
        }).Where(b => b.Count > 0).ToList();
    }

    static Arena Place(Loadout mine, float distance, float height)
    {
        var w = new Arena(Laws.Draft02, mine, new Loadout("走位的人", Array.Empty<Mindsea.Weapon>()));
        Spawn.Place(w, distance);
        w.B[0].P += height * V.UnitY;
        return w;
    }

    static void Step(Arena w, V move)
    {
        InputFrame a = AgentPilot.Read(w, 0);
        a.Cast = false;
        a.Focus = 1;
        w.Step(a, new InputFrame { Aim = V.UnitX, Move = move, Focus = 1 });
        w.HP[1] = w.Laws.Life;      // to see many blows
    }

    /// <summary>What weapon number i, from 0, did to the person in this tick.</summary>
    static float Hurt(Arena w, int i)
    {
        int body = 2 + 2 * i;
        float sum = 0;
        for (int k = 0; k < w.ImpactCount; k++)
        {
            Impact hit = w.Impacts[k];
            if (hit.Body == body && hit.Other == 1 || hit.Body == 1 && hit.Other == body) sum += hit.Damage;
        }
        return sum;
    }

    static List<Blow> Watch(Loadout mine, float distance, float height)
    {
        Arena w = Place(mine, distance, height);
        var found = new List<Blow>();
        int n = mine.Weapons.Length;
        int[] start = Enumerable.Repeat(-1, n).ToArray();
        while (w.Tick < 20 * 60 && !w.Finished)
        {
            Step(w, default);
            for (int i = 0; i < n; i++)
            {
                if (Blueprints.Made(mine.Weapons[i]).Mass < Heavy) continue;
                Body b = w.B[2 + 2 * i];
                V to = w.B[1].P - b.P;
                float closing = V.Dot(b.Velocity - w.B[1].Velocity, V.Normalize(to));
                float hurt = Hurt(w, i);
                if (hurt >= Light && start[i] >= 0 && w.Tick - start[i] <= Window)
                {
                    found.Add(new Blow(i, start[i], w.Tick, hurt));
                    start[i] = -1;
                }
                else if (closing < Rush) start[i] = -1;
                else if (start[i] < 0 && to.Length() > Far) start[i] = w.Tick;
            }
        }
        return found;
    }

    static float Again(Loadout mine, float distance, float height, Blow blow, V way)
    {
        Arena w = Place(mine, distance, height);
        float hurt = 0;
        while (w.Tick < blow.Hit + 30 && !w.Finished)
        {
            Step(w, w.Tick >= blow.Start + React ? way : default);
            if (w.Tick >= blow.Start) hurt += Hurt(w, blow.Weapon);
        }
        return hurt;
    }

    public static string Fact(Blows b) => $"{b.File} 的重击：每下约 {b.Damage:F0} 点，出手 {b.Seconds:F1} 秒后打中；对手看见 0.4 秒后走开，{b.Avoided:P0} 躲得掉";
}
