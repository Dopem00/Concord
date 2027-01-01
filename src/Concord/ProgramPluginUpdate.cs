using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord plugin update | write | changes | undo (DESIGN 51 item 4): our compacted or edited copy of a mod's
/// plugin against the mod's update, and the write half. update reads only (a path or, with a workspace, the plugin's
/// name). write needs the workspace: our copy is the plugin's winning file in the profile (an MO2 overwrite winner only
/// with --allow-overwrite); without --yes it is the dry run (the diff, nothing written); --yes writes a new patch plugin in
/// a new mod folder; --in-place --yes rewrites our copy itself after a backup (the user's consent). changes / undo ID (--dry-run: what it would do).</summary>
public static partial class Program
{
    internal const string PluginUsage =
        "usage: concord plugin diff OLD NEW [--map CSV] [--out FILE]\n" +
        "       concord plugin update OURS NEW [--old OLD] [--map CSV] [--out FILE] [--json]\n" +
        "       concord plugin write OURS NEW --old OLD [--map CSV] [--in-place] [--esl] [--allow-overwrite] [--yes] [--json]\n" +
        "       concord plugin changes [--json] | undo ID [--dry-run]";

    /// <summary>The running programs the write half checks (tests set an empty set).</summary>
    internal static Func<ISet<string>> PluginUpdateRunning { get; set; } = Mo2WriteGuard.Running;

    private static int RunPluginUpdate(List<string> a, Dictionary<string, string> o)
    {
        var sub = a[0];
        if (sub is "changes" or "undo")
        {
            var ws = OpenWorkspace(o);
            if (sub == "changes")
            {
                var all = PluginUpdateApply.Changes(ws.StateDir);
                if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(all, Json.Options)); return 0; }
                Console.WriteLine($"plugin updates written: {all.Count}");
                foreach (var s in all)
                    Console.WriteLine($"  {s.Id} {s.Mode} {s.Plugin}: {s.Updated} updated, {s.Added} added -> {s.Written}{(s.Outcome != null ? $" ({s.Outcome})" : "")}");
                return 0;
            }
            if (a.Count < 2) return Fail("usage: concord plugin undo ID ('concord plugin changes' lists them)");
            try
            {
                if (o.ContainsKey("dry-run"))
                {
                    foreach (var l in PluginUpdateApply.PreviewUndo(ws.StateDir, a[1])) Console.WriteLine(l);
                    return 0;
                }
                if (HalfRefreshed(ws) is { } wait) return Fail(wait);
                var s = PluginUpdateApply.Undo(ws.StateDir, ws.BackupsDir, Ledger.FileFor(ws.Root), a[1], PluginUpdateRunning(), "user", DateTime.Now);
                Console.WriteLine($"undone {s.Id}: " + (s.Mode == "patch" ? $"the mod folder is kept in {s.Kept}" : $"{s.Plugin} is back as it was (from {s.Backup})"));
                if (s.Mode == "patch") Console.WriteLine("  MO2 drops the folder's line when it starts (or press F5, if it is open)");
                Console.WriteLine($"  ledger entry {s.UndoLedgerId}");
                return 0;
            }
            catch (InvalidOperationException e) { return Fail(e.Message); }
        }
        if (a.Count != 3) return Fail(PluginUsage);
        var (oursArg, newPath) = (a[1], a[2]);
        var old = o.GetValueOrDefault("old");
        var map = o.GetValueOrDefault("map");
        foreach (var f in new[] { newPath, old, map }.OfType<string>())
            if (!File.Exists(f)) return Fail($"no such file: {f}");
        Workspace? wsw = null;
        string oursPath, mod = "";
        if (sub == "write" || !File.Exists(oursArg))
        {
            // our copy by its name in the profile: the file MO2 gives the game (VirtualData's winner)
            wsw = OpenWorkspace(o);
            var profile = wsw.OpenProfile(new Instance(wsw.Config.Instance));
            var name = Path.GetFileName(oursArg);
            var win = VirtualData.Build(profile, new RunLog { Quiet = true }).Winner(name);
            if (win == null || !win.Loose) return Fail($"{name} is not a loose plugin file of this profile (MO2 gives the game none): name our copy's plugin file");
            if (win.Layer == VirtualData.GameLayer) return Fail($"{name} comes from the game's Data folder, not a mod: Concord does not write it");
            if (win.Layer == VirtualData.OverwriteLayer && !o.ContainsKey("allow-overwrite"))
                return Fail($"{name} wins from MO2's overwrite folder ({win.FullPath}), not a mod: move it into a mod, or pass --allow-overwrite to use that copy");
            if (sub == "write" && File.Exists(oursArg) && !string.Equals(Path.GetFullPath(oursArg), Path.GetFullPath(win.FullPath), StringComparison.OrdinalIgnoreCase))
                return Fail($"{oursArg} is not the copy the game gets ({win.FullPath}): name the plugin, and Concord writes the winning copy");
            oursPath = win.FullPath;
            mod = win.Layer;
        }
        else oursPath = oursArg;

        PluginUpdate.Inputs x;
        try { x = PluginUpdate.Compare(oursPath, newPath, old, map); }
        catch (InvalidDataException e) { return Fail(e.Message); }
        if (sub == "update")
        {
            var outFile = o.GetValueOrDefault("out") ?? Path.Combine(Path.GetTempPath(), $"concord-plugin-update-{Path.GetFileNameWithoutExtension(oursPath)}.md");
            AtomicFile.WriteAllText(outFile, PluginUpdate.Render(x.Report));
            if (o.ContainsKey("json")) { Console.WriteLine(PluginUpdate.Json(x.Report, null).ToJsonString(Json.Options)); return 0; }
            Console.WriteLine(PluginUpdate.Summary(x.Report));
            foreach (var n in x.Report.Notes.Distinct()) Console.WriteLine("  note: " + n);
            foreach (var r in x.Report.Rows.Take(20))
                Console.WriteLine($"  {r.Status,-8} {r.Sig} {r.Upstream}{(r.Ours != null && r.Ours != r.Upstream ? " -> ours " + r.Ours : "")} {r.EditorId}" +
                                  $"{((r.Take.Count > 0 ? r.Take : r.Fields) is { Count: > 0 } fl ? ": " + string.Join(", ", fl.Take(6)) : "")}");
            if (x.Report.Rows.Count > 20) Console.WriteLine($"  ... {x.Report.Rows.Count - 20} more in the report");
            Console.WriteLine($"-> {outFile}");
            return 0;
        }

        // write
        var ws2 = wsw!;
        var inst = new Instance(ws2.Config.Instance);
        var inPlace = o.ContainsKey("in-place");
        if (old == null) return Fail("plugin write needs --old OLD (the version our copy was made from): without it an update cannot be told from our own edit");
        var vdata = VirtualData.Build(ws2.OpenProfile(inst), new RunLog { Quiet = true });
        var (folder, patchName) = inPlace ? ("", x.Ours.Name) : PluginUpdateApply.PatchNames(x.Ours.Name, inst.ModsDir, n => vdata.Winner(n) != null);
        var plan = PluginUpdate.Plan(x, inPlace ? "in-place" : "patch", patchName, o.ContainsKey("esl"));
        var md = Path.Combine(ws2.StateDir, "plugin-update.md");
        Directory.CreateDirectory(ws2.StateDir);
        AtomicFile.WriteAllText(md, PluginUpdate.Render(x.Report, plan));
        var yes = o.ContainsKey("yes");
        if (o.ContainsKey("json") && !yes) { Console.WriteLine(PluginUpdate.Json(x.Report, plan).ToJsonString(Json.Options)); return 0; }
        if (!o.ContainsKey("json")) // --yes --json: stdout is the JSON alone
        {
            Console.WriteLine(PluginUpdate.Summary(x.Report));
            Console.WriteLine(inPlace
                ? $"write IN PLACE into our copy {oursPath} ({mod}): {plan.Writes.Count} record(s); our copy is backed up first and 'concord plugin undo ID' puts it back"
                : $"write a NEW patch plugin {patchName} into a new mod folder '{folder}' ({plan.Writes.Count} record(s)); our copy is not changed; load it right after {x.Ours.Name}");
            foreach (var l in PluginUpdate.PlanLines(plan)) Console.WriteLine("  " + l);
        }
        if (!yes)
        {
            Console.WriteLine(plan.Bytes.Length > 0
                ? $"dry run: nothing written. Add --yes to write it{(inPlace ? " in place" : "")}{(!inPlace ? " (or --in-place --yes to write into our copy itself)" : "")}."
                : "dry run: nothing to write.");
            Console.WriteLine($"-> {md}");
            return 0;
        }
        if (HalfRefreshed(ws2) is { } half) return Fail(half);
        try
        {
            var s = PluginUpdateApply.Apply(x, plan, mod, inst.ModsDir, ws2.StateDir, ws2.BackupsDir, Ledger.FileFor(ws2.Root), PluginUpdateRunning(), "user", DateTime.Now);
            if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(s, Json.Options)); return 0; }
            Console.WriteLine($"written {s.Id}: {s.Written}");
            foreach (var l in s.ReadBack) Console.WriteLine("  read back: " + l);
            Console.WriteLine(inPlace ? $"  backup: {s.Backup}" : $"  enable '{Path.GetFileName(s.ModDir)}' in MO2 (if MO2 is open, press F5 in it first) and keep {patchName} right after {x.Ours.Name}");
            Console.WriteLine($"  ledger {s.LedgerId}; undo: concord plugin undo {s.Id}");
            return 0;
        }
        catch (InvalidOperationException e) { return Fail(e.Message); }
    }
}
