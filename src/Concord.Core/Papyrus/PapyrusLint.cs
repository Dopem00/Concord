using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Formats;

namespace Concord.Core.Papyrus;

/// <summary>One lint finding. Where: the script (and function for .pex, line for .psc).</summary>
public sealed record LintFinding(string Mod, string Script, string Source, string Rule, string Severity, string Where, string Message);

public sealed class LintReport
{
    public string Taken { get; set; } = "";
    public int Pex { get; set; }
    public int Psc { get; set; }
    public int Unreadable { get; set; }
    public string? Pitfalls { get; set; }
    public List<LintFinding> Findings { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>`concord papyrus lint`: Papyrus code that compiles clean and then costs or fails in the game, over every winning
/// script of the list. The Papyrus Pitfalls checks: long-string (a .pex string table entry over the byte limit crashed
/// the script loader, SkyrimSE.exe+14AA7ED on 1.7.104; natively here), long-string-src (a .psc literal or {} doc comment
/// over the limit; natively), none-array (an array set to / compared with / passed None: through the Papyrus Pitfalls tool
/// when it is installed). Speed patterns: a repeating RegisterForUpdate (fires until unregistered, saved with the game),
/// a Wait inside OnUpdate (holds the update thread), a poll interval under a second, a While loop around a Wait (busy
/// polling), reference / item scans in a loop inside OnUpdate. Compiled scripts are read through the calls each function
/// makes (what runs); sources for the loop patterns.</summary>
public static class PapyrusLint
{
    public const int DefaultLimit = 3800;

    // ---- the .pex string table (Papyrus Pitfalls' pex.py) ----

    /// <summary>The byte lengths of a Skyrim .pex's string table; null when the file is no Skyrim .pex.</summary>
    public static List<int>? StringLengths(byte[] b)
    {
        if (b.Length < 18 || b[0] != 0xFA || b[1] != 0x57 || b[2] != 0xC0 || b[3] != 0xDE) return null;
        try
        {
            var o = 16;
            for (var i = 0; i < 3; i++) o += 2 + (b[o] << 8 | b[o + 1]);
            var count = b[o] << 8 | b[o + 1];
            o += 2;
            var list = new List<int>(count);
            for (var i = 0; i < count; i++)
            {
                var n = b[o] << 8 | b[o + 1];
                if (o + 2 + n > b.Length) return null;
                list.Add(n);
                o += 2 + n;
            }
            return list;
        }
        catch (IndexOutOfRangeException) { return null; }
    }

    private static readonly HashSet<string> UpdateEvents = new(StringComparer.OrdinalIgnoreCase) { "OnUpdate", "OnUpdateGameTime" };
    private static readonly HashSet<string> Waits = new(StringComparer.OrdinalIgnoreCase) { "Wait", "WaitMenuMode", "WaitGameTime" };

    /// <summary>Findings from a compiled script: long strings, and the speed patterns its calls show.</summary>
    public static IEnumerable<LintFinding> CheckPex(string mod, string script, byte[] bytes, PexScript? parsed, int limit)
    {
        if (StringLengths(bytes) is { } lens)
        {
            for (var i = 0; i < lens.Count; i++)
                if (lens[i] > limit)
                    yield return new LintFinding(mod, script, "pex", "long-string", "error", $"string #{i}",
                        $"a {lens[i]:N0}-byte string (limit {limit:N0}); strings this long crashed the script loader. A long {{}} doc comment is the usual source: move it into ; comments.");
        }
        else if (bytes.Length >= 4 && !(bytes[0] == 0xDE && bytes[1] == 0xC0))
            yield return new LintFinding(mod, script, "pex", "pex-format", "warning", "", "not a readable Skyrim .pex string table");
        if (parsed == null) yield break;
        foreach (var c in parsed.Calls)
        {
            var where = (string.IsNullOrEmpty(c.State) ? "" : c.State + ".") + c.InFunction;
            if (c.Function.Equals("RegisterForUpdate", StringComparison.OrdinalIgnoreCase) || c.Function.Equals("RegisterForUpdateGameTime", StringComparison.OrdinalIgnoreCase))
                yield return new LintFinding(mod, script, "pex", "repeating-update", "warning", where,
                    $"{c.Function}({Arg(c, 0)}): a repeating update fires until unregistered and is saved with the game (it keeps firing after an uninstall); RegisterForSingleUpdate re-registered at the end of OnUpdate stops when the script stops");
            if (c.Function.StartsWith("RegisterForSingleUpdate", StringComparison.OrdinalIgnoreCase) || c.Function.Equals("RegisterForUpdate", StringComparison.OrdinalIgnoreCase))
                if (Seconds(c) is { } s && (s < 0.5 || s < 1.0 && UpdateEvents.Contains(c.InFunction)) && !c.Function.EndsWith("GameTime", StringComparison.OrdinalIgnoreCase))
                    yield return new LintFinding(mod, script, "pex", "fast-poll", UpdateEvents.Contains(c.InFunction) ? "warning" : "note", where,
                        $"{c.Function}({s.ToString(CultureInfo.InvariantCulture)}){(UpdateEvents.Contains(c.InFunction) ? " inside " + c.InFunction + ": polls" : "")} more than once a second: each update is a VM call while the game runs");
            if (Waits.Contains(c.Function) && (c.Class == null || c.Class.Equals("Utility", StringComparison.OrdinalIgnoreCase)) && c.Op == "static" && UpdateEvents.Contains(c.InFunction))
                yield return new LintFinding(mod, script, "pex", "wait-in-update", "warning", where,
                    $"Utility.{c.Function}({Arg(c, 0)}) inside {c.InFunction}: the update holds a VM thread while it waits; register a shorter single update instead");
        }
    }

    private static string Arg(Concord.Core.Formats.PexCall c, int i) => i < c.Args.Count ? c.Arg(i) : "";

    private static double? Seconds(Concord.Core.Formats.PexCall c) =>
        c.Args.Count > 0 && c.Args[0].IsLiteral && double.TryParse(Convert.ToString(c.Args[0].Value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    // ---- sources ----

    private static readonly Regex Block = new(@"^\s*(?:(?<ret>\w+(?:\[\])?)\s+)?(?<kw>Event|Function)\s+(?<name>\w+)\s*\((?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex EndBlock = new(@"^\s*End(Event|Function)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WhileRx = new(@"^\s*While\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex EndWhileRx = new(@"^\s*EndWhile\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WaitCall = new(@"\b(?:Utility\s*\.\s*)?(Wait|WaitMenuMode|WaitGameTime)\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ScanCall = new(@"\b(GetNumRefs|GetNthRef|FindClosest\w*|FindRandom\w*|GetNumItems|GetNthForm|GetNumKeywords|GetNthKeyword|FindAllReferences\w*|GetFormIndex|GetActorsInRange|ScanCellNPCs\w*|GetNumObjects)\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Source lines without comments: ";" line comments and {} doc comments removed (outside string literals),
    /// "\" continuations joined. Returns (line number, code) and the literals and doc comments over the limit.</summary>
    public static (List<(int Line, string Code)> Lines, List<(int Line, string Kind, int Bytes)> Long) Strip(string text, int limit)
    {
        var lines = new List<(int, string)>();
        var longs = new List<(int, string, int)>();
        var sb = new StringBuilder();
        var cp1252 = Encoding.Latin1;
        int line = 1, startLine = 1;
        var inStr = false;
        var inBrace = false;
        int braceStart = 0, braceLine = 0, strStart = 0;
        var inBlockComment = false; // ;/ ... /;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n')
            {
                if (inBrace || inBlockComment) { line++; continue; }
                var code = sb.ToString().TrimEnd('\r');
                if (code.TrimEnd().EndsWith('\\')) { sb.Clear().Append(code.TrimEnd()[..^1]).Append(' '); line++; continue; }
                lines.Add((startLine, code));
                sb.Clear();
                inStr = false;
                line++;
                startLine = line;
                continue;
            }
            if (inBlockComment) { if (c == '/' && i + 1 < text.Length && text[i + 1] == ';') { inBlockComment = false; i++; } continue; }
            if (inBrace)
            {
                if (c == '}')
                {
                    inBrace = false;
                    var n = cp1252.GetByteCount(text.AsSpan(braceStart, i - braceStart));
                    if (n > limit) longs.Add((braceLine, "doc comment", n));
                }
                continue;
            }
            if (inStr)
            {
                if (c == '\\' && i + 1 < text.Length) { sb.Append(c).Append(text[++i]); continue; }
                if (c == '"')
                {
                    inStr = false;
                    var n = cp1252.GetByteCount(text.AsSpan(strStart, i - strStart));
                    if (n > limit) longs.Add((line, "string literal", n));
                }
                sb.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': inStr = true; strStart = i + 1; sb.Append(c); break;
                case ';' when i + 1 < text.Length && text[i + 1] == '/': inBlockComment = true; i++; break;
                case ';':
                    while (i + 1 < text.Length && text[i + 1] != '\n') i++;
                    break;
                case '{': inBrace = true; braceStart = i + 1; braceLine = line; break;
                default: sb.Append(c); break;
            }
        }
        if (sb.Length > 0) lines.Add((startLine, sb.ToString()));
        return (lines, longs);
    }

    /// <summary>Findings from a source: long literals / doc comments, and the loop patterns.</summary>
    public static IEnumerable<LintFinding> CheckPsc(string mod, string script, string text, int limit)
    {
        var (lines, longs) = Strip(text, limit);
        foreach (var (ln, kind, n) in longs)
            yield return new LintFinding(mod, script, "psc", "long-string-src", "error", $"line {ln}",
                $"a {kind} of {n:N0} bytes (limit {limit:N0}) goes into the .pex string table as is; strings this long crashed the script loader");
        string? func = null;
        var whiles = new Stack<int>();
        var loopHasWait = new List<(int Line, bool Wait, bool Scan)>();
        bool native = false;
        foreach (var (ln, code) in lines)
        {
            var bm = Block.Match(code);
            if (bm.Success && func == null)
            {
                func = bm.Groups["name"].Value;
                native = Regex.IsMatch(bm.Groups["rest"].Value, @"\bnative\b", RegexOptions.IgnoreCase);
                if (native) func = null;
                whiles.Clear();
                continue;
            }
            if (EndBlock.IsMatch(code)) { func = null; whiles.Clear(); continue; }
            if (func == null) continue;
            if (WhileRx.IsMatch(code)) { whiles.Push(ln); continue; }
            if (EndWhileRx.IsMatch(code)) { if (whiles.Count > 0) whiles.Pop(); continue; }
            if (whiles.Count == 0) continue;
            var inUpdate = UpdateEvents.Contains(func);
            if (WaitCall.IsMatch(code))
                yield return new LintFinding(mod, script, "psc", "wait-loop", inUpdate ? "warning" : "note", $"line {ln} ({func}, loop from line {whiles.Peek()})",
                    "a Wait inside a While loop: the script polls and holds its VM thread; an event or a single update is cheaper");
            if (inUpdate && ScanCall.Match(code) is { Success: true } sm)
                yield return new LintFinding(mod, script, "psc", "scan-in-update", "note", $"line {ln} ({func})",
                    $"{sm.Groups[1].Value} in a loop inside {func}: a scan on every update tick; cache the result or scan less often");
        }
    }

    // ---- Papyrus Pitfalls (none-array) ----

    /// <summary>How to run the Papyrus Pitfalls tool: its folder (option or a private pack's "pitfalls" setting) run with
    /// Python, else papyrus-pitfalls.exe set with `concord tools set pitfalls` or in Concord's tools folder, else the
    /// CONCORD_PITFALLS folder with Python, else "papyrus-pitfalls" on PATH; null when none is there.</summary>
    public static (string Exe, List<string> Prefix, string Label)? FindPitfalls(string? dir)
    {
        static (string, List<string>, string)? Python(string? d) => !string.IsNullOrWhiteSpace(d) && Directory.Exists(Path.Combine(d, "papyrus_pitfalls"))
            ? ("python", ["-I", "-c", "import sys; sys.path.insert(0, sys.argv.pop(1)); from papyrus_pitfalls.cli import run; sys.exit(run(sys.argv[1:]))", d], d)
            : null;
        if (Python(dir) is { } given) return given;
        if (Setup.ToolFinder.Find("pitfalls").Path is { } exe) return (exe, [], exe);
        if (Python(Environment.GetEnvironmentVariable("CONCORD_PITFALLS")) is { } env) return env;
        foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            foreach (var n in new[] { "papyrus-pitfalls.exe", "papyrus-pitfalls" })
                if (File.Exists(Path.Combine(p, n))) return (Path.Combine(p, n), [], Path.Combine(p, n));
        }
        return null;
    }

    /// <summary>The none-array check over the source files, in command-line-sized chunks. file -> (mod, script) names the
    /// findings. Problems (a chunk that failed) go to notes.</summary>
    public static List<LintFinding> RunPitfalls((string Exe, List<string> Prefix, string Label) tool, IReadOnlyList<string> files,
        Func<string, (string Mod, string Script)> who, List<string> notes)
    {
        var found = new List<LintFinding>();
        var chunk = new List<string>();
        var len = 0;
        void Run()
        {
            if (chunk.Count == 0) return;
            var psi = new ProcessStartInfo(tool.Exe) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
            foreach (var a in tool.Prefix) psi.ArgumentList.Add(a);
            foreach (var a in new[] { "--format", "json", "--fail-on", "never", "--check", "none-array" }) psi.ArgumentList.Add(a);
            foreach (var f in chunk) psi.ArgumentList.Add(f);
            try
            {
                using var p = Process.Start(psi)!;
                Concord.Core.Util.ChildInput.Close(p);
                var outText = p.StandardOutput.ReadToEndAsync();
                var err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                using var doc = JsonDocument.Parse(outText.Result);
                foreach (var x in doc.RootElement.GetProperty("findings").EnumerateArray())
                {
                    var path = x.GetProperty("path").GetString() ?? "";
                    var full = chunk.FirstOrDefault(c => c.Replace('\\', '/').EndsWith(path.TrimStart('.', '/'), StringComparison.OrdinalIgnoreCase)) ?? path;
                    var (mod, script) = who(full);
                    var rule = x.GetProperty("rule").GetString() ?? "";
                    if (rule == "long-string-src") continue; // checked natively
                    found.Add(new LintFinding(mod, script, "psc", rule, x.GetProperty("severity").GetString() ?? "warning",
                        $"line {x.GetProperty("line").GetInt32()}", x.GetProperty("message").GetString() ?? ""));
                }
                if (p.ExitCode == 2 && err.Length > 0) notes.Add("Papyrus Pitfalls: " + err.Split('\n')[0].Trim());
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or System.ComponentModel.Win32Exception)
            {
                notes.Add($"Papyrus Pitfalls did not answer for {chunk.Count} file(s): {e.Message}");
            }
            chunk.Clear();
            len = 0;
        }
        foreach (var f in files)
        {
            if (len + f.Length + 3 > 24000) Run();
            chunk.Add(f);
            len += f.Length + 3;
        }
        Run();
        return found;
    }

    public static string Summary(LintReport r)
    {
        int S(string s) => r.Findings.Count(f => f.Severity == s);
        var rules = string.Join(", ", r.Findings.GroupBy(f => f.Rule).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"));
        return $"papyrus lint: {r.Pex} compiled + {r.Psc} source scripts; {S("error")} error(s), {S("warning")} warning(s), {S("note")} note(s)" +
               (rules.Length > 0 ? " - " + rules : "") +
               (r.Unreadable > 0 ? $"; {r.Unreadable} {(r.Unreadable == 1 ? "script" : "scripts")} could not be read" : "") +
               (r.Pitfalls == null ? " (none-array left out: Papyrus Pitfalls not found)" : "");
    }

    public static string Render(LintReport r)
    {
        var sb = new StringBuilder("# Papyrus lint\n\n").AppendLine(Summary(r)).AppendLine();
        sb.AppendLine($"Papyrus Pitfalls: {r.Pitfalls ?? "not found (--pitfalls DIR or CONCORD_PITFALLS): none-array left out"}. Unreadable scripts: {r.Unreadable}.");
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        sb.AppendLine().AppendLine("## Per rule").AppendLine();
        foreach (var g in r.Findings.GroupBy(f => (f.Rule, f.Severity)).OrderBy(g => g.Key.Severity switch { "error" => 0, "warning" => 1, _ => 2 }).ThenByDescending(g => g.Count()))
            sb.AppendLine($"- {g.Key.Rule} ({g.Key.Severity}): {g.Count()} in {g.Select(f => f.Script).Distinct(StringComparer.OrdinalIgnoreCase).Count()} script(s), {g.Select(f => f.Mod).Distinct().Count()} mod(s)");
        foreach (var m in r.Findings.GroupBy(f => f.Mod).OrderByDescending(g => g.Count(f => f.Severity == "error")).ThenByDescending(g => g.Count()))
        {
            sb.AppendLine().AppendLine($"## {m.Key} ({m.Count()})").AppendLine();
            foreach (var f in m.OrderBy(f => f.Severity switch { "error" => 0, "warning" => 1, _ => 2 }).ThenBy(f => f.Script, StringComparer.OrdinalIgnoreCase).Take(120))
                sb.AppendLine($"- {f.Severity} [{f.Rule}] {f.Script}.{f.Source} {f.Where}: {f.Message}");
        }
        return sb.ToString();
    }
}
