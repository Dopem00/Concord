using System.Net;
using System.Text;
using System.Text.Json;
using Concord.Core.Steward.Catalog;
using static Concord.Tests.NexusContentsFixtures;

namespace Concord.Tests;

/// <summary>stewardcatalog1221: the catalogue's live source on Concord's own contract (Grok p328 must-fix 1). One
/// catalogue attempt is one HTTP request (NexusLive.Http's own four tries are not in the path), every reply's status
/// and Retry-After reach the catalogue's retry rules, Concord's Internet switch stops every request before it leaves
/// (offline = held pages only, a page not held is refused by name), requests are paced, and the store is one per-user
/// Concord folder. Recorded replies only; nothing reaches the network.</summary>
public static class StewardLiveSourceTests
{
    /// <summary>Plays recorded replies in order (the last one repeats) and counts what was asked.</summary>
    private sealed class Recorded(params (HttpStatusCode Status, string Body, string? RetryAfter)[] replies) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var (status, body, retry) = replies[Math.Min(Calls, replies.Length - 1)];
            Calls++;
            var r = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (retry != null) r.Headers.TryAddWithoutValidation("Retry-After", retry);
            return Task.FromResult(r);
        }
    }

    private static string PageReply(int mod) => new System.Text.Json.Nodes.JsonObject
        { ["data"] = PageData(mod, "Recorded Page", [new FileRow(1, "Recorded Page", "MAIN", 1_700_000_000)]) }.ToJsonString();

    private static void WithEnv(string name, string? value, Action body)
    {
        var before = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        try { body(); }
        finally { Environment.SetEnvironmentVariable(name, before); }
    }

    private static string Temp() => Directory.CreateTempSubdirectory("concord-steward-live-").FullName;

    private static void Drop(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static (int Exit, string Out, string Err) Cli(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var exit = Concord.Cli.Program.RunCatalog(args, o, e);
        return (exit, o.ToString(), e.ToString());
    }

    [Test]
    public static void TheInternetSwitchStopsTheRequestBeforeItLeaves()
    {
        var replies = new Recorded((HttpStatusCode.OK, PageReply(7), null));
        using var src = new LiveSource(new HttpClient(replies), TimeSpan.Zero);
        WithEnv("CONCORD_OFFLINE", "1", () =>
        {
            var r = src.FetchModDetailAsync(7, default).GetAwaiter().GetResult();
            Assert.False(r.Ok, "offline answer");
            Assert.Equal(SourceFailureKind.Offline, r.Failure!.Kind, "failure kind");
            Assert.Contains("offline", r.Failure.Message, "the sentence names the switch");
        });
        Assert.Equal(0, replies.Calls, "HTTP requests made while offline");
        Assert.Equal(0, src.Requests, "requests counted while offline");
        var online = src.FetchModDetailAsync(7, default).GetAwaiter().GetResult();
        Assert.True(online.Ok, "the same source asks once the switch is on again");
        Assert.Equal(1, replies.Calls, "one request");
    }

    [Test]
    public static void OneCatalogueAttemptIsOneHttpRequestAndFailuresKeepTheirStatus()
    {
        var dir = Temp();
        try
        {
            var replies = new Recorded((HttpStatusCode.ServiceUnavailable, "<html>busy</html>", null));
            var waits = new List<TimeSpan>();
            using var cat = new NexusCatalog(new NexusCatalogOptions
            {
                Dir = dir, Source = new LiveSource(new HttpClient(replies), TimeSpan.Zero),
                Delay = (t, _) => { waits.Add(t); return Task.CompletedTask; },
            });
            var r = cat.GetPageAsync(11, RefreshMode.Force, default).GetAwaiter().GetResult();
            // the catalogue's own rule: 3 attempts, 2 s then 8 s; NexusLive.Http would have made 4 tries per attempt
            Assert.Equal(3, replies.Calls, "HTTP requests for 3 catalogue attempts");
            Assert.Equal(3, r.RequestsAttempted, "attempts the catalogue counted");
            Assert.Equal("2,8", string.Join(",", waits.Select(w => (int)w.TotalSeconds)), "backoff waits (s)");
            Assert.True(r.Snapshot is null && r.Provenance.State == PageState.Miss, "a 503 says nothing about the page: still a miss");
            var lines = File.ReadAllLines(Path.Combine(dir, "pages", "11", "attempts.jsonl"));
            Assert.Equal(3, lines.Length, "attempt lines");
            Assert.True(lines.All(l => l.Contains("\"httpStatus\":503") && l.Contains("\"kind\":\"http-error\"")), "each attempt kept its status: " + lines[0]);
        }
        finally { Drop(dir); }
    }

    [Test]
    public static void RetryAfterReachesTheCatalogueAndIsCapped()
    {
        var dir = Temp();
        try
        {
            var replies = new Recorded((HttpStatusCode.TooManyRequests, "{}", "7"), (HttpStatusCode.TooManyRequests, "{}", "600"),
                (HttpStatusCode.OK, PageReply(12), null));
            var waits = new List<TimeSpan>();
            using var cat = new NexusCatalog(new NexusCatalogOptions
            {
                Dir = dir, Source = new LiveSource(new HttpClient(replies), TimeSpan.Zero),
                Delay = (t, _) => { waits.Add(t); return Task.CompletedTask; },
            });
            var r = cat.GetPageAsync(12, RefreshMode.Force, default).GetAwaiter().GetResult();
            Assert.Equal("7,60", string.Join(",", waits.Select(w => (int)w.TotalSeconds)), "Retry-After 7 s, then 600 s capped at 60 s");
            Assert.True(r.Snapshot is { Name: "Recorded Page" }, "the third attempt stored the page");
            // three page attempts, then the page's archive listings in one more request
            Assert.Equal(4, replies.Calls, "HTTP requests");
        }
        finally { Drop(dir); }
    }

    [Test]
    public static void RequestsArePacedByTheGap()
    {
        var replies = new Recorded((HttpStatusCode.OK, PageReply(13), null));
        var waits = new List<TimeSpan>();
        using var src = new LiveSource(new HttpClient(replies), TimeSpan.FromSeconds(5), (t, _) => { waits.Add(t); return Task.CompletedTask; });
        src.FetchModDetailAsync(13, default).GetAwaiter().GetResult();
        src.FetchModDetailAsync(13, default).GetAwaiter().GetResult();
        Assert.Equal(1, waits.Count, "the first request does not wait, the second does");
        Assert.True(waits[0] > TimeSpan.FromSeconds(4) && waits[0] <= TimeSpan.FromSeconds(5), $"waited {waits[0]}");
    }

    [Test]
    public static void RecordedRepliesAreClassifiedForTheRetryRules()
    {
        SourceResult Judge(int status, string body, bool page = true) =>
            LiveSource.Judge(new NexusReply(status, null, null, body, null, null, TimeSpan.Zero), page);
        Assert.Equal(SourceFailureKind.HttpError, Judge(404, "")!.Failure!.Kind, "404");
        Assert.Equal(404, Judge(404, "").Failure!.HttpStatus, "404 keeps its status");
        Assert.Equal(SourceFailureKind.Unreadable, Judge(200, "<html>").Failure!.Kind, "html body");
        Assert.Equal(SourceFailureKind.NotFound, Judge(200, """{"errors":[{"message":"Mod not found"}],"data":{"mod":null}}""").Failure!.Kind, "not found");
        Assert.Equal(SourceFailureKind.GraphQlError, Judge(200, """{"errors":[{"message":"Mod not found"}]}""", page: false).Failure!.Kind,
            "a listing query has no page to be missing");
        var complexity = Judge(200, """{"errors":[{"message":"Query has complexity of 11520, which exceeds max complexity of 10000"}],"data":null}""", page: false);
        Assert.Equal(15, NexusCatalog.FitUnderComplexity(complexity.Failure!, 18), "the complexity refusal still sizes the next request");
        var none = LiveSource.Judge(new NexusReply(null, null, null, "", SourceFailureKind.Timeout, "slow", TimeSpan.Zero), true);
        Assert.Equal(SourceFailureKind.Timeout, none.Failure!.Kind, "no answer keeps its kind");
    }

    [Test]
    public static void OfflineTheCommandServesHeldPagesAndRefusesOthersByName()
    {
        var dir = Temp();
        var asked = 0;
        Concord.Cli.Program.CatalogSourceOverride = () => { asked++; return new LiveSource(new HttpClient(new Recorded((HttpStatusCode.OK, PageReply(21), null))), TimeSpan.Zero); };
        try
        {
            var store = Path.Combine(dir, "catalog");
            var env = WritePageEnvelope(dir, 21, PageData(21, "Held Page", [new FileRow(5, "Held Page", "MAIN", 1_700_000_000)]), "2026-03-05T10:00:00Z");
            Assert.Equal(0, Cli("--store", store, "import", env).Exit, "import");

            var held = Cli("--store", store, "--offline", "page", "21");
            Assert.Equal(0, held.Exit, "a held page offline: " + held.Err);
            Assert.Contains("Concord is offline", held.Out, "the answer says it is offline");
            Assert.Contains("Held Page", held.Out, "the held page");

            var missing = Cli("--store", store, "--offline", "page", "22");
            Assert.Equal(2, missing.Exit, "a page not held, offline");
            Assert.Contains("could not be shown", missing.Err, "refused by name");
            Assert.Contains("Concord is offline", missing.Err, "the refusal says why");
            Assert.Contains("Nothing is served in its place", missing.Err, "no empty page");

            var json = Cli("--store", store, "--offline", "page", "22", "--format", "json");
            Assert.Equal(2, json.Exit, "json refusal exit");
            using (var doc = JsonDocument.Parse(json.Out)) Assert.True(doc.RootElement.GetProperty("ok").ValueKind == JsonValueKind.False, "ok false");

            WithEnv("CONCORD_OFFLINE", "1", () =>
            {
                var add = Cli("--store", store, "add", "23");
                Assert.Equal(0, add.Exit, "add offline answers with what happened: " + add.Err);
                Assert.Contains("Concord is offline", add.Out, "add says it is offline");
            });
            Assert.Equal(0, asked, "no source was built while offline");

            var online = Cli("--store", store, "add", "21", "--max-requests", "1");
            Assert.Equal(0, online.Exit, "add online: " + online.Err);
            Assert.Equal(1, asked, "online, the source is built once");
        }
        finally
        {
            Concord.Cli.Program.CatalogSourceOverride = null;
            Drop(dir);
        }
    }

    [Test]
    public static void ReadsNeverBuildASource()
    {
        var dir = Temp();
        var asked = 0;
        Concord.Cli.Program.CatalogSourceOverride = () => { asked++; return new LiveSource(new HttpClient(new Recorded((HttpStatusCode.OK, "{}", null))), TimeSpan.Zero); };
        try
        {
            var store = Path.Combine(dir, "catalog");
            var env = WritePageEnvelope(dir, 31, PageData(31, "Hub", [new FileRow(5, "Hub - Alpha Patch", "MAIN", 1_700_000_000)]), "2026-03-05T10:00:00Z");
            Cli("--store", store, "import", env);
            Assert.Equal(0, Cli("--store", store).Exit, "status");
            Assert.Equal(0, Cli("--store", store, "search", "Alpha").Exit, "search");
            Assert.Equal(0, Cli("--store", store, "page", "31", "--refresh", "offline").Exit, "page --refresh offline");
            Assert.Equal(0, Cli("--store", store, "history", "31").Exit, "history");
            Assert.Equal(0, asked, "a read built a source");
        }
        finally
        {
            Concord.Cli.Program.CatalogSourceOverride = null;
            Drop(dir);
        }
    }

    [Test]
    public static void HistoryShowsWhatChangedAndRefusesAPageNeverHeld()
    {
        var dir = Temp();
        try
        {
            var store = Path.Combine(dir, "catalog");
            var first = WritePageEnvelope(dir, 41, PageData(41, "Hub", [new FileRow(5, "Hub - Alpha Patch", "MAIN", 1_700_000_000)]), "2026-03-05T10:00:00Z");
            Cli("--store", store, "import", first);
            var later = Path.Combine(dir, "later");
            Directory.CreateDirectory(later);
            var second = WritePageEnvelope(later, 41, PageData(41, "Hub", [new FileRow(5, "Hub - Alpha Patch", "OLD_VERSION", 1_700_000_000),
                new FileRow(6, "Hub - Alpha Patch", "MAIN", 1_700_100_000)]), "2026-03-09T10:00:00Z");
            Cli("--store", store, "import", second);

            var h = Cli("--store", store, "history", "41");
            Assert.Equal(0, h.Exit, "history: " + h.Err);
            Assert.Contains("added  file 6", h.Out, "the new upload");
            Assert.Contains("changed  file 5", h.Out, "the retired upload");
            Assert.Contains("MAIN -> OLD_VERSION", h.Out, "what changed");

            var j = Cli("--store", store, "history", "41", "--format", "json");
            using (var doc = JsonDocument.Parse(j.Out)) Assert.True(doc.RootElement.GetProperty("events").GetInt32() >= 4, "json events");

            var none = Cli("--store", store, "history", "42");
            Assert.Equal(2, none.Exit, "a page never held");
            Assert.Contains("no history", none.Err, "refused by name");
        }
        finally { Drop(dir); }
    }

    [Test]
    public static void TheStoreIsOnePerUserConcordFolder()
    {
        WithEnv("CONCORD_CATALOG_DIR", null, () =>
        {
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA")!;
            Assert.Equal(Path.Combine(local, "Concord", "nexus-catalog"), NexusCatalogLocation.Resolve(), "default store");
            Assert.False(NexusCatalogLocation.Resolve().Contains("SkySteward", StringComparison.OrdinalIgnoreCase), "never SkySteward's folder");
        });
        WithEnv("CONCORD_CATALOG_DIR", @"D:\elsewhere\cat", () =>
            Assert.Equal(@"D:\elsewhere\cat", NexusCatalogLocation.Resolve(), "CONCORD_CATALOG_DIR wins"));
        var where = Cli("where");
        Assert.Equal(0, where.Exit, "where");
        Assert.Contains(Path.Combine("Concord", "nexus-catalog"), where.Out, "where prints the store");
    }

    /// <summary>Answers the pages in <paramref name="pages"/>; any other request finds no way to Nexus.</summary>
    private sealed class Reaches(params int[] pages) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var asked = await request.Content!.ReadAsStringAsync(ct);
            foreach (var id in pages)
                if (asked.Contains(id.ToString())) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(PageReply(id), Encoding.UTF8, "application/json") };
            throw new HttpRequestException("No such host is known.");
        }
    }

    /// <summary>Review 22 Dec, S3: an add or refresh that asked Nexus and stored nothing ended with exit 0, and the window
    /// said "Page N is saved". Now: exit 1 and the reason; some stored: exit 0 and both counts; nothing to ask: exit 0.</summary>
    [Test]
    public static void AnAddOrRefreshThatSavedNothingFailsAndAPartialOneSaysHowMany()
    {
        var dir = Temp();
        var store = Path.Combine(dir, "catalog");
        int[] reach = [];
        Concord.Cli.Program.CatalogSourceOverride = () => new LiveSource(new HttpClient(new Reaches(reach)), TimeSpan.Zero);
        try
        {
            WithEnv("CONCORD_OFFLINE", null, () =>
            {
                var none = Cli("--store", store, "add", "90031");
                Assert.Equal(1, none.Exit, "add, no way to Nexus: " + none.Out);
                Assert.Equal("error: nothing was saved: Nexus did not answer: no connection", none.Err.Trim().Split('\n')[^1], "the reason, in one line, last");
                Assert.Contains("result: 0 page(s) saved now, 0 already up to date, 1 not saved (Nexus did not answer: no connection)", none.Out, "the counts");

                var json = Cli("--store", store, "add", "90031", "--format", "json");
                Assert.Equal(1, json.Exit, "json: the same exit");
                Assert.False(json.Err.Contains("nothing was saved"), "json: the reason is in the object, not beside it");
                using (var doc = JsonDocument.Parse(json.Out))
                    Assert.Equal("0,1,Nexus did not answer: no connection", string.Join(",", doc.RootElement.GetProperty("saved").GetInt32(),
                        doc.RootElement.GetProperty("notSaved").GetInt32(), doc.RootElement.GetProperty("notSavedWhy").GetString()), "json: the counts");

                var limit = Cli("--store", store, "add", "90031", "--max-requests", "0");
                Assert.Equal(1, limit.Exit, "stopped by the request limit");
                Assert.Contains("the limit of 0 request(s)", limit.Err, "says it was the limit, not Nexus");

                // two old pages held: one answered, one not
                foreach (var id in new[] { 90031, 90032 })
                    Assert.Equal(0, Cli("--store", store, "import", WritePageEnvelope(dir, id, PageData(id, "Held " + id, [new FileRow(5, "Held", "MAIN", 1_700_000_000)]), "2026-03-05T10:00:00Z")).Exit, "import");
                reach = [90031];
                var part = Cli("--store", store, "refresh", "stale");
                Assert.Equal(0, part.Exit, "some pages were read: " + part.Err);
                Assert.Contains("result: 1 page(s) saved now, 0 already up to date, 1 not saved (Nexus did not answer: no connection)", part.Out, "both counts");

                reach = [];
                var all = Cli("--store", store, "refresh", "all");
                Assert.Equal(1, all.Exit, "refresh all, no way to Nexus: the held pages stay, nothing was read");
                Assert.Contains("error: nothing was saved: Nexus did not answer", all.Err, "refresh: the reason");
                Assert.Contains("2 not saved", all.Out, "refresh: how many");
                Assert.Equal(1, Cli("--store", store, "add", "90031").Exit, "a held page asked for again and not answered is not saved");

                var current = Cli("--store", store, "add", "90031", "--refresh", "if-stale");
                Assert.Equal(0, current.Exit, "a page read just now needs no request: " + current.Err);
                Assert.Contains("1 already up to date, 0 not saved", current.Out, "and is said to be up to date");
                Assert.Equal(0, Cli("--store", store, "add", "90040", "--refresh", "offline").Exit, "told not to ask: nothing failed");
            });
        }
        finally
        {
            Concord.Cli.Program.CatalogSourceOverride = null;
            Drop(dir);
        }
    }

    [Test]
    public static void BadArgumentsAreRefusedByName()
    {
        var bad = Cli("page", "12", "--max-requests", "many");
        Assert.Equal(2, bad.Exit, "a word for a number");
        Assert.Contains("not a whole number", bad.Err, "says which");
        var unknown = Cli("page", "12", "--frobnicate", "x");
        Assert.Equal(2, unknown.Exit, "an unknown option");
        var verb = Cli("dance");
        Assert.Equal(2, verb.Exit, "an unknown verb");
        Assert.Contains("not a catalog command", verb.Err, "says so");
        var otherGame = Cli("--offline", "page", "https://www.nexusmods.com/fallout4/mods/123");
        Assert.Equal(2, otherGame.Exit, "another game's page");
        Assert.Contains("Skyrim Special Edition pages only", otherGame.Err, "says why");
    }
}
