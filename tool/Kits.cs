using Mindsea;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>Finding, checking and publishing loadouts.</summary>
static class Kits
{
    public static readonly string Root = FindRoot();
    public static readonly string Home = Environment.GetEnvironmentVariable("MINDSEA_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "MindSea");
    static readonly string Game = Path.Combine(Home, "Loadouts");
    public static readonly string Battles = Path.Combine(Home, "Battles");

    static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "docs", "外观.txt"))) return Path.TrimEndingDirectorySeparator(d.FullName);
        return Directory.GetCurrentDirectory();
    }

    /// <summary>The files that make a kit. Anything else in its folder stays behind.</summary>
    public static bool Belongs(string file) => Fights(file) || Path.GetFileName(file) is "note.md" or "looks.txt" or Card.FileName or Share.FromFile;

    /// <summary>The files that decide a fight, not only what is said about it.</summary>
    public static bool Fights(string file) => file.EndsWith(".mind") || file.EndsWith(Blueprints.Extension);
    public static string[] Moves(string kit) => Directory.GetFiles(kit).Where(Fights).OrderBy(f => f, StringComparer.Ordinal).ToArray();

    static IEnumerable<string> Shelves => new[] { Path.Combine(Root, "works"), Path.Combine(Root, "sparring"), Path.Combine(Root, "strong"), Path.Combine(Root, "versions"), Game, Path.Combine(Root, "core", "Tests~", "Loadouts") };

    static bool IsKit(string path) => Directory.Exists(path) && Directory.EnumerateFiles(path, "*.mind").Any();

    static List<string> On(string shelf) => !Directory.Exists(shelf) ? new() :
        Directory.GetDirectories(shelf).Where(d => !Path.GetFileName(d).StartsWith('.') && IsKit(d)).OrderBy(d => d, StringComparer.Ordinal).ToList();

    /// <summary>Kits a program optimised to win, all of them rushes. Not for people, only to test against.</summary>
    public const string StrongName = "强敌";
    public static IEnumerable<string> Rivals(string name) => name == StrongName ? On(Path.Combine(Root, "strong")) : new[] { Find(name) };

    public static List<string> Sparring() => On(Path.Combine(Root, "sparring"));
    public static List<string> Works() => On(Path.Combine(Root, "works"));

    public static string Find(string name)
    {
        foreach (string p in Shelves.Select(s => Path.Combine(s, name)).Prepend(name))
            if (IsKit(p)) return Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        throw new Stop($"找不到配置 {name}。新的要先写在 {Path.Combine(Root, "works", name)}");
    }

    /// <summary>Every kit of this name, wherever it is.</summary>
    public static IEnumerable<string> Shelved(string name) => Shelves.Select(s => Path.Combine(s, name)).Where(IsKit);

    public static string Name(string kit) => Path.GetFileName(kit);

    public static void List()
    {
        foreach (var (label, shelf) in new[] { ("自己的创造", "works"), ("陪练", "sparring"), (StrongName, "strong") })
            Console.WriteLine($"{label}：{string.Join(" ", On(Path.Combine(Root, shelf)).Select(Name))}");
        Console.WriteLine($"已放进游戏：{string.Join(" ", On(Game).Select(Name))}");
        if (Blueprints.Names.Any()) Console.WriteLine($"图纸：{string.Join(" ", Blueprints.Names)}");
        foreach (string kit in On(Game))
        {
            // Kits made under older laws, and parts that are only there to be mixed.
            Loadout loadout;
            try { loadout = Hands.Load(kit); } catch (Exception e) when (e is Stop or FormatException) { continue; }
            var problems = loadout.Weapons.Length == 0 ? new List<string>() : loadout.Problems(Laws.Draft02);
            if (problems.Count > 0) Console.WriteLine($"  {Name(kit)} 在现在的规则（{Laws.Draft02.Version}）下不能上场：{string.Join("；", problems)}");
        }
    }

    // Checking -------------------------------------------------------------------------

    public static bool Check(string kit)
    {
        int code = Trials.Run(new[] { "check", kit });
        Console.WriteLine("运算行数 " + string.Join("，", Scripts(kit).Select(f => $"{Path.GetFileName(f)} {Steps(f)}")) + "，每个文件最多 32");
        foreach (string h in Habits(kit).Concat(Looks(kit)).Concat(Card.Advice(kit)).Concat(code == 0 ? Mismatches(kit, Touch.Measure(kit)).Concat(Guards(kit).Advice).Concat(Blueprints.Advice(kit)).Concat(Field.In(kit) ? Field.Advice(Field.Measure(kit, Sparring())) : Array.Empty<string>()) : Array.Empty<string>())) Console.WriteLine("建议  " + h);
        foreach (string f in Moves(kit).Where(f => f.EndsWith(Blueprints.Extension)).Where(_ => code == 0)) Blueprints.Tell(new(Path.GetFileName(f), File.ReadAllText(f)));
        return code == 0;
    }

    static string[] Scripts(string kit) => Directory.GetFiles(kit, "*.mind").OrderBy(f => f, StringComparer.Ordinal).ToArray();

    static int Steps(string file) => File.ReadAllLines(file).Select(l => l.Split('#')[0].Trim()).Count(l => l != "" && !Regex.IsMatch(l, "^(mindsea/|push |when |save[01] )"));

    static bool IsWeapon(string file) => char.IsDigit(Path.GetFileName(file)[0]);

    static readonly string[] Labels = { "左键", "右键", "松开", "移动", "施法", "自动" };

    static List<string> Comments(string file) => File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.StartsWith('#')).Select(l => l[1..].Trim()).ToList();

    /// <summary>What each key does, written in the file as "# 左键：…". The game shows these lines before a fight.</summary>
    static List<(string Label, string Text)> Keys(string file) => Comments(file)
        .Select(c => Regex.Match(c, @"^(\S\S)[：:]\s*(.+)$")).Where(m => m.Success && Labels.Contains(m.Groups[1].Value))
        .Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();

    static string RightKey(string kit) => Scripts(kit).SelectMany(Keys).Where(k => k.Label == "右键").Select(k => k.Text).FirstOrDefault();

    public static void PrintKeys(string kit)
    {
        foreach (string f in Scripts(kit))
        {
            Console.WriteLine($"{Path.GetFileName(f)}：{Comments(f).FirstOrDefault()}");
            foreach (var (label, text) in Keys(f)) Console.WriteLine($"  {label}：{text}");
        }
        if (Hands.Load(kit).Problems(Mindsea.Laws.Draft02).Count > 0) return;
        Touch.Result real = Touch.Measure(kit);
        Console.WriteLine("实测（和各个陪练打，在同一时刻按与不按各走一遍）");
        foreach (Touch.Weapon w in real.Weapons)
        {
            Console.WriteLine($"  {w.File}");
            foreach (var (label, text) in Touch.Facts(w)) Console.WriteLine($"    {label}：{text}");
        }
        if (real.HasBody) Console.WriteLine($"  body.mind\n    移动：按着方向键时，{real.Obeys:P0} 的时间照着走，其余由功法接管");
        foreach (string f in Guards(kit).Facts) Console.WriteLine("  " + f);
        foreach (Dodge.Blows b in Dodge.Measure(Hands.Load(kit))) Console.WriteLine("  " + Dodge.Fact(b));
        if (Field.In(kit)) Console.WriteLine("  " + Field.Fact(Field.Measure(kit, Sparring())));
        foreach (string m in Mismatches(kit, real).Concat(Guards(kit).Advice)) Console.WriteLine("建议  " + m);
    }

    /// <summary>What the right key keeps off, by a shield or by the weapons and the body.</summary>
    static (List<string> Facts, List<string> Advice) Guards(string kit)
    {
        Loadout mine = Hands.Load(kit);
        if (mine.Shield == null) { var g = Guard.Measure(mine); return (new() { Guard.Fact(g) }, Guard.Advice(g, RightKey(kit)).ToList()); }
        var m = Ward.Measure(kit, Sparring());
        bool hears = Ward.Hears(mine);
        return (Ward.Facts(m, hears).ToList(), Ward.Advice(m, hears).Concat(Guard.Kind(RightKey(kit))).ToList());
    }

    static IEnumerable<string> Mismatches(string kit, Touch.Result real)
    {
        foreach (Touch.Weapon w in real.Weapons)
        {
            var keys = Keys(Path.Combine(kit, w.File));
            foreach (string m in Touch.Mismatches(w, label => keys.FirstOrDefault(k => k.Label == label).Text)) yield return m;
        }
        if (real.HasBody && real.Obeys < .5 && Touch.Reads(File.ReadAllText(Path.Combine(kit, "body.mind")), "stick"))
            yield return $"body.mind：按着方向键时只有 {real.Obeys:P0} 的时间照着走。让方向键优先，或在“移动”里写明什么时候会接管";
    }

    /// <summary>Things the rules allow but that make a loadout awkward to play.</summary>
    static IEnumerable<string> Habits(string kit)
    {
        foreach (string f in Scripts(kit))
        {
            string name = Path.GetFileName(f);
            var code = File.ReadAllLines(f).SelectMany(l => l.Split('#')[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries)).ToHashSet();
            var comments = Comments(f);
            var keys = Keys(f);
            bool Has(string label) => keys.Any(k => k.Label == label);

            if (comments.Count == 0 || keys.Count > 0 && Regex.IsMatch(comments[0], $"^({string.Join("|", Labels)})[：:]"))
                yield return $"{name}：缺少简介。第二行写一句 # 开头的话说它做什么，游戏里会显示";
            else if (comments[0].Length > 25)
                yield return $"{name}：第一句简介有 {comments[0].Length} 个字，最好不超过 25 个";
            foreach (var (label, text) in keys)
                if (text.Length > 20) yield return $"{name}：“{label}”的说明有 {text.Length} 个字，最好不超过 20 个";
            if (comments.Any(c => Regex.IsMatch(c, $"^({string.Join("|", Labels)}):")))
                yield return $"{name}：按键说明要用全角冒号“：”，否则游戏认不出来";

            if (IsWeapon(f))
            {
                if (!code.Contains("held") && !code.Contains("alt") && Has("自动")) continue;       // a weapon that guards by itself, and says so
                if (!code.Contains("held") && !Has("自动")) yield return $"{name}：没有用到 held，玩家按不按左键都一样。故意这样的话写一行“# 自动：…”";
                else if (code.Contains("held")) foreach (string l in new[] { "左键", "松开" }) if (!Has(l)) yield return $"{name}：缺少一行“# {l}：…”，告诉玩家会发生什么";
                bool byBody = Scripts(kit).Any(s => !IsWeapon(s) && File.ReadAllLines(s).Any(l => l.Split('#')[0].Split(' ').Contains("alt")));     // the right key may move the person instead
                if (!code.Contains("alt") && (byBody || Ward.Hears(kit)) && !Has("右键")) continue;
                if (code.Contains("alt") && Ward.Hears(kit)) yield return $"{name}：右键已经管灵盾，剑也听右键的话，一撑盾剑就被叫回来，没法边护边打。去掉剑里的 alt";
                if (!code.Contains("alt")) yield return Has("右键") ? $"{name}：写了右键的说明，但没有用到 alt" : $"{name}：没有用到 alt，按右键没有反应。右键是保护自己，写法见手册“右键护身”";
                else if (!Has("右键")) yield return $"{name}：缺少一行“# 右键：…”，告诉玩家会发生什么";
            }
            else if (name == Ward.ShieldFile)
            {
                if (code.Contains("held") ? !Has("右键") : !Has("自动")) yield return $"{name}：缺少一行“# {(code.Contains("held") ? "右键" : "自动")}：…”，告诉玩家盾什么时候撑起来";
                if (Has("左键")) yield return $"{name}：这份文件里的 held 是右键，不是左键，说明写成“# 右键：…”";
            }
            else
            {
                string label = name == "body.mind" ? "移动" : name.StartsWith("spell.") || name.StartsWith("field.") ? "施法" : "自动";
                bool byKey = label == "自动" && new[] { ("held", "左键"), ("alt", "右键") }.Any(k => code.Contains(k.Item1) && Has(k.Item2));
                bool deaf = name == "body.mind" && !code.Contains("stick");
                if (!Has(label) && !byKey && !deaf) yield return $"{name}：缺少一行“# {label}：…”，告诉玩家会发生什么";
                foreach (var (word, key) in new[] { ("held", "左键"), ("alt", "右键") })
                    if (code.Contains(word) && !Has(key)) yield return $"{name}：用到了 {word}，却缺少一行“# {key}：…”，玩家不知道按键还会影响它";
                if (deaf) yield return $"{name}：没有用到 stick，按方向键人不会听，玩家很难靠走位取胜。加法见手册“听玩家的”" +
                    (keys.Any(k => k.Label == "移动" && Regex.IsMatch(k.Text, "不听|不起作用|没有用|没用|无效")) ? "" : "。故意这样也能上场，但要写一行“# 移动：方向键不起作用，人自己走”告诉玩家");
            }
        }
        if (!File.Exists(Path.Combine(kit, "note.md"))) yield return "缺少 note.md：第一行写“# 名字”，下面一两句介绍整套";
        else if ((File.ReadAllLines(Path.Combine(kit, "note.md")).FirstOrDefault(l => l.Trim() != "" && !l.StartsWith("#")) ?? "").Split('。')[0].Trim().Length < 8)
            yield return "note.md：第一句太短。选招式时只显示第一句，要让人看懂这套怎么打，例如“飞剑守在身前，来剑就迎上去撞开，随后反击。”";
    }

    /// <summary>Part names and looks that the game would silently ignore. The list is a copy of the game's own.</summary>
    static IEnumerable<string> Looks(string kit)
    {
        string[][] Rows(string file) => File.ReadAllLines(file).Where(l => l.Trim() != "" && !l.StartsWith('#')).Select(l => l.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)).ToArray();
        var known = Rows(Path.Combine(Root, "docs", "外观.txt")).Select(r => (Kind: r[0], Look: r[1])).ToHashSet();
        var kinds = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string f in Scripts(kit))
        {
            string[] parts = Path.GetFileName(f).Split('.');
            if (parts[0] is not ("body" or "field" or "shield")) kinds[parts[0]] = parts[0].StartsWith("talisman") ? "talisman" : parts[0] == "spell" ? "spell" : parts[1];
        }
        string file = Path.Combine(kit, "looks.txt");
        string[][] rows = File.Exists(file) ? Rows(file) : Array.Empty<string[]>();
        foreach (string[] r in rows)
        {
            if (r.Length != 2 || !kinds.TryGetValue(r[0], out string kind))
                yield return $"looks.txt：看不懂“{string.Join(" ", r)}”，写法是“部件 外观名”，部件有 {string.Join(" ", kinds.Keys)}";
            else if (!known.Contains((kind, r[1])))
                yield return $"looks.txt：{r[0]} 没有叫“{r[1]}”的外观，可选：{string.Join(" ", known.Where(k => k.Kind == kind).Select(k => k.Look))}";
        }
        var missing = kinds.Keys.Except(rows.Select(r => r[0])).ToList();
        if (missing.Count > 0) yield return $"looks.txt：{string.Join(" ", missing)} 没选外观，会用默认的。清单在 docs/外观.txt";
    }

    /// <summary>Hands over a copy in which the two mouse buttons trade places, because the bench only ever presses the left one.</summary>
    public static void PressingRight(string kit, Action<string> use)
    {
        if (Ward.Hears(kit)) throw new Stop($"{Name(kit)} 的右键是灵盾，不改变剑路。撑着护住多少，用 forge keys 看");
        if (!Scripts(kit).Any(f => Regex.IsMatch(Regex.Replace(File.ReadAllText(f), "#.*", ""), @"\balt\b"))) throw new Stop($"{Name(kit)} 没有用到 alt，按右键没有反应");
        string bench = Directory.CreateTempSubdirectory("forge-").FullName;
        try
        {
            string copy = Directory.CreateDirectory(Path.Combine(bench, Name(kit))).FullName;
            foreach (string f in Scripts(kit))
                File.WriteAllText(Path.Combine(copy, Path.GetFileName(f)), Regex.Replace(File.ReadAllText(f), @"\b(held|alt)\b", m => m.Value == "alt" ? "held" : "alt"));
            foreach (string f in Moves(kit).Except(Scripts(kit))) File.Copy(f, Path.Combine(copy, Path.GetFileName(f)));
            use(copy);
        }
        finally { Directory.Delete(bench, true); }
    }

    // Publishing -----------------------------------------------------------------------

    /// <summary>What the game folder has of this name, the oldest first.</summary>
    public static IEnumerable<(string Folder, DateTime Made)> Published(string name)
    {
        string old = Path.Combine(Game, ".old");
        if (Directory.Exists(old))
            foreach (string d in Directory.GetDirectories(old, name + "-*").Where(IsKit).OrderBy(d => d, StringComparer.Ordinal))
                if (DateTime.TryParseExact(Path.GetFileName(d)[(name.Length + 1)..], "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out DateTime made)) yield return (d, made);
        if (InGame(name) is string now) yield return (now, Directory.GetLastWriteTime(now));
    }

    public static string InGame(string name) => IsKit(Path.Combine(Game, name)) ? Path.Combine(Game, name) : null;

    public static void Publish(string kit)
    {
        string name = Name(kit), target = Path.Combine(Game, name);
        if (new[] { "sparring", "strong" }.Any(s => Directory.Exists(Path.Combine(Root, s, name)))) throw new Stop($"{name} 是陪练或游戏自带的名字，放进去可能顶掉自带的那套，请换个名字");
        if (name.Contains('@')) throw new Stop($"这是旧版，先用 forge back {name.Replace('@', ' ')} 退回，再放进游戏");
        if (!Check(kit)) throw new Stop("还不能上场，没有放进游戏");
        Versions.Keep(kit);
        if (Path.GetFullPath(target) == kit) throw new Stop("它已经在游戏的文件夹里了");
        Place(kit, name);
        Console.WriteLine($"已放进游戏：{target}\n回到游戏的备战界面就能选到");
    }

    /// <summary>Puts a checked kit into the game folder in one move. One of the same name is kept in .old.</summary>
    public static void Place(string kit, string name)
    {
        string target = Path.Combine(Game, name);
        Directory.CreateDirectory(Game);
        string fresh = Path.Combine(Game, ".new-" + Guid.NewGuid().ToString("N"));      // the game skips names starting with a dot
        Directory.CreateDirectory(fresh);
        foreach (string f in Directory.GetFiles(kit).Where(Belongs))
            File.Copy(f, Path.Combine(fresh, Path.GetFileName(f)));
        if (Directory.Exists(target))
        {
            string old = Path.Combine(Game, ".old", $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(Path.GetDirectoryName(old));
            Directory.Move(target, old);
            Console.WriteLine("旧的一版收在 " + old);
        }
        Directory.Move(fresh, target);
    }
}
