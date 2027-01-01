using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Concord.Core.Deps;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>How bad one health fix's problem is; the plan lists the worst first.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HealthSeverity>))]
public enum HealthSeverity { Critical, Warning, Advisory, Info }

/// <summary>What doing the fix touches. ReadOnly: Concord reads and prints (or rewrites its own report). SafeCopy: Concord
/// copies files into its own workspace and nothing else. PreviewRequired: a write (a new mod folder, a profile change, a
/// cleaned save copy) that Concord makes only after its preview and the user's own apply command. ExternalTool: a file to
/// get or a tool to run outside Concord (a Nexus download, ESLifier).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HealthTier>))]
public enum HealthTier { ReadOnly, SafeCopy, PreviewRequired, ExternalTool }

/// <summary>One fix of the health fix plan (ROADMAP 4.2). Id: stable ("logs-keep", "fixit-links", "darkface-plan", ...).
/// Command: the exact Concord command of the step Concord can take now (for a write: its preview), or null for an outside
/// step. Runs: the same as argument lists, what 'health fix' runs (never a write). ApplyCommand: the write the user runs
/// after reading the preview (null: no write). AutoRun: safe to run without a write confirmation (ReadOnly, SafeCopy).</summary>
public sealed record HealthAction
{
    public string Id { get; init; } = "";
    public HealthSeverity Severity { get; init; }
    public string Title { get; init; } = "";
    public string Why { get; init; } = "";
    public string Source { get; init; } = "";
    public HealthTier Tier { get; init; }
    public bool AutoRun => Tier is HealthTier.ReadOnly or HealthTier.SafeCopy;
    public string? Command { get; init; }
    public List<string[]> Runs { get; init; } = [];
    public string? ApplyCommand { get; init; }
    public string Undo { get; init; } = "";
    public string? Url { get; init; }
    public List<string> Steps { get; init; } = [];
    /// <summary>The note it was read from is older than the plan's stale limit: run its check again first.</summary>
    public bool Stale { get; init; }
    public string? Checked { get; init; }
}

/// <summary>One check the plan reads: fresh | stale | never | damaged, its note, when it was written, the command that
/// (re)makes it, and a plain sentence.</summary>
public sealed record HealthSource(string Name, string State, string File, string? Checked, string Command, string Say);

/// <summary>state\health-plan.json: the health fix plan.</summary>
public sealed class HealthActionPlan
{
    public string Taken { get; set; } = "";
    public string Summary { get; set; } = "";
    /// <summary>As FixItReport.Rules.</summary>
    public int Rules { get; set; }
    public int Critical { get; set; }
    public int Warnings { get; set; }
    public int Advisory { get; set; }
    public int Info { get; set; }
    /// <summary>Actions Concord can take now without a write (a preview, a read, a copy into the workspace).</summary>
    public int CanPreview { get; set; }
    /// <summary>Actions that need a download or a tool outside Concord.</summary>
    public int External { get; set; }
    public List<HealthAction> Actions { get; set; } = [];
    public List<HealthSource> Sources { get; set; } = [];
}

/// <summary>What 'health fix' did: ran (the safe step ran; Exit its exit code) | dry-run | steps (nothing Concord can run:
/// an outside step) | refused (a write asked for, or a step that would write) | unknown (no such id).</summary>
public sealed record HealthFixResult(string Id, string Outcome, int Exit, string Say, List<string> Steps, List<string> Ran, string? ApplyCommand);

/// <summary>Inputs the command line knows and the notes do not: the stale limit, the My Games folder (for log copies not
/// made yet), the ITM copies checked against the profile now (else state\itm-check.md is read),
/// and the dark faces a copy can fix (DarkFace.Fixable; else the split faces of the notes are counted).</summary>
public sealed record HealthFixOptions(TimeSpan? StaleAfter = null, string? MyGames = null, IReadOnlyList<ItmClean.Status>? Itm = null,
    int? FixableFaces = null);

/// <summary>The health fix plan (0.2.1, ROADMAP 4.2 "Health check in plain words, with the fixes it can do"): every note
/// Concord's checks wrote (crashes, SKSE plugins, saves, the plugin check and broken-link plan, the logging check and log
/// copies, dark faces, ITM cleaned copies, ESLifier slots, the Navmesh Doctor's z band and NVPP findings) turned into one list of fixes, worst first, each with the exact
/// command, how safe it is and how to undo it. It runs no long check: a check never run or run long ago is named with its
/// command. 'health fix' runs only reads, previews and copies into the workspace; every write stays Concord's own
/// preview-then-apply, run by the user.</summary>
public static partial class HealthFixes
{
    public static readonly TimeSpan DefaultStale = TimeSpan.FromDays(7);

    public static string FileFor(Work.Workspace ws) => Path.Combine(ws.StateDir, "health-plan.json");

    [GeneratedRegex(@"^## (?<p>.+?) - (?<s>.+)$")]
    private static partial Regex ItmHeading();

    public static HealthActionPlan Build(Work.Workspace ws, DateTime now, HealthFixOptions? options = null)
    {
        var opt = options ?? new HealthFixOptions();
        var staleAfter = opt.StaleAfter ?? DefaultStale;
        var st = ws.StateDir;
        var sources = new List<HealthSource>();
        var actions = new List<HealthAction>();

        // one note: read it, or say it was never written / is damaged; stale past the limit
        (T? Value, HealthSource Src) Note<T>(string name, string file, string command) where T : class
        {
            if (!File.Exists(file)) return (null, new(name, "never", file, null, command, $"Not checked yet: {command}"));
            var when = File.GetLastWriteTime(file);
            var at = when.ToString("yyyy-MM-dd HH:mm");
            try
            {
                var v = Json.Read<T>(file);
                if (v == null) return (null, new(name, "damaged", file, at, command, $"Its note is empty: run {command} again"));
                return now - when > staleAfter
                    ? (v, new(name, "stale", file, at, command, $"Checked {at}, {(int)(now - when).TotalDays} days ago: run {command} again for today's answer"))
                    : (v, new(name, "fresh", file, at, command, $"Checked {at}"));
            }
            catch (Exception e) when (e is InvalidDataException or IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
            {
                return (null, new(name, "damaged", file, at, command, $"Its note could not be read: run {command} again"));
            }
        }

        var (crashes, crashSrc) = Note<CrashReport>("crashes", Path.Combine(st, "crashes.json"), "concord crashes");
        var (dlls, dllSrc) = Note<Deps.SkseDllReport>("skse-dlls", Deps.SkseDlls.FileFor(ws), "concord dlls");
        if (dllSrc.State == "fresh" && dlls is { OldJudged: > 0 })
            dllSrc = dllSrc with { State = "stale", Say = "An older Concord checked them by the wrong rules for your game: run concord dlls again" };
        var (saveList, saveSrc) = Note<SaveListFile>("saves", Path.Combine(st, "saves", "list.json"), "concord saves");
        var (hc, hcSrc) = Note<HcCheckReport>("plugin-check", HcCheck.FileFor(ws), "concord hccheck");
        var (links, linkSrc) = Note<LinkFixPlan>("broken-links", LinkFix.PlanFile(ws), "concord fixit links");
        var (health, healthSrc) = Note<System.Text.Json.Nodes.JsonObject>("masters", Path.Combine(st, "health.json"), "concord deps");
        // an answer about another list than the one there is now
        if (healthSrc.State == "fresh" && MasterCheck.Read(ws) is { Old: true })
            healthSrc = healthSrc with { State = "stale", Say = $"Your list has changed since this check ({healthSrc.Checked}): run concord deps again" };
        var (logging, logSrc) = Note<LoggingReport>("logging", Path.Combine(st, "logging.json"), "concord logs check");
        var (slots, slotSrc) = Note<EslSlotsReport>("eslifier-slots", Path.Combine(st, "eslifier-slots.json"), "concord eslifier slots");
        var (eslCheck, eslCheckSrc) = Note<EslCheckReport>("eslifier-check", Path.Combine(st, "eslifier-check.json"), "concord eslifier check");
        sources.AddRange([crashSrc, dllSrc, saveSrc, hcSrc, linkSrc, healthSrc, logSrc, slotSrc]);
        // ESLifier's after-check matters only once ESLifier ran: never run is no gap
        if (eslCheckSrc.State != "never") sources.Add(eslCheckSrc);
        bool StaleOf(HealthSource s) => s.State == "stale";

        // ---- crashes, SKSE plugins, saves, broken links: the "Fix it" list, grouped into one fix per kind
        var save = NewestReSaver(st, saveList);
        var fix = FixIt.Build(dlls, crashes, _ => (null, null), now, save, links);
        var dllItems = fix.Items.Where(i => i.Kind is "skse" or "dll" || i.Kind == "known-fix" && i.Crashes == 0).ToList();
        if (dllItems.Count > 0)
            actions.Add(new HealthAction
            {
                Id = "skse-dlls", Severity = HealthSeverity.Critical, Source = "skse-dlls", Tier = HealthTier.ExternalTool,
                Title = $"Get the right file for {Count(dllItems.Count, "SKSE plugin or fix", "SKSE plugins or fixes")}",
                Why = "SKSE will not load a plugin built for another game version: whatever that mod does in game is silently missing. " + dllItems[0].Why,
                Url = dllItems.Select(i => i.Url).FirstOrDefault(u => u != null),
                Steps = dllItems.Select(i => i.Do + (i.Url != null ? $" Page: {i.Url}" : "")).ToList(),
                Undo = "Concord changes no file here: you install the file through MO2, and MO2 can take it out again.",
                Stale = StaleOf(dllSrc), Checked = dllSrc.Checked,
            });
        var crashItems = fix.Items.Where(i => i.Kind == "known-fix" && i.Crashes > 0).ToList();
        if (crashItems.Count > 0)
            actions.Add(new HealthAction
            {
                Id = "crash-fixes", Severity = HealthSeverity.Critical, Source = "crashes", Tier = HealthTier.ExternalTool,
                Title = $"Install the published fix for {Count(crashItems.Sum(i => i.Crashes), "crash", "crashes")}",
                Why = "Your crash logs match a crash that has a published fix you do not have yet. " + crashItems[0].Why,
                Url = crashItems.Select(i => i.Url).FirstOrDefault(u => u != null),
                Steps = crashItems.Select(i => i.Do + (i.Url != null ? $" Page: {i.Url}" : "")).ToList(),
                Undo = "Concord changes no file here: you install the fix through MO2, and MO2 can take it out again.",
                Stale = StaleOf(crashSrc), Checked = crashSrc.Checked,
            });
        var checkItems = fix.Items.Where(i => i.Kind == "check").ToList();
        if (checkItems.Count > 0)
            actions.Add(new HealthAction
            {
                Id = "fixit-check", Severity = HealthSeverity.Warning, Source = "crashes", Tier = HealthTier.ExternalTool,
                Title = $"Update {Count(checkItems.Count, "installed fix", "installed fixes")} the game crashed past",
                Why = "A fix you have is meant for a crash that came back after you installed it: an older file, or it is not loading. " + checkItems[0].Why,
                Url = checkItems.Select(i => i.Url).FirstOrDefault(u => u != null),
                Steps = checkItems.Select(i => i.Do).ToList(),
                Undo = "Concord changes no file here: MO2 keeps the update undoable.",
                Stale = StaleOf(crashSrc), Checked = crashSrc.Checked,
            });
        if (crashes != null && crashItems.Count == 0 && checkItems.Count == 0
            && crashes.Groups.Where(g => !g.OtherProfileOnly && g.OldGame == null).Count(g => g.Reopened || g.Counts && g.Verdict == null) is var open and > 0)
            actions.Add(new HealthAction
            {
                Id = "crashes-review", Severity = HealthSeverity.Advisory, Source = "crashes", Tier = HealthTier.ReadOnly,
                Title = $"Look at {Count(open, "crash", "crashes")} without a verdict",
                Why = "Concord grouped your crash logs; no published fix matches them, so the next step is reading what each one names.",
                Command = "concord crashes", Runs = [["crashes"]],
                Steps = ["concord crashes: the crash groups with the mods and plugins each one names",
                         "concord crashes verdict N fixed|harmless|open: your verdict, so the health check stops asking"],
                Undo = "Reading changes nothing; a verdict can be changed again any time.",
                Stale = StaleOf(crashSrc), Checked = crashSrc.Checked,
            });

        // saves: a cleaned COPY through ReSaver++ (the save itself is never changed)
        var newest = saveList?.Saves.FirstOrDefault();
        var willCrash = newest?.Verdict == "WILL CRASH";
        if (fix.Items.FirstOrDefault(i => i.Kind == "save") is { } s)
            actions.Add(new HealthAction
            {
                Id = "save-clean", Severity = willCrash ? HealthSeverity.Critical : HealthSeverity.Advisory, Source = "saves", Tier = HealthTier.PreviewRequired,
                Title = $"Make a cleaned copy of the save \"{s.Save}\"",
                Why = s.Why + (willCrash ? $" Concord's save check says it will not load: {newest!.VerdictLine}" : ""),
                ApplyCommand = s.Command,
                Steps = [$"Read the ReSaver++ report first: {Path.Combine(st, "saves", s.Save + ".md")}",
                         $"Then, if you want the copy: {s.Command}", "Load-test the copy in game; keep playing the original if anything is off."],
                Undo = "Nothing to undo: your save is never changed. The cleaned copy is a new file in the workspace's staging folder; delete it to drop it.",
                Stale = StaleOf(saveSrc), Checked = saveSrc.Checked,
            });
        else if (willCrash)
            actions.Add(new HealthAction
            {
                Id = "save-check", Severity = HealthSeverity.Critical, Source = "saves", Tier = HealthTier.ReadOnly,
                Title = $"Your newest save ({Path.GetFileNameWithoutExtension(newest!.File)}) will not load",
                Why = newest.VerdictLine ?? "Concord's save check found it past a limit the game cannot load.",
                Command = "concord saves", Runs = [["saves"]],
                Steps = ["concord saves: what grows in the save, and whether ReSaver++ can make a cleaned copy"],
                Undo = "Reading changes nothing.",
                Stale = StaleOf(saveSrc), Checked = saveSrc.Checked,
            });

        // broken links: one new patch plugin, after its preview
        if (fix.Items.FirstOrDefault(i => i.Kind == "links") is { } l)
            actions.Add(new HealthAction
            {
                Id = "fixit-links", Severity = HealthSeverity.Warning, Source = "broken-links", Tier = HealthTier.PreviewRequired,
                Title = "Fix broken links in one new patch plugin",
                Why = l.Why + " A broken link can crash the game when it is used, or leave an item, spell or NPC missing.",
                Command = "concord fixit links", Runs = [["fixit", "links"]], ApplyCommand = "concord fixit links --apply",
                Steps = ["concord fixit links: the preview (state\\linkfix.md), nothing written",
                         "concord fixit links --apply: writes exactly the previewed patch into a NEW mod folder (MO2 and the game closed)",
                         "Turn the new mod on in MO2."],
                Undo = "concord fixit changes lists the patches; concord fixit undo ID --apply moves the patch's mod folder into Concord's backups (nothing deleted).",
                Stale = StaleOf(linkSrc), Checked = linkSrc.Checked,
            });
        else if (links == null && hc != null && hc.Rows.Any(r => r.Open.TryGetValue("dangling", out var n) && n > 0))
            actions.Add(new HealthAction
            {
                Id = "fixit-links", Severity = HealthSeverity.Warning, Source = "plugin-check", Tier = HealthTier.PreviewRequired,
                Title = "Preview the fix for broken links",
                Why = $"The plugin check found {Count(hc.Rows.Sum(r => r.Open.GetValueOrDefault("dangling")), "broken link")}; the patch that fixes them has not been previewed yet (run concord fixit links first).",
                Command = "concord fixit links", Runs = [["fixit", "links"]], ApplyCommand = "concord fixit links --apply",
                Steps = ["concord fixit links: the preview, nothing written", "Read it, then concord fixit links --apply"],
                Undo = "concord fixit undo ID --apply moves the patch's mod folder out again.",
                Stale = StaleOf(hcSrc), Checked = hcSrc.Checked,
            });

        // missing masters: the master, or the plugin off through the undoable 'mo2 set' (a preview without --apply)
        var masterSteps = new List<(string Plugin, string Line)>();
        // the plugin check only knows the master's name; the dependency check's lines say when it is here and only switched off
        var known = MissingMaster.Last(ws.StateDir);
        foreach (var m in links?.MissingMasters ?? [])
        {
            var rest = m.Masters.Where(x => !known.Any(k => k.Plugin.Equals(m.Plugin, StringComparison.OrdinalIgnoreCase) && k.Master.Equals(x, StringComparison.OrdinalIgnoreCase))).ToList();
            if (rest.Count > 0) masterSteps.Add((m.Plugin, $"{m.Plugin} needs {string.Join(", ", rest)}: install it, or turn {m.Plugin} off ({m.Off} --apply)"));
        }
        var fromLinks = masterSteps.Count > 0;
        if (health?["missing_masters"] is System.Text.Json.Nodes.JsonArray mm)
            foreach (var line in mm.Select(x => x?.ToString()).OfType<string>().Where(x => !HealthCheck.OnlyATick(x)))
            {
                var hit = MissingMaster.Read(line);
                var p = hit?.Plugin ?? line.Split(':')[0];
                var get = hit is not { Here: true } ? "install the master" : hit.Mod != null ? "turn that mod on" : $"turn {hit.Master} on";
                if (hit != null || !masterSteps.Any(x => x.Plugin.Equals(p, StringComparison.OrdinalIgnoreCase)))
                    masterSteps.Add((p, $"{line}: {get}, or turn {p} off (concord mo2 set --plugin \"{p}\" --off --apply)"));
            }
        if (HealthCheck.OwnMissing(health) is { Count: > 0 } own)
            actions.Add(new HealthAction
            {
                Id = "game-files", Severity = HealthSeverity.Critical, Source = "masters", Tier = HealthTier.ExternalTool,
                Title = Count(own.Count, "of the game's own files is missing", "of the game's own files are missing"), Why = HealthCheck.OwnWords(own), Steps = [HealthCheck.OwnStep],
                Undo = "Nothing to undo in Concord.", Stale = StaleOf(healthSrc), Checked = healthSrc.Checked,
            });
        var masterPlugins = masterSteps.Select(x => x.Plugin).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (masterSteps.Count > 0)
            actions.Add(new HealthAction
            {
                Id = "fixit-masters", Severity = HealthSeverity.Critical, Source = fromLinks ? "broken-links" : "masters", Tier = HealthTier.PreviewRequired,
                Title = $"{Count(masterPlugins.Count, "plugin needs a master", "plugins need masters")} that your list does not load",
                Why = "The game does not start while an active plugin's master is missing.",
                Command = $"concord mo2 set --plugin \"{masterSteps[0].Plugin}\" --off",
                Runs = masterPlugins.Select(x => new[] { "mo2", "set", "--plugin", x, "--off" }).ToList(),
                ApplyCommand = $"concord mo2 set --plugin \"{masterSteps[0].Plugin}\" --off --apply",
                Steps = masterSteps.Select(x => x.Line).ToList(),
                Undo = "Turning a plugin off is an MO2 change of its own: concord mo2 undo ID --apply puts it back (the apply prints the id).",
                Stale = StaleOf(healthSrc) || fromLinks && StaleOf(linkSrc),
                Checked = (fromLinks ? linkSrc : healthSrc).Checked,
            });

        // ---- logging and log copies
        if (logging != null)
        {
            foreach (var f in logging.Findings.Where(f => f.Level != "ok"))
            {
                var id = f.Id.StartsWith("crash-logger", StringComparison.Ordinal) ? "logs-crash-logger"
                    : f.Fix is "papyrus-off" or "papyrus-on" ? "logs-papyrus" : "logs-" + f.Id;
                var sev = f.Level == "needs" ? HealthSeverity.Warning : HealthSeverity.Advisory;
                var a = f.Fix != null
                    ? new HealthAction
                    {
                        Id = id, Severity = sev, Source = "logging", Tier = HealthTier.ReadOnly, Title = f.Title, Why = f.Say,
                        Command = $"concord logs fix {f.Fix}", Runs = [["logs", "fix", f.Fix]],
                        Steps = [$"concord logs fix {f.Fix}: the {Path.GetFileName(logging.IniFile ?? "Skyrim.ini")} the game reads and the exact lines to set", "Set them yourself (Concord does not edit your INI files)."],
                        Undo = "Concord changes nothing; set the lines back to undo your edit.", Url = f.Link,
                    }
                    : f.Do != null && (f.Link != null || f.Do.StartsWith("Install", StringComparison.OrdinalIgnoreCase) || f.Do.StartsWith("Get", StringComparison.OrdinalIgnoreCase))
                    ? new HealthAction
                    {
                        Id = id, Severity = sev, Source = "logging", Tier = HealthTier.ExternalTool, Title = f.Title, Why = f.Say,
                        Url = f.Link, Steps = [f.Do + (f.Link != null ? $" Page: {f.Link}" : ""), "Then: concord logs check"],
                        Undo = "Concord changes no file here: MO2 can untick or remove what you install.",
                    }
                    : new HealthAction
                    {
                        Id = id, Severity = sev, Source = "logging", Tier = HealthTier.ReadOnly, Title = f.Title, Why = f.Say,
                        Command = "concord logs check", Runs = [["logs", "check"]], Steps = [f.Do ?? "concord logs check: what the logging check found"],
                        Undo = "Reading changes nothing.", Url = f.Link,
                    };
                actions.Add(a with { Stale = StaleOf(logSrc), Checked = logSrc.Checked });
            }
        }
        var myGames = opt.MyGames ?? (logging?.MyGames is { Length: > 0 } mg ? mg : null);
        if (myGames != null)
        {
            var skseLog = GameLogs.SkseLog(myGames);
            if (skseLog != null)
            {
                var id = File.GetLastWriteTime(skseLog).ToString("yyyy-MM-dd_HH-mm-ss");
                List<KeptSession> kept;
                try { kept = LogCopies.Sessions(ws.Root); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { kept = []; }
                if (!kept.Any(k => k.Id == id))
                    actions.Add(new HealthAction
                    {
                        Id = "logs-keep", Severity = HealthSeverity.Info, Source = "log-copies", Tier = HealthTier.SafeCopy,
                        Title = "Keep a copy of the last game session's logs",
                        Why = $"The game session of {File.GetLastWriteTime(skseLog):yyyy-MM-dd HH:mm} is not copied yet: the game overwrites its logs on the next start, and a crash's evidence goes with them.",
                        Command = "concord logs keep", Runs = [opt.MyGames != null ? new[] { "logs", "keep", "--my-games", opt.MyGames } : new[] { "logs", "keep" }],
                        Steps = ["concord logs keep: copies the crash, SKSE and Papyrus logs into the workspace's logs folder"],
                        Undo = "Only copies inside Concord's workspace; the game's own logs are not touched. Delete the copy's folder under logs\\ to drop it.",
                    });
            }
        }

        // ---- dark faces: hccheck's face rows (darkface status works each out against the list now)
        var faceSrc = FaceSource(ws, now, staleAfter, hc, out var faces);
        sources.Add(faceSrc);
        if (faceSrc.State != "never" && opt.FixableFaces is { } fixable) faces = fixable;
        if (faces > 0)
            actions.Add(new HealthAction
            {
                Id = "darkface-plan", Severity = HealthSeverity.Advisory, Source = "dark-faces", Tier = HealthTier.PreviewRequired,
                Title = $"{Count(faces, "character")} may have a dark or wrong-coloured face",
                Why = "The head and the skin colour of a face come from two mods. With a hair mod that is often meant, and the face is fine. If a face is dark in the game, Concord copies a matching pair into a new mod of its own; your mods stay as they are.",
                Command = "concord darkface plan", Runs = [["darkface", "plan"]], ApplyCommand = "concord darkface apply",
                Steps = ["concord darkface status: which NPC, which mod wins each face file",
                         "concord darkface plan: the preview of the override mod (state\\darkface\\plan.md), nothing written",
                         "concord darkface apply: writes exactly the previewed plan; then enable the override mod in MO2"],
                Undo = "concord darkface undo takes the last apply back from its journal (files it replaced come back from its backup).",
                Stale = faceSrc.State == "stale", Checked = faceSrc.Checked,
            });

        // ---- ITM cleaned copies that no longer match their original
        var (itm, itmSrc) = opt.Itm != null
            ? (opt.Itm.Where(x => !x.Ok).Select(x => (x.Plugin, x.State)).ToList(), new HealthSource("itm", "fresh", "", now.ToString("yyyy-MM-dd HH:mm"), "concord itm status", "Checked now"))
            : ReadItm(Path.Combine(st, "itm-check.md"), now, staleAfter);
        sources.Add(itmSrc);
        if (itm.Count > 0)
            actions.Add(new HealthAction
            {
                Id = "itm-stale", Severity = HealthSeverity.Warning, Source = "itm", Tier = HealthTier.PreviewRequired,
                Title = $"{Count(itm.Count, "ITM-cleaned copy needs", "ITM-cleaned copies need")} a look",
                Why = "A cleaned copy made from an older original hides the mod's update (or another copy wins over it): " +
                      string.Join("; ", itm.Take(3).Select(x => $"{x.Plugin} ({x.State})")) + (itm.Count > 3 ? "; ..." : "") + ".",
                Command = "concord itm check", Runs = [["itm", "check"]], ApplyCommand = $"concord itm apply \"{itm[0].Plugin}\"",
                Steps = itm.Select(x => $"{x.Plugin} ({x.State}): concord itm plan \"{x.Plugin}\" (preview), then concord itm apply \"{x.Plugin}\" - or concord itm undo \"{x.Plugin}\"").ToList(),
                Undo = "concord itm undo PLUGIN moves the cleaned copy's folder into Concord's backups; the original plugin was never touched.",
                Stale = itmSrc.State == "stale", Checked = itmSrc.Checked,
            });

        // ---- ESLifier: plugin slot pressure, and its output after a run
        if (slots != null && slots.Pressure is "over" or "tight")
            actions.Add(new HealthAction
            {
                Id = "eslifier-slots", Severity = slots.Pressure == "over" ? HealthSeverity.Critical : HealthSeverity.Advisory, Source = "eslifier-slots",
                Tier = HealthTier.ExternalTool,
                Title = slots.Pressure == "over" ? "Too many plugins: free slots with ESLifier" : "Plugin slots are getting tight",
                Why = EslSlots.Summary(slots).TrimEnd('.') + ". ESLifier makes plugins light (flag only, or renumbered) so they stop taking a full slot." +
                      (slots.LightLimit == 0 ? " On Skyrim VR that works only with the mod Skyrim VR ESL Support, so install that first." : ""),
                Url = EslifierFinder.Page,
                Steps = ["concord eslifier slots: the picks (state\\eslifier-slots.md)",
                         "concord eslifier open --launch: starts ESLifier (by MaskPlague) with Concord's checklist",
                         "In ESLifier: flag or compact the listed plugins, install its output as a mod at the bottom of MO2's list",
                         "concord eslifier check: every dependent patched, the output wins"],
                Undo = "ESLifier's output is a mod of its own: untick or remove it in MO2 and your original plugins load again (they are not changed).",
                Stale = StaleOf(slotSrc), Checked = slotSrc.Checked,
            });
        if (eslCheck != null && !eslCheck.Ok)
            actions.Add(new HealthAction
            {
                Id = "eslifier-check", Severity = HealthSeverity.Warning, Source = "eslifier-check", Tier = HealthTier.ReadOnly,
                Title = "ESLifier's output is incomplete",
                Why = string.Join("; ", eslCheck.Rows.Where(r => r.State is not ("ok" or "warn")).Take(3).Select(r => r.Line)) + ".",
                Command = "concord eslifier check", Runs = [["eslifier", "check"]],
                Steps = ["concord eslifier check: what is missing or loses", "Run ESLifier again for those plugins, then check again."],
                Undo = "Reading changes nothing.",
                Stale = StaleOf(eslCheckSrc), Checked = eslCheckSrc.Checked,
            });

        // ---- Navmesh Doctor: navmeshes outside the z band (PORTS.md P6) and broken preferred pathing (NVPP), from the last
        // 'navmesh check' (never run is no gap: the doctor is a deep check of its own)
        var (nav, navSrc) = ReadNavmesh(Navmesh.NavStore.Dir(st), now, staleAfter);
        if (navSrc != null) sources.Add(navSrc);
        if (nav is { } nv && (nv.ZBand.Count > 0 || nv.Nvpp.Count > 0))
        {
            var steps = new List<string> { "concord navmesh show: the navmesh score and the worst places in plain words" };
            var runs = new List<string[]> { new[] { "navmesh", "show" } };
            var why = new List<string>();
            if (nv.ZBand.Count > 0)
            {
                why.Add($"{Count(nv.ZBand.Count, "navmesh has", "navmeshes have")} vertices outside the z band -30,000 to +30,000 " +
                        $"({string.Join("; ", nv.ZBand.Take(3))}{(nv.ZBand.Count > 3 ? "; ..." : "")}): far below or above the world they cost the engine time, " +
                        "and a live one is usually a broken edit");
                steps.Add("concord navmesh list Z: every navmesh outside the band, with its plugin, lowest and highest z and how many vertices are out");
                steps.Add("Report only: the plugin that wins the navmesh fixes it (re-bake the cell, or move the vertices back in the Creation Kit); " +
                          "concord xfix z-range lists the placed objects outside the band too");
                runs.Add(["navmesh", "list", "Z"]);
            }
            if (nv.Nvpp.Count > 0)
            {
                why.Add($"the NAVI preferred pathing (long-distance travel routes) has {string.Join(", ", nv.Nvpp.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Value} {x.Key}"))}: " +
                        "NPCs travelling between holds may stop or walk into broken ground");
                steps.Add("concord navmesh list P: the dead hubs and broken routes");
                steps.Add("concord navmesh nvpp check --plugins \"C:\\...\\A.esm,C:\\...\\B.esp\": the NAVI record's own defects (NVER, NVMI, NVPP) in the plugins that carry it");
                steps.Add("concord navmesh nvpp patch --plugins \"C:\\...\\A.esm,C:\\...\\B.esp\" --out PATCH.esp --dry-run: the repair preview (dead hubs dropped, broken routes rerouted); without --dry-run it writes one new plugin");
                runs.Add(["navmesh", "list", "P"]);
            }
            actions.Add(new HealthAction
            {
                Id = "navmesh-doctor", Severity = nv.LiveZ > 0 || nv.Nvpp.Count > 0 ? HealthSeverity.Warning : HealthSeverity.Advisory,
                Source = "navmesh", Tier = HealthTier.ReadOnly,
                Title = nv.ZBand.Count > 0 && nv.Nvpp.Count > 0 ? "Navmeshes outside the z band and broken travel routes"
                    : nv.ZBand.Count > 0 ? $"{Count(nv.ZBand.Count, "navmesh", "navmeshes")} outside the z band" : "Broken long-distance travel routes (NVPP)",
                Why = string.Join(". ", why.Select(w => char.ToUpperInvariant(w[0]) + w[1..])) + ".",
                Command = "concord navmesh show", Runs = runs, Steps = steps,
                Undo = "Reading changes nothing. A NAVI patch from 'navmesh nvpp patch' is a new plugin of its own: untick or delete it to undo.",
                Stale = navSrc!.State == "stale", Checked = navSrc.Checked,
            });
        }

        // the plugin check's navmesh lists alone: nothing a patch of links repairs, so the step is to look
        if (hc != null && hc.Rows.Count(r => r.Open.GetValueOrDefault("navmesh") > 0) is > 0 and var lists && actions.All(a => a.Id != "navmesh-doctor"))
            actions.Add(new HealthAction
            {
                Id = "navmesh-lists", Severity = HealthSeverity.Advisory, Source = "plugin-check", Tier = HealthTier.ReadOnly,
                Title = $"{Count(lists, "plugin")} with broken links in the list of walking paths",
                Why = "The Creation Kit writes this list by itself and often leaves old entries in it. Concord changes nothing there. If people in the game stand still or walk strange ways, check the walking paths.",
                Command = "concord navmesh check", Runs = [["navmesh", "check"]],
                Steps = ["concord navmesh check: the walking paths that are really damaged, and the mods they are in"],
                Undo = "Reading changes nothing.",
                Stale = StaleOf(hcSrc), Checked = hcSrc.Checked,
            });

        // ---- an installed navmesh patch out of date (lane w021-navstamp): 'navmesh status' compared its sidecar's stamps with
        // today's (never run, or no patch with a sidecar, is no gap)
        var (navPatch, navPatchSrc) = Note<NavPatchNote>("navmesh-patch", Navmesh.NavStamp.StatusFile(st), "concord navmesh status");
        if (navPatchSrc.State != "never") sources.Add(navPatchSrc);
        if (navPatch is { OutOfDate: > 0 } np)
        {
            var stale = np.Patches.Where(p => p.OutOfDate > 0).ToList();
            actions.Add(new HealthAction
            {
                Id = "navmesh-patch-stale", Severity = HealthSeverity.Warning, Source = "navmesh", Tier = HealthTier.ExternalTool,
                Title = stale.Count == 1 ? $"Your navmesh patch is out of date for {Count(stale[0].OutOfDate, "cell")}"
                    : $"{Count(stale.Count, "navmesh patch", "navmesh patches")} out of date ({Count(np.OutOfDate, "cell")})",
                Why = string.Join(". ", np.Say.Where(s => s.Contains("out of date", StringComparison.Ordinal))
                          .Select(s => char.ToUpperInvariant(s[0]) + s[1..])) +
                      ". The patch renumbers triangles that doors and other mods point at, so it must be baked again from the list as it is now.",
                Command = "concord navmesh status", Runs = [["navmesh", "status"]],
                Steps = ["concord navmesh status: which cells changed since the bake, and which mod changed them",
                         "Bake those cells again with the navmesh generator (it reads state\\navmesh-cells.json), then install the new patch with its sidecar"],
                Undo = "Reading changes nothing. A new bake replaces the patch plugin; keep the old one to go back.",
                Stale = navPatchSrc.State == "stale", Checked = navPatchSrc.Checked,
            });
        }

        // ---- settings a later plugin has emptied, and the four smaller faults beside it (lane lostset024): one action per kind,
        // its first three named, the rest in the report
        var (lost, lostSrc) = Note<LostReport>("lost-settings", LostSettings.FileFor(st), "concord lost");
        if (lostSrc.State != "never") sources.Add(lostSrc);
        if (LostSettings.Load(st) == null) lost = null;
        foreach (var kind in lost == null ? [] : LostSettings.Kinds.Where(k => lost.Look.GetValueOrDefault(k) > 0))
        {
            var first = lost!.Rows.Where(x => x.Kind == kind && x.Look).Take(3).Select(x => $"{x.What} ({x.Mod})").ToList();
            actions.Add(new HealthAction
            {
                Id = "lost-" + kind, Severity = kind == LostSettings.Emptied ? HealthSeverity.Warning : HealthSeverity.Advisory,
                Source = "lost-settings", Tier = HealthTier.ReadOnly, Title = LostSettings.Counted(kind, lost.Look[kind]),
                Why = $"{LostSettings.About(kind)} The first: {string.Join("; ", first)}{(lost.Look[kind] > first.Count ? "; and more" : "")}.",
                Command = "concord lost", Runs = [["lost"]],
                Steps = ["concord lost: reads the plugins again and writes state\\lost.md with every one of them, what it does in the game and what to do", LostSettings.Advice(kind)],
                Undo = "Reading changes nothing.", Stale = lostSrc.State == "stale", Checked = lostSrc.Checked,
            });
        }

        return Finish(now, Dedupe(actions), sources);
    }

    /// <summary>What the health plan reads from state\navmesh\patch-status.json ('navmesh status').</summary>
    internal sealed record NavPatchNote(int OutOfDate, List<string> Say, List<NavPatchRow> Patches);
    internal sealed record NavPatchRow(string Plugin, int OutOfDate);

    /// <summary>What the health plan needs from the Navmesh Doctor's last scan (state\navmesh\findings.jsonl), new findings
    /// only (not the base game's): each Z.out_of_band navmesh as "FormKey (plugin) z min..max", how many of them are live
    /// (not sunk on purpose), and the NVPP findings by code.</summary>
    internal sealed record NavmeshNote(List<string> ZBand, int LiveZ, Dictionary<string, int> Nvpp);

    /// <summary>The doctor's findings, or (null, null) when 'navmesh check' never ran here.</summary>
    internal static (NavmeshNote? Note, HealthSource? Src) ReadNavmesh(string dir, DateTime now, TimeSpan staleAfter)
    {
        var file = Path.Combine(dir, "findings.jsonl");
        const string cmd = "concord navmesh check";
        if (!File.Exists(file)) return (null, null);
        var when = File.GetLastWriteTime(file);
        var at = when.ToString("yyyy-MM-dd HH:mm");
        var z = new List<(double Min, string Line)>();
        var live = 0;
        var nvpp = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            foreach (var line in File.ReadLines(file))
            {
                if (line.Length == 0) continue;
                using var doc = System.Text.Json.JsonDocument.Parse(line);
                var r = doc.RootElement;
                string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind != System.Text.Json.JsonValueKind.Null ? v.ToString() : null;
                double D(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDouble() : double.NaN;
                if (r.TryGetProperty("inherited", out var inh) && inh.ValueKind == System.Text.Json.JsonValueKind.True) continue;
                var code = S("code") ?? "";
                if (code == "Z.out_of_band")
                {
                    var retired = r.TryGetProperty("retired", out var rt) && rt.ValueKind == System.Text.Json.JsonValueKind.True;
                    if (!retired) live++;
                    z.Add((D("zmin"), $"{S("navm")} ({S("winner")}) z {D("zmin"):0} to {D("zmax"):0}, {S("out_of_band")} of {S("vertices")} vertices out{(retired ? ", sunk on purpose" : "")}"));
                }
                else if (code.StartsWith("P.", StringComparison.Ordinal))
                {
                    var key = code switch { "P.hub_dead" => "dead hubs", "P.path_broken" => "broken routes", "P.stale" => "out-of-date route sets", "P.unreadable" => "unreadable route sets", _ => code };
                    nvpp[key] = nvpp.GetValueOrDefault(key) + 1;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return (null, new("navmesh", "damaged", file, at, cmd, $"Its note could not be read: run {cmd} again"));
        }
        var note = new NavmeshNote(z.OrderBy(x => x.Min).Select(x => x.Line).ToList(), live, nvpp);
        return (note, now - when > staleAfter
            ? new("navmesh", "stale", file, at, cmd, $"Checked {at}, {(int)(now - when).TotalDays} days ago: run {cmd} again for today's answer")
            : new("navmesh", "fresh", file, at, cmd, $"Checked {at}"));
    }

    /// <summary>One fix per id: the worst severity, the steps of both (an overlap of two checks naming the same thing).</summary>
    public static List<HealthAction> Dedupe(IEnumerable<HealthAction> actions) =>
        actions.GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(a => a.Severity).First() with
            {
                Steps = g.OrderBy(a => a.Severity).SelectMany(a => a.Steps).Distinct().ToList(),
                Stale = g.Any(a => a.Stale),
            })
            .ToList();

    private static HealthActionPlan Finish(DateTime now, List<HealthAction> actions, List<HealthSource> sources)
    {
        var plan = new HealthActionPlan
        {
            Taken = now.ToString("s"), Rules = 1,
            // nothing else matters while the game does not start
            Actions = actions.OrderBy(a => a.Severity).ThenBy(a => a.Id is "fixit-masters" or "game-files" ? 0 : 1).ThenBy(a => a.Tier == HealthTier.ExternalTool ? 1 : 0).ThenBy(a => a.Id, StringComparer.Ordinal).ToList(),
            Sources = sources,
        };
        plan.Critical = plan.Actions.Count(a => a.Severity == HealthSeverity.Critical);
        plan.Warnings = plan.Actions.Count(a => a.Severity == HealthSeverity.Warning);
        plan.Advisory = plan.Actions.Count(a => a.Severity == HealthSeverity.Advisory);
        plan.Info = plan.Actions.Count(a => a.Severity == HealthSeverity.Info);
        plan.CanPreview = plan.Actions.Count(a => a.Tier != HealthTier.ExternalTool && a.Runs.Count > 0);
        plan.External = plan.Actions.Count(a => a.Tier == HealthTier.ExternalTool);
        plan.Summary = Headline(plan);
        return plan;
    }

    public static string Headline(HealthActionPlan p)
    {
        var notRun = p.Sources.Count(s => s.State is "never" or "damaged");
        var stale = p.Sources.Count(s => s.State == "stale");
        var tail = (notRun > 0 ? $" {Count(notRun, "check has", "checks have")} not run yet." : "") + (stale > 0 ? $" {Count(stale, "check is", "checks are")} old: run again for today's answer." : "");
        if (p.Actions.Count == 0) return (notRun > 0 ? "Health fix plan: Nothing found in what was checked." : "Health fix plan: Everything looks clean.") + tail;
        return $"Health fix plan: {Count(p.Actions.Count, "issue")} ({p.Critical} critical, {Count(p.Warnings, "warning")}) — " +
               $"{p.CanPreview} can preview right now, {p.External} need an external download." + tail;
    }

    /// <summary>The plan in plain words, worst first: each fix with its why, its command, its safety and its undo.</summary>
    public static string Render(HealthActionPlan p)
    {
        var sb = new StringBuilder("# Health fix plan\n\n").AppendLine(p.Summary).AppendLine();
        var n = 0;
        foreach (var a in p.Actions)
        {
            sb.AppendLine($"{++n}. [{Word(a.Severity)}] {a.Title}  (id: {a.Id})");
            sb.AppendLine($"   Why: {a.Why}{(a.Stale ? $" (from a check of {a.Checked}: run it again first)" : "")}");
            sb.AppendLine($"   Safety: {TierWords(a.Tier)}");
            if (a.Command != null) sb.AppendLine($"   Run now: concord health fix --id {a.Id}   ({a.Command})");
            if (a.ApplyCommand != null) sb.AppendLine($"   Write it (after reading the preview, yourself): {a.ApplyCommand}");
            foreach (var s in a.Steps.Take(8)) sb.AppendLine($"   - {s}");
            if (a.Steps.Count > 8) sb.AppendLine($"   - ... {a.Steps.Count - 8} more");
            if (a.Url != null) sb.AppendLine($"   Page: {a.Url}");
            sb.AppendLine($"   Undo: {a.Undo}");
        }
        var notes = p.Sources.Where(s => s.State != "fresh").ToList();
        if (notes.Count > 0)
        {
            sb.AppendLine().AppendLine("Checks to run first:");
            foreach (var s in notes) sb.AppendLine($"- {s.Name}: {s.Say}");
        }
        return sb.ToString();
    }

    public static string Word(HealthSeverity s) => s switch
    {
        HealthSeverity.Critical => "critical", HealthSeverity.Warning => "warning", HealthSeverity.Advisory => "advisory", _ => "info",
    };

    public static string TierWords(HealthTier t) => t switch
    {
        HealthTier.ReadOnly => "read-only: Concord reads and prints, nothing changes",
        HealthTier.SafeCopy => "safe copy: Concord copies into its own workspace, nothing of the game or MO2 changes",
        HealthTier.PreviewRequired => "preview first: 'health fix' makes the preview only; the write is yours to run after reading it",
        _ => "outside Concord: a file to download or a tool to run; Concord points, it installs nothing",
    };

    /// <summary>'health fix --id ID': the fix's steps (dry run, or an outside step), or its safe step run through
    /// <paramref name="run"/> (a Concord command line; never a write). wantsWrite: --apply / --yes on the command line:
    /// always refused with the exact commands, because a write runs only as Concord's own preview-then-apply.</summary>
    public static HealthFixResult Fix(HealthActionPlan plan, string id, bool dryRun, bool wantsWrite, Func<string[], int>? run)
    {
        var a = plan.Actions.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (a == null)
            return new(id, "unknown", 2, plan.Actions.Count == 0 ? $"No fix '{id}': the plan is empty." : $"No fix '{id}' in the plan. Its ids: {string.Join(", ", plan.Actions.Select(x => x.Id))}",
                [], [], null);
        var steps = a.Steps.ToList();
        if (wantsWrite)
            return new(a.Id, "refused", 2,
                "health fix never writes and never confirms a write for you. " + (a.ApplyCommand != null
                    ? $"Make the preview (concord health fix --id {a.Id}{(a.Command != null ? $", or {a.Command}" : "")}), read it, then run the write yourself: {a.ApplyCommand}"
                    : a.Tier == HealthTier.ExternalTool ? "This fix is outside Concord: follow its steps." : $"This fix has no write: concord health fix --id {a.Id}"),
                steps, [], a.ApplyCommand);
        if (a.Runs.FirstOrDefault(IsWrite) is { } bad)
            return new(a.Id, "refused", 2, $"refused: '{string.Join(" ", bad)}' would write - health fix runs only reads, previews and copies. Run it yourself after its preview.",
                steps, [], a.ApplyCommand);
        if (dryRun)
            return new(a.Id, "dry-run", 0, "Dry run: nothing ran. " + (a.Runs.Count > 0 ? $"Without --dry-run it runs: {string.Join("; ", a.Runs.Select(CommandLine))}" : "Its steps are yours to take."),
                steps, [], a.ApplyCommand);
        if (a.Tier == HealthTier.ExternalTool || a.Runs.Count == 0 || run == null)
            return new(a.Id, "steps", 0, a.Tier == HealthTier.ExternalTool
                ? "Outside Concord: Concord downloads and installs nothing. The steps:" : "Nothing for Concord to run here. The steps:", steps, [], a.ApplyCommand);
        var ran = new List<string>();
        var exit = 0;
        foreach (var r in a.Runs)
        {
            ran.Add(CommandLine(r));
            var code = run(r);
            if (code > exit) exit = code;
            if (code == 1) break;
        }
        var say = a.Tier == HealthTier.PreviewRequired
            ? $"Preview made: nothing changed. To write it, read the preview, then run yourself: {a.ApplyCommand ?? "(no write)"}"
            : a.Tier == HealthTier.SafeCopy ? "Done: copied into Concord's workspace; nothing of the game or MO2 changed." : "Done: read only, nothing changed.";
        return new(a.Id, "ran", exit, say, steps, ran, a.ApplyCommand);
    }

    /// <summary>A command line that writes (an apply, an undo, a yes to a cleaned save): never run by 'health fix'.</summary>
    public static bool IsWrite(string[] args) =>
        args.Any(x => x.Equals("--apply", StringComparison.OrdinalIgnoreCase) || x.Equals("--yes", StringComparison.OrdinalIgnoreCase) || x.Equals("--launch", StringComparison.OrdinalIgnoreCase))
        || args is [_, "apply" or "undo" or "verdict" or "clean", ..];

    public static string CommandLine(string[] args) => "concord " + string.Join(" ", args.Select(x => x.Contains(' ') ? $"\"{x}\"" : x));

    // ---- note readers

    /// <summary>The newest save ReSaver++ read (state\saves\list.json newest first, the first with a .resaver.json).</summary>
    private static (string File, string Written, ReSaverReport Report)? NewestReSaver(string stateDir, SaveListFile? list)
    {
        if (list == null) return null;
        foreach (var s in list.Saves)
        {
            var f = Path.Combine(stateDir, "saves", Path.GetFileNameWithoutExtension(s.File) + ".resaver.json");
            try
            {
                if (File.Exists(f) && Json.Read<ReSaverReport>(f) is { } r) return (s.File, s.Written, r);
            }
            catch (Exception e) when (e is InvalidDataException or IOException) { }
        }
        return null;
    }

    /// <summary>The faces of hccheck's rows the fix is made for: a head and a skin from two mods. An NPC with no face file at
    /// all is no case for it (nothing to copy; a list with SynthEBD has thousands). darkface status works each out now.</summary>
    private static HealthSource FaceSource(Work.Workspace ws, DateTime now, TimeSpan staleAfter, HcCheckReport? hc, out int faces)
    {
        faces = 0;
        (List<HcFinding> Rows, string Source, string Taken, bool Complete)? rows;
        try { rows = DarkFace.LoadRows(ws); }
        catch (Exception e) when (e is InvalidDataException or IOException or System.Text.Json.JsonException) { rows = null; }
        if (rows is not { } r)
            return new("dark-faces", "never", HcCheck.FileFor(ws), null, "concord hccheck",
                hc != null ? "The plugin check ran without its face check: concord hccheck (without --no-faces)" : "Not checked yet: concord hccheck");
        faces = r.Rows.Where(f => f.FormId != null && f.Class is "split_bake" or "stale_bake")
            .Select(f => f.FormId!).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var when = File.Exists(r.Source) ? File.GetLastWriteTime(r.Source) : now;
        var at = when.ToString("yyyy-MM-dd HH:mm");
        return now - when > staleAfter
            ? new("dark-faces", "stale", r.Source, at, "concord hccheck", $"Checked {at}: run concord hccheck again for today's faces")
            : new("dark-faces", "fresh", r.Source, at, "concord hccheck", $"Checked {at}");
    }

    /// <summary>state\itm-check.md (what 'concord itm status' wrote): the cleaned copies that are not ok.</summary>
    private static (List<(string Plugin, string State)>, HealthSource) ReadItm(string file, DateTime now, TimeSpan staleAfter)
    {
        if (!File.Exists(file)) return ([], new("itm", "never", file, null, "concord itm status", "No ITM-cleaned copies checked (only needed if you cleaned plugins with Concord): concord itm status"));
        var when = File.GetLastWriteTime(file);
        var at = when.ToString("yyyy-MM-dd HH:mm");
        List<(string, string)> bad;
        try
        {
            bad = File.ReadLines(file).Select(l => ItmHeading().Match(l)).Where(m => m.Success && m.Groups["s"].Value.Trim() != "ok")
                .Select(m => (m.Groups["p"].Value.Trim(), m.Groups["s"].Value.Trim())).ToList();
        }
        catch (IOException) { return ([], new("itm", "damaged", file, at, "concord itm status", "Its note could not be read: run concord itm status again")); }
        return (bad, now - when > staleAfter
            ? new("itm", "stale", file, at, "concord itm status", $"Checked {at}: run concord itm status again")
            : new("itm", "fresh", file, at, "concord itm status", $"Checked {at}"));
    }

    private static string Count(int n, string one, string? many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";
}
