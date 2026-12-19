using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Decide;

namespace Concord.Core.SkyrimNet;

/// <summary>What the user's own play sent to each model: requests, approximate input tokens, request rate over active play
/// time, and which agents (OpenRouter variants) use the model. From SkyrimNet's request logs (logs\openrouter_input*.log);
/// SkyrimNet does not log token usage, so input size is estimated from the request text (about 4 characters a token).
/// Prices are not built in: multiply by the model's current price (the user's choice of models is theirs - S8).</summary>
public sealed record SnModelUsage(string Model, int Requests, Dictionary<string, int> Kinds, long InputChars, int MaxTokens,
    double PerHour, List<string> Agents)
{
    public long ApproxInputTokens => InputChars / 4;
    public long ApproxTokensPerRequest => Requests == 0 ? 0 : InputChars / 4 / Requests;
}

public sealed class SnUsageReport
{
    public List<string> Files { get; set; } = [];
    public double ActiveHours { get; set; }
    public DateTime? First { get; set; }
    public DateTime? Last { get; set; }
    public List<SnModelUsage> Models { get; set; } = [];
    /// <summary>Agent (OpenRouter variant, "default" for the base model) -> its models in order.</summary>
    public Dictionary<string, string> AgentModels { get; set; } = new();
}

public static class SnUsage
{
    private static readonly Regex Header = new(@"^\[(?<t>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\.\d+\] \[[^\]]*\] (?<k>\w+) request \[", RegexOptions.Compiled);
    private static readonly Regex Model = new(@"^\s*""model"":\s*""(?<m>[^""]+)""", RegexOptions.Compiled);
    private static readonly Regex MaxTok = new(@"^\s*""max_tokens"":\s*(?<n>\d+)", RegexOptions.Compiled);

    public static SnUsageReport Run(Vfs.VirtualData v, IEnumerable<SettingRow> skyrimNetRows)
    {
        var r = new SnUsageReport();
        // agents -> models, from the OpenRouter configuration rows
        foreach (var row in skyrimNetRows.Where(x => (x.File ?? "").EndsWith("config/openrouter.yaml", StringComparison.OrdinalIgnoreCase) && x.Key != null))
        {
            var m = Regex.Match(row.Key!, @"^openrouter\.(?:variants\.(?<a>[^.]+)\.)?model_name$");
            if (m.Success && row.Live != null) r.AgentModels[m.Groups["a"].Success ? m.Groups["a"].Value : "default"] = row.Live;
        }
        var logs = v.Files.Where(kv => kv.Key.StartsWith(SnContent.Root + "logs/openrouter_input") && kv.Key.EndsWith(".log"))
            .Select(kv => kv.Value[^1]).Where(p => p.Loose).OrderBy(p => p.FullPath).ToList();
        var stats = new Dictionary<string, Acc>(StringComparer.Ordinal);
        var times = new List<DateTime>();
        foreach (var p in logs)
        {
            r.Files.Add(Path.GetFileName(p.FullPath));
            string? kind = null, model = null;
            long chars = 0;
            var max = 0;
            void Flush()
            {
                if (kind == null) return;
                var key = model ?? "(no model named)";
                var a = stats.TryGetValue(key, out var x) ? x : stats[key] = new Acc();
                a.Kinds[kind] = a.Kinds.GetValueOrDefault(kind) + 1;
                a.N++;
                a.Chars += chars;
                a.Max = Math.Max(a.Max, max);
            }
            using var fs = new FileStream(p.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            while (sr.ReadLine() is { } line)
            {
                var h = Header.Match(line);
                if (h.Success)
                {
                    Flush();
                    kind = h.Groups["k"].Value;
                    model = null; chars = 0; max = 0;
                    if (DateTime.TryParseExact(h.Groups["t"].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) times.Add(t);
                    continue;
                }
                if (kind == null) continue;
                chars += line.Length;
                if (model == null && Model.Match(line) is { Success: true } mm) model = mm.Groups["m"].Value;
                else if (MaxTok.Match(line) is { Success: true } mt) max = int.Parse(mt.Groups["n"].Value);
            }
            Flush();
        }
        // active play time: gaps longer than 10 minutes are breaks
        times.Sort();
        double active = 0;
        for (var i = 1; i < times.Count; i++)
        {
            var gap = (times[i] - times[i - 1]).TotalMinutes;
            if (gap <= 10) active += gap;
        }
        r.ActiveHours = Math.Round(active / 60, 2);
        r.First = times.Count > 0 ? times[0] : null;
        r.Last = times.Count > 0 ? times[^1] : null;
        foreach (var (model, s) in stats.OrderByDescending(kv => kv.Value.Chars))
            r.Models.Add(new SnModelUsage(model, s.N, s.Kinds, s.Chars, s.Max, r.ActiveHours > 0 ? Math.Round(s.N / r.ActiveHours, 1) : 0,
                r.AgentModels.Where(kv => kv.Value.Split(',').Select(x => x.Trim()).Contains(model)).Select(kv => kv.Key).ToList()));
        return r;
    }

    private sealed class Acc
    {
        public int N;
        public long Chars;
        public int Max;
        public Dictionary<string, int> Kinds { get; } = new();
    }

    public static string Render(SnUsageReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# SkyrimNet model usage - {r.Models.Sum(m => m.Requests):N0} requests, {r.ActiveHours} h of active play ({r.First:yyyy-MM-dd HH:mm} .. {r.Last:yyyy-MM-dd HH:mm})");
        sb.AppendLine("Input tokens are estimated from the request text (~4 characters a token); output is capped by max_tokens. " +
                      "Cost per hour = requests/h x (input tokens x input price + typical output x output price), with the model's current price.").AppendLine();
        sb.AppendLine("| Model | Requests | /hour | ~input tokens / request | ~input tokens total | max_tokens | kinds | used by |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var m in r.Models)
            sb.AppendLine($"| {m.Model} | {m.Requests:N0} | {m.PerHour} | {m.ApproxTokensPerRequest:N0} | {m.ApproxInputTokens:N0} | {m.MaxTokens} | " +
                          $"{string.Join(", ", m.Kinds.Select(kv => $"{kv.Key} {kv.Value}"))} | {string.Join(", ", m.Agents)} |");
        sb.AppendLine().AppendLine("## Agents and their models (OpenRouter configuration; a list = fallbacks in order)");
        foreach (var (a, ms) in r.AgentModels.OrderBy(kv => kv.Key)) sb.AppendLine($"- {a}: {ms}");
        sb.AppendLine().AppendLine($"Logs read: {string.Join(", ", r.Files)}");
        return sb.ToString();
    }
}
