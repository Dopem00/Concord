using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane mcpserver020 (review C33): the window's write gate reads the subcommand the way every CLI parser does,
/// and a failed `capabilities --json` is not kept until the window restarts.</summary>
public static class McpServer020HostTests
{
    /// <summary>The table over every command with reading subcommands: a read is a read only when its subcommand is the
    /// word right after the command (the CLI reads that word as the subcommand: McpServer020Tests on the CLI side); with an
    /// option first, an option's value could be taken for the subcommand (installs --records show join runs join), so the
    /// window asks for a token.</summary>
    [Test]
    public static void ReadsOnlyWhenTheSubcommandComesFirst()
    {
        var cases = 0;
        foreach (var (cmd, reads) in CommandPolicy.ReadSubs)
            foreach (var r in reads)
            {
                Assert.Equal(r, CommandPolicy.Verb([cmd, r, "--json"]), $"{cmd} {r}: the verb");
                Assert.False(CommandPolicy.NeedsToken([cmd, r]), $"{cmd} {r} is a read");
                Assert.False(CommandPolicy.NeedsToken([cmd, r, "--json"]), $"{cmd} {r} --json is a read");
                Assert.True(CommandPolicy.Verb([cmd, "--records", r]) == null, $"{cmd} --records {r}: no verb the window can be sure of");
                Assert.True(CommandPolicy.NeedsToken([cmd, "--records", r, "join"]), $"{cmd} --records {r} join: the CLI may run join");
                Assert.True(CommandPolicy.NeedsToken([cmd, "--limit", "5", r]), $"{cmd} --limit 5 {r}");
                Assert.True(CommandPolicy.NeedsToken([cmd, "--json", r]), $"{cmd} --json {r}: on the safe side");
                cases += 4;
            }
        Assert.True(cases > 60, $"the table covers every read subcommand ({cases})");
        Assert.True(CommandPolicy.NeedsToken(["installs", "--records", "show", "join"]), "the review's case: installs join behind an option value");
        Assert.True(CommandPolicy.NeedsToken(["catalog", "--limit", "status", "refresh"]), "catalog refresh behind an option value");
        Assert.False(CommandPolicy.NeedsToken(["tools", "--json"]), "tools --json still lists them (the window's own call)");
        Assert.False(CommandPolicy.NeedsToken(["tools", "install", @"C:\h.zip", "--dry-run"]), "a dry-run install is still a read");
        Assert.True(CommandPolicy.NeedsToken(["tools", "--name", "install", "remove", "x", "--dry-run"]), "a dry run behind an option is not trusted");
        Assert.True(CommandPolicy.NeedsToken(["saves", "--out", "x", "clean", "Save 1"]), "saves clean anywhere is a write");
    }

    [Test]
    public static async Task AFailedCapabilitiesAskIsNotKept()
    {
        var cli = new ConcordCli(new ConcordRunner(Fake.Exe));
        Environment.SetEnvironmentVariable(Fake.ModeVar, "echo");
        Environment.SetEnvironmentVariable(Fake.CapsVar, null);
        Assert.Equal(0, (await cli.CapabilitiesAsync()).Count, "the first ask fails: none");
        Environment.SetEnvironmentVariable(Fake.CapsVar, "instances-check,init-no-default");
        try
        {
            Assert.True((await cli.CapabilitiesAsync()).Contains(Capability.InitNoDefault), "the same window asks again and gets them");
            Environment.SetEnvironmentVariable(Fake.CapsVar, null);
            Assert.True((await cli.CapabilitiesAsync()).Contains(Capability.InitNoDefault), "a good answer is kept");
        }
        finally { Environment.SetEnvironmentVariable(Fake.CapsVar, null); }
    }
}
