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

    /// <summary>Moves path to the Recycle Bin; throws IOException when Windows refused (a file in use, no Recycle Bin on
    /// that drive makes the shell delete it for good, which FOF_ALLOWUNDO cannot prevent - Concord only recycles inside
    /// its own folder).</summary>
    public static void Send(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full)) return;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("the Recycle Bin is Windows only");
        var op = new ShFileOp { Func = FoDelete, From = full + "\0\0", Flags = Flags };
        var rc = SHFileOperationW(ref op);
        if (rc != 0 || op.AnyAborted || File.Exists(full) || Directory.Exists(full))
            throw new IOException($"Windows did not move {full} to the Recycle Bin (code {rc}); is a file in it in use?");
    }
}
