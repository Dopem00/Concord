using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Concord.Core.SkyrimNet;

/// <summary>The names a file goes by: where a link leads, the long form of a short name, its other names on the disk.
/// Asked from Windows without the right to read, so not a byte of the file is seen.</summary>
internal static class FileNames
{
    /// <summary>How often Windows was asked since the start: the question costs more than reading a small file.</summary>
    public static long Asked => Interlocked.Read(ref _asked);
    private static long _asked;

    /// <summary>Every full name of the file behind this path; none when it is not there.</summary>
    public static List<string> Of(string path)
    {
        Interlocked.Increment(ref _asked);
        using var h = CreateFileW(Long(Path.GetFullPath(path)), 0, 7, 0, 3, 0x02000000, 0); // no access, shared with everyone, only if it is there
        if (h.IsInvalid || Final(h) is not { } real) return [];
        var list = new List<string> { real };
        if (!GetFileInformationByHandle(h, out var info) || info.Links < 2 || real.Length < 3 || real[1] != ':') return list;
        const int room = 32768;
        var (size, name) = ((uint)room, new StringBuilder(room));
        var find = FindFirstFileNameW(Long(real), 0, ref size, name);
        if (find == -1) return list;
        try
        {
            do { list.Add(real[..2] + name); size = room; } while (FindNextFileNameW(find, ref size, name));
        }
        finally { FindClose(find); }
        return list;
    }

    // Windows takes a path over 260 letters only in this form
    private static string Long(string full) =>
        full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal) ? full : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;

    private static string? Final(SafeFileHandle h)
    {
        var b = new StringBuilder(1024);
        var n = GetFinalPathNameByHandleW(h, b, 1024, 0);
        if (n >= 1024) n = GetFinalPathNameByHandleW(h, b = new StringBuilder((int)n + 1), n + 1, 0);
        if (n == 0) return null;
        var real = b.ToString();
        return real.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + real[8..] : real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..] : real;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Info
    {
        public uint Attributes;
        public long Created, Read, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Info info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindFirstFileNameW(string name, uint flags, ref uint size, StringBuilder link);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextFileNameW(nint find, ref uint size, StringBuilder link);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(nint find);
}
