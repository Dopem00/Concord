using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Bridges;
using Concord.Core.Map;

namespace Concord.Core.Chronicle;

/// <summary>Drafts catalogue entries for one mod from what extraction found (stage S10 groundwork for Claude): one entry
/// per quest of the mod's plugins that has stages, with every stage value, the calls its stage fragment makes, the
/// dialogue lines that set that stage (their prompt / first line), the bridges that target the mod and the mod events its
/// scripts send. Meanings, roles, ends, repeat rules and clock questions are Claude's work - marked TODO.</summary>
public static class ChronicleDraft
{
    private static readonly Regex SetStage = new(@"SetStage\((\d+)\)", RegexOptions.IgnoreCase);

    public static string Draft(string mod, MapContext ctx, Work.Workspace ws)
    {
        var plugins = ctx.PluginsOf(mod).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (plugins.Count == 0) throw new InvalidOperationException($"'{mod}' has no plugin in this profile (catalogue entries are keyed by plugin)");
        var quests = ctx.Quests.Where(q => q.EditorId != null && q.Stages.Count > 0 && plugins.Contains(q.FormId.Split(':')[1])).OrderBy(q => q.EditorId).ToList();
        // type ids start with the plugin's name (the entry is keyed by plugin): ExampleMod.esp -> examplemod.
        var slug = Regex.Replace(Path.GetFileNameWithoutExtension(plugins.OrderBy(x => x).First()).ToLowerInvariant(), "[^a-z0-9]+", "")
            .TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (slug.Length == 0) slug = "mod";
        if (slug.Length > 20) slug = slug[..20];
        var bridges = BridgeSpecs.All(ws).Where(b => plugins.Contains(b.Spec.Plugin)).SelectMany(b => b.Spec.Actions.Select(a => a.Name)).ToList();
        var sends = ctx.ScriptSummaries.Where(s => s.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase)).SelectMany(s => s.Sends).Distinct().ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"# DRAFT catalogue entries for {mod} ({string.Join(", ", plugins)}), generated {DateTime.Now:yyyy-MM-dd HH:mm} by 'concord chronicle draft'.");
        sb.AppendLine("# Keep only the quests that are real event chains (not MCM / setup / utility quests), fill every TODO from the mod's");
        sb.AppendLine("# own code (concord dossier, its sources), then save each entry as decisions\\chronicle\\<type>.yaml and run");
        sb.AppendLine("# 'concord chronicle check'. Format: the concord-chronicle skill.");
        if (bridges.Count > 0) sb.AppendLine($"# Bridges into this mod (candidates for started_by / options): {string.Join(", ", bridges)}");
        if (sends.Count > 0) sb.AppendLine($"# Mod events its scripts send: {string.Join(", ", sends)}");
        if (quests.Count == 0) sb.AppendLine("# No quest of this mod has stages - progress may live in a global, a faction rank or a StorageUtil key (read the scripts).");
        if (quests.Any(q => q.Journal == null)) sb.AppendLine("# Journal texts and alias names are not in this workspace's records yet: 'concord records --force' reads them.");
        foreach (var q in quests)
        {
            var type = $"{slug}.{Regex.Replace(q.EditorId!.ToLowerInvariant(), "[^a-z0-9_]", "_").Trim('_')}";
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine($"type: {type}");
            sb.AppendLine($"title: \"TODO ({q.Name ?? q.EditorId})\"");
            sb.AppendLine($"plugin: {q.FormId.Split(':')[1]}");
            sb.AppendLine("about: >-");
            sb.AppendLine("  TODO: what it is, what happens in game, its effects");
            sb.AppendLine("roles:");
            sb.AppendLine("  player: { source: player }");
            sb.AppendLine("  # TODO: the NPC roles - source: bridge | alias:<Quest>/<Alias>");
            var aliasScripts = ctx.Attachments.Where(a => a.How == "alias" && string.Equals(a.EditorId, q.EditorId, StringComparison.OrdinalIgnoreCase)).Select(a => a.Script).Distinct().ToList();
            if (q.Aliases is { Count: > 0 } names) sb.AppendLine($"  # the quest's aliases: {string.Join(", ", names)} - a role on one: {{ source: alias:{q.EditorId}/<name> }}");
            else if (q.Aliases == null) sb.AppendLine("  # alias names not read yet - 'concord records --force' reads them");
            if (aliasScripts.Count > 0) sb.AppendLine($"  # alias scripts on this quest: {string.Join(", ", aliasScripts)}");
            sb.AppendLine("owner: TODO");
            sb.AppendLine($"progress: {{ quest: {q.EditorId} }}");
            sb.AppendLine($"start: running   # TODO: or '== <stage>' (quest flags: {q.Flags})");
            sb.AppendLine("stages:");
            foreach (var v in q.Stages)
            {
                var frag = q.Fragments.FirstOrDefault(f => f.Stage == v);
                var calls = frag?.Calls.Where(c => !c.StartsWith("debug.", StringComparison.OrdinalIgnoreCase)).Take(6).ToList() ?? [];
                var lines = ctx.Dialogue.Where(d => d.Quest == q.FormId && d.BeginCalls.Concat(d.EndCalls).Any(c => SetStage.Match(c) is { Success: true } m && m.Groups[1].Value == v.ToString()))
                    .Select(d => (d.Prompt ?? d.TopicText ?? d.FirstResponse ?? "").Replace("\"", "'")).Where(t => t.Length > 0).Distinct().Take(3).ToList();
                sb.AppendLine($"  - {{ value: {v}, meaning: \"TODO\", advance: {(lines.Count > 0 ? "dialogue" : "mod")} }}");
                // the author's journal text for the stage: a fact to write the meaning from, never the meaning itself
                if (q.Journal?.GetValueOrDefault(v) is { Length: > 0 } jt) sb.AppendLine($"    # journal: \"{Regex.Replace(jt.Replace("\"", "'"), @"\s+", " ").Trim()}\"");
                if (calls.Count > 0) sb.AppendLine($"    # stage fragment calls: {string.Join("; ", calls)}");
                foreach (var l in lines) sb.AppendLine($"    # set by the line: \"{(l.Length > 100 ? l[..100] + "..." : l)}\"");
            }
            sb.AppendLine("repeat: { mode: sequence, cooldown_days: 0 }   # TODO: once | sequence | parallel (max)");
            sb.AppendLine("presence: together");
            sb.AppendLine("# due: TODO clock questions for the owner, if the chain waits on a decision");
        }
        return sb.ToString();
    }
}
