using System.Text;
using Concord.Core.Decide;

namespace Concord.Core.SkyrimNet;

/// <summary>A config value that SkyrimNet no longer reads.</summary>
public sealed record SnStaleSetting(string File, string Key, string Value, string Layer, string Since, string Instead);

/// <summary>A Conversation.yaml setting: its value and SkyrimNet's default (null when the defaults manifest lacks it).</summary>
public sealed record SnConversationValue(string Key, string Value, string? Default);

/// <summary>SkyrimNet 0.28's turn-taking (checked against beta28-rc2): one scheduler gives each reason to speak (player
/// speech, directed lines, urgent events, reactions, NPC replies) a turn; lines that arrive together are merged into one
/// turn (`speech_turn` in the prompt); Conversation.yaml sets how far NPC banter chains, how long each kind may wait, and
/// when an urgent line replaces one still being generated. speech.postPlayerInteractionCooldownSeconds is gone, and
/// "_skyrimnet" in event data is reserved (stripped). What the audit checks: settings that are no longer read, prompt
/// overrides that drop the speech_turn block, scripts that send the reserved key, and the Conversation.yaml values.</summary>
public sealed class SnTurnReport
{
    public bool TurnTaking { get; set; }
    public List<SnStaleSetting> Stale { get; set; } = [];
    public List<SnConversationValue> Conversation { get; set; } = [];
    public List<SnRefProblem> Prompts { get; set; } = [];
    /// <summary>Mod -> scripts that send events naming "_skyrimnet".</summary>
    public Dictionary<string, List<string>> ReservedKey { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Notes { get; set; } = [];
}

public static class SnTurnTaking
{
    public static readonly string[] PromptKinds = ["drops-speech-turn", "drops-render"];

    public static SnTurnReport Run(Vfs.VirtualData v, SnState st, SnPromptReport pr, IEnumerable<SettingRow> settings,
        IReadOnlyDictionary<string, Extract.ModCatalog> catalogs)
    {
        var r = new SnTurnReport { TurnTaking = SnSettings.HasTurnTaking(st) };
        r.Stale = SnSettings.Stale(v, st).Select(x => new SnStaleSetting(x.File, x.Key, x.Value, x.Layer, x.Since, x.Instead)).ToList();
        r.Conversation = settings.Where(s => s.File?.EndsWith("/conversation.yaml", StringComparison.OrdinalIgnoreCase) == true)
            .Select(s => new SnConversationValue(s.Key ?? s.Label, s.Live ?? s.Default ?? "", s.Default)).OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
        r.Prompts = pr.Problems.Where(p => PromptKinds.Contains(p.Kind)).ToList();
        foreach (var (mod, cat) in catalogs)
            if (cat.SkyrimNet.ReservedKeyScripts.Count > 0) r.ReservedKey[mod] = cat.SkyrimNet.ReservedKeyScripts.Order(StringComparer.OrdinalIgnoreCase).ToList();

        if (!r.TurnTaking)
            r.Notes.Add("the installed SkyrimNet has no turn-taking (before 0.28): these checks apply after the update");
        else if (r.Conversation.Count == 0)
            r.Notes.Add("no Conversation.yaml yet: SkyrimNet writes it with its defaults on the first launch of 0.28 - run the audit again after it");
        foreach (var c in r.Conversation.Where(c => c.Default != null && c.Value != c.Default))
            if (c.Key.EndsWith("max_chain_depth") && double.TryParse(c.Value, System.Globalization.CultureInfo.InvariantCulture, out var d) &&
                double.TryParse(c.Default, System.Globalization.CultureInfo.InvariantCulture, out var dd) && d > dd)
                r.Notes.Add($"max_chain_depth {c.Value} (default {c.Default}): every extra link of NPC banter is one more model call - see usage.md for the cost per call");
        return r;
    }

    public static string Summary(SnTurnReport r) =>
        $"turn-taking: {(r.TurnTaking ? "0.28" : "not installed")}; {r.Stale.Count} settings no longer read, " +
        $"{r.Prompts.Count(p => p.Kind == "drops-speech-turn")} overrides without speech_turn, {r.Prompts.Count(p => p.Kind == "drops-render")} dropped renders, " +
        $"{r.ReservedKey.Values.Sum(x => x.Count)} scripts sending the reserved _skyrimnet key, {r.Conversation.Count} Conversation.yaml settings -> turns.md";

    public static string Render(SnTurnReport r)
    {
        var sb = new StringBuilder("# SkyrimNet turn-taking (0.28)\n\n");
        sb.AppendLine(r.TurnTaking
            ? "Installed: the base content renders `speech_turn` - 0.28's turn-taking scheduler is in use.\n"
            : "Installed: no turn-taking yet (SkyrimNet before 0.28). Listed for the update.\n");
        sb.AppendLine("What changed in 0.28: each reason to speak waits for its turn (player speech, directed lines, urgent events, " +
                      "reactions, NPC replies, each with its own ttl_seconds); lines that arrive together are merged into one turn and the " +
                      "prompt sees the others in `speech_turn`; trigger Direct Narration is urgent, deduplicated per trigger and no longer " +
                      "counts as player speech; `_skyrimnet` in event data is reserved and stripped; speech.postPlayerInteractionCooldownSeconds " +
                      "was removed (Conversation.yaml replaces it).\n");
        foreach (var n in r.Notes) sb.AppendLine($"- {n}");
        if (r.Notes.Count > 0) sb.AppendLine();
        Section(sb, "Settings SkyrimNet no longer reads", r.Stale.Select(s => $"{s.File} `{s.Key}` = {s.Value} ({s.Layer}): removed in {s.Since}; instead {s.Instead} - the delivery removes it (deliver build)"));
        Section(sb, "Prompt overrides that lose turn-taking", r.Prompts.Select(p => $"{p.Path} ({p.Layer}, {p.Kind}): {p.Detail}"));
        Section(sb, "Scripts that send the reserved `_skyrimnet` key", r.ReservedKey.Select(kv => $"{kv.Key}: {string.Join(", ", kv.Value)} - SkyrimNet strips that key from event data; the mod must use another name"));
        Section(sb, "Conversation.yaml", r.Conversation.Select(c => $"`{c.Key}` = {c.Value}{(c.Default == null ? "" : c.Value == c.Default ? " (default)" : $" (default {c.Default})")}"));
        return sb.ToString();
    }

    private static void Section(StringBuilder sb, string title, IEnumerable<string> lines)
    {
        var l = lines.ToList();
        sb.AppendLine($"## {title} ({l.Count})\n");
        foreach (var x in l) sb.AppendLine($"- {x}");
        if (l.Count == 0) sb.AppendLine("- none");
        sb.AppendLine();
    }
}
