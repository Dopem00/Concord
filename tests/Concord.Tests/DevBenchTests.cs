using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Bridges;
using Concord.Core.Mo2;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>A stand-in for DevBench's REST server on 127.0.0.1 (a plain TCP listener, so no URL reservation is needed):
/// answers /api/health, inspect, papyrus and scenario run / status the way DevBench 1.4x does (api.md, dbharness), and
/// keeps every request it got. Never the real game.</summary>
public sealed class FakeDevBench : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly Thread thread;
    private volatile bool stopped;
    public int Port { get; }
    public readonly List<(string Method, string Path, JsonNode? Body, string Headers)> Calls = [];
    public Func<string, string, JsonNode?, (int, JsonNode)> Handler;

    // the default game: loaded, version 1.41.0, an NPC picked in the console, a scenario that ends two steps a poll
    public bool PlayerLoaded = true;
    public JsonArray? BlockedBy;
    public int StatusPolls;
    public int FailAt = -1;
    public bool Busy;
    public bool NeverEnds;
    public JsonArray? Sent;

    public FakeDevBench()
    {
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Handler = Default;
        thread = new Thread(Loop) { IsBackground = true };
        thread.Start();
    }

    private (int, JsonNode) Default(string method, string path, JsonNode? body)
    {
        if (path == "/api/health") return (200, new JsonObject { ["ok"] = true, ["frame"] = 1234, ["pid"] = 42, ["port"] = Port, ["exe"] = "SkyrimSE.exe", ["vr"] = false });
        var tool = path.StartsWith("/api/tool/") ? path[10..] : "";
        switch (tool)
        {
            case "inspect" when (body?["kind"]?.ToString() == "state"):
            {
                var o = new JsonObject { ["version"] = "1.41.0", ["playerLoaded"] = PlayerLoaded, ["frame"] = 1234 };
                if (BlockedBy != null) o["blockedBy"] = BlockedBy.DeepClone();
                return (200, o);
            }
            case "inspect" when (body?["kind"]?.ToString() == "refs"):
                return (200, new JsonObject { ["refs"] = new JsonArray(new JsonObject { ["formId"] = "0x000A2C94", ["name"] = "Lydia" }) });
            case "papyrus" when (body?["function"]?.ToString() == "GetCurrentGameTime"):
                return (200, new JsonObject { ["returned"] = 10.5 });
            case "scenario" when (body?["action"]?.ToString() == "run"):
                if (Busy) return (409, new JsonObject { ["error"] = "a scenario is running (runId 3)" });
                Sent = body!["steps"]!.AsArray().DeepClone().AsArray();
                return (200, new JsonObject { ["runId"] = 7, ["async"] = true });
            case "scenario" when (body?["action"]?.ToString() == "status"):
            {
                StatusPolls++;
                var total = Sent!.Count;
                var upTo = NeverEnds ? Math.Min(1, total) : Math.Min(total, StatusPolls * 2);
                var results = new JsonArray();
                var failed = false;
                for (var i = 0; i < upTo && !failed; i++)
                {
                    failed = i == FailAt;
                    results.Add(failed ? new JsonObject { ["index"] = i, ["kind"] = "tool", ["ok"] = false, ["error"] = "no such function", ["errorCode"] = 422 }
                        : new JsonObject { ["index"] = i, ["kind"] = "tool", ["ok"] = true, ["elapsedMs"] = 150 });
                }
                var done = !NeverEnds && (failed || upTo == total);
                return (200, new JsonObject
                {
                    ["runId"] = 7, ["done"] = done,
                    ["result"] = new JsonObject { ["ok"] = done && !failed, ["stepsRun"] = results.Count, ["elapsedMs"] = 900, ["results"] = results },
                });
            }
        }
        return (400, new JsonObject { ["error"] = $"unknown tool '{tool}'" });
    }

    private void Loop()
    {
        while (!stopped)
        {
            TcpClient c;
            try { c = listener.AcceptTcpClient(); } catch (SocketException) { return; } catch (ObjectDisposedException) { return; }
            using (c)
            {
                try
                {
                    var s = c.GetStream();
                    var head = new StringBuilder();
                    var buf = new byte[1];
                    while (!head.ToString().EndsWith("\r\n\r\n") && s.Read(buf, 0, 1) == 1) head.Append((char)buf[0]);
                    var lines = head.ToString().Split("\r\n");
                    var first = lines[0].Split(' ');
                    var len = lines.Where(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Select(l => int.Parse(l[15..].Trim())).FirstOrDefault();
                    var body = new byte[len];
                    for (var got = 0; got < len;) got += s.Read(body, got, len - got);
                    var json = len > 0 ? JsonNode.Parse(Encoding.UTF8.GetString(body)) : null;
                    lock (Calls) Calls.Add((first[0], first[1], json, head.ToString()));
                    var (code, answer) = Handler(first[0], first[1], json);
                    var bytes = Encoding.UTF8.GetBytes(answer.ToJsonString());
                    var resp = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} X\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
                    s.Write(resp);
                    s.Write(bytes);
                }
                catch (IOException) { }
            }
        }
    }

    public void Dispose()
    {
        stopped = true;
        listener.Stop();
    }

    /// <summary>A port nothing listens on (taken and given back at once).</summary>
    public static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }
}

/// <summary>guiclid1220: `concord devbench status | run` - DevBench's REST API driven by Concord without an AI, against
/// <see cref="FakeDevBench"/> only (never the game).</summary>
public static class DevBenchTests
{
    private static BridgeResult Bridge(bool ready = true)
    {
        var r = new BridgeResult
        {
            File = "x.json", Source = "test",
            Spec = new BridgeSpec
            {
                Id = "t.take", Title = "Take",
                Actions = [new BridgeAction { Name = "TakeIt", Params = [new BridgeParam { Name = "mood", Options = new() { ["calm"] = "", ["angry"] = "" } }] }],
            },
        };
        if (!ready) r.Status = "broken";
        return r;
    }

    private static JsonArray Steps(BridgeResult? r = null) => TestPlans.BridgeScenario(r ?? Bridge())["steps"]!.AsArray();

    private static string WritePlan(Sandbox sb, BridgeResult? r = null)
    {
        var dir = Path.Combine(sb.Ws, "state", "tests");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "t.take.scenario.json");
        var sc = TestPlans.BridgeScenario(r ?? Bridge());
        if (r != null && r.Status != "ready") sc["ready"] = false;
        File.WriteAllText(file, sc.ToJsonString());
        return file;
    }

    /// <summary>Grok p326: with a "done" field, only "done" ends the waiting: a status that already lists every step (one
    /// still pending, shown not ok) keeps the run going until DevBench says done.</summary>
    [Test]
    public static void Done_field_alone_ends_the_waiting()
    {
        using var fake = new FakeDevBench();
        var polls = 0;
        fake.Handler = (method, path, body) =>
        {
            if (path == "/api/tool/scenario" && body?["action"]?.ToString() == "run") return (200, new JsonObject { ["runId"] = 9, ["async"] = true });
            if (path == "/api/tool/scenario" && body?["action"]?.ToString() == "status")
            {
                polls++;
                var results = new JsonArray(new JsonObject { ["index"] = 0, ["ok"] = true, ["elapsedMs"] = 10 }, new JsonObject { ["index"] = 1, ["ok"] = true, ["elapsedMs"] = 10 });
                return polls < 3
                    ? (200, new JsonObject { ["runId"] = 9, ["done"] = false, ["result"] = new JsonObject { ["results"] = results } })
                    : (200, new JsonObject { ["runId"] = 9, ["done"] = true, ["ok"] = true, ["result"] = new JsonObject { ["results"] = results } });
            }
            return (200, new JsonObject { ["ok"] = true });
        };
        var client = new DevBenchClient(fake.Port);
        var steps = new JsonArray(new JsonObject { ["wait"] = 10 }, new JsonObject { ["wait"] = 10 });
        var run = DevBench.Run(client, new DevBenchRun { Id = "t" }, steps, TimeSpan.FromSeconds(30), () => false, _ => { }, TimeSpan.FromMilliseconds(20));
        Assert.Equal("ran", run.Outcome, "ran: " + run.Error);
        Assert.Equal(3, polls, "waited for done, not for the step count");
    }

    [Test]
    public static void Placeholders_are_found_in_steps_and_inside_the_action_parameters()
    {
        var ph = DevBench.Placeholders(Steps());
        Assert.True(ph.Contains("speaker FormID"), "the speaker: " + string.Join(", ", ph));
        Assert.True(ph.Contains("string: calm | angry"), "the action parameter inside the JSON string: " + string.Join(", ", ph));
        Assert.Equal(2, ph.Count, "each once");
    }

    [Test]
    public static void Fill_by_placeholder_text_first_word_or_parameter_name_and_escapes_json()
    {
        var steps = Steps();
        var filled = DevBench.Fill(steps, new Dictionary<string, string> { ["speaker"] = "0x14", ["mood"] = "an \"angry\" one" });
        Assert.Equal(0, DevBench.Placeholders(filled).Count, "nothing left");
        var call = filled.OfType<JsonObject>().First(s => s["tool"]?.ToString() == "papyrus")["args"]!["args"]!.AsArray();
        Assert.Equal("0x14", call[1]!["form"]!.ToString(), "the speaker's form");
        var inner = JsonNode.Parse(call[2]!.GetValue<string>())!;
        Assert.Equal("an \"angry\" one", inner["mood"]!.ToString(), "the parameter, still valid JSON inside the string");
        Assert.Equal(1, DevBench.Placeholders(steps).Count(p => p == "speaker FormID"), "the plan itself is not changed");
        var byText = DevBench.Fill(steps, new Dictionary<string, string> { ["<speaker FormID>"] = "0x15", ["string: calm | angry"] = "calm" });
        Assert.Equal(0, DevBench.Placeholders(byText).Count, "angle brackets and the full text work too");
        Assert.Equal("calm", JsonNode.Parse(byText.OfType<JsonObject>().First(s => s["tool"]?.ToString() == "papyrus")["args"]!["args"]![2]!.GetValue<string>())!["mood"]!.ToString(), "by text");
    }

    [Test]
    public static void Describe_names_each_step()
    {
        var d = Steps().Select(DevBench.Describe).ToList();
        Assert.Equal("game save concord-test-t.take", d[0], "save");
        Assert.Equal("wait for saveGame", d[1], "waitFor");
        Assert.Contains("papyrus SkyrimNetApi.ExecuteAction", string.Join("|", d), "the call");
        Assert.Contains("wait 10000 ms", string.Join("|", d), "a plain wait");
    }

    [Test]
    public static void Client_talks_to_loopback_only_without_origin_and_reads_errors()
    {
        using var fake = new FakeDevBench();
        using var c = new DevBenchClient(fake.Port);
        var h = c.Health();
        Assert.True(h.Ok, "health answers");
        Assert.Equal(1234, h.Body!["frame"]!.GetValue<int>(), "health body");
        var bad = c.Tool("nope", new JsonObject());
        Assert.Equal(400, bad.Status, "a refused tool");
        Assert.Equal("unknown tool 'nope'", bad.Error, "DevBench's reason, not just the code");
        var head = fake.Calls[0].Headers;
        Assert.Contains("Host: 127.0.0.1:", head, "loopback address");
        Assert.False(head.Contains("Origin:", StringComparison.OrdinalIgnoreCase), "no Origin header (DevBench refuses web-page origins)");
        using var none = new DevBenchClient(FakeDevBench.FreePort());
        var r = none.Health();
        Assert.Equal(0, r.Status, "nothing listening: status 0");
        Assert.Contains("nothing listens on port", r.Error ?? "", "said at once, without the 2 s Windows keeps trying a closed port");
    }

    [Test]
    public static void Run_polls_status_and_reports_every_step()
    {
        using var fake = new FakeDevBench();
        using var c = new DevBenchClient(fake.Port);
        var steps = DevBench.Fill(Steps(), new Dictionary<string, string> { ["speaker"] = "0x14", ["mood"] = "calm" });
        var seen = new List<int>();
        var run = DevBench.Run(c, new DevBenchRun { Id = "t.take" }, steps, TimeSpan.FromSeconds(20), () => false, s => seen.Add(s.Index), TimeSpan.FromMilliseconds(20));
        Assert.Equal("ran", run.Outcome, "all steps ran: " + run.Error);
        Assert.True(run.Ok, "ok");
        Assert.Equal(steps.Count, run.StepsRun, "steps run");
        Assert.Equal(Enumerable.Range(0, steps.Count).ToList().Count, seen.Distinct().Count(), "each step reported once");
        Assert.Equal("7", run.RunId, "the run id");
        Assert.Equal(steps.ToJsonString(), fake.Sent!.ToJsonString(), "the filled steps were sent as they are");
        var runCall = fake.Calls.First(x => x.Path == "/api/tool/scenario");
        Assert.True(runCall.Body!["async"]!.GetValue<bool>(), "async run");
        Assert.True(fake.Calls.Where(x => x.Body?["action"]?.ToString() == "status").All(x => x.Body!["verbose"]!.GetValue<bool>()), "status with the transcript (verbose)");
    }

    [Test]
    public static void Run_stops_at_a_failed_step_busy_and_timeout()
    {
        var steps = DevBench.Fill(Steps(), new Dictionary<string, string> { ["speaker"] = "0x14", ["mood"] = "calm" });
        using (var fake = new FakeDevBench { FailAt = 2 })
        using (var c = new DevBenchClient(fake.Port))
        {
            var run = DevBench.Run(c, new DevBenchRun(), steps, TimeSpan.FromSeconds(20), () => false, _ => { }, TimeSpan.FromMilliseconds(20));
            Assert.Equal("step-failed", run.Outcome, "a failed step");
            Assert.Contains("step 3 of", run.Error ?? "", "which step");
            Assert.Contains("no such function", run.Error ?? "", "DevBench's reason");
        }
        using (var fake = new FakeDevBench { Busy = true })
        using (var c = new DevBenchClient(fake.Port))
            Assert.Equal("busy", DevBench.Run(c, new DevBenchRun(), steps, TimeSpan.FromSeconds(5), () => false, _ => { }, TimeSpan.FromMilliseconds(20)).Outcome, "409 = busy");
        using (var fake = new FakeDevBench { NeverEnds = true })
        using (var c = new DevBenchClient(fake.Port))
        {
            var run = DevBench.Run(c, new DevBenchRun(), steps, TimeSpan.FromMilliseconds(300), () => false, _ => { }, TimeSpan.FromMilliseconds(20));
            Assert.Equal("timeout", run.Outcome, "no end in time");
            Assert.Contains("may still go on in the game", run.Error ?? "", "said plainly");
            var stopped = DevBench.Run(c, new DevBenchRun(), steps, TimeSpan.FromSeconds(20), () => true, _ => { }, TimeSpan.FromMilliseconds(20));
            Assert.Equal("stopped", stopped.Outcome, "the stop signal");
        }
    }

    [Test]
    public static void Live_values_fill_the_speaker_and_the_next_hour()
    {
        using var fake = new FakeDevBench();
        using var c = new DevBenchClient(fake.Port);
        var v = DevBench.LiveValues(c, ["speaker FormID", "now + 1", "string: calm | angry"]);
        Assert.Equal("0x000A2C94", v["speaker FormID"], "the console-picked reference");
        Assert.Equal("13", v["now + 1"], "day 10.5 = 12:00, the hour after = 13");
        Assert.False(v.ContainsKey("string: calm | angry"), "an action parameter is never guessed");
    }

    [Test]
    public static void Find_reads_config_overwrite_first_and_the_runtime_ports()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/DevBench/SKSE/Plugins/devbench.dll"] = "x",
            ["mods/DevBench/SKSE/Plugins/devbench/config.json"] = "{\"enabled\": true, \"port\": 8931}",
        });
        var inst = new Instance(sb.Root);
        var s = DevBench.Find(inst, "Test");
        Assert.Equal("DevBench", s.Mod, "the mod");
        Assert.True(s.ServerOn, "server on");
        Assert.Equal(8931, s.Ports[0], "config.json's port first");
        Assert.Equal("config.json", s.PortFrom, "from");
        Assert.True(s.Ports.Contains(DevBench.DefaultPort), "the default as the last try");
        sb.Write("overwrite/SKSE/Plugins/devbench/config.json", "{\"enabled\": false, \"port\": 8940}");
        sb.Write("overwrite/SKSE/Plugins/devbench/runtime.json", "{\"port\": 8941}");
        s = DevBench.Find(inst, "Test");
        Assert.False(s.ServerOn, "the overwrite copy wins (DevBench rewrites it there)");
        Assert.Equal("8940,8941,8920", string.Join(",", s.Ports), "config, then the port its last start wrote, then the default");
    }

    [Test]
    public static void Cli_status_and_run_against_the_fake_server()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/DevBench/SKSE/Plugins/devbench.dll"] = "x",
            ["mods/DevBench/SKSE/Plugins/devbench/config.json"] = "{\"enabled\": true, \"port\": 8920}",
        });
        var game = DevBench.GameProcess;
        DevBench.GameProcess = () => null;
        try
        {
            using var fake = new FakeDevBench();
            var port = fake.Port.ToString();
            var (code, text) = sb.Run("devbench", "status", "--port", port, "--json");
            Assert.Equal(0, code, text);
            var j = JsonNode.Parse(text)!;
            Assert.True(j["answering"]!.GetValue<bool>() && j["ready"]!.GetValue<bool>(), "answering and ready: " + text);
            Assert.Equal("1.41.0", j["version"]!.ToString(), "DevBench's version");
            Assert.Equal("--port", j["port_from"]!.ToString(), "the port given");

            // nothing listening, no game: said plainly, still a status (exit 0)
            (code, text) = sb.Run("devbench", "status", "--port", FakeDevBench.FreePort().ToString(), "--json");
            Assert.Equal(0, code, text);
            j = JsonNode.Parse(text)!;
            Assert.False(j["answering"]!.GetValue<bool>(), "not answering");
            Assert.Contains("The game is not running", j["say"]!.ToString(), "plain words");

            // run: no plan yet
            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port);
            Assert.Equal(1, code, text);
            Assert.Contains("concord test export t.take", text, "how to get the plan");

            WritePlan(sb);
            // a value the game cannot know: refused with the list
            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port);
            Assert.Equal(1, code, text);
            Assert.Contains("<string: calm | angry>", text, "the missing parameter is named");
            Assert.Contains("--set", text, "how to give it");
            Assert.False(text.Contains("<speaker FormID>"), "the speaker came from the console pick: " + text);

            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port, "--set", "mood=angry", "--progress", "jsonl");
            Assert.Equal(0, code, text);
            Assert.Contains("result: DevBench ran all", text, "the plain result");
            Assert.Contains("step 1/", text, "progress per step");
            Assert.Contains("{\"step\":\"devbench\",\"done\":1", text, "M3 progress lines");
            Assert.Contains("concord test record t.take", text, "what to do next");
            var rec = JsonNode.Parse(File.ReadAllText(Path.Combine(sb.Ws, "state", "tests", "t.take.run.json")))!;
            Assert.Equal("ran", rec["outcome"]!.ToString(), "run.json outcome");
            Assert.Equal("0x000A2C94", rec["filled"]!["speaker FormID"]!.ToString(), "the filled values are kept");
            Assert.Equal("angry", rec["filled"]!["mood"]!.ToString(), "the --set value");
            Assert.True(rec["steps"]!.AsArray().Count > 5 && rec["proposed"] != null, "steps and the log check");

            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port, "--set", "mood=calm", "--json");
            Assert.Equal(0, code, text);
            Assert.Equal("ran", JsonNode.Parse(text)!["outcome"]!.ToString(), "--json: only the run object on stdout");

            fake.Busy = true;
            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port, "--set", "mood=calm");
            Assert.Equal(3, code, "busy = exit 3 (M16): " + text);
            fake.Busy = false;

            fake.PlayerLoaded = false;
            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port, "--set", "mood=calm");
            Assert.Equal(1, code, text);
            Assert.Contains("no game is loaded", text, "refused before any step");
            fake.PlayerLoaded = true;
            fake.BlockedBy = [new JsonObject { ["name"] = "Main Menu", ["hint"] = "load a save" }];
            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port, "--set", "mood=calm");
            Assert.Contains("Main Menu", text, "the blocking menu named");
            // the overlays mods keep open beside the HUD are in blockedBy too (the lead's in-game check 21 Dec: "Not ready:
            // the game shows BTPS Menu" in a playable game): ready, the overlays listed as information
            fake.BlockedBy = [new JsonObject { ["name"] = "BTPS Menu" }, new JsonObject { ["name"] = "TrueHUD" }, new JsonObject { ["name"] = "HUD Menu" }];
            (code, text) = sb.Run("devbench", "status", "--port", port, "--json");
            j = JsonNode.Parse(text)!;
            Assert.True(j["ready"]!.GetValue<bool>() && j["blocked_by"] == null, "overlays only: ready, " + text);
            Assert.Equal("BTPS Menu,TrueHUD,HUD Menu", string.Join(",", j["overlays"]!.AsArray().Select(x => x!.ToString())), "the overlays listed");
            Assert.Contains("tests can run", j["say"]!.ToString(), "said ready");
            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port, "--set", "mood=calm");
            Assert.Equal(0, code, "overlays do not stop a run: " + text);
            // an overlay before a blocking menu: the blocking one is named
            fake.BlockedBy = [new JsonObject { ["name"] = "BTPS Menu" }, new JsonObject { ["name"] = "Dialogue Menu", ["hint"] = "close the dialogue" }];
            (code, text) = sb.Run("devbench", "status", "--port", port, "--json");
            j = JsonNode.Parse(text)!;
            Assert.False(j["ready"]!.GetValue<bool>(), "a blocking menu: not ready");
            Assert.Contains("Dialogue Menu", j["say"]!.ToString(), "the blocking menu named, not the overlay");
            Assert.False(j["blocked_by"]!.ToString().Contains("BTPS"), "the overlay is not the blocker");
            fake.BlockedBy = null;

            WritePlan(sb, Bridge(ready: false));
            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port, "--set", "mood=calm");
            Assert.Equal(1, code, text);
            Assert.Contains("NOT READY", text, "a plan that is not ready");
            (code, text) = sb.Run("devbench", "run", "t.take", "--port", port, "--set", "mood=calm", "--force");
            Assert.Equal(0, code, "--force runs it: " + text);
            // (every call here names the fake's port: without --port the profile's ports end with 8920, where a real
            // game could be listening on this PC)
        }
        finally { DevBench.GameProcess = game; }
    }

    [Test]
    public static void Cli_refuses_when_devbench_is_missing_or_switched_off()
    {
        using var sb = new Sandbox();
        var game = DevBench.GameProcess;
        DevBench.GameProcess = () => "SkyrimSE.exe pid 1";
        try
        {
            var (code, text) = sb.Run("devbench", "run", "t.take");
            Assert.Equal(1, code, text);
            WritePlan(sb);
            (code, text) = sb.Run("devbench", "run", "t.take");
            Assert.Contains("DevBench is not enabled in this profile", text, "not installed");
            sb.Write("mods/DevBench/SKSE/Plugins/devbench.dll", "x");
            sb.Write("mods/DevBench/SKSE/Plugins/devbench/config.json", "{\"enabled\": false}");
            File.AppendAllText(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"), "+DevBench\n");
            (code, text) = sb.Run("devbench", "run", "t.take");
            Assert.Contains("switched off", text, "server off");
            (code, text) = sb.Run("devbench", "status", "--port", FakeDevBench.FreePort().ToString());
            Assert.Equal(0, code, text);
            Assert.Contains("server OFF", text, "status says it");
            Assert.False(Concord.Cli.Program.Writes(["devbench", "run", "t.take"]), "no workspace lock: it waits on the game");
            (code, text) = sb.Run("devbench", "nonsense");
            Assert.Equal(1, code, text);
            Assert.Contains("status | run", text, "the actions");
            (code, text) = sb.Run("help", "devbench");
            Assert.Contains("devbench run ID", text, "usage");
        }
        finally { DevBench.GameProcess = game; }
    }
}
