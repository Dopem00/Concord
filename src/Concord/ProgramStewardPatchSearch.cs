using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.PatchSearch;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord patches search | candidates: the patch search coverage record (SkySteward's patchsearch.py and the
/// patch-candidates record by Piranha91, ported into Concord.Core.Steward.PatchSearch). search asks the Nexus page
/// catalogue about one plugin pair and keeps every call and answer; candidates joins those records, the local hit lists
/// of patches local | pool | fomod and saved WHAM discovery into one record per pair, where each find stays a candidate,
/// not a fix, until a named check verifies or rejects it. Records go to the workspace's decisions\patch-search\ unless
/// --out names a place. Only search without --offline can ask Nexus, through the catalogue, and not when Concord is
/// offline. Exit 0 answered, 2 refused.</summary>
public static partial class Program
{
    internal const string PatchSearchUsage =
        "  patches search --pair PLUGIN=MODID=\"NAME|ALIAS\" --pair PLUGIN=MODID=TERMS [--hub ID]... [--discovery WHAM.json]...\n" +
        "      [--known A.esp,B.esp=PATCH.esp=PAGEID] [--merge patch-search.json] [--offline] [--max-requests N] [--store DIR] [--out NEW-DIR]\n" +
        "                 search the held Nexus pages for a patch of two mods; every call kept, unread sources listed, and whether\n" +
        "                 \"no patch\" may be said (from SkySteward by Piranha91)\n" +
        "  patches candidates build [--search patch-search.json]... [--local HITS.json]... [--pair A.esp B.esp]... [--previous FILE] [--out FILE]\n" +
        "      | check FILE... | new [--out FILE] | mark FILE --pair A.esp B.esp --file NAME --status verified|rejected|candidate\n" +
        "        [--found-by KIND] --by WHO --what CHECK --evidence PATH|URL... [--date YYYY-MM-DD] [--out FILE]\n" +
        "                 one record per pair: what was searched, every candidate (a candidate, not a fix) and who verified or rejected it\n";

    private static readonly HashSet<string> PatchSearchRepeat = new(StringComparer.OrdinalIgnoreCase) { "pair", "hub", "discovery", "search", "local", "evidence" };
    private static readonly HashSet<string> PatchSearchValues = new(StringComparer.OrdinalIgnoreCase)
        { "known", "merge", "max-requests", "store", "out", "workspace", "previous", "file", "status", "found-by", "by", "what", "date" };

    /// <summary>The catalogue's source for patches search (tests replace it); built only when the run may ask Nexus.</summary>
    internal static Func<INexusSource>? PatchSearchSourceOverride;

    /// <summary>The clock patches search and candidates read (tests replace it).</summary>
    internal static Func<DateTimeOffset>? PatchSearchClockOverride;

    /// <summary>a: the whole command line, a[0] "patches", a[1] "search" or "candidates".</summary>
    internal static int RunPatchSearch(string[] a, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        var sub = a.Length > 1 ? a[1].ToLowerInvariant() : "";
        var words = new List<string>();
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var many = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var pairs = new List<(string A, string B)>();
        var offline = false;
        for (var i = 2; i < a.Length; i++)
        {
            if (!a[i].StartsWith("--")) { words.Add(a[i]); continue; }
            var key = a[i][2..];
            if (key.Equals("offline", StringComparison.OrdinalIgnoreCase)) { offline = true; continue; }
            // candidates' --pair takes two plugin names (like patches local); search's takes PLUGIN=MODID=TERMS
            if (sub == "candidates" && key.Equals("pair", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 2 >= a.Length || a[i + 1].StartsWith("--") || a[i + 2].StartsWith("--") || a[i + 1].Trim().Length == 0 || a[i + 2].Trim().Length == 0)
                    return PatchSearchFail(stderr, "--pair needs two plugin filenames: --pair A.esp B.esp");
                pairs.Add((a[i + 1].Trim(), a[i + 2].Trim()));
                i += 2;
                continue;
            }
            if (!PatchSearchRepeat.Contains(key) && !PatchSearchValues.Contains(key))
                return PatchSearchFail(stderr, $"--{key} is not an option of concord patches {sub}; see concord help patches.");
            if (i + 1 >= a.Length) return PatchSearchFail(stderr, $"--{key} needs a value.");
            if (PatchSearchRepeat.Contains(key))
            {
                if (!many.TryGetValue(key, out var l)) many[key] = l = [];
                l.Add(a[++i]);
            }
            else o[key] = a[++i];
        }
        List<string> M(string k) => many.TryGetValue(k, out var v) ? v : [];
        var clock = PatchSearchClockOverride;
        var stamp = (clock?.Invoke() ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyyMMdd-HHmmss");

        try
        {
            switch (sub)
            {
                case "search" when words.Count == 0:
                    return PatchesSearch(o, M, offline, clock, stamp, stdout, stderr);
                case "candidates":
                    return PatchesCandidates(words, o, M, pairs, clock, stamp, stdout, stderr);
                default:
                    return PatchSearchFail(stderr, $"'{string.Join(" ", a.Skip(1))}' is not a patches search command. Usage:\n" + PatchSearchUsage.TrimEnd());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException)
        {
            return PatchSearchFail(stderr, e.Message.Trim());
        }
    }

    /// <summary>The workspace's decisions\patch-search folder, or null when there is no workspace (then --out is needed).</summary>
    private static string? PatchSearchHome(string? workspace)
    {
        var root = workspace ?? DefaultWorkspace();
        if (root is null || !File.Exists(Path.Combine(root, "workspace.json"))) return null;
        return Path.Combine(Workspace.Open(root).DecisionsDir, "patch-search");
    }

    private static int PatchesSearch(Dictionary<string, string> o, Func<string, List<string>> many, bool offline, Func<DateTimeOffset>? clock,
        string stamp, TextWriter stdout, TextWriter stderr)
    {
        string? O(string k) => o.TryGetValue(k, out var v) ? v : null;
        var maxRequests = 10;
        if (O("max-requests") is { } mr && (!int.TryParse(mr, out maxRequests) || maxRequests < 0))
            return PatchSearchFail(stderr, $"--max-requests '{mr}' is not a whole number of 0 or more.");
        var outDir = O("out");
        if (outDir is null)
        {
            var home = PatchSearchHome(O("workspace"));
            if (home is null) return PatchSearchFail(stderr, "there is no workspace to keep the search in: name a new folder with --out, or --workspace.");
            var names = many("pair").Select(p => p.Split('=')[0].Trim()).Select(n => Path.GetFileNameWithoutExtension(n)).ToList();
            var label = string.Join("+", names.Select(n => string.Concat(n.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ' ' ? '_' : c))));
            outDir = Path.Combine(home, $"{(label.Length > 80 ? label[..80] : label)}-{stamp}");
        }
        var previousForced = NexusPost.Forced;
        try
        {
            var options = new PatchSearchOptions(many("pair"), outDir, many("hub"), many("discovery"), O("known"), O("merge"), offline, maxRequests);
            var reason = NexusPost.OfflineOn ? NexusPost.OfflineSentence : null;
            NexusCatalog Open(bool mayAsk)
            {
                var co = new NexusCatalogOptions { Note = line => stderr.WriteLine(line) };
                if (O("store") is { } store) co.Dir = Path.GetFullPath(store);
                if (clock is not null) co.Clock = clock;
                if (mayAsk && !NexusPost.OfflineOn) co.Source = PatchSearchSourceOverride?.Invoke() ?? new LiveSource();
                else co.NoSourceNote = NexusPost.OfflineSentence;
                return new NexusCatalog(co);
            }
            var r = PatchSearch.Run(options, Open, clock, reason);
            if (r.Code != 0) { stderr.WriteLine(r.Line); return r.Code; }
            if (reason is not null && !offline) stdout.WriteLine(reason);
            stdout.WriteLine(r.Line);
            return 0;
        }
        finally { NexusPost.Forced = previousForced; }
    }

    private static int PatchesCandidates(List<string> words, Dictionary<string, string> o, Func<string, List<string>> many,
        List<(string A, string B)> pairs, Func<DateTimeOffset>? clock, string stamp, TextWriter stdout, TextWriter stderr)
    {
        string? O(string k) => o.TryGetValue(k, out var v) ? v : null;
        var verb = words.Count > 0 ? words[0].ToLowerInvariant() : "";
        var rest = words.Skip(1).ToList();
        string? DefaultOut(string name) => PatchSearchHome(O("workspace")) is { } home ? Path.Combine(home, name) : null;

        int Write(JsonObject doc, string? path, string what)
        {
            if (path is null) return PatchSearchFail(stderr, "there is no workspace to keep the record in: name a new file with --out, or --workspace.");
            if (File.Exists(path)) return PatchSearchFail(stderr, $"--out '{path}' already exists; a record is never overwritten. Choose a new file.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            Concord.Core.Util.AtomicFile.WriteAllText(path, doc.ToJsonString(new JsonSerializerOptions
                { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
            stdout.WriteLine($"{what} {Path.GetFullPath(path)}");
            return 0;
        }

        switch (verb)
        {
            case "new" when rest.Count == 0:
                return Write(PatchCandidates.Template(), O("out") ?? DefaultOut($"candidates-{stamp}.json"), "Wrote an empty patch-candidates record to");

            case "check" when rest.Count > 0:
            {
                var bad = 0;
                foreach (var f in rest)
                {
                    List<string> problems;
                    try { problems = PatchCandidates.Check(JsonNode.Parse(File.ReadAllText(f))); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
                    {
                        problems = [$"the file could not be read as JSON ({string.Join(' ', e.Message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))})"];
                    }
                    if (problems.Count == 0) { stdout.WriteLine($"{f}: holds."); continue; }
                    bad++;
                    stderr.WriteLine($"{f}: {problems.Count} problem(s)");
                    foreach (var s in problems) stderr.WriteLine($"  - {s}.");
                }
                return bad > 0 ? 2 : 0;
            }

            case "build" when rest.Count == 0:
            {
                var home = PatchSearchHome(O("workspace"));
                var searches = many("search");
                var locals = many("local");
                // nothing named: every patch-search record kept in this workspace, and the hit lists of patches local | pool | fomod
                if (searches.Count == 0 && home is not null && Directory.Exists(home))
                    searches = Directory.EnumerateFiles(home, "patch-search.json", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToList();
                if (locals.Count == 0 && home is not null)
                {
                    var state = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(home)!)!, "state", "patches");
                    locals = new[] { "patchfind.json", "poolprobe.json", "fomodprobe.json" }.Select(n => Path.Combine(state, n)).Where(File.Exists).ToList();
                }
                if (searches.Count == 0 && pairs.Count == 0)
                    return PatchSearchFail(stderr, "no patch-search record to build from: run concord patches search first, or name pairs with --pair A.esp B.esp for the local hit lists.");
                JsonObject? previous = null;
                if (O("previous") is { } prev)
                {
                    previous = JsonNode.Parse(File.ReadAllText(prev)) as JsonObject;
                    var problems = PatchCandidates.Check(previous);
                    if (problems.Count > 0) return PatchSearchFail(stderr, $"--previous '{prev}' does not hold: {string.Join("; ", problems)}.");
                }
                var doc = PatchCandidates.Compose(searches, locals, pairs, previous, clock);
                var held = PatchCandidates.Check(doc);
                if (held.Count > 0) return PatchSearchFail(stderr, "the built record would not hold (report this): " + string.Join("; ", held) + ".");
                var n = ((JsonArray)doc["pairs"]!).Count;
                var c = ((JsonArray)doc["pairs"]!).Sum(p => ((JsonArray)p!["candidates"]!).Count);
                stdout.WriteLine($"{n} pair(s), {c} candidate(s) from {searches.Count} search record(s) and {locals.Count} local hit list(s); "
                               + "every candidate is a candidate, not a fix, until a named check verifies or rejects it.");
                return Write(doc, O("out") ?? DefaultOut($"candidates-{stamp}.json"), "Wrote");
            }

            case "mark" when rest.Count == 1:
            {
                if (pairs.Count != 1) return PatchSearchFail(stderr, "mark needs one --pair A.esp B.esp.");
                if (O("file") is not { } file) return PatchSearchFail(stderr, "mark needs --file NAME (the candidate's file as the record names it).");
                if (O("status") is not { } status) return PatchSearchFail(stderr, "mark needs --status verified, rejected or candidate.");
                if (status != "candidate" && (O("by") is null || O("what") is null || many("evidence").Count == 0))
                    return PatchSearchFail(stderr, $"--status {status} needs the check that decided it: --by WHO --what CHECK --evidence PATH|URL.");
                if (O("date") is { } d && !PatchCandidates.Date(JsonValue.Create(d))) return PatchSearchFail(stderr, $"--date '{d}' is not YYYY-MM-DD.");
                var record = JsonNode.Parse(File.ReadAllText(rest[0])) as JsonObject ?? throw new InvalidDataException($"{rest[0]} is not a JSON object");
                var (doc, err) = PatchCandidates.Mark(record, pairs[0].A, pairs[0].B, file, O("found-by"), status, O("by"), O("what"), O("date"), many("evidence"), clock);
                if (err is not null) return PatchSearchFail(stderr, err);
                var outPath = O("out") ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(rest[0]))!, $"candidates-{stamp}.json");
                return Write(doc!, outPath, $"{file}: {status}. Wrote");
            }

            default:
                return PatchSearchFail(stderr, $"'candidates {string.Join(" ", words)}' is not a candidates command. Usage:\n" + PatchSearchUsage.TrimEnd());
        }
    }

    private static int PatchSearchFail(TextWriter stderr, string sentence)
    {
        _errorKey = ErrorKeys.Refused;
        stderr.WriteLine("error: " + sentence);
        return 2;
    }
}
