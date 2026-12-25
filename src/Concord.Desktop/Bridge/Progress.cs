using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Concord.Desktop.Bridge;

/// <summary>One progress reading of a step: done of total items, seconds since the step began; Part: the part of the step
/// the count belongs to ("fingerprinting mods", "Nexus page facts"; null when the line names none). The page starts its
/// count and its time estimate again when the part changes. EtaS: the part's own estimate in seconds when it gives one
/// (the plugin check: parts side by side), which the page counts down instead of its own.</summary>
public sealed record ProgressLine(string Step, long Done, long? Total, double? ElapsedS, string? Part = null, double? EtaS = null);

/// <summary>Reads progress from a line of Concord's output. M3: one JSON object per line on stderr,
/// {"step":"records","done":660,"total":1031,"elapsed_s":44.0}. Until M3, the run log's own lines, which stderr carries
/// too: "[  44.0s] records: 660/1031 plugins" and "fingerprinted 1000/1248 mods" (DESIGN 7: a regex, fragile, kept only
/// as the fallback).</summary>
public static partial class Progress
{
    [GeneratedRegex(@"^\[\s*(?<s>\d+(?:\.\d+)?)s\]\s+(?<step>[a-z][a-z0-9 -]*?):\s+(?<done>\d+)/(?<total>\d+)\b")]
    private static partial Regex LogLine();

    [GeneratedRegex(@"^(?:\[\s*(?<s>\d+(?:\.\d+)?)s\]\s+)?(?<step>fingerprinted)\s+(?<done>\d+)/(?<total>\d+)\s+mods\b")]
    private static partial Regex Fingerprinted();

    public static ProgressLine? Parse(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('{') && t.EndsWith('}')) return ParseJson(t);
        var m = LogLine().Match(t);
        if (!m.Success) m = Fingerprinted().Match(t);
        if (!m.Success) return null;
        return new ProgressLine(m.Groups["step"].Value.Trim(), long.Parse(m.Groups["done"].Value, CultureInfo.InvariantCulture),
            long.Parse(m.Groups["total"].Value, CultureInfo.InvariantCulture),
            m.Groups["s"].Success ? double.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) : null);
    }

    /// <summary>True for an M3 JSON line (an object on one line).</summary>
    public static bool IsJsonLine(string line)
    {
        var t = line.Trim();
        return t.StartsWith('{') && t.EndsWith('}');
    }

    /// <summary>The run log's text an M3 JSON line carries ("line"), or null for a counted reading or a start / end event.</summary>
    public static string? TextOf(string line)
    {
        try
        {
            using var d = JsonDocument.Parse(line.Trim());
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.String
                ? l.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The "error" key of an M3 end event ({"event":"end","exit":1,"error":"no-saves"}), or null.</summary>
    public static string? ErrorKeyOf(string line)
    {
        try
        {
            using var d = JsonDocument.Parse(line.Trim());
            var r = d.RootElement;
            return r.ValueKind == JsonValueKind.Object && r.TryGetProperty("event", out var ev) && ev.ValueKind == JsonValueKind.String &&
                   ev.GetString() == "end" && r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String
                ? e.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static ProgressLine? ParseJson(string t)
    {
        try
        {
            using var d = JsonDocument.Parse(t);
            var r = d.RootElement;
            if (!r.TryGetProperty("step", out var step) || step.ValueKind != JsonValueKind.String) return null;
            if (!r.TryGetProperty("done", out var done) || done.ValueKind != JsonValueKind.Number) return null;
            long? total = r.TryGetProperty("total", out var tt) && tt.ValueKind == JsonValueKind.Number ? tt.GetInt64() : null;
            double? el = r.TryGetProperty("elapsed_s", out var e) && e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;
            string? part = r.TryGetProperty("part", out var pt) && pt.ValueKind == JsonValueKind.String ? pt.GetString()
                : r.TryGetProperty("what", out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() : null;
            double? eta = r.TryGetProperty("eta_s", out var et) && et.ValueKind == JsonValueKind.Number ? et.GetDouble() : null;
            return new ProgressLine(step.GetString()!, done.GetInt64(), total, el, part, eta);
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>How a run ended, in the words the page maps to plain sentences (DESIGN 4.7).</summary>
public static class Outcome
{
    public const string Ok = "ok";
    public const string Warnings = "warnings";   // exit 2: finished, something to look at (setup: blocked)
    public const string Failed = "failed";
    public const string Busy = "busy";           // exit 3 (M16), or today the lock timeout's message with exit 1
    public const string Stopped = "stopped";     // the user pressed Stop and it ended by itself (M15); exit 4 = stopped by the cancel file
    public const string Killed = "killed";       // the user pressed Stop and the tree was ended after the wait

    /// <summary>Concord's own error lines the window knows, each a key the page has a sentence for (DESIGN 4.7). First
    /// match wins; the line itself stays under Technical detail.</summary>
    private static readonly (string Key, string Text)[] Known =
    [
        ("busy", "another Concord command has been writing this workspace"),
        ("no-instance", "--instance DIR is required"),
        ("profile-not-selected", "houseCARL reads the profile MO2 has selected"),
        // before the line they come in: slow or ended says nothing about which Mod Organizer it reads (firstday023 F18)
        ("housecarl-slow", "houseCARL * did not answer within "),
        ("housecarl-slow", "houseCARL stopped working during "),
        ("housecarl-down", "houseCARL exited (code "),
        ("housecarl-down", "houseCARL closed the connection"),
        ("housecarl-other-instance", "houseCARL's load_order_status failed"),
        ("housecarl-other-instance", "houseCARL reads the MO2 instance"),
        ("profile-not-selected", "houseCARL reads the profile '"),
        ("housecarl-missing", "houseCARL server not found"),
        ("no-workspace", "no workspace.json in"),
        ("profile-gone", "profile '*' is not in "),
        ("unknown-command", "unknown command '"),
    ];

    public static string? Match(string? line) =>
        line == null ? null : Known.FirstOrDefault(k => Has(line, k.Text)).Key;

    /// <summary>"dotnet" when concord.exe ended with a .NET host status code (0x80008081-0x800080FF: the runtime missing,
    /// too old or damaged), so Concord's own code never ran (quick win 5: one clear line + link, not a bare exit code).</summary>
    public static string? HostFailure(int code) => (uint)code is >= 0x80008081 and <= 0x800080FF ? "dotnet" : null;

    /// <summary>The text in the line; a '*' in it stands for any run of characters on that line.</summary>
    private static bool Has(string line, string text)
    {
        var at = 0;
        foreach (var part in text.Split('*'))
        {
            var i = line.IndexOf(part, at, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;
            at = i + part.Length;
        }
        return true;
    }

    /// <summary>The CLI's own keys (jsonl end event) this mapping reads: a refusal, a lookup refused because it is offline
    /// with no saved answer, a lookup whose saved answer is not complete.</summary>
    public const string KeyRefused = "refused", KeyOfflineNoAnswer = "offline-no-answer", KeyIncomplete = "incomplete";

    /// <summary>A line on stderr with which a command says it refused: "error: ..." or "REFUSED: ...".</summary>
    public static bool IsRefusalLine(string line) =>
        line.StartsWith("error: ", StringComparison.Ordinal) || line.StartsWith("REFUSED: ", StringComparison.Ordinal);

    /// <summary>refused: the command said on stderr that it did not do it (IsRefusalLine). Exit 2 is "finished, with
    /// something to look at" for most commands and a refusal for the ones ported from SkySteward: the key or the line
    /// tells them apart, so a refusal is failed and never shows as Done (B3, 22 Dec).</summary>
    public static string For(int code, bool stopRequested, bool killed, string? errorLine, string? errorKey = null, bool refused = false)
    {
        if (killed) return Killed;
        if (stopRequested) return Stopped;
        return code switch
        {
            0 => Ok,
            1 when errorKey == KeyIncomplete => Warnings,
            2 when refused || errorKey is KeyRefused or KeyOfflineNoAnswer => Failed,
            2 => Warnings,
            3 => Busy,
            4 => Stopped,
            1 when Match(errorLine) == "busy" => Busy,
            _ => Failed,
        };
    }
}
