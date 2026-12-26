using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mindsea;

/// <summary>
/// Blueprints of forged weapons: what comes out of the furnace, said in plain words, and the player's own collection.
/// Inside a kit the blueprint of weapon 1 is "1.craft". A single one is Blueprints/名字.txt next to the game's loadouts.
/// </summary>
static class Blueprints
{
    public const string Word = "图纸", Extension = ".craft";
    static readonly string Shelf = Path.Combine(Kits.Home, "Blueprints");
    static Crafting Rules => Laws.Draft02.Crafting;

    /// <param name="From">Where it was found, to be named in messages.</param>
    public readonly record struct Found(string From, string Text);

    static IEnumerable<string> Saved => !Directory.Exists(Shelf) ? Array.Empty<string>() : Directory.GetFiles(Shelf, "*.txt").Where(f => !Path.GetFileName(f).StartsWith('.')).OrderBy(f => f, StringComparer.Ordinal);
    public static IEnumerable<string> Names => Saved.Select(Path.GetFileNameWithoutExtension);

    /// <summary>A file, the lines themselves, or the name of a saved blueprint or of a kit that has some. Empty when it is none of these.</summary>
    public static List<Found> Find(List<string> words)
    {
        if (words.Count == 0) throw new Stop("后面要写图纸：一个文件、一个存好的名字，或者直接写 料 寒铁 1 工 养灵");
        if (words[0] is "器" or "料") return new() { new("图纸", string.Concat(words.Select((w, i) => (w is "器" or "料" or "工" && i > 0 ? "\n" : i > 0 ? " " : "") + w))) };
        string name = words[0], saved = Path.Combine(Shelf, name + ".txt");
        if (File.Exists(name)) return new() { new(Path.GetFileName(name), Text(name)) };
        if (File.Exists(saved)) return new() { new(name, Text(saved)) };
        try { return Of(Kits.Find(name)).Select(f => new Found($"{name}/{Path.GetFileName(f)}", Text(f))).ToList(); }
        catch (Stop) { return new(); }
    }

    static string Text(string file) => new FileInfo(file).Length <= 4096 ? File.ReadAllText(file) : throw new Stop($"{file} 太大，不像图纸");

    public static Found One(List<string> words)
    {
        var all = Find(words);
        return all.Count == 1 ? all[0] : throw new Stop(all.Count == 0 ? $"找不到图纸 {words[0]}" : $"{words[0]} 里有 {all.Count} 张图纸，写清是哪个文件");
    }

    static string[] Of(string kit) => Directory.GetFiles(kit, "*" + Extension).OrderBy(f => f, StringComparer.Ordinal).ToArray();

    public static Blueprint Read(Found f)
    {
        try { return Rules.Read(f.Text); }
        catch (FormatException e) { throw new Stop($"{f.From} {e.Message}"); }
    }

    /// <summary>The weapon a slot really holds. Its Material alone only says what the technique was written for.</summary>
    public static Material Made(Mindsea.Weapon w) => w.Blueprint == null ? w.Material : Rules.Make(w.Blueprint);

    // Telling --------------------------------------------------------------------------

    /// <summary>Follows a blueprint through the furnace and says what comes out. False when nothing does.</summary>
    public static bool Tell(Found f)
    {
        Blueprint print = Read(f);
        Outcome o = Rules.Work(print, Laws.Draft02.Qi);
        Console.WriteLine($"{print.Name}（{Recipe(print)}）");
        if (o.Failure != Failure.None)
        {
            Console.WriteLine($"  没炼成。{o.Why}");
            Console.WriteLine($"  怎么改：{Cure(print, o)}");
            return false;
        }
        var (good, bad) = Words(o);
        Console.WriteLine($"  炼成了：{Kind(o.Material)}");
        Console.WriteLine($"  长处：{(good.Count > 0 ? string.Join("；", good.Take(2)) : "没有特别的，和普通轻剑差不多")}");
        Console.WriteLine($"  短处：{(bad.Count > 0 ? string.Join("；", bad.Take(2)) : "没有特别的")}");
        Console.WriteLine($"  飞法：{Flight(o.Material)}");
        Material m = o.Material;
        Console.WriteLine($"  详情：重 {m.Mass:0.##} 公斤，粗 {m.Radius * 200:F0} 厘米，通灵 {m.Flow:0.00}，锋 {m.Edge:0.00}，性 {Nature(m)}，开炉用灵 {o.Qi:F0}（上限 {Laws.Draft02.Qi:F0}）");
        return true;
    }

    static string Recipe(Blueprint p) => string.Join("、", p.Parts.Select(x => $"{x.Stuff.Name} {x.Amount:0.####}"))
        + string.Concat(p.Works.Select(w => "，" + w.Work.Name + (w.Work.Quenches ? $" {w.Amount:0.####}" : "")));

    static string Nature(Material m)
    {
        var all = new List<string>();
        if (Math.Abs(m.Heat) > .005) all.Add($"{(m.Heat > 0 ? "火" : "寒")} {Math.Abs(m.Heat):0.00}");
        if (Math.Abs(m.Thunder) > .005) all.Add($"{(m.Thunder > 0 ? "雷" : "蚀")} {Math.Abs(m.Thunder):0.00}");
        return all.Count == 0 ? "无" : string.Join("、", all);
    }

    static string Kind(Material m)
    {
        string nature = string.Concat(Math.Abs(m.Heat) < .1 ? "" : m.Heat > 0 ? "火" : "寒", Math.Abs(m.Thunder) < .1 ? "" : m.Thunder > 0 ? "雷" : "蚀");
        string weight = m.Mass < .75 ? "很轻的" : m.Mass < 1.5 ? "轻" : m.Mass < 2.5 ? "不轻不重的" : m.Mass < 4 ? "重" : "极重的";
        return $"一把{weight}{nature}剑";
    }

    static string Flight(Material m) => m.Mass < 2 ? "用轻剑的飞法，文件名写 1.light.mind" : "用重剑的飞法，文件名写 1.heavy.mind。轻剑的飞法带不动它";

    /// <summary>What is better and worse than the light sword everybody has, the most telling first.</summary>
    static (List<string> Good, List<string> Bad) Words(Outcome o)
    {
        Laws laws = Laws.Draft02;
        Material m = o.Material, plain = Material.LightSword;
        var good = new List<(double Weight, string Text)>();
        var bad = new List<(double, string)>();
        string Tenth(double x) => $" {Math.Max(1, Math.Round(Math.Abs(x) * 10)):F0} 成";
        string Times(double x) => x >= 1.95 ? $"{x:0.#} 倍" : $"多{Tenth(x - 1)}";

        double cold = Math.Max(0, -m.Heat), fire = Math.Max(0, m.Heat), thunder = Math.Max(0, m.Thunder), decay = Math.Max(0, -m.Thunder);
        if (fire >= .1) good.Add((3 + fire, fire > .3 ? "打中会点着对手，血接着往下掉，灵盾挡不住火" : "打中会让对手小小烧一阵"));
        if (cold >= .1) good.Add((3 + cold, cold > .3 ? "打中会冻住对手，走不快，灵力也回得慢" : "打中会让对手慢一点"));
        if (thunder >= .1) good.Add((3 + thunder, thunder > .3 ? "打中会让对手的剑失控一小会儿" : "打中会让对手的剑晃一下"));
        if (decay >= .1) good.Add((3 + decay, decay > .3 ? "打中会打掉对手一大截灵力" : "打中会打掉对手一点灵力"));

        // The same blow as with the light sword: at one speed, on somebody who stands.
        double Blow(Material x) => Math.Max(0, .5 * (x.Mass * laws.PilotMass / (x.Mass + laws.PilotMass)) * 400 - laws.DamageThreshold) * x.Edge;
        double blow = Blow(m) / Blow(plain), straight = 1 - cold - thunder - decay;
        if (blow * straight >= 1.12) good.Add((blow, $"同样快打中，一下比普通轻剑疼{(blow * straight >= 1.95 ? $"，有 {blow * straight:0.#} 倍" : Tenth(blow * straight - 1))}"));
        if (blow * straight <= .9) bad.Add((1.5 + 1 - blow * straight, $"同样快打中，当场掉的血比普通轻剑少{Tenth(1 - blow * straight)}"));
        if (fire >= .1 && blow * (1 - fire) < .9) bad.Add((.9, "一部分血要烧上几秒才掉完，不能一下打倒人"));

        double cost = m.Mass / m.Flow;
        if (cost >= 1.12) bad.Add((cost, $"推它费灵力，是普通轻剑的 {cost:0.#} 倍".Replace("是普通轻剑的 1.1 倍", "比普通轻剑多一成")));
        if (cost <= .9) good.Add((1 + 1 - cost, $"推它省灵力，比普通轻剑少花{Tenth(1 - cost)}"));
        if (m.Mass >= 2.5) bad.Add((3, "冲起来很难拐弯，对手看准了能走开"));
        else if (m.Mass >= 1.8) bad.Add((1.4, "冲起来不太好拐弯"));
        double size = m.Radius / plain.Radius;
        if (size >= 1.2) good.Add((size, "个头大，更容易碰到人，也更容易挡住来剑"));
        if (size <= .87) bad.Add((1.3, "个头小，不容易碰到人，也不容易挡剑"));
        if (o.Clash > .02) bad.Add((2, $"两种料相冲，白白折掉{Tenth(o.Clash)}灵气"));
        return (good.OrderByDescending(x => x.Weight).Select(x => x.Text).ToList(), bad.OrderByDescending(x => x.Item1).Select(x => x.Item2).ToList());
    }

    static string Cure(Blueprint p, Outcome o)
    {
        switch (o.Failure)
        {
            case Failure.Light: return "多放些料，或把提纯去掉";
            case Failure.Heavy: return "少放些料";
            case Failure.Qi: return p.Works.Length > 0 ? "少放些料，或少做一道工。料越重，每道工越费灵力" : "少放些料";
            default:
                bool deep = p.Works.Any(w => w.Work.Quenches);
                return (deep ? "把淬火写浅一点，例如 " + p.Works.First(w => w.Work.Quenches).Work.Name + " 0.1，" : "少做一道让性变烈的工，") + "或兑一些没有性的料，例如精铁";
        }
    }

    // Keeping --------------------------------------------------------------------------

    /// <summary>The same weapon whatever it is called.</summary>
    public static string Print(string text)
    {
        try { return string.Join("\n", Rules.Read(text).ToString().Split('\n').Skip(1)); }
        catch (FormatException) { return text; }
    }

    /// <summary>Puts one into the player's collection. The one it replaces is kept.</summary>
    public static void Publish(Found f)
    {
        if (!Tell(f)) throw new Stop("没炼成的图纸没有放进游戏");
        string name = Read(f).Name, to = Path.Combine(Shelf, name + ".txt");
        if (!Share.Fits(name)) throw new Stop($"“{name}”不能当名字：在图纸里写一行 器 名字，只用文字、数字、·、- 和 _");
        if (File.Exists(to) && File.ReadAllText(to) != Plain(f.Text))
        {
            string old = Path.Combine(Shelf, ".old");
            Directory.CreateDirectory(old);
            File.Move(to, Path.Combine(old, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt"));
            Console.WriteLine($"原来那张 {name} 收在 {old}");
        }
        Write(to, f.Text);
        Console.WriteLine($"图纸已放进游戏：{to}");
    }

    static string Plain(string text) => text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Trim() + "\n";

    static void Write(string to, string text)
    {
        Directory.CreateDirectory(Shelf);
        string half = Path.Combine(Shelf, ".new-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(half, Plain(text), new UTF8Encoding(false));
        File.Move(half, to, true);
    }

    /// <summary>Adds one from somebody else. Returns the name it got, and whether it was there already.</summary>
    public static (string Name, bool Had) Add(string name, string text, IEnumerable<string> about)
    {
        foreach (string f in Saved) if (Print(Text(f)) == Print(text)) return (Path.GetFileNameWithoutExtension(f), true);
        string free = name;
        for (int n = 2; Saved.Any(f => string.Equals(Path.GetFileNameWithoutExtension(f).Normalize(), free, StringComparison.OrdinalIgnoreCase)); n++) free = $"{name}{n}";
        Blueprint p = Rules.Read(text);
        Write(Path.Combine(Shelf, free + ".txt"), string.Concat(about.Select(l => $"# {l}\n")) + new Blueprint(free, p.Parts, p.Works));
        return (free, false);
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
        yield return $"{heaviest + 1} 号兵器重 {Made(mine.Weapons[heaviest]).Mass:0.#} 公斤，这把剑太重，这套飞法带不动：{strain:P0} 的时间推力不够。换轻一点的剑，或照手册“给重剑写飞法”改";
    }
}
