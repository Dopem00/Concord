using System.Text.Json.Serialization;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Clash;

/// <summary>A quick look at the list without reading a plugin: which mod each active plugin comes from, with sizes and times.
/// It answers "did the list change since the last read" and "which mods can be picked" in a second or two; the read itself
/// uses the whole virtual Data folder. A text file inside an archive that changed alone is not seen.</summary>
public sealed class ClashScan
{
    /// <summary>One active plugin: its mod ("" when no mod has the file), size and time.</summary>
    public sealed record Line(string Plugin, string Mod, long Size, long Time);

    public List<Line> Plugins { get; set; } = [];
    /// <summary>The loose text files of those plugins and the ModGroup files, "path|size|time".</summary>
    public List<string> Others { get; set; } = [];
    /// <summary>The patches of the player's own choices that are in the game: ticked, and a turned-on mod has the file (an
    /// undone patch leaves its line in the list until MO2 is opened). Not part of the saved look.</summary>
    [JsonIgnore] public HashSet<string> Ours { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>state\record-clashes.list.json: the look the last read started with.</summary>
    public static string FileFor(Workspace ws) => Path.Combine(ws.StateDir, "record-clashes.list.json");

    /// <summary>The look, and the few files it saw as a virtual Data folder (ModGroups.Files asks that).</summary>
    public static (ClashScan Scan, VirtualData Top) Take(Profile profile)
    {
        var inst = profile.Instance;
        if (!Directory.Exists(inst.DataDir))
            throw new DirectoryNotFoundException($"the game folder from ModOrganizer.ini (gamePath = {inst.GamePath}) has no " +
                "Data folder - fix the game path in MO2 (Settings > General), then run the command again");
        var layers = new List<(string Name, string Dir)> { (VirtualData.GameLayer, inst.DataDir) };
        layers.AddRange(profile.EnabledModsLowToHigh().Select(m => (m, Path.Combine(inst.ModsDir, m))));
        layers.Add((VirtualData.OverwriteLayer, inst.OverwriteDir));

        var listed = new List<FileInfo>[layers.Count];
        Parallel.For(0, layers.Count, i => listed[i] = Listed(layers[i].Dir));
        var top = new VirtualData();
        var info = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < layers.Count; i++)
            foreach (var f in listed[i])
            {
                var key = Paths.Norm(Path.GetRelativePath(layers[i].Dir, f.FullName));
                if (!top.Files.TryGetValue(key, out var list)) top.Files[key] = list = [];
                list.Add(new Provider(layers[i].Name, true, f.FullName, null));
                info[f.FullName] = f;
            }

        var scan = new ClashScan();
        var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in VirtualData.ActivePluginsInOrder(profile, top))
        {
            // the patch of the player's own choices: no mod to pick, and writing it does not make the last read old
            if (ClashPatch.IsOurs(name)) { if (top.Winner(name) != null) scan.Ours.Add(name); continue; }
            stems.Add(Path.GetFileNameWithoutExtension(name));
            scan.Plugins.Add(top.Winner(name) is { } w ? new Line(name, w.Layer, info[w.FullPath].Length, info[w.FullPath].LastWriteTimeUtc.Ticks) : new Line(name, "", 0, 0));
        }
        foreach (var key in top.Files.Keys.Order(StringComparer.Ordinal))
        {
            var stem = Path.GetFileNameWithoutExtension(key);
            var ours = key.StartsWith("strings/", StringComparison.Ordinal) ? stem.LastIndexOf('_') is > 0 and var at && stems.Contains(stem[..at])
                : key == ModGroups.GlobalFile || key.EndsWith(ModGroups.Extension, StringComparison.Ordinal) && stems.Contains(stem);
            if (ours && top.Winner(key) is { } w) scan.Others.Add($"{key}|{info[w.FullPath].Length}|{info[w.FullPath].LastWriteTimeUtc.Ticks}");
        }
        return (scan, top);
    }

    private static readonly string[] Extensions = [".esp", ".esm", ".esl", ModGroups.Extension];

    private static List<FileInfo> Listed(string dir)
    {
        var found = new List<FileInfo>();
        try
        {
            foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                if (e is FileInfo f)
                {
                    if (Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) || f.Name.Equals(ModGroups.GlobalFile, StringComparison.OrdinalIgnoreCase)) found.Add(f);
                }
                else if (e is DirectoryInfo d && d.Name.Equals("strings", StringComparison.OrdinalIgnoreCase))
                    found.AddRange(d.EnumerateFiles().Where(s => s.Extension.EndsWith("strings", StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a folder that is gone or closed gives no plugin
        return found;
    }

    /// <summary>The mods with an active plugin, and their plugins in load order.</summary>
    public Dictionary<string, List<string>> Mods() =>
        Plugins.Where(p => p.Mod.Length > 0).GroupBy(p => p.Mod, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Plugin).ToList(), StringComparer.OrdinalIgnoreCase);

    /// <summary>What is different from an earlier look, in plain words; null when nothing is.</summary>
    public string? Since(ClashScan before)
    {
        var old = before.Plugins.GroupBy(p => p.Plugin, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var now = Plugins.Select(p => p.Plugin).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int added = now.Count(p => !old.ContainsKey(p)), gone = old.Keys.Count(p => !now.Contains(p));
        var changed = Plugins.Count(p => old.TryGetValue(p.Plugin, out var o) && o with { Plugin = p.Plugin } != p);
        var parts = new List<string>();
        if (added > 0) parts.Add(added == 1 ? "1 plugin is new" : $"{added:N0} plugins are new");
        if (gone > 0) parts.Add(gone == 1 ? "1 plugin is gone" : $"{gone:N0} plugins are gone");
        if (changed > 0) parts.Add(changed == 1 ? "1 plugin changed" : $"{changed:N0} plugins changed");
        if (!Plugins.Select(p => p.Plugin).Where(old.ContainsKey).SequenceEqual(before.Plugins.Select(p => p.Plugin).Where(now.Contains), StringComparer.OrdinalIgnoreCase))
            parts.Add("the load order changed");
        if (!Others.SequenceEqual(before.Others)) parts.Add("a text file or ModGroup file changed");
        if (parts.Count == 0) return null;
        var text = parts.Count == 1 ? parts[0] : string.Join(", ", parts.SkipLast(1)) + " and " + parts[^1];
        return char.ToUpperInvariant(text[0]) + text[1..];
    }
}
