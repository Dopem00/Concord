using System.Text.RegularExpressions;
using Concord.Core.Extract;

namespace Concord.Core.Map;

/// <summary>Which MCM options stand behind a name a script reads or writes - a variable or property, a global, a
/// StorageUtil / MCM Helper key. Read from the options themselves (what each shows and its handler writes) and from the
/// MCM script's own code: the globals and properties it sets, tied to the option whose variable, id or state decides
/// the write (an MCM's "if DripPlayer / _WetDripPlayerToggle.SetValue(1)"). A null option = the MCM script sets the
/// name but no single option drives it (a settings profile load, a reset).</summary>
public sealed class McmLinks(MapContext ctx)
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    // control tables and map drafts are built in parallel over one McmLinks: the cache is written from several threads
    private readonly System.Collections.Concurrent.ConcurrentDictionary<McmMenu, Dictionary<string, HashSet<McmOption?>>> _menus = new(ReferenceEqualityComparer.Instance);
    private Dictionary<string, HashSet<string>>? _questPlugins;
    private List<(string Mod, McmMenu Menu)>? _all;

    /// <summary>A mod's MCM menus, and those whose quest is in one of the given plugins (a settings-loader mod can carry
    /// the winning copy of another mod's MCM script).</summary>
    public IEnumerable<(string Mod, McmMenu Menu)> MenusFor(string mod, IEnumerable<string> plugins)
    {
        _questPlugins ??= ctx.Attachments.Where(a => a.Type == "Quest").GroupBy(a => a.Script, Cmp)
            .ToDictionary(g => g.Key, g => g.Select(a => a.Plugin).ToHashSet(Cmp), Cmp);
        _all ??= ctx.Catalogs.SelectMany(kv => kv.Value.McmMenus.Select(m => (Mod: kv.Key, Menu: m))).ToList();
        var set = plugins.ToHashSet(Cmp);
        return _all.Where(x => x.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase) ||
                               x.Menu.Script != null && _questPlugins.GetValueOrDefault(x.Menu.Script)?.Overlaps(set) == true);
    }

    /// <summary>Every name the mod's MCM menus (see MenusFor) carry -> the menus and options behind it.</summary>
    public Dictionary<string, List<(McmMenu Menu, McmOption? Option)>> Names(string mod, IEnumerable<string> plugins)
    {
        var names = new Dictionary<string, List<(McmMenu, McmOption?)>>(Cmp);
        foreach (var (_, m) in MenusFor(mod, plugins))
            foreach (var (n, options) in Of(m))
            {
                if (!names.TryGetValue(n, out var l)) names[n] = l = [];
                l.AddRange(options.Select(o => (m, o)));
            }
        return names;
    }

    /// <summary>One menu's names -> the options behind each.</summary>
    public Dictionary<string, HashSet<McmOption?>> Of(McmMenu m)
    {
        if (_menus.TryGetValue(m, out var map)) return map;
        map = new Dictionary<string, HashSet<McmOption?>>(Cmp);
        var driver = new Dictionary<string, HashSet<McmOption?>>(Cmp);   // option variable, option id or state -> options
        static void Add(Dictionary<string, HashSet<McmOption?>> d, string k, McmOption? o)
        {
            if (!d.TryGetValue(k, out var l)) d[k] = l = new HashSet<McmOption?>(ReferenceEqualityComparer.Instance);
            l.Add(o);
        }
        var s = m.Script != null ? ctx.Scripts.Get(m.Script) : null;
        // a bare name an option handler writes may be a local ("temp", "msg"): keep the script's own variables and
        // properties only
        var fields = s?.Properties.Concat(s.Variables).Select(p => p.Name).ToHashSet(Cmp);
        foreach (var o in m.Options)
        {
            foreach (var x in (o.Writes ?? []).Append(o.Shows ?? ""))
                if (NameOf(x) is { } n && (fields == null || x.Contains('.') || n.StartsWith("key:") || fields.Contains(n)))
                { Add(map, n, o); Add(driver, n, o); }
            if (o.Id is { } id && (id.StartsWith("state:", StringComparison.OrdinalIgnoreCase) ? id[6..] : NameOf(id)) is { } key)
                Add(driver, key, o);
            // an MCM Helper option is its settings key ("iChance:General"), the one MCM.GetModSettingInt reads
            if (o.Source == "config.json" && o.Id is { } helper && helper.Contains(':')) Add(map, "key:" + helper, o);
        }
        // what the MCM script itself writes - the globals and properties behind its variables - and the option whose
        // variable or state decides it
        if (s != null)
            foreach (var w in s.Writes.Where(w => w.Via == "global" || w.Owner != null))
                foreach (var o in (w.DrivenBy != null ? driver.GetValueOrDefault(w.DrivenBy) : null) ??
                                  (w.State != null ? driver.GetValueOrDefault(w.State) : null) ?? [null])
                    Add(map, w.Name, o);
        return _menus.GetOrAdd(m, map);
    }

    /// <summary>The setting a write / show names: "X.SetValue()" / "X.GetValue()" -> X, "Config.bEnabled" -> bEnabled,
    /// "StorageUtil.SetIntValue "k"" -> key:k.</summary>
    public static string? NameOf(string x)
    {
        if (string.IsNullOrWhiteSpace(x)) return null;
        if (x.Contains("Util.", StringComparison.OrdinalIgnoreCase) && Regex.Match(x, "\"([^\"]+)\"") is { Success: true } k) return "key:" + k.Groups[1].Value;
        var m = Regex.Match(x, @"([A-Za-z_]\w*)\s*\.\s*(?:SetValue|SetValueInt|GetValue|GetValueInt|Mod)\b", RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value;
        var id = Regex.Match(x.Trim(), @"([A-Za-z_]\w*)\s*(?:\[[^\]]*\])?$");
        return id.Success && !x.Contains('(') ? id.Groups[1].Value : null;
    }
}
