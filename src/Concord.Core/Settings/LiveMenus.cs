using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Decide;

namespace Concord.Core.Settings;

/// <summary>The menu values Concord Companion read in the running game (state\live\*.json), for the page only. The format is
/// the helper's: a file is one answer, {action: "dump", mods: [{script, name, pages: [{page, options: [{state, label,
/// type, value, value_text}]}]}]} or {action: "apply", changes: [{status, after, after_text, change: {...}}]}. Later
/// answers win over earlier ones, option by option. An option is matched to a row by script, page and state (or label),
/// and only when that names exactly one on both sides.</summary>
public sealed class LiveMenus
{
    private const char Sep = '|';
    private readonly Dictionary<string, string?> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>When the newest answer was given.</summary>
    public string Taken { get; private set; } = "";
    public int Count => _values.Count(v => v.Value != null);

    public static LiveMenus? Read(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        var live = new LiveMenus();
        foreach (var f in new DirectoryInfo(dir).GetFiles("*.json").OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal))
        {
            JsonNode? root;
            try { root = JsonNode.Parse(File.ReadAllText(f.FullName)); }
            catch (Exception e) when (e is JsonException or IOException) { continue; }
            if (root is not JsonObject o) continue;
            o = Live.Companion.Hidden(o);
            // some answers sit in an envelope
            if (o["action"] == null && o["result"] is JsonObject inner) o = inner;
            var took = Text(o["action"]) switch { "dump" => live.Dump(o), "apply" => o["dry_run"]?.ToString() != "true" && live.Applied(o), _ => false };
            if (took) live.Taken = f.LastWriteTime.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        }
        return live._values.Count > 0 ? live : null;
    }

    private bool Dump(JsonObject o)
    {
        var any = false;
        foreach (var mod in (o["mods"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var page in (mod["pages"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var name = Text(page["page"]) ?? Text(page["name"]) ?? "";
                var here = (page["options"] as JsonArray ?? []).OfType<JsonObject>()
                    .SelectMany(x => Keys(Text(mod["script"]) ?? "", name, Text(x["state"]), Text(x["label"])).Select(k => (k, v: Shown(x["value"], x["value_text"], Text(x["type"])))))
                    .GroupBy(x => x.k, StringComparer.OrdinalIgnoreCase);
                // two options with one label: neither is sure
                foreach (var g in here) { _values[g.Key] = g.Count() == 1 ? g.First().v : null; any = true; }
            }
        return any;
    }

    private bool Applied(JsonObject o)
    {
        var any = false;
        foreach (var c in (o["changes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Text(c["status"]) is not ("set" or "set_unverified") || c["change"] is not JsonObject ch) continue;
            foreach (var k in Keys(Text(ch["script"]) ?? "", Text(ch["page"]) ?? "", Text(ch["state"]), Text(ch["label"])))
                if (!_values.TryGetValue(k, out var had) || had != null) { _values[k] = Shown(c["after"], c["after_text"], Text(ch["type"])); any = true; }
        }
        return any;
    }

    private static IEnumerable<string> Keys(string script, string page, string? state, string? label)
    {
        if (!string.IsNullOrEmpty(state)) yield return string.Join(Sep, script, page, "s", state);
        if (!string.IsNullOrEmpty(label)) yield return string.Join(Sep, script, page, "l", label);
    }

    private static string? Shown(JsonNode? value, JsonNode? text, string? type) => type is "menu" or "text" or "input" && Text(text) is { Length: > 0 } t ? t : Text(value) ?? Text(text);

    private static string? Text(JsonNode? n) => n is JsonValue v ? v.TryGetValue<string>(out var s) ? s : v.ToString() : null;

    /// <summary>What the game showed for this row, or null.</summary>
    public string? Of(SettingRow r)
    {
        if (r.Source != "mcm" || r.Id.IndexOf('|') is not (> 4 and var bar)) return null;
        foreach (var k in Keys(r.Id[4..bar], r.RawPage ?? r.Page ?? "", r.State, r.RawLabel ?? r.Label))
            if (_values.TryGetValue(k, out var v)) return v;
        return null;
    }
}
