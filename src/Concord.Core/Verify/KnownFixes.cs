using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One crash location a fix is made for: a module+offset pattern, and the game runtime its offset belongs to
/// (null: any runtime, for a DLL's own offset or a pattern that names no offset).</summary>
public sealed record CrashAt(Regex At, string? Runtime);

/// <summary>One fix mod and the signatures it is made for (rules\knownfixes.json). Own: made by Concord's author.</summary>
public sealed record KnownFix(string Id, string Name, string Author, bool Own, string Url, string Fixes, string Source,
    IReadOnlyList<CrashAt> Crash, IReadOnlyList<Regex> Stack, IReadOnlyList<Regex> Log)
{
    /// <summary>What a version adds or works with ("1.1.0 adds SE 1.5.97 + VR"); empty = nothing to say.</summary>
    public string Note { get; init; } = "";

    /// <summary>Patterns that must ALL be in the crash log (beside one of Stack, when given).</summary>
    public IReadOnlyList<Regex> StackAll { get; init; } = [];

    /// <summary>Patterns over the lines of the SKSE plugin check ('concord dlls', verify): "FILE: verdict basis: why",
    /// "Address Library: no versionlib-....bin".</summary>
    public IReadOnlyList<Regex> Dll { get; init; } = [];

    /// <summary>Patterns over the Papyrus log's error groups ("Script: message").</summary>
    public IReadOnlyList<Regex> Papyrus { get; init; } = [];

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
            // "crash": a pattern (any runtime) or {"at": pattern, "runtime": "1.6.1170"} (an offset of that game build)
            var crash = (n["match"]?["crash"] as JsonArray ?? []).Select(x => x switch
            {
                JsonObject c when c["at"]?.GetValue<string>() is { } at => new CrashAt(new Regex(at, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), c["runtime"]?.GetValue<string>()),
                JsonValue v when v.GetValue<string>() is { } at => new CrashAt(new Regex(at, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), null),
                _ => null,
            }).OfType<CrashAt>().ToList();
            var url = Environment.GetEnvironmentVariable("CONCORD_" + Regex.Replace(id, "[^A-Za-z0-9]", "_").ToUpperInvariant() + "_URL")
                      ?? PrivatePack.Setting(id.Replace('-', '_') + "_url") ?? n["url"]?.GetValue<string>() ?? "";
            byId[id] = new KnownFix(id, name, n["author"]?.GetValue<string>() ?? "?", n["own"]?.GetValue<bool>() == true, url,
                n["fixes"]?.GetValue<string>() ?? "", n["source"]?.GetValue<string>() ?? "", crash, R("stack"), R("log"))
            {
                Note = n["note"]?.GetValue<string>() ?? "", StackAll = R("stack_all"), Dll = R("dll"), Papyrus = R("papyrus"),
            };
        }
        return byId.Values.ToList();
    }

    /// <summary>The game build a crash log was written on ("Skyrim SSE v1.7.104" by Crash Logger, "SkyrimSE v1.6.1170" by
    /// Trainwreck) as "1.7.104"; "vr" for Skyrim VR; null when the log does not say.</summary>
    public static string? Runtime(string logText)
    {
        var m = RuntimeLine.Match(logText);
        if (!m.Success) return null;
        return m.Groups["vr"].Success ? "vr" : m.Groups["v"].Value;
    }

    private static readonly Regex RuntimeLine = new(@"^Skyrim ?(?:SSE |SE |(?<vr>VR ?))?v(?<v>\d+\.\d+\.\d+)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>The fixes made for a crash at <paramref name="location"/> ("SkyrimSE.exe+01B4D9F"); logText (the crash
    /// log's text, for a fix that names a call-stack frame or an offset of one game build) is read at most once. An
    /// offset given for one runtime matches only a log written on that runtime.</summary>
    public static List<KnownFix> ForCrash(IReadOnlyList<KnownFix> fixes, string location, Func<string> logText)
    {
        string? text = null;
        string? runtime = null;
        var runtimeRead = false;
        bool At(CrashAt c)
        {
            if (!c.At.IsMatch(location)) return false;
            if (c.Runtime == null) return true;
            if (!runtimeRead) { runtime = Runtime(text ??= logText()); runtimeRead = true; }
            return runtime != null && (runtime == c.Runtime || runtime.StartsWith(c.Runtime + ".", StringComparison.Ordinal));
        }
        return fixes.Where(f => f.Crash.Count > 0 && f.Crash.Any(At) &&
                                (f.Stack.Count == 0 || f.Stack.Any(r => r.IsMatch(text ??= logText()))) &&
                                f.StackAll.All(r => r.IsMatch(text ??= logText()))).ToList();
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

    /// <summary>The fixes whose SKSE plugin check patterns match one of the lines (<see cref="DllLines"/>).</summary>
    public static List<KnownFix> ForDlls(IReadOnlyList<KnownFix> fixes, IEnumerable<string> lines) => Match(fixes, f => f.Dll, lines);

    /// <summary>The fixes whose Papyrus patterns match one of the error groups ("Script: message").</summary>
    public static List<KnownFix> ForPapyrus(IReadOnlyList<KnownFix> fixes, IEnumerable<string> lines) => Match(fixes, f => f.Papyrus, lines);

    private static List<KnownFix> Match(IReadOnlyList<KnownFix> fixes, Func<KnownFix, IReadOnlyList<Regex>> kind, IEnumerable<string> lines)
    {
        var with = fixes.Where(f => kind(f).Count > 0).ToList();
        if (with.Count == 0) return [];
        var hit = new HashSet<KnownFix>();
        foreach (var l in lines)
            foreach (var f in with)
                if (!hit.Contains(f) && kind(f).Any(r => r.IsMatch(l))) hit.Add(f);
        return with.Where(hit.Contains).ToList();
    }

    /// <summary>The lines the "dll" patterns read: one per winning SKSE plugin ("FILE: verdict basis: why") and, when a
    /// plugin needs Address Library and the database file of this runtime is in no enabled mod,
    /// "Address Library: no versionlib-1-7-104-0.bin".</summary>
    public static List<string> DllLines(IEnumerable<Deps.SkseDllRow> rows, string? runtime, Func<string, bool> hasFile)
    {
        var list = rows.Where(r => r.Wins).ToList();
        var lines = list.Select(r => $"{Path.GetFileName(r.File)}: {r.Verdict} {r.Basis}: {r.Why}").ToList();
        if (runtime != null && list.Any(r => r.Basis.StartsWith("Address Library", StringComparison.Ordinal)) &&
            Formats.AddressLibrary.FileName(runtime) is var bin && !hasFile("skse/plugins/" + bin))
            lines.Add($"Address Library: no {bin}");
        return lines;
    }

    private static readonly Regex MdLink = new(@"\[(?<n>[^\]]+)\]\((?<u>https?://[^)\s]+)\)", RegexOptions.CultureInvariant);

    /// <summary>LOOT's own fix suggestions, passed through: a masterlist message (error / warn / say) or a missing
    /// requirement that links a page, in the KNOWN FIX line format ("by LOOT's masterlist").</summary>
    public static List<string> FromLoot(Deps.LootReport r)
    {
        var lines = new List<string>();
        foreach (var p in r.Plugins.Where(p => p.Active))
            foreach (var f in p.Findings.Where(f => f.Kind is "error" or "warn" or "say" or "requirement"))
            {
                var m = MdLink.Match(f.Text);
                if (!m.Success) continue;
                var what = MdLink.Replace(f.Text, x => x.Groups["n"].Value).Replace('\n', ' ').Trim();
                lines.Add($"KNOWN FIX: {m.Groups["n"].Value} by LOOT's masterlist ({m.Groups["u"].Value}) - {p.Plugin}: {(what.Length > 300 ? what[..300] + "..." : what)}");
            }
        return lines.Distinct().ToList();
    }
}
