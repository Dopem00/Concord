using System.Runtime.InteropServices;

namespace Concord.Core.Util;

/// <summary>How many big readers fit into the memory that is free now (a 16 GB PC has 8 to 10 GB free next to nothing
/// else). Fewer readers take longer and give the same result.</summary>
public static class FreeMemory
{
    /// <summary>The RAM free now in bytes; null when Windows does not say.</summary>
    public static long? Now()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref m) ? (long)m.AvailPhys : null;
    }

    /// <summary>Of <paramref name="wanted"/> readers of <paramref name="each"/> bytes, how many fit beside
    /// <paramref name="keep"/> bytes left free: at least 1; all of them when the free memory is not known.</summary>
    public static int Readers(int wanted, long each, long keep, long? free) =>
        free is { } f ? (int)Math.Clamp((f - keep) / each, 1, Math.Max(1, wanted)) : wanted;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
