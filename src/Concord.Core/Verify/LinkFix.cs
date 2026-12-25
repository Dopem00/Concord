using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One edit of the patch: houseCARL's apply op on the record's winning version. Verb Remove (a list entry by Key,
/// or a whole nullable field without one), SetAtIndex (a list entry pointed elsewhere) or Set (a field pointed
/// elsewhere). Path = where the broken link sits as houseCARL reads it ("Items[2].Item.Item"); Words = the step in plain
/// words.</summary>
public sealed record LinkFixOp(string Path, string Target, string Verb, string FieldPath, string? Key, string? Value, string Words);

/// <summary>One record with broken links: the plugin the check found them in, the version the game uses (Winner), the
/// links (Targets), the edits, and why it is left out (Skip, null = it goes into the patch).</summary>
public sealed class LinkFixRecord
{
    public string FormId { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string? Mod { get; set; }
    public string? Type { get; set; }
    public string? EditorId { get; set; }
    public string? Winner { get; set; }
    public List<string> Targets { get; set; } = [];
    public List<LinkFixOp> Ops { get; set; } = [];
    public string? Skip { get; set; }
    /// <summary>Links the edits leave as they are (a condition row), each in plain words.</summary>
    public List<string> Left { get; set; } = [];
}

/// <summary>A plugin that names a master the list does not have: no patch helps (the game does not start with it), so
/// the step is the master itself (Get: turned on when it is here, else installed) or the plugin off (Off = the undoable
/// 'mo2 set' command).</summary>
public sealed record MissingMasterStep(string Plugin, string? Mod, List<string> Masters, string Off, string? Get = null)
{
    /// <summary>Get, also for a plan an older Concord wrote.</summary>
    internal string Step => Get ?? "install " + string.Join(", ", Masters);
}

public sealed class LinkFixPlan
{
    public string Taken { get; set; } = "";
    /// <summary>When the plugin check that found the links ran.</summary>
    public string? Checked { get; set; }
    public List<LinkFixRecord> Records { get; set; } = [];
    public List<MissingMasterStep> MissingMasters { get; set; } = [];
    public Dictionary<string, string> Repoint { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Notes { get; set; } = [];
    public int Fixed => Records.Count(r => r.Skip == null);
    public int Edits => Records.Where(r => r.Skip == null).Sum(r => r.Ops.Count);
}

/// <summary>A link fix written: the patch's mod folder and plugin (sha256 as written), the records it fixed, the read-back,
/// and the undo (Outcome "undone ...", the folder moved into Kept).</summary>
public sealed class LinkFixSession
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public string ModDir { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string? Sha { get; set; }
    public int Records { get; set; }
    public int Edits { get; set; }
    public List<string> FormIds { get; set; } = [];
    public string? ReadBack { get; set; }
    /// <summary>houseCARL's check of the written patch found none of its broken links left.</summary>
    public bool Verified { get; set; }
    public string? Outcome { get; set; }
    public string? Kept { get; set; }
    public string? LedgerId { get; set; }
    /// <summary>The link fix a refresh made this one in place of.</summary>
    public string? Replaces { get; set; }
    /// <summary>The Concord process that had houseCARL write the patch, on record before it did and gone when it was done:
    /// still there later, the fix was stopped half way.</summary>
    public int? Writing { get; set; }
}

/// <summary>Broken links (ROADMAP 2.5): an override patch, written by houseCARL into a NEW mod folder, that removes the
/// links into records no plugin defines or points them at a record the user names, from the plugin check's findings (all
/// of them: houseCARL's own check file, not the 10 per plugin hccheck.json keeps). Each record is read as the game uses
/// it (its winner), so the patch edits what the game sees; a link in a condition row is left to the user (removing a
/// condition changes when something applies), and so is every link whose removal is not sure to change nothing else
/// (Uncertain: a quest alias, a recipe, a form list, the kinds the game puts together from many plugins). houseCARL dry-runs every record first; a record it refuses is left out
/// with its reason. Missing masters get a step instead (a patch cannot make a plugin load without its master). Undo =
/// the mod folder moved into Concord's backups.</summary>
public static partial class LinkFix
{
    public const string PatchName = "Concord Link Fix";

    public static string PlanFile(Work.Workspace ws) => Path.Combine(ws.StateDir, "linkfix.json");
    public static string SessionsDir(string stateDir) => Path.Combine(stateDir, "linkfix-changes");

    /// <summary>Records read per houseCARL call.</summary>
    public const int Batch = 25;

    /// <summary>The check's findings: every row of houseCARL's own check files in cache\housecarl (hc_check_*.jsonl), else
    /// the findings hccheck.json lists. Only open dangling links (the engine's own forms and the links the game never meets left out) and missing masters.</summary>
    /// <param name="masters">HcCheck.MastersOf: tells the engine's own forms in a plugin whose first master is not Skyrim.esm.</param>
    public static List<HcFinding> Findings(string houseCarlCache, HcCheckReport? report, List<string> notes,
        IReadOnlyDictionary<string, List<string>>? masters = null)
    {
        var found = new List<HcFinding>();
        var files = Directory.Exists(houseCarlCache) ? Directory.GetFiles(houseCarlCache, "hc_check_*.jsonl") : [];
        foreach (var f in files)
            try { found.AddRange(HcCheck.Parse(File.ReadLines(f)).Findings); }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { notes.Add($"{Path.GetFileName(f)} not read: {e.Message}"); }
        if (found.Count == 0 && report != null)
        {
            found.AddRange(report.Rows.SelectMany(r => r.Findings));
            var shown = found.Where(f => f.CountKey == "dangling").Select(f => (f.Plugin.ToLowerInvariant(), f.Target?.ToLowerInvariant())).Distinct().Count();
            var open = report.Rows.Sum(r => r.Open.GetValueOrDefault("dangling"));
            if (open > shown) notes.Add($"the plugin check keeps {shown} of {open} broken links in its summary (houseCARL's own file is gone): run the plugin check again for all of them");
        }
        // "none" is no answer for a plugin nobody could read
        var left = (report?.Rows ?? []).Where(r => r.Open.ContainsKey(HcCheck.UnreadPlugin)).Select(r => r.Plugin).ToList();
        if (left.Count > 0) notes.Add($"houseCARL could not read {(left.Count == 1 ? "1 plugin, so its links" : $"{left.Count} plugins, so their links")} were not looked at: {string.Join(", ", left.Take(5))}{(left.Count > 5 ? ", ..." : "")}");
        notes.AddRange((report?.Notes ?? []).Where(n => n.Contains("did not check") && n.Contains("errors: ")));
        // the plugins the last check swept: a finding of a plugin no longer checked is left out
        var swept = report?.Rows.Select(r => r.Plugin).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unread = HcCheck.Unread(found);
        var elsewhere = (report?.Elsewhere ?? []).Select(LinkWinners.Key).ToHashSet();
        return found.Where(f => f.Family == "errors" && (MissingMaster(f) || f.Class == "dangling" && HcCheck.NotBroken(f, masters, unread) == null && !elsewhere.Contains(LinkWinners.Key(f))))
            .Where(f => swept == null || swept.Count == 0 || swept.Contains(f.Plugin))
            .DistinctBy(f => (f.Class, f.Plugin.ToLowerInvariant(), f.FormId?.ToLowerInvariant(), f.Target?.ToLowerInvariant(), f.Detail))
            .ToList();
    }

    /// <summary>houseCARL's row class is missing_master (its findings= token is missing_masters; both are read).</summary>
    public static bool MissingMaster(HcFinding f) => f.Class is "missing_master" or "missing_masters";

    /// <summary>"A=B;C=D" (each a FormID 'XXXXXX:Plugin.esp'): the links to point elsewhere instead of removing them.</summary>
    public static Dictionary<string, string> ParseRepoint(string? text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in (text ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var p = pair.Split('=', StringSplitOptions.TrimEntries);
            if (p.Length != 2 || !FormIdText().IsMatch(p[0]) || !FormIdText().IsMatch(p[1]))
                throw new InvalidOperationException($"repoint '{pair}': OLD=NEW, each a FormID like 0123AB:Plugin.esp");
            d[p[0]] = p[1];
        }
        return d;
    }

    [GeneratedRegex(@"^[0-9A-Fa-f]{6}:[^:;=]+\.(esp|esm|esl)$", RegexOptions.IgnoreCase)]
    private static partial Regex FormIdText();

    /// <summary>The innermost list element of a path: "A.B[2].C[5].D" -> ("A.B[2].C", 5, ".D").</summary>
    [GeneratedRegex(@"^(?<list>.+)\[(?<i>\d+)\](?<rest>(\.[^\[\]]+)*)$")]
    private static partial Regex LastIndex();

    /// <summary>Record kinds the game or its tools put together from many plugins, or that hold lists the Creation Kit
    /// makes: a patch with one whole copy of such a record can undo what other mods add to it.</summary>
    private static readonly HashSet<string> Merged = new(StringComparer.OrdinalIgnoreCase)
        { "NavigationMeshInfoMap", "NavigationMesh", "Worldspace", "Cell", "Region", "Location" };

    /// <summary>Lists whose entry is nothing but the link: an entry the game cannot find does nothing, and nothing goes by its
    /// place. (The list, and where in the entry the link sits.)</summary>
    private static readonly HashSet<(string, string)> WholeEntry =
    [
        ("ActorEffect", ""), ("Keywords", ""), ("HeadParts", ""), ("Armature", ""), ("AdditionalRaces", ""), ("Packages", ""), ("Items", ""),
        ("Entries", ".Data.Reference"), ("Items", ".Item.Item"), ("Factions", ".Faction"), ("Perks", ".Perk"), ("Properties", ".Object"),
    ];

    /// <summary>Single links a record is built on, or whose absence means something else than a link into nothing (a dialogue
    /// line without PreviousDialog goes to another place in its topic).</summary>
    private static readonly HashSet<string> Needed = ["PreviousDialog", "Base", "Race", "Quest", "Topic"];

    /// <summary>Why taking this link out is not sure to be right, or null: it changes nothing but the broken link.</summary>
    public static string? Uncertain(string path, string target, string? type)
    {
        if (HcCheck.LowId(target)) return $"{path}: {target} is in the range the game keeps for its own forms (below 0x800), so the link may work";
        if (type != null && Merged.Contains(type)) return $"{path}: names {target}, but the game puts this kind of record together from many mods, and a patch of it could undo what they add";
        if (path.Contains("Conditions[", StringComparison.Ordinal))
            return $"{path}: a condition names {target}; removing the condition would change when this applies - point it at a record (repoint) or fix it by hand";
        if (type == "ConstructibleObject") return $"{path}: a recipe names {target}; without it the recipe could cost less or turn up where it should not";
        var m = LastIndex().Match(path);
        if (!m.Success)
            return Needed.Contains(path.Split('.')[^1]) ? $"{path}: names {target}, but the record needs this link; removing it could do more than the broken link does" : null;
        var name = m.Groups["list"].Value.Split('.')[^1].Split('[')[0];
        if (type == "FormList") return $"{path}: names {target}; a script may go by the places in this list, and removing one moves the rest";
        return WholeEntry.Contains((name, m.Groups["rest"].Value)) ? null
            : $"{path}: names {target}; taking an entry out of {name} could change more than the broken link";
    }

    /// <summary>The edit for one broken link at path (as houseCARL reads it). to: where to point it (null = remove).
    /// Null when the link is left to the user (Uncertain) - then why says so.</summary>
    public static LinkFixOp? OpFor(string path, string target, string? to, out string? why, string? type = null)
    {
        why = to == null ? Uncertain(path, target, type) : null;
        if (why != null) return null;
        var m = LastIndex().Match(path);
        if (m.Success)
        {
            var list = m.Groups["list"].Value;
            var key = m.Groups["i"].Value;
            var rest = m.Groups["rest"].Value;
            var name = list.Split('.')[^1].Split('[')[0];
            if (rest.Length == 0)
                return to != null
                    ? new LinkFixOp(path, target, "SetAtIndex", list, key, to, $"{name} entry {key}: point it at {to} instead of {target}")
                    : new LinkFixOp(path, target, "Remove", list, key, null, $"{name} entry {key}: remove it (it names {target}, which no plugin defines)");
            return to != null
                ? new LinkFixOp(path, target, "Set", path, null, to, $"{path}: point it at {to} instead of {target}")
                : new LinkFixOp(path, target, "Remove", list, key, null, $"{name} entry {key}: remove the whole entry (its {rest.TrimStart('.')} names {target}, which no plugin defines)");
        }
        return to != null
            ? new LinkFixOp(path, target, "Set", path, null, to, $"{path}: point it at {to} instead of {target}")
            : new LinkFixOp(path, target, "Remove", path, null, null, $"{path}: clear it (it names {target}, which no plugin defines)");
    }

    /// <summary>The edits of one record from its fields as houseCARL reads them ([{path, value}]): every field whose value
    /// is one of the targets. Two links in one list entry make one removal; removals in one list go from the last entry to
    /// the first, so each index still names the entry the read named.</summary>
    public static (List<LinkFixOp> Ops, List<string> Left, bool Cut) OpsFor(JsonArray fields, IReadOnlyCollection<string> targets,
        IReadOnlyDictionary<string, string> repoint, string? type = null)
    {
        var ops = new List<LinkFixOp>();
        var left = new List<(string Path, string Why)>();
        var cut = false;
        foreach (var f in fields)
        {
            var path = f?["path"]?.GetValue<string>();
            if (path == null) continue;
            if (path == "…" || path == "...") { cut = true; continue; }
            if (f!["value"] is not JsonValue v || !v.TryGetValue<string>(out var value)) continue;
            if (path.EndsWith("FormKey", StringComparison.Ordinal)) continue;
            var target = targets.FirstOrDefault(t => t.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target == null) continue;
            if (OpFor(path, target, repoint.GetValueOrDefault(target), out var why, type) is { } op) ops.Add(op);
            else if (why != null) left.Add((path, why));
        }
        ops = ops.DistinctBy(o => (o.Verb, o.FieldPath, o.Key)).ToList();
        var removes = ops.Where(o => o.Verb == "Remove" && o.Key != null).OrderBy(o => o.FieldPath, StringComparer.Ordinal)
            .ThenByDescending(o => int.Parse(o.Key!)).ToList();
        // a field set inside an entry that is removed as well would point at another entry once the removal ran
        var gone = removes.Select(o => $"{o.FieldPath}[{o.Key}]").ToHashSet(StringComparer.Ordinal);
        var rest = ops.Where(o => !(o.Verb == "Remove" && o.Key != null)).Where(o => !gone.Any(g => o.FieldPath.StartsWith(g + ".", StringComparison.Ordinal))).ToList();
        return ([.. rest, .. removes], left.Where(l => !gone.Any(g => l.Path.StartsWith(g + ".", StringComparison.Ordinal))).Select(l => l.Why).ToList(), cut);
    }

    /// <summary>houseCARL's apply op for one edit.</summary>
    public static JsonObject OpJson(string formId, LinkFixOp o)
    {
        var j = new JsonObject { ["formid"] = formId, ["field_path"] = o.FieldPath, ["op"] = o.Verb };
        if (o.Key != null) j["key"] = o.Key;
        if (o.Value != null) j["value"] = o.Value;
        return j;
    }

    /// <summary>Takes out of the plan every link whose target is there now (its plugin is on again, or an update brought the
    /// record back since the check). A record whose targets could not be looked at is left out whole.</summary>
    private static void LeaveWorking(LinkFixPlan plan, Func<IReadOnlyList<string>, JsonNode?> look)
    {
        var there = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unseen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in plan.Records.Where(r => r.Skip == null).SelectMany(r => r.Targets).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(Batch))
        {
            try
            {
                var reply = look(chunk) ?? throw new InvalidOperationException("no answer");
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var rec in reply["records"]?.AsArray() ?? [])
                    if (rec?["formid"]?.GetValue<string>() is { } id && seen.Add(id) && rec["error"] == null) there.Add(id);
                foreach (var t in chunk.Where(t => !seen.Contains(t))) unseen[t] = "no answer for " + t;
            }
            catch (Exception e) when (e is InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
            {
                foreach (var t in chunk) unseen[t] = First(e.Message);
            }
        }
        var back = 0;
        foreach (var r in plan.Records.Where(r => r.Skip == null))
        {
            back += r.Targets.RemoveAll(there.Contains);
            if (r.Targets.Count == 0) r.Skip = "its links work now: what they point to is back since the plugin check";
            else if (r.Targets.FirstOrDefault(unseen.ContainsKey) is { } t) r.Skip = "houseCARL could not look whether its links are still broken: " + unseen[t];
        }
        if (back > 0) plan.Notes.Add($"{back} link(s) work now (what they point to is back since the plugin check) and stay as they are; 'concord hccheck' takes them off the list");
    }

    /// <summary>The plan: the records with broken links (of the named plugins, or all), each read as the game uses it
    /// through read (formids -> houseCARL's json reply of housecarl_records form=everything), then dry-run one by one
    /// through dryRun (ops -> null = accepted, else houseCARL's refusal). max: the most records in one patch.
    /// look: like read, short, for the links' targets: one that is there now is no broken link (the check that found it may be
    /// hours old). modOf: a plugin's mod folder. masters: HcCheck.MastersOf. known: which missing masters are here but off (MissingMaster.Last).</summary>
    public static LinkFixPlan Plan(List<HcFinding> findings, string? checkedAt, IReadOnlyCollection<string>? plugins,
        IReadOnlyDictionary<string, string> repoint, int max, Func<IReadOnlyList<string>, JsonNode?> read, Func<JsonArray, string?>? dryRun,
        Func<string, string?> modOf, DateTime now, IReadOnlyDictionary<string, List<string>>? masters = null,
        IReadOnlyList<Deps.MissingMaster>? known = null, Func<IReadOnlyList<string>, JsonNode?>? look = null)
    {
        var plan = new LinkFixPlan { Taken = now.ToString("s"), Checked = checkedAt, Repoint = new(repoint, StringComparer.OrdinalIgnoreCase) };
        bool Wanted(string p) => plugins == null || plugins.Count == 0 || plugins.Contains(p, StringComparer.OrdinalIgnoreCase);
        foreach (var g in findings.Where(f => MissingMaster(f) && Wanted(f.Plugin)).GroupBy(f => f.Plugin, StringComparer.OrdinalIgnoreCase))
        {
            var missing = g.Select(f => f.Target ?? f.Detail ?? "?").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            plan.MissingMasters.Add(new MissingMasterStep(g.Key, modOf(g.Key), missing, $"concord mo2 set --plugin \"{g.Key}\" --off", Deps.MissingMaster.Do(g.Key, missing, known)));
        }
        var byRecord = findings.Where(f => f.Class == "dangling" && f.FormId != null && f.Target != null && Wanted(f.Plugin))
            .GroupBy(f => f.FormId!, StringComparer.OrdinalIgnoreCase).ToList();
        if (byRecord.Count > max)
            plan.Notes.Add($"{byRecord.Count} records have broken links; this patch takes the first {max} (by plugin) - run it again after for the rest, or name plugins");
        foreach (var g in byRecord.OrderBy(x => x.First().Plugin, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Take(max))
        {
            var f = g.First();
            plan.Records.Add(new LinkFixRecord
            {
                FormId = g.Key, Plugin = f.Plugin, Mod = modOf(f.Plugin), Type = f.Type, EditorId = f.EditorId,
                Targets = g.Select(x => x.Target!).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            });
        }
        // a plugin that misses a master does not load at all: its links wait for the master (or the plugin off)
        var orphans = plan.MissingMasters.ToDictionary(m => m.Plugin, m => m, StringComparer.OrdinalIgnoreCase);
        foreach (var r in plan.Records)
            if (orphans.TryGetValue(r.Plugin, out var mm))
                r.Skip = $"{r.Plugin} misses {string.Join(", ", mm.Masters)}, so the game does not load it: {mm.Step} first (or turn the plugin off)";
        if (look != null) LeaveWorking(plan, look);
        foreach (var chunk in plan.Records.Where(r => r.Skip == null).Chunk(Batch))
        {
            JsonNode? reply;
            try { reply = read(chunk.Select(r => r.FormId).ToList()); }
            catch (Exception e) when (e is InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
            {
                foreach (var r in chunk) r.Skip = "houseCARL could not read it: " + First(e.Message);
                continue;
            }
            var byId = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var rec in reply?["records"]?.AsArray() ?? [])
                if (rec?["formid"]?.GetValue<string>() is { } id) byId[id] = rec;
            foreach (var r in chunk)
            {
                if (!byId.TryGetValue(r.FormId, out var rec) || rec["error"] != null)
                {
                    r.Skip = "houseCARL could not read it" + (rec?["error"] is { } err ? ": " + err : "");
                    continue;
                }
                r.Winner = rec["winner"]?.GetValue<string>();
                r.EditorId ??= rec["editorid"]?.GetValue<string>();
                r.Type ??= rec["type"]?.GetValue<string>();
                var (ops, left, cut) = OpsFor(rec["fields"]?.AsArray() ?? [], r.Targets, repoint, r.Type);
                r.Ops = ops;
                r.Left = left;
                if (ops.Count == 0)
                    r.Skip = left.Count > 0
                            ? left.All(l => l.Contains(": a condition names ", StringComparison.Ordinal)) ? "its only broken links are in conditions (see below)"
                            : "taking its broken links out is not sure to be right, so they stay as they are (see below)"
                        : cut ? "the record is too big for houseCARL to read whole, and the part read holds none of its broken links"
                        : r.Winner != null && !r.Winner.Equals(r.Plugin, StringComparison.OrdinalIgnoreCase)
                            ? $"the version the game uses ({r.Winner}) has none of these links: nothing to fix"
                            : "none of its broken links was found in the record as houseCARL reads it";
                else if (EngineFormAtRisk(rec["fields"]!.AsArray(), r.Winner ?? r.Plugin, masters, cut) is { } risk)
                    r.Skip = risk;
            }
        }
        if (dryRun != null)
            foreach (var r in plan.Records.Where(r => r.Skip == null))
                if (dryRun(new JsonArray(r.Ops.Select(o => (JsonNode)OpJson(r.FormId, o)).ToArray())) is { } refused)
                    r.Skip = "houseCARL refuses this edit: " + First(refused);
        return plan;
    }

    /// <summary>A copy of a record in a new plugin has other masters: "000014:Own.esp", the player in a plugin without masters,
    /// would be written as a record of Own.esp, and the copy would lose a link that works. Why the record stays out of
    /// the patch, or null.</summary>
    private static string? EngineFormAtRisk(JsonArray fields, string winner, IReadOnlyDictionary<string, List<string>>? masters, bool cut)
    {
        if (masters == null || !masters.TryGetValue(winner, out var m) || m.Count > 0 && m[0].Equals("Skyrim.esm", StringComparison.OrdinalIgnoreCase)) return null;
        var own = fields.Select(f => f?["value"] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : null)
            .FirstOrDefault(s => s != null && FormIdText().IsMatch(s) && HcCheck.EngineForm(s, winner, masters));
        return own != null ? $"the record also links to one of the game's own forms ({own}, a link that works), and a copy of it in a patch would break that link"
            : cut ? "the record is too big for houseCARL to read whole, and it may link to one of the game's own forms, which a copy in a patch would break" : null;
    }

    private static string First(string s)
    {
        var line = s.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? s;
        return line.Length > 300 ? line[..300] + "..." : line;
    }

    /// <summary>All the accepted records' ops, as one houseCARL apply.</summary>
    public static JsonArray AllOps(LinkFixPlan p) =>
        new(p.Records.Where(r => r.Skip == null).SelectMany(r => r.Ops.Select(o => (JsonNode)OpJson(r.FormId, o))).ToArray());

    /// <summary>The patch name for a new link fix: PatchName, or "PatchName 2", 3, ... while an earlier link fix is still
    /// in MO2's mods (its houseCARL folder, or a mod folder holding a plugin of that name). Each patch gets its own folder
    /// and plugin, so a second fix never writes into the first one or ships a plugin of the same name. keep: the name to
    /// take when it is free (a fix that is made again).</summary>
    public static string PatchNameFor(string modsDir, string? keep = null)
    {
        var dirs = Directory.Exists(modsDir) ? Directory.GetDirectories(modsDir) : [];
        bool Taken(string n) => dirs.Any(d => Path.GetFileName(d).Equals("houseCARL - " + n, StringComparison.OrdinalIgnoreCase) ||
                                              new[] { ".esp", ".esm", ".esl" }.Any(x => File.Exists(Path.Combine(d, n + x))));
        if (keep != null && !Taken(keep)) return keep;
        if (!Taken(PatchName)) return PatchName;
        for (var i = 2; ; i++)
            if (!Taken($"{PatchName} {i}")) return $"{PatchName} {i}";
    }

    /// <summary>A read-back line (ReadBackLine) that says no broken link is left in the patch.</summary>
    public static bool ReadBackClean(string? line) => line != null && Regex.IsMatch(line, @"^houseCARL's check of the patch: 0 broken link\(s\) in it");

    /// <summary>Writes the patch: apply (patch name, ops -> houseCARL's reply) makes a new mod folder in modsDir under a
    /// name no earlier link fix there holds (PatchNameFor); the folder is found as the one that was not there before and
    /// holds that plugin. check (plugin -> ReadBackLine) reads it back, and the write counts only when it finds 0 broken
    /// links: else (or when it cannot read) the folder is moved out of MO2's mods into keptRoot at once (Undo, in the
    /// ledger) and Apply refuses with the read-back. The session goes to state\linkfix-changes\&lt;id&gt;.json, the ledger
    /// entry (kind patch) to ledgerFile. Refused while the game or MO2 runs (MO2 would not see a folder made beside it).</summary>
    public static LinkFixSession Apply(LinkFixPlan p, string modsDir, string stateDir, string ledgerFile, string keptRoot, ISet<string> running,
        Func<string, JsonArray, string> apply, Func<string, string?> check, string source, DateTime now, string? keep = null, string? replaces = null)
    {
        RefuseWhileRunning(running, "written");
        if (p.Fixed == 0) throw new InvalidOperationException("nothing to write: no record in the plan has an edit houseCARL accepts");
        var before = Directory.Exists(modsDir) ? Directory.GetDirectories(modsDir).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        var name = PatchNameFor(modsDir, keep);
        // one that was stopped before houseCARL wrote left the name free: its record must not speak for the new patch
        foreach (var x in Changes(stateDir).Where(NotWritten)) CloseNotWritten(stateDir, x, now);
        var s = new LinkFixSession
        {
            Id = now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4], When = now.ToString("s"),
            ModDir = Path.Combine(modsDir, "houseCARL - " + name), Plugin = name + ".esp", Replaces = replaces, Writing = Environment.ProcessId,
        };
        var session = FileOf(stateDir, s.Id);
        // one stopped before anything was written: this folder is not that one's
        foreach (var old in Changes(stateDir).Where(o => o.Writing != null && o.Outcome == null && Folder(o) == null))
        {
            (old.Outcome, old.Writing) = (NeverWritten, null);
            Util.Json.Write(FileOf(stateDir, old.Id), old);
        }
        // one whose undo was stopped after the folder moved out: it is out, and the folder made now is not that one's
        foreach (var old in Changes(stateDir).Where(o => TakenOut(o) && o.ModDir.Equals(s.ModDir, StringComparison.OrdinalIgnoreCase)))
        {
            (old.Outcome, old.Writing) = ($"undone {now:s}", null);
            Util.Json.Write(FileOf(stateDir, old.Id), old);
        }
        Util.Json.Write(session, s);
        string reply;
        try { reply = apply(name, AllOps(p)); }
        catch
        {
            if (HalfDone(s) == null) File.Delete(session);
            throw;
        }
        var made = (Directory.Exists(modsDir) ? Directory.GetDirectories(modsDir) : []).Where(d => !before.Contains(Path.GetFileName(d)))
            .Select(d => (Dir: d, Plugin: Directory.GetFiles(d, "*.esp").FirstOrDefault())).Where(x => x.Plugin != null).ToList();
        if (made.Count > 1 && made.Where(x => Path.GetFileName(x.Plugin)!.Equals(name + ".esp", StringComparison.OrdinalIgnoreCase)).ToList() is { Count: 1 } named)
            made = named;
        if (made.Count != 1)
        {
            if (HalfDone(s) == null) File.Delete(session);
            throw new InvalidOperationException($"houseCARL answered but Concord cannot tell which mod folder it wrote ({made.Count} new folders with a plugin in {modsDir}): {First(reply)}");
        }
        var (dir, plugin) = made[0];
        (s.ModDir, s.Plugin, s.Sha) = (dir, Path.GetFileName(plugin)!, Ledger.Sha256(plugin!));
        (s.Records, s.Edits, s.FormIds) = (p.Fixed, p.Edits, p.Records.Where(r => r.Skip == null).Select(r => r.FormId).ToList());
        Util.Json.Write(session, s);   // what was written is known from here on, also when the check is stopped
        try { s.ReadBack = check(s.Plugin); }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException) { s.ReadBack = "not read back: " + First(e.Message); }
        s.Verified = ReadBackClean(s.ReadBack);
        // Concord's own words as they are (Ledger.Clean tidies imported notes: it blanks quoted names and cuts at a ';')
        var entry = Ledger.Make("patch", $"link fix patch {s.Plugin} in the new mod folder '{Path.GetFileName(dir)}': {s.Edits} edit(s) in {s.Records} record(s), " +
                                          "broken links removed or pointed elsewhere, not on in MO2 yet",
            now, [plugin!], [null], "the plugin check found links into records no plugin defines", source, null);
        Ledger.Append(ledgerFile, [entry]);
        s.LedgerId = entry.Id;
        s.Writing = null;
        Util.Json.Write(session, s);
        if (!s.Verified)
        {
            // a patch its read-back does not vouch for is not left where the user could turn it on
            var u = Undo(stateDir, keptRoot, ledgerFile, s.Id, running, source, now);
            throw new InvalidOperationException($"not fixed: houseCARL wrote {s.Plugin}, but its read-back does not show the broken links gone " +
                                                $"({s.ReadBack ?? "no answer"}). The folder is out of MO2's mods again, kept in {u.Kept} (link fix {s.Id}).");
        }
        return s;
    }

    private static void RefuseWhileRunning(ISet<string> running, string what)
    {
        var busy = Mo2Change.Game.Append("ModOrganizer").Where(running.Contains).ToList();
        if (busy.Count > 0)
            throw new InvalidOperationException($"nothing {what}: {string.Join(", ", busy)} is running. Close MO2 and the game first: " +
                                                "MO2 does not see a mod folder made while it runs, and the game holds the plugins.");
    }

    public static List<LinkFixSession> Changes(string stateDir)
    {
        var dir = SessionsDir(stateDir);
        if (!Directory.Exists(dir)) return [];
        var list = new List<LinkFixSession>();
        foreach (var f in Directory.GetFiles(dir, "*.json").OrderByDescending(x => x, StringComparer.Ordinal))
            try { if (Util.Json.Read<LinkFixSession>(f) is { } s) list.Add(s); }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        return list;
    }

    /// <summary>The outcome of a change Concord was stopped in before its first file, once the change is made again.</summary>
    public const string NeverWritten = "stopped before anything was written";

    public static string FileOf(string stateDir, string id) => Path.Combine(SessionsDir(stateDir), id + ".json");

    /// <summary>What a stop left half done of this fix, in plain words; null when nothing is.</summary>
    public static string? HalfDone(LinkFixSession s) =>
        TakenOut(s) ? $"Concord was stopped while it took back the link fix '{Path.GetFileName(s.ModDir)}'. Its mod folder is in the backups already" :
        s.Writing != null && s.Outcome == null && Folder(s) is { } dir && !Edited(s)
        ? $"Concord was stopped while the link fix '{Path.GetFileName(dir)}' was written. Its mod folder is there, but nothing checked it"
        : null;

    /// <summary>The plugin is another one than houseCARL wrote: the player's edit.</summary>
    private static bool Edited(LinkFixSession s) => s.Sha != null && Path.Combine(s.ModDir, s.Plugin) is var f && File.Exists(f) && Ledger.Sha256(f) != s.Sha;

    /// <summary>Its undo moved the folder out and was stopped before that was on record.</summary>
    private static bool TakenOut(LinkFixSession s) => s.Outcome == null && s.Kept != null && !Directory.Exists(s.ModDir) && Directory.Exists(s.Kept);

    /// <summary>Concord was stopped before houseCARL had written anything of it: there is only the record.</summary>
    public static bool NotWritten(LinkFixSession s) => s.Writing != null && s.Outcome == null && !TakenOut(s) && Folder(s) == null;

    /// <summary>Closes the record of a link fix that was never written.</summary>
    public static void CloseNotWritten(string stateDir, LinkFixSession s, DateTime now)
    {
        (s.Outcome, s.Writing) = ($"undone {now:s} (it was never written)", null);
        Util.Json.Write(FileOf(stateDir, s.Id), s);
    }

    /// <summary>The fix's mod folder. One of another name with the same plugin in it can be the player's own copy.</summary>
    private static string? Folder(LinkFixSession s) => Directory.Exists(s.ModDir) ? s.ModDir : null;

    /// <summary>Can it be undone now: not undone yet, its folder still there with the plugin as written.</summary>
    public static (bool Ok, string Why) Undoable(LinkFixSession s, string? stateDir = null)
    {
        if (s.Outcome != null) return (false, $"it was {s.Outcome} already");
        if (stateDir != null && Work.Workspace.Elsewhere(stateDir, s.ModDir) is { } far) return (false, far);
        if (HalfDone(s) is { } half) return (true, half);
        if (s.Writing != null && Folder(s) == null) return (false, "Concord was stopped before it wrote anything");
        var plugin = Path.Combine(s.ModDir, s.Plugin);
        if (!File.Exists(plugin)) return (false, $"{plugin} is gone (moved or removed by hand)");
        if (Ledger.Sha256(plugin) is not { } sha) return (false, $"{plugin} cannot be read now: another program has it open. Close that program first");
        if (sha != s.Sha) return (false, $"{s.Plugin} has changed since it was written (edited in another tool?): undo would throw that away; remove its mod folder by hand");
        return (true, "the patch is as it was written");
    }

    /// <summary>Takes a link fix back: its mod folder moves into keptRoot\&lt;id&gt; (nothing deleted), a ledger entry (kind
    /// revert). enabled: whether MO2's profile has the mod on - then the caller turns it off after this (mo2 set, undoable).</summary>
    public static LinkFixSession Undo(string stateDir, string keptRoot, string ledgerFile, string id, ISet<string> running, string source, DateTime now)
    {
        var file = Path.Combine(SessionsDir(stateDir), id + ".json");
        var s = File.Exists(file) ? Util.Json.Read<LinkFixSession>(file) : null;
        if (s == null) throw new InvalidOperationException($"no link fix {id} in this workspace ('concord fixit changes' lists them)");
        RefuseWhileRunning(running, "undone");
        var (ok, why) = Undoable(s, stateDir);
        if (!ok) throw new InvalidOperationException($"link fix {id} cannot be undone: {why}");
        var kept = s.Kept;
        if (kept == null || !TakenOut(s))
        {
            s.ModDir = Folder(s)!;
            // on record before it moves: a stop between the two must not lose the folder
            s.Kept = kept = Util.SafeMove.Free(Path.Combine(keptRoot, id, Path.GetFileName(s.ModDir)));   // a stop on the way to another drive can leave a whole copy there
            Util.Json.Write(file, s);
            Util.SafeMove.Folder(s.ModDir, kept);
        }
        var entry = Ledger.Make("revert", $"undo link fix {id}: the mod folder '{Path.GetFileName(s.ModDir)}' ({s.Plugin}) moved out of MO2's mods into {kept}",
            now, [Path.Combine(kept, s.Plugin)], [s.Sha], "undo of a Concord link fix", source, kept);
        Ledger.Append(ledgerFile, [entry]);
        s.Outcome = $"undone {now:s}";
        s.Writing = null;
        Util.Json.Write(file, s);
        return s;
    }

    /// <summary>A plugin's patched links still open as houseCARL's check reads the patch off-order: its JSON or text reply
    /// -> "0 broken links left" or the count.</summary>
    public static string ReadBackLine(string reply)
    {
        var m = Regex.Match(reply, @"""dangling""\s*:\s*(\d+)");
        if (!m.Success) m = Regex.Match(reply, @"(\d[\d,]*)\s+dangling", RegexOptions.IgnoreCase);
        return m.Success ? $"houseCARL's check of the patch: {m.Groups[1].Value.Replace(",", "")} broken link(s) in it" : "houseCARL's check of the patch: " + First(reply);
    }

    /// <summary>ReadBackLine from the check's own rows of the patch: links that are not broken (HcCheck.NotBroken) and the ones the
    /// plan left as they are, and said so, are not counted.</summary>
    public static string ReadBackLine(List<HcFinding> rows, LinkFixPlan plan, IReadOnlyDictionary<string, List<string>>? masters)
    {
        var unread = HcCheck.Unread(rows);
        var left = plan.Records.Where(r => r.Skip == null && r.Left.Count > 0).ToDictionary(r => r.FormId, r => r.Left, StringComparer.OrdinalIgnoreCase);
        var open = rows.Where(f => f.Class == "dangling" && HcCheck.NotBroken(f, masters, unread) == null).ToList();
        var kept = open.Count(f => f is { FormId: { } id, Target: { } t } && left.TryGetValue(id, out var why) && why.Any(w => w.Contains(t, StringComparison.OrdinalIgnoreCase)));
        return $"houseCARL's check of the patch: {open.Count - kept} broken link(s) in it" + (kept > 0 ? $", beside {kept} the plan left as they are" : "");
    }

    public static string Summary(LinkFixPlan p) =>
        p.Records.Count == 0 && p.MissingMasters.Count == 0
            ? "Broken links: none in the last plugin check" + (p.Checked == null ? " (it has not run: concord hccheck)" : "")
            : $"Broken links: {p.Fixed} record(s) can be fixed with {p.Edits} edit(s) in one new patch" +
              (p.Records.Count > p.Fixed ? $", {p.Records.Count - p.Fixed} left out (reasons below)" : "") +
              (p.MissingMasters.Count > 0 ? $"; {p.MissingMasters.Count} plugin(s) miss a master (no patch helps: each needs its master, or turn the plugin off)" : "");

    /// <summary>The preview (applied = false) or the record of what was written, in plain words.</summary>
    public static string Render(LinkFixPlan p, LinkFixSession? s)
    {
        var sb = new StringBuilder("# Fix it: broken links and missing masters\n\n");
        sb.AppendLine(s == null
            ? "Preview: nothing has changed yet. A broken link points at a record no plugin in your list defines; the game reads it as nothing, " +
              "and some kinds (a leveled list entry, a package, an outfit) crash or misbehave. The fix below goes into ONE new patch plugin in its own new mod folder; " +
              "the original plugins are not touched. Turn the new mod on in MO2 to use it (it must load after the plugins it fixes: a new mod loads last). Undo moves the folder out again.\n"
            : $"Written: {s.Plugin} in the new mod folder {s.ModDir} ({s.Edits} edit(s) in {s.Records} record(s)). It is NOT on in MO2 yet: turn it on there. Undo: concord fixit undo {s.Id} --apply\n");
        if (s?.ReadBack is { } rb) sb.AppendLine($"Read back: {rb}\n");
        sb.AppendLine(Summary(p) + ".\n");
        foreach (var n in p.Notes) sb.AppendLine($"- Note: {n}");
        if (p.Notes.Count > 0) sb.AppendLine();
        foreach (var r in p.Records)
        {
            sb.AppendLine($"## {r.Type ?? "record"} {r.EditorId ?? ""} ({r.FormId}) in {r.Plugin}{(r.Mod != null ? $" (mod '{r.Mod}')" : "")}");
            if (r.Winner != null && !r.Winner.Equals(r.Plugin, StringComparison.OrdinalIgnoreCase)) sb.AppendLine($"- The game uses {r.Winner}'s version; the patch edits that one.");
            foreach (var o in r.Ops) sb.AppendLine($"- {o.Words}");
            foreach (var l in r.Left) sb.AppendLine($"- Left as it is: {l}");
            if (r.Skip != null) sb.AppendLine($"- Not in the patch: {r.Skip}");
            sb.AppendLine();
        }
        if (p.MissingMasters.Count > 0)
        {
            sb.AppendLine("## Plugins with a missing master\n");
            sb.AppendLine("The game does not start while a plugin's master is missing. A master you already have only needs to be turned on; any other one has to be installed (the mod's page names it). Or turn the plugin off:\n");
            foreach (var m in p.MissingMasters)
                sb.AppendLine($"- {m.Plugin}{(m.Mod != null ? $" (mod '{m.Mod}')" : "")} needs {string.Join(", ", m.Masters)}: {m.Step}. Or turn {m.Plugin} off (preview first, undo in one step): {m.Off}");
        }
        return sb.ToString();
    }
}
