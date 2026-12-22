// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/records.py (the patch-candidates kind: check_patch_candidates, evidence, date, the record header and
// template) at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; only the patch-candidates kind (the other record kinds belong to Concord's
// installation-history lane); new in Concord: Compose (one record per pair from patch-search records, Concord's local hit
// lists and saved WHAM discovery, carrying earlier verified/rejected marks forward) and Mark (a named check moves one
// candidate to verified or rejected, written as a new file).

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Steward.PatchSearch;

/// <summary>
/// The <c>patch-candidates</c> instance record (schema 1, SkySteward docs/INSTANCE-RECORDS.md): per plugin pair, the
/// searches it rests on (kind, date, how many sources each did not read, evidence) and every candidate found, each
/// <c>candidate</c> until a named check makes it <c>verified</c> or <c>rejected</c>. A pair with no candidate says
/// whether absence may be claimed and why; it may not when any search left a source unread.
/// </summary>
public static class PatchCandidates
{
    public const int Schema = 1;
    public const string Kind = "patch-candidates";
    public static readonly string[] CandidateStatus = ["candidate", "verified", "rejected"];
    public static readonly string[] SearchKinds = ["nexus-catalogue", "local-masters", "download-archives", "installer-options", "other"];

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  the checker: SkySteward's Problems, text, date, evidence, check_patch_candidates, check (this kind)
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class Problems : List<string>
    {
        public bool Need(bool ok, string sentence)
        {
            if (!ok) Add(sentence);
            return ok;
        }
    }

    private static JsonNode? Get(JsonNode? n, string key) => n is JsonObject o && o.TryGetPropertyValue(key, out var v) ? v : null;
    private static string? Str(JsonNode? v) => v is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? jv.GetValue<string>() : null;
    private static bool Text(JsonNode? v) => Str(v) is { } s && s.Trim().Length > 0;
    /// <summary>A JSON whole number as a long (parsed or built in memory from any integer type), else null.</summary>
    private static long? AsLong(JsonNode? v) =>
        v is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number && long.TryParse(jv.ToJsonString(), out var n) ? n : null;
    private static bool IsInt(JsonNode? v) => AsLong(v) is not null;

    /// <summary>A date (YYYY-MM-DD) or a timestamp that starts with one and has a T.</summary>
    public static bool Date(JsonNode? v)
    {
        if (Str(v) is not { } s || s.Length < 10) return false;
        if (!DateOnly.TryParseExact(s[..10], "yyyy-MM-dd", out _)) return false;
        return s.Length == 10 || s.Contains('T');
    }

    /// <summary>Evidence is a list of {path|url, and for a path its sha256, for a url its readDate}: something a later
    /// reader can open and tell is the same thing.</summary>
    private static void Evidence(Problems p, string where, JsonNode? items, bool required)
    {
        if (items is null && !required) return;
        if (!p.Need(items is JsonArray a && (a.Count > 0 || !required), $"{where} needs an evidence list" + (required ? " with at least one entry" : "")))
            return;
        var i = 0;
        foreach (var e in (JsonArray)items!)
        {
            var w = $"{where} evidence {++i}";
            if (!p.Need(e is JsonObject && Text(Get(e, "path")) != Text(Get(e, "url")), $"{w} names exactly one of path or url")) continue;
            if (Text(Get(e, "path")))
                p.Need(Text(Get(e, "sha256")) && Str(Get(e, "sha256"))!.Length == 64, $"{w} gives the file's sha256, so a changed file is noticed");
            else
                p.Need(Date(Get(e, "readDate")), $"{w} gives the date the page was read (readDate)");
        }
    }

    private static void CheckPatchCandidates(JsonObject doc, Problems p)
    {
        if (!p.Need(Get(doc, "pairs") is JsonArray, "pairs is a list")) return;
        var i = 0;
        foreach (var r in (JsonArray)doc["pairs"]!)
        {
            var w = $"pair {++i}";
            if (!p.Need(r is JsonObject && Get(r, "pair") is JsonArray pr && pr.Count == 2 && pr.All(Text), $"{w} names its two plugins")) continue;
            w = $"pair {Str(r!["pair"]![0])} + {Str(r["pair"]![1])}";
            var searches = Get(r, "searches") as JsonArray;
            if (p.Need(searches is { Count: > 0 }, $"{w} lists the searches it rests on"))
            {
                var j = 0;
                foreach (var s in searches!)
                {
                    var sw = $"{w} search {++j}";
                    if (p.Need(s is JsonObject && Str(Get(s, "kind")) is { } k && SearchKinds.Contains(k),
                               $"{sw} kind is nexus-catalogue, local-masters, download-archives, installer-options or other"))
                    {
                        p.Need(Date(Get(s, "date")), $"{sw} has its date");
                        p.Need(IsInt(Get(s, "unreadSources")) && AsLong(Get(s, "unreadSources")) >= 0,
                               $"{sw} gives how many sources it did not read (unreadSources, 0 when none)");
                        Evidence(p, sw, Get(s, "evidence"), required: true);
                    }
                }
            }
            var cands = Get(r, "candidates") as JsonArray;
            if (!p.Need(cands is not null, $"{w} has a candidates list (empty when none was found)")) continue;
            var c0 = 0;
            foreach (var c in cands!)
            {
                var cw = $"{w} candidate {++c0}";
                if (!p.Need(c is JsonObject && Text(Get(c, "file")) && Str(Get(c, "status")) is { } st && CandidateStatus.Contains(st),
                            $"{cw} names its file and its status: {string.Join(", ", CandidateStatus)}"))
                    continue;
                var status = Str(c!["status"])!;
                if (status == "candidate")
                    p.Need(!((JsonObject)c).ContainsKey("verification") || c["verification"] is null, $"{cw} is still a candidate, so it carries no verification");
                else
                {
                    var v = Get(c, "verification");
                    if (p.Need(v is JsonObject && Text(Get(v, "by")) && Text(Get(v, "what")) && Date(Get(v, "date")),
                               $"{cw} is {status}, so it says what check decided that, by which tool or person, and when (verification.by/what/date)"))
                        Evidence(p, cw + " verification", Get(v, "evidence"), required: true);
                }
            }
            if (cands.Count == 0)
            {
                var ab = Get(r, "absence");
                p.Need(ab is JsonObject && Get(ab, "claimable") is JsonValue cv && cv.GetValueKind() is JsonValueKind.True or JsonValueKind.False && Text(Get(ab, "why")),
                       $"{w} found no candidate, so it says whether absence may be claimed and why (absence.claimable/why)");
                if (ab is JsonObject && Get(ab, "claimable") is JsonValue tv && tv.GetValueKind() == JsonValueKind.True && searches is not null)
                    p.Need(searches.All(s => s is JsonObject && IsInt(Get(s, "unreadSources")) && AsLong(Get(s, "unreadSources")) == 0),
                           $"{w} claims absence although a search did not read every source");
            }
        }
    }

    /// <summary>Every problem with one record document, each as one sentence; an empty list means it holds.</summary>
    public static List<string> Check(JsonNode? doc)
    {
        var p = new Problems();
        if (!p.Need(doc is JsonObject, "the record is a JSON object")) return p;
        var o = (JsonObject)doc!;
        p.Need(IsInt(Get(o, "schemaVersion")) && AsLong(o["schemaVersion"]) == Schema, $"schemaVersion is {Schema}");
        if (p.Need(Str(Get(o, "kind")) == Kind, $"kind is {Kind} (this checker reads the patch-candidates record only)"))
            CheckPatchCandidates(o, p);
        return p;
    }

    /// <summary>An empty record, as SkySteward's <c>records.py new patch-candidates</c> writes it.</summary>
    public static JsonObject Template() => new()
    {
        ["schemaVersion"] = Schema,
        ["kind"] = Kind,
        ["$comment"] = $"A {Kind} record; the format is SkySteward's docs/INSTANCE-RECORDS.md (Concord: docs/steward/PATCH-SEARCH.md). This file belongs to the instance.",
        ["pairs"] = new JsonArray(),
    };

    // ─────────────────────────────────────────────────────────────────────────────────────────────
    //  Concord: one record per pair from what was searched
    // ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A file read as evidence: its path and sha256.</summary>
    private static JsonObject FileEvidence(string path) => new() { ["path"] = Path.GetFullPath(path), ["sha256"] = PatchSearch.Sha256(path) };

    private static string PairKey(string a, string b)
    {
        var x = new[] { a.Trim().ToLowerInvariant(), b.Trim().ToLowerInvariant() };
        Array.Sort(x, StringComparer.Ordinal);
        return x[0] + "|" + x[1];
    }

    /// <summary>The search kind a local hit list stands for (its <c>probe</c>): patchfind's master pairs on this PC,
    /// poolprobe's never-installed downloads, fomodprobe's installer options.</summary>
    public static string KindOfProbe(string? probe) => probe switch
    {
        "patchfind" => "local-masters",
        "poolprobe" => "download-archives",
        "fomodprobe" => "installer-options",
        _ => "other",
    };

    /// <summary>Does a local hit belong to this pair: its own <c>detail.pair</c> names the two plugins, or its header
    /// masters both, or (an installer option, which has no masters) the option's own condition names one plugin of the
    /// pair and the mod that holds the installer (<c>detail.modPlugins</c>) or the condition names the other.</summary>
    private static bool HitForPair(JsonNode hit, string a, string b)
    {
        var want = PairKey(a, b);
        var detail = Get(hit, "detail");
        if (Get(detail, "pair") is JsonArray hp && hp.Count == 2 && Str(hp[0]) is { } h0 && Str(hp[1]) is { } h1 && PairKey(h0, h1) == want)
            return true;
        static HashSet<string> Names(JsonNode? list) => (list as JsonArray ?? []).Select(m => Str(m)?.Trim().ToLowerInvariant() ?? "").Where(m => m.Length > 0).ToHashSet();
        string la = a.Trim().ToLowerInvariant(), lb = b.Trim().ToLowerInvariant();
        var masters = Names(Get(hit, "masters"));
        if (masters.Contains(la) && masters.Contains(lb)) return true;
        if (Str(Get(hit, "kind")) != "fomod-option") return false;
        // stewardmerge1221 (Grok p340 must-fix 1): fomodprobe writes no masters and no pair for an option
        var cond = Names(Get(detail, "conditions"));
        var own = Names(Get(detail, "modPlugins"));
        return cond.Contains(la) && (cond.Contains(lb) || own.Contains(lb)) || cond.Contains(lb) && own.Contains(la);
    }

    /// <summary>The pairs a pair-mode hit list was asked (<c>detail.pairsAsked</c>; an older list without it: the pairs its
    /// hits name). Null for a list that scanned the whole place (survey, pool, fomod), which stands for every pair.</summary>
    private static HashSet<string>? PairsAsked(JsonObject doc)
    {
        if (Str(Get(doc, "mode")) != "pair") return null;
        var keys = new HashSet<string>();
        foreach (var p in Get(Get(doc, "detail"), "pairsAsked") as JsonArray ?? [])
            if (p is JsonArray pa && pa.Count == 2 && Str(pa[0]) is { } x && Str(pa[1]) is { } y) keys.Add(PairKey(x, y));
        foreach (var h in (JsonArray)doc["hits"]!)
            if (Get(Get(h, "detail"), "pair") is JsonArray hp && hp.Count == 2 && Str(hp[0]) is { } x && Str(hp[1]) is { } y) keys.Add(PairKey(x, y));
        return keys;
    }

    /// <summary>
    /// Build a patch-candidates record. Each pair of every patch-search record (the newest record wins when two hold the
    /// same pair) gives a nexus-catalogue search and its hits; a WHAM discovery the pair embeds gives an "other" search
    /// (its leads are pages to read, never candidates: SkySteward's rule); each local hit list (Concord's
    /// <c>patches local|pool|fomod</c>, schema 1) gives one search per pair with the hits that name the pair.
    /// <paramref name="extraPairs"/> adds pairs no search record holds (local lists only). A candidate an earlier record
    /// (<paramref name="previous"/>) marked verified or rejected keeps that mark, so a rebuild never loses a check.
    /// </summary>
    public static JsonObject Compose(IEnumerable<string> searchRecords, IEnumerable<string> localLists, IEnumerable<(string A, string B)> extraPairs,
        JsonObject? previous, Func<DateTimeOffset>? clock = null)
    {
        var now = PatchSearch.Now(clock);
        var pairs = new List<(string A, string B)>();
        var searchesOf = new Dictionary<string, JsonArray>();
        var candsOf = new Dictionary<string, JsonArray>();
        var absenceOf = new Dictionary<string, JsonObject>();
        var catalogueOf = new Dictionary<string, (string Created, JsonObject Pair, string Path)>();

        void Ensure(string a, string b)
        {
            var key = PairKey(a, b);
            if (searchesOf.ContainsKey(key)) return;
            pairs.Add((a, b));
            searchesOf[key] = new JsonArray();
            candsOf[key] = new JsonArray();
        }

        foreach (var path in searchRecords)
        {
            var doc = JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject ?? throw new InvalidDataException($"{path} is not a JSON object");
            if (Get(doc, "pairs") is not JsonArray ps) throw new InvalidDataException($"{path} is not a patch-search record (no pairs list)");
            var created = Str(Get(doc, "createdUtc")) ?? "";
            foreach (var pr in ps)
            {
                if (Get(pr, "pair") is not JsonArray pp || pp.Count != 2 || Str(pp[0]) is not { } a || Str(pp[1]) is not { } b) continue;
                var key = PairKey(a, b);
                // the newest search of a pair stands for it (a merged record repeats older pairs unchanged)
                if (catalogueOf.TryGetValue(key, out var had) && string.CompareOrdinal(had.Created, created) > 0) continue;
                catalogueOf[key] = (created, (JsonObject)pr!, path);
            }
        }
        foreach (var (key, (created, pr, path)) in catalogueOf)
        {
            var a = Str(pr["pair"]![0])!;
            var b = Str(pr["pair"]![1])!;
            Ensure(a, b);
            var date = Date(JsonValue.Create(created)) ? created : now;
            searchesOf[key].Add(new JsonObject
            {
                ["kind"] = "nexus-catalogue",
                ["date"] = date,
                ["unreadSources"] = (Get(pr, "unreadSources") as JsonArray)?.Count ?? 1,
                ["what"] = $"Nexus page catalogue search: {(Get(pr, "searchedPages") as JsonArray)?.Count ?? 0} page(s) searched; {Str(Get(pr, "result"))}",
                ["evidence"] = new JsonArray(FileEvidence(path)),
            });
            foreach (var h in Get(pr, "hits") as JsonArray ?? [])
                if (Text(Get(h, "file")))
                    candsOf[key].Add(new JsonObject
                    {
                        ["file"] = Str(h!["file"]),
                        ["status"] = "candidate",
                        ["foundBy"] = "nexus-catalogue",
                        ["where"] = new JsonObject
                        {
                            ["pageId"] = Get(h, "pageId")?.DeepClone(), ["fileId"] = Get(h, "fileId")?.DeepClone(),
                            ["source"] = Get(h, "source")?.DeepClone(), ["contentPaths"] = Get(h, "contentPaths")?.DeepClone(),
                        },
                    });
            if (Get(pr, "absence") is JsonObject ab) absenceOf[key] = (JsonObject)ab.DeepClone();
            foreach (var d in Get(pr, "discovery") as JsonArray ?? [])
            {
                var cov = Get(Get(d, "record"), "coverage");
                var leads = (Get(Get(d, "record"), "pageIds") as JsonArray)?.Count ?? 0;
                searchesOf[key].Add(new JsonObject
                {
                    ["kind"] = "other",
                    ["date"] = Str(Get(Get(d, "record"), "createdUtc")) is { } dc && Date(JsonValue.Create(dc)) ? dc : date,
                    ["unreadSources"] = (Get(cov, "unreadSources") as JsonArray)?.Count ?? 1,
                    ["what"] = $"WHAM discovery ({Str(Get(Get(Get(d, "record"), "query"), "command"))}): {leads} page lead(s), searched through the catalogue above; "
                             + "a lead is a page to read, not a candidate",
                    ["evidence"] = new JsonArray(new JsonObject { ["path"] = Str(Get(d, "path")), ["sha256"] = Str(Get(d, "sha256")) }),
                });
            }
        }
        foreach (var (a, b) in extraPairs) Ensure(a, b);

        foreach (var list in localLists)
        {
            var doc = JsonNode.Parse(File.ReadAllBytes(list)) as JsonObject ?? throw new InvalidDataException($"{list} is not a JSON object");
            if (!(IsInt(Get(doc, "schemaVersion")) && AsLong(doc["schemaVersion"]) == 1 && Get(doc, "hits") is JsonArray))
                throw new InvalidDataException($"{list} is not a hit list (schema 1 with a hits list)");
            var probe = Str(Get(doc, "probe"));
            var kind = KindOfProbe(probe);
            var notSearched = (Get(doc, "sourcesNotSearched") as JsonArray)?.Count ?? 0;
            var complete = Get(doc, "complete") is JsonValue cv && cv.GetValueKind() == JsonValueKind.True;
            var unread = notSearched + (complete || notSearched > 0 ? 0 : 1);
            var generated = Str(Get(doc, "generatedUtc")) is { } g && Date(JsonValue.Create(g)) ? g : now;
            // a pair-mode list looked only for the pairs it was asked: it is no search of any other pair (Grok p340 must-fix 2)
            var asked = PairsAsked(doc);
            var scope = asked is not null ? "pair asked" : probe == "patchfind" ? "survey: other MO2 lists' patches that apply here" : "whole place";
            foreach (var (a, b) in pairs)
            {
                var key = PairKey(a, b);
                if (asked is not null && !asked.Contains(key)) continue;
                var mine = ((JsonArray)doc["hits"]!).Where(h => h is not null && HitForPair(h, a, b)).ToList();
                searchesOf[key].Add(new JsonObject
                {
                    ["kind"] = kind,
                    ["date"] = generated,
                    ["unreadSources"] = unread,
                    ["what"] = $"{probe ?? "local"} hit list ({Str(Get(doc, "mode")) ?? "?"}, {scope}): {mine.Count} hit(s) for this pair"
                             + (complete ? "" : "; the list says it is not complete"),
                    ["evidence"] = new JsonArray(FileEvidence(list)),
                });
                foreach (var h in mine)
                    candsOf[key].Add(new JsonObject
                    {
                        ["file"] = Str(Get(h, "file")),
                        ["status"] = "candidate",
                        ["foundBy"] = kind,
                        ["hitKind"] = Get(h, "kind")?.DeepClone(),
                        ["where"] = Get(h, "where")?.DeepClone(),
                        ["sha256"] = Get(h, "sha256")?.DeepClone(),
                    });
            }
        }

        // earlier marks carry forward: same pair, same file, same place it was found
        var marks = new Dictionary<string, JsonObject>();
        foreach (var pr in Get(previous, "pairs") as JsonArray ?? [])
            if (Get(pr, "pair") is JsonArray pp && pp.Count == 2 && Str(pp[0]) is { } a && Str(pp[1]) is { } b)
                foreach (var c in Get(pr, "candidates") as JsonArray ?? [])
                    if (Str(Get(c, "status")) is "verified" or "rejected" && Str(Get(c, "file")) is { } f)
                        marks[PairKey(a, b) + "|" + f.ToLowerInvariant() + "|" + Str(Get(c, "foundBy"))] = (JsonObject)c!;

        var outPairs = new JsonArray();
        foreach (var (a, b) in pairs)
        {
            var key = PairKey(a, b);
            var cands = new JsonArray();
            var seen = new HashSet<string>();
            foreach (var c in candsOf[key].OfType<JsonObject>())
            {
                var id = key + "|" + Str(c["file"])!.ToLowerInvariant() + "|" + Str(Get(c, "foundBy"));
                if (!seen.Add(id)) continue;
                if (marks.TryGetValue(id, out var m))
                {
                    c["status"] = Str(m["status"]);
                    c["verification"] = Get(m, "verification")?.DeepClone();
                    c["carriedFrom"] = "an earlier patch-candidates record";
                }
                cands.Add(c.DeepClone());
            }
            var searches = searchesOf[key];
            var row = new JsonObject
            {
                ["pair"] = new JsonArray(a, b),
                ["searches"] = searches.DeepClone(),
                ["candidates"] = cands,
                ["candidateMeaning"] = "a candidate is a lead: a name match, a master pair, an installer's recommendation; "
                                     + "it stays a candidate, not a fix, until a named check verifies or rejects it",
            };
            if (cands.Count == 0) row["absence"] = ComposedAbsence(searches, absenceOf.GetValueOrDefault(key));
            outPairs.Add(row);
        }
        var rec = Template();
        rec["pairs"] = outPairs;
        rec["createdUtc"] = now;
        if (previous is not null) rec["previous"] = "earlier verified and rejected marks were carried forward";
        return rec;
    }

    /// <summary>"No candidate" may be said only over searches that read every source, and only when the Nexus catalogue
    /// search itself allowed it; even then it is about the places searched.</summary>
    private static JsonObject ComposedAbsence(JsonArray searches, JsonObject? catalogue)
    {
        var unread = searches.Sum(s => AsLong(Get(s, "unreadSources")) ?? 1);
        if (searches.Count == 0)
            return new JsonObject { ["claimable"] = false, ["why"] = "no search was recorded for this pair, so nothing may be said to be absent" };
        if (unread > 0)
            return new JsonObject { ["claimable"] = false, ["why"] = $"{unread} source(s) across the searches were not read, so nothing may be said to be absent" };
        if (catalogue is null)
            return new JsonObject { ["claimable"] = false, ["why"] = "no Nexus catalogue search was recorded for this pair; only the local places were searched" };
        if (Get(catalogue, "claimable") is not JsonValue cv || cv.GetValueKind() != JsonValueKind.True)
            return new JsonObject { ["claimable"] = false, ["why"] = "the Nexus catalogue search did not allow it: " + Str(Get(catalogue, "why")) };
        var kinds = string.Join(", ", searches.Select(s => Str(Get(s, "kind"))).Distinct());
        return new JsonObject
        {
            ["claimable"] = true,
            ["why"] = $"every search ({kinds}) read every source and none found a candidate; this is about the places searched only, "
                    + "never about Nexus as a whole",
        };
    }

    /// <summary>A named check moves one candidate (pair, file, and the place it was found when the file is there twice)
    /// to verified or rejected, or back to candidate. Returns the new record and null, or null and the refusal.</summary>
    public static (JsonObject? Doc, string? Error) Mark(JsonObject record, string a, string b, string file, string? foundBy, string status,
        string? by, string? what, string? date, IReadOnlyList<string> evidence, Func<DateTimeOffset>? clock = null)
    {
        if (!CandidateStatus.Contains(status)) return (null, $"--status '{status}' is not one of {string.Join(", ", CandidateStatus)}.");
        var doc = (JsonObject)record.DeepClone();
        var key = PairKey(a, b);
        var row = (Get(doc, "pairs") as JsonArray ?? []).FirstOrDefault(r => Get(r, "pair") is JsonArray pp && pp.Count == 2
                     && Str(pp[0]) is { } x && Str(pp[1]) is { } y && PairKey(x, y) == key);
        if (row is null) return (null, $"the record has no pair {a} + {b}.");
        var matches = (Get(row, "candidates") as JsonArray ?? []).OfType<JsonObject>()
            .Where(c => string.Equals(Str(Get(c, "file")), file, StringComparison.OrdinalIgnoreCase)
                     && (foundBy is null || Str(Get(c, "foundBy")) == foundBy)).ToList();
        if (matches.Count == 0) return (null, $"pair {a} + {b} has no candidate named '{file}'" + (foundBy is null ? "." : $" found by {foundBy}."));
        if (matches.Count > 1)
            return (null, $"'{file}' was found {matches.Count} times for this pair ({string.Join(", ", matches.Select(m => Str(Get(m, "foundBy"))))}); name one with --found-by.");
        var c = matches[0];
        c["status"] = status;
        c.Remove("carriedFrom");
        if (status == "candidate") c.Remove("verification");
        else
        {
            var day = date ?? PatchSearch.Now(clock)[..10];
            var ev = new JsonArray();
            foreach (var e in evidence)
            {
                if (e.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || e.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    ev.Add(new JsonObject { ["url"] = e, ["readDate"] = day });
                else if (File.Exists(e)) ev.Add(FileEvidence(e));
                else return (null, $"--evidence '{e}' is neither a page link nor a file that exists.");
            }
            c["verification"] = new JsonObject { ["by"] = by, ["what"] = what, ["date"] = day, ["evidence"] = ev };
        }
        var problems = Check(doc);
        if (problems.Count > 0) return (null, "the marked record would not hold: " + string.Join("; ", problems) + ".");
        return (doc, null);
    }
}
