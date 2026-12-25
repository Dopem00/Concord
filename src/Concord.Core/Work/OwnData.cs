using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Util;

namespace Concord.Core.Work;

/// <summary>One thing that goes: a file or folder (Path), or an entry in another program's settings (Files = 0).
/// Group: index | history | undo | decisions | library | pc | window | temp | connection.</summary>
public sealed record OwnPiece(string Path, string What, long Bytes, int Files, string Group);

/// <summary>One thing that stays, and why.</summary>
public sealed record OwnKept(string Path, string What, string Why);

/// <summary>Something at work: What it is, and what to close (or run) first.</summary>
public sealed record OwnBlocker(string What, string Close);

public sealed class OwnPlan
{
    public string Scope { get; init; } = "";                 // fresh | remove
    public string? Workspace { get; init; }                  // fresh: the one list
    public string? Instance { get; init; }
    public string? Profile { get; init; }
    /// <summary>When the list was last read (state\inventory.json); null when never.</summary>
    public DateTime? LastLooked { get; init; }
    public List<OwnPiece> Goes { get; } = [];
    public List<OwnKept> Stays { get; } = [];
    public List<OwnBlocker> Blockers { get; } = [];
    /// <summary>Remove: the part of Stays that Concord would take away, but the Recycle Bin does not take.</summary>
    internal List<OwnKept> Stuck { get; } = [];
    /// <summary>Among the blockers is a command that may end by itself in a moment.</summary>
    internal bool Passing { get; set; }
    /// <summary>Changes that can still be taken back with Concord's Undo.</summary>
    public int Undoable { get; set; }
    public bool KeepUndo { get; set; }
    public bool Decisions { get; init; }
    /// <summary>Why nothing can be done at all (no proof that the folder is Concord's); null when it can.</summary>
    public string? Refused { get; set; }
    public long Bytes => Goes.Sum(g => g.Bytes);
    /// <summary>What was shown, in one word: --expect refuses when the plan is another one by now.</summary>
    public string Token => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",
        [Scope, Workspace ?? "", $"{Undoable} {KeepUndo} {Decisions}", .. Goes.Select(g => g.Path.ToLowerInvariant()).Order(StringComparer.Ordinal)]))))[..16];
}

public sealed class OwnResult
{
    public string State { get; set; } = "";                  // done | partly | refused | failed
    public string Message { get; set; } = "";
    public List<string> Gone { get; set; } = [];
    public List<OwnKept> Left { get; set; } = [];
    public int Exit => State switch { "done" => 0, "partly" or "refused" => 2, _ => 1 };
}

/// <summary>What Concord keeps outside its own folder, and the way to be rid of it: "Start fresh" (one list) and "Remove
/// Concord's data" (this PC). Everything goes to the Recycle Bin. A folder counts as Concord's only by its workspace.json,
/// in it only the names Concord writes are taken, and nothing behind a link or junction is followed or moved.</summary>
public static partial class OwnData
{
    // ---------------- what tests swap ----------------

    public static Action<string> Recycle { get; set; } = RecycleBin.Send;
    public static Func<string, string?> NoBin { get; set; } = RecycleBin.WhyNone;

    // ---------------- a workspace's own names ----------------

    private static readonly Dictionary<string, (string What, string Group)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cache"] = ("file index, made again by the next scan", "index"),
        ["catalog"] = ("what Concord read in each mod, made again by the next scan", "index"),
        ["state"] = ("reports and results of the checks", "index"),
        ["staging"] = ("files it built and had not delivered yet", "index"),
        ["xfix"] = ("work files of record patches", "index"),
        ["runs"] = ("one log per run", "history"),
        ["logs"] = ("copies of the game's logs", "history"),
        ["gui"] = ("the window's list of past checks", "history"),
        ["baseline"] = ("the list as it was when it worked, to compare with", "history"),
        [Installs] = ("install history: which archive went into which mod. It cannot be made again", "history"),
        ["ledger"] = ("history of the changes made with Concord", "undo"),
        ["backups"] = ("copies of files from before a change, and everything else that lies in that folder", "undo"),
        ["answers"] = ("your answers", "decisions"),
        ["decisions"] = ("your decisions", "decisions"),
        ["rules"] = ("your own rules", "decisions"),
        ["ignore.txt"] = ("the mods you told it to leave out", "decisions"),
        [Marker] = ("the note that says which list this is", "index"),
        [Readme] = ("a note about this folder", "index"),
    };

    private const string Marker = "workspace.json";
    private const string Readme = "README.txt";
    private const string Installs = "installs";
    private const string Dates = "list-history";
    private const string SharedWhy = "all profiles of this Mod Organizer use it";

    /// <summary>In state\: the records Undo reads.</summary>
    private static readonly string[] UndoFolders =
        ["mo2-changes", "linkfix-changes", "xfix-changes", "plugupd-changes", "redo-changes", "setting-changes", "hotkey-changes"];
    private static readonly HashSet<string> UndoNames = new(
        [.. UndoFolders, "mo2-change.json", "mo2-queue.json", "mo2-queue", "recipes", "darkface", "record-clashes.fix.json", "record-clashes.patches", "bisect"],
        StringComparer.OrdinalIgnoreCase);

    private const string ForUndo = "kept for Undo";

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A name in a workspace that Concord writes: README.txt only with Concord's own first line.</summary>
    private static bool IsOwn(string path) => Path.GetFileName(path) is var n && (BinFolder().IsMatch(n) || Known.ContainsKey(n) && (!Same(n, Readme) || Workspace.OwnReadme(path)));

    // ---------------- proof ----------------

    private sealed record Own(string Root, string Instance, string Profile);

    private static bool Link(string path)
    {
        try { return (Directory.Exists(path) ? new DirectoryInfo(path) : (FileSystemInfo)new FileInfo(path)).LinkTarget != null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    private static bool There(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>The list a folder belongs to, by its workspace.json; or why it is not touched.</summary>
    private static (Own? Own, string? Why) Prove(string root)
    {
        var file = Path.Combine(root, Marker);
        if (!File.Exists(file)) return (null, "it has no workspace.json, so nothing says that it is Concord's");
        if (Path.GetDirectoryName(root) is not { } up || File.Exists(Path.Combine(root, "ModOrganizer.ini")) || File.Exists(Path.Combine(root, "ModOrganizer.exe")))
            return (null, "it is Mod Organizer's own folder or a whole drive");
        if (Link(root) || Link(file) || Link(up)) return (null, "it is a link to another folder");
        string? instance, profile, created;
        try
        {
            var j = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            (instance, profile, created) = ((string?)j?["instance"], (string?)j?["profile"], (string?)j?["created"]);
            if (instance is not { Length: > 0 } || profile is not { Length: > 0 } || string.IsNullOrEmpty((string?)j?["concord_version"]) || !Path.IsPathFullyQualified(instance))
                return (null, "its workspace.json is not one that Concord wrote");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            return (null, "its workspace.json cannot be read");
        }
        if (Workspace.OwnInstance(root) is { } mo2) return (new Own(root, mo2, profile), null);
        // a folder the user picked: when anything else lies in it, none of it is taken. A folder of one of the names that
        // was there before the workspace is the user's too. A note of 0.2.3 and older has the clock's words without the zone
        DateTime? made = DateTime.TryParse(created, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var c) ? c.ToUniversalTime().AddMinutes(-1) : null;
        var other = Directory.EnumerateFileSystemEntries(root).FirstOrDefault(e => !IsOwn(e) || made != null && Directory.Exists(e) && Directory.GetCreationTimeUtc(e) < made);
        return other == null ? (new Own(root, instance, profile), null) : (null, $"it also holds something that is not Concord's ({Path.GetFileName(other)})");
    }

    /// <summary>Size and number of files, never through a link; Links: there is one in it.</summary>
    internal static (long Bytes, int Files, bool Links) Measure(string path)
    {
        if (Link(path)) return (0, 0, true);
        if (File.Exists(path)) return (new FileInfo(path).Length, 1, false);
        long bytes = 0;
        var (files, links) = (0, false);
        var todo = new Stack<string>([path]);
        while (todo.Count > 0)
            foreach (var e in new DirectoryInfo(todo.Pop()).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                if (e.LinkTarget != null) links = true;
                else if (e is FileInfo f) (bytes, files) = (bytes + f.Length, files + 1);
                else todo.Push(e.FullName);
        return (bytes, files, links);
    }

    private const string ByHand = "look at it and delete it yourself";

    private static void Take(OwnPlan plan, string path, string what, string group)
    {
        if (!There(path)) return;
        try
        {
            var (bytes, files, links) = Measure(path);
            if (links) plan.Stays.Add(new(path, what, $"there is a link to another folder in it: {ByHand}"));
            else plan.Goes.Add(new(path, what, bytes, files, group));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            plan.Stays.Add(new(path, what, $"Windows did not let Concord read it: {e.Message}"));
        }
    }

    // ---------------- undo ----------------

    /// <summary>How many changes made from this workspace can still be taken back. A record that cannot be read counts: it is
    /// never thrown away as if it were nothing.</summary>
    internal static int Undoable(string root)
    {
        var state = Path.Combine(root, "state");
        var n = 0;
        foreach (var d in UndoFolders) n += In(Path.Combine(state, d));
        n += In(Path.Combine(state, "darkface", "journal")) + In(Path.Combine(state, "recipes", "journal")) + In(Path.Combine(state, "live"), "*.undo.json");
        // a cleaned plugin has its record in the mod it made; its first copy lies here
        return n + (Path.Combine(root, "backups", "itm") is var itm && Directory.Exists(itm) && !Link(itm) ? Directory.EnumerateFileSystemEntries(itm).Count() : 0);

        static int In(string dir, string pattern = "*.json") => Directory.Exists(dir) && !Link(dir) ? Directory.EnumerateFiles(dir, pattern).Count(Open) : 0;

        static bool Open(string file)
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o) return true;
                if (o["undone"] is JsonValue u && u.TryGetValue<bool>(out var undone)) return !undone;
                var outcome = o["outcome"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
                return !new[] { "undone", "rolled back", "ended (no change)" }.Any(x => outcome.StartsWith(x, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { return true; }
        }
    }

    // ---------------- Start fresh ----------------

    /// <summary>When this workspace's list was last read; null when never.</summary>
    public static DateTime? LastLooked(string root) =>
        Path.Combine(root, "state", "inventory.json") is var f && File.Exists(f) ? File.GetLastWriteTime(f) : null;

    /// <summary>Everything Concord knows about one list, and what it noted about houseCARL's setup. Settings, tool paths and
    /// the library its profiles share stay. houseCarl: where houseCARL is, to name it.</summary>
    public static OwnPlan Fresh(string root, bool keepUndo = true, bool decisions = false, string? houseCarl = null) =>
        Settled(() => FreshNow(root, keepUndo, decisions, houseCarl));

    private static OwnPlan FreshNow(string root, bool keepUndo, bool decisions, string? houseCarl)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var (own, why) = Prove(root);
        var plan = new OwnPlan { Scope = "fresh", Workspace = root, Instance = own?.Instance, Profile = own?.Profile, LastLooked = LastLooked(root), Decisions = decisions };
        if (own == null) { plan.Refused = $"Concord does not touch {root}: {why}."; return plan; }
        if (!File.Exists(Path.Combine(own.Instance, "ModOrganizer.ini")))
        {
            plan.Refused = $"This list's Mod Organizer is not in {own.Instance} any more, so there is nothing to start again. 'Remove Concord's data' takes the old data away.";
            return plan;
        }
        plan.Undoable = Undoable(root);
        plan.KeepUndo = keepUndo && plan.Undoable > 0;
        List(plan, own, decisions, plan.KeepUndo);
        if (Path.Combine(own.Instance, "Concord", "library") is var lib && Directory.Exists(lib))
            plan.Stays.Add(new(lib, "notes on mods and shared decisions", SharedWhy));
        var home = Path.Combine(UserFolders.LocalAppData(), "Concord");
        if (!Link(home)) Take(plan, Path.Combine(home, BindingNote), BindingWhat, "pc");
        if (Path.Combine(home, "tools.json") is var tools && File.Exists(tools)) plan.Stays.Add(new(tools, "the places of your tools", "a setting, not about this list"));
        plan.Stays.Add(new(home, "Concord's settings", "they are not about this list"));
        HouseCarlStays(plan, houseCarl);
        Made(plan, own.Instance);
        if (Way(root, [.. plan.Goes.Where(g => g.Group != "pc")]) is { Why: { } stuck } way)
            plan.Blockers.Add(new(stuck, $"Concord deletes nothing for good. {(way.Deep != null ? "Delete that file yourself" : $"You can delete it yourself: {root}")}, then look again"));
        AtWork(plan, [root], null);
        return plan;
    }

    private const string BindingNote = "housecarl-binding.json";
    private const string BindingWhat = "what Concord noted about houseCARL's setup";

    /// <summary>houseCARL is never taken along: people look for it in the list.</summary>
    private static void HouseCarlStays(OwnPlan plan, string? exe)
    {
        if (exe == null || Path.GetDirectoryName(exe) is not { } dir) return;
        var inside = dir.StartsWith(ToolFinder.ConcordDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        plan.Stays.Add(new(dir, "houseCARL", inside ? "it is another program, but it lies in Concord's own folder and goes when you delete that one"
            : "it is another program: remove it yourself if you do not want it"));
    }

    private static void List(OwnPlan plan, Own own, bool decisions, bool keepUndo)
    {
        // which archive went into which mod is true for every profile, and Concord reads it for all of them
        var installs = plan.Scope == "fresh" && Path.Combine(own.Root, Installs) is var h && Directory.Exists(h) && Directory.EnumerateFileSystemEntries(h).Any();
        // the kept copies of the mod list say when a mod was turned on or moved: no scan can make them again
        var dates = plan.Scope == "fresh" && Path.Combine(own.Root, "state", Dates) is var ld && Directory.Exists(ld) && !Link(ld) && Directory.EnumerateFileSystemEntries(ld).Any();
        foreach (var path in Directory.EnumerateFileSystemEntries(own.Root).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(path);
            if (!IsOwn(path)) { plan.Stays.Add(new(path, "not Concord's", "Concord did not make it")); continue; }
            if (!Known.TryGetValue(name, out var k)) { Take(plan, path, "left from a start fresh that was stopped", "index"); continue; }
            if (installs && Same(name, Installs)) { plan.Stays.Add(new(path, "install history: which archive went into which mod", SharedWhy)); continue; }
            if (keepUndo && k.Group == "undo") { plan.Stays.Add(new(path, k.What, ForUndo)); continue; }
            if (!decisions && k.Group == "decisions")
            {
                if (!Directory.Exists(path) || Directory.EnumerateFileSystemEntries(path).Any()) plan.Stays.Add(new(path, k.What, "you did not tick it"));
                continue;
            }
            // what stays needs the note that says whose it is
            if ((Same(name, Marker) || Same(name, Readme)) && (keepUndo || !decisions || installs || dates)) continue;
            if ((keepUndo || dates) && Same(name, "state") && !Link(path)) State(plan, path, k.What, k.Group, keepUndo, dates);
            else Take(plan, path, k.What, k.Group);
        }
    }

    /// <summary>state\ without the records Undo needs (undo) and the kept copies of the mod list (dates).</summary>
    private static void State(OwnPlan plan, string state, string what, string group, bool undo, bool dates)
    {
        if (undo) plan.Stays.Add(new(state, "the undo list", ForUndo));
        if (dates) plan.Stays.Add(new(Path.Combine(state, Dates), "when each mod was turned on, off or moved", "it cannot be made again"));
        foreach (var path in Directory.EnumerateFileSystemEntries(state).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(path);
            if (undo && UndoNames.Contains(name) || dates && Same(name, Dates) || name.StartsWith('.') && (name.EndsWith(".lock", StringComparison.Ordinal) || name.EndsWith(".who", StringComparison.Ordinal))) continue;
            if (undo && Same(name, "live") && Directory.Exists(path) && !Link(path))
                foreach (var l in Directory.EnumerateFileSystemEntries(path).Where(l => !l.EndsWith(".undo.json", StringComparison.OrdinalIgnoreCase))) Take(plan, l, what, group);
            else Take(plan, path, what, group);
        }
    }

    [GeneratedRegex(@"^(Concord - .+|Concord (Link Fix|Redo|Companion)\b.*|houseCARL - Concord .+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MadeMod();

    /// <summary>What Concord made for the game: only named, it is the user's to keep or to remove in Mod Organizer.</summary>
    private static void Made(OwnPlan plan, string instance)
    {
        if (!File.Exists(Path.Combine(instance, "ModOrganizer.ini"))) return;
        const string why = "the game may use it: remove it in Mod Organizer if you do not want it";
        try
        {
            var inst = new Instance(instance);
            foreach (var d in Dirs(inst.ModsDir).Where(d => MadeMod().IsMatch(Path.GetFileName(d)))) plan.Stays.Add(new(d, "a mod made with Concord", why));
            foreach (var d in Dirs(inst.ProfilesDir).Where(d => File.Exists(Path.Combine(d, Deliver.Installer.Marker)))) plan.Stays.Add(new(d, "a profile made with Concord", why));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }

        static IEnumerable<string> Dirs(string d) => Directory.Exists(d) ? Directory.EnumerateDirectories(d).Order(StringComparer.OrdinalIgnoreCase) : [];
    }

    // ---------------- doing it ----------------

    public static OwnResult DoFresh(string root, bool keepUndo = true, bool decisions = false, string? expect = null, string? houseCarl = null)
    {
        var plan = Fresh(root, keepUndo, decisions, houseCarl);
        if (Refuse(plan, expect) is { } no) return no;
        var r = new OwnResult();
        try { Bin(plan.Workspace!, [.. plan.Goes.Where(g => g.Group != "pc")], r); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new() { State = "failed", Message = $"Nothing was removed: {e.Message}" }; }
        // the note on houseCARL goes below: the other Mod Organizers it names stay known
        Remember([plan.Workspace, .. BoundInstances(Path.Combine(UserFolders.LocalAppData(), "Concord"))]);
        // the same list again, empty: the window and the commands go on with it
        Workspace.Init(new Instance(plan.Instance!), plan.Profile!, plan.Workspace);
        foreach (var g in plan.Goes.Where(g => g.Group == "pc")) One(g.Path, g.What, r);
        r.State = r.Left.Count > 0 ? "partly" : "done";
        r.Message = (r.Gone.Count > 0 ? $"Concord forgot what it knew about {plan.Profile}{(plan.KeepUndo ? ", and kept the undo list" : "")}. The old data is in the Recycle Bin."
            : $"There was nothing to forget about {plan.Profile}.") + (plan.Stays.Any(s => Same(s.Path, Path.Combine(plan.Workspace!, Installs))) ? " The install history stays: all profiles use it." : "") + (plan.Stays.Any(s => Same(Path.GetFileName(s.Path), Dates)) ? " The dates of your mods stay too." : "") + (r.Left.Count > 0 ? $" {r.Left.Count} {(r.Left.Count == 1 ? "thing is" : "things are")} still there. The reason is beside each." : "");
        return r;
    }

    private static OwnResult? Refuse(OwnPlan plan, string? expect) =>
        plan.Refused != null ? new() { State = "refused", Message = plan.Refused }
        : plan.Blockers.Count > 0 ? new() { State = "refused", Message = "Nothing was changed. " + string.Join(" ", plan.Blockers.Select(b => $"{b.What}: {b.Close}.")) }
        : expect != null && !Same(expect, plan.Token) ? new() { State = "refused", Message = "Nothing was changed: the data is not the same any more as in the list you saw. Look at the list again." }
        : null;

    [GeneratedRegex(@"^Concord (data \d{4}-\d\d-\d\d \d{6}|old\d?)$")]
    private static partial Regex BinFolder();

    /// <summary>How one list's pieces go to the Recycle Bin, or why they cannot. Whole: nothing stays, so the workspace folder
    /// goes itself. Else they go in one folder in it (Folder), and every path in them gets longer by its name: a short name
    /// where the one with the date does not fit. Deep: the path that is too long.</summary>
    private static (bool Whole, string Folder, string? Why, string? Deep) Way(string root, IReadOnlyList<OwnPiece> goes)
    {
        if (goes.Count == 0) return (false, root, null, null);
        var whole = Directory.EnumerateFileSystemEntries(root).All(e => goes.Any(g => Same(g.Path, e)));
        var deep = goes.Select(g => Longest(g.Path)).MaxBy(p => p.Length)!;
        var room = RecycleBin.LongestPath - deep.Length;
        string[] names = ["Concord data " + DateTime.Now.ToString("yyyy-MM-dd HHmmss"), "Concord old", .. Enumerable.Range(2, 8).Select(i => $"Concord old{i}")];
        var folder = whole ? root : names.FirstOrDefault(n => n.Length + 1 <= room && !There(Path.Combine(root, n))) is { } name ? Path.Combine(root, name) : null;
        if (room < 0 || folder == null) return (whole, root, $"a path in it is too long for the Recycle Bin ({deep})", deep);
        return (whole, folder, goes.Select(g => NoBin(g.Path)).FirstOrDefault(w => w != null), null);
    }

    /// <summary>The longest path in it, itself included.</summary>
    private static string Longest(string path) => !Directory.Exists(path) ? path
        : Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Prepend(path).MaxBy(p => p.Length)!;

    private static string ByYourself(string why, string path) => $"{why}. Concord deletes nothing for good; you can delete it yourself: {path}";

    /// <summary>One list's pieces to the Recycle Bin, all or none. Nothing stays: the workspace folder goes itself. Else the
    /// pieces are moved into one folder first (a file in use shows there, and everything goes back), and that folder goes.</summary>
    private static void Bin(string root, IReadOnlyList<OwnPiece> goes, OwnResult r)
    {
        if (goes.Count == 0) return;
        var (whole, folder, why, _) = Way(root, goes);
        if (why != null) throw new IOException(ByYourself(why, root));
        var state = Path.Combine(root, "state");
        var moved = new List<(string From, string To)>();
        // no command that writes this list starts in the middle of it
        var held = WorkspaceLock.Acquire(root, TimeSpan.FromSeconds(2), who: $"concord workspace, pid {Environment.ProcessId}, since {DateTime.Now:HH:mm:ss}");
        try
        {
            foreach (var g in goes.Where(_ => !whole).OrderBy(g => Same(g.Path, state)))
            {
                if (Same(g.Path, state)) held.Dispose();     // the lock lies in it: it goes last
                var to = Path.Combine(folder, Path.GetRelativePath(root, g.Path));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                Move(g.Path, to);
                moved.Add((g.Path, to));
            }
            held.Dispose();
            Recycle(whole ? root : folder);
        }
        catch
        {
            held.Dispose();
            foreach (var (from, to) in Enumerable.Reverse(moved))
                try { Move(to, from); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (Directory.Exists(folder))
                foreach (var d in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Append(folder)) Empty(d);
            throw;
        }
        r.Gone.AddRange(goes.Select(g => g.Path));

        static void Move(string from, string to) { if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to); }
    }

    /// <summary>Takes a folder away only when nothing at all is in it.</summary>
    private static void Empty(string dir)
    {
        try { if (Directory.Exists(dir) && !Link(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir, recursive: false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
