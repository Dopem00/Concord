using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Concord.Desktop.Bridge;

/// <summary>The window's own settings: %LOCALAPPDATA%\Concord\gui\settings.json, one per Windows user. Not in a
/// workspace: the window needs them before any workspace exists (mode, Internet switch, the folders picked before, which
/// list it showed last), and they are the same for every list. Per-workspace window files (running.json, cancel,
/// finished\) are in &lt;workspace&gt;\gui\. Concord reads only Internet = "never" from it (Util.Offline: offline for the
/// command line and the AI apps too); the window passes what matters to each command (DESIGN 8, runner). Keys the window does not know (a newer version's) are kept on save.</summary>
public sealed class WindowSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    /// <summary>"ai" (Window and AI app (both)) or "solo" (Window only); null until the wizard's mode step (M24).</summary>
    public string? Mode { get; set; }
    /// <summary>"never", "ask" (default) or "allow": every Nexus call (DESIGN 8, Internet switch).</summary>
    public string Internet { get; set; } = "ask";
    /// <summary>housecarl-mcp.exe picked by the user: CONCORD_HOUSECARL for every child.</summary>
    public string? HouseCarl { get; set; }
    /// <summary>ReSaver++ folder picked by the user: --resaver for every saves command.</summary>
    public string? ReSaver { get; set; }
    public bool ShowCommands { get; set; }
    /// <summary>The light look; the dark one is Concord's own and the default.</summary>
    public bool LightTheme { get; set; }
    public bool LargerText { get; set; }
    public bool ReduceMotion { get; set; }
    public bool CheckOnStart { get; set; } = true;
    /// <summary>The list the window shows: the instance, the profile and the workspace root the window passes as --workspace.</summary>
    public WorkspaceChoice? Workspace { get; set; }
    /// <summary>MO2 folders picked or dropped before (shown as "you picked it before"); only ones the folder check passed.</summary>
    public List<string> PickedFolders { get; set; } = [];
    /// <summary>The AI apps ticked on "How will you use Concord?" (ids as setup --json names them: claude-code, codex, ...):
    /// which app rows the Get ready list shows.</summary>
    public List<string> AiApps { get; set; } = [];
    /// <summary>What was skipped on Get ready, per list: the workspace root and the row ids (setup --json: resaver, loot, ...).</summary>
    public Dictionary<string, List<string>> SkippedRows { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The rows skipped for the list this window shows.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Skipped => Workspace is { } w && SkippedRows.TryGetValue(w.Root, out var ids) ? ids : [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    public static readonly string[] InternetChoices = ["never", "ask", "allow"];
    public static readonly string[] Modes = ["ai", "solo"];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>%LOCALAPPDATA%\Concord\gui - the environment's LOCALAPPDATA wins, as in concord.exe (a test keeps its own).</summary>
    public static string Folder =>
        Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } la ? la : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Concord", "gui");

    public static string DefaultPath => Path.Combine(Folder, "settings.json");

    /// <summary>Why the window started with the defaults, for the page to say once (hello settingsNote); null when the
    /// file was read or was not there. Never saved.</summary>
    [JsonIgnore]
    public string? LoadNote { get; private set; }

    /// <summary>The file was there and could not be read: these are defaults, and Save reads the file before it writes.</summary>
    private bool _unread;

    /// <summary>What the page set since that start: these count even when they are the default (Internet put back to Ask).</summary>
    private readonly HashSet<string> _set = [];

    /// <summary>What was skipped (true) or brought back since the last save: these go over the file's rows one by one, so two
    /// windows with the same list keep each other's.</summary>
    private readonly Dictionary<(string Root, string Row), bool> _skips = [];

    /// <summary>The values as this window last read or wrote them: what differs from these was changed here.</summary>
    private WindowSettings? _base;

    /// <summary>How long a held file is tried again: at the start (the window waits for it) and before a save.</summary>
    private const int LoadTries = 3, SaveTries = 10, TryGapMs = 200;

    private static string ReadHeld(string path, int tries)
    {
        for (var i = 1; ; i++)
        {
            try { return File.ReadAllText(path); }
            catch (Exception e) when (i < tries && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(TryGapMs); }
        }
    }

    /// <summary>The file's settings, or the defaults when it is missing. A broken file is moved aside (settings.json.broken)
    /// and the defaults are used, so a bad edit never keeps the window from opening. A file that cannot be read (held by
    /// a sync or antivirus tool, no access; review C11) is left where it is and the defaults are used too.</summary>
    public static WindowSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new WindowSettings();
        try
        {
            var s = JsonSerializer.Deserialize<WindowSettings>(ReadHeld(path, LoadTries), Options) ?? new WindowSettings();
            s.Normalise();
            s._base = s.Copy();
            return s;
        }
        catch (JsonException)
        {
            try { File.Move(path, path + ".broken", overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return new WindowSettings { LoadNote = $"The window's settings file was damaged, so it started with the default settings. The old file is kept as {path}.broken." };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new WindowSettings { _unread = true, LoadNote = $"The window could not read its settings file ({path}: {e.Message}), so it started with the default settings. Another program (a sync or antivirus tool) may be holding it; close and open the window again to read it." };
        }
    }

    /// <summary>Writes the file. It is read first and only what was changed in this window is put over it: another open
    /// window may have saved in between (22 Dec review S1), or the start could not read it (review S8), and Internet = Never
    /// must not become Ask again. Held: nothing is written, and the answer says so.</summary>
    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        var ours = Workspace;
        if (File.Exists(path))
        {
            try { TakeUnchangedFrom(JsonSerializer.Deserialize<WindowSettings>(ReadHeld(path, SaveTries), Options) ?? new WindowSettings()); }
            catch (JsonException)
            {
                try { File.Move(path, path + ".broken", overwrite: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Held(path); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Held(path); }
        }
        try { FileUtil.WriteAtomic(path, JsonSerializer.Serialize(this, Options)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Held(path); }
        finally { if (!_unread) Workspace = ours; } // the list this window shows stays its own
        _unread = false;
        _set.Clear();
        _skips.Clear();
        _base = Copy();
    }

    private WindowSettings Copy() => JsonSerializer.Deserialize<WindowSettings>(JsonSerializer.Serialize(this, Options), Options)!;

    private static BridgeError Held(string path) =>
        new("settings-held", $"The change was not saved: another program holds the settings file ({path}). It counts until you close the window.");

    /// <summary>Every value this window did not change since it last read or wrote the file comes from the file.</summary>
    private void TakeUnchangedFrom(WindowSettings file)
    {
        file.Normalise();
        var d = _base ?? new WindowSettings();
        if (Mode == d.Mode && !_set.Contains("mode")) Mode = file.Mode;
        if (Internet == d.Internet && !_set.Contains("internet")) Internet = file.Internet;
        if (HouseCarl == d.HouseCarl) HouseCarl = file.HouseCarl;
        if (ReSaver == d.ReSaver) ReSaver = file.ReSaver;
        if (ShowCommands == d.ShowCommands && !_set.Contains("showCommands")) ShowCommands = file.ShowCommands;
        if (LightTheme == d.LightTheme && !_set.Contains("lightTheme")) LightTheme = file.LightTheme;
        if (LargerText == d.LargerText && !_set.Contains("largerText")) LargerText = file.LargerText;
        if (ReduceMotion == d.ReduceMotion && !_set.Contains("reduceMotion")) ReduceMotion = file.ReduceMotion;
        if (CheckOnStart == d.CheckOnStart && !_set.Contains("checkOnStart")) CheckOnStart = file.CheckOnStart;
        if (Workspace == d.Workspace) Workspace = file.Workspace;
        PickedFolders = file.PickedFolders.Concat(PickedFolders).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (AiApps.SequenceEqual(d.AiApps) && !_set.Contains("aiApps")) AiApps = file.AiApps;
        SkippedRows = file.SkippedRows;
        foreach (var ((root, row), on) in _skips) PutSkip(root, row, on);
        Version = file.Version;
        Unknown = file.Unknown;
    }

    /// <summary>Values out of range go back to their defaults (an older or hand-edited file).</summary>
    private void Normalise()
    {
        if (!InternetChoices.Contains(Internet)) Internet = "ask";
        if (Mode != null && !Modes.Contains(Mode)) Mode = null;
        PickedFolders = PickedFolders.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var skipped = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, ids) in SkippedRows ?? [])
            if (ids?.Where(id => id != null && RowId(id)).Distinct().ToList() is { Count: > 0 } kept) skipped[root] = kept;
        SkippedRows = skipped;
    }

    /// <summary>The page's settings.set: only these keys, each checked. Tool paths and the workspace have their own
    /// messages (a native picker, workspace.use), so the page cannot point a tool at a path by itself.</summary>
    public void Apply(JsonObject patch)
    {
        foreach (var (key, value) in patch)
        {
            switch (key)
            {
                case "mode":
                    var m = value?.GetValueKind() == JsonValueKind.Null ? null : Text(key, value);
                    if (m != null && !Modes.Contains(m)) throw new BridgeError("bad-field", "mode is ai or solo");
                    Mode = m;
                    break;
                case "internet":
                    var i = Text(key, value);
                    if (!InternetChoices.Contains(i)) throw new BridgeError("bad-field", "internet is never, ask or allow");
                    Internet = i;
                    break;
                case "showCommands": ShowCommands = Flag(key, value); break;
                case "lightTheme": LightTheme = Flag(key, value); break;
                case "largerText": LargerText = Flag(key, value); break;
                case "reduceMotion": ReduceMotion = Flag(key, value); break;
                case "checkOnStart": CheckOnStart = Flag(key, value); break;
                case "aiApps":
                    if (value is not JsonArray apps || apps.Any(a => a?.GetValueKind() != JsonValueKind.String || !AppId(a.GetValue<string>())))
                        throw new BridgeError("bad-field", "aiApps is a list of app ids (claude-code, codex, ...)");
                    AiApps = apps.Select(a => a!.GetValue<string>()).Distinct().ToList();
                    break;
                case "skip":
                    if (value is not JsonObject one || !RowId(Text("skip.row", one["row"]))) throw new BridgeError("bad-field", "skip is { row, on }, the row's id as setup --json names it (resaver, loot, ...)");
                    if (Workspace is not { } list) throw new BridgeError("bad-field", "skip is kept for a list, and none is set up yet");
                    var (row, on) = (Text("skip.row", one["row"]), Flag("skip.on", one["on"]));
                    _skips[(list.Root, row)] = on;
                    PutSkip(list.Root, row, on);
                    break;
                default: throw new BridgeError("bad-field", $"'{key}' is not a setting the page can change");
            }
            _set.Add(key);
        }
    }

    private static bool AppId(string id) => id.Length is > 0 and <= 40 && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    private static bool RowId(string id) => id.Length is > 0 and <= 40 && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');

    private void PutSkip(string root, string row, bool on)
    {
        var rows = SkippedRows.TryGetValue(root, out var ids) ? ids.Where(id => id != row).ToList() : [];
        if (on) rows.Add(row);
        if (rows.Count > 0) SkippedRows[root] = rows; else SkippedRows.Remove(root);
    }

    private static string Text(string key, JsonNode? v) =>
        v?.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : throw new BridgeError("bad-field", $"{key} needs text");

    private static bool Flag(string key, JsonNode? v) => v?.GetValueKind() switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new BridgeError("bad-field", $"{key} is true or false"),
    };
}

public sealed record WorkspaceChoice(string Instance, string Profile, string Root)
{
    /// <summary>Concord's own default place for a profile's notes, &lt;instance&gt;\Concord\&lt;profile&gt; (Workspace.DefaultRoot),
    /// which the window passes explicitly so it never reads it back from stdout (DESIGN 4.1).</summary>
    public static WorkspaceChoice For(string instance, string profile)
    {
        var inst = Path.GetFullPath(instance);
        if (profile.Length == 0 || profile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || profile is "." or "..")
            throw new BridgeError("bad-field", "not a profile name");
        return new WorkspaceChoice(inst, profile, Path.Combine(inst, "Concord", profile));
    }
}
