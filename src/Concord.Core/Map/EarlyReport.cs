using System.Text;
using Concord.Core.Deps;
using Concord.Core.Util;

namespace Concord.Core.Map;

/// <summary>The report a user gets before any mod is mapped (M10): facts read straight from the modlist - what is broken,
/// which mod overrides another mod's settings, which mods are likely to fight over an exclusive job, key clashes. No
/// judgment and no decision: a choice made on it is stored as provisional (JobDecision.Provisional) and Concord asks
/// again when the maps it rested on arrive or change.</summary>
public static class EarlyReport
{
    public static string Build(MapContext ctx, IReadOnlyList<JobRule> jobs)
    {
        var sb = new StringBuilder();
        var st = ctx.Ws.StateDir;
        var tiers = MapTiers.Compute(ctx, jobs);
        var maps = ctx.Inventory.ModsByName.Keys.ToDictionary(m => m, m => FeatureMaps.Load(ctx, m), StringComparer.OrdinalIgnoreCase);
        sb.AppendLine($"# Early report - {ctx.Ws.Config.Profile} ({DateTime.Now:yyyy-MM-dd HH:mm})");
        sb.AppendLine();
        sb.AppendLine("Facts read from the modlist, before the mods are mapped. Nothing here is a decision. A choice made now is " +
                      "stored as provisional: when the maps it rests on arrive or change, Concord marks it for a second look.");

        // what to know before trusting the rest: data from another load order, mods left out, a stale masterlist
        var caveats = new List<string>();
        if (ctx.HasRecords && MapContext.RecordsProblem(st, ctx.Ws.Config.Profile) is { } records) caveats.Add(records);
        var ignored = ctx.Ws.IgnoredMods();
        if (ignored.Count > 0)
            caveats.Add($"{ignored.Count} mod(s) on the ignore list count as disabled in every analysis, so conflicts with them do not show: {string.Join(", ", ignored)}");
        if (ctx.Dlls?.OtherProfile is { } dlls) caveats.Add(dlls);
        if (ctx.Papyrus?.Notes.FirstOrDefault(n => n.Contains("comes from a game session")) is { } papyrus) caveats.Add(papyrus);
        if (ctx.Loot?.MasterlistDate is { } md && DateTime.TryParse(md, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var mdDate) && Ages.WholeDays(mdDate) > 14)
            caveats.Add($"LOOT's masterlist is from {md} ({Ages.Old(mdDate)}) - open LOOT once to update it, then run 'concord loot'");
        if (caveats.Count > 0)
        {
            sb.AppendLine().AppendLine("## Read first");
            foreach (var c in caveats) sb.AppendLine("- " + c);
        }

        sb.AppendLine().AppendLine("## Mapping progress");
        foreach (var g in tiers.Values.GroupBy(t => t.Tier).OrderBy(g => Array.IndexOf(new[] { "deep", "light", "code", "auto" }, g.Key)))
        {
            var done = g.Count(t => maps[t.Mod] is { Map: not null, Stale: false });
            sb.AppendLine($"- {g.Key}: {done} of {g.Count()} mapped" + g.Key switch
            {
                "deep" => " (Claude, full map and review)",
                "light" => " (Claude, lighter map)",
                "code" => " (Concord, no model)",
                _ => " (no behaviour - assets, records, patches)",
            });
        }

        sb.AppendLine().AppendLine("## Problems to fix first");
        var health = Json.Read<Dictionary<string, List<string>>>(Path.Combine(st, "health.json")) ?? [];
        var missingMasters = health.GetValueOrDefault("missing_masters") ?? [];
        sb.AppendLine(missingMasters.Count == 0 ? "- No missing masters." : $"- {missingMasters.Count} plugin(s) with a missing master:");
        foreach (var m in missingMasters.Take(20)) sb.AppendLine("  - " + m);
        var broken = ctx.Unlinked.Where(u => u.Verdict is "broken" or "partial").ToList();
        sb.AppendLine(broken.Count == 0 ? "- No script that cannot run." : $"- {broken.Count} script(s) that cannot run fully (broken / partial):");
        foreach (var u in broken.Take(25)) sb.AppendLine($"  - {u.Mod}: {u.Script} - {u.Verdict}: {u.Why}");
        var addOns = ctx.Unlinked.Where(u => u.Why.StartsWith(ScriptClassifier.AddOn, StringComparison.Ordinal)).ToList();
        if (addOns.Count > 0)
        {
            sb.AppendLine($"- Note: {addOns.Count} script(s) are add-ons for a mod you do not have, so they do nothing. Does the mod's page list that mod as required? Then install it:");
            foreach (var u in addOns.Take(15)) sb.AppendLine($"  - {u.Mod}: {u.Script} needs the script {string.Join(", ", u.Missing)}");
            if (addOns.Count > 15) sb.AppendLine($"  - and {addOns.Count - 15} more: \"not used\" in state\\unlinked-scripts.json");
        }
        var lost = ctx.MissingFragments.Where(f => f.Unused == null).ToList();
        if (lost.Count > 0)
        {
            sb.AppendLine($"- {lost.Count} fragment script(s) missing (the quest stage / dialogue line they belong to does nothing):");
            foreach (var g in lost.GroupBy(f => ctx.ModOfPlugin.GetValueOrDefault(f.Plugin) ?? f.Plugin).OrderByDescending(g => g.Count()).Take(15))
                sb.AppendLine($"  - {g.Key}: {g.Count()} ({string.Join(", ", g.Take(3).Select(f => f.Script))}{(g.Count() > 3 ? ", ..." : "")})");
        }
        if (ctx.MissingFragments.Count > lost.Count)
            sb.AppendLine($"- Note: {ctx.MissingFragments.Count - lost.Count} more missing fragment script(s) that nobody misses (the line never plays, or its author marked the script for deletion): " +
                          "\"unused\" in state\\missing-fragment-scripts.json says why");

        // LOOT's masterlist (state\loot.json): only what needs doing - "say" notes and clean verdicts stay in state\loot.md
        if (ctx.Loot is { MasterlistDate: { } date } loot)
        {
            var act = loot.Plugins.SelectMany(p => p.Findings.Where(f => f.Kind is "error" or "warn" or "requirement" or "incompatible" or "dirty")
                .Select(f => (p, f))).ToList();
            sb.AppendLine(act.Count == 0
                ? $"- LOOT's masterlist ({date}): nothing to fix ({loot.Plugins.Count} plugins with notes - state\\loot.md)."
                : $"- LOOT's masterlist ({date}): {act.Count} finding(s) to look at (all of them: state\\loot.md):");
            foreach (var (p, f) in act.Take(25))
                sb.AppendLine($"  - {p.Plugin} ({p.Mod}{(p.Active ? "" : ", inactive")}): {f.Kind}: {(f.Text.Length > 200 ? f.Text[..200] + "…" : f.Text)}");
            if (DateTime.TryParse(date, out var d) && Ages.WholeDays(d) > 30)
                sb.AppendLine($"  - the masterlist is {Ages.Old(d)}: run LOOT once to refresh it");
        }
        else sb.AppendLine("- LOOT's masterlist was not read (no LOOT data, or deps / extract not run since this was added).");

        // houseCARL's check (state\hccheck.json): errors in full, unbound properties as counts
        if (ctx.HcCheck is { } hc)
        {
            var (errors, unbound) = Verify.HcCheck.Counts(hc.Rows);
            sb.AppendLine($"- houseCARL check ({hc.Taken}): {errors} error(s), {unbound:N0} unbound script properties to verify, " +
                          $"{hc.Unreadable.Count} unreadable record(s) (all of them: state\\hccheck.md):");
            foreach (var f in hc.Unreadable) sb.AppendLine($"  - unreadable: {f.Plugin}: {Verify.HcCheck.Describe(f)}");
            foreach (var r in hc.Rows.Where(r => r.Open.Keys.Any(k => !k.StartsWith("unbound"))).Take(15))
                sb.AppendLine($"  - {r.Plugin} ({r.Mod ?? "?"}): {string.Join(", ", r.Open.Where(c => !c.Key.StartsWith("unbound")).Select(c => $"{c.Value} {c.Key}"))}" +
                              (r.Groups.FirstOrDefault(g => !g.StartsWith("unbound")) is { } g ? $" - {(g.Length > 160 ? g[..160] + "…" : g)}" : ""));
        }
        else sb.AppendLine("- houseCARL's check has not run ('concord hccheck').");

        // Nexus (state\nexus.json): withdrawn or retired installed files, missing requirements - the rest stays in state\nexus.md
        if (ctx.Nexus is { } nx)
        {
            var bad = nx.Mods.Where(m => m.Verdict is "removed" or "outdated" or "gone").ToList();
            var missing = Deps.NexusFacts.Missing(nx, "required").Concat(Deps.NexusFacts.Missing(nx, "offsite")).ToList();
            var unasked = nx.Mods.Count(m => m.Verdict == "not-asked");
            if (unasked > 0) sb.AppendLine($"- Nexus: {unasked} of {nx.Mods.Count} linked mod(s) not looked up yet (Concord was offline).");
            var unanswered = nx.Mods.Count(m => m.Verdict == "not-answered");
            if (unanswered > 0) sb.AppendLine($"- Nexus: {unanswered} of {nx.Mods.Count} linked mod(s) not looked up yet (Nexus answered with an error; the next check asks again).");
            if (bad.Count + missing.Count > 0 || unasked + unanswered == 0) sb.AppendLine(bad.Count + missing.Count == 0
                ? $"- Nexus ({Deps.NexusFacts.Day(nx)}): every linked file is current and every Nexus requirement is installed (state\\nexus.md)."
                : $"- Nexus ({Deps.NexusFacts.Day(nx)}): {bad.Count} installed file(s) retired for a newer one or withdrawn, {missing.Select(x => x.Req.Name).Distinct().Count()} requirement(s) not installed (all of it: state\\nexus.md):");
            foreach (var m in bad.OrderBy(m => m.Verdict != "removed").ThenBy(m => m.Mod, StringComparer.OrdinalIgnoreCase).Take(20))
                sb.AppendLine($"  - {m.Mod}: {m.Verdict}{(m.Newest != null ? $" - newest {m.Newest}" : "")}");
            foreach (var (mod, q) in missing.Take(20))
                sb.AppendLine($"  - {mod} needs {q.Name}{(q.External ? " (off-site)" : "")}");
        }
        else sb.AppendLine("- Nexus facts were not read (run `concord nexus` or extract).");

        // SKSE plugins (state\skse-dlls.json): DLLs SKSE will not load on this game, or did not at the last start
        if (ctx.Dlls is { } dl)
        {
            var bad = dl.Dlls.Where(d => d.Wins && (d.Verdict is "refused" or "unknown" ||
                                                    d.Log != null && !d.Log.StartsWith("loaded correctly") && d.Verdict != "helper")).ToList();
            // the log is silent on a file that came after it, so only what it says did load is counted
            var win = dl.Dlls.Where(d => d.Wins && d.Verdict != "helper").ToList();
            var loaded = win.Count(d => d.Log?.StartsWith("loaded correctly") == true);
            var seen = dl.LogFile != null ? $"; SKSE's log confirms {loaded} of {win.Count} loaded at the last start{(loaded < win.Count ? " (the others changed since, or the log does not name them)" : "")}" : "";
            sb.AppendLine(bad.Count == 0
                ? $"- SKSE plugins (game {dl.Runtime ?? "?"}, SKSE {dl.Skse ?? "?"}): every one this list loads fits{seen} (state\\skse-dlls.md)."
                : $"- SKSE plugins (game {dl.Runtime ?? "?"}, SKSE {dl.Skse ?? "?"}): {bad.Count} will not load, did not, or could not be judged (state\\skse-dlls.md):");
            foreach (var d in bad.Take(20))
                sb.AppendLine($"  - {d.Mod}: {d.File} - {d.Why}{(d.Log != null ? $"; SKSE log: \"{d.Log}\"" : "")}");
            // scripts whose natives may not bind: confirmed by the Papyrus log, or no DLL names them (leads; the weak ones
            // - names absent from a DLL - stay in skse-dlls.md)
            var nat = (dl.Natives ?? []).Where(n => n.Level is "confirmed" or "no-dll").ToList();
            if (nat.Count > 0)
            {
                sb.AppendLine($"- Script natives that may not bind ({nat.Count}; state\\skse-dlls.md):");
                foreach (var n in nat.Take(15))
                    sb.AppendLine($"  - [{n.Level}] {n.Mod}: {n.Script}{(n.Providers.Count > 0 ? $" (DLL: {string.Join(", ", n.Providers)})" : "")}");
            }
        }
        else sb.AppendLine("- SKSE plugins were not checked (run `concord dlls` or extract).");

        // Papyrus log triage (state\papyrus.json): the mods whose scripts logged real errors in the last session
        if (ctx.Papyrus is { } pap)
        {
            var mods = pap.Mods.Where(m => m.CountingGroups > 0).ToList();
            sb.AppendLine($"- Papyrus log ({pap.Opened} .. {pap.Last}): {pap.Errors:N0} errors, {pap.Warnings:N0} warnings; " +
                          $"{mods.Count} mod(s) with errors that count (state\\papyrus.md){(mods.Count > 0 ? ":" : ".")}");
            foreach (var m in mods.Take(15))
                sb.AppendLine($"  - {m.Mod}: {m.Errors} errors in {m.CountingGroups} group(s) ({string.Join(", ", m.Kinds)})");
        }
        else sb.AppendLine("- The Papyrus log was not read (run `concord papyrus` after playing).");

        // Crash Logger triage (state\crashes.json): signatures put on a mod, and recurring ones without a verdict
        if (ctx.Crashes is { } cr)
        {
            var counted = cr.Groups.Where(g => g.Counts).ToList();
            var open = cr.Groups.Where(g => g.Verdict == null && !g.Counts && g.OldGame == null && g.Files.Count > 1).ToList();
            sb.AppendLine($"- Crashes ({cr.Logs} Crash Logger logs, {cr.Groups.Count} signatures): {counted.Count} put on a mod, " +
                          $"{open.Count} recurring with no verdict yet (state\\crashes.md){(counted.Count + open.Count > 0 ? ":" : ".")}");
            foreach (var g in counted.Take(10))
                sb.AppendLine($"  - {g.Mod}: {g.Files.Count}x {g.Location}{(g.Verdict != null ? $" ({g.Verdict}{(g.Reopened ? ", reopened" : "")})" : " (its own DLL)")}");
            foreach (var g in open.Take(10))
                sb.AppendLine($"  - no verdict: {g.Number}. {g.Files.Count}x {g.Location} in {g.Where}");
        }
        else sb.AppendLine("- Crash logs were not read (run `concord crashes`).");

        // sound files the game may not play (state\audio.json): leads for audio crashes
        if (ctx.Audio is { } au)
        {
            var bad = au.Findings.Where(f => f.Level == "bad").ToList();
            sb.AppendLine($"- Sound files ({au.Checked:N0} checked): {bad.Count} the game may not play, " +
                          $"{au.Findings.Count - bad.Count} odd (state\\audio.md){(bad.Count > 0 ? ":" : ".")}");
            foreach (var g in bad.GroupBy(f => (f.Mod, f.What)).Take(10))
                sb.AppendLine($"  - {g.Key.Mod}: {g.Count()} - {g.Key.What} (e.g. {g.First().File})");
        }
        else sb.AppendLine("- Sound files were not checked (run `concord audio`).");

        sb.AppendLine().AppendLine("## Mods that replace another mod's settings file");
        sb.AppendLine("The copy the game reads comes from the later mod; a change to the earlier mod's file does nothing.");
        var overrides = ctx.Catalogs.SelectMany(kv => kv.Value.Configs.Where(c => !c.Wins && c.WinnerIfLost != null && !c.WinnerIfLost.Equals(kv.Key, StringComparison.OrdinalIgnoreCase))
            .Select(c => (Owner: kv.Key, c.Path, Winner: c.WinnerIfLost!))).OrderBy(x => x.Winner, StringComparer.OrdinalIgnoreCase).ToList();
        if (overrides.Count == 0) sb.AppendLine("- None.");
        foreach (var g in overrides.GroupBy(o => (o.Winner, o.Owner)).OrderBy(g => g.Key.Winner, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Key.Owner, StringComparer.OrdinalIgnoreCase))
            sb.AppendLine(g.Count() == 1
                ? $"- {g.Key.Winner} replaces {g.Key.Owner}'s {g.First().Path}"
                : $"- {g.Key.Winner} replaces {g.Count()} of {g.Key.Owner}'s settings files ({string.Join(", ", g.Take(3).Select(x => Path.GetFileName(x.Path)))}{(g.Count() > 3 ? ", ..." : "")})");

        // the game's own INIs: values the game ignores, a stale SkyrimCustom.ini, mod settings that replace game settings
        sb.AppendLine().AppendLine("## Game INIs");
        var gameIni = GameInis.Read(ctx);
        sb.AppendLine($"{gameIni.Settings.Count} settings from {gameIni.Files.Count} files (concord report gameini for all of them).");
        if (gameIni.Findings.Count == 0) sb.AppendLine("- Nothing to look at.");
        foreach (var f in gameIni.Findings.Take(25)) sb.AppendLine("- " + (f.Length > 260 ? f[..260] + "…" : f));
        if (gameIni.Findings.Count > 25) sb.AppendLine($"- ... {gameIni.Findings.Count - 25} more");

        sb.AppendLine().AppendLine("## Likely competitors for exclusive jobs");
        sb.AppendLine("Only one mod should do each of these. The scan reads names, menus and scripts - the maps confirm or clear each candidate.");
        var scan = Json.Read<List<JobScanResult>>(Path.Combine(st, "jobs-scan.json")) ?? [];
        foreach (var s in scan.Where(s => s.Exclusive).Select(s => (s, c: s.Real().ToList())).Where(x => x.c.Count >= 2)
                     .OrderByDescending(x => x.c.Count))
            sb.AppendLine($"- {s.s.Name} ({s.s.Job}): {string.Join(", ", s.c.Take(5).Select(c => $"{c.Mod} {c.Score:0}"))}{(s.c.Count > 5 ? $", +{s.c.Count - 5} more" : "")}");

        sb.AppendLine().AppendLine("## Key bindings");
        var hk = Path.Combine(st, "hotkeys.md");
        if (File.Exists(hk)) sb.AppendLine("- " + File.ReadLines(hk).First().TrimStart('#', ' ') + " - details: state\\hotkeys.md");
        else sb.AppendLine("- Not read yet (concord sheet, then concord hotkeys).");

        sb.AppendLine().AppendLine("## For information: events no installed mod listens to");
        var orphans = health.GetValueOrDefault("orphan_events") ?? [];
        sb.AppendLine($"- {orphans.Count} mod event(s) are sent with no installed listener. Not a problem: a mod announces them for " +
                      "other mods to hook, and none installed here does (state\\health.json lists them; bridges may use them).");
        return sb.ToString();
    }
}
