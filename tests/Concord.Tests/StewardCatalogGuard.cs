// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/SkySteward.Tests/NexusCatalogGuard.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: namespace; the HTTP source under test is Concord's LiveSource (no pacing gap in tests); one null-forgiving mark the compiler asked for.
using System.Net;
using System.Text;
using System.Text.Json;
using Concord.Core.Steward.Catalog;

namespace Concord.Tests;

// SkySteward did not carry the source guard's last arm (it re-checked five archived real pages from private run data);
// nothing here names a private file.

/// <summary>
/// The persistent Nexus catalogue held against its definitions (docs/NEXUS-CATALOG.md), over the REAL store in a temp
/// directory, with a scripted source, a settable clock and a zero-time delay.
///
/// The four sequences are the contract's own: S1 completeness, S2 freshness/requests/backoff/coalescing/locking,
/// S3 change-removal, S4 corruption-schema-interruption. Every assertion names its step, so a failure says
/// which rule broke rather than which line did. Every fixture is synthetic JSON written here.
/// </summary>
internal static class NexusCatalogGuard
{
    static int _fail;
    static int _pass;
    static int _skip;

    static void Check(bool c, string label)
    {
        Console.WriteLine((c ? "  PASS  " : "  FAIL  ") + label);
        if (c) _pass++; else _fail++;
    }

    static void Skip(string label)
    {
        Console.WriteLine("  SKIP  " + label);
        _skip++;
    }

    static void Info(string text) => Console.WriteLine("        " + text);

    public static int RunGuard(string[] args)
    {
        Console.WriteLine("================================================================");
        Console.WriteLine(" nexus-catalog guard — completeness, freshness, change, search");
        Console.WriteLine("================================================================");
        _fail = _pass = _skip = 0;

        var root = Path.Combine(Path.GetTempPath(), "ss-catalog-guard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            SequenceS1(Path.Combine(root, "s1"));
            SequenceS2(Path.Combine(root, "s2"));
            SequenceS3(Path.Combine(root, "s3"));
            SequenceS4(Path.Combine(root, "s4"));
            SourceClassification();
            RemovedCategory(Path.Combine(root, "removed"));
            PerCallBudget(Path.Combine(root, "budget"));
            BigSyntheticPage(Path.Combine(root, "big"));
            SubstanceVsCounters(Path.Combine(root, "substance"));
            LooseLineage(Path.Combine(root, "lineage"));
            RecordedObservations(Path.Combine(root, "recorded"));
        }
        catch (Exception ex)
        {
            Check(false, "the guard itself threw: " + ex);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* a temp dir left behind is not a failure */ }
        }

        Console.WriteLine($"[nexus-catalog] {_pass} PASS, {_fail} FAIL, {_skip} SKIP");
        Console.WriteLine(_fail == 0
            ? "[nexus-catalog] PASS - the catalogue's definitions hold."
            : $"[nexus-catalog] FAIL ({_fail})");
        return _fail;
    }

    // ── fixtures ─────────────────────────────────────────────────────────────────────────────────────────────────

    static JsonElement J(string json)
    {
        using var d = JsonDocument.Parse(json);
        return d.RootElement.Clone();
    }

    static string Q(string? s) => s is null ? "null" : JsonSerializer.Serialize(s);

    static string FileJson(int id, string name, string category, long date, string? version = "1.0", string? description = "")
        => "{\"fileId\":" + id + ",\"name\":" + Q(name) + ",\"version\":" + Q(version)
           + ",\"category\":\"" + category + "\",\"date\":" + date + ",\"description\":" + Q(description)
           + ",\"changelogText\":[]}";

    static string PageJson(int modId, string name, string? description, params string[] files)
        => "{\"mod\":{\"modId\":" + modId + ",\"name\":" + Q(name)
           + ",\"version\":\"1.0\",\"summary\":null,\"description\":" + Q(description)
           + ",\"author\":\"A\",\"category\":\"Patches\",\"status\":\"published\""
           + ",\"updatedAt\":null,\"createdAt\":null,\"tags\":[]"
           + ",\"modRequirements\":{\"nexusRequirements\":{\"nodes\":[]}}}"
           + ",\"modFiles\":[" + string.Join(",", files) + "]}";

    static JsonElement Page(int modId, string name, string? description, params string[] files)
        => J(PageJson(modId, name, description, files));

    /// <summary>A source the guard drives step by step: a queue of canned outcomes, an optional per-response delay,
    /// and a call counter so an assertion can say "this made no request" and mean it.</summary>
    sealed class ScriptedSource : INexusSource
    {
        readonly Queue<Func<int, SourceResult>> _queue = new();
        public int Calls;
        public TimeSpan ResponseDelay = TimeSpan.Zero;

        public ScriptedSource Ok(JsonElement data)
        {
            var clone = data;
            _queue.Enqueue(_ => new SourceResult(true, clone, null, TimeSpan.Zero));
            return this;
        }

        public ScriptedSource Fail(SourceFailureKind kind, string message, TimeSpan? retryAfter = null, int? status = null)
        {
            _queue.Enqueue(_ => new SourceResult(false, default, new SourceFailure(kind, message, retryAfter, status), TimeSpan.Zero));
            return this;
        }

        public async Task<SourceResult> FetchModDetailAsync(int modId, CancellationToken ct)
        {
            Calls++;
            if (ResponseDelay > TimeSpan.Zero) await Task.Delay(ResponseDelay, ct);
            if (_queue.Count == 0)
                return new SourceResult(false, default,
                    new SourceFailure(SourceFailureKind.Unreadable, "the guard's scripted source ran out of responses"), TimeSpan.Zero);
            return _queue.Dequeue()(modId);
        }
    }

    sealed class Harness
    {
        public DateTimeOffset Clock;
        public ScriptedSource Source = new();
        public NexusCatalogOptions Options = null!;
        public NexusCatalog Catalog = null!;
        public long SleptMs;
    }

    static Harness NewHarness(string dir, DateTimeOffset t0, int? budget = null, TimeSpan? lockWait = null)
    {
        var h = new Harness { Clock = t0 };
        h.Options = new NexusCatalogOptions
        {
            Dir = dir,
            Clock = () => h.Clock,
            Source = h.Source,
            RequestBudget = budget,
            LockWait = lockWait ?? TimeSpan.FromSeconds(1),
            // The waiting RULE is exercised; the wall time is not spent. What the catalogue reports as waitedMs is
            // the wait it intended, which is the number a caller's run log has to carry honestly.
            Delay = (d, _) => { h.SleptMs += (long)d.TotalMilliseconds; return Task.CompletedTask; },
        };
        h.Catalog = new NexusCatalog(h.Options);
        return h;
    }

    static readonly DateTimeOffset T0 = new(2026, 9, 12, 12, 0, 0, TimeSpan.Zero);

    // ── S1 — completeness (page 1001, clock fixed at T0) ─────────────────────────────────────────────────────────

    static void SequenceS1(string dir)
    {
        Console.WriteLine("\n S1 — completeness (page 1001, clock fixed at T0)");
        var h = NewHarness(dir, T0);
        var cat = h.Catalog;

        h.Source.Ok(Page(1001, "Empty Hub", "Nothing to see."));
        var r1 = cat.GetPageAsync(1001, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        Check(r1.Snapshot is { Files.Count: 0 } && r1.Provenance.State == PageState.Fresh && r1.RequestsAttempted == 1
              && r1.ServedFrom == "fetch",
            "S1.1 modFiles [] -> COMPLETE zero-file snapshot, state fresh, 1 request");
        Check(r1.Snapshot!.Completeness == "complete" && cat.Provenance(1001).LastAttempt is { Outcome: "complete" },
            "S1.1 last attempt reads complete");

        h.Source.Ok(J("""{"mod":{"modId":1001,"name":"Empty Hub"},"modFiles":null}"""));
        var r2 = cat.GetPageAsync(1001, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r2.Snapshot is { Files.Count: 0 } && r2.Provenance.State == PageState.Fresh
              && r2.Provenance.LastAttempt is { Outcome: "incomplete" } && r2.RequestsAttempted == 1,
            "S1.2 modFiles null -> INCOMPLETE, snapshot from S1.1 kept, last attempt incomplete");
        Check(cat.History(1001).Any(e => e.Kind == "incomplete"), "S1.2 an 'incomplete' history event is recorded");
        Check(Directory.GetFiles(Path.Combine(dir, "pages", "1001", "raw")).Length == 2,
            "S1.2 the incomplete observation is ARCHIVED as evidence (2 raw envelopes)");

        h.Source.Ok(J("""{"mod":{"modId":1001,"name":"Empty Hub"}}"""));
        var r3 = cat.GetPageAsync(1001, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r3.Snapshot is { Files.Count: 0 } && r3.Provenance.LastAttempt is { Outcome: "incomplete" },
            "S1.3 modFiles absent -> INCOMPLETE, snapshot kept");

        h.Source.Ok(J("""{"mod":{"modId":1001,"name":"Empty Hub"},"modFiles":{"nodes":[]}}"""));
        var r4 = cat.GetPageAsync(1001, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r4.Snapshot is { Files.Count: 0 } && r4.Provenance.LastAttempt is { Outcome: "incomplete" },
            "S1.4 modFiles an OBJECT -> INCOMPLETE, snapshot kept");

        h.Source.Fail(SourceFailureKind.NotFound, "Nexus Mods query error: Mod not found");
        var r5 = cat.GetPageAsync(1001, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r5.Provenance.State == PageState.Fresh && r5.Snapshot is not null
              && r5.Provenance.LastAttempt is { Outcome: "failed", Kind: "not-found" } && r5.RequestsAttempted == 1,
            "S1.5 GraphQL not-found -> snapshot NOT deleted, state fresh, last attempt failed(not-found)");

        h.Source.Ok(Page(1001, "Empty Hub", "Nothing to see.",
            FileJson(1, "A", "OPTIONAL", 1700000000),
            FileJson(2, "B", "MAIN", 1700000100),
            FileJson(3, "C", "OLD_VERSION", 1600000000, "0.9")));
        var r6 = cat.GetPageAsync(1001, RefreshMode.Force, default).GetAwaiter().GetResult();
        var byId = r6.Snapshot!.Files.ToDictionary(f => f.FileId);
        Check(r6.Snapshot.Files.Count == 3 && byId[1].Status == FileStatus.Live && byId[2].Status == FileStatus.Live
              && byId[3].Status == FileStatus.Retired,
            "S1.6 three files stored; OPTIONAL/MAIN live, OLD_VERSION retired");

        var s = cat.Search(new FileSearchQuery(new[] { new SearchTerm("A", Array.Empty<string>()) }, new[] { 1001 }));
        Check(s.Total == 1 && s.Hits[0].File.FileId == 1 && s.Coverage.Searched.Single().State == PageState.Fresh
              && s.Hits[0].PageNewestMainFileId == 2,
            "S1.7 search 'A' over [1001] -> 1 hit (file 1), coverage fresh, newest MAIN is 2");
        Check(s.LeadSentence == NexusCatalog.LeadSentence && s.LeadSentence.Length > 0,
            "S1.7 the fixed lead sentence is on the result");
        Check(h.Source.Calls == 6, "S1 the search made no request (6 source calls, all from steps 1-6)");
        cat.Dispose();
    }

    // ── S2 — freshness and requests (pages 2001/2002; the clock moves) ───────────────────────────────────────────

    static void SequenceS2(string dir)
    {
        Console.WriteLine("\n S2 — freshness, requests, backoff, coalescing, locking");
        var h = NewHarness(dir, T0);
        var cat = h.Catalog;

        var twoFiles = PageJson(2001, "Hub", "A page.",
            FileJson(10, "First", "MAIN", 1700000000),
            FileJson(11, "Second", "OPTIONAL", 1700000100));
        var envelope = J($$"""
            {"$comment":"guard fixture","readAt":"{{(T0 - TimeSpan.FromHours(48)):yyyy-MM-ddTHH:mm:ssZ}}",
             "readDate":"{{(T0 - TimeSpan.FromHours(48)):yyyy-MM-dd}}","modId":2001,"source":"guard","data":{{twoFiles}}}
            """);
        var imp = cat.Import(envelope, "guard fixture");
        var p1 = cat.Provenance(2001);
        Check(imp.Outcome == "imported" && p1.State == PageState.Stale && p1.FetchedAt == T0 - TimeSpan.FromHours(48)
              && p1.CheckedAt == T0 - TimeSpan.FromHours(48) && h.Source.Calls == 0,
            "S2.1 import readAt T0-48h -> stale, dates from the envelope, 0 requests");

        var r2 = cat.GetPageAsync(2001, RefreshMode.Offline, default).GetAwaiter().GetResult();
        Check(r2.Provenance.State == PageState.Stale && r2.RequestsAttempted == 0 && r2.ServedFrom == "snapshot",
            "S2.2 offline -> stale served from the snapshot, 0 requests");

        h.Source.Ok(J(twoFiles));
        var r3 = cat.GetPageAsync(2001, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        Check(r3.RequestsAttempted == 1 && r3.Snapshot!.CheckedAt == T0 && r3.Snapshot.FetchedAt == T0
              && r3.Snapshot.ContentUnchangedSince == T0 - TimeSpan.FromHours(48),
            "S2.3 ifStale, same content -> 1 request, checkedAt/fetchedAt now, contentUnchangedSince kept at T0-48h");
        Check(cat.History(2001).Any(e => e.Kind == "unchanged"), "S2.3 an 'unchanged' history event is recorded");

        h.Clock = T0 + TimeSpan.FromHours(1);
        var r4 = cat.GetPageAsync(2001, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        Check(r4.RequestsAttempted == 0 && r4.Provenance.State == PageState.Fresh,
            "S2.4 T0+1h ifStale -> fresh, 0 requests");

        h.Clock = T0 + TimeSpan.FromHours(25);
        h.Source.Ok(J(PageJson(2001, "Hub", "A page.",
            FileJson(10, "First", "MAIN", 1700000000),
            FileJson(11, "Second", "OPTIONAL", 1700000100, "1.1"))));
        var r5 = cat.GetPageAsync(2001, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        var changed = cat.History(2001).Where(e => e.Kind == "changed" && e.FileId == 11).ToList();
        Check(r5.RequestsAttempted == 1 && changed.Count == 1 && changed[0].Detail!.Contains("version"),
            "S2.5 T0+25h ifStale, changed content -> 1 request, a 'changed' event naming the version");
        Check(r5.Snapshot!.ContentUnchangedSince == h.Clock,
            "S2.5 contentUnchangedSince moves to the observation that changed the content");

        h.Clock = T0 + TimeSpan.FromHours(25) + TimeSpan.FromMinutes(1);
        h.Source.Ok(J(PageJson(2001, "Hub", "A page.",
            FileJson(10, "First", "MAIN", 1700000000),
            FileJson(11, "Second", "OPTIONAL", 1700000100, "1.1"))));
        var r6 = cat.GetPageAsync(2001, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r6.RequestsAttempted == 1 && r6.Snapshot!.CheckedAt == h.Clock,
            "S2.6 force on a FRESH page -> 1 request, checkedAt advances");
        var checkedAfter6 = r6.Snapshot!.CheckedAt;

        h.Clock = T0 + TimeSpan.FromHours(30);
        var imp7 = cat.Import(envelope, "guard fixture");
        var p7 = cat.Provenance(2001);
        Check(imp7.Outcome == "imported-older" && !imp7.Replaced && p7.CheckedAt == checkedAfter6
              && cat.Peek(2001)!.Files.Single(f => f.FileId == 11).Version == "1.1",
            "S2.7 re-import of the OLDER envelope -> imported-older, snapshot and checkedAt untouched");

        h.Clock = T0;
        h.Source.Fail(SourceFailureKind.NotFound, "Nexus Mods query error: Mod not found");
        var r8 = cat.GetPageAsync(2002, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        Check(r8.Provenance.State == PageState.Unavailable && r8.Provenance.StateDetail == "not-found"
              && r8.Snapshot is null && r8.RequestsAttempted == 1,
            "S2.8 2002 not-found with no snapshot -> unavailable(not-found), 1 request");

        h.Clock = T0 + TimeSpan.FromMinutes(30);
        var callsBefore9 = h.Source.Calls;
        var r9 = cat.GetPageAsync(2002, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        Check(r9.RequestsAttempted == 0 && h.Source.Calls == callsBefore9 && r9.Provenance.State == PageState.Unavailable,
            "S2.9 T0+30min, negative still current -> 0 requests");

        h.Clock = T0 + TimeSpan.FromMinutes(61);
        h.SleptMs = 0;
        h.Source.Fail(SourceFailureKind.RateLimited, "429", TimeSpan.FromSeconds(1), 429)
                .Fail(SourceFailureKind.RateLimited, "429 again, no Retry-After", null, 429)
                .Ok(Page(2002, "Second Hub", "Back.", FileJson(20, "Only", "MAIN", 1700000200)));
        var r10 = cat.GetPageAsync(2002, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        Check(r10.RequestsAttempted == 3 && r10.RequestsSucceeded == 1 && r10.WaitedMs == 9000
              && r10.Provenance.State == PageState.Fresh,
            "S2.10 T0+61min, 429(Retry-After 1s)/429(none)/200 -> 3 attempts, 1000+8000 ms waited, fresh");
        Check(h.SleptMs == 9000, "S2.10 the backoff went through the injectable delay (9000 ms of intended wait)");

        // The narrowed negative rule: only a server-STATED absence caches. A timeout says nothing about the page.
        h.Source.Fail(SourceFailureKind.Timeout, "timed out")
                .Fail(SourceFailureKind.Timeout, "timed out")
                .Fail(SourceFailureKind.Timeout, "timed out");
        var rT = cat.GetPageAsync(2003, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        Check(rT.Provenance.State == PageState.Miss && rT.Provenance.LastAttempt is { Outcome: "failed", Kind: "timeout" }
              && rT.RequestsAttempted == 3,
            "S2.10b a TRANSIENT failure with no snapshot -> still miss (no negative period), failure annotated");

        h.Clock = T0 + TimeSpan.FromMinutes(62);
        using (var spent = new NexusCatalog(new NexusCatalogOptions
        {
            Dir = dir, Clock = () => h.Clock, Source = h.Source, RequestBudget = 0,
            LockWait = TimeSpan.FromSeconds(1), Delay = (_, _) => Task.CompletedTask,
        }))
        {
            var callsBefore11 = h.Source.Calls;
            var r11 = spent.GetPageAsync(2002, RefreshMode.Force, default).GetAwaiter().GetResult();
            Check(r11.RequestsAttempted == 0 && h.Source.Calls == callsBefore11
                  && r11.Provenance.LastAttempt is { Outcome: "failed", Kind: "budget-exhausted" }
                  && r11.Snapshot is not null,
                "S2.11 force with the budget at 0 -> no request made, failed(budget-exhausted), snapshot still served");
        }

        var callsBefore12 = h.Source.Calls;
        var s12 = cat.Search(new FileSearchQuery(new[] { new SearchTerm("Only", Array.Empty<string>()) }, new[] { 2001, 2002 }));
        Check(h.Source.Calls == callsBefore12 && s12.Total == 1,
            "S2.12 a search over [2001, 2002] makes ZERO requests");

        // T0+50h: 2001 was last checked at T0+25h01m, so it is genuinely stale here and an ifStale call does fetch.
        h.Clock = T0 + TimeSpan.FromHours(50);
        h.Source.ResponseDelay = TimeSpan.FromMilliseconds(200);
        h.Source.Ok(J(PageJson(2001, "Hub", "A page.",
            FileJson(10, "First", "MAIN", 1700000000),
            FileJson(11, "Second", "OPTIONAL", 1700000100, "1.1"))));
        var callsBefore13 = h.Source.Calls;
        var t13a = cat.GetPageAsync(2001, RefreshMode.IfStale, default);
        var t13b = cat.GetPageAsync(2001, RefreshMode.IfStale, default);
        Task.WaitAll(t13a, t13b);
        var primary = t13a.Result.Coalesced ? t13b.Result : t13a.Result;
        var sharer = t13a.Result.Coalesced ? t13a.Result : t13b.Result;
        Check(primary.RequestsAttempted == 1 && !primary.Coalesced && sharer.RequestsAttempted == 0 && sharer.Coalesced
              && h.Source.Calls == callsBefore13 + 1,
            "S2.13 T0+50h, two concurrent ifStale calls on a stale page -> ONE attempt, the sharer reports coalesced");
        h.Source.ResponseDelay = TimeSpan.Zero;

        // S2.14: the page's lock is held by another writer. The wait is bounded, nothing is fetched, and what the
        // store already has is served with the reason named.
        Directory.CreateDirectory(Path.Combine(dir, "locks"));
        var lockPath = Path.Combine(dir, "locks", "2001.lock");
        using (new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var callsBefore14 = h.Source.Calls;
            var r14 = cat.GetPageAsync(2001, RefreshMode.Force, default).GetAwaiter().GetResult();
            Check(r14.RequestsAttempted == 0 && h.Source.Calls == callsBefore14 && r14.Snapshot is not null
                  && r14.Provenance.Note is { } n && n.Contains("locked-by-another-writer"),
                "S2.14 T0+50h, the lock is HELD -> bounded wait, locked-by-another-writer, 0 requests, snapshot served");
        }

        // D1's "a failure never advances checkedAt": a stale page whose refresh fails stays stale, with the failure
        // visible beside it. Not one of the oracle's numbered steps — the rule had no arm without it.
        h.Clock = T0;
        var env4 = J("{\"$comment\":\"guard fixture\",\"readAt\":\"" + (T0 - TimeSpan.FromHours(48)).ToString("yyyy-MM-ddTHH:mm:ssZ")
                     + "\",\"readDate\":\"" + (T0 - TimeSpan.FromHours(48)).ToString("yyyy-MM-dd")
                     + "\",\"modId\":2004,\"source\":\"guard\",\"data\":"
                     + PageJson(2004, "Stale Hub", "A page.", FileJson(40, "Only", "MAIN", 1700000300)) + "}");
        cat.Import(env4, "guard fixture");
        var checkedBefore = cat.Peek(2004)!.CheckedAt;
        h.Source.Fail(SourceFailureKind.HttpError, "HTTP 503", null, 503)
                .Fail(SourceFailureKind.HttpError, "HTTP 503", null, 503)
                .Fail(SourceFailureKind.HttpError, "HTTP 503", null, 503);
        var rStale = cat.GetPageAsync(2004, RefreshMode.IfStale, default).GetAwaiter().GetResult();
        Check(rStale.Provenance.State == PageState.Stale && cat.Peek(2004)!.CheckedAt == checkedBefore
              && rStale.Provenance.LastAttempt is { Outcome: "failed", Kind: "http-error" } && rStale.RequestsAttempted == 3,
            "S2.15 a failed refresh on a STALE page -> still stale, checkedAt unmoved, the failure annotated");

        var callsBefore16 = h.Source.Calls;
        var s16 = cat.Search(new FileSearchQuery(new[] { new SearchTerm("Only", Array.Empty<string>()) }, new[] { 2004 }));
        Check(h.Source.Calls == callsBefore16 && s16.Total == 1
              && s16.Coverage.Searched.Single().State == PageState.Stale && s16.Coverage.Searched.Single().Age > TimeSpan.Zero,
            "S2.16 a search over a STALE page serves it LABELLED stale with its age, and makes no request");

        cat.Dispose();
    }

    // ── S3 — change and removal (pages 3003 / 3004) ──────────────────────────────────────────────────────────────

    static void SequenceS3(string dir)
    {
        Console.WriteLine("\n S3 — change, removal and restoration");
        var h = NewHarness(dir, T0);
        var cat = h.Catalog;
        const long d1 = 1700000000, d2 = 1700000100, d3 = 1700000200;

        h.Source.Ok(Page(3003, "Patch Hub", "Use this patch.",
            FileJson(1, "A", "OPTIONAL", d1), FileJson(2, "B", "OPTIONAL", d1), FileJson(3, "C", "MAIN", d2, "2.0")));
        cat.GetPageAsync(3003, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(cat.Peek(3003)!.Files.Count == 3 && cat.Peek(3003)!.DescriptionRaw == "Use this patch.",
            "S3.1 three files stored; the description is kept as the source gave it");

        var t1 = T0 + TimeSpan.FromHours(48);
        h.Clock = t1;
        h.Source.Ok(Page(3003, "Patch Hub",
            "Please use the patch at https://www.nexusmods.com/skyrimspecialedition/mods/424242 instead of this one! Thanks.",
            FileJson(1, "A", "OLD_VERSION", d1), FileJson(3, "C", "MAIN", d2, "2.0"), FileJson(4, "D", "OPTIONAL", d3)));
        var r2 = cat.GetPageAsync(3003, RefreshMode.Force, default).GetAwaiter().GetResult();
        var files2 = r2.Snapshot!.Files.ToDictionary(f => f.FileId);
        var hist2 = cat.History(3003).Where(e => e.At == t1).ToList();
        Check(files2[1].Status == FileStatus.Retired && files2[2].Status == FileStatus.Removed
              && files2[4].Status == FileStatus.Live && r2.Snapshot.Files.Count == 4,
            "S3.2 A retired (OPTIONAL->OLD_VERSION), B KEPT as removed, D added");
        Check(hist2.Any(e => e.Kind == "changed" && e.FileId == 1 && e.Detail!.Contains("OPTIONAL -> OLD_VERSION"))
              && hist2.Any(e => e.Kind == "removed" && e.FileId == 2 && e.Detail!.Contains("absent since"))
              && hist2.Any(e => e.Kind == "added" && e.FileId == 4),
            "S3.2 history: changed(1) naming the category, removed(2) with the 'absent since' detail, added(4)");
        Check(r2.Snapshot.DescriptionRaw!.EndsWith("instead of this one! Thanks.", StringComparison.Ordinal)
              && !File.ReadAllText(Path.Combine(dir, "pages", "3003", "snapshot.json")).Contains("\"relations\""),
            "S3.2 the changed description is stored whole, and nothing is derived from its wording");
        Check(files2[2].RemovedSeenAt == t1 && files2[2].LastSeenAt == T0,
            "S3.2 the removed row carries removedSeenAt = this observation and lastSeenAt = the prior fetch");

        var t2 = t1 + TimeSpan.FromHours(48);
        h.Clock = t2;
        h.Source.Ok(J("""{"mod":{"modId":3003,"name":"Patch Hub"}}"""));
        var r3 = cat.GetPageAsync(3003, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r3.Snapshot!.Files.Count == 4 && r3.Snapshot.Files.Single(f => f.FileId == 4).Status == FileStatus.Live
              && r3.Provenance.LastAttempt is { Outcome: "incomplete" },
            "S3.3 an INCOMPLETE observation removes NOTHING; the four rows stand, last attempt incomplete");

        var t3 = t2 + TimeSpan.FromHours(48);
        h.Clock = t3;
        h.Source.Ok(Page(3003, "Patch Hub", "Back to normal.",
            FileJson(1, "A", "OLD_VERSION", d1), FileJson(3, "C", "MAIN", d2, "2.0"),
            FileJson(4, "D", "OPTIONAL", d3), FileJson(2, "B", "OPTIONAL", d1)));
        var r4 = cat.GetPageAsync(3003, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r4.Snapshot!.Files.Single(f => f.FileId == 2).Status == FileStatus.Live
              && cat.History(3003).Any(e => e.Kind == "restored" && e.FileId == 2),
            "S3.4 B is back -> status live again and a 'restored' history event");

        h.Source.Ok(Page(3004, "Lineage Hub", "No statements here.",
            FileJson(10, "P - Q Patch", "OLD_VERSION", d1),
            FileJson(11, "P - Q Patch", "OPTIONAL", d2),
            FileJson(12, "Big Main", "MAIN", d3, "3.0")));
        cat.GetPageAsync(3004, RefreshMode.Force, default).GetAwaiter().GetResult();
        var sl = cat.Search(new FileSearchQuery(new[] { new SearchTerm("Q", Array.Empty<string>()) }, new[] { 3004 }));
        var hit10 = sl.Hits.FirstOrDefault(x => x.File.FileId == 10);
        Check(sl.Total == 2 && hit10 is not null && hit10.SameNameLineage.SequenceEqual(new[] { 10, 11 })
              && hit10.PageNewestMainFileId == 12 && !hit10.SameNameLineage.Contains(12),
            "S3.5 lineage of 10 is [10, 11] by date; the newest MAIN (12) is reported SEPARATELY and is in no lineage");
        Check(sl.Hits[0].File.FileId == 11 && sl.Hits[1].File.FileId == 10,
            "S3.5 order: the live member (11) before the retired one (10)");
        Check(hit10!.MatchedSegments.SequenceEqual(new[] { "Q Patch" }) && hit10.OtherMentions.SequenceEqual(new[] { "P" }),
            "S3.5 name segments of 'P - Q Patch': 'Q Patch' matched, 'P' reported as an other mention");
        cat.Dispose();
    }

    // ── S4 — corruption, schema and an interrupted write (page 4004) ─────────────────────────────────────────────

    static void SequenceS4(string dir)
    {
        Console.WriteLine("\n S4 — corruption, unknown schema, interrupted write");
        var h = NewHarness(dir, T0);
        var cat = h.Catalog;

        h.Source.Ok(Page(4004, "Fragile", "A page.", FileJson(1, "One", "MAIN", 1700000000)));
        cat.GetPageAsync(4004, RefreshMode.Force, default).GetAwaiter().GetResult();
        var snapPath = Path.Combine(dir, "pages", "4004", "snapshot.json");
        File.WriteAllText(snapPath, "{not json");
        cat.Dispose();

        var h2 = NewHarness(dir, T0);
        var r1 = h2.Catalog.GetPageAsync(4004, RefreshMode.Offline, default).GetAwaiter().GetResult();
        var movedFiles = Directory.GetFiles(Path.Combine(dir, "pages", "4004"), "snapshot.corrupt-*.json");
        Check(r1.Provenance.State == PageState.Miss && r1.Snapshot is null && movedFiles.Length == 1
              && r1.Provenance.Note is { } n1 && n1.Contains(Path.GetFileName(movedFiles[0])),
            "S4.1 a corrupt snapshot -> moved to snapshot.corrupt-<utc>.json, state miss, the note NAMES the file");
        Check(!File.Exists(snapPath) && h2.Catalog.History(4004).Any(e => e.Kind == "corrupt-moved"),
            "S4.1 the corrupt file is moved, not deleted, and the move is in the history");
        h2.Catalog.Dispose();

        // Unknown schema: refused by name, file untouched.
        var dir2 = dir + "-schema";
        var h3 = NewHarness(dir2, T0);
        Directory.CreateDirectory(Path.Combine(dir2, "pages", "4004"));
        var future = Path.Combine(dir2, "pages", "4004", "snapshot.json");
        File.WriteAllText(future, """{"schemaVersion":2,"modId":4004,"name":"From the future"}""");
        var before = File.ReadAllText(future);
        var r2 = h3.Catalog.GetPageAsync(4004, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r2.Provenance.State == PageState.UnsupportedSchema && r2.Provenance.StateDetail == "2"
              && r2.Provenance.Note!.Contains("schema 2") && r2.RequestsAttempted == 0,
            "S4.2 schemaVersion 2 -> unsupported-schema, refused by name, not even a force fetch");
        Check(File.ReadAllText(future) == before && !Directory.GetFiles(Path.Combine(dir2, "pages", "4004")).Any(f => f.Contains("corrupt")),
            "S4.2 the unknown-schema file is left UNTOUCHED (not moved, not rebuilt)");
        h3.Catalog.Dispose();

        // An interrupted store write: the raw is on disk, the previous snapshot is still what the page serves.
        var dir3 = dir + "-fault";
        var h4 = NewHarness(dir3, T0);
        h4.Source.Ok(Page(4004, "Fragile", "A page.", FileJson(1, "One", "MAIN", 1700000000)));
        h4.Catalog.GetPageAsync(4004, RefreshMode.Force, default).GetAwaiter().GetResult();
        var goodHash = h4.Catalog.Peek(4004)!.ContentHash;
        h4.Clock = T0 + TimeSpan.FromHours(48);
        h4.Source.Ok(Page(4004, "Fragile", "A page.",
            FileJson(1, "One", "MAIN", 1700000000), FileJson(2, "Two", "OPTIONAL", 1700000100)));
        h4.Options.FaultInjection = stage => { if (stage == "snapshot") throw new IOException("the guard's fault seam"); };
        var r3 = h4.Catalog.GetPageAsync(4004, RefreshMode.Force, default).GetAwaiter().GetResult();
        h4.Options.FaultInjection = null;
        var rawCount = Directory.GetFiles(Path.Combine(dir3, "pages", "4004", "raw")).Length;
        Check(rawCount == 2 && h4.Catalog.Peek(4004)!.ContentHash == goodHash && h4.Catalog.Peek(4004)!.Files.Count == 1,
            "S4.3 the snapshot write failed -> the raw observation IS archived and the previous snapshot is current");
        Check(r3.Provenance.Note is { } n3 && n3.Contains("store write failed") && r3.Snapshot!.Files.Count == 1,
            "S4.3 the failure is NAMED in the provenance, never a silent success");
        var r3b = h4.Catalog.GetPageAsync(4004, RefreshMode.Offline, default).GetAwaiter().GetResult();
        Check(r3b.Snapshot!.Files.Count == 1, "S4.3 a later offline read serves the previous snapshot");
        h4.Catalog.Dispose();
    }

    // ── the HTTP source's failure classification (no network: a stub handler) ────────────────────────────────────

    sealed class StubHandler : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = "{}";
        public string? RetryAfter;
        public Exception? Throw;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Throw is not null) throw Throw;
            var resp = new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
            if (RetryAfter is not null) resp.Headers.TryAddWithoutValidation("Retry-After", RetryAfter);
            return Task.FromResult(resp);
        }
    }

    static SourceFailureKind? Classify(Action<StubHandler> set)
    {
        var stub = new StubHandler();
        set(stub);
        using var http = new HttpClient(stub);
        var src = new LiveSource(http, TimeSpan.Zero);
        var r = src.FetchModDetailAsync(1704, default).GetAwaiter().GetResult();
        return r.Ok ? null : r.Failure!.Kind;
    }

    static void SourceClassification()
    {
        Console.WriteLine("\n source classification — every failure named, no exception escapes");
        Check(Classify(s => { s.Status = (HttpStatusCode)429; s.Body = "{}"; s.RetryAfter = "7"; }) == SourceFailureKind.RateLimited,
            "429 -> rate-limited");
        var stub = new StubHandler { Status = (HttpStatusCode)429, RetryAfter = "7" };
        using (var http = new HttpClient(stub))
        {
            var f = new LiveSource(http, TimeSpan.Zero).FetchModDetailAsync(1, default).GetAwaiter().GetResult().Failure!;
            Check(f.RetryAfter == TimeSpan.FromSeconds(7) && f.HttpStatus == 429, "429 -> Retry-After parsed as 7 s");
        }
        Check(Classify(s => s.Status = HttpStatusCode.InternalServerError) == SourceFailureKind.HttpError, "500 -> http-error");
        Check(Classify(s => s.Body = "not json at all") == SourceFailureKind.Unreadable, "an unparseable body -> unreadable");
        Check(Classify(s => s.Body = """{"errors":[{"message":"Mod not found"}],"data":{"mod":null}}""") == SourceFailureKind.NotFound,
            "a 'not found' GraphQL error -> not-found");
        Check(Classify(s => s.Body = """{"errors":[{"message":"Cannot query field 'x'"}]}""") == SourceFailureKind.GraphQlError,
            "another GraphQL error -> graphql-error");
        Check(Classify(s => s.Body = """{"errors":[{"message":"boom"}],"data":{"mod":null}}""") == SourceFailureKind.NotFound,
            "a null 'mod' alongside errors -> not-found");
        Check(Classify(s => s.Throw = new HttpRequestException("no route")) == SourceFailureKind.Offline, "no route -> offline");
        Check(Classify(s => s.Body = """{"data":{"mod":{"modId":1704},"modFiles":[]}}""") is null, "a well-formed response -> ok");
        Check(LiveSource.ModDetailQuery.Contains("sizeInBytes") && LiveSource.ModDetailQuery.Contains("primary")
              && LiveSource.ModDetailQuery.Contains("uid") && LiveSource.ModDetailQuery.Contains("changelogText"),
            "the ModDetail query asks for sizeInBytes, primary and uid on modFiles");
    }

    // ── the source's REMOVED category (D2, amended) ──────────────────────────────────────────────────────────────

    static void RemovedCategory(string dir)
    {
        Console.WriteLine("\n D2 amended — the source's own REMOVED category");
        var h = NewHarness(dir, T0);
        var cat = h.Catalog;
        h.Source.Ok(Page(5005, "Mixed Hub", "A page.",
            FileJson(1, "Widget Patch", "OPTIONAL", 1700000200),
            FileJson(2, "Widget Patch", "REMOVED", 1700000100),
            FileJson(3, "Odd One", "SOMETHING_NEW", 1700000300)));
        var r = cat.GetPageAsync(5005, RefreshMode.Force, default).GetAwaiter().GetResult();
        var f = r.Snapshot!.Files.ToDictionary(x => x.FileId);
        Check(f[2].Status == FileStatus.Removed && f[2].Category == "REMOVED" && f[2].RemovedSeenAt == T0,
            "a REMOVED-category file is status removed, category stored verbatim, removedSeenAt = this observation");
        Check(f[3].Status == FileStatus.Live && f[3].Category == "SOMETHING_NEW"
              && r.Provenance.Note is { } note && note.Contains("unknown category 'SOMETHING_NEW'"),
            "a category outside the seven -> stored verbatim, treated as live, NOTED on the page");

        h.Clock = T0 + TimeSpan.FromHours(48);
        h.Source.Ok(Page(5005, "Mixed Hub", "A page.",
            FileJson(1, "Widget Patch", "OPTIONAL", 1700000200),
            FileJson(2, "Widget Patch", "REMOVED", 1700000100),
            FileJson(3, "Odd One", "SOMETHING_NEW", 1700000300)));
        var r2 = cat.GetPageAsync(5005, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r2.Snapshot!.Files.Single(x => x.FileId == 2).RemovedSeenAt == T0,
            "a second observation keeps the FIRST removedSeenAt, not today's");

        var s = cat.Search(new FileSearchQuery(new[] { new SearchTerm("Widget", Array.Empty<string>()) }, new[] { 5005 }));
        Check(s.Total == 2 && s.Hits[0].File.FileId == 1 && s.Hits[1].File.FileId == 2,
            "ordering: the live member before the removed one");
        Check(s.Hits[0].SameNameLineage.SequenceEqual(new[] { 2, 1 }),
            "the lineage includes the removed member, ordered by date");
        cat.Dispose();
    }

    // ── the per-call request ceiling ─────────────────────────────────────────────────────────────────────────────

    static void PerCallBudget(string dir)
    {
        Console.WriteLine("\n per-call request ceiling");
        var h = NewHarness(dir, T0);
        h.Source.Fail(SourceFailureKind.RateLimited, "429", TimeSpan.FromSeconds(1), 429)
                .Ok(Page(6006, "Budgeted", "A page.", FileJson(1, "One", "MAIN", 1700000000)));
        var r = h.Catalog.GetPageAsync(6006, RefreshMode.Force, default, requestBudget: 1).GetAwaiter().GetResult();
        Check(r.RequestsAttempted == 1 && h.Source.Calls == 1 && r.Snapshot is null
              && r.Provenance.LastAttempt is { Kind: "budget-exhausted" },
            "requestBudget 1 on a page needing two attempts -> one attempt, the second refused, snapshot untouched");
        Check(h.Catalog.BudgetRemaining is null,
            "a per-call ceiling does not consume an instance ceiling that was never set");
        h.Catalog.Dispose();
    }

    // ── a page larger than any display cap ───────────────────────────────────────────────────────────────────────

    static void BigSyntheticPage(string dir)
    {
        Console.WriteLine("\n a 300-file page: stored whole, reachable by paging");
        var h = NewHarness(dir, T0);
        var files = Enumerable.Range(1, 300)
            .Select(i => FileJson(1000 + i, $"Bulk Patch {i:D3} - Filler", i % 7 == 0 ? "OLD_VERSION" : "OPTIONAL", 1700000000 + i))
            .ToArray();
        h.Source.Ok(Page(7007, "Big Hub", "A page.", files));
        var r = h.Catalog.GetPageAsync(7007, RefreshMode.Force, default).GetAwaiter().GetResult();
        Check(r.Snapshot!.Files.Count == 300, "all 300 files are stored (nothing is capped on the way in)");

        var q = new FileSearchQuery(new[] { new SearchTerm("Bulk Patch", Array.Empty<string>()) }, new[] { 7007 }, Offset: 0, Limit: 200);
        var p1 = h.Catalog.Search(q);
        Check(p1.Total == 300 && p1.Returned == 200 && p1.Remaining == 100 && p1.Limit == 200,
            "page 1 of a 300-hit search: total 300, returned 200, remaining 100");
        var p2 = h.Catalog.Search(q with { Offset = 200, SnapshotToken = p1.SnapshotToken });
        Check(!p2.Refused && p2.Returned == 100 && p2.Remaining == 0 && p2.SnapshotToken == p1.SnapshotToken,
            "page 2 with the token from page 1: served, 100 rows, the token is stable");
        Check(p1.Hits.Select(x => x.File.FileId).Intersect(p2.Hits.Select(x => x.File.FileId)).Count() == 0,
            "the two pages do not overlap");
        var over = h.Catalog.Search(q with { Limit = 300 });
        Check(over.Limit == NexusCatalog.MaxSearchLimit && over.Returned == NexusCatalog.MaxSearchLimit,
            "a limit above the maximum is clamped and the clamp is VISIBLE in the result's own limit");
        var refused = h.Catalog.Search(q with { Offset = 200, SnapshotToken = "0000000000000000000000000000000000000000" });
        Check(refused.Refused && refused.RefusalReason!.Contains("restart from offset 0"),
            "a stale snapshot token is REFUSED by name, never served over a moved list");
        Check(h.Catalog.Search(q with { Terms = new[] { new SearchTerm("ulk Patc", Array.Empty<string>()) } }).Total == 0,
            "token boundaries: 'ulk Patc' matches nothing, though it is a substring of every name");
        Check(h.Catalog.Search(q with { Terms = new[] { new SearchTerm("atch", Array.Empty<string>()) } }).Total == 0,
            "token boundaries: 'atch' matches nothing - the LEADING edge alone rejects it");
        Check(h.Catalog.Search(q with { Terms = new[] { new SearchTerm("Bulk Pat", Array.Empty<string>()) } }).Total == 0,
            "token boundaries: 'Bulk Pat' matches nothing - the TRAILING edge alone rejects it");
        h.Catalog.Dispose();
    }

    static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    /// <summary>D2 amended: a lineage groups names that are equal under the SEARCH normalisation, so an author's
    /// change of punctuation between two uploads does not split one variant line into two.</summary>
    static void LooseLineage(string dir)
    {
        Console.WriteLine("\n lineage keys under the search normalisation");
        var h = NewHarness(dir, T0);
        var cat = h.Catalog;
        h.Source.Ok(Page(9009, "Punctuated", "A page.",
            FileJson(1, "Ps Patch", "OLD_VERSION", 1700000000),
            FileJson(2, "P's Patch", "OPTIONAL", 1700000100),
            FileJson(3, "Other Patch", "MAIN", 1700000200, "2.0")));
        cat.GetPageAsync(9009, RefreshMode.Force, default).GetAwaiter().GetResult();
        var hits = cat.Search(new FileSearchQuery(new[] { new SearchTerm("Ps Patch", Array.Empty<string>()) }, new[] { 9009 }));
        Check(hits.Total == 2 && hits.Hits.All(x => x.SameNameLineage.SequenceEqual(new[] { 1, 2 })),
            "lineage: 'P's Patch' and 'Ps Patch' are ONE lineage of two, reported for both spellings");
        Check(NexusCatalog.NormalizeForSearch("P's Patch") == NexusCatalog.NormalizeForSearch("Ps Patch"),
            "lineage: the key is the search normalisation, and the two spellings normalise alike");
        Check(hits.Hits.All(x => !x.SameNameLineage.Contains(3)),
            "lineage: a differently named file (the newest MAIN) is still in nobody's lineage");
        cat.Dispose();
    }

    /// <summary>A caller that already holds a response records it: the catalogue treats it as its own completed
    /// fetch, minus the request it never made.</summary>
    static void RecordedObservations(string dir)
    {
        Console.WriteLine("\n RecordObservation - a live observation the caller already holds");
        var h = NewHarness(dir, T0);
        var cat = h.Catalog;

        h.Source.Ok(Page(9100, "Recorded", "A page.", FileJson(1, "One", "MAIN", 1700000000)));
        cat.GetPageAsync(9100, RefreshMode.Force, default).GetAwaiter().GetResult();
        var callsAfterSeed = h.Source.Calls;

        var later = T0 + TimeSpan.FromHours(48);
        var rec = cat.RecordObservation(9100, Page(9100, "Recorded", "A page.",
            FileJson(1, "One", "MAIN", 1700000000), FileJson(2, "Two", "OPTIONAL", 1700000100)),
            later, "2026-09-14", "a caller's own page read");
        Check(rec.ServedFrom == "fetch" && rec.Snapshot!.Files.Count == 2 && rec.Snapshot.CheckedAt == later
              && rec.Snapshot.FetchedAt == later && rec.Snapshot.ReadDate == "2026-09-14"
              && h.Source.Calls == callsAfterSeed,
            "RecordObservation: applied as a FRESH check (checkedAt = fetchedAt = readAt), and the catalogue made no request");
        Check(rec.RequestsAttempted == 1 && cat.Provenance(9100).LastAttempt is { Outcome: "complete", Requests: 1 },
            "RecordObservation: an attempts line with outcome complete and requests 1");
        Check(cat.History(9100).Any(e => e.Kind == "fetched" && e.At == later)
              && cat.History(9100).Any(e => e.Kind == "added" && e.FileId == 2),
            "RecordObservation: the history records the observation and the added file");
        Check(Directory.GetFiles(Path.Combine(dir, "pages", "9100", "raw")).Length == 2,
            "RecordObservation: the raw envelope is archived");

        var incomplete = cat.RecordObservation(9100, J("{\"mod\":{\"modId\":9100,\"name\":\"Recorded\"}}"),
            later + TimeSpan.FromHours(1), "2026-09-14", "a caller's own page read");
        Check(incomplete.Snapshot!.Files.Count == 2
              && incomplete.Provenance.LastAttempt is { Outcome: "incomplete" }
              && incomplete.Provenance.Note!.Contains("recorded observation is incomplete"),
            "RecordObservation: an INCOMPLETE observation is archived and annotated, and changes nothing");

        var older = cat.RecordObservation(9100, Page(9100, "Recorded", "A page.", FileJson(1, "One", "MAIN", 1700000000)),
            T0 - TimeSpan.FromHours(1), "2026-09-10", "a caller's own page read");
        Check(older.Snapshot!.Files.Count == 2 && older.Provenance.Note!.Contains("recorded-older")
              && cat.History(9100).Any(e => e.Kind == "recorded-older"),
            "RecordObservation: an observation OLDER than the snapshot is refused by name (recorded-older)");

        using (var spent = new NexusCatalog(new NexusCatalogOptions
        {
            Dir = dir, Clock = () => h.Clock, Source = h.Source, RequestBudget = 0,
            LockWait = TimeSpan.FromSeconds(1), Delay = (_, _) => Task.CompletedTask,
        }))
        {
            var r = spent.RecordObservation(9101, Page(9101, "Budgeted", "A page.", FileJson(1, "One", "MAIN", 1700000000)),
                later, "2026-09-14", "a caller's own page read");
            Check(r.Snapshot is { Files.Count: 1 } && spent.BudgetRemaining == 0,
                "RecordObservation: a spent request budget does not block it - the request was the caller's");
        }
        cat.Dispose();
    }

    /// <summary>How many variant lines a real page actually has, once the lineage key folds punctuation.</summary>
    static void ReportLineages(NexusCatalog cat, int modId)
    {
        var snap = cat.Peek(modId);
        if (snap is null) return;
        var groups = snap.Files
            .GroupBy(f => NexusCatalog.NormalizeForSearch(f.Name), StringComparer.Ordinal)
            .Select(g => (Key: g.Key, Count: g.Count(), Spellings: g.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count()))
            .ToList();
        var largest = groups.OrderByDescending(g => g.Count).ThenBy(g => g.Key, StringComparer.Ordinal).First();
        Info($"page {modId}: {snap.Files.Count} files in {groups.Count} lineage(s); "
             + $"{groups.Count(g => g.Count > 1)} lineage(s) have more than one member; "
             + $"{groups.Count(g => g.Spellings > 1)} merge more than one raw spelling");
        Info($"page {modId}: the largest lineage has {largest.Count} member(s) across {largest.Spellings} raw "
             + $"spelling(s) - " + Trim(largest.Key, 70));
    }

    /// <summary>A second, LATER observation of two real pages, taken through the finished tool with the widened query
    /// (sizeInBytes / primary / uid) and, on 57714, a download counter that had ticked between the two reads. Nothing
    /// a reader would act on changed, so nothing about "last changed" may move — that is the whole reason the change
    /// signal hashes substance rather than the response. No network: both observations are archived envelopes.</summary>
    static void LiveObservations(NexusCatalog cat, Func<int, string?> find)
    {
        foreach (var modId in new[] { 45485, 57714 })
        {
            var live = find(-modId);   // a negative id asks the caller's lookup for live-page-<id>.json
            if (live is null) { Skip($"live-page-{modId}.json not found - SKIP, not FAIL."); continue; }

            var before = cat.Peek(modId)!;
            var query = new FileSearchQuery(new[] { new SearchTerm("Patch", Array.Empty<string>()) }, new[] { modId });
            var tokenBefore = cat.Search(query).SnapshotToken;

            // 45485 goes through Import (an archived envelope); 57714 through RecordObservation (a caller that
            // already holds the response). Both are the widened shape over an old-shape snapshot.
            string outcome;
            if (modId == 45485)
            {
                outcome = cat.ImportFile(live).Outcome;
            }
            else
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(live));
                var root = doc.RootElement;
                var readAt = DateTimeOffset.Parse(root.GetProperty("readAt").GetString()!).ToUniversalTime();
                var readDate = root.TryGetProperty("readDate", out var rd) && rd.ValueKind == JsonValueKind.String
                    ? rd.GetString()! : readAt.ToString("yyyy-MM-dd");
                var r = cat.RecordObservation(modId, root.GetProperty("data").Clone(), readAt, readDate, "a caller's own page read");
                outcome = r.ServedFrom == "fetch" ? "imported" : "refused";
                Check(r.RequestsAttempted == 1 && cat.Provenance(modId).LastAttempt is { Outcome: "complete", Requests: 1 },
                    $"live {modId}: RECORDED through RecordObservation - one attempt, outcome complete");
            }
            var after = cat.Peek(modId)!;
            var tokenAfter = cat.Search(query).SnapshotToken;

            Info($"live {modId}: fetchedAt {after.FetchedAt:yyyy-MM-ddTHH:mm:ssZ}, "
                 + $"contentUnchangedSince {after.ContentUnchangedSince:yyyy-MM-ddTHH:mm:ssZ}, "
                 + $"contentHash {before.ContentHash[..12]} -> {after.ContentHash[..12]}, "
                 + $"substanceHash {before.SubstanceHash[..12]} -> {after.SubstanceHash[..12]}, "
                 + $"token {tokenBefore[..12]} -> {tokenAfter[..12]}");
            Check(outcome == "imported" && after.FetchedAt > before.FetchedAt,
                $"live {modId}: the later observation is applied (it IS newer)");
            Check(after.ContentHash != before.ContentHash,
                $"live {modId}: the RAW identity changed (the widened query, and a counter on 57714)");
            Check(after.SubstanceHash == before.SubstanceHash,
                $"live {modId}: the SUBSTANCE hash did NOT change");
            Check(after.ContentUnchangedSince == before.FetchedAt,
                $"live {modId}: contentUnchangedSince stays at the older envelope's readAt");
            Check(cat.History(modId).Any(e => e.Kind == "unchanged" && e.At == after.FetchedAt),
                $"live {modId}: the history records the import as 'unchanged'");
            Check(tokenAfter == tokenBefore, $"live {modId}: the paging token is unchanged");
        }
    }

    /// <summary>The same distinction on synthetic data, where the one differing field can be named exactly.</summary>
    static void SubstanceVsCounters(string dir)
    {
        Console.WriteLine("\n substance vs counters - what counts as a change");
        var h = NewHarness(dir, T0);
        var cat = h.Catalog;
        string PageWithDownloads(int downloads, string version) =>
            "{\"mod\":{\"modId\":8008,\"name\":\"Counted\",\"version\":\"1.0\",\"description\":\"A page.\""
            + ",\"endorsements\":12,\"downloads\":" + downloads + ",\"tags\":[]"
            + ",\"modRequirements\":{\"nexusRequirements\":{\"nodes\":[]}}}"
            + ",\"modFiles\":[" + FileJson(1, "One", "MAIN", 1700000000, version) + "]}";

        h.Source.Ok(J(PageWithDownloads(1000, "1.0")));
        cat.GetPageAsync(8008, RefreshMode.Force, default).GetAwaiter().GetResult();
        var first = cat.Peek(8008)!;

        h.Clock = T0 + TimeSpan.FromHours(48);
        h.Source.Ok(J(PageWithDownloads(1001, "1.0")));
        cat.GetPageAsync(8008, RefreshMode.Force, default).GetAwaiter().GetResult();
        var bumped = cat.Peek(8008)!;
        Check(bumped.ContentHash != first.ContentHash && bumped.SubstanceHash == first.SubstanceHash
              && bumped.ContentUnchangedSince == first.FetchedAt
              && cat.History(8008).Any(e => e.Kind == "unchanged"),
            "only 'downloads' moved -> the raw identity changes, the substance does not, 'last changed' holds");

        h.Clock = T0 + TimeSpan.FromHours(96);
        h.Source.Ok(J(PageWithDownloads(1001, "1.1")));
        cat.GetPageAsync(8008, RefreshMode.Force, default).GetAwaiter().GetResult();
        var changed = cat.Peek(8008)!;
        Check(changed.SubstanceHash != first.SubstanceHash && changed.ContentUnchangedSince == h.Clock
              && cat.History(8008).Any(e => e.Kind == "changed" && e.FileId == 1),
            "a file's version moved -> the substance changes, 'last changed' moves, a per-file 'changed' event");
        cat.Dispose();
    }

    static void RunQueries(NexusCatalog cat)
    {
        SearchResult Run(string id, FileSearchQuery q, int show = 10)
        {
            var r = cat.Search(q);
            Info($"{id}: total {r.Total}, offset {r.Offset}, limit {r.Limit}, returned {r.Returned}, remaining {r.Remaining}, token {r.SnapshotToken[..12]}");
            foreach (var hit in r.Hits.Take(show))
                Info($"   {hit.ModId}/{hit.File.FileId} [{hit.File.Category}] {hit.File.Name}"
                     + $" | matched: {string.Join(", ", hit.MatchedSegments)}"
                     + $" | other: {string.Join(", ", hit.OtherMentions)}"
                     + $" | evidence: {string.Join(", ", hit.Matches.Select(m => $"{m.Alias}@{m.Field}:{m.Offset}"))}");
            if (r.Total > 0)
                Check(r.LeadSentence == NexusCatalog.LeadSentence, $"{id}: the fixed lead sentence is present");
            return r;
        }

        var sgw = new SearchTerm("Second Great War", new[] { "SGW", "2nd Great War" });
        var q1 = Run("q1-sgw-alias", new FileSearchQuery(new[] { sgw }, new[] { 57714 }));
        Check(q1.Hits.Any(x => x.File.FileId == 380459) && q1.Hits.Any(x => x.File.FileId == 380460),
            "q1: 380459 and 380460 are both hits, neither collapsed into the other");
        Check(q1.Hits.All(x => !x.SameNameLineage.Contains(553038)),
            "q1: the page's newest MAIN (553038) is in NO hit's lineage");
        var sfcoHit = q1.Hits.FirstOrDefault(x => x.File.FileId == 380459);
        Check(sfcoHit is not null && sfcoHit.OtherMentions.Any(m => m.Contains("SFCO")),
            "q1: 380459 carries the SFCO name segment as an other mention");

        Run("q2-sgw-and-castle-dour", new FileSearchQuery(
            new[] { new SearchTerm("Second Great War", new[] { "SGW" }), new SearchTerm("Castle Dour", Array.Empty<string>()) },
            new[] { 57714 }));
        Run("q3-sfco", new FileSearchQuery(new[] { new SearchTerm("SFCO", Array.Empty<string>()) }, new[] { 57714 }, Limit: 200), 5);
        Run("q4-castle-dour-optional-only", new FileSearchQuery(
            new[] { new SearchTerm("Castle Dour", Array.Empty<string>()) }, new[] { 57714 }, Categories: new[] { "OPTIONAL" }));

        var q5 = new FileSearchQuery(new[] { new SearchTerm("Second Great War", Array.Empty<string>()) },
            new[] { 57714, 45485, 45686, 67820 }, Limit: 2);
        var p0 = Run("q5-sgw-all-pages-paged offset 0", q5);
        var p2 = Run("q5-sgw-all-pages-paged offset 2", q5 with { Offset = 2, SnapshotToken = p0.SnapshotToken });
        var p4 = Run("q5-sgw-all-pages-paged offset 4", q5 with { Offset = 4, SnapshotToken = p0.SnapshotToken });
        Check(!p2.Refused && !p4.Refused && p0.SnapshotToken == p2.SnapshotToken && p2.SnapshotToken == p4.SnapshotToken,
            "q5: the token is stable across the three pages and none is refused");

        var q6 = Run("q6-blue-palace-apostrophe", new FileSearchQuery(
            new[] { new SearchTerm("JK's Blue Palace", Array.Empty<string>()) }, new[] { 57714, 45485, 45686, 67820 }, Limit: 50));
        Check(q6.Hits.Select(x => x.ModId).Distinct().Count() >= 1,
            "q6: the apostrophe rule lets \"JK's Blue Palace\" meet \"JKs Blue Palace\"");
        Check(NexusCatalog.NormalizeForSearch("JK's Blue Palace") == NexusCatalog.NormalizeForSearch("JKs Blue Palace"),
            "q6: N(\"JK's Blue Palace\") == N(\"JKs Blue Palace\")");

        var q7 = Run("q7-no-match", new FileSearchQuery(new[] { new SearchTerm("Nonexistent Mod Name", Array.Empty<string>()) }, new[] { 57714, 45485 }));
        Check(q7.Total == 0 && !q7.Refused, "q7: no match is an empty result, not a refusal");

        var q8 = Run("q8-token-boundary-negative", new FileSearchQuery(new[] { new SearchTerm("reat War", Array.Empty<string>()) }, new[] { 57714 }));
        Check(q8.Total == 0, "q8: 'reat War' is not at a token boundary anywhere -> zero hits");

        var q9 = Run("q9-single-token", new FileSearchQuery(new[] { new SearchTerm("Great", Array.Empty<string>()) }, new[] { 57714 }), 3);
        Check(q9.Total == q1.Total, "q9: the single token 'Great' totals the same as q1's term set");

        var q10a = Run("q10-page-name-only includePageName=false", new FileSearchQuery(
            new[] { new SearchTerm("Palaces and Castles Enhanced", Array.Empty<string>()) }, new[] { 57714 }), 3);
        var q10b = Run("q10-page-name-only includePageName=true", new FileSearchQuery(
            new[] { new SearchTerm("Palaces and Castles Enhanced", Array.Empty<string>()) }, new[] { 57714 }, IncludePageName: true), 3);
        Check(q10b.Total >= q10a.Total, "q10: including the page name can only add hits, never remove them");

        Run("q11-college-hub", new FileSearchQuery(
            new[] { new SearchTerm("Immersive College of Winterhold", new[] { "ICOW" }) }, new[] { 67820 }, Limit: 300), 5);

        var q12 = Run("q12-sgw-archived-only", new FileSearchQuery(
            new[] { new SearchTerm("Second Great War", Array.Empty<string>()) }, new[] { 57714 },
            Categories: new[] { "ARCHIVED" }));
        Check(q12.Total == 1 && q12.Hits[0].File.FileId == 241252,
            "q12: filtered to ARCHIVED, the only Second Great War hit is 241252");
        Check(q12.SnapshotToken == "1db00c13652ec6ea46db6581f3535d0b6315a70d",
            "q12: the paging token equals the pinned spelling over the archived envelope's bytes");
        Check(q1.SnapshotToken == "e0cacb80f553dd5822aa57404489133da0cc8eba",
            "q1: the paging token equals the pinned spelling (no category or status filter)");

        var page45686 = cat.Peek(45686)!;
        var byStatus = page45686.Files.GroupBy(f => f.Status).ToDictionary(g => g.Key, g => g.Count());
        Info("45686 statuses: " + string.Join(", ", byStatus.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}")));
        Check(byStatus.GetValueOrDefault(FileStatus.Live) == 2 && byStatus.GetValueOrDefault(FileStatus.Retired) == 1
              && byStatus.GetValueOrDefault(FileStatus.Removed) == 2,
            "45686: two REMOVED-category files -> live 2 / retired 1 / removed 2");
        var all45686 = cat.Search(new FileSearchQuery(new[] { new SearchTerm("Patch", Array.Empty<string>()) }, new[] { 45686 }, Limit: 50));
        Check(all45686.Hits.Count == 0 || all45686.Hits.Last().File.Status == FileStatus.Removed
              || !all45686.Hits.Any(x => x.File.Status == FileStatus.Removed),
            "45686: any removed row sorts last in the search order");
    }
}
