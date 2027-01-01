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
        var game = new[] { "SkyrimSE", "SkyrimVR", "skse64_loader", "sksevr_loader" }.Where(running.Contains).ToList();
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
        var r = LaunchCheck.Run(profile, v, Mo2WriteGuard.Running(), Mo2LockFile(ws, o), floor, save, Concord.Core.Steward.Catalog.NexusCatalogLocation.Resolve());
        // configured commands (rules\launch.json + private packs): fail on a non-zero exit
        LaunchCheck.RunCommands(r, LaunchCheck.Commands());
        var md = Path.Combine(ws.StateDir, "launch-check.md");
        AtomicFile.WriteAllText(md, LaunchCheck.Render(r));
        Console.WriteLine("launch check: " + r.Headline);
        foreach (var i in r.Items) Console.WriteLine($"  [{i.Mark}] {i.Name}: {i.What}");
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
                var drift = states.Count(s => s.State is "DRIFT" or "gone");
                var closed = states.Count(s => s.State == "closed");
                Console.WriteLine($"pins: {states.Count}, {states.Count(s => s.State == "DRIFT")} drift, {states.Count(s => s.State == "gone")} gone{(closed > 0 ? $", {closed} not compared" : "")}");
                foreach (var s in states.Where(s => a.Count > 0 && a[0] == "list" || s.State != "same")) Console.WriteLine("  " + Concord.Core.Update.Pins.Line(s));
                if (drift > 0) Console.WriteLine("  next: set the pinned values again (the file names them), then find what rewrites them (its launch / tool run)");
                if (closed > 0) Console.WriteLine("  a pin that is not compared can go: concord pin drop ID");
                Console.WriteLine($"-> {md}");
                return drift > 0 && a.Count > 0 && a[0] == "check" ? 2 : 0;
            }
            default:
                return Fail("usage: concord pin add FILE [--key K] [--value V] [--why TEXT] | list | check | drop ID");
        }
    }

    /// <summary>concord mo2 set --mod NAME | --plugin NAME  --on | --off | --before X | --after X  [--apply] [--json]: one change
    /// to the profile's lists (ROADMAP 2.3). Without --apply a preview in plain words (state\mo2-set.md); with it, the change
    /// in a change window of its own (MO2 and the game closed), its undo id printed.</summary>
    private static int RunMo2Set(Workspace ws, Dictionary<string, string> o, ISet<string> running, DateTime now)
    {
        var kind = o.ContainsKey("mod") ? "mod" : o.ContainsKey("plugin") ? "plugin" : null;
        const string usage = "usage: concord mo2 set --mod NAME | --plugin NAME  --on | --off | --before OTHER | --after OTHER  [--with-plugins (a mod --on / --off: its plugins too)] [--apply] [--json]";
        if (kind == null || o.ContainsKey("mod") && o.ContainsKey("plugin")) return Fail(usage);
        var name = o[kind];
        if (name == "true") return Fail(usage + " (the name after --" + kind + ")");
        bool? on = o.ContainsKey("on") ? true : o.ContainsKey("off") ? false : null;
        if (o.ContainsKey("on") && o.ContainsKey("off")) return Fail("--on or --off, not both");
        var withPlugins = o.ContainsKey("with-plugins");
        if (withPlugins && (kind != "mod" || on == null || o.ContainsKey("before") || o.ContainsKey("after"))) return Fail("--with-plugins goes with --mod NAME --on or --mod NAME --off");
        var profileDir = Mo2ProfileDir(ws, o);
        // the masters of a plugin and the plugins of a mod folder, for the warnings (a plugin others need, a master unticked)
        var inst = new Instance(ws.Config.Instance);
        var data = new Dictionary<string, IReadOnlyList<string>?>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? where = null;
        IReadOnlyList<string>? MastersOf(string plugin)
        {
            if (data.TryGetValue(plugin, out var m)) return m;
            // every plugin file's winning copy, once: the game's Data folder, then the enabled mods from lowest priority up, then Overwrite
            if (where == null)
            {
                where = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var dir in ModsOn(profileDir).Select(mod => Path.Combine(inst.ModsDir, mod)).Reverse().Prepend(inst.DataDir).Append(inst.OverwriteDir))
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var f in Directory.EnumerateFiles(dir))
                        if (Path.GetExtension(f).ToLowerInvariant() is ".esp" or ".esm" or ".esl") where[Path.GetFileName(f)] = f;
                }
            }
            return data[plugin] = where.TryGetValue(plugin, out var path) ? Concord.Core.Steward.PatchFind.PatchIndex.TryReadMasters(path) : null;
        }
        IReadOnlyList<string> PluginsOf(string mod) =>
            Directory.Exists(Path.Combine(inst.ModsDir, mod))
                ? Directory.EnumerateFiles(Path.Combine(inst.ModsDir, mod)).Select(Path.GetFileName).OfType<string>()
                    .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".esp" or ".esm" or ".esl").ToList()
                : [];
        Mo2EditPlan plan;
        try
        {
            plan = withPlugins
                ? Mo2Edit.PlanWithPlugins(profileDir, name, on!.Value, PluginsOf, x => PluginElsewhere(inst, profileDir, name, x),
                    // a mod that is off is not among the enabled ones: its plugins' masters come from its own folder
                    x => MastersOf(x) ?? (Path.Combine(inst.ModsDir, name, x) is var own && File.Exists(own) ? Concord.Core.Steward.PatchFind.PatchIndex.TryReadMasters(own) : null),
                    VirtualData.GameMasters(inst))
                : Mo2Edit.Plan(profileDir, kind, name, on, o.GetValueOrDefault("before"), o.GetValueOrDefault("after"), MastersOf, PluginsOf, x => PluginElsewhere(inst, profileDir, name, x), VirtualData.GameMasters(inst));
        }
        catch (InvalidOperationException e) { return Fail(e.Message); }
        if (kind == "plugin" && on == true && EslSlots.SlotWarning(EslSlots.FullWith(new Profile(inst, Path.GetFileName(profileDir)), plan.Name)) is { } slots) plan.Warnings.Add(slots);
        var md = Path.Combine(ws.StateDir, "mo2-set.md");
        if (!o.ContainsKey("apply"))
        {
            var kept = Kept(md, () => AtomicFile.WriteAllText(md, Mo2Edit.Render(plan, false, null)));
            if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = false, plan }, Json.Options)); return 0; }
            Console.WriteLine("Preview: nothing has changed yet.");
            foreach (var l in plan.Lines) Console.WriteLine("  " + l);
            foreach (var w in plan.Warnings) Console.WriteLine("  Note: " + w);
            Console.WriteLine("  run it: the same command with --apply (MO2 and the game closed). Undo works only until you open MO2 again");
            if (kept) Console.WriteLine($"-> {md}");
            return 0;
        }
        var holder = o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? Mo2Change.DefaultHolder;
        var reason = o.GetValueOrDefault("reason") is { } why ? Ledger.Clean(why, 300) : Ledger.Own(string.Join(" ", plan.Lines.Take(1)), 300);
        var s = Mo2Edit.Apply(plan, ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Ledger.FileFor(ws.Root), profileDir, Mo2LockFile(ws, o), holder,
            reason, running, o.GetValueOrDefault("source") ?? "user", now);
        Kept(md, () => AtomicFile.WriteAllText(md, Mo2Edit.Render(plan, true, s.Id)), "The change is made. Only its report could not be kept");
        if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = true, id = s.Id, backup = s.BackupDir, plan }, Json.Options)); return 0; }
        Console.WriteLine($"Done (change {s.Id}):");
        foreach (var l in plan.Lines) Console.WriteLine("  " + l);
        foreach (var w in plan.Warnings) Console.WriteLine("  Note: " + w);
        // the entry's id on its own line (the window's result dialog links it into History; lane w021-winwrite)
        var written = Ledger.Read(Ledger.FileFor(ws.Root)).LastOrDefault();
        Console.WriteLine($"  the lists as they were: {s.BackupDir}; ledger entry {(written != null ? written.Id : "written")}");
        Console.WriteLine($"  undo: concord mo2 undo {s.Id} --apply");
        return 0;
    }

    /// <summary>The enabled mod folders of a profile, highest priority first (modlist.txt order).</summary>
    private static List<string> ModsOn(string profileDir)
    {
        var f = Path.Combine(profileDir, "modlist.txt");
        return File.Exists(f) ? File.ReadLines(f).Where(l => l.StartsWith('+')).Select(l => l[1..].Trim()).ToList() : [];
    }

    /// <summary>concord fixit [--json]: what to install (ROADMAP 2.2) from the checks that ran: what stops the start first
    /// (missing masters, from Concord's own check too), SKSE plugins SKSE will not load, the known fixes for the crashes and findings, each with its page; the cleaned save copy (2.4) and the
    /// broken-link patch / missing masters (2.5) as steps Concord does itself. -> state\fixit.json, state\fixit.md</summary>
    private static int RunFixIt(Workspace ws, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var dllFile = Concord.Core.Deps.SkseDlls.FileFor(ws);
        var crashFile = Path.Combine(ws.StateDir, "crashes.json");
        var dlls = File.Exists(dllFile) ? Json.Read<Concord.Core.Deps.SkseDllReport>(dllFile) : null;
        var crashes = File.Exists(crashFile) ? Json.Read<CrashReport>(crashFile) : null;
        var r = FixIt.Build(dlls, crashes, mod => FixIt.PageOf(inst.ModsDir, mod), DateTime.Now, NewestReSaver(ws), LinkPlanOrClean(ws),
            Concord.Core.Deps.MasterCheck.Read(ws), HasSaves(ws, inst, o));
        Json.Write(FixIt.FileFor(ws), r);
        var md = Path.Combine(ws.StateDir, "fixit.md");
        AtomicFile.WriteAllText(md, FixIt.Render(r));
        if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(r, Json.Options)); return 0; }
        Console.WriteLine(FixIt.Summary(r));
        var n = 0;
        foreach (var i in r.Items)
        {
            Console.WriteLine($"  {++n}. {i.Do}");
            if (i.Url != null) Console.WriteLine($"     page: {i.Url}");
            if (i.Command != null) Console.WriteLine($"     Concord does it (after a preview and your yes): {i.Command}");
        }
        foreach (var m in r.Old) Console.WriteLine("  OLD: " + m);
        foreach (var m in r.Missing.Concat(r.NoAnswer)) Console.WriteLine("  NOT CHECKED: " + m);
        Console.WriteLine($"-> {md}");
        return 0;
    }

    private static bool HasSaves(Workspace ws, Instance inst, Dictionary<string, string> o)
    {
        try { return CoSave.SavesFolder(ws.OpenProfile(inst), o.GetValueOrDefault("my-games")) is var f && Directory.Exists(f) && Directory.EnumerateFiles(f, "*.ess").Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    /// <summary>The programs running now (process names); tests put their own list here.</summary>
    internal static Func<HashSet<string>> RunningNow = Mo2WriteGuard.Running;

    /// <summary>The running MO2 of an instance through MO2 Agent Control (instance, the user's confirm note) or why not;
    /// tests put a fake here, so no test ever reaches a real MO2.</summary>
    internal static Func<string, string?, (IMo2Agent? Agent, string Why)> AgentFor = (instance, confirm) => Mo2AgentClient.Connect(instance, confirm);

    /// <summary>concord mo2 queue FILE [--apply] [--confirm NOTE] [--floor N] [--lock FILE] [--json]: the batch install queue
    /// (InstallQueue). Without --apply a preview (state\mo2-queue.md); with it, one change window around every install,
    /// stopping at the first error with the window open and a rollback offered.</summary>
    private static int RunMo2Queue(Workspace ws, List<string> a, Dictionary<string, string> o, ISet<string> running, DateTime now)
    {
        const string usage = "usage: concord mo2 queue FILE [--apply] [--confirm \"<who approved>\"] [--floor N] [--lock FILE] [--json]  " +
                             "(FILE: {\"items\": [{\"archive\", \"folder\", \"fomod\": [{\"page\", \"select\": [..]}], \"plugins\": [..]}]})";
        if (a.Count < 2) return Fail(usage);
        var inst = new Instance(ws.Config.Instance);
        var plan = InstallQueue.Plan(a[1], inst.DownloadsDir, inst.ModsDir);
        var md = Path.Combine(ws.StateDir, "mo2-queue.md");
        if (!o.ContainsKey("apply"))
        {
            AtomicFile.WriteAllText(md, InstallQueue.Render(plan, null));
            if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = false, ok = plan.Ok, plan }, Json.Options)); return plan.Ok ? 0 : 2; }
            Console.WriteLine(plan.Ok ? $"Preview: nothing has changed yet. {plan.Items.Count} install(s) through MO2's own installer, in one MO2 change window:"
                                      : "The queue is NOT READY:");
            foreach (var p in plan.Problems) Console.WriteLine("  PROBLEM: " + p);
            foreach (var i in plan.Items)
            {
                Console.WriteLine($"  {i.N}. {Path.GetFileName(i.Path ?? i.Archive)} -> new folder '{i.Folder}'" +
                                  (i.Fomod.Count > 0 ? $", FOMOD {string.Join(" / ", i.Fomod.Select(f => string.Join("+", f.Select)))}" : "") +
                                  (i.Plugins.Count > 0 ? $", tick {string.Join(", ", i.Plugins)}" : ""));
                foreach (var p in i.Problems) Console.WriteLine("     PROBLEM: " + p);
            }
            if (plan.Ok) Console.WriteLine("  run it: the same command with --apply (MO2 running on this profile with MO2 Agent Control and Concord Install; the game closed)");
            Console.WriteLine($"-> {md}");
            return plan.Ok ? 0 : 2;
        }
        var confirm = o.GetValueOrDefault("confirm") is { Length: > 0 } c && c != "true" ? c : null;
        var (agent, why) = AgentFor(ws.Config.Instance, confirm);
        if (agent == null) return Fail("not run: " + why);
        var ctx = new InstallQueueContext
        {
            StateDir = ws.StateDir, BackupsRoot = Path.Combine(ws.BackupsDir, "mo2"), LedgerFile = Ledger.FileFor(ws.Root), ProfileDir = Mo2ProfileDir(ws, o),
            Instance = ws.Config.Instance, ModsDir = inst.ModsDir, LockFile = Mo2LockFile(ws, o),
            Holder = o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? Mo2Change.DefaultHolder,
            Floor = int.TryParse(o.GetValueOrDefault("floor") ?? Environment.GetEnvironmentVariable("CONCORD_MO2_FLOOR"), out var f) ? f : PrivatePack.IntSetting("mo2_floor") ?? 0,
            Running = running, Look = () => RunningNow(), Source = o.GetValueOrDefault("source") ?? "user", Confirmed = confirm != null, Now = now,
        };
        InstallQueueRun run;
        // --json: the progress lines go to stderr, stdout is the run alone (the window reads it)
        var json = o.ContainsKey("json");
        try { run = InstallQueue.Run(plan, agent, ctx, json ? Console.Error.WriteLine : Console.WriteLine); }
        catch (InvalidOperationException e) { return Fail("not run: " + e.Message); }
        AtomicFile.WriteAllText(md, InstallQueue.Render(plan, run));
        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(run, Json.Options));
            return run.Outcome == "ended" ? 0 : 2;
        }
        switch (run.Outcome)
        {
            case "refused":
                Console.WriteLine("not run: " + run.Error);
                Console.WriteLine("  nothing was taken or changed");
                break;
            case "stopped":
                Console.WriteLine($"STOPPED at {run.Error}");
                Console.WriteLine($"  installed before it: {string.Join(", ", run.Items.Where(i => i.State == "installed").Select(i => i.Folder).DefaultIfEmpty("none"))}; " +
                                  $"the MO2 change {run.Id} is still open");
                Console.WriteLine("  roll back: close MO2, then 'concord mo2 rollback --force' (the lists as they were, the new folders moved into the backup)");
                Console.WriteLine("  or keep what is installed: 'concord mo2 end' (--accept when the check shows an error you meant)");
                break;
            default:
                Console.WriteLine($"Done (change {run.Id}): {run.Items.Count} installed in one window; ledger entry {run.Ledger ?? "-"}");
                Console.WriteLine($"  undo (MO2 closed): concord mo2 undo {run.Id} --apply  - the lists back, the new folders moved into the backup");
                break;
        }
        Console.WriteLine($"-> {md}");
        return run.Outcome == "ended" ? 0 : 2;
    }

    /// <summary>A mod whose folder an undo moves out of mods is turned off only after the move (a move that fails must leave
    /// the mod as it was). What would stop MO2's list from being written is asked here, before; the step returned runs after.
    /// pluginFile: the patch's own plugin; once that file is gone its line is unticked too, so MO2's list names no ticked plugin without a file.</summary>
    private static Action ModOff(Workspace ws, Dictionary<string, string> o, string profileDir, string mod, string reason, ISet<string> running, string source, DateTime now, string? pluginFile = null)
    {
        var plan = Mo2Edit.Plan(profileDir, "mod", mod, false, null, null, _ => null, _ => []);
        var lockFile = Mo2LockFile(ws, o);
        if (Mo2Change.Open(ws.StateDir) is { } open)
            throw new InvalidOperationException($"nothing undone: an MO2 change is open ({open.Id}: {open.Reason}) - 'concord mo2 end' or 'concord mo2 rollback' first. {Mo2Change.HowToFinish(ws.StateDir)}");
        Mo2Change.FreeOwn(ws.StateDir, lockFile, now);
        if (Mo2Lock.Holder(lockFile) is { } held) throw new InvalidOperationException($"nothing undone: {Mo2Lock.HeldHelp(held, lockFile)}");
        return () =>
        {
            try
            {
                var holder = o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? Mo2Change.DefaultHolder;
                var m = Mo2Edit.Apply(plan, ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Ledger.FileFor(ws.Root), profileDir, lockFile, holder,
                    Ledger.Own(reason, 300), running, source, now);
                Console.WriteLine($"  the mod '{mod}' is turned off in MO2's list too (MO2 change {m.Id}; undo: concord mo2 undo {m.Id} --apply)");
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"  NOTE: '{mod}' could not be turned off in MO2's list ({e.Message}). Its folder is out of mods, so nothing of it loads; MO2 drops the line itself when it starts.");
            }
            if (pluginFile == null || File.Exists(pluginFile) || Path.GetFileName(pluginFile) is not { } plugin || !Ticked(profileDir, plugin)) return;
            try
            {
                var off = Mo2Edit.Apply(Mo2Edit.Plan(profileDir, "plugin", plugin, false, null, null, _ => null, _ => []), ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"),
                    Ledger.FileFor(ws.Root), profileDir, lockFile, o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? Mo2Change.DefaultHolder,
                    Ledger.Own($"{reason}, its plugin unticked", 300), running, source, now);
                Console.WriteLine($"  its plugin '{plugin}' is unticked too (MO2 change {off.Id}; undo: concord mo2 undo {off.Id} --apply)");
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"  NOTE: '{plugin}' could not be unticked in plugins.txt ({e.Message}). Its file is gone from the list; MO2 drops the line itself when it starts.");
            }
        };
    }

    private static bool Ticked(string profileDir, string plugin)
    {
        var f = Path.Combine(profileDir, "plugins.txt");
        return Mo2Change.ReadPlugins(f).Any(x => x.On && x.Name.Equals(plugin, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The last step of 'mo2 rollback' and 'mo2 undo': the new mod folders of an install queue move into the
    /// backup. One that cannot move (a file in it is open) stays whole, the run stays open, and again is the command that
    /// finishes it.</summary>
    private static int MoveQueueOut(Workspace ws, InstallQueueRun q, string backupDir, string outcome, string by, string again, ISet<string> running, string source, DateTime now)
    {
        var to = Path.Combine(backupDir, "installed");
        var mods = new Instance(ws.Config.Instance).ModsDir;
        var (moved, left) = InstallQueue.MoveOut(q, ws.StateDir, mods, backupDir, running);
        var stay = InstallQueue.Staying(q, mods).Select(i => i.Folder).ToList();
        if (stay.Count == 0) InstallQueue.Close(ws.StateDir, q, outcome, moved);
        if (moved.Count > 0)
            Ledger.Append(Ledger.FileFor(ws.Root), [Ledger.Make("revert", Ledger.Own($"install queue {q.Id} {outcome}: mod folders moved out of mods: " +
                string.Join(", ", moved), 600), now, [], [], by, source, to)]);
        if (moved.Count > 0) Console.WriteLine($"  the queue's new mod folders: {string.Join(", ", moved)} moved into {to}");
        else if (stay.Count == 0) Console.WriteLine("  the queue's new mod folders: none to move");
        foreach (var l in left) Console.WriteLine("  " + l);
        if (stay.Count > 0) Console.WriteLine($"  NOT FINISHED: the lists are back, but {string.Join(", ", stay)} is still in mods. When that is fixed, run it again: {again}");
        return left.Count > 0 ? 2 : 0;
    }

    /// <summary>An open change that a copied MO2 folder brought along: why it is none of this one's, and the way on.</summary>
    private static string? Mo2Far(Workspace ws, Mo2ChangeSession s) => Workspace.Elsewhere(ws.StateDir, s.ProfileDir, otherMo2Only: true) is { } far
        ? $"{far}. To make changes here, delete {Mo2Change.SessionFile(ws.StateDir)}" : null;

    private static int RunMo2(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var sub = a.Count > 0 ? a[0] : "status";
        var running = RunningNow();
        var now = DateTime.Now;
        var source = o.GetValueOrDefault("source") ?? "user";
        var open = Mo2Change.Open(ws.StateDir);
        switch (sub)
        {
            case "begin":
            {
                var reason = o.GetValueOrDefault("reason") ?? (a.Count > 1 ? string.Join(" ", a.Skip(1)) : null);
                if (string.IsNullOrWhiteSpace(reason)) return Fail("usage: concord mo2 begin --reason TEXT [--holder WHO] [--lock FILE] [--floor N] [--profile-dir DIR]");
                var holder = o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? "user";
                var floor = int.TryParse(o.GetValueOrDefault("floor") ?? Environment.GetEnvironmentVariable("CONCORD_MO2_FLOOR"), out var f) ? f : PrivatePack.IntSetting("mo2_floor") ?? 0;
                var lockFile = Mo2LockFile(ws, o);
                var s = Mo2Change.Begin(ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Mo2ProfileDir(ws, o), lockFile, holder, Ledger.Clean(reason, 300), floor, running, now);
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
                Mo2Change.Saw(ws.StateDir, open);
                Console.WriteLine($"MO2 change {open.Id} ({open.Reason}): {Mo2Change.Summary(d)}");
                foreach (var e in d.Errors) Console.WriteLine("  ERROR: " + e);
                foreach (var w in d.Warnings) Console.WriteLine("  WARNING: " + w);
                Console.WriteLine($"-> {md}");
                return d.Errors.Count > 0 ? 2 : 0;
            }
            case "end":
            {
                if (open == null) return Fail("no MO2 change is open in this workspace");
                if (Mo2Far(ws, open) is { } far) return Fail($"MO2 change {open.Id} is not ended: {far}");
                var (d, e) = Mo2Change.End(ws.StateDir, Ledger.FileFor(ws.Root), open, running, source, o.ContainsKey("accept"), now);
                // a stopped install queue kept as it is: its record closes like a finished one, so 'mo2 undo' moves its folders out
                if (InstallQueue.Open(ws.StateDir) is { } q && q.Id == open.Id) InstallQueue.Close(ws.StateDir, q, "ended", []);
                Console.WriteLine($"MO2 change {open.Id} ended: {Mo2Change.Summary(d)}");
                foreach (var w in d.Errors.Concat(d.Warnings)) Console.WriteLine("  NOTE: " + w);
                Console.WriteLine(e != null ? $"  ledger: {e.Id} (kind mo2) in {Ledger.FileFor(ws.Root)}" : "  nothing changed: no ledger entry");
                Console.WriteLine($"  lock given back ({open.LockFile}); backup kept: {open.BackupDir}");
                return 0;
            }
            case "rollback":
            {
                if (open == null && InstallQueue.RolledBackHalf(ws.StateDir) is { } half && Mo2Far(ws, half.Change) == null)
                {
                    Console.WriteLine($"MO2 change {half.Run.Id}: the lists are back already, its new mod folders are left to move");
                    return MoveQueueOut(ws, half.Run, half.Change.BackupDir, "rolled back", $"concord mo2 rollback {half.Run.Id}", "concord mo2 rollback", running, source, now);
                }
                if (open == null) return Fail("no MO2 change is open in this workspace (a finished one: restore its backup folder backups\\mo2\\<id> by hand, MO2 closed)");
                if ((Mo2Far(ws, open) ?? Mo2Change.MadeElsewhere(open, Mo2ProfileDir(ws, o))) is { } far) return Fail($"MO2 change {open.Id} is not rolled back: {far}");
                if (!o.ContainsKey("accept") && !o.ContainsKey("force") && Mo2Change.ChangedSince(open) is { Count: > 0 } newer && !running.Contains("ModOrganizer") &&
                    Mo2Change.Check(open, running) is { LinesBefore: var lines } since && (lines > 0 || since.Errors.Count == 0))
                {
                    Console.WriteLine($"Nothing changed yet. {string.Join(" and ", newer)} changed since this MO2 change began ({open.Started.Replace('T', ' ')}: {open.Reason}).");
                    Console.WriteLine($"  a rollback puts the lists back as they were then and takes all of this back: {Mo2Change.Summary(since)}");
                    Console.WriteLine($"  the lists as they are now would be kept in {Path.Combine(open.BackupDir, "before-rollback")}");
                    Console.WriteLine("  do it all the same: concord mo2 rollback --accept");
                    Console.WriteLine("  or keep the lists as they are now: concord mo2 end");
                    return 2;
                }
                var (restored, e) = Mo2Change.Rollback(ws.StateDir, Ledger.FileFor(ws.Root), open, running, source, now);
                Console.WriteLine($"MO2 change {open.Id} rolled back: {(restored.Count == 0 ? "the lists already matched the backup" : string.Join(", ", restored) + " restored from " + open.BackupDir)}");
                // an install queue's window: the folders MO2 made move out of mods into the backup
                var code = InstallQueue.Open(ws.StateDir) is { } q && q.Id == open.Id
                    ? MoveQueueOut(ws, q, open.BackupDir, "rolled back", $"concord mo2 rollback {open.Id}", "concord mo2 rollback", running, source, now) : 0;
                Console.WriteLine($"  the lists as they were: {Path.Combine(open.BackupDir, "before-rollback")}; ledger: {e.Id} (kind revert); lock given back");
                if (code == 0) Console.WriteLine("  start MO2 again: it reads the restored lists");
                return code;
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
            case "list":
                return RunMo2List(ws, o, now);
            case "set":
                return RunMo2Set(ws, o, running, now);
            case "queue":
                return RunMo2Queue(ws, a, o, running, now);
            case "changes":
            {
                var rows = Mo2Edit.Changes(ws.StateDir);
                if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { changes = rows }, Json.Options)); return 0; }
                if (rows.Count == 0) { Console.WriteLine("no finished MO2 changes in this workspace"); return 0; }
                foreach (var r in rows.Take(int.TryParse(o.GetValueOrDefault("last"), out var n) ? n : 20))
                    Console.WriteLine($"  {r.Id}  {r.Started}  {r.Outcome ?? "?"}  {r.Reason}  - {(r.CanUndo ? "undo: concord mo2 undo " + r.Id : "no undo: " + r.Why)}");
                return 0;
            }
            case "undo":
            {
                if (a.Count < 2) return Fail("usage: concord mo2 undo ID [--apply]  ('concord mo2 changes' lists the ids)");
                var id = a[1];
                var file = Path.Combine(ws.StateDir, "mo2-changes", id + ".json");
                if (!File.Exists(file) || Json.Read<Mo2ChangeSession>(file) is not { } s)
                    return Fail($"no finished MO2 change {id} in this workspace ('concord mo2 changes' lists them)");
                if (InstallQueue.UndoneHalf(ws.StateDir, s) is { } half && Mo2Far(ws, s) == null)
                {
                    var into = Path.Combine(s.BackupDir, "installed");
                    Console.WriteLine($"{(o.ContainsKey("apply") ? "" : "Preview: nothing has changed yet. ")}Undo {id}: the lists are back already; its new mod folders are left to move, into {into}.");
                    if (o.ContainsKey("apply"))
                        return MoveQueueOut(ws, half, s.BackupDir, "undone", $"concord mo2 undo {id}", $"concord mo2 undo {id} --apply", running, source, now);
                    Console.WriteLine($"  run it: concord mo2 undo {id} --apply  (MO2 and the game closed)");
                    return 0;
                }
                var (ok, why) = Mo2Change.MadeElsewhere(s, Mo2ProfileDir(ws, o)) is { } far ? (false, far) : Mo2Edit.Undoable(s, ws.StateDir);
                if (!ok && o.ContainsKey("apply")) return Fail($"MO2 change {id} cannot be undone: {why}");
                if (!o.ContainsKey("apply"))
                {
                    Console.WriteLine($"Preview: nothing has changed yet. Undo {id} ({s.Reason}): " +
                                      (ok ? $"put modlist.txt / plugins.txt / loadorder.txt back as they were before it, from {s.BackupDir}." : "not possible - " + why + "."));
                    if (ok) Console.WriteLine($"  run it: concord mo2 undo {id} --apply  (MO2 and the game closed)");
                    return ok ? 0 : 2;
                }
                var holder = o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? Mo2Change.DefaultHolder;
                var (u, restored) = Mo2Edit.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Ledger.FileFor(ws.Root), id, Mo2LockFile(ws, o), holder, running,
                    o.GetValueOrDefault("source") ?? "user", now);
                Console.WriteLine($"Undone {id}: {(restored.Count == 0 ? "the lists already matched" : string.Join(", ", restored) + " put back")}. " +
                                  $"The undo is change {u.Id} (in the ledger; 'concord mo2 undo {u.Id} --apply' takes it back again).");
                // a finished install queue: its new mod folders move out of mods too (into the undo's own backup folder)
                if (File.Exists(InstallQueue.DoneFile(ws.StateDir, id)) && Json.Read<InstallQueueRun>(InstallQueue.DoneFile(ws.StateDir, id)) is { Outcome: "ended" } q)
                    return MoveQueueOut(ws, q, u.BackupDir, "undone", $"concord mo2 undo {id}", $"concord mo2 undo {id} --apply", running, source, now);
                return 0;
            }
            default:
                return Fail("usage: concord mo2 begin --reason TEXT [--holder WHO] [--lock FILE] [--floor N] | check | end [--accept] [--source user|reviewer|lead] | rollback [--accept] | status" +
                            " | set --mod NAME|--plugin NAME --on|--off|--before X|--after X [--apply] | changes | undo ID [--apply] | queue FILE [--apply]");
        }
    }
}
