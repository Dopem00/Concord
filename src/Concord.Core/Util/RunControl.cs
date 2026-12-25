using System.Diagnostics;

namespace Concord.Core.Util;

/// <summary>A command stopped on purpose (the cancel file): finished steps keep their files, the rest did not run.</summary>
public sealed class StoppedException(string message) : OperationCanceledException(message);

/// <summary>A gentle stop for a long command (M15): a window (Concord Desktop) cannot send Ctrl+C to a child it started
/// without a console, so it writes &lt;workspace&gt;\gui\cancel. Every log line, progress line and houseCARL wait asks
/// Check(); the first one after the file appears throws StoppedException, which ends the command between items: the
/// workspace lock is released, houseCARL processes are disposed (their using / finally blocks), and the state files
/// already written stay whole (they are written atomically). A cancel file older than this process is left from an
/// earlier run and is ignored (the window removes it after a stopped run). The window writes the process id of the run
/// it stops ("pid N", a line for each when it stops two checks at once): another concord.exe on the same workspace (one an AI app runs through the MCP
/// server, a command line) ignores it. A file without that line stops every command of the workspace, as before (review
/// C43).</summary>
public static class Cancel
{
    /// <summary>The file asked for (set per command by the command line); CONCORD_CANCEL_FILE wins when set.</summary>
    public static string? File { get; set; }

    private static readonly DateTime Started = StartTime();
    private static long _next;
    private static volatile bool _seen;
    private static int _held;

    /// <summary>Until it is disposed a stop is not seen: for a step that must reach its end (ToolUpdate's switch).</summary>
    public static IDisposable Hold()
    {
        Interlocked.Increment(ref _held);
        return new Held();
    }

    private sealed class Held : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) Interlocked.Decrement(ref _held); }
    }

    private static DateTime StartTime()
    {
        try { using var p = Process.GetCurrentProcess(); return p.StartTime.ToUniversalTime(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return DateTime.UtcNow; }
    }

    /// <summary>The file in effect for this command, or null.</summary>
    public static string? Path => Environment.GetEnvironmentVariable("CONCORD_CANCEL_FILE") is { Length: > 0 } env ? env : File;

    /// <summary>The cancel file of a workspace.</summary>
    public static string FileFor(string workspaceRoot) => System.IO.Path.Combine(workspaceRoot, "gui", "cancel");

    /// <summary>Forgets a stop seen by an earlier command of this process (the MCP server and the tests run several).</summary>
    public static void Reset()
    {
        _seen = false;
        Interlocked.Exchange(ref _next, 0);
    }

    /// <summary>True once a stop was asked for this command (looked at no more than five times a second).</summary>
    public static bool Requested
    {
        get
        {
            if (Volatile.Read(ref _held) > 0) return false;
            if (_seen) return true;
            var now = Environment.TickCount64;
            if (now < Interlocked.Read(ref _next)) return false;
            Interlocked.Exchange(ref _next, now + 200);
            if (Path is not { } f) return false;
            try
            {
                var info = new FileInfo(f);
                if (info.Exists && info.LastWriteTimeUtc >= Started && ForThisProcess(f)) _seen = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return _seen;
        }
    }

    /// <summary>True when the cancel file names no process, or this one is among those it names.</summary>
    internal static bool ForThisProcess(string file, int? pid = null)
    {
        string text;
        try { text = System.IO.File.ReadAllText(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } // being replaced: read again next time
        var named = System.Text.RegularExpressions.Regex.Matches(text, @"^\s*pid (\d+)\s*$", System.Text.RegularExpressions.RegexOptions.Multiline);
        return named.Count == 0 || named.Any(m => int.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var n) && n == (pid ?? Environment.ProcessId));
    }

    public static void Check()
    {
        if (Requested) throw new StoppedException($"stopped: the cancel file {Path} asked this command to stop");
    }

    /// <summary>The stop inside e, when e is one or wraps one (a parallel step throws an AggregateException).</summary>
    public static StoppedException? Find(Exception? e) => e switch
    {
        StoppedException s => s,
        AggregateException a => a.Flatten().InnerExceptions.Select(Find).FirstOrDefault(x => x != null),
        { InnerException: { } inner } => Find(inner),
        _ => null,
    };
}

/// <summary>The one offline switch for every Nexus call (M17): CONCORD_OFFLINE=1 (the window sets it per child process),
/// --offline on the command line, or the window's Internet = Never (its settings.json), so a user who chose Never in the
/// window is offline from an AI app and the command line too (review C1). Internet = Ask or Allow changes nothing here.
/// Asked at the two places Concord reaches Nexus: NexusFacts.Collect (through houseCARL) and NexusLive.Http
/// (api.nexusmods.com directly), so a later caller of either is covered too.</summary>
public static class Offline
{
    /// <summary>Set for one command by --offline (the command line resets it per command).</summary>
    public static bool Forced { get; set; }

    public static bool On => Forced || Environment.GetEnvironmentVariable("CONCORD_OFFLINE") is { } v &&
        (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase))
        || WindowNever;

    /// <summary>The window's settings file (tests set their own; null = %LOCALAPPDATA%\Concord\gui\settings.json, the
    /// environment's LOCALAPPDATA first, as the window reads it).</summary>
    public static string? WindowSettingsPath { get; set; }

    public static string WindowSettingsFile => WindowSettingsPath ?? Path.Combine(UserFolders.LocalAppData(), "Concord", "gui", "settings.json");

    /// <summary>The window's Internet switch says "never". A missing or broken file, or any other value, is false (the
    /// window itself treats those as "ask"); a file that cannot be opened keeps the last value read, or counts as never.
    /// Read again whenever the file changes, so a long-running MCP server follows the switch.</summary>
    public static bool WindowNever
    {
        get
        {
            var path = WindowSettingsFile;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return false;
                var stamp = (path, info.LastWriteTimeUtc, info.Length);
                lock (CacheLock)
                {
                    if (_cached is { } c && c.Stamp == stamp) return c.Never;
                    var never = ReadNever(File.ReadAllText(path));
                    _cached = (stamp, never);
                    return never;
                }
            }
            // the file is there and cannot be read right now (another program holds it): the last value read, else offline -
            // a user who chose Never must not go online because of a lock (review S7)
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) 
            {
                lock (CacheLock) return _cached is not { } c || c.Stamp.Item1 != path || c.Never;
            }
        }
    }

    private static readonly object CacheLock = new();
    private static ((string, DateTime, long) Stamp, bool Never)? _cached;

    /// <summary>settings.json's "internet" is exactly "never" (the window writes the lower-case value).</summary>
    internal static bool ReadNever(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty("internet", out var i) && i.ValueKind == System.Text.Json.JsonValueKind.String &&
                   i.GetString() == "never";
        }
        catch (System.Text.Json.JsonException) { return false; }
    }
}
