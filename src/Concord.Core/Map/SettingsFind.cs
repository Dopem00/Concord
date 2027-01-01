using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Map;

/// <summary>One copy of a setting: the file (or plugin) that holds it, its value there, and whether it is the copy the
/// game uses.</summary>
public sealed record SettingCopy(string File, string? Value, bool Wins, string? Note = null);

/// <summary>One setting found by name. Source: gameini (Skyrim.ini / SkyrimPrefs.ini / SkyrimCustom.ini / a plugin INI /
/// MO2's INI Tweaks), config (a mod's INI / TOML / JSON / YAML), mcmhelper (MCM Helper default + the user's
/// MCM\Settings file), skyui (a SkyUI menu option: its value lives in the save), storageutil (a JSON settings file under
/// SKSE\Plugins\StorageUtilData), gmst / glob (a game setting or global variable in the plugins). Effective = the value
/// the game gets, From = where it comes from. Target = what 'settings set' patches: a Data path (config, mcmhelper,
/// storageutil, a plugin INI), the full path of a profile INI (gameini), or the EditorID (gmst / glob).</summary>
public sealed record SettingMatch(string Source, string Id, string Owner, string? Effective, string? From, string? Default,
    List<SettingCopy> Copies, string? Help, string Target, string Format, string Key, int Score)
{
    /// <summary>What a menu calls it: "Your password" can stand over a plain name.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Label { get; init; }
}

public sealed class SettingsFindResult
{
    public string Query { get; set; } = "";
    public string Taken { get; set; } = "";
    public List<SettingMatch> Matches { get; set; } = [];
    /// <summary>What was searched, and what was left out (with why).</summary>
    public List<string> Searched { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>'concord settings find NAME': one name across every place a setting lives - the game INIs as the engine
/// resolves them, every mod's config files (winning copy read from disk, so MO2's overwrite counts), MCM Helper defaults
/// with the user's MCM\Settings file, SkyUI menu options, StorageUtil JSON settings, and GMST / GLOB records of the
/// active plugins (read directly, cached per plugin by size + time). The effective value and the file that wins (MO2
/// priority, the plugin load order) for each. Read-only.</summary>
public static class SettingsFind
{
    public static readonly string[] Sources = ["gameini", "config", "mcmhelper", "skyui", "storageutil", "gmst", "glob"];
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private const long MaxJson = 8 * 1024 * 1024;

    /// <summary>How well an id answers the query: 0 the whole id, 1 its last part (the key without its section), 2 a
    /// part of it; -1 no match. "Section:Key", "[Section] Key" and "Section.Key" are the same query.</summary>
    public static int Score(string id, string query, bool exact)
    {
        var q = NormQuery(query);
        var i = id.Replace(':', '.');
        if (i.Equals(q, StringComparison.OrdinalIgnoreCase)) return 0;
        // MCM Helper ids are "key:Section"; flattened INI keys "Section.key"
        if (id.Contains(':') && id.Split(':') is [var k, var s] && $"{s}.{k}".Equals(q, StringComparison.OrdinalIgnoreCase)) return 0;
        var leaf = i.Contains('.') ? i[(i.LastIndexOf('.') + 1)..] : i;
        if (id.Contains(':')) leaf = id.Split(':')[0];
        if (leaf.Equals(q, StringComparison.OrdinalIgnoreCase)) return 1;
        if (exact) return -1;
        return i.Contains(q, StringComparison.OrdinalIgnoreCase) ? 2 : -1;
    }

    private static string NormQuery(string q)
    {
        q = q.Trim();
        if (q.StartsWith('[') && q.IndexOf(']') is var e and > 0) q = q[1..e].Trim() + "." + q[(e + 1)..].Trim();
        return q.Replace(':', '.');
    }

    public static SettingsFindResult Find(Workspace ws, Instance inst, string query, bool exact = false, string? onlySource = null,
        string? myGames = null, bool allJson = false, RunLog? log = null)
    {
        log ??= new RunLog { Quiet = true };
        var r = new SettingsFindResult { Query = query, Taken = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
        bool Want(string s) => onlySource == null || onlySource.Split(',', ';').Any(x => x.Trim().Equals(s, StringComparison.OrdinalIgnoreCase)) ||
                               onlySource.Equals("records", StringComparison.OrdinalIgnoreCase) && s is "gmst" or "glob";
        var profile = ws.OpenProfile(inst);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var all = new ConcurrentBag<SettingMatch>();
        var fileText = new ConcurrentDictionary<string, List<ConfigKey>?>(Cmp);
        List<ConfigKey>? KeysOf(Provider p, string ext) => fileText.GetOrAdd(p.FullPath + "|" + p.Archive, _ =>
        {
            try
            {
                if (!p.Loose || SnFiles.ClosedFile(p.FullPath)) return null;
                var fi = new FileInfo(p.FullPath);
                if (!fi.Exists || fi.Length > MaxJson) return null;
                // a file of SkyrimNet that holds a password or a key: no value of it is shown
                if (p.FullPath.Replace('\\', '/').Contains("/skse/plugins/skyrimnet/", StringComparison.OrdinalIgnoreCase) && SnFiles.HasSecret(p.FullPath)) return null;
                return ConfigExtractor.Keys(ext, ExtractContext.ReadText(p.FullPath));
            }
            catch (Exception) { return null; }
        });

        // 1. game INIs, as the engine resolves them
        if (Want("gameini"))
        {
            try
            {
                var state = GameIniState(ws, profile, v, myGames);
                foreach (var s in state.Settings)
                {
                    var sc = Score($"{s.Section}.{s.Key}", query, exact);
                    if (sc < 0) continue;
                    var file = state.Paths.GetValueOrDefault(s.From ?? "") ?? s.From ?? "";
                    all.Add(new SettingMatch("gameini", $"{s.Section}.{s.Key}", "Skyrim INIs", s.Value, s.From, s.Default,
                        s.Layers.Select(l => new SettingCopy(l.File, l.Value, l.File == s.From && l.Applies, l.Applies ? null : "ignored by the game")).ToList(),
                        s.Notes.Count > 0 ? string.Join("; ", s.Notes) : null, file, "ini", $"{s.Section}.{s.Key}", sc));
                }
                r.Searched.Add($"game INIs: {state.Files.Count} file(s) from {state.Folder}");
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
            { r.Notes.Add("game INIs not read: " + e.Message); }
        }

        // 2-4. the catalogs: config files, MCM Helper, SkyUI
        var inv = Json.Read<InventorySnapshot>(Path.Combine(ws.StateDir, "inventory.json"));
        if (inv == null) r.Notes.Add("no inventory: mod config files and menus not searched - run 'concord extract'");
        else if (Want("config") || Want("mcmhelper") || Want("skyui"))
        {
            var mods = inv.ModsByName.Values.ToList();
            var noCatalog = 0;
            Parallel.ForEach(mods, rec =>
            {
                var cat = ModCatalog.Stored(Path.Combine(ws.CatalogDir, rec.Name, rec.EffectiveFingerprint + ".json"),
                    nameof(ModCatalog.Configs), nameof(ModCatalog.McmMenus));
                if (cat == null) { Interlocked.Increment(ref noCatalog); return; }
                if (Want("config"))
                    foreach (var c in cat.Configs.Where(c => c.Keys != null && !c.Path.StartsWith("mcm/") && !c.Path.Contains("/storageutildata/") &&
                                 !(SnFiles.Under(c.Path) && SnFiles.FileProblem(c.Path, v.Winner(Paths.Norm(c.Path))) != null)))
                        foreach (var k in c.Keys!)
                        {
                            var sc = Score(k.Key, query, exact);
                            if (sc < 0 || !c.Wins) continue; // the losing copies come in under the winner below
                            all.Add(ConfigMatch("config", rec.Name, c.Path, c.Format, k, sc, v, KeysOf, profile.Instance.MainIni));
                        }
                foreach (var m in cat.McmMenus)
                    foreach (var o in m.Options.Where(o => o.Kind is not ("header" or "text" or "empty")))
                    {
                        var id = o.Id ?? o.Text ?? o.RawText;
                        if (id == null) continue;
                        var sc = Math.Max(Score(id, query, exact), -1);
                        if (sc < 0 && o.Text != null && !exact && o.Text.Contains(query, StringComparison.OrdinalIgnoreCase)) sc = 3;
                        if (sc < 0) continue;
                        if (m.Source == "mcmhelper" && Want("mcmhelper")) all.Add(HelperMatch(rec.Name, m, o, sc, v, KeysOf));
                        else if (m.Source != "mcmhelper" && Want("skyui"))
                            all.Add(new SettingMatch("skyui", o.Id ?? o.Text ?? "?", rec.Name, null, null, o.Default, [],
                                $"menu '{m.DisplayName ?? m.Name}'{(o.Page != null ? $", page '{o.Page}'" : "")}: \"{o.Text}\" - a SkyUI menu keeps its value in the save " +
                                $"(set it in game, or with concord live apply)" + (o.Help != null ? $". Help: {Short(o.Help)}" : ""),
                                m.Script ?? m.Name, "mcm", o.Id ?? o.Text ?? "", sc));
                    }
            });
            r.Searched.Add($"{mods.Count - noCatalog} mod catalog(s): config files, MCM Helper and SkyUI menus" +
                           (noCatalog > 0 ? $" ({noCatalog} mod(s) without a current catalog - run 'concord extract')" : ""));
        }

        // 5. StorageUtil JSON settings (the winning copy, read from disk; overwrite included)
        if (Want("storageutil"))
        {
            var files = v.Files.Where(kv => kv.Key.StartsWith("skse/plugins/storageutildata/") && kv.Key.EndsWith(".json") &&
                                            (allJson || IsSettingsName(Path.GetFileName(kv.Key)))).ToList();
            foreach (var (rel, provs) in files)
            {
                var win = provs[^1];
                var keys = KeysOf(win, "json");
                if (keys == null) continue;
                foreach (var k in keys)
                {
                    // a JsonUtil file groups keys by type ("int": {...}): the key scripts read is without the group
                    var sc = Score(k.Key, query, exact) is var full and >= 0 ? full : Score(DeadKeys.ReadKey(k.Key), query, exact);
                    if (sc < 0) continue;
                    var copies = provs.Select(p => new SettingCopy(Label(p, rel), KeysOf(p, "json")?.FirstOrDefault(x => x.Key.Equals(k.Key, StringComparison.OrdinalIgnoreCase))?.Value,
                        ReferenceEquals(p, win))).ToList();
                    all.Add(new SettingMatch("storageutil", k.Key, win.Layer, k.Value, Label(win, rel), copies.FirstOrDefault()?.Value, copies, null,
                        rel, "json", k.Key, sc));
                }
            }
            r.Searched.Add($"StorageUtil JSON: {files.Count} {(allJson ? "file(s)" : "settings / config file(s)")} under SKSE\\Plugins\\StorageUtilData" +
                           (allJson ? "" : " (all_json for every JSON there)"));
        }

        // 6. GMST / GLOB records of the active plugins
        if (Want("gmst") || Want("glob"))
        {
            var order = VirtualData.ActivePluginsInOrder(profile, v);
            var forms = GameForms(ws, v, order, log, out var unread);
            foreach (var g in forms.GroupBy(f => (f.Form.Kind, f.Form.EditorId.ToLowerInvariant())))
            {
                var (kind, _) = g.Key;
                if (!Want(kind)) continue;
                var first = g.First().Form;
                var sc = Score(first.EditorId, query, exact);
                if (sc < 0) continue;
                var ordered = g.ToList(); // load order
                var win = ordered[^1];
                all.Add(new SettingMatch(kind, first.EditorId, win.Plugin, win.Form.Value, win.Plugin, ordered[0].Form.Value,
                    ordered.Select((x, i) => new SettingCopy(x.Plugin, x.Form.Value, i == ordered.Count - 1)).ToList(),
                    kind == "glob" ? $"global ({win.Form.Type}), FormID {win.Form.FormId:X8} in {win.Plugin}; a script or the console can change it in the save"
                        : first.Value.StartsWith("lstring", StringComparison.Ordinal) ? "the text sits in the plugin's string files" : null,
                    first.EditorId, kind, first.EditorId, sc));
            }
            r.Searched.Add($"GMST / GLOB: {order.Count} active plugin(s){(unread > 0 ? $" ({unread} unreadable or packed in an archive)" : "")}");
            // only when no plugin sets a matching game setting: beside an MCM or INI hit the note says nothing
            if (Want("gmst") && all.Count == 0)
                r.Notes.Add("a game setting no plugin sets has only its engine default, which no file holds (not shown)");
        }

        // one option on two MCM pages (or one file read twice) is one row: same source, setting, value and winning file
        var rows = all.GroupBy(m => (m.Source, m.Id.ToLowerInvariant(), m.Effective, m.From, m.Owner)).Select(g => g.First()).ToList();
        r.Matches = rows.OrderBy(m => m.Score).ThenBy(m => Array.IndexOf(Sources, m.Source)).ThenBy(m => m.Owner, Cmp).ThenBy(m => m.Id, Cmp).ToList();
        // 'settings change' takes the whole id, not the key alone
        if (r.Matches.FirstOrDefault() is { Source: "config" } nearest) r.Notes.Add($"to change it, its name is config:{nearest.Target}#{nearest.Id}");
        return r;
    }

    private static bool IsSettingsName(string name) =>
        new[] { "setting", "config", "option", "pref" }.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static string Label(Provider p, string rel) => p.Loose ? $"{p.Layer}: {rel}" : $"{p.Layer} [{Path.GetFileName(p.FullPath)}]: {rel}";

    private static string Short(string s) => (s.Length > 160 ? s[..160] + "…" : s).Replace("\r", " ").Replace("\n", " ");

    private static SettingMatch ConfigMatch(string source, string mod, string rel, string format, ConfigKey k, int score, VirtualData v,
        Func<Provider, string, List<ConfigKey>?> keysOf, string mainIni)
    {
        var provs = v.Files.TryGetValue(Paths.Norm(rel), out var l) ? l : [];
        var win = provs.Count > 0 ? provs[^1] : null;
        var copies = provs.Select(p => new SettingCopy(Label(p, rel),
            keysOf(p, format)?.FirstOrDefault(x => x.Key.Equals(k.Key, StringComparison.OrdinalIgnoreCase))?.Value,
            ReferenceEquals(p, win), p.Loose ? null : "packed: not read")).ToList();
        // the winning file read from disk: overwrite (a tool's or the game's own write) beats the mod's shipped copy
        var eff = win != null ? copies[^1].Value : k.Value;
        var help = k.Help != null ? Short(k.Help) : null;
        if (!rel.Contains('/') && format == "ini")
            help = "a plugin INI (Data root): the game reads it with its plugin, after " + mainIni + ", and it cannot change a SkyrimPrefs.ini " +
                   "setting - the gameini row shows what the engine uses" + (help != null ? ". " + help : "");
        return new SettingMatch(source, k.Key, mod, eff, win != null ? Label(win, rel) : mod, copies.FirstOrDefault()?.Value, copies,
            help, rel, format, k.Key, score);
    }

    private static SettingMatch HelperMatch(string mod, McmMenu m, McmOption o, int score, VirtualData v, Func<Provider, string, List<ConfigKey>?> keysOf)
    {
        // "fForwardOffset:Camera" -> [Camera] fForwardOffset in MCM\Config\<mod>\settings.ini (default) and MCM\Settings\<mod>.ini (yours)
        var key = o.Id != null && o.Id.Split(':') is [var k, var s] ? $"{s}.{k}" : o.Id ?? "";
        var user = m.HelperSettingsFile();
        var copies = new List<SettingCopy> { new($"{mod}: mcm/config/{m.Folder ?? m.Name}/settings.ini (default)", o.Default, false) };
        string? eff = o.Default, from = copies[0].File;
        if (v.Files.TryGetValue(user, out var provs))
            foreach (var p in provs)
            {
                var val = keysOf(p, "ini")?.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;
                if (val is { Length: > 0 } && o.Text != null && Secrets.Is(o.Text, val)) val = Secrets.Mask;
                copies.Add(new SettingCopy(Label(p, user), val, false));
                if (val != null && ReferenceEquals(p, provs[^1])) { eff = val; from = Label(p, user); }
            }
        copies = copies.Select(c => c with { Wins = c.File == from }).ToList();
        var help = $"menu '{m.Name}'{(o.Page != null ? $", page '{o.Page}'" : "")}: \"{o.Text}\"" +
                   (o.Min != null || o.Max != null ? $", range {o.Min}-{o.Max}" : "") + (o.Choices is { Count: > 0 } ch ? $", choices {string.Join(" / ", ch.Take(8))}" : "") +
                   (o.Help != null ? $". Help: {Short(o.Help)}" : "");
        return new SettingMatch("mcmhelper", o.Id ?? key, mod, eff, from, o.Default, copies, help, user, "ini", key, score) { Label = o.Text };
    }

    /// <summary>The game INI layers (GameInis.Read, the same resolution as 'report gameini'), with each label's full path.</summary>
    private sealed class IniState
    {
        public string Folder = "";
        public List<string> Files = [];
        public List<GameIniSetting> Settings = [];
        public Dictionary<string, string> Paths = new(Cmp);
    }

    private static IniState GameIniState(Workspace ws, Profile profile, VirtualData v, string? myGames)
    {
        var ctx = new MapContext
        {
            Ws = ws, Profile = profile, Data = v, Scripts = new ScriptStore(v),
            Inventory = new InventorySnapshot(profile.Name, "", 0, 0, 0, new(), []),
            Catalogs = new(Cmp),
            Plugins = Json.Read<List<PluginSummary>>(Path.Combine(ws.StateDir, "plugins.json")) ?? [],
            ScriptSummaries = [], Edges = [], HasRecords = false, Census = new(), Quests = [], Dialogue = [], Attachments = [],
            Unlinked = [], MissingFragments = [], FilesByMod = new(),
        };
        var state = GameInis.Read(ctx, myGames);
        var s = new IniState { Folder = state.Folder, Files = state.Files, Settings = state.Settings };
        foreach (var f in state.Files)
            if (f.IndexOf(": ", StringComparison.Ordinal) is var c and > 0) s.Paths[f[..c]] = f[(c + 2)..];
        return s;
    }

    // ------------------------------------------------------------------ GMST / GLOB cache

    private sealed record CachedForms(long Size, long Ticks, List<GameForm> Forms);

    /// <summary>Every GMST / GLOB of the active plugins, in load order, each with its plugin. Per-plugin results are
    /// cached in cache\game-forms.json by the file's size and time, so a later find reads only changed plugins.</summary>
    public static List<(string Plugin, GameForm Form)> GameForms(Workspace ws, VirtualData v, IReadOnlyList<string> order, RunLog log, out int unread)
    {
        var cacheFile = Path.Combine(ws.CacheDir, "game-forms.json");
        var cache = Json.Read<Dictionary<string, CachedForms>>(cacheFile) ?? new();
        var fresh = new ConcurrentDictionary<string, CachedForms>(Cmp);
        var bad = 0;
        Parallel.ForEach(order, p =>
        {
            var w = v.Winner(p);
            if (w is not { Loose: true }) { Interlocked.Increment(ref bad); return; }
            var fi = new FileInfo(w.FullPath);
            if (!fi.Exists) { Interlocked.Increment(ref bad); return; }
            var key = w.FullPath.ToLowerInvariant();
            if (cache.TryGetValue(key, out var c) && c.Size == fi.Length && c.Ticks == fi.LastWriteTimeUtc.Ticks) { fresh[key] = c; return; }
            try { fresh[key] = new CachedForms(fi.Length, fi.LastWriteTimeUtc.Ticks, EspGameForms.Read(w.FullPath)); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                Interlocked.Increment(ref bad);
                log.Warn($"{p}: GMST / GLOB not read ({e.Message})");
            }
        });
        unread = bad;
        try { Json.Write(cacheFile, fresh.ToDictionary(kv => kv.Key, kv => kv.Value)); }
        catch (IOException) { } // a cache: the next run reads the plugins again
        var list = new List<(string, GameForm)>();
        foreach (var p in order)
            if (v.Winner(p) is { Loose: true } w && fresh.TryGetValue(w.FullPath.ToLowerInvariant(), out var c))
                list.AddRange(c.Forms.Select(f => (p, f)));
        return list;
    }

    // ------------------------------------------------------------------ rendering

    public static string Render(SettingsFindResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Settings named \"{r.Query}\" ({r.Matches.Count})").AppendLine();
        sb.AppendLine($"Taken {r.Taken}. Searched:");
        foreach (var s in r.Searched) sb.AppendLine($"- {s}");
        foreach (var n in r.Notes) sb.AppendLine($"- note: {n}");
        foreach (var g in r.Matches.GroupBy(m => m.Source))
        {
            sb.AppendLine().AppendLine($"## {g.Key} ({g.Count()})");
            foreach (var m in g)
            {
                sb.AppendLine().AppendLine($"### {m.Id} ({m.Owner})");
                sb.AppendLine($"- effective: **{m.Effective ?? "(not in any file)"}**{(m.From != null ? $" from {m.From}" : "")}" +
                              (m.Default != null && m.Default != m.Effective ? $" (shipped / first: {m.Default})" : ""));
                foreach (var c in m.Copies) sb.AppendLine($"  - {(c.Wins ? "WINS " : "")}{c.File} = {c.Value ?? "-"}{(c.Note != null ? $" ({c.Note})" : "")}");
                if (m.Help != null) sb.AppendLine($"- {m.Help}");
                sb.AppendLine($"- change it: `concord settings set \"{m.Id}\" VALUE --source {m.Source}{(m.Source is "config" or "storageutil" ? $" --file \"{m.Target}\"" : "")}`" +
                              (m.Source == "skyui" ? " (not stageable: set it in game)" : ""));
            }
        }
        return sb.ToString();
    }

    public static string Line(SettingMatch m) =>
        $"[{m.Source}] {m.Id} = {m.Effective ?? "-"}  wins: {m.From ?? "-"}" +
        (m.Copies.Count > 1 ? $"  ({m.Copies.Count} copies)" : "") + (m.Source == "skyui" ? "  (in the save)" : "") +
        (m.Owner != m.From && m.Source is "config" or "mcmhelper" or "skyui" ? $"  [{m.Owner}]" : "");
}
