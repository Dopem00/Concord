using System.Text.RegularExpressions;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Extract;

/// <summary>A settings menu a mod builds as a web view, and the mod that ships it.</summary>
public sealed record ViewMenu(string Mod, McmMenu Menu);

/// <summary>Settings menus a mod draws as a web view (Magelight / PrismaUI: HTML + JS under
/// Data\&lt;framework&gt;\...\views\&lt;name&gt;) - SeverActions' Shift+8 menu. No MCM reading shows them. Read from the
/// view's script bundle: a control declared with an i18n label key and a setter that names the setting
/// (label: t("settings.allowConjuredGold"), value: ..., onChange: J("allowConjuredGold"), description: t("...Desc"),
/// min / max / step, a "?? default" in its value), its texts from the bundle's string dictionary (the first language
/// listed). A view written another way yields nothing. The values themselves are kept by the mod's DLL: they are set
/// by hand in that menu.</summary>
public static class WebViewMenus
{
    private static readonly Regex ViewRoot = new(@"^((?:magelight|prismaui)/(?:.+/)?views/[^/]+)/", RegexOptions.IgnoreCase);
    private static readonly Regex Dict = new(@"""([A-Za-z]\w*(?:\.\w+)+)""\s*:\s*""((?:[^""\\]|\\.)*)""");
    private static readonly Regex LabelKey = new(@"\blabel\s*:\s*\w+\(\s*""([^""]+)""");
    private static readonly Regex Setter = new(@"\bonChange\s*:\s*\w+\(\s*""(\w+)""\s*\)");
    private static readonly Regex DescKey = new(@"\bdescription\s*:\s*\w+\(\s*""([^""]+)""");
    private static readonly Regex Value = new(@"\bvalue\s*:\s*([^,{}]+)");
    private static readonly Regex Default = new(@"\?\?\s*(!0|!1|-?(?:\d+(?:\.\d+)?|\.\d+)|""[^""]*"")");

    public static List<ViewMenu> Read(VirtualData v, RunLog log)
    {
        var result = new List<ViewMenu>();
        var views = v.Files.Where(kv => kv.Key.EndsWith(".js") && kv.Value[^1].Loose && ViewRoot.IsMatch(kv.Key))
            .GroupBy(kv => ViewRoot.Match(kv.Key).Groups[1].Value);
        foreach (var view in views)
        {
            var texts = view.Select(kv => (Rel: kv.Key, Text: File.ReadAllText(kv.Value[^1].FullPath))).ToList();
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (_, text) in texts)
                foreach (Match m in Dict.Matches(text))
                    dict.TryAdd(m.Groups[1].Value, Regex.Unescape(m.Groups[2].Value));
            var options = new List<McmOption>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (rel, text) in texts)
                foreach (Match lm in LabelKey.Matches(text))
                {
                    var props = Props(text, lm.Index);
                    if (Setter.Match(props) is not { Success: true } set || !seen.Add(set.Groups[1].Value)) continue;
                    var value = Value.Match(props) is { Success: true } vm ? vm.Groups[1].Value.Trim() : "";
                    var def = Default.Match(value) is { Success: true } dm ? dm.Groups[1].Value switch
                    {
                        "!0" => "true",
                        "!1" => "false",
                        var x => x.Trim('"'),
                    } : null;
                    // minified numbers drop the leading zero (.5)
                    double? Num(string name) => Regex.Match(props, $@"\b{name}\s*:\s*(-?(?:\d+(?:\.\d+)?|\.\d+))(?![\w.])") is { Success: true } n
                        ? double.Parse(n.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
                    var (min, max, step) = (Num("min"), Num("max"), Num("step"));
                    var kind = value.StartsWith("!!") ? "toggle" : min != null && max != null ? "slider"
                        : Regex.IsMatch(props, @"\boptions\s*:") ? "menu" : "value";
                    var key = lm.Groups[1].Value;
                    var help = DescKey.Match(props) is { Success: true } d ? dict.GetValueOrDefault(d.Groups[1].Value) : null;
                    options.Add(new McmOption(kind, dict.GetValueOrDefault(key) ?? key, key, set.Groups[1].Value, null, help, def,
                        min, max, step, null, $"webview {Path.GetFileName(rel)}"));
                }
            if (options.Count == 0) continue;
            var name = view.Key[(view.Key.LastIndexOf('/') + 1)..];
            var framework = view.Key.StartsWith("magelight", StringComparison.OrdinalIgnoreCase) ? "Magelight" : "PrismaUI";
            var mod = v.Winner(view.Key + "/index.html")?.Layer ?? view.First().Value[^1].Layer;
            var menu = new McmMenu
            {
                Source = "webview", Name = $"{name} ({framework} view)", DisplayName = $"{name} ({framework} view)",
                Options = options,
                Notes = [$"a web view the mod's DLL opens ({view.Key}); its values are kept by the DLL - set them in that menu"],
            };
            result.Add(new ViewMenu(mod, menu));
        }
        log.Info($"web view menus: {result.Count} ({string.Join(", ", result.Select(r => $"{r.Menu.Name} {r.Menu.Options.Count}"))})");
        return result;
    }

    /// <summary>The props object a match sits in: from the match to the brace that closes the object, strings kept whole.</summary>
    private static string Props(string text, int from)
    {
        var depth = 0;
        var inStr = false;
        for (var i = from; i < text.Length && i < from + 4000; i++)
        {
            var c = text[i];
            if (c == '"' && text[i - 1] != '\\') inStr = !inStr;
            if (inStr) continue;
            if (c is '{' or '(' or '[') depth++;
            else if (c is '}' or ')' or ']' && --depth < 0) return text[from..i];
        }
        return text[from..Math.Min(text.Length, from + 4000)];
    }

    /// <summary>Adds the view menus to their mods' catalogs.</summary>
    public static void Apply(IDictionary<string, ModCatalog> catalogs, IEnumerable<ViewMenu> menus)
    {
        foreach (var (mod, menu) in menus)
            if (catalogs.TryGetValue(mod, out var cat) && cat.McmMenus.All(m => m.Name != menu.Name))
                cat.McmMenus.Add(menu);
    }
}
