using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>Trying loadouts out and saying in words what happened.</summary>
static class Reports
{
    static double Mean(IEnumerable<double> values) => values.DefaultIfEmpty().Average();

    static (Side Me, Side Foe) Sides(Fight fight, string name) => fight.Sides[0].Name == name ? (fight.Sides[0], fight.Sides[1]) : (fight.Sides[1], fight.Sides[0]);

    /// <summary>The largest single wound, which tells whether a fight can end before anyone reacts.</summary>
    static double Hardest(IEnumerable<Side> hit) => hit.SelectMany(s => s.Wounds).Select(w => w.Damage).DefaultIfEmpty().Max();

    static string HurtBy(IEnumerable<Side> sides, int fights) => string.Join("，", sides.SelectMany(s => s.Wounds).GroupBy(w => w.By)
        .Select(g => (By: g.Key, Damage: g.Sum(w => w.Damage) / fights)).OrderByDescending(x => x.Damage).Select(x => $"{x.By} {x.Damage:F0}"));

    static string[] HoldOption(string hold) => hold == null ? Array.Empty<string>() : new[] { "--hold", hold };

    // Trying ---------------------------------------------------------------------------

    static readonly Dictionary<string, string> Reached = new()
    {
        ["foe pilot"] = "对手", ["foe weapon"] = "对手的兵器", ["foe spell"] = "对手的灵团", ["own weapon"] = "自己的兵器", ["own pilot"] = "自己",
    };

    static (int Won, int Lost, int Total, string Text, List<Weapon> Weapons) Report(string name, string foe, List<Fight> fights)
    {
        var pairs = fights.Select(f => Sides(f, name)).ToList();
        int n = fights.Count, won = fights.Count(f => f.Winner == name), lost = fights.Count(f => f.Winner == foe);
        var text = new List<string>
        {
            $"对 {foe}：{won} 胜 {lost} 负 {n - won - lost} 平，平均 {Mean(fights.Select(f => f.Seconds)):F0} 秒，" +
            $"剩余生命 {Mean(pairs.Select(p => p.Me.Life)):F0} 比 {Mean(pairs.Select(p => p.Foe.Life)):F0}，最重一击打掉 {Hardest(pairs.Select(p => p.Foe)):F0}",
        };
        double mine = Mean(pairs.Select(p => p.Me.VeinHeld)), theirs = Mean(pairs.Select(p => p.Foe.VeinHeld));
        if (Math.Max(mine, theirs) >= 1)
            text.Add($"  独占灵脉：平均 {mine:F0} 秒比 {theirs:F0} 秒，靠它赢 {fights.Count(f => f.End == "vein" && f.Winner == name)} 场、输 {fights.Count(f => f.End == "vein" && f.Winner == foe)} 场");
        for (int i = 0; i < pairs[0].Me.Weapons.Count; i++)
        {
            var ws = pairs.Select(p => p.Me.Weapons[i]).ToList();
            text.Add($"  {ws[0].File}：每场命中 {Mean(ws.Select(w => (double)w.Hits)):F1} 次、伤害 {Mean(ws.Select(w => w.Damage)):F0}，" +
                     $"擦过未中 {Mean(ws.Select(w => (double)w.NearMisses)):F1} 次，靠近对手时平均 {Mean(ws.Select(w => w.AverageSpeedNearFoe)):F0} m/s");
        }
        double casts = Mean(pairs.Select(p => (double)p.Me.Casts));
        if (casts > 0)
        {
            var bursts = pairs.SelectMany(p => p.Me.Bursts).ToList();
            var reach = bursts.SelectMany(b => b.Reached.Distinct()).GroupBy(r => r).Select(g => $"{Reached.GetValueOrDefault(g.Key, g.Key)} {(double)g.Count() / bursts.Count:P0}").ToList();
            text.Add($"  法术：每场施法 {casts:F1} 次、伤害 {Mean(pairs.Select(p => p.Me.SpellDamage)):F0}，炸到：{(reach.Count > 0 ? string.Join("，", reach) : "什么都没有")}");
        }
        if (pairs.Any(p => p.Me.ShieldSpent > 0)) text.Add($"  灵盾：每场挡下 {Mean(pairs.Select(p => p.Me.ShieldSaved)):F0} 点伤，花 {Mean(pairs.Select(p => p.Me.ShieldSpent)):F0} 灵力（来剑近身时按着右键）");
        for (int i = 0; i < pairs[0].Me.Talismans.GetArrayLength(); i++)
            text.Add($"  符咒 {i + 1}：每场触发 {Mean(pairs.Select(p => (double)p.Me.Talismans[i].GetArrayLength())):F1} 次");
        string hurt = HurtBy(pairs.Select(p => p.Me), n);
        if (hurt != "") text.Add("  受伤来自：" + hurt);
        text.Add($"  灵力平均 {Mean(pairs.Select(p => p.Me.AverageQi)):P0}，耗尽的时间占 {Mean(pairs.Select(p => p.Me.OutOfQi)):P0}{(Mean(pairs.Select(p => p.Me.OutOfForce)) is > .3 and double f ? $"，推力不够的时间占 {f:P0}" : "")}");
        return (won, lost, n, string.Join("\n", text), pairs.SelectMany(p => p.Me.Weapons).ToList());
    }

    static List<string> Others(string kit, List<string> foes)
    {
        foes = foes.Where(f => Kits.Name(f) != Kits.Name(kit)).ToList();
        return foes.Count > 0 ? foes : throw new Stop("没有可以打的对手，同名的不算");
    }

    public static void Try(string kit, List<string> foes, string hold)
    {
        var results = Engine.Map(Others(kit, foes), f => Report(Kits.Name(kit), Kits.Name(f), Engine.Duel(kit, f, HoldOption(hold))));
        foreach (var r in results) Console.WriteLine(r.Text);
        int won = results.Sum(r => r.Won), lost = results.Sum(r => r.Lost);
        Console.WriteLine($"总计：{won} 胜 {lost} 负 {results.Sum(r => r.Total) - won - lost} 平");
        // A weapon that hardly ever strikes, such as a shield, is not trying to hit.
        foreach (var w in results.SelectMany(r => r.Weapons).GroupBy(w => w.File))
            if (w.Sum(x => x.NearMisses) > w.Sum(x => x.Hits) && w.Average(x => x.Hits + x.NearMisses) > 5)
                Console.WriteLine($"建议  {w.Key}：擦过未中（每场 {w.Average(x => x.NearMisses):F0} 次）比命中（{w.Average(x => x.Hits):F0} 次）还多。要是本来就该打中，照手册“出击时对得准”试一试");
    }

    /// <summary>Tries every combination of the given numbers and ranks them by fights won. Life left only breaks ties: a kit that wins by the vein often ends up behind on life.</summary>
    public static void Tune(string kit, List<string> knobs, List<string> foes, string hold, bool hands = false)
    {
        if (knobs.Count == 0) throw new Stop("要写试哪些数字，例如 1.light.mind:speed=18,24,30");
        foes = Others(kit, foes);
        var plan = new List<(string[] Files, Regex Line, string Name, string[] Values)>();
        foreach (string k in knobs)
        {
            Match m = Regex.Match(k, @"^(.+):([a-z][a-z0-9_]*)=([-\d.,]+)$");
            if (!m.Success) throw new Stop($"看不懂 {k}，写法是 文件:名字=数,数,数，例如 1.light.mind:speed=18,24,30");
            var line = new Regex($@"(?m)^{m.Groups[2].Value} num \S+");
            string[] files = Directory.GetFiles(kit, "*.mind").Where(f => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(m.Groups[1].Value, Path.GetFileName(f)) && line.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToArray();
            if (files.Length == 0) throw new Stop($"{m.Groups[1].Value} 里没有 {m.Groups[2].Value} num 这一行");
            plan.Add((files, line, m.Groups[2].Value, m.Groups[3].Value.Split(',', StringSplitOptions.RemoveEmptyEntries)));
        }
        IEnumerable<string[]> combos = new[] { Array.Empty<string>() };
        foreach (var p in plan) combos = combos.SelectMany(c => p.Values.Select(v => c.Append(v).ToArray())).ToList();
        string[][] all = combos.ToArray();
        if (all.Length > 60) throw new Stop($"一共 {all.Length} 种组合，太多了，请控制在 60 种以内");

        string name = Kits.Name(kit), bench = Directory.CreateTempSubdirectory("forge-").FullName;
        try
        {
            string Copy(int i)
            {
                string copy = Directory.CreateDirectory(Path.Combine(bench, i.ToString(), name)).FullName;
                foreach (string f in Kits.Moves(kit)) File.Copy(f, Path.Combine(copy, Path.GetFileName(f)));
                for (int k = 0; k < plan.Count; k++)
                    foreach (string f in plan[k].Files)
                        File.WriteAllText(Path.Combine(copy, f), plan[k].Line.Replace(File.ReadAllText(Path.Combine(copy, f)), $"{plan[k].Name} num {all[i][k]}"));
                return copy;
            }
            if (hands)
            {
                var felt = Enumerable.Range(0, all.Length).Select(i => (Combo: all[i], F: Hands.Felt(Copy(i), foes, 6, 400000))).OrderByDescending(r => r.F.Mean).ToList();
                Console.WriteLine("前三种按法平均 | 按住左键 | 时按时松 | 来剑才点 | 什么都不按 | 靠灵脉赢 | 灵力见底 | 一局秒数 | 最快那批秒数 | 每分钟打中 | " + string.Join(" | ", knobs.Select(k => k.Split('=')[0])));
                foreach (var (combo, f) in felt.Take(12))
                    Console.WriteLine($"{f.Mean:P0} | {f.Held:P0} | {f.Loose:P0} | {f.Timed:P0} | {f.Idle:P0} | {f.Vein:P0} | {f.Dry:P0} | {f.Seconds:F0} | {f.Rushed:F0} | {f.Strikes:F0} | {string.Join(" | ", combo)}");
                Console.WriteLine($"每格 {foes.Count * 6} 场，相差不到 8 个百分点不算数。没有改动文件，挑一组写回去，再用 trace 确认打法还是原来的想法。");
                return;
            }
            var ranked = Engine.Map(Enumerable.Range(0, all.Length).ToList(), i =>
            {
                string copy = Copy(i);
                var fights = foes.SelectMany(f => Engine.Duel(copy, f, HoldOption(hold))).ToList();
                var pairs = fights.Select(f => Sides(f, name)).ToList();
                return (Score: fights.Sum(f => f.Winner == name ? 1 : f.Winner == "" ? .5 : 0), Vein: fights.Count(f => f.Winner == name && f.End == "vein"), Gap: Mean(pairs.Select(p => p.Me.Life - p.Foe.Life)), Won: fights.Count(f => f.Winner == name), Total: fights.Count,
                        Dry: Mean(pairs.Select(p => p.Me.OutOfQi)), Seconds: Mean(fights.Select(f => f.Seconds)), Blow: Hardest(pairs.Select(p => p.Foe)), Combo: all[i]);
            }).OrderByDescending(r => r.Score).ThenByDescending(r => r.Gap).ToList();
            Console.WriteLine("胜场 | 其中靠灵脉 | 生命差 | 灵力耗尽 | 平均秒数 | 最重一击 | " + string.Join(" | ", knobs.Select(k => k.Split('=')[0])));
            foreach (var r in ranked.Take(12))
                Console.WriteLine($"{r.Won}/{r.Total} | {r.Vein} | {Math.Round(r.Gap):+0;-0;0} | {r.Dry:P0} | {r.Seconds:F0} | {r.Blow:F0} | {string.Join(" | ", r.Combo)}");
            Console.WriteLine("没有改动文件。挑一组写回去，再用 trace 确认打法还是原来的想法。");
        }
        finally { Directory.Delete(bench, true); }
    }

    // Watching -------------------------------------------------------------------------

    static List<Dictionary<string, double?>> Table(string file)
    {
        string[] lines = File.ReadAllLines(file);
        string[] names = lines[0].TrimStart('\uFEFF').Split(',');
        return lines.Skip(1).Where(l => l != "").Select(l => l.Split(',').Zip(names).ToDictionary(x => x.Second,
            x => x.First == "" ? (double?)null : double.Parse(x.First, CultureInfo.InvariantCulture))).ToList();
    }

    /// <summary>What each thing does relative to its target, side a first.</summary>
    static void Timeline(List<Dictionary<string, double?>> rows, Fight fight, double start, double end, double every, string me, string foe, IEnumerable<(double At, string Text)> events = null)
    {
        if (rows.Count == 0) throw new Stop("这场没有逐段的记录");
        double[] At(Dictionary<string, double?> r, string k) => r.GetValueOrDefault(k + ".x") == null ? null : new[] { r[k + ".x"].Value, r[k + ".y"].Value, r[k + ".z"].Value };
        double Speed(Dictionary<string, double?> r, string k) => Math.Sqrt("xyz".Sum(c => Math.Pow(r[$"{k}.v{c}"] ?? 0, 2)));
        double Apart(double[] p, double[] q) => Math.Sqrt(p.Zip(q, (x, y) => (x - y) * (x - y)).Sum());
        string Who(string k) => k[0] == 'b' ? foe : me;
        var things = rows[0].Keys.Where(k => k.EndsWith(".x") && k is not ("a.pilot.x" or "b.pilot.x")).Select(k => k[..^2]).ToList();
        bool vein = rows[0].ContainsKey("a.vein");      // records made before the vein existed lack it

        Console.WriteLine("每件东西写：离目标几米（目标是它的敌人） / 比目标高几米 / 速度 m/s");
        Console.WriteLine($"秒 | 生命 {me}:{foe} | 灵力 {me}:{foe} | {(vein ? $"已占灵脉秒数 {me}:{foe} | " : "")}两人距离 | 移动速度 {me}:{foe} | {string.Join(" | ", things.Select(k => Who(k) + " " + k[2..]))}");
        var marks = new Queue<(double At, string Text)>(fight.Sides.SelectMany((s, i) => s.Wounds.Where(w => w.Damage >= .5 && w.Time > start - .01 && w.Time <= end)
            .Select(w => (w.Time, $"      * {w.Time:F1} 秒 {(i == 0 ? me : foe)}方被 {w.By} 打掉 {w.Damage:F0}"))).Concat((events ?? Array.Empty<(double, string)>()).Where(e => e.At > start - .01 && e.At <= end)).OrderBy(w => w.Item1));
        int step = Math.Max(1, (int)Math.Round(every / .1));
        foreach (var r in rows)
        {
            double t = r["t"].Value;
            if (t < start - 1e-6 || t > end + 1e-6) continue;
            while (marks.Count > 0 && marks.Peek().At <= t) Console.WriteLine(marks.Dequeue().Text);
            if ((int)Math.Round((t - start) / .1) % step != 0) continue;
            double[] a = At(r, "a.pilot"), b = At(r, "b.pilot");
            var cells = things.Select(k =>
            {
                double[] p = At(r, k), target = k[0] == 'a' ? b : a;
                return p == null ? "-" : $"{Apart(p, target):F1}/{Math.Round(p[1] - target[1], 1):+0.0;-0.0;0.0}/{Speed(r, k):F0}";
            });
            Console.WriteLine($"{t:F1} | {r["a.hp"]:F0}:{r["b.hp"]:F0} | {r["a.qi"]:F0}:{r["b.qi"]:F0} | {(vein ? $"{r["a.vein"]:F0}:{r["b.vein"]:F0} | " : "")}{Apart(a, b):F1} | " +
                              $"{Speed(r, "a.pilot"):F1}:{Speed(r, "b.pilot"):F1} | {string.Join(" | ", cells)}");
        }
        while (marks.Count > 0) Console.WriteLine(marks.Dequeue().Text);
    }

    public static void Trace(string kit, string foe, double start, double end, double every, string hold)
    {
        string table = Path.GetTempFileName();
        try
        {
            Fight fight = Engine.Duel(kit, foe, HoldOption(hold).Concat(new[] { "--trace", table }).ToArray())[0];
            Console.WriteLine($"{Kits.Name(kit)} 对 {Kits.Name(foe)}，相距 8 m 开打");
            Timeline(Table(table), fight, start, end, every, "己", "敌");
        }
        finally { File.Delete(table); }
    }

    /// <summary>A fight from the game. Its own files are the truth: simulating it again here drifts.</summary>
    public static void Review(string name, double start, double end, double every)
    {
        var found = Directory.Exists(Kits.Battles)
            ? Directory.GetDirectories(Kits.Battles).Where(d => File.Exists(Path.Combine(d, "battle.json"))).OrderBy(d => d, StringComparer.Ordinal).ToList() : new List<string>();
        if (name != null) found = File.Exists(Path.Combine(name, "battle.json")) ? new List<string> { name } : found.Where(d => Kits.Name(d).Contains(name)).ToList();
        if (found.Count == 0) throw new Stop($"{Kits.Battles} 里没有符合的战斗记录");
        string folder = found[^1];
        Fight fight = JsonSerializer.Deserialize<Fight>(File.ReadAllText(Path.Combine(folder, "battle.json")));
        string winner = fight.Winner == "a" ? $"甲 {fight.Sides[0].Name} 胜" : fight.Winner == "b" ? $"乙 {fight.Sides[1].Name} 胜" : fight.Finished ? "平局" : "没打完";
        Console.WriteLine($"{Kits.Name(folder)}\n甲 {fight.Sides[0].Name}（{fight.Sides[0].PlayedBy}）对 乙 {fight.Sides[1].Name}（{fight.Sides[1].PlayedBy}），{fight.Seconds:F0} 秒，{winner}，平均相距 {fight.AverageDistance:F0} m");
        if (fight.LawOverrides.ValueKind == JsonValueKind.Array && fight.LawOverrides.GetArrayLength() > 0)
            Console.WriteLine("这场改过规则：" + string.Join("，", fight.LawOverrides.EnumerateArray()));
        List<Deed> deeds = Deeds(Path.Combine(folder, "events.csv"));
        var people = deeds.Where(d => d.Event == "press").Select(d => d.Side).ToHashSet();
        for (int i = 0; i < 2; i++)
        {
            Side s = fight.Sides[i];
            Console.WriteLine($"{"甲乙"[i]} {s.Name}：剩余生命 {s.Life:F0}，独占灵脉 {s.VeinHeld:F0} 秒，灵力平均 {s.AverageQi:P0}，耗尽的时间占 {s.OutOfQi:P0}");
            foreach (Weapon w in s.Weapons) Console.WriteLine($"  {w.File}（来自 {w.From}）：命中 {w.Hits} 次、伤害 {w.Damage:F0}，擦过未中 {w.NearMisses} 次");
            if (!string.IsNullOrEmpty(s.SpellFrom)) Console.WriteLine($"  spell.mind（来自 {s.SpellFrom}）：施法 {s.Casts} 次、伤害 {s.SpellDamage:F0}");
            if (!string.IsNullOrEmpty(s.BodyFrom)) Console.WriteLine($"  body.mind（来自 {s.BodyFrom}）");
            foreach (JsonElement t in s.Talismans.EnumerateArray())
            {
                var times = t.GetProperty("Times").EnumerateArray().Select(x => x.GetDouble().ToString("F1")).ToList();
                Console.WriteLine($"  {t.GetProperty("File")}（来自 {t.GetProperty("From")}）：触发于 {(times.Count > 0 ? string.Join("、", times) + " 秒" : "从未")}");
            }
            foreach (string line in Pressed(deeds.Where(d => d.Side == "ab"[i]).ToList(), fight.Seconds)) Console.WriteLine("  " + line);
            string hurt = HurtBy(new[] { s }, 1);
            if (hurt != "") Console.WriteLine("  受伤来自：" + hurt);
            Console.WriteLine("  当时用的原文在 " + Path.Combine(folder, i == 0 ? "a" : "b"));
        }
        Timeline(Table(Path.Combine(folder, "trace.csv")), fight, start, end, every, "甲", "乙",
            deeds.Where(d => d.Event != "steer" || people.Contains(d.Side)).Select(d => (d.At, Text: Say(d))).Where(d => d.Text != null).Select(d => (d.At, d.Text)));
        if (deeds.Any(d => d.Event == "physics")) Console.WriteLine($"有 {deeds.Count(d => d.Event == "physics")} 步的碰撞太密，物理没有算完，那几处的伤害要小心看");
    }

    // What the game noted besides the wounds: keys, spells that failed, who steered. Older records lack the file.
    sealed record Deed(double At, char Side, string Event, string What, string Left);

    static List<Deed> Deeds(string file) => !File.Exists(file) ? new() : File.ReadLines(file).Skip(1).Select(l => l.Split(',')).Where(c => c.Length >= 4)
        .Select(c => new Deed(double.Parse(c[0], CultureInfo.InvariantCulture), c[1][0], c[2], c[3], c.ElementAtOrDefault(5) ?? "")).ToList();

    static readonly Dictionary<string, string> Keys = new() { ["left"] = "左键", ["right"] = "右键", ["cast"] = "施法", ["held"] = "左键", ["alt"] = "右键" };
    static readonly Dictionary<string, string> Steers = new() { ["own"] = "自己走", ["auto"] = "功法带着走", ["dodge"] = "功法在避让", ["still"] = "没动" };

    static string Say(Deed d)
    {
        string what = d.Event switch
        {
            "press" => "按下" + Keys.GetValueOrDefault(d.What, d.What),
            "off" => Keys.GetValueOrDefault(d.What, d.What) + "不再生效",
            "focus" when d.At > 0 => "换到 " + d.What + " 号兵器",
            "launch" => d.What + " 起手",
            "cast" => "放出法术",
            "refused" => "法术没放出：" + d.What,
            "talisman" => $"{d.What} 触发，还剩 {d.Left} 次",
            "steer" => "走位变成" + Steers.GetValueOrDefault(d.What, d.What),
            _ => null,
        };
        return what == null ? null : $"      · {d.At:F1} 秒 {(d.Side == 'a' ? "甲" : "乙")}{what}";
    }

    /// <summary>How somebody used the keys over the whole fight. Agents leave no presses.</summary>
    static IEnumerable<string> Pressed(List<Deed> deeds, double seconds)
    {
        if (!deeds.Any(d => d.Event == "press")) yield break;
        double Share(string on, string what, string off = null)
        {
            double sum = 0, since = -1;
            foreach (Deed d in deeds)
            {
                bool begins = d.Event == on && d.What == what, ends = off == null ? d.Event == on && d.What != what : d.Event == off && d.What == what;
                if (begins && since < 0) since = d.At;
                if (ends && since >= 0) { sum += d.At - since; since = -1; }
            }
            return (sum + (since >= 0 ? seconds - since : 0)) / Math.Max(seconds, .1);
        }
        int Times(string key) => deeds.Count(d => d.Event == "press" && d.What == key);
        yield return $"按键：左键 {Times("left")} 次、生效占 {Share("on", "held", "off"):P0}，右键 {Times("right")} 次、生效占 {Share("on", "alt", "off"):P0}，施法 {Times("cast")} 次，换兵器 {deeds.Count(d => d.Event == "focus" && d.At > 0)} 次";
        var refused = deeds.Where(d => d.Event == "refused").GroupBy(d => Regex.Replace(d.What, "\\d+", "几")).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()} 次").ToList();
        if (refused.Count > 0) yield return "法术没放出：" + string.Join("；", refused);
        yield return $"走位：自己走 {Share("steer", "own"):P0}，功法带着走 {Share("steer", "auto"):P0}，功法在避让 {Share("steer", "dodge"):P0}（由指令推算）";
    }
}
