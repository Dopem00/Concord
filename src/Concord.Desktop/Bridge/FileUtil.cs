using System.Text;

namespace Concord.Desktop.Bridge;

/// <summary>The window's own file writes: whole or not at all, the same way Concord's AtomicFile writes (a temporary file
/// beside the target, flushed, then one rename). The window writes only its own files (settings, gui\running.json,
/// gui\cancel); Concord's state files are only ever read.</summary>
public static class FileUtil
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public static void WriteAtomic(string path, string text)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(Utf8.GetBytes(text));
                fs.Flush(flushToDisk: true);
            }
            for (var attempt = 0; ; attempt++)
            {
                try { File.Move(tmp, full, overwrite: true); return; }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 20) { Thread.Sleep(100); }
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
    }

    /// <summary>A temporary file of an atomic write (Concord's ".name.pid.guid.tmp", houseCARL's binding cache ".pid.tmp",
    /// anything ending in .tmp): never read, listed or reported as a change. A hard-killed writer can leave one behind
    /// (Grok round 2, Stop); it is harmless and the next writer of that file does not depend on it.</summary>
    public static bool IsTemp(string name) => name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
}
