using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane guione1221 (21 Dec 2026): the host's part of Concord 0.2.0 round 2.</summary>
public static class GuiOneHostTests
{
    /// <summary>Grok p360: patches facts / age / compare turn a relative --out into a path under the process's folder,
    /// which for the window is concord.exe's own. The host now puts every check's relative --out into this list's
    /// state\ itself, in both spellings, so no check can create a file outside the list's folders.</summary>
    [Test]
    public static void A_checks_relative_out_lands_in_the_lists_state_folder()
    {
        var ws = WorkspaceChoice.For(@"C:\MO2", "Main");
        var ctx = new RunContext { Workspace = ws };
        List<string> Argv(params string[] a) => CommandPolicy.Build(a, ctx).Argv;
        string OutOf(List<string> argv) =>
            argv.IndexOf("--out") is var i and >= 0 ? argv[i + 1] : argv.First(x => x.StartsWith("--out=", StringComparison.Ordinal))[6..];
        var state = Path.Combine(ws.Root, "state");
        foreach (var sub in new[] { "facts", "age", "compare" })
            Assert.Equal(Path.Combine(state, "mine", "x.json"), OutOf(Argv("patches", sub, "--out", @"mine\x.json")), $"patches {sub}: under state\\");
        Assert.Equal(Path.Combine(state, "y.json"), OutOf(Argv("patches", "facts", "--out=y.json")), "--out=VALUE too");
        Assert.Equal(Path.Combine(state, "gui", "which.jsonl"), OutOf(Argv("which", "Data/x.esp", "--out", @"gui\which.jsonl")),
            "which: the same folder its own rule chose");
        var abs = Path.Combine(ws.Root, "decisions", "cmp.json");
        Assert.Equal(abs, OutOf(Argv("patches", "compare", "--out", abs)), "an absolute path under the list: as given");
        // a command that takes no list and a relative --out: refused, there is nowhere safe to put it
        var none = new RunContext();
        string Refused(RunContext c, params string[] a)
        {
            try { CommandPolicy.Build(a, c); return "ran"; }
            catch (BridgeError e) { return e.Code; }
        }
        Assert.Equal("refused", Refused(ctx, "patches", "facts", "--out", @"..\x.json"), "climbing: still refused");
        Assert.True(Refused(none, "patches", "facts", "--out", "x.json") is "refused" or "no-workspace", "no list: refused");
    }
}
