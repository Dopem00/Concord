using Concord.Core.Util;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Concord.Core.Map;

public sealed class Criterion
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double Weight { get; set; }
    public string About { get; set; } = "";
    public List<string> Facts { get; set; } = [];
    /// <summary>How the core scores it from the facts (rules\ranking.yaml `auto`); null = Claude judges it.</summary>
    public CriterionAuto? Auto { get; set; }
}

/// <summary>A code score: base + plus terms - minus terms (each per * fact, capped at max), or bands; clamped to 0..5.</summary>
public sealed class CriterionAuto
{
    public double? Base { get; set; }
    public List<AutoTerm> Plus { get; set; } = [];
    public List<AutoTerm> Minus { get; set; } = [];
    public AutoBands? Bands { get; set; }
}

public sealed class AutoTerm
{
    public string Fact { get; set; } = "";
    public double Per { get; set; }
    public double Max { get; set; } = 5;
}

public sealed class AutoBands
{
    public string Fact { get; set; } = "";
    /// <summary>[from, score] pairs: the score of the highest `from` the fact reaches.</summary>
    public List<List<double>> Scores { get; set; } = [];
}

/// <summary>The ranking of one job (stage S4) and the proposed ownership (input to S5 questions and S6 decisions).
/// Stored at decisions\jobs\&lt;job&gt;.json. Status: proposed (Claude) | asked (waiting for the user) | settled.</summary>
public sealed class JobDecision
{
    public string Job { get; set; } = "";
    public string Status { get; set; } = "proposed";
    public List<RankedCandidate> Candidates { get; set; } = [];
    /// <summary>One owner, or one per context ("hostile combat", "non-hostile NPCs", "inside cities"...).</summary>
    public List<Owner> Owners { get; set; } = [];
    /// <summary>Every overlapping feature of a non-owner and what happens to it.</summary>
    public List<OtherFeature> Others { get; set; } = [];
    public List<Handoff> Handoffs { get; set; } = [];
    public List<Question> Questions { get; set; } = [];
    public string Confidence { get; set; } = "";
    public string Summary { get; set; } = "";
    public string DecidedBy { get; set; } = "";
    public string? DecidedAt { get; set; }
    /// <summary>The feature maps the ranking rested on, per mod: "claude|code|auto|none" | fingerprint | mapped time.
    /// When one changes (a Claude map arrives for a mod ranked on a code map, a mod is re-mapped after an update) the
    /// ranking is marked for a second look.</summary>
    public Dictionary<string, string> Basis { get; set; } = [];
    /// <summary>A candidate had no Claude map yet when it was ranked: the choice is provisional until those maps exist.</summary>
    public bool Provisional { get; set; }
}

public sealed class RankedCandidate
{
    public string Mod { get; set; } = "";
    /// <summary>Feature ids from the mod's feature map that do this job.</summary>
    public List<string> Features { get; set; } = [];
    /// <summary>criterion id -> 0..5</summary>
    public Dictionary<string, double> Scores { get; set; } = [];
    public string Reasons { get; set; } = "";
    /// <summary>Weighted total, filled in by the core.</summary>
    public double? Total { get; set; }
}

public sealed class Owner
{
    public string Mod { get; set; } = "";
    public string Context { get; set; } = "";
    public string Why { get; set; } = "";
}

public sealed class OtherFeature
{
    public string Mod { get; set; } = "";
    public string Feature { get; set; } = "";
    /// <summary>off | handoff | keep | disable-mod | patch</summary>
    public string Action { get; set; } = "";
    /// <summary>The settings that do it (MCM options, config keys); empty means no switch exists (then: patch or keep).</summary>
    public List<ControlRef> How { get; set; } = [];
    public string Why { get; set; } = "";
}

public sealed class Question
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public string? Recommended { get; set; }
    public string Why { get; set; } = "";
}

public static class JobDecisions
{
    private static readonly HashSet<string> Actions = ["off", "handoff", "keep", "disable-mod", "patch"];

    /// <summary>The effective ranking criteria (M9): shipped, with the user's changes (&lt;workspace&gt;\rules\ranking.yaml -
    /// a weight, a criterion switched off or added). ws null = the shipped criteria.</summary>
    public static List<Criterion> Criteria(Work.Workspace? ws = null)
    {
        var de = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).IgnoreUnmatchedProperties().Build();
        return de.Deserialize<CriteriaFile>(RuleOverlay.Yaml("ranking", ws).Text)?.Criteria ?? [];
    }

    private sealed class CriteriaFile
    {
        public List<Criterion> Criteria { get; set; } = [];
    }

    public static string FileFor(string decisionsDir, string job) => Path.Combine(decisionsDir, "jobs", job + ".json");

    /// <summary>Validates a decision: the job exists, every mod is enabled, every feature id exists in that mod's
    /// current map, scores are 0-5 on known criteria, owners are ranked candidates, and every switch named in Others
    /// exists (same check as feature maps). Errors refuse; warnings print.</summary>
    public static MapCheck Check(MapContext ctx, JobDecision d, IReadOnlyList<JobRule> jobs, IReadOnlyList<Criterion> criteria)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var job = jobs.FirstOrDefault(j => j.Id == d.Job);
        if (job == null) { errors.Add($"unknown job '{d.Job}'"); return new(errors, warnings, []); }
        if (d.Status is not ("proposed" or "asked" or "settled")) errors.Add($"status '{d.Status}' (proposed | asked | settled)");
        if (d.Confidence is not ("high" or "medium" or "low")) errors.Add($"confidence '{d.Confidence}'");
        var crit = criteria.Select(c => c.Id).ToHashSet();
        string? Mod(string m) => ctx.Inventory.ModsByName.Keys.FirstOrDefault(k => k.Equals(m, StringComparison.OrdinalIgnoreCase));
        void Features(string where, string mod, IEnumerable<string> ids)
        {
            var (map, stale) = FeatureMaps.Load(ctx, mod);
            if (map == null) { warnings.Add($"{where}: {mod} has no feature map yet"); return; }
            if (stale) warnings.Add($"{where}: {mod}'s feature map is stale (older fingerprint)");
            foreach (var id in ids.Where(id => map.Features.All(f => f.Id != id)))
                errors.Add($"{where}: {mod} has no feature '{id}'");
        }
        foreach (var c in d.Candidates)
        {
            var m = Mod(c.Mod);
            if (m == null) { errors.Add($"candidate '{c.Mod}' is not an enabled mod"); continue; }
            c.Mod = m;
            Features($"candidate {m}", m, c.Features);
            foreach (var (k, v) in c.Scores)
            {
                if (!crit.Contains(k)) errors.Add($"candidate {m}: unknown criterion '{k}'");
                if (v is < 0 or > 5) errors.Add($"candidate {m}: score {k}={v} (0..5)");
            }
            foreach (var missing in crit.Where(k => !c.Scores.ContainsKey(k))) warnings.Add($"candidate {m}: no score for '{missing}'");
            if (string.IsNullOrWhiteSpace(c.Reasons)) errors.Add($"candidate {m}: reasons are empty");
            // a code score (rules\ranking.yaml auto) changed by a point or more: the reasons must say why
            foreach (var auto in AutoScores.For(Facts.For(ctx, m), criteria))
                if (c.Scores.TryGetValue(auto.Criterion, out var given) && Math.Abs(given - auto.Score) >= 1 &&
                    !c.Reasons.Contains(auto.Criterion, StringComparison.OrdinalIgnoreCase) &&
                    !c.Reasons.Contains(criteria.First(x => x.Id == auto.Criterion).Name, StringComparison.OrdinalIgnoreCase))
                    warnings.Add($"candidate {m}: {auto.Criterion} {given} differs from the code score {auto.Score} ({auto.Why}) - say why in the reasons");
            c.Total = Math.Round(criteria.Sum(cr => cr.Weight * c.Scores.GetValueOrDefault(cr.Id)), 1);
        }
        if (d.Owners.Count == 0 && d.Status != "asked") errors.Add("no owner (set status 'asked' with a question if the user must choose)");
        if (job.Exclusive && d.Owners.Select(o => o.Context).Distinct(StringComparer.OrdinalIgnoreCase).Count() < d.Owners.Count)
            errors.Add("exclusive job: two owners share the same context");
        foreach (var o in d.Owners)
        {
            var m = Mod(o.Mod);
            if (m == null) errors.Add($"owner '{o.Mod}' is not an enabled mod");
            else if (d.Candidates.All(c => !c.Mod.Equals(m, StringComparison.OrdinalIgnoreCase))) errors.Add($"owner {m} is not among the ranked candidates");
            else o.Mod = m;
        }
        foreach (var x in d.Others)
        {
            var m = Mod(x.Mod);
            if (m == null) { errors.Add($"other '{x.Mod}' is not an enabled mod"); continue; }
            x.Mod = m;
            if (!Actions.Contains(x.Action)) errors.Add($"other {m}/{x.Feature}: action '{x.Action}' ({string.Join(" | ", Actions)})");
            Features($"other {m}", m, [x.Feature]);
            if (x.Action is "off" or "handoff" && x.How.Count == 0)
                warnings.Add($"other {m}/{x.Feature}: '{x.Action}' without a switch - if none exists, use 'patch' or 'keep'");
            var probe = new FeatureMap { Mod = m, Summary = "-", Role = "-", Features = [new Feature { Id = "x", What = "-", Kind = "mechanic", Confidence = "high", Controls = x.How }] };
            var cc = FeatureMaps.Check(ctx, probe, jobs);
            warnings.AddRange(cc.Warnings.Select(w => $"other {m}/{x.Feature}: " + w.Replace("feature 'x': ", "")));
        }
        foreach (var q in d.Questions)
            if (string.IsNullOrWhiteSpace(q.Id) || string.IsNullOrWhiteSpace(q.Text) || q.Options.Count < 2)
                errors.Add($"question '{q.Id}': needs an id, a text and at least two options");
        return new MapCheck(errors, warnings, []);
    }

    /// <summary>What a mod's map is right now: "claude|code|auto|none" | basis, else fingerprint (or "stale") | mapped time.
    /// The basis, so a map carried to a new fingerprint unchanged (FeatureMaps.Carry) does not unsettle a ranking.</summary>
    public static string Stamp(MapContext ctx, string mod)
    {
        var (map, stale) = FeatureMaps.Load(ctx, mod);
        if (map == null) return "none";
        var kind = map.MappedBy is "auto" or "code" ? map.MappedBy : "claude";
        return $"{kind}|{(stale ? "stale" : map.Basis ?? map.Fingerprint)}|{map.MappedAt}";
    }

    /// <summary>Records the maps a ranking rests on (its candidates and every other scan candidate of the job) and whether
    /// it is provisional (one of them has no current Claude map).</summary>
    public static void SetBasis(MapContext ctx, JobDecision d, IEnumerable<string> scanCandidates)
    {
        var mods = d.Candidates.Select(c => c.Mod).Concat(scanCandidates).Distinct(StringComparer.OrdinalIgnoreCase);
        d.Basis = mods.ToDictionary(m => m, m => Stamp(ctx, m), StringComparer.OrdinalIgnoreCase);
        d.Provisional = d.Basis.Values.Any(v => !v.StartsWith("claude|") || v.StartsWith("claude|stale|"));
    }

    /// <summary>Mods whose map changed since the ranking was stored (empty = the ranking still rests on what it saw).</summary>
    public static List<string> Changed(MapContext ctx, JobDecision d) =>
        d.Basis.Where(kv => ctx.Inventory.ModsByName.ContainsKey(kv.Key) ? Stamp(ctx, kv.Key) != kv.Value : true).Select(kv => kv.Key).ToList();

    public static string Save(string decisionsDir, JobDecision d)
    {
        d.DecidedAt ??= DateTime.Now.ToString("s");
        var file = FileFor(decisionsDir, d.Job);
        Json.Write(file, d);
        return file;
    }
}
