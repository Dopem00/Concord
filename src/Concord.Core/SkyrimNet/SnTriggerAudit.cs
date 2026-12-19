using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Map;
using YamlDotNet.RepresentationModel;

namespace Concord.Core.SkyrimNet;

/// <summary>One trigger: what it listens for, what it does, how often it may fire, and what is wrong with it.</summary>
public sealed record SnTriggerInfo(string Name, string File, string Layer, bool Active, List<string> EventTypes, int Conditions,
    string? Response, string? Audience, double Probability, int Cooldown, List<string> Errors, List<string> Warnings);

public sealed class SnTriggerReport
{
    public List<SnTriggerInfo> Triggers { get; set; } = [];
    /// <summary>Mod events some script sends, with the triggers that react to them (none = the AI never hears of it,
    /// unless a script tells SkyrimNet itself).</summary>
    public Dictionary<string, List<string>> ModEventsHeard { get; set; } = new();
}

/// <summary>Trigger audit (stage S8, rule B11 "not spammy"): every trigger checked the way SkyrimNet reads it - known event
/// type, known operators (an unknown one never matches and only logs a warning), template variables the engine knows
/// (an unknown one posts the template verbatim), mod events some script really sends - and how often it can fire.
/// Format: SkyrimNet devkit WORKFLOW_TRIGGERS.md.</summary>
public static class SnTriggerAudit
{
    private static readonly HashSet<string> DocEvents =
    [
        "spell_cast", "active_effect", "hit", "combat", "death", "activation", "equip", "sleep_start", "sleep_stop", "book_read",
        "quest_stage", "quest_start_stop", "location_change", "container_changed", "enter_bleedout", "animation_event", "mod_event",
        "crime", "dragon_soul", "dialogue", "notification", "messagebox", "trade_start", "trade_complete", "lock_changed",
        "quest_objective_state", "cell_attach_detach", "scene", "scene_action", "scene_phase", "package_apply", "package_remove",
        "diary_entry_created", "custom", "direct_narration", "persistent_generic", "player_thoughts", "npc_thoughts", "dialogue_npc",
        "dialogue_player", "dialogue_player_stt", "dialogue_player_text", "dialogue_background", "dialogue_player_monologue",
        "dialogue_player_telepathy", "dialogue_npc_telepathy", "*",
    ];

    /// <summary>Events that happen many times a minute in normal play: a trigger on them needs conditions or a long cooldown.</summary>
    private static readonly HashSet<string> Frequent =
    [
        "hit", "combat", "equip", "activation", "spell_cast", "active_effect", "animation_event", "container_changed",
        "location_change", "cell_attach_detach", "dialogue", "dialogue_npc", "dialogue_background", "notification",
        "package_apply", "package_remove", "scene", "scene_action", "scene_phase", "direct_narration", "persistent_generic", "*",
    ];

    private static readonly HashSet<string> Operators =
    [
        "equals", "not_equals", "contains", "not_contains", "starts_with", "ends_with", "regex", "greater_than", "less_than",
        "greater_equal", "less_equal", "length_equals", "length_greater", "length_less", "has_field", "not_has_field",
    ];

    private static readonly HashSet<string> Responses =
    [
        "player_thought", "player_dialogue", "direct_narration", "persistent_generic", "diary_entry", "dynamic_bio_update",
        "npc_thought", "enable_virtual_npc", "disable_virtual_npc", "activate_voice_effect", "deactivate_voice_effect",
    ];

    private static readonly HashSet<string> Audiences =
        ["player", "originator", "target", "originator_or_target", "everyone", "nearby_npcs", "enabled_virtual_npcs"];

    private static readonly HashSet<string> Variables = new(StringComparer.Ordinal)
    {
        "originator", "originator_uuid", "target", "target_uuid", "actor", "target_actor", "player_name", "player", "event_json",
        "event_type", "event_location", "location", "gameTime", "timestamp",
    };

    private static readonly Regex Expr = new(@"\{\{(.*?)\}\}", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Ident = new(@"(?<![\w.""'])([A-Za-z_]\w*)", RegexOptions.Compiled);

    public static SnTriggerReport Run(SnState st, SnLog? log, MapContext ctx, IReadOnlySet<string> knownDecorators)
    {
        var r = new SnTriggerReport();
        var events = new HashSet<string>(DocEvents, StringComparer.Ordinal);
        // types registered with RegisterEventSchema (the log's schemas, or a script's static call when the last session
        // ended early): SkyrimNet's devkit (WORKFLOW_TRIGGERS.md, rc3; SkyrimNetApi.psc, rc4) lists only its own event
        // types and `custom`, and never says whether a trigger's eventType can name a schema type - unknown, not "fine"
        var schemas = new HashSet<string>(log?.EventTypes ?? [], StringComparer.Ordinal);
        schemas.UnionWith(ctx.Catalogs.SelectMany(kv => kv.Value.SkyrimNet.RuntimeRegistrations)
            .Where(x => x.Kind.Equals("RegisterEventSchema", StringComparison.OrdinalIgnoreCase) && !x.Name.StartsWith('<')).Select(x => x.Name));
        schemas.ExceptWith(DocEvents);
        // event types mods send themselves (SkyrimNetApi.RegisterEvent / RegisterPersistentEvent / RegisterShortLivedEvent):
        // a trigger on one may work, but nothing documents that triggers see them - flagged as unverified, not as dead
        var custom = ctx.Catalogs.SelectMany(kv => kv.Value.SkyrimNet.RuntimeRegistrations
                .Where(x => x.Kind.StartsWith("RegisterEvent", StringComparison.OrdinalIgnoreCase) || x.Kind.StartsWith("RegisterPersistentEvent", StringComparison.OrdinalIgnoreCase) ||
                            x.Kind.StartsWith("RegisterShortLivedEvent", StringComparison.OrdinalIgnoreCase))
                .SelectMany(x => new[] { x.Name, x.Detail }).OfType<string>().Where(n => !n.StartsWith('<')).Select(n => (Name: n, Mod: kv.Key)))
            .GroupBy(x => x.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Mod, StringComparer.Ordinal);
        var sent = ctx.ScriptSummaries.SelectMany(s => s.Sends).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var quests = ctx.Quests.Select(q => q.EditorId).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var heard = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in st.Entries.Where(e => e.Root == "triggers"))
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            var map = Read(e.Winner);
            if (map == null)
            {
                r.Triggers.Add(new SnTriggerInfo(SnContent.Stem(e.Path), e.Display, e.Winner.Layer, e.Active, [], 0, null, null, 0, 0,
                    ["the file is not valid YAML: SkyrimNet skips it"], []));
                continue;
            }
            if (e.Note != null) errors.Add(e.Note);
            var name = S(map, "name") ?? SnContent.Stem(e.Path);
            // eventCriteria: one rule object, or a list of them (OR-ed)
            var rules = map.Children.TryGetValue(new YamlScalarNode("eventCriteria"), out var ec)
                ? ec is YamlSequenceNode seq ? seq.Children.OfType<YamlMappingNode>().ToList() : ec is YamlMappingNode one ? [one] : []
                : [];
            if (rules.Count == 0) errors.Add("no eventCriteria: it never fires");
            var types = new List<string>();
            var conditionCount = 0;
            foreach (var rule in rules)
            {
                var type = S(rule, "eventType") ?? "";
                types.Add(type);
                if (schemas.Contains(type))
                    warnings.Add($"event type '{type}' is registered with RegisterEventSchema: SkyrimNet's docs do not say whether triggers see schema types - " +
                                 "unknown; check with SkyrimNet's MCP validate_custom_trigger (it rejects an unknown eventType) or once in game");
                else if (custom.TryGetValue(type, out var sender) && !events.Contains(type))
                    warnings.Add($"event type '{type}' is sent by {sender}'s scripts (RegisterEvent), not a documented or schema-registered type: whether triggers see it is unverified - test once in game");
                else if (!events.Contains(type)) errors.Add($"event type '{type}' is not one SkyrimNet knows: it never fires");
                var conds = rule.Children.TryGetValue(new YamlScalarNode("schemaConditions"), out var sc) && sc is YamlSequenceNode cs
                    ? cs.Children.OfType<YamlMappingNode>().ToList() : [];
                conditionCount += conds.Count;
                foreach (var c in conds)
                {
                    var op = S(c, "operator");
                    if (op != null && !Operators.Contains(op)) errors.Add($"operator '{op}' is unknown: that condition never matches (SkyrimNet only logs a warning)");
                    var field = S(c, "fieldPath");
                    var value = S(c, "value");
                    if (type == "mod_event" && field == "event_name" && op == "equals" && value != null)
                    {
                        (heard.TryGetValue(value, out var hl) ? hl : heard[value] = []).Add(name);
                        if (!sent.Contains(value) && !DllSends(ctx, e.Winner.Mod, value))
                            warnings.Add($"neither a script nor {e.Winner.Mod}'s DLLs send mod event '{value}': it may never fire");
                    }
                    if (type is "quest_stage" or "quest_start_stop" && field is "quest" or "quest_id" && value != null && !value.Contains("{{") &&
                        field == "quest" && !quests.Contains(value))
                        warnings.Add($"quest '{value}' is not in the load order (the field may hold the quest's name rather than its EditorID)");
                }
            }
            // response
            var resp = map.Children.TryGetValue(new YamlScalarNode("response"), out var rn) && rn is YamlMappingNode rm ? rm : null;
            var rtype = resp != null ? S(resp, "type") : null;
            var content = resp != null ? S(resp, "content") : null;
            if (resp == null) errors.Add("no response");
            else if (rtype == null || !Responses.Contains(rtype)) errors.Add($"response type '{rtype}' is unknown");
            if (content != null)
            {
                if (Regex.IsMatch(content, @"(^|\n)\s*(eventCriteria|schemaConditions|response|audience)\s*:"))
                    errors.Add("the response content holds a trigger definition (a paste into the wrong field): the trigger narrates that text");
                foreach (Match m in Expr.Matches(content))
                    foreach (Match id in Ident.Matches(Regex.Replace(m.Groups[1].Value, @"""[^""]*""|'[^']*'", "")))
                    {
                        var v = id.Groups[1].Value;
                        var isCall = m.Groups[1].Value.Length > id.Index + v.Length && m.Groups[1].Value[(id.Index + v.Length)..].TrimStart().StartsWith('(');
                        if (isCall ? knownDecorators.Count > 0 && !knownDecorators.Contains(v) : !Variables.Contains(v) && !knownDecorators.Contains(v) && v is not ("and" or "or" or "not" or "true" or "false"))
                            warnings.Add(isCall ? $"template calls '{v}', which is not registered (last session)"
                                                : $"template variable '{v}' is not one triggers get: the template is posted verbatim, braces included");
                    }
            }
            var audience = S(map, "audience");
            if (audience != null && !Audiences.Contains(audience)) errors.Add($"audience '{audience}' is unknown");
            var prob = double.TryParse(S(map, "probability"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pv) ? pv : 1.0;
            var cd = int.TryParse(S(map, "cooldownSeconds"), out var cv) ? cv : 0;
            // rule B11: a frequent event with no conditions fires all the time
            if (types.Any(Frequent.Contains) && conditionCount == 0)
                warnings.Add($"no conditions on a frequent event ({string.Join(", ", types.Where(Frequent.Contains))}): it fires on every one, {(cd > 0 ? $"at most every {cd}s" : "with no cooldown")}");
            else if (types.Any(Frequent.Contains) && cd < 10 && prob >= 0.5)
                warnings.Add($"frequent event with {(cd == 0 ? "no" : cd + "s")} cooldown and probability {prob}: check that its conditions are narrow");
            r.Triggers.Add(new SnTriggerInfo(name, e.Display, e.Winner.Layer, e.Active, types, conditionCount, rtype, audience, prob, cd,
                errors.Distinct().ToList(), warnings.Distinct().ToList()));
        }
        // mod events scripts send that no trigger hears (the mod may tell SkyrimNet itself through its API)
        foreach (var ev in sent.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) r.ModEventsHeard[ev] = heard.GetValueOrDefault(ev) ?? [];
        return r;
    }

    public static string Render(SnTriggerReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# SkyrimNet trigger audit - {r.Triggers.Count} triggers").AppendLine();
        foreach (var t in r.Triggers.OrderByDescending(t => t.Errors.Count).ThenByDescending(t => t.Warnings.Count).ThenBy(t => t.Layer))
        {
            sb.AppendLine($"## {t.Name} ({t.Layer}{(t.Active ? "" : ", switched off")}) - on {string.Join(" | ", t.EventTypes)}, {t.Conditions} condition(s) -> " +
                          $"{t.Response} to {t.Audience ?? "player"}; probability {t.Probability}, cooldown {t.Cooldown}s");
            foreach (var e in t.Errors) sb.AppendLine($"- ERROR {e}");
            foreach (var w in t.Warnings) sb.AppendLine($"- warning {w}");
        }
        var heard = r.ModEventsHeard.Where(kv => kv.Value.Count > 0).ToList();
        sb.AppendLine().AppendLine($"## Mod events with a trigger ({heard.Count} of {r.ModEventsHeard.Count} that scripts send)");
        foreach (var (ev, ts) in heard) sb.AppendLine($"- `{ev}` -> {string.Join(", ", ts)}");
        return sb.ToString();
    }

    private static readonly Dictionary<string, byte[][]> DllCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Does an SKSE plugin of this mod contain the event name (an SKSE plugin sends mod events too)?</summary>
    private static bool DllSends(MapContext ctx, string mod, string eventName)
    {
        if (!DllCache.TryGetValue(mod, out var dlls))
        {
            dlls = (ctx.FilesByMod.GetValueOrDefault(mod) ?? [])
                .Where(f => f.Rel.StartsWith("skse/plugins/") && f.Rel.EndsWith(".dll") && f.Rel.Count(ch => ch == '/') == 2)
                .Select(f => ctx.Data.Winner(f.Rel)).OfType<Vfs.Provider>().Where(p => p.Loose && File.Exists(p.FullPath))
                .Select(p => File.ReadAllBytes(p.FullPath)).ToArray();
            DllCache[mod] = dlls;
        }
        var needle = System.Text.Encoding.ASCII.GetBytes(eventName);
        return dlls.Any(b => b.AsSpan().IndexOf(needle) >= 0);
    }

    private static YamlMappingNode? Read(SnCopy c)
    {
        try
        {
            var ys = new YamlStream();
            ys.Load(new StringReader(ExtractContext.Decode(SnContent.ReadBytes(new Vfs.Provider(c.Mod, c.Archive == null, c.FullPath, c.Archive)))));
            return ys.Documents.Count > 0 ? ys.Documents[0].RootNode as YamlMappingNode : null;
        }
        catch (Exception) { return null; }
    }

    private static string? S(YamlMappingNode m, string key) =>
        m.Children.TryGetValue(new YamlScalarNode(key), out var v) && v is YamlScalarNode s ? s.Value : null;
}
