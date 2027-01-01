using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Mo2;

namespace Concord.Core.Map;

/// <summary>One game INI setting as the engine resolves it. Layers = every file that sets it, in the order the game
/// applies them; Applies = false where the game ignores that file's value (a plugin INI cannot change a SkyrimPrefs.ini
/// setting). Value / From = the value that wins and its file. PrefsOwned = a setting SkyrimPrefs.ini holds (the game's
/// own default SkyrimPrefs.ini, its quality presets, or the profile's SkyrimPrefs.ini list it). Default = the game's
/// own default (Skyrim_Default.ini, the default SkyrimPrefs.ini). Mentions = mod settings whose documentation names
/// this setting ("overrides bLoadDebugInformation in Skyrim.ini").</summary>
public sealed record GameIniSetting(string Section, string Key, string? Value, string? From, bool PrefsOwned, string? Default,
    List<GameIniValue> Layers, List<GameIniMention> Mentions, List<string> Notes)
{
    public string Id => $"{Section}.{Key}";
}

public sealed record GameIniValue(string File, string Value, bool Applies);

/// <summary>A mod setting documented as touching a game INI setting. Overrides = the documentation says it replaces it
/// (overrides / replaces / instead of / falls back to); otherwise it only mentions it.</summary>
public sealed record GameIniMention(string Mod, string File, string Key, string Value, bool Overrides, string Said);

public sealed class GameIniState
{
    /// <summary>Where the game reads Skyrim.ini / SkyrimPrefs.ini / SkyrimCustom.ini (Skyrim VR: SkyrimVR.ini / SkyrimPrefs.ini): the
    /// MO2 profile (local settings) or Documents\My Games\Skyrim Special Edition (Skyrim VR).</summary>
    public string Folder { get; set; } = "";
    /// <summary>Every file read, in the order the game applies them, with what it is.</summary>
    public List<string> Files { get; set; } = [];
    public List<GameIniSetting> Settings { get; set; } = [];
    /// <summary>What code found worth a look: values the game ignores, a stale SkyrimCustom.ini copy, plugin INIs that
    /// change the profile's values, mod settings that replace game settings at runtime.</summary>
    public List<string> Findings { get; set; } = [];
}

public static class GameInis
{
    public const string SheetMod = "Skyrim INIs (profile)";
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    // what the game writes for itself into SkyrimPrefs.ini - account ids, the GPU name, counters: state, not settings
    private static readonly HashSet<string> GameState = new(Cmp)
    {
        "Launcher.sD3DDevice", "Display.iScreenShotIndex", "General.uiMarketplaceUpdatedHash", "General.bFreebiesSeen",
        "General.bUpsellOwned", "Bethesda.net.uCreationsResolvedEnvironment",
    };
    private static readonly Regex OverrideWords = new(@"overrid|replac|instead of|fall(s)? back|ignored|takes precedence", RegexOptions.IgnoreCase);

    /// <summary>A line of [Bethesda.net], where the game keeps account numbers and names: none of it is shown. Only a switch is a setting
    /// there: players turn the Creations platform off with "bEnablePlatform=0". key: with or without its section.</summary>
    public static bool OfAccount(string? section, string? key, string? value) => "Bethesda.net".Equals(section, StringComparison.OrdinalIgnoreCase) &&
        !(value is "0" or "1" && key?[(key.LastIndexOf('.') + 1)..] is ['b' or 'B', >= 'A' and <= 'Z', ..]);

    /// <summary>A Bethesda INI as the game reads it: sections and keys case-insensitive, the first copy of a key wins,
    /// a ';' starts a comment.</summary>
    public static List<(string Section, string Key, string Value, bool Duplicate)> Parse(string path)
    {
        var list = new List<(string, string, string, bool)>();
        var seen = new HashSet<string>(Cmp);
        string? section = "";
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            // "[Display] ; note" is section Display (the IniLine rule); "[Unterminated" names no section: its keys are
            // left out rather than filed under a made-up one
            if (line[0] == '[') { section = Extract.IniLine.Parse(line) is { Kind: Extract.IniLineKind.Section } h ? h.Section : null; continue; }
            if (section == null) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..];
            if (value.IndexOf(';') is var sc and >= 0) value = value[..sc];
            value = value.Trim();
            list.Add((section, key, value.Length > 0 && (Extract.Secrets.Is(section + "." + key, value) || OfAccount(section, key, value)) ? Extract.Secrets.Mask : value, !seen.Add(section + "." + key)));
        }
        return list;
    }

    /// <summary>The profile has INIs of its own (MO2's "Use profile-specific Game INI Files").</summary>
    private static bool Local(Mo2.Profile profile) => File.Exists(Path.Combine(profile.Path, "settings.ini")) &&
        IniFile.Load(Path.Combine(profile.Path, "settings.ini")).Get("General", "LocalSettings") is "true";

    /// <summary>The folder of the INIs the game reads: the profile's, or the one in My Games.</summary>
    public static string FolderOf(Mo2.Profile profile, string? myGames = null) => Local(profile) ? profile.Path : myGames ?? Util.UserFolders.MyGames(profile.Instance);

    /// <param name="myGames">Documents\My Games\Skyrim Special Edition elsewhere (--my-games); a profile with local
    /// settings keeps its own INIs.</param>
    public static GameIniState Read(MapContext ctx, string? myGames = null)
    {
        var state = new GameIniState();
        var profile = ctx.Profile;
        var local = Local(profile);
        var mainIni = profile.Instance.MainIni;
        state.Folder = FolderOf(profile, myGames);
        string? In(string folder, string name) => Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.ini").FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase))
            : null;

        // the game's own defaults and the settings SkyrimPrefs.ini holds (its default file and quality presets)
        var game = profile.Instance.GamePath;
        var defaults = new Dictionary<string, string>(Cmp);
        var prefsOwned = new HashSet<string>(Cmp);
        foreach (var (file, prefs) in new[] { (In(game, "Skyrim_Default.ini"), false), (In(Path.Combine(game, "Skyrim"), "SkyrimPrefs.ini"), true) })
            if (file != null)
                foreach (var (s, k, v, dup) in Parse(file))
                {
                    if (!dup) defaults.TryAdd($"{s}.{k}", v);
                    if (prefs) prefsOwned.Add($"{s}.{k}");
                }
        foreach (var preset in new[] { "Low.ini", "Medium.ini", "High.ini", "Ultra.ini" })
            if (In(game, preset) is { } p)
                foreach (var (s, k, _, _) in Parse(p)) prefsOwned.Add($"{s}.{k}");

        // the files in the order the game applies them; a plugin INI loads with its plugin
        var layers = new List<(string Label, string Path, string Kind)>();
        if (In(state.Folder, mainIni) is { } skyrim) layers.Add((mainIni, skyrim, "main"));
        if (In(state.Folder, "SkyrimCustom.ini") is { } custom)
            if (profile.Instance.MainInis.Contains("SkyrimCustom.ini")) layers.Add(("SkyrimCustom.ini", custom, "custom"));
            else state.Findings.Add($"SkyrimCustom.ini is there too, but Mod Organizer names only {mainIni} and SkyrimPrefs.ini for this game: Concord leaves it out");
        foreach (var pl in ctx.Plugins.Where(p => p.Active))
        {
            var rel = Path.GetFileNameWithoutExtension(pl.Name) + ".ini";
            if (ctx.Data.Winner(rel) is not { } w) continue;
            if (!w.Loose) { state.Findings.Add($"plugin INI {rel} ({w.Layer}) is packed in {w.Archive} - not read"); continue; }
            layers.Add(($"{Path.GetFileName(w.FullPath)} (plugin INI, {w.Layer})", w.FullPath, "plugin"));
        }
        var prefsFile = In(state.Folder, "SkyrimPrefs.ini");
        if (prefsFile != null) layers.Add(("SkyrimPrefs.ini", prefsFile, "prefs"));
        // MO2 fills a local-settings profile's INIs from the game on its next start: none yet = a profile never started
        if (local && In(state.Folder, mainIni) == null && prefsFile == null)
            state.Findings.Add("the profile uses its own INIs (LocalSettings=true) but has none yet - start the game once from MO2 " +
                               "with this profile (MO2 copies them in), or turn LocalSettings off in the profile's settings");
        // MO2 merges the enabled mods' INI Tweaks into the profile's initweaks.ini but never applies that file to the game
        // (MO2 issue #215, a leftover of MO1; Grok p384): not a layer, only said when it sets something
        if (In(profile.Path, "initweaks.ini") is { } tweaks && Parse(tweaks).Count(e => !e.Duplicate) is var tweaked and > 0)
            state.Findings.Add($"initweaks.ini (MO2 INI Tweaks) sets {tweaked} setting(s), but MO2 does not apply INI Tweaks to the game - " +
                               $"they are not in effect; set them in {mainIni} / SkyrimPrefs.ini instead");
        state.Files = layers.Select(l => $"{l.Label}: {l.Path}").ToList();
        if (prefsFile != null) foreach (var (s, k, _, _) in Parse(prefsFile)) prefsOwned.Add($"{s}.{k}");

        // every setting through every layer
        var settings = new Dictionary<string, (string Section, string Key, List<GameIniValue> Values, List<string> Notes)>(Cmp);
        var parsed = layers.Select(l => (l.Label, l.Kind, Entries: Parse(l.Path))).ToList();
        foreach (var (label, kind, entries) in parsed)
            foreach (var (s, k, v, dup) in entries)
            {
                var id = $"{s}.{k}";
                if (!settings.TryGetValue(id, out var e)) settings[id] = e = (s, k, [], []);
                if (dup) { e.Notes.Add($"set twice in {label}; the game uses the first ({e.Values.LastOrDefault(x => x.File == label)?.Value})"); continue; }
                var applies = kind switch
                {
                    "plugin" => !prefsOwned.Contains(id),   // a plugin INI cannot change a SkyrimPrefs.ini setting
                    _ => true,
                };
                e.Values.Add(new GameIniValue(label, v, applies));
            }

        // mod settings whose documentation names a game setting (only names long enough to be specific)
        var mentions = new Dictionary<string, List<GameIniMention>>(Cmp);
        var keyOf = settings.Values.Where(x => x.Key.Length >= 8).GroupBy(x => x.Key, Cmp)
            .ToDictionary(g => g.Key, g => g.Select(x => $"{x.Section}.{x.Key}").ToList(), Cmp);
        var named = new Regex(@"(?<![\w])(" + string.Join("|", keyOf.Keys.OrderByDescending(n => n.Length).Select(Regex.Escape)) + @")(?![\w])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // settings files in folders only: a .ini at the Data root is a plugin INI, one of the layers above
        foreach (var (mod, cat) in keyOf.Count > 0 ? ctx.Catalogs : [])
            foreach (var c in cat.Configs.Where(c => c.Wins && c.Keys != null && c.Path.Contains('/')))
                foreach (var k in c.Keys!.Where(k => k.Help != null))
                    foreach (var hit in named.Matches(k.Help!).Cast<Match>().DistinctBy(h => h.Value.ToLowerInvariant()))
                    {
                        if (k.Key.EndsWith(hit.Value, StringComparison.OrdinalIgnoreCase)) continue;   // the same setting, listed again
                        var text = k.Help!.Replace("\r", " ").Replace("\n", " ");
                        var from = Math.Max(0, hit.Index - 100);
                        if (from > 0 && text.IndexOf(' ', from) is var sp and > 0 && sp < hit.Index) from = sp + 1;   // start on a word
                        var said = (from > 0 ? "…" : "") + text[from..Math.Min(text.Length, from + 220)] + (from + 220 < text.Length ? "…" : "");
                        var m = new GameIniMention(mod, c.Path, k.Key, k.Value, OverrideWords.IsMatch(k.Help!), said);
                        foreach (var id in keyOf[hit.Value])
                            (mentions.TryGetValue(id, out var l) ? l : mentions[id] = []).Add(m);
                    }

        foreach (var (id, (section, key, values, notes)) in settings.OrderBy(kv => kv.Key, Cmp))
        {
            var owned = prefsOwned.Contains(id);
            var winner = values.LastOrDefault(v => v.Applies);
            foreach (var v in values.Where(v => !v.Applies))
                notes.Add($"{v.File} sets {v.Value}, but a plugin INI cannot change a SkyrimPrefs.ini setting - ignored");
            // Skyrim.ini / SkyrimCustom.ini hold a setting SkyrimPrefs.ini also sets: the SkyrimPrefs.ini value wins
            if (owned && values.Any(v => v.File == "SkyrimPrefs.ini") && values.FirstOrDefault(v => v.File == mainIni || v.File == "SkyrimCustom.ini") is { } shadow &&
                !Same(values.First(v => v.File == "SkyrimPrefs.ini").Value, shadow.Value))
                notes.Add($"{shadow.File} sets {shadow.Value}, but SkyrimPrefs.ini holds this setting ({values.First(v => v.File == "SkyrimPrefs.ini").Value}) - that value wins");
            if (values.Any(v => v.File == "SkyrimCustom.ini") && values.FirstOrDefault(v => v.File.Contains("plugin INI") && v.Applies) is { } pi &&
                !Same(pi.Value, values.First(v => v.File == "SkyrimCustom.ini").Value))
                notes.Add($"SkyrimCustom.ini and {pi.File} both set it; which of the two the game applies last is not documented");
            var ms = mentions.GetValueOrDefault(id) ?? [];
            foreach (var m in ms.Where(m => m.Overrides))
                notes.Add($"{m.Mod}: {m.File} [{m.Key}] = {m.Value} says it replaces this at run time");
            state.Settings.Add(new GameIniSetting(section, key, GameState.Contains(id) || OfAccount(section, key, winner?.Value) ? null : winner?.Value,
                winner?.File, owned, defaults.GetValueOrDefault(id), values, ms, notes));
        }

        // findings across settings
        var main = parsed.FirstOrDefault(p => p.Kind == "main").Entries;
        var cust = parsed.FirstOrDefault(p => p.Kind == "custom").Entries;
        if (main != null && cust != null)
        {
            var mainSet = main.Where(e => !e.Duplicate).ToDictionary(e => $"{e.Section}.{e.Key}", e => e.Value, Cmp);
            var same = cust.Count(e => !e.Duplicate && mainSet.TryGetValue($"{e.Section}.{e.Key}", out var v) && v == e.Value);
            if (same > 0 && same >= mainSet.Count * 0.8)
                state.Findings.Add($"SkyrimCustom.ini repeats {same} of Skyrim.ini's {mainSet.Count} settings with the same values: an edit made to " +
                                   "Skyrim.ini alone (a tool, BethINI) does not take effect for those - SkyrimCustom.ini overrides it");
        }
        foreach (var s in state.Settings)
            foreach (var n in s.Notes.Where(n => n.Contains("ignored") || n.Contains("that value wins") || n.Contains("not documented")))
                state.Findings.Add($"[{s.Section}] {s.Key}: {n}");
        foreach (var s in state.Settings.Where(s => s.Layers.Any(l => l.File.Contains("plugin INI") && l.Applies) && s.From?.Contains("plugin INI") == true &&
                                                    s.Layers.All(l => l.File != "SkyrimCustom.ini") &&   // with SkyrimCustom.ini too, the order is not documented (noted above)
                                                    s.Layers.FirstOrDefault(l => l.File == mainIni) is { } before && !Same(before.Value, s.Value!)))
            state.Findings.Add($"[{s.Section}] {s.Key}: {s.From} changes the profile's {s.Layers.First(l => l.File == mainIni).Value} to {s.Value}");
        foreach (var s in state.Settings)
            foreach (var m in s.Mentions.Where(m => m.Overrides).DistinctBy(m => (m.Mod, m.Key)))
                state.Findings.Add($"[{s.Section}] {s.Key}: {m.Mod} {m.File} [{m.Key}] = {m.Value} replaces it at run time - \"{m.Said}\"");
        state.Findings = state.Findings.Distinct().ToList();
        return state;
    }

    /// <summary>The settings sheet rows (stage S6): every game INI setting the profile or a plugin INI sets, filed under
    /// the file that should hold it (SkyrimPrefs.ini for the settings it owns, else the game's main INI). The profile's own values
    /// are the user's. Game-written state (account ids, the GPU name, counters) is left out.</summary>
    public static IEnumerable<SettingRow> Rows(MapContext ctx, GameIniState? state = null)
    {
        state ??= Read(ctx);
        var mainIni = ctx.Profile.Instance.MainIni;
        foreach (var s in state.Settings)
        {
            if (s.Value == null || s.From == null) continue;
            var file = s.PrefsOwned ? "SkyrimPrefs.ini" : mainIni;
            // the user's own value: the profile's, unless it is just the game's default
            var user = s.Layers.LastOrDefault(l => l.Applies && (l.File == mainIni || l.File is "SkyrimCustom.ini" or "SkyrimPrefs.ini"));
            if (user != null && s.Default != null && Same(user.Value, s.Default)) user = null;
            var notes = new List<string>(s.Notes);
            foreach (var m in s.Mentions.Where(m => !m.Overrides).Take(3)) notes.Add($"{m.Mod} {m.File} [{m.Key}] mentions it");
            yield return new SettingRow($"gameini:{file}#{s.Id}", SheetMod, "gameini", file, $"Game INI: {file}", s.Section, null,
                s.Key, null, 0, null, "value", null, s.Default, null, null, null, null, file, s.Id, s.Value, s.From,
                user?.Value, user?.File, s.Default, notes.Count > 0 ? string.Join("; ", notes) : null);
        }
    }

    /// <summary>Equal as the game reads them: 0.0000 = 0.0 = 0.</summary>
    private static bool Same(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase) ||
        double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) &&
        double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) && x == y;

    public static string Render(GameIniState state)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Game INIs");
        sb.AppendLine();
        sb.AppendLine($"Read from {state.Folder}. Files in the order the game applies them (later wins; SkyrimPrefs.ini only for the " +
                      "settings it holds; a plugin INI cannot change those; MO2's INI Tweaks win over all):");
        foreach (var f in state.Files) sb.AppendLine($"- {f}");
        sb.AppendLine();
        sb.AppendLine($"{state.Settings.Count} settings ({state.Settings.Count(s => s.PrefsOwned)} held by SkyrimPrefs.ini); " +
                      $"{state.Settings.Count(s => s.From?.Contains("plugin INI") == true)} come from a plugin INI; " +
                      $"{state.Settings.Count(s => s.Mentions.Count > 0)} named in a mod's settings documentation.");
        sb.AppendLine();
        sb.AppendLine("## Findings");
        foreach (var f in state.Findings) sb.AppendLine($"- {f}");
        if (state.Findings.Count == 0) sb.AppendLine("- none");
        foreach (var g in state.Settings.Where(s => s.Value != null).GroupBy(s => s.From))
        {
            sb.AppendLine().AppendLine($"## {g.Key} ({g.Count()})");
            foreach (var s in g)
                sb.AppendLine($"- [{s.Section}] {s.Key} = {s.Value}{(s.Default != null && !Same(s.Default, s.Value) ? $" (game default {s.Default})" : "")}" +
                              (s.Notes.Count > 0 ? " - " + string.Join("; ", s.Notes) : ""));
        }
        return sb.ToString();
    }
}
