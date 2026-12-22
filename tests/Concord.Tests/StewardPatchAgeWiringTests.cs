namespace Concord.Tests;

/// <summary>stewardpatchage1221 WIRING: concord patches age | review in the command table (routed before the workspace is
/// opened), its help, and no workspace lock.</summary>
public static class StewardPatchAgeWiringTests
{
    [Test]
    public static void PatchesAgeIsRoutedWithHelpAndNoWorkspaceLock()
    {
        Assert.True(Concord.Cli.Program.Commands.ContainsKey("patches"), "patches in the command table");
        Assert.False(Concord.Cli.Program.Writes(["patches", "age", "--facts", "f.json"]), "reads the catalogue and the facts only");
        var before = Console.Out;
        var o = new StringWriter();
        Console.SetOut(o);
        try { Concord.Cli.Program.Dispatch(["help", "patches"]); }
        finally { Console.SetOut(before); }
        Assert.Contains("patches age --facts FILE", o.ToString(), "help patches shows its lines");
        Assert.Contains("from SkySteward by Piranha91", o.ToString(), "credit in the help");
        // no workspace anywhere: the age verb answers by itself (a refusal naming its own options), never "no workspace"
        var err = Console.Error;
        var e = new StringWriter();
        Console.SetError(e);
        int code;
        try { code = Concord.Cli.Program.Dispatch(["patches", "age", "--workspace", Path.Combine(Path.GetTempPath(), "no-such-ws-" + Guid.NewGuid())]); }
        finally { Console.SetError(err); }
        Assert.Equal(2, code, "refused by patch age itself");
        Assert.Contains("--facts FILE", e.ToString(), "its own sentence");
    }
}
