namespace Concord.TestSupport;

/// <summary>One temp folder for a whole test run, gone at its end: %TEMP%\concord-tests\ID. The test runners once left about
/// 78,000 folders in TEMP. TEMP and TMP point into it, so what a test and the programs it starts put there goes with it.
/// A run that was killed leaves its folder; the next run removes it.</summary>
public sealed class TestTemp : IDisposable
{
    public string Dir { get; }
    private readonly FileStream _lock;
    private readonly (string? Temp, string? Tmp) _before;

    public TestTemp() : this(Path.Combine(Path.GetTempPath(), "concord-tests")) { }

    public TestTemp(string home)
    {
        Directory.CreateDirectory(home);
        // the lock is there before the folder and Windows deletes it with the process, however that ends: a folder without one is over
        var id = $"{Environment.ProcessId}-{DateTime.UtcNow.Ticks % 100_000:x}";
        _lock = new FileStream(Path.Combine(home, id + ".lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        foreach (var old in Directory.GetDirectories(home))
            if (!File.Exists(old + ".lock")) Remove(old);
        Dir = Directory.CreateDirectory(Path.Combine(home, id)).FullName;
        _before = (Environment.GetEnvironmentVariable("TEMP"), Environment.GetEnvironmentVariable("TMP"));
        Environment.SetEnvironmentVariable("TEMP", Dir);
        Environment.SetEnvironmentVariable("TMP", Dir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("TEMP", _before.Temp);
        Environment.SetEnvironmentVariable("TMP", _before.Tmp);
        // a program a test has just ended lets go of its files a moment later
        for (var i = 0; i < 20 && !Remove(Dir); i++) Thread.Sleep(250);
        if (Directory.Exists(Dir)) Console.WriteLine($"note: the test folder {Dir} could not be removed whole; the next run tries again");
        _lock.Dispose();
    }

    /// <summary>Deletes a folder with its read-only files. A link in it goes, what it leads to stays.</summary>
    public static bool Remove(string dir)
    {
        try
        {
            // the folder itself is a link: only the link goes
            if (new DirectoryInfo(dir) is { Exists: true } link && link.Attributes.HasFlag(FileAttributes.ReparsePoint)) { link.Delete(); return !Directory.Exists(dir); }
            foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if (e is DirectoryInfo && (e.Attributes & FileAttributes.ReparsePoint) == 0) { Remove(e.FullName); continue; }
                try
                {
                    if ((e.Attributes & FileAttributes.ReadOnly) != 0 && (e.Attributes & FileAttributes.ReparsePoint) == 0) e.Attributes = FileAttributes.Normal;
                    e.Delete();
                }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            }
            var own = new DirectoryInfo(dir);
            if ((own.Attributes & FileAttributes.ReadOnly) != 0) own.Attributes = FileAttributes.Directory;
            own.Delete();
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        return !Directory.Exists(dir);
    }
}
