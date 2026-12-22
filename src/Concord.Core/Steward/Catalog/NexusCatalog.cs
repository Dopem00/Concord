// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/SkySteward.Nexus/NexusCatalog.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: store folder by Concord's rule (CONCORD_CATALOG_DIR, %LOCALAPPDATA%\Concord\nexus-catalog);
// its source is Concord's LiveSource (one attempt per request, behind Concord's offline switch); Concord's AtomicFile;
// a note for a catalogue built without a source (NoSourceNote); a lock taken at the first try counts no wait;
// texts name Concord's commands.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Concord.Core.Steward.Catalog;

/// <summary>
/// How a <see cref="NexusCatalog"/> behaves. Every knob has a default that is right for a person at a keyboard; the
/// guard sets the seams (<see cref="Clock"/>, <see cref="Delay"/>, <see cref="FaultInjection"/>) so a run that would
/// take a minute of real waiting takes none.
/// </summary>
public sealed class NexusCatalogOptions
{
    /// <summary>The store directory. Defaults to <see cref="NexusCatalogLocation.Resolve"/>.</summary>
    public string Dir { get; set; } = NexusCatalogLocation.Resolve();

    /// <summary>The clock every state decision reads. Injectable so freshness, expiry and backoff are testable
    /// without sleeping.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>Where a raw observation comes from. NULL means the catalogue is offline BY CONSTRUCTION: every
    /// fetching path refuses by name and no request can be made.</summary>
    public INexusSource? Source { get; set; }

    /// <summary>How long a snapshot counts as fresh after its <c>checkedAt</c>.</summary>
    public TimeSpan FreshFor { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How long a failed attempt keeps a page <see cref="PageState.Unavailable"/> in the absence of a snapshot.</summary>
    public TimeSpan NegativeFor { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Attempts per page per refresh, INCLUDING the first.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Waits between attempts, in order. A run with more attempts than entries reuses the last one.</summary>
    public IReadOnlyList<TimeSpan> Backoff { get; set; } = new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8) };

    /// <summary>The longest a server-stated <c>Retry-After</c> is honoured before it is capped.</summary>
    public TimeSpan MaxRetryAfter { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>A ceiling on HTTP ATTEMPTS for the lifetime of this instance. Null means no ceiling. At zero a fetch
    /// is refused with <see cref="SourceFailureKind.BudgetExhausted"/> and no request is made.</summary>
    public int? RequestBudget { get; set; }

    /// <summary>How long a cross-process contender waits on a page's lock file before serving what it has.</summary>
    public TimeSpan LockWait { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How many raw envelopes to keep per page, besides the one the current snapshot derives from.</summary>
    public int RawRetention { get; set; } = 5;

    /// <summary>The delay primitive backoff goes through. Injectable so a guard can exercise the waiting rule without
    /// spending the wall time; the recorded <c>waitedMs</c> is the INTENDED wait either way.</summary>
    public Func<TimeSpan, CancellationToken, Task>? Delay { get; set; }

    /// <summary>A guard seam: called with a stage name immediately before each store write ("raw", "snapshot",
    /// "history", "attempts"). Throwing from it simulates a crash at that point. Null in production.</summary>
    public Action<string>? FaultInjection { get; set; }

    /// <summary>Where the catalogue's one-line progress notes go (an attempt made, a wait, a resized request). Null
    /// drops them. The source project wrote these into its caller's run log; here the caller decides.</summary>
    public Action<string>? Note { get; set; }

    /// <summary>Concord: why this catalogue has no source (e.g. the Internet switch is off), said on a page that wanted
    /// a fetch. Null: the original sentence.</summary>
    public string? NoSourceNote { get; set; }
}

/// <summary>Where the catalogue lives: one folder per Windows user, because a Nexus page is not specific to one mod
/// list (asking again for every workspace would cost Nexus requests). CONCORD_CATALOG_DIR first, else
/// %LOCALAPPDATA%\Concord\nexus-catalog (the environment's LOCALAPPDATA wins, like Concord's other per-user files).
/// Never SkySteward's own folder, never beside the exe. Creates nothing.</summary>
public static class NexusCatalogLocation
{
    public static string Resolve()
    {
        if (Environment.GetEnvironmentVariable("CONCORD_CATALOG_DIR") is { } own && !string.IsNullOrWhiteSpace(own)) return own;
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } la ? la
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) local = Path.GetTempPath();
        return Path.Combine(local, "Concord", "nexus-catalog");
    }
}

/// <summary>
/// The persistent Nexus page catalogue: one store, one freshness rule, shared by every consumer.
///
/// What it guarantees:
///  • <b>Network-free by construction.</b> The only way to a socket is an <see cref="INexusSource"/> handed in through
///    the options. <see cref="Search"/>, <see cref="Peek"/>, <see cref="Provenance"/>, <see cref="Status"/>,
///    <see cref="History"/> and <see cref="Import(JsonElement, string)"/> cannot reach one at all.
///  • <b>Evidence before derivation.</b> Every raw observation — including an INCOMPLETE one — is archived BEFORE a
///    snapshot is derived from it, so what the source said survives a bug in what we made of it.
///  • <b>A failure never degrades the store.</b> An incomplete or failed observation never replaces a snapshot and
///    never marks a file removed; it lands in <c>attempts.jsonl</c> and in the page's last-attempt annotation.
///  • <b>Age is the state; the attempt is an annotation.</b> A fresh page whose latest refresh failed reads "fresh,
///    last attempt failed(kind)" — never "unavailable" and never silently stale.
/// </summary>
public sealed partial class NexusCatalog : IDisposable
{
    /// <summary>The snapshot format this build writes and reads. A snapshot carrying anything else is refused by
    /// name (<see cref="PageState.UnsupportedSchema"/>), never rebuilt and never reported as an empty page.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Bumped when what a snapshot derives from an observation changes, so a snapshot derived under the old
    /// rules is visibly of an older extraction even when its content hash is identical. Version 1 also stored
    /// <c>relations</c>, sentences picked from the description by a fixed phrase list; version 2 derives none, and a
    /// version-1 snapshot's <c>relations</c> field is ignored on read. What an author wrote is read by a model
    /// through page preparation, never classified here.</summary>
    public const int ExtractorVersion = 2;

    /// <summary>The contract note stored on every complete snapshot: enumeration is not paged, so there is nothing
    /// to truncate and completeness is purely a question of shape.</summary>
    public const string CompletenessNote = "modFiles is a non-paged list field; one response is the whole enumeration";

    /// <summary>The source's closed <c>ModFileCategory</c> enum. A category outside these seven is the source's schema
    /// changing under us: it is stored verbatim, treated as live, and NOTED on the page — never dropped, never guessed.</summary>
    public static readonly IReadOnlyList<string> KnownCategories =
        new[] { "MAIN", "UPDATE", "OPTIONAL", "OLD_VERSION", "MISCELLANEOUS", "REMOVED", "ARCHIVED" };

    internal static readonly JsonSerializerOptions StoreJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    readonly NexusCatalogOptions _o;
    readonly string _dir;
    readonly ConcurrentDictionary<int, Task<PageResult>> _inflight = new();
    readonly ConcurrentDictionary<int, (DateTime Stamp, SnapRead Read)> _cache = new();
    readonly object _budgetGate = new();
    int? _budgetLeft;

    /// <summary>Build a catalogue over <paramref name="options"/>. Creates the directory on demand, reads nothing eagerly.</summary>
    public NexusCatalog(NexusCatalogOptions options)
    {
        _o = options ?? throw new ArgumentNullException(nameof(options));
        _dir = _o.Dir;
        _budgetLeft = _o.RequestBudget;
        Directory.CreateDirectory(_dir);
    }

    /// <summary>The store directory in use.</summary>
    public string Dir => _dir;

    /// <summary>Requests still allowed by <see cref="NexusCatalogOptions.RequestBudget"/>, or null when unbounded.</summary>
    public int? BudgetRemaining { get { lock (_budgetGate) return _budgetLeft; } }

    // ── paths ────────────────────────────────────────────────────────────────────────────────────────────────────
    string PageDir(int modId) => Path.Combine(_dir, "pages", modId.ToString());
    string SnapshotPath(int modId) => Path.Combine(PageDir(modId), "snapshot.json");
    string OriginPath(int modId) => Path.Combine(PageDir(modId), "origin.txt");
    string RawDir(int modId) => Path.Combine(PageDir(modId), "raw");
    string HistoryPath(int modId) => Path.Combine(PageDir(modId), "history.jsonl");
    string AttemptsPath(int modId) => Path.Combine(PageDir(modId), "attempts.jsonl");
    string LockPath(int modId) => Path.Combine(_dir, "locks", modId + ".lock");

    // ── reading the store ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What one page's snapshot file says. <paramref name="Note"/> carries a corruption/unknown-schema
    /// sentence when there is one to carry.</summary>
    internal sealed record SnapRead(PageSnapshot? Snapshot, bool UnsupportedSchema, int? SchemaSeen, string? Note);

    SnapRead ReadSnapshot(int modId)
    {
        var path = SnapshotPath(modId);
        if (!File.Exists(path))
        {
            // A snapshot that WAS moved aside stays visible in the page's note until a new one is derived: a page
            // that reads 'miss' because its file was corrupt is a different story from one never fetched.
            var moved = LastHistory(modId, "corrupt-moved");
            return new SnapRead(null, false, null, moved?.Detail);
        }

        var stamp = File.GetLastWriteTimeUtc(path);
        if (_cache.TryGetValue(modId, out var hit) && hit.Stamp == stamp) return hit.Read;

        SnapRead read;
        try
        {
            var text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text);
            var seen = doc.RootElement.TryGetProperty("schemaVersion", out var sv) && sv.ValueKind == JsonValueKind.Number
                ? sv.GetInt32() : (int?)null;
            if (seen != SchemaVersion)
            {
                read = new SnapRead(null, true, seen,
                    $"schema {seen?.ToString() ?? "(absent)"} is not the schema {SchemaVersion} this build reads; "
                    + "refresh with a build that knows it or delete the snapshot. The file is left untouched.");
            }
            else
            {
                var snap = JsonSerializer.Deserialize<PageSnapshot>(text, StoreJson)
                           ?? throw new InvalidDataException("the snapshot parsed as null");
                read = new SnapRead(snap, false, seen, null);
            }
        }
        catch (Exception ex)
        {
            // Corrupt: MOVE it aside (never delete, never rebuild in place) and say where it went.
            var moved = Path.Combine(PageDir(modId), $"snapshot.corrupt-{Stamp(Now())}.json");
            var note = $"the snapshot did not parse ({ex.Message}); it was moved to {Path.GetFileName(moved)} and this page reads as a miss.";
            try { File.Move(path, moved, overwrite: true); } catch { /* the note still names it; a locked file surfaces on the next write */ }
            AppendHistory(modId, new HistoryEvent(Now(), "corrupt-moved", null, note));
            read = new SnapRead(null, false, null, note);
        }

        _cache[modId] = (stamp, read);
        return read;
    }

    DateTimeOffset Now() => _o.Clock();

    static string Stamp(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMddTHHmmssfff") + "Z";

    /// <inheritdoc cref="Peek"/>
    public PageSnapshot? Peek(int modId) => ReadSnapshot(modId).Snapshot;

    /// <summary>The page's state at the clock's current instant, with its last attempt beside it.</summary>
    public PageProvenance Provenance(int modId) => Provenance(modId, ReadSnapshot(modId), LastAttemptOf(modId));

    PageProvenance Provenance(int modId, SnapRead read, LastAttempt? last, string? extraNote = null)
    {
        var now = Now();
        var notes = new List<string>();
        if (!string.IsNullOrEmpty(read.Note)) notes.Add(read.Note!);
        if (!string.IsNullOrEmpty(extraNote)) notes.Add(extraNote!);

        if (read.UnsupportedSchema)
            return new PageProvenance(PageState.UnsupportedSchema, read.SchemaSeen?.ToString(), null, null, null, null,
                null, last, Join(notes));

        if (read.Snapshot is { } s)
        {
            foreach (var c in s.Files.Select(f => f.Category).Distinct(StringComparer.Ordinal))
                if (!KnownCategories.Contains(c, StringComparer.Ordinal))
                    notes.Add($"unknown category '{c}' — the source added a category this build does not know; treated as live.");

            var age = now - s.CheckedAt;
            var state = age <= _o.FreshFor ? PageState.Fresh : PageState.Stale;
            return new PageProvenance(state, null, s.FetchedAt, s.CheckedAt, s.ReadDate, s.ContentUnchangedSince,
                age, last, Join(notes));
        }

        // Only a server-STATED absence makes a page unavailable. A timeout, a 429, a 500, an unreadable body, no
        // route, a spent budget or a cancelled call say nothing about whether the page exists, so they leave it a
        // miss with the failure visible beside it — never a cached "this page is not there".
        if (last is { Outcome: "failed" } f && StatedAbsence.Contains(f.Kind ?? "") && now - f.At <= _o.NegativeFor)
            return new PageProvenance(PageState.Unavailable, f.Kind, null, null, null, null, null, last, Join(notes));

        return new PageProvenance(PageState.Miss, null, null, null, null, null, null, last, Join(notes));
    }

    /// <summary>The failure kinds that are the source SAYING the page is not available to us. Everything else is a
    /// transport problem or a non-answer, and neither is evidence about the page.</summary>
    static readonly HashSet<string> StatedAbsence = new(StringComparer.Ordinal) { "not-found", "forbidden", "graphql-error" };

    static string? Join(List<string> notes) => notes.Count == 0 ? null : string.Join(" ", notes);

    /// <summary>What the store holds: the directory, the schema written, and one row per page. No network.</summary>
    public CatalogStatus Status()
    {
        var rows = new List<(int, string, PageState, TimeSpan?, int, LastAttempt?)>();
        int files = 0;
        foreach (var modId in StoredPages())
        {
            var read = ReadSnapshot(modId);
            var prov = Provenance(modId, read, LastAttemptOf(modId));
            var n = read.Snapshot?.Files.Count ?? 0;
            files += n;
            rows.Add((modId, read.Snapshot?.Name ?? "(no snapshot)", prov.State, prov.Age, n, prov.LastAttempt));
        }
        rows.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return new CatalogStatus(_dir, SchemaVersion, rows.Count, files, rows);
    }

    /// <summary>Every page id the store has a directory for, ascending.</summary>
    public IReadOnlyList<int> StoredPages()
    {
        var root = Path.Combine(_dir, "pages");
        if (!Directory.Exists(root)) return Array.Empty<int>();
        var ids = new List<int>();
        foreach (var d in Directory.EnumerateDirectories(root))
            if (int.TryParse(Path.GetFileName(d), out var id)) ids.Add(id);
        ids.Sort();
        return ids;
    }

    /// <summary>The page's append-only history, oldest first.</summary>
    public IReadOnlyList<HistoryEvent> History(int modId)
    {
        var path = HistoryPath(modId);
        if (!File.Exists(path)) return Array.Empty<HistoryEvent>();
        var list = new List<HistoryEvent>();
        foreach (var line in File.ReadAllLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try { if (JsonSerializer.Deserialize<HistoryEvent>(line, StoreJson) is { } e) list.Add(e); }
            catch { /* one unreadable line never hides the rest of the history */ }
        }
        return list;
    }

    HistoryEvent? LastHistory(int modId, string kind)
    {
        HistoryEvent? found = null;
        foreach (var e in History(modId)) if (e.Kind == kind) found = e;
        return found;
    }

    LastAttempt? LastAttemptOf(int modId)
    {
        var path = AttemptsPath(modId);
        if (!File.Exists(path)) return null;
        string? last = null;
        foreach (var line in File.ReadLines(path)) if (!string.IsNullOrWhiteSpace(line)) last = line;
        if (last is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(last);
            var r = doc.RootElement;
            var at = r.TryGetProperty("at", out var a) && a.ValueKind == JsonValueKind.String
                     && DateTimeOffset.TryParse(a.GetString(), out var p) ? p : default;
            var outcome = r.TryGetProperty("outcome", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()! : "failed";
            var kind = r.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            var reqs = r.TryGetProperty("requests", out var q) && q.ValueKind == JsonValueKind.Number ? q.GetInt32() : 0;
            return new LastAttempt(at, outcome, kind, reqs);
        }
        catch { return null; }
    }

    // ── writing the store ────────────────────────────────────────────────────────────────────────────────────────

    void Fault(string stage) => _o.FaultInjection?.Invoke(stage);

    void AppendHistory(int modId, HistoryEvent e)
    {
        Fault("history");
        Directory.CreateDirectory(PageDir(modId));
        File.AppendAllText(HistoryPath(modId), JsonSerializer.Serialize(e, Compact) + "\n");
    }

    static readonly JsonSerializerOptions Compact = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    void AppendAttempt(int modId, DateTimeOffset at, string outcome, string? kind, int? httpStatus, long waitedMs, string message, int requests)
    {
        Fault("attempts");
        Directory.CreateDirectory(PageDir(modId));
        var line = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["at"] = at,
            ["outcome"] = outcome,
            ["kind"] = kind,
            ["httpStatus"] = httpStatus,
            ["waitedMs"] = waitedMs,
            ["message"] = message,
            ["requests"] = requests,
        }, Compact);
        File.AppendAllText(AttemptsPath(modId), line + "\n");
        RunLogNote($"nexus-catalog: page {modId} attempt {requests} {outcome}"
                   + (kind is null ? "" : $"({kind})") + $", waited {waitedMs} ms");
    }

    void RunLogNote(string text)
    {
        // The library never keeps a log of its own: it hands the line to the CALLER's note sink, so a caller's
        // timeline shows the waiting the catalogue did on its behalf rather than an unexplained gap.
        try { _o.Note?.Invoke(text); } catch { /* a note is never worth failing a fetch over */ }
    }

    string ArchiveRaw(int modId, JsonElement data, DateTimeOffset readAt, string readDate, string origin, string comment)
    {
        Fault("raw");
        var dir = RawDir(modId);
        Directory.CreateDirectory(dir);
        var name = $"{Stamp(readAt)}-{Guid.NewGuid().ToString("N")[..8]}.json";
        var envelope = new Dictionary<string, object?>
        {
            ["$comment"] = comment,
            // The instant at full precision: the snapshot's fetchedAt is this same value, and a reader that checks an
            // archive against its snapshot (SkySteward's pagetext catalogue origin) compares the two exactly. The source project
            // wrote whole seconds here, so a freshly fetched page never matched its own snapshot.
            ["readAt"] = EnvelopeInstant(readAt),
            ["readDate"] = readDate,
            ["modId"] = modId,
            ["source"] = origin,
            ["data"] = data,
        };
        Concord.Core.Util.AtomicFile.WriteAllBytes(Path.Combine(dir, name),
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope, StoreJson)));
        return name;
    }

    /// <summary>An envelope's <c>readAt</c>: the UTC instant with every digit the clock gave, so it round-trips to
    /// the exact <see cref="DateTimeOffset"/> a snapshot stores.</summary>
    internal static string EnvelopeInstant(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");

    void PruneRaw(int modId, string? keepName)
    {
        try
        {
            var dir = RawDir(modId);
            if (!Directory.Exists(dir)) return;
            var files = Directory.GetFiles(dir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal).ToList();
            for (int i = _o.RawRetention; i < files.Count; i++)
            {
                if (keepName is not null && string.Equals(Path.GetFileName(files[i]), keepName, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(files[i]); } catch { /* best effort */ }
            }
        }
        catch { /* pruning is hygiene; it never fails a write */ }
    }

    void WriteSnapshot(int modId, PageSnapshot snap, string? originRaw)
    {
        Fault("snapshot");
        Directory.CreateDirectory(PageDir(modId));
        Concord.Core.Util.AtomicFile.WriteAllBytes(SnapshotPath(modId),
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(snap, StoreJson)));
        if (originRaw is not null)
            try { File.WriteAllText(OriginPath(modId), originRaw); } catch { /* the prune keeps N newest regardless */ }
        _cache.TryRemove(modId, out _);
    }

    // ── D1: completeness ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Why one observation is not COMPLETE, or null when it is. The three conditions are D1's, in order:
    /// a <c>mod</c> object with the requested id, a <c>modFiles</c> ARRAY (empty counts), no GraphQL errors — the
    /// third is the source's job and is already a failure by the time an observation reaches here.</summary>
    public static string? IncompleteReason(JsonElement data, int modId)
    {
        if (data.ValueKind != JsonValueKind.Object) return "the observation carries no data object.";
        if (!data.TryGetProperty("mod", out var mod) || mod.ValueKind != JsonValueKind.Object)
            return "the observation carries no 'mod' object.";
        var got = mod.TryGetProperty("modId", out var mi)
            ? mi.ValueKind switch
            {
                JsonValueKind.Number when mi.TryGetInt32(out var n) => n,
                JsonValueKind.String when int.TryParse(mi.GetString(), out var s) => s,
                _ => (int?)null,
            }
            : null;
        if (got is null) return "the 'mod' object carries no readable modId.";
        if (got != modId) return $"the response is for mod {got}, not the requested {modId}.";
        if (!data.TryGetProperty("modFiles", out var mf)) return "the observation carries no 'modFiles' field.";
        if (mf.ValueKind == JsonValueKind.Null) return "'modFiles' is null, so the file list was not returned.";
        if (mf.ValueKind != JsonValueKind.Array)
            return $"'modFiles' is a {mf.ValueKind.ToString().ToLowerInvariant()}, not an array, so the file list cannot be read.";
        return null;
    }

    // ── D1/D2: deriving a snapshot ───────────────────────────────────────────────────────────────────────────────

    PageSnapshot Derive(int modId, JsonElement data, DateTimeOffset readAt, string readDate, PageSnapshot? prior,
                        string? sourceUrl, out List<HistoryEvent> events)
    {
        var mod = data.GetProperty("mod");
        var contentHash = Sha256(CanonicalJson(data));

        // A first snapshot is not a change: it appends ONE page-level event with the file count, not two hundred
        // "added" rows nobody asked for. Per-file history starts at the second observation.
        var first = prior is null;
        var priorById = prior?.Files.ToDictionary(f => f.FileId) ?? new Dictionary<int, CatalogFile>();
        var seen = new HashSet<int>();
        var observed = new List<(int FileId, string FileHash)>();
        var files = new List<CatalogFile>();
        events = new List<HistoryEvent>();

        foreach (var f in data.GetProperty("modFiles").EnumerateArray())
        {
            var fileId = Int(f, "fileId") ?? 0;
            var name = Str(f, "name") ?? "";
            var version = Str(f, "version");
            var category = Str(f, "category") ?? "";
            var date = Long(f, "date") ?? 0;
            var description = Str(f, "description");
            var changelog = StrList(f, "changelogText");
            var status = StatusOf(category);
            var hash = FileHash(name, version, category, date, description, changelog);

            priorById.TryGetValue(fileId, out var before);
            // A REMOVED-category file keeps the readAt of the FIRST observation that showed that category, so the
            // row says when the author pulled it, not when we last looked.
            DateTimeOffset? removedSeen = status == FileStatus.Removed
                ? (before is { Status: FileStatus.Removed, RemovedSeenAt: { } r } ? r : readAt)
                : null;

            files.Add(new CatalogFile(modId, fileId, name, version, category, date, DateUtc(date), description,
                changelog, Long(f, "sizeInBytes"), Bool(f, "primary"), Str(f, "uid"), status, hash, removedSeen, readAt));
            seen.Add(fileId);
            observed.Add((fileId, hash));

            if (first) { /* the page-level event carries the count */ }
            else if (before is null) events.Add(new HistoryEvent(readAt, "added", fileId, $"{name} ({category})"));
            else if (before.Status == FileStatus.Removed && status != FileStatus.Removed)
                events.Add(new HistoryEvent(readAt, "restored", fileId, $"{name} is back on the page as {category}"));
            else if (!string.Equals(before.FileHash, hash, StringComparison.Ordinal))
                events.Add(new HistoryEvent(readAt, "changed", fileId, Diff(before, name, version, category, date, description, changelog)));
        }

        // Prior files the observation did not carry: KEPT, marked removed, with the distinct 'absent' detail.
        foreach (var before in priorById.Values.OrderBy(f => f.FileId))
        {
            if (seen.Contains(before.FileId)) continue;
            var already = before.Status == FileStatus.Removed && before.RemovedSeenAt is not null;
            var removedAt = already ? before.RemovedSeenAt : readAt;
            files.Add(before with { Status = FileStatus.Removed, RemovedSeenAt = removedAt });
            if (!already)
                events.Add(new HistoryEvent(readAt, "removed", before.FileId,
                    $"absent since {readAt:yyyy-MM-ddTHH:mm:ssZ}, last seen {prior!.FetchedAt:yyyy-MM-ddTHH:mm:ssZ}"));
        }

        var descriptionRaw = Str(mod, "description");

        var substanceHash = SubstanceHashOf(mod, observed);
        var unchangedSince = prior is not null && string.Equals(prior.SubstanceHash, substanceHash, StringComparison.Ordinal)
            ? prior.ContentUnchangedSince ?? prior.FetchedAt
            : readAt;

        return new PageSnapshot(
            GameId: LiveSource.SkyrimSeGameId,
            ModId: modId,
            Name: Str(mod, "name") ?? $"mod {modId}",
            Version: Str(mod, "version"),
            Summary: Str(mod, "summary"),
            DescriptionRaw: descriptionRaw,
            Author: Str(mod, "author"),
            Category: Str(mod, "category"),
            Status: Str(mod, "status"),
            UpdatedAt: Str(mod, "updatedAt"),
            CreatedAt: Str(mod, "createdAt"),
            Requirements: Requirements(mod),
            Tags: Tags(mod),
            Files: files,
            ContentHash: contentHash,
            SchemaVersion: SchemaVersion,
            ExtractorVersion: ExtractorVersion,
            Completeness: "complete",
            FetchedAt: readAt,
            CheckedAt: readAt,
            ReadDate: readDate,
            ContentUnchangedSince: unchangedSince,
            SourceUrl: sourceUrl,
            SubstanceHash: substanceHash);
    }

    static string Diff(CatalogFile before, string name, string? version, string category, long date, string? description, IReadOnlyList<string> changelog)
    {
        var parts = new List<string>();
        if (!string.Equals(before.Name, name, StringComparison.Ordinal)) parts.Add($"name '{before.Name}' -> '{name}'");
        if (!string.Equals(before.Version, version, StringComparison.Ordinal)) parts.Add($"version '{before.Version ?? "unknown"}' -> '{version ?? "unknown"}'");
        if (!string.Equals(before.Category, category, StringComparison.Ordinal)) parts.Add($"category {before.Category} -> {category}");
        if (before.Date != date) parts.Add($"date {before.Date} -> {date}");
        if (!string.Equals(before.Description, description, StringComparison.Ordinal)) parts.Add("description changed");
        if (!before.ChangelogText.SequenceEqual(changelog, StringComparer.Ordinal)) parts.Add("changelog changed");
        return parts.Count == 0 ? "changed" : string.Join("; ", parts);
    }

    /// <summary>D2's status mapping over the source's closed seven-value category enum.</summary>
    public static FileStatus StatusOf(string category) => category switch
    {
        "OLD_VERSION" or "ARCHIVED" => FileStatus.Retired,
        "REMOVED" => FileStatus.Removed,
        _ => FileStatus.Live,   // MAIN/UPDATE/OPTIONAL/MISCELLANEOUS, and anything the source adds later (noted on the page)
    };

    /// <summary>The per-file change detector: sha256 over name|version|category|date|description|changelogText.
    /// A null version or description hashes as an empty string, which is stated rather than hidden — the pair
    /// (null, "") is not a change anyone can act on.</summary>
    public static string FileHash(string name, string? version, string category, long date, string? description, IReadOnlyList<string> changelog)
        => Sha256(string.Join("|", name, version ?? "", category, date.ToString(), description ?? "", string.Join("\n", changelog)));

    static IReadOnlyList<CatalogRequirement> Requirements(JsonElement mod)
    {
        var list = new List<CatalogRequirement>();
        if (mod.TryGetProperty("modRequirements", out var mr) && mr.ValueKind == JsonValueKind.Object
            && mr.TryGetProperty("nexusRequirements", out var nr) && nr.ValueKind == JsonValueKind.Object
            && nr.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
            foreach (var n in nodes.EnumerateArray())
                list.Add(new CatalogRequirement(
                    Str(n, "modId") ?? (Int(n, "modId")?.ToString() ?? ""),
                    Str(n, "modName") ?? "",
                    Str(n, "url"),
                    Str(n, "notes"),
                    Bool(n, "externalRequirement") ?? false));
        return list;
    }

    static IReadOnlyList<string> Tags(JsonElement mod)
    {
        var list = new List<string>();
        if (mod.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array)
            foreach (var x in t.EnumerateArray())
            {
                var n = x.ValueKind == JsonValueKind.Object ? Str(x, "name") : (x.ValueKind == JsonValueKind.String ? x.GetString() : null);
                if (!string.IsNullOrWhiteSpace(n)) list.Add(n!);
            }
        return list;
    }

    // ── tolerant readers (a missing or wrong-typed field reads as null, never a throw — Q3) ──────────────────────
    static string? Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static int? Int(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
    static long? Long(JsonElement e, string p)
    {
        if (!e.TryGetProperty(p, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var s)) return s;
        return null;
    }
    static bool? Bool(JsonElement e, string p) => e.TryGetProperty(p, out var v)
        ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => (bool?)null } : null;
    static IReadOnlyList<string> StrList(JsonElement e, string p)
    {
        if (!e.TryGetProperty(p, out var v) || v.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
        var list = new List<string>();
        foreach (var x in v.EnumerateArray()) if (x.ValueKind == JsonValueKind.String && x.GetString() is { } s) list.Add(s);
        return list;
    }
    static DateTimeOffset? DateUtc(long unixSeconds)
    {
        if (unixSeconds <= 0) return null;
        try { return DateTimeOffset.FromUnixTimeSeconds(unixSeconds); } catch { return null; }
    }

    // ── hashing ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A canonical rendering of a JSON value, written out BY HAND rather than through an encoder.
    ///
    /// The rule set is fixed and independently reproducible, because an oracle in another language has to be able to
    /// produce the same bytes: object keys sorted by code point, no whitespace anywhere, numbers as their raw text,
    /// <c>true</c>/<c>false</c>/<c>null</c> literal, and strings escaping ONLY the quote, the backslash and
    /// U+0000-U+001F (as the short forms where they exist, otherwise \u00xx with LOWER-CASE hex). Everything else is
    /// raw: the apostrophe, angle brackets, ampersand, plus, U+007F, U+2028, U+2029 and every non-ASCII character.
    /// It is byte-for-byte Python's <c>json.dumps(x, sort_keys=True, separators=(',',':'), ensure_ascii=False)</c>.
    ///
    /// Not <c>Utf8JsonWriter</c>: every built-in encoder, the "unsafe relaxed" one included, escapes some characters
    /// this rule leaves alone (U+00A0 and U+FEFF are the two that actually occur in the measured corpus), which
    /// silently produced a different content hash — and therefore a different paging token — from an independent
    /// implementation of the same definition. A hash a second implementation cannot reproduce is not a hash anyone
    /// can check, so the writer is spelled out here rather than delegated.</summary>
    public static string CanonicalJson(JsonElement e)
    {
        var sb = new StringBuilder();
        WriteCanonical(e, sb);
        return sb.ToString();
    }

    static void WriteCanonical(JsonElement e, StringBuilder sb)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                sb.Append('{');
                var firstProp = true;
                foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!firstProp) sb.Append(',');
                    firstProp = false;
                    WriteCanonicalString(p.Name, sb);
                    sb.Append(':');
                    WriteCanonical(p.Value, sb);
                }
                sb.Append('}');
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                var firstItem = true;
                foreach (var x in e.EnumerateArray())
                {
                    if (!firstItem) sb.Append(',');
                    firstItem = false;
                    WriteCanonical(x, sb);
                }
                sb.Append(']');
                break;
            case JsonValueKind.String:
                WriteCanonicalString(e.GetString() ?? "", sb);
                break;
            case JsonValueKind.True: sb.Append("true"); break;
            case JsonValueKind.False: sb.Append("false"); break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined: sb.Append("null"); break;
            default: sb.Append(e.GetRawText()); break;   // numbers, exactly as they arrived
        }
    }

    static void WriteCanonicalString(string s, StringBuilder sb)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    /// <summary>The keys the substance hash deliberately does NOT see. They are counters: a download tick is not a
    /// change to the page's substance, and treating it as one would invalidate every piece of dependent advice each
    /// time somebody downloads the mod.</summary>
    static readonly HashSet<string> SubstanceExcluded = new(StringComparer.Ordinal) { "endorsements", "downloads" };

    /// <summary>The CHANGE signal: sha256 (lower-case hex) over the canonical JSON of
    /// <c>{ "files": [[fileId, fileHash], … sorted by fileId], "mod": &lt;the mod object minus endorsements and
    /// downloads&gt; }</c>, where <c>fileHash</c> is the per-file detector. It answers "did anything a reader would act
    /// on change", where the whole-response <c>contentHash</c> answers "is this byte-for-byte the same observation".
    ///
    /// Two things make the distinction load-bearing rather than tidy. A counter ticking between two observations
    /// changes the whole response and nothing else; and widening the query (this build added <c>sizeInBytes</c>,
    /// <c>primary</c> and <c>uid</c>) changes the whole response for every page at once, so an older archived
    /// envelope would otherwise read as a change on import. Both would move "last changed" for no reason.
    ///
    /// <b>The stated limit:</b> a counter-only change, and a change confined to <c>sizeInBytes</c>, <c>primary</c> or
    /// <c>uid</c>, are invisible to the change signal BY DESIGN. They are still stored, and still visible in the raw
    /// archive and in <c>contentHash</c>.</summary>
    static string SubstanceHashOf(JsonElement mod, IEnumerable<(int FileId, string FileHash)> observed)
    {
        var sb = new StringBuilder();
        sb.Append("{\"files\":[");
        var first = true;
        foreach (var (fileId, fileHash) in observed.OrderBy(f => f.FileId))
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append('[').Append(fileId).Append(',');
            WriteCanonicalString(fileHash, sb);
            sb.Append(']');
        }
        sb.Append("],\"mod\":");
        WriteCanonicalExcluding(mod, sb, SubstanceExcluded);
        sb.Append('}');
        return Sha256(sb.ToString());
    }

    /// <summary>Canonical JSON for one object with some TOP-LEVEL keys left out. Same rules as
    /// <see cref="CanonicalJson"/> everywhere else, so the excluded keys are the only difference.</summary>
    static void WriteCanonicalExcluding(JsonElement e, StringBuilder sb, HashSet<string> skip)
    {
        if (e.ValueKind != JsonValueKind.Object) { WriteCanonical(e, sb); return; }
        sb.Append('{');
        var first = true;
        foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (skip.Contains(p.Name)) continue;
            if (!first) sb.Append(',');
            first = false;
            WriteCanonicalString(p.Name, sb);
            sb.Append(':');
            WriteCanonical(p.Value, sb);
        }
        sb.Append('}');
    }

    static string Sha256(string s)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(s));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    // ── D4: import ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Record an observation a CALLER already holds — the tool made the request, so the catalogue does not make it
    /// again. Behaves in every other respect exactly like a fetch this catalogue performed: it takes the page's lock,
    /// archives the raw envelope first (with the caller's own <paramref name="source"/> string), applies D1's
    /// completeness rule, derives and atomically swaps the snapshot, appends the history, and stamps
    /// <c>checkedAt = fetchedAt = readAt</c> — because this IS a fresh check against the source, which is what
    /// separates it from <see cref="Import(JsonElement, string)"/>.
    ///
    /// Two deliberate differences from a fetch. It does not touch the catalogue's request budget: the request was the
    /// caller's, and charging it twice would make a budget mean two different things. And it never regresses a newer
    /// snapshot — an observation older than what is stored is archived as evidence and refused as
    /// <c>recorded-older</c>, exactly as an old envelope is on import.
    /// </summary>
    public PageResult RecordObservation(int modId, JsonElement data, DateTimeOffset readAt, string readDate, string source)
    {
        readAt = readAt.ToUniversalTime();

        // Evidence first, and OUTSIDE the lock: the caller has already spent the request, so the bytes must survive
        // even a contended page.
        var rawName = ArchiveRaw(modId, data, readAt, readDate, source,
            $"recorded by Concord's Nexus catalogue (ported from SkySteward) from {source}. 'data' is the raw GraphQL data element, verbatim; "
            + "readAt/readDate/source are the catalogue's, beside it and never inside it.");

        var (handle, waited) = AcquireLockAsync(modId, CancellationToken.None).ConfigureAwait(false).GetAwaiter().GetResult();
        if (handle is null)
        {
            var read0 = ReadSnapshot(modId);
            return new PageResult(modId, read0.Snapshot,
                Provenance(modId, read0, LastAttemptOf(modId),
                    $"locked-by-another-writer: the observation was archived as {rawName} but the page's lock was held "
                    + "for the whole wait, so it was not applied."),
                1, 1, waited, false, read0.Snapshot is null ? "none" : "snapshot");
        }

        using (handle)
        {
            var reason = IncompleteReason(data, modId);
            if (reason is not null)
            {
                AppendAttempt(modId, readAt, "incomplete", null, null, waited, $"{reason} (recorded from {source})", 1);
                AppendHistory(modId, new HistoryEvent(readAt, "incomplete", null, $"{reason} (archived as {rawName} from {source})"));
                PruneRaw(modId, ReadOrigin(modId));
                var read1 = ReadSnapshot(modId);
                return new PageResult(modId, read1.Snapshot,
                    Provenance(modId, read1, LastAttemptOf(modId),
                        $"the recorded observation is incomplete — {reason} The stored snapshot is unchanged."),
                    1, 1, waited, false, read1.Snapshot is null ? "none" : "snapshot");
            }

            var prior = ReadSnapshot(modId).Snapshot;
            if (prior is not null && readAt <= prior.FetchedAt)
            {
                AppendHistory(modId, new HistoryEvent(readAt, "recorded-older", null,
                    $"archived {rawName} from {source}; the stored snapshot was fetched "
                    + $"{prior.FetchedAt:yyyy-MM-ddTHH:mm:ssZ} and is not regressed."));
                PruneRaw(modId, ReadOrigin(modId));
                var read2 = ReadSnapshot(modId);
                return new PageResult(modId, read2.Snapshot,
                    Provenance(modId, read2, LastAttemptOf(modId),
                        $"recorded-older: the observation was read {readAt:yyyy-MM-ddTHH:mm:ssZ}, which is not newer than "
                        + $"the stored snapshot's {prior.FetchedAt:yyyy-MM-ddTHH:mm:ssZ}; it is archived and the snapshot "
                        + "is untouched."),
                    1, 1, waited, false, "snapshot");
            }

            try
            {
                var snap = Derive(modId, data, readAt, readDate, prior, PageUrl(modId), out var events);
                var unchanged = prior is not null && string.Equals(prior.SubstanceHash, snap.SubstanceHash, StringComparison.Ordinal);
                WriteSnapshot(modId, snap, rawName);
                AppendAttempt(modId, readAt, "complete", null, null, waited, $"{snap.Files.Count} file(s) recorded from {source}", 1);
                AppendHistory(modId, new HistoryEvent(readAt, unchanged ? "unchanged" : "fetched", null,
                    unchanged
                        ? $"substance hash unchanged since {snap.ContentUnchangedSince:yyyy-MM-ddTHH:mm:ssZ} (recorded from {source})"
                        : $"{snap.Files.Count} file(s) from {rawName} (recorded from {source})"));
                foreach (var e in events) AppendHistory(modId, e);
                PruneRaw(modId, rawName);
                return new PageResult(modId, snap, Provenance(modId), 1, 1, waited, false, "fetch");
            }
            catch (Exception ex)
            {
                var note = $"the observation was archived as {rawName} but the store write failed ({ex.Message}); "
                           + "the previous snapshot is still what this page serves.";
                try { AppendAttempt(modId, readAt, "failed", "store-write", null, waited, note, 1); } catch { }
                var read3 = ReadSnapshot(modId);
                return new PageResult(modId, read3.Snapshot, Provenance(modId, read3, LastAttemptOf(modId), note),
                    1, 1, waited, false, read3.Snapshot is null ? "none" : "snapshot");
            }
        }
    }

    /// <summary>Import an archived envelope from a file path.</summary>
    public ImportResult ImportFile(string envelopePath)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(File.ReadAllText(envelopePath)); }
        catch (Exception ex)
        {
            return new ImportResult(0, false, "refused", $"'{Path.GetFileName(envelopePath)}' did not parse ({ex.Message}).",
                new PageProvenance(PageState.Miss, null, null, null, null, null, null, null, null));
        }
        using (doc) return Import(doc.RootElement, envelopePath);
    }

    /// <summary>Import an archived envelope (the raw envelope of docs/NEXUS-CATALOG.md). The import keeps the envelope's OWN dates — a local
    /// read never advances what the source was last checked — and never regresses a newer snapshot. The raw envelope
    /// is archived either way, including when the observation turns out to be INCOMPLETE: it is evidence.</summary>
    public ImportResult Import(JsonElement envelope, string originDescription)
    {
        PageProvenance Refuse(int modId, string reason) =>
            new(PageState.Miss, null, null, null, null, null, null, null, reason);

        if (envelope.ValueKind != JsonValueKind.Object)
            return new ImportResult(0, false, "refused", "the envelope is not a JSON object.", Refuse(0, "not an object"));

        var readAtText = Str(envelope, "readAt");
        if (string.IsNullOrWhiteSpace(readAtText) || !DateTimeOffset.TryParse(readAtText, out var readAt))
            return new ImportResult(0, false, "refused",
                "the envelope carries no readAt, so the instant the source was actually read is unknown. "
                + "An envelope without its read time is refused rather than stamped with now.",
                Refuse(0, "no readAt"));
        readAt = readAt.ToUniversalTime();

        if (!envelope.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            return new ImportResult(0, false, "refused", "the envelope carries no 'data' object.", Refuse(0, "no data"));

        // A file's archive listing, not a page: its own rules (NexusCatalogContents.cs).
        if (data.TryGetProperty("modFileContents", out _))
            return ImportContents(envelope, data, originDescription);

        var modId = Int(envelope, "modId")
                    ?? (data.TryGetProperty("mod", out var m0) && m0.ValueKind == JsonValueKind.Object ? Int(m0, "modId") : null)
                    ?? 0;
        if (modId <= 0)
            return new ImportResult(0, false, "refused", "the envelope names no modId and its data carries none.", Refuse(0, "no modId"));

        var readDate = Str(envelope, "readDate") ?? readAt.UtcDateTime.ToString("yyyy-MM-dd");
        var origin = Str(envelope, "source") ?? originDescription;

        // Evidence first, always: the envelope is archived before anything is derived from it.
        var rawName = ArchiveRaw(modId, data, readAt, readDate, origin,
            $"imported by Concord's Nexus catalogue (ported from SkySteward) from {originDescription}. 'data' is the raw GraphQL data element, verbatim.");

        var reason = IncompleteReason(data, modId);
        if (reason is not null)
        {
            AppendHistory(modId, new HistoryEvent(readAt, "incomplete", null, $"import refused: {reason}"));
            var prov0 = Provenance(modId);
            return new ImportResult(modId, false, "refused",
                $"the envelope's observation is INCOMPLETE — {reason} An incomplete observation is archived as evidence "
                + "but never becomes a snapshot.", prov0);
        }

        var prior = ReadSnapshot(modId).Snapshot;
        if (prior is not null && readAt <= prior.FetchedAt)
        {
            AppendHistory(modId, new HistoryEvent(readAt, "imported-older", null,
                $"archived {rawName}; the stored snapshot was fetched {prior.FetchedAt:yyyy-MM-ddTHH:mm:ssZ} and is not regressed."));
            PruneRaw(modId, ReadOrigin(modId));
            return new ImportResult(modId, false, "imported-older",
                $"the envelope was read {readAt:yyyy-MM-ddTHH:mm:ssZ}, which is not newer than the stored snapshot's "
                + $"{prior.FetchedAt:yyyy-MM-ddTHH:mm:ssZ}; the raw observation is archived and the snapshot is untouched.",
                Provenance(modId));
        }

        var snap = Derive(modId, data, readAt, readDate, prior, PageUrl(modId), out var events);
        WriteSnapshot(modId, snap, rawName);
        AppendHistory(modId, new HistoryEvent(readAt, "imported", null,
            $"{snap.Files.Count} file(s) from {rawName}; readDate {readDate} kept (an import never stamps now)."));
        if (prior is not null && string.Equals(prior.SubstanceHash, snap.SubstanceHash, StringComparison.Ordinal))
            AppendHistory(modId, new HistoryEvent(readAt, "unchanged", null,
                $"substance hash unchanged since {snap.ContentUnchangedSince:yyyy-MM-ddTHH:mm:ssZ}"));
        foreach (var e in events) AppendHistory(modId, e);
        PruneRaw(modId, rawName);

        return new ImportResult(modId, prior is not null, "imported", null, Provenance(modId));
    }

    string? ReadOrigin(int modId)
    {
        try { return File.Exists(OriginPath(modId)) ? File.ReadAllText(OriginPath(modId)).Trim() : null; }
        catch { return null; }
    }

    static string PageUrl(int modId) => $"https://www.nexusmods.com/skyrimspecialedition/mods/{modId}";

    // ── D4: serving and fetching ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>Serve one page under <paramref name="mode"/>, fetching only if the mode and the state say so.
    /// <paramref name="requestBudget"/> is an optional ceiling for THIS CALL: the effective ceiling is the smaller of
    /// it and whatever remains of the instance-wide <see cref="NexusCatalogOptions.RequestBudget"/>, and every attempt
    /// counts against both. A caller that shared another call's in-flight fetch makes no attempts and so spends
    /// nothing from either.</summary>
    public async Task<PageResult> GetPageAsync(int modId, RefreshMode mode, CancellationToken ct, int? requestBudget = null)
    {
        var read = ReadSnapshot(modId);
        var prov = Provenance(modId, read, LastAttemptOf(modId));

        if (prov.State == PageState.UnsupportedSchema)
            return new PageResult(modId, null, prov, 0, 0, 0, false, "none");

        bool wants = mode switch
        {
            RefreshMode.Offline => false,
            RefreshMode.Force => true,
            _ => prov.State is PageState.Miss or PageState.Stale,
        };

        if (!wants)
            return new PageResult(modId, read.Snapshot, prov, 0, 0, 0, false, read.Snapshot is null ? "none" : "snapshot");

        if (_o.Source is null)
        {
            var note = _o.NoSourceNote ?? "this catalogue has no source configured, so it is offline by construction; nothing was fetched.";
            return new PageResult(modId, read.Snapshot,
                Provenance(modId, read, prov.LastAttempt, note), 0, 0, 0, false,
                read.Snapshot is null ? "none" : "snapshot");
        }

        // In-process coalescing: concurrent callers for the same page share ONE fetch, and the sharers say so rather
        // than reporting a request they did not make.
        var tcs = new TaskCompletionSource<PageResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = _inflight.GetOrAdd(modId, tcs.Task);
        if (!ReferenceEquals(running, tcs.Task))
        {
            var shared = await running.ConfigureAwait(false);
            return shared with { RequestsAttempted = 0, RequestsSucceeded = 0, WaitedMs = 0, Coalesced = true };
        }

        try
        {
            var result = await FetchAsync(modId, mode, ct, new CallBudget(requestBudget)).ConfigureAwait(false);
            tcs.SetResult(result);
            return result;
        }
        catch (Exception ex)
        {
            tcs.SetException(ex);
            throw;
        }
        finally
        {
            _inflight.TryRemove(modId, out _);
        }
    }

    async Task<PageResult> FetchAsync(int modId, RefreshMode mode, CancellationToken ct, CallBudget call)
    {
        long waited = 0;
        int attempted = 0, succeeded = 0;

        var checkedBefore = ReadSnapshot(modId).Snapshot?.CheckedAt;
        var (handle, lockWaitMs) = await AcquireLockAsync(modId, ct).ConfigureAwait(false);
        waited += lockWaitMs;
        if (handle is null)
        {
            // Another writer holds the page. Re-read: it may have written a NEWER snapshot while we waited, in which
            // case the wait bought us the answer and no request is needed. "Newer" is the test, not "fresh" — a page
            // that was already fresh before the wait was not refreshed BY the other writer.
            var afterRead = ReadSnapshot(modId);
            var afterProv = Provenance(modId, afterRead, LastAttemptOf(modId));
            var moved = afterRead.Snapshot is { } a && (checkedBefore is null || a.CheckedAt > checkedBefore);
            var note = moved
                ? "another writer refreshed this page while we waited on its lock; served from the snapshot it wrote."
                : $"locked-by-another-writer: the page's lock was held for the whole {_o.LockWait.TotalSeconds:0.#} s wait, "
                  + "so nothing was fetched and what the store already had is served.";
            return new PageResult(modId, afterRead.Snapshot,
                Provenance(modId, afterRead, afterProv.LastAttempt, note), 0, 0, waited, false,
                afterRead.Snapshot is null ? "none" : "snapshot");
        }

        using (handle)
        {
            // Another process may have written while we waited: an ifStale caller does not re-ask for what is now fresh.
            var read = ReadSnapshot(modId);
            var prov = Provenance(modId, read, LastAttemptOf(modId));
            if (mode == RefreshMode.IfStale && prov.State == PageState.Fresh
                && read.Snapshot is { } fresher && (checkedBefore is null || fresher.CheckedAt > checkedBefore))
                return new PageResult(modId, read.Snapshot,
                    Provenance(modId, read, prov.LastAttempt, "another writer refreshed this page while we waited on its lock; no request was made."),
                    0, 0, waited, false, "snapshot");

            SourceFailure? lastFailure = null;
            for (int attempt = 1; attempt <= Math.Max(1, _o.MaxAttempts); attempt++)
            {
                if (!TakeBudget(call))
                {
                    // No request LEFT the process, so none is counted: the refusal is recorded as an attempt-failed
                    // event with a request count of zero rather than as a request the caller never made.
                    lastFailure = new SourceFailure(SourceFailureKind.BudgetExhausted,
                        "the request budget is spent, so no request was made.");
                    AppendAttempt(modId, Now(), "failed", Kind(lastFailure), null, waited, lastFailure.Message, attempted);
                    break;
                }

                attempted++;
                var res = await _o.Source!.FetchModDetailAsync(modId, ct).ConfigureAwait(false);

                if (res.Ok)
                {
                    succeeded++;
                    var readAt = Now();
                    var readDate = readAt.ToLocalTime().ToString("yyyy-MM-dd");
                    var rawName = ArchiveRaw(modId, res.Data, readAt, readDate, LiveSource.OriginDescription,
                        "archived by Concord's Nexus catalogue (ported from SkySteward). 'data' is the raw GraphQL data element, verbatim; "
                        + "readAt/readDate/source are the catalogue's, beside it and never inside it.");

                    var reason = IncompleteReason(res.Data, modId);
                    if (reason is not null)
                    {
                        // Archived as evidence, recorded as a failed attempt, and that is ALL: no snapshot is
                        // replaced and no file is marked removed on the strength of a response we could not read.
                        AppendAttempt(modId, readAt, "incomplete", null, null, waited, reason, attempted);
                        AppendHistory(modId, new HistoryEvent(readAt, "incomplete", null, $"{reason} (archived as {rawName})"));
                        PruneRaw(modId, ReadOrigin(modId));
                        var r2 = ReadSnapshot(modId);
                        return new PageResult(modId, r2.Snapshot,
                            Provenance(modId, r2, LastAttemptOf(modId),
                                $"the source answered but the observation is incomplete — {reason} The stored snapshot is unchanged."),
                            attempted, succeeded, waited, false, r2.Snapshot is null ? "none" : "snapshot");
                    }

                    var prior = ReadSnapshot(modId).Snapshot;
                    var unchanged = prior is not null;
                    try
                    {
                        var snap = Derive(modId, res.Data, readAt, readDate, prior, PageUrl(modId), out var events);
                        unchanged = prior is not null && string.Equals(prior.SubstanceHash, snap.SubstanceHash, StringComparison.Ordinal);
                        WriteSnapshot(modId, snap, rawName);
                        AppendAttempt(modId, readAt, "complete", null, null, waited, $"{snap.Files.Count} file(s)", attempted);
                        AppendHistory(modId, new HistoryEvent(readAt, unchanged ? "unchanged" : "fetched", null,
                            unchanged ? $"content hash unchanged since {snap.ContentUnchangedSince:yyyy-MM-ddTHH:mm:ssZ}" : $"{snap.Files.Count} file(s) from {rawName}"));
                        foreach (var e in events) AppendHistory(modId, e);
                        PruneRaw(modId, rawName);
                        // The page is stored; now the archive listings its files still need, under the same budget.
                        var (ca, cs) = await ReadContentsAsync(modId, snap, call, ct).ConfigureAwait(false);
                        return new PageResult(modId, snap, Provenance(modId), attempted + ca, succeeded + cs, waited, false, "fetch");
                    }
                    catch (Exception ex)
                    {
                        // A store write failed (a full disk, a permission, the guard's fault seam). The raw evidence is
                        // on disk and the PREVIOUS snapshot is still current — say so rather than pretending either way.
                        var note = $"the observation was archived as {rawName} but the store write failed ({ex.Message}); "
                                   + "the previous snapshot is still what this page serves.";
                        try { AppendAttempt(modId, readAt, "failed", "store-write", null, waited, note, attempted); } catch { }
                        var r3 = ReadSnapshot(modId);
                        return new PageResult(modId, r3.Snapshot, Provenance(modId, r3, LastAttemptOf(modId), note),
                            attempted, succeeded, waited, false, r3.Snapshot is null ? "none" : "snapshot");
                    }
                }

                lastFailure = res.Failure!;
                var retryable = Retryable(lastFailure);
                var isLast = attempt >= Math.Max(1, _o.MaxAttempts) || !retryable;
                var wait = isLast ? TimeSpan.Zero : WaitFor(attempt, lastFailure);
                AppendAttempt(modId, Now(), "failed", Kind(lastFailure), lastFailure.HttpStatus,
                    waited + (long)wait.TotalMilliseconds, lastFailure.Message, attempted);
                if (isLast) break;
                waited += (long)wait.TotalMilliseconds;
                await Wait(wait, ct).ConfigureAwait(false);
            }

            var after = ReadSnapshot(modId);
            var kind = lastFailure is null ? null : Kind(lastFailure);
            var failNote = lastFailure is null ? null
                : after.Snapshot is null
                    ? lastFailure.Message
                    : lastFailure.Kind == SourceFailureKind.NotFound
                        ? $"the source no longer returns this page; last complete snapshot from {after.Snapshot.ReadDate}."
                        : $"the refresh failed ({lastFailure.Message}) — the stored snapshot from {after.Snapshot.ReadDate} is what this page serves.";
            _ = kind;
            return new PageResult(modId, after.Snapshot,
                Provenance(modId, after, LastAttemptOf(modId), failNote), attempted, succeeded, waited, false,
                after.Snapshot is null ? "none" : "snapshot");
        }
    }

    /// <summary>The kind spelling recorded in <c>attempts.jsonl</c> and reported beside a state. An HTTP 403/404 is
    /// spelled as the ABSENCE it is (forbidden / not-found) rather than as a generic http-error, because the two are
    /// treated differently: an absence is cached for NegativeFor, a transport failure never is.</summary>
    static string Kind(SourceFailure f) => f.Kind switch
    {
        SourceFailureKind.RateLimited => "rate-limited",
        SourceFailureKind.HttpError => f.HttpStatus switch { 403 => "forbidden", 404 => "not-found", _ => "http-error" },
        SourceFailureKind.GraphQlError => "graphql-error",
        SourceFailureKind.NotFound => "not-found",
        SourceFailureKind.BudgetExhausted => "budget-exhausted",
        _ => f.Kind.ToString().ToLowerInvariant(),
    };

    /// <summary>D4's retry whitelist: rate-limited, timeout, HTTP 5xx and unreadable. Everything else — not-found,
    /// a GraphQL error, a 4xx other than 429, offline, cancelled, an exhausted budget — cannot be changed by asking
    /// again, so it is not asked again. An INCOMPLETE observation is not on the list either: the source answered.</summary>
    static bool Retryable(SourceFailure f) => f.Kind switch
    {
        SourceFailureKind.RateLimited or SourceFailureKind.Timeout or SourceFailureKind.Unreadable => true,
        SourceFailureKind.HttpError => f.HttpStatus >= 500 && f.HttpStatus < 600,
        _ => false,
    };

    TimeSpan WaitFor(int attempt, SourceFailure f)
    {
        if (f.Kind == SourceFailureKind.RateLimited && f.RetryAfter is { } ra)
            return ra > _o.MaxRetryAfter ? _o.MaxRetryAfter : (ra < TimeSpan.Zero ? TimeSpan.Zero : ra);
        var b = _o.Backoff;
        if (b is null || b.Count == 0) return TimeSpan.Zero;
        return b[Math.Min(attempt - 1, b.Count - 1)];
    }

    Task Wait(TimeSpan d, CancellationToken ct)
        => d <= TimeSpan.Zero ? Task.CompletedTask : (_o.Delay ?? ((t, c) => Task.Delay(t, c)))(d, ct);

    /// <summary>One call's own attempt ceiling, on top of the instance's. Mutable, and owned by the single call
    /// that created it — a coalesced sharer never reaches the fetch, so it never spends from either.</summary>
    internal sealed class CallBudget
    {
        public CallBudget(int? left) => Left = left;
        public int? Left { get; set; }
    }

    /// <summary>Spend one attempt against BOTH ceilings, or refuse. The effective ceiling for a call is the smaller of
    /// its own and what remains of the instance's, because an attempt is one request either way.</summary>
    bool TakeBudget(CallBudget call)
    {
        lock (_budgetGate)
        {
            if (_budgetLeft is <= 0) return false;
            if (call.Left is <= 0) return false;
            if (_budgetLeft is not null) _budgetLeft--;
            if (call.Left is not null) call.Left--;
            return true;
        }
    }

    async Task<(FileStream? Handle, long WaitedMs)> AcquireLockAsync(int modId, CancellationToken ct)
    {
        // The lock directory is created HERE, not by one caller: a missing directory surfaces as an IOException from
        // the FileStream, which the poll loop below cannot tell from a held lock — so every caller that forgot to
        // create it would silently read as "another writer holds this page" and apply nothing. RecordObservation did
        // exactly that until the guard caught it.
        Directory.CreateDirectory(Path.Combine(_dir, "locks"));
        var path = LockPath(modId);
        var sw = Stopwatch.StartNew();
        // The poll count is bounded as well as the wall clock: a guard that injects a zero-time Delay must not spin
        // for a real second, and a production caller must not give up before its LockWait.
        var maxPolls = Math.Max(1, (int)Math.Ceiling(_o.LockWait.TotalMilliseconds / 250.0));
        for (int poll = 0; ; poll++)
        {
            try
            {
                // Concord: a lock taken at the first try waited for nothing. The time the open itself took (a
                // millisecond under load) is not a wait; counting it made the guard's exact 9000 ms check flaky.
                return (new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None), poll == 0 ? 0 : sw.ElapsedMilliseconds);
            }
            catch (IOException)
            {
                if (poll >= maxPolls || sw.Elapsed >= _o.LockWait) return (null, sw.ElapsedMilliseconds);
                await Wait(TimeSpan.FromMilliseconds(250), ct).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                if (poll >= maxPolls || sw.Elapsed >= _o.LockWait) return (null, sw.ElapsedMilliseconds);
                await Wait(TimeSpan.FromMilliseconds(250), ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Serve several pages, accumulating the request and wait totals. <paramref name="requestBudget"/> is
    /// one ceiling for the WHOLE call, spent across the pages in order; the result's <c>BudgetRemaining</c> reports
    /// what is left of it, or of the instance ceiling when no per-call one was given (null when there is neither).</summary>
    public async Task<RefreshResult> RefreshAsync(IReadOnlyList<int> modIds, RefreshMode mode, CancellationToken ct, int? requestBudget = null)
    {
        var pages = new List<PageResult>();
        int attempted = 0, succeeded = 0;
        long waited = 0;
        var left = requestBudget;
        foreach (var id in modIds)
        {
            var r = await GetPageAsync(id, mode, ct, left).ConfigureAwait(false);
            pages.Add(r);
            attempted += r.RequestsAttempted;
            succeeded += r.RequestsSucceeded;
            waited += r.WaitedMs;
            // The per-call ceiling is shared across the pages of ONE refresh: five pages under a budget of three make
            // three attempts in total, not three each.
            if (left is not null) left = Math.Max(0, left.Value - r.RequestsAttempted);
        }
        return new RefreshResult(pages, attempted, succeeded, waited, requestBudget is null ? BudgetRemaining : left);
    }

    // ── D3: search ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Search the store's files (D3). Pure over what is already stored: it never fetches, and it says which
    /// pages of the requested scope it could not search.</summary>
    public SearchResult Search(FileSearchQuery query) => NexusFileSearch.Run(this, query);

    /// <summary>D3's normalisation <c>N(s)</c>, public so a caller can show a reader exactly what was matched.</summary>
    public static string NormalizeForSearch(string s) => NexusFileSearch.Normalize(s);

    /// <summary>The fixed sentence every non-empty search result carries: a match is a lead, not a verdict.</summary>
    public static string LeadSentence => NexusFileSearch.LeadSentence;

    /// <summary>What a hit reports about the FILE's own requirements: the source does not expose them.</summary>
    public static string FileRequirementsUnknown => NexusFileSearch.FileRequirementsUnknown;

    /// <summary>The largest page a search will serve at once; a larger <c>limit</c> is clamped to it and the clamp is
    /// visible in the result's own <c>Limit</c>.</summary>
    public static int MaxSearchLimit => NexusFileSearch.MaxLimit;

    /// <summary>The most archived paths whose evidence one search hit lists; the hit counts all of them.</summary>
    public static int MaxContentPathsPerHit => NexusFileSearch.MaxContentPathsPerHit;

    internal (PageSnapshot? Snapshot, PageProvenance Provenance) ForSearch(int modId)
    {
        var read = ReadSnapshot(modId);
        return (read.Snapshot, Provenance(modId, read, LastAttemptOf(modId)));
    }

    /// <summary>Release the in-process state. The catalogue holds NO file handle at rest, so this is cheap and
    /// idempotent — MO2 or xEdit can move the store's files at any time between calls.</summary>
    public void Dispose()
    {
        _inflight.Clear();
        _cache.Clear();
    }
}
