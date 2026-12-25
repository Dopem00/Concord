using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Core.Setup;

/// <summary>`concord tools install ARCHIVE [--name NAME]` (M28, DESIGN 11.5): a dropped zip / 7z / rar of a standalone tool
/// unpacked into Concord's tools folder (tools\&lt;Label&gt;\). Only unpacks, never runs an unpacked file - except the one
/// test start after the move (the same start Concord does for any check). The archive is not checked against a known hash
/// before that start (only --fingerprint asks Nexus what its MD5 is); the answers say so (C28). The archive is listed and checked before anything
/// is written: the expected program must be inside, every entry must land inside tools\&lt;Label&gt;\ (no absolute path,
/// drive, "..", stream name, device name, link entry), no password, no unpacked size far beyond the archive. It unpacks
/// into tools\.incoming\&lt;name&gt;-&lt;stamp&gt;\ (same volume) and moves in with one rename; an update moves the old copy
/// aside first and sends it to the Recycle Bin only after the new one answered its start, else puts it back. Windows'
/// downloaded-from-the-internet mark (the archive's Zone.Identifier stream) is copied onto every unpacked file.
/// Zip through System.IO.Compression, 7z and rar through SharpCompress. A folder that is unpacked already
/// (`concord tools install FOLDER`, tooldrop_1224) goes the same way: listed, checked, copied, started, put back when it
/// does not start; the folder it came from is only read.</summary>
public static class ToolInstall
{
    public const string Format = "concord-tools-install/1";

    /// <summary>The states (DESIGN 11.5) and the exit code each ends with. check / nonet / update are what a listing
    /// (--dry-run) finds when the archive may be installed; done is the end of an install.</summary>
    public static readonly Dictionary<string, int> ExitCodes = new()
    {
        ["check"] = 0, ["nonet"] = 0, ["done"] = 0, ["update"] = 0,
        ["busy"] = 3, ["wrong"] = 10, ["other"] = 11, ["unsafe"] = 12, ["rollback"] = 13, ["needs-update"] = 14, ["unreadable"] = 15,
        ["failed"] = 16, ["offline"] = 17,
    };

    /// <summary>Tests make a step fail: called with the step's name (unpack, move-in, remember, rollback, old-back, recover-move,
    /// busy-back, new-delete) just before it changes the tools folder.</summary>
    public static Action<string>? FailAt { get; set; }

    /// <summary>One install (or clean-up) at a time in the tools folder (Grok p332 note 2): tools\.install.lock, held open
    /// while it runs and gone when it ends.</summary>
    public static string LockFile => Path.Combine(ToolFinder.ToolsDir, ".install.lock");

    internal static FileStream? TakeLock()
    {
        Directory.CreateDirectory(ToolFinder.ToolsDir);
        try { return new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Bomb guards: more unpacked than this, more entries, or (above 256 MB) more than MaxRatio times the archive.</summary>
    public static long MaxUnpacked { get; set; } = 4L << 30;
    public static int MaxEntries { get; set; } = 50_000;
    public const double MaxRatio = 200;

    /// <summary>The most a folder may hold to be copied in (the window's ToolDrop.CopyMaxFiles / CopyMaxBytes): more is no
    /// helper program's own folder.</summary>
    public const int FolderMaxFiles = 4000;
    public const long FolderMaxBytes = 1L << 30;

    /// <summary>Tests replace the test start (tool, program file) -> answered?, line.</summary>
    public static Func<ToolFinder.Tool, string, (bool Ok, string Line)>? ProbeOverride { get; set; }

    /// <summary>How a folder goes to the Recycle Bin (tests record instead of filling the real one).</summary>
    public static Action<string> Recycle { get; set; } = Util.RecycleBin.Send;

    /// <summary>Why a folder cannot go to the Recycle Bin, null when it can (tests stand in for a drive without one).</summary>
    public static Func<string, string?> NoBin { get; set; } = Util.RecycleBin.WhyNone;

    /// <summary>No Recycle Bin for a folder (a USB stick, a network share, the bin turned off): it stays beside the tool's
    /// folder as tools\&lt;Label&gt;.kept-&lt;time&gt;, never deleted for good. Returns where.</summary>
    private static string KeepBeside(ToolFinder.Tool tool, string dir)
    {
        var kept = Path.Combine(ToolFinder.ToolsDir, tool.Label + ToolFinder.KeptMark + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        for (var n = 2; Directory.Exists(kept); n++) kept = $"{(n == 2 ? kept : kept[..kept.LastIndexOf('-')])}-{n}";
        Util.SafeMove.Folder(dir, kept);
        return kept;
    }

    /// <summary>Where the old folder goes after an update, said before it happens.</summary>
    private static string OldGoesWords(Result r) => r.Destination != null && NoBin(r.Destination) != null
        ? $"then the whole old folder stays beside it as tools\\{r.Label}{ToolFinder.KeptMark}<time> (there is no Recycle Bin for it)"
        : "then the whole old folder goes to the Recycle Bin";

    /// <summary>Tests replace houseCARL's Nexus identify (md5 -> its text answer).</summary>
    public static Func<string, string>? IdentifyOverride { get; set; }

    public sealed class Holds
    {
        public int Plugins { get; set; }
        public int SkseDlls { get; set; }
        public int Meshes { get; set; }
        public int Textures { get; set; }
        public int Scripts { get; set; }
        public List<string> Programs { get; set; } = [];
    }

    public sealed class ArchiveInfo
    {
        public string Path { get; set; } = "";
        public long Bytes { get; set; }
        public string Type { get; set; } = "";
        public int Files { get; set; }
        public long UnpackedBytes { get; set; }
        public string? Md5 { get; set; }
        /// <summary>The archive carries Windows' downloaded-from-the-internet mark (Zone.Identifier), copied onto each file.</summary>
        public bool ZoneMark { get; set; }
        public string? Zone { get; set; }
    }

    public sealed class Problem
    {
        public string Entry { get; set; } = "";
        public string Why { get; set; } = "";
        /// <summary>escape | link | bomb (dangerous) or name | password | twice | big (only nothing Concord unpacks by itself).</summary>
        public string Kind { get; set; } = "";
    }

    public sealed class Fingerprint
    {
        /// <summary>matched | no-match | skipped (not asked) | offline (CONCORD_OFFLINE / --offline) | failed</summary>
        public string State { get; set; } = "skipped";
        public string? ModName { get; set; }
        public int? ModId { get; set; }
        public string? File { get; set; }
        public string? Version { get; set; }
        public string? Category { get; set; }
        public string? Page { get; set; }
        /// <summary>The matched mod is this tool's own Nexus page (Tool.Page).</summary>
        public bool? ToolsOwnPage { get; set; }
        public string? Line { get; set; }
    }

    public sealed class Start
    {
        public bool Ok { get; set; }
        public string Line { get; set; } = "";
    }

    /// <summary>The answer of a listing or an install (also the --json output).</summary>
    public sealed class Result
    {
        public string Format { get; set; } = ToolInstall.Format;
        public string State { get; set; } = "";
        public bool DryRun { get; set; }
        public string Message { get; set; } = "";
        /// <summary>The tool asked for (--name), else the one found.</summary>
        public string? Name { get; set; }
        public string? Label { get; set; }
        public string? Expected { get; set; }
        public string? Page { get; set; }
        /// <summary>With state other: the known tool the archive holds instead.</summary>
        public string? FoundTool { get; set; }
        public string? FoundLabel { get; set; }
        /// <summary>That tool's program file in the archive.</summary>
        public string? FoundProgram { get; set; }
        public ArchiveInfo Archive { get; set; } = new();
        /// <summary>The program's entry in the archive, and the top folder taken off when it would sit too deep.</summary>
        public string? Program { get; set; }
        public string? Strip { get; set; }
        public string? Destination { get; set; }
        public string? ProgramAfter { get; set; }
        /// <summary>tools\&lt;Label&gt;\ already there (an update): its program file, when it has one.</summary>
        public string? Installed { get; set; }
        public bool InstalledExists { get; set; }
        /// <summary>The program lies loose in tools\ (not in its own folder): the 11.4 tip.</summary>
        public string? Loose { get; set; }
        public Holds Holds { get; set; } = new();
        public bool LooksLikeMod { get; set; }
        public List<Problem> Unsafe { get; set; } = [];
        public Fingerprint Fingerprint { get; set; } = new();
        public Start? Start { get; set; }
        /// <summary>Update: the files in tools\&lt;Label&gt;\ now that the archive does not hold (a setting, a log or a
        /// file the user put there): they go to the Recycle Bin with the old copy (C28). The first 20; OldOnlyCount: all.</summary>
        public List<string> OldOnly { get; set; } = [];
        public int OldOnlyCount { get; set; }
        /// <summary>Update: where the old copy was kept during the start (or stays, on a drive with no Recycle Bin), and
        /// whether it went to the Recycle Bin.</summary>
        public string? OldKept { get; set; }
        public bool OldRecycled { get; set; }
        public string? Remembered { get; set; }
        /// <summary>tools get: what is downloaded, from where, to where.</summary>
        public ToolGet.Offer? Get { get; set; }
        public List<string> Notes { get; set; } = [];
        public int ExitCode => ExitCodes.GetValueOrDefault(State, 1);
    }

    private sealed record Entry(string Key, long Size, long Packed, bool Dir, bool Encrypted, bool Link, Func<Stream> Open, string? Source = null);

    private sealed class Opened(string type, List<Entry> entries, IDisposable owner) : IDisposable
    {
        public string Type { get; } = type;
        public List<Entry> Entries { get; } = entries;
        public void Dispose() => owner.Dispose();
    }

    /// <summary>A folder's files as entries. Links are listed (and so refused), never followed; one file too many ends the
    /// walk, so a big folder is not read whole.</summary>
    private static Opened OpenFolder(string root)
    {
        var list = new List<Entry>();
        var left = new Stack<DirectoryInfo>([new DirectoryInfo(root)]);
        int files = 0;
        long bytes = 0;
        while (left.Count > 0 && files <= FolderMaxFiles && bytes <= FolderMaxBytes)
            foreach (var i in left.Pop().EnumerateFileSystemInfos())
            {
                var key = Path.GetRelativePath(root, i.FullName).Replace('\\', '/');
                var link = i.LinkTarget != null;
                if (i is DirectoryInfo d)
                {
                    list.Add(new Entry(key + "/", 0, 0, true, false, link, () => Stream.Null));
                    if (!link) left.Push(d);
                    continue;
                }
                var f = (FileInfo)i;
                list.Add(new Entry(key, f.Length, f.Length, false, false, link, f.OpenRead, f.FullName));
                bytes += f.Length;
                if (++files > FolderMaxFiles || bytes > FolderMaxBytes) break;
            }
        return new Opened("folder", list, Stream.Null);
    }

    /// <summary>A folder in, around or the same as Concord's tools folder: a copy of it would run into itself.</summary>
    private static bool TouchesTools(string folder)
    {
        var a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + "\\";
        var b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ToolFinder.ToolsDir)) + "\\";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    private static Opened Open(string path)
    {
        if (Directory.Exists(path)) return OpenFolder(path);
        var head = new byte[4];
        using (var f = File.OpenRead(path)) _ = f.Read(head, 0, 4);
        if (head[0] == (byte)'P' && head[1] == (byte)'K')
        {
            var z = ZipFile.OpenRead(path);
            // Unix mode in the high half of the external attributes: 0xA000 = a symbolic link
            var list = z.Entries.Select(e => new Entry(e.FullName, e.Length, e.CompressedLength, e.FullName.EndsWith('/') || e.FullName.EndsWith('\\'),
                e.IsEncrypted, ((e.ExternalAttributes >> 16) & 0xF000) == 0xA000 || (e.ExternalAttributes & 0x400) != 0, e.Open)).ToList();
            return new Opened("zip", list, z);
        }
        var a = SharpCompress.Archives.ArchiveFactory.OpenArchive(path, new SharpCompress.Readers.ReaderOptions());
        var type = a.Type switch
        {
            SharpCompress.Common.ArchiveType.SevenZip => "7z",
            SharpCompress.Common.ArchiveType.Rar => "rar",
            var t => t.ToString().ToLowerInvariant(),
        };
        var entries = a.Entries.Select(e => new Entry(e.Key ?? "", e.Size, e.CompressedSize, e.IsDirectory, e.IsEncrypted || a.IsEncrypted,
            IsLink(e), e.OpenEntryStream)).ToList();
        return new Opened(type, entries, a);
    }

    /// <summary>A link entry, per format (SharpCompress 0.50.12 leaves LinkTarget null for zip, 7z and rar, Grok p324): a
    /// RAR5 redirection (symlink, junction, hard link), a Unix symlink mode in the high half of the attributes (7z, zip,
    /// RAR4 made on Unix), or the Windows reparse-point bit.</summary>
    private static bool IsLink(SharpCompress.Common.IEntry e) =>
        e is SharpCompress.Archives.Rar.RarArchiveEntry { IsRedir: true } || !string.IsNullOrEmpty(e.LinkTarget) ||
        e.Attrib is { } at && ((((uint)at >> 16) & 0xF000) == 0xA000 || (at & 0x400) != 0);

    private static readonly Regex Device = new(@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Why an entry name may not be unpacked (null = fine). The name is the archive's own, before any folder is
    /// taken off.</summary>
    public static string? UnsafeName(string key) => BadName(key)?.Why;

    private static Problem? BadName(string key)
    {
        Problem Escape(string why) => new() { Entry = key, Why = why, Kind = "escape" };
        Problem Odd(string why) => new() { Entry = key, Why = why, Kind = "name" };
        if (key.Length == 0) return Odd("an entry without a name");
        if (key.Contains('\0')) return Escape("a name with a zero byte");
        var k = key.Replace('\\', '/');
        if (k.StartsWith('/')) return Escape("an absolute path");
        if (k.Length >= 2 && k[1] == ':') return Escape("a drive letter");
        if (k.Contains(':')) return Escape("a ':' in the name (a hidden stream or a drive)");
        // the whole name first: a '..' further down is worse than an odd name before it
        if (k.Split('/').Contains("..")) return Escape("a '..' that climbs out of the folder");
        foreach (var part in k.TrimEnd('/').Split('/'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part.EndsWith('.') || part.EndsWith(' ')) return Odd("a name ending in a dot or space (Windows changes it)");
            if (Device.IsMatch(part)) return Odd($"a Windows device name ({part})");
            if (part.IndexOfAny(['<', '>', '"', '|', '?', '*']) >= 0 || part.Any(c => c < 32)) return Odd("characters Windows does not allow in a name");
        }
        return null;
    }

    private static string Norm(string key)
    {
        var k = key.Replace('\\', '/');
        while (k.StartsWith("./")) k = k[2..];
        return string.Join('/', k.Split('/').Where(p => p.Length > 0 && p != "."));
    }

    /// <summary>The folder for a tool inside Concord's tools folder: tools\&lt;Label&gt;.</summary>
    public static string FolderFor(ToolFinder.Tool tool) => Path.Combine(ToolFinder.ToolsDir, tool.Label);

    /// <summary>Lists and checks the archive; writes nothing. name: the tool asked for (null = whichever known tool it is).
    /// fingerprint: ask houseCARL's Nexus identify for the archive's MD5 (skipped when offline).</summary>
    public static Result Inspect(string archive, string? name, bool fingerprint = false, bool offline = false)
    {
        var path = Path.GetFullPath(archive.Trim().Trim('"'));
        var folder = Directory.Exists(path);
        if (!folder && !File.Exists(path)) throw new FileNotFoundException($"no file {path}", path);
        var nothing = folder ? "Nothing was copied" : "Nothing was unpacked";
        var r = new Result { DryRun = true };
        var wanted = name is { Length: > 0 } ? ToolFinder.Get(name) : null;
        if (wanted != null) (r.Name, r.Label, r.Expected, r.Page) = (wanted.Name, wanted.Label, wanted.Program, wanted.Page);
        r.Archive.Path = path;
        if (folder)
        {
            r.Archive.Type = "folder";
            if (TouchesTools(path))
            {
                r.State = "wrong";
                r.Message = $"{path} is Concord's own tools folder, or a folder in it or around it, so there is nothing to copy. {nothing}";
                return r;
            }
        }
        else r.Archive.Bytes = new FileInfo(path).Length;
        r.Archive.Zone = ReadZone(path);
        r.Archive.ZoneMark = r.Archive.Zone != null;
        Opened opened;
        try { opened = Open(path); }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            r.State = "unreadable";
            r.Message = folder ? $"Concord cannot read all of {path} ({e.Message.Split('\n')[0]}). {nothing}"
                : $"Concord cannot read {Path.GetFileName(path)} as a zip, 7z or rar archive ({e.Message.Split('\n')[0]}); get it again from the tool's own page";
            return r;
        }
        using (opened)
        {
            r.Archive.Type = opened.Type;
            var files = opened.Entries.Where(e => !e.Dir).ToList();
            r.Archive.Files = files.Count;
            // sizes a damaged or made-up list gives can add up past what a number holds
            foreach (var f in files) r.Archive.UnpackedBytes += Math.Min(Math.Max(0, f.Size), long.MaxValue - r.Archive.UnpackedBytes);
            var cut = false;
            if (folder)
            {
                r.Archive.Bytes = r.Archive.UnpackedBytes;
                cut = files.Count > FolderMaxFiles || r.Archive.Bytes > FolderMaxBytes;
                if (cut) r.Unsafe.Add(new Problem { Kind = "big", Entry = "(whole folder)", Why = $"more than {FolderMaxFiles:N0} files or {FolderMaxBytes >> 20:N0} MB, too much for a helper program. Use it where it is" });
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in opened.Entries)
            {
                if (BadName(e.Key) is { } bad) r.Unsafe.Add(bad);
                else if (e.Link) r.Unsafe.Add(new Problem { Kind = "link", Entry = e.Key, Why = "a link (symbolic link or reparse point) that can point anywhere" });
                else if (e.Encrypted) r.Unsafe.Add(new Problem { Kind = "password", Entry = e.Key, Why = "protected by a password" });
                else if (!e.Dir && !seen.Add(Norm(e.Key))) r.Unsafe.Add(new Problem { Kind = "twice", Entry = e.Key, Why = "in the archive twice (one would overwrite the other)" });
            }
            if (opened.Entries.Count > MaxEntries)
                r.Unsafe.Add(new Problem { Kind = "big", Entry = "(whole archive)", Why = $"{opened.Entries.Count:N0} entries, more than a tool ships ({MaxEntries:N0})" });
            var bomb = r.Archive.UnpackedBytes > 256L << 20 && r.Archive.UnpackedBytes > MaxRatio * Math.Max(1, r.Archive.Bytes);
            if (bomb || r.Archive.UnpackedBytes > MaxUnpacked)
                r.Unsafe.Add(new Problem { Kind = bomb ? "bomb" : "big", Entry = "(whole archive)", Why = $"it would unpack to {r.Archive.UnpackedBytes / (1 << 20):N0} MB from {r.Archive.Bytes / (1 << 20):N0} MB" });
            // a real danger is said whatever the archive is; what is only big or odd is a mod more often than a tool, so
            // that waits until Concord knows what it is
            r.Unsafe = [.. r.Unsafe.OrderBy(p => p.Kind is "escape" or "link" or "bomb" ? 0 : 1)];
            if (r.Unsafe.Count > 0 && r.Unsafe[0].Kind is "escape" or "link" or "bomb")
            {
                r.State = "unsafe";
                var first = r.Unsafe[0];
                r.Message = $"Concord will not {(folder ? "copy this folder" : "unpack this archive")}: {first.Entry}: {first.Why}{(r.Unsafe.Count > 1 ? $" (and {r.Unsafe.Count - 1} more)" : "")}. " +
                            (folder ? nothing : "Nothing was unpacked; get it again from the tool's own page");
                return r;
            }
            var keys = files.Select(e => Norm(e.Key)).ToList();
            Count(keys, r.Holds);
            r.LooksLikeMod = r.Holds.Plugins + r.Holds.SkseDlls + r.Holds.Meshes + r.Holds.Textures + r.Holds.Scripts > 0;
            // each known tool whose program is inside: the shallowest copy
            var found = ToolFinder.Known.Select(t => (Tool: t, Key: keys.Where(k => Path.GetFileName(k).Equals(t.Program, StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => k.Count(c => c == '/')).ThenBy(k => k, StringComparer.OrdinalIgnoreCase).FirstOrDefault()))
                .Where(x => x.Key != null).ToList();
            // a big folder was not listed to its end: a tool's program may sit in the rest
            if (cut)
                found.AddRange(ToolFinder.Known.Where(t => found.All(x => x.Tool != t))
                    .Select(t => (Tool: t, Key: ToolFinder.InFolder(path, t.Program) is { } p ? Norm(Path.GetRelativePath(path, p)) : null))
                    .Where(x => x.Key != null).ToList());
            var pick = wanted != null ? found.FirstOrDefault(x => x.Tool == wanted) : found.FirstOrDefault();
            if (pick.Tool == null)
            {
                r.Unsafe.Clear();
                if (wanted != null && found.Count > 0)
                {
                    var (other, inside) = found[0];
                    r.State = "other";
                    (r.FoundTool, r.FoundLabel, r.FoundProgram) = (other.Name, other.Label, inside);
                    r.Message = $"This is {other.Label}, not {wanted.Label}. Install it as {other.Label} (concord tools install \"{path}\" --name {other.Name})";
                    return r;
                }
                r.State = "wrong";
                var what = wanted?.Label ?? "a tool Concord runs (" + string.Join(", ", ToolFinder.Known.Select(t => t.Label)) + ")";
                r.Message = $"This doesn't look like {what}: no {(wanted?.Program ?? string.Join(" / ", ToolFinder.Known.Select(t => t.Program)))} {(cut ? $"in the part Concord looked at (it stops at {FolderMaxFiles:N0} files or {FolderMaxBytes >> 20:N0} MB)" : "inside")}. " +
                            $"It holds {Describe(r)}." + (r.LooksLikeMod ? " Mods go through Mod Organizer, like your other mods." : "") + $" {nothing}";
                return r;
            }
            var tool = pick.Tool;
            (r.Name, r.Label, r.Expected, r.Page) = (tool.Name, tool.Label, tool.Program, tool.Page);
            if (r.Unsafe.Count > 0)
            {
                r.State = "unsafe";
                var first = r.Unsafe[0];
                r.Message = $"This is {tool.Label}, but Concord does not {(folder ? "copy" : "unpack")} it by itself: {first.Entry}: {first.Why}" +
                            $"{(r.Unsafe.Count > 1 ? $" (and {r.Unsafe.Count - 1} more)" : "")}. {nothing}. " +
                            (folder ? $"Pick {tool.Program} where it is now" : $"Get it again from the tool's own page, or unzip it yourself into {FolderFor(tool)}");
                return r;
            }
            var program = pick.Key!;
            // a single top folder over everything is taken off when the program would sit more than two folders down. ToolFinder
            // looks Depth folders below tools\: tools\<Label>\ is the first, so the program may sit Depth - 1 folders below that
            if (program.Count(c => c == '/') is > 2 and var deep)
            {
                var top = program[..(program.IndexOf('/') + 1)];
                if (keys.All(k => k.StartsWith(top, StringComparison.OrdinalIgnoreCase))) (r.Strip, deep) = (top, deep - 1);
                if (deep > ToolFinder.Depth - 1)
                {
                    r.State = "wrong";
                    r.Message = $"{tool.Program} is inside, but {program.Count(c => c == '/')} folders deep: Concord finds it only up to {ToolFinder.Depth - 1} " +
                                $"folders below tools\\{tool.Label}. Unzip it yourself into tools\\{tool.Label} so that {tool.Program} is near the top. {nothing}";
                    return r;
                }
            }
            r.Program = program;
            r.Destination = FolderFor(tool);
            r.ProgramAfter = Path.Combine(r.Destination, (r.Strip != null ? program[r.Strip.Length..] : program).Replace('/', Path.DirectorySeparatorChar));
            r.InstalledExists = Directory.Exists(r.Destination) && Directory.EnumerateFileSystemEntries(r.Destination).Any();
            if (r.InstalledExists)
            {
                r.Installed = ToolFinder.InFolder(r.Destination, tool.Program, ToolFinder.Depth - 1);
                var after = new HashSet<string>(keys.Select(k => r.Strip is { } strip && k.StartsWith(strip, StringComparison.OrdinalIgnoreCase) ? k[strip.Length..] : k),
                    StringComparer.OrdinalIgnoreCase);
                var oldOnly = OldFiles(r.Destination).Where(f => !after.Contains(f)).ToList();
                r.OldOnlyCount = oldOnly.Count;
                r.OldOnly = oldOnly.Take(20).ToList();
            }
            if (File.Exists(Path.Combine(ToolFinder.ToolsDir, tool.Program))) r.Loose = Path.Combine(ToolFinder.ToolsDir, tool.Program);
        }
        var md5 = folder ? null : Md5(path);
        r.Archive.Md5 = md5;
        if (fingerprint && md5 != null) r.Fingerprint = offline ? new Fingerprint { State = "offline", Line = "Nexus not asked (offline)" } : Identify(md5, r.Page);
        r.State = r.InstalledExists ? "update" : r.Fingerprint.State is "skipped" or "offline" ? "nonet" : "check";
        r.Message = r.State switch
        {
            "update" => $"{r.Label} is in tools\\{r.Label} already{(r.Installed != null ? "" : " (without its program)")}. Installing this replaces it: " +
                        $"the old copy is kept until the new one answers its start, {OldGoesWords(r)} (--update)" +
                        OldOnlyWords(r) + ". " + StartWords(r),
            _ => $"Ready: {r.Archive.Files:N0} files ({r.Archive.UnpackedBytes / 1024.0 / 1024:0.#} MB) go into tools\\{r.Label}; {r.Expected} is inside; nothing is run while {(folder ? "copying, and the folder it comes from stays as it is" : "unpacking")}. " +
                 StartWords(r),
        };
        return r;
    }

    /// <summary>Lists, checks and (when it may) installs. allowUpdate: replace an existing tools\&lt;Label&gt;\ (the old
    /// copy is kept until the new one answered). instance: the MO2 instance houseCARL's test start reads (null = its own).</summary>
    public static Result Install(string archive, string? name, bool allowUpdate, bool fingerprint = false, bool offline = false, string? instance = null)
    {
        var r = Inspect(archive, name, fingerprint, offline);
        if (r.State is not ("check" or "nonet" or "update")) { r.DryRun = false; return r; }
        var tool = ToolFinder.Get(r.Name!);
        using var held = TakeLock();
        if (held == null)
        {
            r.DryRun = false;
            r.State = "busy";
            r.Message = $"Another tool install is running in Concord's tools folder, so nothing was changed. Wait for it to end, then try again ({LockFile})";
            return r;
        }
        if (Recover(tool) is { Count: > 0 } recovered)
        {
            // the folder changed under the listing: list again
            r = Inspect(archive, tool.Name, fingerprint, offline);
            r.Notes.AddRange(recovered);
        }
        r.DryRun = false;
        if (ToolRecord.Unfinished(tool))
        {
            r.State = "busy";
            r.Message = $"An earlier change of {tool.Label} is not finished yet: {string.Join(". ", r.Notes)}. Nothing was installed";
            return r;
        }
        if (r.InstalledExists && !allowUpdate)
        {
            r.State = "needs-update";
            r.Message = $"{tool.Label} is in tools\\{tool.Label} already; nothing was changed. Run this again with --update to replace it " +
                        $"(the old copy is kept until the new one answers its start, {OldGoesWords(r)}" + OldOnlyWords(r) + ")";
            return r;
        }
        var dest = r.Destination!;
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var incoming = WorkFolder;
        var temp = Path.Combine(incoming, $"{tool.Name}-{stamp}-{Environment.ProcessId}");
        var step = "busy-check";
        var movedIn = false;
        try
        {
            if (r.InstalledExists && Busy(dest) is { } busy)
            {
                r.State = "busy";
                r.Message = $"{tool.Label} in tools\\{tool.Label} is in use (another program, often an AI app's session, has it open), so nothing was " +
                            $"changed. Close that session (or wait), then try again. ({busy})";
                return r;
            }
            step = "unpack";
            NoLinkedWork();
            Directory.CreateDirectory(temp);
            Unpack(r, temp);
            if (r.State == "unsafe") return r;
            var files = ToolNewer.SourceOf(tool.Name) != null ? ToolRecord.Scan(temp) : null;
            if (r.InstalledExists)
            {
                var old = $"{dest}.old-{stamp}";
                try { Step("move-aside"); Util.SafeMove.Patient(() => Directory.Move(dest, old)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    r.State = "busy";
                    r.Message = $"{tool.Label} in tools\\{tool.Label} is in use (another program, often an AI app's session, has it open), so nothing was " +
                                $"changed. Close that session (or wait), then try again. ({e.Message.Split('\n')[0]})";
                    return r;
                }
                r.OldKept = old;
            }
            else if (Directory.Exists(dest)) Directory.Delete(dest);  // an empty folder ('concord tools open' made it)
            Step("move-in");
            Util.SafeMove.Patient(() => Directory.Move(temp, dest));
            movedIn = true;
            step = "start";
            var start = Probe(tool, r.ProgramAfter!, instance);
            r.Start = new Start { Ok = start.Ok, Line = start.Line };
            if (!start.Ok)
            {
                // the new one goes out, the old one comes back
                Step("rollback");
                TakeOutNew(r, dest, stamp);
                movedIn = false;
                if (r.OldKept != null) { Step("old-back"); Util.SafeMove.Patient(() => Directory.Move(r.OldKept, dest)); r.OldKept = null; }
                r.State = "rollback";
                r.Message = $"The new {tool.Label} did not start{(r.InstalledExists ? ", so the old one is back" : "; nothing is installed")}: {start.Line}";
                return r;
            }
            ToolStarted.Passed(tool, r.ProgramAfter!, start.Line);
            if (files != null) Note(tool, r, files, start.Line);
            // the remembered path changes only now that the new copy answered; the old copy goes only after that
            Step("remember");
            r.Remembered = ToolFinder.Remember(tool.Name, r.ProgramAfter!);
            string? noBin = null;
            if (r.OldKept != null)
            {
                try
                {
                    if ((noBin = NoBin(r.OldKept)) != null) r.OldKept = KeepBeside(tool, r.OldKept);
                    else { Recycle(r.OldKept); r.OldRecycled = true; }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    r.Notes.Add($"the old copy stays in {r.OldKept}: {e.Message} - delete it yourself when you like");
                }
            }
            r.State = "done";
            r.Message = $"{tool.Label} is installed in tools\\{tool.Label}. Concord started it once: {start.Line}" +
                        (r.OldRecycled ? $". The old folder is in the Recycle Bin{(r.OldOnlyCount > 0 ? $", with {r.OldOnlyCount} file{(r.OldOnlyCount == 1 ? "" : "s")} the new copy does not have" : "")}"
                         : noBin != null ? $". The old folder was not deleted: it is {r.OldKept} ({noBin}). Delete it yourself when you no longer want it" : "");
            return r;
        }
        // stopped while unpacking: nothing but the half copy is there yet, and the finally clears that
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException) && !(step == "unpack" && e is OperationCanceledException))
        {
            // Grok p332 must-fix: a step failed half way (a rename, the rollback, the remembered path, a damaged stream, a
            // full disk). The new copy goes out, the old one comes back, the same clean-up as Recover; one plain answer.
            var damaged = step == "unpack" && e is not (IOException or UnauthorizedAccessException);
            if (movedIn)
                try { TakeOutNew(r, dest, stamp); }
                catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { r.Notes.Add($"the new copy could not be taken out of tools\\{tool.Label}: {e2.Message.Split('\n')[0]}"); }
            try { r.Notes.AddRange(Recover(tool)); }
            catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { r.Notes.Add($"the clean-up stopped: {e2.Message.Split('\n')[0]}"); }
            r.OldKept = r.OldKept != null && Directory.Exists(r.OldKept) ? r.OldKept : null;
            r.Remembered = null;
            r.State = damaged ? "unreadable" : "failed";
            var why = e.Message.Split('\n')[0];
            var now = step == "unpack" && Directory.Exists(dest) == r.InstalledExists
                ? r.InstalledExists ? $"nothing was changed in tools\\{tool.Label}" : "nothing is installed"
                : !Directory.Exists(dest) || !Directory.EnumerateFileSystemEntries(dest).Any()
                ? r.OldKept != null
                    ? $"tools\\{tool.Label} is missing and the old copy is still in {r.OldKept}; Concord puts it back the next time it lists or installs tools"
                    : r.InstalledExists ? $"tools\\{tool.Label} is missing" : "nothing is installed"
                : r.InstalledExists ? $"the old {tool.Label} is back in tools\\{tool.Label}" : $"something is left in tools\\{tool.Label}; look at it before you try again";
            r.Message = damaged
                ? $"Concord could not unpack {Path.GetFileName(r.Archive.Path)}: part of it is damaged ({why}). Get it again from the tool's own page; {now}"
                : $"Installing {tool.Label} stopped ({StepWords(step, r.Archive.Type == "folder")}: {why}); {now}" +
                  (Util.SafeMove.Held(e) && step is "unpack" or "move-in" ? ". Another program has a file of it open, often a virus scanner, or Windows does not let Concord change this folder. Wait a minute, then try again" : "");
            return r;
        }
        finally
        {
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                if (Directory.Exists(incoming) && !Directory.EnumerateFileSystemEntries(incoming).Any()) Directory.Delete(incoming);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r.Notes.Add($"could not remove {temp}: {e.Message}"); }
        }

        void Step(string s) { step = s; FailAt?.Invoke(s); }
    }

    /// <summary>Concord installed this copy: only such a copy is updated later (ToolUpdate). The version before stays kept.</summary>
    private static void Note(ToolFinder.Tool tool, Result r, Dictionary<string, ToolRecord.Piece> files, string line)
    {
        try
        {
            ToolRecord.Save(tool, new()
            {
                Now = new()
                {
                    Version = ToolNewer.InAnswer(line) ?? ToolNewer.InName(tool.Name, r.Archive.Path) ?? "", Source = Path.GetFileName(r.Archive.Path), At = DateTime.UtcNow,
                    Program = Path.GetRelativePath(r.Destination!, r.ProgramAfter!).Replace('\\', '/'), FromFolder = r.Archive.Type == "folder", Files = files,
                },
                Before = ToolRecord.For(tool)?.Before, Hold = ToolRecord.For(tool)?.Hold ?? [], Drop = ToolRecord.For(tool)?.Drop ?? [],
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            r.Notes.Add($"Concord could not note that it installed this copy ({e.Message.Split('\n')[0]}), so it will not update it by itself later");
        }
    }

    private static string StepWords(string step, bool folder) => step switch
    {
        "busy-check" => "while checking that the old copy is not in use",
        "unpack" => folder ? "while copying" : "while unpacking",
        "move-aside" => "while moving the old copy aside",
        "move-in" => "while moving the new copy in",
        "start" => "at the test start",
        "rollback" or "old-back" => "while taking the new copy out after it did not start",
        "remember" => "while remembering where the program is",
        _ => step,
    };

    /// <summary>The new copy out of tools\&lt;Label&gt;: renamed aside first (one step, so the old copy can come back even
    /// when a file of the new one is still held), then deleted; a leftover &lt;Label&gt;.failed-* is removed by Recover.</summary>
    private static void TakeOutNew(Result r, string dest, string stamp)
    {
        if (!Directory.Exists(dest)) return;
        var gone = $"{dest}.failed-{stamp}";
        Util.SafeMove.Patient(() => Directory.Move(dest, gone));
        try { FailAt?.Invoke("new-delete"); Directory.Delete(gone, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            r.Notes.Add($"the new copy that did not work is left in tools\\{Path.GetFileName(gone)} ({e.Message.Split('\n')[0]}); Concord removes it the next time it lists or installs tools");
        }
    }

    /// <summary>Every file into temp (entries already checked by Inspect; each destination is checked again after
    /// normalisation, and no file may give more bytes than its header said).</summary>
    internal static void Unpack(Result r, string temp, bool flush = false)
    {
        var root = Path.GetFullPath(temp).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        long total = 0;
        var what = $"{(r.Archive.Type == "folder" ? "Copying" : "Unpacking")} {r.Label}";
        var since = System.Diagnostics.Stopwatch.StartNew();
        Util.RunLog.Progress(what, 0, r.Archive.UnpackedBytes);
        using var opened = Open(r.Archive.Path);
        foreach (var e in opened.Entries)
        {
            var key = Norm(e.Key);
            if (r.Strip is { } strip)
            {
                if (!(key + "/").StartsWith(strip, StringComparison.OrdinalIgnoreCase)) continue;  // only a folder can be outside it
                key = key.Length < strip.Length ? "" : key[strip.Length..];
            }
            if (key.Length == 0) continue;
            var full = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || full.Length == root.Length)
            {
                r.State = "unsafe";
                r.Unsafe.Add(new Problem { Kind = "escape", Entry = e.Key, Why = "it would land outside the tool's folder" });
                r.Message = $"Concord will not unpack this archive: {e.Key} would land outside tools\\{r.Label}. Nothing was installed";
                return;
            }
            if (e.Dir) { Directory.CreateDirectory(full); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            FailAt?.Invoke("unpack");
            using (var src = e.Open())
            using (var dst = new FileStream(full, FileMode.CreateNew, FileAccess.Write))
            {
                var buf = new byte[1 << 16];
                long n = 0;
                int read;
                while ((read = src.Read(buf, 0, buf.Length)) > 0)
                {
                    n += read;
                    total += read;
                    if (n > Math.Max(0, e.Size) || total > MaxUnpacked)
                    {
                        r.State = "unsafe";
                        r.Unsafe.Add(new Problem { Kind = "bomb", Entry = e.Key, Why = "it unpacks to more bytes than the archive says" });
                        r.Message = e.Source != null ? $"{e.Key} grew while Concord copied it, so Concord stopped. Nothing was installed"
                            : $"Concord will not unpack this archive: {e.Key} is bigger than the archive says. Nothing was installed";
                        return;
                    }
                    dst.Write(buf, 0, read);
                    if (since.ElapsedMilliseconds < 200) continue;
                    Util.RunLog.Progress(what, total, r.Archive.UnpackedBytes);
                    since.Restart();
                }
                if (flush) dst.Flush(true);
            }
            // a folder: each file keeps its own mark
            if ((e.Source != null ? ReadZone(e.Source) : r.Archive.Zone) is { } zone && !WriteZone(full, zone) && !r.Notes.Any(n => n.StartsWith("the internet mark")))
                r.Notes.Add("the internet mark could not be written on the unpacked files (the tools folder is not on NTFS?); they are unmarked");
        }
        Util.RunLog.Progress(what, total, r.Archive.UnpackedBytes);
    }

    /// <summary>The archive's Zone.Identifier stream (Windows' downloaded-from-the-internet mark), or null.</summary>
    public static string? ReadZone(string file)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return File.Exists(file + ":Zone.Identifier") ? File.ReadAllText(file + ":Zone.Identifier") : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return null; }
    }

    internal static bool WriteZone(string file, string zone)
    {
        try { File.WriteAllText(file + ":Zone.Identifier", zone); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return false; }
    }

    /// <summary>An update cut off before its end (Concord stopped, the PC went off, a step failed): with no
    /// tools\&lt;Label&gt; the old copy comes back - a tools\&lt;Label&gt;.busy-check-&lt;pid&gt; the busy check could not
    /// rename back (it was in use last), else the newest tools\&lt;Label&gt;.old-&lt;stamp&gt;. A new copy taken out
    /// (tools\&lt;Label&gt;.failed-*) and the tool's leftover tools\.incoming folders are removed. Run under the install lock.
    /// Returns what it did, in words (empty: nothing to do).</summary>
    public static List<string> Recover(ToolFinder.Tool tool)
    {
        var done = new List<string>();
        var dest = FolderFor(tool);
        if (!Directory.Exists(ToolFinder.ToolsDir) || !ToolUpdate.Settle(tool, done)) return done;
        done.AddRange(ToolUpdate.DropOlder(tool, ToolRecord.For(tool)));
        var olds = Directory.GetDirectories(ToolFinder.ToolsDir, tool.Label + ".old-*").Order(StringComparer.Ordinal).ToList();
        var checks = Directory.GetDirectories(ToolFinder.ToolsDir, tool.Label + ".busy-check-*").OrderByDescending(Directory.GetLastWriteTimeUtc).ToList();
        if (!Directory.Exists(dest) && (checks.FirstOrDefault() ?? olds.LastOrDefault()) is { } back)
        {
            try
            {
                FailAt?.Invoke("recover-move");
                Util.SafeMove.Patient(() => Directory.Move(back, dest));
                done.Add(olds.Contains(back) ? $"an earlier update of {tool.Label} was cut off: its old copy is back in tools\\{tool.Label}"
                                        : $"a busy check had left {tool.Label} in tools\\{Path.GetFileName(back)}: it is back in tools\\{tool.Label}");
                olds.Remove(back);
                checks.Remove(back);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                done.Add($"tools\\{tool.Label} is missing and its old copy in tools\\{Path.GetFileName(back)} could not be put back ({e.Message.Split('\n')[0]}); " +
                         "close what holds it and run this again, or rename that folder to " + tool.Label + " yourself");
                return done;
            }
        }
        if (olds.Count > 0)
            done.Add($"tools\\{Path.GetFileName(olds[^1])} is left from an earlier update; delete it when tools\\{tool.Label} works");
        foreach (var c in checks)
            done.Add($"tools\\{Path.GetFileName(c)} is left from a busy check; delete it when tools\\{tool.Label} works");
        foreach (var u in Directory.GetDirectories(ToolFinder.ToolsDir, tool.Label + ".used-*"))
            done.Add(ToolRecord.For(tool)?.Hold.GetValueOrDefault(Path.GetFileName(u)) is { } left
                ? $"tools\\{Path.GetFileName(u)} holds files that are not in tools\\{tool.Label} ({left}): look into it before you delete it"
                : $"tools\\{Path.GetFileName(u)} is a newer copy that was in use before its update was finished; delete it when tools\\{tool.Label} works and you miss nothing");
        foreach (var f in Directory.GetDirectories(ToolFinder.ToolsDir, tool.Label + ".failed-*"))
            try { Delete(f); done.Add($"removed tools\\{Path.GetFileName(f)}, a new copy that did not work"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var incoming = WorkFolder;
        try { NoLinkedWork(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return done; }   // what is behind the link is not Concord's
        if (Directory.Exists(incoming))
        {
            foreach (var d in Directory.GetDirectories(incoming, tool.Name + "-*"))
                try { Delete(d); done.Add($"removed the unfinished unpack {Path.GetFileName(d)}"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            // tools get: a download that still runs holds its .lock open, so the lock cannot be deleted and its folder stays
            foreach (var d in Directory.GetFileSystemEntries(incoming, $"get-{tool.Name}-*").Select(p => p.EndsWith(".lock") ? p[..^5] : p).Distinct())
                try
                {
                    File.Delete(d + ".lock");
                    if (!Directory.Exists(d)) continue;
                    Delete(d);
                    done.Add($"removed the unfinished download {Path.GetFileName(d)}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            try { if (!Directory.EnumerateFileSystemEntries(incoming).Any()) Directory.Delete(incoming); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return done;
    }

    /// <summary>Where Concord unpacks and downloads before anything moves.</summary>
    internal static string WorkFolder => Path.Combine(ToolFinder.ToolsDir, ".incoming");

    /// <summary>A work folder that is a link to another folder is not worked in: the link goes, what it leads to stays as it is.</summary>
    internal static void NoLinkedWork()
    {
        if (new DirectoryInfo(WorkFolder) is { LinkTarget: not null } link) link.Delete();
    }

    /// <summary>Deletes a folder Concord made, write-protected files too. Of a link only the link goes: what it leads to stays as it is.</summary>
    internal static void Delete(string dir)
    {
        if (!Directory.Exists(dir)) return;
        if (new DirectoryInfo(dir) is { LinkTarget: null } top)
            foreach (var f in top.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint }).Where(f => f.IsReadOnly)) f.IsReadOnly = false;
        Directory.Delete(dir, true);
    }

    /// <summary>Recover for every known tool, under the install lock (Grok p332 note 4: `tools` and `tools --json`
    /// put a cut-off update right before anything reads the tools folder). Skipped while an install holds the lock.</summary>
    public static List<string> RecoverAll()
    {
        if (!Directory.Exists(ToolFinder.ToolsDir)) return [];
        using var held = TakeLock();
        return held == null ? [] : ToolFinder.Known.SelectMany(Recover).ToList();
    }

    /// <summary>The busy check before anything moves (Grok p324): Windows cannot rename a folder while a program in it
    /// runs (an AI app's houseCARL), so the folder is renamed and at once renamed back. null = free, else the reason.
    /// When the rename back fails, an IOException says where the folder is (Recover puts it back).</summary>
    public static string? Busy(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        var probe = $"{dir}.busy-check-{Environment.ProcessId}";
        try { Util.SafeMove.Patient(() => Directory.Move(dir, probe)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message.Split('\n')[0]; }
        try
        {
            FailAt?.Invoke("busy-back");
            Util.SafeMove.Patient(() => Directory.Move(probe, dir));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"the check renamed {Path.GetFileName(dir)} to {Path.GetFileName(probe)} and could not rename it back ({e.Message.Split('\n')[0]})", e);
        }
        return null;
    }

    private static void Count(List<string> keys, Holds h)
    {
        foreach (var k in keys)
        {
            var ext = Path.GetExtension(k).ToLowerInvariant();
            var lower = k.ToLowerInvariant();
            if (ext is ".esp" or ".esm" or ".esl") h.Plugins++;
            else if (ext == ".dll" && lower.Contains("skse/plugins/")) h.SkseDlls++;
            else if (ext == ".nif" || lower.StartsWith("meshes/") || lower.Contains("/meshes/")) h.Meshes++;
            else if (ext == ".dds" || lower.StartsWith("textures/") || lower.Contains("/textures/")) h.Textures++;
            else if (ext is ".pex" or ".psc") h.Scripts++;
            else if (ext == ".exe" && h.Programs.Count < 10) h.Programs.Add(k);
        }
    }

    private static string Describe(Result r)
    {
        var h = r.Holds;
        var parts = new List<string>();
        if (h.Plugins > 0) parts.Add($"{h.Plugins} plugin(s)");
        if (h.SkseDlls > 0) parts.Add($"{h.SkseDlls} SKSE plugin(s)");
        if (h.Meshes > 0) parts.Add($"{h.Meshes} mesh file(s)");
        if (h.Textures > 0) parts.Add($"{h.Textures} texture(s)");
        if (h.Scripts > 0) parts.Add($"{h.Scripts} script(s)");
        if (h.Programs.Count > 0) parts.Add("the programs " + string.Join(", ", h.Programs.Select(Path.GetFileName)));
        return parts.Count > 0 ? string.Join(", ", parts) : $"{r.Archive.Files:N0} other file(s)";
    }

    public static string Md5(string file)
    {
        using var fs = File.OpenRead(file);
        return Convert.ToHexString(MD5.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>houseCARL's keyless Nexus identify for the MD5 (sends only the hash). Its answer: "  NAME  [id N]",
    /// "    file: FILE  vVERSION  [CATEGORY]  SIZE", the page URL; or "no Nexus file matches".</summary>
    public static Fingerprint Identify(string md5, string? toolPage)
    {
        string text;
        try
        {
            if (IdentifyOverride != null) text = IdentifyOverride(md5);
            else
            {
                using var hc = HouseCarl.HouseCarlClient.Start(profileIndependent: true);
                text = hc.CallTool("housecarl_nexus_identify", new JsonObject { ["md5"] = md5 }, TimeSpan.FromMinutes(2));
            }
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or IOException or FileNotFoundException or System.ComponentModel.Win32Exception)
        {
            return new Fingerprint { State = "failed", Line = e.Message.Split('\n')[0] };
        }
        return ParseIdentify(text, toolPage);
    }

    public static Fingerprint ParseIdentify(string text, string? toolPage)
    {
        if (text.Contains("no Nexus file matches", StringComparison.OrdinalIgnoreCase))
            return new Fingerprint { State = "no-match", Line = "no Nexus file has this fingerprint (a repacked file, or not from Nexus)" };
        var mod = Regex.Match(text, @"^\s+(.+?)\s+\[id (\d+)\]\s*$", RegexOptions.Multiline);
        if (!mod.Success) return new Fingerprint { State = "failed", Line = "houseCARL's answer had no match line: " + text.Trim().Split('\n')[0] };
        var f = new Fingerprint { State = "matched", ModName = mod.Groups[1].Value.Trim(), ModId = int.Parse(mod.Groups[2].Value) };
        var file = Regex.Match(text, @"^\s+file:\s+(.+?)\s{2,}v(\S+)(?:\s+\[([^\]]+)\])?", RegexOptions.Multiline);
        if (file.Success) (f.File, f.Version, f.Category) = (file.Groups[1].Value, file.Groups[2].Value, file.Groups[3].Success ? file.Groups[3].Value : null);
        if (Regex.Match(text, @"https://www\.nexusmods\.com/\S+") is { Success: true } url) f.Page = url.Value;
        if (toolPage is { Length: > 0 } && f.Page != null) f.ToolsOwnPage = f.Page.TrimEnd('/').Equals(toolPage.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
        f.Line = $"{f.ModName} {f.Version}{(f.Category != null ? $", {f.Category.ToLowerInvariant()} file" : "")} on Nexus" +
                 (f.ToolsOwnPage == false ? " (not this tool's own page)" : "");
        return f;
    }

    /// <summary>The files below a tool folder, as archive-style relative paths (a/b.txt); the first 5,000.</summary>
    private static IEnumerable<string> OldFiles(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Take(5000)
                .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/')).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>", with N files the new copy does not have (a, b, ...)": what goes to the Recycle Bin that the archive does
    /// not bring back - a setting or a file the user put there (C28).</summary>
    private static string OldOnlyWords(Result r) => r.OldOnlyCount == 0 ? ""
        : $", with {r.OldOnlyCount} file{(r.OldOnlyCount == 1 ? "" : "s")} the new copy does not have " +
          $"({string.Join(", ", r.OldOnly.Take(5))}{(r.OldOnlyCount > 5 ? ", ..." : "")}): copy any you made yourself out of tools\\{r.Label} first";

    /// <summary>The one start after the move, said before it happens (C28): no hash check stands before it.</summary>
    private static string StartWords(Result r) =>
        $"After the move Concord starts {r.Expected} once to check it answers; the {(r.Archive.Type == "folder" ? "folder" : "archive")} is not checked against a known hash, " +
        "so take it from the tool's own page";

    /// <summary>The one test start: houseCARL answers the MCP handshake (and, given an instance, names the profile it
    /// reads); ReSaver++ names its version in --help; ffmpeg answers -version; Papyrus Pitfalls answers --help.</summary>
    public static (bool Ok, string Line) Probe(ToolFinder.Tool tool, string exe, string? instance)
    {
        if (ProbeOverride != null) return ProbeOverride(tool, exe);
        try
        {
            switch (tool.Name)
            {
                case "housecarl":
                {
                    using var hc = HouseCarl.HouseCarlClient.Start(exe, profileIndependent: true, TimeSpan.FromMinutes(1));
                    var info = JsonNode.Parse(hc.ServerInfo is { Length: > 0 } s ? s : "{}");
                    var line = $"it answered ({info?["name"] ?? "houseCARL"} {info?["version"] ?? ""})".Replace(" )", ")");
                    if (instance != null)
                        try
                        {
                            var status = hc.CallTool("housecarl_load_order_status", new JsonObject { ["max_chars"] = 400 }, TimeSpan.FromMinutes(1));
                            if (HouseCarl.HouseCarlClient.StatusProfile(status) is { } profile) line += $", and it reads your Mod Organizer ({profile})";
                        }
                        catch (Exception e) when (e is InvalidOperationException or TimeoutException) { line += " (it did not say which Mod Organizer it reads yet)"; }
                    return (hc.ServerInfo.Length > 0, line);
                }
                case "resaver":
                    return Verify.ReSaver.Version(exe) is { } v ? (true, $"it answered (ReSaver++ version {v})") : (false, "it did not answer --help");
                default:
                {
                    var (code, text) = Verify.ReSaver.Run(exe, [tool.Name == "ffmpeg" ? "-version" : "--help"], TimeSpan.FromSeconds(20));
                    var first = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
                    return code == 0 ? (true, $"it answered ({(first.Length > 80 ? first[..80] : first)})") : (false, $"it ended with code {code}: {first}");
                }
            }
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or IOException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            return (false, e.Message.Split('\n')[0]);
        }
    }

    /// <summary>`concord tools remove NAME`: tools\&lt;Label&gt;\ to the Recycle Bin (Kept: where it stays when there is no
    /// bin for it), and the remembered path forgotten when it pointed into it. A program picked elsewhere is only forgotten,
    /// never deleted.</summary>
    public static (string State, string Message, string? Recycled, bool Forgot, string? Kept) Remove(string name)
    {
        var tool = ToolFinder.Get(name);
        var dir = FolderFor(tool);
        // a change that was cut off is put right first, or its old copy would come back after the removal
        var open = ToolRecord.Unfinished(tool);
        using var held = open || Directory.Exists(dir) ? TakeLock() : null;
        if (held == null && (open || Directory.Exists(dir)))
            return ("busy", $"Another Concord is changing a helper program just now, so {tool.Label} was not removed. Wait for it to end, then try again", null, false, null);
        if (open && Recover(tool) is var put && ToolRecord.Unfinished(tool))
            return ("busy", $"{tool.Label} was not removed: {string.Join(". ", put)}", null, false, null);
        var set = ToolFinder.Remembered(tool.Name);
        var inside = set != null && Path.GetFullPath(set).StartsWith(Path.GetFullPath(dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        if (!Directory.Exists(dir))
        {
            var forgot = set != null && ToolFinder.Forget(tool.Name);
            return ("not-installed", forgot
                ? $"{tool.Label}: nothing in tools\\{tool.Label}; the path you set ({set}) is forgotten, its files are not touched"
                : $"{tool.Label}: nothing in tools\\{tool.Label} to remove", null, forgot, null);
        }
        string? noBin = null, kept = null;
        try
        {
            if ((noBin = NoBin(dir)) != null) kept = KeepBeside(tool, dir);
            else Recycle(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return ("busy", $"{tool.Label} in tools\\{tool.Label} could not {(noBin != null ? "be moved aside" : "go to the Recycle Bin")}: {e.Message}", null, false, null);
        }
        // its note goes too; without the note the version before is only a folder nobody uses
        List<string> stays = [];
        try
        {
            var noted = ToolRecord.For(tool);
            if (noted?.Before != null)
            {
                noted.Drop.Add(noted.Before.Folder);
                noted.Before = null;
                ToolRecord.Save(tool, noted);
            }
            stays = ToolUpdate.DropOlder(tool, noted ?? new(), all: true);
            ToolRecord.Save(tool, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        bool f = false;
        string? notForgotten = null;
        try { f = inside && ToolFinder.Forget(tool.Name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { notForgotten = e.Message; }
        return ("removed", $"{tool.Label}: " +
                           (kept != null ? $"Concord no longer uses it, but its files are not deleted ({noBin}). The folder is now {kept}; delete it yourself when you no longer want it"
                                         : $"tools\\{tool.Label} is in the Recycle Bin") +
                           (f ? "; its remembered path is forgotten" : notForgotten != null ? $"; its remembered path stays ({notForgotten})" : "") +
                           (set != null && !inside ? $"; the path you set ({set}) stays" : "") +
                           (stays.Count > 0 ? ". " + string.Join(". ", stays) : ""), kept == null ? dir : null, f, kept);
    }
}
