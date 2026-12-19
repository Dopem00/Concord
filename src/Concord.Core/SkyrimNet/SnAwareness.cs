using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Map;

namespace Concord.Core.SkyrimNet;

/// <summary>How the AI learns about one mod. Channels:
///   Own       content the mod ships in its own SkyrimNet layer (prompts / actions / triggers...)
///   Tells     its scripts tell SkyrimNet things (events, narration, thoughts, diary, knowledge, custom prompts)
///   Acts      its scripts let the AI act or read its state (registered actions, decorators, event schemas, packages)
///   Heard     triggers that react to mod events its scripts send
///   By        other mods' SkyrimNet content that targets it (actions calling its scripts, prompts checking its plugin)
/// Hidden = mapped features that change game state and that, by their map, the AI does not see.</summary>
public sealed record SnAwarenessRow(string Mod, List<string> Kinds, Dictionary<string, int> Own, List<string> Tells, List<string> Acts,
    List<string> Heard, List<string> By, List<string> Hidden, List<string> Jobs, string Verdict);

public static class SnAwareness
{
    private static readonly HashSet<string> TellCalls = new(StringComparer.OrdinalIgnoreCase)
    {
        "RegisterEvent", "RegisterEventByUUID", "RegisterPersistentEvent", "RegisterPersistentEventByUUID", "RegisterShortLivedEvent",
        "RegisterShortLivedEventByUUID", "RegisterDialogue", "RegisterDialogueByUUID", "RegisterDialogueToListener",
        "RegisterDialogueToListenerByUUID", "DirectNarration", "DirectNarrationByUUID", "GenerateNPCThought", "TriggerPlayerThought",
        "TriggerPlayerDialogue", "TriggerSilentNarration", "UpdateActorDynamicBio", "GenerateDiaryEntry", "GenerateDiaryEntryByUUID",
        "AddWorldKnowledge", "SendCustomPromptToLLM", "SendCustomDecisionToLLM", "TransformDialogue",
    };

    private static readonly HashSet<string> ActCalls = new(StringComparer.OrdinalIgnoreCase)
    {
        "RegisterAction", "RegisterSubCategory", "RegisterTag", "RegisterDecorator", "RegisterEventSchema", "RegisterVirtualNPC",
        "RegisterPackage",
    };

    private static readonly Regex PluginName = new(@"[""']([^""'\r\n]{1,80}\.(?:esp|esm|esl))[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<SnAwarenessRow> Run(MapContext ctx, SnState st, SnActionReport actions, SnTriggerReport triggers)
    {
        var rows = new List<SnAwarenessRow>();
        // who targets whom: actions' scripts and quests, and plugin names mentioned in prompts, mapped to the mod providing them
        var by = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        void Add(string? target, string from)
        {
            if (target == null || target.Equals(from, StringComparison.OrdinalIgnoreCase)) return;
            (by.TryGetValue(target, out var s) ? s : by[target] = new(StringComparer.OrdinalIgnoreCase)).Add(from);
        }
        var questPlugin = ctx.Quests.Where(q => q.EditorId != null).GroupBy(q => q.EditorId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Plugin, StringComparer.OrdinalIgnoreCase);
        var layerMod = st.Layers.ToDictionary(l => l.Id, l => l.Mods.FirstOrDefault() ?? l.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var a in actions.Actions.Where(a => a.Source == "file" && a.Script != null))
        {
            var from = layerMod.GetValueOrDefault(a.Layer ?? "") ?? a.Layer ?? "?";
            Add(ctx.Data.Winner($"scripts/{a.Script}.pex")?.Layer, from);
            if (a.Quest != null && questPlugin.TryGetValue(a.Quest, out var qp)) Add(ctx.ModOfPlugin.GetValueOrDefault(qp), from);
        }
        foreach (var e in st.Entries.Where(e => e.Root == "prompts" && !e.Winner.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase)))
        {
            string text;
            try { text = ExtractContext.Decode(SnContent.ReadBytes(new Vfs.Provider(e.Winner.Mod, e.Winner.Archive == null, e.Winner.FullPath, e.Winner.Archive))); }
            catch (Exception) { continue; }
            var from = layerMod.GetValueOrDefault(e.Winner.Layer) ?? e.Winner.Layer;
            foreach (Match m in PluginName.Matches(text)) Add(ctx.ModOfPlugin.GetValueOrDefault(m.Groups[1].Value), from);
        }
        // a mod with its own SkyrimNet channels (layer content or SkyrimNetApi calls) that depends on X - X's plugin as a
        // master, X's scripts, X's mod events - is X's integration (SkyrimNet SexLab -> SexLab, the Acheron integration -> Acheron)
        var snMods = st.Layers.Where(l => l.Kind != "base" && l.Kind != "overlay").SelectMany(l => l.Mods)
            .Concat(ctx.Catalogs.Where(kv => kv.Value.SkyrimNet.RuntimeRegistrations.Count > 0).Select(kv => kv.Key))
            .Where(m => ctx.Inventory.ModsByName.ContainsKey(m)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in ctx.Edges.Where(e => snMods.Contains(e.From) && !e.To.StartsWith('<') && !snMods.Contains(e.To)))
            Add(e.To, e.From);
        var heardEvents = triggers.ModEventsHeard.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        // mod kinds from `concord profile` (state\profiles.json); computed here when that has not run
        var profiles = (Util.Json.Read<List<ModProfile>>(Path.Combine(ctx.Ws.StateDir, "profiles.json"))
                        ?? ctx.Catalogs.Keys.Select(m => ModProfiler.Profile(ctx, m)).ToList())
            .GroupBy(x => x.Mod, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // does the mod matter to the AI? its map says it changes game state, or the job scan makes it a strong candidate
        // for a job of a roleplay-relevant group (ui / presentation / framework jobs do not need the AI's awareness)
        var scan = Util.Json.Read<List<JobScanResult>>(Path.Combine(ctx.Ws.StateDir, "jobs-scan.json")) ?? [];
        var relevantJobs = scan.Where(j => j.Group is "gameplay" or "survival" or "world" or "npc" or "ai" or "adult")
            .SelectMany(j => j.Real().Select(c => (c.Mod, j.Job, c.Score)))
            .GroupBy(x => x.Mod, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Score).Select(x => x.Job).Take(3).ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var (mod, cat) in ctx.Catalogs.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var p = profiles.GetValueOrDefault(mod);
            // only mods that do something at runtime: scripts or plugins with quests; assets, patches and outputs are not "aware"-able
            var hasScripts = cat.ScriptEvents.Count > 0 || cat.SkyrimNet.RuntimeRegistrations.Count > 0;
            if (p != null && !p.NeedsMapping && !hasScripts) continue;
            var own = st.Layers.Where(l => l.Mods.Contains(mod, StringComparer.OrdinalIgnoreCase))
                .SelectMany(l => st.Entries.Where(e => e.Copies.Any(c => c.Layer == l.Id && c.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase))))
                .GroupBy(e => e.Root).ToDictionary(g => g.Key, g => g.Count());
            var reg = cat.SkyrimNet.RuntimeRegistrations;
            var tells = reg.Where(r => TellCalls.Contains(r.Kind)).Select(r => $"{r.Kind}({r.Name})").Distinct().Take(12).ToList();
            var acts = reg.Where(r => ActCalls.Contains(r.Kind)).Select(r => $"{r.Kind}({r.Name})").Distinct().Take(12).ToList();
            var heard = cat.ScriptEvents.SelectMany(s => s.Sends).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(heardEvents.ContainsKey).Select(ev => $"{ev} -> {string.Join(", ", heardEvents[ev])}").ToList();
            var byList = (by.GetValueOrDefault(mod) ?? []).OrderBy(x => x).ToList();
            var (map, _) = FeatureMaps.Load(ctx, mod);
            var hidden = map?.Features.Where(f => f.Kind == "mechanic" && f.AiVisible.StartsWith("no", StringComparison.OrdinalIgnoreCase))
                .Select(f => $"{f.Id} ({f.Affects})").ToList() ?? [];
            var channels = own.Count + tells.Count + acts.Count + heard.Count + byList.Count;
            var jobs = relevantJobs.GetValueOrDefault(mod) ?? [];
            var mapped = map?.Features.Any(f => f.Kind == "mechanic" && f.Affects is "player" or "npc" or "followers" or "both") == true;
            var verdict = channels > 0 ? (hidden.Count > 0 ? "partly visible" : "visible")
                : mapped ? "invisible"
                : jobs.Count > 0 ? "possibly invisible" // only the job scan says it matters: map it to know
                : "not assessed";
            rows.Add(new SnAwarenessRow(mod, p?.Kinds ?? [], own, tells, acts, heard, byList, hidden, jobs, verdict));
        }
        return rows;
    }

    public static string Render(List<SnAwarenessRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# SkyrimNet awareness - {rows.Count} mods that act at runtime").AppendLine();
        sb.AppendLine("Rule: every mod state that matters reaches the AI (its own layer, script calls, triggers on its events, or another plugin's integration).");
        sb.AppendLine("'invisible' = no channel at all; 'partly visible' = its map lists game-changing features the AI does not see. These are the bridge stage's work list.").AppendLine();
        var notAssessed = rows.Count(r => r.Verdict == "not assessed");
        foreach (var g in rows.Where(r => r.Verdict != "not assessed").GroupBy(r => r.Verdict)
                     .OrderBy(g => g.Key switch { "invisible" => 0, "partly visible" => 1, "possibly invisible" => 2, _ => 3 }))
        {
            sb.AppendLine($"## {g.Key} ({g.Count()})");
            if (g.Key == "possibly invisible")
                sb.AppendLine("No SkyrimNet channel, and only the job scan suggests the AI should know about it (no feature map yet): map these to decide.");
            foreach (var r in g)
            {
                var parts = new List<string>();
                if (r.Own.Count > 0) parts.Add("own layer: " + string.Join(", ", r.Own.Select(kv => $"{kv.Value} {kv.Key}")));
                if (r.Tells.Count > 0) parts.Add("tells: " + string.Join(", ", r.Tells.Take(5)) + (r.Tells.Count > 5 ? " ..." : ""));
                if (r.Acts.Count > 0) parts.Add("acts: " + string.Join(", ", r.Acts.Take(5)) + (r.Acts.Count > 5 ? " ..." : ""));
                if (r.Heard.Count > 0) parts.Add("heard: " + string.Join("; ", r.Heard.Take(3)));
                if (r.By.Count > 0) parts.Add("integrated by: " + string.Join(", ", r.By));
                if (r.Hidden.Count > 0) parts.Add("NOT SEEN: " + string.Join(", ", r.Hidden));
                if (r.Verdict is "invisible" or "possibly invisible" && r.Jobs.Count > 0) parts.Add("job scan: " + string.Join(", ", r.Jobs));
                sb.AppendLine($"- **{r.Mod}**{(r.Kinds.Count > 0 ? $" [{string.Join(", ", r.Kinds)}]" : "")}{(parts.Count > 0 ? " - " + string.Join(" | ", parts) : "")}");
            }
            sb.AppendLine();
        }
        sb.AppendLine($"## not assessed ({notAssessed})");
        sb.AppendLine("Scripts but no channel and no sign that the AI needs them (no feature map, no strong roleplay job). Map them to judge.");
        if (notAssessed > 0)
            sb.AppendLine().AppendLine(string.Join(", ", rows.Where(r => r.Verdict == "not assessed").Select(r => r.Mod)));
        return sb.ToString();
    }
}
