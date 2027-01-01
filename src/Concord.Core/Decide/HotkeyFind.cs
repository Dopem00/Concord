using System.Text;
using System.Text.Json.Nodes;

namespace Concord.Core.Decide;

/// <summary>Looks keys up in the hotkey summary (Hotkeys.Summary): by verdict, by mod, name or key. The command line and the
/// Hotkeys page follow the same rules (web/full/hotkeys/keys.js, matches).</summary>
public static class HotkeyFind
{
    /// <summary>The rows of "all" and "more" that fit. text = a part of the mod, the name or the setting, or exactly a key
    /// ("F7", "Num 8", "65").</summary>
    public static List<JsonObject> Rows(JsonObject summary, string? verdict, string? text)
    {
        var words = text?.Trim();
        var code = CodeOf(words);
        // "F1" is the key F1, not every name with "f1" in it; "10" stays both
        return new[] { "all", "more" }.SelectMany(k => (summary[k] as JsonArray ?? []).OfType<JsonObject>())
            .Where(r => verdict == null || Text(r, "verdict") == verdict)
            .Where(r => string.IsNullOrEmpty(words) || code != null && (r["code"]?.GetValue<int>() ?? 0) == code ||
                code == null && new[] { "mod", "label", "where", "setting", "key_name", "pending" }.Any(k => Text(r, k)?.Contains(words, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();
    }

    private static int? CodeOf(string? words) => string.IsNullOrEmpty(words) ? null : Hotkeys.ParseKey(words) ?? (words.Length > 1 ? Hotkeys.ParseCode(words) : null);

    /// <summary>What to say when nothing fits: a key nobody uses is free. null = the words are no key.</summary>
    public static string? Free(JsonObject summary, string text)
    {
        if (CodeOf(text.Trim()) is not { } code || Rows(summary, null, text).Count > 0) return null;
        var free = (summary["free_keys"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(k => k["code"]?.GetValue<int>() == code);
        return $"{Hotkeys.Name(code)} ({code}): no mod Concord can read uses it.{(free != null && Text(free, "game") is { } g ? $" The game itself uses it for {g}." : "")}";
    }

    /// <summary>One key in two lines: what it is, then how to change it.</summary>
    public static string Line(JsonObject r)
    {
        var name = Text(r, "key_name") ?? "";
        var code = r["code"]?.GetValue<int>();
        var key = code == null || name.StartsWith("key ", StringComparison.Ordinal) ? name : $"{name} ({code})";
        return $"{key}{(Text(r, "pending") is { } p ? $" -> {p}" : "")}  {Text(r, "mod")}: {Text(r, "label")}  [{Text(r, "verdict_name")}]\n" +
            $"    {Text(r, "verdict_why")} {Text(r, "verdict_do")}\n    `{Text(r, "setting")}`";
    }

    /// <summary>The part of hotkeys.md about the verdicts: how many keys each has, and what it means.</summary>
    public static string Counts(JsonObject summary)
    {
        var sb = new StringBuilder("## How the keys can be changed\n");
        foreach (var v in (summary["verdicts"] as JsonArray ?? []).OfType<JsonObject>())
            sb.Append($"- {Text(v, "name")}: {v["bindings"]} of {summary["bindings"]} keys in use{((int?)v["more"] > 0 ? $", {v["more"]} more without a known key" : "")} (concord hotkeys --verdict {HotkeyVerdict.Word(Text(v, "id"))})\n");
        if ((int?)summary["not_known"] is > 0 and var n) sb.Append($"{n} keys exist whose number is only in the save game or in a script. Concord cannot say which key they are on.\n");
        return sb.Append("Look one up: concord hotkeys --find MOD or KEY\n").ToString();
    }

    private static string? Text(JsonObject r, string k) => r[k]?.ToString();
}
