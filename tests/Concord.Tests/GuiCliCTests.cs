using System.IO.Compression;
using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Setup;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Lane guiclic1220 (20 Dec): what the Concord Desktop window's later parts read from the CLI - a dropped tool
/// archive installed into Concord's tools folder (tools install / remove / open / --json, DESIGN 11.4-11.5, M27 + M28),
/// the Which-mod-wins counts (M9), the Hotkeys card's verdicts and the one decisions list (M11).</summary>
public static class GuiCliCTests
{
    /// <summary>Concord's folder in a temp root, the test start, the Recycle Bin and Nexus identify replaced; all put back.</summary>
    private static void With(Action<string> body, bool startOk = true)
    {
        var root = Directory.CreateTempSubdirectory("concord-install-").FullName;
        var recycle = ToolInstall.Recycle;
        var hc = Environment.GetEnvironmentVariable("CONCORD_HOUSECARL");
        try
        {
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", null);
            ToolFinder.ConcordDirOverride = Path.Combine(root, "Concord");
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            foreach (var t in ToolFinder.Known) ToolFinder.Forget(t.Name);
            Recycled.Clear();
            Started.Clear();
            ToolInstall.Recycle = p => { Recycled.Add(p); TestSupport.Fence.Recycle(root, p); };
            ToolInstall.NoBin = _ => null;
            ToolInstall.ProbeOverride = (t, exe) => { Started.Add(exe); return File.Exists(exe) && startOk ? (true, "it answered (test)") : (false, "it did not answer (test)"); };
            ToolInstall.IdentifyOverride = _ => throw new InvalidOperationException("Nexus must not be asked in this test");
            body(root);
        }
        finally
        {
            foreach (var t in ToolFinder.Known) ToolFinder.Forget(t.Name);
            ToolFinder.ConcordDirOverride = null;
            ToolInstall.Recycle = recycle;
            ToolInstall.NoBin = Concord.Core.Util.RecycleBin.WhyNone;
            ToolInstall.ProbeOverride = null;
            ToolInstall.IdentifyOverride = null;
            ToolInstall.FailAt = null;
            ToolInstall.MaxUnpacked = 4L << 30;
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", hc);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static readonly List<string> Recycled = [];
    private static readonly List<string> Started = [];

    private static string Zip(string root, string name, params (string Entry, string Text)[] files)
    {
        var path = Path.Combine(root, name);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in files)
            using (var w = new StreamWriter(z.CreateEntry(entry).Open())) w.Write(text);
        return path;
    }

    private static string Fixture(string name) => Path.Combine(Fixtures.Dir, "tools", name);

    /// <summary>Every file under dir (relative, '/'), sorted: "nothing changed" is this list being the same. Without
    /// Concord's note of what it installed (0.2.4, ToolUpdateTests looks at it).</summary>
    private static string Tree(string dir) => !Directory.Exists(dir) ? "" :
        string.Join("|", Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories).Where(p => p != ToolRecord.BookFile).Select(p => Path.GetRelativePath(dir, p).Replace('\\', '/')).Order(StringComparer.Ordinal));

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    // ---------------------------------------------------------------- install: the good path

    [Test]
    public static void Install_unpacks_into_its_own_folder_keeps_the_internet_mark_and_remembers_after_the_start()
    {
        With(root =>
        {
            var zip = Zip(root, "houseCARL-2.2.3.zip", ("houseCARL-2.2.3/housecarl/server/housecarl-mcp.exe", "exe"),
                ("houseCARL-2.2.3/housecarl/server/housecarl-core.dll", "dll"), ("houseCARL-2.2.3/README.md", "readme"));
            File.WriteAllText(zip + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            var dry = ToolInstall.Inspect(zip, null);
            Assert.Equal("nonet", dry.State, "listed, fingerprint not asked");
            Assert.Equal("housecarl", dry.Name, "the tool found by its program");
            Assert.Equal("houseCARL-2.2.3/", dry.Strip, "the single top folder comes off (the program would sit 3 folders down)");
            Assert.True(dry.Archive.ZoneMark, "the archive's internet mark is seen");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "a listing writes nothing");
            Assert.Equal(0, Started.Count, "a listing starts nothing");

            var r = ToolInstall.Install(zip, null, allowUpdate: false);
            Assert.Equal("done", r.State, r.Message);
            var exe = Path.Combine(ToolFinder.ToolsDir, "houseCARL", "housecarl", "server", "housecarl-mcp.exe");
            Assert.Equal(exe, r.ProgramAfter, "where the program is now");
            Assert.Equal("houseCARL|houseCARL/README.md|houseCARL/housecarl|houseCARL/housecarl/server|houseCARL/housecarl/server/housecarl-core.dll|houseCARL/housecarl/server/housecarl-mcp.exe",
                Tree(ToolFinder.ToolsDir), "only tools\\houseCARL, no temp folder left");
            Assert.Equal(exe, Started.Single(), "one test start, of the installed program");
            Assert.Contains("ZoneId=3", File.ReadAllText(exe + ":Zone.Identifier"), "each unpacked file keeps the downloaded-from-the-internet mark");
            Assert.Equal(exe, ToolFinder.Remembered("housecarl"), "remembered after the start answered");
            Assert.Equal(exe, ToolFinder.InFolder(ToolFinder.ToolsDir, "housecarl-mcp.exe"), "Concord's own search finds it");
        });
    }

    [Test]
    public static void Install_reads_7z_and_rar_through_SharpCompress()
    {
        foreach (var f in new[] { "resaver.7z", "resaver.rar" })
            With(root =>
            {
                var r = ToolInstall.Install(Fixture(f), "resaver", allowUpdate: false);
                Assert.Equal("done", r.State, $"{f}: {r.Message}");
                Assert.Equal(f[^3..].TrimStart('.'), r.Archive.Type, "the archive type");
                Assert.Equal("fake cli\n", File.ReadAllText(Path.Combine(ToolFinder.ToolsDir, "ReSaver++", "ReSaverPP", "cli", "resaverpp-cli.exe")).Replace("\r", ""), $"{f}: unpacked");
            });
    }

    // ---------------------------------------------------------------- install: a folder that is unpacked already

    private static string Folder(string root, string name, params (string File, string Text)[] files)
    {
        var dir = Path.Combine(root, name);
        foreach (var (file, text) in files)
        {
            var p = Path.Combine(dir, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, text);
        }
        return dir;
    }

    [Test]
    public static void A_folder_is_copied_in_started_once_and_stays_as_it_is()
    {
        With(root =>
        {
            var from = Folder(root, "housecarl", ("server/housecarl-mcp.exe", "exe"), ("server/housecarl-core.dll", "dll"), ("skills/a/SKILL.md", "text"));
            File.WriteAllText(Path.Combine(from, "server", "housecarl-mcp.exe:Zone.Identifier"), "[ZoneTransfer]\r\nZoneId=3\r\n");
            var before = Tree(from);
            var (code, text) = Cli("tools", "install", from, "--name", "housecarl", "--dry-run", "--json");
            var j = JsonNode.Parse(text)!;
            Assert.Equal(0, code, text);
            Assert.Equal(("nonet", "folder", 3), ((string)j["state"]!, (string)j["archive"]!["type"]!, (int)j["archive"]!["files"]!), "listed");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "a listing writes nothing");

            (code, text) = Cli("tools", "install", from, "--json");
            j = JsonNode.Parse(text)!;
            Assert.Equal("done", (string?)j["state"], text);
            var exe = Path.Combine(ToolFinder.ToolsDir, "houseCARL", "server", "housecarl-mcp.exe");
            Assert.Equal(before, Tree(Path.Combine(ToolFinder.ToolsDir, "houseCARL")), "every file, nothing more");
            Assert.Equal("houseCARL", string.Join("|", Directory.GetFileSystemEntries(ToolFinder.ToolsDir).Where(p => p != ToolRecord.BookFile).Select(Path.GetFileName)), "no temp folder left");
            Assert.Equal(exe, Started.Single(), "the copy is started, not the folder it came from");
            Assert.Equal(exe, ToolFinder.Remembered("housecarl"), "the copy is remembered");
            Assert.Contains("ZoneId=3", File.ReadAllText(exe + ":Zone.Identifier"), "a file's internet mark stays on it");
            Assert.False(File.Exists(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "server", "housecarl-core.dll:Zone.Identifier")), "a file without one gets none");
            Assert.Equal(before, Tree(from), "the folder stays as it is");

            Assert.Equal("needs-update", ToolInstall.Install(from, null, allowUpdate: false).State, "there already");
            File.WriteAllText(Path.Combine(from, "server", "housecarl-core.dll"), "newer");
            Assert.Equal("done", ToolInstall.Install(from, null, allowUpdate: true).State, "an update");
            Assert.Equal("newer", File.ReadAllText(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "server", "housecarl-core.dll")), "the new files");
            Assert.Equal(1, Recycled.Count, "the old copy to the Recycle Bin");
        });
    }

    [Test]
    public static void A_folder_that_does_not_start_or_stops_half_way_leaves_nothing()
    {
        With(root =>
        {
            var from = Folder(root, "hc", ("server/housecarl-mcp.exe", "exe"), ("server/b.dll", "b"));
            var r = ToolInstall.Install(from, null, allowUpdate: false);
            Assert.Equal("rollback", r.State, r.Message);
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "nothing left");
            Assert.True(ToolFinder.Remembered("housecarl") == null, "nothing remembered");
            Assert.Equal("server|server/b.dll|server/housecarl-mcp.exe", Tree(from), "the folder stays");
        }, startOk: false);
        With(root =>
        {
            var from = Folder(root, "hc", ("server/housecarl-mcp.exe", "exe"), ("server/b.dll", "b"));
            var n = 0;
            ToolInstall.FailAt = s => { if (s == "unpack" && ++n == 2) throw new IOException("disk full (test)"); };
            var r = ToolInstall.Install(from, null, allowUpdate: false);
            Assert.Equal("failed", r.State, r.Message);
            Assert.Contains("while copying", r.Message, "a folder is copied, not unpacked");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "nothing left");
        });
    }

    [Test]
    public static void Folders_that_are_not_copied()
    {
        With(root =>
        {
            var mod = Folder(root, "SomeMod", ("SomeMod.esp", "TES4"));
            var r = ToolInstall.Install(mod, "housecarl", allowUpdate: false);
            Assert.Equal("wrong", r.State, r.Message);
            Assert.Contains("Nothing was copied", r.Message, "said for a folder");

            var own = Folder(ToolFinder.ToolsDir, "houseCARL", ("server/housecarl-mcp.exe", "exe"));
            foreach (var d in new[] { own, Path.Combine(own, "server"), ToolFinder.ToolsDir, Path.GetDirectoryName(ToolFinder.ToolsDir)! })
            {
                r = ToolInstall.Install(d, null, allowUpdate: true);
                Assert.Equal("wrong", r.State, d + ": " + r.Message);
                Assert.Contains("Concord's own tools folder", r.Message, d);
            }
            Assert.Equal("server|server/housecarl-mcp.exe", Tree(own), "untouched");

            var big = Folder(root, "big", ("housecarl-mcp.exe", "exe"));
            for (var i = 0; i < ToolInstall.FolderMaxFiles; i++) File.WriteAllText(Path.Combine(big, i + ".txt"), "");
            r = ToolInstall.Install(big, null, allowUpdate: true);
            Assert.Equal("unsafe", r.State, r.Message);
            Assert.Contains("Use it where it is", r.Message, "what to do instead");

            var linked = Folder(root, "linked", ("housecarl-mcp.exe", "exe"));
            var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(linked, "mods")}\" \"{mod}\"")
                { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            mk.WaitForExit();
            r = ToolInstall.Install(linked, null, allowUpdate: true);
            Assert.Equal("unsafe", r.State, r.Message);
            Directory.Delete(Path.Combine(linked, "mods"));
            Assert.True(File.Exists(Path.Combine(mod, "SomeMod.esp")), "the linked folder's files are untouched");
            Assert.Equal("server|server/housecarl-mcp.exe", Tree(own), "still untouched");
        });
    }

    // ---------------------------------------------------------------- install: what it refuses

    [Test]
    public static void A_mod_archive_is_wrong_and_nothing_is_unpacked()
    {
        With(root =>
        {
            var zip = Zip(root, "SomeMod.zip", ("SomeMod.esp", "TES4"), ("meshes/a.nif", "nif"), ("SKSE/Plugins/SomeMod.dll", "dll"));
            var (code, text) = Cli("tools", "install", zip, "--name", "housecarl", "--json");
            var j = JsonNode.Parse(text)!;
            Assert.Equal(10, code, "exit 10 = wrong");
            Assert.Equal("wrong", (string?)j["state"], text);
            Assert.True((bool)j["looks_like_mod"]!, "it looks like a mod");
            Assert.Contains("Mods go through Mod Organizer", (string)j["message"]!, "the plain words");
            Assert.Equal(1, (int)j["holds"]!["plugins"]!, "what it holds");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "nothing unpacked");
        });
    }

    [Test]
    public static void Another_tools_archive_is_other_and_names_it()
    {
        With(root =>
        {
            var (code, text) = Cli("tools", "install", "--json", Fixture("resaver.7z"), "--name", "housecarl");
            var j = JsonNode.Parse(text)!;
            Assert.Equal(11, code, "exit 11 = other");
            Assert.Equal("resaver", (string?)j["found_tool"], "the tool it is");
            Assert.Contains("This is ReSaver++, not houseCARL", (string)j["message"]!, "said plainly");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "nothing unpacked");
        });
    }

    [Test]
    public static void Unsafe_names_are_refused_before_anything_is_written()
    {
        foreach (var bad in new[] { "../evil/housecarl-mcp.exe", "/abs/x.txt", "C:/x.txt", "a/b.txt:hidden", "x/con.txt", "x/name. ", "x/..\\..\\y.txt" })
            With(root =>
            {
                var zip = Zip(root, "t.zip", ("housecarl/housecarl-mcp.exe", "exe"), (bad, "bad"));
                var r = ToolInstall.Install(zip, null, allowUpdate: false);
                Assert.Equal("unsafe", r.State, $"'{bad}': {r.Message}");
                Assert.Equal(12, r.ExitCode, "exit 12 = unsafe");
                Assert.Equal("", Tree(ToolFinder.ToolsDir), $"'{bad}': nothing written");
                Assert.Equal("t.zip", string.Join("|", Directory.GetFiles(root).Select(Path.GetFileName)), $"'{bad}': nothing beside the archive");
            });
        Assert.Null(ToolInstall.UnsafeName("housecarl/server/housecarl-mcp.exe"), "a plain name is fine");
        Assert.Null(ToolInstall.UnsafeName("./a/./b.txt"), "./ parts are fine");
    }

    [Test]
    public static void Links_passwords_doubles_and_bombs_are_unsafe()
    {
        With(root =>
        {
            var link = Path.Combine(root, "link.zip");
            using (var z = ZipFile.Open(link, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("hc/housecarl-mcp.exe").Open())) w.Write("exe");
                var e = z.CreateEntry("hc/server");
                e.ExternalAttributes = unchecked((int)(0xA1FFu << 16));  // a Unix symbolic link
                using (var w = new StreamWriter(e.Open())) w.Write("/etc");
            }
            Assert.Contains("link", ToolInstall.Inspect(link, null).Unsafe.Single().Why, "a symbolic link entry");
            var twice = Zip(root, "twice.zip", ("hc/housecarl-mcp.exe", "a"), ("HC/housecarl-mcp.exe", "b"));
            Assert.Contains("twice", ToolInstall.Inspect(twice, null).Unsafe.Single().Why, "the same file twice (Windows folds case)");
            var pw = ToolInstall.Install(Fixture("password-files.7z"), null, false);
            Assert.Equal("unsafe", pw.State, pw.Message);
            Assert.Contains("password", pw.Message, "a password");
            var pwHeaders = ToolInstall.Install(Fixture("password.7z"), null, false);
            Assert.True(pwHeaders.State is "unsafe" or "unreadable", $"encrypted names: refused ({pwHeaders.State}: {pwHeaders.Message})");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "nothing unpacked");
            ToolInstall.MaxUnpacked = 10;
            var big = Zip(root, "big.zip", ("hc/housecarl-mcp.exe", new string('x', 100)));
            Assert.Contains("unpack to", ToolInstall.Inspect(big, null).Unsafe.Single().Why, "more than the guard allows");
            var junk = Path.Combine(root, "junk.zip");
            File.WriteAllText(junk, "PK but not a zip");
            Assert.Equal(15, ToolInstall.Inspect(junk, null).ExitCode, "an archive Concord cannot read: exit 15");
        });
    }

    [Test]
    public static void Link_entries_are_refused_in_7z_and_rar_too()
    {
        // link.7z (7-Zip -snl) and link.rar (WinRAR -ol, RAR5 redirection) each hold a junction beside the program
        foreach (var f in new[] { "link.7z", "link.rar" })
            With(root =>
            {
                var r = ToolInstall.Install(Fixture(f), "resaver", false);
                Assert.Equal("unsafe", r.State, $"{f}: {r.Message}");
                Assert.Contains("link", r.Unsafe.Single().Why, $"{f}: the link entry named");
                Assert.Equal("", Tree(ToolFinder.ToolsDir), $"{f}: nothing unpacked");
            });
    }

    [Test]
    public static void An_unmarked_archive_gives_unmarked_files()
    {
        With(root =>
        {
            var r = ToolInstall.Install(Zip(root, "hc.zip", ("housecarl/housecarl-mcp.exe", "x")), null, false);
            Assert.Equal("done", r.State, r.Message);
            Assert.False(r.Archive.ZoneMark, "no mark on the archive");
            Assert.False(File.Exists(r.ProgramAfter + ":Zone.Identifier"), "none added to the files");
        });
    }

    [Test]
    public static void A_cut_off_update_gets_its_old_copy_back_first()
    {
        With(root =>
        {
            // Concord stopped after moving the old copy aside, before the new one moved in
            var old = Path.Combine(ToolFinder.ToolsDir, "houseCARL.old-20261220-120000");
            Directory.CreateDirectory(Path.Combine(old, "housecarl"));
            File.WriteAllText(Path.Combine(old, "housecarl", "housecarl-mcp.exe"), "v1");
            Directory.CreateDirectory(Path.Combine(ToolFinder.ToolsDir, ".incoming", "housecarl-20261220-120000", "half"));
            var r = ToolInstall.Install(Zip(root, "v2.zip", ("housecarl/housecarl-mcp.exe", "v2")), null, allowUpdate: false);
            Assert.Equal("needs-update", r.State, "the old copy is back, so this is an update now");
            Assert.Contains("cut off", string.Join(" ", r.Notes), "said what it did");
            Assert.Equal("houseCARL|houseCARL/housecarl|houseCARL/housecarl/housecarl-mcp.exe", Tree(ToolFinder.ToolsDir), "old copy back, .incoming gone");
            Assert.Equal("v1", File.ReadAllText(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "housecarl", "housecarl-mcp.exe")), "v1 again");
        });
    }

    // ---------------------------------------------------------------- install: update, rollback, busy

    [Test]
    public static void An_update_keeps_the_old_copy_until_the_new_one_answers_then_recycles_it()
    {
        With(root =>
        {
            var v1 = Zip(root, "v1.zip", ("housecarl/housecarl-mcp.exe", "v1"));
            var v2 = Zip(root, "v2.zip", ("housecarl/housecarl-mcp.exe", "v2"), ("housecarl/new.txt", "new"));
            Assert.Equal("done", ToolInstall.Install(v1, null, false).State, "v1 in");
            var dry = ToolInstall.Inspect(v2, null);
            Assert.Equal("update", dry.State, "a listing says it is an update");
            Assert.Equal(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "housecarl", "housecarl-mcp.exe"), dry.Installed, "the installed program named");
            var refuse = ToolInstall.Install(v2, null, allowUpdate: false);
            Assert.Equal(14, refuse.ExitCode, "without --update: exit 14, nothing changed");
            Assert.Equal("v1", File.ReadAllText(dry.Installed!), "v1 still there");
            var r = ToolInstall.Install(v2, null, allowUpdate: true);
            Assert.Equal("done", r.State, r.Message);
            Assert.True(r.OldRecycled, "the old copy went to the Recycle Bin");
            Assert.Contains("houseCARL.old-", Recycled.Single(), "the folder kept aside during the start");
            Assert.Equal("v2", File.ReadAllText(dry.Installed!), "v2 in");
            Assert.Equal("houseCARL|houseCARL/housecarl|houseCARL/housecarl/housecarl-mcp.exe|houseCARL/housecarl/new.txt", Tree(ToolFinder.ToolsDir), "nothing else left");
        });
    }

    [Test]
    public static void A_new_copy_that_does_not_start_is_taken_out_and_the_old_one_comes_back()
    {
        With(root =>
        {
            var v1 = Zip(root, "v1.zip", ("housecarl/housecarl-mcp.exe", "v1"));
            Assert.Equal("done", ToolInstall.Install(v1, null, false).State, "v1 in");
            var before = Tree(ToolFinder.ToolsDir);
            ToolFinder.Forget("housecarl");
            ToolInstall.ProbeOverride = (_, exe) => (File.ReadAllText(exe) == "v1", "it did not answer (test)");
            var v2 = Zip(root, "v2.zip", ("housecarl/housecarl-mcp.exe", "v2"), ("housecarl/new.txt", "new"));
            var r = ToolInstall.Install(v2, null, allowUpdate: true);
            Assert.Equal("rollback", r.State, r.Message);
            Assert.Equal(13, r.ExitCode, "exit 13 = rolled back");
            Assert.Contains("the old one is back", r.Message, "said plainly");
            Assert.Equal(before, Tree(ToolFinder.ToolsDir), "the old copy back, exactly");
            Assert.Equal("v1", File.ReadAllText(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "housecarl", "housecarl-mcp.exe")), "v1 content");
            Assert.Null(ToolFinder.Remembered("housecarl"), "the remembered path did not change");
            Assert.Equal(0, Recycled.Count, "nothing recycled");
        });
        With(root =>
        {
            var r = ToolInstall.Install(Zip(root, "v.zip", ("housecarl/housecarl-mcp.exe", "x")), null, false);
            Assert.Equal("rollback", r.State, "a first install that does not start");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "is taken out again");
        }, startOk: false);
    }

    [Test]
    public static void A_copy_in_use_is_busy_and_nothing_changes()
    {
        With(root =>
        {
            Assert.Equal("done", ToolInstall.Install(Zip(root, "v1.zip", ("housecarl/housecarl-mcp.exe", "v1")), null, false).State, "v1 in");
            var before = Tree(ToolFinder.ToolsDir);
            var r = default(ToolInstall.Result);
            using (new FileStream(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "housecarl", "housecarl-mcp.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
                r = ToolInstall.Install(Zip(root, "v2.zip", ("housecarl/housecarl-mcp.exe", "v2")), null, true);
            Assert.Equal("busy", r!.State, r.Message);
            Assert.Equal(3, r.ExitCode, "exit 3 = busy (as M16)");
            Assert.Equal(before, Tree(ToolFinder.ToolsDir), "nothing changed, no temp folder left");
        });
    }

    /// <summary>A virus scanner opens new files for a moment, and Windows refuses to rename their folder meanwhile: the install waits
    /// up to 3 seconds, at each step.</summary>
    [Test]
    public static void An_install_waits_for_a_program_that_holds_a_file_for_a_moment()
    {
        foreach (var at in new[] { "before", "move-aside", "move-in" })
            With(root =>
            {
                var (_, v2, exe) = V1In(root);
                FileStream? held = null;
                void Hold(string file)
                {
                    held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                    _ = Task.Delay(1000).ContinueWith(_ => held.Dispose());
                }
                if (at == "before") Hold(exe);
                ToolInstall.FailAt = s => { if (s == at) Hold(s == "move-aside" ? exe : Directory.GetFiles(ToolInstall.WorkFolder, "new.txt", SearchOption.AllDirectories).Single()); };
                var r = ToolInstall.Install(v2, null, allowUpdate: true);
                Assert.True(held != null, at + ": the file was held");
                Assert.Equal("done", r.State, $"{at}: {r.Message}");
                Assert.Equal("v2", File.ReadAllText(exe), at + ": the new copy is in");
            });
    }

    [Test]
    public static void An_install_that_a_program_holds_for_good_stops_and_the_old_copy_stays()
    {
        foreach (var first in new[] { true, false })
            With(root =>
            {
                var (before, v2, exe) = first ? ("", Zip(root, "v2.zip", ("housecarl/housecarl-mcp.exe", "v2"), ("housecarl/new.txt", "new")), "") : V1In(root);
                FileStream? held = null;
                ToolInstall.FailAt = s => { if (s == "move-in") held = new FileStream(Directory.GetFiles(ToolInstall.WorkFolder, "new.txt", SearchOption.AllDirectories).Single(), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); };
                var clock = System.Diagnostics.Stopwatch.StartNew();
                ToolInstall.Result r;
                try { r = ToolInstall.Install(v2, null, allowUpdate: true); }
                finally { held?.Dispose(); }
                Assert.Equal("failed", r.State, r.Message);
                Assert.True(clock.Elapsed.TotalSeconds is > 2.9 and < 30, $"tried for about 3 seconds: {clock.Elapsed.TotalSeconds:0.0}");
                Assert.Contains(first ? "nothing is installed" : "the old houseCARL is back", r.Message, "what is there now");
                Assert.Contains("Another program has a file of it open, often a virus scanner, or Windows does not let Concord change this folder. Wait a minute, then try again", r.Message, "what to do");
                if (!first) Assert.Equal((before, "v1"), (Tree(ToolFinder.ToolsDir), File.ReadAllText(exe)), "the old copy is whole and nothing is left over");
            });
    }

    /// <summary>Only "access denied" and "in use" are asked again; a full disk or a missing folder is told at once.</summary>
    [Test]
    public static void Only_a_held_file_is_tried_again()
    {
        int Asked(Exception e, int ms)
        {
            var n = 0;
            try { Core.Util.SafeMove.Patient(() => { n++; throw e; }, ms); }
            catch (Exception x) when (x == e) { }
            return n;
        }
        foreach (var code in new[] { 5, 32, 33 }) Assert.True(Asked(new IOException("held", unchecked((int)0x80070000) | code), 200) > 2, $"{code}: asked again");
        Assert.True(Asked(new UnauthorizedAccessException("held"), 200) > 2, "access denied");
        foreach (var e in new Exception[] { new IOException("full", unchecked((int)0x80070070)), new DirectoryNotFoundException("gone"), new InvalidOperationException("other") }) Assert.Equal(1, Asked(e, 200), e.Message);
    }

    // ---------------------------------------------------------------- install: a step that fails half way (Grok p332 must-fix)

    /// <summary>v1 installed; returns the tree, v2's archive and the program file.</summary>
    private static (string Before, string V2, string Exe) V1In(string root)
    {
        Assert.Equal("done", ToolInstall.Install(Zip(root, "v1.zip", ("housecarl/housecarl-mcp.exe", "v1")), null, false).State, "v1 in");
        return (Tree(ToolFinder.ToolsDir), Zip(root, "v2.zip", ("housecarl/housecarl-mcp.exe", "v2"), ("housecarl/new.txt", "new")),
            Path.Combine(ToolFinder.ToolsDir, "houseCARL", "housecarl", "housecarl-mcp.exe"));
    }

    private static Action<string> FailOn(Func<Exception> make, params string[] steps) => s => { if (steps.Contains(s)) throw make(); };

    /// <summary>The CLI's --json answer is exactly one object (JsonNode.Parse refuses anything after it).</summary>
    private static JsonObject OneObject(string text)
    {
        var j = JsonNode.Parse(text);
        Assert.True(j is JsonObject, $"one JSON object: {text}");
        return (JsonObject)j!;
    }

    [Test]
    public static void A_move_in_that_fails_puts_the_old_copy_back_and_answers_one_json_object()
    {
        With(root =>
        {
            var (before, v2, exe) = V1In(root);
            var remembered = ToolFinder.Remembered("housecarl");
            ToolInstall.FailAt = FailOn(() => new IOException("There is not enough space on the disk (test)"), "move-in");
            var (code, text) = Cli("tools", "install", v2, "--update", "--json");
            var j = OneObject(text);
            Assert.Equal(16, code, "exit 16 = failed");
            Assert.Equal("failed", (string?)j["state"], text);
            Assert.Contains("moving the new copy in", (string)j["message"]!, "says which step");
            Assert.Contains("the old houseCARL is back", (string)j["message"]!, "and where things are now");
            Assert.Equal(before, Tree(ToolFinder.ToolsDir), "the old copy back exactly; no .old-, .incoming or lock left");
            Assert.Equal("v1", File.ReadAllText(exe), "v1 content");
            Assert.Equal(remembered, ToolFinder.Remembered("housecarl"), "the remembered path did not change");
            Assert.Equal(0, Recycled.Count, "nothing recycled");
        });
    }

    [Test]
    public static void A_remembered_path_that_cannot_be_written_undoes_the_install()
    {
        With(root =>
        {
            var (before, v2, exe) = V1In(root);
            ToolFinder.Forget("housecarl");
            ToolInstall.FailAt = FailOn(() => new UnauthorizedAccessException("tools.json is read-only (test)"), "remember");
            var r = ToolInstall.Install(v2, null, allowUpdate: true);
            Assert.Equal("failed", r.State, r.Message);
            Assert.Contains("remembering", r.Message, "says which step");
            Assert.Equal(before, Tree(ToolFinder.ToolsDir), "the new copy out, the old one back");
            Assert.Equal("v1", File.ReadAllText(exe), "v1 content");
            Assert.Null(r.OldKept, "nothing kept aside");
            Assert.Equal(0, Recycled.Count, "the old copy was not recycled before the path was remembered");
            Assert.Null(ToolFinder.Remembered("housecarl"), "nothing remembered");
        });
        With(root =>
        {
            ToolInstall.FailAt = FailOn(() => new IOException("disk gone (test)"), "remember");
            var r = ToolInstall.Install(Zip(root, "v.zip", ("housecarl/housecarl-mcp.exe", "x")), null, false);
            Assert.Equal("failed", r.State, r.Message);
            Assert.Contains("nothing is installed", r.Message, "a first install is taken out again");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "nothing left");
        });
    }

    [Test]
    public static void A_rollback_that_cannot_put_the_old_copy_back_says_so_and_the_next_listing_does()
    {
        With(root =>
        {
            var (before, v2, exe) = V1In(root);
            ToolInstall.ProbeOverride = (_, p) => (File.ReadAllText(p) == "v1", "it did not answer (test)");
            ToolInstall.FailAt = FailOn(() => new IOException("held by another program (test)"), "old-back", "recover-move");
            var (code, text) = Cli("tools", "install", v2, "--update", "--json");
            var j = OneObject(text);
            Assert.Equal(16, code, text);
            Assert.Equal("failed", (string?)j["state"], text);
            Assert.Contains("Concord puts it back", (string)j["message"]!, "says where the old copy is");
            Assert.False(Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(exe))), "tools\\houseCARL missing for now");
            Assert.Equal(1, Directory.GetDirectories(ToolFinder.ToolsDir, "houseCARL.old-*").Length, "the old copy aside");
            Assert.True(Directory.GetDirectories(ToolFinder.ToolsDir, "houseCARL.failed-*").Length == 0, "the new copy gone");
            ToolInstall.FailAt = null;
            var listing = OneObject(Cli("tools", "--json").Text);
            Assert.Contains("cut off", listing["recovered"]!.ToJsonString(), "tools --json put it back first");
            Assert.Equal(before, Tree(ToolFinder.ToolsDir), "and the tree is as before");
            Assert.Equal("v1", File.ReadAllText(exe), "v1 content");
        });
    }

    [Test]
    public static void A_new_copy_that_cannot_be_deleted_is_left_aside_and_removed_later()
    {
        With(root =>
        {
            var (before, v2, exe) = V1In(root);
            ToolInstall.ProbeOverride = (_, p) => (File.ReadAllText(p) == "v1", "it did not answer (test)");
            ToolInstall.FailAt = FailOn(() => new IOException("a file is still held (test)"), "new-delete");
            var r = ToolInstall.Install(v2, null, allowUpdate: true);
            Assert.Equal("rollback", r.State, r.Message);
            Assert.Contains("left in", string.Join(" ", r.Notes), "the leftover named");
            Assert.Equal("v1", File.ReadAllText(exe), "the old copy is back all the same");
            Assert.Equal(1, Directory.GetDirectories(ToolFinder.ToolsDir, "houseCARL.failed-*").Length, "the new copy aside");
            ToolInstall.FailAt = null;
            Assert.Equal(0, Cli("tools").Code, "the plain listing");
            Assert.Equal(before, Tree(ToolFinder.ToolsDir), "the leftover removed by the next listing");
        });
    }

    [Test]
    public static void A_full_disk_or_a_damaged_stream_while_unpacking_leaves_the_old_copy()
    {
        foreach (var (make, state, code) in new (Func<Exception>, string, int)[]
                 {
                     (() => new IOException("There is not enough space on the disk (test)"), "failed", 16),
                     (() => new InvalidDataException("Block type 3 is not valid (test)"), "unreadable", 15),
                 })
            With(root =>
            {
                var (before, v2, exe) = V1In(root);
                ToolInstall.FailAt = FailOn(make, "unpack");
                var (c, text) = Cli("tools", "install", v2, "--update", "--json");
                var j = OneObject(text);
                Assert.Equal(code, c, text);
                Assert.Equal(state, (string?)j["state"], text);
                if (state == "unreadable") Assert.Contains("damaged", (string)j["message"]!, "said plainly");
                Assert.Equal(before, Tree(ToolFinder.ToolsDir), $"{state}: nothing changed, no temp folder left");
                Assert.Equal("v1", File.ReadAllText(exe), "v1 content");
            });
    }

    [Test]
    public static void A_busy_check_that_cannot_rename_back_is_put_back()
    {
        With(root =>
        {
            var (before, v2, _) = V1In(root);
            ToolInstall.FailAt = FailOn(() => new IOException("something made the folder (test)"), "busy-back");
            var r = ToolInstall.Install(v2, null, allowUpdate: true);
            Assert.Equal("failed", r.State, r.Message);
            Assert.Contains("a busy check had left", string.Join(" ", r.Notes), "Recover moved it back at once");
            Assert.Equal(before, Tree(ToolFinder.ToolsDir), "as before");
        });
        With(root =>
        {
            var (before, v2, _) = V1In(root);
            ToolInstall.FailAt = FailOn(() => new IOException("still held (test)"), "busy-back", "recover-move");
            Assert.Equal("failed", ToolInstall.Install(v2, null, allowUpdate: true).State, "failed");
            Assert.Equal(1, Directory.GetDirectories(ToolFinder.ToolsDir, "houseCARL.busy-check-*").Length, "left under the busy-check name");
            ToolInstall.FailAt = null;
            Assert.Contains("a busy check had left", Cli("tools").Text, "the next listing puts it back");
            Assert.Equal(before, Tree(ToolFinder.ToolsDir), "as before");
        });
    }

    [Test]
    public static void Two_installs_at_once_the_second_is_busy()
    {
        With(root =>
        {
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            var zip = Zip(root, "v.zip", ("housecarl/housecarl-mcp.exe", "x"));
            var r = default(ToolInstall.Result);
            using (new FileStream(ToolInstall.LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
                r = ToolInstall.Install(zip, null, false);
            Assert.Equal("busy", r!.State, r.Message);
            Assert.Contains("Another tool install is running", r.Message, "said plainly");
            Assert.Equal("", Tree(ToolFinder.ToolsDir), "nothing unpacked, the lock gone");
            Assert.Equal("done", ToolInstall.Install(zip, null, false).State, "free again afterwards");
            Assert.True(Concord.Core.Verify.Ledger.Kinds.Contains("tool"), "the ledger knows the kind tool installs are recorded as");
        });
    }

    // ---------------------------------------------------------------- remove, open, --json, fingerprint

    [Test]
    public static void Remove_recycles_only_the_tools_own_folder_and_forgets_its_path()
    {
        With(root =>
        {
            ToolInstall.Install(Zip(root, "v1.zip", ("housecarl/housecarl-mcp.exe", "v1")), null, false);
            var (code, text) = Cli("tools", "remove", "housecarl");
            Assert.Equal(0, code, text);
            Assert.Equal(Path.Combine(ToolFinder.ToolsDir, "houseCARL"), Recycled.Single(), "tools\\houseCARL to the Recycle Bin");
            Assert.Null(ToolFinder.Remembered("housecarl"), "forgotten");
            // a program picked elsewhere is only forgotten, never deleted
            var mine = Path.Combine(root, "mine", "resaverpp-cli.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
            File.WriteAllText(mine, "x");
            ToolFinder.Remember("resaver", mine);
            Assert.Contains("forgotten", Cli("tools", "remove", "resaver").Text, "only forgotten");
            Assert.True(File.Exists(mine), "the file stays");
            Assert.Equal(1, Recycled.Count, "nothing else recycled");
        });
    }

    [Test]
    public static void Tools_json_and_open_for_the_window()
    {
        With(root =>
        {
            File.WriteAllText(Path.Combine(ToolFinder.ToolsDir, "ffmpeg.exe"), "x");
            var (code, text) = Cli("tools", "open", "housecarl", "--json");
            Assert.Equal(0, code, text);
            Assert.Equal(Path.Combine(ToolFinder.ToolsDir, "houseCARL"), (string?)JsonNode.Parse(text)!["path"], "open names the folder");
            Assert.True(Directory.Exists(Path.Combine(ToolFinder.ToolsDir, "houseCARL")), "and makes it");
            Assert.Equal(ToolFinder.ToolsDir, (string?)JsonNode.Parse(Cli("tools", "open", "--json").Text)!["path"], "open alone names the tools folder");
            (code, text) = Cli("tools", "--json");
            Assert.Equal(0, code, text);
            var j = JsonNode.Parse(text)!;
            Assert.Equal("concord-tools/1", (string?)j["format"], "format");
            var ff = j["tools"]!.AsArray().Single(t => (string?)t!["name"] == "ffmpeg")!;
            Assert.Equal("loose", (string?)ff["in_tools"], "a program loose in tools\\ (the 11.4 tip)");
            Assert.Equal(Path.Combine(ToolFinder.ToolsDir, "ffmpeg.exe"), (string?)ff["loose"], "named");
            var hc = j["tools"]!.AsArray().Single(t => (string?)t!["name"] == "housecarl")!;
            Assert.True((bool)hc["folder_exists"]!, "its own folder is there (empty)");
            Assert.Equal(12, (int)j["exit_codes"]!["unsafe"]!, "the exit codes listed for the window");
            // an empty own folder (made by open) is not an update
            Assert.Equal("nonet", ToolInstall.Inspect(Zip(root, "hc.zip", ("housecarl/housecarl-mcp.exe", "x")), null).State, "empty folder: a first install");
        });
    }

    [Test]
    public static void The_fingerprint_is_asked_only_when_allowed()
    {
        With(root =>
        {
            var zip = Zip(root, "hc.zip", ("housecarl/housecarl-mcp.exe", "x"));
            Assert.Equal("skipped", ToolInstall.Inspect(zip, null).Fingerprint.State, "not asked without --fingerprint");
            Assert.Equal("offline", ToolInstall.Inspect(zip, null, fingerprint: true, offline: true).Fingerprint.State, "offline: not asked (the override would throw)");
            var env = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
            try
            {
                // every spelling Offline.On takes (review 22 Dec, C45: tools install took only "1" / "true")
                foreach (var on in new[] { "1", "yes", "TRUE" })
                {
                    Environment.SetEnvironmentVariable("CONCORD_OFFLINE", on);
                    var (_, text) = Cli("tools", "install", zip, "--dry-run", "--fingerprint", "--json");
                    Assert.Equal("offline", (string?)JsonNode.Parse(text)!["fingerprint"]!["state"], $"CONCORD_OFFLINE={on} (the window's Internet switch) keeps it offline");
                }
            }
            finally { Environment.SetEnvironmentVariable("CONCORD_OFFLINE", env); }
            string? asked = null;
            ToolInstall.IdentifyOverride = md5 =>
            {
                asked = md5;
                return $"identify — 1 hash(es):\n\n{md5}\n  houseCARL  [id 181738]\n    file: houseCARL 2.2.3  v2.2.3  [MAIN]  18 MB\n    https://www.nexusmods.com/skyrimspecialedition/mods/181738\n";
            };
            var r = ToolInstall.Inspect(zip, null, fingerprint: true);
            Assert.Equal(ToolInstall.Md5(zip), asked, "only the MD5 is sent");
            Assert.Equal("check", r.State, "all checks, fingerprint included");
            Assert.Equal("matched", r.Fingerprint.State, "matched");
            Assert.Equal(181738, r.Fingerprint.ModId, "the mod");
            Assert.Equal("2.2.3", r.Fingerprint.Version, "the version");
            Assert.True(r.Fingerprint.ToolsOwnPage == true, "on the tool's own page");
            Assert.Equal("no-match", ToolInstall.ParseIdentify("x\n  no Nexus file matches this md5 — a hand-edited/repacked file", null).State, "no match");
        });
    }

    [Test]
    public static void Install_with_a_workspace_writes_a_ledger_entry()
    {
        using var s = new Sandbox();
        With(root =>
        {
            var zip = Zip(root, "hc.zip", ("housecarl/housecarl-mcp.exe", "x"));
            var (code, text) = s.Run("tools", "install", zip, "--json");
            Assert.Equal(0, code, text);
            Assert.Equal("done", (string?)JsonNode.Parse(text)!["state"], text);
            var ledger = File.ReadAllText(Concord.Core.Verify.Ledger.FileFor(s.Ws));
            Assert.Contains("\"kind\":\"tool\"", ledger.Replace(" ", ""), "kind tool");
            Assert.Contains("tools install: houseCARL", ledger, "what");
        });
    }

    // ---------------------------------------------------------------- the later cards' data

    [Test]
    public static void Which_conflicts_writes_the_summary_beside_the_rows()
    {
        using var s = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Copy A/Interface/same.txt"] = "the same bytes",
            ["mods/Copy B/Interface/same.txt"] = "the same bytes",
            ["mods/Copy A/Interface/diff.txt"] = "one",
            ["mods/Copy B/Interface/diff.txt"] = "two!",
        });
        var (code, text) = s.Run("which", "--conflicts", "--under", "interface");
        Assert.Equal(0, code, text);
        var j = JsonNode.Parse(File.ReadAllText(s.State("conflicts.summary.json")))!;
        Assert.Equal("concord-conflicts-summary/1", (string?)j["format"], "format");
        Assert.Equal(2, (int)j["paths"]!, "paths");
        Assert.Equal(1, (int)j["differ"]!, "differ");
        Assert.Equal(1, (int)j["identical"]!, "identical");
        var pair = j["pairs"]!.AsArray().Single()!;
        Assert.Equal("Copy A", (string?)pair["winner"], "winner");
        Assert.Equal("Copy B", (string?)pair["loser"], "loser");
        Assert.Equal(1, (int)pair["paths"]!, "count");
        Assert.Equal("interface", (string?)j["under"], "the filter");
    }

    [Test]
    public static void Hotkeys_summary_gives_each_clash_its_verdict_and_the_free_keys()
    {
        Binding B(int code, string mod, string label, string? ctx = null) =>
            new(code, Hotkeys.Name(code), mod, mod + ":key", label, "page", "DX", null, false, null, null, null, ctx, ctx != null ? "OnKeyDown" : null);
        var all = new List<Binding>
        {
            B(34, "Mod A", "Scroll in the menu"), B(34, "Mod B", "Struggle during a scene"),          // contexts differ by words
            B(35, "Mod C", "Toggle"), B(35, "Mod D", "Toggle too"),                           // same context: a person judges
            B(36, "Mod E", "x", "menu"), B(36, "Mod F", "y", "menu"),                          // proven, same: a clash
            B(37, "Mod G", "x", "scene"), B(37, "Mod H", "y", "menu"),                         // proven, apart: no clash
        };
        var j = Hotkeys.Summary(all);
        string V(int code) => (string)j["clashes"]!.AsArray().Single(c => (int)c!["code"]! == code)!["verdict"]!;
        Assert.Equal("probably-no-clash", V(34), "contexts differ by their words");
        Assert.Equal("judge", V(35), "same context by words");
        Assert.Equal("clash", V(36), "settled, same context");
        Assert.Equal("no-clash", V(37), "settled, apart");
        Assert.Equal(2, (int)j["settled"]!, "two settled");
        var free = j["free_keys"]!.AsArray().Select(f => (int)f!["code"]!).ToList();
        Assert.False(free.Contains(34) || free.Contains(37), "bound keys are not free");
        Assert.True(free.Contains(2), "1 is free");
        Assert.Equal("1", (string?)j["free_keys"]!.AsArray().First(f => (int)f!["code"]! == 2)!["name"], "with its name");
    }

    [Test]
    public static void Decide_show_json_lists_every_kept_decision()
    {
        using var s = new Sandbox();
        var dec = Path.Combine(s.Ws, "decisions");
        Directory.CreateDirectory(dec);
        File.WriteAllText(Path.Combine(dec, "crash-verdicts.json"),
            "{\"verdicts\":[{\"signature\":\"SkyrimSE.exe+0x1234\",\"exception\":\"EXCEPTION_ACCESS_VIOLATION\",\"verdict\":\"fixed\",\"note\":\"Address Library\",\"at\":\"2026-12-20T10:00:00\"}]}");
        var cfg = Path.Combine(s.Root, "mods", "Config Mod", "SKSE", "Plugins", "ConfigMod.ini");
        Assert.Equal(0, s.Run("pin", "add", cfg, "--key", "General.fChance", "--why", "test").Code, "a pin");
        File.WriteAllText(cfg, File.ReadAllText(cfg).Replace("25.0", "50.0"));
        File.WriteAllText(Path.Combine(dec, "redo.json"),
            "{\"format\":\"concord-redo/1\",\"edits\":[{\"id\":\"r1\",\"mod\":\"Config Mod\",\"file\":\"SKSE/Plugins/ConfigMod.ini\",\"change\":\"bEnabled=0\",\"sha256\":\"00\",\"stock_sha256\":\"11\",\"added\":\"2026-12-19\"}]}");
        Directory.CreateDirectory(Path.Combine(dec, "settings"));
        File.WriteAllText(Path.Combine(dec, "settings", "Config Mod.json"),
            "{\"mod\":\"Config Mod\",\"settings\":[{\"id\":\"a\",\"value\":\"keep\"},{\"id\":\"b\",\"value\":\"1\"}],\"groups\":[],\"decided_by\":\"user\"}");
        File.WriteAllText(Path.Combine(s.Ws, "ignore.txt"), "Dll Mod\n");
        var (code, text) = s.Run("decide", "show", "--json");
        Assert.Equal(0, code, text);
        Assert.Contains("decisions.json", text, "names the file");
        var l = Json.Read<DecisionList>(s.State("decisions.json"))!;
        Assert.Equal("concord-decisions/1", l.Format, "format");
        foreach (var k in new[] { "crash-verdict", "pin", "redo", "setting", "ignore" }) Assert.Equal(1, l.Counts[k], k);
        Assert.Equal("fixed", l.Items.Single(i => i.Kind == "crash-verdict").State, "the verdict");
        var pin = l.Items.Single(i => i.Kind == "pin");
        Assert.Equal("DRIFT", pin.State, "the pinned value changed");
        Assert.True(pin.NeedsYou, "a drift needs you");
        Assert.Equal("changed", l.Items.Single(i => i.Kind == "redo").State, "neither the edit nor stock: changed");
        Assert.Contains("1 not 'keep'", l.Items.Single(i => i.Kind == "setting").What, "settings counted");
        Assert.Equal(2, l.NeedsYou, "pin + redo need you");
        Assert.Equal(0, l.Problems.Count, "all read");
        // 'decide show' without --json still prints per mod, as before
        Assert.Equal(0, s.Run("decide", "show", "Config Mod").Code, "the old form");
    }

    [Test]
    public static void Help_names_the_new_commands_and_json_never_eats_a_name()
    {
        var (_, text) = Cli("help", "tools");
        Assert.Contains("tools install ARCHIVE", text, "help tools");
        Assert.Contains("15 unreadable", text, "the exit codes");
        Assert.Contains("decide show --json", Cli("help", "decide").Text, "help decide");
        var o = Concord.Cli.Program.ParseOptions(["--json", "x.zip"]);
        Assert.Equal("true", o["json"], "--json is a switch");
        Assert.Equal("x.zip", Concord.Cli.Program.Positional(["--json", "x.zip"]).Single(), "the archive stays positional");
    }
}
