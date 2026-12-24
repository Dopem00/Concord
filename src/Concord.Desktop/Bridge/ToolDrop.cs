namespace Concord.Desktop.Bridge;

/// <summary>A tool dropped on Settings > Tools Concord uses or on Your tools (tooldrop020, the owner 22 Dec: "why can't I
/// drag and drop resaverpp here to the page to set its path?"): which tool's program a dropped exe or folder is. The
/// path is then set with `concord tools set NAME EXE`, the same setting Set file... writes, and the CLI checks the file
/// name once more, so a wrong file is never kept. A shortcut arrives already resolved (Drops.Take).
///   an exe:    the tool's program itself, or another program of the same tool with the program beside it
///              (ReSaverPP.exe -> resaverpp-cli.exe in the same folder)
///   a folder:  the program in it, else the nearest one below it (Depth levels and MaxDirs folders at most, so a big
///              folder is never searched whole: Windows' Extract All puts houseCARL four levels down); two copies on the
///              nearest level are refused, Concord never picks one itself
///   houseCARL-Setup.exe: never run; the program in its folder, else "Drop the zip instead"
/// The names mirror Concord.Core's ToolFinder.Known (the window has no reference to Concord.Core; a test keeps the two
/// lists equal).</summary>
public static class ToolDrop
{
    public sealed record Kind(string Name, string Label, string Program, string[] Also);

    public static readonly Kind[] Known =
    [
        new("housecarl", "houseCARL", "housecarl-mcp.exe", []),
        new("resaver", "ReSaver++", "resaverpp-cli.exe", ["ReSaverPP.exe"]),
        new("ffmpeg", "ffmpeg", "ffmpeg.exe", []),
        new("pitfalls", "Papyrus Pitfalls", "papyrus-pitfalls.exe", []),
        new("7z", "7-Zip", "7z.exe", []),
        new("wham", "WHAM nexus-api-tool", "nexus-api-tool.exe", []),
        new("eslifier", "ESLifier", "ESLifier-SSE.exe", []),
    ];

    /// <summary>The page's names for a tool row (Your tools' ids, Settings' resaverpp) to the CLI's names; null = unknown.</summary>
    public static Kind? Get(string name) => Known.FirstOrDefault(k => k.Name.Equals(Alias(name), StringComparison.OrdinalIgnoreCase));

    private static string Alias(string name) => name.ToLowerInvariant() switch
    {
        "resaverpp" => "resaver", "papyrus_pitfalls" => "pitfalls", "seven_zip" => "7z", var n => n,
    };

    /// <summary>A dropped folder is searched this many levels down, and this many folders in all.</summary>
    public const int Depth = 6, MaxDirs = 3000;

    /// <summary>houseCARL's own setup program, for AI apps only: Concord never starts it.</summary>
    public const string HouseCarlSetup = "houseCARL-Setup.exe";

    private static readonly string[] Archives = [".zip", ".7z", ".rar"];

    /// <summary>A download as it came: `concord tools install` looks into it.</summary>
    public static bool IsArchive(string path) => Archives.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && File.Exists(path);

    /// <summary>A file only a helper program can be (its .exe or houseCARL's setup program), for a drop outside the tool rows.</summary>
    public static bool IsToolFile(string path)
    {
        var f = Path.GetFileName(path);
        return File.Exists(path) && (Same(f, HouseCarlSetup) || Known.Any(k => Same(f, k.Program) || k.Also.Contains(f, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>The folder that is the whole program, for a copy into Concord's tools folder: above houseCARL's server and
    /// ffmpeg's bin folder, else the program's own.</summary>
    public static string ProgramFolder(Match m)
    {
        var dir = Path.GetDirectoryName(m.Exe)!;
        return (m.Name == "housecarl" && Same(Path.GetFileName(dir), "server") || m.Name == "ffmpeg" && Same(Path.GetFileName(dir), "bin"))
            && Path.GetDirectoryName(dir) is { Length: > 0 } above ? above : dir;
    }

    /// <summary>The most a copy may be; `tools install FOLDER` refuses more (ToolInstall.FolderMaxFiles / FolderMaxBytes).</summary>
    public const int CopyMaxFiles = 4000;
    public const long CopyMaxBytes = 1L << 30;

    /// <summary>May Concord copy this folder: a program's own folder, not a drive, Downloads, the desktop or the user's
    /// folder with the .exe lying loose in it, and not too big.</summary>
    public static bool CanCopy(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Path.GetDirectoryName(full) == null || Loose().Any(l => Same(l, full))) return false;
        int files = 0; long bytes = 0;
        try
        {
            foreach (var f in new DirectoryInfo(full).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (++files > CopyMaxFiles || (bytes += f.Length) > CopyMaxBytes) return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        return files > 0;
    }

    /// <summary>Downloads and Temp are emptied: a program used from there is gone one day.</summary>
    public static bool Fleeting(string folder)
    {
        var full = Path.GetFullPath(folder) + "\\";
        return full.Contains("\\Downloads\\", StringComparison.OrdinalIgnoreCase) || full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Loose()
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return user;
        yield return Path.Combine(user, "Downloads");
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        yield return Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public sealed record Match(string Name, string Label, string Exe);

    /// <summary>The tools found (one: set it; several: ask which) or, when none, why, in plain words.</summary>
    public sealed record Answer(IReadOnlyList<Match> Matches, string? Refused);

    /// <summary>What a dropped path is. name = the row it was dropped on (null: the panel, any tool).</summary>
    public static Answer Resolve(string path, string? name)
    {
        var only = name == null ? null : Get(name) ?? throw new BridgeError("bad-field", $"no tool '{name}'");
        var kinds = only != null ? [only] : Known;
        var want = only != null ? $"{only.Label}'s {only.Program}" : "a program of a tool Concord runs (" + string.Join(", ", Known.Select(k => k.Program)) + ")";
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            return No($"that shortcut points to nothing Concord can open. Drop the folder that holds {want}, or the .exe itself");
        if (File.Exists(path)) return File1(path, kinds, only, want);
        if (!Directory.Exists(path)) return No("that file or folder is not there any more");

        var found = new List<Match>();
        var notes = new List<string>();
        var near = Nearest(path, kinds);
        foreach (var k in kinds)
        {
            var hits = near[k];
            if (hits.Count == 1) found.Add(new(k.Name, k.Label, hits[0]));
            else if (hits.Count > 1)
                notes.Add($"it holds {hits.Count} copies of {k.Program} ({string.Join("; ", hits)}), so Concord did not pick one: drop the folder of the one you mean");
            else if (k.Also.Length > 0 && AlsoHere(path, k) is { } gui)
                notes.Add($"{Path.GetFileName(gui)} is there, but not {k.Program}, the part of {k.Label} Concord runs; it comes in the same download");
        }
        if (found.Count > 0) return new Answer(found, null);
        if (notes.Count > 0) return No(string.Join("; ", notes));
        return No($"Concord found no {(only != null ? only.Program : "program of a tool it runs")} in {path} or in the folders inside it. " +
                  $"It looks for {want}");
    }

    /// <summary>A dropped file: the program itself, another program of the same tool (the program beside it), else refused.</summary>
    private static Answer File1(string path, IReadOnlyList<Kind> kinds, Kind? only, string want)
    {
        var file = Path.GetFileName(path);
        var full = Path.GetFullPath(path);
        if (Same(file, HouseCarlSetup) && kinds.FirstOrDefault(k => k.Name == "housecarl") is { } hc)
            return Nearest(Path.GetDirectoryName(full)!, [hc])[hc] is [var there] ? new Answer([new(hc.Name, hc.Label, there)], null)
                : No($"{file} is houseCARL's setup program, which is only for AI apps. Concord does not run it. Drop the zip instead");
        foreach (var k in kinds)
        {
            if (file.Equals(k.Program, StringComparison.OrdinalIgnoreCase)) return new Answer([new(k.Name, k.Label, full)], null);
            if (k.Also.Contains(file, StringComparer.OrdinalIgnoreCase))
            {
                var beside = Path.Combine(Path.GetDirectoryName(full)!, k.Program);
                return File.Exists(beside) ? new Answer([new(k.Name, k.Label, beside)], null)
                    : No($"{file} is {k.Label}'s window; Concord runs {k.Program}, and it is not in the same folder ({Path.GetDirectoryName(full)})");
            }
        }
        // another tool's program dropped on this row: say whose it is
        if (only != null && Known.FirstOrDefault(k => file.Equals(k.Program, StringComparison.OrdinalIgnoreCase)) is { } other)
            return No($"{file} is {other.Label}'s program, not {only.Label}'s. Drop it on the {other.Label} row, or drop {only.Program} here");
        return No($"{file} is not {want}");
    }

    /// <summary>Each tool's program on the nearest level below this folder that has it (all copies on that level).</summary>
    private static Dictionary<Kind, List<string>> Nearest(string root, IReadOnlyList<Kind> kinds)
    {
        var found = kinds.ToDictionary(k => k, _ => new List<string>());
        List<string> level = [root];
        for (int depth = 0, seen = 1; level.Count > 0; depth++)
        {
            foreach (var k in kinds.Where(k => found[k].Count == 0).ToList()) found[k] = level.SelectMany(d => Here(d, k)).ToList();
            if (depth == Depth || found.Values.All(f => f.Count > 0)) break;
            var next = new List<string>();
            foreach (var d in level)
            {
                if (seen >= MaxDirs) break;
                var subs = SafeDirs(d).Order(StringComparer.OrdinalIgnoreCase).Take(MaxDirs - seen).ToList();
                seen += subs.Count;
                next.AddRange(subs);
            }
            level = next;
        }
        return found;
    }

    /// <summary>The tool's program in this folder.</summary>
    private static List<string> Here(string dir, Kind k)
    {
        var p = Path.Combine(dir, k.Program);
        return File.Exists(p) ? [Path.GetFullPath(p)] : [];
    }

    private static string? AlsoHere(string dir, Kind k)
    {
        foreach (var d in new[] { dir }.Concat(SafeDirs(dir)))
            foreach (var a in k.Also)
                if (File.Exists(Path.Combine(d, a))) return Path.Combine(d, a);
        return null;
    }

    private static string[] SafeDirs(string dir)
    {
        // links are not followed: a junction could lead round in a circle
        try { return Directory.GetDirectories(dir, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static Answer No(string why) => new([], why);
}
