using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Concord.Core.Perf;

/// <summary>One logical processor as Windows describes it (SYSTEM_CPU_SET_INFORMATION): its CPU set id, processor group,
/// number inside the group and efficiency class. A higher class is a faster core; a CPU with one kind of core has one class.</summary>
public sealed record LogicalCpu(uint Id, ushort Group, byte Number, byte CoreIndex, byte EfficiencyClass);

/// <summary>The machine's logical processors and which are the fast ones, read with GetSystemCpuSetInformation (the same
/// call the 11 Dec corepin script was checked with). Masks are unsigned numbers built from what Windows says, never a
/// fixed 0xFFFF: a 13980HX is 0-15 fast and 16-31 slow, another hybrid CPU is something else.</summary>
public sealed class CpuTopology
{
    public IReadOnlyList<LogicalCpu> Cpus { get; }

    public CpuTopology(IEnumerable<LogicalCpu> cpus) =>
        Cpus = cpus.OrderBy(c => c.Group).ThenBy(c => c.Number).ToList();

    /// <summary>Two or more efficiency classes: performance cores and efficiency cores (Intel 12th gen and later hybrids,
    /// some ARM chips). One class: every core is the same kind and performance mode has nothing to do.</summary>
    public bool Hybrid => Cpus.Select(c => c.EfficiencyClass).Distinct().Count() > 1;

    /// <summary>The fastest class: the cores the game gets.</summary>
    public byte FastClass => Cpus.Count == 0 ? (byte)0 : Cpus.Max(c => c.EfficiencyClass);

    /// <summary>The fast cores (the top class). On a CPU with three classes the two lower ones are both "slow".</summary>
    public IReadOnlyList<LogicalCpu> Fast => Cpus.Where(c => c.EfficiencyClass == FastClass).ToList();

    public IReadOnlyList<LogicalCpu> Slow => Cpus.Where(c => c.EfficiencyClass != FastClass).ToList();

    /// <summary>More than one processor group (more than 64 logical processors): an affinity mask covers one group only.</summary>
    public bool MultiGroup => Cpus.Select(c => c.Group).Distinct().Count() > 1;

    /// <summary>The affinity mask of these processors inside one group (bit = number in the group), as an unsigned number.</summary>
    public static ulong Mask(IEnumerable<LogicalCpu> cpus, ushort group) =>
        cpus.Where(c => c.Group == group).Aggregate(0UL, (m, c) => m | 1UL << c.Number);

    /// <summary>"0-15" style ranges of the processors' numbers (group-prefixed when there are several groups).</summary>
    public string Describe(IEnumerable<LogicalCpu> cpus)
    {
        var parts = new List<string>();
        foreach (var g in cpus.GroupBy(c => c.Group).OrderBy(g => g.Key))
        {
            var n = g.Select(c => (int)c.Number).Order().ToList();
            var ranges = new List<string>();
            for (var i = 0; i < n.Count;)
            {
                var j = i;
                while (j + 1 < n.Count && n[j + 1] == n[j] + 1) j++;
                ranges.Add(i == j ? $"{n[i]}" : $"{n[i]}-{n[j]}");
                i = j + 1;
            }
            parts.Add((MultiGroup ? $"group {g.Key}: " : "") + string.Join(",", ranges));
        }
        return parts.Count == 0 ? "none" : string.Join("; ", parts);
    }

    /// <summary>Reads SYSTEM_CPU_SET_INFORMATION entries (each starts with its own size and type; type 0 = a CPU set):
    ///   0 Size, 4 Type, 8 Id, 12 Group (WORD), 14 LogicalProcessorIndex, 15 CoreIndex, 16 LastLevelCacheIndex,
    ///   17 NumaNodeIndex, 18 EfficiencyClass, 19 flags, 20 reserved / scheduling class, 24 AllocationTag (32 bytes).
    /// Public so the tests feed it fake machines.</summary>
    public static CpuTopology Parse(ReadOnlySpan<byte> buffer)
    {
        var list = new List<LogicalCpu>();
        for (var at = 0; at + 8 <= buffer.Length;)
        {
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(buffer[at..]);
            if (size < 8 || at + size > buffer.Length) break;
            var type = BinaryPrimitives.ReadUInt32LittleEndian(buffer[(at + 4)..]);
            if (type == 0 && size >= 20)
                list.Add(new LogicalCpu(BinaryPrimitives.ReadUInt32LittleEndian(buffer[(at + 8)..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(buffer[(at + 12)..]), buffer[at + 14], buffer[at + 15], buffer[at + 18]));
            at += size;
        }
        return new CpuTopology(list);
    }

    /// <summary>The bytes of one CPU set entry, the layout Parse reads (the tests build fake machines with it).</summary>
    public static byte[] Entry(LogicalCpu c)
    {
        var b = new byte[32];
        BinaryPrimitives.WriteUInt32LittleEndian(b, 32);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), c.Id);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(12), c.Group);
        b[14] = c.Number;
        b[15] = c.CoreIndex;
        b[18] = c.EfficiencyClass;
        return b;
    }

    /// <summary>This machine, from Windows. Empty on a system without the call (it exists since Windows 10).</summary>
    public static CpuTopology Detect()
    {
        if (!OperatingSystem.IsWindows()) return new CpuTopology([]);
        GetSystemCpuSetInformation(null, 0, out var needed, IntPtr.Zero, 0);
        if (needed == 0) return new CpuTopology([]);
        var buffer = new byte[needed];
        return GetSystemCpuSetInformation(buffer, needed, out var got, IntPtr.Zero, 0) ? Parse(buffer.AsSpan(0, (int)got)) : new CpuTopology([]);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemCpuSetInformation(byte[]? information, uint bufferLength, out uint returnedLength, IntPtr process, uint flags);
}

/// <summary>How the cores are split for this machine. Mode "affinity" (one processor group, every hybrid laptop and desktop
/// so far): the game's affinity mask = the fast cores, the helpers' = the slow cores, a hard limit - the method corepin
/// used. Mode "cpusets" (more than 64 logical processors): an affinity mask cannot span groups, so the processes get default
/// CPU sets (SetProcessDefaultCpuSets) instead, a preference Windows keeps to. Mode "none": one kind of core, nothing to do.</summary>
public sealed record PerfPlan(string Mode, ushort Group, ulong FastMask, ulong SlowMask, uint[] FastIds, uint[] SlowIds, string Why)
{
    public bool Active => Mode != "none";

    public static PerfPlan For(CpuTopology t)
    {
        if (t.Cpus.Count == 0)
            return new PerfPlan("none", 0, 0, 0, [], [], "Windows did not describe the processor (no CPU set information): nothing is changed");
        if (!t.Hybrid)
            return new PerfPlan("none", 0, 0, 0, [], [], "your CPU has one kind of core, this does nothing");
        var fast = t.Fast;
        var slow = t.Slow;
        if (t.MultiGroup)
            return new PerfPlan("cpusets", 0, 0, 0, fast.Select(c => c.Id).ToArray(), slow.Select(c => c.Id).ToArray(),
                $"{t.Cpus.Count} logical processors in {t.Cpus.Select(c => c.Group).Distinct().Count()} groups: default CPU sets (an affinity mask covers one group)");
        var group = t.Cpus[0].Group;
        return new PerfPlan("affinity", group, CpuTopology.Mask(fast, group), CpuTopology.Mask(slow, group),
            fast.Select(c => c.Id).ToArray(), slow.Select(c => c.Id).ToArray(),
            $"{fast.Count} fast and {slow.Count} slow logical processors: affinity masks");
    }
}
