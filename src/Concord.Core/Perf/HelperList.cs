using System.Text.Json;
using Concord.Core.Util;

namespace Concord.Core.Perf;

public sealed class HelperEntry
{
    public string Name { get; set; } = "";
    public string Why { get; set; } = "";
    /// <summary>Runs as a service or another account: moved only with --elevated.</summary>
    public bool System { get; set; }
}

/// <summary>rules\perf-helpers.json, or the user's copy in %LOCALAPPDATA%\Concord\perf-helpers.json when there is one: the
/// games performance mode watches for and the helper programs it may move to the slow cores. Nothing off the list is
/// touched, and Windows' own processes are refused even when someone lists them.</summary>
public sealed class HelperList
{
    public List<string> Games { get; set; } = [];
    public List<HelperEntry> Helpers { get; set; } = [];

    /// <summary>Where the list was read from (shown by perf status).</summary>
    public string Source { get; set; } = "";

    /// <summary>Windows itself: never moved, whatever a list says (a slow-core csrss or dwm would stutter the whole desktop).</summary>
    public static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost", "audiodg", "MsMpEng", "NisSrv", "SecurityHealthService", "explorer",
        "sihost", "ctfmon", "conhost", "taskhostw", "RuntimeBroker", "spoolsv", "WmiPrvSE", "dllhost", "LsaIso", "vmmem", "vmcompute",
    };

    public static string UserFile => Path.Combine(UserFolders.LocalAppData(), "Concord", "perf-helpers.json");

    public static string ShippedFile => Path.Combine(Map.Rules.Dir(), "perf-helpers.json");

    /// <summary>The user's copy first, else the shipped list; a list with neither file is empty (perf status says so).</summary>
    public static HelperList Load(string? path = null)
    {
        path ??= File.Exists(UserFile) ? UserFile : ShippedFile;
        if (!File.Exists(path)) return new HelperList { Source = $"{path} (missing)" };
        HelperList list;
        try { list = JsonSerializer.Deserialize<HelperList>(File.ReadAllText(path), Json.Options) ?? new HelperList(); }
        catch (JsonException e) { throw new InvalidDataException($"{path}: not a valid helper list ({e.Message})"); }
        list.Source = path;
        list.Helpers = list.Helpers.Where(h => h.Name.Trim().Length > 0).ToList();
        foreach (var h in list.Helpers) h.Name = Strip(h.Name);
        list.Games = list.Games.Select(Strip).Where(g => g.Length > 0).ToList();
        if (list.Games.Count == 0) list.Games = ["SkyrimSE"];
        return list;
    }

    private static string Strip(string name) =>
        name.Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Trim()[..^4] : name.Trim();

    /// <summary>The list's entry for a process name, or null (not on the list, or one of Windows' own).</summary>
    public HelperEntry? Match(string processName) =>
        Never.Contains(processName) ? null : Helpers.FirstOrDefault(h => h.Name.Equals(processName, StringComparison.OrdinalIgnoreCase));

    public bool IsGame(string processName) => Games.Any(g => g.Equals(processName, StringComparison.OrdinalIgnoreCase));
}
