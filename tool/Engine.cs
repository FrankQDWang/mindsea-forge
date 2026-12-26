using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

// What the engine's own command line reports, see core/Tests~/Trials.cs.
sealed class Wound { public double Time { get; set; } public string By { get; set; } public double Damage { get; set; } }
sealed class Weapon
{
    public string File { get; set; }
    public string From { get; set; }
    public int Hits { get; set; }
    public double Damage { get; set; }
    public int NearMisses { get; set; }
    public double AverageSpeedNearFoe { get; set; }
}
sealed class Burst { public double Time { get; set; } public List<string> Reached { get; set; } }
sealed class Side
{
    public string Name { get; set; }
    public double Life { get; set; }
    public List<Wound> Wounds { get; set; } = new();
    public List<Weapon> Weapons { get; set; } = new();
    public int Casts { get; set; }
    public double SpellDamage { get; set; }
    public double ShieldSaved { get; set; }
    public double ShieldSpent { get; set; }
    public List<Burst> Bursts { get; set; } = new();
    public JsonElement Talismans { get; set; }      // lists of times in a duel, richer objects in a game record
    public double VeinHeld { get; set; }
    public double AverageQi { get; set; }
    public double OutOfQi { get; set; }
    public double OutOfForce { get; set; }
    // Only in records made by the game.
    public string PlayedBy { get; set; }
    public string SpellFrom { get; set; }
    public string BodyFrom { get; set; }
}
sealed class Fight
{
    public string Winner { get; set; }
    public bool Finished { get; set; }
    public string End { get; set; }
    public double Seconds { get; set; }
    public double AverageDistance { get; set; }
    public JsonElement LawOverrides { get; set; }
    public Side[] Sides { get; set; }
}

/// <summary>Runs duels in child processes of this same program, because the engine's bench keeps its options in statics.</summary>
static class Engine
{
    public const string Verb = "engine";
    static readonly ParallelOptions Four = new() { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };

    public static List<Fight> Duel(string a, string b, params string[] options)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string s in new[] { Verb, "duel", a, b, "--json" }.Concat(options)) start.ArgumentList.Add(s);
        using Process p = Process.Start(start);
        Task<string> error = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Stop((output + error.Result).Trim());
        return JsonSerializer.Deserialize<List<Fight>>(output);
    }

    /// <summary>Like Select, a few at a time, results in order.</summary>
    public static TOut[] Map<TIn, TOut>(IReadOnlyList<TIn> items, Func<TIn, TOut> work)
    {
        var results = new TOut[items.Count];
        try { Parallel.For(0, items.Count, Four, i => results[i] = work(items[i])); }
        catch (AggregateException e) { throw e.InnerExceptions.FirstOrDefault(x => x is Stop) ?? e; }
        return results;
    }
}
