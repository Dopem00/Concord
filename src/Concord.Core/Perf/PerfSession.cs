using System.Diagnostics;
using Concord.Core.Util;

namespace Concord.Core.Perf;

/// <summary>One process performance mode changed, with what it had before (the value restored).</summary>
public sealed class PerfChange
{
    public int Pid { get; set; }
    public string Name { get; set; } = "";
    public long Start { get; set; }
    public ulong Mask { get; set; }
    public uint[]? CpuSets { get; set; }
    /// <summary>The game only: its priority class before (a ProcessPriorityClass name).</summary>
    public string? Priority { get; set; }

    public Placement Before => new(Mask, CpuSets);
}

/// <summary>perf\state.json: what is changed right now and by which watcher. Written before a change is made, so a watcher
/// that is killed leaves the list behind and the next perf command restores it.</summary>
public sealed class PerfState
{
    public int WatcherPid { get; set; }
    public long WatcherStart { get; set; }
    public bool Elevated { get; set; }
    public string Mode { get; set; } = "";
    public DateTime Since { get; set; }
    public PerfChange? Game { get; set; }
    public List<PerfChange> Helpers { get; set; } = [];
}

/// <summary>perf\watcher.json: the running watcher (perf on / watch), for status and off.</summary>
public sealed class PerfWatcher
{
    public int Pid { get; set; }
    public long Start { get; set; }
    public DateTime Since { get; set; }
    public bool Elevated { get; set; }
    public bool UntilExit { get; set; }
}

/// <summary>%LOCALAPPDATA%\Concord\perf\: state.json, watcher.json, the stop request file and perf.log. Nothing else is
/// written anywhere (no registry, no game file).</summary>
public sealed class PerfStore(string dir)
{
    public string Dir { get; } = dir;
    public string StateFile => Path.Combine(Dir, "state.json");
    public string WatcherFile => Path.Combine(Dir, "watcher.json");
    public string StopFile => Path.Combine(Dir, "stop");
    public string LogFile => Path.Combine(Dir, "perf.log");

    public static PerfStore Default() => new(Path.Combine(UserFolders.LocalAppData(), "Concord", "perf"));

    public PerfState? LoadState() => Json.Read<PerfState>(StateFile);

    public void SaveState(PerfState s)
    {
        Directory.CreateDirectory(Dir);
        Json.Write(StateFile, s);
    }

    public void ClearState() { try { File.Delete(StateFile); } catch (IOException) { } }

    public PerfWatcher? LoadWatcher() => Json.Read<PerfWatcher>(WatcherFile);

    public void SaveWatcher(PerfWatcher w)
    {
        Directory.CreateDirectory(Dir);
        Json.Write(WatcherFile, w);
    }

    public void ClearWatcher() { try { File.Delete(WatcherFile); } catch (IOException) { } }

    public bool StopRequested => File.Exists(StopFile);

    public void RequestStop()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(StopFile, DateTime.Now.ToString("s"));
    }

    public void ClearStop() { try { File.Delete(StopFile); } catch (IOException) { } }

    public void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch (IOException) { }
    }
}

/// <summary>What a restore did: put back, already gone (exited: nothing to do), refused (no right to change it back).</summary>
public sealed record RestoreResult(int Restored, int Gone, List<string> Refused)
{
    public string Plain() =>
        $"{Restored} process(es) put back as they were" + (Gone > 0 ? $", {Gone} had exited" : "") +
        (Refused.Count > 0 ? $"; {Refused.Count} could not be changed back ({string.Join(", ", Refused.Distinct())}): they get every core again when they restart" : "");
}

/// <summary>The cores already split by something else: how many running helpers sit on the slow cores, and the game's
/// priority (null when unreadable). Plain() is the line status, on and the watcher say.</summary>
public sealed record Arrangement(int Helpers, ProcessPriorityClass? GamePriority)
{
    public bool HighPriority => GamePriority is ProcessPriorityClass.High or ProcessPriorityClass.RealTime;

    public string Plain() =>
        "already arranged by something else (another tool, such as Process Lasso): the game runs only on the fast cores" +
        (Helpers > 0 ? $" and the {Helpers} helper program(s) running now only on the slow ones" : "") +
        ", so Performance mode would change nothing" +
        (GamePriority is { } p && !HighPriority ? $" (only the game's priority, {p}, would go to High; it is left as it is)" : "");
}

/// <summary>One sweep's result: newly moved helpers, refused ones (with why), system-owned ones left alone.</summary>
public sealed record SweepResult(List<string> Moved, List<string> Refused, List<string> SkippedSystem);

/// <summary>Performance mode on one machine: pin the game to the fast cores at High priority, move the listed helpers to
/// the slow cores (each sweep catches new ones), and put everything back. The watcher loop (concord perf watch) calls
/// these; the tests drive them with a fake process list.</summary>
public sealed class PerfSession
{
    private readonly IProcessHost _host;
    private readonly HelperList _list;
    private readonly PerfStore _store;
    private readonly Action<string> _log;
    /// <summary>Processes already handled this game session (moved, refused or skipped): never tried twice.</summary>
    private readonly HashSet<(int, long)> _seen = [];

    public PerfPlan Plan { get; }
    public bool Elevated { get; }
    public PerfState State { get; }

    public PerfSession(PerfPlan plan, HelperList list, IProcessHost host, PerfStore store, bool elevated, Action<string> log, int watcherPid = 0, long watcherStart = 0)
    {
        Plan = plan;
        _list = list;
        _host = host;
        _store = store;
        _log = log;
        Elevated = elevated;
        State = new PerfState { WatcherPid = watcherPid, WatcherStart = watcherStart, Elevated = elevated, Mode = plan.Mode, Since = DateTime.Now };
    }

    private Placement FastPlacement => Plan.Mode == "cpusets" ? new Placement(0, Plan.FastIds) : new Placement(Plan.FastMask);

    /// <summary>The slow cores for a helper: in affinity mode inside what it already had (a program its user limited stays
    /// limited), else the whole slow set.</summary>
    private Placement SlowPlacement(Placement before) =>
        Plan.Mode == "cpusets" ? new Placement(0, Plan.SlowIds)
        : new Placement((before.Mask & Plan.SlowMask) is var m and not 0 ? m : Plan.SlowMask);

    /// <summary>The running game (the oldest process with a name from the list's games), or null.</summary>
    public ProcInfo? FindGame() => _host.List().Where(p => _list.IsGame(p.Name)).OrderBy(p => p.StartTicks).FirstOrDefault();

    /// <summary>Already arranged by something else (Process Lasso or another tool; guione1221, the user 21 Dec): the running
    /// game sits only on the fast cores and every listed helper that runs, and can be read, only on the slow ones, so
    /// Performance mode would change nothing on the cores. Null when it would: the game elsewhere, a helper elsewhere, the
    /// game unreadable. The caller asks only while no watcher of Concord's has changed them (else it is our own doing).</summary>
    public static Arrangement? Arranged(PerfPlan plan, HelperList list, IProcessHost host, ProcInfo game)
    {
        if (!plan.Active) return null;
        var sets = plan.Mode == "cpusets";
        bool Inside(Placement p, ulong mask, uint[] ids) =>
            sets ? p.CpuSets is { Length: > 0 } s && s.All(ids.Contains) : p.Mask != 0 && (p.Mask & ~mask) == 0;
        if (!host.TryGetPlacement(game.Pid, sets, out var gp, out _) || !Inside(gp, plan.FastMask, plan.FastIds)) return null;
        var priority = host.TryGetPriority(game.Pid, out var pc, out _) ? pc : (ProcessPriorityClass?)null;
        var helpers = 0;
        foreach (var p in host.List())
        {
            if (p.Pid == host.SelfPid || p.Pid == game.Pid || list.IsGame(p.Name) || list.Match(p.Name) is not { } entry) continue;
            // service-owned helpers are left alone without --elevated: they would not be changed either
            if (entry.System || p.SessionId == 0) continue;
            if (!host.TryGetPlacement(p.Pid, sets, out var hp, out _)) continue;
            if (!Inside(hp, plan.SlowMask, plan.SlowIds)) return null;
            helpers++;
        }
        return new Arrangement(helpers, priority);
    }

    /// <summary>The game onto the fast cores at High priority. Its old affinity and priority are saved first.</summary>
    public bool PinGame(ProcInfo game)
    {
        if (!Plan.Active) return false;
        if (!_host.TryGetPlacement(game.Pid, Plan.Mode == "cpusets", out var before, out var error) ||
            !_host.TryGetPriority(game.Pid, out var priority, out error))
        {
            _log($"game {game.Name} (pid {game.Pid}) could not be read: {error}; the game is left as it is");
            return false;
        }
        State.Game = new PerfChange { Pid = game.Pid, Name = game.Name, Start = game.StartTicks, Mask = before.Mask, CpuSets = before.CpuSets, Priority = priority.ToString() };
        _store.SaveState(State);
        if (!_host.TrySetPlacement(game.Pid, FastPlacement, out error))
        {
            _log($"game {game.Name} (pid {game.Pid}): the fast cores were refused ({error}); the game is left as it is");
            State.Game = null;
            _store.SaveState(State);
            return false;
        }
        var high = _host.TrySetPriority(game.Pid, ProcessPriorityClass.High, out var pe);
        _log($"game {game.Name} (pid {game.Pid}) on the fast cores ({FastPlacement})" + (high ? ", High priority" : $"; High priority refused: {pe}"));
        return true;
    }

    /// <summary>Every listed helper not yet handled onto the slow cores. Each is recorded in the state file before it is
    /// changed. Service-owned helpers (session 0, or marked "system" in the list) only when elevated.</summary>
    public SweepResult Sweep(ProcInfo game)
    {
        var moved = new List<string>();
        var refused = new List<string>();
        var skipped = new List<string>();
        if (!Plan.Active) return new SweepResult(moved, refused, skipped);
        var todo = new List<(ProcInfo P, Placement Before)>();
        foreach (var p in _host.List())
        {
            if (p.Pid == _host.SelfPid || p.Pid == game.Pid || _list.IsGame(p.Name) || !_seen.Add((p.Pid, p.StartTicks))) continue;
            if (_list.Match(p.Name) is not { } entry) continue;
            if ((entry.System || p.SessionId == 0) && !Elevated) { skipped.Add(p.Name); continue; }
            if (!_host.TryGetPlacement(p.Pid, Plan.Mode == "cpusets", out var before, out var error)) { refused.Add($"{p.Name} ({error})"); continue; }
            todo.Add((p, before));
        }
        if (todo.Count == 0) return new SweepResult(moved, refused, skipped);
        var changes = todo.Select(t => new PerfChange { Pid = t.P.Pid, Name = t.P.Name, Start = t.P.StartTicks, Mask = t.Before.Mask, CpuSets = t.Before.CpuSets }).ToList();
        State.Helpers.AddRange(changes);
        _store.SaveState(State);
        for (var i = 0; i < todo.Count; i++)
        {
            if (_host.TrySetPlacement(todo[i].P.Pid, SlowPlacement(todo[i].Before), out var error)) moved.Add(todo[i].P.Name);
            else { refused.Add($"{todo[i].P.Name} ({error})"); State.Helpers.Remove(changes[i]); }
        }
        _store.SaveState(State);
        return new SweepResult(moved, refused, skipped);
    }

    /// <summary>Everything this session changed back as it was, then the state file removed.</summary>
    public RestoreResult Restore()
    {
        var r = RestoreAll(State, _host);
        State.Game = null;
        State.Helpers.Clear();
        _seen.Clear();
        _store.ClearState();
        return r;
    }

    /// <summary>A state file left by a watcher that no longer runs (killed, a crash, the PC put to sleep and the process
    /// ended): restore what it lists. Null when there is none, or its watcher is still running (it restores its own).</summary>
    public static RestoreResult? RestoreLeftover(PerfStore store, IProcessHost host)
    {
        var s = store.LoadState();
        if (s == null) return null;
        if (s.WatcherPid != 0 && s.WatcherPid != host.SelfPid && host.Find(s.WatcherPid, s.WatcherStart) != null) return null;
        var r = RestoreAll(s, host);
        store.ClearState();
        return r;
    }

    private static RestoreResult RestoreAll(PerfState s, IProcessHost host)
    {
        int restored = 0, gone = 0;
        var refused = new List<string>();
        foreach (var c in s.Game is { } g ? s.Helpers.Prepend(g) : s.Helpers)
        {
            // the same id AND start time: a process that exited and whose id Windows gave to another is never touched
            if (host.Find(c.Pid, c.Start) == null) { gone++; continue; }
            var ok = host.TrySetPlacement(c.Pid, c.Before, out _);
            if (ok && c.Priority != null && Enum.TryParse<ProcessPriorityClass>(c.Priority, out var pri)) ok &= host.TrySetPriority(c.Pid, pri, out _);
            if (ok) restored++; else refused.Add(c.Name);
        }
        return new RestoreResult(restored, gone, refused);
    }
}
