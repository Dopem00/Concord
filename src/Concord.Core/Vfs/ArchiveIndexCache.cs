using System.Text;
using Concord.Core.Formats;

namespace Concord.Core.Vfs;

/// <summary>Remembers each archive's file list by (full path, size, modification time), so a command only reads the
/// index of a BSA that changed. Every MCP call is its own concord process, and without this each one re-read every
/// loaded BSA. Stored as cache\bsa-index.bin in the workspace (binary: one file read instead of hundreds of archive
/// opens); safe to delete. Saving drops the entries of archives that no longer exist.</summary>
public sealed class ArchiveIndexCache
{
    public const string FileName = "bsa-index.bin";
    private const uint Magic = 0x58494243; // "CBIX"
    private const int FormatVersion = 1;

    private sealed record Entry(long Size, long Mtime, string[] Paths);

    private readonly Dictionary<string, Entry> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _path;
    private bool _dirty;
    public int Hits, Misses, Pruned;

    /// <summary>Archives indexed in earlier runs.</summary>
    public int Known => _map.Count;

    private ArchiveIndexCache(string path) => _path = path;

    /// <summary>The cache in a workspace's cache folder; a missing, unreadable or older-format file starts it empty.</summary>
    public static ArchiveIndexCache Load(string cacheDir)
    {
        var c = new ArchiveIndexCache(Path.Combine(cacheDir, FileName));
        if (!File.Exists(c._path)) return c;
        try
        {
            using var br = new BinaryReader(new BufferedStream(File.OpenRead(c._path), 1 << 16), Encoding.UTF8);
            if (br.ReadUInt32() != Magic || br.ReadInt32() != FormatVersion) { c._dirty = true; return c; }
            var count = br.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var archive = br.ReadString();
                var (size, mtime) = (br.ReadInt64(), br.ReadInt64());
                var n = br.ReadInt32();
                if (n < 0 || n > br.BaseStream.Length) throw new InvalidDataException("path count larger than the file");
                var paths = new string[n];
                var k = 0;
                for (int folders = br.ReadInt32(), f = 0; f < folders; f++)
                {
                    var prefix = br.ReadString();
                    for (int files = br.ReadInt32(), j = 0; j < files; j++) paths[k++] = string.Concat(prefix, br.ReadString());
                }
                if (k != paths.Length) throw new InvalidDataException("path count mismatch");
                c._map[archive] = new Entry(size, mtime, paths);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException
                                      or IndexOutOfRangeException or ArgumentException or FormatException)
        {
            c._map.Clear(); // a damaged cache is rebuilt from the archives
            c._dirty = true;
        }
        return c;
    }

    /// <summary>The Data-relative paths (lower case, '/') inside an archive: from the cache when its size and
    /// modification time are unchanged, else read from the archive. Throws like <see cref="Bsa.Open"/>.</summary>
    public string[] Paths(string archive)
    {
        var fi = new FileInfo(archive);
        var (size, mtime) = (fi.Length, fi.LastWriteTimeUtc.Ticks);
        _used.Add(archive);
        if (_map.TryGetValue(archive, out var e) && e.Size == size && e.Mtime == mtime)
        {
            Hits++;
            return e.Paths;
        }
        Misses++;
        var paths = Bsa.Open(archive).Entries.Select(x => x.Path).ToArray();
        _map[archive] = new Entry(size, mtime, paths);
        _dirty = true;
        return paths;
    }

    /// <summary>Drop the entries of archives that no longer exist (an archive asked for in this run exists), then write
    /// the file when anything changed. Concurrent concord processes may save at once: the last write wins, and a failed
    /// write only costs the next run its cache hits.</summary>
    public void Save()
    {
        foreach (var archive in _map.Keys.Where(a => !_used.Contains(a) && !File.Exists(a)).ToList())
        {
            _map.Remove(archive);
            Pruned++;
            _dirty = true;
        }
        if (!_dirty) return;
        var tmp = _path + "." + Environment.ProcessId + ".tmp";
        try
        {
            using (var bw = new BinaryWriter(new BufferedStream(File.Create(tmp), 1 << 16), Encoding.UTF8))
            {
                bw.Write(Magic);
                bw.Write(FormatVersion);
                bw.Write(_map.Count);
                foreach (var (archive, e) in _map.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                {
                    bw.Write(archive);
                    bw.Write(e.Size);
                    bw.Write(e.Mtime);
                    bw.Write(e.Paths.Length);
                    // grouped by folder, as in the archive itself: a run of paths that share a folder ("textures/x/",
                    // with its slash) stores it once
                    var groups = new List<(string Prefix, List<string> Names)>();
                    foreach (var p in e.Paths)
                    {
                        var cut = p.LastIndexOf('/') + 1;
                        if (groups.Count == 0 || !p.AsSpan(0, cut).SequenceEqual(groups[^1].Prefix)) groups.Add((p[..cut], []));
                        groups[^1].Names.Add(p[cut..]);
                    }
                    bw.Write(groups.Count);
                    foreach (var (prefix, names) in groups)
                    {
                        bw.Write(prefix);
                        bw.Write(names.Count);
                        foreach (var n in names) bw.Write(n);
                    }
                }
            }
            File.Move(tmp, _path, overwrite: true);
            _dirty = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
