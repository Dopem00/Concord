using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane nexus1 (0.2.3): the Find patches page runs concord patches find as a read. The yes to asking Nexus comes
/// from the Internet question alone: the window adds --online, a page cannot.</summary>
public static class FindPatchesHostTests
{
    private static readonly string[] Find = ["patches", "find", "Snowy Paths", "Frost Armour"];

    private static RunContext Ctx(bool online, params string[] caps) => new()
    {
        Workspace = WorkspaceChoice.For(@"C:\MO2", "Main"), Online = online, Capabilities = new HashSet<string>(caps),
    };

    private static string Code(Action a)
    {
        try { a(); return ""; }
        catch (BridgeError e) { return e.Code; }
    }

    [Test]
    public static void Only_a_yes_in_the_window_asks_nexus()
    {
        Assert.False(CommandPolicy.NeedsToken(Find), "it writes only its own answer file");
        var (argv, env) = CommandPolicy.Build(Find, Ctx(false, Capability.FindPatches));
        Assert.False(argv.Contains("--online"), "Never or Not now: no --online");
        Assert.Equal("1", env["CONCORD_OFFLINE"], "and CONCORD_OFFLINE=1");
        (argv, env) = CommandPolicy.Build(Find, Ctx(true, Capability.FindPatches));
        Assert.True(argv.Contains("--online"), "a yes: --online");
        Assert.Equal(null, env["CONCORD_OFFLINE"], "and no CONCORD_OFFLINE");
        (argv, _) = CommandPolicy.Build(["patches", "local"], Ctx(true, Capability.FindPatches));
        Assert.False(argv.Contains("--online"), "the other patch reads ask nobody");
    }

    [Test]
    public static void A_page_cannot_say_yes_for_the_user()
    {
        foreach (var opt in new[] { "--online", "--online=1", "--offline", "--out" })
            Assert.Equal("refused", Code(() => CommandPolicy.Build([.. Find, opt], Ctx(false, Capability.FindPatches))), opt + " is refused");
        Assert.Equal("", Code(() => CommandPolicy.Build([.. Find, "--refresh"], Ctx(true, Capability.FindPatches))), "ask again is fine");
        Assert.Equal("cli-too-old", Code(() => CommandPolicy.Build(Find, Ctx(true))), "an older concord.exe does not know it");
        Assert.True(CommandPolicy.NeedsToken(["patches", "hand", "1", "2"]), "handing a file over is no read");
    }
}
