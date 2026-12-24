using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One page of a FOMOD installer: the options to take on it (checkboxes not named are unticked unless the
/// installer locks them; a radio group takes the one named). Page, when given, must appear on the page.</summary>
public sealed class FomodStep
{
    public string? Page { get; set; }
    public List<string> Select { get; set; } = [];
}

/// <summary>One install of the queue file: an archive the user downloaded, the NEW mod folder it goes into, the FOMOD
/// choices page by page, and the plugins to tick.</summary>
public sealed class InstallQueueItem
{
    public string Archive { get; set; } = "";
    public string Folder { get; set; } = "";
    public List<FomodStep>? Fomod { get; set; }
    public List<string> Plugins { get; set; } = [];
}

public sealed class InstallQueueSpec
{
    public List<InstallQueueItem> Items { get; set; } = [];
}

public sealed class InstallQueuePlanItem
{
    public int N { get; set; }
    public string Archive { get; set; } = "";
    public string? Path { get; set; }
    public long Size { get; set; }
    public string Folder { get; set; } = "";
    public List<FomodStep> Fomod { get; set; } = [];
    public List<string> Plugins { get; set; } = [];
    public List<string> Problems { get; set; } = [];
}

public sealed class InstallQueuePlan
{
    public string File { get; set; } = "";
    public List<InstallQueuePlanItem> Items { get; set; } = [];
    public List<string> Problems { get; set; } = [];
    public bool Ok => Problems.Count == 0 && Items.Count > 0 && Items.All(i => i.Problems.Count == 0);
}

/// <summary>What happened to one install of a run.</summary>
public sealed class InstallQueueDone
{
    public int N { get; set; }
    public string Folder { get; set; } = "";
    public string Archive { get; set; } = "";
    public List<string> Plugins { get; set; } = [];
    /// <summary>installed | failed | not run | moved out</summary>
    public string State { get; set; } = "not run";
    /// <summary>MO2 made the folder in this run (rollback / undo move it out).</summary>
    public bool Created { get; set; }
    /// <summary>MO2 was asked to install it, and no folder of this name was there. Saved before MO2 is asked: a run that
    /// stops before MO2 answers still knows that the folder is its own.</summary>
    public bool Started { get; set; }
    public string? Error { get; set; }
    public string? Check { get; set; }
}

/// <summary>One run of a queue (state\mo2-queue.json while its window is open; state\mo2-queue\ID.json after). Id = the
/// MO2 change window's id.</summary>
public sealed class InstallQueueRun
{
    public string Id { get; set; } = "";
    public string File { get; set; } = "";
    public string Started { get; set; } = "";
    public string? Ended { get; set; }
    /// <summary>refused | stopped | ended | rolled back | undone</summary>
    public string Outcome { get; set; } = "";
    public string? Error { get; set; }
    public List<InstallQueueDone> Items { get; set; } = [];
    public string? Ledger { get; set; }
}

public sealed class InstallQueueContext
{
    public string StateDir { get; init; } = "";
    public string BackupsRoot { get; init; } = "";
    public string LedgerFile { get; init; } = "";
    public string ProfileDir { get; init; } = "";
    public string Instance { get; init; } = "";
    public string ModsDir { get; init; } = "";
    public string LockFile { get; init; } = "";
    public string Holder { get; init; } = "";
    public int Floor { get; init; }
    public ISet<string> Running { get; init; } = new HashSet<string>();
    /// <summary>What runs at this moment, asked again before and after every archive; not given = Running.</summary>
    public Func<ISet<string>>? Look { get; init; }
    internal ISet<string> RunningNow() => Look?.Invoke() ?? Running;
    public string Source { get; init; } = "user";
    /// <summary>The user gave the agent's confirm note (a write while MO2 is in use).</summary>
    public bool Confirmed { get; init; }
    public DateTime Now { get; init; } = DateTime.Now;
    public TimeSpan Poll { get; init; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan InstallTimeout { get; init; } = TimeSpan.FromMinutes(30);
}

/// <summary>The batch install queue (DESIGN 51, writing half item 3): a list of (archive, folder, FOMOD choices, plugins)
/// run as ONE 'mo2 begin' .. 'mo2 end' window. Each archive goes through MO2's own installer (the Concord Install MO2
/// plugin's installMod, reached through MO2 Agent Control's call), its dialogs answered from the item, then the mod
/// enabled and its plugins ticked through the agent, a read-back and a 'mo2 check' after each. The first error stops the
/// batch with the window open: rollback (MO2 closed) puts the lists back and moves the new folders out. Concord never
/// downloads: an archive is a file the user already has (MO2's nxm handoff).</summary>
public static class InstallQueue
{
    public const string Extension = "ConcordInstall";
    public static string OpenFile(string stateDir) => System.IO.Path.Combine(stateDir, "mo2-queue.json");
    public static string DoneFile(string stateDir, string id) => System.IO.Path.Combine(stateDir, "mo2-queue", id + ".json");
    public static InstallQueueRun? Open(string stateDir) => File.Exists(OpenFile(stateDir)) ? Json.Read<InstallQueueRun>(OpenFile(stateDir)) : null;

    private static readonly string[] PluginExt = [".esp", ".esm", ".esl"];

    /// <summary>Reads and checks the queue file; nothing is written. An archive is a path, or a file name in MO2's
    /// downloads folder; a link is refused (Concord never downloads).</summary>
    public static InstallQueuePlan Plan(string file, string downloadsDir, string modsDir)
    {
        var plan = new InstallQueuePlan { File = System.IO.Path.GetFullPath(file) };
        InstallQueueSpec? spec;
        try
        {
            var text = File.ReadAllText(file);
            spec = text.TrimStart().StartsWith('[')
                ? new InstallQueueSpec { Items = System.Text.Json.JsonSerializer.Deserialize<List<InstallQueueItem>>(text, Json.Options) ?? [] }
                : System.Text.Json.JsonSerializer.Deserialize<InstallQueueSpec>(text, Json.Options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            plan.Problems.Add($"cannot read {file}: {e.Message}");
            return plan;
        }
        if (spec == null || spec.Items.Count == 0) { plan.Problems.Add("the queue holds no items ({\"items\": [{\"archive\", \"folder\", \"fomod\", \"plugins\"}]})"); return plan; }
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var n = 0;
        foreach (var it in spec.Items)
        {
            var p = new InstallQueuePlanItem { N = ++n, Archive = it.Archive?.Trim() ?? "", Folder = it.Folder?.Trim() ?? "", Fomod = it.Fomod ?? [], Plugins = it.Plugins ?? [] };
            plan.Items.Add(p);
            if (p.Archive.Length == 0) p.Problems.Add("no archive");
            else if (p.Archive.Contains("://") || p.Archive.StartsWith("nxm:", StringComparison.OrdinalIgnoreCase))
                p.Problems.Add("a link, not a file: Concord never downloads - download it through MO2 (the page's Mod Manager Download button), then name the archive");
            else
            {
                var path = System.IO.Path.IsPathRooted(p.Archive) ? p.Archive : System.IO.Path.Combine(downloadsDir, p.Archive);
                if (!File.Exists(path)) p.Problems.Add($"no archive {path} (a file name in MO2's downloads folder {downloadsDir}, or its full path)");
                else if (!System.IO.Path.GetFullPath(path).StartsWith(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(downloadsDir)) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    p.Problems.Add($"{path} is not in MO2's downloads folder {downloadsDir}: move the archive there first");
                else { p.Path = System.IO.Path.GetFullPath(path); p.Size = new FileInfo(path).Length; }
            }
            if (p.Folder.Length == 0) p.Problems.Add("no folder (the new mod folder's name)");
            else if (p.Folder.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || p.Folder.EndsWith('.') || p.Folder.EndsWith(' ') || p.Folder is "." or "..")
                p.Problems.Add($"'{p.Folder}' cannot be a folder name");
            else if (p.Folder.EndsWith("_separator", StringComparison.OrdinalIgnoreCase) || p.Folder.Equals("overwrite", StringComparison.OrdinalIgnoreCase))
                p.Problems.Add($"'{p.Folder}' is a name MO2 keeps for itself");
            else if (Directory.Exists(System.IO.Path.Combine(modsDir, p.Folder)))
                p.Problems.Add($"a mod folder '{p.Folder}' exists: the queue installs into NEW folders only (an update into an existing folder is MO2's Replace / Merge, by hand)");
            else if (!folders.Add(p.Folder)) p.Problems.Add($"'{p.Folder}' is named twice in the queue");
            foreach (var pl in p.Plugins)
                if (!PluginExt.Contains(System.IO.Path.GetExtension(pl).ToLowerInvariant()) || pl.IndexOfAny(['\\', '/']) >= 0)
                    p.Problems.Add($"'{pl}' is not a plugin file name (.esp / .esm / .esl)");
            for (var k = 0; k < p.Fomod.Count; k++)
                if (p.Fomod[k].Select is not { Count: > 0 }) p.Problems.Add($"fomod page {k + 1} names no option (select)");
        }
        return plan;
    }

    public static string Render(InstallQueuePlan plan, InstallQueueRun? run)
    {
        var sb = new StringBuilder($"# MO2 install queue\n\n- file: {plan.File}\n");
        if (run != null) sb.AppendLine($"- run {run.Id}: {run.Outcome}{(run.Error != null ? " - " + run.Error : "")}");
        else sb.AppendLine(plan.Ok ? "- preview: nothing has changed yet" : "- NOT READY: fix the problems below");
        foreach (var p in plan.Problems) sb.AppendLine("- PROBLEM: " + p);
        sb.AppendLine();
        foreach (var i in plan.Items)
        {
            var done = run?.Items.FirstOrDefault(d => d.N == i.N);
            sb.AppendLine($"## {i.N}. {i.Folder}{(done != null ? $" - {done.State}" : "")}\n");
            sb.AppendLine($"- archive: {i.Path ?? i.Archive}{(i.Path != null ? $" ({i.Size / 1024.0 / 1024.0:0.0} MB)" : "")}");
            sb.AppendLine($"- into a NEW mod folder '{i.Folder}', through MO2's own installer, then enabled");
            for (var k = 0; k < i.Fomod.Count; k++)
                sb.AppendLine($"- FOMOD page {k + 1}{(i.Fomod[k].Page is { } pg ? $" ({pg})" : "")}: {string.Join(", ", i.Fomod[k].Select)}");
            if (i.Fomod.Count == 0) sb.AppendLine("- FOMOD: none given (an installer that asks stops the queue)");
            sb.AppendLine(i.Plugins.Count > 0 ? $"- tick: {string.Join(", ", i.Plugins)}" : "- tick: no plugins");
            foreach (var p in i.Problems) sb.AppendLine("- PROBLEM: " + p);
            if (done?.Error != null) sb.AppendLine("- ERROR: " + done.Error);
            if (done?.Check != null) sb.AppendLine("- mo2 check: " + done.Check);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(60);

    private static JsonObject Ask(IMo2Agent agent, string cmd, JsonObject? args, TimeSpan? timeout = null)
    {
        var r = agent.Send(cmd, args, timeout ?? Quick);
        if (r["ok"]?.GetValue<bool>() != true)
            throw new InvalidOperationException($"MO2 {(r["refused"]?.GetValue<bool>() == true ? "refused" : "answered an error to")} {cmd}: {r["error"]}" +
                                                (r["refused"]?.GetValue<bool>() == true ? " - step away from MO2 for a few minutes, or run again with --confirm \"<who approved>\"" : ""));
        return r;
    }

    private static List<JsonObject> Rows(JsonObject reply, string key) => (reply[key] as JsonArray ?? []).OfType<JsonObject>().ToList();

    /// <summary>The checks before anything is taken: the plan, the agent (this instance, this profile, the Concord Install
    /// extension), MO2 not in use without the user's note, and the guard once for the batch (lock, game, tools, floor).
    /// Null = go ahead.</summary>
    public static string? Preflight(InstallQueuePlan plan, IMo2Agent agent, InstallQueueContext c)
    {
        if (!plan.Ok) return "the queue is not ready: " + string.Join("; ", plan.Problems.Concat(plan.Items.SelectMany(i => i.Problems.Select(p => $"{i.N}. {p}"))));
        if (Mo2Change.Open(c.StateDir) is { } open) return $"an MO2 change is already open ({open.Id}: {open.Reason}) - end or roll it back first";
        if (RolledBackHalf(c.StateDir) is { } half)
            return $"the install queue {half.Run.Id} was rolled back, but new mod folders of it are still in mods: close MO2 and run 'concord mo2 rollback' again first";
        JsonObject info;
        try { info = Ask(agent, "info", null); }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException) { return "MO2 does not answer: " + e.Message; }
        var inst = info["instance"]?.ToString() ?? "";
        if (!SamePath(inst, c.Instance)) return $"the MO2 that answers runs the instance {inst}, not this workspace's {c.Instance}";
        var profile = info["profile"]?.ToString() ?? "";
        if (!profile.Equals(System.IO.Path.GetFileName(c.ProfileDir.TrimEnd('\\', '/')), StringComparison.OrdinalIgnoreCase))
            return $"MO2 has the profile '{profile}' selected, not this workspace's '{System.IO.Path.GetFileName(c.ProfileDir.TrimEnd('\\', '/'))}': select it in MO2 first";
        if (!(info["extensions"] as JsonArray ?? []).Any(x => x?.ToString() == Extension))
            return $"MO2 has no '{Extension}' extension: copy companion-mo2\\concord\\concord_install into MO2's plugins folder and restart MO2 (it hands an archive to MO2's own installer)";
        if (info["in_use"]?.GetValue<bool>() == true && !c.Confirmed)
            return $"MO2 is in use ({info["in_use_why"]}): leave it for a few minutes, or run again with --confirm \"<who approved>\"";
        var g = Mo2WriteGuard.Check(c.ProfileDir, c.LockFile, null, c.Floor, TimeSpan.FromHours(24), c.Running, mo2MayRun: true);
        // begin makes the backup of the lists, so the guard's own backup check does not apply
        if (g.Checks.Where(x => !x.Ok && x.Name != "backup").ToList() is { Count: > 0 } bad)
            return "the MO2 write guard says no: " + string.Join("; ", bad.Select(x => $"{x.Name}: {x.What}"));
        return null;
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(System.IO.Path.GetFullPath(a).TrimEnd('\\', '/'), System.IO.Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>Runs the queue in one window. The first error stops it with the window open (run.Outcome "stopped"); all
    /// done ends the window (ledger kind mo2). Refused before anything is taken: Outcome "refused".</summary>
    public static InstallQueueRun Run(InstallQueuePlan plan, IMo2Agent agent, InstallQueueContext c, Action<string> say)
    {
        var run = new InstallQueueRun { File = plan.File, Started = c.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
            Items = plan.Items.Select(i => new InstallQueueDone { N = i.N, Folder = i.Folder, Archive = i.Path ?? i.Archive, Plugins = i.Plugins }).ToList() };
        if (Preflight(plan, agent, c) is { } why) { run.Outcome = "refused"; run.Error = why; return run; }
        var reason = Ledger.Own($"install queue {System.IO.Path.GetFileName(plan.File)}: {plan.Items.Count} archive(s) into {string.Join(", ", plan.Items.Select(i => i.Folder))}", 280);
        var s = Mo2Change.Begin(c.StateDir, c.BackupsRoot, c.ProfileDir, c.LockFile, c.Holder, reason, c.Floor, c.Running, c.Now);
        run.Id = s.Id;
        Json.Write(OpenFile(c.StateDir), run);
        say($"MO2 change {s.Id} open: lock taken, lists backed up ({s.BackupDir}), {s.Ticked} plugins ticked{(s.Floor > 0 ? $", floor {s.Floor}" : "")}");
        foreach (var item in plan.Items)
        {
            var done = run.Items.Single(d => d.N == item.N);
            try
            {
                GameClosed(c);
                InstallOne(item, done, agent, c, say, () => Json.Write(OpenFile(c.StateDir), run));
                var d = Mo2Change.Check(s, c.RunningNow());
                done.Check = Mo2Change.Summary(d);
                Mo2Change.Saw(c.StateDir, s);
                if (d.Errors.Count > 0) throw new InvalidOperationException("mo2 check: " + string.Join("; ", d.Errors));
                done.State = "installed";
                say($"  {item.N}. {item.Folder}: installed, enabled{(item.Plugins.Count > 0 ? ", ticked " + string.Join(", ", item.Plugins) : "")}; mo2 check: no errors");
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException or System.Net.Sockets.SocketException
                                          or AggregateException or System.Text.Json.JsonException)
            {
                done.State = "failed";
                done.Error = (e is AggregateException ae ? ae.InnerException ?? e : e).Message;
                if (done.Started && Directory.Exists(System.IO.Path.Combine(c.ModsDir, item.Folder))) done.Created = true;
                run.Outcome = "stopped";
                run.Error = $"{item.N}. {item.Folder}: {done.Error}";
                Json.Write(OpenFile(c.StateDir), run);
                // what this install changed in the lists so far is the queue's own: a rollback takes it back without asking
                try { Mo2Change.Saw(c.StateDir, s); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
                say($"  {item.N}. {item.Folder}: FAILED - {done.Error}");
                return run;
            }
            Json.Write(OpenFile(c.StateDir), run);
        }
        try
        {
            // MO2 keeps modlist.txt in memory: a refresh with save writes it before the window's last check
            Ask(agent, "refresh", new JsonObject { ["save"] = true });
            var (_, e) = Mo2Change.End(c.StateDir, c.LedgerFile, s, c.RunningNow(), c.Source, false, DateTime.Now);
            run.Ledger = e?.Id;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            run.Outcome = "stopped";
            run.Error = "the window's last check: " + e.Message;
            Json.Write(OpenFile(c.StateDir), run);
            return run;
        }
        run.Outcome = "ended";
        run.Ended = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
        Json.Write(DoneFile(c.StateDir, run.Id), run);
        File.Delete(OpenFile(c.StateDir));
        return run;
    }

    /// <summary>A long queue: the game can be started while it runs.</summary>
    private static void GameClosed(InstallQueueContext c)
    {
        if (Mo2Change.Game.Where(c.RunningNow().Contains).ToList() is { Count: > 0 } game)
            throw new InvalidOperationException($"{string.Join(", ", game)} was started while the queue ran: nothing installed from here on");
    }

    private static void InstallOne(InstallQueuePlanItem item, InstallQueueDone done, IMo2Agent agent, InstallQueueContext c, Action<string> say, Action save)
    {
        var folder = System.IO.Path.Combine(c.ModsDir, item.Folder);
        if (Directory.Exists(folder)) throw new InvalidOperationException($"a mod folder '{item.Folder}' appeared since the preview: nothing installed");
        if (item.Path == null || !File.Exists(item.Path)) throw new InvalidOperationException($"the archive {item.Path ?? item.Archive} is gone");
        say($"  {item.N}. {item.Folder}: MO2 installs {System.IO.Path.GetFileName(item.Path)}");
        done.Started = true;
        save();
        var call = new JsonObject
        {
            ["plugin"] = Extension, ["action"] = "install",
            ["args"] = new JsonObject { ["archive"] = item.Path, ["name"] = item.Folder },
        };
        var task = Task.Run(() => agent.Send("call", call, c.InstallTimeout));
        var deadline = DateTime.UtcNow + c.InstallTimeout;
        var step = 0;
        string? failed = null;
        while (!task.Wait(c.Poll))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"MO2's installer did not finish in {c.InstallTimeout.TotalMinutes:0} minutes (its dialog may still be open)");
            JsonObject tree;
            try { tree = agent.Send("ui_tree", new JsonObject { ["labels"] = true }, Quick); }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or System.Text.Json.JsonException) { continue; }
            if (tree["ok"]?.GetValue<bool>() != true || tree["modal"] is not JsonObject) continue;
            var dec = InstallDialogs.Decide(tree, item, step, failed != null);
            if (dec.Error != null && failed == null) failed = dec.Error;
            foreach (var (cmd, args) in dec.Requests)
            {
                var r = agent.Send(cmd, args, Quick);
                if (r["ok"]?.GetValue<bool>() != true && failed == null) failed = $"answering MO2's dialog '{tree["modal"]?["title"]}': {r["error"]}";
            }
            step = dec.NextStep;
        }
        var reply = task.Result;
        if (Directory.Exists(folder)) done.Created = true;
        if (failed != null) throw new InvalidOperationException(failed);
        if (reply["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException($"MO2's installer: {reply["error"]}");
        var installed = reply["result"]?["installed"]?.ToString();
        if (installed == null) throw new InvalidOperationException("MO2's installer installed nothing (cancelled, or the archive was not accepted)");
        if (!installed.Equals(item.Folder, StringComparison.Ordinal))
            throw new InvalidOperationException($"MO2 installed into '{installed}', not '{item.Folder}' (the name was changed in its dialog)");
        if (item.Fomod.Count > 0 && step < item.Fomod.Count)
            throw new InvalidOperationException($"the queue gives {item.Fomod.Count} FOMOD page(s), MO2's installer asked {step}: check the choices");
        // read back: the folder holds files and MO2 lists the mod
        if (!Directory.Exists(folder) || !Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(f => !System.IO.Path.GetFileName(f).Equals("meta.ini", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"MO2 says installed, but {folder} holds no files");
        if (!Rows(Ask(agent, "mods", null), "mods").Any(m => m["name"]?.ToString() == item.Folder))
            throw new InvalidOperationException($"MO2 does not list '{item.Folder}' after the install");
        Ask(agent, "set_mods", new JsonObject { ["names"] = new JsonArray(item.Folder), ["active"] = true });
        Ask(agent, "refresh", new JsonObject { ["save"] = true });
        if (Rows(Ask(agent, "mods", new JsonObject { ["active_only"] = true }), "mods").All(m => m["name"]?.ToString() != item.Folder))
            throw new InvalidOperationException($"'{item.Folder}' is not enabled after set_mods");
        if (item.Plugins.Count == 0) return;
        var plugins = Rows(Ask(agent, "plugins", null), "plugins");
        var names = new JsonArray();
        foreach (var want in item.Plugins)
        {
            var row = plugins.FirstOrDefault(p => string.Equals(p["name"]?.ToString(), want, StringComparison.OrdinalIgnoreCase));
            if (row == null) throw new InvalidOperationException($"MO2 lists no plugin '{want}' after the install (the archive's plugins: " +
                                                                 $"{string.Join(", ", plugins.Where(p => p["origin"]?.ToString() == item.Folder).Select(p => p["name"]))})");
            if (row["origin"]?.ToString() != item.Folder)
                throw new InvalidOperationException($"'{want}' comes from '{row["origin"]}', not from the new folder '{item.Folder}': not ticked");
            names.Add(row["name"]!.ToString());
        }
        Ask(agent, "set_plugins", new JsonObject { ["names"] = names, ["active"] = true });
        var now = Rows(Ask(agent, "plugins", null), "plugins");
        var off = names.Select(n => n!.ToString()).Where(n => now.All(p => p["name"]?.ToString() != n || p["active"]?.GetValue<bool>() != true)).ToList();
        if (off.Count > 0) throw new InvalidOperationException($"not ticked after set_plugins: {string.Join(", ", off)}");
    }

    /// <summary>After a stopped run's lists went back ('mo2 rollback'), or a finished run's ('mo2 undo'): the folders the
    /// run made move out of MO2's mods into BACKUP\installed\ (never deleted). MO2 and the game must be closed. Left = why a
    /// folder stays, whole, in mods; the others still move, and the same command moves it once that is gone.</summary>
    public static (List<string> Moved, List<string> Left) MoveOut(InstallQueueRun run, string stateDir, string modsDir, string backupDir, ISet<string> running)
    {
        var moved = new List<string>();
        var left = new List<string>();
        var busy = Mo2Change.Game.Append("ModOrganizer").Where(running.Contains).ToList();
        if (busy.Count > 0) return (moved, [$"{string.Join(", ", busy)} running: close MO2 and the game first"]);
        foreach (var d in Staying(run, modsDir))
        {
            var dest = System.IO.Path.Combine(backupDir, "installed", d.Folder);
            for (var k = 2; Directory.Exists(dest); k++) dest = System.IO.Path.Combine(backupDir, "installed", $"{d.Folder} ({k})");
            try
            {
                if (SafeMove.Folder(System.IO.Path.Combine(modsDir, d.Folder), dest) is { } rest)
                    left.Add($"{d.Folder} is in the backup, but its old copy {rest} could not be deleted: delete that one by hand");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left.Add(e.Message); continue; }
            d.State = MovedOut;
            moved.Add(d.Folder);
            Json.Write(Open(stateDir)?.Id == run.Id ? OpenFile(stateDir) : DoneFile(stateDir, run.Id), run);
        }
        return (moved, left);
    }

    private const string MovedOut = "moved out";

    /// <summary>The folders this run made that are still in mods. A folder that moved out does not count again: one of the
    /// same name made later is the user's.</summary>
    public static List<InstallQueueDone> Staying(InstallQueueRun run, string modsDir) =>
        run.Items.Where(i => (i.Created || i.Started) && i.State != MovedOut && Directory.Exists(System.IO.Path.Combine(modsDir, i.Folder))).ToList();

    /// <summary>A rolled back run whose folders are still to move out of mods (a file in one was open, or Concord stopped
    /// between the two steps), and its change. Null = none.</summary>
    public static (InstallQueueRun Run, Mo2ChangeSession Change)? RolledBackHalf(string stateDir) =>
        Open(stateDir) is { } q && Change(stateDir, q.Id) is { Outcome: "rolled back" } s ? (q, s) : null;

    /// <summary>The run of an undone change whose folders are still to move out of mods. Null = none, or the undo itself was
    /// taken back since, or a record of the two cannot be read (nothing is guessed then).</summary>
    public static InstallQueueRun? UndoneHalf(string stateDir, Mo2ChangeSession s)
    {
        try
        {
            return s.Outcome?.StartsWith("undone (", StringComparison.Ordinal) == true && File.Exists(DoneFile(stateDir, s.Id)) &&
                Change(stateDir, s.Outcome["undone (".Length..].TrimEnd(')'))?.Outcome?.StartsWith("undone", StringComparison.Ordinal) != true &&
                Json.Read<InstallQueueRun>(DoneFile(stateDir, s.Id)) is { Outcome: "ended" } q ? q : null;
        }
        catch (InvalidDataException) { return null; }
    }

    private static Mo2ChangeSession? Change(string stateDir, string id) =>
        System.IO.Path.Combine(stateDir, "mo2-changes", id + ".json") is var f && File.Exists(f) ? Json.Read<Mo2ChangeSession>(f) : null;

    /// <summary>The run's record after its folders moved out (rollback of an open run, or undo of a finished one).</summary>
    public static void Close(string stateDir, InstallQueueRun run, string outcome, List<string> moved)
    {
        run.Outcome = outcome;
        run.Ended = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
        run.Error = moved.Count > 0 ? $"moved out: {string.Join(", ", moved)}" : run.Error;
        Json.Write(DoneFile(stateDir, run.Id), run);
        if (Open(stateDir)?.Id == run.Id) File.Delete(OpenFile(stateDir));
    }
}

/// <summary>What to do about the modal dialog MO2's installer has open, from the agent's ui_tree: the FOMOD installer
/// (tick the step's options, then Next / Install), the name dialog (the item's folder name, then OK), a folder that
/// exists (Cancel: new folders only), a progress dialog (wait), anything else (Cancel, and the item fails).</summary>
public static class InstallDialogs
{
    public sealed record Decision(List<(string Cmd, JsonObject Args)> Requests, int NextStep, string? Error);

    private static Decision Wait(int step) => new([], step, null);

    private static (string Cmd, JsonObject Args) Cancel(List<JsonObject> buttons)
    {
        var b = buttons.FirstOrDefault(x => x["role"]?.ToString() == "reject") ?? buttons.FirstOrDefault(x => x["text"]?.ToString() is "Cancel" or "&Cancel" or "No");
        return b?["role"]?.ToString() == "reject"
            ? ("ui_answer_modal", new JsonObject { ["role"] = "reject" })
            : ("ui_answer_modal", b != null ? new JsonObject { ["text"] = b["text"]!.ToString() } : new JsonObject { ["role"] = "reject" });
    }

    private static string Clean(string? s) => (s ?? "").Replace("&", "");

    public static Decision Decide(JsonObject tree, InstallQueuePlanItem item, int step, bool failing)
    {
        var modal = tree["modal"]!.AsObject();
        var title = modal["title"]?.ToString() ?? "";
        var cls = modal["class"]?.ToString() ?? "";
        var buttons = (modal["buttons"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var texts = buttons.Select(b => Clean(b["text"]?.ToString())).ToList();
        var controls = (tree["controls"] as JsonArray ?? []).OfType<JsonObject>().Where(x => x["window"] == null || x["window"]?.ToString() == title).ToList();
        var options = controls.Where(x => x["kind"]?.ToString() is "checkbox" or "radio" && x["visible"]?.GetValue<bool>() != false).ToList();
        // MO2 extracting or copying: its own progress window; never cancelled here
        if (cls.Contains("Progress", StringComparison.OrdinalIgnoreCase) || texts.Count == 1 && texts[0] == "Cancel" && options.Count == 0) return Wait(step);
        if (failing) return new([Cancel(buttons)], step, null);
        // a folder of that name exists (MO2's Merge / Replace / Rename question)
        if (texts.Contains("Merge") || texts.Contains("Replace"))
            return new([Cancel(buttons)], step, $"MO2 says a mod named '{item.Folder}' exists (Merge / Replace / Rename): the queue installs into new folders only - cancelled");
        // the FOMOD installer: options, and Next or Install
        if (options.Count > 0 && (texts.Contains("Next") || texts.Contains("Install")))
        {
            if (step >= item.Fomod.Count)
                return new([Cancel(buttons)], step, item.Fomod.Count == 0
                    ? "the archive has a FOMOD installer and the item gives no fomod choices - cancelled"
                    : $"the FOMOD installer has more than the {item.Fomod.Count} page(s) the item gives - cancelled");
            var want = item.Fomod[step];
            if (want.Page is { Length: > 0 } page && !controls.Any(x => (x["text"]?.ToString() ?? "").Contains(page, StringComparison.OrdinalIgnoreCase) ||
                                                                         (x["where"]?.ToString() ?? "").Contains(page, StringComparison.OrdinalIgnoreCase)))
                return new([Cancel(buttons)], step, $"FOMOD page {step + 1} is not '{page}' - cancelled");
            var req = new List<(string, JsonObject)>();
            foreach (var opt in want.Select)
            {
                var hit = options.Where(x => x["text"]?.ToString() == opt).ToList();
                if (hit.Count == 0)
                    return new([Cancel(buttons)], step, $"FOMOD page {step + 1} has no option '{opt}' (its options: {string.Join(", ", options.Select(x => x["text"]))}) - cancelled");
                if (hit.Count > 1) return new([Cancel(buttons)], step, $"FOMOD page {step + 1} has {hit.Count} options named '{opt}' - cancelled");
                if (hit[0]["enabled"]?.GetValue<bool>() == false && hit[0]["checked"]?.GetValue<bool>() != true)
                    return new([Cancel(buttons)], step, $"FOMOD page {step + 1}: '{opt}' cannot be chosen (the installer locks it) - cancelled");
                if (hit[0]["checked"]?.GetValue<bool>() != true) req.Add(("ui_set", new JsonObject { ["text"] = opt, ["value"] = true }));
            }
            // checkboxes the step does not name come off, unless the installer locks them
            foreach (var x in options.Where(x => x["kind"]?.ToString() == "checkbox" && x["checked"]?.GetValue<bool>() == true &&
                                                  x["enabled"]?.GetValue<bool>() != false && !want.Select.Contains(x["text"]?.ToString() ?? "")))
                req.Add(("ui_set", new JsonObject { ["text"] = x["text"]!.ToString(), ["value"] = false }));
            req.Add(("ui_click", new JsonObject { ["text"] = texts.Contains("Next") && step + 1 < item.Fomod.Count ? Next(buttons) : Finish(buttons) }));
            return new(req, step + 1, null);
        }
        // the name dialog (quick install): the folder name, then OK
        var name = controls.FirstOrDefault(x => x["kind"]?.ToString() is "combo" or "edit" && x["read_only"]?.GetValue<bool>() != true &&
                                                (x["editable"] == null || x["editable"]?.GetValue<bool>() == true));
        if (name != null && texts.Contains("OK") && options.Count == 0)
        {
            var req = new List<(string, JsonObject)>();
            if (name["value"]?.ToString() != item.Folder)
                req.Add(("ui_set", name["name"]?.ToString() is { Length: > 0 } objectName
                    ? new JsonObject { ["name"] = objectName, ["value"] = item.Folder }
                    : new JsonObject { ["text"] = name["text"]?.ToString(), ["value"] = item.Folder }));
            req.Add(("ui_answer_modal", new JsonObject { ["text"] = buttons.First(b => Clean(b["text"]?.ToString()) == "OK")["text"]!.ToString() }));
            return new(req, step, null);
        }
        var said = modal["text"]?.ToString() is { Length: > 0 } t ? $": \"{t}\"" : "";
        return new([Cancel(buttons)], step, $"MO2 asked something the queue cannot answer ('{title}'{said}) - cancelled");
    }

    private static string Next(List<JsonObject> b) => b.First(x => Clean(x["text"]?.ToString()) == "Next")["text"]!.ToString();

    private static string Finish(List<JsonObject> b) =>
        (b.FirstOrDefault(x => Clean(x["text"]?.ToString()) == "Install") ?? b.First(x => Clean(x["text"]?.ToString()) == "Next"))["text"]!.ToString();
}
