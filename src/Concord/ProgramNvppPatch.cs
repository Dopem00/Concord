using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Navmesh.NaviPatch;

namespace Concord.Cli;

/// <summary>concord navmesh nvpp check | patch | verify: the Navmesh Doctor's NAVI / NVPP patch (ROADMAP 2.10). Reads the
/// plugin files named, needs no workspace, writes only the new patch file named by --out.</summary>
public static partial class Program
{
    internal const string NavmeshUsage =
        "  navmesh nvpp check --plugins \"C:\\...\\A.esm,C:\\...\\B.esp\" [--json]   the NAVI record (NVER, NVMI navmesh info, NVPP preferred pathing)\n" +
        "                 across these plugins in load order: missing / stale / duplicate NVMI, wrong cells, dangling NVPP hubs and paths\n" +
        "  navmesh nvpp patch --plugins \"C:\\...\\A.esm,C:\\...\\B.esp\" --out PATCH.esp [--dry-run] [--esl] [--json]   one new override plugin with the\n" +
        "                 merged, repaired NAVI (minimal masters), verified from disk after writing; never over an existing file\n" +
        "  navmesh nvpp verify --patch PATCH.esp [--plugins \"C:\\...\\A.esm,C:\\...\\B.esp\"] [--json]   re-read a patch: sizes, framing byte for byte,\n" +
        "                 NVER, duplicates, dangling references; with --plugins every winning navmesh accounted for; exit 0 verified, 1 not\n";

    private static readonly JsonSerializerOptions NaviJsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static int RunNavmeshNvpp(List<string> a, Dictionary<string, string> o)
    {
        if (a is not ["nvpp", var verb] || verb is not ("check" or "patch" or "verify"))
            return Fail("usage: concord navmesh nvpp check|patch|verify ... ('concord help navmesh' shows each)");
        var json = o.ContainsKey("json");
        List<NaviPlugin>? plugins = null;
        if (o.GetValueOrDefault("plugins") is { } list)
        {
            var paths = list.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (paths.Count == 0) return Fail("--plugins names no plugin");
            foreach (var p in paths.Where(p => !File.Exists(p))) return Fail($"no such plugin file: {p}");
            var dup = paths.GroupBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup != null) return Fail($"{dup.Key} is named twice in --plugins");
            plugins = paths.Select(NaviPlugin.Read).ToList();
        }
        switch (verb)
        {
            case "check":
            {
                if (plugins == null) return Fail("usage: concord navmesh nvpp check --plugins \"C:\\...\\A.esm,C:\\...\\B.esp\" [--json]");
                var an = NaviAnalysis.Run(plugins);
                if (json) Console.WriteLine(NaviJson.Check(an).ToJsonString(NaviJsonOptions));
                else
                {
                    Console.WriteLine($"NAVI across {plugins.Count} plugin(s): {string.Join(", ", plugins.Select(p => p.Name))}");
                    Console.WriteLine($"  NAVI winner: {(an.NaviWinner is { } nw ? plugins[nw].Name : "none")}; NVPP winner: {(an.NvppWinner is { } pw ? plugins[pw].Name : "none")}");
                    Console.WriteLine($"  navmeshes: {an.NavmWin.Count(x => !x.Value.M.Deleted)} live, {an.NavmWin.Count(x => x.Value.M.Deleted)} deleted; NVMI winners: {an.NvmiWin.Count}");
                    Console.WriteLine(an.Defects.Count == 0 ? "  no defects found" : $"  defects found: {an.Defects.Count}");
                    foreach (var d in an.Defects)
                        Console.WriteLine($"    [{d.Code}] {(d.Plugin.Length > 0 ? d.Plugin + ": " : "")}{d.What} -> a patch: {d.Fix}");
                    if (an.Defects.Count > 0) Console.WriteLine("  concord navmesh nvpp patch --plugins ... --out PATCH.esp --dry-run shows the patch without writing it");
                }
                return an.Defects.Count == 0 ? 0 : 2;
            }
            case "patch":
            {
                if (plugins == null || o.GetValueOrDefault("out") is not { } outPath || outPath == "true")
                    return Fail("usage: concord navmesh nvpp patch --plugins \"C:\\...\\A.esm,C:\\...\\B.esp\" --out PATCH.esp [--dry-run] [--esl] [--json]");
                var dry = o.ContainsKey("dry-run");
                var an = NaviAnalysis.Run(plugins);
                if (NaviPatchWriter.Refusal(outPath, an) is { } why) return Fail(why);
                var plan = NaviPatchBuilder.Build(an, o.ContainsKey("esl") || outPath.EndsWith(".esl", StringComparison.OrdinalIgnoreCase));
                var bytes = plan.Encode();
                NaviVerifyResult? v = null;
                if (!dry)
                {
                    NaviPatchWriter.Write(outPath, bytes);
                    v = NaviVerifier.Verify(outPath, plugins);
                }
                if (json)
                {
                    var j = NaviJson.Plan(plan, Path.GetFullPath(outPath), dry, bytes.Length);
                    if (v != null) j["verify"] = v.Json();
                    Console.WriteLine(j.ToJsonString(NaviJsonOptions));
                }
                else
                {
                    foreach (var l in plan.Preview(Path.GetFullPath(outPath), dry, bytes.Length)) Console.WriteLine(l);
                    if (v != null) foreach (var l in v.Lines()) Console.WriteLine("  " + l);
                }
                if (v is { Ok: false })
                {
                    Console.Error.WriteLine($"error: the patch written to {outPath} did not verify (problems above); do not load it");
                    return 1;
                }
                return 0;
            }
            default:
            {
                if (o.GetValueOrDefault("patch") is not { } patch || patch == "true")
                    return Fail("usage: concord navmesh nvpp verify --patch PATCH.esp [--plugins \"C:\\...\\A.esm,C:\\...\\B.esp\"] [--json]");
                if (!File.Exists(patch)) return Fail($"no such file: {patch}");
                var v = NaviVerifier.Verify(patch, plugins);
                if (json) Console.WriteLine(v.Json().ToJsonString(NaviJsonOptions));
                else foreach (var l in v.Lines()) Console.WriteLine(l);
                return v.Ok ? 0 : 1;
            }
        }
    }
}
