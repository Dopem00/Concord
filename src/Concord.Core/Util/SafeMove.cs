namespace Concord.Core.Util;

/// <summary>Moves a folder or a file whole or not at all, also to another drive (review 22 Dec, M2 and M8). On one drive it
/// is a rename. Between drives, where Windows cannot rename: copy, compare every byte, then delete the original. When any
/// step fails, the original is still whole in its place, no half copy is left, and the error names the folder or file.
/// Turn a mod off, or close a change, only after this has returned.</summary>
public static class SafeMove
{
    /// <summary>The path itself, or with a number behind it when something is there already.</summary>
    public static string Free(string path)
    {
        var free = path;
        for (var i = 2; Directory.Exists(free); i++) free = $"{path} ({i})";
        return free;
    }

    /// <summary>The folders a stop between two drives left beside this one: a copy that was not whole yet, or the original after
    /// its copy was whole. One of them can have been stopped on its own way out again.</summary>
    public static List<string> Leftovers(string path)
    {
        var (parent, name) = (Path.GetDirectoryName(path), Path.GetFileName(path));
        if (!Directory.Exists(parent)) return [];
        return [.. Directory.GetDirectories(parent).Where(d => Path.GetFileName(d) is var n && n.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
            System.Text.RegularExpressions.Regex.IsMatch(n[name.Length..], @"^(\.concord-(part|moved)-[0-9a-f]{32})+$"))];
    }

    private const int NotSameDevice = unchecked((int)0x80070011);

    /// <summary>Moves the folder from to the new path to (its parent is made). Throws an IOException when it cannot:
    /// nothing has moved then. Returns null, or the path of a leftover the original's delete could not remove: the move
    /// itself is complete then.</summary>
    public static string? Folder(string from, string to)
    {
        if (!Directory.Exists(from)) throw new IOException($"{from} is not there: nothing moved");
        if (Directory.Exists(to) || System.IO.File.Exists(to)) throw new IOException($"{to} exists already: {from} stays where it is");
        return Move(from, to, Directory.Move, CopyFolder, d => { Writable(d); Directory.Delete(d, true); });
    }

    /// <summary>Folder, for one file.</summary>
    public static string? File(string from, string to)
    {
        if (!System.IO.File.Exists(from)) throw new IOException($"{from} is not there: nothing moved");
        if (Directory.Exists(to) || System.IO.File.Exists(to)) throw new IOException($"{to} exists already: {from} stays where it is");
        return Move(from, to, System.IO.File.Move, CopyFile, f => { System.IO.File.SetAttributes(f, FileAttributes.Normal); System.IO.File.Delete(f); });
    }

    private static string? Move(string from, string to, Action<string, string> rename, Action<string, string> copy, Action<string> delete)
    {
        from = Path.TrimEndingDirectorySeparator(from);
        to = Path.TrimEndingDirectorySeparator(to);
        var once = rename;
        rename = (a, b) => Patient(() => once(a, b), 800);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (SameRoot(from, to))
                try { rename(from, to); AtomicFile.WrittenForTest?.Invoke(); return null; }
                catch (IOException e) when (e.HResult == NotSameDevice) { }   // a drive mounted as a folder
            // the copy gets its name only when it is whole; the original is renamed first, which Windows refuses while
            // any file in it is open, so the delete does not stop half way
            var part = $"{to}.concord-part-{Guid.NewGuid():N}";
            var gone = $"{from}.concord-moved-{Guid.NewGuid():N}";
            try
            {
                copy(from, part);
                AtomicFile.WrittenForTest?.Invoke();
                rename(part, to);
                part = to;
                AtomicFile.WrittenForTest?.Invoke();   // a stop here leaves both
                rename(from, gone);
            }
            catch
            {
                try { if (Directory.Exists(part) || System.IO.File.Exists(part)) delete(part); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                throw;
            }
            AtomicFile.WrittenForTest?.Invoke();
            try { delete(gone); AtomicFile.WrittenForTest?.Invoke(); return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return gone; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"{from} could not be moved to {to} and stays where it is ({e.Message.TrimEnd('.')}). A program may have a file in it open: close it and try again", e);
        }
    }

    /// <summary>One rename, asked again while another program holds a file of it: a virus scanner or the search index opens new files
    /// for a moment (measured 23 Dec: about 7 ms), and Windows refuses to rename a folder meanwhile. After the time given (an install
    /// or update: a few seconds) the refusal stands. Every other error stands at once.</summary>
    public static void Patient(Action rename, int milliseconds = 3000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var wait = 25; ; wait = Math.Min(wait * 2, 200))
            try { rename(); return; }
            catch (Exception e) when (Held(e) && clock.ElapsedMilliseconds < milliseconds) { Thread.Sleep(wait); }
    }

    /// <summary>Windows says "access denied" or "in use": another program holds the file, maybe only for a moment.</summary>
    public static bool Held(Exception e) => e is IOException or UnauthorizedAccessException && (e.HResult & 0xFFFF) is 5 or 32 or 33;

    /// <summary>Tests: every move goes the long way, as between two drives.</summary>
    internal static bool OtherDriveForTest;

    private static bool SameRoot(string a, string b) => !OtherDriveForTest &&
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) CopyFile(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }

    private static void CopyFile(string from, string to)
    {
        System.IO.File.Copy(from, to);
        if (!Same(from, to)) throw new IOException($"the copy of {from} is not the same as the original");
    }

    private static bool Same(string a, string b)
    {
        using var x = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        using var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        if (x.Length != y.Length) return false;
        byte[] p = new byte[1 << 17], q = new byte[1 << 17];
        while (true)
        {
            var n = x.ReadAtLeast(p, p.Length, false);
            if (y.ReadAtLeast(q, q.Length, false) != n || !p.AsSpan(0, n).SequenceEqual(q.AsSpan(0, n))) return false;
            if (n == 0) return true;
        }
    }

    /// <summary>Windows does not delete a read-only file.</summary>
    private static void Writable(string dir)
    {
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            if ((System.IO.File.GetAttributes(f) & FileAttributes.ReadOnly) != 0) System.IO.File.SetAttributes(f, FileAttributes.Normal);
    }
}
