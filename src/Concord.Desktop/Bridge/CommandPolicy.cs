namespace Concord.Desktop.Bridge;

/// <summary>What the window may run and how: the page names a command (["crashes"], ["saves","clean","Save 212"]); the
/// host decides the rest. It adds --workspace to every workspace command (DESIGN must-fix 2), --instance / --profile /
/// --no-default to init (M18), --resaver to saves, --offline where the Internet switch says so, and the per-child
/// environment. A command that changes something outside Concord's own analysis needs a write token from a confirm
/// dialog (WriteTokens); everything not known to be a check counts as such a write.</summary>
public enum RunQueue { None, List, Perf }

public static class CommandPolicy
{
    /// <summary>Commands that take no workspace (they run before one exists).</summary>
    public static readonly IReadOnlySet<string> NoWorkspace = new HashSet<string> { "help", "version", "--version", "instances", "capabilities", "perf" };

    /// <summary>True when this command line takes no --workspace: the commands above, and `setup --apps-only` (the AI apps
    /// found on this PC, asked on "How will you use Concord?" before any list exists; web B's B1).</summary>
    public static bool TakesNoWorkspace(IReadOnlyList<string> args) =>
        args.Count > 0 && (NoWorkspace.Contains(args[0]) || args[0] == "setup" && args.Contains("--apps-only"));

    /// <summary>True when the run waits for nothing in the window's queue: a command without a workspace takes no list lock
    /// (Performance mode on / off, the A/B note), so it runs at once beside a check instead of waiting silently behind it
    /// (the lead's in-game check 21 Dec, guiperf1221).</summary>
    public static bool RunsBesideChecks(IReadOnlyList<string> args) => TakesNoWorkspace(args);

    /// <summary>The window's queue a tracked run waits its turn in: List (one check or write on the list at a time), Perf
    /// (perf on / off, one at a time, beside a list check but never beside each other: the CLI's watcher check is a read and
    /// then a start, so an off arriving while an on starts its watcher could leave the mode on; Grok p370 should-fix), or
    /// None (the other commands without a workspace).</summary>
    public static RunQueue QueueOf(IReadOnlyList<string> args) =>
        args.Count > 0 && args[0] == "perf" ? RunQueue.Perf : RunsBesideChecks(args) || IsNexusLookup(args) ? RunQueue.None : RunQueue.List;

    /// <summary>One of the two Nexus lookups built into Concord (0.2.0, WHAM's method by Cecell): nexus find-file NAME |
    /// nexus dependents MODID. A read of Nexus that writes only its own new answer file (decisions\patch-search\wham) and
    /// takes no list lock, so it runs at once beside a check instead of waiting behind it; offline it reads saved answers.</summary>
    public static bool IsNexusLookup(IReadOnlyList<string> args) =>
        args.Count > 1 && args[0] == "nexus" && args.Skip(1).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) is "find-file" or "dependents";

    /// <summary>The lookup options that run WHAM's own program (a comparison on the command line): the window never names a
    /// program to run.</summary>
    private static readonly IReadOnlySet<string> WhamExeOptions = new HashSet<string> { "--use-wham-exe", "--tool", "--state", "--timeout" };

    /// <summary>Checks: they read the list and write only Concord's own analysis (state\, runs\, cache\), never the game,
    /// MO2 or a mod. init only creates the workspace folder (with --no-default it leaves the CLI default alone).</summary>
    private static readonly IReadOnlySet<string> Checks = new HashSet<string>
    {
        "help", "version", "--version", "instances", "capabilities", "init", "status", "setup", "inventory", "deps", "extract",
        "records", "hccheck", "menus", "dlls", "loot", "which", "hotkeys", "nexus", "cosave", "launch-check", "profile", "bisect", "logs",
        // the full version's reads: the play sessions (bisect's picker); sheet writes only state\sheets (the Hotkeys card
        // runs it before hotkeys)
        "session", "sheet",
        // these four are checks too, except for the subcommands in WriteSubs
        "crashes", "saves", "ledger", "ignore",
    };

    /// <summary>Commands whose reading part is one subcommand; anything else of theirs is a write.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> CheckSubs = new Dictionary<string, string[]>
    {
        ["updates"] = ["plan"],
        ["update"] = ["status"],
        ["skyrimnet"] = ["audit", "usage"],
        ["tools"] = ["list"],
        // the full version (lanes C, D, E): decide show --json writes only state\decisions.json; pin / redo check read the
        // files; devbench status asks DevBench's local server; perf status / explain read the processor and the processes
        ["decide"] = ["show"],
        ["pin"] = ["list", "check"],
        ["redo"] = ["show", "check", "list"],
        ["devbench"] = ["status"],
        ["perf"] = ["status", "explain"],
        // test plan / export write only the plans into state\tests (the Run a test page's "Make test plans", guiperf1221);
        // test record writes the user's verdict: a write
        ["test"] = ["plan", "export"],
        // the SkySteward cards (lane guistewardcards1221): patch finding and patch age write only their hit lists and reports
        // (state\patches\, a new --out file), compare its comparison; the catalogue's reads ask nobody (refresh / add / page
        // may ask Nexus: writes, behind the Internet switch); installs show / gaps / choices read the capture folder
        ["patches"] = ["local", "pool", "fomod", "facts", "age", "compare"],
        ["catalog"] = ["status", "where", "history", "search"],
        ["installs"] = ["show", "gaps", "choices"],
    };

    /// <summary>A dry run only shows what a write would do: `tools install ARCHIVE --dry-run` (the zip's check dialog) and
    /// `ledger import --mo2 --dry-run` (the import's preview) write nothing.</summary>
    private static bool DryRunRead(IReadOnlyList<string> args, string? verb) =>
        args.Contains("--dry-run") && (args[0] == "tools" && verb == "install" || args[0] == "ledger" && verb == "import");

    /// <summary>The subcommand as every CLI parser reads it, or null when the window cannot be sure. The CLI takes the first
    /// word that is neither an option nor an option's value (Program.Positional; catalog, author and patches parse alike);
    /// which options take a value only the CLI knows, so a word after an option may be that option's value. When the word
    /// right after the command is not an option, every parser agrees it is the subcommand; when an option comes first, the
    /// window does not guess and treats the line as a write (review C33).</summary>
    public static string? Verb(IReadOnlyList<string> args) => args.Count > 1 && !args[1].StartsWith("--") ? args[1] : null;

    /// <summary>The reading subcommands per command (the table test of review C33).</summary>
    internal static IReadOnlyDictionary<string, string[]> ReadSubs => CheckSubs;

    /// <summary>The other tables, for the test that runs every command line of the window through the real parser (B3).</summary>
    internal static IReadOnlyDictionary<string, string[]> WriteSubCommands => WriteSubs;
    internal static IEnumerable<string> AllChecks => Checks;
    internal static IEnumerable<string> AllLong => Long;

    /// <summary>Words that make a check command a write wherever they appear among its bare words (a save named "clean"
    /// then needs a token too: on the safe side, since the host cannot know which option takes a value).</summary>
    private static readonly IReadOnlyDictionary<string, string[]> WriteSubs = new Dictionary<string, string[]>
    {
        ["crashes"] = ["verdict"],
        ["saves"] = ["clean"],
        ["ledger"] = ["record", "import"],
        ["ignore"] = ["add", "remove"],
    };

    /// <summary>Options only the host sets.</summary>
    private static readonly IReadOnlySet<string> HostOptions = new HashSet<string> { "--workspace", "--instance", "--profile", "--no-default", "--default-if-none", "--resaver", "--progress" };

    /// <summary>Commands the window never runs (the MCP server is for AI apps; it would never end).</summary>
    private static readonly IReadOnlySet<string> Refused = new HashSet<string> { "mcp" };

    /// <summary>The steps that report progress lines with M3: every step the window runs (a step without them showed no
    /// count and no fresh line for minutes; the owner's 0.2.0 test, 22 Dec).</summary>
    private static readonly IReadOnlySet<string> Long = new HashSet<string> { "extract", "records", "hccheck", "saves", "updates", "menus", "inventory",
        "deps", "loot", "nexus", "crashes", "dlls", "cosave", "which", "test" };

    public static bool NeedsToken(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return true;
        var cmd = args[0];
        var bare = args.Skip(1).Where(a => !a.StartsWith("--")).ToList();
        var verb = Verb(args);
        if (DryRunRead(args, verb)) return false;
        if (CheckSubs.TryGetValue(cmd, out var reads))
        {
            // tools without a subcommand lists them (tools set / forget change where Concord looks: writes)
            if (cmd == "tools" && bare.Count == 0) return false;
            return verb == null || !reads.Contains(verb);
        }
        // connect --dry-run / --print only shows the change
        if (cmd == "connect") return !args.Any(a => a is "--dry-run" or "--print");
        if (!Checks.Contains(cmd)) return true;
        return WriteSubs.TryGetValue(cmd, out var writes) && bare.Any(writes.Contains);
    }

    /// <summary>The whole command line and environment for one run.</summary>
    public static (List<string> Argv, Dictionary<string, string?> Env) Build(IReadOnlyList<string> pageArgs, RunContext ctx)
    {
        if (pageArgs.Count == 0 || string.IsNullOrWhiteSpace(pageArgs[0])) throw new BridgeError("bad-field", "run needs a command");
        var cmd = pageArgs[0];
        if (Refused.Contains(cmd)) throw new BridgeError("refused", $"the window does not run 'concord {cmd}'");
        if (IsNexusLookup(pageArgs) && pageArgs.FirstOrDefault(a => WhamExeOptions.Contains(a.Split('=')[0])) is { } whamOpt)
            throw new BridgeError("refused", $"{whamOpt.Split('=')[0]} runs WHAM's own program: the window uses Concord's own Nexus lookup (WHAM's program stays on the command line)");
        // an older concord.exe reads "nexus find-file" as the Nexus facts run and asks for every mod's page
        if (IsNexusLookup(pageArgs) && !ctx.Has(Capability.NexusLookup))
            throw new BridgeError("cli-too-old", "this concord.exe cannot look up Nexus itself; update Concord's main files");
        if (pageArgs.FirstOrDefault(a => HostOptions.Contains(a.Split('=')[0])) is { } own)
            throw new BridgeError("refused", $"{own.Split('=')[0]} is set by the window itself");
        var argv = new List<string>(pageArgs);
        var ws = ctx.Workspace;
        if (!TakesNoWorkspace(pageArgs))
        {
            if (ws == null) throw new BridgeError("no-workspace", "pick a Mod Organizer profile first");
            argv.Add("--workspace");
            argv.Add(ws.Root);
        }
        // a check needs no token, so its --out may name only a new file of Concord's own analysis: an absolute path under
        // this list's state\ or decisions\, or a relative name without ".." or a drive (which writes it into state\) - a changed page
        // could otherwise create a .json anywhere the user can write (Grok p356 (1))
        if (!NeedsToken(pageArgs) && OutOf(pageArgs) is { } outPath)
        {
            if (!OutAllowed(outPath, ws))
                throw new BridgeError("refused", "a check writes its --out only under this list's state or decisions folder");
            // a relative name goes into this list's state\ for every check: patches facts / age / compare would otherwise
            // resolve it under concord.exe's own folder, the process's working folder (Grok p360)
            if (!Path.IsPathRooted(outPath))
            {
                if (ws == null) throw new BridgeError("refused", "a check's relative --out needs a list: pick a Mod Organizer profile first");
                SetOut(argv, Path.Combine(ws.Root, "state", outPath));
            }
        }
        if (cmd == "init")
        {
            // without --no-default, init would move the CLI's and Claude Code's default list (DESIGN 4.1, test 15). init is the
            // window's setup step (the wizard's only command that runs it): with --default-if-none the list becomes the default
            // only when the PC has no usable one, so an AI app added afterwards finds it and one already set up keeps its own
            // (Grok p402 (a)); no other command or page moves the default
            if (!ctx.Has(Capability.InitNoDefault))
                throw new BridgeError("cli-too-old", "this concord.exe cannot create a list without changing the command line's default; update Concord's main files");
            argv.AddRange(["--instance", ws!.Instance, "--profile", ws.Profile, ctx.Has(Capability.InitDefaultIfNone) ? "--default-if-none" : "--no-default"]);
        }
        var online = ctx.Online;
        var sub = pageArgs.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        if (!online)
        {
            if (cmd == "updates" && sub == "plan" && !pageArgs.Contains("--offline")) argv.Add("--offline");
            if (cmd is "extract" or "nexus")
            {
                // until M17, extract asks Nexus whatever the switch says; running it would break the promise (DESIGN 8)
                if (!ctx.Has(Capability.Offline))
                    throw new BridgeError("cli-too-old", "this concord.exe cannot read the list without asking Nexus; update Concord's main files, or set Internet to Allow");
                if (!pageArgs.Contains("--offline")) argv.Add("--offline");
            }
        }
        if (cmd == "saves" && ctx.ReSaver is { Length: > 0 } resaver) argv.AddRange(["--resaver", resaver]);
        if ((Long.Contains(cmd) || LongSub(cmd, sub)) && ctx.Has(Capability.ProgressJsonl)) argv.AddRange(["--progress", "jsonl"]);

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["CONCORD_UTF8"] = "1",
            // the window names the list on every command; an inherited default must not decide anything
            ["CONCORD_WORKSPACE"] = null,
            ["CONCORD_OFFLINE"] = online ? null : "1",
        };
        if (ctx.HouseCarl is { Length: > 0 } hc) env["CONCORD_HOUSECARL"] = hc;
        // a fresh houseCARL refuses until it knows its MO2 folder; tell it this list's (DESIGN 10.3, concordnoai1220 run 14).
        // Unset means unset or empty (Grok r4); a value the user set stays theirs.
        if (ws != null && string.IsNullOrEmpty(ctx.InheritedEnv("HouseCarl__Mo2InstanceDir"))) env["HouseCarl__Mo2InstanceDir"] = ws.Instance;
        return (argv, env);
    }

    public static bool IsLong(string cmd) => Long.Contains(cmd);

    private static string? OutOf(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--out") return i + 1 < args.Count ? args[i + 1] : null;
            if (args[i].StartsWith("--out=", StringComparison.Ordinal)) return args[i][6..];
        }
        return null;
    }

    private static void SetOut(List<string> args, string path)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Count) { args[i + 1] = path; return; }
            if (args[i].StartsWith("--out=", StringComparison.Ordinal)) { args[i] = "--out=" + path; return; }
        }
    }

    private static bool OutAllowed(string path, WorkspaceChoice? ws)
    {
        if (path.Contains("..", StringComparison.Ordinal)) return false;
        if (!Path.IsPathRooted(path)) return !path.Contains(':') && !path.StartsWith('\\') && !path.StartsWith('/');
        if (ws == null) return false;
        var full = Path.GetFullPath(path);
        bool Under(string dir) => full.StartsWith(Path.GetFullPath(Path.Combine(ws.Root, dir)).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        return Under("state") || Under("decisions");
    }

    /// <summary>Long steps of an otherwise short command: a test run in the game, a tool's unpack.</summary>
    private static bool LongSub(string cmd, string? sub) => cmd == "devbench" && sub == "run" || cmd == "tools" && sub == "install";
}

/// <summary>What the host knows when it builds a command line.</summary>
public sealed class RunContext
{
    public WorkspaceChoice? Workspace { get; init; }
    /// <summary>True when this run may ask Nexus: Internet = Allow, or Ask and the user said Allow this time.</summary>
    public bool Online { get; init; }
    public string? HouseCarl { get; init; }
    public string? ReSaver { get; init; }
    public IReadOnlySet<string> Capabilities { get; init; } = new HashSet<string>();
    public Func<string, string?> InheritedEnv { get; init; } = Environment.GetEnvironmentVariable;
    public bool Has(string capability) => Capabilities.Contains(capability);
}

/// <summary>Concord CLI features the window uses when the concord.exe beside it has them (GAPS.md: `concord capabilities
/// --json` lists them). Names are the window's; each maps to one M-item of DESIGN 6.</summary>
public static class Capability
{
    public const string InitNoDefault = "init-no-default";   // M18
    public const string InitDefaultIfNone = "init-default-if-none"; // the setup's list is the default when there is none (Grok p402 (a))
    public const string Offline = "offline";                 // M17: CONCORD_OFFLINE + --offline on extract / nexus
    public const string ProgressJsonl = "progress-jsonl";    // M3
    public const string CancelFile = "cancel-file";          // M15
    public const string ExitBusy = "exit-busy";              // M16
    public const string InstancesJson = "instances-json";    // M1 + M20
    public const string InstancesCheck = "instances-check";  // M21
    public const string ErrorKeys = "error-keys";            // the jsonl end event's "error" (no-saves; Grok p338 note 2)
    public const string LogsFolder = "logs-folder";          // logs where --json + tools set / forget logs (a Nexus user, 21 Dec)
    public const string NexusLookup = "nexus-lookup";        // 0.2.0: nexus find-file / dependents, WHAM's method built in (lane wham021)
}
