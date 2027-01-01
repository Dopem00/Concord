using Concord.Core.Formats;
using Concord.Core.Vfs;

namespace Concord.Core.Map;

/// <summary>A value a HUD widget shows (rule B11: "a text message only for something no HUD element shows"). Mod /
/// Script / Function = the code that draws it; Widget = the drawing call ("iwant_status_bars.seticonstatus"); Shows =
/// the values that code reads (PexEffects.Reads, lower case), followed through the drawing mod's own getters (an
/// interface script's GetArousalLevel reads SexLab Aroused's getter) and kept only where they are values (HudStats.Value).</summary>
public sealed record HudValue(string Mod, string Script, string Function, string Widget, List<string> Shows);

/// <summary>Which values the list's HUD widgets show, read from the compiled scripts: every function that hands a computed
/// value to a widget - iWant Widgets / iWant Status Bars (setMeterPercent, setText, setIconStatus) or a SkyUI widget
/// script (one whose parents reach SKI_WidgetBase: SetPercent, setMeterPercent, setText) - with what the values it hands
/// over come from (else what it reads). A chatter switch whose message reads one of those values reports something a
/// HUD shows (AutoDecisions, rule B11).</summary>
public static class HudStats
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> Frameworks = new(Cmp) { "iwant_widgets", "iwant_status_bars", "iwant_widgets_native" };
    private static readonly HashSet<string> Setters = new(Cmp) { "seticonstatus", "setmeterpercent", "settext", "setpercent" };
    private static readonly HashSet<string> Numbers = new(Cmp) { "int", "float" };

    public static List<HudValue> Find(MapContext ctx)
    {
        var byName = ctx.SummaryByName;
        var widgetTypes = new Dictionary<string, bool>(Cmp);
        bool Widget(string type)
        {
            if (widgetTypes.TryGetValue(type, out var known)) return known;
            var t = type;
            var result = false;
            for (var depth = 0; depth < 8 && t != null; depth++)
            {
                if (Frameworks.Contains(t) || t.Equals("ski_widgetbase", StringComparison.OrdinalIgnoreCase)) { result = true; break; }
                t = byName.GetValueOrDefault(t)?.Parent;
            }
            return widgetTypes[type] = result;
        }
        var found = new List<HudValue>();
        // a widget script draws itself; the scripts that hand it values are the HUD's sources
        foreach (var sum in byName.Values.Where(s => s.Layer != VirtualData.GameLayer && !Widget(s.Name) && s.Needs.Any(Widget))
                     .OrderBy(s => s.Layer, Cmp).ThenBy(s => s.Name, Cmp))
        {
            if (ctx.Scripts.Get(sum.Name) is not { } s) continue;
            foreach (var (fn, e) in s.FunctionEffects)
            {
                var draws = e.Calls.Where(c => c.LastIndexOf('.') is var dot and > 0 && Setters.Contains(c[(dot + 1)..]) && Widget(c[..dot])).ToList();
                if (draws.Count == 0) continue;
                var name = fn[(fn.IndexOf('.') + 1)..];
                // what is handed to the widget (a literal - a meter reset, a position call - shows nothing): the values the
                // arguments come from, anywhere in the script; when none can be traced, what the function reads
                var handed = s.ArgSources.Where(a => a.InFunction.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                                                     Setters.Contains(a.Function) && a.TargetType != null && Widget(a.TargetType)).ToList();
                if (handed.Count == 0) continue;
                var traced = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var a in handed) Sources(s, a.Source, traced, 0);
                var shows = Expand(ctx, byName, sum.Layer, traced).Where(r => Value(ctx, r, Widget)).ToList();
                if (shows.Count == 0)
                    shows = Expand(ctx, byName, sum.Layer, e.Reads ?? []).Where(r => Value(ctx, r, Widget)).ToList();
                if (shows.Count > 0) found.Add(new HudValue(sum.Layer, s.Name, name, draws[0], shows));
            }
        }
        return found;
    }

    /// <summary>What a value handed over comes from: a script variable's assignments (followed twice), a global, a stored
    /// key, another object's property; a call's result as the script's own read of that function.</summary>
    private static void Sources(PexScript s, PexSource src, SortedSet<string> into, int depth)
    {
        switch (src.Kind)
        {
            case "global": into.Add("global:" + src.Name.ToLowerInvariant()); break;
            case "key": into.Add("key:" + src.Name.ToLowerInvariant()); break;
            case "property" when src.Type != null: into.Add($"{src.Type}.{src.Name[(src.Name.LastIndexOf('.') + 1)..]}".ToLowerInvariant()); break;
            case "call":
                var fn = src.Name[(src.Name.LastIndexOf('.') + 1)..].ToLowerInvariant();
                foreach (var r in s.FunctionEffects.Values.SelectMany(e => e.Reads ?? []).Where(r => r.EndsWith("." + fn, StringComparison.Ordinal)))
                    into.Add(r);
                break;
            case "variable" when depth < 2:
                foreach (var from in s.VariableSources.GetValueOrDefault(src.Name) ?? []) Sources(s, from, into, depth + 1);
                break;
        }
    }

    /// <summary>Reads followed through the reading mod's own getters, three deep: a mod's interface script that wraps
    /// another mod's getter shows that getter. The own getter stays in the set too.</summary>
    public static SortedSet<string> Expand(MapContext ctx, IReadOnlyDictionary<string, Deps.ScriptSummary> byName, string mod, IEnumerable<string> reads)
    {
        var all = new SortedSet<string>(reads, StringComparer.Ordinal);
        var frontier = all.ToList();
        for (var depth = 0; depth < 3 && frontier.Count > 0; depth++)
        {
            var next = new List<string>();
            foreach (var r in frontier)
            {
                var dot = r.IndexOf('.');
                if (r.Contains(':') || dot <= 0) continue;
                var type = r[..dot];
                if (byName.GetValueOrDefault(type)?.Layer is not { } layer || !layer.Equals(mod, StringComparison.OrdinalIgnoreCase)) continue;
                if (ctx.Scripts.Get(type)?.FunctionEffects.GetValueOrDefault(r) is not { Reads: { } more }) continue;
                foreach (var m in more)
                    if (all.Add(m)) next.Add(m);
            }
            frontier = next;
        }
        return all;
    }

    /// <summary>A read that is a value worth showing: a global, a stored key (not a plugin's file name or a number), or a
    /// number (int / float) getter or property of a mod's own script type - not the game's types (Actor.GetActorValue
    /// says nothing about which value), not a widget framework, not an MCM script (a setting).</summary>
    public static bool Value(MapContext ctx, string read, Func<string, bool>? widget = null)
    {
        if (read.StartsWith("global:", StringComparison.Ordinal)) return true;
        if (read.StartsWith("key:", StringComparison.Ordinal))
        {
            var k = read[4..];
            return k.Length > 0 && !k.EndsWith(".esp") && !k.EndsWith(".esm") && !k.EndsWith(".esl") && !double.TryParse(k, out _);
        }
        var dot = read.IndexOf('.');
        if (dot <= 0) return false;
        var type = read[..dot];
        var member = read[(dot + 1)..];
        if (widget?.Invoke(type) == true || Frameworks.Contains(type)) return false;
        // a version number is no stat: an interface checks it before reading one, a "needs version X" message reports it
        if (member.Contains("version", StringComparison.OrdinalIgnoreCase)) return false;
        if (ctx.Data.Files.TryGetValue($"scripts/{type}.pex", out var provs) && provs.Any(p => p.Layer == VirtualData.GameLayer)) return false;
        if (McmScripts(ctx).Contains(type)) return false;
        if (ctx.Scripts.Get(type) is not { } s) return false;
        return s.Functions.Any(f => f.Name.Equals(member, StringComparison.OrdinalIgnoreCase) && Numbers.Contains(f.Returns)) ||
               s.Properties.Any(p => p.Name.Equals(member, StringComparison.OrdinalIgnoreCase) && Numbers.Contains(p.Type));
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MapContext, HashSet<string>> McmCache = new();

    private static HashSet<string> McmScripts(MapContext ctx) => McmCache.GetValue(ctx, c =>
        c.Catalogs.Values.SelectMany(x => x.McmMenus).Select(m => m.Script).OfType<string>().ToHashSet(Cmp));
}
