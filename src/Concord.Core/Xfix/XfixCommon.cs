using System.Text;
using System.Text.Json.Nodes;

namespace Concord.Core.Xfix;

/// <summary>What every xEdit port shares: the credit line, the run folder, CSV text, the generator outputs no port copies,
/// and the houseCARL manifest a patch is written from.</summary>
public static class XfixCommon
{
    /// <summary>The ports and the scripts they re-implement (no script code is shipped; the method is rebuilt on Concord's
    /// own plugin reader, with the author's permission text: "Use, edit and include these in your own tools and lists.
    /// Credit appreciated. Please don't reupload the pack as-is.").</summary>
    public static readonly Dictionary<string, (string Script, string Credit)> Ports = new(StringComparer.OrdinalIgnoreCase)
    {
        ["missing-assets"] = ("Duke - Missing Assets 1.0",
            "Method from nicktheduke's Sloppy xEdit Utility Package (Missing Assets), nexusmods.com/skyrimspecialedition/mods/197466; xEdit by ElminsterAU and the xEdit team."),
        ["stacked-duplicates"] = ("Duke - Stacked Duplicates 1.0",
            "Method from nicktheduke's Sloppy xEdit Utility Package (Stacked Duplicates), nexusmods.com/skyrimspecialedition/mods/197466; xEdit by ElminsterAU and the xEdit team."),
        ["invalid-keywords"] = ("Duke - Clean Invalid Keywords 1.0",
            "Method from nicktheduke's Sloppy xEdit Utility Package (Clean Invalid Keywords), nexusmods.com/skyrimspecialedition/mods/197466; xEdit by ElminsterAU and the xEdit team."),
        ["npc-gear-duplicates"] = ("Duke - NPC Gear Duplicates 1.0",
            "Method from nicktheduke's Sloppy xEdit Utility Package (NPC Gear Duplicates), nexusmods.com/skyrimspecialedition/mods/197466; xEdit by ElminsterAU and the xEdit team."),
        // Rob's page has no permission text: the rule is applied, no script code is used
        ["z-range"] = ("Rob's Bug Fixes - Our xEdit Scripts 2.0",
            "Rule from Rob's Bug Fixes - Our xEdit Scripts by robertgk2017, research with Kojak, nexusmods.com/skyrimspecialedition/mods/66652 (the page credits xEdit's Jonathan Ostrus and Zilav for help with the scripts)."),
    };

    /// <summary>Plugins a tool regenerates: never copied into a patch (houseCARL's "never copy generated output" list);
    /// a finding they win is reported with "rerun the generator" instead.</summary>
    public static readonly HashSet<string> GeneratedPlugins = new(StringComparer.OrdinalIgnoreCase)
    {
        "DynDOLOD.esm", "DynDOLOD.esp", "Occlusion.esp", "TES5LOD.esp", "Requiem for the Indifferent.esp", "PGPatcher.esp",
        "PG_1.esp", "Synthesis.esp",
    };

    public static bool IsGenerated(string plugin) =>
        GeneratedPlugins.Contains(plugin) || plugin.StartsWith("xLODGen", StringComparison.OrdinalIgnoreCase);

    /// <summary>The program that makes this plugin's ground from the grounds of the whole list; null for any other plugin.</summary>
    public static string? GroundTool(string plugin) =>
        plugin.Equals("Groundskeeper.esp", StringComparison.OrdinalIgnoreCase) ? "Groundskeeper" :
        plugin.StartsWith("Terrain Inspector - ", StringComparison.OrdinalIgnoreCase) ? "Terrain Inspector" : null;

    /// <summary>A generated plugin, or one whose ground is: no mod's wish, and to be made again after a change below it.</summary>
    public static bool MakesGround(string plugin) => IsGenerated(plugin) || GroundTool(plugin) != null;

    /// <summary>The patch files a port writes (and Duke's own), never read as input.</summary>
    public static bool IsPortPatch(string plugin) =>
        plugin.StartsWith("Concord - ", StringComparison.OrdinalIgnoreCase) && plugin.Contains(" Patch", StringComparison.OrdinalIgnoreCase) ||
        plugin.StartsWith("Clean Invalid Keywords Patch", StringComparison.OrdinalIgnoreCase) ||
        plugin.StartsWith("Stacked Duplicates Patch", StringComparison.OrdinalIgnoreCase) ||
        plugin.StartsWith("NPC Gear Duplicates Patch", StringComparison.OrdinalIgnoreCase);

    /// <summary>A patch file of this very port (its PatchBase, numbered or not, or Duke's own): a new patch of the port holds
    /// all of it again. The patch of another port is one whose changes a new patch must not take back.</summary>
    public static bool IsPatchOf(string plugin, string patchBase)
    {
        static string Core(string n) => n.StartsWith("Concord - ", StringComparison.OrdinalIgnoreCase) ? n[10..] : n;
        return Core(plugin).StartsWith(Core(patchBase), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Why a record is left out that the active patch of another port changes too.</summary>
    public static string TakesBack(string patch) =>
        $"{patch} changes the same record: a second patch would take that change back. Keep the patch that matters more, or make the other edit by hand";

    /// <summary>A CSV field the way Duke's scripts write it: in double quotes, a double quote inside turned into a single one.</summary>
    public static string Csv(string s) => "\"" + s.Replace('"', '\'') + "\"";

    /// <summary>A new run folder under root: root\&lt;port&gt;\&lt;yyyyMMdd-HHmmss&gt;.</summary>
    public static string RunDir(string root, string port)
    {
        var d = Path.Combine(root, port, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(d);
        return d;
    }

    public static void WriteLines(string path, IEnumerable<string> lines) =>
        Util.AtomicFile.WriteAllText(path, string.Join("\r\n", lines) + "\r\n");

    /// <summary>A patch's edits split so that no part needs more than maxMasters masters, the way Duke starts "Patch 2"
    /// at 250: each edit carries the plugins it needs (the winner and the winner's masters). Order is kept.</summary>
    public static List<List<T>> SplitByMasters<T>(IEnumerable<(T Edit, IReadOnlyCollection<string> Masters)> edits, int maxMasters = 250)
    {
        var parts = new List<List<T>>();
        var cur = new List<T>();
        var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (edit, masters) in edits)
        {
            var add = masters.Count(m => !have.Contains(m));
            if (cur.Count > 0 && have.Count + add > maxMasters)
            {
                parts.Add(cur);
                cur = [];
                have.Clear();
            }
            cur.Add(edit);
            foreach (var m in masters) have.Add(m);
        }
        if (cur.Count > 0) parts.Add(cur);
        return parts;
    }

    /// <summary>Writes the houseCARL edit manifest of each patch part (ops for housecarl_apply) beside the report:
    /// "&lt;Patch&gt;.ops.json", "&lt;Patch&gt; 2.ops.json"... Returns (patch name, file) per part.</summary>
    public static List<(string Patch, string File)> WriteOps(string dir, string patchBase, List<List<JsonObject>> parts)
    {
        var files = new List<(string, string)>();
        for (var i = 0; i < parts.Count; i++)
        {
            var name = i == 0 ? patchBase : $"{patchBase} {i + 1}";
            var file = Path.Combine(dir, name + ".ops.json");
            var arr = new JsonArray(parts[i].Select(o => (JsonNode)o.DeepClone()).ToArray());
            Util.AtomicFile.WriteAllText(file, arr.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            files.Add((name, file));
        }
        return files;
    }

    /// <summary>Hands each manifest to houseCARL (housecarl_apply ops=@file patch=name): houseCARL writes a NEW plugin into a
    /// NEW mod folder of the instance it serves, which loads last and does nothing until it is enabled in MO2. dryRun:
    /// houseCARL checks every edit and writes nothing. Returns houseCARL's answer per part.</summary>
    public static List<string> Apply(List<(string Patch, string File)> manifests, bool dryRun, TimeSpan timeout)
    {
        var answers = new List<string>();
        HouseCarl.HouseCarlClient? hc = null;
        try
        {
            foreach (var (patch, file) in manifests)
                answers.Add(HouseCarl.HouseCarlClient.CallFresh(ref hc, "housecarl_apply", new JsonObject
                {
                    ["ops"] = "@" + Path.GetFullPath(file), ["patch"] = patch, ["dry_run"] = dryRun, ["max_chars"] = 4000,
                }, timeout, $"{patch} ({(dryRun ? "dry run" : "write")})"));
        }
        finally { hc?.Dispose(); }
        return answers;
    }

    /// <summary>The header every report starts with: what ran, on what, and whose method it is.</summary>
    public static string Header(string port, string title, string profile, int plugins)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {title} (concord xfix {port})");
        sb.AppendLine();
        sb.AppendLine($"Profile: {profile}, {plugins:N0} active plugins. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        sb.AppendLine();
        sb.AppendLine($"Credit: {Ports[port].Credit}");
        sb.AppendLine();
        return sb.ToString();
    }
}
