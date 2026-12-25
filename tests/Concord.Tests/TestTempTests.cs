using Concord.TestSupport;

namespace Concord.Tests;

/// <summary>The one temp folder of a test run (tests/TestTemp.cs): all of it goes at the end, a link's target stays.</summary>
public static class TestTempTests
{
    [Test]
    public static void ARunLeavesNothingInTemp()
    {
        var home = Directory.CreateTempSubdirectory("concord-tt-").FullName;
        var before = Path.GetTempPath();
        var outside = Directory.CreateDirectory(Path.Combine(home, "..", "tt-outside-" + Path.GetFileName(home))).FullName;
        File.WriteAllText(Path.Combine(outside, "mine.txt"), "stays");
        var killed = Directory.CreateDirectory(Path.Combine(home, "1234-ab", "sub")).Parent!.FullName;
        var living = Directory.CreateDirectory(Path.Combine(home, "99-cd")).FullName;
        File.WriteAllText(living + ".lock", "");
        StartFreshTests.Junction(Path.Combine(home, "77-ef"), outside);
        string made;
        using (var run = new TestTemp(home))
        {
            Assert.False(Directory.Exists(killed), "the folder of a run that was killed goes at the next start");
            Assert.True(Directory.Exists(living), "the folder of a run that still goes on stays");
            made = Directory.CreateTempSubdirectory("concord-x-").FullName;
            Assert.True(made.StartsWith(run.Dir, StringComparison.OrdinalIgnoreCase), "temp folders of a test lie in the run's own: " + made);
            var locked = Path.Combine(made, "read only.txt");
            File.WriteAllText(locked, "x");
            File.SetAttributes(locked, FileAttributes.ReadOnly);
            StartFreshTests.Junction(Path.Combine(made, "link"), outside);
        }
        Assert.False(Directory.Exists(made), "gone with the run, the read-only file too");
        Assert.Equal(before, Path.GetTempPath(), "TEMP is as it was");
        Assert.Equal("stays", File.ReadAllText(Path.Combine(outside, "mine.txt")), "what a link leads to stays");
        Assert.Equal(1, Directory.GetDirectories(home).Length, "only the living run is left");
    }
}
