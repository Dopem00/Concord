using System.Text;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.SkyrimNet;

/// <summary>A prompt of another layer that talks about the same things as the world-rules pack: read it against the
/// pack (Claude judges whether it repeats, bends or contradicts a rule). Against = the pack's prompt it shares most with.</summary>
public sealed record SnWorldTouch(string Path, string Layer, double Score, List<string> Shared, string Against);

/// <summary>A layer that looks like a world-rules pack, and why.</summary>
public sealed record SnWorldCandidate(string Layer, int Score, List<string> Mods, string Why);

public sealed class SnWorldRulesReport
{
    /// <summary>The user's setup.world_rules answer (keep my existing one / write a new one together / none), null = not asked yet.</summary>
    public string? Answer { get; set; }
    /// <summary>The pack's layer id, null when there is none (or the answer is "none").</summary>
    public string? Layer { get; set; }
    public List<string> Mods { get; set; } = [];
    /// <summary>pinned (answers\world-rules.json) | found (the only clear candidate) | ambiguous | none.</summary>
    public string How { get; set; } = "none";
    public List<SnWorldCandidate> Candidates { get; set; } = [];
    /// <summary>The pack's prompt paths; Hidden: the ones another layer wins (the pack's text does not render there).</summary>
    public List<string> Files { get; set; } = [];
    public List<string> Hidden { get; set; } = [];
    /// <summary>The pack's distinctive words (rare across all prompts, frequent in the pack): what its rules are about.</summary>
    public List<string> Topics { get; set; } = [];
    public List<SnWorldTouch> Touches { get; set; } = [];
}

/// <summary>Stage S8 world rules, all code: finds the user's world-rules prompt pack among SkyrimNet's content layers (a
/// pin in answers\world-rules.json wins; else the layer whose name says world rules / conduct / lore and that provides the
/// world-setting prompt), records it (state\skyrimnet\world-rules.json), and lists every other prompt that talks about
/// the same things - SkyrimNet's own, other plugins', the dashboard's - so each can be read against the pack. Whether
/// one contradicts a rule is Claude's to judge; finding them is not.</summary>
public static class SnWorldRules
{
    public static string PinFile(Workspace ws) => Path.Combine(ws.AnswersDir, "world-rules.json");

    private sealed class Pin
    {
        public string Layer { get; set; } = "";
        /// <summary>Words and phrases no bridge or Chronicle text may use (concord skyrimnet worldcheck ban TERM).</summary>
        public List<string> Banned { get; set; } = [];
    }

    /// <summary>Pin the pack's layer (concord skyrimnet world LAYER): for a pack the name test cannot find.</summary>
    public static void SavePin(Workspace ws, string layer)
    {
        var pin = Json.Read<Pin>(PinFile(ws)) ?? new Pin();
        pin.Layer = layer;
        Json.Write(PinFile(ws), pin);
    }

    /// <summary>The user's banned terms (answers\world-rules.json "banned").</summary>
    public static List<string> Banned(Workspace ws) => Json.Read<Pin>(PinFile(ws))?.Banned ?? [];

    public static void SaveBanned(Workspace ws, IEnumerable<string> terms)
    {
        var pin = Json.Read<Pin>(PinFile(ws)) ?? new Pin();
        pin.Banned = terms.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        Json.Write(PinFile(ws), pin);
    }

    public static SnWorldRulesReport Run(Workspace ws, SnState st)
    {
        var r = Find(ws, st);
        if (r.Layer != null) Compare(r, st);
        return r;
    }

    /// <summary>The pack, its prompts and the ones another layer wins - from paths and hashes only, no prompt read.</summary>
    public static SnWorldRulesReport Find(Workspace ws, SnState st)
    {
        var r = new SnWorldRulesReport
        {
            Answer = Decide.Questions.Answers(ws).GetValueOrDefault("setup.world_rules")?.Value,
        };
        if (r.Answer?.StartsWith("none", StringComparison.OrdinalIgnoreCase) == true) return r;

        var prompts = st.Entries.Where(e => e.Root == "prompts" && e.Path.EndsWith(".prompt")).ToList();
        // candidates: plugin layers (not SkyrimNet's own, not the dashboard) scored by name and by what they provide
        foreach (var l in st.Layers.Where(l => l.Kind is not ("base" or "overlay")))
        {
            var mine = prompts.Where(e => e.Copies.Any(c => c.Layer.Equals(l.Id, StringComparison.OrdinalIgnoreCase))).Select(e => e.Path).ToList();
            if (mine.Count == 0) continue;
            var why = new List<string>();
            var score = 0;
            var names = string.Join(" ", new[] { l.Id, l.Title ?? "" }.Concat(l.Mods));
            if (System.Text.RegularExpressions.Regex.IsMatch(names, @"(?i)world.?(conduct|rules?|setting|lore|tone|building)|\bconduct\b|\blore\b"))
            {
                score += 3;
                why.Add("its name");
            }
            if (mine.Any(p => p.StartsWith("submodules/system_head/") && p.Contains("setting")))
            {
                score += 2;
                why.Add("the world-setting prompt (system_head)");
            }
            if (mine.Any(p => p.StartsWith("submodules/guidelines/")))
            {
                score += 1;
                why.Add("roleplay guidelines");
            }
            if (mine.Any(p => p.StartsWith("submodules/omnisight")))
            {
                score += 1;
                why.Add("world descriptions (omnisight)");
            }
            if (score >= 2) r.Candidates.Add(new SnWorldCandidate(l.Id, score, l.Mods, string.Join(", ", why)));
        }
        r.Candidates = r.Candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Layer, StringComparer.OrdinalIgnoreCase).ToList();

        var pin = Json.Read<Pin>(PinFile(ws))?.Layer;
        if (!string.IsNullOrEmpty(pin) && st.Layers.Any(l => l.Id.Equals(pin, StringComparison.OrdinalIgnoreCase)))
        {
            r.Layer = st.Layers.First(l => l.Id.Equals(pin, StringComparison.OrdinalIgnoreCase)).Id;
            r.How = "pinned";
        }
        else if (r.Candidates.Count > 0 && r.Candidates[0].Score >= 3 && (r.Candidates.Count == 1 || r.Candidates[1].Score < r.Candidates[0].Score))
        {
            r.Layer = r.Candidates[0].Layer;
            r.How = "found";
        }
        else if (r.Candidates.Count > 0) r.How = "ambiguous";
        if (r.Layer == null) return r;
        r.Mods = st.Layers.First(l => l.Id == r.Layer).Mods;
        foreach (var e in prompts)
        {
            var own = e.Copies.FirstOrDefault(c => c.Layer.Equals(r.Layer, StringComparison.OrdinalIgnoreCase));
            if (own == null) continue;
            r.Files.Add(e.Display);
            if (!ReferenceEquals(own, e.Winner)) r.Hidden.Add($"{e.Display}: {e.Winner.Layer} wins" + (own.Hash == e.Winner.Hash ? " with an identical copy (it hides the pack's later changes)" : " with its own text"));
        }
        return r;
    }

    /// <summary>The pack's topics and every other prompt on the same topics (reads every prompt's winning text).</summary>
    private static void Compare(SnWorldRulesReport r, SnState st)
    {
        var prompts = st.Entries.Where(e => e.Root == "prompts" && e.Path.EndsWith(".prompt")).ToList();
        // the pack's own copies (its text, whether or not it wins) and every other prompt's winning text
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pack = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var others = new Dictionary<string, (string Layer, HashSet<string> Words)>(StringComparer.OrdinalIgnoreCase);
        // prose only: template code ({{ }}, {% %}) and identifiers (words with "_") say how a prompt renders, not what it rules
        static IEnumerable<string> Prose(string text) => SnPromptAudit.Word.Matches(SnPromptAudit.Block.Replace(SnPromptAudit.Comment.Replace(text, " "), " "))
            .Select(m => m.Value.ToLowerInvariant()).Where(w => !w.Contains('_') && !SnPromptAudit.Stop.Contains(w));
        HashSet<string> WordsOf(string text) => Prose(text).ToHashSet();
        var packCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in prompts)
        {
            var own = e.Copies.FirstOrDefault(c => c.Layer.Equals(r.Layer, StringComparison.OrdinalIgnoreCase));
            if (own != null)
            {
                var text = SnPromptAudit.SafeRead(own);
                pack[e.Display] = WordsOf(text);
                foreach (var w in Prose(text)) packCounts[w] = packCounts.GetValueOrDefault(w) + 1;
                if (!ReferenceEquals(own, e.Winner) && own.Hash != e.Winner.Hash)
                    others[e.Display] = (e.Winner.Layer, WordsOf(SnPromptAudit.SafeRead(e.Winner)));
            }
            else others[e.Display] = (e.Winner.Layer, WordsOf(SnPromptAudit.SafeRead(e.Winner)));
        }

        // distinctive = rare across all prompts (idf), the same measure the prompt audit's overlaps use
        var docFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in pack.Values.Concat(others.Values.Select(o => o.Words)))
            foreach (var w in set) docFreq[w] = docFreq.GetValueOrDefault(w) + 1;
        var nDocs = Math.Max(1, pack.Count + others.Count);
        double Idf(string w) => Math.Log((double)nDocs / docFreq.GetValueOrDefault(w, 1));
        var rareAt = Math.Max(3, nDocs / 50);
        r.Topics = packCounts.Where(kv => docFreq.GetValueOrDefault(kv.Key) <= rareAt * 2)
            .OrderByDescending(kv => kv.Value * Idf(kv.Key)).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(100).Select(kv => kv.Key).ToList();

        // a touch shares one of the pack's topic words at least: rare words in common alone can be a coincidence
        var topics = r.Topics.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, (layer, words)) in others)
        {
            SnWorldTouch? best = null;
            foreach (var (pPath, pWords) in pack)
            {
                var shared = words.Intersect(pWords).Where(w => docFreq[w] <= rareAt).ToList();
                if (shared.Count < 3 || !shared.Any(topics.Contains)) continue;
                var smaller = words.Count <= pWords.Count ? words : pWords;
                var score = shared.Sum(Idf) / Math.Max(1e-9, smaller.Sum(Idf));
                if (score < 0.10 || best != null && score <= best.Score) continue;
                best = new SnWorldTouch(path, layer, Math.Round(score, 2), shared.OrderByDescending(Idf).ThenBy(w => w, StringComparer.Ordinal).Take(10).ToList(), pPath);
            }
            if (best != null) r.Touches.Add(best);
        }
        r.Touches = r.Touches.OrderByDescending(t => t.Score).ThenBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string Summary(SnWorldRulesReport r) => r.Answer?.StartsWith("none", StringComparison.OrdinalIgnoreCase) == true
        ? "world rules: none (your answer)"
        : r.Layer == null
            ? r.How == "ambiguous"
                ? $"world rules: {r.Candidates.Count} layers look like a world-rules pack ({string.Join(", ", r.Candidates.Take(3).Select(c => c.Layer))}) - pin yours: concord skyrimnet world LAYER"
                : "world rules: no world-rules pack among the SkyrimNet layers" + (r.Answer == null ? " (setup.world_rules not answered yet)" : "")
            : $"world rules: {r.Layer} ({r.How}; {r.Files.Count} prompts, {r.Hidden.Count} hidden by another layer); " +
              $"{r.Touches.Count} other prompts talk about the same things -> world-rules.md" + (r.Answer == null ? " (setup.world_rules not answered yet)" : "");

    public static string Render(SnWorldRulesReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# World rules (S8)").AppendLine();
        sb.AppendLine(Summary(r) + ".").AppendLine();
        sb.AppendLine($"Your answer to setup.world_rules: {r.Answer ?? "not asked yet (concord ask status)"}.").AppendLine();
        if (r.Candidates.Count > 0)
        {
            sb.AppendLine("## Layers that look like a world-rules pack");
            foreach (var c in r.Candidates) sb.AppendLine($"- {c.Layer} (score {c.Score}: {c.Why}) from {string.Join(", ", c.Mods)}");
            sb.AppendLine();
        }
        if (r.Layer == null) return sb.ToString();
        sb.AppendLine($"## The pack: {r.Layer} from {string.Join(", ", r.Mods)} ({r.Files.Count} prompts)");
        foreach (var f in r.Files) sb.AppendLine($"- `{f}`");
        if (r.Hidden.Count > 0)
        {
            sb.AppendLine().AppendLine($"## Pack prompts another layer wins ({r.Hidden.Count}) - the pack's text does not render there");
            foreach (var h in r.Hidden) sb.AppendLine($"- {h}");
        }
        sb.AppendLine().AppendLine($"## What the pack is about (its distinctive words)").AppendLine(string.Join(", ", r.Topics));
        sb.AppendLine().AppendLine($"## Other prompts on the same topics ({r.Touches.Count}) - read each against the pack: a repeat, a bend or a contradiction");
        foreach (var g in r.Touches.GroupBy(t => t.Layer).OrderBy(g => g.Key == "skyrimnet.base").ThenByDescending(g => g.Max(t => t.Score)))
        {
            sb.AppendLine().AppendLine($"### {g.Key} ({g.Count()})");
            foreach (var t in g)
                sb.AppendLine($"- {t.Score:0.00} `{t.Path}` ~ `{t.Against}` - shared: {string.Join(", ", t.Shared)}");
        }
        return sb.ToString();
    }
}
