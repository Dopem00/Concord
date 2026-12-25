using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>What the parts of 0.2.3 do to each other (review seam023_1224).</summary>
public static class Seam023Tests
{
    /// <summary>C: the Recycle Bin said no, nothing went: nothing at all may be deleted, also not behind a link.</summary>
    [Test]
    public static void ARefusedBinDeletesNoEmptyFolder()
    {
        using var pc = new StartFreshTests.Pc();
        var own = Path.Combine(pc.Ws, "state", "kept empty");
        var far = Path.Combine(pc.Root, "Somewhere", "empty folder of the user");
        Directory.CreateDirectory(own);
        Directory.CreateDirectory(far);
        var link = Path.Combine(pc.Ws, "state", "link");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(far)}\"") { CreateNoWindow = true, RedirectStandardOutput = true, UseShellExecute = false })!) p.WaitForExit();
        try
        {
            pc.Before = _ => throw new IOException("the bin is full");
            var plan = OwnData.Remove(pc.At(), keepUndo: false);
            OwnResult r; try { r = OwnData.DoRemove(pc.At(), keepUndo: false, expect: plan.Token); } catch (IOException e) { r = new OwnResult { Message = e.Message }; }
            Console.WriteLine($"    {r.State}: {r.Message} stays in the list's folder: {string.Join("; ", Directory.EnumerateFileSystemEntries(pc.Ws).Where(e => !plan.Goes.Any(g => g.Path.Equals(e, StringComparison.OrdinalIgnoreCase))).Select(Path.GetFileName))}");
            Assert.True(File.Exists(Path.Combine(pc.Ws, "workspace.json")), "the notes are still there: " + r.Message);
            Assert.True(Directory.Exists(far), "an empty folder outside, reached through a link, is still there");
            Assert.True(Directory.Exists(own), "an empty folder of the list's notes is still there");
        }
        finally { if (Directory.Exists(link)) Directory.Delete(link); }
    }

    /// <summary>D: the copy of the mod order gets its name only when it is whole: one cut off by a power cut would read as a shorter list,
    /// without an error. Whatever is in the folder at the moment before is under another name.</summary>
    [Test]
    public static void ACopyOfTheModOrderIsWholeOrNotThere()
    {
        var root = Directory.CreateTempSubdirectory("concord-seam-").FullName;
        var written = 0;
        try
        {
            File.WriteAllText(Path.Combine(root, "ModOrganizer.ini"), $"[General]\ngamePath={Path.Combine(root, "Game").Replace((char)92, '/')}\nselected_profile=Test\n");
            foreach (var d in new[] { "mods", "overwrite", "Game/Data", "profiles/Test" }) Directory.CreateDirectory(Path.Combine(root, d));
            var prof = Path.Combine(root, "profiles", "Test");
            var lines = Enumerable.Range(0, 3000).Select(i => $"+Mod {i}").ToArray();
            File.WriteAllLines(Path.Combine(prof, "modlist.txt"), lines);
            File.WriteAllLines(Path.Combine(prof, "plugins.txt"), ["*a.esp"]);
            var ws = Workspace.Init(new Instance(root), "Test", Path.Combine(root, "ws"));
            var folder = Path.Combine(ws.StateDir, "list-history");
            // AtomicFile says when a file has its name: every copy there is then whole
            AtomicFile.WrittenForTest = () => written += Directory.Exists(folder) ? Directory.GetFiles(folder, "*.gz").Count(Whole) : 0;
            _ = new ListDates(ws, new Instance(root).Profile("Test"));
            Assert.True(written > 0, "the copies are written by AtomicFile");
            using var r = new StreamReader(new GZipStream(File.OpenRead(Directory.GetFiles(folder, "modlist.txt.*.gz").Single()), CompressionMode.Decompress));
            Assert.Equal(string.Join("|", lines), string.Join("|", r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)), "every line");
        }
        finally { AtomicFile.WrittenForTest = null; Directory.Delete(root, true); }

        static bool Whole(string gz) { using var r = new StreamReader(new GZipStream(File.OpenRead(gz), CompressionMode.Decompress)); return r.ReadToEnd().EndsWith('\n'); }
    }

    /// <summary>F: two commands note their list at the same moment, none is lost.</summary>
    [Test]
    public static void TwoCommandsAtOnceNoteBothLists()
    {
        var root = Directory.CreateTempSubdirectory("concord-seam-").FullName;
        var file = Path.Combine(UserFolders.LocalAppData(), "Concord", "lists.txt");
        Assert.True(file.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "the tests' own home, not the user's: " + file);
        var names = Enumerable.Range(0, 100).Select(i => Path.Combine(root, "list " + i)).ToList();
        // a few at once, 100 in all: the waits of one command stay far below its 2 seconds, on a busy PC too
        Parallel.ForEach(names, new ParallelOptions { MaxDegreeOfParallelism = 8 }, n => OwnData.Remember(n));
        var lost = names.Except(File.ReadAllLines(file)).Count();
        Assert.Equal(0, lost, "lists of 100 that are not in the note");
        // eight commands note the same list at once: it stands there once
        foreach (var n in Enumerable.Range(0, 30).Select(i => Path.Combine(root, "same " + i)))
        {
            Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => OwnData.Remember(n));
            Assert.Equal(1, File.ReadAllLines(file).Count(l => l == n), "lines for one list");
        }
        // another program (a virus scanner, a backup) holds the note for more than a second
        using (var held = new ManualResetEventSlim())
        {
            var other = new Thread(() =>
            {
                using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
                held.Set();
                Thread.Sleep(1300);
            });
            other.Start();
            held.Wait();
            OwnData.Remember(Path.Combine(root, "held"));
            other.Join();
            Assert.Equal(Path.Combine(root, "held"), File.ReadAllLines(file)[^1], "it waited for the other program");
        }
        // the PC went off in the middle of a line: the next list gets a line of its own
        File.AppendAllText(file, Path.Combine(root, "cut o"));
        OwnData.Remember(Path.Combine(root, "after"));
        Assert.Equal(Path.Combine(root, "after"), File.ReadAllLines(file)[^1], "a line of its own");
        Directory.Delete(root, true);
    }

    private sealed class Silent(Action asked) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            asked();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("busy") });
        }
    }

    /// <summary>Nexus does not answer and Concord waits to ask again. Internet is set to Never in that wait: it is not asked again.</summary>
    [Test]
    public static void NeverAlsoStopsAQuestionThatIsBeingRepeated()
    {
        var (was, off) = (Offline.WindowSettingsPath, Environment.GetEnvironmentVariable("CONCORD_OFFLINE"));
        var settings = Path.Combine(Path.GetTempPath(), $"concord-seam-{Guid.NewGuid():N}.json");
        var (asked, waits) = (0, 0);
        string? Ask(bool never)
        {
            (asked, waits) = (0, 0);
            File.WriteAllText(settings, "{\"internet\":\"allow\"}");
            return NexusLive.Http("query{ x }", () => NexusClient.New("test", TimeSpan.FromSeconds(5), new Silent(() => asked++)),
                _ => { waits++; if (!never) return; File.WriteAllText(settings, "{\"internet\":\"never\"}"); File.SetLastWriteTimeUtc(settings, DateTime.UtcNow.AddSeconds(2)); });
        }
        try
        {
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
            Offline.WindowSettingsPath = settings;
            Assert.Null(Ask(never: false), "no answer");
            Assert.Equal("4 3", $"{asked} {waits}", "asked four times while the Internet is allowed");
            Assert.Null(Ask(never: true), "no answer");
            Assert.Equal("1 1", $"{asked} {waits}", "Never in the first wait: not once more");
        }
        finally { Offline.WindowSettingsPath = was; Environment.SetEnvironmentVariable("CONCORD_OFFLINE", off); File.Delete(settings); }
    }
}
