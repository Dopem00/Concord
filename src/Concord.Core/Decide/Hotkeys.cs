using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Decide;

/// <summary>One key binding. Code is an SKSE input code - DirectInput scan code 1-255, mouse 256-265, gamepad 266-281 (what
/// Skyrim, SKSE and SkyUI use). Bindings stored in another code system are converted and the original is kept:
/// Windows virtual-key codes (SkyrimNet's native hotkeys) and plain mouse-button numbers (documented in the file).
/// Links = the key sources the setting names (what its MCM handler writes, its config / MCM Helper key) - the way to the
/// mod's OnKeyDown handler; CodeContext / CodeWhy = where that handler proves the key is live (KeyHandlers; CodeContext
/// null with a CodeWhy = read, not provable).</summary>
public sealed record Binding(int Code, string KeyName, string Mod, string Setting, string Label, string Where, string System,
    int? OriginalCode, bool UserSet, string? Help, string? Family, List<string>? Links = null, string? CodeContext = null,
    string? CodeWhy = null);

/// <summary>The hotkey table (rule B13): every bound key of the list, and the keys bound by more than one mod.
/// Two bindings of one key are a CLASH CANDIDATE: a clash only when both are live in the same context (always / in a
/// scene / in a menu / in dialogue). The mod's OnKeyDown handler proves the context where it can (KeyHandlers, G3); a
/// candidate whose every binding has a proven context is settled, Claude judges the rest with the help text.</summary>
public static partial class Hotkeys
{
    // a config key that names a key binding: "...key" (not "keys" = lock keys, "keyboard", "keyword"...), hotkey, keycode,
    // keybind, shortcut
    private static readonly Regex BindingName = new(@"hot_?key|key_?code|key_?bind|key_?map|shortcut|key(?!s|board|word|frame|ring|stone|hole|chain)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // names that contain "key" but hold a count, a chance, a flag or an item rule (checked against this list)
    private static readonly Regex NotBinding = new(
        @"monkey|turkey|donkey|jockey|whiskey|hockey|perpg|perpage|count|chance|weight|slider|difficult|need|destroy|" +
        @"value|mult|amount|cost|price|percent|time|duration|delay|cooldown|level|speed",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // a help text that lists modifier choices ("1 - Left Shift") marks a modifier selector, not a key code
    private static readonly Regex ModifierList = new(@"\b\d+\s*[-=:]\s*(left|right|l|r)\s*(shift|ctrl|control|alt|win)", RegexOptions.IgnoreCase);
    private static readonly Regex MouseHelp = new(@"mouse\s+button", RegexOptions.IgnoreCase);

    public static List<Binding> Collect(IEnumerable<SheetFile> sheets)
    {
        var list = new List<Binding>();
        foreach (var s in sheets)
            foreach (var r in s.Settings)
            {
                var value = r.User ?? r.Live ?? r.Default;
                if (value == null) continue;
                if (r.Kind == "keymap")
                {
                    if (SettingDecisions.Num(value) is not { } d || d <= 0 || d > 281) continue;
                    var c = (int)d;
                    list.Add(new Binding(c, Name(c), s.Mod, r.Id, r.Label, $"MCM {r.MenuName ?? r.Menu} > {r.Page ?? "?"}", "SKSE", null,
                        r.User != null, r.Help, s.Mod, [.. r.Writes ?? [], .. r.Key is { } mk ? new[] { mk } : []]));
                    continue;
                }
                if (r.Source != "config" || r.Key == null || r.File == null) continue;
                var leaf = r.Key.Contains('.') ? r.Key[(r.Key.LastIndexOf('.') + 1)..] : r.Key;
                if (!BindingName.IsMatch(leaf) || NotBinding.IsMatch(leaf)) continue;
                // StorageUtil / JsonUtil keep the value type in the key ("float.x"); key codes are ints
                if (r.Key.StartsWith("float.", StringComparison.OrdinalIgnoreCase) || r.Key.StartsWith("string.", StringComparison.OrdinalIgnoreCase)) continue;
                // the author's own note on this key (a "(group note)" may be about a neighbour)
                var help = r.Help is { } h0 && !h0.StartsWith(Concord.Core.Extract.ConfigExtractor.GroupNote) ? h0 : null;
                // a modifier selector ("ComboKey: 1 - Left Shift, 2 - Right Shift ...") holds a choice, not a key code
                if (help != null && ModifierList.IsMatch(help) && Regex.IsMatch(leaf, "combo|modifier|^i?mod", RegexOptions.IgnoreCase)) continue;
                if (ParseCode(value) is not { } code || code <= 0) continue;
                var family = "dir:" + Path.GetDirectoryName(r.File)!.Replace('\\', '/').ToLowerInvariant();
                if (help != null && MouseHelp.IsMatch(help))
                {
                    // "Mouse button used to ... [Default: 1 (Right mouse button)]": button numbers, 0 = left
                    if (code > 9) continue;
                    list.Add(new Binding(256 + code, Name(256 + code), s.Mod, r.Id, r.Key, $"`{r.File}`", "mouse button", code, r.User != null, r.Help, family, [r.Key]));
                    continue;
                }
                // "0 - untouched; 1 - blocked; 2 - ...": a list of choices, not a key
                if (code <= 9 && help != null && ChoiceList.IsMatch(help)) continue;
                // a value of 1 in a key-named setting is a flag far more often than a binding to Esc (which Skyrim reserves)
                if (code == 1 || code > 281) continue;
                list.Add(new Binding(code, Name(code), s.Mod, r.Id, r.Key, $"`{r.File}`", "SKSE", null, r.User != null, r.Help, family, [r.Key]));
            }
        return list;
    }

    private static readonly Regex ChoiceList = new(@"\b0\s*[-=:]\s*[a-z].*\b1\s*[-=:]\s*[a-z]", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>SkyrimNet's native hotkeys (config\Hotkey.yaml): every key is a binding stored as a Windows virtual-key code
    /// (its dashboard's VK_CODES table, polled with GetAsyncKeyState by its HotkeyManager); -1 or 0 = unset. They are live
    /// only while SkyrimNet's MCM option "Use In-Game Hotkeys" is off (native mode, its default).</summary>
    public static List<Binding> FromSkyrimNetHotkeys(string yamlText, string file, string mod)
    {
        var list = new List<Binding>();
        foreach (var k in Concord.Core.Extract.ConfigExtractor.Keys(".yaml", yamlText))
        {
            if (!int.TryParse(k.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var vk) || vk <= 0) continue;
            if (!VkToSkse.TryGetValue(vk, out var code)) continue;
            list.Add(new Binding(code, Name(code), mod, $"skyrimnet:{file}#{k.Key}", k.Key, $"`{file}` (native)", "VK", vk, false, k.Help,
                "dir:skse/plugins/skyrimnet"));
        }
        return list;
    }

    /// <summary>A key code from a config value: decimal or 0x hex.</summary>
    public static int? ParseCode(string value)
    {
        var v = value.Trim().Trim('"');
        if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(v[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? h : null;
        if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d == Math.Floor(d) ? (int)d : null;
    }

    /// <summary>Keys bound by two or more different mods. Bindings of one mod, or of one config folder (profiles of the same
    /// mod shipped by different MO2 mods: SLAC profile0 / SLACS Plus profile1), are one family and never clash.</summary>
    public static List<IGrouping<int, Binding>> Clashes(List<Binding> all) =>
        WithoutSlots(all).GroupBy(b => b.Code).Where(g => Families(g.ToList()) > 1).OrderBy(g => g.Key).ToList();

    /// <summary>The bindings without a mod's numbered setting files: "XSettings1.json", "XSettings2.json" beside
    /// "DefaultXSettings.json" are places its menu saves to and loads from: with the same key in them they are copies of
    /// one key. The default file stands for it. A saved file with another key stays, it may be the one in use. Numbered files without a default beside them may be keys in use.</summary>
    private static List<Binding> WithoutSlots(List<Binding> all)
    {
        static (string Head, string Name, string Key)? File(Binding b) => ConfigFile.Match(b.Setting) is { Success: true } m
            ? ($"{b.Mod}|{m.Groups[1].Value}".ToLowerInvariant(), m.Groups[2].Value.ToLowerInvariant(), m.Groups[3].Value.ToLowerInvariant()) : null;
        var defaults = all.Select(b => (b.Code, File: File(b))).Where(x => x.File?.Name.Contains("default") == true)
            .Select(x => (x.File!.Value.Head, x.File.Value.Name.Replace("default", "").Trim('_', '-', ' '), x.File.Value.Key, x.Code)).ToHashSet();
        return defaults.Count == 0 ? all : all.Where(b => File(b) is not var (head, name, key) || !char.IsAsciiDigit(name[^1]) ||
            !defaults.Contains((head, name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd('_', '-', ' '), key, b.Code))).ToList();
    }

    private static readonly Regex ConfigFile = new(@"^config:(.*/)?([^/#]+)\.[^./#]+#(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static int Families(List<Binding> group)
    {
        var parent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Find(string x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        void Union(string a, string b)
        {
            parent.TryAdd(a, a); parent.TryAdd(b, b);
            var (ra, rb) = (Find(a), Find(b));
            if (!ra.Equals(rb, StringComparison.OrdinalIgnoreCase)) parent[ra] = rb;
        }
        foreach (var b in group) Union("mod:" + b.Mod, b.Family ?? "mod:" + b.Mod);
        return group.Select(b => Find("mod:" + b.Mod)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    /// <summary>The bindings of every clash candidate with the context their mod's key handlers prove (KeyHandlers.For);
    /// scriptsOf = a mod's scripts that handle keys, read once per mod.</summary>
    public static List<Binding> WithCode(List<Binding> all, Func<string, IReadOnlyList<(string Script, Dictionary<string, KeyContext> Keys)>> scriptsOf)
    {
        var inClash = Clashes(all).SelectMany(g => g).ToHashSet();
        var byMod = new Dictionary<string, IReadOnlyList<(string, Dictionary<string, KeyContext>)>>(StringComparer.OrdinalIgnoreCase);
        return all.Select(b =>
        {
            if (!inClash.Contains(b) || b.System == "VK") return b;
            if (!byMod.TryGetValue(b.Mod, out var scripts)) byMod[b.Mod] = scripts = scriptsOf(b.Mod);
            return KeyHandlers.For(b, scripts) is { } k ? b with { CodeContext = k.Context, CodeWhy = k.Why } : b;
        }).ToList();
    }

    /// <summary>A clash candidate code settles: every binding's context is proven by its script.</summary>
    public static bool Settled(IEnumerable<Binding> group) => group.All(b => b.CodeContext != null);

    /// <summary>Whether no two mods meet on this key: each two are live in different contexts, or both only hold it together
    /// with another key ("modifier": Shift + X and Shift + Y are two hotkeys, unless both name the same X). A key that is live
    /// always meets every other, and the free camera is used in scenes.</summary>
    public static bool Apart(IEnumerable<Binding> group)
    {
        var l = group.Select(b => (b.Mod, Context: Context(b), With: HeldWith(b))).ToList();
        return !l.Any(a => l.Any(b => !a.Mod.Equals(b.Mod, StringComparison.OrdinalIgnoreCase) &&
            (a.Context == "always" || b.Context == "always" || a.Context == "scene" && b.Context == "camera" ||
             a.Context == b.Context && (a.Context != "modifier" || a.With.Intersect(b.With).Any()))));
    }

    public static string Render(List<Binding> all, IEnumerable<int>? taken = null)
    {
        var sb = new StringBuilder();
        var clashes = Clashes(all);
        var settled = clashes.Count(g => Settled(g));
        sb.AppendLine($"# Hotkey table - {all.Count} bindings, {all.Select(b => b.Code).Distinct().Count()} keys, {clashes.Count} keys bound by more than one mod ({clashes.Count(g => !Apart(g))} may clash, {clashes.Count(g => Apart(g))} probably not, {settled} settled by the scripts)");
        sb.AppendLine(InShort(clashes)).AppendLine();
        sb.AppendLine("## Clash candidates");
        foreach (var g in clashes)
        {
            var contexts = g.Select(Context).Distinct().ToList();
            var apart = Apart(g);
            var verdict = Settled(g)
                ? apart ? $" - SETTLED, contexts differ ({string.Join(" / ", contexts)}): no clash" : " - SETTLED: a clash (the same context)"
                : apart ? $" - {(contexts is ["modifier"] ? "each only holds it together with another key" : $"contexts differ ({string.Join(" / ", contexts)})")}: probably no clash" : "";
            sb.AppendLine($"### {g.First().KeyName} ({g.Key}){verdict}");
            foreach (var b in g)
            {
                sb.AppendLine($"- {b.Mod}: {b.Label} - {b.Where}{Stored(b)}{(b.UserSet ? " (set by the user)" : "")} [{Context(b)}, {(b.CodeContext != null ? "code" : "words")}] `{b.Setting}`");
                if (b.CodeWhy != null) sb.AppendLine($"  - script: {b.CodeWhy}");
                if (FirstLine(b.Help) is { } h) sb.AppendLine($"  - help: {h}");
            }
        }
        sb.AppendLine().AppendLine("## Free keys (common ones nobody binds)");
        var used = all.Select(b => b.Code).Concat(taken ?? []).ToHashSet();
        sb.AppendLine(string.Join(", ", Common.Where(c => !used.Contains(c)).Select(c => $"{Name(c)} ({c})")));
        sb.AppendLine().AppendLine("## How to read this");
        sb.AppendLine("Codes are SKSE input codes (DirectInput scan codes, mouse 256+, gamepad 266+). Converted bindings show their stored value:");
        sb.AppendLine("[VK n] = Windows virtual-key code (SkyrimNet native hotkeys - live only while its MCM \"Use In-Game Hotkeys\" is off),");
        sb.AppendLine("[mouse button n] = a button number the file documents. A clash candidate is a clash only when both bindings are live");
        sb.AppendLine("in the same context (always / in a scene / in a menu / in dialogue / with the free camera; modifier = only held together");
        sb.AppendLine("with another key, so two of them do not clash). [context, code] = proven by the mod's OnKeyDown");
        sb.AppendLine("handler (\"script:\" says how); a candidate whose every binding has one is SETTLED. Judge only the others, with the");
        sb.AppendLine("help lines ([context, words] = read from the label and help).");
        sb.AppendLine().AppendLine("## Every binding");
        foreach (var b in all.OrderBy(b => b.Code).ThenBy(b => b.Mod))
            sb.AppendLine($"- {b.KeyName,-12} {b.Code,3}  {b.Mod}: {b.Label}{Stored(b)}");
        return sb.ToString();
    }

    private const int ShownInShort = 5;

    /// <summary>The clashes in one line, the likely ones first: a short answer shows only the start (McpServer.Shape).</summary>
    private static string InShort(List<IGrouping<int, Binding>> clashes)
    {
        if (clashes.Count == 0) return "No key has more than one mod.";
        var n = clashes.Count == 1 ? "1 key has more than one mod" : $"{clashes.Count} keys have more than one mod";
        // a scripts' proof that they are never live together is no clash; words alone only make it less likely
        var open = clashes.Select(g => (Keys: g, Apart: Apart(g))).Where(x => !(x.Apart && Settled(x.Keys))).OrderBy(x => x.Apart).ToList();
        if (open.Count == 0) return $"No clash: {n}, but they never work at the same time.";
        return $"{n}. " + string.Join("; ", open.Take(ShownInShort).Select(x => $"{x.Keys.First().KeyName} ({x.Keys.Key}): {string.Join(", ", x.Keys.Select(b => $"{b.Mod} \"{b.Label}\""))}")) +
            (open.Count > ShownInShort ? $"; and {open.Count - ShownInShort} more" : "") + ". They clash only when they work at the same time.";
    }

    /// <summary>The Hotkeys card's data (state\hotkeys-summary.json, beside hotkeys.json): each clash candidate with its
    /// verdict, the same words Render prints - clash (settled, the same context) | no-clash (settled, contexts differ) |
    /// probably-no-clash (contexts differ by their words) | judge (the same context by their words: a person decides) - and
    /// the common keys nobody binds. With rows (HotkeyHomes) it also lists every binding with where it lives and whether
    /// Concord can change it.</summary>
    public static System.Text.Json.Nodes.JsonObject Summary(List<Binding> all, IReadOnlyList<HotkeyRow>? rows = null, HotkeyChanges? changes = null, IReadOnlyList<HotkeyRow>? more = null)
    {
        var clashes = Clashes(all);
        var list = new System.Text.Json.Nodes.JsonArray();
        foreach (var g in clashes)
        {
            var contexts = g.Select(Context).ToList();
            var apart = Apart(g);
            var settled = Settled(g);
            list.Add(new System.Text.Json.Nodes.JsonObject
            {
                ["code"] = g.Key, ["key_name"] = g.First().KeyName, ["settled"] = settled,
                ["verdict"] = settled ? apart ? "no-clash" : "clash" : apart ? "probably-no-clash" : "judge",
                ["contexts"] = new System.Text.Json.Nodes.JsonArray(contexts.Select(c => (System.Text.Json.Nodes.JsonNode)c!).ToArray()),
                ["bindings"] = new System.Text.Json.Nodes.JsonArray(g.Select(b => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                {
                    ["mod"] = b.Mod, ["label"] = b.Label, ["where"] = b.Where, ["setting"] = b.Setting, ["user_set"] = b.UserSet,
                    ["context"] = Context(b), ["proven"] = b.CodeContext != null, ["why"] = b.CodeWhy, ["help"] = FirstLine(b.Help),
                    ["stored"] = b.OriginalCode is { } o ? $"{b.System} {o}" : null,
                }).ToArray()),
            });
        }
        var used = all.Select(b => b.Code).ToHashSet();
        var others = (more ?? []).Where(r => r.Home.Kind != HotkeyHomes.GameKind).ToList();
        // the game's own control map, where Concord could read it: what this list really has on a key
        var game = (more ?? []).Except(others).GroupBy(r => r.B.Code).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(r => r.B.Label)));
        var taken = (rows ?? []).Concat(others.Where(r => r.B.Code > 0 || r.Pending != null)).Select(r => r.Pending ?? r.B.Code).Concat(used).ToHashSet();
        var o = new System.Text.Json.Nodes.JsonObject
        {
            ["format"] = "concord-hotkeys-summary/1",
            ["bindings"] = all.Count, ["keys"] = used.Count, ["clash_candidates"] = clashes.Count,
            ["settled"] = clashes.Count(g => Settled(g)),
            ["clashes"] = list,
            ["free_keys"] = new System.Text.Json.Nodes.JsonArray(Common.Where(c => !taken.Contains(c))
                .Select(c => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["code"] = c, ["name"] = Name(c), ["game"] = GameUse(c) ?? game.GetValueOrDefault(c) }).ToArray()),
        };
        if (rows == null) return o;
        static System.Text.Json.Nodes.JsonNode? List(IEnumerable<HotkeyRow> l) => System.Text.Json.JsonSerializer.SerializeToNode(l.OrderBy(r => r.B.Mod, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.B.Label, StringComparer.OrdinalIgnoreCase).Select(r => new
        {
            mod = r.B.Mod, label = r.B.Label, where = r.B.Where, setting = r.B.Setting, code = r.B.Code > 0 ? r.B.Code : (int?)null, key_name = r.B.KeyName, kind = r.Home.Kind, file = r.Home.File, key = r.Home.Key,
            can_change = r.Home.CanChange, why = r.Home.Why, how = r.Home.How, blocked = r.Blocked, pending = r.Pending is { } p ? Name(p) : null, codes = r.Home.Codes, mouse_and_pad = r.Home.MouseAndPad,
            verdict = r.Verdict?.Id, verdict_name = r.Verdict?.Name, verdict_why = r.Verdict?.Reason, verdict_do = r.Verdict?.Do, verdict_when = r.Verdict?.When, see = r.Verdict?.See,
        }));
        o["all"] = List(rows);
        // keys beside the bindings: no number now, a number Concord cannot read, a key a script registers itself, the game's controls
        o["more"] = List(more ?? []);
        o["verdicts"] = System.Text.Json.JsonSerializer.SerializeToNode(HotkeyVerdict.All.Select(v => new
            { id = v, name = HotkeyVerdict.NameOf(v), bindings = rows.Count(r => r.Verdict?.Id == v), more = others.Count(r => r.Verdict?.Id == v) }));
        o["not_known"] = others.Count(r => r.B.Code <= 0 && r.B.KeyName == HotkeyHomes.NotKnown);
        o["mod"] = System.Text.Json.JsonSerializer.SerializeToNode(new { name = HotkeyChanges.ModName, there = changes != null && Directory.Exists(changes.ModDir), on = changes?.ModOn ?? false, changes = changes?.All().Count(c => c.Outcome == null) ?? 0 });
        o["stale"] = System.Text.Json.JsonSerializer.SerializeToNode((changes?.Stale() ?? []).Select(x => new { file = x.File, mod = x.Mod, keys = x.Keys, can_reapply = x.CanReapply, why = x.Why }));
        return o;
    }

    // where a key is live, read from its label, page and help: a scene-only key may share a key with a menu-only one
    private static readonly Regex SceneWords = new(@"\b(during (an? |the )?(scene|animation|sex|struggle)|in (an? |the )?(scene|animation)|struggl\w*|escape attempt|while (being )?(bound|tied|restrained)|resist(ing)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MenuWords = new(@"\b(in (the )?(menu|mcm|inventory|crafting|barter|container)|while (a |the )?menu|menu (is )?open|in menus?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DialogueWords = new(@"\b(in (the )?dialogue|during (a |the )?(conversation|dialogue)|while talking)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex CameraWords = new(@"\b(when|while|in|with) (the )?free ?cam(era)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // SkyUI's own controls work inside the inventory, magic and favourites menus only (its favourites group hotkeys, F1 to F8,
    // work in the game and are not among them)
    private static readonly Regex SkyUiMenuKey = new(@"^mcmhelper:sky ?ui(_se)?\|i(SearchKey|SwitchTab(Key|Button)|EquipModeKey|(Previous|Next)ColumnButton|SortOrderButton|Favorite(GroupAdd|GroupUse|SetIcon|EquipState|ToggleFocus)Key):Controls$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // a key that does nothing by itself: the label of a Shift, Ctrl, Alt or gamepad button calls it a modifier, or the help
    // says it is held for another key or a click ("while sprinting" names no other key: that one acts by itself)
    private static readonly Regex ModifierLabel = new(@"\bmodifier\b|\bheld with$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ModifierHelp = new(@"^\W*((the )?(key|button) to hold|hold this (key|button)) (with|before|while) (?<before>(\w+[ -]){0,3}?)(?<how>press|click|scroll|tapp?|equipp?|(hot)?key|button)(s|ing)?\b(?<after>( \w+){0,3})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static bool IsModifier(Binding b) => b.Code is 29 or 42 or 54 or 56 or 157 or 184 or >= 266 && (ModifierLabel.IsMatch(b.Label) || ModifierHelp.IsMatch(b.Help ?? ""));

    /// <summary>What the help says a modifier is held together with: "forward" (pressing forward, the forward key), "left mouse"
    /// (clicking), "equip"; two for "forward or back". Empty = it does not say.</summary>
    private static string[] HeldWith(Binding b)
    {
        if (ModifierHelp.Match(b.Help ?? "") is not { Success: true } m) return [];
        var how = m.Groups["how"].Value.ToLowerInvariant();
        var before = m.Groups["before"].Value.ToLowerInvariant();
        if (how == "click") return [before.Contains("right") ? "right mouse" : before.Contains("middle") ? "middle mouse" : "left mouse"];
        if (how.StartsWith("equip")) return ["equip"];
        if (how == "scroll") return [how];
        var words = (how is "press" or "tap" or "tapp" ? m.Groups["after"].Value.ToLowerInvariant() : before).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("the" or "a" or "an" or "your"))
            .TakeWhile(w => w is not ("to" or "for" or "in" or "on" or "when" or "while" or "twice" or "again" or "key" or "button"));
        return string.Join(" ", words).Split([" or ", " and "], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>scene | menu | dialogue | camera | modifier | always - where the binding is live: proven by its script
    /// (CodeContext), else from its own words; "always" when they say nothing.</summary>
    public static string Context(Binding b)
    {
        if (b.CodeContext != null) return b.CodeContext;
        if (IsModifier(b)) return "modifier";
        if (SkyUiMenuKey.IsMatch(b.Setting)) return "menu";
        var text = $"{b.Label} {b.Where} {b.Help}";
        return SceneWords.IsMatch(text) ? "scene" : MenuWords.IsMatch(text) ? "menu" : DialogueWords.IsMatch(text) ? "dialogue" : CameraWords.IsMatch(text) ? "camera" : "always";
    }

    private static string Stored(Binding b) => b.OriginalCode is { } o ? b.System == "VK" ? $" [VK {o}]" : $" [{b.System} {o}]" : "";

    private static string? FirstLine(string? help)
    {
        if (string.IsNullOrWhiteSpace(help)) return null;
        var l = help.Split('\n').Select(x => x.Trim()).First(x => x.Length > 0);
        return l.Length > 140 ? l[..137] + "..." : l;
    }

    /// <summary>The key's name; a code no DirectX key has that is a Windows virtual-key code says that key too ("key 104"
    /// was Num 8 stored as a Windows code; an AI guessed F1 from the help text: AI test 21 Dec, finding 7).</summary>
    public static string Name(int code) => Names.TryGetValue(code, out var n) ? n
        : VkToSkse.TryGetValue(code, out var dx) && Names.TryGetValue(dx, out var vk) ? $"key {code} (no DirectX key; as a Windows key code: {vk})"
        : $"key {code}";

    /// <summary>Keys worth suggesting for new bindings (numbers, letters, F-keys, numpad, navigation).</summary>
    private static readonly int[] Common =
        [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 21, 22, 23, 24, 25, 26, 27, 34, 35, 36, 37, 38, 39, 40, 43, 44, 45, 46, 47, 48, 49, 50,
         51, 52, 53, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 87, 88, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 156, 181, 184,
         199, 200, 201, 203, 205, 207, 208, 209, 210, 211];

    private static readonly Dictionary<int, string> Names = new()
    {
        [1] = "Esc", [2] = "1", [3] = "2", [4] = "3", [5] = "4", [6] = "5", [7] = "6", [8] = "7", [9] = "8", [10] = "9", [11] = "0",
        [12] = "-", [13] = "=", [14] = "Backspace", [15] = "Tab", [16] = "Q", [17] = "W", [18] = "E", [19] = "R", [20] = "T", [21] = "Y",
        [22] = "U", [23] = "I", [24] = "O", [25] = "P", [26] = "[", [27] = "]", [28] = "Enter", [29] = "LCtrl", [30] = "A", [31] = "S",
        [32] = "D", [33] = "F", [34] = "G", [35] = "H", [36] = "J", [37] = "K", [38] = "L", [39] = ";", [40] = "'", [41] = "`",
        [42] = "LShift", [43] = "\\", [44] = "Z", [45] = "X", [46] = "C", [47] = "V", [48] = "B", [49] = "N", [50] = "M", [51] = ",",
        [52] = ".", [53] = "/", [54] = "RShift", [55] = "Num*", [56] = "LAlt", [57] = "Space", [58] = "CapsLock", [59] = "F1", [60] = "F2",
        [61] = "F3", [62] = "F4", [63] = "F5", [64] = "F6", [65] = "F7", [66] = "F8", [67] = "F9", [68] = "F10", [69] = "NumLock",
        [70] = "ScrollLock", [71] = "Num7", [72] = "Num8", [73] = "Num9", [74] = "Num-", [75] = "Num4", [76] = "Num5", [77] = "Num6",
        [78] = "Num+", [79] = "Num1", [80] = "Num2", [81] = "Num3", [82] = "Num0", [83] = "Num.", [87] = "F11", [88] = "F12",
        [156] = "NumEnter", [157] = "RCtrl", [181] = "Num/", [183] = "PrintScreen", [184] = "RAlt", [197] = "Pause", [199] = "Home",
        [200] = "Up", [201] = "PageUp", [203] = "Left", [205] = "Right", [207] = "End", [208] = "Down", [209] = "PageDown",
        [210] = "Insert", [211] = "Delete", [256] = "Mouse Left", [257] = "Mouse Right", [258] = "Mouse Middle", [259] = "Mouse 4",
        [260] = "Mouse 5", [261] = "Mouse 6", [262] = "Mouse 7", [263] = "Mouse 8", [264] = "Wheel Up", [265] = "Wheel Down",
        [266] = "Pad Up", [267] = "Pad Down", [268] = "Pad Left", [269] = "Pad Right", [270] = "Pad Start", [271] = "Pad Back",
        [272] = "Pad LStick", [273] = "Pad RStick", [274] = "Pad LB", [275] = "Pad RB", [276] = "Pad A", [277] = "Pad B",
        [278] = "Pad X", [279] = "Pad Y", [280] = "Pad LT", [281] = "Pad RT",
    };

    /// <summary>Windows virtual-key code -> SKSE input code.</summary>
    private static readonly Dictionary<int, int> VkToSkse = BuildVk();

    private static Dictionary<int, int> BuildVk()
    {
        var d = new Dictionary<int, int>
        {
            [0x01] = 256, [0x02] = 257, [0x04] = 258, [0x05] = 259, [0x06] = 260, // mouse left, right, middle, X1, X2
            [0x08] = 14, [0x09] = 15, [0x0C] = 76, [0x0D] = 28, [0x10] = 42, [0x11] = 29, [0x12] = 56, [0x13] = 197, [0x14] = 58,
            [0x1B] = 1, [0x20] = 57, [0x21] = 201, [0x22] = 209, [0x23] = 207, [0x24] = 199, [0x25] = 203, [0x26] = 200, [0x27] = 205,
            [0x28] = 208, [0x2C] = 183, [0x2D] = 210, [0x2E] = 211, [0x6A] = 55, [0x6B] = 78, [0x6D] = 74, [0x6E] = 83, [0x6F] = 181,
            [0x90] = 69, [0x91] = 70, [0xA0] = 42, [0xA1] = 54, [0xA2] = 29, [0xA3] = 157, [0xA4] = 56, [0xA5] = 184,
            [0xBA] = 39, [0xBB] = 13, [0xBC] = 51, [0xBD] = 12, [0xBE] = 52, [0xBF] = 53, [0xC0] = 41, [0xDB] = 26, [0xDC] = 43,
            [0xDD] = 27, [0xDE] = 40,
        };
        int[] digits = [11, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        for (var i = 0; i < 10; i++) d[0x30 + i] = digits[i];
        foreach (var (code, name) in Names)
            if (name.Length == 1 && name[0] is >= 'A' and <= 'Z') d[name[0]] = code;
        int[] numpad = [82, 79, 80, 81, 75, 76, 77, 71, 72, 73];
        for (var i = 0; i < 10; i++) d[0x60 + i] = numpad[i];
        int[] fkeys = [59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 87, 88];
        for (var i = 0; i < 12; i++) d[0x70 + i] = fkeys[i];
        return d;
    }
}
