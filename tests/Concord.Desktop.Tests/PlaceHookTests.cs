using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>"concord place" through the window's own rules (needs the lines in CommandPolicy.cs).</summary>
public static class PlaceHookTests
{
    [Test]
    public static void PlaceRunsWithoutATokenAndOnlyAsAQuestion()
    {
        var ws = WorkspaceChoice.For(@"C:\MO2 Inst", "Main");
        RunContext ctx = new() { Workspace = ws, Capabilities = new HashSet<string> { "place" }, InheritedEnv = _ => null };
        Assert.Equal($"place|Riverwood|--json|--workspace|{ws.Root}", string.Join("|", CommandPolicy.Build(["place", "Riverwood", "--json"], ctx).Argv.OrderBy(a => a == "place" ? 0 : a == "Riverwood" ? 1 : a == "--json" ? 2 : a == "--workspace" ? 3 : 4)), "the command line");
        Assert.False(CommandPolicy.NeedsToken(["place", "Riverwood", "--json"]), "a read");
        Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["place", "--survey"], ctx), "survey").Code, "survey");
    }
}
