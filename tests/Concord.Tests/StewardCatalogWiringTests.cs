using System.Text.Json.Nodes;
using Concord.Cli;

namespace Concord.Tests;

/// <summary>stewardcatalog1221 WIRING: concord catalog in the command table, its help, the workspace lock, and the MCP
/// action catalog (in concord_steward, args = the CLI words). No network: every call here reads or is offline.</summary>
public static class StewardCatalogWiringTests
{
    [Test]
    public static void CatalogIsACommandWithHelpAndNoWorkspaceLock()
    {
        Assert.True(Concord.Cli.Program.Commands.ContainsKey("catalog"), "catalog in the command table");
        Assert.False(Concord.Cli.Program.Writes(["catalog", "add", "12604"]), "the catalogue has its own per-page locks, not the workspace's");
        var before = Console.Out;
        var o = new StringWriter();
        Console.SetOut(o);
        try { Concord.Cli.Program.Dispatch(["help", "catalog"]); }
        finally { Console.SetOut(before); }
        Assert.Contains("catalog [status] | where | page ID", o.ToString(), "help catalog shows its lines");
    }

    [Test]
    public static void TheMcpActionPassesTheCliWords()
    {
        var (call, problem) = McpServer.Prepare("concord_steward", new JsonObject
            { ["action"] = "catalog", ["args"] = new JsonArray("search", "Alpha|A", "--mods", "12604", "--format", "json") });
        Assert.True(problem == null, "catalog search: " + problem);
        Assert.Equal("catalog search Alpha|A --mods 12604 --format json", string.Join(" ", call!.Cmd!.Where(x => x != "--workspace")).Trim(),
            "the command line");
        Assert.True(McpAnnotations.ByTool.ContainsKey("concord_catalog"), "annotated");
    }
}
