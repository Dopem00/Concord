using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One file a change touched: its path as given, sha256 before and after (either may be unknown; a short prefix
/// from notes is kept as written).</summary>
public sealed class LedgerFile
{
    public string Path { get; set; } = "";
    public string? Old { get; set; }
    public string? New { get; set; }
}

/// <summary>One change to the game setup. Kind deploy | update | setting | mo2 | revert | save-clean; When local time
/// (yyyy-MM-ddTHH:mm:ss), Approx when the source gave only a rough time ("02:0x", a heading's time); Source whose word it
/// was (user | reviewer | lead, or the importer's guess); Ref where an imported entry came from (file:line); Id a hash of the
/// entry's content, so an import run twice adds nothing.</summary>
public sealed class LedgerEntry
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public bool Approx { get; set; }
    public string Kind { get; set; } = "";
    public string What { get; set; } = "";
    public List<LedgerFile> Files { get; set; } = [];
    public string? Why { get; set; }
    public string Source { get; set; } = "lead";
    public string? Backup { get; set; }
    public string? Ref { get; set; }
    public string Recorded { get; set; } = "";
    /// <summary>A correcting entry: the id of the entry it corrects (the ledger is append-only, so a wrong entry is never
    /// edited; Read shows the earlier entry with this one's What / Files / Why, marked corrected, and hides this one).</summary>
    public string? Corrects { get; set; }
    /// <summary>Set by Read on an entry a later one corrected.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Corrected { get; set; }

    public DateTime Time => DateTime.ParseExact(When, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
}

/// <summary>The change ledger (concord ledger): an append-only JSONL file in the workspace (ledger\changes.jsonl), one
/// entry per deploy, mod update, setting change, MO2 write, revert or tool install / remove - what, when, why, whose word, the files with their
/// old / new sha256 and the backup. Entries are added (record, import), never rewritten; bisect and the session report read
/// them to say what changed between two sessions.</summary>
public static partial class Ledger
{
    /// <summary>save-clean: a cleaned copy of a save that 'concord saves clean' made (M19). patch: a patch plugin Concord had
    /// houseCARL write into a new mod folder (fixit links).</summary>
    public static readonly string[] Kinds = ["deploy", "update", "setting", "mo2", "revert", "save-clean", "tool", "patch"];
    /// <summary>Whose word: user | reviewer | lead, plus the reviewer names a private pack sets (setting reviewer_names,
    /// ';'-separated: an entry made on a named reviewer's word keeps that name, lowercase). No person's name is in code.</summary>
    public static string[] Sources => ["user", "reviewer", "lead", .. Names("reviewer_names", null).Select(n => n.ToLowerInvariant())];

    /// <summary>The ';'-separated names of a private-pack setting, else the default.</summary>
    public static List<string> Names(string setting, string? fallback) =>
        (PrivatePack.Setting(setting) ?? fallback ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    public static string FileFor(string workspaceRoot) => System.IO.Path.Combine(workspaceRoot, "ledger", "changes.jsonl");

    private static readonly JsonSerializerOptions Line = new(Json.Options) { WriteIndented = false };

    /// <summary>The entries in file order, corrections applied (a correcting entry's text replaces the one it corrects,
    /// which keeps its place and id); a damaged line is skipped and named in problems. The texts are for showing (Told).
    /// raw: every line as written, for what goes into a history file again.</summary>
    public static List<LedgerEntry> Read(string file, List<string>? problems = null, bool raw = false)
    {
        var all = ReadRaw(file, problems);
        if (!raw) foreach (var e in all) e.What = Told(e.What);
        if (raw || !all.Any(e => e.Corrects != null)) return all;
        var byId = all.Where(e => e.Corrects == null).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var c in all.Where(e => e.Corrects != null))
            if (byId.TryGetValue(c.Corrects!, out var e))
            {
                e.What = c.What;
                if (c.Files.Count > 0) e.Files = c.Files;
                if (c.Why != null) e.Why = c.Why;
                e.Corrected = true;
            }
            else problems?.Add($"correction {c.Id} names entry {c.Corrects}, which the ledger does not hold");
        return all.Where(e => e.Corrects == null).ToList();
    }

    private static List<LedgerEntry> ReadRaw(string file, List<string>? problems)
    {
        var list = new List<LedgerEntry>();
        if (!File.Exists(file)) return list;
        var n = 0;
        foreach (var line in File.ReadLines(file))
        {
            n++;
            if (line.Trim().Length == 0) continue;
            try
            {
                if (JsonSerializer.Deserialize<LedgerEntry>(line, Line) is { } e) list.Add(e);
            }
            catch (JsonException) { problems?.Add($"{System.IO.Path.GetFileName(file)} line {n} is damaged: skipped"); }
        }
        return list;
    }

    // the two sentences SettingChanges writes: "setting MOD: LABEL from A to B (FILE, KEY) in ..." and
    // "undo setting change ID: MOD: LABEL back from B to A"
    private static readonly Regex Set = new(@"^setting (?<who>.+?) from (?<a>.+?) to (?<b>.*) \((?<file>.+), (?<key>[^,]+)\) in ", RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking),
        Undone = new(@"^undo setting change \S+: (?<who>.+?) back from (?<a>.*?) to (?<b>.*?)(; the mod '.*)?$", RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking);

    /// <summary>A line of the history for showing. 0.2.4 and older wrote down the old and the new value of settings that count
    /// as a password or a key now. The file itself is never rewritten.</summary>
    internal static string Told(string what)
    {
        if (what.StartsWith("redo ", StringComparison.Ordinal)) return Extract.Secrets.Hide(what);   // "redo ID: FILE - KEY = VALUE again ..."
        if (!what.StartsWith("setting ", StringComparison.Ordinal) && !what.StartsWith("undo setting change ", StringComparison.Ordinal)) return what;
        var m = Set.Match(what) is { Success: true } s ? s : Undone.Match(what);
        if (!m.Success) return what;
        var (who, key, a, b) = (m.Groups["who"].Value, m.Groups["key"].Value, m.Groups["a"], m.Groups["b"]);
        var label = who[(who.LastIndexOf(": ", StringComparison.Ordinal) is >= 0 and var at ? at + 2 : 0)..];
        bool Secret(string v) => v != "not set" && (Extract.Secrets.Is(label, v) || key.Length > 0 && Extract.Secrets.Is(key, v));
        if (!Secret(a.Value) && !Secret(b.Value)) return what;
        string Cover(string v) => v == "not set" ? v : Extract.Secrets.Mask;
        return what[..a.Index] + Cover(a.Value) + what[(a.Index + a.Length)..b.Index] + Cover(b.Value) + what[(b.Index + b.Length)..];
    }

    /// <summary>Appends the entries whose id the file does not hold yet; returns those added. Never rewrites a line.</summary>
    public static List<LedgerEntry> Append(string file, IEnumerable<LedgerEntry> entries)
    {
        var have = Read(file, raw: true).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var added = new List<LedgerEntry>();
        foreach (var e in entries)
        {
            if (e.Id.Length == 0) e.Id = IdOf(e);
            if (have.Add(e.Id)) added.Add(e);
        }
        if (added.Count == 0) return added;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        // a last line a crash cut short must not swallow the next one
        var cut = false;
        if (File.Exists(file))
            using (var r = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                if (r.Length > 0) { r.Seek(-1, SeekOrigin.End); cut = r.ReadByte() != '\n'; }
        using (var w = new StreamWriter(file, append: true, new UTF8Encoding(false)))
        {
            if (cut) w.WriteLine();
            foreach (var e in added.OrderBy(e => e.When, StringComparer.Ordinal)) w.WriteLine(JsonSerializer.Serialize(e, Line));
        }
        Util.AtomicFile.WrittenForTest?.Invoke();
        return added;
    }

    public static string IdOf(LedgerEntry e)
    {
        var key = $"{e.Kind}|{e.When}|{e.What}|{string.Join(",", e.Files.Select(f => f.Path + ":" + f.New))}|{e.Ref}{(e.Corrects != null ? "|corrects " + e.Corrects : "")}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12].ToLowerInvariant();
    }

    /// <summary>Null for a file that cannot be read, and for a closed one of SkyrimNet, which stays unopened.</summary>
    public static string? Sha256(string path)
    {
        if (SkyrimNet.SnFiles.ClosedFile(path)) return null;
        try
        {
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>An entry for "concord ledger record": each file's new sha256 read from the file now (when it exists and no
    /// new hash is given), the old one as given.</summary>
    public static LedgerEntry Make(string kind, string what, DateTime when, IReadOnlyList<string> files, IReadOnlyList<string?> olds,
        string? why, string source, string? backup)
    {
        if (!Kinds.Contains(kind)) throw new InvalidOperationException($"kind '{kind}': one of {string.Join(", ", Kinds)}");
        if (!Sources.Contains(source)) throw new InvalidOperationException($"source '{source}': one of {string.Join(", ", Sources)}");
        var e = new LedgerEntry
        {
            When = when.ToString("yyyy-MM-ddTHH:mm:ss"), Kind = kind, What = what, Why = why, Source = source, Backup = backup,
            Recorded = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
        };
        for (var i = 0; i < files.Count; i++)
        {
            var f = files[i].Trim();
            if (f.Length == 0) continue;
            e.Files.Add(new LedgerFile { Path = f, Old = i < olds.Count && olds[i] is { Length: > 0 } o ? o.ToLowerInvariant() : null, New = File.Exists(f) ? Sha256(f) : null });
        }
        e.Id = IdOf(e);
        return e;
    }

    public static List<LedgerEntry> Between(IEnumerable<LedgerEntry> all, DateTime? from, DateTime? to) =>
        all.Where(e => (from == null || e.Time >= from) && (to == null || e.Time <= to)).OrderBy(e => e.When, StringComparer.Ordinal).ToList();

    // ---------------------------------------------------------------- import: notes (Markdown change logs)

    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    [GeneratedRegex(@"\b(\d{1,2}) (Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)\b")]
    private static partial Regex DayMonth();
    [GeneratedRegex(@"~?(\d\d):(\d)([0-9x])(?::(\d\d))?")]
    private static partial Regex Clock();
    [GeneratedRegex(@"^\s*[-*]\s+(?:~?(\d\d):(\d)([0-9x])(?::(\d\d))?(?:-\d\d:\d[0-9x])?\s+)?(.*)$")]
    private static partial Regex Bullet();
    [GeneratedRegex(@"\b(?:revert(?:ed)?|rolled back|roll back|restored|back to|undid|undone)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RevertWords();
    [GeneratedRegex(@"\d[\w.]*\s*->\s*\d|\bupdated?\b", RegexOptions.IgnoreCase)]
    private static partial Regex UpdateWords();
    [GeneratedRegex(@"plugins\.txt|modlist|\b(?:re-?)?ticked\b|\bunticked\b|\bMO2\b|\bpriority\b|load order", RegexOptions.IgnoreCase)]
    private static partial Regex Mo2Words();
    [GeneratedRegex(@"\.ini\b|settings\.json|\.yaml\b|\.toml\b|\b[A-Za-z][\w.]*\s*=\s*\S|\bMCM\b", RegexOptions.IgnoreCase)]
    private static partial Regex SettingWords();
    [GeneratedRegex(@"\bdeploy(?:ed)?\b|\.dll\b|\.pex\b|\.es[pml]\b|\bin mods/|\bsha256?\b|\bsha-checked\b", RegexOptions.IgnoreCase)]
    private static partial Regex DeployWords();
    [GeneratedRegex(@"\b(?:asked|declined|question|proposal|PROPOSE|finding|report says|hunt|waits? for|waiting for|not yet deployed|owed|OPEN\b|TODO|next:|PASSED|FAILED|CRASH\b|CTD\b|HANG\b|freeze|READY\b|RESULTS|research|POSTED|plan:|ROOT CAUSE|lanes? started|is newest)", RegexOptions.IgnoreCase)]
    private static partial Regex NotAChange();
    // a line about what happened in play (characters, scenes, prompts' content) is no setup change: never copied
    [GeneratedRegex(@"\b(?:kinks?|sex|sexual|incest\w*|daughters?|rape\w*|child\w*|teens?|slaves?|whores?|naked|nude|fetish\w*|breed\w*|lewd|explicit|uncensored|tame)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PlayContent();
    // a line that reports the user's words or play needs a change verb to count
    [GeneratedRegex(@"\b(?:switched|set|ticked|unticked|moved|restored|reverted|deployed|installed|changed|turned|enabled|disabled|updated)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ChangeVerb();
    // file name characters include & and + (Adamant_T&B_Patch.esp, C++ names); a name with spaces is cut at the last space
    [GeneratedRegex(@"(?:[A-Za-z]:[/\\])?(?:[\w\-.&+]+[/\\])*[\w\-.&+]+\.(?:dll|pdb|ini|esp|esm|esl|json|pex|psc|yaml|yml|toml|prompt|bsa|db|txt|exe)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FilePath();
    [GeneratedRegex(@"\b([0-9a-f]{8,64})(?:\.\.\.)?\s*->\s*([0-9a-f]{8,64})\b")]
    private static partial Regex ShaPair();
    [GeneratedRegex(@"(?:[A-Za-z]:[/\\][\w\-. /\\]*?)?\bBackups[/\\][\w\-.]+(?:[/\\][\w\-.]+)*")]
    private static partial Regex BackupPath();
    // single quotes only as quote marks: not an apostrophe inside or at the end of a word (kryptopyr's, Bob's, mods');
    // inside a quote, an in-word apostrophe is part of it ('let's try once')
    [GeneratedRegex(@"""[^""]*""|“[^”]*”|(?<![\w])'(?:[^'\n]|(?<=\w)'(?=\w)){2,}?'(?![\w])")]
    private static partial Regex Quoted();

    /// <summary>Change entries from a Markdown change log such as the lead's AFTER_TEST_BUILDS notes: "## 18 Dec ~01:35 -
    /// title" sections give the day (and a rough time), "- 17:1x text" bullets the changes. A bullet counts when it names a
    /// change (a revert, a version arrow, a plugins / modlist write, a setting, a deployed file) and is no question or
    /// finding. What = its first clause with quoted words cut, so no one's words or in-game text are copied.</summary>
    public static List<LedgerEntry> ImportNotes(string path, int year, DateTime? since = null)
    {
        var list = new List<LedgerEntry>();
        DateTime? day = null;
        TimeSpan headTime = TimeSpan.Zero;
        var headApprox = true;
        string? why = null, headSource = null;
        TimeSpan? lastTime = null;
        var n = 0;
        var name = System.IO.Path.GetFileName(path);
        foreach (var raw in File.ReadLines(path))
        {
            n++;
            if (raw.StartsWith("## ", StringComparison.Ordinal) || raw.StartsWith("# ", StringComparison.Ordinal))
            {
                var dm = DayMonth().Match(raw);
                day = dm.Success ? new DateTime(year, Array.IndexOf(Months, dm.Groups[2].Value) + 1, int.Parse(dm.Groups[1].Value)) : null;
                var cm = Clock().Match(raw);
                headTime = cm.Success ? ClockOf(cm, out headApprox) : TimeSpan.Zero;
                if (!cm.Success) headApprox = true;
                lastTime = null;
                why = Clean(Regex.Replace(raw.TrimStart('#', ' '), @"^\d{1,2} \w{3}\s*~?(?:\d\d:\d[0-9x](?:-\d\d:\d[0-9x])?)?\s*-?\s*", ""), 120);
                headSource = SourceOf(raw);
                continue;
            }
            if (day == null) continue;
            var b = Bullet().Match(raw);
            if (!b.Success || raw.StartsWith("  ", StringComparison.Ordinal) && !raw.TrimStart().StartsWith("- ", StringComparison.Ordinal)) continue;
            // a bullet without its own time is about as late as the last timed one of its section (notes run in order)
            var approx = headApprox;
            var time = lastTime ?? headTime;
            if (lastTime != null) approx = true;
            if (b.Groups[1].Success)
                lastTime = time = ClockOf(b.Groups[1].Value, b.Groups[2].Value, b.Groups[3].Value, b.Groups[4].Success ? b.Groups[4].Value : null, out approx);
            // notes copied from a web page or HTML keep "&amp;" for "&" (file names like T&B_Patch.esp)
            var text = b.Groups[5].Value.Replace("&amp;", "&");
            var kind = KindOf(text);
            if (kind == null) continue;
            var when = day.Value + time;
            if (since != null && when < since) continue;
            var e = new LedgerEntry
            {
                When = when.ToString("yyyy-MM-ddTHH:mm:ss"), Approx = approx, Kind = kind, What = Clean(text, 200), Why = why,
                Source = SourceOf(text) ?? headSource ?? "user", Ref = $"{name}:{n}", Recorded = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
            };
            var files = FilePath().Matches(Quoted().Replace(text, " ")).Select(m => m.Value).Where(f => !f.StartsWith("Backups", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
            e.Files = files.Select(f => new LedgerFile { Path = f }).ToList();
            if (ShaPair().Match(text) is { Success: true } sp)
            {
                if (e.Files.Count == 0) e.Files.Add(new LedgerFile { Path = "" });
                e.Files[0].Old = sp.Groups[1].Value;
                e.Files[0].New = sp.Groups[2].Value;
            }
            if (BackupPath().Match(text) is { Success: true } bp) e.Backup = bp.Value.TrimEnd('.', ',', ')');
            e.Id = IdOf(e);
            list.Add(e);
        }
        return list;
    }

    /// <summary>Correcting entries for imported entries whose notes line (same file name and line) now reads differently:
    /// each carries the fresh text / files and Corrects = the old id. An entry already corrected to the same text gets none.</summary>
    public static List<LedgerEntry> Repairs(IReadOnlyList<LedgerEntry> have, IReadOnlyList<LedgerEntry> fresh)
    {
        var byRef = fresh.Where(e => e.Ref != null).GroupBy(e => e.Ref!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var list = new List<LedgerEntry>();
        foreach (var old in have.Where(e => e.Ref != null))
        {
            if (!byRef.TryGetValue(old.Ref!, out var now) || now.When != old.When) continue;
            static string FilesKey(LedgerEntry e) => string.Join("|", e.Files.Select(f => f.Path));
            if (now.What == old.What && FilesKey(now) == FilesKey(old)) continue;
            var c = new LedgerEntry
            {
                When = old.When, Approx = old.Approx, Kind = old.Kind, What = now.What, Files = now.Files, Why = now.Why, Source = old.Source,
                Backup = old.Backup, Ref = old.Ref, Recorded = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"), Corrects = old.Id,
            };
            c.Id = IdOf(c);
            list.Add(c);
        }
        return list;
    }

    private static TimeSpan ClockOf(Match m, out bool approx) =>
        ClockOf(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Success ? m.Groups[4].Value : null, out approx);

    private static TimeSpan ClockOf(string hh, string m1, string m2, string? ss, out bool approx)
    {
        approx = m2 == "x";
        var h = Math.Min(23, int.Parse(hh));
        var min = int.Parse(m1) * 10 + (approx ? 0 : int.Parse(m2));
        return new TimeSpan(h, Math.Min(59, min), ss != null ? int.Parse(ss) : 0);
    }

    /// <summary>The change kind a note's line names, or null for a line that is no change.</summary>
    public static string? KindOf(string text)
    {
        var strong = FilePath().IsMatch(text) || ShaPair().IsMatch(text) || BackupPath().IsMatch(text);
        if (NotAChange().IsMatch(text) && !strong) return null;
        if (PlayContent().IsMatch(FilePath().Replace(text, " "))) return null;
        if (Regex.IsMatch(text, @"^\W*(?:USER\b|user:)") && !ChangeVerb().IsMatch(text)) return null;
        if (Regex.IsMatch(text, @"\bnot yet deployed\b|\bwaiting for\b", RegexOptions.IgnoreCase)) return null;
        if (RevertWords().IsMatch(text)) return "revert";
        // a version arrow (1.9.2 -> 1.9.3), not a file's sha256 arrow (69111cfc -> 800d067c)
        if (Regex.IsMatch(ShaPair().Replace(text, " "), @"\d[\w.]*\s*->\s*\d")) return "update";
        if (Mo2Words().IsMatch(text)) return "mo2";
        if (SettingWords().IsMatch(text)) return "setting";
        if (DeployWords().IsMatch(text)) return "deploy";
        if (UpdateWords().IsMatch(text) && strong) return "update";
        return null;
    }

    /// <summary>Whose word a note's line names: a reviewer the pack names (reviewer_names), else the user ("user" / "USER",
    /// or the names the pack's user_names setting gives), else unknown.</summary>
    public static string? SourceOf(string text)
    {
        foreach (var r in Names("reviewer_names", null))
            if (Regex.IsMatch(text, $@"\b{Regex.Escape(r)}\b")) return r.ToLowerInvariant();
        var users = Names("user_names", null).Prepend("user").Prepend("USER").Select(Regex.Escape);
        return Regex.IsMatch(text, $@"\b(?:{string.Join("|", users)})\b") ? "user" : null;
    }

    /// <summary>Quoted words left out on purpose (a quote is someone's own words, not the change): each quote becomes ".."
    /// in its brackets; an apostrophe inside or after a word is no quote. Markdown emphasis dropped, cut at the first clause
    /// end past 40 characters.</summary>
    public static string Clean(string text, int max)
    {
        var s = Quoted().Replace(text, "\"..\"").Replace("**", "").Replace("`", "").Trim();
        var spans = Quoted().Matches(s).Select(m => (m.Index, End: m.Index + m.Length)).ToList();
        var cut = s.Length;
        for (var i = 40; i < s.Length - 1; i++)
            if ((s[i] == ';' || s[i] == '.' && s[i + 1] == ' ') && !spans.Any(q => i > q.Index && i < q.End)) { cut = i; break; }
        s = s[..cut].Trim();
        return s.Length > max ? s[..max].TrimEnd() + "..." : s;
    }

    /// <summary>Concord's own words for an entry: the names in quotes stay (Clean is for a user's or a note's words).</summary>
    public static string Own(string text, int max)
    {
        var s = text.ReplaceLineEndings(" ").Trim();
        return s.Length > max ? s[..max].TrimEnd() + "..." : s;
    }

    // ---------------------------------------------------------------- import: MO2 profile backups

    private sealed record ModlistLine(string Name, char State);

    private static List<ModlistLine> ReadModlist(string path) =>
        File.ReadLines(path).Where(l => l.Length > 1 && l[0] is '+' or '-' or '*').Select(l => new ModlistLine(l[1..].Trim(), l[0])).ToList();

    /// <summary>What changed from one modlist to the next: mods turned on / off, added, removed, moved (MO2 lists the
    /// highest priority first).</summary>
    public static string? ModlistDiff(string before, string after, out List<string> names)
    {
        var a = ReadModlist(before);
        var b = ReadModlist(after);
        var am = a.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().State, StringComparer.OrdinalIgnoreCase);
        var bm = b.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().State, StringComparer.OrdinalIgnoreCase);
        var on = b.Where(x => x.State == '+' && am.TryGetValue(x.Name, out var s) && s == '-').Select(x => x.Name).ToList();
        var off = b.Where(x => x.State == '-' && am.TryGetValue(x.Name, out var s) && s == '+').Select(x => x.Name).ToList();
        var added = b.Where(x => !am.ContainsKey(x.Name)).Select(x => (x.State == '+' ? "" : "(off) ") + x.Name).ToList();
        var removed = a.Where(x => !bm.ContainsKey(x.Name)).Select(x => x.Name).ToList();
        var commonA = a.Where(x => bm.ContainsKey(x.Name)).Select(x => x.Name).ToList();
        var commonB = b.Where(x => am.ContainsKey(x.Name)).Select(x => x.Name).ToList();
        var moved = Moved(commonA, commonB);
        names = on.Concat(off).Concat(added.Select(x => x.Replace("(off) ", ""))).Concat(removed).Concat(moved).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (on.Count + off.Count + added.Count + removed.Count + moved.Count == 0) return null;
        static string Part(string label, List<string> l) => l.Count == 0 ? "" : $"{label} {l.Count} ({string.Join(", ", l.Take(6))}{(l.Count > 6 ? ", ..." : "")}); ";
        return (Part("on", on) + Part("off", off) + Part("added", added) + Part("removed", removed) + Part("moved", moved)).TrimEnd(' ', ';');
    }

    /// <summary>The mods that changed place: those outside one longest common order of the two lists.</summary>
    public static List<string> Moved(List<string> a, List<string> b)
    {
        if (a.SequenceEqual(b, StringComparer.OrdinalIgnoreCase)) return [];
        // longest increasing subsequence of the new positions in the old order (patience sort), O(n log n)
        var pos = b.Select((x, i) => (x, i)).ToDictionary(t => t.x, t => t.i, StringComparer.OrdinalIgnoreCase);
        var seq = a.Select(x => pos[x]).ToArray();
        var tails = new List<int>();
        var tailIdx = new List<int>();
        var prev = new int[seq.Length];
        for (var i = 0; i < seq.Length; i++)
        {
            var lo = 0;
            var hi = tails.Count;
            while (lo < hi) { var mid = (lo + hi) / 2; if (tails[mid] < seq[i]) lo = mid + 1; else hi = mid; }
            prev[i] = lo > 0 ? tailIdx[lo - 1] : -1;
            if (lo == tails.Count) { tails.Add(seq[i]); tailIdx.Add(i); }
            else { tails[lo] = seq[i]; tailIdx[lo] = i; }
        }
        var keep = new HashSet<int>();
        for (var k = tailIdx.Count > 0 ? tailIdx[^1] : -1; k >= 0; k = prev[k]) keep.Add(k);
        return a.Where((_, i) => !keep.Contains(i)).ToList();
    }

    [GeneratedRegex(@"^modlist_(\d{4}-\d\d-\d\d)_(\d\d)-(\d\d)-(\d\d)\.txt$", RegexOptions.IgnoreCase)]
    private static partial Regex AutoBackup();

    /// <summary>MO2 entries from a profile folder: each pair of consecutive automatic modlist backups (AutoModlistBackups)
    /// and the last one against modlist.txt now as one "mo2" entry (what turned on / off, was added, removed or moved);
    /// every *.bak* copy of plugins.txt / loadorder.txt / modlist.txt as a backup point (when it was taken).</summary>
    public static List<LedgerEntry> ImportMo2(string profileDir, DateTime? since = null)
    {
        var list = new List<LedgerEntry>();
        var profile = System.IO.Path.GetFileName(profileDir.TrimEnd('\\', '/'));
        var auto = System.IO.Path.Combine(profileDir, "AutoModlistBackups");
        var snaps = new List<(DateTime When, string Path)>();
        if (Directory.Exists(auto))
            foreach (var f in Directory.GetFiles(auto, "modlist_*.txt"))
                if (AutoBackup().Match(System.IO.Path.GetFileName(f)) is { Success: true } m)
                    snaps.Add((DateTime.ParseExact($"{m.Groups[1].Value} {m.Groups[2].Value}:{m.Groups[3].Value}:{m.Groups[4].Value}", "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), f));
        snaps = snaps.OrderBy(s => s.When).ToList();
        var current = System.IO.Path.Combine(profileDir, "modlist.txt");
        if (File.Exists(current) && snaps.Count > 0 && File.GetLastWriteTime(current) > snaps[^1].When) snaps.Add((File.GetLastWriteTime(current), current));
        for (var i = 1; i < snaps.Count; i++)
        {
            if (since != null && snaps[i].When < since) continue;
            if (ModlistDiff(snaps[i - 1].Path, snaps[i].Path, out _) is not { } diff) continue;
            var e = new LedgerEntry
            {
                When = snaps[i].When.ToString("yyyy-MM-ddTHH:mm:ss"), Approx = true, Kind = "mo2", What = $"modlist ({profile}): {diff}",
                Why = $"between MO2's modlist backups {snaps[i - 1].When:yyyy-MM-dd HH:mm:ss} and {snaps[i].When:HH:mm:ss}", Source = "lead",
                Backup = snaps[i - 1].Path, Ref = System.IO.Path.GetFileName(snaps[i].Path), Recorded = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
                Files = [new LedgerFile { Path = current, Old = Sha256(snaps[i - 1].Path), New = Sha256(snaps[i].Path) }],
            };
            e.Id = IdOf(e);
            list.Add(e);
        }
        if (Directory.Exists(profileDir))
            foreach (var f in new DirectoryInfo(profileDir).GetFiles("*.bak*").Concat(new DirectoryInfo(profileDir).GetFiles("*.b3*"))
                         .Where(f => Regex.IsMatch(f.Name, @"^(plugins|loadorder|modlist)\.txt\.", RegexOptions.IgnoreCase)))
            {
                if (since != null && f.LastWriteTime < since) continue;
                var target = f.Name[..(f.Name.IndexOf(".txt", StringComparison.OrdinalIgnoreCase) + 4)];
                var e = new LedgerEntry
                {
                    When = f.LastWriteTime.ToString("yyyy-MM-ddTHH:mm:ss"), Approx = true, Kind = "mo2",
                    What = $"backup of {target} ({profile}) taken before a write: {f.Name[(target.Length + 1)..]}", Source = "lead",
                    Backup = f.FullName, Ref = f.Name, Recorded = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
                    Files = [new LedgerFile { Path = System.IO.Path.Combine(profileDir, target), Old = Sha256(f.FullName) }],
                };
                e.Id = IdOf(e);
                list.Add(e);
            }
        return list.OrderBy(e => e.When, StringComparer.Ordinal).ToList();
    }

    /// <summary>Backup folders (a Backups root: one folder per change, named for it) as backup points: the folder's time is
    /// about when the change was made; "revert" in the name makes it a revert, an ini / settings / mcm name a setting.</summary>
    public static List<LedgerEntry> ImportBackups(string root, DateTime? since = null)
    {
        var list = new List<LedgerEntry>();
        if (!Directory.Exists(root)) return list;
        foreach (var d in new DirectoryInfo(root).GetFileSystemInfos())
        {
            var when = d.LastWriteTime;
            if (since != null && when < since) continue;
            var lower = d.Name.ToLowerInvariant();
            var kind = lower.Contains("revert") || lower.Contains("restore") ? "revert"
                : Regex.IsMatch(lower, @"ini|settings|mcm|yaml|json|prefs|config") ? "setting"
                : Regex.IsMatch(lower, @"upd|update") ? "update" : "deploy";
            var e = new LedgerEntry
            {
                When = when.ToString("yyyy-MM-ddTHH:mm:ss"), Approx = true, Kind = kind, What = $"backup point {d.Name}", Source = "lead",
                Backup = d.FullName, Ref = d.Name, Recorded = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
            };
            e.Id = IdOf(e);
            list.Add(e);
        }
        return list.OrderBy(e => e.When, StringComparer.Ordinal).ToList();
    }

    // ---------------------------------------------------------------- text

    public static string Short(LedgerEntry e) => (e.Corrected ? "(corrected) " : "") + ShortText(e);

    private static string ShortText(LedgerEntry e) =>
        $"{e.When.Replace('T', ' ')[..16]}{(e.Approx ? "~" : "")} [{e.Kind}] {e.What}" +
        (e.Files.Count > 0 && e.Files.Any(f => f.Path.Length > 0) ? $" ({string.Join(", ", e.Files.Where(f => f.Path.Length > 0).Take(3).Select(f => System.IO.Path.GetFileName(f.Path)))})" : "") +
        $" <{e.Source}>";

    public static string Render(IReadOnlyList<LedgerEntry> entries, string title)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {title}").AppendLine();
        sb.AppendLine("~ = rough time (the source gave \"02:0x\" or only its section's time). Files: old -> new sha256 (first 12). " +
                      "\"..\" = a quote left out on purpose (imports copy no one's quoted words).").AppendLine();
        sb.AppendLine("| when | kind | what | files | source | backup | ref |").AppendLine("|---|---|---|---|---|---|---|");
        foreach (var e in entries)
        {
            var files = string.Join("<br>", e.Files.Select(f => $"{(f.Path.Length > 0 ? System.IO.Path.GetFileName(f.Path) : "?")}" +
                                                                  (f.Old != null || f.New != null ? $" {Sh(f.Old)} -> {Sh(f.New)}" : "")));
            sb.AppendLine($"| {e.When.Replace('T', ' ')}{(e.Approx ? "~" : "")} | {e.Kind} | {(e.Corrected ? "(corrected) " : "")}{e.What.Replace("|", "/")}{(e.Why != null ? $" <br>why: {e.Why.Replace("|", "/")}" : "")} | {files.Replace("|", "/")} | {e.Source} | {e.Backup?.Replace("|", "/")} | {e.Ref}{(e.Corrects != null ? $" (corrects {e.Corrects})" : "")} |");
        }
        return sb.ToString();
    }

    private static string Sh(string? sha) => sha == null ? "?" : sha.Length > 12 ? sha[..12] : sha;
}
