namespace Concord.Core.Verify;

/// <summary>A mod as MO2's left pane shows it: on = its tick box, Under = the separator (heading) it stands under, Plugins =
/// the plugin files in its folder.</summary>
public sealed record Mo2ListMod(string Name, bool On, string? Under, IReadOnlyList<string> Plugins);

/// <summary>A plugin as the profile's plugins.txt has it: on = its tick box, Mod = the enabled mod its file comes from (null =
/// the game's folder or no file found).</summary>
public sealed record Mo2ListPlugin(string Name, bool On, string? Mod);

/// <summary>The profile's mods and plugins to pick from (mo2 list, state\mo2-list.json): read only, the lists as they are on
/// disk. Mods from the top of MO2's left pane down, plugins in load order.</summary>
public sealed class Mo2Listing
{
    public string Taken { get; set; } = "";
    public string Profile { get; set; } = "";
    public List<Mo2ListMod> Mods { get; set; } = [];
    public List<Mo2ListPlugin> Plugins { get; set; } = [];
    /// <summary>Lines MO2 does not manage (game DLC, Creation Club): not in Mods, they cannot be turned on or off there.</summary>
    public int Unmanaged { get; set; }

    private const string Separator = "_separator";

    /// <summary>pluginsOf: the plugin files in a mod's folder (read once per mod).</summary>
    public static Mo2Listing Read(string profileDir, string profile, Func<string, IReadOnlyList<string>> pluginsOf, DateTime now)
    {
        var file = Path.Combine(profileDir, "modlist.txt");
        if (!File.Exists(file)) throw new InvalidOperationException($"no modlist.txt in {profileDir}: not an MO2 profile folder");
        var r = new Mo2Listing { Taken = now.ToString("s"), Profile = profile };
        // modlist.txt has the highest priority first; MO2's left pane shows it last, and a separator above its mods
        string? under = null;
        var found = new List<(string Name, bool On, string? Under)>();
        foreach (var line in File.ReadAllLines(file).Reverse())
        {
            var t = line.TrimStart('﻿');
            if (t.Length < 2 || t[0] is not ('+' or '-' or '*')) continue;
            var name = t[1..].Trim();
            if (t[0] == '*') { r.Unmanaged++; continue; }
            if (name.EndsWith(Separator, StringComparison.OrdinalIgnoreCase)) { under = name[..^Separator.Length]; continue; }
            found.Add((name, t[0] == '+', under));
        }
        // the mod folders are read side by side: one by one, 4,000 of them held the Switch page up for 2 s
        r.Mods.AddRange(found.AsParallel().AsOrdered().Select(m => new Mo2ListMod(m.Name, m.On, m.Under, pluginsOf(m.Name))));
        // the file the game gets: the last enabled mod that has it
        var from = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in r.Mods.Where(m => m.On))
            foreach (var x in m.Plugins) from[x] = m.Name;
        r.Plugins = Mo2Change.ReadPlugins(Path.Combine(profileDir, "plugins.txt"))
            .Select(x => new Mo2ListPlugin(x.Name, x.On, from.GetValueOrDefault(x.Name))).ToList();
        return r;
    }
}
