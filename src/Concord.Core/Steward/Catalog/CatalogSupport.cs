using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Concord.Core.Steward.Catalog;

// Concord's own small helpers for the catalogue commands ported from SkySteward (CatalogCommands.cs, CatalogRender.cs).
// SkySteward's versions of these stood in for houseCARL server classes, so they are not ported: Concord never copies
// houseCARL code (DESIGN.md). Same names, so the ported command and render code reads as it did there.

/// <summary>The names the catalogue answers go by, in sentences and in a json answer's <c>tool</c> field.</summary>
internal static class ToolNames
{
    public const string NexusCatalog = "concord catalog";
    public const string NexusFileSearch = "concord catalog search";
}

/// <summary>Runs one catalogue command: a crash inside it becomes one "error:" line, never a stack trace in the answer.</summary>
internal static class Guard
{
    public static async Task<string> Tool(string tool, Func<Task<string>> body, CancellationToken ct)
    {
        try { return await body().ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return $"error: {tool} was stopped before it finished; nothing further was written. Run it again.";
        }
        catch (Exception e) { return Broken(tool, e); }
    }

    public static string Tool(string tool, Func<string> body, CancellationToken ct)
    {
        try { return body(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return $"error: {tool} was stopped before it finished. Run it again.";
        }
        catch (Exception e) { return Broken(tool, e); }
    }

    private static string Broken(string tool, Exception e) =>
        $"error: {tool} failed inside Concord ({e.GetType().Name}: {Flatten(e.Message)}) This is a Concord fault, not bad input: " +
        "run it once more, and report this line if it happens again.";

    /// <summary>One line of at most ~300 characters, ending in a full stop.</summary>
    internal static string Flatten(string message)
    {
        var s = message.Replace("\r", "").Replace("\n", " | ").Trim();
        if (s.Length > 0 && !s.EndsWith('.')) s += ".";
        return s.Length > 300 ? s[..300] + "…" : s;
    }
}

/// <summary>The answer formats: text (the default) or json; a refusal is "error: sentence" as text and
/// <c>{"ok": false, "error": sentence}</c> as json. Whether an answer is a refusal is read from the answer itself
/// (<see cref="IsRefusal"/>), so two commands running at once in the MCP server never share a flag.</summary>
internal static class Wire
{
    internal const string RefusalPrefix = "error: ";

    public static bool WantsJson(string? format, out string? error)
    {
        error = null;
        var f = format?.Trim();
        if (string.IsNullOrEmpty(f) || f.Equals("text", StringComparison.OrdinalIgnoreCase)) return false;
        if (f.Equals("json", StringComparison.OrdinalIgnoreCase)) return true;
        error = $"error: format '{format}' is not one Concord writes; use text (the default) or json.";
        return false;
    }

    internal static string Refuse(bool json, string message)
    {
        if (!json) return message;
        var bare = message.StartsWith(RefusalPrefix, StringComparison.Ordinal) ? message[RefusalPrefix.Length..] : message;
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteBoolean("ok", false);
            w.WriteString("error", bare);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>Is this answer a refusal: an "error:" line, or a json document whose "ok" is false.</summary>
    public static bool IsRefusal(string answer)
    {
        var t = answer.TrimStart();
        if (t.StartsWith(RefusalPrefix, StringComparison.Ordinal)) return true;
        if (!t.StartsWith('{')) return false;
        try
        {
            using var doc = JsonDocument.Parse(t);
            return doc.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False;
        }
        catch (JsonException) { return false; }
    }
}

internal static class Render
{
    /// <summary>One line (line breaks and double spaces gone), cut to n characters with an ellipsis; a cut never splits
    /// a surrogate pair.</summary>
    internal static string OneLine(string s, int n)
    {
        var flat = Regex.Replace(s.Replace('\r', ' ').Replace('\n', ' '), " {2,}", " ").Trim();
        if (flat.Length <= n) return flat;
        var cut = n > 0 && char.IsHighSurrogate(flat[n - 1]) ? n - 1 : n;
        return flat[..cut].TrimEnd() + "…";
    }
}

/// <summary>A Nexus page as a user writes it: the number, or a page link (www.nexusmods.com/GAME/mods/N, also with
/// /games/ before the game, a query or a #tab after it).</summary>
internal static class ModRef
{
    private static readonly Regex Link = new(@"nexusmods\.com/(?:games/)?(?<game>[A-Za-z0-9_\-]+)/mods/(?<id>\d+)", RegexOptions.IgnoreCase);
    private static readonly Regex BareMods = new(@"(?:^|/)mods/(?<id>\d+)", RegexOptions.IgnoreCase);

    /// <summary>(page id, the link's game or null, a sentence when nothing usable was given).</summary>
    internal static (int modId, string? domain, string? error) Parse(string s)
    {
        var text = s.Trim();
        if (int.TryParse(text, out var n)) return n > 0 ? (n, null, null) : (0, null, $"'{text}' is not a Nexus page number (it must be above 0).");
        if (Link.Match(text) is { Success: true } m)
            return int.TryParse(m.Groups["id"].Value, out var id) && id > 0
                ? (id, m.Groups["game"].Value.ToLowerInvariant(), null)
                : (0, null, $"'{m.Groups["id"].Value}' in that link is not a Nexus page number.");
        if (BareMods.Match(text) is { Success: true } b && int.TryParse(b.Groups["id"].Value, out var bid) && bid > 0)
            return (bid, null, null);
        return (0, null, $"no Nexus page number in '{text}'. Give the number (e.g. 12604) or the page link " +
                         "(e.g. https://www.nexusmods.com/skyrimspecialedition/mods/12604).");
    }
}
