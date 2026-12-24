using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Settings > Start fresh and Remove Concord's data in the host (own.show / own.do / own.close), and the one question at
/// the first start with an old list. A Nexus user, 24 Dec: Concord came back with everything it knew after a reinstall.</summary>
public static class StartFreshHostTests
{
    private static (BridgeHost Host, FakeUi Ui, FakeCli Cli, string Settings) Make(string? settings = null)
    {
        settings ??= Path.Combine(Temp.Dir("gui"), "settings.json");
        var (ui, cli) = (new FakeUi(), new FakeCli());
        return (new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(1) }, ui, cli), ui, cli, settings);
    }

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    /// <summary>A made-up MO2 with a list Concord has looked at (or only set up).</summary>
    private static (string Instance, string Root) OldList(bool looked = true)
    {
        var instance = Fake.Instance("Main");
        var root = Path.Combine(instance, "Concord", "Main");
        Directory.CreateDirectory(Path.Combine(root, "state"));
        File.WriteAllText(Path.Combine(root, "workspace.json"), "{}");
        if (looked)
        {
            File.WriteAllText(Path.Combine(root, "state", "inventory.json"), "{}");
            File.SetLastWriteTime(Path.Combine(root, "state", "inventory.json"), new DateTime(2026, 12, 20, 9, 30, 0));
        }
        return (instance, root);
    }

    private static JsonObject List(string instance) => new() { ["instance"] = instance, ["profile"] = "Main" };
    private static JsonObject Larger() => new() { ["patch"] = new JsonObject { ["largerText"] = true } };

    [Test]
    public static async Task Show_and_do_pass_on_what_was_ticked()
    {
        var (instance, root) = OldList();
        var (h, _, cli, _) = Make();
        await Ask(h, "workspace.use", List(instance));
        var plan = await Ask(h, "own.show", new JsonObject { ["scope"] = "fresh", ["keepUndo"] = true });
        Assert.Equal("fresh", plan["data"]?["scope"]?.GetValue<string>(), "the plan: " + Json.Text(plan));
        Assert.Equal($"show fresh {root} undo=True decisions=False", cli.Own.Last(), "fresh is about the window's list");
        await Ask(h, "own.show", new JsonObject { ["scope"] = "remove", ["keepUndo"] = false });
        Assert.Equal($"show remove {root} undo=False decisions=False", cli.Own.Last(), "remove");
        Assert.Equal("bad-field", Json.Code(await Ask(h, "own.show", new JsonObject { ["scope"] = "all" })), "no other scope");
        Assert.Equal("bad-field", Json.Code(await Ask(h, "own.do", new JsonObject { ["scope"] = "fresh", ["keepUndo"] = true })), "never without the token of what was shown");
        var done = await Ask(h, "own.do", new JsonObject { ["scope"] = "fresh", ["keepUndo"] = true, ["decisions"] = true, ["token"] = "T1" });
        Assert.Equal("done", done["data"]?["state"]?.GetValue<string>(), Json.Text(done));
        Assert.Equal($"do fresh {root} undo=True decisions=True T1", cli.Own.Last(), "the token goes along");
        Assert.True(Json.Ok(await Ask(h, "settings.set", Larger())), "after Start fresh the window works on");
        h.Dispose();
        Assert.Equal(0, cli.WindowFiles, "Start fresh leaves the window's own files");
    }

    [Test]
    public static async Task Fresh_needs_a_list()
    {
        var (h, _, cli, _) = Make();
        Assert.Equal("no-workspace", Json.Code(await Ask(h, "own.show", new JsonObject { ["scope"] = "fresh" })), "no list yet");
        Assert.True(Json.Ok(await Ask(h, "own.show", new JsonObject { ["scope"] = "remove" })), "remove works without one");
        Assert.Equal("show remove - undo=True decisions=False", cli.Own.Last(), "the undo list is kept when nothing is said");
        h.Dispose();
    }

    /// <summary>After Remove nothing may come back: no settings file, no history, no running.json, whatever the page asks.</summary>
    [Test]
    public static async Task After_remove_the_window_writes_nothing_back()
    {
        var (instance, _) = OldList();
        var (h, ui, cli, settings) = Make();
        await Ask(h, "workspace.use", List(instance));
        cli.OnDo = () => { File.Delete(settings); Directory.Delete(Path.Combine(instance, "Concord"), true); };
        var done = await Ask(h, "own.do", new JsonObject { ["scope"] = "remove", ["keepUndo"] = false, ["token"] = "T1" });
        Assert.Equal("done", done["data"]?["state"]?.GetValue<string>(), Json.Text(done));
        Assert.True(h.Removed, "the window knows it");
        foreach (var (type, f) in new (string, JsonObject?)[]
        {
            ("settings.set", Larger()), ("workspace.use", List(instance)), ("settings.clearTool", new() { ["tool"] = "resaver" }),
            ("runs.remember", new() { ["job"] = new JsonObject { ["id"] = "j1", ["state"] = "done", ["started"] = "2026-12-24T10:00:00" } }),
            ("run", new() { ["args"] = Json.Arr("status", "--json") }), ("logs.reset", null), ("own.show", new() { ["scope"] = "remove" }),
        })
            Assert.Equal("removed", Json.Code(await Ask(h, type, f)), type);
        Assert.Equal(0, ui.Closed, "still open: the page says what happened first");
        Assert.True(Json.Ok(await Ask(h, "own.close")), "own.close");
        Assert.Equal(1, ui.Closed, "the window closes itself");
        h.Dispose();
        Assert.Equal(1, cli.WindowFiles, "the window's own files go once it is closed");
        Assert.False(File.Exists(settings), "no settings file came back");
        Assert.False(Directory.Exists(Path.Combine(instance, "Concord")), "no notes came back");
    }

    [Test]
    public static async Task A_refusal_changes_nothing_and_the_window_goes_on()
    {
        var (instance, _) = OldList();
        var (h, _, cli, _) = Make();
        await Ask(h, "workspace.use", List(instance));
        cli.State = "refused";
        Assert.Equal("refused", (await Ask(h, "own.do", new JsonObject { ["scope"] = "remove", ["token"] = "T1" }))["data"]?["state"]?.GetValue<string>(), "said");
        Assert.False(h.Removed, "not removed");
        Assert.Equal("refused", Json.Code(await Ask(h, "own.close")), "only a removal closes the window");
        Assert.True(Json.Ok(await Ask(h, "settings.set", Larger())), "the window works on");
        h.Dispose();
        Assert.Equal(0, cli.WindowFiles, "its files stay");
    }

    /// <summary>A check of this window still runs: nothing goes under it; and while the data goes, nothing starts.</summary>
    [Test]
    public static async Task Never_beside_a_check()
    {
        var (instance, _) = OldList();
        var (h, ui, cli, _) = Make();
        await Ask(h, "workspace.use", List(instance));
        var before = Environment.GetEnvironmentVariable("CONCORD_FAKE");
        Environment.SetEnvironmentVariable("CONCORD_FAKE", "cancel");
        try
        {
            var run = await Ask(h, "run", new JsonObject { ["args"] = Json.Arr("inventory"), ["track"] = true });
            var id = run["data"]!["runId"]!.GetValue<string>();
            await ui.WaitFor("run.started");
            Assert.Equal("busy", Json.Code(await Ask(h, "own.do", new JsonObject { ["scope"] = "fresh", ["token"] = "T1" })), "a check runs");
            Assert.False(cli.Own.Any(x => x.StartsWith("do ")), "concord was not asked");
            await Ask(h, "stop", new JsonObject { ["runId"] = id });
            await ui.WaitFor("run.exit");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_FAKE", before); }
        string? during = null;
        cli.OnDo = () => during = Json.Code(Ask(h, "run", new JsonObject { ["args"] = Json.Arr("status", "--json") }).GetAwaiter().GetResult());
        var now = await Ask(h, "own.do", new JsonObject { ["scope"] = "fresh", ["token"] = "T1" });
        Assert.True(Json.Ok(now), "now it goes: " + Json.Text(now));
        Assert.Equal("busy", during, "nothing starts meanwhile");
        h.Dispose();
    }

    /// <summary>"Concord already knows this list": once, at the first list of a window that never had one.</summary>
    [Test]
    public static async Task The_old_list_is_named_once()
    {
        var (instance, _) = OldList();
        var (h, _, _, settings) = Make();
        var use = await Ask(h, "workspace.use", List(instance));
        Assert.Equal("2026-12-20T09:30:00", use["data"]?["known"]?["at"]?.GetValue<string>(), "when it was last looked at: " + Json.Text(use));
        Assert.True((await Ask(h, "workspace.use", List(instance)))["data"]!["known"] == null, "once");
        h.Dispose();
        (h, _, _, _) = Make(settings);
        Assert.True((await Ask(h, "hello"))["data"]!["known"] == null, "not at the next start");
        Assert.True((await Ask(h, "workspace.use", List(OldList().Instance)))["data"]!["known"] == null, "nor for another list later");
        h.Dispose();
        (h, _, _, _) = Make();
        Assert.True((await Ask(h, "workspace.use", List(OldList(looked: false).Instance)))["data"]!["known"] == null, "a list that was never looked at");
        h.Dispose();
    }

    [Test]
    public static void The_command_lines()
    {
        Assert.Equal(@"workspace fresh --json --workspace C:\w", string.Join(" ", ConcordCli.OwnArgv("fresh", @"C:\w", true, false, null)), "fresh, look");
        Assert.Equal(@"workspace fresh --json --workspace C:\w --decisions --drop-undo --yes --expect AB", string.Join(" ", ConcordCli.OwnArgv("fresh", @"C:\w", false, true, "AB")), "fresh, do");
        Assert.Equal("workspace remove-data --json --from-window --drop-undo", string.Join(" ", ConcordCli.OwnArgv("remove", null, false, true, null)), "remove");
    }
}
