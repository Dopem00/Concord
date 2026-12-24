using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Review 22 Dec, M2 and M8: a folder or file moves whole or not at all, also between drives. The other drive is
/// the same temp folder written as \\?\C:\...: another root to Windows (Directory.Move refuses it), still inside the test's
/// own folder.</summary>
public static class SafeMoveTests
{
    /// <summary>The same place under another root, as a second drive looks to a move.</summary>
    internal static string OtherRoot(string path) => @"\\?\" + Path.GetFullPath(path);

    private static void With(Action<string> run)
    {
        var d = Directory.CreateTempSubdirectory("concord-move-").FullName;
        try { run(d); }
        finally
        {
            foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(d, true);
        }
    }

    private static string Mod(string d)
    {
        var mod = Path.Combine(d, "mods", "Öykü Mod");
        Directory.CreateDirectory(Path.Combine(mod, "meshes", "empty"));
        File.WriteAllText(Path.Combine(mod, "a.esp"), "plugin");
        File.WriteAllText(Path.Combine(mod, "meshes", "b.nif"), "mesh");
        File.SetLastWriteTimeUtc(Path.Combine(mod, "a.esp"), new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        File.SetAttributes(Path.Combine(mod, "meshes", "b.nif"), FileAttributes.ReadOnly);
        return mod;
    }

    private static string Fails(Action act)
    {
        try { act(); }
        catch (IOException e) { return e.Message; }
        throw new AssertException("the move should have failed");
    }

    /// <summary>Review 22 Dec, M8: an undo while a file of the mod is open elsewhere. Nothing moves and the mod stays on in
    /// MO2's list; the caller then undoes it for real and asks <see cref="IsOn"/> again.</summary>
    internal static void UndoWithAnOpenFile(Sandbox sb, string mod, params string[] undo)
    {
        var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        if (!IsOn(sb, mod)) File.WriteAllText(list, "+" + mod + "\r\n" + File.ReadAllText(list));
        var before = File.ReadAllText(list);
        var files = Directory.GetFiles(Path.Combine(sb.Root, "mods", mod), "*", SearchOption.AllDirectories);
        using (new FileStream(files[0], FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (code, text) = sb.Run(undo);
            Assert.True(code != 0, "refused while a file is open: " + text);
            Assert.Contains(mod, text, "the error names the folder");
        }
        Assert.Equal(files.Length, Directory.GetFiles(Path.Combine(sb.Root, "mods", mod), "*", SearchOption.AllDirectories).Length, "the folder is whole");
        Assert.Equal(before, File.ReadAllText(list), "the mod is still on in MO2's list");
    }

    internal static bool IsOn(Sandbox sb, string mod) => File.ReadAllLines(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt")).Contains("+" + mod);

    [Test]
    public static void A_folder_moves_whole_on_one_drive_and_to_another_drive()
    {
        foreach (var other in new[] { false, true })
            With(d =>
            {
                var mod = Mod(d);
                var to = Path.Combine(other ? OtherRoot(d) : d, "kept", "x", "Öykü Mod");
                Assert.Null(SafeMove.Folder(mod, to), "leftover");
                Assert.False(Directory.Exists(mod), "the original is gone");
                Assert.Equal("plugin", File.ReadAllText(Path.Combine(to, "a.esp")), "a.esp");
                Assert.Equal("mesh", File.ReadAllText(Path.Combine(to, "meshes", "b.nif")), "the read-only file");
                Assert.True(Directory.Exists(Path.Combine(to, "meshes", "empty")), "the empty folder came too");
                Assert.Equal(2020, File.GetLastWriteTimeUtc(Path.Combine(to, "a.esp")).Year, "the file's date");
                Assert.Equal(0, Directory.GetFileSystemEntries(Path.Combine(d, "mods")).Length, "nothing else in mods");
                Assert.Equal(1, Directory.GetFileSystemEntries(Path.Combine(d, "kept", "x")).Length, "nothing else in kept");
            });
    }

    /// <summary>The test's other drive is one Windows itself refuses to move a folder to.</summary>
    [Test]
    public static void The_other_root_is_refused_by_a_plain_move() => With(d =>
        Assert.Contains("root", Fails(() => Directory.Move(Mod(d), Path.Combine(OtherRoot(d), "to"))), "Directory.Move"));

    [Test]
    public static void A_folder_with_an_open_file_stays_whole_and_a_second_try_works()
    {
        foreach (var other in new[] { false, true })
            foreach (var share in new[] { FileShare.Read, FileShare.None })
                With(d =>
                {
                    var mod = Mod(d);
                    var to = Path.Combine(other ? OtherRoot(d) : d, "kept", "Öykü Mod");
                    using (new FileStream(Path.Combine(mod, "a.esp"), FileMode.Open, FileAccess.Read, share))
                        Assert.Contains("Öykü Mod", Fails(() => SafeMove.Folder(mod, to)), "the error names the folder");
                    Assert.Equal(2, Directory.GetFiles(mod, "*", SearchOption.AllDirectories).Length, "the original is whole");
                    Assert.Equal(1, Directory.GetFileSystemEntries(Path.Combine(d, "mods")).Length, "under its own name");
                    Assert.Equal(0, Directory.GetFileSystemEntries(Path.Combine(d, "kept")).Length, "no half copy");
                    SafeMove.Folder(mod, to);
                    Assert.Equal(2, Directory.GetFiles(to, "*", SearchOption.AllDirectories).Length, "moved the second time");
                });
    }

    /// <summary>A virus scanner or the search index opens a new folder for a few milliseconds: no reason to refuse the move
    /// (final test of 0.2.1, 23 Dec).</summary>
    [Test]
    public static void A_folder_that_is_open_for_a_moment_is_moved() => With(d =>
    {
        var mod = Mod(d);
        var to = Path.Combine(d, "kept", "Moved");
        var open = new FileStream(Path.Combine(mod, "a.esp"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var other = new Thread(() => { Thread.Sleep(60); open.Dispose(); });
        other.Start();
        SafeMove.Folder(mod, to);
        other.Join();
        Assert.Equal(2, Directory.GetFiles(to, "*", SearchOption.AllDirectories).Length, "moved whole");
        Assert.False(Directory.Exists(mod), "and gone from where it was");
    });

    [Test]
    public static void What_is_at_the_target_is_never_touched() => With(d =>
    {
        var mod = Mod(d);
        var to = Path.Combine(d, "kept");
        Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(to, "mine.txt"), "mine");
        Assert.Contains("exists already", Fails(() => SafeMove.Folder(mod, to)), "folder on folder");
        Assert.Contains("exists already", Fails(() => SafeMove.File(Path.Combine(mod, "a.esp"), Path.Combine(to, "mine.txt"))), "file on file");
        Assert.Contains("is not there", Fails(() => SafeMove.Folder(mod + "x", Path.Combine(d, "new"))), "no such folder");
        Assert.Equal("mine", File.ReadAllText(Path.Combine(to, "mine.txt")), "the target");
        Assert.True(File.Exists(Path.Combine(mod, "a.esp")), "the original");
    });

    [Test]
    public static void A_file_moves_whole_or_stays()
    {
        foreach (var other in new[] { false, true })
            With(d =>
            {
                var f = Path.Combine(Mod(d), "meshes", "b.nif");
                var to = Path.Combine(other ? OtherRoot(d) : d, "kept", "b.nif");
                using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Assert.Contains("b.nif", Fails(() => SafeMove.File(f, to)), "the error names the file");
                Assert.True(File.Exists(f), "the original stays");
                Assert.Equal(0, Directory.GetFileSystemEntries(Path.Combine(d, "kept")).Length, "no half copy");
                SafeMove.File(f, to);
                Assert.False(File.Exists(f), "gone");
                Assert.Equal("mesh", File.ReadAllText(to), "moved");
            });
    }
}
