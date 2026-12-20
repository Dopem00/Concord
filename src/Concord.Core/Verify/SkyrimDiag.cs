using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One hang, stall or crash report by an outside recorder. Tool: "SkyrimDiag" (its *_SkyrimDiagSummary.json +
/// *_SkyrimDiagReport.txt), "TheWatcher" (its capture folders independent_emergency_* / independent_manual_* with
/// verdict.txt, stall_* with stacks.txt; events_*.log, SessionHistory.txt / LastSession.txt, status.json), "BlackBox"
/// (Hang_*.txt, also a copy kept with a dump, e.g. live1214\hang_1218_*; Session_*.log, LastSession.txt) or
/// "LeanCrashHelperNG" (crash-*.html beside a Crash Logger log, LeanCrashHelperNG-hooks.txt). Kind: hang / crash / stall /
/// freeze / unclean end / loading screen / vram / ram / warning / manual ... as the tool names it. Verdict: its one-line
/// answer; Suspects: the DLLs / mods it names, most likely first; Bucket: SkyrimDiag's crash bucket key (the same freeze
/// twice has the same key); Also: the other recorders' reports of the same event, merged into this one.</summary>
public sealed record DiagReport(string Tool, string Kind, DateTime At, string File, string? Verdict, List<string> Suspects,
    string? Confidence, string? Bucket, string? Where, List<string>? Also = null);

/// <summary>Reads SkyrimDiag's output folder (SkyrimDiag_{Hang,Crash}_yyyyMMdd_HHmmss_mmm_*.json / .txt), BlackBox's and
/// The Watcher's folders and Lean Crash Helper NG's pages in any folder given, newest first. SkyrimDiag writes into its
/// own folder (its config, or next to SkyrimDiagHelper.exe): CONCORD_SKYRIMDIAG, else a private pack's "skyrimdiag"
/// setting; no fixed default. The same event seen by two recorders (or twice by one, a capture and its stall report)
/// counts once: the richest report, with the others in Also.</summary>
public static class SkyrimDiag
{
    public static string? DefaultDir =>
        Environment.GetEnvironmentVariable("CONCORD_SKYRIMDIAG") is { Length: > 0 } d ? d : Util.PrivatePack.Setting("skyrimdiag");

    private static readonly Regex DiagName = new(@"^SkyrimDiag_(?<kind>[A-Za-z]+)_(?<d>\d{8})_(?<t>\d{6})_(?<ms>\d+)_SkyrimDiagSummary\.json$", RegexOptions.IgnoreCase);
    private static readonly Regex BbName = new(@"^Hang_(?<d>\d{4}-\d{2}-\d{2})_(?<t>\d{2}-\d{2}-\d{2})\.txt$", RegexOptions.IgnoreCase);
    private static readonly Regex BbSessionName = new(@"^Session_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.log$", RegexOptions.IgnoreCase);
    private static readonly Regex WatcherName = new(@"^(?<kind>independent_emergency|independent_manual|stall)_(?<d>\d{8})_(?<t>\d{6})(_\d+)*$", RegexOptions.IgnoreCase);
    private static readonly Regex WatcherEventsName = new(@"^events_\d{8}_\d{6}\.log$", RegexOptions.IgnoreCase);
    private static readonly Regex CrashName = new(@"^crash-(?<t>\d{4}-\d\d-\d\d-\d\d-\d\d-\d\d)\.(?<ext>log|html)$", RegexOptions.IgnoreCase);
    private static readonly Regex BbLine = new(@"^(?<t>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)(?:\.\d+)? \[(?<tag>[A-Z]+)\] (?<body>.*)$");
    private static readonly Regex WatcherLine = new(@"^\[(?<t>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)(?:\.\d+)?\] (?<body>.*)$");
    private static readonly Regex Exc = new(@"first-chance (?<what>\w+) \([^)]*\) at (?<at>\S+)");

    /// <summary>Crash Logger's own logs: merge partners only (they have their own section), never a row alone.</summary>
    public const string CrashLogger = "CrashLogger";
    /// <summary>Trainwreck's logs (SKSE\Crashlogs\&lt;time&gt;.log): merge partners only, like Crash Logger's.</summary>
    public const string Trainwreck = "Trainwreck";

    /// <summary>The recorders' usual folders that exist: SkyrimDiag's, The Watcher's and BlackBox's (My Games\SKSE).</summary>
    public static List<string> DefaultDirs(string? myGames = null)
    {
        var skse = Path.Combine(myGames ?? GameLogs.DefaultMyGames(), "SKSE");
        return new[] { DefaultDir, Path.Combine(skse, "TheWatcher"), Path.Combine(skse, "BlackBox") }.Where(d => d != null && Directory.Exists(d)).Select(d => d!).ToList();
    }

    /// <summary>Every report in the folders (each searched one level deep, so a folder of hang_* copies works), from
    /// <paramref name="since"/> on, newest first. crashDir: Crash Logger's folder, for Lean Crash Helper NG's pages and
    /// hooks list and to match a recorder's crash to its Crash Logger or Trainwreck log. shownElsewhere: tools a caller lists in a section of
    /// its own; an event only they saw is left out (one another recorder saw too stays, with them in Also).</summary>
    public static List<DiagReport> Read(IEnumerable<string> dirs, DateTime? since = null, DateTime? until = null, string? crashDir = null,
        IReadOnlyCollection<string>? shownElsewhere = null)
    {
        var list = new List<DiagReport>();
        void Add(IEnumerable<DiagReport?> rows)
        {
            foreach (var r in rows)
                if (r != null && (since == null || r.At >= since) && (until == null || r.At <= until)) list.Add(r);
        }
        void Try(Func<IEnumerable<DiagReport?>> read)
        {
            try { Add(read().ToList()); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or FormatException or InvalidOperationException) { }
        }
        var dirList = dirs.Where(Directory.Exists).ToList();
        foreach (var dir in dirList)
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 }))
            {
                var name = Path.GetFileName(f);
                if (DiagName.Match(name) is { Success: true } m) Try(() => [ReadDiag(f, m)]);
                else if (BbName.Match(name) is { Success: true } b) Try(() => [ReadBlackBox(f, b)]);
                else if (BbSessionName.IsMatch(name)) Try(() => ReadBlackBoxSession(f));
                else if (WatcherEventsName.IsMatch(name)) Try(() => ReadWatcherEvents(f));
                else if (name.Equals("SessionHistory.txt", StringComparison.OrdinalIgnoreCase)) Try(() => ReadWatcherHistory(f));
                else if (name.Equals("LastSession.txt", StringComparison.OrdinalIgnoreCase)) Try(() => [ReadLastSession(f)]);
                else if (name.Equals("status.json", StringComparison.OrdinalIgnoreCase)) Try(() => [ReadWatcherStatus(f)]);
            }
        foreach (var dir in dirList)
            foreach (var d in Directory.EnumerateDirectories(dir))
                if (WatcherName.Match(Path.GetFileName(d)) is { Success: true } w) Try(() => [ReadWatcher(d, w)]);
        if (crashDir != null && Directory.Exists(crashDir)) Try(() => ReadCrashFolder(crashDir));
        // a copy of one report counts once (the copy with more suspects); then one event, many recorders: one row
        var unique = Unique(list);
        var skip = new HashSet<string>(shownElsewhere ?? [], StringComparer.OrdinalIgnoreCase) { CrashLogger, Trainwreck };
        return Merge(unique).Where(r => !(skip.Contains(r.Tool) && (r.Also ?? []).All(a => skip.Contains(a.Split(' ')[0]))))
            .OrderByDescending(r => r.At).ToList();
    }

    // ---------------------------------------------------------------- merging

    /// <summary>A copy of one report (same recorder, time and kind) counts once: the copy with more suspects, then the
    /// richer kind of report (BlackBox's LastSession.txt, with its location, over its Session_*.log line).</summary>
    public static List<DiagReport> Unique(IEnumerable<DiagReport> reports) =>
        reports.GroupBy(r => (r.Tool, r.At, r.Kind)).Select(g => g.OrderByDescending(r => r.Suspects.Count).ThenBy(Rank).First()).ToList();

    /// <summary>The kinds that can be one event: a freeze is a hang to one recorder and a stall to another.</summary>
    private static string Class(string kind) => kind switch
    {
        "crash" or "unclean end" => "crash",
        "hang" or "freeze" or "stall" or "slow-shutdown" => "freeze",
        _ => kind,
    };

    /// <summary>How far apart two recorders' times of one event may be: a freeze is reported at 8 s by one and 20 s by
    /// another; a loading screen at its 60th second by one and at its end by another. A crash is an instant: every recorder
    /// writes it within seconds, and the next launch can crash again a minute later (18 Dec: 64 s apart).</summary>
    private static TimeSpan Window(string cls) => TimeSpan.FromSeconds(cls == "loading screen" ? 180 : cls == "crash" ? 30 : 120);

    /// <summary>The richest kind of report leads: a report file (0), a stall report or end-of-session note (1), a line of
    /// a running log (2), a Crash Logger or Trainwreck log (3: they have their own section).</summary>
    private static int Rank(DiagReport r)
    {
        if (r.Tool is CrashLogger or Trainwreck) return 3;
        var n = Path.GetFileName(r.File);
        if (n.StartsWith("Session_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("events_", StringComparison.OrdinalIgnoreCase) ||
            n.Equals("status.json", StringComparison.OrdinalIgnoreCase)) return 2;
        return n is "stacks.txt" or "LastSession.txt" or "SessionHistory.txt" ? 1 : 0;
    }

    /// <summary>The kind of source: two reports of one source are two events, never one (two captures, two stalls in one log).</summary>
    private static string Source(DiagReport r) => r.Tool + ":" + Regex.Replace(Path.GetFileName(r.File), @"[\d_-]+.*$", "");

    /// <summary>The report's name for a list: its capture folder for The Watcher's fixed file names.</summary>
    public static string Label(DiagReport r)
    {
        var n = Path.GetFileName(r.File);
        return n is "verdict.txt" or "stacks.txt" ? Path.GetFileName(Path.GetDirectoryName(r.File)) ?? n : n;
    }

    /// <summary>Reports of one kind close in time and from different sources become one row; a row spans at most one
    /// window from its first report (no chaining).</summary>
    public static List<DiagReport> Merge(IEnumerable<DiagReport> reports)
    {
        var rows = new List<DiagReport>();
        foreach (var g in reports.GroupBy(r => Class(r.Kind)))
        {
            var window = Window(g.Key);
            var open = new List<List<DiagReport>>();
            foreach (var r in g.OrderBy(r => r.At).ThenBy(Rank))
            {
                var c = open.FirstOrDefault(c => r.At - c[0].At <= window && c.All(x => Source(x) != Source(r)));
                if (c != null) c.Add(r);
                else open.Add([r]);
            }
            rows.AddRange(open.Select(Join));
        }
        return rows;
    }

    private static DiagReport Join(List<DiagReport> c)
    {
        if (c.Count == 1) return c[0];
        var lead = c.OrderBy(Rank).ThenBy(r => r.At).First();
        var others = c.Where(r => r != lead).ToList();
        return lead with
        {
            Verdict = lead.Verdict ?? others.Select(o => o.Verdict).FirstOrDefault(v => v != null),
            Suspects = lead.Suspects.Concat(others.SelectMany(o => o.Suspects)).DistinctBy(s => s.Split(' ')[0], StringComparer.OrdinalIgnoreCase).ToList(),
            Bucket = lead.Bucket ?? others.Select(o => o.Bucket).FirstOrDefault(b => b != null),
            Where = lead.Where ?? others.Select(o => o.Where).FirstOrDefault(w => w != null),
            Also = others.Select(o => $"{o.Tool} {o.Kind} ({Label(o)})").Distinct().ToList(),
        };
    }

    // ---------------------------------------------------------------- SkyrimDiag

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

    // ---------------------------------------------------------------- BlackBox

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

    /// <summary>BlackBox 1.9's session journal (Session_&lt;date&gt;.log): main-thread stalls ([STALL] ... resumed after N s;
    /// one that never resumed is a freeze), [WARN] lines (VRAM high), [MEM] PAGING, loading screens it marks slow, and
    /// its verdict on the previous session ("previous session X DID NOT end cleanly") as an unclean end of that session.
    /// [HANG] lines are left to the Hang_*.txt report.</summary>
    private static List<DiagReport> ReadBlackBoxSession(string file)
    {
        var list = new List<DiagReport>();
        string? cell = null, stallWhere = null;
        DateTime? stallAt = null;
        foreach (var line in HookMap.ReadShared(file))
        {
            if (BbLine.Match(line) is not { Success: true } m) continue;
            var t = Ts(m.Groups["t"].Value);
            var body = m.Groups["body"].Value;
            switch (m.Groups["tag"].Value)
            {
                case "CELL":
                    cell = body.Split(" | ")[0].Trim() is { Length: > 0 } c ? c : null;
                    break;
                case "STALL" when body.StartsWith("main thread has not run", StringComparison.Ordinal):
                    stallAt = t;
                    stallWhere = Regex.Match(body, @"\(at ([^)]+)\)") is { Success: true } w ? w.Groups[1].Value : cell;
                    break;
                case "STALL" when Regex.Match(body, @"resumed after ([\d.]+) s") is { Success: true } r:
                    list.Add(new DiagReport("BlackBox", "stall", stallAt ?? t, file, $"main thread stopped, resumed after {r.Groups[1].Value} s", [], null, null, stallWhere ?? cell));
                    stallAt = null;
                    break;
                case "WARN":
                    list.Add(new DiagReport("BlackBox", body.StartsWith("VRAM", StringComparison.OrdinalIgnoreCase) ? "vram" : "warning", t, file, body, [], null, null, cell));
                    break;
                case "MEM" when body.Contains("PAGING", StringComparison.Ordinal):
                    list.Add(new DiagReport("BlackBox", "ram", t, file, body, [], null, null, cell));
                    break;
                case "LOAD" when Regex.Match(body, @"^loading screen [\d.]+ s: .*? -> (?<to>.*?) \(slow\)") is { Success: true } l:
                    list.Add(new DiagReport("BlackBox", "loading screen", t, file, body, [], null, null, l.Groups["to"].Value is "?" or "???" ? cell : l.Groups["to"].Value));
                    break;
                case "INFO" when Regex.Match(body, @"^previous session (?<f>\S+\.log) (?<how>.*)$") is { Success: true } p &&
                                 !p.Groups["how"].Value.StartsWith("ended without any sign of trouble", StringComparison.Ordinal):
                    var prev = Path.Combine(Path.GetDirectoryName(file)!, p.Groups["f"].Value);
                    var (last, exc) = File.Exists(prev) ? LastRecord(prev) : (null, null);
                    list.Add(new DiagReport("BlackBox", "unclean end", last ?? t, File.Exists(prev) ? prev : file,
                        $"session {p.Groups["how"].Value}" + (exc != null ? $"; last exception: {exc}" : ""), exc != null ? Module(exc) : [], null, null, null));
                    break;
            }
        }
        if (stallAt != null)
            list.Add(new DiagReport("BlackBox", "hang", stallAt.Value, file, "main thread stopped and had not resumed when the log ended", [], null, null, stallWhere));
        return list;
    }

    /// <summary>A session journal's last record and its last exception there (not one inside Crash Logger, which faults
    /// while it writes the log), "ACCESS_VIOLATION at 0x0".</summary>
    private static (DateTime? Last, string? Exc) LastRecord(string file)
    {
        DateTime? last = null;
        var excs = new List<(DateTime, string)>();
        foreach (var line in HookMap.ReadShared(file))
            if (BbLine.Match(line) is { Success: true } m)
            {
                last = Ts(m.Groups["t"].Value);
                if (m.Groups["tag"].Value == "EXC" && Exc.Match(m.Groups["body"].Value) is { Success: true } e &&
                    !e.Groups["at"].Value.StartsWith("CrashLogger", StringComparison.OrdinalIgnoreCase))
                    excs.Add((last.Value, $"{e.Groups["what"].Value} at {e.Groups["at"].Value}"));
            }
        var end = excs.LastOrDefault(x => last - x.Item1 <= TimeSpan.FromSeconds(10));
        return (last, end.Item2);
    }

    private static List<string> Module(string exc) =>
        Regex.Match(exc, @"at (\S+?\.dll)\+", RegexOptions.IgnoreCase) is { Success: true } m ? [m.Groups[1].Value] : [];

    /// <summary>LastSession.txt: BlackBox's ("Previous session: ..., Result: ...") or The Watcher's ("How it ended: ...").
    /// A row only when the session did not end normally.</summary>
    private static DiagReport? ReadLastSession(string file)
    {
        var lines = HookMap.ReadShared(file);
        string? Val(string key) => lines.Select(l => l.TrimStart()).FirstOrDefault(l => l.StartsWith(key, StringComparison.Ordinal))?[key.Length..].Trim();
        if (Val("Result:") is { } result)
        {
            if (result.StartsWith("ended without any sign of trouble", StringComparison.Ordinal)) return null;
            var at = Val("Started") is { } st && Regex.Match(st, @"last record (\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)") is { Success: true } lr ? Ts(lr.Groups[1].Value) : File.GetLastWriteTime(file);
            var kind = Regex.IsMatch(result, "crash", RegexOptions.IgnoreCase) ? "crash" : Regex.IsMatch(result, "froze|freeze|hang", RegexOptions.IgnoreCase) ? "freeze" : "unclean end";
            var suspects = lines.Where(l => l.Contains("[EXC]", StringComparison.Ordinal)).SelectMany(Module).Distinct().ToList();
            var where = Val("Location:")?.Split(" | ")[0];
            return new DiagReport("BlackBox", kind, at, file, Cut(result, 300), suspects, null, null, where);
        }
        if (Val("How it ended:") is { } how && lines.Select(l => Regex.Match(l, @"Ended: (\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)")).FirstOrDefault(x => x.Success) is { } ended &&
            WatcherEnd(Ts(ended.Groups[1].Value), how) is { } we)
        {
            // the modules that kept faulting (access violations) are the suspects it names, on any of a module's lines
            var suspects = new List<string>();
            string? module = null;
            foreach (var l in lines)
                if (Regex.Match(l, @"^  (\S+\.(?:dll|exe))\s*$", RegexOptions.IgnoreCase) is { Success: true } mm) module = mm.Groups[1].Value;
                else if (module != null && Regex.Match(l, @"^ {3,}(\d+) x 0xC0000005") is { Success: true } av)
                    suspects.Add($"{module} ({av.Groups[1].Value} caught access violations)");
                else if (!l.StartsWith("   ", StringComparison.Ordinal)) module = null;
            return new DiagReport("TheWatcher", we.Kind, we.At, file, Cut(how, 300), suspects, null, null, Place(Val("Last place:")));
        }
        return null;
    }

    // ---------------------------------------------------------------- The Watcher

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
            var where = Place(lines.FirstOrDefault(l => l.StartsWith("Where:"))?[6..].Trim());
            return new DiagReport("TheWatcher", kind, at, verdictFile, verdict + (reason != null ? $" ({reason})" : ""), mods, null, sig, where);
        }
        var stacks = Path.Combine(dir, "stacks.txt");
        if (!File.Exists(stacks)) return null;
        var sl = File.ReadLines(stacks).Take(20).ToList();
        var why = sl.FirstOrDefault(l => l.StartsWith("Reason:"))?[7..].Trim();
        var recovered = sl.Any(l => l.StartsWith("RECOVERED", StringComparison.Ordinal));
        var cellName = sl.FirstOrDefault(l => l.StartsWith("Context:")) is { } ctx && Regex.Match(ctx, @"cell [0-9A-F]+ '(.*?)'(?=\s|$)") is { Success: true } cm ? cm.Groups[1].Value : null;
        return new DiagReport("TheWatcher", kind, at, stacks, (recovered ? "recovered stall" : "stall") + (why != null ? $": {why}" : ""), [], null, null,
            cellName is { Length: > 0 } ? cellName : null);
    }

    /// <summary>The Watcher's events_&lt;date&gt;.log (v17): "WARNING main thread did not finish a frame for N s" is a stall,
    /// "LONG LOAD" / "SLOW LOAD" a loading screen; the CELL lines say where. STALL CAPTURE lines point at the stall_*
    /// folder, read on its own.</summary>
    private static List<DiagReport> ReadWatcherEvents(string file)
    {
        var list = new List<DiagReport>();
        string? where = null;
        foreach (var line in HookMap.ReadShared(file))
        {
            if (WatcherLine.Match(line) is not { Success: true } m) continue;
            var body = m.Groups["body"].Value;
            if (body.StartsWith("CELL ", StringComparison.Ordinal)) where = Place(body);
            else if (body.StartsWith("WARNING ", StringComparison.Ordinal))
                list.Add(new DiagReport("TheWatcher", body.Contains("did not finish a frame", StringComparison.Ordinal) ? "stall" : "warning",
                    Ts(m.Groups["t"].Value), file, body[8..].Trim(), [], null, null, where));
            else if (body.StartsWith("LONG LOAD", StringComparison.Ordinal) || body.StartsWith("SLOW LOAD", StringComparison.Ordinal))
                list.Add(new DiagReport("TheWatcher", "loading screen", Ts(m.Groups["t"].Value), file, body, [], null, null, where));
        }
        return list;
    }

    /// <summary>SessionHistory.txt: one line per game session, "time  how it ended  |  CELL ..."; a crash or a freeze is a
    /// row (a freeze at the time it began: the end less its "no frame for N s").</summary>
    private static List<DiagReport> ReadWatcherHistory(string file)
    {
        var list = new List<DiagReport>();
        foreach (var line in HookMap.ReadShared(file))
            if (Regex.Match(line, @"^(?<t>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\s+(?<how>.*?)(?:\s+\|\s+(?<cell>CELL .*))?$") is { Success: true } m &&
                WatcherEnd(Ts(m.Groups["t"].Value), m.Groups["how"].Value) is { } e)
                list.Add(new DiagReport("TheWatcher", e.Kind, e.At, file, Cut(m.Groups["how"].Value, 300), [], null, null, Place(m.Groups["cell"].Value)));
        return list;
    }

    private static (string Kind, DateTime At)? WatcherEnd(DateTime ended, string how) =>
        how.StartsWith("CRASHED", StringComparison.Ordinal) ? ("crash", ended)
        : how.StartsWith("FROZE", StringComparison.Ordinal) ? ("freeze", Regex.Match(how, @"no frame for (\d+) s") is { Success: true } f ? ended.AddSeconds(-int.Parse(f.Groups[1].Value)) : ended)
        : null;

    /// <summary>status.json (rewritten every second while the game runs): a row only while it reports a stall.</summary>
    private static DiagReport? ReadWatcherStatus(string file)
    {
        using var doc = JsonDocument.Parse(string.Join("\n", HookMap.ReadShared(file)));
        var root = doc.RootElement;
        var state = Str(root, "state") ?? "";
        if (!Bool(root, "stall_episode") && !Regex.IsMatch(state, "stall|froz|hang", RegexOptions.IgnoreCase)) return null;
        var at = Str(root, "time") is { } t ? Ts(t) : File.GetLastWriteTime(file);
        var age = root.TryGetProperty("heartbeat_age_ms", out var a) && a.TryGetInt64(out var ms) ? $", last frame {ms / 1000.0:0.#} s ago" : "";
        var where = Str(root, "context") is { } ctx && Regex.Match(ctx, @"location '(.+?)'(?=\s|$)") is { Success: true } l ? l.Groups[1].Value : null;
        return new DiagReport("TheWatcher", "stall", at, file, $"live status: {state}{age}", [], null, null, where);
    }

    /// <summary>A cell as The Watcher writes it ("CELL 0001605E 'The Bannered Mare' (interior) location '...'", "CELL
    /// 0001A276 '' WhiterunWorld (6,-2) location 'Whiterun'"): its name, else its location, else worldspace and grid. A
    /// name may hold an apostrophe ('Uthgerd's House'): it ends at a quote before a space or the line's end.</summary>
    private static string? Place(string? cell)
    {
        if (cell == null || Regex.Match(cell, @"(?:CELL )?[0-9A-F]{8} '(?<n>.*?)'(?=\s|$)\s*(?<ws>[^']*?)\s*(?:location '(?<loc>.*)')?\s*$") is not { Success: true } m) return null;
        var n = m.Groups["n"].Value;
        return n is { Length: > 0 } and not "???" ? n : m.Groups["loc"].Value is { Length: > 0 } loc ? loc : m.Groups["ws"].Value.Replace("(interior)", "").Trim() is { Length: > 0 } ws ? ws : null;
    }

    // ---------------------------------------------------------------- Crash Logger's folder

    /// <summary>Lean Crash Helper NG's pages (with the hooks of its last crash), and Crash Logger's and Trainwreck's logs as
    /// merge partners.</summary>
    private static List<DiagReport> ReadCrashFolder(string dir)
    {
        var list = new List<DiagReport>();
        foreach (var f in Directory.EnumerateFiles(dir, "crash-*"))
        {
            if (CrashName.Match(Path.GetFileName(f)) is not { Success: true } m) continue;
            var at = DateTime.ParseExact(m.Groups["t"].Value, "yyyy-MM-dd-HH-mm-ss", CultureInfo.InvariantCulture);
            if (m.Groups["ext"].Value.Equals("log", StringComparison.OrdinalIgnoreCase))
                list.Add(new DiagReport(CrashLogger, "crash", at, f, null, [], null, null, null));
            else if (LeanCrashHelper.Explain(f) is { } e)
                list.Add(new DiagReport(LeanCrashHelper.Tool, "crash", at, f, LeanCrashHelper.Line(e), e.PointsTo, null, null, null));
        }
        foreach (var f in CrashLogs.Files(dir))
            if (!Path.GetFileName(f).StartsWith("crash-", StringComparison.OrdinalIgnoreCase) && CrashLogs.NameTime(f) is { } tw)
                list.Add(new DiagReport(Trainwreck, "crash", tw, f, null, [], null, null, null));
        var hooksFile = Path.Combine(dir, LeanCrashHelper.HooksFile);
        if (File.Exists(hooksFile) && LeanCrashHelper.ReadHooks(hooksFile) is { At: { } hat, Hooks.Count: > 0 } h)
        {
            var onPath = h.Hooks.Select(x => $"{x.Dll} (hooks SkyrimSE.exe+{x.Rva:X} on the crash path)").Distinct().ToList();
            var i = list.FindIndex(r => r.Tool == LeanCrashHelper.Tool && Math.Abs((r.At - hat).TotalSeconds) <= 2);
            if (i >= 0) list[i] = list[i] with { Suspects = list[i].Suspects.Concat(onPath).ToList() };
            else list.Add(new DiagReport(LeanCrashHelper.Tool, "crash", hat, hooksFile,
                $"exception {h.Exception ?? "?"}; {h.Hooks.Count} hook(s) on the game functions of the crash's call stack", onPath, null, null, null));
        }
        return list;
    }

    // ---------------------------------------------------------------- helpers

    private static DateTime Ts(string s) => DateTime.ParseExact(s, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Cut(string s, int n) => s.Length > n ? s[..n] + "..." : s;

    private static string? Str(JsonElement e, string n) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static bool Bool(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>The reports as markdown lines, newest first; a bucket / signature seen more than once is counted; the
    /// other recorders that saw the same event are named.</summary>
    public static string Render(IReadOnlyList<DiagReport> reports, int max = 40)
    {
        var sb = new StringBuilder();
        var repeats = reports.Where(r => r.Bucket != null).GroupBy(r => r.Bucket!).Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.Count());
        foreach (var r in reports.Take(max))
            sb.AppendLine($"- {r.At:yyyy-MM-dd HH:mm:ss} {r.Tool} {r.Kind}{(r.Where != null ? $" at {r.Where}" : "")}: {r.Verdict ?? "(no verdict)"}" +
                          (r.Suspects.Count > 0 ? $" - suspects: {string.Join(", ", r.Suspects.Take(6))}" : "") +
                          (r.Bucket != null && repeats.TryGetValue(r.Bucket, out var n) ? $" - seen {n}x" : "") + $" ({Label(r)})" +
                          (r.Also is { Count: > 0 } also ? $" - also: {string.Join("; ", also)}" : ""));
        if (reports.Count > max) sb.AppendLine($"- ... {reports.Count - max} older");
        return sb.ToString();
    }
}
