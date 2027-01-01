using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>The bridge end to end with the fake concord.exe: the protocol, runs and their events, the confirm token,
/// running.json, the folder check on picks and drops.</summary>
public static class BridgeTests
{
    private static (BridgeHost Host, FakeUi Ui, FakeCli Cli, string Settings) Make(params string[] caps) => Make(1, caps);

    private static (BridgeHost Host, FakeUi Ui, FakeCli Cli, string Settings) Make(int grace, params string[] caps)
    {
        var ui = new FakeUi();
        var cli = new FakeCli(caps);
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        // grace: a stop answers as soon as the program ends, but on a busy PC one that has just started needs long to see it: tests
        // that expect a gentle end give it a minute, the others do not wait
        var host = new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(grace) }, ui, cli);
        return (host, ui, cli, settings);
    }

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    private static async Task<string> UseList(BridgeHost h)
    {
        var inst = Fake.Instance("Main");
        var r = await Ask(h, "workspace.use", new JsonObject { ["instance"] = inst, ["profile"] = "Main" });
        Assert.True(Json.Ok(r), "workspace.use: " + Json.Text(r));
        var root = r["data"]!["workspace"]!["root"]!.GetValue<string>();
        Directory.CreateDirectory(Path.Combine(root, "state"));
        return root;
    }

    [Test]
    public static async Task ProtocolEnvelope()
    {
        var (h, _, _, _) = Make();
        Assert.Equal("bad-message", Json.Code(Json.Parse(await h.HandleAsync("not json"))), "not JSON");
        Assert.Equal("bad-version", Json.Code(Json.Parse(await h.HandleAsync("""{"v":2,"id":"a","type":"hello"}"""))), "another version");
        Assert.Equal("bad-message", Json.Code(Json.Parse(await h.HandleAsync("""{"v":1,"type":"hello"}"""))), "no id");
        var unknown = Json.Parse(await h.HandleAsync(Json.Req("format.disk", id: "x9")));
        Assert.Equal("unknown-type", Json.Code(unknown), "unknown type");
        Assert.Equal("x9", unknown["re"]!.GetValue<string>(), "the reply names the request");
        var hello = await Ask(h, "hello");
        Assert.True(Json.Ok(hello), "hello");
        Assert.Equal(1, hello["data"]!["protocol"]!.GetValue<int>(), "protocol version");
        Assert.Equal("9.9.9", hello["data"]!["concord"]!["version"]!.GetValue<string>(), "concord version");
        Assert.Equal("ask", hello["data"]!["settings"]!["internet"]!.GetValue<string>(), "settings in hello");
        foreach (var t in Protocol.Types) Assert.False(Json.Code(await Ask(h, t)) == "unknown-type", $"'{t}' is answered");
    }

    [Test]
    public static async Task RunEventsAndRunningFile()
    {
        var (h, ui, _, _) = Make();
        var root = await UseList(h);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "progress");
        Environment.SetEnvironmentVariable(Fake.ArgVar, "0");
        var r = await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("status"), ["track"] = true, ["steps"] = Json.Arr("status") });
        Assert.True(Json.Ok(r), "run: " + Json.Text(r));
        var id = r["data"]!["runId"]!.GetValue<string>();
        var exit = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == id);
        Assert.Equal("ok", exit["data"]!["outcome"]!.GetValue<string>(), "outcome");
        Assert.True(ui.Events("run.started").Any(e => e["data"]!["argv"]!.AsArray().Select(a => a!.GetValue<string>()).Contains("--workspace")), "argv with --workspace");
        Assert.Equal(3, ui.Events("run.progress").Count, "progress events");
        Assert.True(ui.Events("run.output").Any(e => e["data"]!["line"]!.GetValue<string>() == "result line"), "output events");
        await Task.Delay(300);
        Assert.False(File.Exists(RunningFile.PathFor(root)), "running.json gone after the end");
        var finished = Directory.GetFiles(RunningFile.FinishedDir(root));
        Assert.Equal(1, finished.Length, "moved to gui\\finished");
        Assert.Contains("\"outcome\": \"ok\"", File.ReadAllText(finished[0]), "with how it ended");
        h.Dispose();
    }

    [Test]
    public static async Task WritesNeedTheirConfirmToken()
    {
        var (h, ui, _, _) = Make();
        await UseList(h);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "echo");
        var args = Json.Arr("saves", "clean", "Save 12");
        Assert.Equal("needs-confirm", Json.Code(await Ask(h, "run", new JsonObject { ["args"] = args.DeepClone() })), "no token");
        Assert.Equal("needs-confirm", Json.Code(await Ask(h, "run", new JsonObject { ["args"] = args.DeepClone(), ["token"] = "made-up" })), "a made-up token");
        Assert.Equal("not-a-write", Json.Code(await Ask(h, "confirm.request", new JsonObject { ["args"] = Json.Arr("crashes") })), "a check needs no confirm");
        var c = await Ask(h, "confirm.request", new JsonObject { ["args"] = args.DeepClone() });
        var token = c["data"]!["token"]!.GetValue<string>();
        Assert.True(c["data"]!["argv"]!.AsArray().Select(a => a!.GetValue<string>()).Contains("--workspace"), "the dialog sees the whole command line");
        Assert.Equal("needs-confirm", Json.Code(await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("saves", "clean", "Save 13"), ["token"] = token })), "token for another save");
        var c2 = await Ask(h, "confirm.request", new JsonObject { ["args"] = args.DeepClone() });
        var ok = await Ask(h, "run", new JsonObject { ["args"] = args.DeepClone(), ["token"] = c2["data"]!["token"]!.DeepClone() });
        Assert.True(Json.Ok(ok), "with its token it runs: " + Json.Text(ok));
        await ui.WaitFor("run.exit");
        Assert.Equal("needs-confirm", Json.Code(await Ask(h, "run", new JsonObject { ["args"] = args.DeepClone(), ["token"] = c2["data"]!["token"]!.DeepClone() })), "a token works once");
        h.Dispose();
    }

    [Test]
    public static async Task MoreTimeReachesTheProgram()
    {
        foreach (var patient in new[] { false, true })
        {
            var (h, ui, _, _) = Make();
            await UseList(h);
            Environment.SetEnvironmentVariable(Fake.ModeVar, "echo");
            await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("hccheck"), ["patient"] = patient });
            await ui.WaitFor("run.exit");
            var echo = JsonNode.Parse(ui.Events("run.output").First(e => e["data"]!["stream"]!.GetValue<string>() == "stdout")["data"]!["line"]!.GetValue<string>())!;
            Assert.Equal(patient ? "3600" : null, echo["env"]!["CONCORD_HC_WAIT_S"]?.GetValue<string>(), $"more time: {patient}");
            h.Dispose();
        }
    }

    [Test]
    public static async Task InternetAskNeedsTheUsersYes()
    {
        var (h, ui, _, _) = Make();
        await UseList(h);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "echo");
        var p = await Ask(h, "run.preview", new JsonObject { ["args"] = Json.Arr("updates", "plan") });
        Assert.False(p["data"]!["online"]!.GetValue<bool>(), "Ask me each time: offline unless the user said yes");
        p = await Ask(h, "run.preview", new JsonObject { ["args"] = Json.Arr("updates", "plan"), ["allowNexusOnce"] = true });
        Assert.True(p["data"]!["online"]!.GetValue<bool>(), "Allow this time");
        await Ask(h, "settings.set", new JsonObject { ["patch"] = new JsonObject { ["internet"] = "never" } });
        p = await Ask(h, "run.preview", new JsonObject { ["args"] = Json.Arr("updates", "plan"), ["allowNexusOnce"] = true });
        Assert.False(p["data"]!["online"]!.GetValue<bool>(), "Never wins over a page's yes");
        Assert.True(ui.Events("settings.changed").Count > 0, "settings.changed sent");
        var r = await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("crashes") });
        var exit = await ui.WaitFor("run.exit");
        var echo = JsonNode.Parse(ui.Events("run.output").First(e => e["data"]!["stream"]!.GetValue<string>() == "stdout")["data"]!["line"]!.GetValue<string>())!;
        Assert.Equal("1", echo["env"]!["CONCORD_OFFLINE"]!.GetValue<string>(), "the child got CONCORD_OFFLINE=1");
        Assert.True(echo["env"]!["HouseCarl__Mo2InstanceDir"]!.GetValue<string>().Length > 0, "and houseCARL's MO2 folder");
        Assert.True(Json.Ok(r) && exit != null, "ran");
        h.Dispose();
    }

    [Test]
    public static async Task QueueOneCheckAtATime()
    {
        var (h, ui, _, _) = Make(60);
        await UseList(h);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "cancel");
        var a = (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("hccheck"), ["track"] = true }))["data"]!["runId"]!.GetValue<string>();
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == a);
        var b = (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("records"), ["track"] = true }))["data"]!["runId"]!.GetValue<string>();
        await ui.WaitFor("run.waiting", e => e["data"]!["runId"]!.GetValue<string>() == b && e["data"]!["reason"]!.GetValue<string>() == "queued");
        Assert.False(ui.Events("run.started").Any(e => e["data"]!["runId"]!.GetValue<string>() == b), "the second waits");
        var stop = await Ask(h, "stop", new JsonObject { ["runId"] = a });
        Assert.Equal("gentle", stop["data"]!["result"]!.GetValue<string>(), "stop the first");
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == b);
        await Ask(h, "stop", new JsonObject { ["runId"] = b });
        var exitB = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == b);
        Assert.Equal("stopped", exitB["data"]!["outcome"]!.GetValue<string>(), "stopped by you");
        h.Dispose();
    }

    private static async Task<JsonNode> Track(BridgeHost h, params string[] args) =>
        (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr(args), ["track"] = true }))["data"]!;
    private static bool Is(JsonObject e, string id) => e["data"]!["runId"]!.GetValue<string>() == id;

    /// <summary>checkspeed_1223: a quick check runs beside the plugin check, a write waits for both and says for which; each
    /// running check has its own file, and Stop reaches each.</summary>
    [Test]
    public static async Task QuickChecksRunBesideThePluginCheck()
    {
        var (h, ui, _, _) = Make(60);
        h.SideBySide = true;
        var root = await UseList(h);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "cancel");
        var plugins = await Track(h, "hccheck");
        var a = plugins["runId"]!.GetValue<string>();
        Assert.False(plugins["queued"]!.GetValue<bool>(), "starts at once");
        await ui.WaitFor("run.started", e => Is(e, a));
        var quick = await Track(h, "dlls");
        var b = quick["runId"]!.GetValue<string>();
        Assert.False(quick["queued"]!.GetValue<bool>(), "does not wait for the plugin check");
        await ui.WaitFor("run.started", e => Is(e, b));
        for (var i = 0; i < 3000 && RunningFile.Of(root, b) == null; i++) await Task.Delay(20);
        Assert.True(File.Exists(RunningFile.PathFor(root, plugins: true)) && File.Exists(RunningFile.PathFor(root)), "a file each");
        Assert.Equal(b, RunningFile.Read(root)?.RunId, "the quick one in running.json");

        // a second quick check waits for the first, a check that reads the plugin check's answer for the plugin check
        var second = await Track(h, "deps");
        Assert.Equal("waiting for the SKSE plugin check to finish", second["waiting"]!.GetValue<string>(), "named");
        await Ask(h, "stop", new JsonObject { ["runId"] = second["runId"]!.GetValue<string>() });
        var c = (await Track(h, "records"))["runId"]!.GetValue<string>();
        await ui.WaitFor("run.waiting", e => Is(e, c));
        await Ask(h, "stop", new JsonObject { ["runId"] = b });
        await ui.WaitFor("run.waiting", e => Is(e, c) && e["data"]!["line"]!.GetValue<string>() == "waiting for the plugin check to finish");
        Assert.False(ui.Events("run.started").Any(e => Is(e, c)), "records does not run beside the plugin check");
        // while records waits, the list queue is its: a quick check asked for later comes after it
        await Ask(h, "stop", new JsonObject { ["runId"] = c });
        await ui.WaitFor("run.exit", e => Is(e, c));
        var d = await Track(h, "crashes");
        await ui.WaitFor("run.started", e => Is(e, d["runId"]!.GetValue<string>()));
        // Stop on a full check asks both at once: one cancel file, both end by themselves
        var stops = await Task.WhenAll(Ask(h, "stop", new JsonObject { ["runId"] = d["runId"]!.GetValue<string>() }), Ask(h, "stop", new JsonObject { ["runId"] = a }));
        foreach (var x in stops) Assert.Equal("gentle", x["data"]!["result"]!.GetValue<string>(), "not killed");
        await ui.WaitFor("run.exit", e => Is(e, a));
        for (var i = 0; i < 3000 && File.Exists(RunningFile.PathFor(root, plugins: true)); i++) await Task.Delay(20);
        Assert.False(File.Exists(RunningFile.PathFor(root, plugins: true)), "its file is gone after the end");
        h.Dispose();
    }

    [Test]
    public static async Task OnASmallPcAQuickCheckWaitsForThePluginCheck()
    {
        var (h, ui, _, _) = Make();
        h.SideBySide = false;
        await UseList(h);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "cancel");
        var a = (await Track(h, "hccheck"))["runId"]!.GetValue<string>();
        await ui.WaitFor("run.started", e => Is(e, a));
        var quick = await Track(h, "dlls");
        var b = quick["runId"]!.GetValue<string>();
        Assert.Equal("waiting for the plugin check to finish", quick["waiting"]!.GetValue<string>(), "says what it waits for");
        await Ask(h, "stop", new JsonObject { ["runId"] = a });
        await ui.WaitFor("run.started", e => Is(e, b));
        await Ask(h, "stop", new JsonObject { ["runId"] = b });
        await ui.WaitFor("run.exit", e => Is(e, b));
        h.Dispose();
    }

    [Test]
    public static void OnlyQuickReadsRunBesideThePluginCheck()
    {
        string[][] beside = [["crashes"], ["dlls"], ["saves"], ["deps"], ["loot"], ["lost"], ["which", "--conflicts"]];
        foreach (var r in beside) Assert.True(CommandPolicy.RunsBesidePluginCheck(r), string.Join(" ", r));
        string[][] after = [["extract"], ["records"], ["health"], ["fixit"], ["darkface"], ["sheet"], ["crashes", "verdict", "x"], ["saves", "clean", "Save 212"], ["saves", "--json", "clean", "Save 212"], ["hotkeys"], ["hccheck"]];
        foreach (var r in after) Assert.False(CommandPolicy.RunsBesidePluginCheck(r), string.Join(" ", r));
        Assert.Equal(RunQueue.Plugins, CommandPolicy.QueueOf(["hccheck"]), "its own queue");
    }

    /// <summary>Grok p327 note 1: Stop on a run still waiting in the queue takes it out; it never starts.</summary>
    [Test]
    public static async Task StopTakesAQueuedRunOut()
    {
        var (h, ui, _, _) = Make();
        await UseList(h);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "cancel");
        var a = (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("hccheck"), ["track"] = true }))["data"]!["runId"]!.GetValue<string>();
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == a);
        var b = (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("records"), ["track"] = true }))["data"]!["runId"]!.GetValue<string>();
        await ui.WaitFor("run.waiting", e => e["data"]!["runId"]!.GetValue<string>() == b);
        Assert.Equal("dequeued", (await Ask(h, "stop", new JsonObject { ["runId"] = b }))["data"]!["result"]!.GetValue<string>(), "taken out of the queue");
        var exitB = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == b);
        Assert.Equal("stopped", exitB["data"]!["outcome"]!.GetValue<string>(), "ends as stopped");
        await Ask(h, "stop", new JsonObject { ["runId"] = a });
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == a);
        await Task.Delay(300);
        Assert.False(ui.Events("run.started").Any(e => e["data"]!["runId"]!.GetValue<string>() == b), "the queued run never started");
        h.Dispose();
    }

    /// <summary>Grok p338 note 1: a Stop that comes after a queued run got its turn but before it started (the old gap
    /// between _waiting and _runs) still keeps it from starting; a Stop on a started run reaches the process.</summary>
    [Test]
    public static async Task StopRightAfterTheQueueTurn()
    {
        var (h, ui, _, _) = Make();
        await UseList(h);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "cancel");
        string? stopAnswer = null;
        var target = "";
        h.AfterQueueTurn = async id =>
        {
            if (id != target) return;
            stopAnswer = (await Ask(h, "stop", new JsonObject { ["runId"] = id }))["data"]!["result"]!.GetValue<string>();
        };
        // the run is put in the queue before DriveAsync starts, so its id is known before the hook can see it
        var a = (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("hccheck"), ["track"] = true }))["data"]!["runId"]!.GetValue<string>();
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == a);
        var b = (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("records"), ["track"] = true }))["data"]!["runId"]!.GetValue<string>();
        target = b;
        await ui.WaitFor("run.waiting", e => e["data"]!["runId"]!.GetValue<string>() == b);
        await Ask(h, "stop", new JsonObject { ["runId"] = a });
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == a);
        var exitB = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == b);
        Assert.Equal("dequeued", stopAnswer, "the Stop after the turn finds the run");
        Assert.Equal("stopped", exitB["data"]!["outcome"]!.GetValue<string>(), "ends as stopped");
        Assert.False(ui.Events("run.started").Any(e => e["data"]!["runId"]!.GetValue<string>() == b), "it never started");
        // the queue was given back: the next run starts
        h.AfterQueueTurn = null;
        var c = (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("records"), ["track"] = true }))["data"]!["runId"]!.GetValue<string>();
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == c);
        var stopC = (await Ask(h, "stop", new JsonObject { ["runId"] = c }))["data"]!["result"]!.GetValue<string>();
        Assert.True(stopC is "gentle" or "killed", "a started run is stopped, not 'ended': " + stopC);
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == c);
        h.Dispose();
    }

    /// <summary>Grok p327 note 2 + web A's H1/H2/H3 + web B's B1: a refused command line keeps the token; setup --apps-only
    /// runs before any list; the tools folder opens; aiApps is kept; run.exit carries the tail.</summary>
    [Test]
    public static async Task IntegrationAdditions()
    {
        var (h, ui, _, settings) = Make();
        Environment.SetEnvironmentVariable(Fake.ModeVar, "echo");
        // no list yet: setup --apps-only runs without --workspace; a plain setup is refused
        var apps = await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("setup", "--apps-only", "--json") });
        Assert.True(Json.Ok(apps), "setup --apps-only before a list: " + Json.Text(apps));
        Assert.False(apps["data"]!["argv"]!.AsArray().Any(a => a!.GetValue<string>() == "--workspace"), "no --workspace");
        Assert.Equal("no-workspace", Json.Code(await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("setup", "--json") })), "setup needs the list");
        await UseList(h);
        // a write whose command line is refused keeps its token for the next try
        var args = Json.Arr("saves", "clean", "Save 12", "--profile", "X");
        var c = await Ask(h, "confirm.request", new JsonObject { ["args"] = Json.Arr("saves", "clean", "Save 12") });
        var token = c["data"]!["token"]!.GetValue<string>();
        Assert.Equal("refused", Json.Code(await Ask(h, "run", new JsonObject { ["args"] = args, ["token"] = token })), "host option refused");
        var ok = await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("saves", "clean", "Save 12"), ["token"] = token });
        Assert.True(Json.Ok(ok), "the same token still works: " + Json.Text(ok));
        var exit = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == ok["data"]!["runId"]!.GetValue<string>());
        Assert.True(exit["data"]!["tail"] is JsonArray, "run.exit has the tail");
        // the tools folder beside concord.exe
        var t = await Ask(h, "tools.open", new JsonObject { ["tool"] = "housecarl" });
        Assert.True(Json.Ok(t), "tools.open: " + Json.Text(t));
        Assert.True(ui.Opened.Last().StartsWith("folder:") && ui.Opened.Last().EndsWith(Path.DirectorySeparatorChar + "tools"), "Concord's tools folder (no houseCARL folder yet)");
        Assert.Equal("bad-field", Json.Code(await Ask(h, "tools.open", new JsonObject { ["tool"] = @"..\..\Windows" })), "only a known tool");
        // the AI apps ticked on the mode step
        Assert.True(Json.Ok(await Ask(h, "settings.set", new JsonObject { ["patch"] = new JsonObject { ["aiApps"] = Json.Arr("claude-code", "codex") } })), "aiApps set");
        Assert.Equal(2, WindowSettings.Load(settings).AiApps.Count, "kept in the settings file");
        Assert.Equal("bad-field", Json.Code(await Ask(h, "settings.set", new JsonObject { ["patch"] = new JsonObject { ["aiApps"] = Json.Arr(@"C:\x") } })), "ids only");
        h.Dispose();
    }

    /// <summary>The window writes down what it starts before Concord can say that a value is a password.</summary>
    [Test]
    public static void TheWindowsOwnFilesKeepNoTypedValue()
    {
        var root = Temp.Dir("typed");
        string[] argv = ["settings", "change", "config:a.ini#Main.sNote", "--value", "hunter-typed", "--apply", "--json"];
        var info = new RunningInfo { RunId = "r1", Pid = 999_999, StartTicks = 1, Argv = [.. argv], Started = "2026-12-20T10:00:00" };
        RunningFile.Write(root, info);
        var running = File.ReadAllText(RunningFile.PathFor(root));
        Assert.True(running.Contains("Main.sNote") && running.Contains("--apply") && !running.Contains("hunter-typed"), running);
        Assert.Equal("hunter-typed", info.Argv[4], "the process gets the real one");
        RunningFile.Finish(root, info, null, 0);
        Assert.False(File.ReadAllText(Directory.GetFiles(RunningFile.FinishedDir(root)).Single()).Contains("hunter-typed"), "nor the file of what ended");
        var job = new JsonObject { ["id"] = "j1", ["state"] = "done", ["started"] = "2026-12-20T10:00:00", ["steps"] = new JsonArray(new JsonObject { ["id"] = "settings-page", ["args"] = Json.Arr(argv) }) };
        Assert.True(RunHistory.Remember(root, job), "remembered");
        var history = File.ReadAllText(RunHistory.PathFor(root));
        Assert.True(history.Contains("settings-page") && !history.Contains("hunter-typed"), history);
        Assert.Contains("hunter-typed", job.ToJsonString(), "the page's own copy stays as it was");
        // the History page's "Write down a hand edit": the name stays, its value does not
        string[] edit = ["redo", "add", "--mod", "Some Mod", "--file", "a.ini", "--change", "set it", "--set", "Main.sNote=hunter-typed=2", "--why", "mine"];
        info = new RunningInfo { RunId = "r2", Pid = 999_999, StartTicks = 1, Argv = [.. edit], Started = "2026-12-20T10:00:00" };
        RunningFile.Write(root, info);
        running = File.ReadAllText(RunningFile.PathFor(root));
        Assert.True(running.Contains("Main.sNote=") && running.Contains("mine") && !running.Contains("hunter-typed"), running);
        RunningFile.Finish(root, info, null, 0);
        Assert.False(Directory.GetFiles(RunningFile.FinishedDir(root)).Any(f => File.ReadAllText(f).Contains("hunter-typed")), "nor the file of what ended");
        // what the write printed holds both values, and so does taking it back
        foreach (var (id, command) in new (string, string[])[] { ("j2", argv), ("j3", ["settings", "undo", "s1", "--apply"]), ("j5", edit) })
        {
            var said = Json.Arr("{\"applied\": true, \"change\": {\"from\": \"hunter-old\", \"new_value\": \"hunter-typed\"}}", "  read back: hunter-typed");
            job = new JsonObject { ["id"] = id, ["state"] = "failed", ["title"] = "Change Note", ["started"] = "2026-12-20T10:00:00", ["stdout"] = said, ["log"] = said.DeepClone(),
                ["error"] = new JsonObject { ["exit_code"] = 1, ["first_line"] = id != "j3" ? "'hunter-typed=2' or 'hunter-typed' does not fit" : "nothing undone: close MO2 first", ["tail"] = said.DeepClone() },
                ["steps"] = new JsonArray(new JsonObject { ["id"] = "settings-page", ["args"] = Json.Arr(command), ["last"] = "read back: hunter-typed" }) };
            Assert.True(RunHistory.Remember(root, job), "remembered: " + id);
        }
        // a check beside it keeps its lines
        Assert.True(RunHistory.Remember(root, new JsonObject { ["id"] = "j4", ["state"] = "done", ["started"] = "2026-12-20T10:00:00", ["stdout"] = Json.Arr("1,240 mods read"), ["log"] = Json.Arr("all is well"),
            ["steps"] = new JsonArray(new JsonObject { ["id"] = "extract", ["args"] = Json.Arr("extract"), ["last"] = "1,240 mods read" }) }), "a check");
        history = File.ReadAllText(RunHistory.PathFor(root));
        Assert.True(!history.Contains("hunter") && history.Contains("Main.sNote="), history);
        Assert.True(history.Contains("it repeats the value") && history.Contains("close MO2 first"), "why it did not work: " + history);
        Assert.True(history.Contains("Change Note") && history.Contains("1,240 mods read") && history.Contains("all is well"), "the title, and the lines of the check: " + history);
    }

    [Test]
    public static async Task RunningFileFromAnEarlierWindow()
    {
        var root = Temp.Dir("ws");
        // a dead pid: moved to finished\
        RunningFile.Write(root, new RunningInfo { RunId = "rdead", Pid = 999_999, StartTicks = 1, Argv = ["extract"], Started = "2026-12-20T10:00:00" });
        Assert.Equal(null, RunningFile.Adopt(root), "dead pid");
        Assert.False(File.Exists(RunningFile.PathFor(root)), "moved away");
        Assert.Contains("ended-unwatched", File.ReadAllText(Directory.GetFiles(RunningFile.FinishedDir(root)).Single()), "outcome unknown");
        // a live pid with another start time: a reused pid, not ours
        using var other = Process.GetCurrentProcess();
        RunningFile.Write(root, new RunningInfo { RunId = "rreuse", Pid = other.Id, StartTicks = 42, Argv = ["extract"], Started = "x" });
        Assert.Equal(null, RunningFile.Adopt(root), "reused pid");
        // a live check of an earlier window: found, and Stop reaches it
        var psi = new ProcessStartInfo(Fake.Exe) { UseShellExecute = false, CreateNoWindow = true };
        psi.Environment[Fake.ModeVar] = "sleep";
        using var p = Process.Start(psi)!;
        RunningFile.Write(root, new RunningInfo { RunId = "rlive", Pid = p.Id, StartTicks = p.StartTime.ToUniversalTime().Ticks, Argv = ["extract"], Started = "x" });
        var info = RunningFile.Adopt(root);
        Assert.Equal("rlive", info?.RunId, "adopted");
        Assert.Equal("killed", await RunningFile.StopAdoptedAsync(root, info!, TimeSpan.FromSeconds(1)), "stopped (it ignores the cancel file)");
        Assert.True(p.WaitForExit(5000), "ended");
        Assert.False(File.Exists(CancelFile.PathFor(root)), "cancel file removed");
        Assert.Equal(3, Directory.GetFiles(RunningFile.FinishedDir(root)).Length, "each in finished\\");
    }

    [Test]
    public static async Task AdoptedCheckThatEndsIsNoLongerRunning()
    {
        // review C12: a check adopted from an earlier window ended with nobody watching; runs.current stops naming it
        var (h, _, _, _) = Make();
        var root = await UseList(h);
        var inst = h.Settings.Workspace!.Instance;
        var psi = new ProcessStartInfo(Fake.Exe) { UseShellExecute = false, CreateNoWindow = true };
        psi.Environment[Fake.ModeVar] = "sleep";
        using var p = Process.Start(psi)!;
        try
        {
            RunningFile.Write(root, new RunningInfo { RunId = "rgone", Pid = p.Id, StartTicks = p.StartTime.ToUniversalTime().Ticks, Argv = ["extract"], Started = "x" });
            Assert.True(Json.Ok(await Ask(h, "workspace.use", new JsonObject { ["instance"] = inst, ["profile"] = "Main" })), "the same list again");
            Assert.Equal("rgone", (await Ask(h, "runs.current"))["data"]!["adopted"]?["runId"]?.GetValue<string>(), "adopted while it runs");
            Assert.Equal("rgone", (await Ask(h, "runs.current"))["data"]!["adopted"]?["runId"]?.GetValue<string>(), "still, on the next poll");
        }
        finally { p.Kill(); p.WaitForExit(5000); }
        Assert.True((await Ask(h, "runs.current"))["data"]!["adopted"] == null, "gone once its process ended");
        Assert.False(File.Exists(RunningFile.PathFor(root)), "running.json moved away");
        Assert.Contains("ended-unwatched", File.ReadAllText(Directory.GetFiles(RunningFile.FinishedDir(root)).Single()), "to finished, outcome unknown");
        Assert.True((await Ask(h, "runs.current"))["data"]!["adopted"] == null, "and stays gone");
    }

    [Test]
    public static async Task ReadAndOpenThroughTheHost()
    {
        var (h, ui, _, _) = Make();
        var root = await UseList(h);
        File.WriteAllText(Path.Combine(root, "state", "dlls.json"), """{"dlls":[]}""");
        File.WriteAllText(Path.Combine(root, "state", "evil.cmd"), "echo");
        var r = await Ask(h, "read", new JsonObject { ["path"] = @"state\dlls.json" });
        Assert.Equal("json", r["data"]!["kind"]!.GetValue<string>(), "read");
        Assert.Equal("outside-workspace", Json.Code(await Ask(h, "read", new JsonObject { ["path"] = @"..\..\ModOrganizer.ini" })), "outside");
        Assert.True(Json.Ok(await Ask(h, "openPath", new JsonObject { ["path"] = "state" })), "a folder opens");
        Assert.Equal("refused", Json.Code(await Ask(h, "openPath", new JsonObject { ["path"] = @"state\evil.cmd" })), "a program never opens");
        Assert.Equal("link-refused", Json.Code(await Ask(h, "openExternal", new JsonObject { ["url"] = "https://example.com" })), "link outside the list");
        Assert.True(Json.Ok(await Ask(h, "openExternal", new JsonObject { ["url"] = "https://github.com/Dopem00" })), "allowed link");
        Assert.Equal(2, ui.Opened.Count, "opened: the folder and the link");
        h.Dispose();
    }

    [Test]
    public static async Task FolderCheckOnPickAndDrop()
    {
        var (h, ui, cli, settings) = Make(Capability.InstancesCheck);
        var good = Fake.Instance("Main");
        ui.FolderAnswer = null;
        Assert.True((await Ask(h, "pickFolder", new JsonObject { ["target"] = "setup" }))["data"]!["cancelled"]!.GetValue<bool>(), "picker cancelled");
        ui.FolderAnswer = good;
        var r = await Ask(h, "pickFolder", new JsonObject { ["target"] = "setup" });
        Assert.Equal("ok", r["data"]!["verdict"]!["verdict"]!.GetValue<string>(), "ok");
        Assert.Equal(good, r["data"]!["remembered"]!.GetValue<string>(), "remembered");
        // a drop of MO2's mods folder: inside-mo2, its MO2 folder checked again and that answer counts (Grok r3)
        h.Drop([Path.Combine(good, "mods"), @"C:\second"], 10, 20);
        var drop = await ui.WaitFor("drop");
        Assert.Equal(1, drop["data"]!["more"]!.GetValue<int>(), "one more item than used");
        Assert.False(drop.ToJsonString().Contains("mods"), "the page gets no path before the check");
        r = await Ask(h, "drop.route", new JsonObject { ["dropId"] = drop["data"]!["dropId"]!.DeepClone(), ["target"] = "settings" });
        Assert.Equal("inside-mo2", r["data"]!["verdict"]!["verdict"]!.GetValue<string>(), "first answer");
        Assert.Equal("ok", r["data"]!["final"]!["verdict"]!.GetValue<string>(), "checked again on its MO2 folder");
        Assert.Equal(good, cli.Checked.Last(), "the re-check ran on the MO2 folder");
        // inside an MO2 without profiles: not remembered
        var empty = Fake.Instance("Main", withProfiles: false);
        h.Drop([Path.Combine(empty, "mods")], 0, 0);
        drop = (await ui.WaitFor("drop", e => ui.Events("drop").Count == 2 && e == ui.Events("drop")[1]));
        r = await Ask(h, "drop.route", new JsonObject { ["dropId"] = drop["data"]!["dropId"]!.DeepClone(), ["target"] = "setup" });
        Assert.Equal("no-profiles", r["data"]!["final"]!["verdict"]!.GetValue<string>(), "the MO2 folder's own answer");
        Assert.True(r["data"]!["remembered"] == null, "not remembered");
        Assert.Equal(1, WindowSettings.Load(settings).PickedFolders.Count, "only the good one in the settings");
        Assert.Equal("drop-gone", Json.Code(await Ask(h, "drop.route", new JsonObject { ["dropId"] = drop["data"]!["dropId"]!.DeepClone(), ["target"] = "setup" })), "a drop routes once");
        Assert.True(ui.Events("drag.leave").Count >= 2, "the veil is told to go");
        h.Dispose();
    }

    [Test]
    public static async Task RealCliContractWithTheFake()
    {
        // ConcordCli against the fake concord.exe: version, capabilities (and none when the command is unknown), the folder check
        var cli = new ConcordCli(new ConcordRunner(Fake.Exe));
        Environment.SetEnvironmentVariable(Fake.ModeVar, "echo");
        Assert.Equal("9.9.9", await cli.VersionAsync(), "version");
        Assert.Equal(0, (await cli.CapabilitiesAsync()).Count, "an older concord.exe: no capabilities");
        Assert.Equal("cli-too-old", (await ThrowsAsync(() => cli.CheckFolderAsync(@"C:\x"))).Code, "no folder check without M21");
        Environment.SetEnvironmentVariable(Fake.CapsVar, "instances-check,init-no-default");
        try
        {
            var cli2 = new ConcordCli(new ConcordRunner(Fake.Exe));
            Assert.True((await cli2.CapabilitiesAsync()).Contains(Capability.InitNoDefault), "capabilities read");
            var v = await cli2.CheckFolderAsync(Fake.Instance());
            Assert.Equal("ok", v.Verdict, "folder check through the CLI");
        }
        finally { Environment.SetEnvironmentVariable(Fake.CapsVar, null); }
        Assert.Equal("cli-bad-answer", Assert.Throws<BridgeError>(() => FolderVerdict.Parse("""{"verdict":"maybe"}"""), "unknown verdict").Code, "unknown verdict refused");
    }

    private static async Task<BridgeError> ThrowsAsync(Func<Task> f)
    {
        try { await f(); }
        catch (BridgeError e) { return e; }
        throw new AssertException("expected a BridgeError");
    }
}
