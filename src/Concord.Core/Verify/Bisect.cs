using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One change between the good and the bad session with its score and the reasons for it.</summary>
public sealed class BisectRow
{
    public LedgerEntry Entry { get; set; } = new();
    public double Score { get; set; }
    public List<string> Reasons { get; set; } = [];
}

public sealed class BisectReport
{
    public string Good { get; set; } = "";
    public string Bad { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    /// <summary>The symptom terms: DLLs, scripts, addresses and words the changes were scored against, with where each came from.</summary>
    public List<string> Symptom { get; set; } = [];
    public List<BisectRow> Rows { get; set; } = [];
    public List<string> Steps { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>Bisect (concord bisect): every ledger change between a good and a bad session (or two times), ranked by how
/// likely it touches the symptom - the same DLL (on the bad session's crash / hang stacks, not applied in its log, or on a
/// hook-map id with a clash), the same script (on its new Papyrus errors), the same setting family (an INI named for a
/// DLL), the symptom's own words - then halving steps: the top suspect alone first, then halves of the rest in time order,
/// each with the backups to undo it. All code; the verdict stays the tester's.</summary>
public static partial class Bisect
{
    /// <summary>One symptom term: Kind dll | script | id | word, Text lower case, Weight, From (where it came from).</summary>
    public sealed record Term(string Kind, string Text, double Weight, string From);

    [GeneratedRegex(@"[\w\-.]+\.dll\b", RegexOptions.IgnoreCase)]
    private static partial Regex DllName();

    /// <summary>The symptom of a bad session: its crash and hang stacks, DLLs not applied, the scripts on its new Papyrus
    /// groups (against the good one), plus words the tester gives.</summary>
    public static List<Term> Symptom(SessionSummary? bad, SessionDiff? diff, HookReport? hooks, IEnumerable<string> words)
    {
        var t = new List<Term>();
        void Add(string kind, string text, double w, string from)
        {
            text = text.Trim().ToLowerInvariant();
            if (text.Length < 3) return;
            // a term found twice keeps the higher weight (+1) and both reasons
            var i = t.FindIndex(x => x.Kind == kind && x.Text == text);
            if (i < 0) t.Add(new Term(kind, text, w, from));
            else if (!t[i].From.Contains(from)) t[i] = t[i] with { Weight = Math.Max(t[i].Weight, w) + 1, From = t[i].From + "; " + from };
        }
        if (bad != null)
        {
            foreach (var c in bad.Crashes)
            {
                foreach (var m in c.StackModules.Where(m => !m.Equals("SkyrimSE.exe", StringComparison.OrdinalIgnoreCase)))
                    Add("dll", m, c.StackModules.IndexOf(m) == 0 ? 5 : 3, $"crash {c.Time[11..]} stack");
                if (c.Signature.Split(" at ").LastOrDefault() is { } loc && loc.Contains('+')) Add("dll", loc.Split('+')[0], 5, $"crash {c.Time[11..]} location");
            }
            foreach (var h in bad.Hangs)
                foreach (var m in h.ModsOnMainChain) Add("dll", m, 4, $"hang {h.Time[11..]} main chain");
            foreach (var d in bad.Dlls.Where(d => d.State == "NOT APPLIED")) Add("dll", d.Name + ".dll", 5, $"{d.Name} NOT APPLIED");
            if (bad.BlackBox != null)
                foreach (var x in bad.BlackBox.Exceptions.Keys)
                    if (DllName().Match(x) is { Success: true } m) Add("dll", m.Value, 1, "first-chance exception");
        }
        if (diff != null)
            foreach (var line in diff.NewTop.Concat(diff.RateChanges))
                if (Regex.Match(line, @"\|\| (\w+)\.") is { Success: true } s) Add("script", s.Groups[1].Value, 3, "new / changed Papyrus group");
        if (hooks != null && bad != null)
        {
            var named = t.Where(x => x.Kind == "dll").Select(x => x.Text).ToHashSet();
            foreach (var c in hooks.Clashes.Where(c => c.Strength is "conflict" or "likely"))
                if (c.Dlls.Any(d => named.Contains(d.ToLowerInvariant())))
                    foreach (var d in c.Dlls) Add("dll", d, 4, $"hook map: {c.Strength} on ID {c.Id}");
        }
        foreach (var w in words.SelectMany(x => x.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)))
            Add(w.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? "dll" : "word", w, 3, "given");
        return t;
    }

    /// <summary>Scores each change against the symptom terms; recent changes (closer to the bad launch) win ties.</summary>
    public static List<BisectRow> Rank(IReadOnlyList<LedgerEntry> changes, IReadOnlyList<Term> terms, DateTime? badStart)
    {
        var rows = new List<BisectRow>();
        foreach (var e in changes)
        {
            var row = new BisectRow { Entry = e };
            var hay = (e.What + " " + e.Why + " " + string.Join(" ", e.Files.Select(f => f.Path))).ToLowerInvariant();
            var files = e.Files.Select(f => Path.GetFileName(f.Path).ToLowerInvariant()).Where(f => f.Length > 0).ToList();
            foreach (var term in terms)
            {
                var stem = term.Kind == "dll" ? Path.GetFileNameWithoutExtension(term.Text) : term.Text;
                var key = HookMap.Key(stem);
                if (key.Length < 3) continue;
                if (term.Kind == "dll" && files.Contains(term.Text))
                    Hit(row, term.Weight + 2, $"changes {term.Text} itself ({term.From})");
                else if (term.Kind == "dll" && files.Any(f => HookMap.Key(Path.GetFileNameWithoutExtension(f)).StartsWith(key, StringComparison.Ordinal) &&
                                                               Regex.IsMatch(f, @"\.(ini|toml|json|yaml)$")))
                    Hit(row, term.Weight + 1, $"a setting file of {term.Text} ({term.From})");
                else if (term.Kind == "script" && files.Any(f => HookMap.Key(Path.GetFileNameWithoutExtension(f)) == key))
                    Hit(row, term.Weight + 1, $"changes script {term.Text} ({term.From})");
                else if (HookMap.Key(hay).Contains(key, StringComparison.Ordinal))
                    Hit(row, term.Weight * 0.6, $"names {stem} ({term.From})");
            }
            row.Score += e.Kind switch { "revert" => 0.2, "mo2" => 0.4, _ => 0.5 };
            if (badStart != null) row.Score += Math.Max(0, 0.5 - (badStart.Value - e.Time).TotalHours / 48);
            rows.Add(row);
        }
        return rows.OrderByDescending(r => r.Score).ThenByDescending(r => r.Entry.When, StringComparer.Ordinal).ToList();
    }

    private static void Hit(BisectRow r, double w, string why)
    {
        r.Score += w;
        if (!r.Reasons.Contains(why)) r.Reasons.Add(why);
    }

    /// <summary>Halving steps: the top suspect(s) alone first, then the rest split in time order.</summary>
    public static List<string> Steps(List<BisectRow> rows)
    {
        var steps = new List<string>();
        if (rows.Count == 0) return ["no change in the ledger between the two sessions: record what changed (concord ledger record / import) or look outside the ledger (Windows, drivers, the save)"];
        string Undo(IEnumerable<BisectRow> set)
        {
            var b = set.Select(r => r.Entry.Backup).Where(x => x != null).Distinct().Take(4).ToList();
            return b.Count > 0 ? $" - backups: {string.Join(", ", b)}" : "";
        }
        var top = rows.Where(r => r.Score >= 3).Take(2).ToList();
        if (top.Count == 0) top = [rows[0]];
        steps.Add($"1. Undo the top suspect{(top.Count > 1 ? "s" : "")} alone and test one session: {string.Join("; ", top.Select(r => Ledger.Short(r.Entry)))}{Undo(top)}");
        var rest = rows.Except(top).OrderBy(r => r.Entry.When, StringComparer.Ordinal).ToList();
        var n = 2;
        while (rest.Count > 1 && n < 8)
        {
            var half = rest.Take(rest.Count / 2).ToList();
            var other = rest.Skip(half.Count).ToList();
            steps.Add($"{n}. Still bad: undo the earlier half ({half.Count} change(s), {half[0].Entry.When.Replace('T', ' ')[..16]} .. {half[^1].Entry.When.Replace('T', ' ')[..16]}) and test; " +
                      $"good again -> the cause is in that half, else in the later {other.Count}. Repeat on that half{Undo(half)}");
            rest = half.Count >= other.Count ? half : other;
            n++;
            if (rest.Count <= 1) break;
        }
        if (rest.Count == 1) steps.Add($"{n}. The last one left: {Ledger.Short(rest[0].Entry)}{Undo(rest)}");
        return steps;
    }

    public static string Summary(BisectReport r) =>
        $"bisect {r.Good} -> {r.Bad}: {r.Rows.Count} change(s) between {r.From} and {r.To}; " +
        (r.Rows.Count > 0 ? $"top suspect: {Ledger.Short(r.Rows[0].Entry)} (score {r.Rows[0].Score:0.#})" : "nothing in the ledger");

    public static string Render(BisectReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Bisect: good {r.Good} -> bad {r.Bad}").AppendLine();
        sb.AppendLine($"Changes from {r.From} to {r.To}, ranked by how likely each touches the symptom. A lead, not a verdict.").AppendLine();
        foreach (var n in r.Notes) sb.AppendLine($"- NOTE: {n}");
        sb.AppendLine("## Symptom").AppendLine();
        foreach (var s in r.Symptom) sb.AppendLine($"- {s}");
        if (r.Symptom.Count == 0) sb.AppendLine("- (none found: the ranking is by time and kind only - pass --symptom WORDS)");
        sb.AppendLine().AppendLine("## Changes, most likely first").AppendLine();
        sb.AppendLine("| # | score | when | kind | what | why ranked | backup |").AppendLine("|---:|---:|---|---|---|---|---|");
        var i = 0;
        foreach (var row in r.Rows)
            sb.AppendLine($"| {++i} | {row.Score:0.#} | {row.Entry.When.Replace('T', ' ')}{(row.Entry.Approx ? "~" : "")} | {row.Entry.Kind} | {row.Entry.What.Replace("|", "/")} | " +
                          $"{string.Join("; ", row.Reasons).Replace("|", "/")} | {row.Entry.Backup?.Replace("|", "/")} |");
        sb.AppendLine().AppendLine("## Halving steps").AppendLine();
        foreach (var s in r.Steps) sb.AppendLine(s);
        return sb.ToString();
    }
}
