// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/wham.py (read_discovery, validate_query and the constants they use) at commit c27cf8c4, with the author's
// permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; only the reader of a SAVED adapter record is here (patch search's --discovery
// input). Running WHAM is Concord's WHAM lane (Steward/Wham.cs), which may take this reader over.
// Talks to WHAM nexus-api-tool by Cecell (https://github.com/cecell/wham-nexus-api-tool, GPL-3.0) through its
// command line only; no WHAM code is included.

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Core.Steward.PatchSearch;

/// <summary>A saved WHAM discovery record (schema 1, SkySteward docs/WHAM.md), read for an offline handoff to patch
/// search. It never starts WHAM and never asks for a page; a record that does not hold together is refused by name.</summary>
public static class WhamDiscoveryRecord
{
    public const string Game = "skyrimspecialedition";
    public const int GameId = 1704;
    public const string ProviderName = "WHAM nexus-api-tool";
    public const string Meaning = "a filename or declared-dependency match is a candidate page to inspect; "
                                + "it does not establish that a patch exists or repairs a conflict";

    public static readonly IReadOnlyDictionary<string, string[]> Limitations = new Dictionary<string, string[]>
    {
        ["search-files"] = ["archives Nexus has not indexed are not searched",
                            "only an exact filename is searched; other spellings and page prose are not searched"],
        ["dependents"] = ["only dependencies declared on Nexus are enumerated; undeclared dependencies are not found"],
    };

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    private static JsonNode? Get(JsonNode? n, string key) => n is JsonObject o && o.TryGetPropertyValue(key, out var v) ? v : null;

    /// <summary>Python's <c>type(v) is int</c> with bounds: a JSON whole number, never a bool or a string.</summary>
    private static bool Integer(JsonNode? v, long minimum = 0, long? maximum = null) =>
        v is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number && long.TryParse(jv.ToJsonString(), out var n) && n >= minimum && (maximum is null || n <= maximum);

    private static long Long(JsonNode? v) => long.Parse(v!.ToJsonString());

    private static bool Text(JsonNode? v) => v is JsonValue jv && jv.GetValueKind() == JsonValueKind.String && jv.GetValue<string>().Trim().Length > 0;

    private static string? Str(JsonNode? v) => v is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? jv.GetValue<string>() : null;

    private static bool IsBool(JsonNode? v) => v is JsonValue jv && jv.GetValueKind() is JsonValueKind.True or JsonValueKind.False;

    public static void ValidateQuery(JsonNode? query)
    {
        Require(query is JsonObject, "the discovery query is not an object");
        var command = Str(Get(query, "command"));
        Require(command is not null && Limitations.ContainsKey(command), "the discovery command is not supported");
        if (command == "search-files")
        {
            var name = Str(Get(query, "name"));
            Require(Text(Get(query, "name")) && name == name!.Trim() && !name.StartsWith('-')
                    && name.IndexOfAny(['/', '\\', '*', '?']) < 0 && !name.Any(c => c < ' '),
                    "--name must be an exact filename without folders or wildcards");
            Require(Integer(Get(query, "maxResults"), 1, 10000), "--max-results must be between 1 and 10000");
        }
        else
        {
            Require(Integer(Get(query, "modId"), 1, 2147483647), "the Nexus mod id must be a positive whole number");
            Require(Integer(Get(query, "pageSize"), 1, 200), "--page-size must be between 1 and 200");
            Require(Integer(Get(query, "maxPages"), 1, 100), "--max-pages must be between 1 and 100");
        }
    }

    /// <summary>Read a saved adapter record: <c>{"path", "sha256", "record"}</c>, or throw with the reason. One reader
    /// for Concord (stewardmerge1221, Grok p342): the WHAM lane's <see cref="Wham.Wham.ReadDiscovery"/>, which checks the
    /// same things with the same sentences; its refusal becomes the InvalidDataException this lane's callers expect.</summary>
    public static JsonObject Read(string path)
    {
        Wham.Wham.Saved saved;
        try { saved = Wham.Wham.ReadDiscovery(path); }
        catch (Wham.WhamRefusal r) { throw new InvalidDataException(r.Message); }
        return new JsonObject
        {
            ["path"] = saved.Path,
            ["sha256"] = saved.Sha256,
            ["record"] = saved.Record.DeepClone(),
        };
    }
}
