using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Stands between the player's Agent and the running game. The Agent starts it (MCP over stdin and stdout) and finds
/// the tools even when the game is not open yet; calls are passed on to the game's own MCP server, which does the work.
/// </summary>
static class Play
{
    static readonly string Address = Environment.GetEnvironmentVariable("MINDSEA_GAME") ?? "http://127.0.0.1:47620/mcp";     // set when testing against another copy
    const string SessionHeader = "Mcp-Session-Id";
    const int OpenWait = 30;        // seconds for the game to be opened, below the usual one-minute limit for a tool
    static readonly string[] Versions = { "2025-11-25", "2025-06-18", "2025-03-26" };
    static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Straight to this computer: a proxy set for the web must not see these.
    static readonly HttpClient game = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(120) };
    static readonly SemaphoreSlim greeting = new(1);
    static TextWriter output;
    static JsonNode client = new JsonObject { ["name"] = "Agent", ["version"] = "1" };      // the game shows this name
    static string session;

    public static async Task Run()
    {
        JsonNode offline = JsonNode.Parse(typeof(Play).Assembly.GetManifestResourceStream("play.json"));
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        while (await input.ReadLineAsync() is { } line)
        {
            if (line.Trim() == "") continue;
            JsonNode message;
            try { message = JsonNode.Parse(line); }
            catch (JsonException) { Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = null, ["error"] = Error(-32700, "Parse error") }); continue; }
            if (message is not JsonObject request || request["id"] == null) continue;       // a notification needs no answer
            _ = Task.Run(async () =>        // so that a ping is answered while a call waits
            {
                var answer = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = request["id"].DeepClone() };
                try { answer["result"] = await Handle((string)request["method"], request["params"] as JsonObject ?? new JsonObject(), offline); }
                catch (NotSupportedException) { answer["error"] = Error(-32601, "Method not found"); }
                catch (Exception e) { answer["result"] = Text("连接游戏时出错：" + e.Message, true); }
                Write(answer);
            });
        }
    }

    static async Task<JsonNode> Handle(string method, JsonObject input, JsonNode offline)
    {
        switch (method)
        {
            case "initialize":
                client = input["clientInfo"]?.DeepClone() ?? client;
                string asked = (string)input["protocolVersion"];
                return new JsonObject
                {
                    ["protocolVersion"] = Versions.Contains(asked) ? asked : Versions[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "mindsea", ["title"] = "识海 · 演法场", ["version"] = "1" },
                    ["instructions"] = offline["instructions"].DeepClone(),
                };
            case "ping": return new JsonObject();
            case "tools/list":
                // The game knows best what its tools take. The copy is for when it is not running.
                return await Ask("tools/list", new JsonObject()) ?? new JsonObject { ["tools"] = offline["tools"].DeepClone() };
            case "tools/call":
                if (await Ask("tools/call", input) is { } result) return result;
                if ((string)input["name"] == "rehearse") return Text("游戏没开，还不能模拟。请用户打开游戏，停在备战界面，再调用 rehearse", true);
                if ((string)input["name"] != "join") return Text("游戏没开，或者刚刚关掉了。请用户打开游戏，再调用 join", true);
                // Joining takes the game up to 40 seconds by itself, so that is left for the next call.
                for (int i = 0; i < OpenWait; i++)
                {
                    await Task.Delay(1000);
                    if (await Ask("ping", new JsonObject()) != null) return Waiting("游戏打开了。请用户在备战界面把一方选成“你的 Agent”，再点开始。马上再调用一次 join");
                }
                return Waiting("游戏还没打开。请用户打开游戏，在备战界面把一方选成“你的 Agent”，再点开始。再调用一次 join 继续等");
            default: throw new NotSupportedException();
        }
    }

    /// <summary>The game's result, or null when the game is not running.</summary>
    static async Task<JsonNode> Ask(string method, JsonObject input)
    {
        try
        {
            await greeting.WaitAsync();
            try
            {
                if (session == null)
                {
                    var hello = new JsonObject { ["protocolVersion"] = Versions[0], ["capabilities"] = new JsonObject(), ["clientInfo"] = client.DeepClone() };
                    using HttpResponseMessage welcome = await Post("initialize", hello);
                    session = welcome.Headers.TryGetValues(SessionHeader, out var values) ? values.First() : "";
                }
            }
            finally { greeting.Release(); }
            using HttpResponseMessage response = await Post(method, input);
            var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync());
            return answer["result"]?.DeepClone() ?? Text("游戏没有接受这次调用：" + answer["error"]?["message"], true);
        }
        catch (HttpRequestException e) when (e.StatusCode == null)
        {
            session = null;         // it was closed, so the next one must be greeted again
            return null;
        }
    }

    static async Task<HttpResponseMessage> Post(string method, JsonObject input)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = input.DeepClone() };
        var request = new HttpRequestMessage(HttpMethod.Post, Address) { Content = new StringContent(message.ToJsonString(Plain), Encoding.UTF8, "application/json") };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        if (!string.IsNullOrEmpty(session)) request.Headers.Add(SessionHeader, session);
        HttpResponseMessage response = await game.SendAsync(request);
        return response.EnsureSuccessStatusCode();
    }

    static JsonObject Waiting(string next) => Text(new JsonObject { ["status"] = "waiting", ["next"] = next }.ToJsonString(Plain), false);

    static JsonObject Text(string text, bool failed) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = failed,
    };

    static JsonObject Error(int code, string message) => new() { ["code"] = code, ["message"] = message };

    static void Write(JsonNode message) { lock (output) output.WriteLine(message.ToJsonString(Plain)); }
}
