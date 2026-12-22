using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane toolscheck020 (22 Dec 2026): the Your tools page's rows get Get links and Set file... for every tool.
/// The host opens every page tools.json names, and settings.pickTool takes 7-Zip, WHAM, ffmpeg and Papyrus Pitfalls
/// into the CLI's own setting (the one `setup --json` reads).</summary>
public static class ToolsCheck020Tests
{
    private static (BridgeHost Host, FakeUi Ui, FakeCli Cli) Make(params string[] caps)
    {
        var ui = new FakeUi();
        var cli = new FakeCli(caps);
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        return (new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(1) }, ui, cli), ui, cli);
    }

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Concord.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Concord.sln not found above the test binary");
    }

    [Test]
    public static void EveryPageInToolsJsonOpens()
    {
        var tools = JsonNode.Parse(File.ReadAllText(Path.Combine(Repo(), "src", "Concord.Desktop", "web", "js", "pages", "tools", "tools.json")))!["tools"]!.AsArray();
        var pages = 0;
        foreach (var t in tools)
            if (t!["page"]?.GetValue<string>() is { Length: > 0 } page)
            {
                pages++;
                Assert.True(Links.IsAllowed(page, out _), $"{t["id"]}: {page}");
            }
        Assert.True(pages >= 20, $"the tools have their pages ({pages})");
    }

    [Test]
    public static async Task SetFileTakesSevenZipAndWham()
    {
        var (h, ui, cli) = Make(Capability.LogsFolder);
        foreach (var (tool, program) in new[] { ("7z", "7z.exe"), ("wham", "nexus-api-tool.exe"), ("ffmpeg", "ffmpeg.exe") })
        {
            var exe = Path.Combine(Temp.Dir(tool), program);
            File.WriteAllText(exe, "");
            ui.FileAnswer = exe;
            var r = await Ask(h, "settings.pickTool", new JsonObject { ["tool"] = tool });
            Assert.True(Json.Ok(r), $"pickTool {tool}: " + Json.Text(r));
            Assert.Equal(exe, cli.ToolsSet.GetValueOrDefault(tool), $"tools set {tool} <exe>");
            Assert.True(Json.Text(r).Contains(program), $"{tool}: the answer names the file picked");
        }
        var wrong = Path.Combine(Temp.Dir("wrong"), "notepad.exe");
        File.WriteAllText(wrong, "");
        ui.FileAnswer = wrong;
        Assert.Equal("wrong-file", Json.Code(await Ask(h, "settings.pickTool", new JsonObject { ["tool"] = "7z" })), "another program is refused");
        Assert.True(Json.Ok(await Ask(h, "settings.clearTool", new JsonObject { ["tool"] = "wham" })), "clearTool wham");
        Assert.False(cli.ToolsSet.ContainsKey("wham"), "tools forget wham");
        Assert.Equal("bad-field", Json.Code(await Ask(h, "settings.pickTool", new JsonObject { ["tool"] = "git" })), "git has no Set file (the release check runs the git on PATH)");
        h.Dispose();
    }

    [Test]
    public static async Task AnOlderCliSaysItCannotRememberSevenZip()
    {
        var (h, ui, cli) = Make();
        var exe = Path.Combine(Temp.Dir("7z-old"), "7z.exe");
        File.WriteAllText(exe, "");
        ui.FileAnswer = exe;
        Assert.Equal("cli-too-old", Json.Code(await Ask(h, "settings.pickTool", new JsonObject { ["tool"] = "7z" })), "said, not ignored");
        Assert.Equal(0, cli.ToolsSet.Count, "nothing remembered");
        h.Dispose();
    }
}
