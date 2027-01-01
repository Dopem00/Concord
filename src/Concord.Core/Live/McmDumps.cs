using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Extract;

namespace Concord.Core.Live;

/// <summary>One option of a dump with what names it: its menu, its page, and its place among the page's options of the
/// same label and type.</summary>
public sealed record DumpOption(JsonObject Menu, string Page, JsonObject Option, int Nth)
{
    public string McmId => McmDumps.Text(Menu["mcm_id"]);
    public string Script => McmDumps.Text(Menu["script"]);
    public string MenuName => McmDumps.Text(Menu["name"]) is { Length: > 0 } n ? n : Script;
    public string State => McmDumps.Text(Option["state"]);
    public string Label => McmDumps.Text(Option["label"]);
    public string Type => McmDumps.Text(Option["type"]);
}

/// <summary>The dumps in state\live and the options in them. Labels are as the menu's script has them ("$KEY"); McmWords
/// has the words the player reads.</summary>
public static class McmDumps
{
    internal static string Text(JsonNode? n) => n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : "";

    /// <summary>A dump file, or null when the file is something else (another result, an undo file).</summary>
    public static JsonObject? Read(string file) =>
        ReadAny(file) is { } o && Text(o["action"]) == "dump" && o["mods"] is JsonArray ? o : null;

    /// <summary>The dumps kept in state\live, newest first.</summary>
    public static IEnumerable<(string File, JsonObject Dump)> Newest(string stateDir)
    {
        var dir = Path.Combine(stateDir, "live");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in new DirectoryInfo(dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc))
            if (Read(f.FullName) is { } dump) yield return (f.FullName, dump);
    }

    /// <summary>What the game last showed: the newest whole dump, with the menus of newer partial ones (named menus, a
    /// stopped run) in place of its own, and with what 'live apply --write' and 'live key --write' set since. File = the whole dump
    /// (without one, the newest partial). Null without any dump.</summary>
    public static (string File, JsonObject Dump)? Current(string stateDir)
    {
        var dir = Path.Combine(stateDir, "live");
        if (!Directory.Exists(dir)) return null;
        var newer = new List<(string File, JsonObject Doc)>();
        string? file = null;
        var files = new DirectoryInfo(dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        // a dump that Concord 0.2.1 or older kept does not say it was asked for named menus only: its size does
        var whole = files.Count > 0 ? files.Max(f => f.Length) / 4 : 0;
        foreach (var f in files)
        {
            if (ReadAny(f.FullName) is not { } doc) continue;
            var dump = Text(doc["action"]) == "dump" && doc["mods"] is JsonArray;
            if (!dump && !(Text(doc["action"]) == "apply" && doc["changes"] is JsonArray && doc["dry_run"]?.GetValueKind() == JsonValueKind.False)) continue;
            newer.Add((f.FullName, doc));
            if (dump && doc["asked"] == null && doc["stopped"] == null && doc["error"] == null && f.Length >= whole) { file = f.FullName; break; }
        }
        file ??= newer.Find(n => Text(n.Doc["action"]) == "dump").File;
        if (file == null) return null;
        newer.Reverse();
        // applies older than the first dump say nothing about it
        var from = newer.FindIndex(n => Text(n.Doc["action"]) == "dump");
        var now = newer[from].Doc;
        foreach (var (_, doc) in newer.Skip(from + 1))
            if (Text(doc["action"]) == "dump") Over(now, doc);
            else Set(now, doc);
        return (file, now);
    }

    private static void Over(JsonObject whole, JsonObject part)
    {
        static (string, string) Key(JsonObject m) => (Text(m["script"]).ToLowerInvariant(), Text(m["name"]));
        var menus = whole["mods"]!.AsArray();
        foreach (var m in part["mods"]!.AsArray().OfType<JsonObject>().Where(m => m["pages"] is JsonArray { Count: > 0 }).ToList())
        {
            var at = menus.ToList().FindIndex(w => w is JsonObject o && Text(o["mcm_id"]) == Text(m["mcm_id"]));
            if (at < 0) at = menus.ToList().FindIndex(w => w is JsonObject o && Key(o) == Key(m));
            if (at >= 0) menus[at] = m.DeepClone();
            else menus.Add(m.DeepClone());
        }
    }

    private static void Set(JsonObject dump, JsonObject applied)
    {
        var options = Options(dump).ToList();
        foreach (var c in applied["changes"]!.AsArray().OfType<JsonObject>())
        {
            if (Text(c["status"]) is not ("set" or "set_unverified") || c["after"] is not { } after || c["change"] is not JsonObject change || Find(options, change) is not { } d) continue;
            d.Option["value"] = after.DeepClone();
            if (d.Type == "menu") d.Option["value_text"] = c["after_text"]?.DeepClone();
        }
    }

    private static JsonObject? ReadAny(string file)
    {
        // Concord 0.2.4 and older kept the answers with the passwords in them
        try { return JsonNode.Parse(File.ReadAllText(file)) is JsonObject o ? Companion.Hidden(o) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static IEnumerable<DumpOption> Options(JsonObject dump)
    {
        foreach (var m in (dump["mods"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var p in (m["pages"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var seen = new Dictionary<(string, string), int>();
                foreach (var o in (p["options"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    var key = (Text(o["type"]), Text(o["label"]));
                    var nth = seen.GetValueOrDefault(key);
                    seen[key] = nth + 1;
                    yield return new DumpOption(m, Text(p["name"]), o, nth);
                }
            }
    }

    /// <summary>The option of a dump that a change names, found the way the companion finds it: the menu by its id, script or
    /// name, then the option by its state, else by label, type and place. Null when it is not one single option.</summary>
    public static DumpOption? Find(IEnumerable<DumpOption> options, JsonObject change, StringComparison words = StringComparison.Ordinal)
    {
        var (id, script, name) = (Text(change["mcm_id"]), Text(change["script"]), Text(change["menu_name"]));
        var page = Text(change["page"]);
        var opt = change["option"] as JsonObject ?? [];
        var (state, label, type) = (Text(opt["state"]), Text(opt["label"]), Text(opt["type"]));
        bool Menu(DumpOption d) => (id.Length > 0 && d.McmId == id)
            || (script.Length > 0 && d.Script.Length > 0 ? d.Script.Equals(script, StringComparison.OrdinalIgnoreCase)
                : name.Length > 0 && d.MenuName.Equals(name, StringComparison.OrdinalIgnoreCase));
        var on = options.Where(d => d.Page.Equals(page, words) && (type.Length == 0 || d.Type == type) && Menu(d)).ToList();
        // two menus of one script: only the id tells them apart
        if (on.Select(d => d.McmId).Distinct().Count() > 1) on = on.Where(d => id.Length > 0 && d.McmId == id).ToList();
        if (state.Length > 0 && on.Where(d => d.State.Equals(state, words)).ToList() is [var one]) return one;
        if (label.Length == 0) return null;
        var same = on.Where(d => d.Label.Equals(label, words)).ToList();
        if (opt["index"] is JsonValue iv && iv.TryGetValue<int>(out var index) &&
            same.Find(d => d.Option["index"] is JsonValue v && v.TryGetValue<int>(out var i) && i == index) is { } at) return at;
        var nth = opt["nth"] is JsonValue nv && nv.TryGetValue<int>(out var n) ? n : 0;
        return nth >= 0 && nth < same.Count ? same[nth] : null;
    }

    /// <summary>Gives every menu change without "choices" the list of the newest dump that has one. Without MCM Bridge a
    /// menu's choices cannot be read (SkyUI hands them to its window and keeps none); the companion checks the list against
    /// what the menu shows before it uses it. Returns how many it filled.</summary>
    public static int FillChoices(JsonArray changes, IEnumerable<JsonObject> dumps)
    {
        var open = changes.OfType<JsonObject>()
            .Where(c => c["choices"] == null && Text((c["option"] as JsonObject)?["type"]) is "" or "menu").ToList();
        var filled = 0;
        foreach (var dump in dumps)
        {
            if (open.Count == 0) break;
            var options = Options(dump).Where(d => d.Type == "menu" && d.Option["menu"]?["items"] is JsonArray { Count: > 0 }).ToList();
            foreach (var c in open.ToList())
            {
                if (Find(options, c) is not { } d) continue;
                c["choices"] = d.Option["menu"]!["items"]!.DeepClone();
                open.Remove(c);
                filled++;
            }
        }
        return filled;
    }

    /// <summary>A change for one option of a dump. The menu's id stays open until it is sent: MCM Bridge and the
    /// companion's own way name a menu differently.</summary>
    public static JsonObject ChangeOf(DumpOption d, JsonNode? value)
    {
        var option = new JsonObject { ["label"] = d.Label, ["type"] = d.Type, ["index"] = d.Option["index"]?.DeepClone() ?? -1, ["nth"] = d.Nth };
        if (d.State.Length > 0) option["state"] = d.State;
        return new JsonObject { ["mcm_id"] = "", ["script"] = d.Script, ["menu_name"] = d.MenuName, ["page"] = d.Page, ["option"] = option, ["value"] = value };
    }

    /// <summary>The same for a sheet's setting (as delivery's live-apply.json names it).</summary>
    public static JsonObject ChangeOf(SettingRow r, JsonNode? value) => new()
    {
        // an MCM Helper row knows its menu by name only
        ["mcm_id"] = "", ["script"] = r.Source == "mcmhelper" ? "" : r.Menu, ["menu_name"] = r.RawMenuName ?? r.MenuName, ["page"] = r.RawPage ?? r.Page ?? "",
        ["option"] = new JsonObject { ["state"] = r.State ?? "", ["label"] = r.RawLabel ?? r.Label, ["type"] = r.Kind, ["nth"] = r.Index },
        ["value"] = value, ["setting"] = r.Id,
    };
}

/// <summary>What the sheets call the menus' raw strings: a dump has "$KEY" where the player reads words.</summary>
public sealed class McmWords
{
    private readonly Dictionary<(string Script, string Raw), string> words = [];
    private readonly IReadOnlyDictionary<string, string>? game;
    private readonly Dictionary<string, string?> anywhere = new(StringComparer.Ordinal);

    /// <param name="game">the translation files of the mod list, when they are at hand (ExtractContext.LoadTranslations)</param>
    public McmWords(IEnumerable<SettingRow> rows, IReadOnlyDictionary<string, string>? game = null)
    {
        this.game = game;
        foreach (var r in rows)
        {
            Add(r.Menu, r.RawLabel, r.Label);
            Add(r.Menu, r.RawPage, r.Page);
            Add(r.Menu, r.RawMenuName, r.MenuName);
            for (var i = 0; i < Math.Min(r.RawChoices?.Count ?? 0, r.Choices?.Count ?? 0); i++) Add(r.Menu, r.RawChoices![i], r.Choices![i]);
        }
    }

    private void Add(string script, string? raw, string? word)
    {
        if (raw is not { Length: > 1 } || raw[0] != '$' || string.IsNullOrEmpty(word) || word[0] == '$') return;
        words.TryAdd((script.ToLowerInvariant(), raw), word);
        // two mods with other words for one key: no word for a third
        if (!anywhere.TryAdd(raw, word) && anywhere[raw] != word) anywhere[raw] = null;
    }

    /// <summary>The words for a raw string; without any, the string itself.</summary>
    public string Of(string script, string raw) => Plain(
        raw.Length == 0 || raw[0] != '$' ? raw
        : words.GetValueOrDefault((script.ToLowerInvariant(), raw)) ?? anywhere.GetValueOrDefault(raw) ?? ExtractContext.Translate(game ?? None, raw));

    private static readonly Dictionary<string, string> None = [];

    /// <summary>A menu's text without the markup its window draws (font colors) and without spaces around it.</summary>
    public static string Plain(string s) => (s.Contains('<') ? Markup.Replace(s, "") : s).Trim();

    private static readonly Regex Markup = new(@"</?(font|b|i|u|p|br|img|textformat)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
