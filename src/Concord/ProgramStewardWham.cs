// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/wham.py (its main(), the command line) at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Talks to WHAM nexus-api-tool by Cecell (https://github.com/cecell/wham-nexus-api-tool, GPL-3.0) through its
// command line only; no WHAM code is included.
// Changes from the original: argparse to Concord's own reader (concord patches wham); --out is optional inside a
// workspace (decisions\patch-search\wham); WHAM's state defaults to one per-user Concord folder (--state); --offline and
// CONCORD_OFFLINE refuse before WHAM is looked for or started; a read verb checks a saved record; text or json answers.
// 0.2.1: by default Concord answers both questions itself (Steward/Wham/NexusLookup.cs, WHAM's method by Cecell ported,
// keyless GraphQL); offline it serves the newest saved answer to the same question with its date. WHAM's own program runs
// only with --use-wham-exe, for a comparison. concord nexus find-file / dependents are the plainer names.
// 0.2.0: by default Concord answers both questions itself (Steward/Wham/NexusLookup.cs, WHAM's method by Cecell ported,
// keyless GraphQL); offline it serves the newest saved answer to the same question with its date. WHAM's own program runs
// only with --use-wham-exe, for a comparison. concord nexus find-file / dependents are the plainer names.

using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.Wham;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord patches wham (and its plainer names concord nexus find-file / dependents): two Nexus lookups.
/// search-files: which indexed Nexus archives hold this exact filename; dependents: which pages declare a dependency on
/// this mod. Concord asks Nexus itself (NexusLookup, WHAM's method by Cecell, keyless); --use-wham-exe runs WHAM
/// nexus-api-tool's own program instead (installed separately; the adapter ported from SkySteward by Piranha91), for a
/// comparison. Both save a discovery record (schema 1: the query, who answered, every request's raw answer, candidates,
/// what was not covered) as a new file, never over one; read checks a saved record. Offline (CONCORD_OFFLINE / --offline)
/// nothing is asked: Concord shows the newest saved answer to the same question with its date, and WHAM is never
/// started. Exit 0 complete, 1 saved but incomplete (the reasons are in the record), 2 refused (nothing asked or
/// written).</summary>
public static partial class Program
{
    internal const string WhamUsage =
        "  patches wham search-files --name FILE [--max-results N] | dependents MODID [--page-size N] [--max-pages N] | read FILE\n" +
        "      [--out FILE] [--format text|json] [--offline] [--use-wham-exe [--tool EXE] [--timeout S] [--state DIR]]   Nexus\n" +
        "                 lookups built into Concord (method from WHAM by Cecell; keyless, no extra program): Nexus archives\n" +
        "                 holding this exact filename, or pages that declare a dependency on this mod;\n" +
        "                 candidate pages, not patches; saved to decisions\\patch-search\\wham; offline: the newest saved answer;\n" +
        "                 --use-wham-exe runs WHAM nexus-api-tool's own program instead, for a comparison\n";

    /// <summary>concord nexus find-file / dependents in the usage text (under nexus).</summary>
    internal const string NexusLookupUsage =
        "  nexus find-file FILE | dependents MODID   the two Nexus lookups by plainer names (patches wham's options):\n" +
        "                 archives holding this exact file name; pages that declare a dependency on this mod\n";

    private static readonly HashSet<string> WhamSwitches = new(StringComparer.OrdinalIgnoreCase) { "offline", "use-wham-exe" };

    /// <summary>The options that belong to WHAM's own program (--use-wham-exe only).</summary>
    private static readonly string[] WhamExeOnly = ["tool", "timeout", "state"];

    /// <summary>The native lookup's POST (tests replace it with recorded replies) and its waits (tests: none).</summary>
    internal static NexusLookup.Poster? LookupPostOverride;
    internal static Func<TimeSpan, CancellationToken, Task>? LookupDelayOverride;

    /// <summary>concord nexus find-file FILE | dependents MODID: patches wham search-files --name FILE | dependents MODID.
    /// a: the words after "nexus".</summary>
    internal static int RunNexusLookup(string[] a, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        var verb = a.Length > 0 ? a[0].ToLowerInvariant() : "";
        var rest = a.Skip(1).ToList();
        if (verb == "find-file")
        {
            // the name as the first word (concord nexus find-file "X.esp"), or --name X.esp like patches wham
            if (rest.Count > 0 && !rest[0].StartsWith("--")) return RunWham(["search-files", "--name", rest[0], .. rest.Skip(1)], stdout, stderr);
            return RunWham(["search-files", .. rest], stdout, stderr);
        }
        return RunWham(["dependents", .. rest], stdout, stderr);
    }

    private static readonly HashSet<string> WhamValues = new(StringComparer.OrdinalIgnoreCase)
        { "name", "max-results", "page-size", "max-pages", "out", "tool", "timeout", "state", "format", "workspace" };

    /// <summary>The process runner (tests replace it with recorded replies).</summary>
    internal static Wham.Executor? WhamExecuteOverride;

    /// <summary>Where PATH lookups go (tests replace it so the machine's PATH is never read).</summary>
    internal static Func<string?>? WhamPathOverride;

    /// <summary>a: the arguments after "patches wham".</summary>
    internal static int RunWham(string[] a, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        var words = new List<string>();
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < a.Length; i++)
        {
            if (!a[i].StartsWith("--")) { words.Add(a[i]); continue; }
            var key = a[i][2..];
            if (WhamSwitches.Contains(key)) { o[key] = "true"; continue; }
            if (!WhamValues.Contains(key)) return WhamFail(stderr, $"--{key} is not a patches wham option; see concord help patches.");
            if (i + 1 >= a.Length || a[i + 1].StartsWith("--")) return WhamFail(stderr, $"--{key} needs a value.");
            o[key] = a[++i];
        }
        string? O(string k) => o.TryGetValue(k, out var v) ? v : null;
        var json = string.Equals(O("format")?.Trim(), "json", StringComparison.OrdinalIgnoreCase);
        if (O("format") is { } f && !f.Trim().Equals("json", StringComparison.OrdinalIgnoreCase) && !f.Trim().Equals("text", StringComparison.OrdinalIgnoreCase))
            return WhamFail(stderr, $"--format '{f}' is not text or json.");
        var verb = words.Count > 0 ? words[0].ToLowerInvariant() : "";

        // a refusal: the sentence on stderr, or with --format json a document on stdout that also says whether Concord
        // is offline (a json reader, the MCP tool say, must see it: Grok p336 note 2)
        int Refuse(string sentence, string key = ErrorKeys.Refused)
        {
            if (!json) return WhamFail(stderr, sentence, key);
            _errorKey = key;
            stdout.WriteLine(new JsonObject { ["ok"] = false, ["error"] = sentence, ["offline"] = NexusPost.OfflineOn }.ToJsonString(WhamJson));
            return 2;
        }

        if (verb == "read")
        {
            if (words.Count != 2) return Refuse("read needs one saved discovery file: concord patches wham read FILE.");
            try
            {
                var saved = Wham.ReadDiscovery(words[1]);
                stdout.WriteLine(json ? WhamSummaryJson(saved.Record, saved.Path, saved.Sha256, "saved").ToJsonString(WhamJson) : WhamSummaryText(saved.Record, saved.Path, saved.Sha256));
                return 0;
            }
            catch (WhamRefusal e) { return Refuse(e.Message + "."); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Refuse($"'{words[1]}' could not be read ({e.Message.Trim()})."); }
        }

        int Number(string key, int fallback) =>
            O(key) is not { } raw ? fallback : int.TryParse(raw, out var n) ? n : throw new WhamRefusal($"--{key} '{raw}' is not a whole number");

        var exe = O("use-wham-exe") != null;
        if (!exe && WhamExeOnly.FirstOrDefault(k => O(k) != null) is { } exeOpt)
            return Refuse($"--{exeOpt} is for WHAM's own program: add --use-wham-exe (Concord answers both lookups itself without it).");
        var previousForced = NexusPost.Forced;
        if (O("offline") != null) NexusPost.Forced = true;
        try
        {
            JsonObject query;
            switch (verb)
            {
                case "search-files" when words.Count == 1:
                    if (O("name") is not { } name) return Refuse("search-files needs --name FILE (an exact filename, no folder, no wildcards).");
                    if (O("page-size") != null || O("max-pages") != null) return Refuse("--page-size and --max-pages are for dependents.");
                    query = Wham.SearchFilesQuery(name, Number("max-results", 1000));
                    break;
                case "dependents" when words.Count == 2:
                    if (O("name") != null || O("max-results") != null) return Refuse("--name and --max-results are for search-files.");
                    if (!long.TryParse(words[1], out var modId)) return Refuse($"'{words[1]}' is not a Nexus mod id.");
                    query = Wham.DependentsQuery(modId, Number("page-size", 200), Number("max-pages", 5));
                    break;
                default:
                    return Refuse($"'{string.Join(" ", words)}' is not a patches wham command. Usage:\n" + WhamUsage.TrimEnd());
            }
            var timeout = Number("timeout", 600);
            Wham.ValidateQuery(query);
            if (timeout is < 1 or > 3600) return Refuse("--timeout must be between 1 and 3600 seconds.");
            // Concord's Internet switch: WHAM's program is refused before it is looked for or started
            if (exe && NexusPost.OfflineOn) return Refuse(Wham.OfflineSentence);

            // the saved answers live in the workspace (decisions\patch-search\wham); --out names another new file
            string? savedDir = null;
            var root = O("workspace") ?? DefaultWorkspace();
            if (root != null && Directory.Exists(root))
                savedDir = Path.Combine(Workspace.Open(root).DecisionsDir, "patch-search", "wham");

            // offline: nothing is asked; the newest saved answer to the same question, with its date
            if (NexusPost.OfflineOn)
            {
                var saved = savedDir == null ? null : NexusLookup.FindSaved(savedDir, query);
                if (saved == null && O("out") is { } o2) saved = NexusLookup.FindSaved(Path.GetDirectoryName(Path.GetFullPath(o2))!, query);
                if (saved == null) return Refuse(NexusLookup.OfflineNoSaved + ".", ErrorKeys.OfflineNoAnswer);
                stdout.WriteLine(json ? WhamSummaryJson(saved.Record, saved.Path, saved.Sha256, "saved").ToJsonString(WhamJson)
                    : $"Concord is offline, so Nexus was not asked. The saved answer from {WhamWhen(saved.Record)}:\n" + WhamSummaryText(saved.Record, saved.Path, saved.Sha256));
                return WhamEnd(saved.Record);
            }

            string outPath;
            if (O("out") is { } given) outPath = Path.GetFullPath(given);
            else
            {
                if (savedDir == null)
                    return Refuse("no workspace to save the discovery in: name a new file with --out, or run concord init first.");
                var key = WhamStr(query["command"]) == "search-files" ? WhamSlug(WhamStr(query["name"])) : query["modId"]!.ToString();
                outPath = Path.Combine(savedDir, $"{WhamStr(query["command"])}-{key}-{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}.json");
            }
            if (File.Exists(outPath) || Directory.Exists(outPath)) return Refuse($"--out '{outPath}' already exists; choose a new discovery file.");

            if (!exe)
            {
                var native = NexusLookup.Discover(query, LookupPostOverride, LookupDelayOverride);
                try { Wham.WriteNew(outPath, native); }
                catch (IOException) when (File.Exists(outPath)) { return Refuse($"--out '{outPath}' was created by something else meanwhile; nothing was replaced. Run again with a new file."); }
                var nsha = Wham.Sha256(File.ReadAllBytes(outPath));
                stdout.WriteLine(json ? WhamSummaryJson(native, outPath, nsha, "nexus").ToJsonString(WhamJson) : WhamSummaryText(native, outPath, nsha));
                return WhamEnd(native);
            }

            var found = Wham.Locate(O("tool"), WhamPathOverride);
            foreach (var note in found.Notes) stderr.WriteLine(note);
            var state = O("state") is { } s ? Path.GetFullPath(s) : Wham.DefaultStateDir;
            var doc = Wham.Discover(found.Path, query, state, timeout, WhamExecuteOverride);
            try { Wham.WriteNew(outPath, doc); }
            catch (IOException) when (File.Exists(outPath)) { return Refuse($"--out '{outPath}' was created by something else meanwhile; nothing was replaced. Run again with a new file."); }
            var sha = Wham.Sha256(File.ReadAllBytes(outPath));
            stdout.WriteLine(json ? WhamSummaryJson(doc, outPath, sha, "wham-exe").ToJsonString(WhamJson) : $"WHAM found at {found.Where} ({found.Path}).\n" + WhamSummaryText(doc, outPath, sha));
            return WhamEnd(doc);
        }
        catch (WhamRefusal e) { return Refuse(e.Message + "."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Refuse($"a file or folder could not be used ({e.Message.Trim()}); check the paths and retry."); }
        finally { NexusPost.Forced = previousForced; }
    }

    /// <summary>Where WHAM is, for concord tools list (its own places: --tool aside, the same order a discovery uses).</summary>
    internal static Concord.Core.Setup.ToolFinder.Found WhamToolFound()
    {
        try
        {
            var l = Wham.Locate(null, WhamPathOverride);
            return new Concord.Core.Setup.ToolFinder.Found(l.Path, l.Where, l.Notes);
        }
        catch (WhamRefusal e) { return new Concord.Core.Setup.ToolFinder.Found(null, "", [e.Message]); }
    }

    private static readonly JsonSerializerOptions WhamJson = new()
        { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string WhamStr(JsonNode? n) => n!.GetValue<string>();

    private static long? WhamLong(JsonNode? n) => n is JsonValue && long.TryParse(n.ToJsonString(), out var l) ? l : null;

    private static string WhamSlug(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => bad.Contains(c) || c == ' ' ? '_' : c).ToArray());
        return s.Length > 80 ? s[..80] : s;
    }

    /// <summary>SkySteward's command-line answer (out, pages, complete, unreadSources) plus the file's sha256, and for a reader that
    /// shows the answer (the window, an AI app): where it came from (nexus: asked now; saved: a saved answer, offline or
    /// read; wham-exe: WHAM's program), when, the question, the candidates and what was not covered or not read.</summary>
    private static JsonObject WhamSummaryJson(JsonObject doc, string path, string sha, string source)
    {
        var cov = doc["coverage"]!;
        var cands = new JsonArray();
        foreach (var c in doc["candidates"]!.AsArray().Take(200)) cands.Add(c!.DeepClone());
        var unread = new JsonArray();
        foreach (var u in cov["unreadSources"]!.AsArray()) unread.Add(WhamStr(u!["why"]));
        return new JsonObject
        {
            ["ok"] = true, ["offline"] = NexusPost.OfflineOn, ["out"] = path, ["sha256"] = sha, ["pages"] = doc["pageIds"]!.AsArray().Count,
            ["complete"] = cov["complete"]!.GetValue<bool>(), ["unreadSources"] = cov["unreadSources"]!.AsArray().Count,
            ["source"] = source, ["provider"] = doc["provider"]!.DeepClone(), ["createdUtc"] = doc["createdUtc"]!.DeepClone(),
            ["question"] = WhamAsked(doc), ["query"] = doc["query"]!.DeepClone(), ["total"] = cov["total"]?.DeepClone(),
            ["candidates"] = cands, ["candidateCount"] = doc["candidates"]!.AsArray().Count, ["unread"] = unread,
            ["notCovered"] = cov["notCovered"]!.DeepClone(), ["hitMeaning"] = doc["hitMeaning"]?.DeepClone(), ["otherNames"] = WhamLong(cov["otherNames"]) ?? 0,
        };
    }

    private static string WhamAsked(JsonObject doc)
    {
        var q = doc["query"]!;
        return WhamStr(q["command"]) == "search-files" ? $"archives holding {WhamStr(q["name"])}" : $"pages that declare a dependency on mod {q["modId"]}" +
            (doc["requiredMod"]?["name"] is { } n ? $" ({WhamStr(n)})" : "");
    }

    /// <summary>When a record was made, for a person: "2026-12-22 13:40 UTC".</summary>
    private static string WhamWhen(JsonObject doc) =>
        DateTime.TryParse(WhamStr(doc["createdUtc"]), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t)
            ? t.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " UTC" : WhamStr(doc["createdUtc"]);

    private static string WhamSummaryText(JsonObject doc, string path, string sha)
    {
        var cov = doc["coverage"]!;
        var asked = WhamAsked(doc);
        var who = WhamStr(doc["provider"]) == NexusLookup.Provider
            ? $"Nexus lookup by Concord (method from WHAM by Cecell), asked {WhamWhen(doc)}"
            : $"WHAM {(doc["tool"]!["version"] is { } v ? WhamStr(v) : "(version not verified)")}";
        var lines = new List<string>
        {
            $"{who}, {asked}: {doc["pageIds"]!.AsArray().Count} candidate page(s), " +
            $"{(cov["complete"]!.GetValue<bool>() ? "complete for this query" : "INCOMPLETE")} (total {cov["total"]?.ToString() ?? "unknown"}, returned {cov["returned"]}).",
        };
        foreach (var c in doc["candidates"]!.AsArray().Take(25))
            lines.Add($"  {c!["sourceUrl"]}  " + (c["path"] is { } p ? $"file {c["fileId"]}: {WhamStr(p)}" : WhamStr(c["name"]) +
                (c["notes"] is JsonValue nv && nv.GetValueKind() == JsonValueKind.String && nv.GetValue<string>().Trim().Length > 0 ? $" ({nv.GetValue<string>().Trim()})" : "")));
        if (doc["candidates"]!.AsArray().Count > 25) lines.Add($"  ... {doc["candidates"]!.AsArray().Count - 25} more in the file");
        foreach (var s in cov["skipped"]!.AsArray()) lines.Add($"  skipped mod {s!["modId"]} (game {s["gameId"]}): {WhamStr(s["why"])}");
        if (WhamLong(cov["otherNames"]) is > 0 and var other)
            lines.Add($"  left out: {other} index row(s) of another file name (Nexus's index also matches longer names with the same words); not an exact match");
        foreach (var u in cov["unreadSources"]!.AsArray()) lines.Add($"  not read: {WhamStr(u!["why"])}");
        lines.Add("  not covered: " + string.Join("; ", cov["notCovered"]!.AsArray().Select(WhamStr)));
        lines.Add("  A match is a candidate page to inspect, not a patch; a complete answer says nothing about undeclared dependencies or unindexed archives.");
        lines.Add($"Saved: {path} (sha256 {sha}).");
        return string.Join("\n", lines);
    }

    /// <summary>Exit 0 for a complete answer; 1 with the key "incomplete" for a saved one that is not (no failed run).</summary>
    private static int WhamEnd(JsonObject doc)
    {
        if (doc["coverage"]!["complete"]!.GetValue<bool>()) return 0;
        _errorKey = ErrorKeys.Incomplete;
        return 1;
    }

    private static int WhamFail(TextWriter stderr, string sentence, string key = ErrorKeys.Refused)
    {
        _errorKey = key;
        stderr.WriteLine("error: " + sentence);
        return 2;
    }
}
