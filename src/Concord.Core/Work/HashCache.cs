using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Concord.Core.Util;

namespace Concord.Core.Work;

/// <summary>Remembers content hashes by (full path, size, modification time), so a re-run only hashes files that changed.
/// Stored as cache\hashes.json in the workspace; safe to delete. Saving drops the entries of files that no longer exist.</summary>
public sealed class HashCache
{
    public sealed record Entry(long Size, long Mtime, string Hash)
    {
        /// <summary>Asked for in this run (so it exists). A flag on the entry, not a set: Get runs on many threads, often
        /// for the same few files, and a shared set's locks made `library match` twice as slow.</summary>
        [JsonIgnore] public bool Used { get; set; }
    }

    private readonly ConcurrentDictionary<string, Entry> _map;
    private readonly string _path;
    public int Hits, Misses, Pruned;

    /// <summary>Files hashed in earlier runs (0 on a first run: every key file gets hashed once).</summary>
    public int Known => _map.Count;

    private HashCache(string path, Dictionary<string, Entry>? existing)
    {
        _path = path;
        _map = new ConcurrentDictionary<string, Entry>(existing ?? new(), StringComparer.OrdinalIgnoreCase);
    }

    public static HashCache Load(Workspace ws)
    {
        var p = Path.Combine(ws.CacheDir, "hashes.json");
        return new HashCache(p, Json.Read<Dictionary<string, Entry>>(p));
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
        var h = Hashing.File(fullPath, size);
        _map[fullPath] = new Entry(size, mtime, h) { Used = true };
        return h;
    }

    /// <summary>Save only when this run hashed a file. For commands that look hashes up (plugins for a load-order key):
    /// on a 4,000-mod list the file has ~400k entries, and rewriting it unchanged cost ~2 s per command. Pruning waits
    /// for the next Save (inventory always saves).</summary>
    public void SaveIfChanged(RunLog? log = null)
    {
        if (Misses > 0) Save(log);
    }

    /// <summary>Drop the entries of files that no longer exist (a file asked for in this run exists; another command's
    /// files are kept while they are on disk), then write the file. The other entries are checked one folder listing
    /// at a time, not one file at a time: ~95k entries sit in ~4k folders, and a check per file cost `library match`
    /// ~4 s on every save.</summary>
    public void Save(RunLog? log = null)
    {
        var byDir = _map.Where(kv => !kv.Value.Used).GroupBy(kv => Path.GetDirectoryName(kv.Key) ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        using var meter = RunLog.Counting(log, "saving the file hashes (folders checked)", byDir.Count, "folders");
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
        Json.Write(_path, new SortedDictionary<string, Entry>(_map, StringComparer.OrdinalIgnoreCase));
    }
}
