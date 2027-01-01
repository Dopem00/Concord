using System.Text.RegularExpressions;

namespace Concord.Core.Extract;

/// <summary>What a config-format file IS, so only real settings reach the dossier as settings (the pre-Concord audit's
/// triage, made into rules; its manual review of 1,289 files is the check):
///   settings     - a file a person or a menu sets: a plugin's own ini / toml / json, MCM Helper settings, SkyrimNet config,
///                  a file the mod's DLL names, a file named like config / settings / options / profile
///   menu         - an MCM Helper menu definition (config.json; read as the menu itself)
///   distribution - SPID / KID / SkyPatcher / swap / description files (the dossier's distribution section)
///   translation  - strings and locale packs
///   tool-state   - written by a tool or the game: window layouts, caches, recordings, alignment profiles
///   data         - tables the mod reads (expressions, animation registrations, voice tables, road networks...)</summary>
public static class ConfigRoles
{
    private static readonly (string Role, Regex Pattern)[] PathRules =
    [
        // a user's or tool's copy of a config (Community Shaders reads SettingsUser.json, not settingsuser_before_x_1824.json
        // or settingsuser_tb_disabledatboot_1825.json): no plugin reads it, so it holds no live setting or key binding
        ("tool-state", R(@"[_\-. ](before|after|backup|bak|old|orig|original|copy|test|disabled\w*)([_\-. ][^/]*)?\.(json|ini|toml|ya?ml)$|" +
                         @" - copy( \(\d+\))?\.\w+$|\.(json|ini|toml|ya?ml)\.(bak|old|orig|backup)\w*$")),
        ("translation", R(@"translation|localization|locale_packs|strings(_\w\w)?\.json$|/lang/|/locales?/")),
        ("distribution", R(@"(_distr|_kid|_swap|_flm|_desc|_anio)\.ini$|/skypatcher/(?!.*skypatcher\.ini$)|_enb\.ini$")),
        ("tool-state", R(@"dotnetlib|shadercache/|parallaxgen_diff|pg_you_can_delete|asset-manifest|legacy-fingerprints|/pandora|^settings\.json$|" +
                         @"_imgui\.ini$|imgui\.ini$|/recordings/|animationprofile_\d+\.json$|startup_test_file|\.onnx\.json$|/logs?/|/cache/|" +
                         // a plugin's runtime state (a SkyrimNet add-on's prompt_state.json); Engine Fixes' volumes of
                         // mod-added sound categories (bSaveAddedSoundCategories writes EngineFixes_SNCT.ini while playing)
                         @"(^|/|_)state\.json$|enginefixes_snct\.ini$|" +
                         // files plugins rewrite at every launch (acceptance test 19 Dec): Seasons of the Sun's SkySync.json,
                         // SKSE Menu Framework's window config
                         @"(^|/)skysync\.json$|sksemenuframeworkmenuconfig\.json$")),
        ("menu", R(@"^mcm/config/[^/]+/config\.json$")),
        ("settings", R(@"^mcm/|^skse/plugins/skyrimnet/config/")),
        ("data", R(@"/customconsole/|^slanims/|^skse/plugins/skyrimnet/(?!config/)")),
        // a plugin's own settings file next to its DLL, a root ini / toml
        ("settings", R(@"^skse/plugins/[^/]+\.(ini|toml|ya?ml|json)$|^skse/[^/]+\.(ini|toml)$|^[^/]+\.(ini|toml)$")),
    ];

    // "dcurconfig.json", "profile1.json", "MCM-Unlocked_UserData.json",
    // "SettingsUser.json"; not "default.json" (a preset)
    private static readonly Regex SettingsName = R(@"(config|settings?|options?|prefs?|preferences|userdata|setup|mcm|profile)\d*\.\w+$|(config|settings)[_\-. u]");
    // a settings / config / profile folder ("DragonbornVoiceOver\settings\", "BeeingFemale\profile\")
    private static readonly Regex SettingsFolder = R(@"/(settings|config|configs|profiles?)/[^/]+$");

    /// <summary>A folder holding at least this many files of one extension is a data set, not settings.</summary>
    private const int DataFolder = 8;
    /// <summary>A file with more keys than this is a table (unless a rule above says it is settings).</summary>
    private const int TableKeys = 400;

    private static Regex R(string p) => new(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The role from the path alone (no key count, no DLL names): what the inventory can tell before extract.
    /// "settings" | "tool-state" | another role | null (decided by content).</summary>
    public static string? ByPath(string path)
    {
        var p = path.Replace('\\', '/').ToLowerInvariant();
        foreach (var (role, rx) in PathRules)
            if (rx.IsMatch(p)) return role;
        var name = Path.GetFileName(p);
        // "SettingsDefault.json", "ConfigUser.json": named settings first
        if (SettingsName.IsMatch(name) || SettingsFolder.IsMatch(p) || name.StartsWith("settings") || name.StartsWith("config")) return "settings";
        if (Path.GetFileNameWithoutExtension(p) == Path.GetFileName(Path.GetDirectoryName(p) ?? "")) return "settings";
        return Path.GetExtension(p) is ".ini" or ".toml" ? "settings" : null;
    }

    public static string Classify(string path, int keyCount, ISet<string> dllNamed, IReadOnlyDictionary<string, int> folderFiles)
    {
        var p = path.Replace('\\', '/').ToLowerInvariant();
        foreach (var (role, rx) in PathRules)
            if (rx.IsMatch(p)) return role;
        var name = Path.GetFileName(p);
        if (dllNamed.Contains(name)) return "settings";
        var folder = (Path.GetDirectoryName(p) ?? "").Replace('\\', '/') + "|" + Path.GetExtension(p);
        if (SettingsName.IsMatch(name) && keyCount <= TableKeys * 5) return "settings";
        if (SettingsFolder.IsMatch(p) && keyCount <= TableKeys * 5) return "settings";
        // a plugin's main file, named after its own folder ("SKSE\Plugins\HeelsFix\HeelsFix.json")
        if (Path.GetFileNameWithoutExtension(p) == Path.GetFileName(Path.GetDirectoryName(p) ?? "") && keyCount <= TableKeys) return "settings";
        // INI / TOML files are written to be edited by people (Beeing Female's addon INIs, shader feature INIs);
        // JSON / YAML in a folder of many alike files, or with hundreds of keys, are tables a mod reads
        var ext = Path.GetExtension(p);
        if (ext is ".ini" or ".toml" && keyCount <= TableKeys) return "settings";
        if (folderFiles.GetValueOrDefault(folder) >= DataFolder || keyCount > TableKeys) return "data";
        return "data";
    }

    /// <summary>Sets every config file's role in every catalog.</summary>
    public static void Apply(Dictionary<string, ModCatalog> catalogs)
    {
        foreach (var cat in catalogs.Values)
        {
            var dllNamed = cat.SksePlugins.SelectMany(d => d.SettingsFiles).Select(f => Path.GetFileName(f.Replace('\\', '/')).ToLowerInvariant())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var folders = cat.Configs.GroupBy(c => (Path.GetDirectoryName(c.Path.Replace('\\', '/').ToLowerInvariant()) ?? "").Replace('\\', '/') + "|" + Path.GetExtension(c.Path).ToLowerInvariant())
                .ToDictionary(g => g.Key, g => g.Count());
            cat.Configs = cat.Configs.Select(c => c with { Role = Classify(c.Path, c.KeyCount, dllNamed, folders) }).ToList();
        }
    }
}
