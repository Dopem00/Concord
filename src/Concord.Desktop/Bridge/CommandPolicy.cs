namespace Concord.Desktop.Bridge;

/// <summary>What the window may run and how: the page names a command (["crashes"], ["saves","clean","Save 212"]); the
/// host decides the rest. It adds --workspace to every workspace command (DESIGN must-fix 2), --instance / --profile /
/// --no-default to init (M18), --resaver to saves, --offline where the Internet switch says so, and the per-child
/// environment. A command that changes something outside Concord's own analysis needs a write token from a confirm
/// dialog (WriteTokens); everything not known to be a check counts as such a write.</summary>
public enum RunQueue { None, List, Perf, Plugins }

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
    /// Plugins (the plugin check, with the quick checks beside it: RunsBesidePluginCheck), or None (the other commands
    /// without a workspace).</summary>
    public static RunQueue QueueOf(IReadOnlyList<string> args) =>
        args.Count > 0 && args[0] == "perf" ? RunQueue.Perf : IsPluginCheck(args) ? RunQueue.Plugins
        : RunsBesideChecks(args) || IsNexusLookup(args) ? RunQueue.None : RunQueue.List;

    /// <summary>The plugin check, the one long check: minutes on a big list.</summary>
    public static bool IsPluginCheck(IReadOnlyList<string> args) => args.Count > 0 && args[0] == "hccheck";

    /// <summary>True for a quick check that neither reads what the plugin check writes nor writes what it reads, so both may
    /// run at the same time (the CLI takes the workspace lock shared for deps, dlls and loot, and none for the others).
    /// Everything not named here waits for the plugin check.</summary>
    public static bool RunsBesidePluginCheck(IReadOnlyList<string> args) => args.Count > 0 && args[0] switch
    {
        "dlls" or "deps" or "loot" or "lost" => true,
        // a player whose game does not open gets the answer now; its report is its own file
        "wontstart" => (args.Count == 1 || args[1].StartsWith("--", StringComparison.Ordinal)) && !Has(args, "off") && !Has(args, "undo"),
        "crashes" => !args.Contains("verdict"),
        // clean writes, also with an option in front of it
        "saves" => (args.Count == 1 || args[1].StartsWith("--", StringComparison.Ordinal)) && !Has(args, "clean"),
        "which" => args.Contains("--conflicts"),
        _ => false,
    };

    private static bool Has(IReadOnlyList<string> args, string word) => args.Contains(word, StringComparer.OrdinalIgnoreCase);

    /// <summary>How a waiting run names the one it waits for: "waiting for the plugin check to finish".</summary>
    public static string NameOf(IReadOnlyList<string> args) => (args.Count > 0 ? args[0] : "") switch
    {
        "hccheck" => "the plugin check",
        "extract" => "the reading of the list",
        "records" => "the reading of the plugin records",
        "crashes" => "the crash check",
        "dlls" => "the SKSE plugin check",
        "saves" => "the save check",
        "takeout" => "the look at what a mod leaves",
        "deps" => "the check of what needs what",
        "loot" => "the LOOT check",
        "which" => "the check of which mod wins",
        "perf" => "the Performance mode change",
        "place" => "the look at a place",
        "land" => "the look for lost land",
        "wontstart" => "the look at why Skyrim does not start",
        "patches" when IsPatchesFind(args) => "the search for patches",
        "" => "the check before this one",
        _ => "concord " + string.Join(" ", args.TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).Take(2)),
    };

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
        "records", "hccheck", "menus", "dlls", "loot", "lightid", "lost", "which", "hotkeys", "nexus", "cosave", "launch-check", "profile", "bisect", "logs",
        // the full version's reads: the play sessions (bisect's picker); sheet writes only state\sheets (the Hotkeys card
        // runs it before hotkeys)
        // symptom reads the list and writes nothing
        "session", "sheet", "symptom",
        // 0.2.1: the health check writes its own summary, the logging check's notes and the log copies (all in the workspace)
        "health",
        // Fix it (lanes concordwrite1221, concordwrite2_1221): fixit reads skse-dlls.json, crashes.json and the save and link
        // reports and writes only state\fixit.*; fixit links / undo without --apply are previews (see FixItRead)
        "fixit",
        // wontstart writes only state\wontstart*; off without --apply is a preview (see IsWrite)
        "wontstart",
        // lane takeout: reads the list and one save, writes only state\takeout
        "takeout",
        // place reads the plugin files and writes only state\place.json; which words the window may pass: PlacePolicy
        "place",
        // these four are checks too, except for the subcommands in WriteSubs
        "crashes", "saves", "ledger", "ignore",
    };

    /// <summary>Commands whose reading part is one subcommand; anything else of theirs is a write.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> CheckSubs = new Dictionary<string, string[]>
    {
        ["updates"] = ["plan"],
        ["update"] = ["status"],
        ["skyrimnet"] = ["audit", "usage"],
        ["tools"] = ["list", "newer"],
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
        ["patches"] = ["local", "pool", "fomod", "facts", "age", "compare", "find"],
        ["catalog"] = ["status", "where", "history", "search"],
        ["installs"] = ["show", "gaps", "choices"],
        // the Wave 1-2 cards (lane concord_desktop_wave2_ui): eslifier slots / find / check write only their own reports
        // (state\eslifier-*); itm status / check / plan only theirs (plan: a scratch copy under staging\itm); darkface
        // status / explain read, plan writes only its preview (state\darkface\plan.*). darkface apply / undo and itm undo
        // write a mod folder in MO2's mods: writes. Their exact shapes are in Shapes below.
        ["eslifier"] = ["slots", "find", "check"],
        ["itm"] = ["status", "check", "plan"],
        ["darkface"] = ["status", "explain", "plan"],
        // clashes read writes only its own answer (state\record-clashes*); decide keeps the player's answers: a write
        ["clashes"] = ["read", "mods", "status"],
        // land look writes only state\land-back.json (with --yes a patch: NeedsToken); pick keeps the player's answers: a write
        ["land"] = ["look", "status"],
    };

    /// <summary>A dry run only shows what a write would do: `tools install ARCHIVE --dry-run` (the zip's check dialog), `tools get TOOL --dry-run` (what a download would be: asks nobody), `tools update` and `back` the same way,
    /// `ledger import --mo2 --dry-run` (the import's preview) and `ledger repair --notes ... --dry-run` (the corrections it
    /// would append, into state\ledger-repair.md) write nothing.</summary>
    private static bool DryRunRead(IReadOnlyList<string> args, string? verb) =>
        args.Contains("--dry-run") && (args[0] == "tools" && verb is "install" or "get" or "update" or "back" || args[0] == "ledger" && verb is "import" or "repair")
        || Mo2Read(args, verb);

    /// <summary>The navmesh doctor (lane concord_desktop_wave3_ui): check / show / list / why / diff / preflight / plan nvpp
    /// read the plugins and write only state\navmesh\; nvpp check / verify read the plugin files named. nvpp patch writes a
    /// new plugin wherever --out says: the window never runs it (Build refuses it), and anything else counts as a write.
    /// cells / status (lane w021-navstamp) write only state\navmesh-cells.json, state\navmesh\patch-status.json and
    /// cache\navcells\.</summary>
    private static readonly IReadOnlySet<string> NavmeshReads = new HashSet<string> { "check", "show", "list", "why", "diff", "preflight", "cells", "status" };

    private static bool NavmeshRead(List<string> bare) => bare switch
    {
        [] => true, // navmesh alone is navmesh check
        [var s, ..] when NavmeshReads.Contains(s) => true,
        ["plan", "nvpp", ..] => true,
        ["nvpp", "check" or "verify", ..] => true,
        _ => false,
    };

    /// <summary>The crash loop (lane concord_desktop_wave3_ui): status reads the store (decisions\crash-loop.json), plan
    /// reads the newest crash log, verify reads the crash logs and MO2's game sessions and writes back only the store's
    /// verdicts (Resolved / Recurred / PendingVerification). checkin appends a clean run and track records a fix from a
    /// crash log the list's crash check names (writes: token; no path from the page, CrashLogName).</summary>
    private static bool CrashLoopRead(List<string> bare) => bare is ["loop", "status" or "plan" or "verify", ..];

    /// <summary>bisect cell status reads its state file; init / next / record / abort change the bisect: writes. The
    /// window runs init, record and abort on the list's own state file only (Shapes: no --state, no --emit-devbench). Only for a cell bisect
    /// (<see cref="IsCellBisect"/>); bare[0] is its "cell".</summary>
    private static bool CellBisectWrite(List<string> bare) => !(bare.Count > 1 && bare[1].Equals("status", StringComparison.OrdinalIgnoreCase));

    /// <summary>A cell bisect as the CLI reads it: "cell" (any case) as the first word after bisect. Anything else compares two
    /// sessions (bisect --good A --bad B [--symptom S]), even when "cell" stands later, as --symptom's value or not.</summary>
    private static bool IsCellBisect(IReadOnlyList<string> args) => args.Count > 1 && args[1].Equals("cell", StringComparison.OrdinalIgnoreCase);

    /// <summary>An object-level cell bisect (bisect objects CELL ..., PORTS P4), "objects" in any case as the first word after
    /// bisect, or anywhere among bisect's words when an option comes first ("bisect --state x objects ..."). Every step writes:
    /// --start / --good / --bad / --stop change the hunt, --out writes a round plugin anywhere, and even --status (and the
    /// bare form) saves its --state file again. The window refuses it whole; it stays on the command line.</summary>
    private static bool IsObjectBisect(IReadOnlyList<string> args) =>
        args.Count > 1 && args[0] == "bisect" && (args[1].Equals("objects", StringComparison.OrdinalIgnoreCase) ||
            args[1].StartsWith("--", StringComparison.Ordinal) && BisectWords(args).Contains("objects", StringComparer.OrdinalIgnoreCase));

    /// <summary>The options of bisect's session compare that take a value: their value is never a subcommand.</summary>
    private static readonly IReadOnlySet<string> BisectValued = new HashSet<string> { "--good", "--bad", "--symptom" };

    /// <summary>bisect's words after the command that are neither an option nor the value of a session compare option
    /// ("bisect --good A --bad B --symptom cell" has none; "bisect --state x cell status" has x, cell, status).</summary>
    private static List<string> BisectWords(IReadOnlyList<string> args)
    {
        var words = new List<string>();
        for (var i = 1; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) words.Add(args[i]);
            else if (BisectValued.Contains(args[i]) && i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) i++;
        }
        return words;
    }

    /// <summary>MO2's lists are read by mo2 status / check / changes / list, and by mo2 set / undo without --apply (the preview);
    /// set / undo with --apply, begin, end and rollback change them or the lock: writes (lane concordwrite1221).</summary>
    private static bool FixItWrite(IReadOnlyList<string> args, string? verb) =>
        args[0] == "fixit" && (verb is null or "links" or "undo") && HasApply(args);

    private static bool Mo2Read(IReadOnlyList<string> args, string? verb) =>
        args[0] == "mo2" && verb is { } sub &&
        (sub is "status" or "check" or "changes" or "list" || sub is "set" or "undo" && !HasApply(args));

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
    internal static IEnumerable<string> NavmeshReadSubs => NavmeshReads;
    internal static IEnumerable<(string Cmd, string Sub, IEnumerable<string> Options)> ShapedLines =>
        Shapes.Select(s => (s.Key.Cmd, s.Key.Sub, s.Value.Flags.Concat(s.Value.Valued)));

    /// <summary>Words that make a check command a write wherever they appear among its bare words (a save named "clean"
    /// then needs a token too: on the safe side, since the host cannot know which option takes a value).</summary>
    private static readonly IReadOnlyDictionary<string, string[]> WriteSubs = new Dictionary<string, string[]>
    {
        ["crashes"] = ["verdict"],
        ["saves"] = ["clean"],
        // since-good reads (the ledger, the good marks, the game's logs, the profile's lists); mark-good appends a mark and
        // keeps a copy of the profile's lists: a write
        // repair appends correcting entries (only --dry-run is a preview: DryRunRead)
        ["ledger"] = ["record", "import", "mark-good", "repair"],
        ["ignore"] = ["add", "remove"],
    };

    /// <summary>Options only the host sets.</summary>
    private static readonly IReadOnlySet<string> HostOptions = new HashSet<string> { "--workspace", "--instance", "--profile", "--no-default", "--default-if-none", "--resaver", "--progress" };

    /// <summary>One window command's exact shape: how many words follow the subcommand, the options without a value, the
    /// options with one (each value checked by ValueAllowed), and what each word must be.</summary>
    private sealed record Shape(int Words, string[] Flags, string[] Valued, Func<string, bool>? Word = null);

    /// <summary>The Wave 1-2 commands the window runs (lane concord_desktop_wave2_ui), word for word: anything else of
    /// theirs (another subcommand, an option the window has no use for, a path the host has not checked: --dir,
    /// --my-games, --eslifier, --output, --xedit, --launch) is refused, so a changed page cannot reach past the cards.
    /// itm apply (xEdit cleans a copy into its own new mod folder) and eslifier open --launch (the hand-off: starts ESLifier)
    /// are writes behind the dialog's token since lane w021-winwrite.</summary>
    private static readonly IReadOnlyDictionary<(string Cmd, string Sub), Shape> Shapes = new Dictionary<(string, string), Shape>
    {
        [("ledger", "since-good")] = new(0, ["--json"], ["--since"]),
        [("ledger", "mark-good")] = new(0, [], ["--note"]),
        [("wontstart", "off")] = new(0, ["--json", "--apply"], ["--plugin", "--needs", "--sha"]),
        [("eslifier", "slots")] = new(0, ["--json", "--no-save", "--no-dlls"], ["--save"]),
        [("eslifier", "find")] = new(0, ["--json"], []),
        [("eslifier", "check")] = new(0, ["--json"], []),
        [("itm", "status")] = new(0, ["--json"], []),
        [("itm", "check")] = new(0, ["--json"], []),
        [("itm", "plan")] = new(1, ["--json"], [], PluginName),
        [("itm", "undo")] = new(1, [], [], PluginName),
        // lane w021-winwrite: the clean itself (a token; no --xedit / --timeout: the CLI finds xEdit) and the ESLifier hand-off
        [("itm", "apply")] = new(1, [], [], PluginName),
        [("eslifier", "open")] = new(0, ["--launch"], []),
        [("darkface", "status")] = new(0, ["--json", "--all"], []),
        [("darkface", "explain")] = new(1, ["--json"], [], NpcName),
        [("darkface", "plan")] = new(0, ["--json"], ["--mod"]),
        [("darkface", "apply")] = new(0, [], ["--mod"]),
        [("darkface", "undo")] = new(0, [], []),
        // the Wave 3-4 cards (lane concord_desktop_wave3_ui). The crash loop's and the cell bisect's subcommand is their
        // second word (crash loop status, bisect cell status). No --store / --dir / --state / --my-games: the window
        // reads the list's own files only. crash loop track takes a log by the name the crash check gave it; the cell
        // bisect's steps write its state file alone (a token), and the user switches the plugins.
        [("crash", "loop status")] = new(0, ["--json"], []),
        [("crash", "loop plan")] = new(0, ["--json"], []),
        [("crash", "loop verify")] = new(0, ["--json"], ["--sessions"]),
        [("crash", "loop checkin")] = new(0, ["--json"], ["--note"]),
        [("crash", "loop track")] = new(0, [], ["--crash-log", "--fix"]),
        [("health", "plan")] = new(0, ["--json"], []),
        [("bisect", "cell status")] = new(0, ["--json"], []),
        [("bisect", "cell init")] = new(0, [], ["--cell", "--candidates"]),
        [("bisect", "cell record")] = new(0, [], ["--verdict"]),
        [("bisect", "cell abort")] = new(0, [], []),
        // the xEdit Checks card (lane concord_xfix_ui): the six read-only xEdit ports by their short names, a report or with
        // --plan the override patch's preview (houseCARL manifests in the list's own xfix\<port>\<stamp>\ folder; no
        // plugin is written). Missing Assets only reports (the CLI refuses its --plan). No --apply / --dry-run / --out /
        // --plugins and no tuning options: applying a patch, and the opt-in relevel, stay on the command line (XfixRefusal).
        [("xfix", "assets")] = new(0, ["--json"], []),
        [("xfix", "stacked")] = new(0, ["--json", "--plan"], []),
        [("xfix", "keywords")] = new(0, ["--json", "--plan"], []),
        [("xfix", "gear")] = new(0, ["--json", "--plan"], []),
        [("xfix", "zrange")] = new(0, ["--json", "--plan"], []),
        [("xfix", "udr")] = new(0, ["--json", "--plan"], []),
        // the window's Apply buttons (lane w021-winwrite): xfix write PORT previews the patch (state\xfix-write\ only), with
        // --apply it writes it into a new mod folder (a token); changes lists them; undo ID previews, --apply undoes (a
        // token). Relevel only as "write relevel --opt-in-relevel" (XfixRefusal), the window's explicit switch.
        [("xfix", "write")] = new(1, ["--json", "--apply", "--opt-in-relevel"], [], XfixWritePort),
        [("xfix", "changes")] = new(0, ["--json"], []),
        [("xfix", "undo")] = new(1, ["--apply", "--all"], [], XfixId),
        // the Maintenance page's Recipes part: plan previews the recipe file the user picked, apply writes exactly that
        // preview (a token), undo ID previews, with --apply it undoes (a token)
        [("recipe", "plan")] = new(0, ["--json"], ["--file"]),
        [("recipe", "apply")] = new(0, ["--json"], []),
        [("recipe", "list")] = new(0, ["--json"], []),
        [("recipe", "undo")] = new(1, ["--apply"], [], RecipeId),
        // its Plugin update part: OURS is a plugin name of the list, NEW / --old / --map files the user picked. write
        // without --yes previews, with it writes a new patch plugin in its own new mod folder (a token). undo ID acts at
        // once (a token), --dry-run previews. --in-place, --esl and --allow-overwrite stay on the command line.
        [("plugin", "update")] = new(2, ["--json"], ["--old", "--map"]),
        [("plugin", "write")] = new(2, ["--json", "--yes"], ["--old", "--map"]),
        [("plugin", "changes")] = new(0, ["--json"], []),
        [("plugin", "undo")] = new(1, ["--dry-run"], [], XfixId),
        // the Hotkeys page's Change key (lane w022-hotkeychange): set / undo / reapply preview, with --apply they write (a
        // token); changes lists them. The key goes over as its number, the setting as the id hotkeys-summary.json names.
        [("hotkeys", "")] = new(0, [], []),
        [("hotkeys", "set")] = new(1, ["--json", "--apply"], ["--code"], HotkeySetting),
        [("hotkeys", "changes")] = new(0, ["--json"], []),
        [("hotkeys", "undo")] = new(1, ["--apply"], ["--changed"], XfixId),
        [("hotkeys", "reapply")] = new(0, ["--json", "--apply"], []),
        // All settings (lane w023-settings): page reads the list; change / undo / reapply preview, with --apply they write
        // (a token); export writes state\my-settings.json, compare reads one file the user picked
        [("settings", "page")] = new(0, ["--json"], []),
        [("settings", "change")] = new(1, ["--json", "--apply"], ["--value"], SettingId),
        [("settings", "changes")] = new(0, ["--json"], []),
        [("settings", "undo")] = new(1, ["--apply"], ["--changed"], XfixId),
        // My Concord patches (lane refreshall): status and changes read, refresh and undo are previews without --apply
        [("patches", "status")] = new(0, ["--json"], []),
        [("patches", "refresh")] = new(0, ["--apply", "--run-xedit"], ["--shown"]),
        [("patches", "changes")] = new(0, ["--json"], []),
        [("patches", "undo")] = new(1, ["--apply"], [], XfixId),
        [("settings", "reapply")] = new(0, ["--json", "--apply"], []),
        [("settings", "export")] = new(0, ["--json"], []),
        [("settings", "compare")] = new(0, ["--json"], ["--file"]),
        // the Record clashes page (lane w022-clash-page): the mods as "A;B", a card or a record as the rows name them
        [("clashes", "read")] = new(0, ["--force", "--json"], ["--mod"]),
        [("clashes", "mods")] = new(0, ["--json"], []),
        [("clashes", "status")] = new(0, ["--json"], []),
        [("clashes", "decide")] = new(1, [], ["--mod", "--card", "--record"], w => w is "fine" or "later" or "clear"),
        // "Put mine back": a preview (state\record-clashes.fix.json), with --yes the patch in its own mod folder; undo: xfix undo
        [("clashes", "fix")] = new(0, ["--dry-run", "--yes", "--drop", "--allow-overwrite", "--json"], ["--mod", "--card", "--record"]),
        // "Put lost land back": the same two steps; pick answers for one mod, one cell or both
        [("land", "look")] = new(0, ["--dry-run", "--yes", "--allow-overwrite", "--json"], []),
        [("land", "pick")] = new(0, ["--use", "--keep", "--clear", "--json"], ["--mod", "--cell"]),
        [("land", "status")] = new(0, ["--json"], []),
    };

    /// <summary>Commands whose every window use is in Shapes; of ledger only since-good and mark-good are (its other
    /// subcommands keep their own rules).</summary>
    private static readonly IReadOnlySet<string> ShapedCommands = new HashSet<string> { "eslifier", "itm", "darkface", "crash", "xfix", "recipe", "plugin", "hotkeys", "settings", "clashes", "land" };

    /// <summary>The xEdit ports the window runs, all reads (see Shapes).</summary>
    private static readonly IReadOnlySet<string> XfixReads = new HashSet<string> { "assets", "stacked", "keywords", "gear", "zrange", "udr" };

    /// <summary>The ports `xfix write` takes from the window, as the CLI's short names (lower case only).</summary>
    private static readonly IReadOnlySet<string> XfixWritePorts = new HashSet<string>(StringComparer.Ordinal) { "stacked", "keywords", "gear", "zrange", "udr", "relevel" };

    private static bool XfixWritePort(string s) => XfixWritePorts.Contains(s);

    /// <summary>An xfix patch's undo id as `xfix changes` names it: yyyyMMdd-HHmmss-xxxx.</summary>
    private static bool XfixId(string s) => System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{8}-\d{6}-[0-9a-f]{4}$");

    /// <summary>The window's patch writers (lane w021-winwrite): "xfix write ..." or "xfix undo ...", the word second and
    /// lower case.</summary>
    private static bool XfixWriter(IReadOnlyList<string> args) => args.Count > 1 && args[1] is "write" or "undo";

    /// <summary>A recipe apply's undo id as `recipe list` names it: yyyyMMdd-HHmmss-fff.</summary>
    private static bool RecipeId(string s) => System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{8}-\d{6}-\d{3}\z");

    private static bool HasYes(IReadOnlyList<string> args) => args.Skip(1).Any(a => a.Split('=')[0].Equals("--yes", StringComparison.OrdinalIgnoreCase));

    /// <summary>A file named by its whole path (C:\...), with one of these endings: no "..", no device or network path.</summary>
    private static bool FilePath(string s, params string[] endings) =>
        s.Length is > 3 and <= 1024 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] is '\\' or '/' && s.IndexOf(':', 2) < 0 &&
        !s.Contains("..", StringComparison.Ordinal) && !s.Any(char.IsControl) && endings.Any(e => s.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] PluginEndings = [".esp", ".esm", ".esl"];

    private static readonly string[] SettingsEndings = [".json", ".ini", ".toml", ".yaml", ".yml", ".xml"];

    /// <summary>The files a recipe, plugin or settings line names (recipe plan --file; plugin update / write's NEW, --old, --map; settings compare --file): the
    /// host runs the line only when the user picked each of them in its own file dialog.</summary>
    public static List<string> PickedFiles(IReadOnlyList<string> args)
    {
        var files = new List<string>();
        if (args.Count == 0 || args[0] is not ("recipe" or "plugin" or "settings")) return files;
        var words = 0;
        for (var i = 1; i < args.Count; i++)
        {
            var a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal))
            {
                if (args[0] == "plugin" && ++words == 3) files.Add(a);
                continue;
            }
            var eq = a.IndexOf('=');
            if ((eq > 0 ? a[..eq] : a) is not ("--file" or "--old" or "--map")) continue;
            if (eq > 0) files.Add(a[(eq + 1)..]);
            else if (i + 1 < args.Count) files.Add(args[++i]);
        }
        return files;
    }

    private static bool HasApply(IReadOnlyList<string> args) => args.Skip(1).Any(a => a.Split('=')[0].Equals("--apply", StringComparison.OrdinalIgnoreCase));

    /// <summary>Why the window refuses an xfix line before its shape is looked at: --apply on a port writes a patch plugin
    /// through houseCARL, and relevel changes game balance (opt-in only); both stay on the command line wherever their words
    /// stand and in any case (the CLI reads "--APPLY" and "RELEVEL" too). The window's own writers are the exception
    /// (lane w021-winwrite): "xfix write PORT --apply" and "xfix undo ID [--all] --apply" (a token each), and Relevel Gear only
    /// as "xfix write relevel --opt-in-relevel", the window's explicit switch; --opt-in-relevel on anything else is refused.</summary>
    private static string? XfixRefusal(IReadOnlyList<string> args)
    {
        if (!XfixWriter(args) && HasApply(args))
            return "the window does not run 'concord xfix ... --apply': it writes through houseCARL; the window's Apply runs 'concord xfix write PORT --apply' after the preview";
        var relevel = args.Skip(1).Any(a => a.Equals("relevel", StringComparison.OrdinalIgnoreCase));
        var optIn = args.Skip(1).Any(a => a.Split('=')[0].Equals("--opt-in-relevel", StringComparison.OrdinalIgnoreCase));
        var windowRelevel = args.Count > 2 && args[1] == "write" && args[2] == "relevel" && args.Contains("--opt-in-relevel");
        if ((relevel || optIn) && !windowRelevel)
            return "the window does not run 'concord xfix relevel': it changes game balance, so the window writes it only as 'xfix write relevel --opt-in-relevel', behind its switch";
        return null;
    }

    /// <summary>An xfix line the window may run without a token: one of XfixReads, nothing else after it but its options,
    /// and no --apply (CheckShape holds the options to Shapes).</summary>
    private static bool XfixRead(IReadOnlyList<string> args, List<string> bare) =>
        XfixRefusal(args) == null && args.Count > 1 && (bare is [var port] && XfixReads.Contains(port) && args[1] == port
            // the writers' previews (they write state\xfix-write\ and nothing else) and the list of patches written (lane w021-winwrite)
            || bare is ["changes"] && args[1] == "changes"
            || bare is ["write" or "undo", _] && XfixWriter(args) && !HasApply(args));

    /// <summary>Commands of which only some subcommands are in Shapes (the others keep their own rules): ledger since-good /
    /// mark-good, health plan, bisect cell.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> PartlyShaped = new Dictionary<string, string[]>
    {
        ["ledger"] = ["since-good", "mark-good"],
        ["health"] = ["plan"],
        ["bisect"] = ["cell"],
        ["wontstart"] = ["off"],
        ["patches"] = ["status", "refresh", "changes", "undo"],
    };

    /// <summary>A key setting's id as hotkeys-summary.json names it ("mcmhelper:...", "config:skse/plugins/x.ini#key",
    /// "skyrimnet:..."): never a drive or a way up.</summary>
    private static bool HotkeySetting(string s) =>
        s.Length <= 400 && !s.Any(char.IsControl) && !s.Contains("..", StringComparison.Ordinal) && s.IndexOf('"') < 0 &&
        s.Split(':', 2) is ["mcmhelper" or "config" or "skyrimnet", { Length: > 0 } rest] && rest[0] is not ('/' or '\\') && !(rest.Length > 1 && rest[1] == ':');

    /// <summary>A setting's id as settings-page.json names it. Only a menu's own ("mcm:Menu|Page|Label#0") is text of the
    /// mod, with quotes and dots in it; the others name a file, so never a drive or a way up.</summary>
    private static bool SettingId(string s) =>
        s.Length <= 1000 && !s.Any(char.IsControl) && s.Split(':', 2) is [{ } kind, { Length: > 0 } rest] && (kind == "mcm" ||
            kind is "mcmhelper" or "config" or "gameini" or "native" && !s.Contains("..", StringComparison.Ordinal) && s.IndexOf('"') < 0 &&
            rest[0] is not ('/' or '\\') && !(rest.Length > 1 && rest[1] == ':'));

    /// <summary>Commands whose subcommand is two words (crash loop status, bisect cell status).</summary>
    private static bool TwoWordSub(string cmd, string sub) => cmd == "crash" || cmd == "bisect" && sub == "cell";

    private static readonly char[] NotInAName = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>A plugin's file name and nothing else: no folder, no drive, no "..".</summary>
    private static bool PluginName(string s) =>
        PlainName(s) && s.Trim() == s && s.Length > 4 &&
        (s.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".esl", StringComparison.OrdinalIgnoreCase));

    /// <summary>An NPC as darkface explain takes it: a form id, "Plugin.esp|01328D", a hex id or an editor id.</summary>
    private static bool NpcName(string s) =>
        s.Trim().Length > 0 && s.Length <= 300 && !s.Any(char.IsControl) && s.IndexOfAny(['\\', '/']) < 0 && !s.Contains("..", StringComparison.Ordinal);

    /// <summary>A mod folder, plugin or save name: one name, never a path.</summary>
    private static bool PlainName(string s) =>
        s.Trim().Length > 0 && s.Length <= 255 && s.IndexOfAny(NotInAName) < 0 && s.Trim('.', ' ').Length > 0 && !s.Any(char.IsControl);

    /// <summary>clashes: --mod is one or, for read, more mod folders ("A;B"; MO2's overwrite as Concord writes it), --card
    /// "loses|look|Plugin.esp|REFR", --record "0A93B4:Skyrim.esm".</summary>
    private static bool ClashValue(string option, string value) => option switch
    {
        "--mod" => value.Split(';') is var mods && mods.All(m => m == "<overwrite>" || PlainName(m)),
        "--card" => value.Split('|') is ["loses" or "wins", "look" or "wanted" or "harmless", var plugin, { Length: 4 } type] && PlainName(plugin) &&
                    type.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_'),
        "--record" => value.Length > 7 && value[6] == ':' && value[..6].All(char.IsAsciiHexDigit) && PlainName(value[7..]),
        _ => false,
    };

    /// <summary>One answer about lost land: a mod by its plain name, cells as the page got them (0354EE:Skyrim.esm;...).</summary>
    private static bool LandValue(string option, string value) => option == "--mod" ? PlainName(value) && !value.Contains(';') : value.Split(';').All(c => ClashValue("--record", c));

    /// <summary>A crash log as crashes.json names it, relative to the folder that check read ("Crashlogs/2026-12-22-21-04-11.log").</summary>
    private static bool CrashLogName(string s) =>
        s.Length is > 4 and <= 300 && s[0] is not ('/' or '\\') && s.IndexOfAny([':', '"', '<', '>', '|', '?', '*']) < 0 && !s.Any(char.IsControl) &&
        !s.Contains("..", StringComparison.Ordinal) && (s.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));

    private static bool ValueAllowed(string cmd, string option, string value) => option switch
    {
        // a mark id, "good", a ledger entry id, a session id or a time (HH:mm, yyyy-MM-dd HH:mm): never a path
        "--since" => value.Trim().Length > 0 && value.Length <= 64 && value.IndexOfAny(['\\', '/']) < 0 && !value.Any(char.IsControl),
        "--note" => value.Length <= 500 && !value.Any(char.IsControl),
        "--save" or "--mod" => PlainName(value),
        "--plugin" or "--needs" => PluginName(value),
        // the code of a preview (Mo2Edit.Token, PatchReport.Key)
        "--sha" or "--shown" => value.Length == 16 && value.All(char.IsAsciiHexDigit),
        // the code of an undo whose file was written since
        "--changed" => value.Length == 12 && value.All(char.IsAsciiHexDigitLower),
        "--crash-log" => CrashLogName(value),
        // what the user did about a crash, the place a bisect is about: one line
        "--fix" or "--cell" => value.Trim().Length > 0 && value.Length <= 300 && !value.Any(char.IsControl),
        "--candidates" => value.Length <= 20000 && value.Split(value.Contains(';') ? ';' : ',').All(p => PluginName(p.Trim())),
        "--verdict" => value is "clean" or "crash" or "timeout",
        // an SKSE key code
        "--code" => int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var code) && code is >= 1 and <= 281,
        // how many clean runs make a crash fix count as resolved
        "--sessions" => int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var k) && k is >= 1 and <= 99,
        // files the user picked (PickedFiles)
        "--file" => FilePath(value, cmd == "settings" ? SettingsEndings : [".json"]),
        // a setting's new value: one line; Concord checks that it fits the setting
        "--value" => !Concord.Core.SkyrimNet.SecretShape.In(value) && value.Trim().Length > 0 && value.Length <= 300 && !value.StartsWith("--", StringComparison.Ordinal) && !value.Any(char.IsControl),
        "--old" => FilePath(value, PluginEndings),
        "--map" => FilePath(value, ".csv"),
        _ => false,
    };

    /// <summary>Refuses a Wave 1-2 command line that is not one of Shapes, word for word (see there).</summary>
    private static void CheckShape(IReadOnlyList<string> args)
    {
        if (args[0] == "place") { PlacePolicy.Check(args); return; }
        var cmd = args[0];
        var sub = args.Count > 1 ? args[1] : "";
        if (PartlyShaped.TryGetValue(cmd, out var shapedSubs))
        {
            // an option before the subcommand would slip past its shape ("health --my-games X plan"); for bisect a session
            // compare option's value is not a subcommand ("bisect --good A --bad B --symptom cell" compares two sessions)
            if (sub.StartsWith("--", StringComparison.Ordinal) && (cmd == "bisect"
                    ? BisectWords(args).Any(w => shapedSubs.Contains(w, StringComparer.OrdinalIgnoreCase))
                    : args.Skip(2).Any(shapedSubs.Contains)))
                throw new BridgeError("refused", $"the window puts 'concord {cmd}' options after the subcommand");
            // the CLI takes "bisect CELL ..." as a cell bisect too: such a line goes on to its shape (and is refused there,
            // the shapes being lower case)
            if (!shapedSubs.Contains(sub) && !(cmd == "bisect" && IsCellBisect(args))) return;
        }
        else if (!ShapedCommands.Contains(cmd)) return;
        var first = 2;
        if (TwoWordSub(cmd, sub))
        {
            sub = args.Count > 2 ? sub + " " + args[2] : sub;
            first = 3;
        }
        if (!Shapes.TryGetValue((cmd, sub), out var shape))
            throw new BridgeError("refused", $"the window does not run 'concord {cmd}{(sub.Length > 0 ? " " + sub : "")}'");
        var words = new List<string>();
        for (var i = first; i < args.Count; i++)
        {
            var a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal))
            {
                words.Add(a);
                continue;
            }
            var eq = a.IndexOf('=');
            var name = eq > 0 ? a[..eq] : a;
            if (eq < 0 && shape.Flags.Contains(name)) continue;
            if (!shape.Valued.Contains(name)) throw new BridgeError("refused", $"the window does not pass {name} to 'concord {cmd} {sub}'");
            var value = eq > 0 ? a[(eq + 1)..] : i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
            if (value == null || !(cmd == "clashes" ? ClashValue(name, value) && (sub == "read" || name != "--mod" || !value.Contains(';')) : cmd == "land" ? LandValue(name, value) : ValueAllowed(cmd, name, value))) throw new BridgeError("refused", $"{name} needs a plain value for 'concord {cmd} {sub}'");
        }
        if (words.Count != shape.Words)
            throw new BridgeError("refused", $"'concord {cmd} {sub}' takes {(shape.Words == 0 ? "no name" : shape.Words == 1 ? "one name" : "a plugin name and a file")} from the window");
        if (cmd == "plugin" && shape.Words == 2 && !(PluginName(words[0]) && FilePath(words[1], PluginEndings)))
            throw new BridgeError("refused", $"'concord {cmd} {sub}' takes a plugin's plain name and the update's plugin file from the window");
        if (shape.Word != null && !words.All(shape.Word)) throw new BridgeError("refused", $"'concord {cmd} {sub}' takes a plain name from the window, never a path");
    }

    /// <summary>Commands the window never runs (the MCP server is for AI apps; it would never end).</summary>
    private static readonly IReadOnlySet<string> Refused = new HashSet<string> { "mcp" };

    /// <summary>The steps that report progress lines with M3: every step the window runs (a step without them showed no
    /// count and no fresh line for minutes; the owner's 0.2.0 test, 22 Dec).</summary>
    private static readonly IReadOnlySet<string> Long = new HashSet<string> { "extract", "records", "hccheck", "saves", "updates", "menus", "inventory",
        "deps", "loot", "nexus", "crashes", "dlls", "cosave", "which", "test", "takeout", "place" };

    public static bool NeedsToken(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return true;
        var cmd = args[0];
        var bare = args.Skip(1).Where(a => !a.StartsWith("--")).ToList();
        var verb = Verb(args);
        if (DryRunRead(args, verb)) return false;
        // redo apply / undo (lane w021-redo): without --yes a preview (state\redo-apply.*) or the list; --yes writes mod files
        if (cmd == "redo" && verb is "apply" or "undo") return HasYes(args);
        if (cmd == "recipe") return !(verb is "plan" or "list" || verb == "undo" && !HasApply(args));
        if (cmd == "plugin") return !(verb is "update" or "changes" || verb == "write" && !HasYes(args) || verb == "undo" && args.Contains("--dry-run"));
        if (cmd == "clashes" && verb == "fix" || cmd == "land" && verb == "look") return HasYes(args);
        // My Concord patches: without --apply only state\patch-refresh.json (the other patches commands follow CheckSubs)
        if (cmd == "patches" && args.Count > 1 && args[1] is "status" or "refresh" or "changes" or "undo") return HasApply(args);
        if (CheckSubs.TryGetValue(cmd, out var reads))
        {
            // tools without a subcommand lists them (tools set / forget change where Concord looks: writes)
            if (cmd == "tools" && bare.Count == 0) return false;
            return verb == null || !reads.Contains(verb);
        }
        // connect --dry-run / --print only shows the change
        if (cmd == "connect") return !args.Any(a => a is "--dry-run" or "--print");
        // logs fix X only shows the lines to set (Concord writes no INI; the CLI refuses --apply): a read
        if (cmd == "logs" && verb == "fix") return false;
        // words after a leading option may be that option's value: not sure, so a write (Verb)
        if (cmd is "navmesh" or "crash" && verb == null && bare.Count > 0) return true;
        if (cmd == "navmesh") return !NavmeshRead(bare);
        if (cmd == "crash") return !CrashLoopRead(bare);
        if (cmd == "bisect" && IsCellBisect(args) && CellBisectWrite(bare)) return true;
        if (IsObjectBisect(args)) return true;
        if (cmd == "fixit") return FixItWrite(args, verb);
        if (cmd == "wontstart") return HasApply(args);
        if (cmd == "xfix") return !XfixRead(args, bare);
        // the Hotkeys page's Change key: its previews write only state\hotkey-set\
        if (cmd == "hotkeys") return HasApply(args);
        // All settings: its own verbs preview without --apply (settings set, the command line's, stages a mod)
        if (cmd == "settings") return HasApply(args) || !Shapes.ContainsKey((cmd, args.Count > 1 ? args[1] : ""));
        if (!Checks.Contains(cmd)) return true;
        return WriteSubs.TryGetValue(cmd, out var writes) && bare.Any(writes.Contains);
    }

    /// <summary>patches find: patches between mods of the list, the Find patches page's search.</summary>
    private static bool IsPatchesFind(IReadOnlyList<string> args) => args.Count > 1 && args[0] == "patches" && args[1] == "find";

    /// <summary>The whole command line and environment for one run.</summary>
    public static (List<string> Argv, Dictionary<string, string?> Env) Build(IReadOnlyList<string> pageArgs, RunContext ctx)
    {
        if (pageArgs.Count == 0 || string.IsNullOrWhiteSpace(pageArgs[0])) throw new BridgeError("bad-field", "run needs a command");
        var cmd = pageArgs[0];
        if (Refused.Contains(cmd)) throw new BridgeError("refused", $"the window does not run 'concord {cmd}'");
        // the NAVI patch writes a new plugin wherever --out names: the command line's alone
        // (wherever its words stand: the CLI takes "navmesh nvpp --plugins A,B patch" too)
        if (cmd == "navmesh" && pageArgs.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList() is var nw && nw.Contains("nvpp") && nw.Contains("patch"))
            throw new BridgeError("refused", "the window does not run 'concord navmesh nvpp patch': it writes a plugin, so it runs on the command line");
        if (cmd == "xfix" && XfixRefusal(pageArgs) is { } xfixWhy) throw new BridgeError("refused", xfixWhy);
        if (IsObjectBisect(pageArgs))
            throw new BridgeError("refused", "the window does not run 'concord bisect objects': it writes its hunt's state file and round plugins, so it runs on the command line");
        if (IsNexusLookup(pageArgs) && pageArgs.FirstOrDefault(a => WhamExeOptions.Contains(a.Split('=')[0])) is { } whamOpt)
            throw new BridgeError("refused", $"{whamOpt.Split('=')[0]} runs WHAM's own program: the window uses Concord's own Nexus lookup (WHAM's program stays on the command line)");
        // an older concord.exe reads "nexus find-file" as the Nexus facts run and asks for every mod's page
        if (IsNexusLookup(pageArgs) && !ctx.Has(Capability.NexusLookup))
            throw new BridgeError("cli-too-old", "this concord.exe cannot look up Nexus itself; update Concord's main files");
        // an older concord.exe reads "hotkeys set ..." as the plain table
        if (cmd == "hotkeys" && pageArgs.Count > 1 && !ctx.Has(Capability.HotkeysSet))
            throw new BridgeError("cli-too-old", "this concord.exe cannot change a key yet; update Concord's main files");
        if (cmd == "settings" && !ctx.Has(Capability.SettingsPage))
            throw new BridgeError("cli-too-old", "this concord.exe has no page of all settings yet; update Concord's main files");
        if (cmd == "tools" && pageArgs.Skip(1).FirstOrDefault(a => !a.StartsWith("--")) is "newer" or "update" or "back")
        {
            if (!ctx.Has(Capability.ToolsUpdate))
                throw new BridgeError("cli-too-old", "this concord.exe cannot update helper programs yet; update Concord's main files");
            if (pageArgs.Any(a => a.Split('=')[0] == "--online"))
                throw new BridgeError("refused", "the window gives --online itself, after your yes");
        }
        if (IsPatchesFind(pageArgs))
        {
            if (!ctx.Has(Capability.FindPatches))
                throw new BridgeError("cli-too-old", "this concord.exe cannot look for patches between mods yet; update Concord's main files");
            // --online is the user's yes: only the Internet question gives it (below), never a page
            if (pageArgs.Skip(2).FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal) && a is not ("--refresh" or "--json")) is { } findOpt)
                throw new BridgeError("refused", $"the window does not run 'concord patches find' with {findOpt.Split('=')[0]}");
        }
        if (pageArgs.FirstOrDefault(a => HostOptions.Contains(a.Split('=')[0])) is { } own)
            throw new BridgeError("refused", $"{own.Split('=')[0]} is set by the window itself");
        CheckShape(pageArgs);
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
        // the button goes into the Mod Organizer of the list the window shows; the page cannot name another folder
        if (cmd == "connect" && pageArgs.Skip(1).FirstOrDefault(a => !a.StartsWith("--")) == "mo2")
            argv.AddRange(["--instance", ws?.Instance ?? throw new BridgeError("no-workspace", "pick a Mod Organizer profile first")]);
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
        // the yes was given in the window (Allow, or "Allow this time"); without it the CLI would not ask Nexus
        else if (IsPatchesFind(pageArgs) || cmd == "tools" && sub == "newer") argv.Add("--online");
        if ((cmd is "saves" or "takeout") && ctx.ReSaver is { Length: > 0 } resaver) argv.AddRange(["--resaver", resaver]);
        if ((Long.Contains(cmd) || LongSub(cmd, sub)) && ctx.Has(Capability.ProgressJsonl)) argv.AddRange(["--progress", "jsonl"]);

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["CONCORD_UTF8"] = "1",
            // a JSON answer on one line: every line is a message to the page (OneLineJson)
            ["CONCORD_JSON"] = "line",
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

    /// <summary>Long steps of an otherwise short command: a test run in the game, a tool's unpack, a read of every plugin.</summary>
    private static bool LongSub(string cmd, string? sub) => cmd == "devbench" && sub == "run" || cmd == "tools" && sub is "install" or "get" or "update" or "back" || cmd == "clashes" && sub is "read" or "fix" || cmd == "land" && sub == "look";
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
    public const string HotkeysSet = "hotkeys-set";          // the Hotkeys page's Change key: hotkeys set / changes / undo / reapply (lane w022-hotkeychange)
    public const string ToolsUpdate = "tools-update";        // 0.2.4: tools newer / update / back
    public const string ToolsOff = "tools-off";              // 0.2.2: tools off / on housecarl (lane nohousecarl)
    public const string SettingsPage = "settings-page";      // 0.2.2: settings page / change / changes / undo / reapply / export / compare (lane w023-settings)
    public const string FindPatches = "find-patches";        // 0.2.3: patches find (lane nexus1)
    public const string OwnData = "workspace-fresh";         // 0.2.2: workspace fresh / remove-data --json (lane startfresh_1224)
}
