using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Live;

/// <summary>Concord Companion (companion\README.md): an SKSE plugin that reads and sets MCM options in the running game
/// through MCM Bridge's host API. Concord drops a request file into the plugin's folder (beside the SKSE logs) and reads
/// the result the plugin writes back. The game must run with MCM Bridge as the MCM host, the companion installed and a
/// save loaded.</summary>
public sealed class Companion
{
    public string Folder { get; }

    public Companion(string? skseLogs = null) =>
        Folder = Path.Combine(skseLogs ?? SkyrimNet.SnLog.DefaultFolder(), "ConcordCompanion");

    public string RequestFile => Path.Combine(Folder, "request.json");
    public string ResultFile(string id) => Path.Combine(Folder, "results", id + ".json");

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
    public string? NotInThisSession()
    {
        if (Environment.GetEnvironmentVariable("CONCORD_NO_GAME_CHECK") == "1") return null;
        if (GameStarted() is not { } started) return null;
        var status = Path.Combine(Folder, "status.json");
        if (File.Exists(status) && File.GetLastWriteTime(status) >= started) return null;
        return "the game runs, but Concord Companion has not started in this session - it starts at the main menu; is it " +
               "installed and enabled in the profile the game runs, with MCM Bridge as the MCM host?";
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

    /// <summary>Waits for request id's result. Null when the plugin did not take the request within <paramref name="pickup"/>
    /// (<paramref name="taken"/> false; the request is withdrawn), did not finish within <paramref name="run"/> after
    /// taking it, or the game closed first (<see cref="GameClosed"/>).</summary>
    public JsonObject? Wait(string id, TimeSpan pickup, TimeSpan run, out bool taken, Action<string>? progress = null)
    {
        var since = DateTime.Now;
        var checkedGame = DateTime.Now;
        taken = false;
        GameClosed = false;
        string? shown = null;
        while (true)
        {
            if (ReadObject(ResultFile(id)) is { } result) return result;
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

    /// <summary>Fills in MCM Bridge's menu id of every change that names its menu by script or name only (delivery's
    /// live-apply.json; Bridge's ids exist only in the running game) from a status result's mods (mcm_id, name, script).
    /// Returns the changes it could not place - those are left out of the request.</summary>
    public static List<string> ResolveMenus(JsonArray changes, JsonArray registry)
    {
        var mods = registry.OfType<JsonObject>().Select(m => (Id: m["mcm_id"]?.GetValue<string>() ?? "", Name: m["name"]?.GetValue<string>() ?? "",
            Script: m["script"]?.GetValue<string>() ?? "")).Where(m => m.Id.Length > 0).ToList();
        var unresolved = new List<string>();
        for (var i = changes.Count - 1; i >= 0; i--)
        {
            if (changes[i] is not JsonObject c || !string.IsNullOrEmpty(c["mcm_id"]?.GetValue<string>())) continue;
            var script = c["script"]?.GetValue<string>() ?? "";
            var name = c["menu_name"]?.GetValue<string>() ?? "";
            var hits = mods.Where(m => script.Length > 0 && m.Script.Equals(script, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count != 1) hits = mods.Where(m => name.Length > 0 && m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 1) { c["mcm_id"] = hits[0].Id; continue; }
            unresolved.Add($"{(script.Length > 0 ? script : name)} / {c["option"]?["label"]}: {(hits.Count == 0 ? "MCM Bridge hosts no such menu" : "more than one menu matches")}");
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
    /// not tested on (or does not say which).</summary>
    public static string? WriteRefusal(JsonObject? status, string? versionNote, bool force)
    {
        if (force) return null;
        const string tail = " - nothing was sent; run the dry run (without --write) to see what it would set, or add --force to write anyway";
        if (status == null) return "no companion status to check its version against Concord's" + tail;
        if (versionNote != null) return versionNote + tail;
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
