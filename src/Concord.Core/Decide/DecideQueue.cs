using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Map;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Decide;

/// <summary>One thing to decide: the rows that take one value together. Shape: single | siblings (one key in sibling files
/// of the mod - presets, per-material copies) | repeats (one option repeated in a feature: per crime, per city, per item).
/// Feature = the map feature the rows tune, when they tune one.</summary>
public sealed class QueueItem
{
    public int N { get; set; }
    public string Shape { get; set; } = "single";
    public List<string> Ids { get; set; } = [];
    public string? Feature { get; set; }
    /// <summary>What the item must be checked against: an answered question whose jobs its feature does ("style.survival")
    /// or a job decision that switches it ("job:hud"). Such an item needs its own answer line - the rest line never covers it.</summary>
    public List<string>? Check { get; set; }
}

/// <summary>A mod's decide queue (staging\decide\&lt;mod&gt;.queue.json): its undecided rows as numbered items. Hash = the
/// undecided rows (id, live and user values) it was built from, so an answer to a stale queue is refused.</summary>
public sealed class DecideQueue
{
    public string Mod { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Built { get; set; } = "";
    public List<QueueItem> Items { get; set; } = [];
}

/// <summary>One answer line: the items (or members "N.k") it decides, the value, the source and strength, the reason.</summary>
public sealed record AnswerLine(List<(int Item, int? Member)> Targets, string Value, string Source, bool Required, string Reason, int LineNo);

/// <summary>The compact decide queue (stage S6) and its exceptions-only answers. Code shows Claude only what is left to
/// decide, in one short line per item: rows code already decided are not shown, one setting in sibling files is one item,
/// an option repeated within a feature is one item (members N.1, N.2... when they need different values), and the items
/// are grouped under the feature they tune with the answers and job decisions that bear on the mod. Claude answers with
/// the items it decides and one "rest" line for everything else; code expands that into a decision per row, checks it
/// like any decision file and stores it beside the decisions code made.</summary>
public static class DecideQueues
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    public const string Grammar =
        "Answer (a text file): \"mod: <mod>\", \"queue: <hash>\", then one line per decision \"<items> = <value> | <source> | <reason>\" - " +
        "items like 3, 5-9, 12.2 (member 2 of item 12); source answer:<id> | job:<id> | rule:<id> | user | default-confirmed | taste, " +
        "\"!\" after it for a required value; and \"rest: <value> | <source> | <reason>\" for every item not listed (usually keep). " +
        "Items marked [check C1,...] fall under one of your answers or a job decision (the Checks line names them): each needs its own line (keep is fine, with the reason).";
    public const string RulesLine =
        "Rules: A3 your value wins; B11 canned chatter off where the AI covers it; B12 HUD; B13 hotkeys (concord_hotkeys first); B14 logging off.";

    /// <summary>One batch file of several mods' queues: the grammar and the rules line once at the top, not once per mod
    /// (~140 tokens a mod).</summary>
    public static string Batch(IEnumerable<string> queueTexts) =>
        "Answer every mod below in one file: a \"mod:\" block per mod. " + Grammar + "\n" + RulesLine + "\n\n" +
        string.Join("\n\n", queueTexts.Select(t => string.Join("\n", t.Replace("\r\n", "\n").Split('\n').Where(l => l != Grammar && l != RulesLine))));

    public static string Dir(Workspace ws) => Path.Combine(ws.StagingDir, "decide");
    public static string FileFor(Workspace ws, string mod) =>
        Path.Combine(Dir(ws), string.Concat(mod.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".queue.json");

    public static string Hash(IEnumerable<SettingRow> rows) =>
        Hashing.Lines(rows.Select(r => $"{r.Id}|{r.Live}|{r.User}").Order(StringComparer.Ordinal))[..10];

    /// <summary>The undecided rows of a mod (after its stored decisions).</summary>
    public static List<SettingRow> Undecided(SheetFile sheet, SettingDecisionFile? f, IReadOnlyDictionary<string, Answer> answers,
        IReadOnlyCollection<string> jobIds) =>
        SettingDecisions.Check(sheet, f ?? new SettingDecisionFile { Mod = sheet.Mod }, answers, jobIds).Undecided;

    public static (DecideQueue Queue, string Text) Build(Workspace ws, MapContext ctx, SheetFile sheet, SettingDecisionFile? f,
        IReadOnlyDictionary<string, Answer> answers, IReadOnlyCollection<string> jobIds, JobSwitches.Resolver resolver,
        IReadOnlyDictionary<string, string>? jobRows = null)
    {
        var rows = Undecided(sheet, f, answers, jobIds);
        var q = new DecideQueue { Mod = sheet.Mod, Hash = Hash(rows), Built = DateTime.Now.ToString("s") };
        // the feature each row tunes (the first, when several)
        var (map, stale) = FeatureMaps.Load(ctx, sheet.Mod);
        var featureOf = new Dictionary<string, Feature>(Cmp);
        if (map != null)
            foreach (var feat in map.Features)
                foreach (var c in feat.Controls.Concat(feat.Triggers.SelectMany(t => t.Controls)))
                    foreach (var r in resolver.Resolve(c, sheet.Mod))
                        featureOf.TryAdd(r.Id, feat);
        // answered questions (deferred ones too: "ask me when it comes up" is asked then) by the jobs whose settings they decide
        var allJobs = Rules.Jobs(ws);
        var answeredByJob = Questions.All(ws).Where(x => answers.ContainsKey(x.Id) && (x.Affects.Count == 0 || x.Affects.Contains("S6")))
            .SelectMany(x => Questions.JobsOf(x, allJobs).Select(j => (Job: j, x.Id))).GroupBy(x => x.Job, Cmp)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).Distinct(Cmp).ToList(), Cmp);
        string Section(SettingRow r) => featureOf.TryGetValue(r.Id, out var ft) ? "f:" + ft.Id
            : r.Source == "mcm" && r.Kind == "text" ? "z:buttons" : "u:" + (r.Source == "config" ? r.File : r.MenuName ?? r.Menu);

        // items: one key of sibling files, then options repeated within a section, then single rows
        var items = new List<(string Section, string Shape, List<SettingRow> Rows)>();
        var taken = new HashSet<string>(Cmp);
        foreach (var set in SiblingFiles(rows))
            foreach (var g in rows.Where(r => r.Source == "config" && set.Contains(r.File!)).GroupBy(r => r.Key!, Cmp).Where(g => g.Count() >= 2))
            {
                items.Add((Section(g.First()), "siblings", g.OrderBy(r => r.File, Cmp).ToList()));
                taken.UnionWith(g.Select(r => r.Id));
            }
        foreach (var g in rows.Where(r => !taken.Contains(r.Id))
                     .GroupBy(r => (Section(r), r.Source, r.Menu, r.Kind, r.Label, r.Min, r.Max, Choices: string.Join("|", r.Choices ?? [])))
                     .Where(g => g.Count() >= 2 && g.Key.Source != "config"))
        {
            items.Add((g.Key.Item1, "repeats", g.ToList()));
            taken.UnionWith(g.Select(r => r.Id));
        }
        items.AddRange(rows.Where(r => !taken.Contains(r.Id)).Select(r => (Section(r), "single", new List<SettingRow> { r })));

        // sections: features in map order, then rows tied to no feature by menu / file, buttons and information lines last
        var order = map?.Features.Select((ft, i) => ("f:" + ft.Id, i)).ToDictionary(x => x.Item1, x => x.i) ?? [];
        int Rank(string s) => s.StartsWith("f:") ? order.GetValueOrDefault(s, 9999) : s.StartsWith("u:") ? 100_000 : 200_000;
        var sb = new StringBuilder();
        var decided = sheet.Settings.Count(r => !SettingDecisions.IsTemplate(r)) - rows.Count;
        sb.AppendLine($"# Decide queue: {sheet.Mod} (queue {q.Hash})");
        sb.AppendLine($"{rows.Count} undecided settings as {items.Count} items; {decided} more are decided already (your values, code rules, earlier decisions) and not shown." +
                      (map == null ? " No feature map." : stale ? " Its feature map is stale." : ""));
        foreach (var line in Context(ws, sheet.Mod, map, answers)) sb.AppendLine(line);
        sb.AppendLine(Grammar);
        // items list the checks by short key (C1, C2...); the header names each once
        var body = new StringBuilder();
        var keys = new Dictionary<string, string>(Cmp);
        string Key(string check) => keys.TryGetValue(check, out var k) ? k : keys[check] = "C" + (keys.Count + 1);
        var n = 0;
        foreach (var sec in items.GroupBy(i => i.Section).OrderBy(g => Rank(g.Key)).ThenBy(g => g.Key, Cmp))
        {
            body.AppendLine().AppendLine(SectionTitle(sec.Key, map));
            string? sub = null;
            foreach (var it in sec.OrderBy(i => i.Rows[0].Source).ThenBy(i => i.Rows[0].Page ?? "", Cmp).ThenBy(i => i.Rows[0].Index))
            {
                var r0 = it.Rows[0];
                var where = it.Shape == "siblings" ? $"the same key in {it.Rows.Count} files (members .1-.{it.Rows.Count} in this order): " +
                                                     string.Join(", ", it.Rows.Select(r => Path.GetFileName(r.File)))
                    : r0.Source == "config" ? r0.File : $"{r0.MenuName ?? r0.Menu}{(r0.Page != null && it.Shape == "single" ? " > " + r0.Page : "")}" +
                                                       $"{(r0.Section != null && it.Shape == "single" ? " > " + r0.Section : "")}";
                if (where != sub) { body.AppendLine($"  {where}:"); sub = where; }
                // what the item must be checked against: answered questions whose jobs its feature does, job decisions
                // that switch one of its rows
                var feat = featureOf.GetValueOrDefault(r0.Id);
                var check = (feat?.Jobs ?? []).SelectMany(j => answeredByJob.GetValueOrDefault(j) ?? []).Distinct(Cmp)
                    .Concat(it.Rows.Select(r => jobRows?.GetValueOrDefault(r.Id)).OfType<string>().Select(j => "job:" + j).Distinct(Cmp)).ToList();
                q.Items.Add(new QueueItem { N = ++n, Shape = it.Shape, Ids = it.Rows.Select(r => r.Id).ToList(), Feature = feat?.Id, Check = check.Count > 0 ? check : null });
                body.AppendLine(Line(n, it.Shape, it.Rows) + (check.Count > 0 ? $" [check {string.Join(",", check.Select(Key))}]" : ""));
            }
        }
        if (keys.Count > 0)
            sb.AppendLine("Checks (marked items need their own line): " + string.Join("; ", keys.Select(kv =>
                $"{kv.Value} = {(kv.Key.StartsWith("job:") ? "job decision " + kv.Key[4..] : $"answer {kv.Key} = {answers.GetValueOrDefault(kv.Key)?.Value}")}")));
        sb.Append(body);
        return (q, sb.ToString());
    }

    /// <summary>Files of the mod whose key sets overlap 80% or more (five keys at least): presets and per-material copies.</summary>
    private static List<HashSet<string>> SiblingFiles(List<SettingRow> rows)
    {
        var byFile = rows.Where(r => r.Source == "config" && r.File != null && r.Key != null).GroupBy(r => r.File!, Cmp)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Key!).ToHashSet(Cmp), Cmp);
        var sets = new List<HashSet<string>>();
        var files = byFile.Keys.OrderBy(x => x, Cmp).ToList();
        for (var i = 0; i < files.Count; i++)
            for (var j = i + 1; j < files.Count; j++)
            {
                var (a, b) = (byFile[files[i]], byFile[files[j]]);
                if (a.Count < 5 || b.Count < 5 || a.Count(b.Contains) < 0.8 * Math.Max(a.Count, b.Count)) continue;
                var set = sets.FirstOrDefault(s => s.Contains(files[i]) || s.Contains(files[j]));
                if (set == null) sets.Add(set = new HashSet<string>(Cmp));
                set.Add(files[i]);
                set.Add(files[j]);
            }
        return sets;
    }

    private static string SectionTitle(string key, FeatureMap? map)
    {
        if (key.StartsWith("f:"))
        {
            var ft = map?.Features.FirstOrDefault(f => f.Id == key[2..]);
            return ft == null ? $"## {key[2..]}"
                : $"## {ft.Name} ({ft.Id}; {ft.Kind}{(ft.Jobs.Count > 0 ? "; jobs " + string.Join(", ", ft.Jobs) : "")}) - {One(ft.What, 140)}";
        }
        return key == "z:buttons" ? "## Buttons and information lines (MCM text options; keep = leave unpressed)" : $"## Not tied to a mapped feature: {key[2..]}";
    }

    /// <summary>One item: number, kind (MCM), label, the value now (default when it differs), range or choices, the help,
    /// for repeats where each member sits - in one short line.</summary>
    private static string Line(int n, string shape, List<SettingRow> rows)
    {
        var r = rows[0];
        var label = r.Source == "config" ? r.Key! : r.Label;
        var vals = rows.Select(x => x.Live ?? "?").Distinct().ToList();
        var now = vals.Count == 1 ? vals[0] : string.Join(" / ", rows.Select(x => x.Live ?? "?"));
        var def = r.Default is { Length: > 0 } && !(vals.Count == 1 && SettingDecisions.Same(r, vals[0], r.Default)) ? $" (def {One(r.Default, 30)})" : "";
        var range = r.Min != null || r.Max != null ? $" {r.Min}..{r.Max}" : "";
        var choices = r.Choices is { Count: > 0 } c ? " {" + string.Join(", ", c.Take(6).Select(x => One(x, 24))) + (c.Count > 6 ? $", +{c.Count - 6}" : "") + "}" : "";
        var kind = r.Source == "config" ? "" : r.Kind switch { "toggle" => " on/off", "slider" => " num", "keymap" => " key", _ => " " + r.Kind };
        var count = rows.Count > 1 ? $" x{rows.Count}" : "";
        var help = r.Help is { Length: > 0 } h ? " - " + One(h, 80) : "";
        var places = shape == "repeats"
            ? rows.Select(x => x.Page ?? x.Section ?? "").Distinct().ToList() is { Count: > 1 } p
                ? $" [.1-.{rows.Count}: {string.Join(", ", p.Take(8).Select(x => One(x, 20)))}{(p.Count > 8 ? $", +{p.Count - 8}" : "")}]" : ""
            : "";
        return $"{n}{kind}{count} {One(label, 60)} = {One(now, 40)}{def}{range}{choices}{help}{places}";
    }

    private static string One(string s, int max)
    {
        s = Regex.Replace(s.Replace("\\n", " "), @"\s+", " ").Trim();
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }

    /// <summary>What bears on the mod: the answers whose jobs its features do, its job decisions (owned jobs, its features
    /// switched off or handed off), the rules.</summary>
    private static List<string> Context(Workspace ws, string mod, FeatureMap? map, IReadOnlyDictionary<string, Answer> answers)
    {
        var lines = new List<string>();
        var modJobs = (map?.Features.SelectMany(f => f.Jobs) ?? []).ToHashSet(Cmp);
        var jobs = Rules.Jobs(ws);
        var bearing = Questions.All(ws).Where(q => answers.ContainsKey(q.Id) && Questions.JobsOf(q, jobs).Any(modJobs.Contains))
            .Select(q => $"{q.Id} = {answers[q.Id].Value}").ToList();
        if (bearing.Count > 0) lines.Add("Answers that bear on it: " + string.Join("; ", bearing));
        var dir = Path.Combine(ws.DecisionsDir, "jobs");
        var owns = new List<string>();
        var others = new List<string>();
        if (Directory.Exists(dir))
            foreach (var path in Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal))
            {
                if (Json.Read<JobDecision>(path) is not { } jd) continue;
                owns.AddRange(jd.Owners.Where(o => o.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase))
                    .Select(o => $"{jd.Job}{(o.Context is { Length: > 0 } c && c != "all" ? " (" + c + ")" : "")}"));
                others.AddRange(jd.Others.Where(o => o.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(o => $"{jd.Job}: {o.Feature} -> {o.Action}"));
            }
        if (owns.Count > 0) lines.Add("Owns: " + string.Join(", ", owns));
        if (others.Count > 0) lines.Add("Job decisions on its features (required): " + string.Join("; ", others));
        lines.Add(RulesLine);
        return lines;
    }

    // ------------------------------------------------------------------ answers

    private static readonly Regex Target = new(@"^(\d+)(?:\.(\d+))?(?:-(\d+))?$", RegexOptions.CultureInvariant);

    /// <summary>An answer file's blocks, one per "mod:" line (a batch answers several mods in one file); line numbers in
    /// each block's errors count from its "mod:" line.</summary>
    public static List<string> Blocks(string text)
    {
        var blocks = new List<string>();
        var cur = new StringBuilder();
        var hasMod = false;
        foreach (var raw in text.Split('\n'))
        {
            var isMod = raw.TrimStart().StartsWith("mod:", StringComparison.OrdinalIgnoreCase);
            if (isMod && hasMod)
            {
                blocks.Add(cur.ToString());
                cur.Clear();
            }
            hasMod |= isMod;
            cur.Append(raw).Append('\n');
        }
        if (hasMod) blocks.Add(cur.ToString());
        return blocks;
    }

    /// <summary>Reads an answer: mod, queue hash, the rest line and the item lines; errors name the line.</summary>
    public static (string? Mod, string? Hash, AnswerLine? RestLine, List<AnswerLine> Lines, List<string> Errors) Parse(string text)
    {
        string? mod = null, hash = null;
        AnswerLine? rest = null;
        var lines = new List<AnswerLine>();
        var errors = new List<string>();
        var no = 0;
        foreach (var raw in text.Split('\n'))
        {
            no++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("mod:", StringComparison.OrdinalIgnoreCase)) { mod = line[4..].Trim(); continue; }
            if (line.StartsWith("queue:", StringComparison.OrdinalIgnoreCase)) { hash = line[6..].Trim(); continue; }
            var isRest = line.StartsWith("rest:", StringComparison.OrdinalIgnoreCase);
            string head, tail;
            if (isRest) (head, tail) = ("", line[5..]);
            else
            {
                var eq = line.IndexOf('=');
                if (eq < 0) { errors.Add($"line {no}: no '=' (\"<items> = <value> | <source> | <reason>\")"); continue; }
                (head, tail) = (line[..eq].Trim(), line[(eq + 1)..]);
            }
            var parts = tail.Split('|');
            if (parts.Length < 3) { errors.Add($"line {no}: needs \"<value> | <source> | <reason>\""); continue; }
            var value = parts[0].Trim();
            var source = parts[1].Trim();
            var required = source.EndsWith('!');
            source = source.TrimEnd('!').Trim();
            var reason = string.Join("|", parts.Skip(2)).Trim();
            if (value.Length == 0 || source.Length == 0 || reason.Length == 0) { errors.Add($"line {no}: value, source and reason are all needed"); continue; }
            var targets = new List<(int, int?)>();
            if (!isRest)
                foreach (var tok in head.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var m = Target.Match(tok);
                    if (!m.Success) { errors.Add($"line {no}: '{tok}' is no item (3, 5-9, 12.2, 12.2-4)"); continue; }
                    var a = int.Parse(m.Groups[1].Value);
                    int? member = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : null;
                    var to = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : (int?)null;
                    if (member is { } k) for (var x = k; x <= (to ?? k); x++) targets.Add((a, x));
                    else for (var x = a; x <= (to ?? a); x++) targets.Add((x, null));
                }
            var al = new AnswerLine(targets, value, source, required, reason, no);
            if (isRest) rest = al; else lines.Add(al);
        }
        if (mod == null) errors.Add("no \"mod:\" line");
        if (hash == null) errors.Add("no \"queue:\" line");
        return (mod, hash, rest, lines, errors);
    }

    /// <summary>The decision file an answer makes: the stored decisions plus one decision per queued row - from the item
    /// lines (later lines win, so "12 = 3" then "12.4 = 5" works), else from the rest line. Values are checked per row.</summary>
    public static (SettingDecisionFile File, int FromLines, int FromRest, List<string> Errors) Apply(DecideQueue q, SheetFile sheet,
        SettingDecisionFile? existing, AnswerLine? rest, List<AnswerLine> lines)
    {
        var errors = new List<string>();
        var rows = sheet.Settings.ToDictionary(r => r.Id, Cmp);
        var items = q.Items.ToDictionary(i => i.N);
        var chosen = new Dictionary<string, SettingDecision>(Cmp);
        void Decide(QueueItem it, string id, AnswerLine l)
        {
            if (!rows.TryGetValue(id, out var r)) { errors.Add($"line {l.LineNo}: item {it.N}: setting {id} is no longer on the sheet - build the queue again"); return; }
            // an error ("!" first) refuses the line for this row; a warning (a slider outside its range) shows in the check
            if (SettingDecisions.ValueProblem(r, l.Value) is { } p && p.StartsWith('!'))
            {
                errors.Add($"line {l.LineNo}: item {it.N} \"{r.Label}\": {p.TrimStart('!')}");
                return;
            }
            chosen[id] = new SettingDecision
            {
                Id = id, Value = l.Value.Equals("keep", StringComparison.OrdinalIgnoreCase) ? "keep" : l.Value, Source = l.Source,
                Strength = l.Required ? "required" : "suggested", Reason = l.Reason, Feature = it.Feature,
            };
        }
        foreach (var l in lines)
            foreach (var (n, member) in l.Targets)
            {
                if (!items.TryGetValue(n, out var it)) { errors.Add($"line {l.LineNo}: no item {n} (the queue has 1-{q.Items.Count})"); continue; }
                if (member is { } k)
                {
                    if (k < 1 || k > it.Ids.Count) { errors.Add($"line {l.LineNo}: item {n} has members {n}.1-{n}.{it.Ids.Count}"); continue; }
                    Decide(it, it.Ids[k - 1], l);
                }
                else foreach (var id in it.Ids) Decide(it, id, l);
            }
        var fromLines = chosen.Count;
        // an item that falls under an answer or a job decision is decided on its own line, never by the rest line
        foreach (var it in q.Items.Where(i => i.Check is { Count: > 0 } && i.Ids.Any(id => !chosen.ContainsKey(id))))
            errors.Add($"item {it.N} is marked [check: {string.Join(", ", it.Check!)}] - decide it on its own line (keep is fine, with the reason)");
        var fromRest = 0;
        if (rest != null)
            foreach (var it in q.Items)
                foreach (var id in it.Ids.Where(id => !chosen.ContainsKey(id)))
                {
                    Decide(it, id, rest);
                    fromRest++;
                }
        var file = existing ?? new SettingDecisionFile { Mod = sheet.Mod };
        file.DecidedBy = string.IsNullOrEmpty(file.DecidedBy) ? "Claude (concord decide answer)" : file.DecidedBy.Contains("decide answer") ? file.DecidedBy : file.DecidedBy + " + Claude (concord decide answer)";
        file.Settings.RemoveAll(d => chosen.ContainsKey(d.Id));
        file.Settings.AddRange(chosen.Values);
        return (file, fromLines, fromRest, errors);
    }
}
