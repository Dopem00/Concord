using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Util;

namespace Concord.Core.Work;

/// <summary>"Remove Concord's data": every list's workspace, the per-user folder, work files in the temp folder, and what
/// 'concord connect' added to AI apps and Mod Organizer.</summary>
public static partial class OwnData
{
    /// <summary>Where Remove looks. Instances, Workspaces: named by the user, besides those Concord finds. FromWindow: the
    /// window's own files stay for now; it takes them when it is closed (WindowFiles).</summary>
    public sealed record Where(AppEnv Env, string Temp, string ConcordExe, string PluginDir, string? HouseCarl = null, bool HouseCarlOnlyByEnv = false,
        IReadOnlyList<string>? Instances = null, IReadOnlyList<string>? Workspaces = null, bool FromWindow = false)
    {
        public string Home => Path.Combine(Env.LocalAppData, "Concord");
    }

    public static OwnPlan Remove(Where at, bool keepUndo = true) => Settled(() => RemoveNow(at, keepUndo));

    private static OwnPlan RemoveNow(Where at, bool keepUndo)
    {
        var plan = new OwnPlan { Scope = "remove", Decisions = true };
        var lists = Lists(plan, at);
        var undo = lists.ToDictionary(l => l.Root, l => Undoable(l.Root));
        plan.Undoable = undo.Values.Sum();
        plan.KeepUndo = keepUndo && plan.Undoable > 0;

        var connections = Connections(at, dryRun: true);
        foreach (var (what, target, r) in connections)
            if (r.State == "dry-run") plan.Goes.Add(new(target, what, 0, 0, "connection"));
            else plan.Stays.Add(new(target, what, r.Message));
        plan.Stays.AddRange(OthersEntries(at, connections.Select(c => c.What)));
        foreach (var l in lists)
        {
            var before = plan.Goes.Count;
            List(plan, l, true, plan.KeepUndo && undo[l.Root] > 0);
            if (Way(l.Root, plan.Goes[before..]).Why is not { } why) continue;
            plan.Goes.RemoveRange(before, plan.Goes.Count - before);
            plan.Stuck.Add(new(l.Root, $"what Concord knows about {l.Profile}", ByYourself(why, l.Root)));
        }
        foreach (var inst in lists.Select(l => l.Instance).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Library(plan, Path.Combine(inst, "Concord"));
            Made(plan, inst);
            if (Path.Combine(inst, "plugins", "concord_capture") is var capture && Directory.Exists(capture))
                plan.Stays.Add(new(capture, "the Concord Capture plugin, which writes down what you install", "close Mod Organizer, then delete this folder yourself"));
        }
        foreach (var b in CodexBackups(at.Env)) Take(plan, b, BackupWhat, "connection");
        Pc(plan, at.Home);
        HouseCarlStays(plan, at.HouseCarl);
        Temp(plan, at.Temp);
        foreach (var g in plan.Goes.Where(g => g.Group is "library" or "pc" or "window" or "temp").ToList())
            if (NoBin(g.Path) is { } why)
            {
                plan.Goes.Remove(g);
                plan.Stuck.Add(new(g.Path, g.What, ByYourself(why, g.Path)));
            }
        plan.Stays.InsertRange(0, plan.Stuck);
        if (at.Env.Set("CONCORD_CATALOG_DIR") is { } own && Directory.Exists(own))
            plan.Stays.Add(new(own, "saved Nexus pages", "you chose this folder yourself (CONCORD_CATALOG_DIR)"));
        // in the folder of every edition: which of them has the newest logs says nothing about this one
        foreach (var skse in GameFolders.Candidates().Select(c => c.Folder).Append(UserFolders.MyGames()).Distinct(StringComparer.OrdinalIgnoreCase)
                     .Select(g => Path.Combine(g, "SKSE", "ConcordCompanion")).Where(Directory.Exists))
            plan.Stays.Add(new(skse, "files of the Concord Companion mod", "the mod uses them in the game: delete them after you removed the mod"));
        AtWork(plan, [.. lists.Select(l => l.Root)], at.Home);
        return plan;
    }

    // ---------------- the lists of this PC ----------------

    private static List<Own> Lists(OwnPlan plan, Where at)
    {
        var instances = new List<string>(at.Instances ?? []);
        var roots = new List<string>(at.Workspaces ?? []);
        if (Text(Path.Combine(at.Home, "last-workspace.txt"))?.Trim() is { Length: > 0 } last) roots.Add(last);
        if (Text(Path.Combine(at.Home, "gui", "settings.json")) is { } t)
            try
            {
                var j = JsonNode.Parse(t);
                if ((string?)j?["workspace"]?["root"] is { Length: > 0 } r) roots.Add(r);
                if ((string?)j?["workspace"]?["instance"] is { Length: > 0 } i) instances.Add(i);
                instances.AddRange((j?["pickedFolders"] as JsonArray ?? []).Select(p => (string?)p).Where(p => p is { Length: > 0 })!);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        instances.AddRange(Buttons(at.Env).Select(Mo2Of));
        instances.AddRange(BoundInstances(at.Home));
        // a line is a workspace or a Mod Organizer; the other look finds nothing there
        var noted = Noted(at.Home);
        roots.AddRange(noted);
        instances.AddRange(noted);
        instances = [.. instances.Where(Path.IsPathFullyQualified)];
        instances.AddRange(InstanceHints.Find(at.Env.LocalAppData, instances.ToList(), at.Env.AppData).Instances.Select(i => i.Path));

        var found = new Dictionary<string, Own>(StringComparer.OrdinalIgnoreCase);
        var refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Root(string r)
        {
            if (!Path.IsPathFullyQualified(r) || !File.Exists(Path.Combine(r, Marker))) return;
            r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(r));
            if (found.ContainsKey(r) || !refused.Add(r)) return;
            var (own, why) = Prove(r);
            if (own == null) { plan.Stays.Add(new(r, "a folder Concord worked in", $"{why}: {ByHand}")); return; }
            found[r] = own;
            instances.Add(own.Instance);
        }
        foreach (var r in roots) Root(r);
        for (var i = 0; i < instances.Count; i++)
        {
            var home = Path.Combine(instances[i], "Concord");
            if (!File.Exists(Path.Combine(instances[i], "ModOrganizer.ini")) || !Directory.Exists(home)) continue;
            if (!Link(home))
                foreach (var d in Directory.GetDirectories(home))
                {
                    Root(d);
                    // a list's folder whose note is gone (a Start fresh that was stopped, a hand that tidied up) is at least named
                    if (!File.Exists(Path.Combine(d, Marker)) && Directory.Exists(Path.Combine(d, "state")) && !IsProgram(home) && !IsProgram(d) && refused.Add(d))
                        plan.Stays.Add(new(d, "a folder Concord worked in", $"its workspace.json is gone, so nothing says that it is Concord's: {ByHand}"));
                }
            else if (refused.Add(home)) plan.Stays.Add(new(home, "a folder Concord worked in", $"it is a link to another folder: {ByHand}"));
        }
        return [.. found.Values.OrderBy(o => o.Root, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>&lt;MO2&gt;\Concord\library, beside a proven workspace. Concord unpacked into the MO2 folder has its own library
    /// there: that one is the program's.</summary>
    private static void Library(OwnPlan plan, string home)
    {
        var lib = Path.Combine(home, "library");
        if (IsProgram(home)) plan.Stays.Add(new(home, "the Concord program", "close Concord, then delete this folder yourself"));
        else if (Directory.Exists(lib) && !Link(home) && !Link(lib))
            foreach (var d in Directory.EnumerateFileSystemEntries(lib))
                if (Path.GetFileName(d).ToLowerInvariant() is "maps" or "decisions") Take(plan, d, "notes on mods and shared decisions", "library");
                else plan.Stays.Add(new(d, "not Concord's", "Concord did not make it"));
    }

    private static bool IsProgram(string dir) => File.Exists(Path.Combine(dir, "concord.exe"));

    // ---------------- %LOCALAPPDATA%\Concord and the temp folder ----------------

    // AtomicFile's temporary file (.name.pid.32hex.tmp) is among the small notes
    [GeneratedRegex(@"^(?:(?<c>connect\.json)|(?<n>last-workspace\.txt|lists\.txt|last-error\.txt|claude-code-(concord|housecarl)-before(-\d+)?\.json|mcp-out-.*\.txt|\..+\.\d+\.[0-9a-f]{32}\.tmp)|(?<t>tools\.json(\.lock|\.broken(-\d+)?)?|tools-started\.json|tools-newer\.json(\.lock)?|perf-helpers\.json)|(?<h>housecarl-binding\.json(\.\d+\.tmp)?|housecarl-data)" +
        @"|(?<a>approvals\.jsonl)|(?<p>perf)|(?<d>private)|(?<r>dotnet)|(?<x>nexus-catalog)|(?<w>wham-state)|(?<g>gui)|(?<b>WebView2))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex PcName();

    private static readonly (string Key, string What, string Group)[] PcWhat =
    [
        ("c", "the record of what Concord added to other programs", "pc"), ("n", "small notes of the command line", "pc"),
        ("t", "the places of your tools", "pc"), ("h", BindingWhat, "pc"), ("a", "the commands you allowed", "pc"), ("p", "notes of Performance mode", "pc"),
        ("d", "packs you put there for yourself", "pc"), ("r", "the .NET Concord lends to houseCARL", "pc"), ("x", "saved Nexus pages", "pc"), ("w", "notes of the Nexus search", "pc"),
        ("g", "the window's settings", "window"), ("b", "the window's browser files", "window"),
    ];

    private static void Pc(OwnPlan plan, string home)
    {
        if (!Directory.Exists(home)) return;
        if (Link(home)) { plan.Stays.Add(new(home, "Concord's settings", $"it is a link to another folder: {ByHand}")); return; }
        var program = IsProgram(home);
        if (program) plan.Stays.Add(new(home, "the Concord program", "close Concord, then delete this folder yourself"));
        foreach (var path in Directory.EnumerateFileSystemEntries(home).Order(StringComparer.OrdinalIgnoreCase))
            if (PcName().Match(Path.GetFileName(path)) is { Success: true } m)
            {
                var k = PcWhat.First(w => m.Groups[w.Key].Success);
                Take(plan, path, k.What, k.Group);
            }
            else if (!program) plan.Stays.Add(new(path, "not Concord's", "Concord did not make it"));
    }

    [GeneratedRegex(@"^concord-(linkfix-[0-9a-f-]{32,36}\.jsonl|plugin-(update|diff)-.+\.md|release-check-.+\.md)$", RegexOptions.IgnoreCase)]
    private static partial Regex TempFile();
    [GeneratedRegex(@"^concord-papyrus-[0-9a-f]{8}$", RegexOptions.IgnoreCase)]
    private static partial Regex TempFolder();

    private static void Temp(OwnPlan plan, string temp)
    {
        if (!Directory.Exists(temp)) return;
        foreach (var path in Directory.EnumerateFileSystemEntries(temp, "concord-*"))
            if (File.Exists(path) ? TempFile().IsMatch(Path.GetFileName(path))
                : TempFolder().IsMatch(Path.GetFileName(path)) && !Link(path) && (File.Exists(Path.Combine(path, "compile.ps1")) || !Directory.EnumerateFileSystemEntries(path).Any()))
                Take(plan, path, "a work file", "temp");
    }

    private static string? Text(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---------------- entries in other programs ----------------

    private const string ButtonKey = "mo2:button:";
    private const string BackupWhat = "a copy of a Codex file from before Concord's change";

    /// <summary>The button folders in Mod Organizer (&lt;MO2&gt;\plugins\concord) that connect.json knows.</summary>
    private static List<string> Buttons(AppEnv env)
    {
        try
        {
            return Text(Connect.RecordFile(env)) is { } t && JsonNode.Parse(t) is JsonObject o
                ? [.. o.Select(kv => kv.Key).Where(k => k.StartsWith(ButtonKey, StringComparison.Ordinal)).Select(k => k[ButtonKey.Length..])
                    .Where(f => Path.IsPathFullyQualified(f) && Path.GetDirectoryName(Path.GetDirectoryName(f)) != null)] : [];
        }
        catch (JsonException) { return []; }
    }

    private static string Mo2Of(string button) => Path.GetDirectoryName(Path.GetDirectoryName(button))!;

    /// <summary>Concord's entries in the AI apps and its button in Mod Organizer, each through the undo of 'concord connect':
    /// an entry somebody else wrote or changed is left and named.</summary>
    private static List<(string What, string Target, ConnectResult Result)> Connections(Where at, bool dryRun)
    {
        var list = new List<(string, string, ConnectResult)>();
        // the real undo only where the dry run found something: it would write a new connect.json for nothing
        void Add(string what, string target, Func<bool, ConnectResult> run)
        {
            var r = run(true);
            if (r.State is "not-added" or "exists-outside") return;
            if (!dryRun && r.State == "dry-run") r = run(false);
            list.Add((what, r.File ?? target, r));
        }
        foreach (var app in AiApps.Apps.Where(a => a.OneClick))
            foreach (var part in new[] { "housecarl", app.Id == "codex" ? "guide" : "plugin", "server" })
                Add(part switch { "server" => ConnectionIn(app.Name), "housecarl" => $"houseCARL's connection in {app.Name}", _ => $"Concord's skills in {app.Name}" }, app.Name,
                    dry => Connect.Run(app.Id, part, true, dry, !dry, false, false, at.Env, at.ConcordExe, at.PluginDir, at.HouseCarl, at.HouseCarlOnlyByEnv));
        foreach (var folder in Buttons(at.Env))
            Add("the Concord button in Mod Organizer", folder, dry => Mo2Button.Run(true, dry, !dry, at.Env, new Mo2Button.Where(Mo2Of(folder), "connect.json", []), "", ""));
        return list;
    }

    private static string ConnectionIn(string app) => $"Concord's connection in {app}";

    /// <summary>The entries "concord" in AI apps that the undo above does not take out: added by hand, or by a Concord in
    /// another folder. Looked for in every AI app Concord knows. known: what the undo already names.</summary>
    private static List<OwnKept> OthersEntries(Where at, IEnumerable<string> known)
    {
        var list = new List<OwnKept>();
        var said = known.ToHashSet();
        foreach (var p in AiApps.Places.Where(p => p.Kind == "config"))
        {
            var what = ConnectionIn(AiApps.Apps.First(a => a.Id == p.App).Name);
            if (said.Contains(what) || p.Path(at.Env) is not { } file || list.Any(l => Same(l.Path, file))) continue;
            if (!File.Exists(file) || AiApps.Servers(file, p.Key)?.Any(s => Same(s, "concord")) != true) continue;
            var starts = AiApps.ServerCommand(file, p.Key, "concord");
            list.Add(new(file, what, starts == null || AiApps.Starts(starts, at.ConcordExe)
                ? "you added it yourself, and it stops working when Concord is gone: take the entry \"concord\" out of this file yourself"
                : $"it starts another Concord ({AiApps.Shown(starts)}), not this one. If you do not want it, take the entry \"concord\" out of this file yourself"));
        }
        return list;
    }

    [GeneratedRegex(@"^(config\.toml|AGENTS\.md)\.concord-backup-\d{8}-\d{6}(-\d+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex CodexBackup();

    private static List<string> CodexBackups(AppEnv env) =>
        Directory.Exists(env.CodexHome) ? [.. Directory.EnumerateFiles(env.CodexHome, "*.concord-backup-*").Where(f => CodexBackup().IsMatch(Path.GetFileName(f)))] : [];

    // ---------------- doing it ----------------

    public static OwnResult DoRemove(Where at, bool keepUndo = true, string? expect = null)
    {
        var plan = Remove(at, keepUndo);
        if (Refuse(plan, expect) is { } no) return no;
        var undo = plan.Stays.Where(k => k.Why == ForUndo && Same(Path.GetFileName(k.Path), "state")).Select(k => Path.GetDirectoryName(k.Path)).ToList();
        var r = new OwnResult();
        // first the entries in other programs: their undo reads connect.json
        var connections = Connections(at, dryRun: false);
        foreach (var (what, target, c) in connections)
            if (c.State == "removed") r.Gone.Add($"{target} ({what})");
            else r.Left.Add(new(target, what, c.Message));
        var entries = r.Gone.Count;
        var record = r.Left.Count > 0 ? Connect.RecordFile(at.Env) : null;

        var workspaces = plan.Goes.Where(g => g.Group is not ("connection" or "library" or "pc" or "window" or "temp")).GroupBy(g => RootOf(g.Path), StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var w in workspaces)
        {
            // one Mod Organizer by two names (a link to it) is listed twice: gone is gone
            var there = w.Where(g => There(g.Path)).ToList();
            if (there.Count == 0) continue;
            try { Bin(w.Key, there, r); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r.Left.Add(new(w.Key, "a list's data", e.Message)); }
            EmptyHome(Path.GetDirectoryName(w.Key)!);
        }
        foreach (var g in plan.Goes.Where(g => g.Group is "library" or "pc" or "window" or "temp"))
        {
            if (at.FromWindow && g.Group == "window") continue;
            // an entry that could not be taken out needs its record for the next try
            if (record != null && Same(g.Path, record)) r.Left.Add(new(g.Path, g.What, "needed to take out what is still there"));
            else One(g.Path, g.What, r);
            if (g.Group == "library") { Empty(Path.GetDirectoryName(g.Path)!); EmptyHome(Path.GetDirectoryName(Path.GetDirectoryName(g.Path))!); }
        }
        // the undo above may have written one more
        foreach (var b in CodexBackups(at.Env).Where(b => !Link(b))) One(b, BackupWhat, r);
        r.Left.AddRange(plan.Stuck);
        Empty(at.Home);
        var (binned, left) = (r.Gone.Count - entries, r.Left.Count);
        r.State = left == 0 ? "done" : r.Gone.Count > 0 ? "partly" : "failed";
        // another Concord's entry is no failure, but it is the user's to know
        var others = OthersEntries(at, connections.Select(c => c.What));
        var still = $"{left} {(left == 1 ? "thing is" : "things are")} still there. The reason is beside each.";
        r.Message = r.State == "failed" ? $"Nothing was removed: {still}"
            : left > 0 ? binned > 0 ? $"Concord's data is in the Recycle Bin, but {still}" : $"Concord's entries in other programs are gone, but {still}"
            : (binned > 0 ? "Concord's data is in the Recycle Bin."
                : entries > 0 ? "Concord's entries in other programs are gone. There was no other data to remove."
                : at.FromWindow && plan.Goes.Any(g => g.Group == "window") ? "Only the window's own files are left. They go when it closes." : "There was nothing of Concord's to remove.")
                + (plan.KeepUndo ? $" The undo list was kept in {string.Join(" and ", undo)}." : "");
        if (others.Count > 0) r.Message += $" {(others.Count == 1 ? "One AI app still has" : $"{others.Count} AI apps still have")} an entry \"concord\" that you can take out yourself.";
        r.Left.AddRange(others);
        return r;
    }

    /// <summary>The window's own files, when it is closed: its settings and browser files, then the empty folder.</summary>
    public static OwnResult WindowFiles(AppEnv env, int after, TimeSpan wait)
    {
        var home = Path.Combine(env.LocalAppData, "Concord");
        var r = new OwnResult();
        if (after > 0)
            try
            {
                using var p = Process.GetProcessById(after);
                if (p.ProcessName.Equals("ConcordDesktop", StringComparison.OrdinalIgnoreCase) && !p.WaitForExit(wait))
                    return new() { State = "refused", Message = "The window is still open, so its files stay." };
            }
            catch (ArgumentException) { } // closed already
        if (Processes().Any(p => p.Id != after && Same(p.Name, "ConcordDesktop"))) return new() { State = "refused", Message = "The Concord window is open again, so its files stay." };
        if (Directory.Exists(home) && !Link(home))
            foreach (var name in new[] { "gui", "WebView2" })
            {
                var path = Path.Combine(home, name);
                if (!Directory.Exists(path) || Measure(path).Links) continue;
                // the browser's own processes end a little after the window
                for (var until = DateTime.UtcNow + wait; ; Thread.Sleep(500))
                {
                    var t = new OwnResult();
                    One(path, "the window's own files", t);
                    if (t.Left.Count > 0 && DateTime.UtcNow < until) continue;
                    r.Gone.AddRange(t.Gone);
                    r.Left.AddRange(t.Left);
                    break;
                }
            }
        Empty(home);
        r.State = r.Left.Count > 0 ? "partly" : "done";
        r.Message = r.Left.Count > 0 ? $"Delete this folder yourself: {r.Left[0].Path}" : "The window's own files are in the Recycle Bin.";
        return r;
    }

    /// <summary>The workspace a path of the plan lies in: the nearest folder above it with a workspace.json.</summary>
    private static string RootOf(string path)
    {
        var d = Path.GetDirectoryName(path)!;
        while (!File.Exists(Path.Combine(d, Marker))) d = Path.GetDirectoryName(d) ?? throw new InvalidOperationException($"no workspace above {path}");
        return d;
    }

    private static void One(string path, string what, OwnResult r)
    {
        if (!There(path)) return;
        try
        {
            if (NoBin(path) is { } why) throw new IOException($"{why}. You can delete it yourself");
            Recycle(path);
            r.Gone.Add(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r.Left.Add(new(path, what, e.Message)); }
    }

    private static void EmptyHome(string dir) { if (Same(Path.GetFileName(dir), "Concord")) Empty(dir); }
}
