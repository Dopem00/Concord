using System.Text.Json.Nodes;
using Concord.Cli;

namespace Concord.Tests;

/// <summary>stewardpatchfind1221: `concord patches` in the command table, its help, and the MCP group action
/// (concord_steward action="patches local" ...) turned into the same command line.</summary>
public static class StewardWiringTests
{
    static (int Code, string Text) Run(params string[] args)
    {
        var (o, e) = (Console.Out, Console.Error);
        var sw = new StringWriter();
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    [Test]
    public static void HelpListsTheThreeActionsAndAnUnknownOneIsRefused()
    {
        var (code, text) = Run("help", "patches");
        Assert.Equal(0, code, text);
        foreach (var a in new[] { "patches local", "patches pool", "patches fomod", "Piranha91" }) Assert.Contains(a, text, "help names " + a);
        (code, text) = Run("patches", "bogus", "--workspace", Path.GetTempPath());
        Assert.Equal(1, code, text);
        Assert.Contains("use local | pool | fomod", text, "the actions it has");
        Assert.False(Concord.Cli.Program.Writes(["patches", "pool"]), "a reader: no workspace lock for minutes");
    }

    [Test]
    public static void TheMcpGroupActionGivesTheSameCommandLine()
    {
        var (call, problem) = McpServer.Prepare("concord_steward", new JsonObject
        {
            ["action"] = "patches local", ["workspace"] = "W", ["pairs"] = new JsonArray("A.esp|B.esp", "C.esp | D.esp"),
        });
        Assert.Null(problem, "accepted");
        Assert.Equal("patches local --workspace W --pair A.esp B.esp --pair C.esp D.esp", string.Join(" ", call!.Cmd!), "command line");
        (call, problem) = McpServer.Prepare("concord_steward", new JsonObject { ["action"] = "patches pool" });
        Assert.Null(problem, "accepted");
        Assert.Equal("patches pool", string.Join(" ", call!.Cmd!), "command line");
        (_, problem) = McpServer.Prepare("concord_steward", new JsonObject { ["action"] = "patches fomod", ["roots"] = "R" });
        Assert.NotNull(problem, "an argument the tool does not list is refused");
    }
}
