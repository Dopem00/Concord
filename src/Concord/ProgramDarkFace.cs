using System.Text;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

public static partial class Program
{
    private const string DarkFaceUsage =
        "usage: concord darkface status [--all] [--json] | explain NPC [--json] | plan [--mod NAME] [--json] | apply [--mod NAME] | undo [--mod NAME]";

    /// <summary>concord darkface (ROADMAP 2.7): dark faces from hccheck's face check, worked out against the list now.
    ///   status   every open face case: which NPC, which plugin wins its record, which mod wins its head mesh and tint, the fix
    ///   explain  one NPC (form id, "Plugin.esp|01328D", a bare hex id or an editor id); an NPC hccheck listed nothing for
    ///            gets Concord's own look at its files and record
    ///   plan     the preview of the override mod (state\darkface\plan.md / .json): the pairs a copy fixes, the rest in words
    ///   apply    writes exactly the previewed plan into the override mod folder (the workspace lock), journalled
    ///   undo     takes the last apply back (--mod: the last one into that mod folder)
    /// status, explain and plan read only (plan writes its own preview file); apply and undo take the workspace lock.</summary>
    private static int RunDarkFace(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a is not ([] or ["status"] or ["explain", _] or ["plan"] or ["apply"] or ["undo"])) return Fail(DarkFaceUsage);
        var verb = a.Count == 0 ? "status" : a[0];
        if (verb == "undo") return DarkFaceUndo(ws, o.GetValueOrDefault("mod"));
        var modName = o.GetValueOrDefault("mod") ?? DarkFace.DefaultModName;
        if (modName.Trim().Length == 0 || modName.IndexOfAny([.. Path.GetInvalidFileNameChars(), '/', '\\']) >= 0 || modName.Trim('.').Length == 0)
            return Fail($"--mod '{modName}' is no mod folder name");
        // the face check first: without one the answer needs no look at the mods (5 s on 4,000 of them)
        var rows = verb == "explain" ? null : DarkFace.LoadRows(ws);
        if (rows == null && verb != "explain")
            return Fail("no face check yet: run 'concord hccheck' first (it runs houseCARL's face check unless --no-faces or --errors-only)");
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, new RunLog { Quiet = true });
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        var loadOrder = VirtualData.ActivePluginsInOrder(profile, vdata);
        if (verb == "explain") return DarkFaceExplain(ws, a[1], vdata, loadOrder, modName, o.ContainsKey("json"));
        var report = DarkFace.Analyze(rows!.Value.Rows, vdata, loadOrder, rows.Value.Source, rows.Value.Taken, rows.Value.Complete, modName);
        if (verb == "status")
        {
            if (o.ContainsKey("json")) Console.WriteLine(DarkFace.ToJson(new { report.Taken, report.Source, report.Complete, open = report.Open.Count, report.Notes,
                cases = o.ContainsKey("all") ? report.Cases : report.Open }).ToJsonString(Json.Options));
            else Console.Write(DarkFace.Render(report, o.ContainsKey("all")));
            return 0;
        }
        var modDir = Path.Combine(inst.ModsDir, modName);
        var journals = Journals(ws);
        // the override folder is Concord's own: made by an apply of this workspace, or marked by its meta.ini
        if (Directory.Exists(modDir) && !journals.Any(j => Path.GetFullPath(j.ModDir).Equals(Path.GetFullPath(modDir), StringComparison.OrdinalIgnoreCase)) &&
            !(File.Exists(Path.Combine(modDir, "meta.ini")) && File.ReadAllText(Path.Combine(modDir, "meta.ini")).Contains("Made by Concord darkface", StringComparison.Ordinal)))
            return Fail($"the mod folder '{modName}' exists and is not Concord's override mod: Concord never writes into another mod - pick another name with --mod");
        var enabled = profile.ModList().Any(m => m.Enabled && m.Name.Equals(modName, StringComparison.OrdinalIgnoreCase));
        var plan = DarkFace.Plan(report, modDir, enabled, journals);
        var planFile = DarkFace.PlanFile(ws);
        if (verb == "plan")
        {
            Json.Write(planFile, plan);
            var md = DarkFace.RenderPlan(plan);
            AtomicFile.WriteAllText(Path.ChangeExtension(planFile, ".md"), md);
            if (o.ContainsKey("json")) Console.WriteLine(DarkFace.ToJson(plan).ToJsonString(Json.Options));
            else
            {
                Console.Write(md);
                Console.WriteLine($"-> {Path.ChangeExtension(planFile, ".md")}");
                if (plan.ToWrite > 0) Console.WriteLine("preview only: 'concord darkface apply' writes it");
            }
            return 0;
        }
        if (HalfRefreshed(ws) is { } half) return Fail(half);
        // apply: exactly the plan the user saw, nothing else
        var seen = File.Exists(planFile) ? Json.Read<FacePlan>(planFile) : null;
        if (seen == null) return Fail("no preview: run 'concord darkface plan' first, read it, then apply");
        if (seen.Key != plan.Key)
            return Fail("the list or the face files changed since the preview, so the plan is not the one you saw: run 'concord darkface plan' again");
        if (plan.ToWrite == 0)
        {
            Console.WriteLine("nothing to write: every pair the override mod can fix is in place already" +
                              (plan.NotByCopy.Count > 0 ? $"; {plan.NotByCopy.Count} face(s) need another fix ('concord darkface status')" : ""));
            File.Delete(planFile);
            return 0;
        }
        if (BusyWriting("written") is { } busy) return Fail(busy);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        var journalFile = Path.Combine(DarkFace.Dir(ws), "journal", stamp + ".json");
        var j = DarkFace.Apply(plan, journalFile, Path.Combine(DarkFace.Dir(ws), "backups", stamp), Console.WriteLine);
        File.Delete(planFile); // one preview, one apply
        // the list read again: what would still be a dark face goes back out
        var after = VirtualData.Build(profile, new RunLog { Quiet = true });
        (j, var takenBack) = DarkFace.Check(plan, j, journalFile, after, VirtualData.ActivePluginsInOrder(profile, after));
        foreach (var l in takenBack) Console.WriteLine(l);
        if (j.Files.Count == 0) return Fail($"no face was fixed, and everything written is taken back. {takenBack[0]}");
        Console.WriteLine($"wrote {j.Files.Count} face file(s) into {plan.ModDir}; journal {journalFile} ('concord darkface undo' takes it back)");
        // lane w021-winwrite: every write in the ledger, its id on the last line the window reads
        var entry = Ledger.Make("patch", $"face fix: {j.Files.Count} face file(s) copied into the override mod '{plan.ModName}'", DateTime.Now,
            j.Files.Select(f => Path.Combine(plan.ModDir, f.Rel)).ToList(), [], "head mesh and skin tint from two mods (dark faces)", "user", journalFile);
        Ledger.Append(Ledger.FileFor(ws.Root), [entry]);
        Console.WriteLine($"ledger entry {entry.Id}; undo: concord darkface undo");
        Console.WriteLine(enabled
            ? "the override mod is enabled in this profile: refresh MO2, then run 'concord hccheck' again"
            : $"next: refresh MO2 and enable '{plan.ModName}' (a new mod lands last in the left pane, so its faces win); then run 'concord hccheck' again");
        var blocked = plan.Items.Where(i => i.Action == "blocked").Select(i => i.FormId).Distinct().Count();
        if (blocked > 0) Console.WriteLine($"{blocked} NPC(s) left alone: a file Concord did not write is in the override folder (see the plan)");
        return 0;
    }

    private static int DarkFaceExplain(Workspace ws, string npc, VirtualData vdata, IReadOnlyList<string> loadOrder, string modName, bool json)
    {
        var rows = DarkFace.LoadRows(ws);
        var report = rows is { } r ? DarkFace.Analyze(r.Rows, vdata, loadOrder, r.Source, r.Taken, r.Complete, modName)
            : new DarkFaceReport("", "", false, [], ["hccheck has not run with its face check: Concord's own look only"]);
        var hits = DarkFace.Find(report, npc);
        if (hits.Count == 0)
        {
            var t = npc.Trim();
            if (t.Contains('|') && t.Split('|') is [var pl, var hex]) t = $"{hex}:{pl}";
            if (DarkFace.Look(t, null, vdata, loadOrder, overrideMod: modName) is { } look) hits = [look];
            else return Fail($"no face case for '{npc}' in hccheck's face check{(rows == null ? " (it has not run)" : "")}; give its form id (01328D:Skyrim.esm) for Concord's own look");
        }
        if (json)
        {
            Console.WriteLine(DarkFace.ToJson(hits).ToJsonString(Json.Options));
            return 0;
        }
        var sb = new StringBuilder();
        foreach (var n in report.Notes) sb.AppendLine("NOTE: " + n);
        if (hits.Count > 1) sb.AppendLine($"{hits.Count} NPCs match '{npc}':");
        foreach (var c in hits.Take(20))
        {
            DarkFace.Explain(sb, c);
            sb.AppendLine();
        }
        if (hits.Count > 20) sb.AppendLine($"... {hits.Count - 20} more: name the NPC more exactly");
        Console.Write(sb.ToString());
        return 0;
    }

    private static int DarkFaceUndo(Workspace ws, string? mod)
    {
        var dir = Path.Combine(DarkFace.Dir(ws), "journal");
        var last = Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal).Select(f => (File: f, J: Json.Read<FaceJournal>(f)))
                .LastOrDefault(x => x.J is { Undone: false } j && (mod == null || mod.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(j.ModDir)), StringComparison.OrdinalIgnoreCase)))
            : default;
        if (last.J == null)
        {
            Console.WriteLine("nothing to undo: no darkface apply of this workspace is still in place" + (mod == null ? "" : $" in '{mod}'"));
            return 0;
        }
        if (Workspace.Elsewhere(ws.StateDir, last.J.ModDir) is { } far) return Fail($"the apply of {last.J.Stamp} cannot be undone: {far}");
        if (BusyWriting("undone") is { } busy) return Fail(busy);
        if (HalfRefreshed(ws) is { } half) return Fail(half);
        var (undone, lines) = DarkFace.Undo(last.J);
        foreach (var l in lines) Console.WriteLine(l);
        Json.Write(last.File, undone);
        if (!undone.Undone)
            return Fail($"the undo is not finished: {lines.Count(l => l.StartsWith(DarkFace.InUse, StringComparison.Ordinal))} of the lines above are in use by another program. Close it, then run 'concord darkface undo{(mod == null ? "" : $" --mod \"{mod}\"")}' again");
        var left = lines.Count(l => l.StartsWith("LEFT", StringComparison.Ordinal));
        Console.WriteLine($"undid the apply of {last.J.Stamp}{(left > 0 ? $"; {left} file(s) changed since were left" : "")}");
        var entry = Ledger.Make("revert", $"undo face fix {last.J.Stamp}: Concord's face files taken back out of '{Path.GetFileName(last.J.ModDir)}'" +
                                          (left > 0 ? $", {left} changed since left as they are" : ""), DateTime.Now, [], [], "undo of a Concord face fix", "user", last.File);
        Ledger.Append(Ledger.FileFor(ws.Root), [entry]);
        Console.WriteLine($"ledger entry {entry.Id}");
        return left > 0 ? ExitCodes.Warnings : 0;
    }

    private static List<FaceJournal> Journals(Workspace ws)
    {
        var dir = Path.Combine(DarkFace.Dir(ws), "journal");
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(Json.Read<FaceJournal>).OfType<FaceJournal>().ToList() : [];
    }
}
