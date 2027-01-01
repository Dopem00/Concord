namespace Concord.Core.Map;

/// <summary>Objective numbers per mod for ranking (stage S4). Claude weighs them; it does not have to guess them.
///   stability    scripts that cannot run (broken / partial), dialogue or stage fragments missing, animation lists without
///                behaviour files, config files another mod overrides
///   age          median file date in the mod (roughly how old its files are); MO2's version string
///   load         winning scripts, timers (polling), sub-second timers, scripts that roll random numbers
///   hooks        how many other mods use it (masters, scripts, events)
///   skyrimnet    its own AI content, and the SkyrimNet mods that hook into it (existing bridges)
///   loot         LOOT's masterlist on its plugins: errors / warnings, missing requirements, incompatibilities installed,
///                dirty edits of this exact version (ITM, deleted references, deleted navmeshes)
///   hccheck      houseCARL's check on its plugins: dangling references, missing masters, unreadable records (errors);
///                script properties nothing binds or fills (unbound - flags to verify)
///   nexus        the Nexus page's last update, the verdict on the installed file (current / outdated / removed / gone; not-asked: offline, not looked up yet),
///                its Nexus requirements nothing here satisfies</summary>
public sealed record ModFacts(
    string Mod, string? Version, string? MedianFileDate,
    int BrokenScripts, int PartialScripts, int MissingFragments, int AnimationProblems, int OverriddenConfigs,
    int Scripts, int Timers, int FastTimers, int RandomScripts,
    int UsedByMods, List<string> UsedBy,
    int SkyrimNetActions, int SkyrimNetPrompts, int SkyrimNetRegistrations, List<string> SkyrimNetBridges,
    int McmOptions, int ConfigKeys,
    int LootErrors = 0, int LootWarnings = 0, int DirtyRecords = 0, int DeletedNavmeshes = 0, List<string>? Loot = null,
    string? NexusUpdated = null, string? NexusVerdict = null, int NexusMissing = 0, List<string>? Nexus = null,
    int DllsFailing = 0, List<string>? Dlls = null, int PapyrusErrorGroups = 0, int PapyrusErrors = 0, List<string>? Papyrus = null,
    int CrashSignatures = 0, List<string>? Crashes = null,
    int HcErrors = 0, int HcUnbound = 0, List<string>? HcCheck = null);

public static class Facts
{
    public static ModFacts For(MapContext ctx, string mod)
    {
        var rec = ctx.Inventory.ModsByName[mod];
        var cat = ctx.Catalogs.GetValueOrDefault(mod);
        var plugins = ctx.PluginsOf(mod).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(ctx.Profile.Instance.ModsDir, mod);
        // the MEDIAN file date: the newest date only says when someone last touched one file (an install, a patch, our
        // own edits); the median says how old the mod's files mostly are. The inventory takes it; an inventory from
        // before that is read here
        var newest = rec.MedianFileDate;
        if (newest == null && Directory.Exists(dir))
        {
            var dates = new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(f => !f.Name.Equals("meta.ini", StringComparison.OrdinalIgnoreCase))
                .Select(f => f.LastWriteTime).Order().ToList();
            if (dates.Count > 0) newest = dates[dates.Count / 2].ToString("yyyy-MM-dd");
        }
        var signals = Dossier.Signals(ctx, mod);
        var fast = signals.Sum(s => s.Timers.Count(t =>
        {
            var open = t.IndexOf('(');
            return open > 0 && double.TryParse(t[(open + 1)..^1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 && v < 1 && !t.Contains("GameTime");
        }));
        var usedBy = ctx.Edges.Where(e => e.To.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(e => e.From)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var loot = ctx.LootFor(mod).ToList();
        var lootPlugins = (ctx.Loot?.Plugins ?? []).Where(p => p.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).ToList();
        var dlls = ctx.DllsFor(mod).Where(d => d.Verdict is "refused" or "unknown" ||
                                               d.Log != null && !d.Log.StartsWith("loaded correctly") && d.Verdict != "helper")
            .Select(d => $"{d.File}: {d.Why}{(d.Log != null ? $" (SKSE: {d.Log})" : "")}").ToList();
        var pap = ctx.PapyrusFor(mod).Where(g => g.Counts).ToList();
        var crashes = ctx.CrashesFor(mod).ToList();
        var hcRows = ctx.HcCheckFor(mod).ToList();
        var hc = Verify.HcCheck.Counts(hcRows);
        var nx = ctx.NexusFor(mod);
        var nxMissing = nx?.Requirements.Where(q => q.InstalledAs == null && q.Kind is "required" or "offsite").ToList() ?? [];
        var nxLines = new List<string>();
        if (nx != null)
        {
            if (nx.Verdict is "outdated" or "removed" or "gone")
                nxLines.Add($"installed file {nx.Verdict}{(nx.Newest != null ? $", newest {nx.Newest}" : "")}");
            if (nx.FileIdMismatch != null && !nx.UpdatedByHand) nxLines.Add(nx.FileIdMismatch);
            if (nx.Status is { } st && st != "published") nxLines.Add($"page status {st}");
            nxLines.AddRange(nxMissing.Select(q => $"needs {q.Name}{(q.External ? " (off-site)" : $" [{q.ModId}]")} - not installed"));
        }
        bool IsSn(string m) => ctx.Catalogs.TryGetValue(m, out var c) &&
                               c.SkyrimNet.Actions.Count + c.SkyrimNet.Prompts.Count + c.SkyrimNet.RuntimeRegistrations.Count > 0;
        return new ModFacts(mod, rec.Version, newest,
            ctx.Unlinked.Count(u => u.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase) && u.Verdict is "broken" or "broken-if-used"),
            ctx.Unlinked.Count(u => u.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase) && u.Verdict == "partial"),
            ctx.MissingFragments.Where(m => m.Unused == null && plugins.Contains(m.Plugin)).Sum(m => m.Records.Count),
            cat?.Animations.Count(a => a.BehaviorFilePresent == false) ?? 0,
            cat?.Configs.Count(c => !c.Wins) ?? 0,
            (ctx.FilesByMod.GetValueOrDefault(mod) ?? []).Count(f => f.Wins && ModProfiler.Category(f.Rel) == "script"),
            signals.Sum(s => s.Timers.Count), fast, signals.Count(s => s.RandomCalls > 0),
            usedBy.Count, usedBy.Take(30).ToList(),
            cat?.SkyrimNet.Actions.Count ?? 0, cat?.SkyrimNet.Prompts.Count(p => !p.PromptPath.StartsWith("characters/")) ?? 0,
            cat?.SkyrimNet.RuntimeRegistrations.Count ?? 0,
            usedBy.Where(IsSn).ToList(),
            cat?.McmMenus.Sum(m => m.Options.Count) ?? 0,
            cat?.Configs.Where(c => c.Wins).Sum(c => c.KeyCount) ?? 0,
            LootErrors: loot.Count(x => x.Finding.Kind is "error" or "requirement" or "incompatible"),
            LootWarnings: loot.Count(x => x.Finding.Kind is "warn" or "dirty"),
            DirtyRecords: lootPlugins.Sum(p => p.Itm + p.Udr), DeletedNavmeshes: lootPlugins.Sum(p => p.Nav),
            Loot: loot.Where(x => x.Finding.Kind != "say").Select(x => $"{x.Plugin}: {x.Finding.Kind}: {x.Finding.Text}").ToList(),
            NexusUpdated: nx?.UpdatedAt is { Length: >= 10 } u ? u[..10] : null, NexusVerdict: nx?.Verdict,
            NexusMissing: nxMissing.Count, Nexus: nxLines, DllsFailing: dlls.Count, Dlls: dlls,
            PapyrusErrorGroups: pap.Count, PapyrusErrors: pap.Sum(g => g.Count),
            Papyrus: pap.Take(5).Select(g => $"{g.Count}x {g.Kind} in {g.Script}: {g.Template}").ToList(),
            CrashSignatures: crashes.Count,
            Crashes: crashes.Select(g => $"{g.Files.Count}x {g.Location}{(g.Verdict != null ? $" ({g.Verdict}{(g.Reopened ? ", reopened" : "")})" : "")}").ToList(),
            HcErrors: hc.Errors, HcUnbound: hc.Unbound, HcCheck: hcRows.SelectMany(r => r.Groups.Take(3).Select(g => $"{r.Plugin}: {g}")).Take(6).ToList());
    }

    public static string Line(ModFacts f) =>
        $"facts: files dated ~{f.MedianFileDate ?? "?"} (median); stability {f.BrokenScripts} broken / {f.PartialScripts} partial scripts, " +
        $"{f.MissingFragments} lines/stages missing their script, {f.AnimationProblems} animation problems; " +
        $"load {f.Scripts} scripts, {f.Timers} timers ({f.FastTimers} under 1 s), {f.RandomScripts} scripts with random rolls; " +
        $"used by {f.UsedByMods} mods; SkyrimNet: {f.SkyrimNetActions} actions, {f.SkyrimNetPrompts} prompts, " +
        $"{f.SkyrimNetRegistrations} runtime registrations{(f.SkyrimNetBridges.Count > 0 ? ", hooked by " + string.Join(", ", f.SkyrimNetBridges) : "")}" +
        (f.LootErrors + f.LootWarnings > 0
            ? $"; LOOT: {f.LootErrors} error(s), {f.LootWarnings} warning(s){(f.DirtyRecords + f.DeletedNavmeshes > 0 ? $", {f.DirtyRecords} dirty records, {f.DeletedNavmeshes} deleted navmeshes" : "")}"
            : "") +
        (f.NexusVerdict == "not-asked" ? "; Nexus: page not looked up yet (offline)" : f.NexusVerdict == "not-answered" ? "; Nexus: page not looked up yet (Nexus answered with an error)" : f.NexusVerdict != null
            ? $"; Nexus: page updated {f.NexusUpdated ?? "?"}, installed file {f.NexusVerdict}{(f.NexusMissing > 0 ? $", {f.NexusMissing} requirement(s) not installed" : "")}"
            : "") +
        (f.DllsFailing > 0 ? $"; SKSE: {f.DllsFailing} plugin(s) will not load or did not ({string.Join("; ", f.Dlls ?? [])})" : "") +
        (f.PapyrusErrorGroups > 0 ? $"; Papyrus log: {f.PapyrusErrors} errors in {f.PapyrusErrorGroups} group(s)" : "") +
        (f.HcErrors + f.HcUnbound > 0 ? $"; houseCARL check: {f.HcErrors} error(s), {f.HcUnbound} unbound script properties" : "") +
        (f.CrashSignatures > 0 ? $"; crashes: {f.CrashSignatures} signature(s) put on it ({string.Join("; ", f.Crashes ?? [])})" : "");
}
