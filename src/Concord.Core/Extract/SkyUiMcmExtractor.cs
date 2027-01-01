using System.Globalization;
using Concord.Core.Formats;

namespace Concord.Core.Extract;

/// <summary>SkyUI MCM menus, read from the compiled config script (a script that inherits SKI_ConfigBase), without a
/// decompiler. What it can see:
///  - every option the script adds (AddToggleOption, AddSliderOption, AddMenuOption, AddKeyMapOption, AddTextOption,
///    AddInputOption, AddColorOption, AddHeaderOption and their state-based "ST" forms) with literal labels / values;
///  - for state-based options: help text (SetInfoText in OnHighlightST) and slider default / range / step
///    (SetSliderDialog* in OnSliderOpenST) of that state;
///  - page names ($keys among the string literals of OnConfigInit and friends).
/// What it cannot see without a decompiler: which page a non-state option belongs to, computed labels, and values that
/// come from variables. Those stay null; houseCARL can decompile a script on demand when a later stage needs them.</summary>
public static class SkyUiMcmExtractor
{
    private static readonly Dictionary<string, string> AddKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AddToggleOption"] = "toggle", ["AddToggleOptionST"] = "toggle",
        ["AddSliderOption"] = "slider", ["AddSliderOptionST"] = "slider",
        ["AddMenuOption"] = "menu", ["AddMenuOptionST"] = "menu",
        ["AddKeyMapOption"] = "keymap", ["AddKeyMapOptionST"] = "keymap",
        ["AddTextOption"] = "text", ["AddTextOptionST"] = "text",
        ["AddInputOption"] = "input", ["AddInputOptionST"] = "input",
        ["AddColorOption"] = "color", ["AddColorOptionST"] = "color",
        ["AddHeaderOption"] = "header",
    };

    /// <summary>Menus from this mod's winning config scripts. Scripts built on MCM Helper (MCM_ConfigBase) are skipped:
    /// their menu is read from MCM\Config\...\config.json instead (helperMenus gets the script name attached).
    /// Framework base classes are skipped (they are not menus).</summary>
    public static IEnumerable<McmMenu> Extract(IReadOnlyList<(string Rel, Func<byte[]> Read)> scripts, ExtractContext ctx,
        List<McmMenu> helperMenus)
    {
        foreach (var (rel, read) in scripts)
        {
            var name = Path.GetFileNameWithoutExtension(rel);
            if (name.Equals("SKI_ConfigBase", StringComparison.OrdinalIgnoreCase) || !ctx.InheritsFrom(name, "SKI_ConfigBase"))
                continue;
            if (ctx.ConfigBaseScripts.Contains(name)) continue;
            if (ctx.InheritsFrom(name, "MCM_ConfigBase"))
            {
                if (helperMenus.Count == 1) helperMenus[0].Script ??= name;
                else if (helperMenus.Count == 0)
                    yield return new McmMenu { Source = "mcmhelper", Name = name, Script = name,
                        Notes = { "MCM Helper script without a config.json in this mod (menu defined elsewhere or by script)" } };
                continue;
            }
            PexScript s;
            try { s = Pex.Parse(read()); }
            catch (Exception) { continue; }
            yield return FromScript(s, ctx);
        }
    }

    private static string? Lit(PexValue? v) =>
        v is { IsLiteral: true } ? Convert.ToString(v.Value, CultureInfo.InvariantCulture) : null;

    private static McmMenu FromScript(PexScript s, ExtractContext ctx)
    {
        var menu = new McmMenu { Source = "skyui", Name = s.Name, Script = s.Name, ScriptParent = s.Parent };

        foreach (var (key, list) in s.FunctionStrings)
        {
            var fn = key.Contains('.') ? key[(key.LastIndexOf('.') + 1)..] : key;
            if (fn is not ("OnConfigInit" or "OnGameReload" or "OnVersionUpdate" or "OnConfigOpen")) continue;
            foreach (var str in list)
                if (str.StartsWith('$') && !menu.Pages.Contains(ctx.Tr(str))) menu.Pages.Add(ctx.Tr(str));
        }

        var help = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var range = new Dictionary<string, (string? Def, double? Min, double? Max, double? Step)>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in s.Calls.Where(c => !string.IsNullOrEmpty(c.State)))
        {
            var st = c.State!;
            if (c.Function.Equals("SetInfoText", StringComparison.OrdinalIgnoreCase) && c.Args.Count > 0 && c.Args[0].AsString is { } t)
                help[st] = ctx.Tr(t);
            if (!c.InFunction.Equals("OnSliderOpenST", StringComparison.OrdinalIgnoreCase)) continue;
            var cur = range.GetValueOrDefault(st);
            var nums = c.Args.Where(a => a.Kind is "int" or "float")
                .Select(a => Convert.ToDouble(a.Value, CultureInfo.InvariantCulture)).ToList();
            switch (c.Function.ToLowerInvariant())
            {
                case "setsliderdialogdefaultvalue" when nums.Count > 0: cur.Def = nums[0].ToString(CultureInfo.InvariantCulture); break;
                case "setsliderdialogrange" when nums.Count > 1: cur.Min = nums[0]; cur.Max = nums[1]; break;
                case "setsliderdialoginterval" when nums.Count > 0: cur.Step = nums[0]; break;
            }
            range[st] = cur;
        }

        var pageOf = Pages(s, ctx);
        var addCalls = 0;
        var computed = 0;
        foreach (var c in s.Calls)
        {
            string kind;
            bool isState, wrapper = false;
            if (AddKinds.TryGetValue(c.Function, out var k))
            {
                kind = k;
                isState = c.Function.EndsWith("ST", StringComparison.OrdinalIgnoreCase);
            }
            else if (WrapperKind(c.Function) is { } wk)
            {
                kind = wk;
                isState = false;
                wrapper = true;
            }
            else continue;
            addCalls++;
            var a = c.Args;
            var stateName = isState && a.Count > 0 ? a[0].AsString : null;
            // label: SkyUI calls have it at a fixed position; framework wrappers vary, so take their first string literal
            var raw = wrapper ? a.FirstOrDefault(x => x.Kind == "str")?.AsString
                              : (isState ? a.ElementAtOrDefault(1) : a.ElementAtOrDefault(0))?.AsString;
            var def = wrapper ? null : Lit(isState ? a.ElementAtOrDefault(2) : a.ElementAtOrDefault(1));
            double? min = null, max = null, step = null;
            if (stateName != null && range.TryGetValue(stateName, out var rg))
            {
                (min, max, step) = (rg.Min, rg.Max, rg.Step);
                def = rg.Def ?? def;
            }
            if (raw == null) computed++;
            // No de-duplication: an option added in two code branches is counted twice, but two DIFFERENT options with
            // the same label on different pages look identical here, and losing a real option is worse than a duplicate.
            var (page, rawPage) = pageOf(c);
            menu.Options.Add(new McmOption(kind, raw != null ? ctx.Tr(raw) : null, raw ?? "<computed>", stateName, page,
                stateName != null ? help.GetValueOrDefault(stateName) : null, def, min, max, step, null,
                (wrapper ? c.Function + " @ " : "") + (string.IsNullOrEmpty(c.State) ? c.InFunction : c.State + "." + c.InFunction),
                RawPage: rawPage));
        }
        if (menu.Options.Any(o => o.Page != null))
            menu.Notes.Add($"pages read from the compiled code: {menu.Options.Count(o => o.Page != null)} of {menu.Options.Count} options " +
                           "(OnPageReset's page tests, through the helpers it calls)");
        if (menu.Options.Count == 0)
            menu.Notes.Add("needs decompile: no options readable without one (menu built from variables, arrays or other scripts)");
        else if (computed > menu.Options.Count / 3)
            menu.Notes.Add($"needs decompile: {computed} of {addCalls} option calls use computed labels");
        return menu;
    }

    /// <summary>The page of each call, from the compiled code: OnPageReset's "if page == ..." tests (PexCall.ParamIs),
    /// carried into the script's own functions it calls - their own tests of a page parameter handed on count too. A
    /// helper called under two different pages gets none (the source reader, after a decompile, tells them apart).
    /// "page == """ is the opening page, as the source reader names it. Returns (translated page, raw page) or nulls.</summary>
    private static Func<PexCall, (string? Page, string? Raw)> Pages(PexScript s, ExtractContext ctx)
    {
        var none = new Func<PexCall, (string?, string?)>(_ => (null, null));
        if (s.Functions.FirstOrDefault(f => f.Name.Equals("OnPageReset", StringComparison.OrdinalIgnoreCase)) is not { Params: [var first, ..] }) return none;
        var own = s.Functions.Where(f => !f.Native).Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pageParams = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
            { ["OnPageReset"] = new(StringComparer.OrdinalIgnoreCase) { first.Name } };
        var fnPage = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["OnPageReset"] = null };
        var conflicted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? RawOf(PexCall c, string? inherited)
        {
            var pp = pageParams.GetValueOrDefault(c.InFunction);
            var test = c.ParamIs?.LastOrDefault(p => pp != null && pp.Contains(p.Param));
            if (test == null) return inherited;
            // an element the script never fills with a literal: shown by name ("Pages[2]"), never as a raw page
            return test.Value ?? "\0" + test.Element;
        }
        bool SelfCall(PexCall c) => own.Contains(c.Function) &&
            (c.Op == "method" && string.Equals(c.Target, "self", StringComparison.OrdinalIgnoreCase) ||
             c.Op == "static" && string.Equals(c.Class, s.Name, StringComparison.OrdinalIgnoreCase));
        // the callers first: a few rounds reach helpers of helpers
        for (var round = 0; round < 6; round++)
        {
            var changed = false;
            foreach (var c in s.Calls.Where(c => fnPage.ContainsKey(c.InFunction) && SelfCall(c)))
            {
                var page = conflicted.Contains(c.InFunction) ? null : RawOf(c, fnPage[c.InFunction]);
                if (!fnPage.TryGetValue(c.Function, out var had)) { fnPage[c.Function] = page; changed = true; }
                else if (had != page && !conflicted.Contains(c.Function)) { fnPage[c.Function] = null; conflicted.Add(c.Function); changed = true; }
                // the page parameter handed on: the callee's tests of it are page tests
                var callee = s.Functions.FirstOrDefault(f => f.Name.Equals(c.Function, StringComparison.OrdinalIgnoreCase));
                var pp = pageParams.GetValueOrDefault(c.InFunction);
                if (callee == null || pp == null) continue;
                for (var k = 0; k < c.Args.Count && k < callee.Params.Count; k++)
                    if (c.Args[k].Kind == "id" && c.Args[k].Value is string an && pp.Contains(an))
                    {
                        if (!pageParams.TryGetValue(callee.Name, out var cp)) pageParams[callee.Name] = cp = new(StringComparer.OrdinalIgnoreCase);
                        changed |= cp.Add(callee.Params[k].Name);
                    }
            }
            if (!changed) break;
        }
        return c =>
        {
            if (!fnPage.TryGetValue(c.InFunction, out var inherited)) return (null, null);
            var raw = RawOf(c, conflicted.Contains(c.InFunction) ? null : inherited);
            if (raw == null) return (null, null);
            if (raw.StartsWith('\0')) return (raw[1..], null);
            return raw.Length == 0 ? ("(opening page)", null) : (ctx.Tr(raw), raw);
        };
    }

    /// <summary>Option-adding helpers of MCM frameworks built on SkyUI: iSUm "MyAddSliderOption", ecMCM "ecSlider",
    /// zbf "CreateSliderOption", and similar. Returns the option kind, or null if the name is not such a helper.</summary>
    internal static string? WrapperKind(string fn)
    {
        var f = fn.ToLowerInvariant();
        if (!(f.StartsWith("myadd") || f.StartsWith("create") || f.StartsWith("ec") || f.StartsWith("add"))) return null;
        if (f is "addemptyoption" || f.EndsWith("value") || f.StartsWith("ecget") || f.StartsWith("ecset")) return null;
        foreach (var kind in new[] { "toggle", "slider", "menu", "keymap", "input", "color", "text", "header" })
            if (f.EndsWith(kind) || f.EndsWith(kind + "option") || f.EndsWith(kind + "optionst"))
                return kind;
        return null;
    }
}
