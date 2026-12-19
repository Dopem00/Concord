using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One hang, stall or crash report by an outside recorder. Tool: "SkyrimDiag" (its *_SkyrimDiagSummary.json +
/// *_SkyrimDiagReport.txt), "TheWatcher" (its capture folders independent_emergency_* / independent_manual_* with
/// verdict.txt, stall_* with stacks.txt) or "BlackBox" (Hang_*.txt, also a copy kept with a dump, e.g.
/// live1214\hang_1218_*). Kind: hang / crash / stall / ... as the tool names it. Verdict: its one-line answer;
/// Suspects: the DLLs / mods it names, most likely first; Bucket: SkyrimDiag's crash bucket key (the same freeze twice
/// has the same key).</summary>
public sealed record DiagReport(string Tool, string Kind, DateTime At, string File, string? Verdict, List<string> Suspects,
    string? Confidence, string? Bucket, string? Where);

/// <summary>Reads SkyrimDiag's output folder (SkyrimDiag_{Hang,Crash}_yyyyMMdd_HHmmss_mmm_*.json / .txt) and BlackBox
/// hang reports in any folder given, newest first. SkyrimDiag writes into its own folder (its config, or next to
/// SkyrimDiagHelper.exe): CONCORD_SKYRIMDIAG, else a private pack's "skyrimdiag" setting; no fixed default.</summary>
public static class SkyrimDiag
{
    public static string? DefaultDir =>
        Environment.GetEnvironmentVariable("CONCORD_SKYRIMDIAG") is { Length: > 0 } d ? d : Util.PrivatePack.Setting("skyrimdiag");

    private static readonly Regex DiagName = new(@"^SkyrimDiag_(?<kind>[A-Za-z]+)_(?<d>\d{8})_(?<t>\d{6})_(?<ms>\d+)_SkyrimDiagSummary\.json$", RegexOptions.IgnoreCase);
    private static readonly Regex BbName = new(@"^Hang_(?<d>\d{4}-\d{2}-\d{2})_(?<t>\d{2}-\d{2}-\d{2})\.txt$", RegexOptions.IgnoreCase);
    private static readonly Regex WatcherName = new(@"^(?<kind>independent_emergency|independent_manual|stall)_(?<d>\d{8})_(?<t>\d{6})(_\d+)*$", RegexOptions.IgnoreCase);

    /// <summary>The recorders' usual folders that exist: SkyrimDiag's, The Watcher's and BlackBox's (My Games\SKSE).</summary>
    public static List<string> DefaultDirs(string? myGames = null)
    {
        var skse = Path.Combine(myGames ?? GameLogs.DefaultMyGames(), "SKSE");
        return new[] { DefaultDir, Path.Combine(skse, "TheWatcher"), Path.Combine(skse, "BlackBox") }.Where(d => d != null && Directory.Exists(d)).Select(d => d!).ToList();
    }

    /// <summary>Every report in the folders (each searched one level deep, so a folder of hang_* copies works), from
    /// <paramref name="since"/> on, newest first. The same BlackBox report in two folders counts once.</summary>
    public static List<DiagReport> Read(IEnumerable<string> dirs, DateTime? since = null, DateTime? until = null)
    {
        var list = new List<DiagReport>();
        foreach (var dir in dirs.Where(Directory.Exists))
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 }))
            {
                var name = Path.GetFileName(f);
                DiagReport? r = null;
                try
                {
                    if (DiagName.Match(name) is { Success: true } m) r = ReadDiag(f, m);
                    else if (BbName.Match(name) is { Success: true } b) r = ReadBlackBox(f, b);
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
                if (r == null || since != null && r.At < since || until != null && r.At > until) continue;
                list.Add(r);
            }
        foreach (var dir in dirs.Where(Directory.Exists))
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                if (WatcherName.Match(Path.GetFileName(d)) is not { Success: true } w) continue;
                DiagReport? r = null;
                try { r = ReadWatcher(d, w); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                if (r == null || since != null && r.At < since || until != null && r.At > until) continue;
                list.Add(r);
            }
        return list.DistinctBy(r => (r.Tool, r.At, r.Kind)).OrderByDescending(r => r.At).ToList();
    }

    private static DiagReport ReadDiag(string file, Match m)
    {
        var at = DateTime.ParseExact(m.Groups["d"].Value + m.Groups["t"].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = doc.RootElement;
        var suspects = new List<string>();
        string? confidence = null;
        if (root.TryGetProperty("actionable_candidates", out var cands) && cands.ValueKind == JsonValueKind.Array)
            foreach (var c in cands.EnumerateArray())
            {
                var id = Str(c, "display_name") ?? Str(c, "module_filename") ?? Str(c, "primary_identifier");
                if (id == null) continue;
                confidence ??= Str(c, "confidence");
                suspects.Add(Str(c, "confidence") is { } conf ? $"{id} ({conf})" : id);
            }
        var kind = m.Groups["kind"].Value.ToLowerInvariant();
        if (root.TryGetProperty("analysis", out var an))
        {
            if (Bool(an, "is_slow_shutdown")) kind = "slow-shutdown";
            else if (Bool(an, "is_manual_capture")) kind = "manual";
        }
        // the report's own quick answer (its first lines) is the verdict
        string? verdict = null, where = null, bucket = null;
        var report = file.Replace("_SkyrimDiagSummary.json", "_SkyrimDiagReport.txt");
        if (File.Exists(report))
        {
            var lines = File.ReadLines(report).Take(80).ToList();
            var qa = lines.FindIndex(l => l.Trim().Equals("Quick answer", StringComparison.OrdinalIgnoreCase));
            if (qa >= 0) verdict = string.Join(" ", lines.Skip(qa + 1).TakeWhile(l => l.Trim().Length > 0).Select(l => l.Trim()));
            bucket = lines.FirstOrDefault(l => l.StartsWith("CrashBucketKey:"))?[15..].Trim();
            if (lines.FirstOrDefault(l => l.StartsWith("Summary:")) is { } s && Regex.Match(s, @"Open at the time: ([^.]+)\.") is { Success: true } o) where = o.Groups[1].Value;
        }
        verdict ??= Str(root, "summary_sentence") ?? Str(root, "summary");
        return new DiagReport("SkyrimDiag", kind, at, file, verdict, suspects, confidence, bucket, where);
    }

    private static DiagReport ReadBlackBox(string file, Match m)
    {
        var at = DateTime.ParseExact($"{m.Groups["d"].Value} {m.Groups["t"].Value}", "yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
        var lines = File.ReadLines(file).Take(60).ToList();
        var stopped = lines.FirstOrDefault(l => l.StartsWith("Main thread stopped", StringComparison.OrdinalIgnoreCase));
        var kind = stopped != null && Regex.Match(stopped, @"stopped for (\d+) s") is { Success: true } s && long.TryParse(s.Groups[1].Value, out var secs) && secs < 10
            ? "stall" : "hang";
        var sig = lines.FirstOrDefault(l => l.StartsWith("Signature:"))?[10..].Trim();
        var verdict = lines.FirstOrDefault(l => l.StartsWith("VERDICT:"))?[8..].Trim() ?? sig;
        var suspects = lines.FirstOrDefault(l => l.StartsWith("Suspects", StringComparison.OrdinalIgnoreCase)) is { } sl && sl.IndexOf(':') is var c and > 0
            ? sl[(c + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() : [];
        var where = lines.FirstOrDefault(l => l.StartsWith("Location:"))?[9..].Trim();
        return new DiagReport("BlackBox", kind, at, file, verdict, suspects, null, sig, where is "???" ? null : where);
    }

    /// <summary>The Watcher: an independent capture (verdict.txt: VERDICT, SIGNATURE, the DLLs on the stuck thread's chain,
    /// the capture reason) or a stall report (stacks.txt: the reason, whether the game recovered, the cell).</summary>
    private static DiagReport? ReadWatcher(string dir, Match m)
    {
        var at = DateTime.ParseExact(m.Groups["d"].Value + m.Groups["t"].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var kind = m.Groups["kind"].Value.ToLowerInvariant() switch { "stall" => "stall", "independent_manual" => "manual", _ => "hang" };
        var verdictFile = Path.Combine(dir, "verdict.txt");
        if (File.Exists(verdictFile))
        {
            var lines = File.ReadLines(verdictFile).Take(80).ToList();
            var verdict = lines.FirstOrDefault(l => l.StartsWith("VERDICT:"))?[8..].Trim();
            var reason = lines.FirstOrDefault(l => l.StartsWith("Capture reason:"))?[15..].Trim();
            var sig = lines.FirstOrDefault(l => l.StartsWith("SIGNATURE:"))?[10..].Trim();
            var mods = lines.FirstOrDefault(l => l.StartsWith("Mod DLLs on the stuck thread", StringComparison.OrdinalIgnoreCase)) is { } ml && ml.IndexOf(':') is var c and > 0
                ? ml[(c + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() : [];
            return new DiagReport("TheWatcher", kind, at, verdictFile, verdict + (reason != null ? $" ({reason})" : ""), mods, null, sig, null);
        }
        var stacks = Path.Combine(dir, "stacks.txt");
        if (!File.Exists(stacks)) return null;
        var sl = File.ReadLines(stacks).Take(20).ToList();
        var why = sl.FirstOrDefault(l => l.StartsWith("Reason:"))?[7..].Trim();
        var recovered = sl.Any(l => l.StartsWith("RECOVERED", StringComparison.Ordinal));
        var where = sl.FirstOrDefault(l => l.StartsWith("Context:")) is { } ctx && Regex.Match(ctx, @"cell [0-9A-F]+ '([^']*)'") is { Success: true } cm ? cm.Groups[1].Value : null;
        return new DiagReport("TheWatcher", kind, at, stacks, (recovered ? "recovered stall" : "stall") + (why != null ? $": {why}" : ""), [], null, null,
            where is { Length: > 0 } ? where : null);
    }

    private static string? Str(JsonElement e, string n) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static bool Bool(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>The reports as markdown lines, newest first; a bucket / signature seen more than once is counted.</summary>
    public static string Render(IReadOnlyList<DiagReport> reports, int max = 40)
    {
        var sb = new StringBuilder();
        var repeats = reports.Where(r => r.Bucket != null).GroupBy(r => r.Bucket!).Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.Count());
        foreach (var r in reports.Take(max))
            sb.AppendLine($"- {r.At:yyyy-MM-dd HH:mm:ss} {r.Tool} {r.Kind}{(r.Where != null ? $" at {r.Where}" : "")}: {r.Verdict ?? "(no verdict)"}" +
                          (r.Suspects.Count > 0 ? $" - suspects: {string.Join(", ", r.Suspects.Take(6))}" : "") +
                          (r.Bucket != null && repeats.TryGetValue(r.Bucket, out var n) ? $" - seen {n}x" : "") + $" ({Path.GetFileName(r.File)})");
        if (reports.Count > max) sb.AppendLine($"- ... {reports.Count - max} older");
        return sb.ToString();
    }
}
