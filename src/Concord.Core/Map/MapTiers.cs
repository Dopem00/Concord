using Concord.Core.Extract;
using Concord.Core.Util;

namespace Concord.Core.Map;

/// <summary>How a mod is mapped (M10 "map less"):
///   deep  - a framework, a top candidate of an exclusive job, or SkyrimNet content: full map, full review;
///   light - other mods with behaviour: features, jobs, triggers and controls; entry points / hand-offs only when the
///           dossier names them; a lighter review;
///   code  - Concord maps it without a model: an SKSE plugin with no menu, a settings preset, a distributor-only mod -
///           when no job's scan names it (a job candidate always goes to a model);
///   auto  - no behaviour at all (assets, plain records, patches, generated output);
///   recheck - the map library has this mod (state\library-match.json, partial or variant): only the features resting on
///           what differs in this list are re-checked (staging\library\&lt;mod&gt;.md says which).</summary>
public sealed record MapTier(string Mod, string Tier, string Why);

public static class MapTiers
{
    /// <summary>Jobs whose scan hits do not make a mod worth a model on their own (every distributor names "distribution").</summary>
    private static readonly HashSet<string> GenericJobs = new(StringComparer.OrdinalIgnoreCase) { "distribution", "debug_logging", "hotkeys", "notifications", "hud" };

    /// <summary>Kinds a code-mapped mod may have besides its runtime part (assets and plain content around it).</summary>
    private static readonly HashSet<string> PassiveKinds = new(StringComparer.OrdinalIgnoreCase)
        { "textures", "meshes", "audio", "bodyslide", "facegen", "root-files", "plugin-content", "patch", "ui" };

    public static Dictionary<string, MapTier> Compute(MapContext ctx, IReadOnlyList<JobRule> jobs)
    {
        var scan = Json.Read<List<JobScanResult>>(Path.Combine(ctx.Ws.StateDir, "jobs-scan.json")) ?? [];
        var exclusive = jobs.Where(j => j.Exclusive).Select(j => j.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // the same key mods the budget estimate counts: the top 3 scan candidates of each exclusive job
        var key = scan.Where(s => exclusive.Contains(s.Job)).SelectMany(s => s.Real().Take(3).Select(c => c.Mod))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // any hit of a non-generic job, however weak, keeps a mod with a model: a code map tags no job, and a weak hit is
        // often the only sign of an exclusive one (a modesty spell handed out by SPID, a wetness DLL)
        var candidate = scan.Where(s => !GenericJobs.Contains(s.Job)).SelectMany(s => s.Candidates.Where(c => c.Score > 0).Select(c => (s.Job, c.Mod)))
            .GroupBy(x => x.Mod, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Select(x => x.Job).Distinct().ToList(), StringComparer.OrdinalIgnoreCase);
        // library matches for the mods' current fingerprints (an older match is ignored)
        var library = (Json.Read<List<LibraryMatch>>(Path.Combine(ctx.Ws.StateDir, "library-match.json")) ?? [])
            .Where(m => m.Verdict is "partial" or "variant" && ctx.Inventory.ModsByName.TryGetValue(m.Mod, out var r) && r.EffectiveFingerprint == m.Fingerprint)
            .ToDictionary(m => m.Mod, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, MapTier>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in ctx.Inventory.ModsByName.Keys)
        {
            var p = ModProfiler.Profile(ctx, mod);
            if (p.NeedsMapping && library.TryGetValue(mod, out var lm))
            {
                result[mod] = new(mod, "recheck", $"library map ({lm.Verdict}): {lm.Recheck.Count} of {lm.Recheck.Count + lm.Reused.Count} features to re-check, " +
                                                  $"{lm.Unattributed.Count} other change(s)");
                continue;
            }
            var cat = ctx.Catalogs.GetValueOrDefault(mod);
            if (!p.NeedsMapping) { result[mod] = new(mod, "auto", p.Why); continue; }
            if (p.Kinds.Contains("framework")) { result[mod] = new(mod, "deep", "framework (3+ mods use it)"); continue; }
            if (key.Contains(mod)) { result[mod] = new(mod, "deep", "top candidate of an exclusive job"); continue; }
            if (p.Kinds.Contains("skyrimnet")) { result[mod] = new(mod, "deep", "SkyrimNet content"); continue; }
            if (candidate.TryGetValue(mod, out var hitJobs)) { result[mod] = new(mod, "light", "job scan names it: " + string.Join(", ", hitJobs.Take(4))); continue; }
            if (CodeKind(p, cat) is { } kind) { result[mod] = new(mod, "code", kind); continue; }
            result[mod] = new(mod, "light", p.Why);
        }
        return result;
    }

    /// <summary>The code-mappable shape of a mod, or null: an SKSE plugin with no menu framework (and nothing else with
    /// behaviour), a settings preset (config files only), or a distributor-only mod.</summary>
    public static string? CodeKind(ModProfile p, ModCatalog? cat)
    {
        var active = p.Kinds.Where(k => !PassiveKinds.Contains(k)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (active.SetEquals(["skse-plugin"]) || active.SetEquals(["skse-plugin", "configs"]))
            return cat?.SksePlugins.Any(d => d.Frameworks.Count > 0) == true ? null : "SKSE plugin without a menu";
        if (active.SetEquals(["configs"])) return "settings preset (config files only)";
        if (active.SetEquals(["distributor"])) return "distributor files only";
        return null;
    }
}
