using System.Globalization;
using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Map;
using YamlDotNet.RepresentationModel;

namespace Concord.Core.SkyrimNet;

/// <summary>SkyrimNet's settings as sheet rows (stage S8 -> S6), so decisions cover them like any config file:
///   config\&lt;Name&gt;.yaml            SkyrimNet's own configuration; defaults from config\defaults_manifest.json
///   config\plugins\&lt;Name&gt;\settings.yaml  a SkyrimNet plugin's values; labels, help, defaults, ranges and choices from its
///                                       schema (settings\&lt;Name&gt;.yaml in its layer, or the old config\plugins\&lt;Name&gt;\manifest.yaml)
/// Credentials (Auth.yaml, API keys) are never read into rows. Data files (pronunciation, abbreviations, voice samples,
/// list-heavy files) are not settings. The rows use the config route: ids "config:&lt;path&gt;#&lt;key&gt;".</summary>
public static class SnSettings
{
    private const string Cfg = SnContent.Root + "config/";
    /// <summary>The menu name of a plugin's rows: they come from the plugin's schema.</summary>
    public const string PluginMenu = "SkyrimNet plugin: ";
    private static readonly HashSet<string> NotSettings = new(StringComparer.OrdinalIgnoreCase)
        { "auth.yaml", "phonetic.yaml", "abbreviations.yaml", "voicesamples.yaml" };

    public static List<SettingRow> Rows(MapContext ctx, SnState? st = null)
    {
        var v = ctx.Data;
        st ??= SnContent.Resolve(v);
        var rows = new List<SettingRow>();
        var owner = v.Winner("skse/plugins/skyrimnet.dll")?.Layer is { } o && ctx.Inventory.ModsByName.ContainsKey(o) ? o : "SkyrimNet";
        var defaults = Defaults(v);
        var turnTaking = HasTurnTaking(st);

        // 1. SkyrimNet's own configuration files
        foreach (var (key, provs) in v.Files.Where(kv => kv.Key.StartsWith(Cfg) && kv.Key.EndsWith(".yaml") && !kv.Key[Cfg.Length..].Contains('/')))
        {
            var file = key[Cfg.Length..];
            if (NotSettings.Contains(file) || SnFiles.IsClosed(key)) continue;
            var w = provs[^1];
            // a file that holds a key or a password: its settings are named, no value and no comment of it is shown
            var hidden = SnFiles.FileProblem(key, w) != null;
            List<ConfigKey> keys;
            try { keys = ConfigExtractor.Keys(".yaml", ExtractContext.ReadText(w)); }
            catch (Exception) { continue; }
            var listShare = keys.Count == 0 ? 0 : keys.Count(k => k.Key.Contains('[')) / (double)keys.Count;
            if (keys.Count == 0 || keys.Count > 600 || listShare >= 0.5) continue; // lists and tables: data
            var name = Path.GetFileNameWithoutExtension(w.FullPath);
            var defs = defaults.GetValueOrDefault(name);
            foreach (var k in keys.Where(k => !ConfigExtractor.IsSecret(k.Key) && k.Value != ConfigExtractor.SecretValue))
            {
                if (turnTaking && Removed.ContainsKey(file + "#" + k.Key)) continue; // dead key: Stale() reports it, nothing to decide
                // a setting Concord knows from the build's dashboard (rc3's recall keys...) fills what the file and the
                // defaults manifest do not say yet; SkyrimNet's own manifest wins
                var known = SnRecall.Find(file, k.Key);
                var def = defs?.GetValueOrDefault(k.Key) ?? (known?.Default is { Length: > 0 } kd ? kd : null);
                var mine = !hidden && def != null && !Same(def, k.Value);
                var help = (hidden ? null : k.Help) ?? ConversationHelp(file, k.Key) ?? (known != null ? $"{known.Label}: {known.Help}" : null);
                rows.Add(new SettingRow($"config:{key}#{k.Key}", owner, "config", key, $"SkyrimNet: {name}", k.Key.Split('.')[0], null,
                    k.Key, null, 0, null, known?.Min != null ? "slider" : "value", help, def, known?.Min, known?.Max, null, null, key, k.Key, hidden ? null : k.Value, $"{key} ({w.Layer})",
                    mine ? k.Value : null, mine ? w.Layer : null, def,
                    def == null ? "SkyrimNet configuration (no shipped default listed)"
                    : defs?.ContainsKey(k.Key) != true && known != null ? $"SkyrimNet configuration (default from the {known.Since} dashboard)" : "SkyrimNet configuration"));
            }
        }

        // 2. plugin settings: schema in the plugin's layer (settings\<Name>.yaml) or the old manifest; values in config\plugins
        var schemas = new Dictionary<string, (string Mod, YamlMappingNode Schema)>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in st.Entries.Where(e => e.Root == "settings"))
            if (ReadYaml(new Vfs.Provider(e.Winner.Mod, e.Winner.Archive == null, e.Winner.FullPath, e.Winner.Archive)) is { } y)
                schemas[Path.GetFileNameWithoutExtension(e.Display)] = (e.Winner.Mod, y);
        foreach (var (key, provs) in v.Files.Where(kv => kv.Key.StartsWith(Cfg + "plugins/") && kv.Key.EndsWith("/manifest.yaml") && kv.Key.Count(c => c == '/') == 6))
        {
            var name = Path.GetFileName(Path.GetDirectoryName(provs[^1].FullPath)!);
            if (!schemas.ContainsKey(name) && ReadYaml(provs[^1]) is { } y) schemas[name] = (provs[^1].Layer, y); // settings\ wins when both exist
        }
        foreach (var (name, (mod, schema)) in schemas)
        {
            if (!ctx.Inventory.ModsByName.ContainsKey(mod)) continue;
            var valuesPath = $"{Cfg}plugins/{name.ToLowerInvariant()}/settings.yaml";
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            string? valuesFrom = null;
            var held = v.Winner(valuesPath);
            var hidden = SnFiles.FileProblem(valuesPath, held) != null;
            if (held is { } vw && !hidden)
                try
                {
                    foreach (var k in ConfigExtractor.Keys(".yaml", ExtractContext.ReadText(vw))) values[k.Key] = k.Value;
                    valuesFrom = vw.Layer;
                }
                catch (Exception) { }
            if (!(schema.Children.TryGetValue(new YamlScalarNode("schema"), out var sn) && sn is YamlMappingNode sm &&
                  sm.Children.TryGetValue(new YamlScalarNode("fields"), out var fn) && fn is YamlSequenceNode fields)) continue;
            foreach (var f in fields.Children.OfType<YamlMappingNode>())
            {
                var path = S(f, "path");
                if (path == null || ConfigExtractor.IsSecret(path)) continue;
                var type = (S(f, "type") ?? "string").ToLowerInvariant();
                var def = S(f, "defaultValue");
                var choices = f.Children.TryGetValue(new YamlScalarNode("options"), out var on) && on is YamlSequenceNode os
                    ? os.Children.OfType<YamlScalarNode>().Select(x => x.Value ?? "").ToList() : null;
                var kind = type switch
                {
                    "bool" or "boolean" => "toggle",
                    "select" or "enum" or "choice" => "menu",
                    "int" or "integer" or "float" or "number" or "double" => S(f, "min") != null && S(f, "max") != null ? "slider" : "value",
                    _ => "text",
                };
                var live = values.GetValueOrDefault(path);
                var mine = live != null && (def == null || !Same(def, live));
                rows.Add(new SettingRow($"config:{valuesPath}#{path}", mod, "config", valuesPath, $"{PluginMenu}{S(schema, "plugin.name") ?? name}",
                    S(f, "category"), null, S(f, "name") ?? path, path, 0, null, kind, S(f, "description"), def,
                    Num(S(f, "min")), Num(S(f, "max")), null, choices, valuesPath, path, hidden ? null : live ?? def,
                    hidden ? $"{valuesPath} ({held!.Layer})" : live != null ? $"{valuesPath} ({valuesFrom})" : "default (plugin schema)", mine ? live : null, mine ? valuesFrom : null, def,
                    $"SkyrimNet plugin setting ({name})"));
            }
        }
        return rows;
    }

    /// <summary>SkyrimNet settings a newer build no longer reads: "file#key" -> the version that dropped it and what took over.</summary>
    public static readonly Dictionary<string, (string Since, string Instead)> Removed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["skyrimnet.yaml#speech.postPlayerInteractionCooldownSeconds"] = ("0.28",
            "turn-taking in Conversation.yaml (ttl_seconds per kind of line, max_chain_depth, takeover_before_audio, lead_seconds, generation_timeout_seconds)"),
    };

    /// <summary>The installed SkyrimNet has 0.28's turn-taking: its own content renders `speech_turn` (0805_merged_events).
    /// The DLL carries no version resource and the base manifest's version lags the build, so the content decides.</summary>
    public static bool HasTurnTaking(SnState st) =>
        st.Entries.FirstOrDefault(e => e.Root == "prompts" && e.Path == "submodules/user_final_instructions/0805_merged_events.prompt") is { } e &&
        e.Copies.Any(c => c.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase));

    /// <summary>Removed settings still written in the config files of a build that no longer reads them.</summary>
    public static List<(string File, string Key, string Value, string Layer, string Since, string Instead)> Stale(Vfs.VirtualData v, SnState st)
    {
        var found = new List<(string, string, string, string, string, string)>();
        if (!HasTurnTaking(st)) return found;
        foreach (var file in Removed.Keys.Select(k => k.Split('#')[0]).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (v.Winner(Cfg + file.ToLowerInvariant()) is not { } w || SnFiles.FileProblem(Cfg + file.ToLowerInvariant(), w) != null) continue;
            List<ConfigKey> keys;
            try { keys = ConfigExtractor.Keys(".yaml", ExtractContext.ReadText(w)); }
            catch (Exception) { continue; }
            foreach (var k in keys)
                if (Removed.TryGetValue(file + "#" + k.Key, out var r)) found.Add((file, k.Key, k.Value, w.Layer, r.Since, r.Instead));
        }
        return found;
    }

    /// <summary>The dead settings the delivery removes (G6): per config file (its Data path, as the delivery addresses it),
    /// the keys the installed build no longer reads and why. Empty for a build that still reads them.</summary>
    public static Dictionary<string, List<(string Key, string Why)>> DeadKeys(Vfs.VirtualData v, SnState st) =>
        Stale(v, st).GroupBy(x => Cfg + x.File.ToLowerInvariant(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => (x.Key, $"SkyrimNet {x.Since}+ no longer reads it ({x.Instead})")).ToList(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Help for Conversation.yaml (0.28), from SkyrimNet's own dashboard texts, for files that carry no comments.</summary>
    private static string? ConversationHelp(string file, string key)
    {
        if (!file.Equals("conversation.yaml", StringComparison.OrdinalIgnoreCase)) return null;
        var leaf = key.Split('.')[^1];
        return leaf switch
        {
            "max_chain_depth" => "How many NPC-to-NPC replies may follow one opening line before the exchange ends (each one is another model call).",
            "takeover_before_audio" => "A more urgent reason to speak (the player, a directed line) replaces a line still being generated, before any of it is heard.",
            "lead_seconds" => "How early the next line starts generating before the current one finishes. 0 measures it from recent lines (time from asking the model to hearing the first word).",
            "generation_timeout_seconds" => "A line still being generated after this long is abandoned and the next one may go.",
            "ttl_seconds" => $"How long this kind of reason to speak ({(key.Split('.') is { Length: > 1 } p ? p[^2] : "?")}) may wait for the floor before it is dropped. 0 never drops it.",
            _ => null,
        };
    }

    /// <summary>config\defaults_manifest.json:{ "fields": { "&lt;ConfigName&gt;": { "&lt;flat.key&gt;": default } } }.</summary>
    private static Dictionary<string, Dictionary<string, string>> Defaults(Vfs.VirtualData v)
    {
        var d = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        if (v.Winner(Cfg + "defaults_manifest.json") is not { } w) return d;
        try
        {
            if (JsonNode.Parse(ExtractContext.ReadText(w))?["fields"] is JsonObject fields)
                foreach (var (cfg, obj) in fields)
                    if (obj is JsonObject o)
                        d[cfg] = o.Where(kv => kv.Value is JsonValue).ToDictionary(kv => kv.Key, kv => kv.Value is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : kv.Value!.ToJsonString(), StringComparer.Ordinal);
        }
        catch (Exception) { }
        return d;
    }

    private static bool Same(string a, string b)
    {
        // defaults are stored as single-precision floats (0.699999988 for 0.7): compare with a relative tolerance
        if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            return Math.Abs(x - y) <= 1e-6 * Math.Max(1, Math.Max(Math.Abs(x), Math.Abs(y)));
        return string.Equals(a.Trim().Trim('"'), b.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
    }

    private static double? Num(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static YamlMappingNode? ReadYaml(Vfs.Provider p)
    {
        try
        {
            var ys = new YamlStream();
            ys.Load(new StringReader(ExtractContext.ReadText(p)));
            return ys.Documents.Count > 0 ? ys.Documents[0].RootNode as YamlMappingNode : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>A scalar by dotted path ("plugin.name").</summary>
    private static string? S(YamlMappingNode m, string path)
    {
        YamlNode cur = m;
        foreach (var part in path.Split('.'))
            if (cur is YamlMappingNode mm && mm.Children.TryGetValue(new YamlScalarNode(part), out var next)) cur = next;
            else return null;
        return cur is YamlScalarNode s ? s.Value : null;
    }
}
