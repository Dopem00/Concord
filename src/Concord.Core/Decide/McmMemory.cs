using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Vfs;

namespace Concord.Core.Decide;

/// <summary>One setting entry of an MCM Memory profile (format 2). The JSON object is kept whole (Raw) so a built profile
/// changes only the value fields and keeps everything else MCM Memory wrote.</summary>
public sealed class McmMemEntry
{
    public required JsonObject Raw { get; init; }
    public string ModId => (string?)Raw["modID"] ?? "";
    public string Script => ModId.Contains("::") ? ModId[..ModId.IndexOf("::", StringComparison.Ordinal)].Trim() : ModId;
    public string ModName => (string?)Raw["modName"] ?? "";
    public string Page => (string?)Raw["pageName"] ?? "";
    public string Label => (string?)Raw["optionLabel"] ?? "";
    public string State => (string?)Raw["stateName"] ?? "";
    public string Control => (string?)Raw["controlType"] ?? "";
    public int OptionIndex => Raw["optionIndex"] is JsonValue v && v.TryGetValue<int>(out var i) ? i : -1;
    public string? ValueSource => (string?)Raw["valueSource"];
    public int Sequence => Raw["sequence"] is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
    public bool Recorded => Raw["recorded"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    public bool Command => Raw["command"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    public JsonNode? Value => Raw["value"];
    public string? ValueText => (string?)Raw["valueText"];

    /// <summary>A value the user set themselves (recorded from an MCM event / host change), not a captured default.</summary>
    public bool IsUserChange => Recorded && ValueSource is { } s &&
                                (s.StartsWith("event.") || s.StartsWith("host.userChange") || s.StartsWith("menu.option"));
}

public sealed class McmMemProfile
{
    public required string Name { get; init; }
    public required string Rel { get; init; }
    public required string FullPath { get; init; }
    public required string Layer { get; init; }
    public required JsonObject Root { get; init; }
    public List<McmMemEntry> Entries { get; } = [];
}

/// <summary>MCM Memory (Nexus 189722): profiles in SKSE\Plugins\MCMMemory\Profiles\*.json, the active one named in
/// SKSE\Plugins\MCMMemory\Settings.json. Read through the virtual Data folder (the copies the game sees).</summary>
public sealed class McmMemoryState
{
    public const string ProfilesDir = "skse/plugins/mcmmemory/profiles/";
    public const string SettingsRel = "skse/plugins/mcmmemory/settings.json";
    public List<McmMemProfile> Profiles { get; } = [];
    public string? Active { get; private set; }
    public JsonObject? Settings { get; private set; }
    public bool Installed { get; private set; }

    public McmMemProfile? ActiveProfile => Profiles.FirstOrDefault(p => p.Name.Equals(Active, StringComparison.OrdinalIgnoreCase));

    public static McmMemoryState Load(VirtualData v)
    {
        var st = new McmMemoryState { Installed = v.Winner("skse/plugins/mcmmemory.dll") != null };
        if (v.Winner(SettingsRel) is { Loose: true } s && JsonNode.Parse(File.ReadAllText(SkyrimNet.SnFiles.Openable(s.FullPath))) is JsonObject so)
        {
            st.Settings = so;
            st.Active = (string?)so["activeProfile"];
        }
        foreach (var (rel, provs) in v.Files)
        {
            if (!rel.StartsWith(ProfilesDir) || !rel.EndsWith(".json") || rel[ProfilesDir.Length..].Contains('/')) continue;
            var w = provs[^1];
            if (!w.Loose) continue;
            JsonObject? root;
            try { root = JsonNode.Parse(File.ReadAllText(SkyrimNet.SnFiles.Openable(w.FullPath))) as JsonObject; }
            catch (Exception) { continue; }
            if (root == null) continue;
            var p = new McmMemProfile { Name = Path.GetFileNameWithoutExtension(w.FullPath), Rel = rel, FullPath = w.FullPath, Layer = w.Layer, Root = root };
            if (root["settings"] is JsonArray arr)
                foreach (var e in arr.OfType<JsonObject>()) p.Entries.Add(new McmMemEntry { Raw = e });
            st.Profiles.Add(p);
        }
        return st;
    }

    /// <summary>Normalised text for matching labels and pages across MCM Memory (raw, often $keys) and Concord (translated):
    /// translation applied, formatting tags and {placeholders} removed, case and punctuation ignored.</summary>
    public static string Norm(string? s, Func<string, string> tr)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = Regex.Replace(s, "<[^>]+>", "");
        s = tr(s.Trim());
        s = Regex.Replace(s, "<[^>]+>", "");
        s = Regex.Replace(s, @"\{[^}]*\}", "");
        return Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();
    }

    /// <summary>The options among entries that share one label. An option = every entry of one (page, option index) - a
    /// recorded action can repeat - plus the entries of the menu's start view (page "") at the same option index when
    /// exactly one named page has it: a menu that shows a page's content before a page is picked is recorded on both, and
    /// both copies must be read and written as one option. Ordered by option index.</summary>
    public static List<List<T>> Options<T>(IEnumerable<T> sameLabel, Func<T, string> page, Func<T, int> optionIndex)
    {
        var groups = sameLabel.GroupBy(x => (Page: page(x), Index: optionIndex(x))).ToList();
        var named = groups.Where(g => g.Key.Page.Length > 0).Select(g => g.ToList()).ToList();
        var result = new List<List<T>>(named);
        foreach (var start in groups.Where(g => g.Key.Page.Length == 0))
        {
            var twins = named.Where(o => optionIndex(o[0]) == start.Key.Index).ToList();
            if (twins.Count == 1) twins[0].AddRange(start);
            else result.Add(start.ToList());
        }
        return result.OrderBy(o => o.Min(optionIndex)).ThenBy(o => page(o[0]), StringComparer.Ordinal).ToList();
    }
}
