using System.Diagnostics;
using Concord.Core.Perf;

namespace Concord.Tests;

/// <summary>Performance mode (concord perf): CPU split from fake CPU set tables (hybrid, one kind of core, more than 64
/// logical processors, three classes), the helper list, and apply / sweep / restore over a fake process list. The only
/// real affinity change is on a process the test starts itself.</summary>
public static class PerfModeTests
{
    private static CpuTopology Machine(params (int Count, byte Class)[] parts)
    {
        var bytes = new List<byte>();
        uint id = 256;
        var n = 0;
        foreach (var (count, cls) in parts)
            for (var i = 0; i < count; i++, n++)
                bytes.AddRange(CpuTopology.Entry(new LogicalCpu(id++, (ushort)(n / 64), (byte)(n % 64), (byte)(n / 2), cls)));
        return CpuTopology.Parse(bytes.ToArray());
    }

    private sealed class FakeHost : IProcessHost
    {
        public sealed class P
        {
            public required ProcInfo Info;
            public Placement Placement = new(0xFFFFFFFF);
            public ProcessPriorityClass Priority = ProcessPriorityClass.Normal;
            public bool Refuse;
            public bool Exited;
            public int Sets;
        }
        public readonly Dictionary<int, P> Procs = [];
        public int SelfPid { get; set; } = 1;

        public P Add(int pid, string name, int session = 1, long start = 0)
        {
            var p = new P { Info = new ProcInfo(pid, name, start == 0 ? 1000 + pid : start, session) };
            Procs[pid] = p;
            return p;
        }

        public IReadOnlyList<ProcInfo> List() => Procs.Values.Where(p => !p.Exited).Select(p => p.Info).ToList();
        public ProcInfo? Find(int pid, long startTicks) =>
            Procs.TryGetValue(pid, out var p) && !p.Exited && (startTicks == 0 || p.Info.StartTicks == startTicks) ? p.Info : null;

        public bool TryGetPlacement(int pid, bool cpuSets, out Placement placement, out string? error)
        {
            placement = Procs[pid].Placement;
            error = Procs[pid].Refuse ? "access denied" : null;
            return !Procs[pid].Refuse;
        }

        public bool TrySetPlacement(int pid, Placement placement, out string? error)
        {
            error = Procs[pid].Refuse ? "access denied" : null;
            if (Procs[pid].Refuse) return false;
            Procs[pid].Placement = placement;
            Procs[pid].Sets++;
            return true;
        }

        public bool TryGetPriority(int pid, out ProcessPriorityClass priority, out string? error)
        {
            priority = Procs[pid].Priority;
            error = null;
            return !Procs[pid].Refuse;
        }

        public bool TrySetPriority(int pid, ProcessPriorityClass priority, out string? error)
        {
            error = null;
            if (Procs[pid].Refuse) return false;
            Procs[pid].Priority = priority;
            return true;
        }
    }

    private static HelperList List() => new()
    {
        Games = ["SkyrimSE"],
        Helpers =
        [
            new HelperEntry { Name = "steam" }, new HelperEntry { Name = "chrome" }, new HelperEntry { Name = "ModOrganizer" },
            new HelperEntry { Name = "nvcontainer", System = true }, new HelperEntry { Name = "svchost" }, new HelperEntry { Name = "Discord" },
        ],
    };

    private static PerfStore Store() => new(Directory.CreateTempSubdirectory("concord-perf-").FullName);

    [Test]
    public static void Hybrid_split_gives_unsigned_masks_from_the_detection()
    {
        // the 13980HX: logical 0-15 class 1, 16-31 class 0
        var t = Machine((16, 1), (16, 0));
        Assert.True(t.Hybrid, "two classes");
        var plan = PerfPlan.For(t);
        Assert.Equal("affinity", plan.Mode, "one group: affinity masks");
        Assert.Equal(0xFFFFUL, plan.FastMask, "fast mask");
        Assert.Equal(0xFFFF0000UL, plan.SlowMask, "slow mask: positive, not a negative Int32");
        Assert.Equal("0-15", t.Describe(t.Fast), "fast ranges");
        Assert.Equal("16-31", t.Describe(t.Slow), "slow ranges");
        // another layout: the slow cores first (the classes decide, never the position)
        var other = PerfPlan.For(Machine((8, 0), (12, 1)));
        Assert.Equal(0xFFF00UL, other.FastMask, "fast cores after the slow ones");
        Assert.Equal(0xFFUL, other.SlowMask, "slow cores first");
    }

    [Test]
    public static void One_kind_of_core_does_nothing()
    {
        var plan = PerfPlan.For(Machine((24, 0)));
        Assert.False(plan.Active, "no plan");
        Assert.Contains("one kind of core, this does nothing", plan.Why, "plain words");
        var host = new FakeHost();
        var game = host.Add(10, "SkyrimSE");
        var steam = host.Add(11, "steam");
        var s = new PerfSession(plan, List(), host, Store(), false, _ => { });
        Assert.False(s.PinGame(game.Info), "the game is left alone");
        Assert.Equal(0, s.Sweep(game.Info).Moved.Count, "no helper moved");
        Assert.Equal(0, game.Sets + steam.Sets, "nothing set");
        Assert.False(PerfPlan.For(new CpuTopology([])).Active, "no CPU set information: nothing");
    }

    [Test]
    public static void More_than_64_logical_processors_use_cpu_sets()
    {
        // 96 logical processors in two groups: 64 fast (group 0) + 32 slow (group 1)
        var t = Machine((64, 1), (32, 0));
        Assert.True(t.MultiGroup, "two groups");
        Assert.Equal(ulong.MaxValue, CpuTopology.Mask(t.Fast, 0), "a full group of 64 is every bit (1 << 63 included)");
        var plan = PerfPlan.For(t);
        Assert.Equal("cpusets", plan.Mode, "an affinity mask covers one group");
        Assert.Equal(64, plan.FastIds.Length, "fast ids");
        Assert.Equal(32, plan.SlowIds.Length, "slow ids");
        Assert.Equal(256U + 64, plan.SlowIds[0], "the slow ids are the class-0 CPU set ids");
        Assert.Contains("group 1: 0-31", t.Describe(t.Slow), "group-prefixed ranges");
        var host = new FakeHost();
        var game = host.Add(10, "SkyrimSE");
        var steam = host.Add(11, "steam");
        game.Placement = steam.Placement = new Placement(0, []);
        var store = Store();
        var s = new PerfSession(plan, List(), host, store, false, _ => { });
        Assert.True(s.PinGame(game.Info), "pinned");
        Assert.Equal(64, game.Placement.CpuSets!.Length, "the game on the fast sets");
        s.Sweep(game.Info);
        Assert.Equal(32, steam.Placement.CpuSets!.Length, "a helper on the slow sets");
        s.Restore();
        Assert.Equal(0, game.Placement.CpuSets!.Length, "back to no preference");
        Assert.Equal(0, steam.Placement.CpuSets!.Length, "helper back");
        // a big machine with one kind of core is the usual case: nothing
        Assert.False(PerfPlan.For(Machine((128, 0))).Active, "128 same cores: nothing");
    }

    [Test]
    public static void Three_classes_give_the_top_class_to_the_game()
    {
        var t = Machine((8, 2), (8, 1), (4, 0));
        var plan = PerfPlan.For(t);
        Assert.Equal(0xFFUL, plan.FastMask, "only the top class is fast");
        Assert.Equal(0xFFF00UL, plan.SlowMask, "both lower classes are slow");
    }

    [Test]
    public static void Apply_sweep_and_restore_over_a_fake_process_list()
    {
        var plan = PerfPlan.For(Machine((16, 1), (16, 0)));
        var host = new FakeHost { SelfPid = 2 };
        var game = host.Add(10, "SkyrimSE");
        var steam = host.Add(11, "steam");
        var chrome = host.Add(12, "chrome");
        chrome.Placement = new Placement(0x00FF000F);          // a user limited it: it keeps its own limit inside the slow cores
        var notes = host.Add(13, "notepad");                    // not on the list
        var svc = host.Add(14, "svchost", session: 0);         // on this list, but Windows' own: never
        var nv = host.Add(15, "nvcontainer", session: 0);      // service-owned: only elevated
        var mo = host.Add(16, "ModOrganizer");
        mo.Refuse = true;                                       // another account's copy
        var self = host.Add(2, "steam");                        // Concord's own process is never moved, whatever its name
        var store = Store();
        var log = new List<string>();
        var s = new PerfSession(plan, List(), host, store, false, log.Add);

        Assert.True(s.PinGame(game.Info), "pinned");
        Assert.Equal(0xFFFFUL, game.Placement.Mask, "the game on the fast cores");
        Assert.Equal(ProcessPriorityClass.High, game.Priority, "High priority");
        Assert.Equal(0xFFFFFFFFUL, store.LoadState()!.Game!.Mask, "the old mask saved before the change");

        var r = s.Sweep(game.Info);
        Assert.Equal("steam|chrome", string.Join("|", r.Moved), "the listed helpers it may touch");
        Assert.Equal(0xFFFF0000UL, steam.Placement.Mask, "steam on the slow cores");
        Assert.Equal(0x00FF0000UL, chrome.Placement.Mask, "chrome inside its own limit");
        Assert.Equal(0, notes.Sets + svc.Sets + nv.Sets + self.Sets, "unlisted, Windows' own, service-owned and Concord itself untouched");
        Assert.True(r.SkippedSystem.Contains("nvcontainer"), "service-owned named as left alone");
        Assert.True(r.Refused.Any(x => x.StartsWith("ModOrganizer")), "a refusal is named");
        Assert.Equal(2, store.LoadState()!.Helpers.Count, "the state lists what was changed");

        // a new helper is caught by the next sweep; one already handled is not touched again
        var discord = host.Add(17, "Discord");
        var r2 = s.Sweep(game.Info);
        Assert.Equal("Discord", string.Join("|", r2.Moved), "only the new one");
        Assert.Equal(1, steam.Sets, "steam set once");
        Assert.Equal(0, r2.SkippedSystem.Count, "a skipped one is said once");

        // steam exits and its id goes to another program before the restore: that program is not touched
        steam.Exited = true;
        var stranger = host.Add(11, "steam", start: 99999);
        var back = s.Restore();
        Assert.Equal(0xFFFFFFFFUL, game.Placement.Mask, "the game's mask back");
        Assert.Equal(ProcessPriorityClass.Normal, game.Priority, "the game's priority back");
        Assert.Equal(0x00FF000FUL, chrome.Placement.Mask, "chrome's own limit back");
        Assert.Equal(0xFFFFFFFFUL, discord.Placement.Mask, "discord back");
        Assert.Equal(0, stranger.Sets, "a reused process id is never touched");
        Assert.Equal(3, back.Restored, "game + chrome + discord");
        Assert.Equal(1, back.Gone, "steam had exited");
        Assert.Null(store.LoadState(), "no state left");
    }

    [Test]
    public static void Elevated_moves_service_owned_helpers_but_never_windows_own()
    {
        var plan = PerfPlan.For(Machine((16, 1), (16, 0)));
        var host = new FakeHost();
        var game = host.Add(10, "SkyrimSE");
        var nv = host.Add(15, "nvcontainer", session: 0);
        var svc = host.Add(14, "svchost", session: 0);
        var s = new PerfSession(plan, List(), host, Store(), true, _ => { });
        s.PinGame(game.Info);
        s.Sweep(game.Info);
        Assert.Equal(0xFFFF0000UL, nv.Placement.Mask, "elevated: the service-owned helper is moved");
        Assert.Equal(0, svc.Sets, "Windows' own never, even listed and elevated");
        Assert.True(HelperList.Never.Contains("csrss") && HelperList.Never.Contains("dwm"), "the never list");
    }

    [Test]
    public static void A_killed_watcher_is_restored_by_the_next_start()
    {
        var plan = PerfPlan.For(Machine((16, 1), (16, 0)));
        var host = new FakeHost();
        var watcher = host.Add(50, "concord");
        var game = host.Add(10, "SkyrimSE");
        var steam = host.Add(11, "steam");
        var store = Store();
        var s = new PerfSession(plan, List(), host, store, false, _ => { }, watcher.Info.Pid, watcher.Info.StartTicks);
        s.PinGame(game.Info);
        s.Sweep(game.Info);
        // the watcher still runs: another perf command leaves its changes to it
        Assert.Null(PerfSession.RestoreLeftover(store, host), "a live watcher restores its own");
        Assert.Equal(0xFFFF0000UL, steam.Placement.Mask, "still moved");
        // killed: the next start puts back what the state file lists
        watcher.Exited = true;
        var r = PerfSession.RestoreLeftover(store, host);
        Assert.Equal(2, r!.Restored, "game + steam");
        Assert.Equal(0xFFFFFFFFUL, steam.Placement.Mask, "steam back");
        Assert.Equal(ProcessPriorityClass.Normal, game.Priority, "game priority back");
        Assert.Null(store.LoadState(), "the state file is gone");
        Assert.Null(PerfSession.RestoreLeftover(store, host), "nothing left the second time");
    }

    [Test]
    public static void Shipped_helper_list_reads_and_refuses_windows_own()
    {
        var list = HelperList.Load(HelperList.ShippedFile);
        Assert.True(list.Helpers.Count >= 10, "the shipped list");
        Assert.True(list.IsGame("skyrimse"), "SkyrimSE is a game, any case");
        Assert.NotNull(list.Match("STEAM"), "names match in any case");
        Assert.True(list.Match("nvcontainer")!.System, "nvcontainer is service-owned");
        Assert.True(list.Helpers.All(h => !HelperList.Never.Contains(h.Name)), "the shipped list names none of Windows' own");
        var custom = new HelperList { Helpers = [new HelperEntry { Name = "csrss" }] };
        Assert.Null(custom.Match("csrss"), "a list naming Windows' own is refused");
    }

    /// <summary>C30 (review 22 Dec): the shipped list names no general program (node, dotnet, python, pwsh, browsers), which
    /// would move the user's other work to the slow cores; the explanation says what happens to listed programs.</summary>
    [Test]
    public static void Shipped_helper_list_names_no_general_programs()
    {
        var list = HelperList.Load(HelperList.ShippedFile);
        foreach (var name in new[] { "node", "dotnet", "python", "pythonw", "pwsh", "chrome", "msedge", "firefox", "msedgewebview2" })
            Assert.Null(list.Match(name), $"{name} is not on the shipped list");
        Assert.Contains("Every\n    running copy of a listed program is moved, also one you use for other work", PerfText.Explanation, "said plainly");
        Assert.Contains("hidden Concord program", PerfText.Explanation, "the watcher is named");
    }

    [Test]
    public static void Ab_record_says_which_arm_the_machine_is_in()
    {
        var t = Machine((16, 1), (16, 0));
        var plan = PerfPlan.For(t);
        var host = new FakeHost();
        var game = host.Add(10, "SkyrimSE");
        host.Add(11, "chrome");
        var store = Store();
        var b = PerfText.AbRecord(t, plan, List(), host, store, null, "off run");
        Assert.Equal("B", b["arm"]!.ToString(), "nothing pinned: arm B");
        var s = new PerfSession(plan, List(), host, store, false, _ => { });
        s.PinGame(game.Info);
        s.Sweep(game.Info);
        var a = PerfText.AbRecord(t, plan, List(), host, store, "B", null);
        Assert.Equal("A", a["arm_seen"]!.ToString(), "pinned: the machine is in arm A");
        Assert.Contains("but the machine looks like arm A", string.Join("\n", PerfText.AbLines(a)), "a mislabelled arm is said");
        Assert.Contains("0xFFFF", a["game"]!["cores"]!.ToString(), "the game's cores");
        Assert.Contains("0xFFFF0000", a["helpers"]!["chrome"]!.ToString(), "the helper's cores");
    }

    [Test]
    public static void Cli_status_and_one_kind_of_core()
    {
        var host = new FakeHost();
        host.Add(10, "SkyrimSE");
        var store = Store();
        var (code, text) = Capture(() => Concord.Cli.Program.RunPerf(["status"], new(), host, store, Machine((16, 1), (16, 0))));
        Assert.Equal(0, code, "status runs");
        Assert.Contains("fast cores: 0-15", text, "the split");
        Assert.Contains("helpers on 0xFFFF0000", text, "the plan");
        Assert.Contains("game: SkyrimSE pid 10", text, "the game");
        (code, text) = Capture(() => Concord.Cli.Program.RunPerf(["watch"], new(), host, store, Machine((8, 0))));
        Assert.Equal(0, code, "nothing to do is no error");
        Assert.Contains("one kind of core, this does nothing", text, "said plainly");
        Assert.Equal(0, host.Procs[10].Sets, "the game untouched");
        (code, text) = Capture(() => Concord.Cli.Program.RunPerf(["explain"], new(), host, store, Machine((8, 0))));
        Assert.Contains("not a guaranteed gain", text, "the explanation says it");
        Assert.Contains("How to undo it", text, "and how to undo it");
        Assert.True(Concord.Cli.Program.RunPerf(["ab"], new(), host, store, Machine((8, 0))) != 0, "ab needs --log");
    }

    /// <summary>perf status --json (Concord Desktop's Performance mode page): one object, the same facts as the lines.</summary>
    [Test]
    public static void Cli_status_json_for_the_window()
    {
        var host = new FakeHost();
        host.Add(10, "SkyrimSE");
        var store = Store();
        var (code, text) = Capture(() => Concord.Cli.Program.RunPerf(["status"], new() { ["json"] = "true" }, host, store, Machine((16, 1), (16, 0))));
        Assert.Equal(0, code, "status --json runs");
        var j = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        Assert.Equal("affinity", j["mode"]!.ToString(), "mode");
        Assert.Equal("0-15", j["fast"]!.ToString(), "fast cores");
        Assert.Equal("16-31", j["slow"]!.ToString(), "slow cores");
        Assert.Equal("off", j["state"]!.ToString(), "no watcher: off");
        Assert.Equal("SkyrimSE", j["game"]!["name"]!.ToString(), "the game");
        Assert.Equal(32, (int)j["logical_processors"]!, "processors");
        (code, text) = Capture(() => Concord.Cli.Program.RunPerf(["status"], new() { ["json"] = "true" }, host, store, Machine((8, 0))));
        j = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        Assert.False((bool)j["active"]!, "one kind of core: not active");
        Assert.Contains("one kind of core", j["why"]!.ToString(), "and why");
        Assert.Equal(0, host.Procs[10].Sets, "status changes nothing");
    }

    /// <summary>docs\performance-mode.md carries the explanation word for word (the page and the window say the same).</summary>
    [Test]
    public static void The_page_carries_the_same_explanation()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "docs", "performance-mode.md"))) d = d.Parent;
        var page = File.ReadAllText(Path.Combine(Assert.NotNull(d, "the repository").FullName, "docs", "performance-mode.md")).Replace("\r\n", "\n");
        var from = page.IndexOf("<!-- explanation -->\n```\n", StringComparison.Ordinal);
        var to = page.IndexOf("\n```\n<!-- /explanation -->", StringComparison.Ordinal);
        Assert.True(from >= 0 && to > from, "the markers");
        var block = page[(from + "<!-- explanation -->\n```\n".Length)..to];
        Assert.Equal(PerfText.Explanation["Performance mode\n\n".Length..], block, "the page's text");
    }

    /// <summary>The AI side (lane perfai1221): perf is in concord_ship (its own group put tools/list over its 33,000
    /// characters), status / explain read, on / next game / off ask the user first (the same Approval as every write
    /// outside the workspace), and the command lines it makes are the CLI's. The old per-command name concord_perf answers too.</summary>
    [Test]
    public static void Mcp_lists_perf_with_reads_and_asked_writes()
    {
        var ship = Concord.Cli.McpServer.Grouped["concord_ship"].Listed.Schema["properties"]!;
        var values = ship["action"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
        foreach (var v in new[] { "status", "explain", "on", "next game", "off", "ab" }) Assert.True(values.Contains("perf " + v), $"action perf {v}");
        Assert.True(ship["confirm"] != null, "the group takes confirm=");
        var hints = Concord.Cli.McpAnnotations.For("concord_perf");
        Assert.False(hints["readOnlyHint"]!.GetValue<bool>(), "it changes running programs: not read-only");
        Assert.True(hints["destructiveHint"]!.GetValue<bool>(), "a change outside the workspace");
        Assert.False(hints["openWorldHint"]!.GetValue<bool>(), "no internet");
        (string Cmd, string? Outside) P(string action, System.Text.Json.Nodes.JsonObject? more = null)
        {
            var a = new System.Text.Json.Nodes.JsonObject { ["action"] = "perf " + action };
            foreach (var (k, v) in more ?? []) a[k] = v?.DeepClone();
            var (call, problem) = Concord.Cli.McpServer.Prepare("concord_ship", a);
            Assert.Null(problem, "prepared");
            return (string.Join(" ", call!.Cmd!), call.Outside);
        }
        Assert.Equal(("perf status", (string?)null), P("status"), "status reads");
        Assert.Equal(("perf explain", (string?)null), P("explain"), "explain reads");
        var next = P("next game");
        Assert.Equal("perf on --until-exit", next.Cmd, "next game = on --until-exit");
        Assert.Contains("for the next game only", next.Outside ?? "", "and asks first");
        var on = P("on", new() { ["game"] = "SkyrimVR" });
        Assert.Equal("perf on --game SkyrimVR", on.Cmd, "on with another game");
        Assert.Contains("until Performance mode is turned off", on.Outside ?? "", "on asks first");
        Assert.Contains("OFF", P("off").Outside ?? "", "off asks first");
        var ab = P("ab", new() { ["arm"] = "A", ["note"] = "Whiterun" });
        Assert.True(ab.Cmd.StartsWith("perf ab --log ") && ab.Cmd.Contains("ab.jsonl") && ab.Cmd.EndsWith("--arm A --note Whiterun"), $"ab has a default log ({ab.Cmd})");
        Assert.Null(ab.Outside, "ab writes only its log");
        var (_, bad) = Concord.Cli.McpServer.Prepare("concord_ship", new() { ["action"] = "perf on", ["workspace"] = "x" });
        Assert.Contains("not an argument of action=perf on", bad ?? "", "perf takes no workspace");
        var (old, _) = Concord.Cli.McpServer.Prepare("concord_perf", new() { ["action"] = "next game" });
        Assert.Equal("perf on --until-exit", string.Join(" ", old!.Cmd!), "the per-command name works too");
        Assert.NotNull(old.Outside, "and asks too");
    }

    /// <summary>The command lines concord_ship action="perf ..." makes run the same RunPerf the CLI runs (fake host, nothing real moves).</summary>
    [Test]
    public static void Mcp_on_and_off_drive_the_cli_code()
    {
        static string[] Cmd(string action)
        {
            var (call, _) = Concord.Cli.McpServer.Prepare("concord_ship", new() { ["action"] = "perf " + action });
            return call!.Cmd!;
        }
        static int Run(string[] cmd, IProcessHost host, PerfStore store, CpuTopology t) =>
            Concord.Cli.Program.RunPerf(Concord.Cli.Program.Positional(cmd[1..]), Concord.Cli.Program.ParseOptions(cmd[1..]), host, store, t);
        var host = new FakeHost();
        host.Add(10, "SkyrimSE");
        var store = Store();
        // one kind of core: next game says so and starts nothing
        var (code, text) = Capture(() => Run(Cmd("next game"), host, store, Machine((8, 0))));
        Assert.Equal(0, code, "no error");
        Assert.Contains("one kind of core", text, "said plainly");
        Assert.Null(store.LoadWatcher(), "no watcher started");
        Assert.Equal(0, host.Procs[10].Sets, "the game untouched");
        // a watcher already runs: next game says so (no second one)
        var watcher = host.Add(50, "concord");
        store.SaveWatcher(new PerfWatcher { Pid = 50, Start = watcher.Info.StartTicks, Since = DateTime.Now, UntilExit = true });
        (code, text) = Capture(() => Run(Cmd("next game"), host, store, Machine((16, 1), (16, 0))));
        Assert.Equal(0, code, "already on is no error");
        Assert.Contains("already on (watcher pid 50", text, "the live watcher");
        (code, text) = Capture(() => Run(Cmd("status"), host, store, Machine((16, 1), (16, 0))));
        Assert.Contains("ends with the game", text, "status shows the next-game watcher");
        // off: the stop request reaches the watcher, which ends
        var stopper = new Thread(() =>
        {
            for (var i = 0; i < 1200 && !store.StopRequested; i++) Thread.Sleep(50);
            watcher.Exited = true;
        });
        stopper.Start();
        (code, text) = Capture(() => Run(Cmd("off"), host, store, Machine((16, 1), (16, 0))));
        stopper.Join();
        Assert.Equal(0, code, "off");
        Assert.Contains("performance mode off", text, "said");
        Assert.False(store.StopRequested, "the stop request is cleared");
    }

    /// <summary>The skills tell the AI it can play in Performance mode: turn it on, then launch the game the usual way.</summary>
    [Test]
    public static void Skills_say_how_to_launch_in_performance_mode()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "docs", "performance-mode.md"))) d = d.Parent;
        foreach (var skill in new[] { "concord", "concord-test" }
            .Where(s => s == "concord" || File.Exists(Path.Combine(d!.FullName, "plugin", "skills", s, "SKILL.md"))))
        {
            var text = File.ReadAllText(Path.Combine(d!.FullName, "plugin", "skills", skill, "SKILL.md"));
            Assert.Contains("concord_ship action=\"perf next game\"", text, $"{skill}: the tool and the next-game action");
            Assert.Contains("launch the game the usual way", text, $"{skill}: Concord launches nothing");
            Assert.Contains("one kind of core", text, $"{skill}: what happens on a CPU without the split");
        }
    }

    private static (int, string) Capture(Func<int> run)
    {
        var before = Console.Out;
        var w = new StringWriter();
        Console.SetOut(w);
        try { return (run(), w.ToString()); }
        finally { Console.SetOut(before); }
    }

    /// <summary>The one real change: the affinity of a process this test starts itself, set, read back and restored.</summary>
    [Test]
    public static void Real_affinity_on_a_test_process_of_our_own()
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessorCount < 2) return;
        var psi = new ProcessStartInfo("ping", "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        try
        {
            var host = new WindowsProcessHost();
            Assert.True(host.TryGetPlacement(p.Id, false, out var before, out var e), $"read ({e})");
            Assert.True(host.TrySetPlacement(p.Id, new Placement(0x1), out e), $"set ({e})");
            Assert.True(host.TryGetPlacement(p.Id, false, out var now, out _) && now.Mask == 0x1, "read back");
            Assert.True(host.TrySetPlacement(p.Id, before, out e), $"restore ({e})");
            Assert.True(host.TryGetPlacement(p.Id, false, out now, out _) && now.Mask == before.Mask, "restored");
            Assert.NotNull(host.Find(p.Id, 0), "found by id");
            var start = host.Find(p.Id, 0)!.StartTicks;
            Assert.Null(host.Find(p.Id, start + 1), "another start time is another process");
        }
        finally
        {
            try { p.Kill(); } catch (InvalidOperationException) { }
        }
    }

    private static int Perf(string line, IProcessHost host, PerfStore store, CpuTopology t)
    {
        var cmd = line.Split(' ');
        return Concord.Cli.Program.RunPerf(Concord.Cli.Program.Positional(cmd), Concord.Cli.Program.ParseOptions(cmd), host, store, t);
    }

    /// <summary>guione1221 (the user 21 Dec): the game already only on the fast cores and the helpers already on the slow
    /// ones, set by another tool such as Process Lasso: status, the window's JSON and the AI say Performance mode would
    /// change nothing, and on starts nothing. Our own watcher's split, a helper elsewhere or the game elsewhere is not that.</summary>
    [Test]
    public static void Already_arranged_by_another_tool_changes_nothing()
    {
        var t = Machine((16, 1), (16, 0));
        var host = new FakeHost();
        var game = host.Add(10, "SkyrimSE");
        game.Placement = new Placement(0xFFFF);
        game.Priority = ProcessPriorityClass.High;
        host.Add(20, "steam").Placement = new Placement(0xFFFF0000);
        host.Add(21, "ModOrganizer").Placement = new Placement(0x00FF0000);
        host.Add(22, "nvcontainer", session: 0); // service-owned: perf leaves it anyway
        host.Add(23, "notepad");                 // not on the list
        var store = Store();
        var plan = PerfPlan.For(t);
        var arr = PerfSession.Arranged(plan, List(), host, host.List().First(p => p.Pid == 10));
        Assert.NotNull(arr, "the split is there");
        Assert.Equal(2, arr!.Helpers, "two helpers on the slow cores, the service and the stranger not counted");
        var (code, text) = Capture(() => Perf("status", host, store, t));
        Assert.Equal(0, code, "status");
        Assert.Contains("already arranged by something else", text, "status says it");
        Assert.Contains("would change nothing", text, "and what that means");
        Assert.False(text.Contains("priority, High"), "High already: no priority clause");
        (code, text) = Capture(() => Perf("status --json", host, store, t));
        var j = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        Assert.Equal(2, (int)j["arranged"]!["helpers"]!, "the window's JSON: arranged");
        Assert.Contains("would change nothing", (string)j["arranged"]!["text"]!, "with the line");
        (code, text) = Capture(() => Perf("on --until-exit", host, store, t));
        Assert.Equal(0, code, "on is no error");
        Assert.Contains("nothing was started", text, "on says it starts nothing");
        Assert.Null(store.LoadWatcher(), "no watcher");
        Assert.True(host.Procs.Values.All(p => p.Sets == 0), "nothing changed");
        // the game at Normal priority: said, still nothing to start
        game.Priority = ProcessPriorityClass.Normal;
        (_, text) = Capture(() => Perf("status", host, store, t));
        Assert.Contains("only the game's priority, Normal, would go to High", text, "the priority named");
        // a helper on every core: Performance mode would move it, so not arranged
        host.Add(24, "Discord");
        (_, text) = Capture(() => Perf("status", host, store, t));
        Assert.False(text.Contains("already arranged"), "a helper on the fast cores too");
        host.Procs[24].Exited = true;
        // the game on every core: not arranged
        game.Placement = new Placement(0xFFFFFFFF);
        (_, text) = Capture(() => Perf("status", host, store, t));
        Assert.False(text.Contains("already arranged"), "the game on the slow cores too");
        game.Placement = new Placement(0xFFFF);
        // our own watcher's split is ours, not something else's
        var w = host.Add(50, "concord");
        store.SaveWatcher(new PerfWatcher { Pid = 50, Start = w.Info.StartTicks, Since = DateTime.Now });
        (_, text) = Capture(() => Perf("status", host, store, t));
        Assert.False(text.Contains("already arranged"), "a live watcher of Concord's");
        store.ClearWatcher();
        // one kind of core stays its own line
        (_, text) = Capture(() => Perf("status", host, store, Machine((8, 0))));
        Assert.Contains("one kind of core", text, "the other nothing-to-do case");
        Assert.False(text.Contains("already arranged"), "not both");
    }

    /// <summary>The watcher finds the game already arranged when it starts: it leaves the game and the helpers alone and,
    /// for the next game only, ends when the game exits.</summary>
    [Test]
    public static void Watcher_leaves_a_game_another_tool_arranged()
    {
        var t = Machine((16, 1), (16, 0));
        var host = new FakeHost();
        var game = host.Add(10, "SkyrimSE");
        game.Placement = new Placement(0xFFFF);
        host.Add(20, "steam").Placement = new Placement(0xFFFF0000);
        var store = Store();
        var exit = new Thread(() => { Thread.Sleep(1500); game.Exited = true; });
        exit.Start();
        var (code, _) = Capture(() => Perf("watch --until-exit --every 5", host, store, t));
        exit.Join();
        Assert.Equal(0, code, "the watcher ends with the game");
        Assert.True(host.Procs.Values.All(p => p.Sets == 0), "nothing changed");
        Assert.Contains("already arranged by something else", File.ReadAllText(store.LogFile), "the log says why");
        Assert.Null(store.LoadWatcher(), "the watcher record is gone");
    }
}
