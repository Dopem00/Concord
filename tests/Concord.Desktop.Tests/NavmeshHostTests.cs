using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane concordnav1221, adapted to concord-next by lane concord_desktop_wave3_ui: the Navmesh page's commands are
/// checks (they read the plugins and write only state\navmesh\), so the window runs them without a confirm token, on the
/// list's workspace, in the list's queue. The NAVI patch (navmesh nvpp patch) writes a new plugin and stays on the command
/// line.</summary>
public static class NavmeshHostTests
{
    private static readonly WorkspaceChoice Ws = WorkspaceChoice.For(@"C:\MO2", "Main");

    [Test]
    public static void Navmesh_commands_are_checks_on_the_list()
    {
        // what the page sends: Check again, the pre-flight form, the route rebuild plan
        foreach (var args in new[] { new[] { "navmesh", "check" }, ["navmesh", "show", "--json"], ["navmesh", "preflight", "2..5,-12..-9"], ["navmesh", "plan", "nvpp"] })
            Assert.False(CommandPolicy.NeedsToken(args), string.Join(" ", args) + " needs no token");
        var ctx = new RunContext { Workspace = Ws, InheritedEnv = _ => null };
        Assert.True(string.Join("|", CommandPolicy.Build(["navmesh", "check"], ctx).Argv).Contains("--workspace"), "runs on the list's workspace");
        Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(["navmesh", "check"]), "one list check at a time");
        Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(["navmesh", "preflight", "4,-3"]), "the pre-flight waits its turn too");
    }

    [Test]
    public static void The_NAVI_patch_stays_on_the_command_line()
    {
        var ctx = new RunContext { Workspace = Ws, InheritedEnv = _ => null };
        Assert.False(CommandPolicy.NeedsToken(["navmesh", "nvpp", "check", "--plugins", "Skyrim.esm,A.esp", "--json"]), "the NAVI check reads");
        Assert.False(CommandPolicy.NeedsToken(["navmesh", "nvpp", "verify", "--patch", "NVPP.esp"]), "the NAVI verify reads");
        var e = Assert.Throws<BridgeError>(() => CommandPolicy.Build(["navmesh", "nvpp", "patch", "--plugins", "Skyrim.esm,A.esp", "--out", "NVPP.esp"], ctx), "nvpp patch");
        Assert.Equal("refused", e.Code, "the window never writes the NAVI patch");
        Assert.True(e.Message.Contains("command line"), "says where it runs: " + e.Message);
    }
}
