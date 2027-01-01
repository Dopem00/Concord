using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Vfs;

namespace Concord.Core.Map;

/// <summary>A way into a mod's options or choices from inside the game, not through the MCM: a book you read, a spell or
/// power you cast, an item you use, an activator, a perk, or a dialogue line, whose script opens a menu (a message box
/// with buttons, a UIExtensions list / wheel / text-entry menu) or changes a setting (a global, a storage value).
/// Settings = it writes a global, property or storage key that the mod's MCM also writes or shows (Shares; McmOptions =
/// the MCM options behind them, when the MCM script ties them to one); everything else is an action (a device menu, a
/// furniture prompt; Touches = what it sets that only the MCM script's own code sets too, not one option).
/// LooksLikeSettings = named like settings but sharing nothing with the MCM: a candidate for a closer look.</summary>
public sealed record InGameMenu(string Mod, string Entry, string Record, string? Name, string Script, List<string> Opens,
    bool ChangesValues, bool LooksLikeSettings, string? Text, List<string>? Shares = null, List<string>? McmOptions = null,
    List<string>? Touches = null)
{
    public bool Settings => Shares is { Count: > 0 };
}

public static class InGameMenus
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> UiTypes = new(Cmp)
        { "UIListMenu", "UIWheelMenu", "UITextEntryMenu", "UISelectionMenu", "UIMagicMenu", "UIStatsMenu", "UICosmeticMenu", "UIMenuBase" };
    private static readonly HashSet<string> SetFns = new(Cmp)
    {
        "SetValue", "SetValueInt", "SetIntValue", "SetFloatValue", "SetStringValue", "SetFormValue",
        "SetPathIntValue", "SetPathFloatValue", "SetPathStringValue", "SetPathFormValue",
    };
    private static readonly Regex Settingsy = new(@"(settings?|config|options?|menu|toggle|difficulty|mode\b|preferences?|customi[sz]e|adjust|enable|disable)",
        RegexOptions.IgnoreCase);
    private static readonly Dictionary<string, string> EntryOf = new(StringComparer.Ordinal)
    {
        ["Book"] = "book", ["MagicEffect"] = "spell / power", ["MiscItem"] = "item", ["Armor"] = "item", ["Weapon"] = "item",
        ["Key"] = "item", ["Activator"] = "activator", ["Perk"] = "perk", ["Furniture"] = "furniture",
    };

    public static List<InGameMenu> Find(MapContext ctx)
    {
        var result = new List<InGameMenu>();
        // not a mod's menu: generated output (it copies vanilla records) and records the base game defines (mining
        // prompts, shrines - the unofficial patches only fix their scripts)
        var baseGame = VirtualData.ImplicitPlugins(ctx.Profile.Instance);
        var generated = new Dictionary<string, bool>(Cmp);
        bool Generated(string mod) => generated.TryGetValue(mod, out var g) ? g : generated[mod] = ModProfiler.Profile(ctx, mod).Kinds.Contains("generated");
        bool Vanilla(string formId) => formId.Split(':') is [_, var p] && baseGame.Contains(p);
        string? ModOf(string plugin) => ctx.ModOfPlugin.GetValueOrDefault(plugin) is { } l && l != VirtualData.GameLayer && !Generated(l) ? l : null;
        // the names the entry's MCM menus write or show -> the option labels behind each ("" = the MCM script writes it,
        // no single option drives it)
        var mcm = new McmLinks(ctx);
        var mcmNames = new Dictionary<(string, string), Dictionary<string, HashSet<string>>>();
        Dictionary<string, HashSet<string>> McmNames(string mod, string plugin)
        {
            var key = (mod, plugin.ToLowerInvariant());
            if (mcmNames.TryGetValue(key, out var names)) return names;
            return mcmNames[key] = mcm.Names(mod, [plugin]).ToDictionary(kv => kv.Key,
                kv => kv.Value.Select(x => x.Option is { } o ? o.Text is { Length: > 0 } t ? t : o.Id ?? o.Kind : "").ToHashSet(StringComparer.Ordinal), Cmp);
        }
        var cache = new Dictionary<string, (List<string>, bool, List<string>)>(Cmp);
        (List<string> Opens, bool Sets, List<string> Written) Scan(string script)
        {
            if (cache.TryGetValue(script, out var hit)) return hit;
            var s = ctx.Scripts.Get(script);
            if (s == null) return cache[script] = ([], false, []);
            var opens = new List<string>();
            // Message.Show returns the button pressed: a menu. Debug.MessageBox has no buttons and is not one.
            if (s.Calls.Any(c => c.Function.Equals("Show", StringComparison.OrdinalIgnoreCase) &&
                                 (c.Class?.Equals("Message", StringComparison.OrdinalIgnoreCase) == true || s.Needs.Contains("Message"))))
                opens.Add("message box");
            opens.AddRange(s.Needs.Where(UiTypes.Contains));
            if (s.Calls.Any(c => c.Class?.Equals("UIExtensions", StringComparison.OrdinalIgnoreCase) == true)) opens.Add("UIExtensions");
            // what it writes: globals it sets (directly, read off a quest - _SNQuest._SNAutoHungerToggle.SetValue(0) -
            // or through a helper it hands them to), properties it sets on other objects, the key a StorageUtil /
            // JsonUtil setter names
            var written = s.Writes.Where(w => w.Via == "global" || w.Owner != null).Select(w => w.Name).ToList();
            foreach (var c in s.Calls.Where(c => c.Op == "static" && SetFns.Contains(c.Function)))
                if (c.Args.Count > 1 && c.Args[1].AsString is { Length: > 0 } key) written.Add("key:" + key);
            return cache[script] = (opens.Distinct(Cmp).ToList(), written.Count > 0 || s.Calls.Any(c => SetFns.Contains(c.Function)),
                written.Distinct(Cmp).ToList());
        }
        foreach (var a in ctx.Attachments)
        {
            if (!EntryOf.TryGetValue(a.Type, out var entry) || Vanilla(a.FormId) || ModOf(a.Plugin) is not { } mod) continue;
            var (opens, sets, written) = Scan(a.Script);
            if (opens.Count == 0) continue;
            var named = Settingsy.IsMatch(a.EditorId ?? "") || Settingsy.IsMatch(a.Script);
            var (shares, options, touches) = Shared(written, McmNames(mod, a.Plugin), named);
            result.Add(new InGameMenu(mod, entry, a.FormId, a.EditorId, a.Script, opens, sets, shares.Count == 0 && named, null,
                shares, options, touches));
        }
        foreach (var d in ctx.Dialogue)
        {
            if (Vanilla(d.FormId) || ModOf(d.Plugin) is not { } mod) continue;
            var text = d.Prompt ?? d.TopicText;
            // a line that writes one of the mod's MCM settings counts whatever it says
            if (d.FragmentScript == null && (string.IsNullOrWhiteSpace(text) || !Settingsy.IsMatch(text))) continue;
            var (opens, sets, written) = d.FragmentScript != null ? Scan(d.FragmentScript) : ([], false, []);
            var settingsWords = text != null && Settingsy.IsMatch(text);
            var (shares, options, _) = Shared(written, McmNames(mod, d.Plugin), settingsWords);
            var calls = d.BeginCalls.Concat(d.EndCalls).Any(c => SetFns.Any(f => c.Contains(f.ToLowerInvariant() + "(", StringComparison.OrdinalIgnoreCase)));
            if (shares.Count == 0 && !(settingsWords && (opens.Count > 0 || sets || calls))) continue;
            result.Add(new InGameMenu(mod, "dialogue", d.FormId, d.EditorId, d.FragmentScript ?? "", opens, sets || calls, shares.Count == 0, text,
                shares, options));
        }
        return result.DistinctBy(r => (r.Mod, r.Entry, r.Record, r.Script)).OrderBy(r => r.Mod, Cmp).ThenBy(r => r.Entry).ToList();
    }

    /// <summary>The written names the MCM also writes or shows (option-linked first) and the MCM options behind them.
    /// Names only the MCM script writes, with no option behind them (a profile load, a reset, a debug button), count as
    /// settings only for an entry named like settings; elsewhere they are state the MCM also touches (Touches).</summary>
    private static (List<string> Shares, List<string>? Options, List<string>? Touches) Shared(List<string> written,
        Dictionary<string, HashSet<string>> mcm, bool namedLikeSettings)
    {
        var shares = written.Where(mcm.ContainsKey).OrderBy(n => mcm[n].All(l => l.Length == 0)).ToList();
        var options = shares.SelectMany(n => mcm[n]).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (options.Count == 0 && !namedLikeSettings && shares.Count > 0) return ([], null, shares);
        return (shares, options.Count > 0 ? options : null, null);
    }

    public static string Render(List<InGameMenu> menus)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# In-game menus and settings (outside the MCM)");
        sb.AppendLine();
        var settings = menus.Where(m => m.Settings).ToList();
        var look = menus.Where(m => !m.Settings && m.LooksLikeSettings).ToList();
        sb.AppendLine($"{menus.Count} entries in {menus.Select(m => m.Mod).Distinct(Cmp).Count()} mods. SETTINGS (write what the mod's MCM writes): " +
                      $"{settings.Count} in {settings.Select(m => m.Mod).Distinct(Cmp).Count()} mods. Named like settings but sharing nothing: {look.Count} " +
                      $"in {look.Select(m => m.Mod).Distinct(Cmp).Count()} mods. The rest are actions (device menus, prompts).");
        foreach (var g in menus.GroupBy(m => m.Entry).OrderByDescending(g => g.Count()))
            sb.AppendLine($"- {g.Key}: {g.Count()} in {g.Select(m => m.Mod).Distinct(Cmp).Count()} mods");
        foreach (var g in menus.GroupBy(m => m.Mod, Cmp).OrderBy(g => g.Key, Cmp))
        {
            sb.AppendLine();
            sb.AppendLine($"## {g.Key}");
            foreach (var m in g.Take(25))
                sb.AppendLine($"- {m.Entry} {m.Name ?? m.Record} ({m.Script}): opens {(m.Opens.Count > 0 ? string.Join(", ", m.Opens) : "no menu")}" +
                              (m.Settings ? $"; SETTINGS: writes {Few(m.Shares!)}" +
                                            (m.McmOptions != null ? $" = MCM {Few(m.McmOptions)}" : " (the MCM script writes them too)")
                                  : m.LooksLikeSettings ? "; named like settings (check)"
                                  : "; action" + (m.Touches != null ? $" (also sets what the MCM script sets: {Few(m.Touches)})" : "")) +
                              (m.Text != null ? $" - \"{(m.Text.Length > 80 ? m.Text[..80] + "…" : m.Text)}\"" : ""));
            if (g.Count() > 25) sb.AppendLine($"- ... {g.Count() - 25} more");
        }
        return sb.ToString();
    }

    private static string Few(List<string> items) =>
        string.Join(", ", items.Take(4).Select(i => i.Length > 40 ? i[..40] + "…" : i)) + (items.Count > 4 ? $" (+{items.Count - 4})" : "");
}
