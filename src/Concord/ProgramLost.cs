using System.Text.Json;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord lost [--json]: script settings a later plugin has emptied, patches older than their mod, two mods with one
/// script name, plugin version 1.70 with low record numbers, and settings the game refused (Papyrus log). Writes
/// state\lost.json / .md; changes nothing else. 'records' runs it too.</summary>
public static partial class Program
{
    private static string PapyrusLog => Path.Combine(GameLogs.DefaultMyGames(), "Logs", "Script", "Papyrus.0.log");
    private static string PapyrusLogFor(Instance? inst) => Path.Combine(GameLogs.DefaultMyGames(inst), "Logs", "Script", "Papyrus.0.log");

    private static LostReport RunLostCheck(Workspace ws, Instance inst, Profile profile, VirtualData vdata, ScriptStore scripts, DependencyGraph g, RunLog log)
    {
        var users = g.Scripts.SelectMany(s => s.Needs.Select(n => (Need: n, s.Name))).ToLookup(x => x.Need, x => x.Name, StringComparer.OrdinalIgnoreCase);
        var papyrus = PapyrusLogFor(inst);
        var r = LostSettings.Check(LightId.Active(profile), new LostInputs(vdata, scripts, s => users[s], m => NexusPage(inst, m),
            File.Exists(papyrus) ? papyrus : null, GameLanguage(profile.Path, inst)));
        Json.Write(LostSettings.FileFor(ws.StateDir), r);
        AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "lost.md"), LostSettings.Render(r));
        log.Info("lost settings: " + LostSettings.Headline(r));
        return r;
    }

    private static int RunLost(Workspace ws, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var log = new RunLog { Quiet = true };
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, new RunLog { Quiet = json });
        var vdata = VirtualData.Build(profile, log);
        var r = RunLostCheck(ws, inst, profile, vdata, new ScriptStore(vdata), DependencyGraph.Build(profile, vdata, log), log);
        if (json) { Console.WriteLine(JsonSerializer.Serialize(r, Json.Options)); return 0; }
        Console.WriteLine($"lost settings: {LostSettings.Headline(r)}");
        foreach (var kind in LostSettings.Kinds)
            foreach (var x in r.Rows.Where(x => x.Kind == kind && x.Look).Take(5))
                Console.WriteLine($"  {x.Plugin}: {x.What}\n    {x.Say}\n    What to do: {x.Todo}");
        if (r.NotChecked.Count > 0) Console.WriteLine($"  not checked: {r.NotChecked.Count}, first: {r.NotChecked[0]}");
        Console.WriteLine($"checked {r.Plugins:N0} plugins in {r.Seconds:0.0} s -> {Path.Combine(ws.StateDir, "lost.md")}");
        return 0;
    }
}
