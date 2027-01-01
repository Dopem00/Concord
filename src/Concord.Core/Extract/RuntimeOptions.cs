using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.HouseCarl;
using Concord.Core.Util;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Concord.Core.Extract;

/// <summary>One rule of rules\runtime-menus.yaml (see that file).</summary>
public sealed class RuntimeMenuRule
{
    public string Id { get; set; } = "";
    public string Why { get; set; } = "";
    public string BaseScript { get; set; } = "";
    public string MenuScript { get; set; } = "";
    public string? Page { get; set; }
    public string? Section { get; set; }
    public string Label { get; set; } = "";
    public string Kind { get; set; } = "slider";
    public string? Default { get; set; }
    public string? Help { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
}

/// <summary>A menu option a framework builds at runtime from a record another mod ships (Mod = that mod).</summary>
public sealed record RuntimeOption(string Rule, string Mod, string Plugin, string Record, string Script, string MenuScript,
    string? Page, string? Section, string Label, string Kind, string? Default, string? Help, double? Min, double? Max);

public static class RuntimeOptions
{
    private sealed class RulesFile { public List<RuntimeMenuRule> RuntimeOptions { get; set; } = []; }

    public static List<RuntimeMenuRule> Rules()
    {
        var path = Path.Combine(Map.Rules.Dir(), "runtime-menus.yaml");
        if (!File.Exists(path)) return [];
        return new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).IgnoreUnmatchedProperties().Build()
            .Deserialize<RulesFile>(File.ReadAllText(path))?.RuntimeOptions ?? [];
    }

    /// <summary>Reads the script properties of every record whose script extends a rule's base script (one houseCARL call)
    /// and builds the options. modOfPlugin: plugin -> the mod that ships it.</summary>
    public static List<RuntimeOption> Read(IEnumerable<ScriptAttachment> attachments, Func<string, string, bool> inherits,
        IReadOnlyDictionary<string, string> modOfPlugin, string workFile, RunLog log, string? loadOrderKey = null)
    {
        var rules = Rules();
        var result = new List<RuntimeOption>();
        if (rules.Count == 0) return result;
        var hits = attachments
            .Select(a => (A: a, Rule: rules.FirstOrDefault(r => !a.Script.Equals(r.BaseScript, StringComparison.OrdinalIgnoreCase) && inherits(a.Script, r.BaseScript))))
            .Where(x => x.Rule != null).ToList();
        if (hits.Count == 0) { log.Info("runtime menu options: no records extend a rule's base script"); return result; }
        var byRecord = hits.GroupBy(h => h.A.FormId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        if (!HouseCarlClient.RecordsToFile(new JsonObject
            {
                ["formids"] = new JsonArray(byRecord.Keys.Select(k => (JsonNode)k).ToArray()),
                ["project"] = new JsonObject { ["form"] = "fields", ["fields"] = new JsonArray("VirtualMachineAdapter.Scripts", "VirtualMachineAdapter.Aliases"), ["depth"] = 7 },
                ["format"] = "json",
            }, workFile, loadOrderKey, TimeSpan.FromMinutes(10)))
            log.Info("runtime menu options: load order unchanged - houseCARL's last answer reused");

        var first = true;
        foreach (var line in File.ReadLines(workFile))
        {
            if (first) { first = false; continue; }
            if (line.Length == 0 || JsonNode.Parse(line) is not { } row) continue;
            var formId = row["formid"]?.GetValue<string>() ?? "";
            var editorId = row["editorid"]?.GetValue<string>();
            if (!byRecord.TryGetValue(formId, out var recHits)) continue;
            var fields = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var f in row["fields"] as JsonArray ?? [])
                if (f?["path"]?.GetValue<string>() is { } p) fields[p] = Text(f["value"]);
            // every script entry (on the record or on one of its aliases) and its properties
            foreach (var (path, value) in fields.Where(kv => Regex.IsMatch(kv.Key, @"\.Scripts\[\d+\]\.Name$")).ToList())
            {
                var hit = recHits.FirstOrDefault(h => h.A.Script.Equals(value, StringComparison.OrdinalIgnoreCase));
                if (hit.Rule == null) continue;
                var prefix = path[..^".Name".Length];
                var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var k = 0; fields.TryGetValue($"{prefix}.Properties[{k}].Name", out var pn) && pn != null; k++)
                    if (fields.TryGetValue($"{prefix}.Properties[{k}].Data", out var pd) && pd != null) props[pn] = pd;
                string? Fill(string? template)
                {
                    if (template == null) return null;
                    var missing = false;
                    var s = Regex.Replace(template, @"\{(\w+)\}", m =>
                    {
                        if (props.TryGetValue(m.Groups[1].Value, out var v)) return v;
                        missing = true;
                        return "";
                    });
                    return missing ? null : s.Replace("\\n", "\n");
                }
                var label = Fill(hit.Rule.Label);
                if (string.IsNullOrWhiteSpace(label)) continue;
                var plugin = formId.Contains(':') ? formId[(formId.IndexOf(':') + 1)..] : hit.A.Plugin;
                result.Add(new RuntimeOption(hit.Rule.Id, modOfPlugin.GetValueOrDefault(plugin) ?? "?", plugin,
                    $"{formId}{(editorId != null ? " " + editorId : "")}", hit.A.Script, hit.Rule.MenuScript, hit.Rule.Page, hit.Rule.Section,
                    label, hit.Rule.Kind, Fill(hit.Rule.Default), Fill(hit.Rule.Help), hit.Rule.Min, hit.Rule.Max));
            }
        }
        log.Info($"runtime menu options: {result.Count} from {byRecord.Count} record(s) ({string.Join(", ", result.GroupBy(r => r.Rule).Select(g => $"{g.Key} {g.Count()}"))})");
        return result;
    }

    /// <summary>Adds the options to the catalogs' menus (the menu whose script is the rule's menu script), so dossiers show
    /// them and 'map check' finds them.</summary>
    public static void Apply(IDictionary<string, ModCatalog> catalogs, IEnumerable<RuntimeOption> options)
    {
        foreach (var o in options)
            foreach (var m in catalogs.Values.SelectMany(c => c.McmMenus).Where(m => string.Equals(m.Script, o.MenuScript, StringComparison.OrdinalIgnoreCase)))
                if (!m.Options.Any(x => x.Text == o.Label && x.Page == o.Page))
                    m.Options.Add(new McmOption(o.Kind, o.Label, o.Label, null, o.Page, o.Help, o.Default, o.Min, o.Max, null, null,
                        $"runtime: added by {o.Mod} ({o.Script} on {o.Record})", o.Section));
    }

    private static string? Text(JsonNode? n) => n switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<double>(out var d) => d.ToString(CultureInfo.InvariantCulture),
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
        _ => n.ToJsonString(),
    };
}
