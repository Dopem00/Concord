using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord fixit [list] | files | links | changes | undo ID: the write side's "Fix it" (ROADMAP 2.2 - 2.5). list: what to
/// install, the cleaned save copy and the broken-link patch as steps; links: the broken-link patch (preview, --apply
/// writes it through houseCARL into a new mod folder); changes / undo: the link patches written and their undo.</summary>
public static partial class Program
{
    private static int RunFixItCommand(Workspace ws, List<string> a, Dictionary<string, string> o) =>
        (a.Count > 0 ? a[0] : "list") switch
        {
            "list" => RunFixIt(ws, o),
            "files" => RunFixItFiles(ws, o, DateTime.Now),
            "links" => RunFixItLinks(ws, o),
            "changes" => RunFixItChanges(ws, o),
            "undo" => RunFixItUndo(ws, a, o),
            _ => Fail("usage: concord fixit [list] [--json] | files [--refresh] [--json] | links [--plugin \"A.esp;B.esp\"] [--repoint \"OLD=NEW;...\"] [--max N] [--apply] [--json] | changes [--json] | undo ID [--apply]"),
        };

    /// <summary>The newest save ReSaver++ read (state\saves\list.json, newest first, the first with a .resaver.json).</summary>
    private static (string File, string Written, ReSaverReport Report)? NewestReSaver(Workspace ws)
    {
        var dir = Path.Combine(ws.StateDir, "saves");
        var list = Path.Combine(dir, "list.json");
        if (!File.Exists(list) || Json.Read<SaveListFile>(list) is not { } l) return null;
        foreach (var s in l.Saves)
        {
            var f = Path.Combine(dir, Path.GetFileNameWithoutExtension(s.File) + ".resaver.json");
            if (File.Exists(f) && Json.Read<ReSaverReport>(f) is { } r) return (s.File, s.Written, r);
        }
        return null;
    }

    /// <summary>The broken-link plan the last 'fixit links' wrote, or null.</summary>
    private static LinkFixPlan? SavedLinkPlan(Workspace ws)
    {
        var f = LinkFix.PlanFile(ws);
        try { return File.Exists(f) ? Json.Read<LinkFixPlan>(f) : null; }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>The same for Fix it, which only wants to know what is broken: a plugin check that found no broken link and no
    /// missing master is an answer, although nobody made a plan from it.</summary>
    private static LinkFixPlan? LinkPlanOrClean(Workspace ws)
    {
        if (SavedLinkPlan(ws) is { } plan) return plan;
        var f = HcCheck.FileFor(ws);
        try
        {
            return File.Exists(f) && Json.Read<HcCheckReport>(f) is { } hc && hc.Rows.All(r => new[] { "dangling", "missing_master", "missing_masters" }.All(c => r.Open.GetValueOrDefault(c) == 0))
                // a plugin or a family nobody checked is no clean answer
                && !hc.Rows.Any(r => r.Open.ContainsKey(HcCheck.UnreadPlugin)) && !hc.Notes.Any(n => n.Contains("did not check"))
                ? new LinkFixPlan { Taken = hc.Taken } : null;
        }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>Talks to houseCARL for 'fixit links' (tests put their own here): read (formids -> records json), dryRun
    /// (patch name, ops -> refusal or null), apply (patch name, ops -> reply), check (plugin -> read-back line),
    /// rows (plugin -> the check's rows of it, counted by LinkFix.ReadBackLine; used instead of check), readFrom (formids, plugin ->
    /// the records as that plugin has them), look (formids -> short records json: is a link's target there now; read is used without it).</summary>
    internal sealed record LinkFixHouseCarl(Func<IReadOnlyList<string>, JsonNode?> Read, Func<string, JsonArray, string?> DryRun,
        Func<string, JsonArray, string> Apply, Func<string, string?> Check, IDisposable? Process, Func<string, List<HcFinding>>? Rows = null,
        Func<IReadOnlyList<string>, string, JsonNode?>? ReadFrom = null,
        Func<IReadOnlyList<string>, JsonNode?>? Look = null);

    internal static Func<LinkFixHouseCarl> LinkFixTools = () =>
    {
        var hc = HouseCarlClient.Start();
        JsonNode? Records(IReadOnlyList<string> ids, string? source)
        {
            var q = new JsonObject
            {
                ["formids"] = new JsonArray(ids.Select(x => (JsonNode)x).ToArray()),
                ["project"] = new JsonObject { ["form"] = "everything", ["depth"] = 6 },
                ["format"] = "json", ["max_chars"] = 2_000_000, ["limit"] = LinkFix.Batch,
            };
            if (source != null) q["source"] = source;
            return JsonNode.Parse(hc.CallTool("housecarl_records", q, TimeSpan.FromMinutes(10)));
        }
        return new LinkFixHouseCarl(
            ids => Records(ids, null),
            (patch, ops) =>
            {
                try
                {
                    var reply = hc.CallTool("housecarl_apply", new JsonObject { ["ops"] = ops, ["patch"] = patch, ["dry_run"] = true, ["format"] = "json" },
                        TimeSpan.FromMinutes(10));
                    return DryRunRefusal(reply);
                }
                catch (InvalidOperationException e) { return e.Message.Replace("houseCARL housecarl_apply failed: ", ""); }
            },
            (patch, ops) => hc.CallTool("housecarl_apply", new JsonObject { ["ops"] = ops, ["patch"] = patch, ["format"] = "json" }, TimeSpan.FromMinutes(20)),
            plugin => LinkFix.ReadBackLine(hc.CallTool("housecarl_check", new JsonObject
            {
                ["plugins"] = new JsonArray(plugin), ["findings"] = new JsonArray("dangling"), ["counts_only"] = true, ["format"] = "json",
            }, TimeSpan.FromMinutes(10))),
            hc,
            plugin =>
            {
                var file = Path.Combine(Path.GetTempPath(), $"concord-linkfix-{Guid.NewGuid():N}.jsonl");
                try
                {
                    hc.CallTool("housecarl_check", new JsonObject
                    {
                        ["plugins"] = new JsonArray(plugin), ["findings"] = new JsonArray("errors"), ["limit"] = 100_000, ["to_file"] = file,
                    }, TimeSpan.FromMinutes(10));
                    return HcCheck.Parse(File.ReadLines(file)).Findings;
                }
                catch (IOException e) { throw new InvalidOperationException("houseCARL's answer could not be read: " + e.Message); }
                finally { File.Delete(file); }
            },
            Records,
            ids => JsonNode.Parse(hc.CallTool("housecarl_records", new JsonObject
            {
                ["formids"] = new JsonArray(ids.Select(x => (JsonNode)x).ToArray()),
                ["project"] = new JsonObject { ["form"] = "summary" }, ["format"] = "json", ["max_chars"] = 200_000, ["limit"] = LinkFix.Batch,
            }, TimeSpan.FromMinutes(10))));
    };

    /// <summary>A dry run's reply that says it refused (a json "refused" / "error" member), or null when it was accepted.</summary>
    internal static string? DryRunRefusal(string reply)
    {
        try
        {
            if (JsonNode.Parse(reply) is JsonObject j)
            {
                if (j["refused"] is JsonNode r && r.GetValueKind() != System.Text.Json.JsonValueKind.False && r.GetValueKind() != System.Text.Json.JsonValueKind.Null)
                    return j["reason"]?.ToString() ?? j["message"]?.ToString() ?? r.ToJsonString();
                if (j["error"] is JsonNode e && e.GetValueKind() != System.Text.Json.JsonValueKind.Null) return e.ToString();
            }
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    /// <summary>concord fixit links [--plugin "A.esp;B.esp"] [--repoint "OLD=NEW;..."] [--max N] [--apply] [--json]: the
    /// broken-link patch. Without --apply a preview (state\linkfix.json + .md, houseCARL's dry run per record); with it,
    /// the same plan made again and checked equal to the preview, then written into a new mod folder (MO2 and the game
    /// closed), read back, in the ledger, with its undo id.</summary>
    private static int RunFixItLinks(Workspace ws, Dictionary<string, string> o)
    {
        var hcFile = HcCheck.FileFor(ws);
        var report = File.Exists(hcFile) ? Json.Read<HcCheckReport>(hcFile) : null;
        if (report == null) return Fail("the plugin check has not run yet: concord hccheck (it finds the broken links and missing masters this fixes)");
        var notes = new List<string>();
        var masters = HcCheck.MastersOf(ws.StateDir);
        var findings = LinkFix.Findings(Path.Combine(ws.CacheDir, "housecarl"), report, notes, masters);
        Dictionary<string, string> repoint;
        try { repoint = LinkFix.ParseRepoint(o.GetValueOrDefault("repoint")); }
        catch (InvalidOperationException e) { return Fail(e.Message); }
        var plugins = o.GetValueOrDefault("plugin")?.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var max = int.TryParse(o.GetValueOrDefault("max"), out var mx) && mx > 0 ? mx : 500;
        var modOf = report.Rows.Where(r => r.Mod != null).GroupBy(r => r.Plugin, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Mod!, StringComparer.OrdinalIgnoreCase);
        var apply = o.ContainsKey("apply");
        var running = RunningNow();
        if (apply && Mo2Change.Game.Append("ModOrganizer").Where(running.Contains).ToList() is { Count: > 0 } busy)
            return Fail($"nothing written: {string.Join(", ", busy)} is running. Close MO2 and the game first (MO2 does not see a mod folder made while it runs)");
        var dangling = findings.Count(f => f.Class == "dangling");
        LinkFixHouseCarl? tools = null;
        try
        {
            if (dangling > 0) tools = LinkFixTools();
            string? modsDir = null;
            try { modsDir = new Instance(ws.Config.Instance).ModsDir; }
            catch (IOException) { }
            // dry-run under the name the patch will get (an earlier link fix still in mods keeps its own)
            var patch = modsDir != null ? LinkFix.PatchNameFor(modsDir) : LinkFix.PatchName;
            var plan = LinkFix.Plan(findings, report.Taken, plugins, repoint, max,
                tools != null ? tools.Read : _ => null, tools != null ? ops => tools.DryRun(patch, ops) : null, p => modOf.GetValueOrDefault(p), DateTime.Now, masters, Concord.Core.Deps.MissingMaster.Last(ws.StateDir),
                tools?.Look ?? tools?.Read);
            plan.Notes.InsertRange(0, notes);
            var md = Path.Combine(ws.StateDir, "linkfix.md");
            if (!apply)
            {
                Json.Write(LinkFix.PlanFile(ws), plan);
                AtomicFile.WriteAllText(md, LinkFix.Render(plan, null));
                if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = false, plan }, Json.Options)); return 0; }
                Console.WriteLine("Preview: nothing has changed yet.");
                Console.WriteLine("  " + LinkFix.Summary(plan));
                foreach (var r in plan.Records.Take(12))
                    Console.WriteLine($"  {r.Type} {r.EditorId ?? r.FormId} in {r.Plugin}: " +
                                      (r.Skip == null ? string.Join("; ", r.Ops.Select(x => x.Words).Take(3)) + (r.Ops.Count > 3 ? $"; {r.Ops.Count - 3} more" : "") : "left out - " + r.Skip));
                if (plan.Records.Count > 12) Console.WriteLine($"  ... {plan.Records.Count - 12} more records (the report has all)");
                foreach (var m in plan.MissingMasters) Console.WriteLine($"  {m.Plugin} misses {string.Join(", ", m.Masters)}: {m.Get}, or turn the plugin off ({m.Off})");
                foreach (var n in plan.Notes) Console.WriteLine("  Note: " + n);
                if (plan.Fixed > 0) Console.WriteLine("  write it: the same command with --apply (MO2 and the game closed); it goes into a NEW mod folder, and undo moves it out again");
                Console.WriteLine($"-> {md}");
                return 0;
            }
            // the patch written is the one previewed: the plan made now must hold the same edits as the saved preview
            var saved = SavedLinkPlan(ws);
            if (saved == null) return Fail("no preview yet: run concord fixit links (without --apply) first and look at it");
            if (LinkFix.AllOps(saved).ToJsonString() != LinkFix.AllOps(plan).ToJsonString())
            {
                Json.Write(LinkFix.PlanFile(ws), plan);
                AtomicFile.WriteAllText(md, LinkFix.Render(plan, null));
                return Fail($"nothing written: the plan is not the one previewed (the list or the plugin check changed since). The new preview is in {md}; look at it and run --apply again" +
                            string.Concat(plan.Notes.Select(n => "\n  " + n)));
            }
            var source = o.GetValueOrDefault("source") ?? "user";
            var s = LinkFix.Apply(plan, modsDir ?? new Instance(ws.Config.Instance).ModsDir, ws.StateDir, Ledger.FileFor(ws.Root), Path.Combine(ws.BackupsDir, "linkfix"), running, tools!.Apply,
                tools.Rows is { } rows ? p => LinkFix.ReadBackLine(rows(p), plan, masters) : tools.Check, source, DateTime.Now);
            AtomicFile.WriteAllText(md, LinkFix.Render(plan, s));
            if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = true, id = s.Id, session = s, plan }, Json.Options)); return 0; }
            Console.WriteLine($"Done (link fix {s.Id}): {s.Plugin} in the new mod folder '{Path.GetFileName(s.ModDir)}', {s.Edits} edit(s) in {s.Records} record(s).");
            Console.WriteLine("  " + s.ReadBack);
            Console.WriteLine("  it is NOT on in MO2 yet: turn the mod on there (it loads last, after the plugins it fixes)");
            Console.WriteLine($"  ledger entry {s.LedgerId}; undo: concord fixit undo {s.Id} --apply");
            Console.WriteLine($"-> {md}");
            return 0;
        }
        catch (InvalidOperationException e) { return Fail(e.Message); }
        finally { tools?.Process?.Dispose(); }
    }

    private static int RunFixItChanges(Workspace ws, Dictionary<string, string> o)
    {
        var rows = LinkFix.Changes(ws.StateDir).Select(s => (S: s, U: LinkFix.Undoable(s, ws.StateDir))).ToList();
        if (o.ContainsKey("json"))
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { changes = rows.Select(r => new { r.S.Id, r.S.When, r.S.Plugin, mod = Path.GetFileName(r.S.ModDir), r.S.Records, r.S.Edits, r.S.Outcome, r.S.LedgerId, can_undo = r.U.Ok, why = r.U.Why }) }, Json.Options));
            return 0;
        }
        if (rows.Count == 0) { Console.WriteLine("no link fix written in this workspace"); return 0; }
        foreach (var (s, (ok, why)) in rows)
            Console.WriteLine($"  {s.Id}  {s.When}  {s.Plugin} ({s.Edits} edit(s), {s.Records} record(s))  {s.Outcome ?? "in place"}  - {(ok ? "undo: concord fixit undo " + s.Id : "no undo: " + why)}");
        return 0;
    }

    /// <summary>concord fixit undo ID [--apply]: the link patch's mod folder moves into backups\linkfix\&lt;id&gt; (nothing
    /// deleted); a mod MO2 has on is turned off after that through 'mo2 set' (its own undoable change).</summary>
    private static int RunFixItUndo(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count < 2) return Fail("usage: concord fixit undo ID [--apply]  ('concord fixit changes' lists the ids)");
        var id = a[1];
        var s = LinkFix.Changes(ws.StateDir).FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (s == null) return Fail($"no link fix {id} in this workspace ('concord fixit changes' lists them)");
        var (ok, why) = LinkFix.Undoable(s, ws.StateDir);
        var profileDir = Mo2ProfileDir(ws, o);
        var mod = Path.GetFileName(s.ModDir);
        var on = ModsOn(profileDir).Contains(mod, StringComparer.OrdinalIgnoreCase);
        if (!o.ContainsKey("apply"))
        {
            Console.WriteLine($"Preview: nothing has changed yet. Undo {id}: " + (ok
                ? $"move the folder of '{mod}' out of MO2's mods into Concord's backups (nothing is deleted){(on ? ", then turn the mod off in MO2's list (an undoable change of its own)" : "")}."
                : "not possible - " + why + "."));
            if (ok) Console.WriteLine($"  run it: concord fixit undo {id} --apply  (MO2 and the game closed)");
            return ok ? 0 : 2;
        }
        if (!ok) return Fail($"link fix {id} cannot be undone: {why}");
        var running = RunningNow();
        var now = DateTime.Now;
        var source = o.GetValueOrDefault("source") ?? "user";
        try
        {
            var modOff = on ? ModOff(ws, o, profileDir, mod, $"undo link fix {id}: its mod off", running, source, now, Path.Combine(s.ModDir, s.Plugin)) : null;
            var u = LinkFix.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "linkfix"), Ledger.FileFor(ws.Root), s.Id, running, source, now);
            Console.WriteLine($"Undone {id}: the mod folder is out of MO2's mods, kept in {u.Kept}. To use it again, move it back (MO2 closed).");
            modOff?.Invoke();
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }
}
