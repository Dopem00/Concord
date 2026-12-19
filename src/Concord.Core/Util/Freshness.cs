using System.Text.RegularExpressions;

namespace Concord.Core.Util;

/// <summary>The freshness stamp an MCP answer ends with: which workspace it ran on, when the first steps' data was made
/// (inventory, deps, extract, records - the files every analysis reads) and when each workspace file the answer names was
/// written. A caller sees at once whether the data is from today or from last week, before running a costly
/// 'records --force' / 'extract --force' it does not need.</summary>
public static class Freshness
{
    private static readonly (string Step, string File)[] Steps =
        [("inventory", "inventory.json"), ("deps", "scripts.jsonl"), ("extract", "extract-summary.json"), ("records", "plugin-census.json")];

    // a path inside the workspace the answer names: "-> C:\...\state\x.md", "state\x.md", quoted or not
    private static readonly Regex PathLike = new(@"(?<p>(?:[A-Za-z]:\\|\\\\)[^\r\n""*?<>|]+?\.(?:md|json|jsonl|txt|csv|tsv|html|ini|log))(?=[\s""')\],;]|$)|(?<r>(?:state|runs|staging|decisions|baseline)\\[^\r\n""*?<>|]+?\.(?:md|json|jsonl|txt|csv|tsv|html|ini|log))(?=[\s""')\],;]|$)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline);

    /// <summary>The stamp for one answer; null without a workspace. <paramref name="pinned"/>: the workspace came from the
    /// server's pin, not the call.</summary>
    public static string? Stamp(string? workspace, string answer, bool pinned = false, DateTime? now = null)
    {
        if (workspace == null || !Directory.Exists(workspace)) return null;
        var state = Path.Combine(workspace, "state");
        var t = now ?? DateTime.Now;
        var steps = Steps.Select(s => (s.Step, Path.Combine(state, s.File)))
            .Select(s => File.Exists(s.Item2) ? $"{s.Step} {When(File.GetLastWriteTime(s.Item2), t)}" : $"{s.Step} not run").ToList();
        var named = new List<string>();
        foreach (Match m in PathLike.Matches(answer))
        {
            var full = m.Groups["p"].Success ? m.Groups["p"].Value.Trim() : Path.Combine(workspace, m.Groups["r"].Value.Trim());
            if (!full.StartsWith(workspace, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) continue;
            var rel = Path.GetRelativePath(workspace, full);
            if (named.Any(n => n.StartsWith(rel + " ", StringComparison.OrdinalIgnoreCase))) continue;
            named.Add($"{rel} {When(File.GetLastWriteTime(full), t)}");
            if (named.Count == 6) break;
        }
        return $"[data] workspace {workspace}{(pinned ? " (pinned)" : "")}; {string.Join(", ", steps)}" +
               (named.Count > 0 ? $"; files: {string.Join(", ", named)}" : "");
    }

    /// <summary>"16:02" today, "yesterday 23:10", else "2026-12-14 09:00".</summary>
    public static string When(DateTime at, DateTime now) =>
        at.Date == now.Date ? at.ToString("HH:mm") : at.Date == now.Date.AddDays(-1) ? "yesterday " + at.ToString("HH:mm") : at.ToString("yyyy-MM-dd HH:mm");
}
