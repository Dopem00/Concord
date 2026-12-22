using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>What the host adds to each command line and environment, and which commands need a confirm token
/// (DESIGN 8 runner + Internet switch, MVP_PLAN test 2, test 15).</summary>
public static class PolicyTests
{
    private static readonly WorkspaceChoice Ws = WorkspaceChoice.For(@"C:\MO2 Inst", "Main ä");

    private static RunContext Ctx(bool online = false, params string[] caps) => new()
    {
        Workspace = Ws, Online = online, Capabilities = caps.ToHashSet(), InheritedEnv = _ => null,
    };

    [Test]
    public static void WorkspaceOnEveryWorkspaceCommand()
    {
        foreach (var cmd in new[] { "status", "crashes", "saves", "dlls", "which", "setup", "hotkeys", "loot" })
        {
            var (argv, _) = CommandPolicy.Build([cmd], Ctx());
            Assert.Equal($"{cmd}|--workspace|{Ws.Root}", string.Join("|", argv.Take(3)), cmd);
        }
        Assert.Equal(@"C:\MO2 Inst\Concord\Main ä", Ws.Root, "Concord's default place, passed explicitly");
        Assert.Equal("help", string.Join("|", CommandPolicy.Build(["help"], Ctx()).Argv), "help takes no workspace");
        Assert.Equal("instances|--check|X|--json", string.Join("|", CommandPolicy.Build(["instances", "--check", "X", "--json"], new RunContext()).Argv), "instances runs before any workspace");
        Assert.Equal("no-workspace", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["status"], new RunContext()), "no list yet").Code, "code");
    }

    /// <summary>The full version's commands (lanes C, D, E): reads run without a token, writes only from their dialog; perf
    /// takes no workspace; a dry run of an install or an import is a read.</summary>
    [Test]
    public static void FullVersionCommands()
    {
        foreach (var read in new[] { new[] { "perf", "status", "--json" }, ["perf", "explain"], ["devbench", "status", "--json"], ["decide", "show", "--json"],
                     ["session", "--list", "--json"], ["tools", "--json"], ["tools", "install", @"C:\Downloads\h.zip", "--name", "housecarl", "--dry-run", "--json"],
                     ["ledger", "import", "--mo2", "--dry-run"], ["pin", "check"], ["redo", "check"], ["which", "--conflicts"], ["hotkeys"],
                     ["connect", "codex", "--part", "server", "--dry-run", "--json"] })
            Assert.False(CommandPolicy.NeedsToken(read), string.Join(" ", read) + " is a read");
        foreach (var write in new[] { new[] { "perf", "on" }, ["perf", "off"], ["perf", "ab", "--log", "x", "--arm", "A"], ["perf", "watch"], ["devbench", "run", "t1", "--json"],
                     ["tools", "install", @"C:\Downloads\h.zip", "--name", "housecarl", "--json"], ["tools", "remove", "housecarl"], ["ledger", "import", "--mo2"],
                     ["update", "accept", "--why", "ok"], ["connect", "codex", "--part", "server", "--yes", "--json"], ["decide", "auto"] })
            Assert.True(CommandPolicy.NeedsToken(write), string.Join(" ", write) + " needs the dialog's token");
        Assert.Equal("perf|status|--json", string.Join("|", CommandPolicy.Build(["perf", "status", "--json"], new RunContext()).Argv), "perf needs no list");
        var (run, _) = CommandPolicy.Build(["devbench", "run", "t1", "--json"], Ctx(false, Capability.ProgressJsonl));
        Assert.Equal("jsonl", run.SkipWhile(a => a != "--progress").Skip(1).FirstOrDefault(), "a test run reports its steps");
        var (st, _) = CommandPolicy.Build(["devbench", "status", "--json"], Ctx(false, Capability.ProgressJsonl));
        Assert.False(st.Contains("--progress"), "status is short");
    }

    [Test]
    public static void StewardCardCommands()
    {
        foreach (var read in new[] { new[] { "patches", "local" }, ["patches", "pool"], ["patches", "fomod"], ["patches", "facts", "--out", @"C:\ws\state\patches\age\f.json"],
                     ["patches", "age", "--facts", "f.json", "--out", "a.json"], ["patches", "compare", "--current", "s.json"], ["catalog", "status", "--format", "json"],
                     ["catalog", "search", "Armor", "--format", "json"], ["catalog", "history", "9200", "--format", "json"], ["installs", "show", "--json"], ["installs", "gaps"] })
            Assert.False(CommandPolicy.NeedsToken(read), string.Join(" ", read) + " is a read");
        foreach (var write in new[] { new[] { "catalog", "refresh", "stale" }, ["catalog", "add", "9200"], ["catalog", "page", "9200"], ["catalog", "import", "x.json"],
                     ["patches", "review", "--snapshot", "s.json"], ["patches", "track", "--patch", "P.esp"], ["patches", "candidates", "mark", "c.json"],
                     ["patches", "capture", "--patch", "P.esp"], ["installs", "join"], ["installs", "import-ric", "--ric-dir", "x"], ["author", "verify"] })
            Assert.True(CommandPolicy.NeedsToken(write), string.Join(" ", write) + " needs the dialog's token");
        var (_, env) = CommandPolicy.Build(["catalog", "refresh", "stale"], Ctx(online: false));
        Assert.Equal("1", env["CONCORD_OFFLINE"], "a refresh with the Internet switch off runs offline");
    }

    [Test]
    public static void InitNeverMovesTheCliDefault()
    {
        var e = Assert.Throws<BridgeError>(() => CommandPolicy.Build(["init"], Ctx()), "init on a concord.exe without --no-default");
        Assert.Equal("cli-too-old", e.Code, "refused, not run without --no-default");
        var (argv, _) = CommandPolicy.Build(["init"], Ctx(false, Capability.InitNoDefault));
        Assert.Equal($"init|--workspace|{Ws.Root}|--instance|{Ws.Instance}|--profile|{Ws.Profile}|--no-default", string.Join("|", argv), "M18 command line");
        // the setup step on a concord.exe that has it: the list becomes the default only when there is none (Grok p402 (a))
        (argv, _) = CommandPolicy.Build(["init"], Ctx(false, Capability.InitNoDefault, Capability.InitDefaultIfNone));
        Assert.Equal($"init|--workspace|{Ws.Root}|--instance|{Ws.Instance}|--profile|{Ws.Profile}|--default-if-none", string.Join("|", argv), "setup command line");
        // no other command takes it, and a page cannot ask for it
        Assert.False(CommandPolicy.Build(["status"], Ctx(false, Capability.InitNoDefault, Capability.InitDefaultIfNone)).Argv.Contains("--default-if-none"), "status leaves it out");
    }

    [Test]
    public static void HostOptionsAreTheHosts()
    {
        foreach (var opt in new[] { "--workspace", "--instance", "--profile", "--no-default", "--default-if-none", "--resaver", "--workspace=x" })
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["status", opt, "x"], Ctx()), opt).Code, opt);
        Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["mcp"], Ctx()), "mcp").Code, "the MCP server is not a window command");
    }

    [Test]
    public static void InternetSwitch()
    {
        var (argv, env) = CommandPolicy.Build(["updates", "plan"], Ctx(online: false));
        Assert.True(argv.Contains("--offline"), "updates plan --offline when Never / Not now");
        Assert.Equal("1", env["CONCORD_OFFLINE"], "CONCORD_OFFLINE=1 for every child when offline");
        (argv, env) = CommandPolicy.Build(["updates", "plan"], Ctx(online: true));
        Assert.False(argv.Contains("--offline"), "online: as the CLI does");
        Assert.True(env.ContainsKey("CONCORD_OFFLINE") && env["CONCORD_OFFLINE"] == null, "online: an inherited CONCORD_OFFLINE is removed");
        Assert.Equal("cli-too-old", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["extract"], Ctx(online: false)), "extract offline before M17").Code,
            "extract is refused offline until the CLI can keep it offline");
        (argv, _) = CommandPolicy.Build(["extract"], Ctx(false, Capability.Offline));
        Assert.True(argv.Contains("--offline"), "extract --offline with M17");
        (argv, _) = CommandPolicy.Build(["extract"], Ctx(true));
        Assert.False(argv.Contains("--offline"), "Allow: extract asks Nexus as the CLI does");
        (argv, env) = CommandPolicy.Build(["crashes"], Ctx(online: false));
        Assert.Equal("1", env["CONCORD_OFFLINE"], "every child, not only the Nexus ones");
    }

    [Test]
    public static void ToolsAndHouseCarlEnvironment()
    {
        var ctx = new RunContext { Workspace = Ws, HouseCarl = @"D:\hc\server\housecarl-mcp.exe", ReSaver = @"D:\ReSaver++", InheritedEnv = _ => null };
        var (argv, env) = CommandPolicy.Build(["saves"], ctx);
        Assert.Equal(@"--resaver|D:\ReSaver++", string.Join("|", argv.Skip(3)), "--resaver on saves");
        Assert.Equal(@"D:\hc\server\housecarl-mcp.exe", env["CONCORD_HOUSECARL"], "CONCORD_HOUSECARL");
        Assert.Equal(Ws.Instance, env["HouseCarl__Mo2InstanceDir"], "houseCARL told this list's MO2 when unset");
        Assert.True(env.ContainsKey("CONCORD_WORKSPACE") && env["CONCORD_WORKSPACE"] == null, "an inherited CONCORD_WORKSPACE is removed");
        (argv, _) = CommandPolicy.Build(["crashes"], ctx);
        Assert.False(argv.Contains("--resaver"), "--resaver only on saves");
        var set = new RunContext { Workspace = Ws, InheritedEnv = n => n == "HouseCarl__Mo2InstanceDir" ? @"E:\Theirs" : null };
        Assert.False(CommandPolicy.Build(["records"], set).Env.ContainsKey("HouseCarl__Mo2InstanceDir"), "a value the user set stays theirs");
        var empty = new RunContext { Workspace = Ws, InheritedEnv = n => n == "HouseCarl__Mo2InstanceDir" ? "" : null };
        Assert.Equal(Ws.Instance, CommandPolicy.Build(["records"], empty).Env["HouseCarl__Mo2InstanceDir"], "empty counts as unset (Grok r4)");
        (argv, _) = CommandPolicy.Build(["records"], new RunContext { Workspace = Ws, Capabilities = new HashSet<string> { Capability.ProgressJsonl }, InheritedEnv = _ => null });
        Assert.Equal("--progress|jsonl", string.Join("|", argv.Skip(3)), "M3 progress on long steps when the CLI has it");
        // progress020: every step the window runs reports its counts and lines as JSON (they had no count and no fresh line)
        var jsonl = new RunContext { Workspace = Ws, Capabilities = new HashSet<string> { Capability.ProgressJsonl, Capability.Offline }, InheritedEnv = _ => null };
        foreach (var step in new[] { new[] { "deps" }, ["loot"], ["nexus"], ["crashes"], ["dlls"], ["cosave"], ["which", "--conflicts"], ["test", "export"] })
            Assert.True(string.Join("|", CommandPolicy.Build(step, jsonl).Argv).Contains("--progress|jsonl"), $"{string.Join(" ", step)}: jsonl progress");
    }

    [Test]
    public static void WhichCommandsNeedAToken()
    {
        string[][] checks =
        [
            ["status"], ["extract"], ["records"], ["hccheck"], ["crashes"], ["saves"], ["saves", "Save 12"], ["dlls"], ["which", "a.nif"],
            ["updates", "plan"], ["ledger"], ["ledger", "show"], ["ignore"], ["setup", "--json"], ["init"], ["instances", "--check", "x"],
            ["connect", "codex", "--part", "server", "--dry-run"], ["connect", "cursor", "--print"], ["tools", "--json"], ["update", "status"],
            ["skyrimnet", "audit"], ["help"],
        ];
        foreach (var c in checks) Assert.False(CommandPolicy.NeedsToken(c), "check: " + string.Join(" ", c));
        string[][] writes =
        [
            ["saves", "clean", "Save 12"], ["saves", "--yes", "clean"], ["crashes", "verdict", "3", "fixed"], ["ledger", "record"], ["ledger", "import"],
            ["ignore", "add", "Mod"], ["connect", "claude-code", "--part", "server"], ["tools", "install", "housecarl", "a.zip"], ["tools", "set", "x", "y"],
            ["updates"], ["updates", "apply"], ["deliver", "install"], ["settings", "set"], ["mo2", "begin"], ["deploy"], ["unknown-new-command"], [],
        ];
        foreach (var w in writes) Assert.True(CommandPolicy.NeedsToken(w), "write: " + string.Join(" ", w));
    }
}
