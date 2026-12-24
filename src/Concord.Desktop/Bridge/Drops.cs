using System.Runtime.InteropServices;

namespace Concord.Desktop.Bridge;

/// <summary>Drops (DESIGN 8 "Drag and drop", route B, Grok round 3): the window itself takes the drop (WebView2's
/// AllowExternalDrop is off), so the paths are the ones Windows hands over, folders included. The page never sees a
/// path before the folder check: it gets a drop id and where the pointer was, answers which drop zone that is
/// (drop.route), and the host runs the folder check on the path it kept. Several items: the first is used, the page is
/// told how many more there were. A shortcut (.lnk) is resolved to its target first (DESIGN 10, .lnk row).</summary>
public sealed class Drops
{
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, (string Path, DateTime Until)> _open = [];

    public sealed record Dropped(string DropId, string Path, int Count, bool Shortcut, bool ShortcutBroken);

    /// <summary>A drop from Windows; null when it held no paths.</summary>
    public Dropped? Take(IReadOnlyList<string>? paths)
    {
        var list = (paths ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (list.Count == 0) return null;
        var first = list[0];
        bool shortcut = false, broken = false;
        if (first.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            shortcut = true;
            var target = ShellLink.Target(first);
            if (target == null) broken = true;
            else first = target;
        }
        return new Dropped(Keep(first), first, list.Count, shortcut, broken);
    }

    /// <summary>Keeps a path under a new drop id: a dropped folder that holds several tools waits for the page's answer
    /// (which tool) under this id, so the page still never hands the host a path.</summary>
    public string Keep(string path)
    {
        var id = "d" + Guid.NewGuid().ToString("N")[..12];
        lock (_open)
        {
            foreach (var old in _open.Where(kv => kv.Value.Until < DateTime.UtcNow).Select(kv => kv.Key).ToList()) _open.Remove(old);
            _open[id] = (path, DateTime.UtcNow + Life);
        }
        return id;
    }

    /// <summary>The kept path of a drop, once.</summary>
    public string Claim(string dropId)
    {
        lock (_open)
        {
            if (_open.Remove(dropId, out var d) && d.Until >= DateTime.UtcNow) return d.Path;
        }
        throw new BridgeError("drop-gone", "that drop is no longer known; drop it again");
    }
}

/// <summary>Reads a Windows shortcut's target through the shell's own IShellLink (no WScript).</summary>
public static class ShellLink
{
    public static string? Target(string lnkPath)
    {
        if (!File.Exists(lnkPath)) return null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), throwOnError: true)!;
            var obj = Activator.CreateInstance(type)!;
            try
            {
                ((IPersistFile)obj).Load(lnkPath, 0);
                var link = (IShellLinkW)obj;
                var buf = new char[1024];
                link.GetPath(buf, buf.Length, IntPtr.Zero, 0);
                var target = new string(buf, 0, Array.IndexOf(buf, '\0') is var n and >= 0 ? n : buf.Length);
                return target.Length > 0 ? target : null;
            }
            finally { Marshal.ReleaseComObject(obj); }
        }
        // IOException: another program holds the .lnk (a sharing violation comes back as one, not as a COMException)
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or ArgumentException or IOException) { return null; }
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] pszFile, int cch, IntPtr pfd, uint fFlags);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
    }
}
