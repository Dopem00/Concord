using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Vfs;

namespace Concord.Core.SkyrimNet;

/// <summary>Sizes of one request category (the log tag: dialogue "", action_evaluation, memory, ...).</summary>
public sealed class SnBudgetCategory
{
    public string Category { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Calls { get; set; }
    public int ParseFailed { get; set; }
    public long TotalChars { get; set; }
    public int AvgChars { get; set; }
    public int MaxChars { get; set; }
    public int AvgSystem { get; set; }
    public int AvgFinal { get; set; }
    public int AvgHistory { get; set; }
    public double Share { get; set; }
    public List<SnBudgetBlock> Blocks { get; set; } = [];
}

/// <summary>A markdown section of a rendered prompt (by its header, digits as N, the speaker's name as &lt;NPC&gt;): how often it
/// renders, its size, how many renders were empty, and the winning templates whose text holds that header (its owners).
/// Sizes and header names only: no prompt text is copied.</summary>
public sealed record SnBudgetBlock(string Slot, string Header, int Renders, int AvgChars, int MaxChars, int PerRequest, int Empty, List<string> Owners);

/// <summary>A prompt template with more than one copy: which layer (pack) wins by the content-registry order, which lose.</summary>
public sealed record SnTemplateWin(string Path, string Winner, string WinnerMod, List<string> Losers, int Chars, bool Pinned);

public sealed record SnSubmoduleSize(string Submodule, int Templates, long Chars, List<string> Layers);

public sealed record SnDecoDraw(string Name, int Draws, int AvgChars, int MaxChars, int ZeroPercent, int AvgMs, int P90Ms);

public sealed class SnBudgetReport
{
    public string Taken { get; set; } = "";
    public string? Log { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public int Requests { get; set; }
    public long Chars { get; set; }
    public List<SnBudgetCategory> Categories { get; set; } = [];
    public List<SnTemplateWin> Wins { get; set; } = [];
    public List<SnSubmoduleSize> Submodules { get; set; } = [];
    public List<SnDecoDraw> Decorators { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>`concord skyrimnet budget`: where the prompt characters go (the 18 Dec promptbudget lane's method as code).
/// From SkyrimNet's request log (logs\&lt;provider&gt;_input*.log: "[time] [category] Kind request [id]:" + the JSON body):
/// calls and characters per category, system / history / final message sizes, and per markdown section of the system and
/// final message its renders, size and empty renders. From the content library (the content-registry order SnContent
/// resolves): which pack wins each prompt template that several packs ship, characters per submodule, and which winning
/// templates hold each big section's header. Optional: decorator draw lines ("deco draw X Y: drawn in N ms, M chars
/// pushed"). Measures sizes and names only; it copies no prompt text.</summary>
public static class SnBudget
{
    private static readonly Regex Header = new(@"^\[(?<t>\d{4}-\d\d-\d\d [\d:.]+)\] \[(?<cat>[^\]]*)\] (?<kind>\w+) request \[(?<id>[^\]]+)\]:\s*$", RegexOptions.Compiled);
    private static readonly Regex Deco = new(@"deco draw (.+?) (\S+): drawn in (\d+) ms, (\d+) chars pushed", RegexOptions.Compiled);

    /// <summary>The newest non-empty request log: logs\*input*.log under SkyrimNet's folder in overwrite or My Games.</summary>
    public static string? FindLog(IEnumerable<string> folders) =>
        folders.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*input*.log"))
            .Select(f => new FileInfo(f)).Where(f => f.Length > 0).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;

    /// <summary>Each request in the log: (time, category, kind, body text). Streams; a 200 MB log is fine.</summary>
    public static IEnumerable<(string Time, string Category, string Kind, string Body)> Requests(TextReader reader)
    {
        string? time = null, cat = null, kind = null;
        var body = new StringBuilder();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var m = Header.Match(line);
            if (m.Success)
            {
                if (time != null) yield return (time, cat!, kind!, body.ToString());
                time = m.Groups["t"].Value; cat = m.Groups["cat"].Value; kind = m.Groups["kind"].Value;
                body.Clear();
            }
            else if (time != null) body.Append(line).Append('\n');
        }
        if (time != null) yield return (time, cat!, kind!, body.ToString());
    }

    /// <summary>The messages' texts (role, text); null when the body is not JSON even after raw control characters inside
    /// strings are escaped (SkyrimNet writes some bodies with raw line breaks in strings).</summary>
    public static List<(string Role, string Text)>? Messages(string body)
    {
        JsonDocument? doc = null;
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException)
        {
            try { doc = JsonDocument.Parse(EscapeControls(body)); }
            catch (JsonException) { return null; }
        }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("messages", out var ms) || ms.ValueKind != JsonValueKind.Array) return null;
            var list = new List<(string, string)>();
            foreach (var m in ms.EnumerateArray())
            {
                var role = m.TryGetProperty("role", out var r) ? r.GetString() ?? "" : "";
                var text = "";
                if (m.TryGetProperty("content", out var c))
                    text = c.ValueKind == JsonValueKind.String ? c.GetString() ?? ""
                        : c.ValueKind == JsonValueKind.Array ? string.Concat(c.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object && p.TryGetProperty("text", out _)).Select(p => p.GetProperty("text").GetString())) : "";
                list.Add((role, text));
            }
            return list;
        }
    }

    public static string EscapeControls(string s)
    {
        var sb = new StringBuilder(s.Length + 64);
        var inStr = false;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (inStr)
            {
                if (c == '\\' && i + 1 < s.Length) { sb.Append(c).Append(s[++i]); continue; }
                if (c == '"') inStr = false;
                else if (c < 0x20) { sb.Append(c switch { '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", _ => $"\\u{(int)c:x4}" }); continue; }
            }
            else if (c == '"') inStr = true;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static readonly Regex NpcProfile = new(@"^## (.+?)'s Character Profile", RegexOptions.Multiline | RegexOptions.Compiled);

    private sealed class Acc
    {
        public int Calls, Failed;
        public long Total;
        public int Max;
        public long Sys, Final, Hist;
        public readonly Dictionary<string, (int Renders, long Sum, int Max, int Empty)> Blocks = new(StringComparer.Ordinal);
    }

    /// <summary>Reads the requests. level: the deepest header level that opens a section (2 = "#" and "##").</summary>
    public static SnBudgetReport Read(TextReader reader, int level = 2, string? log = null)
    {
        var r = new SnBudgetReport { Taken = DateTime.Now.ToString("s"), Log = log };
        var head = new Regex($"^(#{{1,{level}}}) (.+)$", RegexOptions.Compiled);
        var acc = new Dictionary<(string, string), Acc>();
        foreach (var (time, cat, kind, body) in Requests(reader))
        {
            r.From ??= time;
            r.To = time;
            if (!acc.TryGetValue((cat, kind), out var a)) acc[(cat, kind)] = a = new Acc();
            var msgs = Messages(body);
            if (msgs == null || msgs.Count == 0) { a.Failed++; continue; }
            a.Calls++;
            r.Requests++;
            var total = msgs.Sum(m => m.Text.Length);
            a.Total += total;
            r.Chars += total;
            a.Max = Math.Max(a.Max, total);
            var big = Enumerable.Range(0, msgs.Count).MaxBy(i => msgs[i].Text.Length);
            a.Sys += msgs[0].Text.Length;
            a.Final += msgs[big].Text.Length;
            a.Hist += msgs.Where((_, i) => i != 0 && i != big).Sum(m => m.Text.Length);
            var npc = NpcProfile.Match(msgs[0].Text) is { Success: true } nm ? nm.Groups[1].Value : null;
            foreach (var (slot, idx) in big == 0 ? new[] { ("SYS", 0) } : new[] { ("SYS", 0), ("FINAL", big) })
            {
                var text = npc != null ? msgs[idx].Text.Replace(npc, "<NPC>") : msgs[idx].Text;
                string cur = "(preamble)";
                int size = 0, nonBlank = 0;
                void Flush()
                {
                    var key = slot + "|" + cur;
                    var b = a.Blocks.GetValueOrDefault(key);
                    a.Blocks[key] = (b.Renders + 1, b.Sum + size, Math.Max(b.Max, size), b.Empty + (nonBlank == 0 && cur != "(preamble)" ? 1 : 0));
                }
                foreach (var ln in text.Split('\n'))
                {
                    var m = head.Match(ln);
                    if (m.Success)
                    {
                        Flush();
                        var h = Regex.Replace(m.Groups[2].Value.Trim(), @"\d+", "N");
                        cur = h.Length > 90 ? h[..90] : h;
                        size = ln.Length + 1; nonBlank = 0;
                    }
                    else { size += ln.Length + 1; if (ln.Trim().Length > 0) nonBlank++; }
                }
                Flush();
            }
        }
        foreach (var ((cat, kind), a) in acc.OrderByDescending(kv => kv.Value.Total))
        {
            var c = new SnBudgetCategory
            {
                Category = cat.Length == 0 ? "(dialogue)" : cat, Kind = kind, Calls = a.Calls, ParseFailed = a.Failed, TotalChars = a.Total, MaxChars = a.Max,
                AvgChars = a.Calls > 0 ? (int)(a.Total / a.Calls) : 0, AvgSystem = a.Calls > 0 ? (int)(a.Sys / a.Calls) : 0,
                AvgFinal = a.Calls > 0 ? (int)(a.Final / a.Calls) : 0, AvgHistory = a.Calls > 0 ? (int)(a.Hist / a.Calls) : 0,
                Share = r.Chars > 0 ? Math.Round(100.0 * a.Total / r.Chars, 1) : 0,
            };
            foreach (var (key, b) in a.Blocks.OrderByDescending(kv => kv.Value.Sum))
            {
                var bar = key.IndexOf('|');
                c.Blocks.Add(new SnBudgetBlock(key[..bar], key[(bar + 1)..], b.Renders, (int)(b.Sum / b.Renders), b.Max, a.Calls > 0 ? (int)(b.Sum / a.Calls) : 0, b.Empty, []));
            }
            r.Categories.Add(c);
        }
        return r;
    }

    /// <summary>The content library side: winners of prompt templates shipped by several packs, characters per submodule,
    /// and each big block's owners (winning templates whose text holds the header, as a heading of any level).</summary>
    public static void Library(SnBudgetReport r, SnState st, int ownersFor = 40)
    {
        var prompts = st.Entries.Where(e => e.Root == "prompts").ToList();
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        string Text(SnEntry e)
        {
            if (texts.TryGetValue(e.Path, out var t)) return t;
            try { t = Encoding.UTF8.GetString(SnContent.ReadBytes(new Provider(e.Winner.Mod, e.Winner.Archive == null, e.Winner.FullPath, e.Winner.Archive))); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { t = ""; }
            return texts[e.Path] = t;
        }
        foreach (var e in prompts.Where(e => e.Copies.Count > 1))
            r.Wins.Add(new SnTemplateWin(e.Path, e.Winner.Layer, e.Winner.Mod, e.Copies.Skip(1).Select(c => $"{c.Layer} ({c.Mod})").ToList(), Text(e).Length, e.Pinned));
        foreach (var g in prompts.GroupBy(e => Submodule(e.Path)).Where(g => g.Key != null))
            r.Submodules.Add(new SnSubmoduleSize(g.Key!, g.Count(), g.Sum(e => (long)Text(e).Length), g.Select(e => e.Winner.Layer).Distinct().OrderBy(x => x).ToList()));
        r.Submodules = r.Submodules.OrderByDescending(s => s.Chars).ToList();
        foreach (var c in r.Categories)
            for (var i = 0; i < c.Blocks.Count && i < ownersFor; i++)
            {
                var b = c.Blocks[i];
                if (b.Header == "(preamble)") continue;
                var parts = Regex.Split(b.Header.Replace("<NPC>", "\0"), "\0|N").Where(p => p.Length > 0).Select(Regex.Escape);
                var rx = new Regex("#{1,4} " + string.Join(".{0,40}?", parts));
                var owners = prompts.Where(e => rx.IsMatch(Text(e))).Select(e => $"{e.Path} [{e.Winner.Layer}]").Take(6).ToList();
                c.Blocks[i] = b with { Owners = owners };
            }
    }

    private static string? Submodule(string path)
    {
        var parts = path.Split('/');
        var i = Array.IndexOf(parts, "submodules");
        return i >= 0 && i + 2 < parts.Length ? parts[i + 1] : null;
    }

    public static void Decorators(SnBudgetReport r, IEnumerable<string> files)
    {
        var d = new Dictionary<string, List<(int Ms, int Chars)>>(StringComparer.Ordinal);
        foreach (var f in files.Where(File.Exists))
            foreach (var ln in File.ReadLines(f))
                if (Deco.Match(ln) is { Success: true } m)
                    (d.TryGetValue(m.Groups[2].Value, out var l) ? l : d[m.Groups[2].Value] = []).Add((int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value)));
        foreach (var (k, v) in d)
        {
            var ms = v.Select(x => x.Ms).OrderBy(x => x).ToList();
            r.Decorators.Add(new SnDecoDraw(k, v.Count, (int)v.Average(x => x.Chars), v.Max(x => x.Chars), 100 * v.Count(x => x.Chars == 0) / v.Count,
                (int)ms.Average(), ms[(int)(ms.Count * 0.9)]));
        }
        r.Decorators = r.Decorators.OrderByDescending(x => x.AvgChars).ToList();
    }

    public static string Summary(SnBudgetReport r) =>
        $"skyrimnet budget: {r.Requests} requests, {r.Chars:N0} chars (~{r.Chars / 4:N0} tokens) {r.From} - {r.To}; " +
        string.Join(", ", r.Categories.Take(4).Select(c => $"{c.Category} {c.Calls} x {c.AvgChars:N0} = {c.Share}%")) +
        $"; {r.Wins.Count} template(s) shipped by several packs";

    public static string Render(SnBudgetReport r, int blocks = 25)
    {
        var sb = new StringBuilder("# SkyrimNet prompt budget\n\n").AppendLine(Summary(r)).AppendLine();
        sb.AppendLine($"Log: {r.Log}. Sizes in characters (about 4 per token). Section names and sizes only; no prompt text is copied.").AppendLine();
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        sb.AppendLine("## Per request category").AppendLine();
        sb.AppendLine("| category | kind | calls | avg | max | system | history | final | share | unreadable |").AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var c in r.Categories)
            sb.AppendLine($"| {c.Category} | {c.Kind} | {c.Calls} | {c.AvgChars:N0} | {c.MaxChars:N0} | {c.AvgSystem:N0} | {c.AvgHistory:N0} | {c.AvgFinal:N0} | {c.Share}% | {c.ParseFailed} |");
        foreach (var c in r.Categories.Where(c => c.Calls > 0).Take(8))
        {
            sb.AppendLine().AppendLine($"## Sections of {c.Category} ({c.Kind})").AppendLine();
            sb.AppendLine("| slot | section | renders | avg | max | per request | empty | owner templates |").AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var b in c.Blocks.Take(blocks))
                sb.AppendLine($"| {b.Slot} | {b.Header.Replace("|", "\\|")} | {b.Renders} | {b.AvgChars:N0} | {b.MaxChars:N0} | {b.PerRequest:N0} | {b.Empty} | {string.Join("<br>", b.Owners)} |");
        }
        if (r.Submodules.Count > 0)
        {
            sb.AppendLine().AppendLine("## Template characters per submodule (winning copies)").AppendLine();
            sb.AppendLine("| submodule | templates | chars | winning packs |").AppendLine("|---|---|---|---|");
            foreach (var s in r.Submodules) sb.AppendLine($"| {s.Submodule} | {s.Templates} | {s.Chars:N0} | {string.Join(", ", s.Layers)} |");
        }
        if (r.Wins.Count > 0)
        {
            sb.AppendLine().AppendLine("## Templates shipped by several packs (content-registry order: winner first)").AppendLine();
            sb.AppendLine("| template | wins | loses | chars |").AppendLine("|---|---|---|---|");
            foreach (var w in r.Wins.OrderBy(w => w.Path, StringComparer.Ordinal))
                sb.AppendLine($"| {w.Path} | {w.Winner} ({w.WinnerMod}){(w.Pinned ? " PINNED" : "")} | {string.Join("<br>", w.Losers)} | {w.Chars:N0} |");
        }
        if (r.Decorators.Count > 0)
        {
            sb.AppendLine().AppendLine("## Decorator draws").AppendLine();
            sb.AppendLine("| decorator | draws | avg chars | max | empty | avg ms | p90 ms |").AppendLine("|---|---|---|---|---|---|---|");
            foreach (var d in r.Decorators) sb.AppendLine($"| {d.Name} | {d.Draws} | {d.AvgChars:N0} | {d.MaxChars:N0} | {d.ZeroPercent}% | {d.AvgMs} | {d.P90Ms} |");
        }
        return sb.ToString();
    }
}
