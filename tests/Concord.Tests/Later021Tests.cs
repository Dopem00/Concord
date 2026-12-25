using System.IO.Compression;
using Concord.Core.Setup;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>0.2.1, the leftover items of the final 0.2.0 review: a drive with no Recycle Bin, a tools.json that does not
/// parse. Temp folders only.</summary>
public static class Later021Tests
{
    // ---------------------------------------------------------------- 1: no Recycle Bin

    /// <summary>Concord's folder in a temp root on a "drive" with no Recycle Bin: whatever would be sent there is gone for
    /// good, as Windows does it.</summary>
    private static void WithTools(Action<string> body)
    {
        var root = Directory.CreateTempSubdirectory("concord-later-").FullName;
        var (recycle, noBin) = (ToolInstall.Recycle, ToolInstall.NoBin);
        var hc = Environment.GetEnvironmentVariable("CONCORD_HOUSECARL");
        try
        {
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", null);
            ToolFinder.ConcordDirOverride = Path.Combine(root, "Concord");
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            foreach (var t in ToolFinder.Known) ToolFinder.Forget(t.Name);
            ToolInstall.Recycle = p => TestSupport.Fence.Recycle(root, p);
            ToolInstall.NoBin = _ => @"E:\ has no Recycle Bin (a removable drive)";
            ToolInstall.ProbeOverride = (_, exe) => (File.Exists(exe), "it answered (test)");
            body(root);
        }
        finally
        {
            foreach (var t in ToolFinder.Known) ToolFinder.Forget(t.Name);
            ToolFinder.ConcordDirOverride = null;
            (ToolInstall.Recycle, ToolInstall.NoBin) = (recycle, noBin);
            ToolInstall.ProbeOverride = null;
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", hc);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Zip(string root, string name, string text)
    {
        var path = Path.Combine(root, name);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        using var w = new StreamWriter(z.CreateEntry("ffmpeg/bin/ffmpeg.exe").Open());
        w.Write(text);
        return path;
    }

    private static string[] Kept() => Directory.GetDirectories(ToolFinder.ToolsDir, "ffmpeg" + ToolFinder.KeptMark + "*");

    [Test]
    public static void An_update_without_a_Recycle_Bin_keeps_the_old_folder_and_says_where()
    {
        WithTools(root =>
        {
            Assert.Equal("done", ToolInstall.Install(Zip(root, "1.zip", "v1"), "ffmpeg", false).State, "v1 in");
            var dest = ToolInstall.FolderFor(ToolFinder.Get("ffmpeg"));
            File.WriteAllText(Path.Combine(dest, "my notes.txt"), "mine");
            var before = ToolInstall.Inspect(Zip(root, "2.zip", "v2"), "ffmpeg");
            Assert.False(before.Message.Contains("goes to the Recycle Bin"), "no bin promised before: " + before.Message);
            var r = ToolInstall.Install(Path.Combine(root, "2.zip"), "ffmpeg", true);
            Assert.Equal("done", r.State, r.Message);
            Assert.False(r.OldRecycled || r.Message.Contains("is in the Recycle Bin"), "not said to be in the bin: " + r.Message);
            var kept = Kept().Single();
            Assert.Equal(kept, r.OldKept, "the answer names the folder");
            Assert.Contains(kept, r.Message, "and so do the words");
            Assert.Equal("mine", File.ReadAllText(Path.Combine(kept, "my notes.txt")), "the user's file is in it");
            Assert.Equal(0, ToolInstall.RecoverAll().Count, "a kept folder is no cut-off update");
        });
    }

    [Test]
    public static void Remove_without_a_Recycle_Bin_keeps_the_folder_and_the_tool_is_not_found_again()
    {
        WithTools(root =>
        {
            for (var i = 1; i <= 2; i++)
            {
                Assert.Equal("done", ToolInstall.Install(Zip(root, $"{i}.zip", "v" + i), "ffmpeg", false).State, "in");
                var (state, message, recycled, forgot, kept) = ToolInstall.Remove("ffmpeg");
                Assert.Equal("removed", state, message);
                Assert.True(recycled == null && forgot, "nothing in the bin, the path forgotten");
                Assert.False(message.Contains("is in the Recycle Bin"), message);
                Assert.Equal("v" + i, File.ReadAllText(Path.Combine(Assert.NotNull(kept, "kept"), "ffmpeg", "bin", "ffmpeg.exe")), "the files are there");
                Assert.Contains(kept!, message, "the words name it");
                Assert.Null(ToolFinder.Find("ffmpeg").Path, "a removed tool is not found in the kept folder");
                ToolInstall.RecoverAll();
                Assert.False(Directory.Exists(ToolInstall.FolderFor(ToolFinder.Get("ffmpeg"))), "and never put back");
            }
            Assert.Equal(2, Kept().Length, "two removals in one second keep two folders");
        });
    }

    [Test]
    public static void The_Recycle_Bin_is_asked_before_anything_goes_there()
    {
        Assert.Null(RecycleBin.WhyNone(@"C:\", null, null, null, () => 5), "Windows' defaults: a bin");
        Assert.Null(RecycleBin.WhyNone(@"C:\", 0, 0, 1, () => 1 << 20), "it fits");
        Assert.Contains("turned off", RecycleBin.WhyNone(@"C:\", null, 1, 500, () => 5)!, "the drive's own switch");
        Assert.Contains("turned off", RecycleBin.WhyNone(@"C:\", 1, null, null, () => 5)!, "the policy");
        Assert.Contains("larger", RecycleBin.WhyNone(@"C:\", null, 0, 1, () => (1 << 20) + 1)!, "Windows deletes what does not fit");
        Assert.Contains("network", Assert.NotNull(RecycleBin.WhyNone(@"\\no-such-pc.invalid\share\tools\x"), "a share"), "a network share has none");
    }

    // Windows says "done" for a folder with a path of 260 characters or more in it, and deletes it for good
    [Test]
    public static void A_folder_with_a_path_too_long_for_the_Recycle_Bin_stays()
    {
        if (!OperatingSystem.IsWindows()) return;
        var home = Directory.CreateTempSubdirectory("concord-later-").FullName;
        try
        {
            var top = Path.Combine(home, "data");
            var deep = Path.Combine(top, new string('a', 90), new string('b', 90), new string('c', 90));
            Directory.CreateDirectory(deep);
            File.WriteAllText(Path.Combine(deep, "copy.nif"), "the only copy");
            Assert.Contains("too long", Assert.NotNull(RecycleBin.WhyNone(top), "no bin for it"), "the reason");
            try { RecycleBin.Send(top); Assert.True(false, "Send took it"); }
            catch (IOException e) { Assert.Contains("too long", e.Message, "said"); }
            Assert.True(File.Exists(Path.Combine(deep, "copy.nif")), "nothing is deleted for good");
        }
        finally { Directory.Delete(home, true); }
    }

    // ---------------------------------------------------------------- 2: a damaged tools.json

    private static void WithSettings(Action<string> body)
    {
        var home = Directory.CreateTempSubdirectory("concord-later-").FullName;
        var lad = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", home);
            Directory.CreateDirectory(Path.Combine(home, "Concord"));
            body(ToolFinder.SettingsFile);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", lad);
            try { Directory.Delete(home, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    [Test]
    public static void A_damaged_tools_json_is_moved_aside_and_said()
    {
        foreach (var bad in new[] { "{ \"housecarl\": \"D:/t/houseCARL.exe\", \"wham\": ", "[]", "{ \"wham\": \"a\", \"wham\": \"b\" }", "" })
            WithSettings(file =>
            {
                File.WriteAllText(file, bad);
                var (code, text) = Cli("tools", "set", "logging-stale-days", "40");
                Assert.Equal(0, code, text);
                Assert.True(File.Exists(file + ".broken"), "moved aside: " + text);
                Assert.Equal(bad, File.ReadAllText(file + ".broken"), "the damaged file is kept as it was");
                Assert.Contains(file + ".broken", text, "and Concord says where");
                Assert.Equal("40", ToolFinder.Remembered("logging-stale-days"), "the new value is in a new file");
                Assert.Contains("tools.json.broken", Cli("tools", "list").Text, "the list says it too");
                File.WriteAllText(file, "again bad");
                ToolFinder.All();
                Assert.Equal(bad, File.ReadAllText(file + ".broken"), "a second one never replaces the first");
                Assert.Equal("again bad", File.ReadAllText(file + ".broken-2"), "it gets its own name");
            });
    }

    [Test]
    public static void A_tools_json_another_program_holds_is_never_written_from_an_empty_list()
    {
        WithSettings(file =>
        {
            ToolFinder.RememberValue("a", "1");
            var before = File.ReadAllText(file);
            // no reading, but replacing is allowed: the case where an empty list went over the file
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Delete))
            {
                Assert.Equal(0, ToolFinder.All().Count, "a reader goes on without it");
                var (code, text) = Cli("tools", "set", "logging-stale-days", "40");
                Assert.True(code != 0 && text.Contains("nothing was changed"), "said: " + text);
            }
            Assert.Equal(before, File.ReadAllText(file), "the file is as it was");
            Assert.False(File.Exists(file + ".broken"), "and was not taken for a damaged one");
        });
    }
}
