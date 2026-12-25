using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>My Concord patches: the status, the preview and the list run without a token; writing and undoing need one.</summary>
public static class PatchesPolicyTests
{
    private static RunContext Ctx() => new()
    {
        Workspace = WorkspaceChoice.For(@"C:\MO2 Inst", "Main"), Capabilities = new HashSet<string>(), InheritedEnv = _ => null,
    };

    [Test]
    public static void ARefreshIsPreviewedFreelyAndWrittenWithAToken()
    {
        const string id = "20261224-101600-a7b8";
        string[][] reads = [["patches", "status", "--json"], ["patches", "refresh"], ["patches", "changes", "--json"], ["patches", "undo", id]];
        foreach (var r in reads)
        {
            Assert.True(!CommandPolicy.NeedsToken(r), "a read: " + string.Join(" ", r));
            CommandPolicy.Build(r, Ctx());
        }
        string[][] writes = [["patches", "refresh", "--apply"], ["patches", "refresh", "--apply", "--shown", "0123456789abcdef"], ["patches", "undo", id, "--apply"]];
        foreach (var w in writes)
        {
            Assert.True(CommandPolicy.NeedsToken(w), "a write: " + string.Join(" ", w));
            CommandPolicy.Build(w, Ctx());
        }
        string[][] refused =
        [
            ["patches", "undo"], ["patches", "undo", @"..\x", "--apply"], ["patches", "refresh", "--allow-overwrite", "--apply"],
            ["patches", "refresh", "--xedit", @"C:\x.exe"], ["patches", "refresh", "more"], ["patches", "refresh", "--apply", "--shown", @"..\x"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
    }
}
