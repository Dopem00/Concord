using System.Text.RegularExpressions;
using Concord.Core.Map;
using Concord.Core.Util;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Concord.Core.Decide;

public sealed class BankQuestion
{
    public string Id { get; set; } = "";
    public string Stage { get; set; } = "S5";
    public string Text { get; set; } = "";
    public string? About { get; set; }
    public List<string> Options { get; set; } = [];
    public string? Recommended { get; set; }
    public string When { get; set; } = "always";
    public List<string> Affects { get; set; } = [];
    /// <summary>The jobs whose settings the answer decides; null = the job or group in `when` (none for "always").</summary>
    public List<string>? Jobs { get; set; }
    /// <summary>Where it came from: bank | extra (workspace) | job:&lt;id&gt; (a ranking's question).</summary>
    public string Origin { get; set; } = "bank";
}

/// <summary>An answer, kept forever (later runs ask only about new trade-offs). Value is one of the options, or the
/// user's own words.</summary>
public sealed record Answer(string Id, string Value, string At, string? Note, string? By);

/// <summary>The questionnaire (S0 / S5): the shipped bank (rules\questions.yaml) + workspace questions
/// (answers\questions-extra.yaml) + each ranking's questions; answers in answers\answers.json.</summary>
public static class Questions
{
    private sealed class BankFile
    {
        public List<BankQuestion> Questions { get; set; } = [];
    }

    public static string AnswersFile(Work.Workspace ws) => Path.Combine(ws.AnswersDir, "answers.json");

    public static Dictionary<string, Answer> Answers(Work.Workspace ws) =>
        (Json.Read<List<Answer>>(AnswersFile(ws)) ?? []).GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.Last());

    public static void SaveAnswer(Work.Workspace ws, Answer a)
    {
        var all = Json.Read<List<Answer>>(AnswersFile(ws)) ?? [];
        all.RemoveAll(x => x.Id == a.Id);
        all.Add(a);
        Json.Write(AnswersFile(ws), all.OrderBy(x => x.Id).ToList());
    }

    public static List<BankQuestion> All(Work.Workspace ws)
    {
        var de = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).IgnoreUnmatchedProperties().Build();
        // the effective bank (M9): shipped, Claude's questions for this modlist (answers\questions-extra.yaml), the user's
        // changes (<workspace>\rules\questions.yaml)
        var (text, changes) = RuleOverlay.Yaml("questions", ws);
        var list = de.Deserialize<BankFile>(text)?.Questions ?? [];
        foreach (var c in changes.Where(c => c.Kind is "extra" or "added" or "changed"))
            if (list.FirstOrDefault(q => q.Id == c.Id) is { } q) q.Origin = c.Kind == "extra" ? "extra" : "user";
        var jobsDir = Path.Combine(ws.DecisionsDir, "jobs");
        if (Directory.Exists(jobsDir))
            foreach (var f in Directory.GetFiles(jobsDir, "*.json"))
                if (Json.Read<JobDecision>(f) is { } d)
                    foreach (var q in d.Questions)
                        list.Add(new BankQuestion
                        {
                            Id = q.Id, Stage = "S5", Text = q.Text, About = q.Why, Options = q.Options, Recommended = q.Recommended,
                            When = "always", Affects = ["S4", "S6"], Origin = "job:" + d.Job,
                        });
        var dup = list.GroupBy(q => q.Id).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new InvalidDataException($"question id '{dup.Key}' is defined twice");
        return list;
    }

    /// <summary>The jobs a question's answer decides settings for: its `jobs` field, else the job or group of its `when`.</summary>
    public static IEnumerable<string> JobsOf(BankQuestion q, IReadOnlyList<JobRule> jobs)
    {
        if (q.Jobs != null) return q.Jobs;
        var w = q.When.Trim();
        if (w.StartsWith("job:")) return [w[4..]];
        if (w.StartsWith("group:")) return jobs.Where(j => j.Group == w[6..]).Select(j => j.Id);
        return [];
    }

    /// <summary>Does the question apply to this modlist? (see rules\questions.yaml, field `when`)</summary>
    public static bool Applies(BankQuestion q, IReadOnlyList<JobScanResult> scan, IReadOnlyList<JobRule> jobs,
        IEnumerable<string> mods, IReadOnlyDictionary<string, Answer> answers)
    {
        var w = q.When.Trim();
        if (w == "always") return true;
        if (w.StartsWith("job:")) return scan.Any(s => s.Job == w[4..] && s.Candidates.Count > 0);
        if (w.StartsWith("group:"))
        {
            var group = w[6..];
            return jobs.Where(j => j.Group == group).Any(j => scan.Any(s => s.Job == j.Id && s.Candidates.Count > 0));
        }
        if (w.StartsWith("mod:")) return mods.Any(m => Regex.IsMatch(m, w[4..]));
        if (w.StartsWith("answer:"))
        {
            var eq = w.IndexOf('=');
            return eq > 7 && answers.TryGetValue(w[7..eq], out var a) && a.Value.Equals(w[(eq + 1)..], StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }
}
