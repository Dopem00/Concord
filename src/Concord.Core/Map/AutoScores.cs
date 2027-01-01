using System.Globalization;

namespace Concord.Core.Map;

/// <summary>One code score: the value and the arithmetic behind it ("5 - 1 (1 broken script) - 0.5 (1 partial) = 3.5").</summary>
public sealed record AutoScore(string Criterion, double Score, string Why);

/// <summary>Scores the criteria that have an `auto` rule (rules\ranking.yaml) from a mod's facts, before Claude ranks
/// (stage S4). Claude judges what code cannot (coverage, conflicts, the owner) and may change a code score with a reason.</summary>
public static class AutoScores
{
    public static Dictionary<string, double> FactValues(ModFacts f)
    {
        double age = 0;
        if (f.MedianFileDate != null && DateTime.TryParse(f.MedianFileDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            age = Math.Max(0, (DateTime.Now - d).TotalDays / 365.25);
        // maintenance: the Nexus page's last update when the mod is linked to one, else how old its files mostly are
        var updateAge = age;
        if (f.NexusUpdated != null && DateTime.TryParse(f.NexusUpdated, CultureInfo.InvariantCulture, DateTimeStyles.None, out var nu))
            updateAge = Math.Max(0, (DateTime.Now - nu).TotalDays / 365.25);
        return new(StringComparer.OrdinalIgnoreCase)
        {
            ["broken_scripts"] = f.BrokenScripts, ["partial_scripts"] = f.PartialScripts, ["missing_fragments"] = f.MissingFragments,
            ["animation_problems"] = f.AnimationProblems, ["overridden_configs"] = f.OverriddenConfigs, ["scripts"] = f.Scripts,
            ["timers"] = f.Timers, ["fast_timers"] = f.FastTimers, ["random_scripts"] = f.RandomScripts, ["used_by"] = f.UsedByMods,
            ["skyrimnet_actions"] = f.SkyrimNetActions, ["skyrimnet_prompts"] = f.SkyrimNetPrompts,
            ["skyrimnet_registrations"] = f.SkyrimNetRegistrations,
            ["skyrimnet_content"] = f.SkyrimNetActions + f.SkyrimNetPrompts + f.SkyrimNetRegistrations > 0 ? 1 : 0,
            ["skyrimnet_bridges"] = f.SkyrimNetBridges.Count, ["mcm_options"] = f.McmOptions, ["config_keys"] = f.ConfigKeys,
            ["loot_errors"] = f.LootErrors, ["loot_warnings"] = f.LootWarnings, ["dirty_records"] = f.DirtyRecords,
            ["deleted_navmeshes"] = f.DeletedNavmeshes, ["age_years"] = Math.Round(age, 1),
            ["update_age_years"] = Math.Round(updateAge, 1), ["nexus_missing_requirements"] = f.NexusMissing,
            ["nexus_withdrawn"] = f.NexusVerdict == "removed" ? 1 : 0,
            ["skse_dlls_failing"] = f.DllsFailing,
            ["papyrus_error_groups"] = f.PapyrusErrorGroups,
            ["crash_signatures"] = f.CrashSignatures,
        };
    }

    public static List<AutoScore> For(ModFacts facts, IEnumerable<Criterion> criteria)
    {
        var v = FactValues(facts);
        var result = new List<AutoScore>();
        foreach (var c in criteria.Where(c => c.Auto != null))
            if (Score(c.Auto!, v) is { } s) result.Add(new AutoScore(c.Id, s.Score, s.Why));
        return result;
    }

    private static (double Score, string Why)? Score(CriterionAuto a, IReadOnlyDictionary<string, double> v)
    {
        static string N(double x) => x.ToString("0.##", CultureInfo.InvariantCulture);
        double Fact(string name) => v.TryGetValue(name, out var x) ? x : throw new InvalidDataException($"ranking.yaml auto: unknown fact '{name}'");
        double score;
        var parts = new List<string>();
        // bands set the starting score; plus / minus terms then apply to it as to a base
        if (a.Bands is { } b)
        {
            var value = Fact(b.Fact);
            var band = b.Scores.Where(p => p.Count == 2 && value >= p[0]).OrderBy(p => p[0]).LastOrDefault();
            if (band == null) return null;
            score = band[1];
            parts.Add($"{b.Fact.Replace('_', ' ')} {N(value)} -> {N(band[1])}");
            if (a.Plus.Concat(a.Minus).All(t => Fact(t.Fact) * t.Per <= 0)) return (Math.Clamp(score, 0, 5), parts[0]);
        }
        else
        {
            score = a.Base ?? 0;
            parts.Add(N(score));
        }
        foreach (var (terms, sign) in new[] { (a.Plus, 1), (a.Minus, -1) })
            foreach (var t in terms)
            {
                var value = Fact(t.Fact);
                var delta = Math.Min(t.Max, t.Per * value);
                if (delta <= 0) continue;
                score += sign * delta;
                parts.Add($"{(sign > 0 ? "+" : "-")} {N(delta)} ({N(value)} {t.Fact.Replace('_', ' ')})");
            }
        var final = Math.Clamp(Math.Round(score * 2, MidpointRounding.AwayFromZero) / 2, 0, 5);
        return (final, parts.Count == 1 ? $"{N(final)} (nothing to count)" : $"{string.Join(" ", parts)} = {N(final)}");
    }
}
