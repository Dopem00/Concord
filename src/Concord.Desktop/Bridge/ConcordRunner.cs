using System.Diagnostics;
using System.Text;

namespace Concord.Desktop.Bridge;

/// <summary>Something a running command reported: a line of output, a progress reading, a wait for the workspace lock,
/// or its end.</summary>
public abstract record RunEvent(string RunId)
{
    public sealed record Output(string RunId, string Stream, string Line) : RunEvent(RunId);
    public sealed record Progressed(string RunId, ProgressLine Line) : RunEvent(RunId);
    public sealed record Waiting(string RunId, string Line) : RunEvent(RunId);
    public sealed record Exited(string RunId, RunResult Result) : RunEvent(RunId);
}

/// <summary>Tail: the last stderr lines (plain text; M3 JSON lines unwrapped), for "Technical detail" (web A's H3).</summary>
public sealed record RunResult(int Code, string Outcome, string? ErrorLine, string? ErrorKey, TimeSpan Took, IReadOnlyList<string>? Tail = null);

/// <summary>Starts concord.exe for one command and follows it (DESIGN 8, "Child processes"): ArgumentList, never a shell
/// string; no console window; stdout and stderr read at the same time from the start, both UTF-8; working folder =
/// concord.exe's folder; the environment given per child. The child is not tied to the window: no job object, nothing
/// kills it when the window closes, so "you can close the window, the check finishes" holds. Stop asks gently (the
/// cancel file, M15) and ends the whole tree after the wait.</summary>
public sealed class ConcordRunner(string exe, IReadOnlyList<string>? leadingArgs = null)
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public string Exe { get; } = exe;

    /// <summary>How long the output pipes may stay open after the process ended (a grandchild that inherited a pipe, such
    /// as houseCARL's 3 s shutdown, keeps it open); after that the run counts as ended anyway.</summary>
    public TimeSpan DrainWait { get; init; } = TimeSpan.FromSeconds(5);

    public RunHandle Start(IReadOnlyList<string> argv, IReadOnlyDictionary<string, string?> env, string? workspaceRoot, Action<RunEvent> onEvent, string? runId = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(Exe))!,
        };
        foreach (var a in leadingArgs ?? []) psi.ArgumentList.Add(a);
        foreach (var a in argv) psi.ArgumentList.Add(a);
        foreach (var (k, v) in env)
        {
            if (v == null) psi.Environment.Remove(k);
            else psi.Environment[k] = v;
        }
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var handle = new RunHandle(runId ?? NewId(), p, workspaceRoot, argv, onEvent, DrainWait);
        handle.Begin();
        return handle;
    }

    public static string NewId() => "r" + Guid.NewGuid().ToString("N")[..12];
}

/// <summary>One running (or ended) command.</summary>
public sealed class RunHandle
{
    private readonly Process _p;
    private readonly Action<RunEvent> _onEvent;
    private readonly TimeSpan _drainWait;
    private readonly TaskCompletionSource _outDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _errDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<RunResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _gate = new();
    private string? _errorLine, _lastErr, _errorKey;
    private bool _refused;   // a plain stderr line said the command refused
    private readonly Queue<string> _tail = new();
    private const int TailKeep = 40; // a refused houseCARL call's whole answer has to fit (10 before 25 Dec)
    private volatile bool _stopRequested, _killed, _detached;
    private readonly Stopwatch _sw = new();

    public string Id { get; }
    public string? WorkspaceRoot { get; }
    public IReadOnlyList<string> Argv { get; }
    public int Pid { get; private set; }
    /// <summary>The process's start time (UTC ticks), so a reused pid is never taken for this run (gui\running.json).</summary>
    public long StartTicks { get; private set; }
    public Task<RunResult> Completion => _result.Task;
    public bool StopRequested => _stopRequested;

    internal RunHandle(string id, Process p, string? workspaceRoot, IReadOnlyList<string> argv, Action<RunEvent> onEvent, TimeSpan drainWait)
    {
        Id = id;
        _p = p;
        WorkspaceRoot = workspaceRoot;
        Argv = argv;
        _onEvent = onEvent;
        _drainWait = drainWait;
    }

    internal void Begin()
    {
        _p.OutputDataReceived += (_, e) => Line("stdout", e.Data, _outDone);
        _p.ErrorDataReceived += (_, e) => Line("stderr", e.Data, _errDone);
        _p.Exited += (_, _) => _ = FinishAsync();
        _sw.Start();
        try
        {
            if (!_p.Start()) throw new BridgeError("start-failed", "concord.exe did not start");
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new BridgeError("start-failed", $"concord.exe could not be started: {e.Message}");
        }
        Pid = _p.Id;
        try { StartTicks = _p.StartTime.ToUniversalTime().Ticks; } catch (InvalidOperationException) { }
        // both streams from the start: a run that fills one pipe can never stall while the other is waited on
        _p.BeginOutputReadLine();
        _p.BeginErrorReadLine();
    }

    private void Line(string stream, string? data, TaskCompletionSource done)
    {
        if (data == null) { done.TrySetResult(); return; }
        if (_detached) return;
        if (stream == "stderr")
        {
            // only a plain line can be a refusal: the run log's own lines come as JSON when the run has --progress jsonl
            if (Outcome.IsRefusalLine(data)) lock (_gate) _refused = true;
            // M3 (--progress jsonl): every stderr line is a JSON object; its progress goes to run.progress, its "line" (the run
            // log's text) to run.output as plain text, the start / end events nowhere (Grok p329 answer 3). error: lines stay plain.
            if (Progress.Parse(data) is { } pl) Raise(new RunEvent.Progressed(Id, pl));
            if (Progress.IsJsonLine(data))
            {
                // the end event names a known end by key (error-keys, Grok p338 note 2): the page acts on it, not on the text
                if (Progress.ErrorKeyOf(data) is { } key) lock (_gate) _errorKey = key;
                if (Progress.TextOf(data) is not { } text) return;
                data = text;
            }
            lock (_gate)
            {
                if (data.StartsWith("error: ", StringComparison.Ordinal) && _errorLine == null) _errorLine = data[7..];
                else if (_errorLine == null && Outcome.IsRefusalLine(data)) _errorLine = data;
                if (data.Trim().Length > 0)
                {
                    _lastErr = data.Trim();
                    _tail.Enqueue(_lastErr);
                    if (_tail.Count > TailKeep) _tail.Dequeue();
                }
            }
            if (data.Contains("waiting for another Concord command that writes this workspace", StringComparison.OrdinalIgnoreCase))
                Raise(new RunEvent.Waiting(Id, data));
        }
        Raise(new RunEvent.Output(Id, stream, data));
    }

    private void Raise(RunEvent e)
    {
        try { _onEvent(e); } catch (Exception) { /* the page side must never break the reader */ }
    }

    private async Task FinishAsync()
    {
        // the output after the end is still wanted, but a grandchild holding a pipe must not hold the run open
        await Task.WhenAny(Task.WhenAll(_outDone.Task, _errDone.Task), Task.Delay(_drainWait)).ConfigureAwait(false);
        _sw.Stop();
        int code;
        try { code = _p.ExitCode; } catch (InvalidOperationException) { code = -1; }
        string? err;
        List<string> tail;
        string? key;
        bool refused;
        lock (_gate) { err = _errorLine ?? _lastErr; tail = [.. _tail]; key = _errorKey; refused = _refused; }
        var result = new RunResult(code, Outcome.For(code, _stopRequested, _killed, err, key, refused), err, key ?? Outcome.HostFailure(code) ?? Outcome.Match(err), _sw.Elapsed, tail);
        if (_result.TrySetResult(result)) Raise(new RunEvent.Exited(Id, result));
    }

    /// <summary>Stop: write &lt;workspace&gt;\gui\cancel (M15: Concord ends between items, releases the lock and ends
    /// houseCARL itself), wait up to <paramref name="grace"/>, then end concord.exe and every process it started
    /// (housecarl-mcp.exe, resaverpp-cli.exe). The cancel file is removed once the run has ended either way, so the next
    /// run does not stop at once (Grok round 2). Returns "gentle", "killed" or "ended" (it had ended already).</summary>
    public async Task<string> StopAsync(TimeSpan grace)
    {
        if (_result.Task.IsCompleted) return "ended";
        _stopRequested = true;
        var cancel = CancelFile.Write(WorkspaceRoot, Pid);
        try
        {
            if (await Task.WhenAny(_result.Task, Task.Delay(grace)).ConfigureAwait(false) == _result.Task) return "gentle";
            _killed = true;
            try { _p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            await _result.Task.ConfigureAwait(false);
            return "killed";
        }
        finally
        {
            CancelFile.Remove(cancel, Pid);
        }
    }

    /// <summary>The window is closing: stop reporting; the process keeps running (the pipes close with the window, and
    /// .NET's console writer ignores a closed pipe, so Concord finishes and writes its files as usual).</summary>
    public void Detach()
    {
        _detached = true;
        try { _p.CancelOutputRead(); } catch (InvalidOperationException) { }
        try { _p.CancelErrorRead(); } catch (InvalidOperationException) { }
    }
}

/// <summary>&lt;workspace&gt;\gui\cancel: the gentle Stop (M15). Ctrl+C is not used: a child started without a window shares
/// no console with the window (DESIGN 8). It names every run asked to stop and not ended yet, a "pid N" line each: Stop on
/// a full check stops the plugin check and the quick check beside it at once.</summary>
public static class CancelFile
{
    private static readonly Dictionary<string, List<int>> Asked = new(StringComparer.OrdinalIgnoreCase);

    public static string? PathFor(string? workspaceRoot) => workspaceRoot == null ? null : Path.Combine(workspaceRoot, "gui", "cancel");

    public static string? Write(string? workspaceRoot, int pid)
    {
        var path = PathFor(workspaceRoot);
        if (path == null) return null;
        lock (Asked)
        {
            if (!Asked.TryGetValue(path, out var pids)) Asked[path] = pids = [];
            pids.Add(pid);
            try { Put(path, pids); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return path;
    }

    /// <summary>The run has ended: its line goes, and the file with the last one.</summary>
    public static void Remove(string? path, int pid)
    {
        if (path == null) return;
        lock (Asked)
        {
            var pids = Asked.GetValueOrDefault(path) ?? [];
            pids.Remove(pid);
            try
            {
                if (pids.Count > 0) Put(path, pids);
                else { Asked.Remove(path); File.Delete(path); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void Put(string path, List<int> pids) =>
        FileUtil.WriteAtomic(path, string.Concat(pids.Select(p => $"pid {p}\n")) + $"asked {DateTime.Now:s}\n");
}
