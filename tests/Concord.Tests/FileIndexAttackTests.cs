using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>Attempts to make the kept list wrong without anybody noticing, each against the same complete walk.</summary>
public static partial class FileIndexTests
{
    /// <summary>A list of one mod that is already kept, so that the next command has only the journal to go by.</summary>
    private static (string Cache, string Dir) Known(Place place, params (string Rel, string Text)[] files)
    {
        var (cache, dir) = (place.Folder("cache"), place.Folder("mods", "m"));
        foreach (var (rel, text) in files)
        {
            var file = Path.Combine(dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
        place.Later();
        Check(cache, [dir], "first", true);
        Assert.Equal((1, 0, 0), Counts(Check(cache, [dir], "kept", true)), "kept");
        return (cache, dir);
    }

    [Test]
    public static void Two_files_that_swap_names_and_a_program_that_puts_the_old_time_back()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = Known(place, ("a.dds", "1"), ("b.dds", "22"), (@"s\c.dds", "333"), (@"t\c.dds", "4444"));
        var when = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        string P(string rel) => Path.Combine(dir, rel);
        File.Move(P("a.dds"), P("x")); File.Move(P("b.dds"), P("a.dds")); File.Move(P("x"), P("b.dds"));
        Check(cache, [dir], "two files", true);
        Directory.Move(P("s"), P("x")); Directory.Move(P("t"), P("s")); Directory.Move(P("x"), P("t"));
        Check(cache, [dir], "two folders", true);
        foreach (var f in new[] { "a.dds", "b.dds" }) File.SetLastWriteTimeUtc(P(f), when);
        Check(cache, [dir], "the same time", true);
        File.Move(P("a.dds"), P("x")); File.Move(P("b.dds"), P("a.dds")); File.Move(P("x"), P("b.dds"));
        Check(cache, [dir], "two files with the same time", true);
        File.AppendAllText(P("a.dds"), "more"); File.SetLastWriteTimeUtc(P("a.dds"), when);
        Check(cache, [dir], "longer, old time", true);
        File.WriteAllText(P("new"), "55555"); File.SetLastWriteTimeUtc(P("new"), when); File.Replace(P("new"), P("b.dds"), P("b.bak"));
        Check(cache, [dir], "replaced, old time", true);
    }

    [Test]
    public static void Names_that_differ_only_in_capitals()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = Known(place, (@"Textures\Sky.dds", "1"));
        File.Move(Path.Combine(dir, @"Textures\Sky.dds"), Path.Combine(dir, @"Textures\sky.DDS"));
        Check(cache, [dir], "a file", true);
        Directory.Move(Path.Combine(dir, "Textures"), Path.Combine(dir, "textures"));
        Check(cache, [dir], "a folder", true);
        Directory.Move(dir, Path.Combine(place.Top, "mods", "M"));
        Check(cache, [Path.Combine(place.Top, "mods", "M")], "the mod", true);
        Check(cache, [dir], "the mod, asked in the old capitals", true);
    }

    [Test]
    public static void Very_long_paths()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var deep = string.Join('\\', Enumerable.Range(0, 8).Select(i => new string((char)('a' + i), 120)));
        var (cache, dir) = Known(place, (deep + @"\one.dds", "1"));
        var file = Path.Combine(dir, deep, "one.dds");
        File.AppendAllText(file, "2");
        Check(cache, [dir], "written", true);
        File.Move(file, Path.Combine(dir, deep, new string('n', 200) + ".dds"));
        Check(cache, [dir], "renamed", true);
        Directory.Move(Path.Combine(dir, new string('a', 120)), Path.Combine(dir, "a"));
        Check(cache, [dir], "its first folder renamed", true);
        Directory.Move(Path.Combine(dir, "a"), Path.Combine(dir, new string('q', 250)));
        Check(cache, [dir], "and longer", true);
    }

    [Test]
    public static void A_mod_folder_that_is_a_link()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, real) = (place.Folder("cache"), place.Folder("elsewhere", "one"));
        var other = place.Folder("elsewhere", "two");
        File.WriteAllText(Path.Combine(real, "a.dds"), "1");
        File.WriteAllText(Path.Combine(other, "a.dds"), "22");
        // nine plain mods beside it: the mods folder is then read once for all of them
        var dirs = Enumerable.Range(0, 9).Select(i => place.Folder("mods", "m" + i)).ToList();
        var link = Path.Combine(place.Top, "mods", "linked");
        dirs.Add(link);
        Assert.True(Junction(link, real), "junction");
        place.Later();
        Check(cache, dirs, "first", true);
        File.AppendAllText(Path.Combine(real, "a.dds"), "more");
        Check(cache, dirs, "written at its real place", true);
        File.WriteAllText(Path.Combine(link, "b.dds"), "333");
        Check(cache, dirs, "written through the link", true);
        Directory.Delete(link);
        Check(cache, dirs, "the link is gone", true);
        Assert.True(Junction(link, other), "junction");
        Check(cache, dirs, "the link shows another folder", true);
        Directory.Delete(link);
        place.Folder("mods", "linked");
        Check(cache, dirs, "a plain folder in its place", true);
        dirs = [.. dirs.Select(d => Path.Combine(place.Top, "all", Path.GetFileName(d)))];
        Assert.True(Junction(Path.Combine(place.Top, "all"), Path.Combine(place.Top, "mods")), "junction");
        Check(cache, dirs, "the mods folder itself through a link", true);
        File.WriteAllText(Path.Combine(place.Top, "mods", "m1", "c.dds"), "1");
        Check(cache, dirs, "the same, written", true);
    }

    [Test]
    public static void A_file_written_through_memory()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = Known(place, ("a.bsa", new string('1', 5000)));
        var file = Path.Combine(dir, "a.bsa");
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Check(cache, [dir], "old time", true);
        using (var map = MemoryMappedFile.CreateFromFile(file, FileMode.Open))
        using (var view = map.CreateViewAccessor())
        {
            view.Write(4000, (byte)'2');
            Check(cache, [dir], "written, still open", true);
            view.Write(4001, (byte)'2');
            view.Flush();
            Check(cache, [dir], "flushed, still open", true);
            view.Write(4002, (byte)'2');
        }
        Check(cache, [dir], "closed", true);
        for (var i = 0; i < 20; i++) { Thread.Sleep(250); Check(cache, [dir], "closed, later " + i, true); }
        using (var map = MemoryMappedFile.CreateFromFile(file, FileMode.Open, null, 9000))
        using (var view = map.CreateViewAccessor())
        {
            view.Write(8000, (byte)'2');
            Check(cache, [dir], "longer, still open", true);
        }
        Check(cache, [dir], "longer, closed", true);
    }

    [Test]
    public static void Two_programs_at_once_that_ask_for_different_mods()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var cache = place.Folder("cache");
        var dirs = Enumerable.Range(0, 24).Select(i => place.Folder("mods", "m" + i)).ToList();
        foreach (var d in dirs) File.WriteAllText(Path.Combine(d, "a.dds"), "1");
        for (var round = 0; round < 15; round++)
        {
            Parallel.For(0, 3, new ParallelOptions { MaxDegreeOfParallelism = 3 }, who =>
            {
                for (var k = 0; k < 4; k++)
                {
                    FileIndex.List(cache, dirs.Where((_, i) => i % 3 != who || k == 3).ToList(), null, out _, true);
                    File.AppendAllText(Path.Combine(dirs[(round * 7 + who * 5 + k) % 24], "n" + who + k), "x");
                }
            });
            Check(cache, dirs, "round " + round, round % 2 == 0);
        }
    }

    [Test]
    public static void Started_through_Mod_Organizer_nothing_is_kept()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = Known(place, ("a.dds", "1"));
        var file = Path.Combine(cache, FileIndex.FileName);
        var before = File.ReadAllBytes(file);
        // any DLL under the name of Mod Organizer's own: with the real one loaded, Windows shows the mods' files in the game's folder
        var dll = Path.Combine(place.Folder("dll"), "usvfs_x64.dll");
        File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), dll);
        var loaded = NativeLibrary.Load(dll);
        try
        {
            File.WriteAllText(Path.Combine(dir, "b.dds"), "1");
            Assert.Equal((0, 0, 1), Counts(Check(cache, [dir], "in Mod Organizer", true)), "walked");
            Assert.True(File.ReadAllBytes(file).SequenceEqual(before), "the list is not touched");
        }
        finally { NativeLibrary.Free(loaded); }
        Assert.Equal((0, 1, 0), Counts(Check(cache, [dir], "outside again", true)), "outside again");
    }

    [Test]
    public static void A_drive_pulled_out_before_it_wrote_everything()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = Known(place, ("a.dds", "1"));
        var volume = Path.GetPathRoot(place.Top)!;
        using (var h = Win.CreateFileW(Win.Long(place.Top), Win.ReadAttributes, Win.ShareAll, 0, Win.OpenExisting, Win.BackupSemantics, 0)) volume = Win.NtfsVolume(h)!.Value.Volume;
        long End() { using var j = ChangeJournal.Open(volume)!; return j.Next; }
        // NTFS puts a drive back to its last whole state: the newest changes and their lines in the journal are gone together,
        // and what happens next gets lines of its own. Here: b.dds never came, and the lines about it are hidden
        var from = End();
        File.WriteAllText(Path.Combine(dir, "b.dds"), "1");
        Check(cache, [dir], "b.dds is in the list", true);
        File.Delete(Path.Combine(dir, "b.dds"));
        var to = End();
        place.Later();
        ChangeJournal.Lost = at => at >= from && at < to;
        try { Check(cache, [dir], "b.dds never came", true); }
        finally { ChangeJournal.Lost = null; }
        Check(cache, [dir], "all lines again", true);
    }

    [Test]
    public static void A_mod_that_may_not_be_read_for_a_moment_is_said_and_never_kept_as_empty()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (game, ini) = (place.Folder("game"), Path.Combine(place.Top, "ModOrganizer.ini"));
        place.Folder("game", "Data");
        place.Folder("profiles", "P");
        File.WriteAllText(ini, $"[General]\nselected_profile=P\ngamePath={game.Replace('\\', '/')}\n");
        File.WriteAllText(Path.Combine(place.Top, "profiles", "P", "modlist.txt"), "+m\n");
        File.WriteAllText(Path.Combine(place.Top, "profiles", "P", "plugins.txt"), "");
        var (cache, dir) = Known(place, ("a.dds", "1"), (@"s\b.dds", "1"));
        var profile = new Concord.Core.Mo2.Instance(place.Top).Profile("P");
        var was = VirtualData.IndexCacheDir;
        VirtualData.IndexCacheDir = cache;
        try
        {
            Assert.Equal(0, VirtualData.Build(profile).Warnings.Count, "all is read");
            foreach (var (closed, left) in new[] { (dir, 0), (Path.Combine(dir, "s"), 1) })
            {
                var folder = new DirectoryInfo(closed);
                var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
                var rights = folder.GetAccessControl();
                rights.AddAccessRule(rule);
                folder.SetAccessControl(rights);
                try
                {
                    var v = VirtualData.Build(profile);
                    Assert.Equal(left, v.Files.Count, "what can be read");
                    Assert.Contains("could not be read", string.Join(" | ", v.Warnings), "it is said");
                }
                finally { rights.RemoveAccessRule(rule); folder.SetAccessControl(rights); }
                var again = VirtualData.Build(profile);
                Assert.Equal((2, 0), (again.Files.Count, again.Warnings.Count), "all there again");
            }
        }
        finally { VirtualData.IndexCacheDir = was; }
    }

    [Test]
    public static void A_mods_folder_on_the_network_is_walked_each_time()
    {
        using var place = new Place();
        var (cache, dir) = (place.Folder("cache"), place.Folder("mods", "m"));
        File.WriteAllText(Path.Combine(dir, "a.dds"), "1");
        var far = $@"\\localhost\{dir[0]}$\{dir[3..]}"; // the drive is NTFS there too, but its journal is another PC's
        if (!Directory.Exists(far)) { Console.WriteLine($"  not tested: no {far}"); return; }
        for (var i = 0; i < 3; i++)
        {
            File.AppendAllText(Path.Combine(dir, "a.dds"), "more");
            Assert.Equal((0, 0, 1), Counts(Check(cache, [far], "over the network", true)), "walked");
        }
    }

    /// <summary>Windows notes a file's first change and then nothing until it is closed. When that first line is already gone
    /// from the journal at the first walk, nobody can know that the file is still being written.</summary>
    [Test]
    public static void A_file_still_being_written_whose_first_line_is_gone_is_right_once_it_is_closed()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = (place.Folder("cache"), place.Folder("mods", "m"));
        string volume;
        using (var h = Win.CreateFileW(Win.Long(place.Top), Win.ReadAttributes, Win.ShareAll, 0, Win.OpenExisting, Win.BackupSemantics, 0)) volume = Win.NtfsVolume(h)!.Value.Volume;
        long End() { using var j = ChangeJournal.Open(volume)!; return j.Next; }
        var file = Path.Combine(dir, "a.bsa");
        var from = End();
        var hand = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 0);
        hand.Write(new byte[10]);
        var to = End();
        place.Later();
        ChangeJournal.Lost = at => at >= from && at < to;
        long open;
        try
        {
            FileIndex.List(cache, [dir], null, out _, true);
            hand.Write(new byte[90]);
            place.Later();
            open = FileIndex.List(cache, [dir], null, out _, true)[0]!.Size(0);
        }
        finally { ChangeJournal.Lost = null; }
        hand.Dispose();
        Console.WriteLine($"  while it is open the list says {open} of 100 bytes");
        Check(cache, [dir], "closed", true);
    }

    [Test]
    public static void Extract_force_looks_through_every_folder_again()
    {
        using var s = new Sandbox();
        var (cache, dir) = (Path.Combine(s.Ws, "cache"), Path.Combine(s.Root, "mods", "Config Mod"));
        void Later() { for (var i = 0; i < 1000; i++) File.WriteAllText(Path.Combine(s.Root, "later.txt"), "x"); }
        Later();
        FileIndex.List(cache, [dir], null, out _, true);
        FileIndex.List(cache, [dir], null, out var kept, true);
        Assert.True(kept.Kept > 0 || Environment.GetEnvironmentVariable("CONCORD_TEST_JOURNAL") != "1", "the change journal was not used");
        if (kept.Kept == 0) return; // no change journal here
        string volume;
        using (var h = Win.CreateFileW(Win.Long(dir), Win.ReadAttributes, Win.ShareAll, 0, Win.OpenExisting, Win.BackupSemantics, 0)) volume = Win.NtfsVolume(h)!.Value.Volume;
        long End() { using var j = ChangeJournal.Open(volume)!; return j.Next; }
        // another system (Linux) writes to the drive and leaves no line in the journal
        var from = End();
        s.Write("mods/Config Mod/textures/new.dds", "1");
        var to = End();
        Later();
        ChangeJournal.Lost = at => at >= from && at < to;
        try { FileIndex.List(cache, [dir], null, out _, true); }
        finally { ChangeJournal.Lost = null; }
        Later();
        FileIndex.List(cache, [dir], null, out _, true);
        Assert.Equal(1, FileIndex.List(cache, [dir])[0]!.Count, "the new file is not in the kept list");
        var (code, text) = s.Run("extract", "--force");
        Assert.Equal(0, code, text);
        Assert.Equal(2, FileIndex.List(cache, [dir])[0]!.Count, "found by a full look");
    }

    [Test]
    public static void Another_user_of_the_PC_does_not_get_the_first_ones_list()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = Known(place, ("a.dds", "1"));
        var me = FileIndex.User;
        // the list lies next to the mods, so all users share the file; each may read other folders
        FileIndex.User = "S-1-5-21-1-2-3-1002";
        try
        {
            Assert.Equal((0, 0, 1), Counts(Check(cache, [dir], "the other user")), "the other user walks");
            Assert.Equal((1, 0, 0), Counts(Check(cache, [dir], "the other user again")), "and has a list then");
        }
        finally { FileIndex.User = me; }
        Assert.Equal((0, 0, 1), Counts(Check(cache, [dir], "the first user")), "the first user walks again");
    }

    [Test]
    public static void Extract_force_without_a_cache_folder()
    {
        using var s = new Sandbox();
        var cache = Path.Combine(s.Ws, "cache");
        if (Directory.Exists(cache)) Directory.Delete(cache, true); // the README in the workspace calls it safe to delete
        FileIndex.Forget(cache);
        var (code, text) = s.Run("extract", "--force");
        Assert.Equal(0, code, text);
    }

    private static string VolumeOf(string dir)
    {
        using var h = Win.CreateFileW(Win.Long(dir), Win.ReadAttributes, Win.ShareAll, 0, Win.OpenExisting, Win.BackupSemantics, 0);
        return Win.NtfsVolume(h)!.Value.Volume;
    }

    private static long End(string volume)
    {
        using var j = ChangeJournal.Open(volume)!;
        return j.Next;
    }

    [Test]
    public static void A_drive_pulled_out_forgets_a_file_that_came_while_Concord_looked()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, _) = Known(place, ("a.dds", "1"));
        var volume = VolumeOf(place.Top);
        var dir = place.Folder("mods", "new");
        place.Later();
        var (from, came) = (End(volume), -1L);
        File.WriteAllText(Path.Combine(place.Top, "other.txt"), "1");
        ChangeJournal.Lost = at =>
        {
            if (at < from || came >= 0) return false;
            came = End(volume); // the journal is read, the folder not yet
            File.WriteAllText(Path.Combine(dir, "b.dds"), "1");
            return false;
        };
        try { Assert.Equal(1, FileIndex.List(cache, [dir], null, out _, true)[0]!.Count, "b.dds is seen by the walk"); }
        finally { ChangeJournal.Lost = null; }
        File.Delete(Path.Combine(dir, "b.dds"));
        var to = End(volume);
        place.Later();
        ChangeJournal.Lost = at => at >= came && at < to;
        try { Check(cache, [dir], "b.dds never came", true); }
        finally { ChangeJournal.Lost = null; }
    }

    [Test]
    public static void A_command_that_began_before_does_not_put_a_forgotten_list_back()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = Known(place, ("a.dds", "1"));
        var volume = VolumeOf(place.Top);
        var from = End(volume);
        File.WriteAllText(Path.Combine(dir, "b.dds"), "1");
        var to = End(volume);
        place.Later();
        ChangeJournal.Lost = at => at >= from && at < to;
        try { FileIndex.List(cache, [dir], null, out _, true); }
        finally { ChangeJournal.Lost = null; }
        place.Later();
        FileIndex.List(cache, [dir], null, out _, true);
        Assert.Equal(1, FileIndex.List(cache, [dir])[0]!.Count, "b.dds is not in the kept list");
        FileIndex.List(cache, [dir], () => { FileIndex.Forget(cache); FileIndex.List(cache, [dir], null, out _, true); }, out _, true);
        Check(cache, [dir], "after the full look", true);
    }

    [Test]
    public static void A_drive_that_can_be_pulled_out_is_walked_each_time()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = Known(place, ("a.dds", "1"));
        var volume = VolumeOf(place.Top);
        Assert.True(Win.Bus(volume) > 0, "Windows says how the drive is connected");
        Win.TestBus = 7; // USB
        try
        {
            for (var i = 0; i < 2; i++) Assert.Equal((0, 0, 1), Counts(Check(cache, [dir], "on USB", true)), "walked");
        }
        finally { Win.TestBus = null; }
    }
}
