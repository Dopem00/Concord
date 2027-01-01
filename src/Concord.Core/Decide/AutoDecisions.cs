using System.Text.RegularExpressions;
using Concord.Core.Map;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Decide;

public sealed record AutoDecisionResult(string Mod, int UserKept, int LoggingOff, int DefaultsConfirmed, int Left, List<string> Errors, string? File,
    int JobsOff = 0, int ChatterOff = 0, int Untouched = 0, int Inert = 0);

/// <summary>The setting decisions code can make on its own (stage S6), before Claude decides the rest:
///   - the user's own value stays (rule A3: the user's value wins) - "keep", source user;
///   - a per-mod debug / logging switch goes off for play (rule B14), only where off is unambiguous: a toggle, or a
///     config value that is plainly true/false or 1/0; suggested, so the user's own value still wins;
///   - a technical mod no job touches (its map is written by code, it is no job candidate) keeps its settings as they are:
///     one "keep" group, source default-confirmed. "keep" changes nothing.
/// Only rows without a decision are decided; Claude's and the user's decisions are never touched. Every reason starts
/// with "code:", so Claude can tell them apart and change any of them.
///   - a job decision's switch (a non-owner's feature off or handed off) where the code proves the value that stops every
///     roll the setting decides (JobSwitches.Prove: the gate's direction, not the label - a "Disable X" toggle is
///     inverted); required, source job:&lt;job&gt;, like Claude's. Unproven switches stay Claude's.
///   - rule B11 (not spammy): a canned chatter feature (feature kind "chatter") whose job the AI layer covers (a job of an
///     ai-integration mod's map, SkyrimNet installed) goes off through a setting the code proves switches only chatter
///     (JobSwitches.ProveChatter); suggested, so the user's own value wins; skipped when the notifications answer is
///     "everything".
///   - rule B11's HUD half ("a text message only for something no HUD element shows"): a setting the code proves
///     switches only chatter, whose message reads a value a HUD widget of the list shows (HudStats: the same getter or
///     property of a mod's script, or the same stored key - followed through each mod's own getters), goes off the same
///     way; any mod with a current map, AI layer or not.
///   - rows that hold no setting stay as they are (Inert): an MCM text option that is greyed out (an information line)
///     or whose handler only calls functions (a button: Export, Safeword, Scan followers - delivery never presses it),
///     and a key of a file the mod's menu writes and reads back only when its import option is pressed (or never) - the
///     menu's own options are the settings. "keep", source default-confirmed, suggested.
///   - an untouched setting keeps its default: nothing that decides settings reaches it - no job decision switches it, no
///     key clash involves it, no question that applies to this list covers the jobs of the features it controls
///     (rules\questions.yaml `when` / `jobs`), it is no SkyrimNet setting (stage S8) and no chatter feature's; its mod's
///     map is current. "keep", source default-confirmed, suggested. A job switch proven later replaces it.
///   - SkyrimNet rc3 (SnRecall.Decide): Record Recall Debug off for play (rule B14, suggested); the Decision Gate only
///     from your answer to ai.decision_gate (required) - unanswered it stays undecided, and Check refuses any
///     other source for it.</summary>
public static class AutoDecisions
{
    private static readonly Regex LogWords = new(@"(?i)\b(debug(?:ging)?|logging|log ?level|log ?file|logs?|trace|tracing)\b", RegexOptions.Compiled);
    /// <summary>A switch that turns logging OFF when on ("Block SkyrimNet Logging"): off would turn logging on - never touched.</summary>
    private static readonly Regex Inverted = new(@"(?i)\b(block|blocks|disable|disables|suppress|hide|stop|mute|no|without)\b", RegexOptions.Compiled);
    private static readonly string[] KeyWords = ["debug", "logging", "verbose", "trace", "tracing"];

    /// <summary>The words of a config key name (camelCase, snake_case, digits split): a word must start or end with a
    /// keyword ("printdebug", "bVerboseLog", "mtdebug1log"), so "Global_Ignore_Contraception_Prob" is no logging switch.</summary>
    private static bool LoggingKey(string name) =>
        Regex.Split(Regex.Replace(name, "([a-z])([A-Z])", "$1 $2"), "[^A-Za-z]+").Where(t => t.Length > 0)
            .Select(t => t.ToLowerInvariant()).Any(t => KeyWords.Any(k => t.StartsWith(k, StringComparison.Ordinal) || t.EndsWith(k, StringComparison.Ordinal)));

    /// <summary>The "off" value of a debug / logging switch, or null when the row is not one or off is not plain.</summary>
    public static string? LoggingOff(SettingRow r)
    {
        if (Inverted.IsMatch(r.Label)) return null;
        if (r.Source is "mcm" or "mcmhelper" or "native")
            return r.Kind == "toggle" && (LogWords.IsMatch(r.Label) || LogWords.IsMatch(r.RawLabel ?? "")) ? "off" : null;
        if (r.Source != "config" || r.Key == null) return null;
        // SkyrimNet's own settings are decided in the SkyrimNet stage (S8)
        if ((r.File ?? "").StartsWith(SkyrimNet.SnContent.Root, StringComparison.OrdinalIgnoreCase)) return null;
        // a config key: its own name (not the section it sits in: EngineFixes' [Debug] bDisableTBB is no logging switch)
        var name = r.Key[(r.Key.LastIndexOfAny(['.', '/', ':']) + 1)..];
        if (!LoggingKey(name)) return null;
        if (r.Kind == "toggle") return "off";
        // the file's own literal, in its own spelling
        var have = (r.Live ?? r.Shipped ?? r.Default)?.Trim();
        if (have is null) return null;
        if (have.Equals("true", StringComparison.OrdinalIgnoreCase) || have.Equals("false", StringComparison.OrdinalIgnoreCase))
            return have.All(char.IsUpper) ? "FALSE" : char.IsUpper(have[0]) ? "False" : "false";
        return have is "1" or "0" ? "0" : null;
    }

    /// <summary>Why a row holds no setting to decide (an information line, a button, an export file's key), or null.</summary>
    public static string? Inert(SettingRow r)
    {
        if (r.Source == "mcm" && r.Kind == "text")
        {
            if (r.ReadOnly == true) return "code: a greyed-out information line - nothing to set";
            if (r.Writes is { Count: > 0 } w && w.All(x => x.TrimEnd().EndsWith(')')))
                return $"code: a button - it runs {string.Join(", ", w.Take(3))}{(w.Count > 3 ? ", ..." : "")} and sets no value; delivery leaves it unpressed";
        }
        if (r.Source == "config" && r.FileRole == "menu-export")
            return $"code: {Path.GetFileName(r.File)} is the file the mod's menu exports to and reads back only when its import option is pressed - the menu's own options are the settings";
        return null;
    }

    /// <summary>The job switches the code proves, as decisions per mod and row; notProven gets the rest with why.</summary>
    public static Dictionary<string, Dictionary<string, SettingDecision>> ProvenSwitches(Workspace ws, MapContext ctx,
        IReadOnlyList<SheetFile> sheets, List<string> notProven, JobSwitches.Resolver? resolver = null, FeatureDrafts.TableCache? tables = null)
    {
        var res = resolver ?? new JobSwitches.Resolver(sheets, ctx.Tr);
        var result = new Dictionary<string, Dictionary<string, SettingDecision>>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(ws.DecisionsDir, "jobs");
        if (!Directory.Exists(dir)) return result;
        tables ??= new FeatureDrafts.TableCache(ctx);
        foreach (var path in Directory.GetFiles(dir, "*.json").OrderBy(p => p))
        {
            if (Json.Read<JobDecision>(path) is not { } jd) continue;
            foreach (var other in jd.Others.Where(o => o.Action is "off" or "handoff"))
            {
                if (!ctx.Catalogs.ContainsKey(other.Mod)) { notProven.Add($"{jd.Job}: {other.Mod}: not an enabled mod with a catalog"); continue; }
                var t = tables.Get(other.Mod);
                foreach (var c in other.How)
                {
                    if (JobSwitches.Prove(t, c, out var why) is not { } proof)
                    {
                        notProven.Add($"{jd.Job}: {other.Mod} / {other.Feature} - {c}: {why}");
                        continue;
                    }
                    foreach (var row in res.Resolve(c, other.Mod))
                    {
                        if (JobSwitches.Format(row, proof.Off) is not { } v)
                        {
                            notProven.Add($"{jd.Job}: {other.Mod} / {other.Feature} - {row.Id}: a {row.Kind} row cannot take the proven value {proof.Off}");
                            continue;
                        }
                        if (!result.TryGetValue(row.Mod, out var byRow)) result[row.Mod] = byRow = new(StringComparer.OrdinalIgnoreCase);
                        byRow[row.Id] = new SettingDecision
                        {
                            Id = row.Id, Value = v, Source = "job:" + jd.Job, Strength = "required", Feature = other.Feature,
                            Reason = $"code: {other.Action} '{other.Feature}' for the job {jd.Job} - {proof.Why}; so {v} stops it",
                        };
                    }
                }
            }
        }
        return result;
    }

    /// <summary>Rule B11's code part: chatter switches of features the AI layer covers, as decisions per mod and row.</summary>
    public static Dictionary<string, Dictionary<string, SettingDecision>> ChatterSwitches(MapContext ctx, IReadOnlyList<SheetFile> sheets,
        IReadOnlyDictionary<string, Answer> answers, List<string> notProven, JobSwitches.Resolver? resolver = null, FeatureDrafts.TableCache? tables = null)
    {
        var res = resolver ?? new JobSwitches.Resolver(sheets, ctx.Tr);
        var result = new Dictionary<string, Dictionary<string, SettingDecision>>(StringComparer.OrdinalIgnoreCase);
        if (answers.GetValueOrDefault("style.messages")?.Value is "everything") return result;
        var maps = ctx.Inventory.ModsByName.Keys.Select(m => FeatureMaps.Load(ctx, m)).Where(x => x.Map != null && !x.Stale)
            .Select(x => x.Map!).Where(m => m.MappedBy is not ("auto" or "code")).ToList();
        // the AI layer: SkyrimNet installed, and the jobs its integration maps cover
        var aiLayer = ctx.Catalogs.Values.Any(c => c.SksePlugins.Any(d => d.Path.EndsWith("/skyrimnet.dll", StringComparison.OrdinalIgnoreCase)));
        if (!aiLayer) return result;
        var covered = maps.Where(m => m.Role == "ai-integration").SelectMany(m => m.Features.SelectMany(f => f.Jobs))
            .Where(j => !j.StartsWith("new:")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        tables ??= new FeatureDrafts.TableCache(ctx);
        foreach (var map in maps.Where(m => m.Role != "ai-integration"))
            foreach (var f in map.Features.Where(f => f.Kind == "chatter" && f.Jobs.Any(covered.Contains)))
            {
                if (f.Controls.Count == 0) { notProven.Add($"B11: {map.Mod} / {f.Id}: no setting switches it (a patch would)"); continue; }
                if (!ctx.Catalogs.ContainsKey(map.Mod)) continue;
                var t = tables.Get(map.Mod);
                foreach (var c in f.Controls)
                {
                    if (JobSwitches.ProveChatter(t, c, out var why) is not { } proof) { notProven.Add($"B11: {map.Mod} / {f.Id} - {c}: {why}"); continue; }
                    foreach (var row in res.Resolve(c, map.Mod))
                    {
                        if (JobSwitches.Format(row, proof.Off) is not { } v) { notProven.Add($"B11: {map.Mod} / {f.Id} - {row.Id}: a {row.Kind} row cannot take {proof.Off}"); continue; }
                        if (!result.TryGetValue(row.Mod, out var byRow)) result[row.Mod] = byRow = new(StringComparer.OrdinalIgnoreCase);
                        byRow[row.Id] = new SettingDecision
                        {
                            Id = row.Id, Value = v, Source = "rule:B11", Strength = "suggested", Feature = f.Id,
                            Reason = $"code: canned chatter '{f.Id}' - the AI layer covers {string.Join(", ", f.Jobs.Where(covered.Contains))}; {proof.Why}; so {v} cuts the chatter, the mechanics stay (rule B11)",
                        };
                    }
                }
            }
        return result;
    }

    /// <summary>Rule B11's HUD half: chatter switches whose message reports a value a HUD widget shows, as decisions per mod
    /// and row. Globals are left out of the match: the code names a global by the property that holds it, and two
    /// scripts' "AttributeValue" may hold different globals.</summary>
    public static Dictionary<string, Dictionary<string, SettingDecision>> HudSwitches(MapContext ctx, IReadOnlyList<SheetFile> sheets,
        IReadOnlyDictionary<string, Answer> answers, List<string> notProven, IReadOnlyList<HudValue>? hud = null,
        JobSwitches.Resolver? resolver = null, FeatureDrafts.TableCache? tables = null)
    {
        var res = resolver ?? new JobSwitches.Resolver(sheets, ctx.Tr);
        var result = new Dictionary<string, Dictionary<string, SettingDecision>>(StringComparer.OrdinalIgnoreCase);
        if (answers.GetValueOrDefault("style.messages")?.Value is "everything") return result;
        hud ??= HudStats.Find(ctx);
        var shown = new Dictionary<string, HudValue>(StringComparer.Ordinal);
        foreach (var h in hud)
            foreach (var v in h.Shows.Where(v => !v.StartsWith("global:", StringComparison.Ordinal)))
                shown.TryAdd(v, h);
        if (shown.Count == 0) return result;
        var byName = ctx.SummaryByName;
        var maps = ctx.Inventory.ModsByName.Keys.Select(m => FeatureMaps.Load(ctx, m)).Where(x => x.Map != null && !x.Stale)
            .Select(x => x.Map!).Where(m => m.Role != "ai-integration" && ctx.Catalogs.ContainsKey(m.Mod)).ToList();
        tables ??= new FeatureDrafts.TableCache(ctx);
        foreach (var map in maps)
        {
            var t = tables.Get(map.Mod);
            foreach (var g in t.Switches.Where(u => u.ChatterOnly && u.Reads is { Count: > 0 }).GroupBy(u => u.Setting, StringComparer.OrdinalIgnoreCase))
            {
                var reads = HudStats.Expand(ctx, byName, map.Mod, g.SelectMany(u => u.Reads!));
                var hits = reads.Where(r => shown.ContainsKey(r) && HudStats.Value(ctx, r)).ToList();
                if (hits.Count == 0) continue;
                var setting = t.Settings.FirstOrDefault(s => s.Id.Equals(g.Key, StringComparison.OrdinalIgnoreCase));
                if (setting == null) continue;
                var h = shown[hits[0]];
                var widget = $"{h.Mod}'s HUD widget ({h.Script}.{h.Function} -> {h.Widget})";
                if (JobSwitches.ProveChatter(t, new ControlRef { Ref = setting.Id }, out var why) is not { } proof)
                {
                    notProven.Add($"B11 (HUD): {map.Mod} / {setting.Id} reports {hits[0]}, which {widget} shows - but {why}");
                    continue;
                }
                var feature = map.Features.FirstOrDefault(f => f.Controls.Any(c => setting.Id.Equals(c.Ref, StringComparison.OrdinalIgnoreCase)))?.Id;
                foreach (var row in res.Resolve(setting.Control, map.Mod))
                {
                    if (JobSwitches.Format(row, proof.Off) is not { } v) { notProven.Add($"B11 (HUD): {map.Mod} / {row.Id}: a {row.Kind} row cannot take {proof.Off}"); continue; }
                    if (!result.TryGetValue(row.Mod, out var byRow)) result[row.Mod] = byRow = new(StringComparer.OrdinalIgnoreCase);
                    byRow[row.Id] = new SettingDecision
                    {
                        Id = row.Id, Value = v, Source = "rule:B11", Strength = "suggested", Feature = feature,
                        Reason = $"code: the message reports {string.Join(", ", hits.Take(3))}, which {widget} shows; {proof.Why}; " +
                                 $"so {v} cuts the message while the HUD keeps showing the value (rule B11: a text message only for something no HUD element shows)",
                    };
                }
            }
        }
        return result;
    }

    public static List<AutoDecisionResult> Run(Workspace ws, MapContext ctx, IReadOnlyList<SheetFile> sheets, IReadOnlyDictionary<string, Answer> answers,
        IReadOnlyCollection<string> jobIds, bool write, List<string>? notProven = null)
    {
        // one index of the sheets for every control the passes resolve (a per-control scan took seconds per pass)
        var resolver = new JobSwitches.Resolver(sheets, ctx.Tr);
        // and one control table per mod for the three passes (each pass read every table again)
        var tables = new FeatureDrafts.TableCache(ctx);
        var proven = ProvenSwitches(ws, ctx, sheets, notProven ?? [], resolver, tables);
        var chatterOff = ChatterSwitches(ctx, sheets, answers, notProven ?? [], resolver, tables);
        foreach (var (mod, rows) in HudSwitches(ctx, sheets, answers, notProven ?? [], resolver: resolver, tables: tables))
        {
            if (!chatterOff.TryGetValue(mod, out var have)) chatterOff[mod] = have = new(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, d) in rows) have.TryAdd(id, d);
        }
        var scan = Json.Read<List<JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [];
        // a real job candidate (scan score 10+, as the ranking basis and the estimate count them; lower scores are mostly
        // a keyword in a config key)
        var candidates = scan.SelectMany(s => s.Real().Select(c => c.Mod)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var untouched = new Untouched(ws, ctx, sheets, answers, scan, resolver);
        var results = new List<AutoDecisionResult>();
        foreach (var sheet in sheets.Where(s => ctx.Inventory.ModsByName.ContainsKey(s.Mod)).OrderBy(s => s.Mod, StringComparer.OrdinalIgnoreCase))
        {
            var file = SettingDecisions.FileFor(ws, sheet.Mod);
            var existing = Json.Read<SettingDecisionFile>(file);
            var before = SettingDecisions.Stored(existing);
            var f = existing ?? new SettingDecisionFile { Mod = sheet.Mod, DecidedBy = "code (concord decide auto)" };
            int user = 0, logging = 0, defaults = 0, jobsOff = 0, chatter = 0, kept = 0, inert = 0;
            var switches = proven.GetValueOrDefault(sheet.Mod);
            var chatterRows = chatterOff.GetValueOrDefault(sheet.Mod);
            // a switch proven now replaces a default code confirmed earlier (the job was ranked after that run)
            if (switches != null)
                f.Settings.RemoveAll(d => switches.ContainsKey(d.Id) && Untouched.IsCodeDefault(d.Source, d.Reason));
            // a technical mod no job touches keeps everything as one group (below); the others row by row
            var profile = ModProfiler.Profile(ctx, sheet.Mod);
            var technical = !profile.NeedsMapping && !candidates.Contains(sheet.Mod);
            var why = technical ? null : untouched.ForMod(sheet.Mod);
            foreach (var r in sheet.Settings.Where(r => !SettingDecisions.IsTemplate(r) &&
                                                        (SettingDecisions.For(f, r.Id) is (null, null) ||
                                                         switches?.ContainsKey(r.Id) == true && SettingDecisions.For(f, r.Id) is (null, { } g) &&
                                                         Untouched.IsCodeDefault(g.Source, g.Reason))))
            {
                // a job's switch is required: it comes before the user's own value (which it beats, flagged)
                if (switches?.GetValueOrDefault(r.Id) is { } js)
                {
                    f.Settings.Add(js);
                    jobsOff++;
                }
                else if (r.User == null && chatterRows?.GetValueOrDefault(r.Id) is { } cd)
                {
                    // suggested: the user's own value (next branch) keeps precedence
                    f.Settings.Add(cd);
                    chatter++;
                }
                else if (r.User != null)
                {
                    f.Settings.Add(new SettingDecision
                    {
                        Id = r.Id, Value = "keep", Source = "user", Strength = "suggested",
                        Reason = $"code: your own value ({Settings.SettingsPage.Shown(r, r.User)}{(r.UserFrom != null ? ", from " + r.UserFrom : "")}) stays (rule A3)",
                    });
                    user++;
                }
                else if (SkyrimNet.SnRecall.Decide(r, answers) is { } sn)
                {
                    // rc3: Record Recall Debug off (B14), the Decision Gate from your answer only
                    f.Settings.Add(sn);
                    if (sn.Source.StartsWith("rule:")) logging++;
                    else kept++;
                }
                else if (LoggingOff(r) is { } off)
                {
                    f.Settings.Add(new SettingDecision
                    {
                        Id = r.Id, Value = off, Source = "rule:B14", Strength = "suggested",
                        Reason = "code: a per-mod debug / logging switch - off for play (rule B14: verbose only for test runs)",
                    });
                    logging++;
                }
                else if (Inert(r) is { } nothing)
                {
                    f.Settings.Add(new SettingDecision { Id = r.Id, Value = "keep", Source = "default-confirmed", Strength = "suggested", Reason = nothing });
                    inert++;
                }
                else if (why?.Invoke(r) is { } reason)
                {
                    f.Settings.Add(new SettingDecision { Id = r.Id, Value = "keep", Source = "default-confirmed", Strength = "suggested", Reason = reason });
                    kept++;
                }
            }
            // a technical mod no job touches: its remaining settings stay as they are
            var undecided = sheet.Settings.Count(r => !SettingDecisions.IsTemplate(r) && SettingDecisions.For(f, r.Id) is (null, null));
            if (technical && undecided > 0 && f.Groups.All(g => g.Match != "*"))
            {
                f.Groups.Add(new GroupDecision
                {
                    Match = "*", Value = "keep", Source = "default-confirmed", Strength = "suggested",
                    Reason = $"code: a technical mod ({string.Join(", ", profile.Kinds.Take(3))}) that no job, answer or rule touches - its settings stay as they are",
                });
                defaults = undecided;
            }
            if (user + logging + defaults + jobsOff + chatter + kept + inert == 0) continue;
            var (errors, _, left) = SettingDecisions.Check(sheet, f, answers, jobIds, before);
            string? written = null;
            if (write && errors.Count == 0)
            {
                f.DecidedAt ??= DateTime.Now.ToString("s");
                Json.Write(file, f);
                written = file;
            }
            results.Add(new AutoDecisionResult(sheet.Mod, user, logging, defaults, left.Count, errors, written, jobsOff, chatter, kept, inert));
        }
        return results;
    }
}
