using System.Text;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Map;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Update;

public sealed record ModChange(string Mod, string Kind, string? VersionBefore, string? VersionNow);

/// <summary>What changed in one mod's own content (catalog and settings sheet) since the baseline.</summary>
public sealed class ModDiff
{
    public string Mod { get; set; } = "";
    public List<string> SettingsAdded { get; set; } = [];
    public List<string> SettingsRemoved { get; set; } = [];
    /// <summary>"id: what changed" (default, range, choices).</summary>
    public List<string> SettingsChanged { get; set; } = [];
    public List<string> ConfigFilesAdded { get; set; } = [];
    public List<string> ConfigFilesRemoved { get; set; } = [];
    public List<string> SkyrimNetAdded { get; set; } = [];
    public List<string> SkyrimNetRemoved { get; set; } = [];
    public List<string> EventsAdded { get; set; } = [];
    public List<string> EventsRemoved { get; set; } = [];
    /// <summary>Plugins the mod ships that were added, removed, or are no longer / now active (records must be read again).</summary>
    public List<string> PluginsAdded { get; set; } = [];
    public List<string> PluginsRemoved { get; set; } = [];
    /// <summary>"path: added / removed / N -> M lines / edited".</summary>
    public List<string> Distributors { get; set; } = [];
    public List<string> Other { get; set; } = [];
    public bool MapStale { get; set; }
    public bool Empty => SettingsAdded.Count + SettingsRemoved.Count + SettingsChanged.Count + ConfigFilesAdded.Count + ConfigFilesRemoved.Count +
                         SkyrimNetAdded.Count + SkyrimNetRemoved.Count + EventsAdded.Count + EventsRemoved.Count + PluginsAdded.Count + PluginsRemoved.Count +
                         Distributors.Count + Other.Count == 0 && !MapStale;
}

public sealed record WorkItem(string Stage, string What, string How);

/// <summary>The update report (stage S12): what changed since the accepted run, and the work it means, in pipeline order.</summary>
public sealed class UpdateReport
{
    public string Since { get; set; } = "";
    public string Now { get; set; } = "";
    public List<ModChange> Mods { get; set; } = [];
    /// <summary>Mod folders renamed in MO2 (identical files under a new name): not removed + new; `concord update
    /// renames --apply` carries their work over.</summary>
    public List<ModRename> Renames { get; set; } = [];
    public List<ModDiff> Diffs { get; set; } = [];
    /// <summary>"mod: depends on X (kind)".</summary>
    public List<string> Dependents { get; set; } = [];
    public List<string> JobsToRerank { get; set; } = [];
    public List<string> Decisions { get; set; } = [];
    public List<string> SkyrimNet { get; set; } = [];
    public List<string> HouseCarl { get; set; } = [];
    public List<string> Bridges { get; set; } = [];
    public List<string> Chronicle { get; set; } = [];
    /// <summary>Rule files whose effective content changed (the user's changes, or a new Concord's shipped rules).</summary>
    public List<string> Rules { get; set; } = [];
    /// <summary>Installed files Nexus has retired or withdrawn (state\nexus.json): updates waiting upstream, not changes
    /// since the baseline, so they do not make the report "changed".</summary>
    public List<string> NexusUpdates { get; set; } = [];
    public List<WorkItem> Work { get; set; } = [];
    public bool Unchanged => Mods.Count == 0 && Renames.Count == 0 && SkyrimNet.Count == 0 && HouseCarl.Count == 0 && Bridges.Count == 0 &&
                             Chronicle.Count == 0 && Decisions.Count == 0 && Rules.Count == 0;
}

/// <summary>Compares the current state with the baseline. Only changed and new mods go through mapping again (with the
/// list of what changed in them, so new features are noticed); questions only for new settings; decisions whose
/// setting is gone or changed are named; SkyrimNet / houseCARL updates and the bridges' and Chronicle's entry points are
/// re-checked.</summary>
public static class UpdateDiff
{
    public static UpdateReport Run(Workspace ws, Baseline before, Baseline now, MapContext ctx)
    {
        var r = new UpdateReport { Since = before.Taken, Now = now.Taken };

        // 1. mods; a folder renamed in MO2 (same files, new name) is neither removed nor new
        r.Renames = Renames.Detect(before, now.Mods);
        var renamedFrom = r.Renames.Select(x => x.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var renamedTo = r.Renames.Select(x => x.To).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, rec) in now.Mods)
        {
            if (renamedTo.Contains(name)) continue;
            if (!before.Mods.TryGetValue(name, out var old)) r.Mods.Add(new ModChange(name, "new", null, rec.Version));
            else if (old.OwnFingerprint != rec.OwnFingerprint) r.Mods.Add(new ModChange(name, "changed", old.Version, rec.Version));
            else if (old.EffectiveFingerprint != rec.EffectiveFingerprint) r.Mods.Add(new ModChange(name, "patched", old.Version, rec.Version));
            // a re-install, a version-only re-upload, a hand-fixed meta.ini: same files, new version - no redo work, but listed
            // (the Nexus verdicts key on the version)
            else if (!string.Equals(old.Version, rec.Version, StringComparison.Ordinal)) r.Mods.Add(new ModChange(name, "version", old.Version, rec.Version));
        }
        foreach (var (name, old) in before.Mods)
            if (!now.Mods.ContainsKey(name) && !renamedFrom.Contains(name)) r.Mods.Add(new ModChange(name, "removed", old.Version, null));
        r.Mods = r.Mods.OrderBy(m => m.Kind switch { "removed" => 0, "new" => 1, "changed" => 2, "patched" => 3, _ => 4 }).ThenBy(m => m.Mod, StringComparer.OrdinalIgnoreCase).ToList();
        var touched = r.Mods.Where(m => m.Kind != "version").Select(m => m.Mod).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 2. what changed inside each changed / patched mod
        var sheetsBefore = Baselines.Sheets(ws);
        var sheetsNow = ReadSheets(ws);
        foreach (var m in r.Mods.Where(m => m.Kind is "changed" or "patched" or "new"))
        {
            var d = new ModDiff { Mod = m.Mod };
            var oldCat = m.Kind == "new" ? null : Baselines.Catalog(ws, m.Mod);
            var newCat = ctx.Catalogs.GetValueOrDefault(m.Mod);
            CompareCatalogs(oldCat, newCat, d);
            // #13: a baseline taken without sheets (accept before 'concord sheet') has nothing to compare: not "new settings"
            if (m.Kind != "new" && !sheetsBefore.ContainsKey(m.Mod) && sheetsNow.ContainsKey(m.Mod))
                d.Other.Add(sheetsBefore.Count == 0
                    ? "the baseline has no settings sheets (accepted before 'concord sheet' ran): settings not compared - accept again to compare them next time"
                    : "the baseline had no settings sheet for this mod: settings not compared");
            else CompareSheets(sheetsBefore.GetValueOrDefault(m.Mod), sheetsNow.GetValueOrDefault(m.Mod), d);
            var rec = now.Mods[m.Mod];
            ComparePlugins(m.Kind == "new" ? null : before.Mods.GetValueOrDefault(m.Mod), rec, ctx, d);
            d.MapStale = now.FeatureMaps.TryGetValue(m.Mod, out var fp) && fp != rec.EffectiveFingerprint;
            if (!d.Empty || m.Kind == "new") r.Diffs.Add(d);
        }

        // 3. mods that depend on a changed or removed one (they get rechecked too)
        var edges = ctx.Edges.Concat(Baselines.Edges(ws)).Where(e => touched.Contains(e.To) && !touched.Contains(e.From) && e.From != e.To)
            .GroupBy(e => e.From, StringComparer.OrdinalIgnoreCase);
        foreach (var g in edges.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            r.Dependents.Add($"{g.Key}: depends on {string.Join(", ", g.Select(e => $"{e.To} ({e.Kind})").Distinct().Take(4))}");

        // 4. jobs whose candidates or owners moved
        var scan = Json.Read<List<JobScanResult>>(Path.Combine(ws.StateDir, "jobs-scan.json")) ?? [];
        var jobs = ReadJobDecisions(ws);
        // a changed mod matters to a job when the job's decision ranks it or names it owner, or it is a top-3 scan candidate
        foreach (var j in scan)
        {
            var dec = jobs.FirstOrDefault(x => x.Job.Equals(j.Job, StringComparison.OrdinalIgnoreCase));
            var relevant = j.Candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Mod, StringComparer.OrdinalIgnoreCase).Take(3).Select(c => c.Mod)
                .Concat(dec?.Candidates.Select(c => c.Mod) ?? []).Concat(dec?.Owners.Select(o => o.Mod) ?? [])
                .Where(touched.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (relevant.Count > 0) r.JobsToRerank.Add($"{j.Job}{(dec != null ? $" (decided: {dec.Status})" : "")}: {string.Join(", ", relevant)}");
        }
        foreach (var j in jobs)
            foreach (var o in j.Owners.Where(o => r.Mods.Any(m => m.Kind == "removed" && m.Mod.Equals(o.Mod, StringComparison.OrdinalIgnoreCase))))
                r.Decisions.Add($"job {j.Job}: its owner {o.Mod} ({o.Context}) is no longer installed - the job needs a new owner");

        // 5. setting decisions: a decided setting that is gone or changed; new settings in decided mods
        foreach (var file in Directory.Exists(Path.Combine(ws.DecisionsDir, "settings")) ? Directory.GetFiles(Path.Combine(ws.DecisionsDir, "settings"), "*.json") : [])
        {
            var dec = Json.Read<SettingDecisionFile>(file);
            if (dec == null) continue;
            var sheet = sheetsNow.GetValueOrDefault(dec.Mod);
            if (sheet == null)
            {
                if (r.Mods.Any(m => m.Mod.Equals(dec.Mod, StringComparison.OrdinalIgnoreCase) && m.Kind == "removed")) r.Decisions.Add($"{dec.Mod}: removed - its {dec.Settings.Count} setting decisions no longer apply");
                continue;
            }
            var ids = sheet.Settings.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var gone = dec.Settings.Where(s => !ids.Contains(s.Id)).ToList();
            if (gone.Count > 0) r.Decisions.Add($"{dec.Mod}: {gone.Count} decided setting(s) no longer exist ({string.Join(", ", gone.Take(3).Select(s => s.Id))}{(gone.Count > 3 ? " ..." : "")}) - find where they went");
            var diff = r.Diffs.FirstOrDefault(d => d.Mod.Equals(dec.Mod, StringComparison.OrdinalIgnoreCase));
            if (diff == null) continue;
            var changedDecided = diff.SettingsChanged.Where(c => dec.Settings.Any(s => c.StartsWith(s.Id + ":", StringComparison.OrdinalIgnoreCase))).ToList();
            if (changedDecided.Count > 0) r.Decisions.Add($"{dec.Mod}: {changedDecided.Count} decided setting(s) changed in the mod ({string.Join("; ", changedDecided.Take(3))}) - re-check the decision");
            var undecided = diff.SettingsAdded.Where(a => !dec.Settings.Any(s => s.Id.Equals(a, StringComparison.OrdinalIgnoreCase)) && !dec.Groups.Any(g => g.Matches(a))).ToList();
            if (undecided.Count > 0) r.Decisions.Add($"{dec.Mod}: {undecided.Count} new setting(s) to decide ({string.Join(", ", undecided.Take(3))}{(undecided.Count > 3 ? " ..." : "")})");
        }

        // 6. SkyrimNet
        if (before.SkyrimNetBuild != now.SkyrimNetBuild && now.SkyrimNetBuild != null)
            r.SkyrimNet.Add($"SkyrimNet build {before.SkyrimNetBuild ?? "?"} -> {now.SkyrimNetBuild}");
        if (before.SkyrimNetBase != now.SkyrimNetBase)
            r.SkyrimNet.Add($"SkyrimNet base content {before.SkyrimNetBase ?? "?"} -> {now.SkyrimNetBase ?? "?"}");
        var baseChanged = now.BaseFiles.Where(kv => !before.BaseFiles.TryGetValue(kv.Key, out var h) || h != kv.Value).Select(kv => kv.Key).ToList();
        var baseGone = before.BaseFiles.Keys.Where(k => !now.BaseFiles.ContainsKey(k)).ToList();
        if (baseChanged.Count + baseGone.Count > 0)
            r.SkyrimNet.Add($"{baseChanged.Count} of SkyrimNet's own files new or changed, {baseGone.Count} gone");
        foreach (var p in baseChanged.Where(now.BaseOverrides.ContainsKey))
            r.SkyrimNet.Add($"override to review: {p} - SkyrimNet changed its own copy; {now.BaseOverrides[p]} still overrides it with a copy written for the old one");
        foreach (var p in baseGone.Where(before.BaseOverrides.ContainsKey))
            r.SkyrimNet.Add($"override of a file SkyrimNet no longer ships: {p} ({before.BaseOverrides[p]})");

        // 7. houseCARL
        if (before.HouseCarlServer != now.HouseCarlServer && now.HouseCarlServer != null)
            r.HouseCarl.Add($"houseCARL server {Short(before.HouseCarlServer)} -> {Short(now.HouseCarlServer)}");
        if (now.HouseCarlTools.Count > 0 && before.HouseCarlTools.Count > 0)
        {
            foreach (var t in now.HouseCarlTools.Keys.Except(before.HouseCarlTools.Keys)) r.HouseCarl.Add($"new tool {t}");
            foreach (var t in before.HouseCarlTools.Keys.Except(now.HouseCarlTools.Keys)) r.HouseCarl.Add($"tool removed: {t}{(UsedByCore.Contains(t) ? " - CONCORD CALLS IT" : "")}");
            foreach (var t in now.HouseCarlTools.Keys.Intersect(before.HouseCarlTools.Keys).Where(t => now.HouseCarlTools[t] != before.HouseCarlTools[t]))
                r.HouseCarl.Add($"tool {t}: its input schema changed{(UsedByCore.Contains(t) ? " - Concord calls it: re-verify the calls" : "")}");
        }

        // 7b. Nexus: installed files with a newer file upstream, or withdrawn by their author
        if (ctx.Nexus is { } nx)
            foreach (var m in nx.Mods.Where(m => m.Verdict is "removed" or "outdated").OrderBy(m => m.Verdict != "removed").ThenBy(m => m.Mod, StringComparer.OrdinalIgnoreCase))
                r.NexusUpdates.Add(m.Verdict == "removed"
                    ? $"{m.Mod} [{m.ModId}]: the installed file was withdrawn by its author - read the page before replacing it"
                    : $"{m.Mod} [{m.ModId}] v{m.InstalledVersion}: newest {m.Newest ?? "(no live file of the same name - check the page)"}");

        // 8. bridges and the Chronicle against the new entry points
        foreach (var (id, s) in now.Bridges)
        {
            var b0 = before.Bridges.GetValueOrDefault(id);
            if (b0 == null) { r.Bridges.Add($"{id}: new ({s.Status})"); continue; }
            if (b0.Status != s.Status) r.Bridges.Add($"{id}: {b0.Status} -> {s.Status}");
            foreach (var t in s.Targets.Except(b0.Targets)) r.Bridges.Add($"{id}: now calls {t}");
            foreach (var t in b0.Targets.Except(s.Targets)) r.Bridges.Add($"{id}: no longer reaches {t}");
            if (touched.Contains(ctx.ModOfPlugin.GetValueOrDefault(s.Plugin) ?? "") && b0.Status == s.Status && s.Status == "ready")
                r.Bridges.Add($"{id}: its mod changed - the bridge still checks out, rebuild it and test it once in game");
        }
        foreach (var id in before.Bridges.Keys.Except(now.Bridges.Keys, StringComparer.OrdinalIgnoreCase)) r.Bridges.Add($"{id}: no longer chosen / present");
        foreach (var (type, s) in now.Chronicle)
        {
            var c0 = before.Chronicle.GetValueOrDefault(type);
            if (c0 == null) { r.Chronicle.Add($"{type}: new ({s.Status})"); continue; }
            if (c0.Status != s.Status) r.Chronicle.Add($"{type}: {c0.Status} -> {s.Status}");
            if (!c0.QuestStages.SequenceEqual(s.QuestStages))
                r.Chronicle.Add($"{type}: {s.Quest} stages {string.Join(",", c0.QuestStages)} -> {string.Join(",", s.QuestStages)} - check the stage meanings");
        }
        foreach (var type in before.Chronicle.Keys.Except(now.Chronicle.Keys, StringComparer.OrdinalIgnoreCase))
            r.Chronicle.Add($"{type}: gone from the catalogue - saves keep its instances; if it was renamed, list the old id in the new entry's renamed_from");

        // 9. the rules every stage reads (M9): the user's changes, or a new Concord's shipped rules
        if (before.Rules.Count > 0)
            foreach (var (file, hash) in now.Rules.Where(kv => before.Rules.GetValueOrDefault(kv.Key) != kv.Value))
                r.Rules.Add($"{file}: the effective rules changed since the baseline - {file switch
                {
                    "jobs" => "re-run the job scan and re-rank the jobs that changed (S4)",
                    "ranking" => "re-rank (S4): criteria or weights changed",
                    "questions" => "the questionnaire changed (S5)",
                    "bridge-guards" => "rebuild the bridges (S9)",
                    _ => "the general rules changed: re-judge what they govern (concord rules status lists the changes)",
                }}");

        // the work, in pipeline order
        var remap = r.Diffs.Where(d => d.MapStale || r.Mods.Any(m => m.Mod == d.Mod && m.Kind == "new")).Select(d => d.Mod).ToList();
        if (r.Renames.Count > 0) r.Work.Add(new WorkItem("S12", $"{r.Renames.Count} mod folder(s) renamed in MO2 ({r.Renames.Count(x => x.HasMap)} with a feature map): carry their maps, rankings and decisions over first",
            "concord update renames (preview), then concord update renames --apply"));
        if (r.Rules.Count > 0) r.Work.Add(new WorkItem("rules", $"{r.Rules.Count} rule file(s) changed: {string.Join(", ", r.Rules.Select(x => x.Split(':')[0]))}", "concord rules status; redo the stages named below"));
        var redo = r.Mods.Count(m => m.Kind != "version");
        var pluginsMoved = r.Diffs.Where(d => d.PluginsAdded.Count + d.PluginsRemoved.Count > 0).Select(d => d.Mod)
            .Concat(r.Mods.Where(m => m.Kind is "new" or "removed" && (now.Mods.GetValueOrDefault(m.Mod) ?? before.Mods.GetValueOrDefault(m.Mod))?.Plugins.Count > 0).Select(m => m.Mod))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (pluginsMoved.Count > 0)
            r.Work.Add(new WorkItem("S1-S2", $"plugins added or removed in {pluginsMoved.Count} mod(s) ({string.Join(", ", pluginsMoved.Take(5))}{(pluginsMoved.Count > 5 ? " ..." : "")}): the records changed",
                "concord extract (done by update status), then concord records"));
        else if (redo > 0) r.Work.Add(new WorkItem("S1-S2", $"{redo} mods new / changed / removed", "concord extract (done by update status) and concord records if quests or dialogue changed"));
        if (remap.Count > 0) r.Work.Add(new WorkItem("S3", $"map {remap.Count} mod(s) again, starting from what changed in them: {string.Join(", ", remap.Take(8))}{(remap.Count > 8 ? " ..." : "")}", "concord map status; concord dossier MOD; the diff above lists new features"));
        if (r.Dependents.Count > 0) r.Work.Add(new WorkItem("S3", $"recheck {r.Dependents.Count} mod(s) that depend on changed ones", "their maps' links and hand-offs (dossier: dependencies)"));
        if (r.JobsToRerank.Count > 0) r.Work.Add(new WorkItem("S4", $"re-rank {r.JobsToRerank.Count} job(s): {string.Join("; ", r.JobsToRerank.Take(5))}", "concord jobs; concord rank show JOB"));
        if (r.Diffs.Any(d => d.SettingsAdded.Count > 0)) r.Work.Add(new WorkItem("S5", "questions only for new trade-offs the new settings / features bring", "concord ask status"));
        if (r.Decisions.Count > 0 || r.Diffs.Any(d => d.SettingsAdded.Count + d.SettingsChanged.Count > 0))
            r.Work.Add(new WorkItem("S6", "decide new settings, re-check changed and orphaned decisions", "concord sheet; concord decide status"));
        if (redo > 0 || r.Decisions.Count > 0) r.Work.Add(new WorkItem("S7", "rebuild and reinstall the delivery", "concord deliver build -> install (MO2 closed) -> verify"));
        if (r.SkyrimNet.Count > 0 || r.Diffs.Any(d => d.SkyrimNetAdded.Count + d.SkyrimNetRemoved.Count > 0))
            r.Work.Add(new WorkItem("S8", "re-audit the SkyrimNet layer; review every override listed above against SkyrimNet's new copy", "concord skyrimnet audit"));
        if (r.Bridges.Count > 0) r.Work.Add(new WorkItem("S9", "fix or rebuild the bridges listed above, then test the changed ones once in game", "concord bridge check -> build -> install"));
        if (r.Chronicle.Count > 0 || r.Bridges.Count > 0) r.Work.Add(new WorkItem("S10", "rebuild the Chronicle (renamed types: renamed_from)", "concord chronicle check -> build -> install"));
        if (r.HouseCarl.Count > 0) r.Work.Add(new WorkItem("core", "houseCARL changed: re-run the core's houseCARL calls (records, menus, bridge / chronicle install)", "concord records; a bridge install-test"));
        if (r.NexusUpdates.Count > 0) r.Work.Add(new WorkItem("upstream", $"{r.NexusUpdates.Count} installed file(s) have a newer file on Nexus or were withdrawn - optional; an update starts a new run",
            "state\\nexus.md; update in MO2 (game closed), then concord update status"));
        r.Work.Add(new WorkItem("end", "when the run is finished and delivered", "concord update accept (the new baseline)"));
        return r;
    }

    /// <summary>houseCARL tools Concord's core calls itself.</summary>
    private static readonly HashSet<string> UsedByCore = ["housecarl_records", "housecarl_create", "housecarl_create_plugin", "housecarl_decompile_script"];

    private static string Short(string? s) => s == null ? "?" : s.Length > 60 ? s[..60] + "..." : s;

    private static void CompareCatalogs(ModCatalog? a, ModCatalog? b, ModDiff d)
    {
        if (b == null) { d.Other.Add("no current catalog - run concord extract"); return; }
        var fa = (a?.Configs ?? []).Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fb = b.Configs.Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        d.ConfigFilesAdded.AddRange(fb.Except(fa).OrderBy(x => x));
        d.ConfigFilesRemoved.AddRange(fa.Except(fb).OrderBy(x => x));
        // by file: a mod can ship two files for one action (a pre-Beta 25 copy and its new one)
        static string Rel(string f) => f.StartsWith(SkyrimNet.SnContent.Root, StringComparison.OrdinalIgnoreCase) ? f[SkyrimNet.SnContent.Root.Length..] : f;
        static IEnumerable<string> Sn(ModCatalog? c) => c == null ? [] :
            c.SkyrimNet.Actions.Select(x => $"action {x.Name ?? "?"} ({Rel(x.File)})")
                .Concat(c.SkyrimNet.Prompts.Select(x => $"prompt {x.PromptPath} ({x.Layer})"))
                .Concat(c.SkyrimNet.Triggers.Select(x => "trigger " + x))
                .Concat(c.SkyrimNet.Packages.Select(x => $"package {x.Id} {x.Version}"))
                .Concat(c.SkyrimNet.RuntimeRegistrations.Select(x => $"{x.Kind} {x.Name}"));
        var sa = Sn(a).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sb = Sn(b).ToHashSet(StringComparer.OrdinalIgnoreCase);
        d.SkyrimNetAdded.AddRange(sb.Except(sa).OrderBy(x => x));
        d.SkyrimNetRemoved.AddRange(sa.Except(sb).OrderBy(x => x));
        var ea = (a?.ScriptEvents ?? []).SelectMany(e => e.Listens.Select(x => "listens " + x).Concat(e.Sends.Select(x => "sends " + x))).ToHashSet(StringComparer.Ordinal);
        var eb = b.ScriptEvents.SelectMany(e => e.Listens.Select(x => "listens " + x).Concat(e.Sends.Select(x => "sends " + x))).ToHashSet(StringComparer.Ordinal);
        d.EventsAdded.AddRange(eb.Except(ea).OrderBy(x => x));
        d.EventsRemoved.AddRange(ea.Except(eb).OrderBy(x => x));
        var ma = (a?.McmMenus ?? []).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var m in b.McmMenus.Where(m => !ma.Contains(m.Name))) d.Other.Add($"new menu {m.Name} ({m.Options.Count} options)");
        foreach (var m in ma.Where(n => b.McmMenus.All(x => !x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))) d.Other.Add($"menu gone: {m}");
        var an = (a?.Animations ?? []).Sum(x => x.Entries);
        var bn = b.Animations.Sum(x => x.Entries);
        if (a != null && an != bn) d.Other.Add($"animation entries {an} -> {bn}");
        var da = (a?.Distributors ?? []).GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var db = b.Distributors.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        if (a != null)
        {
            foreach (var (p, x) in db.Where(kv => !da.ContainsKey(kv.Key)).OrderBy(kv => kv.Key)) d.Distributors.Add($"{p}: added ({x.Kind}, {x.Lines} lines)");
            foreach (var (p, x) in da.Where(kv => !db.ContainsKey(kv.Key)).OrderBy(kv => kv.Key)) d.Distributors.Add($"{p}: removed ({x.Kind})");
            foreach (var (p, x) in db.Where(kv => da.TryGetValue(kv.Key, out var o) && o.Lines != kv.Value.Lines).OrderBy(kv => kv.Key))
                d.Distributors.Add($"{p}: {da[p].Lines} -> {x.Lines} lines");
        }
        else foreach (var p in db.Keys.OrderBy(x => x)) d.Other.Add($"new distributor file {p}");
    }

    /// <summary>#14: the mod's plugins against the baseline (added, removed, now inactive / active again) and its
    /// distributor files whose content changed although their line count did not (the inventory hashes every key file;
    /// the catalog's per-file line counts cannot see a same-length edit).</summary>
    private static void ComparePlugins(Work.ModRecord? old, Work.ModRecord now, MapContext ctx, ModDiff d)
    {
        if (old == null) return;
        var active = ctx.Plugins.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in now.Plugins.Except(old.Plugins, StringComparer.OrdinalIgnoreCase).OrderBy(x => x))
            d.PluginsAdded.Add(p + (active.Contains(p) ? "" : " (not active)"));
        foreach (var p in old.Plugins.Except(now.Plugins, StringComparer.OrdinalIgnoreCase).OrderBy(x => x))
            d.PluginsRemoved.Add(p);
        // a distributor file edited in place (same line count): its own fingerprint moved while the catalog shows no other change
        if (d.Distributors.Count == 0 && old.OwnFingerprint != now.OwnFingerprint && d.Empty && ctx.Catalogs.GetValueOrDefault(now.Name) is { Distributors.Count: > 0 } cat)
            d.Distributors.Add($"files changed; distributor file(s) {string.Join(", ", cat.Distributors.Select(x => x.Path).Take(4))} may be among them (same line count) - compare them");
    }

    private static void CompareSheets(SheetFile? a, SheetFile? b, ModDiff d)
    {
        if (b == null) return;
        var ra = (a?.Settings ?? []).GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var rb = b.Settings.GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        d.SettingsAdded.AddRange(rb.Keys.Where(k => !ra.ContainsKey(k)).OrderBy(x => x));
        d.SettingsRemoved.AddRange(ra.Keys.Where(k => !rb.ContainsKey(k)).OrderBy(x => x));
        foreach (var (id, nb) in rb)
        {
            if (!ra.TryGetValue(id, out var na)) continue;
            var what = new List<string>();
            // the rule for passwords is another one than in an older Concord: hidden then and shown now is no change of the mod
            if (na.Default != nb.Default && !Secrets.IsMask(na.Default) && !Secrets.IsMask(nb.Default)) what.Add($"default {na.Default ?? "-"} -> {nb.Default ?? "-"}");
            if (na.Min != nb.Min || na.Max != nb.Max) what.Add($"range {na.Min}-{na.Max} -> {nb.Min}-{nb.Max}");
            if (!(na.Choices ?? []).SequenceEqual(nb.Choices ?? [])) what.Add("choices changed");
            if (na.Kind != nb.Kind) what.Add($"kind {na.Kind} -> {nb.Kind}");
            if (what.Count > 0) d.SettingsChanged.Add($"{id}: {string.Join(", ", what)}");
        }
    }

    private static Dictionary<string, SheetFile> ReadSheets(Workspace ws)
    {
        var d = new Dictionary<string, SheetFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Sheets.AllStored(ws.StateDir)) d[s.Mod] = s;
        return d;
    }

    private static List<JobDecision> ReadJobDecisions(Workspace ws)
    {
        var dir = Path.Combine(ws.DecisionsDir, "jobs");
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(Json.Read<JobDecision>).OfType<JobDecision>().ToList() : [];
    }

    public static string Render(UpdateReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Update run - changes since the baseline of {r.Since} (now {r.Now})").AppendLine();
        if (r.Unchanged)
        {
            sb.AppendLine("Nothing changed since the baseline.");
            if (r.NexusUpdates.Count > 0)
            {
                sb.AppendLine().AppendLine($"## Newer files on Nexus ({r.NexusUpdates.Count})");
                foreach (var l in r.NexusUpdates) sb.AppendLine($"- {l}");
            }
            return sb.ToString();
        }
        sb.AppendLine("## The work, in pipeline order");
        foreach (var w in r.Work) sb.AppendLine($"- **{w.Stage}** {w.What} - `{w.How}`");
        void Section(string title, IReadOnlyCollection<string> lines)
        {
            if (lines.Count == 0) return;
            sb.AppendLine().AppendLine($"## {title} ({lines.Count})");
            foreach (var l in lines) sb.AppendLine($"- {l}");
        }
        if (r.Renames.Count > 0)
        {
            sb.AppendLine().AppendLine($"## Renamed in MO2 ({r.Renames.Count}) - new folder name; same files, or the same Nexus page");
            foreach (var x in r.Renames) sb.AppendLine($"- {x.From} -> {x.To}{(x.HasMap ? " (has a feature map)" : "")}{(x.SameFiles ? "" : " (same Nexus page; its files changed too)")}");
        }
        sb.AppendLine().AppendLine($"## Mods ({r.Mods.Count})");
        foreach (var g in r.Mods.GroupBy(m => m.Kind))
            sb.AppendLine($"- {(g.Key == "version" ? "version changed (files the same)" : g.Key)} ({g.Count()}): {string.Join(", ", g.Select(m => m.Mod + (m.VersionBefore != m.VersionNow && m.Kind != "new" && m.Kind != "removed" ? $" {m.VersionBefore ?? "?"} -> {m.VersionNow ?? "?"}" : "")))}");
        if (r.Diffs.Count > 0)
        {
            sb.AppendLine().AppendLine("## What changed inside them");
            foreach (var d in r.Diffs)
            {
                sb.AppendLine().AppendLine($"### {d.Mod}{(d.MapStale ? " - feature map is for the old version: map again" : "")}");
                void L(string label, List<string> items, int max = 12)
                {
                    if (items.Count == 0) return;
                    sb.AppendLine($"- {label} ({items.Count}): {string.Join("; ", items.Take(max))}{(items.Count > max ? $" (+{items.Count - max})" : "")}");
                }
                L("new settings", d.SettingsAdded);
                L("settings gone", d.SettingsRemoved);
                L("settings changed", d.SettingsChanged);
                L("new config files", d.ConfigFilesAdded);
                L("config files gone", d.ConfigFilesRemoved);
                L("new SkyrimNet content", d.SkyrimNetAdded);
                L("SkyrimNet content gone", d.SkyrimNetRemoved);
                L("new mod events", d.EventsAdded);
                L("mod events gone", d.EventsRemoved);
                L("plugins added", d.PluginsAdded);
                L("plugins removed", d.PluginsRemoved);
                L("distributor files", d.Distributors);
                L("other", d.Other);
            }
        }
        Section("Mods that depend on changed ones (recheck)", r.Dependents);
        Section("Jobs to re-rank", r.JobsToRerank);
        Section("Decisions", r.Decisions);
        Section("SkyrimNet", r.SkyrimNet);
        Section("houseCARL", r.HouseCarl);
        Section("Bridges", r.Bridges);
        Section("Chronicle", r.Chronicle);
        Section("Rules", r.Rules);
        Section("Newer files on Nexus", r.NexusUpdates);
        return sb.ToString();
    }
}
