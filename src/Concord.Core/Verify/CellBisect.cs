using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>What one cell-bisect round showed. Timeout: the game hung or the soak never ended (a crash by default).
/// Aborted: the round did not run properly (wrong plugins, the game never loaded): it is asked again, nothing is learnt.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CellBisectVerdict>))]
public enum CellBisectVerdict { Clean, Crash, Timeout, Aborted }

[JsonConverter(typeof(JsonStringEnumConverter<CellBisectStatus>))]
public enum CellBisectStatus { Initialized, InProgress, Isolated, Inconclusive, Aborted }

/// <summary>Baseline: every candidate on (does it reproduce?). Floor: every candidate off (is the cause outside them?).
/// Search: halving. Confirm: the culprit set alone (pinned on), which also reruns it against flaky results.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CellBisectPhase>))]
public enum CellBisectPhase { Baseline, Floor, Search, Confirm, Done }

/// <summary>The cell that crashes: an exterior (worldspace + cell x,y) or an interior (editor ID or FormID), how to get
/// there (the console command), how long to stay (soak) and when to give up (timeout).</summary>
public sealed class CellTarget
{
    public string? Name { get; set; }
    public string? Worldspace { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public string? Interior { get; set; }
    public string? Coc { get; set; }
    public int SoakSeconds { get; set; } = 60;
    public int TimeoutSeconds { get; set; } = 300;

    [JsonIgnore] public bool Exterior => Worldspace != null && X != null && Y != null;
    [JsonIgnore] public bool InteriorIsFormId => Interior != null && Regex.IsMatch(Interior, "^(0x)?[0-9A-Fa-f]{6,8}$");

    /// <summary>"Whiterun (5,-1)", "Tamriel (5,-1)", "WhiterunBanneredMare".</summary>
    public string Describe() =>
        Exterior ? $"{Name ?? Worldspace} ({X},{Y})" : Name != null && Interior != null && Name != Interior ? $"{Name} ({Interior})" : Name ?? Interior ?? "the cell";

    /// <summary>The console line that takes the player there: --coc as given, else coc EDITORID, else cow WORLD X Y.</summary>
    public string Command() =>
        Coc is { Length: > 0 } c ? c : Exterior ? $"cow {Worldspace} {X} {Y}" : $"coc {Interior}";

    /// <summary>A cell given as "WORLD:X,Y" / "WORLD X Y" (an exterior), "X,Y" (Tamriel), or an editor ID / FormID (an
    /// interior). Null when it is none of these.</summary>
    public static CellTarget? Parse(string id)
    {
        id = id.Trim();
        if (id.Length == 0) return null;
        var m = Regex.Match(id, @"^(?:(?<w>[A-Za-z_][\w]*)\s*[: ]\s*)?(?<x>-?\d+)\s*[, ]\s*(?<y>-?\d+)$");
        if (m.Success)
            return new CellTarget
            {
                Worldspace = m.Groups["w"].Success ? m.Groups["w"].Value : "Tamriel",
                X = int.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                Y = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture),
            };
        return Regex.IsMatch(id, @"^[\w\-]+$") ? new CellTarget { Interior = id } : null;
    }
}

/// <summary>One round: the candidates on and off (pinned plugins are always on), and what the tester or the runner saw.</summary>
public sealed class CellBisectRound
{
    public int Number { get; set; }
    public CellBisectPhase Phase { get; set; }
    /// <summary>0 the first time; 1, 2 ... when the same set runs again (an aborted round, --clean-repeats).</summary>
    public int Repeat { get; set; }
    /// <summary>The candidates enabled this round, in load order (masters pulled in included).</summary>
    public List<string> Active { get; set; } = [];
    /// <summary>The candidates disabled this round.</summary>
    public List<string> Disabled { get; set; } = [];
    /// <summary>The part of the search set under test (Search: the half; empty otherwise).</summary>
    public List<string> Testing { get; set; } = [];
    /// <summary>The rest of the search set (off this round).</summary>
    public List<string> Other { get; set; } = [];
    /// <summary>Candidates on only because an active plugin needs them as a master.</summary>
    public List<string> ForMasters { get; set; } = [];
    public string Why { get; set; } = "";
    public string Planned { get; set; } = "";
    public CellBisectVerdict? Verdict { get; set; }
    public string? CrashLog { get; set; }
    public string? Note { get; set; }
    public string? Recorded { get; set; }
}

/// <summary>The end: Kind single | conflict | group (plugins that cannot be tested apart) | not-reproduced |
/// outside-candidates | flaky | aborted.</summary>
public sealed class CellBisectResult
{
    public string Kind { get; set; } = "";
    public List<string> Culprits { get; set; } = [];
    public string Say { get; set; } = "";
}

public sealed class CellBisectOptions
{
    /// <summary>How many clean runs in a row a set needs before it counts as clean (a crash that comes only sometimes).</summary>
    public int CleanRepeats { get; set; } = 1;
    /// <summary>Run the culprit set alone once more at the end (always run when it is needed to tell a conflict).</summary>
    public bool ConfirmFinal { get; set; } = true;
    /// <summary>A timeout (hang, the soak never ending) counts as a crash; off: it is asked again like an aborted round.</summary>
    public bool TimeoutIsCrash { get; set; } = true;
    /// <summary>Skip the all-on round: the tester already saw it crash with every candidate on.</summary>
    public bool SkipBaseline { get; set; }
    /// <summary>Skip the all-off round: assume the pinned plugins alone are fine.</summary>
    public bool SkipFloor { get; set; }
}

/// <summary>The whole bisect, saved after every step (bisect\cell.json in the workspace, or --state).</summary>
public sealed class CellBisectState
{
    public int Version { get; set; } = 1;
    public CellTarget Target { get; set; } = new();
    /// <summary>Every candidate plugin touching the cell, in load order.</summary>
    public List<string> Candidates { get; set; } = [];
    /// <summary>Plugins that stay on in every round (masters, the game's own, what the save needs).</summary>
    public List<string> Pinned { get; set; } = [];
    /// <summary>A plugin's masters (only those among the candidates and pinned matter).</summary>
    public Dictionary<string, List<string>> Masters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public CellBisectOptions Options { get; set; } = new();
    public CellBisectStatus Status { get; set; } = CellBisectStatus.Initialized;
    public CellBisectPhase Phase { get; set; } = CellBisectPhase.Baseline;
    public string Created { get; set; } = "";
    public string Updated { get; set; } = "";
    /// <summary>The candidates the cause is still searched in.</summary>
    public List<string> Search { get; set; } = [];
    /// <summary>Candidates kept on while the search goes on: they were on in a clean round, but may be one half of a conflict.</summary>
    public List<string> Kept { get; set; } = [];
    /// <summary>The culprits found so far (on in every later round).</summary>
    public List<string> Found { get; set; } = [];
    /// <summary>Dropped from the search: the crash came without them.</summary>
    public List<string> Eliminated { get; set; } = [];
    /// <summary>On in a clean round (not enough to crash on their own with what else was on).</summary>
    public List<string> Cleared { get; set; } = [];
    /// <summary>At the end: every candidate that is not a culprit.</summary>
    public List<string> Innocent { get; set; } = [];
    public CellBisectRound? Pending { get; set; }
    public List<CellBisectRound> History { get; set; } = [];
    /// <summary>Clean runs in a row of the pending set (for CleanRepeats).</summary>
    public int CleanStreak { get; set; }
    /// <summary>The Repeat number of the next round (above 0 when the last set runs again).</summary>
    public int NextRepeat { get; set; }
    /// <summary>Candidates the masters tie together so they cannot be tested apart (one suspect).</summary>
    public List<string> Grouped { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    public CellBisectResult? Result { get; set; }

    [JsonIgnore] public bool Done => Phase == CellBisectPhase.Done;
}

/// <summary>What one round showed, from a person (concord bisect cell record) or an automated runner.</summary>
public sealed record CellBisectOutcome(CellBisectVerdict Verdict, string? CrashLog = null, string? Note = null);

/// <summary>Runs one round: sets the plugins, starts the game, goes to the cell, waits the soak, says what happened. The
/// state machine is the same for a person stepping through (next, then record) and for an automated runner.</summary>
public interface ICellBisectRunner
{
    CellBisectOutcome Run(CellBisectState state, CellBisectRound round, JsonObject scenario);
}

/// <summary>Cell bisect (concord bisect cell, ROADMAP 4.5): one cell crashes and several plugins touch it. Binary-searches
/// the candidates - with the pinned plugins always on and every master an active plugin needs kept on - until the culprit,
/// or the smallest set that crashes together (a conflict), is left. Each round is a plain plugin set plus a DevBench
/// scenario (go to the cell, wait the soak, check the game still answers). All code; it never starts the game itself.
/// Assumes a crash needs certain plugins on (adding plugins never cures it); --clean-repeats covers a crash that comes
/// only sometimes.</summary>
public static class CellBisect
{
    public static string DefaultFile(string stateDir) => Path.Combine(stateDir, "bisect", "cell.json");

    public static CellBisectState? Load(string path) => Json.Read<CellBisectState>(path) is { } s ? Normalize(s) : null;

    public static void Save(string path, CellBisectState s)
    {
        s.Updated = Now();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Json.Write(path, s);
    }

    private static CellBisectState Normalize(CellBisectState s)
    {
        // the dictionary comes back case-sensitive from JSON
        s.Masters = new Dictionary<string, List<string>>(s.Masters, StringComparer.OrdinalIgnoreCase);
        return s;
    }

    private static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    /// <summary>A new bisect. Throws ArgumentException in plain words for a list that cannot be bisected.</summary>
    public static CellBisectState Init(CellTarget target, IEnumerable<string> candidates, IEnumerable<string>? pinned = null,
        IReadOnlyDictionary<string, List<string>>? masters = null, CellBisectOptions? options = null)
    {
        var cands = candidates.Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
        var pins = (pinned ?? []).Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
        if (cands.GroupBy(c => c, Cmp).FirstOrDefault(g => g.Count() > 1) is { } dup) throw new ArgumentException($"{dup.Key} is a candidate twice");
        if (pins.FirstOrDefault(p => cands.Contains(p, Cmp)) is { } both) throw new ArgumentException($"{both} is both a candidate and pinned: a pinned plugin is never switched off");
        if (target.SoakSeconds < 0 || target.TimeoutSeconds <= 0) throw new ArgumentException("the soak is 0 seconds or more, the timeout more than 0");
        var o = options ?? new CellBisectOptions();
        if (o.CleanRepeats < 1) throw new ArgumentException("--clean-repeats is 1 or more");
        var s = new CellBisectState
        {
            Target = target, Candidates = cands, Pinned = pins, Options = o, Created = Now(), Updated = Now(),
            Masters = new Dictionary<string, List<string>>(Cmp),
        };
        foreach (var (k, v) in masters ?? new Dictionary<string, List<string>>())
            s.Masters[k.Trim()] = v.Select(x => x.Trim()).Where(x => x.Length > 0 && !x.Equals(k.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        // a candidate a pinned plugin needs as a master can never be off: pinned too
        var forced = Closure(s, s.Pinned).Where(p => s.Candidates.Contains(p, Cmp)).ToList();
        foreach (var f in forced)
        {
            s.Candidates.RemoveAll(c => Cmp.Equals(c, f));
            s.Pinned.Add(f);
            s.Notes.Add($"{f} is a master of a pinned plugin: it stays on in every round (pinned)");
        }
        if (target.Interior != null && target.InteriorIsFormId && string.IsNullOrEmpty(target.Coc))
            s.Notes.Add($"{target.Interior} looks like a FormID: the console's coc needs the cell's editor ID, so give --coc \"coc EDITORID\" (or move there by hand)");
        if (s.Candidates.Count == 0) s.Notes.Add("no candidates: one round with only the pinned plugins tells whether the cell crashes without them");
        s.Phase = o.SkipBaseline && s.Candidates.Count > 0 ? (o.SkipFloor ? CellBisectPhase.Search : CellBisectPhase.Floor) : CellBisectPhase.Baseline;
        if (s.Phase == CellBisectPhase.Search) StartSearch(s);
        return s;
    }

    // ---------- masters ----------

    /// <summary>The set with every master it needs, followed through masters of masters (a cycle ends).</summary>
    public static List<string> Closure(CellBisectState s, IEnumerable<string> seed)
    {
        var seen = new HashSet<string>(Cmp);
        var queue = new Queue<string>(seed);
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            if (!seen.Add(p)) continue;
            if (s.Masters.TryGetValue(p, out var ms)) foreach (var m in ms) queue.Enqueue(m);
        }
        return seen.ToList();
    }

    /// <summary>The candidates the set needs on: itself and its masters among the candidates, in load order.</summary>
    private static List<string> ActiveFor(CellBisectState s, IEnumerable<string> set) => InOrder(s, Closure(s, set.Concat(s.Pinned)));

    private static List<string> InOrder(CellBisectState s, IEnumerable<string> set)
    {
        var have = new HashSet<string>(set, Cmp);
        return s.Candidates.Where(have.Contains).ToList();
    }

    private static List<string> Minus(IEnumerable<string> a, IEnumerable<string> b)
    {
        var bs = new HashSet<string>(b, Cmp);
        return a.Where(x => !bs.Contains(x)).ToList();
    }

    /// <summary>The split of the search set for one round: a prefix in load order whose master-closed part is as near half as
    /// the masters allow (both parts non-empty), else one plugin, else null (every part pulls in the whole set).</summary>
    public static (List<string> Testing, List<string> Other, string Why)? Split(CellBisectState s, List<string> search, IEnumerable<string> fixedOn)
    {
        var fixedList = fixedOn.ToList();
        (List<string> T, List<string> O, double Score, int K)? best = null;
        var half = search.Count / 2.0;
        for (var k = 1; k < search.Count; k++)
        {
            var active = ActiveFor(s, fixedList.Concat(search.Take(k)));
            var t = search.Where(x => active.Contains(x, Cmp)).ToList();
            if (t.Count == 0 || t.Count == search.Count) continue;
            var score = Math.Abs(t.Count - half);
            if (best == null || score < best.Value.Score) best = (t, Minus(search, t), score, k);
        }
        if (best == null)
            foreach (var one in search)
            {
                var active = ActiveFor(s, fixedList.Append(one));
                var t = search.Where(x => active.Contains(x, Cmp)).ToList();
                if (t.Count > 0 && t.Count < search.Count) { best = (t, Minus(search, t), 0, 0); break; }
            }
        if (best is not { } b) return null;
        var exact = b.T.Count == (int)Math.Floor(half) || b.T.Count == (int)Math.Ceiling(half);
        var why = exact ? $"half of the {search.Count} still suspected"
            : $"{b.T.Count} of the {search.Count} still suspected: masters keep plugins together, so no even split";
        return (b.T, b.O, why);
    }

    // ---------- rounds ----------

    /// <summary>The round to run now (the same one until it is recorded); null when the bisect is over.</summary>
    public static CellBisectRound? Next(CellBisectState s)
    {
        if (s.Done) return null;
        if (s.Pending != null) return s.Pending;
        var r = new CellBisectRound { Number = s.History.Count + 1, Phase = s.Phase, Planned = Now() };
        r.Repeat = s.NextRepeat;
        switch (s.Phase)
        {
            case CellBisectPhase.Baseline:
                r.Active = ActiveFor(s, s.Candidates);
                r.Why = s.Candidates.Count == 0 ? "only the pinned plugins: does the cell crash at all?" : "every candidate on: does the crash reproduce?";
                break;
            case CellBisectPhase.Floor:
                r.Active = ActiveFor(s, []);
                r.Why = "every candidate off (pinned only): is the cause outside the candidates?";
                break;
            case CellBisectPhase.Confirm:
                r.Active = ActiveFor(s, s.Found);
                r.Testing = [.. s.Found];
                r.Why = s.Kept.Count > 0 ? $"{Join(s.Found)} without the {s.Kept.Count} kept on so far: alone, or with one of them?"
                    : $"{Join(s.Found)} alone once more: confirm it crashes again";
                break;
            case CellBisectPhase.Search:
            {
                var fixedOn = s.Found.Concat(s.Kept).ToList();
                if (Split(s, s.Search, fixedOn) is not { } split)
                {
                    // the masters tie the rest together: they are one suspect
                    s.Notes.Add($"{Join(s.Search)} cannot be tested apart (each needs the others as masters): one suspect");
                    s.Grouped.AddRange(s.Search);
                    s.Found.AddRange(s.Search);
                    s.Search = [];
                    s.Phase = CellBisectPhase.Confirm;
                    return Next(s);
                }
                r.Testing = split.Testing;
                r.Other = split.Other;
                r.Active = ActiveFor(s, fixedOn.Concat(split.Testing));
                r.Why = $"{split.Why}{(s.Found.Count > 0 ? $"; {Join(s.Found)} on (found)" : "")}{(s.Kept.Count > 0 ? $"; {s.Kept.Count} cleared kept on" : "")}";
                break;
            }
        }
        r.Disabled = Minus(s.Candidates, r.Active);
        var asked = new HashSet<string>(s.Phase switch
        {
            CellBisectPhase.Baseline => s.Candidates,
            CellBisectPhase.Search => s.Found.Concat(s.Kept).Concat(r.Testing),
            CellBisectPhase.Confirm => s.Found,
            _ => [],
        }, Cmp);
        r.ForMasters = r.Active.Where(a => !asked.Contains(a)).ToList();
        if (r.ForMasters.Count > 0) r.Why += $"; on as masters: {Join(r.ForMasters)}";
        if (s.Status == CellBisectStatus.Initialized) s.Status = CellBisectStatus.InProgress;
        s.Pending = r;
        return r;
    }

    /// <summary>Records what the pending round showed and moves the search on. Returns the recorded round.</summary>
    public static CellBisectRound Record(CellBisectState s, CellBisectOutcome outcome)
    {
        if (s.Done) throw new InvalidOperationException($"the bisect is over ({s.Status}): start a new one with init --force");
        var r = Next(s)!;
        r.Verdict = outcome.Verdict;
        r.CrashLog = outcome.CrashLog;
        r.Note = outcome.Note;
        r.Recorded = Now();
        s.History.Add(r);
        s.Pending = null;
        var v = outcome.Verdict == CellBisectVerdict.Timeout ? (s.Options.TimeoutIsCrash ? CellBisectVerdict.Crash : CellBisectVerdict.Aborted) : outcome.Verdict;
        // the same set again: an aborted round teaches nothing, a clean one may need more clean runs
        s.NextRepeat = r.Repeat + 1;
        if (v == CellBisectVerdict.Aborted) return r;
        if (v == CellBisectVerdict.Clean && ++s.CleanStreak < s.Options.CleanRepeats) return r;
        s.CleanStreak = 0;
        s.NextRepeat = 0;
        var crash = v == CellBisectVerdict.Crash;
        switch (r.Phase)
        {
            case CellBisectPhase.Baseline:
                if (s.Candidates.Count == 0)
                    End(s, crash ? "outside-candidates" : "not-reproduced", []);
                else if (!crash) End(s, "not-reproduced", []);
                else if (s.Options.SkipFloor) StartSearch(s);
                else s.Phase = CellBisectPhase.Floor;
                break;
            case CellBisectPhase.Floor:
                if (crash) End(s, "outside-candidates", []);
                else StartSearch(s);
                break;
            case CellBisectPhase.Search:
                if (crash)
                {
                    s.Eliminated = InOrder(s, s.Eliminated.Concat(r.Other));
                    s.Search = r.Testing;
                }
                else
                {
                    s.Kept.AddRange(r.Testing);
                    s.Search = r.Other;
                }
                if (!crash) s.Cleared = InOrder(s, s.Cleared.Concat(Minus(r.Active, s.Found)));
                AfterNarrowing(s);
                break;
            case CellBisectPhase.Confirm:
                if (crash) End(s, s.Found.Count == 1 ? "single" : "conflict", s.Found);
                else
                {
                    s.Cleared = InOrder(s, s.Cleared.Concat(Minus(r.Active, s.Found)));
                    var rest = Minus(s.Kept, ActiveFor(s, s.Found));
                    s.Kept = [];
                    if (rest.Count == 0) End(s, "flaky", s.Found);
                    else
                    {
                        // the found set is not enough on its own: the rest of it is among the ones kept on
                        s.Search = rest;
                        s.Phase = CellBisectPhase.Search;
                        AfterNarrowing(s);
                    }
                }
                break;
        }
        return r;
    }

    private static void StartSearch(CellBisectState s)
    {
        s.Phase = CellBisectPhase.Search;
        s.Search = [.. s.Candidates];
        AfterNarrowing(s);
    }

    /// <summary>One plugin left: found. Then the found set alone (Confirm) when plugins were kept on or a last rerun is asked.</summary>
    private static void AfterNarrowing(CellBisectState s)
    {
        if (s.Search.Count != 1) return;
        s.Found.Add(s.Search[0]);
        s.Search = [];
        if (s.Kept.Count > 0 || s.Options.ConfirmFinal) s.Phase = CellBisectPhase.Confirm;
        else End(s, s.Found.Count == 1 ? "single" : "conflict", s.Found);
    }

    private static void End(CellBisectState s, string kind, List<string> culprits)
    {
        s.Phase = CellBisectPhase.Done;
        s.Pending = null;
        s.Search = [];
        var group = kind is "single" or "conflict" && s.Grouped.Count > 0 && culprits.Count > 1;
        if (group) kind = "group";
        s.Status = kind is "single" or "conflict" or "group" ? CellBisectStatus.Isolated
            : kind == "aborted" ? CellBisectStatus.Aborted : CellBisectStatus.Inconclusive;
        if (s.Status == CellBisectStatus.Isolated) s.Innocent = Minus(s.Candidates, culprits);
        var cell = s.Target.Describe();
        var rounds = s.History.Count;
        var say = kind switch
        {
            "single" => $"Culprit: {culprits[0]}. {cell} crashes with it on and the other candidates off; it did not crash without it ({Rounds(rounds)}).",
            "conflict" => $"Conflict: {Join(culprits)} crash {cell} together, but not one without the other{(culprits.Count > 2 ? "s" : "")} ({Rounds(rounds)}). " +
                          "Look for a patch between them, or keep one of them off.",
            "group" => $"Culprit group: {Join(culprits)} crash {cell}; they need each other as masters, so they cannot be tested apart ({Rounds(rounds)}).",
            "not-reproduced" => $"Not reproduced: {cell} did not crash with every candidate on ({Rounds(rounds)}). Check the cell and the save, or raise --soak.",
            "outside-candidates" => $"The cause is outside the candidates: {cell} crashes with every candidate off ({Rounds(rounds)}). " +
                                    "Look at the pinned plugins, the save, SKSE plugins and assets.",
            "flaky" => $"Inconclusive: {Join(culprits)} crashed {cell} before but not on the rerun ({Rounds(rounds)}). The crash comes only sometimes: " +
                       "start again with --clean-repeats 2 or 3, or a longer --soak.",
            _ => $"Stopped after {Rounds(rounds)}; nothing isolated.",
        };
        s.Result = new CellBisectResult { Kind = kind, Culprits = [.. culprits], Say = say };
    }

    public static void Abort(CellBisectState s, string? why = null)
    {
        if (s.Done) return;
        if (why != null) s.Notes.Add("aborted: " + why);
        End(s, "aborted", []);
    }

    private static string Rounds(int n) => n == 1 ? "1 round" : $"{n} rounds";
    private static string Join(IEnumerable<string> xs) => string.Join(" + ", xs);

    // ---------- progress ----------

    private static int Log2Ceil(int n) => n <= 1 ? 0 : (int)Math.Ceiling(Math.Log2(n));

    /// <summary>Rounds still to run counting the pending one, if every answer is clear (a conflict costs more).</summary>
    public static int RoundsLeft(CellBisectState s)
    {
        if (s.Done) return 0;
        var confirm = s.Options.ConfirmFinal ? 1 : 0;
        var repeats = s.Options.CleanRepeats;
        return s.Phase switch
        {
            CellBisectPhase.Baseline => s.Candidates.Count == 0 ? 1 : 1 + (s.Options.SkipFloor ? 0 : 1) + Log2Ceil(s.Candidates.Count) + confirm,
            CellBisectPhase.Floor => 1 + Log2Ceil(s.Candidates.Count) + confirm,
            CellBisectPhase.Search => Log2Ceil(s.Search.Count) + (s.Kept.Count > 0 ? 1 : confirm),
            CellBisectPhase.Confirm => 1,
            _ => 0,
        } + (s.CleanStreak > 0 ? repeats - s.CleanStreak - 1 : 0);
    }

    /// <summary>"Round 3/5: testing 4 of 16 plugins touching Whiterun (5,-1); estimated 2 rounds left".</summary>
    public static string Progress(CellBisectState s)
    {
        var cell = s.Target.Describe();
        if (s.Done) return $"{s.Status}: {s.Result?.Say}";
        var r = Next(s)!;
        var left = RoundsLeft(s);
        var total = s.History.Count + left;
        var what = r.Phase switch
        {
            CellBisectPhase.Baseline when s.Candidates.Count == 0 => $"only the pinned plugins at {cell}",
            CellBisectPhase.Baseline => $"all {s.Candidates.Count} plugins touching {cell}",
            CellBisectPhase.Floor => $"0 of {s.Candidates.Count} plugins touching {cell} (pinned only)",
            CellBisectPhase.Confirm => $"{Join(r.Testing)} ({r.Active.Count} of {s.Candidates.Count} plugins touching {cell})",
            _ => $"{r.Active.Count} of {s.Candidates.Count} plugins touching {cell}",
        };
        var again = r.Repeat > 0 ? $" (run {r.Repeat + 1} of the same set)" : "";
        return $"Round {r.Number}/{total}: testing {what}{again}; estimated {left - 1} round{(left - 1 == 1 ? "" : "s")} left";
    }

    // ---------- DevBench ----------

    /// <summary>The pending round as a DevBench scenario (the shape `concord test export` writes): set the plugins first
    /// (Mod Organizer, then start the game and load a save), then the steps go to the cell, wait the soak and ask the game
    /// for its state; a game that stops answering before the last step crashed.</summary>
    public static JsonObject Scenario(CellBisectState s, CellBisectRound r)
    {
        var t = s.Target;
        JsonObject Step(string tool, JsonObject args) => new() { ["tool"] = tool, ["args"] = args };
        var steps = new JsonArray
        {
            new JsonObject { ["waitUntil"] = "playerLoaded", ["timeoutMs"] = t.TimeoutSeconds * 1000 },
            Step("console", new JsonObject { ["command"] = t.Command() }),
            new JsonObject { ["wait"] = 3000 },
            new JsonObject { ["waitUntil"] = "playerLoaded", ["timeoutMs"] = t.TimeoutSeconds * 1000 },
            new JsonObject { ["wait"] = t.SoakSeconds * 1000 },
            Step("inspect", new JsonObject { ["kind"] = "state" }),
        };
        JsonArray Arr(IEnumerable<string> xs) => new(xs.Select(x => (JsonNode)x).ToArray());
        return new JsonObject
        {
            ["about"] = $"Concord cell bisect round {r.Number} for {t.Describe()} as a DevBench scenario. Set the plugins below in Mod Organizer, " +
                        "start the game and load a save near the cell first; then run the steps.",
            ["runWith"] = TestPlans.RunWith,
            ["ready"] = true,
            ["status"] = "ready",
            ["round"] = r.Number,
            ["phase"] = r.Phase.ToString(),
            ["cell"] = new JsonObject
            {
                ["describe"] = t.Describe(), ["worldspace"] = t.Worldspace, ["x"] = t.X, ["y"] = t.Y, ["interior"] = t.Interior,
                ["command"] = t.Command(), ["soakSeconds"] = t.SoakSeconds, ["timeoutSeconds"] = t.TimeoutSeconds,
            },
            ["plugins"] = new JsonObject
            {
                ["enable"] = Arr(s.Pinned.Concat(r.Active)),
                ["disable"] = Arr(r.Disabled),
                ["pinned"] = Arr(s.Pinned),
                ["forMasters"] = Arr(r.ForMasters),
            },
            ["crashDetection"] = $"every step ran: clean. The game ends or DevBench stops answering before the last step: crash. " +
                                 $"No end within {t.TimeoutSeconds} s: timeout. A new crash log since the round's start: crash.",
            ["placeholders"] = new JsonArray(),
            ["notes"] = new JsonArray((JsonNode)"after the run: concord bisect cell record --verdict clean|crash|timeout [--crash-log PATH]"),
            ["steps"] = steps,
        };
    }

    /// <summary>A DevBench run's outcome as a verdict: every step ran -> clean (unless a new crash log appeared); the game
    /// gone or no answer -> crash; no end in time -> timeout; busy / refused / stopped -> aborted (run it again).</summary>
    public static CellBisectVerdict VerdictFrom(DevBenchRun? run, bool gameRunning, bool newCrashLog)
    {
        if (newCrashLog) return CellBisectVerdict.Crash;
        if (run == null) return gameRunning ? CellBisectVerdict.Aborted : CellBisectVerdict.Crash;
        return run.Outcome switch
        {
            "ran" => CellBisectVerdict.Clean,
            "timeout" => gameRunning ? CellBisectVerdict.Timeout : CellBisectVerdict.Crash,
            "step-failed" => gameRunning ? CellBisectVerdict.Aborted : CellBisectVerdict.Crash,
            _ => CellBisectVerdict.Aborted,
        };
    }

    /// <summary>Runs rounds through the runner until the bisect ends, saving after each (save may be null). Stops after
    /// maxRounds, or after three aborted rounds in a row (the bisect stays in progress: fix the runner, then go on).</summary>
    public static CellBisectState Drive(CellBisectState s, ICellBisectRunner runner, Action<CellBisectState>? save = null, int maxRounds = 64)
    {
        var aborted = 0;
        for (var n = 0; n < maxRounds && !s.Done; n++)
        {
            var r = Next(s)!;
            save?.Invoke(s);
            var outcome = runner.Run(s, r, Scenario(s, r));
            Record(s, outcome);
            save?.Invoke(s);
            aborted = outcome.Verdict == CellBisectVerdict.Aborted ? aborted + 1 : 0;
            if (aborted >= 3) break;
        }
        return s;
    }

    // ---------- output ----------

    public static JsonObject ToJson(CellBisectState s)
    {
        // the pending round is planned first, so it is in the JSON
        var progress = Progress(s);
        var o = (JsonObject)JsonSerializer.SerializeToNode(s, Json.Options)!;
        o["progress"] = progress;
        o["rounds_left"] = RoundsLeft(s);
        o["say"] = s.Done ? s.Result?.Say : progress;
        return o;
    }

    public static string Render(CellBisectState s)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Cell bisect: {s.Target.Describe()} - {s.Candidates.Count} candidate(s), {s.Pinned.Count} pinned; status {s.Status}");
        sb.AppendLine(Progress(s));
        foreach (var n in s.Notes) sb.AppendLine($"  note: {n}");
        if (s.Found.Count > 0 && !s.Done) sb.AppendLine($"  found so far: {Join(s.Found)}");
        if (s.Search.Count > 0) sb.AppendLine($"  still suspected ({s.Search.Count}): {string.Join(", ", s.Search)}");
        if (s.Kept.Count > 0) sb.AppendLine($"  kept on ({s.Kept.Count}): {string.Join(", ", s.Kept)}");
        if (s.Eliminated.Count > 0) sb.AppendLine($"  eliminated ({s.Eliminated.Count}): {string.Join(", ", s.Eliminated)}");
        foreach (var h in s.History)
            sb.AppendLine($"  round {h.Number} ({h.Phase}{(h.Repeat > 0 ? $", run {h.Repeat + 1}" : "")}): {h.Active.Count} on -> {h.Verdict}" +
                          $"{(h.CrashLog != null ? $" ({h.CrashLog})" : "")}{(h.Note != null ? $" - {h.Note}" : "")}");
        return sb.ToString();
    }

    /// <summary>The pending round in words: what to switch on and off, where to go, how long to wait, what to record.</summary>
    public static string RenderRound(CellBisectState s, CellBisectRound r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Progress(s));
        sb.AppendLine($"  why: {r.Why}");
        sb.AppendLine($"  on  ({r.Active.Count}): {(r.Active.Count > 0 ? string.Join(", ", r.Active) : "(none)")}");
        sb.AppendLine($"  off ({r.Disabled.Count}): {(r.Disabled.Count > 0 ? string.Join(", ", r.Disabled) : "(none)")}");
        if (s.Pinned.Count > 0) sb.AppendLine($"  pinned, always on: {string.Join(", ", s.Pinned)}");
        sb.AppendLine($"  then: start the game, load a save, console '{s.Target.Command()}', stay {s.Target.SoakSeconds} s (give up after {s.Target.TimeoutSeconds} s)");
        sb.AppendLine("  record: concord bisect cell record --verdict clean|crash|timeout|aborted [--crash-log PATH] [--note TEXT]");
        return sb.ToString();
    }

    /// <summary>"child.esp=m1.esp+m2.esp;other.esp=m3.esp" as a masters map.</summary>
    public static Dictionary<string, List<string>> ParseMasters(string text)
    {
        var d = new Dictionary<string, List<string>>(Cmp);
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) throw new ArgumentException($"--masters '{part}': use PLUGIN=MASTER1+MASTER2;PLUGIN2=MASTER3");
            var key = part[..eq].Trim();
            var list = part[(eq + 1)..].Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            d[key] = d.TryGetValue(key, out var have) ? [.. have, .. list] : list;
        }
        return d;
    }

    /// <summary>Each plugin's masters from its own TES4 header (MAST), the file looked up in the folders in order (the
    /// first holding it wins). Only masters among the plugins asked about are kept: the rest (the game's own) are never
    /// switched. A plugin not found or not readable is left out, with a note saying so.</summary>
    public static Dictionary<string, List<string>> ReadMasters(IEnumerable<string> plugins, IEnumerable<string> dirs, List<string> notes)
    {
        var names = plugins.Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(Cmp).ToList();
        var known = new HashSet<string>(names, Cmp);
        var folders = dirs.Where(d => d.Length > 0).ToList();
        var d = new Dictionary<string, List<string>>(Cmp);
        var missing = new List<string>();
        foreach (var p in names)
        {
            var file = folders.Select(dir => Path.Combine(dir, p)).FirstOrDefault(File.Exists);
            if (file == null) { missing.Add(p); continue; }
            try
            {
                var ms = Formats.EspHeader.Read(file).Masters.Where(m => known.Contains(m) && !Cmp.Equals(m, p)).ToList();
                if (ms.Count > 0) d[p] = ms;
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or EndOfStreamException)
            {
                notes.Add($"{p}: its header could not be read ({e.Message}): its masters are not known, give them with --masters");
            }
        }
        if (missing.Count > 0)
            notes.Add($"not found in {string.Join(" / ", folders)}: {string.Join(", ", missing)}; their masters are not known (give them with --masters)");
        return d;
    }

    /// <summary>Masters read from the headers with the ones given by hand: per plugin the union, header order first (a
    /// master the header names can never be dropped by hand; one named by hand is added).</summary>
    public static Dictionary<string, List<string>> MergeMasters(IReadOnlyDictionary<string, List<string>>? read, IReadOnlyDictionary<string, List<string>>? given)
    {
        var d = new Dictionary<string, List<string>>(Cmp);
        foreach (var src in new[] { read, given })
            foreach (var (k, v) in src ?? new Dictionary<string, List<string>>())
            {
                var list = d.TryGetValue(k.Trim(), out var have) ? have : d[k.Trim()] = [];
                foreach (var m in v.Select(x => x.Trim()).Where(x => x.Length > 0))
                    if (!list.Contains(m, Cmp)) list.Add(m);
            }
        return d;
    }

    /// <summary>A plugin list: one per line (a file), or separated by ';' (when there is one) else ','.</summary>
    public static List<string> ParseList(string text)
    {
        var sep = text.Contains('\n') ? '\n' : text.Contains(';') ? ';' : ',';
        return text.Split(sep, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => !x.StartsWith('#')).Select(x => x.TrimStart('*', '+').Trim()).Where(x => x.Length > 0).ToList();
    }
}
