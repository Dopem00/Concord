using System.Text.RegularExpressions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Concord.Core.Map;

/// <summary>One job from rules\jobs.yaml (see that file for what each field means).</summary>
public sealed class JobRule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public bool Exclusive { get; set; }
    public string About { get; set; } = "";
    public string Match { get; set; } = "";
    public string? Not { get; set; }

    private Regex? _match, _not;

    /// <summary>True if the text names this job (and is not one of its known false friends).</summary>
    public bool Hits(string text)
    {
        _match ??= new Regex(Match, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
        if (!_match.IsMatch(text)) return false;
        if (Not == null) return true;
        _not ??= new Regex(Not, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
        return !_not.IsMatch(text);
    }
}

/// <summary>The rule files Concord ships (rules\*.yaml next to the exe; in a source checkout, the repo's rules folder).
/// Workspace additions (jobs Claude found in this modlist) live in the workspace, never in the shipped files.</summary>
public static class Rules
{
    public static string Dir()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "rules");
        if (File.Exists(Path.Combine(beside, "jobs.yaml"))) return beside;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var r = Path.Combine(d.FullName, "rules");
            if (File.Exists(Path.Combine(r, "jobs.yaml"))) return r;
        }
        throw new FileNotFoundException("rules\\jobs.yaml not found next to concord.exe");
    }

    private sealed class JobsFile
    {
        public List<JobRule> Jobs { get; set; } = [];
    }

    /// <summary>The effective jobs (M9): shipped, then Claude's for this modlist (answers\jobs-extra.yaml, whole entries
    /// by id), then the user's changes (&lt;workspace&gt;\rules\jobs.yaml). ws null = the shipped list only.</summary>
    public static List<JobRule> Jobs(Work.Workspace? ws = null)
    {
        var de = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).IgnoreUnmatchedProperties().Build();
        var list = de.Deserialize<JobsFile>(RuleOverlay.Yaml("jobs", ws).Text)?.Jobs ?? [];
        var dup = list.GroupBy(j => j.Id).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new InvalidDataException($"job id '{dup.Key}' is listed twice");
        foreach (var j in list)
        {
            try { _ = j.Hits(""); }
            catch (ArgumentException e) { throw new InvalidDataException($"job '{j.Id}': bad regex: {e.Message}"); }
        }
        return list;
    }

    /// <summary>The job list as one line per job - id ("!" = exclusive, one owner), group, name, about - which is what
    /// mapping, ranking and deciding read; the match patterns (most of the YAML) stay in the effective file.</summary>
    public static string JobList(IEnumerable<JobRule> jobs) =>
        string.Join("\n", jobs.Select(j => $"{j.Id}{(j.Exclusive ? "!" : "")} ({j.Group}) {j.Name}: {j.About}"));
}
