using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Chronicle;

/// <summary>One compaction: Original = consecutive history entries of instance Id from Start, all known by the same people
/// (Known: the runtime's who-knows key); Prefix = when and where, built by code from the originals ("[17 Last Seed 4E 201,
/// 09:00 - 19 Last Seed 4E 201, 22:00, Whiterun; Riverwood]"); Seen = the originals' shared " Seen by: ..." tail; Facts =
/// what the summary must keep verbatim (numbers, quoted terms, names); Body = the summary Claude writes; the entry the
/// game gets is Prefix + " " + Body + Seen. Key = the compaction's id (instance, place, a hash of the originals).</summary>
public sealed class Compaction
{
    public string Key { get; set; } = "";
    public string Id { get; set; } = "";
    public int Start { get; set; }
    public string Known { get; set; } = "";
    public List<string> Original { get; set; } = [];
    public string Prefix { get; set; } = "";
    public string Seen { get; set; } = "";
    public List<string> Facts { get; set; } = [];
    public string Body { get; set; } = "";

    public string Summary => $"{Prefix} {Body.Trim()}{Seen}";
}

/// <summary>A compaction plan for one save's Chronicle (state\chronicle\compact\&lt;save&gt;.json).</summary>
public sealed class CompactionPlan
{
    public string Save { get; set; } = "";
    public string Mirror { get; set; } = "";
    public string Made { get; set; } = "";
    public int Keep { get; set; }
    public List<Compaction> Compactions { get; set; } = [];
}

/// <summary>The manual compaction tool (DESIGN S10: no cap; hard facts kept verbatim, verified, the original archived).
/// Code picks what can be compacted - from the readable mirror the runtime writes per save (each entry as stored, with
/// who knows it): runs of consecutive older entries that the same people know (witnesses and hearsay alike), so a summary
/// changes no one's knowledge; the newest Keep entries of each instance stay as they are. Code builds each summary's date /
/// place prefix and its "Seen by" tail and lists the facts the summary must keep; Claude writes only the body (AI where
/// code cannot). Check proves every fact is in the body verbatim; put archives the plan and writes the import file the
/// runtime applies at the next load of that save - only where its entries are still exactly the originals.</summary>
public static class ChronicleCompact
{
    public const string ImportPrefix = "compact-", ArchivePrefix = "archive-";
    private static readonly Regex Entry = new(@"^\[(?<date>\d{1,2} [A-Za-z' ]+ 4E \d+, \d\d:\d\d), (?<place>[^\]]*)\] (?<text>.*?)(?<seen> Seen by: .*\.)?$", RegexOptions.CultureInvariant);
    private static readonly Regex Range = new(@"^\[(?<from>\d{1,2} [A-Za-z' ]+ 4E \d+, \d\d:\d\d) - (?<to>\d{1,2} [A-Za-z' ]+ 4E \d+, \d\d:\d\d), (?<place>[^\]]*)\] (?<text>.*?)(?<seen> Seen by: .*\.)?$", RegexOptions.CultureInvariant);
    private static readonly Regex Number = new(@"(?<![\w.])\d+(?:[.,]\d+)*(?![\w])", RegexOptions.CultureInvariant);
    private static readonly Regex Quoted = new(@"(?<!\w)'([^']{2,}?)'(?!\w)", RegexOptions.CultureInvariant);
    private static readonly Regex Capital = new(@"\b[A-Z][a-z]+(?:[ '-][A-Z][a-z]+)*\b", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "The", "A", "An", "And", "But", "Or", "If", "When", "Then", "She", "He", "They", "It", "Her", "His", "Their", "Its",
        "You", "Your", "We", "Our", "This", "That", "These", "Those", "There", "Here", "Now", "Later", "After", "Before",
        "Began", "Ended", "Decided", "Seen", "By", "On", "In", "At", "To", "Of", "For", "With", "From", "Not", "No", "Yes",
    };

    /// <summary>The mirror files (one per save: SKSE\Plugins\Concord\Chronicle\&lt;save&gt;.json) in MO2's overwrite and in
    /// the installed Chronicle mod, newest first.</summary>
    public static List<string> Mirrors(Mo2.Instance inst)
    {
        var dirs = Deliver.ModPackageInstaller.Folders(inst, ChroniclePackage.Package).Prepend(inst.OverwriteDir)
            .Select(d => Path.Combine(d, "SKSE", "Plugins", "Concord", "Chronicle"));
        return dirs.Where(Directory.Exists).SelectMany(d => new DirectoryInfo(d).GetFiles("*.json"))
            .Where(f => !f.Name.StartsWith(ImportPrefix, StringComparison.OrdinalIgnoreCase) && !f.Name.StartsWith(ArchivePrefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).ToList();
    }

    /// <summary>A JsonUtil file's string lists (keys as JsonUtil wrote them: lower case). Read with JsonDocument, which
    /// accepts the repeated keys hand-edited JsonUtil files sometimes have (the last one wins).</summary>
    public static Dictionary<string, List<string>> StringLists(string file)
    {
        var d = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(file), new JsonDocumentOptions { AllowTrailingCommas = true });
        foreach (var top in doc.RootElement.EnumerateObject())
            if (top.Name.Equals("stringList", StringComparison.OrdinalIgnoreCase) && top.Value.ValueKind == JsonValueKind.Object)
                foreach (var p in top.Value.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Array)
                        d[p.Name] = p.Value.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.ToString()).ToList();
        return d;
    }

    /// <summary>Plans the compactions of one mirror: per instance, runs of at least minRun consecutive entries outside the
    /// newest keep, known by the same people.</summary>
    public static CompactionPlan Plan(string mirror, int keep = 8, int minRun = 3)
    {
        var lists = StringLists(mirror);
        var plan = new CompactionPlan { Save = Path.GetFileNameWithoutExtension(mirror), Mirror = mirror, Made = DateTime.Now.ToString("s"), Keep = keep };
        foreach (var (key, entries) in lists.Where(kv => kv.Key.EndsWith(".entries", StringComparison.OrdinalIgnoreCase)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var id = key[..^".entries".Length];
            if (lists.GetValueOrDefault(id + ".known") is not { } known || known.Count != entries.Count) continue;
            // the participants' names, from the instance's own line ("... | People: captor: Ulfric; victim: Ella | ...")
            var names = new List<string>();
            if (lists.GetValueOrDefault(id)?.FirstOrDefault() is { } whole && Regex.Match(whole, @"People: (?<p>[^|]*)") is { Success: true } pm)
                foreach (var part in pm.Groups["p"].Value.Split(';'))
                    if (part.IndexOf(':') is var c and > 0 && part[(c + 1)..].Trim() is { Length: > 0 } n && n != "unknown") names.Add(n);
            var limit = entries.Count - keep;
            for (var i = 0; i < limit;)
            {
                var j = i + 1;
                while (j < limit && known[j] == known[i]) j++;
                if (j - i >= minRun) plan.Compactions.Add(Make(id, i, entries.Skip(i).Take(j - i).ToList(), known[i], names));
                i = j;
            }
        }
        return plan;
    }

    private static Compaction Make(string id, int start, List<string> original, string known, List<string> names)
    {
        var c = new Compaction { Id = id, Start = start, Original = original, Known = known };
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", original))))[..10].ToLowerInvariant();
        c.Key = $"{id}@{start}+{original.Count}:{hash}";
        string? first = null, last = null, seen = null;
        var places = new List<string>();
        var texts = new List<string>();
        foreach (var e in original)
        {
            string from, to, place, text, tail;
            if (Range.Match(e) is { Success: true } r) (from, to, place, text, tail) = (r.Groups["from"].Value, r.Groups["to"].Value, r.Groups["place"].Value, r.Groups["text"].Value, r.Groups["seen"].Value);
            else if (Entry.Match(e) is { Success: true } m) (from, to, place, text, tail) = (m.Groups["date"].Value, m.Groups["date"].Value, m.Groups["place"].Value, m.Groups["text"].Value, m.Groups["seen"].Value);
            else { texts.Add(e); continue; }
            first ??= from;
            last = to;
            foreach (var p in place.Split("; ")) if (!places.Contains(p)) places.Add(p);
            texts.Add(text);
            seen ??= tail;
        }
        c.Prefix = first == null ? "[earlier]" : $"[{first}{(last != first ? " - " + last : "")}, {string.Join("; ", places)}]";
        c.Seen = seen ?? "";
        c.Facts = Facts(texts, names);
        return c;
    }

    /// <summary>What a summary of these texts must keep verbatim: every number, every quoted term, every name - the known
    /// names (the participants) wherever they stand, other capitalised words where they do not open a sentence and are
    /// not common words.</summary>
    public static List<string> Facts(IEnumerable<string> texts, IEnumerable<string>? names = null)
    {
        var facts = new List<string>();
        void Add(string f) { if (f.Length > 0 && !facts.Contains(f)) facts.Add(f); }
        var known = (names ?? []).Where(n => n.Length > 1).ToList();
        foreach (var t in texts)
        {
            foreach (var n in known.Where(n => t.Contains(n, StringComparison.Ordinal))) Add(n);
            foreach (Match m in Number.Matches(t)) Add(m.Value);
            foreach (Match m in Quoted.Matches(t)) Add(m.Groups[1].Value);
            foreach (Match m in Capital.Matches(t))
            {
                // a sentence's first word ("Ended (freed)") is no name unless it is used as one later
                var before = t[..m.Index].TrimEnd();
                if (before.Length == 0 || before.EndsWith('.') || before.EndsWith(':') || before.EndsWith('!') || before.EndsWith('?')) continue;
                var words = m.Value.Split(' ').Where(w => !Common.Contains(w)).ToList();
                if (words.Count > 0) Add(string.Join(" ", words));
            }
        }
        return facts;
    }

    /// <summary>Problems of a filled plan: a body missing, a fact not kept verbatim, text the runtime would change (double
    /// quotes, backslashes, line breaks), a summary no shorter than the originals.</summary>
    public static List<string> Check(CompactionPlan plan)
    {
        var problems = new List<string>();
        if (SaveName(plan) == null) problems.Add($"the plan's save '{plan.Save}' is no save name (it goes into a file name)");
        if (plan.Compactions.Count == 0) problems.Add("the plan has no compactions");
        foreach (var c in plan.Compactions)
        {
            var where = $"{c.Key}:";
            if (string.IsNullOrWhiteSpace(c.Body)) { problems.Add($"{where} no body written"); continue; }
            if (c.Body.IndexOfAny(['"', '\\', '\n', '\r', '\t']) >= 0) problems.Add($"{where} the body has a double quote, backslash, tab or line break (the runtime would change it)");
            foreach (var f in c.Facts.Where(f => !c.Body.Contains(f, StringComparison.Ordinal))) problems.Add($"{where} the body drops '{f}'");
            if (c.Original.Count < 2) problems.Add($"{where} fewer than two originals");
            if (c.Summary.Length >= c.Original.Sum(o => o.Length)) problems.Add($"{where} the summary ({c.Summary.Length} characters) is no shorter than the originals ({c.Original.Sum(o => o.Length)})");
        }
        foreach (var g in plan.Compactions.GroupBy(c => c.Id))
        {
            var spans = g.OrderBy(c => c.Start).ToList();
            for (var i = 1; i < spans.Count; i++)
                if (spans[i].Start < spans[i - 1].Start + spans[i - 1].Original.Count) problems.Add($"{spans[i].Key}: overlaps {spans[i - 1].Key}");
        }
        return problems;
    }

    /// <summary>The runtime's import file (JsonUtil paths .compactions[i].key / id / start / original[] / summary). The
    /// runtime applies a later compaction of an instance after an earlier one moved its entries up, so each start is
    /// counted after the compactions before it in the same instance.</summary>
    public static string ImportJson(CompactionPlan plan)
    {
        var list = new List<object>();
        foreach (var g in plan.Compactions.GroupBy(c => c.Id))
        {
            var shift = 0;
            foreach (var c in g.OrderBy(c => c.Start))
            {
                list.Add(new { key = c.Key, id = c.Id, start = c.Start - shift, original = c.Original, summary = c.Summary });
                shift += c.Original.Count - 1;
            }
        }
        return JsonSerializer.Serialize(new { compactions = list, made = plan.Made, by = "concord chronicle compact" },
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>The plan's save as a file name, or null when it is empty or holds a folder or a character a file name
    /// cannot (a hand-edited plan must not write beside the Chronicle's folder; review 22 Dec, C8).</summary>
    public static string? SaveName(CompactionPlan plan) =>
        !string.IsNullOrWhiteSpace(plan.Save) && plan.Save is not ("." or "..") && Path.GetFileName(plan.Save) == plan.Save
        && plan.Save.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? plan.Save : null;

    /// <summary>Archives the plan (with its originals) in the workspace and writes the import file into the installed
    /// Chronicle mod (its earlier import file backed up first). Returns the import file's path.</summary>
    public static string Put(CompactionPlan plan, string chronicleMod, string backupsDir)
    {
        var dir = Path.Combine(chronicleMod, "SKSE", "Plugins", "Concord", "Chronicle");
        Directory.CreateDirectory(dir);
        var save = SaveName(plan) ?? throw new InvalidDataException($"the plan's save '{plan.Save}' is no save name - nothing written");
        var target = Path.Combine(dir, ImportPrefix + save + ".json");
        var archive = Path.Combine(backupsDir, $"{DateTime.Now:yyyyMMdd-HHmmss}-chronicle-compact");
        Directory.CreateDirectory(archive);
        Json.Write(Path.Combine(archive, save + ".plan.json"), plan);
        if (File.Exists(target)) Concord.Core.Util.AtomicFile.Copy(target, Path.Combine(archive, Path.GetFileName(target)));
        Concord.Core.Util.AtomicFile.WriteAllText(target, ImportJson(plan), new UTF8Encoding(false));
        return target;
    }
}
