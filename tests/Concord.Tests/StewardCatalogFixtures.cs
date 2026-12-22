// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/SkySteward.Tests/NexusContentsFixtures.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: namespace; the fake answers Concord's LiveSource.
using Concord.Core.Steward.Catalog;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Tests;

/// <summary>Synthetic Nexus pages and archive content listings, shaped like the recorded keyless v2 responses
/// (<c>modFiles</c> rows; <c>modFileContents</c> pages of at most 80 rows whose <c>nodesCount</c> reports the total, as
/// Nexus's does). No real mod name, no network.</summary>
internal static class NexusContentsFixtures
{
    /// <summary>The page cap the source applies to one <c>modFileContents</c> page (observed: count 200 and 1000 gave 80).</summary>
    public const int SourcePageCap = 80;

    public sealed record FileRow(int FileId, string Name, string Category, long Date, string? Description = "");

    /// <summary>The GraphQL <c>data</c> element of a page's ModDetail response.</summary>
    public static JsonObject PageData(int modId, string name, IEnumerable<FileRow> files)
    {
        var arr = new JsonArray();
        foreach (var f in files)
            arr.Add(new JsonObject
            {
                ["fileId"] = f.FileId, ["name"] = f.Name, ["version"] = "1.0", ["category"] = f.Category,
                ["date"] = f.Date, ["description"] = f.Description, ["changelogText"] = new JsonArray(),
                ["sizeInBytes"] = "1000", ["primary"] = 0, ["uid"] = $"uid-{f.FileId}",
            });
        return new JsonObject
        {
            ["mod"] = new JsonObject
            {
                ["modId"] = modId, ["name"] = name, ["version"] = "1.0", ["summary"] = "", ["description"] = "",
                ["author"] = "someone", ["category"] = "Patches", ["endorsements"] = 0, ["downloads"] = 0,
                ["updatedAt"] = "2026-01-01T00:00:00Z", ["createdAt"] = "2026-01-01T00:00:00Z", ["adultContent"] = false,
                ["status"] = "published", ["directDownloadEnabled"] = true, ["tags"] = new JsonArray(),
                ["modRequirements"] = new JsonObject { ["nexusRequirements"] = new JsonObject { ["nodes"] = new JsonArray() } },
            },
            ["modFiles"] = arr,
        };
    }

    /// <summary>One archive entry as <c>ModFileContent</c> carries it.</summary>
    public static JsonObject Node(int modId, int fileId, string id, string path) => new()
    {
        ["id"] = id, ["gameId"] = 1704, ["modId"] = modId, ["fileId"] = fileId, ["filePath"] = path,
        ["filePathParts"] = new JsonArray(path.Split('/').Select(p => (JsonNode)p).ToArray()),
        ["fileName"] = path.Split('/').Last(), ["fileExtension"] = Path.GetExtension(path), ["fileSize"] = "100",
    };

    /// <summary>A whole listing for one file: distinct ids <c>id-&lt;fileId&gt;-&lt;i&gt;</c>.</summary>
    public static List<JsonObject> Listing(int modId, int fileId, IEnumerable<string> paths) =>
        paths.Select((p, i) => Node(modId, fileId, $"id-{fileId}-{i}", p)).ToList();

    /// <summary>One <c>modFileContents</c> page of a listing, as the source serves it: at most 80 rows, and
    /// <c>nodesCount</c> set to the TOTAL (the recorded responses do this).</summary>
    public static JsonObject ContentsPage(IReadOnlyList<JsonObject> listing, int offset, int? totalOverride = null)
    {
        var total = totalOverride ?? listing.Count;
        var nodes = new JsonArray(listing.Skip(offset).Take(SourcePageCap).Select(n => (JsonNode)n.DeepClone()).ToArray());
        return new JsonObject { ["totalCount"] = total, ["nodesCount"] = total, ["nodes"] = nodes };
    }

    /// <summary>A page envelope the catalogue imports with no network.</summary>
    public static string WritePageEnvelope(string dir, int modId, JsonObject data, string readAt)
    {
        var env = new JsonObject
        {
            ["readAt"] = readAt, ["readDate"] = readAt[..10], ["modId"] = modId,
            ["source"] = "synthetic test fixture", ["data"] = data,
        };
        var path = Path.Combine(dir, $"page-{modId}.json");
        File.WriteAllText(path, env.ToJsonString());
        return path;
    }

    /// <summary>A contents envelope: one file's listing as one <c>modFileContents</c> data element.</summary>
    public static string WriteContentsEnvelope(string dir, int modId, int fileId, JsonObject modFileContents, string readAt)
    {
        var env = new JsonObject
        {
            ["readAt"] = readAt, ["readDate"] = readAt[..10], ["modId"] = modId, ["fileId"] = fileId,
            ["source"] = "synthetic test fixture",
            ["data"] = new JsonObject { ["modFileContents"] = modFileContents },
        };
        var path = Path.Combine(dir, $"contents-{modId}-{fileId}.json");
        File.WriteAllText(path, env.ToJsonString());
        return path;
    }

    /// <summary>A whole listing as one envelope body: every row, <c>totalCount</c> given (default: the row count).</summary>
    public static JsonObject WholeListing(IReadOnlyList<JsonObject> rows, int? total = null) => new()
    {
        ["totalCount"] = total ?? rows.Count, ["nodesCount"] = total ?? rows.Count,
        ["nodes"] = new JsonArray(rows.Select(n => (JsonNode)n.DeepClone()).ToArray()),
    };

    /// <summary>Walk a JSON path of property names and array indexes; null where anything along it is missing, so a
    /// test fails on its assertion rather than on a KeyNotFoundException.</summary>
    public static JsonElement? At(JsonElement e, params object[] path)
    {
        var cur = e;
        foreach (var step in path)
        {
            if (step is string name)
            {
                if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(name, out var next)) return null;
                cur = next;
            }
            else if (step is int i)
            {
                if (cur.ValueKind != JsonValueKind.Array || i >= cur.GetArrayLength()) return null;
                cur = cur[i];
            }
        }
        return cur;
    }

    public static string? Text(JsonElement e, params object[] path) =>
        At(e, path) is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;

    public static int? Int(JsonElement e, params object[] path) =>
        At(e, path) is { ValueKind: JsonValueKind.Number } n ? n.GetInt32() : null;

    public static IEnumerable<JsonElement> Items(JsonElement e, params object[] path) =>
        At(e, path) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().ToList() : Enumerable.Empty<JsonElement>();
}

/// <summary>A stand-in for the Nexus v2 endpoint. It answers a ModDetail POST with the page fixture, and a POST naming
/// <c>modFileContents</c> by reading each aliased field's inline filter (gameId, modId, fileId as Int values; offset;
/// count) and answering that alias from <see cref="Contents"/>. Every request's body and header names are kept.</summary>
internal sealed class FakeNexus : HttpMessageHandler
{
    /// <summary>modId → the page's ModDetail data element.</summary>
    public Dictionary<int, JsonObject> Pages { get; } = new();

    /// <summary>(modId, fileId, offset) → the alias's value, or null to omit the alias. Defaults to an empty listing.</summary>
    public Func<int, int, int, JsonNode?> Contents { get; set; } = (_, _, _) =>
        new JsonObject { ["totalCount"] = 0, ["nodesCount"] = 0, ["nodes"] = new JsonArray() };

    /// <summary>When set, a contents request carrying more aliases than this is refused the way the live endpoint
    /// refuses an over-complex query: "Query has complexity of N, which exceeds max complexity of M", with N the aliases
    /// times <see cref="ComplexityPerAlias"/> and M this limit times it (the live endpoint states both numbers in this
    /// wording, its ceiling being 10000).</summary>
    public int? MaxAliases { get; set; }

    public int ComplexityPerAlias { get; set; } = 640;

    /// <summary>When set, the whole response body for a contents request (an errors document, say).</summary>
    public Func<string, string>? ContentsRaw { get; set; }

    public List<string> Bodies { get; } = new();
    public List<List<string>> HeaderNames { get; } = new();

    /// <summary>Every aliased contents read the catalogue asked for, in order.</summary>
    public List<(string Alias, int GameId, int ModId, int FileId, int Offset, int Count)> ContentReads { get; } = new();

    public int ContentRequests { get; private set; }

    static readonly Regex Field = new(@"(\w+)\s*:\s*modFileContents\s*\(([^)]*)\)", RegexOptions.Compiled);

    static int Arg(string args, string name)
    {
        var m = Regex.Match(args, name + @"\s*:\s*\[\s*\{\s*value\s*:\s*(\d+)");
        if (m.Success) return int.Parse(m.Groups[1].Value);
        m = Regex.Match(args, @"\b" + name + @"\s*:\s*(\d+)");
        return m.Success ? int.Parse(m.Groups[1].Value) : -1;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Bodies.Add(body);
        HeaderNames.Add(request.Headers.Select(h => h.Key)
            .Concat(request.Content?.Headers.Select(h => h.Key) ?? Enumerable.Empty<string>()).ToList());

        string query;
        using (var doc = JsonDocument.Parse(body)) query = doc.RootElement.GetProperty("query").GetString() ?? "";

        string reply;
        if (query.Contains("modFileContents", StringComparison.Ordinal))
        {
            ContentRequests++;
            var aliases = Field.Matches(query).Count;
            if (MaxAliases is { } cap && aliases > cap)
                reply = "{\"errors\":[{\"message\":\"Query has complexity of " + aliases * ComplexityPerAlias
                        + ", which exceeds max complexity of " + cap * ComplexityPerAlias + "\"}],\"data\":null}";
            else if (ContentsRaw is not null) reply = ContentsRaw(query);
            else
            {
                var data = new JsonObject();
                foreach (Match m in Field.Matches(query))
                {
                    var args = m.Groups[2].Value;
                    var read = (m.Groups[1].Value, Arg(args, "gameId"), Arg(args, "modId"), Arg(args, "fileId"),
                                Math.Max(0, Arg(args, "offset")), Arg(args, "count"));
                    ContentReads.Add(read);
                    var v = Contents(read.Item3, read.Item4, read.Item5);
                    if (v is not null) data[read.Item1] = v;
                }
                reply = new JsonObject { ["data"] = data }.ToJsonString();
            }
        }
        else
        {
            var vars = JsonDocument.Parse(body).RootElement.GetProperty("variables");
            var modId = int.Parse(vars.GetProperty("modId").GetString()!);
            reply = Pages.TryGetValue(modId, out var page)
                ? new JsonObject { ["data"] = page.DeepClone() }.ToJsonString()
                : """{"errors":[{"message":"Mod not found"}],"data":{"mod":null}}""";
        }
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
    }
}
