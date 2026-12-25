using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One crash location a fix is made for, or one frame on its call stack: a pattern, and the game runtime it belongs
/// to (null: any runtime, for a DLL's own offset or a pattern that names no offset). Id: the pattern reads the Address
/// Library id ("104661+0x2ED"), which stays the same when a game update moves the offset; SE and VR number their
/// functions differently from AE, so an id always has its runtime ("ae", "1.5.97", "vr").</summary>
public sealed record CrashAt(Regex At, string? Runtime, bool Id = false);

/// <summary>One fix mod and the signatures it is made for (rules\knownfixes.json). Own: made by Concord's author.</summary>
public sealed record KnownFix(string Id, string Name, string Author, bool Own, string Url, string Fixes, string Source,
    IReadOnlyList<CrashAt> Crash, IReadOnlyList<CrashAt> Stack, IReadOnlyList<Regex> Log)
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

    /// <summary>Files that prove the fix is installed ("installed_by": a DLL under SKSE\Plugins or a plugin file in
    /// Data), whatever the mod folder is called: an all-in-one bundle or a renamed folder counts too.</summary>
    public IReadOnlyList<string> InstalledBy { get; init; } = [];

    /// <summary>Ids of other fixes that may match the same crash and work beside this one ("beside"): a window that shows
    /// both does not tell the player to use only one of them.</summary>
    public IReadOnlyList<string> Beside { get; init; } = [];

    /// <summary>"KNOWN FIX: name by author (page) - what it fixes (note)".</summary>
    public string Line => $"KNOWN FIX: {Name} by {Author}{(Url.Length > 0 ? $" ({Url})" : " (not on a public page yet)")} - {Fixes}{(Note.Length > 0 ? $" ({Note})" : "")}";
}

/// <summary>A known fix as the JSON reports carry it (crashes.json groups, skse-dlls.json; M4, M8): what a window shows
/// without the match patterns. Line is the "KNOWN FIX: ..." sentence; Source where the match comes from.</summary>
public sealed record KnownFixRef(string Id, string Name, string Url, bool Own, string Line, string Source)
{
    /// <summary>The enabled mod that has the fix (by its file, <see cref="KnownFix.InstalledBy"/>, or a mod folder named
    /// like the fix); null = not installed in this profile, or not checked.</summary>
    public string? InstalledIn { get; init; }
    /// <summary>The file that shows it ("SKSE/Plugins/DoorPathNullCellFix.dll").</summary>
    public string? InstalledFile { get; init; }
    /// <summary>About when it came into the list: the newer of the file's creation and write time ("s" format).</summary>
    public string? InstalledAt { get; init; }
    /// <summary>For a crash: it crashed this way again after InstalledAt (the fix did not cover it, or another cause).
    /// False: every crash of the group is older than the fix (fixed since, most likely).</summary>
    public bool CrashedSince { get; init; }
    /// <summary>Both times are known (the install time and the group's newest crash), so CrashedSince says something.
    /// False: an archive, a match by folder name or a check without a crash; the answer then names the fix as installed
    /// and says nothing about older or newer (Grok p351 (2)).</summary>
    public bool OrderKnown { get; init; }
    /// <summary>Ids of other fixes for the same crash that work beside this one (<see cref="KnownFix.Beside"/>); null = none named.</summary>
    public IReadOnlyList<string>? Beside { get; init; }

    public static KnownFixRef Of(KnownFix f) => new(f.Id, f.Name, f.Url, f.Own, f.Line, f.Source) { Beside = f.Beside.Count > 0 ? f.Beside : null };

    /// <summary>With the installed check on the profile's files; lastCrash = the group's newest crash (null: not a crash).</summary>
    public static KnownFixRef Of(KnownFix f, Vfs.VirtualData? data, DateTime? lastCrash = null)
    {
        var r = Of(f);
        if (data == null || KnownFixes.Installed(f, data) is not { } i) return r;
        return r with
        {
            InstalledIn = i.Mod, InstalledFile = i.File, InstalledAt = i.At?.ToString("s"),
            CrashedSince = lastCrash != null && i.At != null && lastCrash > i.At,
            OrderKnown = lastCrash != null && i.At != null,
        };
    }

    /// <summary>The line an answer prints: the KNOWN FIX sentence, or what is installed and whether it crashed since.</summary>
    public string Say => InstalledIn == null ? Line
        : $"INSTALLED FIX: {Name} is in the list already (mod \"{InstalledIn}\"{(InstalledFile != null ? $", {InstalledFile}" : "")}" +
          $"{(InstalledAt != null ? $", since about {InstalledAt[..10]}" : "")})" +
          (!OrderKnown ? ""
           : CrashedSince ? " - it crashed this way AFTER that: the fix did not cover this crash, or the fix is not loading (check its SKSE log)"
           : " - this crash is older than the fix: mark it fixed when it does not come back");
}

/// <summary>One mod of a known cause: File is what shows it in a list. In: the enabled mod that has the file, null = not in
/// this profile (or not looked).</summary>
public sealed record CauseMod(string Name, string? Version, string Url, string File)
{
    public string? In { get; init; }
}

/// <summary>A crash whose cause is known and that no fix mod covers (rules\knownfixes.json "causes"): the mods that make it
/// together. A match says "check if you have both", never "this is it": the same code can crash for another reason.</summary>
public sealed record KnownCause(KnownFix Match, string Say, string Do, IReadOnlyList<CauseMod> Mods);

/// <summary>A known cause as crashes.json carries it, with which of its mods are in the profile.</summary>
public sealed record KnownCauseRef(string Id, string Title, string Say, string Do, string Source, List<CauseMod> Mods)
{
    public static KnownCauseRef Of(KnownCause c, Vfs.VirtualData? data) => new(c.Match.Id, c.Match.Name, c.Say, c.Do, c.Match.Source,
        c.Mods.Select(m => m with { In = data == null ? null : KnownFixes.Provides(m.File, data)?.Layer }).ToList());

    /// <summary>"known cause, check if you have both mods" (or "the mod", "all 3 mods").</summary>
    public string Head => "known cause, check if you have " + Mods.Count switch { 1 => "the mod", 2 => "both mods", var n => $"all {n} mods" };

    /// <summary>What the profile says about it: "Dynamic Candles NG: in your list; Dynamic Footprints: not in this list".</summary>
    public string Have => string.Join("; ", Mods.Select(m => $"{m.Name}: " +
        (m.In == null ? "not in this list" : m.In == m.Name ? "in your list" : $"in your list (mod \"{m.In}\")")));

    public string Line => $"KNOWN CAUSE, {Head[(Head.IndexOf(", ", StringComparison.Ordinal) + 2)..]}: {Title}. {Say} {Have}. {Do}";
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

    private static JsonObject Root()
    {
        var file = FileOverride ?? Path.Combine(Map.Rules.Dir(), "knownfixes.json");
        JsonObject root;
        try { root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))?.AsObject() ?? new JsonObject() : new JsonObject(); }
        catch (System.Text.Json.JsonException e) { throw new InvalidDataException($"{file}: not valid JSON ({e.Message})"); }
        if (root["fixes"] is not JsonArray) root["fixes"] = new JsonArray();
        if (root["causes"] is not JsonArray) root["causes"] = new JsonArray();
        if (FileOverride == null) PrivatePack.Overlay("knownfixes.json", root);
        return root;
    }

    /// <summary>Every known fix: the shipped file, then each private pack's entries (the same id is replaced).</summary>
    public static List<KnownFix> Load()
    {
        var root = Root();
        var byId = new Dictionary<string, KnownFix>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in root["fixes"]!.AsArray().OfType<JsonObject>())
        {
            var id = n["id"]?.GetValue<string>() ?? "";
            var name = n["name"]?.GetValue<string>() ?? "";
            if (id.Length == 0 || name.Length == 0) continue;
            List<Regex> R(string k) => Patterns(n, k);
            var url = Environment.GetEnvironmentVariable("CONCORD_" + Regex.Replace(id, "[^A-Za-z0-9]", "_").ToUpperInvariant() + "_URL")
                      ?? PrivatePack.Setting(id.Replace('-', '_') + "_url") ?? n["url"]?.GetValue<string>() ?? "";
            byId[id] = new KnownFix(id, name, n["author"]?.GetValue<string>() ?? "?", n["own"]?.GetValue<bool>() == true, url,
                n["fixes"]?.GetValue<string>() ?? "", n["source"]?.GetValue<string>() ?? "", Places(n, "crash"), Places(n, "stack"), R("log"))
            {
                Note = n["note"]?.GetValue<string>() ?? "", StackAll = R("stack_all"), Dll = R("dll"), Papyrus = R("papyrus"),
                InstalledBy = (n["installed_by"] as JsonArray ?? []).Select(x => x?.GetValue<string>()).OfType<string>().ToList(),
                Beside = (n["beside"] as JsonArray ?? []).Select(x => x?.GetValue<string>()).OfType<string>().ToList(),
            };
        }
        return byId.Values.ToList();
    }

    private static List<Regex> Patterns(JsonObject n, string k) => (n["match"]?[k] as JsonArray ?? []).Select(x => x?.GetValue<string>()).OfType<string>()
        .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToList();

    /// <summary>"crash" and "stack": a pattern (any runtime), {"at": pattern, "runtime": "1.6.1170"} (an offset of that game
    /// build) or {"id": "104661+0x2ED", "runtime": "ae"} (an Address Library id, with or without the offset inside it).</summary>
    private static List<CrashAt> Places(JsonObject n, string k) => (n["match"]?[k] as JsonArray ?? []).Select(x => x switch
    {
        JsonObject c when c["id"]?.GetValue<string>() is { } id => IdPlace.Match(id) is { Success: true } m && c["runtime"]?.GetValue<string>() is { } rt
            ? new CrashAt(new Regex($@"(?<!\d){m.Groups["id"].Value}\+0x{(m.Groups["off"].Success ? $@"0*{m.Groups["off"].Value}\b" : "")}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), rt, true)
            : null,
        JsonObject c when c["at"]?.GetValue<string>() is { } at => new CrashAt(new Regex(at, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), c["runtime"]?.GetValue<string>()),
        JsonValue v when v.GetValue<string>() is { } at => new CrashAt(new Regex(at, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), null),
        _ => null,
    }).OfType<CrashAt>().ToList();

    private static readonly Regex IdPlace = new(@"^(?<id>\d+)(?:\+0x0*(?<off>[0-9A-F]+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Every known cause ("causes": crashes that are understood but have no fix mod), packs laid over it as in Load.</summary>
    public static List<KnownCause> Causes()
    {
        var byId = new Dictionary<string, KnownCause>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in Root()["causes"]!.AsArray().OfType<JsonObject>())
        {
            string S(string k) => n[k]?.GetValue<string>() ?? "";
            if (S("id").Length == 0 || S("title").Length == 0) continue;
            var match = new KnownFix(S("id"), S("title"), "", false, "", "", S("source"), Places(n, "crash"), Places(n, "stack"), []) { StackAll = Patterns(n, "stack_all") };
            byId[S("id")] = new KnownCause(match, S("say"), S("do"), (n["mods"] as JsonArray ?? []).OfType<JsonObject>().Select(m =>
                new CauseMod(m["name"]?.GetValue<string>() ?? "", m["version"]?.GetValue<string>(), m["url"]?.GetValue<string>() ?? "", m["file"]?.GetValue<string>() ?? "")).ToList());
        }
        return byId.Values.ToList();
    }

    /// <summary>The known causes of a crash at <paramref name="location"/>, matched as <see cref="ForCrash"/> matches fixes.</summary>
    public static List<KnownCause> CausesOf(IReadOnlyList<KnownCause> causes, string location, Func<string> logText)
    {
        var hit = ForCrash(causes.Select(c => c.Match).ToList(), location, logText);
        return causes.Where(c => hit.Contains(c.Match)).ToList();
    }

    /// <summary>Is the fix installed in this profile: the winning copy of one of its files (a DLL name is looked up under
    /// SKSE\Plugins, a plugin file in Data), else an enabled mod folder named exactly like the fix. Mod = the layer that
    /// provides it; At = the newer of the file's creation and write time (an MO2 install makes the file; a later
    /// update in place writes it), null for a file inside an archive or a match by folder name.</summary>
    public static (string Mod, string? File, DateTime? At)? Installed(KnownFix f, Vfs.VirtualData data)
    {
        foreach (var name in f.InstalledBy)
        {
            var rel = name.Contains('/') || name.Contains('\\') ? name
                : Paths.Ext(name) is ".dll" ? "SKSE/Plugins/" + name : name;
            if (Provides(rel, data) is not { } w) continue;
            DateTime? at = null;
            if (w.Archive == null && File.Exists(w.FullPath))
            {
                var (c, m) = (File.GetCreationTime(w.FullPath), File.GetLastWriteTime(w.FullPath));
                at = c > m ? c : m;
            }
            return (w.Layer, rel.Replace('\\', '/'), at);
        }
        return data.LayerDirs.ContainsKey(f.Name) ? (f.Name, null, null) : null;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Vfs.VirtualData, Dictionary<string, Vfs.Provider?>> Hosted = new();

    /// <summary>The mod whose copy of a file the game uses. An SKSE DLL also counts from a folder below SKSE\Plugins when a DLL the
    /// game loads names that folder ("SKSE\Plugins\Legacy" in SKSE-Bridge.dll): such a loader starts the DLLs in it. A DLL in
    /// any other folder there (a backup) is not used, so it does not count.</summary>
    public static Vfs.Provider? Provides(string rel, Vfs.VirtualData data)
    {
        const string dir = "skse/plugins/";
        if (data.Winner(rel) is { } w) return w;
        var norm = Paths.Norm(rel);
        if (!norm.StartsWith(dir, StringComparison.Ordinal) || Paths.Ext(norm) != ".dll" || norm.IndexOf('/', dir.Length) >= 0) return null;
        var memo = Hosted.GetOrCreateValue(data);
        lock (memo)
        {
            if (!memo.TryGetValue(norm, out var host)) memo[norm] = host = Find();
            return host;
        }

        Vfs.Provider? Find()
        {
            var name = norm[(dir.Length - 1)..];
            var below = data.Files.Where(f => f.Value.Count > 0 && f.Value[^1].Loose && f.Key.Length > dir.Length + name.Length - 1 &&
                f.Key.StartsWith(dir, StringComparison.Ordinal) && f.Key.EndsWith(name, StringComparison.Ordinal)).ToList();
            if (below.Count == 0) return null;
            var loaders = data.Files.Where(f => f.Value.Count > 0 && f.Value[^1].Loose && f.Key.StartsWith(dir, StringComparison.Ordinal) &&
                f.Key.EndsWith(".dll", StringComparison.Ordinal) && f.Key.IndexOf('/', dir.Length) < 0).Select(f => f.Value[^1].FullPath).ToList();
            return below.FirstOrDefault(b => loaders.Any(l => NamesFolder(l, "plugins/" + b.Key[dir.Length..^name.Length]))).Value?[^1];
        }
    }

    /// <summary>Whether a DLL holds this folder as text (one or two bytes a letter, either slash), and not only as the start of
    /// a longer name.</summary>
    private static bool NamesFolder(string dll, string folder)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(dll); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        if (bytes.Length < 2) return false;
        return new[] { System.Text.Encoding.Latin1, System.Text.Encoding.Unicode }.Any(enc => new[] { 0, enc.GetByteCount("a") - 1 }.Distinct().Any(skip =>
            Regex.IsMatch(enc.GetString(bytes, skip, bytes.Length - skip),
                Regex.Escape(folder).Replace("/", @"[\\/]{1,2}") + @"(?![\w .-])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));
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

    /// <summary>Is a log's runtime ("1.6.1170") the one an entry names: a build, or "ae" for every build of 1.6 and 1.7
    /// (they share one set of Address Library ids).</summary>
    private static bool IsRuntime(string? log, string wanted) => log != null &&
        (wanted == "ae" ? log.StartsWith("1.6.", StringComparison.Ordinal) || log.StartsWith("1.7.", StringComparison.Ordinal)
         : log == wanted || log.StartsWith(wanted + ".", StringComparison.Ordinal));

    /// <summary>The Address Library id and the offset inside it that Crash Logger writes behind the frame of a crash in the
    /// game itself ("SkyrimSE.exe+14AA7ED ... -> 104661+0x2ED"), as "104661+0x2ED"; empty when the log has none.</summary>
    public static string AddressIdOf(string location, string logText)
    {
        var p = location.Split('+');
        if (p.Length != 2 || !p[0].StartsWith("Skyrim", StringComparison.OrdinalIgnoreCase)) return "";
        var m = Regex.Match(logText, $@"^\s*\[[^\r\n]*?\s{Regex.Escape(p[0])}\+0*{Regex.Escape(p[1].TrimStart('0'))}\b[^\r\n]*?\s->\s*(?<id>\d+\+0x[0-9A-F]+)\b",
            RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return m.Success ? m.Groups["id"].Value : "";
    }

    /// <summary>The fixes made for a crash at <paramref name="location"/> ("SkyrimSE.exe+01B4D9F"); logText (the crash
    /// log's text, for a fix that names a call-stack frame, an Address Library id or an offset of one game build) is read
    /// at most once. An offset or id given for one runtime matches only a log written on that runtime.</summary>
    public static List<KnownFix> ForCrash(IReadOnlyList<KnownFix> fixes, string location, Func<string> logText)
    {
        string? text = null;
        string? runtime = null, id = null;
        var runtimeRead = false;
        bool On(string? wanted)
        {
            if (wanted == null) return true;
            if (!runtimeRead) { runtime = Runtime(text ??= logText()); runtimeRead = true; }
            return IsRuntime(runtime, wanted);
        }
        bool At(CrashAt c) => c.At.IsMatch(c.Id ? id ??= AddressIdOf(location, text ??= logText()) : location) && On(c.Runtime);
        bool OnStack(CrashAt c) => c.At.IsMatch(text ??= logText()) && On(c.Runtime);
        return fixes.Where(f => f.Crash.Count > 0 && f.Crash.Any(At) &&
                                (f.Stack.Count == 0 || f.Stack.Any(OnStack)) &&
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
