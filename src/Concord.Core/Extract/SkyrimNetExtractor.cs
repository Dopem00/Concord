using System.Text.Json;
using Concord.Core.Formats;
using YamlDotNet.RepresentationModel;

namespace Concord.Core.Extract;

/// <summary>SkyrimNet content a mod ships, by SkyrimNet's own folder layout under SKSE\Plugins\SkyrimNet\:
///   library\&lt;pkg&gt;\    base content (prompts, config, filters...)
///   external\&lt;pkg&gt;\   add-on packages: manifest.json, actions\*.yaml, prompts\**, triggers\*.yaml
///   config\actions, config\triggers, config\plugins\&lt;x&gt;\   user-level actions, triggers, plugin settings
///   prompts\**        legacy root prompt overrides
///   overlay\**        dashboard edits (win over everything)
/// plus what the mod's scripts register at runtime through SkyrimNetApi (actions, decorators, event schemas...).</summary>
public static class SkyrimNetExtractor
{
    private const string Root = "skse/plugins/skyrimnet/";
    // SkyrimNetApi calls that only read or query (no effect on what the AI knows or can do) are not recorded
    private static readonly HashSet<string> QueryCalls = new(StringComparer.OrdinalIgnoreCase)
    {
        "GetJsonString", "GetJsonInt", "GetJsonBool", "GetJsonFloat", "GetJsonActor", "FindActorByName", "GetEntityUUID",
        "GetEntityDisplayNameByUUID", "IsVirtualEntity", "GetActorByUUID", "JoinStrings", "GetBuildVersion", "GetBuildType",
        "GetSaveUniqueID", "IsRecordingInput", "IsRunningVR", "GetSpeechQueueSize", "GetTimeSinceLastAudioEnded", "ParseString",
        "IsActionRegistered", "GetRemainingCooldown", "HasPackage", "GetSchemaInfo", "GetAllEventTypes", "IsEventTypeRegistered",
        "GetAllSchemasInfo", "GetVirtualNPCUUID", "GetVirtualNPCList", "IsNPCDialogueReady", "IsPlayerTTSFinished",
        "IsCppHotkeysEnabled", "IsTelepathyEavesdroppingEnabled", "IsContinuousModeEnabled", "GetVoiceEffect", "GetVoiceEffectByUUID",
    };

    /// <summary>SkyrimNetApi calls that send event data (JSON) or declare its fields.</summary>
    private static readonly HashSet<string> EventCalls = new(StringComparer.OrdinalIgnoreCase)
        { "RegisterEvent", "RegisterEventByUUID", "RegisterShortLivedEvent", "RegisterEventSchema" };
    public static readonly System.Text.RegularExpressions.Regex ReservedKey = new("(?<![A-Za-z0-9])_skyrimnet(?![A-Za-z0-9_])",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    public static SkyrimNetContent Extract(string mod, IReadOnlyList<OwnFile> files, IReadOnlyList<PexScript> scripts, ExtractContext ctx)
    {
        var c = new SkyrimNetContent();
        foreach (var f in files.Where(f => f.Rel.StartsWith(Root)))
        {
            var rest = f.Rel[Root.Length..];
            var parts = rest.Split('/');
            string layer;
            int promptStart;
            if (parts[0] is "external" or "library" && parts.Length > 2)
            {
                layer = parts[0] + ":" + parts[1];
                promptStart = 2;
            }
            else
            {
                layer = parts[0] == "overlay" ? "overlay" : "root";
                promptStart = parts[0] == "overlay" ? 1 : 0;
            }

            if (parts[^1] == "manifest.json" && parts.Length == 3 && parts[0] is "external" or "library")
            {
                c.Packages.Add(ReadManifest(f, parts[1]));
                continue;
            }
            if (f.Rel.EndsWith(".prompt"))
            {
                var p = parts.Skip(promptStart).ToList();
                if (p.Count > 0 && p[0] == "prompts") p.RemoveAt(0);
                c.Prompts.Add(new SnPrompt(string.Join('/', p), layer, f.Rel, ctx.Wins(mod, f.Rel)));
                continue;
            }
            if (f.Rel.EndsWith(".yaml") || f.Rel.EndsWith(".yml"))
            {
                var dirs = parts.Skip(promptStart).ToList();
                var kindDir = parts[0] == "config" ? (parts.Length > 1 ? parts[1] : "") : (dirs.Count > 0 ? dirs[0] : "");
                switch (kindDir)
                {
                    case "actions": c.Actions.Add(ReadAction(f, layer)); break;
                    case "triggers": c.Triggers.Add(f.Rel); break;
                    case "plugins": c.PluginSettings.Add(f.Rel); break;
                }
            }
        }
        // every SkyrimNetApi call that changes what the AI knows or can do (registrations, events, narration, thoughts,
        // prompts, config patches...); Name = its first literal argument (an action / decorator / event type name)
        var seen = new HashSet<(string, string, string)>();
        foreach (var s in scripts)
            foreach (var call in s.Calls.Where(x => x.Op == "static" && string.Equals(x.Class, "SkyrimNetApi", StringComparison.OrdinalIgnoreCase)
                                                    && !QueryCalls.Contains(x.Function)))
            {
                var name = call.Args.Count > 0 ? call.Args[0].AsString ?? "<computed>" : "?";
                if (!seen.Add((call.Function, name, s.Name))) continue;
                var detail = call.Args.Count > 1 ? call.Args[1].AsString : null;
                c.RuntimeRegistrations.Add(new SnRuntimeRegistration(call.Function, name, s.Name, detail?.Length > 300 ? detail[..300] : detail));
            }
        // SkyrimNet 0.28 reserves "_skyrimnet" in event data and strips it: a script that sends events and names that key loses it
        foreach (var s in scripts)
            if (s.Strings.Any(x => ReservedKey.IsMatch(x)) && s.Calls.Any(x => x.Op == "static" &&
                    string.Equals(x.Class, "SkyrimNetApi", StringComparison.OrdinalIgnoreCase) && EventCalls.Contains(x.Function)))
                c.ReservedKeyScripts.Add(s.Name);
        return c;
    }

    private static SnPackage ReadManifest(OwnFile f, string id)
    {
        try
        {
            using var doc = JsonDocument.Parse(ExtractContext.ReadText(f.Full));
            var r = doc.RootElement;
            string? S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return new SnPackage(S("id") ?? id, S("title"), S("version"), S("description"), f.Rel);
        }
        catch (Exception) { return new SnPackage(id, null, null, "manifest unreadable", f.Rel); }
    }

    private static SnAction ReadAction(OwnFile f, string layer)
    {
        var pkg = layer.StartsWith("external:") ? layer[9..] : null;
        try
        {
            var ys = new YamlStream();
            ys.Load(new StringReader(ExtractContext.ReadText(f.Full)));
            if (ys.Documents.Count == 0 || ys.Documents[0].RootNode is not YamlMappingNode m)
                return new SnAction(f.Rel, null, null, null, null, null, null, [], null, 0, pkg);
            string? S(string k) => m.Children.TryGetValue(new YamlScalarNode(k), out var v) && v is YamlScalarNode sc ? sc.Value : null;
            var pars = new List<string>();
            if (m.Children.TryGetValue(new YamlScalarNode("parameterMapping"), out var pm) && pm is YamlSequenceNode seq)
                foreach (var item in seq.Children.OfType<YamlMappingNode>())
                    if (item.Children.TryGetValue(new YamlScalarNode("name"), out var pn)) pars.Add(pn.ToString());
            var rules = m.Children.TryGetValue(new YamlScalarNode("eligibilityRules"), out var er) && er is YamlSequenceNode es ? es.Children.Count : 0;
            bool? enabled = S("enabled") is { } e ? e.Equals("true", StringComparison.OrdinalIgnoreCase) : null;
            var desc = S("description");
            return new SnAction(f.Rel, S("name"), S("label"), desc?.Length > 400 ? desc[..400] : desc,
                S("category") ?? S("customCategory"), S("scriptName"), S("executionFunctionName"), pars, enabled, rules, pkg);
        }
        catch (Exception)
        {
            return new SnAction(f.Rel, null, null, "unreadable YAML", null, null, null, [], null, 0, pkg);
        }
    }
}
