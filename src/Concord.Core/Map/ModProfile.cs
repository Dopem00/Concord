using System.Text.RegularExpressions;

namespace Concord.Core.Map;

/// <summary>What a mod is, from what it contains. Decides whether Claude has to map it (it has behaviour: scripts,
/// settings, DLLs, quests, AI content, distribution) or whether a one-line summary is the whole feature map (textures,
/// meshes, sounds, plain records, patches, generated output).</summary>
public sealed record ModProfile(string Mod, int Priority, List<string> Kinds, SortedDictionary<string, int> Counts,
    bool NeedsMapping, string Why, string Summary, List<string> Plugins, List<string> TopFolders);

public static class ModProfiler
{
    /// <summary>Output of a generator tool: never mapped or patched by hand - its tool re-derives it. Only real OUTPUT
    /// counts: a mod that merely names a generator (DynDOLOD Resources, a DynDOLOD DLL, the PGPatcher tool itself) is an
    /// input or a runtime mod and is profiled by its content like any other.</summary>
    private static readonly Regex GeneratedName = Work.ChangeRules.GeneratedLayerName;

    /// <summary>Files only generator output contains: plugins at the top level, marker files anywhere.</summary>
    private static readonly HashSet<string> GeneratedPlugins = Work.ChangeRules.GeneratedPlugins;
    private static readonly HashSet<string> GeneratedMarkers = Work.ChangeRules.GeneratedMarkers;

    /// <summary>Record types whose presence means behaviour Claude must read (quests, dialogue, magic, AI packages...).</summary>
    private static readonly HashSet<string> BehaviourTypes = new(StringComparer.Ordinal)
    {
        "Quest", "DialogTopic", "DialogResponses", "Scene", "Package", "Spell", "MagicEffect", "Perk", "Message",
        "GlobalInt", "GlobalShort", "GlobalFloat", "Faction", "Shout", "WordOfPower", "Enchantment", "ObjectEffect",
        "Ingestible", "Projectile", "Explosion", "Hazard", "StoryManagerQuestNode", "StoryManagerBranchNode",
    };

    public static string Category(string rel)
    {
        var ext = Path.GetExtension(rel);
        var top = rel.Contains('/') ? rel[..rel.IndexOf('/')] : "";
        if (top == "" && ext is ".esp" or ".esm" or ".esl") return "plugin";
        if (top == "" && ext is ".bsa" or ".ba2") return "archive";
        if (rel.StartsWith("skse/plugins/skyrimnet/")) return "skyrimnet";
        if (rel.StartsWith("skse/plugins/") && ext == ".dll") return "dll";
        if (rel.StartsWith("skse/plugins/skypatcher/") || rel.EndsWith("_distr.ini") || rel.EndsWith("_kid.ini") ||
            rel.EndsWith("_swap.ini") || rel.EndsWith("_flm.ini")) return "distributor";
        if (top == "scripts" && ext == ".pex" && rel.Count(c => c == '/') == 1) return "script";
        if (ext == ".psc") return "script-source";
        if (rel.StartsWith("mcm/")) return "mcm";
        if (rel.StartsWith("interface/translations/")) return "translation";
        if (top == "interface") return "ui";
        if (rel.Contains("/facegendata/")) return "facegen";
        if (top == "meshes" && rel.Contains("/animations/") && (ext == ".hkx" || ext == ".txt" || ext == ".json")) return "animation";
        if (top == "meshes" && rel.Contains("/behaviors") && ext == ".hkx") return "behavior";
        if (top == "meshes" || ext is ".nif" or ".tri" or ".btr" or ".bto" or ".btt") return "mesh";
        if (top == "textures" || ext is ".dds") return "texture";
        if (top == "sound" || top == "music" || ext is ".wav" or ".xwm" or ".fuz" or ".lip") return "audio";
        if (top == "calientetools") return "bodyslide";
        if (top == "seq") return "seq";
        if (rel.StartsWith("skse/plugins/") && ext is ".ini" or ".json" or ".toml" or ".yaml" or ".yml" or ".txt") return "skse-config";
        if (top == "skse") return "skse-other";
        if (top == "root") return "root";
        if (top == "" && ext is ".ini" or ".json" or ".toml") return "config";
        if (top is "fomod" or "docs" or "readme" || ext is ".md" or ".pdf" or ".url" or ".htm" or ".html" || top == "" && ext == ".txt")
            return "docs";
        if (top == "source" || rel.StartsWith("scripts/source/")) return "script-source";
        return "other";
    }

    /// <summary>The mod's profile, made once per map context (tiers, status, controls and facts all ask for it).</summary>
    public static ModProfile Profile(MapContext ctx, string mod) => ctx.Profiles.GetOrAdd(mod, m => Build(ctx, m));

    private static ModProfile Build(MapContext ctx, string mod)
    {
        var rec = ctx.Inventory.ModsByName[mod];
        var files = ctx.FilesByMod.GetValueOrDefault(mod) ?? [];
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (rel, _, _) in files) counts[Category(rel)] = counts.GetValueOrDefault(Category(rel)) + 1;
        var plugins = ctx.PluginsOf(mod).ToList();
        var census = plugins.Select(p => ctx.Census.GetValueOrDefault(p)).OfType<Extract.PluginCensus>().ToList();
        var cat = ctx.Catalogs.GetValueOrDefault(mod);
        var winningScripts = files.Count(f => f.Wins && Category(f.Rel) == "script");
        // SexLab animation-pack registrations (SLAnims\json) are content, not settings
        var configKeys = cat?.Configs.Where(c => c.Wins && !c.Path.StartsWith("slanims/")).Sum(c => c.KeyCount) ?? 0;
        var slal = cat?.Configs.Count(c => c.Path.StartsWith("slanims/")) ?? 0;
        var menus = cat?.McmMenus.Count ?? 0;
        var sn = cat == null ? 0 : cat.SkyrimNet.Actions.Count + cat.SkyrimNet.Prompts.Count + cat.SkyrimNet.RuntimeRegistrations.Count + cat.SkyrimNet.Packages.Count;
        var distributors = cat?.Distributors.Count ?? 0;
        var animSets = cat?.Animations.Count ?? 0;
        var byPlugin = ctx.AttachmentsByPlugin; // read for every mod: without records this throws, as the list did
        var attachments = plugins.Distinct(StringComparer.OrdinalIgnoreCase).Sum(p => byPlugin.GetValueOrDefault(p));
        var behaviourRecords = census.Sum(c => c.Defined.Where(kv => BehaviourTypes.Contains(kv.Key)).Sum(kv => kv.Value) +
                                               c.Overrides.Where(kv => BehaviourTypes.Contains(kv.Key)).Sum(kv => kv.Value));
        var defined = census.Sum(c => c.DefinedTotal);
        var overrides = census.Sum(c => c.OverridesTotal);
        var dependents = ctx.DependentsByMod.GetValueOrDefault(mod);

        var kinds = new List<string>();
        var generated = GeneratedName.IsMatch(mod) ||
                        files.Any(f => !f.Rel.Contains('/') && GeneratedPlugins.Contains(f.Rel) || GeneratedMarkers.Contains(Path.GetFileName(f.Rel)));
        if (generated) kinds.Add("generated");
        if (counts.GetValueOrDefault("dll") > 0) kinds.Add("skse-plugin");
        if (winningScripts > 0) kinds.Add("scripts");
        if (menus > 0) kinds.Add("mcm");
        if (configKeys > 0) kinds.Add("configs");
        if (sn > 0) kinds.Add("skyrimnet");
        if (distributors > 0) kinds.Add("distributor");
        if (animSets > 0 || slal > 0 || counts.GetValueOrDefault("animation") > 0) kinds.Add("animations");
        if (plugins.Count > 0)
        {
            if (defined == 0 && overrides > 0) kinds.Add("patch");
            else if (behaviourRecords > 0) kinds.Add("plugin-behaviour");
            else if (defined > 0) kinds.Add("plugin-content");
        }
        if (dependents >= 3) kinds.Add("framework");
        foreach (var (c, k) in new[] { ("texture", "textures"), ("mesh", "meshes"), ("audio", "audio"), ("bodyslide", "bodyslide"),
                     ("facegen", "facegen"), ("ui", "ui"), ("seq", "seq"), ("root", "root-files") })
            if (counts.GetValueOrDefault(c) > 0) kinds.Add(k);
        if (kinds.Count == 0) kinds.Add(files.Count == 0 ? "empty" : "other");

        string why;
        bool needs;
        if (generated) { needs = false; why = "generated output: its tool re-derives it"; }
        else if (counts.GetValueOrDefault("dll") > 0) { needs = true; why = "SKSE plugin"; }
        else if (menus > 0) { needs = true; why = "has settings menus"; }
        else if (sn > 0) { needs = true; why = "SkyrimNet content"; }
        else if (distributors > 0) { needs = true; why = "distributes forms at runtime"; }
        else if (winningScripts > 0 && (attachments > 0 || behaviourRecords > 0)) { needs = true; why = "scripted behaviour"; }
        else if (behaviourRecords > 0) { needs = true; why = "quests / dialogue / magic records"; }
        else if (configKeys > 0) { needs = true; why = "configuration files"; }
        else if (winningScripts > 0) { needs = true; why = "scripts (library or replacements)"; }
        else { needs = false; why = "content without behaviour (assets, records, patches)"; }

        var tops = files.Select(f => f.Rel.Split('/')).Where(p => p.Length > 2)
            .GroupBy(p => p[0] + "/" + p[1]).OrderByDescending(g => g.Count()).Take(6)
            .Select(g => $"{g.Key} ({g.Count():N0})").ToList();
        var parts = new List<string>();
        if (generated) parts.Add("generated output");
        foreach (var (c, label) in new[] { ("texture", "textures"), ("mesh", "meshes"), ("animation", "animation files"), ("audio", "sounds"),
                     ("bodyslide", "BodySlide files"), ("facegen", "FaceGen files"), ("ui", "interface files"), ("seq", "SEQ files") })
            if (counts.GetValueOrDefault(c) is var n and > 0) parts.Add($"{n:N0} {label}");
        if (defined > 0) parts.Add("defines " + string.Join(", ", census.SelectMany(c => c.Defined).GroupBy(kv => kv.Key)
            .Select(g => (g.Key, N: g.Sum(kv => kv.Value))).OrderByDescending(x => x.N).Take(6).Select(x => $"{x.N} {x.Key}")));
        if (overrides > 0) parts.Add("overrides " + string.Join(", ", census.SelectMany(c => c.Overrides).GroupBy(kv => kv.Key)
            .Select(g => (g.Key, N: g.Sum(kv => kv.Value))).OrderByDescending(x => x.N).Take(6).Select(x => $"{x.N} {x.Key}")));
        var wins = files.Count(f => f.Wins);
        if (files.Count > 0) parts.Add($"wins {wins:N0} of {files.Count:N0} files");
        return new ModProfile(mod, rec.Priority, kinds, counts, needs, why, string.Join("; ", parts), plugins, tops);
    }
}
