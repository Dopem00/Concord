using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord mo2 begin | check | end | rollback | status: a guard around the MO2 writes an agent makes with
/// mo2-agent / houseCARL / MO2 itself (brainstorm 18 Dec #8). Concord writes the lock, its backups, its ledger entry and -
/// on rollback only - the three lists back.</summary>
public static partial class Program
{
    /// <summary>The write lock: --lock, CONCORD_MO2_LOCK, a private pack's mo2_lock, else MO2_WRITE.lock in the instance folder.</summary>
    private static string Mo2LockFile(Workspace ws, Dictionary<string, string> o) =>
        o.GetValueOrDefault("lock") ?? Environment.GetEnvironmentVariable("CONCORD_MO2_LOCK") ?? PrivatePack.Setting("mo2_lock")
        ?? Path.Combine(ws.Config.Instance, "MO2_WRITE.lock");

    private static string Mo2ProfileDir(Workspace ws, Dictionary<string, string> o) =>
        o.GetValueOrDefault("profile-dir") ?? Path.Combine(new Instance(ws.Config.Instance).ProfilesDir, ws.Config.Profile);

    /// <summary>The lock file's own words when they say more than "held" / "free" (", text: FREE (lead 12:07, refresh done)").</summary>
    private static string LockText(string lockFile)
    {
        try { return File.Exists(lockFile) && File.ReadAllText(lockFile).Trim() is { Length: > 0 } t ? $" (its text: {(t.Length > 120 ? t[..120] + "..." : t).Replace('\r', ' ').Replace('\n', ' ')})" : ""; }
        catch (IOException) { return ""; }
    }

    private static string RunningLine(ISet<string> running)
    {
        var game = new[] { "SkyrimSE", "SkyrimVR", "skse64_loader" }.Where(running.Contains).ToList();
        return $"game: {(game.Count > 0 ? "RUNNING" : "not running")}; MO2: {(running.Contains("ModOrganizer") ? "running" : "not running")}";
    }

    /// <summary>concord launch-check [--save NAME] [--lock FILE] [--floor N]: what to fix before a launch (reads only).
    /// -> state\launch-check.md; exit 2 when something is not ready.</summary>
    private static int RunLaunchCheck(Workspace ws, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var floor = int.TryParse(o.GetValueOrDefault("floor") ?? Environment.GetEnvironmentVariable("CONCORD_MO2_FLOOR"), out var f) ? f : PrivatePack.IntSetting("mo2_floor") ?? 0;
        string? save = null;
        if (o.GetValueOrDefault("save") is { } name)
        {
            var folder = CoSave.SavesFolder(profile, o.GetValueOrDefault("my-games"));
            save = File.Exists(name) ? name : Path.Combine(folder, name.EndsWith(".ess", StringComparison.OrdinalIgnoreCase) ? name : name + ".ess");
            if (!File.Exists(save))
            {
                // a save number ("72"): the newest save with that number
                save = int.TryParse(name, out var num) ? SaveList.List(folder, 400, []).FirstOrDefault(r => r.Number == num) is { } hit ? Path.Combine(folder, hit.File) : null : null;
                if (save == null) return Fail($"no save '{name}' in {folder} - 'concord saves list' shows them by number");
            }
        }
        var r = LaunchCheck.Run(profile, v, Mo2WriteGuard.Running(), Mo2LockFile(ws, o), floor, save);
        // configured commands (rules\launch.json + private packs): fail on a non-zero exit
        LaunchCheck.RunCommands(r, LaunchCheck.Commands());
        var md = Path.Combine(ws.StateDir, "launch-check.md");
        AtomicFile.WriteAllText(md, LaunchCheck.Render(r));
        Console.WriteLine(r.Ready ? "launch check: READY" : "launch check: NOT READY - " + string.Join("; ", r.Items.Where(i => !i.Ok).Select(i => i.Name)));
        foreach (var i in r.Items) Console.WriteLine($"  [{(i.Ok ? "ok" : "NO")}] {i.Name}: {i.What}");
        if (r.Save is { } s) Console.WriteLine($"  save {s.Number}: {s.Character}, level {s.Level}, {s.Location}, game time {s.GameTime}, written {s.Written:yyyy-MM-dd HH:mm}");
        Console.WriteLine($"-> {md}");
        return r.Ready ? 0 : 2;
    }

    /// <summary>concord pin add FILE [--key K] [--value V] [--why TEXT] | list | check | drop ID - pinned values (Pins).
    /// check -> state\pins.md, exit 2 on a drift.</summary>
    private static int RunPin(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var f = Concord.Core.Update.Pins.Load(ws.Root);
        switch (a.Count > 0 ? a[0] : "check")
        {
            case "add":
            {
                if (a.Count < 2) return Fail("usage: concord pin add FILE [--key K] [--value V] [--why TEXT]  (the key as 'concord keys FILE' shows it; no key = the whole file)");
                if (!File.Exists(a[1])) return Fail($"no file {a[1]} - name the file the game or tool reads (its full path)");
                Concord.Core.Update.Pin p;
                try { p = Concord.Core.Update.Pins.Add(f, a[1], o.GetValueOrDefault("key"), o.GetValueOrDefault("value"), o.GetValueOrDefault("why")); }
                catch (InvalidOperationException e) { return Fail(e.Message); }
                Concord.Core.Update.Pins.Save(ws.Root, f);
                Console.WriteLine($"pinned {p.Id}: {p.File}{(p.Key != null ? " " + p.Key + " = " + p.Value : " (whole file, sha256 " + p.Value[..12] + ")")}");
                Console.WriteLine("  next: concord pin check after a launch or a tool run");
                return 0;
            }
            case "drop":
                if (a.Count < 2) return Fail("usage: concord pin drop ID  ('concord pin list' shows the ids)");
                if (f.Pins.RemoveAll(p => p.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase)) == 0) return Fail($"no pin {a[1]} - 'concord pin list' shows the ids");
                Concord.Core.Update.Pins.Save(ws.Root, f);
                Console.WriteLine($"dropped {a[1]}");
                return 0;
            case "list" or "check":
            {
                if (f.Pins.Count == 0) { Console.WriteLine("no pins yet - concord pin add FILE --key K --why TEXT"); return 0; }
                var states = Concord.Core.Update.Pins.Check(f);
                var md = Path.Combine(ws.StateDir, "pins.md");
                AtomicFile.WriteAllText(md, Concord.Core.Update.Pins.Render(states));
                var drift = states.Count(s => s.State != "same");
                Console.WriteLine($"pins: {states.Count}, {states.Count(s => s.State == "DRIFT")} drift, {states.Count(s => s.State == "gone")} gone");
                foreach (var s in states.Where(s => a.Count > 0 && a[0] == "list" || s.State != "same")) Console.WriteLine("  " + Concord.Core.Update.Pins.Line(s));
                if (drift > 0) Console.WriteLine("  next: set the pinned values again (the file names them), then find what rewrites them (its launch / tool run)");
                Console.WriteLine($"-> {md}");
                return drift > 0 && a.Count > 0 && a[0] == "check" ? 2 : 0;
            }
            default:
                return Fail("usage: concord pin add FILE [--key K] [--value V] [--why TEXT] | list | check | drop ID");
        }
    }

    private static int RunMo2(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var sub = a.Count > 0 ? a[0] : "status";
        var running = Mo2WriteGuard.Running();
        var now = DateTime.Now;
        var source = o.GetValueOrDefault("source") ?? "lead";
        var open = Mo2Change.Open(ws.StateDir);
        switch (sub)
        {
            case "begin":
            {
                var reason = o.GetValueOrDefault("reason") ?? (a.Count > 1 ? string.Join(" ", a.Skip(1)) : null);
                if (string.IsNullOrWhiteSpace(reason)) return Fail("usage: concord mo2 begin --reason TEXT [--holder WHO] [--lock FILE] [--floor N] [--profile-dir DIR]");
                var holder = o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? Environment.UserName;
                var floor = int.TryParse(o.GetValueOrDefault("floor") ?? Environment.GetEnvironmentVariable("CONCORD_MO2_FLOOR"), out var f) ? f : PrivatePack.IntSetting("mo2_floor") ?? 0;
                var lockFile = Mo2LockFile(ws, o);
                var s = Mo2Change.Begin(ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Mo2ProfileDir(ws, o), lockFile, holder, reason, floor, running, now);
                Console.WriteLine($"MO2 change {s.Id} open: lock taken ({s.LockFile}), lists backed up ({s.BackupDir}), {s.Ticked} of {s.PluginLines} plugins ticked, " +
                                  $"{s.ModsEnabled} mods enabled{(s.Floor > 0 ? $", floor {s.Floor}" : "")}");
                if (running.Contains("ModOrganizer")) Console.WriteLine("  MO2 is running: write through it (mo2-agent / its UI); a file written beside it is lost on its next refresh or exit");
                Console.WriteLine("  now make the write; then 'concord mo2 check' (what changed) and 'concord mo2 end' (ledger + lock back), or 'concord mo2 rollback' (MO2 closed)");
                return 0;
            }
            case "check":
            {
                if (open == null)
                {
                    // no window open: a dry look - the same checks 'mo2 begin' and 'deploy guard' make, nothing taken or written
                    var floor = int.TryParse(o.GetValueOrDefault("floor") ?? Environment.GetEnvironmentVariable("CONCORD_MO2_FLOOR"), out var fl) ? fl : PrivatePack.IntSetting("mo2_floor") ?? 0;
                    var g = Mo2WriteGuard.Check(Mo2ProfileDir(ws, o), Mo2LockFile(ws, o), null, floor, TimeSpan.FromHours(24), running);
                    Console.WriteLine("no MO2 change is open (a dry look; 'concord mo2 begin --reason TEXT' opens one):");
                    Console.Write(Mo2WriteGuard.Render(g).Replace("# MO2 write guard (checks only)\n\n", ""));
                    return g.Safe ? 0 : 2;
                }
                var d = Mo2Change.Check(open, running);
                var md = Path.Combine(ws.StateDir, "mo2-change.md");
                AtomicFile.WriteAllText(md, Mo2Change.Render(open, d));
                Console.WriteLine($"MO2 change {open.Id} ({open.Reason}): {Mo2Change.Summary(d)}");
                foreach (var e in d.Errors) Console.WriteLine("  ERROR: " + e);
                foreach (var w in d.Warnings) Console.WriteLine("  WARNING: " + w);
                Console.WriteLine($"-> {md}");
                return d.Errors.Count > 0 ? 2 : 0;
            }
            case "end":
            {
                if (open == null) return Fail("no MO2 change is open in this workspace");
                var (d, e) = Mo2Change.End(ws.StateDir, Ledger.FileFor(ws.Root), open, running, source, o.ContainsKey("accept"), now);
                Console.WriteLine($"MO2 change {open.Id} ended: {Mo2Change.Summary(d)}");
                foreach (var w in d.Errors.Concat(d.Warnings)) Console.WriteLine("  NOTE: " + w);
                Console.WriteLine(e != null ? $"  ledger: {e.Id} (kind mo2) in {Ledger.FileFor(ws.Root)}" : "  nothing changed: no ledger entry");
                Console.WriteLine($"  lock given back ({open.LockFile}); backup kept: {open.BackupDir}");
                return 0;
            }
            case "rollback":
            {
                if (open == null) return Fail("no MO2 change is open in this workspace (a finished one: restore its backup folder backups\\mo2\\<id> by hand, MO2 closed)");
                var (restored, e) = Mo2Change.Rollback(ws.StateDir, Ledger.FileFor(ws.Root), open, running, source, now);
                Console.WriteLine($"MO2 change {open.Id} rolled back: {(restored.Count == 0 ? "the lists already matched the backup" : string.Join(", ", restored) + " restored from " + open.BackupDir)}");
                Console.WriteLine($"  the lists as they were: {Path.Combine(open.BackupDir, "before-rollback")}; ledger: {e.Id} (kind revert); lock given back");
                Console.WriteLine("  start MO2 again: it reads the restored lists");
                return 0;
            }
            case "status":
            {
                if (open == null)
                {
                    var lockFile = Mo2LockFile(ws, o);
                    Console.WriteLine($"no MO2 change open in this workspace; lock {lockFile}: {(Mo2Lock.Holder(lockFile) is { } held ? "HELD - " + held : "free")}{LockText(lockFile)}");
                    Console.WriteLine("  " + RunningLine(running) + " - 'concord mo2 check' gives the guard's dry look before a 'begin'");
                    return 0;
                }
                Console.WriteLine($"MO2 change {open.Id} open since {open.Started} by {open.Holder}: {open.Reason}; backup {open.BackupDir}; lock {open.LockFile}");
                return 0;
            }
            default:
                return Fail("usage: concord mo2 begin --reason TEXT [--holder WHO] [--lock FILE] [--floor N] | check | end [--accept] [--source user|reviewer|lead] | rollback | status");
        }
    }
}
