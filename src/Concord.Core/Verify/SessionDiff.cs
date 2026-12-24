using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>A point the user (or a check) called good: "it worked here" (concord ledger mark-good). Snapshot = the folder
/// holding copies of the profile's modlist.txt / plugins.txt / loadorder.txt at that moment, when there was a profile.</summary>
public sealed class GoodMark
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public string? Note { get; set; }
    public string Source { get; set; } = "user";
    /// <summary>The newest game session when it was marked (an id like 2026-12-18_09-58), or null.</summary>
    public string? Session { get; set; }
    public string? Profile { get; set; }
    public string? Snapshot { get; set; }

    public DateTime Time => DateTime.ParseExact(When, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
}

/// <summary>Where "since it last worked" starts. Kind mark | session | entry | time.</summary>
public sealed class SinceAnchor
{
    public string Kind { get; set; } = "";
    public string? Id { get; set; }
    public string When { get; set; } = "";
    /// <summary>In plain words: "last crash-free run, session 2026-12-20_20-02", "marked good: before the ENB swap".</summary>
    public string Label { get; set; } = "";
}

/// <summary>One mod or plugin whose net state differs from the anchor. Change added | removed | enabled | disabled | reordered.</summary>
public sealed class NetListChange
{
    public string Name { get; set; } = "";
    public string Change { get; set; } = "";
    /// <summary>For an added one: whether it came in switched off.</summary>
    public bool? Off { get; set; }
}

/// <summary>One file (or one change without files) changed after the anchor, its entries folded: Old = the first entry's old
/// sha256, New = the last one's new. Kind install | update | deploy | tool | setting | revert | save-clean.</summary>
public sealed class NetChange
{
    public string Kind { get; set; } = "";
    public string What { get; set; } = "";
    public List<string> Files { get; set; } = [];
    public string? Old { get; set; }
    public string? New { get; set; }
    public int Times { get; set; }
    public string First { get; set; } = "";
    public string Last { get; set; } = "";
    public List<string> Entries { get; set; } = [];
}

/// <summary>Crashes after the anchor with one signature (exception + where it crashed, as 'concord crashes' groups them).
/// New = never seen at or before the anchor; Before = how often it was.</summary>
public sealed class CrashSince
{
    public string Signature { get; set; } = "";
    public int Count { get; set; }
    public int Before { get; set; }
    public bool New { get; set; }
    public string? First { get; set; }
    public string? Last { get; set; }
    public List<string> Files { get; set; } = [];
}

/// <summary>concord ledger since-good: the net change between the last point the setup worked and now.</summary>
public sealed class SinceGoodReport
{
    public SinceAnchor? Anchor { get; set; }
    public string Now { get; set; } = "";
    /// <summary>Where the mod / plugin changes come from: lists (the lists at the anchor against the profile now, exact) |
    /// ledger (the ledger's MO2 entries read as text, folded; may be partial) | none (no list change recorded).</summary>
    public string ListSource { get; set; } = "none";
    /// <summary>The files the lists at the anchor were read from.</summary>
    public List<string> Baseline { get; set; } = [];
    public List<NetListChange> Mods { get; set; } = [];
    public List<NetListChange> Plugins { get; set; } = [];
    public List<NetChange> Installs { get; set; } = [];
    public List<NetChange> Settings { get; set; } = [];
    public List<NetChange> Reverts { get; set; } = [];
    public List<NetChange> Saves { get; set; } = [];
    /// <summary>Files changed and then put back to the hash they had before (net: no change), with how often.</summary>
    public List<string> BackAsBefore { get; set; } = [];
    public List<CrashSince> Crashes { get; set; } = [];
    public int Entries { get; set; }
    public List<string> Notes { get; set; } = [];
    public string Summary { get; set; } = "";
}

/// <summary>Everything SinceGood.Analyze reads, gathered by the caller (the command line reads the files; tests build it).</summary>
public sealed class SinceGoodInput
{
    public IReadOnlyList<LedgerEntry> Entries { get; init; } = [];
    public IReadOnlyList<GoodMark> Marks { get; init; } = [];
    public IReadOnlyList<GameSession> Sessions { get; init; } = [];
    public IReadOnlyList<CrashLog> Crashes { get; init; } = [];
    /// <summary>The workspace's MO2 profile folder (its lists now), or null.</summary>
    public string? ProfileDir { get; init; }
    /// <summary>--since: a mark id ("good" = the newest), a ledger entry id, a session (1 = newest, an id) or a time.</summary>
    public string? Since { get; init; }
    public DateTime Now { get; init; } = DateTime.Now;
}

/// <summary>"What changed since it last worked" (ROADMAP 4.3), all code: the anchor is the newer of the last good mark and
/// the end of the last game session that did not crash (no crash log inside it, BlackBox did not call its end unclean), or
/// --since; then the net change from there: mods / plugins added, removed, switched, reordered (the lists at the anchor -
/// a mark's snapshot, else the backup the first MO2 write after it took - against the profile now; else the ledger's MO2
/// entries folded so a mod switched on and off again cancels out), installs / updates / deploys / settings / reverts with a
/// file changed and changed back dropped, and the crashes after it by signature, new or recurring.</summary>
public static partial class SinceGood
{
    public static readonly string[] ListFiles = ["modlist.txt", "plugins.txt", "loadorder.txt"];

    public static string MarksFile(string workspaceRoot) => Path.Combine(workspaceRoot, "ledger", "good.jsonl");
    public static string SnapshotsDir(string workspaceRoot) => Path.Combine(workspaceRoot, "ledger", "good");

    private static readonly JsonSerializerOptions Line = new(Json.Options) { WriteIndented = false };

    // ---------------------------------------------------------------- good marks

    public static List<GoodMark> ReadMarks(string file, List<string>? problems = null)
    {
        var list = new List<GoodMark>();
        if (!File.Exists(file)) return list;
        var n = 0;
        foreach (var line in File.ReadLines(file))
        {
            n++;
            if (line.Trim().Length == 0) continue;
            try
            {
                if (JsonSerializer.Deserialize<GoodMark>(line, Line) is { When.Length: > 0 } m) list.Add(m);
            }
            catch (JsonException) { problems?.Add($"{Path.GetFileName(file)} line {n} is damaged: skipped"); }
        }
        return list.OrderBy(m => m.When, StringComparer.Ordinal).ToList();
    }

    /// <summary>Marks now as known good: copies the profile's lists (those it has) to ledger\good\ID and appends the mark to
    /// ledger\good.jsonl (append-only, like the change ledger). The caller holds the workspace lock.</summary>
    public static GoodMark Mark(string workspaceRoot, string? note, DateTime now, string? profileDir, string? session, string source = "user")
    {
        var file = MarksFile(workspaceRoot);
        var have = ReadMarks(file).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var id = $"good-{now:yyyyMMdd-HHmmss}";
        for (var i = 2; have.Contains(id); i++) id = $"good-{now:yyyyMMdd-HHmmss}-{i}";
        var m = new GoodMark
        {
            Id = id, When = now.ToString("yyyy-MM-ddTHH:mm:ss"), Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), Source = source,
            Session = session, Profile = profileDir != null ? Path.GetFileName(profileDir.TrimEnd('\\', '/')) : null,
        };
        if (profileDir != null && ListFiles.Any(f => File.Exists(Path.Combine(profileDir, f))))
        {
            var dir = Path.Combine(SnapshotsDir(workspaceRoot), id);
            Directory.CreateDirectory(dir);
            foreach (var f in ListFiles.Where(f => File.Exists(Path.Combine(profileDir, f))))
                File.Copy(Path.Combine(profileDir, f), Path.Combine(dir, f), overwrite: true);
            m.Snapshot = dir;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var w = new StreamWriter(file, append: true, new UTF8Encoding(false));
        w.WriteLine(JsonSerializer.Serialize(m, Line));
        return m;
    }

    // ---------------------------------------------------------------- the anchor

    /// <summary>A session that worked: no crash log inside it (start .. its window end) and BlackBox did not say it ended
    /// uncleanly.</summary>
    public static bool CrashFree(GameSession s, IReadOnlyList<CrashLog> crashes) =>
        !crashes.Any(c => CrashTime(c) is { } t && t >= s.Start && t <= (s.WindowEnd > s.End ? s.WindowEnd : s.End)) &&
        !(s.EndedNote?.Contains("not end cleanly", StringComparison.OrdinalIgnoreCase) ?? false);

    private static DateTime? CrashTime(CrashLog c) => c.Time ?? CrashLogs.NameTime(c.File);

    /// <summary>The anchor: --since when given (null + error when it names nothing), else the newer of the last good mark and
    /// the last crash-free session's end (a mark wins a tie), else null.</summary>
    public static SinceAnchor? Anchor(SinceGoodInput input, out string? error)
    {
        error = null;
        if (input.Since is { } since)
        {
            var text = since.Trim();
            var mark = text.Equals("good", StringComparison.OrdinalIgnoreCase) ? input.Marks.LastOrDefault()
                : input.Marks.FirstOrDefault(m => m.Id.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (mark != null) return FromMark(mark);
            if (text.Equals("good", StringComparison.OrdinalIgnoreCase)) { error = "no good mark yet: 'concord ledger mark-good' sets one"; return null; }
            if (Regex.IsMatch(text, "^[0-9a-f]{6,12}$", RegexOptions.IgnoreCase))
            {
                var hits = input.Entries.Where(e => e.Id.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 1)
                    return new SinceAnchor { Kind = "entry", Id = hits[0].Id, When = hits[0].When, Label = $"after ledger entry {hits[0].Id} ({Ledger.Clean(hits[0].What, 60)})" };
                if (hits.Count > 1) { error = $"'{text}' starts {hits.Count} ledger entry ids: give more of it"; return null; }
            }
            if (Regex.IsMatch(text, @"^\d{1,2}$|^\d{4}-\d\d-\d\d_\d\d-\d\d$") && SessionReport.Pick(input.Sessions.ToList(), text) is { } s)
                return FromSession(s, input.Crashes, "session");
            if (SessionReport.When(text, input.Now) is { } t)
                return new SinceAnchor { Kind = "time", When = t.ToString("yyyy-MM-ddTHH:mm:ss"), Label = $"{t:yyyy-MM-dd HH:mm}" };
            error = $"'{text}' is no good mark, ledger entry id, session or time (HH:mm, yyyy-MM-dd [HH:mm], 1 = the newest session, an id)";
            return null;
        }
        var lastMark = input.Marks.Where(m => m.Time <= input.Now).MaxBy(m => m.Time);
        var lastGood = input.Sessions.Where(s => s.End <= input.Now && CrashFree(s, input.Crashes)).MaxBy(s => s.End);
        if (lastMark == null && lastGood == null) return null;
        if (lastGood == null || lastMark != null && lastMark.Time >= lastGood.End) return FromMark(lastMark!);
        return FromSession(lastGood, input.Crashes, "last crash-free run");
    }

    private static SinceAnchor FromMark(GoodMark m) => new()
    {
        Kind = "mark", Id = m.Id, When = m.When, Label = $"marked good{(m.Note != null ? ": " + m.Note : "")}",
    };

    private static SinceAnchor FromSession(GameSession s, IReadOnlyList<CrashLog> crashes, string what) => new()
    {
        Kind = "session", Id = s.Id, When = s.End.ToString("yyyy-MM-ddTHH:mm:ss"),
        Label = $"{what}, session {s.Id}{(what == "session" && !CrashFree(s, crashes) ? " (it crashed)" : "")}",
    };

    // ---------------------------------------------------------------- the analysis

    public static SinceGoodReport Analyze(SinceGoodInput input)
    {
        var r = new SinceGoodReport { Now = input.Now.ToString("yyyy-MM-ddTHH:mm:ss") };
        var anchor = Anchor(input, out var error);
        if (error != null) throw new InvalidOperationException(error);
        if (anchor == null)
        {
            r.Notes.Add("no anchor: no good mark and no game session that ended without a crash ('concord ledger mark-good' marks now as good; " +
                        "--since TIME|SESSION|ENTRY picks one)");
            r.Summary = "Nothing to compare against: no crash-free session and no good mark yet.";
            return r;
        }
        r.Anchor = anchor;
        var from = DateTime.ParseExact(anchor.When, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        var after = input.Entries.Where(e => e.Time > from && e.Time <= input.Now && e.Id != anchor.Id)
            .OrderBy(e => e.When, StringComparer.Ordinal).ToList();
        r.Entries = after.Count;

        Lists(r, input, anchor, from, after);
        Changes(r, after);
        Crashes(r, input.Crashes, from, input.Now);
        r.Summary = Summarize(r);
        return r;
    }

    private static bool IsListWrite(LedgerEntry e) =>
        e.Kind is "mo2" or "revert" && e.Ref?.StartsWith("installs:", StringComparison.Ordinal) != true &&
        (e.Files.Any(f => ListFiles.Contains(Path.GetFileName(f.Path), StringComparer.OrdinalIgnoreCase)) ||
         ListText().IsMatch(e.What));

    [GeneratedRegex(@"\b(?:mods|plugins):|\bmodlist \(", RegexOptions.IgnoreCase)]
    private static partial Regex ListText();

    /// <summary>Whether the entry is about this profile: its list files sit in profileDir (an entry naming no list file is
    /// taken as this profile's).</summary>
    private static bool SameProfile(LedgerEntry e, string? profileDir)
    {
        if (profileDir == null) return true;
        var dirs = e.Files.Where(f => ListFiles.Contains(Path.GetFileName(f.Path), StringComparer.OrdinalIgnoreCase))
            .Select(f => Path.GetDirectoryName(f.Path) ?? "").ToList();
        return dirs.Count == 0 || dirs.Any(d => SamePath(d, profileDir));
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static void Lists(SinceGoodReport r, SinceGoodInput input, SinceAnchor anchor, DateTime from, List<LedgerEntry> after)
    {
        var writes = after.Where(IsListWrite).Where(e => SameProfile(e, input.ProfileDir)).ToList();
        // the lists at the anchor, per file: the mark's snapshot, else the oldest backup an MO2 write after it took
        var baseline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (anchor.Kind == "mark" && input.Marks.FirstOrDefault(m => m.Id == anchor.Id)?.Snapshot is { } snap && Directory.Exists(snap))
            foreach (var f in ListFiles.Where(f => File.Exists(Path.Combine(snap, f))))
                baseline[f] = Path.Combine(snap, f);
        foreach (var e in writes)
        {
            if (e.Backup is not { Length: > 0 } b) continue;
            if (Directory.Exists(b))
            {
                foreach (var f in ListFiles.Where(f => !baseline.ContainsKey(f) && File.Exists(Path.Combine(b, f))))
                    baseline[f] = Path.Combine(b, f);
            }
            // one file: MO2's automatic modlist_<time>.txt, or a plugins.txt.bak* copy taken before a write
            else if (File.Exists(b) && ListFiles.FirstOrDefault(f => Path.GetFileName(b).StartsWith(Path.GetFileNameWithoutExtension(f), StringComparison.OrdinalIgnoreCase)) is { } target
                     && !baseline.ContainsKey(target))
                baseline[target] = b;
        }
        var now = input.ProfileDir;
        if (now != null && baseline.Count > 0 && (anchor.Kind == "mark" || writes.Count > 0))
        {
            r.ListSource = "lists";
            r.Baseline = baseline.Values.ToList();
            if (baseline.TryGetValue("modlist.txt", out var ma) && File.Exists(Path.Combine(now, "modlist.txt")))
                r.Mods = CompareMods(ma, Path.Combine(now, "modlist.txt"));
            if (baseline.TryGetValue("plugins.txt", out var pa) && File.Exists(Path.Combine(now, "plugins.txt")))
                r.Plugins = ComparePlugins(pa, Path.Combine(now, "plugins.txt"),
                    baseline.GetValueOrDefault("loadorder.txt"), File.Exists(Path.Combine(now, "loadorder.txt")) ? Path.Combine(now, "loadorder.txt") : null);
            foreach (var f in new[] { "modlist.txt", "plugins.txt" }.Where(f => !baseline.ContainsKey(f)))
                r.Notes.Add($"no copy of {f} from that day: its changes are not compared");
            return;
        }
        if (writes.Count == 0)
        {
            if (anchor.Kind != "mark" && now != null)
                r.Notes.Add("Concord itself changed nothing in the lists since then. It cannot see what you ticked in Mod Organizer by hand: mark a state as good, and it keeps a copy of the lists to compare with");
            return;
        }
        r.ListSource = "ledger";
        r.Notes.Add(now == null
            ? "no MO2 profile to compare with: the list changes come from Concord's notes"
            : "no copy of the lists from that day could be read: the list changes come from Concord's notes");
        var (mods, plugins, partial) = FoldText(writes);
        r.Mods = mods;
        r.Plugins = plugins;
        if (partial) r.Notes.Add("an MO2 entry in the ledger names only some of its changes (its text is cut): the counts may be low");
    }

    // ---------------------------------------------------------------- lists: exact

    private static List<(string Name, bool On)> ReadMods(string file) =>
        File.ReadLines(file).Where(l => l.Length > 1 && l[0] is '+' or '-' or '*').Select(l => (Name: l[1..].Trim(), On: l[0] != '-'))
            .Where(x => !x.Name.EndsWith("_separator", StringComparison.OrdinalIgnoreCase)).ToList();

    private static List<string> ReadOrder(string? file) =>
        file == null || !File.Exists(file) ? [] : File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

    /// <summary>The net change of two modlists (MO2 lists the highest priority first; separators left out).</summary>
    public static List<NetListChange> CompareMods(string before, string now) => Compare(ReadMods(before), ReadMods(now), null, null);

    /// <summary>The net change of two plugins.txt files; the order from loadorder.txt when both are given (it holds every
    /// plugin), else from plugins.txt.</summary>
    public static List<NetListChange> ComparePlugins(string before, string now, string? orderBefore = null, string? orderNow = null) =>
        Compare(Mo2Change.ReadPlugins(before), Mo2Change.ReadPlugins(now), ReadOrder(orderBefore), ReadOrder(orderNow));

    private static List<NetListChange> Compare(List<(string Name, bool On)> a, List<(string Name, bool On)> b, List<string>? oa, List<string>? ob)
    {
        var am = a.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().On, StringComparer.OrdinalIgnoreCase);
        var bm = b.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().On, StringComparer.OrdinalIgnoreCase);
        var list = new List<NetListChange>();
        list.AddRange(b.Where(x => !am.ContainsKey(x.Name)).Select(x => new NetListChange { Name = x.Name, Change = "added", Off = !x.On }));
        list.AddRange(a.Where(x => !bm.ContainsKey(x.Name)).Select(x => new NetListChange { Name = x.Name, Change = "removed" }));
        list.AddRange(b.Where(x => am.TryGetValue(x.Name, out var on) && on != x.On)
            .Select(x => new NetListChange { Name = x.Name, Change = x.On ? "enabled" : "disabled" }));
        if (oa is not { Count: > 0 } || ob is not { Count: > 0 }) { oa = a.Select(x => x.Name).ToList(); ob = b.Select(x => x.Name).ToList(); }
        var sa = oa.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sb = ob.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var moved = Ledger.Moved(oa.Where(sb.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            ob.Where(sa.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        list.AddRange(moved.Select(n => new NetListChange { Name = n, Change = "reordered" }));
        return list;
    }

    // ---------------------------------------------------------------- lists: from the ledger's text

    private sealed class Track
    {
        public bool PresentBefore, Present, Moved;
        public bool? OnBefore, On;
    }

    [GeneratedRegex(@"\b(on|off|added|removed|moved|ticked|unticked)\s+(\d+)\s+\(")]
    private static partial Regex Segment();

    /// <summary>The MO2 entries' text ("mods: on 1 (A); off 2 (B, C) | plugins: ticked 1 (x.esp)", "modlist (P): added 1 (D)")
    /// folded in time order, one state per name: an item added then removed, or switched on then off, nets out; partial =
    /// some entry names fewer items than it counts.</summary>
    public static (List<NetListChange> Mods, List<NetListChange> Plugins, bool Partial) FoldText(IEnumerable<LedgerEntry> entries)
    {
        var mods = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
        var plugins = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
        var order = new List<(bool Plugin, string Name)>();
        var partial = false;
        foreach (var e in entries.OrderBy(e => e.When, StringComparer.Ordinal))
        {
            foreach (var part in e.What.Split(" | "))
            {
                var isPlugin = part.Contains("plugins:", StringComparison.OrdinalIgnoreCase);
                if (!isPlugin && !part.Contains("mods:", StringComparison.OrdinalIgnoreCase) && !part.Contains("modlist (", StringComparison.OrdinalIgnoreCase)) continue;
                var map = isPlugin ? plugins : mods;
                foreach (Match m in Segment().Matches(part))
                {
                    var names = Names(part, m.Index + m.Length, out var cut);
                    if (cut || names.Count < int.Parse(m.Groups[2].Value)) partial = true;
                    var verb = m.Groups[1].Value switch { "ticked" => "on", "unticked" => "off", var v => v };
                    foreach (var (name, off) in names)
                    {
                        if (!map.TryGetValue(name, out var t))
                        {
                            t = new Track
                            {
                                PresentBefore = verb != "added",
                                OnBefore = verb switch { "on" => false, "off" => true, _ => null },
                            };
                            t.Present = t.PresentBefore;
                            t.On = t.OnBefore;
                            map[name] = t;
                            order.Add((isPlugin, name));
                        }
                        switch (verb)
                        {
                            case "added": t.Present = true; t.On = !off; break;
                            case "removed": t.Present = false; break;
                            case "on": t.Present = true; t.On = true; break;
                            case "off": t.Present = true; t.On = false; break;
                            case "moved": t.Moved = true; break;
                        }
                    }
                }
            }
        }
        List<NetListChange> Net(bool plugin, Dictionary<string, Track> map)
        {
            var list = new List<NetListChange>();
            foreach (var (_, name) in order.Where(o => o.Plugin == plugin))
            {
                var t = map[name];
                if (!t.PresentBefore && t.Present) list.Add(new NetListChange { Name = name, Change = "added", Off = t.On == false });
                else if (t.PresentBefore && !t.Present) list.Add(new NetListChange { Name = name, Change = "removed" });
                else if (t.Present)
                {
                    if (t.OnBefore != null && t.On != null && t.OnBefore != t.On) list.Add(new NetListChange { Name = name, Change = t.On == true ? "enabled" : "disabled" });
                    if (t.Moved) list.Add(new NetListChange { Name = name, Change = "reordered" });
                }
            }
            return list;
        }
        return (Net(false, mods), Net(true, plugins), partial);
    }

    /// <summary>The names in "(A, B (off), ...)" from just after the opening bracket: brackets inside a name kept, " (off)" /
    /// " (unticked)" read as the item's state, "..." = the list is cut.</summary>
    private static List<(string Name, bool Off)> Names(string text, int start, out bool cut)
    {
        cut = false;
        var depth = 1;
        var i = start;
        for (; i < text.Length && depth > 0; i++)
            if (text[i] == '(') depth++;
            else if (text[i] == ')') depth--;
        if (depth > 0) cut = true;
        var inner = text[start..(depth > 0 ? text.Length : i - 1)];
        var list = new List<(string, bool)>();
        foreach (var raw in inner.Split(", "))
        {
            var n = raw.Trim();
            if (n is "..." or "" || n.EndsWith("...", StringComparison.Ordinal)) { cut = true; continue; }
            var off = false;
            foreach (var tag in new[] { " (off)", " (unticked)" })
                if (n.EndsWith(tag, StringComparison.OrdinalIgnoreCase)) { n = n[..^tag.Length].Trim(); off = true; }
            if (n.StartsWith("(off) ", StringComparison.OrdinalIgnoreCase)) { n = n[6..].Trim(); off = true; }
            list.Add((n, off));
        }
        return list;
    }

    // ---------------------------------------------------------------- installs, settings, reverts

    private static string KindOf(LedgerEntry e) =>
        e.Ref?.StartsWith("installs:", StringComparison.Ordinal) == true ? (e.Kind == "mo2" ? "install" : "update") : e.Kind;

    private static void Changes(SinceGoodReport r, List<LedgerEntry> after)
    {
        var rows = after.Where(e => !IsListWrite(e) && !(e.Kind == "mo2" && e.Ref?.StartsWith("installs:", StringComparison.Ordinal) != true))
            .Select(e => (Kind: KindOf(e), Entry: e)).ToList();
        // one row per kind group and file set (or text, for a change without files), in time order
        static string Group(string kind) => kind is "install" or "update" or "deploy" or "tool" ? "install" : kind;
        static string Key(LedgerEntry e) =>
            e.Files.Any(f => f.Path.Length > 0)
                ? "f:" + string.Join("|", e.Files.Where(f => f.Path.Length > 0).Select(f => f.Path.Replace('/', '\\').ToLowerInvariant()).Order(StringComparer.Ordinal))
                : "w:" + e.What.Trim().ToLowerInvariant();
        foreach (var g in rows.GroupBy(x => (Group(x.Kind), Key(x.Entry))))
        {
            var list = g.Select(x => x.Entry).ToList();
            var first = list[0].Files.FirstOrDefault(f => f.Path.Length > 0);
            var last = list[^1].Files.FirstOrDefault(f => f.Path.Length > 0);
            var c = new NetChange
            {
                Kind = g.Last().Kind, What = list[^1].What, Files = list[^1].Files.Where(f => f.Path.Length > 0).Select(f => f.Path).ToList(),
                Old = first?.Old, New = last?.New, Times = list.Count, First = list[0].When, Last = list[^1].When, Entries = list.Select(e => e.Id).ToList(),
            };
            // changed and changed back: the file has the hash it had at the anchor again
            if (c.Old != null && c.New != null && Prefix(c.Old, c.New))
            {
                r.BackAsBefore.Add($"{(c.Files.Count > 0 ? Path.GetFileName(c.Files[0]) : c.What)} ({list.Count} change{(list.Count == 1 ? "" : "s")})");
                continue;
            }
            (g.Key.Item1 switch { "install" => r.Installs, "setting" => r.Settings, "revert" => r.Reverts, _ => r.Saves }).Add(c);
        }
    }

    /// <summary>Two sha256 values that agree (one may be a short prefix of the other, as notes write them).</summary>
    private static bool Prefix(string a, string b) =>
        Math.Min(a.Length, b.Length) >= 8 && a[..Math.Min(a.Length, b.Length)].Equals(b[..Math.Min(a.Length, b.Length)], StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- crashes

    private static void Crashes(SinceGoodReport r, IReadOnlyList<CrashLog> logs, DateTime from, DateTime now)
    {
        static string Sig(CrashLog c) => c.Location.Length > 0 ? $"{c.Exception} at {c.Location}" : "(a crash log Concord could not read)";
        var timed = logs.Select(c => (Log: c, Time: CrashTime(c))).Where(x => x.Time != null).ToList();
        var before = timed.Where(x => x.Time <= from).GroupBy(x => Sig(x.Log)).ToDictionary(g => g.Key, g => g.Count());
        foreach (var g in timed.Where(x => x.Time > from && x.Time <= now).GroupBy(x => Sig(x.Log)))
        {
            var list = g.OrderBy(x => x.Time).ToList();
            var n = before.GetValueOrDefault(g.Key);
            r.Crashes.Add(new CrashSince
            {
                Signature = g.Key, Count = list.Count, Before = n, New = n == 0,
                First = list[0].Time!.Value.ToString("yyyy-MM-ddTHH:mm:ss"), Last = list[^1].Time!.Value.ToString("yyyy-MM-ddTHH:mm:ss"),
                Files = list.Select(x => x.Log.File).ToList(),
            });
        }
        r.Crashes = r.Crashes.OrderByDescending(c => c.Count).ThenBy(c => c.Signature, StringComparer.Ordinal).ToList();
    }

    // ---------------------------------------------------------------- text

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    public static string Summarize(SinceGoodReport r)
    {
        if (r.Anchor == null) return r.Summary;
        var parts = new List<string>();
        void Lists(List<NetListChange> l, string one, string many, string on, string off)
        {
            int N(string c) => l.Count(x => x.Change == c);
            if (N("added") > 0) parts.Add($"+{Count(N("added"), one, many)}");
            if (N("removed") > 0) parts.Add($"-{Count(N("removed"), one, many)}");
            if (N("enabled") > 0) parts.Add($"{Count(N("enabled"), one, many)} {on}");
            if (N("disabled") > 0) parts.Add($"{Count(N("disabled"), one, many)} {off}");
            if (N("reordered") > 0) parts.Add($"{Count(N("reordered"), one, many)} reordered");
        }
        Lists(r.Plugins, "plugin", "plugins", "ticked", "unticked");
        Lists(r.Mods, "mod", "mods", "enabled", "disabled");
        if (r.Installs.Count > 0) parts.Add(Count(r.Installs.Count, "install / update", "installs / updates"));
        if (r.Settings.Count > 0) parts.Add(Count(r.Settings.Count, "setting", "settings"));
        if (r.Reverts.Count > 0) parts.Add(Count(r.Reverts.Count, "revert", "reverts"));
        if (r.Saves.Count > 0) parts.Add(Count(r.Saves.Count, "save cleaned", "saves cleaned"));
        var crashes = r.Crashes.Sum(c => c.Count);
        var crashText = crashes == 0 ? "no crash since" :
            $"{Count(crashes, "crash", "crashes")} since ({Count(r.Crashes.Count(c => c.New), "new signature", "new signatures")}, " +
            $"{r.Crashes.Count(c => !c.New || c.Count > 1)} recurring)";
        var when = r.Anchor.When.Replace('T', ' ')[..16];
        var changes = parts.Count == 0 ? "nothing changed" : string.Join(", ", parts);
        return $"Since {when} ({r.Anchor.Label}): {changes}; {crashText}.";
    }

    public static string Render(SinceGoodReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(r.Summary);
        void Items(string title, List<NetListChange> l)
        {
            if (l.Count == 0) return;
            sb.AppendLine().AppendLine($"{title}:");
            foreach (var g in l.GroupBy(x => x.Change))
            {
                sb.AppendLine($"  {g.Key} ({g.Count()}):");
                foreach (var x in g.Take(25)) sb.AppendLine($"    {x.Name}{(x.Off == true ? " (off)" : "")}");
                if (g.Count() > 25) sb.AppendLine($"    ... {g.Count() - 25} more");
            }
        }
        Items("Plugins", r.Plugins);
        Items("Mods", r.Mods);
        void Changes(string title, List<NetChange> l)
        {
            if (l.Count == 0) return;
            sb.AppendLine().AppendLine($"{title} ({l.Count}):");
            foreach (var c in l.Take(25))
                sb.AppendLine($"  {c.Last.Replace('T', ' ')[..16]} [{c.Kind}] {c.What}{(c.Times > 1 ? $" ({c.Times} changes, folded)" : "")}");
            if (l.Count > 25) sb.AppendLine($"  ... {l.Count - 25} more");
        }
        Changes("Installs / updates", r.Installs);
        Changes("Settings", r.Settings);
        Changes("Reverts", r.Reverts);
        Changes("Saves cleaned", r.Saves);
        if (r.BackAsBefore.Count > 0)
            sb.AppendLine().AppendLine($"Changed and changed back (no net change): {string.Join(", ", r.BackAsBefore)}");
        if (r.Crashes.Count > 0)
        {
            sb.AppendLine().AppendLine("Crashes since:");
            foreach (var c in r.Crashes)
                sb.AppendLine($"  {c.Count}x {c.Signature} - {(c.New ? "NEW" : $"recurring, {c.Before} before")} (last {c.Last?.Replace('T', ' ')})");
        }
        if (r.Anchor != null)
            sb.AppendLine().AppendLine($"{r.Entries} ledger entr{(r.Entries == 1 ? "y" : "ies")} after the anchor; list changes from: " +
                                       (r.ListSource switch { "lists" => "the lists at the anchor against the profile now", "ledger" => "the ledger's MO2 entries", _ => "no list change recorded" }));
        foreach (var n in r.Notes) sb.AppendLine("NOTE: " + n);
        return sb.ToString();
    }
}
