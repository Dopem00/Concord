// Part of Concord. The two Nexus lookups are ported from WHAM nexus-api-tool by Cecell,
// https://github.com/cecell/wham-nexus-api-tool, src/main.cpp at commit 68459fb5465738b871689bd38db5826f5a4b27f9:
// search-files (cmd_search_files, lines 1833-1891: the modFileContents query, its fileNameWildcard filter, the mod-id range
// split in halves above 10,000 results and the pages of 80) and dependents (requirement_nodes and cmd_dependents, lines
// 1190-1267: legacyModsByDomain's modRequirements.modsRequiringThisMod, 50 a request). WHAM is GPL-3.0; this file is
// GPL-3.0-only like the rest of Concord. Copyright (C) 2026 Cecell (the method); Copyright (C) 2026 Dopem (this port).
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: C++ to C#; both queries go through Concord's own keyless POST (NexusPost: no API key, no
// account, Concord's Internet switch) with the catalogue's retry rules and WHAM's own pace of one query per 3 seconds;
// the game is always Skyrim Special Edition (1704); the answer is the discovery record Concord's WHAM adapter (ported from
// SkySteward by Piranha91, Wham.cs) already writes (schema 1), so patch search and patch candidates read it unchanged,
// with the raw GraphQL replies as its evidence in place of a WHAM process's streams.

using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using Concord.Core.Update;

namespace Concord.Core.Steward.Wham;

/// <summary>Concord's own Nexus lookups, WHAM's method without WHAM's program: which indexed Nexus archives hold a file of
/// this exact name (search-files), and which Nexus pages declare a requirement on this mod (dependents). Keyless GraphQL
/// only. A hit is a candidate page to inspect, never a verified patch (the record says what was not covered).</summary>
public static class NexusLookup
{
    /// <summary>The record's provider: Concord itself, with WHAM's method.</summary>
    public const string Provider = "Concord (from WHAM's method)";

    public const string Method = "WHAM nexus-api-tool's search-files and dependents (by Cecell, GPL-3.0), ported into Concord";
    public const string Source = "https://github.com/cecell/wham-nexus-api-tool";
    public const string Revision = "68459fb5465738b871689bd38db5826f5a4b27f9";

    /// <summary>Dependents in one request: WHAM's kPageSize (100 goes over the GraphQL complexity limit).</summary>
    public const int RequirementPage = 50;

    /// <summary>Archive rows in one request: the most modFileContents gives (WHAM, SkySteward's catalogue).</summary>
    public const int FilePage = 80;

    /// <summary>The file-contents index serves only the first 10,000 results of one query (WHAM).</summary>
    public const long IndexWindow = 10000;

    /// <summary>WHAM's default mod-id range for search-files (--mod-range 1-999999).</summary>
    public const long RangeLow = 1, RangeHigh = 999999;

    /// <summary>WHAM's query pace (kQueryGapMs): one GraphQL request per 3 seconds, a human pace.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(3);

    public const string FilesQuery =
        "query($f:ModFileContentSearchFilter,$o:Int,$c:Int){modFileContents(filter:$f,offset:$o,count:$c){totalCount nodes{modId fileId filePath fileSize}}}";

    public const string DependentsGraphQl =
        "query($ids:[CompositeDomainWithIdInput!]!,$offset:Int,$count:Int){legacyModsByDomain(ids:$ids){nodes{name modRequirements{" +
        "modsRequiringThisMod(offset:$offset,count:$count){totalCount nodes{modId modName gameId notes}}}}}}";

    /// <summary>The sentence when Concord is offline and has no saved answer to the question.</summary>
    public const string OfflineNoSaved =
        "Concord is offline (Internet = Never, CONCORD_OFFLINE or --offline), so Nexus was not asked, and no saved answer to this question was found";

    /// <summary>One POST of {query, variables} (tests: recorded replies). Never throws (NexusPost's contract).</summary>
    public delegate Task<NexusReply> Poster(string query, JsonObject variables, CancellationToken ct);

    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Concord-lookup/1.0");
        return h;
    });

    /// <summary>The live poster: Concord's keyless one-attempt POST to api.nexusmods.com/v2/graphql.</summary>
    public static Poster Live => (q, v, ct) => NexusPost.OnceAsync(Http.Value, q, v, ct);

    /// <summary>Runs one lookup and returns its discovery record (schema 1, provider <see cref="Provider"/>). The query is
    /// the one the WHAM adapter takes (Wham.SearchFilesQuery / DependentsQuery). Refuses before the first request while
    /// Concord is offline; a switch turned on between requests stops there with the reason in unreadSources.</summary>
    /// <param name="post">The POST (tests: recorded replies); null: <see cref="Live"/>.</param>
    /// <param name="delay">How a wait is spent (tests: none); null: Task.Delay.</param>
    /// <param name="gap">The least time between two requests; null: <see cref="Gap"/>.</param>
    public static JsonObject Discover(JsonObject query, Poster? post = null, Func<TimeSpan, CancellationToken, Task>? delay = null,
        TimeSpan? gap = null, CancellationToken ct = default)
    {
        Wham.ValidateQuery(query);
        if (NexusPost.OfflineOn) throw new WhamRefusal(OfflineNoSaved);
        var run = new Run(post ?? Live, delay ?? ((t, c) => Task.Delay(t, c)), gap ?? Gap, ct);
        var command = query["command"]!.GetValue<string>();
        var doc = NewRecord(query, command);
        try
        {
            if (command == "search-files") SearchFiles(run, doc, query);
            else Dependents(run, doc, query);
        }
        catch (Stop s) { Unread(doc, command, s.Message); }
        return Finish(doc, run.Calls);
    }

    // ---- the record

    private static JsonObject NewRecord(JsonObject query, string command)
    {
        var notCovered = new JsonArray();
        foreach (var s in Wham.Limitations[command]) notCovered.Add(s);
        notCovered.Add("files hosted outside Nexus are not searched");
        return new JsonObject
        {
            ["schemaVersion"] = 1, ["provider"] = Provider, ["game"] = Wham.Game, ["createdUtc"] = Wham.Now(), ["query"] = query.DeepClone(),
            ["tool"] = new JsonObject
            {
                ["name"] = "Concord", ["version"] = global::Concord.Core.Live.CompanionPackage.ConcordVersion(), ["method"] = Method, ["source"] = Source, ["revision"] = Revision,
                ["endpoint"] = NexusLive.Endpoint + " (keyless)",
            },
            ["calls"] = new JsonArray(), ["candidates"] = new JsonArray(), ["pageIds"] = new JsonArray(), ["hitMeaning"] = Wham.Meaning,
            ["coverage"] = new JsonObject
            {
                ["complete"] = false, ["total"] = null, ["returned"] = 0, ["unreadSources"] = new JsonArray(), ["skipped"] = new JsonArray(),
                ["notCovered"] = notCovered,
            },
        };
    }

    private static void Unread(JsonObject doc, string command, string why) =>
        doc["coverage"]!["unreadSources"]!.AsArray().Add(new JsonObject { ["source"] = command, ["why"] = why });

    private static JsonObject Finish(JsonObject doc, JsonArray calls)
    {
        doc["calls"] = calls;
        var ids = new JsonArray();
        var seen = new HashSet<long>();
        foreach (var c in doc["candidates"]!.AsArray())
            if (seen.Add(Wham.Long(c!["modId"]))) ids.Add(Wham.Long(c["modId"]));
        doc["pageIds"] = ids;
        doc["coverage"]!["complete"] = doc["coverage"]!["unreadSources"]!.AsArray().Count == 0;
        return doc;
    }

    // ---- the requests

    /// <summary>A lookup stopped before its end; the message is the unread reason.</summary>
    private sealed class Stop(string message) : Exception(message);

    private sealed class Run(Poster post, Func<TimeSpan, CancellationToken, Task> delay, TimeSpan gap, CancellationToken ct)
    {
        public readonly JsonArray Calls = [];
        private DateTime _last = DateTime.MinValue;

        /// <summary>One GraphQL request with the catalogue's retry rules (3 attempts; rate-limited, timeout, 5xx and
        /// unreadable are asked again after 2 s then 8 s, or Nexus's Retry-After up to 60 s). Every attempt is kept in
        /// calls. Returns the data object, or stops the lookup with the reason.</summary>
        public JsonObject Ask(string label, string query, JsonObject variables)
        {
            TimeSpan[] backoff = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)];
            for (var attempt = 1; ; attempt++)
            {
                if (NexusPost.OfflineOn)
                    throw new Stop("Concord went offline (CONCORD_OFFLINE or --offline) before this request, so Nexus was not asked; retry when online");
                var since = DateTime.UtcNow - _last;
                if (_last != DateTime.MinValue && since < gap) Wait(gap - since);
                var started = Wham.Now();
                var reply = post(query, variables.DeepClone().AsObject(), ct).GetAwaiter().GetResult();
                _last = DateTime.UtcNow;
                var judged = LiveSource.Judge(reply, pageAnswer: false);
                Calls.Add(new JsonObject
                {
                    ["request"] = label, ["endpoint"] = NexusLive.Endpoint, ["query"] = query, ["variables"] = variables.DeepClone(),
                    ["startedUtc"] = started, ["completedUtc"] = Wham.Now(), ["status"] = reply.Status, ["body"] = reply.Body,
                    ["error"] = judged.Ok ? null : judged.Failure!.Message,
                });
                if (judged.Ok) return JsonNode.Parse(judged.Data.GetRawText())!.AsObject();
                var f = judged.Failure!;
                var retry = f.Kind is SourceFailureKind.RateLimited or SourceFailureKind.Timeout or SourceFailureKind.Unreadable ||
                            f.Kind == SourceFailureKind.HttpError && f.HttpStatus is >= 500 and < 600;
                if (!retry || attempt >= 3) throw new Stop($"Nexus did not answer {label}: {f.Message.TrimEnd('.')}; retry later");
                var wait = f.Kind == SourceFailureKind.RateLimited && f.RetryAfter is { } ra
                    ? (ra > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : ra)
                    : backoff[Math.Min(attempt - 1, backoff.Length - 1)];
                Wait(wait);
            }
        }

        private void Wait(TimeSpan t)
        {
            try { delay(t, ct).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { throw new Stop("the lookup was stopped before Nexus answered"); }
        }
    }

    private static long Id(JsonNode? v) => v switch
    {
        JsonValue x when x.GetValueKind() == JsonValueKind.Number && x.TryGetValue<long>(out var n) => n,
        JsonValue x when x.GetValueKind() == JsonValueKind.String && long.TryParse(x.GetValue<string>(), out var n) => n,
        _ => 0,
    };

    private static string? Text(JsonNode? v) => v is JsonValue x && x.GetValueKind() == JsonValueKind.String ? x.GetValue<string>() : null;

    // ---- search-files (WHAM's cmd_search_files)

    private static JsonObject FileFilter(string name, long low, long high) => new()
    {
        ["gameId"] = new JsonArray(new JsonObject { ["value"] = Wham.GameId, ["op"] = "EQUALS" }),
        ["modId"] = new JsonArray(new JsonObject { ["value"] = low, ["op"] = "GTE" }, new JsonObject { ["value"] = high, ["op"] = "LTE" }),
        ["fileNameWildcard"] = new JsonArray(new JsonObject { ["value"] = name, ["op"] = "WILDCARD" }),
    };

    private static JsonObject FilePageOf(JsonObject data)
    {
        if (data["modFileContents"] is not JsonObject page || page["nodes"] is not JsonArray ||
            page["totalCount"] is not JsonValue tc || tc.GetValueKind() != JsonValueKind.Number)
            throw new Stop("Nexus answered the archive search in a shape Concord does not read; retry later");
        return page;
    }

    private static void SearchFiles(Run run, JsonObject doc, JsonObject query)
    {
        var name = query["name"]!.GetValue<string>();
        var max = Wham.Long(query["maxResults"]);
        var cov = doc["coverage"]!.AsObject();
        cov["modRange"] = new JsonArray(RangeLow, RangeHigh);
        // the counts first: a range over the index's 10,000 is split in halves until each part fits (WHAM)
        var todo = new Stack<(long, long)>();
        todo.Push((RangeLow, RangeHigh));
        var parts = new List<(long Low, long High, long Count)>();
        long total = 0;
        while (todo.Count > 0)
        {
            var (a, b) = todo.Pop();
            var n = Id(FilePageOf(run.Ask($"the archive count for mods {a}-{b}", FilesQuery,
                new JsonObject { ["f"] = FileFilter(name, a, b), ["o"] = 0, ["c"] = 1 }))["totalCount"]);
            if (n == 0) continue;
            if (n > IndexWindow && b > a)
            {
                var mid = a + (b - a) / 2;
                todo.Push((mid + 1, b));
                todo.Push((a, mid));
                continue;
            }
            if (n > IndexWindow) throw new Stop($"mod {a} alone has more than 10,000 archives with this file name; Nexus's index serves only 10,000");
            parts.Add((a, b, n));
            total += n;
        }
        parts.Sort();
        cov["total"] = total;
        var candidates = doc["candidates"]!.AsArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long returned = 0, notExact = 0;
        var truncated = false;
        foreach (var (a, b, _) in parts)
        {
            long offset = 0;
            while (true)
            {
                if (returned >= max) { truncated = true; break; }
                var page = FilePageOf(run.Ask($"archives of mods {a}-{b} from {offset}", FilesQuery,
                    new JsonObject { ["f"] = FileFilter(name, a, b), ["o"] = offset, ["c"] = FilePage }));
                var nodes = page["nodes"]!.AsArray();
                foreach (var row in nodes)
                {
                    if (returned >= max) { truncated = true; break; }
                    returned++;
                    var mod = Id(row?["modId"]);
                    var file = Id(row?["fileId"]);
                    var path = Text(row?["filePath"]);
                    if (mod < 1 || file < 1 || string.IsNullOrWhiteSpace(path))
                        throw new Stop("Nexus returned an archive row without its mod, file or path; retry later");
                    // the index matches more than the name; Concord keeps only the exact name (WHAM's adapter checks the same)
                    if (!path.Replace('\\', '/').Split('/')[^1].Equals(name, StringComparison.OrdinalIgnoreCase)) { notExact++; continue; }
                    if (!seen.Add($"{mod}\u0001{file}\u0001{path}")) { Unread(doc, "search-files", "Nexus repeated a row while paging; retry to check for skipped results"); continue; }
                    candidates.Add(new JsonObject
                    {
                        ["modId"] = mod, ["sourceUrl"] = $"https://www.nexusmods.com/{Wham.Game}/mods/{mod}", ["basis"] = "search-files",
                        ["fileId"] = file, ["path"] = path,
                    });
                }
                offset += nodes.Count;
                if (truncated || nodes.Count == 0 || offset >= Id(page["totalCount"])) break;
            }
            if (truncated) break;
        }
        cov["returned"] = returned;
        // read, but another name: Nexus's wildcard filter also matches longer names with the same words in them
        // ("... + CEO Windhelm patch.esp" for "... patch.esp", live proof 22 Dec), which WHAM prints with the rest. They are
        // not an answer to the exact name, so they are counted and left out, never "not read" (returned counts them)
        cov["otherNames"] = notExact;
        if (truncated || returned != total)
            Unread(doc, "search-files", "the archive index result is truncated or short; raise --max-results or retry");
    }

    // ---- dependents (WHAM's requirement_nodes and cmd_dependents)

    private static void Dependents(Run run, JsonObject doc, JsonObject query)
    {
        var modId = Wham.Long(query["modId"]);
        var limit = Wham.Long(query["pageSize"]) * Wham.Long(query["maxPages"]);
        var cov = doc["coverage"]!.AsObject();
        var candidates = doc["candidates"]!.AsArray();
        var skipped = cov["skipped"]!.AsArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long offset = 0, total = -1;
        while (true)
        {
            if (offset >= limit)
            {
                if (offset < total) Unread(doc, "dependents", "the dependency enumeration reached --max-pages; raise that limit and retry");
                break;
            }
            var count = (int)Math.Min(RequirementPage, limit - offset);
            var data = run.Ask($"the mods requiring mod {modId} from {offset}", DependentsGraphQl, new JsonObject
            {
                ["ids"] = new JsonArray(new JsonObject { ["gameDomain"] = Wham.Game, ["modId"] = modId }), ["offset"] = offset, ["count"] = count,
            });
            if (data["legacyModsByDomain"]?["nodes"] is not JsonArray mods)
                throw new Stop("Nexus answered the dependency question in a shape Concord does not read; retry later");
            if (mods.Count == 0) throw new Stop($"Nexus Mods has no mod {modId} for {Wham.Game}");
            if (mods[0]?["modRequirements"]?["modsRequiringThisMod"] is not JsonObject page || page["nodes"] is not JsonArray nodes)
                throw new Stop("Nexus answered the dependency question without its list; retry later");
            if (doc["requiredMod"] is null && Text(mods[0]!["name"]) is { } modName) doc["requiredMod"] = new JsonObject { ["modId"] = modId, ["name"] = modName };
            var t = Id(page["totalCount"]);
            if (total >= 0 && t != total) Unread(doc, "dependents", "the dependency count changed during pagination; retry for a consistent enumeration");
            total = t;
            cov["total"] = total;
            foreach (var row in nodes)
            {
                var id = Id(row?["modId"]);
                var game = Id(row?["gameId"]);
                var name = Text(row?["modName"]);
                if (id < 1 || game < 1 || string.IsNullOrWhiteSpace(name))
                    throw new Stop("Nexus returned a dependency without its identity; retry later");
                cov["returned"] = Wham.Long(cov["returned"]) + 1;
                if (!seen.Add($"{game}\u0001{id}")) { Unread(doc, "dependents", "Nexus repeated a row while paging; retry to check for skipped results"); continue; }
                if (game != Wham.GameId)
                {
                    skipped.Add(new JsonObject { ["modId"] = id, ["gameId"] = game, ["why"] = "this dependent belongs to another game" });
                    continue;
                }
                candidates.Add(new JsonObject
                {
                    ["modId"] = id, ["sourceUrl"] = $"https://www.nexusmods.com/{Wham.Game}/mods/{id}", ["basis"] = "dependents",
                    ["name"] = name, ["notes"] = Text(row!["notes"]), ["requiresModId"] = modId,
                });
            }
            offset += nodes.Count;
            if (nodes.Count == 0 || offset >= total)
            {
                if (offset < total) Unread(doc, "dependents", "Nexus ended the list before the reported total; retry the lookup");
                break;
            }
        }
        if (total < 0) cov["total"] = 0;
    }

    // ---- saved answers (offline)

    /// <summary>The newest saved record in folder that answers the same question (the same command and file name, any
    /// case, or the same mod id), from Concord or from WHAM's program; null when there is none. Records that do not read
    /// are passed over. Never asks Nexus.</summary>
    public static Wham.Saved? FindSaved(string folder, JsonObject query)
    {
        if (!Directory.Exists(folder)) return null;
        var command = query["command"]!.GetValue<string>();
        Wham.Saved? best = null;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            Wham.Saved s;
            try { s = Wham.ReadDiscovery(file); }
            catch (Exception e) when (e is WhamRefusal or IOException or UnauthorizedAccessException) { continue; }
            var q = s.Record["query"]!;
            if (q["command"]!.GetValue<string>() != command) continue;
            var same = command == "search-files"
                ? q["name"]!.GetValue<string>().Equals(query["name"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase)
                : Wham.Long(q["modId"]) == Wham.Long(query["modId"]);
            if (!same) continue;
            if (best == null || string.CompareOrdinal(s.Record["createdUtc"]!.GetValue<string>(), best.Record["createdUtc"]!.GetValue<string>()) > 0)
                best = s;
        }
        return best;
    }
}
