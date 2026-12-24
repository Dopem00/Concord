using System.Text.Json.Nodes;
using Concord.Cli;

namespace Concord.Tests;

/// <summary>Concord 0.2.1 (concordquick2_1221): the SkySteward parts that were command-line only (patches search,
/// candidates, wham, age, review, tracking; installs join and import-ric) reach MCP through concord_steward, with no
/// schema of their own (tools/list stays under 33,000: tools/mcp_groups.py).</summary>
public static class Concord021bTests
{
    static string Line(JsonObject args)
    {
        var (call, problem) = McpServer.Prepare("concord_steward", args);
        Assert.Null(problem, "accepted: " + problem);
        return string.Join(" ", call!.Cmd!);
    }

    static string? Refused(JsonObject args)
    {
        try { return McpServer.Prepare("concord_steward", args).Problem; }
        catch (ArgumentException e) { return e.Message; }
    }

    [Test]
    public static void PatchesWithArgsRunTheOtherParts()
    {
        Assert.True(McpServer.ActionsOf(McpServer.Groups.First(g => g.Name == "concord_steward")).Any(a => a.Name == "patches" && a.SubValue == null),
            "a bare patches action is listed");
        Assert.Equal("patches search --pair A.esp=12=Name --offline --workspace W",
            Line(new JsonObject { ["action"] = "patches", ["workspace"] = "W", ["args"] = new JsonArray("search", "--pair", "A.esp=12=Name", "--offline") }), "search");
        Assert.Equal("patches age --facts F --out N.json", Line(new JsonObject { ["action"] = "patches", ["args"] = new JsonArray("age", "--facts", "F", "--out", "N.json") }), "age");
        Assert.Equal("patches track --patch P.esp", Line(new JsonObject { ["action"] = "patches", ["args"] = new JsonArray("track", "--patch", "P.esp") }), "tracking");
        Assert.Equal("patches wham read R.json", Line(new JsonObject { ["action"] = "patches", ["args"] = new JsonArray("wham", "read", "R.json") }), "wham");
        // the three actions keep their form
        Assert.Equal("patches local --pair A.esp B.esp", Line(new JsonObject { ["action"] = "patches local", ["pairs"] = new JsonArray("A.esp|B.esp") }), "local unchanged");
    }

    [Test]
    public static void PatchesArgsRefusals()
    {
        Assert.Contains("args=", Refused(new JsonObject { ["action"] = "patches" }) ?? "", "bare patches needs args");
        Assert.Contains("only the command line", Refused(new JsonObject { ["action"] = "patches", ["args"] = new JsonArray("wham", "read", "R", "--tool", "C:\\x.exe") }) ?? "", "--tool is the command line's");
        Assert.Contains("only the command line", Refused(new JsonObject { ["action"] = "patches", ["args"] = new JsonArray("review", "prepare", "--7Z", "C:\\7z.exe") }) ?? "", "--7z is the command line's");
        Assert.Equal("patches pool --roots X", Line(new JsonObject { ["action"] = "patches pool", ["args"] = new JsonArray("--roots", "X") }), "after an action, args are its options");
        Assert.Contains("only the command line", Refused(new JsonObject { ["action"] = "patches pool", ["args"] = new JsonArray("--7z", "C:\\x.exe") }) ?? "", "pool's --7z too");
    }

    [Test]
    public static void InstallsWritesAreActions()
    {
        Assert.Equal("installs join --dry-run", Line(new JsonObject { ["action"] = "installs", ["args"] = new JsonArray("join", "--dry-run") }), "join");
        Assert.Equal("installs import-ric --ric-dir R", Line(new JsonObject { ["action"] = "installs", ["args"] = new JsonArray("import-ric", "--ric-dir", "R") }), "import-ric");
        Assert.True(Concord.Cli.Program.Writes(["installs", "join"]), "join takes the workspace lock");
        Assert.False(Concord.Cli.Program.Writes(["installs", "show"]), "show stays a reader");
        Assert.Null(McpServer.OutsideWrite("installs", new JsonObject()), "nothing outside the workspace: no confirm");
    }

    [Test]
    public static void HintsSayTheyWrite()
    {
        Assert.False(McpAnnotations.For("concord_patches")["readOnlyHint"]!.GetValue<bool>(), "patches args write records");
        Assert.True(McpAnnotations.For("concord_patches")["openWorldHint"]!.GetValue<bool>(), "search and wham may ask Nexus");
        Assert.False(McpAnnotations.For("concord_installs")["readOnlyHint"]!.GetValue<bool>(), "join writes the ledger");
        Assert.False(McpAnnotations.For("concord_installs")["destructiveHint"]!.GetValue<bool>(), "append-only, new files: not destructive");
    }
}
