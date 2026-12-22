using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.PatchAge;

namespace Concord.Cli;

/// <summary>concord patches age | review: patch age, ported from SkySteward by Piranha91 (src/Concord.Core/Steward/PatchAge).
/// Which master release a patch might target, by the specific Nexus upload that holds each active plugin, read offline
/// from the catalogue, the profile facts and (when given) the installation ledger; then one pair prepared for review
/// (the earlier master staged outside MO2), compared by Concord's own reader, then by houseCARL, and joined. A date is a
/// reason to check, not proof. Nothing here downloads: a missing earlier upload is named for the user to fetch.
/// Exit 0 answered (gaps included), 2 refused.</summary>
public static partial class Program
{
    internal const string PatchAgeUsage =
        "  patches age --facts FILE --out NEW.json [--patch PLUGIN] [--master PLUGIN] [--file PLUGIN MOD FILE]... [--proposed MOD FILE]\n" +
        "      [--target FILE --basis TEXT] [--history DIR] [--store DIR]   patch age (from SkySteward by Piranha91): each patch -> master\n" +
        "                 pair by the Nexus upload that holds each plugin; a date is a reason to check, not proof (offline)\n" +
        "  patches review prepare (--age FILE | --facts FILE --archive ZIP --basis TEXT) --patch P --master M --out NEW-DIR\n" +
        "      [--archive ZIP | --download] [--member PATH] [--proposed-archive ZIP] [--proposed-member PATH] [--history DIR] [--7z EXE]\n" +
        "      | local --plan FILE | housecarl --plan FILE [--workspace DIR] | collect --plan FILE --out NEW.json\n" +
        "                 one pair: the earlier master staged outside MO2 (never downloaded: --download names the exact file), compared\n" +
        "                 by Concord's own reader (local), field by field by houseCARL (housecarl), joined by FormID (collect)\n";

    private static readonly HashSet<string> AgeValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "facts", "out", "patch", "master", "target", "basis", "history", "store", "age", "archive", "member",
        "proposed-archive", "proposed-member", "plan", "workspace", "7z",
    };

    /// <summary>Opens an installation ledger folder: Concord's installs reader (a capture folder) by default; tests put a
    /// fake in. Null: --history is refused by name and the folders' meta.ini file ids are the evidence.</summary>
    internal static readonly Func<string, IInstallHistory> DefaultHistoryOpener = LedgerHistory.Open;
    internal static Func<string, IInstallHistory>? InstallHistoryOpener = DefaultHistoryOpener;

    /// <summary>The catalogue folder for tests (null: --store, else Concord's per-user catalogue).</summary>
    internal static string? PatchAgeStoreOverride;

    /// <summary>a: the arguments after "patches" (age ... | review ...).</summary>
    internal static int RunPatchAge(string[] a, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        var words = new List<string>();
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(string, int, int)>();
        (int, int)? proposed = null;
        var download = false;
        try
        {
            for (var i = 0; i < a.Length; i++)
            {
                if (!a[i].StartsWith("--")) { words.Add(a[i]); continue; }
                var key = a[i][2..];
                if (key.Equals("download", StringComparison.OrdinalIgnoreCase)) { download = true; continue; }
                if (key.Equals("file", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 3 >= a.Length || !int.TryParse(a[i + 2], out var m) || !int.TryParse(a[i + 3], out var f))
                        return AgeFail(stderr, "--file needs PLUGIN MOD FILE (two numbers).");
                    files.Add((a[i + 1], m, f));
                    i += 3;
                    continue;
                }
                if (key.Equals("proposed", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 2 >= a.Length || !int.TryParse(a[i + 1], out var m) || !int.TryParse(a[i + 2], out var f))
                        return AgeFail(stderr, "--proposed needs MOD FILE (two numbers).");
                    proposed = (m, f);
                    i += 2;
                    continue;
                }
                if (!AgeValues.Contains(key)) return AgeFail(stderr, $"--{key} is not a patches age / review option; see concord help patches.");
                if (i + 1 >= a.Length) return AgeFail(stderr, $"--{key} needs a value.");
                o[key] = a[++i];
            }
            string? O(string k) => o.TryGetValue(k, out var v) ? v : null;
            IInstallHistory? History()
            {
                if (O("history") is not { } dir) return null;
                if (InstallHistoryOpener == null)
                    throw new AgeRefusal("--history needs Concord's installation ledger reader (concord installs), which this build does not " +
                                         "have yet; without it the mod folders' meta.ini file ids are the evidence");
                return InstallHistoryOpener(dir);
            }
            int? target = null;
            if (O("target") is { } t)
            {
                if (!int.TryParse(t, out var n)) return AgeFail(stderr, "--target needs a file id (a number).");
                target = n;
            }
            var verb = words.Count > 0 ? words[0].ToLowerInvariant() : "";
            if (O("7z") is { } sz) Baseline.SevenZipOverride = sz;
            List<string> lines;
            if (verb == "age")
            {
                if (O("facts") is not { } facts || O("out") is not { } output)
                    return AgeFail(stderr, "patches age needs --facts FILE (concord author facts writes them) and --out NEW.json.");
                if (File.Exists(output) || Directory.Exists(output) || !output.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    return AgeFail(stderr, "--out must name a new JSON file.");
                var store = O("store") ?? PatchAgeStoreOverride;
                // offline by construction: no source, so the catalogue can only read what it holds
                using var catalog = new NexusCatalog(store != null ? new NexusCatalogOptions { Dir = store } : new NexusCatalogOptions());
                var report = PatchAge.Audit(new PatchAge.Options
                {
                    Facts = facts, Patch = O("patch"), Master = O("master"), History = History(), Files = files, Proposed = proposed,
                    Target = target, Basis = O("basis"), Store = store,
                }, catalog);
                PatchAge.Save(output, report);
                lines = PatchAge.Lines(report, Path.GetFullPath(output)).ToList();
            }
            else if (verb == "review")
            {
                var step = words.Count > 1 ? words[1].ToLowerInvariant() : "";
                string Need(string k) => O(k) ?? throw new AgeRefusal($"review {step} needs --{k}");
                lines = step switch
                {
                    "prepare" => PatchReview.Prepare(new PatchReview.PrepareOptions
                    {
                        Age = O("age"), Facts = O("facts"), Basis = O("basis"), Patch = Need("patch"), Master = Need("master"), Out = Need("out"),
                        Archive = O("archive"), Download = download, Member = O("member"), ProposedArchive = O("proposed-archive"),
                        ProposedMember = O("proposed-member"), History = History(), OpenHistory = InstallHistoryOpener,
                    }),
                    "local" => PatchReview.Local(Need("plan")),
                    "housecarl" => ReviewHouseCarl(Need("plan"), o),
                    "collect" => PatchReview.Collect(Need("plan"), Path.GetFullPath(Need("out"))),
                    _ => throw new AgeRefusal($"'{step}' is not a review step: prepare, local, housecarl or collect"),
                };
            }
            else return AgeFail(stderr, $"'{verb}' is not a patch age command. Usage:\n" + PatchAgeUsage.TrimEnd());
            foreach (var line in lines) stdout.WriteLine(line);
            return 0;
        }
        catch (Exception e) when (e is AgeRefusal or IOException or UnauthorizedAccessException or InvalidOperationException
                                       or InvalidDataException or ArgumentException)
        {
            return AgeFail(stderr, string.Join(' ', e.Message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) +
                                   " — check the inputs and write the facts again if the profile changed.");
        }
    }

    /// <summary>houseCARL reads the profile MO2 has selected: the plan must be for the workspace's instance and profile.</summary>
    private static List<string> ReviewHouseCarl(string plan, Dictionary<string, string> o)
    {
        var ws = OpenWorkspace(o);
        var doc = JsonNode.Parse(File.ReadAllText(plan)) as JsonObject;
        if (!string.Equals(Path.GetFullPath(doc?["instance"]?.ToString() ?? ""), Path.GetFullPath(ws.Config.Instance), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(doc?["profile"]?.ToString(), ws.Config.Profile, StringComparison.OrdinalIgnoreCase))
            throw new AgeRefusal($"the plan is for another instance or profile than the workspace ({ws.Config.Profile})");
        return PatchReview.HouseCarl(plan);
    }

    private static int AgeFail(TextWriter stderr, string message)
    {
        _errorKey = ErrorKeys.Refused;
        stderr.WriteLine("REFUSED: " + message);
        return 2;
    }
}
