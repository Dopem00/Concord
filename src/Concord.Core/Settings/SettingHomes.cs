using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.SkyrimNet;
using Concord.Core.Vfs;

namespace Concord.Core.Settings;

/// <summary>Where one setting lives and how it can be changed.
///   Mark   here    "Change here": a file the game provably reads again
///          import  "Import in the game": a file the mod's own menu reads when its import button is pressed
///          helper  "Requires Concord Companion": the value is in the save, only the running game can change it
///          file    a file, but nothing proves that the game takes a change over
///          in-game | fixed | unsure   keys only: the other answers of the Hotkeys page (HotkeyVerdict)
///   Route  mcm-helper-ini | skse-config | menu-file | game-ini | import | save | hotkey | skyrimnet | none
///          (skyrimnet: a setting on SnFiles' list, in a file that SkyrimNet keeps in MO2's Overwrite)
///   File / Key  the Data path (a game INI: its bare name) and the key as extraction flattens it
///   Press  what to press in the game, for import
///   Add    the mod reads a file that holds only this one setting, so Concord may start one</summary>
public sealed record SettingPlace(string Mark, string Route, string? File, string? Key, string Why, string? Press = null, bool Add = false);

/// <summary>Sorts every setting of the sheets into the three marks (and "a file, not proven") from the mods' own files.
/// Nothing is assumed: "Change here" needs MCM Helper's file plus a DLL or a script that reads the setting again after a
/// load, a DLL that names both the file and the setting, a menu that reads its file at every load, or a game INI.</summary>
public sealed class SettingHomes(VirtualData v, ScriptStore store, IReadOnlyList<MenuImport> imports, IReadOnlyDictionary<string, HotkeyRow> keys)
{
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;
    private static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;
    private static readonly Regex Default = new(@"(^|/)(defaults?|profiles?|presets?|examples?)/|[_\-.]?defaults?\.[a-z]+$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> GenericFile = ["settings", "config", "configuration", "options", "main", "user", "general", "hotkeys", "keys"];
    // a menu's own events run while the player has the menu open, or once in a save's life: no proof of a new reading
    private static readonly Regex MenuEvent = new(@"^On(Setting|Page|Config|Option|Init$|Version|Select|Highlight|Default|Slider|Menu(Open|Accept)|Input|KeyMapChange|Color|GameReload$|PlayerLoadGame$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static readonly string[] Own = [SettingChanges.ModName, HotkeyChanges.ModName];

    /// <summary>The file that wins when Concord's own mods are left out.</summary>
    public Provider? Under(string rel) => v.Files.TryGetValue(rel, out var l) ? l.LastOrDefault(p => !Own.Contains(p.Layer, Ci)) : null;
    public Provider? Winner(string rel) => v.Winner(rel);

    /// <summary>A path under MCM\Settings or a mod's own folder, in the spelling its mod uses.</summary>
    public string Spelled(string rel) => _folderNames.TryGetValue(rel, out var s) ? s : rel;
    private readonly Dictionary<string, string> _folderNames = v.Files.Where(f => f.Key.StartsWith("mcm/config/", StringComparison.Ordinal) && f.Key.EndsWith("/config.json", StringComparison.Ordinal) && f.Value[^1].Loose)
        .Select(f => Path.GetFileName(Path.GetDirectoryName(f.Value[^1].FullPath))!).DistinctBy(n => n.ToLowerInvariant()).ToDictionary(n => $"mcm/settings/{n.ToLowerInvariant()}.ini", n => $"MCM/Settings/{n}.ini");

    /// <summary>The place of every row, in the rows' order.</summary>
    public List<SettingPlace> Read(IReadOnlyList<SettingRow> rows)
    {
        foreach (var r in rows)
            if (r.Source == "mcm" && ScriptOf(r) is { } s && r.MenuName is { Length: > 0 } n && n[0] != '$') _menuNames.TryAdd(s, n);
        var places = new SettingPlace?[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            places[i] = keys.TryGetValue(r.Id, out var hk) ? Hotkey(hk) : r.Source switch
            {
                "mcmhelper" => null,
                "config" => null,
                "gameini" => GameIni(r),
                "mcm" => Menu(r),
                "native" => new("file", "none", null, null, "The mod's own menu keeps this setting. Concord cannot read its file, so change it in that menu in the game."),
                _ => new("file", "none", r.File, r.Key, "Concord does not know who reads this setting."),
            };
        }
        // rows of one file share the file's proof
        foreach (var g in Enumerable.Range(0, rows.Count).Where(i => places[i] == null).GroupBy(i => (rows[i].Source, File: (rows[i].File ?? "").Replace('\\', '/').ToLowerInvariant())))
        {
            var idx = g.ToList();
            var got = g.Key.Source == "mcmhelper" ? McmHelper(g.Key.File, idx.Select(i => rows[i]).ToList()) : Config(g.Key.File, idx.Select(i => rows[i]).ToList());
            for (var k = 0; k < idx.Count; k++) places[idx[k]] = got[k];
        }
        return places.Select(p => p!).ToList();
    }

    /// <summary>A key has the answer of the Hotkeys page, word for word.</summary>
    public static SettingPlace Hotkey(HotkeyRow r)
    {
        var a = r.Verdict ?? throw new ArgumentException($"no verdict for {r.B.Setting} (HotkeyHomes.Judge)");
        return new(a.Id, "hotkey", r.Home.File, r.Home.Key, $"{a.Reason} {a.Do}");
    }

    private static SettingPlace GameIni(SettingRow r)
    {
        var from = r.LiveFrom ?? "";
        if (from.Contains("plugin INI", Oic)) return new("file", "none", r.File, r.Key, $"{from} sets this value and wins over your own INI files.");
        return from is "Skyrim.ini" or "SkyrimVR.ini" or "SkyrimCustom.ini" or "SkyrimPrefs.ini" ? new("here", "game-ini", from, r.Key, "The game reads this file when it starts.")
            : new("file", "none", r.File, r.Key, "Concord does not know which file sets this value.");
    }

    // ------------------------------------------------------------------ menus that keep their values in the save
    private readonly ILookup<string, MenuImport> _byScript = imports.ToLookup(i => i.Script, Ci);
    // the name a menu has in the game's list of menus, by its script
    private readonly Dictionary<string, string> _menuNames = new(Ci);
    private string NameOf(MenuImport i) => _menuNames.GetValueOrDefault(i.Script, i.Menu);
    private static string ScriptOf(SettingRow r) => r.Id.StartsWith("mcm:", Oic) && r.Id.IndexOf('|') is > 4 and var bar ? r.Id[4..bar] : r.Menu;

    private SettingPlace Menu(SettingRow r)
    {
        var script = ScriptOf(r);
        var writes = (r.Writes ?? []).Select(MenuImports.Clean).Where(w => w.Length > 0).ToHashSet(StringComparer.Ordinal);
        if (writes.Count > 0 && r.Kind is not "text")
            foreach (var i in _byScript[script].OrderByDescending(i => i.OnLoad))
            {
                var hits = i.Keys.Where(k => k.Target.Length > 0 && writes.Contains(k.Target)).DistinctBy(k => k.Key, Ci).ToList();
                if (hits.Count != 1 || Present(i) is not { } file) continue;
                return Import(i, file, hits[0].Key);
            }
        return new("helper", "save", null, null, "This menu keeps its value in your save game. Only the running game can change it.");
    }

    /// <summary>The import's file: the one that is there, else the only one it can be. Null = Concord cannot tell which.</summary>
    private string? Present(MenuImport i)
    {
        var there = i.Files.SelectMany(Matching).Distinct(Ci).ToList();
        return there.Count == 1 ? there[0] : there.Count == 0 && i.Files.Count == 1 && !i.Files[0].Contains('*') ? i.Files[0] : null;
    }

    private IEnumerable<string> Matching(string pattern)
    {
        if (!pattern.Contains('*')) return v.Files.ContainsKey(pattern) ? [pattern] : [];
        var folder = pattern[..(pattern[..pattern.IndexOf('*')].LastIndexOf('/') + 1)];
        var rx = Glob(pattern);
        return v.Files.Keys.Where(f => f.StartsWith(folder, StringComparison.Ordinal) && rx.IsMatch(f));
    }

    private static Regex Glob(string pattern) => new("^" + Regex.Escape(pattern).Replace(@"\*", "[^/]*") + "$", RegexOptions.CultureInvariant);

    private SettingPlace Import(MenuImport i, string file, string key)
    {
        var there = v.Files.ContainsKey(file);
        if (i.OnLoad) return new("here", "menu-file", file, key, $"The menu '{NameOf(i)}' reads this file again at every load.", null, i.KeepsMissing);
        var press = i.Button is { } b ? $"{NameOf(i)} > {b}" : $"the import button of the menu '{NameOf(i)}'";
        return new("import", "import", file, key, there ? $"The menu '{NameOf(i)}' reads this file when you import its settings."
            : i.KeepsMissing ? $"The menu '{NameOf(i)}' can import a settings file. There is none yet; one with only this setting is enough, the others stay as they are."
            : $"The menu '{NameOf(i)}' can import a settings file. There is none yet: press its export button in the game once.", press, i.KeepsMissing && !there);
    }

    // ------------------------------------------------------------------ MCM Helper
    private List<SettingPlace> McmHelper(string file, List<SettingRow> rows)
    {
        var menu = Path.GetFileNameWithoutExtension(file);
        var sources = Sources(menu);
        var layers = Layers($"mcm/config/{menu}/config.json", rows[0].Mod).Union(Layers($"mcm/config/{menu}/settings.ini", null), Ci).ToList();
        var wanted = rows.Select(Id).Where(i => i.IndexOf(':') > 0).ToList();
        var names = wanted.Select(i => i[..i.IndexOf(':')].ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        string? dll = null;
        HashSet<string> dllNames = [];
        foreach (var d in layers.SelectMany(Dlls))
            if (DllText(d) is var t && Holds(t, $"mcm/settings/{menu}.ini")) { dll = Path.GetFileName(d); dllNames = Tokens(t, names); break; }
        var read = ReadAtRunTime(layers, wanted.ToHashSet(Ci));
        // SkyUI's own menu hands every setting to the interface again at each load
        var ski = menu.Equals("skyui_se", Oic) && store.Raw("ski_configmenu") is { } raw && Latin(raw.Bytes) is var st && st.Contains("getmodsetting", StringComparison.Ordinal) ? st : null;
        return rows.Select(r =>
        {
            var id = Id(r);
            var source = sources.GetValueOrDefault(id);
            if (source == null || !source.StartsWith("ModSetting", Oic)) return new SettingPlace("helper", "save", null, null, "This menu keeps its value in your save game. Only the running game can change it.");
            if (id.IndexOf(':') is not (> 0 and var c)) return new("file", "none", file, r.Key, "The setting names no section, so Concord cannot tell its line in the file.");
            var key = IniLine.Flat(id[(c + 1)..], id[..c]);
            if (dll != null && dllNames.Contains(id[..c].ToLowerInvariant())) return new("here", "mcm-helper-ini", file, key, $"{dll} reads this setting from MCM Helper's file.", null, true);
            if (ski != null && ski.Contains(id.ToLowerInvariant(), StringComparison.Ordinal)) return new("here", "mcm-helper-ini", file, key, "SkyUI reads this file again at every load.", null, true);
            if (read.TryGetValue(id, out var script)) return new("here", "mcm-helper-ini", file, key, $"MCM Helper reads this file at every game start, and the script {script} asks for the setting while you play.", null, true);
            return new("file", "none", file, key, "MCM Helper reads this file at every game start, but nothing proves that the mod asks for the setting again outside its menu.");
        }).ToList();

        static string Id(SettingRow r) => r.Id[(r.Id.IndexOf('|') + 1)..];
    }

    /// <summary>The menu's settings and where MCM Helper keeps each one (valueOptions.sourceType).</summary>
    private Dictionary<string, string> Sources(string menu)
    {
        var d = new Dictionary<string, string>(Ci);
        try
        {
            if (Under($"mcm/config/{menu}/config.json") is not { } p) return d;
            using var doc = JsonDocument.Parse(ExtractContext.ReadText(p), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            Walk(doc.RootElement);
        }
        catch (Exception e) when (e is JsonException or IOException) { }
        return d;

        void Walk(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) Walk(x);
            if (e.ValueKind != JsonValueKind.Object) return;
            if (e.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && e.TryGetProperty("valueOptions", out var o) && o.ValueKind == JsonValueKind.Object &&
                o.TryGetProperty("sourceType", out var s) && s.ValueKind == JsonValueKind.String) d.TryAdd(id.GetString()!, s.GetString()!);
            foreach (var x in e.EnumerateObject()) Walk(x.Value);
        }
    }

    /// <summary>The settings a script of these mods asks MCM Helper for outside the menu's own events, each with the script:
    /// GetModSettingX("id") in a function an event of the running game reaches. A menu script counts only when it reads at
    /// OnGameReload. A call whose id is handed in counts for the ids the caller writes out, and for those in a JSON file
    /// of the mod which the script names (a menu that copies its whole list at every load).</summary>
    private Dictionary<string, string> ReadAtRunTime(List<string> layers, HashSet<string> ids)
    {
        var found = new Dictionary<string, string>(Ci);
        var names = layers.SelectMany(Scripts).Distinct(Ci).ToList();
        if (names.Count == 0 || ids.Count == 0) return found;
        // a menu may stand on a menu script of another mod
        var parents = names.Where(n => ScriptText(n).Contains("mcm", StringComparison.Ordinal)).Select(store.Get).OfType<PexScript>().Where(IsMenu).ToDictionary(s => s.Name, s => Parents(s).ToList(), Ci);
        names = names.Union(parents.Values.SelectMany(p => p), Ci).ToList();
        var texts = names.Select(n => (n, t: ScriptText(n))).Where(x => x.t.Contains("getmodsetting", StringComparison.Ordinal)).Select(x => x.n).ToList();
        if (texts.Count == 0) return found;
        var scripts = names.Select(store.Get).OfType<PexScript>().ToList();
        // who calls a function of that name, in any script of the mod
        var callers = new Dictionary<string, List<(PexScript S, string? State, string Name)>>(Ci);
        foreach (var s in scripts)
            foreach (var c in s.Calls)
                (callers.TryGetValue(c.Function, out var l) ? l : callers[c.Function] = []).Add((s, c.State, c.InFunction));
        var known = new Dictionary<string, bool>(Ci);
        foreach (var s in scripts.Where(s => texts.Contains(s.Name, Ci)))
            foreach (var c in s.Calls.Where(c => c.Function.StartsWith("GetModSetting", Oic)))
                foreach (var a in c.Args.Where(a => a.IsLiteral && a.Value is string))
                    if (ids.Contains((string)a.Value!) && !found.ContainsKey((string)a.Value!) && Live(s, c.State, c.InFunction, 0)) found[(string)a.Value!] = s.Name;
        foreach (var s in scripts.Where(s => texts.Contains(s.Name, Ci)))
        {
            var handed = s.Calls.Where(c => c.Function.StartsWith("GetModSetting", Oic) && !c.Args.Any(a => a.IsLiteral && a.Value is string)).ToList();
            foreach (var name in handed.Select(c => c.InFunction).Distinct(Ci))
                foreach (var (from, state, at) in callers.GetValueOrDefault(name) ?? [])
                    if (Live(from, state, at, 0))
                        foreach (var a in from.Calls.Where(c => c.Function.Equals(name, Oic) && c.InFunction == at).SelectMany(c => c.Args).Where(a => a.IsLiteral && a.Value is string))
                            if (ids.Contains((string)a.Value!)) found.TryAdd((string)a.Value!, s.Name);
            if (!handed.Any(c => Live(s, c.State, c.InFunction, 0))) continue;
            // the lists of this menu and of the menus that stand on it
            foreach (var user in scripts.Where(x => layers.SelectMany(Scripts).Contains(x.Name, Ci) && (x == s || parents.GetValueOrDefault(x.Name)?.Contains(s.Name, Ci) == true)))
                foreach (var id in Listed(layers, [user.Name, .. parents.GetValueOrDefault(user.Name) ?? []], ids)) found.TryAdd(id, user.Name);
        }
        return found;

        bool Live(PexScript s, string? state, string name, int depth)
        {
            if (depth > 8) return false;
            var id = $"{s.Name}|{name}";
            if (known.TryGetValue(id, out var k)) return k;
            known[id] = false;   // a circle proves nothing
            var menu = IsMenu(s);
            if (name.Equals("OnGameReload", Oic) || name.Equals("OnPlayerLoadGame", Oic) || name.StartsWith("Fragment_", Oic) ||
                name.StartsWith("On", Oic) && !menu && !MenuEvent.IsMatch(name)) return known[id] = true;
            return known[id] = callers.GetValueOrDefault(name)?.Any(c => Live(c.S, c.State, c.Name, depth + 1)) == true;
        }
    }

    private IEnumerable<string> Parents(PexScript s)
    {
        for (var (p, n) = (s.Parent, 0); p is { Length: > 0 } && n < 6 && !p.Equals("SKI_ConfigBase", Oic) && !p.Equals("MCM_ConfigBase", Oic) && store.Get(p) is { } up; p = up.Parent, n++) yield return up.Name;
    }

    /// <summary>The ids that stand, as a whole text, in a JSON file of these mods that one of the scripts names.</summary>
    private IEnumerable<string> Listed(List<string> layers, List<string> scripts, HashSet<string> ids)
    {
        _jsons ??= Index(v, "skse/plugins/storageutildata/", ".json", (_, path) => path, true);
        foreach (var f in layers.SelectMany(l => _jsons.GetValueOrDefault(l) ?? []).Distinct(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(f);
            if (!scripts.Any(s => ScriptText(s) is var t && t.Contains(name, StringComparison.Ordinal))) continue;
            string text;
            try { text = Winner(f) is { } p ? ExtractContext.ReadText(p) : ""; }
            catch (IOException) { continue; }
            foreach (Match m in Regex.Matches(text, "\"([^\"\\\\]{3,120})\"")) if (ids.TryGetValue(m.Groups[1].Value, out var id)) yield return id;
        }
    }

    private Dictionary<string, List<string>>? _jsons;

    private bool IsMenu(PexScript s)
    {
        for (var (p, n) = (s, 0); p != null && n < 6; p = p.Parent is { Length: > 0 } up ? store.Get(up) : null, n++)
            if (p.Name.Equals("SKI_ConfigBase", Oic) || p.Name.Equals("MCM_ConfigBase", Oic) || p.Parent is { } q && (q.Equals("SKI_ConfigBase", Oic) || q.Equals("MCM_ConfigBase", Oic))) return true;
        return false;
    }

    // ------------------------------------------------------------------ SkyrimNet's own files
    /// <summary>Only a setting on SnFiles' list, in the copy SkyrimNet reads: the one in MO2's Overwrite, else the one of the mod that wins.</summary>
    private List<SettingPlace> SkyrimNet(string file, List<SettingRow> rows)
    {
        List<SettingPlace> All(string why) => rows.Select(r => new SettingPlace("file", "none", file, r.Key, why)).ToList();
        if (SnFiles.IsClosed(file)) return All(SnFiles.Closed);
        if (!SnFiles.Allowed(file)) return All(SnFiles.NotListed);
        if (Winner(file) is not { } w) return All("SkyrimNet has not written this file yet. " + SnFiles.Dashboard);
        if (!w.Loose) return All("The file sits inside an archive. " + SnFiles.Dashboard);
        if (w.Layer == VirtualData.GameLayer) return All("The file lies in the game's own Data folder. " + SnFiles.Dashboard);
        if (SnFiles.FileProblem(file, w) is { } problem) return All(problem);
        var where = w.Layer == VirtualData.OverwriteLayer
            ? $"SkyrimNet keeps this setting in MO2's Overwrite folder and reads it when the game starts.{(v.Files[file].Any(p => p.Layer != VirtualData.OverwriteLayer) ? " A mod has this file too, but the copy in the Overwrite folder wins." : "")}"
            : $"SkyrimNet reads this setting from the mod '{w.Layer}' when the game starts. MO2's Overwrite folder has no copy; one there would win.{(Own.Contains(w.Layer, Ci) ? "" : " Concord writes the change into a mod of its own and leaves that one as it is.")}";
        Dictionary<string, string> values;
        try { values = SettingPatch.Values(file, File.ReadAllBytes(w.FullPath)).GroupBy(x => x.Key, Ci).ToDictionary(g => g.Key, g => g.Last().Value, Ci); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return All("Concord could not read this file. Read your settings again."); }
        return rows.Select(r =>
        {
            var there = values.TryGetValue(r.Key ?? "", out var value);
            var why = SnFiles.Problem(r, file, there ? value : null);
            return why == null ? new SettingPlace("here", SnFiles.Route, file, r.Key, where)
                : new SettingPlace("file", "none", file, r.Key, !there && why != SnFiles.NotListed ? "SkyrimNet has not written this setting into its file yet. " + SnFiles.Dashboard : why);
        }).ToList();
    }

    // ------------------------------------------------------------------ settings files
    private List<SettingPlace> Config(string file, List<SettingRow> rows)
    {
        List<SettingPlace> All(string why) => rows.Select(r => new SettingPlace("file", "none", file, r.Key, why)).ToList();
        SettingPlace No(SettingRow r, string why) => new("file", "none", file, r.Key, why);
        if (SnFiles.Under(file)) return SkyrimNet(file, rows);
        if (Under(file) is not { } under) return All(Winner(file) == null ? "The file is not there any more. Read your settings again." : "Only Concord's own copy of this file is left.");
        if (!under.Loose) return All("The file sits inside an archive. Concord does not change it.");
        if (!SettingPatch.Formats.Contains(Path.GetExtension(file))) return All("Concord cannot change this kind of file.");
        // a file one of the menus reads
        var import = imports.Where(i => i.Files.Any(f => f == file || f.Contains('*') && Glob(f).IsMatch(file))).OrderByDescending(i => i.OnLoad).ThenByDescending(i => i.Keys.Count).FirstOrDefault();
        if (import != null)
        {
            var known = import.Keys.Select(k => k.Key).ToHashSet(Ci);
            return rows.Select(r => Bad(r) is { } bad ? No(r, bad) : known.Contains(r.Key ?? "") ? Import(import, file, r.Key!)
                : No(r, $"The menu '{NameOf(import)}' uses this file, but Concord does not see it read this setting.")).ToList();
        }
        if (rows.Any(r => r.FileRole != null))
            return rows.Select(r => Bad(r) is { } bad ? No(r, bad) : r.FileRole switch
            {
                // OnInit counts as "on its own" for the sheets, but it runs once in a save's life
                "menu-export" => new("import", "import", file, r.Key, "The mod's menu reads this file when you import its settings.", MenuOf(r) is { } m ? $"the import button of {m}" : "the import button of the mod's menu"),
                _ => No(r, "The mod's menu reads this file, but Concord cannot prove that it does so at every load."),
            }).ToList();
        if (Tool(file) is { } tool) return All(tool);
        if (!file.StartsWith("skse/plugins/", StringComparison.Ordinal) || file.Contains("/storageutildata/") || file.Contains("/jcuser/"))
            return All("A script or a tool reads this file, and nothing proves when.");
        if (Default.IsMatch(file)) return All("This looks like a file of defaults or a preset. Another file may win over it.");

        var layers = Layers(file, rows[0].Mod);
        var (name, stem, dir) = (Path.GetFileName(file), Path.GetFileNameWithoutExtension(file), Path.GetFileName(Path.GetDirectoryName(file)!));
        var leaves = rows.Where(r => Bad(r) == null).Select(r => Leaf(r.Key!)).ToHashSet(StringComparer.Ordinal);
        var by = new Dictionary<string, string>(StringComparer.Ordinal);   // leaf -> its DLL
        foreach (var d in layers.SelectMany(Dlls))
        {
            var t = DllText(d);
            if (!Holds(t, name) || GenericFile.Contains(stem) && (dir == "plugins" || !Holds(t, dir))) continue;
            foreach (var l in Tokens(t, leaves)) by.TryAdd(l, d);
        }
        if (by.Count == 0) return All("No DLL of the mod names both this file and this setting.");
        var others = by.Values.Distinct(StringComparer.Ordinal).ToDictionary(d => d, d => Others(d, file, layers), StringComparer.Ordinal);
        var scripts = ScriptWords(layers, leaves);
        return rows.Select(r =>
        {
            if (Bad(r) is { } bad) return No(r, bad);
            var leaf = Leaf(r.Key!);
            if (!by.TryGetValue(leaf, out var d)) return No(r, "No DLL of the mod names both this file and this setting.");
            foreach (var (other, held) in others[d])
                if (held == null) return No(r, $"Concord cannot read {Path.GetFileName(other)}, which the same DLL reads.");
                else if (held.Contains(r.Key!)) return No(r, $"{Path.GetFileName(other)} holds the same setting, and Concord cannot tell which file wins.");
            if (scripts.TryGetValue(leaf, out var s)) return No(r, $"The mod's script {s} handles this setting as well, so its menu may set it back.");
            return new("here", "skse-config", file, r.Key, $"{Path.GetFileName(d)} reads this file when the game starts.");
        }).ToList();

        static string Leaf(string key) => key[(key.LastIndexOf('.') + 1)..].ToLowerInvariant();
        static string? Bad(SettingRow r) => r.Key is not { Length: > 0 } k ? "Concord cannot read which setting this is."
            : SettingsPage.IsSecret(r, r.Live) ? "This looks like a password or an API key. Concord neither shows nor changes it. Change it in the mod's own menu, or by hand in its file."
            : k.Contains('[') ? "The setting sits in a list, so Concord cannot name its line safely."
            : Leaf(k).Length < 4 && r.FileRole == null ? "The setting's name is too short to find it in the mod's DLL." : null;
        static string? MenuOf(SettingRow r) => Regex.Match(r.Notes ?? "", @"menu '([^']+)'") is { Success: true } m ? $"the menu '{m.Groups[1].Value}'" : null;
    }

    /// <summary>Files of programs that run outside the game. The game never reads them.</summary>
    private static string? Tool(string file) =>
        file.StartsWith("tools/", StringComparison.Ordinal) || file.StartsWith("synthebd/", StringComparison.Ordinal) || file.StartsWith("pgpatcher/", StringComparison.Ordinal) || file.StartsWith("parallaxgen/", StringComparison.Ordinal)
            ? "A tool outside the game reads this file. Change it in that tool." : null;

    /// <summary>The other settings files the same DLL names, with the keys each holds (null = not readable).</summary>
    private List<(string File, HashSet<string>? Keys)> Others(string dll, string file, List<string> layers)
    {
        var text = DllText(dll);
        var folder = file[..(file.LastIndexOf('/') + 1)];
        return (_configs ??= v.Files.Keys.Where(f => f.StartsWith("skse/plugins/", StringComparison.Ordinal) && Path.GetExtension(f) is ".ini" or ".json" or ".toml" or ".yaml" or ".yml").ToList())
            .Where(f => f != file && (f.StartsWith(folder, StringComparison.Ordinal) && f.IndexOf('/', folder.Length) < 0 || v.Files[f].Any(p => layers.Contains(p.Layer, Ci))) && Holds(text, Path.GetFileName(f)) &&
                        (!GenericFile.Contains(Path.GetFileNameWithoutExtension(f)) || f.StartsWith(folder, StringComparison.Ordinal) || Holds(text, Path.GetFileName(Path.GetDirectoryName(f)!))))
            .Select(f => (f, KeysOf(f))).ToList();
    }

    private List<string>? _configs;
    private readonly Dictionary<string, HashSet<string>?> _keysOf = new(StringComparer.Ordinal);

    private HashSet<string>? KeysOf(string rel)
    {
        if (_keysOf.TryGetValue(rel, out var k)) return k;
        try { k = Winner(rel) is { } p ? ConfigExtractor.Keys(Path.GetExtension(rel), ExtractContext.ReadText(p)).Select(x => x.Key).ToHashSet(Ci) : []; }
        catch (Exception) { k = null; }
        return _keysOf[rel] = k;
    }

    // ------------------------------------------------------------------ DLLs and scripts by mod
    private Dictionary<string, List<string>>? _dlls, _scripts;
    private readonly Dictionary<string, string> _dllText = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _scriptText = new(Ci);

    private List<string> Layers(string rel, string? mod)
    {
        var set = (v.Files.GetValueOrDefault(rel) ?? []).Select(p => p.Layer).ToHashSet(Ci);
        if (mod != null) set.Add(mod);
        set.ExceptWith([VirtualData.OverwriteLayer, VirtualData.GameLayer, .. Own]);
        return [.. set];
    }

    private static Dictionary<string, List<string>> Index(VirtualData v, string dir, string ext, Func<Provider, string, string?> what, bool deep = false)
    {
        var d = new Dictionary<string, List<string>>(Ci);
        foreach (var (path, providers) in v.Files)
            if (path.StartsWith(dir, StringComparison.Ordinal) && path.EndsWith(ext, StringComparison.Ordinal) && (deep || path.IndexOf('/', dir.Length) < 0) && what(providers[^1], path) is { } w)
                foreach (var layer in providers.Select(p => p.Layer).Distinct(Ci)) (d.TryGetValue(layer, out var l) ? l : d[layer] = []).Add(w);
        return d;
    }

    private List<string> Dlls(string layer) => (_dlls ??= Index(v, "skse/plugins/", ".dll", (p, _) => p.Loose ? p.FullPath : null)).GetValueOrDefault(layer) ?? [];
    private List<string> Scripts(string layer) => (_scripts ??= Index(v, "scripts/", ".pex", (_, path) => path[8..^4])).GetValueOrDefault(layer) ?? [];

    private string DllText(string file)
    {
        if (_dllText.TryGetValue(file, out var t)) return t;
        try { t = Readable(File.ReadAllBytes(file)); }
        catch (IOException) { t = ""; }
        return _dllText[file] = t;
    }

    private string ScriptText(string name)
    {
        if (_scriptText.TryGetValue(name, out var t)) return t;
        if (_scriptText.Count > 3000) _scriptText.Clear();
        try { t = store.Raw(name) is { } raw ? Latin(raw.Bytes) : ""; }
        catch (Exception e) when (e is IOException or InvalidDataException) { t = ""; }
        return _scriptText[name] = t;
    }

    /// <summary>Which of the names a script of these mods holds as a word of its own, each with that script.</summary>
    private Dictionary<string, string> ScriptWords(List<string> layers, HashSet<string> names)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in layers.SelectMany(Scripts).Distinct(Ci))
            foreach (var w in Tokens(ScriptText(s), names)) d.TryAdd(w, s);
        return d;
    }

    /// <summary>The texts in a DLL, ASCII and UTF-16 alike, one per line and in lower case: a few percent of the file, and
    /// every question to it is asked of that.</summary>
    public static string Readable(byte[] bytes)
    {
        static bool Text(byte x) => x is >= 32 and < 127;
        var sb = new StringBuilder(bytes.Length / 16);
        for (var i = 0; i < bytes.Length;)
        {
            if (!Text(bytes[i])) { i++; continue; }
            var from = i;
            while (i < bytes.Length && Text(bytes[i])) i++;
            if (i - from > 1)
            {
                // a UTF-16 text right behind loses its first letter: its name is then not found, never a wrong one
                if (i - from > 3) sb.Append(Encoding.ASCII.GetString(bytes, from, i - from)).Append('\n');
                continue;
            }
            var end = from;
            while (end + 1 < bytes.Length && Text(bytes[end]) && bytes[end + 1] == 0) end += 2;
            if (end - from > 6) { for (var k = from; k < end; k += 2) sb.Append((char)bytes[k]); sb.Append('\n'); }
            i = Math.Max(i, end);
        }
        return sb.ToString().ToLowerInvariant().Replace('\\', '/');
    }

    private static string Latin(byte[] bytes) => Encoding.Latin1.GetString(bytes).ToLowerInvariant().Replace('\\', '/');

    /// <summary>The text holds the word as ASCII or as UTF-16.</summary>
    private static bool Holds(string text, string word) => text.Contains(word, StringComparison.Ordinal) || text.Contains(string.Concat(word.Select(c => c + "\0")), StringComparison.Ordinal);

    private static bool Letter(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    /// <summary>Which of the names (lower case) stand in the text as words of their own, in ASCII or UTF-16: one pass over
    /// a DLL whatever the number of names. A string table writes the length before the text; a length that looks like a
    /// letter does not make the word longer.</summary>
    public static HashSet<string> Tokens(string text, HashSet<string> names)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (names.Count == 0 || text.Length == 0) return found;
        var look = names.GetAlternateLookup<ReadOnlySpan<char>>();
        var longest = names.Max(n => n.Length);
        void Try(ReadOnlySpan<char> run, bool table)
        {
            if (run.Length <= longest && look.TryGetValue(run, out var hit)) found.Add(hit);
            if (table && run.Length > 1 && run.Length - 2 < longest && run[0] == (char)((run.Length - 1) % 256) && look.TryGetValue(run[1..], out var h2)) found.Add(h2);
        }
        var wide = ArrayPool<char>.Shared.Rent(longest + 2);
        var all = text.AsSpan();
        for (var i = 0; i < all.Length;)
        {
            if (!Letter(all[i])) { i++; continue; }
            var from = i;
            while (i < all.Length && Letter(all[i])) i++;
            if (i - from > 1) { Try(all[from..i], from > 0 && all[from - 1] == '\0'); if (i - from > 2 || i >= all.Length || all[i] != '\0') continue; }
            // one letter and a zero: UTF-16
            var (n, at) = (0, i - 1);
            while (at + 1 < all.Length && Letter(all[at]) && all[at + 1] == '\0') { if (n < longest + 1) wide[n] = all[at]; n++; at += 2; }
            if (n > 1 && n <= longest) Try(wide.AsSpan(0, n), false);
            i = Math.Max(i, at);
        }
        ArrayPool<char>.Shared.Return(wide);
        // names with other characters in them cannot be a run of letters: looked for only when their longest run is there
        var odd = names.Where(n => !n.All(Letter)).ToList();
        if (odd.Count == 0) return found;
        var runs = odd.ToDictionary(n => n, n => string.Concat(n.Select(c => Letter(c) ? c : ' ')).Split(' ').MaxBy(p => p.Length)!, StringComparer.Ordinal);
        var there = Tokens(text, runs.Values.Where(r => r.Length > 1).ToHashSet(StringComparer.Ordinal));
        foreach (var n in odd) if ((runs[n].Length < 2 || there.Contains(runs[n])) && Holds(text, n)) found.Add(n);
        return found;
    }
}
