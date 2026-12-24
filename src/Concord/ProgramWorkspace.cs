using Concord.Core.HouseCarl;
using Concord.Core.Setup;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord workspace fresh | remove-data: be rid of what Concord keeps outside its own folder (OwnData).</summary>
public static partial class Program
{
    private const string WorkspaceUsage = "usage: concord workspace fresh [--decisions] [--drop-undo] [--yes] [--json] | workspace remove-data [--instance DIR] [--drop-undo] [--yes] [--json]";

    /// <summary>concord workspace fresh: forget one list. workspace remove-data: everything of Concord's on this PC. Both
    /// only show what goes and what stays without --yes. --expect TOKEN: only what that list showed; --from-window: the
    /// window's own files stay until 'remove-data --window-files --after PID' (both are the window's calls).</summary>
    private static int RunWorkspace(List<string> a, Dictionary<string, string> o)
    {
        if (a.Count != 1) return Fail(WorkspaceUsage);
        var (yes, json, keepUndo) = (o.ContainsKey("yes"), o.ContainsKey("json"), !o.ContainsKey("drop-undo"));
        var expect = o.GetValueOrDefault("expect");
        var named = o.GetValueOrDefault("workspace") ?? DefaultWorkspace();
        switch (a[0])
        {
            case "fresh":
                if (named == null) return Fail("which list? Name its workspace with --workspace DIR");
                var decisions = o.ContainsKey("decisions");
                return yes ? ShowOwn(OwnData.DoFresh(named, keepUndo, decisions, expect, HouseCarlClient.Locate().Path), json) : ShowOwn(OwnData.Fresh(named, keepUndo, decisions, HouseCarlClient.Locate().Path), json);
            case "remove-data":
                if (o.ContainsKey("window-files"))
                    return ShowOwn(OwnData.WindowFiles(AppEnv.Current(), int.TryParse(o.GetValueOrDefault("after"), out var pid) ? pid : 0, TimeSpan.FromSeconds(30)), json);
                var hc = HouseCarlClient.Locate();
                var at = new OwnData.Where(AppEnv.Current(), Path.GetTempPath(), ConcordExe(), Path.GetFullPath(Path.Combine(ToolFinder.ConcordDir, "plugin")),
                    hc.Path, hc.Where == "CONCORD_HOUSECARL", o.GetValueOrDefault("instance") is { } i ? [Path.GetFullPath(i)] : null,
                    string.IsNullOrEmpty(named) ? null : [Path.GetFullPath(named)], o.ContainsKey("from-window"));
                return yes ? ShowOwn(OwnData.DoRemove(at, keepUndo, expect), json) : ShowOwn(OwnData.Remove(at, keepUndo), json);
            default: return Fail(WorkspaceUsage);
        }
    }

    private static int ShowOwn(OwnPlan p, bool json)
    {
        var exit = p.Refused != null || p.Blockers.Count > 0 ? ExitCodes.Warnings : ExitCodes.Ok;
        if (json) { Console.WriteLine(Json.Serialize(p)); return exit; }
        if (p.Refused != null) { Console.WriteLine(p.Refused); return exit; }
        Console.WriteLine(p.Scope == "fresh" ? $"Start fresh: forget what Concord knows about {p.Profile} ({p.Workspace})" : "Remove Concord's data from this PC");
        Console.WriteLine($"\nGoes to the Recycle Bin ({SizeText(p.Bytes)}):");
        foreach (var g in p.Goes) Console.WriteLine($"  {g.Path}  {(g.Files > 0 ? SizeText(g.Bytes) + ", " : "")}{g.What}");
        if (p.Goes.Count == 0) Console.WriteLine("  nothing");
        Console.WriteLine("\nStays:");
        foreach (var s in p.Stays) Console.WriteLine($"  {s.Path}  {s.What}: {s.Why}");
        Console.WriteLine("  your mods, profiles and saves");
        if (p.Undoable > 0)
            Console.WriteLine($"\n{p.Undoable} {(p.Undoable == 1 ? "change" : "changes")} made with Concord can still be undone. " +
                (p.KeepUndo ? "The undo list is kept; --drop-undo removes it too." : "Without the undo list Concord cannot undo them any more."));
        foreach (var b in p.Blockers) Console.WriteLine($"\nNot yet. {b.What}: {b.Close}.");
        Console.WriteLine("\nNothing was changed. To do it, run the same command with --yes.");
        return exit;
    }

    private static int ShowOwn(OwnResult r, bool json)
    {
        if (json) Console.WriteLine(Json.Serialize(r));
        else
        {
            Console.WriteLine(r.Message);
            foreach (var l in r.Left) Console.WriteLine($"  still there: {l.Path}  {l.What}: {l.Why}");
        }
        return r.Exit;
    }

    private static string SizeText(long b) =>
        b < 1048576 ? $"{(b + 1023) / 1024} KB" : b < 1073741824 ? $"{b / 1048576.0:0.#} MB" : $"{b / 1073741824.0:0.#} GB";
}
