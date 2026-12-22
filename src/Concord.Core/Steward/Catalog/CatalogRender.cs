// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/nexuscatalog/CatalogRender.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: texts name Concord's commands; the description note points at Concord.
using System.Text;
using System.Text.Json;
using static Concord.Core.Steward.Catalog.CatalogCommands;

namespace Concord.Core.Steward.Catalog;


/// <summary>
/// The TEXT render of the two catalogue tools. Its json twin is <see cref="CatalogJson"/>, and both read the same
/// library records, so the two lanes can differ in formatting and never in data.
///
/// <para>Three things this render will not do. It never prints a total it did not count — a paged view states
/// total / returned / remaining every time. It never renders an unknown as "" or 0 — a value the source did not
/// return reads "unknown". And it never states or implies Nexus-wide coverage: every list is of what the local
/// store holds, and a search says which requested pages it could not read.</para>
/// </summary>
static class CatalogText
{
    public static string Status(CatalogStatus s)
    {
        var sb = new StringBuilder();
        sb.Append("nexus catalogue — ").Append(s.Pages).Append(" page(s), ").Append(s.Files.ToString("N0")).Append(" file(s)");
        sb.Append("\nstore: ").Append(s.Dir).Append("  (schema ").Append(s.SchemaVersion).Append(')');
        if (s.Pages == 0)
        {
            sb.Append("\n\nthe catalogue is empty. Put a page in it with concord catalog add <mod id or URL>, ")
              .Append("or load an archived response with concord catalog import <path>.");
            return sb.ToString();
        }
        foreach (var r in s.PageRows.OrderBy(r => r.ModId))
        {
            sb.Append("\n\n[").Append(r.ModId).Append("] ").Append(r.Name);
            sb.Append("\n  ").Append(StateWord(r.State)).Append(" · age ").Append(Age(r.Age))
              .Append(" · ").Append(r.Files).Append(" file(s)");
            sb.Append("\n  last attempt: ").Append(Attempt(r.LastAttempt));
        }
        sb.Append("\n\n(this is what the catalogue was told to hold, not a view of Nexus. ")
          .Append("concord catalog page <id> reads one page's whole file list; ")
          .Append("concord catalog search searches the files of every page above.)");
        return sb.ToString();
    }

    public static string Page(PageSnapshot snap, PageProvenance prov, int total, int offset, int limit,
                              IReadOnlyList<CatalogFile> window, Dictionary<string, List<int>> lineage, string token,
                              string served, IReadOnlyDictionary<int, FileContentsView> contents)
    {
        var sb = new StringBuilder();
        sb.Append("page ").Append(snap.ModId).Append(" — ").Append(snap.Name);
        if (!string.IsNullOrWhiteSpace(snap.Version)) sb.Append("  (page version ").Append(snap.Version).Append(')');
        // The FIRST line after the title says where this answer came from. The tool asks Nexus by default, so
        // which of the two happened is the thing a reader needs before anything below it means what they think.
        sb.Append('\n').Append(served);
        sb.Append('\n').Append(Provenance(prov, snap));
        sb.Append("\n").Append(PageUrl(snap.ModId));
        // The description is stored whole and is not shown or judged here: what the author wrote is for a reader.
        sb.Append("\nthe author's description is stored whole and is not shown or interpreted by this view.");

        sb.Append("\n\n── page-level requirements (").Append(snap.Requirements.Count).Append(") ──");
        if (snap.Requirements.Count == 0) sb.Append("\nnone listed on the page.");
        else
        {
            sb.Append("\nthese are the PAGE's requirements; they may not apply to an individual file below.");
            foreach (var r in snap.Requirements)
            {
                sb.Append("\n  - ").Append(r.ModName);
                if (r.External) sb.Append("  (off-site)");
                else if (!string.IsNullOrWhiteSpace(r.ModId)) sb.Append("  [id ").Append(r.ModId).Append(']');
                if (!string.IsNullOrWhiteSpace(r.Notes)) sb.Append(" — ").Append(Render.OneLine(r.Notes!, 120));
            }
        }

        int remaining = Math.Max(0, total - offset - window.Count);
        sb.Append("\n\n── files ").Append(total == 0 ? "0" : $"{offset + 1}–{offset + window.Count}")
          .Append(" of ").Append(total).Append(" (").Append(remaining).Append(" remaining) ──");
        if (snap.Files.Count != total)
            sb.Append("\n(filtered from ").Append(snap.Files.Count).Append(" file(s) on the page.)");
        if (window.Count == 0)
            sb.Append("\n(no file row in this window. The page holds ").Append(snap.Files.Count)
              .Append(" file(s); offset ").Append(offset).Append(" is past the end of the filtered list.)");
        foreach (var f in window)
        {
            sb.Append("\n  ").Append(f.FileId).Append("  ").Append(f.Category).Append("  ").Append(StatusWord(f.Status));
            sb.Append("  ").Append(f.Name).Append("  v").Append(f.Version ?? "unknown")
              .Append("  ").Append(Day(f.DateUtc));
            if (lineage.TryGetValue(f.Name, out var ids) && ids.Count > 1)
                sb.Append("\n      same-name lineage: ").Append(ids.Count).Append(" upload(s) under this exact name — ")
                  .Append(string.Join(", ", ids)).Append(" (oldest first)");
            if (f.Status == FileStatus.Removed && f.RemovedSeenAt is not null)
                sb.Append("\n      removed: first seen removed ").Append(Instant(f.RemovedSeenAt))
                  .Append(f.LastSeenAt is null ? "" : $", last seen on the page {Instant(f.LastSeenAt)}");
            if (contents.TryGetValue(f.FileId, out var c)) sb.Append("\n      ").Append(ContentsLine(c));
        }
        var unreadSummary = NexusCatalog.SummarizeUnread(contents.Values);
        if (unreadSummary.Count > 0)
        {
            sb.Append("\n\n── archive listings not read ──");
            foreach (var u in unreadSummary) sb.Append("\n  ").Append(u.Sentence);
        }

        sb.Append("\n\nsnapshot token: ").Append(token)
          .Append("  (the first 16 characters of the SUBSTANCE hash — the file table and the page entity without the ")
          .Append("download and endorsement counters, which is also what 'content unchanged since' above reads)")
          .Append("\nsubstance hash: ").Append(snap.SubstanceHash.Length == 0 ? "unknown (this snapshot predates it)" : snap.SubstanceHash)
          .Append("\nraw response hash: ").Append(snap.ContentHash)
          .Append("  (the identity of the observation itself — it also moves when a counter ticks, or when a different ")
          .Append("query shape reads the same unchanged page)");
        if (remaining > 0)
            sb.Append("\nnext page: concord catalog page ").Append(snap.ModId)
              .Append(" --offset ").Append(offset + window.Count).Append(" --limit ").Append(limit)
              .Append(" --snapshot ").Append(token);
        return sb.ToString();
    }

    public static string Refresh(RefreshResult r, RefreshMode mode, int budget, IReadOnlyList<string> unreadable, RefreshTally did)
    {
        var sb = new StringBuilder();
        sb.Append("catalogue ").Append(ModeWord(mode)).Append(" — ").Append(r.Pages.Count).Append(" page(s); ")
          .Append(r.RequestsAttempted).Append(" request(s) attempted, ").Append(r.RequestsSucceeded)
          .Append(" succeeded, ").Append(r.WaitedMs).Append(" ms waiting");
        sb.Append("\nrequest budget for this call: ").Append(budget);
        if (r.BudgetRemaining is { } left) sb.Append(" (").Append(left).Append(" left)");
        // A budget refusal makes NO attempt, so the request counts alone would read like a page nobody tried.
        // Say what stopped it, beside the counts, or a caller reads "0 requests" as "nothing needed fetching".
        if (StoppedByBudget(r)) sb.Append("\nstopped by --max-requests ").Append(budget)
            .Append(" — the page(s) marked budget-exhausted below made NO request at all. Re-run with a larger --max-requests to let them fetch.");
        foreach (var p in r.Pages)
        {
            sb.Append("\n\n[").Append(p.ModId).Append("] ").Append(p.Snapshot?.Name ?? "(no snapshot)");
            sb.Append("\n  ").Append(CatalogCommands.ServedLine(p, mode, budget));
            sb.Append("\n  served from ").Append(p.ServedFrom)
              .Append(" · requests ").Append(p.RequestsAttempted).Append(" attempted / ").Append(p.RequestsSucceeded).Append(" succeeded")
              .Append(" · waited ").Append(p.WaitedMs).Append(" ms")
              .Append(" · coalesced ").Append(p.Coalesced ? "yes" : "no");
            sb.Append("\n  ").Append(Provenance(p.Provenance, p.Snapshot));
            if (p.Snapshot is not null) sb.Append("\n  ").Append(p.Snapshot.Files.Count).Append(" file(s) stored");
        }
        if (unreadable.Count > 0) sb.Append("\n\nnot readable as a mod id (skipped): ").Append(string.Join(", ", unreadable));
        // last: the window reads the counts from this line, and a long run's log keeps its end
        sb.Append("\n\n").Append(did.Line);
        return sb.ToString();
    }

    public static string Import(IReadOnlyList<(string Path, ImportResult? Result, string? Error)> rows)
    {
        var sb = new StringBuilder();
        int imported = rows.Count(r => r.Result?.Outcome == "imported");
        int older = rows.Count(r => r.Result?.Outcome == "imported-older");
        int refused = rows.Count - imported - older;
        sb.Append("catalogue import — ").Append(rows.Count).Append(" archive(s): ")
          .Append(imported).Append(" imported · ").Append(older).Append(" imported-older · ").Append(refused).Append(" refused")
          .Append("\nno network request was made, and each archive keeps its OWN read date — importing a file does not verify anything at the source.");
        foreach (var (path, res, err) in rows)
        {
            sb.Append("\n\n").Append(path);
            if (err is not null) { sb.Append("\n  refused — ").Append(err); continue; }
            var r = res!;
            sb.Append("\n  ").Append(r.Outcome).Append(" — mod ").Append(r.ModId)
              .Append(r.Replaced ? ", the stored snapshot was replaced"
                    : r.Outcome == "imported" ? ", its first snapshot was stored" : ", the stored snapshot was kept");
            if (r.Reason is not null) sb.Append("\n  reason: ").Append(r.Reason);
            sb.Append("\n  ").Append(Provenance(r.Provenance, null));
        }
        return sb.ToString();
    }

    public static string Search(SearchResult r, IReadOnlyList<SearchTerm> terms)
    {
        var sb = new StringBuilder();
        sb.Append("nexus file search — ").Append(TermLine(terms));
        sb.Append("\n").Append(r.Total).Append(" hit(s); showing ")
          .Append(r.Returned == 0 ? "none" : $"{r.Offset + 1}–{r.Offset + r.Returned}")
          .Append(" (offset ").Append(r.Offset).Append(", limit ").Append(r.Limit)
          .Append(", ").Append(r.Remaining).Append(" remaining)");
        sb.Append("\n").Append(r.LeadSentence);
        sb.Append("\n\n── coverage ──");
        sb.Append(Coverage(r.Coverage));
        sb.Append("\nsnapshot token: ").Append(r.SnapshotToken);

        if (r.Hits.Count == 0)
        {
            sb.Append("\n\nno file on the searched page(s) matches every term. That is an answer about the pages named above and nothing else — ")
              .Append("a page this catalogue does not hold cannot be searched, and Nexus as a whole was not searched.");
            if (r.Coverage.ContentsUnread is { Count: > 0 } u)
                sb.Append(" ").Append(u.Count).Append(" file(s) on them have an archive listing that was not read (above), so a patch packed inside those archives would not show here.");
            return sb.ToString();
        }

        foreach (var h in r.Hits)
        {
            sb.Append("\n\n• [").Append(h.ModId).Append("] ").Append(h.PageName)
              .Append("  —  file ").Append(h.File.FileId).Append("  ").Append(h.File.Category)
              .Append("  ").Append(StatusWord(h.File.Status));
            sb.Append("\n  ").Append(h.File.Name).Append("  v").Append(h.File.Version ?? "unknown")
              .Append("  (").Append(Day(h.File.DateUtc)).Append(')');
            foreach (var m in h.Matches)
                sb.Append("\n  matched: term \"").Append(m.Term).Append("\" via alias \"").Append(m.Alias)
                  .Append(m.ContentPath is null ? "\" in the file's " + m.Field : "\" in the archive's entry \"" + m.ContentPath + "\"");
            if (h.ContentsMatchedPaths > NexusCatalog.MaxContentPathsPerHit)
                sb.Append("\n  (").Append(h.ContentsMatchedPaths).Append(" archive entries matched; the first ")
                  .Append(NexusCatalog.MaxContentPathsPerHit).Append(" are listed)");
            if (h.Contents is { } hc) sb.Append("\n  ").Append(ContentsLine(hc));
            if (h.MatchedSegments.Count > 0)
                sb.Append("\n  matched name segment(s): ").Append(string.Join(" | ", h.MatchedSegments));
            sb.Append("\n  this file also names: ")
              .Append(h.OtherMentions.Count == 0 ? "nothing else — the name carries no other mention" : string.Join(" | ", h.OtherMentions))
              .Append("\n     (a lead to verify, not a resolved requirement)");
            sb.Append("\n  page-level requirements (").Append(h.PageRequirements.Count).Append("), which may not apply to this file: ")
              .Append(h.PageRequirements.Count == 0 ? "none listed" : string.Join("; ", h.PageRequirements.Select(q => q.ModName + (q.External ? " (off-site)" : $" [id {q.ModId}]"))));
            sb.Append("\n  file-level requirements: ").Append(h.FileRequirements);
            sb.Append("\n  same-name lineage (uploads under this exact name, oldest first): ")
              .Append(h.SameNameLineage.Count <= 1 ? "just this file" : string.Join(", ", h.SameNameLineage));
            sb.Append("\n  the page's newest MAIN file: ")
              .Append(h.PageNewestMainFileId is { } main ? main.ToString() : "none")
              .Append(" — unrelated unless named above");
            sb.Append("\n  page state: ").Append(StateWord(h.PageProvenance.State))
              .Append(", age ").Append(Age(h.PageProvenance.Age))
              .Append(", checked ").Append(h.PageProvenance.ReadDate ?? Instant(h.PageProvenance.CheckedAt));
            sb.Append("\n  ").Append(h.SourceUrl);
        }

        if (r.Remaining > 0)
            sb.Append("\n\nnext page: concord catalog search … --offset ").Append(r.Offset + r.Returned)
              .Append(" --limit ").Append(r.Limit).Append(" --snapshot ").Append(r.SnapshotToken);
        return sb.ToString();
    }

    // ---- shared fragments ----------------------------------------------------------------------

    internal static string TermLine(IReadOnlyList<SearchTerm> terms) =>
        string.Join(" AND ", terms.Select(t => t.Aliases.Count == 0
            ? $"\"{t.Name}\""
            : $"\"{t.Name}\" (or {string.Join(" / ", t.Aliases.Select(a => $"\"{a}\""))})"));

    internal static string Coverage(SearchCoverage c)
    {
        var sb = new StringBuilder();
        sb.Append("\nsearched ").Append(c.Searched.Count).Append(" page(s) of the local catalogue");
        foreach (var (id, state, age) in c.Searched)
            sb.Append("\n  - ").Append(id).Append(": ").Append(StateWord(state)).Append(", age ").Append(Age(age));
        if (c.OldestCheckedAt is { } oldest)
            sb.Append("\n  oldest page checked ").Append(Instant(oldest));
        if (c.ContentsUnreadSummary is { Count: > 0 } unread)
        {
            sb.Append("\narchive listings not read (their files were searched by name and description only):");
            foreach (var u in unread) sb.Append("\n  - ").Append(u.Sentence);
        }
        if (c.NotSearched.Count == 0)
            sb.Append("\nnot searched: none of the pages you named is missing from the catalogue.");
        else
        {
            sb.Append("\nNOT searched (").Append(c.NotSearched.Count).Append(" requested page(s) the catalogue does not hold):");
            foreach (var (id, state, detail) in c.NotSearched)
                sb.Append("\n  - ").Append(id).Append(": ").Append(StateWord(state))
                  .Append(detail is null ? "" : " — " + detail)
                  .Append("  → concord catalog add ").Append(id);
        }
        return sb.ToString();
    }

    internal static string Provenance(PageProvenance p, PageSnapshot? snap)
    {
        var sb = new StringBuilder();
        sb.Append("state ").Append(StateWord(p.State));
        if (p.StateDetail is not null) sb.Append(" (").Append(p.StateDetail).Append(')');
        sb.Append(" · age ").Append(Age(p.Age));
        sb.Append(" · fetched ").Append(Instant(p.FetchedAt));
        sb.Append(" · checked ").Append(Instant(p.CheckedAt));
        if (p.ReadDate is not null) sb.Append(" (read date ").Append(p.ReadDate).Append(')');
        sb.Append(" · content unchanged since ").Append(Instant(p.ContentUnchangedSince));
        if (snap is not null) sb.Append(" · completeness ").Append(snap.Completeness);
        sb.Append("\n  last attempt: ").Append(Attempt(p.LastAttempt));
        if (p.Note is not null) sb.Append("\n  note: ").Append(p.Note);
        return sb.ToString();
    }

    /// <summary>One line saying what is held of a file's archive listing, or why it is not.</summary>
    internal static string ContentsLine(FileContentsView c) => c.Complete
        ? $"archive listing: {c.Entries.Count} entr{(c.Entries.Count == 1 ? "y" : "ies")}, read {c.ReadDate ?? Instant(c.ReadAt)} (age {Age(c.Age)})"
          + (c.LastAttemptNote is null ? "" : $"; {c.LastAttemptNote}")
        : $"archive listing not read ({c.Reason}): {c.Sentence}";

    internal static string Attempt(LastAttempt? a) =>
        a is null
            ? "none recorded"
            : $"{Instant(a.At)} {a.Outcome}{(a.Kind is null ? "" : $" ({a.Kind})")}, {a.Requests} request(s)";

    /// <summary>Did the caller's attempt budget stop this call? The library reports it as a failed last attempt of
    /// kind budget-exhausted (no request was made), and a caller reading only "0 requests" would take that for
    /// "nothing needed fetching" — the two are opposite answers.</summary>
    internal static bool StoppedByBudget(RefreshResult r) =>
        r.Pages.Any(p => p.Provenance.LastAttempt?.Kind is { } k && k.Contains("budget", StringComparison.OrdinalIgnoreCase))
        || r.Pages.Any(p => p.Provenance.StateDetail is { } d && d.Contains("budget", StringComparison.OrdinalIgnoreCase));

    internal static string ModeWord(RefreshMode m) => m switch
    {
        RefreshMode.Offline => "read (offline — no request was permitted)",
        RefreshMode.IfStale => "add/refresh (if-stale)",
        _ => "add/refresh (force)",
    };
}

/// <summary>
/// The json twin of <see cref="CatalogText"/> (the read surface's <c>format=json</c> convention): the SAME library
/// records rendered as a document, written with <see cref="Utf8JsonWriter"/> like every other json render here, so
/// a machine consumer never has to parse prose. Accounting (total / offset / returned / remaining / coverage /
/// request counts) rides INSIDE the document — json is never the degraded mode.
/// </summary>
static class CatalogJson
{
    // One offline observation for a whole hub, with exact upload times and only the requested plugin's paths.
    // The interactive page view rounds dates to days and pages the file list.
    public static string Releases(NexusCatalog catalog, PageResult view, string plugin)
    {
        var snap = view.Snapshot;
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("schemaVersion", 1);
            w.WriteNumber("modId", view.ModId);
            w.WriteString("plugin", plugin);
            w.WriteString("url", PageUrl(view.ModId));
            Str(w, "name", snap?.Name);
            Provenance(w, view.Provenance, snap);
            if (snap is null) w.WriteNull("files");
            else
            {
                w.WriteStartArray("files");
                foreach (var f in snap.Files)
                {
                    var c = catalog.ContentsOf(view.ModId, f.FileId);
                    w.WriteStartObject();
                    w.WriteNumber("fileId", f.FileId);
                    w.WriteString("name", f.Name);
                    w.WriteString("lineage", NexusFileSearch.Normalize(f.Name));
                    Str(w, "version", f.Version);
                    w.WriteString("category", f.Category);
                    w.WriteString("status", StatusWord(f.Status));
                    Str(w, "uploadedUtc", f.DateUtc is null ? null : Instant(f.DateUtc));
                    if (f.SizeInBytes is { } size) w.WriteNumber("sizeInBytes", size); else w.WriteNull("sizeInBytes");
                    Contents(w, c);
                    if (!c.Complete) w.WriteNull("paths");
                    else
                    {
                        w.WriteStartArray("paths");
                        foreach (var e in c.Entries)
                            if (Path.GetFileName(e.Path.Replace('\\', '/')).Equals(plugin, StringComparison.OrdinalIgnoreCase))
                                w.WriteStringValue(e.Path);
                        w.WriteEndArray();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return Finish(ms);
    }

    static readonly JsonWriterOptions Opts = new() { Indented = true };
    static string Finish(MemoryStream ms) => Encoding.UTF8.GetString(ms.ToArray());
    static void Str(Utf8JsonWriter w, string name, string? v) { if (v is null) w.WriteNull(name); else w.WriteString(name, v); }

    public static string Status(CatalogStatus s)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Opts))
        {
            w.WriteStartObject();
            w.WriteString("tool", ToolNames.NexusCatalog);
            w.WriteString("view", "status");
            w.WriteString("dir", s.Dir);
            w.WriteNumber("schemaVersion", s.SchemaVersion);
            w.WriteNumber("pages", s.Pages);
            w.WriteNumber("files", s.Files);
            w.WriteStartArray("pageRows");
            foreach (var r in s.PageRows.OrderBy(r => r.ModId))
            {
                w.WriteStartObject();
                w.WriteNumber("modId", r.ModId);
                w.WriteString("name", r.Name);
                w.WriteString("state", StateWord(r.State));
                Str(w, "age", r.Age is null ? null : Age(r.Age));
                w.WriteNumber("files", r.Files);
                Attempt(w, r.LastAttempt);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteString("scopeNote", "the pages the catalogue was told to hold; never a view of Nexus as a whole");
            w.WriteEndObject();
        }
        return Finish(ms);
    }

    public static string Page(PageSnapshot snap, PageProvenance prov, int total, int offset, int limit,
                              IReadOnlyList<CatalogFile> window, Dictionary<string, List<int>> lineage, string token,
                              string served, IReadOnlyDictionary<int, FileContentsView> contents)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Opts))
        {
            w.WriteStartObject();
            w.WriteString("tool", ToolNames.NexusCatalog);
            w.WriteString("view", "page");
            w.WriteString("servedBy", served);
            w.WriteNumber("modId", snap.ModId);
            w.WriteString("name", snap.Name);
            Str(w, "version", snap.Version);
            Str(w, "author", snap.Author);
            w.WriteString("url", PageUrl(snap.ModId));
            Provenance(w, prov, snap);
            w.WriteStartArray("pageRequirements");
            foreach (var q in snap.Requirements)
            {
                w.WriteStartObject();
                w.WriteString("modId", q.ModId);
                w.WriteString("modName", q.ModName);
                Str(w, "url", q.Url);
                Str(w, "notes", q.Notes);
                w.WriteBoolean("external", q.External);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteString("pageRequirementsNote", "page-level; they may not apply to an individual file");
            w.WriteNumber("filesOnPage", snap.Files.Count);
            w.WriteNumber("total", total);
            w.WriteNumber("offset", offset);
            w.WriteNumber("limit", limit);
            w.WriteNumber("returned", window.Count);
            w.WriteNumber("remaining", Math.Max(0, total - offset - window.Count));
            w.WriteString("snapshotToken", token);
            w.WriteStartArray("files");
            foreach (var f in window)
                File(w, f, lineage.TryGetValue(f.Name, out var ids) && ids.Count > 1 ? ids : null, name: null,
                     contents: contents.TryGetValue(f.FileId, out var c) ? c : null);
            w.WriteEndArray();
            Unread(w, NexusCatalog.SummarizeUnread(contents.Values));
            w.WriteString("descriptionNote", "the page description is stored whole and is not carried here");
            w.WriteEndObject();
        }
        return Finish(ms);
    }

    public static string Refresh(RefreshResult r, RefreshMode mode, int budget, IReadOnlyList<string> unreadable, RefreshTally did)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Opts))
        {
            w.WriteStartObject();
            w.WriteString("tool", ToolNames.NexusCatalog);
            w.WriteString("view", "refresh");
            w.WriteString("mode", CatalogText.ModeWord(mode));
            w.WriteNumber("requestBudget", budget);
            if (r.BudgetRemaining is { } left) w.WriteNumber("budgetRemaining", left); else w.WriteNull("budgetRemaining");
            w.WriteNumber("requestsAttempted", r.RequestsAttempted);
            w.WriteNumber("requestsSucceeded", r.RequestsSucceeded);
            w.WriteNumber("waitedMs", r.WaitedMs);
            w.WriteBoolean("stoppedByBudget", CatalogText.StoppedByBudget(r));
            w.WriteNumber("saved", did.Saved);
            w.WriteNumber("upToDate", did.UpToDate);
            w.WriteNumber("notSaved", did.NotSaved);
            Str(w, "notSavedWhy", did.Why);
            w.WriteStartArray("pages");
            foreach (var p in r.Pages)
            {
                w.WriteStartObject();
                w.WriteNumber("modId", p.ModId);
                Str(w, "name", p.Snapshot?.Name);
                w.WriteString("servedFrom", p.ServedFrom);
                w.WriteNumber("requestsAttempted", p.RequestsAttempted);
                w.WriteNumber("requestsSucceeded", p.RequestsSucceeded);
                w.WriteNumber("waitedMs", p.WaitedMs);
                w.WriteBoolean("coalesced", p.Coalesced);
                if (p.Snapshot is not null) w.WriteNumber("files", p.Snapshot.Files.Count); else w.WriteNull("files");
                Provenance(w, p.Provenance, p.Snapshot);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("unreadable");
            foreach (var b in unreadable) w.WriteStringValue(b);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Finish(ms);
    }

    public static string Import(IReadOnlyList<(string Path, ImportResult? Result, string? Error)> rows)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Opts))
        {
            w.WriteStartObject();
            w.WriteString("tool", ToolNames.NexusCatalog);
            w.WriteString("view", "import");
            w.WriteNumber("archives", rows.Count);
            w.WriteNumber("requestsAttempted", 0);
            w.WriteString("datesNote", "an import keeps the archive's own readAt/readDate — a local read verifies nothing at the source");
            w.WriteStartArray("results");
            foreach (var (path, res, err) in rows)
            {
                w.WriteStartObject();
                w.WriteString("path", path);
                if (err is not null)
                {
                    w.WriteString("outcome", "refused");
                    w.WriteString("reason", err);
                }
                else
                {
                    w.WriteNumber("modId", res!.ModId);
                    w.WriteString("outcome", res.Outcome);
                    w.WriteBoolean("replaced", res.Replaced);
                    Str(w, "reason", res.Reason);
                    Provenance(w, res.Provenance, null);
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Finish(ms);
    }

    public static string Search(SearchResult r, IReadOnlyList<SearchTerm> terms)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Opts))
        {
            w.WriteStartObject();
            w.WriteString("tool", ToolNames.NexusFileSearch);
            w.WriteStartArray("terms");
            foreach (var t in terms)
            {
                w.WriteStartObject();
                w.WriteString("name", t.Name);
                w.WriteStartArray("aliases");
                foreach (var a in t.Aliases) w.WriteStringValue(a);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteNumber("total", r.Total);
            w.WriteNumber("offset", r.Offset);
            w.WriteNumber("limit", r.Limit);
            w.WriteNumber("returned", r.Returned);
            w.WriteNumber("remaining", r.Remaining);
            w.WriteString("snapshotToken", r.SnapshotToken);
            w.WriteString("leadSentence", r.LeadSentence);

            w.WriteStartObject("coverage");
            w.WriteStartArray("searched");
            foreach (var (id, state, age) in r.Coverage.Searched)
            {
                w.WriteStartObject();
                w.WriteNumber("modId", id);
                w.WriteString("state", StateWord(state));
                Str(w, "age", age is null ? null : Age(age));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("notSearched");
            foreach (var (id, state, detail) in r.Coverage.NotSearched)
            {
                w.WriteStartObject();
                w.WriteNumber("modId", id);
                w.WriteString("state", StateWord(state));
                Str(w, "detail", detail);
                w.WriteString("fetchWith", $"concord catalog add {id}");
                w.WriteEndObject();
            }
            w.WriteEndArray();
            Str(w, "oldestCheckedAt", r.Coverage.OldestCheckedAt is null ? null : Instant(r.Coverage.OldestCheckedAt));
            w.WriteStartArray("contentsUnread");
            foreach (var u in r.Coverage.ContentsUnread ?? Array.Empty<FileContentsView>())
            {
                w.WriteStartObject();
                w.WriteNumber("modId", u.ModId);
                w.WriteNumber("fileId", u.FileId);
                Str(w, "reason", u.Reason);
                Str(w, "sentence", u.Sentence);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            Unread(w, r.Coverage.ContentsUnreadSummary ?? Array.Empty<ContentsUnreadSummary>());
            w.WriteString("scopeNote", "the pages this catalogue holds; Nexus as a whole was not searched");
            w.WriteEndObject();

            w.WriteStartArray("hits");
            foreach (var h in r.Hits)
            {
                w.WriteStartObject();
                w.WriteNumber("modId", h.ModId);
                w.WriteString("pageName", h.PageName);
                w.WriteString("sourceUrl", h.SourceUrl);
                File(w, h.File, h.SameNameLineage.Count > 1 ? h.SameNameLineage.ToList() : null);
                w.WriteStartArray("matches");
                foreach (var m in h.Matches)
                {
                    w.WriteStartObject();
                    w.WriteString("term", m.Term);
                    w.WriteString("alias", m.Alias);
                    w.WriteString("field", m.Field);
                    w.WriteNumber("offset", m.Offset);
                    if (m.ContentPath is not null) w.WriteString("contentPath", m.ContentPath);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("matchedSegments");
                foreach (var s in h.MatchedSegments) w.WriteStringValue(s);
                w.WriteEndArray();
                w.WriteStartArray("otherMentions");
                foreach (var s in h.OtherMentions) w.WriteStringValue(s);
                w.WriteEndArray();
                w.WriteString("otherMentionsNote", "names the filename also carries — a lead to verify, never a resolved requirement");
                w.WriteStartArray("pageRequirements");
                foreach (var q in h.PageRequirements)
                {
                    w.WriteStartObject();
                    w.WriteString("modId", q.ModId);
                    w.WriteString("modName", q.ModName);
                    w.WriteBoolean("external", q.External);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteString("pageRequirementsNote", "page-level; they may not apply to this file");
                w.WriteString("fileRequirements", h.FileRequirements);
                w.WriteStartArray("sameNameLineage");
                foreach (var id in h.SameNameLineage) w.WriteNumberValue(id);
                w.WriteEndArray();
                if (h.PageNewestMainFileId is { } main) w.WriteNumber("pageNewestMainFileId", main); else w.WriteNull("pageNewestMainFileId");
                w.WriteString("pageNewestMainNote", "unrelated unless the hit's own name says otherwise");
                Provenance(w, h.PageProvenance, null);
                if (h.Contents is { } hc) Contents(w, hc); else w.WriteNull("contents");
                w.WriteNumber("contentsMatchedPaths", h.ContentsMatchedPaths);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Finish(ms);
    }

    // ---- shared writers

    /// <summary>A file's archive listing: complete with its own provenance, or unread with its reason and sentence.</summary>
    static void Contents(Utf8JsonWriter w, FileContentsView c)
    {
        w.WriteStartObject("contents");
        w.WriteString("state", c.Complete ? "complete" : "unread");
        if (c.Complete)
        {
            w.WriteNumber("entries", c.Entries.Count);
            if (c.TotalCount is { } t) w.WriteNumber("totalCount", t);
            Str(w, "readAt", c.ReadAt is null ? null : Instant(c.ReadAt));
            Str(w, "readDate", c.ReadDate);
            Str(w, "age", c.Age is null ? null : Age(c.Age));
            Str(w, "source", c.Source);
            Str(w, "contentsHash", c.ContentsHash);
            Str(w, "note", c.LastAttemptNote);
        }
        else
        {
            Str(w, "reason", c.Reason);
            Str(w, "sentence", c.Sentence);
        }
        w.WriteString("route", "Nexus modFileContents: observed on the keyless v2 endpoint 2026-11-08, not documented");
        w.WriteEndObject();
    }

    /// <summary>Unread listings counted per page and reason, each with what to try.</summary>
    static void Unread(Utf8JsonWriter w, IReadOnlyList<ContentsUnreadSummary> rows)
    {
        w.WriteStartArray("contentsUnreadSummary");
        foreach (var u in rows)
        {
            w.WriteStartObject();
            w.WriteNumber("modId", u.ModId);
            w.WriteString("reason", u.Reason);
            w.WriteNumber("count", u.Count);
            w.WriteString("sentence", u.Sentence);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    // A hit names its file object ("file"); a page's files array holds them unnamed (name null).
    static void File(Utf8JsonWriter w, CatalogFile f, IReadOnlyList<int>? lineage, string? name = "file", FileContentsView? contents = null)
    {
        if (name is null) w.WriteStartObject(); else w.WriteStartObject(name);
        w.WriteNumber("fileId", f.FileId);
        w.WriteString("name", f.Name);
        Str(w, "version", f.Version);
        w.WriteString("category", f.Category);
        w.WriteString("status", StatusWord(f.Status));
        Str(w, "dateUtc", f.DateUtc is null ? null : Day(f.DateUtc));
        Str(w, "description", string.IsNullOrWhiteSpace(f.Description) ? null : f.Description);
        if (f.SizeInBytes is { } size) w.WriteNumber("sizeInBytes", size); else w.WriteNull("sizeInBytes");
        if (lineage is null) w.WriteNull("sameNameLineage");
        else
        {
            w.WriteStartArray("sameNameLineage");
            foreach (var id in lineage) w.WriteNumberValue(id);
            w.WriteEndArray();
        }
        Str(w, "removedSeenAt", f.RemovedSeenAt is null ? null : Instant(f.RemovedSeenAt));
        if (contents is not null) Contents(w, contents);
        w.WriteEndObject();
    }


    static void Attempt(Utf8JsonWriter w, LastAttempt? a)
    {
        if (a is null) { w.WriteNull("lastAttempt"); return; }
        w.WriteStartObject("lastAttempt");
        w.WriteString("at", Instant(a.At));
        w.WriteString("outcome", a.Outcome);
        Str(w, "kind", a.Kind);
        w.WriteNumber("requests", a.Requests);
        w.WriteEndObject();
    }

    static void Provenance(Utf8JsonWriter w, PageProvenance p, PageSnapshot? snap)
    {
        w.WriteStartObject("provenance");
        w.WriteString("state", StateWord(p.State));
        Str(w, "stateDetail", p.StateDetail);
        Str(w, "fetchedAt", p.FetchedAt is null ? null : Instant(p.FetchedAt));
        Str(w, "checkedAt", p.CheckedAt is null ? null : Instant(p.CheckedAt));
        Str(w, "readDate", p.ReadDate);
        Str(w, "contentUnchangedSince", p.ContentUnchangedSince is null ? null : Instant(p.ContentUnchangedSince));
        Str(w, "age", p.Age is null ? null : Age(p.Age));
        Str(w, "completeness", snap?.Completeness);
        Str(w, "contentHash", snap?.ContentHash);
        w.WriteString("contentHashMeans", "the raw observation's identity — it also moves when a download counter ticks, "
            + "or when a different query shape reads the same unchanged page");
        Str(w, "substanceHash", snap is null || snap.SubstanceHash.Length == 0 ? null : snap.SubstanceHash);
        w.WriteString("substanceHashMeans", "the CHANGE signal: the file table and the page entity without the counters. "
            + "contentUnchangedSince and the paging tokens read from this");
        Attempt(w, p.LastAttempt);
        Str(w, "note", p.Note);
        w.WriteEndObject();
    }
}
