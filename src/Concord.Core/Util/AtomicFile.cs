using System.Text;

namespace Concord.Core.Util;

/// <summary>Every file Concord writes is written whole or not at all: the bytes go to a temporary file beside the target
/// (unique per writer), are flushed to disk, and then replace the target in one rename. A crash, a full disk or a reader
/// holding the file never leaves a truncated plugins.txt / modlist.txt / report behind (19 Dec: a script that wrote
/// plugins.txt in place left it half written). Same defaults as File.WriteAll*: UTF-8 without a BOM, Environment.NewLine.</summary>
public static class AtomicFile
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public static void WriteAllText(string path, string text) => WriteAllText(path, text, Utf8);

    public static void WriteAllText(string path, string text, Encoding encoding) => Write(path, s =>
    {
        var pre = encoding.GetPreamble();
        if (pre.Length > 0) s.Write(pre);
        s.Write(encoding.GetBytes(text));
    });

    public static void WriteAllLines(string path, IEnumerable<string> lines) => WriteAllLines(path, lines, Utf8);

    public static void WriteAllLines(string path, IEnumerable<string> lines, Encoding encoding) => Write(path, s =>
    {
        using var w = new StreamWriter(s, encoding, 1 << 16, leaveOpen: true);
        foreach (var l in lines) w.WriteLine(l);
    });

    public static void WriteAllBytes(string path, byte[] bytes) => Write(path, s => s.Write(bytes));

    /// <summary>File.Copy(from, to, overwrite: true) without a moment where the target is half copied.</summary>
    public static void Copy(string from, string to) => Write(to, s =>
    {
        using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        src.CopyTo(s);
    }, File.GetLastWriteTimeUtc(from));

    /// <summary>The temporary file a write of this path uses (tests: none is left behind).</summary>
    internal static string TempFor(string path) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Path.GetFileName(path)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");

    /// <summary>Writes through the given action into a temporary file, then renames it over the target (asked again for
    /// up to ~2 s while another process holds the target open).</summary>
    public static void Write(string path, Action<Stream> fill, DateTime? lastWriteUtc = null)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = TempFor(full);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
            {
                fill(fs);
                fs.Flush(flushToDisk: true);
            }
            if (lastWriteUtc is { } t) File.SetLastWriteTimeUtc(tmp, t);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tmp, full, overwrite: true);
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 20 && File.Exists(tmp))
                {
                    // a reader (MO2, an editor, the game) holds the target open without delete sharing: ask again
                    Thread.Sleep(100);
                }
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
