using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane guiperf1221: the host's part of the lead's in-game check of the 0.2.0 window (21 Dec 2026).</summary>
public static class GuiPerfHostTests
{
    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    /// <summary>Finding 1: "Turn on" pressed while the first check ran waited behind it with no sign. perf takes no list
    /// lock (no workspace), so it starts at once beside a running check; a second check still waits in the queue.</summary>
    [Test]
    public static async Task Perf_on_runs_beside_a_running_check()
    {
        Assert.True(CommandPolicy.RunsBesideChecks(["perf", "on"]) && CommandPolicy.RunsBesideChecks(["perf", "off"]), "perf on / off take no list lock");
        Assert.False(CommandPolicy.RunsBesideChecks(["records"]) || CommandPolicy.RunsBesideChecks(["devbench", "run", "x"]), "list commands still queue");
        var ui = new FakeUi();
        var h = new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = Path.Combine(Temp.Dir("gui"), "settings.json"), StopGrace = TimeSpan.FromSeconds(1) }, ui, new FakeCli([]));
        var r = await Ask(h, "workspace.use", new JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" });
        Directory.CreateDirectory(Path.Combine(r["data"]!["workspace"]!["root"]!.GetValue<string>(), "state"));
        Environment.SetEnvironmentVariable(Fake.ModeVar, "cancel");
        var a = (await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("hccheck"), ["track"] = true }))["data"]!["runId"]!.GetValue<string>();
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == a);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "echo");
        var token = (await Ask(h, "confirm.request", new JsonObject { ["args"] = Json.Arr("perf", "on") }))["data"]!["token"]!.DeepClone();
        var p = await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("perf", "on"), ["token"] = token });
        Assert.True(Json.Ok(p), "perf on runs with its token: " + Json.Text(p));
        Assert.False(p["data"]!["queued"]!.GetValue<bool>(), "not queued behind the check");
        var pid = p["data"]!["runId"]!.GetValue<string>();
        var exit = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == pid, 30);
        Assert.Equal(Outcome.Ok, exit["data"]!["outcome"]!.GetValue<string>(), "perf on ended while the check still runs");
        Assert.False(ui.Events("run.waiting").Any(e => e["data"]!["runId"]!.GetValue<string>() == pid), "it never waited");
        Assert.False(ui.Events("run.exit").Any(e => e["data"]!["runId"]!.GetValue<string>() == a), "the check is still running");
        // a second list check still waits for the first
        var b = await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("records"), ["track"] = true });
        Assert.True(b["data"]!["queued"]!.GetValue<bool>(), "a list check behind a list check is queued");
        await Ask(h, "stop", new JsonObject { ["runId"] = a });
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == a);
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == b["data"]!["runId"]!.GetValue<string>());
        h.Dispose();
    }

    /// <summary>Grok p370 should-fix: perf on / off left the list queue and were not kept apart from each other, so an off
    /// arriving while an on started its watcher could leave the mode on. They now wait in a queue of their own: a second perf
    /// command waits for the first (both orders), while a list check still starts beside them.</summary>
    [Test]
    public static async Task Perf_commands_wait_for_each_other_not_for_checks()
    {
        Assert.Equal(RunQueue.Perf, CommandPolicy.QueueOf(["perf", "on"]), "perf on: the perf queue");
        Assert.Equal(RunQueue.Perf, CommandPolicy.QueueOf(["perf", "off"]), "perf off: the perf queue");
        Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(["records"]), "records: the list queue");
        Assert.Equal(RunQueue.None, CommandPolicy.QueueOf(["setup", "--apps-only"]), "setup --apps-only: no queue");
        foreach (var (first, second) in new[] { ("on", "off"), ("off", "on") })
        {
            var ui = new FakeUi();
            var h = new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = Path.Combine(Temp.Dir("gui"), "settings.json"), StopGrace = TimeSpan.FromSeconds(1) }, ui, new FakeCli([]));
            var r = await Ask(h, "workspace.use", new JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" });
            Directory.CreateDirectory(Path.Combine(r["data"]!["workspace"]!["root"]!.GetValue<string>(), "state"));
            async Task<JsonObject> Perf(string what) =>
                await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("perf", what), ["token"] = (await Ask(h, "confirm.request", new JsonObject { ["args"] = Json.Arr("perf", what) }))["data"]!["token"]!.DeepClone() });
            string Id(JsonObject x) => x["data"]!["runId"]!.GetValue<string>();
            Environment.SetEnvironmentVariable(Fake.ModeVar, "sleep");
            var a = await Perf(first);
            Assert.False(a["data"]!["queued"]!.GetValue<bool>(), $"perf {first} first: not queued");
            await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == Id(a));
            Environment.SetEnvironmentVariable(Fake.ModeVar, "echo");
            var b = await Perf(second);
            Assert.True(Json.Ok(b) && b["data"]!["queued"]!.GetValue<bool>(), $"perf {second} behind perf {first}: queued " + Json.Text(b));
            var w = await ui.WaitFor("run.waiting", e => e["data"]!["runId"]!.GetValue<string>() == Id(b));
            Assert.True(w["data"]!["line"]!.GetValue<string>().Contains("Performance mode"), "the waiting line names the Performance mode change");
            // a list check is not held up by the perf queue
            var c = await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("records"), ["track"] = true });
            Assert.False(c["data"]!["queued"]!.GetValue<bool>(), "a list check starts beside a perf command");
            var ce = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == Id(c), 30);
            Assert.Equal(Outcome.Ok, ce["data"]!["outcome"]!.GetValue<string>(), "the check ended while perf still ran");
            Assert.False(ui.Events("run.started").Any(e => e["data"]!["runId"]!.GetValue<string>() == Id(b)), $"perf {second} has not started while perf {first} runs");
            await Ask(h, "stop", new JsonObject { ["runId"] = Id(a) });
            await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == Id(a), 30);
            var be = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == Id(b), 30);
            Assert.Equal(Outcome.Ok, be["data"]!["outcome"]!.GetValue<string>(), $"perf {second} ran after perf {first} ended");
            h.Dispose();
        }
    }

    /// <summary>Finding 4: "Make test plans" on Run a test runs `test export` (and `test plan`) as checks: they write only
    /// state\tests. `test record` (the user's verdict) stays a write.</summary>
    [Test]
    public static void Test_export_is_a_check_and_record_a_write()
    {
        Assert.False(CommandPolicy.NeedsToken(["test", "export"]), "test export is a check");
        Assert.False(CommandPolicy.NeedsToken(["test", "plan"]), "test plan is a check");
        Assert.True(CommandPolicy.NeedsToken(["test", "record", "x", "passed"]), "test record needs the dialog's token");
        Assert.True(CommandPolicy.NeedsToken(["test"]), "test without a subcommand is not a known check");
        var ctx = new RunContext { Workspace = WorkspaceChoice.For(@"C:\MO2", "Main") };
        Assert.True(CommandPolicy.Build(["test", "export"], ctx).Argv.Contains("--workspace"), "test export runs on the list's workspace");
    }
}
