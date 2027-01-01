using System.Text.Json;

namespace Concord.Core.Extract;

/// <summary>Animation content a mod ships:
///  - FNIS lists, with Pandora's own registration rule applied (so Concord predicts Pandora's "FAILED" warnings);
///  - OAR submods (OpenAnimationReplacer\...\config.json, user.json wins over it): name and priority;
///  - DAR folders (DynamicAnimationReplacer\_CustomConditions\&lt;priority&gt;\_conditions.txt).</summary>
public static class AnimationExtractor
{
    private static readonly HashSet<string> FnisTypes = new(StringComparer.OrdinalIgnoreCase)
        { "b", "s", "so", "fu", "fuo", "+", "o", "ofa", "pa", "km", "ch", "sg", "aa", "t", "md" };

    public static IEnumerable<AnimationSet> Extract(IReadOnlyList<OwnFile> files, ExtractContext ctx)
    {
        foreach (var f in files)
        {
            var name = Path.GetFileName(f.Rel);
            if (name.StartsWith("fnis_") && name.EndsWith("_list.txt") && f.Rel.Contains("/animations/"))
                yield return FnisList(f, name, ctx);
            else if (f.Rel.Contains("/openanimationreplacer/") && name is "config.json" or "user.json")
            {
                var dir = f.Rel[..^name.Length];
                var hkx = files.Count(x => x.Rel.StartsWith(dir) && x.Rel.EndsWith(".hkx"));
                string detail;
                try
                {
                    using var doc = JsonDocument.Parse(ExtractContext.ReadText(f.Full),
                        new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    var r = doc.RootElement;
                    var n = r.TryGetProperty("name", out var nv) ? nv.ToString() : null;
                    var p = r.TryGetProperty("priority", out var pv) ? pv.ToString() : null;
                    detail = $"{name}: name={n} priority={p}";
                }
                catch (Exception) { detail = $"{name}: unreadable"; }
                yield return new AnimationSet("oar", f.Rel, hkx, null, detail);
            }
            else if (f.Rel.Contains("/dynamicanimationreplacer/") && name == "_conditions.txt")
            {
                var dir = f.Rel[..^name.Length];
                yield return new AnimationSet("dar", f.Rel, files.Count(x => x.Rel.StartsWith(dir) && x.Rel.EndsWith(".hkx")), null, null);
            }
        }
    }

    /// <summary>Pandora (FNISParser.cs) scans only folders DIRECTLY under &lt;actor&gt;/animations/.
    /// Humanoid: FNIS_&lt;mod&gt;_List.txt + &lt;actor&gt;/behaviors/FNIS_&lt;mod&gt;_Behavior.hkx.
    /// Creature: per behavior project (each "behaviors*" folder of the actor), it tries the creature name = the actor
    /// folder name (e.g. "canine"), then the project name (e.g. "wolf", "dog"): FNIS_&lt;mod&gt;_&lt;creature&gt;_List.txt
    /// must exist and FNIS_&lt;creature&gt;_Behavior.hkx or FNIS_&lt;mod&gt;_&lt;creature&gt;_Behavior.hkx must be in that
    /// project's behaviors folder. A folder that fails a project is skipped there (Pandora logs "FAILED").</summary>
    private static AnimationSet FnisList(OwnFile f, string name, ExtractContext ctx)
    {
        var animIdx = f.Rel.IndexOf("/animations/", StringComparison.Ordinal);
        var actorRoot = f.Rel[..animIdx];
        var below = f.Rel[(animIdx + "/animations/".Length)..].Split('/');
        var folder = below[0];
        var entries = CountEntries(f.Full);
        if (below.Length != 2)
            return new AnimationSet("fnis", f.Rel, entries, null, "nested folder: Pandora never reads this list");

        var animDir = $"{actorRoot}/animations/{folder}/";
        bool ListExists(string creature) =>
            ctx.Data.Files.ContainsKey(animDir + (creature.Length == 0 ? $"fnis_{folder}_list.txt" : $"fnis_{folder}_{creature}_list.txt"));

        if (actorRoot.EndsWith("/character") || actorRoot.EndsWith("/_1stperson"))
        {
            if (name != $"fnis_{folder}_list.txt")
                return new AnimationSet("fnis", f.Rel, entries, null, "list name does not match its folder: Pandora skips it");
            var ok = ctx.Data.Files.ContainsKey($"{actorRoot}/behaviors/fnis_{folder}_behavior.hkx");
            return new AnimationSet("fnis", f.Rel, entries, ok, ok ? null : "no FNIS behavior file: Pandora will skip this list");
        }

        var actorName = actorRoot[(actorRoot.LastIndexOf('/') + 1)..];
        var projects = ctx.BehaviorProjects(actorRoot);
        var failed = new List<string>();
        foreach (var (behaviorDir, projectName) in projects)
        {
            var success = false;
            foreach (var creature in new[] { actorName, projectName }.Where(c => !string.IsNullOrEmpty(c)).Distinct())
            {
                if (!ListExists(creature)) continue;
                if (ctx.Data.Files.ContainsKey($"{behaviorDir}/fnis_{creature}_behavior.hkx") ||
                    ctx.Data.Files.ContainsKey($"{behaviorDir}/fnis_{folder}_{creature}_behavior.hkx"))
                {
                    success = true;
                    break;
                }
            }
            if (!success) failed.Add(projectName.Length > 0 ? projectName : behaviorDir);
        }
        // is THIS list file the one a project uses? (canine lists are unused when wolf/dog lists exist)
        var middle = name.StartsWith($"fnis_{folder}_") && name.Length > $"fnis_{folder}_".Length + "_list.txt".Length
            ? name[$"fnis_{folder}_".Length..^"_list.txt".Length] : null;
        var used = middle != null && projects.Any(p => middle == actorName || middle == p.ProjectName);
        string? detail = null;
        if (failed.Count > 0) detail = $"Pandora skips folder '{folder}' for: {string.Join(", ", failed)}";
        else if (!used) detail = "unused list (another list of this folder is the one Pandora reads)";
        return new AnimationSet("fnis", f.Rel, entries, failed.Count < projects.Count, detail);
    }

    private static int CountEntries(string path)
    {
        var n = 0;
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                var t = line.TrimStart();
                if (t.Length == 0 || t[0] is '\'' or ';') continue;
                if (FnisTypes.Contains(t.Split(' ', '\t')[0])) n++;
            }
        }
        catch (IOException) { }
        return n;
    }
}

/// <summary>Runtime distributors: SPID (*_DISTR.ini), KID (*_KID.ini), Base Object Swapper (*_SWAP.ini),
/// FormList Manipulator (*_FLM.ini), SkyPatcher (SKSE\Plugins\SkyPatcher\**.ini). Line counts only in M1.</summary>
public static class DistributorExtractor
{
    public static IEnumerable<DistributorFile> Extract(string mod, IReadOnlyList<OwnFile> files, ExtractContext ctx)
    {
        foreach (var f in files.Where(f => f.Rel.EndsWith(".ini")))
        {
            string? kind = null;
            if (!f.Rel.Contains('/'))
            {
                if (f.Rel.EndsWith("_distr.ini")) kind = "spid";
                else if (f.Rel.EndsWith("_kid.ini")) kind = "kid";
                else if (f.Rel.EndsWith("_swap.ini")) kind = "bos";
                else if (f.Rel.EndsWith("_flm.ini")) kind = "flm";
            }
            else if (f.Rel.StartsWith("skse/plugins/skypatcher/")) kind = "skypatcher";
            if (kind == null) continue;
            var lines = 0;
            try
            {
                foreach (var l in File.ReadLines(f.Full))
                {
                    var t = l.Trim();
                    if (t.Length > 0 && t[0] is not (';' or '#' or '[')) lines++;
                }
            }
            catch (IOException) { }
            yield return new DistributorFile(kind, f.Rel, lines, ctx.Wins(mod, f.Rel));
        }
    }
}
