// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/SkySteward.Nexus/NexusCatalogContents.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: query text and observed limits read from Concord's LiveSource; sentences name Concord's commands.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Concord.Core.Steward.Catalog;

/// <summary>
/// Archive content listings: what is inside each uploaded file, as Nexus's <c>modFileContents</c> lists it, read after a
/// page fetch and held beside the page. The field is OBSERVED on the keyless v2 endpoint (introspected and read
/// 2026-11-08 UTC), not documented; so every answer that is not the shape observed is said, never read as empty.
///
/// Rules:
///  • <b>Complete</b> only when the distinct entry ids number exactly the totalCount every page reported, every row is
///    for the file asked, and no page failed. Anything else is unread with its reason; never stored as a listing.
///  • <b>totalCount 0</b> is "no listing" (Nexus answers a nonexistent file the same way), re-asked after NegativeFor.
///  • <b>Re-read rule:</b> a listing follows the page's freshness window. A call that fetches the page reads every
///    listing that is not complete first (live before retired before removed, newest first), then re-reads complete
///    listings older than FreshFor, all under the call's request budget. A failed re-read never replaces a listing.
///  • Store: pages/&lt;modId&gt;/contents/&lt;fileId&gt;.json (the listing), &lt;fileId&gt;.attempt.json (the latest outcome that was
///    not a complete read), raw/ (every response, archived before anything is derived from it).
/// </summary>
public sealed partial class NexusCatalog
{
    /// <summary>The listing format this build writes and reads.</summary>
    public const int ContentsSchemaVersion = 1;

    const int ContentsRawRetention = 40;

    string ContentsDir(int modId) => Path.Combine(PageDir(modId), "contents");
    string ListingPath(int modId, int fileId) => Path.Combine(ContentsDir(modId), fileId + ".json");
    string ContentsAttemptPath(int modId, int fileId) => Path.Combine(ContentsDir(modId), fileId + ".attempt.json");

    sealed record StoredListing(int SchemaVersion, int ModId, int FileId, int TotalCount, List<ContentEntry> Entries,
                                DateTimeOffset ReadAt, string ReadDate, string Source, string ContentsHash);

    sealed record StoredAttempt(DateTimeOffset At, string Reason, string? Detail);

    StoredListing? ReadListing(int modId, int fileId)
    {
        var path = ListingPath(modId, fileId);
        if (!File.Exists(path)) return null;
        try
        {
            var l = JsonSerializer.Deserialize<StoredListing>(File.ReadAllText(path), StoreJson);
            return l is { SchemaVersion: ContentsSchemaVersion } ? l : null;
        }
        catch { return null; }
    }

    StoredAttempt? ReadContentsAttempt(int modId, int fileId)
    {
        var path = ContentsAttemptPath(modId, fileId);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<StoredAttempt>(File.ReadAllText(path), StoreJson); }
        catch { return null; }
    }

    void WriteListing(StoredListing l)
    {
        Directory.CreateDirectory(ContentsDir(l.ModId));
        Concord.Core.Util.AtomicFile.WriteAllBytes(ListingPath(l.ModId, l.FileId), Encoding.UTF8.GetBytes(JsonSerializer.Serialize(l, StoreJson)));
    }

    void WriteContentsAttempt(int modId, int fileId, StoredAttempt a)
    {
        Directory.CreateDirectory(ContentsDir(modId));
        Concord.Core.Util.AtomicFile.WriteAllBytes(ContentsAttemptPath(modId, fileId), Encoding.UTF8.GetBytes(JsonSerializer.Serialize(a, StoreJson)));
    }

    /// <summary>The listing's identity: sha256 over its entries sorted by path then id, one "id\tpath\tsize" line each.</summary>
    static string ContentsHashOf(IEnumerable<ContentEntry> entries)
    {
        var sb = new StringBuilder();
        foreach (var e in entries.OrderBy(e => e.Path, StringComparer.Ordinal).ThenBy(e => e.Id, StringComparer.Ordinal))
            sb.Append(e.Id).Append('\t').Append(e.Path).Append('\t').Append(e.Size?.ToString() ?? "").Append('\n');
        return Sha256(sb.ToString());
    }

    // ── what is known about a file's listing ───────────────────────────────────────────────────────────────────

    /// <summary>What the store says about one file's archive listing at the clock's current instant. No network.</summary>
    public FileContentsView ContentsOf(int modId, int fileId)
    {
        var listing = ReadListing(modId, fileId);
        var attempt = ReadContentsAttempt(modId, fileId);
        if (listing is not null)
        {
            var note = attempt is { Reason: not "complete" } a && a.At > listing.ReadAt
                ? $"the latest re-read ({a.At:yyyy-MM-ddTHH:mm:ssZ}) did not complete ({a.Reason}: {a.Detail}); the listing read {listing.ReadAt:yyyy-MM-ddTHH:mm:ssZ} is what is served."
                : null;
            return new FileContentsView(modId, fileId, true, null, null, listing.Entries, listing.TotalCount,
                listing.ReadAt, listing.ReadDate, Now() - listing.ReadAt, listing.Source, listing.ContentsHash, note);
        }
        var reason = attempt is { Reason: not "complete" } at ? at.Reason : "not-read-yet";
        return new FileContentsView(modId, fileId, false, reason, FileSentence(modId, fileId, reason, attempt?.Detail),
            Array.Empty<ContentEntry>(), null, null, null, null, null, null, null);
    }

    /// <summary>Every file of a page with what is known about its listing, keyed by file id.</summary>
    public IReadOnlyDictionary<int, FileContentsView> ContentsFor(PageSnapshot snap)
    {
        var map = new Dictionary<int, FileContentsView>();
        foreach (var f in snap.Files) map[f.FileId] = ContentsOf(snap.ModId, f.FileId);
        return map;
    }

    /// <summary>The one-sentence statement for a file whose listing is unread, saying why and what to try.</summary>
    public static string FileSentence(int modId, int fileId, string reason, string? detail) => reason switch
    {
        "not-read-yet" => $"The archive listing of file {fileId} has not been read yet: call concord catalog page {modId} to read it.",
        "budget" => $"The archive listing of file {fileId} was not read because the request budget ran out: call concord catalog page {modId} again, or raise --max-requests.",
        "incomplete" => $"The archive contents of file {fileId} could not be read completely: {detail}. Calling concord catalog page {modId} again re-reads it.",
        "no-listing" => $"Nexus returned no content listing for file {fileId}, so its archive contents could not be read; this is not an empty archive.",
        "route-error" => $"The archive contents of file {fileId} could not be read: Nexus refused the contents query ({detail}).",
        "shape" => $"The archive contents of file {fileId} could not be read: Nexus answered the contents query in a shape this build does not read ({detail}).",
        _ => $"The archive contents of file {fileId} could not be read: {detail}",
    };

    /// <summary>Unread listings counted per page and reason, each with one sentence saying what to try.</summary>
    public static IReadOnlyList<ContentsUnreadSummary> SummarizeUnread(IEnumerable<FileContentsView> views) =>
        views.Where(v => !v.Complete && v.Reason is not null)
            .GroupBy(v => (v.ModId, v.Reason!))
            .OrderBy(g => g.Key.ModId).ThenBy(g => g.Key.Item2, StringComparer.Ordinal)
            .Select(g => new ContentsUnreadSummary(g.Key.ModId, g.Key.Item2, g.Count(), SummarySentence(g.Key.ModId, g.Key.Item2, g.Count())))
            .ToList();

    static string SummarySentence(int modId, string reason, int n) => reason switch
    {
        "not-read-yet" => $"{n} archive listing(s) on page {modId} have not been read yet: call concord catalog page {modId} to read them.",
        "budget" => $"{n} archive listing(s) on page {modId} were not read because the request budget ran out: call concord catalog page {modId} again, or raise --max-requests.",
        "no-listing" => $"Nexus returned no content listing for {n} upload(s) on page {modId}, so their archive contents could not be read.",
        _ => $"The archive contents of {n} file(s) on page {modId} could not be read ({reason}); each file's own sentence says why, and calling concord catalog page {modId} again re-reads them.",
    };

    // ── reading listings from the source ───────────────────────────────────────────────────────────────────────

    sealed class Work
    {
        public required int FileId { get; init; }
        public required bool Reread { get; init; }
        public int NextOffset;
        public bool Started, Done;
        public string? ProblemReason, ProblemDetail;
        public readonly Dictionary<string, ContentEntry> Rows = new(StringComparer.Ordinal);
        public readonly SortedSet<int> Totals = new();
        public int RowsSeen;
        public string? Mismatch;
        public DateTimeOffset ReadAt;
    }

    /// <summary>Read the listings this page's files need, under the call's budget; returns the requests attempted and
    /// answered. Never throws: a failure is recorded against the files it touched.</summary>
    async Task<(int Attempted, int Succeeded)> ReadContentsAsync(int modId, PageSnapshot snap, CallBudget call, CancellationToken ct)
    {
        if (_o.Source is not { ReadsContents: true } source) return (0, 0);
        int attempted = 0, succeeded = 0;
        var now = Now();

        var ordered = snap.Files
            .OrderBy(f => f.Status switch { FileStatus.Live => 0, FileStatus.Retired => 1, _ => 2 })
            .ThenByDescending(f => f.Date).ThenByDescending(f => f.FileId)
            .ToList();
        var work = new List<Work>();
        foreach (var f in ordered)
        {
            if (ReadListing(modId, f.FileId) is not null) continue;
            var a = ReadContentsAttempt(modId, f.FileId);
            if (a is { Reason: "no-listing" } && now - a.At < _o.NegativeFor) continue;
            work.Add(new Work { FileId = f.FileId, Reread = false });
        }
        foreach (var f in ordered)
            if (ReadListing(modId, f.FileId) is { } l && now - l.ReadAt > _o.FreshFor)
                work.Add(new Work { FileId = f.FileId, Reread = true });
        if (work.Count == 0) return (0, 0);

        string? stopReason = null, stopDetail = null;
        try
        {
            while (stopReason is null)
            {
                var batch = work.Where(w => !w.Done && w.ProblemReason is null)
                    .Take(_contentsPagesPerRequest).ToList();
                if (batch.Count == 0) break;
                if (!TakeBudget(call)) break;

                attempted++;
                var pages = batch.Select(w => new ContentPageRequest(w.FileId, w.NextOffset)).ToList();
                foreach (var w in batch) w.Started = true;
                var res = await source.FetchFileContentsAsync(modId, pages, ct).ConfigureAwait(false);
                var readAt = Now();
                ArchiveContentsRaw(modId, pages, res, readAt);

                if (!res.Ok && FitUnderComplexity(res.Failure!, batch.Count) is { } fit)
                {
                    // Nexus stated the request's complexity and its ceiling: size the next requests from those two
                    // numbers and ask again under the same budget; nothing is marked against these files.
                    _contentsPagesPerRequest = fit;
                    RunLogNote($"nexus-catalog: page {modId} contents request of {batch.Count} pages refused for complexity; next requests carry {fit}");
                    continue;
                }
                if (!res.Ok)
                {
                    var f = res.Failure!;
                    var reason = f.Kind == SourceFailureKind.GraphQlError ? "route-error" : "failed";
                    var detail = f.Kind == SourceFailureKind.GraphQlError
                        ? f.Message.Replace("Nexus Mods query error: ", "")
                        : f.Message;
                    foreach (var w in batch) { w.ProblemReason = reason; w.ProblemDetail = detail; }
                    // The same query fails the same way for the rest: they are not asked, and say so.
                    stopReason = reason;
                    stopDetail = "not asked after the contents query failed earlier in this call: " + detail;
                    break;
                }
                succeeded++;
                foreach (var (w, p) in batch.Zip(pages)) TakePage(modId, w, p, res.Data, readAt);
            }
        }
        catch (Exception ex)
        {
            stopReason = "failed";
            stopDetail = $"reading the listings failed inside Concord ({ex.Message})";
        }

        foreach (var w in work)
        {
            try { Settle(modId, w, stopReason, stopDetail); }
            catch { /* one file's store write never hides the rest */ }
        }
        PruneContentsRaw(modId);
        return (attempted, succeeded);
    }

    /// <summary>Pages per contents request: starts at the measured size and shrinks, for this catalogue's life, to fit a
    /// complexity ceiling Nexus states in a refusal.</summary>
    int _contentsPagesPerRequest = LiveSource.ContentsPagesPerRequest;

    static readonly System.Text.RegularExpressions.Regex ComplexityRefusal = new(
        @"complexity of (\d+), which exceeds max complexity of (\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>When a failure is Nexus refusing a request of <paramref name="pages"/> pages for its complexity, the
    /// number of pages that fits under the ceiling it stated (from its own two numbers: the cost per page is the
    /// stated complexity over the pages asked); null when it is any other failure or one page already does not fit.</summary>
    internal static int? FitUnderComplexity(SourceFailure f, int pages)
    {
        if (f.Kind != SourceFailureKind.GraphQlError || pages <= 1) return null;
        var m = ComplexityRefusal.Match(f.Message);
        if (!m.Success || !long.TryParse(m.Groups[1].Value, out var asked) || !long.TryParse(m.Groups[2].Value, out var max)
            || asked <= 0 || max <= 0 || asked <= max) return null;
        var perPage = (asked + pages - 1) / pages;
        var fit = (int)Math.Min(pages - 1, max / perPage);
        return fit >= 1 ? fit : null;
    }

    static string? Str0(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static long? Long0(JsonElement e, string p)
    {
        if (!e.TryGetProperty(p, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var s)) return s;
        return null;
    }

    /// <summary>Fold one alias's answer into its file's work: shape first, then rows, then whether the file is done.</summary>
    static void TakePage(int modId, Work w, ContentPageRequest p, JsonElement data, DateTimeOffset readAt)
    {
        w.ReadAt = readAt;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(p.Alias, out var page) || page.ValueKind != JsonValueKind.Object)
        { w.ProblemReason = "shape"; w.ProblemDetail = $"the answer carries no '{p.Alias}' object"; return; }
        if (!page.TryGetProperty("totalCount", out var tc) || tc.ValueKind != JsonValueKind.Number || !tc.TryGetInt32(out var total) || total < 0)
        { w.ProblemReason = "shape"; w.ProblemDetail = "the answer carries no readable totalCount"; return; }
        if (!page.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array)
        { w.ProblemReason = "shape"; w.ProblemDetail = "the answer carries no nodes list"; return; }

        w.Totals.Add(total);
        int n = 0;
        foreach (var node in nodes.EnumerateArray())
        {
            n++;
            var id = Str0(node, "id");
            var path = Str0(node, "filePath");
            if (id is null || path is null)
            { w.ProblemReason = "shape"; w.ProblemDetail = "an entry carries no id or filePath"; return; }
            var nf = Long0(node, "fileId"); var nm = Long0(node, "modId"); var ng = Long0(node, "gameId");
            // fileId is selected; modId and gameId are checked when the answer carries them (the filter fixes both)
            if (nf != w.FileId || (nm is not null && nm != modId) || (ng is not null && ng != LiveSource.SkyrimSeGameId))
                w.Mismatch ??= $"an entry belongs to file {nf?.ToString() ?? "?"} of mod {nm?.ToString() ?? "?"}, not the file asked for";
            w.RowsSeen++;
            w.Rows[id] = new ContentEntry(id, path, Long0(node, "fileSize"));
        }
        w.NextOffset += n;
        if (n == 0 || w.NextOffset >= total) w.Done = true;
    }

    void Settle(int modId, Work w, string? stopReason, string? stopDetail)
    {
        var at = w.Started ? w.ReadAt == default ? Now() : w.ReadAt : Now();
        if (w.ProblemReason is null && !w.Started && stopReason is not null)
        { w.ProblemReason = stopReason; w.ProblemDetail = stopDetail; }

        if (w.ProblemReason is not null)
        {
            WriteContentsAttempt(modId, w.FileId, new StoredAttempt(at, w.ProblemReason, w.ProblemDetail));
            return;
        }
        if (!w.Done)
        {
            // the budget ran out before this file was finished; a complete listing being re-read stays as it was
            if (!w.Reread) WriteContentsAttempt(modId, w.FileId, new StoredAttempt(at, "budget", "the request budget ran out"));
            return;
        }

        var total = w.Totals.Max;
        string? incomplete = null;
        if (w.Totals.Count > 1) incomplete = $"the pages reported different totals ({string.Join(", ", w.Totals)})";
        else if (w.Mismatch is not null) incomplete = w.Mismatch;
        else if (total > 0 && w.Rows.Count != total) incomplete = $"{w.Rows.Count} distinct entries of the {total} Nexus reported";

        if (incomplete is not null)
        { WriteContentsAttempt(modId, w.FileId, new StoredAttempt(at, "incomplete", incomplete)); return; }
        if (total == 0)
        {
            if (!w.Reread) WriteContentsAttempt(modId, w.FileId, new StoredAttempt(at, "no-listing", "totalCount 0"));
            else WriteContentsAttempt(modId, w.FileId, new StoredAttempt(at, "no-listing", "a re-read returned totalCount 0"));
            return;
        }

        var entries = w.Rows.Values.OrderBy(e => e.Path, StringComparer.Ordinal).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
        var hash = ContentsHashOf(entries);
        var before = ReadListing(modId, w.FileId);
        WriteListing(new StoredListing(ContentsSchemaVersion, modId, w.FileId, total, entries, at,
            at.ToLocalTime().ToString("yyyy-MM-dd"), LiveSource.ContentsOriginDescription, hash));
        WriteContentsAttempt(modId, w.FileId, new StoredAttempt(at, "complete", null));
        if (before is null)
            AppendHistory(modId, new HistoryEvent(at, "contents-read", w.FileId, $"{entries.Count} archive entries"));
        else if (!string.Equals(before.ContentsHash, hash, StringComparison.Ordinal))
            AppendHistory(modId, new HistoryEvent(at, "contents-changed", w.FileId,
                $"the listing read {before.ReadAt:yyyy-MM-ddTHH:mm:ssZ} ({before.Entries.Count} entries) differs from this one ({entries.Count} entries)"));
    }

    void ArchiveContentsRaw(int modId, IReadOnlyList<ContentPageRequest> pages, SourceResult res, DateTimeOffset readAt)
    {
        try
        {
            var dir = Path.Combine(ContentsDir(modId), "raw");
            Directory.CreateDirectory(dir);
            var envelope = new Dictionary<string, object?>
            {
                ["$comment"] = "archived by Concord's Nexus catalogue (ported from SkySteward): one modFileContents request (an observed, undocumented field) and what came back, verbatim.",
                ["readAt"] = EnvelopeInstant(readAt),
                ["modId"] = modId,
                ["source"] = LiveSource.ContentsOriginDescription,
                ["query"] = LiveSource.ContentsQuery(modId, pages),
                ["data"] = res.Ok ? res.Data : null,
                ["failure"] = res.Failure is { } f ? $"{f.Kind}: {f.Message}" : null,
            };
            Concord.Core.Util.AtomicFile.WriteAllBytes(Path.Combine(dir, $"{Stamp(readAt)}-{Guid.NewGuid().ToString("N")[..8]}.json"),
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope, StoreJson)));
        }
        catch { /* evidence is best effort here; the listing itself is still judged on what came back */ }
    }

    void PruneContentsRaw(int modId)
    {
        try
        {
            var dir = Path.Combine(ContentsDir(modId), "raw");
            if (!Directory.Exists(dir)) return;
            var files = Directory.GetFiles(dir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal).ToList();
            for (int i = ContentsRawRetention; i < files.Count; i++)
                try { File.Delete(files[i]); } catch { }
        }
        catch { }
    }

    // ── import ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Import one file's listing from an envelope <c>{readAt, readDate, modId, fileId, source,
    /// data:{modFileContents:{totalCount, nodes}}}</c>. No network. The page must already be stored and list the
    /// file; an incomplete listing is refused by name with both counts.</summary>
    ImportResult ImportContents(JsonElement envelope, JsonElement data, string originDescription)
    {
        PageProvenance Miss(string why) => new(PageState.Miss, null, null, null, null, null, null, null, why);
        var readAtText = Str0(envelope, "readAt");
        if (string.IsNullOrWhiteSpace(readAtText) || !DateTimeOffset.TryParse(readAtText, out var readAt))
            return new ImportResult(0, false, "refused", "the contents envelope carries no readAt, so when the listing was read is unknown.", Miss("no readAt"));
        readAt = readAt.ToUniversalTime();
        var modId = (int)(Long0(envelope, "modId") ?? 0);
        var fileId = (int)(Long0(envelope, "fileId") ?? 0);
        if (modId <= 0 || fileId <= 0)
            return new ImportResult(modId, false, "refused", "the contents envelope names no modId and fileId; both are needed to say whose listing it is.", Miss("no ids"));
        var snap = ReadSnapshot(modId).Snapshot;
        if (snap is null)
            return new ImportResult(modId, false, "refused", $"page {modId} is not in the catalogue; import or add the page first, then its file listings.", Miss("no page"));
        if (snap.Files.All(f => f.FileId != fileId))
            return new ImportResult(modId, false, "refused", $"page {modId} has no file {fileId}, so this listing belongs to nothing stored.", Provenance(modId));

        var w = new Work { FileId = fileId, Reread = ReadListing(modId, fileId) is not null, Started = true };
        var alias = new ContentPageRequest(fileId, 0).Alias;
        var wrapped = JsonDocument.Parse(new JsonObjectWriter(alias, data.GetProperty("modFileContents")).Json).RootElement;
        TakePage(modId, w, new ContentPageRequest(fileId, 0), wrapped, readAt);
        if (w.ProblemReason is not null)
            return new ImportResult(modId, false, "refused", $"the listing could not be read: {w.ProblemDetail}.", Provenance(modId));
        var total = w.Totals.Max;
        if (w.Mismatch is not null || (total > 0 && w.Rows.Count != total))
            return new ImportResult(modId, false, "refused",
                $"the listing is incomplete: {w.Rows.Count} distinct entries of the {total} it reports"
                + (w.Mismatch is null ? "" : $", and {w.Mismatch}") + "; an incomplete listing is never stored.", Provenance(modId));
        if (ReadListing(modId, fileId) is { } held && readAt <= held.ReadAt)
            return new ImportResult(modId, false, "imported-older",
                $"the listing was read {readAt:yyyy-MM-ddTHH:mm:ssZ}, not newer than the held one ({held.ReadAt:yyyy-MM-ddTHH:mm:ssZ}); it is not applied.", Provenance(modId));

        var readDate = Str0(envelope, "readDate") ?? readAt.UtcDateTime.ToString("yyyy-MM-dd");
        var origin = Str0(envelope, "source") ?? originDescription;
        if (total == 0)
        {
            WriteContentsAttempt(modId, fileId, new StoredAttempt(readAt, "no-listing", "totalCount 0 (imported)"));
            return new ImportResult(modId, false, "imported", FileSentence(modId, fileId, "no-listing", null), Provenance(modId));
        }
        var entries = w.Rows.Values.OrderBy(e => e.Path, StringComparer.Ordinal).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
        WriteListing(new StoredListing(ContentsSchemaVersion, modId, fileId, total, entries, readAt, readDate,
            $"imported from {origin}", ContentsHashOf(entries)));
        WriteContentsAttempt(modId, fileId, new StoredAttempt(readAt, "complete", null));
        AppendHistory(modId, new HistoryEvent(readAt, "contents-imported", fileId, $"{entries.Count} archive entries; readDate {readDate} kept"));
        return new ImportResult(modId, w.Reread, "imported", null, Provenance(modId));
    }

    /// <summary>Wraps one element under one property name, as a one-alias data element.</summary>
    sealed class JsonObjectWriter
    {
        public string Json { get; }
        public JsonObjectWriter(string name, JsonElement value)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WritePropertyName(name);
                value.WriteTo(w);
                w.WriteEndObject();
            }
            Json = Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    /// <summary>The contents part of the paging token for a page: empty when no listing is held, so a page without
    /// listings tokens exactly as before.</summary>
    internal string ContentsTokenPart(PageSnapshot snap)
    {
        var parts = new List<string>();
        foreach (var f in snap.Files.OrderBy(f => f.FileId))
            if (ReadListing(snap.ModId, f.FileId) is { } l) parts.Add($"{f.FileId}:{l.ContentsHash}");
        return parts.Count == 0 ? "" : Sha256(string.Join("\n", parts));
    }
}
