using System.Diagnostics;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord eslifier: ESL flagging THROUGH ESLifier by MaskPlague (ROADMAP write side 9), never a port. slots:
/// slot pressure and the picks with what ESLifier cannot fix -> state\eslifier-slots.md / .json (the plan the check
/// reads). find: where ESLifier is and its settings pre-flight. open: find + the checklist; it starts ESLifier only with
/// --launch (outside MO2, as the ESLifier MO2 plugin does). check: after a run, its output against the plan and MO2 ->
/// state\eslifier-check.md / .json, exit 2 when something is missing. Nothing here writes MO2, ESLifier's files or a save.</summary>
public static partial class Program
{
    internal const string EslifierUsage =
        "  eslifier slots [--no-save] [--save NAME] [--no-dlls] | find | open [--launch] | check [--eslifier DIR] [--output DIR]\n" +
        "                 (slots, find and check take --json: the report as one object on stdout)\n" +
        "                 plugin slots + ESLifier picks (flag only / needs renumbering) and what it cannot fix (saves, SkyrimNet,\n" +
        "                 DLL lookups); find ESLifier + its settings check; after a run: every dependent patched, the output wins\n";

    private static int RunEslifier(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var sub = a.Count > 0 ? a[0] : "slots";
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        // --json: the report as one object on stdout (snake_case, as the state file); notes stay on stderr
        var json = o.ContainsKey("json");
        switch (sub)
        {
            case "slots":
            {
                // every save in the folder (an older one still in play counts too), or the one --save names
                List<(string, IReadOnlyCollection<string>)>? saves = null;
                var problems = new List<string>();
                if (!o.ContainsKey("no-save"))
                {
                    saves = EslSlots.ReadSaves(CoSave.SavesFolder(profile, o.GetValueOrDefault("my-games")), o.GetValueOrDefault("save"), problems);
                    foreach (var p in problems) Console.Error.WriteLine($"note: {p}");
                    if (saves.Count == 0) saves = null;
                }
                var r = EslSlots.Scan(profile, saves, !o.ContainsKey("no-dlls"));
                r.Notes.AddRange(problems);
                Json.Write(Path.Combine(ws.StateDir, "eslifier-slots.json"), r);
                AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "eslifier-slots.md"), EslSlots.Render(r));
                if (json) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(r, Json.Options)); return 0; }
                Console.WriteLine(EslSlots.Summary(r));
                foreach (var p in r.Plugins.Where(p => p.Pick is "flag-only" or "needs-compacting").Take(12))
                    Console.WriteLine($"  {(p.Pick == "flag-only" ? "flag only " : "renumber  ")} {p.Name}{(p.Warnings.Count > 0 ? $"  ({p.Warnings.Count} warning{(p.Warnings.Count == 1 ? "" : "s")})" : "")}");
                Console.WriteLine($"-> {Path.Combine(ws.StateDir, "eslifier-slots.md")}");
                return 0;
            }
            case "find" or "open":
            {
                var f = EslifierFinder.Find(profile);
                if (json && sub == "find")
                {
                    Console.WriteLine(EslifierFinder.ToJson(f).ToJsonString(Json.Options));
                    return f.Exe == null ? 2 : 0;
                }
                Console.WriteLine(f.Exe != null ? $"ESLifier: {f.Exe} ({f.Where})" : "ESLifier: not found");
                foreach (var (ok, line) in f.Checks) Console.WriteLine($"  {(ok ? "ok  " : "FIX ")} {line}");
                foreach (var n in f.Notes) Console.WriteLine($"  note: {n}");
                if (f.Exe == null) return 2;
                if (sub == "find") return 0;
                Console.WriteLine("In ESLifier: 1. Scan. 2. Tick the plugins Concord listed (concord eslifier slots). 3. Press ESL flag (flag only) " +
                                  "or Compact + flag (renumbering). 4. Install the output as a mod at the bottom of MO2's list. 5. concord eslifier check.");
                if (!o.ContainsKey("launch")) { Console.WriteLine("(not started: add --launch to open its window)"); return 0; }
                // directly, outside MO2's virtual folder, from its own folder (ESLifier_Data sits beside the exe)
                using var p = Process.Start(new ProcessStartInfo(f.Exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(f.Exe)! });
                Console.WriteLine("ESLifier started.");
                return 0;
            }
            case "check":
            {
                var f = EslifierFinder.Find(profile);
                var dataDir = o.GetValueOrDefault("eslifier") is { } dir ? Path.Combine(dir, EslifierFinder.DataFolder) : f.DataDir;
                if (dataDir == null) return Fail("ESLifier was not found: give its folder with --eslifier DIR (or concord tools set eslifier <path>)");
                var output = o.GetValueOrDefault("output") ?? f.OutputDir;
                if (o.ContainsKey("eslifier") && o.GetValueOrDefault("output") == null)
                {
                    // the settings of the folder named, not of the one found
                    var named = new EslifierFinder.Found { DataDir = dataDir };
                    EslifierFinder.Preflight(named, profile);
                    output = named.OutputDir;
                }
                var plan = Json.Read<EslSlotsReport>(Path.Combine(ws.StateDir, "eslifier-slots.json"));
                var r = EslifierCheck.Run(profile, dataDir, output, null, plan);
                Json.Write(Path.Combine(ws.StateDir, "eslifier-check.json"), r);
                AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "eslifier-check.md"), EslifierCheck.Render(r));
                if (json) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(r, Json.Options)); return r.Ok ? 0 : 2; }
                Console.WriteLine(EslifierCheck.Summary(r));
                foreach (var row in r.Rows.Where(x => x.State is not "ok").Take(20)) Console.WriteLine($"  {row.State.ToUpperInvariant(),-8} {row.Line}");
                Console.WriteLine($"-> {Path.Combine(ws.StateDir, "eslifier-check.md")}");
                return r.Ok ? 0 : 2;
            }
            default:
                return Fail("usage: concord eslifier slots [--no-save] [--save NAME] [--no-dlls] | find | open [--launch] | check [--eslifier DIR] [--output DIR]  (slots, find, check: --json)");
        }
    }
}
