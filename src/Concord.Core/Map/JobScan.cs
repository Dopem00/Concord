using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Map;

/// <summary>A mod that may do a job, with the evidence found. Score = weighted hits (a mod name or an MCM option says
/// more than a script name). Candidates only: Claude confirms each one from the dossier.</summary>
public sealed record JobCandidate(string Mod, double Score, Dictionary<string, int> Hits, List<string> Evidence);

public sealed record JobScanResult(string Job, string Name, string Group, bool Exclusive, List<JobCandidate> Candidates);

public static class JobScan
{
    /// <summary>Evidence source -> weight.</summary>
    private static readonly Dictionary<string, double> Weights = new()
    {
        ["mod name"] = 6, ["mcm"] = 3, ["skyrimnet action"] = 3, ["config key"] = 1.5, ["quest"] = 2,
        ["player dialogue"] = 1, ["script"] = 0.5, ["distributor"] = 1, ["npc lines"] = 0.05, ["skyrimnet prompt"] = 2,
    };

    private const int EvidencePerMod = 8;

    /// <summary>The score from which a scan candidate counts as a real one (a mod name, or MCM / action evidence) for
    /// rankings, contested jobs, tiers and the decision library; below it the scan only lists the mod as a lead.</summary>
    public const double RealScore = 10;

    /// <summary>The scan's real candidates for one job (Score &gt;= RealScore), best first.</summary>
    public static IEnumerable<JobCandidate> Real(this JobScanResult s) => s.Candidates.Where(c => c.Score >= RealScore);

    [ThreadStatic] private static StringBuilder? _words;

    /// <summary>"fHungerRateMult" -> "f Hunger Rate Mult"; "PD_RobberyManager" -> "PD Robbery Manager".</summary>
    public static string Words(string s)
    {
        var sb = _words ??= new StringBuilder(256);
        sb.Clear();
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '_' or '.' or '-' or '/' or '[' or ']') { sb.Append(' '); continue; }
            if (i > 0 && char.IsUpper(c) && (char.IsLower(s[i - 1]) || i + 1 < s.Length && char.IsLower(s[i + 1]) && char.IsUpper(s[i - 1])))
                sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>File: a config key's file, put before the key only when the text is shown (most of 15 million never are).</summary>
    private sealed record Text(string Mod, string Source, string Value, string Of, string? File = null)
    {
        public string Shown => File == null ? Of : $"{File}: {Of}";
    }

    private static IEnumerable<Text> Texts(MapContext ctx)
    {
        var questsByForm = ctx.Quests.ToDictionary(q => q.FormId, StringComparer.OrdinalIgnoreCase);
        foreach (var (mod, rec) in ctx.Inventory.ModsByName)
        {
            yield return new Text(mod, "mod name", Words(mod), mod);
            if (!ctx.Catalogs.TryGetValue(mod, out var cat)) continue;
            foreach (var m in cat.McmMenus)
                foreach (var o in m.Options.Where(o => o.Kind != "header"))
                {
                    var label = o.Text ?? o.RawText ?? "";
                    yield return new Text(mod, "mcm", $"{label} {o.Help} {o.Page}", $"MCM {m.Name}: {(o.Page != null ? o.Page + " > " : "")}{label}");
                }
            foreach (var c in cat.Configs.Where(c => c.Wins && !c.Path.StartsWith("slanims/")))
                foreach (var k in c.Keys ?? [])
                    yield return new Text(mod, "config key", Words(k.Key), k.Key, c.Path);
            foreach (var a in cat.SkyrimNet.Actions)
                yield return new Text(mod, "skyrimnet action", $"{Words(a.Name ?? "")} {a.Description}", $"SkyrimNet action {a.Name}");
            // prompt files say which AI jobs a mod takes part in (dialogue_response, gamemaster_*, npc_thoughts,
            // diary_entry, ..._narration); per-character bios say nothing about jobs
            foreach (var pr in cat.SkyrimNet.Prompts.Where(x => !x.PromptPath.StartsWith("characters/")).DistinctBy(x => x.PromptPath))
                yield return new Text(mod, "skyrimnet prompt", Words(pr.PromptPath.Replace(".prompt", "")), $"SkyrimNet prompt {pr.PromptPath}");
            foreach (var d in cat.Distributors)
                yield return new Text(mod, "distributor", Words(Path.GetFileNameWithoutExtension(d.Path)), $"{d.Kind} {d.Path}");
        }
        foreach (var q in ctx.Quests)
            if (ctx.ModOfPlugin.TryGetValue(q.Plugin, out var mod) && mod != Vfs.VirtualData.GameLayer)
                yield return new Text(mod, "quest", $"{Words(q.EditorId ?? "")} {q.Name}", $"quest {q.EditorId}{(q.Name != null ? $" \"{q.Name}\"" : "")}");
        foreach (var d in ctx.Dialogue)
        {
            if (!ctx.ModOfPlugin.TryGetValue(d.Plugin, out var mod) || mod == Vfs.VirtualData.GameLayer) continue;
            var player = d.Prompt ?? d.TopicText;
            if (player != null) yield return new Text(mod, "player dialogue", $"{player} {Words(d.Topic ?? "")}", $"choice \"{player}\"");
            else if (d.FirstResponse != null) yield return new Text(mod, "npc lines", $"{Words(d.Topic ?? "")} {d.FirstResponse}", $"NPC line \"{d.FirstResponse}\"");
        }
        foreach (var s in ctx.ScriptSummaries)
            if (s.Layer != Vfs.VirtualData.GameLayer)
                yield return new Text(s.Layer, "script", Words(s.Name), $"script {s.Name}");
    }

    /// <summary>The texts scanned at a time: a big list has 15 million config keys, and all their texts at once took 6 GB.
    /// The array must stay under 85,000 bytes: a bigger one is only let go in a full collection and keeps its texts until then.</summary>
    private const int Batch = 8192;

    public static List<JobScanResult> Run(MapContext ctx, IReadOnlyList<JobRule> jobs)
    {
        var found = jobs.Select(_ => new Dictionary<string, (Dictionary<string, int> Hits, List<string> Ev)>(StringComparer.OrdinalIgnoreCase)).ToArray();
        using var chunks = Texts(ctx).Chunk(Batch).GetEnumerator();
        var next = chunks.MoveNext() ? chunks.Current : null;
        while (next is { } texts)
        {
            // the next batch is made while this one is scanned; every job sees the texts in their order
            var making = Task.Run(() => chunks.MoveNext() ? chunks.Current : null);
            Parallel.For(0, jobs.Count, i => Scan(jobs[i], texts, found[i]));
            next = making.GetAwaiter().GetResult();
        }
        return jobs.Select((job, i) => Ranked(job, found[i])).ToList();

        static void Scan(JobRule job, Text[] texts, Dictionary<string, (Dictionary<string, int> Hits, List<string> Ev)> perMod)
        {
            foreach (var t in texts)
            {
                if (!job.Hits(t.Value)) continue;
                if (!perMod.TryGetValue(t.Mod, out var e)) perMod[t.Mod] = e = (new Dictionary<string, int>(), []);
                e.Hits[t.Source] = e.Hits.GetValueOrDefault(t.Source) + 1;
                // keep the strongest evidence: mod name, MCM, SkyrimNet, quests first; script names and NPC lines last
                if (e.Ev.Count < EvidencePerMod * 3 && !e.Ev.Contains(t.Shown)) e.Ev.Add((Weights[t.Source] >= 2 ? "1" : "2") + Short(t.Shown, 140));
            }
        }

        JobScanResult Ranked(JobRule job, Dictionary<string, (Dictionary<string, int> Hits, List<string> Ev)> perMod)
        {
            var cands = perMod.Select(kv =>
                {
                    // diminishing returns: 1, 2, 4, 8 hits count x1, x2, x3, x4 - a settings file with 300 matching keys
                    // must not outweigh one menu that names the job
                    var score = kv.Value.Hits.Sum(h => Weights[h.Key] * (1 + Math.Log2(h.Value)));
                    var ev = kv.Value.Ev.OrderBy(x => x[0]).Select(x => x[1..]).Take(EvidencePerMod).ToList();
                    return new JobCandidate(kv.Key, Math.Round(score, 1), kv.Value.Hits, ev);
                })
                .Where(c => c.Score >= 2)
                .OrderByDescending(c => c.Score).ThenBy(c => c.Mod, StringComparer.OrdinalIgnoreCase).ToList(); // ties: by name, never by load order
            return new JobScanResult(job.Id, job.Name, job.Group, job.Exclusive, cands);
        }
    }

    private static string Short(string s, int n)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length <= n ? s : s[..(n - 1)] + "…";
    }

    /// <summary>One readable page per job.</summary>
    public static string Render(JobScanResult r, JobRule job)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {r.Name} ({r.Job}) - {(r.Exclusive ? "one owner" : "may be shared")}, group {r.Group}");
        sb.AppendLine(job.About);
        sb.AppendLine($"pattern: /{job.Match}/{(job.Not != null ? $"  not: /{job.Not}/" : "")}");
        sb.AppendLine($"{r.Candidates.Count} candidate mod(s)");
        foreach (var c in r.Candidates)
        {
            sb.AppendLine().AppendLine($"## {c.Mod}  score {c.Score}  ({string.Join(", ", c.Hits.OrderByDescending(h => Weights[h.Key]).Select(h => $"{h.Value} {h.Key}"))})");
            foreach (var e in c.Evidence) sb.AppendLine("- " + e);
        }
        return sb.ToString();
    }
}
