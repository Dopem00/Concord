using System.Text.RegularExpressions;

namespace Concord.Core.Work;

/// <summary>Which file changes a feature map does NOT rest on (the basis fingerprint leaves them out):
///   noise     - written while playing or by tools: logs, crash dumps, caches, backups, tool state, a plugin's runtime
///               state file (prompt_state.json), shaders a DLL compiles at run time (MuDynamicNormalMap Shader\Compiled)
///   generated - files a patcher regenerates per user inside the mod that ships them (FNIS_aa2.pex and
///               FNISVersionGenerated.pex: "FNIS/Nemesis: patch -> PapyrusCompiler generate", per Dyn FNIS AA functions)
///   settings  - a settings file: its path counts, its values do not (a map names settings; S6 reads their values). The
///               map layer adds the key names from the catalog, so a new or removed setting still counts.
/// Everything else counts as before: a mod's own scripts, plugins, DLLs, data tables, and what overrides its key files -
/// except overrides by generated output (DynDOLOD, Pandora / Nemesis output, AutoSEQ Output, ...), by MO2's overwrite
/// folder, and by a mod holding overwrite's contents ("Overwrite File").</summary>
public static class ChangeRules
{
    private static Regex R(string p) => new(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex Noise = R(
        @"\.(log|dmp|tmp|bak|backup)(\.\d+)?$|\.log\d*$|\.before-[\w.-]+$|^celloffsets/|^shadercache/|(^|/)logs?/|(^|/)cache/|" +
        @"^skse/plugins/.+/compiled/|(^|/|_)state\.json$");

    private static readonly HashSet<string> GeneratedInPlace = new(StringComparer.OrdinalIgnoreCase)
        { "scripts/fnis_aa2.pex", "scripts/fnisversiongenerated.pex" };

    private static readonly HashSet<string> ConfigExts = new(StringComparer.OrdinalIgnoreCase) { ".ini", ".toml", ".json", ".yaml", ".yml" };

    /// <summary>noise | generated | settings | content (rel = Paths.Norm form).</summary>
    public static string Kind(string rel)
    {
        if (Noise.IsMatch(rel)) return "noise";
        if (GeneratedInPlace.Contains(rel)) return "generated";
        if (ConfigExts.Contains(Path.GetExtension(rel)))
        {
            var role = Extract.ConfigRoles.ByPath(rel);
            if (role == "tool-state") return "noise";
            if (role == "settings") return "settings";
        }
        return "content";
    }

    /// <summary>Generated output a tool re-derives (the same names ModProfile marks "generated").</summary>
    public static readonly Regex GeneratedLayerName = R("output");
    /// <summary>Layers whose overrides a map does not rest on: generated output, and overwrite's contents kept as a mod.</summary>
    public static bool RuntimeLayer(string layer) => GeneratedLayerName.IsMatch(layer) || layer.Contains("overwrite", StringComparison.OrdinalIgnoreCase);
    public static readonly HashSet<string> GeneratedPlugins = new(StringComparer.OrdinalIgnoreCase)
        { "dyndolod.esm", "dyndolod.esp", "occlusion.esp", "synthesis.esp", "pgpatcher.esp", "pg_1.esp", "requiem for the indifferent.esp" };
    public static readonly HashSet<string> GeneratedMarkers = new(StringComparer.OrdinalIgnoreCase)
        { "npc_token.json", "parallaxgen_diff.json" };
}
