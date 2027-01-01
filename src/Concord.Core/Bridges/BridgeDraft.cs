using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Map;

namespace Concord.Core.Bridges;

/// <summary>A feature a job decision switches off or hands off whose own random roll stops firing - the "no feature left
/// behind" rule (D29) wants a bridge so the AI can start it instead.</summary>
public sealed record BridgeNeed(string Job, string Mod, string Feature, string Action, string Why);

/// <summary>Bridge drafts by code (stage S9), facts only: a spec skeleton per feature left behind, with what the compiled
/// code and the records say - the target plugin, the job and the roll that no longer fires, the function that roll ran
/// with its exact signature and the quest whose script holds it, the parameters by name and type, and as alternatives the
/// mod events the mod listens to and its quest stages that run code. What needs judgement - the title, the action's name
/// and description, when the AI may use it (guards, eligibility, unless), how each parameter maps (speaker, player, a
/// parameter), the event string and the test - is left TODO for Claude, so no suggestion anchors it; 'bridge check'
/// refuses a spec with TODO left.</summary>
public static class BridgeDrafts
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private static readonly Regex LogName = new(@"(?i)(log|trace|debug|print|notify)", RegexOptions.Compiled);

    /// <summary>Every feature a stored job decision switches off or hands off whose map shows a random trigger.</summary>
    public static List<BridgeNeed> Needs(Work.Workspace ws, MapContext ctx)
    {
        var list = new List<BridgeNeed>();
        var seen = new HashSet<string>(Cmp);   // one draft per feature, also when two job decisions switch it off
        var dir = Path.Combine(ws.DecisionsDir, "jobs");
        if (!Directory.Exists(dir)) return list;
        foreach (var path in Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal))
        {
            if (Util.Json.Read<JobDecision>(path) is not { } jd) continue;
            foreach (var o in jd.Others.Where(o => o.Action is "off" or "handoff"))
            {
                var (map, _) = FeatureMaps.Load(ctx, o.Mod);
                var f = map?.Features.FirstOrDefault(x => x.Id == o.Feature);
                if (f == null || !f.Triggers.Any(t => t.Kind.Equals("random", StringComparison.OrdinalIgnoreCase)) || !seen.Add(o.Mod + "|" + o.Feature)) continue;
                var owners = string.Join(", ", jd.Owners.Select(x => x.Mod));
                list.Add(new BridgeNeed(jd.Job, o.Mod, o.Feature, o.Action,
                    $"job {jd.Job} (owner {owners}): {o.Mod}'s '{f.Name}' is {(o.Action == "off" ? "switched off" : "handed off")}, so its own random roll no longer starts it - the AI decides when (rule D29)"));
            }
        }
        return list;
    }

    /// <summary>The draft spec for one need: its id and YAML text.</summary>
    public static (string Id, string Yaml) Draft(MapContext ctx, BridgeNeed need, Lazy<McmLinks> links, Lazy<List<InGameMenu>> ingame)
    {
        var (map, _) = FeatureMaps.Load(ctx, need.Mod);
        var f = map!.Features.First(x => x.Id == need.Feature);
        var plugin = PluginOf(ctx, need.Mod) ?? "TODO.esp";
        var slug = Regex.Replace(Path.GetFileNameWithoutExtension(plugin).ToLowerInvariant(), "[^a-z0-9]+", "").TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (slug.Length > 16) slug = slug[..16];
        var id = $"{(slug.Length > 0 ? slug : "mod")}.{Regex.Replace(need.Feature.ToLowerInvariant(), "[^a-z0-9_]+", "_")}";
        var t = FeatureDrafts.Table(ctx, need.Mod, links, ingame);
        // the settings of the feature, the rolls they decide, the functions those rolls run
        var settings = f.Controls.Concat(f.Triggers.SelectMany(x => x.Controls)).Select(c => JobSwitches.SettingOf(t, c)?.Id).OfType<string>().ToHashSet(Cmp);
        var rolls = t.Rolls.Where(r => r.Gates.Concat(r.TestGates ?? []).Concat(r.Chances).Any(x => x.Settings.Any(settings.Contains))).ToList();
        var scripts = (ctx.FilesByMod.GetValueOrDefault(need.Mod) ?? []).Where(x => x.Wins && ModProfiler.Category(x.Rel) == "script")
            .Select(x => ctx.Scripts.Get(x.Rel[8..^4])).OfType<Concord.Core.Formats.PexScript>().ToList();
        var entries = new List<(string Script, Concord.Core.Formats.PexFunction Fn, string Roll)>();
        foreach (var r in rolls)
        {
            var host = r.Where.Split('.')[0];
            foreach (var fn in r.Does)
            {
                var s = scripts.FirstOrDefault(x => x.Name.Equals(host, StringComparison.OrdinalIgnoreCase) && x.Functions.Any(y => y.Name.Equals(fn, StringComparison.OrdinalIgnoreCase)))
                        ?? (scripts.Where(x => x.Functions.Any(y => y.Name.Equals(fn, StringComparison.OrdinalIgnoreCase) && y.State is null or "")).ToList() is [var only] ? only : null);
                var pf = s?.Functions.FirstOrDefault(y => y.Name.Equals(fn, StringComparison.OrdinalIgnoreCase) && y.State is null or "");
                if (s == null || pf == null || entries.Any(e => e.Script == s.Name && e.Fn.Name == pf.Name)) continue;
                // a logging helper is no entry point: it sets nothing and calls nothing but traces
                var eff = s.FunctionEffects.GetValueOrDefault($"{s.Name}.{pf.Name}".ToLowerInvariant());
                if (LogName.IsMatch(pf.Name) || eff is { Other: false, Chatter: false, Calls.Count: 0 }) continue;
                entries.Add((s.Name, pf, r.Id));
            }
        }
        // where the script runs: on a quest ("quest:<EditorID>"), or on one of a quest's aliases (the alias name is not in
        // the records read: 'on' stays TODO with the quest named)
        var attached = ctx.Attachments.Where(a => a.Type == "Quest" && a.EditorId != null).ToList();
        string? QuestOf(string script) => attached.FirstOrDefault(a => a.Script.Equals(script, StringComparison.OrdinalIgnoreCase) && a.How == "script")?.EditorId;
        string? AliasQuestOf(string script) => attached.FirstOrDefault(a => a.Script.Equals(script, StringComparison.OrdinalIgnoreCase) && a.How == "alias")?.EditorId;
        var rollScripts = rolls.Select(r => r.Where.Split('.')[0]).ToHashSet(Cmp);
        var listens = t.Actions.Where(a => a.Kind == "listens").OrderBy(a => rollScripts.Any(rs => (a.Detail ?? "").StartsWith(rs + ".", StringComparison.OrdinalIgnoreCase)) ? 0 : 1).ToList();
        var stages = t.Actions.Where(a => a.Kind == "quest_stage").ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"# DRAFT by 'concord bridge draft' {DateTime.Now:yyyy-MM-dd HH:mm} - facts from the compiled code and the records only.");
        sb.AppendLine("# Write every TODO (no suggestion is given, so judge each from the feature and the mod), keep or change the facts,");
        sb.AppendLine("# then save it as decisions\\bridges\\<id>.yaml and run 'concord bridge check'. A spec with TODO left is refused.");
        sb.AppendLine($"id: {id}");
        sb.AppendLine("title: TODO");
        sb.AppendLine($"plugin: {plugin}");
        sb.AppendLine($"feature: {need.Feature}");
        sb.AppendLine($"job: {need.Job}");
        sb.AppendLine($"why: >-\n  {need.Why}. Feature: {Line(f.What)}");
        sb.AppendLine("version: 1.0.0");
        sb.AppendLine("author: Concord");
        sb.AppendLine("requires:");
        var quests = entries.Select(e => QuestOf(e.Script)).OfType<string>().Distinct(Cmp).ToList();
        sb.AppendLine($"  quests: [{string.Join(", ", quests)}]");
        sb.AppendLine("  functions:");
        foreach (var e in entries)
            sb.AppendLine($"    - \"{e.Script}.{e.Fn.Name}({string.Join(", ", e.Fn.Params.Select(p => p.Type))}) -> {e.Fn.Returns}\"");
        if (entries.Count == 0) sb.AppendLine("    []  # no function found that the feature's rolls run - pick an entry point below");
        sb.AppendLine("  events_listened: []");
        sb.AppendLine("# Entry points the code found:");
        foreach (var r in rolls)
        {
            // a roll inside a mod event's handler: sending that event runs the code the roll guarded
            var handlerOf = listens.FirstOrDefault(l => (l.Detail ?? "").StartsWith(r.Where.Split('.')[0] + "." + r.Where.Split('.').Last() + "(", StringComparison.OrdinalIgnoreCase));
            sb.AppendLine($"#   roll {r.Id} at {r.Where}: {r.Roll}, runs {string.Join(", ", r.Does.DefaultIfEmpty("nothing traced"))}" +
                          (handlerOf != null ? $" - inside the handler of mod event {handlerOf.Target}" : ""));
        }
        foreach (var e in entries)
            sb.AppendLine($"#   function {e.Script}.{e.Fn.Name}({string.Join(", ", e.Fn.Params.Select(p => p.Type + " " + p.Name))}) -> {e.Fn.Returns}" +
                          $"{(e.Fn.Global ? " (Global)" : "")}; {(QuestOf(e.Script) is { } eq ? "script on quest " + eq : AliasQuestOf(e.Script) is { } aq ? "script on an alias of quest " + aq : "not on a quest (a magic effect or a reference): set 'on' by hand")}; the roll {e.Roll} ran it");
        foreach (var l in listens.Take(12)) sb.AppendLine($"#   mod event {l.Target} -> {l.Detail}{(l.Value != null ? " (" + l.Value + ")" : "")}");
        foreach (var s in stages.Take(12)) sb.AppendLine($"#   quest stage {s.Target} {s.Value}: {s.Detail}");
        sb.AppendLine("# Guard presets (rules\\bridge-guards.yaml): alive, not_in_combat, player_not_in_combat, no_sexlab_scene, player_free, no_scene");
        sb.AppendLine("actions:");
        sb.AppendLine("  - name: TODO");
        sb.AppendLine("    description: TODO");
        sb.AppendLine("    priority: 5");
        sb.AppendLine("    guards: []  # TODO: choose from the presets above");
        var first = entries.FirstOrDefault();
        if (first.Fn != null)
        {
            if (first.Fn.Params.Count > 0)
            {
                sb.AppendLine("    params:  # TODO: describe each; an actor the model names is type actor - or map it to speaker / player in 'args' and drop it here");
                foreach (var p in first.Fn.Params)
                    sb.AppendLine($"      - {{ name: {p.Name}, type: {ParamType(p.Type)}, description: \"TODO{(ParamType(p.Type) == "string" && !p.Type.Equals("string", StringComparison.OrdinalIgnoreCase) ? $" (the function takes a {p.Type}: pass it as a form step or drop it)" : "")}\" }}");
            }
            sb.AppendLine("    do:");
            sb.AppendLine($"      - call: {{ script: {first.Script}, function: {first.Fn.Name}, on: \"{(QuestOf(first.Script) is { } q ? "quest:" + q : AliasQuestOf(first.Script) is { } aq2 ? "alias:" + aq2 + "/TODO" : "TODO")}\", " +
                          $"args: [{string.Join(", ", first.Fn.Params.Select(p => p.Name))}] }}  # TODO: map each argument (speaker | player | a param | a value)");
        }
        else sb.AppendLine("    do: []  # TODO: a call, mod_event or set_stage from the entry points above");
        sb.AppendLine("    event_string: TODO");
        sb.AppendLine("test: TODO");
        return (id, sb.ToString());
    }

    /// <summary>The plugin a draft for the mod targets (the first by name) - also what 'bridge draft' compares existing
    /// specs with.</summary>
    public static string? PluginOf(MapContext ctx, string mod) => ctx.PluginsOf(mod).OrderBy(p => p, Cmp).FirstOrDefault();

    private static readonly Regex TodoWord = new(@"\bTODO\b", RegexOptions.Compiled);

    /// <summary>Whether a spec still has a TODO in its values. YAML comments do not count: the draft's own notes say TODO
    /// and may stay once every value is written.</summary>
    public static bool HasTodo(string yaml)
    {
        foreach (var raw in yaml.Split('\n'))
        {
            var line = raw;
            var quote = '\0';
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                // a quote opens a quoted value only where a value starts (an apostrophe inside a word does not)
                if (c is '"' or '\'' && (i == 0 || line[i - 1] is ' ' or '\t' or ':' or '[' or '{' or ',')) quote = c;
                else if (c == '#' && (i == 0 || line[i - 1] is ' ' or '\t')) { line = line[..i]; break; }
            }
            if (TodoWord.IsMatch(line)) return true;
        }
        return false;
    }

    private static string ParamType(string papyrus) => papyrus.ToLowerInvariant() switch
    {
        "int" => "int", "float" => "float", "bool" => "bool", "actor" => "actor",
        _ => "string",
    };

    private static string Line(string s) => Regex.Replace(s ?? "", @"\s+", " ").Replace("\"", "'").Trim();
}
