// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_wham.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Talks to WHAM nexus-api-tool by Cecell (https://github.com/cecell/wham-nexus-api-tool, GPL-3.0) through its
// command line only; no WHAM code is included.
// Changes from the original: Python unittest to Concord's test runner; the process runner test runs cmd.exe instead of
// Python; the tool lookup test follows Concord's places (--tool, CONCORD_WHAM, tools set, tools folder, PATH); new tests
// (after SkySteward's 15) for Concord's Internet switch, the per-user state folder, the workspace default and the dropped
// environment variables.

using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.Wham;
using W = Concord.Core.Steward.Wham.Wham;

namespace Concord.Tests;

/// <summary>stewardwham1221: synthetic WHAM v0.5.2 command-line replies; no WHAM install, API key or network.</summary>
public static class StewardWhamTests
{
    private static JsonObject Files(JsonArray? rows = null, Action<JsonObject>? change = null)
    {
        rows ??= [new JsonObject { ["mod_id"] = 9200, ["file_id"] = 33, ["path"] = "optional/Alpha - Beta.esp", ["size"] = 42 }];
        var o = new JsonObject
        {
            ["game"] = W.Game, ["extension"] = null, ["name"] = "Alpha - Beta.esp", ["mod_range"] = new JsonArray(0, 999999999),
            ["total"] = rows.Count, ["returned"] = rows.Count, ["truncated"] = false, ["note"] = null, ["files"] = rows,
        };
        change?.Invoke(o);
        return o;
    }

    private static JsonObject Dependents(long[] ids, long offset = 0, long? total = null, long? next = null, Action<JsonObject>? change = null)
    {
        var rows = new JsonArray();
        foreach (var n in ids)
            rows.Add(new JsonObject { ["mod_id"] = n, ["game_id"] = W.GameId, ["name"] = $"Page {n}", ["notes"] = "requires Alpha" });
        var o = new JsonObject
        {
            ["game"] = W.Game, ["mod_id"] = 9101, ["name"] = "Alpha", ["total"] = total ?? ids.Length, ["offset"] = offset,
            ["returned"] = ids.Length, ["next_offset"] = next, ["dependents"] = rows,
        };
        change?.Invoke(o);
        return o;
    }

    /// <summary>A scratch folder with a synthetic program file that is never launched.</summary>
    private sealed class Scratch : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-wham-").FullName;
        public string Exe => Path.Combine(Root, W.Program);
        public Scratch() => File.WriteAllBytes(Exe, "synthetic executable identity; never launched"u8.ToArray());
        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Recorded replies in order: first the version answer, then each response (an object = exit 0 with it as
    /// stdout; a tuple = exit code, stdout, stderr). Calls counts every process "started".</summary>
    private sealed class Replies
    {
        private readonly Queue<(int? Code, string Out, string Err)> answers = new();
        public readonly List<List<string>> Calls = [];
        public Action<int>? After;

        public Replies(string version, params object[] responses)
        {
            answers.Enqueue((0, version, ""));
            foreach (var r in responses)
                answers.Enqueue(r is JsonObject o ? (0, o.ToJsonString(), "") : ((int?, string, string))r);
        }

        public JsonObject Execute(IReadOnlyList<string> argv, int timeout, string dataDir)
        {
            Calls.Add([.. argv]);
            var (code, stdout, stderr) = answers.Dequeue();
            After?.Invoke(Calls.Count);
            var a = new JsonArray();
            foreach (var x in argv) a.Add(x);
            return new JsonObject
            {
                ["argv"] = a, ["startedUtc"] = W.Now(), ["completedUtc"] = W.Now(), ["exitCode"] = code, ["stdout"] = stdout, ["stderr"] = stderr,
            };
        }
    }

    private static JsonObject SearchQuery() => W.SearchFilesQuery("Alpha - Beta.esp", 1000);

    private static (JsonObject Doc, Replies R) Run(Scratch s, JsonObject? query, string version, params object[] responses)
    {
        var r = new Replies(version, responses);
        var doc = W.Discover(s.Exe, query ?? SearchQuery(), Path.Combine(s.Root, "state"), 600, r.Execute);
        return (doc, r);
    }

    private static (JsonObject Doc, Replies R) Run(Scratch s, JsonObject? query, params object[] responses) =>
        Run(s, query, "nexus-api-tool 0.5.2\n", responses);

    private static JsonArray Unread(JsonObject doc) => doc["coverage"]!["unreadSources"]!.AsArray();
    private static bool Complete(JsonObject doc) => doc["coverage"]!["complete"]!.GetValue<bool>();
    private static string PageIds(JsonObject doc) => string.Join(",", doc["pageIds"]!.AsArray().Select(n => n!.GetValue<long>()));

    private static void WithEnv(string name, string? value, Action body)
    {
        var before = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        try { body(); }
        finally { Environment.SetEnvironmentVariable(name, before); }
    }

    private static (int Exit, string Out, string Err) Cli(Replies? replies, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var (exec, path) = (Concord.Cli.Program.WhamExecuteOverride, Concord.Cli.Program.WhamPathOverride);
        Concord.Cli.Program.WhamExecuteOverride = replies == null ? (_, _, _) => throw new AssertException("WHAM was started") : replies.Execute;
        Concord.Cli.Program.WhamPathOverride = () => null;
        try { return (Concord.Cli.Program.RunWham(args, o, e), o.ToString(), e.ToString()); }
        finally { (Concord.Cli.Program.WhamExecuteOverride, Concord.Cli.Program.WhamPathOverride) = (exec, path); }
    }

    // ---- SkySteward's 15 (test_wham.py), in SkySteward's order

    [Test]
    public static void ExactFilenameKeepsArchiveIdentityAndRawEvidence()
    {
        using var s = new Scratch();
        var (doc, r) = Run(s, null, Files());
        Assert.True(Complete(doc), "complete");
        Assert.Equal("9200", PageIds(doc), "page ids");
        var c = doc["candidates"]![0]!;
        Assert.Equal("9200|33|optional/Alpha - Beta.esp", $"{c["modId"]}|{c["fileId"]}|{c["path"]}", "archive identity");
        Assert.True(JsonNode.DeepEquals(Files(), JsonNode.Parse(doc["calls"]![1]!["stdout"]!.GetValue<string>())), "raw reply kept");
        Assert.Equal("nexus-api-tool 0.5.2", doc["tool"]!["version"]!.GetValue<string>(), "version");
        Assert.Equal(64, doc["tool"]!["sha256"]!.GetValue<string>().Length, "sha256");
        Assert.Equal($"{s.Exe}|search-files|--name|Alpha - Beta.esp|--max-results|1000|--game|{W.Game}", string.Join("|", r.Calls[^1]), "argv");
        Assert.Contains("not establish", doc["hitMeaning"]!.GetValue<string>(), "meaning");
    }

    [Test]
    public static void DependentsArePagedAndOtherGamesAreNotCatalogued()
    {
        using var s = new Scratch();
        var first = Dependents([9200, 9201], total: 3, next: 2);
        first["dependents"]![1]!["game_id"] = 110;
        var (doc, r) = Run(s, W.DependentsQuery(9101, 2, 3), first, Dependents([9202], offset: 2, total: 3));
        Assert.True(Complete(doc), "complete");
        Assert.Equal("9200,9202", PageIds(doc), "page ids");
        Assert.Equal(3L, doc["coverage"]!["returned"]!.GetValue<long>(), "returned");
        Assert.Equal(110L, doc["coverage"]!["skipped"]![0]!["gameId"]!.GetValue<long>(), "skipped game");
        Assert.Equal("requires Alpha", doc["candidates"]![1]!["notes"]!.GetValue<string>(), "notes");
        Assert.Equal($"{s.Exe}|dependents|9101|--offset|2|--limit|2|--game|{W.Game}", string.Join("|", r.Calls[^1]), "argv");
    }

    [Test]
    public static void TruncatedAndShortResultsRemainUsefulButIncomplete()
    {
        foreach (var result in new[] { Files(change: o => { o["total"] = 5; o["truncated"] = true; }), Files(change: o => o["total"] = 5) })
        {
            using var s = new Scratch();
            var (doc, _) = Run(s, null, result);
            Assert.False(Complete(doc), "incomplete");
            Assert.Equal("9200", PageIds(doc), "page ids kept");
            Assert.True(Unread(doc).Count > 0, "reason");
        }
    }

    [Test]
    public static void EmptyCompleteResponseIsDistinctFromAFailedRequest()
    {
        using var s = new Scratch();
        var (empty, _) = Run(s, null, Files([]));
        var (failed, _) = Run(s, null, ((int?)1, "", "Nexus is unavailable"));
        Assert.True(Complete(empty), "empty is complete");
        Assert.Equal(0L, empty["coverage"]!["total"]!.GetValue<long>(), "empty total");
        Assert.False(Complete(failed), "failed is not");
        Assert.Null(failed["coverage"]!["total"], "failed total");
        Assert.Equal("Nexus is unavailable", failed["calls"]![1]!["stderr"]!.GetValue<string>(), "stderr kept");
    }

    [Test]
    public static void RateLimitAfterAPagePreservesPriorResultsAndStops()
    {
        using var s = new Scratch();
        var rate = new JsonObject { ["error"] = "rate limited", ["rate_limited_by"] = "Nexus Mods", ["retry_after"] = 30 };
        var (doc, r) = Run(s, W.DependentsQuery(9101, 1, 5), Dependents([9200], total: 3, next: 1), ((int?)3, rate.ToJsonString(), "wait 30s"));
        Assert.Equal(3, r.Calls.Count, "version and two pages; no automatic retry");
        Assert.Equal("9200", PageIds(doc), "page ids");
        Assert.True(JsonNode.DeepEquals(rate, JsonNode.Parse(doc["calls"]![2]!["stdout"]!.GetValue<string>())), "rate reply kept");
        Assert.False(Complete(doc), "incomplete");
    }

    [Test]
    public static void PageBudgetAndPrematureEndAreExplicit()
    {
        foreach (var (result, reason) in new[] { (Dependents([9200], total: 2, next: 1), "max-pages"), (Dependents([9200], total: 2), "before the reported total") })
        {
            using var s = new Scratch();
            var (doc, _) = Run(s, W.DependentsQuery(9101, 1, 1), result);
            Assert.False(Complete(doc), reason);
            Assert.Contains(reason, Unread(doc)[0]!["why"]!.GetValue<string>(), "reason");
        }
    }

    [Test]
    public static void WrongIdentityBadCountsAndMalformedJsonDoNotBecomeNoMatches()
    {
        var bad = new object[]
        {
            Files(change: o => o["game"] = "skyrim"), Files(change: o => o["name"] = "Wrong.esp"), Files(change: o => o["returned"] = 0),
            Files(change: o => o["total"] = true), Files(change: o => o["truncated"] = null),
            Files([new JsonObject { ["mod_id"] = true, ["file_id"] = 33, ["path"] = "Alpha - Beta.esp" }]),
            Files([new JsonObject { ["mod_id"] = 9200, ["file_id"] = 33, ["path"] = "Wrong.esp" }]),
            ((int?)0, "[]", ""), ((int?)0, "not JSON", ""),
        };
        foreach (var result in bad)
        {
            using var s = new Scratch();
            var (doc, _) = Run(s, null, result);
            Assert.False(Complete(doc), $"incomplete for {result}");
            Assert.Equal(0, doc["candidates"]!.AsArray().Count, "no candidates");
            Assert.Null(doc["coverage"]!["total"], "no total");
        }
    }

    [Test]
    public static void WrongOffsetsNonProgressAndDuplicateRowsDoNotClaimComplete()
    {
        foreach (var bad in new[]
                 {
                     Dependents([9201], offset: 0, total: 2), Dependents([9201], offset: 1, total: 3, next: 1),
                     Dependents([9201], offset: 1, total: 2, change: o => o["mod_id"] = 9102),
                 })
        {
            using var s = new Scratch();
            var (doc, _) = Run(s, W.DependentsQuery(9101, 1, 4), Dependents([9200], total: 2, next: 1), bad);
            Assert.False(Complete(doc), "incomplete");
            Assert.Equal("9200", PageIds(doc), "first page kept");
        }
        using var s2 = new Scratch();
        var (dup, _) = Run(s2, W.DependentsQuery(9101, 1, 4), Dependents([9200], total: 2, next: 1), Dependents([9200], offset: 1, total: 2));
        Assert.False(Complete(dup), "duplicate row");
        Assert.Equal("9200", PageIds(dup), "page ids");
    }

    [Test]
    public static void ChangingTotalIsRecorded()
    {
        using var s = new Scratch();
        var (doc, _) = Run(s, W.DependentsQuery(9101, 1, 4), Dependents([9200], total: 3, next: 1), Dependents([9201], offset: 1, total: 2));
        Assert.False(Complete(doc), "incomplete");
        Assert.Contains("changed", Unread(doc)[0]!["why"]!.GetValue<string>(), "reason");
    }

    [Test]
    public static void UnverifiedOrOldVersionStopsBeforeNetworkCommands()
    {
        foreach (var version in new[] { "something else", "nexus-api-tool 0.5.1" })
        {
            using var s = new Scratch();
            var (doc, r) = Run(s, null, version);
            Assert.Equal(1, r.Calls.Count, "only --version");
            Assert.False(Complete(doc), "incomplete");
        }
    }

    [Test]
    public static void MissingWhamAndExplicitBadSettingNeverFallBack()
    {
        using var s = new Scratch();
        var pathAsked = 0;
        WithEnv("CONCORD_WHAM", Path.Combine(s.Root, "missing"), () =>
        {
            try
            {
                W.Locate(null, () => { pathAsked++; return s.Exe; });
                throw new AssertException("a missing CONCORD_WHAM was replaced");
            }
            catch (WhamRefusal) { }
            Assert.Equal(0, pathAsked, "PATH not searched");
            Assert.Equal(s.Exe, W.Locate(s.Exe, () => null).Path, "--tool wins over the setting");
        });
        WithEnv("CONCORD_WHAM", "", () =>
        {
            try
            {
                W.Locate(null, () => null);
                throw new AssertException("nothing found but no refusal");
            }
            catch (WhamRefusal e) { Assert.Contains("github.com/cecell/wham-nexus-api-tool", e.Message, "where to get it"); }
            var wrapper = Path.Combine(s.Root, "nexus-api-tool.cmd");
            File.WriteAllText(wrapper, "@echo off");
            try
            {
                W.Locate(wrapper, () => null);
                throw new AssertException("a .cmd wrapper was taken");
            }
            catch (WhamRefusal) { }
        });
    }

    [Test]
    public static void BadCliArgumentsAndUsedOutputRefuseWithoutLaunchOrWrite()
    {
        using var s = new Scratch();
        var outFile = Path.Combine(s.Root, "new", "result.json");
        var badArgs = new[]
        {
            new[] { "search-files", "--name", "*.esp" }, ["search-files", "--name", "folder/X.esp"], ["search-files", "--name", "X.esp", "--max-results", "0"],
            ["dependents", "0"], ["dependents", "9101", "--max-pages", "0"], ["dependents", "9101", "--timeout", "0"],
        };
        foreach (var args in badArgs)
        {
            var (exit, _, err) = Cli(null, [.. args, "--out", outFile, "--use-wham-exe", "--tool", s.Exe]);
            Assert.Equal(2, exit, string.Join(" ", args) + ": " + err);
            Assert.False(Directory.Exists(Path.GetDirectoryName(outFile)), "nothing written");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(outFile)!);
        File.WriteAllText(outFile, "keep me");
        Assert.Equal(2, Cli(null, "dependents", "9101", "--out", outFile, "--use-wham-exe", "--tool", s.Exe).Exit, "used output");
        Assert.Equal("keep me", File.ReadAllText(outFile), "kept");
    }

    [Test]
    public static void CliPublishesPartialRecordWithNonZeroStatus()
    {
        using var s = new Scratch();
        var outFile = Path.Combine(s.Root, "partial.json");
        var r = new Replies("nexus-api-tool 0.5.2\n", Files(change: o => { o["total"] = 9; o["truncated"] = true; }));
        var (exit, text, err) = Cli(r, "search-files", "--name", "Alpha - Beta.esp", "--out", outFile, "--use-wham-exe", "--tool", s.Exe, "--state", Path.Combine(s.Root, "st"));
        Assert.Equal(1, exit, err);
        Assert.Contains("INCOMPLETE", text, "said");
        var loaded = W.ReadDiscovery(outFile);
        Assert.False(Complete(loaded.Record), "incomplete record");
        Assert.Equal("9200", PageIds(loaded.Record), "page ids");
    }

    [Test]
    public static void RecordRoundTripAndInconsistentHandoffRefusal()
    {
        using var s = new Scratch();
        var path = Path.Combine(s.Root, "record.json");
        var (doc, _) = Run(s, null, Files());
        File.WriteAllText(path, doc.ToJsonString());
        Assert.True(JsonNode.DeepEquals(doc, W.ReadDiscovery(path).Record), "round trip");
        var coverageNoTotal = (JsonObject)doc["coverage"]!.DeepClone();
        coverageNoTotal.Remove("total");
        var coverageNullTotal = (JsonObject)doc["coverage"]!.DeepClone();
        coverageNullTotal["total"] = null;
        var changes = new (string Key, JsonNode? Value)[]
        {
            ("schemaVersion", 2), ("schemaVersion", true), ("pageIds", new JsonArray(1)), ("pageIds", new JsonArray(true)), ("game", "skyrim"),
            ("coverage", new JsonObject()), ("query", null), ("query", new JsonObject { ["command"] = new JsonArray() }),
            ("calls", new JsonArray(new JsonObject())), ("tool", new JsonObject()), ("coverage", coverageNullTotal), ("coverage", coverageNoTotal),
        };
        foreach (var (key, value) in changes)
        {
            var bad = (JsonObject)doc.DeepClone();
            bad[key] = value?.DeepClone();
            File.WriteAllText(path, bad.ToJsonString());
            try
            {
                W.ReadDiscovery(path);
                throw new AssertException($"accepted a record with {key} = {value?.ToJsonString() ?? "null"}");
            }
            catch (WhamRefusal) { }
        }
    }

    [Test]
    public static void ProcessRunnerUsesUtf8AndSeparateStateAndRetainsTimeoutStreams()
    {
        using var s = new Scratch();
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var state = Path.Combine(s.Root, "state");
        var done = W.Execute([cmd, "/d", "/c", "echo synthetic response"], 20, state);
        Assert.Equal(0, done["exitCode"]!.GetValue<int>(), "exit");
        Assert.Equal("synthetic response", done["stdout"]!.GetValue<string>().Trim(), "stdout");
        // the environment WHAM gets: its own state folder; no replay, no key, no game default
        JsonObject env = null!;
        WithEnv("NEXUS_API_TOOL_REPLAY", "must-not-be-used", () => WithEnv("NEXUS_API_KEY", "must-not-be-passed", () =>
            WithEnv("NEXUS_GAME_ID", "110", () => env = W.Execute([cmd, "/d", "/c", "set NEXUS"], 20, state))));
        var vars = env["stdout"]!.GetValue<string>();
        Assert.Contains("NEXUS_API_TOOL_DATA_DIR=" + state, vars, "state folder passed");
        foreach (var name in W.DroppedEnvironment) Assert.False(vars.Contains(name + "=", StringComparison.OrdinalIgnoreCase), name + " not passed");
        // a run past its timeout: stopped (with what it started), partial output kept, exit null, the reason said
        var slow = W.Execute([cmd, "/d", "/c", "echo partial&ping -n 30 127.0.0.1>nul"], 1, state);
        Assert.Null(slow["exitCode"], "timeout exit");
        Assert.Equal("partial", slow["stdout"]!.GetValue<string>().Trim(), "partial stdout");
        Assert.Contains("timeout", slow["stderr"]!.GetValue<string>(), "reason");
        // an argument with shell characters reaches the program as one argument, with no shell between
        var literal = W.Execute([cmd, "/d", "/c", "echo", "X & Y.esp"], 20, state);
        Assert.Contains("X & Y.esp", literal["stdout"]!.GetValue<string>(), "one argument, quoted");
        var missing = W.Execute([Path.Combine(s.Root, "no-such.exe")], 5, state);
        Assert.Null(missing["exitCode"], "could not start");
        Assert.Contains("could not start", missing["stderr"]!.GetValue<string>(), "reason");
    }

    // ---- Concord's own (stewardwham1221)

    [Test]
    public static void OfflineNeverStartsWhamAndWritesNothing()
    {
        using var s = new Scratch();
        var outFile = Path.Combine(s.Root, "off.json");
        WithEnv("CONCORD_OFFLINE", "1", () =>
        {
            var (exit, _, err) = Cli(null, "search-files", "--name", "Alpha - Beta.esp", "--out", outFile, "--use-wham-exe", "--tool", s.Exe);
            Assert.Equal(2, exit, err);
            Assert.Contains("offline", err, "the switch named");
            try
            {
                W.Discover(s.Exe, SearchQuery(), Path.Combine(s.Root, "state"), 600, (_, _, _) => throw new AssertException("WHAM was started"));
                throw new AssertException("the library ran offline");
            }
            catch (WhamRefusal e) { Assert.Contains("not started", e.Message, "library refusal"); }
            // with --format json the refusal is a document on stdout that says Concord is offline (Grok p336 note 2)
            var (jexit, jout, _) = Cli(null, "dependents", "9101", "--out", outFile, "--use-wham-exe", "--tool", s.Exe, "--format", "json");
            Assert.Equal(2, jexit, jout);
            var refusal = JsonNode.Parse(jout)!;
            Assert.False(refusal["ok"]!.GetValue<bool>(), "ok false");
            Assert.True(refusal["offline"]!.GetValue<bool>(), "offline said");
            Assert.Contains("WHAM was not started", refusal["error"]!.GetValue<string>(), "the sentence");
        });
        var before = NexusPost.Forced;
        var (exit2, _, err2) = Cli(null, "dependents", "9101", "--out", outFile, "--use-wham-exe", "--tool", s.Exe, "--offline");
        Assert.Equal(2, exit2, err2);
        Assert.Equal(before, NexusPost.Forced, "--offline is for one command");
        Assert.False(File.Exists(outFile), "nothing written");
        Assert.False(Directory.Exists(Path.Combine(s.Root, "state")), "no state folder made");
    }

    [Test]
    public static void SwitchTurnedOffMidRunStopsTheNextCallAndSaysSo()
    {
        using var s = new Scratch();
        var r = new Replies("nexus-api-tool 0.5.2\n", Dependents([9200], total: 2, next: 1), Dependents([9201], offset: 1, total: 2));
        r.After = n => { if (n == 2) Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1"); };
        JsonObject doc = null!;
        WithEnv("CONCORD_OFFLINE", null, () => doc = W.Discover(s.Exe, W.DependentsQuery(9101, 1, 4), Path.Combine(s.Root, "state"), 600, r.Execute));
        Assert.Equal(2, r.Calls.Count, "the second page was not started");
        Assert.False(Complete(doc), "incomplete");
        Assert.Equal("9200", PageIds(doc), "the first page kept");
        Assert.Contains("went offline", Unread(doc)[0]!["why"]!.GetValue<string>(), "reason");
    }

    [Test]
    public static void ReadWorksOfflineAndRefusesAnotherFile()
    {
        using var s = new Scratch();
        var (doc, _) = Run(s, null, Files());
        var path = Path.Combine(s.Root, "saved.json");
        W.WriteNew(path, doc);
        WithEnv("CONCORD_OFFLINE", "1", () =>
        {
            var (exit, text, err) = Cli(null, "read", path);
            Assert.Equal(0, exit, err);
            Assert.Contains("https://www.nexusmods.com/skyrimspecialedition/mods/9200", text, "candidate listed");
            Assert.Contains("candidate page to inspect, not a patch", text, "meaning");
            (exit, text, _) = Cli(null, "read", path, "--format", "json");
            Assert.Equal(0, exit, "json");
            Assert.Equal(1, JsonNode.Parse(text)!["pages"]!.GetValue<int>(), "json pages");
        });
        File.WriteAllText(Path.Combine(s.Root, "other.json"), "{\"schemaVersion\":1}");
        Assert.Equal(2, Cli(null, "read", Path.Combine(s.Root, "other.json")).Exit, "not a discovery record");
        try
        {
            W.WriteNew(path, doc);
            throw new AssertException("a saved record was replaced");
        }
        catch (IOException) { }
        Assert.Equal(0, Directory.GetFiles(s.Root, "*.tmp").Length, "no temp file left");
    }

    [Test]
    public static void ToolPlacesInConcordOrder()
    {
        using var s = new Scratch();
        var before = Concord.Core.Setup.ToolFinder.ConcordDirOverride;
        try
        {
            Concord.Core.Setup.ToolFinder.ConcordDirOverride = Path.Combine(s.Root, "concord");
            var inTools = Path.Combine(s.Root, "concord", "tools", "wham", W.Program);
            Directory.CreateDirectory(Path.GetDirectoryName(inTools)!);
            File.Copy(s.Exe, inTools);
            WithEnv("CONCORD_WHAM", null, () =>
            {
                var found = W.Locate(null, () => s.Exe);
                Assert.Equal(inTools, found.Path, "Concord's tools folder (up to three folders down)");
                Assert.Equal("Concord's tools folder", found.Where, "said where");
                WithEnv("CONCORD_WHAM", s.Exe, () => Assert.Equal("CONCORD_WHAM", W.Locate(null, () => null).Where, "the variable before the tools folder"));
                File.Delete(inTools);
                Assert.Equal("PATH", W.Locate(null, () => s.Exe).Where, "PATH last");
            });
        }
        finally { Concord.Core.Setup.ToolFinder.ConcordDirOverride = before; }
    }

    [Test]
    public static void WithoutOutTheRecordGoesIntoTheWorkspaceAndStateIsPerUser()
    {
        using var s = new Scratch();
        var mo2 = Path.Combine(s.Root, "mo2");
        Directory.CreateDirectory(Path.Combine(mo2, "game", "Data"));
        Directory.CreateDirectory(Path.Combine(mo2, "profiles", "Test"));
        File.WriteAllText(Path.Combine(mo2, "ModOrganizer.ini"), $"[General]\ngamePath={Path.Combine(mo2, "game").Replace('\\', '/')}\nselected_profile=Test\n");
        File.WriteAllText(Path.Combine(mo2, "profiles", "Test", "modlist.txt"), "");
        File.WriteAllText(Path.Combine(mo2, "profiles", "Test", "plugins.txt"), "");
        var ws = Path.Combine(s.Root, "ws");
        Concord.Core.Work.Workspace.Init(new Concord.Core.Mo2.Instance(mo2), "Test", ws);
        string? stateSeen = null;
        Assert.Equal(2, Cli(null, "search-files", "--name", "A.esp", "--bogus", "x").Exit, "an unknown option is refused");
        var replies = new Replies("nexus-api-tool 0.5.2\n", Files());
        Concord.Cli.Program.WhamExecuteOverride = (argv, t, dir) => { stateSeen = dir; return replies.Execute(argv, t, dir); };
        Concord.Cli.Program.WhamPathOverride = () => null;
        var o = new StringWriter();
        var e = new StringWriter();
        int exit;
        try { exit = Concord.Cli.Program.RunWham(["search-files", "--name", "Alpha - Beta.esp", "--workspace", ws, "--use-wham-exe", "--tool", s.Exe], o, e); }
        finally { (Concord.Cli.Program.WhamExecuteOverride, Concord.Cli.Program.WhamPathOverride) = (null, null); }
        Assert.Equal(0, exit, e.ToString());
        var saved = Directory.GetFiles(Path.Combine(ws, "decisions", "patch-search", "wham"));
        Assert.Equal(1, saved.Length, "one record in decisions\\patch-search\\wham");
        Assert.Contains("search-files-Alpha_-_Beta.esp-", Path.GetFileName(saved[0]), "named for the query");
        Assert.Equal(W.DefaultStateDir, stateSeen, "WHAM's pacing state in the per-user Concord folder");
        Assert.Contains(Path.Combine("Concord", "wham-state"), stateSeen!, "never beside WHAM's program");
        Assert.True(W.ReadDiscovery(saved[0]).Record["coverage"]!["complete"]!.GetValue<bool>(), "readable and complete");
    }
}
