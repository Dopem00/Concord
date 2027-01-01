using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Concord.Core.Perf;

/// <summary>A running process: id, name (without .exe), start time (so a reused id is never taken for the process we
/// changed) and Windows session (0 = services and system).</summary>
public sealed record ProcInfo(int Pid, string Name, long StartTicks, int SessionId);

/// <summary>Where a process may run: an affinity mask (one processor group) or default CPU set ids (several groups; an
/// empty list = no preference, every processor).</summary>
public sealed record Placement(ulong Mask, uint[]? CpuSets = null)
{
    public override string ToString() =>
        CpuSets == null ? $"0x{Mask:X}" : CpuSets.Length == 0 ? "all (no CPU sets)" : $"CPU sets {string.Join(",", CpuSets)}";
}

/// <summary>What performance mode does to processes, behind an interface: the Windows one below, a fake list in the tests.</summary>
public interface IProcessHost
{
    IReadOnlyList<ProcInfo> List();
    /// <summary>The process with this id and start time, or null when it has exited (or the id was reused).</summary>
    ProcInfo? Find(int pid, long startTicks);
    bool TryGetPlacement(int pid, bool cpuSets, out Placement placement, out string? error);
    bool TrySetPlacement(int pid, Placement placement, out string? error);
    bool TryGetPriority(int pid, out ProcessPriorityClass priority, out string? error);
    bool TrySetPriority(int pid, ProcessPriorityClass priority, out string? error);
    int SelfPid { get; }
}

/// <summary>The real processes. Each call opens the process with only the rights it needs (query-limited + set-information),
/// so a process of another account or a service is refused with "access denied" instead of half-changed.</summary>
public sealed class WindowsProcessHost : IProcessHost
{
    public int SelfPid => Environment.ProcessId;

    public IReadOnlyList<ProcInfo> List()
    {
        var list = new List<ProcInfo>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try { list.Add(new ProcInfo(p.Id, p.ProcessName, StartTicks(p.Id), p.SessionId)); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        return list;
    }

    public ProcInfo? Find(int pid, long startTicks)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return null;
            var start = StartTicks(pid);
            // an unreadable start time (0) never matches a recorded one: better to leave a process than change a stranger
            return start != 0 && (startTicks == 0 || start == startTicks) ? new ProcInfo(pid, p.ProcessName, start, p.SessionId) : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    public bool TryGetPlacement(int pid, bool cpuSets, out Placement placement, out string? error)
    {
        placement = new Placement(0);
        using var h = Open(pid, QueryLimited, out error);
        if (h == null) return false;
        if (cpuSets)
        {
            GetProcessDefaultCpuSets(h, null, 0, out var count);
            var ids = new uint[count];
            if (count > 0 && !GetProcessDefaultCpuSets(h, ids, count, out count)) return Failed(out error);
            placement = new Placement(0, ids.Take((int)count).ToArray());
            return true;
        }
        if (!GetProcessAffinityMask(h, out var mask, out _)) return Failed(out error);
        placement = new Placement(unchecked((ulong)mask.ToInt64()));
        return true;
    }

    public bool TrySetPlacement(int pid, Placement placement, out string? error)
    {
        using var h = Open(pid, QueryLimited | SetInformation | SetLimitedInformation, out error);
        if (h == null) return false;
        var ok = placement.CpuSets != null
            ? SetProcessDefaultCpuSets(h, placement.CpuSets.Length == 0 ? null : placement.CpuSets, (uint)placement.CpuSets.Length)
            // the mask as an unsigned number: 0xFFFF0000 read as a signed 32-bit value is negative and Windows refuses it
            : SetProcessAffinityMask(h, new IntPtr(unchecked((long)placement.Mask)));
        return ok || Failed(out error);
    }

    public bool TryGetPriority(int pid, out ProcessPriorityClass priority, out string? error)
    {
        priority = ProcessPriorityClass.Normal;
        using var h = Open(pid, QueryLimited, out error);
        if (h == null) return false;
        var c = GetPriorityClass(h);
        if (c == 0) return Failed(out error);
        priority = (ProcessPriorityClass)c;
        return true;
    }

    public bool TrySetPriority(int pid, ProcessPriorityClass priority, out string? error)
    {
        using var h = Open(pid, SetInformation, out error);
        if (h == null) return false;
        return SetPriorityClass(h, (uint)priority) || Failed(out error);
    }

    private static long StartTicks(int pid)
    {
        using var h = Open(pid, QueryLimited, out _);
        return h != null && GetProcessTimes(h, out var created, out _, out _, out _) ? created : 0;
    }

    private static SafeProcessHandle? Open(int pid, uint access, out string? error)
    {
        error = null;
        var h = OpenProcess(access, false, (uint)pid);
        if (!h.IsInvalid) return h;
        h.Dispose();
        Failed(out error);
        return null;
    }

    private static bool Failed(out string? error)
    {
        var code = Marshal.GetLastPInvokeError();
        error = code == 5 ? "access denied (another account or a service)" : new System.ComponentModel.Win32Exception(code).Message;
        return false;
    }

    private const uint QueryLimited = 0x1000, SetInformation = 0x0200, SetLimitedInformation = 0x2000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessAffinityMask(SafeProcessHandle h, out IntPtr processMask, out IntPtr systemMask);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessAffinityMask(SafeProcessHandle h, IntPtr mask);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessDefaultCpuSets(SafeProcessHandle h, uint[]? ids, uint count, out uint required);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessDefaultCpuSets(SafeProcessHandle h, uint[]? ids, uint count);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetPriorityClass(SafeProcessHandle h);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetPriorityClass(SafeProcessHandle h, uint priority);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle h, out long creation, out long exit, out long kernel, out long user);
}
