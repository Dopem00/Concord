using Concord.Core.Extract;
using Concord.Core.Vfs;

namespace Concord.Core.Deps;

/// <summary>An "unlinked" script (it names a script type nothing in the load order provides), judged by how it can run.
/// Verdict, worst first:
///   broken          attached to a record, and its PARENT is missing: the game cannot load it at all, so the records it is
///                   attached to lose it (errors in the Papyrus log, the feature silently does nothing)
///   broken-if-used  parent missing, not attached, but other scripts use it: fails when they do
///   partial         attached; it loads, but calls into the missing types fail when reached, and no plugin check was found
///   guarded         as partial, but the script checks for a plugin or SKSE DLL at runtime (GetModByName("OStim.esp"),
///                   SKSE.GetPluginVersion("X"), ...) or names a plugin file: it very likely uses the missing types only
///                   when that mod is installed - normal compatibility code
///   called-only     not attached; other scripts use it, so it only runs when they call it
///   inert           not attached and nothing uses it: optional compatibility code for a mod you do not have. Also a quest
///                   script written for a mod that is not there (see AddOnFor): the quest does nothing, and nothing needs it
/// The verdict is a static reading. "guarded" in particular is inferred from the checks a script makes, not proven from
/// its control flow; "partial" scripts may still guard through a config toggle or another script.</summary>
public sealed record UnlinkedScript(string Script, string Mod, List<string> Missing, bool MissingParent, string Verdict,
    string Why, List<string> AttachedTo, List<string> UsedBy, List<string> PluginNames);

public static class ScriptClassifier
{
    /// <summary>How the reason of an add-on for a mod that is not there begins (<see cref="AddOnFor"/>).</summary>
    public const string AddOn = "not used: an add-on for a mod you do not have";

    public static readonly string[] VerdictOrder = ["broken", "broken-if-used", "partial", "guarded", "called-only", "inert"];

    /// <summary>Runtime presence checks a script makes: calls such as SKSE.GetPluginVersion("X"), Game.GetModByName("X.esp"),
    /// Game.IsPluginInstalled, Game.GetFormFromFile(id, "X.esp") with a literal name, plus any plugin filename it mentions.</summary>
    private static readonly HashSet<string> CheckFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "GetPluginVersion", "GetModByName", "IsPluginInstalled", "GetFormFromFile", "GetModIndex", "GetLightModByName",
        "IsModLoaded", "IsPluginLoaded", "GetFormFromString",
    };

    private static List<string> Checks(Formats.PexScript? s)
    {
        if (s == null) return [];
        var found = new List<string>();
        foreach (var c in s.Calls.Where(c => CheckFunctions.Contains(c.Function)))
            foreach (var a in c.Args)
                if (a.AsString is { Length: > 0 } name) found.Add($"{c.Function}({name})");
        found.AddRange(s.Strings.Where(x => x.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
            x.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)));
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>How the scripts of the mod a missing parent belongs to begin ("harvest_" of harvest_QuestTemplate), when the
    /// script is an add-on for a mod that is not there. That holds when no script of the whole list begins that way (a file
    /// lost from an installed mod has neighbours), when it is attached to quests only and no script uses it, and when the
    /// other scripts of its own mod do without that mod. Null = it may be missed.</summary>
    private static string? AddOnFor(ScriptSummary s, List<ScriptAttachment> attached, bool used, IReadOnlyList<ScriptSummary> scripts)
    {
        if (used || s.Parent is not { } parent || parent.IndexOf('_') is not (>= 4 and var cut) || attached.Any(a => a.Type != "Quest" || a.How != "script")) return null;
        var begins = parent[..(cut + 1)];
        bool Its(string? name) => name?.StartsWith(begins, StringComparison.OrdinalIgnoreCase) == true;
        var others = scripts.Where(x => x.Layer.Equals(s.Layer, StringComparison.OrdinalIgnoreCase) && x != s).ToList();
        return others.Count > 0 && !others.Any(x => Its(x.Parent) || x.Needs.Any(Its)) && !scripts.Any(x => Its(x.Name)) ? begins : null;
    }

    public static List<UnlinkedScript> Classify(IReadOnlyList<ScriptSummary> scripts, IReadOnlyList<ScriptAttachment> attachments,
        ScriptStore store)
    {
        var attachedTo = attachments.GroupBy(a => a.Script, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(a => $"{a.Type} {a.EditorId ?? a.FormId} [{a.Plugin}] ({a.How})").Distinct().ToList(),
                StringComparer.OrdinalIgnoreCase);
        var attachmentsOf = attachments.ToLookup(a => a.Script, StringComparer.OrdinalIgnoreCase);
        var usedBy = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in scripts)
            foreach (var n in s.Needs.Append(s.Parent ?? ""))
                if (n.Length > 0 && !n.Equals(s.Name, StringComparison.OrdinalIgnoreCase))
                    (usedBy.TryGetValue(n, out var l) ? l : usedBy[n] = []).Add(s.Name);

        var result = new List<UnlinkedScript>();
        foreach (var s in scripts)
        {
            var missing = s.Needs.Where(n => !store.Exists(n)).ToList();
            if (missing.Count == 0) continue;
            var missingParent = s.Parent != null && !store.Exists(s.Parent);
            var att = attachedTo.GetValueOrDefault(s.Name) ?? [];
            var users = (usedBy.GetValueOrDefault(s.Name) ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var pluginNames = Checks(store.Get(s.Name));
            var miss = string.Join(", ", missing);
            var addOn = missingParent && att.Count > 0 && !store.HasSource(s.Parent!) ? AddOnFor(s, attachmentsOf[s.Name].ToList(), users.Count > 0, scripts) : null;
            var (verdict, why) = addOn != null
                ? ("inert", $"{AddOn}. Its parent {s.Parent} is missing, and so is every other script whose name begins with {addOn}. " +
                            $"The quest it is on does nothing without that mod, and no other script needs it. Does the page of {s.Layer} list a mod you do not have as required? Then install that mod")
                : (missingParent, att.Count > 0, users.Count > 0, pluginNames.Count > 0) switch
            {
                (true, true, _, _) => ("broken", $"attached to {att.Count} record(s) but its parent {s.Parent} is missing; the game cannot load it"),
                (true, false, true, _) => ("broken-if-used", $"parent {s.Parent} is missing; fails when one of {users.Count} script(s) uses it"),
                (true, false, false, _) => ("inert", $"parent {s.Parent} is missing, but it is not attached and nothing uses it"),
                (false, true, _, false) => ("partial", $"attached; calls into {miss} fail when reached; no plugin check found"),
                (false, true, _, true) => ("guarded", $"attached; checks {string.Join(", ", pluginNames)} at runtime, so it most likely uses {miss} only when that mod is installed"),
                (false, false, true, _) => ("called-only", $"not attached; runs only when one of {users.Count} script(s) calls it"),
                _ => ("inert", "not attached and nothing uses it: optional compatibility code"),
            };
            result.Add(new UnlinkedScript(s.Name, s.Layer, missing, missingParent, verdict, why, att, users, pluginNames));
        }
        return result.OrderBy(u => Array.IndexOf(VerdictOrder, u.Verdict)).ThenBy(u => u.Mod, StringComparer.OrdinalIgnoreCase)
            .ThenBy(u => u.Script, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
