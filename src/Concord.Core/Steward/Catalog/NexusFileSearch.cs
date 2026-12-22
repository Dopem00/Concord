// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/SkySteward.Nexus/NexusFileSearch.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: namespace only; texts name Concord's commands.
using System.Security.Cryptography;
using System.Text;

namespace Concord.Core.Steward.Catalog;

/// <summary>
/// D3 — the deterministic file search. Pure over the store: it reads snapshots, it never fetches, it never advances a
/// clock, and it never consults a model. The whole point is that the same query over the same snapshots gives the
/// same answer, in the same order, with the evidence for every hit attached.
///
/// Three properties are load-bearing and are easy to break by accident:
///  • <b>Matching is token-bounded.</b> "reat War" does not match "Second Great War" — a substring search would say it
///    does, and a lead built on a fragment is worse than no lead.
///  • <b>Nothing collapses two files into one.</b> "…Second Great War Patch" and "…Second Great War - SFCO Patch" are
///    two candidates, always, with the second's extra name segment reported as an unresolved mention.
///  • <b>A match is a lead, not a verdict.</b> Every result says so in a fixed sentence, and the three requirement
///    sets stay labelled and separate rather than merging into one "requirements" list nobody can audit.
/// </summary>
internal static class NexusFileSearch
{
    /// <summary>The sentence every non-empty result carries. Fixed text: a consumer must not be able to render a hit
    /// without it, and a reader must see the same words every time.</summary>
    public const string LeadSentence =
        "A match is a lead, not a compatibility verdict: it means a file's name, description or archive contents mention your terms. "
        + "Whether that file is the one you need — and whether it fits your load order — is not something this says.";

    /// <summary>What the source exposes per file about ITS requirements: nothing. Stated as unknown rather than
    /// inferred from a filename.</summary>
    public const string FileRequirementsUnknown = "not exposed by the source";

    public const int MaxLimit = 200;

    /// <summary>The most archived paths whose evidence one hit lists; the hit still counts every path that matched.</summary>
    public const int MaxContentPathsPerHit = 20;
    public const int DefaultLimit = 25;

    /// <summary>D3's <c>N(s)</c>: case-fold; the dash family and U+2212 to '-'; apostrophes REMOVED (so "JK's" and
    /// "JKs" meet); every remaining non-letter/non-digit to a space; whitespace runs collapsed; trimmed. No stemming,
    /// no fuzzing, no stop-words — a normalisation a person can perform by hand on a name and predict the result.</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";

        // Step 1: the dash family and U+2212 become '-'; apostrophes are REMOVED rather than spaced, so "JK's" and
        // "JKs" normalise to the same thing.
        var dashed = new StringBuilder(s.Length);
        foreach (var raw in s)
        {
            var c = raw;
            if (c is >= '\u2010' and <= '\u2015' or '\u2212') c = '-';
            if (c is '\'' or '\u2018' or '\u2019' or '`') continue;
            dashed.Append(c);
        }

        // Step 2: case-fold. Step 3: every remaining non-letter/non-digit becomes a space — the '-' from step 1
        // included; step 1 exists so every dash spelling behaves alike, not so a dash survives. Step 4: whitespace
        // runs collapse to one and the edges are trimmed.
        var folded = dashed.ToString().ToLowerInvariant();
        var outp = new StringBuilder(folded.Length);
        bool pendingSpace = false;
        foreach (var c in folded)
        {
            if (char.IsLetter(c) || char.IsDigit(c))
            {
                if (pendingSpace) { outp.Append(' '); pendingSpace = false; }
                outp.Append(c);
            }
            else pendingSpace = outp.Length > 0;
        }
        return outp.ToString();
    }

    /// <summary>The offset of the first token-bounded occurrence of <paramref name="normAlias"/> in
    /// <paramref name="normField"/>, or -1. Bounded means: preceded by a space or the string's start, and followed by
    /// a space or the string's end.</summary>
    public static int MatchOffset(string normField, string normAlias)
    {
        if (normAlias.Length == 0 || normField.Length == 0) return -1;
        int from = 0;
        while (true)
        {
            var i = normField.IndexOf(normAlias, from, StringComparison.Ordinal);
            if (i < 0) return -1;
            var beforeOk = i == 0 || normField[i - 1] == ' ';
            var end = i + normAlias.Length;
            var afterOk = end == normField.Length || normField[end] == ' ';
            if (beforeOk && afterOk) return i;
            from = i + 1;
        }
    }

    public static SearchResult Run(NexusCatalog catalog, FileSearchQuery q)
    {
        var offset = Math.Max(0, q.Offset);
        var limit = q.Limit <= 0 ? DefaultLimit : Math.Min(q.Limit, MaxLimit);

        var scope = q.Mods is { Count: > 0 } ? q.Mods : catalog.StoredPages();
        var searched = new List<(int ModId, PageState State, TimeSpan? Age)>();
        var notSearched = new List<(int ModId, PageState State, string? Detail)>();
        var pages = new List<(PageSnapshot Snap, PageProvenance Prov)>();

        foreach (var modId in scope.Distinct().OrderBy(x => x))
        {
            var (snap, prov) = catalog.ForSearch(modId);
            if (snap is null)
            {
                notSearched.Add((modId, prov.State, prov.StateDetail ?? prov.Note));
                continue;
            }
            searched.Add((modId, prov.State, prov.Age));
            pages.Add((snap, prov));
        }

        // Every searched page's archive listings, read once; a page without listings tokens exactly as before.
        var contents = pages.ToDictionary(p => p.Snap.ModId, p => catalog.ContentsFor(p.Snap));
        var token = Token(pages.Select(p => (p.Snap, catalog.ContentsTokenPart(p.Snap))), q.Categories, q.Statuses);
        var unread = new List<FileContentsView>();
        var coverage = new SearchCoverage(searched, notSearched,
            pages.Count == 0 ? null : pages.Min(p => p.Snap.CheckedAt));

        if (q.SnapshotToken is { Length: > 0 } given && !string.Equals(given, token, StringComparison.Ordinal))
            return new SearchResult(0, offset, limit, 0, 0, token, Array.Empty<FileHit>(), coverage, LeadSentence, true,
                "the catalogue changed since that page was served: restart from offset 0.");

        var terms = q.Terms ?? Array.Empty<SearchTerm>();
        var hits = new List<FileHit>();

        foreach (var (snap, prov) in pages)
        {
            var pageNameNorm = Normalize(snap.Name);
            var newestMain = snap.Files
                .Where(f => f.Category == "MAIN" && f.Status != FileStatus.Removed)
                .OrderByDescending(f => f.Date).ThenByDescending(f => f.FileId)
                .Select(f => (int?)f.FileId).FirstOrDefault();

            foreach (var file in snap.Files)
            {
                if (q.Categories is { Count: > 0 } cats && !cats.Contains(file.Category, StringComparer.Ordinal)) continue;
                if (q.Statuses is { Count: > 0 } sts && !sts.Contains(file.Status)) continue;

                // A file whose listing is unread is reported, so no answer over it reads as "nothing matched".
                contents[snap.ModId].TryGetValue(file.FileId, out var listing);
                if (listing is { Complete: false }) unread.Add(listing);
                if (terms.Count == 0) continue;   // a query with no terms matches nothing, rather than everything

                var nameNorm = Normalize(file.Name);
                var descNorm = Normalize(file.Description);
                var pageNorm = q.IncludePageName ? pageNameNorm : null;

                // Per term, its matches in the file's own fields. A file hits on those alone, as before; otherwise
                // ONE archived path must supply every term the fields do not (never two paths combined).
                var perTerm = terms.Select(t =>
                {
                    var ev = new List<MatchEvidence>();
                    CollectMatches(t, nameNorm, descNorm, pageNorm, ev);
                    return ev;
                }).ToList();
                var evidence = new List<MatchEvidence>();
                int contentsPaths = 0;
                if (perTerm.All(e => e.Count > 0))
                    foreach (var e in perTerm) evidence.AddRange(e);
                else if (listing is { Complete: true })
                {
                    foreach (var e in perTerm) evidence.AddRange(e);
                    foreach (var entry in listing.Entries)
                    {
                        var fromPath = PathEvidence(terms, perTerm, Normalize(entry.Path), entry.Path);
                        if (fromPath is null) continue;
                        contentsPaths++;
                        if (contentsPaths <= MaxContentPathsPerHit) evidence.AddRange(fromPath);
                    }
                    if (contentsPaths == 0) continue;
                }
                else continue;

                // Name segments: the ORIGINAL name split on " - ". A segment some term matches is a matched segment;
                // every other one is an "other mention" — a lead the reader is told to check, never a resolved fact.
                var matchedSegs = new List<string>();
                var otherSegs = new List<string>();
                foreach (var seg in file.Name.Split(" - ", StringSplitOptions.None).Select(x => x.Trim()).Where(x => x.Length > 0))
                {
                    var segNorm = Normalize(seg);
                    var isMatched = terms.Any(t => Aliases(t).Any(a => MatchOffset(segNorm, Normalize(a)) >= 0));
                    (isMatched ? matchedSegs : otherSegs).Add(seg);
                }

                // The lineage key is the name under the SEARCH normalisation, not the raw string: an author who
                // writes "JK's Blue Palace" on one upload and "JKs Blue Palace" on the next has not started a new
                // variant line, and a reader asking "what replaced this" should not have to know which spelling was
                // in fashion. Case, punctuation and every dash spelling fold exactly as they do for matching.
                var lineageKey = Normalize(file.Name);
                var lineage = snap.Files
                    .Where(f => string.Equals(Normalize(f.Name), lineageKey, StringComparison.Ordinal))
                    .OrderBy(f => f.Date).ThenBy(f => f.FileId)
                    .Select(f => f.FileId).ToList();

                hits.Add(new FileHit(
                    ModId: snap.ModId,
                    PageName: snap.Name,
                    File: file,
                    Matches: evidence,
                    MatchedSegments: matchedSegs,
                    OtherMentions: otherSegs,
                    PageRequirements: snap.Requirements,
                    FileRequirements: FileRequirementsUnknown,
                    SameNameLineage: lineage,
                    PageNewestMainFileId: newestMain,
                    SourceUrl: $"https://www.nexusmods.com/skyrimspecialedition/mods/{snap.ModId}?tab=files",
                    PageProvenance: prov,
                    Contents: listing,
                    ContentsMatchedPaths: contentsPaths));
            }
        }

        coverage = coverage with { ContentsUnread = unread, ContentsUnreadSummary = NexusCatalog.SummarizeUnread(unread) };

        hits.Sort(Compare);
        var total = hits.Count;
        var page = hits.Skip(offset).Take(limit).ToList();
        var remaining = Math.Max(0, total - offset - page.Count);

        return new SearchResult(total, offset, limit, page.Count, remaining, token, page, coverage, LeadSentence, false, null);
    }

    /// <summary>The evidence ONE archived path gives for every term the file's own fields left unmatched, or null when
    /// it does not supply all of them. Token-bounded like every other field.</summary>
    static List<MatchEvidence>? PathEvidence(IReadOnlyList<SearchTerm> terms, List<List<MatchEvidence>> perTerm, string pathNorm, string path)
    {
        var found = new List<MatchEvidence>();
        for (int i = 0; i < terms.Count; i++)
        {
            if (perTerm[i].Count > 0) continue;
            var before = found.Count;
            foreach (var alias in Aliases(terms[i]))
            {
                var at = MatchOffset(pathNorm, Normalize(alias));
                if (at >= 0) found.Add(new MatchEvidence(terms[i].Name, alias, "contents", at, path));
            }
            if (found.Count == before) return null;
        }
        return found;
    }

    /// <summary>A term's candidate strings: the name itself first, then the caller's aliases in the order given. The
    /// library supplies none of them.</summary>
    static IEnumerable<string> Aliases(SearchTerm t)
    {
        yield return t.Name;
        if (t.Aliases is null) yield break;
        foreach (var a in t.Aliases) yield return a;
    }

    /// <summary>Every (alias, field) pair of this term that matches, with the FIRST offset in that field. Aliases in
    /// the caller's order (the term name first), fields in the order name → description → page name; a hit's
    /// evidence is therefore complete, and its order never depends on iteration luck.</summary>
    static void CollectMatches(SearchTerm term, string nameNorm, string descNorm, string? pageNameNorm, List<MatchEvidence> into)
    {
        foreach (var alias in Aliases(term))
        {
            var normAlias = Normalize(alias);
            foreach (var (field, value) in Fields(nameNorm, descNorm, pageNameNorm))
            {
                var at = MatchOffset(value, normAlias);
                if (at >= 0) into.Add(new MatchEvidence(term.Name, alias, field, at));
            }
        }
    }

    static IEnumerable<(string Field, string Value)> Fields(string nameNorm, string descNorm, string? pageNameNorm)
    {
        yield return ("name", nameNorm);
        yield return ("description", descNorm);
        if (pageNameNorm is not null) yield return ("pageName", pageNameNorm);
    }

    /// <summary>D3's total order: live before retired before removed; then modId ascending; then date descending;
    /// then fileId ascending. Total means total — two rows are never tied, so paging is stable.</summary>
    static int Compare(FileHit a, FileHit b)
    {
        int c = Rank(a.File.Status).CompareTo(Rank(b.File.Status));
        if (c != 0) return c;
        c = a.ModId.CompareTo(b.ModId);
        if (c != 0) return c;
        c = b.File.Date.CompareTo(a.File.Date);
        if (c != 0) return c;
        return a.File.FileId.CompareTo(b.File.FileId);
    }

    static int Rank(FileStatus s) => s switch { FileStatus.Live => 0, FileStatus.Retired => 1, _ => 2 };

    /// <summary>The paging token: sha1 over the searched pages' (modId, substanceHash) pairs in modId order, plus the
    /// category and status filters. A follow-up page carrying a stale token is refused rather than served over a list
    /// that moved — the filters are in the input because changing them changes the list just as surely as a refresh.</summary>
    static string Token(IEnumerable<(PageSnapshot Snap, string Contents)> pages, IReadOnlyList<string>? categories, IReadOnlyList<FileStatus>? statuses)
    {
        // The exact spelling matters: an independent implementation has to produce the same token, so it is written
        // out rather than left to whatever a StringBuilder happened to do. Per searched page, in modId ascending
        // order, "<modId>:<substanceHash>\n"; then "categories=<sorted verbatim, comma-joined or empty>\n"; then
        // "statuses=<sorted lower-case names, comma-joined or empty>\n"; sha1 of that UTF-8 text, lower-case hex.
        var sb = new StringBuilder();
        // A page holding archive listings appends "+c:<their hash>" to its line; one without is spelled as before.
        foreach (var (p, c) in pages.OrderBy(p => p.Snap.ModId))
            sb.Append(p.ModId).Append(':').Append(p.SubstanceHash).Append(c.Length == 0 ? "" : "+c:" + c).Append('\n');
        sb.Append("categories=");
        if (categories is { Count: > 0 }) sb.Append(string.Join(",", categories.OrderBy(x => x, StringComparer.Ordinal)));
        sb.Append('\n').Append("statuses=");
        if (statuses is { Count: > 0 })
            sb.Append(string.Join(",", statuses.Select(s => s.ToString().ToLowerInvariant()).OrderBy(x => x, StringComparer.Ordinal)));
        sb.Append('\n');
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }
}
