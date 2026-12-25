using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Every version of a work that was tried or published, as versions/名字@1, 名字@2… A version is an ordinary
/// loadout folder, so try, trace, hands and --vs take its name too.
/// </summary>
static class Versions
{
    static string Shelf = Path.Combine(Kits.Root, "versions");
    static readonly string Works = Path.Combine(Kits.Root, "works");

    static bool IsWork(string kit) => Path.GetDirectoryName(Path.GetFullPath(kit)) == Path.GetFullPath(Works);

    static string[] Parts(string kit) => Directory.GetFiles(kit).Where(f => f.EndsWith(".mind") || Path.GetFileName(f) is "note.md" or "looks.txt" or Card.FileName).OrderBy(f => f, StringComparer.Ordinal).ToArray();

    static string Print(string kit)
    {
        var all = new StringBuilder();
        foreach (string f in Parts(kit)) all.Append(Path.GetFileName(f)).Append('\0').Append(Card.Unmeasured(f)).Append('\0');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())));
    }

    static string Moves(string kit) => string.Join("\n", Directory.GetFiles(kit, "*.mind").OrderBy(f => f, StringComparer.Ordinal)
        .Select(f => Path.GetFileName(f) + "\n" + string.Join("\n", File.ReadAllLines(f).Select(l => l.Split('#')[0].Trim()).Where(l => l != ""))));

    static List<(int Number, string Folder)> Of(string name) => !Directory.Exists(Shelf) ? new() :
        Directory.GetDirectories(Shelf, name + "@*").Select(d => (int.TryParse(Path.GetFileName(d)[(name.Length + 1)..], out int n) ? n : 0, d)).Where(v => v.Item1 > 0).OrderBy(v => v.Item1).ToList();

    static int Add(string name, string from, DateTime made)
    {
        var known = Of(name);
        string print = Print(from);
        foreach (var (number, folder) in known) if (Print(folder) == print) return number;
        int next = known.Count == 0 ? 1 : known[^1].Number + 1;
        string half = Path.Combine(Shelf, $".new-{Guid.NewGuid():N}");
        Directory.CreateDirectory(half);
        foreach (string f in Parts(from)) File.WriteAllBytes(Path.Combine(half, Path.GetFileName(f)), File.ReadAllBytes(f));
        string to = Path.Combine(Shelf, $"{name}@{next}");
        Directory.Move(half, to);
        Directory.SetLastWriteTime(to, made);
        return next;
    }

    /// <summary>Remembers how a work is now, unless that version is known. Returns its number, or 0 for a kit that is not a work.</summary>
    public static int Keep(string kit)
    {
        if (!IsWork(kit)) return 0;
        string name = Kits.Name(kit);
        if (Of(name).Count == 0)
            foreach (var (folder, made) in Kits.Published(name)) Add(name, folder, made);       // those the game folder still has
        return Add(name, kit, DateTime.Now);
    }

    /// <summary>Puts the version a package brings beside the player's own, which stays as it is. Returns its number, or 0 if the moves are the same.</summary>
    public static int Bring(string to, string brought)
    {
        string name = Kits.Name(brought), kept = Shelf, own = Path.Combine(to, "works", name);
        if (Moves(own) == Moves(brought)) return 0;
        try
        {
            Shelf = Path.Combine(to, "versions");
            Directory.CreateDirectory(Shelf);
            Add(name, own, Directory.GetLastWriteTime(own));
            return Add(name, brought, DateTime.Now);
        }
        finally { Shelf = kept; }
    }

    public static void List(string kit)
    {
        string name = Work(kit);
        int now = Keep(kit);
        string last = null, playing = Kits.InGame(name) is string g ? Print(g) : null;
        foreach (var (number, folder) in Of(name))
        {
            string change = last == null ? "" : "，比上一版改了 " + string.Join("、", Changed(last, folder));
            Console.WriteLine($"{name}@{number}  {Directory.GetLastWriteTime(folder):MM-dd HH:mm}{change}{(number == now ? "  ← 现在的" : "")}{(Print(folder) == playing ? "  ← 游戏里的" : "")}");
            last = folder;
        }
        Console.WriteLine($"比较：forge compare {name}；退回：forge back {name} 版本号");
    }

    static IEnumerable<string> Changed(string a, string b)
    {
        string Text(string kit, string f) => File.Exists(Path.Combine(kit, f)) ? File.ReadAllText(Path.Combine(kit, f)) : null;
        return Parts(a).Concat(Parts(b)).Select(Path.GetFileName).Distinct().Where(f => Text(a, f) != Text(b, f));
    }

    static string Work(string kit) => IsWork(kit) ? Kits.Name(kit) : throw new Stop("只有 works/ 里的招式才有版本");

    /// <summary>Plays the versions against the same opponents from the same positions.</summary>
    public static void Compare(string kit, List<int> wanted, List<string> foes)
    {
        string name = Work(kit);
        int now = Keep(kit);
        var all = Of(name);
        if (wanted.Count > 0)
        {
            foreach (int n in wanted) if (all.All(v => v.Number != n)) throw new Stop($"没有 {name}@{n}，有的是 {string.Join(" ", all.Select(v => v.Number))}");
            all = all.Where(v => wanted.Contains(v.Number)).ToList();
        }
        // Versions that only differ in words or looks fight the same, so they share a row.
        var fighters = all.Where(v => Hands.Fit(v.Folder)).GroupBy(v => Moves(v.Folder)).Select(g => (Numbers: g.Select(v => v.Number).ToList(), g.First().Folder)).ToList();
        if (fighters.Count == 0) throw new Stop("这些版本在现在的规则下都不能上场");
        foes = foes.Where(f => Kits.Name(f).Split('@')[0] != name).ToList();
        var choice = Card.Choice(kit, foes);
        var rows = fighters.Select(v => (v.Numbers, Score: Hands.Score(v.Folder, foes), Choice: choice?.Invoke(v.Folder))).OrderByDescending(r => r.Score.Steady + r.Score.Timed).ToList();
        Console.WriteLine($"同一批对手、同样的开局，每版每种按法 {rows[0].Score.Fights} 场，胜率高的在前");
        Console.WriteLine("版本 | 一直按住左键 | 来剑才点左键 | 平均" + (choice == null ? "" : " | 照现在的操作卡做 | 判断多赢多少"));
        foreach (var (numbers, score, chosen) in rows)
            Console.WriteLine($"{name}@{string.Join("、@", numbers)} | {score.Steady:P0} | {score.Timed:P0} | {(score.Steady + score.Timed) / 2:P0}{(chosen is double c ? $" | {c:P0} | {(c - score.Steady) * 100:+0;-0;0}" : "")}{(numbers.Contains(now) ? "  ← 现在的" : "")}");
        foreach (var v in all.Where(v => !Hands.Fit(v.Folder))) Console.WriteLine($"{name}@{v.Number} | 在现在的规则下不能上场");
        double best = rows[0].Score.Steady + rows[0].Score.Timed;
        var current = rows.FirstOrDefault(r => r.Numbers.Contains(now));
        if (current.Numbers != null && (best - current.Score.Steady - current.Score.Timed) / 2 > .08)
            Console.WriteLine($"现在的不如 {name}@{rows[0].Numbers[^1]}。改动如果不是为了手感或特色，可以退回：forge back {name} {rows[0].Numbers[^1]}");
        if (choice != null) Console.WriteLine("前几列看强不强，最后一列看玩家的判断有没有用，两件事分开看。");
        Console.WriteLine("相差不到 8 个百分点分不出高低。对手只有陪练，真人的手感要另外问。");
    }

    /// <summary>Puts an old version back into works. How it was before is kept as a version too.</summary>
    public static void Back(string kit, int? number)
    {
        string name = Work(kit);
        int now = Keep(kit);
        var all = Of(name);
        int to = number ?? all.Where(v => v.Number < now).Select(v => v.Number).DefaultIfEmpty(0).Max();
        string from = all.FirstOrDefault(v => v.Number == to).Folder ?? throw new Stop(number == null ? $"{name} 没有更早的版本" : $"没有 {name}@{number}，forge versions {name} 可以列出来");
        foreach (string f in Parts(kit)) if (!File.Exists(Path.Combine(from, Path.GetFileName(f)))) File.Delete(f);
        foreach (string f in Parts(from)) File.WriteAllBytes(Path.Combine(kit, Path.GetFileName(f)), File.ReadAllBytes(f));
        Console.WriteLine($"works/{name} 已退回 {name}@{to}，退回前的样子是 {name}@{now}。游戏里还没变，要用 forge publish {name} 放进去");
    }
}
