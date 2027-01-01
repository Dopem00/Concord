using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.SkyrimNet;
using Concord.Core.Vfs;

namespace Concord.Core.Decide;

/// <summary>Where one key really lives and whether a change made outside the game is taken over.
///   Kind      mcm-helper-ini       MCM\Settings\&lt;Menu&gt;.ini, read by MCM Helper at every game start
///             mcm-helper-keybinds  MCM\Settings\keybinds.json, one file for all mods, read at every game start
///             skse-config          a settings file the mod's own DLL reads
///             skyrimnet-hotkeys    SkyrimNet's Hotkey.yaml
///             skyrimnet-plugin     a SkyrimNet plugin's settings.yaml
///             script-json          a JsonUtil file a script reads again at every load (HotkeyKinds.cs)
///             save                 the value sits in the save game
///             unproven             a file, but nothing proves the game takes a change over
///   File / Key  the Data path and the flat key ("Section.Key"; "keybinds:&lt;mod&gt;|&lt;id&gt;" in keybinds.json)
///   Codes     dx (SKSE / DirectInput) | vk (Windows virtual-key) | mouse (a plain button number)
///   MouseAndPad  the key is registered through SKSE, so mouse and gamepad codes work as well
///   Why       the proof, or what is missing; How = the way to change it in the game</summary>
public sealed record HotkeyHome(string Kind, bool CanChange, string? File, string? Key, string Codes, bool MouseAndPad, string Why, string How)
{
    /// <summary>The file of defaults that counts while File does not hold the key.</summary>
    public string? Falls { get; init; }
}

/// <summary>A binding with its home. Pending = the code Concord wrote that the game does not see yet (its mod is off);
/// Blocked = why a proven key cannot be changed right now (a file that wins over every mod). InOverwrite = a file of
/// SkyrimNet that Concord changes where it lies, in MO2's Overwrite.</summary>
public sealed record HotkeyRow(Binding B, HotkeyHome Home, int? Pending = null, string? Blocked = null, HotkeyVerdict? Verdict = null, bool InOverwrite = false);

/// <summary>Finds the home of every binding from the mods' own files. Nothing is assumed: a key gets CanChange only with a
/// proof - MCM Helper's fixed files plus a DLL or script of the mod that reads the setting again at each load, or a DLL
/// that names both the file and the key, in a code system the file or its schema states.</summary>
public sealed partial class HotkeyHomes(VirtualData v, ScriptStore store)
{
    public const string Keybinds = "mcm/settings/keybinds.json";
    public const string SkyrimNetHotkeys = "skse/plugins/skyrimnet/config/hotkey.yaml";
    private const string SkyrimNetPlugins = "skse/plugins/skyrimnet/config/plugins/";
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;
    private static readonly Regex DxWords = new(@"direct\s?x|direct\s?input|scan\s?codes?|\bDIK\b|\bDXSC\b|dxscancode|Input_Script", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex VkWords = new(@"virtual[\s-]?key|\bVK(_\w+)?\b|windows key code", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Default = new(@"(^|/)(defaults?|profiles?|presets?|examples?)/|[_\-.]?defaults?\.[a-z]+$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> GenericFile = ["settings", "config", "configuration", "options", "main", "user", "general", "hotkeys", "keys"];

    private Dictionary<string, List<string>>? _dlls, _scripts;
    private readonly Dictionary<string, string> _dllText = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonDocument?> _menus = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The provider that wins when Concord's own mod is left out.</summary>
    public Provider? Under(string rel) =>
        v.Files.TryGetValue(rel, out var l) ? l.LastOrDefault(p => !p.Layer.Equals(HotkeyChanges.ModName, Oic)) : null;

    /// <summary>Every binding with its home. The key values of the files Concord can read are read again here: a settings
    /// sheet may be days old. A key a file has unset since is left out.</summary>
    /// <param name="unset">takes the keys that hold no key now (Code 0)</param>
    public List<HotkeyRow> Read(IEnumerable<Binding> all, List<HotkeyRow>? unset = null)
    {
        var rows = new List<HotkeyRow>();
        var ours = new List<HotkeyRow>();
        foreach (var b0 in all)
        {
            // the sheets list Hotkey.yaml as plain numbers too; the skyrimnet: rows have the right keys
            if (RelOf(b0.Setting) == SkyrimNetHotkeys) continue;
            var b = b0;
            var own = b.Mod.Equals(HotkeyChanges.ModName, Oic);
            if (own && RelOf(b.Setting) is { } r0 && Under(r0) is { } real) b = b with { Mod = real.Layer };
            var home = Of(b);
            if (home.Kind is "skse-config" or "skyrimnet-plugin" or "mcm-helper-ini" or JsonStoreKind && Fresh(home) is { } raw)
            {
                if (Hotkeys.ParseCode(raw) is not { } stored) continue;
                if (stored <= 0) { unset?.Add(new HotkeyRow(Unset(b), home)); continue; }
                var code = home.Codes switch { "vk" => Hotkeys.FromVk(stored), "mouse" => 256 + stored, _ => stored };
                if (code is not (>= 1 and <= 281)) continue;
                b = b with { Code = code.Value, KeyName = Hotkeys.Name(code.Value), OriginalCode = home.Codes == "dx" ? null : stored,
                    System = home.Codes switch { "vk" => "VK", "mouse" => "mouse button", _ => "SKSE" } };
            }
            // no line in the file yet: the sheet has the default as the file would write it
            else if (home is { Kind: "skyrimnet-plugin", Codes: "vk" } && b.System == "SKSE" && Hotkeys.FromVk(b.Code) is { } real2)
                b = b with { Code = real2, KeyName = Hotkeys.Name(real2), OriginalCode = b.Code, System = "VK" };
            if (home is { Kind: "skyrimnet-plugin", CanChange: true } && Fresh(home) == null && !HasPlace(home))
                home = home with { CanChange = false, Why = $"{Path.GetFileName(home.File)} does not hold this key yet, and Concord finds no safe place for it in the file." };
            if (b.Code <= 0) unset?.Add(new HotkeyRow(b, home));
            else (own ? ours : rows).Add(new HotkeyRow(b, home));
        }
        // a settings sheet of Concord's own mod names keys the real mod's sheet has already
        rows.AddRange(ours.Where(o => !rows.Any(r => r.B.Setting.Equals(o.B.Setting, Oic))).ToList());
        rows = OnePerKey(rows);
        // keybinds.json: every entry is a key MCM Helper registers itself
        if (Winner(Keybinds) is { Loose: true } kb)
            foreach (var (mod, id, code) in KeybindEntries(kb.FullPath))
            {
                if (code <= 0 || code > 281) continue;
                var setting = $"mcmhelper:{Menus.FirstOrDefault(m => m.Folder.Equals(mod, Oic))?.Name ?? mod}|{id}";
                rows.RemoveAll(r => r.B.Setting.Equals(setting, Oic));
                var (menu, page, label) = KeymapOf(mod, id);
                var where = $"MCM {menu ?? mod} > {page ?? "?"}";
                var b = new Binding(code, Hotkeys.Name(code), ConfigLayer(mod) ?? mod, setting, label ?? id, where, "SKSE", null, true, null, ConfigLayer(mod) ?? mod, [id]);
                rows.Add(new HotkeyRow(b, KeybindsHome(mod, id, where)));
            }
        HotkeyRow Blocks(HotkeyRow r) => !r.Home.CanChange ? r with { Blocked = null } : Block(r.Home.File!, r.Home.Key) is var b ? r with { Blocked = b, InOverwrite = b == null && InPlace(r.Home.File!) != null } : r;
        if (unset != null)
        {
            var left = unset.Where(u => !rows.Any(r => r.B.Setting.Equals(u.B.Setting, Oic) || u.Home.CanChange && u.Home.File == r.Home.File && u.Home.Key == r.Home.Key))
                .DistinctBy(u => u.B.Setting, StringComparer.OrdinalIgnoreCase).Select(Blocks).ToList();
            unset.Clear();
            unset.AddRange(left);
        }
        return rows.Select(Blocks).ToList();
    }

    private Provider? Winner(string rel) => v.Winner(rel);

    /// <summary>Why no mod's file can win for this path: MO2's overwrite folder has its own copy.</summary>
    public string? Over(string rel) => Under(rel) is { Layer: VirtualData.OverwriteLayer }
        ? $"MO2's Overwrite folder has its own copy of {rel}. It wins over every mod, so a change would do nothing. In MO2, right-click Overwrite and choose Create Mod, then try again."
        : null;

    /// <summary>The copy of a SkyrimNet file that SkyrimNet keeps in MO2's Overwrite: Concord changes that copy where it lies.</summary>
    public Provider? InPlace(string rel) => SnFiles.Under(rel) && Under(rel) is { Loose: true, Layer: VirtualData.OverwriteLayer } p ? p : null;

    /// <summary>Why Concord cannot change a key in this file, or null.</summary>
    public string? Block(string rel, string? key = null) => !SnFiles.Under(rel) ? Over(rel)
        : SnFiles.FileProblem(rel, Under(rel)) ?? (InPlace(rel) == null || SnFiles.Allowed(rel) && (key == null || SnFiles.AllowedKey(rel, key)) ? null : SnFiles.NotListed);

    private static string? RelOf(string setting)
    {
        var at = setting.LastIndexOf('#');
        return setting.StartsWith("config:", Oic) && at > 7 ? setting[7..at].Replace('\\', '/').ToLowerInvariant() : null;
    }

    private string? Fresh(HotkeyHome h)
    {
        if (h.File == null || h.Key == null) return null;
        string? From(string rel)
        {
            if (SnFiles.IsClosed(rel) || Winner(rel) is not { } p) return null;
            try { return ConfigExtractor.Keys(Path.GetExtension(rel), ExtractContext.ReadText(p), lists: false).LastOrDefault(k => k.Key.Equals(h.Key, Oic))?.Value; }
            catch (Exception) { return null; }
        }
        return From(h.File) ?? (h.Falls != null ? From(h.Falls) : null) ?? (h.Kind == "mcm-helper-ini" ? From($"mcm/config/{Path.GetFileNameWithoutExtension(h.File)}/settings.ini") : null);
    }

    /// <summary>A key the file does not hold yet can be added to it.</summary>
    private bool HasPlace(HotkeyHome h)
    {
        try { return Winner(h.File!) is { } p && HotkeyPatch.InsertBeside(h.File!, Encoding.UTF8.GetBytes(ExtractContext.ReadText(p)), h.Key!, 65) != null; }
        catch (IOException) { return false; }
    }

    public HotkeyHome Of(Binding b)
    {
        if (b.Setting.StartsWith("mcmhelper:", Oic)) return McmHelper(b);
        if (b.Setting.StartsWith("skyrimnet:", Oic))
            return new("skyrimnet-hotkeys", true, SkyrimNetHotkeys, b.Setting[(b.Setting.LastIndexOf('#') + 1)..], "vk", true,
                "SkyrimNet reads Hotkey.yaml when the game starts. It counts only while \"Use In-Game Hotkeys\" is off in SkyrimNet's MCM menu.",
                "Change it in SkyrimNet's dashboard.");
        if (b.Setting.StartsWith("config:", Oic) && RelOf(b.Setting) is { } rel) return Config(b, rel, b.Setting[(b.Setting.LastIndexOf('#') + 1)..]);
        return new("save", false, null, null, "dx", true, "This menu keeps its value in your save game. A file cannot change it.", InGame(b));
    }

    private static string InGame(Binding b) => b.Where.StartsWith("MCM ", StringComparison.Ordinal)
        ? $"Change it in the game: MCM > {b.Where[4..].Replace(" > ?", "")}" : $"Look for this key in the mod's own menu in the game ({b.Mod}: {b.Label}).";

    // ------------------------------------------------------------------ MCM Helper
    private HotkeyHome McmHelper(Binding b)
    {
        var bar = b.Setting.IndexOf('|');
        if (bar < 0) return Unproven(b, null, null, "Concord cannot read which setting this key is.");
        var (menu, id) = (Folder(b.Setting[10..bar], b.Mod), b.Setting[(bar + 1)..]);
        var control = Control(menu, id);
        var source = control is { } c && c.TryGetProperty("valueOptions", out var vo) && vo.ValueKind == JsonValueKind.Object &&
                     vo.TryGetProperty("sourceType", out var st) ? st.GetString() : null;
        if (control == null) return Unproven(b, null, null, "Concord does not find this key in the menu's config.json.");
        if (source == null)
            return KeybindEntries().Any(e => e.Mod.Equals(menu, Oic) && e.Id.Equals(id, Oic)) || Declared(menu, id) ? KeybindsHome(menu, id, b.Where)
                : Unproven(b, Keybinds, null, "The menu's keybinds.json does not name this key, so MCM Helper would not listen to it.");
        if (!source.Equals("ModSettingInt", Oic))
            return new("save", false, null, null, "dx", true, "This menu keeps its value in your save game. A file cannot change it.", InGame(b));
        var colon = id.IndexOf(':');
        if (colon <= 0) return Unproven(b, null, null, "The setting names no section, so Concord cannot tell its line in the file.");
        var (file, key) = ($"mcm/settings/{menu.ToLowerInvariant()}.ini", IniLine.Flat(id[(colon + 1)..], id[..colon]));
        var layers = Layers($"mcm/config/{menu.ToLowerInvariant()}/", b.Mod);
        var leaf = id[..colon];
        // SkyUI's own menu: SKI_ConfigMenu.OnGameReload hands every setting to the interface again
        if (menu.Equals("SkyUI_SE", Oic) && store.Raw("ski_configmenu") is { } ski && Latin(ski.Bytes) is var st0 &&
            st0.Contains("getmodsettingint", StringComparison.Ordinal) && Token(st0, id.ToLowerInvariant()))
            return new("mcm-helper-ini", true, file, key, "dx", false, "SkyUI reads this file again at every load.", InGame(b));
        foreach (var dll in layers.SelectMany(Dlls))
            if (DllText(dll) is var t && Names(t, $"mcm/settings/{menu.ToLowerInvariant()}.ini", false) && Names(t, leaf.ToLowerInvariant(), true))
                return new("mcm-helper-ini", true, file, key, "dx", false, $"{Path.GetFileName(dll)} reads this setting from MCM Helper's file.", InGame(b));
        foreach (var name in layers.SelectMany(Scripts).Distinct(StringComparer.OrdinalIgnoreCase))
            if (store.Raw(name) is { } raw && NamesLoad(raw.Bytes) && store.Get(name) is { } s && RegistersOnLoad(s, id, store.Get))
                return new("mcm-helper-ini", true, file, key, "dx", true, $"The script {s.Name} reads this setting again at every load and registers the key.", InGame(b));
        return Unproven(b, file, key, "The file is known, but nothing proves the mod reads the key again after you load a save.");
    }

    /// <summary>OnGameReload or OnPlayerLoadGame reaches RegisterForKey(GetModSettingInt(id)) with no check in the way that
    /// Concord cannot read. get = another script by its name: a load event often sits in a small script on the player that
    /// calls the mod's own quest script.</summary>
    public static bool RegistersOnLoad(PexScript s, string id, Func<string, PexScript?>? get = null) => LoadChain(s, id, get) != null;

    private static HotkeyHome KeybindsHome(string mod, string id, string where) =>
        new("mcm-helper-keybinds", true, Keybinds, $"keybinds:{mod}|{id}", "dx", true, "MCM Helper registers every key in keybinds.json again at each load.",
            $"Change it in the game: {where.Replace("MCM ", "MCM > ").Replace(" > ?", "")}");

    private List<(string Mod, string Id, int Code)> KeybindEntries() => Winner(Keybinds) is { Loose: true } p ? KeybindEntries(p.FullPath) : [];

    private static List<(string Mod, string Id, int Code)> KeybindEntries(string file)
    {
        var list = new List<(string, string, int)>();
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (d.RootElement.TryGetProperty("keybinds", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    if (e.TryGetProperty("modName", out var m) && e.TryGetProperty("id", out var i) && e.TryGetProperty("keycode", out var k) && k.TryGetInt32(out var code))
                        list.Add((m.GetString() ?? "", i.GetString() ?? "", code));
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException) { }
        return list;
    }

    /// <summary>A menu: its folder under MCM\Config (the name of its settings file too) and the name the sheets know it by,
    /// which is the title a player sees.</summary>
    private sealed record McmFolder(string Folder, string Name, List<string> Layers);

    private List<McmFolder>? _folders;
    private List<McmFolder> Menus => _folders ??= v.Files.Where(f => f.Key.StartsWith("mcm/config/", StringComparison.Ordinal) && f.Key.EndsWith("/config.json", StringComparison.Ordinal) && f.Key.Count(c => c == '/') == 3)
        .OrderBy(f => f.Key, StringComparer.Ordinal).Select(f =>
        {
            var folder = f.Key.Split('/')[2];
            if (f.Value[^1] is { Loose: true } p && Path.GetFileName(Path.GetDirectoryName(p.FullPath)) is { } real && real.Equals(folder, Oic)) folder = real;
            var root = Menu(folder)?.RootElement;
            string? Text(string name) => root is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() : null;
            return new McmFolder(folder, Text("displayName") ?? Text("modName") ?? folder, f.Value.Select(x => x.Layer).ToList());
        }).ToList();

    /// <summary>The folder of the menu a sheet names; two menus may share a title, so the mod's own comes first.</summary>
    private string Folder(string name, string mod) => Menus.Where(m => m.Name.Equals(name, Oic) || m.Folder.Equals(name, Oic))
        .OrderByDescending(m => m.Layers.Contains(mod, StringComparer.OrdinalIgnoreCase)).ThenByDescending(m => m.Name.Equals(name, Oic)).FirstOrDefault()?.Folder ?? name;

    /// <summary>A path under MCM\Settings the way MCM Helper writes it.</summary>
    public string Spelled(string rel) => rel == Keybinds ? "MCM/Settings/keybinds.json"
        : rel.StartsWith("mcm/settings/", StringComparison.Ordinal) && Menus.FirstOrDefault(m => m.Folder.Equals(Path.GetFileNameWithoutExtension(rel), Oic)) is { } menu ? $"MCM/Settings/{menu.Folder}.ini" : rel;

    private JsonDocument? Menu(string menu)
    {
        if (_menus.TryGetValue(menu, out var d)) return d;
        try
        {
            if (Winner($"mcm/config/{menu.ToLowerInvariant()}/config.json") is { } p)
                d = JsonDocument.Parse(ExtractContext.ReadText(p), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (Exception e) when (e is JsonException or IOException) { }
        return _menus[menu] = d;
    }

    private JsonElement? Control(string menu, string id) => Menu(menu) is { } d ? Find(d.RootElement, id) : null;

    private static JsonElement? Find(JsonElement e, string id)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            if (e.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String && id.Equals(i.GetString(), Oic) &&
                e.TryGetProperty("type", out var t) && "keymap".Equals(t.ToString(), Oic)) return e;
            foreach (var p in e.EnumerateObject()) if (Find(p.Value, id) is { } hit) return hit;
        }
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var x in e.EnumerateArray()) if (Find(x, id) is { } hit) return hit;
        return null;
    }

    private (string? Menu, string? Page, string? Label) KeymapOf(string mod, string id)
    {
        if (Menu(mod) is not { } d) return (null, null, null);
        static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var x) && x.ValueKind == JsonValueKind.String &&
            x.GetString() is { Length: > 0 } s && s[0] != '$' ? s : null;
        string? page = null;
        if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Array)
            page = pages.EnumerateArray().Where(p => Find(p, id) != null).Select(p => Text(p, "pageDisplayName")).FirstOrDefault();
        return (Text(d.RootElement, "displayName"), page, Find(d.RootElement, id) is { } c ? Text(c, "text") : null);
    }

    private string? ConfigLayer(string menu) => Under($"mcm/config/{menu.ToLowerInvariant()}/config.json")?.Layer;

    // ------------------------------------------------------------------ the mods' own config files
    private HotkeyHome ConfigFile(Binding b, string rel, string key, string? pair)
    {
        var leaf = key[(key.LastIndexOf('.') + 1)..];
        if (Under(rel) is not { Loose: true } under) return Unproven(b, rel, key, "Nothing has been saved in the file yet, so there is no line to change.");
        if (rel.StartsWith(SkyrimNetPlugins, StringComparison.Ordinal)) return SkyrimNetPlugin(b, rel, key, leaf);
        if (!rel.StartsWith("skse/plugins/", StringComparison.Ordinal) && !DllFolder(rel) || rel.Contains("/storageutildata/") || rel.Contains("/jcuser/"))
            return Unproven(b, rel, key, "A script reads this file, and nothing proves it reads the key again after you load a save.");
        if (pair == null && Default.IsMatch(rel)) return Unproven(b, rel, key, "This looks like a file of defaults or a profile. Another file may win over it.");
        if (key.Contains('[')) return Unproven(b, rel, key, "The key sits in a list, so Concord cannot name its line safely.");
        if (leaf.Length < 4) return Unproven(b, rel, key, "The setting's name is too short to find it in the mod's DLL.");
        var layers = Layers(rel, b.Mod);
        var (file, stem, dir) = (Path.GetFileName(rel), Path.GetFileNameWithoutExtension(rel), Path.GetFileName(Path.GetDirectoryName(rel)!));
        var dll = layers.SelectMany(Dlls).FirstOrDefault(d => DllText(d) is var t && Names(t, file, false) && Names(t, leaf.ToLowerInvariant(), true) &&
            (DllFolder(rel) ? NamesFolder(t, dir) : !GenericFile.Contains(stem) || dir != "plugins" && Names(t, dir, false)) && (pair == null || Names(t, Path.GetFileName(pair), false)));
        if (dll == null) return Unproven(b, rel, key, "No DLL of the mod names both this file and this key.");
        var text = DllText(dll);
        // the same key in a second file the DLL reads: Concord cannot tell which one counts
        var folder = rel[..(rel.LastIndexOf('/') + 1)];
        foreach (var other in v.Files.Keys.Where(f => f != rel && f != pair && (f.StartsWith("skse/plugins/", StringComparison.Ordinal) || DllFolder(f)) &&
                     Path.GetExtension(f) is ".ini" or ".json" or ".toml" or ".yaml" or ".yml" &&
                     (f.StartsWith(folder, StringComparison.Ordinal) && f.IndexOf('/', folder.Length) < 0 || Layers(f, null).Intersect(layers, StringComparer.OrdinalIgnoreCase).Any()) &&
                     Names(text, Path.GetFileName(f), false) &&
                     // "settings.ini" of another folder counts only when the DLL names that folder
                     (!GenericFile.Contains(Path.GetFileNameWithoutExtension(f)) || f.StartsWith(folder, StringComparison.Ordinal) || Names(text, Path.GetFileName(Path.GetDirectoryName(f)!), false))))
            try
            {
                if (Winner(other) is { } p && ConfigExtractor.Keys(Path.GetExtension(other), ExtractContext.ReadText(p)).Any(k => k.Key.Equals(key, Oic)))
                    return Unproven(b, rel, key, $"{Path.GetFileName(other)} holds the same key, and Concord cannot tell which file wins.");
            }
            catch (Exception) { return Unproven(b, rel, key, $"Concord cannot read {Path.GetFileName(other)}, which the same DLL reads."); }
        foreach (var name in layers.SelectMany(Scripts))
            if (store.Raw(name) is { } raw && Token(Latin(raw.Bytes), leaf.ToLowerInvariant()) && !(store.Get(name) is { } own && OnlyAsksItsDll(own, leaf)))
                return Unproven(b, rel, key, $"The mod's script {name} handles this key as well, so its menu may set it back.");
        var help = b.Help ?? "";
        if (b.System == "mouse button")
            return new("skse-config", true, rel, key, "mouse", false, $"{Path.GetFileName(dll)} reads this file when the game starts.", InGame(b));
        var (dx, vk) = (DxWords.IsMatch(help), VkWords.IsMatch(help));
        if (!dx && !vk && AllHelp(under) is { } whole) (dx, vk) = (DxWords.IsMatch(whole), VkWords.IsMatch(whole));
        if (dx && vk) return Unproven(b, rel, key, "The file names two kinds of key numbers, so Concord cannot tell which one this is.");
        // a number no DirectX key has, in a DLL that asks Windows for its keys: a Windows key code
        if (!dx && !vk && text.Contains("getasynckeystate", StringComparison.Ordinal) && !Hotkeys.IsKey(b.Code) && Hotkeys.FromVk(b.Code) != null) vk = true;
        if (!dx && !vk && text.Contains("getasynckeystate", StringComparison.Ordinal))
            return Unproven(b, rel, key, "The file does not say which kind of key number it wants.");
        // a key that is not set shows no number to judge by: the file itself has to say which kind it wants
        if (b.Code <= 0 && !dx && !vk) return Unproven(b, rel, key, "The key is not set, and the file does not say which kind of key number it wants.");
        if (b.Code > 0 && (vk ? Hotkeys.FromVk(b.Code) == null : !Hotkeys.IsKey(b.Code)))
            return Unproven(b, rel, key, "The number in the file is no key Concord knows.");
        return new("skse-config", true, rel, key, vk ? "vk" : "dx", false, $"{Path.GetFileName(dll)} reads this file when the game starts.", InGame(b));
    }

    /// <summary>The comments of the whole file: many explain the key numbers once at the top.</summary>
    private static string? AllHelp(Provider p)
    {
        if (Path.GetExtension(p.FullPath).ToLowerInvariant() is not (".ini" or ".toml" or ".yaml" or ".yml")) return null;
        try { return string.Join("\n", File.ReadLines(SnFiles.Openable(p.FullPath)).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] is ';' or '#' || l.Contains(" ;") || l.Contains(" #") || l.Contains("\t;"))); }
        catch (IOException) { return null; }
    }

    /// <summary>SkyrimNet's plugin settings: the schema's type "hotkey" is a Windows key code; the plugin's DLL has to name
    /// the setting.</summary>
    private HotkeyHome SkyrimNetPlugin(Binding b, string rel, string key, string leaf)
    {
        var name = rel[SkyrimNetPlugins.Length..].Split('/')[0];
        var how = $"Change it in SkyrimNet's dashboard, on the page of the plugin {name}.";
        var schema = new[] { $"skse/plugins/skyrimnet/settings/{name}.yaml", $"{SkyrimNetPlugins}{name}/manifest.yaml" }.Select(Winner).OfType<Provider>().ToList();
        string? type = null;
        foreach (var p in schema)
            try
            {
                var keys = ConfigExtractor.Keys(".yaml", ExtractContext.ReadText(p));
                var at = keys.FirstOrDefault(k => k.Key.EndsWith("].path", StringComparison.Ordinal) && k.Value.Equals(key, Oic))?.Key;
                if (at != null) type ??= keys.FirstOrDefault(k => k.Key == at[..^4] + "type")?.Value;
            }
            catch (Exception) { }
        if (type != "hotkey") return Unproven(b, rel, key, "The plugin does not say which kind of key number it wants.") with { How = how };
        if (Hotkeys.FromVk(b.System == "VK" ? b.OriginalCode ?? 0 : b.Code) == null) return Unproven(b, rel, key, "The number in the file is no key Concord knows.") with { How = how };
        var layers = Layers(rel, b.Mod).Concat(schema.Select(p => p.Layer)).Distinct(StringComparer.OrdinalIgnoreCase);
        var dll = layers.SelectMany(Dlls).FirstOrDefault(d => DllText(d) is var t &&
            (key.Contains('.') && Names(t, key.ToLowerInvariant(), true) || leaf.Length >= 8 && Names(t, leaf.ToLowerInvariant(), true)));
        // the number is a Windows code in any case: the table has to name the right key
        return dll == null ? Unproven(b, rel, key, "No DLL of the plugin names this key.") with { Codes = "vk", Kind = "skyrimnet-plugin", How = how }
            : new("skyrimnet-plugin", true, rel, key, "vk", false, $"{Path.GetFileName(dll)} reads this setting through SkyrimNet.", how);
    }

    private static HotkeyHome Unproven(Binding b, string? file, string? key, string why) =>
        new("unproven", false, file, key, b.System switch { "VK" => "vk", "mouse button" => "mouse", _ => "dx" }, false, why, InGame(b));

    // ------------------------------------------------------------------ DLLs and scripts by layer
    private List<string> Layers(string relOrFolder, string? mod)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (relOrFolder.EndsWith('/'))
        {
            foreach (var f in new[] { "config.json", "settings.ini", "keybinds.json" })
                foreach (var p in v.Files.GetValueOrDefault(relOrFolder + f) ?? []) set.Add(p.Layer);
        }
        else foreach (var p in v.Files.GetValueOrDefault(relOrFolder) ?? []) set.Add(p.Layer);
        if (mod != null) set.Add(mod);
        set.ExceptWith([VirtualData.OverwriteLayer, VirtualData.GameLayer, HotkeyChanges.ModName]);
        return [.. set];
    }

    private static Dictionary<string, List<string>> Index(VirtualData v, string dir, string ext, Func<Provider, string, string> what)
    {
        var d = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, providers) in v.Files)
        {
            if (!path.StartsWith(dir, StringComparison.Ordinal) || !path.EndsWith(ext, StringComparison.Ordinal) || path.IndexOf('/', dir.Length) >= 0) continue;
            foreach (var layer in providers.Select(p => p.Layer).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!d.TryGetValue(layer, out var l)) d[layer] = l = [];
                l.Add(what(providers[^1], path));
            }
        }
        return d;
    }

    private List<string> Dlls(string layer) =>
        (_dlls ??= Index(v, "skse/plugins/", ".dll", (p, _) => p.Loose ? p.FullPath : "")).GetValueOrDefault(layer)?.Where(p => p.Length > 0).ToList() ?? [];

    private List<string> Scripts(string layer) => (_scripts ??= Index(v, "scripts/", ".pex", (_, path) => path[8..^4])).GetValueOrDefault(layer) ?? [];

    private string DllText(string file)
    {
        if (_dllText.TryGetValue(file, out var t)) return t;
        if (_dllText.Count > 6) _dllText.Clear();   // big files: only the last few are kept
        try { t = Latin(File.ReadAllBytes(file)); }
        catch (IOException) { t = ""; }
        return _dllText[file] = t;
    }

    private static string Latin(byte[] bytes) => Encoding.Latin1.GetString(bytes).ToLowerInvariant().Replace('\\', '/');

    /// <summary>The text holds the word as ASCII or as UTF-16; whole = not inside a longer word.</summary>
    private static bool Names(string text, string word, bool whole)
    {
        var wide = string.Concat(word.Select(c => c + "\0"));
        return whole ? Token(text, word) || Token(text, wide) : text.Contains(word, StringComparison.Ordinal) || text.Contains(wide, StringComparison.Ordinal);
    }

    private static bool Token(string text, string word)
    {
        static bool Letter(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
        for (var i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.Ordinal))
        {
            var (before, after) = (i > 0 ? text[i - 1] : '\0', i + word.Length < text.Length ? text[i + word.Length] : '\0');
            if (before == '\0' && word.Contains('\0') && i > 1) before = text[i - 2];
            // a string table writes the length before the text: a length that looks like a letter does not make it longer
            var table = i > 1 && text[i - 2] == '\0' && before == (char)(word.Length % 256);
            if ((!Letter(before) || table) && !Letter(after)) return true;
        }
        return false;
    }
}
