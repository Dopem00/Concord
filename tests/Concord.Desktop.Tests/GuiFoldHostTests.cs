using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane guifold1221 (21 Dec 2026): Grok p357's note on the kept checks, and the game logs folder in the host
/// (Settings > Game logs folder: logs.where / logs.pick / logs.reset and the logs drop zone).</summary>
public static class GuiFoldHostTests
{
    private static (BridgeHost Host, FakeUi Ui, FakeCli Cli) Make(string settings)
    {
        var ui = new FakeUi();
        var cli = new FakeCli();
        return (new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(1) }, ui, cli), ui, cli);
    }

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    /// <summary>Grok p357 (2): the window counts its job ids from j1 after every start, and the host replaced a kept job
    /// by id alone, so the second start's j1 dropped the first start's check. The same id with another start time is
    /// another check now; the same id and start (the same job handed again) still replaces.</summary>
    [Test]
    public static async Task KeptChecksOfTwoStartsBothStay()
    {
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        var (h, _, _) = Make(settings);
        var use = await Ask(h, "workspace.use", new JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" });
        Assert.True(Json.Ok(use), "workspace.use: " + Json.Text(use));
        JsonObject Job(string started, string state) => new() { ["id"] = "j1", ["title"] = "Check " + started, ["state"] = state, ["started"] = started, ["ended"] = started, ["steps"] = new JsonArray() };
        var first = DateTime.Now.AddHours(-2).ToString("s");
        var second = DateTime.Now.AddHours(-1).ToString("s");
        Assert.True(Json.Ok(await Ask(h, "runs.remember", new JsonObject { ["job"] = Job(first, "done") })), "the first start's j1");
        Assert.True(Json.Ok(await Ask(h, "runs.remember", new JsonObject { ["job"] = Job(second, "done") })), "the next start's j1");
        Assert.True(Json.Ok(await Ask(h, "runs.remember", new JsonObject { ["job"] = Job(second, "stopped") })), "the same job again");
        var jobs = (await Ask(h, "runs.history"))["data"]!["jobs"]!.AsArray();
        Assert.Equal(2, jobs.Count, "both starts' checks are kept: " + Json.Text(jobs));
        Assert.Equal("stopped", jobs.Single(j => j!["started"]!.GetValue<string>() == second)!["state"]!.GetValue<string>(), "the same job and start: its last state");
        h.Dispose();
    }

    /// <summary>Settings > Game logs folder: where the readers look (the CLI's logs where, with this list's workspace),
    /// Browse... sets it through the CLI, a cancelled picker changes nothing, Reset goes back to detection.</summary>
    [Test]
    public static async Task LogsWherePickAndReset()
    {
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        var (h, ui, cli) = Make(settings);
        var w = await Ask(h, "logs.where");
        Assert.True(Json.Ok(w), "logs.where: " + Json.Text(w));
        Assert.Equal("detected", w["data"]!["source"]!.GetValue<string>(), "detected at first");
        Assert.True(cli.LogsAsked.Last() == null, "no list yet: no --workspace");
        var use = await Ask(h, "workspace.use", new JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" });
        var root = use["data"]!["workspace"]!["root"]!.GetValue<string>();
        Directory.CreateDirectory(root);
        await Ask(h, "logs.where");
        Assert.Equal(root, cli.LogsAsked.Last(), "with a list: its workspace (the saves folder is the profile's)");

        ui.FolderAnswer = null;
        Assert.True((await Ask(h, "logs.pick"))["data"]!["cancelled"]!.GetValue<bool>(), "a cancelled picker");
        Assert.True(cli.LogsSet == null, "changed nothing");
        var folder = Temp.Dir("mygames");
        ui.FolderAnswer = folder;
        var p = await Ask(h, "logs.pick");
        Assert.True(Json.Ok(p), "logs.pick: " + Json.Text(p));
        Assert.Equal(folder, cli.LogsSet, "set through the CLI (tools set logs)");
        Assert.Equal("setting", p["data"]!["logs"]!["source"]!.GetValue<string>(), "the answer is the new logs.where");
        ui.FolderAnswer = Path.Combine(folder, "not-there");
        Assert.Equal("not-found", Json.Code(await Ask(h, "logs.pick")), "a folder that is not there");
        var r = await Ask(h, "logs.reset");
        Assert.Equal("detected", r["data"]!["source"]!.GetValue<string>(), "Reset: detected again");
        Assert.True(cli.LogsSet == null, "forgotten in the CLI");
        Assert.True(Protocol.Types.Contains("logs.where") && Protocol.Types.Contains("logs.pick") && Protocol.Types.Contains("logs.reset"), "in the protocol's list");
        h.Dispose();
    }

    /// <summary>A folder dropped on the Game logs folder zone is set as the logs folder (not run through the MO2 folder
    /// check), and the page gets the new answer.</summary>
    [Test]
    public static async Task ADroppedLogsFolderIsSet()
    {
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        var (h, ui, cli) = Make(settings);
        var folder = Temp.Dir("droppedlogs");
        h.Drop([folder], 5, 5);
        var drop = await ui.WaitFor("drop");
        var r = await Ask(h, "drop.route", new JsonObject { ["dropId"] = drop["data"]!["dropId"]!.DeepClone(), ["target"] = "logs" });
        Assert.True(Json.Ok(r), "drop.route logs: " + Json.Text(r));
        Assert.Equal("logs", r["data"]!["target"]!.GetValue<string>(), "the logs zone");
        Assert.Equal(folder, cli.LogsSet, "set as the logs folder");
        Assert.Equal(0, cli.Checked.Count, "no MO2 folder check");
        Assert.Equal("setting", r["data"]!["logs"]!["source"]!.GetValue<string>(), "with the new answer");
        Assert.Equal("bad-field", Json.Code(await Ask(h, "drop.route", new JsonObject { ["dropId"] = "x", ["target"] = "elsewhere" })), "other targets are refused");
        h.Dispose();
    }

    /// <summary>logs where is a check (no confirm token); tools set logs / forget logs change where Concord looks: writes.</summary>
    [Test]
    public static void LogsWhereIsACheckAndSettingItIsAWrite()
    {
        Assert.False(CommandPolicy.NeedsToken(["logs", "where"]), "logs where");
        Assert.False(CommandPolicy.NeedsToken(["logs", "where", "--json"]), "logs where --json");
        Assert.True(CommandPolicy.NeedsToken(["tools", "set", "logs", @"D:\x"]), "tools set logs");
        Assert.True(CommandPolicy.NeedsToken(["tools", "forget", "logs"]), "tools forget logs");
    }
}
