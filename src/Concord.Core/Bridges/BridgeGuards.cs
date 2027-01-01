using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Concord.Core.Bridges;

/// <summary>A guard preset (rules\bridge-guards.yaml): SkyrimNet eligibility conditions (the model is not offered the
/// action) and a Papyrus expression re-checked when the action runs.</summary>
public sealed class BridgeGuard
{
    public string Why { get; set; } = "";
    public List<BridgeCondition> Conditions { get; set; } = [];
    /// <summary>A boolean Papyrus expression that must be true; {speaker} and {player} are the actors.</summary>
    public string? Papyrus { get; set; }
    /// <summary>Non-stock functions the Papyrus expression calls ("Script.Function"), so the compile gets their headers.</summary>
    public List<string> Uses { get; set; } = [];
    public string? RequiresPlugin { get; set; }
}

public sealed class BridgeGuardsFile
{
    public List<string> Defaults { get; set; } = [];
    public Dictionary<string, BridgeGuard> Guards { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record BridgeGuardRef(string Name, BridgeGuard Guard);

public static class BridgeGuards
{
    /// <summary>The effective guards (M9): shipped, with the user's changes (&lt;workspace&gt;\rules\bridge-guards.yaml).</summary>
    public static BridgeGuardsFile Load(Work.Workspace? ws = null)
    {
        var f = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).Build()
            .Deserialize<BridgeGuardsFile>(Map.RuleOverlay.Yaml("bridge-guards", ws).Text) ?? new BridgeGuardsFile();
        f.Guards = new Dictionary<string, BridgeGuard>(f.Guards, StringComparer.OrdinalIgnoreCase);
        return f;
    }

    /// <summary>The guards one action gets: the defaults, minus "-name", plus its own. A guard whose plugin is not loaded
    /// is left out (it would name forms that do not exist) and reported in skipped.</summary>
    public static List<BridgeGuardRef> For(BridgeAction a, BridgeGuardsFile f, Func<string, bool> pluginLoaded,
        List<string> errors, List<string> skipped)
    {
        var names = new List<string>(f.Defaults);
        foreach (var g in a.Guards)
        {
            if (g.StartsWith('-')) names.RemoveAll(n => n.Equals(g[1..], StringComparison.OrdinalIgnoreCase));
            else if (!names.Contains(g, StringComparer.OrdinalIgnoreCase)) names.Add(g);
        }
        var list = new List<BridgeGuardRef>();
        foreach (var n in names)
        {
            if (!f.Guards.TryGetValue(n, out var g)) { errors.Add($"{a.Name}: unknown guard '{n}' (rules\\bridge-guards.yaml)"); continue; }
            if (g.RequiresPlugin != null && !pluginLoaded(g.RequiresPlugin)) { skipped.Add($"{a.Name}: guard '{n}' skipped - {g.RequiresPlugin} is not loaded"); continue; }
            list.Add(new BridgeGuardRef(n, g));
        }
        foreach (var g in a.Guards.Where(g => g.StartsWith('-')))
            if (!f.Guards.ContainsKey(g[1..])) errors.Add($"{a.Name}: '{g}' drops a guard that does not exist");
        return list;
    }
}
