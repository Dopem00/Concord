using System.Globalization;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Clash;

/// <summary>One plugin line of a ModGroup with its marks.</summary>
/// <param name="Optional">"+": the group counts without it.</param>
/// <param name="Forbidden">"!": the group does not count when it is there.</param>
/// <param name="AnyOrderInBlock">"{": in any order with the block members beside it, after everything above the block.</param>
/// <param name="AnyOrder">"}": loads anywhere.</param>
/// <param name="Source">Its version may hide what earlier plugins of the group say ("-" and "@" switch this off).</param>
/// <param name="Target">Its version may be hidden by later plugins of the group ("-" and "#" switch this off).</param>
/// <param name="Crcs">The file must have one of these CRC32 values; null: any.</param>
public sealed record ModGroupItem(string Plugin, bool Optional, bool Forbidden, bool AnyOrderInBlock, bool AnyOrder, bool Source, bool Target,
    IReadOnlyList<uint>? Crcs);

/// <summary>One [group]. Inactive: why it does not count on this list, null when it does.</summary>
public sealed record ModGroup(string Name, string File, IReadOnlyList<ModGroupItem> Items, string? Inactive);

/// <summary>xEdit's ModGroups: lists, written by mod authors and players, of plugins that are meant to overwrite each other.
/// Read from "&lt;plugin&gt;.modgroups" beside each active plugin and from "modgroups.txt" in Data; written from the format's
/// description (xEdit's modgroups.md), no xEdit code. A group counts only when every plugin it needs is there, none it
/// forbids is, and they load in its order. A line that cannot be read switches its group off and is named in Problems.</summary>
public sealed class ModGroups
{
    public const string GlobalFile = "modgroups.txt";
    public const string Extension = ".modgroups";

    private readonly HashSet<(int Later, int Earlier)> _hides = [];
    private readonly List<ModGroup> _groups = [];
    private readonly List<string> _problems = [];

    public static ModGroups None { get; } = new();

    public IReadOnlyList<ModGroup> Groups => _groups;
    public IReadOnlyList<string> Problems => _problems;
    public int Pairs => _hides.Count;

    /// <summary>A group says the later plugin may overwrite the earlier one (plugin numbers, ClashPlugin.Index).</summary>
    public bool Hides(int later, int earlier) => _hides.Contains((later, earlier));

    /// <summary>The ModGroup files the game folder would show for this load order, in the order they are read.</summary>
    public static IEnumerable<string> Files(IReadOnlyList<ClashPlugin> plugins, VirtualData data)
    {
        var names = plugins.Select(p => Path.GetFileNameWithoutExtension(p.Name) + Extension).Distinct(StringComparer.OrdinalIgnoreCase).Append(GlobalFile);
        foreach (var name in names)
            if (data.Winner(name) is { Loose: true } file) yield return file.FullPath;
    }

    /// <summary>Reads the files and decides which groups count.</summary>
    /// <param name="crc">The CRC32 of a plugin's file; asked only for plugins a group names with one.</param>
    public static ModGroups Read(IReadOnlyList<ClashPlugin> plugins, IEnumerable<string> files, Func<ClashPlugin, uint>? crc = null)
    {
        var result = new ModGroups();
        var byName = new Dictionary<string, ClashPlugin>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plugins) byName.TryAdd(p.Name, p);
        var crcs = new Dictionary<int, uint?>();
        uint? CrcOf(ClashPlugin p)
        {
            if (crcs.TryGetValue(p.Index, out var known)) return known;
            try { return crcs[p.Index] = crc?.Invoke(p) ?? Crc32.File(p.Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                result._problems.Add($"{p.Name}: could not be read to check its CRC ({e.Message})");
                return crcs[p.Index] = null;
            }
        }
        foreach (var file in files)
        {
            string[] lines;
            try { lines = File.ReadAllLines(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                result._problems.Add($"{Path.GetFileName(file)}: could not be read ({e.Message})");
                continue;
            }
            result.ReadFile(Path.GetFileName(file), lines, byName, CrcOf);
        }
        return result;
    }

    private void ReadFile(string file, string[] lines, Dictionary<string, ClashPlugin> byName, Func<ClashPlugin, uint?> crc)
    {
        string? name = null;
        var items = new List<ModGroupItem>();
        bool bad = false, first = true;
        void End()
        {
            if (name != null)
            {
                var present = new List<(ModGroupItem Item, ClashPlugin Plugin)>();
                var why = bad ? "a line in it could not be read" : Check(items, byName, crc, present);
                _groups.Add(new ModGroup(name, file, [.. items], why));
                if (why == null) AddPairs(present);
            }
            items.Clear();
            bad = false;
        }
        for (var n = 0; n < lines.Length; n++)
        {
            var line = lines[n].Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[')
            {
                End();
                first = false;
                name = line.EndsWith(']') ? line[1..^1].Trim() : null;
                if (name == null) _problems.Add($"{file}, line {n + 1}: the group name has no closing bracket: {line}");
                continue;
            }
            if (name == null)
            {
                // below a broken name line: that line is named already
                if (first) _problems.Add($"{file}, line {n + 1}: stands before the first group: {line}");
                continue;
            }
            if (Parse(line, out var why) is { } item) items.Add(item);
            else
            {
                bad = true;
                _problems.Add($"{file}, line {n + 1}: {why}: {line}");
            }
        }
        End();
    }

    /// <summary>One plugin line, or null and why it cannot be read.</summary>
    public static ModGroupItem? Parse(string line, out string why)
    {
        why = "";
        bool optional = false, forbidden = false, block = false, any = false, source = true, target = true;
        var i = 0;
        for (; i < line.Length; i++)
        {
            var mark = true;
            switch (line[i])
            {
                case '+': optional = true; break;
                case '!': forbidden = true; source = target = false; break;
                case '{': block = true; break;
                case '}': any = true; break;
                case '-': source = target = false; break;
                case '@': source = false; break;
                case '#': target = false; break;
                default: mark = false; break;
            }
            if (!mark) break;
        }
        var parts = line[i..].Split(':');
        var plugin = parts[0].Trim();
        if (plugin.Length == 0) why = "no plugin name";
        else if (parts.Length > 2) why = "more than one colon";
        if (why != "") return null;
        List<uint>? crcs = null;
        if (parts.Length == 2)
        {
            crcs = [];
            foreach (var c in parts[1].Split(',').Select(c => c.Trim()))
            {
                if (c.Length != 8 || !uint.TryParse(c, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
                {
                    why = "a CRC is not 8 hexadecimal digits";
                    return null;
                }
                crcs.Add(value);
            }
        }
        return new ModGroupItem(plugin, optional, forbidden, block, any, source, target, crcs);
    }

    /// <summary>Why the group does not count, or null and its plugins that are there.</summary>
    private static string? Check(List<ModGroupItem> items, Dictionary<string, ClashPlugin> byName, Func<ClashPlugin, uint?> crc,
        List<(ModGroupItem Item, ClashPlugin Plugin)> present)
    {
        foreach (var item in items)
        {
            var found = byName.TryGetValue(item.Plugin, out var plugin);
            var there = found && (item.Crcs == null || crc(plugin!) is { } c && item.Crcs.Contains(c));
            if (item.Forbidden)
            {
                if (there) return $"{item.Plugin} is active, and the group must not be used with it";
                continue;
            }
            if (there) present.Add((item, plugin!));
            else if (!item.Optional) return found ? $"{item.Plugin} is another version" : $"{item.Plugin} is not active";
        }
        // each plugin must load after everything listed above it; block members only after what stands above their block
        int above = -1, block = -1;
        foreach (var (item, plugin) in present)
        {
            if (item.AnyOrder) continue;
            if (!item.AnyOrderInBlock)
            {
                above = Math.Max(above, block);
                block = -1;
            }
            if (plugin.Index < above) return $"{plugin.Name} loads in another place than the group says";
            if (item.AnyOrderInBlock) block = Math.Max(block, plugin.Index);
            else above = plugin.Index;
        }
        return null;
    }

    private void AddPairs(List<(ModGroupItem Item, ClashPlugin Plugin)> present)
    {
        for (var later = 1; later < present.Count; later++)
        {
            if (!present[later].Item.Source) continue;
            for (var earlier = 0; earlier < later; earlier++)
                if (present[earlier].Item.Target && present[earlier].Plugin.Index < present[later].Plugin.Index)
                    _hides.Add((present[later].Plugin.Index, present[earlier].Plugin.Index));
        }
    }
}
