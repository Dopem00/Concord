// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/nexuscatalog/CatalogCommands.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Concord's own argument helpers (CatalogSupport.cs) and mod-id reader instead of the houseCARL-derived ones; a refusal is read from the answer, not a process-wide flag; a page refusal carries the page's note (e.g. why
// Concord is offline); the history view; texts name Concord's commands.

namespace Concord.Core.Steward.Catalog;

// In SkySteward these two operations sat behind the nexuscatalog program (from SkySteward's houseCARL fork's catalogue tools, SkySteward's
// own work); here they sit behind concord catalog (src/Concord/ProgramSteward.cs).

/// <summary>
/// The two operations over the persistent Nexus page catalogue (<see cref="NexusCatalog"/>):
/// <c>concord catalog</c> holds and shows the stored hub pages, and <c>concord catalog search</c>
/// searches their FILES by name and alias.
///
/// <para><b>Why these exist beside a live page lookup.</b> Upstream houseCARL's <c>housecarl_nexus_mod files=true</c> renders a
/// page's file list into a bounded response and forgets it: a 200-file patch hub loses most of its rows to the cap,
/// and the next question fetches the same page again. The catalogue stores what was read, says how old it is, and
/// lets a caller page through the whole list and search across several hubs at once WITHOUT a request. The
/// division of labour: a live lookup answers "what does this page say right now", these answer "which
/// file, on the hubs I have catalogued, is named after the thing I am looking for".</para>
///
/// <para><b>What a hit is not.</b> A file whose name mentions a mod is a LEAD. The source exposes no per-file
/// requirement field, so nothing here can say a file applies to a load order, is compatible with anything, or
/// repairs anything — every search result carries the library's fixed sentence saying so, and the other names in a
/// filename are reported as mentions to check, never as resolved requirements.</para>
///
/// <para><b>Requests.</b> The search NEVER fetches. The catalogue tool fetches only when a caller says so
/// (<c>add</c> or <c>refresh</c>), never more times than <c>--max-requests</c> allows, and says per page how many
/// attempts it made and where the answer came from.</para>
/// </summary>
public static class CatalogCommands
{
    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  concord catalog
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    public static Task<string> CatalogView(
        NexusCatalog catalog,
            string? page = null,
            string? add = null,
            string? import = null,
            string? refresh = null,
            string? mods = null,
            int max_requests = 10,
            int offset = 0,
            int limit = 50,
            string? categories = null,
            string? status = null,
            string? snapshot = null,
            string? format = null,
            Action<RefreshTally>? tally = null,
        CancellationToken ct = default) => Guard.Tool(ToolNames.NexusCatalog, async () =>
    {
        bool json = Wire.WantsJson(format, out var ferr);
        if (ferr is not null) return Wire.Refuse(json, ferr);

        // refresh= is a MODIFIER, not a mode: it says how hard page= and add= should try the network. It is a mode of
        // its own only when neither of those is present. import= is the odd one out — it reads a file, so a network
        // policy has nothing to modify there.
        int modes = (page is { Length: > 0 } ? 1 : 0) + (add is { Length: > 0 } ? 1 : 0) + (import is { Length: > 0 } ? 1 : 0);
        if (modes > 1)
            return Wire.Refuse(json, "error: concord catalog does one thing per call — page, add OR import, "
                + "not several (--refresh rides along with page or add). Call it again for the next one.");
        if (import is { Length: > 0 } && refresh is { Length: > 0 })
            return Wire.Refuse(json, "error: import reads a file and makes no request, so --refresh has nothing to say about it. "
                + "Drop --refresh, or use add to fetch the page instead of importing an archive of it.");

        if (max_requests < 0)
            return Wire.Refuse(json, $"error: --max-requests {max_requests} is negative. Pass 0 (make no request) or a positive attempt budget.");

        // ---- import: no network at all -------------------------------------------------------------
        if (import is { Length: > 0 })
        {
            var paths = SplitList(import);
            if (paths.Count == 0)
                return Wire.Refuse(json, "error: import listed no paths. Pass one or more archive file paths separated by commas or newlines.");
            var rows = new List<(string Path, ImportResult? Result, string? Error)>();
            foreach (var p in paths)
            {
                try { rows.Add((p, catalog.ImportFile(p), null)); }
                catch (Exception ex) { rows.Add((p, null, Guard.Flatten(ex.Message))); }
            }
            return json ? CatalogJson.Import(rows) : CatalogText.Import(rows);
        }

        // ---- page: ask Nexus, then show the page ---------------------------------------------------
        if (page is { Length: > 0 })
        {
            var (id, idError) = ResolveSseModId(page);
            if (idError is not null) return Wire.Refuse(json, "error: page: " + idError);
            var (pageMode, _, pageModeError) = ParseRefresh(refresh);
            if (pageModeError is not null) return Wire.Refuse(json, pageModeError);
            if (limit <= 0) limit = 50;
            if (limit > 200) limit = 200;
            if (offset < 0) offset = 0;

            var view = await catalog.GetPageAsync(id, pageMode, ct, max_requests);
            var prov = view.Provenance;
            var snap = view.Snapshot;
            var served = ServedLine(view, pageMode, max_requests);
            if (snap is null)
                return Wire.Refuse(json,
                    $"error: page {id} could not be shown: {served}, and the catalogue holds no stored copy of it "
                  + $"({StateWord(prov.State)}{(prov.StateDetail is null ? "" : ": " + prov.StateDetail)}). "
                  + (prov.Note is { Length: > 0 } why ? why + " " : "")
                  + $"Nothing is served in its place. Try again, or import an archived response with concord catalog import <path>.");

            var token = PageToken(snap);
            if (snapshot is { Length: > 0 } && !string.Equals(snapshot.Trim(), token, StringComparison.OrdinalIgnoreCase))
                return Wire.Refuse(json,
                    $"error: the catalogue changed since that page was served: restart from offset 0. (page {id}'s snapshot token is now "
                  + $"{token}, the call carried {snapshot.Trim()}.)");

            var cats = SplitList(categories);
            var (wanted, statusError) = ParseStatuses(status);
            if (statusError is not null) return Wire.Refuse(json, statusError);

            var rows = InD3Order(snap.Files
                .Where(f => cats.Count == 0 || cats.Any(c => string.Equals(c, f.Category, StringComparison.OrdinalIgnoreCase)))
                .Where(f => wanted is null || wanted.Contains(f.Status))).ToList();
            var window = rows.Skip(offset).Take(limit).ToList();
            var lineage = LineageCounts(snap);

            var contents = catalog.ContentsFor(snap);
            return json
                ? CatalogJson.Page(snap, prov, rows.Count, offset, limit, window, lineage, token, served, contents)
                : CatalogText.Page(snap, prov, rows.Count, offset, limit, window, lineage, token, served, contents);
        }

        // ---- add / refresh: the only paths that may make a request --------------------------------
        if (add is { Length: > 0 } || refresh is { Length: > 0 })
        {
            var (mode, scope, modeError) = ParseRefresh(refresh);
            if (modeError is not null) return Wire.Refuse(json, modeError);

            var ids = new List<int>();
            var bad = new List<string>();
            // add= names its own pages; mods= narrows a refresh that named none. Reading both would quietly seed
            // whatever mods= listed, which is not what "narrows" means — so with add= present, mods= is refused by
            // name rather than half-honoured.
            if (add is { Length: > 0 } && mods is { Length: > 0 })
                return Wire.Refuse(json, "error: add already names the pages to seed, so --mods has nothing to narrow. "
                    + "Pass the ids to add (they are fetched per --refresh), or use refresh with --mods on pages already stored.");
            foreach (var raw in SplitList(add).Concat(SplitList(mods)))
            {
                var (id, err) = ResolveSseModId(raw);
                if (err is not null) bad.Add(raw);
                else if (!ids.Contains(id)) ids.Add(id);
            }

            if (scope is not RefreshScope.Listed)
            {
                var store = catalog.Status();
                var fromStore = store.PageRows
                    .Where(r => scope == RefreshScope.EveryPage || r.State == PageState.Stale)
                    .Select(r => r.ModId)
                    .Where(m => ids.Count == 0 || ids.Contains(m))
                    .ToList();
                // nothing stale is a finished refresh, not a refusal: Concord Desktop's Running page would call it failed (B3)
                if (fromStore.Count == 0 && scope == RefreshScope.StaleOnly && !json)
                    return "refresh stale found no stale page in the catalogue: nothing was fetched. refresh all or refresh force --mods <id> asks again anyway.";
                if (fromStore.Count == 0)
                    return Wire.Refuse(json, scope == RefreshScope.EveryPage
                        ? "error: refresh all found no pages in the catalogue to refresh. Add one first with concord catalog add <id>."
                        : "error: refresh stale found no stale page in the catalogue. Nothing was fetched; refresh all or refresh force --mods <id> forces one.");
                ids = fromStore;
            }
            else if (ids.Count == 0)
                return Wire.Refuse(json, bad.Count > 0
                    ? $"error: no Nexus mod id was readable from: {string.Join(", ", bad)}. Pass numeric ids or Skyrim SE mod URLs, separated by commas."
                    : "error: name the pages: add <ids or URLs> to seed them, or refresh force --mods <ids> to re-read pages already stored. "
                    + "(refresh stale and refresh all pick their own set from the store.)");

            var result = await catalog.RefreshAsync(ids, mode, ct, max_requests);
            var did = RefreshTally.Of(result, mode, max_requests);
            if (mode != RefreshMode.Offline) tally?.Invoke(did); // a run told not to ask has nothing to report
            return json ? CatalogJson.Refresh(result, mode, max_requests, bad, did) : CatalogText.Refresh(result, mode, max_requests, bad, did);
        }

        // ---- status ------------------------------------------------------------------------------
        var status0 = catalog.Status();
        return json ? CatalogJson.Status(status0) : CatalogText.Status(status0);
    }, ct);

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  concord catalog search
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    public static string FileSearch(
        NexusCatalog catalog,
            string terms,
            string? mods = null,
            string? categories = null,
            string? status = null,
            bool include_page_name = false,
            int offset = 0,
            int limit = 25,
            string? snapshot = null,
            string? format = null,
        CancellationToken ct = default) => Guard.Tool(ToolNames.NexusFileSearch, () =>
    {
        bool json = Wire.WantsJson(format, out var ferr);
        if (ferr is not null) return Wire.Refuse(json, ferr);

        var parsed = ParseTerms(terms);
        if (parsed.Count == 0)
            return Wire.Refuse(json, "error: the search terms are empty. Give at least one thing to look for, e.g. "
                + "concord catalog search \"Second Great War|SGW\" (the name, then any aliases after a vertical bar).");

        var scope = new List<int>();
        var bad = new List<string>();
        foreach (var raw in SplitList(mods))
        {
            var (id, err) = ResolveSseModId(raw);
            if (err is not null) bad.Add(raw);
            else if (!scope.Contains(id)) scope.Add(id);
        }
        if (bad.Count > 0)
            return Wire.Refuse(json, $"error: --mods: no Nexus mod id was readable from: {string.Join(", ", bad)}. "
                + "Pass numeric ids or Skyrim SE mod URLs, separated by commas.");

        var cats = SplitList(categories);
        var (wanted, statusError) = ParseStatuses(status);
        if (statusError is not null) return Wire.Refuse(json, statusError);

        if (limit <= 0) limit = 25;
        if (limit > 200) limit = 200;
        if (offset < 0) offset = 0;

        var result = catalog.Search(new FileSearchQuery(
            Terms: parsed,
            Mods: scope.Count == 0 ? null : scope,
            Categories: cats.Count == 0 ? null : cats,
            Statuses: wanted?.ToList(),
            IncludePageName: include_page_name,
            Offset: offset,
            Limit: limit,
            SnapshotToken: string.IsNullOrWhiteSpace(snapshot) ? null : snapshot!.Trim()));

        if (result.Refused)
            return Wire.Refuse(json, "error: " + (result.RefusalReason ?? "the search was refused and gave no reason — report this."));

        return json ? CatalogJson.Search(result, parsed) : CatalogText.Search(result, parsed);
    }, ct);

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  input parsing — one owner per shape, every failure named (Q3)
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Which pages a refresh covers: the ones the caller listed, every stale page, or every page.</summary>
    internal enum RefreshScope { Listed, StaleOnly, EveryPage }

    /// <summary>Split a comma/newline/semicolon separated parameter into trimmed, non-empty entries. Paths keep
    /// their spaces and drive letters — only the separators are structural.</summary>
    /// <summary>A bare mod id or a Nexus mod URL; the catalogue holds Skyrim Special
    /// Edition pages only, so a URL for another game is refused rather than read as an SSE id.</summary>
    internal static (int modId, string? error) ResolveSseModId(string s)
    {
        var (id, domain, error) = ModRef.Parse(s);
        if (error is not null) return (0, error);
        if (domain is not null && !string.Equals(domain, "skyrimspecialedition", StringComparison.OrdinalIgnoreCase))
            return (0, $"that is a '{domain}' Nexus URL; the page catalogue holds Skyrim Special Edition pages only. "
                + "Pass an SSE mod id or a skyrimspecialedition URL.");
        return (id, null);
    }

    internal static List<string> SplitList(string? raw)
    {
        var outp = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return outp;
        foreach (var part in raw.Split(new[] { ',', '\n', '\r', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = part.Trim();
            if (t.Length > 0) outp.Add(t);
        }
        return outp;
    }

    /// <summary>Read <c>terms=</c>: one entry per term, aliases after the name separated by '|'. Only the EXTRA
    /// aliases go in the list — the library already tries a term's own name first, so repeating it there would
    /// report the same match twice. The library ships no alias table on purpose (domain knowledge is the caller's
    /// input), so what a caller writes here is the whole vocabulary a search has.</summary>
    internal static List<SearchTerm> ParseTerms(string? raw)
    {
        var terms = new List<SearchTerm>();
        foreach (var entry in SplitList(raw))
        {
            var parts = entry.Split('|', StringSplitOptions.RemoveEmptyEntries)
                             .Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count == 0) continue;
            terms.Add(new SearchTerm(parts[0], parts.Skip(1).ToList()));
        }
        return terms;
    }

    /// <summary>Read a <c>status=</c> filter into the file statuses it names. Null when the caller named none (no
    /// filter). An unrecognised word is refused BY NAME rather than quietly narrowing to nothing.</summary>
    internal static (HashSet<FileStatus>? Wanted, string? Error) ParseStatuses(string? raw)
    {
        var words = SplitList(raw);
        if (words.Count == 0) return (null, null);
        var set = new HashSet<FileStatus>();
        foreach (var w in words)
            switch (w.ToLowerInvariant())
            {
                case "live" or "current": set.Add(FileStatus.Live); break;
                case "retired" or "old" or "archived": set.Add(FileStatus.Retired); break;
                case "removed" or "gone": set.Add(FileStatus.Removed); break;
                default:
                    return (null, $"error: status='{w}' is not a file status — use 'live', 'retired' or 'removed' "
                                + "(the SOURCE category, e.g. OPTIONAL or OLD_VERSION, is the --categories filter).");
            }
        return (set, null);
    }

    /// <summary>Read <c>refresh=</c> into a mode and the set of pages it covers. The DEFAULT is
    /// <see cref="RefreshMode.Force"/>: a caller asking to see a page is asking what the page says NOW, so the tool
    /// asks Nexus and falls back to the stored copy only when the source does not answer. <c>if-stale</c> and <c>offline</c> remain, and the
    /// status listing and the search never reach this at all: neither ever fetches.</summary>
    internal static (RefreshMode Mode, RefreshScope Scope, string? Error) ParseRefresh(string? raw)
    {
        var r = raw?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(r)) return (RefreshMode.Force, RefreshScope.Listed, null);
        return r switch
        {
            "offline" => (RefreshMode.Offline, RefreshScope.Listed, null),
            "if-stale" or "ifstale" or "if_stale" => (RefreshMode.IfStale, RefreshScope.Listed, null),
            "force" => (RefreshMode.Force, RefreshScope.Listed, null),
            "stale" => (RefreshMode.IfStale, RefreshScope.StaleOnly, null),
            "all" => (RefreshMode.Force, RefreshScope.EveryPage, null),
            _ => (RefreshMode.Offline, RefreshScope.Listed,
                  $"error: refresh '{raw}' is not recognized — use 'offline' (never fetch), 'if-stale' (fetch a missing or "
                + "day-old page), 'force' (fetch the named pages), 'stale' (every stale page in the store) or 'all' (every stored page)."),
        };
    }

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  shared shaping — the two renderers read these, so text and json cannot disagree about the data
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The total order over files: live before retired before removed, then page, then newest first,
    /// then file id. Deterministic, so a second page of the same list is the same list.</summary>
    internal static IEnumerable<CatalogFile> InD3Order(IEnumerable<CatalogFile> files) =>
        files.OrderBy(f => f.Status switch { FileStatus.Live => 0, FileStatus.Retired => 1, _ => 2 })
             .ThenBy(f => f.ModId)
             .ThenByDescending(f => f.Date)
             .ThenBy(f => f.FileId);

    /// <summary>How many files on the page share each name (ordinal, ignoring case) — the same-name lineage, the
    /// only successor relation the source supports. A name with one file is not a lineage.</summary>
    internal static Dictionary<string, List<int>> LineageCounts(PageSnapshot snap)
    {
        var byName = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in snap.Files.OrderBy(f => f.Date).ThenBy(f => f.FileId))
        {
            if (!byName.TryGetValue(f.Name, out var l)) byName[f.Name] = l = new List<int>();
            l.Add(f.FileId);
        }
        return byName;
    }

    /// <summary>The page view's paging token: the first 16 characters of the snapshot's SUBSTANCE hash — the file
    /// table and the mod entity without the download and endorsement counters, which is what the library's own
    /// search token is built from too. A page view covers exactly one page, so that page's substance is the thing
    /// that must not have moved; a follow-on page carrying an older token is refused rather than served over a
    /// list that changed underneath it. The whole-response <c>contentHash</c> is NOT this: it moves when a counter
    /// ticks or when a different query shape observes the same page, neither of which moves a row. (The SEARCH
    /// token is the library's, over its whole scope; each surface checks its own.)</summary>
    internal static string PageToken(PageSnapshot snap)
    {
        // A snapshot written before the substance hash existed carries "" — fall back to the raw identity rather
        // than hand out an empty token that every follow-on page would match.
        var h = string.IsNullOrEmpty(snap.SubstanceHash) ? snap.ContentHash : snap.SubstanceHash;
        return h.Length >= 16 ? h[..16] : h;
    }

    /// <summary>What actually happened on this call, in one sentence a reader does not have to infer from counts.
    /// A fetch that FAILED leaves the stored copy standing (the library keeps it and annotates the attempt), and
    /// this is where that gets said out loud — "0 requests" alone would read as "nothing needed asking".</summary>
    internal static string ServedLine(PageResult r, RefreshMode mode, int budget)
    {
        if (r.ServedFrom == "fetch") return $"fetched now ({r.RequestsAttempted} request(s))";
        if (r.Coalesced) return "served from another call's in-flight fetch of the same page (no second request)";
        if (r.Provenance.LastAttempt is { } a && a.Outcome != "complete")
        {
            var kind = a.Kind ?? a.Outcome;
            if (kind.Contains("budget", StringComparison.OrdinalIgnoreCase))
                return $"served from the stored copy because --max-requests {budget} stopped the fetch before any attempt was made";
            return $"served from the stored copy because Nexus did not answer: {kind}"
                 + (a.Requests > 0 ? $" ({a.Requests} attempt(s), {r.WaitedMs} ms waiting)" : "");
        }
        return mode switch
        {
            RefreshMode.Offline => "served from the stored copy (--refresh offline: no request was made)",
            RefreshMode.IfStale => "served from the stored copy (--refresh if-stale: the copy is inside the freshness window, so nothing was asked)",
            _ => $"served from the stored copy ({r.RequestsAttempted} request(s) attempted)",
        };
    }

    internal static string StateWord(PageState s) => s switch
    {
        PageState.Fresh => "fresh",
        PageState.Stale => "stale",
        PageState.Miss => "miss",
        PageState.Unavailable => "unavailable",
        PageState.UnsupportedSchema => "unsupported-schema",
        _ => s.ToString().ToLowerInvariant(),
    };

    internal static string StatusWord(FileStatus s) => s switch
    {
        FileStatus.Live => "live",
        FileStatus.Retired => "retired",
        _ => "removed",
    };

    /// <summary>A duration a person reads. Null age (no snapshot) is "unknown", never "0". Days are calendar
    /// days (Util.Ages); nothing is rounded up.</summary>
    internal static string Age(TimeSpan? age)
    {
        if (age is null) return "unknown";
        var t = age.Value;
        if (t < TimeSpan.Zero) return "0 m";
        if (t.TotalMinutes < 1) return $"{(int)t.TotalSeconds} s";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes} m";
        if (t.TotalDays < 1) return $"{(int)t.TotalHours} h";
        var now = DateTime.Now;
        return $"{Util.Ages.WholeDays(now - t, now)} d";
    }

    internal static string Instant(DateTimeOffset? t) => t?.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") ?? "unknown";
    internal static string Day(DateTimeOffset? t) => t?.UtcDateTime.ToString("yyyy-MM-dd") ?? "unknown";
    internal static string PageUrl(int modId) => $"https://www.nexusmods.com/skyrimspecialedition/mods/{modId}?tab=files";

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    /// <summary>Is this answer a refusal (an "error:" line, or json with "ok": false)? The command line's exit code reads it.</summary>
    public static bool IsRefusal(string answer) => Wire.IsRefusal(answer);

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  concord catalog history (Concord: the library's History, which SkySteward's command line did not show)
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One page's append-only history, oldest first: fetched / unchanged / imported, files added, changed,
    /// removed and restored, listings read and changed, incomplete observations, a corrupt snapshot moved aside. No
    /// network. A page the store has never held is refused by name, never shown as an empty history.</summary>
    public static string HistoryView(NexusCatalog catalog, string page, string? format = null, CancellationToken ct = default) =>
        Guard.Tool(ToolNames.NexusCatalog, () =>
        {
            bool json = Wire.WantsJson(format, out var ferr);
            if (ferr is not null) return Wire.Refuse(json, ferr);
            var (id, idError) = ResolveSseModId(page);
            if (idError is not null) return Wire.Refuse(json, "error: history: " + idError);
            var events = catalog.History(id);
            var prov = catalog.Provenance(id);
            if (events.Count == 0)
                return Wire.Refuse(json, $"error: page {id} has no history in the catalogue ({StateWord(prov.State)}): it was never added " +
                                         $"or imported. concord catalog add {id} reads it.");
            var name = catalog.Peek(id)?.Name;
            if (json)
            {
                var o = new System.Text.Json.Nodes.JsonObject
                {
                    ["tool"] = ToolNames.NexusCatalog, ["view"] = "history", ["modId"] = id, ["name"] = name,
                    ["state"] = StateWord(prov.State), ["age"] = prov.Age is null ? null : Age(prov.Age), ["events"] = events.Count,
                    ["history"] = new System.Text.Json.Nodes.JsonArray(events.Select(e => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                    {
                        ["at"] = Instant(e.At), ["kind"] = e.Kind, ["fileId"] = e.FileId, ["detail"] = e.Detail,
                    }).ToArray()),
                    ["scopeNote"] = "what this catalogue saw at each read; a change between two reads shows at the second, not when the author made it",
                };
                return o.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
            var sb = new System.Text.StringBuilder();
            sb.Append("page ").Append(id).Append(" — ").Append(name ?? "(no snapshot)").Append("  history: ").Append(events.Count).Append(" event(s), oldest first");
            sb.Append("\nstate ").Append(StateWord(prov.State)).Append(" · age ").Append(Age(prov.Age));
            foreach (var e in events)
                sb.Append("\n  ").Append(Instant(e.At)).Append("  ").Append(e.Kind)
                  .Append(e.FileId is { } f ? $"  file {f}" : "").Append(e.Detail is { Length: > 0 } d ? "  — " + d : "");
            sb.Append("\n(what this catalogue saw at each read; a change between two reads shows at the second, not when the author made it.)");
            return sb.ToString();
        }, ct);
}
