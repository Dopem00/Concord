// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/wham.py (and wham_program in skysteward/toolpaths.py) at commit c27cf8c4, with the author's permission.
// Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Talks to WHAM nexus-api-tool by Cecell (https://github.com/cecell/wham-nexus-api-tool, GPL-3.0) through its
// command line only; no WHAM code is included.
// Changes from the original: Python to C#; WHAM is found through Concord's tool places (--tool, CONCORD_WHAM, the path
// set with concord tools set wham, Concord's tools folder, then PATH) instead of SKYSTEWARD_WHAM; it is never started
// while Concord is offline (CONCORD_OFFLINE / --offline: refused before the first process, and a switch turned on
// mid-run stops the enumeration with the reason recorded); WHAM's pacing state defaults to one per-user Concord folder;
// the two commands are run without NEXUS_API_KEY and NEXUS_GAME_ID in their environment (both are keyless GraphQL, and
// --game is always passed). The discovery record (schema 1) is unchanged, so SkySteward's patch search reads ours and ours SkySteward's.
// 0.2.0: Concord answers both questions itself (NexusLookup.cs, WHAM's method ported, no WHAM program); running WHAM's
// program stays for a comparison (concord patches wham --use-wham-exe). ReadDiscovery reads both providers' records.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Steward.Catalog;

namespace Concord.Core.Steward.Wham;

/// <summary>A discovery that cannot be run or a saved record that cannot be used, in one sentence (SkySteward's ValueError).</summary>
public sealed class WhamRefusal(string message) : Exception(message);

/// <summary>Optional WHAM discovery, saved as evidence for patch search. Interoperability with cecell/wham-nexus-api-tool
/// v0.5.2, revision 903e0dad0054c86197e9cd8eef0bf4bf1397b5a4. No WHAM code or executable is bundled. WHAM owns the Nexus
/// queries and pacing; this validates and records its public command-line results. Two questions: search-files (which
/// indexed Nexus archives contain this exact filename) and dependents (which pages declare a dependency on this mod).
/// Both give candidate pages to inspect, never a verified patch.</summary>
public static class Wham
{
    public const string Game = "skyrimspecialedition";
    public const int GameId = 1704;
    public const string Provider = "WHAM nexus-api-tool";
    public const string Program = "nexus-api-tool.exe";
    public const string Page = "https://github.com/cecell/wham-nexus-api-tool/releases";

    public const string Meaning = "a filename or declared-dependency match is a candidate page to inspect; " +
                                  "it does not establish that a patch exists or repairs a conflict";

    public static readonly IReadOnlyDictionary<string, string[]> Limitations = new Dictionary<string, string[]>
    {
        ["search-files"] = ["archives Nexus has not indexed are not searched",
                            "only an exact filename is searched; other spellings and page prose are not searched"],
        ["dependents"] = ["only dependencies declared on Nexus are enumerated; undeclared dependencies are not found"],
    };

    /// <summary>The sentence for a discovery Concord's Internet switch stopped.</summary>
    public const string OfflineSentence =
        "Concord is offline (CONCORD_OFFLINE, --offline or the window's Internet = Never), so WHAM was not started; saved discovery records can still be read.";

    /// <summary>Environment variables a WHAM process does not get: its test replay (a replay must not pass for a live
    /// observation), the API key (both commands are keyless GraphQL) and the game default (--game is always passed).</summary>
    public static readonly string[] DroppedEnvironment = ["NEXUS_API_TOOL_REPLAY", "NEXUS_API_KEY", "NEXUS_GAME_ID"];

    /// <summary>One process run: argv, start/end UTC, exit code (null when it could not start or timed out), raw streams.</summary>
    public delegate JsonObject Executor(IReadOnlyList<string> argv, int timeoutSeconds, string dataDir);

    public static string Now() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new WhamRefusal(message);
    }

    /// <summary>A JSON whole number (not a bool, not 1.0) between minimum and maximum (SkySteward's integer()).</summary>
    internal static bool Integer(JsonNode? value, long minimum = 0, long maximum = long.MaxValue) =>
        AsLong(value) is { } n && n >= minimum && n <= maximum;

    /// <summary>The whole number a JSON value holds, parsed or built in memory; null for anything else. A parsed 3.0 is
    /// not one: SkySteward's Python json makes it a float.</summary>
    private static long? AsLong(JsonNode? value)
    {
        if (value is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return null;
        if (v.TryGetValue<JsonElement>(out var e))
            return e.GetRawText().All(c => c is '-' or >= '0' and <= '9') && e.TryGetInt64(out var p) ? p : null;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return null;
    }

    internal static long Long(JsonNode? value) => AsLong(value) ?? throw new WhamRefusal("a whole number was expected");

    /// <summary>A string with something besides spaces (SkySteward's text()).</summary>
    internal static bool Text(JsonNode? value) =>
        value is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>().Trim().Length > 0;

    private static bool Bool(JsonNode? value) => value is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False;

    private static bool IsNull(JsonNode? value) => value is null;

    private static string Str(JsonNode? value) => value!.GetValue<string>();

    public static JsonObject SearchFilesQuery(string name, int maxResults = 1000) =>
        new() { ["command"] = "search-files", ["name"] = name, ["maxResults"] = maxResults };

    public static JsonObject DependentsQuery(long modId, int pageSize = 200, int maxPages = 5) =>
        new() { ["command"] = "dependents", ["modId"] = modId, ["pageSize"] = pageSize, ["maxPages"] = maxPages };

    public static void ValidateQuery(JsonNode? query)
    {
        Require(query is JsonObject, "the discovery query is not an object");
        var q = (JsonObject)query!;
        Require(q["command"] is JsonValue c && c.GetValueKind() == JsonValueKind.String && Limitations.ContainsKey(c.GetValue<string>()),
            "the discovery command is not supported");
        if (Str(q["command"]) == "search-files")
        {
            var name = q["name"];
            Require(Text(name) && Str(name) == Str(name).Trim() && !Str(name).StartsWith('-') &&
                    !Str(name).Any(ch => "/\\*?".Contains(ch)) && !Str(name).Any(ch => ch < 32),
                "--name must be an exact filename without folders or wildcards");
            Require(Integer(q["maxResults"], 1, 10000), "--max-results must be between 1 and 10000");
        }
        else
        {
            Require(Integer(q["modId"], 1, 2147483647), "the Nexus mod id must be a positive whole number");
            Require(Integer(q["pageSize"], 1, 200), "--page-size must be between 1 and 200");
            Require(Integer(q["maxPages"], 1, 100), "--max-pages must be between 1 and 100");
        }
    }

    /// <summary>One shell-free process run, keeping the raw streams, also of a failed or timed-out run. A run past the
    /// timeout is stopped with the processes it started (only this process tree).</summary>
    public static JsonObject Execute(IReadOnlyList<string> argv, int timeoutSeconds, string dataDir)
    {
        var started = Now();
        int? code = null;
        string stdout = "", stderr = "";
        try
        {
            Directory.CreateDirectory(dataDir);
            var psi = new ProcessStartInfo(argv[0])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
            };
            foreach (var arg in argv.Skip(1)) psi.ArgumentList.Add(arg);
            psi.Environment["NEXUS_API_TOOL_DATA_DIR"] = dataDir;
            foreach (var name in DroppedEnvironment) psi.Environment.Remove(name);
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("the process did not start");
            p.StandardInput.Close();  // nothing waits for an answer from the keyboard
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (p.WaitForExit(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                p.WaitForExit();
                code = p.ExitCode;
                stdout = outTask.GetAwaiter().GetResult();
                stderr = errTask.GetAwaiter().GetResult();
            }
            else
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                p.WaitForExit();
                stdout = outTask.Wait(TimeSpan.FromSeconds(5)) ? outTask.Result : "";
                stderr = (errTask.Wait(TimeSpan.FromSeconds(5)) ? errTask.Result : "") +
                         $"\nWHAM exceeded the {timeoutSeconds}-second timeout; retry with a smaller query or a longer timeout.";
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            code = null;
            stdout = "";
            stderr = $"WHAM could not start ({e.Message.Trim()}); check its executable and retry.";
        }
        var argvJson = new JsonArray();
        foreach (var arg in argv) argvJson.Add(arg);
        return new JsonObject
        {
            ["argv"] = argvJson, ["startedUtc"] = started, ["completedUtc"] = Now(), ["exitCode"] = code,
            ["stdout"] = stdout, ["stderr"] = stderr,
        };
    }

    /// <summary>Touches every object of a parsed document, so a repeated key throws now (ArgumentException) and not at a
    /// later read outside the caller's catch.</summary>
    internal static JsonNode? Whole(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o: foreach (var (_, v) in o) Whole(v); break;
            case JsonArray a: foreach (var v in a) Whole(v); break;
        }
        return node;
    }

    private static JsonObject Response(JsonObject call)
    {
        var code = AsLong(call["exitCode"]);
        if (code == 3) throw new WhamRefusal("WHAM was rate limited; inspect retry_after in its saved streams and retry later");
        Require(code == 0, "WHAM did not complete this request; inspect its saved streams and retry");
        JsonNode? value;
        try { value = Whole(JsonNode.Parse(Str(call["stdout"]))); }
        // a repeated key throws ArgumentException on first access in System.Text.Json (Python keeps the last): Whole touches
        // every object inside the try, so it is refused here with SkySteward's sentence (Grok p342)
        catch (Exception e) when (e is JsonException or ArgumentException) { throw new WhamRefusal("WHAM returned unreadable JSON; check its version and retry"); }
        Require(value is JsonObject o && o["game"] is JsonValue g && g.GetValueKind() == JsonValueKind.String && g.GetValue<string>() == Game,
            "WHAM returned an unexpected game or result shape; check its version and retry");
        return (JsonObject)value!;
    }

    /// <summary>Rejects incomplete identities or inconsistent pagination before this page's rows are accepted.</summary>
    private static List<JsonObject> ValidatePage(JsonObject value, JsonObject query, long offset)
    {
        var files = Str(query["command"]) == "search-files";
        var rowsNode = value[files ? "files" : "dependents"];
        Require(rowsNode is JsonArray && Integer(value["total"]) && Integer(value["returned"]),
            "WHAM omitted its rows or coverage counts; check its version and retry");
        var rows = (JsonArray)rowsNode!;
        Require(Long(value["returned"]) == rows.Count && Long(value["total"]) >= offset + rows.Count,
            "WHAM returned inconsistent coverage counts; retry the discovery");
        long low = 0, high = 0;
        if (files)
        {
            Require(value["name"] is JsonValue n && n.GetValueKind() == JsonValueKind.String && n.GetValue<string>() == Str(query["name"]) &&
                    IsNull(value["extension"]),
                "WHAM answered a different filename query; retry the discovery");
            Require(Bool(value["truncated"]) && rows.Count <= Long(query["maxResults"]),
                "WHAM omitted truncation status or exceeded the result limit; check its version");
            Require(value["mod_range"] is JsonArray b && b.Count == 2 && b.All(x => Integer(x, 0)) && Long(b[0]) <= Long(b[1]),
                "WHAM omitted its searched mod range; check its version");
            low = Long(value["mod_range"]![0]);
            high = Long(value["mod_range"]![1]);
        }
        else
        {
            Require(Integer(value["mod_id"]) && Long(value["mod_id"]) == Long(query["modId"]) &&
                    Integer(value["offset"], long.MinValue) && Long(value["offset"]) == offset,
                "WHAM answered a different mod or offset; retry the discovery");
            Require(rows.Count <= Long(query["pageSize"]) && value.ContainsKey("next_offset"),
                "WHAM omitted pagination or exceeded the page size; check its version");
            var next = value["next_offset"];
            Require(next is null || Integer(next, offset + 1) && Long(next) == offset + rows.Count && Long(next) < Long(value["total"]),
                "WHAM returned a non-progressing or inconsistent next offset; retry the discovery");
        }
        foreach (var row in rows)
        {
            Require(row is JsonObject r && Integer(r["mod_id"], 1), "WHAM returned a row without a usable mod id; retry the discovery");
            var o = (JsonObject)row!;
            if (files)
                Require(Integer(o["file_id"], 1) && Text(o["path"]) &&
                        Str(o["path"]).Replace('\\', '/').Split('/')[^1].Equals(Str(query["name"]), StringComparison.OrdinalIgnoreCase) &&
                        low <= Long(o["mod_id"]) && Long(o["mod_id"]) <= high,
                    "WHAM returned an invalid archive match; retry the discovery");
            else
                Require(Integer(o["game_id"], 1) && Text(o["name"]) &&
                        (o["notes"] is null || o["notes"] is JsonValue nv && nv.GetValueKind() == JsonValueKind.String),
                    "WHAM returned a dependency without its identity; retry the discovery");
        }
        return rows.Select(r => (JsonObject)r!).ToList();
    }

    /// <summary>Runs one discovery and returns its record (schema 1). Never starts WHAM while Concord is offline: refused
    /// before the first process, and a switch turned on between pages stops there with the reason in unreadSources.
    /// execute: the process runner (tests pass recorded replies).</summary>
    public static JsonObject Discover(string exe, JsonObject query, string dataDir, int timeout = 600, Executor? execute = null)
    {
        ValidateQuery(query);
        Require(timeout is >= 1 and <= 3600, "--timeout must be between 1 and 3600 seconds");
        if (NexusPost.OfflineOn) throw new WhamRefusal(OfflineSentence);
        execute ??= Execute;
        var command = Str(query["command"]);
        var notCovered = new JsonArray();
        foreach (var s in Limitations[command]) notCovered.Add(s);
        notCovered.Add("files hosted outside Nexus are not searched");
        var calls = new JsonArray();
        var candidates = new JsonArray();
        var unreadSources = new JsonArray();
        var skipped = new JsonArray();
        var tool = new JsonObject { ["path"] = exe, ["sha256"] = Sha256(File.ReadAllBytes(exe)), ["version"] = null };
        var coverage = new JsonObject
        {
            ["complete"] = false, ["total"] = null, ["returned"] = 0, ["unreadSources"] = unreadSources, ["skipped"] = skipped,
            ["notCovered"] = notCovered,
        };
        var doc = new JsonObject
        {
            ["schemaVersion"] = 1, ["provider"] = Provider, ["game"] = Game, ["createdUtc"] = Now(), ["query"] = query.DeepClone(),
            ["tool"] = tool, ["calls"] = calls, ["candidates"] = candidates, ["pageIds"] = new JsonArray(), ["hitMeaning"] = Meaning,
            ["coverage"] = coverage,
        };

        void Unread(string why) => unreadSources.Add(new JsonObject { ["source"] = command, ["why"] = why });

        JsonObject? Call(List<string> args)
        {
            // the window can turn the Internet switch off while a long enumeration runs
            if (NexusPost.OfflineOn)
            {
                Unread("Concord went offline (CONCORD_OFFLINE or --offline) before this WHAM call, so it was not started; retry when online");
                return null;
            }
            var result = execute([exe, .. args], timeout, dataDir);
            calls.Add(result);
            return result;
        }

        var version = Call(["--version"]);
        if (version == null) return Finish(doc);
        var match = Regex.Match((version["stdout"]?.GetValue<string>() ?? "").Trim(), @"^nexus-api-tool (\d+)\.(\d+)\.(\d+)$");
        var code = AsLong(version["exitCode"]);
        if (code != 0 || !match.Success || !AtLeast(match, 0, 5, 2))
        {
            Unread("WHAM's version could not be verified as 0.5.2 or newer; install a supported release and retry");
            return Finish(doc);
        }
        tool["version"] = match.Value;
        long offset = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var maxPages = query["maxPages"] is { } mp ? Long(mp) : 1;
        var exhausted = true;
        for (var page = 0; page < maxPages; page++)
        {
            List<string> args = command == "search-files"
                ? ["search-files", "--name", Str(query["name"]), "--max-results", Long(query["maxResults"]).ToString()]
                : ["dependents", Long(query["modId"]).ToString(), "--offset", offset.ToString(), "--limit", Long(query["pageSize"]).ToString()];
            var result = Call([.. args, "--game", Game]);
            if (result == null) { exhausted = false; break; }
            JsonObject value;
            List<JsonObject> rows;
            try
            {
                value = Response(result);
                rows = ValidatePage(value, query, offset);
            }
            catch (WhamRefusal e)
            {
                Unread(e.Message);
                exhausted = false;
                break;
            }
            if (coverage["total"] is not null && Long(coverage["total"]) != Long(value["total"]))
                Unread("the dependency count changed during pagination; retry for a consistent enumeration");
            coverage["total"] = Long(value["total"]);
            coverage["returned"] = Long(coverage["returned"]) + rows.Count;
            if (command == "search-files") coverage["modRange"] = value["mod_range"]!.DeepClone();
            foreach (var row in rows)
            {
                var key = command == "search-files"
                    ? $"{Long(row["mod_id"])}\u0001{Long(row["file_id"])}\u0001{Str(row["path"])}"
                    : $"{Long(row["game_id"])}\u0001{Long(row["mod_id"])}";
                if (!seen.Add(key))
                {
                    Unread("WHAM repeated a row during enumeration; retry to check for skipped results");
                    continue;
                }
                if (command == "dependents" && Long(row["game_id"]) != GameId)
                {
                    skipped.Add(new JsonObject
                    {
                        ["modId"] = Long(row["mod_id"]), ["gameId"] = Long(row["game_id"]), ["why"] = "this dependent belongs to another game",
                    });
                    continue;
                }
                var candidate = new JsonObject
                {
                    ["modId"] = Long(row["mod_id"]), ["sourceUrl"] = $"https://www.nexusmods.com/{Game}/mods/{Long(row["mod_id"])}",
                    ["basis"] = command,
                };
                if (command == "search-files")
                {
                    candidate["fileId"] = Long(row["file_id"]);
                    candidate["path"] = Str(row["path"]);
                }
                else
                {
                    candidate["name"] = Str(row["name"]);
                    candidate["notes"] = row["notes"]?.DeepClone();
                    candidate["requiresModId"] = Long(query["modId"]);
                }
                candidates.Add(candidate);
            }
            if (command == "search-files")
            {
                if (value["truncated"]!.GetValue<bool>() || rows.Count != Long(value["total"]))
                    Unread("the archive index result is truncated or short; raise --max-results or retry");
                exhausted = false;
                break;
            }
            offset += rows.Count;
            if (value["next_offset"] is null)
            {
                if (offset != Long(value["total"])) Unread("WHAM ended pagination before the reported total; retry the discovery");
                exhausted = false;
                break;
            }
        }
        if (exhausted) Unread("the dependency enumeration reached --max-pages; raise that limit and retry");
        return Finish(doc);
    }

    private static bool AtLeast(Match m, int major, int minor, int patch)
    {
        var v = (long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value), long.Parse(m.Groups[3].Value));
        return v.CompareTo((major, minor, patch)) >= 0;
    }

    private static JsonObject Finish(JsonObject doc)
    {
        var ids = new JsonArray();
        var seen = new HashSet<long>();
        foreach (var c in doc["candidates"]!.AsArray())
            if (seen.Add(Long(c!["modId"]))) ids.Add(Long(c["modId"]));
        doc["pageIds"] = ids;
        doc["coverage"]!["complete"] = doc["coverage"]!["unreadSources"]!.AsArray().Count == 0;
        return doc;
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The providers a saved record may name: WHAM's program (this adapter) or Concord's own lookup.</summary>
    public static bool KnownProvider(string p) => p == Provider || p == NexusLookup.Provider;

    /// <summary>A saved discovery record, checked for an offline handoff; never starts WHAM or fetches a page.</summary>
    public sealed record Saved(string Path, string Sha256, JsonObject Record);

    public static Saved ReadDiscovery(string path)
    {
        var raw = File.ReadAllBytes(path);
        JsonNode? parsed;
        try { parsed = Whole(JsonNode.Parse(raw)); }
        catch (Exception e) when (e is JsonException or ArgumentException) { throw new WhamRefusal("the WHAM discovery record is not readable JSON"); }
        Require(parsed is JsonObject d && Integer(d["schemaVersion"]) && Long(d["schemaVersion"]) == 1 &&
                d["provider"] is JsonValue pv && pv.GetValueKind() == JsonValueKind.String && KnownProvider(pv.GetValue<string>()) &&
                d["game"] is JsonValue gv && gv.GetValueKind() == JsonValueKind.String && gv.GetValue<string>() == Game,
            "the WHAM discovery record has an unsupported schema, provider or game");
        var doc = (JsonObject)parsed!;
        var native = Str(doc["provider"]) == NexusLookup.Provider;
        ValidateQuery(doc["query"]);
        var command = Str(doc["query"]!["command"]);
        Require(doc["coverage"] is JsonObject cv0 && Bool(cv0["complete"]), "the WHAM discovery record has no coverage status");
        var cov = (JsonObject)doc["coverage"]!;
        Require(cov["unreadSources"] is JsonArray us && us.All(u => u is JsonObject uo && Text(uo["source"]) && Text(uo["why"])),
            "the WHAM discovery record has invalid unread sources");
        var complete = cov["complete"]!.GetValue<bool>();
        Require(complete == (cov["unreadSources"]!.AsArray().Count == 0), "the WHAM discovery record has conflicting coverage");
        Require(Integer(cov["returned"]) && cov.ContainsKey("total") && (cov["total"] is null || Integer(cov["total"])) &&
                (!cov.ContainsKey("otherNames") || Integer(cov["otherNames"])),
            "the WHAM discovery record has invalid coverage counts");
        Require(cov["skipped"] is JsonArray sk && sk.All(s => s is JsonObject so && Integer(so["modId"], 1) && Integer(so["gameId"], 1) &&
                Long(so["gameId"]) != GameId && Text(so["why"])),
            "the WHAM discovery record has invalid skipped identities");
        Require(cov["notCovered"] is JsonArray nc && nc.Count > 0 && nc.All(Text), "the WHAM discovery record has no coverage limits");
        Require(doc["candidates"] is JsonArray ca && ca.All(c => c is JsonObject co && Integer(co["modId"], 1)),
            "the WHAM discovery record has invalid candidate identities");
        var candidates = doc["candidates"]!.AsArray();
        foreach (var c in candidates.Select(x => (JsonObject)x!))
        {
            Require(c["basis"] is JsonValue bv && bv.GetValueKind() == JsonValueKind.String && bv.GetValue<string>() == command &&
                    c["sourceUrl"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.String &&
                    sv.GetValue<string>() == $"https://www.nexusmods.com/{Game}/mods/{Long(c["modId"])}",
                "the WHAM discovery record has an inconsistent candidate source");
            if (command == "search-files")
                Require(Integer(c["fileId"], 1) && Text(c["path"]), "the WHAM discovery record has an incomplete archive identity");
            else
                Require(Text(c["name"]) && Integer(c["requiresModId"], long.MinValue) && Long(c["requiresModId"]) == Long(doc["query"]!["modId"]),
                    "the WHAM discovery record has an incomplete dependency identity");
        }
        var expected = candidates.Select(c => Long(c!["modId"])).Distinct().ToList();
        Require(doc["pageIds"] is JsonArray ids && ids.All(n => Integer(n, 1)) && ids.Select(Long).SequenceEqual(expected),
            "the WHAM discovery page ids disagree with its candidates");
        // the evidence: each WHAM process's argv and raw streams, or each of Concord's GraphQL requests with its raw reply
        Require(doc["calls"] is JsonArray calls && calls.Count > 0 && calls.All(c => c is JsonObject co && (native
                    ? Text(co["query"]) && co["variables"] is JsonObject && co["body"] is JsonValue bv2 && bv2.GetValueKind() == JsonValueKind.String &&
                      co.ContainsKey("status") && (co["status"] is null || Integer(co["status"])) &&
                      co.ContainsKey("error") && (co["error"] is null || Text(co["error"]))
                    : co["argv"] is JsonArray av && av.Count > 0 && av.All(Text) &&
                      co["stdout"] is JsonValue ov && ov.GetValueKind() == JsonValueKind.String &&
                      co["stderr"] is JsonValue ev && ev.GetValueKind() == JsonValueKind.String &&
                      co.ContainsKey("exitCode") && (co["exitCode"] is null || Integer(co["exitCode"], long.MinValue))) &&
                Text(co["startedUtc"]) && Text(co["completedUtc"])),
            "the WHAM discovery record has no usable execution evidence");
        Require(doc["tool"] is JsonObject t && Text(doc["createdUtc"]) && (native
                ? t["name"] is JsonValue tn && tn.GetValueKind() == JsonValueKind.String && tn.GetValue<string>() == "Concord" && Text(t["method"])
                : Text(t["path"]) && t["sha256"] is JsonValue hv && hv.GetValueKind() == JsonValueKind.String &&
                  Regex.IsMatch(hv.GetValue<string>(), "^[0-9a-f]{64}$") && t.ContainsKey("version") && (t["version"] is null || Text(t["version"]))),
            "the WHAM discovery record has no execution provenance");
        if (complete)
        {
            var callList = doc["calls"]!.AsArray();
            Require(Integer(cov["total"]) && Long(cov["total"]) == Long(cov["returned"]) &&
                    Long(cov["returned"]) == candidates.Count + cov["skipped"]!.AsArray().Count + (AsLong(cov["otherNames"]) ?? 0) &&
                    (native
                        ? callList.Any(c => AsLong(c!["status"]) == 200 && c["error"] is null)
                        : callList.Count >= 2 && callList.All(c => AsLong(c!["exitCode"]) == 0) && Text(doc["tool"]!["version"])),
                "the WHAM discovery record claims completeness without matching counts or successful calls");
        }
        return new Saved(System.IO.Path.GetFullPath(path), Sha256(raw), doc);
    }

    private static readonly JsonSerializerOptions Indented = new()
        { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Publishes the fully written record without replacing a file, even when another process creates it first
    /// (SkySteward's write_new: the whole file is written and flushed beside it, then moved into place, never over one).</summary>
    public static void WriteNew(string path, JsonObject doc)
    {
        var full = System.IO.Path.GetFullPath(path);
        var dir = System.IO.Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var temp = System.IO.Path.Combine(dir, $".{System.IO.Path.GetFileName(full)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var s = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                s.Write(new UTF8Encoding(false).GetBytes(doc.ToJsonString(Indented) + "\n"));
                s.Flush(flushToDisk: true);
            }
            File.Move(temp, full, overwrite: false);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Where WHAM was found, how (in words), and what was passed over on the way.</summary>
    public sealed record Located(string Path, string Where, IReadOnlyList<string> Notes);

    /// <summary>The optional, separately installed WHAM. In order: --tool, CONCORD_WHAM, the path set with concord tools set
    /// wham, Concord's tools folder (the program up to three folders down), PATH. An explicit --tool or CONCORD_WHAM that
    /// is not there is refused, never replaced by another copy (SkySteward's rule); a remembered path that is gone is noted and
    /// the search goes on (Concord's tool rule). Only nexus-api-tool.exe itself is taken, never a .bat or .cmd wrapper.</summary>
    public static Located Locate(string? explicitPath = null, Func<string?>? onPath = null)
    {
        const string Install = "install WHAM nexus-api-tool from " + Page + " and unzip it into Concord's tools folder, " +
                               "or name its program with --tool, CONCORD_WHAM or concord tools set wham <path>";
        var notes = new List<string>();
        foreach (var (value, where) in new[] { (explicitPath, "--tool"), (Environment.GetEnvironmentVariable("CONCORD_WHAM"), "CONCORD_WHAM") })
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            var p = Setup.ToolFinder.Resolve(value, Program) ?? throw new WhamRefusal(
                $"WHAM was not found at {value} ({where}): name nexus-api-tool.exe itself or the folder that holds it; " +
                "an explicit setting is never replaced by another copy");
            return new Located(p, where, notes);
        }
        if (Setup.ToolFinder.Remembered("wham") is { } set)
        {
            if (Setup.ToolFinder.Resolve(set, Program) is { } p) return new Located(p, "the path you set (concord tools set)", notes);
            notes.Add($"the path set for WHAM is gone ({set}), so Concord looked in its other places (concord tools set wham <path> to fix it)");
        }
        if (Setup.ToolFinder.InFolder(Setup.ToolFinder.ToolsDir, Program) is { } inTools) return new Located(inTools, "Concord's tools folder", notes);
        if ((onPath ?? OnPath)() is { } found) return new Located(found, "PATH", notes);
        throw new WhamRefusal("WHAM was not found; " + Install);
    }

    private static string? OnPath()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = System.IO.Path.Combine(dir.Trim().Trim('"'), Program);
                if (File.Exists(p)) return System.IO.Path.GetFullPath(p);
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>WHAM's usage log and pacing state: one per-user Concord folder (pacing is per machine, like the
    /// catalogue), so separate runs and workspaces share it. Never the folder beside WHAM's program.</summary>
    public static string DefaultStateDir => System.IO.Path.Combine(Util.UserFolders.LocalAppData(), "Concord", "wham-state");
}
