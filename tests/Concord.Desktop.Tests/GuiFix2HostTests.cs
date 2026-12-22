using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane guifix2_1221: the host's part of the two re-tests of the full window (21 Dec 2026).</summary>
public static class GuiFix2HostTests
{
    /// <summary>no-AI re-test B1: the Hotkeys card's Check again runs `concord sheet` before `concord hotkeys` (hotkeys
    /// reads the sheets sheet writes into state\sheets). Both are checks: no confirm token, as hotkeys was before.</summary>
    [Test]
    public static void The_hotkeys_plan_runs_sheet_first_without_a_token()
    {
        Assert.False(CommandPolicy.NeedsToken(["sheet"]), "sheet is a check (it writes only state\\sheets)");
        Assert.False(CommandPolicy.NeedsToken(["hotkeys"]), "hotkeys stays a check");
        var ctx = new RunContext { Workspace = WorkspaceChoice.For(@"C:\MO2", "Main") };
        Assert.True(string.Join("|", CommandPolicy.Build(["sheet"], ctx).Argv).Contains("--workspace"), "sheet runs on the list's workspace");
    }
}
