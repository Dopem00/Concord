using System.Text.RegularExpressions;
using Concord.Core.Deliver;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Decide;

/// <summary>One decided setting as the library keeps it: the decision, the option it was made for (Sig), the files that
/// define that option in the list it came from (Proof) and what the decision rested on (Basis, by its source):
///   answer:q  the answer it rested on            job:j  this mod's role in the job (owner / what happens to its features)
///   rule:X    a hash of the effective rule text   user   the user's own value
///   taste     the answers that bear on the row's feature, one "question=answer" line each (TasteQuestions)
///   default-confirmed  nothing (the option's default is part of Sig)
/// Group = the pattern of the group decision it came from (groups are stored row by row). Only Claude's and the user's
/// decisions are stored: a row decide auto made ("code:") is recomputed on the other list for free.</summary>
public sealed class LibDecision
{
    public string Id { get; set; } = "";
    public string Sig { get; set; } = "";
    public string Proof { get; set; } = "";
    public string Value { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Source { get; set; } = "";
    public string Strength { get; set; } = "suggested";
    public string? Feature { get; set; }
    public string? Group { get; set; }
    public string? Basis { get; set; }
}

/// <summary>An adapter (decisions\adapters.json) as the library keeps it, with the proof of the files it describes: the
/// import file's key set and the mod's menu scripts.</summary>
public sealed record LibAdapter(string File, string? Button, string? Completeness, string? Note, string Proof);

/// <summary>A decision library entry: the settings decisions, adapters and option set of one mod version.</summary>
public sealed class DecisionEntry
{
    public string Format { get; set; } = DecisionLibrary.Format;
    public string Mod { get; set; } = "";
    public string? NexusId { get; set; }
    public string? Version { get; set; }
    public List<string> Plugins { get; set; } = [];
    /// <summary>The map library's content id (key files by content, settings files by key set).</summary>
    public string ContentId { get; set; } = "";
    /// <summary>Every option of the mod's sheet: id -> signature (what defines the option, never a saved value).</summary>
    public Dictionary<string, string> Options { get; set; } = [];
    public List<LibDecision> Settings { get; set; } = [];
    public List<LibAdapter> Adapters { get; set; } = [];
    public string DecidedBy { get; set; } = "";
    public string ExportedAt { get; set; } = "";
}

/// <summary>A job ranking as the library keeps it: its candidates by content, the criteria and the job's answers.</summary>
public sealed record LibCandidate(string Mod, string ContentId, string? NexusId);

public sealed class JobEntry
{
    public string Format { get; set; } = DecisionLibrary.Format;
    public string Job { get; set; } = "";
    public string CriteriaId { get; set; } = "";
    public Dictionary<string, string> Answers { get; set; } = [];
    public List<LibCandidate> Candidates { get; set; } = [];
    public JobDecision Decision { get; set; } = new();
    public string ExportedAt { get; set; } = "";
}

/// <summary>What the library gives one mod of this list.
/// Verdict: exact (same content, every stored decision fits) | partial (some fit; the rest go back to work) | stale (an
/// entry was found, nothing fits) | none. Back: setting id -> why it was not reused. Unlocks: question -> rows its
/// answer here keeps from reuse.</summary>
public sealed record DecisionMatch(string Mod, string Verdict, string? Entry, string? From, bool SameContent,
    List<SettingDecision> Reused, Dictionary<string, string> Back, int DecidedHere, List<Adapter> AdaptersReused,
    Dictionary<string, int> Unlocks, int ByOption = 0);

public sealed record JobMatch(string Job, string Verdict, string? Entry, string Why, JobDecision? Decision);

/// <summary>The decision library (DESIGN section 29): settings decisions, adapters, world verdicts and job rankings of
/// one list, reused on another only where code proves they still fit - the same option, the same files defining it,
/// the same answers / role / rule / own value it rested on. Everything else goes back to the normal work.</summary>
public static class DecisionLibrary
{
    public const string Format = "concord-decision-library/2";
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    public static string UserDir(Instance inst) => Path.Combine(inst.Path, "Concord", "library", "decisions");

    public static string SheetFile(Workspace ws, string mod) => Path.Combine(ws.StateDir, "sheets", mod + ".json");

    // ---------------------------------------------------------------- the keys

    /// <summary>What defines an option, never its saved value: where it is, its kind, default, range, choices, what its
    /// handler writes or calls; for a config key also its comment (the author's description). Display text that only
    /// translates (an MCM help text, the menu title) is left out.</summary>
    public static string Sig(SettingRow r) => Hashing.Lines([
        r.Source, r.Menu, r.RawPage ?? r.Page ?? "", r.Section ?? "", r.RawLabel ?? r.Label, r.Index.ToString(), r.Kind,
        r.Default ?? "", $"{r.Min}|{r.Max}|{r.Step}", string.Join("\u001f", r.RawChoices ?? r.Choices ?? []), r.File ?? "",
        r.Key ?? "", string.Join("\u001f", r.Writes ?? []), r.ReadOnly?.ToString() ?? "", r.FileRole ?? "",
        r.Source == "config" ? r.Help ?? "" : ""]);

    /// <summary>An option whose signature says what it sets: a config key or an MCM Helper setting (the key is the option),
    /// an MCM option whose handler's writes / calls are known. Its signature alone proves it unchanged; an MCM option
    /// without known writes also needs its menu script unchanged (Proofs.For).</summary>
    public static bool SelfDescribing(SettingRow r) => r.Source != "mcm" || r.Writes is { Count: > 0 };

    /// <summary>The file that defines what an MCM option does, as this list runs it: the winning copy of its menu script
    /// (another mod's patch of it counts). Other options carry what they set in their signature.</summary>
    public sealed class Proofs(MapContext ctx, HashCache cache)
    {
        private readonly Dictionary<string, string> _files = new(Cmp);

        public string Winning(string rel) => _files.TryGetValue(rel, out var h) ? h : _files[rel] = ctx.Data.Winner(rel) switch
        {
            null => "absent",
            { Loose: true } w => Hash(w.FullPath),
            var w => $"in {Path.GetFileName(w.FullPath)} {Hash(w.FullPath)}",
        };

        private string Hash(string full)
        {
            var fi = new FileInfo(full);
            return fi.Exists ? cache.Get(full, fi.Length, fi.LastWriteTimeUtc.Ticks) : "absent";
        }

        public string For(SettingRow r) => r.Source == "mcm" ? Winning($"scripts/{r.Menu}.pex") : "";

        /// <summary>An adapter rests on the import file's key set and every menu script of the mod.</summary>
        public string Adapter(string mod, string file, SheetFile? sheet, List<LibFile> manifest) =>
            Hashing.Lines([manifest.FirstOrDefault(f => f.Path.Equals(Paths.Norm(file), StringComparison.OrdinalIgnoreCase))?.Hash ?? "absent",
                .. (sheet?.Settings ?? []).Where(r => r.Source == "mcm").Select(r => r.Menu).Distinct(Cmp).Order(StringComparer.Ordinal)
                    .Select(m => m + "=" + Winning($"scripts/{m}.pex"))]);
    }

    /// <summary>The effective general rules by id (the user's changes in place).</summary>
    public static Dictionary<string, string> RuleTexts(Workspace ws)
    {
        var map = new Dictionary<string, string>(Cmp);
        string? sec = null, last = null;
        foreach (var line in RuleOverlay.General(ws).Text.Split('\n'))
        {
            if (Regex.Match(line, @"^## ([A-Z])\. ") is { Success: true } s) { sec = s.Groups[1].Value; last = null; continue; }
            if (sec != null && Regex.Match(line, @"^(\d+)\. (.*)$") is { Success: true } m) map[last = sec + m.Groups[1].Value] = m.Groups[2].Value;
            else if (last != null && line.StartsWith("    ")) map[last] += "\n" + line;
        }
        return map;
    }

    /// <summary>A mod's role in a job of this list: owner (with its contexts), what happens to its features, or none.</summary>
    public static string Role(Workspace ws, string job, string mod)
    {
        var d = Json.Read<JobDecision>(JobDecisions.FileFor(ws.DecisionsDir, job));
        if (d == null) return "no ranking";
        var own = d.Owners.Where(o => o.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(o => o.Context).Order(StringComparer.Ordinal).ToList();
        if (own.Count > 0) return "owner: " + string.Join(", ", own);
        var others = d.Others.Where(o => o.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(o => $"{o.Feature}={o.Action}").Order(StringComparer.Ordinal).ToList();
        return others.Count > 0 ? "other: " + string.Join(", ", others) : "none";
    }

    /// <summary>The questions a taste decision on a feature doing these jobs rests on: the general ones ("always", no jobs)
    /// and the ones whose jobs the feature does - of the shipped / user bank only, and only those that decide settings
    /// (S6). A ranking's own questions are left out (their ids are made per list; the job role covers them). Another
    /// question, a new one included, never keeps the row from reuse.</summary>
    public static List<string> TasteQuestions(IEnumerable<BankQuestion> all, IReadOnlyList<JobRule> jobs, IReadOnlySet<string> featureJobs) =>
        all.Where(q => !q.Origin.StartsWith("job:") && (q.Affects.Count == 0 || q.Affects.Contains("S6")))
            .Where(q => Questions.JobsOf(q, jobs).ToList() is var js && (js.Count == 0 ? q.When.Trim() == "always" : js.Any(featureJobs.Contains)))
            .Select(q => q.Id).Order(StringComparer.Ordinal).ToList();

    private static string TasteBasis(Here h, IReadOnlySet<string> featureJobs) =>
        string.Join("\n", TasteQuestions(h.Questions, h.Jobs, featureJobs).Select(q => $"{q}={h.Answers.GetValueOrDefault(q)?.Value.Trim() ?? "?"}"));

    /// <summary>What every mod's export / match reads the same way (answers, rule texts, questions, jobs, adapters, job
    /// roles): Load it once per run and pass it to each call. Job rankings and answers must not change while it is in use;
    /// Apply changes only the matched mod's adapters, which no later mod reads.</summary>
    public sealed record Here(Workspace Ws, IReadOnlyDictionary<string, Answer> Answers, Dictionary<string, string> Rules,
        List<BankQuestion> Questions, IReadOnlyList<JobRule> Jobs, Dictionary<string, string> Roles, List<Adapter> Adapters);

    public static Here Load(Workspace ws) =>
        new(ws, Questions.Answers(ws), RuleTexts(ws), Questions.All(ws), Rules.Jobs(ws), new Dictionary<string, string>(Cmp), DeliveryPlan.Adapters(ws));

    /// <summary>A row decide auto made: its reason starts with "code:" (AutoDecisions). Not stored in the library.</summary>
    public static bool ByCode(string reason) => reason.TrimStart().StartsWith("code:", StringComparison.OrdinalIgnoreCase);

    private static string RoleOf(Here h, string job, string mod) =>
        h.Roles.TryGetValue(job + "|" + mod, out var r) ? r : h.Roles[job + "|" + mod] = Role(h.Ws, job, mod);

    /// <summary>What a decision rests on, as this list has it (null = nothing beyond the option itself). Taste: the
    /// answers that bear on the feature (featureJobs: the jobs it does).</summary>
    private static string? Basis(Here h, string mod, SettingRow r, string source, IReadOnlySet<string> featureJobs) => source switch
    {
        _ when source.StartsWith("answer:") => h.Answers.GetValueOrDefault(source[7..])?.Value.Trim() ?? "?",
        _ when source.StartsWith("job:") => RoleOf(h, source[4..], mod),
        _ when source.StartsWith("rule:") => h.Rules.TryGetValue(source[5..], out var t) ? Hashing.Lines([t]) : "?",
        "user" => Extract.Secrets.IsMask(r.User) ? null : r.User,
        "taste" => TasteBasis(h, featureJobs),
        _ => null,
    };

    // ---------------------------------------------------------------- export

    /// <summary>A library entry for one mod of this list: every row Claude or the user decided (groups row by row), the
    /// adapters Claude judged. Null when the mod has neither. Rows decide auto made ("code:") and decisions whose value no
    /// longer fits the sheet are left out.</summary>
    public static (DecisionEntry? Entry, List<string> Notes) Export(MapContext ctx, string mod, HashCache cache, Proofs proofs, Here? shared = null)
    {
        var ws = ctx.Ws;
        var notes = new List<string>();
        var sheet = Sheets.Stored(SheetFile(ws, mod));
        var file = Json.Read<SettingDecisionFile>(SettingDecisions.FileFor(ws, mod));
        // code writes mod / file / button: only an adapter Claude judged (completeness, a note) is worth storing
        var adapters = (shared?.Adapters ?? DeliveryPlan.Adapters(ws)).Where(a => a.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase) && (a.Completeness != null || a.Note != null)).ToList();
        if (file != null && sheet == null) notes.Add("decisions but no sheet (concord sheet): settings left out");
        if ((file == null || sheet == null) && adapters.Count == 0) return (null, notes);
        var h = shared ?? Load(ws);
        var rec = ctx.Inventory.ModsByName[mod];
        var (id, manifest, _) = MapLibrary.Manifest(ctx, mod, cache);
        var e = new DecisionEntry
        {
            Mod = mod, NexusId = rec.NexusId, Version = rec.Version, Plugins = rec.Plugins, ContentId = id,
            DecidedBy = file?.DecidedBy ?? "", ExportedAt = DateTime.Now.ToString("s"),
        };
        if (sheet != null)
        {
            // the jobs each feature does (a row without a known feature: every job of the mod), for taste rows
            var features = FeatureMaps.Load(ctx, mod).Map?.Features ?? [];
            var allJobs = features.SelectMany(f => f.Jobs).ToHashSet(Cmp);
            IReadOnlySet<string> JobsOf(string? feature) =>
                features.FirstOrDefault(f => f.Id.Equals(feature, StringComparison.OrdinalIgnoreCase)) is { } f ? f.Jobs.ToHashSet(Cmp) : allJobs;
            e.Options = sheet.Settings.GroupBy(r => r.Id, Cmp).ToDictionary(g => g.Key, g => Sig(g.First()), Cmp);
            foreach (var r in sheet.Settings.Where(r => !SettingDecisions.IsTemplate(r)))
            {
                var (one, group) = SettingDecisions.For(file, r.Id);
                var (value, reason, source, strength) = one != null ? (one.Value, one.Reason, one.Source, one.Strength)
                    : group != null ? (group.Value, group.Reason, group.Source, group.Strength) : (null, "", "", "");
                if (value == null || ByCode(reason)) continue;
                if (!value.Equals("keep", StringComparison.OrdinalIgnoreCase) && SettingDecisions.ValueProblem(r, value) is { } p && p.StartsWith('!'))
                {
                    notes.Add($"{r.Id}: left out ({p.TrimStart('!')})");
                    continue;
                }
                e.Settings.Add(new LibDecision
                {
                    Id = r.Id, Sig = Sig(r), Proof = proofs.For(r), Value = value, Reason = reason, Source = source,
                    Strength = strength, Feature = one?.Feature, Group = group?.Match, Basis = Basis(h, mod, r, source, JobsOf(one?.Feature)),
                });
            }
        }
        e.Adapters = adapters.Select(a => new LibAdapter(a.File, a.Button, a.Completeness, a.Note, proofs.Adapter(mod, a.File, sheet, manifest))).ToList();
        return (e, notes);
    }

    /// <summary>A library entry for a stored job ranking: its candidates (every mod it was ranked against) by content.</summary>
    public static JobEntry ExportJob(MapContext ctx, JobDecision d, HashCache cache, IReadOnlyList<JobRule> jobs, Here? shared = null)
    {
        var h = shared ?? Load(ctx.Ws);
        var mods = d.Candidates.Select(c => c.Mod).Concat(d.Basis.Keys).Distinct(Cmp).Where(ctx.Inventory.ModsByName.ContainsKey);
        var copy = Json.Clone(d);
        copy.Basis = [];
        return new JobEntry
        {
            Job = d.Job, CriteriaId = CriteriaId(ctx.Ws), Answers = JobAnswers(h.Questions, h.Answers, d, jobs),
            Candidates = mods.Order(Cmp).Select(m => new LibCandidate(m, MapLibrary.Manifest(ctx, m, cache).Id, ctx.Inventory.ModsByName[m].NexusId)).ToList(),
            Decision = copy, ExportedAt = DateTime.Now.ToString("s"),
        };
    }

    private static string CriteriaId(Workspace ws) => Hashing.Lines([Json.Serialize(JobDecisions.Criteria(ws))]);

    /// <summary>The answers a ranking rests on: the questions about its job and the ones it asked itself.</summary>
    private static Dictionary<string, string> JobAnswers(List<BankQuestion> all, IReadOnlyDictionary<string, Answer> answers, JobDecision d, IReadOnlyList<JobRule> jobs) =>
        all.Where(q => Questions.JobsOf(q, jobs).Contains(d.Job, Cmp)).Select(q => q.Id).Concat(d.Questions.Select(q => q.Id))
            .Distinct(Cmp).ToDictionary(q => q, q => answers.GetValueOrDefault(q)?.Value.Trim() ?? "?", Cmp);

    public static string EntryFile(string dir, DecisionEntry e) => Path.Combine(dir, "mods", Slug(e.Mod), e.ContentId[..16] + ".json");

    public static string JobFile(string dir, JobEntry e) =>
        Path.Combine(dir, "jobs", Slug(e.Job), Hashing.Lines(e.Candidates.Select(c => c.ContentId).Order(StringComparer.Ordinal))[..16] + ".json");

    public static string WorldFile(string dir) => Path.Combine(dir, "world-verdicts.json");

    private static string Slug(string s) => Regex.Replace(s, @"[^A-Za-z0-9 ._()\-]", "_").Trim();

    // ---------------------------------------------------------------- load

    public sealed record Library(List<(DecisionEntry Entry, string File)> Mods, List<(JobEntry Entry, string File)> Jobs,
        Dictionary<string, SnWorldVerdict> World);

    public static Library LoadLibrary(IEnumerable<string?> dirs, RunLog log)
    {
        var lib = new Library([], [], new Dictionary<string, SnWorldVerdict>(Cmp));
        foreach (var dir in dirs.OfType<string>().Distinct(Cmp).Where(Directory.Exists))
        {
            foreach (var (sub, add) in new (string, Action<string>)[]
                     {
                         ("mods", f => { if (Json.Read<DecisionEntry>(f) is { Format: Format } e) lib.Mods.Add((e, f)); else log.Warn($"library: {f} is not a {Format} entry"); }),
                         ("jobs", f => { if (Json.Read<JobEntry>(f) is { Format: Format } e) lib.Jobs.Add((e, f)); else log.Warn($"library: {f} is not a {Format} entry"); }),
                     })
                if (Directory.Exists(Path.Combine(dir, sub)))
                    foreach (var f in Directory.EnumerateFiles(Path.Combine(dir, sub), "*.json", SearchOption.AllDirectories))
                        try { add(f); }
                        catch (Exception ex) when (ex is InvalidDataException or IOException) { log.Warn($"library: unreadable {f}: {ex.Message}"); }
            try { foreach (var (k, v) in Json.Read<Dictionary<string, SnWorldVerdict>>(WorldFile(dir)) ?? []) lib.World.TryAdd(k, v); }
            catch (InvalidDataException ex) { log.Warn($"library: {ex.Message}"); }
        }
        return lib;
    }

    // ---------------------------------------------------------------- match

    /// <summary>The best entry for one mod of this list and what of it fits. An entry with the same content first (the
    /// most decisions); else another version of the mod (same Nexus id, name or plugin; the same version first). A stored
    /// decision is reused only when its option is unchanged (Sig), the files defining it are unchanged here (Proof),
    /// what it rested on holds here (Basis), its value still fits, and nothing is decided for that row here yet.</summary>
    public static DecisionMatch Match(MapContext ctx, string mod, Library lib, HashCache cache, Proofs proofs, Here? shared = null)
    {
        var ws = ctx.Ws;
        var rec = ctx.Inventory.ModsByName[mod];
        var none = new DecisionMatch(mod, "none", null, null, false, [], new(Cmp), 0, [], new(Cmp));
        var (id, manifest, _) = MapLibrary.Manifest(ctx, mod, cache);
        var same = lib.Mods.Where(x => x.Entry.ContentId == id).ToList();
        var pick = same.Count > 0
            ? same.OrderByDescending(x => x.Entry.Settings.Count + x.Entry.Adapters.Count).ThenByDescending(x => x.Entry.ExportedAt, StringComparer.Ordinal).First()
            : lib.Mods.Where(x => x.Entry.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase) ||
                                  x.Entry.NexusId is { Length: > 0 } n && n != "0" && n == rec.NexusId ||
                                  x.Entry.Plugins.Intersect(rec.Plugins, Cmp).Any())
                .OrderByDescending(x => x.Entry.Version != null && x.Entry.Version == rec.Version)
                .ThenByDescending(x => x.Entry.ExportedAt, StringComparer.Ordinal).FirstOrDefault();
        if (pick.Entry == null) return none;
        var e = pick.Entry;
        var h = shared ?? Load(ws);
        var sheet = Sheets.Stored(SheetFile(ws, mod));
        var here = Json.Read<SettingDecisionFile>(SettingDecisions.FileFor(ws, mod));
        var rows = (sheet?.Settings ?? []).GroupBy(r => r.Id, Cmp).ToDictionary(g => g.Key, g => g.First(), Cmp);
        var reused = new List<SettingDecision>();
        var back = new Dictionary<string, string>(Cmp);
        var unlocks = new Dictionary<string, int>(Cmp);
        int decidedHere = 0, byOption = 0;
        var tag =$"{e.Mod} {e.Version ?? "?"} ({e.ContentId[..8]})";
        foreach (var d in e.Settings)
        {
            if (sheet == null) { back[d.Id] = "no sheet here (concord sheet)"; continue; }
            if (!rows.TryGetValue(d.Id, out var r)) { back[d.Id] = "option gone"; continue; }
            if (SettingDecisions.For(here, d.Id) is not (null, null)) { decidedHere++; continue; }
            var scriptChanged = proofs.For(r) != d.Proof;
            // "keep" your own value where this list has none of yours: keep would keep this list's value, so the row
            // carries your value from the other list instead
            var (value, reason) = d.Source == "user" && r.User == null && d.Basis != null && !Extract.Secrets.IsMask(d.Basis) && d.Value.Equals("keep", StringComparison.OrdinalIgnoreCase)
                ? (d.Basis, $"your own value on the other list ({Settings.SettingsPage.Shown(r, d.Basis)}); none of yours here")
                : (d.Value, d.Reason);
            var why = Sig(r) != d.Sig ? "option changed"
                : scriptChanged && !SelfDescribing(r) ? "menu script changed (and what the option sets is not known)"
                : BasisProblem(h, mod, r, d, unlocks)
                  ?? (value.Equals("keep", StringComparison.OrdinalIgnoreCase) ? null
                      : SettingDecisions.ValueProblem(r, value) is { } p && p.StartsWith('!') ? "value no longer fits: " + p.TrimStart('!') : null);
            if (why != null) { back[d.Id] = why; continue; }
            if (scriptChanged) byOption++;
            reused.Add(new SettingDecision { Id = d.Id, Value = value, Reason = reason, Source = d.Source, Strength = d.Strength, Feature = d.Feature, Library = tag });
        }
        // the rest of this sheet: options the library never saw, and options it left undecided
        foreach (var r in rows.Values.Where(r => !SettingDecisions.IsTemplate(r) && !back.ContainsKey(r.Id) && reused.All(x => !x.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase))))
            if (SettingDecisions.For(here, r.Id) is (null, null) && e.Settings.All(d => !d.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase)))
                back[r.Id] = e.Options.ContainsKey(r.Id) ? "not stored (decide auto's or undecided there)" : "new option";
        var adapters = new List<Adapter>();
        var current = h.Adapters.Where(a => a.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var a in e.Adapters)
        {
            var mine = current.FirstOrDefault(x => x.File.Equals(a.File, StringComparison.OrdinalIgnoreCase));
            // code writes mod / file / button; the library fills what Claude judged, never over a judgement made here
            if (mine is { Completeness: not null } || mine is { Note: not null } || mine != null && mine.Button != a.Button) continue;
            if (proofs.Adapter(mod, a.File, sheet, manifest) != a.Proof) { back["adapter:" + a.File] = "import file or menu scripts changed"; continue; }
            adapters.Add(new Adapter(mod, a.File, a.Button, a.Completeness, a.Note));
        }
        // exact: the same content and every stored decision fits (reused, or decided here already)
        var storedBack = back.Keys.Count(k => k.StartsWith("adapter:") || e.Settings.Any(d => d.Id.Equals(k, StringComparison.OrdinalIgnoreCase)));
        var verdict = id == e.ContentId && storedBack == 0 && reused.Count + adapters.Count + decidedHere > 0 ? "exact"
            : reused.Count + adapters.Count > 0 ? "partial" : "stale";
        return new DecisionMatch(mod, verdict, pick.File, e.Mod, id == e.ContentId, reused, back, decidedHere, adapters, unlocks, byOption);
    }

    private static string? BasisProblem(Here h, string mod, SettingRow r, LibDecision d, Dictionary<string, int> unlocks)
    {
        if (d.Source == "taste")
        {
            // each answer it rested on, as this list has it; other questions do not matter
            var differ = (d.Basis ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('=', 2))
                .Where(kv => !Same(h.Answers.GetValueOrDefault(kv[0])?.Value.Trim() ?? "?", kv.ElementAtOrDefault(1) ?? "?")).Select(kv => kv[0]).ToList();
            foreach (var q in differ) unlocks[q] = unlocks.GetValueOrDefault(q) + 1;
            return differ.Count == 0 ? null : $"taste: your answers that bear on it differ ({string.Join(", ", differ)})";
        }
        var now = Basis(h, mod, r, d.Source, new HashSet<string>());
        if (d.Source.StartsWith("answer:"))
        {
            if (Same(now, d.Basis)) return null;
            var q = d.Source[7..];
            unlocks[q] = unlocks.GetValueOrDefault(q) + 1;
            return now == "?" ? $"question {q} not answered here (was '{d.Basis}')" : $"answer to {q} differs ('{d.Basis}' there, '{now}' here)";
        }
        if (d.Source.StartsWith("job:")) return Same(now, d.Basis) ? null : $"role in job {d.Source[4..]} differs ({d.Basis} there, {now} here)";
        if (d.Source.StartsWith("rule:")) return Same(now, d.Basis) ? null : $"rule {d.Source[5..]} changed";
        if (d.Source == "user") return now == null || SettingDecisions.Same(r, now, d.Basis) ? null : $"your own value here differs ({Settings.SettingsPage.Shown(r, d.Basis)} there, {Settings.SettingsPage.Shown(r, now)} here)";
        return null;
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes the reused decisions into decisions\settings\&lt;mod&gt;.json (only rows still undecided there) and
    /// the reused adapters into decisions\adapters.json. Returns the rows written.</summary>
    public static int Apply(Workspace ws, DecisionMatch m)
    {
        var path = SettingDecisions.FileFor(ws, m.Mod);
        var f = Json.Read<SettingDecisionFile>(path) ?? new SettingDecisionFile { Mod = m.Mod, DecidedBy = "library", DecidedAt = DateTime.Now.ToString("s") };
        var add = m.Reused.Where(d => SettingDecisions.For(f, d.Id) is (null, null)).ToList();
        if (add.Count > 0)
        {
            f.Settings.AddRange(add);
            Json.Write(path, f);
        }
        if (m.AdaptersReused.Count > 0)
        {
            var all = DeliveryPlan.Adapters(ws);
            all.RemoveAll(a => m.AdaptersReused.Any(x => x.Mod.Equals(a.Mod, StringComparison.OrdinalIgnoreCase) && x.File.Equals(a.File, StringComparison.OrdinalIgnoreCase)));
            all.AddRange(m.AdaptersReused);
            Json.Write(DeliveryPlan.AdaptersFile(ws), all.OrderBy(a => a.Mod, Cmp).ThenBy(a => a.File, Cmp).ToList());
        }
        return add.Count;
    }

    /// <summary>World verdicts are keyed by a hash of the text and the rule: a stored verdict for a candidate of this list's
    /// last world check is its verdict. Returns the verdicts that would be added (written with apply).</summary>
    public static List<string> MatchWorld(Workspace ws, Library lib, bool apply)
    {
        var last = Json.Read<SnWorldCheckReport>(Path.Combine(ws.StateDir, "skyrimnet", "world-check.json"));
        var mine = SnWorldCheck.Verdicts(ws);
        var keys = (last?.Findings ?? []).Where(f => f.Key != null && !mine.ContainsKey(f.Key) && lib.World.ContainsKey(f.Key)).Select(f => f.Key!).Distinct(Cmp).ToList();
        if (apply && keys.Count > 0)
        {
            foreach (var k in keys) mine[k] = lib.World[k];
            Json.Write(SnWorldCheck.VerdictFile(ws), mine);
        }
        return keys;
    }

    /// <summary>A stored ranking fits a job of this list when the job has no ranking here, its candidates here are the
    /// same mods by content (every one it was ranked against, no other scan candidate), the criteria and the job's answers
    /// are the same, and the ranking checks clean against this list's maps. Mod names are this list's.</summary>
    /// <param name="contentId">a mod's content id (MapLibrary.Manifest; memoised by the caller across jobs)</param>
    public static JobMatch MatchJob(MapContext ctx, JobScanResult scan, Library lib, Func<string, string> contentId, IReadOnlyList<JobRule> jobs)
    {
        var ws = ctx.Ws;
        var entries = lib.Jobs.Where(x => x.Entry.Job.Equals(scan.Job, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Entry.ExportedAt, StringComparer.Ordinal).ToList();
        if (entries.Count == 0) return new JobMatch(scan.Job, "none", null, "no entry", null);
        if (File.Exists(JobDecisions.FileFor(ws.DecisionsDir, scan.Job))) return new JobMatch(scan.Job, "here", null, "ranked here already", null);
        // real candidates only (JobScan.Real): a low-score lead is no rival the ranking missed
        var here = scan.Real().Select(c => c.Mod).Where(ctx.Inventory.ModsByName.ContainsKey).ToList();
        var answers = Questions.Answers(ws);
        var crit = CriteriaId(ws);
        var why = "";
        foreach (var (e, file) in entries)
        {
            // each mod it was ranked against, here by content: a scan candidate, else the mod of that name / Nexus id
            var rename = new Dictionary<string, string>(Cmp);
            foreach (var c in e.Candidates)
                if (here.FirstOrDefault(m => contentId(m) == c.ContentId) is { } found ||
                    (found = ctx.Inventory.ModsByName.Values
                        .Where(r => r.Name.Equals(c.Mod, StringComparison.OrdinalIgnoreCase) || c.NexusId is { Length: > 0 } n && n != "0" && r.NexusId == n)
                        .Select(r => r.Name).FirstOrDefault(m => contentId(m) == c.ContentId)) != null)
                    rename[c.Mod] = found;
            var missing = e.Candidates.Where(c => !rename.ContainsKey(c.Mod)).Select(c => c.Mod).ToList();
            var extra = here.Where(m => !rename.Values.Contains(m, Cmp)).ToList();
            var differ = e.Answers.Where(kv => !Same(answers.GetValueOrDefault(kv.Key)?.Value.Trim() ?? "?", kv.Value)).Select(kv => kv.Key).ToList();
            why = missing.Count > 0 ? $"not here by content: {string.Join(", ", missing)}"
                : extra.Count > 0 ? $"other candidates here: {string.Join(", ", extra)}"
                : e.CriteriaId != crit ? "ranking criteria changed"
                : differ.Count > 0 ? $"answers differ: {string.Join(", ", differ)}" : "";
            if (why != "") continue;
            var d = Json.Clone(e.Decision);
            string R(string m) => rename.GetValueOrDefault(m) ?? m;
            foreach (var c in d.Candidates) c.Mod = R(c.Mod);
            foreach (var o in d.Owners) o.Mod = R(o.Mod);
            foreach (var o in d.Others) o.Mod = R(o.Mod);
            foreach (var x in d.Handoffs) x.Mod = R(x.Mod);
            var check = JobDecisions.Check(ctx, d, jobs, JobDecisions.Criteria(ws));
            if (check.Errors.Count > 0) { why = "check: " + string.Join("; ", check.Errors.Take(3)); continue; }
            JobDecisions.SetBasis(ctx, d, scan.Real().Select(c => c.Mod));
            d.DecidedBy = d.DecidedBy.StartsWith("library") ? d.DecidedBy : $"library ({d.DecidedBy})";
            return new JobMatch(scan.Job, "exact", file, d.Provisional ? "reused (provisional: a candidate has no Claude map here)" : "reused", d);
        }
        return new JobMatch(scan.Job, "stale", entries[0].File, why, null); // the latest entry
    }

    // ---------------------------------------------------------------- report

    public static string Render(List<DecisionMatch> mods, List<JobMatch> jobs, List<string> world, Library lib, bool applied)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# Decision library match").AppendLine();
        sb.AppendLine($"Library: {lib.Mods.Count} mod entries, {lib.Jobs.Count} job rankings, {lib.World.Count} world verdicts. " +
                      (applied ? "Applied: reused decisions are written (only rows undecided here)." : "Preview: --apply writes the reused decisions."));
        sb.AppendLine().AppendLine("A decision is reused only when code proves it fits: the same option, the same files defining it, the same " +
                                   "answer / job role / rule / own value it rested on. Everything listed under 'back to work' goes to `decide auto`, then Claude.");
        var unlock = mods.SelectMany(m => m.Unlocks).GroupBy(kv => kv.Key, Cmp).Select(g => (Q: g.Key, N: g.Sum(kv => kv.Value))).OrderByDescending(x => x.N).ToList();
        if (unlock.Count > 0)
        {
            sb.AppendLine().AppendLine("## Answers that decide reuse").AppendLine();
            foreach (var (q, n) in unlock) sb.AppendLine($"- {q}: {n} stored decision(s) rest on another answer (or none here)");
        }
        sb.AppendLine().AppendLine("## Mods").AppendLine();
        foreach (var m in mods.Where(m => m.Verdict != "none").OrderBy(m => m.Mod, Cmp))
        {
            sb.AppendLine($"### {m.Mod}: {m.Verdict}").AppendLine();
            sb.AppendLine($"Entry: {m.From} ({(m.SameContent ? "same content" : "another version")}) - {m.Entry}");
            sb.AppendLine($"Reused {m.Reused.Count} setting(s), {m.AdaptersReused.Count} adapter(s); decided here already {m.DecidedHere}; back to work {m.Back.Count}." +
                          (m.ByOption > 0 ? $" {m.ByOption} reused by the option alone (its menu script changed, what it sets did not)." : ""));
            foreach (var g in m.Back.GroupBy(kv => Regex.Replace(kv.Value, @" \(.*\)$|: .*$", "")).OrderByDescending(g => g.Count()))
                sb.AppendLine($"- {g.Key}: {g.Count()} ({string.Join(", ", g.Take(4).Select(kv => $"`{kv.Key}`"))}{(g.Count() > 4 ? ", ..." : "")})" +
                              (g.First().Value != g.Key ? $" - e.g. {g.First().Value}" : ""));
            sb.AppendLine();
        }
        if (jobs.Count > 0)
        {
            sb.AppendLine("## Job rankings").AppendLine();
            foreach (var j in jobs.Where(j => j.Verdict is not ("none" or "here"))) sb.AppendLine($"- {j.Job}: {j.Verdict} - {j.Why}");
            sb.AppendLine();
        }
        if (world.Count > 0) sb.AppendLine($"## World verdicts").AppendLine().AppendLine($"{world.Count} candidate(s) of the last world check judged before: {string.Join(", ", world)}");
        return sb.ToString();
    }
}
