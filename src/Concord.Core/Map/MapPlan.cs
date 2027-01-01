namespace Concord.Core.Map;

/// <summary>One batch of mods for one drafter (M10 parallel drafting). Tier "deep" when any member is deep (draft with
/// the stronger model), "recheck" for library maps to re-check (wave 1, light model), else "light". Batches of one wave run side by side; a wave starts when the waves before it are
/// stored. ReadFirst = maps the batch links to that exist when it starts (stored ones and earlier waves'): the drafter
/// reads them, so a parallel run keeps the cross-mod view a single session would have.</summary>
public sealed record PlanBatch(int Number, string Tier, int Wave, List<string> Mods, int DossierTokens, List<string> ReadFirst, string Why);

public static class MapPlan
{
    /// <summary>Batches for every deep / light mod that still needs a map.
    ///   Hubs - mods 3+ queued mods need (frameworks, libraries) - go first, by dependency level (a hub that needs another
    ///   hub waits one wave), so every later batch can read their maps.
    ///   The rest cluster only through links that are not to a hub (otherwise one library would glue the whole list into a
    ///   single chain); a cluster stays in one batch while it fits, else it is split in dependency order over waves.
    ///   Size: at most maxMods mods and maxTokens dossier tokens per batch; a bigger mod gets a batch of its own.</summary>
    public static List<PlanBatch> Build(MapContext ctx, IReadOnlyDictionary<string, MapTier> tiers, Func<string, bool> needsMap,
        int maxMods = 6, int maxTokens = 90_000)
    {
        var cmp = StringComparer.OrdinalIgnoreCase;
        var queue = tiers.Values.Where(t => t.Tier is "deep" or "light" && needsMap(t.Mod)).Select(t => t.Mod).ToHashSet(cmp);
        // library maps to re-check: their own batches in the first wave (small jobs, nothing waits on a full map)
        var recheck = tiers.Values.Where(t => t.Tier == "recheck" && needsMap(t.Mod)).Select(t => t.Mod).OrderBy(m => m, cmp).ToList();
        var tokens = queue.ToDictionary(m => m, m => Dossier.Build(ctx, m, new Dossier.Options(Full: true)).Length / 4, cmp);
        var links = ctx.Edges.Where(e => e.Kind is "script" or "master" or "modevent" && !e.From.Equals(e.To, StringComparison.OrdinalIgnoreCase)).ToList();
        // needs[m] = mods m uses (masters, scripts) or listens to; for a mod event the listener is From, the sender To
        var needs = queue.ToDictionary(m => m, m => links.Where(e => e.From.Equals(m, StringComparison.OrdinalIgnoreCase) && queue.Contains(e.To))
            .Select(e => e.To).ToHashSet(cmp), cmp);
        var neededBy = queue.ToDictionary(m => m, m => queue.Count(o => needs[o].Contains(m)), cmp);
        bool Deep(string m) => tiers[m].Tier == "deep";

        var hubs = queue.Where(m => neededBy[m] >= 3).ToHashSet(cmp);
        // hub level: 1 + the deepest hub it needs (cycles broken by the visiting set)
        var level = new Dictionary<string, int>(cmp);
        int Level(string h, HashSet<string> visiting)
        {
            if (level.TryGetValue(h, out var l)) return l;
            if (!visiting.Add(h)) return 1;
            var below = needs[h].Where(hubs.Contains).Select(x => Level(x, visiting)).DefaultIfEmpty(0).Max();
            visiting.Remove(h);
            return level[h] = below + 1;
        }
        foreach (var h in hubs) Level(h, new HashSet<string>(cmp));
        // at most three waves in all: base libraries, the frameworks built on them, then everything else. Deeper chains
        // (a framework on a framework on a framework) would serialise the run for little gain - the dossier already
        // names what a framework uses.
        foreach (var h in hubs) level[h] = Math.Min(level[h], 2);
        var hubWaves = hubs.Count == 0 ? 0 : level.Values.Max();

        var batches = new List<(List<string> Mods, int Wave, string Why)>();
        void Pack(IEnumerable<IReadOnlyList<string>> groups, int wave, string why)
        {
            var open = new List<string>();
            void Close() { if (open.Count > 0) batches.Add((open, wave, why)); open = []; }
            foreach (var g in groups)
            {
                var size = g.Sum(m => tokens[m]);
                if (g.Count == 1 && size >= maxTokens) { batches.Add(([g[0]], wave, "one big mod")); continue; }
                if (g.Count <= maxMods && size <= maxTokens)
                {
                    if (open.Count + g.Count > maxMods || open.Sum(m => tokens[m]) + size > maxTokens) Close();
                    open.AddRange(g);
                    continue;
                }
                // a group too big for one batch: consecutive parts in dependency order, same wave (rare outside hubs)
                Close();
                foreach (var m in g)
                {
                    if (open.Count > 0 && (open.Count >= maxMods || open.Sum(x => tokens[x]) + tokens[m] > maxTokens)) Close();
                    open.Add(m);
                }
                Close();
            }
            Close();
        }

        // hubs, level by level (hubs of one level that use each other share a batch where they fit)
        for (var l = 1; l <= hubWaves; l++)
            Pack(hubs.Where(h => level[h] == l).OrderByDescending(h => neededBy[h]).ThenBy(h => h, cmp).Select(h => (IReadOnlyList<string>)[h]), l,
                $"framework level {l} (others read its map)");

        // the rest: clusters through non-hub links only, after the hubs they need
        var rest = queue.Where(m => !hubs.Contains(m)).ToHashSet(cmp);
        var parent = rest.ToDictionary(m => m, m => m, cmp);
        string Find(string m) { while (!parent[m].Equals(m, StringComparison.OrdinalIgnoreCase)) m = parent[m] = parent[parent[m]]; return m; }
        foreach (var e in links.Where(e => rest.Contains(e.From) && rest.Contains(e.To)))
        {
            var (a, b) = (Find(e.From), Find(e.To));
            if (!a.Equals(b, StringComparison.OrdinalIgnoreCase)) parent[a] = b;
        }
        var clusters = rest.GroupBy(Find, cmp)
            .Select(g => (IReadOnlyList<string>)g.OrderByDescending(m => neededBy[m]).ThenByDescending(Deep).ThenBy(m => m, cmp).ToList())
            .ToList();
        int WaveOf(IReadOnlyList<string> c) => c.SelectMany(m => needs[m]).Any(hubs.Contains) ? hubWaves + 1 : 1;
        foreach (var g in clusters.GroupBy(WaveOf).OrderBy(g => g.Key))
            Pack(g.OrderByDescending(c => c.Any(Deep)).ThenByDescending(c => c.Count), g.Key, "mods and linked groups (after the frameworks they use)");

        foreach (var chunk in recheck.Chunk(Math.Max(1, maxMods)))
            batches.Add((chunk.ToList(), 1, "library maps: re-check only what differs in this list"));

        // what each batch reads first: linked maps that exist when it starts
        var mapped = ctx.Inventory.ModsByName.Keys.Where(m => !needsMap(m) && tiers.TryGetValue(m, out var t) && t.Tier is "deep" or "light" or "recheck").ToHashSet(cmp);
        var waveOf = batches.SelectMany(b => b.Mods.Select(m => (m, b.Wave))).ToDictionary(x => x.m, x => x.Wave, cmp);
        var result = new List<PlanBatch>();
        var n = 0;
        foreach (var (mods, wave, why) in batches.OrderBy(b => b.Wave))
        {
            var inBatch = mods.ToHashSet(cmp);
            var linked = links.Where(e => inBatch.Contains(e.From) || inBatch.Contains(e.To))
                .Select(e => inBatch.Contains(e.From) ? e.To : e.From)
                .Where(o => !inBatch.Contains(o) && (mapped.Contains(o) || waveOf.TryGetValue(o, out var w) && w < wave))
                .Distinct(cmp).OrderBy(o => o, cmp).ToList();
            var tier = mods.All(recheck.Contains) ? "recheck" : mods.Any(Deep) ? "deep" : "light";
            result.Add(new PlanBatch(++n, tier, wave, mods, mods.Sum(m => tokens.GetValueOrDefault(m)), linked, why));
        }
        return result;
    }
}
