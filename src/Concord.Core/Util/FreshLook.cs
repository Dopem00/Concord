using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Vfs;

namespace Concord.Core.Util;

/// <summary>One file, folder or file of the virtual Data folder something was built from. Leave: Concord's own mod, whose
/// copy never counts (it is the answer, not the question). Stamp: names, sizes and times of Concord's own files; while it is
/// the same, thousands of them need not be read again.</summary>
public sealed record FreshItem(string Kind, string Name, string Path, string Print, string? Leave = null, string? Stamp = null);

/// <summary>The fresh look before a write. A command that writes something made earlier (a build, a first step) keeps here
/// what it was made from, by content, and asks again right before it writes: Demand stops when a file is no longer the
/// one that was read. Take the prints BEFORE the build reads the files: a change in between is then found, too.</summary>
public sealed class FreshLook
{
    public const string Absent = "absent";

    public List<FreshItem> Items { get; set; } = [];

    /// <summary>The content of one file, read now ("absent" without one).</summary>
    public static string Print(string? path)
    {
        if (path == null || !System.IO.File.Exists(path)) return Absent;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(fs))[..32];
    }

    public static string Print(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..32];

    public void File(string name, string path) => Add("file", name, path, () => Print(path));

    /// <summary>Every file of a folder that fits the pattern (the folder itself, not what is below it).</summary>
    public void Files(string name, string dir, string pattern) => Add("folder", name, Path.Combine(dir, pattern), () => Folder(dir, pattern));

    /// <summary>The setting sheets of a folder. 'sheet' writes the time into each: one made again with the same rows is the same.</summary>
    public void Sheets(string name, string dir)
    {
        var stamp = Stamp(dir);   // before the content is read: a change in between is then found
        Add("sheets", name, Path.Combine(dir, "*.json"), () => Folder(dir, "*.json", SheetPrint), stamp: stamp);
    }

    /// <summary>The copy of a Data file that wins, loose or in an archive, without Concord's own mod.</summary>
    public void Data(VirtualData v, string rel, string? leave = null) => Add("data", rel, rel, () => Winner(v, rel, leave).Print, leave);

    /// <summary>The compiled scripts a build made its headers from (names as "X" or "X.psc").</summary>
    public void Scripts(VirtualData v, IEnumerable<string> names, string? leave = null)
    {
        foreach (var n in names) Data(v, $"scripts/{System.IO.Path.GetFileNameWithoutExtension(n)}.pex", leave);
    }

    private void Add(string kind, string name, string path, Func<string> print, string? leave = null, string? stamp = null)
    {
        if (!Items.Any(x => x.Kind == kind && x.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            Items.Add(new FreshItem(kind, name, path, print(), leave, stamp));
    }

    /// <summary>From the folder's listing alone: no file is opened.</summary>
    private static string Stamp(string dir) => !Directory.Exists(dir) ? Absent : Print(Encoding.UTF8.GetBytes(string.Join("\n",
        new DirectoryInfo(dir).GetFiles("*.json").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(f => $"{f.Name}|{f.Length}|{f.LastWriteTimeUtc.Ticks}"))));

    private static string SheetPrint(string path) =>
        Print(Encoding.UTF8.GetBytes(new Regex("\"built\"\\s*:\\s*\"[^\"]*\"", RegexOptions.IgnoreCase).Replace(System.IO.File.ReadAllText(path), "", 1)));

    private static string Folder(string dir, string pattern, Func<string, string>? print = null)
    {
        print ??= Print;
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : [];
        return files.Length == 0 ? Absent : Print(Encoding.UTF8.GetBytes(string.Join("\n",
            files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Select(f => Path.GetFileName(f) + "|" + print(f)))));
    }

    private static (string Print, string? Layer) Winner(VirtualData v, string rel, string? leave)
    {
        var w = v.Files.GetValueOrDefault(Paths.Norm(rel))?.LastOrDefault(p => !p.Layer.Equals(leave, StringComparison.OrdinalIgnoreCase));
        if (w == null) return (Absent, null);
        return (w.Loose ? Print(w.FullPath) : Print(ExtractContext.ReadBytes(w)), w.Layer);
    }

    public void Save(string file) => Json.Write(file, this);

    /// <summary>What is no longer as it was, one plain line each (empty: nothing changed). The mod list is only read when a
    /// file of the virtual Data folder is asked for.</summary>
    public List<string> Changed(Func<VirtualData> data)
    {
        VirtualData? v = null;
        var lines = new List<string>();
        foreach (var i in Items)
        {
            string now;
            var from = "";
            switch (i.Kind)
            {
                case "file": now = Print(i.Path); break;
                case "folder": now = Folder(Path.GetDirectoryName(i.Path)!, Path.GetFileName(i.Path)); break;
                case "sheets":
                    var dir = Path.GetDirectoryName(i.Path)!;
                    now = i.Stamp == Stamp(dir) ? i.Print : Folder(dir, "*.json", SheetPrint);
                    break;
                case "data":
                    (now, var layer) = Winner(v ??= data(), i.Path, i.Leave);
                    if (layer != null) from = $" (now from '{layer}')";
                    break;
                default: now = ""; break;   // a kind a newer Concord wrote: not known to be the same
            }
            if (now == i.Print) continue;
            lines.Add(i.Print == Absent ? $"{i.Name}: there is one now{from}" : now == Absent ? $"{i.Name}: gone" : $"{i.Name}: changed{from}");
        }
        return lines;
    }

    /// <summary>Stops, before anything is written, when what was built is not of the files of now. again: the command that
    /// builds it.</summary>
    public static void Demand(string file, Func<VirtualData> data, string again)
    {
        if (Json.Read<FreshLook>(file) is not { Items.Count: > 0 } look)
            throw new InvalidOperationException("nothing written: Concord does not know which files this was built from (an older Concord built it, " +
                                                $"or the build stopped halfway or reported problems). Run '{again}' again, see that it reports none, then this command");
        var changed = look.Changed(data);
        if (changed.Count == 0) return;
        throw new InvalidOperationException($"nothing written: {changed.Count} thing(s) changed since '{again}':\n" +
            string.Concat(changed.Take(10).Select(c => $"  {c}\n")) + (changed.Count > 10 ? $"  ... {changed.Count - 10} more\n" : "") +
            $"Run '{again}' again, then this command");
    }
}
