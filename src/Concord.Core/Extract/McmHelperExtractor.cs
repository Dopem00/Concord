using System.Text.Json;

namespace Concord.Core.Extract;

/// <summary>MCM Helper menus: MCM\Config\&lt;Mod&gt;\config.json (pages, options, help text, ranges) plus the shipped
/// defaults in MCM\Config\&lt;Mod&gt;\settings.ini. User values live in MCM\Settings\&lt;Mod&gt;.ini (read as a config file).</summary>
public static class McmHelperExtractor
{
    public static IEnumerable<McmMenu> Extract(IReadOnlyList<OwnFile> files, ExtractContext ctx)
    {
        foreach (var f in files.Where(f => f.Rel.StartsWith("mcm/config/") && f.Rel.EndsWith("/config.json")))
        {
            var menu = new McmMenu { Source = "mcmhelper", Name = f.Rel.Split('/')[2], Folder = f.Rel.Split('/')[2] };
            var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var settingsIni = files.FirstOrDefault(x => x.Rel == f.Rel[..^"config.json".Length] + "settings.ini");
            if (settingsIni != null) ReadDefaults(settingsIni.Full, defaults);
            try
            {
                using var doc = JsonDocument.Parse(ExtractContext.ReadText(f.Full),
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                var root = doc.RootElement;
                menu.Name = Str(root, "displayName") ?? Str(root, "modName") ?? menu.Name;
                if (root.TryGetProperty("pages", out var pages))
                    foreach (var p in pages.EnumerateArray())
                    {
                        var pageName = ctx.Tr(Str(p, "pageDisplayName"));
                        menu.Pages.Add(pageName);
                        if (p.TryGetProperty("content", out var content)) Walk(content, pageName, menu, defaults, ctx);
                    }
                if (root.TryGetProperty("content", out var rootContent)) Walk(rootContent, null, menu, defaults, ctx);
            }
            catch (Exception e) { menu.Notes.Add("config.json unreadable: " + e.Message); }
            yield return menu;
        }
    }

    private static void Walk(JsonElement content, string? page, McmMenu menu, Dictionary<string, string> defaults, ExtractContext ctx)
    {
        foreach (var o in content.EnumerateArray())
        {
            var type = Str(o, "type") ?? "?";
            if (type == "empty") continue;
            if (o.TryGetProperty("content", out var inner) && inner.ValueKind == JsonValueKind.Array)
            {
                Walk(inner, page, menu, defaults, ctx); // group / sub-content
                continue;
            }
            var id = Str(o, "id");
            double? min = null, max = null, step = null;
            List<string>? choices = null;
            if (o.TryGetProperty("valueOptions", out var vo))
            {
                min = Num(vo, "min");
                max = Num(vo, "max");
                step = Num(vo, "step");
                if (vo.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array)
                    choices = opts.EnumerateArray().Select(x => ctx.Tr(x.ToString())).ToList();
            }
            var raw = Str(o, "text");
            string? def = null;
            if (id != null)
            {
                // "fForwardOffset:Camera" -> [Camera] fForwardOffset in settings.ini
                var parts = id.Split(':');
                var key = parts.Length == 2 ? parts[1] + "." + parts[0] : id;
                defaults.TryGetValue(key, out def);
            }
            menu.Options.Add(new McmOption(type, ctx.Tr(raw), raw, id, page, ctx.Tr(Str(o, "help")), def, min, max, step,
                choices, "config.json"));
        }
    }

    private static void ReadDefaults(string path, Dictionary<string, string> into)
    {
        var section = "";
        foreach (var raw in File.ReadLines(path))
        {
            var l = IniLine.Parse(raw);
            if (l.Kind == IniLineKind.Section) section = l.Section;
            else if (l.Kind == IniLineKind.Key) into[section + "." + l.Key] = l.Value(raw) is { Length: > 0 } v && Secrets.Is(section + "." + l.Key, v) ? Secrets.Mask : l.Value(raw);
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
