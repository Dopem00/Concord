using Concord.Core.Map;
using Concord.Core.Work;

namespace Concord.Core.Decide;

/// <summary>The settings nothing decides (AutoDecisions' last rule): per mod, a function from a sheet row to the reason
/// its default stays, or null when something reaches it - a job decision's switch, a key clash, a question that applies to
/// this list and covers a job of the features the row controls, SkyrimNet (stage S8), a chatter feature (rule B11).</summary>
public sealed class Untouched
{
    private readonly MapContext _ctx;
    private readonly HashSet<string> _switchRows;
    private readonly HashSet<string> _clashRows;
    private readonly JobSwitches.Resolver _resolver;

    public Untouched(Workspace ws, MapContext ctx, IReadOnlyList<SheetFile> sheets, IReadOnlyDictionary<string, Answer> answers,
        IReadOnlyList<JobScanResult> scan, JobSwitches.Resolver? resolver = null)
    {
        _ctx = ctx;
        _resolver = resolver ?? new JobSwitches.Resolver(sheets, ctx.Tr);
        // rows a stored job decision switches, in any state (done, missing, decided another way)
        _switchRows = JobSwitches.Check(ws, sheets, ctx.Tr, _resolver).SelectMany(s => s.Ids).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // keys bound by two mods: rule B13 needs a judgement on the contexts
        _clashRows = Hotkeys.Clashes(Hotkeys.Collect(sheets)).SelectMany(g => g).Select(b => b.Setting).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // jobs whose settings an applicable question decides - answered or not ("ask me when it comes up" is asked then)
        var jobs = Rules.Jobs(ws);
        var mods = ctx.Inventory.ModsByName.Keys.ToList();
        AskedJobs = Questions.All(ws).Where(q => (q.Affects.Count == 0 || q.Affects.Contains("S6")) && Questions.Applies(q, scan, jobs, mods, answers))
            .SelectMany(q => Questions.JobsOf(q, jobs)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The jobs an applicable question decides settings for.</summary>
    public HashSet<string> AskedJobs { get; }

    /// <summary>A decision this rule (or the technical-mod group) made: a later proven job switch may replace it.</summary>
    public static bool IsCodeDefault(string source, string reason) =>
        source == "default-confirmed" && reason.StartsWith("code:", StringComparison.Ordinal);

    /// <summary>The reason a row of this mod keeps its default, or null; null for the whole mod when its map is not
    /// current (Claude reads the mod first).</summary>
    public Func<SettingRow, string?>? ForMod(string mod)
    {
        var (map, stale) = FeatureMaps.Load(_ctx, mod);
        if (map == null || stale) return null;
        // the features each row switches or tunes: every feature's controls and its triggers' controls
        var featuresOf = new Dictionary<string, List<Feature>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in map.Features)
            foreach (var c in f.Controls.Concat(f.Triggers.SelectMany(t => t.Controls)))
                foreach (var r in _resolver.Resolve(c, mod))
                {
                    if (!featuresOf.TryGetValue(r.Id, out var list)) featuresOf[r.Id] = list = [];
                    if (!list.Contains(f)) list.Add(f);
                }
        return r =>
        {
            if (r.Source == "config" && (r.File ?? "").StartsWith(Concord.Core.SkyrimNet.SnContent.Root, StringComparison.OrdinalIgnoreCase)) return null;
            if (_switchRows.Contains(r.Id) || _clashRows.Contains(r.Id)) return null;
            var features = featuresOf.GetValueOrDefault(r.Id) ?? [];
            if (features.Any(f => f.Kind == "chatter")) return null;
            var jobs = features.SelectMany(f => f.Jobs).Where(j => !j.StartsWith("new:")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (jobs.Any(AskedJobs.Contains)) return null;
            if (features.Count == 0)
                return "code: no feature of the mod's map uses it, and no job switch, key clash or question reaches it - the default stays";
            return $"code: it tunes {string.Join(", ", features.Select(f => $"'{f.Id}'").Take(3))}" +
                   (jobs.Count > 0 ? $" (jobs {string.Join(", ", jobs)})" : "") +
                   ", which no job switch, key clash or question decides - the default stays";
        };
    }
}
