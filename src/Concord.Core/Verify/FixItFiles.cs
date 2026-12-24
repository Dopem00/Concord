using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One file of a Nexus page with what its author wrote about it. Date: unix seconds. Size: KB.</summary>
public sealed record PageFile(long FileId, string Name, string Version, string Category, long Date, long Size, string Description);

/// <summary>A page's files and when Nexus was asked. Missing = Nexus answered and does not know the page.</summary>
public sealed class FilePage
{
    public string ModId { get; set; } = "";
    public string? Name { get; set; }
    public string Asked { get; set; } = "";
    public bool Missing { get; set; }
    public List<PageFile> Files { get; set; } = [];
}

/// <summary>A file shown to the user: Says = the words of its author that name a game version (null: none). Page opens the
/// file on Nexus; Mo2 is the same page with its "mod manager download", where the user presses Nexus' own button.</summary>
public sealed record FilePick(long FileId, string Name, string Version, string Category, string Date, long Size, string? Says, string Page, string Mo2);

/// <summary>Which file one step of "Fix it" means. State: sure (its author names this game version) | likely | same (it is
/// the file installed now) | choose (several fit, or none says) | none | not-asked | no-page (not a Nexus page).</summary>
public sealed class FileAdvice
{
    public string Do { get; set; } = "";
    public string? Url { get; set; }
    public string State { get; set; } = "";
    public string Say { get; set; } = "";
    public FilePick? File { get; set; }
    public List<FilePick> Others { get; set; } = [];
    public string? Asked { get; set; }
}

public sealed class FixItFilesReport
{
    public string Taken { get; set; } = "";
    public string? Runtime { get; set; }
    public List<FileAdvice> Steps { get; set; } = [];
}

/// <summary>The exact file for each step of "Fix it" (0.2.2): the page's file list against the game version in use. Only what
/// the file's author wrote counts (its name, then its description); when that does not settle it, the files are listed and the
/// user picks. Concord downloads nothing: it names the file and its link.</summary>
public static partial class FixItFiles
{
    public static string FileFor(Work.Workspace ws) => Path.Combine(ws.StateDir, "fixit-files.json");
    public static string CacheFor(Work.Workspace ws) => Path.Combine(ws.CacheDir, "fixit-pages.json");

    /// <summary>The steps that mean a file on a page.</summary>
    public static bool Wants(FixItem i) => i.Kind is "skse" or "dll" or "known-fix" or "check";

    [GeneratedRegex(@"^https://(?:www\.)?nexusmods\.com/skyrimspecialedition/mods/(?<id>[1-9]\d{0,8})(?:[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex NexusPage();

    /// <summary>The Nexus number of a Skyrim SE page, null for any other address.</summary>
    public static string? PageId(string? url) => url != null && NexusPage().Match(url) is { Success: true } m ? m.Groups["id"].Value : null;

    // ---------- which game versions a text names ----------

    /// <summary>Game versions Lo to Hi as the author wrote them. Not = the sentence says it is not for them.</summary>
    public sealed record GameSpan(Version Lo, Version Hi, string Said, bool Not);

    private static readonly Version Oldest = new(1, 0, 0), Newest = new(99, 0, 0);

    [GeneratedRegex(@"(?<![\d.])v?1[._](?<minor>[4-9])(?:[._](?<build>\d{2,4}|x)(?:[._]\d+)?(?!\d)|(?=\s*\+))", RegexOptions.IgnoreCase)]
    private static partial Regex GameVersion();

    // the ";" of "&amp;" ends no sentence; "for 1.6.1170, not for 1.5.97" and "not for 1.5.97, only for 1.6.1170" say two things
    [GeneratedRegex(@"<br\s*/?>|</p>|</li>|[\r\n]+|(?:[.!?]|(?<!&#?\w{1,8});)(?=\s|$)" +
        @"|(?:[,(]|\s(?=but\b|and\s+not\b))(?=\s*(?:(?:but|and)\s+)?(?:not|only|just)\s+(?:(?:for|on|with|the|game|version|SE|AE)\s+)*v?1[._][4-9][._])", RegexOptions.IgnoreCase)]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"<[^>]*>|\[/?[a-z*]+(?:=[^\]]*)?\]", RegexOptions.IgnoreCase)]
    private static partial Regex Markup();

    [GeneratedRegex(@"\b(?:not|no longer|never|cannot|except|unless|incompatible|unsupported|dropped|drops|without)\b|n['’]t\b", RegexOptions.IgnoreCase)]
    private static partial Regex Negation();

    [GeneratedRegex(@"^\s*(?:-|–|—|~|to|through|until|up to)\s*(?:game|version|runtime|v|SE|AE)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Between();

    [GeneratedRegex(@"^\s*(?:\+|(?:and|or|&)\s+(?:newer|later|above|up|upwards?|higher|onwards?|greater)\b|onwards?\b)", RegexOptions.IgnoreCase)]
    private static partial Regex AndNewer();

    [GeneratedRegex(@"^\s*(?:and|or|&)\s+(?:older|below|lower|earlier|down)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AndOlder();

    [GeneratedRegex(@"(?:\b(?<to>up to|until|through)|(?<to><=|≤)|\b(?<under>before|below|older than|earlier than)|(?<under><)|\b(?<from>from|since|newer than|after)|(?<from>>=?|≥))\s*(?:(?:game|version|runtime|skyrim|SE|AE|v)\s*)*$", RegexOptions.IgnoreCase)]
    private static partial Regex Before();

    /// <summary>1.6.1170, "1.6.1170 and newer", "1.5.39 - 1.5.97", "up to 1.6.640", "1.6.x". A number that is no game build
    /// (1.6.2) is the mod's own version and is left out.</summary>
    public static List<GameSpan> Games(string? text)
    {
        var spans = new List<GameSpan>();
        foreach (var part in SentenceEnd().Split(text ?? ""))
        {
            var s = WebUtility.HtmlDecode(Markup().Replace(part, " ")).Trim();
            var not = Negation().IsMatch(s);
            var found = GameVersion().Matches(s).Where(m => Build(m) != null).ToList();
            for (var i = 0; i < found.Count; i++)
            {
                var m = found[i];
                var lo = Build(m)!;
                var hi = Top(lo);
                var end = m.Index + m.Length;
                if (i + 1 < found.Count && Between().IsMatch(s[end..found[i + 1].Index]) && Build(found[i + 1]) is { } to && to.CompareTo(lo) >= 0)
                {
                    var last = found[++i];
                    spans.Add(new GameSpan(lo, Top(to), s[m.Index..(last.Index + last.Length)], not));
                    continue;
                }
                var before = Before().Match(s[..m.Index]);
                if (AndNewer().Match(s[end..]) is { Success: true } n) spans.Add(new GameSpan(lo, Newest, s[m.Index..(end + n.Length)], not));
                else if (AndOlder().Match(s[end..]) is { Success: true } o) spans.Add(new GameSpan(Oldest, hi, s[m.Index..(end + o.Length)], not));
                else if (before.Success)
                {
                    var said = s[before.Index..end];
                    spans.Add(before.Groups["to"].Success ? new GameSpan(Oldest, hi, said, not)
                        : before.Groups["under"].Success ? new GameSpan(Oldest, new Version(lo.Major, lo.Minor, Math.Max(0, lo.Build - 1)), said, not)
                        : new GameSpan(lo, Newest, said, not));
                }
                else spans.Add(new GameSpan(lo, hi, m.Value, not));
            }
        }
        return spans;
    }

    // 1.6.x and 1.6+ stand for the whole line of the game
    private static Version Top(Version v) => v.Build == 0 ? new Version(v.Major, v.Minor, 9999) : v;

    // a game build, or null: 1.4.15 (VR), 1.5.39 to 1.5.97, 1.6.317 and up, 1.7 and later from .50
    private static Version? Build(Match m)
    {
        var minor = int.Parse(m.Groups["minor"].Value, CultureInfo.InvariantCulture);
        if (!m.Groups["build"].Success || m.Groups["build"].Value is "x" or "X") return minor >= 5 ? new Version(1, minor, 0) : null;
        var b = int.Parse(m.Groups["build"].Value, CultureInfo.InvariantCulture);
        return minor switch { 4 => b == 15, 5 => b is >= 39 and <= 97, 6 => b >= 317, _ => b >= 50 } ? new Version(1, minor, b) : null;
    }

    // ---------- does a file fit ----------

    /// <summary>3 = its author names exactly this version, 2 = a range with it, 1 = only a hint (AE / SE in the name, or an open
    /// range that starts in an older line of the game), 0 = says nothing, -1 = made for other versions.</summary>
    private sealed record Fit(PageFile File, int Score, string? Says);

    [GeneratedRegex(@"(?<![A-Za-z])(?:AE|Anniversary)(?![A-Za-z])")]
    private static partial Regex SaysAe();
    [GeneratedRegex(@"(?<![A-Za-z])(?:SE|Special Edition)(?![A-Za-z])")]
    private static partial Regex SaysSe();
    [GeneratedRegex(@"(?<![A-Za-z])VR(?![A-Za-z])")]
    private static partial Regex SaysVr();
    [GeneratedRegex(@"(?<![A-Za-z])GOG(?![A-Za-z])", RegexOptions.IgnoreCase)]
    private static partial Regex SaysGog();

    // aeFile: another file of the page has AE in its name, so "SE" in this one's sets it apart
    private static Fit Judge(PageFile f, Version game, bool aeFile)
    {
        bool Has(GameSpan s) => s.Lo.CompareTo(game) <= 0 && s.Hi.CompareTo(game) >= 0;
        var named = Games(f.Name).Where(s => !s.Not).ToList();
        var spans = Games(f.Name).Concat(Games(f.Description)).ToList();
        var fits = spans.Where(s => !s.Not && Has(s)).ToList();
        // named for another version, and yours only in its description ("on 1.5.97 take the other file"): no more than a hint
        if (fits.Count > 0 && named.Count > 0 && !named.Any(Has)) return new Fit(f, 1, fits[0].Said);
        if (fits.FirstOrDefault(s => s.Lo.Equals(s.Hi)) is { } exact) return new Fit(f, 3, exact.Said);
        // "1.6.1170 and newer" was often written before the next line of the game was there: a hint for that one
        if (fits.FirstOrDefault(s => !s.Hi.Equals(Newest) || s.Lo.Minor == game.Minor) is { } range) return new Fit(f, 2, range.Said);
        if (fits.Count > 0) return new Fit(f, 1, fits[0].Said);
        if (spans.FirstOrDefault(s => !s.Not) is { } other) return new Fit(f, -1, other.Said);
        if (spans.FirstOrDefault(Has) is { } no) return new Fit(f, -1, "not for " + no.Said);
        bool ae = SaysAe().IsMatch(f.Name), se = SaysSe().IsMatch(f.Name), vr = SaysVr().IsMatch(f.Name), gog = SaysGog().IsMatch(f.Name);
        if (vr && !ae && !se) return new Fit(f, game.Minor == 4 ? 1 : -1, "VR");
        if (gog && !ae && !se) return new Fit(f, game is { Minor: 6, Build: 659 or 1179 } ? 1 : -1, "GOG");
        if (game.Minor >= 6) return ae ? new Fit(f, 1, "AE") : se && aeFile ? new Fit(f, -1, "SE") : new Fit(f, 0, null);
        return se && game.Minor == 5 ? new Fit(f, 1, "SE") : ae && !se ? new Fit(f, -1, "AE") : new Fit(f, 0, null);
    }

    private static bool Old(PageFile f) => f.Category is "OLD_VERSION" or "ARCHIVED";

    [GeneratedRegex(@"[\s_\-]*\bv?\d+(?:[._]\d+)+\w*\b|[^\p{L}\p{N}]+")]
    private static partial Regex NameNoise();

    // "Lanterns 1.2" and "Lanterns 1.3" are one file in two versions
    private static string Plain(string name) => NameNoise().Replace(name, " ").Trim().ToLowerInvariant();

    [GeneratedRegex(@"^Update SKSE to (?<v>\d+(?:\.\d+)+) or newer")]
    private static partial Regex SkseNeeded();

    // SKSE 2.3.1 loads a plugin for the new Address Library only when it was built from this day on; a file put up earlier
    // cannot hold such a build
    private static readonly long NewAddressLibrary = new DateTimeOffset(2025, 5, 26, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    /// <summary>The file of page p that the step means. game: the version in use (null: not known yet); have: the Nexus file ids
    /// MO2 recorded for the installed mod.</summary>
    public static FileAdvice Choose(FixItem i, FilePage? p, string? game, IReadOnlyCollection<string>? have)
    {
        var a = new FileAdvice { Do = i.Do, Url = i.Url, Asked = p?.Asked };
        FileAdvice As(string state, string say) { a.State = state; a.Say = say; return a; }
        if (PageId(i.Url) is not { } id)
            return As("no-page", i.Url == null ? "No page is known for it, so Concord cannot name the file." : "Its page is not a Skyrim SE page on Nexus: Concord cannot look at its files.");
        if (p == null) return As("not-asked", "Nexus was not asked, or did not answer. Ask again to see the file.");
        if (p.Missing) return As("none", "Nexus does not show this page. It may be hidden or removed.");
        FilePick Pick(Fit f) => PickOf(id, f);

        var files = p.Files.Where(f => f.Category != "REMOVED").ToList();
        if (i.Kind == "dll" && i.Do.Contains("made after May 2025", StringComparison.Ordinal) && files.Count > 0)
        {
            files = files.Where(f => f.Date >= NewAddressLibrary).ToList();
            if (files.Count == 0) return As("none", "Every file on this page is older than the build you need (May 2025). Its author has not put up a newer one yet.");
        }
        if (i.Kind == "skse" && SkseNeeded().Match(i.Do) is { Success: true } need && Version.TryParse(need.Groups["v"].Value, out var min))
            files = files.Where(f => Version.TryParse(f.Version.TrimStart('v', 'V'), out var v) && v.CompareTo(min) >= 0).ToList();
        if (files.Count == 0) return As("none", "This page has no file that can be it.");
        if (GameOf(game) is not { } g)
        {
            a.Others = files.Where(f => !Old(f)).OrderBy(f => f.Category != "MAIN").ThenByDescending(f => f.Date).Take(5)
                .Select(f => Pick(new Fit(f, 0, Games(f.Name + "\n" + f.Description).FirstOrDefault(s => !s.Not)?.Said))).ToList();
            return As("choose", "Concord does not know your game version yet. Check your SKSE plugins first. These are the page's files:");
        }

        var yours = $"{g.Major}.{g.Minor}.{g.Build}";
        var aeFile = files.Any(f => SaysAe().IsMatch(f.Name));
        var all = files.Select(f => Judge(f, g, aeFile)).ToList();
        FileAdvice Take(Fit f, string state, string say)
        {
            a.File = Pick(f);
            if (have == null || !have.Contains(f.File.FileId.ToString(CultureInfo.InvariantCulture)))
                return As(state, say + (Old(f.File) ? " The author keeps it under the old files of the page." : ""));
            return As("same", i.Kind == "dll"
                ? $"This is the file you have now. If its installer asks for the game version, install it again and choose {yours}. If it does not ask, its author has no other file for your game yet."
                : "You have this file already. The page has no newer one for your game.");
        }

        var good = all.Where(f => f.Score > 0).OrderBy(f => Old(f.File)).ThenByDescending(f => f.Score).ThenByDescending(f => f.File.Date).ToList();
        var silent = all.Where(f => f.Score == 0 && !Old(f.File) && f.File.Category == "MAIN").OrderByDescending(f => f.File.Date).ToList();
        if (good.Count > 0)
        {
            // the files as sure as the best one: main files before optional ones, then the closest words, then the newest
            var part = good.Where(f => Old(f.File) == Old(good[0].File) && f.Score >= 2 == good[0].Score >= 2).ToList();
            if (part.Any(f => f.File.Category == "MAIN")) part = part.Where(f => f.File.Category == "MAIN").ToList();
            var best = part.Max(f => f.Score);
            part = part.Where(f => f.Score == best).ToList();
            var old = Old(part[0].File);
            var kinds = part.GroupBy(f => Plain(f.File.Name)).Select(x => x.First()).ToList();
            // an old file for this game beside a main file that says nothing: either can be the right one
            if (old && silent.Count > 0)
            {
                a.Others = silent.Take(3).Append(part[0]).Select(Pick).ToList();
                return As("choose", $"The newest file does not say which game version it is for. An old one is for yours ({yours}). Read the page before you choose:");
            }
            if (old || kinds.Count == 1)
                return Take(part[0], best >= 2 ? "sure" : "likely", $"Its author writes \"{part[0].Says}\". Your game is {yours}." + (best >= 2 ? "" : " That is only a hint, so read its description before you install it.") + Beside(silent, part[0]));
            a.Others = kinds.Take(5).Select(Pick).ToList();
            return As("choose", $"More than one file can be for your game ({yours}). Read what each one is:");
        }
        if (silent.Count > 0 && silent.Select(f => Plain(f.File.Name)).Distinct().Count() == 1)
            return Take(silent[0], "likely", all.Any(f => !Old(f.File) && f.Score < 0 && f.File.Category == "MAIN")
                ? $"The other main files are for other game versions. This one does not say which it is for. Your game is {yours}."
                : $"The only main file on the page. It does not say which game version it is for. Your game is {yours}.");
        a.Others = (silent.Count > 0 ? silent.AsEnumerable() : all.Where(f => !Old(f.File)).OrderBy(f => f.File.Category != "MAIN").ThenByDescending(f => f.File.Date)).Take(5).Select(Pick).ToList();
        return silent.Count > 0 ? As("choose", $"None of these says which game version it is for. Your game is {yours}. Read the page before you choose:")
            : As("none", $"No file on this page says it is for your game version ({yours})." + (a.Others.Count > 0 ? " These are its files:" : ""));
    }

    // some mods come in two parts (a preloader): the part that names no game version is easy to miss
    private static string Beside(IEnumerable<Fit> silent, Fit file)
    {
        var more = silent.Where(f => Plain(f.File.Name) != Plain(file.File.Name)).Select(f => $"\"{WebUtility.HtmlDecode(f.File.Name)}\"").Distinct().Take(3).ToList();
        return more.Count == 0 ? "" : $" The page also has {string.Join(", ", more)}. Read there if you need that too.";
    }

    private static Version? GameOf(string? runtime) => Version.TryParse(runtime, out var v) && v.Build >= 0 ? new Version(v.Major, v.Minor, v.Build) : null;

    private static FilePick PickOf(string id, Fit f)
    {
        var page = $"https://www.nexusmods.com/skyrimspecialedition/mods/{id}?tab=files&file_id={f.File.FileId}";
        return new FilePick(f.File.FileId, WebUtility.HtmlDecode(f.File.Name), f.File.Version, f.File.Category,
            f.File.Date > 0 ? DateTimeOffset.FromUnixTimeSeconds(f.File.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "", f.File.Size, f.Says, page, page + "&nmm=1");
    }

    // ---------- the pages from Nexus ----------

    /// <summary>The pages asked, each once, 15 to a question. A page Nexus gives no answer for is left out: never "not found".</summary>
    public static Dictionary<string, FilePage> Ask(IEnumerable<string> ids, Func<string, string?> graph, DateTime now)
    {
        var pages = new Dictionary<string, FilePage>();
        foreach (var chunk in ids.Distinct().Chunk(15))
        {
            var root = Reply(graph("query{ " + string.Join(" ", chunk.Select(Field)) + " }"));
            if (root == null) return pages;   // Nexus is silent: the next question would wait as long
            var whole = root["errors"] is not JsonArray { Count: > 0 } && root["data"] is JsonObject;
            foreach (var id in chunk)
            {
                // one page Nexus does not know spoils the answer of all: each on its own then
                var one = whole ? root : Reply(graph("query{ " + Field(id) + " }"));
                if (one == null) return pages;
                if (Page(id, one, now) is { } p) pages[id] = p;
            }
        }
        return pages;
    }

    private static string Field(string id) =>
        $"m{id}:mod(modId:\"{id}\", gameId:\"1704\"){{name}} f{id}:modFiles(modId:{id}, gameId:1704){{fileId name version category date size description}}";

    private static JsonObject? Reply(string? text)
    {
        if (text == null) return null;
        try { return JsonNode.Parse(text) is JsonObject o && (o.ContainsKey("data") || o.ContainsKey("errors")) ? o : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static FilePage? Page(string id, JsonObject root, DateTime now)
    {
        var p = new FilePage { ModId = id, Asked = now.ToString("s", CultureInfo.InvariantCulture) };
        var data = root["data"] as JsonObject;
        if (data?[$"m{id}"] is JsonObject mod && data[$"f{id}"] is JsonArray files)
        {
            p.Name = Text(mod["name"]);
            p.Files = files.OfType<JsonObject>().Select(f => new PageFile(Number(f["fileId"]), Text(f["name"]), Text(f["version"]), Text(f["category"]), Number(f["date"]), Number(f["size"]), Text(f["description"]))).ToList();
            return p;
        }
        // only Nexus' own "not found" is one; any other error is no answer
        if (root["errors"] is not JsonArray errors || !errors.Any(e => Text(e?["message"]).Contains("not found", StringComparison.OrdinalIgnoreCase)
            || Text((e?["extensions"] as JsonObject)?["code"]).Equals("NOT_FOUND", StringComparison.OrdinalIgnoreCase))) return null;
        p.Missing = true;
        return p;
    }

    private static string Text(JsonNode? n) => n is JsonValue v ? v.ToString() : "";

    private static long Number(JsonNode? n) => long.TryParse(Text(n), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0;
}
