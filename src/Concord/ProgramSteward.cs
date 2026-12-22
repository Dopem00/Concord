using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Steward.Catalog;

namespace Concord.Cli;

/// <summary>concord catalog: the Nexus page catalogue ported from SkySteward by Piranha91 (src/Concord.Core/Steward/Catalog).
/// Pages, their whole file lists, archive listings and history, held in one folder per Windows user
/// (CONCORD_CATALOG_DIR, else %LOCALAPPDATA%\Concord\nexus-catalog). Only add, page and refresh can ask Nexus, and not when
/// Concord is offline (CONCORD_OFFLINE / --offline): then the catalogue is built with no source at all and serves what
/// it holds; a page it does not hold is refused by name, never shown empty. Status, search, history, import and where
/// never ask. Exit 0 answered, 2 refused (the sentence on stderr as text, in the document as json).</summary>
public static partial class Program
{
    internal const string CatalogUsage =
        "  catalog [status] | where | page ID | add IDS | refresh stale|all|force [--mods IDS] | import PATH... | history ID\n" +
        "      | search \"NAME|ALIAS, OTHER\" [--mods IDS] [--page-name] | names [--facts FILE] --out FILE [--declare PLUGIN=NAME]... [--fetch]\n" +
        "      [--refresh offline|if-stale|force] [--max-requests N] [--offset N] [--limit N] [--categories LIST] [--status live,retired,removed]\n" +
        "      [--snapshot TOKEN] [--format text|json] [--store DIR] [--offline]   the Nexus page catalogue (from SkySteward by Piranha91):\n" +
        "                 pages, whole file lists, archive listings, history, file search; only page / add / refresh ask Nexus\n";

    private static readonly HashSet<string> CatalogSwitches = new(StringComparer.OrdinalIgnoreCase) { "offline", "page-name", "fetch" };

    private static readonly HashSet<string> CatalogValues = new(StringComparer.OrdinalIgnoreCase)
        { "refresh", "max-requests", "offset", "limit", "categories", "status", "snapshot", "format", "store", "mods", "facts", "out", "declare", "workspace" };

    /// <summary>The catalogue's source for one command, built only when the command may ask Nexus (tests replace it).</summary>
    internal static Func<INexusSource>? CatalogSourceOverride;

    /// <summary>The clock the catalogue reads (tests replace it).</summary>
    internal static Func<DateTimeOffset>? CatalogClockOverride;

    /// <summary>a: the arguments after "catalog". Its own reader: catalogue options never borrow the next word by accident,
    /// and --declare may repeat.</summary>
    internal static int RunCatalog(string[] a, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        var words = new List<string>();
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var declares = new List<string>();
        for (var i = 0; i < a.Length; i++)
        {
            if (!a[i].StartsWith("--")) { words.Add(a[i]); continue; }
            var key = a[i][2..];
            if (CatalogSwitches.Contains(key)) { o[key] = "true"; continue; }
            if (!CatalogValues.Contains(key)) return CatalogFail(stderr, $"--{key} is not a catalog option; see concord help catalog.");
            if (i + 1 >= a.Length) return CatalogFail(stderr, $"--{key} needs a value.");
            if (key.Equals("declare", StringComparison.OrdinalIgnoreCase)) declares.Add(a[++i]);
            else o[key] = a[++i];
        }
        var verb = words.Count > 0 ? words[0].ToLowerInvariant() : "status";
        var rest = words.Skip(1).ToList();
        string? O(string k) => o.TryGetValue(k, out var v) ? v : null;

        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in new[] { "max-requests", "offset", "limit" })
            if (O(k) is { } raw)
            {
                if (!int.TryParse(raw, out var n)) return CatalogFail(stderr, $"--{k} '{raw}' is not a whole number.");
                numbers[k] = n;
            }

        // Concord's Internet switch (M17): --offline for this command, CONCORD_OFFLINE for the process
        var previousForced = NexusPost.Forced;
        if (O("offline") != null) NexusPost.Forced = true;
        var offline = NexusPost.OfflineOn;
        var options = new NexusCatalogOptions();
        if (O("store") is { } store) options.Dir = Path.GetFullPath(store);
        if (CatalogClockOverride is { } clock) options.Clock = clock;
        options.Note = line => stderr.WriteLine(line);
        if (verb == "where") { stdout.WriteLine(options.Dir); NexusPost.Forced = previousForced; return 0; }

        // only these can ask Nexus: a page view (refresh other than offline), add, refresh, names --fetch
        var asks = verb switch
        {
            "page" or "add" => !string.Equals(O("refresh")?.Trim(), "offline", StringComparison.OrdinalIgnoreCase),
            "refresh" => true,
            "names" => O("fetch") != null,
            _ => false,
        };
        INexusSource? source = null;
        if (asks && !offline) options.Source = source = CatalogSourceOverride?.Invoke() ?? new LiveSource();
        else if (asks) options.NoSourceNote = NexusPost.OfflineSentence;

        try
        {
            using var catalog = new NexusCatalog(options);
            var json = string.Equals(O("format")?.Trim(), "json", StringComparison.OrdinalIgnoreCase);
            string answer;
            RefreshTally? did = null; // what add / refresh came to
            switch (verb)
            {
                case "status" when rest.Count == 0:
                    answer = CatalogCommands.CatalogView(catalog, format: O("format")).GetAwaiter().GetResult();
                    break;
                case "page" when rest.Count == 1:
                    answer = CatalogCommands.CatalogView(catalog, page: rest[0], refresh: O("refresh"), max_requests: numbers.GetValueOrDefault("max-requests", 10),
                        offset: numbers.GetValueOrDefault("offset", 0), limit: numbers.GetValueOrDefault("limit", 50), categories: O("categories"),
                        status: O("status"), snapshot: O("snapshot"), format: O("format")).GetAwaiter().GetResult();
                    break;
                case "add" when rest.Count >= 1:
                    answer = CatalogCommands.CatalogView(catalog, add: string.Join(",", rest), refresh: O("refresh"),
                        max_requests: numbers.GetValueOrDefault("max-requests", 10), format: O("format"), tally: t => did = t).GetAwaiter().GetResult();
                    break;
                case "refresh" when rest.Count == 1:
                    answer = CatalogCommands.CatalogView(catalog, refresh: rest[0], mods: O("mods"),
                        max_requests: numbers.GetValueOrDefault("max-requests", 10), format: O("format"), tally: t => did = t).GetAwaiter().GetResult();
                    break;
                case "import" when rest.Count >= 1:
                    answer = CatalogCommands.CatalogView(catalog, import: string.Join("\n", rest), format: O("format")).GetAwaiter().GetResult();
                    break;
                case "search" when rest.Count >= 1:
                    answer = CatalogCommands.FileSearch(catalog, string.Join(", ", rest), O("mods"), O("categories"), O("status"),
                        O("page-name") != null, numbers.GetValueOrDefault("offset", 0), numbers.GetValueOrDefault("limit", 25), O("snapshot"), O("format"));
                    break;
                case "history" when rest.Count == 1:
                    answer = CatalogCommands.HistoryView(catalog, rest[0], O("format"));
                    break;
                case "names" when rest.Count == 0:
                    return CatalogNames(catalog, O("facts"), O("out"), declares, O("fetch") != null, O("workspace"), stdout, stderr);
                default:
                    return CatalogFail(stderr, $"'{string.Join(" ", words)}' is not a catalog command. Usage:\n" + CatalogUsage.TrimEnd());
            }
            if (offline && asks && !json) stdout.WriteLine(NexusPost.OfflineSentence);
            // a json reader (the MCP tool) learns it too that nothing was checked against Nexus (Grok p336 (2))
            if (offline && asks && json && TryJsonObject(answer) is { } jo)
            {
                jo["offline"] = true;
                jo["offlineNote"] = NexusPost.OfflineSentence;
                answer = jo.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
            if (CatalogCommands.IsRefusal(answer)) _errorKey = ErrorKeys.Refused;
            if (CatalogCommands.IsRefusal(answer) && !json) { stderr.WriteLine(answer); return 2; }
            stdout.WriteLine(answer);
            if (CatalogCommands.IsRefusal(answer)) return 2;
            // Nexus was asked and nothing was saved: a failed save, never a finished one (review 22 Dec, S3). Offline is no
            // failure: nothing was asked, and the answer says so.
            if (!offline && did is { Saved: 0, NotSaved: > 0 })
            {
                if (!json) stderr.WriteLine($"error: nothing was saved: {did.Why}");
                return 1;
            }
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return CatalogFail(stderr, $"the catalogue folder '{options.Dir}' could not be used ({e.Message.Trim()}). Name a writable folder with --store.");
        }
        finally
        {
            (source as IDisposable)?.Dispose();
            NexusPost.Forced = previousForced;
        }
    }

    /// <summary>concord catalog names: each active plugin's mod name (declared, the Nexus page name from the catalogue, else
    /// the MO2 folder with the reason), from SkySteward's profile-facts file or from this workspace's MO2 profile.</summary>
    private static int CatalogNames(NexusCatalog catalog, string? factsPath, string? outPath, List<string> declares, bool fetch,
        string? workspace, TextWriter stdout, TextWriter stderr)
    {
        if (outPath == null) return CatalogFail(stderr, "names needs --out FILE (a new file the names document is written to).");
        if (File.Exists(outPath)) return CatalogFail(stderr, $"--out '{outPath}' already exists; choose a new file.");
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in declares)
        {
            var eq = d.IndexOf('=');
            if (eq <= 0 || d[..eq].Trim().Length == 0 || d[(eq + 1)..].Trim().Length == 0)
                return CatalogFail(stderr, $"--declare '{d}' is not PLUGIN=NAME.");
            declared[d[..eq].Trim()] = d[(eq + 1)..].Trim();
        }
        ModNames.Input input;
        JsonObject? factsRef = null;
        try
        {
            if (factsPath != null)
            {
                input = ModNames.FromFacts(JsonNode.Parse(File.ReadAllBytes(factsPath)));
                factsRef = new JsonObject { ["path"] = Path.GetFullPath(factsPath), ["sha256"] = ModNames.Sha(factsPath) };
            }
            else
            {
                var ws = OpenWorkspace(workspace == null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["workspace"] = workspace });
                input = ModNames.FromProfile(new Profile(new Instance(ws.Config.Instance), ws.Config.Profile));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        {
            return CatalogFail(stderr, $"the plugin owners could not be read ({e.Message.Trim()}); give SkySteward profile facts with --facts or a workspace.");
        }
        var (names, doc) = ModNames.Resolve(input, catalog, declared, fetch, CatalogClockOverride);
        if (factsRef != null) doc["facts"] = factsRef;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        Concord.Core.Util.AtomicFile.WriteAllText(outPath, doc.ToJsonString(new JsonSerializerOptions
            { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
        var unnamed = doc["unnamed"] is JsonArray u ? u.Count : 0;
        stdout.WriteLine(ModNames.Summary(names) + (unnamed > 0 ? $" {unnamed} active plugin(s) have no mod folder and are listed as unnamed." : ""));
        return 0;
    }

    private static JsonObject? TryJsonObject(string text)
    {
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static int CatalogFail(TextWriter stderr, string sentence)
    {
        _errorKey = ErrorKeys.Refused;
        stderr.WriteLine("error: " + sentence);
        return 2;
    }
}
