using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

/// <summary>A message for the person or their Agent. Nothing else is worth a stack trace.</summary>
sealed class Stop : Exception { public Stop(string message) : base(message) { } }

static class Program
{
    const string Help = """
        MindSea 创造台：检查、试打、看轨迹、复盘、放进游戏。规则全部由内置的规则引擎裁定。

        forge check <名字>                      能不能上场，占多少神识，还缺什么
        forge keys <名字>                       玩家按每个键会发生什么
        forge card <名字> [--find] [--vs 对手…]       核对操作卡 card.txt：卡上说的时机、动作、代价是不是真的
                                                --find 先找找哪种临场判断有用
        forge exam <名字> [--practice]          体检：底子强不强，值不值得练，会不会被一直按着或固定节奏代替
                                                --practice 按 play.txt 里写的打法和陪练打，看输在哪，改了再练
        forge try <名字> [--vs 对手…] [--hold 0.6] [--right]
                                                和陪练各打 6 场，看每个部件起了什么作用
                                                --hold 0.6 表示只在六成时间里按住左键，模拟真人；--hold 0 看一直松手会怎样
                                                --right 只是把左右键对调，用来看变招长什么样；真人的按法用 hands 试
        forge hands <名字> [--vs 对手…] [--level 普通]
                                                像真人那样按键：点一下、先后按、重叠按、来剑才按、换兵器，看哪种按法会吃亏
        forge trace <名字> [--vs 对手] [--start 秒] [--end 秒] [--every 秒] [--hold 0] [--right]
                                                逐段看一场里每件东西在哪、多快
        forge tune <名字> 文件:数字名=数,数… [--vs 对手…] [--hold 0.6] [--hands]
                                                把几个数字换着试，排出哪组最好，不改文件
                                                --hands 按真人的几种按法来排
        forge review [记录名里的几个字] [--start 秒] [--end 秒] [--every 秒]
                                                看游戏里打过的一场，默认是最近一场
        forge versions <名字>                   列出每一版。试打和放进游戏时会自动存一版，旧版也能用“名字@版本号”试打
        forge compare <名字> [版本号…] [--vs 对手…]
                                                各版和同一批对手打，看哪版更好
        forge back <名字> [版本号]              退回旧版，不写版本号就是上一版；现在的样子也会存好
        forge craft <图纸>…                     推演一张图纸会炼出什么剑，长处短处各是什么。不花钱，随便试
                                                图纸可以是文件、存好的名字，或直接写 料 寒铁 1 精铁 0.5 工 养灵
        forge check|publish|share 图纸 <图纸>   检查图纸、放进游戏、存成文件送人
        forge publish <名字>                    检查后放进游戏
        forge share <名字> [部件…] [--by 署名] [--as 新名字] [--to 文件夹]
                                                存成一个文件，发给别人用。只给其中几件就写部件，如 1 talisman2
        forge take <文件> [--as 新名字]         收下别人发来的文件，检查后放进游戏，不会盖掉已有的
        forge list                              列出能用的名字
        forge install [--to 文件夹]             把创造台放进 ~/MindSea，不动玩家已有的招式
        forge play                              由 Agent 自己启动，用来连上游戏、上场打，不用手动运行
        """;

    static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length > 1 && args[0] == Engine.Verb) return Trials.Run(args[1..]);
        try { return Run(args); }
        catch (Exception e) when (e is Stop or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("出错：" + e.Message);
            if (e is UnauthorizedAccessException) Console.Error.WriteLine("多半是 Agent 的沙盒不让写这个位置，请向用户申请许可后重试同一条命令。");
            return 1;
        }
    }

    static int Run(string[] args)
    {
        var words = new List<string>();
        var options = new Dictionary<string, List<string>>();
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) { words.Add(args[i]); continue; }
            string key = args[i];
            if (key is "--right" or "--find" or "--practice" or "--hands") { options[key] = null; continue; }
            if (key is not ("--vs" or "--hold" or "--start" or "--end" or "--every" or "--to" or "--level" or "--by" or "--as")) throw new Stop($"没有 {key} 这个选项，不带参数运行 forge 可看说明");
            options[key] = new List<string>();
            // --vs takes every following name, the others take one number.
            while (i + 1 < args.Length && !args[i + 1].StartsWith("--") && (key == "--vs" || options[key].Count == 0)) options[key].Add(args[++i]);
            if (options[key].Count == 0) throw new Stop($"{key} 后面要写值");
        }
        double Number(string key, double fallback)
        {
            if (!options.TryGetValue(key, out var v)) return fallback;
            return double.TryParse(v[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : throw new Stop($"{key} 后面要写数字，不是 {v[0]}");
        }
        string Hold() => options.ContainsKey("--hold") ? Number("--hold", 1).ToString("0.###", CultureInfo.InvariantCulture) : null;

        string verb = words.Count > 0 ? words[0] : "help";
        if (verb == "help") { Console.WriteLine(Help); return 0; }
        if (verb == "install") { Install.Run(options.TryGetValue("--to", out var to) ? Path.GetFullPath(to[0]) : Kits.Home); return 0; }
        if (verb == "play") { Play.Run().GetAwaiter().GetResult(); return 0; }
        if (verb == "list") { Kits.List(); return 0; }
        if (verb == "review") { Reports.Review(words.ElementAtOrDefault(1), Number("--start", 0), Number("--end", 600), Number("--every", 1)); return 0; }
        string Word(string key) => options.TryGetValue(key, out var v) ? v[0] : null;
        if (verb is not ("share" or "take") && (options.ContainsKey("--by") || options.ContainsKey("--as"))) throw new Stop("--by 和 --as 只能和 share、take 一起用");
        if (verb == "take") { Share.Take(words.ElementAtOrDefault(1) ?? throw new Stop("take 后面要写文件"), Word("--as")); return 0; }
        if (verb == "craft")
        {
            var found = Blueprints.Find(words.Skip(1).ToList());
            if (found.Count == 0) throw new Stop($"找不到图纸 {words[1]}");
            return found.Select(Blueprints.Tell).ToList().All(made => made) ? 0 : 1;
        }
        if (words.ElementAtOrDefault(1) == Blueprints.Word)
        {
            Blueprints.Found one = Blueprints.One(words.Skip(2).ToList());
            if (verb == "check") return Blueprints.Tell(one) ? 0 : 1;
            if (verb == "publish") { Blueprints.Publish(one); return 0; }
            if (verb == "share") { Share.Give(one, Word("--as"), Word("--by"), Word("--to")); return 0; }
            throw new Stop("图纸只能用 craft、check、publish、share");
        }
        if (verb is not ("check" or "share" or "keys" or "try" or "hands" or "trace" or "tune" or "card" or "exam" or "publish" or "versions" or "compare" or "back")) throw new Stop($"没有 {verb} 这个命令，不带参数运行 forge 可看说明");
        if (words.Count < 2) throw new Stop($"{verb} 后面要写配置的名字，forge list 可以列出来");

        string kit = Kits.Find(words[1]);
        if (verb == "share") { Share.Give(kit, words.Skip(2).ToList(), Word("--as"), Word("--by"), Word("--to")); return 0; }
        List<string> foes = options.TryGetValue("--vs", out var named) ? named.SelectMany(Kits.Rivals).ToList() : Kits.Sparring();
        void Fly(string kit)
        {
            if (verb == "try") Reports.Try(kit, foes, Hold());
            else Reports.Trace(kit, named == null ? Kits.Find("听风") : foes[0], Number("--start", 0), Number("--end", 8), Number("--every", .2), Hold());
        }
        if (options.TryGetValue("--level", out var level))
        {
            if (verb != "hands" && !options.ContainsKey("--hands")) throw new Stop("--level 只能和 hands、tune --hands 一起用");
            Hands.Level = Hands.Levels.Contains(level[0]) ? level[0] : throw new Stop($"对手强弱写 {string.Join("、", Hands.Levels)}，不是 {level[0]}");
        }
        bool right = options.ContainsKey("--right");
        if (right && verb is not ("try" or "trace")) throw new Stop("--right 只能和 try、trace 一起用");
        int Version(string s) => int.TryParse(s.Split('@')[^1], out int n) ? n : throw new Stop($"版本号要写数字，不是 {s}");
        if (verb is "try" or "hands" && Hands.Fit(kit)) Versions.Keep(kit);
        switch (verb)
        {
            case "versions": Versions.List(kit); break;
            case "compare": Versions.Compare(kit, words.Skip(2).Select(Version).ToList(), foes); break;
            case "back": Versions.Back(kit, words.Count > 2 ? Version(words[2]) : null); break;
            case "check": return Kits.Check(kit) ? 0 : 1;
            case "card" when options.ContainsKey("--find"): Card.Search(kit, foes); break;
            case "card": return Card.Show(kit, foes, named == null) ? 0 : 1;
            case "keys": Kits.PrintKeys(kit); break;
            case "exam" when options.ContainsKey("--practice"): Card.Practice(kit, foes); break;
            case "exam": Card.Exam(kit, foes); break;
            case "hands": Hands.Try(kit, foes); break;
            case "tune": Reports.Tune(kit, words.Skip(2).ToList(), foes, Hold(), options.ContainsKey("--hands")); break;
            case "publish": Kits.Publish(kit); break;
            default: if (right) Kits.PressingRight(kit, Fly); else Fly(kit); break;
        }
        return 0;
    }
}
