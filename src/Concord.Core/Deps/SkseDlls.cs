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
/// Rules: what the rules said, when SKSE's log overruled them (SKSE loaded the file: Verdict ok, Basis "SKSE log").
public sealed record SkseDllRow(string Mod, string File, bool Wins, string Api, string? Name, string? Version, string Linked,
    string Basis, string Verdict, string Why, string? Log, bool FutureLink = false, string? Rules = null);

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
    : System.Text.Json.Serialization.IJsonOnDeserialized
{
    /// <summary>How many plugins a Concord before 0.2.4 judged on 1.5.97 or VR by the rules of 1.6 (Nexus 25 Dec: three it refused
    /// work). SKSE for those games looks at none of that, so such a row says nothing, "fits" too, and the check is due again.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int OldJudged { get; private set; }

    void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized()
    {
        // no game version (VR, before 0.2.4 knew its program file): refused by a list of versions that was compared with nothing
        if (Dlls == null || Runtime != null && SkseDlls.Cmp(Runtime, "1.6.0") >= 0) return;
        for (var i = 0; i < Dlls.Count; i++)
            // these rules are asked on 1.6 and newer only: a "fits" by one of them says as little as a refusal
            if (Dlls[i] is { Verdict: "refused" or "ok", Basis: "runtime list" or "SKSE minimum" or "Address Library" or "Address Library v5" or "signatures" } d && !SkseDlls.Loaded(d))
            {
                if (d.Wins) OldJudged++;
                Dlls[i] = d with { Verdict = "unknown", Why = Runtime == null
                    ? "an older Concord judged it without knowing your game version - check again" : "an older Concord judged it by the rules of newer games - check again" };
            }
    }

    /// <summary>The published fixes for what the check found (rules\knownfixes.json "dll" patterns: a missing Address
    /// Library database and the like; M8), the same ones skse-dlls.md names under "Known fixes first".</summary>
    public List<Verify.KnownFixRef> KnownFixes { get; init; } = [];

    /// <summary>Where the check looked for SKSE's log (LogFile is null when it was not there): a window says where it
    /// looked and offers the game logs folder setting (Util.GameFolders).</summary>
    public string? LogLooked { get; init; }

    /// <summary>Why the log that is there was not used (it is from another copy of the game, or another game version).</summary>
    public string? LogNotUsed { get; init; }

    /// <summary>Every value of a row's Verdict with its meaning (M8: the documented list a window maps to its words).</summary>
    public Dictionary<string, string> Verdicts { get; init; } = new()
    {
        ["ok"] = "SKSE loads it on this game version (Basis \"SKSE log\": it did at the last start, whatever the rules say)",
        ["refused"] = "SKSE will not load it on this game version or SKSE (by SKSE's own loading rules; the row's Why says which)",
        ["helper"] = "not an SKSE plugin: a library another plugin uses",
        ["unknown"] = "not judged: not a readable PE file, version data that could not be read, or no game version found",
    };
}

/// <summary>The S1 runtime check of SKSE plugins: each DLL's declared version data (SkseDll, read at extract) judged by
/// SKSE's own loading rules for this game version (CheckPluginCompatibility in SKSE's PluginManager.cpp), then compared
/// with SKSE's log of the last start:
///   - SKSE before game 1.6 (2.0.20 for 1.5.97, SKSEVR) knows only SKSEPlugin_Query, where the plugin itself says yes or
///     no: a DLL with that entry is offered the game whatever its version data say, one without it never loads;
///   - SE-era plugins (SKSEPlugin_Query, no SKSEPlugin_Version) are not loaded by SKSE for AE (1.6+);
///   - a 32-bit plugin (made for the old Skyrim, LE) loads on no Special Edition;
///   - version data 0, no name, or a versionIndependence bit SKSE does not know: refused;
///   - xseMinimum above the installed SKSE: refused;
///   - Address Library plugins (versionIndependence bit 0) load on any runtime with an Address Library file, and
///     signature-scanning ones (bit 1) anywhere - from 1.6.629 on only when they say that they know its structures (bit 2)
///     or use none (versionIndependenceEx bit 0);
///   - SKSE 2.3.1 does not take that claim from an Address Library plugin linked between 0x1F008600 and 0x6833AEFF
///     (1986-06-25 .. 2025-05-25 23:59:59 UTC) that does not set versionIndependenceEx bit 1 (Address Library v5): "must be
///     recompiled for new address library", unless its compatibleVersions list names this runtime;
///   - anything else loads only on a runtime in its compatibleVersions list.
/// When SKSE's log of the last start says "loaded correctly" about this very file, that beats every rule.</summary>
public static partial class SkseDlls
{
    public static string FileFor(Workspace ws) => Path.Combine(ws.StateDir, "skse-dlls.json");

    /// <summary>The game's runtime (the file version of SkyrimSE.exe, or of SkyrimVR.exe) and the installed SKSE (its runtime
    /// DLL's file version, "2.3.1", in the game folder or an enabled mod's Root folder for Root Builder), or null when not found.</summary>
    public static (string? Runtime, string? Skse) Versions(Instance inst, IReadOnlyList<string>? enabledModsHighToLow = null)
    {
        var exe = Exe(inst.GamePath, out var vr);
        var runtime = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion?.Replace(", ", ".") : null;
        string? skse = null;
        var parts = runtime?.Split('.') ?? [];
        var dllName = parts.Length >= 3 ? $"{(vr ? "sksevr" : "skse64")}_{parts[0]}_{parts[1]}_{parts[2]}.dll" : null;
        var dll = dllName != null ? FindRootFile(inst, dllName, enabledModsHighToLow) : null;
        // SKSE's runtime DLL carries 0.<major>.<minor>.<build>: skse64_1_7_104.dll is "0, 2, 3, 1" = SKSE 2.3.1
        if (dll != null && File.Exists(dll) && FileVersionInfo.GetVersionInfo(dll) is var fv)
            skse = fv.FileMajorPart == 0 ? $"{fv.FileMinorPart}.{fv.FileBuildPart}.{fv.FilePrivatePart}"
                                         : $"{fv.FileMajorPart}.{fv.FileMinorPart}.{fv.FileBuildPart}";
        return (runtime, skse);
    }

    /// <summary>The same for a profile's own mods (without one, those of the profile Mod Organizer has selected).</summary>
    public static (string? Runtime, string? Skse) Versions(Profile profile) =>
        Versions(profile.Instance, profile.EnabledModsLowToHigh().AsEnumerable().Reverse().ToList());

    private static string? FindRootFile(Instance inst, string fileName, IReadOnlyList<string>? enabledModsHighToLow)
    {
        var direct = Path.Combine(inst.GamePath, fileName);
        if (File.Exists(direct)) return direct;
        IEnumerable<string>? mods = enabledModsHighToLow;
        if (mods == null)
        {
            try { mods = inst.Profile().EnabledModsLowToHigh().AsEnumerable().Reverse(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
        }
        foreach (var mod in mods)
        {
            var candidate = Path.Combine(inst.ModsDir, mod, "Root", fileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static IEnumerable<string> SkseRuntimeDlls(Instance inst, IReadOnlyList<string>? enabledModsHighToLow)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> InDir(string dir)
        {
            if (!Directory.Exists(dir)) yield break;
            foreach (var pattern in new[] { "skse64_*.dll", "sksevr_*.dll" })
            {
                string[] files;
                try { files = Directory.GetFiles(dir, pattern); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var f in files)
                    if (seen.Add(Path.GetFileName(f))) yield return f;
            }
        }
        foreach (var f in InDir(inst.GamePath)) yield return f;
        IEnumerable<string> mods = enabledModsHighToLow ?? [];
        foreach (var mod in mods)
            foreach (var f in InDir(Path.Combine(inst.ModsDir, mod, "Root"))) yield return f;
    }

    private static string Exe(string gamePath, out bool vr)
    {
        var se = Path.Combine(gamePath, "SkyrimSE.exe");
        var other = Path.Combine(gamePath, "SkyrimVR.exe");
        vr = !File.Exists(se) && File.Exists(other);
        return vr ? other : se;
    }

    internal static int Cmp(string a, string b) => SkseDll.Pack(a).CompareTo(SkseDll.Pack(b));

    // the last number is the shop (SKSE's own number for GOG's 1.6.1179 ends in 1), which the game's file does not tell
    private static bool SameGame(string a, string b) => SkseDll.Pack(a) >> 4 == SkseDll.Pack(b) >> 4;

    /// <summary>The game versions a plugin names, each once. There is no Special Edition before 1.1: a "1.0.0.0" is a place its author left open.</summary>
    private static string Versions(SkseDllHeader h) => string.Join(", ", (h.Compatible ?? []).Distinct().Where(c => Cmp(c, "1.1.0") >= 0));

    public static (string Verdict, string Basis, string Why) Judge(SkseDllHeader h, string? runtime, string? skse)
    {
        if (h.Api == "none") return ("helper", "-", "exports neither SKSEPlugin_Version nor SKSEPlugin_Query: a library, not a plugin");
        if (h.Bit32 == true) return ("refused", "32-bit", "a 32-bit plugin, made for the old Skyrim (LE): it loads on no Special Edition");
        if (runtime == null) return ("unknown", "?", "Concord did not find out your game version, so it cannot say whether this one loads" +
            (Versions(h) is { Length: > 0 } builds ? $" (it is built for {builds})" : ""));
        if (Cmp(runtime, "1.6.0") < 0)
            return h.Api == "query-only" || h.Query == true ? ("ok", "SE API", "has the entry SKSE for this game version asks; the plugin itself checks the game there")
                : h.Query == null ? ("unknown", "SE API", "built for game 1.6 or newer; whether it is for older games too was not read")
                : ("refused", "SE API", $"built only for game 1.6 and newer (no SKSEPlugin_Query): SKSE for game {runtime} does not load it");
        if (h.Api == "query-only")
            return ("refused", "SE API", "an SE-era plugin (SKSEPlugin_Query only, no version data): SKSE for AE does not load it");
        if (h.Name == null) return ("unknown", "?", "its version data could not be read from the file");
        if (h.DataVersion == 0) return ("refused", "version data", "its version data are marked as empty: SKSE does not load it");
        if (h.Name.Length == 0) return ("refused", "version data", "declares no name: SKSE does not load it");
        if ((h.Independence & ~(SkseDll.AddressLibraryPostAE | SkseDll.Signatures | SkseDll.StructsPost629)) != 0)
            return ("refused", "version data", $"declares a kind of version independence ({h.Independence}) that SKSE does not know");
        if (h.XseMinimum != null && skse != null && Cmp(h.XseMinimum, skse) > 0)
            return ("refused", "SKSE minimum", $"needs SKSE {h.XseMinimum}; installed {skse}");
        var list = h.Compatible ?? [];
        var listed = list.Any(c => SameGame(c, runtime));
        var library = (h.Independence & SkseDll.AddressLibraryPostAE) != 0;
        var v5 = (h.IndependenceEx & SkseDll.AddressLibraryV5) != 0;
        var tooOld = library && !v5 && skse != null && Cmp(skse, "2.3.1") >= 0 && unchecked(h.LinkTime - 0x1F008600u) <= 0x493328FFu;
        if (tooOld && !listed)
            return ("refused", "Address Library",
                $"linked {Date(h.LinkTime)}, before 2025-05-26, and not marked for Address Library v5: SKSE {skse} refuses it " +
                "(\"must be recompiled for new address library\") - it needs a newer build");
        if (!tooOld && (library || (h.Independence & SkseDll.Signatures) != 0))
        {
            if (Cmp(runtime, "1.6.629") >= 0 && (h.Independence & SkseDll.StructsPost629) == 0 && (h.IndependenceEx & SkseDll.NoStructUse) == 0)
                return ("refused", "structures", $"made for game versions before 1.6.629; the game is {runtime} - it needs a newer build");
            return library ? ("ok", v5 ? "Address Library v5" : "Address Library", "loads on any runtime with its Address Library file")
                : ("ok", "signatures", "finds its addresses by signature: any runtime");
        }
        if (listed) return ("ok", "runtime list", $"built for {runtime}");
        return ("refused", "runtime list", list.Count == 0 ? "declares no runtime it supports"
            : Versions(h) is { Length: > 0 } known ? $"built only for {known}; the game is {runtime}" : $"names no game version it is built for; the game is {runtime}");
    }

    /// <summary>The rules' row with SKSE's word on that very file: "loaded correctly" beats every rule.</summary>
    private static SkseDllRow ByLog(SkseDllRow r) => r.Verdict is "refused" or "unknown" && Loaded(r)
        ? r with { Verdict = "ok", Basis = "SKSE log", Why = "SKSE loaded it at the last start of the game", Rules = $"{r.Verdict} ({r.Why})" } : r;

    internal static bool Loaded(SkseDllRow r) => r.Log?.StartsWith("loaded correctly", StringComparison.Ordinal) == true;

    public static string Date(uint unix) => DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime.ToString("yyyy-MM-dd");

    // ".dll" in any case: DynDOLOD ships DynDOLOD.DLL
    [GeneratedRegex(@"^plugin (?<file>.+?\.[dD][lL][lL]) \((?<dv>[0-9A-Fa-f]{8}) ?(?<name>.*?) ?(?<ver>[0-9A-Fa-f]{8})\) (?<result>.+?)(?: 0)?(?: \(handle \d+\))?\s*$")]
    private static partial Regex LogLine();

    // SKSE for 1.5.97 and VR says two things without the brackets: Windows could not load the file, or it is no plugin
    [GeneratedRegex(@"^(?:couldn't load plugin (?<file>.+?\.[dD][lL][lL]) \(Error (?<error>-?\d+)\)|plugin (?<file>.+?\.[dD][lL][lL]) (?<result>does not appear to be an SKSE plugin))\s*$")]
    private static partial Regex LogLineOld();

    // "SKSE64 runtime: initialize (version = 2.3.1 01070680 01DD811A1CAD4983, os = 6.2 (9200))": SKSE, game, and the moment it
    // started (a FILETIME)
    [GeneratedRegex(@"^SKSE\w* runtime: initialize \(version = (?<skse>[\d.]+) (?<run>[0-9A-Fa-f]{8}) (?<start>[0-9A-Fa-f]{16})?")]
    private static partial Regex LogHead();
    [GeneratedRegex(@"^plugin directory = (?<dir>.+?)\s*$")]
    private static partial Regex LogFolder();

    /// <summary>SKSE's verdict per DLL file name from skse64.log ("loaded correctly", "disabled, fatal error ...",
    /// "no version data", ...). The " 0" SKSE writes behind most of them is an empty error number, not part of the sentence.
    /// SKSE for 1.5.97 and VR writes the whole path; the file name is the key all the same.</summary>
    public static Dictionary<string, string> ReadLog(string file) =>
        ReadLog(file, out _).ToDictionary(kv => kv.Key, kv => kv.Value.Result, StringComparer.OrdinalIgnoreCase);

    /// <summary>One plugin line of the log: what SKSE said, and the name and version the file gave itself.</summary>
    private sealed record LogSaid(string Result, string Name, uint Version);

    /// <summary>The game version, SKSE version, start of the game and plugin folder a log names (null when it names none).</summary>
    private sealed record LogTop(string? Runtime, string? Skse, string? Folder, long Start = 0);

    private static Dictionary<string, LogSaid> ReadLog(string file, out LogTop top)
    {
        top = new LogTop(null, null, null);
        var map = new Dictionary<string, LogSaid>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(file)) return map;
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        while (sr.ReadLine() is { } line)
            if (LogLine().Match(line) is { Success: true } m)
                map[Path.GetFileName(m.Groups["file"].Value)] = new LogSaid(m.Groups["result"].Value.Trim(), m.Groups["name"].Value.Trim(), Convert.ToUInt32(m.Groups["ver"].Value, 16));
            else if (LogLineOld().Match(line) is { Success: true } o)
                map[Path.GetFileName(o.Groups["file"].Value)] = new LogSaid(o.Groups["error"].Success ? $"couldn't be loaded by Windows (error {o.Groups["error"].Value})" : o.Groups["result"].Value, "", 0);
            else if (top.Runtime == null && LogHead().Match(line) is { Success: true } h)
                top = top with { Runtime = SkseDll.Unpack(Convert.ToUInt32(h.Groups["run"].Value, 16)), Skse = h.Groups["skse"].Value,
                    Start = h.Groups["start"].Success && long.TryParse(h.Groups["start"].Value, System.Globalization.NumberStyles.HexNumber, null, out var at) ? at : 0 };
            else if (top.Folder == null && LogFolder().Match(line) is { Success: true } d) top = top with { Folder = d.Groups["dir"].Value };
        return map;
    }

    /// <summary>When the game of that log started (UTC).</summary>
    public static DateTime Started(string file)
    {
        ReadLog(file, out var top);
        return StartOf(file, top);
    }

    // SKSE goes on writing the file while the game runs: a mod put in meanwhile is newer than the start, not than the file
    private static DateTime StartOf(string file, LogTop top)
    {
        var written = File.GetLastWriteTimeUtc(file);
        return top.Start > 0 && top.Start < written.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(top.Start) : written;
    }

    /// <summary>SKSE's log of the last start, as far as it speaks of this copy of the game (Speaks is false when it does not,
    /// and Stranger says why: every copy of the game on a PC writes the same file).</summary>
    public sealed class LastStart
    {
        public string File { get; }
        public string? Runtime { get; }
        public string? Skse { get; }
        public string? Stranger { get; }
        public bool Speaks => _said.Count > 0;
        private readonly Dictionary<string, LogSaid> _said;
        private readonly Vfs.VirtualData _data;
        private readonly DateTime _started;
        private readonly string _mods;
        private Dictionary<string, List<string>>? _copies;
        private readonly bool _otherList;
        private readonly string? _library;

        public LastStart(Instance inst, string profile, Vfs.VirtualData data, string? myGames, string? runtime, string? skse)
        {
            _data = data;
            _mods = inst.ModsDir;
            Exe(inst.GamePath, out var vr);
            File = Path.Combine(myGames ?? Verify.GameLogs.DefaultMyGames(inst), "SKSE", vr ? "sksevr.log" : "skse64.log");
            _said = ReadLog(File, out var top);
            (Runtime, Skse) = (top.Runtime, top.Skse);
            if (_said.Count == 0) return;
            _started = StartOf(File, top);
            Stranger = OtherGame(top, inst.GamePath, runtime, skse);
            if (Stranger != null) _said.Clear();
            _otherList = System.IO.File.GetLastWriteTimeUtc(Path.Combine(inst.ProfilesDir, profile, "modlist.txt")) > _started ||
                         Mo2.Sessions.Note(inst.Path, profile, File, "SKSE's log") != null;
            if ((runtime ?? Runtime) is { } game) _library = "SKSE/Plugins/" + Formats.AddressLibrary.FileName(game);
        }

        // an unpacked file keeps its author's date: the day it came onto this PC counts too
        private bool Newer(string file) => System.IO.File.GetLastWriteTimeUtc(file) > _started || System.IO.File.GetCreationTimeUtc(file) > _started;

        /// <summary>What SKSE said about the DLL this list loads at that path; null when it named none of that name, or when its
        /// word is stale: the file came after that start, it gives itself another name or version than the log says, another mod
        /// has a different file of that name and the list changed since, or the Address Library SKSE missed is there now.</summary>
        public string? Of(string rel, SkseDllHeader? h, out bool stale)
        {
            stale = false;
            if (_said.GetValueOrDefault(Path.GetFileName(rel)) is not { } said || _data.Winner(rel) is not { Loose: true } w) return null;
            stale = OtherFile(said, h) || Newer(w.FullPath) || _otherList && OtherCopy(rel, w.FullPath) ||
                    said.Result.Contains("address library needs to be updated", StringComparison.Ordinal) &&
                    _library != null && _data.Winner(_library) is { Loose: true } library && (_otherList || Newer(library.FullPath));
            return stale ? null : said.Result;
        }

        // the name and version in the log are the file's version data; games before 1.6 ask the plugin itself, which may say
        // another name. Without version data SKSE names nothing, so a name there is another file's (and the other way round)
        private bool OtherFile(LogSaid said, SkseDllHeader? h) => h != null && Runtime != null && Cmp(Runtime, "1.6.0") >= 0 &&
            (h.Api != "version-data" ? said.Name.Length > 0
                : h is { Name.Length: > 0, PluginVersion: not null } &&
                  (said.Name.Length == 0 ? said.Result.StartsWith("no version data", StringComparison.Ordinal)
                      : Plain(said.Name) != Plain(h.Name) || said.Version != SkseDll.Pack(h.PluginVersion)));

        // the letters and digits both sides read alike: the header is read as ASCII, the log as UTF-8
        private static string Plain(string name) => string.Concat(name.Where(char.IsAsciiLetterOrDigit));

        // a copy in a mod that is off now counts too: it may have been on then
        private bool OtherCopy(string rel, string winner)
        {
            _copies ??= (Directory.Exists(_mods) ? Directory.EnumerateDirectories(_mods) : []).Select(m => Path.Combine(m, "SKSE", "Plugins")).Where(Directory.Exists)
                .SelectMany(Dlls).GroupBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var size = Size(winner);
            return _data.Files[Util.Paths.Norm(rel)].Where(p => p.FullPath != winner).Any(p => !p.Loose || Size(p.FullPath) != size) ||
                   _copies.GetValueOrDefault(Path.GetFileName(rel), []).Any(f => !f.Equals(winner, StringComparison.OrdinalIgnoreCase) && Size(f) != size);
        }

        // a folder that cannot be read (locked, or a link that leads nowhere) says nothing about the others
        private static string[] Dlls(string folder)
        {
            try { return Directory.GetFiles(folder, "*.dll"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }

        private static long Size(string file)
        {
            try { return new FileInfo(file).Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return -1; }
        }

        public bool Loaded(string rel, SkseDllHeader? h) => Of(rel, h, out _)?.StartsWith("loaded correctly", StringComparison.Ordinal) == true;
    }

    /// <summary>Why SKSE's log in that file does not speak of this copy of the game; null when it does.</summary>
    public static string? OtherGame(string file, string gamePath, string? runtime, string? skse)
    {
        ReadLog(file, out var top);
        return OtherGame(top, gamePath, runtime, skse);
    }

    private static string? OtherGame(LogTop log, string gamePath, string? runtime, string? skse) =>
        log.Runtime == null ? "The first line of SKSE's log is missing, so nobody knows which game wrote it: not used here"
        : log.Folder != null && !SameFolder(log.Folder, Path.Combine(gamePath, "Data", "SKSE", "Plugins"))
            ? $"SKSE's log is from another copy of the game ({log.Folder}): not used here"
        : log.Runtime != null && runtime != null && !SameGame(log.Runtime, runtime)
            ? $"SKSE's log is from another game version ({log.Runtime}; this list's game is {runtime}): not used here"
        : log.Skse != null && skse != null && Cmp(log.Skse, skse) != 0
            ? $"SKSE's log is from another SKSE version ({log.Skse}; installed is {skse}): not used here until the next start of the game" : null;

    private static bool SameFolder(string a, string b)
    {
        // SKSE may name a linked game folder by the link or by where it leads
        static string Real(string path)
        {
            var at = path;
            for (var rest = ""; Path.GetDirectoryName(at) != null; rest = Path.Combine(Path.GetFileName(at), rest), at = Path.GetDirectoryName(at)!)
                if (Directory.Exists(at) && new DirectoryInfo(at).ResolveLinkTarget(true) is { } to) return Path.Combine(to.FullName, rest).TrimEnd('\\');
            return path;
        }
        try
        {
            (a, b) = (Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'));
            return a.Equals(b, StringComparison.OrdinalIgnoreCase) || Real(a).Equals(Real(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }
    }

    public static SkseDllReport Build(Map.MapContext ctx, Instance inst, string? myGames = null)
    {
        var enabledHighToLow = ctx.Profile.EnabledModsLowToHigh().AsEnumerable().Reverse().ToList();
        var (runtime, skse) = Versions(inst, enabledHighToLow);
        var start = new LastStart(inst, ctx.Ws.Config.Profile, ctx.Data, myGames, runtime, skse);
        var (logFile, stranger) = (start.File, start.Stranger);
        if (start.Speaks) (runtime, skse) = (runtime ?? start.Runtime, skse ?? start.Skse);
        var other = start.Speaks ? Mo2.Sessions.Note(inst.Path, ctx.Ws.Config.Profile, logFile, "SKSE's log") : null;
        var newer = new List<string>();
        var rows = new List<SkseDllRow>();

        // the log's word on the file this list loads now
        string? Said(string rel, SkseDllHeader? h)
        {
            var said = start.Of(rel, h, out var stale);
            if (stale) newer.Add(Path.GetFileName(rel));
            return said;
        }

        SkseDllRow Row(string mod, string rel, bool wins, SkseDllHeader? h, string more = "")
        {
            var said = wins ? Said(rel, h) : null;
            if (h == null) return ByLog(new SkseDllRow(mod, rel, wins, "?", null, null, "?", "?", "unknown", "not a readable PE file", said));
            var (verdict, basis, why) = Judge(h, runtime, skse);
            var future = DateTimeOffset.FromUnixTimeSeconds(h.LinkTime) > DateTimeOffset.UtcNow.AddDays(1);
            if (future && basis == "Address Library")
                why += "; its link date is in the future (set by hand), so SKSE 2.3.1's date check passes it whatever its real build";
            return ByLog(new SkseDllRow(mod, rel, wins, h.Api, h.Name, h.PluginVersion, Date(h.LinkTime), basis, verdict, why + more, said, future));
        }

        static SkseDllHeader? Read(string file)
        {
            try { return SkseDll.Read(File.ReadAllBytes(file)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }

        foreach (var (mod, cat) in ctx.Catalogs.OrderBy(kv => ctx.Inventory.ModsByName.GetValueOrDefault(kv.Key)?.Priority ?? 0))
            foreach (var d in cat.SksePlugins)
            {
                var winner = ctx.Data.Winner(d.Path);
                var wins = winner?.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase) ?? false;
                // a catalog from before 0.2.4 does not say whether the entry for games before 1.6 is there, nor whether it is 32-bit
                var old = wins && winner!.Loose && d.Header is { Bit32: null } && runtime != null && Cmp(runtime, "1.6.0") < 0;
                rows.Add(Row(mod, d.Path, wins, old ? Read(winner!.FullPath) ?? d.Header : d.Header));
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
            rows.Add(Row(w.Layer, rel, true, Read(w.FullPath),
                ctx.Catalogs.ContainsKey(w.Layer) || w.Layer == Vfs.VirtualData.OverwriteLayer ? "" : " (read now: the mod changed since the last extract)"));
        }
        // the natives check counts scripts attached to records as used: without the records it waits (null, not "none")
        var natives = ctx.HasRecords ? NativeCheck(ctx, inst, rows) : null;
        var notes = new List<string>();
        if (natives == null) notes.Add("natives not checked: 'concord records' has not run (scripts attached to records count as used); records runs this check again");
        if (runtime == null) notes.Add("the game's version was not found (no SkyrimSE.exe or SkyrimVR.exe in the game folder): the plugins are not judged");
        if (skse == null) notes.Add("SKSE's runtime DLL for this game version not found: SKSE minimums and the 2.3.1 rule cannot be judged");
        if (newer.Count > 0) notes.Add($"SKSE's log does not speak of {newer.Count} DLL(s) as they are now (another file, or a changed list), so its word on them is not used: {string.Join(", ", newer.Take(5))}{(newer.Count > 5 ? ", ..." : "")}");
        if (stranger != null) notes.Insert(0, stranger);
        else if (!start.Speaks) notes.Add(File.Exists(logFile) ? $"SKSE's log ({logFile}) names no plugin: nothing to compare with" : $"no SKSE log at {logFile}: nothing to compare with");
        else if (other != null) notes.Insert(0, other);
        else notes.Add("the SKSE log is the last game start's - of whichever MO2 profile ran it; a DLL this list does not load there is not in it");
        notes.Add("natives (leads, before playing): scripts something uses whose native functions may not bind - confirmed by " +
                  "the Papyrus log, no DLL naming the script, or names absent from its DLLs (a name built at run time shows there " +
                  "too); a re-typed native (the same name, other parameters) shows only in the Papyrus log");
        return new SkseDllReport(DateTime.Now.ToString("s"), runtime, skse, start.Speaks ? logFile : null,
            File.Exists(logFile) ? File.GetLastWriteTime(logFile).ToString("s") : null, rows, notes, natives, other) { LogLooked = logFile, LogNotUsed = stranger };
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
        var enabledHighToLow = ctx.Profile.EnabledModsLowToHigh().AsEnumerable().Reverse().ToList();
        var sources = dlls.Where(d => d.Wins && d.Verdict != "refused")
            .Select(d => ctx.Data.Winner(d.File) is { Loose: true } w ? ($"{Path.GetFileName(d.File)} ({d.Mod})", w.FullPath) : default)
            .Where(x => x.Item2 != null)
            .Concat(SkseRuntimeDlls(inst, enabledHighToLow).Select(f => ($"{Path.GetFileName(f)} (SKSE)", f)))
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
        foreach (var file in providerFiles.Where(f => !f.StartsWith("skse64_", StringComparison.OrdinalIgnoreCase) && !f.StartsWith("sksevr_", StringComparison.OrdinalIgnoreCase)))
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

    /// <summary>A loaded DLL SKSE did not report as loaded, or one the rules refused and it did load: the static rules missed something.</summary>
    public static bool Disagrees(SkseDllRow r) => r.Log != null && r.Wins &&
        (r.Verdict == "ok" && !Loaded(r) || r.Rules?.StartsWith("refused", StringComparison.Ordinal) == true || r.Verdict == "refused" && Loaded(r));

    /// <summary>Refused by the rules and not loaded at the last start (a note from before 0.2.4 can say both).</summary>
    public static bool WillNotLoad(SkseDllRow r) => r.Wins && r.Verdict == "refused" && !Loaded(r);

    /// <summary>The rules do not refuse the file, and SKSE still did not take it at the last start.</summary>
    public static bool Skipped(SkseDllRow r) => r.Wins && r.Verdict is ("ok" or "unknown") && r.Log != null && !Loaded(r);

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
        sb.AppendLine().AppendLine($"## Will not load, did not, or not judged ({bad.Count})").AppendLine();
        foreach (var d in bad)
            sb.AppendLine($"- **{d.Mod}** `{d.File}` ({d.Name ?? "?"} {d.Version}, linked {d.Linked}): {d.Verdict} - {d.Why}" +
                          (d.Log != null ? $"; SKSE log: \"{d.Log}\"" : ""));
        var disagree = r.Dlls.Where(Disagrees).ToList();
        if (disagree.Count > 0)
        {
            sb.AppendLine().AppendLine($"## The rules and SKSE's log disagree ({disagree.Count})").AppendLine();
            foreach (var d in disagree) sb.AppendLine($"- {d.Mod} `{d.File}`: rules say {d.Rules ?? $"{d.Verdict} ({d.Why})"}; SKSE: \"{d.Log}\"");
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
