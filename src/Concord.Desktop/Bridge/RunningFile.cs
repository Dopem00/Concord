using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Concord.Desktop.Bridge;

/// <summary>A check the window started, as &lt;workspace&gt;\gui\running.json holds it (DESIGN 8, "Running pid in the
/// workspace"): the window's own file, outside state\ and outside Concord's lock. The next start of the window finds a
/// check that outlived it, shows it and can stop it; a reused pid is never taken for it (the start time must match). The
/// plugin check has a file of its own (running-plugins.json), because quick checks run beside it.</summary>
public sealed record RunningInfo
{
    public required string RunId { get; init; }
    public required int Pid { get; init; }
    /// <summary>The process start time, UTC ticks (Process.StartTime).</summary>
    public required long StartTicks { get; init; }
    public required List<string> Argv { get; init; }
    public List<string> Steps { get; init; } = [];
    public string? Step { get; init; }
    public required string Started { get; init; }
    /// <summary>Set when the file moves to gui\finished\: how it ended, when the window knows.</summary>
    public string? Outcome { get; init; }
    public int? Code { get; init; }
    public string? Ended { get; init; }
}

public static class RunningFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string PathFor(string workspaceRoot, bool plugins = false) => Path.Combine(workspaceRoot, "gui", plugins ? "running-plugins.json" : "running.json");
    private static string PathFor(string workspaceRoot, RunningInfo info) => PathFor(workspaceRoot, CommandPolicy.IsPluginCheck(info.Argv));
    public static string FinishedDir(string workspaceRoot) => Path.Combine(workspaceRoot, "gui", "finished");

    public static void Write(string workspaceRoot, RunningInfo info) => FileUtil.WriteAtomic(PathFor(workspaceRoot, info), JsonSerializer.Serialize(info with { Argv = Kept(info.Argv) }, Options));

    /// <summary>A command line as the window's own files keep it. What the user typed as a setting's value is left out: Concord refuses
    /// a password only after this is written. The process gets the real one. The word in its place is the one Concord never
    /// writes into a file.</summary>
    internal static List<string> Kept(IReadOnlyList<string> argv) => [.. argv.Select((a, i) => Typed(argv, i) is { } value ? a[..^value.Length] + "<secret>" : a)];

    /// <summary>The value typed at this place of a command line: all of what follows --value ("settings change"), and what stands behind
    /// the name in --set KEY=VALUE ("redo add"). Null: none is there.</summary>
    internal static string? Typed(IReadOnlyList<string> argv, int i) => i == 0 ? null : argv[i - 1] switch
    {
        "--value" => argv[i],
        "--set" => argv[i][(argv[i].IndexOf('=') + 1)..],
        _ => null,
    };

    public static RunningInfo? Read(string workspaceRoot, bool plugins = false)
    {
        try { return JsonSerializer.Deserialize<RunningInfo>(File.ReadAllText(PathFor(workspaceRoot, plugins)), Options); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>What the file of this run says, or null when no file names it (any more).</summary>
    public static RunningInfo? Of(string workspaceRoot, string runId) =>
        new[] { false, true }.Select(p => Read(workspaceRoot, p)).FirstOrDefault(i => i?.RunId == runId);

    /// <summary>Moves running.json to gui\finished\&lt;yyyyMMdd-HHmmss&gt;-&lt;pid&gt;.json with how it ended (null: not known,
    /// it ended while no window watched; the run folder's log tells).</summary>
    public static void Finish(string workspaceRoot, RunningInfo info, string? outcome, int? code)
    {
        var done = info with { Argv = Kept(info.Argv), Outcome = outcome ?? "ended-unwatched", Code = code, Ended = DateTime.Now.ToString("s") };
        var dir = FinishedDir(workspaceRoot);
        var target = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{info.Pid}.json");
        FileUtil.WriteAtomic(target, JsonSerializer.Serialize(done, Options));
        try { File.Delete(PathFor(workspaceRoot, info)); } catch (IOException) { }
    }

    /// <summary>True when the pid is alive and is the same process (same start time).</summary>
    public static bool IsAlive(RunningInfo info) => Find(info) is { } p && Dispose(p, true);

    /// <summary>The live process of a running.json, or null when it ended or its pid now belongs to another process.</summary>
    public static Process? Find(RunningInfo info)
    {
        Process p;
        try { p = Process.GetProcessById(info.Pid); }
        catch (ArgumentException) { return null; }
        try
        {
            if (!p.HasExited && p.StartTime.ToUniversalTime().Ticks == info.StartTicks) return p;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        p.Dispose();
        return null;
    }

    private static bool Dispose(Process p, bool value) { p.Dispose(); return value; }

    /// <summary>The window starts: a running.json whose process is gone moves to finished\ (Grok round 2); one whose
    /// process lives is returned, to show on Running and to stop.</summary>
    public static RunningInfo? Adopt(string workspaceRoot, bool plugins = false, Func<RunningInfo, string?>? outcome = null)
    {
        if (Read(workspaceRoot, plugins) is not { } info)
        {
            // an unreadable leftover: out of the way, never in the next run's way
            if (File.Exists(PathFor(workspaceRoot, plugins)))
                try { File.Move(PathFor(workspaceRoot, plugins), Path.Combine(Directory.CreateDirectory(FinishedDir(workspaceRoot)).FullName, $"{DateTime.Now:yyyyMMdd-HHmmss}-unreadable.json")); }
                catch (IOException) { }
            return null;
        }
        if (IsAlive(info)) return info;
        Finish(workspaceRoot, info, outcome?.Invoke(info), null);
        return null;
    }

    /// <summary>Stops a check started by an earlier window (no pipes to it): the cancel file, the wait, then the tree.</summary>
    public static async Task<string> StopAdoptedAsync(string workspaceRoot, RunningInfo info, TimeSpan grace)
    {
        using var p = Find(info);
        if (p == null) { Finish(workspaceRoot, info, null, null); return "ended"; }
        var cancel = CancelFile.Write(workspaceRoot, info.Pid);
        try
        {
            using var cts = new CancellationTokenSource(grace);
            try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); Finish(workspaceRoot, info, Outcome.Stopped, null); return "gentle"; }
            catch (OperationCanceledException) { }
            try { p.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            await p.WaitForExitAsync().ConfigureAwait(false);
            Finish(workspaceRoot, info, Outcome.Killed, null);
            return "killed";
        }
        finally { CancelFile.Remove(cancel, info.Pid); }
    }
}
