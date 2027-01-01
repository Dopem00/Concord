using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Decide;

namespace Concord.Core.Live;

/// <summary>A key in a mod's menu, as a dump has it. Id names it for 'concord live key' ("script|page|state or
/// label|place"); Setting = its id in the sheets and the hotkey table, when they know it; Raw = the label as the script has
/// it; Code null = no key.</summary>
public sealed record LiveKey(string Id, string? Setting, string Menu, string Page, string Label, string Raw, int? Code, string KeyName,
    bool CanRemove, bool Disabled)
{
    public List<string> Others { get; init; } = [];
}

/// <summary>The one key a command is about, with its change (the value still open).</summary>
public sealed record LiveKeyTarget(string Id, string? Setting, string Menu, string Page, string Label, JsonObject Change)
{
    /// <summary>The change to this key; null = no key (-1).</summary>
    public JsonObject To(int? code)
    {
        var c = Change.DeepClone().AsObject();
        c["value"] = code ?? -1;
        return c;
    }
}

/// <summary>What 'concord live key' finds before it changes anything: the key now (read in the game), the new one, who else
/// uses the new one. Kept in state\live\key-preview.json; --write goes ahead only when none of it changed since. GameUses
/// null = this companion does not say what the game itself does with the key. Problem = why it cannot be changed.</summary>
public sealed record LiveKeyPreview(string Id, string Menu, string Page, string Label, int? From, string FromName, int? To, string ToName,
    List<string> Others, List<string>? GameUses, string Host, string Status, string? Problem, string Made)
{
    /// <summary>What moved between the preview the player read and the one of now, or null.</summary>
    public string? Moved(LiveKeyPreview now) =>
        Id != now.Id || To != now.To || Host != now.Host ? "the preview was made for another change"
        : From != now.From ? $"the key was {FromName} in the preview and is {now.FromName} now"
        : !Others.SequenceEqual(now.Others) || !(GameUses ?? []).SequenceEqual(now.GameUses ?? []) ? $"who else uses {ToName} has changed since the preview"
        : null;
}

/// <summary>The keys in the running game's mod menus: which there are, who shares one, and the change of one (concord live
/// keys / key). Most keys the hotkey table leaves to the game are these.</summary>
public sealed class LiveKeys
{
    private readonly List<SettingRow> rows;
    private readonly List<Binding> bindings;
    private readonly List<(DumpOption At, LiveKey Key)> keys = [];

    /// <param name="settings">the sheets' settings (may be empty)</param>
    /// <param name="table">state\hotkeys.json: keys outside the menus are only there (may be empty)</param>
    public LiveKeys(JsonObject? dump, IEnumerable<SettingRow> settings, IEnumerable<Binding> table)
    {
        var all = settings.ToList();
        rows = all.Where(r => r.Kind == "keymap").ToList();
        bindings = table.ToList();
        if (dump == null) return;
        var options = McmDumps.Options(dump).Where(d => d.Type == "keymap").ToList();
        var row = new Dictionary<DumpOption, SettingRow>(ReferenceEqualityComparer.Instance);
        foreach (var r in rows)
        {
            // the game keeps one spelling per word, so its menu can say "domination" where the script says "Domination"
            var change = McmDumps.ChangeOf(r, null);
            if ((McmDumps.Find(options, change) ?? McmDumps.Find(options, change, StringComparison.OrdinalIgnoreCase) ?? ByWords(options, r)) is { } d) row.TryAdd(d, r);
        }
        var words = new McmWords(all);
        foreach (var d in options)
        {
            var r = row.GetValueOrDefault(d);
            int? code = d.Option["value"] is JsonValue v && v.TryGetValue<int>(out var c) && c > 0 ? c : null;
            var name = d.State.Length > 0 ? $"{d.State}|0" : $"{d.Label}|{d.Nth}";
            keys.Add((d, new LiveKey($"{d.Script}|{d.Page}|{name}", r?.Id, McmWords.Plain(r?.MenuName ?? words.Of(d.Script, d.MenuName)),
                McmWords.Plain(r?.Page ?? words.Of(d.Script, d.Page)), McmWords.Plain(r?.Label ?? words.Of(d.Script, d.Label)), d.Label, code, KeyName(code),
                d.Option["can_unmap"]?.GetValueKind() == JsonValueKind.True, d.Option["disabled"]?.GetValueKind() == JsonValueKind.True)));
        }
    }

    /// <summary>The option of a row that does not name its script and raw page: MCM Helper's menus come from their config
    /// files. The menu by its name, the label in any case (the game keeps one spelling per word), the page when there is
    /// more than one. Null when it is not one single option.</summary>
    private static DumpOption? ByWords(List<DumpOption> options, SettingRow r)
    {
        static bool Same(string a, string? b) => b != null && McmWords.Plain(a).Trim().Equals(McmWords.Plain(b).Trim(), StringComparison.OrdinalIgnoreCase);
        var on = options.Where(d => (Same(d.MenuName, r.RawMenuName) || Same(d.MenuName, r.MenuName) || Same(d.MenuName, r.Menu)) &&
                                    (Same(d.Label, r.RawLabel) || Same(d.Label, r.Label))).ToList();
        if (on.Count > 1) on = on.Where(d => Same(d.Page.TrimStart('$'), (r.RawPage ?? r.Page)?.TrimStart('$'))).ToList();
        return on.Count == 1 ? on[0] : on.Count > 1 ? on.Find(d => d.Nth == r.Index) : null;
    }

    /// <summary>Every key of the dump's menus, each with who else uses it.</summary>
    public List<LiveKey> All => keys.Select(k => k.Key with { Others = k.Key.Code is { } c ? Others(c, k.Key.Id, k.Key.Setting) : [] }).ToList();

    public static string KeyName(int? code) => code is { } c ? Hotkeys.Name(c) : "no key";

    /// <summary>A key by its name as Concord writes it ("F7", "num 8", "mouse 4"); a digit is the key with that digit.</summary>
    public static int? Parse(string name)
    {
        static string Flat(string s) => s.Trim().ToLowerInvariant().Replace(" ", "");
        var n = Flat(name).Replace("control", "ctrl");
        if (n.StartsWith("numpad", StringComparison.Ordinal)) n = "num" + n[6..];
        return Enumerable.Range(1, 281).Where(c => IsKey(c) && Flat(Hotkeys.Name(c)) == n).Select(c => (int?)c).FirstOrDefault();
    }

    private static bool IsKey(int code) => !Hotkeys.Name(code).StartsWith("key ", StringComparison.Ordinal);

    /// <summary>Why no mod should get this key, or null.</summary>
    public static string? Refuse(int code) =>
        code == 1 ? "Esc belongs to Skyrim's own menus. Pick another key."
        : code is < 1 or > 281 || !IsKey(code) ? $"{code.ToString(CultureInfo.InvariantCulture)} is no key code Concord knows. 'concord hotkeys' lists the free keys."
        : null;

    /// <summary>Who uses a key, without the one that is about to change. A menu's key counts as the dump has it (newer than
    /// the sheets); the hotkey table adds what no menu of the dump shows, such as keys in files.</summary>
    public List<string> Others(int code, string id, string? setting)
    {
        var fromMenus = keys.Where(k => k.Key.Code == code && k.Key.Id != id)
            .Select(k => $"{k.Key.Menu} / {(k.Key.Page.Length > 0 ? k.Key.Page + " / " : "")}{k.Key.Label}");
        var inMenus = keys.Select(k => k.Key.Setting).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fromTable = bindings.Where(b => b.Code == code && b.Setting != setting && b.Setting != id && !inMenus.Contains(b.Setting))
            .Select(b => $"{b.Mod}: {b.Label} ({b.Where.Replace("`", "")})");
        return fromMenus.Concat(fromTable).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
    }

    /// <summary>The key the player means: an id of 'live keys', a setting id of the hotkey table, or words of its menu, page
    /// and label ("My Mod / Open"). Found null = Why says what is wrong, with the candidates.</summary>
    public (LiveKeyTarget? Found, string? Why) Resolve(string what)
    {
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        if (keys.Where(k => k.Key.Id.Equals(what, ignoreCase) || what.Equals(k.Key.Setting, ignoreCase)).ToList() is { Count: > 0 } byId)
            return byId.Count == 1 ? (Target(byId[0]), null) : (null, Several(what, byId));
        if (rows.Find(r => r.Id.Equals(what, ignoreCase)) is { } row)
            return row.Source == "mcmhelper"  // its config file does not say what the page is called in the game
                ? (null, keys.Count == 0 ? "no dump to find this key's page in: run 'concord live dump' in the game first"
                    : $"the last dump shows no key '{row.Label}' in the menu {row.MenuName ?? row.Menu}: some keys appear only with a controller, or after another option is on. If it is there now, run 'concord live dump' again")
                : (new LiveKeyTarget(row.Id, row.Id, row.MenuName ?? row.Menu, row.Page ?? "", row.Label, McmDumps.ChangeOf(row, null)), null);
        if (bindings.Find(b => b.Setting.Equals(what, ignoreCase)) is { } other)
            return (null, $"{other.Label} is not in a mod menu: its key is in {other.Where.Replace("`", "")}, and Concord Companion changes only menus");
        if (keys.Count == 0) return (null, $"no key '{what}' in the hotkey table, and no dump to look in: run 'concord live dump' in the game first");
        var parts = what.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return (null, "name the key: its menu and what it does");
        // the last part is the label, whole when one fits whole; the parts before it are in the menu's or the page's name
        bool Place(LiveKey k) => parts.SkipLast(1).All(p => k.Menu.Contains(p, ignoreCase) || k.Page.Contains(p, ignoreCase));
        var hits = keys.Where(k => Place(k.Key) && (k.Key.Label.Equals(parts[^1], ignoreCase) || k.Key.Raw.Equals(parts[^1], ignoreCase))).ToList();
        if (hits.Count == 0) hits = keys.Where(k => Place(k.Key) && k.Key.Label.Contains(parts[^1], ignoreCase)).ToList();
        return hits.Count switch
        {
            1 => (Target(hits[0]), null),
            0 => (null, $"no menu key '{what}' in the newest dump ('concord live keys' lists them)"),
            _ => (null, Several(what, hits)),
        };
    }

    /// <summary>A key of the hotkey table whose file is only a copy of a menu's key: the menu key's setting, as the table
    /// (hotkeys-summary.json) names it. Anything else as it came.</summary>
    public static string MenuKey(JsonObject? summary, string what) =>
        new[] { "all", "more" }.SelectMany(k => summary?[k] as JsonArray ?? []).OfType<JsonObject>()
            .FirstOrDefault(r => what.Equals(r["setting"]?.ToString(), StringComparison.OrdinalIgnoreCase) && r["verdict"]?.ToString() == "helper")
            ?["see"]?.ToString() is { Length: > 0 } see ? see : what;

    private static LiveKeyTarget Target((DumpOption At, LiveKey Key) k) =>
        new(k.Key.Id, k.Key.Setting, k.Key.Menu, k.Key.Page, k.Key.Label, McmDumps.ChangeOf(k.At, null));

    private static string Several(string what, List<(DumpOption At, LiveKey Key)> hits) =>
        $"'{what}' fits {hits.Count} keys; name one of them by its id:\n" +
        string.Join("\n", hits.Take(10).Select(h => $"  \"{h.Key.Id}\"  {h.Key.Menu} / {h.Key.Page} / {h.Key.Label}: {h.Key.KeyName}")) +
        (hits.Count > 10 ? $"\n  ... {hits.Count - 10} more" : "");

    /// <summary>The preview from the companion's dry run of the one change.</summary>
    public LiveKeyPreview Preview(LiveKeyTarget t, int? to, JsonObject? dryRun, string host, DateTime now)
    {
        var c = (dryRun?["changes"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
        var status = McmDumps.Text(c?["status"]);
        int? before = c?["before"] is JsonValue b && b.TryGetValue<int>(out var n) && n > 0 ? n : null;
        var detail = McmDumps.Text(c?["detail"]);
        const string changed = "Run 'concord live dump' and try again";
        var problem = status switch
        {
            "would_set" when c!["fallback"] != null => $"the menu has changed: this key was found only by its label. {changed}",
            "would_set" or "unchanged" => null,
            "not_found" => $"the menu has no such key on that page now. {changed}",
            "disabled" => "the menu has this key greyed out",
            "" => McmDumps.Text(dryRun?["error"]) is { Length: > 0 } e ? e : "the companion gave no answer for this key",
            _ => detail.Length > 0 ? detail : status,
        };
        // a companion that says which host ran the job also lists the game's own controls, when there are any; null = the
        // game did not answer it
        var unknown = dryRun?["host"] == null || c?.ContainsKey("game_uses") == true;
        var uses = c?["game_uses"] is JsonArray g ? g.Select(McmDumps.Text).ToList() : unknown ? null : new List<string>();
        return new LiveKeyPreview(t.Id, t.Menu, t.Page, t.Label, before, KeyName(before), to, KeyName(to),
            to is { } code ? Others(code, t.Id, t.Setting) : [], uses, host, status, problem,
            now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
    }
}
