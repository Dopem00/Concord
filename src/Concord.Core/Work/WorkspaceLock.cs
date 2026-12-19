namespace Concord.Core.Work;

/// <summary>One writer per workspace at a time. Commands that write state (inventory, extract, records, map put...) hold
/// &lt;workspace&gt;\state\.write.lock open with no sharing while they run; a second writer - another CLI run, or a parallel
/// MCP tool call - waits for it. Read-only commands (dossier, pex, map check...) never take it, so they run side by side.
/// The OS releases the lock when a process ends, crashed or not: a stale lock file is never a problem.</summary>
public sealed class WorkspaceLock : IDisposable
{
    private readonly FileStream _fs;
    private WorkspaceLock(FileStream fs) => _fs = fs;

    /// <param name="who">What holds the lock ("concord papyrus lint, pid 123, since 12:31:05"): written beside it
    /// (state\.write.lock.who) so a command that has to wait can say which one it waits for.</param>
    public static WorkspaceLock Acquire(string workspaceRoot, TimeSpan? timeout = null, Action<string>? waiting = null, string? who = null)
    {
        var dir = Path.Combine(workspaceRoot, "state");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, ".write.lock");
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromMinutes(30));
        var told = false;
        while (true)
        {
            try
            {
                var l = new WorkspaceLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
                if (who != null)
                    try { File.WriteAllText(path + ".who", who); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return l;
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                if (!told) { waiting?.Invoke("waiting for another Concord command that writes this workspace to finish" + (Holder(workspaceRoot) is { } h ? $": {h}" : "")); told = true; }
                Thread.Sleep(500);
            }
        }
    }

    /// <summary>True while any process (another CLI run, another session's MCP server, a job or inline call of this one)
    /// holds the lock: the lock file cannot be opened beside it. Creates nothing and holds nothing.</summary>
    public static bool Held(string workspaceRoot)
    {
        var path = Path.Combine(workspaceRoot, "state", ".write.lock");
        try { using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return false; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return true; }
    }

    /// <summary>The command that holds (or last held) the lock, as it wrote itself down; null when unknown.</summary>
    public static string? Holder(string workspaceRoot)
    {
        try { var t = File.ReadAllText(Path.Combine(workspaceRoot, "state", ".write.lock.who")).Trim(); return t.Length > 0 ? t : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose() => _fs.Dispose();
}
