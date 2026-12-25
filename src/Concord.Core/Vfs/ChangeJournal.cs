using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Concord.Core.Vfs;

/// <summary>Windows' own list of what changed on an NTFS drive (the change journal), read without administrator rights
/// (FSCTL_READ_UNPRIVILEGED_USN_JOURNAL). Windows blanks the file names for a normal user; the ids of the file and of its
/// folder stay, and they are all <see cref="FileIndex"/> needs. Only read: Concord never makes, empties or deletes one.</summary>
internal sealed class ChangeJournal : IDisposable
{
    /// <summary>One line of the journal: its position, the file (or folder), the folder it is in, when, and what happened.</summary>
    internal readonly record struct Line(long At, ulong File, ulong Folder, long Time, uint What, bool IsFolder)
    {
        /// <summary>The last handle was closed: the next change gets a line again. Before that, a second change of the same
        /// kind gets none.</summary>
        public bool Closed => (What & 0x80000000) != 0;
        /// <summary>More than the content, size, times or attributes: a name came, went or changed, or something unknown.</summary>
        public bool Place => (What & ~0x80EE_CC77u) != 0;
    }

    /// <summary>For the tests: positions whose lines this journal acts as if it had lost.</summary>
    internal static Func<long, bool>? Lost;

    private readonly SafeFileHandle _volume;
    public ulong Id { get; }
    public long First { get; }
    public long Next { get; }

    private ChangeJournal(SafeFileHandle volume, ulong id, long first, long next) => (_volume, Id, First, Next) = (volume, id, first, next);

    /// <summary>The journal of a drive ("\\?\Volume{...}\"); null when the drive has none or it may not be read.</summary>
    public static ChangeJournal? Open(string volume)
    {
        var h = Win.CreateFileW(volume, Win.Traverse, Win.ShareAll, 0, Win.OpenExisting, Win.BackupSemantics, 0);
        var b = new byte[80];
        if (h.IsInvalid || !Win.DeviceIoControl(h, Win.QueryJournal, null, 0, b, b.Length, out var n, 0) || n < 56) { h.Dispose(); return null; }
        return new ChangeJournal(h, BitConverter.ToUInt64(b, 0), BitConverter.ToInt64(b, 8), BitConverter.ToInt64(b, 16));
    }

    /// <summary>Every line from a position (a real line's, or <see cref="First"/>) to the journal's end as it was at Open or
    /// later. False when Windows no longer has that position or cannot answer: nothing can be said then.</summary>
    public bool Read(long from, Action<Line> each)
    {
        var ask = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(ask.AsSpan(8), 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt64LittleEndian(ask.AsSpan(32), Id);
        var b = new byte[1 << 20];
        while (true)
        {
            BinaryPrimitives.WriteInt64LittleEndian(ask, from);
            if (!Win.DeviceIoControl(_volume, Win.ReadJournal, ask, ask.Length, b, b.Length, out var n, 0) || n < 8) return false;
            for (var p = 8; p < n;)
            {
                var r = b.AsSpan(p, n - p);
                var length = r.Length < 60 ? 0 : BinaryPrimitives.ReadInt32LittleEndian(r);
                if (length < 60 || length > r.Length || BinaryPrimitives.ReadUInt16LittleEndian(r[4..]) != 2) return false; // a form this code does not know
                var line = new Line(BinaryPrimitives.ReadInt64LittleEndian(r[24..]), BinaryPrimitives.ReadUInt64LittleEndian(r[8..]), BinaryPrimitives.ReadUInt64LittleEndian(r[16..]),
                    BinaryPrimitives.ReadInt64LittleEndian(r[32..]), BinaryPrimitives.ReadUInt32LittleEndian(r[40..]), (BinaryPrimitives.ReadUInt32LittleEndian(r[52..]) & 0x10) != 0);
                if (Lost?.Invoke(line.At) != true) each(line);
                p += length;
            }
            var next = BitConverter.ToInt64(b, 0);
            if (next >= Next) return true;
            if (next <= from) return false; // it stopped before the end
            from = next;
        }
    }

    public void Dispose() => _volume.Dispose();
}

/// <summary>The few Windows calls behind <see cref="ChangeJournal"/> and <see cref="FileIndex"/>. All of them only read.</summary>
internal static class Win
{
    public const uint ListFolder = 0x1, Traverse = 0x20, ReadAttributes = 0x80, Synchronize = 0x100000, ShareAll = 7, OpenExisting = 3,
        BackupSemantics = 0x02000000, OpenLink = 0x00200000, QueryJournal = 0x000900F4, ReadJournal = 0x000903AB;
    public const int NoMoreFiles = 18, FileNotFound = 2, PathNotFound = 3, AccessDenied = 5;

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);

    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[]? ask, int askLength, byte[] answer, int answerLength, out int got, nint overlapped);

    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, byte[] answer, int length);

    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle h, byte[] answer);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, [Out] char[] path, uint length, uint flags);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationByHandleW(SafeFileHandle h, nint name, uint nameLength, out uint serial, out uint longest, out uint flags, [Out] char[] system, uint systemLength);

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetModuleHandleW(string name);

    /// <summary>Mod Organizer's virtual file system is loaded into this process.</summary>
    public static bool InModOrganizer() => GetModuleHandleW("usvfs_x64.dll") != 0;

    /// <summary>A path of any length, as Windows takes it.</summary>
    public static string Long(string full) =>
        full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;

    /// <summary>The number of this start of Windows (KUSER_SHARED_DATA.BootId, at the same address in every process);
    /// 0 when it is not known.</summary>
    public static uint Boot() => OperatingSystem.IsWindows() ? (uint)Marshal.ReadInt32(0x7FFE02C4) : 0;

    /// <summary>What a file is now, asked of the file itself: a folder's list may still show the size and time from before.</summary>
    public static (ulong Id, long Size, long Time, uint Names, uint Attributes)? Facts(SafeFileHandle h)
    {
        var b = new byte[52];
        if (!GetFileInformationByHandle(h, b)) return null;
        uint U(int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
        return ((ulong)U(44) << 32 | U(48), (long)U(32) << 32 | U(36), (long)U(24) << 32 | U(20), U(40), U(0));
    }

    /// <summary>The drive an open folder is on, as "\\?\Volume{...}\", with its serial number; null when it is no NTFS drive of this PC.</summary>
    public static (string Volume, uint Serial)? NtfsVolume(SafeFileHandle h)
    {
        var system = new char[64];
        if (!GetVolumeInformationByHandleW(h, 0, 0, out var serial, out _, out _, system, 64) || new string(system).TrimEnd('\0') != "NTFS") return null;
        var path = new char[1024];
        var n = GetFinalPathNameByHandleW(h, path, (uint)path.Length, 1); // 1: the drive by its GUID
        if (n > path.Length)
        {
            path = new char[n];
            n = GetFinalPathNameByHandleW(h, path, n, 1);
        }
        var full = new string(path, 0, (int)Math.Min(n, path.Length));
        return full.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) && full.IndexOf('}') is > 0 and var end ? (full[..(end + 1)] + "\\", serial) : null;
    }

    /// <summary>For the tests: the bus every drive is said to be on.</summary>
    internal static int? TestBus;

    /// <summary>How a drive ("\\?\Volume{...}\") is connected, as Windows numbers it (7 USB, 11 SATA, 17 NVMe); 0 when Windows does not say.</summary>
    public static int Bus(string volume)
    {
        if (TestBus is { } bus) return bus;
        using var h = CreateFileW(volume.TrimEnd('\\'), 0, ShareAll, 0, OpenExisting, 0, 0);
        var b = new byte[1024];
        return !h.IsInvalid && DeviceIoControl(h, 0x2D1400, new byte[12], 12, b, b.Length, out var n, 0) && n >= 32 ? BitConverter.ToInt32(b, 28) : 0; // IOCTL_STORAGE_QUERY_PROPERTY
    }
}
