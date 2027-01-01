using Concord.Core.Deps;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord &lt;command&gt; [options]
///   init       --instance DIR [--profile NAME] [--workspace DIR]   create / reopen the workspace for a profile
///   inventory  [--workspace DIR]   virtual Data + fingerprints + what changed since the last run
///   deps       [--workspace DIR]   dependency graph + health (missing masters, unlinked scripts, orphan events)
///   status     [--workspace DIR]   summary of the last runs
/// Without --workspace, a command that only reads uses &lt;instance&gt;\Concord\&lt;profile&gt; of the last 'init' (remembered
/// in %LOCALAPPDATA%\Concord\last-workspace.txt); a command that writes refuses (ProgramNoPlace.cs).</summary>
public static partial class Program
{
    public static int Main(string[] args)
    {
        // double-clicked in Explorer: open the window instead of a console that closes at once (ProgramDoubleClick.cs)
        if (DoubleClicked(args) is { } clicked) return clicked;
        // a child run of the MCP server, or output piped / sent to a file: read as UTF-8 whatever the console code page is
        // (else mod and profile names with ü or 日本 come out as ? and get quoted back wrong)
        if (Environment.GetEnvironmentVariable("CONCORD_UTF8") == "1" || Console.IsOutputRedirected || Console.IsErrorRedirected)
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            if (args.Length > 0 && args[0] == "mcp") return McpServer.Run();
            OneLineJson.UseIfAsked();
            return Dispatch(args);
        }
        // a console window: UTF-8 for this run too (Windows 10+ consoles draw it), and the window's own code page back
        // afterwards - setting it changes the code page of the whole cmd / PowerShell window
        var before = Console.OutputEncoding;
        try
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            if (args.Length > 0 && args[0] == "mcp") return McpServer.Run();
            return Dispatch(args);
        }
        finally
        {
            try { Console.OutputEncoding = before; } catch (IOException) { }
        }
    }

    /// <summary>Every command: its name and how it runs, given the whole command line and its parsed options.</summary>
    internal static readonly Dictionary<string, Func<string[], Dictionary<string, string>, int>> Commands = new()
    {
        ["init"] = (args, opts) => Init(opts),
        ["inventory"] = (args, opts) => RunInventory(OpenWorkspace(opts)),
        ["deps"] = (args, opts) => RunDeps(OpenWorkspace(opts)),
        ["extract"] = (args, opts) => RunExtract(OpenWorkspace(opts), opts.ContainsKey("force")),
        ["pex"] = (args, opts) => InspectPex(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["records"] = (args, opts) => RunRecords(OpenWorkspace(opts), opts.ContainsKey("force")),
        ["status"] = (args, opts) => Status(OpenWorkspace(opts), opts.ContainsKey("json")),
        ["ignore"] = (args, opts) => Ignore(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts.ContainsKey("force")),
        ["profile"] = (args, opts) => RunProfile(OpenWorkspace(opts)),
        ["jobs"] = (args, opts) => RunJobs(OpenWorkspace(opts)),
        ["map"] = (args, opts) => RunMap(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["facts"] = (args, opts) => RunFacts(OpenWorkspace(opts), Positional(args.Skip(1).ToArray())),
        ["menus"] = (args, opts) => RunMenus(OpenWorkspace(opts)),
        ["sheet"] = (args, opts) => RunSheet(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["ask"] = (args, opts) => RunAsk(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["hotkeys"] = (args, opts) => RunHotkeys(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["keys"] = (args, opts) => RunKeys(Positional(args.Skip(1).ToArray())),
        ["skyrimnet"] = (args, opts) => RunSkyrimNet(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["decide"] = (args, opts) => Positional(args.Skip(1).ToArray()) is ["show"] && opts.ContainsKey("json") ? RunDecisionsJson(OpenWorkspace(opts)) : RunDecide(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts.ContainsKey("dry-run"), opts.ContainsKey("all"), opts.GetValueOrDefault("batch")),
        ["patch-test"] = (args, opts) => PatchTest(Positional(args.Skip(1).ToArray()), opts),
        ["deliver"] = (args, opts) => RunDeliver(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["bridge"] = (args, opts) => RunBridge(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["chronicle"] = (args, opts) => RunChronicle(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["update"] = (args, opts) => RunUpdate(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["verify"] = (args, opts) => RunVerify(OpenWorkspace(opts), opts),
        ["setup"] = (args, opts) => opts.ContainsKey("apps-only") ? RunSetupApps(opts)
            : opts.ContainsKey("json") || opts.ContainsKey("mode") || opts.ContainsKey("apps")
            ? RunSetupChecklist(OpenWorkspace(opts), opts) : RunSetup(OpenWorkspace(opts)),
        ["instances"] = (args, opts) => RunInstances(Positional(args.Skip(1).ToArray()), opts),
        ["connect"] = (args, opts) => RunConnect(Positional(args.Skip(1).ToArray()), opts),
        ["capabilities"] = (args, opts) => RunCapabilities(opts),
        ["crashes"] = (args, opts) => RunCrashes(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["crash"] = (args, opts) => RunCrashLoop(Positional(args.Skip(1).ToArray()), opts),
        ["loot"] = (args, opts) => RunLoot(OpenWorkspace(opts)),
        ["lightid"] = (args, opts) => RunLightId(OpenWorkspace(opts), opts),
        ["lost"] = (args, opts) => RunLost(OpenWorkspace(opts), opts),
        ["hccheck"] = (args, opts) => RunHcCheck(OpenWorkspace(opts), !opts.ContainsKey("errors-only"), opts.ContainsKey("force"),
            !opts.ContainsKey("errors-only") && !opts.ContainsKey("no-faces"), opts.ContainsKey("dialogue")),
        ["darkface"] = (args, opts) => RunDarkFace(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["symptom"] = (args, opts) => RunSymptom(Positional(args.Skip(1).ToArray()), opts),
        ["recipe"] = (args, opts) => RunRecipe(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        // nexus find-file / dependents: the two Nexus lookups (patches wham's, plainer names); they read their own options
        // and open the workspace only to save the answer
        ["nexus"] = (args, opts) => args.Length > 1 && args[1].ToLowerInvariant() is "find-file" or "dependents"
            ? RunNexusLookup(args.Skip(1).ToArray()) : RunNexus(OpenWorkspace(opts), opts.ContainsKey("refresh")),
        ["dlls"] = (args, opts) => RunDlls(OpenWorkspace(opts), opts),
        ["papyrus"] = (args, opts) => Positional(args.Skip(1).ToArray()) is ["lint", ..] ? RunPapyrusLint(OpenWorkspace(opts), opts) : RunPapyrus(OpenWorkspace(opts), opts),
        ["audio"] = (args, opts) => RunAudio(OpenWorkspace(opts)),
        ["cosave"] = (args, opts) => RunCoSave(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["plugin"] = (args, opts) => RunPlugin(Positional(args.Skip(1).ToArray()), opts),
        ["rules"] = (args, opts) => RunRules(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["test"] = (args, opts) => RunTest(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["devbench"] = (args, opts) => RunDevBench(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts, args),
        ["rank"] = (args, opts) => RunRank(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts.ContainsKey("dry-run")),
        ["dossier"] = (args, opts) => RunDossier(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["controls"] = (args, opts) => RunControls(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["which"] = (args, opts) => Which(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["strings"] = (args, opts) => RunStrings(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["report"] = (args, opts) => RunReport(OpenWorkspace(opts), Positional(args.Skip(1).ToArray())),
        ["library"] = (args, opts) => RunLibrary(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["live"] = (args, opts) => RunLive(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["companion"] = (args, opts) => RunCompanion(Positional(args.Skip(1).ToArray()), opts),
        ["tools"] = (args, opts) => RunTools(Positional(args.Skip(1).ToArray()), opts),
        ["workspace"] = (args, opts) => RunWorkspace(Positional(args.Skip(1).ToArray()), opts),
        ["perf"] = (args, opts) => RunPerf(Positional(args.Skip(1).ToArray()), opts),
        ["catalog"] = (args, opts) => RunCatalog(args.Skip(1).ToArray()),
        ["author"] = (args, opts) => RunAuthor(args.Skip(1).ToArray()),
        ["logs"] = (args, opts) => RunLogs(Positional(args.Skip(1).ToArray()), opts),
        ["health"] = (args, opts) => RunHealthCommand(args, opts),
        ["ledger"] = (args, opts) => RunLedger(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["installs"] = (args, opts) => RunInstalls(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["bisect"] = (args, opts) => args.Length > 1 && args[1].Equals("cell", StringComparison.OrdinalIgnoreCase)
            ? RunCellBisect(Positional(args.Skip(2).ToArray()), opts)
            : args.Length > 1 && args[1].Equals("objects", StringComparison.OrdinalIgnoreCase)
                ? RunObjectBisect(Positional(args.Skip(2).ToArray()), opts) : RunBisect(OpenWorkspace(opts), opts),
        ["hooks"] = (args, opts) => RunHooks(OpenWorkspace(opts), opts),
        ["session"] = (args, opts) => RunSession(OpenWorkspace(opts), opts),
        ["saves"] = (args, opts) => RunSaves(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["takeout"] = (args, opts) => RunTakeOut(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["updates"] = (args, opts) => RunUpdates(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["redo"] = (args, opts) => RunRedo(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["pin"] = (args, opts) => RunPin(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["release"] = (args, opts) => RunRelease(Positional(args.Skip(1).ToArray()), opts, args),
        ["upstream"] = (args, opts) => RunUpstream(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["assets"] = (args, opts) => RunAssets(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["eslifier"] = (args, opts) => RunEslifier(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["deploy"] = (args, opts) => RunDeploy(Positional(args.Skip(1).ToArray()), opts),
        ["mo2"] = (args, opts) => RunMo2(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["fixit"] = (args, opts) => RunFixItCommand(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["itm"] = (args, opts) => RunItm(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["launch-check"] = (args, opts) => RunLaunchCheck(OpenWorkspace(opts), opts),
        ["wontstart"] = (args, opts) => RunWontStart(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["settings"] = (args, opts) => RunSettings(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["refs"] = (args, opts) => RunRefs(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["deadkeys"] = (args, opts) => RunDeadKeys(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        ["xfix"] = (args, opts) => Positional(args.Skip(1).ToArray()) is var xa && xa.Count > 0 && IsXfixWrite(xa[0]) ? RunXfixWrite(OpenWorkspace(opts), xa, opts)
            : xa.Count > 0 && IsXfixExtra(xa[0]) ? RunXfixExtra(xa, opts) : RunXfix(opts.ContainsKey("plugins") ? null : OpenWorkspace(opts), xa, opts),
        // search and candidates (stewardpatchsearch1221), wham (stewardwham1221), patch tracking (stewardtrack1221) and
        // patch age (stewardpatchage1221) read their own options and open the workspace only for default paths; local, pool
        // and fomod need the workspace's instance. "review" is shared: review prepare | collect is patch age's, any other
        // review (--snapshot ...) is patch tracking's.
        ["patches"] = (args, opts) =>
        {
            var verb = args.Length > 1 ? args[1].ToLowerInvariant() : "";
            var next = args.Length > 2 ? args[2].ToLowerInvariant() : "";
            string[] Rest() => [verb, .. args.Skip(2)];
            if (verb is "age" || verb == "review" && next is "prepare" or "local" or "housecarl" or "collect") return RunPatchAge(Rest());
            if (PatchTrackVerbs.Contains(verb)) return RunPatchTrack(Rest());
            if (verb is "search" or "candidates") return RunPatchSearch(args);
            if (verb == "wham") return RunWham(args.Skip(2).ToArray());
            if (verb == "find") return RunPatchesFind(OpenWorkspace(opts), Positional(args.Skip(2).ToArray()), opts, DateTime.Now);
            if (verb == "hand" && Concord.Core.Steward.PatchSearch.Mo2HandOver.On) return RunPatchesHand(OpenWorkspace(opts), Positional(args.Skip(2).ToArray()));
            // the patches Concord wrote itself: still right, and a refresh for all of them (lane refreshall)
            if (verb is "status" or "refresh" or "changes" or "undo") return RunOwnPatches(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts);
            return RunPatches(OpenWorkspace(opts), args);
        },
        // one navmesh tree: "navmesh nvpp ..." is the NAVI / NVPP patch (ROADMAP 2.10), it reads the plugin files named and
        // needs no workspace; every other action is the navmesh doctor / bake pre-flight on the workspace's load order
        ["navmesh"] = (args, opts) => Positional(args.Skip(1).ToArray()) is var na && na.Count > 0 && na[0] == "nvpp"
            ? RunNavmeshNvpp(na, opts) : RunNavmesh(OpenWorkspace(opts), na, opts),
        // record clashes: who else changed a mod's records (read, the default), mods, status, decide
        ["clashes"] = (args, opts) => RunClashes(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        // what changed this place: every mod that changes one cell, by kind
        ["place"] = (args, opts) => RunPlace(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
        // put lost land back: the ground a later plugin's old copy hides, and one patch with it
        ["land"] = (args, opts) => RunLand(OpenWorkspace(opts), Positional(args.Skip(1).ToArray()), opts),
    };

    /// <summary>Runs one command. Used by the command line and by the MCP server (which captures what it prints).</summary>
    public static int Dispatch(string[] args)
    {
        // "help CMD", "CMD --help", "CMD -h": that command's lines of the usage text, never a run
        // ("help topic=CMD" too, as the MCP server's help is written)
        var helpFor = args.Length > 1 && args[0] is "help" or "--help" or "-h"
                ? args[1].StartsWith("topic=", StringComparison.OrdinalIgnoreCase) ? args[1][6..] : args[1]
            : args.Length > 1 && args.Skip(1).Any(a => a is "--help" or "-h") ? args[0] : null;
        if (helpFor != null)
        {
            var lines = Usage.Split('\n');
            var shown = new List<string>();
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("  ") || lines[i].StartsWith("   ")) continue;
                // the synopsis (before the description's wide gap): "inventory | deps | extract [--force] | ..." names
                // each command first in its part
                var synopsis = lines[i].Trim();
                if (synopsis.IndexOf("   ", StringComparison.Ordinal) is > 0 and var gap) synopsis = synopsis[..gap];
                // a later part is the first command's subcommand when that command has one of the name ("mo2 begin |
                // check | end | status": mo2's status, not the status command)
                var parts = synopsis.Split(" | ").Select(p => p.Trim().Split(' ')[0]).ToList();
                var subs = Subcommands.GetValueOrDefault(parts[0]);
                if (!parts.Where((p, k) => p == helpFor && (k == 0 || subs == null || !subs.Contains(p))).Any()) continue;
                shown.Add(lines[i]);
                // the lines that continue it (indented deeper)
                while (i + 1 < lines.Length && lines[i + 1].StartsWith("   ")) shown.Add(lines[++i]);
            }
            if (shown.Count == 0) return Fail($"unknown command '{helpFor}' - 'concord help' lists them");
            Console.WriteLine("usage: concord " + string.Join("\n", shown).TrimStart());
            var alsoSub = Subcommands.Where(kv => kv.Value.Contains(helpFor) && kv.Key != helpFor).Select(kv => $"{kv.Key} {helpFor}").Order().ToList();
            if (alsoSub.Count > 0) Console.WriteLine($"  also a subcommand: {string.Join(", ", alsoSub)} ('concord help {alsoSub[0].Split(' ')[0]}')");
            Console.WriteLine("  all commands take [--workspace DIR] (or CONCORD_WORKSPACE); without one, only a command that reads runs, on the last 'init'");
            return 0;
        }
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine($"Concord {Concord.Core.Live.CompanionPackage.ConcordVersion()}");
            Console.WriteLine(Usage);
            return 0;
        }
        if (args[0] is "--version" or "version" or "-v")
        {
            Console.WriteLine($"Concord {Concord.Core.Live.CompanionPackage.ConcordVersion()} (workspace format {Workspace.Version}, .NET {Environment.Version})");
            return 0;
        }
        // before anything looks at the action: the lock, the unnamed workspace and the command itself all go by the same word
        args = ActionFirst(args);
        // an option that needs a value given without one ("concord init --instance") would become the text "true"
        for (var i = 1; i < args.Length; i++)
            if (args[i].StartsWith("--") && ValueOptions.Contains(args[i][2..]) && !TakesValue(args, i) && !SwitchIn(args, args[i][2..]))
                return Fail($"{args[i]} needs a value: concord {args[0]} {args[i]} {ValueHint(args[i][2..])}");
        // an action the command does not have: its list at once, before a workspace or a map context is loaded
        if (args.Length > 1 && Subcommands.TryGetValue(args[0], out var known) && !args[1].StartsWith('-') && !known.Contains(args[1]))
            return Fail($"unknown: concord {args[0]} {args[1]} - use {string.Join(" | ", known)} ('concord help {args[0]}' shows each)");
        var opts = ParseOptions(args.Skip(1).ToArray());
        if (opts.GetValueOrDefault("progress") is { } progressMode && progressMode != "jsonl")
            return Fail($"--progress {progressMode}: the one form is --progress jsonl");
        _command = args[0];
        // per command (the MCP server and the tests run several in one process): JSON progress lines (M3), the cancel file
        // (M15), the offline switch (M17)
        RunLog.Jsonl = opts.ContainsKey("progress") || Environment.GetEnvironmentVariable("CONCORD_PROGRESS") == "jsonl";
        RunLog.Step = args.Length > 1 && Subcommands.TryGetValue(args[0], out var stepSubs) && stepSubs.Contains(args[1]) ? $"{args[0]} {args[1]}" : args[0];
        Offline.Forced = opts.ContainsKey("offline");
        Cancel.Reset();
        Cancel.File = LockRoot(opts) is { } cancelRoot ? Cancel.FileFor(cancelRoot) : null;
        var started = System.Diagnostics.Stopwatch.StartNew();
        _errorKey = null;
        RunLog.Emit(new System.Text.Json.Nodes.JsonObject { ["event"] = "start", ["step"] = RunLog.Step, ["pid"] = Environment.ProcessId });
        var code = ExitCodes.Failed;
        // the window never goes more than ~2.5 s without a line from a working step (RunLog.Watchdog)
        var watchdog = RunLog.Jsonl ? RunLog.Watchdog() : null;
        try
        {
            code = DispatchCommand(args, opts);
            return code;
        }
        finally
        {
            watchdog?.Dispose();
            var end = new System.Text.Json.Nodes.JsonObject
            {
                ["event"] = "end", ["step"] = RunLog.Step, ["exit"] = code, ["elapsed_s"] = Math.Round(started.Elapsed.TotalSeconds, 1),
            };
            // a known end a program can act on without reading the error text (Grok p338 note 2)
            if (_errorKey != null) end["error"] = _errorKey;
            RunLog.Emit(end);
            _errorKey = null;
            AtomicFile.ReadOnlyRoot = null;
            (RunLog.Jsonl, RunLog.Step, Offline.Forced, Cancel.File) = (false, "", false, null);
            Cancel.Reset();
        }
    }

    /// <summary>The command line without --progress jsonl: that option belongs to every command and Dispatch has read it.
    /// catalog, author, patches and nexus find-file / dependents read their own options and refuse one they do not know, so
    /// the window's Ask Nexus buttons ended with exit 2 before anything was asked (B3, 22 Dec).</summary>
    internal static string[] OwnArgs(string[] args)
    {
        var own = new List<string>(args.Length);
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--progress", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && args[i + 1] == "jsonl") { i++; continue; }
            own.Add(args[i]);
        }
        return [.. own];
    }

    /// <summary>One command after its options are read: the workspace lock for a writer, then the command.</summary>
    private static int DispatchCommand(string[] args, Dictionary<string, string> opts)
    {
        // before the lock and before anything is written: nobody named the workspace this would write into
        if (NoPlace(args, opts) is { } unnamed) return Fail(unnamed, ErrorKeys.NoWorkspaceNamed);
        // one writer per workspace (parallel MCP calls, a CLI run beside the server); readers never wait
        // and a check that only writes its own report waits for the writers, not for the checks beside it
        IDisposable? writeLock = null;
        var ownLock = SideBySide ? OwnCheckLock(args) : null;
        // a folder option that names no folder would read nothing and report "0 found" as if all were well
        foreach (var folderOpt in FolderOptions)
            if (opts.GetValueOrDefault(folderOpt) is { } folder && folder != "true" && !Directory.Exists(folder))
                return Fail($"no folder '{folder}' (--{folderOpt})");
        if (Writes(args) && LockRoot(opts) is { } lockRoot)
            try
            {
                var who = $"concord {string.Join(" ", args.Take(3))} (pid {Environment.ProcessId}, since {DateTime.Now:HH:mm:ss})";
                writeLock = ownLock == null
                    ? WorkspaceLock.Acquire(lockRoot, LockWait, m => Console.Error.WriteLine(m), who)
                    : WorkspaceLock.AcquireShared(lockRoot, ownLock, LockWait, m => Console.Error.WriteLine(m), who);
            }
            catch (IOException)
            {
                Fail($"another Concord command has been writing this workspace for {(LockWait.TotalMinutes >= 1 ? $"{LockWait.TotalMinutes:0.#} min" : $"{LockWait.TotalSeconds:0} s")}" +
                     $"{(WorkspaceLock.Holder(lockRoot) is { } h ? $" ({h})" : "")} (state\\.write.lock in {lockRoot}); let it finish or stop it, then run this again");
                return ExitCodes.Busy;
            }
            catch (StoppedException)
            {
                Console.Error.WriteLine("stopped: asked to stop while it waited for another Concord command; nothing was done");
                return ExitCodes.Stopped;
            }
        // setup runs beside the writers but not beside another setup: the three reports of one run belong together
        WorkspaceLock? setupLock = null;
        if (writeLock == null && args[0] == "setup" && !opts.ContainsKey("apps-only") && LockRoot(opts) is { } setupRoot)
            try { setupLock = WorkspaceLock.Acquire(setupRoot, LockWait, m => Console.Error.WriteLine(m), null, WorkspaceLock.SetupLock); }
            catch (IOException) { Fail("another concord setup of this workspace has run too long; let it finish or stop it, then run this again"); return ExitCodes.Busy; }
            catch (StoppedException) { Console.Error.WriteLine("stopped: asked to stop while it waited for another concord setup; nothing was done"); return ExitCodes.Stopped; }
        using var _ = writeLock;
        using var __ = setupLock;
        // the temporary files of writes a hard kill cut off (.<name>.<pid>.<guid>.tmp beside a state file): only the
        // writer that holds the lock clears them, and only those of processes that are gone
        if (writeLock != null && ownLock == null && LockRoot(opts) is { } tmpRoot) AtomicFile.CleanStale(tmpRoot);
        GuardDefault(opts);
        try
        {
            return Commands.TryGetValue(args[0], out var run) ? run(OwnArgs(args), opts) : Fail($"unknown command '{args[0]}' - 'concord help' lists them");
        }
        catch (Exception e) when (Cancel.Find(e) is { } stop)
        {
            // M15: stopped between items; the lock is released by the using above, houseCARL by its own using / finally
            Console.Error.WriteLine($"stopped: {stop.Message.Replace("stopped: ", "")}; the steps that finished keep their files, the rest did not run");
            return ExitCodes.Stopped;
        }
        catch (Exception e) when (e is InvalidOperationException or FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
        {
            // expected conditions (a step not run yet, MO2 still open, a bad input file): the message says what to do
            return Fail(Plain(e));
        }
        catch (Exception e) when (e is UnauthorizedAccessException || e is IOException and not EndOfStreamException)
        {
            // Windows refused a file (a full disk, a folder without write rights, a file another program holds): no bug
            // report (review 22 Dec, C13); a short read inside a file format (EndOfStreamException) still is one
            return Fail(WindowsRefused(e));
        }
        catch (Exception e)
        {
            // a bug: the message and where, on screen; the whole report in a file to attach to an issue
            var report = Path.Combine(Path.GetDirectoryName(LastWorkspaceFile)!, "last-error.txt");
            var typed = Concord.Core.Extract.Secrets.Typed(args);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(report)!);
                Concord.Core.Util.AtomicFile.WriteAllText(report, Concord.Core.Verify.HelpText.Anonymize($"concord {Concord.Core.Extract.Secrets.ReportArgs(args)}\n{DateTime.Now:s}\n\n{Concord.Core.Extract.Secrets.HideTyped(e.ToString(), typed)}"));
            }
            catch (IOException) { report = "(could not be written)"; }
            var at = e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(".cs:"))?.Trim();
            return Fail($"{e.GetType().Name}: {Concord.Core.Extract.Secrets.HideTyped(e.Message, typed)}{(at != null ? $"\n  {at}" : "")}\n  this is a bug in Concord; the full report: {report}");
        }
    }

    /// <summary>MO2's gameName of Skyrim VR: init lets it in and says what it reads there.</summary>
    internal static bool IsSkyrimVr(string? game) => game?.Trim().Equals("Skyrim VR", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The words for a file Windows refused (IOException, UnauthorizedAccessException).</summary>
    internal static string WindowsRefused(Exception e) => e.Message == Concord.Core.SkyrimNet.SnFiles.Closed ? e.Message : ReadOnlyFile(e) is { } file
        ? $"nothing was written: {file} is marked read-only. Right-click the file, open Properties, take the tick off \"Read-only\" and try again."
        : $"Windows refused: {e.Message.Trim().TrimEnd('.')}. Nothing is wrong with Concord; close the program holding the file or pick another folder.";

    /// <summary>The file a write was refused for because it carries the read-only mark (some players mark plugins.txt so).</summary>
    private static string? ReadOnlyFile(Exception e)
    {
        var m = System.Text.RegularExpressions.Regex.Match(e.Message, "^could not write (.:?.+?): ");
        try { return m.Success && File.Exists(m.Groups[1].Value) && File.GetAttributes(m.Groups[1].Value).HasFlag(FileAttributes.ReadOnly) ? m.Groups[1].Value : null; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes an answer's file; when that cannot be done, says so beside the answer instead of failing without one.</summary>
    internal static bool Kept(string file, Action write, string what = "This answer could not be kept")
    {
        try { write(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"{what}: {file} cannot be written.");
            return false;
        }
    }

    /// <summary>Options that always take a value (never a bare switch).</summary>
    private static readonly HashSet<string> ValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "account", "actions", "ammo-max", "backup", "backups", "bad", "holder", "reason", "floor", "resaver", "batch", "budget", "by", "calls", "deco", "diag", "dir", "dll", "held", "held-plan", "level", "lock", "max-age",
        "max-string", "min-ticked", "pitfalls", "profile-dir", "rebuilt", "redo-list", "registry", "root", "tag", "terms", "families", "file", "files",
        "filter", "from", "good", "id",
        "instance", "into", "keep", "kind", "limit", "log", "min-run", "mod", "my-games", "near", "next", "note", "notes", "old", "out", "prev",
        "profile", "progress", "quest", "repo", "risky-active", "risky-storage-mb", "risky-suspended", "session", "since", "size", "skse-logs",
        "source", "symptom", "tier", "to", "top", "code", "sev", "goals", "world", "prior", "reports", "voxel", "strings", "until", "wait", "what", "when", "why", "with", "key", "value", "workspace", "year",
        // redo add; release check / art / package
        "change", "changed", "how", "stock", "stock-sha", "email", "name", "title", "subtitle", "line", "font", "pdb", "version", "docs", "folder",
        // setup --mode / --apps; instances --picked; connect --part / --plugin
        "mode", "apps", "picked", "part", "plugin",
        // devbench status / run
        "port", "set",
        // itm plan / apply
        "xedit", "timeout",
        // plugin update / write
        "map",
        // bisect cell
        "cell", "candidates", "candidates-file", "pinned", "masters", "coc", "soak", "timeout", "clean-repeats", "verdict", "crash-log", "emit-devbench", "state",
        // perf
        "game", "every", "helpers", "arm",
        // patches
        "roots", "downloads", "7z", "jobs", "max",
        // installs (from SkySteward): the capture folder, RIC's saves folder and layout, an earlier record, the catalogue
        "records", "ric-dir", "layout", "merge", "replace", "catalog",
        // navmesh nvpp; navmesh cells / status
        "plugins", "patch", "exclude",
        // clashes decide
        "card", "record",
    };

    /// <summary>A value option that is a bare switch for one command: connect's --replace (swap another Concord's entry)
    /// against installs import-ric's --replace "A;B" (AI re-test 21 Dec, B1: the second broke the first).</summary>
    private static bool SwitchIn(string[] args, string option) =>
        args[0].Equals("connect", StringComparison.OrdinalIgnoreCase) && option.Equals("replace", StringComparison.OrdinalIgnoreCase) ||
        // bisect objects: --good / --bad are the round's answer and --replace swaps the round plugin, not the session bisect's values
        args[0].Equals("bisect", StringComparison.OrdinalIgnoreCase) && args.Length > 1 && args[1].Equals("objects", StringComparison.OrdinalIgnoreCase) &&
        option.ToLowerInvariant() is "good" or "bad" or "replace" ||
        // land pick --keep: the ground stays as it is now
        args[0].Equals("land", StringComparison.OrdinalIgnoreCase) && option.Equals("keep", StringComparison.OrdinalIgnoreCase);

    private static string ValueHint(string option) => option switch
    {
        "instance" => "\"<MO2 instance folder: the one holding ModOrganizer.ini>\"",
        "workspace" or "dir" or "my-games" or "repo" or "from" or "out" => "\"<folder>\"",
        "profile" or "to" => "\"<MO2 profile name>\"",
        "since" => "yyyy-MM-dd",
        "next" or "limit" or "size" or "keep" or "min-run" or "batch" or "tier" => "<number>",
        _ => "<value>",
    };

    internal const string Usage =
                              "usage: concord <command> [options]\n" +
                              "  init --instance DIR [--profile NAME] [--workspace DIR] [--no-default | --default-if-none]   --no-default: last-workspace.txt stays as it is;\n" +
                              "                 --default-if-none: this list becomes the default only when there is none (or its folder is gone)\n" +
                              "  setup          S0 preflight: what Concord needs, what each tool / mod enables, what is missing; open setup questions\n" +
                              "  setup --json | --mode ai|solo [--apps \"claude-code;codex\"]   the Get ready checklist per mode: required / suggested rows,\n" +
                              "                 the AI apps found (read only); without --mode: ai when an AI app has Concord already, else solo\n" +
                              "  setup --apps-only [--json]   only the AI apps found on this PC (read only; needs no workspace)\n" +
                              "  instances [--json] [--picked \"A;B\"]   MO2 instances: MO2's own list, its Nexus link setting, Wabbajack's installs (no drive search)\n" +
                              "  instances --check PATH [--json]   the folder check: is this an MO2 folder Concord reads, and if not, what it is\n" +
                              "  connect claude-code|codex --part server|plugin|guide|housecarl [--dry-run] [--undo] [--yes] [--agents-note] [--replace]\n" +
                              "                 add Concord (or houseCARL, its skills) to an AI app; shows the exact change, writes only with --yes;\n" +
                              "                 --replace: Claude Code's \"concord\" entry that starts another Concord is swapped for this one\n" +
                              "  connect mo2 --part button [--instance DIR] [--dry-run] [--undo] [--yes]   a Concord button in Mod Organizer's Tools menu: shows the\n" +
                              "                 exact files, copies them only with --yes; --undo takes them out; restart Mod Organizer afterwards\n" +
                              "  connect claude-desktop|cursor|vscode|windsurf|claude-code|codex --print   the lines to paste into that app (nothing written)\n" +
                              "  capabilities [--json]   the additions this concord.exe has (for Concord Desktop)\n" +
                              CatalogUsage +
                              AuthorUsage +
                              "  tools [list] | set NAME PATH | forget NAME   standalone tools (housecarl, resaver, ffmpeg, pitfalls, 7z, wham): where each is found;\n" +
                              "                 set remembers a program file or its folder (else: Concord's tools folder, then each tool's other places)\n" +
                              "  tools off housecarl | on housecarl [--json]   do not use houseCARL, wherever a copy lies (remembered; nothing is deleted) | use it again\n" +
                              "  tools --json | open [NAME]   each tool as JSON (where found, own folder or loose); open makes tools\\<Label> and names it\n" +
                              "  tools install ARCHIVE|FOLDER [--name NAME] [--dry-run] [--update] [--fingerprint] [--offline] [--json] | remove NAME\n" +
                              "                 a tool's zip / 7z / rar or unpacked folder into tools\\<Label> (checked first: the program inside, no path leaving\n" +
                              "                 the folder, no password, no bomb; one test start; an update keeps the old copy until the new one answers);\n" +
                              "                 remove = tools\\<Label> to the Recycle Bin (a drive without one: kept beside it as <Label>.kept-<time>); a copy Concord did not put there stays and is named.\n" +
                              "                 Exit: 0 ok, 3 busy, 10 wrong, 11 other tool, 12 unsafe,\n" +
                              "                 13 rolled back, 14 needs --update, 15 unreadable\n" +
                              "  tools get NAME [--dry-run] [--update] [--offline] [--json]   download the tool's own release from Concord's fixed list (now: housecarl),\n" +
                              "                 check its size and SHA-256, then install it as above; --dry-run says what, from where, to where. Exit: as above, 16 failed, 17 offline\n" +
                              "  tools newer [--online] [--offline] [--json]   is there a newer version of a program Concord installed (housecarl, wham)? --online asks GitHub now\n" +
                              "  tools update NAME [--dry-run] [--offline] [--json] | back NAME [--dry-run] [--json]   get the newer version: it is started once before it takes over,\n" +
                              "                 and the old one stays when it does not start | go back to the version before\n" +
                              "  perf [status [--json]] | explain | on [--until-exit] [--elevated] | off | watch [--until-exit] [--elevated] [--wait MIN]\n" +
                              "      | ab --log FILE [--arm A|B] [--note TEXT]   [--game NAME] [--every S] [--helpers FILE]   performance mode: while the game runs\n" +
                              "                 it gets the fast cores + High priority, the helpers in perf-helpers.json the slow cores; put back when it exits\n" +
                              "  tools set logs DIR | forget logs   the folder the game writes its logs to (its My Games folder, or SKSE in it) for every log reader\n" +
                              "  logs where [--json]   which folder each log reader uses and why (your setting / the edition with the newest logs / the default), what is missing\n" +
                              "  logs check [--json]   the logging check: crash logger installed and loading, where the logs go, Papyrus logging on only for a hunt, stale logs\n" +
                              "  logs fix papyrus-off|papyrus-on   the logging check's Papyrus step: the Skyrim.ini the game reads and the exact lines to set (Concord changes nothing)\n" +
                              "  logs keep [--json]   copy the last game session's crash, SKSE and Papyrus logs into the workspace's logs\\<session> (crashes does it too; cap: tools set log-copies-sessions N / log-copies-mb N)\n" +
                              "  health [--json]   the health check: one plain summary of crashes, SKSE plugins, saves, plugins, updates and logging, from the checks' notes\n" +
                              "  health plan [--json] [--stale-days N] | fix --id ID [--dry-run] [--json]   the health fix plan: every check's findings as fixes,\n" +
                              "      worst first, with command, safety and undo (a note older than N days, default 7, is stale); fix runs only a fix's read, preview or copy - a write is refused with its exact apply command\n" +
                              "  inventory | deps | extract [--force] [--offline] | records [--force] | status [--json]\n" +
                              "      extract --force looks through every mod folder and reads every mod again (for example after you changed mods from Linux)\n" +
                              "  which PATH... | which --under PREFIX [--mod MOD] [--out FILE]   (--mod: only the files this mod has)\n" +
                              "  which --conflicts [--under PREFIX] [--mod MOD] [--budget MB] [--out FILE]   paths whose copies differ (identical copies are no conflict)\n" +
                              "  settings find NAME [--source gameini|config|mcmhelper|skyui|storageutil|gmst|glob] [--exact] [--all-json] [--my-games DIR] [--limit N]\n" +
                              "      one name across game INIs, mod configs, MCM Helper, SkyUI menus, StorageUtil JSON, GMST / GLOB: effective value + the file that wins\n" +
                              "  settings set NAME VALUE [--source S] [--file PATH] [--mod MOD] [--into FOLDER]   STAGES a patch mod (staging\\settings-set) with a before/after diff\n" +
                              "  settings page [--json]   every setting of every mod: its value, where it lives, how it can be changed (state\\settings-page.json)\n" +
                              "  settings change ID --value V [--apply] [--json]   change one setting with the game closed: a preview, then --apply (mod 'Concord - Settings'; a key: --value F7)\n" +
                              "  settings changes [--json] | settings undo ID [--apply] [--changed CODE] | settings reapply [--apply] [--json]   the changes, their undo, and again after an update\n" +
                              "  settings export [--out FILE] | settings compare --file FILE [--json]   your settings as one file; your settings next to someone else's\n" +
                              "  refs NAME [--kind script|event|key|plugin|form] [--limit MB]   who references a script, mod event, settings key, plugin or form\n" +
                              "  clashes [read] --mod \"A;B\" [--name RECORD] [--filter look|wanted|harmless|wins|TYPE] [--limit N] [--force] [--json]   which records of a mod another plugin changes, and what it loses (plugins only: what SkyPatcher or SPID change in the game is not seen)\n" +
                              "  clashes mods | status | decide fine|later|clear --mod MOD (--card CARD | --record ID)   the mods to pick, is the last answer still right, your answers\n" +
                              "  clashes fix [--mod MOD (--card CARD | --record ID) [--drop]] [--yes] [--json]   put your mod's values back in a patch of its own; shows every old and new value, --yes writes it (MO2 and the game closed), --drop takes a choice back; undo: xfix undo ID --apply. It writes people, placed objects, items, outfits and leveled lists; not scripts, face tints, navmeshes, quests or other kinds\n" +
                              "  place NAME | X,Y | ID [--world NAME] [--since yesterday|played|DATE] [--json]   what changed this place and when: every mod that changes the land, objects, navmesh, light and weather of one cell, who wins, what is lost and where the ground does not meet the next cell\n" +
                              "  place --crash [LOG] | --save [SAVE]   the same for the cell in a crash log (default: the newest), or the places that fit a save's location name\n" +
                              "  land [look] [--dry-run | --yes] [--json]   put lost land back: the cells where a mod's ground is lost to an old copy in a later plugin, and one patch that puts it back; --yes writes it (MO2 and the game closed)\n" +
                              "  land pick (--mod MOD | --cell ID) --use | --keep | --clear [--dry-run]   where two mods changed the same ground on purpose: whose to use (--use needs --mod), or leave it as it is\n" +
                              "  land status [--json]   the patch in place, and is it turned on\n" +
                              "  place --survey   the ground of every cell: how many edges do not meet, how many shapes are lost and how many would fit if put back\n" +
                              "  deadkeys [MOD...] [--configs] [--all-json]   settings keys nothing reads (StorageUtil JSON; --configs: INI / TOML too)\n" +
                              "  navmesh check [--goals FILE] [--no-baseline] | show [--json] | list [LETTER | CODE] [--code C] [--sev S] [--top N] [--all] | why PLACE | diff | plan nvpp\n" +
                              "  navmesh preflight CELLS [--world W] [--prior CELLS] [--reports DIR] [--voxel N] [--json]   before a bake: which cells would fail, and why\n" +
                              "                 the navmesh doctor: every active plugin's navmesh read (no houseCARL); portals, seams, NVMI, doors, overlaps\n" +
                              "                 with who retired / brought back a mesh, islands, preferred paths, goals; base game netted out; diff vs the last scan\n" +
                              "  navmesh cells [--force] [--exclude A.esp;B.esp] [--json]   per-cell input stamps for the navmesh generator -> state\\navmesh-cells.json\n" +
                              "  navmesh status [--json]   is an installed navmesh patch out of date? (its sidecar <stem>.navstamp.json against today's stamps)\n" +
                              NavmeshUsage +
                              "  xfix missing-assets [--no-nif-textures] [--all-winners]   missing meshes, textures, face files (report; Duke's Missing Assets)\n" +
                              "  xfix stacked-duplicates | invalid-keywords [--plan] [--apply [--dry-run]] [--out DIR]   Duke's Stacked Duplicates / Clean Invalid Keywords: report, houseCARL patch plan, patch\n" +
                              "  xfix npc-gear-duplicates [--keep-oldest] [--ammo-max N] [--one-handed-exclusive] [--plan] [--apply [--dry-run]]   two items in one slot on NPCs (Duke's NPC Gear Duplicates)\n" +
                              "  xfix z-range [--plan] [--apply [--dry-run]]   objects and navmeshes outside z +-30,000 (Rob's z-range scripts, with Kojak)\n" +
                              "  xfix relevel --opt-in-relevel [--scale N] [--round-up N] [--enchanted-offset N] [--write-plan] [--plugins A;B] [--json]   OPT-IN: relevel gear by UESP material tiers (Duke's Relevel Gear; preview)\n" +
                              "  xfix udr [--plan] [--plugins A;B] [--json]   deleted references that win (UDRs) + safe override plan; deleted navmeshes for Navmesh Doctor\n" +
                              "  xfix udr --plugins A,B --out PATCH.esp [--dry-run] [--esl] [--json]   write the UDR override plugin (a new file only) and verify it\n" +
                              "  xfix udr verify --patch PATCH.esp [--json]   re-read a UDR override plugin: sizes, no Deleted flag, Initially Disabled, z -30000\n" +
                              "  xfix stacked | keywords | gear | zrange [--plugins A;B] --out PATCH.esp [--dry-run] [--esl] [--json]   write the port's planned edits as a new override plugin with Concord itself (no houseCARL) and verify it\n" +
                              "  xfix relevel --opt-in-relevel [--plugins A;B] --out PATCH.esp [--dry-run] [--esl] [--json]   OPT-IN: write the Relevel Gear plan as a new override plugin (without --out: preview only)\n" +
                              "  xfix write stacked|keywords|gear|zrange|udr|relevel [--opt-in-relevel] [--apply] [--json]   preview, then --apply: the patch in a NEW mod folder (MO2 and the game closed), read back, ledger, undo id\n" +
                              "  xfix changes [--json] | xfix undo ID [--all] [--apply]   the patches xfix write made, and their undo (the folder moves into backups; --all: no earlier write comes back)\n" +
                              "  patches status [--json]   the patches Concord wrote (xfix write, clashes fix, link repairs, cleaned copies, dark face files, recipe lines, plugin updates): right, source changed, no longer needed, changed by you or loads too early\n" +
                              "  patches refresh [--run-xedit] [--apply] [--json]   preview, then --apply: writes the outdated ones again, all or none (MO2 and the game closed) | patches changes [--json] | patches undo ID [--apply]\n" +
                              "  pex SCRIPT... [--calls REGEX]\n" +
                              "  ignore [add|remove MOD...]   mods every analysis treats as disabled\n" +
                              "  menus          decompile SkyUI menus (houseCARL): pages, sections, help, ranges\n" +
                              "  profile        what each mod is; which mods need a feature map\n" +
                              "  dossier MOD... [--full] | dossier --all   the page Claude reads to map a mod\n" +
                              "  controls MOD... | controls --all   settings, random rolls (chance + switches), actions, states - from code\n" +
                              "  jobs           job scan: candidate mods per job (rules\\jobs.yaml)\n" +
                              "  map status [--next N] [--tier T] | auto [--refresh] | plan [--size N] | links | draft MOD...|--all | name FILE\n" +
                              "      | check FILE | expand FILE | put FILE | show MOD...   feature maps (S3)\n" +
                              "  facts [MOD...] ranking facts\n" +
                              "  rank status | auto [--dry-run] | draft JOB... | propose FILE | check FILE | put FILE | show JOB...   auto = what code ranks; propose = totals + a clear leader\n" +
                              "  sheet [MOD...]   settings sheets\n" +
                              "  ask status | answer ID VALUE [--note TEXT] | show   questionnaire (S5)\n" +
                              "  decide auto [MOD...] [--dry-run] | status | check FILE | put FILE | show MOD   decisions (S6); auto = rows code decides\n" +
                              "  decide queue MOD...|--all [--batch TOKENS] | answer FILE [--dry-run]   what is left as numbered items (--all: batch files); exceptions-only answers\n" +
                              "  decide show --json   every kept decision as one list (crash verdicts, pins, redo edits, settings, jobs, upstream, ignore): state\\decisions.json\n" +
                              "  hotkeys               every key binding the sheets show, clash candidates, free keys\n" +
                              "  hotkeys --verdict here|companion|in-game|fixed|unsure | --find MOD or KEY | --free [--json]   how each key can be changed, and why\n" +
                              "  hotkeys set SETTING --key NAME | --code N [--apply] [--json]   change one key: a preview, then --apply writes it into the mod\n" +
                              "                        \"Concord - Hotkeys\" (MO2 and the game closed; only keys whose file the game reads again)\n" +
                              "  hotkeys changes [--json] | hotkeys undo ID [--apply] [--changed CODE] | hotkeys reapply [--apply] [--json]   the keys changed, their undo,\n" +
                              "                        and the same keys in the new file after a mod's update\n" +
                              "  keys FILE             one config file's keys, values and comments (INI, TOML, YAML, JSON)\n" +
                              "  deliver build | install-test | install --to NEW_PROFILE [--resync] | verify   delivery (S7), installed only into a new profile\n" +
                              "  skyrimnet layers | prompts | turns | recall | world [LAYER] | actions | triggers | awareness | usage | audit   (S8)\n" +
                              "  skyrimnet budget [--log FILE] [--level N] [--deco \"FILE;FILE\"]   rendered prompt sizes per category / section, template winners\n" +
                              "  bridge status | check [ID...] | use ID... | drop ID... | migrate [use|drop KEY...] | build | install-test | install [--to P]   bridges (S9)\n" +
                              "  chronicle status | check [TYPE...] | use T... | drop T... | draft MOD | build | install-test | install [--to P]   (S10)\n" +
                              "  chronicle compact plan [SAVE] [--keep N] [--min-run N] | check FILE | put FILE [--to P]   compact a save's history (S10)\n" +
                              "  update status [--no-extract] | renames [--apply] | accept [--why TEXT]   update runs: what changed since the accepted run (S12)\n" +
                              "  verify [--my-games DIR]   installed packages + the last session's logs (S11)\n" +
                              "  crashes [--since yyyy-MM-dd] [--dir DIR]   Crash Logger / Trainwreck logs by signature, with the DLLs / plugins near each (S11)\n" +
                              "  crashes verdict N|SIGNATURE harmless|understood|fixed|open [--mod MOD] [--note TEXT]   a verdict on a crash signature\n" +
                              "  crashes --share N|SIGNATURE   copy for help: a ready text on one crash for Reddit / Discord (cause, known fix, versions; no personal paths)\n" +
                              "  crash loop status|plan [LOG]|track --fix TEXT (--crash-log LOG | --signature SIG --cause NAME)|verify [--sessions N]|checkin [--json]\n" +
                              "                 a crash's named cause and fix plan; a tracked fix until its crash comes back or clean runs prove it\n" +
                              "  ledger record --kind deploy|update|setting|mo2|revert|save-clean|tool|patch --what TEXT [--files \"A;B\"] [--old \"SHA;SHA\"] [--why TEXT]\n" +
                              "      [--source user|reviewer|lead] [--backup PATH] [--when TIME]   one change into the append-only ledger (ledger\\changes.jsonl)\n" +
                              "  ledger import [--notes \"FILE;FILE\"] [--mo2] [--backups DIR] [--since TIME] [--year N] [--dry-run]   changes from notes, MO2's backups, backup folders\n" +
                              "  ledger repair --notes \"FILE;FILE\" [--year N] [--dry-run]   entries an older import damaged: a correcting entry each (append-only)\n" +
                              "  ledger show | since TIME | between TIME TIME   the changes in a window (TIME: HH:mm, yyyy-MM-dd HH:mm, a session id)\n" +
                              "  ledger since-good [--since REF] [--json]   what changed since it last worked: the newer of the last good mark and the last\n" +
                              "                 crash-free session (or REF: a mark id, good, a ledger entry id, a session, a time); mods / plugins, installs,\n" +
                              "                 settings and crashes since, net (a change undone again is left out)\n" +
                              "  ledger mark-good [--note TEXT]   mark now as known good; keeps a copy of the profile's modlist / plugins / loadorder\n" +
                              "  installs show [MOD] | gaps | choices MOD | join [--dry-run] [--records DIR] [--catalog DIR]   installation history from\n" +
                              "                 Concord Capture in MO2: each archive's hash, version, Nexus ids, install / merge / replace, FOMOD choices (RIC);\n" +
                              "                 gaps = folders the history does not account for; join = into the change ledger (from SkySteward, no network)\n" +
                              "  installs import-ric --ric-dir DIR [--layout v4|v3] [--merge FILE] [--replace \"A;B\"] [--out FILE]   RIC's saves into a new\n" +
                              "                 installer-choices record (default installs\\ric\\ric-import-<time>.json; never overwrites)\n" +
                              "  bisect --good SESSION|TIME --bad SESSION|TIME [--symptom WORDS]   changes between a good and a bad session, ranked, with halving steps\n" +
                              "  bisect cell init --cell ID --candidates P1,P2,... [--pinned M1,M2] [--data-dir DIR] [--masters \"P=M1+M2;...\"] [--soak S] [--timeout S]   one\n" +
                              "                 cell crashes: binary-search the plugins touching it round by round (masters kept on) to the culprit or the conflict;\n" +
                              "                 [--clean-repeats N]; --data-dir DIR[;DIR2]: each plugin's masters read from its own header (--masters adds to them)\n" +
                              "                 then: bisect cell next [--emit-devbench FILE] (the round, a DevBench scenario) / bisect cell record --verdict\n" +
                              "                 clean|crash|timeout|aborted [--crash-log PATH] / bisect cell status / bisect cell abort; all [--state FILE] [--json]\n" +
                              "  bisect objects CELL --start [--plugins A;B;...] | --good | --bad | --stop [--note TEXT] | --status   one cell freezes or\n" +
                              "                 breaks: halve its placed objects (Duke's Cell Bisect) to the one that does it; [--out FILE.esp|DIR [--replace]\n" +
                              "                 [--esl]] writes the round's test plugin (Concord - Cell Bisect.esp), never installs it; [--state FILE] [--json]\n" +
                              "  hooks [--id N] [--dll NAME] [--since TIME]   hook map: Address Library ids each SKSE DLL names + its log's patch lines; two DLLs on one id\n" +
                              "  session [--list [--json]] [--session N|ID] [--since TIME] [--until TIME] [--prev ID] [--no-skyrimnet] [--no-diff]   one play session's report\n" +
                              "  saves [SAVE...] [--compare] [--near N] [--top N] [--families \"a;b\"] [--resaver EXE] [--no-resaver]   save health: long Papyrus strings,\n" +
                              "                 stacks, StorageUtil growth + ReSaver++ on a COPY (threads, suspended stacks, unattached / undefined instances, floods)\n" +
                              "  saves clean SAVE [--actions \"remove-undefined;remove-unattached;terminate-undefined;remove-stranded-threads;clear-floods\"] --yes\n" +
                              "                 a CLEANED COPY through ReSaver++ (staging\\saves-clean; the original is never touched)\n" +
                              "  nexus [--refresh|--offline]   Nexus facts per mod: installed file still live / retired, page status, missing requirements\n" +
                              NexusLookupUsage +
                              "  patches find \"MOD A\" \"MOD B\" [more] [--online] [--refresh] [--json]   patches between mods of your list: on this PC\n" +
                              "                 first (also turned off ones), then on Nexus, each with its file, page and why; downloads nothing.\n" +
                              "                 --online: yes to asking Nexus this once (not needed when Internet is Allow)\n" +
                              "  patches local [--pair A.esp B.esp]... [--roots \"DIR;DIR\"] [--downloads DIR|--no-downloads] [--profile P] [--list N] [--out FILE]\n" +
                              "                 patches already on this PC: plugins mastering both (active, installed but off, in another MO2 list),\n" +
                              "                 downloads named for both; no pair: what other lists ship that would apply here (candidates, not fixes)\n" +
                              "  patches pool [--roots \"DIR;DIR\"] [--downloads DIR] [--7z EXE] [--jobs N] [--max N] [--list N] [--out FILE]\n" +
                              "                 never-installed downloads whose plugins would install now (or one master short), read with 7-Zip\n" +
                              "  patches fomod [--mod TEXT] [--downloads DIR] [--7z EXE] [--jobs N] [--list N] [--out FILE]   installer options the\n" +
                              "                 FOMOD itself recommends for your active plugins and you did not take (from SkySteward by Piranha91)\n" +
                              PatchSearchUsage +
                              WhamUsage +
                              PatchAgeUsage +
                              PatchTrackUsage +
                              "  loot           LOOT's masterlist against this list (deps / extract run it too): messages, requirements, incompatibilities, dirty edits\n" +
                              "  lightid [--json]   records and links whose ID does not fit a light master (deps / extract run it too) -> state\\lightid.md\n" +
                              "  lost [--json]      script settings a later plugin has emptied, patches older than their mod, two mods with one script name, plugin version 1.70 with low record numbers, settings the game refused (records runs it too) -> state\\lost.md\n" +
                              "  hccheck [--errors-only] [--no-faces] [--dialogue] [--force]   houseCARL's check over the mod plugins: dangling refs, missing masters, unreadable records, unbound script properties, dark faces; --dialogue: the mod quests' dialogue wiring\n" +
                              "  darkface status [--all] [--json] | explain NPC [--json] | plan [--mod NAME] [--json] | apply [--mod NAME] | undo   dark faces:\n" +
                              "                 which NPC, which plugin wins its record and which mod its head mesh / tint, the fix in words; plan / apply /\n" +
                              "                 undo: the pairs a copy fixes, into an override mod 'Concord - FaceGen Fixes' (preview first; no other mod touched)\n" +
                              "  symptom [list | ID | WORDS] [--json]   what you see in the game (purple things, no sound, NPCs that don't attack ...; list names all),\n" +
                              "                 checked in the files of your list: found, possible, looked at and fine, cannot be seen from files. Reads only, no AI\n" +
                              "  recipe plan --file RECIPES.json [--mod-folder NAME] [--allow-overwrite] [--json] | apply [--json] | list [--json] | undo [ID] [--apply]\n" +
                              "                 SPID / KID / SkyPatcher lines from recipes, checked against the bundled grammars and the installed DLL versions,\n" +
                              "                 one Concord-owned file per mod in 'Concord - Recipes' (plan = dry run with a diff; apply: backup, read-back, ledger)\n" +
                              "  dlls [--my-games DIR]   will each SKSE plugin load on this game and SKSE, and what SKSE's log said (S1; extract runs it too)\n" +
                              "  papyrus [--log N|FILE]   Papyrus log triage: errors grouped by kind, script and mod (S11)\n" +
                              "  papyrus lint [--mod \"A;B\"] [--pitfalls DIR] [--no-pitfalls] [--max-string N]   every winning script: Papyrus Pitfalls checks + speed patterns\n" +
                              "  updates plan [--redo-list FILE] [--registry FILE] [--held FILE] [--held-plan FILE] [--mod \"A;B\"] [--refresh|--offline]   live Nexus versions,\n" +
                              "                 changelogs, redo steps, safety tiers, held items, download lists (keyless Nexus GraphQL)\n" +
                              "  redo add --mod M --file F --change TEXT [--why TEXT] [--how TEXT] [--stock FILE | --stock-sha SHA] | show [MOD|ID...] | check [MOD|ID...]\n" +
                              "                 | list | import REDO_AFTER_UPDATE.md | drop ID   hand edits an update undoes: still applied / lost / gone / changed\n" +
                              "  redo add ... --set \"KEY=VALUE;GLOB X=5\"   the values exactly (what redo apply writes again)\n" +
                              "  redo apply [MOD|ID...] [--dry-run | --yes] [--overwrite] [--json]   write lost edits again: INI/TOML/JSON/YAML keys in place,\n" +
                              "                 GLOB/GMST into a new patch plugin; a diff first, --yes writes it (backup, read-back, ledger) | undo [ID] [--yes]\n" +
                              "  release check PATH... [--account NAME] [--name \"REAL NAME\"] [--email ADDR] [--terms \"a;b\"] [--dll SHIPPED --rebuilt REBUILT] [--repo DIR --tag T] [--out FILE]\n" +
                              "                 privacy (account, real name, e-mail, user folders, local paths in DLL / pdb / zips), licence files, zip layout, shipped DLL = tagged source\n" +
                              "  release art --title TEXT [--subtitle TEXT] [--line TEXT]... [--font NAME] [--out DIR] [--mark [--node N]... | --logo FILE] [--footer TEXT]\n" +
                              "      page pictures 1920x1080, 1300x372, 1280x640: text cards, or designed with a mark drawn by code (+ the mark at 512) or your logo\n" +
                              "  release package --dll FILE [--pdb FILE] --version V --name NAME [--docs DIR] [--folder NAME] [--out DIR]   SKSE\\Plugins zip, pdb zip,\n" +
                              "                 SHA256SUMS, then the release check over them\n" +
                              "  upstream status | show ID | add ID --mod M --finding F [KEY=VALUE...] | set ID KEY=VALUE... | import FILE | check   findings in other mods\n" +
                              "  assets [budget] [--mod \"A;B\"] [--top N]   winning-asset budget: texture formats / sizes, VRAM estimate, loose vs BSA, meshes\n" +
                              EslifierUsage +
                              "  deploy check DEPLOY.md [--root DIR] | guard [--lock FILE] [--backups DIR] [--min-ticked N] [--max-age H] [--profile-dir DIR]   checks only\n" +
                              "  pin add FILE [--key K] [--value V] [--why TEXT] | list | check | drop ID   values we decided that the game or a tool rewrites\n" +
                              "                 without an update (check after a launch: every drift named; decisions\\pins.json)\n" +
                              "  itm status | plan PLUGIN [--xedit PATH] | apply PLUGIN [--xedit PATH] [--timeout MIN] | check | undo PLUGIN   ITM cleaning\n" +
                              "                 as an override copy: xEdit Quick Auto Clean on a copy, records shown first (ITMs are often harmless: your\n" +
                              "                 choice), the cleaned copy in its own mod 'Concord - Cleaned PLUGIN'; check: stale / shadowed / another copy in between\n" +
                              "                 (status / check --json: the same as JSON, also kept in state\\itm-check.json)\n" +
                              "  wontstart [--json]   Skyrim does not start: what stops it, in which mod, and what helps (eight quick checks, no extract needed)\n" +
                              "  wontstart off --plugin NAME | --needs MASTER  [--apply --sha CODE] [--json]   untick a plugin (or all that needs MASTER) with every\n" +
                              "                 plugin that needs it, as one change (a preview without --apply; undo: mo2 undo ID --apply)\n" +
                              "  launch-check [--save NAME] [--lock FILE] [--floor N]   before a launch: game / MO2 running, ticked plugins vs the floor, the MO2 lock,\n" +
                              "                 stale SEQ files, what 'wontstart' finds in the files (masters, SKSE, Address Library); NOT SURE = Concord could not look;\n" +
                              "                 with a save: the plugins it lists that this profile lacks (the missing-content box), its number and place\n" +
                              "  mo2 begin --reason TEXT [--holder WHO] [--lock FILE] [--floor N] | check | end [--accept] | rollback [--accept] | status   around an MO2 write:\n" +
                              "                 lock + backup of modlist / plugins / loadorder, what changed, ticked-count drop, ledger entry, restore (MO2 closed)\n" +
                              "  mo2 set --mod NAME | --plugin NAME  --on | --off | --before OTHER | --after OTHER  [--apply] [--json]   turn a mod / plugin\n" +
                              "                 on or off or move it (after = loads after it, wins); a preview unless --apply, which runs it in a change window\n" +
                              "                 (MO2 and the game closed): backup, check, ledger. mo2 changes [--json] lists finished changes; mo2 undo ID [--apply]\n" +
                              "                 --with-plugins: a mod together with its plugins, one change. mo2 list [--json]: the mods and plugins with their ticks\n" +
                              "  takeout MOD [--save NAME | --no-save] [--json]   before you switch a mod off: what needs it and what it leaves in a save\n" +
                              "  mo2 queue FILE [--apply] [--confirm NOTE] [--floor N]   batch install: archives you downloaded, each through MO2's own\n" +
                              "                 installer (MO2 Agent Control + Concord Install), FOMOD choices, plugins ticked, mo2 check after each, one\n" +
                              "                 window; stops at the first error (rollback: MO2 closed, mo2 rollback). Concord never downloads\n" +
                              "  fixit [list] [--json]   what to install: SKSE plugins SKSE will not load on this game, known fixes for your crashes and\n" +
                              "                 findings, each with its page; a cleaned copy of the newest save when ReSaver++ found something to clean; the\n" +
                              "                 broken-link patch and missing masters (reads skse-dlls.json, crashes.json, saves\\, linkfix.json) -> state\\fixit.md\n" +
                              "  fixit files [--refresh] [--json]   the exact file on its Nexus page for each of those steps and your game version; asks\n" +
                              "                 Nexus once a day (--offline: never), downloads nothing -> state\\fixit-files.json\n" +
                              "  fixit links [--plugin \"A.esp;B.esp\"] [--repoint \"OLD=NEW;...\"] [--max N] [--apply] [--json]   the plugin check's broken links\n" +
                              "                 into ONE new patch plugin through houseCARL (entries removed, fields cleared or pointed elsewhere; condition rows\n" +
                              "                 left to you); a preview unless --apply (MO2 and the game closed): a new mod folder, read back, ledger -> state\\linkfix.md\n" +
                              "  fixit changes [--json] | fixit undo ID [--apply]   the link patches written; undo moves the mod folder into backups\\linkfix\n" +
                              "  audio          sound files the game may not play: WAV codecs other than PCM, odd formats (leads)\n" +
                              "  cosave [SAVE] [--my-games DIR]   a save's SKSE co-save, read-only: plugins' data, plugin list then vs now (S11)\n" +
                              "  plugin diff OLD NEW [--map CSV] [--out FILE]   an author's two plugin versions record by record, read-only;\n" +
                              "                 --map (old_id,new_id,type,editorid): which records our compacted copy needs and at which ids\n" +
                              "  plugin update OURS NEW [--old OLD] [--map CSV] [--out FILE] [--json]   our compacted / edited copy against the\n" +
                              "                 mod's update record by record through the map, read-only; with --old three-way: stale, missing, conflict, cut\n" +
                              "  plugin write OURS NEW --old OLD [--map CSV] [--in-place] [--esl] [--allow-overwrite] [--yes] [--json]   the stale\n" +
                              "                 fields and new records written: a dry run (the diff) unless --yes; a NEW patch plugin in a new mod folder,\n" +
                              "                 or --in-place our copy itself (backed up; the map extended); read back, ledger; MO2 and the game closed\n" +
                              "  plugin changes [--json] | plugin undo ID [--dry-run]   the plugin updates written; undo moves the patch out or puts our copy back\n" +
                              "  test plan [ID...] | export [ID...] | check ID [--since TIME] | record ID RESULT [--note TEXT]   DevBench tests (M8);\n" +
                              "                 export = the plans as DevBench scenarios (state\\tests\\<id>.scenario.json) for the devbench-in-game-testing skill\n" +
                              "  devbench status [--port N] [--json]   is DevBench there: enabled, server on, the game running, answering on 127.0.0.1, a save loaded\n" +
                              "  devbench run ID [--set \"NAME=VALUE\"]... [--port N] [--wait SECONDS] [--force] [--json] [--progress jsonl]   an exported test plan\n" +
                              "                 run through DevBench's local REST connection (no AI): progress per step, a plain result, the log check\n" +
                              "                 -> state\\tests\\<id>.run.json; exit 0 ran, 1 failed / refused, 3 DevBench busy\n" +
                              "  rules status | show [FILE] [--full] | check | off FILE ID [--why TEXT] | on FILE ID   your changes to the rules (M9)\n" +
                              "  strings MOD [--filter TEXT] [--all] [--limit N]   menu labels / strings in a mod's SKSE DLLs\n" +
                              "  report early   facts before mapping: problems, settings overrides, likely job conflicts, key clashes\n" +
                              "  report ingame | configs | gameini   in-game menus; config file roles; the game INIs as the engine resolves them\n" +
                              "  library status | export [MOD...] [--to DIR] | match [MOD...] [--apply] [--from DIR]   reuse reviewed maps across lists\n" +
                              "  library decisions status | export [MOD...] [--to DIR] | match [MOD...] [--apply] [--from DIR]   reuse settings decisions,\n" +
                              "                 adapters, job rankings and world verdicts where code proves they fit\n" +
                              "  live status | dump [MENU...] [--no-dialogs] | apply FILE [--write [--force]]   MCM menus in the running game (Concord Companion)\n" +
                              "  live keys [DUMP] [--json] | key SETTING|TEXT --key NAME | --code N | --none [--write [--force]] [--json]   the menus' keys; change one\n" +
                              "  live page [DUMP] [--out FILE]   every mod setting of a dump on one page you can search (no game)\n" +
                              "  live ... --own   read and set the menus without MCM Bridge (new in 0.2.2)\n" +
                              "  live stop | diff OLD NEW [--out FILE]   end the job that runs now | compare two dumps (no game); --out = changes back to OLD\n" +
                              "  companion package [--dll FILE] [--out DIR] | check [ZIP]   Concord Companion's MO2 archive (release\\ConcordCompanion-<version>.zip)\n" +
                              "  patch-test FILE KEY=VALUE... [--out FILE]   patch a copy of a config file with the delivery patcher (developer)\n" +
                              "  mcp            run as an MCP server on stdio (for an AI app: Claude Code, Codex)\n" +
                              "  workspace fresh [--decisions] [--drop-undo] [--yes] [--json]   forget what Concord knows about this list. Without --yes it only shows\n" +
                              "                 what goes and what stays; your answers and decisions stay unless --decisions (new in 0.2.2)\n" +
                              "  workspace remove-data [--instance DIR] [--drop-undo] [--yes] [--json]   remove Concord's data of all lists on this PC, to the\n" +
                              "                 Recycle Bin. Your mods and profiles stay. Without --yes it only shows what goes (new in 0.2.2)\n" +
                              "  version        Concord's version (also --version)\n" +
                              "  all commands take [--workspace DIR] (or CONCORD_WORKSPACE, one per terminal). Without one, a command that only reads uses the last 'init'; a command that writes stops and names it\n" +
                              "  all commands take [--progress jsonl] (or CONCORD_PROGRESS=jsonl): progress as JSON lines on stderr; a file <workspace>\\gui\\cancel\n" +
                              "      stops a long command between items (when its first line is 'pid N', only process N: the window's Stop\n" +
                              "      leaves a run an AI app or a terminal started alone); CONCORD_OFFLINE=1 (or --offline) asks Nexus nowhere: the cached answers are used\n" +
                              "  exit codes: 0 ok, 1 failed, 2 finished with warnings (something blocking found), 3 busy (another command held the workspace), 4 stopped";

    /// <summary>An expected error's message in plain words: .NET's own "Could not find file 'X'." and "Could not find a
    /// part of the path 'X'." become "no such file or folder: X".</summary>
    internal static string Plain(Exception e) =>
        e is FileNotFoundException or DirectoryNotFoundException &&
        System.Text.RegularExpressions.Regex.Match(e.Message, @"^Could not find (?:file|a part of the path) '(.+)'\.$") is { Success: true } m
            ? $"no such file or folder: {m.Groups[1].Value}" : e.Message;

    /// <summary>Options that name a folder to read; Dispatch refuses one that does not exist.</summary>
    private static readonly string[] FolderOptions = ["my-games", "skse-logs", "dir"];

    /// <summary>The actions of the commands that take one (their usage lines); anything else is a usage error.</summary>
    internal static readonly Dictionary<string, HashSet<string>> Subcommands = new()
    {
        ["rank"] = ["status", "auto", "draft", "propose", "check", "put", "show"],
        ["navmesh"] = ["check", "show", "list", "why", "diff", "preflight", "plan", "nvpp", "cells", "status"],
        ["decide"] = ["auto", "queue", "answer", "status", "check", "put", "show"],
        ["ask"] = ["status", "answer", "show"],
        ["rules"] = ["status", "show", "check", "off", "on"],
        ["bridge"] = ["status", "check", "use", "drop", "draft", "migrate", "build", "install-test", "install"],
        ["chronicle"] = ["status", "check", "use", "drop", "draft", "build", "install-test", "install", "compact"],
        ["test"] = ["plan", "export", "check", "record"],
        ["devbench"] = ["status", "run"],
        ["map"] = ["status", "auto", "plan", "links", "draft", "name", "check", "expand", "put", "show"],
        ["library"] = ["status", "export", "match", "decisions"],
        ["update"] = ["status", "renames", "accept"],
        ["deliver"] = ["build", "install-test", "install", "verify"],
        ["plugin"] = ["diff", "update", "write", "changes", "undo"],
        ["report"] = ["early", "ingame", "configs", "gameini"],
        ["skyrimnet"] = ["layers", "prompts", "turns", "recall", "world", "worldcheck", "actions", "triggers", "awareness", "usage", "budget", "audit"],
        ["ignore"] = ["list", "add", "remove"],
        ["workspace"] = ["fresh", "remove-data"],
        ["settings"] = ["find", "set", "page", "change", "changes", "undo", "reapply", "export", "compare"],
        ["hotkeys"] = ["set", "changes", "undo", "reapply"],
        ["mo2"] = ["begin", "check", "end", "rollback", "status", "set", "undo", "changes", "queue", "list"],
        ["wontstart"] = ["off"],
        ["fixit"] = ["list", "files", "links", "changes", "undo"],
        ["itm"] = ["status", "plan", "apply", "check", "undo"],
        ["redo"] = ["add", "show", "check", "list", "import", "drop", "apply", "undo"],
        ["release"] = ["check", "art", "package"],
        ["pin"] = ["add", "list", "check", "drop"],
        ["tools"] = ["list", "set", "forget", "open", "install", "get", "remove", "newer", "update", "back", "off", "on"],
        ["perf"] = ["status", "explain", "on", "off", "watch", "ab"],
        // written out, not spread from PatchTrackVerbs: static initializers across partial files have no order (CS8602, lane 8)
        ["patches"] = ["local", "pool", "fomod", "search", "candidates", "wham", "age", "review", "facts", "track", "plan", "next", "capture",
            "import", "compare", "stash", "order", "find", "status", "refresh", "changes", "undo"],
        ["catalog"] = ["status", "where", "page", "add", "refresh", "import", "history", "search", "names"],
        ["author"] = ["prepare", "facts", "verify"],
        ["installs"] = ["show", "gaps", "choices", "join", "import-ric"],
        ["logs"] = ["where", "check", "fix", "keep"],
        // assets / stacked / keywords / gear / zrange: the short names of Concord Desktop's xEdit Checks card (XfixPortName)
        ["xfix"] = ["missing-assets", "stacked-duplicates", "invalid-keywords", "npc-gear-duplicates", "z-range", "relevel", "udr", "assets", "stacked", "keywords", "gear", "zrange",
            "write", "changes", "undo"],
        ["eslifier"] = ["slots", "find", "open", "check"],
        ["darkface"] = ["status", "explain", "plan", "apply", "undo"],
        ["recipe"] = ["plan", "apply", "list", "undo"],
        ["crash"] = ["loop"],
        ["health"] = ["plan", "fix"],
        ["clashes"] = ["read", "mods", "status", "decide", "fix"],
        ["land"] = ["look", "pick", "status"],
    };

    /// <summary>The actions of the commands that have some, but take other words in their place too (a mod, a crash).</summary>
    private static readonly Dictionary<string, HashSet<string>> LooseActions = new()
    {
        ["ledger"] = ["record", "import", "mark-good", "repair", "since-good", "show", "since", "between"],
        ["crashes"] = ["verdict"],
        ["upstream"] = ["show"],
        ["papyrus"] = ["lint"],
        ["nexus"] = ["find-file", "dependents"],
        ["bisect"] = ["cell", "objects"],
        ["live"] = ["status", "dump", "apply", "stop", "diff", "keys", "key", "page"],
        ["saves"] = ["clean", "list"],
    };

    /// <summary>The words with the action right behind the command: "itm --workspace W undo X" is "itm undo --workspace W X".
    /// The commands find their action behind the options, and what goes by the second word (the lock, the unnamed workspace)
    /// took the first one for a reader (25 Dec). A word that is no action of the command stays where it is.</summary>
    internal static string[] ActionFirst(string[] a)
    {
        if (a.Length < 3 || !a[1].StartsWith("--") || !(Subcommands.TryGetValue(a[0], out var known) || LooseActions.TryGetValue(a[0], out known))) return a;
        for (var i = 1; i < a.Length; i++)
            // bisect objects has --good, --bad and --replace as switches (SwitchIn), so "objects" behind one is the action
            if (a[i].StartsWith("--")) { if (TakesValue(a, i) && !(i + 1 < a.Length && SwitchIn([a[0], a[i + 1]], a[i][2..]))) i++; }
            else return known.Contains(a[i], StringComparer.OrdinalIgnoreCase) ? [a[0], a[i], .. a[1..i], .. a[(i + 1)..]] : a;
        return a;
    }

    /// <summary>How long a writer waits for another writer of the same workspace (tests shorten it).</summary>
    internal static TimeSpan LockWait = TimeSpan.FromMinutes(30);

    /// <summary>Checks run beside each other; one after another on a small PC (tests set it).</summary>
    internal static bool SideBySide = !SmallPc.This;

    /// <summary>The own lock of a check that writes nothing but its own report, so it runs beside the checks of the other
    /// kind (WorkspaceLock.AcquireShared); null = the command holds the workspace alone.</summary>
    internal static string? OwnCheckLock(string[] a) => a[0] switch
    {
        "hccheck" => WorkspaceLock.PluginCheckLock,
        "deps" or "dlls" or "loot" => WorkspaceLock.QuickCheckLock,
        _ => null,
    };

    /// <summary>Does the command write workspace state? Read-only commands run without the workspace lock.</summary>
    internal static bool Writes(string[] a)
    {
        a = ActionFirst(a);
        var sub = a.Length > 1 ? a[1] : "";
        // an action the command does not have only prints its usage: it must not wait minutes for another writer first
        if (Subcommands.TryGetValue(a[0], out var subs) && sub.Length > 0 && !sub.StartsWith("--") && !subs.Contains(sub)) return false;
        var positional = Positional(a.Skip(1).ToArray());
        return a[0] switch
        {
            "init" or "mcp" or "keys" or "patch-test" or "companion" or "release" or "deploy" or "perf" or "logs" => false,
            // the health check writes only its own report, the logging check's and the log copies (0.2.1); health plan / fix
            // write only state\health-plan.*, and fix runs only steps that are no writers themselves (HealthFixes.IsWrite)
            "health" => false,
            // read MO2's and the AI apps' files; connect writes only the AI app's settings (never a workspace)
            "instances" or "connect" or "capabilities" => false,
            // takes the lock itself, once per list: it moves the folder the lock lies in
            "workspace" => false,
            // setup writes only its own reports (state\setup.*, checklist.json, each atomically) and reads the rest: as a
            // writer it kept the window's Settings and Get ready waiting minutes behind an extract or records run, and an
            // extract behind the window's setup --json (21 Dec tests)
            "setup" => false,
            "tools" => sub is "install" or "get" or "remove" or "update" or "back" && a.Any(x => x.Equals("--workspace", StringComparison.OrdinalIgnoreCase)) && !a.Contains("--dry-run"),
            // the Nexus catalogue is one per-user folder outside the workspace, with a lock per page of its own
            "catalog" => false,
            // author reading writes only the evidence folder named by --out; it reads the workspace config at most
            "author" => false,
            "upstream" => sub is not "show",
            "redo" => sub is "add" or "import" or "drop" or "apply" or "undo",
            "dossier" or "pex" or "which" or "status" or "strings" => false,
            // their answers are files of their own (state\settings, state\refs, state\deadkeys*); set writes staging
            "refs" or "deadkeys" => false,
            // read writes its own state\record-clashes* files, decide its own decisions\record-clashes.json, each under a lock
            // of its own: a read of the whole list must not wait for an extract
            // fix --yes writes the patch into MO2's mods folder and the ledger; without it only its preview (state\record-clashes.fix.json)
            "clashes" => sub is "fix" && a.Any(x => x.Equals("--yes", StringComparison.OrdinalIgnoreCase)),
            // its answer is a file of its own (state\place.json, place-survey.json), written in one go
            "place" => false,
            // --yes writes the patch into MO2's mods folder and the ledger; without it only state\land-back.json, under a lock of its own
            "land" => sub != "status" && a.Any(x => x.Equals("--yes", StringComparison.OrdinalIgnoreCase)),
            // the navmesh doctor writes only its own state\navmesh\ files; navmesh nvpp reads the plugin files named and
            // patch writes only its new --out file, never a workspace
            "navmesh" => false,
            // reads the plugin files; writes only its own state\lightid.json / .md (each atomically)
            "lightid" => false,
            // the same: its own state\lost.json / .md
            "lost" => false,
            // reads the list; writes nothing
            "symptom" => false,
            // the xEdit ports write only their own run folder (xfix\<port>\<stamp>); --apply writes the patch through
            // houseCARL, so it waits for other writers (--apply --dry-run writes nothing); write / undo --apply write a mod
            // folder and the ledger (without --apply only their preview)
            "xfix" => a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)) && !a.Any(x => x.Equals("--dry-run", StringComparison.OrdinalIgnoreCase)),
            // the table writes state\hotkeys*; a preview writes only its own file (state\hotkey-set\), changes only reads
            "hotkeys" => sub.Length == 0 || sub.StartsWith("--") || a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)),
            // log readers: each writes only its own report (state\session.md, hooks*.md, saves\, cosave.md, bisect.md,
            // launch-check.md); a long analysis that holds the lock must not keep them waiting
            "session" or "hooks" or "saves" or "takeout" or "cosave" or "bisect" or "launch-check" => false,
            // wontstart writes state\wontstart.*; off without --apply is a preview
            "wontstart" => sub is "off" && a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)),
            "papyrus" => sub is "lint",
            "pin" => sub is "add" or "drop",
            "ignore" => sub is "add" or "remove",
            // page writes state\settings-page.json; a preview writes only its own file (state\setting-set\), changes, export and
            // compare only read
            "settings" => sub is "set" or "page" || sub is "change" or "undo" or "reapply" && a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)),
            // begin / end / rollback write the workspace's session, backups and ledger; check / status read
            "mo2" => sub is "begin" or "end" or "rollback" || sub is "set" or "undo" or "queue" && a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)),
            // list reads skse-dlls.json, crashes.json, the save and link reports and writes only state\fixit.*; links without
            // --apply writes only its preview (state\linkfix.*); links / undo with --apply write a mod folder and the ledger
            "fixit" => sub is "links" or "undo" && a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)),
            // apply / undo write a mod folder in MO2's mods folder; status / plan / check read (plan: its own scratch copy)
            "itm" => sub is "apply" or "undo",
            "crashes" => sub is "verdict",
            // status / explain read; plan writes only its own preview (state\darkface\plan.*); apply / undo write the override mod
            "darkface" => sub is "apply" or "undo",
            // plan writes only its own preview (state\recipes\plan.*); apply and undo --apply write Concord's recipe mod folder and the ledger
            "recipe" => sub == "apply" || sub == "undo" && a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)),
            // the ledger file is append-only; its readers print only (since-good too); mark-good appends a mark and copies the lists;
            // repair appends correcting entries (with --dry-run it writes only its preview, state\ledger-repair.md)
            "ledger" => sub is "record" or "import" or "mark-good" || sub == "repair" && !a.Contains("--dry-run"),
            // crash loop: track / verify / checkin write decisions/crash-loop.json; status and plan read
            "crash" => positional is ["loop", "track" or "verify" or "checkin", ..],
            // installs: join appends to the change ledger, import-ric writes a new record; show / gaps / choices read
            // (show and gaps write only their own report, state\installs*.md)
            "installs" => positional.FirstOrDefault() is "join" or "import-ric", // the CLI takes its options before the verb too
            // Concord's own patches: a refresh plans in the workspace and writes its preview or the patches; undo --apply writes too
            "patches" when sub is "refresh" || sub is "undo" && a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)) => true,
            // reads MO2 and the downloads only; each writes its own hit list (state\patches\<probe>.json); pool runs for minutes.
            // Patch age writes only --out and its review folder; patch tracking writes new files only (decisions\patch-tracking,
            // never overwritten); capture and review housecarl run houseCARL for minutes
            "patches" => false,
            // nexus find-file / dependents write only a new answer file of their own (decisions\patch-search\wham)
            "nexus" => sub.ToLowerInvariant() is not ("find-file" or "dependents"),
            // reads the profile, its plugins, a save and ESLifier's files; writes only its own reports (state\eslifier-*)
            "eslifier" => false,
            "live" => false,  // a dump runs for minutes; its results are new files of their own (state\live\<id>.json)
            // a run waits on the game for minutes; it writes only its own state\tests\<id>.run.json
            "devbench" => false,
            // map status carries maps to new fingerprints and rebuilds control tables: it writes
            "map" => sub is not ("check" or "expand" or "show" or "links") || sub == "links" && a.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase)),
            "library" => sub is not "status" && !(sub == "decisions" && positional.Count > 1 && positional[1] == "status"),
            "facts" or "sheet" => positional.Count == 0,           // with mods: printed only
            "rules" => sub is not ("status" or "show" or "check"),
            "bridge" or "chronicle" => sub is not ("status" or "check"),
            "test" => sub is not ("plan" or "check"),
            "rank" or "ask" or "decide" => sub is not ("status" or "check" or "show"),
            _ => true,
        };
    }

    /// <summary>The workspace a command will open (without opening it), or null when there is none yet.</summary>
    private static string? LockRoot(Dictionary<string, string> o)
    {
        var root = o.GetValueOrDefault("workspace") ?? DefaultWorkspace();
        return root != null && Directory.Exists(root) ? root : null;
    }

    /// <summary>Options that are switches: they never take the next argument as a value, so "dossier --full MOD" keeps MOD.</summary>
    private static readonly HashSet<string> Switches = new(StringComparer.OrdinalIgnoreCase)
        { "accept", "agents-note", "none", "own", "all", "all-json", "apply", "apps-only", "background", "check", "compare", "configs", "conflicts", "default-if-none", "dialogue", "dry-run",
          "elevated", "estimate", "exact", "fingerprint", "force", "full", "json", "launch", "list", "mark", "mo2", "mo2-may-run", "no-default", "no-dialogs", "no-diff", "no-dlls",
          "no-extract", "no-pitfalls", "no-resaver", "no-save", "no-skyrimnet", "off", "offline", "on", "online", "overwrite", "print", "redo", "refresh", "resync", "show", "undo", "until-exit", "update",
          "with-plugins", "write", "yes",
          "no-confirm", "skip-baseline", "skip-floor", "esl",
          "decisions", "drop-undo", "from-window", "window-files", "survey",
          // read as "is it there" only (land pick refuses a word behind --use and --clear itself): each took the word behind it, "plugin write --in-place OURS NEW" lost OURS (25 Dec)
          "all-winners", "allow-overwrite", "drop", "errors-only", "free", "halt-on-no-material", "in-place", "include-tiered", "include-use-all", "keep-oldest",
          "no-baseline", "no-downloads", "no-faces", "no-halt", "no-nif-textures", "no-stats", "one-handed-exclusive", "opt-in-relevel", "patch-only", "run-xedit", "use-wham-exe", "write-plan" };

    private static bool TakesValue(string[] a, int i) => !a[i].StartsWith(ModIs, StringComparison.OrdinalIgnoreCase) && !Switches.Contains(a[i][2..]) && i + 1 < a.Length && !a[i + 1].StartsWith("--");

    /// <summary>--mod=NAME, for a mod whose name itself begins with "--". Only --mod: what guards the writing options looks for them as words of their own.</summary>
    private const string ModIs = "--mod=";

    internal static Dictionary<string, string> ParseOptions(string[] a)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < a.Length; i++)
            if (a[i].StartsWith(ModIs, StringComparison.OrdinalIgnoreCase)) d["mod"] = a[i][ModIs.Length..];
            else if (a[i].StartsWith("--")) d[a[i][2..]] = TakesValue(a, i) ? a[++i] : "true";
        return d;
    }

    /// <summary>Arguments that are neither an option (--x) nor an option's value.</summary>
    internal static List<string> Positional(string[] a)
    {
        var list = new List<string>();
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i].StartsWith("--")) { if (TakesValue(a, i)) i++; continue; }
            list.Add(a[i]);
        }
        return list;
    }

    /// <summary>%LOCALAPPDATA%\Concord\last-workspace.txt - the environment's LOCALAPPDATA wins, so a shell or a test can keep its own.</summary>
    private static string LastWorkspaceFile =>
        Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } la ? la : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Concord", "last-workspace.txt");

    /// <summary>The workspace a command without --workspace uses: CONCORD_WORKSPACE (one per shell or MCP server), else, for
    /// reading only (NoPlace), the last 'init' on this PC.</summary>
    private static string? DefaultWorkspace() =>
        EnvWorkspace() is { } env ? env
        : File.Exists(LastWorkspaceFile) ? File.ReadAllText(LastWorkspaceFile).Trim() : null;

    /// <summary>The last-workspace.txt default when it names a workspace that is still there (a folder with workspace.json),
    /// else null: a missing or empty file, or a list whose folder was deleted or moved, counts as no default (Grok p402 should-fix 1).
    /// CONCORD_WORKSPACE is not read: it is one shell's or server's, not the PC's.</summary>
    internal static string? UsableDefault()
    {
        try
        {
            var root = File.Exists(LastWorkspaceFile) ? File.ReadAllText(LastWorkspaceFile).Trim() : "";
            return root.Length > 0 && File.Exists(Path.Combine(root, "workspace.json")) ? root : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    private static int Init(Dictionary<string, string> o)
    {
        if (!o.TryGetValue("instance", out var instPath))
        {
            // the folder that holds ModOrganizer.ini: a portable MO2's own folder, else %LOCALAPPDATA%\ModOrganizer\<game>;
            // the global instances, then the ones MO2's Nexus link setting and Wabbajack's list of installs name (M20)
            var found = InstanceHints.Find(program: AppContext.BaseDirectory);
            return Fail("--instance DIR is required: the folder that holds ModOrganizer.ini (a portable MO2: its own folder; " +
                        @"otherwise %LOCALAPPDATA%\ModOrganizer\<game>)" +
                        (found.Instances.Count > 0 ? "\n  MO2 instances on this PC:\n" + RenderInstances(found).TrimEnd() : ""));
        }
        // the folder check's plain words (M21) for a folder Concord cannot use; a dropped ModOrganizer.exe / .ini is its folder
        // with the known instances, so a mods folder kept outside its instance still names it (as instances --check does)
        var check = FolderCheck.Check(instPath, InstanceHints.Find(program: AppContext.BaseDirectory).Instances.Select(i => i.Path).ToList());
        if (check.DroppedFile != null && check.Verdict == "ok") instPath = check.Use!;
        else if (check.Verdict != "ok")
            return Fail($"--instance {instPath}: {check.Message}" +
                        (check.Use != null && check.UseVerdict == "ok" ? $" (concord init --instance \"{check.Use}\")" : ""));
        // Skyrim LE (MO2's "Skyrim"), whose plugins and SKSE differ, is refused above with the folder check's words (review 22 Dec, C45)
        if (IsSkyrimVr(check.Game))
            Console.WriteLine($"note:      this MO2 is set up for {check.Game}. Concord reads its plugins, SkyrimVR.ini, SKSEVR and its plugins, the VR Address Library " +
                              "and its logs; changing settings in the running game (Concord Companion) does not work on VR. " +
                              "VR is new in Concord and hardly tried on real lists, so look twice at what it says about yours");
        var inst = new Instance(instPath);
        var profile = o.GetValueOrDefault("profile") ?? inst.SelectedProfile;
        inst.Profile(profile); // validates
        var ws = Workspace.Init(inst, profile, o.GetValueOrDefault("workspace"));
        OwnData.Remember(File.Exists(LastWorkspaceFile) ? File.ReadAllText(LastWorkspaceFile) : null, ws.Root);
        Console.WriteLine($"workspace: {ws.Root}");
        // --no-default (M18, Concord Desktop): the default of every other command line and AI session stays where it was;
        // --default-if-none (the window's setup step, Grok p402 (a)): this list becomes the default only when there is no
        // usable one, so an AI app added later finds it and an AI app already set up keeps its list
        if (o.ContainsKey("no-default")) Console.WriteLine("default:   unchanged");
        else if (o.ContainsKey("default-if-none") && UsableDefault() is { } kept)
            Console.WriteLine(string.Equals(kept, ws.Root, StringComparison.OrdinalIgnoreCase) ? "default:   this one already" : $"default:   unchanged ({kept})");
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LastWorkspaceFile)!);
            var was = File.Exists(LastWorkspaceFile) ? File.ReadAllText(LastWorkspaceFile).Trim() : null;
            Concord.Core.Util.AtomicFile.WriteAllText(LastWorkspaceFile, ws.Root);
            // one default per Windows user: every session's and command's call without --workspace follows it
            if (!string.Equals(was, ws.Root, StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"default:   commands that only read use this one when no --workspace is given; name it for the others{(was is { Length: > 0 } ? $" (was {was})" : "")}");
        }
        Console.WriteLine($"instance:  {inst.Path}");
        Console.WriteLine($"profile:   {profile}");
        Console.WriteLine($"game:      {inst.GamePath}");
        return RunSetup(ws);
    }

    /// <summary>concord setup - stage S0 preflight (Concord.Core.Setup.Preflight): required parts, what each optional tool /
    /// mod enables, what is missing and what to do; the setup questions still open. -> state\setup.md, state\setup.json</summary>
    private static int RunSetup(Workspace ws)
    {
        foreach (var n in Concord.Core.Setup.ToolInstall.RecoverAll()) Console.WriteLine($"note: {n}");
        var r = Concord.Core.Setup.Preflight.Run(new Instance(ws.Config.Instance), ws.Config.Profile, ws, Console.WriteLine);
        Json.Write(Path.Combine(ws.StateDir, "setup.json"), r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "setup.md"), Concord.Core.Setup.Preflight.Render(r));
        Console.WriteLine($"setup check: {string.Join(", ", r.Checks.GroupBy(c => c.Status).Select(g => $"{g.Count()} {g.Key}"))}");
        foreach (var c in r.Checks.Where(c => c.Status is "missing" or "warn" or "off"))
            Console.WriteLine($"  [{c.Status}] {c.Name}: {c.Detail}{(c.Fix != null ? " -> " + c.Fix : "")}");
        if (r.OpenQuestions.Count > 0) Console.WriteLine($"  {r.OpenQuestions.Count} setup questions open (concord ask status): {Concord.Core.Setup.Preflight.QuestionsAreForAi}");
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "setup.md")}");
        return r.Blocked ? 2 : 0;
    }

    /// <summary>The command being run (Dispatch sets it).</summary>
    private static string? _command;

    private static Workspace OpenWorkspace(Dictionary<string, string> o)
    {
        var root = o.GetValueOrDefault("workspace") ?? DefaultWorkspace() ??
                   throw new InvalidOperationException("no workspace: run 'concord init --instance DIR' first");
        var ws = Workspace.Open(root);
        OwnData.Remember(ws.Root);
        // the remembered default can be another profile's than you think (the last 'init' wins): say which one this is
        if (!o.ContainsKey("workspace") && _command != "status")
            Console.Error.WriteLine($"workspace: profile '{ws.Config.Profile}' ({ws.Root})");
        Concord.Core.HouseCarl.HouseCarlClient.Expected = (ws.Config.Instance, ws.Config.Profile);
        foreach (var h in HalfDone.Find(ws, Concord.Core.Setup.AppEnv.Current()))
            Console.Error.WriteLine($"half done: {h.Text}{(h.Next != null ? $" Next: {h.Next}" : "")}");
        // --with "Mod A;Mod B": analyse as if these (disabled) mods were enabled at top priority; nothing is written
        if (o.GetValueOrDefault("with") is { Length: > 0 } with)
            ws.AssumeEnabled.AddRange(with.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return ws;
    }

    /// <summary>The active plugins in load order with their files ("" = none on disk).</summary>
    private static IEnumerable<(string Name, string Path)> InOrder(Profile profile, VirtualData vdata) =>
        VirtualData.ActivePluginsInOrder(profile, vdata).Select(p => (p, vdata.Winner(p) is { Loose: true } w ? w.FullPath : ""));

    /// <summary>The workspace's profile with its ignore list applied; every ignored mod and plugin is logged, so leaving
    /// something out is never silent.</summary>
    private static Profile OpenProfile(Workspace ws, Instance inst, RunLog log)
    {
        var p = ws.OpenProfile(inst);
        // the profile's lists read once here, so what they hold that MO2 would not is said before the stage runs
        p.ModList();
        p.Plugins();
        foreach (var problem in p.Problems) log.Warn(problem);
        foreach (var m in p.IgnoredEnabled()) log.Info($"ignoring mod '{m}' (workspace ignore list)");
        var plugins = p.IgnoredPlugins();
        if (plugins.Count > 0) log.Info("ignoring plugins: " + string.Join(", ", plugins));
        return p;
    }

    /// <summary>The map context of a command that reads no plugin records, or leaves out the part that does: it runs once
    /// inventory, deps and extract have, and before 'concord records' one line says what waits for it. Every other
    /// command loads with MapContext.Load and refuses until records has run.</summary>
    private static Concord.Core.Map.MapContext LoadWithoutRecords(Workspace ws, Instance inst, RunLog log,
        string leftOut = "this reads no plugin records; what does (profile, facts, jobs, maps, dossiers, controls, rankings) waits for it",
        IReadOnlyCollection<string>? onlyMods = null)
    {
        var ctx = Concord.Core.Map.MapContext.Load(ws, inst, log, needsRecords: false, onlyMods: onlyMods);
        if (!ctx.HasRecords) Console.WriteLine($"note: 'concord records' has not run - {leftOut}");
        return ctx;
    }

    /// <summary>R2: the active plugins from state\plugins.json, for answers that need only them; null when a step is
    /// missing (records included), so those commands still refuse as MapContext.Load does.</summary>
    internal static HashSet<string>? ActivePluginNames(Workspace ws) =>
        Concord.Core.Map.MapContext.MissingStep(ws.StateDir) == null && Json.Read<List<PluginSummary>>(Path.Combine(ws.StateDir, "plugins.json")) is { } l
            ? l.Where(p => p.Active).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;

    /// <summary>concord ignore [add|remove MOD...]: the workspace ignore list (mods treated as disabled).</summary>
    private static int Ignore(Workspace ws, List<string> a, bool force = false)
    {
        var list = ws.IgnoredMods();
        if (a.Count > 0)
        {
            var known = new Instance(ws.Config.Instance).Profile(ws.Config.Profile).ModList().Select(m => m.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var mods = a.Skip(1).ToList();
            switch (a[0])
            {
                case "add" or "remove" when mods.Count == 0:
                    return Fail($"usage: concord ignore {a[0]} MOD... (name the mod folders)");
                case "add":
                {
                    // a name the modlist does not have is a typo or an unquoted name ("Hand Made" = two mods): refused
                    var unknown = mods.Where(m => !known.Contains(m)).ToList();
                    if (unknown.Count > 0 && !force)
                        return Fail($"not in this profile's modlist: {string.Join(", ", unknown.Select(m => $"'{m}'"))} - quote a name with spaces " +
                                    "(concord ignore add \"Mod Name\"), or add it anyway with --force");
                    foreach (var m in unknown) Console.WriteLine($"warning: '{m}' is not in this profile's modlist (added with --force)");
                    list.AddRange(mods.Where(m => !list.Contains(m, StringComparer.OrdinalIgnoreCase)));
                    break;
                }
                case "remove":
                    list.RemoveAll(x => mods.Contains(x, StringComparer.OrdinalIgnoreCase));
                    break;
                case "list":
                    break;
                default:
                    return Fail("usage: concord ignore [list | add MOD... | remove MOD...]");
            }
            if (a[0] != "list") ws.SetIgnoredMods(list);
        }
        var now = ws.IgnoredMods();
        Console.WriteLine(now.Count == 0 ? "ignore list is empty" : "ignored mods:" + string.Concat(now.Select(m => "\n  " + m)));
        return 0;
    }

    private static int RunInventory(Workspace ws)
    {
        var log = new RunLog();
        var run = ws.NewRunDir("inventory");
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        log.Info($"profile '{profile.Name}' ({profile.EnabledModsLowToHigh().Count} enabled mods)");
        var vdata = VirtualData.Build(profile, log);
        var cache = HashCache.Load(ws);
        var snap = Inventory.Take(profile, vdata, cache, log);
        cache.Save(log);
        var prevPath = Path.Combine(ws.StateDir, "inventory.json");
        var before = Json.Read<InventorySnapshot>(prevPath);
        var changes = Inventory.Compare(before, snap);
        Json.Write(prevPath, snap);
        Json.Write(Path.Combine(run, "changes.json"), changes);
        Json.Write(Path.Combine(ws.StateDir, "archives.json"), vdata.LoadedArchives.Select(a => new { a.Layer, a.Path }));
        log.Info($"changes vs last run: {changes.New.Count} new, {changes.Changed.Count} changed, " +
                 $"{changes.PatchedOnly.Count} patched-only, {changes.Removed.Count} removed, {changes.Unchanged.Count} unchanged" +
                 (changes.SameBasis.Count > 0 ? $"; {changes.SameBasis.Count} of the changed only in logs, caches, settings values or " +
                                                $"regenerated files (their maps stay current): {string.Join(", ", changes.SameBasis.Take(8))}" : ""));
        foreach (var w in vdata.Warnings.Take(20)) log.Info("warning: " + w);
        log.Save(Path.Combine(run, "log.txt"));
        Console.WriteLine($"run folder: {run}");
        return 0;
    }

    private static int RunDeps(Workspace ws)
    {
        var log = new RunLog();
        var run = ws.NewRunDir("deps");
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        var vdata = VirtualData.Build(profile, log);
        var g = DependencyGraph.Build(profile, vdata, log);
        WriteDeps(ws, g, log);
        RunLootCheck(ws, inst, vdata, g, log);
        RunLightIdCheck(ws, inst, profile, log);
        log.Save(Path.Combine(run, "log.txt"));
        Console.WriteLine($"run folder: {run}");
        return 0;
    }

    /// <summary>The dependency graph's state files (plugins, scripts, edges, health). 'deps' and 'extract' both write them, so
    /// an extract after mod changes leaves no stale script summaries or edges behind (update diffs read the edges).</summary>
    private static void WriteDeps(Workspace ws, DependencyGraph g, RunLog log)
    {
        Json.Write(Path.Combine(ws.StateDir, "plugins.json"), g.Plugins);
        Json.WriteLines(Path.Combine(ws.StateDir, "scripts.jsonl"), g.Scripts);
        Json.WriteLines(Path.Combine(ws.StateDir, "edges.jsonl"), g.Edges);
        Json.Write(Path.Combine(ws.StateDir, "health.json"), g.Health);
        var byKind = g.Edges.GroupBy(e => e.Kind).Select(k => $"{k.Key} {k.Count():N0}");
        log.Info("edges: " + string.Join(", ", byKind));
        log.Info($"health: {g.Health.MissingMasters.Count} master problems, {g.Health.UnlinkedScripts.Count} unlinked scripts, " +
                 $"{g.Health.UnreadableFiles.Count} unreadable files; {g.Health.OrphanEvents.Count} mod events no installed mod listens to (information, not a problem)");
    }

    /// <summary>LOOT's masterlist against this list (S1 health, S4 facts) -> state\loot.json, state\loot.md. Run by deps and
    /// extract; `concord loot` runs it alone.</summary>
    private static Concord.Core.Deps.LootReport RunLootCheck(Workspace ws, Instance inst, VirtualData vdata, DependencyGraph g, RunLog log)
    {
        var r = Concord.Core.Deps.Loot.Check(Concord.Core.Deps.Loot.DefaultMasterlist(inst), inst, vdata, g.Plugins, Path.Combine(ws.CacheDir, "crc32.json"));
        Json.Write(Path.Combine(ws.StateDir, "loot.json"), r);
        // LOOT's own fix suggestions (a message or requirement that links a page) as known fixes, named first
        var fixes = Concord.Core.Verify.KnownFixes.FromLoot(r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "loot.md"),
            (fixes.Count > 0 ? "## Known fixes first (LOOT's masterlist)\n\n" + string.Join("\n", fixes.Select(f => "- " + f)) + "\n\n" : "") + Concord.Core.Deps.Loot.Render(r));
        foreach (var f in fixes.Take(20)) log.Info(f);
        if (fixes.Count > 20) log.Info($"  ... {fixes.Count - 20} more known fixes from LOOT's masterlist in loot.md");
        int N(params string[] kinds) => r.Plugins.Count(p => p.Findings.Any(f => kinds.Contains(f.Kind)));
        log.Info(r.MasterlistDate == null
            ? $"LOOT: no masterlist at {r.Masterlist} - run LOOT once"
            : $"LOOT masterlist ({r.MasterlistDate}): {r.Plugins.Count} plugins with findings - {N("error")} with errors, {N("warn")} with warnings, " +
              $"{N("dirty")} dirty, {N("requirement")} missing a requirement, {N("incompatible")} with an incompatible file installed");
        return r;
    }

    /// <summary>Nexus facts -> state\nexus.json, state\nexus.md (cached a day). Extract runs it too; without a connection
    /// (or houseCARL) extract goes on with a warning and the facts of the last run.</summary>
    private static Concord.Core.Deps.NexusReport? RunNexusCheck(Workspace ws, Instance inst, InventorySnapshot inv, bool refresh, RunLog log, bool fatal = false)
    {
        try
        {
            var r = Concord.Core.Deps.NexusFacts.Collect(ws, inst, inv, refresh, log);
            Json.Write(Path.Combine(ws.StateDir, "nexus.json"), r);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "nexus.md"), Concord.Core.Deps.NexusFacts.Render(r));
            if (!fatal) log.Info(Concord.Core.Deps.NexusFacts.Summary(r));
            return r;
        }
        catch (Exception e)
        {
            if (Concord.Core.Deps.NexusFacts.NoAnswerIn(e)) Concord.Core.Deps.NexusFacts.NoteNoAnswer(Path.Combine(ws.StateDir, "nexus.json"));
            if (fatal) throw;
            log.Info($"warning: Nexus facts not refreshed ({e.Message.Split('\n')[0]}); the last ones stay in state\\nexus.json");
            return null;
        }
    }

    /// <summary>concord nexus [--refresh] - Nexus facts per installed mod (Deps\NexusFacts, through houseCARL's keyless
    /// Nexus tool; cached a day): the exact installed file still live / retired / withdrawn, the page's status and last
    /// update, Nexus requirements not installed. -> state\nexus.json, state\nexus.md</summary>
    private static int RunNexus(Workspace ws, bool refresh)
    {
        var log = new RunLog();
        var inst = new Instance(ws.Config.Instance);
        var inv = Json.Read<InventorySnapshot>(Path.Combine(ws.StateDir, "inventory.json")) ?? throw new InvalidOperationException("no inventory - run 'concord inventory' first");
        var r = RunNexusCheck(ws, inst, inv, refresh, log, fatal: true)!;
        Console.WriteLine(Concord.Core.Deps.NexusFacts.Summary(r));
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "nexus.md")}");
        return 0;
    }

    /// <summary>S1 runtime check of SKSE plugins -> state\skse-dlls.json, state\skse-dlls.md. Extract runs it too.</summary>
    private static Concord.Core.Deps.SkseDllReport RunDllCheck(Workspace ws, Instance inst, Concord.Core.Map.MapContext ctx, RunLog log, string? myGames = null)
    {
        var r = Concord.Core.Deps.SkseDlls.Build(ctx, inst, myGames);
        var fixes = DllKnownFixes(r, ctx.Data);
        // the known fixes in the JSON too (M8), so a window shows them without reading the .md
        r = r with { KnownFixes = fixes.Select(Concord.Core.Verify.KnownFixRef.Of).ToList() };
        Json.Write(Concord.Core.Deps.SkseDlls.FileFor(ws), r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "skse-dlls.md"),
            (fixes.Count > 0 ? "## Known fixes first\n\n" + string.Join("\n", fixes.Select(f => $"- {f.Line}. Source: {f.Source}")) + "\n\n" : "") + Concord.Core.Deps.SkseDlls.Render(r));
        log.Info(Concord.Core.Deps.SkseDlls.Summary(r));
        return r;
    }

    /// <summary>The known fixes (rules\knownfixes.json "dll" patterns) for what the SKSE plugin check found: a missing
    /// Address Library database and the like.</summary>
    private static List<Concord.Core.Verify.KnownFix> DllKnownFixes(Concord.Core.Deps.SkseDllReport r, VirtualData data) =>
        Concord.Core.Verify.KnownFixes.ForDlls(Concord.Core.Verify.KnownFixes.Load(),
            Concord.Core.Verify.KnownFixes.DllLines(r.Dlls, r.Runtime, f => data.Winner(f) != null));

    /// <summary>concord dlls [--my-games DIR] - will each SKSE plugin load on this game and SKSE (its declared version data
    /// by SKSE's own rules), and what SKSE's log of the last start said. -> state\skse-dlls.md</summary>
    private static int RunDlls(Workspace ws, Dictionary<string, string> o)
    {
        var log = new RunLog { Quiet = true };
        var inst = new Instance(ws.Config.Instance);
        var ctx = LoadWithoutRecords(ws, inst, log, "the natives check is left out (it needs the scripts attached to records; records runs it)");
        var r = RunDllCheck(ws, inst, ctx, log, o.GetValueOrDefault("my-games"));
        foreach (var f in DllKnownFixes(r, ctx.Data)) Console.WriteLine(f.Line);
        Console.WriteLine(Concord.Core.Deps.SkseDlls.Summary(r));
        foreach (var d in r.Dlls.Where(d => d.Wins && d.Verdict is "refused" or "unknown"))
            Console.WriteLine($"  {d.Verdict.ToUpperInvariant(),-8} {d.Mod}: {d.File} - {d.Why}{(d.Log != null ? $" [SKSE: {d.Log}]" : "")}");
        foreach (var d in r.Dlls.Where(Concord.Core.Deps.SkseDlls.Disagrees))
            Console.WriteLine($"  DISAGREE {d.Mod}: {d.File} - rules {d.Rules ?? d.Verdict}, SKSE \"{d.Log}\"");
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "skse-dlls.md")}");
        return 0;
    }

    /// <summary>concord papyrus [--log N|FILE] [--my-games DIR] - Papyrus log triage (S11): every error and warning of the last
    /// session's log (or Papyrus.N.log / a file) grouped by kind, script and message, each script given to its mod; facts,
    /// the stability score, dossiers and the early report read it. -> state\papyrus.json, state\papyrus.md</summary>
    private static int RunPapyrus(Workspace ws, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var ctx = LoadWithoutRecords(ws, inst, new RunLog { Quiet = true });
        var folder = Path.Combine(o.GetValueOrDefault("my-games") ?? Concord.Core.Verify.GameLogs.DefaultMyGames(inst), "Logs", "Script");
        var pick = o.GetValueOrDefault("log") ?? "0";
        var file = int.TryParse(pick, out var n) ? Path.Combine(folder, $"Papyrus.{n}.log") : pick;
        if (!File.Exists(file)) return Fail($"no Papyrus log at {file} (enable bEnableLogging under [Papyrus] in {inst.MainIni}, play once)");
        var r = Concord.Core.Verify.PapyrusTriage.Read(file, script => ctx.Data.Winner($"scripts/{script.ToLowerInvariant()}.pex")?.Layer is { } l &&
                                                                       l != VirtualData.GameLayer ? l : null);
        if (Concord.Core.Mo2.Sessions.Note(inst.Path, ws.Config.Profile, file, "This Papyrus log") is { } other) r.Notes.Insert(0, other);
        // MO2's session logs are only in the instance that started the game; the SKSE log tells another instance's run
        else if (pick == "0" && Concord.Core.Verify.Verifier.ForeignSession(Concord.Core.Verify.GameLogs.Read(MyGames(o, inst), vr: inst.IsVr).SkseDlls, ctx.Data) is { } foreign)
            r.Notes.Insert(0, "This Papyrus log comes from a game session of another list: " + foreign);
        Json.Write(Concord.Core.Verify.PapyrusTriage.FileFor(ws), r);
        // known fixes first: an error family a published fix mod is made for (rules\knownfixes.json "papyrus" patterns)
        var fixes = Concord.Core.Verify.KnownFixes.ForPapyrus(Concord.Core.Verify.KnownFixes.Load(), r.Groups.Select(g => $"{g.Script}: {g.Template}"));
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "papyrus.md"),
            (fixes.Count > 0 ? "## Known fixes first\n\n" + string.Join("\n", fixes.Select(f => $"- {f.Line}. Source: {f.Source}")) + "\n\n" : "") + Concord.Core.Verify.PapyrusTriage.Render(r));
        foreach (var f in fixes) Console.WriteLine(f.Line);
        Console.WriteLine(Concord.Core.Verify.PapyrusTriage.Summary(r));
        if (r.Notes.FirstOrDefault(x => x.Contains("comes from a game session")) is { } sessionNote) Console.WriteLine("  NOTE: " + sessionNote);
        foreach (var m in r.Mods.Where(m => m.CountingGroups > 0).Take(15))
            Console.WriteLine($"  {m.Mod}: {m.Errors} errors, {m.Warnings} warnings, {m.CountingGroups} error group(s) counted ({string.Join(", ", m.Kinds)})");
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "papyrus.md")}");
        return 0;
    }

    /// <summary>concord cosave [SAVE] [--my-games DIR]: the SKSE co-save of a save (default: the newest in the profile's saves
    /// folder), read-only - which SKSE plugins keep data in it and how much, the plugin list at save time against the
    /// profile now, the SKSE / game versions it was saved with. -> state\cosave.json, state\cosave.md</summary>
    private static int RunCoSave(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var folder = Concord.Core.Verify.CoSave.SavesFolder(profile, o.GetValueOrDefault("my-games"));
        if (Concord.Core.Verify.CoSave.Find(folder, a.FirstOrDefault()) is not { } file)
            return a.Count > 0 ? Fail($"no co-save for '{a[0]}' in {folder}")
                : Fail($"no co-save (.skse) in {folder} - save once with SKSE running", Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.ess").Any() ? ErrorKeys.NoCoSave : ErrorKeys.NoSaves);
        var r = Concord.Core.Verify.CoSave.Read(file);
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        var (runtime, skse) = Concord.Core.Deps.SkseDlls.Versions(profile);
        var dlls = vdata.Files.Where(kv => kv.Key.StartsWith("skse/plugins/", StringComparison.Ordinal) && kv.Key.EndsWith(".dll", StringComparison.Ordinal) &&
                                           kv.Key.Count(c => c == '/') == 2 && kv.Value.Count > 0 && kv.Value[^1].Loose)
            .Select(kv => (Path.GetFileName(kv.Key), kv.Value[^1].FullPath)).ToList();
        Concord.Core.Verify.CoSave.Compare(r, VirtualData.ActivePluginsInOrder(profile, vdata), runtime, skse, dlls);
        var ignored = profile.IgnoredPlugins();
        r.NotActiveNow.RemoveAll(ignored.Contains);
        if (Concord.Core.Mo2.Sessions.Note(inst.Path, ws.Config.Profile, file, "This save") is { } other) r.Notes.Insert(0, other);
        Json.Write(Path.Combine(ws.StateDir, "cosave.json"), r);
        var md = Path.Combine(ws.StateDir, "cosave.md");
        // StorageUtil by key prefix (the save-health reader): what grows in the co-save
        Concord.Core.Verify.StorageUsage? storage = null;
        try { storage = Concord.Core.Verify.SaveHealth.ReadCoSave(file, Families(o), 15).Storage; }
        catch (Concord.Core.Verify.SaveHealth.ParseException) { }
        Concord.Core.Util.AtomicFile.WriteAllText(md, Concord.Core.Verify.CoSave.Render(r) + (storage != null ? Concord.Core.Verify.SaveHealth.RenderStorage(storage) : ""));
        Console.WriteLine(Concord.Core.Verify.CoSave.Summary(r));
        foreach (var n in r.Notes) Console.WriteLine("  NOTE: " + n);
        if (storage != null)
            Console.WriteLine($"  StorageUtil {storage.TotalBytes / 1048576.0:0.0} MB: " + string.Join(", ", storage.Prefixes.Take(5).Select(p => $"{p.Name} {p.Bytes / 1048576.0:0.00} MB")));
        foreach (var p in r.Plugins.OrderByDescending(p => p.Length).Take(10))
            Console.WriteLine($"  {p.Uid}: {p.Length:N0} bytes in {p.Records.Sum(x => x.Count)} record(s){(p.Named.Count > 0 ? " - id found in " + string.Join(", ", p.Named) : "")}{(p.Problem != null ? " - PROBLEM: " + p.Problem : "")}");
        Console.WriteLine($"-> {md}");
        return 0;
    }

    /// <summary>concord audio - the sound files of the list's mods by their headers: codecs the game does not read, odd
    /// formats (leads for audio crashes). -> state\audio.json, state\audio.md</summary>
    private static int RunAudio(Workspace ws)
    {
        var vdata = VirtualData.Build(ws.OpenProfile(new Instance(ws.Config.Instance)), new RunLog { Quiet = true });
        var r = Concord.Core.Verify.AudioCheck.Run(vdata);
        Json.Write(Concord.Core.Verify.AudioCheck.FileFor(ws), r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "audio.md"), Concord.Core.Verify.AudioCheck.Render(r));
        Console.WriteLine(Concord.Core.Verify.AudioCheck.Summary(r));
        foreach (var g in r.Findings.Where(f => f.Level == "bad").GroupBy(f => (f.Mod, f.What)).OrderByDescending(g => g.Count()).Take(12))
            Console.WriteLine($"  BAD {g.Key.Mod}: {g.Count()} file(s) - {g.Key.What}");
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "audio.md")}");
        return 0;
    }

    /// <summary>concord loot - LOOT's masterlist against this list alone (deps and extract run it too).</summary>
    private static int RunLoot(Workspace ws)
    {
        var log = new RunLog();
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        var g = DependencyGraph.Build(profile, vdata, new RunLog { Quiet = true });
        RunLootCheck(ws, inst, vdata, g, log);
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "loot.md")}");
        return 0;
    }

    /// <summary>concord hccheck [--errors-only] [--no-faces] [--dialogue] [--force] - houseCARL's check over the mod plugins
    /// (ignored mods left out): dangling references, missing masters, unreadable records, unbound script properties (code
    /// settles the ones the script assigns itself), dark faces (facegen; not with --errors-only / --no-faces) and, with
    /// --dialogue, the dialogue of every mod quest records found (state\quests.jsonl) -> state\hccheck.json / .md.
    /// Reused while the load order is unchanged; after a change only the plugins that changed, or whose masters or scripts changed,
    /// are swept again for errors / scripts, and only the NPCs the change can touch for the faces (--force asks again for every plugin).</summary>
    private static int RunHcCheck(Workspace ws, bool withScripts, bool force, bool withFaces = false, bool withDialogue = false)
    {
        var log = new RunLog();
        log.Info("Plugin check: reading which files and scripts the list uses, then houseCARL is asked");
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        var summaries = Concord.Core.Deps.ScriptSummaryCache.Load(ws.CacheDir, fresh: force);
        var g = DependencyGraph.Build(profile, vdata, new RunLog { Quiet = true }, summaries);
        summaries.Save();
        var ignored = profile.IgnoredPlugins();
        var plugins = g.Plugins.Where(p => p.Layer != VirtualData.GameLayer && !ignored.Contains(p.Name))
            .Select(p => (p.Name, p.Layer)).ToList();
        var hashes = HashCache.Load(ws);
        // keyed under --force too: it asks again, and the next unchanged run reuses that answer
        var loadOrder = Concord.Core.Extract.LoadOrderKey.Lines(profile, vdata, hashes);
        var key = Hashing.Lines(loadOrder);
        // what the facegen, dialogue and scripts families read beside the plugins (HcInputs)
        var houseCarl = Concord.Core.Extract.LoadOrderKey.HouseCarlVersion();
        var active = g.Plugins.Select(p => new Concord.Core.Verify.HcCheck.FacePlugin(p.Name, Concord.Core.Extract.LoadOrderKey.PluginHash(vdata, hashes, p.Name),
            vdata.Winner(p.Name) is { Loose: true } w ? w.FullPath : null, p.Layer, p.Masters)).ToList();
        var classes = withScripts ? Concord.Core.Verify.HcCheck.PluginClasses(Path.Combine(ws.CacheDir, "housecarl", "hc_plugin_scripts.json"),
            active.Select(p => (p.Name, p.Hash, p.Path)).ToList()) : null;
        var inputs = new Concord.Core.Verify.HcCheck.HcInputs(
            withFaces ? Concord.Core.Verify.HcCheck.ReadFaceInputs(vdata, active, houseCarl) : null,
            withDialogue ? Hashing.Lines([Concord.Core.Verify.HcCheck.AssetKey(vdata, ["sound/voice/"], stat: false),
                Concord.Core.Verify.HcCheck.AssetKey(vdata, ["scripts/", "seq/"])]) : "-",
            withScripts ? Concord.Core.Verify.HcCheck.AssetKey(vdata, Concord.Core.Verify.HcCheck.ScriptPaths) : "-", classes);
        // a plugin swept again only when it, one of its masters or a script its records carry changed (--force: every plugin, the store refilled)
        var pluginKey = Concord.Core.Verify.HcCheck.PluginKeys(g.Plugins.Select(p => (p.Name, (IReadOnlyList<string>)p.Masters)),
            p => Concord.Core.Extract.LoadOrderKey.PluginHash(vdata, hashes, p), houseCarl,
            classes == null ? null : Concord.Core.Verify.HcCheck.ScriptTokens(vdata, g.Scripts, classes, inputs.ScriptAssets));
        // the scripts that name a script (extend it or use it as a type): where its properties can be set from outside
        // (this and the counts below are only read when the report is made again)
        var users = new Lazy<ILookup<string, string>>(() =>
            g.Scripts.SelectMany(s => s.Needs.Select(n => (Need: n, s.Name))).ToLookup(x => x.Need, x => x.Name, StringComparer.OrdinalIgnoreCase));
        // how many records of each plugin carry each script (the records step's attachments)
        var attachFile = Path.Combine(ws.StateDir, "attachments.jsonl");
        var attached = new FileInfo(attachFile);
        var carry = attached.Exists
            ? new Lazy<Dictionary<(string, string), int>>(() => Json.ReadLines<Concord.Core.Extract.ScriptAttachment>(attachFile)
                .GroupBy(a => (a.Plugin.ToLowerInvariant(), a.Script.ToLowerInvariant())).ToDictionary(x => x.Key, x => x.Select(a => a.FormId).Distinct().Count()))
            : null;
        if (carry == null) log.Warn("records has not run: unbound properties are not compared with the records that carry each script");
        // the dialogue family's seeds: every quest of a swept plugin (houseCARL validates each quest's own topics)
        List<string> seeds = [];
        if (withDialogue)
        {
            var questFile = Path.Combine(ws.StateDir, "quests.jsonl");
            var swept = plugins.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(questFile))
                seeds = Json.ReadLines<Concord.Core.Extract.QuestRecord>(questFile).Where(q => swept.Contains(q.Plugin))
                    .Select(q => q.FormId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            else log.Warn("records has not run: no quest list for the dialogue check (run 'concord records' first)");
        }
        // the facegen family's rows come in the load order of each NPC's record winner (the parts are joined by it)
        var loadIndex = g.Plugins.Select((p, i) => (p.Name, i)).GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().i, StringComparer.OrdinalIgnoreCase);
        var mdFile = Path.Combine(ws.StateDir, "hccheck.md");
        var kept = new Concord.Core.Verify.HcCheck.KeptReport(Path.Combine(ws.CacheDir, "housecarl", "hc_check_report.key"),
            attached.Exists ? Concord.Core.Verify.CheckKey.Content(attachFile) : "-", Concord.Core.Verify.HcCheck.FileFor(ws), mdFile);
        var r = Concord.Core.Verify.HcCheck.Run(plugins, new ScriptStore(vdata), s => users.Value[s],
            carry == null ? null : (p, s) => carry.Value.GetValueOrDefault((p.ToLowerInvariant(), s.ToLowerInvariant())),
            Path.Combine(ws.CacheDir, "housecarl"), key, withScripts, log, withFaces, seeds,
            p => vdata.Winner(p) is { Loose: true } w && new FileInfo(w.FullPath) is { Exists: true } fi ? fi.Length : 1,
            p => loadIndex.TryGetValue(p, out var i) ? i : int.MaxValue, pluginKey, inputs, force, kept,
            Concord.Core.Verify.HcCheck.MastersOf(g.Plugins), loadOrder,
            InOrder(profile, vdata));
        if (!kept.Same)
        {
            Json.Write(Concord.Core.Verify.HcCheck.FileFor(ws), r);
            Concord.Core.Util.AtomicFile.WriteAllText(mdFile, Concord.Core.Verify.HcCheck.Render(r));
        }
        kept.Done();
        var (errors, unbound) = Concord.Core.Verify.HcCheck.Counts(r.Rows);
        var (dialogue, faces) = Concord.Core.Verify.HcCheck.MoreCounts(r.Rows);
        log.Info($"houseCARL check: {errors:N0} open error(s), {unbound:N0} unbound properties nothing fills, " +
                 $"{r.Rows.Sum(x => x.Settled):N0} settled by code, {r.Unreadable.Count} unreadable record(s)" +
                 (withFaces ? $", {faces:N0} face(s) whose bake and record disagree" : "") +
                 (seeds.Count > 0 ? $", {dialogue:N0} dialogue finding(s) in {seeds.Count:N0} quests" : ""));
        foreach (var n in r.Notes) log.Warn(n);
        Console.WriteLine($"-> {mdFile}");
        return 0;
    }

    /// <summary>concord extract [--force]: inventory (cached hashes) + dependency graph (its state files too, as 'deps') + every extractor for every mod whose
    /// fingerprint has no catalog yet. --force re-extracts everything and lists every mod folder anew.</summary>
    private static int RunExtract(Workspace ws, bool force)
    {
        var log = new RunLog();
        var run = ws.NewRunDir("extract");
        var inst = new Instance(ws.Config.Instance);
        if (force) Concord.Core.Vfs.FileIndex.Forget(ws.CacheDir);
        var sum = ExtractMods(ws, inst, run, log, force);
        // the file list and the graph are done with; the map context below loads its own
        GC.Collect();
        // maps whose basis did not move follow the new fingerprints now, so update runs and the next stages see them current
        // both need the map context, which needs every first step; on a new workspace the SKSE plugin check runs without
        // the records (its natives check left out) and carrying maps waits for 'concord records'
        var missing = Concord.Core.Map.MapContext.MissingStep(ws.StateDir);
        if (missing is null or "records")
        {
            var mctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true }, needsRecords: false, lightCatalogs: true);
            if (mctx.HasRecords) CarryMaps(mctx, log, Concord.Core.Map.Rules.Jobs(ws));
            RunDllCheck(ws, inst, mctx, log);
        }
        if (missing != null)
            log.Info($"maps{(missing == "records" ? " and the SKSE natives check wait for 'concord records' (houseCARL)" : $" and the SKSE plugin check wait for 'concord {missing}'")} - run it next");
        log.Save(Path.Combine(run, "log.txt"));
        Console.WriteLine($"run folder: {run}");
        return sum.Failed == 0 ? 0 : 2;
    }

    /// <summary>extract's first part, on its own so that what it read is let go before the map context is loaded.</summary>
    private static Concord.Core.Extract.ExtractSummary ExtractMods(Workspace ws, Instance inst, string run, RunLog log, bool force)
    {
        var profile = OpenProfile(ws, inst, log);
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        log.Info($"virtual Data: {vdata.Files.Count:N0} paths");
        foreach (var w in vdata.Warnings.Take(20)) log.Info("warning: " + w);
        var cache = HashCache.Load(ws);
        var inv = Inventory.Take(profile, vdata, cache, log);
        cache.Save(log);
        var before = Json.Read<InventorySnapshot>(Path.Combine(ws.StateDir, "inventory.json"));
        Json.Write(Path.Combine(run, "changes.json"), Inventory.Compare(before, inv));
        Json.Write(Path.Combine(ws.StateDir, "inventory.json"), inv);
        KeepListHistory(ws, profile, log);
        Json.Write(Path.Combine(ws.StateDir, "archives.json"), vdata.LoadedArchives.Select(a => new { a.Layer, a.Path }));
        var g = DependencyGraph.Build(profile, vdata, log);
        WriteDeps(ws, g, log);
        RunLootCheck(ws, inst, vdata, g, log);
        RunLightIdCheck(ws, inst, profile, log);
        RunNexusCheck(ws, inst, inv, false, log);
        var sum = Concord.Core.Extract.Extractor.Run(ws, profile, vdata, g, inv, log, force);
        log.Info($"configs {sum.Configs:N0} ({sum.ConfigKeys:N0} keys) | MCM menus {sum.McmMenus} ({sum.McmOptions:N0} options) | " +
                 $"SkyrimNet packages {sum.SnPackages}, actions {sum.SnActions}, prompts {sum.SnPrompts}, runtime registrations {sum.SnRuntime} | " +
                 $"FNIS lists {sum.FnisLists} ({sum.FnisMissingBehavior} without behavior file) | OAR {sum.OarSubmods} | distributors {sum.Distributors}");
        foreach (var f in sum.Failures.Take(20)) log.Info("FAILED " + f);
        return sum;
    }

    /// <summary>The scan's look at the lists (ListDates.Look), for "what changed since". Whatever goes wrong there is one line in the log;
    /// the scan goes on.</summary>
    internal static void KeepListHistory(Workspace ws, Profile profile, RunLog log)
    {
        try { Concord.Core.Work.ListDates.Look(ws, profile); }
        catch (Exception e) { log.Info($"list history: not kept this time ({e.Message.ReplaceLineEndings(" ")})"); }
    }

    /// <summary>FeatureMaps.Carry: maps current only by their basis are stored under the new fingerprint; current maps
    /// without a basis get one.</summary>
    private static void CarryMaps(Concord.Core.Map.MapContext ctx, RunLog log, IReadOnlyList<Concord.Core.Map.JobRule> jobs)
    {
        var (carried, recorded) = Concord.Core.Map.FeatureMaps.Carry(ctx);
        if (carried.Count > 0)
            log.Info($"maps carried to a new fingerprint (only logs, caches, settings values or regenerated files changed): " +
                     $"{carried.Count} - {string.Join(", ", carried.Take(10))}{(carried.Count > 10 ? ", ..." : "")}");
        if (recorded > 0) log.Info($"map basis recorded for {recorded} current map(s)");
        var refreshed = Concord.Core.Map.FeatureMaps.RefreshRefs(ctx, jobs.Select(j => j.Id).ToHashSet());
        if (refreshed.Count > 0)
            log.Info($"maps updated (MCM controls now name their section; proposed jobs the list has now): {refreshed.Count} - " +
                     $"{string.Join(", ", refreshed.Take(10))}{(refreshed.Count > 10 ? ", ..." : "")}");
        var (same, again, kept, review) = Concord.Core.Map.FeatureDrafts.Carry(ctx, jobs);
        if (review.Count > 0)
            log.Warn($"naming-pass maps carried, but their scripts changed while their drafts did not - check them ('concord map show'): {string.Join(", ", review)}");
        foreach (var k in kept) log.Info("naming pass needed: " + k);
        if (same.Count > 0)
            log.Info($"naming-pass maps carried (their draft is unchanged): {same.Count} - {string.Join(", ", same.Take(10))}{(same.Count > 10 ? ", ..." : "")}");
        if (again.Count > 0)
            log.Info($"naming-pass maps expanded again from their stored answer (same groups, other members): {again.Count} - {string.Join(", ", again.Take(10))}");
    }

    /// <summary>concord records: through houseCARL, quests and dialogue lines with fragments (each fragment linked to the
    /// script calls it makes) and every script attachment in the mod plugins; then judges each unlinked script by how it
    /// can run. Writes state\quests.jsonl, dialogue.jsonl, attachments.jsonl, unlinked-scripts.json and
    /// missing-fragment-scripts.json.</summary>
    private static int RunRecords(Workspace ws, bool force)
    {
        var log = new RunLog();
        var run = ws.NewRunDir("records");
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        var g = DependencyGraph.Build(profile, vdata, new RunLog { Quiet = true });
        var store = new ScriptStore(vdata);
        var modPlugins = g.Plugins.Where(p => p.Layer != VirtualData.GameLayer).Select(p => p.Name).ToList();
        // houseCARL is asked only for what changed: the same plugins in the same order give the same records
        var hashes = HashCache.Load(ws);
        var reuse = new Concord.Core.Extract.RecordsReuse(Concord.Core.Extract.LoadOrderKey.Compute(profile, vdata, hashes),
            p => Concord.Core.Extract.LoadOrderKey.PluginHash(vdata, hashes, p), force);
        var r = Concord.Core.Extract.RecordsExtractor.Run(vdata, store, modPlugins, profile.IgnoredPlugins(),
            Path.Combine(ws.CacheDir, "housecarl"), log, reuse, g.Plugins.Select(p => p.Name).ToList());
        hashes.SaveIfChanged();
        Json.WriteLines(Path.Combine(ws.StateDir, "quests.jsonl"), r.Quests);
        Json.WriteLines(Path.Combine(ws.StateDir, "dialogue.jsonl"), r.Dialogue);
        Json.WriteLines(Path.Combine(ws.StateDir, "attachments.jsonl"), r.Attachments);

        // which records lose behaviour because their fragment script is not in the load order
        var users = r.Quests.Where(q => q.FragmentScript != null && r.MissingFragmentScripts.Contains(q.FragmentScript))
            .Select(q => (Script: q.FragmentScript!, Record: $"QUST {q.EditorId ?? q.FormId}", q.Plugin, Info: (string?)null))
            .Concat(r.Dialogue.Where(d => d.FragmentScript != null && r.MissingFragmentScripts.Contains(d.FragmentScript))
                .Select(d => (Script: d.FragmentScript!, Record: $"INFO {d.FormId} in {d.Topic ?? "?"}", d.Plugin, Info: (string?)d.FormId))).ToList();
        var behind = Concord.Core.Verify.LineOrder.NeverReached(users.Select(u => u.Info).OfType<string>(), InOrder(profile, vdata));
        var sources = vdata.Files.Keys.Where(k => k.EndsWith(".psc")).GroupBy(k => k[(k.LastIndexOf('/') + 1)..^4])
            .ToDictionary(x => x.Key, x => x.ToList());
        var missingFragments = users.GroupBy(u => u.Script, StringComparer.OrdinalIgnoreCase)
            .Select(x => new Concord.Core.Extract.MissingFragment(x.Key, x.First().Plugin, x.Select(u => u.Record).ToList(),
                sources.GetValueOrDefault(x.Key.ToLowerInvariant()) ?? [],
                Concord.Core.Extract.MissingFragment.WhyUnused(x.Key, x.Select(u => u.Info).OfType<string>().ToList(), x.Count(u => u.Info == null), behind))).OrderBy(x => x.Plugin, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Script, StringComparer.OrdinalIgnoreCase).ToList();
        Json.Write(Path.Combine(ws.StateDir, "missing-fragment-scripts.json"), missingFragments);
        log.Info($"missing fragment scripts: {missingFragments.Count(m => m.Unused == null)} ({missingFragments.Count(m => m is { Unused: null, SourceShipped.Count: > 0 })} have shipped source)" +
                 (missingFragments.Count(m => m.Unused != null) is > 0 and var idle ? $"; {idle} more that nobody misses" : ""));

        var unlinked = ScriptClassifier.Classify(g.Scripts, r.Attachments, store);
        Json.Write(Path.Combine(ws.StateDir, "unlinked-scripts.json"), unlinked);
        log.Info("unlinked scripts: " + string.Join(", ", ScriptClassifier.VerdictOrder
            .Select(v => $"{unlinked.Count(u => u.Verdict == v)} {v}")));
        // the census last: its file says records has run (MapContext.Steps), so every other record file is written by then
        Json.Write(Path.Combine(ws.StateDir, "plugin-census.json"), r.Census);
        // houseCARL reads MO2's selected profile; the client refuses unless it is this workspace's, so this names it
        Json.Write(Concord.Core.Map.MapContext.RecordsSourceFile(ws.StateDir),
            new Concord.Core.Map.RecordsSource(ws.Config.Profile, DateTime.Now.ToString("s"), modPlugins.Count,
                Concord.Core.HouseCarl.HouseCarlClient.BoundInstance,
                Concord.Core.HouseCarl.HouseCarlClient.Binding ?? "not checked: no houseCARL call needed the load order in this run"));
        // attachments were read from mod plugins only; a replaced VANILLA script may be attached in a vanilla record only
        var vanillaReplaced = unlinked.Where(u => u.AttachedTo.Count == 0 &&
            vdata.Files.GetValueOrDefault($"scripts/{u.Script.ToLowerInvariant()}.pex")?.Any(p => p.Layer == VirtualData.GameLayer) == true).ToList();
        foreach (var u in vanillaReplaced)
            log.Warn($"{u.Script} replaces a vanilla script; vanilla attachments were not read, so '{u.Verdict}' may be too mild");
        // an SKSE plugin check made before the records left its natives check out (it needs the attached scripts): again
        if (Json.Read<Concord.Core.Deps.SkseDllReport>(Concord.Core.Deps.SkseDlls.FileFor(ws)) is { Natives: null } &&
            Concord.Core.Map.MapContext.MissingStep(ws.StateDir) == null)
            RunDllCheck(ws, inst, Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true }), log);
        // an extra: what it cannot do must not cost the records
        try { RunLostCheck(ws, inst, profile, vdata, store, g, log); }
        catch (Exception e) when (e is not OutOfMemoryException) { log.Warn($"lost settings: not checked ({e.Message})"); }
        log.Save(Path.Combine(run, "log.txt"));
        Console.WriteLine($"run folder: {run}");
        return r.Notes.Count == 0 ? 0 : 2;
    }

    /// <summary>concord profile: what every mod is and whether it needs a feature map. Writes state\profiles.json.</summary>
    private static int RunProfile(Workspace ws)
    {
        var log = new RunLog();
        var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), log);
        var profiles = ctx.Inventory.ModsByName.Keys.Select(m => Concord.Core.Map.ModProfiler.Profile(ctx, m))
            .OrderByDescending(p => p.Priority).ToList();
        Json.Write(Path.Combine(ws.StateDir, "profiles.json"), profiles);
        log.Info($"profiles: {profiles.Count} mods, {profiles.Count(p => p.NeedsMapping)} need a feature map");
        foreach (var g in profiles.GroupBy(p => p.Why).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Count(),4}  {(g.First().NeedsMapping ? "map " : "auto")}  {g.Key}");
        return 0;
    }

    /// <summary>concord report early: what a user can act on before the mods are mapped - problems, settings files one mod
    /// replaces in another, likely competitors for exclusive jobs, key clashes. Facts only -> state\early-report.md.</summary>
    private static int RunReport(Workspace ws, List<string> a)
    {
        if (a.Count != 1 || a[0] is not ("early" or "ingame" or "configs" or "gameini")) return Fail("usage: concord report early | ingame | configs | gameini");
        // configs and the game INIs read no plugin records; the early report (unlinked scripts, missing fragments, tiers)
        // and the in-game entries (attached scripts, dialogue) do
        var inst = new Instance(ws.Config.Instance);
        var ctx = a[0] is "configs" or "gameini"
            ? LoadWithoutRecords(ws, inst, new RunLog { Quiet = true })
            : Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true });
        if (a[0] == "gameini")
        {
            // the game INIs as the engine resolves them: Skyrim.ini, SkyrimCustom.ini, plugin INIs, SkyrimPrefs.ini, INI Tweaks
            var gi = Concord.Core.Map.GameInis.Read(ctx);
            Json.Write(Path.Combine(ws.StateDir, "game-ini.json"), gi);
            var gmd = Path.Combine(ws.StateDir, "game-ini.md");
            Concord.Core.Util.AtomicFile.WriteAllText(gmd, Concord.Core.Map.GameInis.Render(gi));
            Console.WriteLine($"{gi.Settings.Count} game INI settings from {gi.Files.Count} files; {gi.Findings.Count} findings -> {gmd}");
            foreach (var f in gi.Findings) Console.WriteLine("  - " + f);
            return 0;
        }
        if (a[0] == "configs")
        {
            // every config-format file the game reads, by role: which are settings, which are data, translations, tool state
            var rows = ctx.Catalogs.SelectMany(kv => kv.Value.Configs.Where(c => c.Wins).Select(c => new { mod = kv.Key, path = c.Path, role = c.Role, keys = c.KeyCount }))
                .OrderBy(r => r.mod, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.path, StringComparer.Ordinal).ToList();
            Json.Write(Path.Combine(ws.StateDir, "config-roles.json"), rows);
            foreach (var g in rows.GroupBy(r => r.role).OrderByDescending(g => g.Count()))
                Console.WriteLine($"  {g.Key,-13} {g.Count(),5} files {g.Sum(r => r.keys),8} keys  {g.Select(r => r.mod).Distinct().Count(),4} mods");
            Console.WriteLine($"-> {Path.Combine(ws.StateDir, "config-roles.json")}");
            return 0;
        }
        if (a[0] == "ingame")
        {
            // books, spells / powers, items, activators, perks and dialogue lines that open a menu or change a setting
            var menus = Concord.Core.Map.InGameMenus.Find(ctx);
            Json.Write(Path.Combine(ws.StateDir, "ingame-menus.json"), menus);
            var md = Path.Combine(ws.StateDir, "ingame-menus.md");
            Concord.Core.Util.AtomicFile.WriteAllText(md, Concord.Core.Map.InGameMenus.Render(menus));
            Console.WriteLine($"{menus.Count} in-game entries -> {md}");
            return 0;
        }
        var text = Concord.Core.Map.EarlyReport.Build(ctx, Concord.Core.Map.Rules.Jobs(ws));
        var file = Path.Combine(ws.StateDir, "early-report.md");
        Concord.Core.Util.AtomicFile.WriteAllText(file, text);
        Console.WriteLine(text);
        Console.WriteLine($"-> {file}");
        return 0;
    }

    /// <summary>concord library status | export [MOD...] [--to DIR] | match [MOD...] [--apply]: the map library (M11).
    /// export: a library entry per reviewed Claude map of this list (default: the MO2 instance's library, shared by its
    /// profiles). match: for every mod that needs a map, whether a library map describes what the game runs HERE - the
    /// mod's files by content, the files other mods replace, the records other plugins win, the scripts it uses from other
    /// mods, its plugins and archives, then a check against this list's extraction -> state\library-match.md. --apply
    /// stores the exact matches and stages the partial / variant ones with a re-check brief (staging\library\), which
    /// 'map status' / 'map plan' then show as the recheck tier.</summary>
    private static int RunLibrary(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        const string usage = "usage: concord library status | export [MOD...] [--to DIR] | match [MOD...] [--apply] [--from DIR]\n" +
                             "       concord library decisions status | export [MOD...] [--to DIR] | match [MOD...] [--apply] [--from DIR]";
        if (a.Count == 0) return Fail(usage);
        if (a[0] == "decisions") return RunDecisionLibrary(ws, a.Skip(1).ToList(), o);
        var cmp = StringComparer.OrdinalIgnoreCase;
        var inst = new Instance(ws.Config.Instance);
        var log = new RunLog();
        var dirs = new[] { Concord.Core.Map.MapLibrary.UserDir(inst), Concord.Core.Map.MapLibrary.ShippedDir() };
        if (a[0] == "status")
        {
            var lib = Concord.Core.Map.MapLibrary.Load(dirs, log);
            foreach (var d in dirs.OfType<string>().Distinct(cmp))
                Console.WriteLine($"{d}: {lib.Count(x => x.File.StartsWith(d, StringComparison.OrdinalIgnoreCase))} entries");
            foreach (var g in lib.GroupBy(x => x.Entry.Mod, cmp).OrderBy(g => g.Key, cmp))
                Console.WriteLine($"  {g.Key}: {string.Join(", ", g.Select(x => $"{x.Entry.Version ?? "?"} ({x.Entry.Map.Features.Count} features, {x.Entry.Environment.Count} facts, {x.Entry.Map.MappedBy})"))}");
            return 0;
        }
        if (a[0] is not ("export" or "match")) return Fail(usage);
        var ctx = Concord.Core.Map.MapContext.Load(ws, inst, log);
        var jobs = Concord.Core.Map.Rules.Jobs(ws);
        var cache = HashCache.Load(ws);
        var work = Path.Combine(ws.CacheDir, "library");
        var named = ResolveMods(ctx, a.Skip(1), out var unknown);
        if (unknown > 0) return 1;
        Concord.Core.HouseCarl.HouseCarlClient? hc = null;
        try { hc = Concord.Core.HouseCarl.HouseCarlClient.Start(); }
        catch (Exception e) { log.Warn($"houseCARL not available ({e.Message}): record overrides cannot be checked, so nothing can match exactly"); }
        using var _ = hc;
        if (a[0] == "export")
        {
            if (hc == null) return Fail("export needs houseCARL: an entry without this list's record overrides could never be matched exactly");
            var to = o.GetValueOrDefault("to") ?? Concord.Core.Map.MapLibrary.UserDir(inst);
            var n = 0;
            foreach (var m in (named.Count > 0 ? named : ctx.Inventory.ModsByName.Keys.ToList()).Order(cmp))
            {
                var (map, stale) = Concord.Core.Map.FeatureMaps.Load(ctx, m);
                if (map == null || stale) { if (named.Count > 0) log.Warn($"{m}: no current map"); continue; }
                // reviewed Claude maps only: Concord writes its own maps anywhere, and an exact reuse is in the library already
                if (map.MappedBy is "auto" or "code" || map.MappedBy.StartsWith("library (") && !map.MappedBy.Contains("re-check")) continue;
                var (entry, notes) = Concord.Core.Map.MapLibrary.Export(ctx, map, cache, hc, jobs, work);
                var file = Concord.Core.Map.MapLibrary.EntryFile(to, entry);
                Json.Write(file, entry);
                n++;
                Console.WriteLine($"  {m}: {entry.Map.Features.Count} features, {entry.Manifest.Count} key files, {entry.Environment.Count} facts" +
                                  (notes.Count > 0 ? $" ({string.Join("; ", notes)})" : "") + $" -> {file}");
            }
            cache.SaveIfChanged();
            log.Info($"library: {n} entries written to {to}");
            return 0;
        }
        // --from DIR: only that library (a downloaded one, a test)
        var library = Concord.Core.Map.MapLibrary.Load(o.GetValueOrDefault("from") is { Length: > 0 } from ? [from] : dirs, log);
        // every mod that needs a Claude map and has none for its current fingerprint (a code map may be replaced)
        var mods = named.Count > 0 ? named : ctx.Inventory.ModsByName.Keys.Where(m =>
        {
            if (!Concord.Core.Map.ModProfiler.Profile(ctx, m).NeedsMapping) return false;
            var (map, stale) = Concord.Core.Map.FeatureMaps.Load(ctx, m);
            return map == null || stale || map.MappedBy == "code";
        }).Order(cmp).ToList();
        var results = new List<Concord.Core.Map.LibraryMatch>();
        var stagedDir = Path.Combine(ws.StagingDir, "library");
        int stored = 0, staged = 0;
        var apply = o.ContainsKey("apply");
        foreach (var m in mods)
        {
            var (match, map) = Concord.Core.Map.MapLibrary.Match(ctx, m, library, cache, hc, jobs, work);
            results.Add(match);
            if (match.Verdict == "none" || map == null) continue;
            Console.WriteLine($"  {m}: {match.Verdict} - reuse {match.Reused.Count}, re-check {match.Recheck.Count}" +
                              (match.Unattributed.Count > 0 ? $", {match.Unattributed.Count} other change(s)" : "") +
                              (match.Merged.Count > 0 ? $", {match.Merged.Count} merged record(s)" : ""));
            if (!apply) continue;
            if (match.Verdict == "exact") { Concord.Core.Map.FeatureMaps.Save(ctx, map); stored++; continue; }
            Directory.CreateDirectory(stagedDir);
            Json.Write(Path.Combine(stagedDir, m + ".json"), map);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(stagedDir, m + ".md"), Concord.Core.Map.MapLibrary.Brief(match));
            staged++;
        }
        var md = Path.Combine(ws.StateDir, "library-match.md");
        Concord.Core.Util.AtomicFile.WriteAllText(md, Concord.Core.Map.MapLibrary.Render(results, library.Count));
        if (apply)
        {
            // the matches 'map status' / 'map plan' read; matches of mods not checked this time are kept
            var file = Path.Combine(ws.StateDir, "library-match.json");
            var keep = (Json.Read<List<Concord.Core.Map.LibraryMatch>>(file) ?? []).Where(x => !mods.Contains(x.Mod, cmp));
            Json.Write(file, keep.Concat(results).OrderBy(x => x.Mod, cmp).ToList());
        }
        cache.SaveIfChanged();
        log.Info($"library: {library.Count} entries, {mods.Count} mods checked: " +
                 string.Join(", ", results.GroupBy(r => r.Verdict).Select(g => $"{g.Count()} {g.Key}")) +
                 (apply ? $"; stored {stored} exact, staged {staged} for re-check ({stagedDir})" : " (preview - --apply stores and stages)") + $" -> {md}");
        return 0;
    }

    /// <summary>concord library decisions status | export [MOD...] [--to DIR] | match [MOD...] [--apply] [--from DIR]: the
    /// decision library (DESIGN section 29; default folder: the MO2 instance's library, shared by its profiles).
    /// export: per mod its settings decisions row by row (with the option's signature, its menu script and what the
    /// decision rested on) and adapters; the reviewed job rankings with their candidates by content; the world verdicts.
    /// match: what of the library fits HERE, proven by code -> state\decision-library.md / .json; --apply writes the
    /// reused decisions into rows still undecided here (never over a decision made here), the adapters, the rankings of
    /// jobs not ranked here, the world verdicts of the last world check's candidates. The rest goes to the normal work.</summary>
    private static int RunDecisionLibrary(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        const string usage = "usage: concord library decisions status | export [MOD...] [--to DIR] | match [MOD...] [--apply] [--from DIR]";
        if (a.Count == 0 || a[0] is not ("status" or "export" or "match")) return Fail(usage);
        var cmp = StringComparer.OrdinalIgnoreCase;
        var inst = new Instance(ws.Config.Instance);
        var log = new RunLog();
        var dir = o.GetValueOrDefault(a[0] == "export" ? "to" : "from") is { Length: > 0 } d ? d : Concord.Core.Decide.DecisionLibrary.UserDir(inst);
        if (a[0] == "status")
        {
            var lib = Concord.Core.Decide.DecisionLibrary.LoadLibrary([dir], log);
            Console.WriteLine($"{dir}: {lib.Mods.Count} mod entries, {lib.Jobs.Count} job rankings, {lib.World.Count} world verdicts");
            foreach (var g in lib.Mods.GroupBy(x => x.Entry.Mod, cmp).OrderBy(g => g.Key, cmp))
                Console.WriteLine($"  {g.Key}: {string.Join(", ", g.Select(x => $"{x.Entry.Version ?? "?"} ({x.Entry.Settings.Count} decisions, {x.Entry.Adapters.Count} adapters, {x.Entry.Options.Count} options)"))}");
            foreach (var j in lib.Jobs.OrderBy(x => x.Entry.Job, cmp))
                Console.WriteLine($"  job {j.Entry.Job}: {j.Entry.Candidates.Count} candidates, owner {string.Join(", ", j.Entry.Decision.Owners.Select(x => x.Mod).DefaultIfEmpty("-"))}");
            return 0;
        }
        var ctx = Concord.Core.Map.MapContext.Load(ws, inst, log, needsRecords: false);
        var cache = HashCache.Load(ws);
        var proofs = new Concord.Core.Decide.DecisionLibrary.Proofs(ctx, cache);
        var named = ResolveMods(ctx, a.Skip(1), out var unknown);
        if (unknown > 0) return 1;
        var jobs = Concord.Core.Map.Rules.Jobs(ws);
        if (a[0] == "export")
        {
            var shared = Concord.Core.Decide.DecisionLibrary.Load(ws);
            int n = 0, rows = 0;
            foreach (var m in (named.Count > 0 ? named : ctx.Inventory.ModsByName.Keys.ToList()).Order(cmp))
            {
                var (entry, notes) = Concord.Core.Decide.DecisionLibrary.Export(ctx, m, cache, proofs, shared);
                if (entry == null) { if (named.Count > 0) log.Warn($"{m}: no decisions or adapters" + (notes.Count > 0 ? $" ({notes[0]})" : "")); continue; }
                var file = Concord.Core.Decide.DecisionLibrary.EntryFile(dir, entry);
                Json.Write(file, entry);
                n++;
                rows += entry.Settings.Count;
                Console.WriteLine($"  {m}: {entry.Settings.Count} decisions, {entry.Adapters.Count} adapters, {entry.Options.Count} options" +
                                  (notes.Count > 0 ? $" ({notes.Count} note(s): {notes[0]})" : "") + $" -> {file}");
            }
            var jn = 0;
            if (named.Count == 0)
            {
                // reviewed rankings only: code and drafts are recomputed for free
                foreach (var f in Directory.Exists(Path.Combine(ws.DecisionsDir, "jobs")) ? Directory.GetFiles(Path.Combine(ws.DecisionsDir, "jobs"), "*.json") : [])
                    if (Json.Read<Concord.Core.Map.JobDecision>(f) is { } jd && !jd.DecidedBy.StartsWith("code") && !jd.DecidedBy.StartsWith("draft"))
                    {
                        var je = Concord.Core.Decide.DecisionLibrary.ExportJob(ctx, jd, cache, jobs, shared);
                        Json.Write(Concord.Core.Decide.DecisionLibrary.JobFile(dir, je), je);
                        jn++;
                    }
                var world = Concord.Core.SkyrimNet.SnWorldCheck.Verdicts(ws);
                if (world.Count > 0)
                {
                    var wf = Concord.Core.Decide.DecisionLibrary.WorldFile(dir);
                    var all = Json.Read<Dictionary<string, Concord.Core.SkyrimNet.SnWorldVerdict>>(wf) ?? [];
                    foreach (var (k, v) in world) all[k] = v;
                    Json.Write(wf, all);
                }
                log.Info($"decision library: {n} mod entries ({rows} decisions), {jn} job rankings, {world.Count} world verdicts written to {dir}");
            }
            else log.Info($"decision library: {n} mod entries ({rows} decisions) written to {dir}");
            cache.SaveIfChanged();
            return 0;
        }
        var library = Concord.Core.Decide.DecisionLibrary.LoadLibrary([dir], log);
        var apply = o.ContainsKey("apply");
        var sheetDir = Path.Combine(ws.StateDir, "sheets");
        var mods = named.Count > 0 ? named
            : (Directory.Exists(sheetDir) ? Directory.GetFiles(sheetDir, "*.json") : []).Select(f => Path.GetFileNameWithoutExtension(f))
                .Where(ctx.Inventory.ModsByName.ContainsKey).Order(cmp).ToList();
        // rankings first: with --apply, the settings that rest on a job's ranking (source job:) can match in the same run
        var jobResults = new List<Concord.Core.Decide.JobMatch>();
        if (library.Jobs.Count > 0 && named.Count == 0)
        {
            if (!ctx.HasRecords) log.Warn("job rankings not matched: the job scan reads plugin records ('concord records' has not run)");
            else
            {
                var ids = new Dictionary<string, string>(cmp);
                string Id(string m) => ids.TryGetValue(m, out var id) ? id : ids[m] = Concord.Core.Map.MapLibrary.Manifest(ctx, m, cache).Id;
                foreach (var scan in Concord.Core.Map.JobScan.Run(ctx, jobs))
                {
                    var j = Concord.Core.Decide.DecisionLibrary.MatchJob(ctx, scan, library, Id, jobs);
                    if (j.Verdict is "none" or "here") continue;
                    jobResults.Add(j);
                    Console.WriteLine($"  job {j.Job}: {j.Verdict} - {j.Why}");
                    if (apply && j.Decision != null) Concord.Core.Map.JobDecisions.Save(ws.DecisionsDir, j.Decision);
                }
            }
        }
        var results = new List<Concord.Core.Decide.DecisionMatch>();
        var written = 0;
        // after the rankings (an applied ranking changes the roles a job: row rests on)
        var here = Concord.Core.Decide.DecisionLibrary.Load(ws);
        foreach (var m in mods)
        {
            var r = Concord.Core.Decide.DecisionLibrary.Match(ctx, m, library, cache, proofs, here);
            results.Add(r);
            if (r.Verdict == "none") continue;
            Console.WriteLine($"  {m}: {r.Verdict} - reuse {r.Reused.Count}" + (r.AdaptersReused.Count > 0 ? $" + {r.AdaptersReused.Count} adapter(s)" : "") +
                              $", back to work {r.Back.Count}" + (r.DecidedHere > 0 ? $", decided here already {r.DecidedHere}" : ""));
            if (apply) written += Concord.Core.Decide.DecisionLibrary.Apply(ws, r);
        }
        var worldKeys = named.Count == 0 ? Concord.Core.Decide.DecisionLibrary.MatchWorld(ws, library, apply) : [];
        var md = Path.Combine(ws.StateDir, "decision-library.md");
        Concord.Core.Util.AtomicFile.WriteAllText(md, Concord.Core.Decide.DecisionLibrary.Render(results, jobResults, worldKeys, library, apply));
        Json.Write(Path.Combine(ws.StateDir, "decision-library.json"), results.Where(r => r.Verdict != "none").ToList());
        cache.SaveIfChanged();
        log.Info($"decision library: {library.Mods.Count} mod entries, {mods.Count} mods checked: " +
                 string.Join(", ", results.GroupBy(r => r.Verdict).Select(g => $"{g.Count()} {g.Key}")) +
                 $"; reuse {results.Sum(r => r.Reused.Count)} decisions, back to work {results.Where(r => r.Verdict != "none").Sum(r => r.Back.Count)}" +
                 (jobResults.Count > 0 ? $"; rankings {jobResults.Count(j => j.Decision != null)} of {jobResults.Count}" : "") +
                 (worldKeys.Count > 0 ? $"; world verdicts {worldKeys.Count}" : "") +
                 (apply ? $" - written {written} decisions" : " (preview - --apply writes them)") + $" -> {md}");
        return 0;
    }

    /// <summary>concord strings MOD [--filter TEXT] [--all] [--limit N]: the strings of a mod's SKSE plugin DLLs - by
    /// default only the UI-like ones (labels and tooltips of a menu the DLL builds itself, which no MCM reading shows);
    /// --all lists every printable string. Read-only.</summary>
    private static int RunStrings(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count != 1) return Fail("usage: concord strings MOD [--filter TEXT] [--all] [--limit N]");
        var inst = new Instance(ws.Config.Instance);
        var dir = Path.Combine(inst.ModsDir, a[0]);
        if (!Directory.Exists(dir)) return Fail($"no mod folder '{a[0]}'");
        var all = o.ContainsKey("all");
        var filter = o.GetValueOrDefault("filter");
        var limit = int.TryParse(o.GetValueOrDefault("limit"), out var l) ? l : 600;
        if (limit < 1) return Fail($"--limit {o.GetValueOrDefault("limit")}: give 1 or more");
        var dlls = Concord.Core.Extract.ExtractContext.ListOwnFiles(dir)
            .Where(f => f.Rel.StartsWith("skse/plugins/") && f.Rel.EndsWith(".dll") && f.Rel.Count(c => c == '/') == 2).ToList();
        if (dlls.Count == 0) { Console.WriteLine($"{a[0]}: no SKSE plugin DLL"); return 0; }
        foreach (var d in dlls)
        {
            var strings = Concord.Core.Extract.SksePluginExtractor.Strings(File.ReadAllBytes(d.Full))
                .Where(s => all || Concord.Core.Extract.SksePluginExtractor.IsUiString(s))
                .Where(s => filter == null || s.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
            Console.WriteLine($"== {d.Rel}: {strings.Count} {(all ? "strings" : "UI-like strings")}{(filter != null ? $" containing '{filter}'" : "")} (file order)");
            foreach (var s in strings.Take(limit)) Console.WriteLine("  " + Concord.Core.Extract.Secrets.HideShapes(s));
            if (strings.Count > limit) Console.WriteLine($"  ... +{strings.Count - limit} more (--limit N or --filter TEXT)");
        }
        return 0;
    }

    /// <summary>concord menus: decompile every SkyUI MCM script through houseCARL (cached per script version) and read pages,
    /// sections, help, slider ranges and choices from the source. Writes state\menus.json; every later stage uses it.</summary>
    private static int RunMenus(Workspace ws)
    {
        var log = new RunLog();
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        var g = DependencyGraph.Build(profile, vdata, new RunLog { Quiet = true });
        var ectx = Concord.Core.Extract.ExtractContext.Build(vdata, g);
        var inv = Json.Read<InventorySnapshot>(Path.Combine(ws.StateDir, "inventory.json")) ?? throw new InvalidOperationException("run 'concord extract' first");
        var catalogs = new Dictionary<string, Concord.Core.Extract.ModCatalog>(StringComparer.OrdinalIgnoreCase);
        // only the menus are read here: side by side, the rest of each catalog skipped (one mod's configs can be 600 MB)
        var recs = inv.ModsByName.Values.ToList();
        var read = new Concord.Core.Extract.ModCatalog?[recs.Count];
        using (var meter = log.Part("reading the mods' menus from their catalogs", recs.Count, "mods"))
            Parallel.For(0, recs.Count, i =>
            {
                read[i] = Concord.Core.Extract.ModCatalog.Stored(
                    Path.Combine(ws.CatalogDir, recs[i].Name, recs[i].EffectiveFingerprint + ".json"), nameof(Concord.Core.Extract.ModCatalog.McmMenus));
                meter.Tick();
            });
        for (var i = 0; i < recs.Count; i++)
            if (read[i] is { } c) catalogs[recs[i].Name] = c;
        var menus = Concord.Core.Extract.MenuDecompiler.Run(catalogs, new ScriptStore(vdata), ectx, Path.Combine(ws.CacheDir, "decompiled"), log);
        Json.Write(Path.Combine(ws.StateDir, "menus.json"), menus);
        // settings menus a DLL draws as a web view (Magelight / PrismaUI), read from the view's script bundle
        Json.Write(Path.Combine(ws.StateDir, "webview-menus.json"), Concord.Core.Extract.WebViewMenus.Read(vdata, log));

        // display names and record-set pages of every SkyUI menu (decompiled or not), from the quest that carries it, and
        // the options frameworks build from other mods' records: both read the attachments, so without records neither
        // file is written (an empty one would pass for "no names, no runtime options")
        if (!Concord.Core.Map.MapContext.HasRecordsIn(ws.StateDir))
        {
            Console.WriteLine("note: 'concord records' has not run - menu names and pages set in quest records and the options " +
                              "frameworks build from records are left out; run 'concord menus' again after records");
            return 0;
        }
        var menuScripts = catalogs.Values.SelectMany(c => c.McmMenus).Where(m => m.Script != null && m.Source.StartsWith("skyui"))
            .Select(m => m.Script!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var attachments = Json.ReadLines<Concord.Core.Extract.ScriptAttachment>(Path.Combine(ws.StateDir, "attachments.jsonl"));
        var quests = attachments
            .Where(a => a.Type == "Quest" && a.How == "script" && menuScripts.Contains(a.Script))
            .Select(a => (a.Script, a.FormId)).Distinct().ToList();
        if (quests.Count == 0) log.Warn("no script attachments for the menu scripts");
        var hashes = HashCache.Load(ws);
        var loadOrderKey = Concord.Core.Extract.LoadOrderKey.Compute(profile, vdata, hashes);
        hashes.SaveIfChanged();
        var ids = Concord.Core.Extract.MenuDecompiler.ReadIdentities(quests, Path.Combine(ws.CacheDir, "housecarl", "hc_menu_quests.jsonl"), log, loadOrderKey)
            .Select(i => i with { Pages = i.Pages.Select(ectx.Tr).ToList() }).ToList();
        Json.Write(Path.Combine(ws.StateDir, "menu-identities.json"), ids);

        // options frameworks build at runtime from other mods' records (rules\runtime-menus.yaml)
        var modOfPlugin = (Json.Read<List<PluginSummary>>(Path.Combine(ws.StateDir, "plugins.json")) ?? [])
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Layer, StringComparer.OrdinalIgnoreCase);
        var runtime = Concord.Core.Extract.RuntimeOptions.Read(attachments, ectx.InheritsFrom, modOfPlugin,
            Path.Combine(ws.CacheDir, "housecarl", "hc_runtime_options.jsonl"), log, loadOrderKey);
        Json.Write(Path.Combine(ws.StateDir, "runtime-options.json"), runtime);
        return 0;
    }

    /// <summary>concord sheet [MOD...] [--full]: the settings sheet - every settable option (MCM, MCM Helper, settings files)
    /// with its live value and the user's own value. Without mods: every mod -> state\sheets\&lt;mod&gt;.json. With mods:
    /// prints their sheets as Claude reads them.</summary>
    private static int RunSheet(Workspace ws, List<string> mods, Dictionary<string, string> o)
    {
        if (UnknownMods(ws, mods) is { } bad) return bad;
        var log = new RunLog { Quiet = mods.Count > 0 };
        // R2: a sheet of named mods reads only their catalogs and those of mods sharing a file with them
        var ctx = LoadWithoutRecords(ws, new Instance(ws.Config.Instance), log,
            "menu names and pages set in quest records are left out ('concord menus' reads them once records has run)",
            mods.Count > 0 ? mods : null);
        var mem = Concord.Core.Decide.McmMemoryState.Load(ctx.Data);
        if (!mem.Installed) log.Warn("MCM Memory is not installed - MCM values can only be delivered through MCM Recorder or by hand");
        log.Info($"MCM Memory: {mem.Profiles.Count} profiles ({string.Join(", ", mem.Profiles.Select(p => $"{p.Name} {p.Entries.Count}"))}), active '{mem.Active}'");
        var names = ResolveMods(ctx, mods, out var unknown);
        if (mods.Count > 0 && names.Count == 0) return 1;
        var sheets = Concord.Core.Decide.Sheets.Build(ctx, mem, ctx.Tr, mods.Count > 0 ? names : null);
        var dir = Path.Combine(ws.StateDir, "sheets");
        Directory.CreateDirectory(dir);
        foreach (var s in sheets) Json.Write(Path.Combine(dir, s.Mod + ".json"), s);
        if (mods.Count > 0)
        {
            foreach (var s in sheets) Console.WriteLine(Concord.Core.Decide.Sheets.Render(s, o.ContainsKey("full") ? int.MaxValue : 60_000));
            foreach (var m in names.Where(n => sheets.All(s => !s.Mod.Equals(n, StringComparison.OrdinalIgnoreCase))))
                Console.WriteLine($"{m}: no settings");
            return unknown > 0 ? 1 : 0;
        }
        // a full run: sheets of mods that no longer have settings are stale
        var current = sheets.Select(s => s.Mod + ".json").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !current.Contains(Path.GetFileName(f)))) File.Delete(f);
        // decisions are keyed by id: every id must be unique
        var dupes = sheets.SelectMany(s => s.Settings).GroupBy(r => r.Id).Where(g => g.Count() > 1).ToList();
        foreach (var d in dupes.Take(10)) log.Warn($"duplicate setting id {d.Key} ({d.Count()} rows: {string.Join(", ", d.Select(r => r.Mod).Distinct())})");
        if (dupes.Count > 10) log.Warn($"... {dupes.Count - 10} more duplicate ids");
        var bySource = sheets.SelectMany(s => s.Settings).GroupBy(r => r.Source).Select(g => $"{g.Count():N0} {g.Key}");
        log.Info($"sheets: {sheets.Count} mods, {sheets.Sum(s => s.Rows):N0} settings ({string.Join(", ", bySource)}); " +
                 $"{sheets.Sum(s => s.Captured):N0} MCM options captured by MCM Memory, {sheets.Sum(s => s.UserChanged):N0} set by the user");
        return 0;
    }

    /// <summary>concord skyrimnet [layers | prompts | turns | world [LAYER] | actions | triggers | awareness | audit] - stage S8, SkyrimNet's layer.
    ///   layers     the content library resolved as SkyrimNet resolves it: layers in priority order, every path's copies
    ///   world      the user's world-rules pack (found by name and content, or pinned: world LAYER) and every other prompt
    ///              on the same topics; then the world check (below) on the fresh state
    ///   worldcheck the world rules against bridge texts and Chronicle meanings (RunWorldCheck)
    ///   prompts   overrides, identical copies, broken references, decorators, render evidence, overlapping prompts
    ///   turns      0.28 turn-taking: settings no longer read, overrides without speech_turn, the reserved _skyrimnet key,
    ///              Conversation.yaml
    ///   recall     0.28 rc3 memory recall and audio: the Decision Gate (your answer), its decisions route, the recall
    ///              settings, Record Recall Debug, Stream Audio, `*` carry-over tags, gate template overrides, Fateless models
    ///   actions    every action file checked against the load order; runtime actions; duplicates; switched-off ones
    ///   triggers   event types, operators, template variables, mod events, how often each can fire
    ///   awareness  per mod: every channel through which the AI hears of it; invisible mods and unseen features
    ///   audit      all of the above + state\skyrimnet\SUMMARY.md
    /// The live registries (decorators, runtime actions, event types) and render evidence come from SkyrimNet's own log of
    /// the last game session (--skse-logs DIR to point elsewhere). Writes state\skyrimnet\*.json / *.md.</summary>
    private static int RunSkyrimNet(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var action = a.Count > 0 ? a[0] : "layers";
        if (action == "budget") return RunSnBudget(ws, o);
        if (action is not ("layers" or "prompts" or "turns" or "recall" or "world" or "worldcheck" or "actions" or "triggers" or "awareness" or "usage" or "audit"))
            return Fail($"unknown: concord skyrimnet {action} (layers | prompts | turns | recall | world [LAYER] | worldcheck [judge KEY VERDICT NOTE | judge --file F | ban TERM... | unban TERM...] | actions | triggers | awareness | usage | budget | audit)");
        if (action == "worldcheck") return RunWorldCheck(ws, a, o);
        // actions, triggers and awareness check quests and script attachments; the content library, usage, world rules and
        // prompts read no plugin records (audit runs those and leaves the rest out until records has run)
        const string snLeftOut = "actions, triggers and awareness are left out (they check quests and script attachments)";
        var ctx = action is "actions" or "triggers" or "awareness"
            ? Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true })
            : action == "audit" ? LoadWithoutRecords(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true }, snLeftOut)
            : LoadWithoutRecords(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
        var st = Concord.Core.SkyrimNet.SnContent.Resolve(ctx.Data);
        // a what-if run (--with) never overwrites the real state
        var dir = Path.Combine(ws.StateDir, ws.AssumeEnabled.Count > 0 ? "skyrimnet-whatif" : "skyrimnet");
        if (ws.AssumeEnabled.Count > 0) Console.WriteLine($"WHAT-IF: as if enabled at top priority: {string.Join(", ", ws.AssumeEnabled)}");
        Directory.CreateDirectory(dir);
        Json.Write(Path.Combine(dir, "content.json"), st);
        var all = action == "audit";
        // the sheet rows of SkyrimNet's settings: read once for usage, turns and the summary
        var snRows = new Lazy<List<Concord.Core.Decide.SettingRow>>(() => Concord.Core.SkyrimNet.SnSettings.Rows(ctx, st));
        var summary = new List<string>();
        void Out(string line) { Console.WriteLine(line); summary.Add(line); }

        if (action == "layers" || all)
        {
            var shadowed = st.Entries.Count(e => e.Copies.Count > 1);
            Out($"content library: SkyrimNet {st.SkyrimNetVersion ?? "?"} (DLL), base content {st.BaseVersion ?? "?"}; {st.Layers.Count} layers; {st.Entries.Count} paths ({st.Entries.Count(e => e.Active)} active); " +
                $"{shadowed} provided by more than one layer; {st.SaveFiles} per-save files (not resolved)");
            if (!all)
            {
                Console.WriteLine("Layers, highest priority first:");
                foreach (var l in st.Layers)
                    Console.WriteLine($"  {(l.Enabled ? " " : "-")} {l.Id,-58} {l.Kind,-8} {l.Version ?? "",-10} {l.Files,5} files  " +
                                      $"from {string.Join(", ", l.Mods)}{(l.Problem != null ? "  ! " + l.Problem : "")}");
                foreach (var g in st.Entries.GroupBy(e => e.Root).OrderBy(g => g.Key))
                    Console.WriteLine($"  {g.Key}: {g.Count()} paths, {g.Count(e => !e.Active)} inactive, {g.Count(e => e.Copies.Count > 1)} shadowed");
            }
            foreach (var l in st.Layers.Where(l => l.Problem != null)) Out($"  layer {l.Id}: {l.Problem}");
            foreach (var e in st.Entries.Where(e => e.Note != null)) Out($"  ! {e.Root}/{e.Display}: {e.Note}");
            foreach (var g in st.NotLoaded.GroupBy(l => l.Mod))
                Out($"  NOT LOADED - {g.Key}: {g.Count()} file(s) only in the pre-Beta 25 places, which SkyrimNet no longer reads " +
                    $"(obsolete copies if the mod's layer renamed them, else content never migrated): {string.Join(", ", g.Select(l => l.File.Split('/')[^1]))}");
            foreach (var w in st.Warnings) Out("  warning: " + w);
            if (!all) return 0;
        }

        if (action == "usage" || all)
        {
            var u = Concord.Core.SkyrimNet.SnUsage.Run(ctx.Data, snRows.Value);
            Json.Write(Path.Combine(dir, "usage.json"), u);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "usage.md"), Concord.Core.SkyrimNet.SnUsage.Render(u));
            Out($"usage: {u.Models.Sum(m => m.Requests):N0} requests to {u.Models.Count} models over {u.ActiveHours} h of play; " +
                string.Join(", ", u.Models.Take(4).Select(m => $"{m.Model} {m.PerHour}/h ~{m.ApproxTokensPerRequest:N0} tok")) + " -> usage.md");
            if (!all) return 0;
        }
        if (action == "world" || all)
        {
            if (!all && a.Count > 1)
            {
                if (!st.Layers.Any(l => l.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase)))
                    return Fail($"no SkyrimNet layer '{a[1]}' (concord skyrimnet layers lists them)");
                Concord.Core.SkyrimNet.SnWorldRules.SavePin(ws, a[1]);
            }
            var wr = Concord.Core.SkyrimNet.SnWorldRules.Run(ws, st);
            Json.Write(Path.Combine(dir, "world-rules.json"), wr);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "world-rules.md"), Concord.Core.SkyrimNet.SnWorldRules.Render(wr));
            Out(Concord.Core.SkyrimNet.SnWorldRules.Summary(wr));
            var wc = Concord.Core.SkyrimNet.SnWorldCheck.Run(ws, wr, st);
            Json.Write(Path.Combine(dir, "world-check.json"), wc);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "world-check.md"), Concord.Core.SkyrimNet.SnWorldCheck.Render(wc));
            Out(Concord.Core.SkyrimNet.SnWorldCheck.Summary(wc));
            if (!all) return 0;
        }
        var log = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
        if (log == null) Out($"no SkyrimNet.log in {o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws))}: live registries and render evidence unavailable (start the game once)");
        else if (log.BuildWarning is { } newer) Out("NOTE: " + newer);
        // static SkyrimNetApi.RegisterDecorator calls in the mods' compiled scripts (extraction)
        var regs = ctx.Catalogs.SelectMany(kv => kv.Value.SkyrimNet.RuntimeRegistrations
                .Where(x => x.Kind.Equals("RegisterDecorator", StringComparison.OrdinalIgnoreCase) && !x.Name.StartsWith('<'))
                .Select(x => new Concord.Core.SkyrimNet.SnStaticDecorator(x.Name, kv.Key, x.Script))).ToList();
        // Papyrus.0.log sits beside the SKSE log folder's parent (My Games\Skyrim Special Edition\Logs\Script)
        var papyrusSpan = Concord.Core.Verify.GameLogs.PapyrusSpan(o.GetValueOrDefault("skse-logs") is { } sl ? Path.GetDirectoryName(sl.TrimEnd('\\', '/')) : Concord.Core.Verify.GameLogs.DefaultMyGames(InstanceOrNull(ws)));
        var pr = Concord.Core.SkyrimNet.SnPromptAudit.Run(st, log, regs, papyrusSpan);
        if (action == "prompts" || all)
        {
            Json.Write(Path.Combine(dir, "prompts.json"), pr);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "prompts.md"), Concord.Core.SkyrimNet.SnPromptAudit.Render(st, pr));
            Out($"prompts: {pr.Overrides.Count(x => x.Kind == "override")} overrides ({pr.Overrides.Count(x => x.ReplacesBase)} of SkyrimNet's own), " +
                $"{pr.Overrides.Count(x => x.Kind == "redundant")} identical copies, {pr.Problems.Count} problems, {pr.NotRegistered.Count} decorators never registered, " +
                $"{pr.RenderEvidence.Count} render findings, {pr.UnknownDecorators.Count} unverified functions, {pr.Overlaps.Count} overlapping pairs -> prompts.md");
            if (!all) return 0;
        }
        if (action == "turns" || all)
        {
            var tt = Concord.Core.SkyrimNet.SnTurnTaking.Run(ctx.Data, st, pr, snRows.Value, ctx.Catalogs);
            Json.Write(Path.Combine(dir, "turns.json"), tt);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "turns.md"), Concord.Core.SkyrimNet.SnTurnTaking.Render(tt));
            Out(Concord.Core.SkyrimNet.SnTurnTaking.Summary(tt));
            if (!all) return 0;
        }
        if (action == "recall" || all)
        {
            var rc = Concord.Core.SkyrimNet.SnRecall.Run(ctx.Data, st, pr, snRows.Value, log);
            Json.Write(Path.Combine(dir, "recall.json"), rc);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "recall.md"), Concord.Core.SkyrimNet.SnRecall.Render(rc));
            Out(Concord.Core.SkyrimNet.SnRecall.Summary(rc));
            foreach (var w in rc.Warnings) Out("  warning: " + w);
            if (!all) return 0;
        }
        void Summary()
        {
            var settings = snRows.Value;
            Out($"settings: {settings.Count} SkyrimNet settings in the sheets ({settings.Count(r => r.User != null)} changed by you) - decide them with concord_decide");
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "SUMMARY.md"), $"# SkyrimNet audit - {DateTime.Now:yyyy-MM-dd HH:mm}\n\n" + string.Join("\n", summary.Select(l => l.StartsWith("  ") ? "  -" + l[1..] : "- " + l)) + "\n");
            Console.WriteLine($"written: {dir}");
        }
        if (!ctx.HasRecords)
        {
            // only an audit gets here without records (the other actions returned above or need them)
            summary.Add($"'concord records' has not run: {snLeftOut}");
            Summary();
            return 0;
        }
        var ar = Concord.Core.SkyrimNet.SnActionAudit.Run(st, log, ctx, pr.Known, pr);
        if (action is "actions" or "awareness" || all)
        {
            Json.Write(Path.Combine(dir, "actions.json"), ar);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "actions.md"), Concord.Core.SkyrimNet.SnActionAudit.Render(ar));
            var files = ar.Actions.Where(x => x.Source == "file").ToList();
            if (action != "awareness")
                Out($"actions: {ar.Source}; {files.Count(x => x.Errors.Count > 0 && x.Active && x.UserEnabled != false)} action files cannot work, {files.Count(x => x.Errors.Count == 0 && x.Warnings.Count > 0)} with warnings -> actions.md");
            if (action == "actions") return 0;
        }
        var tr = Concord.Core.SkyrimNet.SnTriggerAudit.Run(st, log, ctx, pr.Known);
        if (action is "triggers" or "awareness" || all)
        {
            Json.Write(Path.Combine(dir, "triggers.json"), tr);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "triggers.md"), Concord.Core.SkyrimNet.SnTriggerAudit.Render(tr));
            if (action != "awareness")
                Out($"triggers: {tr.Triggers.Count}, {tr.Triggers.Count(x => x.Errors.Count > 0)} with errors, {tr.Triggers.Count(x => x.Errors.Count == 0 && x.Warnings.Count > 0)} with warnings; " +
                    $"{tr.ModEventsHeard.Count(kv => kv.Value.Count > 0)} of {tr.ModEventsHeard.Count} mod events scripts send have a trigger -> triggers.md");
            if (action == "triggers") return 0;
        }
        var aw = Concord.Core.SkyrimNet.SnAwareness.Run(ctx, st, ar, tr);
        Json.Write(Path.Combine(dir, "awareness.json"), aw);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "awareness.md"), Concord.Core.SkyrimNet.SnAwareness.Render(aw));
        Out($"awareness: {aw.Count} mods act at runtime - {string.Join(", ", aw.GroupBy(r => r.Verdict).Select(g => $"{g.Count()} {g.Key}"))} -> awareness.md");
        if (all) Summary();
        return 0;
    }

    /// <summary>concord skyrimnet worldcheck - world rules against bridge texts and Chronicle meanings, from the last
    /// `skyrimnet world` / audit's state (no profile or VFS read; the pack's prompt files by their stored paths).
    ///   worldcheck                            -> state\skyrimnet\world-check.md / .json; exit 2 on an error in a used spec
    ///   worldcheck judge KEY fits|bends|contradicts "NOTE"   Claude's verdict on one candidate pair
    ///   worldcheck judge --file F                            many: one "KEY verdict NOTE" line per pair (G5)
    ///   worldcheck ban TERM... | unban TERM...               the user's banned terms (answers\world-rules.json)</summary>
    private static int RunWorldCheck(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var sub = a.Count > 1 ? a[1] : "";
        if (sub == "judge" && o.TryGetValue("file", out var vf))
        {
            if (!File.Exists(vf)) return Fail($"no file {vf}");
            var (items, bad) = Concord.Core.SkyrimNet.SnWorldCheck.VerdictLines(File.ReadAllText(vf));
            var (stored, errors) = Concord.Core.SkyrimNet.SnWorldCheck.JudgeMany(ws, items);
            Console.WriteLine($"{stored} of {items.Count + bad.Count} verdict(s) stored; run 'concord skyrimnet worldcheck' again to see the effect");
            foreach (var e in bad.Concat(errors)) Console.WriteLine("  NOT STORED " + e);
            return bad.Count + errors.Count > 0 ? 1 : 0;
        }
        if (sub == "judge")
        {
            if (a.Count < 4) return Fail("usage: concord skyrimnet worldcheck judge KEY fits|bends|contradicts \"NOTE\" | judge --file F");
            if (Concord.Core.SkyrimNet.SnWorldCheck.Judge(ws, a[2], a[3], string.Join(" ", a.Skip(4))) is { } err) return Fail(err);
            Console.WriteLine($"{a[2]}: {a[3]} (stored; run 'concord skyrimnet worldcheck' again to see the effect)");
            return 0;
        }
        if (sub is "ban" or "unban")
        {
            if (a.Count < 3) return Fail($"usage: concord skyrimnet worldcheck {sub} TERM...");
            var terms = Concord.Core.SkyrimNet.SnWorldRules.Banned(ws);
            if (sub == "ban") terms.AddRange(a.Skip(2));
            else terms.RemoveAll(t => a.Skip(2).Contains(t, StringComparer.OrdinalIgnoreCase));
            Concord.Core.SkyrimNet.SnWorldRules.SaveBanned(ws, terms);
            Console.WriteLine($"banned: {(terms.Count > 0 ? string.Join(", ", Concord.Core.SkyrimNet.SnWorldRules.Banned(ws)) : "none")}");
            return 0;
        }
        if (sub.Length > 0) return Fail($"unknown: concord skyrimnet worldcheck {sub} (judge | ban | unban)");
        if (Concord.Core.SkyrimNet.SnWorldCheck.FromState(ws) is not { } s)
            return Fail("no SkyrimNet state yet: run 'concord skyrimnet world' (or audit) once");
        var r = Concord.Core.SkyrimNet.SnWorldCheck.Run(ws, s.Wr, s.St);
        var dir = Path.Combine(ws.StateDir, "skyrimnet");
        Json.Write(Path.Combine(dir, "world-check.json"), r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "world-check.md"), Concord.Core.SkyrimNet.SnWorldCheck.Render(r));
        Console.WriteLine(Concord.Core.SkyrimNet.SnWorldCheck.Summary(r));
        foreach (var f in r.Findings.Where(f => f.Level is "error" or "warning"))
            Console.WriteLine($"  {f.Level.ToUpperInvariant(),-8} {f.Kind} {f.Spec} {f.Field}: {f.Why}");
        return r.Findings.Any(f => f.Level == "error" && f.Used) ? 2 : 0;
    }

    /// <summary>concord keys FILE: a config file's keys exactly as Concord flattens them (INI / TOML / JSON / YAML), each with
    /// its value and the comment that documents it.</summary>
    private static int RunKeys(List<string> a)
    {
        if (a.Count != 1) return Fail("usage: concord keys FILE");
        if (!File.Exists(a[0])) return Fail($"no such file: {a[0]}");
        if (Concord.Core.SkyrimNet.SnFiles.PathProblem(a[0]) is { } closed) return Fail(closed);
        foreach (var k in Concord.Core.Extract.ConfigExtractor.Keys(Path.GetExtension(a[0]), Concord.Core.Extract.ExtractContext.ReadText(a[0])))
        {
            Console.WriteLine($"{k.Key} = {k.Value}");
            if (k.Help != null) Console.WriteLine("    # " + (Concord.Core.SkyrimNet.SnFiles.SecretIn(k.Help) ? Concord.Core.Extract.ConfigExtractor.SecretValue : k.Help).Replace("\n", "\n    # "));
        }
        return 0;
    }

    /// <summary>concord ask status | answer ID VALUE [--note TEXT] [--by WHO] | show - the questionnaire (S0 / S5).
    /// status lists the questions that apply to this modlist (rules\questions.yaml `when`), answered and open.</summary>
    private static int RunAsk(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("usage: concord ask status | answer ID VALUE [--note TEXT] | show");
        var questions = Concord.Core.Decide.Questions.All(ws);
        var answers = Concord.Core.Decide.Questions.Answers(ws);
        switch (a[0])
        {
            case "answer":
            {
                if (a.Count < 3) return Fail("usage: concord ask answer ID VALUE");
                var q = questions.FirstOrDefault(x => x.Id == a[1]);
                if (q == null) return Fail($"no question '{a[1]}'");
                var value = string.Join(" ", a.Skip(2));
                var opt = q.Options.FirstOrDefault(x => x.Equals(value, StringComparison.OrdinalIgnoreCase) ||
                                                        x.StartsWith(value + ":", StringComparison.OrdinalIgnoreCase));
                if (opt == null && q.Options.Count > 0)
                    Console.WriteLine($"note: '{value}' is not one of the options - stored as the user's own words");
                Concord.Core.Decide.Questions.SaveAnswer(ws, new Concord.Core.Decide.Answer(q.Id, opt ?? value, DateTime.Now.ToString("s"),
                    o.GetValueOrDefault("note"), o.GetValueOrDefault("by") ?? "user"));
                Console.WriteLine($"{q.Id} = {opt ?? value}");
                return 0;
            }
            case "show":
                foreach (var ans in answers.Values.OrderBy(x => x.Id))
                    Console.WriteLine($"{ans.Id} = {ans.Value}{(ans.Note != null ? $"  ({ans.Note})" : "")}  [{ans.By}, {ans.At}]");
                return 0;
            case "status":
            {
                var scan = Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [];
                var jobs = Concord.Core.Map.Rules.Jobs(ws);
                var inv = Json.Read<InventorySnapshot>(Path.Combine(ws.StateDir, "inventory.json"));
                var mods = inv?.ModsByName.Keys.ToList() ?? [];
                var applies = questions.Where(q => Concord.Core.Decide.Questions.Applies(q, scan, jobs, mods, answers)).ToList();
                foreach (var stage in applies.GroupBy(q => q.Stage).OrderBy(g => g.Key))
                {
                    Console.WriteLine($"== {stage.Key}: {stage.Count(q => answers.ContainsKey(q.Id))} of {stage.Count()} answered");
                    foreach (var q in stage)
                    {
                        if (answers.TryGetValue(q.Id, out var ans)) { Console.WriteLine($"  [x] {q.Id} = {ans.Value}"); continue; }
                        Console.WriteLine($"  [ ] {q.Id} ({q.Origin}): {q.Text}");
                        if (q.About != null) Console.WriteLine($"      why: {q.About}");
                        Console.WriteLine($"      options: {string.Join(" | ", q.Options)}{(q.Recommended != null ? $"   (recommended: {q.Recommended})" : "")}");
                    }
                }
                Console.WriteLine($"{questions.Count - applies.Count} bank question(s) do not apply to this modlist");
                return 0;
            }
            default:
                return Fail($"unknown: concord ask {a[0]}");
        }
    }

    /// <summary>concord decide auto [MOD...] [--dry-run] | status | check FILE | put FILE | show MOD [--all] - per-setting
    /// decisions (S6), stored at decisions\settings\&lt;mod&gt;.json and reconciled with the user's own values (rule A3).
    ///   auto  the rows code decides itself (the user's own values kept, debug / logging off, technical mods kept as they
    ///         are), only where nothing is decided yet</summary>
    private static int RunDecide(Workspace ws, List<string> a, bool autoDryRun = false, bool all = false, string? batch = null)
    {
        if (a.Count == 0) return Fail("usage: concord decide auto [MOD...] [--dry-run] | queue MOD...|--all | answer FILE [--dry-run] | status | check FILE | put FILE | show MOD");
        var sheetDir = Path.Combine(ws.StateDir, "sheets");
        Concord.Core.Decide.SheetFile? Sheet(string mod) => Concord.Core.Decide.Sheets.Stored(Path.Combine(sheetDir, mod + ".json"));
        Concord.Core.Decide.SettingDecisionFile? Decisions(string mod) => Json.Read<Concord.Core.Decide.SettingDecisionFile>(
            Concord.Core.Decide.SettingDecisions.FileFor(ws, mod));
        switch (a[0])
        {
            case "queue":
            {
                // the undecided settings as numbered items for Claude (Decide\DecideQueue): MOD... prints each queue;
                // --all writes every queue and prints the counts
                if (!Directory.Exists(sheetDir)) return Fail("no sheets - run 'concord sheet' first");
                if (a.Count < 2 && !all) return Fail("usage: concord decide queue MOD... | --all");
                var qctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
                var sheets = Directory.GetFiles(sheetDir, "*.json").Select(Concord.Core.Decide.Sheets.Stored).OfType<Concord.Core.Decide.SheetFile>()
                    .Where(s => qctx.Inventory.ModsByName.ContainsKey(s.Mod)).ToList();
                var answers = Concord.Core.Decide.Questions.Answers(ws);
                var jobIds = Concord.Core.Map.Rules.Jobs(ws).Select(j => j.Id).ToHashSet();
                var resolver = new Concord.Core.Decide.JobSwitches.Resolver(sheets, qctx.Tr);
                // rows a job decision switches: their items are marked [check: job:...]
                var jobRows = Concord.Core.Decide.JobSwitches.Check(ws, sheets, qctx.Tr, resolver).SelectMany(x => x.Ids.Select(id => (Id: id, x.Job)))
                    .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Job, StringComparer.OrdinalIgnoreCase);
                var targets = new List<Concord.Core.Decide.SheetFile>();
                foreach (var m in a.Skip(1))
                {
                    var s = sheets.FirstOrDefault(x => x.Mod.Equals(m, StringComparison.OrdinalIgnoreCase));
                    if (s == null) return Fail($"'{m}' has no settings sheet (or is not enabled) - 'concord sheet' builds them");
                    targets.Add(s);
                }
                if (targets.Count == 0) targets = sheets.OrderBy(s => s.Mod, StringComparer.OrdinalIgnoreCase).ToList();
                // code decides first: a mod with no decisions stored yet would show rows 'decide auto' settles
                var noDecisions = targets.Count(s => !File.Exists(Concord.Core.Decide.SettingDecisions.FileFor(ws, s.Mod)));
                if (noDecisions > 0)
                    Console.WriteLine($"note: {noDecisions} of these mods have no decisions stored - run 'concord decide auto' first: it takes the rows code decides " +
                                      "(your own values, logging, buttons, defaults nothing reaches) out of the queue");
                Directory.CreateDirectory(Concord.Core.Decide.DecideQueues.Dir(ws));
                var summary = new List<(string Mod, int Rows, int Items, int Chars)>();
                foreach (var s in targets)
                {
                    var (q, text) = Concord.Core.Decide.DecideQueues.Build(ws, qctx, s, Decisions(s.Mod), answers, jobIds, resolver, jobRows);
                    if (q.Items.Count == 0 && a.Count < 2) continue;
                    var file = Concord.Core.Decide.DecideQueues.FileFor(ws, s.Mod);
                    Json.Write(file, q);
                    Concord.Core.Util.AtomicFile.WriteAllText(Path.ChangeExtension(file, ".md"), text);
                    summary.Add((s.Mod, q.Items.Sum(i => i.Ids.Count), q.Items.Count, text.Length));
                    if (a.Count >= 2) Console.WriteLine(text);
                }
                if (a.Count < 2)
                {
                    // batches of whole queues up to --batch tokens (default 25k): one read and one answer file for several
                    // small mods; a mod larger than the limit is a batch of its own
                    var limit = int.TryParse(batch, out var bt) && bt > 0 ? bt : 25_000;
                    var qdir = Concord.Core.Decide.DecideQueues.Dir(ws);
                    foreach (var old in Directory.GetFiles(qdir, "batch-*.md")) File.Delete(old);
                    var batches = new List<List<string>>();
                    var size = 0;
                    foreach (var x in summary.OrderBy(x => x.Mod, StringComparer.OrdinalIgnoreCase))
                    {
                        if (batches.Count == 0 || size + x.Chars / 4 > limit && batches[^1].Count > 0) { batches.Add([]); size = 0; }
                        batches[^1].Add(x.Mod);
                        size += x.Chars / 4;
                    }
                    for (var i = 0; i < batches.Count; i++)
                    {
                        var file = Path.Combine(qdir, $"batch-{i + 1:00}.md");
                        Concord.Core.Util.AtomicFile.WriteAllText(file, Concord.Core.Decide.DecideQueues.Batch(batches[i].Select(m => File.ReadAllText(Path.ChangeExtension(Concord.Core.Decide.DecideQueues.FileFor(ws, m), ".md")))));
                        Console.WriteLine($"  batch-{i + 1:00}.md: {string.Join(", ", batches[i])}");
                    }
                    Console.WriteLine($"{batches.Count} batch file(s) of up to ~{limit:N0} tokens - read one, answer every mod in it in one file (a \"mod:\" block per mod)");
                    Console.WriteLine($"{summary.Count} mods: {summary.Sum(x => x.Rows):N0} undecided settings as {summary.Sum(x => x.Items):N0} items, " +
                                      $"~{summary.Sum(x => x.Chars) / 4:N0} tokens to read - 'concord decide queue MOD' prints one; queues in {Concord.Core.Decide.DecideQueues.Dir(ws)}");
                }
                return 0;
            }
            case "answer":
            {
                // exceptions-only answers to queues (one or more "mod:" blocks in one file): the items decided and a rest
                // line per mod -> decisions\settings; each mod is checked and stored on its own
                if (a.Count < 2) return Fail("usage: concord decide answer FILE [--dry-run]");
                var answers = Concord.Core.Decide.Questions.Answers(ws);
                var jobIds = Concord.Core.Map.Rules.Jobs(ws).Select(j => j.Id).ToHashSet();
                var blocks = Concord.Core.Decide.DecideQueues.Blocks(File.ReadAllText(a[1]));
                if (blocks.Count == 0) return Fail($"{a[1]}: no \"mod:\" block");
                int failed = 0, partial = 0;
                foreach (var block in blocks)
                {
                    var r = AnswerOne(block);
                    if (r == 1) failed++;
                    else if (r == 2) partial++;
                }
                if (blocks.Count > 1) Console.WriteLine($"{blocks.Count} mods: {blocks.Count - failed} {(autoDryRun ? "checked" : "stored")}, {failed} refused");
                return failed > 0 ? 1 : partial > 0 ? 2 : 0;

                int AnswerOne(string text)
                {
                    var (mod, hash, rest, lines, perr) = Concord.Core.Decide.DecideQueues.Parse(text);
                    var who = mod ?? "?";
                    foreach (var e in perr) Console.WriteLine($"ERROR   {who}: {e}");
                    if (perr.Count > 0) { Console.WriteLine($"{who}: NOT stored ({perr.Count} errors)"); return 1; }
                    var sheet = Sheet(mod!);
                    if (sheet == null) { Console.WriteLine($"ERROR   {who}: no sheet - run 'concord sheet'"); return 1; }
                    var q = Json.Read<Concord.Core.Decide.DecideQueue>(Concord.Core.Decide.DecideQueues.FileFor(ws, sheet.Mod));
                    if (q == null) { Console.WriteLine($"ERROR   {who}: no queue - run 'concord decide queue \"{sheet.Mod}\"' first"); return 1; }
                    if (!q.Hash.Equals(hash, StringComparison.OrdinalIgnoreCase))
                    { Console.WriteLine($"ERROR   {who}: the answer is for queue {hash}; the current queue is {q.Hash} - answer that one"); return 1; }
                    var existing = Decisions(sheet.Mod);
                    if (Concord.Core.Decide.DecideQueues.Hash(Concord.Core.Decide.DecideQueues.Undecided(sheet, existing, answers, jobIds)) != q.Hash)
                    { Console.WriteLine($"ERROR   {who}: its settings or decisions changed since queue {q.Hash} was built - run 'concord decide queue \"{sheet.Mod}\"' again"); return 1; }
                    var before = Concord.Core.Decide.SettingDecisions.Stored(existing);
                    var (file, fromLines, fromRest, aerr) = Concord.Core.Decide.DecideQueues.Apply(q, sheet, existing, rest, lines);
                    foreach (var e in aerr.Take(40)) Console.WriteLine($"ERROR   {who}: {e}");
                    if (aerr.Count > 0) { Console.WriteLine($"{who}: NOT stored ({aerr.Count} errors)"); return 1; }
                    var (errors, warnings, undecided) = Concord.Core.Decide.SettingDecisions.Check(sheet, file, answers, jobIds, before);
                    foreach (var e in errors.Take(40)) Console.WriteLine($"ERROR   {who}: {e}");
                    foreach (var w in warnings.Take(20)) Console.WriteLine($"warning {who}: {w}");
                    if (warnings.Count > 20) Console.WriteLine($"warning {who}: ... {warnings.Count - 20} more");
                    if (errors.Count > 0) { Console.WriteLine($"{who}: NOT stored ({errors.Count} errors)"); return 1; }
                    var left = undecided.Count;
                    if (autoDryRun)
                    {
                        Console.WriteLine($"{sheet.Mod}: OK - would store {fromLines} decisions from the item lines and {fromRest} from the rest line; {left} undecided after");
                        return 0;
                    }
                    file.DecidedAt = DateTime.Now.ToString("s");
                    Json.Write(Concord.Core.Decide.SettingDecisions.FileFor(ws, sheet.Mod), file);
                    var fin = Concord.Core.Decide.SettingDecisions.Reconcile(sheet, file);
                    Console.WriteLine($"{sheet.Mod}: stored {fromLines} decisions from the item lines and {fromRest} from the rest line - " +
                                      $"{fin.Count(x => x.Outcome is "set" or "override")} changes, {fin.Count(x => x.Flag)} flagged, {left} undecided");
                    return warnings.Count + left == 0 ? 0 : 2;
                }
            }
            case "auto":
            {
                // the decisions code can make itself (Decide\AutoDecisions): the user's own values, debug / logging off
                // (B14), technical mods kept as they are; only undecided rows; --dry-run writes nothing
                if (!Directory.Exists(sheetDir)) return Fail("no sheets - run 'concord sheet' first");
                var wanted = a.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var sheets = Directory.GetFiles(sheetDir, "*.json").Select(Concord.Core.Decide.Sheets.Stored)
                    .OfType<Concord.Core.Decide.SheetFile>().Where(s => wanted.Count == 0 || wanted.Contains(s.Mod)).ToList();
                var actx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
                var dry = autoDryRun;
                var unproven = new List<string>();
                var res = Concord.Core.Decide.AutoDecisions.Run(ws, actx, sheets, Concord.Core.Decide.Questions.Answers(ws),
                    Concord.Core.Map.Rules.Jobs(ws).Select(j => j.Id).ToHashSet(), write: !dry, notProven: unproven);
                foreach (var r in res.Where(r => r.Errors.Count > 0))
                    Console.WriteLine($"  NOT written {r.Mod}: {string.Join("; ", r.Errors.Take(3))}");
                Console.WriteLine($"{(dry ? "dry run - would decide" : "decided")} in {res.Count} mods: {res.Sum(r => r.UserKept):N0} of your own values kept, " +
                                  $"{res.Sum(r => r.LoggingOff):N0} debug / logging switches off, {res.Sum(r => r.DefaultsConfirmed):N0} settings of " +
                                  $"{res.Count(r => r.DefaultsConfirmed > 0)} technical mods kept as they are, {res.Sum(r => r.JobsOff):N0} job switches " +
                                  $"proven from the code, {res.Sum(r => r.ChatterOff):N0} chatter switches off (rule B11), {res.Sum(r => r.Inert):N0} buttons, " +
                                  $"information lines and export-file keys left as they are; {res.Sum(r => r.Left):N0} left for Claude in those mods " +
                                  "('concord decide queue MOD' shows them grouped)");
                var hud = Concord.Core.Map.HudStats.Find(actx);
                Console.WriteLine($"HUD widgets show {hud.SelectMany(h => h.Shows).Where(v => !v.StartsWith("global:")).Distinct().Count()} values " +
                                  $"({string.Join(", ", hud.Select(h => h.Mod).Distinct())}); " +
                                  "a message that reports one of them goes off (rule B11)");
                // B17: the files a menu reads back only through one of its options - mod / file / button by code
                var adapters = Concord.Core.Deliver.DeliveryPlan.StoreFromMenus(ws, actx.Catalogs, dry);
                if (adapters.Count > 0)
                    Console.WriteLine($"{(dry ? "would record" : "recorded")} {adapters.Count} menu import file(s) in decisions\\adapters.json " +
                                      $"({adapters.Count(x => x.Button != null)} with the button that reads it; {adapters.Count(x => x.Button == null)} for Claude " +
                                      "to name) - Claude adds completeness to each");
                if (unproven.Count > 0)
                {
                    Console.WriteLine($"switches the code cannot prove ({unproven.Count}: job switches and B11 chatter) - Claude decides them:");
                    foreach (var u in unproven.Take(15)) Console.WriteLine("  " + u);
                }
                foreach (var r in res.OrderByDescending(r => r.UserKept + r.LoggingOff + r.DefaultsConfirmed).Take(12))
                    Console.WriteLine($"  {r.Mod}: {r.UserKept} kept, {r.LoggingOff} logging off, {r.DefaultsConfirmed} technical keep, {r.JobsOff} job switches, {r.Left} left");
                return res.Any(r => r.Errors.Count > 0) ? 2 : 0;
            }
            case "status":
            {
                if (!Directory.Exists(sheetDir)) return Fail("no sheets - run 'concord sheet' first");
                int rows = 0, decided = 0, changes = 0, flags = 0, userWins = 0, mods = 0, done = 0, empty = 0;
                foreach (var f in Directory.GetFiles(sheetDir, "*.json").OrderBy(x => x))
                {
                    var sheet = Concord.Core.Decide.Sheets.Stored(f)!;
                    var fin = Concord.Core.Decide.SettingDecisions.Reconcile(sheet, Decisions(sheet.Mod));
                    var und = fin.Count(x => x.Outcome == "undecided");
                    rows += fin.Count; decided += fin.Count - und; mods++;
                    // a sheet with no rows has nothing to decide: counted apart, never as "fully decided"
                    if (fin.Count == 0) { empty++; mods--; continue; }
                    if (und == 0) done++;
                    changes += fin.Count(x => x.Outcome is "set" or "override");
                    flags += fin.Count(x => x.Flag);
                    userWins += fin.Count(x => x.Outcome == "user-wins");
                    if (und > 0 && und < fin.Count) Console.WriteLine($"  {sheet.Mod}: {und} of {fin.Count} undecided");
                }
                Console.WriteLine($"{mods} mods with settings, {done} of them fully decided{(empty > 0 ? $" ({empty} sheet(s) without settings left out)" : "")}; {decided:N0} of {rows:N0} settings decided; " +
                                  $"{changes:N0} changes ({flags} override the user's own value - flagged), {userWins} where the user's value wins");
                // the job decisions' switch-offs must be carried out by setting decisions (sheet texts are already
                // translated, and feature maps quote the dossier's translated texts: no translation needed here)
                var sheets = Directory.GetFiles(sheetDir, "*.json").Select(Concord.Core.Decide.Sheets.Stored).OfType<Concord.Core.Decide.SheetFile>().ToList();
                DeferredAnswers(ws);
                var switches = Concord.Core.Decide.JobSwitches.Check(ws, sheets, s => s);
                if (switches.Count > 0)
                {
                    Console.WriteLine($"job switches: {switches.Count} required by the job decisions - " +
                                      string.Join(", ", switches.GroupBy(s => s.State).Select(g => $"{g.Count()} {g.Key}")));
                    foreach (var s in switches.Where(s => s.State != "done"))
                        Console.WriteLine($"  [{s.State}] job {s.Job}: {s.Mod} / {s.Feature} ({s.Action}) via {s.Control}" + (s.Detail.Length > 0 ? $" - {s.Detail}" : ""));
                }
                return switches.Any(s => s.State is "missing" or "unresolved" or "other") ? 2 : 0;
            }
            case "check":
            case "put":
            {
                if (a.Count < 2) return Fail($"usage: concord decide {a[0]} FILE");
                var f = Json.Read<Concord.Core.Decide.SettingDecisionFile>(a[1]) ?? throw new InvalidDataException($"{a[1]}: not a decision file");
                var sheet = Sheet(f.Mod) ?? throw new InvalidOperationException($"no sheet for '{f.Mod}' - run 'concord sheet'");
                var jobIds = Concord.Core.Map.Rules.Jobs(ws).Select(j => j.Id).ToHashSet();
                var (errors, warnings, undecided) = Concord.Core.Decide.SettingDecisions.Check(sheet, f, Concord.Core.Decide.Questions.Answers(ws), jobIds, Concord.Core.Decide.SettingDecisions.Stored(Decisions(sheet.Mod)));
                foreach (var e in errors) Console.WriteLine("ERROR   " + e);
                foreach (var w in warnings) Console.WriteLine("warning " + w);
                if (undecided.Count > 0)
                    Console.WriteLine($"undecided: {undecided.Count} of {sheet.Settings.Count(r => !Concord.Core.Decide.SettingDecisions.IsTemplate(r))} " +
                                      $"(rule A2: every setting needs a value and a reason) - e.g. {string.Join(", ", undecided.Take(5).Select(r => r.Id))}");
                if (errors.Count > 0) { Console.WriteLine($"{f.Mod}: NOT stored ({errors.Count} errors)"); return 1; }
                if (a[0] == "check") { Console.WriteLine($"{f.Mod}: OK ({warnings.Count} warnings, {undecided.Count} undecided)"); return 0; }
                f.DecidedAt ??= DateTime.Now.ToString("s");
                Json.Write(Concord.Core.Decide.SettingDecisions.FileFor(ws, f.Mod), f);
                var fin = Concord.Core.Decide.SettingDecisions.Reconcile(sheet, f);
                Console.WriteLine($"{f.Mod}: stored - {fin.Count(x => x.Outcome is "set" or "override")} changes, {fin.Count(x => x.Flag)} flagged, " +
                                  $"{fin.Count(x => x.Outcome == "user-wins")} user-wins, {undecided.Count} undecided");
                return warnings.Count + undecided.Count == 0 ? 0 : 2;
            }
            case "show":
            {
                foreach (var m in a.Skip(1))
                {
                    var sheet = Sheet(m);
                    if (sheet == null) { Console.WriteLine($"{m}: no sheet"); continue; }
                    foreach (var x in Concord.Core.Decide.SettingDecisions.Reconcile(sheet, Decisions(sheet.Mod)).Where(x => x.Outcome is not ("keep" or "undecided")))
                        Console.WriteLine($"{x.Outcome,-9} {x.Row.Id}  live={Concord.Core.Settings.SettingsPage.Shown(x.Row, x.Row.Live) ?? "?"} -> {Concord.Core.Settings.SettingsPage.Shown(x.Row, x.Final)}  [{x.Source}] {Concord.Core.Extract.Secrets.Hide(x.Reason ?? "")}");
                }
                return 0;
            }
            default:
                return Fail($"unknown: concord decide {a[0]}");
        }
    }

    /// <summary>concord rules status | show [FILE] [--full] | check | off FILE ID [--why TEXT] | on FILE ID - M9, the user's rule changes.
    ///   status  every difference between the shipped rules and this workspace's (changed / added / off by the user, extra
    ///           from Claude for this modlist, errors)
    ///   show    write the effective rule set to state\rules\ and print one file (general | jobs | ranking | questions |
    ///           bridge-guards)
    ///   check   the user's changes apply cleanly, the effective files load, and every entry nobody changed is identical
    ///           to the shipped one after the merge (exit 2 on a problem)
    ///   off/on  switch one rule off (or back on) in &lt;workspace&gt;\rules\&lt;file&gt;.yaml</summary>
    private static int RunRules(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("usage: concord rules status | show [FILE] [--full] | check | off FILE ID [--why TEXT] | on FILE ID");
        var files = Concord.Core.Map.RuleOverlay.Files;
        switch (a[0])
        {
            case "status":
            {
                var changes = Concord.Core.Map.RuleOverlay.AllChanges(ws);
                Console.WriteLine($"shipped rules: {Concord.Core.Map.Rules.Dir()}; this workspace's changes: {Concord.Core.Map.RuleOverlay.UserDir(ws)}");
                if (changes.Count == 0) Console.WriteLine("no changes: the shipped rules apply as they are");
                foreach (var c in changes)
                    Console.WriteLine($"  {c.File,-14} {c.Kind,-8} {c.Id,-28}{(c.Fields.Count > 0 ? " (" + string.Join(", ", c.Fields) + ")" : "")}{(c.Why != null ? " - " + c.Why : "")}");
                return changes.Any(c => c.Kind == "error") ? 2 : 0;
            }
            case "show":
            {
                var dir = Concord.Core.Map.RuleOverlay.WriteEffective(ws);
                if (a.Count > 1)
                {
                    if (!files.Contains(a[1])) return Fail($"no rule file '{a[1]}' ({string.Join(" | ", files)})");
                    if (a[1] == "jobs" && !o.ContainsKey("full"))
                    {
                        // one line per job (~1.5k tokens instead of the whole YAML's ~5.5k): the match patterns only the scan reads
                        var jobs = Concord.Core.Map.Rules.Jobs(ws);
                        foreach (var c in Concord.Core.Map.RuleOverlay.AllChanges(ws).Where(c => c.File == "jobs"))
                            Console.WriteLine($"# {c.Kind} {c.Id}{(c.Why != null ? " - " + c.Why : "")}");
                        Console.WriteLine($"{jobs.Count} jobs - id (\"!\" = exclusive: one owner), group, name: about. Match patterns: " +
                                          $"{Path.Combine(dir, "jobs.yaml")} (or 'rules show jobs --full').");
                        Console.WriteLine(Concord.Core.Map.Rules.JobList(jobs));
                    }
                    else Console.WriteLine(File.ReadAllText(Path.Combine(dir, a[1] + (a[1] == "general" ? ".md" : ".yaml"))));
                }
                Console.WriteLine($"-> {dir} (effective rules; CHANGES.md lists what differs from the shipped ones)");
                return 0;
            }
            case "check":
            {
                var problems = Concord.Core.Map.RuleOverlay.AllChanges(ws).Where(c => c.Kind == "error").Select(c => $"{c.File} {c.Id}: {c.Why}").ToList();
                // the effective files load as the stages load them
                try { _ = Concord.Core.Map.Rules.Jobs(ws); } catch (InvalidDataException e) { problems.Add("jobs: " + e.Message); }
                try { _ = Concord.Core.Map.JobDecisions.Criteria(ws); } catch (Exception e) when (e is InvalidDataException or YamlDotNet.Core.YamlException) { problems.Add("ranking: " + e.Message); }
                try { _ = Concord.Core.Decide.Questions.All(ws); } catch (Exception e) when (e is InvalidDataException or YamlDotNet.Core.YamlException) { problems.Add("questions: " + e.Message); }
                try { _ = Concord.Core.Bridges.BridgeGuards.Load(ws); } catch (Exception e) when (e is InvalidDataException or YamlDotNet.Core.YamlException) { problems.Add("bridge-guards: " + e.Message); }
                // the merge changes nothing it was not asked to: every untouched entry equals the shipped one
                var touched = Concord.Core.Map.RuleOverlay.AllChanges(ws).Select(c => (c.File, c.Id)).ToHashSet();
                string J(object x) => System.Text.Json.JsonSerializer.Serialize(x, Json.Options);
                void Same<T>(string file, List<T> shipped, List<T> eff, Func<T, string> id)
                {
                    var byId = eff.ToDictionary(id);
                    foreach (var s in shipped.Where(s => !touched.Contains((file, id(s)))))
                        if (!byId.TryGetValue(id(s), out var e)) problems.Add($"{file} {id(s)}: missing after the merge");
                        else if (J(s!) != J(e!)) problems.Add($"{file} {id(s)}: changed by the merge although nobody changed it");
                }
                Same("jobs", Concord.Core.Map.Rules.Jobs(), Concord.Core.Map.Rules.Jobs(ws), j => j.Id);
                Same("ranking", Concord.Core.Map.JobDecisions.Criteria(), Concord.Core.Map.JobDecisions.Criteria(ws), c => c.Id);
                var shippedGuards = Concord.Core.Bridges.BridgeGuards.Load();
                var effGuards = Concord.Core.Bridges.BridgeGuards.Load(ws);
                Same("bridge-guards", shippedGuards.Guards.Select(kv => (kv.Key, J(kv.Value))).ToList(), effGuards.Guards.Select(kv => (kv.Key, J(kv.Value))).ToList(), g => g.Key);
                foreach (var p in problems) Console.WriteLine("PROBLEM  " + p);
                Console.WriteLine(problems.Count == 0 ? "rules check: OK (the user's changes apply cleanly; every untouched rule is as shipped)" : $"rules check: {problems.Count} problem(s)");
                return problems.Count == 0 ? 0 : 2;
            }
            case "off":
            case "on":
            {
                if (a.Count < 3 || !files.Contains(a[1])) return Fail($"usage: concord rules {a[0]} {string.Join("|", files)} ID [--why TEXT]");
                var msg = Concord.Core.Map.RuleEdits.SetOff(ws, a[1], a[2], a[0] == "off", o.GetValueOrDefault("why"));
                Console.WriteLine(msg);
                var errors = Concord.Core.Map.RuleOverlay.AllChanges(ws).Where(c => c.Kind == "error" && c.File == a[1]).ToList();
                foreach (var e in errors) Console.WriteLine($"PROBLEM  {e.File} {e.Id}: {e.Why}");
                return errors.Count == 0 ? 0 : 2;
            }
            default:
                return Fail($"unknown: concord rules {a[0]}");
        }
    }

    /// <summary>concord verify [--my-games DIR] - stage S11: Concord's packages vs the profile and the virtual Data folder, and
    /// what the last game session's logs say (bridge actions done / blocked, Chronicle events, Papyrus errors in Concord's
    /// scripts, SkyrimNet registering its actions and decorators, SKSE plugins that did not load) -> state\verify.md</summary>
    private static int RunVerify(Workspace ws, Dictionary<string, string> o)
    {
        var ctx = LoadWithoutRecords(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
        var snLog = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
        var r = Concord.Core.Verify.Verifier.Run(ws, ctx, snLog, o.GetValueOrDefault("my-games"));
        // known fixes first: what the last SKSE plugin check (dlls / extract) found that a fix mod is made for
        if (Json.Read<Concord.Core.Deps.SkseDllReport>(Concord.Core.Deps.SkseDlls.FileFor(ws)) is { } dllReport)
            r.Findings.InsertRange(0, DllKnownFixes(dllReport, ctx.Data).Select(f => f.Line));
        var md = Concord.Core.Verify.Verifier.Render(r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "verify.md"), md);
        Console.WriteLine($"last session {r.Logs.PapyrusOpened:yyyy-MM-dd HH:mm}-{r.Logs.PapyrusLast:HH:mm}; SKSE {r.Logs.SkseLoaded}/{r.Logs.SkseChecked} plugins loaded" +
                          $"{(r.Logs.SkseIssues.Count > 0 ? $" ({r.Logs.SkseIssues.Count} not: {string.Join(", ", r.Logs.SkseIssues.Select(i => i.Dll).Take(4))})" : "")}" +
                          $"{(r.Logs.SkseHelpers.Count > 0 ? $"; {r.Logs.SkseHelpers.Count} helper DLL(s), no plugin: {string.Join(", ", r.Logs.SkseHelpers.Take(4))}" : "")}");
        foreach (var p in r.Packages)
            Console.WriteLine(p.ModDir == null ? $"  {p.Package}: not installed" : $"  {p.Package}: {(p.Enabled ? "enabled" : "NOT enabled")}, plugin {(p.PluginActive ? "active" : "NOT active")}, {p.Losing.Count} files losing");
        Console.WriteLine($"  bridge actions seen: {r.Bridges.Count}; Chronicle lines: {r.Logs.Concord.Count(l => l.Source == "chronicle")}; Papyrus errors in Concord's scripts: {r.Logs.Errors.Count}; tests recorded: {r.Tests.Count}");
        foreach (var f in r.Findings) Console.WriteLine("  finding: " + f);
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "verify.md")}");
        return r.Findings.Count == 0 ? 0 : 2;
    }

    /// <summary>concord live status | dump [MENU...] [--no-dialogs] | apply FILE [--write [--force]] | stop | diff OLD NEW [--out FILE]
    /// [--skse-logs DIR] [--wait SECONDS]:
    /// the MCM menus of the running game through Concord Companion (companion\README.md) and MCM Bridge, or without MCM
    /// Bridge (--own, or CONCORD_LIVE_HOST=own).
    ///   status  is the companion there, and which menus MCM Bridge hosts
    ///   dump    every option of every menu (or of the named ones: mcm id, name or script) - value, range, choices
    ///   apply   the changes in FILE (the companion's change format); a dry run unless --write. --write is refused on a
    ///           companion / Concord version mismatch, an untested MCM Bridge, and per option on a label fallback, unless --force
    ///           A write leaves its way back: state\live\&lt;id&gt;.undo.json, an apply file with the old values
    ///   stop    ends the job that runs now
    ///   diff    two dumps compared (files, or ids in state\live), no game needed; writes the changes that bring NEW back to
    ///           OLD's values (state\live\&lt;new&gt;.back-to-&lt;old&gt;.json, or --out)
    ///   keys, key, page: ProgramLive.cs
    /// Each result is kept in state\live\&lt;id&gt;.json.</summary>
    private static int RunLive(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        const string usage = "usage: concord live status | dump [MENU...] [--no-dialogs] | apply FILE [--write [--force]] | stop | diff OLD NEW [--out FILE] | keys [DUMP] | key SETTING --key NAME [--write] | page [DUMP] [--out FILE]   [--own] [--skse-logs DIR] [--wait SECONDS]";
        if (a.Count == 0) return Fail(usage);
        if (a[0] == "keys") return a.Count <= 2 ? RunLiveKeys(ws, a.ElementAtOrDefault(1), o) : Fail(usage);
        if (a[0] == "key") return RunLiveKey(ws, a, o);
        if (a[0] == "page") return a.Count <= 2 ? RunLivePage(ws, a.ElementAtOrDefault(1), o.GetValueOrDefault("out")) : Fail(usage);
        if (a[0] == "diff") return a.Count == 3 ? RunLiveDiff(ws, a[1], a[2], o.GetValueOrDefault("out")) : Fail(usage);
        var inst = InstanceOrNull(ws);
        var companion = new Concord.Core.Live.Companion(o.GetValueOrDefault("skse-logs"), inst);
        var own = LiveOwn(o);
        var request = new System.Text.Json.Nodes.JsonObject();
        switch (a[0])
        {
            case "status" when a.Count == 1:
                request["action"] = "status";
                break;
            case "dump":
                request["action"] = "dump";
                if (a.Count > 1) request["mods"] = new System.Text.Json.Nodes.JsonArray(a.Skip(1).Select(m => (System.Text.Json.Nodes.JsonNode?)m).ToArray());
                request["dialogs"] = !o.ContainsKey("no-dialogs");
                break;
            case "apply" when a.Count == 2:
                var changes = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(a[1])) switch
                {
                    System.Text.Json.Nodes.JsonArray list => list,
                    System.Text.Json.Nodes.JsonObject doc when doc["changes"] is System.Text.Json.Nodes.JsonArray list => list,
                    _ => null,
                };
                if (changes == null) return Fail($"{a[1]}: expected a JSON array of changes, or an object with \"changes\"");
                if (Concord.Core.Live.Companion.Refused(changes) is { } refused) return Fail(refused);
                request["action"] = "apply";
                request["dry_run"] = !o.ContainsKey("write");
                // C19: a write never lands on an option found by label + position when its setting id / state missed
                if (o.ContainsKey("write") && !o.ContainsKey("force")) request["allow_fallback"] = false;
                request["changes"] = changes.DeepClone();
                break;
            case "stop" when a.Count == 1:
                break;
            default:
                return Fail(usage);
        }
        if (inst?.IsVr == true)
        {
            if (a[0] is not ("status" or "stop")) return Fail(Concord.Core.Live.Companion.NotForVr);
            Console.WriteLine("live: " + Concord.Core.Live.Companion.NotForVr);
            return 0;
        }
        if (!Concord.Core.Live.Companion.GameRunning())
        {
            // a status question has an answer when the game is closed: no error
            if (a[0] == "status") { Console.WriteLine("live: the game is not running - nothing to read (start it from MO2 with this profile and load a save for status / dump / apply)"); return 0; }
            if (a[0] == "stop") { Console.WriteLine("live: the game is not running - no job to stop"); return 0; }
            return Fail("the game is not running - start it from MO2 with this profile, load a save, then run this again");
        }
        if (companion.NotInThisSession(own) is { } notStarted) return Fail(notStarted);
        if (a[0] == "stop")
        {
            var (ended, say) = companion.Stop(TimeSpan.FromSeconds(30));
            Console.WriteLine(say);
            return ended ? 0 : 2;
        }
        var (st, versionNote) = LiveStatus(companion, own, Console.WriteLine);
        if (own && Concord.Core.Live.Companion.OwnRefusal(st) is { } tooOld) return Fail(tooOld);
        // C19: a write is refused on a version mismatch or an untested MCM Bridge, unless --force
        if (a[0] == "apply" && o.ContainsKey("write") &&
            Concord.Core.Live.Companion.WriteRefusal(st, versionNote, o.ContainsKey("force"), own) is { } refusal)
            return Fail(refusal);
        if (request["changes"] is System.Text.Json.Nodes.JsonArray toSend)
        {
            if (LivePlace(companion, toSend, own, Console.WriteLine) is { } notPlaced) return Fail(notPlaced);
            // without MCM Bridge a menu's list of choices cannot be read: the newest dump that has it says it
            if (own) Concord.Core.Live.McmDumps.FillChoices(toSend, Concord.Core.Live.McmDumps.Newest(ws.StateDir).Select(d => d.Dump));
        }
        var writes = a[0] == "apply" && o.ContainsKey("write");
        var (result, id, keep, none) = LiveJob(ws, companion, request, own, writes, o, Console.WriteLine);
        if (result == null) return Fail(none!);
        if (result["error"] is { } error) Console.WriteLine("error: " + error);
        if (result["stopped"] is { } stopped) Console.WriteLine(stopped.ToString());
        var (totals, problems) = a[0] switch
        {
            "dump" => Concord.Core.Live.Companion.DumpSummary(result),
            "apply" => Concord.Core.Live.Companion.ApplySummary(result),
            _ => ($"{(result["mods"] as System.Text.Json.Nodes.JsonArray)?.Count ?? 0} menus {(own ? "in the running game" : "hosted by MCM Bridge")}", new List<string>()),
        };
        Console.WriteLine(totals + (a[0] == "apply" && result["dry_run"]?.GetValue<bool>() == true ? " (dry run: nothing was set; --write sets them)" : ""));
        foreach (var p in problems.Take(40)) Console.WriteLine("  " + p);
        if (problems.Count > 40) Console.WriteLine($"  ... {problems.Count - 40} more in the result file");
        if (result["unknown_mods"] is System.Text.Json.Nodes.JsonArray unknown && unknown.Count > 0)
            Console.WriteLine((own ? "  no such menu in the game: " : "  not hosted by MCM Bridge: ") + string.Join(", ", unknown.Select(u => u?.GetValue<string>())));
        Console.WriteLine($"-> {keep}");
        if (writes) LiveUndoFile(ws, id, result, own, Console.WriteLine);
        if (result["stopped"] != null && Concord.Core.Util.Cancel.Requested) return ExitCodes.Stopped;
        return result["error"] == null && result["stopped"] == null ? 0 : 2;
    }

    /// <summary>concord live diff OLD NEW [--out FILE]: each dump by its file, or by its id in state\live.</summary>
    private static int RunLiveDiff(Workspace ws, string old, string now, string? outFile)
    {
        var dumps = new List<System.Text.Json.Nodes.JsonObject>();
        foreach (var name in new[] { old, now })
        {
            var file = File.Exists(name) ? name : Path.Combine(ws.StateDir, "live", name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? name : name + ".json");
            if (!File.Exists(file)) return Fail($"no dump '{name}': give a file, or an id in {Path.Combine(ws.StateDir, "live")}");
            if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file)) is not System.Text.Json.Nodes.JsonObject dump) return Fail($"{file}: not a dump");
            dumps.Add(Concord.Core.Live.Companion.Hidden(dump)); // one of an older Concord can hold a password
        }
        var d = Concord.Core.Live.McmDiff.Between(dumps[0], dumps[1]);
        Console.WriteLine($"{d.Compared} options compared: {d.Changed.Count} settings and {d.ChangedText.Count} text lines differ; only in OLD: {d.OnlyOld.Count}, only in NEW: {d.OnlyNew.Count}, not compared: {d.NotCompared.Count}");
        foreach (var (title, lines) in new[] { ("changed settings (OLD -> NEW)", d.Changed), ("changed text lines (status text, or a choice only a click changes: never in the file)", d.ChangedText), ("only in OLD", d.OnlyOld), ("only in NEW", d.OnlyNew), ("not compared", d.NotCompared) })
        {
            if (lines.Count == 0) continue;
            Console.WriteLine(title + ":");
            foreach (var l in lines.Take(60)) Console.WriteLine("  " + l);
            if (lines.Count > 60) Console.WriteLine($"  ... {lines.Count - 60} more");
        }
        if (d.Changed.Count == 0) return 0;
        if (d.NotApplicable.Count > 0) Console.WriteLine("no way back by file:");
        foreach (var l in d.NotApplicable.Take(60)) Console.WriteLine("  " + l);
        if (d.NotApplicable.Count > 60) Console.WriteLine($"  ... {d.NotApplicable.Count - 60} more");
        if (d.Apply.Count == 0) { Console.WriteLine("nothing to set back: no file written"); return 0; }
        outFile ??= Path.Combine(ws.StateDir, "live", $"{Path.GetFileNameWithoutExtension(now)}.back-to-{Path.GetFileNameWithoutExtension(old)}.json");
        if (NotConcords(Path.GetFullPath(outFile), ".json", IsApplyFile) is { } no) return Fail(no);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        Concord.Core.Util.AtomicFile.WriteAllText(outFile, d.Apply.ToJsonString(Json.Options));
        Console.WriteLine($"{d.Apply.Count} change(s) that set OLD's values again -> {outFile}");
        Console.WriteLine($"read it and delete what is no setting (some sliders act at once, like a rank or a cheat); then try it: concord live apply \"{outFile}\"  (a dry run; --write sets them)");
        return 0;
    }

    /// <summary>concord crashes [--since yyyy-MM-dd] [--dir DIR] - stage S11: Crash Logger's crash-*.log and Trainwreck's Crashlogs\*.log (the SKSE log folder
    /// unless --dir) grouped by signature (exception + where), each with when, how long into play, the DLLs on the probable
    /// stacks and the mods shipping them, the plugins and object types near the crash. -> state\crashes.md, crashes.json</summary>
    /// <summary>The versions copy for help names: the game and SKSE of the last DLL check, the log's crash logger, Concord. The
    /// log's own game wins over today's in the text (HelpText.ForCrash).</summary>
    private static Concord.Core.Verify.HelpText.Versions ShareVersions(Workspace ws, Concord.Core.Verify.CrashGroup? g = null)
    {
        var dlls = File.Exists(Concord.Core.Deps.SkseDlls.FileFor(ws)) ? Json.Read<Concord.Core.Deps.SkseDllReport>(Concord.Core.Deps.SkseDlls.FileFor(ws)) : null;
        return new(dlls?.Runtime is { Length: > 0 } rt ? "Skyrim " + rt : g?.Game, dlls?.Skse, g?.Logger, Concord.Core.Live.CompanionPackage.ConcordVersion());
    }

    private static int RunCrashes(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var verdictFile = Concord.Core.Verify.CrashLogs.VerdictFile(ws);
        var verdicts = Json.Read<Concord.Core.Verify.CrashVerdictFile>(verdictFile) ?? new();
        // concord crashes --share N|SIGNATURE: copy for help from the last report (0.2.1); reads no log, changes nothing
        if (o.GetValueOrDefault("share") is { } shareOf)
        {
            if (shareOf == "true") return Fail("usage: concord crashes --share N|SIGNATURE  (N: the number in state\\crashes.md)");
            var report = Json.Read<Concord.Core.Verify.CrashReport>(Path.Combine(ws.StateDir, "crashes.json")) ?? throw new InvalidOperationException("no crash report - run 'concord crashes' first");
            var sg = int.TryParse(shareOf, out var sn) ? report.Groups.FirstOrDefault(x => x.Number == sn)
                : report.Groups.FirstOrDefault(x => x.Signature.Equals(shareOf, StringComparison.OrdinalIgnoreCase));
            if (sg == null) return Fail($"no crash '{shareOf}' in the last report");
            Console.WriteLine(sg.Share ?? Concord.Core.Verify.HelpText.ForCrash(sg, ShareVersions(ws, sg)));
            return 0;
        }
        if (a.Count > 0 && a[0] == "verdict")
        {
            // concord crashes verdict N|SIGNATURE harmless|understood|fixed|open [--mod MOD] [--note TEXT]
            if (a.Count < 3 || !Concord.Core.Verify.CrashLogs.Verdicts.Contains(a[2]))
                return Fail("usage: concord crashes verdict N|SIGNATURE harmless|understood|fixed|open [--mod MOD] [--note TEXT]  (N: the number in state\\crashes.md)");
            var last = Json.Read<Concord.Core.Verify.CrashReport>(Path.Combine(ws.StateDir, "crashes.json")) ?? throw new InvalidOperationException("no crash report - run 'concord crashes' first");
            var g = int.TryParse(a[1], out var n) ? last.Groups.FirstOrDefault(x => x.Number == n)
                : last.Groups.FirstOrDefault(x => x.Signature.Equals(a[1], StringComparison.OrdinalIgnoreCase));
            if (g == null) return Fail($"no crash '{a[1]}' in the last report");
            var mod = o.GetValueOrDefault("mod");
            if (mod != null && !Directory.Exists(Path.Combine(new Instance(ws.Config.Instance).ModsDir, mod))) return Fail($"no mod folder '{mod}'");
            verdicts.Verdicts.RemoveAll(v => v.Signature.Equals(g.Signature, StringComparison.OrdinalIgnoreCase));
            verdicts.Verdicts.Add(new Concord.Core.Verify.CrashVerdict
            {
                Signature = g.Signature, AddressId = g.AddressId, Exception = g.Exception, Verdict = a[2], Mod = mod,
                Note = o.GetValueOrDefault("note") ?? "", At = DateTime.Now.ToString("s"),
            });
            Json.Write(verdictFile, verdicts);
            Console.WriteLine($"verdict stored: {g.Signature} -> {a[2]}{(mod != null ? $" ({mod})" : "")} -> {verdictFile}");
        }
        var folder = o.GetValueOrDefault("dir") ?? Path.Combine(Concord.Core.Verify.GameLogs.DefaultMyGames(InstanceOrNull(ws)), "SKSE");
        DateTime? since = null;
        if (o.TryGetValue("since", out var s))
        {
            if (!DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t))
                return Fail($"--since '{s}': use yyyy-MM-dd");
            since = t;
        }
        // log copies (0.2.1): the last game session's logs into logs\<session> first, then the kept crash logs the game's
        // folder no longer has (Crash Logger and Trainwreck prune old ones) count too: "did it come back"
        if (!o.ContainsKey("dir") && Path.GetFileName(folder.TrimEnd('\\', '/')).Equals("SKSE", StringComparison.OrdinalIgnoreCase))
            try
            {
                var (maxSessions, maxBytes) = Concord.Core.Verify.LogCopies.Caps();
                var kr = Concord.Core.Verify.LogCopies.Keep(ws.Root, Path.GetDirectoryName(folder.TrimEnd('\\', '/'))!, Concord.Core.Verify.LogCopies.GameRunning(), maxSessions, maxBytes);
                if (kr.Copied != null) Console.WriteLine("log copies: " + kr.Say);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine("log copies: not made (" + e.Message + ")"); }
        var logs = Concord.Core.Verify.CrashLogs.Read(folder, since);
        var keptSessions = Concord.Core.Verify.LogCopies.Sessions(ws.Root);
        var liveNames = logs.Select(l => Path.GetFileName(l.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var kf in Concord.Core.Verify.LogCopies.CrashFiles(ws.Root))
            if (liveNames.Add(Path.GetFileName(kf)) && (since == null || (Concord.Core.Verify.CrashLogs.NameTime(kf) ?? File.GetLastWriteTime(kf)) >= since))
            {
                var kl = Concord.Core.Verify.CrashLogs.Parse(kf);
                kl.File = Path.GetFileName(kf);
                logs.Add(kl);
            }
        logs = logs.OrderBy(l => l.Time ?? Concord.Core.Verify.CrashLogs.NameTime(l.File)).ToList();
        var crashInst = new Instance(ws.Config.Instance);
        var vdata = VirtualData.Build(ws.OpenProfile(crashInst), new RunLog { Quiet = true });
        // a log only Concord kept is not in the game's folder any more: each file name -> where it was read
        var readAt = logs.GroupBy(l => l.File, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().FullPath, StringComparer.OrdinalIgnoreCase);
        // the MO2 profile of each crash's session: a crash of another profile's load order does not count here
        var r = Concord.Core.Verify.CrashLogs.Triage(folder, logs, vdata, verdicts.Verdicts,
            l => Concord.Core.Mo2.Sessions.ProfileAt(crashInst.Path, File.GetLastWriteTimeUtc(l.FullPath)), ws.Config.Profile,
            Concord.Core.Deps.SkseDlls.Versions(crashInst).Runtime);
        Concord.Core.Verify.CrashLogs.Families(r, Concord.Core.Verify.SessionRules.Load(ws.AnswersDir).CrashFamilies);
        // known fixes first: a signature a published fix mod is made for (rules\knownfixes.json) is named before anything else,
        // from its newest log
        var known = Concord.Core.Verify.KnownFixes.Load();
        var fixLines = r.Groups.SelectMany(g => Concord.Core.Verify.KnownFixes.ForCrash(known, g.Location,
                () => g.Files.AsEnumerable().Reverse().Take(3).Select(f => readAt[f]).Where(File.Exists).Select(f => Concord.Core.Verify.HookMap.ReadShared(f)).Select(l => string.Join("\n", l)).FirstOrDefault() ?? "")
            .Select(f => (g, f))).ToList();
        // a fix already in the list (its DLL, under any mod folder name) is said as installed, with whether it crashed since
        var refs = fixLines.Select(x => (x.g, x.f, Ref: Concord.Core.Verify.KnownFixRef.Of(x.f, vdata, x.g.Last))).ToList();
        foreach (var (g, _, fr) in refs) g.KnownFixes.Add(fr);
        // an old crash (another game version) keeps its fix in its own part, not on top of the answer
        refs = refs.Where(x => x.g.OldGame == null).ToList();
        // a crash whose cause is known but that no fix mod covers: said as "check if you have both mods", from the newest log
        var causes = Concord.Core.Verify.KnownFixes.Causes();
        foreach (var g in r.Groups)
            g.KnownCauses = Concord.Core.Verify.KnownFixes.CausesOf(causes, g.Location,
                () => File.Exists(readAt[g.Files[^1]]) ? string.Join("\n", Concord.Core.Verify.HookMap.ReadShared(readAt[g.Files[^1]])) : "")
                .Select(c => Concord.Core.Verify.KnownCauseRef.Of(c, vdata)).ToList();
        (r.KeptFolder, r.KeptSessions, r.KeptBytes) = (Concord.Core.Verify.LogCopies.Dir(ws.Root), keptSessions.Count, keptSessions.Sum(k => k.Bytes));
        // how many of the kept game sessions had each crash (log copies)
        foreach (var g in r.Groups)
        {
            g.SessionsKept = keptSessions.Count;
            g.SessionsWith = keptSessions.Count(k => k.Crashes.Any(c => g.Files.Any(f => Path.GetFileName(f).Equals(c, StringComparison.OrdinalIgnoreCase))));
        }
        // copy for help: each signature's ready text, with the known fixes above (0.2.1)
        foreach (var g in r.Groups) g.Share = Concord.Core.Verify.HelpText.ForCrash(g, ShareVersions(ws, g));
        var md = Concord.Core.Verify.CrashLogs.Render(r);
        if (r.Current.Any(g => g.KnownCauses.Count > 0))
            md = "## Known causes\n\n" + string.Join("\n", r.Current.SelectMany(g => g.KnownCauses.Select(c => $"- signature {g.Number} ({g.Location}, {g.Files.Count}x): {c.Line} Source: {c.Source}"))) + "\n\n" + md;
        if (refs.Count > 0)
            md = "## Known fixes first\n\n" + string.Join("\n", refs.Select(x => $"- signature {x.g.Number} ({x.g.Location}, {x.g.Files.Count}x): {x.Ref.Say}. Source: {x.f.Source}")) + "\n\n" + md;
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "crashes.md"), md);
        Json.Write(Path.Combine(ws.StateDir, "crashes.json"), r);
        foreach (var (g, _, fr) in refs) Console.WriteLine($"{fr.Say} [signature {g.Number}: {g.Location}, {g.Files.Count}x, last {g.Last:yyyy-MM-dd}]");
        foreach (var g in r.Current)
            foreach (var c in g.KnownCauses) Console.WriteLine($"{c.Line} [signature {g.Number}: {g.Location}, {g.Files.Count}x, last {g.Last:yyyy-MM-dd}]");
        Console.WriteLine($"{r.Logs} crash logs{(since != null ? $" since {since:yyyy-MM-dd}" : "")}: {r.Groups.Count} different (by signature: error and place), {r.Unparsed.Count} unreadable");
        if (!Directory.Exists(folder)) Console.WriteLine($"  NOTE: there is no folder {folder}, so no crash log was read there");
        if (logs.Count(l => Concord.Core.Verify.Verifier.ForeignSession(l.SksePlugins, vdata) != null) is > 0 and var foreign)
            Console.WriteLine($"  NOTE: {foreign} of {logs.Count} crash logs are from another list (their SKSE plugins are mostly not in this one: " +
                              "another MO2 instance or profile) - they count against no mod here");
        // 0 is an answer only when something writes the logs
        if (r.Logs == 0 && vdata.Winner("skse/plugins/crashlogger.dll") == null && vdata.Winner("skse/plugins/trainwreck.dll") == null)
            Console.WriteLine("  NOTE: there is no crash logger in this profile that Concord reads (Crash Logger or Trainwreck), so a crash leaves no log here: 0 does not mean that the game did not crash");
        foreach (var g in r.Groups.Take(12))
        {
            if (g.OldGame != null && r.Groups.First(x => x.OldGame != null) == g) Console.WriteLine(r.OldHead);
            Console.WriteLine($"  {g.Number,2}. {g.Files.Count,3}x {g.Location} in {g.Where}, last {g.Last:yyyy-MM-dd}{(g.Family != null ? $" [family {g.Family}]" : "")}" +
                              $"{(g.Verdict != null ? $" [{g.Verdict}{(g.Reopened ? ", REOPENED" : "")}{(g.CameBackSay != null ? $", {g.CameBackSay}" : "")}]" : "")}{(g.Counts ? $" - counts against {g.Mod}" : "")}" +
                              $"{(g.Dlls.Count > 0 ? $"; DLLs: {string.Join(", ", g.Dlls.Take(2))}" : "")}" +
                              $"{(g.Near.Count > 0 ? $"; nearest object: {g.Near[0].Say}" : "")}");
        }
        // hangs and crashes the outside recorders caught (SkyrimDiag's folder, BlackBox, The Watcher, copies: --diag), Lean
        // Crash Helper NG's pages beside the logs; one row per event, a crash log of the same crash named with it
        if (DiagBlock(o, since, null, folder, myGames: MyGames(o, InstanceOrNull(ws))) is { Length: > 0 } diag)
            File.AppendAllText(Path.Combine(ws.StateDir, "crashes.md"), "\n## Hang / crash recorders (SkyrimDiag, BlackBox, The Watcher, Lean Crash Helper NG)\n\n" + diag);
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "crashes.md")}");
        return 0;
    }

    /// <summary>concord test plan [ID...] | check ID [--since "yyyy-MM-dd HH:mm"] | record ID RESULT [--note TEXT] - M8:
    ///   plan    DevBench test plans for the chosen bridges and Chronicle entries -> state\tests\&lt;id&gt;.md
    ///   check   what the Papyrus log shows for a bridge id / Chronicle type (or "chronicle") since a time, and a proposed result
    ///   record  store the result (passed | failed | blocked | partial) in decisions\tests\&lt;id&gt;.json</summary>
    private static int RunTest(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("usage: concord test plan [ID...] | export [ID...] | check ID [--since TIME] | record ID passed|failed|blocked|partial [--note TEXT]");
        switch (a[0])
        {
            case "export":
            {
                // the plans as DevBench scenarios (state\tests\<id>.scenario.json) for the DevBench Companion skills to run
                var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
                var snLog = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
                var only = a.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var dir = Path.Combine(ws.StateDir, "tests");
                var n = 0;
                void Write(string id, System.Text.Json.Nodes.JsonObject sc, string kind, string status)
                {
                    var file = Path.Combine(dir, id + ".scenario.json");
                    Concord.Core.Util.AtomicFile.WriteAllText(file, sc.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    Console.WriteLine($"{kind} {id} ({status}) -> {file}");
                    n++;
                }
                foreach (var r in Concord.Core.Bridges.BridgePackage.Check(ws, ctx, snLog, null, selectedOnly: true).Where(r => only.Count == 0 || only.Contains(r.Spec.Id)))
                    Write(r.Spec.Id, Concord.Core.Verify.TestPlans.BridgeScenario(r), "bridge", r.Status);
                foreach (var r in Concord.Core.Chronicle.ChroniclePackage.Check(ws, ctx, snLog, null, selectedOnly: true).Where(r => only.Count == 0 || only.Contains(r.Spec.Type)))
                    Write(r.Spec.Type, Concord.Core.Verify.TestPlans.ChronicleScenario(r), "chronicle", r.Status);
                if (n == 0) Console.WriteLine("nothing to export: no chosen bridge or Chronicle entry" + (only.Count > 0 ? " with that id" : ""));
                else Console.WriteLine("run with: " + Concord.Core.Verify.TestPlans.RunWith);
                return 0;
            }
            case "plan":
            {
                var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
                var snLog = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
                var only = a.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var dir = Path.Combine(ws.StateDir, "tests");
                Directory.CreateDirectory(dir);
                var n = 0;
                foreach (var r in Concord.Core.Bridges.BridgePackage.Check(ws, ctx, snLog, null, selectedOnly: true).Where(r => only.Count == 0 || only.Contains(r.Spec.Id)))
                {
                    Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, r.Spec.Id + ".md"), Concord.Core.Verify.TestPlans.Bridge(r));
                    Console.WriteLine($"bridge {r.Spec.Id} ({r.Status}) -> {Path.Combine(dir, r.Spec.Id + ".md")}");
                    n++;
                }
                foreach (var r in Concord.Core.Chronicle.ChroniclePackage.Check(ws, ctx, snLog, null, selectedOnly: true).Where(r => only.Count == 0 || only.Contains(r.Spec.Type)))
                {
                    Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, r.Spec.Type + ".md"), Concord.Core.Verify.TestPlans.Chronicle(r));
                    Console.WriteLine($"chronicle {r.Spec.Type} ({r.Status}) -> {Path.Combine(dir, r.Spec.Type + ".md")}");
                    n++;
                }
                if (n == 0) Console.WriteLine("nothing to plan: no chosen bridge or Chronicle entry" + (only.Count > 0 ? " with that id" : ""));
                return 0;
            }
            case "check":
            {
                if (a.Count < 2) return Fail("usage: concord test check ID [--since \"yyyy-MM-dd HH:mm\"]");
                DateTime? since = null;
                if (o.TryGetValue("since", out var s))
                {
                    if (!DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t))
                        return Fail($"--since '{s}': use yyyy-MM-dd HH:mm");
                    since = t;
                }
                var logs = Concord.Core.Verify.GameLogs.Read(MyGames(o, InstanceOrNull(ws)), since, InstanceOrNull(ws)?.IsVr);
                var (proposed, lines) = Concord.Core.Verify.TestPlans.Check(a[1], logs);
                Console.WriteLine($"{a[1]} since {(since?.ToString("yyyy-MM-dd HH:mm") ?? "the log's start")} (log {logs.PapyrusOpened:yyyy-MM-dd HH:mm}-{logs.PapyrusLast:HH:mm}): {proposed}");
                foreach (var l in lines.TakeLast(60)) Console.WriteLine("  " + l);
                return 0;
            }
            case "record":
            {
                if (a.Count < 3 || a[2] is not ("passed" or "failed" or "blocked" or "partial"))
                    return Fail("usage: concord test record ID passed|failed|blocked|partial [--note TEXT]");
                var kind = Concord.Core.Bridges.BridgeSpecs.All(ws).Any(x => x.Spec.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase)) ? "bridge"
                    : Concord.Core.Chronicle.ChronicleSpecs.All(ws).Any(x => x.Spec.Type.Equals(a[1], StringComparison.OrdinalIgnoreCase)) ? "chronicle" : null;
                if (kind == null) return Fail($"'{a[1]}' is no bridge id or Chronicle type");
                var logs = Concord.Core.Verify.GameLogs.Read(MyGames(o, InstanceOrNull(ws)), vr: InstanceOrNull(ws)?.IsVr);
                var rec = new Concord.Core.Verify.TestRecord
                {
                    Id = a[1], Kind = kind, Result = a[2], Date = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Note = o.GetValueOrDefault("note"),
                    Evidence = Concord.Core.Verify.TestPlans.Check(a[1], logs).Lines.TakeLast(20).ToList(),
                };
                Concord.Core.Verify.TestRecords.Save(ws, rec);
                Console.WriteLine($"recorded {a[1]}: {a[2]} ({rec.Evidence.Count} log lines kept as evidence) -> {Concord.Core.Verify.TestRecords.Dir(ws)}");
                return 0;
            }
            default:
                return Fail($"unknown: concord test {a[0]}");
        }
    }

    /// <summary>state\update-status.json (concord-update-status/1): what the last `update status` found (or `update accept` set), in one small object
    /// for Concord Desktop's "What changed" card: the baseline's time, the mods new / changed / patched by others /
    /// removed, and the hand edits' states. The full report stays runs\&lt;id&gt;\update.json + UPDATE.md.</summary>
    private static void WriteUpdateStatus(Workspace ws, string? baseline, Concord.Core.Update.UpdateReport? r, string? run,
        List<Concord.Core.Update.RedoState> redo)
    {
        List<string> Mods(string kind) => r == null ? [] : r.Mods.Where(m => m.Kind == kind).Select(m => m.Mod).ToList();
        Json.Write(Path.Combine(ws.StateDir, "update-status.json"), new
        {
            Format = "concord-update-status/1",
            Taken = DateTime.Now.ToString("s"),
            Baseline = baseline == null ? null : new { When = baseline },
            Run = run,
            Changes = new { New = Mods("new"), Changed = Mods("changed"), PatchedOnly = Mods("patched"), Removed = Mods("removed"), Version = Mods("version") },
            Work = r?.Work.Select(w => new { w.Stage, w.What, w.How }).ToList() ?? [],
            Redo = new
            {
                Applied = redo.Count(s => s.State == "applied"),
                Lost = redo.Count(Concord.Core.Update.RedoRecords.Owed),
                Items = redo.Select(s => new { s.Edit.Id, s.Edit.Mod, s.Edit.File, s.Edit.Change, s.State }).ToList(),
            },
        });
    }

    /// <summary>concord update status [--no-extract] | accept - stage S12.
    ///   status  refresh the inventory, extraction and settings sheets (unless --no-extract), then compare everything with the
    ///           baseline: mods new / changed / removed with what changed inside them (settings, configs, SkyrimNet content,
    ///           mod events, menus), stale feature maps, dependents, jobs to re-rank, decisions that broke or need making,
    ///           SkyrimNet and houseCARL updates, bridges and Chronicle entries against the new entry points; the work list
    ///           in pipeline order -> runs\&lt;time&gt;-update\UPDATE.md (+ state\update.md)
    ///   renames mod folders renamed in MO2 since the baseline (same files, new name); --apply carries their feature maps,
    ///           setting decisions, notes, rankings and hand-offs over to the new names (backup first)
    ///   accept  record the current state as the baseline (after a finished run); the previous one is kept</summary>
    private static int RunUpdate(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0 || a[0] is not ("status" or "renames" or "accept")) return Fail("usage: concord update status [--no-extract] | renames [--apply] | accept");
        if (a[0] == "renames")
        {
            var baseline = Concord.Core.Update.Baselines.Load(ws);
            if (baseline == null) return Fail("no baseline yet: renames are found against the accepted run ('concord update accept')");
            var inv = Json.Read<InventorySnapshot>(Path.Combine(ws.StateDir, "inventory.json")) ?? throw new InvalidOperationException("no inventory - run 'concord inventory' first");
            var renames = Concord.Core.Update.Renames.Detect(baseline, inv.ModsByName);
            Console.WriteLine($"{renames.Count} mod folder(s) renamed since the baseline of {baseline.Taken} (inventory of {inv.Taken}; same files, new name):");
            foreach (var x in renames) Console.WriteLine($"  {x.From} -> {x.To}{(x.HasMap ? "  (has a feature map)" : "")}{(x.SameFiles ? "" : "  (same Nexus page, files updated too)")}");
            if (!o.ContainsKey("apply"))
            {
                if (renames.Count > 0) Console.WriteLine("preview only: --apply carries maps, setting decisions, notes, rankings and hand-offs over (backup first)");
                return 0;
            }
            if (Concord.Core.Update.Renames.Stale(ws.OpenProfile(new Instance(ws.Config.Instance)), inv, renames) is { Count: > 0 } stale)
                return Fail($"nothing written: the mod list changed since the inventory of {inv.Taken}:\n" + string.Concat(stale.Select(x => $"  {x}\n")) +
                            "Run 'concord inventory' again, then this command");
            foreach (var line in Concord.Core.Update.Renames.Apply(ws, renames)) Console.WriteLine("  " + line);
            return 0;
        }
        var inst = new Instance(ws.Config.Instance);
        // the baseline holds quests and feature maps: refuse before extract and sheet run, not after
        if (Concord.Core.Map.MapContext.MissingStep(ws.StateDir) is { } step) return Fail(Concord.Core.Map.MapContext.MissingMessage(step));
        // no baseline yet: say so before a full extract, not after it (concordux #22)
        if (a[0] == "status" && Concord.Core.Update.Baselines.Load(ws) == null)
        {
            Console.WriteLine("no baseline yet: run 'concord update accept' once a run is finished (delivered and installed) - later update runs compare against it");
            // the hand edits need no baseline: an update undoes them whether a run was accepted or not
            var redo0 = RedoNow(ws, inst);
            PrintRedo(redo0);
            WriteUpdateStatus(ws, null, null, null, redo0);
            return 0;
        }
        if (a[0] == "status" && !o.ContainsKey("no-extract"))
        {
            if (RunExtract(ws, false) != 0) return Fail("extraction failed - see above");
            RunSheet(ws, [], o);
        }
        // the baseline keeps a copy of every settings sheet: sheets made now (from the current catalogs), else the next
        // status would compare fresh sheets with none and call every setting of every changed mod "new"
        if (a[0] == "accept") RunSheet(ws, [], o);
        var ctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true });
        var snLog = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
        Concord.Core.HouseCarl.HouseCarlClient? hc = null;
        try { hc = Concord.Core.HouseCarl.HouseCarlClient.Start(); }
        catch (Exception e) when (e is FileNotFoundException or InvalidOperationException or TimeoutException) { Console.WriteLine("houseCARL not reachable: its API is not compared (" + e.Message + ")"); }
        using (hc)
        {
            var now = Concord.Core.Update.Baselines.Take(ws, ctx, snLog, hc);
            if (a[0] == "accept")
            {
                Concord.Core.Update.Baselines.Save(ws, now, ctx);
                // --why: one ledger line with the reason (Concord Desktop's "Accept the list as it is"); without it nothing
                // more is written than before
                if (o.TryGetValue("why", out var why) && why != "true")
                    Concord.Core.Verify.Ledger.Append(Concord.Core.Verify.Ledger.FileFor(ws.Root), [Concord.Core.Verify.Ledger.Make("update", $"list accepted as it is (baseline {now.Taken})", DateTime.Now, [], [], why,
                        o.GetValueOrDefault("source") ?? "user", null)]);
                // Concord Desktop's "What changed" counts from this accept at once, not from the last `update status`
                WriteUpdateStatus(ws, now.Taken, null, null, RedoNow(ws, inst));
                Console.WriteLine($"baseline {now.Taken}: {now.Mods.Count} mods, {now.FeatureMaps.Count} feature maps, {now.BaseFiles.Count} SkyrimNet base files " +
                                  $"({now.BaseOverrides.Count} overridden), {now.Bridges.Count} bridges, {now.Chronicle.Count} Chronicle entries, {(now.SkyrimNetBuild == null && now.SkyrimNetBase == null ? "SkyrimNet not installed" : $"SkyrimNet {now.SkyrimNetBuild ?? "?"} / base {now.SkyrimNetBase ?? "?"}")}, " +
                                  $"{now.HouseCarlTools.Count} houseCARL tools -> {Concord.Core.Update.Baselines.Dir(ws)}");
                return 0;
            }
            var before = Concord.Core.Update.Baselines.Load(ws);
            if (before == null)
            {
                Console.WriteLine("no baseline yet: run 'concord update accept' once a run is finished (delivered and installed) - later update runs compare against it");
                return 0;
            }
            var report = Concord.Core.Update.UpdateDiff.Run(ws, before, now, ctx);
            var redo = RedoNow(ws, inst);
            if (redo.Count(Concord.Core.Update.RedoRecords.Owed) is > 0 and var owed)
                report.Work.Add(new Concord.Core.Update.WorkItem("redo", $"{owed} hand edit(s) lost, gone or changed by an update",
                    "concord redo check; concord redo apply (a preview, then --yes) writes the KEY = VALUE ones again and updates their sha256; " +
                    "redo the rest as each record says, then 'concord redo drop ID' + 'redo add' with the new sha256"));
            var run = ws.NewRunDir("update");
            var md = Concord.Core.Update.UpdateDiff.Render(report) + (redo.Count > 0 ? "\n" + Concord.Core.Update.RedoRecords.Render(redo, Concord.Core.Update.RedoRecords.FileFor(ws.DecisionsDir), 2) : "");
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(run, "UPDATE.md"), md);
            Json.Write(Path.Combine(run, "update.json"), report);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "update.md"), md);
            WriteUpdateStatus(ws, before.Taken, report, Path.GetFileName(run), redo);
            Console.WriteLine($"since the baseline of {report.Since}: {report.Mods.Count(m => m.Kind == "new")} new, {report.Mods.Count(m => m.Kind == "changed")} changed, " +
                              $"{report.Mods.Count(m => m.Kind == "patched")} patched by others, {report.Mods.Count(m => m.Kind == "removed")} removed, " +
                              $"{report.Mods.Count(m => m.Kind == "version")} version-only mods; " +
                              $"{report.Decisions.Count} decision issues; {report.SkyrimNet.Count} SkyrimNet, {report.HouseCarl.Count} houseCARL, " +
                              $"{report.Bridges.Count} bridge, {report.Chronicle.Count} Chronicle findings");
            foreach (var w in report.Work) Console.WriteLine($"  {w.Stage,-6} {w.What}  ->  {w.How}");
            PrintRedo(redo);
            Console.WriteLine($"-> {Path.Combine(run, "UPDATE.md")}");
            return 0;
        }
    }

    /// <summary>concord chronicle status | check [TYPE...] | use TYPE... | drop TYPE... | draft MOD | build | install-test |
    /// install - stage S10.
    ///   status   every catalogue entry (library chronicle\ + decisions\chronicle), whether its mod is here, chosen, its state
    ///   check    the full check, houseCARL included (alias names, forms)
    ///   use/drop choose library entries (decisions\chronicle\library.txt)
    ///   draft    a catalogue skeleton for one mod from its quests, stage fragments and stage-setting dialogue -> state\chronicle\drafts
    ///   build    check, generate the catalogue + SkyrimNet layer, compile the runtime: staging\chronicle (+ CHRONICLE.md)
    ///   install-test / install   as for bridges (MO2 and the game closed; backups first)</summary>
    private static int RunChronicle(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("usage: concord chronicle status | check [TYPE...] | use TYPE... | drop TYPE... | draft MOD | build | install-test | install");
        var log = new RunLog();
        var inst = new Instance(ws.Config.Instance);
        switch (a[0])
        {
            case "use":
            case "drop":
            {
                if (a.Count < 2) return Fail($"usage: concord chronicle {a[0]} TYPE...");
                var library = Concord.Core.Chronicle.ChronicleSpecs.All(ws).Where(x => x.Source == "library").Select(x => x.Spec.Type)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var chosen = Concord.Core.Chronicle.ChronicleSpecs.Chosen(ws);
                foreach (var id in a.Skip(1))
                {
                    if (a[0] == "use" && !library.Contains(id)) return Fail($"no library entry '{id}' ('concord chronicle status' lists them)");
                    if (a[0] == "use") chosen.Add(id); else chosen.Remove(id);
                }
                Concord.Core.Chronicle.ChronicleSpecs.SetChosen(ws, chosen);
                Console.WriteLine($"library entries chosen: {(chosen.Count > 0 ? string.Join(", ", chosen.OrderBy(x => x)) : "none")}");
                return 0;
            }
            case "draft":
            {
                if (a.Count < 2) return Fail("usage: concord chronicle draft MOD");
                var ctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true });
                var text = Concord.Core.Chronicle.ChronicleDraft.Draft(a[1], ctx, ws);
                var dir = Path.Combine(ws.StateDir, "chronicle", "drafts");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, string.Concat(a[1].Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".yaml");
                Concord.Core.Util.AtomicFile.WriteAllText(file, text);
                Console.WriteLine($"{text.Split('\n').Count(l => l.StartsWith("type: "))} draft entries -> {file}");
                return 0;
            }
            case "status":
            case "check":
            {
                var chosen = Concord.Core.Chronicle.ChronicleSpecs.Chosen(ws);
                var only = a.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
                List<Concord.Core.Chronicle.ChronicleResult> results;
                // R2: when every entry is unreadable or its plugin is not loaded, status needs only the active plugins
                // (state\plugins.json), not the map context (~17 s on a big list); a "broken" one still gets the world check
                var specs = Concord.Core.Chronicle.ChronicleSpecs.All(ws);
                var pre = a[0] == "status" && specs.Count > 0 && ActivePluginNames(ws) is { } active
                    ? specs.Select(s => Concord.Core.Chronicle.ChronicleCheck.Precheck(s.Spec, s.File, s.Source, active)).ToList() : null;
                if (pre != null && pre.All(p => p.Done && p.Result.Status is "unreadable" or "not applicable"))
                    results = pre.Select(p => p.Result).ToList();
                else
                {
                    var ctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true });
                    var snLog = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
                    using var hc = a[0] == "check" ? Concord.Core.HouseCarl.HouseCarlClient.Start() : null;
                    results = Concord.Core.Chronicle.ChroniclePackage.Check(ws, ctx, snLog, hc, selectedOnly: false);
                }
                if (only.Count > 0) results = results.Where(r => only.Contains(r.Spec.Type)).ToList();
                foreach (var r in results)
                {
                    var used = r.Source == "workspace" ? (r.Spec.Enabled ? "workspace" : "workspace, disabled")
                        : chosen.Contains(r.Spec.Type) ? "library, chosen" : "library";
                    Console.WriteLine($"{r.Status.ToUpperInvariant(),-15} {r.Spec.Type,-32} {r.Spec.Plugin,-34} [{used}] {r.Spec.Title}");
                    foreach (var e in r.Errors) Console.WriteLine($"    error: {e}");
                    foreach (var w in r.Warnings) Console.WriteLine($"    warning: {w}");
                    if (a[0] == "check") foreach (var n in r.Notes) Console.WriteLine($"    note: {n}");
                }
                if (results.Count == 0) Console.WriteLine("no catalogue entries (library: chronicle\\ next to concord.exe; workspace: decisions\\chronicle\\*.yaml)");
                return results.Any(r => r.Status is "broken" or "unreadable" && (r.Source == "workspace" || chosen.Contains(r.Spec.Type))) ? 2 : 0;
            }
            case "build":
            {
                var ctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true });
                var snLog = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
                using var hc = Concord.Core.HouseCarl.HouseCarlClient.Start();
                var b = Concord.Core.Chronicle.ChroniclePackage.Build(ws, ctx, inst, snLog, hc, log);
                foreach (var p in b.Problems) Console.WriteLine("PROBLEM  " + p);
                foreach (var (s, e) in b.Compiled) Console.WriteLine($"{s,-24} {(e.Count == 0 ? "compiled + verified" : "FAILED: " + string.Join("; ", e))}");
                foreach (var r in b.Results) Console.WriteLine($"{r.Status,-15} {r.Spec.Type,-32} {string.Join("; ", r.Errors.Take(3))}");
                Console.WriteLine($"-> {b.Dir}; report {Path.Combine(ws.StagingDir, "CHRONICLE.md")}");
                if (b.Ok) Console.WriteLine("next: 'concord chronicle install' with MO2 and the game closed (it backs up modlist.txt, plugins.txt and loadorder.txt first)");
                return b.Ok ? 0 : 1;
            }
            case "install-test":
            {
                var problems = Concord.Core.Chronicle.ChroniclePackage.SelfTest(ws, new RunLog { Quiet = true });
                foreach (var p in problems) Console.WriteLine("FAILED  " + p);
                Console.WriteLine(problems.Count == 0 ? "chronicle install self-test: OK (sandbox instance; houseCARL stood in for)" : $"chronicle install self-test: {problems.Count} failure(s)");
                return problems.Count == 0 ? 0 : 1;
            }
            case "install":
            {
                var lines = Concord.Core.Chronicle.ChroniclePackage.Install(ws, InstallTarget(ws, inst, o), log);
                Console.WriteLine($"installed ({lines.Count} steps). Next: 'concord skyrimnet audit', then start the game: the Papyrus log shows '[Concord Chronicle] ready'.");
                return 0;
            }
            case "compact":
                return RunChronicleCompact(ws, inst, a.Skip(1).ToList(), o);
            default:
                return Fail($"unknown: concord chronicle {a[0]}");
        }
    }

    /// <summary>concord chronicle compact plan [SAVE] [--keep N] [--min-run N] | check FILE | put FILE [--to P] - the manual
    /// compaction tool (S10). plan: from the newest mirror (or SAVE's), the runs of older entries the same people know ->
    /// state\chronicle\compact\&lt;save&gt;.json, whose "body" fields Claude fills; check: every fact kept verbatim; put: the
    /// plan archived, the import file written into the installed Chronicle mod (applied at the save's next load).</summary>
    private static int RunChronicleCompact(Workspace ws, Instance inst, List<string> a, Dictionary<string, string> o)
    {
        const string usage = "usage: concord chronicle compact plan [SAVE] [--keep N] [--min-run N] | check FILE | put FILE [--to PROFILE]";
        if (a.Count == 0) return Fail(usage);
        var dir = Path.Combine(ws.StateDir, "chronicle", "compact");
        switch (a[0])
        {
            case "plan":
            {
                var mirrors = Concord.Core.Chronicle.ChronicleCompact.Mirrors(inst);
                var mirror = a.Count > 1 ? mirrors.FirstOrDefault(m => Path.GetFileNameWithoutExtension(m).Equals(a[1], StringComparison.OrdinalIgnoreCase)) : mirrors.FirstOrDefault();
                if (mirror == null)
                    return Fail(a.Count > 1 ? $"no Chronicle mirror for save '{a[1]}' ({mirrors.Count} found)"
                        : "no Chronicle mirror (SKSE\\Plugins\\Concord\\Chronicle\\<save>.json in overwrite or the Chronicle mod) - play with the Chronicle installed first");
                var keep = int.TryParse(o.GetValueOrDefault("keep"), out var k) && k >= 0 ? k : 8;
                var minRun = int.TryParse(o.GetValueOrDefault("min-run"), out var r) && r >= 2 ? r : 3;
                var plan = Concord.Core.Chronicle.ChronicleCompact.Plan(mirror, keep, minRun);
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, plan.Save + ".json");
                Json.Write(file, plan);
                Console.WriteLine($"save {plan.Save}: {plan.Compactions.Count} compaction(s) of {plan.Compactions.Sum(c => c.Original.Count)} entries " +
                                  $"(the newest {keep} entries of each chronicle stay; runs of {minRun}+ entries the same people know)");
                foreach (var c in plan.Compactions.Take(12)) Console.WriteLine($"  {c.Key}: {c.Original.Count} entries, {c.Facts.Count} facts to keep");
                if (plan.Compactions.Count > 0) Console.WriteLine($"next: write each \"body\" (keep every fact verbatim), then 'concord chronicle compact check {file}'");
                Console.WriteLine($"-> {file}");
                return 0;
            }
            case "check":
            case "put":
            {
                if (a.Count < 2) return Fail(usage);
                var plan = Json.Read<Concord.Core.Chronicle.CompactionPlan>(a[1]) ?? throw new InvalidDataException($"{a[1]} is no compaction plan");
                var problems = Concord.Core.Chronicle.ChronicleCompact.Check(plan);
                foreach (var p in problems) Console.WriteLine("  PROBLEM " + p);
                if (problems.Count > 0) return Fail($"{problems.Count} problem(s) - nothing written");
                if (a[0] == "check")
                {
                    Console.WriteLine($"OK: {plan.Compactions.Count} compaction(s) keep every fact; next: 'concord chronicle compact put {a[1]}'");
                    return 0;
                }
                // the same refusal as every install: the game reads the import file at load, MO2 may rewrite the mod (C8)
                if (InstallBlockers() is { Count: > 0 } running)
                    return Fail($"close {string.Join(", ", running)} first (MO2 and the game must be closed) - nothing written");
                var target = InstallTarget(ws, inst, o, checkSync: false);
                if (Concord.Core.Deliver.ModPackageInstaller.EnabledFolder(target, Concord.Core.Chronicle.ChroniclePackage.Package) is not { } mod)
                    return Fail($"the Chronicle is not installed and enabled in the profile '{target.Name}' ('concord chronicle install --to {target.Name}')");
                var written = Concord.Core.Chronicle.ChronicleCompact.Put(plan, mod, ws.BackupsDir);
                Console.WriteLine($"{plan.Compactions.Count} compaction(s) -> {written}; the plan and the originals archived in {ws.BackupsDir}. " +
                                  $"Load the save {plan.Save}: the Papyrus log shows '[Concord Chronicle] compacted ...' per compaction (or why not).");
                return 0;
            }
            default:
                return Fail(usage);
        }
    }

    /// <summary>concord bridge status | check [ID...] | use ID... | drop ID... | migrate [use|drop KEY...] | build |
    /// install-test | install - stage S9.
    ///   status   every bridge spec (shipped library + decisions\bridges), whether its mod is here, chosen, and its state
    ///            (load-order checks only, no houseCARL)
    ///   check    the full check, houseCARL included (forms, alias names); state\bridges.json
    ///   use/drop choose library bridges for this workspace (decisions\bridges\library.txt)
    ///   migrate  pre-Beta 25 SkyrimNet files no longer read ("Mod|file"); use / drop chooses which Concord's layer carries
    ///            (decisions\skyrimnet\migrate.txt)
    ///   build    check, generate, compile and stage the chosen bridges and migrated files: staging\bridges (+
    ///            staging\BRIDGES.md); nothing outside the workspace is touched
    ///   install-test  the installer in a sandbox instance (houseCARL stood in for)
    ///   install  houseCARL creates / extends Concord Bridges.esp, the build is copied in, the mod enabled and the plugin
    ///            activated (MO2 and the game closed; backups first)</summary>
    private static int RunBridge(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("usage: concord bridge status | check [ID...] | use ID... | drop ID... | draft [MOD...] | migrate [use|drop KEY...] | build | install-test | install");
        var log = new RunLog();
        var inst = new Instance(ws.Config.Instance);
        switch (a[0])
        {
            case "draft":
            {
                // a spec skeleton per feature a job decision leaves behind (its random roll off), facts only (Bridges\BridgeDraft)
                var dctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true });
                var only = a.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var needs = Concord.Core.Bridges.BridgeDrafts.Needs(ws, dctx).Where(n => only.Count == 0 || only.Contains(n.Mod)).ToList();
                var existing = Concord.Core.Bridges.BridgeSpecs.All(ws).Select(x => x.Spec.Feature + "|" + x.Spec.Plugin).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (needs.Count == 0) { Console.WriteLine("no feature left behind: no stored job decision switches off a feature with a random trigger" + (only.Count > 0 ? " in these mods" : "")); return 0; }
                var dir = Path.Combine(ws.StagingDir, "bridges", "drafts");
                Directory.CreateDirectory(dir);
                var links = new Lazy<Concord.Core.Map.McmLinks>(() => new Concord.Core.Map.McmLinks(dctx));
                var ingame = new Lazy<List<Concord.Core.Map.InGameMenu>>(() => Concord.Core.Map.InGameMenus.Find(dctx));
                foreach (var n in needs)
                {
                    var plugin = Concord.Core.Bridges.BridgeDrafts.PluginOf(dctx, n.Mod) ?? "";
                    if (existing.Contains(n.Feature + "|" + plugin)) { Console.WriteLine($"  {n.Mod} / {n.Feature}: a bridge spec exists already"); continue; }
                    var (id, yaml) = Concord.Core.Bridges.BridgeDrafts.Draft(dctx, n, links, ingame);
                    var file = Path.Combine(dir, id + ".yaml");
                    Concord.Core.Util.AtomicFile.WriteAllText(file, yaml);
                    Console.WriteLine($"  {n.Mod} / {n.Feature} ({n.Job}, {n.Action}) -> {file}");
                }
                Console.WriteLine("next: write each TODO, save as decisions\\bridges\\<id>.yaml, then 'concord bridge check'");
                return 0;
            }
            case "use":
            case "drop":
            {
                var library = Concord.Core.Bridges.BridgeSpecs.All(ws).Where(x => x.Source == "library").Select(x => x.Spec.Id)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var chosen = Concord.Core.Bridges.BridgeSpecs.Chosen(ws);
                if (a.Count < 2) return Fail($"usage: concord bridge {a[0]} ID...");
                foreach (var id in a.Skip(1))
                {
                    if (a[0] == "use" && !library.Contains(id)) return Fail($"no library bridge '{id}' ('concord bridge status' lists them)");
                    if (a[0] == "use") chosen.Add(id); else chosen.Remove(id);
                }
                Concord.Core.Bridges.BridgeSpecs.SetChosen(ws, chosen);
                Console.WriteLine($"library bridges chosen: {(chosen.Count > 0 ? string.Join(", ", chosen.OrderBy(x => x)) : "none")}");
                return 0;
            }
            case "migrate":
            {
                // pre-Beta 25 files SkyrimNet no longer reads, which Concord can carry into its own layer
                var ctx = LoadWithoutRecords(ws, inst, new RunLog { Quiet = true });
                var st = Concord.Core.SkyrimNet.SnContent.Resolve(ctx.Data);
                var chosen = Concord.Core.Bridges.BridgeMigrate.Chosen(ws);
                var keys = st.NotLoaded.Select(Concord.Core.Bridges.BridgeMigrate.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (a.Count > 1 && a[1] is "use" or "drop")
                {
                    if (a.Count < 3) return Fail($"usage: concord bridge migrate {a[1]} \"Mod|file\"...");
                    foreach (var k in a.Skip(2))
                    {
                        if (a[1] == "use" && !keys.Contains(k)) return Fail($"'{k}' is not a NOT LOADED file ('concord bridge migrate' lists them as Mod|file)");
                        if (a[1] == "use") chosen.Add(k); else chosen.Remove(k);
                    }
                    Concord.Core.Bridges.BridgeMigrate.SetChosen(ws, chosen);
                }
                else if (a.Count > 1) return Fail("usage: concord bridge migrate [use|drop \"Mod|file\"...]");
                foreach (var l in st.NotLoaded)
                    Console.WriteLine($"{(chosen.Contains(Concord.Core.Bridges.BridgeMigrate.Key(l)) ? "[x]" : "[ ]")} {Concord.Core.Bridges.BridgeMigrate.Key(l)}  ->  {Concord.Core.Bridges.BridgeMigrate.Target(l, ctx)}");
                foreach (var k in chosen.Where(k => !keys.Contains(k))) Console.WriteLine($"[x] {k}  (no longer NOT LOADED - drop it)");
                if (st.NotLoaded.Count == 0) Console.WriteLine("no NOT LOADED files: every mod ships its SkyrimNet content where Beta 25 reads it");
                return 0;
            }
            case "status":
            case "check":
            {
                var chosen = Concord.Core.Bridges.BridgeSpecs.Chosen(ws);
                var only = a.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
                List<Concord.Core.Bridges.BridgeResult> results;
                // R2: when every spec is unreadable or targets a plugin this profile does not load, status needs only the
                // active plugins (state\plugins.json), not the map context (~28 s on a big list)
                var specs = Concord.Core.Bridges.BridgeSpecs.All(ws);
                var pre = a[0] == "status" && specs.Count > 0 && ActivePluginNames(ws) is { } active
                    ? specs.Select(s => Concord.Core.Bridges.BridgeCheck.Precheck(s.Spec, s.File, s.Source, active)).ToList() : null;
                var sharedAction = specs.SelectMany(s => s.Spec.Actions.Select(x => x.Name)).GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1);
                if (pre != null && pre.All(p => p.Done) && !sharedAction)
                    results = pre.Select(p => p.Result).ToList();
                else
                {
                    var ctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true });
                    var snLog = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
                    using var hc = a[0] == "check" ? Concord.Core.HouseCarl.HouseCarlClient.Start() : null;
                    results = Concord.Core.Bridges.BridgePackage.Check(ws, ctx, snLog, hc, selectedOnly: false);
                    if (snLog == null) Console.WriteLine("no SkyrimNet.log: eligibility decorators not verified (start the game once)");
                }
                if (only.Count > 0) results = results.Where(r => only.Contains(r.Spec.Id)).ToList();
                foreach (var r in results)
                {
                    var used = r.Source == "workspace" ? (r.Spec.Enabled ? "workspace" : "workspace, disabled")
                        : chosen.Contains(r.Spec.Id) ? "library, chosen" : "library";
                    Console.WriteLine($"{r.Status.ToUpperInvariant(),-15} {r.Spec.Id,-32} {r.Spec.Plugin,-34} [{used}] {r.Spec.Title}");
                    foreach (var e in r.Errors) Console.WriteLine($"    error: {e}");
                    foreach (var w in r.Warnings) Console.WriteLine($"    warning: {w}");
                    if (a[0] == "check") foreach (var n in r.Notes) Console.WriteLine($"    note: {n}");
                }
                if (results.Count == 0) Console.WriteLine("no bridge specs (library: bridges\\ next to concord.exe; workspace: decisions\\bridges\\*.yaml)");
                if (a[0] == "check")
                {
                    Json.Write(Path.Combine(ws.StateDir, "bridges.json"), results.Select(r => new
                    {
                        r.Spec.Id, r.Source, r.File, r.Status, r.Mod, r.Script, r.Errors, r.Warnings, r.Notes, r.Quests, r.Forms,
                        Targets = r.Targets.Values.Select(t => new { t.Script, t.Owner, Function = t.Function.Name, t.On, t.QuestEditorId, t.QuestForm, t.Alias }),
                    }).ToList());
                    Console.WriteLine($"-> {Path.Combine(ws.StateDir, "bridges.json")}");
                }
                // exit 2 when a bridge this workspace uses is broken
                return results.Any(r => r.Status is "broken" or "unreadable" && (r.Source == "workspace" || chosen.Contains(r.Spec.Id))) ? 2 : 0;
            }
            case "build":
            {
                var ctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true });
                var snLog = Concord.Core.SkyrimNet.SnLog.Read(o.GetValueOrDefault("skse-logs") ?? Concord.Core.SkyrimNet.SnLog.DefaultFolder(InstanceOrNull(ws)));
                using var hc = Concord.Core.HouseCarl.HouseCarlClient.Start();
                var b = Concord.Core.Bridges.BridgePackage.Build(ws, ctx, inst, snLog, hc, log);
                foreach (var p in b.Problems) Console.WriteLine("PROBLEM  " + p);
                foreach (var r in b.Results)
                {
                    var state = b.Compiled.TryGetValue(r.Script, out var e)
                        ? (e.Count == 0 ? "compiled + verified" : "COMPILE FAILED: " + string.Join("; ", e))
                        : string.Join("; ", r.Errors.Take(3));
                    Console.WriteLine($"{r.Status,-15} {r.Spec.Id,-32} {state}");
                }
                Console.WriteLine($"-> {b.Dir}; report {Path.Combine(ws.StagingDir, "BRIDGES.md")}");
                if (b.Ok) Console.WriteLine("next: 'concord bridge install' with MO2 and the game closed (it backs up modlist.txt, plugins.txt and loadorder.txt first)");
                return b.Ok ? 0 : 1;
            }
            case "install-test":
            {
                var problems = Concord.Core.Bridges.BridgePackage.SelfTest(ws, new RunLog { Quiet = true });
                foreach (var p in problems) Console.WriteLine("FAILED  " + p);
                Console.WriteLine(problems.Count == 0 ? "bridge install self-test: OK (sandbox instance in staging\\bridge-install-test; houseCARL stood in for)"
                                                      : $"bridge install self-test: {problems.Count} failure(s)");
                return problems.Count == 0 ? 0 : 1;
            }
            case "install":
            {
                var lines = Concord.Core.Bridges.BridgePackage.Install(ws, InstallTarget(ws, inst, o), log);
                Console.WriteLine($"installed ({lines.Count} steps). Next: 'concord skyrimnet actions' to check the actions as SkyrimNet will see them, then test once in game.");
                return 0;
            }
            default:
                return Fail($"unknown: concord bridge {a[0]}");
        }
    }

    /// <summary>concord deliver build | install | verify - stage S7.
    ///   build    plan every decided change by route and build it into staging\delivery\&lt;config mod&gt; + MANUAL.md, FLAGS.md,
    ///            REPORT.md (nothing outside the workspace is touched)
    ///   install  put the built config mod into MO2 at top priority (MO2 and the game closed; backups first)
    ///   verify   rebuild the virtual Data folder and check that every delivered file wins</summary>
    private static int RunDeliver(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("usage: concord deliver build | install-test | install --to \"NEW PROFILE\" | verify [--to PROFILE]");
        var log = new RunLog();
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var answers = Concord.Core.Decide.Questions.Answers(ws);
        var mode = answers.GetValueOrDefault("setup.delivery")?.Value ?? "";
        var opt = new Concord.Core.Deliver.DeliveryOptions
        {
            ConfigModName = $"Concord - {ws.Config.Profile}", ProfileName = $"Concord {ws.Config.Profile}", RecordingName = $"Concord {ws.Config.Profile}",
            UseMcmMemory = mode.Length == 0 || mode.StartsWith("MCM Memory") || mode == "both",
            UseRecorder = mode.StartsWith("MCM Recorder") || mode == "both",
        };
        var stagingRoot = Path.Combine(ws.StagingDir, "delivery");
        var outRoot = Path.Combine(stagingRoot, opt.ConfigModName);
        var iniRoot = Path.Combine(stagingRoot, "profile-ini");
        var builtFrom = Path.Combine(stagingRoot, "built-from.json");
        switch (a[0])
        {
            case "build":
            {
                var sheetDir = Path.Combine(ws.StateDir, "sheets");
                if (!Directory.Exists(sheetDir)) return Fail("no sheets - run 'concord sheet' first");
                // what this is built from, looked at before it is read: 'install' looks again and stops when something changed
                var look = new FreshLook();
                look.Files("your setting decisions", Path.Combine(ws.DecisionsDir, "settings"), "*.json");
                look.File("your answers", Concord.Core.Decide.Questions.AnswersFile(ws));
                look.Sheets("the setting sheets", sheetDir);
                var v = VirtualData.Build(profile, new RunLog { Quiet = true });
                var tr = Concord.Core.Extract.ExtractContext.LoadTranslations(v);
                string Tr(string s) => Concord.Core.Extract.ExtractContext.Translate(tr, s);
                var finals = new List<Concord.Core.Decide.FinalSetting>();
                var undecided = new Dictionary<string, int>();
                foreach (var f in Directory.GetFiles(sheetDir, "*.json"))
                {
                    var sheet = Concord.Core.Decide.Sheets.Stored(f)!;
                    var dec = Json.Read<Concord.Core.Decide.SettingDecisionFile>(Concord.Core.Decide.SettingDecisions.FileFor(ws, sheet.Mod));
                    var fin = Concord.Core.Decide.SettingDecisions.Reconcile(sheet, dec);
                    finals.AddRange(fin);
                    undecided[sheet.Mod] = fin.Count(x => x.Outcome == "undecided");
                }
                var items = Concord.Core.Deliver.DeliveryPlan.Build(finals, opt);
                if (Directory.Exists(stagingRoot)) Directory.Delete(stagingRoot, true);
                Directory.CreateDirectory(outRoot);
                var results = new List<Concord.Core.Deliver.BuildResult>();
                // SkyrimNet settings the installed build no longer reads (G6): the delivery takes them out of its config files
                var dead = Concord.Core.SkyrimNet.SnSettings.DeadKeys(v, Concord.Core.SkyrimNet.SnContent.Resolve(v));
                // the game INIs from where the game reads them now: the profile's own, or Documents\My Games
                var profileSettings = Path.Combine(profile.Path, "settings.ini");
                if (items.Any(i => i.Route == "game-ini")) look.File("the profile's settings.ini (it says which game INIs are used)", profileSettings);
                var localInis = File.Exists(profileSettings) && IniFile.Load(profileSettings).Get("General", "LocalSettings") is "true";
                var iniSource = localInis ? profile.Path : Concord.Core.Util.UserFolders.MyGames(inst);
                var mem = Concord.Core.Decide.McmMemoryState.Load(v);
                Concord.Core.Deliver.Builders.LookAt(look, v, mem, items, opt, dead.Keys, iniSource);
                if (opt.UseMcmMemory) results.Add(Concord.Core.Deliver.Builders.McmMemory(mem, items, outRoot, opt, Tr));
                if (opt.UseRecorder) results.Add(Concord.Core.Deliver.Builders.McmRecorder(items, outRoot, opt));
                results.Add(Concord.Core.Deliver.Builders.Configs(v, items, outRoot, opt, dead));
                results.Add(Concord.Core.Deliver.Builders.GameInis(items, iniSource, iniRoot));
                // the companion's half: what would be set by hand, as changes 'concord live apply' can send in game
                var live = Concord.Core.Deliver.Builders.LivePlan(items, Path.Combine(stagingRoot, "live-apply.json"));
                results.Add(live);
                var jobs = Directory.Exists(Path.Combine(ws.DecisionsDir, "jobs"))
                    ? Directory.GetFiles(Path.Combine(ws.DecisionsDir, "jobs"), "*.json").Select(Json.Read<Concord.Core.Map.JobDecision>).OfType<Concord.Core.Map.JobDecision>().ToList()
                    : [];
                var scan = Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [];
                var jobRules = Concord.Core.Map.Rules.Jobs(ws);
                var open = Concord.Core.Decide.Questions.All(ws)
                    .Where(q => !answers.ContainsKey(q.Id) && Concord.Core.Decide.Questions.Applies(q, scan, jobRules, profile.EnabledModsLowToHigh(), answers));
                var memBuilt = results.Any(r => r.Files.Any(f => f.Contains("MCMMemory/Profiles")));
                var recBuilt = results.Any(r => r.Files.Any(f => f.StartsWith("McmRecorder/")));
                var liveFile = Path.Combine(stagingRoot, "live-apply.json");
                var liveCount = File.Exists(liveFile) ? (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(liveFile))?["changes"] as System.Text.Json.Nodes.JsonArray)?.Count ?? 0 : 0;
                Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(stagingRoot, "MANUAL.md"), Concord.Core.Deliver.Reports.Manual(opt, items, results, Concord.Core.Deliver.DeliveryPlan.Adapters(ws), memBuilt, recBuilt, liveCount));
                var sheetFiles = Directory.GetFiles(sheetDir, "*.json").Select(Concord.Core.Decide.Sheets.Stored).OfType<Concord.Core.Decide.SheetFile>().ToList();
                var switches = Concord.Core.Decide.JobSwitches.Check(ws, sheetFiles, s => s);
                Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(stagingRoot, "FLAGS.md"), Concord.Core.Deliver.Reports.Flags(finals, jobs, open, undecided, switches));
                var notDone = switches.Count(s => s.State is "missing" or "unresolved" or "other");
                if (notDone > 0) log.Warn($"{notDone} job switch(es) not carried out by setting decisions - see FLAGS.md");
                Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(stagingRoot, "REPORT.md"), Concord.Core.Deliver.Reports.Report(opt, items, results, finals.Count, finals.Count(f => f.Outcome != "undecided")));
                look.Save(builtFrom);
                foreach (var n in results.SelectMany(r => r.Notes)) log.Info(n);
                log.Info($"delivery built in {stagingRoot}: {items.Count} changes routed ({string.Join(", ", items.GroupBy(i => i.Route).Select(g => $"{g.Count()} {g.Key}"))}); " +
                         $"{results.SelectMany(r => r.Failed).Count()} could not be built (manual list)");
                return results.Any(r => r.Notes.Any(n => n.StartsWith("VERIFY FAILED"))) ? 1 : 0;
            }
            case "install-test":
            {
                if (!Directory.Exists(outRoot)) return Fail("build a delivery first ('concord deliver build')");
                var problems = Concord.Core.Deliver.Installer.SelfTest(ws.StagingDir, outRoot, iniRoot, new RunLog { Quiet = true });
                foreach (var p in problems) Console.WriteLine("FAILED  " + p);
                Console.WriteLine(problems.Count == 0 ? "installer self-test: OK (sandbox instance in staging\\install-test)" : $"installer self-test: {problems.Count} failure(s)");
                return problems.Count == 0 ? 0 : 1;
            }
            case "install":
            {
                // only into a NEW profile, made from this one (rule: never write into the profile the user plays)
                if (o.GetValueOrDefault("to") is not { Length: > 0 } to)
                    return Fail($"name the new profile to install into: --to \"Concord {ws.Config.Profile}\" (Concord makes it from '{ws.Config.Profile}'; your profile stays as it is)");
                if (!Directory.Exists(outRoot)) return Fail("build a delivery first ('concord deliver build')");
                FreshLook.Demand(builtFrom, () => VirtualData.Build(profile, new RunLog { Quiet = true }), "concord deliver build");
                var target = Concord.Core.Deliver.Installer.MakeProfile(profile, to, Concord.Core.Util.UserFolders.MyGames(inst), opt.ConfigModName,
                    ws.BackupsDir, o.ContainsKey("resync"), log);
                var r = Concord.Core.Deliver.Installer.Install(target, outRoot, iniRoot, opt.ConfigModName, ws.BackupsDir, log);
                Json.Write(DeliveryInstallFile(ws), new DeliveryInstall(target.Name, DateTime.Now.ToString("s"), opt.ConfigModName));
                Console.WriteLine($"installed into the new profile '{target.Name}'; backups in {r.BackupDir}." +
                                  (r.Collisions.Count > 0 ? $" {r.Collisions.Count} file(s) in MO2's overwrite beat the delivery (see the install log)." : "") +
                                  " Select it in MO2 for a new game; run 'concord deliver verify' next.");
                return r.Collisions.Count > 0 ? 2 : 0;
            }
            case "verify":
            {
                var name = o.GetValueOrDefault("to") ?? Json.Read<DeliveryInstall>(DeliveryInstallFile(ws))?.Profile;
                if (name == null) return Fail("nothing installed yet - 'concord deliver install --to \"NEW PROFILE\"' first");
                var v = VirtualData.Build(inst.Profile(name), new RunLog { Quiet = true });
                var target = Path.Combine(inst.ModsDir, opt.ConfigModName);
                if (!Directory.Exists(target)) return Fail($"'{opt.ConfigModName}' is not installed");
                var lost = 0;
                foreach (var f in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(target, f).Replace('\\', '/');
                    if (rel.Equals("meta.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    var w = v.Winner(rel);
                    if (w?.Layer.Equals(opt.ConfigModName, StringComparison.OrdinalIgnoreCase) == true) continue;
                    lost++;
                    Console.WriteLine($"NOT WINNING {rel}: {w?.Layer ?? "absent"} wins");
                }
                Console.WriteLine(lost == 0 ? $"verify: every file of '{opt.ConfigModName}' wins in '{name}'" : $"verify: {lost} file(s) do not win in '{name}'");
                // the files win, but the profile must still hold the played profile's mods, or their settings never load
                var diff = Concord.Core.Deliver.Installer.SyncCheck(profile, inst.Profile(name), Concord.Core.Deliver.Installer.OwnMods(inst, opt.ConfigModName));
                foreach (var d in diff) Console.WriteLine($"OUT OF SYNC {d}");
                if (diff.Count > 0) Console.WriteLine($"verify: '{name}' no longer matches '{profile.Name}' - 'concord deliver install --to \"{name}\" --resync'");
                return lost == 0 && diff.Count == 0 ? 0 : 1;
            }
            default:
                return Fail($"unknown: concord deliver {a[0]}");
        }
    }

    /// <summary>concord tools [list] | set NAME PATH | forget NAME: the standalone tools Concord runs (houseCARL, ReSaver++,
    /// ffmpeg, Papyrus Pitfalls) and where each is found. set remembers a program file (or a folder holding it) in
    /// %LOCALAPPDATA%\Concord\tools.json; it wins over Concord's tools folder and the other places (ToolFinder). No workspace.</summary>
    private static int RunTools(List<string> a, Dictionary<string, string> o)
    {
        const string usage = "usage: concord tools [list] [--json] | set NAME PATH | forget NAME | off housecarl | on housecarl | open NAME | install ARCHIVE [--name NAME] | get NAME | remove NAME | newer | update NAME | back NAME   (NAME: housecarl, resaver, ffmpeg, pitfalls, 7z, wham, logs)";
        try
        {
            if (RunToolsMore(a, o) is { } more) return more;
            _ = Concord.Core.Setup.ToolFinder.All();   // a damaged tools.json is moved aside now, and said first
            if (!o.ContainsKey("json") && Concord.Core.Setup.ToolFinder.SettingsNote() is { } damaged) Console.WriteLine($"note: {damaged}");
            switch (a)
            {
                case [] or ["list"] when o.ContainsKey("json"):
                    ExpectList(o);
                    return ToolsJson();
                case [] or ["list"]:
                    foreach (var n in Concord.Core.Setup.ToolInstall.RecoverAll()) Console.WriteLine($"note: {n}");
                    var dir = Concord.Core.Setup.ToolFinder.ToolsDir;
                    Console.WriteLine($"tools folder: {dir}{(Directory.Exists(dir) ? "" : " (not there yet: make it and unzip each standalone tool into its own folder inside it, as tools\\houseCARL)")}");
                    var set = Concord.Core.Setup.ToolFinder.All();
                    foreach (var t in Concord.Core.Setup.ToolFinder.Known)
                    {
                        var found = ToolFound(t);
                        Console.WriteLine($"  {t.Name,-10} {(found.Where == Concord.Core.HouseCarl.HouseCarlClient.SwitchedOff ? "switched off by you (concord tools on housecarl uses it again)" : found.Path != null ? $"{found.Path}{(found.Where.Length > 0 ? $" ({found.Where})" : "")}" : "not found")}" +
                                          (set.TryGetValue(t.Name, out var s) ? $"   set: {s}" : ""));
                        if (found.Where != Concord.Core.HouseCarl.HouseCarlClient.SwitchedOff) foreach (var n in found.Notes.Where(n => n != Concord.Core.Setup.ToolFinder.SettingsNote())) Console.WriteLine($"             {n}");
                        if (found.Path == null && found.Where != Concord.Core.HouseCarl.HouseCarlClient.SwitchedOff && Concord.Core.Setup.ToolFinder.ZipHere(t.Name) is { } zip)
                            Console.WriteLine($"             its zip is here, not unpacked yet: concord tools install \"{zip}\"");
                        if (Concord.Core.Setup.ToolNewer.RowFor(t, found.Path) is { } row && UpdateLine(t, row) is { } newer) Console.WriteLine($"             {newer}");
                    }
                    var logs = Concord.Core.Util.GameFolders.Resolve();
                    Console.WriteLine($"  {"logs",-10} {logs.MyGames} ({logs.Why})" +
                                      (Concord.Core.Util.GameFolders.Setting() is { } ls ? $"   set: {ls}" : ""));
                    Console.WriteLine($"remembered paths: {Concord.Core.Setup.ToolFinder.SettingsFile}");
                    return 0;
                case ["set", var name, var path] when name.Equals(Concord.Core.Util.GameFolders.SettingName, StringComparison.OrdinalIgnoreCase):
                {
                    var logsDir = Concord.Core.Util.GameFolders.Set(path);
                    Console.WriteLine($"game logs folder: {logsDir} (remembered in {Concord.Core.Setup.ToolFinder.SettingsFile}); every log reader looks here now, " +
                                      "unless a run names its own folder (--my-games, --dir, --skse-logs)");
                    foreach (var m in Concord.Core.Util.GameFolders.Missing(logsDir)) Console.WriteLine("  note: " + m);
                    return 0;
                }
                case ["forget", var name] when name.Equals(Concord.Core.Util.GameFolders.SettingName, StringComparison.OrdinalIgnoreCase):
                {
                    var had = Concord.Core.Util.GameFolders.Reset();
                    var now = Concord.Core.Util.GameFolders.Resolve();
                    Console.WriteLine($"{(had ? "game logs folder forgotten" : "no game logs folder was set")}; Concord uses {now.MyGames} ({now.Why})");
                    return 0;
                }
                // the number settings (0.2.1): log copies' caps, the logging check's stale SKSE log
                case ["set", var name, var number] when Concord.Core.Verify.LogCopies.NumberSettings.Contains(name, StringComparer.OrdinalIgnoreCase):
                    if (!int.TryParse(number, out var num) || num <= 0) return Fail($"concord tools set {name} N: a whole number above 0, not '{number}'");
                    Concord.Core.Setup.ToolFinder.RememberValue(name.ToLowerInvariant(), num.ToString());
                    Console.WriteLine($"{name.ToLowerInvariant()} = {num} (remembered in {Concord.Core.Setup.ToolFinder.SettingsFile})");
                    return 0;
                case ["forget", var name] when Concord.Core.Verify.LogCopies.NumberSettings.Contains(name, StringComparer.OrdinalIgnoreCase):
                    Console.WriteLine(Concord.Core.Setup.ToolFinder.ForgetValue(name.ToLowerInvariant()) ? $"{name} forgotten: the default again" : $"{name} was not set");
                    return 0;
                case ["set", var name, var path]:
                    var tool = Concord.Core.Setup.ToolFinder.Get(name);
                    var exe = Concord.Core.Setup.ToolFinder.Remember(name, path);
                    Console.WriteLine($"{tool.Label}: {exe} (remembered in {Concord.Core.Setup.ToolFinder.SettingsFile})");
                    if (tool.Name == "housecarl" && Environment.GetEnvironmentVariable("CONCORD_HOUSECARL") is { Length: > 0 } pin)
                        Console.WriteLine($"note: CONCORD_HOUSECARL is set ({pin}) and wins over this while it is");
                    return 0;
                case ["forget", var name]:
                    var label = Concord.Core.Setup.ToolFinder.Get(name).Label;
                    Console.WriteLine(Concord.Core.Setup.ToolFinder.Forget(name) ? $"{label}: path forgotten" : $"{label}: no path was set");
                    return 0;
                default:
                    return Fail(usage);
            }
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    /// <summary>concord companion package | check: Concord Companion's MO2-installable archive (companion\README.md, "Package").
    ///   package  the built DLL (--dll, else CONCORD_COMPANION_DLL) + companion\README.md
    ///            + LICENSE -> release\ConcordCompanion-&lt;version&gt;.zip, checked; refuses a DLL of another version
    ///   check    an archive's layout, the DLL's exports / version / leaked paths, the README's requirements
    /// Needs the repository (found upward from concord.exe, or --repo DIR); tools\package-companion.ps1 builds and runs it.</summary>
    private static int RunCompanion(List<string> a, Dictionary<string, string> o)
    {
        const string usage = "usage: concord companion package [--dll FILE] [--out DIR] | check [ZIP]   [--repo DIR]";
        if (a.Count == 0) return Fail(usage);
        var repo = o.GetValueOrDefault("repo") ?? Concord.Core.Live.CompanionPackage.Repo();
        if (repo == null) return Fail("developer command: it needs the Concord source repository (the folder with Concord.sln), " +
                                      "which is not above concord.exe - pass --repo DIR");
        var version = Concord.Core.Live.CompanionPackage.ConcordVersion();
        var release = o.GetValueOrDefault("out") ?? Path.Combine(repo, "release");
        // the DLL must be built from this repository's companion source, not only carry Concord's version
        var source = Concord.Core.Live.CompanionPackage.SourceHash(Path.Combine(repo, "companion"));
        switch (a[0])
        {
            case "package" when a.Count == 1:
            {
                var dll = o.GetValueOrDefault("dll") ?? Environment.GetEnvironmentVariable("CONCORD_COMPANION_DLL") ?? Concord.Core.Util.PrivatePack.Setting("companion_dll");
                if (dll == null) return Fail("companion package: name the built DLL with --dll FILE (or set CONCORD_COMPANION_DLL); tools/package-companion.ps1 builds it");
                if (!File.Exists(dll)) return Fail($"no {dll} - build it first (tools/package-companion.ps1)");
                var zip = Concord.Core.Live.CompanionPackage.Pack(dll, Path.Combine(repo, "companion", "README.md"), Path.Combine(repo, "LICENSE"),
                    Path.Combine(repo, "NOTICE"), Path.Combine(repo, "THIRD-PARTY-NOTICES.md"), version, release, source);
                Console.WriteLine($"packaged {zip} ({new FileInfo(zip).Length / 1024} KB): {string.Join(", ", Concord.Core.Live.CompanionPackage.Entries)}; checked");
                return 0;
            }
            case "check" when a.Count <= 2:
            {
                var zip = a.Count == 2 ? a[1] : Path.Combine(release, Concord.Core.Live.CompanionPackage.FileName(version));
                if (!File.Exists(zip)) return Fail($"no {zip}");
                var problems = Concord.Core.Live.CompanionPackage.Check(zip, version, source);
                foreach (var p in problems) Console.WriteLine("  " + p);
                Console.WriteLine(problems.Count == 0 ? $"{zip}: ok (Concord {version}, companion source {Concord.Core.Live.CompanionPackage.Short(source)})" : $"{zip}: {problems.Count} problem(s)");
                return problems.Count == 0 ? 0 : 1;
            }
            default:
                return Fail(usage);
        }
    }

    /// <summary>concord patch-test FILE KEY=VALUE... [--out FILE]: patch a config file copy with the delivery patcher and
    /// show what changed and the self-check result (the original is never written).</summary>
    private static int PatchTest(List<string> a, Dictionary<string, string> o)
    {
        if (a.Count < 2) return Fail("usage: concord patch-test FILE KEY=VALUE... [--out FILE]");
        if (o.TryGetValue("out", out var outFile) && Path.GetFullPath(outFile).Equals(Path.GetFullPath(a[0]), StringComparison.OrdinalIgnoreCase))
            return Fail("--out names the file itself, and patch-test never writes the original: give --out another file");
        if (Concord.Core.SkyrimNet.SnFiles.PathProblem(a[0]) is { } closed) return Fail(closed);
        var text = Concord.Core.Util.LiveFile.Read(a[0], out var encoding);
        var changes = a.Skip(1).Select(x => x.Split('=', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "", StringComparer.OrdinalIgnoreCase);
        var r = Concord.Core.Deliver.ConfigPatcher.Patch(Path.GetExtension(a[0]), text, changes);
        var before = text.Replace("\r\n", "\n").Split('\n');
        var after = r.Text.Replace("\r\n", "\n").Split('\n');
        string[] secrets = [.. Concord.Core.Extract.ConfigExtractor.SecretsIn(Path.GetExtension(a[0]), text), .. Concord.Core.Extract.ConfigExtractor.SecretsIn(Path.GetExtension(a[0]), r.Text)];
        Console.WriteLine($"changed keys: {string.Join(", ", r.Changed)}; lines {before.Length} -> {after.Length}");
        // line diff by longest common subsequence (files here are small)
        var lcs = new int[before.Length + 1, after.Length + 1];
        for (var i = before.Length - 1; i >= 0; i--)
            for (var j = after.Length - 1; j >= 0; j--)
                lcs[i, j] = before[i] == after[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var shown = 0;
        for (int i = 0, j = 0; (i < before.Length || j < after.Length) && shown < 40;)
        {
            if (i < before.Length && j < after.Length && before[i] == after[j]) { i++; j++; }
            else if (j < after.Length && (i == before.Length || lcs[i, j + 1] >= lcs[i + 1, j])) { Console.WriteLine($"+ {Concord.Core.Extract.Secrets.Hide(after[j++], secrets)}"); shown++; }
            else { Console.WriteLine($"- {Concord.Core.Extract.Secrets.Hide(before[i++], secrets)}"); shown++; }
        }
        foreach (var p in r.Problems) Console.WriteLine("PROBLEM " + p);
        Console.WriteLine(r.Problems.Count == 0 ? "self-check: OK (decided keys changed, every other key unchanged)" : $"self-check: {r.Problems.Count} problem(s)");
        if (outFile != null)
        {
            if (Concord.Core.Util.LiveFile.Encode(r.Text, encoding, changes.Values) is not { } bytes)
                return Fail("not written: the file is in an old code page, so Concord cannot tell how to write the new letters in it");
            Concord.Core.Util.AtomicFile.WriteAllBytes(outFile, bytes);
        }
        return r.Problems.Count == 0 ? 0 : 1;
    }

    /// <summary>concord facts [MOD...]: ranking facts. Without mods: every mod -> state\facts.json.</summary>
    private static int RunFacts(Workspace ws, List<string> mods)
    {
        if (UnknownMods(ws, mods) is { } bad) return bad;
        var log = new RunLog { Quiet = mods.Count > 0 };
        var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), log);
        if (mods.Count == 0)
        {
            // per mod and independent (the map context is read-only): in parallel, in name order
            var all = ctx.Inventory.ModsByName.Keys.OrderBy(m => m).AsParallel().AsOrdered().Select(m => Concord.Core.Map.Facts.For(ctx, m)).ToList();
            Json.Write(Path.Combine(ws.StateDir, "facts.json"), all);
            log.Info($"facts: {all.Count} mods -> state\\facts.json");
            return 0;
        }
        var named = ResolveMods(ctx, mods, out var unknown);
        foreach (var name in named)
            Console.WriteLine($"{name}\n  {Concord.Core.Map.Facts.Line(Concord.Core.Map.Facts.For(ctx, name))}");
        return unknown > 0 ? 1 : 0;
    }

    /// <summary>concord rank status | auto [--dry-run] | draft JOB | check FILE | put FILE | show JOB - job rankings and
    /// proposed owners (stage S4), stored at decisions\jobs\&lt;job&gt;.json. auto: the rankings code stores itself
    /// (cooperative jobs, one-candidate jobs - Map\RankCode), never over an existing one.</summary>
    private static int RunRank(Workspace ws, List<string> a, bool dryRun = false)
    {
        if (a.Count == 0) return Fail("usage: concord rank status | auto [--dry-run] | draft JOB... | propose FILE | check FILE | put FILE | show JOB");
        var jobs = Concord.Core.Map.Rules.Jobs(ws);
        if (a[0] == "auto")
        {
            var scan = Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? throw new InvalidOperationException("no job scan yet - run 'concord jobs' first");
            var actx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
            var criteria = Concord.Core.Map.JobDecisions.Criteria(ws);
            int coop = 0, single = 0, kept = 0;
            var left = new List<string>();
            foreach (var j in jobs)
            {
                if (scan.FirstOrDefault(s => s.Job == j.Id) is not { } js) continue;
                if (File.Exists(Concord.Core.Map.JobDecisions.FileFor(ws.DecisionsDir, j.Id))) { kept++; continue; }
                var d = Concord.Core.Map.RankCode.Auto(actx, j, js, criteria);
                if (d == null)
                {
                    var real = Concord.Core.Map.RankCode.Real(actx, js);
                    if (real.Count > 0) left.Add($"{j.Id} ({real.Count(r => !r.Unmapped)} candidates{(real.Any(r => r.Unmapped) ? $", {real.Count(r => r.Unmapped)} without a current map" : "")})");
                    continue;
                }
                var autoCheck = Concord.Core.Map.JobDecisions.Check(actx, d, jobs, criteria);
                if (autoCheck.Errors.Count > 0) { Console.WriteLine($"  {j.Id}: not stored - {string.Join("; ", autoCheck.Errors.Take(3))}"); continue; }
                if (j.Exclusive) single++; else coop++;
                Console.WriteLine($"  {j.Id}: {string.Join(", ", d.Owners.Select(o => o.Mod))}{(d.Summary.Contains("lead:") ? "  (leads for doubles in its summary)" : "")}");
                if (dryRun) continue;
                Concord.Core.Map.JobDecisions.SetBasis(actx, d, Concord.Core.Map.JobScan.Real(js).Select(c => c.Mod));
                Concord.Core.Map.JobDecisions.Save(ws.DecisionsDir, d);
            }
            Console.WriteLine($"{(dryRun ? "dry run - would store" : "stored")} {coop} cooperative job(s) (every candidate keeps its part) and {single} job(s) with one candidate; " +
                              $"{kept} already ranked; {left.Count} left for Claude: {string.Join(", ", left)}");
            return 0;
        }
        if (a[0] == "status")
        {
            if (Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) is not { } scan)
                return Fail("no job scan yet - run 'concord jobs' first");
            Concord.Core.Map.MapContext? sctx = null;
            foreach (var j in jobs)
            {
                var d = Json.Read<Concord.Core.Map.JobDecision>(Concord.Core.Map.JobDecisions.FileFor(ws.DecisionsDir, j.Id));
                var n = scan.FirstOrDefault(s => s.Job == j.Id)?.Candidates.Count ?? 0;
                // a ranking made before its maps existed, or whose maps changed since: a second look is due
                var flag = "";
                if (d != null && d.Basis.Count > 0)
                {
                    sctx ??= Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
                    var changed = Concord.Core.Map.JobDecisions.Changed(sctx, d);
                    if (changed.Count > 0) flag = $"  RE-CHECK: maps changed since ({string.Join(", ", changed.Take(4))})";
                    else if (d.Provisional) flag = "  (provisional: some candidates had no Claude map)";
                }
                Console.WriteLine($"  {j.Id,-24} {j.Group,-12} {n,3} candidates  " +
                                  (d == null ? "-" : $"{d.Status}: {string.Join(", ", d.Owners.Select(o => o.Mod + (o.Context.Length > 0 ? $" ({o.Context})" : "")))}") + flag);
            }
            return 0;
        }
        if (a[0] == "show")
        {
            foreach (var j in a.Skip(1))
            {
                var f = Concord.Core.Map.JobDecisions.FileFor(ws.DecisionsDir, j);
                Console.WriteLine(File.Exists(f) ? File.ReadAllText(f) : $"{j}: no ranking yet");
            }
            return 0;
        }
        if (a[0] == "draft")
        {
            // a starting ranking per job (several jobs in one call): every scan candidate with the criteria code scores from
            // the facts (rules\ranking.yaml `auto`) and the conflicts from the control tables, and the features its map tags
            // with the job; coverage stays Claude's (scored blind - 'rank propose' names a leader afterwards)
            if (a.Count < 2) return Fail("usage: concord rank draft JOB...");
            var dctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
            var criteria = Concord.Core.Map.JobDecisions.Criteria(ws);
            var scanAll = Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [];
            var judged = criteria.Where(c => c.Auto == null).Select(c => c.Id).ToList();
            foreach (var jobId in a.Skip(1))
            {
                var jobScan = scanAll.FirstOrDefault(s => s.Job == jobId) ?? throw new InvalidOperationException($"no job scan for '{jobId}' - run 'concord jobs' (or check the job id)");
                var draft = new Concord.Core.Map.JobDecision { Job = jobId, Status = "proposed", DecidedBy = "draft (concord rank draft)" };
                var leftOut = new List<string>();
                foreach (var cand in jobScan.Candidates.Where(c => dctx.Inventory.ModsByName.ContainsKey(c.Mod)))
                {
                    var (map, stale) = Concord.Core.Map.FeatureMaps.Load(dctx, cand.Mod);
                    var features = map?.Features.Where(f => f.Jobs.Contains(jobId, StringComparer.OrdinalIgnoreCase)).Select(f => f.Id).ToList() ?? [];
                    // a scan hit whose current map tags no feature with the job is a keyword, not a competitor
                    if (map != null && !stale && features.Count == 0) { leftOut.Add(cand.Mod); continue; }
                    var autos = Concord.Core.Map.AutoScores.For(Concord.Core.Map.Facts.For(dctx, cand.Mod), criteria);
                    draft.Candidates.Add(new Concord.Core.Map.RankedCandidate
                    {
                        Mod = cand.Mod, Features = features,
                        Scores = autos.ToDictionary(x => x.Criterion, x => x.Score),
                        Reasons = $"code scores - {string.Join("; ", autos.Select(x => $"{x.Criterion}: {x.Why}"))}. " +
                                  $"For Claude: {string.Join(", ", judged)}" +
                                  (map == null ? "; no feature map yet" : features.Count == 0 ? "; its map tags no feature with this job (scan false positive?)" : "") +
                                  (stale ? "; its map is stale" : ""),
                    });
                }
                // mods the scan missed whose current maps tag the job are candidates too
                var realCands = Concord.Core.Map.RankCode.Real(dctx, jobScan);
                var fromMap = realCands.Where(r => r.FromMap).ToList();
                foreach (var r in fromMap)
                {
                    var autos = Concord.Core.Map.AutoScores.For(Concord.Core.Map.Facts.For(dctx, r.Mod), criteria);
                    draft.Candidates.Add(new Concord.Core.Map.RankedCandidate
                    {
                        Mod = r.Mod, Features = r.Features.Select(f => f.Id).ToList(),
                        Scores = autos.ToDictionary(x => x.Criterion, x => x.Score),
                        Reasons = $"code scores - {string.Join("; ", autos.Select(x => $"{x.Criterion}: {x.Why}"))}. For Claude: {string.Join(", ", judged)}; " +
                                  "found by its map (the job scan missed it)",
                    });
                }
                var notes = new List<string>();
                if (leftOut.Count > 0)
                    notes.Add($"code: {leftOut.Count} scan hit(s) left out - their maps tag no feature with this job: {string.Join(", ", leftOut)}");
                if (fromMap.Count > 0)
                    notes.Add($"code: {fromMap.Count} candidate(s) the scan missed, found by their maps: {string.Join(", ", fromMap.Select(r => r.Mod))}");
                // one real candidate: it owns the job unless coverage says otherwise - Claude confirms instead of ranking
                var real = draft.Candidates.Where(c => c.Features.Count > 0).ToList();
                if (real.Count == 1 && draft.Candidates.Count == 1)
                {
                    draft.Owners.Add(new Concord.Core.Map.Owner { Mod = real[0].Mod, Context = "all", Why = "code: the only mod whose map has a feature for this job" });
                    notes.Add($"code: one candidate ({real[0].Mod}) - proposed as owner; confirm its coverage and score the rest");
                }
                else if (draft.Candidates.Count == 0) notes.Add("code: no mod of this list has a feature for this job - nothing to rank");
                // the conflicts score from the control tables (Map\RankCode); coverage is left for Claude, blind
                if (draft.Candidates.Count > 0 && jobs.FirstOrDefault(j => j.Id == jobId) is { } jobRule &&
                    Concord.Core.Map.RankCode.Prepare(dctx, jobRule, draft, criteria, realCands) is { Length: > 0 } prepNote)
                    notes.Add(prepNote);
                draft.Summary = string.Join(". ", notes);
                var dfile = Path.Combine(ws.StagingDir, "jobs", jobId + ".json");
                Json.Write(dfile, draft);
                Console.WriteLine($"{jobId}: {draft.Candidates.Count} candidates with code scores for {string.Join(", ", criteria.Where(c => c.Auto != null).Select(c => c.Id))}, conflicts; " +
                                  $"Claude scores {string.Join(", ", judged.Where(j => j != "conflicts"))} first, then 'rank propose', then check -> put");
                foreach (var n in notes) Console.WriteLine("  " + n);
                foreach (var c in draft.Candidates.Take(15))
                    Console.WriteLine($"  {c.Mod}: {string.Join(", ", c.Scores.Select(kv => $"{kv.Key} {kv.Value}"))}{(c.Features.Count > 0 ? $"  [{string.Join(", ", c.Features)}]" : "")}");
                Console.WriteLine($"-> {dfile}");
            }
            return 0;
        }
        if (a[0] == "propose")
        {
            // after Claude scored coverage: the totals, and a clear leader named with the others' features filled in
            if (a.Count < 2) return Fail("usage: concord rank propose FILE");
            var pctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
            var pd = Json.Read<Concord.Core.Map.JobDecision>(a[1]) ?? throw new InvalidDataException($"{a[1]}: not a job decision");
            var jobRule = jobs.FirstOrDefault(j => j.Id == pd.Job) ?? throw new InvalidDataException($"{a[1]}: unknown job '{pd.Job}'");
            var jobScan = (Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? []).FirstOrDefault(s => s.Job == pd.Job)
                          ?? throw new InvalidOperationException($"no job scan for '{pd.Job}'");
            var (pnotes, perrors) = Concord.Core.Map.RankCode.Propose(pctx, jobRule, pd, Concord.Core.Map.JobDecisions.Criteria(ws), Concord.Core.Map.RankCode.Real(pctx, jobScan));
            foreach (var e in perrors) Console.WriteLine("ERROR   " + e);
            if (perrors.Count > 0) return Fail($"{pd.Job}: score coverage first - nothing proposed");
            Json.Write(a[1], pd);
            foreach (var n in pnotes) Console.WriteLine("  " + n);
            Console.WriteLine($"{pd.Job}: {(pd.Owners.Count > 0 ? "owner " + string.Join(", ", pd.Owners.Select(o => o.Mod)) : "no owner yet")} -> {a[1]}; next: confirm or change, then rank check -> put");
            return 0;
        }
        if (a[0] is not ("check" or "put") || a.Count < 2) return Fail("usage: concord rank draft JOB... | propose FILE | check FILE | put FILE");
        var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
        var dec = Json.Read<Concord.Core.Map.JobDecision>(a[1]) ?? throw new InvalidDataException($"{a[1]}: not a job decision");
        var check = Concord.Core.Map.JobDecisions.Check(ctx, dec, jobs, Concord.Core.Map.JobDecisions.Criteria(ws));
        foreach (var e in check.Errors) Console.WriteLine("ERROR   " + e);
        foreach (var w in check.Warnings) Console.WriteLine("warning " + w);
        foreach (var c in dec.Candidates.OrderByDescending(c => c.Total)) Console.WriteLine($"  {c.Total,5}  {c.Mod}");
        if (check.Errors.Count > 0) { Console.WriteLine($"{dec.Job}: NOT stored ({check.Errors.Count} errors)"); return 1; }
        if (a[0] == "check") { Console.WriteLine($"{dec.Job}: OK ({check.Warnings.Count} warnings)"); return 0; }
        // what the ranking rests on: provisional while a candidate has no Claude map; 'rank status' flags later changes
        var scanned = (Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [])
            .Where(s => s.Job == dec.Job).Take(1).SelectMany(Concord.Core.Map.JobScan.Real).Select(c => c.Mod);
        Concord.Core.Map.JobDecisions.SetBasis(ctx, dec, scanned);
        if (dec.Provisional)
            Console.WriteLine("provisional: no Claude map yet for " + string.Join(", ", dec.Basis.Where(kv => !kv.Value.StartsWith("claude|") || kv.Value.StartsWith("claude|stale|")).Select(kv => kv.Key)));
        Console.WriteLine($"{dec.Job}: stored -> {Concord.Core.Map.JobDecisions.Save(ws.DecisionsDir, dec)}");
        return check.Warnings.Count == 0 ? 0 : 2;
    }

    /// <summary>Token estimate for mapping the queued mods in each budget mode (full / balanced / economy). Measures each
    /// mod's real dossier. "Key" mods (mapped by the main session in balanced mode, always reviewed in economy) are
    /// frameworks and the top 3 candidates (scan score 10+) of each exclusive job.</summary>
    private static void Estimate(Concord.Core.Map.MapContext ctx, List<Concord.Core.Map.JobRule> jobs,
        List<Concord.Core.Map.ModProfile> queue, Workspace ws)
    {
        const int Overhead = 2_500;  // instructions and tool calls per mod
        const int Review = 2_000;    // reading a draft, its check output and spot-checking two features
        var scan = Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [];
        var exclusive = jobs.Where(j => j.Exclusive).Select(j => j.Id).ToHashSet();
        // a key mod is one whose map can decide an owner: the top 3 scan candidates of each exclusive job
        var key = scan.Where(s => exclusive.Contains(s.Job)).SelectMany(s => Concord.Core.Map.JobScan.Real(s).Take(3).Select(c => c.Mod))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        long allIn = 0, allOut = 0, keyIn = 0, keyOut = 0, otherDraftOut = 0;
        int nKey = 0;
        foreach (var p in queue)
        {
            var tokens = Concord.Core.Map.Dossier.Build(ctx, p.Mod).Length / 4;
            var input = tokens + Overhead;
            var output = Math.Clamp(tokens * 2 / 5, 600, 6_000);
            allIn += input; allOut += output;
            if (p.Kinds.Contains("framework") || key.Contains(p.Mod)) { keyIn += input; keyOut += output; nKey++; }
            else otherDraftOut += output;
        }
        var others = queue.Count - nKey;
        long balancedMain = keyIn + keyOut + (long)others * Review + otherDraftOut / 2;
        long balancedSub = allIn - keyIn + allOut - keyOut;
        long economyMain = (long)nKey * Review + (long)(others * 0.25) * Review + keyOut / 2;
        long economySub = allIn + allOut;
        static string M(long t) => $"{t / 1_000_000.0:0.0}M";
        Console.WriteLine($"\nestimate for {queue.Count} mods to map ({nKey} key mods: frameworks and the top 3 candidates of each exclusive job):");
        // the naming pass (map draft / name) is the default method: ~2.1k tokens a mod in the main session (19 Oct 2026:
        // 282 mods, ~0.59M); 'map draft --all' prints the exact figure from the drafts it writes
        Console.WriteLine($"  naming    main session ~{M(queue.Count * 2_100L)} tokens (the default: 'concord map draft --all' prints the exact figure)");
        Console.WriteLine("  dossier mapping - for the maps the naming pass leaves (recheck, review, questioned) or on request:");
        Console.WriteLine($"  full      main session {M(allIn + allOut)} tokens");
        Console.WriteLine($"  balanced  main session {M(balancedMain)} + concord-mapper {M(balancedSub)}");
        Console.WriteLine($"  economy   main session {M(economyMain)} + concord-mapper {M(economySub)}");
        Console.WriteLine("  (input + output tokens; the price depends on the user's plan and models - concord-mapper runs on a cheaper model)");
    }

    /// <summary>concord map status | auto | plan | links | draft | name | check | expand | put | show - feature maps (stage S3).
    ///   status  the work queue: mods needing a map, mapped (current fingerprint), stale (mapped for an older one)
    ///   auto    writes the one-feature map of every mod that needs no Claude (assets, plain records, patches, output)
    ///   check   validates a map file without storing it; put validates and stores it (errors refuse, warnings print)
    ///   show    prints a mod's current (or stale) map</summary>
    private static int RunMap(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("usage: concord map status [--next N] [--tier T] | auto [--refresh] | plan [--size N] | links | draft MOD...|--all | name FILE | check FILE | expand FILE | put FILE | show MOD...");
        var log = new RunLog { Quiet = a[0] is "show" or "check" or "put" };
        var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), log);
        var jobs = Concord.Core.Map.Rules.Jobs(ws);
        if (a[0] is "status" or "auto" or "plan" or "draft") CarryMaps(ctx, log, jobs);
        switch (a[0])
        {
            case "status":
            {
                // tiers (M10): deep / light need Claude, code and auto are written by 'map auto'
                var tiers = Concord.Core.Map.MapTiers.Compute(ctx, jobs);
                var rows = ctx.Inventory.ModsByName.Keys.Select(m =>
                {
                    var p = Concord.Core.Map.ModProfiler.Profile(ctx, m);
                    var (map, stale) = Concord.Core.Map.FeatureMaps.Load(ctx, m);
                    var state = map == null ? "missing" : stale ? "stale" : map.Review != null ? "review" : map.MappedBy is "auto" or "code" ? map.MappedBy : "mapped";
                    return (p, state, tier: tiers[m]);
                }).ToList();
                var order = new[] { "recheck", "deep", "light", "code", "auto" };
                foreach (var g in rows.GroupBy(r => (r.tier.Tier, r.state)).OrderBy(g => Array.IndexOf(order, g.Key.Tier)).ThenBy(g => g.Key.state))
                    Console.WriteLine($"  {g.Key.Tier,-6} {g.Key.state,-8} {g.Count(),4}");
                Console.WriteLine("  (deep / light: Claude names them - 'concord map draft --all', then 'map name' per answer file; recheck: a library map - " +
                                  "only what differs here is re-checked; review: a named map whose scripts changed; code / auto: 'concord map auto' writes them)");
                if (o.GetValueOrDefault("tier") is { Length: > 0 } only)
                {
                    foreach (var r in rows.Where(r => r.tier.Tier.Equals(only, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.p.Mod, StringComparer.OrdinalIgnoreCase))
                        Console.WriteLine($"  [{r.tier.Tier}] {r.p.Mod}  [{r.state}; {r.tier.Why}; {string.Join(", ", r.p.Kinds.Take(6))}]");
                    return 0;
                }
                var next = rows.Where(r => r.tier.Tier is "recheck" or "deep" or "light" && r.state is "missing" or "stale" or "review")
                    .OrderBy(r => Array.IndexOf(order, r.tier.Tier)).ThenByDescending(r => r.p.Kinds.Contains("framework")).ThenByDescending(r => r.p.Priority)
                    .Take(int.TryParse(o.GetValueOrDefault("next"), out var n) ? n : 10).ToList();
                if (next.Count > 0) Console.WriteLine("next to map (deep first, frameworks first):");
                foreach (var (p, state, tier) in next)
                    Console.WriteLine($"  [{tier.Tier}] {p.Mod}  [{state}; {tier.Why}; {string.Join(", ", p.Kinds.Take(5))}]");
                if (o.ContainsKey("estimate")) Estimate(ctx, jobs, rows.Where(r => r.tier.Tier is "deep" or "light" && r.state is "missing" or "stale").Select(r => r.p).ToList(), ws);
                return 0;
            }
            case "auto":
            {
                // no-model maps: 'auto' tier (no behaviour) and 'code' tier (SKSE plugin without a menu, settings preset,
                // distributor-only). A current map is never replaced - a Claude map of a code-tier mod stays.
                var tiers = Concord.Core.Map.MapTiers.Compute(ctx, jobs);
                int nAuto = 0, nCode = 0;
                foreach (var m in ctx.Inventory.ModsByName.Keys)
                {
                    var t = tiers[m];
                    if (t.Tier is not ("auto" or "code")) continue;
                    var (map, stale) = Concord.Core.Map.FeatureMaps.Load(ctx, m);
                    // --refresh rewrites maps Concord wrote itself (auto / code), never a Claude map
                    if (map != null && !stale && !(o.ContainsKey("refresh") && map.MappedBy is "auto" or "code")) continue;
                    var p = Concord.Core.Map.ModProfiler.Profile(ctx, m);
                    if (t.Tier == "auto") { Concord.Core.Map.FeatureMaps.Save(ctx, Concord.Core.Map.FeatureMaps.Auto(p)); nAuto++; continue; }
                    var code = Concord.Core.Map.FeatureMaps.Code(ctx, p, t.Why);
                    var check = Concord.Core.Map.FeatureMaps.Check(ctx, code, jobs);
                    if (check.Errors.Count > 0) { log.Warn($"{m}: code map not stored: {string.Join("; ", check.Errors)}"); continue; }
                    Concord.Core.Map.FeatureMaps.Save(ctx, code);
                    nCode++;
                }
                log.Info($"maps written: {nAuto} auto, {nCode} code");
                return 0;
            }
            case "plan":
            {
                // parallel drafting (M10): batches of linked mods, frameworks first, sized by dossier length
                var tiers = Concord.Core.Map.MapTiers.Compute(ctx, jobs);
                bool NeedsMap(string m) { var (mp, st) = Concord.Core.Map.FeatureMaps.Load(ctx, m); return mp == null || st; }
                var size = int.TryParse(o.GetValueOrDefault("size"), out var sz) ? sz : 6;
                var plan = Concord.Core.Map.MapPlan.Build(ctx, tiers, NeedsMap, size);
                Json.Write(Path.Combine(ws.StateDir, "map-plan.json"), plan);
                Console.WriteLine($"{plan.Count} batches for {plan.Sum(b => b.Mods.Count)} mods: " +
                                  $"{plan.Count(b => b.Tier == "deep")} deep (draft with Opus), {plan.Count(b => b.Tier == "light")} light (Sonnet); " +
                                  $"waves: {string.Join(", ", plan.GroupBy(b => b.Wave).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}"))}");
                foreach (var b in plan)
                    Console.WriteLine($"  #{b.Number} [{b.Tier}] wave {b.Wave}, ~{b.DossierTokens / 1000}k tokens ({b.Why}): {string.Join("; ", b.Mods)}" +
                                      (b.ReadFirst.Count > 0 ? $"\n      read first: {string.Join("; ", b.ReadFirst)}" : ""));
                Console.WriteLine($"-> {Path.Combine(ws.StateDir, "map-plan.json")}");
                return 0;
            }
            case "links":
            {
                // every hand-off recorded on both sides, every mod event a mapped mod sends or listens to named in its map
                var maps = ctx.Inventory.ModsByName.Keys.Select(m => Concord.Core.Map.FeatureMaps.Load(ctx, m))
                    .Where(x => x.Map != null && !x.Stale && x.Map.MappedBy is not ("auto" or "code")).Select(x => x.Map!)
                    .ToDictionary(m => m.Mod, StringComparer.OrdinalIgnoreCase);
                var text = maps.ToDictionary(kv => kv.Key, kv => System.Text.Json.JsonSerializer.Serialize(kv.Value, Json.Options), StringComparer.OrdinalIgnoreCase);
                var issues = new List<string>();
                var mirrored = new Dictionary<string, List<Concord.Core.Map.Handoff>>(StringComparer.OrdinalIgnoreCase);
                foreach (var a0 in maps.Values)
                    foreach (var h in a0.Handoffs.Where(h => maps.ContainsKey(h.Mod)))
                        if (!maps[h.Mod].Handoffs.Any(x => x.Mod.Equals(a0.Mod, StringComparison.OrdinalIgnoreCase)))
                        {
                            issues.Add($"{a0.Mod} records a hand-off {h.Direction} {h.Mod} ({h.Via}); {h.Mod}'s map has no hand-off with {a0.Mod}");
                            // the same hand-off seen from the other side: "to B" in A's map is "from A" in B's
                            if (!mirrored.TryGetValue(h.Mod, out var list)) mirrored[h.Mod] = list = [];
                            if (!list.Any(x => x.Mod.Equals(a0.Mod, StringComparison.OrdinalIgnoreCase) && x.Via == h.Via))
                                list.Add(new Concord.Core.Map.Handoff
                                {
                                    Direction = h.Direction == "to" ? "from" : "to", Mod = a0.Mod, Via = h.Via,
                                    When = $"{h.When} (recorded in {a0.Mod}'s map; mirrored by code)".Trim(),
                                });
                        }
                // a naming-pass map names its events through its groups: the control table's events are the map's
                var tableEvents = new Lazy<Func<string, HashSet<string>>>(() =>
                {
                    var tl = new Lazy<Concord.Core.Map.McmLinks>(() => new Concord.Core.Map.McmLinks(ctx));
                    var ti = new Lazy<List<Concord.Core.Map.InGameMenu>>(() => Concord.Core.Map.InGameMenus.Find(ctx));
                    var cache = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                    return mod => cache.TryGetValue(mod, out var set) ? set : cache[mod] =
                        Concord.Core.Map.FeatureDrafts.Table(ctx, mod, tl, ti).Actions.Where(x => x.Kind is "listens" or "sends")
                            .Select(x => x.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
                });
                var users = ctx.ScriptSummaries.SelectMany(s => s.Sends.Select(e => (Event: e, Mod: s.Layer, Role: "sends"))
                        .Concat(s.Listens.Select(e => (Event: e, Mod: s.Layer, Role: "listens to")))).ToList();
                foreach (var a0 in maps.Values)
                    foreach (var e in a0.Features.SelectMany(f => f.EntryPoints).Where(ep => ep.Kind == "mod_event").Select(ep => ep.Target).Distinct(StringComparer.OrdinalIgnoreCase))
                        foreach (var u in users.Where(u => u.Event.Equals(e, StringComparison.OrdinalIgnoreCase) && !u.Mod.Equals(a0.Mod, StringComparison.OrdinalIgnoreCase) && maps.ContainsKey(u.Mod))
                                     .DistinctBy(u => u.Mod.ToLowerInvariant()))
                            if (!text[u.Mod].Contains(e, StringComparison.OrdinalIgnoreCase) &&
                                !(maps[u.Mod].MappedBy.StartsWith("naming pass") && ctx.Catalogs.ContainsKey(u.Mod) && tableEvents.Value(u.Mod).Contains(e)))
                                issues.Add($"{u.Mod} {u.Role} '{e}' (an entry point of {a0.Mod}), but its map never names it");
                foreach (var i in issues) Console.WriteLine("- " + i);
                Console.WriteLine($"{maps.Count} Claude maps checked: {issues.Count} one-sided link(s)");
                if (o.ContainsKey("apply") && mirrored.Count > 0)
                {
                    var backup = Path.Combine(ws.BackupsDir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-links");
                    foreach (var (mod, add) in mirrored)
                    {
                        var file = Concord.Core.Map.FeatureMaps.FileFor(ctx, mod);
                        var to = Path.Combine(backup, mod, Path.GetFileName(file));
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        Concord.Core.Util.AtomicFile.Copy(file, to);
                        maps[mod].Handoffs.AddRange(add);
                        Json.Write(file, maps[mod]);
                    }
                    Console.WriteLine($"mirrored {mirrored.Values.Sum(l => l.Count)} hand-off(s) into {mirrored.Count} map(s); backup {backup}");
                }
                else if (mirrored.Count > 0) Console.WriteLine($"--apply mirrors the {mirrored.Values.Sum(l => l.Count)} one-sided hand-off(s) into the other mods' maps (backup first)");
                return issues.Count == 0 ? 0 : 2;
            }
            case "expand":
            {
                // the map as it would be stored: compact references replaced by the full settings and dossier lines
                if (a.Count < 2) return Fail("usage: concord map expand FILE");
                var (expanded, errs) = Concord.Core.Map.FeatureMaps.Parse(ctx, File.ReadAllText(a[1]));
                foreach (var e in errs) Console.WriteLine("ERROR   " + e);
                if (expanded == null) return 1;
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(expanded, Json.Options));
                return 0;
            }
            case "check":
            case "put":
            {
                if (a.Count < 2) return Fail($"usage: concord map {a[0]} FILE");
                // compact references (controls "M12", evidence "Q4") are expanded from the mod's dossier here
                var (parsed, parseErrors) = Concord.Core.Map.FeatureMaps.Parse(ctx, File.ReadAllText(a[1]));
                foreach (var e in parseErrors) Console.WriteLine("ERROR   " + e);
                if (parsed == null || parseErrors.Count > 0) { Console.WriteLine($"{a[1]}: NOT {(a[0] == "put" ? "stored" : "valid")} ({parseErrors.Count} errors)"); return 1; }
                var map = parsed;
                var check = Concord.Core.Map.FeatureMaps.Check(ctx, map, jobs);
                foreach (var e in check.Errors) Console.WriteLine("ERROR   " + e);
                foreach (var w in check.Warnings) Console.WriteLine("warning " + w);
                foreach (var j in check.NewJobs) Console.WriteLine($"new job proposed: {j} (add it to {Path.Combine(ws.AnswersDir, "jobs-extra.yaml")} to accept)");
                if (check.Errors.Count > 0) { Console.WriteLine($"{map.Mod}: NOT stored ({check.Errors.Count} errors)"); return 1; }
                if (a[0] == "check") { Console.WriteLine($"{map.Mod}: OK ({map.Features.Count} features, {check.Warnings.Count} warnings)"); return 0; }
                var file = Concord.Core.Map.FeatureMaps.Save(ctx, map);
                Console.WriteLine($"{map.Mod}: stored {map.Features.Count} features ({check.Warnings.Count} warnings) -> {file}");
                return check.Warnings.Count == 0 ? 0 : 2;
            }
            case "draft":
            {
                // the naming pass's code half: every control table cut into groups (staging\drafts), in batches for the AI
                var tiers = Concord.Core.Map.MapTiers.Compute(ctx, jobs);
                var scan = Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [];
                var names = o.ContainsKey("all")
                    ? ctx.Inventory.ModsByName.Keys.Where(m => tiers[m].Tier is "deep" or "light" &&
                                                                (o.ContainsKey("redo") || Concord.Core.Map.FeatureMaps.Load(ctx, m) is var (map, stale) && (map == null || stale)))
                        .ToList()
                    : ResolveMods(ctx, a.Skip(1), out _);
                names = names.OrderBy(m => tiers[m].Tier == "deep" ? 0 : 1).ThenBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
                if (names.Count == 0 && o.ContainsKey("all"))
                {
                    Console.WriteLine("every deep / light mod has a current map - nothing to draft (--redo drafts them all again)");
                    return 0;
                }
                if (names.Count == 0) return Fail("usage: concord map draft MOD... | --all [--redo] [--batch TOKENS]  (--all: deep / light mods without a current map)");
                var links = new Lazy<Concord.Core.Map.McmLinks>(() => new Concord.Core.Map.McmLinks(ctx));
                var ingame = new Lazy<List<Concord.Core.Map.InGameMenu>>(() => Concord.Core.Map.InGameMenus.Find(ctx));
                var drafts = new Concord.Core.Map.FeatureDraft[names.Count];
                var texts = new string[names.Count];
                Parallel.For(0, names.Count, i =>
                {
                    var t = Concord.Core.Map.FeatureDrafts.Table(ctx, names[i], links, ingame);
                    drafts[i] = Concord.Core.Map.FeatureDrafts.Build(ctx, t, tiers[names[i]], scan);
                    texts[i] = Concord.Core.Map.FeatureDrafts.Render(drafts[i]);
                    Json.Write(Concord.Core.Map.FeatureDrafts.FileFor(ctx, names[i]), drafts[i]);
                });
                // batches of whole mods up to --batch tokens (default 25k), each starting with the instructions and job list
                var header = Concord.Core.Map.FeatureDrafts.Header(jobs);
                var limit = int.TryParse(o.GetValueOrDefault("batch"), out var bt) ? bt : 25_000;
                var dir = Concord.Core.Map.FeatureDrafts.Dir(ctx);
                foreach (var old in Directory.GetFiles(dir, "batch-*.md")) File.Delete(old);
                var batches = new List<List<int>>();
                var size = 0;
                for (var i = 0; i < names.Count; i++)
                {
                    var tk = texts[i].Length / 4;
                    if (batches.Count == 0 || size + tk > limit && batches[^1].Count > 0) { batches.Add([]); size = header.Length / 4; }
                    batches[^1].Add(i);
                    size += tk;
                }
                for (var b = 0; b < batches.Count; b++)
                    Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, $"batch-{b + 1:00}.md"), header + "\n" + string.Join("\n", batches[b].Select(i => texts[i])));
                // the estimate: reading the batches, writing one answer per mod (~75 tokens a feature, ~1 feature per two
                // groups, 1-12), and the check output plus tool calls per mod - ~800 a mod: the pass of 19 Oct 2026 (282
                // mods) used ~0.59M where 400 a mod estimated 0.47M
                long input = batches.Sum(bb => header.Length / 4 + bb.Sum(i => texts[i].Length / 4));
                long output = drafts.Sum(dr => 130 + 75L * Math.Clamp(dr.Groups.Count / 2 + 1, 1, 12));
                long overhead = names.Count * 800L + batches.Count * 1_500L;
                if (names.Count == 1 && !o.ContainsKey("all")) Console.WriteLine(texts[0]);
                Console.WriteLine($"drafts: {names.Count} mods ({names.Count(m => tiers[m].Tier == "deep")} deep, {names.Count(m => tiers[m].Tier == "light")} light), " +
                                  $"{drafts.Sum(dr => dr.Groups.Count):N0} groups -> {dir} ({batches.Count} batch file(s))");
                Console.WriteLine($"naming pass estimate: input {input / 1000.0:0}k tokens (drafts {(input - batches.Count * header.Length / 4) / 1000.0:0}k + " +
                                  $"instructions {batches.Count * header.Length / 4 / 1000.0:0}k), output ~{output / 1000.0:0}k, checks and tool calls ~{overhead / 1000.0:0}k " +
                                  $"= ~{(input + output + overhead) / 1_000_000.0:0.00}M tokens in the main session");
                return 0;
            }
            case "name":
            {
                // the naming pass's answers: one JSON object per mod (a file holding one object, an array, or one per line)
                if (a.Count < 2) return Fail("usage: concord map name FILE [--check] [--show]");
                var text = File.ReadAllText(a[1]).Trim();
                var answers = new List<System.Text.Json.Nodes.JsonObject>();
                System.Text.Json.Nodes.JsonNode? whole = null;
                try { whole = System.Text.Json.Nodes.JsonNode.Parse(text); }
                catch (System.Text.Json.JsonException) { }
                if (whole is System.Text.Json.Nodes.JsonObject single) answers.Add(single);
                else if (whole is System.Text.Json.Nodes.JsonArray many) answers.AddRange(many.OfType<System.Text.Json.Nodes.JsonObject>());
                else answers.AddRange(text.Split('\n').Where(l => l.Trim().StartsWith('{')).Select(l => System.Text.Json.Nodes.JsonNode.Parse(l)).OfType<System.Text.Json.Nodes.JsonObject>());
                var links = new Lazy<Concord.Core.Map.McmLinks>(() => new Concord.Core.Map.McmLinks(ctx));
                var ingame = new Lazy<List<Concord.Core.Map.InGameMenu>>(() => Concord.Core.Map.InGameMenus.Find(ctx));
                var aware = Json.Read<List<Concord.Core.SkyrimNet.SnAwarenessRow>>(Path.Combine(ws.StateDir, "skyrimnet", "awareness.json")) ?? [];
                var tiers = new Lazy<Dictionary<string, Concord.Core.Map.MapTier>>(() => Concord.Core.Map.MapTiers.Compute(ctx, jobs));
                var scan = new Lazy<List<Concord.Core.Map.JobScanResult>>(() =>
                    Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? []);
                int stored = 0, failed = 0;
                foreach (var ans in answers)
                {
                    var mod = ctx.Inventory.ModsByName.Keys.FirstOrDefault(k => k.Equals(ans["mod"]?.ToString(), StringComparison.OrdinalIgnoreCase));
                    if (mod == null) { Console.WriteLine($"{ans["mod"]}: not an enabled mod"); failed++; continue; }
                    var draft = Json.Read<Concord.Core.Map.FeatureDraft>(Concord.Core.Map.FeatureDrafts.FileFor(ctx, mod));
                    var table = Concord.Core.Map.FeatureDrafts.Table(ctx, mod, links, ingame);
                    // the fingerprint moved since the draft was staged (a log, a settings value): the answer still applies
                    // when the draft built now is the same draft
                    if (draft != null && draft.Fingerprint != table.Fingerprint &&
                        Concord.Core.Map.FeatureDrafts.Build(ctx, table, tiers.Value[mod], scan.Value) is var fresh &&
                        Concord.Core.Map.FeatureDrafts.Hash(fresh) == Concord.Core.Map.FeatureDrafts.Hash(draft))
                    {
                        Json.Write(Concord.Core.Map.FeatureDrafts.FileFor(ctx, mod), fresh);
                        draft = fresh;
                    }
                    if (draft == null || draft.Fingerprint != table.Fingerprint)
                    {
                        Console.WriteLine($"{mod}: no current draft (the mod changed since) - run `concord map draft \"{mod}\"` and name it again");
                        failed++;
                        continue;
                    }
                    var (map, errs, warns) = Concord.Core.Map.FeatureDrafts.Expand(ctx, draft, table, ans,
                        aware.FirstOrDefault(r => r.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)));
                    var check = map != null ? Concord.Core.Map.FeatureMaps.Check(ctx, map, jobs) : null;
                    foreach (var e in errs.Concat(check?.Errors ?? [])) Console.WriteLine($"ERROR   {mod}: {e}");
                    foreach (var w in warns.Concat(check?.Warnings ?? [])) Console.WriteLine($"warning {mod}: {w}");
                    foreach (var j in check?.NewJobs ?? []) Console.WriteLine($"new job proposed: {j} (add it to {Path.Combine(ws.AnswersDir, "jobs-extra.yaml")} to accept)");
                    if (map == null || errs.Count > 0 || check!.Errors.Count > 0) { Console.WriteLine($"{mod}: NOT stored"); failed++; continue; }
                    if (o.ContainsKey("show")) Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(map, Json.Options));
                    if (o.ContainsKey("check")) { Console.WriteLine($"{mod}: OK ({map.Features.Count} features)"); continue; }
                    Concord.Core.Map.FeatureMaps.Save(ctx, map);
                    Console.WriteLine($"{mod}: stored {map.Features.Count} features");
                    stored++;
                }
                Console.WriteLine($"naming pass: {stored} stored, {failed} not stored, of {answers.Count}");
                return failed == 0 ? 0 : 1;
            }
            case "show":
            {
                if (a.Count < 2) return Fail("usage: concord map show MOD...");
                var named = ResolveMods(ctx, a.Skip(1), out var unknown);
                foreach (var name in named)
                {
                    var (map, stale) = Concord.Core.Map.FeatureMaps.Load(ctx, name);
                    Console.WriteLine(map == null ? $"{name}: no map" : (stale ? "(STALE - mapped for an older fingerprint)\n" : "") +
                                                                        System.Text.Json.JsonSerializer.Serialize(map, Json.Options));
                }
                return unknown > 0 ? 1 : 0;
            }
            default:
                return Fail($"unknown: concord map {a[0]} (status | auto | plan | links | draft | name | check | expand | put | show)");
        }
    }

    /// <summary>concord jobs: run every job's patterns over every mod. Writes state\jobs-scan.json and one readable page
    /// per job in state\jobs\.</summary>
    private static int RunJobs(Workspace ws)
    {
        var log = new RunLog();
        var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), log);
        var jobs = Concord.Core.Map.Rules.Jobs(ws);
        var results = Concord.Core.Map.JobScan.Run(ctx, jobs);
        Json.Write(Path.Combine(ws.StateDir, "jobs-scan.json"), results);
        var dir = Path.Combine(ws.StateDir, "jobs");
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "*.md")) File.Delete(f);
        foreach (var r in results)
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, r.Job + ".md"), Concord.Core.Map.JobScan.Render(r, jobs.First(j => j.Id == r.Job)));
        log.Info($"job scan: {jobs.Count} jobs, {results.Sum(r => r.Candidates.Count)} candidate pairs");
        foreach (var r in results)
            Console.WriteLine($"  {r.Job,-24} {(r.Exclusive ? "1" : "*")} {r.Candidates.Count,4}  {string.Join(", ", r.Candidates.Take(5).Select(c => $"{c.Mod} {c.Score}"))}");
        return 0;
    }

    /// <summary>concord dossier MOD... [--full] | --all: the page Claude reads to map a mod. --all writes
    /// catalog\&lt;mod&gt;\&lt;fingerprint&gt;.dossier.md for every mod that needs a feature map. MOD --dialogue [--quest EDID]
    /// prints every dialogue line (the dossier summarises them by quest).</summary>
    private static int RunDossier(Workspace ws, List<string> mods, Dictionary<string, string> o)
    {
        if (mods.Count == 0 && !o.ContainsKey("all")) return Fail("usage: concord dossier MOD... [--full] | MOD --dialogue [--quest EDID] | --all");
        if (UnknownMods(ws, mods) is { } bad) return bad;
        var log = new RunLog();
        var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), log);
        var opt = new Concord.Core.Map.Dossier.Options(Full: o.ContainsKey("full"));
        if (o.ContainsKey("all"))
        {
            var n = 0;
            long chars = 0;
            // one dossier per mod, independent of each other: built in parallel (the map context is read-only)
            Parallel.ForEach(ctx.Inventory.ModsByName.Values, rec =>
            {
                if (!Concord.Core.Map.ModProfiler.Profile(ctx, rec.Name).NeedsMapping) return;
                var text = Concord.Core.Map.Dossier.Build(ctx, rec.Name, opt);
                var file = Path.Combine(ws.CatalogDir, rec.Name, rec.EffectiveFingerprint + ".dossier.md");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                Concord.Core.Util.AtomicFile.WriteAllText(file, text);
                Interlocked.Increment(ref n);
                Interlocked.Add(ref chars, text.Length);
            });
            log.Info($"dossiers: {n} written, {chars:N0} characters (~{chars / 4:N0} tokens), average {(n > 0 ? chars / n : 0):N0}");
            return 0;
        }
        var named = ResolveMods(ctx, mods, out var unknown);
        foreach (var name in named)
            Console.WriteLine(o.ContainsKey("dialogue")
                ? Concord.Core.Map.Dossier.DialogueLines(ctx, name, o.TryGetValue("quest", out var q) && q != "true" ? q : null)
                : Concord.Core.Map.Dossier.Build(ctx, name, opt));
        return unknown > 0 ? 1 : 0;
    }

    /// <summary>concord controls MOD... | --all: each mod's control table (state\controls\&lt;mod&gt;.json) - its settings with
    /// the names that carry them in code, the random rolls with their chance and switches, actions and states.</summary>
    private static int RunControls(Workspace ws, List<string> mods, Dictionary<string, string> o)
    {
        var all = o.ContainsKey("all");
        if (!all && mods.Count == 0) return Fail("usage: concord controls MOD... | --all");
        if (UnknownMods(ws, mods) is { } bad) return bad;
        var log = new RunLog();
        var ctx = Concord.Core.Map.MapContext.Load(ws, new Instance(ws.Config.Instance), log);
        var links = new Concord.Core.Map.McmLinks(ctx);
        var ingame = Concord.Core.Map.InGameMenus.Find(ctx);
        var unknown = 0;
        var names = all
            ? ctx.Inventory.ModsByName.Values.Where(r => Concord.Core.Map.ModProfiler.Profile(ctx, r.Name).NeedsMapping).Select(r => r.Name).ToList()
            : ResolveMods(ctx, mods, out unknown);
        // one table per mod, independent of each other: built in parallel (the map context is read-only), kept in order
        var known = names;
        var built = new Concord.Core.Map.ControlTable[known.Count];
        Parallel.For(0, known.Count, i =>
        {
            built[i] = Concord.Core.Map.ControlTables.Build(ctx, known[i], links, ingame);
            Concord.Core.Map.ControlTables.Write(ctx, built[i]);
        });
        var tables = built.ToList();
        if (!all)
            foreach (var t in tables)
                Console.WriteLine(Concord.Core.Map.ControlTables.Summary(t) + $"\n  -> {Concord.Core.Map.ControlTables.FileFor(ctx, t.Mod)}");
        if (all)
            log.Info($"control tables: {tables.Count} written to {Path.Combine(ws.StateDir, "controls")}; {tables.Sum(t => t.Settings.Count):N0} settings " +
                     $"({tables.Sum(t => t.Settings.Count(s => s.Names.Count > 0)):N0} with code names), {tables.Sum(t => t.Rolls.Count):N0} rolls " +
                     $"({tables.Sum(t => t.Rolls.Count(r => r.Chances.Any(c => c.Settings.Count > 0))):N0} chance from a setting, " +
                     $"{tables.Sum(t => t.Rolls.Count(r => r.Gates.Any(g => g.Settings.Count > 0))):N0} switched by one), " +
                     $"{tables.Sum(t => t.Actions.Count):N0} actions, {tables.Sum(t => t.States.Count):N0} states");
        return unknown > 0 ? 1 : 0;
    }

    /// <summary>concord pex SCRIPT... [--calls REGEX]: the winning copy of each script - parent, functions, and every call
    /// with its literal arguments (what Concord can read without a decompiler). --calls lists EVERY call whose
    /// "Class.Function" matches the regex, with the function it is made in - e.g. --calls "^acheron\." proves which
    /// Acheron functions a script uses.</summary>
    private static int InspectPex(Workspace ws, List<string> names, Dictionary<string, string> o)
    {
        if (names.Count == 0) return Fail("usage: concord pex SCRIPT... [--calls REGEX]");
        var inst = new Instance(ws.Config.Instance);
        var vdata = VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true });
        var store = new ScriptStore(vdata);
        System.Text.RegularExpressions.Regex? filter;
        try { filter = o.TryGetValue("calls", out var rx) ? new(rx, System.Text.RegularExpressions.RegexOptions.IgnoreCase) : null; }
        catch (ArgumentException e) { return Fail($"--calls is not a pattern Concord can read: {e.Message}"); }
        Dictionary<string, List<string>>? sendersByEvent = null;
        var missing = 0;
        foreach (var n in names)
        {
            var w = vdata.Winner($"scripts/{n}.pex");
            if (w == null || store.Get(n) is not { } s) { Console.WriteLine($"{n}: not found"); missing++; continue; }
            Console.WriteLine($"== {s.Name} extends {s.Parent}  (from {w.Layer}{(w.Loose ? "" : ", archive")})");
            if (filter != null)
            {
                var hits = s.Calls.Where(c => filter.IsMatch($"{c.Class ?? c.Target}.{c.Function}")).ToList();
                foreach (var c in hits)
                    Console.WriteLine($"  in {(string.IsNullOrEmpty(c.State) ? "" : c.State + ".")}{c.InFunction}: {Concord.Core.Extract.RecordsExtractor.Render(c)}");
                Console.WriteLine($"  ({hits.Count} matching calls)");
                continue;
            }
            // onBeginState / onEndState: the compiler's empty state events in every script, not calls it makes
            Console.WriteLine("called functions (count): " + string.Join(", ", s.Calls
                .Where(c => !c.Function.Equals("onBeginState", StringComparison.OrdinalIgnoreCase) && !c.Function.Equals("onEndState", StringComparison.OrdinalIgnoreCase))
                .GroupBy(c => c.Function, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count()).Take(40).Select(g => $"{g.Key} {g.Count()}")));
            foreach (var c in s.Calls.Where(c => c.Args.Any(a => a.IsLiteral)).Take(40))
                Console.WriteLine($"  {c.State}.{c.InFunction}: {c.Function}({string.Join(", ", c.Args.Select((_, i) => c.Arg(i)))})");
            Console.WriteLine($"writes ({s.Writes.Count}, {s.Writes.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()} names):");
            foreach (var wr in s.Writes.Take(60))
                Console.WriteLine($"  {(string.IsNullOrEmpty(wr.State) ? "" : wr.State + ".")}{wr.InFunction}: {wr.Via} {(wr.Owner != null ? wr.Owner + "." : "")}{wr.Name}" +
                                  (wr.Value != null ? $" = {(wr.Value.IsLiteral ? wr.Value.Value : "<" + wr.Value.Value + ">")}" : "") +
                                  (wr.Through != null ? $" via {wr.Through}()" : "") + (wr.DrivenBy != null ? $"  [by {wr.DrivenBy}]" : ""));
            if (s.Writes.Count > 60) Console.WriteLine($"  ... {s.Writes.Count - 60} more");
            Console.WriteLine($"rolls ({s.Rolls.Count}):");
            foreach (var r in s.Rolls.Take(40))
                Console.WriteLine($"  {(string.IsNullOrEmpty(r.State) ? "" : r.State + ".")}{r.InFunction}: {r.Function}({string.Join(", ", r.Args.Select(a => a.IsLiteral ? $"{a.Value}" : "<" + a.Value + ">"))})" +
                                  (r.Chances.Count > 0 ? $" {string.Join(" | ", r.Chances.Select(c => $"{c.Op} {c.Against}{(c.Against.Type != null ? $" ({c.Against.Type})" : "")}"))}" : " (picks)") +
                                  (r.Gates.Count > 0 ? $"; gates {string.Join(", ", r.Gates)}" : "") + (r.Does.Count > 0 ? $"; does {string.Join(", ", r.Does)}" : ""));
            var rolled = s.Rolls.SelectMany(r => r.Chances.Select(c => c.Against).Concat(r.Gates)).Where(x => x.Kind == "variable").Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (v, from) in s.VariableSources.Where(kv => rolled.Contains(kv.Key)))
                Console.WriteLine($"  variable {v} <- {string.Join(", ", from.Select(x => x + (x.Type != null ? $" ({x.Type})" : "")))}");
            var events = Concord.Core.Papyrus.ModEventTrace.Trace(s, store.Get, sendersByEvent ??= SendersByEvent(ws));
            if (events.Count > 0)
            {
                Console.WriteLine($"mod events it listens for ({events.Count}), with what each sender hands the handler:");
                foreach (var line in Concord.Core.Papyrus.ModEventTrace.Lines(events)) Console.WriteLine(line);
            }
        }
        // 1: none of the named scripts found, 2: some
        return missing == 0 ? 0 : missing == names.Count ? 1 : 2;
    }

    /// <summary>event -> the scripts that send it, from deps' scripts.jsonl (null when deps has not run).</summary>
    private static Dictionary<string, List<string>>? SendersByEvent(Workspace ws)
    {
        var file = Path.Combine(ws.StateDir, "scripts.jsonl");
        if (!File.Exists(file)) return null;
        return Json.ReadLines<Concord.Core.Deps.ScriptSummary>(file)
            .SelectMany(x => x.Sends.Select(e => (e, x.Name)))
            .GroupBy(t => t.e, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(t => t.Name).ToList(), StringComparer.Ordinal);
    }

    /// <summary>concord which PATH... | --under PREFIX [--mod MOD] [--out FILE.jsonl]: the winning layer and every provider per path.</summary>
    private static int Which(Workspace ws, List<string> paths, Dictionary<string, string> o)
    {
        VirtualData vdata = null!;
        // a bare name is not looked for in the folders: the files with that name are named instead
        string Nowhere(string path)
        {
            if (path.Contains('/')) return "not in this list's Data (no mod, archive or the game provides it)";
            var there = vdata.Files.Keys.Where(k => k.EndsWith("/" + path, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            return there.Count == 0 ? "no file of this name directly in Data, nor in a folder of it"
                : $"not directly in Data. Give the path with its folders: {string.Join(", ", there.Take(3))}{(there.Count > 3 ? $" and {there.Count - 3} more" : "")}";
        }
        var mod = o.GetValueOrDefault("mod") is { Length: > 0 } named ? named : null;
        if (o.ContainsKey("conflicts") && paths.Count > 0) return Fail("which --conflicts looks through whole folders, not single paths: give --under FOLDER, or leave --conflicts out to ask about the path");
        if (mod != null && UnknownMods(ws, [mod], layers: true) is { } bad) return bad;
        if (o.ContainsKey("conflicts")) return WhichConflicts(ws, o);
        if (paths.Count == 0 && !o.ContainsKey("under")) return Fail("usage: concord which PATH... | which --under PREFIX [--mod MOD] [--out FILE] | which --conflicts [--under PREFIX] [--mod MOD]");
        var inst = new Instance(ws.Config.Instance);
        vdata = VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true });
        IEnumerable<string> keys = paths.Select(Paths.Norm);
        if (o.TryGetValue("under", out var under))
        {
            // a folder: "SKSE/Plugins/TrueHUD" is the folder's files, not also truehud.dll beside it (a name ending in "*" is a prefix)
            var pre = Paths.Norm(under.TrimEnd('*'));
            if (!under.EndsWith('*') && !pre.EndsWith('/')) pre += "/";
            keys = keys.Concat(vdata.Files.Keys.Where(k => k.StartsWith(pre, StringComparison.Ordinal) && (mod == null || Has(k))).OrderBy(k => k, StringComparer.Ordinal));
        }
        bool Has(string k) => vdata.Files.TryGetValue(k, out var l) && l.Any(p => p.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase));
        var rows = keys.Select(k => vdata.Files.TryGetValue(k, out var l)
            ? new { path = k, winner = l[^1].Layer, loose = l[^1].Loose, archive = l[^1].Loose ? null : Path.GetFileName(l[^1].FullPath),
                providers = l.Select(p => p.Layer + (p.Loose ? "" : " [" + Path.GetFileName(p.FullPath) + "]")).ToList() }
            : new { path = k, winner = "ABSENT", loose = false, archive = (string?)null, providers = new List<string>() }).ToList();
        if (InWorkspace(ws, o.GetValueOrDefault("out")) is { } outFile) { Json.WriteLines(outFile, rows); Console.WriteLine($"{rows.Count} rows -> {outFile}"); }
        else if (rows.Count == 0 && o.TryGetValue("under", out var none))
            Console.WriteLine(mod != null ? $"'{mod}' has no file there ({none})"
                : none.EndsWith('*') ? $"no path starts with '{none.TrimEnd('*')}'"
                : $"no file under the folder '{none}' (a folder, Data-relative; end it with * for a name prefix: {none.TrimEnd('/')}*)");
        else foreach (var r in rows) Console.WriteLine(r.providers.Count == 0 ? $"{r.path}\n  {Nowhere(r.path)}" : $"{r.path}\n  WINS: {r.winner}{(r.loose ? "" : " (archive " + r.archive + ")")}\n  providers: {string.Join(" > ", r.providers.AsEnumerable().Reverse())}{(mod == null || Has(r.path) ? "" : $"\n  '{mod}' has no file there")}");
        return 0;
    }

    private static int Status(Workspace ws, bool json = false)
    {
        if (json) return StatusJson(ws);
        Console.WriteLine($"workspace {ws.Root} (profile {ws.Config.Profile})");
        var ignored = ws.IgnoredMods();
        if (ignored.Count > 0) Console.WriteLine("ignored mods: " + string.Join(", ", ignored));
        // the offline save tool beside Concord (saves: its report on a copy; saves clean: a cleaned copy)
        var resaver = Concord.Core.Verify.ReSaver.Find(null, ws.Config.Instance);
        Console.WriteLine(resaver != null ? $"ReSaver++: {resaver}" : $"ReSaver++: not found - {Concord.Core.Verify.ReSaver.Where}");
        if (Concord.Core.Util.PrivatePack.Names() is { Count: > 0 } packs) Console.WriteLine("private rules packs: " + string.Join(", ", packs));
        if (Concord.Core.Verify.Mo2Change.Open(ws.StateDir) is { } mo2) Console.WriteLine($"MO2 change {mo2.Id} OPEN since {mo2.Started} ({mo2.Reason}): concord mo2 check | end | rollback");
        foreach (var d in Directory.GetDirectories(ws.RunsDir).OrderByDescending(x => x).Take(10))
            Console.WriteLine("  run " + Path.GetFileName(d));
        var inv = Json.Read<InventorySnapshot>(Path.Combine(ws.StateDir, "inventory.json"));
        if (inv != null) Console.WriteLine($"last inventory {inv.Taken}: {inv.Mods} mods, {inv.Paths:N0} paths, {inv.Archives} archives");
        // the steps every analysis reads, then the stages that build on them
        foreach (var (step, file) in Concord.Core.Map.MapContext.Steps)
        {
            var path = Path.Combine(ws.StateDir, file);
            Console.WriteLine($"  {step,-10} {(File.Exists(path) ? File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm") : "not run")}");
        }
        // the reports after records, so a finished one is not offered again as "next"
        var hcmd = Path.Combine(ws.StateDir, "hccheck.md");
        Console.WriteLine($"  {"hccheck",-10} {(File.Exists(hcmd) ? File.GetLastWriteTime(hcmd).ToString("yyyy-MM-dd HH:mm") : "not run")}");
        var accepted = Path.Combine(Concord.Core.Update.Baselines.Dir(ws), "baseline.json");
        Console.WriteLine($"  {"baseline",-10} {(File.Exists(accepted) ? "accepted " + File.GetLastWriteTime(accepted).ToString("yyyy-MM-dd HH:mm") : "none (concord update accept)")}");
        var missing = Concord.Core.Map.MapContext.MissingStep(ws.StateDir);
        // the readings of an older Concord: first of all once more, and then what would be next anyway
        var another = missing is null or "records" ? Concord.Core.Extract.Extractor.ReadByAnother(ws) : 0;
        if (another > 0)
        {
            Console.WriteLine("next: concord extract");
            Console.WriteLine("  " + Concord.Core.Extract.Extractor.AnotherRead(another));
        }
        var then = another > 0 ? "then" : "next";
        if (missing is { } next)
        {
            Console.WriteLine($"{then}: concord {next}");
            if (next == "records")
                Console.WriteLine("  before it: dlls, papyrus, audio, crashes, loot, nexus, sheet, hotkeys, menus, verify, which, strings, " +
                                  "report configs | gameini, skyrimnet layers | usage | world | prompts | audit run already " +
                                  "(one that leaves something out until records has run says so)");
        }
        else if (!File.Exists(Path.Combine(ws.StateDir, "jobs-scan.json")))
            Console.WriteLine($"{then}: concord jobs, then concord map status");
        else
            Console.WriteLine($"{then}: concord map status (feature maps), concord ask status (questions), concord decide status (settings)");
        if (Concord.Core.Map.MapContext.HasRecordsIn(ws.StateDir) &&
            Concord.Core.Map.MapContext.RecordsProblem(ws.StateDir, ws.Config.Profile) is { } recordsProblem)
            Console.WriteLine("  NOTE: " + recordsProblem);
        if (inv != null) StageLines(ws, inv);
        return 0;
    }

    /// <summary>The answers the user deferred ("ask me when it comes up"), with the jobs whose settings wait on them and
    /// the mods those jobs have - where the question has to be asked while deciding.</summary>
    private static void DeferredAnswers(Workspace ws)
    {
        var deferred = Concord.Core.Decide.Questions.Answers(ws).Values
            .Where(a => a.Value.StartsWith("ask me when it comes up", StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Id).ToList();
        if (deferred.Count == 0) return;
        var bank = Concord.Core.Decide.Questions.All(ws).ToDictionary(q => q.Id);
        var jobs = Concord.Core.Map.Rules.Jobs(ws);
        var scan = Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [];
        Console.WriteLine($"deferred answers ({deferred.Count}) - ask the user when deciding these settings:");
        foreach (var d in deferred)
        {
            if (!bank.TryGetValue(d.Id, out var q) || !q.Affects.Contains("S6")) continue;
            var js = Concord.Core.Decide.Questions.JobsOf(q, jobs).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var mods = scan.Where(s => js.Contains(s.Job)).SelectMany(s => Concord.Core.Map.JobScan.Real(s).Select(c => c.Mod))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Console.WriteLine($"  {d.Id}: {q.Text}" + (js.Count == 0 ? " - general: ask where a taste setting depends on it"
                : $" - jobs {string.Join(", ", js.Take(6))}{(js.Count > 6 ? ", ..." : "")}; {mods.Count} mod(s){(mods.Count > 0 ? ": " + string.Join(", ", mods.Take(5)) + (mods.Count > 5 ? ", ..." : "") : "")}"));
        }
    }

    /// <summary>Where the last delivery went (state\delivery-install.json): the new profile, when, the mod.</summary>
    private sealed record DeliveryInstall(string Profile, string At, string Mod);

    private static string DeliveryInstallFile(Workspace ws) => Path.Combine(ws.StateDir, "delivery-install.json");

    /// <summary>The new profile a bridge / Chronicle install goes into (--to, else the delivery's): one Concord made. houseCARL
    /// is told to expect it, so it refuses unless MO2 has that profile selected.</summary>
    private static Profile InstallTarget(Workspace ws, Instance inst, Dictionary<string, string> o, bool checkSync = true)
    {
        var name = o.GetValueOrDefault("to") ?? Json.Read<DeliveryInstall>(DeliveryInstallFile(ws))?.Profile
                   ?? throw new InvalidOperationException($"name the new profile: --to \"Concord {ws.Config.Profile}\" (made by 'concord deliver install'; Concord never installs into the profile you play)");
        if (name.Equals(ws.Config.Profile, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"'{name}' is the profile you play - Concord installs only into a profile it made");
        var target = inst.Profile(name);
        if (!File.Exists(Path.Combine(target.Path, Concord.Core.Deliver.Installer.Marker)))
            throw new InvalidOperationException($"'{name}' was not made by Concord - run 'concord deliver install --to \"{name}\"' first");
        if (checkSync && Concord.Core.Deliver.Installer.SyncCheck(ws.OpenProfile(inst), target,
                Concord.Core.Deliver.Installer.OwnMods(inst, $"Concord - {ws.Config.Profile}")) is { Count: > 0 } diff)
            throw new InvalidOperationException($"'{name}' no longer matches '{ws.Config.Profile}' ({string.Join("; ", diff)}) - " +
                                                $"run 'concord deliver install --to \"{name}\" --resync' first");
        Concord.Core.HouseCarl.HouseCarlClient.Expected = (ws.Config.Instance, name);
        return target;
    }

    /// <summary>One line per stage after the first steps, read from the files each leaves (no context load).</summary>
    private static void StageLines(Workspace ws, InventorySnapshot inv)
    {
        int Files(string dir, string pattern) => Directory.Exists(dir) ? Directory.GetFiles(dir, pattern).Length : 0;
        var mapped = inv.ModsByName.Values.Count(r => File.Exists(Path.Combine(ws.CatalogDir, r.Name, r.EffectiveFingerprint + ".features.json")));
        Console.WriteLine($"  S3 maps     {mapped} of {inv.ModsByName.Count} mods have a map of their current files");
        if (Json.Read<List<Concord.Core.Map.JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) is { } scan)
        {
            var contested = scan.Count(s => Concord.Core.Map.JobScan.Real(s).Count() >= 2);
            Console.WriteLine($"  S4 ranking  {Files(Path.Combine(ws.DecisionsDir, "jobs"), "*.json")} job(s) ranked; {contested} job(s) have two or more real candidates");
        }
        Console.WriteLine($"  S5 answers  {Concord.Core.Decide.Questions.Answers(ws).Count} stored (concord ask status lists what applies)");
        var sheets = Files(Path.Combine(ws.StateDir, "sheets"), "*.json");
        Console.WriteLine($"  S6 settings {Files(Path.Combine(ws.DecisionsDir, "settings"), "*.json")} of {sheets} mods with settings have decisions");
        var installed = Directory.Exists(Path.Combine(new Instance(ws.Config.Instance).ModsDir, "Concord - " + ws.Config.Profile));
        Console.WriteLine($"  S7 delivery {(installed ? "installed" : File.Exists(Path.Combine(ws.StagingDir, "REPORT.md")) ? "built, not installed" : "not built")}");
        Console.WriteLine($"  S9 bridges  {(File.Exists(Path.Combine(ws.StagingDir, "BRIDGES.md")) ? "built in staging" : "not built")}; " +
                          $"S10 Chronicle {(File.Exists(Path.Combine(ws.StagingDir, "CHRONICLE.md")) ? "built in staging" : "not built")}");
        var baseline = Path.Combine(Concord.Core.Update.Baselines.Dir(ws), "baseline.json");
        Console.WriteLine($"  S12 updates {(File.Exists(baseline) ? "baseline accepted " + File.GetLastWriteTime(baseline).ToString("yyyy-MM-dd HH:mm") : "no baseline yet (concord update accept)")}");
    }

    /// <summary>MO2 and the game, when running (Installer.RunningBlockers); tests set what is running.</summary>
    internal static Func<List<string>> InstallBlockers = Concord.Core.Deliver.Installer.RunningBlockers;

    private static int Fail(string msg)
    {
        Console.Error.WriteLine("error: " + msg);
        return 1;
    }

    /// <summary>The key of the command's known error end (ErrorKeys), carried as "error" in the jsonl end event.</summary>
    private static string? _errorKey;

    /// <summary>Fail with a key a program reads instead of the message (jsonl end event "error"); the line stays as it was.</summary>
    private static int Fail(string msg, string key)
    {
        _errorKey = key;
        return Fail(msg);
    }

    /// <summary>The error keys of the jsonl end event (capability error-keys).</summary>
    internal static class ErrorKeys
    {
        /// <summary>saves / saves list: the profile's saves folder has no .ess yet (a new list, not a failed check).</summary>
        public const string NoSaves = "no-saves";
        /// <summary>cosave: there are saves, but none has a .skse next to it (played without SKSE): nothing to check.</summary>
        public const string NoCoSave = "no-cosave";
        /// <summary>The command refused what it was given and did not do it. Exit 2 also means "finished, with something to
        /// look at"; this key tells the two apart.</summary>
        public const string Refused = "refused";
        /// <summary>A command that writes, with no --workspace and no CONCORD_WORKSPACE: nothing was done.</summary>
        public const string NoWorkspaceNamed = "no-workspace-named";
        /// <summary>nexus find-file / dependents while offline, with no saved answer to the question.</summary>
        public const string OfflineNoAnswer = "offline-no-answer";
        /// <summary>nexus find-file / dependents: the answer is saved, but not all of it could be read (exit 1).</summary>
        public const string Incomplete = "incomplete";
    }

    /// <summary>Each name as the profile spells it. A name that is no enabled mod is reported, with the mods whose names
    /// hold it, and left out; <paramref name="unknown"/> counts them (the command then ends with exit code 1).</summary>
    /// <summary>Mod names checked against the profile's enabled mods BEFORE any slow loading: an unknown name fails at once,
    /// with the near names; null when every name is an enabled mod.</summary>
    /// <param name="layers">The game's Data and Overwrite are right answers too (a command that goes by what provides a file).</param>
    private static int? UnknownMods(Workspace ws, IEnumerable<string> names, bool layers = false)
    {
        var list = names.Where(n => !layers || n is not (VirtualData.GameLayer or VirtualData.OverwriteLayer)).ToList();
        if (list.Count == 0) return null;
        var enabled = ws.OpenProfile(new Instance(ws.Config.Instance)).EnabledModsLowToHigh();
        var set = enabled.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bad = list.Where(m => !set.Contains(m)).ToList();
        if (bad.Count == 0) return null;
        foreach (var m in bad)
        {
            var words = m.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var near = enabled.Where(k => k.Contains(m, StringComparison.OrdinalIgnoreCase) || words.Length > 0 && words.All(w => k.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(k => k.Length).Take(5).ToList();
            Console.Error.WriteLine($"error: '{m}' is not an enabled mod in this profile" +
                                    (near.Count > 0 ? $" - did you mean: {string.Join(" | ", near)}" : " - 'concord profile' lists the enabled mods"));
        }
        return 1;
    }

    private static List<string> ResolveMods(Concord.Core.Map.MapContext ctx, IEnumerable<string> names, out int unknown)
    {
        var found = new List<string>();
        unknown = 0;
        foreach (var m in names)
        {
            if (ctx.Inventory.ModsByName.Keys.FirstOrDefault(k => k.Equals(m, StringComparison.OrdinalIgnoreCase)) is { } name)
            {
                found.Add(name);
                continue;
            }
            unknown++;
            var near = ctx.Inventory.ModsByName.Keys.Where(k => k.Contains(m, StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => k.Length).Take(5).ToList();
            Console.Error.WriteLine($"error: '{m}' is not an enabled mod in this profile" +
                                    (near.Count > 0 ? $" - did you mean: {string.Join(" | ", near)}" : ""));
        }
        return found;
    }
}
