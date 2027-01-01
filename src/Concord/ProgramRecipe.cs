using Concord.Core.Mo2;
using Concord.Core.Recipes;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

public static partial class Program
{
    private const string RecipeUsage =
        "usage: concord recipe plan --file RECIPES.json [--mod-folder NAME] [--allow-overwrite] [--json] | apply [--json] | list [--json] | undo [ID] [--apply]";

    /// <summary>concord recipe (DESIGN §51 writing half, item 2): SPID / KID / SkyPatcher lines from a recipe file.
    ///   plan   the dry run: each recipe built and checked against the bundled grammar and the installed DLL's version, the
    ///          files in Concord's own mod folder and their diff (state\recipes\plan.md / .json); writes nothing else
    ///   apply  writes exactly the previewed plan (MO2 and the game closed): backup, write, read-back, ledger
    ///   list   the recipe files Concord wrote and the applies that can be undone
    ///   undo   takes the last apply (or ID) back: a preview, --apply does it</summary>
    private static int RunRecipe(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a is not (["plan"] or ["apply"] or ["list"] or [] or ["undo"] or ["undo", _])) return Fail(RecipeUsage);
        var verb = a.Count == 0 ? "list" : a[0];
        if (verb == "list") return RecipeList(ws, o.ContainsKey("json"));
        if (verb == "undo") return RecipeUndo(ws, a.Count > 1 ? a[1] : null, o);
        var inst = new Instance(ws.Config.Instance);
        var planFile = RecipeWriter.PlanFile(ws);
        RecipePlan? seen = null;
        string spec;
        if (verb == "plan")
        {
            spec = o.GetValueOrDefault("file") ?? "";
            if (spec.Length == 0) return Fail("recipe plan needs --file RECIPES.json: {\"mod\": \"...\", \"recipes\": [{\"id\": ..., ...}]}");
            if (!File.Exists(spec)) return Fail($"no such file: {spec}");
        }
        else
        {
            seen = File.Exists(planFile) ? Json.Read<RecipePlan>(planFile) : null;
            if (seen == null) return Fail("no preview: run 'concord recipe plan --file RECIPES.json' first, read it, then apply");
            spec = seen.Spec;
            if (!File.Exists(spec)) return Fail($"the recipe file of the preview is gone ({Path.GetFileName(spec)}): plan again");
        }
        var folder = verb == "plan" ? o.GetValueOrDefault("mod-folder") ?? RecipeWriter.DefaultModFolder : Path.GetFileName(seen!.ModDir);
        if (folder.Trim().Length == 0 || folder.IndexOfAny([.. Path.GetInvalidFileNameChars(), '/', '\\']) >= 0 || folder.Trim('.').Length == 0)
            return Fail($"--mod-folder '{folder}' is no mod folder name");
        var modDir = Path.Combine(inst.ModsDir, folder);
        var journals = RecipeWriter.Journals(ws);
        // the folder is Concord's own: made by an apply of this workspace, or marked by its meta.ini
        if (Directory.Exists(modDir) && !journals.Any(j => Path.GetFullPath(j.Journal.ModDir).Equals(Path.GetFullPath(modDir), StringComparison.OrdinalIgnoreCase)) &&
            !(File.Exists(Path.Combine(modDir, "meta.ini")) && File.ReadAllText(Path.Combine(modDir, "meta.ini")).Contains(RecipeWriter.Marker, StringComparison.Ordinal)))
            return Fail($"the mod folder '{folder}' exists and is not Concord's recipe folder: Concord never writes into another mod - pick another name with --mod-folder");
        var profile = OpenProfile(ws, inst, new RunLog { Quiet = true });
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        var active = VirtualData.ActivePluginsInOrder(profile, vdata);
        var enabled = profile.ModList().Any(m => m.Enabled && m.Name.Equals(folder, StringComparison.OrdinalIgnoreCase));
        RecipePlan plan;
        try
        {
            plan = RecipeWriter.Plan(spec, vdata, active, modDir, enabled, journals.Select(j => j.Journal).ToList(),
                verb == "plan" ? o.ContainsKey("allow-overwrite") : seen!.AllowOverwrite, DateTime.Now);
        }
        catch (InvalidOperationException e) { return Fail(e.Message); }
        var json = o.ContainsKey("json");
        if (verb == "plan")
        {
            Directory.CreateDirectory(RecipeWriter.Dir(ws));
            Json.Write(planFile, plan);
            var md = RecipeWriter.RenderPlan(plan);
            AtomicFile.WriteAllText(Path.ChangeExtension(planFile, ".md"), md);
            if (json) Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = false, plan }, Json.Options));
            else
            {
                Console.Write(md);
                Console.WriteLine($"-> {Path.ChangeExtension(planFile, ".md")}");
                if (plan.ToWrite > 0) Console.WriteLine("preview only: 'concord recipe apply' writes it (MO2 and the game closed)");
            }
            return plan.Refused > 0 ? ExitCodes.Warnings : 0;
        }
        // apply: exactly the plan the user saw, nothing else
        if (seen!.Key != plan.Key)
        {
            Json.Write(planFile, plan);
            AtomicFile.WriteAllText(Path.ChangeExtension(planFile, ".md"), RecipeWriter.RenderPlan(plan));
            return Fail("the recipe file, the list or Concord's folder changed since the preview, so the plan is not the one you saw: the new preview is in " +
                        Path.ChangeExtension(planFile, ".md") + "; read it and apply again");
        }
        if (plan.ToWrite == 0)
        {
            Console.WriteLine("nothing to write: every file is as the recipes want it already" +
                              (plan.Files.Any(f => f.Action == "blocked") ? "; blocked files are named in the preview" : ""));
            File.Delete(planFile);
            return 0;
        }
        if (HalfRefreshed(ws) is { } half) return Fail(half);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        try
        {
            var j = RecipeWriter.Apply(plan, Path.Combine(RecipeWriter.JournalDir(ws), stamp + ".json"), Path.Combine(ws.BackupsDir, "recipes", stamp),
                Ledger.FileFor(ws.Root), RunningNow(), o.GetValueOrDefault("source") ?? "user", DateTime.Now);
            File.Delete(planFile); // one preview, one apply
            if (json)
            {
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = true, id = j.Id, journal = j }, Json.Options));
                return 0;
            }
            foreach (var f in j.Files) Console.WriteLine($"{f.Action} {f.Rel}");
            Console.WriteLine($"Done (recipe apply {j.Id}): {j.Files.Count} file(s) in '{folder}', each read back and checked; ledger entry {j.LedgerId}.");
            Console.WriteLine(enabled
                ? "the mod is on in MO2: the lines apply at the next game start"
                : $"next: refresh MO2 and turn '{folder}' on (it is not on yet); the lines apply at the next game start");
            Console.WriteLine($"undo: concord recipe undo {j.Id} --apply");
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    private static int RecipeList(Workspace ws, bool json)
    {
        var js = RecipeWriter.Journals(ws).Select(x => x.Journal).ToList();
        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                applies = js.Select(j => new { j.Id, j.When, j.Mod, folder = Path.GetFileName(j.ModDir), files = j.Files, j.Outcome, can_undo = j.Outcome == null, j.LedgerId }),
            }, Json.Options));
            return 0;
        }
        if (js.Count == 0) { Console.WriteLine("no recipe written in this workspace ('concord recipe plan --file RECIPES.json' previews one)"); return 0; }
        foreach (var j in js)
        {
            Console.WriteLine($"  {j.Id}  {j.When}  {j.Mod} -> '{Path.GetFileName(j.ModDir)}'  {(j.Outcome ?? "in place: undo with concord recipe undo " + j.Id + " --apply")}");
            foreach (var f in j.Files) Console.WriteLine($"      {f.Action} {f.Rel}");
        }
        return 0;
    }

    private static int RecipeUndo(Workspace ws, string? id, Dictionary<string, string> o)
    {
        var all = RecipeWriter.Journals(ws);
        var pick = id == null ? all.LastOrDefault(x => x.Journal.Outcome == null)
            : all.FirstOrDefault(x => x.Journal.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (pick.Journal == null)
            return id == null ? Ok("nothing to undo: no recipe apply of this workspace is still in place") : Fail($"no recipe apply {id} ('concord recipe list' names them)");
        var j = pick.Journal;
        if (j.Outcome != null) return Fail($"recipe apply {j.Id} was {j.Outcome} already");
        if (Workspace.Elsewhere(ws.StateDir, j.ModDir) is { } far) return Fail($"recipe apply {j.Id} cannot be undone: {far}");
        // a later apply that is still in place rewrote the same files: it goes first
        if (all.FirstOrDefault(x => x.Journal.Outcome == null && string.CompareOrdinal(x.Journal.Id, j.Id) > 0 &&
                                    x.Journal.Files.Any(f => j.Files.Any(g => g.Rel.Equals(f.Rel, StringComparison.OrdinalIgnoreCase)))) is { Journal: not null } later)
            return Fail($"the later apply {later.Journal.Id} changed the same file(s): undo it first");
        if (!o.ContainsKey("apply"))
        {
            Console.WriteLine($"Preview: nothing has changed yet. Undo {j.Id} ({j.Mod}): " +
                              string.Join("; ", j.Files.Select(f => f.Action == "remove" ? $"put back {f.Rel}" : f.Backup != null ? $"put the earlier {f.Rel} back" : $"remove {f.Rel}")) +
                              ". A file changed since is left as it is.");
            Console.WriteLine($"  run it: concord recipe undo {j.Id} --apply  (MO2 and the game closed)");
            return 0;
        }
        if (HalfRefreshed(ws) is { } half) return Fail(half);
        try
        {
            var (undone, lines) = RecipeWriter.Undo(j, RunningNow());
            Json.Write(pick.File, undone);
            var entry = Ledger.Make("revert", $"undo recipe apply {j.Id} ({j.Mod}): " + string.Join("; ", lines), DateTime.Now,
                j.Files.Select(f => Path.Combine(j.ModDir, f.Rel)).ToList(), j.Files.Select(f => f.Hash).ToList(), "undo of a Concord recipe apply",
                o.GetValueOrDefault("source") ?? "user", null);
            Ledger.Append(Ledger.FileFor(ws.Root), [entry]);
            foreach (var l in lines) Console.WriteLine(l);
            var left = lines.Count(RecipeWriter.IsLeft);
            Console.WriteLine(left == 0 ? $"undid recipe apply {j.Id}; ledger entry {entry.Id}"
                : $"recipe apply {j.Id} is not all undone: {left} file(s) were left, so it stays open. Move or delete them in '{Path.GetFileName(j.ModDir)}' yourself (or close the program " +
                  $"that uses them), then run the undo again; ledger entry {entry.Id}");
            return left > 0 ? ExitCodes.Warnings : 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    private static int Ok(string text)
    {
        Console.WriteLine(text);
        return 0;
    }
}
