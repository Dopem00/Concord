using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Concord.Desktop.Bridge;

/// <summary>What the bridge needs from the window: posting to the page and the native pieces (pickers, the browser,
/// Explorer). The tests give it a fake; MainForm gives it the real window.</summary>
public interface IHostUi
{
    /// <summary>Sends one message to the page; callable from any thread.</summary>
    void Post(string json);
    Task<string?> PickFolderAsync(string title);
    Task<string?> PickFileAsync(string title, string fileName);
    void OpenExternal(Uri url);
    /// <summary>Opens a workspace folder in Explorer, or a report file in its default program.</summary>
    void OpenPath(string fullPath, bool folder);
    /// <summary>Closes the window, after the reply that is on its way.</summary>
    void CloseWindow();
}

public sealed class BridgeOptions
{
    public required string ConcordExe { get; init; }
    /// <summary>Arguments before the command (tests: a fake concord run through its own exe).</summary>
    public IReadOnlyList<string>? LeadingArgs { get; init; }
    public string? SettingsPath { get; init; }
    public TimeSpan StopGrace { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>A command that only reads and takes longer gives its turn to the next one; it goes on itself.</summary>
    public TimeSpan SlowRead { get; init; } = TimeSpan.FromMinutes(10);
    public string AppVersion { get; init; } = "0.1.0";
    /// <summary>What the window was started to show (Mod Organizer's Concord button), or null.</summary>
    public OpenRequest? Open { get; init; }
}

/// <summary>The bridge: one request from the page in, one reply out, events posted as they happen (Protocol). Owns the
/// window settings, the runner and its running checks, the workspace reader and watcher, the write tokens and the drops.
/// Nothing here writes outside the window's own files; every change to anything else is a concord.exe command, and the
/// ones that change more than Concord's own analysis need a confirm token.</summary>
public sealed partial class BridgeHost : IDisposable
{
    private readonly BridgeOptions _o;
    private readonly IHostUi _ui;
    private readonly ConcordRunner _runner;
    private readonly IConcordCli _cli;
    private readonly WriteTokens _tokens = new();
    private readonly Drops _drops = new();
    /// <summary>The files the user picked with pickFile, by whole path.</summary>
    private readonly ConcurrentDictionary<string, bool> _picked = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (RunHandle Handle, bool Track, List<string> Steps)> _runs = new();
    /// <summary>Runs waiting in the queue (not started yet): Stop takes them out before they start (Grok p327 note 1).</summary>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _waiting = new();
    /// <summary>Held while a run moves from _waiting to _runs and while Stop looks it up, so a Stop always finds it in one
    /// of the two (Grok p338 note 1).</summary>
    private readonly object _handover = new();
    /// <summary>Tests only: called after a queued run got its turn and before it starts.</summary>
    internal Func<string, Task>? AfterQueueTurn;
    /// <summary>One check or write at a time per window (Concord's lock would make a second one wait anyway; queued
    /// here, the page can say what it waits for). Commands without a workspace take no list lock and skip it
    /// (CommandPolicy.RunsBesideChecks).</summary>
    private readonly Lane _queue = new();
    /// <summary>The plugin check's own turn: quick checks run beside it (CommandPolicy.RunsBesidePluginCheck); every other
    /// run on the list takes this turn too, after the list queue's.</summary>
    private readonly Lane _pluginQueue = new();
    /// <summary>perf on / off one at a time, apart from the list queue (CommandPolicy.QueueOf; Grok p370).</summary>
    private readonly Lane _perfQueue = new();
    /// <summary>One run at a time, and the words for the one that runs.</summary>
    private sealed class Lane
    {
        public readonly SemaphoreSlim Turn = new(1, 1);
        public volatile string? Holder;
        public bool Busy => Turn.CurrentCount == 0;
        public string Waiting => $"waiting for {Holder ?? "the check before this one"} to finish";
    }
    /// <summary>The commands that only read (track false: status, instances, ...) have no lane. At most this many run at the same
    /// time, and one of each kind: a page that asks again while the first answer is still to come once had 355 'concord
    /// status' running (live023).</summary>
    internal const int MostReading = 6;
    private readonly SemaphoreSlim _readTurns = new(MostReading, MostReading);
    private readonly Dictionary<string, Asked> _asked = new(StringComparer.Ordinal);
    /// <summary>One kind of question: its turn, how many hold or want it, and the run that waits for the turn with the
    /// runs that get the same answer.</summary>
    private sealed class Asked
    {
        public readonly SemaphoreSlim Turn = new(1, 1);
        public int Users;
        public string? Next;
    }
    /// <summary>The runs that were asked the same while one waited: they hear all that the one says.</summary>
    private readonly ConcurrentDictionary<string, List<string>> _listeners = new();
    /// <summary>The reads that have not started: Stop takes them out. With _asked's lock.</summary>
    private readonly Dictionary<string, (Asked Asked, StepRun Kept)> _waitingReads = [];
    /// <summary>False on a small PC (4 cores or 16 GB, or less): the plugin check waits its turn like every other check.
    /// The CLI has the same rule (Concord.Core's SmallPc).</summary>
    internal bool SideBySide = Environment.ProcessorCount > 4 && GC.GetGCMemoryInfo().TotalAvailableMemoryBytes > 20_000_000_000;
    private WorkspaceWatcher? _watcher;
    /// <summary>The checks an earlier window started that still ran when this one opened: at most the plugin check and one other.</summary>
    private volatile IReadOnlyList<RunningInfo> _adopted = [];

    public WindowSettings Settings { get; }

    public BridgeHost(BridgeOptions options, IHostUi ui, IConcordCli? cli = null)
    {
        _o = options;
        _ui = ui;
        _runner = new ConcordRunner(options.ConcordExe, options.LeadingArgs);
        _cli = cli ?? new ConcordCli(_runner);
        Settings = WindowSettings.Load(options.SettingsPath);
        _firstList = Settings.Workspace == null && Settings.LoadNote == null;
        if (options.Open is { } open)
        {
            _open = open;
            // a list with notes is simply the window's list from the start; a new one goes through the setup page
            if (open.Choice is { } c && OpenRequest.Ready(c) && !OpenRequest.Same(c, Settings.Workspace))
            {
                Settings.Workspace = c;
                try { Settings.Save(options.SettingsPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        OpenWorkspace();
    }

    // ---- what another program asked the window to show (OpenRequest) ----

    private readonly object _openGate = new();
    private OpenRequest? _open;
    private bool _pageUp;

    /// <summary>A request for a window that is open: told to the page as the event "open", or with its first hello when the
    /// page is not up yet.</summary>
    public void Open(OpenRequest request)
    {
        if (Removed) return;
        lock (_openGate) { if (!_pageUp) { _open = request; return; } }
        _ui.Post(Protocol.Event("open", OpenView(request)));
    }

    /// <summary>What the page is told: the list (null: none named), whether Concord has notes for it, whether the window
    /// shows it already, and the page's route (null: none named).</summary>
    private JsonObject OpenView(OpenRequest r)
    {
        var c = r.Choice;
        return new JsonObject
        {
            ["instance"] = c?.Instance, ["profile"] = c?.Profile, ["ready"] = c != null && OpenRequest.Ready(c),
            ["same"] = OpenRequest.Same(c, Settings.Workspace), ["route"] = r.Page != null ? OpenRequest.Pages[r.Page] : null,
        };
    }

    private JsonObject? TakeOpen()
    {
        OpenRequest? r;
        lock (_openGate) { _pageUp = true; (r, _open) = (_open, null); }
        return r != null ? OpenView(r) : null;
    }

    private WorkspaceReader Reader() =>
        Settings.Workspace is { } w ? new WorkspaceReader(w.Root) : throw new BridgeError("no-workspace", "pick a Mod Organizer profile first");

    /// <summary>What reads files runs beside the window's thread, four at a time: a big file or a slow disk held up every other
    /// answer, Stop's too.</summary>
    private readonly SemaphoreSlim _reads = new(4, 4);

    private async Task<object?> Beside(Func<object?> read)
    {
        await _reads.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(read).ConfigureAwait(false); }
        finally { _reads.Release(); }
    }

    // the list of the moment the page asked: another one may be picked before the read gets its turn
    private Task<object?> ReadAsync(Func<WorkspaceReader, object?> read)
    {
        var reader = Reader();
        return Beside(() => read(reader));
    }

    /// <summary>The page's message in, the reply out. Never throws.</summary>
    public async Task<string> HandleAsync(string json)
    {
        Request r;
        try { r = Request.Parse(json); }
        catch (BridgeError e) { return Protocol.Error(null, e.Code, e.Message); }
        try
        {
            if (!Protocol.Types.Contains(r.Type)) throw new BridgeError("unknown-type", $"no message type '{r.Type}'");
            OwnGate(r.Type);
            return Protocol.Reply(r.Id, await DispatchAsync(r).ConfigureAwait(false));
        }
        catch (BridgeError e) { return Protocol.Error(r.Id, e.Code, e.Message); }
        catch (Exception e) { return Protocol.Error(r.Id, "host-error", e.GetType().Name + ": " + e.Message); }
    }

    private async Task<object?> DispatchAsync(Request r) => r.Type switch
    {
        "hello" => await HelloAsync().ConfigureAwait(false),
        "settings.get" => SettingsView(),
        "settings.set" => SetSettings(r),
        "settings.pickTool" => await PickToolAsync(r).ConfigureAwait(false),
        "settings.clearTool" => await ClearToolAsync(r).ConfigureAwait(false),
        "settings.toolOff" => await ToolOffAsync(r).ConfigureAwait(false),
        "workspace.use" => UseWorkspace(r),
        "run" => await RunAsync(r).ConfigureAwait(false),
        "run.preview" => await PreviewAsync(r).ConfigureAwait(false),
        "stop" => await StopAsync(r).ConfigureAwait(false),
        "runs.current" => await Beside(Current).ConfigureAwait(false),
        "runs.history" => await Beside(History).ConfigureAwait(false),
        "runs.remember" => await Beside(() => Remember(r)).ConfigureAwait(false),
        "runs.keep" => KeepJob(r),
        "confirm.request" => await ConfirmAsync(r).ConfigureAwait(false),
        "read" => await ReadAsync(x => x.Read(r.Need("path"))).ConfigureAwait(false),
        "list" => await ReadAsync(x => x.List(r.Str("path") ?? "")).ConfigureAwait(false),
        "openExternal" => OpenExternal(r),
        "openPath" => OpenPath(r),
        "pickFolder" => await PickFolderAsync(r).ConfigureAwait(false),
        "drop.route" => await RouteDropAsync(r).ConfigureAwait(false),
        "mo2.selectedProfile" => await Beside(() => SelectedProfile(r)).ConfigureAwait(false),
        "tools.open" => OpenToolsFolder(r),
        "logs.where" => await LogsWhereAsync().ConfigureAwait(false),
        "logs.pick" => await LogsPickAsync().ConfigureAwait(false),
        "logs.reset" => await LogsResetAsync().ConfigureAwait(false),
        "pickFile" => await PickFileAsync(r).ConfigureAwait(false),
        "own.show" => await OwnShowAsync(r).ConfigureAwait(false),
        "own.do" => await OwnDoAsync(r).ConfigureAwait(false),
        "own.close" => OwnClose(),
        _ => throw new BridgeError("unknown-type", r.Type),
    };

    // ---- hello, settings, workspace ----

    private async Task<object> HelloAsync()
    {
        var found = File.Exists(_o.ConcordExe);
        return new
        {
            protocol = Protocol.Version,
            app = _o.AppVersion,
            concord = new { exe = _o.ConcordExe, found, version = found ? await _cli.VersionAsync().ConfigureAwait(false) : null },
            capabilities = found ? (await _cli.CapabilitiesAsync().ConfigureAwait(false)).Order().ToList() : new List<string>(),
            settings = SettingsView(),
            settingsNote = Settings.LoadNote,
            running = Current(),
            jobs = KeptJobs(),
            open = TakeOpen(),
            known = TakeKnown(),
        };
    }

    private JsonObject SettingsView() => new()
    {
        ["mode"] = Settings.Mode,
        ["internet"] = Settings.Internet,
        ["houseCarl"] = Settings.HouseCarl,
        ["reSaver"] = Settings.ReSaver,
        ["showCommands"] = Settings.ShowCommands,
        ["lightTheme"] = Settings.LightTheme,
        ["largerText"] = Settings.LargerText,
        ["reduceMotion"] = Settings.ReduceMotion,
        ["checkOnStart"] = Settings.CheckOnStart,
        ["workspace"] = Protocol.ToNode(Settings.Workspace),
        ["pickedFolders"] = new JsonArray(Settings.PickedFolders.Select(p => (JsonNode)p!).ToArray()),
        ["aiApps"] = new JsonArray(Settings.AiApps.Select(p => (JsonNode)p!).ToArray()),
        ["skipped"] = new JsonArray(Settings.Skipped.Select(p => (JsonNode)p!).ToArray()),
        ["file"] = _o.SettingsPath ?? WindowSettings.DefaultPath,
    };

    private void SaveSettings()
    {
        if (Removed) return;   // a picker that was open while the data went
        Settings.Save(_o.SettingsPath);
        _ui.Post(Protocol.Event("settings.changed", SettingsView()));
    }

    private JsonObject SetSettings(Request r)
    {
        if (r.Body["patch"] is not JsonObject patch) throw new BridgeError("bad-field", "settings.set needs the object 'patch'");
        Settings.Apply(patch);
        SaveSettings();
        return SettingsView();
    }

    private async Task<JsonObject> PickToolAsync(Request r)
    {
        switch (r.Need("tool"))
        {
            case "housecarl":
                var exe = await _ui.PickFileAsync("Pick housecarl-mcp.exe (in houseCARL's server folder)", "housecarl-mcp.exe").ConfigureAwait(false);
                if (exe == null) return new JsonObject { ["cancelled"] = true };
                if (!string.Equals(Path.GetFileName(exe), "housecarl-mcp.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
                    throw new BridgeError("wrong-file", "that is not housecarl-mcp.exe");
                await RememberToolAsync("housecarl", exe).ConfigureAwait(false);
                Settings.HouseCarl = Path.GetFullPath(exe);
                break;
            case "resaver":
                var dir = await _ui.PickFolderAsync("Pick the ReSaver++ folder (the one with resaverpp-cli.exe in it)").ConfigureAwait(false);
                if (dir == null) return new JsonObject { ["cancelled"] = true };
                if (!Directory.Exists(dir)) throw new BridgeError("not-found", "that folder is not there");
                await RememberToolAsync("resaver", dir).ConfigureAwait(false);
                Settings.ReSaver = Path.GetFullPath(dir);
                break;
            default:
                // the other standalone tools (Your tools page, toolscheck020): their program file, kept only in the CLI's
                // own setting (`concord tools set`), the one `setup --json` reads
                if (!PickPrograms.TryGetValue(r.Need("tool"), out var pick)) throw new BridgeError("bad-field", $"tool is housecarl, resaver or {string.Join(", ", PickPrograms.Keys)}");
                var file = await _ui.PickFileAsync($"Pick {pick.Program} ({pick.Label})", pick.Program).ConfigureAwait(false);
                if (file == null) return new JsonObject { ["cancelled"] = true };
                if (!string.Equals(Path.GetFileName(file), pick.Program, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                    throw new BridgeError("wrong-file", $"that is not {pick.Program}");
                // the window keeps no copy of these: a concord.exe without `tools set` for them is said, not ignored
                if (!(await _cli.CapabilitiesAsync().ConfigureAwait(false)).Contains(Capability.LogsFolder))
                    throw new BridgeError("cli-too-old", $"this Concord is older than the window: it cannot remember {pick.Label} yet");
                await _cli.SetToolAsync(r.Need("tool"), file).ConfigureAwait(false);
                var view = SettingsView();
                view["path"] = Path.GetFullPath(file);
                return view;
        }
        SaveSettings();
        return SettingsView();
    }

    /// <summary>The standalone tools Set file... takes besides houseCARL and ReSaver++: `concord tools set` name -> program
    /// file (ToolFinder.Known's names and programs).</summary>
    private static readonly IReadOnlyDictionary<string, (string Program, string Label)> PickPrograms = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["ffmpeg"] = ("ffmpeg.exe", "ffmpeg"), ["pitfalls"] = ("papyrus-pitfalls.exe", "Papyrus Pitfalls"), ["7z"] = ("7z.exe", "7-Zip"),
        ["wham"] = ("nexus-api-tool.exe", "WHAM nexus-api-tool"),
    };

    /// <summary>The pick also goes to the CLI's own setting (`concord tools set`), the one `setup --json` reads: kept
    /// only in the window's settings, Settings went on saying "Not found" for ReSaver++ after "Concord remembers ..."
    /// and never "Set by you" (audit020). A folder without the program is refused with the CLI's words. A concord.exe
    /// older than the window (no logs-folder capability, the same release as these words) keeps the window-only pick.</summary>
    private async Task RememberToolAsync(string tool, string path)
    {
        if ((await _cli.CapabilitiesAsync().ConfigureAwait(false)).Contains(Capability.LogsFolder))
            await _cli.SetToolAsync(tool, path).ConfigureAwait(false);
    }

    private async Task<JsonObject> ClearToolAsync(Request r)
    {
        var tool = r.Need("tool");
        switch (tool)
        {
            case "housecarl": Settings.HouseCarl = null; break;
            case "resaver": Settings.ReSaver = null; break;
            default: if (!PickPrograms.ContainsKey(tool)) throw new BridgeError("bad-field", $"tool is housecarl, resaver or {string.Join(", ", PickPrograms.Keys)}"); break;
        }
        if ((await _cli.CapabilitiesAsync().ConfigureAwait(false)).Contains(Capability.LogsFolder))
            await _cli.ForgetToolAsync(tool).ConfigureAwait(false);
        SaveSettings();
        return SettingsView();
    }

    /// <summary>The switch "Do not use houseCARL" (concord tools off / on): the CLI keeps it, so it wins over every place where
    /// the program is found. A picked file stays in the settings for the day it is switched on again.</summary>
    private async Task<JsonObject> ToolOffAsync(Request r)
    {
        var tool = r.Need("tool");
        if (tool != "housecarl") throw new BridgeError("bad-field", "tool is housecarl");
        if (!(await _cli.CapabilitiesAsync().ConfigureAwait(false)).Contains(Capability.ToolsOff))
            throw new BridgeError("cli-too-old", "concord.exe in this folder is too old to switch houseCARL off; unpack the whole Concord zip again");
        await _cli.SwitchToolAsync(tool, r.Bool("off")).ConfigureAwait(false);
        return SettingsView();
    }

    /// <summary>A picked program that was deleted since is not named to concord.exe: it would refuse to look anywhere else.</summary>
    public static string? StillThere(string? path) => File.Exists(path) ? path : null;

    private JsonObject UseWorkspace(Request r)
    {
        var choice = WorkspaceChoice.For(r.Need("instance"), r.Need("profile"));
        if (!File.Exists(Path.Combine(choice.Instance, "ModOrganizer.ini"))) throw new BridgeError("not-mo2", $"no ModOrganizer.ini in {choice.Instance}");
        Settings.Workspace = choice;
        SaveSettings();
        (_cli as ConcordCli)?.ForgetCapabilities();
        var left = OpenWorkspace();
        return new JsonObject { ["workspace"] = Protocol.ToNode(choice), ["running"] = Protocol.ToNode(Current()), ["jobs"] = left, ["known"] = TakeKnown() };
    }

    /// <summary>The chosen workspace: a check that outlived the last window is found again (running.json), and the
    /// watcher follows its folders. A workspace that does not exist yet (before init) is watched after its first run.
    /// The answer: the checks of an earlier window that go on in this one.</summary>
    private JsonArray OpenWorkspace()
    {
        _watcher?.Dispose();
        _watcher = null;
        lock (_adoptedGate) _adopted = [];
        if (Settings.Workspace is not { } w || !Directory.Exists(w.Root)) return [];
        var left = new JsonArray();
        try
        {
            // what ended as a step of a check that goes on is told there, not as a check that ended unwatched
            var steps = LeftChecks.Read(w.Root).SelectMany(c => c.Steps).Select(s => s.RunId).ToHashSet();
            var adopted = new[] { true, false }.Select(p => RunningFile.Adopt(w.Root, p, i => steps.Contains(i.RunId) ? "ended-in-a-kept-check" : null)).OfType<RunningInfo>().ToList();
            lock (_adoptedGate) _adopted = adopted;
            left = TakeLeft(w.Root, adopted);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try { _watcher = new WorkspaceWatcher(w.Root, paths => _ui.Post(Protocol.Event("files.changed", new { paths }))); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
        return left;
    }

    // ---- runs ----

    private async Task<RunContext> ContextAsync(Request r) => new()
    {
        Workspace = Settings.Workspace,
        // Ask me each time: online only when the page's Nexus question got "Allow this time" for this run (DESIGN 8)
        Online = Settings.Internet == "allow" || (Settings.Internet == "ask" && r.Bool("allowNexusOnce")),
        HouseCarl = StillThere(Settings.HouseCarl),
        ReSaver = Settings.ReSaver,
        Capabilities = await _cli.CapabilitiesAsync().ConfigureAwait(false),
    };

    /// <summary>pickFile kind: the dialog's title, its pattern and the endings taken.</summary>
    private static readonly IReadOnlyDictionary<string, (string Title, string Pattern)> PickKinds = new Dictionary<string, (string, string)>
    {
        ["recipe"] = ("Pick the recipe file your AI app wrote (.json)", "*.json"),
        ["plugin"] = ("Pick the plugin file (.esp, .esm, .esl)", "*.esp;*.esm;*.esl"),
        ["map"] = ("Pick the FormID map (.csv)", "*.csv"),
        // a helper program's download: only looked into (tools install --dry-run) until the person presses Install
        ["archive"] = ("Pick the program's zip (.zip, .7z, .rar)", "*.zip;*.7z;*.rar"),
        ["settings"] = ("Pick a settings file (.json, .ini, .toml, .yaml, .xml)", "*.json;*.ini;*.toml;*.yaml;*.yml;*.xml"),
    };

    private async Task<object> PickFileAsync(Request r)
    {
        var kind = r.Need("kind");
        if (!PickKinds.TryGetValue(kind, out var k)) throw new BridgeError("bad-field", $"no file kind '{kind}'");
        var file = await _ui.PickFileAsync(k.Title, k.Pattern).ConfigureAwait(false);
        if (file == null) return new { cancelled = true };
        file = Path.GetFullPath(file);
        if (!File.Exists(file) || !k.Pattern.Split(';').Any(p => file.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase)))
            throw new BridgeError("wrong-file", $"pick a file that ends in {k.Pattern.Replace("*", "").Replace(";", ", ")}");
        _picked[file] = true;
        return new { path = file };
    }

    /// <summary>A recipe, plugin or settings line may name only files the user picked in this window's file dialog: a changed page
    /// cannot point Concord at another file.</summary>
    private void OnlyPickedFiles(IReadOnlyList<string> args)
    {
        if (CommandPolicy.PickedFiles(args).FirstOrDefault(f => !_picked.ContainsKey(f)) is { } other)
            throw new BridgeError("refused", $"{other} was not picked in this window: pick the file again");
    }

    private async Task<object> PreviewAsync(Request r)
    {
        var args = r.Strings("args");
        OnlyPickedFiles(args);
        var ctx = await ContextAsync(r).ConfigureAwait(false);
        var (argv, env) = CommandPolicy.Build(args, ctx);
        return new { exe = _o.ConcordExe, argv, env, online = ctx.Online, needsToken = CommandPolicy.NeedsToken(args) };
    }

    private async Task<object> ConfirmAsync(Request r)
    {
        var args = r.Strings("args");
        OnlyPickedFiles(args);
        if (!CommandPolicy.NeedsToken(args)) throw new BridgeError("not-a-write", "this command needs no confirm; run it directly");
        // the command must be one the window would run, before the dialog promises it
        var (argv, _) = CommandPolicy.Build(args, await ContextAsync(r).ConfigureAwait(false));
        return new { token = _tokens.Issue(args), argv, expiresInSec = (int)WriteTokens.Life.TotalSeconds };
    }

    private async Task<object> RunAsync(Request r)
    {
        var args = r.Strings("args");
        OnlyPickedFiles(args);
        var key = r.Str("job") is { Length: > 0 } job ? StepKey(job, r.Body["step"]?.ToString()) : null;
        if (key != null && _steps.TryGetValue(key, out var was)) return was.Again();
        var write = CommandPolicy.NeedsToken(args);
        // the command line first: a refused one (no list yet, ...) does not use up the confirm (Grok p327 note 2)
        var ctx = await ContextAsync(r).ConfigureAwait(false);
        var (argv, env) = CommandPolicy.Build(args, ctx);
        if (r.Bool("patient")) env["CONCORD_HC_WAIT_S"] = "3600";
        if (write && !_tokens.Consume(r.Str("token"), args))
            throw new BridgeError("needs-confirm", $"'concord {args[0]}' changes something; it runs only from its confirm dialog");
        var track = r.Bool("track") || write;
        var steps = r.Body["steps"] is JsonArray ? r.Strings("steps") : [];
        var runId = ConcordRunner.NewId();
        var root = CommandPolicy.TakesNoWorkspace(args) ? null : Settings.Workspace?.Root;
        // a tracked run waits in its queue: list commands in the list queue; the plugin check in its own, with the quick
        // checks beside it; perf on / off in their own, so they start beside a check but never beside each other; the other
        // commands without a workspace in none
        Lane[] lanes = !track ? [] : CommandPolicy.QueueOf(args) switch
        {
            RunQueue.Perf => [_perfQueue],
            RunQueue.Plugins => SideBySide ? [_pluginQueue] : [_queue, _pluginQueue],
            RunQueue.List => CommandPolicy.RunsBesidePluginCheck(args) ? [_queue] : [_queue, _pluginQueue],
            _ => [],
        };
        var waiting = lanes.FirstOrDefault(l => l.Busy)?.Waiting;
        var kept = new StepRun { RunId = runId, Argv = argv, Online = ctx.Online, Waiting = waiting };
        if (key != null && r.Body["step"] is JsonValue at && at.TryGetValue<int>(out var number)) kept.Of = (r.Str("job")!, number);
        // the page before and the new one asked at the same moment: one run
        if (key != null && !_steps.TryAdd(key, kept)) return _steps[key].Again();
        if (track) _waiting[runId] = new CancellationTokenSource();
        else return Ask(kept, env, root);
        _ = Task.Run(() => DriveAsync(runId, argv, env, root, track, lanes, CommandPolicy.NameOf(args), steps, kept));
        return new { runId, argv, online = ctx.Online, queued = waiting != null, waiting };
    }

    /// <summary>A command that only reads. The same question as one that still waits gets that one's answer; the same as one
    /// that runs waits for it and is asked once more, because the files may have changed since that one read them.</summary>
    private object Ask(StepRun kept, Dictionary<string, string?> env, string? root)
    {
        var kind = string.Join('\n', kept.Argv) + "\n\n" + string.Join('\n', env.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key}={e.Value}"));
        Asked asked;
        lock (_asked)
        {
            if (!_asked.TryGetValue(kind, out asked!)) _asked[kind] = asked = new Asked();
            if (asked.Next is { } next)
            {
                _listeners.GetOrAdd(next, _ => []).Add(kept.RunId);
                _waitingReads[kept.RunId] = (asked, kept);
                kept.Waiting = SameAsked;
            }
            else
            {
                asked.Users++;
                asked.Next = kept.RunId;
                _waitingReads[kept.RunId] = (asked, kept);
                kept.Waiting = asked.Users > 1 ? SameAsked : _readTurns.CurrentCount == 0 ? ManyAsked : null;
                _ = Task.Run(() => AskAsync(kind, asked, kept, env, root));
            }
        }
        return new { runId = kept.RunId, argv = kept.Argv, online = kept.Online, queued = kept.Waiting != null, waiting = kept.Waiting };
    }

    private const string SameAsked = "waiting for the same question asked before";
    private static readonly string ManyAsked = $"waiting: Concord answers {MostReading} questions at the same time";

    private async Task AskAsync(string kind, Asked asked, StepRun kept, Dictionary<string, string?> env, string? root)
    {
        var (mine, turn) = (false, false);
        try
        {
            async Task Get(SemaphoreSlim s, string why)
            {
                if (await s.WaitAsync(0).ConfigureAwait(false)) return;
                PostToAll(kept.RunId, id => Protocol.Event("run.waiting", new { runId = id, reason = "queued", line = why }));
                await s.WaitAsync().ConfigureAwait(false);
            }
            await Get(asked.Turn, SameAsked).ConfigureAwait(false);
            mine = true;
            await Get(_readTurns, ManyAsked).ConfigureAwait(false);
            turn = true;
            // from here on it reads the files: who asks now is asked for anew
            lock (_asked)
            {
                if (!_waitingReads.Remove(kept.RunId)) return;
                if (_listeners.TryGetValue(kept.RunId, out var same)) foreach (var id in same) _waitingReads.Remove(id);
                asked.Next = null;
            }
            await DriveAsync(kept.RunId, kept.Argv, env, root, false, [], "", [], kept).WaitAsync(_o.SlowRead).ConfigureAwait(false);
        }
        catch (TimeoutException) { } // it still runs and says its end itself; the others need not wait for it
        finally
        {
            if (turn) _readTurns.Release();
            if (mine) asked.Turn.Release();
            lock (_asked)
            {
                if (asked.Next == kept.RunId) asked.Next = null;
                if (--asked.Users == 0) _asked.Remove(kind);
            }
        }
    }

    /// <summary>Stops a read that has not started. One whose answer others wait for too is asked all the same.</summary>
    private bool StopWaitingRead(string id)
    {
        StepRun kept;
        lock (_asked)
        {
            if (!_waitingReads.TryGetValue(id, out var w)) return false;
            if (w.Asked.Next == id)
            {
                if (_listeners.TryGetValue(id, out var same) && same.Count > 0) return false;
                w.Asked.Next = null;
            }
            else if (w.Asked.Next is { } next && _listeners.TryGetValue(next, out var with)) with.Remove(id);
            _waitingReads.Remove(id);
            kept = w.Kept;
        }
        PostStoppedBeforeStart(kept);
        return true;
    }

    /// <summary>One event for a run and for every run that gets the same answer; the last one ends the listening.</summary>
    private void PostToAll(string runId, Func<string, string> make, bool last = false)
    {
        _ui.Post(make(runId));
        if (!(last ? _listeners.TryRemove(runId, out var more) : _listeners.TryGetValue(runId, out more))) return;
        string[] ids;
        lock (_asked) ids = [.. more];
        foreach (var id in ids) _ui.Post(make(id));
    }

    private async Task DriveAsync(string runId, List<string> argv, Dictionary<string, string?> env, string? root, bool track, Lane[] lanes, string name, List<string> steps, StepRun kept)
    {
        var held = new List<Lane>();
        if (lanes.Length > 0)
        {
            var wait = _waiting.TryGetValue(runId, out var cts) ? cts.Token : CancellationToken.None;
            try
            {
                // always the list queue first, then the plugin check's: two runs never wait for each other
                foreach (var lane in lanes)
                {
                    if (!await lane.Turn.WaitAsync(0).ConfigureAwait(false))
                    {
                        kept.Waiting = lane.Waiting;
                        _ui.Post(Protocol.Event("run.waiting", new { runId, reason = "queued", line = kept.Waiting }));
                        await lane.Turn.WaitAsync(wait).ConfigureAwait(false);
                    }
                    lane.Holder = name;
                    held.Add(lane);
                }
            }
            catch (OperationCanceledException)
            {
                // stopped while it waited: it never started
                GiveBack(held);
                _waiting.TryRemove(runId, out _);
                PostStoppedBeforeStart(kept);
                return;
            }
            if (AfterQueueTurn is { } hook) await hook(runId).ConfigureAwait(false);
        }
        try
        {
            RunHandle h;
            // the run stays in _waiting until it is in _runs; a Stop that came after its turn was given still keeps it
            // from starting (Grok p338 note 1)
            lock (_handover)
            {
                if (track)
                {
                    _waiting.TryRemove(runId, out var cts);
                    if (cts?.IsCancellationRequested == true)
                    {
                        PostStoppedBeforeStart(kept);
                        return;
                    }
                }
                var began = DateTime.UtcNow;
                try { h = _runner.Start(argv, env, root, OnRunEvent, runId); }
                catch (BridgeError e)
                {
                    kept.End = new { runId, code = -1, outcome = Outcome.Failed, errorKey = e.Code, errorLine = e.Message };
                    PostToAll(runId, id => Protocol.Event("run.exit", new { runId = id, code = -1, outcome = Outcome.Failed, errorKey = e.Code, errorLine = e.Message }), last: true);
                    return;
                }
                _runs[runId] = (h, track, steps);
                kept.Clock = Stopwatch.StartNew();
                if (LeftIn(kept) is { } at) LeftChecks.Started(at.Root, at.Key, at.Step, runId, began);
            }
            // the note first: a window closed the moment the page knows of the run is found again by the next one, which would else start it twice
            if (track && root != null)
                TryWriteRunning(root, new RunningInfo { RunId = runId, Pid = h.Pid, StartTicks = h.StartTicks, Argv = argv, Steps = steps, Started = DateTime.Now.ToString("s") });
            PostToAll(runId, id => Protocol.Event("run.started", new { runId = id, pid = h.Pid, argv }));
            var res = await h.Completion.ConfigureAwait(false);
            // the same fields as the event run.exit
            kept.End = new { runId, code = res.Code, outcome = res.Outcome, errorKey = res.ErrorKey, errorLine = res.ErrorLine, seconds = Math.Round(res.Took.TotalSeconds, 1), tail = res.Tail ?? [] };
            if (res.Outcome is Outcome.Ok or Outcome.Warnings && LeftIn(kept) is { } done) LeftChecks.Done(done.Root, done.Key, done.Step, res.Took.TotalSeconds);
            else if (res.Outcome == Outcome.Failed && LeftIn(kept) is { } ended) LeftChecks.Failed(ended.Root, ended.Key, ended.Step);
            if (track && root != null && RunningFile.Of(root, runId) is { } info)
                try { RunningFile.Finish(root, info, res.Outcome, res.Code); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            // init made the workspace: watch it from now on
            if (_watcher == null && root != null && Directory.Exists(root)) HandOver(OpenWorkspace());
        }
        finally
        {
            _runs.TryRemove(runId, out _);
            GiveBack(held);
        }
    }

    private static void GiveBack(List<Lane> held)
    {
        foreach (var lane in held)
        {
            lane.Holder = null;
            lane.Turn.Release();
        }
    }

    private void PostStoppedBeforeStart(StepRun kept)
    {
        kept.End = new { runId = kept.RunId, code = -1, outcome = Outcome.Stopped, errorKey = (string?)null, errorLine = "stopped before it started", seconds = 0.0, tail = Array.Empty<string>() };
        _ui.Post(Protocol.Event("run.exit", kept.End));
    }

    // ---- a new page in the place of one that answers no more (PageGuard): it goes on with the checks of the one before ----

    /// <summary>One step of a check the page told about (runs.keep): the page asks for the step, and a new page that asks for
    /// it again gets this run and how far it is, not a second one.</summary>
    private sealed class StepRun
    {
        public required string RunId;
        public required List<string> Argv;
        public bool Online;
        public volatile string? Waiting;
        public volatile Stopwatch? Clock;
        /// <summary>The check it is a step of, and which.</summary>
        public (string Job, int Step)? Of;
        /// <summary>How long it had run when this window opened.</summary>
        public double Before;
        /// <summary>What the event run.exit said; null while it waits or runs.</summary>
        public volatile object? End;

        public object Again()
        {
            var (end, clock) = (End, Clock);
            var queued = end == null && clock == null;
            return new
            {
                runId = RunId, argv = Argv, online = Online, queued, waiting = queued ? Waiting : null,
                was = new { state = end != null ? "ended" : queued ? "queued" : "running", seconds = Math.Round(Before + (clock?.Elapsed.TotalSeconds ?? 0), 1), end },
            };
        }
    }

    private readonly ConcurrentDictionary<string, StepRun> _steps = new();
    /// <summary>The checks that are not over, as the page started them; oldest first.</summary>
    private readonly List<(string Key, JsonObject Job, string? Left)> _jobs = [];

    private static string StepKey(string job, string? step) => job + "\n" + step;

    /// <summary>The page tells about a check before its first step and once more when it is over.</summary>
    private object KeepJob(Request r)
    {
        var key = r.Need("key");
        var kept = false;
        lock (_jobs)
        {
            if (r.Bool("over")) foreach (var j in _jobs) if (j.Key == key && j.Left != null) LeftChecks.Over(j.Left, key);
            _jobs.RemoveAll(j => j.Key == key);
            if (!r.Bool("over"))
            {
                var w = r.Body["tokens"] == null && !Removed ? Settings.Workspace : null;
                kept = w != null && LeftChecks.Keep(w.Root, key, r.Body["job"] as JsonObject, LeftChecks.ListOf(w));
                _jobs.Add((key, new JsonObject { ["key"] = key, ["job"] = r.Body["job"]?.DeepClone(), ["online"] = r.Bool("online"), ["tokens"] = r.Body["tokens"]?.DeepClone() },
                    kept ? w!.Root : null));
            }
            else foreach (var k in _steps.Keys.Where(k => k.StartsWith(key + "\n", StringComparison.Ordinal))) _steps.TryRemove(k, out _);
        }
        return new { kept };
    }

    /// <summary>Where the step's check is kept for the next start; null when it is not.</summary>
    private (string Root, string Key, int Step)? LeftIn(StepRun run)
    {
        if (run.Of is not { } of) return null;
        lock (_jobs) return _jobs.FirstOrDefault(j => j.Key == of.Job).Left is { } root ? (root, of.Job, of.Step) : null;
    }

    // ---- a check whose window was closed: the next one goes on with it, the same way a new page does ----

    /// <summary>The runs an earlier window started as steps of such a check, by their id; true once Stop was pressed.</summary>
    private readonly ConcurrentDictionary<string, bool> _leftRuns = new();

    /// <summary>The checks this list's last window did not see the end of become checks of this one: a step that is done is
    /// answered at once, one that still runs is waited for, and the others start when the page asks for them. When the list
    /// changed since, every step is missing. They ask
    /// Nexus nothing unless the Internet setting allows it: the yes was given to the earlier window.</summary>
    private JsonArray TakeLeft(string root, IReadOnlyList<RunningInfo> running)
    {
        var taken = new JsonArray();
        lock (_jobs)
        {
            var list = Settings.Workspace is { } here ? LeftChecks.ListOf(here) : null;
            foreach (var check in LeftChecks.Read(root))
            {
                if (_jobs.Any(j => j.Key == check.Key) || LeftChecks.DrivenElsewhere(check)) continue;
                var old = LeftChecks.Old(check, list);
                var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fff") + "Z";
                var job = (JsonObject)check.Job.DeepClone();
                var key = $"{job["id"]}|{now}";
                job["started"] = now;
                job["offline"] = Settings.Internet != "allow";
                var missing = new JsonArray();
                for (var i = 0; i < check.Steps.Count; i++)
                {
                    var s = check.Steps[i];
                    var info = s.Done ? null : running.FirstOrDefault(a => a.RunId == s.RunId);
                    if (info != null)
                    {
                        var kept = new StepRun { RunId = info.RunId, Argv = info.Argv, Of = (key, i), Clock = Stopwatch.StartNew(), Before = (DateTime.UtcNow - (s.Started ?? DateTime.UtcNow)).TotalSeconds };
                        _leftRuns[info.RunId] = false;
                        _steps[StepKey(key, i.ToString())] = kept;
                        _ = Task.Run(() => WaitLeftAsync(kept, info, root, s, old));
                        // what it writes is about the list before, also for the start after this one
                        if (old) check.Steps[i] = s with { Started = null };
                    }
                    else if (old && (s.Done || LeftChecks.Made(root, s) is not null)) check.Steps[i] = new LeftChecks.Step(s.Args, null, null, false, 0);
                    else if (s.Done || LeftChecks.Made(root, s) is not null)
                    {
                        var took = s.Done ? s.Seconds : (LeftChecks.Made(root, s)!.Value - s.Started!.Value).TotalSeconds;
                        check.Steps[i] = s with { Done = true, Seconds = took };
                        var id = s.RunId ?? ConcordRunner.NewId();
                        _steps[StepKey(key, i.ToString())] = new StepRun { RunId = id, Argv = s.Args, Of = (key, i), End = LeftEnd(id, Outcome.Ok, took) };
                        continue;
                    }
                    else if (!old && s.Tries >= LeftChecks.TriesAlone)
                    {
                        var id = s.RunId ?? ConcordRunner.NewId();
                        _steps[StepKey(key, i.ToString())] = new StepRun { RunId = id, Argv = s.Args, Of = (key, i), End = LeftEnd(id, Outcome.Failed, 0) };
                    }
                    else if (old) check.Steps[i] = s with { Started = null, Tries = 0 };
                    missing.Add(i);
                }
                job["left"] = null;
                job["resumed"] = missing;
                LeftChecks.Replace(root, check.Key, check with { Key = key, Owner = LeftChecks.Me(), List = list });
                var entry = new JsonObject { ["key"] = key, ["job"] = job, ["online"] = false, ["tokens"] = null };
                _jobs.Add((key, entry, root));
                taken.Add(entry.DeepClone());
            }
        }
        return taken;
    }

    /// <summary>again: the page asks for the step once more, and it starts anew.</summary>
    private static object LeftEnd(string runId, string outcome, double seconds, bool again = false) => new
    {
        runId, code = outcome == Outcome.Ok ? 0 : 1, outcome, errorKey = again ? "again" : outcome == Outcome.Failed ? "started-twice" : null,
        errorLine = outcome == Outcome.Failed ? "This step was started twice and ended without a result. Press Try again to start it once more." : null,
        seconds = Math.Round(seconds, 1), tail = Array.Empty<string>(),
    };

    /// <summary>A step an earlier window started: nothing of it can be heard, so its result files say how it ended.</summary>
    private async Task WaitLeftAsync(StepRun kept, RunningInfo info, string root, LeftChecks.Step step, bool old)
    {
        using (var p = RunningFile.Find(info))
            if (p != null) await p.WaitForExitAsync().ConfigureAwait(false);
        var outcome = _leftRuns.GetValueOrDefault(info.RunId) ? Outcome.Stopped : !old && LeftChecks.Made(root, step) != null ? Outcome.Ok : Outcome.Failed;
        var took = kept.Before + kept.Clock!.Elapsed.TotalSeconds;
        if (outcome == Outcome.Ok && LeftIn(kept) is { } at) LeftChecks.Done(at.Root, at.Key, at.Step, took);
        if (RunningFile.Of(root, info.RunId) is { } file)
            try { RunningFile.Finish(root, file, outcome, null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var again = outcome == Outcome.Failed && (old || step.Tries < LeftChecks.TriesAlone);
        if (again && kept.Of is { } of) _steps.TryRemove(StepKey(of.Job, of.Step.ToString()), out _);
        kept.End = LeftEnd(info.RunId, outcome, took, again);
        PostToAll(info.RunId, _ => Protocol.Event("run.exit", kept.End), last: true);
    }

    /// <summary>The list was opened again without a question of the page's: it is told of the checks that go on.</summary>
    private void HandOver(JsonArray left)
    {
        if (left.Count > 0) _ui.Post(Protocol.Event("jobs.left", new { jobs = left }));
    }

    private JsonArray KeptJobs()
    {
        lock (_jobs) return new JsonArray(_jobs.Select(j => j.Job.DeepClone()).ToArray());
    }

    private static void TryWriteRunning(string root, RunningInfo info)
    {
        try { RunningFile.Write(root, info); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void OnRunEvent(RunEvent e)
    {
        switch (e)
        {
            case RunEvent.Output o:
                PostToAll(o.RunId, id => Protocol.Event("run.output", new { runId = id, stream = o.Stream, line = o.Line }));
                break;
            case RunEvent.Progressed p:
                PostToAll(p.RunId, id => Protocol.Event("run.progress", new { runId = id, step = p.Line.Step, done = p.Line.Done, total = p.Line.Total, elapsedS = p.Line.ElapsedS, part = p.Line.Part, etaS = p.Line.EtaS }));
                if (_runs.TryGetValue(p.RunId, out var run) && run.Track && run.Handle.WorkspaceRoot is { } root &&
                    RunningFile.Of(root, p.RunId) is { } info && info.Step != p.Line.Step)
                    TryWriteRunning(root, info with { Step = p.Line.Step });
                break;
            case RunEvent.Waiting w:
                PostToAll(w.RunId, id => Protocol.Event("run.waiting", new { runId = id, reason = "workspace-lock", line = w.Line }));
                break;
            case RunEvent.Exited x:
                PostToAll(x.RunId, id => Protocol.Event("run.exit", new
                {
                    runId = id, code = x.Result.Code, outcome = x.Result.Outcome, errorKey = x.Result.ErrorKey,
                    errorLine = x.Result.ErrorLine, seconds = Math.Round(x.Result.Took.TotalSeconds, 1), tail = x.Result.Tail ?? [],
                }), last: true);
                break;
        }
    }

    /// <summary>How long Stop waits before it ends the program by force. A helper program that is just being changed over
    /// comes to its end first (ToolUpdate holds Stop back for that moment: a test start, then a few renames).</summary>
    internal static TimeSpan Grace(IReadOnlyList<string> argv, TimeSpan usual) =>
        argv.Count > 1 && argv[0] == "tools" && argv[1] is "update" or "back" ? usual * 12 : usual;

    private async Task<object> StopAsync(Request r)
    {
        var id = r.Need("runId");
        // a stopped check does not come back, also when the window is closed before the step has ended
        if (_steps.Values.FirstOrDefault(s => s.RunId == id) is { } step && LeftIn(step) is { } left) LeftChecks.Over(left.Root, left.Key);
        (RunHandle Handle, bool Track, List<string> Steps) run;
        lock (_handover)
        {
            if (_waiting.TryGetValue(id, out var queued))
            {
                queued.Cancel();
                return new { runId = id, result = "dequeued" };
            }
            if (!_runs.TryGetValue(id, out run)) run = default;
        }
        if (StopWaitingRead(id)) return new { runId = id, result = "dequeued" };
        if (run.Handle != null) return new { runId = id, result = await run.Handle.StopAsync(Grace(run.Handle.Argv, _o.StopGrace)).ConfigureAwait(false) };
        if (_adopted.FirstOrDefault(x => x.RunId == id) is { } a && Settings.Workspace is { } w)
        {
            _leftRuns.TryUpdate(id, true, false);
            var result = await RunningFile.StopAdoptedAsync(w.Root, a, Grace(a.Argv, _o.StopGrace)).ConfigureAwait(false);
            Drop(a);
            return new { runId = id, result };
        }
        return new { runId = id, result = "ended" };
    }

    private object Current() => new
    {
        runs = _runs.Values.Select(x => new { runId = x.Handle.Id, pid = x.Handle.Pid, argv = x.Handle.Argv, track = x.Track }).ToList(),
        // a check started by an earlier window that is still running: shown on Running, Stop reaches it
        adopted = AdoptedStillRunning() is { } adopted ? Protocol.ToNode(adopted) : null,
        // another Concord writing this list (an AI app's job, a CLI run): a page says "busy: <holder>" at once instead of
        // waiting silently behind the lock (AI test 21 Dec, finding 4)
        busy = Settings.Workspace?.Root is { } root ? Busy(root) : null,
    };

    /// <summary>The adopted check while its process lives. Once it is gone (it ended with no window watching), its
    /// running.json moves to finished\ and it is no longer reported, so the page's poll ends its job (review C12: it
    /// showed as running for ever).</summary>
    private RunningInfo? AdoptedStillRunning()
    {
        foreach (var a in _adopted)
        {
            if (_leftRuns.ContainsKey(a.RunId)) continue;   // a step of a check that goes on (TakeLeft)
            if (RunningFile.IsAlive(a)) return a;
            if (Settings.Workspace is { } w && RunningFile.Of(w.Root, a.RunId) is { } info)
                try { RunningFile.Finish(w.Root, info, null, null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Drop(a);
        }
        return null;
    }

    private readonly object _adoptedGate = new();

    // taken out of the list as it is now: another profile may have been picked meanwhile
    private void Drop(RunningInfo a) { lock (_adoptedGate) _adopted = _adopted.Where(x => x != a).ToList(); }

    /// <summary>Who holds the workspace's write lock (state\.write.lock, its holder line in .write.lock.who; checks that hold
    /// it shared have a lock and a line of their own), or null when nobody does. The same file convention Concord.Core's WorkspaceLock uses; no lock is taken.</summary>
    internal static object? Busy(string root)
    {
        var state = Path.Combine(root, "state");
        if (!Taken(Path.Combine(state, ".write.lock"))) return null;
        var checks = new[] { ".hccheck.lock", ".check.lock" }.Select(f => Path.Combine(state, f)).Where(Taken).Select(Who).OfType<string>().ToList();
        var who = checks.Count > 0 ? string.Join(" and ", checks) : Who(Path.Combine(state, ".write.lock"));
        return new { held = true, holder = string.IsNullOrEmpty(who) ? null : who, line = "busy: " + (string.IsNullOrEmpty(who) ? "another Concord is writing this list" : who) };
    }

    // asked with write access: a shared holder refuses that too
    private static bool Taken(string path)
    {
        try { using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete); return false; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException) { return false; }
        catch (IOException) { return true; }
    }

    private static string? Who(string path)
    {
        try { return File.ReadAllText(path + ".who").Trim() is { Length: > 0 } t ? t : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The finished checks the window keeps over a restart (no-AI test 21 Dec: "Finished today" was empty after a
    /// close + start though four had run, while the page promised "the next start shows the result"): the jobs the page
    /// remembered (gui\history.json, newest last) and the runs that ended while no window watched (gui\finished\,
    /// outcome ended-unwatched), both of the last two days; and each step's last times, however old.</summary>
    private object History()
    {
        var root = Settings.Workspace?.Root;
        if (root == null) return new { jobs = new JsonArray(), unwatched = new JsonArray(), times = new JsonObject() };
        lock (_history) return new { jobs = RunHistory.Read(root), unwatched = RunHistory.Unwatched(root), times = RunHistory.Times(root) };
    }

    /// <summary>One read or write of the kept checks at a time.</summary>
    private readonly object _history = new();

    private object Remember(Request r)
    {
        var root = Settings.Workspace?.Root ?? throw new BridgeError("no-workspace", "no list is open");
        if (r.Body["job"] is not JsonObject job) throw new BridgeError("bad-field", "'runs.remember' needs the object field 'job'");
        lock (_history) return new { kept = RunHistory.Remember(root, job) };
    }

    // ---- links, files ----

    private object OpenExternal(Request r)
    {
        if (!Links.IsAllowed(r.Str("url"), out var uri)) throw new BridgeError("link-refused", "the window opens only Nexus, GitHub, LOOT, .NET, SKSE, ffmpeg, 7-Zip, git and the Creation Kit's Steam pages");
        _ui.OpenExternal(uri!);
        return new { opened = uri!.AbsoluteUri };
    }

    private static readonly IReadOnlySet<string> OpenableFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".md", ".txt", ".log", ".json", ".jsonl", ".csv" };

    private object OpenPath(Request r)
    {
        var rel = r.Str("path") ?? "";
        var full = Reader().Resolve(rel);
        if (Directory.Exists(full)) _ui.OpenPath(full, folder: true);
        else if (File.Exists(full) && OpenableFiles.Contains(Path.GetExtension(full))) _ui.OpenPath(full, folder: false);
        else if (File.Exists(full)) throw new BridgeError("refused", "the window opens reports and folders only");
        else throw new BridgeError("not-found", $"'{rel}' does not exist");
        return new { opened = rel };
    }

    /// <summary>Folders inside Concord's tools folder (beside concord.exe) the page may open: one per tool.</summary>
    private static readonly IReadOnlyDictionary<string, string> ToolFolders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["housecarl"] = "houseCARL", ["resaver"] = "ReSaver++", ["resaverpp"] = "ReSaver++", ["ffmpeg"] = "ffmpeg",
        ["7z"] = "7-Zip", ["wham"] = "WHAM nexus-api-tool", ["pitfalls"] = "Papyrus Pitfalls",
    };

    /// <summary>The folder people unzipped: above app\ in the download (the same rule as Concord.Core's ToolFinder.HomeOf).</summary>
    internal static string HomeOf(string programDir) =>
        string.Equals(Path.GetFileName(programDir), "app", StringComparison.OrdinalIgnoreCase)
        && Path.GetDirectoryName(programDir) is { Length: > 0 } above && File.Exists(Path.Combine(above, "concord.exe")) ? above : programDir;

    private string ToolsDir => Path.Combine(HomeOf(Path.GetDirectoryName(Path.GetFullPath(_o.ConcordExe))!), "tools");

    /// <summary>Opens Concord's tools folder (or one tool's folder in it) in Explorer: only there, never a path the page
    /// names (web A's H1). The tools folder is made when it is missing, so the person can unzip a tool into it.</summary>
    private object OpenToolsFolder(Request r)
    {
        var tools = ToolsDir;
        var tool = r.Str("tool");
        string? sub = null;
        if (tool is { Length: > 0 } && !ToolFolders.TryGetValue(tool, out sub)) throw new BridgeError("bad-field", $"tool is one of {string.Join(", ", ToolFolders.Keys)}");
        Directory.CreateDirectory(tools);
        var open = sub != null && Directory.Exists(Path.Combine(tools, sub)) ? Path.Combine(tools, sub) : tools;
        _ui.OpenPath(open, folder: true);
        return new { path = open };
    }

    private object SelectedProfile(Request r)
    {
        var instance = r.Str("instance") ?? Settings.Workspace?.Instance ?? throw new BridgeError("no-workspace", "no instance given");
        var profile = new Mo2Ini(Path.GetDirectoryName(Path.GetFullPath(_o.ConcordExe))!).SelectedProfile(instance);
        var want = Settings.Workspace?.Profile;
        return new { instance, profile, workspaceProfile = want, matches = want == null ? (bool?)null : string.Equals(profile, want, StringComparison.OrdinalIgnoreCase) };
    }

    // ---- the game logs folder (Settings > Game logs folder): the CLI's own setting, so the command line, the AI apps and
    // this window read the same folder ----

    private Task<JsonObject> LogsWhereAsync() => _cli.LogsWhereAsync(Settings.Workspace?.Root is { } root && Directory.Exists(root) ? root : null);

    private async Task<JsonObject> LogsPickAsync()
    {
        var dir = await _ui.PickFolderAsync(@"Pick the folder the game writes its logs to (My Games\Skyrim Special Edition, for Skyrim VR My Games\Skyrim VR, or the SKSE folder in it)").ConfigureAwait(false);
        if (dir == null) return new JsonObject { ["cancelled"] = true };
        return await SetLogsAsync(dir, "picked").ConfigureAwait(false);
    }

    private async Task<JsonObject> SetLogsAsync(string path, string how)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) throw new BridgeError("not-found", "that folder is not there");
        await _cli.SetLogsAsync(path).ConfigureAwait(false);
        return new JsonObject { ["target"] = "logs", ["how"] = how, ["path"] = path, ["logs"] = await LogsWhereAsync().ConfigureAwait(false) };
    }

    private async Task<JsonObject> LogsResetAsync()
    {
        await _cli.ResetLogsAsync().ConfigureAwait(false);
        return await LogsWhereAsync().ConfigureAwait(false);
    }

    // ---- folders: pick and drop ----

    private async Task<object> PickFolderAsync(Request r)
    {
        // Already installed? Show Concord its folder: the same answers as a drop on that row
        if (r.Need("target") is var way && way.StartsWith("settool:", StringComparison.Ordinal))
        {
            var kind = ToolDrop.Get(way[8..]) ?? throw new BridgeError("bad-field", "a tool's folder is settool:<tool> (" + string.Join(", ", ToolDrop.Known.Select(k => k.Name)) + ")");
            var folder = await _ui.PickFolderAsync($"Pick the folder of {kind.Label} (the one with {kind.Program} in it)").ConfigureAwait(false);
            if (folder == null) return new { cancelled = true };
            return await SetDroppedToolAsync(folder, kind.Name, "picked").ConfigureAwait(false);
        }
        var target = Target(r);
        var path = await _ui.PickFolderAsync("Pick the Mod Organizer folder (the one with ModOrganizer.exe in it)").ConfigureAwait(false);
        if (path == null) return new { cancelled = true };
        return await CheckAndRememberAsync(path, target, "picked").ConfigureAwait(false);
    }

    private static string Target(Request r)
    {
        var t = r.Need("target");
        return t is "setup" or "settings" or "logs" or "none" ? t : throw new BridgeError("bad-field", "target is setup, settings, logs or none");
    }

    /// <summary>The standalone tools a drop zone can take a zip for (`concord tools install`'s names).</summary>
    private static readonly HashSet<string> DropTools = new(StringComparer.OrdinalIgnoreCase) { "housecarl", "resaver", "ffmpeg", "pitfalls" };

    private async Task<object> RouteDropAsync(Request r)
    {
        var raw = r.Need("target");
        // a tool row's drop zone (the full version's zip install): the path goes back to the page, which runs
        // `tools install ARCHIVE --dry-run` on it; nothing is checked or remembered here, and a write still needs the
        // confirm dialog's token
        if (raw.StartsWith("tool:", StringComparison.Ordinal))
        {
            var tool = raw[5..];
            if (!DropTools.Contains(tool)) throw new BridgeError("bad-field", "a tool drop zone is tool:housecarl, tool:resaver, tool:ffmpeg or tool:pitfalls");
            var dropped = _drops.Claim(r.Need("dropId"));
            return new { tool = tool.ToLowerInvariant(), path = dropped, folder = Directory.Exists(dropped), file = File.Exists(dropped) };
        }
        // a standalone tool's row (settool:<name>) or the tools panel (settool:any) on Settings and Your tools: set the
        // tool's path, as Set file... does (tooldrop020)
        if (raw.StartsWith("settool:", StringComparison.Ordinal))
        {
            var which = raw[8..];
            if (which != "any" && ToolDrop.Get(which) == null)
                throw new BridgeError("bad-field", "a tool drop is settool:any or settool:<tool> (" + string.Join(", ", ToolDrop.Known.Select(k => k.Name)) + ")");
            return await SetDroppedToolAsync(_drops.Claim(r.Need("dropId")), which == "any" ? null : which).ConfigureAwait(false);
        }
        // the answer "Use it where it is" to a dropped folder
        if (raw.StartsWith("use:", StringComparison.Ordinal))
        {
            if (ToolDrop.Get(raw[4..]) is not { } used) throw new BridgeError("bad-field", "use:<tool>");
            return await SetDroppedToolAsync(_drops.Claim(r.Need("dropId")), used.Name, "dropped", use: true).ConfigureAwait(false);
        }
        var target = Target(r);
        var path = _drops.Claim(r.Need("dropId"));
        if (target == "none") return new { ignored = true };
        // the game logs folder's drop zone (Settings): remembered as the folder every log reader uses
        if (target == "logs") return await SetLogsAsync(path, "dropped").ConfigureAwait(false);
        // a helper program works on every page: its zip, its .exe, or a folder that is no Mod Organizer folder
        if (ToolDrop.IsArchive(path) || ToolDrop.IsToolFile(path)) return await SetDroppedToolAsync(path, null).ConfigureAwait(false);
        var folderCheck = await _cli.CheckFolderAsync(path).ConfigureAwait(false);
        if (folderCheck.Verdict is "not-mo2" or "not-a-folder" && Directory.Exists(path)
            && (await Task.Run(() => ToolDrop.Resolve(path, null)).ConfigureAwait(false)).Matches.Count > 0)
            return await SetDroppedToolAsync(path, null).ConfigureAwait(false);
        return await CheckAndRememberAsync(path, target, "dropped", folderCheck).ConfigureAwait(false);
    }

    /// <summary>A dropped exe or folder on a tool row or the tools panel: which tool's program it is (ToolDrop), then the
    /// CLI's own setting (`concord tools set`, the one Set file... writes, `concord tools` and the AI apps read) and the
    /// window's own copy for houseCARL and ReSaver++. Never an error for a wrong drop: the answer says why ("refused"),
    /// and nothing is changed. Several tools in one folder: nothing is set, the page asks which ("choose") and answers
    /// drop.route with the new dropId and settool:&lt;name&gt;.</summary>
    /// A zip, 7z or rar goes back as "archive": the page opens the install dialog, which looks into it first. A folder
    /// outside Concord's tools folder is asked about once ("ask": copy it in, or use it where it is); an .exe or a folder
    /// the person picked only when it lies in Downloads or Temp.
    private async Task<JsonObject> SetDroppedToolAsync(string path, string? name, string how = "dropped", bool use = false)
    {
        var reply = new JsonObject { ["target"] = "settool", ["how"] = how, ["path"] = path, ["tool"] = name == null ? null : ToolDrop.Get(name)!.Name };
        if (ToolDrop.IsArchive(path)) { reply["archive"] = true; return reply; }
        // a big folder or a slow drive takes seconds: never on the window's own thread
        var answer = await Task.Run(() => ToolDrop.Resolve(path, name)).ConfigureAwait(false);
        if (answer.Refused != null) { reply["refused"] = answer.Refused; return reply; }
        if (answer.Matches.Count > 1)
        {
            reply["choose"] = new JsonArray(answer.Matches.Select(m => (JsonNode)new JsonObject { ["tool"] = m.Name, ["label"] = m.Label, ["exe"] = m.Exe }).ToArray());
            reply["dropId"] = _drops.Keep(path);
            return reply;
        }
        var hit = answer.Matches[0];
        var home = ToolDrop.ProgramFolder(hit);
        var tools = ToolsDir + "\\";
        if (!use && DropTools.Contains(hit.Name) && !hit.Exe.StartsWith(tools, StringComparison.OrdinalIgnoreCase)
            && (ToolDrop.Fleeting(home) || how == "dropped" && Directory.Exists(path)))
        {
            reply["ask"] = true;
            reply["tool"] = hit.Name;
            reply["label"] = hit.Label;
            reply["exe"] = hit.Exe;
            reply["folder"] = home;
            reply["recommend"] = ToolDrop.Fleeting(home);
            reply["can_copy"] = ToolDrop.CanCopy(home);
            reply["dropId"] = _drops.Keep(path);
            return reply;
        }
        var caps = await _cli.CapabilitiesAsync().ConfigureAwait(false);
        if (!caps.Contains(Capability.LogsFolder) && hit.Name is not ("housecarl" or "resaver"))
        {
            reply["refused"] = $"this concord.exe is older than the window and cannot remember {hit.Label} yet; update Concord's main files";
            return reply;
        }
        try { await RememberToolAsync(hit.Name, hit.Exe).ConfigureAwait(false); }
        catch (BridgeError e) when (e.Code is "wrong-file" or "not-found" or "cli-failed")
        {
            reply["refused"] = e.Message;
            return reply;
        }
        if (hit.Name == "housecarl") Settings.HouseCarl = hit.Exe;
        if (hit.Name == "resaver") Settings.ReSaver = Path.GetDirectoryName(hit.Exe);
        SaveSettings();
        reply["tool"] = hit.Name;
        reply["label"] = hit.Label;
        reply["exe"] = hit.Exe;
        return reply;
    }

    /// <summary>The folder check (M21) on a picked or dropped path. Remembered only when the folder to use checks "ok":
    /// an inside-mo2 answer is checked again on its MO2 folder, and that folder's own answer counts (Grok round 3).</summary>
    private async Task<object> CheckAndRememberAsync(string path, string target, string how, FolderVerdict? known = null)
    {
        // a shortcut that did not resolve: Grok's .lnk row
        var first = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? new FolderVerdict(path, "not-a-folder", null, null, [], [])
            : known ?? await _cli.CheckFolderAsync(path).ConfigureAwait(false);
        var final = first;
        if (first.Verdict == "inside-mo2" && first.Use is { Length: > 0 } use) final = await _cli.CheckFolderAsync(use).ConfigureAwait(false);
        string? remembered = null;
        if (final.Verdict == "ok")
        {
            remembered = final.Use is { Length: > 0 } u ? u : final.Path;
            if (!Settings.PickedFolders.Contains(remembered, StringComparer.OrdinalIgnoreCase))
            {
                Settings.PickedFolders.Add(remembered);
                SaveSettings();
            }
        }
        return new { target, how, path, verdict = first, final = ReferenceEquals(first, final) ? null : final, remembered };
    }

    // ---- drag and drop from the window (route B) ----

    public void DragEnter(int count) => _ui.Post(Protocol.Event("drag.over", new { count }));

    public void DragLeave() => _ui.Post(Protocol.Event("drag.leave", null));

    /// <summary>Windows dropped these paths at (x, y) in page pixels. The page answers drop.route with the zone there.</summary>
    public void Drop(IReadOnlyList<string> paths, double x, double y)
    {
        _ui.Post(Protocol.Event("drag.leave", null));
        if (_drops.Take(paths) is not { } d) return;
        _ui.Post(Protocol.Event("drop", new { dropId = d.DropId, count = d.Count, more = d.Count - 1, shortcut = d.Shortcut, x, y }));
    }

    /// <summary>The window closes: running checks keep running (DESIGN 8, "Lifetime"); the next window finds them.</summary>
    public void Dispose()
    {
        foreach (var r in _runs.Values) r.Handle.Detach();
        _watcher?.Dispose();
        if (Removed) _cli.OwnWindowFiles();
    }
}
