using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Setup;

/// <summary>The standalone tools Concord runs itself (houseCARL, ReSaver++, ffmpeg, Papyrus Pitfalls), found with no
/// Windows setting: first a path the user picked (`concord tools set`, kept in %LOCALAPPDATA%\Concord\tools.json beside
/// last-workspace.txt), then Concord's own tools folder (Concord\tools\: the program file up to three folders down, so a
/// zip unpacked into its own folder is found - houseCARL's zip alone is housecarl\server\housecarl-mcp.exe), then each
/// tool's older places (the caller passes them, in its order). Tools installed through MO2 (DevBench, SkyLink, Concord
/// Companion, the MCM tools) are found through the profile, never here.</summary>
public static class ToolFinder
{
    /// <param name="Name">the name `concord tools set` takes</param>
    /// <param name="Program">the program file looked for</param>
    /// <param name="Page">where to download it ("" = no single page)</param>
    public sealed record Tool(string Name, string Program, string Label, string Page)
    {
        /// <summary>Other names its own folder often has (the name its download unpacks to): found next to Concord's folder
        /// as the label is. Small and explicit (tooldrop020: ReSaver++ unpacks to ReSaverPP).</summary>
        public string[] Folders { get; init; } = [];

        /// <summary>Other program files of the same tool that sit beside Program (ReSaver++'s window, ReSaverPP.exe): a
        /// drop or a set path naming one of them means Program in the same folder, never the file itself.</summary>
        public string[] Also { get; init; } = [];

        /// <summary>The label first, then the other spellings.</summary>
        public IEnumerable<string> FolderNames => new[] { Label }.Concat(Folders).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static readonly Tool[] Known =
    [
        new("housecarl", "housecarl-mcp.exe", "houseCARL", "https://www.nexusmods.com/skyrimspecialedition/mods/181738"),
        new("resaver", "resaverpp-cli.exe", "ReSaver++", "https://www.nexusmods.com/skyrimspecialedition/mods/196293") { Folders = ["ReSaverPP"], Also = ["ReSaverPP.exe"] },
        new("ffmpeg", "ffmpeg.exe", "ffmpeg", "https://ffmpeg.org/download.html"),
        new("pitfalls", "papyrus-pitfalls.exe", "Papyrus Pitfalls", "https://www.nexusmods.com/skyrimspecialedition/mods/204994"),
        new("7z", "7z.exe", "7-Zip", "https://www.7-zip.org/download.html"),
        new("wham", "nexus-api-tool.exe", "WHAM nexus-api-tool", "https://github.com/cecell/wham-nexus-api-tool/releases"),
        // the user's own ESLifier (MaskPlague): Concord finds it and reads its output, never ships or changes it
        new("eslifier", "ESLifier-SSE.exe", "ESLifier", "https://www.nexusmods.com/skyrimspecialedition/mods/145168"),
    ];

    public static Tool Get(string name) =>
        Known.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"no tool '{name}' (known: {string.Join(", ", Known.Select(t => t.Name))})");

    /// <summary>Where a tool was found (Path null: nowhere) and what was passed over on the way (a remembered path that is
    /// gone).</summary>
    public sealed record Found(string? Path, string Where, IReadOnlyList<string> Notes);

    /// <summary>The remembered paths: %LOCALAPPDATA%\Concord\tools.json (the environment's LOCALAPPDATA first, as
    /// last-workspace.txt).</summary>
    public static string SettingsFile => System.IO.Path.Combine(Util.UserFolders.LocalAppData(), "Concord", "tools.json");

    /// <summary>Tests point Concord's own folder elsewhere (null = the folder concord.exe runs from).</summary>
    public static string? ConcordDirOverride { get; set; }

    public static string ConcordDir => ConcordDirOverride?.TrimEnd('\\', '/') ?? HomeOf(AppContext.BaseDirectory);

    /// <summary>The folder people unzipped, from the one the program files are in: the download keeps those in app\ and
    /// concord.exe above it, so tools\ and plugin\ stay where a person sees them.</summary>
    public static string HomeOf(string programDir)
    {
        var dir = programDir.TrimEnd('\\', '/');
        return string.Equals(System.IO.Path.GetFileName(dir), "app", StringComparison.OrdinalIgnoreCase)
            && System.IO.Path.GetDirectoryName(dir) is { Length: > 0 } above && File.Exists(System.IO.Path.Combine(above, "concord.exe")) ? above : dir;
    }

    /// <summary>Concord\tools\: unzip standalone tools here.</summary>
    public static string ToolsDir => System.IO.Path.Combine(ConcordDir, "tools");

    /// <summary>The folder a tool's hint names: its own folder inside the tools folder (tools\houseCARL, tools\ReSaver++),
    /// so two tools' files never mix.</summary>
    public static string OwnFolder(string name) => System.IO.Path.Combine(ToolsDir, Get(name).Label);

    /// <summary>How many folders below a searched folder the program file may be.</summary>
    public const int Depth = 6;

    /// <summary>InFolder looks into at most this many folders (a folder full of mods set as a tool's folder).</summary>
    public const int MaxDirs = 3000;

    /// <summary>Every remembered path, by tool name. None when the file cannot be read just now.</summary>
    public static Dictionary<string, string> All()
    {
        try { return Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(StringComparer.OrdinalIgnoreCase); }
    }

    /// <summary>The file's paths. A file that is no settings file (cut off, edited by hand) is moved aside, never written
    /// over (SettingsNote says so); one that cannot be read or moved throws, so nobody writes from an empty list.</summary>
    private static Dictionary<string, string> Load()
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(SettingsFile)) return all;
        var text = File.ReadAllText(SettingsFile);
        try
        {
            // ArgumentException: the same name twice
            foreach (var (k, v) in JsonNode.Parse(text) as JsonObject ?? throw new JsonException("no JSON object"))
                if (v is JsonValue jv && jv.TryGetValue<string>(out var s) && s.Length > 0) all[k] = s;
            return all;
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { }
        var aside = BrokenFile;
        for (var i = 2; File.Exists(aside); i++) aside = $"{BrokenFile}-{i}";
        File.Move(SettingsFile, aside);
        return new(StringComparer.OrdinalIgnoreCase);
    }

    private static string BrokenFile => SettingsFile + ".broken";

    /// <summary>The words for a damaged tools.json that was moved aside; null when there is none.</summary>
    public static string? SettingsNote() => !File.Exists(BrokenFile) ? null
        : $"Concord could not read its list of tool paths and moved it to {BrokenFile}. The paths in it are not used: set them again (concord tools set NAME PATH), then delete that file";

    public static string? Remembered(string name) => All().GetValueOrDefault(name);

    /// <summary>Remembers a tool's program file. path = the program file or a folder holding it (up to Depth folders
    /// down). Returns the full path stored; throws when neither is there.</summary>
    public static string Remember(string name, string path)
    {
        var tool = Get(name);
        var exe = Resolve(path, tool.Program) ?? throw new FileNotFoundException(
            $"no {tool.Program} at {path} (give the program file, or a folder that holds it up to {Depth} folders down)");
        // a file the person names is wanted: the switch "Do not use" is on again (0.2.2)
        Write(all => { all[tool.Name] = exe; all.Remove(tool.Name + OffSuffix); });
        return exe;
    }

    /// <summary>Forgets a remembered path; false when there was none.</summary>
    public static bool Forget(string name)
    {
        var tool = Get(name);
        var had = false;
        Write(all => had = all.Remove(tool.Name));
        return had;
    }

    private const string OffSuffix = "-off";

    /// <summary>"Do not use houseCARL" (0.2.2): the person switched the tool off. Kept in tools.json, so the command line, the
    /// window and the AI apps all follow it; it wins over every place the tool is found (HouseCarlClient.Locate).</summary>
    public static bool IsOff(string name) => All().ContainsKey(Get(name).Name + OffSuffix);

    /// <summary>Switches a tool off or on again; nothing is deleted, and the remembered path stays.</summary>
    public static void Switch(string name, bool off)
    {
        var key = Get(name).Name + OffSuffix;
        if (off) RememberValue(key, "1");
        else if (All().ContainsKey(key)) ForgetValue(key);
    }

    /// <summary>Remembers a value that is no tool's program file (the game logs folder, Util.GameFolders) in the same file,
    /// so every reader and the window find it in one place.</summary>
    public static void RememberValue(string key, string value) => Write(all => all[key] = value);

    /// <summary>Forgets such a value; false when there was none.</summary>
    public static bool ForgetValue(string key)
    {
        var had = false;
        Write(all => had = all.Remove(key));
        return had;
    }

    /// <summary>How long a change of tools.json waits for another Concord that is writing it.</summary>
    public static TimeSpan LockWait { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>One change of tools.json: read, changed and written while tools.json.lock is held, so two programs (the
    /// window and a command, or two AI apps) never write over each other's change. Windows frees the lock when its program ends.</summary>
    private static void Write(Action<Dictionary<string, string>> change)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile)!);
        using var held = Lock();
        Dictionary<string, string> all;
        try { all = Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"{SettingsFile} cannot be read now, so nothing was changed in it: {e.Message}", e);
        }
        change(all);
        var o = new JsonObject();
        foreach (var (k, v) in all.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)) o[k] = v;
        Util.AtomicFile.WriteAllText(SettingsFile, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static FileStream Lock()
    {
        var file = SettingsFile + ".lock";
        var since = System.Diagnostics.Stopwatch.StartNew();
        while (true)
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Windows says "denied" for a folder nobody may write to, and also for a lock that is just being taken away
                if (since.Elapsed > LockWait && e is UnauthorizedAccessException)
                    throw new UnauthorizedAccessException($"Concord may not write to {SettingsFile}, so nothing was changed in it. Look at the folder's permissions ({e.Message})", e);
                if (since.Elapsed > LockWait)
                    throw new IOException($"{SettingsFile} is being changed by another Concord, so nothing was changed in it. Try again in a moment ({e.Message})", e);
                Thread.Sleep(20);
            }
    }

    /// <summary>The program file itself, or the first one in a folder (InFolder); null when neither.</summary>
    public static string? Resolve(string? path, string program)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = path.Trim().Trim('"');
        if (File.Exists(path))
        {
            var file = System.IO.Path.GetFileName(path);
            if (file.Equals(program, StringComparison.OrdinalIgnoreCase)) return System.IO.Path.GetFullPath(path);
            // another program file of the same tool (ReSaverPP.exe): the program beside it, when it is there
            var beside = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!, program);
            return Known.Any(t => t.Program.Equals(program, StringComparison.OrdinalIgnoreCase) && t.Also.Contains(file, StringComparer.OrdinalIgnoreCase))
                   && File.Exists(beside) ? beside : null;
        }
        return Directory.Exists(path) ? InFolder(path, program) : null;
    }

    /// <summary>In the name of a removed or replaced tool's folder that stays because its drive has no Recycle Bin
    /// (ToolInstall.KeepBeside): never searched, so a removed tool is not found again.</summary>
    public const string KeptMark = ".kept-";

    /// <summary>A folder an install or update moved aside (ToolInstall.Recover puts it back): not the tool's own place.</summary>
    private static bool Aside(string folder) =>
        Known.Any(t => new[] { ".old-", ".failed-", ".used-", ".yours-", ".kept-before-", ".busy-check-" }.Any(m => folder.StartsWith(t.Label + m, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The program file in dir or up to depth folders below it, the shallowest first (by name within a level);
    /// null when none. Concord's own folders in tools\ (the .NET it lends, an install under way) are left out.</summary>
    public static string? InFolder(string dir, string program, int depth = Depth)
    {
        if (!Directory.Exists(dir)) return null;
        var level = new List<string> { dir };
        var seen = 0;
        for (var d = 0; d <= depth && level.Count > 0; d++)
        {
            foreach (var folder in level.Take(MaxDirs - seen))
                if (File.Exists(System.IO.Path.Combine(folder, program))) return System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, program));
            seen += level.Count;
            var next = new List<string>();
            foreach (var folder in level)
                if (seen + next.Count >= MaxDirs) break;
                else
                try
                {
                    next.AddRange(Directory.GetDirectories(folder).Where(f => System.IO.Path.GetFileName(f) is var n && !n.Contains(KeptMark, StringComparison.OrdinalIgnoreCase) && n is not (DotNet.FolderName or ".incoming") && !Aside(n))
                        .Order(StringComparer.OrdinalIgnoreCase));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            level = next;
        }
        return null;
    }

    /// <summary>An archive of the tool lying in tools\ or tools\&lt;Label&gt;\, not unpacked (its name holds the tool's), the
    /// newest; null when none.</summary>
    public static string? ZipHere(string name)
    {
        var words = Get(name).FolderNames.Append(name).Select(Letters).Distinct().ToList();
        try
        {
            return new[] { ToolsDir, OwnFolder(name) }.Where(Directory.Exists).SelectMany(d => new DirectoryInfo(d).EnumerateFiles())
                .Where(f => f.Extension.ToLowerInvariant() is ".zip" or ".7z" or ".rar" && words.Any(w => Letters(f.Name).Contains(w)))
                .MaxBy(f => f.LastWriteTimeUtc)?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string Letters(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    /// <summary>Where a remembered path points, in words: Concord remembers the copy it installed itself in its tools folder,
    /// and that is not a path the person set.</summary>
    public static string SetWords(string path) =>
        System.IO.Path.GetFullPath(path).StartsWith(System.IO.Path.GetFullPath(ToolsDir) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? "Concord's tools folder" : "the path you set (concord tools set)";

    /// <summary>One tool: the remembered path, then Concord\tools\, then a folder of its name next to Concord's folder (the
    /// label or another spelling, Tool.Folders), then later (each: where, in words, and how to look; a look that throws
    /// FileNotFoundException ends the search with its message as a note).</summary>
    public static Found Find(string name, params (string Where, Func<string?> Look)[] later)
    {
        var tool = Get(name);
        var notes = new List<string>();
        if (Remembered(tool.Name) is { } set)
        {
            if (Resolve(set, tool.Program) is { } p) return new Found(p, SetWords(p), notes);
            notes.Add($"the path set for {tool.Label} is gone ({set}), so Concord looked in its other places (concord tools set {tool.Name} <path> to fix it)");
        }
        if (InFolder(ToolsDir, tool.Program) is { } inTools) return new Found(inTools, "Concord's tools folder", notes);
        if (NextToConcord(tool) is { } beside) return new Found(beside.Path, $"a {beside.Folder} folder next to Concord's", notes);
        foreach (var (where, look) in later)
        {
            string? p;
            try { p = look(); }
            catch (FileNotFoundException e) { notes.Add(e.Message); return new Found(null, where, notes); }
            if (p != null) return new Found(p, where, notes);
        }
        if (SettingsNote() is { } broken) notes.Add(broken);
        return new Found(null, "", notes);
    }

    /// <summary>The tool's program in a folder of its name (the label or another spelling) next to Concord's folder; null
    /// when none.</summary>
    public static (string Path, string Folder)? NextToConcord(Tool tool)
    {
        if (System.IO.Path.GetDirectoryName(ConcordDir) is not { Length: > 0 } parent) return null;
        foreach (var folder in tool.FolderNames)
            if (InFolder(System.IO.Path.Combine(parent, folder), tool.Program) is { } p) return (p, folder);
        return null;
    }

    /// <summary>The words for "not found": where to get it and the two ways to give it to Concord.</summary>
    public static string Missing(string name)
    {
        var tool = Get(name);
        return $"download {tool.Label} from {tool.Page} and drop the zip on Concord's window, or concord tools install <zip>, or unzip it into its own folder inside Concord's tools folder ({OwnFolder(tool.Name)})" +
               $"{(tool.Name == "housecarl" ? " (do not run houseCARL-Setup.exe, it is only for AI apps)" : "")}, or point Concord at it with concord tools set {tool.Name} <path>";
    }
}
