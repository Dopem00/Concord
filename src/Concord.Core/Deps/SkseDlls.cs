using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.Work;

namespace Concord.Core.Deps;

/// <summary>One SKSE plugin DLL of the list, judged against this game and SKSE (S1). Verdict: ok | refused (SKSE will not
/// load it) | helper (not a plugin: a library some plugin uses) | unknown. Wins: false when another mod's copy is the one
/// the game loads. Log: what SKSE's own log said about the file at the last game start, when it names it.</summary>
/// FutureLink: the PE link date lies in the future - set by hand, so it says nothing about when the DLL was built (and
/// it passes SKSE 2.3.1's link-date check whatever the build).
public sealed record SkseDllRow(string Mod, string File, bool Wins, string Api, string? Name, string? Version, string Linked,
    string Basis, string Verdict, string Why, string? Log, bool FutureLink = false);

/// <summary>A script whose native functions may not bind (S1, before playing) - a lead, sorted by how sure:
///   confirmed - the Papyrus log of the last session shows them unbound;
///   no-dll    - no loaded DLL names the script: its plugin is missing, or the script is a stub for an optional plugin
///               that the mod checks for first;
///   absent    - some natives' names are in none of the DLLs that name the script (a name a DLL builds at run time shows
///               here too, so this alone proves nothing).
/// Only scripts something uses are listed (attached to a record, or needed by another script). Mod = the mod whose .pex
/// wins; Providers = the DLLs that name the script.</summary>
/// Pairing = which script meets which DLL: the script's mod and compile date, the winning DLL's mod, version and link
/// date, a copy of the DLL another mod's replaces (the script's own mod shipping one that loses), and an age gap of two
/// years or more between script and DLL.
public sealed record SkseNativeRow(string Script, string Mod, List<string> Providers, List<string> Missing, int Natives, string Why,
    string Level = "absent", string? Pairing = null);

public sealed record SkseDllReport(string Taken, string? Runtime, string? Skse, string? LogFile, string? LogTime,
    List<SkseDllRow> Dlls, List<string> Notes, List<SkseNativeRow>? Natives = null, string? OtherProfile = null)
{
    /// <summary>The published fixes for what the check found (rules\knownfixes.json "dll" patterns: a missing Address
    /// Library database and the like; M8), the same ones skse-dlls.md names under "Known fixes first".</summary>
    public List<Verify.KnownFixRef> KnownFixes { get; init; } = [];

    /// <summary>Where the check looked for SKSE's log (LogFile is null when it was not there): a window says where it
    /// looked and offers the game logs folder setting (Util.GameFolders).</summary>
    public string? LogLooked { get; init; }

    /// <summary>Every value of a row's Verdict with its meaning (M8: the documented list a window maps to its words).</summary>
    public Dictionary<string, string> Verdicts { get; init; } = new()
    {
        ["ok"] = "SKSE loads it on this game version",
        ["refused"] = "SKSE will not load it on this game version or SKSE (by SKSE's own loading rules; the row's Why says which)",
        ["helper"] = "not an SKSE plugin: a library another plugin uses",
        ["unknown"] = "not judged: not a readable PE file, or version data SKSE does not know",
    };
}

/// <summary>The S1 runtime check of SKSE plugins: each DLL's declared version data (SkseDll, read at extract) judged by
/// SKSE's own loading rules for this game version, then compared with SKSE's log of the last start:
///   - SE-era plugins (SKSEPlugin_Query, no SKSEPlugin_Version) are not loaded by SKSE for AE (1.6+);
///   - xseMinimum above the installed SKSE: refused;
///   - Address Library plugins (versionIndependence bit 0) load on any runtime with an Address Library file - except that
///     SKSE 2.3.1 refuses one linked between 0x1F008600 and 0x6833AEFF (1986-06-25 .. 2025-05-25 23:59:59 UTC) that does
///     not set versionIndependenceEx bit 1 (Address Library v5): "must be recompiled for new address library" (the check
///     as disassembled in doodlum/ScrambledUpdates PR #4);
///   - signature-scanning plugins (bit 1) load anywhere;
///   - anything else loads only on a runtime in its compatibleVersions list.</summary>
public static partial class SkseDlls
{
    public static string FileFor(Workspace ws) => Path.Combine(ws.StateDir, "skse-dlls.json");

    /// <summary>The game's runtime (SkyrimSE.exe file version) and the installed SKSE (its runtime DLL's file version,
    /// "2.3.1"), or null when not found.</summary>
    public static (string? Runtime, string? Skse) Versions(Instance inst)
    {
        var exe = Path.Combine(inst.GamePath, "SkyrimSE.exe");
        var runtime = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion?.Replace(", ", ".") : null;
        string? skse = null;
        var parts = runtime?.Split('.') ?? [];
        var dll = parts.Length >= 3 ? Path.Combine(inst.GamePath, $"skse64_{parts[0]}_{parts[1]}_{parts[2]}.dll") : null;
        // SKSE's runtime DLL carries 0.<major>.<minor>.<build>: skse64_1_7_104.dll is "0, 2, 3, 1" = SKSE 2.3.1
        if (dll != null && File.Exists(dll) && FileVersionInfo.GetVersionInfo(dll) is var fv)
            skse = fv.FileMajorPart == 0 ? $"{fv.FileMinorPart}.{fv.FileBuildPart}.{fv.FilePrivatePart}"
                                         : $"{fv.FileMajorPart}.{fv.FileMinorPart}.{fv.FileBuildPart}";
        return (runtime, skse);
    }

    private static int Cmp(string a, string b) => SkseDll.Pack(a).CompareTo(SkseDll.Pack(b));

    public static (string Verdict, string Basis, string Why) Judge(SkseDllHeader h, string? runtime, string? skse)
    {
        if (h.Api == "none") return ("helper", "-", "exports neither SKSEPlugin_Version nor SKSEPlugin_Query: a library, not a plugin");
        if (h.Api == "query-only")
            return runtime != null && Cmp(runtime, "1.6.0") >= 0
                ? ("refused", "SE API", "an SE-era plugin (SKSEPlugin_Query only, no version data): SKSE for AE does not load it")
                : ("ok", "SE API", "SE-era plugin on an SE runtime");
        if (h.DataVersion != 1) return ("unknown", "?", $"version data {h.DataVersion} (SKSE knows 1)");
        if (h.XseMinimum != null && skse != null && Cmp(h.XseMinimum, skse) > 0)
            return ("refused", "SKSE minimum", $"needs SKSE {h.XseMinimum}; installed {skse}");
        if ((h.Independence & SkseDll.AddressLibraryPostAE) != 0)
        {
            var v5 = (h.IndependenceEx & SkseDll.AddressLibraryV5) != 0;
            if (!v5 && skse != null && Cmp(skse, "2.3.1") >= 0 && unchecked(h.LinkTime - 0x1F008600u) <= 0x493328FFu)
                return ("refused", "Address Library",
                    $"linked {Date(h.LinkTime)}, before 2025-05-26, and not marked for Address Library v5: SKSE {skse} refuses it " +
                    "(\"must be recompiled for new address library\") - it needs a newer build");
            return ("ok", v5 ? "Address Library v5" : "Address Library", "loads on any runtime with its Address Library file");
        }
        if ((h.Independence & SkseDll.Signatures) != 0) return ("ok", "signatures", "finds its addresses by signature: any runtime");
        var list = h.Compatible ?? [];
        if (runtime != null && list.Any(c => Cmp(c, runtime) == 0)) return ("ok", "runtime list", $"built for {runtime}");
        return ("refused", "runtime list", list.Count == 0 ? "declares no runtime it supports"
            : $"built only for {string.Join(", ", list)}; the game is {runtime ?? "?"}");
    }

    public static string Date(uint unix) => DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime.ToString("yyyy-MM-dd");

    // ".dll" in any case: DynDOLOD ships DynDOLOD.DLL
    [GeneratedRegex(@"^plugin (?<file>.+?\.[dD][lL][lL]) \((?<dv>[0-9A-Fa-f]{8}) ?(?<name>.*?) ?(?<ver>[0-9A-Fa-f]{8})\) (?<result>.+?) \(handle \d+\)\s*$")]
    private static partial Regex LogLine();

    /// <summary>SKSE's verdict per DLL file name from skse64.log ("loaded correctly", "disabled, fatal error ...",
    /// "no version data 0", ...).</summary>
    public static Dictionary<string, string> ReadLog(string file)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(file)) return map;
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        while (sr.ReadLine() is { } line)
            if (LogLine().Match(line) is { Success: true } m) map[m.Groups["file"].Value] = m.Groups["result"].Value.Trim();
        return map;
    }

    public static SkseDllReport Build(Map.MapContext ctx, Instance inst, string? myGames = null)
    {
        var (runtime, skse) = Versions(inst);
        var logFile = Path.Combine(myGames ?? Verify.GameLogs.DefaultMyGames(), "SKSE", "skse64.log");
        var log = ReadLog(logFile);
        var rows = new List<SkseDllRow>();
        foreach (var (mod, cat) in ctx.Catalogs.OrderBy(kv => ctx.Inventory.ModsByName.GetValueOrDefault(kv.Key)?.Priority ?? 0))
            foreach (var d in cat.SksePlugins)
            {
                var wins = ctx.Data.Winner(d.Path)?.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase) ?? false;
                var file = Path.GetFileName(d.Path);
                var said = wins ? log.GetValueOrDefault(file) : null;
                if (d.Header is not { } h)
                {
                    rows.Add(new SkseDllRow(mod, d.Path, wins, "?", null, null, "?", "?", "unknown", "not a readable PE file", said));
                    continue;
                }
                var (verdict, basis, why) = Judge(h, runtime, skse);
                var future = DateTimeOffset.FromUnixTimeSeconds(h.LinkTime) > DateTimeOffset.UtcNow.AddDays(1);
                if (future && basis == "Address Library")
                    why += "; its link date is in the future (set by hand), so SKSE 2.3.1's date check passes it whatever its real build";
                rows.Add(new SkseDllRow(mod, d.Path, wins, h.Api, h.Name, h.PluginVersion, Date(h.LinkTime), basis, verdict, why, said, future));
            }
        // every winning DLL is a row: a mod whose catalog is older than its files (changed since the last extract) or a DLL
        // in overwrite has no catalog entry, so its header is read here
        var covered = rows.Where(r => r.Wins).Select(r => r.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, provs) in ctx.Data.Files.Where(kv => kv.Key.StartsWith("skse/plugins/", StringComparison.Ordinal) &&
                                                                kv.Key.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                                                                kv.Key.Count(c => c == '/') == 2 && !covered.Contains(kv.Key))
                                                    .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList())
        {
            if (provs.Count == 0 || provs[^1] is not { Loose: true } w) continue;
            var said = log.GetValueOrDefault(Path.GetFileName(rel));
            Extract.SkseDllHeader? h = null;
            try { h = SkseDll.Read(File.ReadAllBytes(w.FullPath)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (h == null)
            {
                rows.Add(new SkseDllRow(w.Layer, rel, true, "?", null, null, "?", "?", "unknown", "not a readable PE file", said));
                continue;
            }
            var (verdict, basis, why) = Judge(h, runtime, skse);
            rows.Add(new SkseDllRow(w.Layer, rel, true, h.Api, h.Name, h.PluginVersion, Date(h.LinkTime), basis, verdict,
                why + (ctx.Catalogs.ContainsKey(w.Layer) || w.Layer == Vfs.VirtualData.OverwriteLayer ? "" : " (read now: the mod changed since the last extract)"),
                said, DateTimeOffset.FromUnixTimeSeconds(h.LinkTime) > DateTimeOffset.UtcNow.AddDays(1)));
        }
        // the natives check counts scripts attached to records as used: without the records it waits (null, not "none")
        var natives = ctx.HasRecords ? NativeCheck(ctx, inst, rows) : null;
        var notes = new List<string>();
        if (natives == null) notes.Add("natives not checked: 'concord records' has not run (scripts attached to records count as used); records runs this check again");
        if (runtime == null) notes.Add("SkyrimSE.exe not found: runtime lists cannot be judged");
        if (skse == null) notes.Add("SKSE's runtime DLL for this game version not found: SKSE minimums and the 2.3.1 rule cannot be judged");
        var other = log.Count > 0 ? Mo2.Sessions.Note(inst.Path, ctx.Ws.Config.Profile, logFile, "SKSE's log") : null;
        if (log.Count == 0) notes.Add($"no SKSE log at {logFile}: nothing to compare with");
        else if (other != null) notes.Insert(0, other);
        else notes.Add("the SKSE log is the last game start's - of whichever MO2 profile ran it; a DLL this list does not load there is not in it");
        notes.Add("natives (leads, before playing): scripts something uses whose native functions may not bind - confirmed by " +
                  "the Papyrus log, no DLL naming the script, or names absent from its DLLs (a name built at run time shows there " +
                  "too); a re-typed native (the same name, other parameters) shows only in the Papyrus log");
        return new SkseDllReport(DateTime.Now.ToString("s"), runtime, skse, log.Count > 0 ? logFile : null,
            File.Exists(logFile) ? File.GetLastWriteTime(logFile).ToString("s") : null, rows, notes, natives, other) { LogLooked = logFile };
    }

    /// <summary>Every script of the list that declares natives, against the DLLs that register them: the loaded SKSE plugins
    /// that name the script, SKSE's runtime DLL, and for a vanilla script name the game's own copy (natives the engine
    /// provides). Names compared without case, as the VM binds them.</summary>
    public static List<SkseNativeRow> NativeCheck(Map.MapContext ctx, Instance inst, List<SkseDllRow> dlls)
    {
        // scripts something uses: attached to a record, or needed by another script (a sample nobody loads never binds)
        var used = new HashSet<string>(ctx.Attachments.Select(a => a.Script), StringComparer.OrdinalIgnoreCase);
        foreach (var s0 in ctx.ScriptSummaries)
            foreach (var n in s0.Needs.Append(s0.Parent ?? ""))
                if (!n.Equals(s0.Name, StringComparison.OrdinalIgnoreCase)) used.Add(n);
        var unbound = (ctx.Papyrus?.Groups ?? []).Where(g => g.Kind == "native-unbound").Select(g => g.Script)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scripts = ctx.ScriptSummaries.Where(s => s.Natives is { Count: > 0 } && s.Layer != Vfs.VirtualData.GameLayer && used.Contains(s.Name)).ToList();
        if (scripts.Count == 0) return [];
        var wanted = new HashSet<string>(scripts.SelectMany(s => s.Natives!.Append(s.Name)), StringComparer.OrdinalIgnoreCase);
        // what each provider names, of the wanted strings only; the DLLs side by side, in a stable order
        var sources = dlls.Where(d => d.Wins && d.Verdict != "refused")
            .Select(d => ctx.Data.Winner(d.File) is { Loose: true } w ? ($"{Path.GetFileName(d.File)} ({d.Mod})", w.FullPath) : default)
            .Where(x => x.Item2 != null)
            .Concat((Directory.Exists(inst.GamePath) ? Directory.GetFiles(inst.GamePath, "skse64_*.dll") : []).Select(f => ($"{Path.GetFileName(f)} (SKSE)", f)))
            .ToList();
        var scanned = new (string Who, string File, HashSet<string> Has)?[sources.Count];
        using (var meter = Util.RunLog.Counting(null, "SKSE natives: reading the DLLs", sources.Count, "DLLs"))
        Parallel.For(0, sources.Count, i =>
        {
            using var counted = meter.One();
            try { scanned[i] = (sources[i].Item1, Path.GetFileName(sources[i].Item2), Named(File.ReadAllBytes(sources[i].Item2), wanted)); }
            catch (IOException) { }
        });
        var named = scanned.OfType<(string Who, string File, HashSet<string> Has)>().ToList();
        var rows = new List<SkseNativeRow>();
        foreach (var s in scripts.OrderBy(s => s.Layer, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            var engine = VanillaNatives(ctx, s.Name);
            var providers = named.Where(n => n.Has.Contains(s.Name)).ToList();
            var missing = s.Natives!.Where(f => !engine.Contains(f) && !providers.Any(p => p.Has.Contains(f))).ToList();
            var confirmed = unbound.Contains(s.Name);
            if (missing.Count == 0 && !confirmed) continue;
            var pairing = Pairing(s, providers.Select(p => p.File).ToList(), dlls);
            if (confirmed)
                rows.Add(new SkseNativeRow(s.Name, s.Layer, providers.Select(p => p.Who).ToList(), missing, s.Natives!.Count,
                    "the Papyrus log of the last session shows natives of this script unbound (state\\papyrus.md: native-unbound)" +
                    (providers.Count > 0 && !providers.Any(p => p.Who.EndsWith($"({s.Layer})", StringComparison.OrdinalIgnoreCase))
                        ? $"; the script comes from '{s.Layer}', the DLL from another mod: {string.Join(", ", providers.Select(p => p.Who))}" : ""), "confirmed", pairing));
            else if (providers.Count == 0 && engine.Count == 0)
                rows.Add(new SkseNativeRow(s.Name, s.Layer, [], missing, s.Natives!.Count,
                    "no loaded DLL names this script: its plugin is missing, or this is a stub for an optional plugin the mod checks for first", "no-dll", pairing));
            else
                rows.Add(new SkseNativeRow(s.Name, s.Layer, providers.Select(p => p.Who).ToList(), missing, s.Natives!.Count,
                    $"{missing.Count} of its {s.Natives!.Count} natives are named by none of {(providers.Count > 0 ? string.Join(", ", providers.Select(p => p.Who)) : "the game")}" +
                    (providers.Count > 0 && !providers.Any(p => p.Who.EndsWith($"({s.Layer})", StringComparison.OrdinalIgnoreCase))
                        ? $" - the script comes from '{s.Layer}', the DLL from another mod: a script of another version may win" : "") +
                    " (names a DLL builds at run time show here too)", "absent", pairing));
        }
        return rows.OrderBy(r => r.Level switch { "confirmed" => 0, "no-dll" => 1, _ => 2 }).ToList();
    }

    /// <summary>The wanted names a binary holds as whole printable strings (SksePluginExtractor.Strings' runs, ASCII and
    /// UTF-16 LE, three characters and up: "MCM", "JDB", "Log" are script and function names too), looked up in place:
    /// a DLL holds hundreds of thousands of strings and only a few hundred names are wanted.</summary>
    public static HashSet<string> Named(byte[] b, HashSet<string> wanted)
    {
        var has = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) return has;
        var lookup = wanted.GetAlternateLookup<ReadOnlySpan<char>>();
        var max = wanted.Max(w => w.Length);
        var buf = new char[max];
        void Check(int start, int end, int step)
        {
            var len = (end - start) / step;
            if (len < 3 || len > max) return;
            for (var k = 0; k < len; k++) buf[k] = (char)b[start + k * step];
            if (lookup.TryGetValue(buf.AsSpan(0, len), out var name)) has.Add(name);
        }
        var run = 0;
        for (var i = 0; i < b.Length; i++)
            if (b[i] is < 0x20 or >= 0x7F) { Check(run, i, 1); run = i + 1; }
        Check(run, b.Length, 1);
        run = 0;
        var j = 0;
        for (; j + 1 < b.Length; j += 2)
            if (b[j + 1] != 0 || b[j] is < 0x20 or >= 0x7F) { Check(run, j, 2); run = j + 2; }
        Check(run, j, 2);
        return has;
    }

    /// <summary>Which script meets which DLL, in one line (null when there is nothing to say): the script's mod and compile
    /// date; each winning DLL that names it with its mod, version and link date; a losing copy of that DLL (the script's own
    /// mod's when it ships one) - another mod's copy replaced it; a gap of two years or more between script and DLL.</summary>
    private static string? Pairing(ScriptSummary s, List<string> providerFiles, List<SkseDllRow> dlls)
    {
        var parts = new List<string> { $"script {s.Name} from '{s.Layer}'{(s.Compiled != null ? $", compiled {s.Compiled}" : "")}" };
        foreach (var file in providerFiles.Where(f => !f.StartsWith("skse64_", StringComparison.OrdinalIgnoreCase)))
        {
            var rows = dlls.Where(d => Path.GetFileName(d.File).Equals(file, StringComparison.OrdinalIgnoreCase)).ToList();
            var win = rows.FirstOrDefault(d => d.Wins);
            if (win == null) continue;
            parts.Add($"DLL {file} from '{win.Mod}' ({win.Name} {win.Version}, linked {win.Linked}{(win.FutureLink ? " - a hand-set date" : "")})");
            foreach (var lost in rows.Where(d => !d.Wins))
                parts.Add($"{(lost.Mod.Equals(s.Layer, StringComparison.OrdinalIgnoreCase) ? "the script's own mod ships" : $"'{lost.Mod}' ships")} " +
                          $"{file} too ({lost.Name} {lost.Version}, linked {lost.Linked}) - '{win.Mod}' replaces it");
            if (s.Compiled != null && !win.FutureLink && DateTime.TryParse(s.Compiled, out var c) && DateTime.TryParse(win.Linked, out var l) &&
                (l - c).TotalDays >= 730)
                parts.Add($"the script is {(int)((l - c).TotalDays / 365)} years older than the DLL: compiled against an older plugin API");
        }
        return parts.Count > 1 ? string.Join("; ", parts) : null;
    }

    /// <summary>The natives the game's own copy of a script declares (the engine provides them), empty for a script the game
    /// does not have.</summary>
    private static HashSet<string> VanillaNatives(Map.MapContext ctx, string script)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!ctx.Data.Files.TryGetValue($"scripts/{script.ToLowerInvariant()}.pex", out var provs)) return set;
        var game = provs.FirstOrDefault(p => p.Layer == Vfs.VirtualData.GameLayer);
        if (game == null) return set;
        try
        {
            byte[] bytes;
            if (game.Loose) bytes = File.ReadAllBytes(game.FullPath);
            else
            {
                var bsa = Formats.Bsa.Open(game.FullPath);
                bytes = bsa.Read(bsa.Find(game.Archive!) ?? throw new InvalidDataException("not in archive"));
            }
            foreach (var f in Formats.Pex.Parse(bytes).Functions.Where(f => f.Native)) set.Add(f.Name);
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { }
        return set;
    }

    /// <summary>A loaded DLL SKSE did not report as loaded, or a refused one it did load: the static rules missed something.</summary>
    public static bool Disagrees(SkseDllRow r) => r.Log != null && r.Wins &&
        (r.Verdict == "ok" && !r.Log.StartsWith("loaded correctly") || r.Verdict == "refused" && r.Log.StartsWith("loaded correctly"));

    public static string Summary(SkseDllReport r)
    {
        var win = r.Dlls.Where(d => d.Wins).ToList();
        return $"SKSE plugins (game {r.Runtime ?? "?"}, SKSE {r.Skse ?? "?"}): {win.Count} loaded by this list - " +
               $"{win.Count(d => d.Verdict == "ok")} ok, {win.Count(d => d.Verdict == "refused")} refused, " +
               $"{win.Count(d => d.Verdict == "helper")} helper DLLs, {win.Count(d => d.Verdict == "unknown")} unknown; " +
               (r.Natives == null ? "natives not checked (needs 'concord records'); "
                   : $"natives: {r.Natives.Count(n => n.Level == "confirmed")} script(s) unbound in the Papyrus log, " +
                     $"{r.Natives.Count(n => n.Level == "no-dll")} with no DLL naming them, {r.Natives.Count(n => n.Level == "absent")} with names absent; ") +
               $"{r.Dlls.Count(d => d.FutureLink)} DLL(s) with a hand-set future link date" +
               (r.LogFile != null ? $"; SKSE log {r.LogTime}: {win.Count(d => d.Log?.StartsWith("loaded correctly") == true)} loaded correctly, " +
                                    $"{win.Count(d => d.Log != null && !d.Log.StartsWith("loaded correctly") && d.Verdict != "helper")} not, " +
                                    $"{win.Count(Disagrees)} disagree with the rules" : "") +
               (r.OtherProfile != null ? $"\n  NOTE: {r.OtherProfile}" : "");
    }

    public static string Render(SkseDllReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# SKSE plugins: will they load?").AppendLine();
        sb.AppendLine(Summary(r)).AppendLine();
        foreach (var n in r.Notes) sb.AppendLine($"- {n}");
        var bad = r.Dlls.Where(d => d.Wins && (d.Verdict is "refused" or "unknown" ||
                                              d.Log != null && !d.Log.StartsWith("loaded correctly") && d.Verdict != "helper")).ToList();
        sb.AppendLine().AppendLine($"## Will not load, or did not ({bad.Count})").AppendLine();
        foreach (var d in bad)
            sb.AppendLine($"- **{d.Mod}** `{d.File}` ({d.Name ?? "?"} {d.Version}, linked {d.Linked}): {d.Verdict} - {d.Why}" +
                          (d.Log != null ? $"; SKSE log: \"{d.Log}\"" : ""));
        var disagree = r.Dlls.Where(Disagrees).ToList();
        if (disagree.Count > 0)
        {
            sb.AppendLine().AppendLine($"## The rules and SKSE's log disagree ({disagree.Count})").AppendLine();
            foreach (var d in disagree) sb.AppendLine($"- {d.Mod} `{d.File}`: rules say {d.Verdict} ({d.Why}); SKSE: \"{d.Log}\"");
        }
        if (r.Natives is { Count: > 0 } nat)
        {
            sb.AppendLine().AppendLine($"## Scripts whose natives may not bind ({nat.Count}: {nat.Count(n => n.Level == "confirmed")} confirmed by the " +
                                       $"Papyrus log, {nat.Count(n => n.Level == "no-dll")} with no DLL naming them, {nat.Count(n => n.Level == "absent")} with names absent)").AppendLine();
            foreach (var n in nat)
            {
                sb.AppendLine($"- [{n.Level}] **{n.Mod}** `{n.Script}`: {n.Why}" +
                              (n.Missing.Count > 0 ? $"; not named: {string.Join(", ", n.Missing.Take(12))}{(n.Missing.Count > 12 ? ", ..." : "")}" : ""));
                if (n.Pairing != null) sb.AppendLine($"  - {n.Pairing}");
            }
        }
        var future = r.Dlls.Where(d => d.FutureLink).ToList();
        if (future.Count > 0)
        {
            sb.AppendLine().AppendLine($"## DLLs with a link date in the future ({future.Count})").AppendLine();
            sb.AppendLine("A PE link date in the future was set by hand: it says nothing about when the DLL was built, and SKSE 2.3.1's " +
                          "Address Library date check passes it whatever the build.").AppendLine();
            foreach (var d in future) sb.AppendLine($"- {d.Mod}: `{d.File}` ({d.Name} {d.Version}) - linked {d.Linked}{(d.Wins ? "" : " (loses to another copy)")}");
        }
        sb.AppendLine().AppendLine("## Every DLL").AppendLine();
        sb.AppendLine("| mod | file | name, version | linked | basis | verdict | SKSE log |").AppendLine("|---|---|---|---|---|---|---|");
        foreach (var d in r.Dlls)
            sb.AppendLine($"| {d.Mod} | {d.File}{(d.Wins ? "" : " (loses to another mod)")} | {d.Name} {d.Version} | {d.Linked} | {d.Basis} | {d.Verdict} | {d.Log} |");
        return sb.ToString();
    }
}
