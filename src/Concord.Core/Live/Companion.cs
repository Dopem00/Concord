using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Live;

/// <summary>Concord Companion (companion\README.md): an SKSE plugin that reads and sets MCM options in the running game
/// through MCM Bridge's host API, or (--own) by calling SkyUI's menu scripts itself, without MCM Bridge. Concord drops a
/// request file into the plugin's folder (beside the SKSE logs) and reads the result the plugin writes back. The game must
/// run with the companion installed and a save loaded; without --own, MCM Bridge must be the MCM host.</summary>
public sealed class Companion
{
    public string Folder { get; }

    /// <param name="inst">The list whose game is asked (its folder of game logs, when skseLogs names none).</param>
    public Companion(string? skseLogs = null, Mo2.Instance? inst = null) =>
        Folder = Path.Combine(skseLogs ?? SkyrimNet.SnLog.DefaultFolder(inst), "ConcordCompanion");

    public const string NotForVr = "Concord Companion is made for Skyrim SE and AE, not for Skyrim VR: Concord cannot read or change anything in the running game of this list";

    public string RequestFile => Path.Combine(Folder, "request.json");
    public string ResultFile(string id) => Path.Combine(Folder, "results", id + ".json");
    /// <summary>What a running job has so far (a dump every 15 s, a write after each option). The companion removes it once
    /// the result is there: one that is left belongs to a job the game closed on.</summary>
    public string PartialFile(string id) => Path.Combine(Folder, "results", id + ".partial.json");
    public string StopFile => Path.Combine(Folder, "stop");

    /// <summary>The companion lives in the game's process: no SkyrimSE.exe, nobody will take a request. SkyrimSE.exe is
    /// Skyrim SE / AE from every store (Steam, GOG, Epic, MS); the companion is not built for Skyrim VR (SkyrimVR.exe), so
    /// VR is not looked for (review C45).
    /// CONCORD_NO_GAME_CHECK=1 skips this (a stand-in companion for tests).</summary>
    public static bool GameRunning()
    {
        if (Environment.GetEnvironmentVariable("CONCORD_NO_GAME_CHECK") == "1") return true;
        var found = System.Diagnostics.Process.GetProcessesByName("SkyrimSE");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>The running game's start time (the earliest SkyrimSE.exe), or null when none runs or it cannot be read.</summary>
    public static DateTime? GameStarted()
    {
        var found = System.Diagnostics.Process.GetProcessesByName("SkyrimSE");
        try { return found.Select(p => { try { return (DateTime?)p.StartTime; } catch { return null; } }).Where(t => t != null).Min(); }
        finally { foreach (var p in found) p.Dispose(); }
    }

    /// <summary>Why no request would be taken in this game session, or null when the companion started in it (its
    /// status.json is newer than the game's start). CONCORD_NO_GAME_CHECK=1 skips this too.</summary>
    public string? NotInThisSession(bool own = false)
    {
        if (Environment.GetEnvironmentVariable("CONCORD_NO_GAME_CHECK") == "1") return null;
        if (GameStarted() is not { } started) return null;
        var status = Path.Combine(Folder, "status.json");
        if (File.Exists(status) && File.GetLastWriteTime(status) >= started) return null;
        return "the game runs, but Concord Companion has not started in this session - it starts at the main menu; is it " +
               "installed and enabled in the profile the game runs" + (own ? "?" : ", with MCM Bridge as the MCM host?");
    }

    /// <summary>status.json: written when the plugin starts (at the main menu) and around every job.</summary>
    public JsonObject? Status() => ReadObject(Path.Combine(Folder, "status.json"));

    /// <summary>Writes request.json (through a temporary file) and returns its id. Refuses while an earlier request is
    /// still waiting: the plugin runs one at a time and would never have picked it up.</summary>
    public string Send(JsonObject request)
    {
        Directory.CreateDirectory(Folder);
        if (File.Exists(RequestFile))
            throw new InvalidOperationException($"an earlier request is still waiting in {RequestFile} - the companion is not " +
                                                "running (game closed, no save loaded, or not installed in this profile); delete it to withdraw it");
        var id = request["id"]?.GetValue<string>() ?? $"concord-{DateTime.Now:yyyyMMdd-HHmmss-fff}";
        request["id"] = id;
        var tmp = RequestFile + ".tmp";
        Concord.Core.Util.AtomicFile.WriteAllText(tmp, request.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        File.Move(tmp, RequestFile);
        return id;
    }

    /// <summary>Set by Wait when it gave up because the game closed while the request waited or ran: no result will come.</summary>
    public bool GameClosed { get; private set; }

    /// <summary>What a job that got no result had done, or null.</summary>
    public JsonObject? Partial(string id) => ReadObject(PartialFile(id));

    /// <summary>The job status.json says is running ("running ID" or "running ID: where"), or null.</summary>
    public string? RunningId() =>
        Status()?["state"]?.ToString() is { } s && s.StartsWith("running ", StringComparison.Ordinal) ? s["running ".Length..].Split(':')[0].Trim() : null;

    /// <summary>Asks the companion to end job id before its next menu, page or option: the open menu is closed as usual and
    /// the result says how far it got. A companion of 0.2.0 or older does not read the file.</summary>
    public void AskStop(string id) => Concord.Core.Util.AtomicFile.WriteAllText(StopFile, id, new UTF8Encoding(false));

    /// <summary>concord live stop: withdraws a request nobody took, asks the running job to stop and waits up to
    /// <paramref name="patience"/> for its end. Ended is false when it still runs.</summary>
    public (bool Ended, string Say) Stop(TimeSpan patience)
    {
        var said = new List<string>();
        if (ReadObject(RequestFile)?["id"]?.ToString() is { } waiting)
        {
            Withdraw(waiting);
            said.Add($"request {waiting} was still waiting: withdrawn");
        }
        var id = RunningId();
        if (id != null)
        {
            AskStop(id);
            var since = DateTime.Now;
            while (RunningId() == id && DateTime.Now - since < patience) Thread.Sleep(500);
        }
        var ended = id == null || RunningId() != id;
        if (id != null)
            said.Add(ended
                ? $"job {id} has ended; what it did: {ResultFile(id)}"
                : $"job {id} was asked to stop and still runs: a menu that does not answer can hold it for 15 s or more " +
                  "(a companion older than Concord 0.2.1 does not stop on request)");
        return (ended, said.Count > 0 ? string.Join("\n", said) : "nothing to stop: the companion runs no job");
    }

    /// <summary>A copy of a result with its passwords and keys covered: what state\live keeps. An option is named by its label,
    /// its state or its setting id.</summary>
    public static JsonObject Hidden(JsonObject result)
    {
        var copy = result.DeepClone().AsObject();
        Cover(copy, []);
        return copy;
    }

    private static readonly string[] Names = ["label", "state", "setting_id", "setting"];

    private static void Cover(JsonNode? node, List<string> names)
    {
        if (node is JsonArray list) { foreach (var n in list) Cover(n, names); return; }
        if (node is not JsonObject o) return;
        static IEnumerable<string> Of(JsonObject x) => Names.Select(n => x[n]).OfType<JsonValue>().Where(v => v.GetValueKind() == System.Text.Json.JsonValueKind.String).Select(v => v.ToString()).Where(s => s.Length > 0);
        var mine = Of(o).Concat(o["option"] is JsonObject p ? Of(p) : []).Concat(o["change"] is JsonObject c ? Of(c).Concat(c["option"] is JsonObject co ? Of(co) : []) : []).ToList();
        if (mine.Count == 0) mine = names;
        foreach (var (key, v) in o.ToList())
            if (v is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.String && !Names.Contains(key) && value.ToString() is { Length: > 0 } s)
            {
                if (key is "value" or "before" or "after" or "now" or "default" or "text" && mine.Any(n => Extract.Secrets.Is(n, s))) o[key] = Extract.Secrets.Mask;
            }
            else Cover(v, mine);
    }

    /// <summary>Why a list of changes is not sent, or null: no password or key goes to a menu, and never the mask.</summary>
    public static string? Refused(JsonArray changes)
    {
        foreach (var c in changes.OfType<JsonObject>())
        {
            if (c["value"] is not JsonValue v || v.GetValueKind() != System.Text.Json.JsonValueKind.String) continue;
            var o = c["option"] as JsonObject;
            foreach (var n in Names.Select(n => o?[n]?.ToString() ?? c[n]?.ToString()).Where(n => !string.IsNullOrEmpty(n)).DefaultIfEmpty("value"))
                if (Extract.Secrets.WhyNot(n!, v.ToString()) is { } no) return no;
        }
        return null;
    }

    /// <summary>The way back from a write: changes that set every option it touched to its old value, the last one first
    /// (a file may set one option twice). Cannot names what has no old value to go back to.</summary>
    public static (JsonArray Changes, List<string> Cannot) Undo(JsonObject result)
    {
        var undo = new JsonArray();
        var cannot = new List<string>();
        foreach (var c in (result["changes"] as JsonArray ?? []).OfType<JsonObject>().Reverse())
        {
            // timed_out: the value may or may not have landed, the old one is right either way
            if (c["status"]?.ToString() is not ("set" or "set_unverified" or "timed_out") || c["change"] is not JsonObject change) continue;
            var before = c["before"];
            var no = before == null ? "its old value was not read"
                : c["type"]?.ToString() == "keymap" && before.ToJsonString().StartsWith('-') && c["can_unmap"]?.ToString() != "true" ? "it had no key: remove the key by hand"
                : null;
            if (no != null)
            {
                cannot.Add($"{change["menu_name"] ?? change["mcm_id"]} / {change["page"]} / {change["option"]?["label"] ?? change["option"]?["state"]}: {no}");
                continue;
            }
            var back = change.DeepClone().AsObject();
            back["value"] = before!.DeepClone();
            // found by its label because its id or state missed: they would miss again, and a write refuses that
            if (c["fallback"] != null && back["option"] is JsonObject option)
            {
                option.Remove("setting_id");
                option.Remove("state");
                if (c["index"] is { } index) option["index"] = index.DeepClone();
                if (c["type"] is { } type) option["type"] = type.DeepClone();
            }
            undo.Add(back);
        }
        return (undo, cannot);
    }

    /// <summary>Waits for request id's result. Null when the plugin did not take the request within <paramref name="pickup"/>
    /// (<paramref name="taken"/> false; the request is withdrawn), did not finish within <paramref name="run"/> after
    /// taking it, or the game closed first (<see cref="GameClosed"/>). When this command is asked to stop (Util.Cancel) it
    /// passes that on to the job and waits a minute more for what it did.</summary>
    public JsonObject? Wait(string id, TimeSpan pickup, TimeSpan run, out bool taken, Action<string>? progress = null)
    {
        var since = DateTime.Now;
        var checkedGame = DateTime.Now;
        taken = false;
        GameClosed = false;
        string? shown = null;
        DateTime? stopAsked = null;
        while (true)
        {
            if (ReadObject(ResultFile(id)) is { } result) return result;
            if (Concord.Core.Util.Cancel.Requested)
            {
                if (!taken && File.Exists(RequestFile))
                {
                    Withdraw(id);
                    throw new Concord.Core.Util.StoppedException($"asked to stop: request {id} withdrawn before the companion took it");
                }
                if (stopAsked == null)
                {
                    stopAsked = DateTime.Now;
                    AskStop(id);
                }
                else if (DateTime.Now - stopAsked > TimeSpan.FromSeconds(60))
                    throw new Concord.Core.Util.StoppedException($"asked to stop: job {id} still runs in the game; its result will be in {ResultFile(id)}");
            }
            // the job runs inside the game: once it is gone, no result file will ever be written
            if (DateTime.Now - checkedGame > TimeSpan.FromSeconds(5))
            {
                checkedGame = DateTime.Now;
                if (!GameRunning())
                {
                    if (ReadObject(ResultFile(id)) is { } last) return last;
                    if (!taken) Withdraw(id);
                    GameClosed = true;
                    return null;
                }
            }
            if (!taken && !File.Exists(RequestFile))
            {
                taken = true;
                since = DateTime.Now;
            }
            if (!taken && DateTime.Now - since > pickup)
            {
                Withdraw(id);
                return null;
            }
            if (taken && DateTime.Now - since > run) return null;
            if (Status()?["state"]?.GetValue<string>() is { } state && state != shown) progress?.Invoke(shown = state);
            Thread.Sleep(500);
        }
    }

    /// <summary>Deletes request.json when it is still the one with this id (the plugin never took it).</summary>
    public void Withdraw(string id)
    {
        if (ReadObject(RequestFile)?["id"]?.GetValue<string>() == id) File.Delete(RequestFile);
    }

    /// <summary>Why 'live --own' cannot be asked of this companion, or null: one that does not know the field "host" would
    /// go through MCM Bridge without a word, and where MCM Bridge runs the menus it stays the only one that does.</summary>
    public static string? OwnRefusal(JsonObject? status)
    {
        if (status == null) return "no companion status: whether this companion can work without MCM Bridge is not known";
        if ((status["hosts"] as JsonArray)?.Any(h => h?.ToString() == "own") != true)
            return "this Concord Companion is too old for --own: it works only through MCM Bridge. Install the companion of Concord 0.2.2 or newer";
        return status["bridge_loaded"]?.ToString() == "true" ? "MCM Bridge is loaded and runs the mod menus: leave --own out" : null;
    }

    /// <summary>Does a change still need its menu's id? It has none, or the other way's: MCM Bridge and the companion's own
    /// way name menus differently ("own:plugin|form|script").</summary>
    public static bool NeedsMenu(JsonNode? change, bool own) =>
        change?["mcm_id"]?.ToString() is not { Length: > 0 } id || id.StartsWith("own:", StringComparison.Ordinal) != own;

    /// <summary>Fills in the menu id of every change that names its menu by script or name only (delivery's
    /// live-apply.json; Bridge's ids exist only in the running game), or that has the other way's id, from a status
    /// result's mods (mcm_id, name, script). Returns the changes it could not place - those are left out of the request.</summary>
    public static List<string> ResolveMenus(JsonArray changes, JsonArray registry, bool own = false)
    {
        var mods = registry.OfType<JsonObject>().Select(m => (Id: m["mcm_id"]?.GetValue<string>() ?? "", Name: m["name"]?.GetValue<string>() ?? "",
            Script: m["script"]?.GetValue<string>() ?? "")).Where(m => m.Id.Length > 0).ToList();
        var unresolved = new List<string>();
        for (var i = changes.Count - 1; i >= 0; i--)
        {
            if (changes[i] is not JsonObject c || !NeedsMenu(c, own)) continue;
            var script = c["script"]?.GetValue<string>() ?? "";
            var name = c["menu_name"]?.GetValue<string>() ?? "";
            var hits = mods.Where(m => script.Length > 0 && m.Script.Equals(script, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count != 1) hits = mods.Where(m => name.Length > 0 && m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 1) { c["mcm_id"] = hits[0].Id; continue; }
            unresolved.Add($"{(script.Length > 0 ? script : name)} / {c["option"]?["label"]}: {(hits.Count == 0 ? own ? "the game runs no such menu" : "MCM Bridge hosts no such menu" : "more than one menu matches")}");
            changes.RemoveAt(i);
        }
        return unresolved;
    }

    /// <summary>One line per mod of a dump result, and the totals.</summary>
    public static (string Totals, List<string> Problems) DumpSummary(JsonObject result)
    {
        var mods = result["mods"] as JsonArray ?? [];
        int pages = 0, options = 0, dialogErrors = 0, menusWithoutValue = 0;
        string? menuDetail = null;
        var problems = new List<string>();
        foreach (var m in mods.OfType<JsonObject>())
        {
            foreach (var p in (m["pages"] as JsonArray ?? []).OfType<JsonObject>())
            {
                pages++;
                var opts = (p["options"] as JsonArray ?? []).OfType<JsonObject>().ToList();
                options += opts.Count;
                dialogErrors += opts.Count(o => o["dialog_error"] != null);
                // a menu's value is its index, read from its dialog: the companion says why it has none (value_detail)
                foreach (var o in opts.Where(o => o["value_detail"] != null))
                {
                    menusWithoutValue++;
                    menuDetail ??= o["value_detail"]!.GetValue<string>();
                }
                // the companion says per page why labels were not read from the script (label_read no_script / other_page),
                // and how many real option slots still have none after an ok read (labels_empty: the companion leaves out
                // SkyUI's type-0 empty slots and headers, which carry no label by design; this line prints the count it gets)
                var labelRead = p["label_read"]?.GetValue<string>();
                if (labelRead is not null && labelRead != "ok")
                    problems.Add($"{m["name"]} ({m["mcm_id"]}) / {p["name"]}: labels not read from the script ({labelRead}) - {p["label_detail"]}");
                else if (labelRead == "ok" && (p["labels_empty"]?.GetValue<int>() ?? 0) is var empty && empty > 0)
                    problems.Add($"{m["name"]} ({m["mcm_id"]}) / {p["name"]}: {empty} option(s) still without a label after the script read");
            }
            if (m["status"]?.GetValue<string>() is { } s && s != "ok")
                problems.Add($"{m["name"]} ({m["mcm_id"]}): {s} - {string.Join("; ", (m["errors"] as JsonArray ?? []).Select(e => e?.GetValue<string>()))}");
        }
        var ok = mods.Count(m => m?["status"]?.GetValue<string>() == "ok");
        return ($"{mods.Count} menus ({ok} complete), {pages} pages, {options} options" +
                (dialogErrors > 0 ? $", {dialogErrors} dialogs that did not open" : "") +
                (menusWithoutValue > 0 ? $", {menusWithoutValue} menu option(s) without a value ({menuDetail})" : ""), problems);
    }

    /// <summary>The apply result's counts by status, and every change that did not end as set / unchanged / would_set.</summary>
    public static (string Totals, List<string> Problems) ApplySummary(JsonObject result)
    {
        var totals = string.Join(", ", (result["summary"] as JsonObject ?? []).Select(kv => $"{kv.Key} {kv.Value}"));
        var problems = new List<string>();
        foreach (var c in (result["changes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var status = c["status"]?.GetValue<string>() ?? "?";
            // C19: an option whose setting id / state matched no single control, found by its label and position instead
            var fallback = c["fallback"]?.ToString();
            if (status is "set" or "unchanged" or "would_set" && fallback == null) continue;
            var change = c["change"] as JsonObject;
            var option = change?["option"] as JsonObject;
            var name = option?["label"]?.GetValue<string>() ?? option?["setting_id"]?.GetValue<string>() ?? option?["state"]?.GetValue<string>();
            problems.Add($"{change?["mcm_id"]} / {change?["page"]} / {name}: {status}{(c["detail"] is { } d ? " - " + d : "")}" +
                         (fallback != null && status != "fallback_refused" ? $" - {fallback}{(status == "would_set" ? " (--write refuses it unless --force)" : "")}" : ""));
        }
        return (totals.Length > 0 ? totals : "no changes", problems);
    }

    /// <summary>The MCM Bridge builds the companion was tested on (its host API has no version field: the DLL's file
    /// version, which the companion reports as bridge_version, is the only check).</summary>
    public static readonly string[] KnownBridges = ["1.1.0", "1.2.0"];

    /// <summary>Why 'live apply --write' must not send its changes, or null when it may (C19). A write is refused, unless
    /// --force, when the companion's version (or source) is not Concord's (<paramref name="versionNote"/>, from
    /// CompanionPackage.VersionNote), when there is no status to check, or when the companion drives an MCM Bridge it was
    /// not tested on (or does not say which). <paramref name="own"/>: the request goes without MCM Bridge.</summary>
    public static string? WriteRefusal(JsonObject? status, string? versionNote, bool force, bool own = false)
    {
        if (force) return null;
        const string tail = " - nothing was sent; run the dry run (without --write) to see what it would set, or add --force to write anyway";
        if (status == null) return "no companion status to check its version against Concord's" + tail;
        if (versionNote != null) return versionNote + tail;
        if (own) return null;
        var bridge = BridgeVersion(status["bridge_version"]?.ToString());
        if (bridge == null) return "the companion does not say which MCM Bridge it drives" + tail;
        if (!KnownBridges.Contains(bridge))
            return $"MCM Bridge {bridge} is not a version the companion was tested on ({string.Join(", ", KnownBridges)}): its host API may differ" + tail;
        return null;
    }

    /// <summary>"1.2.0.0" -> "1.2.0"; null for no version or "unknown".</summary>
    internal static string? BridgeVersion(string? v)
    {
        if (string.IsNullOrWhiteSpace(v) || v == "unknown") return null;
        var parts = v.Trim().Split('.');
        return parts.Length == 4 && parts[3] == "0" ? string.Join('.', parts.Take(3)) : v.Trim();
    }

    private static JsonObject? ReadObject(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonNode.Parse(fs) as JsonObject;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;  // being written or moved: the next poll reads it
        }
    }
}
