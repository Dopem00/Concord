namespace Concord.TestSupport;

/// <summary>The fence around every test run. On 25 Dec 2026 a test deleted the ffmpeg.exe of this PC's owner: its stand-in for the
/// start check deleted each program it was given, and Concord had found the real one on PATH. So a test run, and every
/// program it starts, gets a PATH with Windows and .NET only and user folders of its own.</summary>
public static class Fence
{
    /// <summary>The temp folder that stands for the user's own folders.</summary>
    public static string Home { get; private set; } = "";

    /// <summary>python.exe as the PC has it, for the one test that runs a script of this repository; null = none.</summary>
    public static string? Python { get; private set; }

    /// <summary>These name a real program, list or folder: gone for the whole run.</summary>
    public static readonly string[] Emptied =
    [
        "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CONCORD_WORKSPACE", "CONCORD_CATALOG_DIR", "CONCORD_EXE", "CONCORD_RESAVER", "CONCORD_XEDIT", "CONCORD_WHAM",
        "CONCORD_PITFALLS", "CONCORD_SKYRIMDIAG", "CONCORD_COMPANION_DLL", "CONCORD_HOUSECARL", "HOUSECARL_DATA_DIR", "HouseCarl__Mo2InstanceDir",
    ];

    /// <summary>First thing in Main; home = a new temp folder. Programs a test starts inherit all of it.</summary>
    public static void Up(string home)
    {
        Home = Path.GetFullPath(home);
        // Windows' own stand-in for Python (WindowsApps, 0 bytes) only opens the Store
        Python = (Var("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Path.IsPathFullyQualified)
            .Select(d => new FileInfo(Path.Combine(d, "python.exe"))).FirstOrDefault(f => f.Exists && f.Length > 0)?.FullName;
        // the round trip somebody asks for with CONCORD_LINKFIX_SCRATCH runs with the houseCARL they name
        var asked = Var("CONCORD_LINKFIX_SCRATCH") is { Length: > 0 };
        foreach (var name in Emptied.Where(n => !(asked && n is "CONCORD_HOUSECARL" or "HOUSECARL_DATA_DIR"))) Set(name, null);
        Set("LOCALAPPDATA", Path.Combine(Home, "AppData", "Local"));
        Set("APPDATA", Path.Combine(Home, "AppData", "Roaming"));
        Set("USERPROFILE", Home);
        Set("CONCORD_DOCUMENTS", Path.Combine(Home, "Documents"));
        Set("PATH", string.Join(';', Folders()));
    }

    /// <summary>What is on PATH inside the fence.</summary>
    private static List<string> Folders()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var system = Path.Combine(windows, "System32");
        List<string> dirs = [system, windows, Path.Combine(system, "Wbem"), Path.Combine(system, "WindowsPowerShell", "v1.0")];
        var host = Environment.ProcessPath is { } p && Path.GetFileName(p).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(p) : null;
        dirs.AddRange(new[] { host, Var("DOTNET_ROOT"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet") }
            .OfType<string>().Where(d => File.Exists(Path.Combine(d, "dotnet.exe"))));
        return [.. dirs.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>What is wrong with the fence right now; empty = it holds.</summary>
    public static List<string> Gaps()
    {
        var gaps = new List<string>();
        if (Home.Length == 0) gaps.Add("Fence.Up was not called");
        foreach (var name in new[] { "LOCALAPPDATA", "APPDATA", "USERPROFILE", "CONCORD_DOCUMENTS" })
            if (Var(name) is not { Length: > 0 } dir || !Inside(Home, dir, itself: true)) gaps.Add($"{name} is {Var(name) ?? "empty"}, not in {Home}");
        gaps.AddRange((Var("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Except(Folders(), StringComparer.OrdinalIgnoreCase).Select(d => $"PATH holds {d}"));
        gaps.AddRange(Emptied.Where(n => Var(n) is { Length: > 0 }).Select(n => $"{n} is {Var(n)}"));
        return gaps;
    }

    // ---------- stand-ins that delete or move what Concord gives them ----------

    private static readonly List<string> Broken = [];

    /// <summary>For a stand-in: this path is the test's own, below its folder and reached through no link. Anything else throws,
    /// and the test is red even when Concord's code catches that. orHome: what lies in the run's made-up user folders is fine too.</summary>
    public static string Own(string root, string path, bool orHome = false)
    {
        if (Inside(root, path) || (orHome && Home.Length > 0 && Inside(Home, path))) return path;
        lock (Broken) Broken.Add(path);
        throw new InvalidOperationException($"a stand-in was given {path}, which is not in the test's own folder {root}: nothing was touched");
    }

    /// <summary>What Windows' Recycle Bin is in a test: gone for good, but only below root.</summary>
    public static void Recycle(string root, string path) => Directory.Delete(Own(root, path), true);

    /// <summary>The paths stand-ins refused since the last call.</summary>
    public static List<string> Refused()
    {
        lock (Broken) { List<string> r = [.. Broken]; Broken.Clear(); return r; }
    }

    private static bool Inside(string root, string path, bool itself = false)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase)) return itself;
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
        for (var d = Path.GetDirectoryName(path); d != null && d.Length > root.Length; d = Path.GetDirectoryName(d))
            if (new DirectoryInfo(d) is { Exists: true } i && i.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        return true;
    }

    private static string? Var(string name) => Environment.GetEnvironmentVariable(name);
    private static void Set(string name, string? value) => Environment.SetEnvironmentVariable(name, value);
}
