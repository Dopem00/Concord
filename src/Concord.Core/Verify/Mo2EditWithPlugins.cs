using System.Text;

namespace Concord.Core.Verify;

/// <summary>A mod turned on or off together with its plugins (mo2 set --with-plugins): one change with one undo, where
/// 'mo2 set --mod' leaves the plugins to a second one. No line is ever taken out: MO2 drops the lines of plugins it no
/// longer finds itself, when it starts.</summary>
public static partial class Mo2Edit
{
    /// <summary>What the change would do. pluginsOfMod: the plugin files in the mod's folder; elsewhere: another
    /// place, in words, where the game would still find that plugin file with the mod off (the mod "X", the game's Data
    /// folder), null = nowhere. A plugin that is still found stays ticked. Turning on ticks the plugins the profile lists;
    /// one it does not list yet goes to the end (a master after the last master), but never behind a plugin that needs it: the game loads
    /// a plugin only after its masters. gameMasters: as in Plan.</summary>
    public static Mo2EditPlan PlanWithPlugins(string profileDir, string name, bool on, Func<string, IReadOnlyList<string>> pluginsOfMod,
        Func<string, string?> elsewhere, Func<string, IReadOnlyList<string>?>? mastersOf = null, IReadOnlyCollection<string>? gameMasters = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("name the mod");
        // the mod's own line, with the checks 'mo2 set --mod' makes (its lines about the plugins do not fit here)
        var p = PlanMod(profileDir, new Mo2EditPlan { Kind = "mod", Name = name.Trim(), Action = on ? "on" : "off" }, on, false, null, null, maySit: true);
        var sits = p.Changes.Count == 0;
        var plugins = pluginsOfMod(p.Name);
        if (plugins.Count == 0)
        {
            if (sits) throw Already(p.Name, on);
            p.Lines.Add("It has no plugins: nothing changes in MO2's right pane.");
            return p;
        }
        var file = Path.Combine(profileDir, "plugins.txt");
        if (!File.Exists(file))
            throw new InvalidOperationException($"no plugins.txt in {profileDir}: MO2 has not written it yet. Start MO2 once with this profile, close it, and try again");
        var list = RawList.Read(file);
        if (on) TickAll(profileDir, p, list, plugins, mastersOf, gameMasters ?? HcCheck.BaseMasters);
        else UntickAll(profileDir, p, list, plugins, elsewhere, mastersOf);
        if (p.Changes.Count == 0) throw Already(p.Name, on);
        return p;
    }

    private static void UntickAll(string profileDir, Mo2EditPlan p, RawList list, IReadOnlyList<string> plugins, Func<string, string?> elsewhere,
        Func<string, IReadOnlyList<string>?>? mastersOf)
    {
        var ticked = TickedPlugins(profileDir);
        var stay = plugins.Where(x => ticked.Contains(x) && elsewhere(x) != null).ToList();
        var gone = plugins.Where(x => ticked.Contains(x) && !stay.Contains(x)).ToList();
        var many = gone.Count > 1;
        foreach (var x in gone) SetTick(list, x, false);
        if (gone.Count > 0)
        {
            p.Lines[0] = p.Changes.Count == 0 ? $"Untick {Names(gone)} in MO2's right pane. {p.Lines[0]}" : $"Turn the mod \"{p.Name}\" off together with its plugin{(many ? "s" : "")} {Names(gone)} (the tick boxes in MO2's left and right pane).";
            Changed(p, "plugins.txt", list);
        }
        else if (stay.Count == 0) p.Lines.Add($"Its plugin{(plugins.Count > 1 ? "s are" : " is")} not ticked: nothing changes in MO2's right pane.");
        foreach (var x in stay) p.Lines.Add(Stays(x, elsewhere(x)!));
        if (Dependents(ticked, gone, mastersOf) is { Count: > 0 } needs && (p.WontStart = WontStart(needs, gone, mastersOf)) != null)
            p.Warnings.Add($"The game will not start until you untick {Names(needs)} too: {(needs.Count > 1 ? "they need" : "it needs")} {(many ? "the plugins" : "the plugin")} this turns off.");
        p.Warnings.Add("A save made with this mod on may not work well without it. Keep that save, so you can go back.");
    }

    private static void TickAll(string profileDir, Mo2EditPlan p, RawList list, IReadOnlyList<string> plugins, Func<string, IReadOnlyList<string>?>? mastersOf,
        IReadOnlyCollection<string> gameMasters)
    {
        var before = TickedPlugins(profileDir);
        var listed = Plugins(profileDir).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tick = plugins.Where(x => listed.Contains(x) && !before.Contains(x)).ToList();
        var add = MastersFirst(plugins.Where(x => !listed.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(), mastersOf);
        foreach (var x in tick) SetTick(list, x, true);
        var masters = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string> Needs(string x) => masters.TryGetValue(x, out var m) ? m : masters[x] = mastersOf?.Invoke(x) ?? [];
        var early = new List<string>();
        foreach (var x in add) if (AddPlugin(list, InCodePage("*" + x, x), x, Needs) is { } user) early.Add($"\"{x}\" stands before \"{user}\", which needs it");
        var all = tick.Concat(add).ToList();
        if (all.Count > 0)
        {
            p.Lines[0] = p.Changes.Count == 0 ? $"Tick {Names(all)} in MO2's right pane. {p.Lines[0]}" : $"Turn the mod \"{p.Name}\" on together with its plugin{(all.Count > 1 ? "s" : "")} {Names(all)} (the tick boxes in MO2's left and right pane).";
            Changed(p, "plugins.txt", list);
        }
        else p.Lines.Add($"Its plugin{(plugins.Count > 1 ? "s are" : " is")} ticked already: nothing changes in MO2's right pane.");
        if (add.Count > 0)
        {
            p.Lines.Add($"New in the profile's plugin list: {Names(add)}. A new plugin goes to the end and wins over those before it; a master file goes after the last master.{(early.Count > 0 ? $" {string.Join("; ", early)}." : "")} You can move it afterwards.");
            var order = Path.Combine(profileDir, "loadorder.txt");
            if (File.Exists(order))
            {
                var lo = RawList.Read(order);
                var there = lo.Lines.Select(l => PluginName(RawList.Text(l))).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
                var fresh = add.Where(x => !there.Contains(x)).ToList();
                foreach (var x in fresh) AddPlugin(lo, Encoding.UTF8.GetBytes(x), x, Needs);
                if (fresh.Count > 0) Changed(p, "loadorder.txt", lo);
            }
        }
        if (mastersOf == null) return;
        // a plugin the list has already keeps its place, also one that a ticked plugin before it needs
        var places = Plugins(profileDir);
        foreach (var x in tick)
            if (places.TakeWhile(y => !Same(y, x)).FirstOrDefault(y => before.Contains(y) && !(IsMasterFile(x) && !IsMasterFile(y)) && Needs(y).Contains(x, StringComparer.OrdinalIgnoreCase)) is { } user)
                p.Warnings.Add($"\"{x}\" stands behind \"{user}\", which needs it: a plugin must load after its masters. Move \"{x}\" up in MO2's right pane.");
        var now = before.Concat(plugins).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var need = plugins.SelectMany(x => mastersOf(x) ?? []).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(m => !now.Contains(m) && !gameMasters.Contains(m, StringComparer.OrdinalIgnoreCase) && !IsImplicit(m, listed, mastersOf)).ToList();
        if (need.Count > 0) p.WontStart = $"The game will not start then: this mod's plugins need {Names(need)}, and your list does not load {(need.Count > 1 ? "them" : "it")}.";
        var off = need.Where(listed.Contains).ToList();
        var missing = need.Where(m => !listed.Contains(m)).ToList();
        if (off.Count > 0) p.Warnings.Add($"The game will not start until {Names(off)} {(off.Count > 1 ? "are" : "is")} ticked too: this mod's plugins need {(off.Count > 1 ? "them" : "it")}.");
        if (missing.Count > 0)
            p.Warnings.Add($"The game will not start until your list has {Names(missing)}: this mod's plugins need {(missing.Count > 1 ? "them" : "it")}. Install or turn on the mod that brings {(missing.Count > 1 ? "them" : "it")} first.");
    }

    private static void Changed(Mo2EditPlan p, string file, RawList list)
    {
        p.Changes.Add(file);
        p.Files[file] = list.Bytes();
        p.Source[file] = list.Sha!;
    }

    private static void SetTick(RawList list, string plugin, bool on)
    {
        var i = list.Find(t => PluginName(t) is { } n && Same(n, plugin));
        if (i < 0) return;
        var raw = list.Lines[i];
        var lead = raw.TakeWhile(b => b is (byte)' ' or (byte)'\t').Count();
        var ticked = raw.Length > lead && raw[lead] == '*';
        if (ticked == on) return;
        list.SetMark(i, lead, on ? 0 : 1, on ? "*" : "");
    }

    /// <summary>A new plugins.txt line as MO2 writes it (Util.ListText).</summary>
    private static byte[] InCodePage(string line, string plugin) => Util.ListText.EncodeAnsi(line) ??
        throw new InvalidOperationException($"\"{plugin}\" has a letter this Windows cannot write in plugins.txt, so MO2 cannot load it. Give the plugin file a name in plain letters first");

    private static bool IsMasterFile(string plugin) => IsMaster(plugin) || Path.GetExtension(plugin).Equals(".esl", StringComparison.OrdinalIgnoreCase);

    /// <summary>A new line for a plugin: at the end, a master file after the last master file (before every other plugin
    /// when there is none). When a plugin that stands before that place needs it, right before that one, which is returned; but
    /// never before one of its own masters.</summary>
    private static string? AddPlugin(RawList list, byte[] line, string plugin, Func<string, IReadOnlyList<string>> needs)
    {
        var at = list.Lines.Count;
        if (IsMasterFile(plugin))
        {
            at = list.Lines.FindLastIndex(l => PluginName(RawList.Text(l)) is { } n && IsMasterFile(n)) + 1;
            if (at == 0) at = list.Find(t => PluginName(t) != null) is var first and >= 0 ? first : list.Lines.Count;
        }
        string? user = null;
        var own = needs(plugin);
        var after = list.Lines.FindLastIndex(l => PluginName(RawList.Text(l)) is { } n && own.Contains(n, StringComparer.OrdinalIgnoreCase)) + 1;
        for (var i = after; i < at && user == null; i++)
            if (PluginName(RawList.Text(list.Lines[i])) is { } n && needs(n).Contains(plugin, StringComparer.OrdinalIgnoreCase)) (at, user) = (i, n);
        if (at > 0) list.Lines[at - 1] = list.Ended(list.Lines[at - 1]);
        list.Lines.Insert(at, list.Ended(line));
        return user;
    }

    /// <summary>The plugins with each one after its masters among them; the rest of the order stays.</summary>
    private static List<string> MastersFirst(List<string> plugins, Func<string, IReadOnlyList<string>?>? mastersOf)
    {
        var done = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Take(string x)
        {
            if (!seen.Add(x)) return;
            foreach (var m in mastersOf?.Invoke(x) ?? [])
                if (plugins.FirstOrDefault(y => Same(y, m)) is { } own) Take(own);
            done.Add(x);
        }
        foreach (var x in plugins) Take(x);
        return done;
    }
}
