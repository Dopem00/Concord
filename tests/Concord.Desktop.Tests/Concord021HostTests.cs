using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Concord 0.2.1 quick wins in the host: which of the new command lines are reads and which need the confirm
/// dialog's token.</summary>
public static class Concord021HostTests
{
    [Test]
    public static void CopyForHelpIsARead()
    {
        Assert.False(CommandPolicy.NeedsToken(["crashes", "--share", "1"]), "crashes --share N writes nothing");
        Assert.True(CommandPolicy.NeedsToken(["crashes", "verdict", "1", "fixed"]), "a verdict still needs the dialog");
        Assert.False(CommandPolicy.NeedsToken(["health"]), "the health check is a read (its own notes only)");
        Assert.False(CommandPolicy.NeedsToken(["logs", "keep"]), "log copies go into the workspace: a read");
    }

    /// <summary>Log copies: the Crashes page's Open folder names the list's logs folder; the host opens it like state.</summary>
    [Test]
    public static async Task KeptLogsFolderOpens()
    {
        var ui = new FakeUi();
        var h = new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = Path.Combine(Temp.Dir("gui"), "settings.json"), StopGrace = TimeSpan.FromSeconds(1) }, ui, new FakeCli());
        var use = Json.Parse(await h.HandleAsync(Json.Req("workspace.use", new System.Text.Json.Nodes.JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" })));
        var root = use["data"]!["workspace"]!["root"]!.GetValue<string>();
        Directory.CreateDirectory(Path.Combine(root, "logs", "2026-12-18_01-50-00"));
        Assert.True(Json.Ok(Json.Parse(await h.HandleAsync(Json.Req("openPath", new System.Text.Json.Nodes.JsonObject { ["path"] = "logs" })))), "the kept logs folder opens");
        Assert.Equal(1, ui.Opened.Count, "opened once");
        h.Dispose();
    }

    [Test]
    public static void LoggingFixIsARead()
    {
        Assert.False(CommandPolicy.NeedsToken(["logs", "check"]), "the logging check is a read");
        // logs fix only shows the lines to set: Concord writes no INI (MO2 does not apply INI Tweaks, Grok p384); --apply is refused by the CLI
        foreach (var fix in new[] { "papyrus-off", "papyrus-on" })
            Assert.False(CommandPolicy.NeedsToken(["logs", "fix", fix]), $"logs fix {fix} is a read");
    }
}
