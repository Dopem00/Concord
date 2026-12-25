using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Setup;

/// <summary>What Concord itself put into its tools folder (0.2.4): tools\.concord-tools.json, written only under the install
/// lock. A helper program is Concord's only while its entry is there and every program file (.exe, .dll) is still the one
/// Concord unpacked; everything else is the person's and is never changed. The paths in it are relative, so Concord's folder
/// can be moved.</summary>
public static class ToolRecord
{
    public sealed class Piece
    {
        public long Size { get; set; }
        public long Ticks { get; set; }
        public string Sha256 { get; set; } = "";
    }

    /// <summary>One version as it was unpacked.</summary>
    public sealed class One
    {
        /// <summary>"" when neither the program nor its archive said it.</summary>
        public string Version { get; set; } = "";
        public string Program { get; set; } = "";
        public string Source { get; set; } = "";
        public DateTime At { get; set; }
        /// <summary>It came from an unpacked folder, so files of the person's may be among Files.</summary>
        public bool FromFolder { get; set; }
        /// <summary>a/b.txt -> its size, time and sum when it was unpacked.</summary>
        public Dictionary<string, Piece> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The version before, in tools\Folder.</summary>
    public sealed class Kept
    {
        public string Folder { get; set; } = "";
        public One Was { get; set; } = new();
    }

    /// <summary>A switch that has begun: the old folder is Old or Kept until the entry is written again without this.</summary>
    public sealed class Switching
    {
        public string Old { get; set; } = "";
        public string Kept { get; set; } = "";
        /// <summary>The new copy exactly as it was moved in, with the settings carried over.</summary>
        public One? New { get; set; }
        /// <summary>Where a new copy that was used after a cut was moved to ("" until then).</summary>
        public string Used { get; set; } = "";
    }

    public sealed class Entry
    {
        public One Now { get; set; } = new();
        public Kept? Before { get; set; }
        /// <summary>The version the person went back from: only a newer one is offered again.</summary>
        public string? Skip { get; set; }
        public Switching? Pending { get; set; }
        /// <summary>Kept folders that are never thrown away, each with what of the person's is in it.</summary>
        public Dictionary<string, string> Hold { get; set; } = [];
        /// <summary>Kept folders Concord no longer needs. Only these go to the Recycle Bin.</summary>
        public List<string> Drop { get; set; } = [];
    }

    private sealed class Book
    {
        public string Format { get; set; } = "concord-tools-installed/1";
        public Dictionary<string, Entry> Tools { get; set; } = [];
    }

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, WriteIndented = true };

    public static string BookFile => Path.Combine(ToolFinder.ToolsDir, ".concord-tools.json");

    /// <summary>The entries. A damaged file or entry counts as none; a file that cannot be opened throws, so nobody writes
    /// over it.</summary>
    private static Dictionary<string, Entry> Load()
    {
        var all = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(BookFile)) return all;
        Book? book;
        try { book = JsonSerializer.Deserialize<Book>(File.ReadAllText(BookFile), Options); }
        catch (JsonException) { return all; }
        foreach (var (name, e) in book?.Tools ?? [])
            if (ToolFinder.Known.FirstOrDefault(t => t.Name == name) is { } tool && Sound(tool, e)) all[name] = e;
        return all;
    }

    // a changed file must not send Concord to a folder outside tools\
    private static bool Sound(ToolFinder.Tool tool, Entry? e)
    {
        return e != null && Good(e.Now) && (e.Before == null || Mine(e.Before.Folder) && Good(e.Before.Was)) &&
               (e.Pending == null || Mine(e.Pending.Old) && Mine(e.Pending.Kept) && (e.Pending.Used == "" || Mine(e.Pending.Used)) && (e.Pending.New == null || Good(e.Pending.New))) &&
               e.Hold != null && e.Hold.Keys.All(Mine) && e.Drop != null && e.Drop.All(Mine);

        bool Mine(string? folder) => folder != null && Regex.IsMatch(folder, "^" + Regex.Escape(tool.Label) + @"\.(old|kept-before|used)-[0-9-]+$");
        static bool Good(One? o)
        {
            if (o?.Files == null || o.Version == null || !Inside(o.Program)) return false;
            foreach (var (path, piece) in o.Files) if (piece?.Sha256 == null || !Inside(path)) return false;
            o.Files = new(o.Files.DistinctBy(f => f.Key, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
            return true;
        }
        static bool Inside(string? path) => path is { Length: > 0 } && !path.Contains(':') && !Path.IsPathRooted(path) && !path.Split('/', '\\').Contains("..");
    }

    /// <summary>The entry; throws when the file cannot be opened now, which is not the same as no entry.</summary>
    internal static Entry? Read(ToolFinder.Tool tool)
    {
        for (var left = 3; ; left--)
            try { return Load().GetValueOrDefault(tool.Name); }
            catch (Exception e) when (left > 0 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(100); }
    }

    /// <summary>A change that is not at its end. When the note cannot be read: could there be one?</summary>
    internal static bool Unfinished(ToolFinder.Tool tool)
    {
        try { return Read(tool)?.Pending != null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return MovedAside(tool); }
    }

    /// <summary>Is a folder there that a switch moves aside? With the tool in its place a .kept-before- one is only kept.</summary>
    internal static bool MovedAside(ToolFinder.Tool tool) => Directory.Exists(ToolFinder.ToolsDir) &&
        (Directory.Exists(ToolInstall.FolderFor(tool)) ? new[] { ".old-*" } : [".old-*", ".kept-before-*"]).Any(m => Directory.EnumerateDirectories(ToolFinder.ToolsDir, tool.Label + m).Any());

    public static Entry? For(ToolFinder.Tool tool)
    {
        try { return Load().GetValueOrDefault(tool.Name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes one entry (null: takes it out). Only under the install lock.</summary>
    internal static void Save(ToolFinder.Tool tool, Entry? entry)
    {
        var all = Load();
        if (entry == null && !all.ContainsKey(tool.Name)) return;
        ToolInstall.FailAt?.Invoke("record");
        if (entry == null) all.Remove(tool.Name); else all[tool.Name] = entry;
        if (all.Count == 0) { File.Delete(BookFile); return; }   // nothing of Concord's is left in tools
        AtomicFile.WriteAllText(BookFile, JsonSerializer.Serialize(new Book { Tools = all }, Options));
    }

    /// <summary>Is this the program Concord unpacked, still as it was? quick: a file with its old size and time counts as
    /// unchanged.</summary>
    public static bool Unchanged(One one, string dir, bool quick)
    {
        try
        {
            if (!File.Exists(Path.Combine(dir, one.Program))) return false;
            foreach (var (path, piece) in one.Files.Where(f => IsProgram(f.Key)))
            {
                var f = new FileInfo(Path.Combine(dir, path));
                if (!f.Exists || f.Length != piece.Size) return false;
                if (!(quick && f.LastWriteTimeUtc.Ticks == piece.Ticks) && Sha(f.FullName) != piece.Sha256) return false;
            }
            return one.Files.Keys.Any(k => k.Equals(one.Program, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool IsProgram(string path) => Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".dll";

    /// <summary>Every file below a folder with its sum.</summary>
    internal static Dictionary<string, Piece> Scan(string dir)
    {
        var all = new Dictionary<string, Piece>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
            all[Path.GetRelativePath(dir, f.FullName).Replace('\\', '/')] = new Piece { Size = f.Length, Ticks = f.LastWriteTimeUtc.Ticks, Sha256 = Sha(f.FullName) };
        return all;
    }

    internal static string Sha(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }
}
