// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/capture.py (Store.ledger_state, fold's terminal states, gaps) and skysteward/records.py
// (installation_projection) at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: a read-only C# reader of the capture folder Concord Capture writes (no journal or ledger
// write, no adopt, no recovery); the catalogue suggestion for an unsettled version and the change-ledger join are new.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Core.Steward.Installs;

/// <summary>One archive application in the installation ledger (schema 2, kind "installations"): the event as written,
/// with the fields Concord prints pulled out. Raw keeps the whole event.</summary>
public sealed record InstallEvent(string Id, string Mod, string Operation, string? PreviousEventId, string? PriorStateUnknown,
    string Date, string By, string? RecordedAt, string ArchiveFile, string? ArchivePath, string? Sha256, string? Version,
    string? VersionSource, string? VersionUnknownReason, string? NexusGame, int NexusMod, int NexusFile, string ChoicesStatus,
    JsonObject Raw);

/// <summary>A folder's recorded composition since its last install or replace (SkySteward's installation-state).</summary>
public sealed record InstallState(string Mod, string LastEventId, string? UnrecordedBase, bool RecordedCompositionComplete, List<InstallEvent> Applied);

/// <summary>An installation still in the capture journal (not recorded, dismissed or "not applied").</summary>
public sealed record PendingCapture(string Observation, string Archive, string? Folder, string? Started, int NexusMod, int NexusFile,
    string? VersionLookup, bool VersionAnswered);

/// <summary>What the catalogue says about a file whose own version the ledger or the journal does not hold.</summary>
public sealed record CatalogueVersion(int ModId, int FileId, string? Version, string? FileName, string? ReadDate, string Page);

/// <summary>Concord's reader of a Concord Capture folder (SkySteward's MO2 capture format, docs/MO2-CAPTURE.md):
/// capture.json binds it to one instance and mods folder, journal.jsonl holds every observation, ledger/LATEST.json
/// names the authoritative installations-NNNNNN.json. Read only: answers, retries and publication stay with the MO2
/// plugin (or SkySteward's capture.py). No network: a missing version is looked up in the catalogue on disk.</summary>
public sealed class InstallLedger
{
    public string Root { get; }
    public string? Instance { get; private set; }
    public string? ModsDirectory { get; private set; }
    public string? LedgerFile { get; private set; }
    public int Sequence { get; private set; }
    /// <summary>Set when LATEST.json does not match its file, or a ledger file it does not name sits beside it.</summary>
    public string? Conflict { get; private set; }
    public List<InstallEvent> Events { get; } = [];
    public List<string> Problems { get; } = [];

    private InstallLedger(string root) => Root = root;

    private static readonly Regex LedgerName = new(@"^installations-(\d{6})\.json$", RegexOptions.CultureInvariant);
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    /// <summary>The capture folder for a workspace: --records first, else &lt;workspace&gt;\installs when it holds a
    /// capture.json, else another workspace of the same instance (&lt;instance&gt;\Concord\*\installs) whose capture.json
    /// binds this instance (installs are an instance fact: MO2's mods folder is shared by its profiles). Null: none yet.</summary>
    public static string? Find(Workspace ws, string? records = null)
    {
        if (records is { Length: > 0 }) return Path.GetFullPath(records);
        var own = Path.Combine(ws.Root, "installs");
        if (File.Exists(Path.Combine(own, "capture.json"))) return own;
        var concord = Path.Combine(ws.Config.Instance, "Concord");
        if (!Directory.Exists(concord)) return null;
        foreach (var dir in Directory.GetDirectories(concord).Order(StringComparer.OrdinalIgnoreCase))
        {
            var candidate = Path.Combine(dir, "installs");
            if (BindingInstance(candidate) is { } inst && SamePath(inst, ws.Config.Instance)) return candidate;
        }
        return null;
    }

    /// <summary>The other capture folders of this instance's workspaces that bind it, beside <paramref name="used"/>
    /// (Find reads the first in name order; these are named so a reader knows).</summary>
    public static List<string> Others(Workspace ws, string used)
    {
        var concord = Path.Combine(ws.Config.Instance, "Concord");
        if (!Directory.Exists(concord)) return [];
        return Directory.GetDirectories(concord).Order(StringComparer.OrdinalIgnoreCase)
            .Select(d => Path.Combine(d, "installs"))
            .Where(c => !SamePath(c, used) && BindingInstance(c) is { } inst && SamePath(inst, ws.Config.Instance)).ToList();
    }

    private static string? BindingInstance(string folder)
    {
        try
        {
            var file = Path.Combine(folder, "capture.json");
            return File.Exists(file) && JsonNode.Parse(File.ReadAllBytes(file), documentOptions: Strict) is JsonObject o
                   && Str(o, "kind") == "mo2-capture-store" ? Str(o, "instance") : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Why this capture may not go into the change ledger of a workspace of <paramref name="instance"/>: it binds
    /// another MO2 instance, or none (--records can name any folder; review 22 Dec, C23). Null: it binds this one.</summary>
    public string? NotOf(string instance)
    {
        if (Instance is not { Length: > 0 } bound) return $"{Root}: its capture.json names no MO2 instance - nothing joined";
        bool same;
        try { same = SamePath(bound, instance); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { same = false; }
        return same ? null : $"{Root} is the capture of another MO2 instance ({bound}), not of this workspace's ({instance}) - nothing joined";
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the binding and the authoritative ledger. A conflict (pointer and file disagree, or an unnamed
    /// newer ledger file) is reported, never repaired: the MO2 plugin's next pass or capture.py adopt settles it.</summary>
    public static InstallLedger Open(string root)
    {
        var l = new InstallLedger(Path.GetFullPath(root));
        var binding = Path.Combine(l.Root, "capture.json");
        if (!File.Exists(binding))
        {
            l.Problems.Add($"{l.Root} has no capture.json: enable capture in MO2 (Tools > Concord Capture) with this folder first");
            return l;
        }
        if (ReadObject(binding, l.Problems) is { } b && Str(b, "kind") == "mo2-capture-store")
        {
            l.Instance = Str(b, "instance");
            l.ModsDirectory = Str(b, "modsDirectory");
        }
        else l.Problems.Add("capture.json is not a capture store binding");

        var dir = Path.Combine(l.Root, "ledger");
        var files = new SortedDictionary<int, string>();
        if (Directory.Exists(dir))
            foreach (var f in Directory.GetFiles(dir))
                if (LedgerName.Match(Path.GetFileName(f)) is { Success: true } m)
                    files[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = f;
        var pointer = Path.Combine(dir, "LATEST.json");
        byte[]? raw = null;
        if (File.Exists(pointer))
        {
            var p = ReadObject(pointer, l.Problems);
            var seq = p?["sequence"] is JsonValue sv && sv.TryGetValue<int>(out var s) ? s : -1;
            var named = p != null ? Path.Combine(dir, Str(p, "ledger") ?? "") : "";
            if (p == null || Str(p, "kind") != "installation-ledger-pointer" || !files.TryGetValue(seq, out var at)
                || !string.Equals(at, named, StringComparison.OrdinalIgnoreCase) || !File.Exists(named)
                || Sha256(raw = File.ReadAllBytes(named)) != Str(p, "sha256"))
            {
                l.Conflict = "ledger/LATEST.json does not match the ledger file it names; restore that file or review the ledger folder";
                return l;
            }
            l.LedgerFile = named;
            l.Sequence = seq;
        }
        var newer = files.Keys.Where(k => k > l.Sequence).ToList();
        if (newer.Count > 0)
            l.Conflict = $"ledger file(s) {string.Join(", ", newer.Select(k => Path.GetFileName(files[k])))} are not named by LATEST.json; " +
                         "the MO2 plugin adopts a crash's successor on its next pass, anything else needs a look (capture.py adopt)";
        if (raw == null) return l;
        JsonObject? doc;
        try { doc = JsonNode.Parse(raw, documentOptions: Strict) as JsonObject; }
        catch (JsonException e) { l.Problems.Add($"{Path.GetFileName(l.LedgerFile)} is not usable JSON ({e.Message})"); return l; }
        if (doc == null || Str(doc, "kind") != "installations" || Int(doc, "schemaVersion") != 2)
        {
            l.Problems.Add($"{Path.GetFileName(l.LedgerFile)} is not a schema-2 installations ledger");
            return l;
        }
        foreach (var row in doc["installations"] as JsonArray ?? [])
            if (row is JsonObject e && ToEvent(e) is { } ev) l.Events.Add(ev);
            else l.Problems.Add("an installations row is not an event object; skipped");
        return l;
    }

    private static InstallEvent? ToEvent(JsonObject e)
    {
        if (Str(e, "id") is not { } id || Str(e, "mod") is not { } mod) return null;
        var archive = e["archive"] as JsonObject;
        var nexus = archive?["nexus"] as JsonObject;
        return new InstallEvent(id, mod, Str(e, "operation") ?? "?", Str(e, "previousEventId"), Str(e, "priorStateUnknown"),
            Str(e, "date") ?? "", Str(e, "by") ?? "", Str(e, "recordedAt"), Str(archive, "file") ?? "?", Str(archive, "path"),
            Str(archive, "sha256"), Str(archive, "version"), Str(archive, "versionSource"), Str(archive, "versionUnknownReason"),
            Str(nexus, "game"), Int(nexus, "modId"), Int(nexus, "fileId"), Str(e["choices"] as JsonObject, "status") ?? "unknown", e);
    }

    /// <summary>records.installation_projection: per folder, the archive applications since its last install or replace,
    /// in application order. It projects recorded operations only; surviving files are not assessed. A broken
    /// predecessor chain is named in Problems.</summary>
    public List<InstallState> State()
    {
        var states = new Dictionary<string, InstallState>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ev in Events)
        {
            states.TryGetValue(ev.Mod, out var state);
            if (!ids.Add(ev.Id)) Problems.Add($"installation event {ev.Id} repeats an id");
            if (ev.PreviousEventId != state?.LastEventId)
                Problems.Add($"installation event {ev.Id} names {ev.PreviousEventId ?? "no event"} as its predecessor, not {state?.LastEventId ?? "none"}");
            // SkySteward's two other projection checks (records.py installation_projection; stewardmerge1221, Grok p339 (2))
            if (ev.Operation == "install" && state != null)
                Problems.Add($"installation event {ev.Id} installs into an already recorded folder; specify merge or replace");
            if (ev.Operation == "merge" && state == null)
            {
                if (string.IsNullOrWhiteSpace(ev.PriorStateUnknown))
                    Problems.Add($"installation event {ev.Id} merges without a recorded base; supply priorStateUnknown");
            }
            else if (ev.PriorStateUnknown != null)
                Problems.Add($"installation event {ev.Id} priorStateUnknown is only for a first merge without a recorded base");
            if (state == null || ev.Operation is "install" or "replace")
            {
                if (state == null) order.Add(ev.Mod.ToLowerInvariant());
                state = new InstallState(ev.Mod, ev.Id, ev.PriorStateUnknown, ev.PriorStateUnknown == null, []);
            }
            state = state with { LastEventId = ev.Id };
            state.Applied.Add(ev);
            states[ev.Mod] = state;
        }
        return order.Select(k => states[k]).ToList();
    }

    /// <summary>The applications that make up one folder now (its state), or null when the ledger does not know it.</summary>
    public InstallState? For(string mod) => State().FirstOrDefault(s => s.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ the journal (read only)

    /// <summary>The installations the journal holds that are not terminal: not published, not dismissed, not ended
    /// with a result other than SUCCESS (fold's TERMINAL states). Their questions are answered in the MO2 plugin.</summary>
    public List<PendingCapture> Pending()
    {
        var journal = Path.Combine(Root, "journal.jsonl");
        var obs = new Dictionary<string, Obs>(StringComparer.Ordinal);
        var order = new List<string>();
        if (!File.Exists(journal)) return [];
        var n = 0;
        foreach (var line in ReadShared(journal).Split('\n'))
        {
            n++;
            if (line.Trim().Length == 0) continue;
            JsonObject? e;
            try { e = JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { Problems.Add($"journal line {n} is unreadable (a write interrupted by a crash leaves one); skipped"); continue; }
            if (e == null || Str(e, "observation") is not { } oid || Str(e, "type") is not { } type || e["data"] is not JsonObject data) continue;
            if (type == "started")
            {
                if (obs.ContainsKey(oid)) continue;
                var meta = data["downloadMeta"] as JsonObject;
                var values = meta?["values"] as JsonObject;
                obs[oid] = new Obs { Archive = Path.GetFileName(Str(data, "archive") ?? "?"), Started = Str(e, "at"),
                    NexusMod = IntText(values, "modID"), NexusFile = IntText(values, "fileID") };
                order.Add(oid);
                continue;
            }
            if (!obs.TryGetValue(oid, out var o)) continue;
            switch (type)
            {
                case "ended": o.Ended ??= data; break;
                case "published": o.Published = true; break;
                case "dismissed": o.Dismissed = true; break;
                case "version-lookup": o.Lookup ??= Str(data, "status"); break;
                case "answer" when Str(data, "fact") == "version": o.VersionAnswered = true; break;
            }
        }
        return order.Select(id => (id, o: obs[id]))
            .Where(x => !x.o.Published && !x.o.Dismissed && !(x.o.Ended != null && Str(x.o.Ended, "result") != "SUCCESS"))
            .Select(x => new PendingCapture(x.id, x.o.Archive, Str(x.o.Ended, "mod"), x.o.Started, x.o.NexusMod, x.o.NexusFile, x.o.Lookup, x.o.VersionAnswered))
            .ToList();
    }

    private sealed class Obs
    {
        public string Archive = "?";
        public string? Started;
        public int NexusMod, NexusFile;
        public JsonObject? Ended;
        public bool Published, Dismissed, VersionAnswered;
        public string? Lookup;
    }

    // ------------------------------------------------------------------ gaps (capture.py gaps, read only)

    private static readonly Regex SeparatorName = new(@"^.*_separator$", RegexOptions.Singleline | RegexOptions.CultureInvariant); // MO2 2.5.2 ModInfo::isSeparatorName
    private static readonly Regex BackupName = new(@"^.*backup[0-9]*$", RegexOptions.Singleline | RegexOptions.CultureInvariant);  // MO2 2.5.2 ModInfo::isBackupName

    public sealed record GapRow(string Folder, string? InstallationFile, string Reason, InstallEvent? LastRecorded = null);
    public sealed record Gaps(List<GapRow> Unrecorded, List<GapRow> DifferentArchive, List<GapRow> MissingFolders, List<PendingCapture> Pending,
        List<(string Folder, string Reason)> Skipped, List<(string From, string? Until)> CaptureOff, string? CaptureStarted);

    /// <summary>The mods folder against the ledger: folders with no recorded installation, folders MO2 says came from
    /// another archive than the last recorded one, recorded folders that are gone, captures still in the journal, and
    /// when capture was off. It records nothing: a gap is a lead.</summary>
    public Gaps FindGaps()
    {
        if (ModsDirectory is not { } mods || !Directory.Exists(mods)) throw new InvalidOperationException($"the bound mods folder {ModsDirectory ?? "(none)"} is not there");
        if (Conflict != null) throw new InvalidOperationException(Conflict);
        var last = new Dictionary<string, InstallEvent>(StringComparer.OrdinalIgnoreCase);
        foreach (var ev in Events) last[ev.Mod] = ev;
        var pending = Pending();
        var pendingFolders = pending.Where(p => p.Folder != null).Select(p => p.Folder!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var g = new Gaps([], [], [], pending, [], [], null);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new DirectoryInfo(mods).GetDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            seen.Add(folder.Name);
            if (SeparatorName.IsMatch(folder.Name)) { g.Skipped.Add((folder.Name, "an MO2 separator")); continue; }
            if (BackupName.IsMatch(folder.Name)) { g.Skipped.Add((folder.Name, "an MO2 backup folder")); continue; }
            if (pendingFolders.Contains(folder.Name)) continue;
            var meta = MetaIniGeneral(Path.Combine(folder.FullName, "meta.ini"));
            var installed = ArchiveName(meta?.GetValueOrDefault("installationfile"));
            if (!last.TryGetValue(folder.Name, out var recorded))
            {
                g.Unrecorded.Add(new GapRow(folder.Name, installed, meta == null ? "MO2 keeps no meta.ini for this folder"
                    : installed == null ? "MO2 names no installation archive for this folder (created in MO2 or by a tool)"
                    : "no installation into this folder is recorded in the ledger"));
                continue;
            }
            if (installed == null || !installed.Equals(recorded.ArchiveFile, StringComparison.OrdinalIgnoreCase))
                g.DifferentArchive.Add(new GapRow(folder.Name, installed, installed == null ? "MO2 names no installation archive for this folder now"
                    : "MO2's last installation archive for this folder is not the last one the ledger records", recorded));
        }
        foreach (var (key, row) in last.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            if (!seen.Contains(key) && !pendingFolders.Contains(key))
                g.MissingFolders.Add(new GapRow(row.Mod, null, "the ledger records this folder but the mods folder no longer holds it (removed or renamed)", row));
        // capture switched off and on, from the journal's capture-disabled / capture-enabled lines
        string? off = null, first = null;
        var journal = Path.Combine(Root, "journal.jsonl");
        if (File.Exists(journal))
            foreach (var line in ReadShared(journal).Split('\n'))
            {
                if (line.Trim().Length == 0) continue;
                JsonObject? e;
                try { e = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { continue; }
                var type = Str(e, "type");
                if (type == "capture-enabled") first ??= Str(e, "at");
                if (type == "capture-disabled" && off == null) off = Str(e, "at");
                else if (type == "capture-enabled" && off != null) { g.CaptureOff.Add((off, Str(e, "at"))); off = null; }
            }
        if (off != null) g.CaptureOff.Add((off, null));
        return g with { CaptureStarted = first };
    }

    /// <summary>The file name of MO2's installationFile: a bare name inside the downloads folder or an absolute path.</summary>
    public static string? ArchiveName(string? value)
    {
        var name = Regex.Split(value ?? "", @"[\\/]")[^1].Trim();
        return name.Length > 0 ? name : null;
    }

    /// <summary>A mod folder's meta.ini [General] keys (lower-cased) and raw values (modnames.meta_ini_general: a value
    /// QSettings quoted is unquoted, other escapes stay as written), or null when the file cannot be read.</summary>
    public static Dictionary<string, string>? MetaIniGeneral(string path)
    {
        string text;
        try { text = File.ReadAllText(path, Encoding.UTF8); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        string? section = null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n'))
        {
            var s = line.Trim();
            if (s.StartsWith('[')) section = s.ToLowerInvariant();
            else if (section == "[general]" && s.IndexOf('=') is > -1 and var eq)
            {
                var v = s[(eq + 1)..].Trim();
                if (v.Length >= 2 && v[0] == '"' && v[^1] == '"') v = v[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
                values.TryAdd(s[..eq].Trim().ToLowerInvariant(), v);
            }
        }
        return values;
    }

    // ------------------------------------------------------------------ the catalogue (read only, no network)

    /// <summary>Concord's per-user Nexus catalogue (PLAN rule 6): CONCORD_CATALOG_DIR, else
    /// %LOCALAPPDATA%\Concord\nexus-catalog. Concord Capture reads the same folder.</summary>
    public static string CatalogDir() => Catalog.NexusCatalogLocation.Resolve();  // one rule with the catalogue (stewardmerge1221)

    /// <summary>The file's own version on the stored page pages\&lt;modId&gt;\snapshot.json (Skyrim SE, game 1704), or
    /// null when the catalogue does not hold the page or the page does not list the file. A date is when the page was
    /// read, not proof the file is unchanged.</summary>
    public static CatalogueVersion? FromCatalogue(int modId, int fileId, string? catalog = null)
    {
        if (modId <= 0 || fileId <= 0) return null;
        var page = Path.Combine(catalog ?? CatalogDir(), "pages", modId.ToString(CultureInfo.InvariantCulture), "snapshot.json");
        if (!File.Exists(page)) return null;
        try
        {
            if (JsonNode.Parse(File.ReadAllBytes(page)) is not JsonObject doc || Int(doc, "gameId") != 1704 || Int(doc, "modId") != modId) return null;
            var row = (doc["files"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => Int(f, "fileId") == fileId);
            return row == null ? null : new CatalogueVersion(modId, fileId, Str(row, "version") is { Length: > 0 } v ? v.Trim() : null, Str(row, "name"), Str(doc, "readDate"), page);
        }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    // ------------------------------------------------------------------ the change ledger join

    /// <summary>Each recorded archive application as a change-ledger entry (concord ledger): kind mo2 for a folder's
    /// first application, update for a later merge or replace; the archive's sha256 as the file's new hash; Ref
    /// "installs:&lt;event id&gt;", so a second join adds nothing (Ledger.Append keeps ids).</summary>
    public List<LedgerEntry> ToLedgerEntries()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<LedgerEntry>();
        foreach (var ev in Events)
        {
            var first = seen.Add(ev.Mod);
            // the capture's end time; a hand-recorded event has only its installation date (recordedAt is when it was
            // written down, not when MO2 installed it)
            var when = LocalTime(Str(ev.Raw["capture"] as JsonObject, "installationEndedAt"));
            var approx = when == null;
            when ??= DateTime.TryParseExact(ev.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
            var e = new LedgerEntry
            {
                When = when.Value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), Approx = approx,
                Kind = first ? "mo2" : "update",
                What = $"{ev.Operation} {ev.ArchiveFile}{(ev.Version != null ? " " + ev.Version : "")} into {ev.Mod}",
                Why = ev.Raw["capture"] != null ? "recorded by Concord Capture in MO2" : "recorded by hand in the installation ledger",
                Source = ev.By == "user" ? "user" : "lead", Ref = "installs:" + ev.Id,
                Recorded = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                Files = [new LedgerFile { Path = ev.ArchivePath ?? ev.ArchiveFile, New = ev.Sha256 }],
            };
            e.Id = Ledger.IdOf(e);
            list.Add(e);
        }
        return list;
    }

    private static DateTime? LocalTime(string? iso) =>
        iso != null && DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToLocalTime().DateTime : null;

    // ------------------------------------------------------------------ small helpers

    internal static string Sha256(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    internal static string? Str(JsonObject? o, string key) =>
        o?[key] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    internal static int Int(JsonObject? o, string key) =>
        o?[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<int>(out var i) ? i : 0;

    private static int IntText(JsonObject? o, string key) =>
        int.TryParse(Str(o, key), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : Int(o, key);

    private static JsonObject? ReadObject(string file, List<string> problems)
    {
        try { return JsonNode.Parse(File.ReadAllBytes(file), documentOptions: Strict) as JsonObject; }
        catch (Exception e) when (e is JsonException or IOException or ArgumentException)
        {
            problems.Add($"{Path.GetFileName(file)} is not usable JSON ({e.Message})");
            return null;
        }
    }

    /// <summary>The journal while the MO2 plugin may be appending to it.</summary>
    private static string ReadShared(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs, new UTF8Encoding(false));
        return r.ReadToEnd();
    }
}
