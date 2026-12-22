using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane guifold1221 on the full version: Grok p356's notes on the SkySteward cards.</summary>
public static class GuiFoldFullTests
{
    /// <summary>Grok p356 (1): a check needs no token, so its --out could name a new .json anywhere the user can write.
    /// The host takes an absolute --out only under this list's state\ or decisions\, and a relative one without ".." or
    /// a drive; a write's --out is the confirm dialog's business, as before.</summary>
    [Test]
    public static void A_checks_out_stays_in_the_lists_own_folders()
    {
        var ws = WorkspaceChoice.For(@"C:\MO2", "Main");
        var ctx = new RunContext { Workspace = ws };
        string Run(params string[] a) => string.Join("|", CommandPolicy.Build(a, ctx).Argv);
        Assert.True(Run("patches", "facts", "--out", Path.Combine(ws.Root, "state", "patches", "age", "facts-20261221-090000.json")).Contains("--workspace"), "under state\\: runs");
        Assert.True(Run("patches", "compare", "--out", Path.Combine(ws.Root, "decisions", "cmp.json")).Length > 0, "under decisions\\: runs");
        Assert.True(Run("which", "Data/x.esp", "--out", @"gui\which.jsonl").Length > 0, "a relative name (which puts it in state\\): runs");
        string Refused(params string[] a)
        {
            try { CommandPolicy.Build(a, ctx); return "ran"; }
            catch (BridgeError e) { return e.Code; }
        }
        Assert.Equal("refused", Refused("patches", "facts", "--out", @"C:\Users\you\Desktop\x.json"), "outside the list: refused");
        Assert.Equal("refused", Refused("patches", "age", "--out=" + Path.Combine(ws.Root, "x.json")), "the list's root itself: refused");
        Assert.Equal("refused", Refused("patches", "facts", "--out", @"..\..\x.json"), "a relative path that climbs: refused");
        Assert.Equal("refused", Refused("patches", "facts", "--out", Path.Combine(ws.Root, "state", "..", "x.json")), "climbing out of state\\: refused");
        Assert.Equal("ran", Refused("patches", "review", "--out", @"C:\elsewhere\x.json"), "a write's --out goes through its confirm dialog (not refused here)");
    }
}
