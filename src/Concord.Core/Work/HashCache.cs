using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Concord.Core.Util;

namespace Concord.Core.Work;

/// <summary>Remembers content hashes by (full path, size, modification time), so a re-run only hashes files that changed.
/// Stored as cache\file-hashes.json in the workspace; safe to delete. Saving drops the entries of files that no longer exist.
/// Each folder is named once there, with "name": "size time hash" for its files: 0.2.3's hashes.json named the whole path of
/// each file and was 76 MB on a list with 335,000 files, this is 32. That file is still read, and goes when this one is written.</summary>
public sealed class HashCache
{
    public sealed record Entry(long Size, long Mtime, string Hash)
    {
        /// <summary>Asked for in this run (so it exists). A flag on the entry, not a set: Get runs on many threads, often
        /// for the same few files, and a shared set's locks made `library match` twice as slow.</summary>
        public bool Used { get; set; }
    }

    private readonly ConcurrentDictionary<string, Entry> _map;
    private readonly string _path, _old;
    public int Hits, Misses, Pruned;

    /// <summary>Files hashed in earlier runs (0 on a first run: every key file gets hashed once).</summary>
    public int Known => _map.Count;

    private HashCache(string path, string old, Dictionary<string, Entry>? existing)
    {
        (_path, _old) = (path, old);
        _map = new ConcurrentDictionary<string, Entry>(existing ?? new(), StringComparer.OrdinalIgnoreCase);
    }

    public static HashCache Load(Workspace ws)
    {
        var p = Path.Combine(ws.CacheDir, "file-hashes.json");
        var old = Path.Combine(ws.CacheDir, "hashes.json");
        // a damaged one only costs the time to hash the files again
        try { return new HashCache(p, old, Json.Read<Dictionary<string, Dictionary<string, string>>>(p) is { } folders ? Entries(folders) : Json.Read<Dictionary<string, Entry>>(old)); }
        catch (InvalidDataException) { return new HashCache(p, old, null); }
    }

    private static Dictionary<string, Entry> Entries(Dictionary<string, Dictionary<string, string>> folders)
    {
        var map = new Dictionary<string, Entry>(folders.Sum(f => f.Value.Count), StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, files) in folders)
            foreach (var (name, value) in files)
                if (value.Split(' ') is [var size, var time, var hash] && long.TryParse(size, CultureInfo.InvariantCulture, out var s) && long.TryParse(time, CultureInfo.InvariantCulture, out var t))
                    map[folder + name] = new Entry(s, t, hash);
        return map;
    }

    public string Get(string fullPath, long size, long mtime)
    {
        if (_map.TryGetValue(fullPath, out var e) && e.Size == size && e.Mtime == mtime)
        {
            if (!e.Used) e.Used = true;
            Interlocked.Increment(ref Hits);
            return e.Hash;
        }
        Interlocked.Increment(ref Misses);
        // a file for passwords or keys is not opened, not even for its hash: its size and time tell a change
        var h = SkyrimNet.SnFiles.ClosedToHash(fullPath) ? Unseen + Hashing.Lines([$"{size} {mtime}"])[Unseen.Length..] : Hashing.File(fullPath, size);
        _map[fullPath] = new Entry(size, mtime, h) { Used = true };
        return h;
    }

    /// <summary>In front of the mark of a file nobody opened: two such marks say nothing about being the same.</summary>
    public const string Unseen = "closed:";

    /// <summary>Save only when this run hashed a file. For commands that look hashes up (plugins for a load-order key):
    /// on a 4,000-mod list the file has ~400k entries, and rewriting it unchanged cost ~2 s per command. Pruning waits
    /// for the next Save (inventory always saves).</summary>
    public void SaveIfChanged(RunLog? log = null)
    {
        if (Misses > 0) Save(log);
    }

    /// <summary>Drop the entries of files that no longer exist (a file asked for in this run exists; another command's
    /// files are kept while they are on disk), then write the file when something changed. The other entries are checked one folder listing
    /// at a time, not one file at a time: ~95k entries sit in ~4k folders, and a check per file cost `library match`
    /// ~4 s on every save.</summary>
    public void Save(RunLog? log = null)
    {
        var byDir = _map.Where(kv => !kv.Value.Used).GroupBy(kv => Path.GetDirectoryName(kv.Key) ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        using (var meter = RunLog.Counting(log, "saving the file hashes (folders checked)", byDir.Count, "folders"))
        Parallel.ForEach(byDir, group =>
        {
            using var counted = meter.One();
            HashSet<string>? present = null;
            try
            {
                if (Directory.Exists(group.Key))
                    present = new HashSet<string>(Directory.EnumerateFiles(group.Key).Select(Path.GetFileName)!, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } // unsure: keep them
            foreach (var (file, _) in group)
                if (present?.Contains(Path.GetFileName(file)) != true && _map.TryRemove(file, out _)) Interlocked.Increment(ref Pruned);
        });
        // an unchanged list: the file says the same already (40 s of writing on a busy PC, 25 Dec)
        if (Misses == 0 && Pruned == 0 && File.Exists(_path)) return;
        // up to the last separator, as it is written there: the path is asked for with the one it had
        var folders = _map.GroupBy(kv => kv.Key[..(kv.Key.LastIndexOfAny(['\\', '/']) + 1)], StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        using (var writing = RunLog.Counting(log, "writing the file hashes to the disk", folders.Count, "folders"))
            AtomicFile.Write(_path, fs =>
            {
                using var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Encoder = Json.Options.Encoder });
                w.WriteStartObject();
                foreach (var folder in folders)
                {
                    using var counted = writing.One();
                    w.WriteStartObject(folder.Key);
                    foreach (var (file, e) in folder.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                        w.WriteString(file[folder.Key.Length..], string.Create(CultureInfo.InvariantCulture, $"{e.Size} {e.Mtime} {e.Hash}"));
                    w.WriteEndObject();
                    if (w.BytesPending > 1 << 16) w.Flush();
                }
                w.WriteEndObject();
            });
        try { File.Delete(_old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
