using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>The plugin check's key files: the key on the first line (the only line that decides), then what it was made of,
/// "part TAB value" a line, so the next run can say which part is different.</summary>
public static class CheckKey
{
    /// <summary>The key file's lines; none when it is missing or cannot be read.</summary>
    public static string[] Read(string file)
    {
        try { return File.Exists(file) ? File.ReadAllLines(file) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static void Write(string file, string key, IEnumerable<string> parts) => AtomicFile.WriteAllLines(file, [key, .. parts]);

    /// <summary>One path, one spelling: gamePath can be written with / or \ and with other capitals, and stays the same file.</summary>
    public static string PathId(string path) => Path.GetFullPath(path).ToLowerInvariant();

    /// <summary>A file by what it holds, all of it: the records step writes its lists again every run, mostly the same.</summary>
    public static string Content(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s));
    }

    private static readonly (string Part, string Words)[] Whole =
    [
        ("quests", "the quests to check"), ("scripts", "script files"), ("faces", "face files"), ("skypatcher", "SkyPatcher files"),
        ("voices", "voice files and the scripts and .seq files behind the dialogue"),
        ("concord", "Concord itself (another version)"), ("carriers", "the list of scripts from the records step"),
        ("base", "the base game's plugins"), ("mods", "which mod a plugin comes from"),
    ];

    /// <summary>What is different between two key files' parts, in a player's words; "" = nothing this can name.
    /// Load order lines are LoadOrderKey.Lines' ("housecarl v", "plugin *X", "order X", "file x hash").</summary>
    public static string Different(IReadOnlyList<string> was, IReadOnlyList<string> now)
    {
        static List<string> Of(IReadOnlyList<string> lines, string start) =>
            lines.Where(l => l.StartsWith(start, StringComparison.Ordinal)).Select(l => l[start.Length..]).ToList();
        static List<string> List(IReadOnlyList<string> lines, string kind) => Of(lines, $"list\t{kind} ");
        static List<string> On(IReadOnlyList<string> lines) => List(lines, "plugin").Where(p => p.StartsWith('*')).Select(p => p[1..]).ToList();
        static List<string> All(IReadOnlyList<string> lines) => List(lines, "plugin").Select(p => p.TrimStart('*')).ToList();
        bool Same(string part) => Of(was, part + "\t").SequenceEqual(Of(now, part + "\t"), StringComparer.Ordinal);
        // the order of the plugins both have: one more or less is no other order
        static bool Moved(List<string> a, List<string> b)
        {
            var (inA, inB) = (a.ToHashSet(StringComparer.OrdinalIgnoreCase), b.ToHashSet(StringComparer.OrdinalIgnoreCase));
            return !a.Where(inB.Contains).SequenceEqual(b.Where(inA.Contains), StringComparer.OrdinalIgnoreCase);
        }

        var said = new List<string>();
        var release = !List(was, "housecarl").SequenceEqual(List(now, "housecarl"));
        if (release) said.Add("the houseCARL version");
        var switched = !On(was).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(On(now));
        if (switched) said.Add("which plugins are on");
        var moved = Moved(On(was), On(now)) || Moved(All(was), All(now)) || Moved(List(was, "order"), List(now, "order"));
        if (moved) said.Add("the load order");
        static Dictionary<string, string> Files(IReadOnlyList<string> lines) => List(lines, "file").Where(l => l.Contains(' '))
            .GroupBy(l => l[..l.LastIndexOf(' ')], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last()[(g.Key.Length + 1)..], StringComparer.OrdinalIgnoreCase);
        var (files, filesNow) = (Files(was), Files(now));
        var changed = files.Keys.Union(filesNow.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(f => files.GetValueOrDefault(f) != filesNow.GetValueOrDefault(f)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (changed.Count > 0)
            said.Add($"{changed.Count:N0} plugin file{(changed.Count == 1 ? "" : "s")} ({string.Join(", ", changed.Take(3))}{(changed.Count > 3 ? ", ..." : "")})");
        if (!switched && !moved && !Same("check")) said.Add("which plugins are checked");
        foreach (var (part, words) in Whole)
        {
            // SkyPatcher's part holds the houseCARL version too, and a plugin switched or moved changes the list of mods with it
            if (part == "skypatcher" && release || part == "mods" && (switched || moved)) continue;
            if (!Same(part)) said.Add(words);
        }
        return string.Join(", ", said);
    }
}
