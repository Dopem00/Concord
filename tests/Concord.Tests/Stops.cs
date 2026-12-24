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

    private static void Empty(string folder)
    {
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
