using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>A change stopped at every point where a crash or a power cut could stop it: the folder as it was after each file
/// written and each folder moved, put back in its place, one after the other.</summary>
internal static class Stops
{
    /// <summary>Runs the change once; then, for each point in it, puts the folder back as it was at that point and calls check
    /// with the point's number. Returns how many points there were.</summary>
    public static int Each(string folder, Action change, Action<int> check)
    {
        var shots = Directory.CreateTempSubdirectory("concord-stops-").FullName;
        try
        {
            var n = 0;
            AtomicFile.WrittenForTest = () => CopyAll(folder, Path.Combine(shots, (++n).ToString("000")));
            try { change(); }
            finally { AtomicFile.WrittenForTest = null; }
            for (var i = 1; i <= n; i++)
            {
                Empty(folder);
                CopyAll(Path.Combine(shots, i.ToString("000")), folder);
                check(i);
            }
            return n;
        }
        finally { Directory.Delete(shots, true); }
    }

    /// <summary>The disk is full from the first file on, then from the second on, and so on until the change needs no more
    /// files than there is room for. change runs with the disk full and returns what the player read (null: it worked); check
    /// runs with room on it again.
    /// The folder is put back before each. Returns how many times it was full.</summary>
    public static int FullDisk(string folder, Func<string?> change, Action<int, string> check)
    {
        var shot = Directory.CreateTempSubdirectory("concord-full-").FullName;
        try
        {
            CopyAll(folder, shot);
            for (var room = 0; ; room++)
            {
                Empty(folder);
                CopyAll(shot, folder);
                var n = 0;
                string? hit;
                AtomicFile.WritingForTest = () => { if (n++ >= room) throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)); };
                try { hit = change(); }
                finally { AtomicFile.WritingForTest = null; }
                if (hit == null) return room;
                check(room, hit);
            }
        }
        finally { Directory.Delete(shot, true); }
    }

    /// <summary>The path, if it lies inside a folder a test made for itself in TEMP. A test deletes nothing else.</summary>
    public static string Own(string path)
    {
        var (full, temp) = (Path.GetFullPath(path), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) + Path.DirectorySeparatorChar);
        if (!full.StartsWith(temp + "concord-", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"{full} is not in a folder of this test: nothing is deleted");
        return full;
    }

    private static void Empty(string folder)
    {
        Own(folder);
        foreach (var d in Directory.GetDirectories(folder)) Directory.Delete(d, true);
        foreach (var f in Directory.GetFiles(folder)) File.Delete(f);
    }

    /// <summary>All but the lock the running command holds open: it goes with the process.</summary>
    public static void CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            if (Path.GetFileName(f) != ".write.lock") File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }
}
