using System.Collections.Concurrent;
using System.Security.Cryptography;
using Concord.Core.Formats;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Vfs;

/// <summary>One path more than one layer provides, with each copy's content hash (loose files through the workspace's
/// hash cache, archived ones read from the archive). Real = at least one losing copy differs from the winner;
/// Unknown = a copy could not be compared (archive budget, unreadable). Made = the winner is a tool's result (BodySlide,
/// PGPatcher, ...) over the mods it was made from: meant to win.</summary>
public sealed record ConflictRow(string Path, string Winner, List<ConflictCopy> Copies, bool Real, bool Unknown, bool Made = false);

public sealed record ConflictCopy(string Layer, bool Loose, string? Archive, long Size, string? Hash, bool SameAsWinner);

public sealed class ConflictsResult
{
    public int Paths { get; set; }
    public int Identical { get; set; }
    public int Unknown { get; set; }
    public List<ConflictRow> Rows { get; set; } = [];
    /// <summary>"winner &gt; loser" -> real conflicts between the two.</summary>
    public Dictionary<string, int> Pairs { get; set; } = new();
    /// <summary>Real conflicts: another mod's different copy loses, and the winner is not a tool's result.</summary>
    public int Differ { get; set; }
    /// <summary>Mod -> paths that only this mod has, loose and in its own archive: one mod, two forms, no conflict.</summary>
    public Dictionary<string, int> OwnArchive { get; set; } = new();
    /// <summary>A tool's results -> paths where they stand over the mods they were made from: as intended.</summary>
    public Dictionary<string, int> Made { get; set; } = new();
    public List<string> Notes { get; set; } = [];
}

/// <summary>'concord which --conflicts': the paths several layers provide, keeping only those where the copies differ.
/// A path whose copies are byte-identical (the same file shipped twice, a patch repeating its master's script) is not a
/// conflict. Neither is a mod's loose file over its own archive (the game reads the loose one, as its author packed it), nor
/// a tool's result over the mods it was made from: both are counted apart. Sizes are compared first; equal sizes are hashed (SHA-256). Archive copies are read from the archive, up to a
/// byte budget (default 1 GB a run); beyond it a pair is reported as not compared.</summary>
public static class Conflicts
{
    /// <summary>The folder of a tool's results: "... Output", with a profile's name or a number behind it. "Auto Output
    /// Switch" is a mod.</summary>
    private static readonly System.Text.RegularExpressions.Regex ResultName = new(@"\boutputs?(\s*[-(\[].*|\s*\d+)?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static ConflictsResult Find(Workspace ws, VirtualData v, string? under, string? mod, long archiveBudget = 1L << 30)
    {
        var r = new ConflictsResult();
        var prefix = under != null ? Paths.Norm(under) : null;
        var cands = v.Files.Where(kv => kv.Value.Count > 1 && (prefix == null || kv.Key.StartsWith(prefix)) &&
                                        (mod == null || kv.Value.Any(p => p.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        r.Paths = cands.Count;
        // a tool that leaves a file of its own beside its results is known by it, whatever the folder is called
        var made = ChangeRules.GeneratedMarkers.SelectMany(m => v.Files.GetValueOrDefault(m) ?? []).Where(p => p.Loose).Select(p => p.Layer).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Result(string layer) => layer != VirtualData.GameLayer && layer != VirtualData.OverwriteLayer && (made.Contains(layer) || ResultName.IsMatch(layer));
        var cache = HashCache.Load(ws);
        var archives = new ConcurrentDictionary<string, Bsa>(StringComparer.OrdinalIgnoreCase);
        var spent = 0L;
        // mod -> its loose scripts that differ from its own archive's; a tool's results -> files older than what they hide
        var (looseScripts, oldResults) = (new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase), new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        static DateTime Written(Provider p) => File.GetLastWriteTimeUtc(p.FullPath);
        // Mod Organizer keeps the date an author made a file, so a mod that came after the tool's run is known by the day its
        // file arrived. Those days say nothing once the tool's own file was copied, nor in the game's folder (Steam)
        static bool Newer(Provider p, Provider result)
        {
            var ran = Written(result);
            return Written(p) > ran.AddSeconds(2) ||
                   p.Layer != VirtualData.GameLayer && File.GetCreationTimeUtc(p.FullPath) > ran.AddSeconds(2) && File.GetCreationTimeUtc(result.FullPath) <= ran.AddHours(1);
        }
        var rows = new ConcurrentBag<ConflictRow>();
        using (var meter = RunLog.Counting(null, "comparing the files more than one mod provides", cands.Count, "paths"))
        Parallel.ForEach(cands, kv =>
        {
            using var counted = meter.One();
            var provs = kv.Value;
            // one mod, two forms. A loose file in the game's own folder or in Overwrite is somebody's change, not the author's
            bool Own(int i) => provs[i].Layer.Equals(provs[^1].Layer, StringComparison.OrdinalIgnoreCase) &&
                               !(provs[^1].Loose && !provs[i].Loose && provs[^1].Layer is VirtualData.GameLayer or VirtualData.OverwriteLayer);
            var own = Enumerable.Range(0, provs.Count - 1).All(Own);
            if (own && !(kv.Key.EndsWith(".pex", StringComparison.OrdinalIgnoreCase) && provs[^1].Loose))
            {
                rows.Add(new ConflictRow(kv.Key, provs[^1].Layer, [], false, false));
                return;
            }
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
                        var seen = cache.Get(c.P.FullPath, fi.Length, fi.LastWriteTimeUtc.Ticks);
                        return seen.StartsWith(HashCache.Unseen, StringComparison.Ordinal) ? null : copies[i].Hash = seen;
                    }
                    if (SkyrimNet.SnFiles.IsClosed(c.P.Archive!)) return null;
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
            if (own)
            {
                // a loose script over its own archive: the author's fix, or left over from the version before
                if (Hash(provs.Count - 1) is { } mine && Enumerable.Range(0, provs.Count - 1).Any(i => Hash(i) is { } packed && packed != mine))
                    looseScripts.AddOrUpdate(provs[^1].Layer, 1, (_, n) => n + 1);
                rows.Add(new ConflictRow(kv.Key, provs[^1].Layer, [], false, false));
                return;
            }
            var (same, differs) = (new bool[provs.Count], new bool[provs.Count]);
            var unknown = false;
            same[^1] = true;
            for (var i = 0; i < provs.Count - 1; i++)
            {
                // two known, different sizes: different, no hashing
                if (copies[i].Size >= 0 && win.Size >= 0 && copies[i].Size != copies[^1].Size) { differs[i] = true; continue; }
                var a = Hash(i);
                var b = Hash(provs.Count - 1);
                if (a == null || b == null) { unknown |= !Own(i); continue; }
                (same[i], differs[i]) = (a == b, a != b);
            }
            var real = Enumerable.Range(0, provs.Count - 1).Any(i => differs[i] && !Own(i));
            var result = real && Result(provs[^1].Layer) && Enumerable.Range(0, provs.Count - 1).All(i => same[i] || Own(i) || !Result(provs[i].Layer));
            // the file the tool read is the one that wins below its results: a newer one further down changes nothing.
            // Not compared (same is false too) = it may differ
            var read = result ? Enumerable.Range(0, provs.Count - 1).Last(i => !Own(i) && !Result(provs[i].Layer)) : 0;
            if (result && !same[read] && Newer(provs[read], provs[^1]))
            {
                result = false;
                oldResults.AddOrUpdate(provs[^1].Layer, 1, (_, n) => n + 1);
            }
            rows.Add(new ConflictRow(kv.Key, provs[^1].Layer,
                copies.Select((c, i) => new ConflictCopy(c.P.Layer, c.P.Loose, c.P.Loose ? null : Path.GetFileName(c.P.FullPath), c.Size, c.Hash, same[i])).ToList(),
                real, unknown && !real, result));
        });
        try { cache.SaveIfChanged(); } catch (IOException) { }
        var all = rows.OrderBy(x => x.Path, StringComparer.Ordinal).ToList();
        foreach (var g in all.Where(x => x.Copies.Count == 0).GroupBy(x => x.Winner, StringComparer.OrdinalIgnoreCase)) r.OwnArchive[g.Key] = g.Count();
        foreach (var g in all.Where(x => x.Made).GroupBy(x => x.Winner, StringComparer.OrdinalIgnoreCase)) r.Made[g.Key] = g.Count();
        r.Differ = all.Count(x => x.Real && !x.Made);
        r.Identical = all.Count(x => !x.Real && !x.Unknown && x.Copies.Count > 0);
        r.Unknown = all.Count(x => x.Unknown);
        r.Rows = all.Where(x => x.Real || x.Unknown).ToList();
        foreach (var row in r.Rows.Where(x => x.Real && !x.Made))
            foreach (var c in row.Copies.Take(row.Copies.Count - 1).Where(c => !c.SameAsWinner).DistinctBy(c => c.Layer))
            {
                var own = c.Layer.Equals(row.Winner, StringComparison.OrdinalIgnoreCase);
                if (own && c.Layer is not (VirtualData.GameLayer or VirtualData.OverwriteLayer)) continue;
                var key = own ? $"{row.Winner} (loose over its own archive)" : $"{row.Winner} > {c.Layer}";
                r.Pairs[key] = r.Pairs.GetValueOrDefault(key) + 1;
            }
        static string Mods(ConcurrentDictionary<string, int> of) => string.Join(", ", of.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Take(5).Select(x => $"{x.Key} ({x.Value:N0})")) + (of.Count > 5 ? $" and {of.Count - 5} more" : "");
        if (!oldResults.IsEmpty)
            r.Notes.Add($"Some files a tool made are older than the mod's file they hide: {Mods(oldResults)}. The mod was changed or installed after the tool ran, so the game may show the old look or shape. Run that tool again. They are counted as conflicts.");
        if (!looseScripts.IsEmpty)
            r.Notes.Add($"Some mods have loose scripts that differ from the same scripts in their own archive: {Mods(looseScripts)}. The loose ones win. That is right when the author added them as a fix. " +
                        "It is wrong when they are left over from an older version. If such a mod acts up, install it again and choose Replace, not Merge.");
        if (spent > archiveBudget) r.Notes.Add($"archive budget of {archiveBudget / (1 << 20)} MB used up: {r.Unknown} path(s) not compared (--budget MB to raise it)");
        return r;
    }

    /// <summary>The Which-mod-wins card's counts (M9: conflicts.summary.json beside conflicts.jsonl): paths, how many differ,
    /// identical copies, not compared, and the winner > loser pairs, biggest first. own_archive: a mod's loose files over
    /// its own archive (one mod, two forms). made: a tool's results over the mods they were made from. Neither is in differ.</summary>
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
        System.Text.Json.Nodes.JsonArray Each(Dictionary<string, int> of) => new(of.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(x => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["mod"] = x.Key, ["paths"] = x.Value }).ToArray());
        return new System.Text.Json.Nodes.JsonObject
        {
            ["format"] = "concord-conflicts-summary/1", ["taken"] = DateTime.Now.ToString("s"), ["under"] = under, ["mod"] = mod,
            ["paths"] = r.Paths, ["differ"] = r.Differ, ["identical"] = r.Identical, ["unknown"] = r.Unknown,
            ["own_archive"] = Each(r.OwnArchive), ["made"] = Each(r.Made),
            ["mods_involved"] = r.Rows.Where(x => x.Real && !x.Made).SelectMany(x => x.Copies.Select(c => c.Layer)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            ["pairs"] = pairs,
            ["notes"] = new System.Text.Json.Nodes.JsonArray(r.Notes.Select(n => (System.Text.Json.Nodes.JsonNode)n!).ToArray()),
            ["rows_file"] = rowsFile,
        };
    }

    private static Bsa Open(string path) => Bsa.Open(path);
}
