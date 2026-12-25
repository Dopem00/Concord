using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Core.Setup;
using Concord.TestSupport;

namespace Concord.Tests;

/// <summary>The fence of every test run (tests\Fence.cs): no folder and no program of this PC's owner is in reach.</summary>
public static class FenceTests
{
    private const string OutsideVar = "CONCORD_TEST_OUTSIDE";

    [Test]
    public static void No_folder_and_no_program_of_this_PC_is_in_reach()
    {
        Assert.Equal("", string.Join("; ", Fence.Gaps()), "the fence stands");
        var env = AppEnv.Current();
        foreach (var dir in new[] { env.Home, env.AppData, env.LocalAppData, Concord.Core.Util.UserFolders.LocalAppData() })
            Assert.True(Path.GetFullPath(dir + "\\").StartsWith(Fence.Home + "\\", StringComparison.OrdinalIgnoreCase), $"{dir} is in {Fence.Home}");
        // what Concord finds by itself: nothing but 7-Zip in its usual folder, which it only starts
        var tools = Json("tools", "--json")["tools"]!.AsArray();
        Assert.True(tools.Count > 3, "the helper programs are listed");
        foreach (var t in tools)
            if (t!["path"]?.GetValue<string>() is { } path && t["name"]!.GetValue<string>() != "7z")
                Assert.True(path.StartsWith(Fence.Home, StringComparison.OrdinalIgnoreCase) || path.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase), $"{t["name"]}: {path} is a program of this PC");
    }

    /// <summary>25 Dec 2026, played again with a made-up file: ffmpeg.exe lies in a folder on PATH, and a test run starts.</summary>
    [Test]
    public static void A_program_on_the_PATH_outside_is_not_found_by_a_test_run()
    {
        var dir = Directory.CreateTempSubdirectory("concord-outside-").FullName;
        var path = Environment.GetEnvironmentVariable("PATH");
        try
        {
            var exe = Path.Combine(dir, "ffmpeg.exe");
            File.WriteAllText(exe, "somebody's ffmpeg");
            Environment.SetEnvironmentVariable("PATH", dir + ";" + path);
            Assert.Equal(exe, Preflight.FindFfmpeg().Path, "without the fence Concord finds it, so this test can see a difference");
            Assert.Contains(dir, string.Join("; ", Fence.Gaps()), "and the fence says that it does not stand");
            var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Concord.Tests.exe"), $"{nameof(FenceTests)}.{nameof(The_run_inside_finds_nothing)}")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, Environment = { [OutsideVar] = exe, ["CLAUDE_CONFIG_DIR"] = dir, ["USERPROFILE"] = dir } };
            using var p = Process.Start(psi)!;
            var said = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0 && said.Contains("1 passed, 0 failed"), said);
            Assert.Equal("somebody's ffmpeg", File.ReadAllText(exe), "and the file is as it was");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            Directory.Delete(dir, true);
        }
    }

    /// <summary>The run of the test above, inside; on its own it has nothing to look at.</summary>
    [Test]
    public static void The_run_inside_finds_nothing()
    {
        if (Environment.GetEnvironmentVariable(OutsideVar) is not { Length: > 0 } exe) return;
        Assert.True(File.Exists(exe), "the file outside is there");
        Assert.Equal("", string.Join("; ", Fence.Gaps()), "the fence stands");
        Assert.Null(Preflight.FindFfmpeg().Path, "ffmpeg is not found");
        Assert.False(Json("tools", "--json").ToJsonString().Contains(Path.GetFileName(Path.GetDirectoryName(exe))!, StringComparison.OrdinalIgnoreCase), "and 'concord tools' names nothing from there");
    }

    [Test]
    public static void A_stand_in_for_the_Recycle_Bin_refuses_a_folder_that_is_not_the_tests()
    {
        var (own, other) = (Directory.CreateTempSubdirectory("concord-own-").FullName, Directory.CreateTempSubdirectory("concord-other-").FullName);
        try
        {
            var mine = Directory.CreateDirectory(Path.Combine(own, "tools", "ffmpeg")).FullName;
            File.WriteAllText(Path.Combine(mine, "a.txt"), "x");
            Fence.Recycle(own, mine);
            Assert.False(Directory.Exists(mine), "the test's own folder goes");
            Assert.Equal(0, Fence.Refused().Count, "nothing was refused");

            File.WriteAllText(Path.Combine(other, "a.txt"), "x");
            Assert.True(Link(Path.Combine(own, "link"), other), "a link into the other folder");
            Directory.CreateDirectory(Path.Combine(other, "deep"));
            string[] bad = [other, own, Path.Combine(own, "..", Path.GetFileName(other)), own + "-2", Path.Combine(own, "link", "deep")];
            foreach (var p in bad)
            {
                var refused = false;
                try { Fence.Recycle(own, p); }
                catch (InvalidOperationException) { refused = true; }
                Assert.True(refused, $"{p} is refused");
            }
            Assert.Equal(string.Join("|", bad), string.Join("|", Fence.Refused()), "and the run is told, also when Concord catches the error");
            var note = Path.Combine(Fence.Home, "AppData", "Local", "Concord", "note.json");
            Assert.Equal(note, Fence.Own(own, note, orHome: true), "the made-up home of the run, only where a stand-in says so");
            foreach (var (p, home) in new[] { (note, false), (other, true), (Fence.Home, true) })
            {
                var refused = false;
                try { Fence.Own(own, p, home); }
                catch (InvalidOperationException) { refused = true; }
                Assert.True(refused, $"{p} is refused (orHome: {home})");
            }
            Assert.True(File.Exists(Path.Combine(other, "a.txt")) && Directory.Exists(Path.Combine(other, "deep")), "the other folder is whole");
        }
        finally
        {
            Fence.Refused();
            if (Directory.Exists(Path.Combine(own, "link"))) Directory.Delete(Path.Combine(own, "link")); // the link only: with it a whole delete stops
            Directory.Delete(own, true);
            Directory.Delete(other, true);
        }
    }

    private static bool Link(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", link, target }, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0;
    }

    private static JsonNode Json(params string[] args)
    {
        var (sw, o) = (new StringWriter(), Console.Out);
        Console.SetOut(sw);
        try { Concord.Cli.Program.Dispatch(args); }
        finally { Console.SetOut(o); }
        return JsonNode.Parse(sw.ToString())!;
    }
}
