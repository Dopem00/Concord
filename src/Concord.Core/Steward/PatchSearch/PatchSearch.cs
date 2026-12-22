// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchsearch.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; the catalogue is Concord's port (Steward/Catalog), called in the same process
// instead of a nexuscatalog subprocess, so query-N.json keeps the call as the equivalent `concord catalog` command line
// and its answer, and the build identity is the sha256 of the Concord assemblies that answered; Nexus requests only
// through the catalogue's LiveSource behind Concord's offline switch (CONCORD_OFFLINE / --offline), and none at all when
// the switch is on; the clock and the catalogue are injectable for tests.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).

using System.Reflection;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;

namespace Concord.Core.Steward.PatchSearch;

/// <summary>One mod of the pair: its plugin, its Nexus page and the search terms (<c>Name|Alias|...</c>).</summary>
public sealed record PairMod(string Plugin, string ModId, string Terms);

/// <summary>What <c>concord patches search</c> is asked: the pair, further pages to hold and search (patch hubs), saved
/// WHAM discovery records, the search's own known answer (<c>PLUGIN_A,PLUGIN_B=PATCH.esp=PAGEID</c>), an earlier
/// record to merge, and the evidence folder.</summary>
public sealed record PatchSearchOptions(
    IReadOnlyList<string> Pairs,
    string Out,
    IReadOnlyList<string>? Hubs = null,
    IReadOnlyList<string>? Discovery = null,
    string? Known = null,
    string? Merge = null,
    bool Offline = false,
    int MaxRequests = 10);

/// <summary>The outcome: exit code (0 written, 2 refused), the one-line summary or the refusal sentence, and the record.</summary>
public sealed record PatchSearchResult(int Code, string Line, JsonObject? Doc);

/// <summary>
/// Record a Nexus patch search for one plugin pair, every request and response kept (SkySteward's patchsearch.py).
///
/// <para>For the pair: <c>add</c> on each mod's own page, each hub page and each page a saved WHAM discovery names
/// (unless offline, which searches only what the catalogue already holds); <c>page</c> on each of those pages, offline,
/// for what the catalogue then holds; <c>search</c> for each mod's terms; one <c>search</c> naming both. A known answer
/// runs the same search on the page of a patch known to exist, so a later "nothing found" can rest on a search shown
/// to find one. The tool ships no alias table: the spellings are the caller's.</para>
///
/// <para>What the pair record carries (schema 1, docs/steward/PATCH-SEARCH.md): <c>hits</c> (a hit is a CANDIDATE, not a
/// fix: a file whose name, description or archive listing mentions both mods), <c>searchedPages</c>,
/// <c>unreadSources</c> (always written, so a missing list is never read as "everything was read"), <c>notCovered</c>,
/// <c>absence</c> (whether "no candidate on the searched pages" may be said at all), and the query evidence. The
/// folder gets query-N.json (the call and its answer), response-N.json (the answer) and patch-search.json.</para>
/// </summary>
public static class PatchSearch
{
    public const string NotKnown = "the search's answer carries no readable coverage, so which pages and archive listings it did not read "
                                 + "is not known; nothing may be said to be absent from it";

    public const string Candidate = "a hit is a file whose name, description or archive listing mentions both mods: a candidate to look at, "
                                  + "not a verified remedy for any conflict";

    public static readonly IReadOnlyList<string> NotCoveredLines =
    [
        "page description prose is not searched; read the pages with the author-reading workflow",
        "only pages held in the local catalogue are searched; Nexus as a whole is not",
        "files hosted outside Nexus are not searched",
    ];

    /// <summary>The <c>queries[].tool</c> values. SkyWright's review reel covers a pair only when its queries hold both
    /// (SkySteward docs/PATCH-DISCOVERY.md, "Handing the record to a specialist"), so they stay SkySteward's operation names;
    /// <c>ranAs</c> beside them is the Concord command line that ran.</summary>
    public const string CatalogTool = "nexuscatalog catalog", SearchTool = "nexuscatalog search";

    public const string Provider = "Concord catalogue (ported from SkySteward nexuscatalog)";

    internal static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Now(Func<DateTimeOffset>? clock = null) =>
        (clock?.Invoke() ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    public static string? Sha256(string path) =>
        File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() : null;

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  curation: SkySteward's curated_hit / coverage_of / unread_of / page_unread / curate_pair / known_answer
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    private static JsonObject? Obj(JsonNode? n) => n as JsonObject;
    private static JsonNode? Get(JsonNode? n, string key) => n is JsonObject o && o.TryGetPropertyValue(key, out var v) ? v : null;
    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n is JsonValue ? n.ToJsonString() : null;
    private static bool Truthy(JsonNode? n) => n switch
    {
        null => false,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0,
        JsonArray a => a.Count > 0,
        JsonObject o => o.Count > 0,
        _ => true,
    };
    private static JsonNode? Clone(JsonNode? n) => n?.DeepClone();

    private static JsonNode? Parse(string? text)
    {
        if (text is null) return null;
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    /// <summary>One file-search hit in the curated shape: the file's name as a string, and the archive paths it matched by.</summary>
    public static JsonObject CuratedHit(JsonNode row)
    {
        var f = Obj(Get(row, "file"));
        var paths = new List<string>();
        if (Get(row, "matches") is JsonArray ms)
            foreach (var m in ms)
                if (m is JsonObject mo && Str(Get(mo, "contentPath")) is { Length: > 0 } p && !paths.Contains(p)) paths.Add(p);
        return new JsonObject
        {
            ["file"] = f is not null ? Clone(Get(f, "name")) : Clone(Get(row, "file")),
            ["pageId"] = Clone(Get(row, "modId")),
            ["fileId"] = Clone(Get(f, "fileId")),
            ["version"] = Clone(Get(f, "version")),
            ["status"] = Clone(Get(f, "status")),
            ["category"] = Clone(Get(f, "category")),
            ["source"] = Clone(Get(row, "sourceUrl")),
            ["contentPaths"] = new JsonArray(paths.Select(p => (JsonNode)p).ToArray()),
        };
    }

    public static JsonObject? CoverageOf(string? text) => Obj(Get(Parse(text), "coverage"));

    /// <summary>The sources one search answer did not read: its unread archive listings and its unsearched pages, or one
    /// "not known" row where the answer or its coverage cannot be read.</summary>
    public static List<JsonObject> UnreadOf(string? text, string label)
    {
        var cov = CoverageOf(text);
        if (cov is null || Get(cov, "contentsUnread") is not JsonArray unreadListings)
            return [new JsonObject { ["source"] = label, ["why"] = NotKnown }];
        var rows = new List<JsonObject>();
        foreach (var u in unreadListings)
        {
            var why = Truthy(Get(u, "sentence")) ? Get(u, "sentence") : Truthy(Get(u, "message")) ? Get(u, "message") : Get(u, "reason");
            rows.Add(new JsonObject
            {
                ["source"] = $"{label} coverage: page {Str(Get(u, "modId"))} file {Str(Get(u, "fileId"))}",
                ["why"] = Clone(why),
            });
        }
        if (Get(cov, "notSearched") is JsonArray pages)
            foreach (var page in pages)
                if (page is JsonObject po)
                    rows.Add(new JsonObject
                    {
                        ["source"] = $"{label} coverage: page {Str(Get(po, "modId"))}",
                        ["why"] = $"the catalogue holds no searchable copy of this page ({Str(Get(po, "state"))}"
                                + (Truthy(Get(po, "detail")) ? $": {Str(Get(po, "detail"))}" : "") + "), so none of its files was searched",
                    });
        return rows;
    }

    /// <summary>A page the catalogue could not show is a source that was not read, with the catalogue's own sentence.</summary>
    public static List<JsonObject> PageUnread(string? text, string modId, int exitCode)
    {
        if (exitCode == 0) return [];
        var why = Str(Get(Parse(text), "error"));
        return [new JsonObject { ["source"] = $"page {modId}", ["why"] = why is { Length: > 0 } ? why : "the catalogue could not show this page and gave no readable reason" }];
    }

    /// <summary>The pair record from the answers: perMod each mod's search text, both the search naming both mods,
    /// pages (mod id, catalogue page text, exit code).</summary>
    public static JsonObject CuratePair(IReadOnlyList<string> pair, IReadOnlyList<string?> perMod, string? both, JsonArray queries,
        IEnumerable<(string ModId, string? Text, int Code)>? pages = null, IReadOnlyDictionary<string, string>? nexusIds = null)
    {
        List<JsonObject>? hits = null;
        if (Parse(both) is JsonObject bothDoc)
        {
            hits = [];
            if (Get(bothDoc, "hits") is JsonArray hs) foreach (var h in hs) if (h is not null) hits.Add(CuratedHit(h));
        }
        var unread = new List<JsonObject>();
        for (var i = 0; i < perMod.Count; i++)
            unread.AddRange(UnreadOf(perMod[i], $"nexuscatalog search for {(i < pair.Count ? pair[i] : i.ToString())}"));
        unread.AddRange(UnreadOf(both, "nexuscatalog search naming both"));
        foreach (var (modId, text, code) in pages ?? []) unread.AddRange(PageUnread(text, modId, code));
        // one row per unread source: an archive listing two answers both name is one listing (SkySteward's dict: first place, last value)
        var keyed = new List<string>();
        var byKey = new Dictionary<string, JsonObject>();
        foreach (var u in unread)
        {
            var src = Str(Get(u, "source")) ?? "";
            var cut = src.IndexOf(" coverage: ", StringComparison.Ordinal);
            var key = (cut >= 0 ? src[(cut + " coverage: ".Length)..] : src) + "|" + (Get(u, "why") is { } w ? Str(w) : "None");
            if (!byKey.ContainsKey(key)) keyed.Add(key);
            byKey[key] = u;
        }
        unread = keyed.Select(k => byKey[k]).ToList();

        var cov = CoverageOf(both) ?? new JsonObject();
        var searched = new JsonArray();
        if (Get(cov, "searched") is JsonArray ss)
            foreach (var p in ss)
                if (p is JsonObject po)
                    searched.Add(new JsonObject { ["pageId"] = Clone(Get(po, "modId")), ["state"] = Clone(Get(po, "state")), ["age"] = Clone(Get(po, "age")) });
        var failed = queries.OfType<JsonObject>().Where(q => Get(q, "isError") is JsonValue v && v.TryGetValue<bool>(out var e) && e)
            .Select(q => Str(Get(q, "tool")) + " " + string.Join(" ", (Obj(Get(q, "args")) ?? new JsonObject()).Select(kv => $"{kv.Key}={Str(kv.Value)}")))
            .ToList();
        var result = hits is null ? "the combined search did not answer in JSON; read its response"
                   : hits.Count == 0 ? "none found" : $"{hits.Count} file(s) name both mods";
        JsonObject absence;
        if (hits is null) absence = Absence(false, "the combined search gave no readable answer");
        else if (hits.Count > 0) absence = Absence(false, "candidates were found");
        else if (unread.Count > 0 || failed.Count > 0 || searched.Count == 0)
        {
            var why = new List<string>();
            if (unread.Count > 0) why.Add($"{unread.Count} source(s) were not read");
            if (failed.Count > 0) why.Add($"{failed.Count} call(s) failed");
            if (searched.Count == 0) why.Add("no page was searched");
            absence = Absence(false, string.Join("; ", why) + ", so nothing may be said to be absent");
        }
        else
            absence = Absence(true, "every searched page and archive listing was read and none names both mods; "
                                  + "this is about the searched pages only, never about Nexus as a whole");
        var doc = new JsonObject
        {
            ["pair"] = new JsonArray(pair.Select(p => (JsonNode)p).ToArray()),
            ["queries"] = queries.DeepClone(),
            ["hits"] = new JsonArray((hits ?? []).Select(h => (JsonNode)h).ToArray()),
            ["hitMeaning"] = Candidate,
            ["searchedPages"] = searched,
            ["oldestCheckedAt"] = Clone(Get(cov, "oldestCheckedAt")),
            ["unreadSources"] = new JsonArray(unread.Select(u => (JsonNode)u).ToArray()),
            ["notCovered"] = new JsonArray(NotCoveredLines.Select(s => (JsonNode)s).ToArray()),
            ["result"] = result,
            ["absence"] = absence,
        };
        if (nexusIds is { Count: > 0 })
            doc["nexusModIds"] = new JsonObject(nexusIds.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
        return doc;
    }

    private static JsonObject Absence(bool claimable, string why) => new() { ["claimable"] = claimable, ["why"] = why };

    /// <summary>The program that answered: the Concord assemblies and the sha256 of each (the catalogue's and the one
    /// that ran the search).</summary>
    public static JsonObject BuildIdentity()
    {
        var sha = new JsonObject();
        foreach (var asm in new[] { typeof(NexusCatalog).Assembly, Assembly.GetEntryAssembly() ?? typeof(PatchSearch).Assembly }.Distinct())
        {
            var loc = asm.Location;
            sha[Path.GetFileName(loc is { Length: > 0 } ? loc : asm.GetName().Name + ".dll")] = loc is { Length: > 0 } ? Sha256(loc) : null;
        }
        var main = typeof(NexusCatalog).Assembly;
        return new JsonObject
        {
            ["exe"] = Environment.ProcessPath,
            ["version"] = main.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? main.GetName().Version?.ToString(),
            ["sha256"] = sha,
            ["note"] = "the catalogue ran inside this Concord process; the assemblies named here are the build that answered",
        };
    }

    /// <summary>The search's own known answer: did the same search, on the known patch's page, find it?</summary>
    public static JsonObject KnownAnswer(string? spec, string? text, JsonNode? query)
    {
        if (string.IsNullOrEmpty(spec)) return new JsonObject();
        var parts = spec.Split('=', 3);
        var (pair, patch, page) = (parts[0], parts[1], parts[2]);
        var hits = new List<JsonObject>();
        if (Get(Parse(text ?? ""), "hits") is JsonArray hs) foreach (var h in hs) if (h is not null) hits.Add(CuratedHit(h));
        var wanted = patch.Trim().ToLowerInvariant();
        var dot = wanted.LastIndexOf('.');
        var stem = dot >= 0 ? wanted[..dot] : wanted;
        var found = hits.Any(h =>
        {
            var file = (Str(Get(h, "file")) ?? "").ToLowerInvariant();
            return file.Contains(wanted) || file.Contains(stem)
                || (Get(h, "contentPaths") as JsonArray ?? []).Any(p => (Str(p) ?? "").ToLowerInvariant().Contains(wanted));
        });
        return new JsonObject
        {
            ["pair"] = new JsonArray(pair.Split(',').Select(p => (JsonNode)p.Trim()).ToArray()),
            ["patch"] = patch.Trim(),
            ["page"] = page.Trim(),
            ["query"] = Clone(query),
            ["hits"] = new JsonArray(hits.Select(h => (JsonNode)h).ToArray()),
            ["found"] = found,
            ["note"] = found ? "the search found the patch known to exist, so it can find a patch of this shape"
                             : "the search did NOT find the patch known to exist; a 'none found' from it proves nothing",
        };
    }

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  the run: SkySteward's main()
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Read and check the arguments, run every call through the catalogue, write the evidence folder.
    /// <paramref name="openCatalog"/> builds the catalogue for this run: its argument says whether it may ask Nexus
    /// (false: build it with no source at all). Nothing is written when a refusal comes back.</summary>
    public static PatchSearchResult Run(PatchSearchOptions a, Func<bool, NexusCatalog> openCatalog, Func<DateTimeOffset>? clock = null,
        string? offlineReason = null)
    {
        var mods = a.Pairs.Select(p => p.Split('=', 3)).ToList();
        if (mods.Count != 2 || mods.Any(m => m.Length != 3 || m.Any(x => x.Trim().Length == 0)))
            return Refused("--pair takes PLUGIN=MODID=TERMS and is given twice, once per mod of the pair.");
        var hubs = a.Hubs ?? [];
        if (mods.Any(m => !IsDigits(m[1].Trim())) || hubs.Any(h => !IsDigits(h.Trim())))
            return Refused("a Nexus mod id is a positive whole number; check --pair and --hub.");
        if (a.Known is { } known && (known.Count(c => c == '=') != 2 || !IsDigits(known.Split('=', 3)[2].Trim())))
            return Refused("--known takes PLUGIN_A,PLUGIN_B=PATCH.esp=PAGEID with a numeric page id.");
        var discoveries = new List<JsonObject>();
        try
        {
            foreach (var path in a.Discovery ?? []) discoveries.Add(WhamDiscoveryRecord.Read(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return Refused($"the discovery record could not be read ({string.Join(' ', ex.Message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}); supply a saved WHAM adapter result.");
        }
        JsonObject? old = null;
        if (a.Merge is { } merge)
        {
            try { old = JsonNode.Parse(File.ReadAllBytes(merge)) as JsonObject ?? throw new InvalidDataException("it is not a JSON object"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                return Refused($"--merge '{merge}' could not be read as a patch-search record ({ex.Message.Trim()}).");
            }
        }
        var out_ = Path.GetFullPath(a.Out);
        if (Directory.Exists(out_) && Directory.EnumerateFileSystemEntries(out_).Any())
            return Refused("--out is not empty; choose a new evidence folder.");
        if (File.Exists(out_)) return Refused("--out is a file; choose a new evidence folder.");
        Directory.CreateDirectory(out_);

        // Concord's Internet switch: when it is on, this run is an offline run whatever was asked, and says why
        var offline = a.Offline || offlineReason is not null;
        using var catalog = openCatalog(!offline);
        var queries = new JsonArray();
        var n = 0;

        (string Text, int Code) Call(string command, JsonObject args, string[] ranAs, Func<string> body)
        {
            var t0 = Now(clock);
            string text;
            try { text = body(); }
            catch (Exception ex) { text = $"{{\"ok\":false,\"error\":{JsonSerializer.Serialize("the catalogue could not run: " + ex.Message)}}}"; }
            var code = CatalogCommands.IsRefusal(text) ? 2 : 0;
            var err = code != 0 ? Str(Get(Parse(text), "error")) ?? text : "";
            var k = n++;
            var response = Path.Combine(out_, $"response-{k}.json");
            var envelope = Path.Combine(out_, $"query-{k}.json");
            File.WriteAllText(response, text);
            var argv = new JsonArray(new[] { "concord" }.Concat(ranAs).Select(s => (JsonNode)s).ToArray());
            File.WriteAllText(envelope, new JsonObject { ["argv"] = argv, ["exitCode"] = code, ["stdout"] = text, ["stderr"] = err }.ToJsonString(Pretty));
            queries.Add(new JsonObject
            {
                ["tool"] = command == "catalog" ? CatalogTool : SearchTool,
                ["ranAs"] = string.Join(' ', argv.Select(x => Str(x)!).Select(s => s.Contains(' ') || s.Contains('\n') ? JsonSerializer.Serialize(s) : s)),
                ["args"] = args,
                ["date"] = t0,
                ["completedUtc"] = Now(clock),
                ["response"] = response,
                ["responseSha256"] = Sha256(response),
                ["requestResponseEnvelope"] = envelope,
                ["requestResponseEnvelopeSha256"] = Sha256(envelope),
                ["exitCode"] = code,
                ["isError"] = code != 0,
                ["error"] = code != 0 ? Flat(err, 400) : null,
            });
            return (text, code);
        }

        var pageIds = new List<string>();
        foreach (var id in mods.Select(m => m[1].Trim()).Concat(hubs.Select(h => h.Trim()))
                     .Concat(discoveries.SelectMany(d => (Get(Get(d, "record"), "pageIds") as JsonArray ?? []).Select(x => Str(x)!))))
            if (!pageIds.Contains(id)) pageIds.Add(id);

        var pages = new List<(string, string?, int)>();
        var perMod = new List<string?>();
        string? knownText = null;
        JsonNode? knownQuery = null;
        if (!offline)
            foreach (var modId in pageIds)
                Call("catalog", new JsonObject { ["add"] = modId, ["max_requests"] = a.MaxRequests, ["format"] = "json" },
                    ["catalog", "add", modId, "--max-requests", a.MaxRequests.ToString(), "--format", "json"],
                    () => CatalogCommands.CatalogView(catalog, add: modId, max_requests: a.MaxRequests, format: "json").GetAwaiter().GetResult());
        foreach (var modId in pageIds)
        {
            var (text, code) = Call("catalog", new JsonObject { ["page"] = modId, ["refresh"] = "offline", ["limit"] = 200, ["format"] = "json" },
                ["catalog", "page", modId, "--refresh", "offline", "--limit", "200", "--format", "json"],
                () => CatalogCommands.CatalogView(catalog, page: modId, refresh: "offline", limit: 200, format: "json").GetAwaiter().GetResult());
            pages.Add((modId, text, code));
        }
        foreach (var m in mods)
        {
            var terms = m[2];
            perMod.Add(Call("search", new JsonObject { ["terms"] = terms, ["format"] = "json", ["limit"] = 200 },
                ["catalog", "search", terms, "--limit", "200", "--format", "json"],
                () => CatalogCommands.FileSearch(catalog, terms, limit: 200, format: "json")).Text);
        }
        var bothTerms = string.Join("\n", mods.Select(m => m[2]));
        var (both, _) = Call("search", new JsonObject { ["terms"] = bothTerms, ["format"] = "json", ["limit"] = 200 },
            ["catalog", "search", .. mods.Select(m => m[2]), "--limit", "200", "--format", "json"],
            () => CatalogCommands.FileSearch(catalog, bothTerms, limit: 200, format: "json"));
        if (a.Known is { } k2)
        {
            var page = k2.Split('=', 3)[2].Trim();
            knownText = Call("search", new JsonObject { ["terms"] = bothTerms, ["mods"] = page, ["format"] = "json", ["limit"] = 200 },
                ["catalog", "search", .. mods.Select(m => m[2]), "--mods", page, "--limit", "200", "--format", "json"],
                () => CatalogCommands.FileSearch(catalog, bothTerms, mods: page, limit: 200, format: "json")).Text;
            knownQuery = queries[^1];
        }

        var pairDoc = CuratePair(mods.Select(m => m[0]).ToList(), perMod, both, queries, pages,
            mods.ToDictionary(m => m[0], m => m[1]));
        if (discoveries.Count > 0)
        {
            pairDoc["discovery"] = new JsonArray(discoveries.Select(d => (JsonNode)d.DeepClone()).ToArray());
            var unread = (JsonArray)pairDoc["unreadSources"]!;
            var notCovered = ((JsonArray)pairDoc["notCovered"]!).Select(x => Str(x)!).ToList();
            foreach (var d in discoveries)
            {
                var cov = Get(Get(d, "record"), "coverage");
                foreach (var u in Get(cov, "unreadSources") as JsonArray ?? [])
                    unread.Add(new JsonObject { ["source"] = $"WHAM discovery {Str(Get(d, "path"))}: {Str(Get(u, "source"))}", ["why"] = Clone(Get(u, "why")) });
                foreach (var s in Get(cov, "notCovered") as JsonArray ?? []) notCovered.Add($"WHAM discovery: {Str(s)}");
            }
            pairDoc["notCovered"] = new JsonArray(notCovered.Distinct().Select(s => (JsonNode)s).ToArray());
            if (discoveries.Any(d => Get(Get(Get(d, "record"), "coverage"), "complete") is JsonValue v && v.TryGetValue<bool>(out var c) && !c))
                pairDoc["absence"] = Absence(false, "a supplied discovery was incomplete; inspect its unread sources");
        }

        var doc = new JsonObject { ["schemaVersion"] = 1, ["pairs"] = new JsonArray(), ["knownAnswer"] = new JsonObject() };
        if (old is not null)
        {
            doc = (JsonObject)old.DeepClone();
            doc["pairs"] = Get(old, "pairs") is JsonArray op ? op.DeepClone() : new JsonArray();
            doc["mergedFrom"] = new JsonObject { ["path"] = a.Merge, ["sha256"] = Sha256(a.Merge!) };
        }
        ((JsonArray)doc["pairs"]!).Add(pairDoc);
        if (a.Known is not null) doc["knownAnswer"] = KnownAnswer(a.Known, knownText, knownQuery);
        doc["build"] = BuildIdentity();
        doc["provider"] = Provider;
        doc["providerLaunch"] = new JsonObject
        {
            ["command"] = "concord catalog (in process)",
            ["args"] = new JsonArray("--store", catalog.Dir),
            ["offline"] = offline,
            ["offlineReason"] = offlineReason ?? (a.Offline ? "--offline was given: no request was made" : null),
        };
        doc["createdUtc"] = Now(clock);
        File.WriteAllText(Path.Combine(out_, "patch-search.json"), doc.ToJsonString(Pretty));
        var summary = new JsonObject
        {
            ["queries"] = queries.Count,
            ["errors"] = new JsonArray(queries.OfType<JsonObject>().Where(q => Get(q, "isError")!.GetValue<bool>()).Select(q => (JsonNode)Str(Get(q, "tool"))!).ToArray()),
            ["hits"] = ((JsonArray)pairDoc["hits"]!).Count,
            ["unreadSources"] = ((JsonArray)pairDoc["unreadSources"]!).Count,
            ["result"] = Str(pairDoc["result"]),
            ["absenceClaimable"] = pairDoc["absence"]!["claimable"]!.GetValue<bool>(),
            ["out"] = Path.Combine(out_, "patch-search.json"),
        };
        return new PatchSearchResult(0, summary.ToJsonString(), doc);
    }

    private static PatchSearchResult Refused(string sentence) => new(2, "REFUSED: " + sentence, null);

    private static bool IsDigits(string s) => s.Length > 0 && s.All(char.IsAsciiDigit);

    private static string Flat(string s, int max)
    {
        var flat = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length > max ? flat[..max] : flat;
    }
}
