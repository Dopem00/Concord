using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>nohousecarl_1224 (24 Dec, 0.2.2): the window's switch "Do not use houseCARL" reaches concord tools off / on, and a
/// picked houseCARL file that was deleted since is not handed to concord.exe any more ("CONCORD_HOUSECARL names no file").</summary>
public static class HouseCarlOffHostTests
{
    private static (BridgeHost Host, FakeCli Cli) Make(params string[] caps)
    {
        var cli = new FakeCli(caps);
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        return (new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(1) }, new FakeUi(), cli), cli);
    }

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    [Test]
    public static async Task The_switch_reaches_the_cli_and_keeps_the_picked_file()
    {
        var (h, cli) = Make(Capability.LogsFolder, Capability.ToolsOff);
        h.Settings.HouseCarl = @"D:\hc\housecarl-mcp.exe";
        Assert.True(Json.Ok(await Ask(h, "settings.toolOff", new JsonObject { ["tool"] = "housecarl", ["off"] = true })), "off");
        Assert.True(cli.ToolsOff.Contains("housecarl"), "concord tools off housecarl");
        Assert.True(Json.Ok(await Ask(h, "settings.toolOff", new JsonObject { ["tool"] = "housecarl", ["off"] = false })), "on");
        Assert.False(cli.ToolsOff.Contains("housecarl"), "concord tools on housecarl");
        Assert.Equal(@"D:\hc\housecarl-mcp.exe", h.Settings.HouseCarl, "the picked file is kept");
        Assert.False(Json.Ok(await Ask(h, "settings.toolOff", new JsonObject { ["tool"] = "ffmpeg", ["off"] = true })), "only houseCARL has the switch");
    }

    [Test]
    public static async Task An_older_concord_exe_says_so()
    {
        var (h, cli) = Make(Capability.LogsFolder);
        var r = await Ask(h, "settings.toolOff", new JsonObject { ["tool"] = "housecarl", ["off"] = true });
        Assert.False(Json.Ok(r), "refused, not ignored");
        Assert.Contains("too old", r.ToJsonString(), "why");
        Assert.Equal(0, cli.ToolsOff.Count, "nothing sent");
    }

    [Test]
    public static void A_deleted_file_is_not_named_to_the_cli()
    {
        var file = Path.Combine(Temp.Dir("hc"), "housecarl-mcp.exe");
        Assert.True(BridgeHost.StillThere(file) is null, "gone: Concord looks for houseCARL itself");
        File.WriteAllText(file, "x");
        Assert.Equal(file, BridgeHost.StillThere(file), "there: used");
        Assert.True(BridgeHost.StillThere(null) is null, "never picked");
    }
}
