using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Work;

/// <summary>One mod's identity for change detection.
/// OwnFingerprint: its own files (key files by content, the rest by size + time).
/// EffectiveFingerprint: own + which of its KEY files lose to another layer, and to what. A patch that overrides one of
/// its scripts changes the effective fingerprint even though the mod's own files did not change.
/// BasisFingerprint: what a feature map rests on (ChangeRules): the effective fingerprint without logs, caches, backups,
/// files a patcher regenerates, settings values, and overrides by generated output or the overwrite folder.</summary>
public sealed record ModRecord(
    string Name,
    int Priority,
    string? Version,
    string? NexusId,
    string? InstallationFile,
    int Files,
    int KeyFiles,
    long Bytes,
    List<string> Plugins,
    List<string> Archives,
    int OverriddenKeyFiles,
    string OwnFingerprint,
    string EffectiveFingerprint,
    string? BasisFingerprint = null,
    string? MedianFileDate = null);

public sealed record InventorySnapshot(string Profile, string Taken, int Mods, int Paths, int Archives,
    Dictionary<string, ModRecord> ModsByName, List<string> Warnings);

public sealed record ChangeReport(List<string> New, List<string> Removed, List<string> Changed, List<string> PatchedOnly,
    List<string> Unchanged)
{
    /// <summary>Changed or patched-only mods whose basis fingerprint did not move: only logs, caches, settings values,
    /// regenerated files or generated overrides changed - their maps stay current.</summary>
    public List<string> SameBasis { get; init; } = [];
}

/// <summary>Builds the inventory (every enabled mod with its fingerprints) and compares it with the previous run.</summary>
public static class Inventory
{
    public static InventorySnapshot Take(Profile profile, VirtualData vdata, HashCache cache, RunLog log)
    {
        var mods = profile.EnabledModsLowToHigh();
        var prio = profile.ModList().ToDictionary(m => m.Name, m => m.Priority, StringComparer.OrdinalIgnoreCase);
        var result = new System.Collections.Concurrent.ConcurrentDictionary<string, Scan>(StringComparer.OrdinalIgnoreCase);
        if (cache.Known == 0)
            log.Info($"first run: every plugin, script and archive of {mods.Count} mods is hashed once - minutes on a big list; later runs reuse the hashes");
        // size and time of every file as they are now, not as they were when the virtual Data folder was built
        var listed = FileIndex.List(VirtualData.IndexCacheDir, [.. mods.Select(m => Path.Combine(profile.Instance.ModsDir, m))]);
        // one mod at a time per thread (no buffering): a few huge mods (texture packs, generated outputs) must not end up
        // queued behind each other on one thread
        var work = System.Collections.Concurrent.Partitioner.Create(Enumerable.Range(0, mods.Count), System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering);
        // the count by time (RunLog.Meter), not every quarter of the list: 4 lines in a 4,225-mod part left the window's
        // bar near full and its estimate at "about 1 s" for minutes (22 Dec)
        using (var meter = log.Part("fingerprinting mods", mods.Count, "mods").With(() => $"{cache.Misses:N0} files hashed so far"))
            Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, i =>
            {
                var mod = mods[i];
                if (listed[i] is { } files) result[mod] = Fingerprint(mod, files, prio.GetValueOrDefault(mod), vdata, cache);
                meter.Tick();
            });
        log.Info($"fingerprinted {result.Count} mods (hash cache: {cache.Hits:N0} reused, {cache.Misses:N0} hashed)");
        // overrides by these layers do not count in the basis: a tool re-derives them, or the game / a tool wrote them
        var generated = result.Values.Where(s => s.GeneratedMarker || ChangeRules.RuntimeLayer(s.Rec.Name))
            .Select(s => s.Rec.Name).Append(VirtualData.OverwriteLayer).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // in priority order (low -> high), never the concurrent dictionary's: every later stage walks the mods in this
        // order, and dossier ids (X1, R3 ...) are numbered by it - they must not change from one run to the next
        var ordered = new Dictionary<string, ModRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
            if (result.TryGetValue(mod, out var s)) ordered[mod] = s.Rec with { BasisFingerprint = Basis(s, generated) };
        return new InventorySnapshot(profile.Name, DateTime.Now.ToString("s"), ordered.Count, vdata.Files.Count,
            vdata.LoadedArchives.Count, ordered, vdata.Warnings);
    }

    private sealed record Scan(ModRecord Rec, List<string> BasisOwn, List<(string Rel, string Layer, string Hash)> Lost, bool GeneratedMarker);

    /// <summary>Bumped when ChangeRules change: an older basis then never matches, so no map is carried by a rule it
    /// was not judged by.</summary>
    private const string BasisVersion = "basis-1";

    private static string Basis(Scan s, HashSet<string> generatedLayers)
    {
        var lost = new List<string>();
        foreach (var (rel, layer, hash) in s.Lost)
        {
            if (generatedLayers.Contains(layer)) continue;
            switch (ChangeRules.Kind(rel))
            {
                case "noise" or "generated": continue;
                case "settings": lost.Add($"{rel}->{layer}"); break;
                default: lost.Add($"{rel}->{layer}|{hash}"); break;
            }
        }
        lost.Sort(StringComparer.Ordinal);
        return Hashing.Lines(s.BasisOwn.Prepend(BasisVersion).Concat(lost));
    }

    private static Scan Fingerprint(string mod, FolderFiles list, int priority, VirtualData vdata, HashCache cache)
    {
        var own = new List<string>();
        var basis = new List<string>();
        var lost = new List<string>();
        var lostBy = new List<(string, string, string)>();
        var generatedMarker = false;
        var plugins = new List<string>();
        var archives = new List<string>();
        int files = 0, key = 0, overridden = 0;
        long bytes = 0;
        var dates = new List<DateTime>();
        // the listing carries size and date already (no second call per file)
        for (var folder = 0; folder < list.Folders.Length; folder++)
        for (var f = list.First[folder]; f < list.First[folder + 1]; f++)
        {
            var (name, size, time) = (list.Name(f), list.Size(f), list.TimeUtc(f));
            var rel = Paths.Norm(list.Rel(folder, f));
            // MO2's meta.ini (any depth) and what the game or a tool writes while playing (logs, runtime state: ChangeRules
            // noise / generated) never change a mod: a play session must not send the user to extract again
            if (rel == "meta.ini" || rel.EndsWith("/meta.ini", StringComparison.Ordinal)) continue;
            if (ChangeRules.Kind(rel) is "noise" or "generated") continue;
            files++;
            bytes += size;
            dates.Add(time.ToLocalTime());
            var isKey = Hashing.IsKeyFile(name);
            if (isKey)
            {
                key++;
                var h = cache.Get(list.FullPath(folder, f), size, time.Ticks);
                own.Add($"{rel}|{size}|{h}");
                AddBasis($"{rel}|{size}|{h}");
                // does this key file lose to another layer?
                var win = vdata.Winner(rel);
                if (win != null && win.Loose && !string.Equals(win.Layer, mod, StringComparison.OrdinalIgnoreCase))
                {
                    overridden++;
                    var wfi = new FileInfo(win.FullPath);
                    var wh = wfi.Exists ? cache.Get(win.FullPath, wfi.Length, wfi.LastWriteTimeUtc.Ticks) : "missing";
                    lost.Add($"{rel}->{win.Layer}|{wh}");
                    lostBy.Add((rel, win.Layer, wh));
                }
            }
            else
            {
                own.Add($"{rel}|{size}|t{time.Ticks}");
                AddBasis($"{rel}|{size}|t{time.Ticks}");
            }
            if (!rel.Contains('/') && ChangeRules.GeneratedPlugins.Contains(rel) || ChangeRules.GeneratedMarkers.Contains(Path.GetFileName(rel)))
                generatedMarker = true;

            void AddBasis(string line)
            {
                switch (ChangeRules.Kind(rel))
                {
                    case "noise" or "generated": break;
                    case "settings": basis.Add(rel + "|settings"); break;
                    default: basis.Add(line); break;
                }
            }
            if (!rel.Contains('/'))
            {
                if (EspHeader.IsPlugin(rel)) plugins.Add(name);
                else if (rel.EndsWith(".bsa")) archives.Add(name);
            }
        }
        own.Sort(StringComparer.Ordinal);
        basis.Sort(StringComparer.Ordinal);
        lost.Sort(StringComparer.Ordinal);
        var ownFp = Hashing.Lines(own);
        var effFp = lost.Count == 0 ? ownFp : Hashing.Lines(lost.Prepend(ownFp));
        var meta = ModMeta.Read(list.Root);
        plugins.Sort(StringComparer.OrdinalIgnoreCase);
        archives.Sort(StringComparer.OrdinalIgnoreCase);
        // the MEDIAN file date (the ranking facts read it): the newest only says when someone last touched one file
        dates.Sort();
        var median = dates.Count > 0 ? dates[dates.Count / 2].ToString("yyyy-MM-dd") : null;
        return new Scan(new ModRecord(mod, priority, meta.Version, meta.ModId, meta.InstallationFile, files, key, bytes, plugins,
            archives, overridden, ownFp, effFp, MedianFileDate: median), basis, lostBy, generatedMarker);
    }

    /// <summary>Compare with the previous snapshot. Changed = own files changed; PatchedOnly = only what overrides it changed.</summary>
    public static ChangeReport Compare(InventorySnapshot? before, InventorySnapshot now)
    {
        var prev = before?.ModsByName ?? new Dictionary<string, ModRecord>(StringComparer.OrdinalIgnoreCase);
        var r = new ChangeReport([], [], [], [], []);
        foreach (var (name, rec) in now.ModsByName)
        {
            if (!prev.TryGetValue(name, out var old)) { r.New.Add(name); continue; }
            else if (old.OwnFingerprint != rec.OwnFingerprint) r.Changed.Add(name);
            else if (old.EffectiveFingerprint != rec.EffectiveFingerprint) r.PatchedOnly.Add(name);
            else { r.Unchanged.Add(name); continue; }
            if (old.BasisFingerprint != null && old.BasisFingerprint == rec.BasisFingerprint) r.SameBasis.Add(name);
        }
        foreach (var name in prev.Keys)
            if (!now.ModsByName.ContainsKey(name)) r.Removed.Add(name);
        foreach (var l in new[] { r.New, r.Removed, r.Changed, r.PatchedOnly, r.Unchanged, r.SameBasis }) l.Sort(StringComparer.OrdinalIgnoreCase);
        return r;
    }
}
