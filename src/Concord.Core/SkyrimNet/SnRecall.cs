using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Extract;

namespace Concord.Core.SkyrimNet;

/// <summary>A SkyrimNet setting Concord knows from the build's own dashboard (label, help, default, range): used when the
/// config file carries no comment and config\defaults_manifest.json does not list it yet (SkyrimNet writes both on the
/// first launch of a new build). File "*" = any of SkyrimNet's own config files (the base TTS settings sit in every
/// provider's file). Question: the bank question whose answer alone decides it (taste: never a default).</summary>
public sealed record SnKnownKey(string File, string Key, string Label, string Help, string Default, double? Min, double? Max,
    string Since, string? Question = null);

public sealed record SnRecallValue(string Key, string Label, string? Value, string Default, bool InFile);

/// <summary>Decision gate evidence from SkyrimNet.log: how many player lines it judged, by outcome, and how long it took.</summary>
public sealed record SnGateLog(int Runs, Dictionary<string, int> Outcomes, int AverageMs, int MaxMs, int NoRoute);

/// <summary>SkyrimNet 0.28 rc3's memory recall and audio changes (checked against beta28-rc3's DLL, dashboard and base
/// prompts): the Decision Gate (a decisions model picks which memory the player's line is about), the Player Input
/// Memory Floor, Related Player Input Memories / Related Memory Cut, Record Recall Debug, Stream Audio, `*` in carry-over
/// audio tags, the decisions route and the Fateless provider.</summary>
public sealed class SnRecallReport
{
    /// <summary>The installed SkyrimNet has the Decision Gate: its own content carries decisions\memory_recall_gate.prompt.</summary>
    public bool GateBuild { get; set; }
    /// <summary>on | off | not set (Memory.yaml lacks the key: SkyrimNet's default, off).</summary>
    public string Gate { get; set; } = "not set";
    /// <summary>The model of the decisions variant (OpenRouter.yaml), or null when none is named.</summary>
    public string? DecisionsModel { get; set; }
    public List<SnRecallValue> Values { get; set; } = [];
    /// <summary>Agents (OpenRouter variants) whose model is a Fateless model (fateless/...).</summary>
    public List<string> Fateless { get; set; } = [];
    /// <summary>Carry-over audio tag files that use `*`: "file (layer): tags".</summary>
    public List<string> Wildcards { get; set; } = [];
    public List<SnRefProblem> Prompts { get; set; } = [];
    public SnGateLog? Log { get; set; }
    public List<string> Warnings { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

public static class SnRecall
{
    public const string GateQuestion = "ai.decision_gate";
    public const string GatePrompt = "decisions/memory_recall_gate.prompt";
    private const string Cfg = SnContent.Root + "config/";
    private const string Rc3 = "0.28 rc3";
    public const string GateKey = "memory_retrieval.decision_gate.enabled";
    public const string DebugKey = "memory_retrieval.debug_recall_log";

    /// <summary>rc3's new settings, from its dashboard (labels, help, defaults, slider ranges) - the DLL's own table names
    /// the keys. Memory.yaml holds memory_retrieval.*; stream_audio is a base TTS setting of every provider's file.</summary>
    public static readonly SnKnownKey[] Known =
    [
        new("memory.yaml", "memory_retrieval.line_memory_floor", "Player Input Memory Floor",
            "When you speak to an NPC, the memory nearest what you said stays in the prompt even below the other thresholds, as long as its similarity is at least this. 0 keeps it always. Lower risks a stray memory on small talk; higher risks missing the one you asked about. (Release notes: 15% for Russian.)",
            "0.3", 0, 1, Rc3),
        new("memory.yaml", "memory_retrieval.line_related_memories", "Related Player Input Memories",
            "After the memory kept for what you said, up to this many of the memories closest to it follow it in the prompt, so an NPC asked about the start of a matter also sees how it went on. 0 adds none. About half of these are unrelated; they rarely show in replies.",
            "2", 0, 5, Rc3),
        new("memory.yaml", "memory_retrieval.line_related_cut", "Related Memory Cut",
            "A related memory follows the memory kept for what you said only when its similarity to that memory is at least this. Lower finds more of the matter and more unrelated memories with it.",
            "0.75", 0, 1, Rc3),
        new("memory.yaml", GateKey, "Decision Gate",
            "Let the decision model pick which memory the player's line is about, and which others are about the same matter, from the nearest memories to the line and to the recent conversation. Needs a decisions route (OpenRouter key); without one, or when the model finds no fit, recall runs as before. One decision request per player line (release notes: +0.2-0.4 s).",
            "false", null, null, Rc3, GateQuestion),
        new("memory.yaml", "memory_retrieval.decision_gate.min_probability", "Min Probability",
            "Recall a memory when the probability that some offered memory applies is at least this. Lower recalls more, with more misses.",
            "0.7", 0, 1, Rc3),
        new("memory.yaml", "memory_retrieval.decision_gate.candidates_per_search", "Candidates Per Search",
            "How many of the nearest memories each search offers the decision model: the player's line and the recent conversation each contribute this many.",
            "5", 1, 20, Rc3),
        new("memory.yaml", "memory_retrieval.decision_gate.max_picks", "Max Picks",
            "Memories recalled per line: the likeliest, plus others with at least half its probability, up to this many.",
            "1", 1, 5, Rc3),
        new("memory.yaml", "memory_retrieval.decision_gate.support_min_probability", "Support Min Probability",
            "The same request also asks, for each offered memory, whether it is about the matter the line raises, its later outcome included. Add a memory when that yes probability is at least this.",
            "0.5", 0, 1, Rc3),
        new("memory.yaml", "memory_retrieval.decision_gate.support_max_picks", "Support Picks",
            "How many same-matter memories may be added beside the picks, likeliest first. 0 asks no support question.",
            "2", 0, 5, Rc3),
        new("memory.yaml", "memory_retrieval.decision_gate.timeout_ms", "Decision Timeout",
            "How long the reply waits for the decision (ms) before recall falls back to the plain search.",
            "3000", 200, 10000, Rc3),
        new("memory.yaml", DebugKey, "Record Recall Debug",
            "Record every player turn's memory recall (both searches' candidates and scores, the decision gate's rankings, pool and answer, the memories that entered the prompt) to logs/recall_debug.jsonl and the Recall Debug page. For testing; off in normal play.",
            "false", null, null, Rc3),
        new("*", "stream_audio", "Stream Audio",
            "Start playing a line while it is still being generated, instead of after the whole line is ready. Only for providers that stream (ElevenLabs with a PCM output format, Pocket TTS).",
            "true", null, null, Rc3),
        new("*", "voice_fallback.enabled", "Enable Voice Fallback",
            "Fall back to backup voices when the requested voice fails. Release notes rc3: off now only skips the race/gender and default fallback voices.",
            "", null, null, Rc3),
    ];

    /// <summary>The known entry for a SkyrimNet config file's key (file name lowercase, as the Data path has it).</summary>
    public static SnKnownKey? Find(string file, string key) =>
        Known.FirstOrDefault(k => k.File.Equals(file, StringComparison.OrdinalIgnoreCase) && k.Key == key) ??
        Known.FirstOrDefault(k => k.File == "*" && k.Key == key);

    /// <summary>Row ids (config:...#key) whose value only the user's answer to a question decides -> the question.</summary>
    public static string? QuestionFor(string rowId)
    {
        var hash = rowId.LastIndexOf('#');
        if (hash < 0 || !rowId.StartsWith("config:" + Cfg, StringComparison.OrdinalIgnoreCase)) return null;
        var file = rowId[("config:" + Cfg).Length..hash];
        return Find(file, rowId[(hash + 1)..])?.Question;
    }

    /// <summary>The installed SkyrimNet has rc3's Decision Gate: its own content ships the gate's decision template. The
    /// DLL has no version resource, so the content decides (like turn-taking).</summary>
    public static bool HasDecisionGate(SnState st) =>
        st.Entries.FirstOrDefault(e => e.Root == "prompts" && e.Path == GatePrompt) is { } e &&
        e.Copies.Any(c => c.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase));

    /// <summary>What code decides for rc3's settings (decide auto): Record Recall Debug off for play (rule B14 - the
    /// dashboard says "for testing"); the Decision Gate from your answer only (no answer: undecided, the question waits).
    /// The value is the file's own literal spelling of true / false.</summary>
    public static SettingDecision? Decide(SettingRow r, IReadOnlyDictionary<string, Answer> answers)
    {
        if (r.Source != "config" || r.Key == null || r.File == null || !r.File.StartsWith(Cfg, StringComparison.OrdinalIgnoreCase)) return null;
        var file = r.File[Cfg.Length..];
        if (Find(file, r.Key) is not { File: "memory.yaml" } k) return null;
        if (k.Key == DebugKey)
            return new SettingDecision
            {
                Id = r.Id, Value = Literal(r, false), Source = "rule:B14", Strength = "suggested",
                Reason = "code: Record Recall Debug writes logs/recall_debug.jsonl on every player turn - SkyrimNet's own help says for testing, off in normal play (rule B14)",
            };
        if (k.Question is { } q && answers.GetValueOrDefault(q) is { } a && GateAnswer(a.Value) is { } on)
            return new SettingDecision
            {
                Id = r.Id, Value = Literal(r, on), Source = "answer:" + q, Strength = "required",
                Reason = $"code: your answer to {q} ('{a.Value}')",
            };
        return null;
    }

    /// <summary>on / off from an answer to the gate question: its option text starts with "on" or "off".</summary>
    public static bool? GateAnswer(string answer)
    {
        var a = answer.Trim().ToLowerInvariant();
        return a.StartsWith("on") || a is "yes" or "true" ? true : a.StartsWith("off") || a is "no" or "false" ? false : null;
    }

    private static string Literal(SettingRow r, bool on)
    {
        var have = (r.Live ?? r.Default ?? "false").Trim();
        var word = on ? "true" : "false";
        return have.Length > 0 && have.All(c => !char.IsLetter(c) || char.IsUpper(c)) && have.Any(char.IsLetter) ? word.ToUpperInvariant()
            : have.Length > 0 && char.IsUpper(have[0]) ? char.ToUpperInvariant(word[0]) + word[1..] : word;
    }

    /// <summary>Prompt problems of an override of the gate's template (called by SnPromptAudit for every override of a base
    /// prompt): the game asks the `memory` choice question and, with Support Picks above 0, one support_m&lt;n&gt; question per
    /// offered memory; an override without them makes every gated recall fail back to the plain search.</summary>
    internal static void GatePromptProblems(SnPromptReport r, string path, string display, string layer, string baseCode, string winnerCode)
    {
        if (path != GatePrompt) return;
        if (MemoryQuestion.IsMatch(baseCode) && !MemoryQuestion.IsMatch(winnerCode))
            r.Problems.Add(new SnRefProblem(display, layer, "drops-gate-question",
                "SkyrimNet's copy declares the `memory` choice question the Decision Gate asks; this override does not - every gated recall fails and falls back to the plain search"));
        else if (baseCode.Contains("decision_memories") && !winnerCode.Contains("decision_memories"))
            r.Problems.Add(new SnRefProblem(display, layer, "drops-gate-question",
                "SkyrimNet's copy lists the offered memories (decision_memories) as the question's options; this override does not - the model has no memory to pick"));
        if (SupportQuestion.IsMatch(baseCode) && !SupportQuestion.IsMatch(winnerCode))
            r.Problems.Add(new SnRefProblem(display, layer, "drops-gate-support",
                "SkyrimNet's copy asks a support_<memory> question per offered memory; this override does not - Support Picks adds nothing"));
    }

    public static readonly string[] PromptKinds = ["drops-gate-question", "drops-gate-support"];
    private static readonly Regex MemoryQuestion = new(@"\[\s*question\s+memory\s+choice\s*\]", RegexOptions.Compiled);
    private static readonly Regex SupportQuestion = new(@"\[\s*question\s+support_", RegexOptions.Compiled);

    public static SnRecallReport Run(Vfs.VirtualData v, SnState st, SnPromptReport pr, IReadOnlyList<SettingRow> settings, SnLog? log)
    {
        var r = new SnRecallReport { GateBuild = HasDecisionGate(st) };
        string? Live(string file, string key) =>
            settings.FirstOrDefault(s => s.Source == "config" && s.Key == key && (s.File ?? "").EndsWith("/config/" + file, StringComparison.OrdinalIgnoreCase)) is { } row
                ? row.Live ?? row.Default : null;

        foreach (var k in Known.Where(k => k.File == "memory.yaml"))
        {
            var live = Live(k.File, k.Key);
            r.Values.Add(new SnRecallValue(k.Key, k.Label, live, k.Default, live != null));
        }
        var gate = Live("memory.yaml", GateKey);
        r.Gate = gate == null ? "not set" : SettingDecisions.Bool(gate) == true ? "on" : "off";

        // the decisions route and Fateless models, from OpenRouter.yaml's agents
        foreach (var row in settings.Where(x => (x.File ?? "").EndsWith("config/openrouter.yaml", StringComparison.OrdinalIgnoreCase) && x.Key != null))
        {
            var m = Regex.Match(row.Key!, @"^openrouter\.(?:variants\.(?<a>[^.]+)\.)?model_name$");
            if (!m.Success || string.IsNullOrWhiteSpace(row.Live)) continue;
            var agent = m.Groups["a"].Success ? m.Groups["a"].Value : "default";
            if (agent == "decisions") r.DecisionsModel = row.Live.Trim();
            if (row.Live.Split(',').Any(x => x.Trim().StartsWith("fateless/", StringComparison.OrdinalIgnoreCase))) r.Fateless.Add($"{agent}: {row.Live.Trim()}");
        }

        r.Prompts = pr.Problems.Where(p => PromptKinds.Contains(p.Kind)).ToList();
        r.Wildcards = WildcardTags(v, out var bare);
        r.Log = log == null ? null : GateLog(log);

        // findings
        if (!r.GateBuild)
            r.Notes.Add("the installed SkyrimNet has no Decision Gate (before 0.28 rc3): these checks apply after the update");
        else if (r.Values.All(x => !x.InFile))
            r.Notes.Add("Memory.yaml has none of rc3's recall settings yet: SkyrimNet writes them with its defaults on the first launch of rc3 - run the audit again after it; until then the defaults below apply");
        if (r.GateBuild && r.Gate != "on")
            r.Notes.Add($"Decision Gate: {r.Gate} (SkyrimNet's default is off) - whether to turn it on is your taste: question {GateQuestion} (concord_ask); decide auto sets it from your answer only");
        if (r.Gate == "on")
        {
            if (r.DecisionsModel == null)
                r.Warnings.Add("Decision Gate is on, but OpenRouter.yaml names no model for the decisions agent (variants.decisions.model_name): unless a provider with the Decisions API style is set up in the dashboard (AI > Models; Concord cannot see it), every player line falls back to the plain search");
            r.Notes.Add($"Decision Gate on: one decision request per player line{(r.DecisionsModel != null ? $" to {r.DecisionsModel}" : "")} (release notes: +0.2-0.4 s per line; the reply waits up to timeout_ms {Live("memory.yaml", "memory_retrieval.decision_gate.timeout_ms") ?? "3000"}) - see usage.md for the cost per call");
            r.Notes.Add("Decision Gate on: release notes say it replaces the Player Input Memory Floor while on; the floor still applies when the gate falls back (no route, no fit, timeout)");
        }
        if (Live("memory.yaml", DebugKey) is { } dbg && SettingDecisions.Bool(dbg) == true)
            r.Warnings.Add("Record Recall Debug is on: logs/recall_debug.jsonl grows on every player turn (for testing) - decide auto turns it off for play (rule B14)");
        if (r.Log is { NoRoute: > 0 } nl)
            r.Warnings.Add($"SkyrimNet.log: {nl.NoRoute} decision request(s) found no decisions route and used the chat prompt instead");
        StreamAudio(v, r);
        if (bare.Count > 0)
            r.Warnings.Add($"a bare `*` carry-over tag carries every audio tag over: {string.Join(", ", bare)}");
        if (!r.GateBuild && r.Wildcards.Count > 0)
            r.Warnings.Add("carry-over audio tags with `*` need SkyrimNet 0.28 rc3+: before it the `*` is taken literally and the tag never matches");
        if (r.Fateless.Count > 0)
            r.Notes.Add($"Fateless models (fateless.ai, part of its subscription) are in use: {string.Join("; ", r.Fateless)} - reported only; Concord never switches providers");
        return r;
    }

    /// <summary>Stream Audio needs a PCM output format on ElevenLabs (its dashboard and DLL say so); both default to on /
    /// pcm_16000 when the file does not set them.</summary>
    private static void StreamAudio(Vfs.VirtualData v, SnRecallReport r)
    {
        if (v.Winner(Cfg + "elevenlabs.yaml") is not { } w) return;
        List<ConfigKey> keys;
        try { keys = ConfigExtractor.Keys(".yaml", ExtractContext.ReadText(w)); }
        catch (Exception) { return; }
        var stream = keys.FirstOrDefault(k => k.Key == "stream_audio")?.Value ?? "true";
        var format = keys.FirstOrDefault(k => k.Key == "output_format")?.Value.Trim().Trim('"') ?? "pcm_16000";
        if (SettingDecisions.Bool(stream) == true && !format.StartsWith("pcm_", StringComparison.OrdinalIgnoreCase))
            r.Warnings.Add($"ElevenLabs Stream Audio is on, but output_format is {format}: ElevenLabs streams only PCM formats (pcm_16000 ... pcm_44100), so lines still play after they are whole");
    }

    /// <summary>Carry-over audio tag records (`kind: carry_audio_tags`) anywhere under SkyrimNet's folder whose tags use `*`.</summary>
    public static List<string> WildcardTags(Vfs.VirtualData v, out List<string> bare)
    {
        var found = new List<string>();
        bare = [];
        foreach (var (key, provs) in v.Files.Where(kv => kv.Key.StartsWith(SnContent.Root) && kv.Key.EndsWith(".yaml") && kv.Key.Contains("/config/") &&
                                                         !kv.Key.Contains("/saves/")))
        {
            var w = provs[^1];
            string text;
            try { text = ExtractContext.ReadText(w); }
            catch (Exception) { continue; }
            if (!CarryKind.IsMatch(text)) continue;
            var tags = TagItem.Matches(text).Select(m => m.Groups[1].Value.Trim().Trim('"', '\'')).Where(t => t.Contains('*')).ToList();
            if (tags.Count == 0) continue;
            var where = $"{key[SnContent.Root.Length..]} ({w.Layer})";
            found.Add($"{where}: {string.Join(", ", tags)}");
            if (tags.Any(t => t.Trim('*').Length == 0)) bare.Add(where);
        }
        return found.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly Regex CarryKind = new(@"(?m)^kind:\s*[""']?carry_audio_tags[""']?\s*$", RegexOptions.Compiled);
    private static readonly Regex TagItem = new(@"(?m)^\s*-\s*(.+?)\s*(?:#.*)?$", RegexOptions.Compiled);

    private static SnGateLog GateLog(SnLog log) =>
        new(log.GateRuns, log.GateOutcomes, log.GateRuns == 0 ? 0 : (int)(log.GateMsTotal / log.GateRuns), log.GateMsMax, log.NoDecisionsRoute);

    public static string Summary(SnRecallReport r) =>
        $"recall: {(r.GateBuild ? "0.28 rc3 (Decision Gate)" : "no Decision Gate yet")}; gate {r.Gate}" +
        $"{(r.Gate == "on" ? $", decisions model {r.DecisionsModel ?? "none named"}" : "")}; {r.Warnings.Count} warnings, " +
        $"{r.Prompts.Count} gate prompt problems, {r.Wildcards.Count} carry-tag files with `*`" +
        $"{(r.Log is { Runs: > 0 } l ? $", {l.Runs} gated lines in the last session (avg {l.AverageMs} ms)" : "")} -> recall.md";

    public static string Render(SnRecallReport r)
    {
        var sb = new StringBuilder("# SkyrimNet memory recall and audio (0.28 rc3)\n\n");
        sb.AppendLine(r.GateBuild
            ? "Installed: the base content ships decisions/memory_recall_gate.prompt - rc3's Decision Gate is available.\n"
            : "Installed: no Decision Gate yet (SkyrimNet before 0.28 rc3). Listed for the update.\n");
        sb.AppendLine("What changed in rc3: the memory nearest the player's line stays in the prompt above the Player Input Memory Floor, " +
                      "with up to Related Player Input Memories more above the Related Memory Cut; an optional Decision Gate lets a decisions " +
                      "model pick the memory instead (one request per player line, with fallback to the plain search); Record Recall Debug " +
                      "logs every recall to logs/recall_debug.jsonl; ElevenLabs can stream audio (PCM formats only); `*` works in carry-over " +
                      "audio tags; voice fallback off now only skips the race/gender and default voices; SkyrimNet.pdb is no longer shipped " +
                      "(crash logs show SkyrimNet.dll+offset only - `concord crashes` reads them the same way).\n");
        foreach (var n in r.Notes) sb.AppendLine($"- {n}");
        if (r.Notes.Count > 0) sb.AppendLine();
        Section(sb, "Warnings", r.Warnings);
        Section(sb, "Memory.yaml recall settings", r.Values.Select(x =>
            $"{x.Label} `{x.Key}` = {(x.Value ?? x.Default)}{(!x.InFile ? " (not in the file: the default)" : Same(x.Value, x.Default) ? " (default)" : $" (default {x.Default})")}"));
        Section(sb, "Decision Gate route", [$"gate: {r.Gate}", $"decisions model (OpenRouter.yaml variants.decisions): {r.DecisionsModel ?? "none named"}"]);
        Section(sb, "Gate template overrides", r.Prompts.Select(p => $"{p.Path} ({p.Layer}, {p.Kind}): {p.Detail}"));
        Section(sb, "Carry-over audio tags with `*`", r.Wildcards);
        Section(sb, "Fateless models", r.Fateless);
        if (r.Log is { } l)
            Section(sb, "Decision gate in the last session (SkyrimNet.log)", l.Runs == 0 && l.NoRoute == 0 ? [] :
                [$"{l.Runs} gated lines, average {l.AverageMs} ms, longest {l.MaxMs} ms",
                 $"outcomes: {(l.Outcomes.Count == 0 ? "-" : string.Join(", ", l.Outcomes.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")))}",
                 $"no decisions route: {l.NoRoute}"]);
        return sb.ToString();
    }

    private static bool Same(string? a, string b) =>
        a != null && (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            ? Math.Abs(x - y) < 1e-6 : a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase));

    private static void Section(StringBuilder sb, string title, IEnumerable<string> lines)
    {
        var l = lines.ToList();
        sb.AppendLine($"## {title} ({l.Count})\n");
        foreach (var x in l) sb.AppendLine($"- {x}");
        if (l.Count == 0) sb.AppendLine("- none");
        sb.AppendLine();
    }
}
