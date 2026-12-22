using Concord.Core.Steward.AuthorReading;
using Concord.Core.Steward.Catalog;

namespace Concord.Cli;

/// <summary>concord author: quote-checked author reading, ported from SkySteward by Piranha91
/// (src/Concord.Core/Steward/AuthorReading). prepare turns whole saved Nexus pages (a saved archive, or the page the
/// Nexus catalogue holds) into numbered passages, with optional profile facts; an AI reads them and writes claims;
/// verify refuses any claim whose quote is not byte-exact at its stated span, resolves its mods and plugins against
/// the facts, and keeps only resolved order claims with a true condition as advisory rules ("AI reading of the
/// author's page"). Nothing here asks Nexus or writes the catalogue, the instance or the game: a page not held is
/// unavailable by name (hold it first with concord catalog add ID). Exit 0 done, 2 refused.</summary>
public static partial class Program
{
    internal const string AuthorUsage =
        "  author prepare --mod ID [--page [ID=]FILE]... [--with ID]... [--store DIR] [--facts-from-workspace | --instance DIR --profile NAME\n" +
        "      [--game DIR]] --out NEW-DIR | facts [--instance DIR --profile NAME [--game DIR]] --out NEW-DIR\n" +
        "      | verify --pages FILE [--claims FILE] [--facts FILE] --out NEW-DIR   author reading (from SkySteward by Piranha91): whole\n" +
        "                 pages as passages, an AI's quoted claims checked byte for byte, advisory order rules + clashes; no network\n";

    private static readonly HashSet<string> AuthorSwitches = new(StringComparer.OrdinalIgnoreCase) { "facts-from-workspace" };

    private static readonly HashSet<string> AuthorValues = new(StringComparer.OrdinalIgnoreCase)
        { "mod", "page", "with", "store", "catalog", "instance", "profile", "game", "out", "pages", "claims", "facts", "workspace" };

    private static readonly HashSet<string> AuthorRepeats = new(StringComparer.OrdinalIgnoreCase) { "page", "with" };

    /// <summary>a: the arguments after "author". Its own reader: --page and --with repeat, and an option never takes the
    /// next option as its value.</summary>
    internal static int RunAuthor(string[] a, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        var words = new List<string>();
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var many = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["page"] = [], ["with"] = [] };
        for (var i = 0; i < a.Length; i++)
        {
            if (!a[i].StartsWith("--")) { words.Add(a[i]); continue; }
            var key = a[i][2..];
            if (AuthorSwitches.Contains(key)) { o[key] = "true"; continue; }
            if (!AuthorValues.Contains(key)) return AuthorFail(stderr, $"unknown option --{key}; see concord help author.");
            if (i + 1 >= a.Length || a[i + 1].StartsWith("--", StringComparison.Ordinal)) return AuthorFail(stderr, $"--{key} needs a value.");
            if (AuthorRepeats.Contains(key)) many[key].Add(a[++i]);
            else if (!o.TryAdd(key, a[++i])) return AuthorFail(stderr, $"--{key} is given twice.");
        }
        string? O(string k) => o.TryGetValue(k, out var v) ? v : null;
        var verb = words.Count > 0 ? words[0].ToLowerInvariant() : "";
        if (words.Count != 1) return AuthorFail(stderr, $"'{string.Join(" ", words)}' is not an author command. Usage:\n" + AuthorUsage.TrimEnd());
        if (O("out") is not { } output) return AuthorFail(stderr, "--out NEW-DIR is required (a new or empty evidence folder).");

        if (verb == "verify")
        {
            // --workspace changes nothing here, and Concord Desktop adds it to every command (B3)
            if (many["page"].Count + many["with"].Count > 0 || new[] { "mod", "store", "catalog", "instance", "profile", "game" }.Any(o.ContainsKey) ||
                O("facts-from-workspace") != null)
                return AuthorFail(stderr, "verify takes --pages, --claims, --facts and --out only.");
            if (O("pages") is not { } pages) return AuthorFail(stderr, "verify needs --pages FILE (the pages.json prepare wrote).");
            var (exit, message) = Verify.Files(pages, O("claims"), O("facts"), output);
            (exit == 0 ? stdout : stderr).WriteLine(message);
            return exit;
        }
        if (verb is not ("prepare" or "facts")) return AuthorFail(stderr, $"'{verb}' is not an author command. Usage:\n" + AuthorUsage.TrimEnd());
        if (O("pages") != null || O("claims") != null || O("facts") != null)
            return AuthorFail(stderr, "--pages, --claims and --facts belong to author verify.");
        var r = new PageText.Request { Output = output, FactsOnly = verb == "facts" };
        try
        {
            if (O("mod") is { } mod) r.Target = PageText.Id(mod);
            foreach (var w in many["with"]) r.Neighbours.Add(PageText.Id(w));
            foreach (var p in many["page"]) PageText.AddPage(r, p);
            if (verb == "prepare")
            {
                if (O("store") != null && O("catalog") != null) return AuthorFail(stderr, "--store and --catalog name the same folder; give one.");
                // the pages not given as files come from the Nexus catalogue: the named one, else this user's
                var held = r.Pages.Count + r.BarePages.Count;
                if (r.Target != null && held < 1 + r.Neighbours.Distinct().Count(n => n != r.Target))
                    r.Catalog = O("store") ?? O("catalog") ?? NexusCatalogLocation.Resolve();
                else if ((O("store") ?? O("catalog")) is { } named) r.Catalog = named;
            }
            else if (O("mod") != null || many["page"].Count + many["with"].Count > 0 || O("store") != null || O("catalog") != null)
                return AuthorFail(stderr, "facts take the profile (--instance and --profile, or the workspace's) and --out alone.");
            if (O("facts-from-workspace") != null || (verb == "facts" && O("instance") == null))
            {
                if (O("instance") != null || O("profile") != null) return AuthorFail(stderr, "give the workspace's profile or --instance/--profile, not both.");
                var ws = OpenWorkspace(O("workspace") is { } wsDir ? new Dictionary<string, string> { ["workspace"] = wsDir } : new Dictionary<string, string>());
                r.Instance = ws.Config.Instance;
                r.Profile = ws.Config.Profile;
            }
            else
            {
                r.Instance = O("instance");
                r.Profile = O("profile");
            }
            r.Game = O("game");
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException)
        {
            return AuthorFail(stderr, e.Message.Trim());
        }
        var result = PageText.Prepare(r);
        (result.Exit == 0 ? stdout : stderr).WriteLine(result.Message);
        return result.Exit;
    }

    private static int AuthorFail(TextWriter stderr, string sentence)
    {
        _errorKey = ErrorKeys.Refused;
        stderr.WriteLine("REFUSED: " + sentence);
        return 2;
    }
}
