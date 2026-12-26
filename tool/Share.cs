using Mindsea;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// One text file that carries a whole kit, or only some of its parts, to another player. It holds no program,
/// and nothing in it is trusted: a stranger may have written it.
/// </summary>
static class Share
{
    const string Magic = "mindsea-share/1", Extension = ".mindsea", Next = "=== 文件 ";
    /// <summary>Who made a kit and what it was made from. It travels with the kit.</summary>
    public const string FromFile = "from.txt";
    /// <summary>A blueprint that travels alone, without a technique.</summary>
    const string Lone = "图纸.craft";
    const int Largest = 256 * 1024;

    static readonly Regex Moves = new(@"^(\d{1,2}\.[a-z]+|body|spell(\.charge)?|shield\.self|field\.(self|aim)|talisman[12]\.(self|spell|\d{1,2}))\.mind$|^\d{1,2}\.craft$");
    static readonly Regex Named = new(@"^[\p{L}\p{N}][\p{L}\p{M}\p{N}·_-]{0,19}$");
    static readonly Regex Reserved = new("^(con|prn|aux|nul|com[0-9]|lpt[0-9])$", RegexOptions.IgnoreCase);       // Windows can't make these folders

    /// <summary>What is in such a file. Files are in the order of their names.</summary>
    sealed record Parcel(string Name, string Laws, bool Whole, SortedDictionary<string, string> Files)
    {
        public bool Print => Files.ContainsKey(Lone);
        public string[] Minds => Files.Keys.Where(f => f.EndsWith(".mind")).ToArray();
    }

    // Giving ---------------------------------------------------------------------------

    public static void Give(string kit, List<string> parts, string name, string by, string to)
    {
        name = (name ?? Kits.Name(kit).Split('@')[0]).Normalize();
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string f in Directory.GetFiles(kit).Where(Kits.Belongs)) files[Path.GetFileName(f).Normalize()] = Plain(File.ReadAllText(f));
        if (parts.Count > 0)
        {
            string[] all = files.Keys.Where(f => f.EndsWith(".mind")).Select(Part).ToArray();
            foreach (string p in parts) if (!all.Contains(p)) throw new Stop($"{Kits.Name(kit)} 里没有 {p}，有的是 {string.Join(" ", all)}");
            foreach (string f in files.Keys.Where(f => Kits.Fights(f) && !parts.Contains(Part(f))).ToList()) files.Remove(f);
            foreach (string f in new[] { Card.FileName, "note.md" }) files.Remove(f);        // they speak of the whole
            if (files.TryGetValue("looks.txt", out string looks)) files["looks.txt"] = string.Join("\n", looks.Split('\n').Where(l => parts.Contains(l.Split(' ')[0])));
        }
        if (Sign(files, Kits.Name(kit).Split('@')[0], by) is string from) files[FromFile] = from;
        Pack(files, name, files.Keys.Any(f => char.IsDigit(f[0])) && parts.Count == 0, to);
    }

    /// <summary>Gives away one blueprint, without the way it flies.</summary>
    public static void Give(Blueprints.Found print, string name, string by, string to)
    {
        Blueprint p = Blueprints.Read(print);
        name = (name ?? p.Name).Normalize();
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal) { [Lone] = Plain(new Blueprint(name, p.Parts, p.Works).ToString()) };
        string had = string.Join("\n", print.Text.ReplaceLineEndings("\n").Split('\n').Where(l => l.StartsWith('#')).Select(l => l[1..].Trim()).Where(l => Lines(l).Any(x => x.Key is "作者" or "原名" or "改自" or "印记")));
        if (had != "") files[FromFile] = had;
        if (Sign(files, p.Name, by) is string from) files[FromFile] = from;
        Pack(files, name, false, to);
    }

    static void Pack(SortedDictionary<string, string> files, string name, bool all, string to)
    {
        var body = new StringBuilder($"名字：{name}\n规则：{Laws.Draft02.Version}\n整套：{(all ? "是" : "否")}");
        foreach (var (file, text) in files)
        {
            if (text.Split('\n').Any(l => l.StartsWith(Next))) throw new Stop($"{file} 里有一行以“{Next.Trim()}”开头，改掉再分享");
            body.Append('\n').Append(Next).Append(file).Append('\n').Append(text);
        }
        string whole = Plain(body.ToString());
        whole = $"{Magic} {Sum(whole)}\n{whole}\n";
        Problems(Read(whole), true);        // the same eyes the other side will look at it with

        Directory.CreateDirectory(to ??= Path.Combine(Kits.Root, "shared"));
        string path = Path.Combine(to, name + Extension);
        File.WriteAllText(path, whole, new UTF8Encoding(false));
        Console.WriteLine($"已存成一个文件：{path}");
        Console.WriteLine($"  里面有 {Contents(files.Keys)}；{Credit(files) ?? "没有署名，想署名就加 --by 名字"}");
        Console.WriteLine($"把它发给别人，对方对自己的 Agent 说“收下这个文件”就行（forge take 文件）。对方能看到里面的全部写法。");
        Console.WriteLine($"存好\t{path}");      // the last line is for the game
    }

    static string Part(string file) => file.Split('.')[0];

    /// <summary>The lines about who made it, or null when nobody said. An unchanged work keeps its author.</summary>
    static string Sign(SortedDictionary<string, string> files, string name, string by)
    {
        files.TryGetValue(FromFile, out string had);
        if (by == null) return had;
        by = by.Trim().Normalize();
        if (by.Length is 0 or > 20 || by.Contains('：') || by.Contains('\n')) throw new Stop("署名要写 1 到 20 个字，不能有冒号");
        var before = Lines(had);
        string author = before.FirstOrDefault(l => l.Key == "作者").Value, print = Print(files);
        if (author == by || author == null) before.RemoveAll(l => l.Key != "改自");
        else if (before.Any(l => l.Key == "印记" && l.Value == print)) throw new Stop($"这和{author}做的一模一样，只能照原样转给别人，不能改署名。去掉 --by 再来");
        else
        {
            string made = before.FirstOrDefault(l => l.Key == "原名").Value;
            before.RemoveAll(l => l.Key != "改自");
            before.Insert(0, new("改自", $"{author}的{made}"));
        }
        return string.Join("\n", new[] { $"作者：{by}", $"原名：{name}" }.Concat(before.Take(5).Select(l => $"改自：{l.Value}")).Append($"印记：{print}"));
    }

    static List<KeyValuePair<string, string>> Lines(string text) => (text ?? "").Split('\n').Select(l => l.Split('：', 2)).Where(l => l.Length == 2 && l[1].Trim() != "")
        .Select(l => new KeyValuePair<string, string>(l[0].Trim(), l[1].Trim())).ToList();

    static string Credit(SortedDictionary<string, string> files)
    {
        var lines = Lines(files.GetValueOrDefault(FromFile));
        string author = lines.FirstOrDefault(l => l.Key == "作者").Value;
        return author == null ? null : $"作者 {author}" + string.Concat(lines.Where(l => l.Key == "改自").Select(l => $"，改自{l.Value}"));
    }

    /// <summary>The same for the same moves, whatever the words around them.</summary>
    static string Print(SortedDictionary<string, string> files) => Sum(string.Join("\n", files.Where(f => Kits.Fights(f.Key))
        .Select(f => f.Key + "\n" + (f.Key.EndsWith(Blueprints.Extension) ? Blueprints.Print(f.Value) : string.Join("\n", f.Value.Split('\n').Select(l => string.Join(" ", l.Split('#')[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries))).Where(l => l != ""))))));

    static string Sum(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();

    /// <summary>What chat programs change on the way does not count: line ends, blanks at the end of a line.</summary>
    static string Plain(string text) => string.Join("\n", text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd())).TrimEnd();

    // Taking ---------------------------------------------------------------------------

    public static void Take(string path, string name)
    {
        if (!File.Exists(path)) throw new Stop($"找不到文件 {path}");
        if (new FileInfo(path).Length > Largest) throw new Stop("这个文件太大，不像是别人分享的招式");
        Parcel p = Read(File.ReadAllText(path));
        int sense = Problems(p, false);

        name = name?.Normalize() ?? p.Name;
        if (!Fits(name)) throw new Stop($"“{name}”不能当名字：用 1 到 20 个字，只能有文字、数字、·、- 和 _");
        if (p.Print)
        {
            var (put, had) = Blueprints.Add(name, p.Files[Lone], Lines(p.Files.GetValueOrDefault(FromFile)).Select(l => $"{l.Key}：{l.Value}"));
            Console.WriteLine(had ? $"这张图纸你已经有了，就是 {put}，没有再放一份" : $"已收下图纸，放进游戏，名字是 {put}{(put == name ? "" : $"（你已经有一张不一样的 {name}，没有动它）")}");
            if (!had) Console.WriteLine("  " + (Credit(p.Files) ?? "没有写作者"));
            Blueprints.Tell(new(put, p.Files[Lone]));
            Console.WriteLine($"{(had ? "已有" : "收下")}\t{Sort(p)}\t{put}");
            return;
        }
        string free = name;
        for (int n = 2; Kits.Shelved(free).ToList() is { Count: > 0 } taken; free = $"{name}{n++}")
            if (taken.FirstOrDefault(k => Same(k, p)) is string own) { Console.WriteLine($"这个你已经有了，就是 {Kits.Name(own)}，没有再放一份\n已有\t{Sort(p)}\t{Kits.Name(own)}"); return; }

        string bench = Directory.CreateTempSubdirectory("forge-").FullName;
        try
        {
            foreach (var (file, text) in p.Files) File.WriteAllText(Path.Combine(bench, file), text + "\n", new UTF8Encoding(false));
            Kits.Place(bench, free);
        }
        finally { Directory.Delete(bench, true); }

        Console.WriteLine($"已收下，放进游戏，名字是 {free}{(free == name ? "" : $"（你已经有一个不一样的 {name}，没有动它）")}");
        Console.WriteLine($"  {Contents(p.Files.Keys)}，{(p.Whole ? $"用了 {sense} 点神识，上限 {Laws.Draft02.Sense}，整套就能上场" : "不是一整套，在备战界面里和别的搭配着用")}");
        Console.WriteLine("  " + (Credit(p.Files) ?? "没有写作者"));
        string about = string.Join("", p.Files.GetValueOrDefault("note.md", "").Split('\n').Where(l => !l.StartsWith('#')).Select(l => l.Trim()));
        if (about != "") Console.WriteLine($"  作者的介绍：“{about}”");
        Console.WriteLine($"强弱和操作卡上的数字都是作者那边说的，想知道真不真，自己打一遍：forge {(p.Whole ? $"try {free}" : $"check {free}")}");
        Console.WriteLine($"想改它，先复制成 works/ 里的新名字再改，{FromFile} 一起带上。");
        Console.WriteLine($"收下\t{Sort(p)}\t{free}");
    }

    static string Sort(Parcel p) => p.Print ? "图纸" : p.Whole ? "整套" : "部件";

    static bool Same(string kit, Parcel p)
    {
        var mine = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string f in Kits.Moves(kit)) mine[Path.GetFileName(f)] = Plain(File.ReadAllText(f));
        return Print(mine) == Print(p.Files);
    }

    public static bool Fits(string name) => Named.IsMatch(name) && !Reserved.IsMatch(name);

    static string Contents(IEnumerable<string> files)
    {
        string Kind(string f) => f.EndsWith(Blueprints.Extension) ? "图纸" : char.IsDigit(f[0]) ? "兵器" : f == "body.mind" ? "功法" : f.StartsWith("spell") ? "法术" : f.StartsWith("shield") ? "灵盾" : f.StartsWith("field") ? "场" : "符咒";
        return string.Join("、", files.Where(Kits.Fights).GroupBy(Kind).Select(g => $"{g.Count()} {(g.Key == "图纸" ? "张" : "件")}{g.Key}"));
    }

    static Parcel Read(string text)
    {
        text = Plain(text).TrimStart('\n');
        string[] halves = text.Split('\n', 2), first = halves[0].Split(' ');
        if (!first[0].StartsWith("mindsea-share/")) throw new Stop("这不是创造台分享出来的文件");
        if (first[0] != Magic) throw new Stop("这个文件是更新的创造台存的，先把创造台更新到最新版");
        if (halves.Length < 2 || first.Length != 2 || Sum(halves[1]) != first[1]) throw new Stop("这个文件在传的路上变了样，请对方直接发文件，不要复制里面的字");
        string[] chunks = ("\n" + halves[1]).Split("\n" + Next);
        var head = Lines(chunks[0]);
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string chunk in chunks.Skip(1))
        {
            string[] c = chunk.Split('\n', 2);
            if (!Moves.IsMatch(c[0]) && c[0] is not ("note.md" or "looks.txt" or Card.FileName or FromFile or Lone)) throw new Stop("里面有招式用不着的文件，没有收");
            if (!files.TryAdd(c[0], c.Length > 1 ? Plain(c[1]) : "")) throw new Stop($"里面有两份 {c[0]}，没有收");
        }
        return new(head.FirstOrDefault(l => l.Key == "名字").Value ?? "", head.FirstOrDefault(l => l.Key == "规则").Value ?? "", head.Any(l => l is { Key: "整套", Value: "是" }) && files.Keys.Any(f => char.IsDigit(f[0])), files);
    }

    /// <summary>Stops at anything that may not travel. Returns the sense it needs.</summary>
    static int Problems(Parcel p, bool giving)
    {
        if (!Fits(p.Name)) throw new Stop(giving ? $"“{p.Name}”不能当名字：用 1 到 20 个字，只能有文字、数字、·、- 和 _。用 --as 换一个" : "里面写的名字不能用，用 --as 给它起一个");
        if (p.Print && p.Files.Keys.Any(f => f is not (Lone or FromFile))) throw new Stop("单张图纸里混进了别的东西，没有收");
        if (!p.Print && p.Minds.Length == 0) throw new Stop("里面没有兵器、功法、法术或符咒");
        if (p.Files.Keys.FirstOrDefault(f => f.EndsWith(Blueprints.Extension) && f != Lone && !p.Minds.Any(m => Part(m) == Part(f))) is string idle) throw new Stop($"{idle} 没有配飞法，单送图纸要用 forge share 图纸");
        foreach (var (file, text) in p.Files)
            // The game would take <…> for markup, and hidden characters can make a text read differently from what it says.
            if (Regex.Match(text, @"[<>]|(?![\n\t])\p{Cc}|\p{Cf}") is { Success: true } odd)
                throw new Stop($"{file} 里有不能用的字符（{(odd.Value is "<" or ">" ? odd.Value : $"看不见的 U+{(int)odd.Value[0]:X4}")}），{(giving ? "去掉再分享" : "没有收")}");

        var problems = new List<string>();
        var costs = new List<KeyValuePair<string, int>>();
        try
        {
            if (p.Whole) problems = Loadout.FromFiles(p.Name, p.Files).Problems(Laws.Draft02, costs);
            else problems.AddRange(p.Files.Where(f => f.Key.EndsWith(Blueprints.Extension)).Select(f => Failed(f.Key, f.Value)).Where(e => e != null).Concat(p.Minds.Select(f => Alone(f, p.Files[f], costs)).Where(e => e != null)));
        }
        catch (FormatException e) { problems.Add(e.Message); }
        if (problems.Count > 0)
            throw new Stop($"在现在的规则（{Laws.Draft02.Version}）下不能用{(giving ? "，改好再分享" : p.Laws == Laws.Draft02.Version ? "，没有收" : $"，没有收。它是按 {p.Laws} 写的，可能要更新创造台，或请作者改一版")}：\n  " + string.Join("\n  ", problems));
        return costs.Sum(c => c.Value);
    }

    static string Failed(string file, string text)
    {
        try { Laws.Draft02.Crafting.Make(text, Laws.Draft02.Qi); return null; }
        catch (FormatException e) { return $"{file}：{e.Message}"; }
    }

    /// <summary>A part without the kit it needs: only whether it is written right.</summary>
    static string Alone(string file, string text, List<KeyValuePair<string, int>> costs)
    {
        try
        {
            if (char.IsDigit(file[0])) Material.Find(file.Split('.')[1]);
            Mind mind = Mind.Compile(text);
            costs.Add(new(file, mind.Cost));
            if (mind.IsTalisman != (file.StartsWith("talisman") || file.StartsWith("shield"))) return file + (mind.IsTalisman ? "：mindsea/3 只能用在符咒和灵盾里，这里写 mindsea/2" : "：第一行要写 mindsea/3");
            return file.StartsWith("field") && mind.NotForFields is string odd ? $"{file}：场里没有 {odd}" : null;
        }
        catch (FormatException e) { return $"{file}：{e.Message}"; }
    }
}
