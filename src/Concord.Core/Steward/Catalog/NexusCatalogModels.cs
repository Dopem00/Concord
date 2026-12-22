// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/SkySteward.Nexus/NexusCatalogModels.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: namespace only.
namespace Concord.Core.Steward.Catalog;

// ──────────────────────────────────────────────────────────────────────────────────────────────
//  The catalogue's public vocabulary (D1–D4). Every type here is an immutable record or an enum:
//  a caller can hold one across a refresh and it still says what it said. Optional metadata the
//  source did not return is null and is RENDERED "unknown" by the caller — never "" and never 0.
// ──────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>How a caller wants a page served. <c>Offline</c> never touches the network; <c>IfStale</c> fetches only
/// when the page is a miss, is stale, or its negative record has expired; <c>Force</c> always fetches. Search has no
/// mode at all — it never fetches.</summary>
public enum RefreshMode
{
    /// <summary>Serve whatever the store holds, with its state. No request is ever made.</summary>
    Offline,
    /// <summary>Fetch only when the page is <see cref="PageState.Miss"/>, <see cref="PageState.Stale"/>, or an expired negative.</summary>
    IfStale,
    /// <summary>Fetch regardless of age (still subject to the attempt budget and the lock).</summary>
    Force,
}

/// <summary>A page's state at one clock instant, computed from AGE alone (D1). A failed attempt never changes it —
/// the attempt rides alongside in <see cref="PageProvenance.LastAttempt"/>, so a fresh page whose latest refresh
/// failed reads "fresh, last attempt failed", never "unavailable".</summary>
public enum PageState
{
    /// <summary>A snapshot exists and <c>now − checkedAt ≤ FreshFor</c>.</summary>
    Fresh,
    /// <summary>A snapshot exists and is older than <c>FreshFor</c>. Its files are still served, labelled with the age.</summary>
    Stale,
    /// <summary>No snapshot has ever been derived and no negative record is current.</summary>
    Miss,
    /// <summary>No snapshot, and the last attempt within <c>NegativeFor</c> failed; the kind rides in
    /// <see cref="PageProvenance.StateDetail"/>. An empty COMPLETE file list is a zero-file snapshot, never this.</summary>
    Unavailable,
    /// <summary>A snapshot file exists whose <c>schemaVersion</c> this build does not read. Refused BY NAME —
    /// the file is left untouched, never rebuilt and never reported as an empty page.</summary>
    UnsupportedSchema,
}

/// <summary>A file's standing on its page (D2, amended 2026-09-12 for the source's own <c>REMOVED</c> category).
/// <see cref="Live"/> is MAIN/UPDATE/OPTIONAL/MISCELLANEOUS and any category this build has not seen (stored and
/// rendered verbatim); <see cref="Retired"/> is OLD_VERSION/ARCHIVED; <see cref="Removed"/> is either the source's
/// own <c>REMOVED</c> category or a file that vanished from a COMPLETE observation. The two removal routes are
/// distinct in the row's detail text, never merged.</summary>
public enum FileStatus
{
    /// <summary>On the page and not retired.</summary>
    Live,
    /// <summary>The author moved it to OLD_VERSION or ARCHIVED.</summary>
    Retired,
    /// <summary>The source category is REMOVED, or the file was absent from a later COMPLETE observation.</summary>
    Removed,
}

/// <summary>The last attempt made against a page, always reported beside the state (D1). <paramref name="Outcome"/>
/// is <c>complete</c>, <c>incomplete</c> or <c>failed</c>; <paramref name="Kind"/> carries the
/// <see cref="SourceFailureKind"/> spelling on a failure and is null otherwise.</summary>
public sealed record LastAttempt(DateTimeOffset At, string Outcome, string? Kind, int Requests);

/// <summary>Everything a caller needs to say how old an answer is and where it came from. <paramref name="Age"/> is
/// <c>now − CheckedAt</c> at the moment the provenance was computed; <paramref name="ContentUnchangedSince"/> is the
/// instant the page's content last actually CHANGED (a re-fetch that hashes the same keeps the older instant), so
/// "last verified" and "last changed" are both visible.</summary>
public sealed record PageProvenance(
    PageState State,
    string? StateDetail,
    DateTimeOffset? FetchedAt,
    DateTimeOffset? CheckedAt,
    string? ReadDate,
    DateTimeOffset? ContentUnchangedSince,
    TimeSpan? Age,
    LastAttempt? LastAttempt,
    string? Note);

/// <summary>One uploaded file as the catalogue stores it. <paramref name="Category"/> is the source's string
/// VERBATIM (MAIN / OPTIONAL / OLD_VERSION / ARCHIVED / REMOVED / anything the source adds later);
/// <paramref name="Date"/> is unix seconds as returned and <paramref name="DateUtc"/> its decoded instant (null when
/// the source gave no usable date). <paramref name="FileHash"/> is sha256 over
/// <c>name|version|category|date|description|changelogText</c> — the change detector of D2.</summary>
public sealed record CatalogFile(
    int ModId,
    int FileId,
    string Name,
    string? Version,
    string Category,
    long Date,
    DateTimeOffset? DateUtc,
    string? Description,
    IReadOnlyList<string> ChangelogText,
    long? SizeInBytes,
    bool? Primary,
    string? Uid,
    FileStatus Status,
    string FileHash,
    DateTimeOffset? RemovedSeenAt,
    DateTimeOffset? LastSeenAt);

/// <summary>One page-level requirement as the source states it. <paramref name="External"/> means an off-Nexus
/// dependency, so <paramref name="ModId"/>/<paramref name="Url"/> point off-site. Page requirements are never
/// attributed to an individual file — the source has no per-file requirement field in this query.</summary>
public sealed record CatalogRequirement(string ModId, string ModName, string? Url, string? Notes, bool External);

/// <summary>One page as derived from a COMPLETE observation (D1). Nothing here is invented: every field is either
/// the source's own value, a hash of it, or a stamp this library recorded beside it.</summary>
public sealed record PageSnapshot(
    int GameId,
    int ModId,
    string Name,
    string? Version,
    string? Summary,
    string? DescriptionRaw,
    string? Author,
    string? Category,
    string? Status,
    string? UpdatedAt,
    string? CreatedAt,
    IReadOnlyList<CatalogRequirement> Requirements,
    IReadOnlyList<string> Tags,
    IReadOnlyList<CatalogFile> Files,
    string ContentHash,
    int SchemaVersion,
    int ExtractorVersion,
    string Completeness,
    DateTimeOffset FetchedAt,
    DateTimeOffset CheckedAt,
    string ReadDate,
    DateTimeOffset? ContentUnchangedSince,
    string? SourceUrl,
    /// <summary>The CHANGE signal (see NexusCatalog.SubstanceHashOf): the file table plus the mod entity with the
    /// counters removed. <c>ContentHash</c> stays beside it as the raw observation's identity. Appended with a
    /// default so a caller written against the earlier shape still compiles; a snapshot written before this build
    /// carries "" and is treated as changed on its next observation.</summary>
    string SubstanceHash = "");

/// <summary>What one <c>GetPageAsync</c> call did and what it served. <paramref name="RequestsAttempted"/> counts the
/// HTTP attempts made BY THIS CALL — a caller that shared another call's in-flight fetch reports 0 with
/// <paramref name="Coalesced"/> true. <paramref name="ServedFrom"/> is "snapshot", "fetch", "import" or "none".</summary>
public sealed record PageResult(
    int ModId,
    PageSnapshot? Snapshot,
    PageProvenance Provenance,
    int RequestsAttempted,
    int RequestsSucceeded,
    long WaitedMs,
    bool Coalesced,
    string ServedFrom);

/// <summary>The outcome of importing an archived envelope. <paramref name="Outcome"/> is "imported",
/// "imported-older" (the raw is archived and the history records it, but a newer snapshot is NOT regressed) or
/// "refused" (with <paramref name="Reason"/> naming why — no readAt, an INCOMPLETE observation, a modId mismatch).</summary>
public sealed record ImportResult(int ModId, bool Replaced, string Outcome, string? Reason, PageProvenance Provenance);

/// <summary>A multi-page refresh: each page's result plus the totals a caller reports as "N requests, M ms waiting".
/// <paramref name="BudgetRemaining"/> is null when no <c>RequestBudget</c> was set.</summary>
public sealed record RefreshResult(
    IReadOnlyList<PageResult> Pages,
    int RequestsAttempted,
    int RequestsSucceeded,
    long WaitedMs,
    int? BudgetRemaining);

/// <summary>One search term: a name plus zero or more aliases, ALL supplied by the caller. The library ships no alias
/// table — domain knowledge is input data or a skill, never compiled in.</summary>
public sealed record SearchTerm(string Name, IReadOnlyList<string> Aliases);

/// <summary>A deterministic file search over the store (D3). Every term must match (AND across terms, OR across a
/// term's aliases). <paramref name="Mods"/> null means every page that has a snapshot. A
/// <paramref name="SnapshotToken"/> carried back from an earlier page is CHECKED, so a follow-up page is never
/// silently served over a list that moved underneath it.</summary>
public sealed record FileSearchQuery(
    IReadOnlyList<SearchTerm> Terms,
    IReadOnlyList<int>? Mods = null,
    IReadOnlyList<string>? Categories = null,
    IReadOnlyList<FileStatus>? Statuses = null,
    bool IncludePageName = false,
    int Offset = 0,
    int Limit = 25,
    string? SnapshotToken = null);

/// <summary>Why one term counted as matched: which alias hit which field, at what offset in the NORMALISED field.
/// A hit carries one of these per term, so "why is this a hit" is answerable without re-running the matcher.
/// <paramref name="ContentPath"/> is the archived path when <paramref name="Field"/> is <c>contents</c>.</summary>
public sealed record MatchEvidence(string Term, string Alias, string Field, int Offset, string? ContentPath = null);

/// <summary>One entry of a file's archive content listing, as Nexus's <c>modFileContents</c> gives it.</summary>
public sealed record ContentEntry(string Id, string Path, long? Size);

/// <summary>What the catalogue can say about one file's archive content listing. <paramref name="Complete"/> means a
/// whole listing is held (its <paramref name="Entries"/>, read at <paramref name="ReadAt"/>); otherwise
/// <paramref name="Reason"/> is one of <c>not-read-yet</c>, <c>budget</c>, <c>incomplete</c>, <c>no-listing</c>,
/// <c>route-error</c>, <c>shape</c>, <c>failed</c>, and <paramref name="Sentence"/> says it in one plain sentence. A
/// complete listing whose latest re-read failed stays complete, with that failure in <paramref name="LastAttemptNote"/>.</summary>
public sealed record FileContentsView(
    int ModId,
    int FileId,
    bool Complete,
    string? Reason,
    string? Sentence,
    IReadOnlyList<ContentEntry> Entries,
    int? TotalCount,
    DateTimeOffset? ReadAt,
    string? ReadDate,
    TimeSpan? Age,
    string? Source,
    string? ContentsHash,
    string? LastAttemptNote);

/// <summary>Files of one page whose listing is unread for one reason, counted, with the sentence saying what to try.</summary>
public sealed record ContentsUnreadSummary(int ModId, string Reason, int Count, string Sentence);

/// <summary>One matching file, with the three requirement sets kept LABELLED and separate (D3):
/// <paramref name="PageRequirements"/> are the page's own ("may not apply to this file"),
/// <paramref name="OtherMentions"/> are the unmatched name segments (a lead, never a resolved requirement), and
/// <paramref name="FileRequirements"/> is the fixed sentence saying the source does not expose per-file
/// requirements. <paramref name="SameNameLineage"/> and <paramref name="PageNewestMainFileId"/> are separate and
/// labelled: the page's newest MAIN is never a successor of an optional patch.</summary>
public sealed record FileHit(
    int ModId,
    string PageName,
    CatalogFile File,
    IReadOnlyList<MatchEvidence> Matches,
    IReadOnlyList<string> MatchedSegments,
    IReadOnlyList<string> OtherMentions,
    IReadOnlyList<CatalogRequirement> PageRequirements,
    string FileRequirements,
    IReadOnlyList<int> SameNameLineage,
    int? PageNewestMainFileId,
    string SourceUrl,
    PageProvenance PageProvenance,
    FileContentsView? Contents = null,
    int ContentsMatchedPaths = 0);

/// <summary>Which pages the search actually read and which it could not. A search over a partly missing scope says so
/// by name; no claim of Nexus-wide coverage is ever printed.</summary>
public sealed record SearchCoverage(
    IReadOnlyList<(int ModId, PageState State, TimeSpan? Age)> Searched,
    IReadOnlyList<(int ModId, PageState State, string? Detail)> NotSearched,
    DateTimeOffset? OldestCheckedAt,
    IReadOnlyList<FileContentsView>? ContentsUnread = null,
    IReadOnlyList<ContentsUnreadSummary>? ContentsUnreadSummary = null);

/// <summary>A page of search results in D3's total order, plus the coverage and the fixed lead sentence. A request
/// whose <c>SnapshotToken</c> no longer matches is <paramref name="Refused"/> by name rather than served over a
/// moved list.</summary>
public sealed record SearchResult(
    int Total,
    int Offset,
    int Limit,
    int Returned,
    int Remaining,
    string SnapshotToken,
    IReadOnlyList<FileHit> Hits,
    SearchCoverage Coverage,
    string LeadSentence,
    bool Refused,
    string? RefusalReason);

/// <summary>What the store holds right now — the directory, the schema it writes, and one row per page.</summary>
public sealed record CatalogStatus(
    string Dir,
    int SchemaVersion,
    int Pages,
    int Files,
    IReadOnlyList<(int ModId, string Name, PageState State, TimeSpan? Age, int Files, LastAttempt? LastAttempt)> PageRows);

/// <summary>One append-only history line for a page. <paramref name="Kind"/> is one of <c>imported</c>,
/// <c>imported-older</c>, <c>fetched</c>, <c>unchanged</c>, <c>added</c>, <c>changed</c>, <c>removed</c>,
/// <c>restored</c>, <c>attempt-failed</c>, <c>incomplete</c>, <c>corrupt-moved</c>.</summary>
public sealed record HistoryEvent(DateTimeOffset At, string Kind, int? FileId, string? Detail);
