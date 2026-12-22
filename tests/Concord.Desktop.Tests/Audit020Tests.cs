using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane audit020 (22 Dec 2026): Settings > Set file... reaches the CLI's own tool setting, the one `setup --json`
/// reads, so the row turns "Set by you" instead of staying "Not found".</summary>
public static class Audit020Tests
{
    private static (BridgeHost Host, FakeUi Ui, FakeCli Cli) Make(params string[] caps)
    {
        var ui = new FakeUi();
        var cli = new FakeCli(caps);
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        return (new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(1) }, ui, cli), ui, cli);
    }

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    [Test]
    public static async Task SetFileGoesToTheCliSetting()
    {
        var (h, ui, cli) = Make(Capability.LogsFolder);
        var rs = Temp.Dir("ReSaver++");
        ui.FolderAnswer = rs;
        var r = await Ask(h, "settings.pickTool", new JsonObject { ["tool"] = "resaver" });
        Assert.True(Json.Ok(r), "pickTool resaver: " + Json.Text(r));
        Assert.Equal(rs, cli.ToolsSet.GetValueOrDefault("resaver"), "tools set resaver <folder>");
        Assert.Equal(Path.GetFullPath(rs), h.Settings.ReSaver, "and the window's own setting (saves --resaver)");

        var hc = Path.Combine(Temp.Dir("hc"), "housecarl-mcp.exe");
        File.WriteAllText(hc, "");
        ui.FileAnswer = hc;
        Assert.True(Json.Ok(await Ask(h, "settings.pickTool", new JsonObject { ["tool"] = "housecarl" })), "pickTool housecarl");
        Assert.Equal(hc, cli.ToolsSet.GetValueOrDefault("housecarl"), "tools set housecarl <exe>");

        Assert.True(Json.Ok(await Ask(h, "settings.clearTool", new JsonObject { ["tool"] = "resaver" })), "clearTool");
        Assert.False(cli.ToolsSet.ContainsKey("resaver"), "tools forget resaver");
        Assert.True(h.Settings.ReSaver == null, "the window forgot it too");
        h.Dispose();
    }

    /// <summary>A folder without resaverpp-cli.exe: the CLI's words come back and nothing is remembered anywhere.</summary>
    [Test]
    public static async Task AWrongFolderIsRefusedAndNotKept()
    {
        var (h, ui, cli) = Make(Capability.LogsFolder);
        var empty = Temp.Dir("empty");
        cli.RefuseTools.Add(empty);
        ui.FolderAnswer = empty;
        var r = await Ask(h, "settings.pickTool", new JsonObject { ["tool"] = "resaver" });
        Assert.Equal("wrong-file", Json.Code(r), "refused: " + Json.Text(r));
        Assert.True(h.Settings.ReSaver == null, "the window keeps nothing");
        h.Dispose();
    }

    /// <summary>A concord.exe older than the window (no logs-folder capability): the pick stays the window's own, as before.</summary>
    [Test]
    public static async Task AnOlderCliKeepsTheWindowOnlyPick()
    {
        var (h, ui, cli) = Make();
        ui.FolderAnswer = Temp.Dir("ReSaver++");
        Assert.True(Json.Ok(await Ask(h, "settings.pickTool", new JsonObject { ["tool"] = "resaver" })), "pickTool");
        Assert.Equal(0, cli.ToolsSet.Count, "the CLI is not asked");
        Assert.True(h.Settings.ReSaver != null, "the window keeps it");
        h.Dispose();
    }
}
