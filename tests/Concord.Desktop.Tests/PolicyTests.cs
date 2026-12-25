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
                     ["session", "--list", "--json"], ["tools", "--json"], ["tools", "install", @"C:\Downloads\h.zip", "--name", "housecarl", "--dry-run", "--json"], ["tools", "get", "housecarl", "--dry-run", "--json"],
                     ["ledger", "import", "--mo2", "--dry-run"], ["pin", "check"], ["redo", "check"], ["which", "--conflicts"], ["hotkeys"],
                     ["connect", "codex", "--part", "server", "--dry-run", "--json"],
                     // redo apply / undo without --yes: the preview and the list (lane w021-redo)
                     ["redo", "apply", "--dry-run", "--json"], ["redo", "apply"], ["redo", "undo"], ["redo", "undo", "20261222-1000-ab12"] })
            Assert.False(CommandPolicy.NeedsToken(read), string.Join(" ", read) + " is a read");
        foreach (var write in new[] { new[] { "perf", "on" }, ["perf", "off"], ["perf", "ab", "--log", "x", "--arm", "A"], ["perf", "watch"], ["devbench", "run", "t1", "--json"],
                     ["tools", "install", @"C:\Downloads\h.zip", "--name", "housecarl", "--json"], ["tools", "get", "housecarl", "--json"], ["tools", "remove", "housecarl"], ["ledger", "import", "--mo2"],
                     ["update", "accept", "--why", "ok"], ["connect", "codex", "--part", "server", "--yes", "--json"], ["decide", "auto"],
                     ["redo", "apply", "--yes"], ["redo", "undo", "20261222-1000-ab12", "--yes"], ["redo", "add", "--mod", "M", "--file", "f.ini", "--change", "x=1"] })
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
        Assert.Equal("line", env["CONCORD_JSON"], "every child: a JSON answer comes on one line (24 Dec: 256,645 lines for one answer)");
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

    /// <summary>Review M9: the CLI reads --APPLY and --apply=x as --apply, so the window asks for them too.</summary>
    [Test]
    public static void ApplyInCapitalsNeedsATokenToo()
    {
        foreach (var line in new[] { new[] { "mo2", "set", "--mod", "M", "--off" }, ["mo2", "undo", "20261222-120000-a1b2"], ["fixit", "links"], ["fixit", "undo", "20261222-120000-a1b2"], ["fixit"] })
        {
            Assert.False(CommandPolicy.NeedsToken(line), "preview: " + string.Join(" ", line));
            foreach (var apply in new[] { "--apply", "--APPLY", "--Apply=yes" })
                Assert.True(CommandPolicy.NeedsToken([.. line, apply]), $"{string.Join(" ", line)} {apply}");
        }
    }

    /// <summary>The Wave 1-2 cards (lane concord_desktop_wave2_ui): since-good, the ESLifier slots, the dark-face and ITM
    /// previews are reads; mark-good, darkface apply / undo and itm undo only with the dialog's token.</summary>
    [Test]
    public static void Wave2CardCommands()
    {
        string[][] reads =
        [
            ["ledger", "since-good"], ["ledger", "since-good", "--json"], ["ledger", "since-good", "--since", "good", "--json"], ["ledger", "since-good", "--since=2026-12-20 09:00"],
            ["eslifier", "slots"], ["eslifier", "slots", "--no-save"], ["eslifier", "slots", "--save", "Save 212 - Lydia", "--no-dlls"], ["eslifier", "find"], ["eslifier", "check"],
            ["eslifier", "check", "--json"], ["itm", "status"], ["itm", "status", "--json"], ["itm", "check", "--json"], ["itm", "plan", "Snowy Paths.esp"],
            ["darkface", "status", "--json"], ["darkface", "status", "--all", "--json"], ["darkface", "explain", "SP_Innkeeper", "--json"], ["darkface", "explain", "Snowy Paths.esp|000801"],
            ["darkface", "plan", "--json"], ["darkface", "plan", "--mod", "Concord - FaceGen Fixes", "--json"],
            ["symptom", "list", "--json"], ["symptom", "npc-no-attack", "--json"],
        ];
        foreach (var r in reads)
        {
            Assert.False(CommandPolicy.NeedsToken(r), "read: " + string.Join(" ", r));
            var (argv, _) = CommandPolicy.Build(r, Ctx());
            Assert.Equal(string.Join("|", r) + $"|--workspace|{Ws.Root}", string.Join("|", argv), "runs as given, on this list: " + string.Join(" ", r));
        }
        string[][] writes =
        [
            ["ledger", "mark-good"], ["ledger", "mark-good", "--note", "before the ENB swap"], ["darkface", "apply"], ["darkface", "apply", "--mod", "Concord - FaceGen Fixes"],
            ["darkface", "undo"], ["itm", "undo", "Snowy Paths.esp"],
        ];
        foreach (var w in writes)
        {
            Assert.True(CommandPolicy.NeedsToken(w), "write: " + string.Join(" ", w));
            Assert.Equal(w[0], CommandPolicy.Build(w, Ctx()).Argv[0], "the window runs it (with the token): " + string.Join(" ", w));
        }
        // a read word in the note never turns mark-good into a read
        Assert.True(CommandPolicy.NeedsToken(["ledger", "mark-good", "--note", "since-good"]), "mark-good stays a write whatever its note says");
        Assert.True(CommandPolicy.NeedsToken(["darkface"]), "darkface without a subcommand counts as a write (the safe side)");
        // ledger's other commands keep their rules
        Assert.False(CommandPolicy.NeedsToken(["ledger", "show"]), "ledger show is still a read");
        Assert.True(CommandPolicy.NeedsToken(["ledger", "record", "--kind", "setting", "--what", "x"]), "ledger record is still a write");
        Assert.Equal("ledger|show", string.Join("|", CommandPolicy.Build(["ledger", "show"], Ctx()).Argv.Take(2)), "ledger show is not shaped");
    }

    /// <summary>The Wave 1-2 commands run word for word as the cards send them: another subcommand, an unknown option, a
    /// path the host has not checked or a plugin name with a folder in it is refused before anything starts.</summary>
    [Test]
    public static void Wave2CardCommandsRefuseOtherShapes()
    {
        string[][] refused =
        [
            // subcommands the window has no card for
            // (itm apply PLUGIN and eslifier open --launch are the window's since lane w021-winwrite: WinWriteHostTests)
            ["eslifier", "open", "--launch", "x"], ["eslifier", "open", "--eslifier", @"C:\x"], ["itm", "apply", @"..\Snowy Paths.esp"], ["itm", "apply", "A.esp", "--xedit", @"C:\evil.exe"],
            ["itm", "apply", "A.esp", "--timeout", "5"], ["itm"], ["eslifier"], ["darkface"], ["darkface", "delete"],
            // paths and options the host has not checked
            ["ledger", "since-good", "--dir", @"C:\Elsewhere"], ["ledger", "since-good", "--my-games", @"D:\Games"], ["ledger", "since-good", "--since", @"..\..\x"],
            ["ledger", "since-good", "--since"], ["ledger", "since-good", "extra"], ["ledger", "mark-good", "--source", "lead"], ["ledger", "mark-good", "--note", "a\nb"],
            ["eslifier", "check", "--eslifier", @"C:\Tools\ESLifier"], ["eslifier", "check", "--output", @"C:\Out"], ["eslifier", "slots", "--my-games", @"C:\x"],
            ["eslifier", "slots", "--save", @"..\..\Windows\x"], ["eslifier", "slots", "--save", "C:x"], ["eslifier", "find", "--launch"],
            ["itm", "plan", "Snowy Paths.esp", "--xedit", @"C:\evil.exe"], ["itm", "plan", @"..\Snowy Paths.esp"], ["itm", "plan", @"C:\mods\Snowy Paths.esp"],
            ["itm", "plan", "readme.txt"], ["itm", "plan"], ["itm", "undo", "A.esp", "B.esp"], ["itm", "undo", "Snowy Paths.esp", "--timeout", "5"],
            ["darkface", "plan", "--mod", @"..\Skyrim"], ["darkface", "apply", "--mod", @"C:\mods\x"], ["darkface", "apply", "--mod", ".."], ["darkface", "apply", "--yes"],
            ["darkface", "explain"], ["darkface", "explain", @"..\x"], ["darkface", "undo", "--all"], ["darkface", "status", "--all=1"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
        // the host's own options are still the host's
        Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["ledger", "since-good", "--workspace", "x"], Ctx()), "--workspace").Code, "--workspace");
    }

    /// <summary>ledger repair appends correcting entries: a write that needs the dialog's token; only --dry-run (the preview
    /// into state\ledger-repair.md) is a read (lane concord_desktop_wave3_ui; it used to count as a check).</summary>
    [Test]
    public static void LedgerRepairIsAWriteUnlessDryRun()
    {
        string[][] writes =
        [
            ["ledger", "repair"], ["ledger", "repair", "--notes", @"C:\notes\a.md"], ["ledger", "repair", "--notes", "a.md;b.md", "--year", "2026"],
            ["ledger", "--notes", "a.md", "repair"], ["ledger", "repair", "--dry-run=no"],
        ];
        foreach (var w in writes) Assert.True(CommandPolicy.NeedsToken(w), "write: " + string.Join(" ", w));
        string[][] reads =
        [
            ["ledger", "repair", "--dry-run"], ["ledger", "repair", "--notes", @"C:\notes\a.md", "--dry-run"], ["ledger", "repair", "--dry-run", "--notes", "a.md", "--year", "2026"],
        ];
        foreach (var r in reads)
        {
            Assert.False(CommandPolicy.NeedsToken(r), "read: " + string.Join(" ", r));
            Assert.Equal(string.Join("|", r) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(r, Ctx()).Argv), "runs as given: " + string.Join(" ", r));
        }
        // the other ledger rules stay as they were
        Assert.False(CommandPolicy.NeedsToken(["ledger", "show"]), "ledger show is a read");
        Assert.False(CommandPolicy.NeedsToken(["ledger", "import", "--mo2", "--dry-run"]), "an import preview is a read");
        Assert.True(CommandPolicy.NeedsToken(["ledger", "import", "--mo2"]), "an import is a write");
        Assert.True(CommandPolicy.NeedsToken(["ledger", "record", "--dry-run"]), "--dry-run turns only import and repair into a preview");
        Assert.True(CommandPolicy.NeedsToken(["ledger", "show", "repair"]), "a write word anywhere among ledger's words: the safe side");
    }

    /// <summary>The Navmesh page's commands (lane concord_desktop_wave3_ui): the doctor, the score, the report, the bake
    /// pre-flight, the preferred-path plan and the NAVI check are reads; the NAVI patch (a new plugin at --out) never runs
    /// from the window; an unknown navmesh action counts as a write.</summary>
    [Test]
    public static void NavmeshCommands()
    {
        string[][] reads =
        [
            ["navmesh"], ["navmesh", "check"], ["navmesh", "check", "--json"], ["navmesh", "show"], ["navmesh", "show", "--json"], ["navmesh", "list", "crash"],
            ["navmesh", "why", "4,-3"], ["navmesh", "diff"], ["navmesh", "preflight", "2..5,-12..-9"], ["navmesh", "preflight", "4,-3;5,-3", "--world", "Tamriel", "--json"],
            ["navmesh", "plan", "nvpp"], ["navmesh", "nvpp", "check", "--plugins", @"C:\g\Skyrim.esm,C:\g\A.esp", "--json"],
            ["navmesh", "nvpp", "verify", "--patch", @"C:\out\NVPP.esp", "--json"],
            // lane w021-navstamp: the generator's per-cell stamps and the patch's out-of-date check
            ["navmesh", "cells"], ["navmesh", "cells", "--json"], ["navmesh", "cells", "--force"], ["navmesh", "status"], ["navmesh", "status", "--json"],
        ];
        foreach (var r in reads)
        {
            Assert.False(CommandPolicy.NeedsToken(r), "read: " + string.Join(" ", r));
            var (argv, _) = CommandPolicy.Build(r, Ctx());
            Assert.Equal(string.Join("|", r) + $"|--workspace|{Ws.Root}", string.Join("|", argv), "runs as given, on this list: " + string.Join(" ", r));
            Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(r), "in the list's queue: " + string.Join(" ", r));
        }
        string[][] writes = [["navmesh", "plan"], ["navmesh", "plan", "other"], ["navmesh", "nvpp"], ["navmesh", "nvpp", "fix"], ["navmesh", "rebake"], ["navmesh", "--goals", "x", "check"]];
        foreach (var w in writes) Assert.True(CommandPolicy.NeedsToken(w), "not known to be a read: " + string.Join(" ", w));
        string[][] refused =
        [
            ["navmesh", "nvpp", "patch", "--plugins", "a.esm,b.esp", "--out", @"C:\Windows\x.esp"], ["navmesh", "nvpp", "patch", "--plugins", "a.esm", "--out", "x.esp", "--dry-run"],
            ["navmesh", "nvpp", "--plugins", "a.esm,b.esp", "patch", "--out", "x.esp"], ["navmesh", "nvpp", "patch"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
        // a check's --out stays under the list's state or decisions folder
        Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["navmesh", "show", "--out", @"C:\Windows\x.json"], Ctx()), "--out").Code, "--out elsewhere");
    }

    /// <summary>The Record clashes page: read / mods / status run without a token, an answer needs it; mods, cards and
    /// records only in the shapes the rows give, never a path.</summary>
    [Test]
    public static void ClashesCommands()
    {
        const string card = "loses|look|Late Tweaks.esp|REFR";
        string[][] reads =
        [
            ["clashes", "read", "--json"], ["clashes", "read", "--mod", "Lux;Lux - Patches (Hub)", "--json"], ["clashes", "read", "--mod", "<overwrite>", "--force", "--json"],
            ["clashes", "mods", "--json"], ["clashes", "status", "--json"],
            // "Put mine back": a preview only looks
            ["clashes", "fix", "--json"], ["clashes", "fix", "--mod", "Lux", "--card", card, "--json"], ["clashes", "fix", "--mod", "Lux", "--record", "0A93B4:Skyrim.esm", "--drop", "--dry-run", "--json"],
        ];
        string[][] answers =
        [
            ["clashes", "decide", "fine", "--mod", "Lux", "--card", card], ["clashes", "decide", "later", "--mod", "Lux", "--record", "0A93B4:Skyrim.esm"],
            ["clashes", "decide", "clear", "--mod", "Lux", "--card", card],
            ["clashes", "fix", "--yes", "--json"], ["clashes", "fix", "--mod", "Lux", "--card", card, "--yes", "--json"],
            ["clashes", "fix", "--mod", "Lux", "--record", "0A93B4:Skyrim.esm", "--drop", "--yes", "--json"], ["clashes", "fix", "--dry-run", "--yes"],
        ];
        foreach (var r in reads) Assert.False(CommandPolicy.NeedsToken(r), "read: " + string.Join(" ", r));
        foreach (var w in answers) Assert.True(CommandPolicy.NeedsToken(w), "an answer: " + string.Join(" ", w));
        foreach (var c in reads.Concat(answers))
            Assert.Equal(string.Join("|", c) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(c, Ctx()).Argv), "runs as given: " + string.Join(" ", c));
        string[][] refused =
        [
            ["clashes", "read", "--mod", @"..\x"], ["clashes", "read", "--mod", @"Lux;C:\Windows"], ["clashes", "read", "--mod"], ["clashes", "read", "--out", "x.json"],
            ["clashes", "read", "Lux"], ["clashes", "decide", "mine", "--mod", "Lux", "--card", card], ["clashes", "decide", "--mod", "Lux", "--card", card],
            ["clashes", "decide", "fine", "--mod", "Lux", "--card", "loses|all|A.esp|REFR"], ["clashes", "decide", "fine", "--mod", "Lux", "--card", @"loses|look|..\A.esp|REFR"],
            ["clashes", "decide", "fine", "--mod", "Lux", "--record", "0A93B4"], ["clashes", "decide", "fine", "--mod", "Lux", "--record", "0A93BX:Skyrim.esm"],
            ["clashes", "decide", "fine", "--mod", "Lux;Two", "--card", card], ["clashes", "fix", "--mod", "Lux;Two", "--card", card], ["clashes", "fix", "Lux"],
            ["clashes", "fix", "--mod", @"..\x", "--card", card], ["clashes", "fix", "--mod", "--yes"], ["clashes", "fix", "--out", "x.esp"], ["clashes", "fix", "--source", "ai"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
    }

    /// <summary>The page Put lost land back: a look and the status run without a token, an answer and the patch need it.</summary>
    [Test]
    public static void LandCommands()
    {
        const string cells = "0354EE:Skyrim.esm;009751:Skyrim.esm";
        string[][] reads = [["land", "look"], ["land", "look", "--json"], ["land", "look", "--dry-run", "--json"], ["land", "status", "--json"]];
        string[][] writes =
        [
            ["land", "look", "--yes", "--json"], ["land", "pick", "--cell", cells, "--mod", "Lux - Patches (Hub)", "--use", "--json"],
            ["land", "pick", "--cell", cells, "--keep", "--json"], ["land", "pick", "--cell", "0354EE:Skyrim.esm", "--clear", "--json"],
        ];
        foreach (var r in reads) Assert.False(CommandPolicy.NeedsToken(r), "read: " + string.Join(" ", r));
        foreach (var w in writes) Assert.True(CommandPolicy.NeedsToken(w), "a write: " + string.Join(" ", w));
        foreach (var c in reads.Concat(writes))
            Assert.Equal(string.Join("|", c) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(c, Ctx()).Argv), "runs as given: " + string.Join(" ", c));
        string[][] refused =
        [
            ["land"], ["land", "write"], ["land", "look", "Lux"], ["land", "look", "--out", "x.esp"], ["land", "look", "--source", "ai"], ["land", "status", "--out", "x"],
            ["land", "pick", "--cell", cells, "--mod", @"..\x", "--use"], ["land", "pick", "--cell", cells, "--mod", "Lux;Two", "--use"], ["land", "pick", "--cell", "0354EE", "--keep"],
            ["land", "pick", "--cell", "0354EX:Skyrim.esm", "--keep"], ["land", "pick", "--cell", @"0354EE:..\A.esp", "--keep"], ["land", "pick", "--cell", "--keep"], ["land", "pick", "Lux", "--keep"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
    }

    /// <summary>The crash loop card: status / plan / verify [--json] are reads; checkin (a clean run) and track (a log by the
    /// name the crash check gives it) need the token; every path option stays on the command line.</summary>
    [Test]
    public static void CrashLoopCommands()
    {
        string[][] reads =
        [
            ["crash", "loop", "status"], ["crash", "loop", "status", "--json"], ["crash", "loop", "plan"], ["crash", "loop", "plan", "--json"],
            ["crash", "loop", "verify"], ["crash", "loop", "verify", "--json"], ["crash", "loop", "verify", "--sessions", "3", "--json"], ["crash", "loop", "verify", "--sessions=2"],
        ];
        foreach (var r in reads)
        {
            Assert.False(CommandPolicy.NeedsToken(r), "read: " + string.Join(" ", r));
            Assert.Equal(string.Join("|", r) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(r, Ctx()).Argv), "runs as given: " + string.Join(" ", r));
        }
        string[][] writes =
        [
            ["crash", "loop", "track", "--signature", "EXCEPTION_ACCESS_VIOLATION@SkyrimSE.exe+01B4D9F", "--cause", "x", "--fix", "y"], ["crash", "loop", "track", "--crash-log", "a.log", "--fix", "y"],
            ["crash", "loop", "checkin"], ["crash", "loop", "checkin", "--note", "status"], ["crash"], ["crash", "loop"], ["crash", "loop", "other"], ["crash", "status"],
        ];
        foreach (var w in writes) Assert.True(CommandPolicy.NeedsToken(w), "write: " + string.Join(" ", w));
        Assert.Equal("crash|loop|checkin|--note|played an hour", string.Join("|", CommandPolicy.Build(["crash", "loop", "checkin", "--note", "played an hour"], Ctx()).Argv.Take(5)),
            "checkin runs (with the token)");
        Assert.Equal("crash|loop|track|--crash-log|Crashlogs/2026-12-22-21-04-11.log|--fix|updated Snowy Paths", string.Join("|", CommandPolicy.Build(["crash", "loop", "track", "--crash-log", "Crashlogs/2026-12-22-21-04-11.log", "--fix", "updated Snowy Paths"], Ctx()).Argv.Take(7)),
            "track runs with a log of the crash list (with the token)");
        string[][] refused =
        [
            ["crash", "loop", "track", "--signature", "X@Y+1", "--cause", "x", "--fix", "y"], ["crash", "loop", "track", "--crash-log", @"C:\x.log", "--fix", "y"],
            ["crash", "loop", "track", "--crash-log", @"..\x.log", "--fix", "y"], ["crash", "loop", "track", "--crash-log", "/x.log", "--fix", "y"], ["crash", "loop", "track", "--crash-log", "a.exe", "--fix", "y"],
            ["crash", "loop", "track", "--crash-log", "a.log", "--fix", "a\nb"], ["crash", "loop", "track", "--crash-log", "a.log", "--fix", ""],
            ["crash", "loop", "status", "--store", @"C:\elsewhere\store.json"], ["crash", "loop", "verify", "--dir", @"C:\Logs"], ["crash", "loop", "plan", @"C:\crash.log"],
            ["crash", "loop", "plan", "--dir", @"C:\Logs"], ["crash", "loop", "verify", "--sessions", "0"], ["crash", "loop", "verify", "--sessions", "-1"], ["crash", "loop", "verify", "--sessions", "x"],
            ["crash", "loop", "verify", "--sessions"], ["crash", "loop", "checkin", "--note", "a\nb"], ["crash", "loop", "checkin", "--store", "x.json"], ["crash", "loop", "status", "extra"],
            ["crash", "loop"], ["crash"], ["crash", "loop", "--json", "status"], ["crash", "loop", "other"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
    }

    /// <summary>The Health Fix Plan card and the Cell Bisect Status card: health plan [--json] and bisect cell status [--json]
    /// are reads, word for word; the cell bisect's init, record and abort run with the token on the list's own state file; health and bisect's other uses keep
    /// their rules.</summary>
    [Test]
    public static void HealthPlanAndCellBisectCommands()
    {
        string[][] reads = [["health", "plan"], ["health", "plan", "--json"], ["bisect", "cell", "status"], ["bisect", "cell", "status", "--json"]];
        foreach (var r in reads)
        {
            Assert.False(CommandPolicy.NeedsToken(r), "read: " + string.Join(" ", r));
            Assert.Equal(string.Join("|", r) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(r, Ctx()).Argv), "runs as given: " + string.Join(" ", r));
        }
        string[][] writes =
        [
            ["bisect", "cell", "init", "--cell", "Tamriel:5,-1", "--candidates", "A.esp,B.esp"], ["bisect", "cell", "next"], ["bisect", "cell", "record", "--verdict", "clean"],
            ["bisect", "cell", "abort"], ["bisect", "cell"],
        ];
        foreach (var w in writes) Assert.True(CommandPolicy.NeedsToken(w), "write: " + string.Join(" ", w));
        string[][] refused =
        [
            ["health", "plan", "--my-games", @"C:\Games"], ["health", "plan", "extra"], ["health", "--my-games", @"C:\Games", "plan"], ["health", "plan", "--json=1"],
            ["bisect", "cell", "status", "--state", @"C:\elsewhere\cell.json"], ["bisect", "cell", "status", "extra"], ["bisect", "cell", "init", "--cell", "4,-3", "--candidates", @"C:\A.esp"],
            ["bisect", "cell", "init", "--cell", "4,-3", "--candidates", "A.esp;notes.txt"], ["bisect", "cell", "init", "--cell", "4,-3", "--state", @"C:\x.json"], ["bisect", "cell", "init", "--cell", "4,-3", "--data-dir", @"C:\x"],
            ["bisect", "cell", "next", "--emit-devbench", @"C:\Windows\x.json"], ["bisect", "cell", "record", "--verdict", "maybe"], ["bisect", "cell", "record", "--state", "x"], ["bisect", "cell"],
            ["bisect", "--state", "x", "cell", "status"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
        string[][] steps =
        [
            ["bisect", "cell", "init", "--cell", "Tamriel:5,-1", "--candidates", "A.esp;B, with a comma.esm"], ["bisect", "cell", "record", "--verdict", "crash"], ["bisect", "cell", "record", "--verdict", "timeout"], ["bisect", "cell", "abort"],
        ];
        foreach (var w in steps)
        {
            Assert.True(CommandPolicy.NeedsToken(w), "write: " + string.Join(" ", w));
            Assert.Equal(string.Join("|", w) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(w, Ctx()).Argv), "runs with the token: " + string.Join(" ", w));
        }
        // the rest of health and bisect as before: the health check, comparing two sessions
        Assert.False(CommandPolicy.NeedsToken(["health", "--json"]), "the health check is a read");
        Assert.Equal("health|--json", string.Join("|", CommandPolicy.Build(["health", "--json"], Ctx()).Argv.Take(2)), "health is not shaped");
        Assert.False(CommandPolicy.NeedsToken(["bisect", "--good", "1", "--bad", "2"]), "comparing two sessions is a read");
        Assert.Equal("bisect|--good|1|--bad|2", string.Join("|", CommandPolicy.Build(["bisect", "--good", "1", "--bad", "2"], Ctx()).Argv.Take(5)), "bisect --good/--bad is not shaped");
    }

    /// <summary>"cell" as --symptom's value is not the bisect cell subcommand: the CLI takes a cell bisect only from the first
    /// word after bisect, so these compare two sessions (a read, run as given). bisect cell ... keeps its strict rules,
    /// whatever its case, and a real subcommand after another option is still refused.</summary>
    [Test]
    public static void BisectSymptomCellIsNotTheCellSubcommand()
    {
        string[][] compares =
        [
            ["bisect", "--good", "A", "--bad", "B", "--symptom", "cell"],
            ["bisect", "--symptom", "cell", "--good", "A", "--bad", "B"],
            ["bisect", "--good", "A", "--bad", "B", "--symptom", "Cell"],
            ["bisect", "--good", "cell", "--bad", "B"],
        ];
        foreach (var c in compares)
        {
            Assert.False(CommandPolicy.NeedsToken(c), "a session compare is a read: " + string.Join(" ", c));
            Assert.Equal(string.Join("|", c) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(c, Ctx()).Argv), "runs as given: " + string.Join(" ", c));
        }
        // bisect cell stays strict: status is the only read, the rest needs a token and is refused by the window
        Assert.False(CommandPolicy.NeedsToken(["bisect", "cell", "status", "--json"]), "bisect cell status is a read");
        string[][] writes = [["bisect", "cell", "init", "--cell", "Tamriel:5,-1"], ["bisect", "CELL", "init"], ["bisect", "Cell", "record", "--verdict", "clean"], ["bisect", "cell"]];
        foreach (var w in writes) Assert.True(CommandPolicy.NeedsToken(w), "write: " + string.Join(" ", w));
        string[][] refused =
        [
            ["bisect", "cell", "init", "--symptom", "cell"], ["bisect", "CELL", "status"], ["bisect", "CELL", "init"],
            ["bisect", "--good", "A", "cell", "status"], ["bisect", "--symptom", "x", "cell", "status"], ["bisect", "--state", "cell", "cell", "status"],
            ["bisect", "--good", "A", "--bad", "B", "--symptom", "cell", "cell", "status"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
    }

    /// <summary>The object-level cell bisect (bisect objects CELL ..., PORTS P4) writes in every shape: --start / --good / --bad /
    /// --stop change the hunt, --out writes a round plugin, and --status (or the bare form) saves the state file again. The
    /// window refuses all of it, in any case and after a leading option; the session compare and bisect cell are unchanged.</summary>
    [Test]
    public static void ObjectBisectIsRefusedInEveryShape()
    {
        string[][] refused =
        [
            ["bisect", "objects", "0001A26F", "--start"], ["bisect", "objects", "0001A26F", "--start", "--plugins", "A.esp;B.esp"],
            ["bisect", "objects", "0001A26F", "--good"], ["bisect", "objects", "0001A26F", "--bad"],
            ["bisect", "objects", "0001A26F", "--stop", "--note", "done"], ["bisect", "objects", "0001A26F", "--good", "--out", @"C:\Mods\Cell Bisect"],
            ["bisect", "objects", "0001A26F", "--bad", "--out", @"C:\x\Concord - Cell Bisect.esp", "--replace", "--esl"],
            ["bisect", "objects", "0001A26F", "--start", "--state", @"C:\elsewhere\hunt.json"],
            ["bisect", "objects", "0001A26F", "--status"], ["bisect", "objects", "0001A26F", "--status", "--json"],
            ["bisect", "objects", "--status", "--json", "--state", @"C:\elsewhere\hunt.json"], ["bisect", "objects", "0001A26F"], ["bisect", "objects"],
            ["bisect", "OBJECTS", "0001A26F", "--status"], ["bisect", "Objects", "0001A26F", "--good"], ["bisect", "OBJECTS", "Tamriel:5,-1", "--start"],
            ["bisect", "--state", "x", "objects", "0001A26F", "--status"], ["bisect", "--json", "objects", "0001A26F", "--start"],
            ["bisect", "--good", "A", "objects", "--status"],
        ];
        foreach (var r in refused)
        {
            Assert.True(CommandPolicy.NeedsToken(r), "write: " + string.Join(" ", r));
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
        }
        // "objects" as a session compare option's value is not the subcommand: comparing two sessions stays a read
        string[][] compares =
        [
            ["bisect", "--good", "A", "--bad", "B", "--symptom", "cell"], ["bisect", "--good", "A", "--bad", "B", "--symptom", "objects"],
            ["bisect", "--good", "objects", "--bad", "B"], ["bisect", "--good", "1", "--bad", "2"],
        ];
        foreach (var c in compares)
        {
            Assert.False(CommandPolicy.NeedsToken(c), "a session compare is a read: " + string.Join(" ", c));
            Assert.Equal(string.Join("|", c) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(c, Ctx()).Argv), "runs as given: " + string.Join(" ", c));
        }
        // bisect cell as before: status is the read, its steps need a token, and a step in other words is refused
        Assert.False(CommandPolicy.NeedsToken(["bisect", "cell", "status", "--json"]), "bisect cell status is a read");
        Assert.Equal($"bisect|cell|status|--json|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(["bisect", "cell", "status", "--json"], Ctx()).Argv), "bisect cell status runs as given");
        string[][] cellRefused = [["bisect", "CELL", "init", "--cell", "4,-3"], ["bisect", "CELL", "next"], ["bisect", "cell", "next"], ["bisect", "CELL", "abort"]];
        foreach (var r in cellRefused)
        {
            Assert.True(CommandPolicy.NeedsToken(r), "write: " + string.Join(" ", r));
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
        }
    }

    /// <summary>The xEdit Checks card (lane concord_xfix_ui): xfix assets | stacked | keywords | gear | zrange | udr with
    /// [--plan] [--json] are reads, word for word (Missing Assets has no --plan); --apply and relevel are refused wherever
    /// they stand and in any case, and anything else of xfix (the long names, --out, --plugins, tuning options, a second
    /// word) is refused too.</summary>
    [Test]
    public static void XfixReadOnlyChecks()
    {
        List<string[]> reads = [["xfix", "assets"], ["xfix", "assets", "--json"]];
        foreach (var port in new[] { "stacked", "keywords", "gear", "zrange", "udr" })
            reads.AddRange([["xfix", port], ["xfix", port, "--json"], ["xfix", port, "--plan"], ["xfix", port, "--plan", "--json"], ["xfix", port, "--json", "--plan"]]);
        foreach (var r in reads)
        {
            Assert.False(CommandPolicy.NeedsToken(r), "read: " + string.Join(" ", r));
            Assert.Equal(string.Join("|", r) + $"|--workspace|{Ws.Root}", string.Join("|", CommandPolicy.Build(r, Ctx()).Argv), "runs as given: " + string.Join(" ", r));
            Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(r), "waits its turn with the list's checks: " + string.Join(" ", r));
        }
        // a read runs offline as given: no --offline, no --progress, no token
        Assert.Equal("xfix|udr|--plan|--json", string.Join("|", CommandPolicy.Build(["xfix", "udr", "--plan", "--json"], Ctx(online: false, Capability.ProgressJsonl)).Argv.Take(4)), "offline, with progress capability");
        Assert.Equal(6, CommandPolicy.Build(["xfix", "gear", "--plan", "--json"], Ctx(online: true, Capability.ProgressJsonl)).Argv.Count, "nothing added but the workspace");
    }

    [Test]
    public static void XfixApplyAndRelevelStayOnTheCommandLine()
    {
        string[][] apply =
        [
            ["xfix", "stacked", "--apply"], ["xfix", "keywords", "--plan", "--apply"], ["xfix", "gear", "--apply", "--dry-run"], ["xfix", "zrange", "--apply", "--json"],
            ["xfix", "udr", "--plan", "--apply"], ["xfix", "assets", "--apply"], ["xfix", "stacked", "--APPLY"], ["xfix", "keywords", "--apply=1"], ["xfix", "--apply", "keywords"],
            ["xfix", "invalid-keywords", "--plan", "--apply"], ["xfix", "z-range", "--apply"],
        ];
        foreach (var a in apply)
        {
            Assert.True(CommandPolicy.NeedsToken(a), "apply is a write: " + string.Join(" ", a));
            var e = Assert.Throws<BridgeError>(() => CommandPolicy.Build(a, Ctx()), string.Join(" ", a));
            Assert.Equal("refused", e.Code, "refused: " + string.Join(" ", a));
            Assert.Contains("--apply", e.Message, "says why: " + string.Join(" ", a));
        }
        string[][] relevel =
        [
            ["xfix", "relevel"], ["xfix", "relevel", "--opt-in-relevel"], ["xfix", "relevel", "--opt-in-relevel", "--json"], ["xfix", "relevel", "--opt-in-relevel", "--dry-run"],
            ["xfix", "relevel", "--opt-in-relevel", "--write-plan"], ["xfix", "RELEVEL", "--opt-in-relevel"], ["xfix", "Relevel", "--json"], ["xfix", "--json", "relevel"],
            ["xfix", "gear", "--opt-in-relevel"], ["xfix", "relevel", "--opt-in-relevel", "--plugins", @"C:\x\A.esp"],
        ];
        foreach (var r in relevel)
        {
            Assert.True(CommandPolicy.NeedsToken(r), "relevel is never a window read: " + string.Join(" ", r));
            var e = Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r));
            Assert.Equal("refused", e.Code, "refused: " + string.Join(" ", r));
            Assert.Contains("relevel", e.Message, "says why: " + string.Join(" ", r));
        }
        // and with a token from a dialog the window still refuses them: Build refuses before any token is looked at
        Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["xfix", "udr", "--apply"], Ctx(online: true)), "online too").Code, "online makes no difference");
    }

    [Test]
    public static void XfixOtherShapesAreRefused()
    {
        string[][] refused =
        [
            ["xfix"], ["xfix", "--json"], ["xfix", "assets", "--plan"], ["xfix", "missing-assets"], ["xfix", "stacked-duplicates", "--plan"], ["xfix", "invalid-keywords"],
            ["xfix", "npc-gear-duplicates"], ["xfix", "z-range"], ["xfix", "STACKED"], ["xfix", "nope"], ["xfix", "--plan", "stacked"],
            ["xfix", "stacked", "extra"], ["xfix", "udr", "keywords"], ["xfix", "keywords", "--out", @"C:\Windows"], ["xfix", "keywords", "--out", "x"],
            ["xfix", "udr", "--plugins", @"C:\x\A.esp"], ["xfix", "gear", "--keep-oldest"], ["xfix", "gear", "--ammo-max", "5"], ["xfix", "gear", "--one-handed-exclusive"],
            ["xfix", "assets", "--no-nif-textures"], ["xfix", "assets", "--all-winners"], ["xfix", "stacked", "--dry-run"], ["xfix", "keywords", "--json=1"], ["xfix", "zrange", "--plan=yes"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), string.Join(" ", r)).Code, "refused: " + string.Join(" ", r));
        // none of these is a token-free read either
        foreach (var w in new[] { new[] { "xfix" }, ["xfix", "nope"], ["xfix", "stacked", "extra"], ["xfix", "missing-assets"], ["xfix", "--plan", "stacked"] })
            Assert.True(CommandPolicy.NeedsToken(w), "not a window read: " + string.Join(" ", w));
        // the workspace is the window's own
        Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["xfix", "udr", "--workspace", @"C:\other"], Ctx()), "workspace").Code, "--workspace is the host's");
    }
}
