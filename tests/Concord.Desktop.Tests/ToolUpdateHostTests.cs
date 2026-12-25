using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>What the window may do with tools newer | update | back (0.2.4).</summary>
public static class ToolUpdateHostTests
{
    private static readonly string[] Newer = ["tools", "newer", "--json"], Update = ["tools", "update", "housecarl", "--json"], Back = ["tools", "back", "housecarl", "--json"];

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
    public static void Only_a_yes_in_the_window_looks_for_newer_versions()
    {
        var (argv, env) = CommandPolicy.Build(Newer, Ctx(false, Capability.ToolsUpdate));
        Assert.False(argv.Contains("--online"), "Never or Not now: no --online");
        Assert.Equal("1", env["CONCORD_OFFLINE"], "and CONCORD_OFFLINE=1");
        (argv, env) = CommandPolicy.Build(Newer, Ctx(true, Capability.ToolsUpdate));
        Assert.True(argv.Contains("--online"), "a yes: --online");
        Assert.Equal(null, env["CONCORD_OFFLINE"], "and no CONCORD_OFFLINE");
        foreach (var args in new[] { Newer, Update, Back })
            Assert.Equal("refused", Code(() => CommandPolicy.Build([.. args, "--online"], Ctx(false, Capability.ToolsUpdate))), args[1] + ": the page cannot say yes for the user");
    }

    [Test]
    public static void Update_never_has_a_way_round_Internet_Never()
    {
        var (_, env) = CommandPolicy.Build(Update, Ctx(false, Capability.ToolsUpdate));
        Assert.Equal("1", env["CONCORD_OFFLINE"], "Never: the command line is told");
        (_, env) = CommandPolicy.Build(Update, Ctx(true, Capability.ToolsUpdate));
        Assert.Equal(null, env["CONCORD_OFFLINE"], "after the press");
    }

    [Test]
    public static void Looking_is_a_read_and_changing_is_not()
    {
        Assert.False(CommandPolicy.NeedsToken(Newer), "newer");
        Assert.False(CommandPolicy.NeedsToken([.. Update, "--dry-run"]), "update --dry-run");
        Assert.False(CommandPolicy.NeedsToken([.. Back, "--dry-run"]), "back --dry-run");
        Assert.True(CommandPolicy.NeedsToken(Update), "update");
        Assert.True(CommandPolicy.NeedsToken(Back), "back");
    }

    [Test]
    public static void Stop_waits_longer_while_a_helper_program_is_changed_over()
    {
        var usual = TimeSpan.FromSeconds(10);
        foreach (var args in new[] { Update, Back })
            Assert.Equal(TimeSpan.FromMinutes(2), BridgeHost.Grace(CommandPolicy.Build(args, Ctx(true, Capability.ToolsUpdate)).Argv, usual), args[1]);
        Assert.Equal(usual, BridgeHost.Grace(CommandPolicy.Build(Newer, Ctx(true, Capability.ToolsUpdate)).Argv, usual), "looking is not a change");
    }

    [Test]
    public static void An_older_concord_exe_says_so()
    {
        foreach (var args in new[] { Newer, Update, Back })
            Assert.Equal("cli-too-old", Code(() => CommandPolicy.Build(args, Ctx(true))), args[1]);
    }
}
