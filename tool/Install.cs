using System;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

/// <summary>Puts the workshop from an unpacked package into the player's MindSea folder, beside Loadouts and Battles.</summary>
static class Install
{
    /// <summary>How each Agent is told to start "forge play". They look for it under these names, and only all understand a full path.</summary>
    static (string File, string Text)[] Connections(string program)
    {
        string json = JsonSerializer.Serialize(program, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return new[]
        {
            (".mcp.json", $$"""{ "mcpServers": { "mindsea": { "type": "stdio", "command": {{json}}, "args": ["play"] } } }"""),
            (".claude/settings.json", """{ "permissions": { "allow": ["mcp__mindsea__rehearse", "mcp__mindsea__join", "mcp__mindsea__act"] } }"""),
            (".codex/config.toml", $"""
                # Codex 只在你信任这个文件夹时读取这里。
                [mcp_servers.mindsea]
                command = {json}
                args = ["play"]
                default_tools_approval_mode = "approve"
                # 模拟对局最多算 40 秒，加上等待会超过默认的 60 秒
                tool_timeout_sec = 90
                """),
            (".agents/mcp_config.json", $$"""{ "mcpServers": { "mindsea": { "command": {{json}}, "args": ["play"] } } }"""),
        };
    }

    public static void Run(string to)
    {
        string from = Kits.Root, program = Path.Combine(to, Path.GetFileName(Environment.ProcessPath));
        if (Path.GetDirectoryName(Environment.ProcessPath) != from) throw new Stop("这是从源码编译的，请用 GitHub Releases 里的成品来安装");

        if (Path.GetFullPath(from) != Path.GetFullPath(to))
        {
            // The workshop's own files: replaced one by one, so nothing else in these folders is lost.
            foreach (string f in new[] { "AGENTS.md", "CLAUDE.md" }) Put(Path.Combine(from, f), Path.Combine(to, f));
            // A part that a sparring kit no longer has would make it too heavy to fight.
            foreach (string shelf in new[] { "sparring", "strong" })
                foreach (string kit in Directory.GetDirectories(Path.Combine(from, shelf)).Where(k => Directory.Exists(Path.Combine(to, shelf, Path.GetFileName(k)))))
                    foreach (string f in Directory.GetFiles(Path.Combine(to, shelf, Path.GetFileName(kit)), "*.mind"))
                        if (!File.Exists(Path.Combine(kit, Path.GetFileName(f)))) File.Delete(f);
            foreach (string folder in new[] { "docs", "sparring", "strong" }) PutAll(Path.Combine(from, folder), Path.Combine(to, folder));
            // The player's: only what is missing.
            foreach (string kit in Directory.GetDirectories(Path.Combine(from, "works")))
                if (!Directory.Exists(Path.Combine(to, "works", Path.GetFileName(kit)))) PutAll(kit, Path.Combine(to, "works", Path.GetFileName(kit)));
                else if (Versions.Bring(to, kit) is > 0 and int n) Console.WriteLine($"{Path.GetFileName(kit)} 和这一版带来的不同，你的没动，带来的存成了 {Path.GetFileName(kit)}@{n}。想换：forge back {Path.GetFileName(kit)} {n}");
            Put(Environment.ProcessPath, program);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        // The player or their Agent may have added to these, so an existing one stays.
        foreach (var (file, text) in Connections(program))
        {
            string path = Path.Combine(to, file);
            if (File.Exists(path)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text + "\n");
        }

        // The game shows these lines to the player, and offers to copy the last one.
        Console.WriteLine($"""
            创造台已放进 {to}
            用你自己的 Agent 打开这个文件夹，把想法告诉它。
            做好以后，回到备战界面就能选到。
            我想创造一套招式：一把重剑，先悬到对手头顶，再砸下来。
            """);
    }

    static void PutAll(string from, string to)
    {
        foreach (string f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".meta")))      // Unity's
            Put(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }

    /// <summary>Writes the contents only, without a download mark the source may carry, and never leaves half a file.</summary>
    static void Put(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        string half = to + ".new";
        File.WriteAllBytes(half, File.ReadAllBytes(from));
        File.Move(half, to, true);
    }
}
