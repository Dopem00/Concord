namespace Concord.Desktop.Bridge;

/// <summary>A tool dropped on Settings > Tools Concord uses or on Your tools (tooldrop020, the owner 22 Dec: "why can't I
/// drag and drop resaverpp here to the page to set its path?"): which tool's program a dropped exe or folder is. The
/// path is then set with `concord tools set NAME EXE`, the same setting Set file... writes, and the CLI checks the file
/// name once more, so a wrong file is never kept. A shortcut arrives already resolved (Drops.Take).
///   an exe:    the tool's program itself, or another program of the same tool with the program beside it
///              (ReSaverPP.exe -> resaverpp-cli.exe in the same folder)
///   a folder:  the program in it, else in the folders right inside it (one level down, so a big folder is never
///              searched deep); two copies one level down are refused, Concord never picks one itself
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
        foreach (var k in kinds)
        {
            var hits = Here(path, k);
            if (hits.Count == 0) hits = SafeDirs(path).Order(StringComparer.OrdinalIgnoreCase).SelectMany(d => Here(d, k)).ToList();
            if (hits.Count == 1) found.Add(new(k.Name, k.Label, hits[0]));
            else if (hits.Count > 1)
                notes.Add($"it holds {hits.Count} copies of {k.Program} ({string.Join("; ", hits)}), so Concord did not pick one: drop the folder of the one you mean");
            else if (k.Also.Length > 0 && AlsoHere(path, k) is { } gui)
                notes.Add($"{Path.GetFileName(gui)} is there, but not {k.Program}, the part of {k.Label} Concord runs; it comes in the same download");
        }
        if (found.Count > 0) return new Answer(found, null);
        if (notes.Count > 0) return No(string.Join("; ", notes));
        return No($"Concord found no {(only != null ? only.Program : "program of a tool it runs")} in {path} or in the folders right inside it. " +
                  $"It looks for {want}");
    }

    /// <summary>A dropped file: the program itself, another program of the same tool (the program beside it), else refused.</summary>
    private static Answer File1(string path, IReadOnlyList<Kind> kinds, Kind? only, string want)
    {
        var file = Path.GetFileName(path);
        var full = Path.GetFullPath(path);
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
        try { return Directory.GetDirectories(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static Answer No(string why) => new([], why);
}
