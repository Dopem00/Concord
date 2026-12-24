// Part of Concord. Tests of the two Nexus lookups ported from WHAM nexus-api-tool by Cecell
// (https://github.com/cecell/wham-nexus-api-tool, GPL-3.0; Steward/Wham/NexusLookup.cs). GPL-3.0-only; see LICENSE.

using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.Wham;
using McpAnnotations = Concord.Cli.McpAnnotations;
using McpServer = Concord.Cli.McpServer;
using CliProgram = Concord.Cli.Program;
using W = Concord.Core.Steward.Wham.Wham;

namespace Concord.Tests;

/// <summary>Lane wham021 (0.2.0): Concord's own Nexus lookups (WHAM's search-files and dependents, keyless GraphQL), on
/// Nexus's answers recorded by the live proof of 22 Dec 2026 (Fixtures\nexus-lookup) and on synthetic replies; no
/// network, no WHAM program, no API key.</summary>
public static class NexusLookupTests
{
    /// <summary>Plays recorded replies in order and keeps what each request sent; Requests counts every POST.</summary>
    private sealed class Replay
    {
        private readonly Queue<(JsonObject? Variables, int? Status, string Body)> replies = new();
        public readonly List<(string Query, JsonObject Variables)> Sent = [];
        public readonly List<TimeSpan> Waits = [];
        public Action<int>? After;

        public static Replay Fixture(string name)
        {
            var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures.Dir, "nexus-lookup", name)))!;
            var r = new Replay();
            foreach (var x in doc["replies"]!.AsArray())
                r.replies.Enqueue(((JsonObject)x!["variables"]!.DeepClone(), x["status"]!.GetValue<int>(), x["body"]!.GetValue<string>()));
            return r;
        }

        public Replay Add(int? status, string body, JsonObject? expect = null)
        {
            replies.Enqueue((expect, status, body));
            return this;
        }

        public int Left => replies.Count;

        public Task<NexusReply> Post(string query, JsonObject variables, CancellationToken ct)
        {
            Sent.Add((query, variables));
            var (expect, status, body) = replies.Dequeue();
            if (expect != null && !JsonNode.DeepEquals(expect, variables))
                throw new AssertException($"request {Sent.Count} sent {variables.ToJsonString()}, the recording has {expect.ToJsonString()}");
            After?.Invoke(Sent.Count);
            return Task.FromResult(status == null
                ? new NexusReply(null, null, null, "", SourceFailureKind.Timeout, "Nexus did not answer in time.", TimeSpan.Zero)
                : new NexusReply(status, status == 200 ? "OK" : "Error", status == 429 ? TimeSpan.FromSeconds(5) : null, body, null, null, TimeSpan.Zero));
        }

        public Task Delay(TimeSpan t, CancellationToken ct)
        {
            Waits.Add(t);
            return Task.CompletedTask;
        }
    }

    private static JsonObject Run(JsonObject query, Replay r) =>
        Offline(false, () => NexusLookup.Discover(query, r.Post, r.Delay));

    private static T Offline<T>(bool on, Func<T> body)
    {
        var before = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", on ? "1" : null);
        try { return body(); }
        finally { Environment.SetEnvironmentVariable("CONCORD_OFFLINE", before); }
    }

    private static bool Complete(JsonObject d) => d["coverage"]!["complete"]!.GetValue<bool>();
    private static string Unread(JsonObject d) => string.Join(" | ", d["coverage"]!["unreadSources"]!.AsArray().Select(u => u!["why"]!.GetValue<string>()));
    private static List<long> Pages(JsonObject d) => d["pageIds"]!.AsArray().Select(n => n!.GetValue<long>()).ToList();

    private static string Files(long total, params (long Mod, long File, string Path)[] rows) =>
        new JsonObject { ["data"] = new JsonObject { ["modFileContents"] = new JsonObject
        {
            ["totalCount"] = total,
            ["nodes"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject { ["modId"] = r.Mod, ["fileId"] = r.File, ["filePath"] = r.Path, ["fileSize"] = "42" }).ToArray()),
        } } }.ToJsonString();

    private static string Deps(long total, string name, params (long Mod, long Game, string Name)[] rows) =>
        new JsonObject { ["data"] = new JsonObject { ["legacyModsByDomain"] = new JsonObject { ["nodes"] = new JsonArray(new JsonObject
        {
            ["name"] = name,
            ["modRequirements"] = new JsonObject { ["modsRequiringThisMod"] = new JsonObject
            {
                ["totalCount"] = total,
                ["nodes"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject { ["modId"] = r.Mod.ToString(), ["modName"] = r.Name, ["gameId"] = r.Game.ToString(), ["notes"] = null }).ToArray()),
            } },
        }) } } }.ToJsonString();

    // ---- Nexus's recorded answers (the live proof, 22 Dec 2026)

    [Test]
    public static void FindFileAsksWhamsQueriesAndKeepsTheExactName()
    {
        // (a) of the live proof: the requests are the recording's word for word (WHAM's filter: game 1704, mod ids 1-999999,
        // fileNameWildcard), the count first (c=1), then pages of 80, 3 s apart; Northern Roads Patch Collection is found
        var r = Replay.Fixture("northern-roads-find-file.json");
        var doc = Run(W.SearchFilesQuery("Northern Roads - JKs Windhelm Outskirts patch.esp"), r);
        Assert.Equal(0, r.Left, "every recorded reply was asked for, and no more");
        Assert.Equal(13, r.Sent.Count, "1 count + 12 pages of 80");
        Assert.Equal(NexusLookup.FilesQuery, r.Sent[0].Query, "WHAM's modFileContents query");
        var f = r.Sent[0].Variables["f"]!;
        Assert.Equal("WILDCARD", f["fileNameWildcard"]![0]!["op"]!.GetValue<string>(), "WHAM's name filter");
        Assert.Equal(1704, f["gameId"]![0]!["value"]!.GetValue<int>(), "Skyrim Special Edition");
        Assert.Equal(1, r.Sent[0].Variables["c"]!.GetValue<int>(), "the count asks for one row");
        Assert.Equal(80, r.Sent[1].Variables["c"]!.GetValue<int>(), "pages of 80");
        Assert.True(r.Waits.Count == 12 && r.Waits.All(w => w > TimeSpan.FromSeconds(2.5) && w <= NexusLookup.Gap), "3 s between requests");
        Assert.True(Pages(doc).Contains(77386), "Northern Roads Patch Collection (Nexus 77386)");
        Assert.Equal(9, Pages(doc).Count, "nine pages hold the exact name");
        Assert.Equal(80, doc["candidates"]!.AsArray().Count, "80 archives with the exact name");
        Assert.True(doc["candidates"]!.AsArray().All(c => c!["path"]!.GetValue<string>().EndsWith("Northern Roads - JKs Windhelm Outskirts patch.esp", StringComparison.OrdinalIgnoreCase)), "only exact names");
        Assert.Equal(845, doc["coverage"]!["otherNames"]!.GetValue<long>(), "the index's longer names: counted, left out");
        Assert.True(Complete(doc), "all 925 index rows were read: complete, " + Unread(doc));
        Assert.Equal(NexusLookup.Provider, doc["provider"]!.GetValue<string>(), "the record names Concord");
        Assert.Contains("Cecell", doc["tool"]!["method"]!.GetValue<string>(), "and WHAM's method");
        Assert.False(doc["tool"]!.AsObject().ContainsKey("sha256"), "no program identity: no program ran");
        var path = Path.Combine(Directory.CreateTempSubdirectory("concord-lookup-").FullName, "a.json");
        W.WriteNew(path, doc);
        Assert.True(W.ReadDiscovery(path).Record["coverage"]!["complete"]!.GetValue<bool>(), "the saved record reads back complete");
    }

    [Test]
    public static void FindFileOfASecondNameAndDependentsOfSkyUi()
    {
        // (b) and (c) of the live proof
        var smim = Run(W.SearchFilesQuery("SMIM-SE-Merged-All.esp"), Replay.Fixture("smim-find-file.json"));
        Assert.True(Complete(smim) && Pages(smim).Contains(659), "SMIM's own page (659) holds SMIM-SE-Merged-All.esp");
        var r = Replay.Fixture("skyui-dependents-50.json");
        var doc = Run(W.DependentsQuery(12604, 50, 1), r);
        Assert.Equal(1, r.Sent.Count, "one request of 50");
        Assert.Equal(NexusLookup.DependentsGraphQl, r.Sent[0].Query, "WHAM's modsRequiringThisMod query");
        Assert.Equal("skyrimspecialedition", r.Sent[0].Variables["ids"]![0]!["gameDomain"]!.GetValue<string>(), "by domain, as WHAM asks");
        Assert.Equal("SkyUI", doc["requiredMod"]!["name"]!.GetValue<string>(), "the mod's name");
        Assert.Equal(50, doc["candidates"]!.AsArray().Count, "the first 50");
        Assert.True(doc["coverage"]!["total"]!.GetValue<long>() > 2000, "Nexus's total");
        Assert.False(Complete(doc), "50 of thousands is not complete");
        Assert.Contains("reached --max-pages", Unread(doc), "and says why");
        Assert.True(doc["candidates"]!.AsArray().All(c => c!["requiresModId"]!.GetValue<long>() == 12604 && c["name"] is not null), "each with its identity");
    }

    // ---- synthetic replies: paging, other games, retries, failures

    [Test]
    public static void DependentsArePagedBy50AndOtherGamesAreLeftOut()
    {
        var rows = Enumerable.Range(1, 50).Select(i => ((long)(9000 + i), 1704L, $"Page {i}")).ToArray();
        var r = new Replay().Add(200, Deps(52, "Alpha", rows)).Add(200, Deps(52, "Alpha", (9100, 1704, "Page 51"), (9101, 110, "Oldrim page")));
        var doc = Run(W.DependentsQuery(9001, 200, 5), r);
        Assert.Equal(2, r.Sent.Count, "50, then the last 2");
        Assert.Equal(50L, r.Sent[1].Variables["offset"]!.GetValue<long>(), "the second request starts at 50");
        Assert.Equal(51, doc["candidates"]!.AsArray().Count, "51 Skyrim SE pages");
        Assert.Equal(110, doc["coverage"]!["skipped"]![0]!["gameId"]!.GetValue<long>(), "the other game's page is skipped, by name");
        Assert.True(Complete(doc), Unread(doc));
    }

    [Test]
    public static void EmptyAnswersAreCompleteAndAMissingModIsNot()
    {
        var none = Run(W.SearchFilesQuery("Nothing Here.esp"), new Replay().Add(200, Files(0)));
        Assert.True(Complete(none) && Pages(none).Count == 0, "no archive holds it: a complete empty answer");
        var nodeps = Run(W.DependentsQuery(9001), new Replay().Add(200, Deps(0, "Alpha")));
        Assert.True(Complete(nodeps), "no page declares it: complete");
        var missing = Run(W.DependentsQuery(9001), new Replay().Add(200, "{\"data\":{\"legacyModsByDomain\":{\"nodes\":[]}}}"));
        Assert.False(Complete(missing), "a missing mod is not an empty answer");
        Assert.Contains("has no mod 9001", Unread(missing), "said");
    }

    [Test]
    public static void RetriesFollowTheCatalogueRulesAndFailuresAreNotNoMatches()
    {
        // a 429 with Retry-After is asked again after that wait; three 5xx stop with the reason; a GraphQL error is not retried
        var r = new Replay().Add(429, "").Add(200, Files(1, (9200, 33, "Alpha - Beta.esp"))).Add(200, Files(1, (9200, 33, "Alpha - Beta.esp")));
        var doc = Run(W.SearchFilesQuery("Alpha - Beta.esp"), r);
        Assert.True(Complete(doc), Unread(doc));
        Assert.True(r.Waits.Contains(TimeSpan.FromSeconds(5)), "Nexus's Retry-After was kept");
        Assert.Equal(3, doc["calls"]!.AsArray().Count, "every attempt is in the evidence");
        Assert.Equal(429, doc["calls"]![0]!["status"]!.GetValue<int>(), "the 429 too");
        var down = Run(W.SearchFilesQuery("Alpha - Beta.esp"), new Replay().Add(502, "").Add(503, "").Add(500, ""));
        Assert.False(Complete(down), "three 5xx: not complete");
        Assert.True(down["candidates"]!.AsArray().Count == 0 && Unread(down).Contains("did not answer"), "and not a no-match");
        var err = new Replay().Add(200, "{\"errors\":[{\"message\":\"Query complexity too high\"}]}");
        var bad = Run(W.DependentsQuery(9001), err);
        Assert.Equal(1, err.Sent.Count, "a GraphQL error is not asked again");
        Assert.Contains("complexity", Unread(bad), "its message is kept");
        var timeout = Run(W.DependentsQuery(9001), new Replay().Add(null, "").Add(200, Deps(0, "Alpha")));
        Assert.True(Complete(timeout), "a timeout is asked again");
    }

    [Test]
    public static void TruncatedAndRangeSplitSearchesFollowWham()
    {
        // over 10,000 index rows the mod-id range is split in halves (WHAM); --max-results stops reading and says so
        var r = new Replay().Add(200, Files(12000)).Add(200, Files(6000)).Add(200, Files(6000))
            .Add(200, Files(6000, (100, 1, "X.esp"), (101, 2, "X.esp")));
        var doc = Run(W.SearchFilesQuery("X.esp", 2), r);
        Assert.Equal(500000L, r.Sent[1].Variables["f"]!["modId"]![1]!["value"]!.GetValue<long>(), "the lower half first");
        Assert.Equal(500001L, r.Sent[2].Variables["f"]!["modId"]![0]!["value"]!.GetValue<long>(), "then the upper half");
        Assert.Equal(2, doc["candidates"]!.AsArray().Count, "stopped at --max-results");
        Assert.False(Complete(doc), "not complete");
        Assert.Contains("truncated", Unread(doc), "says why");
    }

    [Test]
    public static void OfflineAsksNothingAndASwitchMidRunStops()
    {
        var never = new Replay();
        try
        {
            Offline(true, () => NexusLookup.Discover(W.SearchFilesQuery("A.esp"), never.Post, never.Delay));
            throw new AssertException("a lookup ran offline");
        }
        catch (WhamRefusal e) { Assert.Contains("Nexus was not asked", e.Message, "refused before any request"); }
        Assert.Equal(0, never.Sent.Count, "nothing sent");
        var rows = Enumerable.Range(1, 50).Select(i => ((long)(9000 + i), 1704L, $"Page {i}")).ToArray();
        var r = new Replay().Add(200, Deps(60, "Alpha", rows)).Add(200, Deps(60, "Alpha"));
        r.After = n => { if (n == 1) Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1"); };
        var doc = Run(W.DependentsQuery(9001), r);
        Assert.Equal(1, r.Sent.Count, "the second request was not sent");
        Assert.Equal(50, doc["candidates"]!.AsArray().Count, "the first page is kept");
        Assert.Contains("went offline", Unread(doc), "and the reason");
    }

    // ---- the command line: native by default, saved answers offline, the plainer names

    private sealed class Ws : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-lookup-ws-").FullName;
        public string Path => System.IO.Path.Combine(Root, "ws");
        public string Saved => System.IO.Path.Combine(Path, "decisions", "patch-search", "wham");

        public Ws()
        {
            var mo2 = System.IO.Path.Combine(Root, "mo2");
            Directory.CreateDirectory(System.IO.Path.Combine(mo2, "game", "Data"));
            Directory.CreateDirectory(System.IO.Path.Combine(mo2, "profiles", "Test"));
            File.WriteAllText(System.IO.Path.Combine(mo2, "ModOrganizer.ini"), $"[General]\ngamePath={System.IO.Path.Combine(mo2, "game").Replace('\\', '/')}\nselected_profile=Test\n");
            File.WriteAllText(System.IO.Path.Combine(mo2, "profiles", "Test", "modlist.txt"), "");
            File.WriteAllText(System.IO.Path.Combine(mo2, "profiles", "Test", "plugins.txt"), "");
            Concord.Core.Work.Workspace.Init(new Concord.Core.Mo2.Instance(mo2), "Test", Path);
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static (int Exit, string Out, string Err) Cli(Replay? r, bool offline, Func<TextWriter, TextWriter, int> run)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var before = (CliProgram.LookupPostOverride, CliProgram.LookupDelayOverride, CliProgram.WhamExecuteOverride);
        CliProgram.LookupPostOverride = r != null ? r.Post : (_, _, _) => throw new AssertException("Nexus was asked");
        CliProgram.LookupDelayOverride = r != null ? r.Delay : (_, _) => Task.CompletedTask;
        CliProgram.WhamExecuteOverride = (_, _, _) => throw new AssertException("WHAM's program was started");
        try { return Offline(offline, () => (run(o, e), o.ToString(), e.ToString())); }
        finally { (CliProgram.LookupPostOverride, CliProgram.LookupDelayOverride, CliProgram.WhamExecuteOverride) = before; }
    }

    [Test]
    public static void PatchesWhamAsksNexusItselfAndSavesTheSameRecord()
    {
        using var ws = new Ws();
        var r = new Replay().Add(200, Files(1, (9200, 33, "optional/Alpha - Beta.esp"))).Add(200, Files(1, (9200, 33, "optional/Alpha - Beta.esp")));
        var (exit, text, err) = Cli(r, false, (o, e) => CliProgram.RunWham(["search-files", "--name", "Alpha - Beta.esp", "--workspace", ws.Path, "--format", "json"], o, e));
        Assert.Equal(0, exit, err + text);
        var j = JsonNode.Parse(text)!;
        Assert.Equal("nexus", j["source"]!.GetValue<string>(), "asked now");
        Assert.Equal(NexusLookup.Provider, j["provider"]!.GetValue<string>(), "by Concord");
        Assert.Equal(9200, j["candidates"]![0]!["modId"]!.GetValue<int>(), "the candidate with its page");
        Assert.Equal("https://www.nexusmods.com/skyrimspecialedition/mods/9200", j["candidates"]![0]!["sourceUrl"]!.GetValue<string>(), "and its link");
        Assert.True(j["notCovered"]!.AsArray().Count > 0 && j["question"]!.GetValue<string>().Contains("Alpha - Beta.esp"), "the question and what was not covered");
        Assert.Equal(1, Directory.GetFiles(ws.Saved).Length, "one record in decisions\\patch-search\\wham");
        // patch search's reader (PatchCandidates, PatchSearch --discovery) takes the native record as it took WHAM's
        var read = Concord.Core.Steward.PatchSearch.WhamDiscoveryRecord.Read(Directory.GetFiles(ws.Saved)[0]);
        Assert.Equal("9200", string.Join(",", read["record"]!["pageIds"]!.AsArray().Select(x => x!.ToString())), "patch search reads it");
        Assert.True(Directory.GetFiles(Path.Combine(ws.Path, "decisions", "patch-search", "wham")).Length == 1, "nothing else written");
    }

    [Test]
    public static void OfflineTheNewestSavedAnswerIsShownWithItsDate()
    {
        using var ws = new Ws();
        var asked = Cli(new Replay().Add(200, Deps(1, "Alpha", (9200, 1704, "Beta Patch"))), false,
            (o, e) => CliProgram.RunNexusLookup(["dependents", "9001", "--workspace", ws.Path], o, e));
        Assert.Equal(0, asked.Exit, asked.Err);
        Assert.Contains("Beta Patch", asked.Out, "the dependent named");
        Assert.Contains("method from WHAM by Cecell", asked.Out, "the credit in the answer");
        var (exit, text, err) = Cli(null, true, (o, e) => CliProgram.RunNexusLookup(["dependents", "9001", "--workspace", ws.Path], o, e));
        Assert.Equal(0, exit, err);
        Assert.Contains("Concord is offline, so Nexus was not asked. The saved answer from 20", text, "the saved answer and its date");
        Assert.Contains("https://www.nexusmods.com/skyrimspecialedition/mods/9200", text, "with its link");
        Assert.Equal(1, Directory.GetFiles(ws.Saved).Length, "offline writes nothing");
        var json = Cli(null, true, (o, e) => CliProgram.RunNexusLookup(["dependents", "9001", "--workspace", ws.Path, "--format", "json"], o, e));
        Assert.Equal("saved", JsonNode.Parse(json.Out)!["source"]!.GetValue<string>(), "json says it is a saved answer");
        var none = Cli(null, true, (o, e) => CliProgram.RunNexusLookup(["find-file", "Other.esp", "--workspace", ws.Path], o, e));
        Assert.Equal(2, none.Exit, "no saved answer to this question");
        Assert.Contains("no saved answer", none.Err, "said");
        // --offline for one command does the same, and is put back
        var forced = NexusPost.Forced;
        Assert.Equal(0, Cli(null, false, (o, e) => CliProgram.RunWham(["dependents", "9001", "--workspace", ws.Path, "--offline"], o, e)).Exit, "--offline");
        Assert.Equal(forced, NexusPost.Forced, "for one command");
    }

    [Test]
    public static void OldWhamRecordsStillReadAndAnswerOffline()
    {
        // a record WHAM's program made (provider WHAM nexus-api-tool, its version and sha256) reads as before, patch search
        // takes it, and it answers the same question offline
        using var ws = new Ws();
        Directory.CreateDirectory(ws.Saved);
        var exe = Path.Combine(ws.Root, W.Program);
        File.WriteAllText(exe, "synthetic; never launched");
        var stdout = new JsonObject
        {
            ["game"] = W.Game, ["extension"] = null, ["name"] = "Alpha - Beta.esp", ["mod_range"] = new JsonArray(0, 999999999), ["total"] = 1,
            ["returned"] = 1, ["truncated"] = false, ["note"] = null,
            ["files"] = new JsonArray(new JsonObject { ["mod_id"] = 9200, ["file_id"] = 33, ["path"] = "Alpha - Beta.esp", ["size"] = 42 }),
        }.ToJsonString();
        var calls = 0;
        var old = Offline(false, () => W.Discover(exe, W.SearchFilesQuery("Alpha - Beta.esp"), Path.Combine(ws.Root, "state"), 600, (argv, _, _) =>
            new JsonObject
            {
                ["argv"] = new JsonArray(argv.Select(a => (JsonNode)a).ToArray()), ["startedUtc"] = W.Now(), ["completedUtc"] = W.Now(),
                ["exitCode"] = 0, ["stdout"] = calls++ == 0 ? "nexus-api-tool 0.5.2\n" : stdout, ["stderr"] = "",
            }));
        Assert.Equal(W.Provider, old["provider"]!.GetValue<string>(), "WHAM's record");
        var path = Path.Combine(ws.Saved, "search-files-old.json");
        W.WriteNew(path, old);
        Assert.True(W.ReadDiscovery(path).Record["tool"]!["sha256"] is not null, "reads with its program identity");
        Assert.Equal(9200L, Concord.Core.Steward.PatchSearch.WhamDiscoveryRecord.Read(path)["record"]!["pageIds"]![0]!.GetValue<long>(), "patch search reads it");
        Assert.Equal(path, NexusLookup.FindSaved(ws.Saved, W.SearchFilesQuery("alpha - beta.esp"))!.Path, "found for the same name in any case");
        var (exit, text, err) = Cli(null, true, (o, e) => CliProgram.RunNexusLookup(["find-file", "Alpha - Beta.esp", "--workspace", ws.Path], o, e));
        Assert.Equal(0, exit, err);
        Assert.Contains("WHAM nexus-api-tool 0.5.2", text, "WHAM's answer, named as WHAM's");
        // a native record that claims completeness without matching counts is refused, like WHAM's
        var bad = Run(W.SearchFilesQuery("Alpha - Beta.esp"), new Replay().Add(200, Files(1, (9200, 33, "Alpha - Beta.esp"))).Add(200, Files(1, (9200, 33, "Alpha - Beta.esp"))));
        bad["coverage"]!["returned"] = 7;
        var badPath = Path.Combine(ws.Root, "bad.json");
        W.WriteNew(badPath, bad);
        try { W.ReadDiscovery(badPath); throw new AssertException("an inconsistent record was read"); }
        catch (WhamRefusal e) { Assert.Contains("completeness", e.Message, "refused by name"); }
    }

    [Test]
    public static void WhamsProgramRunsOnlyWhenAskedFor()
    {
        using var ws = new Ws();
        foreach (var opt in new[] { "--tool", "--state", "--timeout" })
        {
            var (exit, _, err) = Cli(null, false, (o, e) => CliProgram.RunWham(["dependents", "9001", opt, "x", "--workspace", ws.Path], o, e));
            Assert.Equal(2, exit, opt);
            Assert.Contains("--use-wham-exe", err, opt + " names the switch");
        }
        Assert.False(Directory.Exists(ws.Saved), "nothing asked, nothing written");
        var help = new StringWriter();
        var (outBefore, errBefore) = (Console.Out, Console.Error);
        Console.SetOut(help);
        Console.SetError(help);
        try { Assert.Equal(0, CliProgram.Dispatch(["help", "nexus"]), "help nexus"); }
        finally { Console.SetOut(outBefore); Console.SetError(errBefore); }
        Assert.Contains("find-file", help.ToString(), "help names find-file");
        Assert.Contains("WHAM by Cecell", CliProgram.WhamUsage, "the usage credits WHAM's method");
        Assert.False(CliProgram.Writes(["nexus", "find-file", "X.esp"]), "a lookup takes no workspace lock");
        Assert.True(CliProgram.Writes(["nexus"]), "the Nexus facts run still does");
    }

    // ---- the AI side

    [Test]
    public static void TheLookupsAreAnMcpToolAndAGroupAction()
    {
        var tool = McpServer.Tools.First(t => t.Name == "concord_lookup");
        Assert.Equal("nexus|find-file|--name|Northern Roads - JKs Windhelm Outskirts patch.esp|--offline",
            string.Join("|", tool.Args(new JsonObject { ["action"] = "find-file", ["target"] = "Northern Roads - JKs Windhelm Outskirts patch.esp", ["offline"] = true })), "find-file");
        Assert.Equal("nexus|dependents|12604", string.Join("|", tool.Args(new JsonObject { ["action"] = "dependents", ["target"] = "12604" })), "dependents");
        Assert.Contains("WHAM nexus-api-tool by Cecell", tool.Description, "the description credits the method");
        Assert.Contains("keyless", tool.Description, "and says no key is used");
        var (action, _, problem) = McpServer.Resolve("concord_scan", new JsonObject { ["action"] = "lookup find-file", ["target"] = "A.esp" });
        Assert.Equal(null, problem, "concord_scan action=\"lookup find-file\" resolves");
        Assert.True(action != null, "to an action");
        var (_, _, missing) = McpServer.Resolve("concord_scan", new JsonObject { ["action"] = "lookup dependents" });
        Assert.Contains("target", missing ?? "", "dependents needs target=");
        Assert.Equal("patches|wham|dependents|12604",
            string.Join("|", McpServer.Tools.First(t => t.Name == "concord_patches").Args(new JsonObject { ["args"] = new JsonArray("wham", "dependents", "12604") })), "patches args=[wham, ...] still works");
    }

    [Test]
    public static void TheLookupToolIsReadOnlyAndSaysItUsesTheInternet()
    {
        // read-only: it changes nothing in the list, MO2 or the game; openWorld: it asks nexusmods.com (rc020c)
        var hints = McpAnnotations.For("concord_lookup");
        Assert.True(hints["readOnlyHint"]!.GetValue<bool>(), "read-only");
        Assert.True(hints["openWorldHint"]!.GetValue<bool>(), "and online");
        var tool = McpServer.Tools.First(t => t.Name == "concord_lookup");
        Assert.Contains("Nexus", tool.Description, "the text names Nexus");
        Assert.Contains("Internet = Never", tool.Description, "and the switch that stops it");
    }

    [Test]
    public static void WithInternetNeverTheLookupToolAsksNothingAndRefuses()
    {
        // the window's own settings file, no --offline and no CONCORD_OFFLINE: the tool's own argv must not reach Nexus
        // (Cli's null replay throws when it is asked)
        using var ws = new Ws();
        var file = Path.Combine(ws.Root, "settings.json");
        var tool = McpServer.Tools.First(t => t.Name == "concord_lookup");
        var before = (Concord.Core.Util.Offline.WindowSettingsPath, Concord.Core.Util.Offline.Forced);
        Concord.Core.Util.Offline.WindowSettingsPath = file;
        Concord.Core.Util.Offline.Forced = false;
        try
        {
            File.WriteAllText(file, "{ \"version\": 1, \"internet\": \"never\" }");
            foreach (var (action, target) in new[] { ("find-file", "Other.esp"), ("dependents", "12604") })
            {
                var argv = tool.Args(new JsonObject { ["action"] = action, ["target"] = target }).Skip(1).Concat(["--workspace", ws.Path]).ToArray();
                var (exit, _, err) = Cli(null, false, (o, e) => CliProgram.RunNexusLookup(argv, o, e));
                Assert.Equal(2, exit, $"{action}: refused");
                Assert.Contains("no saved answer", err, $"{action}: and says why");
            }
            Assert.False(Directory.Exists(ws.Saved) && Directory.GetFiles(ws.Saved).Length > 0, "nothing saved");
        }
        finally { (Concord.Core.Util.Offline.WindowSettingsPath, Concord.Core.Util.Offline.Forced) = before; }
    }

    /// <summary>One whole command line through Dispatch, as concord.exe runs it: exit, both streams.</summary>
    private static (int Exit, string Out, string Err) Whole(Replay? r, params string[] argv) => Cli(r, false, (o, e) =>
    {
        var (o0, e0) = (Console.Out, Console.Error);
        Console.SetOut(o);
        Console.SetError(e);
        try { return CliProgram.Dispatch(argv); }
        finally { Console.SetOut(o0); Console.SetError(e0); }
    });

    [Test]
    public static void TheWindowsExactCommandLinesAskNexusAndSaveTheAnswer()
    {
        // B3 (22 Dec, the lead's real-window check): the window adds --workspace and --progress jsonl, with Internet = Never
        // also --offline; "--progress is not a patches wham option" ended both Ask Nexus buttons with exit 2
        Assert.Equal("nexus find-file A.esp --workspace W", string.Join(" ", CliProgram.OwnArgs(["nexus", "find-file", "A.esp", "--workspace", "W", "--progress", "jsonl"])), "--progress jsonl is Dispatch's own");
        Assert.Equal("ledger record --what --progress", string.Join(" ", CliProgram.OwnArgs(["ledger", "record", "--what", "--progress"])), "nothing else is taken away");
        using var ws = new Ws();
        string End(string err) => err.Split('\n').Last(l => l.Contains("\"end\""));

        var r = new Replay().Add(200, Files(1, (9200, 33, "optional/Alpha - Beta.esp"))).Add(200, Files(1, (9200, 33, "optional/Alpha - Beta.esp")));
        var file = Whole(r, "nexus", "find-file", "Alpha - Beta.esp", "--workspace", ws.Path, "--progress", "jsonl");
        Assert.Equal(0, file.Exit, "Find on Nexus: " + file.Err);
        Assert.Contains("9200", file.Out, "the page that has the file");
        Assert.Equal(1, Directory.GetFiles(ws.Saved).Length, "saved for the page");
        Assert.Contains("\"exit\":0", End(file.Err).Replace(" ", ""), "and the window's end line: " + End(file.Err));

        var deps = Whole(new Replay().Add(200, Deps(1, "Alpha", (9300, 1704, "Beta Patch"))), "nexus", "dependents", "9001", "--workspace", ws.Path, "--progress", "jsonl");
        Assert.Equal(0, deps.Exit, "Who needs this mod: " + deps.Err);
        Assert.Contains("Beta Patch", deps.Out, "the mod that needs it");
        Assert.Equal(2, Directory.GetFiles(ws.Saved).Length, "saved too");

        // Internet = Never: the saved answers, Nexus is not asked (a null replay throws)
        foreach (var args in new[] { new[] { "find-file", "Alpha - Beta.esp" }, ["dependents", "9001"] })
        {
            var again = Whole(null, ["nexus", .. args, "--workspace", ws.Path, "--offline", "--progress", "jsonl"]);
            Assert.Equal(0, again.Exit, args[0] + ": " + again.Err);
            Assert.Contains("The saved answer from 20", again.Out, args[0] + " with Internet = Never");
        }
        // no answer kept, or an option it does not have: exit 2 with a key, so the window does not call it done
        var none = Whole(null, "nexus", "dependents", "4711", "--workspace", ws.Path, "--offline", "--progress", "jsonl");
        Assert.Equal(2, none.Exit, "no saved answer");
        Assert.Contains("offline-no-answer", End(none.Err), "its own key");
        var refused = Whole(null, "nexus", "dependents", "4711", "--workspace", ws.Path, "--bogus", "x", "--progress", "jsonl");
        Assert.Equal(2, refused.Exit, "an unknown option");
        Assert.Contains("\"refused\"", End(refused.Err), "is a refusal");
    }
}
