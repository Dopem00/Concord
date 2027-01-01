using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Deps;

/// <summary>A line of health.json's missing_masters: Plugin needs Master. Here = the master is on this PC, so it is turned on and
/// not installed; Mod = the mod folder that has it and is switched off itself (null: only the plugin's tick is missing).</summary>
public sealed partial record MissingMaster(string Plugin, string Master, string? Mod, bool Here)
{
    // the plugin ends with its extension: "What it needs now.esp" and "Lamp.esp - Glow Patch.esp" are names too
    [GeneratedRegex(@"^(?<p>.+?\.[eE][sS][pmlPML]) needs (?<m>.+?) \(not active(?<here>: (the mod ""(?<mod>.+)""|.+) has it, but (?<what>that mod|the plugin) is switched off)?\)$")]
    private static partial Regex Line();

    /// <summary>Null for a line that says something else (a plugin without a file).</summary>
    public static MissingMaster? Read(string line) => Line().Match(line) is not { Success: true } m ? null
        : new(m.Groups["p"].Value, m.Groups["m"].Value, m.Groups["what"].Value == "that mod" ? m.Groups["mod"].Value : null, m.Groups["here"].Success);

    /// <summary>What the last dependency check wrote; none when it has not run or cannot be read.</summary>
    public static List<MissingMaster> Last(string stateDir) => Known(stateDir) ?? [];

    /// <summary>The same, null when that check has not run or its note cannot be read: nobody knows then.</summary>
    internal static List<MissingMaster>? Known(string stateDir)
    {
        var file = Path.Combine(stateDir, "health.json");
        try
        {
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["missing_masters"] is JsonArray a
                ? a.Select(x => Read(x?.ToString() ?? "")).OfType<MissingMaster>().ToList() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>What to do about the masters a plugin misses: 'turn on the mod "B" and install C.esm'.</summary>
    public static string Do(string plugin, IEnumerable<string> masters, IReadOnlyList<MissingMaster>? known)
    {
        var (on, get) = (new List<string>(), new List<string>());
        foreach (var name in masters)
        {
            var m = known?.FirstOrDefault(k => k.Here && k.Plugin.Equals(plugin, StringComparison.OrdinalIgnoreCase) && k.Master.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (m == null) get.Add(name);
            else on.Add(m.Mod != null ? $"the mod \"{m.Mod}\"" : name);
        }
        var steps = new List<string>();
        if (on.Count > 0) steps.Add("turn on " + string.Join(", ", on.Distinct()));
        if (get.Count > 0) steps.Add("install " + string.Join(", ", get));
        return string.Join(" and ", steps);
    }
}

/// <summary>Concord's own check of the masters (deps, extract), which needs no houseCARL. Old: the list is not the one it
/// read any more. Mods: the mod of each plugin it read.</summary>
public sealed record MasterCheck(List<MissingMaster> Missing, DateTime When, bool Old, IReadOnlyDictionary<string, string> Mods)
{
    /// <summary>Null when the check has not run, or its note cannot be read.</summary>
    public static MasterCheck? Read(Workspace ws)
    {
        if (MissingMaster.Known(ws.StateDir) is not { } missing) return null;
        var when = File.GetLastWriteTime(Path.Combine(ws.StateDir, "health.json"));
        var mods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try { foreach (var p in Json.Read<List<PluginSummary>>(Path.Combine(ws.StateDir, "plugins.json")) ?? []) mods[p.Name] = p.Layer; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
        return new(missing, when, ListChanged(ws, when, mods), mods);
    }

    /// <summary>MO2 writes its lists anew even when nothing in them changed, so a newer date alone means nothing: the ticked
    /// plugins, and the mods they came from, are compared with what the check read.</summary>
    private static bool ListChanged(Workspace ws, DateTime when, Dictionary<string, string> read)
    {
        try
        {
            var profile = ws.OpenProfile(new Instance(ws.Config.Instance));
            if (!new[] { "plugins.txt", "modlist.txt" }.Any(f => File.GetLastWriteTime(Path.Combine(profile.Path, f)) > when)) return false;
            // a ticked plugin without a file, or with a damaged one, has a line of its own ("X.esp: ...")
            var health = Json.Read<Health>(Path.Combine(ws.StateDir, "health.json"));
            var named = (health?.MissingMasters ?? []).Concat(health?.UnreadableFiles ?? []).ToList();
            var now = VirtualData.ActivePluginsInOrder(profile, read.ContainsKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var on = profile.EnabledModsLowToHigh().Append(VirtualData.GameLayer).Append(VirtualData.OverwriteLayer).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return read.Any(p => !now.Contains(p.Key) || !on.Contains(p.Value))
                || now.Any(p => !read.ContainsKey(p) && !named.Any(l => l.StartsWith(p + ": ", StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException) { return false; }
    }
}
