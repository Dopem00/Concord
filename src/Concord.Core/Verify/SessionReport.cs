using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>A game session: Id "yyyy-MM-dd_HH-mm" of its launch, Start / End (launch .. its last record), WindowEnd (End +
/// 10 min, before the next launch: what is matched to it), BlackBox and Papyrus its log files (or null), EndedNote what the
/// next launch's BlackBox said about how it ended.</summary>
public sealed class GameSession
{
    public string Id { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public DateTime WindowEnd { get; set; }
    public string? BlackBox { get; set; }
    public string? Papyrus { get; set; }
    public string? EndedNote { get; set; }
    [JsonIgnore] public string? PrevVerdictFile { get; set; }
    [JsonIgnore] public string? PrevVerdict { get; set; }
}

/// <summary>The rules of rules\session.json (or the workspace's answers\session.json).</summary>
public sealed class SessionRules
{
    public sealed class Family
    {
        public string Code { get; set; } = "";
        public string Label { get; set; } = "";
        public string Pattern { get; set; } = "";
    }
    public sealed class DllLog
    {
        public string Name { get; set; } = "";
        public List<string> Bases { get; set; } = [];
    }
    public sealed class Timing
    {
        public string Name { get; set; } = "";
        public string? Contains { get; set; }
        public string Pattern { get; set; } = "";
        public string Kind { get; set; } = "value";
        public string? Key { get; set; }
        public double Scale { get; set; } = 1;
        public string Unit { get; set; } = "s";
        public double? AlertOver { get; set; }
        public string? Alert { get; set; }
        public bool Diff { get; set; }
        public bool Stop { get; set; } = true;
        public string? KeyNormalize { get; set; }
        [JsonIgnore] public Regex? Rx { get; set; }
    }
    public List<Family> CrashFamilies { get; set; } = [];
    public List<Family> HangFamilies { get; set; } = [];
    public Dictionary<string, string> KnownExceptions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<DllLog> DllLogs { get; set; } = [];
    public string? LongStringFixLog { get; set; }
    public List<Timing> Timings { get; set; } = [];
    /// <summary>Log lines to show FIRST in a session report (a fix's own lines, a DLL's version line, a feature's decision
    /// lines): label, pattern, and which logs (a file-name pattern; default every .log of the SKSE folder and the Papyrus
    /// log). A private pack adds its own.</summary>
    public List<WatchLine> Watch { get; set; } = [];

    public sealed class WatchLine
    {
        public string Label { get; set; } = "";
        public string Pattern { get; set; } = "";
        public string? Log { get; set; }
        public int Keep { get; set; } = 3;
        [JsonIgnore] public Regex? Rx { get; set; }
        [JsonIgnore] public Regex? LogRx { get; set; }
    }

    public static SessionRules Load(string? workspaceAnswers)
    {
        var own = workspaceAnswers != null ? Path.Combine(workspaceAnswers, "session.json") : null;
        var file = own != null && File.Exists(own) ? own : Path.Combine(Map.Rules.Dir(), "session.json");
        // private rules packs (own DLL logs, own timing lines) lay their session.json over the shipped one
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file)) as System.Text.Json.Nodes.JsonObject ?? [];
        var r = System.Text.Json.JsonSerializer.Deserialize<SessionRules>(PrivatePack.Overlay("session.json", node), Json.Options) ?? new SessionRules();
        foreach (var t in r.Timings)
        {
            try { t.Rx = new Regex(t.Pattern, RegexOptions.Compiled); }
            catch (ArgumentException e) { throw new InvalidDataException($"{file}: timing '{t.Name}' has a bad pattern ({e.Message})"); }
        }
        foreach (var w in r.Watch)
        {
            try
            {
                w.Rx = new Regex(w.Pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase);
                w.LogRx = w.Log != null ? new Regex(w.Log, RegexOptions.IgnoreCase) : null;
            }
            catch (ArgumentException e) { throw new InvalidDataException($"session.json: watch line '{w.Label}' has a bad pattern ({e.Message})"); }
        }
        return r;
    }
}

/// <summary>Count, average, max and sum of one measured number.</summary>
public sealed class Stat
{
    public int N { get; set; }
    public double Avg { get; set; }
    public double Max { get; set; }
    public double Sum { get; set; }
    public void Add(double v)
    {
        Max = N == 0 ? v : Math.Max(Max, v);
        Sum += v;
        N++;
        Avg = Sum / N;
    }
    public string Text(string unit = "s") => N == 0 ? "-" : $"n {N}, avg {Avg:0.##}{(unit.Length > 0 ? " " + unit : "")}, max {Max:0.##}{(unit.Length > 0 ? " " + unit : "")}";
}

public sealed class SessionGroup
{
    public string Msg { get; set; } = "";
    public string Top { get; set; } = "";
    public string? Own { get; set; }
    public int Count { get; set; }
    public string First { get; set; } = "";
    public string Last { get; set; } = "";
    public List<string> Chain { get; set; } = [];
    public bool Load { get; set; }
}

public sealed class PapyrusSession
{
    public string File { get; set; } = "";
    public DateTime? First { get; set; }
    public DateTime? Last { get; set; }
    public int Lines { get; set; }
    public int Events { get; set; }
    public List<SessionGroup> Groups { get; set; } = [];
    public Dictionary<string, int> Vm { get; set; } = new();
    public int LoadEvents { get; set; }
    public int LoadGroups { get; set; }
    /// <summary>The list's own functions resumed from the save with older code ("differs from the in-game resource files").</summary>
    public List<string> StaleFrames { get; set; } = [];
    /// <summary>Timing rule name -> key ("" = none) -> stat.</summary>
    public Dictionary<string, Dictionary<string, Stat>> Timings { get; set; } = new();
}

public sealed class BlackBoxSession
{
    public string File { get; set; } = "";
    public List<string> SavesLoaded { get; set; } = [];
    public int Saves { get; set; }
    public Stat LoadScreens { get; set; } = new();
    public double? StartupSeconds { get; set; }
    public int Cells { get; set; }
    public int? Modules { get; set; }
    public Dictionary<string, int> Exceptions { get; set; } = new();
    public Dictionary<string, int> Warnings { get; set; } = new();
    public List<string> Hangs { get; set; } = [];
    public List<string> Stalls { get; set; } = [];
    public bool Quit { get; set; }
}

public sealed class SessionCrash
{
    public string Time { get; set; } = "";
    public string File { get; set; } = "";
    public string Signature { get; set; } = "";
    public string Instruction { get; set; } = "";
    public string Family { get; set; } = "NEW";
    public string FamilyLabel { get; set; } = "";
    /// <summary>The stored crash verdict of this signature (concord crashes verdict): harmless | understood | fixed | open.</summary>
    public string? Verdict { get; set; }
    public bool Reopened { get; set; }
    public List<string> StackModules { get; set; } = [];
    public string Note { get; set; } = "";
    /// <summary>The KNOWN FIX lines of the fix mods made for this crash (rules\knownfixes.json).</summary>
    public List<string> KnownFixes { get; set; } = [];
    /// <summary>Lean Crash Helper NG's explanation (its crash-&lt;time&gt;.html beside the log), one line; null = none.</summary>
    public string? Explained { get; set; }
}

public sealed class SessionHang
{
    public string Time { get; set; } = "";
    public string File { get; set; } = "";
    public int? StoppedSeconds { get; set; }
    public string Where { get; set; } = "";
    public string Signature { get; set; } = "";
    public string Verdict { get; set; } = "";
    public List<string> ModsOnMainChain { get; set; } = [];
    public string Family { get; set; } = "NEW";
}

public sealed class SessionDll
{
    public string Name { get; set; } = "";
    public string? File { get; set; }
    public string State { get; set; } = "";
    public string Head { get; set; } = "";
    public int Warnings { get; set; }
    public int Errors { get; set; }
    public List<string> Lines { get; set; } = [];
}

public sealed class SessionDiff
{
    public string Previous { get; set; } = "";
    public double? EventsPerHourNow { get; set; }
    public double? EventsPerHourBefore { get; set; }
    public int NewGroups { get; set; }
    public int GoneGroups { get; set; }
    public List<string> NewTop { get; set; } = [];
    public List<string> GoneTop { get; set; } = [];
    public List<string> RateChanges { get; set; } = [];
    public List<string> Timing { get; set; } = [];
    public List<string> CrashFamiliesNow { get; set; } = [];
    public List<string> CrashFamiliesBefore { get; set; } = [];
    public int HangsNow { get; set; }
    public int HangsBefore { get; set; }
    public List<string> DllStateChanges { get; set; } = [];
    /// <summary>Ledger entries between the two sessions (concord ledger): what changed in between.</summary>
    public List<string> Changes { get; set; } = [];
}

public sealed class SessionSummary
{
    /// <summary>The watch lines found in this session's logs ("label: line [file]"), shown first.</summary>
    public List<string> Watched { get; set; } = [];
    public string Session { get; set; } = "";
    public DateTime Launch { get; set; }
    public DateTime LastRecord { get; set; }
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public string Ended { get; set; } = "";
    public string? PapyrusFile { get; set; }
    public string? BlackBoxFile { get; set; }
    public PapyrusSession? Papyrus { get; set; }
    public BlackBoxSession? BlackBox { get; set; }
    public List<SessionCrash> Crashes { get; set; } = [];
    public List<SessionHang> Hangs { get; set; } = [];
    public List<SessionDll> Dlls { get; set; } = [];
    public List<string> DllFailures { get; set; } = [];
    public Dictionary<string, int> LongStringFix { get; set; } = new();
    public Dictionary<string, int> SkyrimNetLevels { get; set; } = new();
    public List<string> SkyrimNetTop { get; set; } = [];
    public List<string> SkyrimNetErrors { get; set; } = [];
    public List<string> SkyrimNetFiles { get; set; } = [];
    public SessionDiff? Diff { get; set; }
    public List<string> Notes { get; set; } = [];
}

/// <summary>The session report (concord session; ported from a sessionlog.py of the author's): one page per play session from
/// BlackBox (sessions, hangs, stalls, first-chance exceptions), the Papyrus log (errors grouped by message + top frame,
/// load-time noise apart, the timing lines of rules\session.json), Crash Logger logs (each with its family and stored
/// verdict), the DLL logs rules\session.json names, every other SKSE log with failure lines, and SkyrimNet's log - with a
/// diff against the previous session. Only counts, timings and technical lines: speech, memories and other in-game text are
/// never echoed (narrative logs are skipped, quoted text is cut).</summary>
public static partial class SessionReport
{
    // ---------------------------------------------------------------- shared patterns
    [GeneratedRegex(@"^\[(\d\d)/(\d\d)/(\d{4}) - (\d\d):(\d\d):(\d\d)([AP]M)\] (.*)$")]
    private static partial Regex PLine();
    [GeneratedRegex(@"^\s*(?:\[.*?\]|<unknown self>)\.([\w:]+)\.(\w+)\(\) - ""([^""]*)"" Line (\?|\d+)")]
    private static partial Regex Frame();
    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\.\d+ \[([A-Z]+)\] (.*)$")]
    private static partial Regex BbLine();
    [GeneratedRegex(@"type table in save|referenced by the save game|differs from the in-game resource files|Unable to bind script|cannot be bound to|Cannot open store|Failed to read suspended stack|Replacing native function|Property .* on script .* cannot be initialized|Variable .* on script .* loaded from save not found|was not loaded because", RegexOptions.IgnoreCase)]
    private static partial Regex LoadNoise();
    [GeneratedRegex(@"\bnot applied\b|\bfailed\b|\bfailure\b|\[(?:E|error|critical)\]|\berror:", RegexOptions.IgnoreCase)]
    private static partial Regex GenericBad();
    [GeneratedRegex(@"\bnot applied\b|\bapplied\b|Fix installed|\binstalled\b|\bloaded\b|\bloading\b|\bready\b|\bfailed\b|\berror\b|\[(?:W|E|warning|error|critical)\]|not loaded|skipped|null cell|long string|so far:|hooked", RegexOptions.IgnoreCase)]
    private static partial Regex DllKeep();
    [GeneratedRegex(@"^\s*\+[0-9A-F]{3}:|code dump|Registering callback|environment: \d+ SKSE plugins|environment: \d+ active plugin|write capabilities|successfully added", RegexOptions.IgnoreCase)]
    private static partial Regex DllDrop();
    [GeneratedRegex(@"EventHistory|Gossip|History|Narration|Diary|Memor|Dialogue|Speech|Transcript", RegexOptions.IgnoreCase)]
    private static partial Regex TextLog();
    [GeneratedRegex(@"^\[(\d\d):(\d\d):(\d\d)[.:]\d+\]")]
    private static partial Regex TimeOnly();
    [GeneratedRegex(@"^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)")]
    private static partial Regex FullTs();
    [GeneratedRegex(@"^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\.\d+\] \[\s*\d+\s*\] \[(warning|error|critical)\] \[([^\]]+)\] ?(.*)")]
    private static partial Regex SnLine();
    [GeneratedRegex(@"^\[[^\]]*\]\s*(\[[^\]]*\]\s*)*")]
    private static partial Regex Stamps();

    private static readonly string[] Rotations = ["{0}.log", "{0}.1.log", "{0}.2.log", "{0}.3.log", "{0}.log.1", "{0}.log.2", "{0}.previous.log",
        "{0}-previous.log", "{0}.prev.log", "{0}_prev.log", "{0}.log0"];

    private static DateTime PTime(Match m)
    {
        int Num(int g) => int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);
        var h = Num(4) % 12 + (m.Groups[7].Value == "PM" ? 12 : 0);
        return new DateTime(Num(3), Num(1), Num(2), h, Num(5), Num(6));
    }

    private static DateTime Ts(string s) => DateTime.ParseExact(s, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>A Papyrus message with its numbers made general (ids, indexes, temps, stack / frame numbers).</summary>
    public static string NormMsg(string msg)
    {
        msg = Regex.Replace(msg, @"\b[0-9A-Fa-f]{8}\b", "X");
        msg = Regex.Replace(msg, @"\(0-\d+\)", "(0-N)");
        msg = Regex.Replace(msg, @"index -?\d+", "index N");
        msg = Regex.Replace(msg, @"::temp\d+", "::tempN");
        msg = Regex.Replace(msg, @"stack \d+", "stack N");
        msg = Regex.Replace(msg, @"frame \d+", "frame N");
        msg = Regex.Replace(msg, @"\b\d{3,}\b", "N");
        return msg.Trim();
    }

    /// <summary>"world 6 s; soil 0 s; holders (8: wake) 13 s;" -> world 6, soil 0, holders (8: wake) 13.</summary>
    public static List<(string Key, double Value)> Parts(string text)
    {
        var list = new List<(string, double)>();
        foreach (var raw in text.Split(';'))
        {
            var m = Regex.Match(raw.Trim(), @"^(.+?)\s+(\d+(?:\.\d+)?)\s*s$");
            if (m.Success) list.Add((m.Groups[1].Value.Trim(), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
        }
        return list;
    }

    // ---------------------------------------------------------------- sessions
    /// <summary>Every session the logs still cover: BlackBox Session_*.log (launch .. last record) joined with the
    /// Papyrus logs by their own time stamps; a Papyrus log no BlackBox session covers makes a session of its own.</summary>
    public static List<GameSession> Sessions(string myGames)
    {
        var skse = Path.Combine(myGames, "SKSE");
        var bbDir = Path.Combine(skse, "BlackBox");
        var list = new List<GameSession>();
        if (Directory.Exists(bbDir))
            foreach (var f in Directory.GetFiles(bbDir, "Session_*.log").Order(StringComparer.OrdinalIgnoreCase))
            {
                var m = Regex.Match(Path.GetFileName(f), @"^Session_(\d{4}-\d\d-\d\d)_(\d\d)-(\d\d)-(\d\d)\.log$");
                if (!m.Success) continue;
                var start = Ts($"{m.Groups[1].Value} {m.Groups[2].Value}:{m.Groups[3].Value}:{m.Groups[4].Value}");
                var last = start;
                string? prevFile = null, prevVerdict = null;
                foreach (var line in ReadLinesShared(f))
                {
                    var lm = BbLine().Match(line);
                    if (lm.Success) last = Ts(lm.Groups[1].Value);
                    if (prevFile == null && Regex.Match(line, @"\[INFO\] previous session (Session_\S+\.log) (.*)$") is { Success: true } pm)
                        (prevFile, prevVerdict) = (pm.Groups[1].Value, pm.Groups[2].Value.Trim());
                }
                list.Add(new GameSession { Id = start.ToString("yyyy-MM-dd_HH-mm"), Start = start, End = last, BlackBox = f, PrevVerdictFile = prevFile, PrevVerdict = prevVerdict });
            }
        var byName = list.ToDictionary(s => Path.GetFileName(s.BlackBox!), StringComparer.OrdinalIgnoreCase);
        foreach (var s in list)
            if (s.PrevVerdictFile != null && byName.TryGetValue(s.PrevVerdictFile, out var before))
                before.EndedNote = "BlackBox at the next launch: " + s.PrevVerdict;
        var scriptDir = Path.Combine(myGames, "Logs", "Script");
        if (Directory.Exists(scriptDir))
            foreach (var (path, first, last) in Directory.GetFiles(scriptDir, "Papyrus.*.log").Select(PapyrusSpan).Where(x => x.First != null)
                         .OrderBy(x => x.First))
            {
                var hit = list.LastOrDefault(s => s.Start.AddMinutes(-2) <= first && first <= s.End.AddMinutes(2));
                if (hit == null)
                {
                    hit = new GameSession { Id = first!.Value.ToString("yyyy-MM-dd_HH-mm"), Start = first.Value, End = last ?? first.Value };
                    list.Add(hit);
                }
                hit.Papyrus = path;
                if (last > hit.End) hit.End = last.Value;
            }
        list = list.OrderBy(s => s.Start).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var next = i + 1 < list.Count ? list[i + 1].Start : DateTime.Now.AddDays(1);
            var w = list[i].End.AddMinutes(10);
            list[i].WindowEnd = w < next.AddSeconds(-5) ? w : next.AddSeconds(-5);
        }
        return list;
    }

    private static IEnumerable<string> ReadLinesShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8, true);
        while (sr.ReadLine() is { } line) yield return line;
    }

    private static (string Path, DateTime? First, DateTime? Last) PapyrusSpan(string path)
    {
        DateTime? first = null, last = null;
        try
        {
            foreach (var l in ReadLinesShared(path))
                if (PLine().Match(l) is { Success: true } m) { first = PTime(m); break; }
            if (first == null) return (path, null, null);
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(Math.Max(0, fs.Length - 65536), SeekOrigin.Begin);
            var tail = new StreamReader(fs, Encoding.UTF8).ReadToEnd().Split('\n');
            for (var i = tail.Length - 1; i >= 0 && last == null; i--)
                if (PLine().Match(tail[i].TrimEnd('\r')) is { Success: true } m) last = PTime(m);
        }
        catch (IOException) { }
        return (path, first, last ?? first);
    }

    /// <summary>A session by "1" (newest) / "2" (the one before) / an id like 2026-12-18_09-58, or the one running at a time.</summary>
    public static GameSession? Pick(List<GameSession> sessions, string? which, DateTime? at = null)
    {
        if (sessions.Count == 0) return null;
        if (which == null)
            return at != null ? sessions.LastOrDefault(s => s.Start <= at.Value.AddMinutes(2)) ?? sessions[0] : sessions[^1];
        if (int.TryParse(which, out var n)) return n >= 1 && n <= sessions.Count ? sessions[^n] : null;
        return sessions.FirstOrDefault(s => s.Id == which) ?? sessions.FirstOrDefault(s => s.Id.StartsWith(which, StringComparison.Ordinal));
    }

    /// <summary>A time as "HH:mm[:ss]" (on the day of reference), "yyyy-MM-dd HH:mm[:ss]" or "yyyy-MM-dd_HH-mm";
    /// "today" and "yesterday" are the start of that day.</summary>
    public static DateTime? When(string text, DateTime reference)
    {
        text = text.Trim();
        if (text.Equals("today", StringComparison.OrdinalIgnoreCase)) return reference.Date;
        if (text.Equals("yesterday", StringComparison.OrdinalIgnoreCase)) return reference.Date.AddDays(-1);
        foreach (var f in new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd_HH-mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd" })
            if (DateTime.TryParseExact(text, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return t;
        foreach (var f in new[] { "HH:mm:ss", "HH:mm" })
            if (DateTime.TryParseExact(text, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return reference.Date + t.TimeOfDay;
        return null;
    }

    // ---------------------------------------------------------------- Papyrus
    public static PapyrusSession ParsePapyrus(string path, DateTime? t0, DateTime? t1, SessionRules rules, string? ownPrefix = null)
    {
        var p = new PapyrusSession { File = Path.GetFileName(path) };
        var groups = new Dictionary<string, SessionGroup>(StringComparer.Ordinal);
        string? curT = null, curMsg = null;
        List<string>? curFrames = null;
        var inStack = false;

        void Flush()
        {
            if (curMsg == null) return;
            var frames = curFrames!;
            var top = frames.FirstOrDefault() ?? "";
            var scriptTop = frames.FirstOrDefault(f => !f.EndsWith("native", StringComparison.Ordinal)) ?? top;
            // the user's own scripts (a private rules pack's own_prefix): the first such frame of each group
            var own = string.IsNullOrEmpty(ownPrefix) ? null : frames.FirstOrDefault(f => f.StartsWith(ownPrefix, StringComparison.OrdinalIgnoreCase));
            if (own == null && !string.IsNullOrEmpty(ownPrefix) && curMsg.Contains(ownPrefix, StringComparison.OrdinalIgnoreCase) &&
                Regex.Match(curMsg, $@"\b({Regex.Escape(ownPrefix)}\w*)", RegexOptions.IgnoreCase) is { Success: true } om) own = om.Groups[1].Value;
            var msg = NormMsg(curMsg);
            var key = msg + " || " + scriptTop;
            if (!groups.TryGetValue(key, out var g))
                groups[key] = g = new SessionGroup { Msg = Extract.Secrets.Hide(msg), Top = scriptTop, Own = own, First = curT!, Last = curT!, Chain = frames.Take(6).ToList(), Load = LoadNoise().IsMatch(curMsg) };
            g.Count++;
            g.Last = curT!;
            curMsg = null;
        }

        void Vm(string k) => p.Vm[k] = p.Vm.GetValueOrDefault(k) + 1;

        foreach (var raw in ReadLinesShared(path))
        {
            var m = PLine().Match(raw);
            if (!m.Success)
            {
                if (curMsg == null) continue;
                if (raw.Trim() == "stack:") inStack = true;
                else if (inStack && raw.StartsWith('\t'))
                {
                    var fm = Frame().Match(raw);
                    curFrames!.Add(!fm.Success ? (raw.Trim().Length > 100 ? raw.Trim()[..100] : raw.Trim())
                        : fm.Groups[3].Value == "<native>" ? $"{fm.Groups[1].Value}.{fm.Groups[2].Value}() native"
                        : $"{fm.Groups[1].Value}.{fm.Groups[2].Value}() L{fm.Groups[4].Value}");
                }
                continue;
            }
            var t = PTime(m);
            var body = m.Groups[8].Value;
            Flush();
            if (t0 != null && t < t0 || t1 != null && t > t1) continue;
            p.Lines++;
            p.First ??= t;
            p.Last = t;
            var low = body.ToLowerInvariant();
            if (body.StartsWith("Papyrus log opened", StringComparison.Ordinal)) Vm("log opened");
            else if (body.StartsWith("Log closed", StringComparison.Ordinal)) Vm("log closed");
            else if (body.StartsWith("VM is freezing", StringComparison.Ordinal)) Vm("VM freezing (load/save)");
            else if (body.StartsWith("Loading game", StringComparison.Ordinal)) Vm("loading game");
            else if (body.StartsWith("Saving game", StringComparison.Ordinal)) Vm("saving game");
            else if (low.Contains("dumping stack") || low.Contains("suspended stack") || low.Contains("stack overflow"))
                Vm("stack dump / suspended stack: " + Cut(NormMsg(body), 80));
            else if (body.StartsWith("Cannot open store for class", StringComparison.Ordinal)) Vm("cannot open store (missing script)");
            if (low.StartsWith("error:") || low.StartsWith("warning:"))
            {
                (curT, curMsg, curFrames, inStack) = (t.ToString("HH:mm:ss"), body, [], false);
                continue;
            }
            Measure(body, rules, p.Timings);
        }
        Flush();
        var all = groups.Values.OrderByDescending(g => g.Count).ToList();
        p.Groups = all.Where(g => !g.Load).ToList();
        var load = all.Where(g => g.Load).ToList();
        p.Events = p.Groups.Sum(g => g.Count);
        p.LoadEvents = load.Sum(g => g.Count);
        p.LoadGroups = load.Count;
        p.StaleFrames = load.Where(g => g.Msg.Contains("differs from the in-game") && (string.IsNullOrEmpty(ownPrefix) || g.Msg.Contains(ownPrefix, StringComparison.OrdinalIgnoreCase)))
            .Select(g => Regex.Replace(g.Msg, @"^.*Function (\S+) in stack frame.*$", "$1")).Distinct().Order(StringComparer.Ordinal).ToList();
        return p;
    }

    /// <summary>The timing rules on one Papyrus line (numbers only; no in-game text is kept: keys come from the rule).</summary>
    internal static void Measure(string body, SessionRules rules, Dictionary<string, Dictionary<string, Stat>> into)
    {
        foreach (var r in rules.Timings)
        {
            if (r.Contains != null && !body.Contains(r.Contains, StringComparison.Ordinal)) continue;
            var m = r.Rx!.Match(body);
            if (!m.Success) continue;
            var stats = into.TryGetValue(r.Name, out var d) ? d : into[r.Name] = new Dictionary<string, Stat>(StringComparer.Ordinal);
            string KeyOf(string? text)
            {
                var k = r.Key != null ? m.Result(r.Key) : text ?? (m.Groups["key"].Success ? m.Groups["key"].Value : "");
                return r.KeyNormalize != null ? Regex.Replace(k, r.KeyNormalize, "N") : k;
            }
            Stat S(string k) => stats.TryGetValue(k, out var s) ? s : stats[k] = new Stat();
            var value = m.Groups["value"].Success ? m.Groups["value"].Value : "";
            var prefix = m.Groups["key"].Success && r.Kind is "parts" or "pairs" ? m.Groups["key"].Value + " / " : "";
            switch (r.Kind)
            {
                case "count":
                    S(KeyOf(null)).Add(1);
                    break;
                case "parts":
                    foreach (var (k, v) in Parts(value)) S(prefix + KeyOf(k)).Add(v * r.Scale);
                    break;
                case "pairs":
                    foreach (Match pm in Regex.Matches(value, @"([\w.]+) (\d+)"))
                        S(prefix + KeyOf(pm.Groups[1].Value)).Add(double.Parse(pm.Groups[2].Value, CultureInfo.InvariantCulture) * r.Scale);
                    break;
                default:
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) S(KeyOf(null)).Add(x * r.Scale);
                    break;
            }
            if (r.Stop) break;
        }
    }

    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;

    // ---------------------------------------------------------------- BlackBox
    public static BlackBoxSession ParseBlackBox(string path, DateTime? t0, DateTime? t1)
    {
        var b = new BlackBoxSession { File = Path.GetFileName(path) };
        foreach (var line in ReadLinesShared(path))
        {
            var m = BbLine().Match(line);
            if (!m.Success) continue;
            var t = Ts(m.Groups[1].Value);
            string tag = m.Groups[2].Value, body = m.Groups[3].Value;
            // session facts: always, whatever the window says
            if (tag == "LOAD")
            {
                if (Regex.Match(body, @"^loading save (\S+)") is { Success: true } lm)
                    b.SavesLoaded.Add($"{t:HH:mm:ss} {lm.Groups[1].Value.Split('_')[0]}");
                if (Regex.Match(body, @"^startup loading screen and main menu: ([\d.]+) s") is { Success: true } sm)
                    b.StartupSeconds = double.Parse(sm.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            else if (tag == "INFO" && Regex.Match(body, @"^data loaded, (\d+) modules") is { Success: true } im) b.Modules = int.Parse(im.Groups[1].Value);
            else if (tag == "QUIT") b.Quit = true;
            if (t0 != null && t < t0 || t1 != null && t > t1) continue;
            switch (tag)
            {
                case "LOAD" when Regex.Match(body, @"^loading screen ([\d.]+) s") is { Success: true } ls:
                    b.LoadScreens.Add(double.Parse(ls.Groups[1].Value, CultureInfo.InvariantCulture));
                    break;
                case "SAVE": b.Saves++; break;
                case "CELL": b.Cells++; break;
                case "EXC" when Regex.Match(body, @"first-chance (\w+) \([^)]*\) at (\S+)") is { Success: true } em:
                    var k = em.Groups[2].Value + " " + em.Groups[1].Value;
                    b.Exceptions[k] = b.Exceptions.GetValueOrDefault(k) + 1;
                    break;
                case "WARN":
                    var w = Cut(Regex.Replace(body, @"\d+", "N"), 70);
                    b.Warnings[w] = b.Warnings.GetValueOrDefault(w) + 1;
                    break;
                case "HANG" when !body.Contains("inspecting threads"):
                    b.Hangs.Add($"{t:HH:mm:ss} {Cut(body, 300)}");
                    break;
                case "STALL" when Regex.Match(body, @"resumed after ([\d.]+) s") is { Success: true } st:
                    b.Stalls.Add($"{t:HH:mm:ss} main thread resumed after {st.Groups[1].Value} s");
                    break;
            }
        }
        return b;
    }

    public static List<SessionHang> Hangs(string bbDir, DateTime? t0, DateTime? t1, SessionRules rules)
    {
        var list = new List<SessionHang>();
        if (!Directory.Exists(bbDir)) return list;
        foreach (var f in Directory.GetFiles(bbDir, "Hang_*.txt").Order(StringComparer.OrdinalIgnoreCase))
        {
            var m = Regex.Match(Path.GetFileName(f), @"^Hang_(\d{4}-\d\d-\d\d)_(\d\d)-(\d\d)-(\d\d)\.txt$");
            if (!m.Success) continue;
            var t = Ts($"{m.Groups[1].Value} {m.Groups[2].Value}:{m.Groups[3].Value}:{m.Groups[4].Value}");
            if (t0 != null && t < t0 || t1 != null && t > t1) continue;
            var txt = string.Join("\n", ReadLinesShared(f));
            var stopped = Regex.Match(txt, @"Main thread stopped for (\d+) s(.*)");
            int? secs = stopped.Success && long.TryParse(stopped.Groups[1].Value, out var s) && s <= 10_000_000 ? (int)s : null;  // BlackBox counter underflow: unknown
            var sig = Regex.Match(txt, @"^Signature: (.*)$", RegexOptions.Multiline);
            var ver = Regex.Match(txt, @"^VERDICT: (.*)$", RegexOptions.Multiline);
            var chain = Regex.Match(txt, @"Call chain.*?\n((?:\s+\d+\s+.*\n){1,40})");
            var mods = new List<string>();
            if (chain.Success)
                foreach (var cl in chain.Groups[1].Value.Split('\n'))
                    if (Regex.Match(cl, @"(\S+\.dll)\+0x[0-9a-f]+\s+<-- mod") is { Success: true } mm && !mods.Contains(mm.Groups[1].Value)) mods.Add(mm.Groups[1].Value);
            var verdict = ver.Success ? ver.Groups[1].Value : "";
            list.Add(new SessionHang
            {
                Time = t.ToString("yyyy-MM-dd HH:mm:ss"), File = Path.GetFileName(f), StoppedSeconds = secs,
                Where = stopped.Success ? stopped.Groups[2].Value.Trim() : "", Signature = sig.Success ? sig.Groups[1].Value.Trim() : "",
                Verdict = Cut(verdict, 260), ModsOnMainChain = mods.Take(6).ToList(),
                Family = rules.HangFamilies.FirstOrDefault(h => Regex.IsMatch(verdict, h.Pattern))?.Code ?? "NEW",
            });
        }
        return list;
    }

    // ---------------------------------------------------------------- Crash Logger, Trainwreck
    /// <summary>data: the profile's files, so a fix already in the list is said as installed (KnownFixRef.Say), as
    /// concord crashes does; null names each fix as one to install.</summary>
    public static List<SessionCrash> Crashes(string skse, DateTime? t0, DateTime? t1, SessionRules rules, IReadOnlyList<CrashVerdict>? verdicts,
        Vfs.VirtualData? data = null)
    {
        var list = new List<SessionCrash>();
        if (!Directory.Exists(skse)) return list;
        List<KnownFix>? known = null;
        // Crash Logger's crash-<time>.log in the SKSE folder and Trainwreck's <time>.log in its Crashlogs subfolder
        foreach (var f in CrashLogs.Files(skse))
        {
            if (CrashLogs.NameTime(f) is not { } t) continue;
            if (t0 != null && t < t0 || t1 != null && t > t1.Value.AddMinutes(3)) continue;
            var log = CrashLogs.Parse(f);
            var c = new SessionCrash { Time = t.ToString("yyyy-MM-dd HH:mm:ss"), File = Path.GetRelativePath(skse, f).Replace('\\', '/'), StackModules = log.Stack.Take(6).ToList(), Explained = log.Explained };
            if (log.Location.Length == 0)
            {
                var head = string.Join("\n", ReadLinesShared(f).Take(400));
                c.Family = "EMPTY";
                c.Note = head.Contains("CRASH LOGGER TIMEOUT") ? "Crash Logger timed out (empty log)" : $"no exception line ({new FileInfo(f).Length:N0} bytes)";
            }
            else
            {
                c.Signature = $"{log.Exception} at {log.Location}";
                c.Instruction = Cut(log.Instruction ?? "", 80);
                var probe = $"{log.Location} {log.AddressId} {string.Join(" ", log.Stack)}";
                // the probable stack's own text (TeleportDoorSearch and the like) counts too
                // (Crash Logger: "CALL STACK ([P]robable / [S]tack scan):", Trainwreck and older Crash Logger: "PROBABLE CALL STACK:")
                var stackText = string.Join("\n", ReadLinesShared(f).SkipWhile(l => !l.Contains("CALL STACK", StringComparison.Ordinal)).Take(14));
                var fam = rules.CrashFamilies.FirstOrDefault(x => Regex.IsMatch(probe + "\n" + stackText, x.Pattern));
                if (fam != null) (c.Family, c.FamilyLabel) = (fam.Code, fam.Label);
                known ??= KnownFixes.Load();
                c.KnownFixes = KnownFixes.ForCrash(known, log.Location, () => string.Join("\n", ReadLinesShared(f))).Select(x => data == null ? x.Line : KnownFixRef.Of(x, data, t).Say).ToList();
                var v = verdicts?.LastOrDefault(x => x.Signature.Equals(c.Signature, StringComparison.OrdinalIgnoreCase));
                if (v != null)
                {
                    c.Verdict = v.Verdict;
                    // a crash after its "fixed" verdict reopens it
                    c.Reopened = v.Verdict == "fixed" && DateTime.TryParse(v.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && t > at;
                }
            }
            list.Add(c);
        }
        return list;
    }

    // ---------------------------------------------------------------- DLL logs
    private static string? PickRotation(string skse, string b, DateTime w0, DateTime w1)
    {
        string? best = null;
        var bestTime = DateTime.MinValue;
        foreach (var pat in Rotations)
        {
            var p = Path.Combine(skse, string.Format(CultureInfo.InvariantCulture, pat, b));
            if (!File.Exists(p)) continue;
            var mt = File.GetLastWriteTime(p);
            if (mt >= w0.AddMinutes(-1) && mt <= w1 && mt > bestTime) (best, bestTime) = (p, mt);
        }
        return best;
    }

    private static bool InWindow(string line, DateTime day, DateTime? t0, DateTime? t1)
    {
        DateTime t;
        if (FullTs().Match(line) is { Success: true } f) t = Ts(f.Groups[1].Value);
        else if (TimeOnly().Match(line) is { Success: true } o)
            t = day.Date + new TimeSpan(int.Parse(o.Groups[1].Value), int.Parse(o.Groups[2].Value), int.Parse(o.Groups[3].Value));
        else return true;
        return !(t0 != null && t < t0 || t1 != null && t > t1);
    }

    public static (List<SessionDll> Dlls, List<string> Failures, Dictionary<string, int> LongString) DllLogs(string skse, DateTime w0, DateTime w1,
        DateTime? t0, DateTime? t1, SessionRules rules)
    {
        var list = new List<SessionDll>();
        var longString = new Dictionary<string, int>();
        foreach (var d in rules.DllLogs)
        {
            var path = d.Bases.Select(b => PickRotation(skse, b, w0, w1)).FirstOrDefault(p => p != null);
            if (path == null)
            {
                var exists = d.Bases.Any(b => File.Exists(Path.Combine(skse, b + ".log")));
                list.Add(new SessionDll { Name = d.Name, State = "no log for this session" + (exists ? " (overwritten by a later launch)" : " (not installed or never ran)") });
                continue;
            }
            var lines = ReadLinesShared(path).ToList();
            var r = new SessionDll { Name = d.Name, File = Path.GetFileName(path), Head = lines.Count > 0 ? Cut(Extract.Secrets.Hide(lines[0]), 160) : "" };
            var seen = new HashSet<string>();
            var lo = t0 ?? w0.AddMinutes(-1);
            var hi = t1 ?? w1;
            var all = new StringBuilder();
            foreach (var ln in lines)
            {
                if (InWindow(ln, w0, w0.AddMinutes(-1), w1)) all.AppendLine(ln.ToLowerInvariant());
                if (!InWindow(ln, w0, lo, hi)) continue;
                var low = ln.ToLowerInvariant();
                if (low.Contains("[w]") || low.Contains("[warning]") || low.Contains("warning:")) r.Warnings++;
                if (low.Contains("[e]") || low.Contains("[error]") || low.Contains("[critical]")) r.Errors++;
                var k = Stamps().Replace(ln, "");
                if (!DllKeep().IsMatch(k) || DllDrop().IsMatch(k)) continue;
                k = Cut(Regex.Replace(Extract.Secrets.Hide(k), "0x[0-9A-Fa-f]+", "0x.."), 170);
                if (seen.Add(k) && r.Lines.Count < 10) r.Lines.Add(k);
            }
            var txt = all.ToString();
            r.State = txt.Contains("not applied") ? "NOT APPLIED" : Regex.IsMatch(txt, @"\bapplied\b|fix installed|hooked|installed") ? "applied" : "loaded";
            if (d.Name == rules.LongStringFixLog)
            {
                var whole = string.Join("\n", lines);
                longString["long strings loaded"] = Regex.Matches(whole, "long string loaded").Count;
                longString["fixed (sum per load)"] = Regex.Matches(whole, @"fixed (\d+) long strings?").Sum(x => int.Parse(x.Groups[1].Value));
                longString["freed (sum)"] = Regex.Matches(whole, @"freed (\d+) long string").Sum(x => int.Parse(x.Groups[1].Value));
            }
            list.Add(r);
        }
        // every other SKSE log written in this session with a failure line
        var bad = new List<(string File, int N, string First)>();
        if (Directory.Exists(skse))
            foreach (var f in new DirectoryInfo(skse).GetFiles("*.log").Concat(new DirectoryInfo(skse).GetFiles("*.log.1")))
            {
                if (f.Name.StartsWith("crash-", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("SkyrimNet", StringComparison.OrdinalIgnoreCase) || TextLog().IsMatch(f.Name)) continue;
                if (f.LastWriteTime < w0.AddMinutes(-1) || f.LastWriteTime > w1 || f.Length > 30L * 1024 * 1024) continue;
                int n = 0;
                var first = "";
                foreach (var ln in ReadLinesShared(f.FullName))
                {
                    if (!GenericBad().IsMatch(ln)) continue;
                    n++;
                    if (first.Length == 0) first = Cut(Regex.Split(Extract.Secrets.Hide(Stamps().Replace(ln.Trim(), "")), "[\"'{]")[0].Trim(), 120);
                }
                if (n > 0) bad.Add((f.Name, n, first));
            }
        return (list, bad.OrderByDescending(x => x.N).Select(x => $"{x.File} x{x.N} ({Cut(x.First, 70)})").ToList(), longString);
    }

    // ---------------------------------------------------------------- SkyrimNet
    public static (List<string> Files, Dictionary<string, int> Levels, List<string> Top, List<string> Errors) SkyrimNet(string skse, DateTime w0, DateTime w1, DateTime lo, DateTime hi)
    {
        var files = new List<string>();
        if (Directory.Exists(skse))
            foreach (var p in Directory.GetFiles(skse, "SkyrimNet*.log"))
            {
                if (!Regex.IsMatch(Path.GetFileName(p), @"^SkyrimNet(\.\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d)?\.log$")) continue;
                var head = ReadLinesShared(p).FirstOrDefault() ?? "";
                if (FullTs().Match(head) is not { Success: true } m) continue;
                if (Ts(m.Groups[1].Value) <= w1 && File.GetLastWriteTime(p) >= w0.AddMinutes(-1)) files.Add(p);
            }
        var levels = new Dictionary<string, int>();
        var byLoc = new Dictionary<string, int>();
        var shapes = new Dictionary<string, int>();
        foreach (var p in files.Order())
            foreach (var raw in ReadLinesShared(p))
            {
                if (!raw.Contains("] [warning] [") && !raw.Contains("] [error] [") && !raw.Contains("] [critical] [")) continue;
                var m = SnLine().Match(raw);
                if (!m.Success) continue;
                var t = Ts(m.Groups[1].Value);
                if (t < lo || t > hi) continue;
                string level = m.Groups[2].Value, loc = m.Groups[3].Value;
                levels[level] = levels.GetValueOrDefault(level) + 1;
                byLoc[level + " " + loc] = byLoc.GetValueOrDefault(level + " " + loc) + 1;
                if (level == "warning") continue;
                // first words only, quoted / braced text cut: no prompt or speech text is kept
                var msg = Regex.Split(m.Groups[4].Value, @"[""'{\[]")[0];
                msg = string.Join(" ", msg.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(9));
                var shape = loc + ": " + Regex.Replace(msg, @"\d+(?:\.\d+)?", "N");
                shapes[shape] = shapes.GetValueOrDefault(shape) + 1;
            }
        return (files.Select(f => Path.GetFileName(f)).ToList(), levels,
            byLoc.OrderByDescending(x => x.Value).Take(12).Select(x => $"{x.Key} x{x.Value}").ToList(),
            shapes.OrderByDescending(x => x.Value).Take(10).Select(x => $"{x.Key} x{x.Value}").ToList());
    }

    // ---------------------------------------------------------------- one session
    public static SessionSummary Summarize(string myGames, GameSession s, DateTime? t0, DateTime? t1, SessionRules rules,
        IReadOnlyList<CrashVerdict>? verdicts, bool skyrimNet, string? ownPrefix = null, Vfs.VirtualData? data = null)
    {
        var skse = Path.Combine(myGames, "SKSE");
        var (w0, w1) = (s.Start, s.WindowEnd);
        var lo = t0 != null && t0 > w0 ? t0.Value : w0;
        var hi = t1 != null && t1 < w1 ? t1.Value : w1;
        var r = new SessionSummary
        {
            Session = s.Id, Launch = w0, LastRecord = s.End, From = lo, To = hi,
            PapyrusFile = s.Papyrus != null ? Path.GetFileName(s.Papyrus) : null, BlackBoxFile = s.BlackBox != null ? Path.GetFileName(s.BlackBox) : null,
        };
        if (s.Papyrus != null) r.Papyrus = ParsePapyrus(s.Papyrus, t0, t1, rules, ownPrefix);
        if (s.BlackBox != null) r.BlackBox = ParseBlackBox(s.BlackBox, t0, t1);
        r.Crashes = Crashes(skse, lo, hi, rules, verdicts, data);
        r.Hangs = Hangs(Path.Combine(skse, "BlackBox"), lo, hi, rules);
        (r.Dlls, r.DllFailures, r.LongStringFix) = DllLogs(skse, w0, w1, t0, t1, rules);
        r.Watched = Watched(skse, s.Papyrus, w0, w1, rules);
        if (skyrimNet) (r.SkyrimNetFiles, r.SkyrimNetLevels, r.SkyrimNetTop, r.SkyrimNetErrors) = SkyrimNet(skse, w0, w1, lo, hi);
        r.Ended = r.Crashes.Count > 0 ? $"CRASH ({string.Join(", ", r.Crashes.Select(c => c.Family))})"
            : r.BlackBox?.Quit == true ? "quit from the game menu"
            : s.EndedNote ?? (s.BlackBox == null ? "no BlackBox session log" : "no end record yet (still running, or closed without a trace)");
        return r;
    }

    /// <summary>The newest lines of each watch pattern in the session's logs: the SKSE folder's .log files written during
    /// the session (read shared: the game may still hold them) and its Papyrus log.</summary>
    public static List<string> Watched(string skse, string? papyrus, DateTime w0, DateTime w1, SessionRules rules)
    {
        if (rules.Watch.Count == 0) return [];
        var files = Directory.Exists(skse)
            ? new DirectoryInfo(skse).GetFiles("*.log").Where(f => f.LastWriteTime >= w0.AddMinutes(-1) && f.LastWriteTime <= w1.AddMinutes(30) && f.Length < 64L << 20).Select(f => f.FullName).ToList()
            : [];
        if (papyrus != null && File.Exists(papyrus)) files.Add(papyrus);
        var found = new List<string>();
        foreach (var w in rules.Watch)
        {
            var hits = new List<string>();
            foreach (var f in files.Where(f => w.LogRx == null || w.LogRx.IsMatch(Path.GetFileName(f))))
            {
                List<string> lines;
                try { lines = HookMap.ReadShared(f); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                hits.AddRange(lines.Where(l => w.Rx!.IsMatch(l)).Select(l => Extract.Secrets.Hide(l)).Select(l => $"{w.Label}: {(l.Trim().Length > 200 ? l.Trim()[..200] + "..." : l.Trim())} [{Path.GetFileName(f)}]"));
            }
            found.AddRange(hits.TakeLast(Math.Max(1, w.Keep)));
        }
        return found;
    }

    // ---------------------------------------------------------------- diff
    public static SessionDiff Diff(SessionSummary cur, SessionSummary prev, SessionRules rules)
    {
        var d = new SessionDiff { Previous = prev.Session };
        if (cur.Papyrus != null && prev.Papyrus != null)
        {
            static double Hours(PapyrusSession p) => p.First != null && p.Last != null ? Math.Max((p.Last.Value - p.First.Value).TotalHours, 0.05) : 1.0;
            double hc = Hours(cur.Papyrus), hp = Hours(prev.Papyrus);
            // line numbers ignored: frames resumed from a save print L?
            static Dictionary<string, (int Count, SessionGroup G)> Keyed(PapyrusSession p) => p.Groups
                .GroupBy(g => g.Msg + " || " + Regex.Replace(g.Top, @" L(?:\d+|\?)$", ""))
                .ToDictionary(g => g.Key, g => (g.Sum(x => x.Count), g.First()));
            var ck = Keyed(cur.Papyrus);
            var pk = Keyed(prev.Papyrus);
            var newer = ck.Where(x => !pk.ContainsKey(x.Key)).OrderByDescending(x => x.Value.Count).ToList();
            var gone = pk.Where(x => !ck.ContainsKey(x.Key)).OrderByDescending(x => x.Value.Count).ToList();
            d.EventsPerHourNow = Math.Round(cur.Papyrus.Events / hc, 1);
            d.EventsPerHourBefore = Math.Round(prev.Papyrus.Events / hp, 1);
            d.NewGroups = newer.Count;
            d.GoneGroups = gone.Count;
            d.NewTop = newer.Take(8).Select(x => $"NEW x{x.Value.Count} {Cut(x.Value.G.Msg, 110)} || {x.Value.G.Top}").ToList();
            d.GoneTop = gone.Take(5).Select(x => $"gone (was x{x.Value.Count}) {Cut(x.Value.G.Msg, 100)} || {x.Value.G.Top}").ToList();
            d.RateChanges = ck.Where(x => pk.ContainsKey(x.Key))
                .Select(x => (x, rc: x.Value.Count / hc, rp: pk[x.Key].Count / hp))
                .Where(y => y.rc >= 2 * y.rp + 5 || y.rp >= 2 * y.rc + 5)
                .OrderByDescending(y => Math.Abs(y.rc - y.rp)).Take(8)
                .Select(y => $"rate {y.rc:0.#}/h (before {y.rp:0.#}/h) {Cut(y.x.Value.G.Msg, 90)} || {y.x.Value.G.Top}").ToList();
            foreach (var t in rules.Timings.Where(t => t.Diff).Select(t => t.Name).Distinct())
            {
                Stat Pool(PapyrusSession p)
                {
                    var s = new Stat();
                    if (p.Timings.TryGetValue(t, out var keys))
                        foreach (var k in keys.Values) { s.N += k.N; s.Sum += k.Sum; s.Max = Math.Max(s.Max, k.Max); }
                    s.Avg = s.N > 0 ? s.Sum / s.N : 0;
                    return s;
                }
                var (a, b) = (Pool(cur.Papyrus), Pool(prev.Papyrus));
                if (a.N + b.N > 0) d.Timing.Add($"{t}: avg {a.Avg:0.##} (n {a.N}), before {b.Avg:0.##} (n {b.N})");
            }
        }
        d.CrashFamiliesNow = cur.Crashes.Select(c => c.Family).ToList();
        d.CrashFamiliesBefore = prev.Crashes.Select(c => c.Family).ToList();
        d.HangsNow = cur.Hangs.Count;
        d.HangsBefore = prev.Hangs.Count;
        foreach (var v in cur.Dlls)
            if (prev.Dlls.FirstOrDefault(x => x.Name == v.Name) is { File: not null } pv && v.File != null && pv.State != v.State)
                d.DllStateChanges.Add($"{v.Name}: {pv.State} -> {v.State}");
        return d;
    }

    /// <summary>The session to diff against: the last earlier one with a Papyrus log that ran 15+ minutes (else any earlier
    /// one with a Papyrus log), or the named one.</summary>
    public static GameSession? Previous(List<GameSession> sessions, GameSession cur, string? named)
    {
        if (named != null) return Pick(sessions, named);
        var before = sessions.Where(x => x.Start < cur.Start && x.Papyrus != null).Reverse().ToList();
        return before.FirstOrDefault(x => (x.End - x.Start).TotalMinutes > 15) ?? before.FirstOrDefault();
    }

    // ---------------------------------------------------------------- text
    public static string Summary(SessionSummary r) =>
        $"session {r.Session}: {r.Launch:HH:mm}-{r.LastRecord:HH:mm}, ended: {r.Ended}; {r.Crashes.Count} crash(es), {r.Hangs.Count} hang(s); " +
        (r.Papyrus != null ? $"Papyrus {r.Papyrus.Events} error/warning events in {r.Papyrus.Groups.Count} groups; " : "no Papyrus log; ") +
        $"{r.Dlls.Count(d => d.State == "NOT APPLIED")} DLL(s) NOT APPLIED";

    private static string StatLine(Dictionary<string, Stat> keys, string unit, int top = 10)
    {
        if (keys.Count == 1 && keys.ContainsKey("")) return keys[""].Text(unit);
        return string.Join("; ", keys.OrderByDescending(k => k.Value.Max).ThenByDescending(k => k.Value.N).Take(top)
            .Select(k => unit == "count" ? $"{k.Key} x{k.Value.N}" : $"{k.Key} {k.Value.Avg:0.##}/{k.Value.Max:0.##}{(k.Value.N > 1 ? $" (n {k.Value.N})" : "")}"));
    }

    public static string Render(SessionSummary r, SessionRules rules, int top = 15, string? ownLabel = null)
    {
        var sb = new StringBuilder();
        void L(string s = "") => sb.AppendLine(s);
        L($"# Session {r.Session}");
        L();
        L($"- Launch {r.Launch:HH:mm:ss}, last record {r.LastRecord:HH:mm:ss}, window {r.From:yyyy-MM-dd HH:mm:ss} .. {r.To:HH:mm:ss}");
        L($"- Ended: {r.Ended}");
        L($"- Files: Papyrus {r.PapyrusFile ?? "-"}, BlackBox {r.BlackBoxFile ?? "-"}");
        foreach (var n in r.Notes) L($"- NOTE: {n}");
        // known fixes first: a crash a published fix mod is made for names that fix before anything else
        if (r.Crashes.Where(c => c.KnownFixes.Count > 0).ToList() is { Count: > 0 } withFix)
        {
            L();
            L("## Known fixes first");
            foreach (var c in withFix)
                foreach (var k in c.KnownFixes) L($"- crash {c.Time[11..]} ({c.Signature}): {k}");
        }
        if (r.Watched.Count > 0)
        {
            L();
            L("## Watch lines (session.json 'watch': shown first)");
            foreach (var w in r.Watched) L($"- {w}");
        }
        var bb = r.BlackBox;
        if (bb != null)
        {
            L($"- Startup to menu {(bb.StartupSeconds?.ToString("0.#", CultureInfo.InvariantCulture) ?? "-")} s, {bb.Modules ?? 0} module(s); saves loaded: " +
              $"{(bb.SavesLoaded.Count > 0 ? string.Join(", ", bb.SavesLoaded) : "-")}; saves made {bb.Saves}; load screens {bb.LoadScreens.Text()}; cells {bb.Cells}");
            if (bb.Warnings.Count > 0) L("- BlackBox warnings: " + string.Join("; ", bb.Warnings.Select(w => $"{w.Key} x{w.Value}")));
        }
        L();
        L("## Crashes and hangs");
        if (r.Crashes.Count == 0 && r.Hangs.Count == 0 && (bb == null || bb.Stalls.Count == 0)) L("- none");
        foreach (var c in r.Crashes)
        {
            L($"- CRASH {c.Time[11..]} [{c.Family}] {c.Signature} {c.Instruction}{(c.FamilyLabel.Length > 0 ? " - " + c.FamilyLabel : "")}" +
              $"{(c.Verdict != null ? $" - verdict: {c.Verdict}{(c.Reopened ? ", REOPENED (after its fix)" : "")}" : c.Family != "EMPTY" ? " - no verdict yet" : "")}" +
              $"{(c.Note.Length > 0 ? " - " + c.Note : "")}");
            if (c.StackModules.Count > 0) L("  stack modules: " + string.Join(", ", c.StackModules));
            if (c.Explained != null) L($"  Lean Crash Helper NG ({Path.ChangeExtension(c.File, ".html")}): {c.Explained}");
        }
        foreach (var h in r.Hangs)
        {
            L($"- HANG {h.Time[11..]} [{h.Family}] {(h.StoppedSeconds?.ToString() ?? "?")} s {h.Where}: {Cut(h.Verdict, 200)}");
            if (h.ModsOnMainChain.Count > 0) L($"  mods on the main chain: {string.Join(", ", h.ModsOnMainChain)} ({h.File})");
        }
        if (bb != null)
        {
            foreach (var st in bb.Stalls) L($"- stall {st}");
            if (bb.Exceptions.Count > 0)
                L("- first-chance exceptions: " + string.Join("; ", bb.Exceptions.OrderByDescending(x => x.Value).Select(x =>
                    $"{x.Key} x{x.Value}" + (rules.KnownExceptions.TryGetValue(x.Key.Split(' ')[0], out var known) ? $" (known: {known})" : " (NEW?)"))));
        }
        var p = r.Papyrus;
        L();
        L($"## Papyrus ({p?.File ?? "no log"})");
        if (p != null)
        {
            L($"- {p.Events} error/warning events in {p.Groups.Count} groups (load-time save/bind lines apart: {p.LoadEvents} in {p.LoadGroups} groups); VM: " +
              (p.Vm.Count > 0 ? string.Join(", ", p.Vm.Select(x => $"{x.Key} {x.Value}")) : "-"));
            if (p.StaleFrames.Count > 0)
                L($"- {ownLabel ?? "Script"} frames resumed from the save with older code (\"differs from the in-game resource files\"): {string.Join(", ", p.StaleFrames.Take(12))}");
            L();
            L("| count | message | top frame | first-last |");
            L("|---:|---|---|---|");
            foreach (var g in p.Groups.Take(top)) L($"| {g.Count} | {Cut(g.Msg, 110).Replace("|", "/")} | {g.Top} | {g.First}-{g.Last} |");
            var own = p.Groups.Where(g => g.Own != null).ToList();
            if (ownLabel != null) L();
            if (ownLabel != null) L($"{ownLabel} on the stack: {own.Count} group(s), {own.Sum(g => g.Count)} event(s)");
            if (ownLabel != null && own.Count > 0)
            {
                L();
                L($"| count | message | top frame | first {ownLabel} | first-last |");
                L("|---:|---|---|---|---|");
                foreach (var g in own.Take(12)) L($"| {g.Count} | {Cut(g.Msg, 100).Replace("|", "/")} | {g.Top} | {g.Own} | {g.First}-{g.Last} |");
            }
            if (p.Timings.Count > 0)
            {
                L();
                L("## Timing (rules\\session.json)");
                foreach (var name in rules.Timings.Select(t => t.Name).Distinct())
                {
                    if (!p.Timings.TryGetValue(name, out var keys) || keys.Count == 0) continue;
                    var rule = rules.Timings.First(t => t.Name == name);
                    var unit = rule.Kind == "count" ? "count" : rule.Unit;
                    L($"- {name}{(keys.Count > 1 || !keys.ContainsKey("") ? unit == "count" ? "" : " (avg/max)" : "")}: {StatLine(keys, unit)}");
                    foreach (var t in rules.Timings.Where(t => t.Name == name && t.AlertOver != null))
                        if (keys.Where(k => k.Value.Max >= t.AlertOver).Select(k => k.Key).ToList() is { Count: > 0 } over)
                            L($"  - **{t.Alert ?? $"at/over {t.AlertOver}"}: {string.Join(", ", over)}**");
                }
            }
        }
        L();
        L("## DLLs");
        foreach (var v in r.Dlls)
        {
            if (v.File == null) { L($"- {v.Name}: {v.State}"); continue; }
            L($"- **{v.Name}** ({v.File}): {v.State}; warn {v.Warnings}, err {v.Errors}");
            foreach (var ln in v.Lines.Take(6)) L($"  - {ln}");
        }
        if (r.LongStringFix.Count > 0) L("- long-string fix: " + string.Join("; ", r.LongStringFix.Select(x => $"{x.Key} {x.Value}")));
        if (r.DllFailures.Count > 0) L("- Other SKSE logs of this session with failure lines: " + string.Join("; ", r.DllFailures.Take(12)));
        if (r.SkyrimNetFiles.Count > 0 || r.SkyrimNetLevels.Count > 0)
        {
            L();
            L("## SkyrimNet");
            L($"- {string.Join(", ", r.SkyrimNetFiles)}: {(r.SkyrimNetLevels.Count > 0 ? string.Join(", ", r.SkyrimNetLevels.Select(x => $"{x.Key} {x.Value}")) : "no warnings")}");
            if (r.SkyrimNetTop.Count > 0) L("- top: " + string.Join("; ", r.SkyrimNetTop.Take(8)));
            if (r.SkyrimNetErrors.Count > 0) L("- errors: " + string.Join("; ", r.SkyrimNetErrors.Take(6)));
        }
        if (r.Diff is { } d)
        {
            L();
            L($"## Against the previous session ({d.Previous})");
            if (d.EventsPerHourNow != null)
            {
                L($"- Papyrus events per hour {d.EventsPerHourNow} (before {d.EventsPerHourBefore}); new groups {d.NewGroups}, gone {d.GoneGroups}");
                foreach (var x in d.NewTop.Concat(d.GoneTop).Concat(d.RateChanges)) L($"  - {x}");
                foreach (var x in d.Timing) L($"- {x}");
            }
            else L("- no Papyrus log for one of the two sessions");
            L($"- crash families now {(d.CrashFamiliesNow.Count > 0 ? string.Join(", ", d.CrashFamiliesNow) : "-")}, before " +
              $"{(d.CrashFamiliesBefore.Count > 0 ? string.Join(", ", d.CrashFamiliesBefore) : "-")}; hangs now {d.HangsNow}, before {d.HangsBefore}");
            if (d.DllStateChanges.Count > 0) L("- DLL state changes: " + string.Join("; ", d.DllStateChanges));
            if (d.Changes.Count > 0)
            {
                L($"- Changes in between (ledger, {d.Changes.Count}):");
                foreach (var c in d.Changes.Take(25)) L($"  - {c}");
            }
        }
        return sb.ToString();
    }
}
