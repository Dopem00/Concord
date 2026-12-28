using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Steward.Installs;
using Concord.Core.Util;
using Concord.Core.Verify;
using Microsoft.Win32.SafeHandles;

namespace Concord.Core.Work;

/// <summary>One thing that happened to a mod in THIS list. Never the author's file date.</summary>
/// <param name="What">One of the names in <see cref="ListDates"/>: installed, updated, moved ...</param>
/// <param name="When">When it happened, or the latest it can have been.</param>
/// <param name="After">Null: When is the moment. Else it happened between After and When, and nobody knows closer.</param>
/// <param name="Day">Only the day is known.</param>
/// <param name="Whole">Most mod folders of the list were made in the same hours: the list was installed or copied then, so the
/// mod itself may be older.</param>
/// <param name="Beside">moved: "below X" or "above X".</param>
/// <param name="Source">capture, folder, plugin file, version, mod order or load order.</param>
public sealed record ListChange(string What, DateTime When, DateTime? After = null, bool Day = false, bool Whole = false,
    string? From = null, string? To = null, string? Beside = null, string Source = "folder")
{
    internal DateTime Low => After ?? When;
}

/// <summary>A mod that was in use and is not any more. What: off, removed or plugin_off.</summary>
public sealed record ListGone(string Name, string What, DateTime When, DateTime? After);

/// <param name="Why">Why there is no date, when Changes is empty.</param>
public sealed record ListDated(List<ListChange> Changes, string? Why);

/// <param name="What">"your newest save" or "the game's last log".</param>
public sealed record LastPlayed(DateTime When, string What);

/// <summary>When did each mod come into this list, and what happened to it since? Read from what this PC has: Concord Capture's
/// install records, the lists MO2 and Concord kept, the versions Concord saw, and the dates of the mod folders. MO2 itself writes
/// no install date down. Concord keeps its own copies of modlist.txt, plugins.txt and loadorder.txt in state\list-history, one for
/// every different state it saw, so that the next look can say what was turned on or moved. MO2 and the mods are only read.</summary>
public sealed partial class ListDates
{
    public const string Installed = "installed", Again = "again", Updated = "updated", Back = "back", Replaced = "replaced", Edited = "edited",
        On = "on", Added = "added", PluginOn = "plugin_on", Moved = "moved", Overwrite = "overwrite", Off = "off", Removed = "removed", PluginOff = "plugin_off";

    private const string Mods = "modlist.txt", Ticks = "plugins.txt", Order = "loadorder.txt";
    private const int KeptDays = 90, EachDays = 14, Many = 300, Read = 60, Shown = 6, WholeAtLeast = 20;
    /// <summary>Two dates this close are one thing: an install takes some minutes.</summary>
    private static readonly TimeSpan Near = TimeSpan.FromMinutes(10), WholeHours = TimeSpan.FromHours(6), Saving = TimeSpan.FromMinutes(2);
    /// <summary>No mod list is older than the game.</summary>
    private static readonly DateTime Skyrim = new(2011, 11, 11);

    private sealed record Point(DateTime When, string[] Lines);
    private sealed record Version(string Text, DateTime First, DateTime Last);
    private sealed class Seen
    {
        /// <summary>For each kept copy: when the list was last seen in that state.</summary>
        public Dictionary<string, DateTime> Last { get; set; } = [];
        public Dictionary<string, List<Version>> Versions { get; set; } = [];
    }

    private readonly Workspace _ws;
    private readonly Profile _profile;
    private readonly DateTime _now;
    private readonly Dictionary<string, List<Point>> _lists = [];
    private readonly List<(DateTime When, Dictionary<string, char> State)> _mods, _ticks;
    private readonly Dictionary<string, DateTime> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly (DateTime From, DateTime To)? _whole;
    private readonly List<InstallEvent> _installs = [];
    private readonly Seen _seen;
    /// <summary>Only the lists as they are now are wanted, beside the newest copy of each: the scan's look.</summary>
    private readonly bool _look;
    /// <summary>Two copies of a list are nearly the same lines: each one is held once (300 copies of a 4,000 mod list: 750 MB otherwise).</summary>
    private readonly Dictionary<string, string> _lines = new(StringComparer.Ordinal);
    private Dictionary<string, List<Version>>? _known;

    /// <summary>What a reader has to know about these dates.</summary>
    public List<string> Notes { get; } = [];
    /// <summary>From here on Concord knows which mods were on and in what order; what was turned on or moved before is not known.</summary>
    public DateTime ListsFrom { get; }

    private string Folder => Path.Combine(_ws.StateDir, "list-history");
    private string SeenFile => Path.Combine(Folder, "seen.json");

    public ListDates(Workspace ws, Profile profile, DateTime? now = null) : this(ws, profile, now, false) { }

    private ListDates(Workspace ws, Profile profile, DateTime? now, bool look)
    {
        (_ws, _profile, _now, _look) = (ws, profile, now ?? DateTime.Now, look);
        _seen = Try(() => Json.Read<Seen>(SeenFile)) ?? new Seen();
        // a note with empty places is read as far as it goes: it must not end the answer
        _seen.Last ??= [];
        _seen.Versions = (_seen.Versions ?? []).Where(v => v.Value != null).ToDictionary(v => v.Key, v => v.Value.Where(x => x?.Text != null).ToList());
        var sessions = look ? [] : Try(OwnChanges) ?? [];
        foreach (var file in new[] { Mods, Ticks, Order }) _lists[file] = Try(() => History(file, sessions)) ?? [];
        (_mods, _ticks) = ([], []);
        if (look) return;
        _mods = [.. _lists[Mods].Select(p => (p.When, States(p.Lines, l => l[0] is '+' or '-' or '*' ? (l[1..].Trim(), l[0]) : null)))];
        _ticks = [.. _lists[Ticks].Select(p => (p.When, States(p.Lines, l => l[0] == '*' ? (l[1..].Trim(), '+') : (l, '-'))))];
        ListsFrom = _mods.Count > 0 ? _mods[0].When : _now;

        foreach (var d in Try(() => new DirectoryInfo(profile.Instance.ModsDir).GetDirectories()) ?? []) _folders[d.Name] = d.CreationTime;
        _whole = WholeList([.. _folders.Values.Where(Sane).Order()]);
        if (_whole is { } w)
            Notes.Add($"Most mod folders of this list were made between {w.From:yyyy-MM-dd HH:mm} and {w.To:yyyy-MM-dd HH:mm}: the whole list was installed or copied then. What happened to these mods before that is not known.");
        if (Try(() => InstallLedger.Find(ws)) is { } root && Try(() => InstallLedger.Open(root)) is { Conflict: null } ledger && ledger.NotOf(profile.Instance.Path) == null)
            _installs = ledger.Events;
    }

    private static bool Skip(Exception e) =>
        e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or NotSupportedException or FormatException;
    private static T? Try<T>(Func<T?> read) where T : class { try { return read(); } catch (Exception e) when (Skip(e)) { return null; } }
    private bool Sane(DateTime t) => t >= Skyrim && t <= _now + Saving;
    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------ the lists

    /// <summary>MO2's own backup of a list (modlist.txt.2026_12_23_21_14_05), and the ones of the automatic backup plugin. The
    /// date is the one in the NAME: the file's own dates change when a profile is copied.</summary>
    [GeneratedRegex(@"^(?:(?<list>modlist|plugins|loadorder)\.txt\.|(?<list>modlist|plugins|loadorder)_)(?<date>\d{4}(?:[_-]\d\d){5})(?:\.txt)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Backup();

    private string[] Lines(string file) => [.. ListText.ReadLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').Select(Once)];
    private string Once(string line) => _lines.TryGetValue(line, out var had) ? had : _lines[line] = line;

    /// <summary>The changes Concord itself made to the lists of this profile.</summary>
    private List<Mo2ChangeSession> OwnChanges()
    {
        var dir = Path.Combine(_ws.StateDir, "mo2-changes");
        if (!Directory.Exists(dir)) return [];
        return [.. Directory.GetFiles(dir, "*.json").OrderDescending(StringComparer.Ordinal).Take(Read)
            .Select(f => Try(() => Json.Read<Mo2ChangeSession>(f))).OfType<Mo2ChangeSession>()
            .Where(s => s.ProfileDir.Length > 0 && InstallLedger.SamePath(s.ProfileDir, _profile.Path))];
    }

    /// <summary>Every state of one list that is known, oldest first. The last one is the list as it is now.</summary>
    private List<Point> History(string file, List<Mo2ChangeSession> sessions)
    {
        var points = new List<Point>();
        void Add(DateTime when, Func<string[]> read) { if (Sane(when) && Try(read) is { Length: > 0 } lines) points.Add(new Point(when, lines)); }

        // Concord's own copies: a state, and how long it was seen unchanged
        List<(string Path, DateTime When)> own = !Directory.Exists(Folder) ? [] : [.. Directory.GetFiles(Folder, file + ".*.gz")
            .Select(p => (p, Time(Path.GetFileName(p)[(file.Length + 1)..^3]))).Where(p => p.Item2 != null).Select(p => (p.p, p.Item2!.Value)).OrderBy(p => p.Item2)];
        foreach (var (path, when) in _look ? own.TakeLast(1) : own)
        {
            var known = points.Count;
            Add(when, () => Unzip(path));
            if (points.Count > known && _seen.Last.GetValueOrDefault(Path.GetFileName(path)) is var seen && seen > when) Add(seen, () => points[known].Lines);
        }
        var last = points.LastOrDefault();
        var copy = own.Count > 0 ? Path.GetFileName(own[^1].Path) : "";

        // the list as it is: written no later than its file says. A list put back from a backup has an old date, so that one is no help
        var now = Path.Combine(_profile.Path, file);
        var lines = File.Exists(now) ? Lines(now) : [];
        if (lines.Length > 0)
        {
            if (last == null || !last.Lines.SequenceEqual(lines))
            {
                var written = File.GetLastWriteTime(now);
                var from = Sane(written) && written <= _now && (last == null || written > points[^1].When) ? written : _now;
                points.Add(new Point(from, lines));
                copy = Keep(file, from, lines, own);
            }
            points.Add(new Point(_now, lines));
            _seen.Last[copy] = _now;
        }

        if (_look) return points;
        foreach (var dir in new[] { _profile.Path, Path.Combine(_profile.Path, "AutoModlistBackups") }.Where(Directory.Exists))
            foreach (var (path, name) in Directory.GetFiles(dir).Select(p => (p, Backup().Match(Path.GetFileName(p))))
                         .Where(m => m.Item2.Success && Same(m.Item2.Groups["list"].Value + ".txt", file)).OrderByDescending(m => m.Item2.Groups["date"].Value.Replace('-', '_')).Take(Read))
                if (Time(name.Groups["date"].Value.Replace("_", "").Replace("-", "")) is { } t) Add(t, () => Lines(path));

        // Concord's own changes: the copies are from before, and the list was like now after them when it still is what they wrote
        var sha = new Lazy<string?>(() => Ledger.Sha256(now));
        foreach (var s in sessions)
        {
            if (Iso(s.Started) is { } started) Add(started, () => Lines(Path.Combine(s.BackupDir, file)));
            if (Iso(s.Ended) is { } ended && s.After.GetValueOrDefault(file) is { } after && after == sha.Value) Add(ended, () => lines);
        }
        return [.. points.OrderBy(p => p.When)];
    }

    /// <summary>The copies that can go: all of the last 90 days stay, of the older ones the last one of each week. Somebody who changes the
    /// list ten times a day would have 900 then (120 MB, and slow to read): with more than 300, days older than two weeks keep only
    /// their last one. A list that did not change for months is one copy, and the newest one always stays. Oldest first.</summary>
    internal static List<string> TooMany(IReadOnlyList<(string Path, DateTime When)> copies, DateTime now)
    {
        static int Day(DateTime t) => DateOnly.FromDateTime(t).DayNumber;
        IEnumerable<string> AllButTheLast(Func<DateTime, int> of, int days, int until)
        {
            var part = copies.Where(c => c.When < now.AddDays(-days) && c.When >= now.AddDays(-until)).ToList();
            return part.Where((c, i) => i + 1 < part.Count && of(part[i + 1].When) == of(c.When)).Select(c => c.Path);
        }
        List<string> gone = [.. AllButTheLast(t => Day(t) / 7, KeptDays, 36_500)];   // 1 Jan 0001 was a Monday
        if (copies.Count - gone.Count > Many) gone.AddRange(AllButTheLast(Day, EachDays, KeptDays));
        return gone;
    }

    private string Keep(string file, DateTime when, string[] lines, List<(string Path, DateTime When)> own)
    {
        var name = $"{file}.{when:yyyyMMddHHmmss}.gz";
        try
        {
            Directory.CreateDirectory(Folder);
            // whole or not at all: a copy cut off by a power cut reads as a shorter list, without an error
            AtomicFile.Write(Path.Combine(Folder, name), f =>
            {
                using var z = new GZipStream(f, CompressionLevel.Fastest, leaveOpen: true);
                using var w = new StreamWriter(z);
                foreach (var l in lines) w.WriteLine(l);
            });
            // a damaged copy of the same moment had this name too: it is replaced now, and stands in the list once
            var kept = Path.Combine(Folder, name);
            foreach (var old in TooMany([.. own.Where(c => !c.Path.Equals(kept, StringComparison.OrdinalIgnoreCase)), (kept, when)], _now)) File.Delete(old);
        }
        catch (Exception e) when (Skip(e)) { Notes.Add("Concord could not keep a copy of your mod order, so the next look cannot say what was moved or turned on."); }
        return name;
    }

    /// <summary>What every scan does: keeps the lists of this moment and the version of every mod the scan has just written down, so
    /// that "what changed since" has something to compare with, also for somebody who never asked before.</summary>
    public static void Look(Workspace ws, Profile profile)
    {
        var d = new ListDates(ws, profile, null, look: true);
        foreach (var mod in d.Known().Keys.ToList()) d.VersionsOf(mod, now: false);
        d.Save();
    }

    /// <summary>Keeps when the lists and versions were last seen. Call it after <see cref="Of"/>.</summary>
    public void Save()
    {
        foreach (var gone in _seen.Last.Keys.Where(k => !File.Exists(Path.Combine(Folder, k))).ToList()) _seen.Last.Remove(gone);
        try { Directory.CreateDirectory(Folder); Json.Write(SeenFile, _seen); }
        catch (Exception e) when (Skip(e)) { }
    }

    private string[] Unzip(string path)
    {
        using var r = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
        var lines = new List<string>();
        while (r.ReadLine() is { } l) if (l.Trim() is { Length: > 0 } text) lines.Add(Once(text));
        return [.. lines];
    }

    private static DateTime? Time(string digits) => DateTime.TryParseExact(digits, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
    private static DateTime? Iso(string? s) => DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t) ? t.LocalDateTime : null;

    private static Dictionary<string, char> States(string[] lines, Func<string, (string Name, char State)?> read)
    {
        var d = new Dictionary<string, char>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines) if (read(l) is { } x) d.TryAdd(x.Name, x.State);
        return d;
    }

    /// <summary>A thing seen changed between two looks. Minutes apart: that is the moment.</summary>
    private static ListChange Between(string what, DateTime after, DateTime when, string source, string? beside = null) =>
        new(what, when, when - after <= Near ? null : after, Beside: beside, Source: source);

    private static IEnumerable<(DateTime A, DateTime B, char? Was)> TurnedOn(List<(DateTime When, Dictionary<string, char> State)> list, string name)
    {
        char? At(int i) => list[i].State.TryGetValue(name, out var s) ? s : null;
        for (var i = 1; i < list.Count; i++)
            if (At(i) == '+' && At(i - 1) is var was && was != '+') yield return (list[i - 1].When, list[i].When, was);
    }

    /// <summary>Mods (and plugins) that were on and are off or gone now, newest first. Whether they changed one place cannot be told.</summary>
    public List<ListGone> Gone()
    {
        var gone = new List<ListGone>();
        void Look(List<(DateTime When, Dictionary<string, char> State)> list, bool plugins)
        {
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = list.Count - 1; i > 0; i--)
                foreach (var (name, state) in list[i - 1].State)
                {
                    if (state != '+' || list[i].State.GetValueOrDefault(name) == '+' || list[^1].State.GetValueOrDefault(name) == '+' || !done.Add(name)) continue;
                    var there = list[^1].State.ContainsKey(name);
                    // a plugin that is not listed any more went with its mod
                    if (plugins && !there) continue;
                    var c = Between(plugins ? PluginOff : there ? Off : Removed, list[i - 1].When, list[i].When, "");
                    gone.Add(new ListGone(name, c.What, c.When, c.After));
                }
        }
        Look(_mods, false);
        Look(_ticks, true);
        return [.. gone.OrderByDescending(g => g.When)];
    }

    // ------------------------------------------------------------ the folders

    /// <summary>The hours in which at least half of all mod folders were made, when there are enough to say so.</summary>
    private static (DateTime, DateTime)? WholeList(List<DateTime> born)
    {
        (int Count, int From) most = (0, 0);
        for (int from = 0, to = 0; to < born.Count; to++)
        {
            while (born[to] - born[from] > WholeHours) from++;
            if (to - from + 1 > most.Count) most = (to - from + 1, from);
        }
        return most.Count >= WholeAtLeast && most.Count * 2 >= born.Count ? (born[most.From], born[most.From + most.Count - 1]) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo { public long Created, Accessed, Written, Changed; public uint Attributes; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out BasicInfo info, int size);

    /// <summary>When Windows last changed anything about the file. Programs that copy files do not set this one.</summary>
    private static DateTime? ChangedAt(string path)
    {
        try
        {
            using var h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return OperatingSystem.IsWindows() && GetFileInformationByHandleEx(h, 0, out var i, Marshal.SizeOf<BasicInfo>()) && i.Changed > 0 ? DateTime.FromFileTime(i.Changed) : null;
        }
        catch (Exception e) when (Skip(e)) { return null; }
    }

    /// <summary>The plugin file was written after it came here. A file laid over an old one can keep the old creation date and
    /// carry the author's write date, so the write date is the moment only when Windows changed the file then too.</summary>
    private ListChange? EditedAfter(DateTime since, string path)
    {
        var written = File.GetLastWriteTime(path);
        if (!Sane(since) || !Sane(written) || written <= since + Saving) return null;
        if (ChangedAt(path) is not { } changed || !Sane(changed) || changed < written - Saving) return null;
        return changed - written <= Saving ? new ListChange(Edited, written, Source: "plugin file") : Between(Edited, since, changed, "plugin file");
    }

    // ------------------------------------------------------------ versions

    /// <summary>The versions the last scan and the accepted baseline wrote down.</summary>
    private Dictionary<string, List<Version>> Known()
    {
        if (_known != null) return _known;
        _known = new(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new[] { Path.Combine(Update.Baselines.Dir(_ws), "baseline.json"), Path.Combine(_ws.StateDir, "inventory.json") }.Where(File.Exists))
            try
            {
                using var d = JsonDocument.Parse(File.ReadAllBytes(file));
                var top = d.RootElement;
                if (top.ValueKind != JsonValueKind.Object || !top.TryGetProperty("taken", out var taken) || taken.ValueKind != JsonValueKind.String
                    || Iso(taken.GetString()) is not { } when || !Sane(when)) continue;
                if (!(top.TryGetProperty("mods_by_name", out var mods) || top.TryGetProperty("mods", out mods)) || mods.ValueKind != JsonValueKind.Object) continue;
                foreach (var m in mods.EnumerateObject())
                    if (m.Value.ValueKind == JsonValueKind.Object && m.Value.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } text)
                        (_known.TryGetValue(m.Name, out var l) ? l : _known[m.Name] = []).Add(new Version(text, when, when));
            }
            catch (Exception e) when (Skip(e)) { }
        return _known;
    }

    /// <summary>Every version of the mod that was seen here, oldest first, with the one it has now (now: false = as the last scan read it).</summary>
    private List<Version> VersionsOf(string mod, bool now = true)
    {
        var all = new List<Version>(_seen.Versions.GetValueOrDefault(mod) ?? []);
        all.AddRange(Known().GetValueOrDefault(mod) ?? []);
        if (now && Try(() => ModMeta.Read(Path.Combine(_profile.Instance.ModsDir, mod)).Version) is { Length: > 0 } v) all.Add(new Version(v, _now, _now));
        var list = new List<Version>();
        foreach (var x in all.OrderBy(x => x.First))
            if (list.Count > 0 && list[^1].Text == x.Text) list[^1] = list[^1] with { Last = x.Last > list[^1].Last ? x.Last : list[^1].Last };
            else list.Add(x);
        if (list.Count > 0) _seen.Versions[mod] = [.. list.TakeLast(Shown)];
        return list;
    }

    private static string UpOrDown(string? from, string? to)
    {
        static string Dotted(string? v) => v == null ? "" : v.Contains('.') ? v.TrimStart('v') : v.TrimStart('v') + ".0";
        return System.Version.TryParse(Dotted(from), out var a) && System.Version.TryParse(Dotted(to), out var b) && b < a ? Back : Updated;
    }

    // ------------------------------------------------------------ one place

    /// <summary>What happened to these plugins and their mods, newest first. Ask for all plugins of the place at once: moved is
    /// said only of a plugin that passed another one of them, because nothing else changes the place.</summary>
    public Dictionary<string, ListDated> Of(IReadOnlyList<(string Plugin, string Mod, string Path)> asked)
    {
        var moves = Moves(asked.Select(a => a.Plugin).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var answer = new Dictionary<string, ListDated>(StringComparer.OrdinalIgnoreCase);
        foreach (var (plugin, mod, path) in asked)
        {
            var list = moves.GetValueOrDefault(plugin) ?? [];
            string? why = null;
            if (mod.Length > 0 && mod[0] != '<') why = OfMod(list, mod, plugin, path);
            else if (path.StartsWith(_profile.Instance.OverwriteDir.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) InOverwrite(list, path);
            else why = "it is in the game's own folder, not in a mod of Mod Organizer";
            list = [.. list.Where(c => Sane(c.When)).OrderByDescending(c => c.When).Take(Shown)];
            answer[plugin] = new ListDated(list, list.Count > 0 ? null : why ?? "nothing on this PC says it");
        }
        return answer;
    }

    private void InOverwrite(List<ListChange> list, string path)
    {
        if (!File.Exists(path)) return;
        var born = File.GetCreationTime(path);
        if (Sane(born)) list.Add(new ListChange(Overwrite, born, Source: "plugin file"));
        if (EditedAfter(born, path) is { } edited) list.Add(edited);
    }

    private string? OfMod(List<ListChange> moves, string mod, string plugin, string path)
    {
        string? why = null;
        var list = Captured(mod);
        // the install records may know only the day: the folder knows the minute
        bool Told(DateTime t)
        {
            var k = list.FindIndex(c => c.Source == "capture" && (c.Day ? t.Date == c.Low.Date : t >= c.When - TimeSpan.FromHours(1) && t <= c.When + Near));
            if (k >= 0 && list[k].Day) list[k] = list[k] with { When = t, After = null, Day = false };
            return k >= 0;
        }

        if (!_folders.TryGetValue(mod, out var born)) why = "its folder is not among your mods any more";
        else if (!Sane(born)) why = "the date of its folder cannot be right";
        else
        {
            var versions = VersionsOf(mod);
            var here = _mods.Where(p => p.State.ContainsKey(mod)).Select(p => p.When).Concat(versions.Select(v => v.First)).Concat(list.Select(c => c.When)).DefaultIfEmpty(_now).Min();
            if (!Told(born)) list.Add(new ListChange(here < born - Near ? Again : Installed, born, Whole: _whole is { } w && born >= w.From && born <= w.To));
            if (File.Exists(path))
            {
                var file = File.GetCreationTime(path);
                if (Sane(file) && file > born + Near && !Told(file)) list.Add(new ListChange(Replaced, file, Source: "plugin file"));
                if (EditedAfter(Sane(file) && file > born ? file : born, path) is { } edited && !Told(edited.When)) list.Add(edited);
            }
            for (var i = 1; i < versions.Count; i++)
            {
                var (was, now) = (versions[i - 1], versions[i]);
                var change = Between(UpOrDown(was.Text, now.Text), was.Last, now.First, "version") with { From = was.Text, To = now.Text };
                // the files say when
                var k = list.FindIndex(c => c.When >= was.Last && c.Low <= now.First);
                if (k < 0) list.Add(change);
                else if (list[k].From == null) list[k] = list[k] with { What = change.What, From = change.From, To = change.To };
            }
        }

        bool Overlaps(ListChange x) => list.Any(c => c.When >= x.Low - Near && c.Low <= x.When + Near);
        foreach (var (a, b, was) in TurnedOn(_mods, mod))
            if (Between(was == null ? Added : On, a, b, "mod order") is var on && (was != null || !Overlaps(on))) list.Add(on);
        foreach (var (a, b, _) in TurnedOn(_ticks, plugin))
            if (Between(PluginOn, a, b, "load order") is var on && !Overlaps(on)) list.Add(on);
        moves.AddRange(list);
        return why;
    }

    private List<ListChange> Captured(string mod)
    {
        var list = new List<ListChange>();
        InstallEvent? before = null;
        foreach (var e in _installs.Where(e => Same(e.Mod, mod)))
        {
            var newer = before?.Version is { Length: > 0 } was && e.Version is { Length: > 0 } now && was != now;
            var change = new ListChange(newer ? UpOrDown(before!.Version, e.Version) : e.Operation == "install" && before == null ? Installed : Again, default,
                From: newer ? before!.Version : null, To: newer ? e.Version : null, Source: "capture");
            before = e;
            if (Iso(InstallLedger.Str(e.Raw["capture"] as JsonObject, "installationEndedAt")) is { } at) list.Add(change with { When = at });
            else if (DateTime.TryParseExact(e.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day <= _now)
                list.Add(change with { When = day.AddDays(1).AddSeconds(-1) is var end && end > _now ? _now : end, After = day, Day = true });
        }
        return list;
    }

    private Dictionary<string, List<ListChange>> Moves(HashSet<string> here)
    {
        var moves = new Dictionary<string, List<ListChange>>(StringComparer.OrdinalIgnoreCase);
        var lists = _lists[Order].Count > 0 ? _lists[Order] : _lists[Ticks];
        var points = lists.Select(p => (p.When, Names: p.Lines.Select(l => l.TrimStart('*').Trim()).Where(here.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList())).ToList();
        for (var i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1].Names, points[i].Names);
            if (a.SequenceEqual(b, StringComparer.OrdinalIgnoreCase)) continue;
            var (was, now) = (a.ToHashSet(StringComparer.OrdinalIgnoreCase), b.ToHashSet(StringComparer.OrdinalIgnoreCase));
            foreach (var name in Ledger.Moved([.. a.Where(now.Contains)], [.. b.Where(was.Contains)]))
            {
                var at = b.FindIndex(x => Same(x, name));
                if (at < 0) continue;
                (moves.TryGetValue(name, out var l) ? l : moves[name] = []).Add(
                    Between(Moved, points[i - 1].When, points[i].When, "load order", at > 0 ? $"below {b[at - 1]}" : $"above {b[1]}"));
            }
        }
        return moves;
    }

    // ------------------------------------------------------------ the last game

    /// <summary>The newest save, or the game's last log when that is newer. A log of another profile does not count.</summary>
    public LastPlayed? Played(string? myGames = null)
    {
        var games = myGames ?? GameLogs.DefaultMyGames(_profile.Instance);
        var found = new List<LastPlayed>();
        if (Try(() => new DirectoryInfo(CoSave.SavesFolder(_profile, games)).GetFiles("*.ess").MaxBy(f => f.LastWriteTimeUtc)) is { } save)
            found.Add(new LastPlayed(save.LastWriteTime, "your newest save"));
        foreach (var log in new[] { Path.Combine(games, "SKSE", "skse64.log"), Path.Combine(games, "SKSE", "sksevr.log"), Path.Combine(games, "Logs", "Script", "Papyrus.0.log") }.Where(File.Exists))
            if (Try(() => Sessions.ProfileAt(_profile.Instance.Path, File.GetLastWriteTimeUtc(log)) ?? _profile.Name) is { } name && Same(name, _profile.Name))
                found.Add(new LastPlayed(File.GetLastWriteTime(log), "the game's last log"));
        return found.Where(f => Sane(f.When)).MaxBy(f => f.When);
    }
}
