// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_patchsearch.py, tests/python/test_records.py (the patch-candidates tests) and the saved_record
// fixture of tests/python/test_wham.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: unittest to Concord's [Test] methods; the search runs Concord's catalogue in process (the
// provider and build identity name Concord; queries keep SkySteward's tool names and add ranAs); a refusal is read from the run's
// result or Concord's command line; new tests for the composed patch-candidates record, mark, the WHAM reader's
// refusals and Concord's offline switch.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).

using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.PatchSearch;
using static Concord.Tests.NexusContentsFixtures;

namespace Concord.Tests;

/// <summary>The patch-search record (lane stewardpatchsearch1221): candidates, search coverage, unread sources and when
/// absence may be said; the patch-candidates record over it. Every page is a synthetic envelope imported into a scratch
/// catalogue and every search is offline, so nothing here makes a request.</summary>
public static class StewardPatchSearchTests
{
    private sealed class Rig : IDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "concord-steward-ps-" + Guid.NewGuid().ToString("N"));
        public string Store => Path.Combine(Root, "catalogue");
        private int _n;

        public Rig() => Directory.CreateDirectory(Root);

        public NexusCatalog Open(bool mayAsk) => new(new NexusCatalogOptions { Dir = Store });

        /// <summary>Import envelopes: (mod id, name, files) pages and (mod id, file id, paths) listings.</summary>
        public void Catalog(IEnumerable<(int Mod, string Name, FileRow[] Files)> pages, IEnumerable<(int Mod, int File, string[] Paths)>? listings = null)
        {
            var dir = Path.Combine(Root, "envelopes", $"e{_n++}");
            Directory.CreateDirectory(dir);
            using var cat = Open(false);
            foreach (var (mod, name, files) in pages)
                cat.ImportFile(WritePageEnvelope(dir, mod, PageData(mod, name, files), "2026-03-05T10:00:00Z"));
            foreach (var (mod, file, paths) in listings ?? [])
                cat.ImportFile(WriteContentsEnvelope(dir, mod, file, WholeListing(Listing(mod, file, paths)), "2026-03-05T10:00:00Z"));
        }

        public static FileRow F(int id, string name, string category = "MAIN", string description = "") => new(id, name, category, 1_700_000_000, description);

        public void BothPages(FileRow[]? hubFiles = null, Dictionary<int, string[]>? listing = null)
        {
            var pages = new List<(int, string, FileRow[])> { (9101, "Alpha", [F(1, "Alpha Main")]), (9102, "Beta", [F(2, "Beta Main")]) };
            var lists = new List<(int, int, string[])> { (9101, 1, ["Alpha.esp"]), (9102, 2, ["Beta.esp"]) };
            if (hubFiles is not null)
            {
                pages.Add((9200, "Patch Hub", hubFiles));
                foreach (var (fileId, paths) in listing ?? []) lists.Add((9200, fileId, paths));
            }
            Catalog(pages, lists);
        }

        public (PatchSearchResult R, string Out, JsonObject? Doc) Search(string[]? pairs = null, string[]? hubs = null, string[]? discovery = null,
            string? known = null, string? merge = null)
        {
            var outDir = Path.Combine(Root, $"search-{_n++}");
            var r = PatchSearch.Run(new PatchSearchOptions(pairs ?? ["Alpha.esp=9101=Alpha", "Beta.esp=9102=Beta|Bta"], outDir, hubs, discovery, known, merge, Offline: true),
                Open);
            var file = Path.Combine(outDir, "patch-search.json");
            return (r, outDir, File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject : null);
        }

        public string WriteJson(string name, JsonNode doc)
        {
            var p = Path.Combine(Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, doc.ToJsonString());
            return p;
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static JsonObject Pair(JsonObject doc) => (JsonObject)doc["pairs"]![0]!;
    private static List<JsonObject> Arr(JsonNode? n) => (n as JsonArray ?? []).OfType<JsonObject>().ToList();
    private static string S(JsonNode? n) => n?.GetValue<string>() ?? "";
    private static bool B(JsonNode? n) => n!.GetValue<bool>();

    /// <summary>SkySteward's saved_record(): a portable, synthetic WHAM adapter result.</summary>
    internal static JsonObject SavedRecord() => new()
    {
        ["schemaVersion"] = 1, ["provider"] = WhamDiscoveryRecord.ProviderName, ["game"] = WhamDiscoveryRecord.Game, ["createdUtc"] = "2026-12-01T12:00:00Z",
        ["query"] = new JsonObject { ["command"] = "search-files", ["name"] = "Alpha - Beta.esp", ["maxResults"] = 1000 },
        ["tool"] = new JsonObject { ["path"] = "synthetic-wham", ["sha256"] = new string('a', 64), ["version"] = "nexus-api-tool 0.5.2" },
        ["calls"] = new JsonArray(
            new JsonObject { ["argv"] = new JsonArray("synthetic-wham", "--version"), ["stdout"] = "nexus-api-tool 0.5.2\n", ["stderr"] = "",
                             ["exitCode"] = 0, ["startedUtc"] = "2026-12-01T12:00:00Z", ["completedUtc"] = "2026-12-01T12:00:00Z" },
            new JsonObject { ["argv"] = new JsonArray("synthetic-wham", "search-files"), ["stdout"] = "{\"files\":[]}", ["stderr"] = "",
                             ["exitCode"] = 0, ["startedUtc"] = "2026-12-01T12:00:00Z", ["completedUtc"] = "2026-12-01T12:00:01Z" }),
        ["candidates"] = new JsonArray(new JsonObject { ["modId"] = 9200, ["fileId"] = 33, ["path"] = "optional/Alpha - Beta.esp", ["basis"] = "search-files",
                                                         ["sourceUrl"] = "https://www.nexusmods.com/skyrimspecialedition/mods/9200" }),
        ["pageIds"] = new JsonArray(9200), ["hitMeaning"] = WhamDiscoveryRecord.Meaning,
        ["coverage"] = new JsonObject { ["complete"] = true, ["total"] = 1, ["returned"] = 1, ["unreadSources"] = new JsonArray(), ["skipped"] = new JsonArray(),
                                        ["notCovered"] = new JsonArray("archives Nexus has not indexed are not searched") },
    };

    // ── SkySteward's test_patchsearch.py, one [Test] per test ───────────────────────────────────────────────────────────────

    [Test]
    public static void PatchSearchAFileNamedForBothModsIsACandidateWithItsSourceAndCoverage()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(30, "Alpha - Beta Patch", "OPTIONAL")], new() { [30] = ["Alpha - Beta Patch.esp"] });
        var (r, _, doc) = rig.Search(hubs: ["9200"]);
        Assert.Equal(0, r.Code, r.Line);
        var pair = Pair(doc!);
        Assert.Equal("Alpha.esp,Beta.esp", string.Join(",", ((JsonArray)pair["pair"]!).Select(S)), "pair");
        Assert.Equal("1 file(s) name both mods", S(pair["result"]), "result");
        var hit = Arr(pair["hits"])[0];
        Assert.Equal(("Alpha - Beta Patch", 9200, 30), (S(hit["file"]), hit["pageId"]!.GetValue<int>(), hit["fileId"]!.GetValue<int>()), "hit");
        Assert.Contains("/mods/9200", S(hit["source"]), "source");
        Assert.Contains("candidate", S(pair["hitMeaning"]), "meaning");
        Assert.Contains("not a verified remedy", S(pair["hitMeaning"]), "meaning");
        Assert.False(B(pair["absence"]!["claimable"]), "absence");
        Assert.Equal("9101,9102,9200", string.Join(",", Arr(pair["searchedPages"]).Select(p => p["pageId"]!.GetValue<int>()).OrderBy(x => x)), "searched");
        Assert.True(Arr(pair["searchedPages"]).All(p => S(p["state"]) is "fresh" or "stale"), "states");
        Assert.Equal("2026-03-05T10:00:00Z", S(pair["oldestCheckedAt"]), "oldest");
        Assert.Equal(0, Arr(pair["unreadSources"]).Count, "unread");
        Assert.True(((JsonArray)pair["notCovered"]!).Count > 0, "notCovered");
        foreach (var q in Arr(pair["queries"]))
        {
            Assert.False(B(q["isError"]), q.ToJsonString());
            Assert.Equal(PatchSearch.Sha256(S(q["response"])), S(q["responseSha256"]), "response sha");
            Assert.True(S(q["date"]).Length > 0 && S(q["completedUtc"]).Length > 0, "times");
        }
        Assert.Equal(PatchSearch.Provider, S(doc!["provider"]), "provider");
        Assert.True(B(doc["providerLaunch"]!["offline"]), "offline");
        Assert.True(((JsonObject)doc["build"]!["sha256"]!).All(kv => kv.Value is not null), "build sha256");
    }

    [Test]
    public static void PatchSearchTheRecordKeepsTheFieldsASpecialistReads()
    {
        // SkyWright's review reel reads this file as it is: it covers a pair only by these two tool names, and says a hit
        // by its file's name.
        using var rig = new Rig();
        rig.BothPages([Rig.F(30, "Alpha - Beta Patch", "OPTIONAL")], new() { [30] = ["Alpha - Beta Patch.esp"] });
        var (r, _, doc) = rig.Search(hubs: ["9200"], known: "Alpha.esp,Beta.esp=Alpha - Beta Patch.esp=9200");
        Assert.Equal(0, r.Code, r.Line);
        var pair = Pair(doc!);
        var tools = Arr(pair["queries"]).Select(q => S(q["tool"])).ToHashSet();
        Assert.True(tools.Contains("nexuscatalog catalog") && tools.Contains("nexuscatalog search"), "tool names: " + string.Join(",", tools));
        Assert.True(Arr(pair["queries"]).All(q => S(q["ranAs"]).StartsWith("concord catalog")), "ranAs names Concord's command");
        Assert.True(Arr(pair["hits"]).Count > 0 && Arr(pair["hits"]).All(h => S(h["file"]).Trim().Length > 0), "hit files");
        Assert.True(pair["unreadSources"] is JsonArray, "unread list");
        Assert.True(B(doc!["knownAnswer"]!["found"]), "known found");
    }

    [Test]
    public static void PatchSearchAPatchOnlyInsideAHubArchiveIsFoundByItsPath()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(31, "Hub Patch Collection", description: "FOMOD installer")],
            new() { [31] = ["patches/Alpha - Beta patch.esp", "patches/Alpha - Gamma patch.esp", "fomod/ModuleConfig.xml"] });
        var (_, _, doc) = rig.Search(hubs: ["9200"]);
        var hit = Arr(Pair(doc!)["hits"])[0];
        Assert.Equal("Hub Patch Collection", S(hit["file"]), "file");
        Assert.Equal("patches/Alpha - Beta patch.esp", string.Join("|", ((JsonArray)hit["contentPaths"]!).Select(S)), "paths");
    }

    [Test]
    public static void PatchSearchAnUnreadArchiveListingIsNamedAndAbsenceIsNotClaimable()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(32, "Hub Patch Collection")]);       // the hub's listing was never read
        var (_, _, doc) = rig.Search(hubs: ["9200"]);
        var pair = Pair(doc!);
        Assert.Equal("none found", S(pair["result"]), "result");
        var unread = Arr(pair["unreadSources"]);
        Assert.Equal(1, unread.Count, "one unread: " + pair["unreadSources"]!.ToJsonString());
        Assert.Contains("page 9200 file 32", S(unread[0]["source"]), "source");
        Assert.Contains("not been read", S(unread[0]["why"]), "why");
        Assert.False(B(pair["absence"]!["claimable"]), "absence");
        Assert.Contains("not read", S(pair["absence"]!["why"]), "absence why");
    }

    [Test]
    public static void PatchSearchAPageTheCatalogueDoesNotHoldIsAnUnreadSourceNotAnEmptyResult()
    {
        using var rig = new Rig();
        rig.Catalog([(9101, "Alpha", [Rig.F(1, "Alpha Main")])], [(9101, 1, ["Alpha.esp"])]);
        var (r, _, doc) = rig.Search();            // page 9102 was never added, and offline will not ask for it
        Assert.Equal(0, r.Code, r.Line);
        var pair = Pair(doc!);
        Assert.True(Arr(pair["unreadSources"]).Any(u => S(u["source"]) == "page 9102"), "page 9102 unread: " + pair["unreadSources"]!.ToJsonString());
        Assert.False(B(pair["absence"]!["claimable"]), "absence");
        Assert.True(Arr(pair["queries"]).Any(q => B(q["isError"])), "a failed call");
    }

    [Test]
    public static void PatchSearchAbsenceIsClaimableOnlyWhenEverySearchedListingWasRead()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(33, "Unrelated Hub File")], new() { [33] = ["Unrelated.esp"] });
        var (_, _, doc) = rig.Search(hubs: ["9200"]);
        var pair = Pair(doc!);
        Assert.Equal("none found", S(pair["result"]), "result");
        Assert.Equal(0, Arr(pair["unreadSources"]).Count, "unread");
        Assert.True(B(pair["absence"]!["claimable"]), "absence");
        Assert.Contains("searched pages only", S(pair["absence"]!["why"]), "why");
    }

    [Test]
    public static void PatchSearchAliasSpellingsAreTheCallersAndMatchingIsByWholeWords()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(34, "Alpha - Bta Patch"), Rig.F(35, "Alphabet Betamax")], new() { [34] = ["x.esp"], [35] = ["y.esp"] });
        var (_, _, doc) = rig.Search(hubs: ["9200"]);
        Assert.Equal("Alpha - Bta Patch", string.Join("|", Arr(Pair(doc!)["hits"]).Select(h => S(h["file"]))), "hits");
    }

    [Test]
    public static void PatchSearchTheKnownAnswerShowsWhetherTheSearchCanFindSuchAPatch()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(36, "Alpha - Beta Patch")], new() { [36] = ["Alpha - Beta Patch.esp"] });
        var (_, _, doc) = rig.Search(hubs: ["9200"], known: "Alpha.esp,Beta.esp=Alpha - Beta Patch.esp=9200");
        Assert.True(B(doc!["knownAnswer"]!["found"]), "found");
        Assert.Equal("9200", S(doc["knownAnswer"]!["page"]), "page");
        (_, _, doc) = rig.Search(hubs: ["9200"], known: "Alpha.esp,Beta.esp=Some Other Patch.esp=9101");
        Assert.False(B(doc!["knownAnswer"]!["found"]), "not found");
        Assert.Contains("proves nothing", S(doc["knownAnswer"]!["note"]), "note");
    }

    [Test]
    public static void PatchSearchMergeKeepsEarlierPairsUnchanged()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(37, "Alpha - Beta Patch")], new() { [37] = ["p.esp"] });
        var (_, first, doc1) = rig.Search(hubs: ["9200"]);
        var (_, _, doc2) = rig.Search(hubs: ["9200"], merge: Path.Combine(first, "patch-search.json"));
        Assert.Equal(2, Arr(doc2!["pairs"]).Count, "pairs");
        Assert.Equal(doc1!["pairs"]![0]!.ToJsonString(), doc2["pairs"]![0]!.ToJsonString(), "first pair unchanged");
        Assert.Equal(PatchSearch.Sha256(Path.Combine(first, "patch-search.json")), S(doc2["mergedFrom"]!["sha256"]), "merged sha");
    }

    [Test]
    public static void PatchSearchAnAnswerWithoutReadableCoverageIsNotKnownNeverComplete()
    {
        var rows = PatchSearch.UnreadOf("this is not JSON", "nexuscatalog search naming both");
        Assert.Equal(1, rows.Count, "one row");
        Assert.Equal("nexuscatalog search naming both", S(rows[0]["source"]), "source");
        Assert.Equal(PatchSearch.NotKnown, S(rows[0]["why"]), "why");
        var pair = PatchSearch.CuratePair(["A.esp", "B.esp"], ["{}", "{}"], "not json", new JsonArray());
        Assert.Contains("did not answer in JSON", S(pair["result"]), "result");
        Assert.False(B(pair["absence"]!["claimable"]), "absence");
        Assert.Equal(3, Arr(pair["unreadSources"]).Count, "one 'not known' row per answer that could not be read");
        Assert.True(Arr(pair["unreadSources"]).All(u => S(u["why"]) == PatchSearch.NotKnown), "all not known");
    }

    [Test]
    public static void PatchSearchBadArgumentsAndAUsedOutputFolderAreRefusedWithoutWriting()
    {
        using var rig = new Rig();
        var (r, outDir, _) = rig.Search(pairs: ["Alpha.esp=9101=Alpha"]);
        Assert.Equal(2, r.Code, "one pair");
        Assert.Contains("given twice", r.Line, "sentence");
        Assert.False(Directory.Exists(outDir), "nothing written");
        (r, outDir, _) = rig.Search(pairs: ["Alpha.esp=notanid=Alpha", "Beta.esp=9102=Beta"]);
        Assert.Equal(2, r.Code, "bad id");
        Assert.False(Directory.Exists(outDir), "nothing written");
        rig.BothPages();
        (r, outDir, _) = rig.Search();
        Assert.Equal(0, r.Code, r.Line);
        var before = File.ReadAllBytes(Path.Combine(outDir, "patch-search.json"));
        var again = PatchSearch.Run(new PatchSearchOptions(["Alpha.esp=9101=Alpha", "Beta.esp=9102=Beta"], outDir, Offline: true), rig.Open);
        Assert.Equal(2, again.Code, "used folder");
        Assert.True(before.SequenceEqual(File.ReadAllBytes(Path.Combine(outDir, "patch-search.json"))), "record untouched");
    }

    [Test]
    public static void PatchSearchSavedWhamDiscoveryAddsPagesOfflineAndKeepsProvenance()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(33, "Alpha - Beta Patch")], new() { [33] = ["Alpha - Beta.esp"] });
        var discovery = rig.WriteJson("discovery.json", SavedRecord());
        var (r, _, doc) = rig.Search(discovery: [discovery]);
        Assert.Equal(0, r.Code, r.Line);
        var pair = Pair(doc!);
        Assert.Equal("9101,9102,9200", string.Join(",", Arr(pair["searchedPages"]).Select(p => p["pageId"]!.GetValue<int>()).OrderBy(x => x)), "searched");
        Assert.Equal("Alpha - Beta Patch", string.Join("|", Arr(pair["hits"]).Select(h => S(h["file"]))), "hits");
        Assert.Equal(PatchSearch.Sha256(discovery), S(pair["discovery"]![0]!["sha256"]), "sha");
        Assert.Equal(SavedRecord().ToJsonString(), pair["discovery"]![0]!["record"]!.ToJsonString(), "record kept");
        Assert.True(Arr(pair["queries"]).All(q => !((JsonObject)q["args"]!).ContainsKey("add")), "no add offline");
        Assert.True(Arr(pair["queries"]).All(q => S(q["tool"]).StartsWith("nexuscatalog ")), "tool names");
    }

    [Test]
    public static void PatchSearchIncompleteDiscoveryBlocksAbsenceEvenWhenCatalogueIsComplete()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(33, "Unrelated")], new() { [33] = ["Unrelated.esp"] });
        var record = SavedRecord();
        record["coverage"]!["complete"] = false;
        record["coverage"]!["unreadSources"] = new JsonArray(new JsonObject { ["source"] = "search-files", ["why"] = "result was truncated" });
        var discovery = rig.WriteJson("partial.json", record);
        var (r, _, doc) = rig.Search(discovery: [discovery]);
        Assert.Equal(0, r.Code, r.Line);
        var pair = Pair(doc!);
        Assert.False(B(pair["absence"]!["claimable"]), "absence");
        Assert.Contains("incomplete", S(pair["absence"]!["why"]), "why");
        Assert.True(Arr(pair["unreadSources"]).Any(u => S(u["why"]) == "result was truncated"), "carried");
    }

    [Test]
    public static void PatchSearchDiscoveredPageMissingOfflineIsAnUnreadSource()
    {
        using var rig = new Rig();
        rig.BothPages();
        var discovery = rig.WriteJson("discovery.json", SavedRecord());
        var (_, _, doc) = rig.Search(discovery: [discovery]);
        var pair = Pair(doc!);
        Assert.False(B(pair["absence"]!["claimable"]), "absence");
        Assert.True(Arr(pair["unreadSources"]).Any(u => S(u["source"]) == "page 9200"), "page 9200 unread");
        Assert.Equal(0, Arr(pair["hits"]).Count, "a discovery lead isn't promoted to a two-mod file match");
    }

    [Test]
    public static void PatchSearchInvalidDiscoveryIsRefusedBeforeCreatingEvidence()
    {
        using var rig = new Rig();
        var bad = SavedRecord();
        bad["schemaVersion"] = 99;
        var discovery = rig.WriteJson("discovery.json", bad);
        var (r, outDir, _) = rig.Search(discovery: [discovery]);
        Assert.Equal(2, r.Code, "refused");
        Assert.Contains("discovery record", r.Line, "sentence");
        Assert.False(Directory.Exists(outDir), "nothing written");
    }

    [Test]
    public static void PatchSearchDuplicateDiscoveredPagesAreRequestedOnceAndMergeKeepsDiscovery()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(33, "Unrelated")], new() { [33] = ["Unrelated.esp"] });
        var discovery = rig.WriteJson("discovery.json", SavedRecord());
        var (_, outDir, doc) = rig.Search(hubs: ["9200"], discovery: [discovery, discovery]);
        var pair = Pair(doc!);
        Assert.Equal(1, Arr(pair["queries"]).Count(q => q["args"]!["page"]?.GetValue<string>() == "9200"), "page 9200 once");
        var (_, _, merged) = rig.Search(merge: Path.Combine(outDir, "patch-search.json"));
        Assert.Equal(pair.ToJsonString(), merged!["pairs"]![0]!.ToJsonString(), "merge keeps the pair with its discovery");
    }

    // ── SkySteward's test_records.py, the patch-candidates tests ────────────────────────────────────────────────────────────

    private static readonly JsonObject FileEv = new() { ["path"] = "evidence/report-9001.json", ["sha256"] = new string('a', 64) };

    private static JsonObject Doc(JsonArray pairs) => new() { ["schemaVersion"] = 1, ["kind"] = "patch-candidates", ["pairs"] = pairs };

    private static void Problem(JsonObject doc, string containing)
    {
        var found = PatchCandidates.Check(doc);
        Assert.True(found.Any(s => s.Contains(containing)), $"expected a problem containing '{containing}' in [{string.Join(" | ", found)}]");
    }

    [Test]
    public static void PatchCandidatesEmptyTemplateHoldsAndOtherKindsAreRefused()
    {
        Assert.Equal(0, PatchCandidates.Check(PatchCandidates.Template()).Count, "template holds");
        Problem(new JsonObject { ["schemaVersion"] = 2, ["kind"] = "patch-candidates", ["pairs"] = new JsonArray() }, "schemaVersion is 1");
        Problem(new JsonObject { ["schemaVersion"] = 1, ["kind"] = "shopping-list" }, "kind is patch-candidates");
    }

    [Test]
    public static void PatchCandidatesACandidateIsNotVerifiedWithoutANamedCheck()
    {
        JsonObject Search() => new() { ["kind"] = "nexus-catalogue", ["date"] = "2026-11-30", ["unreadSources"] = 0, ["evidence"] = new JsonArray(FileEv.DeepClone()) };
        JsonObject Cand(string status = "candidate") => new() { ["file"] = "Alpha - Beta Patch.esp", ["status"] = status };
        JsonObject PairWith(JsonObject cand) => new() { ["pair"] = new JsonArray("Alpha.esp", "Beta.esp"), ["searches"] = new JsonArray(Search()), ["candidates"] = new JsonArray(cand) };
        Assert.Equal(0, PatchCandidates.Check(Doc(new JsonArray(PairWith(Cand())))).Count, "a candidate holds");
        Problem(Doc(new JsonArray(PairWith(Cand("verified")))), "what check decided that");
        var verified = Cand("verified");
        verified["verification"] = new JsonObject { ["by"] = "SkyWright patchprobe --verify", ["what"] = "its records cover the conflicting records",
                                                    ["date"] = "2026-12-01", ["evidence"] = new JsonArray(FileEv.DeepClone()) };
        Assert.Equal(0, PatchCandidates.Check(Doc(new JsonArray(PairWith(verified)))).Count, "verified with a named check holds");
        var stillCand = Cand();
        stillCand["verification"] = new JsonObject { ["by"] = "x" };
        Problem(Doc(new JsonArray(PairWith(stillCand))), "carries no verification");
        Problem(Doc(new JsonArray(PairWith(Cand("fixes it")))), "its status");
    }

    [Test]
    public static void PatchCandidatesAbsenceCannotBeClaimedOverUnreadSources()
    {
        var unread = new JsonObject { ["kind"] = "nexus-catalogue", ["date"] = "2026-11-30", ["unreadSources"] = 3, ["evidence"] = new JsonArray(FileEv.DeepClone()) };
        var pair = new JsonObject { ["pair"] = new JsonArray("Alpha.esp", "Beta.esp"), ["searches"] = new JsonArray(unread), ["candidates"] = new JsonArray() };
        Problem(Doc(new JsonArray(pair.DeepClone())), "whether absence may be claimed");
        pair["absence"] = new JsonObject { ["claimable"] = true, ["why"] = "nothing was found" };
        Problem(Doc(new JsonArray(pair.DeepClone())), "did not read every source");
        pair["absence"] = new JsonObject { ["claimable"] = false, ["why"] = "three archive listings were not read" };
        Assert.Equal(0, PatchCandidates.Check(Doc(new JsonArray(pair.DeepClone()))).Count, "honest absence holds");
        pair["searches"] = new JsonArray();
        Problem(Doc(new JsonArray(pair.DeepClone())), "searches it rests on");
    }

    // ── new in Concord: the composed record, mark, the WHAM reader, the offline switch ─────────────────────────────

    /// <summary>A hit list in the shape of Concord's patches local | pool | fomod (schema 1).</summary>
    private static JsonObject HitList(string probe, bool complete, JsonArray hits, JsonArray? notSearched = null, string mode = "survey") => new()
    {
        ["schemaVersion"] = 1, ["probe"] = probe, ["mode"] = mode, ["complete"] = complete,
        ["generatedUtc"] = "2026-12-20T10:00:00Z", ["sourcesSearched"] = new JsonArray(), ["sourcesNotSearched"] = notSearched ?? new JsonArray(),
        ["counts"] = new JsonObject { ["judged"] = 3, ["unjudgeable"] = 0, ["hits"] = hits.Count }, ["hits"] = hits,
        ["unjudgeableItems"] = new JsonArray(), ["detail"] = new JsonObject(),
    };

    private static JsonObject LocalHit(string file, string kind, string[] masters, string[]? pair = null) => new()
    {
        ["file"] = file, ["kind"] = kind, ["where"] = new JsonObject { ["instance"] = "Other List", ["mod"] = file + " mod" },
        ["sha256"] = new string('b', 64), ["bytes"] = 10, ["hashSource"] = "file",
        ["masters"] = new JsonArray(masters.Select(m => (JsonNode)m).ToArray()),
        ["detail"] = pair is null ? new JsonObject() : new JsonObject { ["pair"] = new JsonArray(pair.Select(m => (JsonNode)m).ToArray()) },
    };

    [Test]
    public static void PatchCandidatesComposeJoinsCatalogueLocalListsAndWhamWithoutPromotingLeads()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(30, "Alpha - Beta Patch", "OPTIONAL")], new() { [30] = ["Alpha - Beta Patch.esp"] });
        var discovery = rig.WriteJson("discovery.json", SavedRecord());
        var (_, outDir, _) = rig.Search(hubs: ["9200"], discovery: [discovery]);
        var local = rig.WriteJson("state/patchfind.json", HitList("patchfind", true, new JsonArray(
            LocalHit("AlphaBeta Patch.esp", "other-list", ["Alpha.esp", "Beta.esp"], ["Beta.esp", "Alpha.esp"]),
            LocalHit("AlphaGamma.esp", "installed", ["Alpha.esp", "Gamma.esp"])), mode: "pair"));
        var pool = rig.WriteJson("state/poolprobe.json", HitList("poolprobe", false, new JsonArray(LocalHit("Pooled AB.esp", "pool-archive", ["Skyrim.esm", "Alpha.esp", "BETA.ESP"])),
            new JsonArray(new JsonObject { ["kind"] = "archive", ["path"] = "x.7z", ["why"] = "7-Zip could not open it" })));
        var doc = PatchCandidates.Compose([Path.Combine(outDir, "patch-search.json")], [local, pool], [], null);
        Assert.Equal(0, PatchCandidates.Check(doc).Count, "composed record holds: " + string.Join(" | ", PatchCandidates.Check(doc)));
        var pair = Pair(doc);
        var kinds = Arr(pair["searches"]).Select(s => S(s["kind"])).ToList();
        Assert.Equal("nexus-catalogue,other,local-masters,download-archives", string.Join(",", kinds), "searches");
        Assert.Equal(1, Arr(pair["searches"])[3]["unreadSources"]!.GetValue<int>(), "the archive 7-Zip could not open is an unread source");
        var files = Arr(pair["candidates"]).Select(c => S(c["file"]) + "@" + S(c["foundBy"])).ToList();
        Assert.Equal("Alpha - Beta Patch@nexus-catalogue,AlphaBeta Patch.esp@local-masters,Pooled AB.esp@download-archives", string.Join(",", files), "candidates");
        Assert.True(Arr(pair["candidates"]).All(c => S(c["status"]) == "candidate"), "every find starts as a candidate");
        Assert.False(files.Any(f => f.Contains("Alpha - Beta.esp")), "the WHAM lead is not a candidate");
        Assert.Contains("not a fix", S(pair["candidateMeaning"]), "wording");
    }

    [Test]
    public static void PatchCandidatesComposedAbsenceNeedsEveryPlaceReadAndTheCatalogueToAllowIt()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(33, "Unrelated Hub File")], new() { [33] = ["Unrelated.esp"] });
        var (_, outDir, _) = rig.Search(hubs: ["9200"]);
        var search = Path.Combine(outDir, "patch-search.json");
        var clean = rig.WriteJson("state/patchfind.json", HitList("patchfind", true, new JsonArray()));
        var doc = PatchCandidates.Compose([search], [clean], [], null);
        Assert.True(B(Pair(doc)["absence"]!["claimable"]), "all read, none found: " + Pair(doc)["absence"]!.ToJsonString());
        Assert.Contains("places searched only", S(Pair(doc)["absence"]!["why"]), "scope");
        var partial = rig.WriteJson("state/fomodprobe.json", HitList("fomodprobe", false, new JsonArray()));
        doc = PatchCandidates.Compose([search], [clean, partial], [], null);
        Assert.False(B(Pair(doc)["absence"]!["claimable"]), "an incomplete list without named sources still counts one unread");
        doc = PatchCandidates.Compose([], [clean], [("Alpha.esp", "Beta.esp")], null);
        Assert.False(B(Pair(doc)["absence"]!["claimable"]), "local places only");
        Assert.Contains("only your own PC was searched", S(Pair(doc)["absence"]!["why"]), "why");
        Assert.Equal(0, PatchCandidates.Check(doc).Count, "holds");
    }

    /// <summary>An installer option in the shape steward-1's FomodProbe writes: no masters, no detail.pair; the option's
    /// condition plugins and the plugins of the mod that holds the installer (detail.modPlugins, stewardmerge1221).</summary>
    private static JsonObject FomodHit(string file, string[] conditions, string[] modPlugins) => new()
    {
        ["file"] = file, ["kind"] = "fomod-option", ["where"] = new JsonObject { ["archive"] = "Alpha-1-0.7z", ["entry"] = "Patches/" + file, ["path"] = "D:/dl/Alpha-1-0.7z" },
        ["sha256"] = new string('c', 64), ["bytes"] = 10, ["hashSource"] = "archive-entry", ["masters"] = new JsonArray(),
        ["detail"] = new JsonObject
        {
            ["verdict"] = "ABSENT", ["conditions"] = new JsonArray(conditions.Select(m => (JsonNode)m).ToArray()),
            ["activeConditions"] = new JsonArray(conditions.Select(m => (JsonNode)m).ToArray()), ["mod"] = "Alpha", ["option"] = "Beta patch",
            ["step"] = "Patches", ["group"] = "Patches", ["onDiskIn"] = "", ["ambiguousEntry"] = false,
            ["modPlugins"] = new JsonArray(modPlugins.Select(m => (JsonNode)m).ToArray()),
        },
    };

    [Test]
    public static void PatchCandidatesComposeTakesAnInstallerOptionForThePairItsConditionAndModName()
    {
        // Grok p340 must-fix 1: a fomod hit carries no masters and no pair, so it was never "mine" for any pair
        using var rig = new Rig();
        rig.BothPages([Rig.F(33, "Unrelated Hub File")], new() { [33] = ["Unrelated.esp"] });
        var (_, outDir, _) = rig.Search(hubs: ["9200"]);
        var fomod = rig.WriteJson("state/fomodprobe.json", HitList("fomodprobe", true, new JsonArray(
            FomodHit("Alpha - Beta.esp", ["BETA.ESP"], ["Alpha.esp", "Alpha - Extras.esp"]),
            FomodHit("Alpha - Gamma.esp", ["Gamma.esp"], ["Alpha.esp"])), mode: "fomod"));
        var doc = PatchCandidates.Compose([Path.Combine(outDir, "patch-search.json")], [fomod], [("Alpha.esp", "Gamma.esp")], null);
        Assert.Equal(0, PatchCandidates.Check(doc).Count, "holds: " + string.Join(" | ", PatchCandidates.Check(doc)));
        var ab = Arr(doc["pairs"]).First(p => S(p!["pair"]![0]) == "Alpha.esp" && S(p!["pair"]![1]) == "Beta.esp")!;
        var files = Arr(ab["candidates"]).Select(c => S(c["file"]) + "@" + S(c["foundBy"])).ToList();
        Assert.Equal("Alpha - Beta.esp@installer-options", string.Join(",", files), "the option for this pair, not the other");
        Assert.True(ab["absence"] is null, "a candidate was found: no absence is written");
        var ag = Arr(doc["pairs"]).First(p => S(p!["pair"]![1]) == "Gamma.esp")!;
        Assert.Equal("Alpha - Gamma.esp@installer-options", string.Join(",", Arr(ag["candidates"]).Select(c => S(c["file"]) + "@" + S(c["foundBy"]))), "other pair");
        // the condition alone names one plugin and the mod is someone else's: not this pair
        var stray = rig.WriteJson("state/fomodprobe2.json", HitList("fomodprobe", true, new JsonArray(FomodHit("X - Beta.esp", ["Beta.esp"], ["X.esp"])), mode: "fomod"));
        doc = PatchCandidates.Compose([Path.Combine(outDir, "patch-search.json")], [stray], [], null);
        Assert.Equal(0, Arr(Pair(doc)["candidates"]).Count(c => S(c["foundBy"]) == "installer-options"), "stray option");
    }

    [Test]
    public static void PatchCandidatesComposeCountsAPairModeListOnlyForThePairsItWasAsked()
    {
        // Grok p340 must-fix 2: a pair-mode patches local list made for another pair is no search of this one
        using var rig = new Rig();
        rig.BothPages([Rig.F(33, "Unrelated Hub File")], new() { [33] = ["Unrelated.esp"] });
        var (_, outDir, _) = rig.Search(hubs: ["9200"]);
        var search = Path.Combine(outDir, "patch-search.json");
        var other = HitList("patchfind", true, new JsonArray(), mode: "pair");
        other["detail"] = new JsonObject { ["pairsAsked"] = new JsonArray(new JsonArray("Alpha.esp", "Gamma.esp")) };
        var otherPath = rig.WriteJson("state/patchfind-other.json", other);
        var doc = PatchCandidates.Compose([search], [otherPath], [], null);
        var kinds = Arr(Pair(doc)["searches"]).Select(s => S(s["kind"])).ToList();
        Assert.Equal("nexus-catalogue", string.Join(",", kinds), "the other pair's list is not a local-masters search here");
        doc = PatchCandidates.Compose([search], [otherPath], [("Alpha.esp", "Gamma.esp")], null);
        var ag = Arr(doc["pairs"]).First(p => S(p!["pair"]![1]) == "Gamma.esp")!;
        Assert.Equal("local-masters", string.Join(",", Arr(ag["searches"]).Select(s => S(s["kind"]))), "it is one for the pair it was asked");
        var asked = HitList("patchfind", true, new JsonArray(), mode: "pair");
        asked["detail"] = new JsonObject { ["pairsAsked"] = new JsonArray(new JsonArray("beta.esp", "ALPHA.ESP")) };
        doc = PatchCandidates.Compose([search], [rig.WriteJson("state/patchfind-ab.json", asked)], [], null);
        Assert.Equal("nexus-catalogue,local-masters", string.Join(",", Arr(Pair(doc)["searches"]).Select(s => S(s["kind"]))), "asked pair, any case/order");
        Assert.True(B(Pair(doc)["absence"]!["claimable"]), "read and found nothing for the asked pair");
    }

    [Test]
    public static void PatchCandidatesMarkNeedsANamedCheckAndRebuildsKeepTheMark()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(30, "Alpha - Beta Patch", "OPTIONAL")], new() { [30] = ["Alpha - Beta Patch.esp"] });
        var (_, outDir, _) = rig.Search(hubs: ["9200"]);
        var search = Path.Combine(outDir, "patch-search.json");
        var doc = PatchCandidates.Compose([search], [], [], null);
        var report = rig.WriteJson("evidence/records.json", new JsonObject { ["checked"] = true });
        var (none, err) = PatchCandidates.Mark(doc, "Beta.esp", "Alpha.esp", "Alpha - Beta Patch", null, "verified", null, null, null, [report]);
        Assert.Null(none, "no check named");
        Assert.Contains("verification.by/what/date", err!, "refusal says what is missing");
        var (marked, err2) = PatchCandidates.Mark(doc, "Beta.esp", "Alpha.esp", "alpha - beta patch", null, "verified", "houseCARL records diff",
            "its records cover the conflicting records", "2026-12-21", [report, "https://www.nexusmods.com/skyrimspecialedition/mods/9200"]);
        Assert.Null(err2, "marked");
        var c = Arr(Pair(marked!)["candidates"])[0];
        Assert.Equal("verified", S(c["status"]), "status");
        Assert.Equal(PatchSearch.Sha256(report), S(c["verification"]!["evidence"]![0]!["sha256"]), "file evidence hashed");
        Assert.Equal("2026-12-21", S(c["verification"]!["evidence"]![1]!["readDate"]), "page evidence dated");
        Assert.Equal("candidate", S(Arr(Pair(doc)["candidates"])[0]["status"]), "the input record is not changed");
        var rebuilt = PatchCandidates.Compose([search], [], [], marked);
        Assert.Equal("verified", S(Arr(Pair(rebuilt)["candidates"])[0]["status"]), "a rebuild keeps the mark");
        Assert.Equal(0, PatchCandidates.Check(rebuilt).Count, "holds");
        var (_, err3) = PatchCandidates.Mark(doc, "Alpha.esp", "Beta.esp", "Nope.esp", null, "rejected", "me", "x", null, [report]);
        Assert.Contains("no candidate named", err3!, "unknown file");
    }

    [Test]
    public static void PatchSearchWhamReaderRefusesRecordsThatDoNotHoldTogether()
    {
        using var rig = new Rig();
        var ok = WhamDiscoveryRecord.Read(rig.WriteJson("ok.json", SavedRecord()));
        Assert.Equal(64, S(ok["sha256"]).Length, "sha");
        void Refused(string what, Action<JsonObject> spoil, string containing)
        {
            var r = SavedRecord();
            spoil(r);
            try
            {
                WhamDiscoveryRecord.Read(rig.WriteJson(what + ".json", r));
                Assert.True(false, what + ": read although it does not hold");
            }
            catch (InvalidDataException e) { Assert.Contains(containing, e.Message, what); }
        }
        Refused("conflict", r => r["coverage"]!["complete"] = false, "conflicting coverage");
        Refused("pages", r => r["pageIds"] = new JsonArray(9201), "page ids disagree");
        Refused("source", r => r["candidates"]![0]!["sourceUrl"] = "https://example.invalid/9200", "inconsistent candidate source");
        Refused("name", r => r["query"]!["name"] = "folder/Alpha.esp", "exact filename");
        Refused("counts", r => r["coverage"]!["total"] = 2, "claims completeness");
        Refused("tool", r => r["tool"]!["sha256"] = "nothex", "execution provenance");
        Refused("bool", r => r["schemaVersion"] = true, "unsupported schema");
    }

    [Test]
    public static void PatchSearchConcordOfflineSwitchBuildsNoSourceAndSaysWhy()
    {
        using var rig = new Rig();
        rig.BothPages();
        var asked = 0;
        var before = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        Concord.Cli.Program.PatchSearchSourceOverride = () => { asked++; throw new InvalidOperationException("no source may be built offline"); };
        try
        {
            var outDir = Path.Combine(rig.Root, "cli-offline");
            using var o = new StringWriter();
            using var e = new StringWriter();
            var code = Concord.Cli.Program.RunPatchSearch(["patches", "search", "--pair", "Alpha.esp=9101=Alpha", "--pair", "Beta.esp=9102=Beta",
                "--store", rig.Store, "--out", outDir], o, e);
            Assert.Equal(0, code, e.ToString());
            Assert.Equal(0, asked, "no source was built");
            Assert.Contains(NexusPost.OfflineSentence, o.ToString(), "the offline line");
            var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(outDir, "patch-search.json")))!;
            Assert.True(B(doc["providerLaunch"]!["offline"]), "recorded as offline");
            Assert.Equal(NexusPost.OfflineSentence, S(doc["providerLaunch"]!["offlineReason"]), "and why");
            Assert.True(Arr(doc["pairs"]![0]!["queries"]).All(q => !((JsonObject)q["args"]!).ContainsKey("add")), "no add was run");
        }
        finally
        {
            Concord.Cli.Program.PatchSearchSourceOverride = null;
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", before);
        }
    }

    [Test]
    public static void PatchSearchCommandLineCandidatesBuildCheckMarkAndRefusals()
    {
        using var rig = new Rig();
        rig.BothPages([Rig.F(30, "Alpha - Beta Patch", "OPTIONAL")], new() { [30] = ["Alpha - Beta Patch.esp"] });
        var (_, outDir, _) = rig.Search(hubs: ["9200"]);
        (int Code, string Out, string Err) Run(params string[] args)
        {
            using var o = new StringWriter();
            using var e = new StringWriter();
            var code = Concord.Cli.Program.RunPatchSearch(args, o, e);
            return (code, o.ToString(), e.ToString());
        }
        var rec = Path.Combine(rig.Root, "rec", "candidates.json");
        var r = Run("patches", "candidates", "build", "--search", Path.Combine(outDir, "patch-search.json"), "--out", rec);
        Assert.Equal(0, r.Code, r.Err);
        Assert.Contains("not a fix", r.Out, "wording");
        r = Run("patches", "candidates", "check", rec);
        Assert.Equal(0, r.Code, r.Err);
        Assert.Contains("holds", r.Out, "check");
        r = Run("patches", "candidates", "build", "--search", Path.Combine(outDir, "patch-search.json"), "--out", rec);
        Assert.Equal(2, r.Code, "never overwrites");
        r = Run("patches", "candidates", "mark", rec, "--pair", "Alpha.esp", "Beta.esp", "--file", "Alpha - Beta Patch", "--status", "rejected");
        Assert.Equal(2, r.Code, "rejected needs a named check");
        Assert.Contains("--by WHO --what CHECK --evidence", r.Err, "says what");
        var marked = Path.Combine(rig.Root, "rec", "marked.json");
        r = Run("patches", "candidates", "mark", rec, "--pair", "Alpha.esp", "Beta.esp", "--file", "Alpha - Beta Patch", "--status", "rejected",
            "--by", "the user", "--what", "page says it is for an old version", "--evidence", "https://www.nexusmods.com/skyrimspecialedition/mods/9200",
            "--date", "2026-12-21", "--out", marked);
        Assert.Equal(0, r.Code, r.Err);
        r = Run("patches", "candidates", "check", marked);
        Assert.Equal(0, r.Code, r.Err);
        File.WriteAllText(Path.Combine(rig.Root, "bad.json"), "{\"schemaVersion\":1,\"kind\":\"patch-candidates\",\"pairs\":[{\"pair\":[\"A.esp\",\"B.esp\"],\"searches\":[],\"candidates\":[]}]}");
        r = Run("patches", "candidates", "check", Path.Combine(rig.Root, "bad.json"));
        Assert.Equal(2, r.Code, "a record that does not hold");
        Assert.Contains("searches it rests on", r.Err, "named");
        r = Run("patches", "search", "--pair", "A.esp=1=A", "--bogus", "x");
        Assert.Equal(2, r.Code, "unknown option");
        var before = Environment.GetEnvironmentVariable("CONCORD_WORKSPACE");
        Environment.SetEnvironmentVariable("CONCORD_WORKSPACE", Path.Combine(rig.Root, "not-a-workspace"));
        try
        {
            r = Run("patches", "search", "--pair", "A.esp=1=A", "--pair", "B.esp=2=B", "--offline", "--store", rig.Store);
            Assert.True(r.Code == 2 && r.Err.Contains("workspace"), "no --out and no workspace is refused: " + r.Err);
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_WORKSPACE", before); }
    }
}
