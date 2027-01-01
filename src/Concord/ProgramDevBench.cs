using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord devbench status | run ID: a test plan Concord exported (state\tests\&lt;id&gt;.scenario.json) run through
/// DevBench's plain local REST connection, without an AI (the window's "Run test" button). Reads the game through DevBench;
/// writes only state\tests\&lt;id&gt;.run.json. Refuses, in plain words, when the game or DevBench's server is not there.</summary>
public static partial class Program
{
    private static int RunDevBench(Workspace ws, List<string> a, Dictionary<string, string> o, string[] raw)
    {
        if (a.Count == 0 || a[0] is not ("status" or "run"))
            return Fail("usage: concord devbench status [--port N] [--json] | run ID [--set \"NAME=VALUE\"]... [--port N] [--wait SECONDS] [--force] [--json] [--progress jsonl]");
        if (o.TryGetValue("port", out var ps) && (!int.TryParse(ps, out var given) || given is <= 0 or > 65535))
            return Fail($"--port '{ps}': a port number (DevBench's default is {DevBench.DefaultPort})");
        var setup = DevBench.Find(new Instance(ws.Config.Instance), ws.Config.Profile);
        var ports = o.ContainsKey("port") ? [int.Parse(o["port"])] : setup.Ports;
        return a[0] == "status" ? DevBenchStatus(setup, ports, o) : DevBenchRunPlan(ws, a, o, raw, setup, ports);
    }

    private static int DevBenchStatus(DevBenchSetup setup, List<int> ports, Dictionary<string, string> o)
    {
        var game = DevBench.GameProcess();
        var conn = DevBench.Connect(ports);
        JsonNode? state = null;
        if (conn is { } c)
        {
            var st = c.Client.Tool("inspect", new JsonObject { ["kind"] = "state" }, TimeSpan.FromSeconds(10));
            state = st.Body;
            c.Client.Dispose();
        }
        var blocked = Blocked(state);
        var overlays = DevBench.Menus(state).Overlays;
        var loaded = state?["playerLoaded"] is JsonValue pl && pl.TryGetValue<bool>(out var b) && b;
        var say = conn != null ? blocked != null ? $"DevBench answers, but {blocked}." : loaded ? "DevBench answers and a game is loaded: tests can run."
                : "DevBench answers; load a save before running a test."
            : NotAnswering(setup, ports, game, o.ContainsKey("port"));
        var j = new JsonObject
        {
            ["installed"] = setup.Mod != null,
            ["mod"] = setup.Mod,
            ["config"] = setup.ConfigFile,
            ["server_on"] = setup.ServerOn,
            ["ports"] = new JsonArray(ports.Select(p => (JsonNode)p).ToArray()),
            ["port_from"] = o.ContainsKey("port") ? "--port" : setup.PortFrom,
            ["game_running"] = game != null,
            ["game"] = game,
            ["answering"] = conn != null,
            ["port"] = conn?.Client.Port,
            ["health"] = conn?.Health.DeepClone(),
            ["version"] = state?["version"]?.DeepClone(),
            ["player_loaded"] = conn != null ? loaded : null,
            ["blocked_by"] = blocked,
            // the menus mods keep open beside the HUD: information, never in the way
            ["overlays"] = new JsonArray(overlays.Select(m => (JsonNode)m).ToArray()),
            ["ready"] = conn != null && loaded && blocked == null,
            ["say"] = say,
        };
        if (o.ContainsKey("json"))
        {
            Console.WriteLine(j.ToJsonString(Json.Options));
            return 0;
        }
        Console.WriteLine($"DevBench: {(setup.Mod != null ? $"enabled ({setup.Mod})" : "not enabled in this profile")}; server {(setup.ServerOn ? "on" : "OFF")} in " +
                          $"{setup.ConfigFile ?? "(no config.json: DevBench's defaults, server on)"}");
        Console.WriteLine($"  ports tried: {string.Join(", ", ports)} (first from {j["port_from"]}); game: {game ?? "not running"}");
        if (conn != null)
            Console.WriteLine($"  answering on 127.0.0.1:{conn.Value.Client.Port}: version {state?["version"]?.ToString() ?? "?"}, " +
                              $"frame {conn.Value.Health["frame"]?.ToString() ?? "?"}, player loaded {(loaded ? "yes" : "no")}");
        if (overlays.Count > 0) Console.WriteLine($"  open beside the HUD (not in the way): {string.Join(", ", overlays)}");
        Console.WriteLine(say);
        return 0;
    }

    /// <summary>Why nothing answered, in plain words, from what Concord can see without the server.</summary>
    private static string NotAnswering(DevBenchSetup setup, List<int> ports, string? game, bool portGiven) =>
        !portGiven && setup.Mod == null ? "DevBench is not enabled in this profile: install it through Mod Organizer and enable it, then start the game."
        : !portGiven && !setup.ServerOn ? $"DevBench's server is switched off (\"enabled\": false in {setup.ConfigFile}). With the game closed, set it to true, start the game and load a save."
        : game == null ? "The game is not running. Start it through Mod Organizer and load a save, then try again."
        : $"The game is running ({game}) but DevBench does not answer on 127.0.0.1 port {string.Join(" / ", ports)}: it may still be starting (try again in a minute), " +
          "or its server is off.";

    /// <summary>The menu that blocks play (DevBench 1.34+: blockedBy with a hint), in words, or null. The overlays mods keep
    /// open beside the HUD (BTPS Menu, TrueHUD ...) are in blockedBy too and block nothing (DevBench.Menus).</summary>
    private static string? Blocked(JsonNode? state) =>
        DevBench.Menus(state).Blocking is { } first
            ? $"the game shows {first["name"]?.ToString() ?? "a menu"}{(first["hint"] is { } h ? $" ({h})" : "")}" : null;

    private static int DevBenchRunPlan(Workspace ws, List<string> a, Dictionary<string, string> o, string[] raw, DevBenchSetup setup, List<int> ports)
    {
        if (a.Count < 2) return Fail("usage: concord devbench run ID [--set \"NAME=VALUE\"]... (ID: a bridge id or Chronicle type with an exported plan)");
        var id = a[1];
        // the id names a file in state\tests: no folder part, no ".." (Grok p326)
        if (id.Length == 0 || id.IndexOfAny(['\\', '/', ':']) >= 0 || id.Contains("..") || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return Fail($"'{id}' is not a test id: a plan's id has no folder part (concord test plan lists them)");
        var plan = Path.Combine(ws.StateDir, "tests", id + ".scenario.json");
        if (!File.Exists(plan)) return Fail($"no test plan for '{id}' to run: export it first with concord test export {id} (it writes {plan})");
        if (JsonNode.Parse(File.ReadAllText(plan)) is not JsonObject scenario || scenario["steps"] is not JsonArray steps)
            return Fail($"{plan} holds no steps: export it again with concord test export {id}");
        if (scenario["ready"] is JsonValue rv && rv.TryGetValue<bool>(out var ready) && !ready && !o.ContainsKey("force"))
            return Fail($"the plan for '{id}' says NOT READY ({scenario["status"]}): fix that first (concord test plan {id} says what), or run it anyway with --force");
        // --set may be given more than once: read from the command line itself (the options keep only the last)
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < raw.Length - 1; i++)
            if (raw[i].Equals("--set", StringComparison.OrdinalIgnoreCase))
            {
                var kv = raw[i + 1];
                var eq = kv.IndexOf('=');
                if (eq <= 0) return Fail($"--set '{kv}': use --set \"NAME=VALUE\" (NAME: a placeholder such as \"speaker FormID\", or an action parameter's name)");
                values[kv[..eq].Trim()] = kv[(eq + 1)..].Trim();
            }
        var wait = TimeSpan.FromSeconds(o.TryGetValue("wait", out var ws_) && int.TryParse(ws_, out var w) && w > 0 ? w : 600);
        var json = o.ContainsKey("json");
        var progress = o.GetValueOrDefault("progress") == "jsonl";
        void Say(string line) { if (!json) Console.WriteLine(line); }

        // the game and DevBench first: everything after needs both
        if (!o.ContainsKey("port") && setup.Mod == null || !o.ContainsKey("port") && !setup.ServerOn)
            return Fail(NotAnswering(setup, ports, DevBench.GameProcess(), false));
        if (DevBench.Connect(ports) is not { } conn) return Fail(NotAnswering(setup, ports, DevBench.GameProcess(), o.ContainsKey("port")));
        using var client = conn.Client;
        var state = client.Tool("inspect", new JsonObject { ["kind"] = "state" }, TimeSpan.FromSeconds(15));
        if (Blocked(state.Body) is { } blocked) return Fail($"DevBench answers, but {blocked}. Load a save you can lose, then run the test again.");
        if (state.Body?["playerLoaded"] is JsonValue lv && lv.TryGetValue<bool>(out var loaded) && !loaded)
            return Fail("DevBench answers, but no game is loaded yet. Load a save you can lose, then run the test again.");

        // the placeholders: given with --set, else the two the live game knows, else a refusal that lists them
        var filled = DevBench.Fill(steps, values);
        var live = DevBench.LiveValues(client, DevBench.Placeholders(filled));
        foreach (var (k, v) in live) values.TryAdd(k, v);
        filled = DevBench.Fill(steps, values);
        var missing = DevBench.Placeholders(filled);
        if (missing.Count > 0)
            return Fail($"the plan for '{id}' needs {missing.Count} value{(missing.Count == 1 ? "" : "s")} only you or the game know:\n" +
                        string.Join("\n", missing.Select(m => $"  <{m}>{(m.Equals("speaker FormID", StringComparison.OrdinalIgnoreCase) ? ": open the console and click the NPC who should act (or --set \"speaker FormID=0x...\")" : "")}")) +
                        $"\n  give each with --set \"NAME=VALUE\", e.g. concord devbench run {id} --set \"{missing[0]}=...\"");

        var run = new DevBenchRun
        {
            Id = id, Plan = plan, Started = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            DevbenchVersion = state.Body?["version"]?.ToString(), Filled = values,
        };
        var started = DateTime.Now;
        Say($"running '{id}' through DevBench on 127.0.0.1:{client.Port} ({steps.Count} steps; the game must stay open)");
        foreach (var (k, v) in values) Say($"  <{k}> = {v}");
        DevBench.Run(client, run, filled, wait,
            // the window's Stop: the same cancel file as every other command (Cancel: CONCORD_CANCEL_FILE or
            // <workspace>\gui\cancel, counted from this process's start, so a Stop pressed during the checks above
            // counts too; Grok p326)
            () => Concord.Core.Util.Cancel.Requested,
            s =>
            {
                Say($"  step {s.Index + 1}/{run.Total} {(s.Ok ? "ok" : "FAILED")}: {s.What}{(s.Ms is { } ms ? $" ({ms / 1000.0:0.0} s)" : "")}{(s.Error != null ? $" - {s.Error}" : "")}");
                if (progress)
                    Console.Error.WriteLine(new JsonObject
                    {
                        ["step"] = "devbench", ["done"] = run.Steps.Count, ["total"] = run.Total,
                        ["elapsed_s"] = Math.Round((DateTime.Now - started).TotalSeconds, 1),
                    }.ToJsonString());
            });

        // what the Papyrus log shows since the start: a proposed result, never recorded by itself
        try
        {
            var (proposed, lines) = TestPlans.Check(id, GameLogs.Read(MyGames(o, InstanceOrNull(ws)), started.AddSeconds(-5), InstanceOrNull(ws)?.IsVr));
            run.Proposed = proposed;
            run.LogLines = lines.TakeLast(40).ToList();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or FileNotFoundException or DirectoryNotFoundException)
        {
            run.Proposed = "no log check (" + Plain(e) + ")";
        }
        var file = Path.Combine(ws.StateDir, "tests", id + ".run.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Json.Write(file, run);
        if (json) Console.WriteLine(JsonSerializer.Serialize(run, Json.Options));
        else
        {
            Console.WriteLine(run.Outcome switch
            {
                "ran" => $"result: DevBench ran all {run.Total} steps.",
                "step-failed" => $"result: the test stopped at {run.Error}.",
                "busy" => $"result: DevBench is busy with another scenario ({run.Error}); try again when it ends.",
                "timeout" => $"result: {run.Error}.",
                "stopped" => $"result: {run.Error}.",
                _ => $"result: DevBench did not start the test: {run.Error}.",
            });
            Console.WriteLine($"log check: {run.Proposed}");
            foreach (var l in run.LogLines.TakeLast(10)) Console.WriteLine("  " + l);
            Console.WriteLine($"record what you saw: concord test record {id} passed|failed|blocked|partial --note \"...\"");
            Console.WriteLine($"-> {file}");
        }
        // M16: 0 ran, 1 failed / refused / stopped, 3 busy
        return run.Outcome switch { "ran" => 0, "busy" => 3, _ => 1 };
    }
}
