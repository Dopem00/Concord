using System.Diagnostics;
using System.Runtime.InteropServices;
using Concord.Core.Perf;
using Concord.Core.Util;

namespace Concord.Cli;

public static partial class Program
{
    private const string PerfUsage =
        "usage: concord perf [status [--json]] | explain | on [--until-exit] [--elevated] | off | watch [--until-exit] [--elevated] [--wait MIN]\n" +
        "                    | ab --log FILE [--arm A|B] [--note TEXT]   [--game NAME] [--every SECONDS] [--helpers FILE]";

    /// <summary>concord perf: performance mode for a CPU with fast and slow cores (11 Dec corepin.ps1, ported). While the
    /// game runs it gets the fast cores and High priority; the helpers in rules\perf-helpers.json go to the slow cores
    /// (every 30 s, new ones too); all of it is put back when the game exits, on off, on Ctrl+C, and on the next perf
    /// command after a watcher was killed (perf\state.json). No workspace, no registry, no admin unless --elevated.
    ///   status   the processor's split, the plan, the helper list, the watcher, the game, what is changed now
    ///   explain  the plain explanation (what it does, what not, no guaranteed gain, how to undo)
    ///   on       starts a hidden watcher (perf watch) and returns; off stops it and puts everything back
    ///   watch    the watcher in this window: waits for the game, applies, sweeps, restores; --until-exit ends after one game
    ///   ab       one A/B record (arm, machine, game cores / priority, helpers, power plan) appended to --log; launches nothing</summary>
    private static int RunPerf(List<string> a, Dictionary<string, string> o) =>
        RunPerf(a, o, new WindowsProcessHost(), PerfStore.Default(), CpuTopology.Detect());

    internal static int RunPerf(List<string> a, Dictionary<string, string> o, IProcessHost host, PerfStore store, CpuTopology topo)
    {
        if (a is not ([] or ["status" or "explain" or "on" or "off" or "watch" or "ab"])) return Fail(PerfUsage);
        var verb = a.Count == 0 ? "status" : a[0];
        if (verb == "explain") { Console.WriteLine(PerfText.Explanation); return 0; }
        var plan = PerfPlan.For(topo);
        var list = HelperList.Load(o.GetValueOrDefault("helpers"));
        if (o.GetValueOrDefault("game") is { Length: > 0 } game && game != "true") list.Games = [game.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? game[..^4] : game];
        // a watcher that was killed left its changes behind: put them back first (status only says so)
        if (verb is "on" or "off" or "watch" && PerfSession.RestoreLeftover(store, host) is { } left)
            Say(store, $"left over from a watcher that was stopped by force: {left.Plain()}");
        return verb switch
        {
            "status" when o.ContainsKey("json") => PerfStatusJson(topo, plan, list, host, store),
            "status" => PerfStatus(topo, plan, list, host, store),
            "on" => PerfOn(plan, list, host, store, o),
            "off" => PerfOff(host, store),
            "watch" => PerfWatch(plan, list, host, store, o),
            _ => PerfAb(topo, plan, list, host, store, o),
        };
    }

    private static void Say(PerfStore store, string line)
    {
        Console.WriteLine(line);
        store.Log(line);
    }

    private static PerfWatcher? LiveWatcher(IProcessHost host, PerfStore store) =>
        store.LoadWatcher() is { } w && w.Pid != host.SelfPid && host.Find(w.Pid, w.Start) != null ? w : null;

    /// <summary>The running game's cores already split by something else (guione1221): asked only while no watcher of
    /// Concord's runs and none left changes behind, so the split found is never our own.</summary>
    private static Arrangement? ArrangedElsewhere(PerfPlan plan, HelperList list, IProcessHost host, PerfStore store)
    {
        if (!plan.Active || LiveWatcher(host, store) != null || store.LoadState() is { } s && (s.Game != null || s.Helpers.Count > 0)) return null;
        var g = host.List().Where(p => list.IsGame(p.Name)).OrderBy(p => p.StartTicks).FirstOrDefault();
        return g == null ? null : PerfSession.Arranged(plan, list, host, g);
    }

    private static bool IsAdmin() =>
        OperatingSystem.IsWindows() &&
        new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

    private static int PerfStatus(CpuTopology t, PerfPlan plan, HelperList list, IProcessHost host, PerfStore store)
    {
        Console.WriteLine($"cpu: {PerfText.CpuName()}, {t.Cpus.Count} logical processors");
        if (!plan.Active) Console.WriteLine($"performance mode: {plan.Why}");
        else
        {
            Console.WriteLine($"fast cores: {t.Describe(t.Fast)} (efficiency class {t.FastClass}); slow cores: {t.Describe(t.Slow)}");
            Console.WriteLine(plan.Mode == "affinity"
                ? $"plan: the game on 0x{plan.FastMask:X} at High priority, helpers on 0x{plan.SlowMask:X} ({plan.Why})"
                : $"plan: {plan.Why}");
        }
        Console.WriteLine($"helper list: {list.Source} ({list.Helpers.Count} programs, {list.Helpers.Count(h => h.System)} only with --elevated); games: {string.Join(", ", list.Games)}");
        var w = LiveWatcher(host, store);
        Console.WriteLine(w != null
            ? $"watcher: on since {w.Since:yyyy-MM-dd HH:mm} (pid {w.Pid}{(w.Elevated ? ", ELEVATED: service-owned helpers are moved too" : "")}{(w.UntilExit ? ", ends with the game" : "")})"
            : "watcher: off");
        var g = host.List().Where(p => list.IsGame(p.Name)).OrderBy(p => p.StartTicks).FirstOrDefault();
        if (g == null) Console.WriteLine("game: not running");
        else
        {
            var cores = host.TryGetPlacement(g.Pid, plan.Mode == "cpusets", out var pl, out var e) ? pl.ToString() : $"unreadable ({e})";
            var pri = host.TryGetPriority(g.Pid, out var pc, out e) ? pc.ToString() : $"unreadable ({e})";
            Console.WriteLine($"game: {g.Name} pid {g.Pid}, cores {cores}, priority {pri}");
            if (ArrangedElsewhere(plan, list, host, store) is { } arr) Console.WriteLine($"performance mode: {arr.Plain()}");
        }
        if (store.LoadState() is { } s && (s.Game != null || s.Helpers.Count > 0))
            Console.WriteLine(w != null
                ? $"changed now: {(s.Game != null ? "the game + " : "")}{s.Helpers.Count} helper process(es)"
                : $"left over from a watcher that was stopped by force: {(s.Game != null ? "the game + " : "")}{s.Helpers.Count} helper process(es) (perf off puts them back)");
        Console.WriteLine($"log: {store.LogFile}; what it does: concord perf explain");
        return 0;
    }

    /// <summary>perf status --json: the same facts as one JSON object (Concord Desktop's Performance mode panel). Reads only.
    /// state: off | on (a live watcher) | leftover (a killed watcher's changes, put back by the next on / off / watch).</summary>
    private static int PerfStatusJson(CpuTopology t, PerfPlan plan, HelperList list, IProcessHost host, PerfStore store)
    {
        var w = LiveWatcher(host, store);
        var g = host.List().Where(p => list.IsGame(p.Name)).OrderBy(p => p.StartTicks).FirstOrDefault();
        string? cores = null, priority = null;
        if (g != null)
        {
            cores = host.TryGetPlacement(g.Pid, plan.Mode == "cpusets", out var pl, out var e) ? pl.ToString() : $"unreadable ({e})";
            priority = host.TryGetPriority(g.Pid, out var pc, out e) ? pc.ToString() : $"unreadable ({e})";
        }
        var s = store.LoadState();
        var changed = s != null && (s.Game != null || s.Helpers.Count > 0);
        var arr = ArrangedElsewhere(plan, list, host, store);
        Console.WriteLine(Json.Serialize(new
        {
            Cpu = PerfText.CpuName(),
            LogicalProcessors = t.Cpus.Count,
            Active = plan.Active,
            plan.Mode,
            plan.Why,
            Fast = plan.Active ? t.Describe(t.Fast) : null,
            Slow = plan.Active ? t.Describe(t.Slow) : null,
            FastClass = plan.Active ? t.FastClass : (byte?)null,
            HelperList = list.Source,
            Helpers = list.Helpers.Count,
            HelpersElevatedOnly = list.Helpers.Count(h => h.System),
            Games = list.Games,
            State = w != null ? "on" : changed ? "leftover" : "off",
            Watcher = w == null ? null : new { w.Pid, Since = w.Since.ToString("s"), w.Elevated, w.UntilExit },
            Game = g == null ? null : new { g.Name, g.Pid, Cores = cores, Priority = priority },
            Changed = changed ? new { Game = s!.Game != null, Helpers = s.Helpers.Count } : null,
            // the cores already split by another tool: Performance mode would change nothing (on starts nothing)
            Arranged = arr == null ? null : new { arr.Helpers, Priority = arr.GamePriority?.ToString(), Text = arr.Plain() },
            Log = store.LogFile,
        }));
        return 0;
    }

    /// <summary>The hidden watcher, started through the shell so it shares no console or pipe with this process (a caller
    /// that reads this output, the window or the MCP server, is not kept waiting by it). --elevated: one UAC prompt.</summary>
    private static int PerfOn(PerfPlan plan, HelperList list, IProcessHost host, PerfStore store, Dictionary<string, string> o)
    {
        if (!plan.Active) { Console.WriteLine($"performance mode: {plan.Why}"); return 0; }
        if (LiveWatcher(host, store) is { } w) { Console.WriteLine($"performance mode is already on (watcher pid {w.Pid}, since {w.Since:HH:mm})"); return 0; }
        if (ArrangedElsewhere(plan, list, host, store) is { } arr) { Console.WriteLine($"performance mode: {arr.Plain()}; nothing was started"); return 0; }
        store.ClearStop();
        var elevated = o.ContainsKey("elevated");
        var args = new List<string> { "perf", "watch", "--background" };
        foreach (var k in new[] { "until-exit", "elevated" }) if (o.ContainsKey(k)) args.Add("--" + k);
        foreach (var k in new[] { "game", "every", "wait", "helpers" }) if (o.GetValueOrDefault(k) is { } v && v != "true") { args.Add("--" + k); args.Add(v); }
        var psi = SelfStart(args);
        psi.WindowStyle = ProcessWindowStyle.Hidden;
        psi.Verb = elevated && !IsAdmin() ? "runas" : "";
        try { Process.Start(psi)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            Console.WriteLine("the administrator prompt was declined: nothing was started (concord perf on without --elevated leaves service-owned helpers alone)");
            return 1;
        }
        for (var i = 0; i < 20; i++)
        {
            if (LiveWatcher(host, store) is { } started)
            {
                Console.WriteLine($"performance mode on: watcher pid {started.Pid}{(started.Elevated ? " (ELEVATED: service-owned helpers on the list are moved too)" : "")}; " +
                                  (started.UntilExit ? "it ends when the game exits" : "it stays on until concord perf off") + $"; log: {store.LogFile}");
                return 0;
            }
            Thread.Sleep(500);
        }
        return Fail($"the watcher did not start in 10 s (see {store.LogFile})");
    }

    /// <summary>This Concord again with these arguments, through the shell (concord.exe, or dotnet concord.dll).</summary>
    private static ProcessStartInfo SelfStart(IEnumerable<string> args)
    {
        var exe = Environment.ProcessPath!;
        var list = args.ToList();
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) list.Insert(0, typeof(Program).Assembly.Location);
        return new ProcessStartInfo(exe, string.Join(" ", list.Select(QuoteArg))) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory };
    }

    private static string QuoteArg(string a) => a.Length > 0 && !a.Any(c => c is ' ' or '\t' or '"') ? a : "\"" + a.Replace("\"", "\\\"") + "\"";

    private static int PerfOff(IProcessHost host, PerfStore store)
    {
        var w = LiveWatcher(host, store);
        if (w == null)
        {
            store.ClearStop();
            store.ClearWatcher();
            Console.WriteLine("performance mode is off");
            return 0;
        }
        // a stop request the watcher reads within a second; it puts back what it changed itself (an elevated watcher can
        // put back service-owned helpers this process may not touch)
        store.RequestStop();
        for (var i = 0; i < 30 && LiveWatcher(host, store) != null; i++) Thread.Sleep(500);
        if (LiveWatcher(host, store) is { } still)
            return Fail($"the watcher (pid {still.Pid}) did not stop in 15 s; the stop request stays ({store.StopFile}) and it stops at its next look");
        store.ClearStop();
        if (PerfSession.RestoreLeftover(store, host) is { } left) Say(store, $"put back after the watcher: {left.Plain()}");
        Console.WriteLine("performance mode off: everything it changed is back as it was (see the log for the counts)");
        return 0;
    }

    private static int PerfWatch(PerfPlan plan, HelperList list, IProcessHost host, PerfStore store, Dictionary<string, string> o)
    {
        if (!plan.Active) { Say(store, $"performance mode: {plan.Why}"); return 0; }
        var elevated = o.ContainsKey("elevated");
        if (elevated && !IsAdmin())
        {
            if (o.ContainsKey("background")) { Say(store, "--elevated without administrator rights (the prompt was not given): service-owned helpers stay as they are"); elevated = false; }
            else
            {
                // this window keeps no rights to change: the elevated copy runs in its own window, asked for once
                var psi = SelfStart(Environment.GetCommandLineArgs().Skip(1));
                psi.Verb = "runas";
                try { Process.Start(psi)?.Dispose(); }
                catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return Fail("the administrator prompt was declined: nothing was started"); }
                Console.WriteLine("ELEVATED: the watcher runs in its own administrator window (service-owned helpers on the list are moved too)");
                return 0;
            }
        }
        if (LiveWatcher(host, store) is { } other) return Fail($"a watcher already runs (pid {other.Pid}); concord perf off stops it");
        var untilExit = o.ContainsKey("until-exit");
        var every = int.TryParse(o.GetValueOrDefault("every"), out var e2) && e2 >= 5 ? e2 : 30;
        var waitMin = int.TryParse(o.GetValueOrDefault("wait"), out var wm) && wm > 0 ? wm : untilExit ? 15 : 0;
        var self = host.Find(host.SelfPid, 0);
        store.ClearStop();
        store.SaveWatcher(new PerfWatcher { Pid = host.SelfPid, Start = self?.StartTicks ?? 0, Since = DateTime.Now, Elevated = elevated, UntilExit = untilExit });
        var session = new PerfSession(plan, list, host, store, elevated, l => Say(store, l), host.SelfPid, self?.StartTicks ?? 0);
        var gate = new object();
        var stop = false;
        void PutBack(string why)
        {
            lock (gate)
                if (session.State.Game != null || session.State.Helpers.Count > 0) Say(store, $"{why}: {session.Restore().Plain()}");
        }
        void Finish(string why)
        {
            lock (gate)
            {
                PutBack(why);
                store.ClearWatcher();
            }
        }
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop = true; };
        Console.CancelKeyPress += onCancel;
        // the window closed, a log-off or a shutdown: put back at once, there is no later
        using var onClose = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => Finish("window closed"));
        using var onTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => Finish("stopped"));
        EventHandler onExit = (_, _) => Finish("Concord exits");
        AppDomain.CurrentDomain.ProcessExit += onExit;
        bool Wait(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                if (stop || store.StopRequested) return false;
                Thread.Sleep(1000);
            }
            return !(stop || store.StopRequested);
        }
        try
        {
            Say(store, $"performance mode on{(elevated ? " (ELEVATED)" : "")}: waiting for {string.Join(" / ", list.Games)}" +
                       (waitMin > 0 ? $" (up to {waitMin} min)" : "") + $"; helpers checked every {every} s");
            var waitedSince = DateTime.Now;
            while (!stop && !store.StopRequested)
            {
                var game = session.FindGame();
                if (game == null)
                {
                    if (waitMin > 0 && DateTime.Now - waitedSince > TimeSpan.FromMinutes(waitMin)) { Say(store, $"no game in {waitMin} min: nothing was changed"); break; }
                    if (!Wait(5)) break;
                    continue;
                }
                // the game came up already split by another tool: leave it and its helpers as they are until it exits
                if (session.State.Game == null && session.State.Helpers.Count == 0 && PerfSession.Arranged(plan, list, host, game) is { } arr)
                {
                    Say(store, $"performance mode: {arr.Plain()}; the game and the helpers are left as they are");
                    while (Wait(every) && host.Find(game.Pid, game.StartTicks) != null) { }
                    if (untilExit && host.Find(game.Pid, game.StartTicks) == null) break;
                    waitedSince = DateTime.Now;
                    continue;
                }
                session.PinGame(game);
                var first = true;
                do
                {
                    var r = session.Sweep(game);
                    if (r.Moved.Count > 0 || r.Refused.Count > 0 || first && r.SkippedSystem.Count > 0)
                        Say(store, $"helpers to the slow cores: {(r.Moved.Count > 0 ? $"{r.Moved.Count} ({string.Join(", ", r.Moved.Distinct(StringComparer.OrdinalIgnoreCase))})" : "none new")}" +
                                   (r.Refused.Count > 0 ? $"; refused: {string.Join(", ", r.Refused.Distinct())}" : "") +
                                   (r.SkippedSystem.Count > 0 ? $"; service-owned, left alone without --elevated: {string.Join(", ", r.SkippedSystem.Distinct(StringComparer.OrdinalIgnoreCase))}" : ""));
                    first = false;
                } while (Wait(every) && host.Find(game.Pid, game.StartTicks) != null);
                if (host.Find(game.Pid, game.StartTicks) == null) PutBack("game exited");
                if (untilExit) break;
                waitedSince = DateTime.Now;
            }
        }
        finally
        {
            Finish(stop ? "Ctrl+C" : store.StopRequested ? "turned off" : "watcher ends");
            store.ClearStop();
            Console.CancelKeyPress -= onCancel;
            AppDomain.CurrentDomain.ProcessExit -= onExit;
        }
        return 0;
    }

    private static int PerfAb(CpuTopology t, PerfPlan plan, HelperList list, IProcessHost host, PerfStore store, Dictionary<string, string> o)
    {
        if (o.GetValueOrDefault("log") is not { Length: > 0 } log || log == "true") return Fail("usage: concord perf ab --log FILE [--arm A|B] [--note TEXT]");
        var arm = o.GetValueOrDefault("arm")?.ToUpperInvariant();
        if (arm is not (null or "A" or "B")) return Fail("--arm is A (performance mode on) or B (off)");
        var r = PerfText.AbRecord(t, plan, list, host, store, arm, o.GetValueOrDefault("note"));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(log))!);
        File.AppendAllText(log, r.ToJsonString() + Environment.NewLine);
        foreach (var l in PerfText.AbLines(r)) Console.WriteLine(l);
        Console.WriteLine($"appended to {log}");
        Console.WriteLine("A/B: arm A = concord perf on, then play the same route / cell; arm B = concord perf off, the same again. " +
                          "Run perf ab during each arm (the game running) and compare the frame numbers you took beside each record.");
        return 0;
    }
}
