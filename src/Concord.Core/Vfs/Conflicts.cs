using System.Collections.Concurrent;
using System.Security.Cryptography;
using Concord.Core.Formats;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Vfs;

/// <summary>One path more than one layer provides, with each copy's content hash (loose files through the workspace's
/// hash cache, archived ones read from the archive). Real = at least one losing copy differs from the winner;
/// Unknown = a copy could not be compared (archive budget, unreadable).</summary>
public sealed record ConflictRow(string Path, string Winner, List<ConflictCopy> Copies, bool Real, bool Unknown);

public sealed record ConflictCopy(string Layer, bool Loose, string? Archive, long Size, string? Hash, bool SameAsWinner);

public sealed class ConflictsResult
{
    public int Paths { get; set; }
    public int Identical { get; set; }
    public int Unknown { get; set; }
    public List<ConflictRow> Rows { get; set; } = [];
    /// <summary>"winner &gt; loser" -> real conflicts between the two.</summary>
    public Dictionary<string, int> Pairs { get; set; } = new();
    public List<string> Notes { get; set; } = [];
}

/// <summary>'concord which --conflicts': the paths several layers provide, keeping only those where the copies differ.
/// A path whose copies are byte-identical (the same file shipped twice, a patch repeating its master's script) is not a
/// conflict. Sizes are compared first; equal sizes are hashed (SHA-256). Archive copies are read from the archive, up to a
/// byte budget (default 1 GB a run); beyond it a pair is reported as not compared.</summary>
public static class Conflicts
{
    public static ConflictsResult Find(Workspace ws, VirtualData v, string? under, string? mod, long archiveBudget = 1L << 30)
    {
        var r = new ConflictsResult();
        var prefix = under != null ? Paths.Norm(under) : null;
        var cands = v.Files.Where(kv => kv.Value.Count > 1 && (prefix == null || kv.Key.StartsWith(prefix)) &&
                                        (mod == null || kv.Value.Any(p => p.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        r.Paths = cands.Count;
        var cache = HashCache.Load(ws);
        var archives = new ConcurrentDictionary<string, Bsa>(StringComparer.OrdinalIgnoreCase);
        var spent = 0L;
        var rows = new ConcurrentBag<ConflictRow>();
        using (var meter = RunLog.Counting(null, "comparing the files more than one mod provides", cands.Count, "paths"))
        Parallel.ForEach(cands, kv =>
        {
            using var counted = meter.One();
            var provs = kv.Value;
            var copies = new (Provider P, long Size, string? Hash)[provs.Count];
            for (var i = 0; i < provs.Count; i++)
            {
                var p = provs[i];
                long size = -1;
                if (p.Loose)
                    try { size = new FileInfo(p.FullPath).Length; } catch (IOException) { }
                else if (archives.GetOrAdd(p.FullPath, Open).Find(p.Archive!) is { } e)
                    size = e.Compressed ? -2 : e.Size; // a compressed entry's real size is known only once read
                copies[i] = (p, size, null);
            }
            var win = copies[^1];
            string? Hash(int i)
            {
                var c = copies[i];
                if (c.Hash != null) return c.Hash;
                try
                {
                    if (c.P.Loose)
                    {
                        var fi = new FileInfo(c.P.FullPath);
                        return copies[i].Hash = cache.Get(c.P.FullPath, fi.Length, fi.LastWriteTimeUtc.Ticks);
                    }
                    var bsa = archives.GetOrAdd(c.P.FullPath, Open);
                    var entry = bsa.Find(c.P.Archive!);
                    if (entry == null) return null;
                    if (Interlocked.Add(ref spent, entry.Size) > archiveBudget) return null;
                    var bytes = bsa.Read(entry);
                    copies[i].Size = bytes.Length;
                    return copies[i].Hash = Convert.ToHexStringLower(SHA256.HashData(bytes))[..32];
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
            }
            var same = new bool[provs.Count];
            var unknown = false;
            same[^1] = true;
            for (var i = 0; i < provs.Count - 1; i++)
            {
                // two known, different sizes: different, no hashing
                if (copies[i].Size >= 0 && win.Size >= 0 && copies[i].Size != copies[^1].Size) { same[i] = false; continue; }
                var a = Hash(i);
                var b = Hash(provs.Count - 1);
                if (a == null || b == null) { unknown = true; continue; }
                same[i] = a == b;
            }
            var real = Enumerable.Range(0, provs.Count - 1).Any(i => !same[i] && (copies[i].Hash != null || copies[i].Size >= 0 && copies[^1].Size >= 0));
            rows.Add(new ConflictRow(kv.Key, provs[^1].Layer,
                copies.Select((c, i) => new ConflictCopy(c.P.Layer, c.P.Loose, c.P.Loose ? null : Path.GetFileName(c.P.FullPath), c.Size, c.Hash, same[i])).ToList(),
                real, unknown && !real));
        });
        try { cache.SaveIfChanged(); } catch (IOException) { }
        var all = rows.OrderBy(x => x.Path, StringComparer.Ordinal).ToList();
        r.Identical = all.Count(x => !x.Real && !x.Unknown);
        r.Unknown = all.Count(x => x.Unknown);
        r.Rows = all.Where(x => x.Real || x.Unknown).ToList();
        foreach (var row in r.Rows.Where(x => x.Real))
            foreach (var c in row.Copies.Take(row.Copies.Count - 1).Where(c => !c.SameAsWinner).DistinctBy(c => c.Layer))
            {
                // a mod's loose file over its own archive's copy is one mod, two forms
                var key = c.Layer.Equals(row.Winner, StringComparison.OrdinalIgnoreCase) ? $"{row.Winner} (loose over its own archive)" : $"{row.Winner} > {c.Layer}";
                r.Pairs[key] = r.Pairs.GetValueOrDefault(key) + 1;
            }
        if (spent > archiveBudget) r.Notes.Add($"archive budget of {archiveBudget / (1 << 20)} MB used up: {r.Unknown} path(s) not compared (--budget MB to raise it)");
        return r;
    }

    /// <summary>The Which-mod-wins card's counts (M9: conflicts.summary.json beside conflicts.jsonl): paths, how many differ,
    /// identical copies, not compared, and the winner > loser pairs, biggest first. own_archive: a mod's loose file over its
    /// own archive's copy (one mod, two forms).</summary>
    public static System.Text.Json.Nodes.JsonObject Summary(ConflictsResult r, string? under, string? mod, string rowsFile)
    {
        var pairs = new System.Text.Json.Nodes.JsonArray();
        foreach (var (key, n) in r.Pairs.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            const string own = " (loose over its own archive)";
            var split = key.IndexOf(" > ", StringComparison.Ordinal);
            pairs.Add(new System.Text.Json.Nodes.JsonObject
            {
                ["winner"] = key.EndsWith(own) ? key[..^own.Length] : key[..split],
                ["loser"] = key.EndsWith(own) ? key[..^own.Length] : key[(split + 3)..],
                ["own_archive"] = key.EndsWith(own), ["paths"] = n,
            });
        }
        return new System.Text.Json.Nodes.JsonObject
        {
            ["format"] = "concord-conflicts-summary/1", ["taken"] = DateTime.Now.ToString("s"), ["under"] = under, ["mod"] = mod,
            ["paths"] = r.Paths, ["differ"] = r.Rows.Count(x => x.Real), ["identical"] = r.Identical, ["unknown"] = r.Unknown,
            ["mods_involved"] = r.Rows.Where(x => x.Real).SelectMany(x => x.Copies.Select(c => c.Layer)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            ["pairs"] = pairs,
            ["notes"] = new System.Text.Json.Nodes.JsonArray(r.Notes.Select(n => (System.Text.Json.Nodes.JsonNode)n!).ToArray()),
            ["rows_file"] = rowsFile,
        };
    }

    private static Bsa Open(string path) => Bsa.Open(path);
}
