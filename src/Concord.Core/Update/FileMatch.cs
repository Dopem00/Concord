using System.Globalization;
using System.Text.RegularExpressions;

namespace Concord.Core.Update;

/// <summary>Which file of a Nexus page follows an installed one: the one matcher behind 'concord updates' and 'concord
/// nexus'. It keeps the installed variant (1k / 2k, PBR or not, add-on or main file) and compares version numbers where
/// MO2 recorded no file id.</summary>
public static class FileMatch
{
    private static readonly Regex Res = new(@"(?i)(?<![a-z0-9.])(512|1024|2048|4096|8192|1k|2k|4k|8k|16k)(?![a-z0-9.])");
    // the game version a name states: its edition word or the version itself ("1.5.97+" also runs later ones: states none)
    private static readonly Regex GameSe = new(@"(?i)(?<![a-z0-9.])(?:se|1\.5\.(?:39|50|53|62|73|80|97|x))(?![a-z0-9+])");
    private static readonly Regex GameAe = new(@"(?i)(?<![a-z0-9.])(?:ae|1\.6\.(?:\d{3,4}|x)|1\.7\.(?:\d{3}|x))(?![a-z0-9+])");
    private static readonly Regex GameVr = new(@"(?i)(?<![a-z0-9.])(?:vr|1\.4\.15)(?![a-z0-9+])");
    private static readonly Regex PreName = new(@"(?i)(?<![a-z])(?:alpha|beta|preview|nightly|pre-?release|experimental|untested|test build|rc[\s.\-]?\d+)(?![a-z])");
    private static readonly Regex PreVersion = new(@"(?i)\d[\s.\-]?(?:alpha|beta|rc|preview)");
    private static readonly Regex OnTop = new(@"(?i)\b(hot-?fix|patch|update|fix)\b");
    // words that name what kind of file it is, not which mod
    private static readonly HashSet<string> Kind = new(StringComparer.Ordinal) { "esp", "esm", "esl", "plugin", "dll", "patch", "loose", "mod" };

    /// <summary>The texture sizes a name states ("1k", "2048" as "2k"), in order; "" for none.</summary>
    public static string Resolution(string? name) => string.Join("+", Res.Matches(name ?? "").Select(m => m.Value.ToLowerInvariant() switch
    {
        "1024" => "1k", "2048" => "2k", "4096" => "4k", "8192" => "8k", var v => v,
    }).Distinct().Order(StringComparer.Ordinal));

    /// <summary>Both names state a game version, and none in common: "My Plugin SE" and "My Plugin AE" are two builds of one
    /// version, and the other one does not load in this game.</summary>
    public static bool OtherGame(string? a, string? b)
    {
        var both = new[] { GameSe, GameAe, GameVr }.Select(x => (A: x.IsMatch(a ?? ""), B: x.IsMatch(b ?? ""))).ToList();
        return both.Any(x => x.A) && both.Any(x => x.B) && !both.Any(x => x.A && x.B);
    }

    /// <summary>A file its author names a beta, an alpha or a preview, in the name or the version.</summary>
    public static bool PreRelease(string? name, string? version) =>
        PreName.IsMatch(name ?? "") || PreName.IsMatch(version ?? "") || PreVersion.IsMatch(version ?? "");

    /// <summary>The same file of the page in another version: the same words and the same texture size, not a build for another game version.</summary>
    public static bool SameFile(string? a, string? b) => UpdatePlan.SameName(a, b) && Resolution(a) == Resolution(b) && !OtherGame(a, b);

    private static bool Is(LiveFile f, string category) => f.Category.Equals(category, StringComparison.OrdinalIgnoreCase);
    private static bool IsLive(LiveFile f) => UpdatePlan.Live.Contains(f.Category);
    private static string Id(LiveFile f) => f.FileId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Upload order: by date, by file id where a cached answer has no dates.</summary>
    private static bool After(LiveFile a, LiveFile b, long slack) =>
        a.Date > 0 && b.Date > 0 ? a.Date > b.Date + slack : a.FileId > b.FileId;

    /// <summary>A file with a line of its own beside the installed one: an earlier file of its name was there while the
    /// installed file was (or has its version), or another folder of the list holds it. "Adamant - Smithing Addon" is no
    /// update of "Adamant", and "Landscapes 1k" none of "Landscapes 2k".</summary>
    public static bool Sibling(IReadOnlyList<LiveFile> page, LiveFile installed, LiveFile f, IReadOnlyCollection<string>? elsewhere = null)
    {
        if (SameFile(f.Name, installed.Name)) return false;
        if (elsewhere != null && page.Any(p => elsewhere.Contains(Id(p)) && SameFile(p.Name, f.Name))) return true;
        return page.Any(p => p.FileId != f.FileId && SameFile(p.Name, f.Name) &&
            (!After(p, installed, 86400) || UpdatePlan.SameVersion(p.Version, installed.Version)));
    }

    /// <summary>The live file that follows the installed one, or null. A retired file: the newest live file of its name, else
    /// the most alike one that is no file line of its own. A file still listed: only one of its own name and line with a
    /// higher version. Never another texture size or a build for another game version, and no beta for a stable file that is still listed or has a stable
    /// successor. <paramref name="after"/>: the newest file the folder holds (a folder can hold several).</summary>
    public static LiveFile? Successor(IReadOnlyList<LiveFile> page, LiveFile installed, string? folder = null, LiveFile? after = null,
        IReadOnlyCollection<string>? elsewhere = null)
    {
        var dead = UpdatePlan.Dead.Contains(installed.Category);
        var res = Resolution(installed.Name) is { Length: > 0 } r ? r : Resolution(folder);
        var newer = page.Where(f => IsLive(f) && f.FileId != installed.FileId && !OtherGame(f.Name, installed.Name) && After(f, after ?? installed, 600)).ToList();
        if (!PreRelease(installed.Name, installed.Version))
        {
            var stable = newer.Where(f => !PreRelease(f.Name, f.Version)).ToList();
            if (stable.Count > 0 || !dead) newer = stable;
        }
        if (!dead)
            return newer.Where(f => UpdatePlan.SameLine(installed.Category, f.Category) && SameFile(f.Name, installed.Name) &&
                    UpdatePlan.Compare(f.Version, installed.Version) is not <= 0)
                .OrderByDescending(f => f.Date).ThenByDescending(f => f.FileId).FirstOrDefault();

        // the size first: the installed one, else files that name none (or, for an installed file without one, one size only)
        List<LiveFile> Sized(IEnumerable<LiveFile> of)
        {
            var all = of.ToList();
            var exact = all.Where(f => Resolution(f.Name) == res).ToList();
            if (exact.Count > 0) return exact;
            var sizes = all.Select(f => Resolution(f.Name)).Where(x => x.Length > 0).Distinct().Count();
            return sizes > (res.Length > 0 ? 0 : 1) ? [] : all;
        }
        static LiveFile? Newest(IEnumerable<LiveFile> of) =>
            of.OrderByDescending(f => Is(f, "MAIN")).ThenByDescending(f => f.Date).ThenByDescending(f => f.FileId).FirstOrDefault();

        var named = newer.Where(f => UpdatePlan.SameName(f.Name, installed.Name)).ToList();
        if (named.Count > 0) return Newest(Sized(named));
        // a hotfix that sat on top of the file the folder is named after: the next full file holds it
        if (OnTop.IsMatch(installed.Name) && Newest(Sized(newer.Where(f => UpdatePlan.SameName(f.Name, folder)))) is { } full) return full;
        var stem = UpdatePlan.Stem(installed.Name);
        // each name with a word the other lacks ("... SleipnirBeds" / "... soth"): two variants, not a new name
        var words = UpdatePlan.NameWords(installed.Name);
        bool Swapped(LiveFile f) => UpdatePlan.NameWords(f.Name) is var w && !w.IsSubsetOf(words) && !words.IsSubsetOf(w);
        var alike = newer.Where(f => !Swapped(f) && !Sibling(page, installed, f, elsewhere))
            .Select(f => (File: f, S: UpdatePlan.Similar(UpdatePlan.Stem(f.Name), stem)))
            .Where(x => x.S >= (Is(x.File, "MISCELLANEOUS") ? 0.95 : 0.6)).ToList();
        var sized = Sized(alike.Select(x => x.File));
        return alike.Where(x => sized.Contains(x.File)).OrderByDescending(x => x.S >= 0.9).ThenByDescending(x => x.S)
            .ThenByDescending(x => x.File.Date).ThenByDescending(x => x.File.FileId).Select(x => x.File).FirstOrDefault();
    }

    /// <summary>The file an installed copy is when MO2 has no usable file id: a file of the page with the installed version,
    /// named like the archive or the folder, else in the line of the page's only main file when the folder is named after the
    /// page: no word of its own ("PGPatcher Output", "Egypt Sibyl PBR (own)" are not the page's file), or its short name
    /// ("ULIPT" of "Unofficial Lux Interiors Patcher Tool (ULIPT)"). Null when that is not clear.</summary>
    public static LiveFile? Guess(IReadOnlyList<LiveFile> page, string? version, string? folder, string? archive, string? pageName)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var same = page.Where(f => UpdatePlan.SameVersion(f.Version, version)).ToList();
        if (same.Count == 0) return null;
        static LiveFile? One(IEnumerable<LiveFile> of) => of.OrderByDescending(IsLive).ThenByDescending(f => f.FileId).FirstOrDefault();
        // "Kinship-199362-1-12-1-1765000000.7z": the name before the page's number
        var name = Regex.Replace(Path.GetFileNameWithoutExtension(archive ?? ""), @"-\d{2,}(?:-[\w.]+)*$", "");
        foreach (var n in new[] { name, folder })
            if (!string.IsNullOrWhiteSpace(n) && One(same.Where(f => SameFile(f.Name, n))) is { } hit) return hit;
        var mains = page.Where(f => Is(f, "MAIN")).ToList();
        if (mains.Count != 1) return null;
        var words = UpdatePlan.NameWords($"{pageName} {mains[0].Name}");
        var own = UpdatePlan.NameWords(folder);
        var shortName = Regex.Matches(pageName ?? "", @"\(([A-Z]{3,})\)").Any(m => own.Contains(m.Groups[1].Value.ToLowerInvariant()));
        return own.Count > 0 && (own.All(words.Contains) || shortName && own.Count(w => !words.Contains(w)) <= 1) ? One(same.Where(f => SameFile(f.Name, mains[0].Name))) : null;
    }

    /// <summary>Whether a newer file of another name is worth a look for this mod: one name holds all words of the other, or
    /// the author marks it an update and it starts with the same word; not another texture size or game version, not a file line of its
    /// own, no beta for a stable file.</summary>
    public static bool Lead(IReadOnlyList<LiveFile> page, LiveFile installed, LiveFile f, IReadOnlyCollection<string>? elsewhere = null)
    {
        if (elsewhere != null && elsewhere.Contains(Id(f)) || Sibling(page, installed, f, elsewhere)) return false;
        var (a, b) = (Resolution(installed.Name), Resolution(f.Name));
        if (a.Length > 0 && b.Length > 0 && a != b || OtherGame(installed.Name, f.Name)) return false;
        if (PreRelease(f.Name, f.Version) && !PreRelease(installed.Name, installed.Version)) return false;
        var x = UpdatePlan.NameWords(installed.Name).Where(w => !Kind.Contains(w)).ToList();
        var y = UpdatePlan.NameWords(f.Name).Where(w => !Kind.Contains(w)).ToList();
        if (y.All(x.Contains) || x.All(y.Contains)) return true;
        return Is(f, "UPDATE") && UpdatePlan.Stem(f.Name).Split(' ')[0] == UpdatePlan.Stem(installed.Name).Split(' ')[0];
    }
}
