using System.Runtime.InteropServices;

namespace Concord.Core.Util;

/// <summary>Sends a file or folder to the Windows Recycle Bin (shell SHFileOperation with undo, no dialogs), so a removal
/// Concord makes can be taken back from the Recycle Bin.</summary>
public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOp
    {
        public IntPtr Hwnd;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool AnyAborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref ShFileOp op);

    private const uint FoDelete = 3;
    // FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI | FOF_NOCONFIRMMKDIR
    private const ushort Flags = 0x0004 | 0x0010 | 0x0040 | 0x0400 | 0x0200;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNameW(string file, [Out] char[] volumePath, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, [Out] char[] volumeName, int length);

    /// <summary>Why Windows would delete path for good instead of keeping it in a Recycle Bin (a USB stick, a network
    /// share, the bin turned off, a folder larger than the bin, a path in it that is too long); null = it goes to the bin. FOF_ALLOWUNDO does not say so
    /// by itself: the shell deletes and reports success. Anything that cannot be told counts as no bin.</summary>
    public static string? WhyNone(string path)
    {
        if (!OperatingSystem.IsWindows()) return "the Recycle Bin is Windows only";
        try
        {
            var full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) return "a network folder has no Recycle Bin";
            var buf = new char[1024];
            if (!GetVolumePathNameW(full, buf, buf.Length)) return "Windows does not say which drive it is on";
            var root = Text(buf);
            if (TooLong(full) is { } deep) return $"a path in it is too long for the Recycle Bin ({deep})";
            var type = new DriveInfo(root).DriveType;
            if (type != DriveType.Fixed) return $"{root} has no Recycle Bin ({(type == DriveType.Network ? "a network drive" : type == DriveType.Removable ? "a removable drive" : "not a fixed drive")})";
            var name = new char[64];
            if (!GetVolumeNameForVolumeMountPointW(root, name, name.Length)) return $"Windows does not say whether {root} has a Recycle Bin";
            var volume = Text(name);
            var guid = volume[volume.IndexOf('{')..(volume.IndexOf('}') + 1)];
            using var policyUser = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PolicyKey);
            using var policyPc = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(PolicyKey);
            using var bin = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(BinKey + guid);
            return WhyNone(root, policyUser?.GetValue("NoRecycleFiles") as int? ?? policyPc?.GetValue("NoRecycleFiles") as int?,
                bin?.GetValue("NukeOnDelete") as int?, bin?.GetValue("MaxCapacity") as int?, () => Size(full));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return $"Concord could not tell whether that drive has a Recycle Bin ({e.Message.Split('\n')[0]})";
        }
    }

    /// <summary>The same from the settings read: the policy that turns every bin off, the drive's own "do not move files
    /// to the Recycle Bin", and its size in MB.</summary>
    public static string? WhyNone(string root, int? policy, int? nuke, int? maxMb, Func<long> size) =>
        policy == 1 || nuke == 1 ? $"the Recycle Bin of {root} is turned off"
        : maxMb is { } mb && size() > (uint)mb * 1024L * 1024 ? $"it is larger than the Recycle Bin of {root}"
        : null;

    private const string PolicyKey = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
    private const string BinKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\";

    private static string Text(char[] buf) => new(buf, 0, Math.Max(0, Array.IndexOf(buf, '\0')));

    /// <summary>The first path the bin does not keep: with a file of 260 characters or more in it the shell deletes the whole
    /// folder for good and reports success (measured on Windows 11, 24 Dec 2026).</summary>
    private static string? TooLong(string path) => path.Length > LongestPath ? path
        : !Directory.Exists(path) ? null
        : Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories).FirstOrDefault(p => p.Length > LongestPath);

    internal const int LongestPath = 259;

    private static long Size(string path) => File.Exists(path) ? new FileInfo(path).Length
        : !Directory.Exists(path) ? 0
        : new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    /// <summary>Moves path to the Recycle Bin; throws IOException when Windows refused (a file in use) and when there is no
    /// bin for it (WhyNone): never deletes for good.</summary>
    public static void Send(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full)) return;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("the Recycle Bin is Windows only");
        if (WhyNone(full) is { } why) throw new IOException($"{full} was not deleted: {why}");
        var op = new ShFileOp { Func = FoDelete, From = full + "\0\0", Flags = Flags };
        var rc = SHFileOperationW(ref op);
        if (rc != 0 || op.AnyAborted || File.Exists(full) || Directory.Exists(full))
            throw new IOException($"Windows did not move {full} to the Recycle Bin (code {rc}); is a file in it in use?");
    }
}
