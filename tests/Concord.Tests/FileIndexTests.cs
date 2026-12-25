using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Concord.Core.Vfs;
using Concord.TestSupport;
using Microsoft.Win32.SafeHandles;

namespace Concord.Tests;

/// <summary>The file index may be fast only as long as it is right: whatever happens to the mod folders, its answer is
/// compared with a complete walk that asks every file itself.</summary>
public static partial class FileIndexTests
{
    private sealed class Place : IDisposable
    {
        public readonly string Top = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "concord-index-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        public string Folder(params string[] parts) => Directory.CreateDirectory(Path.Combine([Top, .. parts])).FullName;
        public void Dispose() => Remove(Top);

        /// <summary>The index looks twice at whatever happened last; this makes everything before it older.</summary>
        public void Later()
        {
            var file = Path.Combine(Top, "later.txt");
            for (var i = 0; i < 1000; i++) File.WriteAllText(file, "x");
        }

        /// <summary>Windows keeps no change journal on the temp drive: there the index walks every time.</summary>
        public bool NoJournal()
        {
            FileIndex.List(Folder("probe"), [Top], null, out _, true);
            FileIndex.List(Folder("probe"), [Top], null, out var second);
            // CONCORD_TEST_JOURNAL=1: a drive that has one, so a test that proves nothing is a failure
            if (second.Walked > 0 && Environment.GetEnvironmentVariable("CONCORD_TEST_JOURNAL") == "1") throw new AssertException("the change journal was not used");
            return second.Walked > 0;
        }
    }

    /// <summary>Deletes a folder; a junction in it goes as a junction, not with what it points to.</summary>
    private static void Remove(string dir)
    {
        if (!Path.GetFullPath(dir).StartsWith(Path.Combine(Path.GetTempPath(), "concord-index-"), StringComparison.OrdinalIgnoreCase)) throw new AssertException($"{dir} is not in the test's own folder");
        var d = new DirectoryInfo(dir);
        if (!d.Exists) return;
        if (!d.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            foreach (var f in d.EnumerateFiles().ToList()) { f.Attributes = FileAttributes.Normal; f.Delete(); }
            foreach (var s in d.EnumerateDirectories().ToList()) Remove(s.FullName);
        }
        d.Delete();
    }

    private static bool Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.WaitForExit();
        return p.ExitCode == 0;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string link, string file, nint security);

    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileTime(SafeFileHandle file, nint created, nint read, in long written);

    /// <summary>The truth: .NET's own walk, and every file opened and asked for its size and time.</summary>
    private static List<string>? Truth(string dir, bool ask = true)
    {
        if (!Directory.Exists(dir)) return null;
        var lines = new List<string>();
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
        {
            var (size, time) = (f.Length, f.LastWriteTimeUtc);
            if (ask)
            {
                using var h = File.OpenHandle(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                (size, time) = (RandomAccess.GetLength(h), File.GetLastWriteTimeUtc(h));
            }
            lines.Add($"{Path.GetRelativePath(dir, f.FullName)}|{size}|{time.Ticks}");
        }
        return lines;
    }

    private static List<string>? Said(FolderFiles? f)
    {
        if (f == null) return null;
        var lines = new List<string>();
        for (var d = 0; d < f.Folders.Length; d++)
            for (var i = f.First[d]; i < f.First[d + 1]; i++)
            {
                Assert.Equal(Path.Combine(f.Root, f.Rel(d, i)), f.FullPath(f.FolderOf(i), i), "a file's path");
                lines.Add($"{f.Rel(d, i)}|{f.Size(i)}|{f.TimeUtc(i).Ticks}");
            }
        return lines;
    }

    private static bool HasLink(string dir) => Directory.Exists(dir) && (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint) ||
        new DirectoryInfo(dir).EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, MaxRecursionDepth = 6 })
            .Any(d => d.Attributes.HasFlag(FileAttributes.ReparsePoint)));

    private static string Again(string cache, string dir)
    {
        var again = Said(FileIndex.List(cache, [dir], null, out var i)[0]);
        return $"{Counts(i)} {(again != null && Truth(dir)!.SequenceEqual(again) ? "right" : "wrong")}";
    }

    private static FileIndex Check(string cache, IReadOnlyList<string> dirs, string what, bool save = false, Action<TimeSpan>? took = null)
    {
        var start = Stopwatch.GetTimestamp();
        var said = FileIndex.List(cache, dirs, null, out var index, save);
        took?.Invoke(Stopwatch.GetElapsedTime(start));
        // before the files are opened: that alone puts a folder's list right
        var plains = dirs.Select(d => Truth(d, false)).ToList();
        for (var i = 0; i < dirs.Count; i++)
        {
            var plain = plains[i];
            var (a, b) = (Truth(dirs[i]), Said(said[i]));
            if (a == null && b == null) continue;
            if (a != null && b != null && a.SequenceEqual(b)) continue;
            // a folder with a link in it is walked the plain way each time, with the sizes Windows shows in the folder
            var asPlain = b != null && plain != null && plain.SequenceEqual(b);
            if (asPlain && HasLink(dirs[i])) continue;
            var (missing, wrong) = ((a ?? []).Except(b ?? []).Take(3), (b ?? []).Except(a ?? []).Take(3));
            throw new AssertException($"{what}\n{dirs[i]}\nthe plain walk says {(asPlain ? "the same as the index" : "something else")}\ntrue, not said: {string.Join(" ; ", missing)}\nsaid, not true: {string.Join(" ; ", wrong)}\ncounts {a?.Count} / {b?.Count}; kept {index.Kept}, looked at in part {index.Refreshed}, walked {index.Walked}; link {plain != null}; asked again alone: {Again(cache, dirs[i])}");
        }
        return index;
    }

    [Test]
    public static void Two_thousand_random_changes_never_give_a_wrong_answer()
    {
        using var place = new Place();
        var seed = int.TryParse(Environment.GetEnvironmentVariable("CONCORD_TEST_SEED"), out var s) ? s : 1224;
        var changes = int.TryParse(Environment.GetEnvironmentVariable("CONCORD_TEST_CHANGES"), out var c) ? c : 2000;
        var q = new Random(seed);
        var (mods, outside, linked) = (place.Folder("list", "mods"), place.Folder("outside"), place.Folder("linked"));
        string[] caches = [place.Folder("cache a"), place.Folder("cache b")];
        var made = 0;
        string Text(int n) => string.Concat(Enumerable.Repeat((char)('a' + made++ % 26), n));
        void Fill(string dir, int folders, int files)
        {
            for (var f = 0; f < folders; f++)
            {
                var d = Directory.CreateDirectory(Path.Combine(dir, "Übung " + f % 3, "f" + f)).FullName;
                for (var k = 0; k < files; k++) File.WriteAllText(Path.Combine(d, $"File{k}.txt"), Text(5));
            }
        }
        var many = int.TryParse(Environment.GetEnvironmentVariable("CONCORD_TEST_MODS"), out var w) ? w : 24;
        for (var m = 0; m < many; m++) Fill(place.Folder("list", "mods", "Mod " + m), m % 5 + 1, 3);

        string[] Mods() => Directory.GetDirectories(mods);
        string Mod() => Mods() is { Length: > 0 } a ? a[q.Next(a.Length)] : place.Folder("list", "mods", "Mod again");
        List<string> Dirs(string m) => HasLink(m) ? [m] : [m, .. Directory.EnumerateDirectories(m, "*", SearchOption.AllDirectories)];
        string Dir() { var a = Dirs(Mod()); return Fence.Own(place.Top, a[q.Next(a.Count)]); } // whatever is deleted, moved or written comes from here
        string? AnyFile()
        {
            for (var t = 0; t < 20; t++) if (Directory.GetFiles(Dir()) is { Length: > 0 } a) return a[q.Next(a.Length)];
            return null;
        }
        void Keep(string file, Action change) { var t = File.GetLastWriteTimeUtc(file); change(); File.SetLastWriteTimeUtc(file, t); }
        var (held, since) = (new List<FileStream>(), new Dictionary<FileStream, long>());
        TimeSpan index = default, all = default;
        var (log, done, steps, failed) = (new Queue<string>(), 0, 0, 0);
        var off = new HashSet<string>();
        string? oldIndex = null;

        string One()
        {
            var name = "n" + made++;
            switch (q.Next(34))
            {
                case 0: case 1: { var f = Path.Combine(Dir(), name + ".nif"); File.WriteAllText(f, Text(q.Next(9))); return "new file " + f; }
                case 2: { if (AnyFile() is not { } f) return ""; File.Delete(f); return "delete " + f; }
                case 3: { if (AnyFile() is not { } f) return ""; Keep(f, () => File.WriteAllText(f, Text((int)new FileInfo(f).Length))); return "same size, same time, other content " + f; }
                case 4:
                {
                    if (AnyFile() is not { } f) return "";
                    var n = Path.Combine(outside, name);
                    File.WriteAllText(n, Text((int)new FileInfo(f).Length));
                    File.Move(n, f, true);
                    return "replaced with the same size " + f;
                }
                case 5: { if (AnyFile() is not { } f) return ""; File.AppendAllText(f, Text(3)); return "longer " + f; }
                case 6: { if (AnyFile() is not { } f) return ""; File.Move(f, Path.Combine(Path.GetDirectoryName(f)!, name + ".TXT")); return "rename " + f; }
                case 7: { if (AnyFile() is not { } f) return ""; File.Move(f, Path.Combine(Path.GetDirectoryName(f)!, Path.GetFileName(f).ToUpperInvariant())); return "capitals " + f; }
                case 8: { if (AnyFile() is not { } f) return ""; File.Move(f, Path.Combine(Dir(), name + ".dds")); return "to another folder " + f; }
                case 9: { var d = Path.Combine(Dir(), name); Fill(d, q.Next(1, 3), 2); return "new folders " + d; }
                case 10: { var d = Dir(); Remove(d); return "delete folder " + d; }
                case 11: { var d = Dir(); Directory.Move(d, Path.Combine(Path.GetDirectoryName(d)!, "r" + name)); return "rename folder " + d; }
                case 12:
                {
                    var (d, to) = (Dir(), Dir());
                    if ((to + "\\").StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase)) return "";
                    Directory.Move(d, Path.Combine(to, name));
                    return $"move folder {d} to {to}";
                }
                case 13:
                {
                    var d = Dir(); var away = Path.Combine(outside, name);
                    Directory.Move(d, away);
                    File.WriteAllText(Path.Combine(away, "while away.txt"), Text(4));
                    if (q.Next(2) == 0) Fill(away, 1, 1);
                    if (q.Next(3) > 0) Directory.Move(away, d);
                    return "folder away, changed, back " + d;
                }
                case 14:
                {
                    var (a, b) = (Mod(), Mod()); if (a == b) return "";
                    Directory.Move(a, a + ".x"); Directory.Move(b, a); Directory.Move(a + ".x", b);
                    return $"names of two mods swapped {a} {b}";
                }
                case 15: { var m = Mod(); if (!off.Remove(m)) off.Add(m); return "switched on/off " + m; }
                case 16: { off.Clear(); foreach (var m in Mods()) if (q.Next(3) == 0) off.Add(m); return "other profile"; }
                case 17: { if (AnyFile() is not { } f) return ""; File.SetLastWriteTimeUtc(f, new DateTime(2011, 11, 11, 0, 0, 0, DateTimeKind.Utc).AddDays(q.Next(30000))); return "other time (clock back or forward) " + f; }
                case 18: { var d = Dir(); Directory.SetLastWriteTimeUtc(d, new DateTime(2015, 1, 1, 0, 0, 0, DateTimeKind.Utc)); return "folder time set back " + d; }
                case 19: { if (AnyFile() is not { } f) return ""; CreateHardLinkW(Path.Combine(Dir(), name + ".lnk"), f, 0); return "second name for " + f; }
                case 20:
                {
                    if (AnyFile() is not { } f) return "";
                    var two = Path.Combine(outside, name);
                    if (!CreateHardLinkW(two, f, 0)) return "";
                    File.AppendAllText(two, Text(q.Next(1, 5)));
                    if (q.Next(2) == 0) File.Delete(two);
                    return "changed through its name outside " + f;
                }
                case 21: { if (AnyFile() is not { } f) return ""; try { held.Add(new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1)); } catch (IOException) { return ""; } since[held[^1]] = Stopwatch.GetTimestamp(); held[^1].Seek(0, SeekOrigin.End); held[^1].Write("x"u8); return "held open " + f; }
                case 22: case 23: { if (held.Count == 0) return ""; var h = held[q.Next(held.Count)]; h.Write("yy"u8); h.Flush(); return "written while held " + h.Name; }
                case 24: { if (held.Count == 0) return ""; var h = held[q.Next(held.Count)]; if (q.Next(2) == 0) h.SetLength(q.Next(4)); held.Remove(h); h.Dispose(); return "closed " + h.Name; }
                case 25:
                {
                    var link = Path.Combine(Dir(), "link" + name);
                    File.WriteAllText(Path.Combine(linked, "behind the link" + q.Next(5)), Text(q.Next(9)));
                    if (q.Next(3) > 0 || !Junction(link, linked)) return "changed behind the links";
                    return "junction " + link;
                }
                case 26:
                {
                    foreach (var m in Mods())
                        foreach (var d in Directory.EnumerateDirectories(m, "link*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, MaxRecursionDepth = 8 }).ToList())
                            if (new DirectoryInfo(d) is { Exists: true } i && i.Attributes.HasFlag(FileAttributes.ReparsePoint)) { i.Delete(); return "junction gone " + d; }
                    return "";
                }
                case 27:
                {
                    var (from, to) = (Mod(), Path.Combine(mods, "Copy " + name));
                    if (HasLink(from)) return "";
                    foreach (var d in Dirs(from)) Directory.CreateDirectory(to + d[from.Length..]);
                    foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, to + f[from.Length..]);
                    if (q.Next(2) == 0) { Remove(from); Directory.Move(to, from); }
                    return "mod copied" + from;
                }
                case 28:
                {
                    var i = Path.Combine(caches[q.Next(2)], FileIndex.FileName);
                    if (!File.Exists(i) || q.Next(3) > 0) return "";
                    var b = File.ReadAllBytes(i);
                    if (q.Next(2) == 0) b[q.Next(b.Length)] ^= 4; else b = b[..q.Next(b.Length)];
                    File.WriteAllBytes(i, b);
                    return "index damaged";
                }
                case 29:
                {
                    var i = Path.Combine(caches[0], FileIndex.FileName);
                    if (oldIndex == null && File.Exists(i)) File.Copy(i, oldIndex = Path.Combine(place.Top, "old index"));
                    else if (oldIndex != null) { File.Copy(oldIndex, i, true); File.Delete(oldIndex); oldIndex = null; return "an older index put back"; }
                    return "";
                }
                case 30:
                {
                    if (AnyFile() is not { } f) return "";
                    var t = File.GetLastWriteTimeUtc(f); var n = (int)new FileInfo(f).Length;
                    File.Delete(f); File.WriteAllText(f, Text(n)); File.SetLastWriteTimeUtc(f, t);
                    return "deleted and made again, same size and time " + f;
                }
                case 31: { if (AnyFile() is not { } f) return ""; File.WriteAllText(f + ":extra", Text(5)); return "second stream " + f; }
                case 32: { if (AnyFile() is not { } f) return ""; File.SetAttributes(f, q.Next(2) == 0 ? FileAttributes.Hidden | FileAttributes.System : FileAttributes.Normal); return "attributes " + f; }
                default:
                {
                    var to = Path.Combine(place.Top, "list" + name);
                    if (q.Next(4) > 0 || held.Count > 0) return "";
                    Directory.Move(Path.Combine(place.Top, "list"), to);
                    for (var again = 0; ; again++) // a virus scanner may be looking into it
                        try { Directory.Move(to, Path.Combine(place.Top, "list")); break; }
                        catch (Exception e) when (again < 100 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
                    return "whole list renamed and back";
                }
            }
        }

        try
        {
            while (done < changes)
            {
                for (var n = q.Next(1, 4); n > 0 && done < changes; n--)
                {
                    string what;
                    try { what = One(); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { what = ""; failed++; } // held or read only: what was done of it counts
                    if (what.Length == 0) continue;
                    done++;
                    log.Enqueue(what);
                    if (log.Count > 12) log.Dequeue();
                }
                // two minutes at most: a file written to since before the oldest line of the journal is the one case the index cannot see
                while (held.Count > 6 || (held.Count > 0 && Stopwatch.GetElapsedTime(since[held[0]]).TotalMinutes > 2)) { held[0].Dispose(); held.RemoveAt(0); }
                // never many more mods than at the start and no endless growth
                foreach (var m in Mods().Skip(many + 16)) if (!held.Any(h => h.Name.StartsWith(m))) try { Remove(m); } catch (IOException) { }
                steps++;
                var start = Stopwatch.GetTimestamp();
                Check(caches[q.Next(5) == 0 ? 1 : 0], [.. Mods().Where(m => !off.Contains(m)), Path.Combine(mods, "not there"), outside],
                    $"seed {seed}, step {steps}, change {done}:\n" + string.Join("\n", log), q.Next(3) == 0, t => index += t);
                all += Stopwatch.GetElapsedTime(start);
                if (steps % 100 == 0) Console.WriteLine($"  {done} changes, {steps} steps, {failed} not possible; index {index.TotalSeconds:0.0} s, compared {all.TotalSeconds:0.0} s");
            }
        }
        finally { foreach (var h in held) h.Dispose(); }
        Assert.True(failed < changes / 5, $"{failed} changes could not be made");
    }

    [Test]
    public static void A_second_command_reads_only_what_changed()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var cache = place.Folder("cache");
        var dirs = Enumerable.Range(0, 12).Select(i => place.Folder("mods", "m" + i)).ToList();
        foreach (var d in dirs) File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(d, "textures")).FullName, "a.dds"), "1");
        place.Later();
        Assert.Equal(12, Check(cache, dirs, "first").Walked, "the first command walks");
        Assert.Equal((12, 0, 0), Counts(Check(cache, dirs, "nothing changed")), "nothing changed");
        File.WriteAllText(Path.Combine(dirs[3], "textures", "a.dds"), "2");
        File.WriteAllText(Path.Combine(dirs[4], "textures", "b.dds"), "2");
        Assert.Equal((10, 2, 0), Counts(Check(cache, dirs, "two mods changed")), "two mods changed");
        Directory.Move(dirs[5], dirs[5] + " renamed");
        dirs[5] += " renamed";
        Assert.Equal((9, 3, 0), Counts(Check(cache, dirs, "one renamed")), "one renamed");
    }

    private static (int, int, int) Counts(FileIndex i) => (i.Kept, i.Refreshed, i.Walked);

    [Test]
    public static void Another_start_of_Windows_a_new_journal_or_a_gap_in_it_means_walking_again()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var cache = place.Folder("cache");
        var dir = place.Folder("mods", "m");
        File.WriteAllText(Path.Combine(dir, "a.dds"), "1");
        var file = Path.Combine(cache, FileIndex.FileName);
        place.Later();
        Check(cache, [dir], "first");
        var good = File.ReadAllBytes(file);
        var at = 48 + 4 + 1 + good[52]; // head, number of drives, the drive's name
        foreach (var (what, where) in new[] { ("serial", at), ("start of Windows", at + 4), ("rights", at + 8), ("journal", at + 9), ("position", at + 17), ("position far off", at + 22), ("file", at + 25), ("folder", at + 33), ("time", at + 41), ("reason", at + 49) })
        {
            var b = (byte[])good.Clone();
            b[where] ^= (byte)(what == "rights" ? 1 : 8);
            SHA256.HashData(b.AsSpan(48)).CopyTo(b, 16);
            File.WriteAllBytes(file, b);
            Assert.Equal((0, 0, 1), Counts(Check(cache, [dir], what)), what);
        }
        File.WriteAllBytes(file, good);
        Assert.Equal((1, 0, 0), Counts(Check(cache, [dir], "untouched")), "untouched");
    }

    [Test]
    public static void Changes_made_while_the_folders_are_read_are_seen_by_the_next_command()
    {
        using var place = new Place();
        var dirs = Enumerable.Range(0, 10).Select(i => place.Folder("mods", "m" + i)).ToList();
        foreach (var d in dirs) for (var f = 0; f < 8; f++) File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(d, "f" + f, "g")).FullName, "a.dds"), "1");
        for (var round = 0; round < 40; round++)
        {
            var cache = place.Folder("cache" + round % 3);
            if (round % 6 == 0) File.Delete(Path.Combine(cache, FileIndex.FileName));
            using var stop = new CancellationTokenSource();
            var busy = Task.Run(() =>
            {
                var q = new Random(round);
                while (!stop.IsCancellationRequested)
                {
                    var (a, b) = (Path.Combine(dirs[q.Next(10)], "f" + q.Next(8)), Path.Combine(dirs[q.Next(10)], "f" + q.Next(8)));
                    try
                    {
                        if (q.Next(2) == 0 && a != b) { Directory.Move(a, a + "x"); Directory.Move(b, a); Directory.Move(a + "x", b); }
                        else File.AppendAllText(Path.Combine(a, "g", "n" + q.Next(5)), "x");
                    }
                    catch (IOException) { } // the walk has the folder open: the next one then
                }
            });
            for (var k = 0; k < 3; k++) FileIndex.List(cache, dirs, null, out _, true);
            stop.Cancel();
            busy.Wait();
            Check(cache, dirs, "round " + round);
        }
    }

    [Test]
    public static void A_folder_that_may_not_be_opened_is_left_out_like_before()
    {
        using var place = new Place();
        if (!OperatingSystem.IsWindows()) return;
        var (cache, dir) = (place.Folder("cache"), place.Folder("mods", "m"));
        var closed = new DirectoryInfo(place.Folder("mods", "m", "closed"));
        File.WriteAllText(Path.Combine(dir, "a.dds"), "1");
        File.WriteAllText(Path.Combine(closed.FullName, "b.dds"), "1");
        Assert.Equal(2, Said(FileIndex.List(cache, [dir])[0])!.Count, "both files");
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var rights = closed.GetAccessControl();
        rights.AddAccessRule(rule);
        closed.SetAccessControl(rights);
        try { Assert.Equal(1, Said(FileIndex.List(cache, [dir])[0])!.Count, "the closed folder is left out"); }
        finally { rights.RemoveAccessRule(rule); closed.SetAccessControl(rights); }
        Check(cache, [dir], "opened again");
    }

    [Test]
    public static void Without_a_cache_folder_everything_is_walked_and_nothing_is_written()
    {
        using var place = new Place();
        var dir = place.Folder("mods", "m");
        File.WriteAllText(Path.Combine(dir, "a.dds"), "1");
        var said = FileIndex.List(null, [dir, Path.Combine(place.Top, "no"), Path.Combine(dir, "a.dds")]);
        Assert.True(Truth(dir)!.SequenceEqual(Said(said[0])!), "walked");
        Assert.Null(said[1], "no folder");
        Assert.Null(said[2], "a file");
    }

    [Test]
    public static void A_file_with_an_impossible_date_stops_nothing()
    {
        using var place = new Place();
        if (!OperatingSystem.IsWindows()) return;
        var (cache, dir) = (place.Folder("cache"), place.Folder("mods", "m"));
        var file = Path.Combine(dir, "a.dds");
        File.WriteAllText(file, "1");
        foreach (var time in new[] { 0x7FFFFFFFFFFF0000, DateTime.MaxValue.ToFileTimeUtc() + 1, DateTime.MaxValue.ToFileTimeUtc() })
        {
            using (var h = File.OpenHandle(file, FileMode.Open, FileAccess.Write)) if (!SetFileTime(h, 0, 0, time)) return;
            var want = time <= DateTime.MaxValue.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(time) : DateTime.FromFileTimeUtc(0);
            foreach (var where in new[] { null, cache, cache })
            {
                var said = FileIndex.List(where, [dir])[0]!;
                Assert.Equal(1, said.Count, "the file is there");
                Assert.Equal(want, said.TimeUtc(0), "its date");
            }
        }
    }

    [Test]
    public static void Very_many_changed_files_are_asked_themselves_and_only_once()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir, other) = (place.Folder("cache"), place.Folder("mods", "m"), place.Folder("other"));
        var files = Enumerable.Range(0, 1500).Select(i => Path.Combine(dir, i + ".dds")).ToList();
        foreach (var f in files) File.WriteAllText(f, "1");
        for (var i = 0; i < 50; i++) CreateHardLinkW(Path.Combine(other, i + ".dds"), files[i], 0);
        Check(cache, [dir], "first", true);
        for (var i = 0; i < 50; i++) File.AppendAllText(Path.Combine(other, i + ".dds"), "more"); // the list in dir does not show this
        foreach (var f in files) File.SetAttributes(f, File.GetAttributes(f) ^ FileAttributes.Hidden);
        for (var i = 25; i < 50; i++) File.AppendAllText(Path.Combine(other, i + ".dds"), "and more"); // Windows writes this down for dir
        place.Later();
        Assert.Equal((0, 1, 0), Counts(Check(cache, [dir], "all changed")), "looked at");
        Assert.Equal((1, 0, 0), Counts(Check(cache, [dir], "nothing since")), "not again");
    }

    [Test]
    public static void Leftovers_of_stopped_commands_go_and_an_unchanged_index_is_not_written_again()
    {
        using var place = new Place();
        if (place.NoJournal()) return;
        var (cache, dir) = (place.Folder("cache"), place.Folder("mods", "m"));
        File.WriteAllText(Path.Combine(dir, "a.dds"), "1");
        var (old, young) = (Path.Combine(cache, FileIndex.FileName + ".1.aaaaaaaa.tmp"), Path.Combine(cache, FileIndex.FileName + ".2.bbbbbbbb.tmp"));
        File.WriteAllText(old, "");
        File.WriteAllText(young, "");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-2));
        // a folder whose name ends in a space is there for the drive, not for .NET
        var dirs = Enumerable.Range(0, 9).Select(i => place.Folder("mods", "n" + i)).Append(dir).ToList();
        Directory.CreateDirectory(@"\\?\" + Path.Combine(place.Top, "mods", "odd "));
        dirs.Add(Path.Combine(place.Top, "mods", "odd "));
        try
        {
            Check(cache, dirs, "first");
            Assert.True(!File.Exists(old) && File.Exists(young), "only the old leftover goes");
            var written = File.GetLastWriteTimeUtc(Path.Combine(cache, FileIndex.FileName));
            for (var i = 0; i < 3; i++) Check(cache, dirs, "again");
            Assert.Equal(written, File.GetLastWriteTimeUtc(Path.Combine(cache, FileIndex.FileName)), "the index was not written again");
        }
        finally { Directory.Delete(@"\\?\" + Path.Combine(place.Top, "mods", "odd ")); }
    }
}
