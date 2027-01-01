using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Live;

/// <summary>Two 'concord live dump' results compared, option by option (concord live diff OLD NEW): what a mod update,
/// another save or an evening in the menus changed, and the changes that bring NEW back to OLD's values as an apply
/// file. No game needed: both dumps are files.</summary>
public sealed class McmDiff
{
    /// <summary>One line per setting whose value differs: menu / page / option: old -> new.</summary>
    public List<string> Changed { get; } = [];
    /// <summary>The same for text options: mostly status lines (a clock, the aimed actor), some are choices that only a
    /// click steps through. Apart, or they bury the settings.</summary>
    public List<string> ChangedText { get; } = [];
    /// <summary>Menus, pages and options that only one of the two dumps has.</summary>
    public List<string> OnlyOld { get; } = [];
    public List<string> OnlyNew { get; } = [];
    /// <summary>What the comparison cannot answer: a dump that ended early, a menu one of them did not read whole, an
    /// option with a value in one only.</summary>
    public List<string> NotCompared { get; } = [];
    /// <summary>Differences the apply file leaves out, each with the reason.</summary>
    public List<string> NotApplicable { get; } = [];
    /// <summary>The changes that set NEW's options to OLD's values (the companion's change format, identified from NEW).</summary>
    public JsonArray Apply { get; } = [];
    /// <summary>Options found in both dumps with a value in both.</summary>
    public int Compared { get; private set; }

    /// <summary>The option types with a value; the companion's "unknown" is SkyUI's empty slots and headers.</summary>
    private static readonly string[] WithValue = ["toggle", "slider", "menu", "color", "input", "keymap", "text"];

    public static McmDiff Between(JsonObject old, JsonObject now)
    {
        if (old["mods"] is not JsonArray || now["mods"] is not JsonArray || old["action"]?.ToString() is "status" or "apply" || now["action"]?.ToString() is "status" or "apply")
            throw new InvalidDataException("not a dump: diff takes two results of 'concord live dump' (state\\live\\<id>.json)");
        var d = new McmDiff();
        // MCM Bridge and the companion's own way name one menu differently: across the two its script says which it is
        var byScript = ByOwn(old) != ByOwn(now);
        var before = Menus(old, byScript, "OLD", d);
        var after = Menus(now, byScript, "NEW", d);
        // a dump that ended early says nothing about the menus it did not reach
        var oldEnded = Ended(old, "OLD", d);
        var newEnded = Ended(now, "NEW", d);
        foreach (var (id, was) in before)
        {
            if (after.TryGetValue(id, out var isNow)) d.Menu(Text(isNow["mcm_id"])!, was, isNow);
            else if (!newEnded) d.OnlyOld.Add(Name(was));
        }
        if (!oldEnded) d.OnlyNew.AddRange(after.Where(m => !before.ContainsKey(m.Key)).Select(m => Name(m.Value)));
        return d;
    }

    private static bool Ended(JsonObject dump, string which, McmDiff d)
    {
        if ((Text(dump["stopped"]) ?? Text(dump["error"])) is not { } why) return false;
        d.NotCompared.Add($"{which} is not a whole dump ({why}): the menus it lacks are not listed");
        return true;
    }

    private static bool ByOwn(JsonObject dump) => Text(dump["host"]) == "own";

    private static Dictionary<string, JsonObject> Menus(JsonObject dump, bool byScript, string which, McmDiff d)
    {
        var menus = new Dictionary<string, JsonObject>(byScript ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var m in ((JsonArray)dump["mods"]!).OfType<JsonObject>())
        {
            if (Text(m["mcm_id"]) is not { Length: > 0 } id) continue;
            if (!byScript) { menus.TryAdd(id, m); continue; }
            if (Text(m["script"]) is not { Length: > 0 } script) d.NotCompared.Add($"{Name(m)}: {which} does not say its script");
            else if (!menus.TryAdd(script, m)) d.NotCompared.Add($"{Name(m)}: {which} has two menus with the script {script}");
        }
        return menus;
    }

    private void Menu(string id, JsonObject was, JsonObject now)
    {
        var name = Text(now["name"]) ?? id;
        // what a menu that was not read whole lacks may well be there
        bool Whole(JsonObject menu, string which)
        {
            if (Text(menu["status"]) is null or "ok") return true;
            NotCompared.Add($"{name}: {which} did not read it whole ({Text(menu["status"])}): what it lacks is not listed");
            return false;
        }
        var oldWhole = Whole(was, "OLD");
        var newWhole = Whole(now, "NEW");
        var oldPages = Pages(was);
        var newPages = Pages(now);
        foreach (var page in oldPages.Keys.Union(newPages.Keys))
        {
            var a = oldPages.GetValueOrDefault(page) ?? [];
            var b = newPages.GetValueOrDefault(page) ?? [];
            if (a.Count == 0 || b.Count == 0)
            {
                if (a.Count > 0 && newWhole) OnlyOld.Add($"{name} / {PageName(page)}: the whole page ({a.Count} options)");
                if (b.Count > 0 && oldWhole) OnlyNew.Add($"{name} / {PageName(page)}: the whole page ({b.Count} options)");
                continue;
            }
            var olds = Keyed(a, b);
            var news = Keyed(b, a);
            foreach (var (key, o) in olds)
                if (news.TryGetValue(key, out var n)) Compare(now, name, page, o, n);
                else if (newWhole) OnlyOld.Add($"{name} / {PageName(page)} / {Label(o.Option)}");
            if (oldWhole)
                OnlyNew.AddRange(news.Where(n => !olds.ContainsKey(n.Key)).Select(n => $"{name} / {PageName(page)} / {Label(n.Value.Option)}"));
        }
    }

    private static Dictionary<string, List<JsonObject>> Pages(JsonObject menu)
    {
        var pages = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        foreach (var p in (menu["pages"] as JsonArray ?? []).OfType<JsonObject>())
            pages.TryAdd(Text(p["name"]) ?? "", (p["options"] as JsonArray ?? []).OfType<JsonObject>().Where(o => WithValue.Contains(Text(o["type"]))).ToList());
        return pages;
    }

    /// <summary>An option with what names it on its page: its state when no other option of its type has it, and its
    /// place among the options of the same label and type.</summary>
    private readonly record struct Slot(JsonObject Option, string State, int Nth);

    /// <summary>A page's options by what names them in both dumps: the state when it is single on both pages, else label,
    /// type and place. An option with neither state nor label is left out: an index names a slot, not an option.</summary>
    private static Dictionary<(string By, string Type, string Text, int Nth), Slot> Keyed(List<JsonObject> options, List<JsonObject> other)
    {
        static bool Single(List<JsonObject> on, string type, string state) => on.Count(o => Text(o["state"]) == state && Text(o["type"]) == type) == 1;
        var keyed = new Dictionary<(string, string, string, int), Slot>();
        var seen = new Dictionary<(string, string), int>();
        foreach (var o in options)
        {
            var type = Text(o["type"])!;
            var label = Text(o["label"]) ?? "";
            var state = Text(o["state"]) ?? "";
            var nth = seen.GetValueOrDefault((type, label));
            seen[(type, label)] = nth + 1;
            if (state.Length > 0 && !Single(options, type, state)) state = "";
            var slot = new Slot(o, state, nth);
            if (state.Length > 0 && Single(other, type, state)) keyed[("state", type, state, 0)] = slot;
            else if (label.Length > 0) keyed[("label", type, label, nth)] = slot;
        }
        return keyed;
    }

    private void Compare(JsonObject menu, string name, string page, Slot was, Slot now)
    {
        var type = Text(now.Option["type"])!;
        var where = $"{name} / {PageName(page)} / {Label(now.Option)}";
        var (a, b) = (was.Option["value"], now.Option["value"]);
        if (a == null || b == null)
        {
            // neither has one: a disabled menu, whose dialog does not open
            if (a != null || b != null) NotCompared.Add($"{where}: no value in {(a == null ? "OLD" : "NEW")}");
            return;
        }
        if (new[] { Text(a), Text(b) }.Any(v => v is { Length: > 0 } && Extract.Secrets.Is(Label(now.Option), v)))
        { NotCompared.Add($"{where}: a password or a key"); return; }
        Compared++;
        var (oldItems, newItems) = (Items(was.Option), Items(now.Option));
        if (Same(type, a, b, oldItems, newItems)) return;
        (type == "text" ? ChangedText : Changed).Add($"{where}: {Show(type, a, oldItems)} -> {Show(type, b, newItems)}");
        if (type == "text") return;
        var (value, no) = ToSet(type, a, now.Option, oldItems, newItems);
        if (value == null) { NotApplicable.Add($"{where}: {no}"); return; }
        var option = new JsonObject { ["label"] = Text(now.Option["label"]) ?? "", ["type"] = type, ["index"] = (int)(Number(now.Option["index"]) ?? -1), ["nth"] = now.Nth };
        if (now.State.Length > 0) option["state"] = now.State;
        var change = new JsonObject { ["mcm_id"] = Text(menu["mcm_id"]) };
        if (Text(menu["script"]) is { Length: > 0 } script) change["script"] = script;  // names the menu when it is applied the other way
        change["menu_name"] = name;
        change["page"] = page;
        change["option"] = option;
        change["value"] = value;
        Apply.Add(change);
    }

    /// <summary>A menu's index stands for its item: an update that puts an item in front moves every index, so two
    /// different item lists are compared by the chosen item's text. Numbers: Papyrus floats, equal within rounding.</summary>
    private static bool Same(string type, JsonNode a, JsonNode b, List<string>? oldItems, List<string>? newItems)
    {
        if (type == "menu" && Moved(oldItems, newItems) && Item(a, oldItems) is { } was && Item(b, newItems) is { } now) return was == now;
        if (Number(a) is { } x && Number(b) is { } y) return Math.Abs(x - y) <= Rounding(x);
        return JsonNode.DeepEquals(a, b);
    }

    /// <summary>OLD's value as NEW's option takes it, or why it cannot be set.</summary>
    private static (JsonNode? Value, string? No) ToSet(string type, JsonNode a, JsonObject now, List<string>? oldItems, List<string>? newItems)
    {
        if (now["disabled"]?.GetValueKind() == JsonValueKind.True) return (null, "the option is disabled in NEW");
        if (type == "keymap" && Number(a) is < 0 && now["can_unmap"]?.GetValueKind() != JsonValueKind.True) return (null, "OLD has no key here: remove the key by hand");
        if (type == "slider" && now["slider"] is JsonObject range && Number(range["min"]) is { } min && Number(range["max"]) is { } max &&
            Number(a) is { } v && (v < min - Rounding(v) || v > max + Rounding(v)))
            return (null, $"OLD's value {a.ToJsonString()} is outside NEW's range {range["min"]!.ToJsonString()} to {range["max"]!.ToJsonString()}");
        if (type != "menu" || !Moved(oldItems, newItems)) return (a.DeepClone(), null);
        if (Item(a, oldItems) is not { Length: > 0 } text) return (null, "OLD's choice has no text to find in NEW");
        var hits = newItems!.Count(i => i == text);
        return hits == 1 ? (newItems!.IndexOf(text), null)
            : (null, hits == 0 ? $"NEW has no choice \"{text}\"" : $"NEW has {hits} choices \"{text}\"");
    }

    private static double Rounding(double v) => 1e-4 * Math.Max(1, Math.Abs(v));

    private static bool Moved(List<string>? oldItems, List<string>? newItems) =>
        oldItems != null && newItems != null && !oldItems.SequenceEqual(newItems);

    private static List<string>? Items(JsonObject option) =>
        (option["menu"] as JsonObject)?["items"] is JsonArray items ? items.Select(i => Text(i) ?? "").ToList() : null;

    private static string? Item(JsonNode value, List<string>? items) =>
        items != null && Number(value) is { } i && i >= 0 && i < items.Count ? items[(int)i] : null;

    private static string Show(string type, JsonNode value, List<string>? items) =>
        type == "menu" && Item(value, items) is { Length: > 0 } item ? $"\"{item}\""
        : type == "color" && Number(value) is { } c && c >= 0 ? $"0x{(long)c:X6}"
        : Text(value) is { } text ? $"\"{text}\""
        : value.ToJsonString();

    private static string Name(JsonObject menu) => $"{Text(menu["name"])} ({Text(menu["mcm_id"])})";
    private static string PageName(string page) => page.Length > 0 ? page : "(title page)";
    private static string Label(JsonObject o) => Text(o["label"]) is { Length: > 0 } l ? l : Text(o["state"]) ?? "?";
    private static string? Text(JsonNode? n) => n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : null;
    private static double? Number(JsonNode? n) =>
        n?.GetValueKind() == JsonValueKind.Number && double.TryParse(n.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
}
