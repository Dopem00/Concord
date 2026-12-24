namespace Concord.Core.Work;

/// <summary>One writer per workspace at a time. Commands that write state (inventory, extract, records, map put...) hold
/// &lt;workspace&gt;\state\.write.lock open with no sharing while they run; a second writer - another CLI run, or a parallel
/// MCP tool call - waits for it. Read-only commands (dossier, pex, map check...) never take it, so they run side by side.
/// A check that only reads the list and writes its own report (hccheck; deps, dlls, loot) holds it shared: checks run
/// beside each other, a writer waits for all of them and they wait for a writer (AcquireShared).
/// The OS releases the lock when a process ends, crashed or not: a stale lock file is never a problem.</summary>
public sealed class WorkspaceLock : IDisposable
{
    private readonly FileStream _fs;
    private WorkspaceLock(FileStream fs) => _fs = fs;

    /// <param name="who">What holds the lock ("concord papyrus lint, pid 123, since 12:31:05"): written beside it
    /// (state\.write.lock.who) so a command that has to wait can say which one it waits for.</param>
    /// <param name="file">The lock file in state\: .write.lock (every writer), or a lock of one command among its own runs
    /// (SetupLock).</param>
    public static WorkspaceLock Acquire(string workspaceRoot, TimeSpan? timeout = null, Action<string>? waiting = null, string? who = null,
        string file = MainLock) => Take(workspaceRoot, timeout, waiting, who, file, shared: false);

    /// <summary>The lock of a check that may run beside others: its own lock first (own: one run of its kind at a time),
    /// then the writers' lock, shared. The file handles are given back together.</summary>
    public static IDisposable AcquireShared(string workspaceRoot, string own, TimeSpan? timeout = null, Action<string>? waiting = null, string? who = null)
    {
        var first = Take(workspaceRoot, timeout, waiting, who, own, shared: false);
        try { return new Both(Take(workspaceRoot, timeout, waiting, null, MainLock, shared: true), first); }
        catch { first.Dispose(); throw; }
    }

    private sealed record Both(WorkspaceLock Shared, WorkspaceLock Own) : IDisposable
    {
        public void Dispose() { Shared.Dispose(); Own.Dispose(); }
    }

    private static WorkspaceLock Take(string workspaceRoot, TimeSpan? timeout, Action<string>? waiting, string? who, string file, bool shared)
    {
        var dir = Path.Combine(workspaceRoot, "state");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, file);
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromMinutes(30));
        var told = false;
        while (true)
        {
            try
            {
                var l = new WorkspaceLock(shared ? new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read)
                    : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
                if (who != null)
                    try { File.WriteAllText(path + ".who", who); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return l;
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                if (!told)
                {
                    waiting?.Invoke(file == SetupLock ? "waiting for another concord setup of this workspace to finish"
                        : file is PluginCheckLock or QuickCheckLock ? "waiting for another check of the same kind to finish" + (Who(path) is { } o ? $": {o}" : "")
                        : "waiting for another Concord command that writes this workspace to finish" + (Holder(workspaceRoot) is { } h ? $": {h}" : ""));
                    told = true;
                }
                Thread.Sleep(500);
                // a stop while it waits ends the wait (it was killed after the window's grace: guiintnotes1221 found)
                Util.Cancel.Check();
            }
        }
    }

    /// <summary>setup is no workspace writer (it runs beside extract or records), but two setups write the same three
    /// reports; they take turns on this lock so one run's setup.json, setup.md and checklist.json belong together (Grok p351 (3)).</summary>
    public const string SetupLock = ".setup.lock";

    private const string MainLock = ".write.lock";

    /// <summary>hccheck's own lock: one plugin check at a time.</summary>
    public const string PluginCheckLock = ".hccheck.lock";

    /// <summary>The own lock of the quick checks (deps, dlls, loot): one at a time, because dlls reads what deps writes; none
    /// of them reads or writes a file of the plugin check.</summary>
    public const string QuickCheckLock = ".check.lock";

    /// <summary>True while any process (another CLI run, another session's MCP server, a job or inline call of this one)
    /// holds the lock: the lock file cannot be opened beside it. Creates nothing and holds nothing.</summary>
    public static bool Held(string workspaceRoot)
    {
        return Taken(Path.Combine(workspaceRoot, "state", MainLock));
    }

    // asked with write access: a shared holder refuses that too
    private static bool Taken(string path)
    {
        try { using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete); return false; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return true; }
    }

    /// <summary>The command that holds (or last held) the lock, as it wrote itself down; the checks that hold it shared, when
    /// there are some; null when unknown.</summary>
    public static string? Holder(string workspaceRoot)
    {
        var state = Path.Combine(workspaceRoot, "state");
        var checks = new[] { PluginCheckLock, QuickCheckLock }.Select(f => Path.Combine(state, f)).Where(Taken).Select(Who).OfType<string>().ToList();
        return checks.Count > 0 ? string.Join(" and ", checks) : Who(Path.Combine(state, MainLock));
    }

    private static string? Who(string path)
    {
        try { var t = File.ReadAllText(path + ".who").Trim(); return t.Length > 0 ? t : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose() => _fs.Dispose();
}
