using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace Concord.Core.Vfs;

/// <summary>Every file of one folder and of the folders in it: name, size and time. The order is the one .NET lists them
/// in (a folder's own files first, then the folders in it, level by level).</summary>
public sealed class FolderFiles
{
    /// <summary>The folder on disk, as the caller wrote it.</summary>
    public string Root { get; internal set; } = "";
    /// <summary>The folders, relative to <see cref="Root"/> with '\'; the first is "" (the root itself).</summary>
    public string[] Folders { get; internal init; } = [];
    /// <summary>The files of folder f are First[f] up to (not with) First[f + 1].</summary>
    public int[] First { get; internal init; } = [0];

    // the names in one piece: UTF-8 from the index, or as strings where Windows' plain list was used
    internal byte[] Text = [];
    internal int[] TextAt = [0];
    internal string[]? Names;
    internal long[] Sizes = [], Times = [];
    // for the index only: the ids NTFS gives folders and files, and how many folders are directly in each folder
    internal ulong[] FolderIds = [], FileIds = [];
    internal int[] Subs = [];

    /// <summary>How many of the folders this user may not open; their files are missing here.</summary>
    public int Unread { get; private init; }

    public int Count => Sizes.Length;
    public string Name(int file) => Names != null ? Names[file] : Encoding.UTF8.GetString(Utf8(file));
    internal ReadOnlySpan<byte> Utf8(int file) => Text.AsSpan(TextAt[file], TextAt[file + 1] - TextAt[file]);
    public long Size(int file) => Sizes[file];
    /// <summary>1601 for a time .NET cannot hold (NTFS takes any number).</summary>
    public DateTime TimeUtc(int file) => DateTime.FromFileTimeUtc(Times[file] is >= 0 and <= LastTime ? Times[file] : 0);
    private const long LastTime = 2650467743999999999; // the end of the year 9999
    public string Rel(int folder, int file) => Folders[folder].Length == 0 ? Name(file) : Folders[folder] + "\\" + Name(file);
    public string FullPath(int folder, int file) => Path.Combine(Root, Folders[folder], Name(file));
    /// <summary>The folder a file is in, for a caller that only kept the file's number.</summary>
    public int FolderOf(int file)
    {
        int lo = 0, hi = Folders.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (First[mid] <= file) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>Today's plain walk, with nothing remembered: the answer wherever the index cannot vouch for one.</summary>
    public static FolderFiles Walk(string dir)
    {
        var (folders, first, names, sizes, times) = (new List<string>(), new List<int>(), new List<string>(), new List<long>(), new List<long>());
        using var all = new Lister(dir);
        while (all.MoveNext())
        {
            var (folder, name, size, time) = all.Current;
            var rel = Path.GetRelativePath(dir, folder) is var r && r == "." ? "" : r;
            if (folders.Count == 0 || folders[^1] != rel) { folders.Add(rel); first.Add(names.Count); }
            names.Add(name); sizes.Add(size); times.Add(time);
        }
        first.Add(names.Count);
        return new FolderFiles { Root = dir, Folders = [.. folders], First = [.. first], Names = [.. names], Sizes = [.. sizes], Times = [.. times], Unread = all.Unread };
    }

    private sealed class Lister(string dir) : FileSystemEnumerator<(string Folder, string Name, long Size, long Time)>(dir,
        new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = 0 })
    {
        private string? _last;
        public int Unread;

        protected override bool ShouldIncludeEntry(ref FileSystemEntry e) => !e.IsDirectory;
        protected override (string Folder, string Name, long Size, long Time) TransformEntry(ref FileSystemEntry e) =>
            (_last != null && e.Directory.SequenceEqual(_last) ? _last : _last = e.Directory.ToString(), e.FileName.ToString(), e.Length, Time(ref e));
        protected override bool ContinueOnError(int error)
        {
            if (error != Win.AccessDenied) return false;
            Unread++;
            return true;
        }
    }

    private static long Time(ref FileSystemEntry e)
    {
        try { return e.LastWriteTimeUtc.ToFileTime(); }
        catch (ArgumentOutOfRangeException) { return 0; }
    }
}

/// <summary>One shared list of every file in the mod folders (path, size, time), kept in the workspace between commands as
/// cache\file-index.bin; safe to delete. The first command walks through all folders; the next ones ask Windows' change
/// journal (<see cref="ChangeJournal"/>) what happened since and look only there.
/// It never trusts a guess. A folder is taken from the file only when the journal has an unbroken record since the folder
/// was read; everything else is walked again: another drive format, no journal, a journal that no longer reaches back
/// far enough, a PC that was restarted since or a drive on a cable (another system may have written to it), a link inside the folder, a
/// folder that may not be opened, a damaged file. Folders are known by the id NTFS gives them, not by name, so a renamed
/// mod or another profile finds its folders again and a copied one does not. Nothing is kept or taken from the file in a
/// process that Mod Organizer started.</summary>
public sealed class FileIndex
{
    public const string FileName = "file-index.bin";
    private const uint Magic = 0x58494643; // "CFIX"
    private const int FormatVersion = 3;
    /// <summary>The Windows user this process runs as; a test sets another.</summary>
    internal static string User = WindowsIdentity.GetCurrent().User?.Value ?? "";
    private const int ManyFolders = 200, MostOpen = 100_000, ManyAsked = 1_000;
    private const long FarBack = 4 << 20, Margin = 64 << 10;

    /// <summary>What the journal says about one drive since the index was written.</summary>
    private sealed class Changes
    {
        /// <summary>Folders whose list may be different now.</summary>
        public readonly HashSet<ulong> Folders = [];
        /// <summary>Files with a line in the journal. The line's folder says nothing about a second name (hard link): a change
        /// through either name gets the folder of the first, and only the folder it was opened in shows the new size.</summary>
        public readonly HashSet<ulong> Files = [];
        /// <summary>Files somebody still has open after a change: Windows notes no further change until they are closed.</summary>
        public HashSet<ulong> Open = [];
        public ChangeJournal.Line Anchor;
        /// <summary>The newest line of all.</summary>
        public ChangeJournal.Line Last;
        /// <summary>How many closed files were asked for their size and time one by one.</summary>
        public int Asked;

        public bool Touched(ulong file) => Files.Contains(file) || Open.Contains(file);

        public void Add(ChangeJournal.Line l, long margin)
        {
            if (Anchor.File == 0 || Anchor.At < margin) Anchor = l;
            Last = l;
            if (l.IsFolder)
            {
                Folders.Add(l.File);
                Folders.Add(l.Folder);
                return;
            }
            if (l.Place) Folders.Add(l.Folder);
            Files.Add(l.File);
            if (l.Closed) Open.Remove(l.File); else Open.Add(l.File);
        }
    }

    /// <summary>One drive: its journal's id, a journal line everything below was read after, and its folders by id.</summary>
    private sealed class Drive
    {
        public string Volume = "";
        public uint Serial, Boot;
        /// <summary>Read with administrator rights: a normal user may not see all of these folders.</summary>
        public bool Admin;
        public ulong Journal;
        public ChangeJournal.Line Anchor;
        /// <summary>The newest line that was read then.</summary>
        public ChangeJournal.Line Last;
        /// <summary>Whose rights these folders were read with: a workspace in the mod folder is shared by all users of the PC.</summary>
        public string User = "";
        public HashSet<ulong> Open = [];
        /// <summary>Folder id -> where its list is in the file's bytes; length 0: a folder with a link in it, walked each time.</summary>
        public readonly ConcurrentDictionary<ulong, (int At, int Length)> Stored = new();

        // this run
        public bool Usable;
        public Changes Now = new();
        /// <summary>Everything the journal still knows, for files the index sees for the first time; null when it cannot be
        /// read. Read only when it is needed.</summary>
        public Lazy<Changes?> All = new(() => null);
        public readonly ConcurrentDictionary<ulong, FolderFiles?> Read = new();
        public int Listed;
    }

    /// <summary>One folder while a list is put together: taken from the old list (Old, From) or just read.</summary>
    private sealed class Listing
    {
        public string Rel = "";
        public ulong Id;
        public int From = -1;
        public List<(string Name, ulong Id)> Subs = [];
        public byte[] Text = [];
        public int[] TextEnd = [];
        public long[] Sizes = [], Times = [];
        public ulong[] Files = [];
    }

    private enum Read { Fine, Gone, Odd }

    private readonly string? _path;
    private readonly byte[] _file = [];
    private readonly List<Drive> _drives = [];
    private readonly Dictionary<string, Drive?> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folders asked for that came from the index as they were / were looked at in part / were walked completely.</summary>
    public int Kept, Refreshed, Walked;

    private FileIndex(string? cacheDir)
    {
        // started through Mod Organizer, Windows shows this process the mods' files in the game's own folder, which the journal
        // knows nothing of: such a list must not reach a command started without it, nor the other way round
        if (cacheDir == null || !OperatingSystem.IsWindows() || Win.InModOrganizer()) return;
        _path = Path.Combine(cacheDir, FileName);
        try
        {
            if (!File.Exists(_path)) return;
            _file = File.ReadAllBytes(_path);
            Load();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            _drives.Clear(); // a damaged index is made again by walking
        }
    }

    /// <summary>The files of these folders as they are now; null for a folder that does not exist. cacheDir is the
    /// workspace's cache folder; null keeps nothing and walks through everything.</summary>
    public static FolderFiles?[] List(string? cacheDir, IReadOnlyList<string> dirs, Action? tick = null) => List(cacheDir, dirs, tick, out _);

    /// <summary>The next command walks through every folder: for a change Windows' journal has no line about (another system
    /// wrote to the drive).</summary>
    public static void Forget(string cacheDir)
    {
        for (var attempt = 0; ; attempt++) // another command may be reading it
            try { File.Delete(Path.Combine(cacheDir, FileName)); return; }
            catch (DirectoryNotFoundException) { return; } // the cache folder is safe to delete
            catch (Exception e) when (attempt < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }

    internal static FolderFiles?[] List(string? cacheDir, IReadOnlyList<string> dirs, Action? tick, out FileIndex index, bool save = false)
    {
        index = new FileIndex(cacheDir);
        return index.List(dirs, tick, save);
    }

    private FolderFiles?[] List(IReadOnlyList<string> dirs, Action? tick, bool save)
    {
        var result = new FolderFiles?[dirs.Count];
        var at = _path == null ? new (Drive? Drive, ulong Id, bool Exists)[dirs.Count] : Find(dirs);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) };
        Parallel.For(0, dirs.Count, parallel, i =>
        {
            var (drive, id, exists) = at[i];
            if (drive != null) result[i] = Get(drive, id, dirs[i], parallel);
            else if (exists || Directory.Exists(dirs[i]))
            {
                Interlocked.Increment(ref Walked);
                result[i] = FolderFiles.Walk(dirs[i]);
            }
            tick?.Invoke();
        });
        if (_path != null) Save(save);
        return result;
    }

    /// <summary>Which drive and which folder id each path is right now. A path without a drive is walked.</summary>
    private (Drive? Drive, ulong Id, bool Exists)[] Find(IReadOnlyList<string> dirs)
    {
        var found = new (Drive? Drive, ulong Id, bool Exists)[dirs.Count];
        foreach (var group in Enumerable.Range(0, dirs.Count).GroupBy(i => Path.GetDirectoryName(dirs[i]) ?? "", StringComparer.OrdinalIgnoreCase))
        {
            // the mods folder is read once for all the mods in it
            var names = new Dictionary<string, (ulong Id, bool Plain)>(StringComparer.OrdinalIgnoreCase);
            Drive? drive = null;
            if (group.Key.Length > 0 && group.Skip(8).Any() && Locate(group.Key) is { Drive: { } d } parent)
            {
                var l = new Listing { Id = parent.Id };
                if (ReadFolder(Win.Long(Path.GetFullPath(group.Key)), true, l, null, null, 0, out var links) == Read.Fine || links)
                {
                    drive = d;
                    foreach (var (name, id) in l.Subs)
                        names[name] = (id, id != 0 && !names.ContainsKey(name)); // two names that differ only in case: asked one by one
                }
            }
            foreach (var i in group)
                found[i] = drive != null && names.TryGetValue(Path.GetFileName(dirs[i]), out var n) && n.Plain ? (drive, n.Id, true) : Locate(dirs[i]);
        }
        return found;
    }

    private (Drive? Drive, ulong Id, bool Exists) Locate(string dir)
    {
        using var h = Win.CreateFileW(Win.Long(Path.GetFullPath(dir)), Win.ReadAttributes, Win.ShareAll, 0, Win.OpenExisting, Win.BackupSemantics, 0);
        if (h.IsInvalid || Win.Facts(h) is not { } facts) return (null, 0, false);
        if ((facts.Attributes & 0x10) == 0) return (null, 0, false); // a file has this name
        return Win.NtfsVolume(h) is { } v ? (Journal(v.Volume, v.Serial), facts.Id, true) : (null, 0, true);
    }

    /// <summary>The drive with everything its journal says since the index was written; null when it has no journal.</summary>
    private Drive? Journal(string volume, uint serial)
    {
        if (_seen.TryGetValue(volume, out var known)) return known;
        using var journal = ChangeJournal.Open(volume);
        // a drive on a cable may come back from another PC or from Linux, which leaves no line in the journal
        if (journal == null || Win.Bus(volume) is 4 or 7 or 12 or 13) return _seen[volume] = null; // FireWire, USB, SD and MMC cards
        var boot = Win.Boot();
        var drive = _drives.Find(d => d.Volume == volume && d.Serial == serial && d.Journal == journal.Id && d.Boot == boot && boot != 0 && d.Admin == Environment.IsPrivilegedProcess && d.User == User);
        if (drive != null)
        {
            var now = new Changes { Open = [.. drive.Open] };
            ChangeJournal.Line first = default;
            var last = false;
            var whole = journal.Read(drive.Anchor.At, l =>
            {
                if (first.File == 0) first = l;
                last |= l == drive.Last;
                now.Add(l, journal.Next - Margin);
            });
            // the very line the index was written after must still be there, unchanged: only then nothing is missing. The newest
            // one too: a drive that was pulled out or lost its power goes back a few seconds, its files and its journal both
            if (whole && first == drive.Anchor && last && now.Open.Count <= MostOpen)
            {
                (drive.Now, drive.Usable, drive.All) = (now, true, new(() => Everything(volume, drive.Journal)));
                return _seen[volume] = drive;
            }
        }
        _drives.RemoveAll(d => d.Volume == volume);
        drive = new Drive { Volume = volume, Serial = serial, Journal = journal.Id, Boot = boot, Admin = Environment.IsPrivilegedProcess, User = User };
        // from the journal's beginning: who still has a changed file open?
        for (var attempt = 0; attempt < 3 && !drive.Usable && boot != 0; attempt++) // its first lines may go while it is read
        {
            using var whole = ChangeJournal.Open(volume);
            if (whole == null || whole.Id != drive.Journal) break;
            drive.Now = new Changes();
            drive.Usable = whole.Read(whole.First, l => drive.Now.Add(l, whole.Next - Margin)) && drive.Now.Anchor.File != 0 && drive.Now.Open.Count <= MostOpen;
        }
        if (drive.Usable)
        {
            drive.All = new(() => drive.Now);
            _drives.Add(drive);
        }
        return _seen[volume] = drive.Usable ? drive : null;
    }

    private static Changes? Everything(string volume, ulong id)
    {
        for (var attempt = 0; attempt < 3; attempt++) // its first lines may go while it is read
        {
            using var journal = ChangeJournal.Open(volume);
            if (journal == null || journal.Id != id) return null;
            var all = new Changes();
            if (journal.Read(journal.First, l => all.Add(l, 0))) return all;
        }
        return null;
    }

    private FolderFiles? Get(Drive drive, ulong id, string dir, ParallelOptions parallel)
    {
        FolderFiles? old = null;
        if (drive.Stored.TryGetValue(id, out var at) && at.Length > 0) old = Decode(_file.AsSpan(at.At, at.Length));
        var odd = false;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (old != null && !Different(old, drive.Now))
            {
                Interlocked.Increment(ref Kept);
                old.Root = dir;
                drive.Read[id] = old;
                return old;
            }
            var (made, why) = Make(drive, id, Win.Long(Path.GetFullPath(dir)), old, parallel);
            if (made != null)
            {
                Interlocked.Increment(ref (old != null ? ref Refreshed : ref Walked));
                made.Root = dir;
                drive.Read[id] = made;
                return made;
            }
            odd = why == Read.Odd;
            if (odd) break;
            old = null; // something moved while it was read: once more from the start
        }
        drive.Read[id] = null;
        if (!odd) drive.Stored.TryRemove(id, out _);
        else drive.Stored[id] = (0, 0);
        Interlocked.Increment(ref Walked);
        return Directory.Exists(dir) ? FolderFiles.Walk(dir) : null;
    }

    private static bool Different(FolderFiles f, Changes now)
    {
        foreach (var id in f.FolderIds) if (now.Folders.Contains(id)) return true;
        foreach (var id in f.FileIds) if (now.Touched(id)) return true;
        return false;
    }

    /// <summary>A folder's list, level by level: folders without a change are taken from the old list, the others are read.</summary>
    private static (FolderFiles? Made, Read Why) Make(Drive drive, ulong id, string root, FolderFiles? old, ParallelOptions parallel)
    {
        var now = drive.Now;
        var where = new Dictionary<ulong, int>();
        var childAt = new int[old?.Folders.Length ?? 0];
        for (int f = 0, next = 1; f < childAt.Length; f++)
        {
            where[old!.FolderIds[f]] = f;
            childAt[f] = next;
            next += old.Subs[f];
        }
        var all = new List<Listing>();
        var level = new List<Listing> { new() { Id = id } };
        var worst = Read.Fine;
        while (level.Count > 0)
        {
            void One(int i)
            {
                var l = level[i];
                var from = old != null && where.TryGetValue(l.Id, out var known) ? known : -1;
                var path = l.Rel.Length == 0 ? root : root + "\\" + l.Rel;
                if (from >= 0 && !now.Folders.Contains(l.Id) && Take(l, old!, from, childAt[from], path, now)) return;
                Interlocked.Increment(ref drive.Listed);
                var how = ReadFolder(path, l.Rel.Length == 0, l, drive, old, from, out _);
                if (how != Read.Fine) lock (all) if (how > worst) worst = how;
            }
            if (level.Count < 32) for (var i = 0; i < level.Count && worst == Read.Fine; i++) One(i);
            else Parallel.For(0, level.Count, parallel, (i, s) => { if (worst != Read.Fine) s.Stop(); else One(i); });
            if (worst != Read.Fine) return (null, worst);
            all.AddRange(level);
            var next = new List<Listing>();
            foreach (var l in level)
                foreach (var (name, sub) in l.Subs)
                    next.Add(new Listing { Id = sub, Rel = l.Rel.Length == 0 ? name : l.Rel + "\\" + name });
            level = next;
        }
        return (Join(all, old), Read.Fine);
    }

    /// <summary>A folder without a change in its list, from the old list. Files that were written to are asked for their size
    /// and time again; false when one of them is no longer the same file (the folder is read then).</summary>
    private static bool Take(Listing l, FolderFiles old, int f, int child, string path, Changes now)
    {
        var (first, end) = (old.First[f], old.First[f + 1]);
        var changed = false;
        for (var i = first; i < end && !changed; i++) changed = now.Touched(old.FileIds[i]);
        l.From = f;
        for (var s = 0; s < old.Subs[f]; s++)
        {
            var rel = old.Folders[child + s];
            l.Subs.Add((rel[(rel.LastIndexOf('\\') + 1)..], old.FolderIds[child + s]));
        }
        if (!changed) return true;
        l.Sizes = old.Sizes[first..end];
        l.Times = old.Times[first..end];
        for (var i = first; i < end; i++)
        {
            if (!now.Touched(old.FileIds[i])) continue;
            if (Ask(path + "\\" + old.Name(i), old.FileIds[i]) is not { } facts)
            {
                (l.From, l.Sizes, l.Times) = (-1, [], []);
                l.Subs.Clear();
                return false;
            }
            (l.Sizes[i - first], l.Times[i - first]) = facts;
            if (!now.Open.Contains(old.FileIds[i])) Interlocked.Increment(ref now.Asked);
        }
        return true;
    }

    /// <summary>A file's size and time from the file itself; null when it cannot be asked or is another file by now.</summary>
    private static (long Size, long Time)? Ask(string path, ulong id)
    {
        using var h = Win.CreateFileW(path, Win.ReadAttributes, Win.ShareAll, 0, Win.OpenExisting, Win.BackupSemantics | Win.OpenLink, 0);
        return !h.IsInvalid && Win.Facts(h) is { } facts && facts.Id == id ? (facts.Size, facts.Time) : null;
    }

    [ThreadStatic] private static byte[]? _buffer;
    private static readonly UTF8Encoding Strict = new(false, true);

    /// <summary>Reads one folder from the drive. The list Windows keeps in a folder can show an old size for a file that is
    /// open or has a second name (hard link), so those are asked themselves. links: a link is in the folder, or a name that
    /// .NET reads differently; the folders are still listed, with id 0 for the links.</summary>
    private static Read ReadFolder(string path, bool root, Listing l, Drive? drive, FolderFiles? old, int from, out bool links)
    {
        links = false;
        var now = drive?.Now;
        l.Subs.Clear();
        using var h = Win.CreateFileW(path, Win.ListFolder | Win.Synchronize, Win.ShareAll, 0, Win.OpenExisting, Win.BackupSemantics | (root ? 0 : Win.OpenLink), 0);
        if (h.IsInvalid) return Marshal.GetLastPInvokeError() is Win.FileNotFound or Win.PathNotFound ? Read.Gone : Read.Odd;
        var b = _buffer ??= new byte[1 << 16];
        var (text, ends, sizes, times, ids) = (new List<byte>(), new List<int>(), new List<long>(), new List<long>(), new List<ulong>());
        Dictionary<ulong, int>? before = null;
        var self = false;
        Span<byte> utf8 = stackalloc byte[1024];
        while (Win.GetFileInformationByHandleEx(h, 10, b, b.Length)) // FileIdBothDirectoryInfo: names, sizes, times and ids
        {
            for (var p = 0; ;)
            {
                var e = b.AsSpan(p);
                var attributes = BinaryPrimitives.ReadUInt32LittleEndian(e[56..]);
                var name = MemoryMarshal.Cast<byte, char>(e.Slice(104, BinaryPrimitives.ReadInt32LittleEndian(e[60..])));
                var id = BinaryPrimitives.ReadUInt64LittleEndian(e[96..]);
                if (name is ".")
                {
                    if (id != l.Id || (!root && (attributes & 0x400) != 0)) return Read.Gone; // another folder has this name by now
                    self = true;
                }
                else if (name is not "..")
                {
                    var folder = (attributes & 0x10) != 0;
                    var link = (attributes & 0x400) != 0;
                    if (link || (folder && name[^1] is '.' or ' ')) links = true;
                    var n = 0;
                    try { n = Strict.GetBytes(name, utf8); }
                    catch (EncoderFallbackException) { links = true; } // a name UTF-8 cannot hold
                    if (folder) l.Subs.Add((name.ToString(), link ? 0 : id));
                    else if (now != null)
                    {
                        text.AddRange(utf8[..n]);
                        ends.Add(text.Count);
                        sizes.Add(BinaryPrimitives.ReadInt64LittleEndian(e[40..]));
                        times.Add(BinaryPrimitives.ReadInt64LittleEndian(e[24..]));
                        ids.Add(id);
                    }
                }
                var step = BinaryPrimitives.ReadInt32LittleEndian(e);
                if (step == 0) break;
                p += step;
            }
        }
        if (Marshal.GetLastPInvokeError() != Win.NoMoreFiles || !self || links) return Read.Odd;
        if (now == null) return Read.Fine;
        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            var touched = now.Touched(id);
            if (from >= 0)
            {
                if (before == null)
                {
                    before = [];
                    for (var k = old!.First[from]; k < old.First[from + 1]; k++) before[old.FileIds[k]] = k;
                }
                if (!touched && before.TryGetValue(id, out var k0))
                {
                    (sizes[i], times[i]) = (old!.Sizes[k0], old.Times[k0]);
                    continue;
                }
            }
            // seen for the first time and quiet since: it may have been changed before that through a second name, which this
            // folder's list does not show
            if (!touched && drive!.All.Value is { } all && !all.Files.Contains(id)) continue;
            if (!now.Open.Contains(id)) Interlocked.Increment(ref now.Asked);
            var at = i == 0 ? 0 : ends[i - 1];
            if (Ask(path + "\\" + Encoding.UTF8.GetString(CollectionsMarshal.AsSpan(text)[at..ends[i]]), id) is { } facts) (sizes[i], times[i]) = facts;
        }
        (l.Text, l.TextEnd, l.Sizes, l.Times, l.Files) = ([.. text], [.. ends], [.. sizes], [.. times], [.. ids]);
        return Read.Fine;
    }

    private static FolderFiles Join(List<Listing> all, FolderFiles? old)
    {
        int files = 0, text = 0;
        foreach (var l in all)
            if (l.From < 0) { files += l.Files.Length; text += l.Text.Length; }
            else
            {
                files += old!.First[l.From + 1] - old.First[l.From];
                text += old.TextAt[old.First[l.From + 1]] - old.TextAt[old.First[l.From]];
            }
        var f = new FolderFiles
        {
            Folders = new string[all.Count], First = new int[all.Count + 1], FolderIds = new ulong[all.Count], Subs = new int[all.Count],
            Text = new byte[text], TextAt = new int[files + 1], Sizes = new long[files], Times = new long[files], FileIds = new ulong[files],
        };
        int n = 0, t = 0;
        for (var k = 0; k < all.Count; k++)
        {
            var l = all[k];
            (f.Folders[k], f.First[k], f.FolderIds[k], f.Subs[k]) = (l.Rel, n, l.Id, l.Subs.Count);
            if (l.From < 0)
            {
                l.Text.CopyTo(f.Text, t);
                l.Files.CopyTo(f.FileIds, n);
                l.Sizes.CopyTo(f.Sizes, n);
                l.Times.CopyTo(f.Times, n);
                foreach (var end in l.TextEnd) f.TextAt[++n] = t + end;
                t += l.Text.Length;
                continue;
            }
            var (a, b) = (old!.First[l.From], old.First[l.From + 1]);
            var (ta, tb) = (old.TextAt[a], old.TextAt[b]);
            old.Text.AsSpan(ta, tb - ta).CopyTo(f.Text.AsSpan(t));
            old.FileIds.AsSpan(a, b - a).CopyTo(f.FileIds.AsSpan(n));
            (l.Sizes.Length > 0 ? l.Sizes : old.Sizes.AsSpan(a, b - a)).CopyTo(f.Sizes.AsSpan(n));
            (l.Times.Length > 0 ? l.Times : old.Times.AsSpan(a, b - a)).CopyTo(f.Times.AsSpan(n));
            for (var i = a; i < b; i++) f.TextAt[++n] = t + old.TextAt[i + 1] - ta;
            t += tb - ta;
        }
        f.First[all.Count] = n;
        return f;
    }

    // ---- the file: head (magic, version, length, checksum), then drive after drive ----

    private const int Head = 4 + 4 + 8 + 32;

    private void Load()
    {
        var b = _file.AsSpan();
        if (b.Length < Head || BinaryPrimitives.ReadUInt32LittleEndian(b) != Magic || BinaryPrimitives.ReadInt32LittleEndian(b[4..]) != FormatVersion
            || BinaryPrimitives.ReadInt64LittleEndian(b[8..]) != b.Length || !SHA256.HashData(b[Head..]).AsSpan().SequenceEqual(b[16..Head]))
            throw new InvalidDataException("not a whole index");
        using var r = new BinaryReader(new MemoryStream(_file, Head, _file.Length - Head), Encoding.UTF8);
        for (var drives = r.ReadInt32(); drives > 0; drives--)
        {
            var d = new Drive
            {
                Volume = r.ReadString(), Serial = r.ReadUInt32(), Boot = r.ReadUInt32(), Admin = r.ReadBoolean(), Journal = r.ReadUInt64(),
                Anchor = ReadLine(r), Last = ReadLine(r), User = r.ReadString(),
            };
            for (var open = r.ReadInt32(); open > 0; open--) d.Open.Add(r.ReadUInt64());
            for (var folders = r.ReadInt32(); folders > 0; folders--)
            {
                var (id, length) = (r.ReadUInt64(), r.ReadInt32());
                d.Stored[id] = (Head + (int)r.BaseStream.Position, length);
                r.BaseStream.Seek(length, SeekOrigin.Current);
            }
            _drives.Add(d);
        }
    }

    private static ChangeJournal.Line ReadLine(BinaryReader r) => new(r.ReadInt64(), r.ReadUInt64(), r.ReadUInt64(), r.ReadInt64(), r.ReadUInt32(), r.ReadBoolean());

    /// <summary>The newest line the journal has now: what the walk saw came before it.</summary>
    private static ChangeJournal.Line Newest(Drive d)
    {
        var last = d.Now.Last;
        using var journal = ChangeJournal.Open(d.Volume);
        return journal?.Id == d.Journal && journal.Read(last.At, l => last = l) ? last : d.Now.Last;
    }

    /// <summary>Whether the file is still the one this command began with: another one may have forgotten or renewed it since.</summary>
    private bool Unchanged()
    {
        if (!File.Exists(_path)) return _file.Length == 0;
        using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var head = new byte[Head];
        return head.AsSpan(0, fs.ReadAtLeast(head, Head, false)).SequenceEqual(_file.AsSpan(0, Math.Min(Head, _file.Length)));
    }

    /// <summary>Written when it saves the next command real work: new folders, many changed ones, or a long piece of journal
    /// to read. Until then the next command reads the same piece of the journal again. Concurrent concord processes may
    /// write at once: each writes a whole index of its own, the first one stays.</summary>
    private void Save(bool always)
    {
        if (!_drives.Any(d => d.Usable && (always || d.Listed > ManyFolders || d.Now.Asked > ManyAsked || d.Now.Anchor.At - d.Anchor.At > FarBack || d.Read.Any(x => x.Value != null && !(d.Stored.TryGetValue(x.Key, out var at) && at.Length > 0))))) return;
        var tmp = _path + "." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            foreach (var left in new DirectoryInfo(Path.GetDirectoryName(_path)!).EnumerateFiles(FileName + ".*.tmp")) // of commands that were stopped
                if (left.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)) left.Delete();
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 20))
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                fs.Write(new byte[Head]);
                var part = new MemoryStream();
                var w = new BinaryWriter(part, Encoding.UTF8);
                void Flush()
                {
                    var bytes = part.GetBuffer().AsSpan(0, (int)part.Length);
                    sha.AppendData(bytes);
                    fs.Write(bytes);
                    part.SetLength(0);
                }
                w.Write(_drives.Count);
                foreach (var d in _drives)
                {
                    // a drive this command did not use keeps its old line and folders
                    var (anchor, last, open) = d.Usable ? (d.Now.Anchor, Newest(d), d.Now.Open) : (d.Anchor, d.Last, d.Open);
                    w.Write(d.Volume); w.Write(d.Serial); w.Write(d.Boot); w.Write(d.Admin); w.Write(d.Journal);
                    foreach (var l in new[] { anchor, last }) { w.Write(l.At); w.Write(l.File); w.Write(l.Folder); w.Write(l.Time); w.Write(l.What); w.Write(l.IsFolder); }
                    w.Write(d.User); w.Write(open.Count);
                    foreach (var id in open) w.Write(id);
                    var keep = new List<(ulong Id, FolderFiles? Files, (int At, int Length) Old)>();
                    foreach (var (id, files) in d.Read) if (files != null) keep.Add((id, files, default));
                    foreach (var (id, at) in d.Stored)
                        if (!(d.Read.TryGetValue(id, out var read) && read != null)
                            && (at.Length == 0 || !d.Usable || !Different(Decode(_file.AsSpan(at.At, at.Length)), d.Now))) keep.Add((id, null, at));
                    w.Write(keep.Count);
                    foreach (var (id, files, at) in keep)
                    {
                        w.Write(id);
                        if (files != null) Encode(w, files);
                        else { w.Write(at.Length); w.Write(_file, at.At, at.Length); }
                        if (part.Length > 1 << 20) Flush();
                    }
                }
                Flush();
                var head = new byte[Head];
                BinaryPrimitives.WriteUInt32LittleEndian(head, Magic);
                BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(4), FormatVersion);
                BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(8), fs.Length);
                sha.GetHashAndReset().CopyTo(head, 16);
                fs.Position = 0;
                fs.Write(head);
            }
            if (Unchanged()) File.Move(tmp, _path!, true);
            else File.Delete(tmp);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } // the next command walks again
        }
    }

    private static void Encode(BinaryWriter w, FolderFiles f)
    {
        var folders = Encoding.UTF8.GetBytes(string.Join('\n', f.Folders)); // '\n' is in no Windows name
        w.Write(12 + folders.Length + f.Text.Length + 16 * f.Folders.Length + 28 * f.Count);
        w.Write(f.Folders.Length); w.Write(f.Count); w.Write(folders.Length);
        w.Write(MemoryMarshal.AsBytes(f.FolderIds.AsSpan()));
        w.Write(MemoryMarshal.AsBytes(f.Subs.AsSpan()));
        w.Write(MemoryMarshal.AsBytes(f.First.AsSpan(1)));
        w.Write(MemoryMarshal.AsBytes(f.FileIds.AsSpan()));
        w.Write(MemoryMarshal.AsBytes(f.Sizes.AsSpan()));
        w.Write(MemoryMarshal.AsBytes(f.Times.AsSpan()));
        w.Write(MemoryMarshal.AsBytes(f.TextAt.AsSpan(1)));
        w.Write(folders);
        w.Write(f.Text);
    }

    private static FolderFiles Decode(ReadOnlySpan<byte> b)
    {
        var (folders, files, names) = (BinaryPrimitives.ReadInt32LittleEndian(b), BinaryPrimitives.ReadInt32LittleEndian(b[4..]), BinaryPrimitives.ReadInt32LittleEndian(b[8..]));
        var p = 12;
        T[] Next<T>(ReadOnlySpan<byte> all, int n, int skip = 0) where T : unmanaged
        {
            var a = new T[n + skip];
            var bytes = MemoryMarshal.AsBytes(a.AsSpan(skip));
            all.Slice(p, bytes.Length).CopyTo(bytes);
            p += bytes.Length;
            return a;
        }
        return new FolderFiles
        {
            FolderIds = Next<ulong>(b, folders), Subs = Next<int>(b, folders), First = Next<int>(b, folders, 1),
            FileIds = Next<ulong>(b, files), Sizes = Next<long>(b, files), Times = Next<long>(b, files), TextAt = Next<int>(b, files, 1),
            Folders = Encoding.UTF8.GetString(Next<byte>(b, names)).Split('\n'),
            Text = Next<byte>(b, b.Length - p),
        };
    }
}
