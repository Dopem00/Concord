using System.Globalization;
using System.Text;
using Concord.Core.Extract;
using Concord.Core.Map;

namespace Concord.Core.Decide;

/// <summary>One settable thing (stage S6 works row by row; rule A2: every row gets a value and a reason).
///   Source  mcm       a SkyUI MCM option (Menu = its script; MCM Memory / MCM Recorder / manual deliver it)
///           mcmhelper an MCM Helper option (delivered as MCM\Settings\&lt;Menu&gt;.ini [Section] key)
///           config    a key of a settings file (delivered as a patch of the winning file)
///   Index   which of several options with the same page + label this is (0 = first) - menus reuse labels
///   Live    what the game has now (MCM Memory's capture / the winning file); User = a value the user set themselves
///   Shipped the mod's own value when another layer (the user's overwrite, a config mod) overrides its file
///   Writes / ReadOnly (MCM) what the option's handler writes or calls (McmOption.Writes) and whether it is greyed out
///   FileRole (config) menu-export = a file the mod's menu writes and reads back only when its import option is pressed
///           (or never); menu-auto = one it reads back on its own at start / load</summary>
public sealed record SettingRow(
    string Id, string Mod, string Source, string Menu, string? MenuName, string? Page, string? Section, string Label,
    string? RawLabel, int Index, string? State, string Kind, string? Help, string? Default, double? Min, double? Max,
    double? Step, List<string>? Choices, string? File, string? Key, string? Live, string? LiveFrom, string? User,
    string? UserFrom, string? Shipped, string? Notes,
    // raw strings as the game holds them ("$KEY" or plain) - MCM Recorder steps and MCM Memory entries use these
    string? RawMenuName = null, string? RawPage = null, List<string>? RawChoices = null,
    List<string>? Writes = null, bool? ReadOnly = null, string? FileRole = null);

/// <summary>BuiltBy: the version that made it (Extractor.Version); null = a Concord before 0.2.5.</summary>
public sealed record SheetFile(string Mod, string Built, int Rows, int Captured, int UserChanged, List<SettingRow> Settings, string? BuiltBy = null);

public static class Sheets
{
    /// <summary>Config files that hold settings (not data): INI / TOML always (up to 1500 keys); JSON / YAML up to 400
    /// keys outside data folders. SkyrimNet configs belong to the SkyrimNet stage; SexLab animation registrations and
    /// translations are content.</summary>
    /// <param name="registryFolder">the file sits in a folder with many config files of its type (per-item definitions,
    /// e.g. one INI per perk or sound) - data unless the file is named like settings</param>
    public static bool IsSettingsFile(ConfigFileInfo c, bool registryFolder = false)
    {
        if (registryFolder && !SettingsName.IsMatch(Path.GetFileNameWithoutExtension(c.Path))) return false;
        var p = c.Path;
        if (p.StartsWith("slanims/") || p.StartsWith("skse/plugins/skyrimnet/") || p.StartsWith("interface/translations/") ||
            p.StartsWith("meshes/") || p.StartsWith("textures/") || p.StartsWith("seq/") || p.Contains("/fnis_") || p.StartsWith("nemesis") ||
            p.StartsWith("skse/plugins/mcmmemory/profiles/") || p.StartsWith("skse/customconsole/") || p.EndsWith(".fomod.xml") ||
            DataFolder.IsMatch(p) || DataName.IsMatch(Path.GetFileNameWithoutExtension(p)))
            return false;
        if (c.ParseError != null || c.KeyCount == 0) return false;
        // settings are mostly scalar keys; files made of lists are data (registries, tables, presets, menu layouts)
        var keys = c.Keys ?? [];
        var listShare = keys.Count == 0 ? 0 : keys.Count(k => k.Key.Contains('[')) / (double)keys.Count;
        if (c.Format is "ini") return c.KeyCount <= 1500;
        // TOML: arrays of tables ([[page]], [[setting]], [[slot]]) are content - SLO VE's menu layout, AudioUtil voice slots
        if (c.Format is "toml") return c.KeyCount <= 1500 && listShare < 0.5;
        if (SettingsName.IsMatch(Path.GetFileNameWithoutExtension(p))) return c.KeyCount <= 600 && listShare < 0.8;
        // StorageUtil / JContainers stores hold mods' state and data; there only files named like settings count
        if (p.Contains("/storageutildata/") || p.Contains("/jcuser/")) return false;
        // almost all plain keys (an exported settings file such as Dflow.json) = settings; list-heavy files must be small
        return listShare < 0.1 ? c.KeyCount <= 600 : c.KeyCount <= 60 && listShare < 0.3;
    }

    private static readonly System.Text.RegularExpressions.Regex DataFolder = new(
        @"(^|/)(partialanimationreplacer|locale_packs|translations?|locales?|lang|languages|i18n|strings|database|databases|data|presets|replacers|bodyslide|obody_presets|hdtskinnedmeshconfigs|couples|samples|examples?|animations|[^/]+\.d|[^/]+\.example)/",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    // per-plugin data files ("Some Mod.esp.json"), examples and templates are not where a user sets values
    private static readonly System.Text.RegularExpressions.Regex DataName = new(
        @"database|hashes|offsets|translation|locale|strings|thoughts?_|_lang|lexicon|dictionary|animations?$|registry|catalog|manifest|example|sample|template|\.es[pml]$|\.defaults?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly System.Text.RegularExpressions.Regex SettingsName = new(
        @"config|setting|option|pref|mcm|profile|user|general|tweak",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>MCM Memory entries of the user's profiles (never Concord-built ones), indexed by script. A profile can hold
    /// the same option more than once (Record Actions keeps the order of changes): the LAST one in the file is current.
    /// Entries a sheet row matched are marked used; the rest become rows of their own (options a menu builds at runtime -
    /// e.g. one slider per registered event - and menus Concord has no catalog of).</summary>
    private sealed class MemIndex
    {
        private readonly Func<string, string> _tr;
        private readonly Dictionary<string, List<(McmMemProfile P, McmMemEntry E, string Page, string Label)>> _byScript = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<McmMemEntry> _used = [];

        public MemIndex(McmMemoryState mem, Func<string, string> tr)
        {
            _tr = tr;
            foreach (var p in mem.Profiles.Where(p => !p.Name.StartsWith("Concord", StringComparison.OrdinalIgnoreCase)))
            {
                var last = new Dictionary<string, McmMemEntry>();
                foreach (var e in p.Entries.Where(e => !e.Command))
                {
                    var key = e.State.Length > 0 ? $"{e.Script}|s|{e.State}|{e.Page}|{e.OptionIndex}"
                        : $"{e.Script}|{McmMemoryState.Norm(e.Page, tr)}|{McmMemoryState.Norm(e.Label, tr)}|{e.OptionIndex}";
                    last[key.ToLowerInvariant()] = e;
                }
                foreach (var e in last.Values)
                    (_byScript.TryGetValue(e.Script, out var l) ? l : _byScript[e.Script] = [])
                        .Add((p, e, McmMemoryState.Norm(e.Page, tr), McmMemoryState.Norm(e.Label, tr)));
            }
        }

        public IEnumerable<string> Scripts => _byScript.Keys;

        /// <summary>Entries for one option across the user's profiles: by state name, else by page + label + occurrence.</summary>
        public List<(McmMemProfile P, McmMemEntry E)> Find(string script, string? state, string? page, string label, int index)
        {
            if (!_byScript.TryGetValue(script, out var all)) return [];
            List<(McmMemProfile P, McmMemEntry E)> hits = [];
            if (!string.IsNullOrEmpty(state))
                hits = all.Where(x => x.E.State.Equals(state, StringComparison.OrdinalIgnoreCase)).Select(x => (x.P, x.E)).ToList();
            if (hits.Count == 0)
            {
                var nl = McmMemoryState.Norm(label, _tr);
                var np = McmMemoryState.Norm(page, _tr);
                if (nl.Length == 0) return [];
                foreach (var g in all.Where(x => x.Label == nl).GroupBy(x => x.P))
                {
                    var options = McmMemoryState.Options(g, x => x.Page, x => x.E.OptionIndex);
                    if (np.Length > 0) options = options.Where(o => o.Any(x => x.Page == np)).ToList();
                    if (index < options.Count) hits.AddRange(options[index].Select(x => (x.P, x.E)));
                }
            }
            foreach (var h in hits) _used.Add(h.E);
            return hits;
        }

        /// <summary>Entries of a script no row matched, grouped per option (one group = the same option in several profiles).</summary>
        public List<List<(McmMemProfile P, McmMemEntry E)>> Leftovers(string script) =>
            !_byScript.TryGetValue(script, out var all) ? []
            : all.Where(x => !_used.Contains(x.E))
                .GroupBy(x => x.E.State.Length > 0 ? "s|" + x.E.State.ToLowerInvariant() : $"{x.Page}|{x.Label}|{x.E.OptionIndex}")
                .Select(g => g.Select(x => (x.P, x.E)).ToList()).ToList();
    }

    private static string KindOf(string control) => control switch
    {
        "option" => "toggle", "cycle" => "cycle", "unknown" => "text", _ => control,
    };

    /// <summary>A menu's text field can hold a password or a key as well as a file can: no sheet keeps one.</summary>
    public static SettingRow Hidden(SettingRow r)
    {
        if (r.Kind is "toggle" or "slider" or "keymap" or "color") return r;
        string? H(string? v) => !string.IsNullOrEmpty(v) && (Secrets.Is(r.Label, v) || r.Key != null && Secrets.Is(r.Key, v)) ? Secrets.Mask : v;
        return (H(r.Default), H(r.Live), H(r.User), H(r.Shipped)) is var (d, l, u, s) && (d, l, u, s) == (r.Default, r.Live, r.User, r.Shipped) ? r : r with { Default = d, Live = l, User = u, Shipped = s };
    }

    /// <summary>A stored sheet, or null when there is none: the one way every command reads them.</summary>
    public static SheetFile? Stored(string file) => Util.Json.Read<SheetFile>(file) is { } s ? Covered(s) : null;

    /// <summary>Every stored sheet of the workspace, by file name.</summary>
    public static List<SheetFile> AllStored(string stateDir)
    {
        var dir = Path.Combine(stateDir, "sheets");
        if (!Directory.Exists(dir)) return [];
        try { return Directory.GetFiles(dir, "*.json").AsParallel().AsOrdered().Select(Stored).OfType<SheetFile>().ToList(); }
        // a damaged or locked sheet: the message names it, as when they were read one by one
        catch (AggregateException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.Flatten().InnerExceptions[0]).Throw(); throw; }
    }

    /// <summary>A sheet an older Concord wrote holds passwords and keys under names it did not know yet: they are covered here
    /// the way a new sheet covers them, so the two can be compared. This version's own sheets are not looked at.</summary>
    public static SheetFile Covered(SheetFile s)
    {
        if (s.BuiltBy == Extractor.Version) return s;
        // the game's own account numbers (GameInis does the same). Its rows keep the section of the file as their page
        static string? All(string? v) => string.IsNullOrEmpty(v) ? v : Secrets.Mask;
        var rows = s.Settings.Select(r => r.Source == "gameini" && Map.GameInis.OfAccount(r.Section ?? r.Page, r.Key ?? r.Label, r.Live)
            ? r with { Default = All(r.Default), Live = All(r.Live), User = All(r.User), Shipped = All(r.Shipped) } : Hidden(r)).ToList();
        foreach (var file in Enumerable.Range(0, rows.Count).Where(i => rows[i] is { Source: "config", Key: not null }).GroupBy(i => rows[i].File, StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()))
        {
            // the names that stand beside a value and the notes of the whole file count too
            var keys = file.Select(i => new ConfigKey(rows[i].Key!, rows[i].Live ?? rows[i].Shipped ?? rows[i].Default ?? "", rows[i].Help)).ToList();
            var (named, notes) = (ConfigExtractor.Names(keys.Select(k => (k.Key, k.Value))), ConfigExtractor.Mask(keys));
            for (var n = 0; n < file.Count; n++)
            {
                var r = rows[file[n]];
                string? N(string? v) => !string.IsNullOrEmpty(v) && named(r.Key!, v) ? Secrets.Mask : v;
                rows[file[n]] = r with { Default = N(r.Default), Live = N(r.Live), User = N(r.User), Shipped = N(r.Shipped), Help = notes[n].Help };
            }
        }
        return s with { Settings = rows };
    }

    public static string Show(McmMemEntry e, Func<string, string> tr) => e.Control switch
    {
        "option" => TryBool(e.Value, out var b) ? (b ? "on" : "off") : Num(e.Value) is "1" or "1.0" ? "on" : Num(e.Value) is "0" ? "off" : e.Value?.ToJsonString() ?? "",
        "slider" => Num(e.Value),
        "menu" => $"{Num(e.Value)}{(e.ValueText != null ? $" ({tr(e.ValueText)})" : "")}",
        "keymap" => Num(e.Value),
        "color" => Num(e.Value),
        _ => e.Value is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<string>(out var s) ? tr(s) : e.Value?.ToJsonString() ?? "",
    };

    private static string Num(System.Text.Json.Nodes.JsonNode? n) =>
        n is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<double>(out var d) ? d.ToString("0.####", CultureInfo.InvariantCulture)
        : n is System.Text.Json.Nodes.JsonValue v2 && v2.TryGetValue<bool>(out var b) ? (b ? "1" : "0") : n?.ToJsonString() ?? "";

    private static bool TryBool(System.Text.Json.Nodes.JsonNode? n, out bool b)
    {
        b = false;
        return n is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out b);
    }

    private static readonly System.Text.RegularExpressions.Regex StorageGet = new(
        @"storageutil\.Get(?:Float|Int|String)Value\s*\([^,]+,\s*""([^""]+)""", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The StorageUtil key an option shows ("storageutil.GetFloatValue(Self, "wetnessDry", 1.0)"), lower case.</summary>
    private static string? ShowsKey(string? shows) =>
        shows != null && StorageGet.Match(shows) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;

    private static bool SameNumber(string a, string? b) =>
        b != null && (SettingDecisions.Num(a) is { } x && SettingDecisions.Num(b) is { } y ? Math.Abs(x - y) < 1e-6 : a.Trim() == b.Trim());

    /// <summary>Every loose StorageUtil JSON file of the virtual Data folder (skse\plugins\StorageUtilData), flattened to
    /// lower-case key -> value over its float / int / string sections. Only the keys some menu shows, and only files with
    /// five of them (LoaderValues asks for no other): most of these files are a mod's data, 100 MB and more on a big list.</summary>
    private static List<(string File, string Layer, Dictionary<string, string> Keys)> StorageFiles(MapContext ctx)
    {
        var list = new List<(string, string, Dictionary<string, string>)>();
        var shown = ctx.Catalogs.Values.SelectMany(c => c.McmMenus).SelectMany(m => m.Options).Select(o => ShowsKey(o.Shows)).OfType<string>().ToHashSet();
        foreach (var (rel, provs) in ctx.Data.Files.Where(kv => kv.Key.StartsWith("skse/plugins/storageutildata/") && kv.Key.EndsWith(".json")))
        {
            var w = provs[^1];
            if (!w.Loose) continue;
            try
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(SkyrimNet.SnFiles.Openable(w.FullPath))) is not System.Text.Json.Nodes.JsonObject root) continue;
                var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var section in new[] { "float", "int", "string" })
                    if (root[section] is System.Text.Json.Nodes.JsonObject o)
                        foreach (var (k, v) in o)
                            if (v is System.Text.Json.Nodes.JsonValue jv && k.ToLowerInvariant() is var key && shown.Contains(key)) keys[key] = jv.ToString();
                if (keys.Count >= 5) list.Add((rel, w.Layer, keys));
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { }
        }
        return list;
    }

    /// <summary>The settings file a menu's loader reads (Settings Loader mods: StorageUtil values set at game start from a
    /// JSON file): the StorageUtil file holding most of the keys the menu's options show - five at least, and half of
    /// them. Key -> (value, file, layer); null when no file matches.</summary>
    private static Dictionary<string, (string Value, string File, string Layer)>? LoaderValues(MapContext ctx, McmMenu m,
        Lazy<List<(string File, string Layer, Dictionary<string, string> Keys)>> files)
    {
        var shown = m.Options.Select(o => ShowsKey(o.Shows)).OfType<string>().ToHashSet();
        if (shown.Count < 5) return null;
        var best = files.Value.Select(f => (f, n: shown.Count(f.Keys.ContainsKey))).Where(x => x.n >= 5 && x.n * 2 >= shown.Count)
            .OrderByDescending(x => x.n).FirstOrDefault();
        if (best.f.Keys == null) return null;
        return shown.Where(best.f.Keys.ContainsKey).ToDictionary(k => k, k => (best.f.Keys[k], best.f.File, best.f.Layer));
    }

    /// <summary>A settings file read straight from the virtual Data's winner (overwrite, or a mod with no catalog) - for
    /// files only the game writes, so no mod ships them (MCM Helper's MCM\Settings\&lt;mod&gt;.ini).</summary>
    public static (string Mod, ConfigFileInfo File)? OverwriteFile(MapContext ctx, string rel)
    {
        if (ctx.Data.Winner(rel) is not { Loose: true } w) return null;
        try
        {
            var keys = ConfigExtractor.Keys(".ini", ExtractContext.ReadText(w.FullPath));
            return (w.Layer, new ConfigFileInfo(rel, "ini", new FileInfo(w.FullPath).Length, true, null, keys.Count, keys, null));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static List<SheetFile> Build(MapContext ctx, McmMemoryState mem, Func<string, string> tr, IReadOnlyCollection<string>? only = null)
    {
        var memIx = new MemIndex(mem, tr);
        var active = mem.ActiveProfile;
        var files = new List<SheetFile>();
        var loaderFiles = new Lazy<List<(string File, string Layer, Dictionary<string, string> Keys)>>(() => StorageFiles(ctx));

        // config files: every copy of each path (owner = the lowest-priority provider, the mod that ships it)
        // (tool-state files - logs, a tool's state, a user's backup copy of a config - hold no live setting: left out)
        var copies = ctx.Catalogs.SelectMany(kv => kv.Value.Configs.Where(c => c.Role != "tool-state").Select(c => (Mod: kv.Key, File: c)))
            .GroupBy(x => x.File.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => ctx.Inventory.ModsByName.TryGetValue(x.Mod, out var r) ? r.Priority : 0).ToList(),
                StringComparer.OrdinalIgnoreCase);
        // a "config mod" (no plugins, no menus, only settings files - a user's overrides, an earlier delivery) owns no
        // settings of its own: its files belong to the mod that owns their folder (most own files under that folder)
        bool IsConfigMod(string m) => ctx.Catalogs.TryGetValue(m, out var c) && c.McmMenus.Count == 0 && !ctx.PluginsOf(m).Any() &&
                                      (ctx.FilesByMod.GetValueOrDefault(m) ?? []).All(f => Path.GetExtension(f.Rel) is ".ini" or ".json" or ".toml" or
                                          ".yaml" or ".yml" or ".txt" or ".md" or ".xml" or ".log");
        // A settings file belongs to the mod that READS it, which names show: the folder "dcur" -> DCL's dcur_* scripts,
        // "acheron" -> Acheron's scripts / DLL, "po3_Tweaks.ini" -> po3_Tweaks.dll. Generic folders say nothing.
        var generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "skse", "plugins", "interface", "data", "mcm", "settings", "config", "configs", "storageutildata", "jcuser", "profiles", "user" };
        var modNames = ctx.FilesByMod.Where(kv => ctx.Inventory.ModsByName.ContainsKey(kv.Key) && !IsConfigMod(kv.Key))
            .Select(kv => (Mod: kv.Key, Names: kv.Value.Where(f => f.Wins)
                .Select(f => ModProfiler.Category(f.Rel) switch
                {
                    "script" or "plugin" or "dll" => Path.GetFileNameWithoutExtension(f.Rel),
                    _ => null,
                }).OfType<string>().ToList()))
            .Where(x => x.Names.Count > 0).ToList();
        static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var plainNames = modNames.Select(x => (x.Mod, Names: x.Names.Select(Plain).Where(n => n.Length > 0).ToList())).ToList();
        string? OwnerByName(string token)
        {
            token = Plain(token); // "Diary Of Mine" ~ DiaryOfMine.esm
            if (token.Length < 3) return null;
            // a name starting with the token (dcur -> dcur_mcmconfig), or the token starting with a name of 5+ letters
            // (frostfalldata -> Frostfall)
            return plainNames.Select(x => (x.Mod, N: x.Names.Count(n => n.StartsWith(token, StringComparison.Ordinal) ||
                                                                    n.Length >= 5 && token.StartsWith(n, StringComparison.Ordinal))))
                .Where(x => x.N > 0).OrderByDescending(x => x.N).Select(x => x.Mod).FirstOrDefault();
        }
        // the strongest evidence: which mod's compiled scripts name the file (JsonUtil / StorageUtil / import paths)
        var mentions = MentionIndexCached(ctx);
        string Owner(string path, string lowest)
        {
            if (mentions.TryGetValue(Path.GetFileNameWithoutExtension(path).ToLowerInvariant(), out var byScript)) return byScript;
            var segs = path.Split('/');
            for (var i = segs.Length - 2; i >= 0; i--)
                if (!generic.Contains(segs[i]) && OwnerByName(segs[i]) is { } m) return m;
            if (OwnerByName(Path.GetFileNameWithoutExtension(path)) is { } byFile) return byFile;
            return lowest;
        }
        var owner = copies.ToDictionary(kv => kv.Key, kv =>
        {
            var lowest = kv.Value[0].Mod;
            // a mod that ships a file reads it (or is the patch for the mod that does) - unless it reads nothing at all: no
            // plugins, menus, scripts or DLLs (a config mod, a user's dump of overwrite files)
            var readsNothing = IsConfigMod(lowest) || !ctx.PluginsOf(lowest).Any() &&
                               (ctx.Catalogs.GetValueOrDefault(lowest)?.McmMenus.Count ?? 0) == 0 &&
                               !(ctx.FilesByMod.GetValueOrDefault(lowest) ?? []).Any(f => ModProfiler.Category(f.Rel) is "script" or "dll");
            return readsNothing ? Owner(kv.Key, lowest) : lowest;
        }, StringComparer.OrdinalIgnoreCase);
        // a file that a DLL names, or that lies beside a DLL of its name, is that DLL's settings, however full the folder is:
        // SKSE\Plugins holds hundreds of them in a long list, and none of them is a definition of one perk or sound
        var dlls = ctx.FilesByMod.Values.SelectMany(l => l).Where(f => f.Rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.ChangeExtension(f.Rel, null)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var named = ctx.Catalogs.Values.SelectMany(c => c.SksePlugins).SelectMany(d => d.SettingsFiles)
            .Select(f => Path.GetFileName(f.Replace('\\', '/'))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registries = copies.Keys.GroupBy(p => (Path.GetDirectoryName(p) ?? "", Path.GetExtension(p)))
            .Where(g => g.Count() >= 8).SelectMany(g => g)
            .Where(p => !named.Contains(Path.GetFileName(p)) && !dlls.Contains(Path.ChangeExtension(p, null))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var helperIni = ctx.Catalogs.Values.SelectMany(c => c.McmMenus).Where(m => m.Source == "mcmhelper")
            .Select(m => m.HelperSettingsFile()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rowsByMod = new Dictionary<string, List<SettingRow>>(StringComparer.OrdinalIgnoreCase);
        var catalogued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // occurrence counters per script + page + label, shared by static and captured rows (ids stay unique)
        var occurrence = new Dictionary<(string, string, string), int>();
        int Next(string script, string? page, string label)
        {
            var k = (script.ToLowerInvariant(), McmMemoryState.Norm(page, tr), McmMemoryState.Norm(label, tr));
            var i = occurrence.GetValueOrDefault(k);
            occurrence[k] = i + 1;
            return i;
        }

        // shown text: "$KEY" translated now (static readings are cached and may predate a translation file)
        string? T(string? s) => s is { } x && x.StartsWith('$') ? tr(x) : s;

        // a row for an option MCM Memory captured but no static menu reading has (built at runtime, or no catalog); the id
        // uses MCM Memory's raw page and label (stable across translation changes)
        SettingRow Captured(string mod, string script, string? menuName, List<(McmMemProfile P, McmMemEntry E)> g)
        {
            var cur = g.FirstOrDefault(x => x.P == active).E ?? g[^1].E;
            var user = g.Where(x => x.E.IsUserChange).OrderByDescending(x => x.P == active).ThenByDescending(x => x.E.Sequence).FirstOrDefault();
            var page = cur.Page.Length > 0 ? tr(cur.Page) : null;
            var label = tr(cur.Label);
            var index = Next(script, page, label);
            return new SettingRow($"mcm:{script}|{cur.Page}|{cur.Label}#{index}", mod, "mcm", script, menuName ?? tr(cur.ModName.Trim()), page, null,
                label, cur.Label, index, cur.State.Length > 0 ? cur.State : null, KindOf(cur.Control), null, null, null, null, null, null,
                null, null, Show(cur, tr), $"MCM Memory '{(g.Any(x => x.P == active) ? active!.Name : g[^1].P.Name)}' ({cur.ValueSource})",
                user.E != null ? Show(user.E, tr) : null, user.E != null ? $"MCM Memory '{user.P.Name}' ({user.E.ValueSource})" : null, null,
                "captured by MCM Memory (option built at runtime or menu not read statically)",
                cur.ModName, cur.Page.Length > 0 ? cur.Page : null, null);
        }

        // JsonUtil files a menu writes and reads back (Export / Import, a settings profile): their rows say so
        var menuFiles = ctx.Catalogs.Values.SelectMany(c => c.McmMenus)
            .SelectMany(m => (m.Files ?? []).Select(f => (Menu: m.DisplayName ?? m.Name, File: (MenuFile?)f)))
            .GroupBy(x => x.File!.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var (mod, cat) in ctx.Catalogs.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var rows = rowsByMod.TryGetValue(mod, out var existing) ? existing : rowsByMod[mod] = [];
            foreach (var m in cat.McmMenus)
            {
                if (m.Script != null) catalogued.Add(m.Script);
                if (m.Source == "mcmhelper")
                {
                    var file = m.HelperSettingsFile();
                    var live = copies.TryGetValue(file, out var cs) ? cs.FirstOrDefault(c => c.File.Wins) : default;
                    // MCM Helper writes this file in game, so in a stock MO2 setup it is only in overwrite: read the
                    // winner of the virtual Data when it is not a mod's own file
                    if (live.File == null && OverwriteFile(ctx, file) is { } ow) live = ow;
                    // a key can repeat: the first one counts here
                    var liveValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var k in live.File?.Keys ?? []) liveValues.TryAdd(k.Key, k.Value);
                    var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var o in m.Options.Where(o => o.Id != null && o.Kind != "header"))
                    {
                        // one ini key shown on several pages is one setting
                        if (seen.TryGetValue(o.Id!, out var at))
                        {
                            var also = $"also on page {T(o.Page) ?? "?"}";
                            rows[at] = rows[at] with { Notes = rows[at].Notes == null ? also : rows[at].Notes + "; " + also };
                            continue;
                        }
                        seen[o.Id!] = rows.Count;
                        var parts = o.Id!.Split(':');
                        var key = parts.Length == 2 ? $"{parts[1]}.{parts[0]}" : o.Id;
                        var lv = liveValues.GetValueOrDefault(key);
                        // MCM Memory captures MCM Helper menus too; their values live in the ini, so its entries are only consumed
                        if (m.Script != null) memIx.Find(m.Script, null, o.Page, o.Text ?? o.RawText ?? "", 0);
                        rows.Add(new SettingRow($"mcmhelper:{m.Name}|{o.Id}", mod, "mcmhelper", m.Name, T(m.DisplayName) ?? m.Name, T(o.Page), T(o.Section),
                            T(o.Text ?? o.RawText) ?? o.Id!, o.RawText, 0, null, o.Kind, T(o.Help), o.Default, o.Min, o.Max, o.Step,
                            o.Choices?.Select(c => T(c)!).ToList(),
                            file, key, lv ?? o.Default, lv != null ? $"{file} ({live.Mod})" : "default (MCM\\Config settings.ini)",
                            lv != null && lv != o.Default ? lv : null, lv != null && lv != o.Default ? live.Mod : null, o.Default, null));
                    }
                    continue;
                }
                // a web view the mod's DLL draws (SeverActions' Shift+8 menu): its values are kept by the DLL - unreadable
                // offline, set by hand in that menu
                if (m.Source == "webview")
                {
                    foreach (var o in m.Options.Where(o => o.Id != null && o.Kind != "header"))
                        rows.Add(new SettingRow($"native:{m.Name}|{o.Id}", mod, "native", m.Name, m.DisplayName ?? m.Name, o.Page, o.Section,
                            o.Text ?? o.Id!, o.RawText, 0, null, o.Kind, o.Help, o.Default, o.Min, o.Max, o.Step, o.Choices, null, o.Id,
                            null, "kept by the mod's DLL - not readable offline", null, null, o.Default, $"set in {m.DisplayName ?? m.Name}"));
                    continue;
                }
                if (m.Script == null) continue;
                var loader = LoaderValues(ctx, m, loaderFiles);
                foreach (var o in m.Options.Where(o => o.Kind != "header"))
                {
                    var label = o.Text ?? o.RawText ?? "";
                    var index = Next(m.Script, o.Page, label);
                    var state = o.Id switch
                    {
                        { } id when id.StartsWith("state:") => id[6..],
                        { } id when o.Source != null && !o.Source.StartsWith("psc") && !id.Contains('.') && !id.Contains('[') => id, // compiled reader: ST state name
                        _ => null,
                    };
                    var hits = memIx.Find(m.Script, state, o.Page, label, index);
                    // an option recorded on several pages (start view + its page): the newest copy holds the live value
                    var act = hits.Where(h => h.P == active).OrderByDescending(h => h.E.Sequence).FirstOrDefault();
                    var any = act.E ?? hits.Select(h => h.E).FirstOrDefault();
                    var user = hits.Where(h => h.E.IsUserChange).OrderByDescending(h => h.P == active).ThenByDescending(h => h.E.Sequence).FirstOrDefault();
                    var live = any != null ? Show(any, tr) : null;
                    var liveFrom = any != null ? $"MCM Memory '{(act.E != null ? act.P.Name : hits.First().P.Name)}' ({any.ValueSource})" : null;
                    var userValue = user.E != null ? Show(user.E, tr) : null;
                    var userFrom = user.E != null ? $"MCM Memory '{user.P.Name}' ({user.E.ValueSource})" : null;
                    // no capture: a settings file the mod's loader applies at game start holds the value (Settings Loader)
                    if (live == null && loader != null && ShowsKey(o.Shows) is { } sk && loader.TryGetValue(sk, out var lf))
                    {
                        live = lf.Value;
                        liveFrom = $"{lf.File} ({lf.Layer}) - a settings file its loader applies at game start";
                        // the file in another mod's folder (the user's config mod) is the user's own value
                        if (userValue == null && !lf.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase) && !SameNumber(lf.Value, o.Default))
                            (userValue, userFrom) = (lf.Value, $"{lf.File} ({lf.Layer})");
                    }
                    // the id is built from the untranslated texts and the static page, so it survives translation changes; the
                    // shown texts are translated now (cached readings may predate a translation), the page falls back to the
                    // page MCM Memory saw
                    rows.Add(new SettingRow($"mcm:{m.Script}|{o.RawPage ?? o.Page}|{o.RawText ?? label}#{index}", mod, "mcm", m.Script,
                        m.DisplayName != null ? tr(m.DisplayName) : null,
                        T(o.Page) ?? (any != null && any.Page.Length > 0 ? tr(any.Page) : null), T(o.Section), T(label)!, o.RawText, index, state, o.Kind,
                        T(o.Help), o.Default, o.Min, o.Max, o.Step, o.Choices?.Select(c => T(c)!).ToList(),
                        null, null, live, liveFrom, userValue, userFrom,
                        null, o.Text == null ? "label computed at runtime: " + o.RawText : null,
                        any?.ModName ?? m.DisplayName, any != null && any.Page.Length > 0 ? any.Page : o.RawPage, o.RawChoices)
                    {
                        RawLabel = any?.Label ?? o.RawText, Writes = o.Writes, ReadOnly = o.ReadOnly,
                    });
                }
                foreach (var g in memIx.Leftovers(m.Script)) rows.Add(Captured(mod, m.Script, m.DisplayName != null ? tr(m.DisplayName) : null, g));
            }
            // settings files this mod ships (or wins, when no other mod ships the path)
            foreach (var (path, list) in copies.Where(kv => owner[kv.Key].Equals(mod, StringComparison.OrdinalIgnoreCase)))
            {
                var menuFile = menuFiles.GetValueOrDefault(path);
                if (helperIni.Contains(path)) continue;
                if (!IsSettingsFile(list[^1].File, registries.Contains(path)) && !list.Any(x => IsSettingsFile(x.File, registries.Contains(path)))) continue;
                // the copy the game reads: a mod's (catalogued), or MO2's overwrite / the game's Data folder (read here)
                var win = list.FirstOrDefault(x => x.File.Wins);
                var winLayer = win.Mod;
                var winKeys = win.File?.Keys;
                if (win.File == null && ctx.Data.Winner(path) is { Loose: true } w)
                {
                    try { winKeys = ConfigExtractor.Keys(Path.GetExtension(path), ExtractContext.ReadText(w.FullPath)); winLayer = w.Layer; }
                    catch (Exception) { continue; }
                }
                if (winKeys == null || winLayer == null) continue;
                // the owning mod's own copy, when it ships one, is the "shipped" value; a key can repeat (INI): last wins
                var own = list.FirstOrDefault(x => x.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase));
                var shipped = (own.File?.Keys ?? []).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
                // help: the winner's comment, else the comment of any copy (a user's copy often drops the author's comments)
                var help = list.SelectMany(x => x.File?.Keys ?? []).Concat(winKeys).Where(k => k.Help != null)
                    .GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Help, StringComparer.OrdinalIgnoreCase);
                var ownWins = own.File != null && winLayer.Equals(own.Mod, StringComparison.OrdinalIgnoreCase);
                foreach (var kv in winKeys.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()))
                {
                    var sv = shipped.GetValueOrDefault(kv.Key);
                    var changed = !ownWins && (own.File == null || sv != kv.Value);
                    rows.Add(new SettingRow($"config:{path}#{kv.Key}", mod, "config", path, null, null, null, kv.Key, null, 0, null,
                        "value", help.GetValueOrDefault(kv.Key), sv, null, null, null, null, path, kv.Key, kv.Value, $"{path} ({winLayer})",
                        changed ? kv.Value : null, changed ? winLayer : null, ownWins ? null : sv,
                        menuFile.File != null ? MenuFileNote(menuFile.Menu, menuFile.File, kv.Key) : null)
                    {
                        FileRole = menuFile.File == null ? null : ReadsOnItsOwn(menuFile.File) ? "menu-auto" : "menu-export",
                    });
                }
            }
        }

        // menus MCM Memory knows but Concord has no catalog of (e.g. a menu script inherited from a framework): rows from
        // the captures, filed under the mod that provides the script; scripts of mods not in this load order are skipped
        foreach (var script in memIx.Scripts.Where(s => !catalogued.Contains(s)).ToList())
        {
            var layer = ctx.Data.Winner($"scripts/{script}.pex")?.Layer;
            if (layer == null || !ctx.Inventory.ModsByName.ContainsKey(layer)) continue;
            var rows = rowsByMod.TryGetValue(layer, out var r) ? r : rowsByMod[layer] = [];
            foreach (var g in memIx.Leftovers(script)) rows.Add(Captured(layer, script, null, g));
        }

        // SkyrimNet's own configuration and its plugins' settings (stage S8): filed under SkyrimNet / the plugin's mod
        // R2: its rows go to SkyrimNet's layer or a layer with files under skse/plugins/skyrimnet/ (~10 s on a big list):
        // a sheet of other mods only skips it
        var snMods = only == null ? null : ctx.Data.Files.Where(kv => kv.Key.StartsWith("skse/plugins/skyrimnet", StringComparison.Ordinal))
            .SelectMany(kv => kv.Value.Select(p => p.Layer)).Append("SkyrimNet").ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (snMods == null || only!.Any(snMods.Contains))
            foreach (var row in Concord.Core.SkyrimNet.SnSettings.Rows(ctx))
                (rowsByMod.TryGetValue(row.Mod, out var sr) ? sr : rowsByMod[row.Mod] = []).Add(row);

        // the game's own INIs (the profile's Skyrim.ini / SkyrimPrefs.ini, plugin INIs): one sheet of their own
        foreach (var row in GameInis.Rows(ctx))
            (rowsByMod.TryGetValue(row.Mod, out var gr) ? gr : rowsByMod[row.Mod] = []).Add(row);

        foreach (var (mod, rows) in rowsByMod.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (rows.Count == 0 || only != null && !only.Contains(mod, StringComparer.OrdinalIgnoreCase)) continue;
            for (var i = 0; i < rows.Count; i++) rows[i] = Hidden(rows[i]);
            files.Add(new SheetFile(mod, DateTime.Now.ToString("s"), rows.Count, rows.Count(r => r.LiveFrom?.StartsWith("MCM Memory") == true),
                rows.Count(r => r.User != null), rows, Extractor.Version));
        }
        return files;
    }

    private static readonly HashSet<string> AutoReaders = new(StringComparer.OrdinalIgnoreCase)
        { "OnConfigInit", "OnConfigRegister", "OnGameReload", "OnPlayerLoadGame", "OnInit", "OnVersionUpdate" };

    /// <summary>Does the mod read a menu's file back on its own (an init / load event), not only when its import option is
    /// pressed?</summary>
    internal static bool ReadsOnItsOwn(MenuFile file) => file.ReadBy.Any(r => AutoReaders.Contains(r.Split('.').Last()));

    /// <summary>A row of a file a menu writes and reads back: who reads it, whether that happens on its own (start / load)
    /// or takes the menu's import option, and what the menu stores under the key ("int.curfewenabled" is the menu's
    /// CurfewEnabled; "int.held device keys_crime_enabled" its "{CrimeName}_Crime_Enabled").</summary>
    private static string MenuFileNote(string menu, MenuFile file, string key)
    {
        var dot = key.IndexOf('.');
        var (type, bare) = dot > 0 ? (key[..dot], key[(dot + 1)..]) : ("", key);
        var mk = file.Keys.FirstOrDefault(k => !k.PerItem && k.Key.Equals(bare, StringComparison.OrdinalIgnoreCase) && (k.Type is null or "" || k.Type == type))
                 ?? file.Keys.FirstOrDefault(k => k.PerItem && System.Text.RegularExpressions.Regex.IsMatch(bare,
                     "^" + System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Escape(k.Key), @"\\\{\w*\}", ".+") + "$",
                     System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        var auto = ReadsOnItsOwn(file);
        return $"{menu} writes this file ({string.Join(", ", file.WrittenBy)})" +
               (file.ReadBy.Count == 0 ? " and nothing in it reads the file back"
                   : $" and reads it back in {string.Join(", ", file.ReadBy)}" +
                     (auto ? " - on its own (start / load)" : " - press its import / load option once after the file changes")) +
               (mk != null ? $"; the menu's key {mk.Key} = {mk.Value}" : "");
    }

    private sealed record MentionCache(string Key, Dictionary<string, string> Index);

    /// <summary>R2: MentionIndex reads every winning script (~59k on a big list, ~13 s); it is the same for every sheet until
    /// the scripts change, so it is kept in cache\sheet-mentions.json under a key of every mod's fingerprint and every
    /// winning script's name and layer.</summary>
    private static Dictionary<string, string> MentionIndexCached(MapContext ctx)
    {
        var sb = new StringBuilder();
        foreach (var m in ctx.Inventory.ModsByName.Values.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
            sb.Append(m.Name).Append('|').Append(m.EffectiveFingerprint).Append('\n');
        foreach (var (rel, provs) in ctx.Data.Files.Where(kv => ModProfiler.Category(kv.Key) == "script").OrderBy(kv => kv.Key, StringComparer.Ordinal))
            sb.Append(rel).Append('|').Append(provs[^1].Layer).Append('\n');
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        var file = Path.Combine(ctx.Ws.CacheDir, "sheet-mentions.json");
        if (Util.Json.Read<MentionCache>(file) is { } c && c.Key == key) return c.Index;
        var index = MentionIndex(ctx);
        Util.Json.Write(file, new MentionCache(key, index));
        return index;
    }

    /// <summary>File name (stem, lower case) -> the mod whose winning scripts mention it most, from string literals such as
    /// "../DD/DDConfig.json" or "Foo/FooConfig". Only stems mentioned by exactly one mod, or clearly most by one, count.</summary>
    private static Dictionary<string, string> MentionIndex(MapContext ctx)
    {
        var counts = new System.Collections.Concurrent.ConcurrentDictionary<(string Stem, string Mod), int>();
        var scripts = ctx.FilesByMod.Where(kv => ctx.Inventory.ModsByName.ContainsKey(kv.Key))
            .SelectMany(kv => kv.Value.Where(f => f.Wins && ModProfiler.Category(f.Rel) == "script").Select(f => (Mod: kv.Key, Name: f.Rel[8..^4])))
            .ToList();
        var rx = new System.Text.RegularExpressions.Regex(@"([^/\\""]+?)(\.(json|ini|toml|yaml|yml))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Parallel.ForEach(scripts, s =>
        {
            if (ctx.Scripts.Get(s.Name) is not { } p) return;
            foreach (var str in p.Strings)
            {
                var hasExt = System.Text.RegularExpressions.Regex.IsMatch(str, @"\.(json|ini|toml|yaml|yml)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!hasExt && !str.Contains('/') && !str.Contains('\\')) continue; // bare words are not file names
                if (str.Length > 160) continue;
                var m = rx.Match(str.TrimEnd('/', '\\'));
                if (!m.Success) continue;
                var stem = m.Groups[1].Value.Trim().ToLowerInvariant();
                if (stem.Length >= 3) counts.AddOrUpdate((stem, s.Mod), 1, (_, n) => n + 1);
            }
        });
        return counts.GroupBy(kv => kv.Key.Stem)
            .Select(g => g.OrderByDescending(x => x.Value).ToList())
            .Where(l => l.Count == 1 || l[0].Value > 2 * l[1].Value)
            .ToDictionary(l => l[0].Key.Stem, l => l[0].Key.Mod);
    }

    /// <summary>The sheet as Claude reads it: grouped by menu / page / section, one line per row with its id.</summary>
    public static string Render(SheetFile s, int maxChars = 60_000)
    {
        var sb = new StringBuilder();
        // R4: one row per setting to decide (menu headers, and an option shown on two pages, counted once or not at all)
        sb.AppendLine($"# Settings: {s.Mod} - {s.Rows} rows (one per setting to decide; menu headers and repeats left out), {s.Captured} captured by MCM Memory, {s.UserChanged} set by the user");
        static string Short(string? x, int n) => x == null ? "" : (x = x.Replace("\n", " ").Trim()).Length <= n ? x : x[..(n - 1)] + "…";
        foreach (var menu in s.Settings.GroupBy(r => (r.Source, r.Menu)))
        {
            var first = menu.First();
            sb.AppendLine().AppendLine(first.Source switch
            {
                "config" => $"## file {first.Menu}",
                "mcmhelper" => $"## MCM Helper menu {first.MenuName} (delivered as MCM\\Settings\\{Path.GetFileName(first.File ?? first.Menu + ".ini")})",
                "gameini" => $"## {first.MenuName} (the profile's file; a plugin INI or MO2 INI Tweak may set the live value)",
                _ => $"## MCM {first.MenuName ?? "?"} (script {first.Menu})",
            });
            foreach (var g in menu.GroupBy(r => (r.Page, r.Section)))
            {
                if (g.Key.Page != null || g.Key.Section != null) sb.AppendLine($"### {g.Key.Page ?? "?"}{(g.Key.Section != null ? " > " + g.Key.Section : "")}");
                foreach (var r in g)
                {
                    var range = r.Min != null || r.Max != null ? $" [{r.Min}..{r.Max}{(r.Step != null ? "/" + r.Step : "")}]" : "";
                    var choices = r.Choices is { Count: > 0 } ? " {" + Short(string.Join(" / ", r.Choices), 90) + "}" : "";
                    sb.AppendLine($"- `{r.Id}` {r.Kind} \"{Short(r.Label, 60)}\" live={Short(r.Live, 40) ?? "?"}" +
                                  (r.User != null ? $" USER={Short(r.User, 30)}" : "") + (r.Default != null ? $" default={Short(r.Default, 30)}" : "") +
                                  range + choices + (r.Help != null ? " - " + Short(r.Help, 120) : "") + (r.Notes != null ? $" ({Short(r.Notes, 80)})" : ""));
                }
            }
            if (sb.Length > maxChars) { sb.AppendLine($"... cut at {maxChars:N0} characters (concord sheet \"{s.Mod}\" --full)"); break; }
        }
        return sb.ToString();
    }
}
