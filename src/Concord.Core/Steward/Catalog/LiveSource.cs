using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Update;

namespace Concord.Core.Steward.Catalog;

// Concord's own code (not ported). The source contract below (INexusSource, SourceResult, SourceFailure,
// SourceFailureKind, ContentPageRequest) has the shape SkySteward's catalogue (by A Piranha, ported in this folder) reads,
// so the ported catalogue runs unchanged; SkySteward's HTTP source came from houseCARL and is not taken (DESIGN.md).

/// <summary>Why one source attempt gave no usable answer. The catalogue retries rate-limited, timeout, HTTP 5xx and
/// unreadable (NexusCatalog.Retryable) and nothing else.</summary>
public enum SourceFailureKind
{
    /// <summary>No request left the process: no route to Nexus, or Concord's Internet switch is off. Not retried.</summary>
    Offline,
    /// <summary>The request ran out of time. Retried.</summary>
    Timeout,
    /// <summary>HTTP 429. Retried after Retry-After when Nexus sent one.</summary>
    RateLimited,
    /// <summary>Any other non-success HTTP status. Retried only for 5xx.</summary>
    HttpError,
    /// <summary>GraphQL errors that do not say the page is missing. Not retried.</summary>
    GraphQlError,
    /// <summary>Nexus says the page does not exist (or is hidden). Not retried; never deletes a held snapshot.</summary>
    NotFound,
    /// <summary>The body is not JSON or carries no data object. Retried.</summary>
    Unreadable,
    /// <summary>The caller stopped the call. Not retried.</summary>
    Cancelled,
    /// <summary>The request budget was spent, so no request was made. Not retried.</summary>
    BudgetExhausted,
    /// <summary>This source cannot answer that kind of request; no request was made.</summary>
    Unsupported,
}

/// <summary>One page (80 rows) of one file's archive listing: the file and the first row. Alias: the GraphQL alias
/// its answer comes back under.</summary>
public sealed record ContentPageRequest(int FileId, int Offset)
{
    public string Alias => $"f{FileId}_{Offset}";
}

/// <summary>One classified failure, in a sentence a person reads. RetryAfter only for a 429 that stated one;
/// HttpStatus only when Nexus answered at all.</summary>
public sealed record SourceFailure(SourceFailureKind Kind, string Message, TimeSpan? RetryAfter = null, int? HttpStatus = null);

/// <summary>One attempt's outcome: Data (the GraphQL data element, cloned) when Ok, else Failure.</summary>
public sealed record SourceResult(bool Ok, JsonElement Data, SourceFailure? Failure, TimeSpan Elapsed);

/// <summary>Where the catalogue's raw observations come from. A catalogue built without one cannot reach the network.
/// An implementation never throws: every failure comes back as a SourceFailure.</summary>
public interface INexusSource
{
    /// <summary>One page: the mod entity and its whole file list (modFiles is not paged), one attempt.</summary>
    Task<SourceResult> FetchModDetailAsync(int modId, CancellationToken ct);

    /// <summary>Can this source read archive listings? One that cannot is never asked for them.</summary>
    bool ReadsContents => false;

    /// <summary>Several archive-listing pages in one request, one aliased modFileContents answer per page.</summary>
    Task<SourceResult> FetchFileContentsAsync(int modId, IReadOnlyList<ContentPageRequest> pages, CancellationToken ct)
        => Task.FromResult(new SourceResult(false, default,
            new SourceFailure(SourceFailureKind.Unsupported, "this source cannot read archive listings; no request was made."), TimeSpan.Zero));
}

/// <summary>What one POST to Nexus's keyless v2 GraphQL endpoint gave back, before anyone judged it: the HTTP status,
/// its reason, a Retry-After (as a wait, never negative) and the body; or, when no answer came, what stopped it.</summary>
public sealed record NexusReply(int? Status, string? Reason, TimeSpan? RetryAfter, string Body, SourceFailureKind? NoAnswer,
    string? NoAnswerMessage, TimeSpan Elapsed);

/// <summary>Concord's one-attempt POST to api.nexusmods.com/v2/graphql (no key, read-only). NexusLive.Http (the update
/// plan) retries four times on its own and returns only a body or null; the catalogue needs every attempt's status,
/// Retry-After and body because it runs its own retry rules (3 attempts, 2 s / 8 s, Retry-After up to 60 s), so it posts
/// through here. Both check the same Internet switch (M17). Merge with gui-cli-b: Forced and OfflineOn forward to its
/// Util.Offline (WIRING-M17.patch), so --offline and CONCORD_OFFLINE stay one switch.</summary>
public static class NexusPost
{
    /// <summary>Set for one command by --offline (concord catalog reads it; the command line resets it per command).</summary>
    public static bool Forced { get; set; }

    /// <summary>Concord's Internet switch: CONCORD_OFFLINE=1 / true / yes (the window sets it per child process),
    /// --offline, or the window's Internet = Never: Util.Offline's one rule (review C1).</summary>
    public static bool OfflineOn => Forced || Concord.Core.Util.Offline.On;

    public const string OfflineSentence =
        "Concord is offline (CONCORD_OFFLINE, --offline or the window's Internet = Never), so no request was made; pages already in the catalogue are still served.";

    /// <summary>One POST of {query, variables}; never throws, never retries, makes no request when offline.</summary>
    public static async Task<NexusReply> OnceAsync(HttpClient http, string query, JsonObject? variables, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        NexusReply None(SourceFailureKind kind, string message) => new(null, null, null, "", kind, message, sw.Elapsed);
        if (OfflineOn) return None(SourceFailureKind.Offline, OfflineSentence);
        try
        {
            var payload = new JsonObject { ["query"] = query, ["variables"] = variables ?? new JsonObject() }.ToJsonString();
            using var request = new HttpRequestMessage(HttpMethod.Post, NexusLive.Endpoint)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            TimeSpan? wait = null;
            if (response.Headers.RetryAfter is { } ra)
                wait = ra.Delta ?? (ra.Date is { } at ? at - DateTimeOffset.UtcNow : null);
            if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
            return new NexusReply((int)response.StatusCode, response.ReasonPhrase, wait, body, null, null, sw.Elapsed);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return None(SourceFailureKind.Cancelled, "the request to Nexus was stopped.");
        }
        catch (OperationCanceledException)
        {
            return None(SourceFailureKind.Timeout, "Nexus did not answer in time. Pages already in the catalogue are still served.");
        }
        catch (HttpRequestException e)
        {
            return None(SourceFailureKind.Offline, $"Nexus could not be reached ({e.Message}). Pages already in the catalogue are still served.");
        }
    }
}

/// <summary>The catalogue's live source: Concord's one-attempt POST (NexusPost) with each answer classified for the
/// catalogue's retry rules, and a gap between requests (the update plan's 700 ms) so a refresh of many pages asks at a
/// steady pace. The HttpClient is the caller's (tests: a handler that plays recorded replies) or one of its own.</summary>
public sealed class LiveSource : INexusSource, IDisposable
{
    /// <summary>Skyrim Special Edition on Nexus (domain skyrimspecialedition).</summary>
    public const int SkyrimSeGameId = 1704;

    /// <summary>Rows in one modFileContents page. SkySteward's observation (2026-11-08): a count above 80 gives 80.</summary>
    public const int ContentsPageSize = 80;

    /// <summary>Aliased listing pages one request starts with. SkySteward's observation (2026-11-08): 18 pages of
    /// four node fields fit under the endpoint's complexity cap of 10000; a refusal stating the cap resizes it
    /// (NexusCatalog.FitUnderComplexity).</summary>
    public const int ContentsPagesPerRequest = 18;

    /// <summary>The page query: the mod entity, its requirements and tags, and every file with the fields the
    /// catalogue's hashes read (sizeInBytes, primary, uid included, as SkySteward's catalogue stores them).</summary>
    public static string ModDetailQuery { get; } =
        "query ModDetail($modId: ID!, $gameId: ID!) { " +
        "mod(modId: $modId, gameId: $gameId) { modId name version summary description author category endorsements downloads " +
        "updatedAt createdAt adultContent status directDownloadEnabled tags { name } " +
        "modRequirements { nexusRequirements { nodes { modId modName url notes externalRequirement } } } } " +
        "modFiles(modId: $modId, gameId: $gameId) { fileId name version category date description changelogText sizeInBytes primary uid } }";

    public static string OriginDescription => $"{NexusLive.Endpoint} (query ModDetail, gameId {SkyrimSeGameId}, keyless)";

    public static string ContentsOriginDescription =>
        $"{NexusLive.Endpoint} (query modFileContents, gameId {SkyrimSeGameId}, keyless; an observed field Nexus does not document)";

    /// <summary>One aliased modFileContents per page, filtered by game, mod and file. Every inlined value is a number.</summary>
    public static string ContentsQuery(int modId, IReadOnlyList<ContentPageRequest> pages)
    {
        var sb = new StringBuilder("query{");
        foreach (var p in pages)
            sb.Append($" {p.Alias}:modFileContents(filter:{{gameId:[{{value:{SkyrimSeGameId},op:EQUALS}}],modId:[{{value:{modId},op:EQUALS}}]," +
                      $"fileId:[{{value:{p.FileId},op:EQUALS}}]}},offset:{p.Offset},count:{ContentsPageSize}){{ totalCount nodes{{ id fileId filePath fileSize }} }}");
        return sb.Append(" }").ToString();
    }

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly TimeSpan _gap;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly SemaphoreSlim _pace = new(1, 1);
    private DateTime _lastUtc = DateTime.MinValue;

    /// <summary>Requests that left (or tried to leave) the process through this source.</summary>
    public int Requests { get; private set; }

    /// <param name="http">The caller's client; null: Concord's own (30 s timeout, Concord user agent).</param>
    /// <param name="gap">The least time between two requests (default 700 ms).</param>
    /// <param name="delay">How a wait is spent (tests: none).</param>
    public LiveSource(HttpClient? http = null, TimeSpan? gap = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _ownsHttp = http == null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        if (_ownsHttp) _http.DefaultRequestHeaders.UserAgent.ParseAdd("Concord-catalog/1.0");
        _gap = gap ?? TimeSpan.FromMilliseconds(700);
        _delay = delay ?? ((t, c) => Task.Delay(t, c));
    }

    public bool ReadsContents => true;

    public Task<SourceResult> FetchModDetailAsync(int modId, CancellationToken ct) =>
        Ask(ModDetailQuery, new JsonObject { ["modId"] = modId.ToString(), ["gameId"] = SkyrimSeGameId.ToString() }, ct, pageAnswer: true);

    public Task<SourceResult> FetchFileContentsAsync(int modId, IReadOnlyList<ContentPageRequest> pages, CancellationToken ct) =>
        Ask(ContentsQuery(modId, pages), null, ct, pageAnswer: false);

    private async Task<SourceResult> Ask(string query, JsonObject? variables, CancellationToken ct, bool pageAnswer)
    {
        if (NexusPost.OfflineOn)
            return Fail(SourceFailureKind.Offline, NexusPost.OfflineSentence, TimeSpan.Zero);
        try { await _pace.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return Fail(SourceFailureKind.Cancelled, "the request to Nexus was stopped.", TimeSpan.Zero); }
        NexusReply reply;
        try
        {
            var since = DateTime.UtcNow - _lastUtc;
            if (since < _gap)
                try { await _delay(_gap - since, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return Fail(SourceFailureKind.Cancelled, "the request to Nexus was stopped.", TimeSpan.Zero); }
            Requests++;
            reply = await NexusPost.OnceAsync(_http, query, variables, ct).ConfigureAwait(false);
            _lastUtc = DateTime.UtcNow;
        }
        finally { _pace.Release(); }
        return Judge(reply, pageAnswer);
    }

    private static SourceResult Fail(SourceFailureKind kind, string message, TimeSpan elapsed, TimeSpan? retryAfter = null, int? status = null) =>
        new(false, default, new SourceFailure(kind, message, retryAfter, status), elapsed);

    /// <summary>One reply, classified. pageAnswer: an error saying "not found", or a null mod beside errors, is the
    /// page's absence; a listing query has no page to be absent, so its errors stay GraphQL errors.</summary>
    public static SourceResult Judge(NexusReply r, bool pageAnswer)
    {
        if (r.NoAnswer is { } kind) return Fail(kind, r.NoAnswerMessage ?? kind.ToString(), r.Elapsed);
        var status = r.Status ?? 0;
        if (status == 429)
            return Fail(SourceFailureKind.RateLimited, "Nexus is limiting requests (HTTP 429); wait a little and ask again.", r.Elapsed, r.RetryAfter, 429);
        if (status is < 200 or > 299)
            return Fail(SourceFailureKind.HttpError, $"Nexus answered HTTP {status}{(r.Reason is { Length: > 0 } why ? $" ({why})" : "")}.", r.Elapsed, null, status);
        JsonDocument doc;
        try { doc = JsonDocument.Parse(r.Body); }
        catch (JsonException e) { return Fail(SourceFailureKind.Unreadable, $"Nexus's answer is not JSON ({e.Message}).", r.Elapsed, null, status); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Fail(SourceFailureKind.Unreadable, "Nexus's answer carries no data.", r.Elapsed, null, status);
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
            {
                var messages = errors.EnumerateArray()
                    .Select(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null)
                    .Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m!).ToList();
                // the catalogue's listing code strips this prefix and reads Nexus's own complexity numbers after it
                var text = "Nexus Mods query error: " + string.Join("; ", messages);
                var missing = messages.Any(m => m.Contains("not found", StringComparison.OrdinalIgnoreCase)) ||
                              root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object &&
                              d.TryGetProperty("mod", out var mod) && mod.ValueKind == JsonValueKind.Null;
                return Fail(pageAnswer && missing ? SourceFailureKind.NotFound : SourceFailureKind.GraphQlError, text, r.Elapsed, null, status);
            }
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return Fail(SourceFailureKind.Unreadable, "Nexus's answer carries no data.", r.Elapsed, null, status);
            return new SourceResult(true, data.Clone(), null, r.Elapsed);
        }
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
        _pace.Dispose();
    }
}
