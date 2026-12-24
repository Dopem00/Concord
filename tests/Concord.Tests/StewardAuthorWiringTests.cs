using System.Text.Json.Nodes;
using Concord.Cli;

namespace Concord.Tests;

/// <summary>stewardauthor1221 WIRING: concord author in the command table, its help, the workspace lock, and the MCP
/// action author (in concord_steward, args = the CLI words). No network: author reading never asks Nexus.</summary>
public static class StewardAuthorWiringTests
{
    [Test]
    public static void AuthorIsACommandWithHelpAndNoWorkspaceLock()
    {
        Assert.True(Concord.Cli.Program.Commands.ContainsKey("author"), "author in the command table");
        Assert.False(Concord.Cli.Program.Writes(["author", "prepare", "--mod", "12604", "--out", "x"]), "author writes only its --out folder");
        var before = Console.Out;
        var o = new StringWriter();
        Console.SetOut(o);
        try { Concord.Cli.Program.Dispatch(["help", "author"]); }
        finally { Console.SetOut(before); }
        Assert.Contains("author prepare --mod ID", o.ToString(), "help author shows its lines");
    }

    [Test]
    public static void TheMcpActionPassesTheCliWords()
    {
        var (call, problem) = McpServer.Prepare("concord_steward", new JsonObject
            { ["action"] = "author", ["args"] = new JsonArray("verify", "--pages", "p.json", "--claims", "c.json", "--out", "v") });
        Assert.True(problem == null, "author verify: " + problem);
        Assert.Equal("author verify --pages p.json --claims c.json --out v", string.Join(" ", call!.Cmd!.Where(x => x != "--workspace")).Trim(),
            "the command line");
        Assert.True(McpAnnotations.ByTool.ContainsKey("concord_author"), "annotated");
    }
}
