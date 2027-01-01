using Concord.Core.Decide;

namespace Concord.Core.Map;

/// <summary>A job's real candidate: a scan hit whose current feature map tags features with the job (Unmapped: no current
/// map yet - it cannot be judged), or a mod the keyword scan missed whose current map tags the job (FromMap).</summary>
public sealed record RankCandidate(string Mod, List<Feature> Features, bool Unmapped, bool FromMap = false);

/// <summary>What one non-owner feature costs if another mod owns the job: off through a setting the code proves (cheap),
/// off through a setting whose off value Claude must find, or a patch (no setting switches it).</summary>
public sealed record FeatureCost(string Mod, Feature Feature, string Kind, ControlRef? Control, string Why);

/// <summary>The ranking work code does itself (stage S4, the golden rule):
///   - Auto: a cooperative job (rules\jobs.yaml exclusive: false - several mods may share it) keeps every candidate as an
///     owner of its own part, nothing switched off; an exclusive job with one real candidate gets it as owner. Stored by
///     `rank auto`, never over an existing decision; leads for doubles (two candidates reacting to the same mod event) go
///     into the summary.
///   - the "conflicts" criterion from the control tables: what of the other candidates must go if this one owns the job,
///     and how (FeatureCost);
///   - coverage is Claude's, scored blind first (Prepare leaves it empty); then Propose totals and, for a clear leader
///     (10% of the maximum total ahead), names the owner with the other candidates' features filled in (off where a
///     switch exists, patch where none does) for Claude to confirm. A coverage proxy from the maps (features, the
///     settings tuning them, trigger kinds, who they affect) only checks Claude's score afterwards.</summary>
public static class RankCode
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    /// <summary>Every current feature map of the list, read once per context (Real runs once per job).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MapContext, List<FeatureMap>> CurrentMaps = new();

    public static List<RankCandidate> Real(MapContext ctx, JobScanResult scan)
    {
        var list = new List<RankCandidate>();
        foreach (var c in scan.Candidates.Where(c => ctx.Inventory.ModsByName.ContainsKey(c.Mod)))
        {
            var (map, stale) = FeatureMaps.Load(ctx, c.Mod);
            if (map == null || stale) { list.Add(new RankCandidate(c.Mod, [], true)); continue; }
            var features = map.Features.Where(f => f.Jobs.Contains(scan.Job, Cmp)).ToList();
            if (features.Count > 0) list.Add(new RankCandidate(c.Mod, features, false));
        }
        // the maps know more than the keywords: a mod whose current map tags the job is a candidate even when the scan
        // missed it (no pattern word in its names, labels or keys)
        var scanned = scan.Candidates.Select(c => c.Mod).ToHashSet(Cmp);
        var maps = CurrentMaps.GetValue(ctx, x => x.Inventory.ModsByName.Keys.Order(Cmp)
            .Select(m => FeatureMaps.Load(x, m)).Where(r => r is { Map: not null, Stale: false }).Select(r => r.Map!).ToList());
        foreach (var map in maps.Where(m => !scanned.Contains(m.Mod)))
            if (map.Features.Where(f => f.Jobs.Contains(scan.Job, Cmp)).ToList() is { Count: > 0 } features)
                list.Add(new RankCandidate(map.Mod, features, false, FromMap: true));
        return list;
    }

    /// <summary>Every job feature of every candidate, costed once: how it could be stopped if another mod owned the job.</summary>
    public static List<FeatureCost> Costs(MapContext ctx, IEnumerable<RankCandidate> real)
    {
        var links = new Lazy<McmLinks>(() => new McmLinks(ctx));
        var ingame = new Lazy<List<InGameMenu>>(() => InGameMenus.Find(ctx));
        var costs = new List<FeatureCost>();
        foreach (var c in real.Where(c => !c.Unmapped))
        {
            ControlTable? t = null;
            foreach (var f in c.Features)
            {
                var controls = f.Controls.Concat(f.Triggers.SelectMany(x => x.Controls)).ToList();
                if (controls.Count == 0) { costs.Add(new FeatureCost(c.Mod, f, "patch", null, "no setting switches it")); continue; }
                t ??= ctx.Catalogs.ContainsKey(c.Mod) ? FeatureDrafts.Table(ctx, c.Mod, links, ingame) : null;
                FeatureCost? proven = null;
                foreach (var ctl in controls)
                    if (t != null && JobSwitches.Prove(t, ctl, out _) is { } p) { proven = new FeatureCost(c.Mod, f, "proven", ctl, $"{p.Why}; off value {p.Off}"); break; }
                costs.Add(proven ?? new FeatureCost(c.Mod, f, "unproven", controls[0], "a setting switches it; its off value is not proven"));
            }
        }
        return costs;
    }

    /// <summary>The conflicts score (0..5, higher = less to switch off) if this candidate owns the job.</summary>
    public static (double Score, string Why) Conflicts(string owner, List<FeatureCost> costs)
    {
        var others = costs.Where(c => !c.Mod.Equals(owner, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count == 0) return (5, "code: nothing of the others to switch off");
        int proven = others.Count(c => c.Kind == "proven"), unproven = others.Count(c => c.Kind == "unproven"), patch = others.Count(c => c.Kind == "patch");
        var score = Math.Clamp(5 - 0.25 * proven - 0.5 * unproven - 1.0 * patch, 0, 5);
        return (Math.Round(score * 2) / 2, $"code: if it owns the job, {others.Count} feature(s) of the others go - {proven} by a proven switch, {unproven} by a switch to check, {patch} need a patch");
    }

    /// <summary>The coverage proxy (1..5) per candidate: job features, the settings tuning them, trigger kinds and who
    /// they affect, relative to the best candidate.</summary>
    public static Dictionary<string, (double Score, string Why)> Coverage(IEnumerable<RankCandidate> real)
    {
        var raw = new Dictionary<string, (double Raw, string Why)>(Cmp);
        foreach (var c in real.Where(c => !c.Unmapped))
        {
            var controls = c.Features.Sum(f => f.Controls.Count + f.Triggers.Sum(t => t.Controls.Count));
            var kinds = c.Features.SelectMany(f => f.Triggers.Select(t => t.Kind)).Where(k => k.Length > 0).Distinct(Cmp).Count();
            var who = c.Features.Select(f => f.Affects).Where(a => a.Length > 0).Distinct(Cmp).Sum(a => a.Equals("both", StringComparison.OrdinalIgnoreCase) ? 2 : 1);
            raw[c.Mod] = (2 * c.Features.Count + 0.25 * Math.Min(controls, 20) + kinds + who,
                $"{c.Features.Count} job feature(s), {controls} setting(s) tuning them, {kinds} trigger kind(s), affects {who}");
        }
        var max = raw.Values.Select(v => v.Raw).DefaultIfEmpty(0).Max();
        return raw.ToDictionary(kv => kv.Key, kv => (max <= 0 ? 1 : Math.Max(1, Math.Round(10 * kv.Value.Raw / max) / 2),
            "code proxy: " + kv.Value.Why + " - change it, and say why, when the maps miss depth or edge cases"), Cmp);
    }

    /// <summary>The draft's code facts: the conflicts score per candidate (from the control tables). Coverage stays empty -
    /// Claude scores it from the maps first, blind to any proposal (a suggested answer pulls the judge toward it); then
    /// 'rank propose' totals and names a clear leader (Propose). Returns the note for the summary.</summary>
    public static string Prepare(MapContext ctx, JobRule job, JobDecision draft, IReadOnlyList<Criterion> criteria, List<RankCandidate> real)
    {
        var costs = Costs(ctx, real);
        foreach (var c in draft.Candidates)
        {
            if (criteria.Any(x => x.Id == "conflicts" && x.Auto == null))
            {
                var (s, why) = Conflicts(c.Mod, costs);
                c.Scores["conflicts"] = s;
                c.Reasons += $" conflicts {s}: {why}.";
            }
            c.Total = Math.Round(criteria.Sum(cr => cr.Weight * c.Scores.GetValueOrDefault(cr.Id)), 1);
        }
        if (!job.Exclusive) return "code: a cooperative job - 'concord rank auto' stores it (every candidate keeps its part); a draft is only for judging doubles";
        return draft.Candidates.Count >= 2
            ? "code: score coverage for every candidate from its job features - before any owner is named; then 'concord rank propose FILE' totals the scores and proposes a clear leader"
            : "";
    }

    /// <summary>After Claude scored coverage: the totals, and - when one candidate leads by 10% of the maximum total and no
    /// owner is set yet - that candidate as owner; with an owner (code's or Claude's) and no others yet, the others' job
    /// features filled in (off through the proven switch or the switch to check, patch where no setting switches it). Errors when a candidate has no coverage score yet; notes
    /// name a coverage score far from what the maps show (a check, after the judgement).</summary>
    public static (List<string> Notes, List<string> Errors) Propose(MapContext ctx, JobRule job, JobDecision draft, IReadOnlyList<Criterion> criteria,
        List<RankCandidate> real)
    {
        var notes = new List<string>();
        var errors = new List<string>();
        var mapped = real.Where(r => !r.Unmapped).Select(r => r.Mod).ToHashSet(Cmp);
        if (criteria.Any(x => x.Id == "coverage" && x.Auto == null))
            foreach (var c in draft.Candidates.Where(c => mapped.Contains(c.Mod) && !c.Scores.ContainsKey("coverage")))
                errors.Add($"{c.Mod}: no coverage score yet - score it from its job features first");
        if (errors.Count > 0) return (notes, errors);
        foreach (var c in draft.Candidates) c.Total = Math.Round(criteria.Sum(cr => cr.Weight * c.Scores.GetValueOrDefault(cr.Id)), 1);
        var proxy = Coverage(real);
        foreach (var c in draft.Candidates)
            if (c.Scores.TryGetValue("coverage", out var given) && proxy.TryGetValue(c.Mod, out var px) && Math.Abs(given - px.Score) >= 2)
                notes.Add($"check {c.Mod}: coverage {given}, while its map shows {px.Why.Replace("code proxy: ", "").Split(" - ")[0]}");
        var ranked = draft.Candidates.OrderByDescending(c => c.Total).ToList();
        notes.Insert(0, "totals: " + string.Join(", ", ranked.Select(c => $"{c.Mod} {c.Total}")));
        if (!job.Exclusive || ranked.Count < 2) return (notes, errors);
        if (real.Any(r => r.Unmapped)) { notes.Add("a candidate has no current map - no proposal"); return (notes, errors); }
        // the others' controls are facts in the maps: copied by code once an owner is chosen, by Claude or below
        void FillOthers(string why)
        {
            if (draft.Others.Count > 0) return;
            var owners = draft.Owners.Select(o => o.Mod).ToHashSet(Cmp);
            foreach (var x in Costs(ctx, real).Where(c => !owners.Contains(c.Mod)))
                draft.Others.Add(new OtherFeature
                {
                    Mod = x.Mod, Feature = x.Feature.Id, Action = x.Kind == "patch" ? "patch" : "off",
                    How = x.Control != null ? [x.Control] : [],
                    Why = $"code: {x.Why}" + (x.Kind == "patch" ? "" : $"; handoff instead where {why} can take it over"),
                });
        }
        if (draft.Owners.Count > 0)
        {
            if (draft.Others.Count == 0)
            {
                FillOthers(string.Join(" / ", draft.Owners.Select(o => o.Mod)));
                notes.Add("the others' job features filled in from the maps for the owner you chose; confirm or change them");
            }
            return (notes, errors);
        }
        var margin = 0.1 * 5 * criteria.Sum(c => c.Weight);
        if (ranked[0].Total - ranked[1].Total < margin)
        {
            notes.Add($"no clear leader ({ranked[0].Mod} {ranked[0].Total}, {ranked[1].Mod} {ranked[1].Total}; a clear lead is {margin:0.#}) - choose the owner");
            return (notes, errors);
        }
        var owner = ranked[0].Mod;
        draft.Owners.Add(new Owner { Mod = owner, Context = "all", Why = $"code: leads on the scores by {ranked[0].Total - ranked[1].Total:0.#} (a clear lead is {margin:0.#})" });
        FillOthers(owner);
        if (string.IsNullOrEmpty(draft.Confidence)) draft.Confidence = "medium"; // "confidence": null in a hand-edited file
        notes.Add($"{owner} leads clearly - proposed as owner with the others' features filled in; confirm or change them");
        return (notes, errors);
    }

    /// <summary>The decision code stores itself for a cooperative job, or an exclusive job with one real candidate; null
    /// otherwise (Claude ranks it). Leads for doubles go into the summary.</summary>
    public static JobDecision? Auto(MapContext ctx, JobRule job, JobScanResult scan, IReadOnlyList<Criterion> criteria)
    {
        var real = Real(ctx, scan);
        if (real.Count == 0 || real.Any(r => r.Unmapped)) return null;
        if (job.Exclusive && real.Count > 1) return null;
        var d = new JobDecision { Job = job.Id, Status = "proposed", DecidedBy = "code (concord rank auto)", Confidence = job.Exclusive ? "high" : "medium" };
        foreach (var c in real)
        {
            var autos = AutoScores.For(Facts.For(ctx, c.Mod), criteria);
            d.Candidates.Add(new RankedCandidate
            {
                Mod = c.Mod, Features = c.Features.Select(f => f.Id).ToList(), Scores = autos.ToDictionary(x => x.Criterion, x => x.Score),
                Reasons = $"code scores - {string.Join("; ", autos.Select(x => $"{x.Criterion}: {x.Why}"))}" +
                          (job.Exclusive ? "; the only mod whose map has a feature for this job" : "; a cooperative job - not ranked"),
            });
            d.Owners.Add(new Owner
            {
                Mod = c.Mod, Context = "all",
                Why = job.Exclusive ? "code: the only mod whose map has a feature for this job" : "code: a cooperative job - it keeps its part",
            });
        }
        var notes = new List<string> { job.Exclusive ? $"code: one candidate ({real[0].Mod}) - it owns the job" : $"code: a cooperative job - all {real.Count} candidate(s) keep their part" };
        if (!job.Exclusive && real.Count > 1) notes.AddRange(Doubles(ctx, real));
        d.Summary = string.Join(". ", notes);
        return d;
    }

    /// <summary>Leads for doubles in a cooperative job: candidates whose scripts react to the same mod event.</summary>
    private static List<string> Doubles(MapContext ctx, List<RankCandidate> real)
    {
        var links = new Lazy<McmLinks>(() => new McmLinks(ctx));
        var ingame = new Lazy<List<InGameMenu>>(() => InGameMenus.Find(ctx));
        var listens = real.Where(c => ctx.Catalogs.ContainsKey(c.Mod)).ToDictionary(c => c.Mod,
            c => FeatureDrafts.Table(ctx, c.Mod, links, ingame).Actions.Where(a => a.Kind == "listens").Select(a => a.Target).ToHashSet(Cmp), Cmp);
        var leads = new List<string>();
        var mods = listens.Keys.OrderBy(m => m, Cmp).ToList();
        for (var i = 0; i < mods.Count; i++)
            for (var j = i + 1; j < mods.Count; j++)
                if (listens[mods[i]].Intersect(listens[mods[j]], Cmp).OrderBy(e => e, Cmp).ToList() is { Count: > 0 } both)
                    leads.Add($"lead: {mods[i]} and {mods[j]} both react to {string.Join(", ", both.Take(3))}{(both.Count > 3 ? ", ..." : "")} - a double if their job features answer the same moment");
        return leads.Take(8).ToList();
    }
}
