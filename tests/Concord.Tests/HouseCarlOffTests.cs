using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Mo2;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>nohousecarl_1224 (24 Dec, 0.2.2): "Do not use houseCARL" (concord tools off housecarl) wins over every place where
/// Concord looks for it, is remembered, and is a choice in the setup list, not a missing tool; Remove names the copy that
/// Concord did not install.</summary>
public static class HouseCarlOffTests
{
    private static void With(Action<string> body)
    {
        var root = Directory.CreateTempSubdirectory("concord-hcoff-").FullName;
        var vars = new Dictionary<string, string?>
        {
            ["CONCORD_HOUSECARL"] = null, ["CODEX_HOME"] = Path.Combine(root, "codex"), ["USERPROFILE"] = Path.Combine(root, "home"),
            ["CLAUDE_CONFIG_DIR"] = null, ["LOCALAPPDATA"] = Path.Combine(root, "local"),
        };
        var before = vars.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        var recycle = ToolInstall.Recycle;
        try
        {
            foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
            ToolFinder.ConcordDirOverride = Path.Combine(root, "Concord");
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            ToolInstall.Recycle = p => TestSupport.Fence.Recycle(root, p);
            ToolInstall.NoBin = _ => null;
            body(root);
        }
        finally
        {
            ToolFinder.ConcordDirOverride = null;
            ToolInstall.Recycle = recycle;
            ToolInstall.NoBin = Concord.Core.Util.RecycleBin.WhyNone;
            foreach (var (k, v) in before) Environment.SetEnvironmentVariable(k, v);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Touch(params string[] parts)
    {
        var path = Path.Combine(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return Path.GetFullPath(path);
    }

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    private const string Exe = "housecarl-mcp.exe";

    [Test]
    public static void Off_wins_over_every_place_and_on_brings_it_back()
    {
        With(root =>
        {
            var tools = Touch(ToolFinder.ToolsDir, "houseCARL", "server", Exe);
            Touch(root, "houseCARL", "server", Exe);
            Touch(root, "home", ".claude", "skills", "housecarl", "server", Exe);
            Touch(root, "local", "houseCARL", "server", Exe);
            var pin = Touch(root, "pin", Exe);
            Assert.Equal(tools, HouseCarlClient.Locate().Path, "found before");

            var (code, text) = Cli("tools", "off", "housecarl");
            Assert.Equal(0, code, text);
            Assert.Null(HouseCarlClient.Locate().Path, "not used: tools folder, beside Concord, Claude Code, Codex");
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", pin);
            Assert.Null(HouseCarlClient.Locate().Path, "not used: CONCORD_HOUSECARL");
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", null);
            Assert.True(File.Exists(tools), "nothing deleted");

            var said = "";
            try { HouseCarlClient.FindServer(); } catch (FileNotFoundException e) { said = e.Message; }
            Assert.Contains("switched off", said, "says why");
            Assert.True(!said.Contains("not found"), "never 'not found' for a choice: " + said);

            Assert.Equal(0, Cli("tools", "on", "housecarl").Code, "on");
            Assert.Equal(tools, HouseCarlClient.Locate().Path, "found again");
        });
    }

    [Test]
    public static void Off_is_told_by_the_listing_and_refused_for_other_tools()
    {
        With(root =>
        {
            Touch(ToolFinder.ToolsDir, "houseCARL", "server", Exe);
            var o = JsonNode.Parse(Cli("tools", "off", "housecarl", "--json").Text)!;
            Assert.Equal("off", (string?)o["state"], "one JSON object");
            var row = JsonNode.Parse(Cli("tools", "--json").Text)!["tools"]!.AsArray().Single(t => (string?)t!["name"] == "housecarl")!;
            Assert.True((bool?)row["off"] == true, "tools --json: off");
            Assert.True((bool?)row["found"] == false, "tools --json: not used");
            Assert.Contains("switched off", Cli("tools").Text, "the plain listing");
            Assert.Equal(1, Cli("tools", "off", "ffmpeg").Code, "only houseCARL has the switch");
            Assert.Equal("on", (string?)JsonNode.Parse(Cli("tools", "on", "housecarl", "--json").Text)!["state"], "on --json");
        });
    }

    [Test]
    public static void Naming_a_file_uses_it_again()
    {
        With(root =>
        {
            var mine = Touch(root, "mine", Exe);
            Cli("tools", "off", "housecarl");
            Assert.Null(HouseCarlClient.Locate().Path, "off");
            Assert.Equal(0, Cli("tools", "set", "housecarl", mine).Code, "set");
            Assert.Equal(mine, HouseCarlClient.Locate().Path, "a file the person names is wanted");
            Assert.True(!Cli("tools").Text.Contains("switched off"), "the switch is on again");
        });
    }

    [Test]
    public static void The_setup_list_shows_a_choice_not_a_missing_tool()
    {
        using var sb = new Sandbox();
        With(root =>
        {
            Touch(ToolFinder.ToolsDir, "houseCARL", "server", Exe);
            Cli("tools", "off", "housecarl");
            var inst = new Instance(sb.Root);
            var row = Checklist.Build(Preflight.Run(inst, "Test"), inst, "solo", [], null, @"C:\Concord\concord.exe").Rows.Single(r => r.Id == "housecarl");
            Assert.Equal("off", row.Status, "status off");
            Assert.Contains("switched off by you", row.Detail, "says so");
            Assert.Null(row.Fix, "nothing to do");
        });
    }

    [Test]
    public static void Switched_off_names_the_copy_Concord_did_not_install()
    {
        With(root =>
        {
            Cli("tools", "off", "housecarl");
            Assert.Equal("switched off by you; nothing was deleted", HouseCarlClient.OffDetail(), "no copy: nothing to name");
            var other = Touch(root, "local", "houseCARL", "server", Exe);
            Assert.Contains(other, HouseCarlClient.OffDetail(), "houseCARL's own Codex install");
            Assert.Contains("Concord did not put it there", HouseCarlClient.OffDetail(), "whose it is");
            Assert.Contains("[4] Uninstall", HouseCarlClient.OffDetail(), "the way out");
            var ours = Touch(ToolFinder.ToolsDir, "houseCARL", "server", Exe);
            Assert.Contains(ours, HouseCarlClient.OffDetail(), "Concord's own folder");
            Assert.True(!HouseCarlClient.OffDetail().Contains("did not put"), "not said of Concord's own folder");
        });
    }

    [Test]
    public static void The_setup_list_says_what_houseCARL_is_and_that_it_needs_no_AI()
    {
        using var sb = new Sandbox();
        With(root =>
        {
            var inst = new Instance(sb.Root);
            var row = Checklist.Build(Preflight.Run(inst, "Test"), inst, "solo", [], null, @"C:\Concord\concord.exe").Rows.Single(r => r.Id == "housecarl");
            Assert.Equal("missing", row.Status, "not on this PC");
            Assert.Contains("a program of its own", row.Adds, "what it is");
            Assert.Contains("No AI is needed", row.Adds, "no AI");
        });
    }

    [Test]
    public static void Remove_names_the_copy_Concord_did_not_install()
    {
        With(root =>
        {
            Touch(ToolFinder.ToolsDir, "houseCARL", "server", Exe);
            var other = Touch(root, "home", ".claude", "skills", "housecarl", "server", Exe);
            var o = JsonNode.Parse(Cli("tools", "remove", "housecarl", "--json").Text)!;
            Assert.Equal("removed", (string?)o["state"], "removed");
            Assert.Equal(other, (string?)o["still"], "the other copy, by its path");
            Assert.True(File.Exists(other), "not touched");
            Assert.Contains("Concord did not put it there", (string)o["message"]!, "in words");
            Assert.Contains("[4] Uninstall", (string)o["message"]!, "the way out");
            // nothing of Concord's left: the same answer names the copy that is still used
            Assert.Contains(other, Cli("tools", "remove", "housecarl").Text, "still said when there is nothing to remove");
            Cli("tools", "off", "housecarl");
            Assert.Null((string?)JsonNode.Parse(Cli("tools", "remove", "housecarl", "--json").Text)!["still"], "off: no copy is used");
        });
    }
}
