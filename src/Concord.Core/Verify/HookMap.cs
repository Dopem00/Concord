using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One place a DLL says (in its own log) it patched, or could not patch: Id + Offset into that Address Library
/// function (Offset null when the line names only the id), Status applied | not-applied | mentioned, the log line cut short.</summary>
public sealed record HookSite(string Dll, ulong Id, uint? Offset, string Status, string Log, string Line);

/// <summary>What the static scan of one DLL found: Ids = Address Library ids among its code immediates that sit next to
/// another candidate (RELOCATION_ID(se, ae) compiles to two immediates; "paired" = the likeliest real ids), Sites = code
/// immediates that are exact addresses inside the game ("REL::Offset(0x4E4D54)") as id + offset. Heuristic: leads.</summary>
public sealed record HookScan(string Dll, string Mod, List<ulong> Ids, List<HookAddr> Sites);

/// <summary>An address inside the game as Address Library id + offset.</summary>
public sealed record HookAddr(ulong Id, uint Offset);

/// <summary>Two DLLs on one call site or function. Strength: conflict (both logs name it), likely (one log says not applied,
/// the other DLL's code names that exact site), shared-site (two DLLs' code name the same exact address), shared-id (two or
/// three DLLs' code name the same id; a lead).</summary>
public sealed record HookClash(string Strength, ulong Id, uint? Offset, List<string> Dlls, string Why);

public sealed class HookReport
{
    public string Taken { get; set; } = "";
    public string? Runtime { get; set; }
    public string? Library { get; set; }
    public string? LogsSince { get; set; }
    public int DllsScanned { get; set; }
    public int LogsRead { get; set; }
    /// <summary>Logs that could not be opened even for a shared read: the answer leaves them out (it is partial).</summary>
    public List<string> LogsSkipped { get; set; } = [];
    public List<HookClash> Clashes { get; set; } = [];
    public List<HookSite> Sites { get; set; } = [];
    public List<HookScan> Scans { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>The hook map (concord hooks): for every SKSE plugin of the list, the Address Library ids its code names (a
/// static scan ported from SKSE Address Tools' idscan) and the patch lines of its own log ("applied: ID 30933 +0x64",
/// "not applied (bytes differ)", "Hooked X at SkyrimSE+7894D0", "AE 39187+0xCC"); two DLLs on one id are flagged. Nothing
/// is run or written but the report and a scan cache.</summary>
public static partial class HookMap
{
    public const int MinId = 10000;
    /// <summary>Bumped when the scan rules change: older cached scans are redone.</summary>
    public const int ScanVersion = 2;

    // ---------------------------------------------------------------- static scan

    private sealed record Section(uint Va, int Raw, int Size, bool Code);

    private static List<Section> Sections(byte[] b)
    {
        var list = new List<Section>();
        if (b.Length < 0x40 || b[0] != 'M' || b[1] != 'Z') return list;
        var pe = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(0x3C));
        if (pe <= 0 || pe + 24 > b.Length || BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pe)) != 0x00004550) return list;
        int n = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(pe + 6)), opt = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(pe + 20));
        var st = pe + 24 + opt;
        for (var k = 0; k < n && st + k * 40 + 40 <= b.Length; k++)
        {
            var s = st + k * 40;
            var va = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(s + 12));
            var rawSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(s + 16));
            var raw = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(s + 20));
            var ch = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(s + 36));
            if (raw < 0 || raw >= b.Length) continue;
            list.Add(new Section(va, raw, Math.Min(rawSize, b.Length - raw), (ch & 0x20000020) != 0));
        }
        return list;
    }

    /// <summary>The imm32 operands of the instruction shapes a compiler uses for a constant (idscan.py's patterns, non-
    /// overlapping per shape): mov r32, imm32 (not after a REX byte); mov r8d-r15d; mov r64, simm32; mov [rsp+d8] / [rsp+d32]
    /// / [rbp+d8], imm32 (with or without REX.W). Position = where the imm32 starts.</summary>
    internal static List<(int At, uint Value)> Immediates(ReadOnlySpan<byte> d)
    {
        var found = new List<(int, uint)>();
        uint Imm(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadUInt32LittleEndian(s[at..]);
        // shape: the bytes before the imm32 (a test per byte) and their count
        void Shape(ReadOnlySpan<byte> s, int lead, Func<int, bool> match, Func<int, bool>? before = null)
        {
            for (var i = 0; i + lead + 4 <= s.Length; i++)
            {
                if (!match(i) || before != null && !before(i)) continue;
                found.Add((i + lead, Imm(s, i + lead)));
                i += lead + 3;
            }
        }
        var data = d.ToArray();
        Shape(data, 1, i => data[i] is >= 0xB8 and <= 0xBF, i => i == 0 || data[i - 1] is < 0x48 or > 0x4F);
        Shape(data, 2, i => data[i] == 0x41 && data[i + 1] is >= 0xB8 and <= 0xBF);
        Shape(data, 3, i => data[i] is 0x48 or 0x49 && data[i + 1] == 0xC7 && data[i + 2] is >= 0xC0 and <= 0xC7);
        // the optional REX.W: one shape with it, one without (the regex's [\x48]? takes the longest match)
        Shape(data, 4, i => data[i] == 0xC7 && data[i + 1] == 0x44 && data[i + 2] == 0x24);
        Shape(data, 7, i => data[i] == 0xC7 && data[i + 1] == 0x84 && data[i + 2] == 0x24);
        Shape(data, 3, i => data[i] == 0xC7 && data[i + 1] == 0x45);
        return found.Distinct().OrderBy(x => x.Item1).ToList();
    }

    /// <summary>Scans one DLL's bytes against a database: paired id candidates (idscan.py's rule: another candidate of a
    /// different value within 16 bytes, or a run of 2+ u64 ids in data) and exact in-game addresses among the immediates.</summary>
    public static (List<ulong> Ids, List<HookAddr> Sites) Scan(byte[] dll, AddressLibrary lib, uint maxRva)
    {
        var paired = new HashSet<ulong>();
        var sites = new HashSet<(ulong, uint)>();
        foreach (var s in Sections(dll))
        {
            var span = dll.AsSpan(s.Raw, s.Size);
            if (s.Code)
            {
                var imms = Immediates(span);
                var cands = imms.Where(x => x.Value >= MinId && lib.Has(x.Value)).ToList();
                for (var k = 0; k < cands.Count; k++)
                {
                    var (at, v) = cands[k];
                    var near = k > 0 && at - cands[k - 1].At <= 16 && cands[k - 1].Value != v ||
                               k + 1 < cands.Count && cands[k + 1].At - at <= 16 && cands[k + 1].Value != v;
                    if (near) paired.Add(v);
                }
                // an exact address: past the first 64 KB (small constants are everywhere) and inside the game's code
                foreach (var (_, v) in imms)
                    // page-aligned values are sizes and masks far more often than code addresses
                    if (v >= 0x10000 && v <= maxRva && (v & 0xFFF) != 0 && lib.Containing(v) is { } c && c.Offset < 0x4000) sites.Add((c.Id, c.Offset));
            }
            else
            {
                var run = new List<ulong>();
                for (var o = 0; o + 8 <= span.Length; o += 8)
                {
                    var v = BinaryPrimitives.ReadUInt64LittleEndian(span[o..]);
                    if (v >= MinId && v < 1 << 24 && lib.Has(v)) { run.Add(v); continue; }
                    if (run.Count >= 2) paired.UnionWith(run);
                    run.Clear();
                }
                if (run.Count >= 2) paired.UnionWith(run);
            }
        }
        return (paired.Order().ToList(), sites.OrderBy(x => x.Item1).ThenBy(x => x.Item2).Select(x => new HookAddr(x.Item1, x.Item2)).ToList());
    }

    // ---------------------------------------------------------------- log lines

    [GeneratedRegex(@"\b(?:AE\s+)?ID\s*(\d{4,6})\s*\+\s*(0x[0-9A-Fa-f]+|\d+)|\bAE\s+(\d{4,6})\s*\+\s*(0x[0-9A-Fa-f]+)", RegexOptions.IgnoreCase)]
    private static partial Regex IdPlus();
    [GeneratedRegex(@"\bRelocationID\s*\(\s*\d+\s*,\s*(\d+)\s*\)|\bID\s*(\d{4,6})\b", RegexOptions.IgnoreCase)]
    private static partial Regex IdOnly();
    [GeneratedRegex(@"\bSkyrim(?:SE|VR)(?:\.exe)?\s*\+\s*(?:0x)?([0-9A-Fa-f]{4,8})\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExePlus();
    [GeneratedRegex(@"not applied|not installed|not patched|nothing patched|bytes differ|code mismatch|call site mismatch|failed to (?:patch|hook|install|apply|write)|stands? down|refused", RegexOptions.IgnoreCase)]
    private static partial Regex NotApplied();
    [GeneratedRegex(@"\bapplied\b|installed|hooked|patched|wrapped|\bwrote\b|\bhook(?:s|ed)? (?:at|on)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Applied();
    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]\s*)*\+[0-9A-Fa-f]{3}:|code dump", RegexOptions.IgnoreCase)]
    private static partial Regex DumpLine();

    /// <summary>The patch sites one log's lines name (lines of a code dump skipped; each site once per status).</summary>
    public static List<HookSite> ReadLog(string dll, string logName, IEnumerable<string> lines, AddressLibrary? lib)
    {
        var list = new List<HookSite>();
        var seen = new HashSet<(ulong, uint?, string)>();
        foreach (var raw in lines)
        {
            if (raw.Length > 2000 || DumpLine().IsMatch(raw)) continue;
            var status = NotApplied().IsMatch(raw) ? "not-applied" : Applied().IsMatch(raw) ? "applied" : "mentioned";
            var hits = new List<(ulong Id, uint? Off)>();
            foreach (Match m in IdPlus().Matches(raw))
            {
                var id = ulong.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value);
                var offText = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value;
                hits.Add((id, offText.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToUInt32(offText[2..], 16) : uint.Parse(offText)));
            }
            if (hits.Count == 0)
                foreach (Match m in IdOnly().Matches(raw))
                    hits.Add((ulong.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value), null));
            if (lib != null)
                foreach (Match m in ExePlus().Matches(raw))
                    if (lib.Containing(Convert.ToUInt32(m.Groups[1].Value, 16)) is { } c) hits.Add((c.Id, c.Offset));
            // the first id a line names is its site; later ones (a callee, a neighbour) only mentioned
            for (var k = 0; k < hits.Count; k++)
            {
                var (id, off) = hits[k];
                var st = k == 0 ? status : "mentioned";
                if (id < 1000 || !seen.Add((id, off, st))) continue;
                list.Add(new HookSite(dll, id, off, st, logName, Short(raw)));
            }
        }
        return list;
    }

    [GeneratedRegex(@"^(?:\[[^\]]*\]\s*)+")]
    private static partial Regex Stamp();

    private static string Short(string line)
    {
        var s = Stamp().Replace(line.Trim(), "");
        return s.Length > 200 ? s[..200] + "..." : s;
    }

    /// <summary>Normalised for matching a log to its DLL: letters and digits only, lower case.</summary>
    internal static string Key(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    // logs that carry in-game text (narration, history, speech) or are not one DLL's own: never read
    [GeneratedRegex(@"^crash-|EventHistory|Gossip|History|Narration|Diary|Memor|Dialogue|Speech|Transcript|^SkyrimNet", RegexOptions.IgnoreCase)]
    private static partial Regex SkipLog();

    // ---------------------------------------------------------------- the map

    /// <summary>Builds the map. dlls: (file name, mod, full path) of the winning SKSE plugins; sksLogDir: the SKSE log
    /// folder; logsSince: only logs written at or after it (the last launch) - older logs are another launch's; cacheFile:
    /// per-DLL scans by path + size + time.</summary>
    public static HookReport Build(IReadOnlyList<(string File, string Mod, string Path)> dlls, AddressLibrary? lib, string? libName,
        string? runtime, string skseLogDir, DateTime? logsSince, string? cacheFile)
    {
        var r = new HookReport { Taken = DateTime.Now.ToString("s"), Runtime = runtime, Library = libName, LogsSince = logsSince?.ToString("yyyy-MM-dd HH:mm:ss") };
        var cache = cacheFile != null ? Json.Read<Dictionary<string, CachedScan>>(cacheFile) ?? new() : new();
        var fresh = new Dictionary<string, CachedScan>(StringComparer.OrdinalIgnoreCase);
        if (lib == null) r.Notes.Add("no Address Library database for this game version in the list: the static scan was skipped, log lines with SkyrimSE+RVA are not mapped to ids");
        else
        {
            var maxRva = lib.MaxRva;
            foreach (var (file, mod, path) in dlls)
            {
                FileInfo fi;
                try { fi = new FileInfo(path); if (!fi.Exists) continue; }
                catch (IOException) { continue; }
                var key = $"{path}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{lib.Version}|{ScanVersion}";
                if (!cache.TryGetValue(key, out var c))
                {
                    byte[] bytes;
                    try { bytes = File.ReadAllBytes(path); }
                    catch (IOException) { continue; }
                    var (ids, sites) = Scan(bytes, lib, maxRva);
                    c = new CachedScan { Ids = ids, Sites = sites.Select(x => $"{x.Id}+{x.Offset:X}").ToList() };
                }
                fresh[key] = c;
                r.Scans.Add(new HookScan(file, mod, c.Ids, c.Sites.Select(s => s.Split('+')).Select(p => new HookAddr(ulong.Parse(p[0]), Convert.ToUInt32(p[1], 16))).ToList()));
            }
            r.DllsScanned = r.Scans.Count;
            if (cacheFile != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
                Json.Write(cacheFile, fresh);
            }
        }

        // the DLLs' own logs of the last launch
        var byKey = dlls.GroupBy(d => Key(Path.GetFileNameWithoutExtension(d.File))).ToDictionary(g => g.Key, g => g.First().File);
        if (Directory.Exists(skseLogDir))
            foreach (var f in new DirectoryInfo(skseLogDir).GetFiles("*.log"))
            {
                if (SkipLog().IsMatch(f.Name) || f.Length > 30L * 1024 * 1024) continue;
                if (logsSince != null && f.LastWriteTime < logsSince.Value.AddMinutes(-1)) continue;
                var stem = Regex.Replace(Path.GetFileNameWithoutExtension(f.Name), @"([._-](?:\d+|previous|prev|old))+$", "", RegexOptions.IgnoreCase);
                var dll = byKey.TryGetValue(Key(stem), out var d) ? d : f.Name;
                // shared read: a running game holds its plugins' logs open for writing (File.ReadLines cannot open them)
                List<string> lines;
                try { lines = ReadShared(f.FullName); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r.LogsSkipped.Add(f.Name); continue; }
                r.LogsRead++;
                r.Sites.AddRange(ReadLog(dll, f.Name, lines, lib));
            }
        // Lean Crash Helper NG's list of the hooks it found on the crash path at the last crash: calls each DLL had
        // really redirected, whatever its own log says (any age: it names its crash time)
        var lean = Path.Combine(skseLogDir, LeanCrashHelper.HooksFile);
        if (lib != null && File.Exists(lean))
            try
            {
                r.Sites.AddRange(LeanCrashHelper.HookSites(lean, lib, d => byKey.TryGetValue(Key(Path.GetFileNameWithoutExtension(d)), out var f) ? f : d));
                r.LogsRead++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r.LogsSkipped.Add(LeanCrashHelper.HooksFile); }
        r.Clashes = Clashes(r.Sites, r.Scans);
        return r;
    }

    /// <summary>A log's lines, read while another process may still write it.</summary>
    public static List<string> ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        var list = new List<string>();
        while (sr.ReadLine() is { } l) list.Add(l);
        return list;
    }

    public sealed class CachedScan
    {
        public List<ulong> Ids { get; set; } = [];
        public List<string> Sites { get; set; } = [];
    }

    /// <summary>Two DLLs on one id, strongest first (see HookClash).</summary>
    public static List<HookClash> Clashes(List<HookSite> sites, List<HookScan> scans)
    {
        var list = new List<HookClash>();
        var done = new HashSet<string>();
        // DLLs whose own log names a site: a site with a known offset beats the same id without one
        var logged = sites.Where(s => s.Status != "mentioned").Select(s => s.Offset != null ? s
            : s with { Offset = sites.FirstOrDefault(o => o.Dll == s.Dll && o.Id == s.Id && o.Offset != null)?.Offset }).ToList();
        foreach (var g in logged.GroupBy(s => s.Id))
        {
            var dlls = g.Select(s => s.Dll).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dlls.Count < 2) continue;
            var off = g.Select(s => s.Offset).FirstOrDefault(o => o != null);
            var sameOffset = g.Where(s => s.Offset != null).Select(s => s.Offset).Distinct().Count() <= 1;
            var why = string.Join("; ", g.GroupBy(s => s.Dll).Select(x => $"{x.Key} {string.Join("/", x.Select(s => s.Status).Distinct())}"));
            list.Add(new HookClash("conflict", g.Key, sameOffset ? off : null, dlls,
                $"two logs name ID {g.Key}{(sameOffset && off != null ? $" +0x{off:X}" : "")}: {why}"));
            done.Add($"{g.Key}");
        }
        // a site one DLL could not patch, named exactly (or by id) in another DLL's code
        foreach (var s in logged.Where(s => s.Status == "not-applied"))
        {
            var exact = scans.Where(c => !c.Dll.Equals(s.Dll, StringComparison.OrdinalIgnoreCase) &&
                                         c.Sites.Any(x => x.Id == s.Id && (s.Offset == null || x.Offset == s.Offset))).Select(c => c.Dll).ToList();
            var byId = scans.Where(c => !c.Dll.Equals(s.Dll, StringComparison.OrdinalIgnoreCase) && !exact.Contains(c.Dll) && c.Ids.Contains(s.Id)).Select(c => c.Dll).ToList();
            if (exact.Count + byId.Count == 0 || !done.Add($"{s.Id}|{s.Dll}|na")) continue;
            var at = $"ID {s.Id}{(s.Offset != null ? $" +0x{s.Offset:X}" : "")}";
            list.Add(new HookClash("likely", s.Id, s.Offset, [s.Dll, .. exact, .. byId],
                $"{s.Dll} logged not applied at {at}; " +
                (exact.Count > 0 ? $"{string.Join(", ", exact)} name{(exact.Count == 1 ? "s" : "")} that exact address in code" : "") +
                (exact.Count > 0 && byId.Count > 0 ? "; " : "") +
                (byId.Count > 0 ? $"{string.Join(", ", byId)} name{(byId.Count == 1 ? "s" : "")} ID {s.Id} in code" : "") +
                " - the likely other hook"));
        }
        // an applied site another DLL's code names exactly: two writers on one call site, the load order decides
        foreach (var s in logged.Where(s => s.Status == "applied" && s.Offset != null))
        {
            var exact = scans.Where(c => !c.Dll.Equals(s.Dll, StringComparison.OrdinalIgnoreCase) && c.Sites.Contains(new HookAddr(s.Id, s.Offset!.Value))).Select(c => c.Dll).ToList();
            if (exact.Count == 0 || done.Contains($"{s.Id}") || !done.Add($"{s.Id}|{s.Dll}|ap")) continue;
            list.Add(new HookClash("likely", s.Id, s.Offset, [s.Dll, .. exact],
                $"{s.Dll} applied at ID {s.Id} +0x{s.Offset:X}; {string.Join(", ", exact)} name{(exact.Count == 1 ? "s" : "")} that exact address in code - whichever loads second finds changed bytes"));
        }
        // the same exact address in two DLLs' code
        foreach (var g in scans.SelectMany(c => c.Sites.Select(x => (x.Id, x.Offset, c.Dll))).GroupBy(x => (x.Id, x.Offset)))
        {
            var dlls = g.Select(x => x.Dll).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dlls.Count is < 2 or > 3 || g.Key.Offset == 0 || done.Contains($"{g.Key.Id}")) continue;
            list.Add(new HookClash("shared-site", g.Key.Id, g.Key.Offset, dlls, $"code of {string.Join(", ", dlls)} names the same address (ID {g.Key.Id} +0x{g.Key.Offset:X}) - a lead"));
        }
        // the same paired id in two or three DLLs (more: a common helper, not a hook)
        foreach (var g in scans.SelectMany(c => c.Ids.Select(id => (Id: id, c.Dll))).GroupBy(x => x.Id))
        {
            var dlls = g.Select(x => x.Dll).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dlls.Count is < 2 or > 3 || done.Contains($"{g.Key}")) continue;
            list.Add(new HookClash("shared-id", g.Key, null, dlls, $"code of {string.Join(", ", dlls)} names ID {g.Key} - a lead"));
        }
        var rank = new Dictionary<string, int> { ["conflict"] = 0, ["likely"] = 1, ["shared-site"] = 2, ["shared-id"] = 3 };
        return list.OrderBy(c => rank[c.Strength]).ThenBy(c => c.Id).ToList();
    }

    public static string Summary(HookReport r)
    {
        var by = r.Clashes.GroupBy(c => c.Strength).ToDictionary(g => g.Key, g => g.Count());
        var partial = r.LogsSkipped.Count == 0 ? "" :
            $"PARTIAL - {r.LogsSkipped.Count} log(s) could not be read ({string.Join(", ", r.LogsSkipped.Take(5))}{(r.LogsSkipped.Count > 5 ? ", ..." : "")}): " +
            "their patch sites are missing; run again with the game closed. ";
        return partial + $"hook map: {r.DllsScanned} DLLs scanned, {r.LogsRead} logs of the last launch read, {r.Sites.Count} patch sites logged; " +
               $"{by.GetValueOrDefault("conflict")} conflict(s), {by.GetValueOrDefault("likely")} likely, " +
               $"{by.GetValueOrDefault("shared-site") + by.GetValueOrDefault("shared-id")} weaker leads (two or three DLLs' code naming one address / id: hooks.md, --id / --dll)";
    }

    public static string Render(HookReport r, ulong? onlyId = null, string? onlyDll = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Hook map").AppendLine();
        sb.AppendLine($"Taken {r.Taken}; game {r.Runtime ?? "?"}; Address Library {r.Library ?? "none"}; logs written since {r.LogsSince ?? "(any time)"}.");
        sb.AppendLine("Static ids are heuristic (code immediates that are ids and sit next to another one, or exact game addresses); log sites are each DLL's own words.").AppendLine();
        foreach (var n in r.Notes) sb.AppendLine($"- NOTE: {n}");
        if (r.LogsSkipped.Count > 0)
            sb.AppendLine($"- PARTIAL: {r.LogsSkipped.Count} log(s) could not be read, their patch sites are missing: {string.Join(", ", r.LogsSkipped)}");
        bool Pick(ulong id, IEnumerable<string> dlls) => (onlyId == null || id == onlyId) &&
                                                         (onlyDll == null || dlls.Any(d => d.Contains(onlyDll, StringComparison.OrdinalIgnoreCase)));
        var clashes = r.Clashes.Where(c => Pick(c.Id, c.Dlls)).ToList();
        sb.AppendLine($"## Two DLLs on one id ({clashes.Count})").AppendLine();
        // every conflict / likely one; the weaker leads capped (all of them with --id / --dll, and in hooks.json). Ids that
        // many unrelated DLLs name (shared CommonLib / SKSE startup code, e.g. 466-471) are leads for nobody: left out
        var crowded = r.Scans.SelectMany(x => x.Ids.Distinct().Select(i => (i, x.Dll))).GroupBy(t => t.i).Where(g => g.Count() >= 8).Select(g => g.Key).ToHashSet();
        var cap = onlyId != null || onlyDll != null ? 500 : 100;
        var weak = clashes.Where(c => c.Strength is "shared-site" or "shared-id" && (onlyId != null || !crowded.Contains(c.Id))).ToList();
        var shown = clashes.Where(c => c.Strength is "conflict" or "likely")
            .Concat(weak.Where(c => c.Strength == "shared-site").Take(cap)).Concat(weak.Where(c => c.Strength == "shared-id").Take(cap)).ToList();
        if (shown.Count < clashes.Count)
            sb.AppendLine($"({clashes.Count - shown.Count} more weak leads in hooks.json{(crowded.Count > 0 ? $", {clashes.Count(c => c.Strength is "shared-site" or "shared-id" && crowded.Contains(c.Id))} of them on {crowded.Count} id(s) that 8+ DLLs name (common startup code)" : "")}; --id N or --dll NAME shows them here)").AppendLine();
        sb.AppendLine("| strength | id | offset | DLLs | why |").AppendLine("|---|---:|---|---|---|");
        foreach (var c in shown)
            sb.AppendLine($"| {c.Strength} | {c.Id} | {(c.Offset != null ? $"+0x{c.Offset:X}" : "")} | {string.Join(", ", c.Dlls)} | {c.Why.Replace("|", "/")} |");
        var sites = r.Sites.Where(s => Pick(s.Id, [s.Dll])).ToList();
        sb.AppendLine().AppendLine($"## Patch sites the logs name ({sites.Count})").AppendLine();
        sb.AppendLine("| DLL | id | offset | status | log | line |").AppendLine("|---|---:|---|---|---|---|");
        foreach (var s in sites.OrderBy(s => s.Dll).ThenBy(s => s.Id))
            sb.AppendLine($"| {s.Dll} | {s.Id} | {(s.Offset != null ? $"+0x{s.Offset:X}" : "")} | {s.Status} | {s.Log} | {s.Line.Replace("|", "/")} |");
        sb.AppendLine().AppendLine("## Static scan per DLL").AppendLine();
        sb.AppendLine("| DLL | mod | paired ids | exact game addresses | ids (first 12) |").AppendLine("|---|---|---:|---:|---|");
        foreach (var s in r.Scans.Where(s => onlyId == null || s.Ids.Contains(onlyId.Value) || s.Sites.Any(x => x.Id == onlyId))
                     .Where(s => onlyDll == null || s.Dll.Contains(onlyDll, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(s => s.Ids.Count))
            sb.AppendLine($"| {s.Dll} | {s.Mod} | {s.Ids.Count} | {s.Sites.Count} | {string.Join(", ", s.Ids.Take(12))} |");
        return sb.ToString();
    }
}
