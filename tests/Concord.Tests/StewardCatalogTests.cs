// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/SkySteward.Tests/{NexusCatalogGuardTests,NexusCatalogPageJsonTests,EarlierSnapshotTests,
// NexusArchiveContentsFetchTests,NexusArchiveContentsWireTests}.cs at commit c27cf8c4, with the author's permission.
// Co-authored by A Piranha. Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: xunit facts as Concord's [Test] methods; the HTTP source is Concord's LiveSource; the wire
// tests run Concord's own command line (concord catalog) instead of nexuscatalog; the budget sentence names
// --max-requests.

using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using static Concord.Tests.NexusContentsFixtures;

namespace Concord.Tests;

/// <summary>SkySteward's catalogue tests (lane stewardcatalog1221): the guard's four sequences and its extra arms, the
/// json page view, an earlier build's snapshot, archive listings read from a fake Nexus (U1-U11) and found through the
/// command line (W1-W7). Nothing reaches the network.</summary>
public static class StewardCatalogTests
{
    // ── small assertions the runner's Assert does not carry ────────────────────────────────────────────────────────
    private static void Has(string needle, string hay, string what) =>
        Assert.True(hay.Contains(needle, StringComparison.Ordinal), $"{what}: '{needle}' not in '{(hay.Length > 400 ? hay[..400] + "…" : hay)}'");

    private static void HasNot(string needle, string hay, string what) =>
        Assert.False(hay.Contains(needle, StringComparison.Ordinal), $"{what}: '{needle}' is in the answer");

    private static string TempDir(string tag) => Path.Combine(Path.GetTempPath(), $"concord-steward-{tag}-" + Guid.NewGuid().ToString("N"));

    private static void Drop(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A catalogue over a fake Nexus with a settable clock, no waiting.</summary>
    private sealed class FetchRig : IDisposable
    {
        public readonly string Dir = TempDir("fetch");
        public DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        public readonly FakeNexus Fake = new();
        public readonly NexusCatalog Cat;

        public FetchRig() => Cat = new NexusCatalog(new NexusCatalogOptions
        {
            Dir = Dir, Clock = () => Now, Source = new LiveSource(new HttpClient(Fake), TimeSpan.Zero),
            Delay = (_, _) => Task.CompletedTask, Backoff = Array.Empty<TimeSpan>(),
        });

        public JsonElement Page(int modId, int maxRequests = 10)
        {
            var text = CatalogCommands.CatalogView(Cat, page: modId.ToString(), format: "json", max_requests: maxRequests).GetAwaiter().GetResult();
            Assert.True(text.TrimStart().StartsWith('{'), "page did not serve the page: " + text);
            return JsonDocument.Parse(text).RootElement.Clone();
        }

        public JsonElement Search(string terms, int modId)
        {
            var text = CatalogCommands.FileSearch(Cat, terms: terms, mods: modId.ToString(), format: "json", limit: 200);
            Assert.True(text.TrimStart().StartsWith('{'), "search refused: " + text);
            return JsonDocument.Parse(text).RootElement.Clone();
        }

        public void Serve(Dictionary<int, List<JsonObject>> listings) =>
            Fake.Contents = (_, fileId, offset) => listings.TryGetValue(fileId, out var rows)
                ? ContentsPage(rows, offset)
                : new JsonObject { ["totalCount"] = 0, ["nodesCount"] = 0, ["nodes"] = new JsonArray() };

        public void Dispose()
        {
            Cat.Dispose();
            Drop(Dir);
        }
    }

    private static JsonElement? FileRow(JsonElement page, int fileId) =>
        Items(page, "files").Cast<JsonElement?>().FirstOrDefault(f => Int(f!.Value, "fileId") == fileId);

    private static JsonElement? Summary(JsonElement holder, string reason) =>
        Items(holder, "contentsUnreadSummary").Cast<JsonElement?>().FirstOrDefault(s => Text(s!.Value, "reason") == reason);

    // ── the guard (NexusCatalogGuardTests) ──────────────────────────────────────────────────────────────────────────

    [Test]
    public static void TheCataloguesDefinitionsHold()
    {
        var saved = Console.Out;
        var captured = new StringWriter();
        Console.SetOut(captured);
        int failures;
        try { failures = NexusCatalogGuard.RunGuard([]); }
        finally { Console.SetOut(saved); }
        var text = captured.ToString();
        Assert.True(failures == 0, string.Join("\n", text.Split('\n').Where(l => l.Contains("FAIL"))));
        Has("PASS - the catalogue's definitions hold", text, "guard summary");
    }

    // ── NexusCatalogPageJsonTests ───────────────────────────────────────────────────────────────────────────────────

    [Test]
    public static void ThePageViewInJsonServesAPageWithFiles()
    {
        const int mod = 900100, file = 4001;
        using var rig = new FetchRig();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", [new FileRow(file, "Hub Patch Collection", "MAIN", 1_700_000_000)]);
        var text = CatalogCommands.CatalogView(rig.Cat, page: mod.ToString(), format: "json", max_requests: 1).GetAwaiter().GetResult();
        Assert.True(text.TrimStart().StartsWith('{'), "json page starts with {: " + text);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal(file, Int(doc.RootElement, "files", 0, "fileId"), "files[0].fileId");
    }

    // ── EarlierSnapshotTests ────────────────────────────────────────────────────────────────────────────────────────

    [Test]
    public static void ASnapshotThatCarriesRelationsStillReadsAndTheyAreNotServed()
    {
        const int mod = 900400, file = 8001;
        var dir = TempDir("earlier");
        try
        {
            var fake = new FakeNexus();
            fake.Pages[mod] = PageData(mod, "Earlier Page", [new FileRow(file, "Earlier Page", "MAIN", 1_700_000_000)]);
            ((JsonObject)fake.Pages[mod]["mod"]!)["description"] = "This mod is deprecated.";
            using (var first = new NexusCatalog(new NexusCatalogOptions
                   {
                       Dir = dir, Source = new LiveSource(new HttpClient(fake), TimeSpan.Zero),
                       Delay = (_, _) => Task.CompletedTask, Backoff = Array.Empty<TimeSpan>(),
                   }))
            {
                var fetched = first.GetPageAsync(mod, RefreshMode.Force, CancellationToken.None, 1).GetAwaiter().GetResult();
                Assert.Equal(NexusCatalog.ExtractorVersion, fetched.Snapshot!.ExtractorVersion, "extractor version");
            }

            // the stored snapshot rewritten as the earlier build would have left it
            var path = Path.Combine(dir, "pages", mod.ToString(), "snapshot.json");
            var stored = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Assert.False(stored.ContainsKey("relations"), "a fresh snapshot has no relations");
            stored["extractorVersion"] = 1;
            stored["relations"] = new JsonArray(new JsonObject
            {
                ["kind"] = "author-recommends-instead", ["phrase"] = "deprecated", ["evidence"] = "This mod is deprecated.",
                ["offset"] = 0, ["targets"] = new JsonArray(), ["unresolved"] = true, ["ambiguous"] = false, ["scope"] = "page",
            });
            File.WriteAllText(path, stored.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            using var cat = new NexusCatalog(new NexusCatalogOptions { Dir = dir });
            var snap = Assert.NotNull(cat.Peek(mod), "the earlier snapshot reads");
            Assert.Equal(1, snap.ExtractorVersion, "its extractor version");
            Assert.Equal("This mod is deprecated.", snap.DescriptionRaw, "its description");
            Assert.True(cat.Provenance(mod).State != PageState.UnsupportedSchema, "not an unsupported schema");
            Assert.Equal(0, Directory.GetFiles(Path.GetDirectoryName(path)!, "snapshot.corrupt-*.json").Length, "not moved aside as corrupt");

            var json = CatalogCommands.CatalogView(cat, page: mod.ToString(), refresh: "offline", format: "json").GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            Assert.Equal(file, Int(doc.RootElement, "files", 0, "fileId"), "files[0].fileId");
            Assert.False(doc.RootElement.TryGetProperty("relations", out _), "no relations in the json page");
            HasNot("deprecated", json, "json page");

            var text = CatalogCommands.CatalogView(cat, page: mod.ToString(), refresh: "offline").GetAwaiter().GetResult();
            HasNot("replacement", text, "text page");
            Has("not shown or interpreted", text, "text page");

            var found = CatalogCommands.FileSearch(cat, "Earlier", mods: mod.ToString(), format: "json");
            HasNot("pageRelations", found, "search");
            HasNot("deprecated", found, "search");
        }
        finally { Drop(dir); }
    }

    // ── NexusArchiveContentsFetchTests (U1-U11) ─────────────────────────────────────────────────────────────────────

    // U1 - the request a contents read sends: the observed field, game/mod/file as Int filters, offset, count 80, no key
    [Test]
    public static void AContentsReadAsksModFileContentsByGameModAndFileWithNoKey()
    {
        const int mod = 900101, file = 5001;
        using var rig = new FetchRig();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", [new FileRow(file, "Hub Patch Collection", "MAIN", 1_700_000_000)]);
        rig.Serve(new() { [file] = Listing(mod, file, ["Hub - Alpha patch.esp"]) });

        rig.Page(mod);

        var read = rig.Fake.ContentReads.FirstOrDefault();
        Assert.Equal((1704, mod, file, 0, 80), (read.GameId, read.ModId, read.FileId, read.Offset, read.Count), "the contents read");
        var contentsIndex = rig.Fake.Bodies.FindIndex(b => b.Contains("modFileContents", StringComparison.Ordinal));
        Assert.True(contentsIndex >= 0, "no request named modFileContents");
        Assert.False(rig.Fake.HeaderNames[contentsIndex].Any(h => h.Contains("apikey", StringComparison.OrdinalIgnoreCase)
                                                             || h.Equals("Authorization", StringComparison.OrdinalIgnoreCase)), "no key header");
    }

    // U2 (+U5) - a 200-entry listing in source pages of 80/80/40 is read at offsets 0, 80, 160 and held complete
    [Test]
    public static void AListingLongerThanOnePageIsReadToItsTotalWithoutTrustingNodesCount()
    {
        const int mod = 900102, file = 5101;
        using var rig = new FetchRig();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", [new FileRow(file, "Hub Patch Collection", "MAIN", 1_700_000_000)]);
        rig.Serve(new() { [file] = Listing(mod, file, Enumerable.Range(0, 200).Select(i => $"Hub - Patch {i:000}.esp")) });

        var page = rig.Page(mod);

        var row = FileRow(page, file);
        Assert.Equal("complete", row is { } r1 ? Text(r1, "contents", "state") : null, "listing state");
        Assert.Equal(200, row is { } r2 ? Int(r2, "contents", "entries") : null, "entries");
        Assert.Equal("0,80,160", string.Join(",", rig.Fake.ContentReads.Where(x => x.FileId == file).Select(x => x.Offset).OrderBy(x => x)), "offsets");
    }

    // U3 - 20 one-entry files, --max-requests 2: live first, newest first; the two oldest retired files are left unread
    [Test]
    public static void ASpentBudgetLeavesTheOldestRetiredListingsUnreadAndSaysWhatToTry()
    {
        const int mod = 900103;
        using var rig = new FetchRig();
        var files = Enumerable.Range(0, 20)
            .Select(i => new FileRow(6000 + i, $"Hub - Part {i:00}", i < 10 ? "MAIN" : "ARCHIVED", 1_700_000_000 + (i < 10 ? 100_000 : 0) + i))
            .ToList();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", files);
        rig.Serve(files.ToDictionary(f => f.FileId, f => Listing(mod, f.FileId, [$"{f.Name}.esp"])));

        var page = rig.Page(mod, maxRequests: 2);

        Assert.Equal("budget", FileRow(page, 6010) is { } a ? Text(a, "contents", "reason") : null, "6010");
        Assert.Equal("budget", FileRow(page, 6011) is { } b ? Text(b, "contents", "reason") : null, "6011");
        Assert.Equal("complete", FileRow(page, 6009) is { } c ? Text(c, "contents", "state") : null, "6009");

        var pageSummary = Summary(page, "budget");
        Assert.Equal(2, pageSummary is { } ps ? Int(ps, "count") : null, "page summary count");
        Has("max-requests", pageSummary is { } ps2 ? Text(ps2, "sentence") ?? "" : "", "page summary sentence");

        var search = rig.Search("Part 10", mod);
        var coverageSummary = At(search, "coverage") is { } cov ? Summary(cov, "budget") : null;
        Assert.Equal(2, coverageSummary is { } cs ? Int(cs, "count") : null, "coverage summary count");
        Has("max-requests", coverageSummary is { } cs2 ? Text(cs2, "sentence") ?? "" : "", "coverage summary sentence");
    }

    // U4 - a complete listing follows the page's freshness window: within a day no contents request, after it one
    [Test]
    public static void ACompleteListingIsReReadOnlyOnceItIsOlderThanTheFreshnessWindow()
    {
        const int mod = 900104, file = 7001;
        using var rig = new FetchRig();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", [new FileRow(file, "Hub Patch Collection", "MAIN", 1_700_000_000)]);
        rig.Serve(new() { [file] = Listing(mod, file, ["Hub - Alpha patch.esp"]) });

        rig.Page(mod);
        var first = rig.Fake.ContentRequests;
        rig.Now = rig.Now.AddHours(1);
        rig.Page(mod);
        var withinDay = rig.Fake.ContentRequests - first;
        rig.Now = rig.Now.AddHours(24);
        rig.Page(mod);
        var afterDay = rig.Fake.ContentRequests - first - withinDay;

        Assert.Equal((1, 0, 1), (first, withinDay, afterDay), "contents requests (first, within a day, after a day)");
    }

    // U10 - re-reads never take budget from a listing never read
    [Test]
    public static void ReReadsNeverTakeBudgetFromAListingNeverRead()
    {
        const int mod = 900110;
        using var rig = new FetchRig();
        var files = Enumerable.Range(0, 19).Select(i => new FileRow(9300 + i, $"Hub - Part {i:00}", "MAIN", 1_700_000_000 + i)).ToList();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", files);
        var listings = files.ToDictionary(f => f.FileId, f => Listing(mod, f.FileId, [$"{f.Name}.esp"]));
        rig.Serve(listings);
        rig.Page(mod);

        const int newFile = 9399;
        var withNew = files.Append(new FileRow(newFile, "Hub - Old Part", "ARCHIVED", 1_600_000_000)).ToList();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", withNew);
        listings[newFile] = Listing(mod, newFile, ["Hub - Old Part.esp"]);
        rig.Now = rig.Now.AddHours(25);

        var page = rig.Page(mod, maxRequests: 2);

        Assert.Equal("complete", FileRow(page, newFile) is { } a ? Text(a, "contents", "state") : null, "the new upload");
        Assert.Equal(20, Items(page, "files").Count(f => Text(f, "contents", "state") == "complete"), "complete listings");
    }

    // U11 - a complexity refusal is sized down from its own numbers and asked again; every listing is read once
    [Test]
    public static void AComplexityRefusalIsSizedDownFromItsOwnNumbersAndRetried()
    {
        const int mod = 900111;
        using var rig = new FetchRig();
        var files = Enumerable.Range(0, 12).Select(i => new FileRow(9500 + i, $"Hub - Part {i:00}", "MAIN", 1_700_000_000 + i)).ToList();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", files);
        rig.Serve(files.ToDictionary(f => f.FileId, f => Listing(mod, f.FileId, [$"{f.Name}.esp"])));
        rig.Fake.MaxAliases = 5;

        var page = rig.Page(mod);

        Assert.Equal(12, Items(page, "files").Count(f => Text(f, "contents", "state") == "complete"), "complete listings");
        Assert.True(rig.Fake.ContentReads.GroupBy(r => r.FileId).All(g => g.Count() == 1), "each listing read once");
    }

    // U6 - overlapping pages (150 distinct of 160) are incomplete; the next fetch re-reads and completes the listing
    [Test]
    public static void AnOverlappingReadIsIncompleteAndTheNextFetchReReadsIt()
    {
        const int mod = 900106, file = 8001;
        using var rig = new FetchRig();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", [new FileRow(file, "Hub Patch Collection", "MAIN", 1_700_000_000)]);
        var rows = Listing(mod, file, Enumerable.Range(0, 160).Select(i => $"Hub - Patch {i:000}.esp"));
        var overlapped = rows.Take(80).Concat(rows.Skip(70).Take(80)).ToList();   // page 2 repeats ids 70..79
        rig.Fake.Contents = (_, _, offset) => ContentsPage(overlapped, offset, totalOverride: 160);

        var first = rig.Page(mod);
        var row1 = FileRow(first, file);
        Assert.Equal("incomplete", row1 is { } a ? Text(a, "contents", "reason") : null, "first read");
        var sentence = row1 is { } a2 ? Text(a2, "contents", "sentence") ?? "" : "";
        Has("150", sentence, "sentence");
        Has("160", sentence, "sentence");

        rig.Serve(new() { [file] = rows });
        var before = rig.Fake.ContentRequests;
        var second = rig.Page(mod);
        Assert.True(rig.Fake.ContentRequests > before, "the second fetch did not re-read the incomplete listing");
        Assert.Equal(160, FileRow(second, file) is { } b ? Int(b, "contents", "entries") : null, "entries after the re-read");
    }

    // U7 - a schema error on the contents query is stated as unread, never as "no match"
    [Test]
    public static void ASchemaErrorOnTheContentsQueryIsStatedAsUnreadNeverAsNoMatch()
    {
        const int mod = 900107, file = 9001;
        using var rig = new FetchRig();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", [new FileRow(file, "Hub Patch Collection", "MAIN", 1_700_000_000)]);
        rig.Fake.ContentsRaw = _ => """{"errors":[{"message":"Cannot query field \"modFileContents\" on type \"Query\".","extensions":{"code":"GRAPHQL_VALIDATION_FAILED"}}]}""";

        var page = rig.Page(mod);
        var row = FileRow(page, file);
        Assert.Equal("route-error", row is { } a ? Text(a, "contents", "reason") : null, "reason");
        var sentence = row is { } a2 ? Text(a2, "contents", "sentence") ?? "" : "";
        Has("could not be read", sentence, "sentence");
        Has("Cannot query field", sentence, "sentence");

        var search = rig.Search("Alpha", mod);
        var unread = Items(search, "coverage", "contentsUnread").Cast<JsonElement?>().FirstOrDefault(u => Int(u!.Value, "fileId") == file);
        Assert.Equal("route-error", unread is { } u1 ? Text(u1, "reason") : null, "search coverage");
    }

    // U8 - an answer without nodes is a shape this build does not read, never an empty archive
    [Test]
    public static void AContentsAnswerWithoutNodesIsAShapeRefusal()
    {
        const int mod = 900108, file = 9101;
        using var rig = new FetchRig();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", [new FileRow(file, "Hub Patch Collection", "MAIN", 1_700_000_000)]);
        rig.Fake.Contents = (_, _, _) => new JsonObject { ["totalCount"] = 3 };

        var row = FileRow(rig.Page(mod), file);
        Assert.Equal("shape", row is { } a ? Text(a, "contents", "reason") : null, "reason");
        Has("could not be read", row is { } a2 ? Text(a2, "contents", "sentence") ?? "" : "", "sentence");
    }

    // U9 - totalCount 0 for a listed file is "no listing", not an archive with nothing in it
    [Test]
    public static void AZeroTotalForAListedFileIsNoListingNotAnEmptyArchive()
    {
        const int mod = 900109, file = 9201;
        using var rig = new FetchRig();
        rig.Fake.Pages[mod] = PageData(mod, "Hub Patch Collection", [new FileRow(file, "Hub Patch Collection", "MAIN", 1_700_000_000)]);
        rig.Serve(new());

        var row = FileRow(rig.Page(mod), file);
        Assert.Equal("no-listing", row is { } a ? Text(a, "contents", "reason") : null, "reason");
        Has("could not be read", row is { } a2 ? Text(a2, "contents", "sentence") ?? "" : "", "sentence");
    }

    // ── NexusArchiveContentsWireTests (W1-W7), through concord catalog ──────────────────────────────────────────────

    private const string PageReadAt = "2026-03-05T10:00:00Z";

    /// <summary>One empty store; pages come from synthetic envelopes through concord catalog import, so no source exists.</summary>
    private sealed class WireRig : IDisposable
    {
        public readonly string Root = TempDir("wire");
        public string Store => Path.Combine(Root, "catalog");
        public string Envelopes { get; }

        public WireRig()
        {
            Envelopes = Path.Combine(Root, "envelopes");
            Directory.CreateDirectory(Envelopes);
        }

        public (int Exit, string Out, string Err) Run(params string[] args)
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var exit = Concord.Cli.Program.RunCatalog(["--store", Store, .. args], stdout, stderr);
            return (exit, stdout.ToString(), stderr.ToString());
        }

        public JsonElement Import(params string[] paths) =>
            JsonDocument.Parse(Run(["import", .. paths, "--format", "json"]).Out).RootElement.Clone();

        public JsonElement Search(string terms, int modId) =>
            JsonDocument.Parse(Run("search", terms, "--mods", modId.ToString(), "--format", "json", "--limit", "200").Out).RootElement.Clone();

        public string Hub(int modId, int fileId) => WritePageEnvelope(Envelopes, modId,
            PageData(modId, "Hub Patch Collection", [new FileRow(fileId, "Hub Patch Collection", "MAIN", 1_700_000_000, "FOMOD installer")]),
            PageReadAt);

        public string Contents(int modId, int fileId, IEnumerable<string> paths, string readAt = PageReadAt, int? total = null)
            => WriteContentsEnvelope(Envelopes, modId, fileId, WholeListing(Listing(modId, fileId, paths), total), readAt);

        public void Dispose() => Drop(Root);
    }

    private static IEnumerable<JsonElement> ContentsMatches(JsonElement hit) => Items(hit, "matches").Where(m => Text(m, "field") == "contents");

    private static JsonElement? Unread(JsonElement search, int fileId) =>
        Items(search, "coverage", "contentsUnread").Cast<JsonElement?>().FirstOrDefault(u => Int(u!.Value, "fileId") == fileId);

    // W1 - a patch that exists only inside a hub's archive is found by its archived path
    [Test]
    public static void APatchThatExistsOnlyInsideAHubArchiveIsFound()
    {
        const int mod = 900201, file = 5201;
        using var rig = new WireRig();
        rig.Import(rig.Hub(mod, file), rig.Contents(mod, file, ["Hub - Alpha patch.esp", "Hub - Beta patch.esp", "fomod/ModuleConfig.xml"]));
        var s = rig.Search("Alpha, Hub", mod);
        var paths = Items(s, "hits").SelectMany(ContentsMatches).Select(m => Text(m, "contentPath")).ToList();
        Assert.True(paths.Contains("Hub - Alpha patch.esp"), "the archived path matched: " + string.Join(", ", paths));
    }

    // W2 - a page held without its listing: the search says the listing is unread
    [Test]
    public static void AFileWhoseListingWasNeverReadIsReportedUnread()
    {
        const int mod = 900202, file = 5202;
        using var rig = new WireRig();
        rig.Import(rig.Hub(mod, file));
        Assert.Equal("not-read-yet", Unread(rig.Search("Alpha", mod), file) is { } u ? Text(u, "reason") : null, "unread reason");
    }

    // W3 - a listing with totalCount 0 is "no listing"
    [Test]
    public static void AZeroListingIsReportedAsNoListingNotAsSearched()
    {
        const int mod = 900203, file = 5203;
        using var rig = new WireRig();
        rig.Import(rig.Hub(mod, file), rig.Contents(mod, file, Array.Empty<string>()));
        var u = Unread(rig.Search("Alpha", mod), file);
        Assert.Equal("no-listing", u is { } a ? Text(a, "reason") : null, "unread reason");
        Has("could not be read", u is { } b ? Text(b, "sentence") ?? "" : "", "sentence");
    }

    // W4 - 79 distinct entries of a stated 80 are refused at import by name; the file stays unread
    [Test]
    public static void AnIncompleteListingIsRefusedAtImportAndTheFileStaysUnread()
    {
        const int mod = 900204, file = 5204;
        using var rig = new WireRig();
        var paths = Enumerable.Range(0, 79).Select(i => $"Hub - Patch {i:00}.esp").Append("Hub - Alpha patch.esp").ToList();
        var rows = Listing(mod, file, paths);
        rows[79] = Node(mod, file, rows[0]["id"]!.GetValue<string>(), "Hub - Alpha patch.esp");   // a duplicate id
        var contents = WriteContentsEnvelope(rig.Envelopes, mod, file, WholeListing(rows, 80), PageReadAt);

        var imported = rig.Import(rig.Hub(mod, file), contents);

        var refusal = Items(imported, "results").Cast<JsonElement?>().FirstOrDefault(r => Text(r!.Value, "path") == contents);
        Assert.Equal("refused", refusal is { } a ? Text(a, "outcome") : null, "outcome");
        var reason = refusal is { } b ? Text(b, "reason") ?? "" : "";
        Has("79", reason, "reason");
        Has("80", reason, "reason");

        var s = rig.Search("Alpha", mod);
        Assert.Equal(0, Int(s, "total"), "hits");
        Assert.True(Unread(s, file) is not null, "the file is reported unread");
    }

    // W5 - a hit through the listing carries the listing's own read date
    [Test]
    public static void AContentsHitCarriesTheListingsOwnReadDate()
    {
        const int mod = 900205, file = 5205;
        using var rig = new WireRig();
        rig.Import(rig.Hub(mod, file), rig.Contents(mod, file, ["Hub - Alpha patch.esp"], readAt: "2026-03-04T05:06:07Z"));
        var hit = Items(rig.Search("Alpha", mod), "hits").Cast<JsonElement?>().FirstOrDefault();
        Assert.Equal("2026-03-04", hit is { } h ? Text(h, "contents", "readDate") : null, "the listing's read date");
    }

    // W6 - terms must meet in one path, not across two
    [Test]
    public static void TermsMustMeetInOnePathNotAcrossTwo()
    {
        const int mod = 900206, file = 5206;
        using var rig = new WireRig();
        rig.Import(rig.Hub(mod, file), rig.Contents(mod, file, ["Hub - Alpha patch.esp", "Hub - Beta patch.esp"]));
        Assert.Equal(1, Int(rig.Search("Alpha", mod), "total"), "Alpha");
        Assert.Equal(0, Int(rig.Search("Alpha, Beta", mod), "total"), "Alpha AND Beta");
    }

    // W7 - paths are matched by whole words only
    [Test]
    public static void APathIsMatchedByWholeWordsOnly()
    {
        const int mod = 900207, file = 5207;
        using var rig = new WireRig();
        rig.Import(rig.Hub(mod, file), rig.Contents(mod, file, ["Hub - Greater Alpha patch.esp"]));
        Assert.Equal(1, Int(rig.Search("Greater Alpha", mod), "total"), "whole words");
        Assert.Equal(0, Int(rig.Search("reater Alpha", mod), "total"), "a fragment");
    }
}
