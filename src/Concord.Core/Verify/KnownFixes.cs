using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One fix mod and the signatures it is made for (rules\knownfixes.json). Own: made by Concord's author.</summary>
public sealed record KnownFix(string Id, string Name, string Author, bool Own, string Url, string Fixes, string Source,
    IReadOnlyList<Regex> Crash, IReadOnlyList<Regex> Stack, IReadOnlyList<Regex> Log)
{
    /// <summary>What a version adds or works with ("1.1.0 adds SE 1.5.97 + VR"); empty = nothing to say.</summary>
    public string Note { get; init; } = "";

    /// <summary>"KNOWN FIX: name by author (page) - what it fixes (note)".</summary>
    public string Line => $"KNOWN FIX: {Name} by {Author}{(Url.Length > 0 ? $" ({Url})" : " (not on a public page yet)")} - {Fixes}{(Note.Length > 0 ? $" ({Note})" : "")}";
}

/// <summary>Fix mods an answer recommends by name when its check finds their problem: the signatures in
/// rules\knownfixes.json, with every private pack's knownfixes.json laid over it. Answers name a matching fix before
/// anything else. A link that is not public yet is empty (named without a link); a pack setting "&lt;id&gt;_url" (dashes
/// as underscores) or CONCORD_&lt;ID&gt;_URL fills it.</summary>
public static class KnownFixes
{
    /// <summary>Strings of 4096+ bytes on a Papyrus stack or in the save: the save fails to load (engine ID 104661).</summary>
    public const string LongStringFixName = "Papyrus Long String Fix";

    /// <summary>Its public page (1.1.0 adds SE 1.5.97 + VR beside AE).</summary>
    public const string LongStringFixUrl = "https://www.nexusmods.com/skyrimspecialedition/mods/203904";

    public static string LongStringFix()
    {
        var url = Environment.GetEnvironmentVariable("CONCORD_LONG_STRING_FIX_URL") ?? PrivatePack.Setting("long_string_fix_url") ?? LongStringFixUrl;
        return $"install the SKSE plugin \"{LongStringFixName}\"{(url.Length > 0 ? $" ({url})" : " (not on a public page yet)")}: it lets the game load " +
               "Papyrus strings of 4096+ bytes; also fix the script that builds such a long string";
    }

    /// <summary>Tests point this at their own file (null = rules\knownfixes.json beside concord.exe, plus the packs).</summary>
    public static string? FileOverride { get; set; }

    /// <summary>Every known fix: the shipped file, then each private pack's entries (the same id is replaced).</summary>
    public static List<KnownFix> Load()
    {
        var file = FileOverride ?? Path.Combine(Map.Rules.Dir(), "knownfixes.json");
        JsonObject root;
        try { root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))?.AsObject() ?? new JsonObject() : new JsonObject(); }
        catch (System.Text.Json.JsonException e) { throw new InvalidDataException($"{file}: not valid JSON ({e.Message})"); }
        if (root["fixes"] is not JsonArray) root["fixes"] = new JsonArray();
        if (FileOverride == null) PrivatePack.Overlay("knownfixes.json", root);
        var byId = new Dictionary<string, KnownFix>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in root["fixes"]!.AsArray().OfType<JsonObject>())
        {
            var id = n["id"]?.GetValue<string>() ?? "";
            var name = n["name"]?.GetValue<string>() ?? "";
            if (id.Length == 0 || name.Length == 0) continue;
            List<Regex> R(string k) => (n["match"]?[k] as JsonArray ?? []).Select(x => x?.GetValue<string>()).OfType<string>()
                .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToList();
            var url = Environment.GetEnvironmentVariable("CONCORD_" + Regex.Replace(id, "[^A-Za-z0-9]", "_").ToUpperInvariant() + "_URL")
                      ?? PrivatePack.Setting(id.Replace('-', '_') + "_url") ?? n["url"]?.GetValue<string>() ?? "";
            byId[id] = new KnownFix(id, name, n["author"]?.GetValue<string>() ?? "?", n["own"]?.GetValue<bool>() == true, url,
                n["fixes"]?.GetValue<string>() ?? "", n["source"]?.GetValue<string>() ?? "", R("crash"), R("stack"), R("log")) { Note = n["note"]?.GetValue<string>() ?? "" };
        }
        return byId.Values.ToList();
    }

    /// <summary>The fixes made for a crash at <paramref name="location"/> ("SkyrimSE.exe+01B4D9F"); logText (the crash
    /// log's text, for a fix that names a call-stack frame) is read at most once.</summary>
    public static List<KnownFix> ForCrash(IReadOnlyList<KnownFix> fixes, string location, Func<string> logText)
    {
        string? text = null;
        return fixes.Where(f => f.Crash.Count > 0 && f.Crash.Any(r => r.IsMatch(location)) &&
                                (f.Stack.Count == 0 || f.Stack.Any(r => r.IsMatch(text ??= logText())))).ToList();
    }

    /// <summary>The fixes whose log patterns match one of the lines.</summary>
    public static List<KnownFix> ForLines(IReadOnlyList<KnownFix> fixes, IEnumerable<string> lines)
    {
        var withLog = fixes.Where(f => f.Log.Count > 0).ToList();
        if (withLog.Count == 0) return [];
        var hit = new HashSet<KnownFix>();
        foreach (var l in lines)
            foreach (var f in withLog)
                if (!hit.Contains(f) && f.Log.Any(r => r.IsMatch(l))) hit.Add(f);
        return withLog.Where(hit.Contains).ToList();
    }
}
