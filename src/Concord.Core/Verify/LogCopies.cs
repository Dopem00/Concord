using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One game session whose logs Concord kept: its folder name (the time SKSE wrote its log at that start,
/// yyyy-MM-dd_HH-mm-ss), the files copied (relative to the session's folder) and their size. Crashes: the crash logs among
/// them (their file names).</summary>
public sealed class KeptSession
{
    public string Id { get; set; } = "";
    public string Started { get; set; } = "";
    public List<string> Files { get; set; } = [];
    public List<string> Crashes { get; set; } = [];
    public long Bytes { get; set; }
    /// <summary>Files cut to their last part to stay under the cap (a Papyrus log of hundreds of MB), with their full size.</summary>
    public List<string> Cut { get; set; } = [];
}

/// <summary>What one 'keep' did.</summary>
public sealed record KeepResult(KeptSession? Copied, string Say, List<string> Removed, List<KeptSession> Sessions);

/// <summary>Log copies (0.2.1, ROADMAP quick win 3): after each game session Concord copies that session's crash logs,
/// skse64.log and the SKSE plugins' logs, and the Papyrus logs into the workspace's logs\&lt;session&gt; folder
/// (MO2\Concord\&lt;profile&gt;\logs), so the history survives the game overwriting its logs at the next start. Crashes reads
/// the kept crash logs too ("did it come back"), and copy for help says in how many of the kept sessions a crash happened.
/// A session is told by the time SKSE wrote its log at that game start; it is copied once, after the game has ended.
/// Size cap: the last N sessions and M MB (settings log-copies-sessions, log-copies-mb; 30 and 200 by default); the
/// oldest sessions go first, the newest always stays.</summary>
public static class LogCopies
{
    public const string SessionsSetting = "log-copies-sessions";
    public const string MbSetting = "log-copies-mb";
    public const int DefaultSessions = 30;
    public const int DefaultMb = 200;
    public const string IndexFile = "session.json";
    /// <summary>Files written up to this long before SKSE's log belong to the session too (the launcher, MO2's start).</summary>
    private static readonly TimeSpan Lead = TimeSpan.FromMinutes(5);

    /// <summary>The number settings Concord keeps beside the tool paths (concord tools set NAME N).</summary>
    public static readonly string[] NumberSettings = [SessionsSetting, MbSetting, LoggingCheck.StaleDaysSetting];

    public static string Dir(string workspaceRoot) => Path.Combine(workspaceRoot, "logs");

    /// <summary>The caps from the settings (defaults when unset or not a positive number).</summary>
    public static (int Sessions, long Bytes) Caps()
    {
        static int Num(string key, int fallback) => int.TryParse(Setup.ToolFinder.Remembered(key), out var n) && n > 0 ? n : fallback;
        return (Num(SessionsSetting, DefaultSessions), Num(MbSetting, DefaultMb) * 1024L * 1024L);
    }

    /// <summary>The kept sessions, oldest first.</summary>
    public static List<KeptSession> Sessions(string workspaceRoot)
    {
        var dir = Dir(workspaceRoot);
        if (!Directory.Exists(dir)) return [];
        return Directory.GetDirectories(dir).OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal)
            .Select(d => Json.Read<KeptSession>(Path.Combine(d, IndexFile))).Where(s => s != null).Select(s => s!).ToList();
    }

    /// <summary>The kept crash logs (full paths), oldest session first.</summary>
    public static List<string> CrashFiles(string workspaceRoot) =>
        Sessions(workspaceRoot).SelectMany(s => s.Crashes.Select(c => Path.Combine(Dir(workspaceRoot), s.Id, "crash", c))).Where(File.Exists).ToList();

    /// <summary>Copies the last game session's logs once, then applies the cap. gameRunning: the game is still running (the
    /// copy waits until it ends: its logs are still being written).</summary>
    public static KeepResult Keep(string workspaceRoot, string myGames, bool gameRunning, int maxSessions, long maxBytes)
    {
        var dir = Dir(workspaceRoot);
        var kept = Sessions(workspaceRoot);
        var skse = Path.Combine(myGames, "SKSE");
        var skseLog = GameLogs.SkseLog(myGames);
        if (gameRunning) return new(null, "the game is running: its logs are copied after it ends", [], kept);
        if (skseLog == null) return new(null, $"no SKSE log in {skse}: no game session to copy", [], kept);
        var started = File.GetLastWriteTime(skseLog);
        var id = started.ToString("yyyy-MM-dd_HH-mm-ss");
        if (kept.Any(s => s.Id == id)) return new(null, $"the last game session ({id}) is kept already", Cap(dir, kept, maxSessions, maxBytes), Sessions(workspaceRoot));
        var since = started - Lead;
        var to = Path.Combine(dir, id);
        var s = new KeptSession { Id = id, Started = started.ToString("s") };
        var perFile = Math.Max(1024 * 1024, maxBytes / 4);
        void Copy(string from, string rel)
        {
            var dest = Path.Combine(to, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var len = src.Length;
            if (len > perFile)
            {
                src.Seek(len - perFile, SeekOrigin.Begin);
                s.Cut.Add($"{rel} ({len / 1024 / 1024} MB, the last {perFile / 1024 / 1024} MB kept)");
            }
            using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write)) src.CopyTo(dst);
            s.Files.Add(rel.Replace('\\', '/'));
            s.Bytes += new FileInfo(dest).Length;
        }
        // the crash logs of this session (Crash Logger: SKSE\crash-<time>.log; Trainwreck: SKSE\Crashlogs\<time>.log)
        foreach (var f in CrashLogs.Files(skse).Where(f => (CrashLogs.NameTime(f) ?? File.GetLastWriteTime(f)) >= since))
        {
            Copy(f, Path.Combine("crash", Path.GetFileName(f)));
            s.Crashes.Add(Path.GetFileName(f));
        }
        // skse64.log and the SKSE plugins' logs written in this session
        foreach (var f in Directory.GetFiles(skse, "*.log").Where(f => !s.Crashes.Contains(Path.GetFileName(f)) && File.GetLastWriteTime(f) >= since))
            Copy(f, Path.Combine("skse", Path.GetFileName(f)));
        // the Papyrus logs of this session (Papyrus.0.log is the last game's; .1-.3 the ones before)
        var script = Path.Combine(myGames, "Logs", "Script");
        if (Directory.Exists(script))
            foreach (var f in Directory.GetFiles(script, "Papyrus.*.log").Where(f => File.GetLastWriteTime(f) >= since))
                Copy(f, Path.Combine("papyrus", Path.GetFileName(f)));
        Directory.CreateDirectory(to);
        Json.Write(Path.Combine(to, IndexFile), s);
        var removed = Cap(dir, [.. kept, s], maxSessions, maxBytes);
        return new(s, $"kept the game session of {started:yyyy-MM-dd HH:mm}: {s.Files.Count} logs ({Mb(s.Bytes)}), {s.Crashes.Count} crash log(s)", removed, Sessions(workspaceRoot));
    }

    /// <summary>The copied logs of a session that hold something like a password or a key: the copy stays as the game wrote it, and
    /// the player is told.</summary>
    public static List<string> HoldSecrets(string workspaceRoot, KeptSession s) => s.Files.Where(f =>
    {
        try { return File.ReadLines(Path.Combine(Dir(workspaceRoot), s.Id, f)).Any(l => Extract.Secrets.Hide(l) != l); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }).ToList();

    /// <summary>Removes the oldest sessions past the caps (the newest always stays); returns their ids.</summary>
    private static List<string> Cap(string dir, List<KeptSession> sessions, int maxSessions, long maxBytes)
    {
        var list = sessions.OrderBy(x => x.Id, StringComparer.Ordinal).ToList();
        var removed = new List<string>();
        while (list.Count > 1 && (list.Count > maxSessions || list.Sum(x => x.Bytes) > maxBytes))
        {
            var old = list[0];
            list.RemoveAt(0);
            // Concord's own copies: removed for good, the game's own logs are not touched
            try { Directory.Delete(Path.Combine(dir, old.Id), true); removed.Add(old.Id); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }

    /// <summary>The game is running (its logs are still being written).</summary>
    public static bool GameRunning() => Running();

    /// <summary>How GameRunning asks (the tests' sandboxes set it, so a game open on the test machine changes nothing).</summary>
    public static Func<bool> Running { get; set; } = () =>
        new[] { "SkyrimSE", "SkyrimVR", "SkyrimSELauncher" }.Any(n => System.Diagnostics.Process.GetProcessesByName(n).Length > 0);

    public static string Mb(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / 1024.0 / 1024.0:0.#} MB";
}
