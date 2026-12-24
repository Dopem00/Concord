using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord itm status | plan PLUGIN | apply PLUGIN | check | undo PLUGIN: ITM cleaning as an override copy
/// (ROADMAP 2.8, ItmClean). status / plan / check read (plan writes only its scratch copy under staging\itm); apply and
/// undo write a mod folder in MO2's mods folder and take the workspace lock. MO2's lists are never written.</summary>
public static partial class Program
{
    /// <summary>Tests clean with a fake instead of xEdit (null = find xEdit).</summary>
    internal static ItmClean.Cleaner? ItmCleanerOverride { get; set; }

    private static (ItmClean.Cleaner? Cleaner, string Tool) ItmCleaner(Instance inst, Dictionary<string, string> o)
    {
        if (ItmCleanerOverride != null) return (ItmCleanerOverride, "test cleaner");
        var exe = ItmClean.FindXEdit(inst, o.GetValueOrDefault("xedit"));
        var minutes = int.TryParse(o.GetValueOrDefault("timeout"), out var t) && t > 0 ? t : 20;
        return exe == null ? (null, "") : (ItmClean.XEditCleaner(exe, TimeSpan.FromMinutes(minutes)), exe);
    }

    private const string ItmUsage = "usage: concord itm status | plan PLUGIN [--xedit PATH] | apply PLUGIN [--xedit PATH] [--timeout MIN] | check | undo PLUGIN";

    private static int RunItm(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var scratch = Path.Combine(ws.StagingDir, "itm");
        var sub = a.Count > 0 ? a[0] : "status";
        if (sub is "plan" or "apply" or "undo" && a.Count < 2) return Fail($"{ItmUsage}  ({sub} needs the plugin's file name)");
        switch (sub)
        {
            case "status" or "check":
            {
                var all = ItmClean.Check(profile);
                var md = Path.Combine(ws.StateDir, "itm-check.md");
                Directory.CreateDirectory(ws.StateDir);
                AtomicFile.WriteAllText(md, ItmClean.RenderCheck(all));
                // the same as JSON for Concord Desktop's ITM card (state\itm-check.json; --json prints it instead of the lines)
                var doc = new { taken = DateTime.Now.ToString("s"), note = ItmClean.Note, copies = all };
                Json.Write(Path.Combine(ws.StateDir, "itm-check.json"), doc);
                if (o.ContainsKey("json"))
                {
                    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(doc, Json.Options));
                    return sub == "check" && all.Any(s => !s.Ok) ? 2 : 0;
                }
                Console.WriteLine($"ITM cleaned copies: {all.Count}, {all.Count(s => !s.Ok)} to look at");
                foreach (var s in all)
                {
                    Console.WriteLine($"  {s.Plugin}: {s.State}");
                    if (sub == "check" || !s.Ok) foreach (var l in s.Lines) Console.WriteLine($"    {l}");
                }
                if (all.Count == 0) Console.WriteLine($"  none yet - concord itm plan PLUGIN shows what a clean would remove ({ItmClean.Note})");
                Console.WriteLine($"-> {md}");
                return sub == "check" && all.Any(s => !s.Ok) ? 2 : 0;
            }
            case "plan":
            {
                var (cleaner, tool) = ItmCleaner(inst, o);
                var p = ItmClean.Plan(profile, a[1], scratch, cleaner, tool);
                Console.Write(p.Text);
                if (cleaner == null && p.Original != null) Console.WriteLine("  (xEdit not found: --xedit PATH, CONCORD_XEDIT, or add SSEEdit to MO2's programs)");
                return p.Problems.Count > 0 ? 1 : 0;
            }
            case "apply":
            {
                var (cleaner, tool) = ItmCleaner(inst, o);
                if (cleaner == null)
                    return Fail("xEdit (SSEEdit.exe) was not found - give --xedit PATH, set CONCORD_XEDIT, or add SSEEdit to MO2's programs. " +
                                "Nothing was written. " + ItmClean.Note + ".");
                if (BusyWriting("written") is { } busy) return Fail(busy);
                var r = ItmClean.Apply(profile, a[1], scratch, cleaner, DateTime.Now, tool);
                Console.Write(r.Plan.Text);
                Console.WriteLine(r.Message);
                if (r.Written && r.ModDir != null)
                {
                    // lane w021-winwrite: the cleaned copy in the ledger, its id on the last line the window reads
                    var copy = Path.Combine(r.ModDir, a[1]);
                    var entry = Ledger.Make("patch", $"ITM cleaned copy of {a[1]} in the new mod folder '{Path.GetFileName(r.ModDir)}'" +
                                                     (r.Manifest != null ? $": {r.Manifest.Removed} ITM record(s) removed, {r.Manifest.Undeleted} deleted reference(s) restored" : ""),
                        DateTime.Now, [copy], [], "ITM records cleaned on a copy (the original is not touched)", "user", null);
                    Ledger.Append(Ledger.FileFor(ws.Root), [entry]);
                    Console.WriteLine($"ledger entry {entry.Id}; undo: concord itm undo \"{a[1]}\"");
                }
                return r.Written ? 0 : 1;
            }
            case "undo":
            {
                if (BusyWriting("undone") is { } busy) return Fail(busy);
                string to;
                try { to = ItmClean.Undo(inst, a[1], Path.Combine(ws.BackupsDir, "itm"), DateTime.Now); }
                catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
                Console.WriteLine($"took the cleaned copy of {a[1]} away: its folder is kept in {to}");
                Console.WriteLine("  the original was never touched; MO2 drops the folder's line when it starts (or press F5, if it is open)");
                var entry = Ledger.Make("revert", $"undo the ITM cleaned copy of {a[1]}: its mod folder moved out of MO2's mods into {to}", DateTime.Now, [], [],
                    "undo of a Concord ITM cleaned copy", "user", to);
                Ledger.Append(Ledger.FileFor(ws.Root), [entry]);
                Console.WriteLine($"ledger entry {entry.Id}");
                return 0;
            }
            default:
                return Fail(ItmUsage);
        }
    }
}
