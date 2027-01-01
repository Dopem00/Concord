using System.Collections.Concurrent;
using Concord.Core.Deps;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Extract;

public sealed record ExtractSummary(int Mods, int Extracted, int Cached, int Failed, int Configs, int ConfigKeys,
    int McmMenus, int McmOptions, int SnPackages, int SnActions, int SnPrompts, int SnRuntime, int FnisLists,
    int FnisMissingBehavior, int OarSubmods, int Distributors, List<string> Failures);

/// <summary>What extract-summary.json counts of one mod's catalog, kept in cache\extract-counts.json by fingerprint and
/// extract version so a cached mod is not parsed again for its counts.</summary>
public sealed record CatalogCounts(string Fingerprint, string Version, int Configs, int ConfigKeys, int McmMenus, int McmOptions,
    int SnPackages, int SnActions, int SnPrompts, int SnRuntime, int FnisLists, int FnisMissingBehavior, int OarSubmods, int Distributors)
{
    public static CatalogCounts Of(ModCatalog c) => new(c.Fingerprint, c.ConcordVersion,
        c.Configs.Count, c.Configs.Sum(x => x.KeyCount), c.McmMenus.Count, c.McmMenus.Sum(m => m.Options.Count),
        c.SkyrimNet.Packages.Count, c.SkyrimNet.Actions.Count, c.SkyrimNet.Prompts.Count, c.SkyrimNet.RuntimeRegistrations.Count,
        c.Animations.Count(a => a.Kind == "fnis"), c.Animations.Count(a => a.Kind == "fnis" && a.BehaviorFilePresent == false),
        c.Animations.Count(a => a.Kind == "oar"), c.Distributors.Count);
}

/// <summary>Runs every extractor for every mod. A mod whose effective fingerprint already has a catalog file is skipped
/// (cached). Results: catalog\&lt;mod&gt;\&lt;fingerprint&gt;.json, plus state\extract-summary.json.</summary>
public static class Extractor
{
    public const string Version = "m1.17";

    /// <summary>How many mods another version of Concord read last; 0 = none, or nothing was read yet. Those readings still
    /// serve every command (ModCatalog.Stored covers what they show too much), so nothing refuses to work: status names
    /// extract as the next step, and the window puts it before its next check.</summary>
    public static int ReadByAnother(Workspace ws)
    {
        try { return (Json.Read<Dictionary<string, CatalogCounts>>(Path.Combine(ws.CacheDir, "extract-counts.json")) ?? []).Values.Count(c => c.Version != Version); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return 0; }
    }

    /// <summary>What a player is told then. A list of thousands of mods takes minutes: it says so, and that it can wait.</summary>
    public static string AnotherRead(int mods) =>
        $"Another version of Concord read {(mods == 1 ? "1 of your mods" : $"{mods:N0} of your mods")}. This version finds more in them and hides more passwords, so it reads them once more with 'concord extract'. That happens once and takes a few minutes on a big list. " +
        "You can stop it and go on: every command works with the old readings too, and the next 'concord extract' goes on where it stopped.";

    /// <summary>Tests only: called inside each mod's try block before its extraction (a stop thrown here must end the run,
    /// not be counted as that mod failing).</summary>
    internal static Action<string>? BeforeMod;

    public static ExtractSummary Run(Workspace ws, Profile profile, VirtualData v, DependencyGraph g, InventorySnapshot inv,
        RunLog log, bool force = false)
    {
        var ctx = ExtractContext.Build(v, g);
        log.Info($"translations: {ctx.Translations.Count:N0} keys; scripts known: {ctx.ScriptParents.Count:N0}");
        var events = g.Scripts.GroupBy(s => s.Layer, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.ToList(), StringComparer.OrdinalIgnoreCase);
        int extracted = 0, cached = 0;
        var failures = new ConcurrentBag<string>();
        var results = new ConcurrentDictionary<string, CatalogCounts>(StringComparer.OrdinalIgnoreCase);
        // a cached mod's counts come from cache\extract-counts.json (same fingerprint, same version), not from parsing its
        // whole catalog again: one mod's configs alone can be 600 MB of JSON
        var countsFile = Path.Combine(ws.CacheDir, "extract-counts.json");
        var known = Json.Read<Dictionary<string, CatalogCounts>>(countsFile) ?? [];
        if (known.Values.Count(k => k.Version != Version) is > 0 and var another)
            log.Info($"why this takes longer now: another version of Concord read {another:N0} of these mods. This one finds more in them and hides more passwords, so it reads them again, once after an update");
        var archives = new ConcurrentDictionary<string, Bsa>(StringComparer.OrdinalIgnoreCase);
        // winning top-level scripts per layer, computed once (not once per mod)
        var scriptsByLayer = v.Files
            .Where(kv => kv.Key.StartsWith("scripts/") && kv.Key.EndsWith(".pex") && kv.Key.Count(ch => ch == '/') == 1)
            .GroupBy(kv => kv.Value[^1].Layer, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Select(kv => (Rel: kv.Key, Prov: kv.Value[^1])).ToList(), StringComparer.OrdinalIgnoreCase);

        // progress by work, not by mod count (21 Dec test: the bar was full and said "about 1 s left" for 4 minutes while
        // the last 100 mods, the big ones, took 160 s): each mod weighs its size plus a fixed MB, a cached one counts at
        // once; a heartbeat names the mods still being read when nothing else was said for a while
        var weight = inv.ModsByName.Values.ToDictionary(r => r.Name, Weight, StringComparer.OrdinalIgnoreCase);
        var reading = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        // the count by time (RunLog.Meter); its lines name the mods being read longest
        using (var meter = log.Part("reading mod data", weight.Values.Sum(), "MB").With(() =>
               {
                   var slow = reading.OrderBy(kv => kv.Value).Take(3).Select(kv => $"{kv.Key} ({(Environment.TickCount64 - kv.Value) / 1000} s)").ToList();
                   return slow.Count > 0 ? "now: " + string.Join(", ", slow) : "";
               }))
            Parallel.ForEach(inv.ModsByName.Values, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, rec =>
            {
                try { ExtractOne(rec); }
                finally { reading.TryRemove(rec.Name, out _); meter.Tick(weight.GetValueOrDefault(rec.Name)); }
            });
        log.Info($"all {inv.ModsByName.Count:N0} mods read; adding up the counts");

        void ExtractOne(ModRecord rec)
        {
            var dir = Path.Combine(ws.CatalogDir, rec.Name);
            var file = Path.Combine(dir, rec.EffectiveFingerprint + ".json");
            if (!force && File.Exists(file))
            {
                if (known.TryGetValue(rec.Name, out var k) && k.Fingerprint == rec.EffectiveFingerprint && k.Version == Version)
                { results[rec.Name] = k; Interlocked.Increment(ref cached); return; }
                var c = Json.Read<ModCatalog>(file);
                if (c != null && c.ConcordVersion == Version) { results[rec.Name] = CatalogCounts.Of(c); Interlocked.Increment(ref cached); return; }
            }
            try
            {
                reading[rec.Name] = Environment.TickCount64;
                BeforeMod?.Invoke(rec.Name);
                var cat = ExtractMod(rec.Name, Path.Combine(profile.Instance.ModsDir, rec.Name), rec.EffectiveFingerprint, ctx,
                    events.GetValueOrDefault(rec.Name), scriptsByLayer.GetValueOrDefault(rec.Name) ?? [], archives);
                // keep one extraction per mod; dossiers are rebuilt from it. Feature maps (*.features.json) are judgment
                // and are never deleted here: the current one stays valid, older ones are what "stale" maps are made from.
                if (Directory.Exists(dir))
                    foreach (var old in Directory.GetFiles(dir))
                    {
                        var fileName = Path.GetFileName(old);
                        if (System.Text.RegularExpressions.Regex.IsMatch(fileName, "^[0-9a-f]{32}[.]json$") || fileName.EndsWith(".dossier.md"))
                            File.Delete(old);
                    }
                Json.Write(file, cat);
                results[rec.Name] = CatalogCounts.Of(cat);
                Interlocked.Increment(ref extracted);
            }
            // a stop (the cancel file, M15) is not this mod failing: it ends the run before the summary is written (Grok p329)
            catch (Exception e) when (Cancel.Find(e) == null)
            {
                failures.Add($"{rec.Name}: {e.GetType().Name}: {e.Message}");
            }
        }

        var all = results.Values.ToList();
        var summary = new ExtractSummary(inv.ModsByName.Count, extracted, cached, failures.Count,
            all.Sum(c => c.Configs), all.Sum(c => c.ConfigKeys), all.Sum(c => c.McmMenus), all.Sum(c => c.McmOptions),
            all.Sum(c => c.SnPackages), all.Sum(c => c.SnActions), all.Sum(c => c.SnPrompts), all.Sum(c => c.SnRuntime),
            all.Sum(c => c.FnisLists), all.Sum(c => c.FnisMissingBehavior), all.Sum(c => c.OarSubmods),
            all.Sum(c => c.Distributors), failures.OrderBy(x => x).ToList());
        Json.Write(Path.Combine(ws.StateDir, "extract-summary.json"), summary);
        // only this run's mods: a removed mod's counts go with it
        Json.Write(countsFile, new SortedDictionary<string, CatalogCounts>(results, StringComparer.OrdinalIgnoreCase));
        log.Info($"extract: {extracted} extracted, {cached} cached, {failures.Count} failed");
        return summary;
    }

    /// <summary>A mod's share of extract's work, in MB: its size plus 1 MB for the fixed cost of any mod.</summary>
    internal static long Weight(ModRecord r) => 1 + Math.Max(0, r.Bytes) / (1024 * 1024);

    private static ModCatalog ExtractMod(string mod, string modDir, string fp, ExtractContext ctx,
        List<ScriptSummary>? modScripts, List<(string Rel, Provider Prov)> modWinningScripts, ConcurrentDictionary<string, Bsa> archives)
    {
        var files = ExtractContext.ListOwnFiles(modDir);
        var cat = new ModCatalog { Mod = mod, Fingerprint = fp, Extracted = DateTime.Now.ToString("s"), ConcordVersion = Version };

        // this mod's WINNING scripts (loose, or inside its own archives) - the copies the game actually runs
        var winning = new List<(string Rel, Func<byte[]> Read)>();
        foreach (var (rel, w) in modWinningScripts)
        {
            if (w.Loose) winning.Add((rel, () => File.ReadAllBytes(w.FullPath)));
            else
            {
                var archivePath = w.FullPath;
                var entryPath = w.Archive!;
                winning.Add((rel, () =>
                {
                    var bsa = archives.GetOrAdd(archivePath, Bsa.Open);
                    return bsa.Read(bsa.Find(entryPath)!);
                }));
            }
        }

        cat.Configs = ConfigExtractor.Extract(mod, files, ctx).ToList();
        cat.McmMenus = McmHelperExtractor.Extract(files, ctx).ToList();
        cat.McmMenus.AddRange(SkyUiMcmExtractor.Extract(winning, ctx, cat.McmMenus.ToList()).ToList());

        // scripts that may register SkyrimNet content at runtime: only parse those that mention SkyrimNetApi
        var snScripts = new List<PexScript>();
        if (modScripts != null)
            foreach (var s in modScripts.Where(s => s.Needs.Contains("SkyrimNetApi", StringComparer.OrdinalIgnoreCase)))
            {
                var item = winning.FirstOrDefault(x => Path.GetFileNameWithoutExtension(x.Rel).Equals(s.Name, StringComparison.OrdinalIgnoreCase));
                if (item.Read == null) continue;
                try { snScripts.Add(Pex.Parse(item.Read())); } catch (Exception) { }
            }
        cat.SkyrimNet = SkyrimNetExtractor.Extract(mod, files, snScripts, ctx);
        cat.Animations = AnimationExtractor.Extract(files, ctx).ToList();
        cat.Distributors = DistributorExtractor.Extract(mod, files, ctx).ToList();
        if (modScripts != null)
            cat.ScriptEvents = modScripts.Where(s => s.Listens.Count > 0 || s.Sends.Count > 0)
                .Select(s => new ScriptEvents(s.Name, s.Listens, s.Sends)).ToList();
        cat.SksePlugins = SksePluginExtractor.Extract(files);
        cat.ScriptDocs = ScriptDocExtractor.Extract(files);
        return cat;
    }
}
