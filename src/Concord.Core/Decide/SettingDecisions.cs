using System.Globalization;
using System.Text.RegularExpressions;
using Concord.Core.Map;
using Concord.Core.Util;

namespace Concord.Core.Decide;

/// <summary>The decided value of one setting (stage S6).
///   Value     "keep" (leave the live value) or the value: on / off, a number, a menu choice (text or index), a key code
///             (or "unbound"), "press" / "no" for buttons, text, a colour (0xRRGGBB), or a config file's literal value
///   Source    answer:&lt;question&gt; | job:&lt;job&gt; | rule:&lt;rule&gt; (rules\general.md, e.g. rule:B11) | user |
///             default-confirmed | taste (Claude's choice where nothing above applies)
///   Strength  required (an answer, a job's ownership or a rule demands it: it beats the user's own value, and the
///             override is flagged) | suggested (the user's own value wins)</summary>
public sealed class SettingDecision
{
    public string Id { get; set; } = "";
    public string Value { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Source { get; set; } = "";
    public string Strength { get; set; } = "suggested";
    public string? Feature { get; set; }
    /// <summary>Reused from the decision library: the entry it came from (mod, version, content id).</summary>
    public string? Library { get; set; }
}

/// <summary>One value and reason for every setting whose id matches a pattern ('*' = anything), e.g.
/// "config:skse/plugins/foo/data.json#*" -> keep. Single decisions beat groups; a later group beats an earlier one.</summary>
public sealed class GroupDecision
{
    public string Match { get; set; } = "";
    public string Value { get; set; } = "keep";
    public string Reason { get; set; } = "";
    public string Source { get; set; } = "default-confirmed";
    public string Strength { get; set; } = "suggested";

    private Regex? _rx;
    public bool Matches(string id) =>
        (_rx ??= new Regex("^" + Regex.Escape(Match).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).IsMatch(id);
}

public sealed class SettingDecisionFile
{
    public string Mod { get; set; } = "";
    public List<SettingDecision> Settings { get; set; } = [];
    public List<GroupDecision> Groups { get; set; } = [];
    public string DecidedBy { get; set; } = "";
    public string? DecidedAt { get; set; }
}

/// <summary>What will be delivered for one setting, after reconciling the decision with the user's own value.
///   Outcome: undecided | keep | same (the live value already is the decided one) | set | user-wins (a suggested value
///   lost to the user's own) | override (a required value beat the user's own - flagged)</summary>
public sealed record FinalSetting(SettingRow Row, string? Final, string Outcome, string Reason, string Source, bool Flag);

public static class SettingDecisions
{
    public static readonly string[] Sources = ["answer:", "job:", "rule:", "user", "default-confirmed", "taste"];

    public static string FileFor(Work.Workspace ws, string mod) => Path.Combine(ws.DecisionsDir, "settings", mod + ".json");

    public static (SettingDecision? One, GroupDecision? Group) For(SettingDecisionFile? f, string id)
    {
        if (f == null) return (null, null);
        var one = f.Settings.LastOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        return one != null ? (one, null) : (null, f.Groups.LastOrDefault(g => g.Matches(id)));
    }

    /// <summary>A row only documents a menu loop (one option per item, label known at runtime only); its real options are
    /// the captured rows. It needs no decision.</summary>
    public static bool IsTemplate(SettingRow r) => r.Notes?.StartsWith("label computed at runtime") == true && r.Live == null;

    /// <summary>Checks a decision file against the mod's sheet: ids exist, values fit the setting's kind / range / choices,
    /// sources and strengths are valid, reasons are given. Returns errors, warnings and the undecided rows.
    /// stored (<see cref="Stored"/>) = what was decided before this answer. An older Concord stored decisions for settings
    /// that count as a password or a key now: such a one is a note for the player, and it does not stop the rest.</summary>
    public static (List<string> Errors, List<string> Warnings, List<SettingRow> Undecided) Check(
        SheetFile sheet, SettingDecisionFile f, IReadOnlyDictionary<string, Answer> answers, IReadOnlyCollection<string> jobIds, IReadOnlySet<(string Id, string Value)>? stored = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var rows = sheet.Settings.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        void Meta(string where, string reason, string source, string strength)
        {
            if (string.IsNullOrWhiteSpace(reason)) errors.Add($"{where}: no reason");
            if (!Sources.Any(s => s.EndsWith(':') ? source.StartsWith(s) : source == s)) errors.Add($"{where}: source '{source}' ({string.Join(" | ", Sources)})");
            if (source.StartsWith("answer:") && !answers.ContainsKey(source[7..])) warnings.Add($"{where}: question '{source[7..]}' is not answered yet");
            if (source.StartsWith("job:") && !jobIds.Contains(source[4..])) errors.Add($"{where}: unknown job '{source[4..]}'");
            if (strength is not ("required" or "suggested")) errors.Add($"{where}: strength '{strength}' (required | suggested)");
        }
        foreach (var d in f.Settings)
        {
            var w = $"'{d.Id}'";
            Meta(w, d.Reason, d.Source, d.Strength);
            if (!rows.TryGetValue(d.Id, out var r)) { errors.Add($"{w}: no such setting in {sheet.Mod}'s sheet"); continue; }
            if (stored?.Contains((d.Id.ToLowerInvariant(), d.Value)) == true && Settings.SettingsPage.WhyNot(r, d.Value.Trim()) != null && !d.Value.Trim().Equals("keep", StringComparison.OrdinalIgnoreCase))
                warnings.Add($"{w}: decided with an older Concord. It looks like a password or a key, so Concord does not write it: set it in the mod's own menu or by hand");
            else if (ValueProblem(r, d.Value) is { } p) (p.StartsWith('!') ? errors : warnings).Add($"{w}: {p.TrimStart('!')}");
            // a taste setting only the user's answer decides (SkyrimNet's Decision Gate): no default, no Claude's taste
            if (SkyrimNet.SnRecall.QuestionFor(d.Id) is { } q && !d.Value.Equals("keep", StringComparison.OrdinalIgnoreCase) &&
                d.Source != "answer:" + q && d.Source != "user")
                errors.Add($"{w}: only your answer to {q} decides it (source answer:{q}) - ask the user; got source '{d.Source}'");
        }
        foreach (var g in f.Groups)
        {
            var w = $"group '{g.Match}'";
            Meta(w, g.Reason, g.Source, g.Strength);
            var hit = sheet.Settings.Where(r => g.Matches(r.Id)).ToList();
            if (hit.Count == 0) warnings.Add($"{w}: matches no setting");
            if (g.Value != "keep")
                foreach (var r in hit)
                    if (ValueProblem(r, g.Value) is { } p) { warnings.Add($"{w} on '{r.Id}': {p.TrimStart('!')}"); break; }
        }
        var undecided = sheet.Settings.Where(r => !IsTemplate(r) && For(f, r.Id) is (null, null)).ToList();
        return (errors, warnings, undecided);
    }

    /// <summary>The decisions of a stored file, for <see cref="Check"/>: taken before an answer is put into it.</summary>
    public static IReadOnlySet<(string Id, string Value)> Stored(SettingDecisionFile? f) => (f?.Settings ?? []).Select(d => (d.Id.ToLowerInvariant(), d.Value)).ToHashSet();

    /// <summary>Null when the value fits; a message otherwise ("!" first = error).</summary>
    public static string? ValueProblem(SettingRow r, string value)
    {
        var v = value.Trim();
        if (v.Equals("keep", StringComparison.OrdinalIgnoreCase)) return null;
        if (Settings.SettingsPage.WhyNot(r, v) is { } not) return "!" + not;
        switch (r.Kind)
        {
            case "toggle":
                return Bool(v) == null ? $"!toggle value '{v}' (on | off)" : null;
            case "slider":
                if (Num(v) is not { } n) return $"!slider value '{v}' is not a number";
                return r.Min != null && n < r.Min - 1e-9 || r.Max != null && n > r.Max + 1e-9 ? $"{n} is outside {r.Min}..{r.Max}" : null;
            case "menu":
                if (r.Choices is not { Count: > 0 } ch) return int.TryParse(v, out _) || v.Length > 0 ? null : "!empty menu value";
                if (int.TryParse(v, out var i)) return i >= 0 && i < ch.Count ? null : $"!menu index {i} is outside 0..{ch.Count - 1}";
                return ch.Any(c => c.Equals(v, StringComparison.OrdinalIgnoreCase)) ? null : $"!'{v}' is not one of: {string.Join(" / ", ch)}";
            case "keymap":
                if (v is "unbound" or "-1") return null;
                return int.TryParse(v, out var k) && k is >= 0 and <= 281 ? null : $"!key '{v}' (a DirectInput key code 0-281, or unbound)";
            case "text":
                return v is "press" or "no" ? null : $"!button / text option: 'press' or 'no' (got '{v}')";
            case "color":
                return Regex.IsMatch(v, "^(0x|#)?[0-9a-fA-F]{6}$") || int.TryParse(v, out _) ? null : $"!colour '{v}' (0xRRGGBB)";
            default:
                if (r.Source == "config" && r.Live != null && Num(r.Live) != null && Num(v) == null && Bool(r.Live) == null)
                    return $"'{r.Key}' is a number now; '{v}' is not";
                return null;
        }
    }

    public static bool? Bool(string? v) => v?.Trim().ToLowerInvariant() switch
    {
        "on" or "true" or "1" or "yes" or "enabled" => true,
        "off" or "false" or "0" or "no" or "disabled" => false,
        _ => null,
    };

    public static double? Num(string? v)
    {
        if (v == null) return null;
        var s = v.Trim();
        var sp = s.IndexOf(' ');
        if (sp > 0) s = s[..sp]; // "2 (both)" -> 2
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    /// <summary>The choice a menu value names: a plain number is the index; otherwise the choice's text (shown or raw), and
    /// only then a leading number ("2 (both)"). Text before the leading number, so "4 hours" is that choice, not index 4.</summary>
    public static int? MenuIndex(SettingRow r, string v)
    {
        var s = v.Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
        var idx = r.Choices?.FindIndex(c => c.Trim().Equals(s, StringComparison.OrdinalIgnoreCase)) ?? -1;
        if (idx < 0) idx = r.RawChoices?.FindIndex(c => c.Trim().Equals(s, StringComparison.OrdinalIgnoreCase)) ?? -1;
        return idx >= 0 ? idx : Num(s) is { } n ? (int)n : null;
    }

    /// <summary>Do two values of a setting mean the same? (on/1/true; 25/25.0; a menu index or its choice text)</summary>
    public static bool Same(SettingRow r, string? a, string? b)
    {
        if (a == null || b == null) return a == b;
        if (r.Kind == "toggle" && Bool(a) is { } x && Bool(b) is { } y) return x == y;
        if (r.Kind == "menu" && r.Choices is { Count: > 0 } && MenuIndex(r, a) is { } ia && MenuIndex(r, b) is { } ib) return ia == ib;
        if (Num(a) is { } na && Num(b) is { } nb) return Math.Abs(na - nb) < 1e-6;
        if (Bool(a) is { } ba && Bool(b) is { } bb) return ba == bb;
        return a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    // the reason 'decide auto' gives a value of the player's own
    private static readonly Regex OwnValue = new(@"(?<=your own value \().+(?=(, from .*)?\) stays)", RegexOptions.CultureInvariant);

    /// <summary>A reason for showing: one an older Concord stored can have a password or a key in it.</summary>
    private static string Told(SettingRow r, string reason, string? value)
    {
        if (value is { Length: > 2 } && Settings.SettingsPage.IsSecret(r, value)) reason = reason.Replace(value, Extract.Secrets.Mask, StringComparison.Ordinal);
        return OwnValue.Replace(reason, m => m.Value.Split(", from ")[0] is var own && Settings.SettingsPage.IsSecret(r, own) ? Extract.Secrets.Mask + m.Value[own.Length..] : m.Value);
    }

    /// <summary>Rule A3: the user's own value wins unless the decision is required (then it is flagged).</summary>
    public static List<FinalSetting> Reconcile(SheetFile sheet, SettingDecisionFile? f)
    {
        var list = new List<FinalSetting>();
        foreach (var r in sheet.Settings.Where(r => !IsTemplate(r)))
        {
            var (one, group) = For(f, r.Id);
            var value = one?.Value ?? group?.Value;
            var reason = Told(r, one?.Reason ?? group?.Reason ?? "", value);
            string? Shown(string? v) => Settings.SettingsPage.Shown(r, v);
            var source = one?.Source ?? group?.Source ?? "";
            var strength = one?.Strength ?? group?.Strength ?? "suggested";
            if (value == null) { list.Add(new FinalSetting(r, r.Live, "undecided", "", "", false)); continue; }
            if (value.Equals("keep", StringComparison.OrdinalIgnoreCase)) { list.Add(new FinalSetting(r, r.Live, "keep", reason, source, false)); continue; }
            if (r.User != null && !Same(r, value, r.User))
            {
                list.Add(strength == "required"
                    ? new FinalSetting(r, value, "override", $"{reason} (the user had {Shown(r.User)})", source, true)
                    : new FinalSetting(r, r.User, "user-wins", $"the user's own value {Shown(r.User)} stays (decided {Shown(value)}: {reason})", "user", false));
                continue;
            }
            list.Add(new FinalSetting(r, value, r.Live != null && Same(r, value, r.Live) ? "same" : "set", reason, source, false));
        }
        return list;
    }
}
