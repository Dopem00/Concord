using System.Security.Cryptography;
using System.Text;

namespace Concord.Core.Verify;

/// <summary>Plugins turned off together with every ticked plugin that needs them, down the whole chain (concord wontstart
/// off): one change with one undo, where 'mo2 set --plugin X --off' takes X alone and only names who still needs it.</summary>
public static partial class Mo2Edit
{
    /// <summary>What the change would do. first: the plugins to start from; why: a sentence about them, or null. mastersOf: a
    /// plugin's masters, null = its file could not be read. No line is taken out of the list.</summary>
    public static Mo2EditPlan PlanPluginsOff(string profileDir, IReadOnlyList<string> first, string? why, Func<string, IReadOnlyList<string>?> mastersOf)
    {
        var file = Path.Combine(profileDir, "plugins.txt");
        if (!File.Exists(file))
            throw new InvalidOperationException($"no plugins.txt in {profileDir}: MO2 has not written it yet. Start MO2 once with this profile, close it, and try again");
        var ticked = TickedPlugins(profileDir);
        // the names as the list writes them
        var start = first.Select(x => ticked.FirstOrDefault(t => Same(t, x)) ??
            throw new InvalidOperationException($"\"{x}\" is not ticked in this profile, so there is nothing to turn off")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (start.Count == 0) throw new InvalidOperationException("no plugin to turn off");
        var masters = ticked.ToDictionary(t => t, mastersOf, StringComparer.OrdinalIgnoreCase);
        var gone = new HashSet<string>(start, StringComparer.OrdinalIgnoreCase);
        var more = new List<string>();
        for (var again = true; again;)
        {
            var next = masters.Where(x => !gone.Contains(x.Key) && x.Value != null && x.Value.Any(gone.Contains)).Select(x => x.Key)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            gone.UnionWith(next);
            more.AddRange(next);
            again = next.Count > 0;
        }
        var list = RawList.Read(file);
        foreach (var x in gone) SetTick(list, x, false);
        // every name, not only the first eight: a player must see all that goes
        static string All(IEnumerable<string> names) => string.Join(", ", names.Select(x => $"\"{x}\""));
        var p = new Mo2EditPlan { Kind = "plugins", Name = start[0], Action = "off" };
        p.Lines.Add($"Untick {(gone.Count == 1 ? "1 plugin" : $"{gone.Count} plugins")} in MO2's right pane, as one change: {All(start.Concat(more))}.");
        if (why != null) p.Lines.Add(why);
        if (more.Count > 0) p.Lines.Add($"{more.Count} of them only because {(more.Count > 1 ? "they need" : "it needs")} a plugin that is turned off here: {All(more)}.");
        var unread = masters.Where(x => x.Value == null && !gone.Contains(x.Key)).Select(x => x.Key).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        if (unread.Count > 0) p.Warnings.Add($"Concord could not read what {Names(unread)} need{(unread.Count > 1 ? "" : "s")}, so {(unread.Count > 1 ? "they stay" : "it stays")} ticked.");
        p.Warnings.Add("The mods stay on, only their plugins are off. A save made with these plugins may not work well without them, so keep your saves.");
        Changed(p, "plugins.txt", list);
        return p;
    }

    /// <summary>One value for a preview: the lists it was made from and the lists it would write. The apply step takes it, so
    /// a list that changed in between is refused.</summary>
    public static string Token(Mo2EditPlan p)
    {
        var sb = new StringBuilder();
        foreach (var f in p.Files.Keys.OrderBy(x => x, StringComparer.Ordinal))
            sb.Append(f).Append('|').Append(p.Source.GetValueOrDefault(f)).Append('|').Append(Convert.ToHexString(SHA256.HashData(p.Files[f]))).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16].ToLowerInvariant();
    }
}
