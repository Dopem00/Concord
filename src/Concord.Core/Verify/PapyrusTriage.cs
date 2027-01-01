using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One kind of Papyrus log entry from one script: how often, when first and last, the stack of the first.
/// Kind: none-call | invalid-object | none-assign | array | cast | method-missing | script-missing | bind-type |
/// property-bind | property-gone | variable-gone | save-orphan | save-damaged | native-unbound | missing-plugin | vm | other. Counts: whether it weighs on the mod's
/// stability score - soft-dependency probes (missing-plugin: a script asking for an optional plugin) and data an older
/// script version left in the save (property-gone, variable-gone) do not.</summary>
public sealed record PapyrusGroup(string Kind, string Severity, string Script, string? Mod, string Template, int Count,
    string? First, string? Last, List<string> Stack, bool Counts);

public sealed record PapyrusModRow(string Mod, int Errors, int Warnings, int Groups, int CountingGroups, List<string> Kinds);

public sealed record PapyrusReport(string Taken, string Log, string? Opened, string? Last, long Lines, int Errors, int Warnings,
    List<PapyrusGroup> Groups, List<PapyrusModRow> Mods, List<string> Notes);

/// <summary>Papyrus log triage (S11): every error and warning of a Papyrus log (streamed; logs run to hundreds of MB),
/// grouped by kind, script and message (FormIDs and temp names folded), each script given to the mod whose .pex wins.
/// The script is the top frame of the stack that is not a native call, else the one the message names.</summary>
public static partial class PapyrusTriage
{
    public static string FileFor(Work.Workspace ws) => Path.Combine(ws.StateDir, "papyrus.json");

    private static readonly (string Kind, Regex Rx, int ScriptGroup)[] Kinds =
    [
        ("none-call", R(@"^Cannot call \w+\(\) on a None object"), 0),
        ("none-call", R(@"^Cannot (?:un)?register for .* on an? None object"), 0),
        // a script declares natives its DLL does not provide (the DLL is missing, too old or too new): the linked type is it
        ("native-unbound", R(@"^Native (?:static )?function \w+ (?:in empty state )?(?:could find no matching (?:static )?function|does not match existing signature) on linked type (\w+)"), 1),
        ("native-unbound", R(@"^Unbound native function ""\w+"" called"), 0),
        ("save-damaged", R(@"^Unknown property type \d+ loaded from disk for property .*? on script (\w+)"), 1),
        ("invalid-object", R(@"^(\w+)\.\w+\(\) being called on an invalid object"), 1),
        ("invalid-object", R(@"^Unable to call \w+ - no native object bound"), 0),
        ("missing-plugin", R(@"^File "".+?"" does not exist or is not currently loaded"), 0),
        // a property name can come out garbled from a damaged save ("Property >k) on script ..."): any name
        ("property-gone", R(@"^Property .*? on script (\w+) attached to .* cannot be initialized because the script no longer contains that property"), 1),
        ("property-bind", R(@"^(?:Element of )?[Pp]roperty .*? on script (\w+) attached to "), 1),
        ("property-bind", R(@"^Element of property \w+ on "), 0),
        ("variable-gone", R(@"^Variable ::?.*? on script (\w+) "), 1),
        // the save holds data of a script no longer installed (a removed mod, or one of another MO2 profile)
        ("save-orphan", R(@"^Could not find type (\w+) in the type table in save"), 1),
        ("bind-type", R(@"^Unable to bind script (\w+)"), 1),
        ("script-missing", R(@"^Script (\w+) cannot be bound to "), 1),
        ("script-missing", R(@"^Cannot open store for class ""(\w+)"""), 1),
        ("script-missing", R(@"^Unable to link ""\w+"" - the parent of ""(\w+)"""), 1),
        ("none-assign", R(@"^Assigning None to a non-object variable"), 0),
        ("array", R(@"^(Cannot access an element of a None array|Array index -?\d+ is out of range)"), 0),
        ("method-missing", R(@"^(Method|Property|Static function) \w+ not found on "), 0),
        ("cast", R(@"^Cannot cast "), 0),
        ("vm", R(@"(VM is freezing|VM is frozen|Suspended stack count|Stack count is over)"), 0),
    ];

    private static readonly HashSet<string> Harmless = ["missing-plugin", "property-gone", "variable-gone", "save-orphan", "save-damaged"];

    /// <summary>Vanilla Game.psc declares console-only natives (Amiibo, NFC) that no PC build binds.</summary>
    private static readonly Regex ConsoleOnly = new(@"Amiibo|NFCDetection", RegexOptions.CultureInvariant);

    private static bool Counts(string kind, string severity, string script, string template) =>
        severity == "error" && !Harmless.Contains(kind) &&
        !(kind == "native-unbound" && script.Equals("Game", StringComparison.OrdinalIgnoreCase) && ConsoleOnly.IsMatch(template));

    private static Regex R(string p) => new(p, RegexOptions.CultureInvariant);

    [GeneratedRegex(@"^\[(\d{2}/\d{2}/\d{4} - \d{2}:\d{2}:\d{2}[AP]M)\]\s?(.*)$")] private static partial Regex Stamp();
    [GeneratedRegex(@"^(?:\[.*\]|<[^>]*>)\.(\w+)\.(\w+)\(\) - ""([^""]*)""")] private static partial Regex Frame();
    [GeneratedRegex(@"\([0-9A-Fa-f]{8}\)")] private static partial Regex FormId();
    [GeneratedRegex(@"::temp\d+")] private static partial Regex Temp();
    [GeneratedRegex(@" attached to .*?\(ID\)")] private static partial Regex Attached();
    [GeneratedRegex(@" (to|on) [^(]*\(ID\)")] private static partial Regex BoundTo();

    private static string Fold(string msg)
    {
        var t = FormId().Replace(msg, "(ID)");
        t = Temp().Replace(t, "::temp");
        t = Attached().Replace(t, " attached to …");
        return BoundTo().Replace(t, " $1 …");
    }

    private sealed class Acc
    {
        public required string Kind, Severity, Script, Template;
        public string? Mod, First, Last;
        public int Count;
        public List<string> Stack = [];
    }

    /// <param name="modOfScript">The mod whose .pex of this script wins, or null when no mod ships it.</param>
    public static PapyrusReport Read(string file, Func<string, string?> modOfScript)
    {
        var groups = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
        string? opened = null, last = null;
        long lines = 0;
        int errors = 0, warnings = 0;
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        (string Time, string Severity, string Message)? open = null;
        var stack = new List<string>();

        void Flush()
        {
            if (open is not { } o) return;
            var (kind, script) = ("other", (string?)null);
            foreach (var (k, rx, g) in Kinds)
                if (rx.Match(o.Message) is { Success: true } m)
                {
                    kind = k;
                    if (g > 0) script = m.Groups[g].Value;
                    break;
                }
            // the culprit: the first frame that is not a native call; a message that names its script (binding, properties)
            // is about that script
            var frames = stack.Select(s => Frame().Match(s)).Where(m => m.Success).ToList();
            script ??= frames.FirstOrDefault(m => m.Groups[3].Value != "<native>")?.Groups[1].Value ?? frames.FirstOrDefault()?.Groups[1].Value;
            script ??= "?";
            var template = Fold(o.Message);
            var key = $"{kind}|{o.Severity}|{script.ToLowerInvariant()}|{template}";
            if (!groups.TryGetValue(key, out var a))
                groups[key] = a = new Acc { Kind = kind, Severity = o.Severity, Script = script, Template = Extract.Secrets.Hide(template),
                                            Mod = script == "?" ? null : modOfScript(script), First = o.Time, Stack = stack.Take(4).Select(l => Extract.Secrets.Hide(l)).ToList() };
            a.Count++;
            a.Last = o.Time;
            if (o.Severity == "error") errors++; else warnings++;
            open = null;
            stack = [];
        }

        while (rd.ReadLine() is { } line)
        {
            lines++;
            var m = Stamp().Match(line);
            if (!m.Success)
            {
                if (open != null && line.StartsWith('\t') && stack.Count < 12) stack.Add(line.Trim());
                continue;
            }
            Flush();
            var time = m.Groups[1].Value;
            opened ??= time;
            last = time;
            var text = m.Groups[2].Value;
            if (text.StartsWith("error: ", StringComparison.OrdinalIgnoreCase)) open = (time, "error", text[7..].Trim());
            else if (text.StartsWith("warning: ", StringComparison.OrdinalIgnoreCase)) open = (time, "warning", text[9..].Trim());
            else if (Kinds.First(k => k.Kind == "vm").Rx.IsMatch(text)) open = (time, "warning", text.Trim());
        }
        Flush();

        var list = groups.Values.Select(a => new PapyrusGroup(a.Kind, a.Severity, a.Script, a.Mod, a.Template, a.Count, a.First, a.Last,
                a.Stack, Counts(a.Kind, a.Severity, a.Script, a.Template)))
            .OrderByDescending(g => g.Counts).ThenByDescending(g => g.Count).ToList();
        var mods = list.Where(g => g.Mod != null).GroupBy(g => g.Mod!, StringComparer.OrdinalIgnoreCase)
            .Select(x => new PapyrusModRow(x.Key, x.Where(g => g.Severity == "error").Sum(g => g.Count), x.Where(g => g.Severity == "warning").Sum(g => g.Count),
                x.Count(), x.Count(g => g.Counts), x.Select(g => g.Kind).Distinct().ToList()))
            .OrderByDescending(r => r.CountingGroups).ThenByDescending(r => r.Errors).ToList();
        var notes = new List<string>
        {
            "one game session's log (Papyrus.0.log is the last start) - of whichever MO2 profile ran it; scripts this list does not ship show no mod",
            "not counted against a mod: soft-dependency probes (a script asking for an optional plugin that is not loaded) and " +
            "properties / variables an older script version left in the save",
        };
        return new PapyrusReport(DateTime.Now.ToString("s"), file, opened, last, lines, errors, warnings, list, mods, notes);
    }

    public static string Summary(PapyrusReport r) =>
        $"Papyrus log ({Path.GetFileName(r.Log)}, {r.Opened} - {r.Last}): {r.Lines:N0} lines, {r.Errors:N0} errors, {r.Warnings:N0} warnings " +
        $"in {r.Groups.Count} groups; {r.Groups.Count(g => g.Counts)} error groups count against {r.Mods.Count(m => m.CountingGroups > 0)} mods; " +
        $"{r.Groups.Count(g => g.Mod == null)} groups from scripts no mod of this list ships";

    public static string Render(PapyrusReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Papyrus log triage").AppendLine().AppendLine(Summary(r)).AppendLine();
        foreach (var n in r.Notes) sb.AppendLine($"- {n}");
        sb.AppendLine().AppendLine("## By mod").AppendLine();
        sb.AppendLine("| mod | errors | warnings | groups (counting) | kinds |").AppendLine("|---|---|---|---|---|");
        foreach (var m in r.Mods) sb.AppendLine($"| {m.Mod} | {m.Errors} | {m.Warnings} | {m.Groups} ({m.CountingGroups}) | {string.Join(", ", m.Kinds)} |");
        sb.AppendLine().AppendLine("## Groups (counting first, most frequent first)").AppendLine();
        foreach (var g in r.Groups.Take(300))
        {
            sb.AppendLine($"- **{g.Count}x** {g.Severity} {g.Kind} - `{g.Script}` ({g.Mod ?? "no mod of this list"}){(g.Counts ? "" : " [not counted]")}: {g.Template}");
            if (g.Stack.Count > 0) sb.AppendLine($"  - {g.First} .. {g.Last}; stack: {string.Join(" < ", g.Stack.Take(3))}");
        }
        if (r.Groups.Count > 300) sb.AppendLine($"- ... {r.Groups.Count - 300} more groups in papyrus.json");
        return sb.ToString();
    }
}
