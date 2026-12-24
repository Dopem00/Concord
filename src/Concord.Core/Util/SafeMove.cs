namespace Concord.Core.Util;

/// <summary>Moves a folder or a file whole or not at all, also to another drive (review 22 Dec, M2 and M8). On one drive it
/// is a rename. Between drives, where Windows cannot rename: copy, compare every byte, then delete the original. When any
/// step fails, the original is still whole in its place, no half copy is left, and the error names the folder or file.
/// Turn a mod off, or close a change, only after this has returned.</summary>
public static class SafeMove
{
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
        rename = (a, b) => Patient(() => once(a, b));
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
                rename(part, to);
                part = to;
                rename(from, gone);
            }
            catch
            {
                try { if (Directory.Exists(part) || System.IO.File.Exists(part)) delete(part); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                throw;
            }
            try { delete(gone); AtomicFile.WrittenForTest?.Invoke(); return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return gone; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"{from} could not be moved to {to} and stays where it is ({e.Message.TrimEnd('.')}). A program may have a file in it open: close it and try again", e);
        }
    }

    /// <summary>A virus scanner or the search index opens new files for a few milliseconds, and Windows refuses to rename a
    /// folder meanwhile (measured 23 Dec: about 7 ms): asked again for under a second, then the refusal stands.</summary>
    private static void Patient(Action rename)
    {
        for (var wait = 25; ; wait *= 2)
            try { rename(); return; }
            catch (Exception e) when (wait <= 400 && e is IOException or UnauthorizedAccessException && e.HResult != NotSameDevice) { Thread.Sleep(wait); }
    }

    private static bool SameRoot(string a, string b) =>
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
