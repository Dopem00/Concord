using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane wham021 (0.2.0): the window runs the two Nexus lookups built into Concord (concord nexus find-file /
/// dependents, WHAM's method by Cecell) as reads behind the Internet switch, beside a check, never WHAM's own program.</summary>
public static class NexusLookupHostTests
{
    private static RunContext Ctx(bool online, params string[] caps) => new()
    {
        Workspace = WorkspaceChoice.For(@"C:\MO2", "Main"), Online = online,
        Capabilities = new HashSet<string>(caps.Length > 0 ? caps : [Capability.Offline, Capability.NexusLookup]),
    };

    private static string Code(Action a)
    {
        try { a(); return ""; }
        catch (BridgeError e) { return e.Code; }
    }

    [Test]
    public static void A_lookup_is_a_read_behind_the_internet_switch()
    {
        string[] find = ["nexus", "find-file", "Northern Roads - JKs Windhelm Outskirts patch.esp"];
        string[] deps = ["nexus", "dependents", "12604"];
        Assert.False(CommandPolicy.NeedsToken(find), "find-file needs no confirm: it writes only its own answer file");
        Assert.False(CommandPolicy.NeedsToken(deps), "dependents neither");
        Assert.True(CommandPolicy.IsNexusLookup(find) && CommandPolicy.IsNexusLookup(deps), "both are lookups");
        Assert.False(CommandPolicy.IsNexusLookup(["nexus"]) || CommandPolicy.IsNexusLookup(["nexus", "--refresh"]), "the Nexus facts run is not");
        Assert.Equal(RunQueue.None, CommandPolicy.QueueOf(find), "it runs beside a check, not behind it");
        Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(["nexus"]), "the facts run still waits its turn");
        // Never / Ask without "Allow this time": --offline and CONCORD_OFFLINE, so the CLI shows the saved answer
        var (argv, env) = CommandPolicy.Build(find, Ctx(online: false));
        Assert.True(argv.Contains("--offline"), "offline: --offline");
        Assert.Equal("1", env["CONCORD_OFFLINE"], "and CONCORD_OFFLINE=1");
        Assert.True(argv.Contains("--workspace"), "saved in the list's workspace");
        (argv, env) = CommandPolicy.Build(deps, Ctx(online: true));
        Assert.False(argv.Contains("--offline"), "Allow: no --offline");
        Assert.Equal(null, env["CONCORD_OFFLINE"], "and no CONCORD_OFFLINE");
    }

    [Test]
    public static void The_window_never_runs_whams_program_or_an_old_cli()
    {
        foreach (var opt in new[] { "--use-wham-exe", "--tool", "--state", "--timeout" })
            Assert.Equal("refused", Code(() => CommandPolicy.Build(["nexus", "dependents", "12604", opt, "x"], Ctx(online: true))), opt + " is refused");
        Assert.Equal("cli-too-old", Code(() => CommandPolicy.Build(["nexus", "find-file", "A.esp"], Ctx(true, Capability.Offline))),
            "a concord.exe without nexus-lookup would run the facts run instead");
        Assert.Equal("", Code(() => CommandPolicy.Build(["nexus", "find-file", "A.esp"], Ctx(online: true))), "with the capability it runs");
    }
}
