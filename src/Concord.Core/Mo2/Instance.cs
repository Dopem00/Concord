namespace Concord.Core.Mo2;

/// <summary>One Mod Organizer 2 instance: the folder that holds ModOrganizer.ini. Read-only.</summary>
public sealed class Instance
{
    public string Path { get; }
    public string? GameName { get; }
    public string GamePath { get; }
    public bool IsVr =>
        (!string.IsNullOrEmpty(GamePath) && !File.Exists(System.IO.Path.Combine(GamePath, "SkyrimSE.exe")) && File.Exists(System.IO.Path.Combine(GamePath, "SkyrimVR.exe")))
        || (string.Equals(GameName?.Trim(), "Skyrim VR", StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrEmpty(GamePath) || !File.Exists(System.IO.Path.Combine(GamePath, "SkyrimSE.exe"))));
    /// <summary>The name of the main INI the game reads (Mod Organizer keeps it under this name too).</summary>
    public string MainIni => IsVr ? "SkyrimVR.ini" : "Skyrim.ini";
    /// <summary>The INI files for everything but SkyrimPrefs.ini's own settings, in the order the game applies them. Mod Organizer names
    /// SkyrimVR.ini and SkyrimPrefs.ini for Skyrim VR and no SkyrimCustom.ini (GameSkyrimVR::iniFiles).</summary>
    public string[] MainInis => IsVr ? [MainIni] : [MainIni, "SkyrimCustom.ini"];
    public string DataDir => System.IO.Path.Combine(GamePath, "Data");
    public string SelectedProfile { get; }
    public string ModsDir { get; }
    public string ProfilesDir { get; }
    public string OverwriteDir { get; }
    public string DownloadsDir { get; }

    public Instance(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        var iniPath = System.IO.Path.Combine(Path, "ModOrganizer.ini");
        if (!File.Exists(iniPath)) throw new FileNotFoundException($"not an MO2 instance (no ModOrganizer.ini): {Path}");
        var ini = IniFile.Load(iniPath);
        GameName = ini.Get("General", "gameName");
        GamePath = ini.Get("General", "gamePath") ?? "";
        SelectedProfile = ini.Get("General", "selected_profile") ?? "Default";
        var baseDir = ini.Get("Settings", "base_directory");
        if (string.IsNullOrEmpty(baseDir)) baseDir = Path;

        string Folder(string key, string fallback)
        {
            var v = ini.Get("Settings", key);
            v = string.IsNullOrEmpty(v) ? System.IO.Path.Combine(baseDir, fallback) : v.Replace("%BASE_DIR%", baseDir);
            return System.IO.Path.GetFullPath(v);
        }

        ModsDir = Folder("mod_directory", "mods");
        ProfilesDir = Folder("profiles_directory", "profiles");
        OverwriteDir = Folder("overwrite_directory", "overwrite");
        DownloadsDir = Folder("download_directory", "downloads");
    }

    public IReadOnlyList<string> ProfileNames() =>
        Directory.GetDirectories(ProfilesDir).Select(System.IO.Path.GetFileName).Where(n => n != null).Cast<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The non-portable MO2 instances of this Windows user (%LOCALAPPDATA%\ModOrganizer\&lt;game&gt;) and their
    /// profiles - what 'init' without --instance offers.</summary>
    public static List<(string Path, IReadOnlyList<string> Profiles)> FindLocal(string? root = null)
    {
        root ??= System.IO.Path.Combine(Util.UserFolders.LocalAppData(), "ModOrganizer");
        var list = new List<(string, IReadOnlyList<string>)>();
        if (!Directory.Exists(root)) return list;
        foreach (var dir in Directory.GetDirectories(root).Where(d => File.Exists(System.IO.Path.Combine(d, "ModOrganizer.ini"))).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var inst = new Instance(dir);
                list.Add((dir, Directory.Exists(inst.ProfilesDir) ? inst.ProfileNames() : []));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { list.Add((dir, [])); }
        }
        return list;
    }

    public Profile Profile(string? name = null, IEnumerable<string>? ignored = null, IEnumerable<string>? assumed = null) =>
        new(this, name ?? SelectedProfile, ignored, assumed);
}
