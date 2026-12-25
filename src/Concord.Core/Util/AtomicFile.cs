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

    /// <summary>Deletes the temporary files (TempFor) a hard kill left in a workspace's state, cache and decisions folders:
    /// those whose writer process is gone, or whose pid now belongs to a process started after the file was made. A
    /// write in progress (its process alive) is never touched. Returns how many were deleted.</summary>
    public static int CleanStale(string workspaceRoot)
    {
        var deleted = 0;
        foreach (var dir in new[] { "state", "cache", "decisions" }.Select(d => Path.Combine(workspaceRoot, d)).Where(Directory.Exists))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, ".*.tmp", SearchOption.AllDirectories).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in files)
            {
                var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(f), @"^\..+\.(\d+)\.[0-9a-f]{32}\.tmp$");
                if (!m.Success || !int.TryParse(m.Groups[1].Value, out var pid) || pid == Environment.ProcessId || Alive(pid, File.GetCreationTimeUtc(f))) continue;
                try { File.Delete(f); deleted++; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        return deleted;
    }

    /// <summary>Deletes the temporary files earlier writes of this same path left when their process was killed (review
    /// 22 Dec, C45): CleanStale sees only a workspace's own folders, so a hard kill during a write into MO2's profile or
    /// mods folder left a .modlist.txt.&lt;pid&gt;.&lt;guid&gt;.tmp there for good. Only a gone writer's files go, as in
    /// CleanStale; this process's own (another write of the same file now) stay. Never fails the write it follows.</summary>
    internal static void CleanLeftovers(string full)
    {
        try
        {
            var name = Path.GetFileName(full);
            var own = new System.Text.RegularExpressions.Regex(@"^\." + System.Text.RegularExpressions.Regex.Escape(name) + @"\.(\d+)\.[0-9a-f]{32}\.tmp$");
            foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(full)!, "." + name + ".*.tmp"))
            {
                var m = own.Match(Path.GetFileName(f));
                if (!m.Success || !int.TryParse(m.Groups[1].Value, out var pid) || pid == Environment.ProcessId || Alive(pid, File.GetCreationTimeUtc(f))) continue;
                try { File.Delete(f); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    /// <summary>The process that wrote something then is still running (its pid is alive and was started before that).</summary>
    internal static bool Alive(int pid, DateTime thenUtc)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return p.StartTime.ToUniversalTime() <= thenUtc.AddSeconds(2);
        }
        catch (ArgumentException) { return false; } // no such process
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return true; }
    }

    /// <summary>The temporary file a write of this path uses (tests: none is left behind).</summary>
    internal static string TempFor(string path) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Path.GetFileName(path)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");

    /// <summary>Tests only: called after each file written and each folder or file moved, on the same thread: every point
    /// where a crash or a power cut could stop a change half way.</summary>
    [ThreadStatic] internal static Action? WrittenForTest;

    /// <summary>Tests only: called before each file is written, on the same thread: a full disk throws here.</summary>
    [ThreadStatic] internal static Action? WritingForTest;

    /// <summary>A workspace the running command only reads (nobody named it): a write under it is refused.</summary>
    public static string? ReadOnlyRoot { get; set; }

    /// <summary>Writes through the given action into a temporary file, then renames it over the target (asked again for
    /// up to ~2 s while another process holds the target open).</summary>
    public static void Write(string path, Action<Stream> fill, DateTime? lastWriteUtc = null)
    {
        var full = Path.GetFullPath(path);
        if (ReadOnlyRoot is { Length: > 0 } root && full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"nothing was written: no workspace was named, and this would change {full}. If you mean that one, add --workspace \"{root}\"");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = TempFor(full);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
            {
                WritingForTest?.Invoke();
                fill(fs);
                fs.Flush(flushToDisk: true);
            }
            if (lastWriteUtc is { } t) File.SetLastWriteTimeUtc(tmp, t);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tmp, full, overwrite: true);
                    CleanLeftovers(full);
                    WrittenForTest?.Invoke();
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 20 && File.Exists(tmp))
                {
                    // a reader (MO2, an editor, the game) holds the target open without delete sharing: ask again
                    Thread.Sleep(100);
                }
                // Windows' own words here name no file ("Access to the path is denied.")
                catch (UnauthorizedAccessException e) { throw new UnauthorizedAccessException($"could not write {full}: {e.Message}", e); }
                catch (IOException e) when (e.GetType() == typeof(IOException)) { throw new IOException($"could not write {full}: {e.Message}", e.HResult); }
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
