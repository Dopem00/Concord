using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Concord.Core.Mo2;

/// <summary>Which MO2 profile ran the game when a log was written - the SKSE log, the Papyrus log and crash logs say
/// nothing about it. MO2 writes one usvfs log per start (instance\logs\usvfs-&lt;UTC start&gt;.log); a game launched
/// through it hooks SkyrimSE.exe and maps the profile's plugins.txt (profiles\&lt;name&gt;\plugins.txt).</summary>
public static partial class Sessions
{
    /// <summary>One MO2 run: its usvfs log, when it started and was last written (UTC), the profile its game launch used
    /// (null when no game ran in it).</summary>
    public sealed record Session(string Log, DateTime StartedUtc, DateTime LastWriteUtc, string? Profile);

    private static readonly ConcurrentDictionary<(string, long, DateTime), Session> Cache = new();

    [GeneratedRegex(@"profiles[\\/]([^\\/\r\n]+)[\\/](?:plugins|loadorder)\.txt", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileRx();

    [GeneratedRegex(@"^usvfs-(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})\.log$", RegexOptions.IgnoreCase)]
    private static partial Regex NameRx();

    /// <summary>Every MO2 run with a usvfs log in the instance, oldest first.</summary>
    public static List<Session> All(string instancePath)
    {
        var dir = Path.Combine(instancePath, "logs");
        if (!Directory.Exists(dir)) return [];
        var list = new List<Session>();
        foreach (var path in Directory.GetFiles(dir, "usvfs-*.log"))
        {
            var m = NameRx().Match(Path.GetFileName(path));
            if (!m.Success || !DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var started)) continue;
            var fi = new FileInfo(path);
            list.Add(Cache.GetOrAdd((path, fi.Length, fi.LastWriteTimeUtc), _ => new Session(path, started, fi.LastWriteTimeUtc, Read(path))));
        }
        return list.OrderBy(s => s.StartedUtc).ToList();
    }

    /// <summary>The profile the game ran with when a log was last written at this time (UTC), or null when no MO2 run
    /// with a game launch covers it.</summary>
    public static string? ProfileAt(string instancePath, DateTime writtenUtc) =>
        All(instancePath).Where(s => s.Profile != null && s.StartedUtc <= writtenUtc && writtenUtc <= s.LastWriteUtc.AddMinutes(10))
            .OrderByDescending(s => s.StartedUtc).FirstOrDefault()?.Profile;

    /// <summary>A note when the session that wrote a log ran another profile than the workspace's; null when it ran the
    /// workspace's profile or MO2's logs do not say.</summary>
    public static string? Note(string instancePath, string workspaceProfile, string logFile, string what)
    {
        if (!File.Exists(logFile)) return null;
        var profile = ProfileAt(instancePath, File.GetLastWriteTimeUtc(logFile));
        return profile == null || profile.Equals(workspaceProfile, StringComparison.OrdinalIgnoreCase) ? null
            : $"{what} comes from a game session of the MO2 profile '{profile}', not this workspace's '{workspaceProfile}' - it describes that load order";
    }

    /// <summary>The profile named most often by the run's game launch (read shared: MO2 may still be writing it).</summary>
    private static string? Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var game = false;
            while (reader.ReadLine() is { } line)
            {
                if (!game && (line.Contains("SkyrimSE.exe", StringComparison.OrdinalIgnoreCase) || line.Contains("SkyrimVR.exe", StringComparison.OrdinalIgnoreCase)) && line.Contains("inithooks", StringComparison.OrdinalIgnoreCase))
                    game = true;
                if (line.IndexOf("profiles", StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (Match m in ProfileRx().Matches(line))
                    counts[m.Groups[1].Value] = counts.GetValueOrDefault(m.Groups[1].Value) + 1;
            }
            return game && counts.Count > 0 ? counts.MaxBy(kv => kv.Value).Key : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
