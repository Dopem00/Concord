namespace Concord.Desktop.Bridge;

/// <summary>Watches a workspace's state\, runs\, ledger\, decisions\ and gui\ (DESIGN 8 "watch"): a check run by the
/// command line or by Claude Code refreshes the cards. Changes are collected and reported together after a short quiet
/// time; temporary files of atomic writes and the lock files are left out. A lost-events overflow reports "*" (reload
/// everything).</summary>
public sealed class WorkspaceWatcher : IDisposable
{
    public static readonly IReadOnlySet<string> Watched = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "state", "runs", "ledger", "decisions", "gui", "workspace.json" };

    private readonly FileSystemWatcher _fsw;
    private readonly System.Threading.Timer _timer;
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<IReadOnlyCollection<string>> _changed;
    private readonly TimeSpan _quiet;
    private readonly string _root;

    public WorkspaceWatcher(string root, Action<IReadOnlyCollection<string>> changed, TimeSpan? quiet = null)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        _changed = changed;
        _quiet = quiet ?? TimeSpan.FromMilliseconds(400);
        _timer = new System.Threading.Timer(_ => Flush());
        _fsw = new FileSystemWatcher(_root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024,
        };
        _fsw.Changed += (_, e) => Seen(e.FullPath);
        _fsw.Created += (_, e) => Seen(e.FullPath);
        _fsw.Deleted += (_, e) => Seen(e.FullPath);
        _fsw.Renamed += (_, e) => Seen(e.FullPath);
        _fsw.Error += (_, _) => { lock (_pending) _pending.Add("*"); Arm(); };
        _fsw.EnableRaisingEvents = true;
    }

    /// <summary>The workspace-relative path of a change worth reporting, or null.</summary>
    public static string? Relevant(string root, string fullPath)
    {
        var rel = Path.GetRelativePath(root, fullPath);
        if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) return null;
        var name = Path.GetFileName(rel);
        if (FileUtil.IsTemp(name) || name.StartsWith(".write.lock", StringComparison.OrdinalIgnoreCase)) return null;
        var first = rel.Split(Path.DirectorySeparatorChar)[0];
        return Watched.Contains(first) ? rel : null;
    }

    private void Seen(string fullPath)
    {
        if (Relevant(_root, fullPath) is not { } rel) return;
        lock (_pending) _pending.Add(rel);
        Arm();
    }

    private void Arm() => _timer.Change(_quiet, Timeout.InfiniteTimeSpan);

    private void Flush()
    {
        List<string> list;
        lock (_pending)
        {
            if (_pending.Count == 0) return;
            list = _pending.Contains("*") ? ["*"] : _pending.Order(StringComparer.OrdinalIgnoreCase).ToList();
            _pending.Clear();
        }
        try { _changed(list); } catch (Exception) { /* a page error must not stop the watcher */ }
    }

    public void Dispose()
    {
        _fsw.EnableRaisingEvents = false;
        _fsw.Dispose();
        _timer.Dispose();
    }
}
