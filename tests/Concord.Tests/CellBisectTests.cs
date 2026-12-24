using System.Text.Json.Nodes;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Cell bisect (concord bisect cell, ROADMAP 4.5): the halving state machine driven by stand-in runners (never the
/// game), masters kept on, conflicts, the edge cases, the state file across CLI calls, the DevBench scenario.</summary>
public static class CellBisectTests
{
    private static string Temp(string name) => Directory.CreateTempSubdirectory("concord-cellbisect-" + name + "-").FullName;

    /// <summary>A game stand-in: crashes when the plugins on (pinned + active) satisfy the rule. Checks every round it is
    /// given: masters of active plugins on, pinned never among the candidates switched off.</summary>
    private sealed class FakeRunner(Func<HashSet<string>, int, bool> crashes) : ICellBisectRunner
    {
        public readonly List<CellBisectRound> Rounds = [];
        public readonly List<JsonObject> Scenarios = [];
        public Func<CellBisectRound, CellBisectVerdict?>? Override;

        public CellBisectOutcome Run(CellBisectState state, CellBisectRound round, JsonObject scenario)
        {
            Rounds.Add(round);
            Scenarios.Add(scenario);
            var on = new HashSet<string>(state.Pinned.Concat(round.Active), StringComparer.OrdinalIgnoreCase);
            foreach (var p in round.Active)
                foreach (var m in state.Masters.GetValueOrDefault(p) ?? [])
                    Assert.True(on.Contains(m), $"round {round.Number}: {p} is on but its master {m} is off");
            Assert.Equal(state.Candidates.Count, round.Active.Count + round.Disabled.Count, "every candidate is on or off");
            if (Override?.Invoke(round) is { } forced) return new CellBisectOutcome(forced);
            return new CellBisectOutcome(crashes(on, Rounds.Count) ? CellBisectVerdict.Crash : CellBisectVerdict.Clean,
                crashes(on, Rounds.Count) ? $"crash-{round.Number}.log" : null);
        }
    }

    private static List<string> Plugins(int n) => Enumerable.Range(1, n).Select(i => $"Mod{i:00}.esp").ToList();

    private static CellTarget Whiterun() => new() { Name = "Whiterun", Worldspace = "Tamriel", X = 5, Y = -1, SoakSeconds = 30, TimeoutSeconds = 240 };

    private static int Searching(IEnumerable<CellBisectRound> rounds) => rounds.Count(r => r.Phase is CellBisectPhase.Search or CellBisectPhase.Confirm);

    [Test]
    public static void One_culprit_of_sixteen_is_isolated_in_at_most_five_search_rounds()
    {
        var plugins = Plugins(16);
        foreach (var culprit in plugins)
        {
            var s = CellBisect.Init(Whiterun(), plugins, ["Skyrim.esm", "Update.esm"]);
            var runner = new FakeRunner((on, _) => on.Contains(culprit));
            CellBisect.Drive(s, runner);
            Assert.Equal(CellBisectStatus.Isolated, s.Status, $"{culprit}: status");
            Assert.Equal("single", s.Result!.Kind, $"{culprit}: kind");
            Assert.Equal(culprit, string.Join(",", s.Result.Culprits), $"{culprit}: the culprit");
            Assert.True(Searching(runner.Rounds) <= 5, $"{culprit}: {Searching(runner.Rounds)} search rounds (at most 4 halvings + 1 confirm)");
            Assert.True(runner.Rounds.Count <= 7, $"{culprit}: {runner.Rounds.Count} rounds with the baseline and floor");
            Assert.Equal(15, s.Innocent.Count, $"{culprit}: the other 15 innocent");
            Assert.Contains("Culprit: " + culprit, s.Result.Say, "the verdict in words");
            Assert.True(runner.Rounds.All(r => r.Active.Count + r.Disabled.Count == 16), "every round names all 16");
        }
    }

    [Test]
    public static void Skipping_baseline_and_floor_isolates_in_four_or_five_rounds()
    {
        var plugins = Plugins(16);
        var s = CellBisect.Init(Whiterun(), plugins, [], null, new CellBisectOptions { SkipBaseline = true, SkipFloor = true });
        var runner = new FakeRunner((on, _) => on.Contains("Mod11.esp"));
        CellBisect.Drive(s, runner);
        Assert.Equal("Mod11.esp", string.Join(",", s.Result!.Culprits), "culprit");
        Assert.True(runner.Rounds.Count <= 5, $"{runner.Rounds.Count} rounds");
        // in the first half every time, with no final rerun: exactly log2(16)
        var s2 = CellBisect.Init(Whiterun(), plugins, [], null, new CellBisectOptions { SkipBaseline = true, SkipFloor = true, ConfirmFinal = false });
        var r2 = new FakeRunner((on, _) => on.Contains("Mod01.esp"));
        CellBisect.Drive(s2, r2);
        Assert.Equal(4, r2.Rounds.Count, "four halvings");
        Assert.Equal("Mod01.esp", s2.Result!.Culprits[0], "culprit");
    }

    [Test]
    public static void Masters_of_active_plugins_are_never_switched_off()
    {
        var plugins = Plugins(12);
        var masters = new Dictionary<string, List<string>>
        {
            // a patch late in the order needs two early masters; a chain in the middle
            ["Mod12.esp"] = ["Mod01.esp", "Mod03.esp"],
            ["Mod08.esp"] = ["Mod07.esp"],
            ["Mod07.esp"] = ["Mod06.esp"],
        };
        foreach (var culprit in plugins)
        {
            var s = CellBisect.Init(Whiterun(), plugins, ["Skyrim.esm"], masters);
            var runner = new FakeRunner((on, _) => on.Contains(culprit));
            CellBisect.Drive(s, runner);
            Assert.Equal(CellBisectStatus.Isolated, s.Status, $"{culprit}: status");
            Assert.Equal(culprit, string.Join(",", s.Result!.Culprits), $"{culprit}: culprit (rounds: {CellBisect.Render(s)})");
        }
        // the closure itself: masters of masters, a cycle ends
        var c = CellBisect.Init(Whiterun(), ["A.esp", "B.esp", "C.esp"], [], new Dictionary<string, List<string>> { ["C.esp"] = ["B.esp"], ["B.esp"] = ["A.esp"], ["A.esp"] = ["C.esp"] });
        Assert.Equal(3, CellBisect.Closure(c, ["C.esp"]).Count, "C needs B needs A (needs C)");
    }

    [Test]
    public static void An_uneven_split_says_why_and_a_patch_drags_its_masters_in()
    {
        var plugins = new List<string> { "Big.esm", "P1.esp", "P2.esp", "P3.esp", "P4.esp", "P5.esp" };
        var masters = new Dictionary<string, List<string>> { ["P1.esp"] = ["Big.esm"], ["P2.esp"] = ["Big.esm"], ["P3.esp"] = ["Big.esm"], ["P4.esp"] = ["Big.esm"] };
        var s = CellBisect.Init(Whiterun(), plugins, [], masters, new CellBisectOptions { SkipBaseline = true, SkipFloor = true });
        var split = CellBisect.Split(s, s.Search, []);
        Assert.True(split != null, "a split exists");
        var runner = new FakeRunner((on, _) => on.Contains("P4.esp"));
        CellBisect.Drive(s, runner);
        Assert.Equal("P4.esp", string.Join(",", s.Result!.Culprits), "the patch, not its master");
        Assert.True(runner.Rounds.Any(r => r.ForMasters.Contains("Big.esm")), "Big.esm is on as a master in some round");
        Assert.True(runner.Rounds.Any(r => r.Why.Contains("on as masters")), "the round says why it is on");

        // a master every split pulls in: no 50/50, the fallback says so
        var chain = new List<string> { "A.esp", "B.esp", "C.esp", "D.esp" };
        var cm = new Dictionary<string, List<string>> { ["B.esp"] = ["A.esp"], ["C.esp"] = ["B.esp"], ["D.esp"] = ["C.esp"] };
        var sc = CellBisect.Init(Whiterun(), chain, [], cm, new CellBisectOptions { SkipBaseline = true, SkipFloor = true });
        var sp = CellBisect.Split(sc, sc.Search, []);
        Assert.True(sp != null && sp.Value.Testing.Count == 2 && sp.Value.Testing[0] == "A.esp", "A+B under test (load-order prefix)");
        var rc = new FakeRunner((on, _) => on.Contains("C.esp"));
        CellBisect.Drive(sc, rc);
        Assert.Equal("C.esp", string.Join(",", sc.Result!.Culprits), "the chain's middle");
    }

    [Test]
    public static void Plugins_that_need_each_other_are_one_suspect()
    {
        var plugins = new List<string> { "X.esp", "Y.esp", "Z.esp", "W.esp" };
        // Y and Z need each other; W needs Y
        var m = new Dictionary<string, List<string>> { ["Y.esp"] = ["Z.esp"], ["Z.esp"] = ["Y.esp"], ["W.esp"] = ["Y.esp"] };
        var s = CellBisect.Init(Whiterun(), plugins, [], m);
        CellBisect.Drive(s, new FakeRunner((on, _) => on.Contains("Z.esp")));
        Assert.Equal(CellBisectStatus.Isolated, s.Status, "isolated");
        Assert.Equal("group", s.Result!.Kind, "a group");
        Assert.Equal("Y.esp,Z.esp", string.Join(",", s.Result.Culprits.Order()), "Y and Z together");
        Assert.Contains("cannot be tested apart", s.Result.Say, "says why");
    }

    [Test]
    public static void Two_plugins_that_crash_only_together_are_a_conflict()
    {
        var plugins = Plugins(16);
        // one in each half: neither half crashes alone
        foreach (var (a, b) in new[] { ("Mod03.esp", "Mod13.esp"), ("Mod01.esp", "Mod16.esp"), ("Mod05.esp", "Mod06.esp"), ("Mod09.esp", "Mod15.esp") })
        {
            var s = CellBisect.Init(Whiterun(), plugins, ["Skyrim.esm"]);
            var runner = new FakeRunner((on, _) => on.Contains(a) && on.Contains(b));
            CellBisect.Drive(s, runner);
            Assert.Equal(CellBisectStatus.Isolated, s.Status, $"{a}+{b}: status");
            Assert.Equal("conflict", s.Result!.Kind, $"{a}+{b}: a conflict");
            Assert.Equal($"{a},{b}", string.Join(",", s.Result.Culprits.Order()), $"{a}+{b}: the pair");
            Assert.Contains("not one without the other", s.Result.Say, "the conflict in words");
            Assert.True(runner.Rounds.Count <= 14, $"{a}+{b}: {runner.Rounds.Count} rounds");
        }
        // the first half clean, the second half clean, all on crashes: the first search rounds show it
        var s2 = CellBisect.Init(Whiterun(), plugins, []);
        var r2 = new FakeRunner((on, _) => on.Contains("Mod02.esp") && on.Contains("Mod10.esp"));
        CellBisect.Drive(s2, r2);
        Assert.Equal(CellBisectVerdict.Clean, r2.Rounds[2].Verdict ?? s2.History[2].Verdict, "the first half alone is clean");
        // three-way: all three needed
        var s3 = CellBisect.Init(Whiterun(), plugins, []);
        CellBisect.Drive(s3, new FakeRunner((on, _) => on.Contains("Mod02.esp") && on.Contains("Mod07.esp") && on.Contains("Mod14.esp")));
        Assert.Equal("Mod02.esp,Mod07.esp,Mod14.esp", string.Join(",", s3.Result!.Culprits.Order()), "three together");
    }

    [Test]
    public static void Baseline_clean_is_not_reproduced_and_pinned_only_crash_is_outside()
    {
        var s = CellBisect.Init(Whiterun(), Plugins(8), ["Skyrim.esm"]);
        var runner = new FakeRunner((_, _) => false);
        CellBisect.Drive(s, runner);
        Assert.Equal(CellBisectStatus.Inconclusive, s.Status, "inconclusive");
        Assert.Equal("not-reproduced", s.Result!.Kind, "not reproduced");
        Assert.Equal(1, runner.Rounds.Count, "one round");
        Assert.Contains("did not crash with every candidate on", s.Result.Say, "in words");

        var s2 = CellBisect.Init(Whiterun(), Plugins(8), ["Skyrim.esm", "Broken.esp"]);
        var r2 = new FakeRunner((on, _) => on.Contains("Broken.esp"));
        CellBisect.Drive(s2, r2);
        Assert.Equal("outside-candidates", s2.Result!.Kind, "the cause is pinned");
        Assert.Equal(2, r2.Rounds.Count, "baseline + floor");
        Assert.Equal(0, r2.Rounds[1].Active.Count, "the floor has every candidate off");
        Assert.Contains("outside the candidates", s2.Result.Say, "in words");
    }

    [Test]
    public static void Zero_and_one_candidate()
    {
        var s0 = CellBisect.Init(Whiterun(), [], ["Skyrim.esm"]);
        var r0 = new FakeRunner((_, _) => true);
        CellBisect.Drive(s0, r0);
        Assert.Equal(1, r0.Rounds.Count, "one pinned-only round");
        Assert.Equal("outside-candidates", s0.Result!.Kind, "crashes without candidates");
        var s0b = CellBisect.Init(Whiterun(), [], []);
        CellBisect.Drive(s0b, new FakeRunner((_, _) => false));
        Assert.Equal("not-reproduced", s0b.Result!.Kind, "clean without candidates");

        var s1 = CellBisect.Init(Whiterun(), ["Only.esp"], []);
        var r1 = new FakeRunner((on, _) => on.Contains("Only.esp"));
        CellBisect.Drive(s1, r1);
        Assert.Equal("single", s1.Result!.Kind, "single");
        Assert.Equal("Only.esp", s1.Result.Culprits[0], "it");
        Assert.Equal(3, r1.Rounds.Count, "baseline, floor, confirm");
    }

    [Test]
    public static void A_flaky_crash_is_inconclusive_and_clean_repeats_cure_it()
    {
        var plugins = Plugins(8);
        // crashes in the search, not in the final rerun
        var s = CellBisect.Init(Whiterun(), plugins, []);
        var runner = new FakeRunner((on, _) => on.Contains("Mod06.esp")) { Override = r => r.Phase == CellBisectPhase.Confirm ? CellBisectVerdict.Clean : null };
        CellBisect.Drive(s, runner);
        Assert.Equal(CellBisectStatus.Inconclusive, s.Status, "inconclusive");
        Assert.Equal("flaky", s.Result!.Kind, "flaky");
        Assert.Contains("--clean-repeats", s.Result.Say, "names the cure");

        // a crash that misses the first run of each set: one clean run lies, two catch it
        Func<HashSet<string>, int, bool> Misses()
        {
            var seen = new HashSet<string>();
            return (on, _) => on.Contains("Mod03.esp") && !seen.Add(string.Join("|", on.Order()));
        }
        var lie = CellBisect.Init(Whiterun(), plugins, [], null, new CellBisectOptions { SkipBaseline = true, SkipFloor = true });
        CellBisect.Drive(lie, new FakeRunner(Misses()));
        Assert.False(lie.Result?.Kind == "single" && lie.Result.Culprits[0] == "Mod03.esp", "a single clean run is fooled by this crash");
        var sure = CellBisect.Init(Whiterun(), plugins, [], null, new CellBisectOptions { SkipBaseline = true, SkipFloor = true, CleanRepeats = 2 });
        var rs = new FakeRunner(Misses());
        CellBisect.Drive(sure, rs);
        Assert.Equal("single", sure.Result!.Kind, "isolated with two clean runs per set");
        Assert.Equal("Mod03.esp", sure.Result.Culprits[0], "the real culprit");
        Assert.True(rs.Rounds.Any(r => r.Repeat > 0), "some set ran twice");
    }

    [Test]
    public static void Aborted_rounds_repeat_and_a_timeout_counts_as_a_crash()
    {
        var s = CellBisect.Init(Whiterun(), Plugins(4), []);
        var first = CellBisect.Next(s)!;
        CellBisect.Record(s, new CellBisectOutcome(CellBisectVerdict.Aborted, null, "MO2 had the wrong profile"));
        var again = CellBisect.Next(s)!;
        Assert.Equal(CellBisectPhase.Baseline, again.Phase, "still the baseline");
        Assert.Equal(1, again.Repeat, "a repeat");
        Assert.Equal(string.Join(",", first.Active), string.Join(",", again.Active), "the same set");
        Assert.Equal(2, again.Number, "a new round number");
        CellBisect.Record(s, new CellBisectOutcome(CellBisectVerdict.Timeout));
        Assert.Equal(CellBisectPhase.Floor, s.Phase, "a timeout is a crash: on to the floor");

        var t = CellBisect.Init(Whiterun(), Plugins(4), [], null, new CellBisectOptions { TimeoutIsCrash = false });
        CellBisect.Record(t, new CellBisectOutcome(CellBisectVerdict.Timeout));
        Assert.Equal(CellBisectPhase.Baseline, t.Phase, "with timeouts not crashes, the round runs again");

        // three aborted in a row: Drive stops and leaves it in progress
        var d = CellBisect.Init(Whiterun(), Plugins(4), []);
        CellBisect.Drive(d, new FakeRunner((_, _) => true) { Override = _ => CellBisectVerdict.Aborted });
        Assert.Equal(CellBisectStatus.InProgress, d.Status, "in progress");
        Assert.Equal(3, d.History.Count, "three tries");

        CellBisect.Abort(d, "tester stopped");
        Assert.Equal(CellBisectStatus.Aborted, d.Status, "aborted");
        Assert.Null(CellBisect.Next(d), "no more rounds");
        var threw = false;
        try { CellBisect.Record(d, new CellBisectOutcome(CellBisectVerdict.Clean)); } catch (InvalidOperationException) { threw = true; }
        Assert.True(threw, "recording after the end is refused");
    }

    [Test]
    public static void Init_refuses_bad_lists_and_pins_masters_of_pinned()
    {
        bool Throws(Action a) { try { a(); return false; } catch (ArgumentException) { return true; } }
        Assert.True(Throws(() => CellBisect.Init(Whiterun(), ["A.esp", "a.esp"])), "a duplicate (any case)");
        Assert.True(Throws(() => CellBisect.Init(Whiterun(), ["A.esp"], ["A.esp"])), "candidate and pinned");
        Assert.True(Throws(() => CellBisect.Init(Whiterun(), ["A.esp"], [], null, new CellBisectOptions { CleanRepeats = 0 })), "clean repeats 0");
        var s = CellBisect.Init(Whiterun(), ["Lib.esm", "B.esp", "C.esp"], ["Patch.esp"], new Dictionary<string, List<string>> { ["Patch.esp"] = ["Lib.esm"] });
        Assert.Equal("B.esp,C.esp", string.Join(",", s.Candidates), "Lib.esm left the candidates");
        Assert.True(s.Pinned.Contains("Lib.esm"), "and is pinned");
        Assert.True(s.Notes.Any(n => n.Contains("Lib.esm is a master of a pinned plugin")), "with a note");
        var f = CellBisect.Init(new CellTarget { Interior = "0001605E" }, ["A.esp"]);
        Assert.True(f.Notes.Any(n => n.Contains("--coc")), "a FormID interior asks for --coc");
    }

    [Test]
    public static void Cell_ids_masters_and_lists_parse()
    {
        var a = CellTarget.Parse("Tamriel:5,-1")!;
        Assert.Equal("cow Tamriel 5 -1", a.Command(), "exterior");
        Assert.Equal("Tamriel (5,-1)", a.Describe(), "described");
        var b = CellTarget.Parse("-3, 12")!;
        Assert.Equal("Tamriel", b.Worldspace, "default worldspace");
        Assert.Equal(-3, b.X ?? 0, "x");
        Assert.Equal("cow Tamriel -3 12", b.Command(), "x,y");
        Assert.Equal("cow Solstheim 1 2", CellTarget.Parse("Solstheim 1 2")!.Command(), "space form");
        var c = CellTarget.Parse("WhiterunBanneredMare")!;
        Assert.Equal("coc WhiterunBanneredMare", c.Command(), "interior");
        Assert.Null(CellTarget.Parse("not a cell!"), "rubbish");
        Assert.Equal("player.moveto 1A", new CellTarget { Interior = "X", Coc = "player.moveto 1A" }.Command(), "--coc wins");
        var m = CellBisect.ParseMasters("P.esp=A.esm+B.esm; Q.esp = C.esm");
        Assert.Equal("A.esm,B.esm", string.Join(",", m["p.esp"]), "masters, any case");
        Assert.Equal("C.esm", string.Join(",", m["Q.esp"]), "second");
        Assert.Equal("A.esp|B, C.esp", string.Join("|", CellBisect.ParseList("A.esp;B, C.esp")), "';' wins over ','");
        Assert.Equal("A.esp|B.esp", string.Join("|", CellBisect.ParseList("*A.esp\n# comment\n+B.esp\n")), "a file, MO2 style marks");
    }

    [Test]
    public static void Progress_says_round_plugins_cell_and_rounds_left()
    {
        var s = CellBisect.Init(Whiterun(), Plugins(16), []);
        var p1 = CellBisect.Progress(s);
        Assert.Contains("Round 1/", p1, "round one");
        Assert.Contains("all 16 plugins touching Whiterun (5,-1)", p1, "baseline text");
        CellBisect.Record(s, new CellBisectOutcome(CellBisectVerdict.Crash));
        CellBisect.Record(s, new CellBisectOutcome(CellBisectVerdict.Clean));
        var p3 = CellBisect.Progress(s);
        Assert.Contains("Round 3/7: testing 8 of 16 plugins touching Whiterun (5,-1); estimated 4 rounds left", p3, "the search round");
        CellBisect.Record(s, new CellBisectOutcome(CellBisectVerdict.Crash));
        Assert.Contains("Round 4/7: testing 4 of 16 plugins", CellBisect.Progress(s), "halved");
        var text = CellBisect.Render(s);
        Assert.Contains("eliminated (8)", text, "the other half is out");
        Assert.Contains("round 3 (Search): 8 on -> Crash", text, "history");
    }

    [Test]
    public static void DevBench_scenario_and_verdict_mapping()
    {
        var s = CellBisect.Init(Whiterun(), Plugins(6), ["Skyrim.esm"]);
        var r = CellBisect.Next(s)!;
        var sc = CellBisect.Scenario(s, r);
        var steps = sc["steps"]!.AsArray();
        Assert.True(steps.Any(x => x?["tool"]?.ToString() == "console" && x["args"]?["command"]?.ToString() == "cow Tamriel 5 -1"), "goes to the cell");
        Assert.True(steps.Any(x => x?["wait"]?.GetValue<int>() == 30000), "waits the soak");
        Assert.True(steps.Any(x => x?["waitUntil"]?.ToString() == "playerLoaded"), "waits for the player");
        Assert.True(steps.Any(x => x?["tool"]?.ToString() == "inspect"), "asks the game at the end");
        Assert.Equal(0, DevBench.Placeholders(steps).Count, "nothing left to fill");
        Assert.Equal("console cow Tamriel 5 -1", DevBench.Describe(steps[1]), "DevBench's own step words");
        Assert.Equal(7, sc["plugins"]!["enable"]!.AsArray().Count, "pinned + 6 on in the baseline");
        Assert.Equal(true, sc["ready"]!.GetValue<bool>(), "ready (devbench run reads it)");
        Assert.Equal(240, sc["cell"]!["timeoutSeconds"]!.GetValue<int>(), "the timeout");

        Assert.Equal(CellBisectVerdict.Clean, CellBisect.VerdictFrom(new DevBenchRun { Outcome = "ran" }, true, false), "ran");
        Assert.Equal(CellBisectVerdict.Crash, CellBisect.VerdictFrom(new DevBenchRun { Outcome = "ran" }, true, true), "a new crash log wins");
        Assert.Equal(CellBisectVerdict.Crash, CellBisect.VerdictFrom(new DevBenchRun { Outcome = "timeout" }, false, false), "the game gone");
        Assert.Equal(CellBisectVerdict.Timeout, CellBisect.VerdictFrom(new DevBenchRun { Outcome = "timeout" }, true, false), "a hang");
        Assert.Equal(CellBisectVerdict.Aborted, CellBisect.VerdictFrom(new DevBenchRun { Outcome = "busy" }, true, false), "busy");
        Assert.Equal(CellBisectVerdict.Aborted, CellBisect.VerdictFrom(null, true, false), "no run, game up");
        Assert.Equal(CellBisectVerdict.Crash, CellBisect.VerdictFrom(null, false, false), "no run, game gone");

        var j = CellBisect.ToJson(s);
        Assert.Equal("InProgress", j["status"]!.ToString(), "status as a word");
        Assert.Equal("Baseline", j["pending"]!["phase"]!.ToString(), "the pending round");
        Assert.Contains("Round 1/", j["progress"]!.ToString(), "progress");
        Assert.True(j["rounds_left"]!.GetValue<int>() > 0, "rounds left");
    }

    [Test]
    public static void State_file_round_trips()
    {
        var dir = Temp("rt");
        try
        {
            var file = Path.Combine(dir, "sub", "cell.json");
            var s = CellBisect.Init(Whiterun(), Plugins(8), ["Skyrim.esm"], new Dictionary<string, List<string>> { ["Mod05.esp"] = ["Mod02.esp"] },
                new CellBisectOptions { CleanRepeats = 2 });
            CellBisect.Record(s, new CellBisectOutcome(CellBisectVerdict.Crash, @"C:\logs\crash-1.log", "CTD at the gate"));
            CellBisect.Next(s);
            CellBisect.Save(file, s);
            var back = CellBisect.Load(file)!;
            Assert.Equal(s.Phase, back.Phase, "phase");
            Assert.Equal(s.Status, back.Status, "status");
            Assert.Equal(string.Join(",", s.Candidates), string.Join(",", back.Candidates), "candidates");
            Assert.Equal("Mod02.esp", back.Masters["MOD05.ESP"][0], "masters, any case after a reload");
            Assert.Equal(2, back.Options.CleanRepeats, "options");
            Assert.Equal(@"C:\logs\crash-1.log", back.History[0].CrashLog, "crash log");
            Assert.Equal("CTD at the gate", back.History[0].Note, "note");
            Assert.Equal(CellBisectVerdict.Crash, back.History[0].Verdict, "verdict");
            Assert.Equal(5, back.Target.X ?? 0, "target");
            Assert.True(back.Pending != null && back.Pending.Phase == CellBisectPhase.Floor, "the pending round");
            var text = File.ReadAllText(file);
            Assert.Contains("\"verdict\": \"Crash\"", text, "verdicts as words");
            Assert.Contains("\"status\": \"InProgress\"", text, "status as a word");
            Assert.Null(CellBisect.Load(Path.Combine(dir, "none.json")), "no file, no state");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static (int Code, string Out, string Err) Cli(params string[] args)
    {
        var (o, e) = (Console.Out, Console.Error);
        var (so, se) = (new StringWriter(), new StringWriter());
        Console.SetOut(so);
        Console.SetError(se);
        try { return (Concord.Cli.Program.Dispatch(args), so.ToString(), se.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    [Test]
    public static void Cli_steps_through_a_bisect_across_calls()
    {
        var dir = Temp("cli");
        try
        {
            var state = Path.Combine(dir, "cell.json");
            var plugins = Plugins(8);
            var init = Cli("bisect", "cell", "init", "--cell", "Tamriel:5,-1", "--name", "Whiterun", "--candidates", string.Join(",", plugins),
                "--pinned", "Skyrim.esm,Update.esm", "--masters", "Mod06.esp=Mod05.esp", "--soak", "20", "--state", state);
            Assert.Equal(0, init.Code, "init: " + init.Err);
            Assert.Contains("Round 1/", init.Out, "the first round");
            Assert.Contains("cow Tamriel 5 -1", init.Out, "the console line");
            Assert.True(File.Exists(state), "state written");
            var again = Cli("bisect", "cell", "init", "--cell", "1,1", "--candidates", "A.esp", "--state", state);
            Assert.Equal(1, again.Code, "a bisect in progress is kept");
            Assert.Contains("--force", again.Err, "says how");

            // the tester: Mod06.esp crashes the cell (it needs Mod05.esp)
            var emitted = Path.Combine(dir, "rounds", "next.scenario.json");
            for (var i = 0; i < 12; i++)
            {
                var next = Cli("bisect", "cell", "next", "--emit-devbench", emitted, "--state", state, "--json");
                Assert.Equal(0, next.Code, "next: " + next.Err);
                var j = JsonNode.Parse(next.Out)!;
                if (j["status"]!.ToString() is "Isolated" or "Inconclusive") break;
                var scenario = JsonNode.Parse(File.ReadAllText(emitted))!;
                Assert.Equal(j["pending"]!["number"]!.GetValue<int>(), scenario["round"]!.GetValue<int>(), "the emitted scenario is this round");
                var on = scenario["plugins"]!["enable"]!.AsArray().Select(x => x!.ToString()).ToList();
                Assert.True(!on.Contains("Mod06.esp") || on.Contains("Mod05.esp"), "Mod06 never without its master");
                var verdict = on.Contains("Mod06.esp") ? "crash" : "clean";
                var rec = Cli("bisect", "cell", "record", "--verdict", verdict, "--note", $"try {i}", "--state", state);
                Assert.Equal(0, rec.Code, "record: " + rec.Err);
                Assert.Contains("recorded", rec.Out, "says what it recorded");
            }
            var status = Cli("bisect", "cell", "status", "--state", state, "--json");
            var sj = JsonNode.Parse(status.Out)!;
            Assert.Equal("Isolated", sj["status"]!.ToString(), "isolated across CLI calls");
            Assert.Equal("Mod06.esp", sj["result"]!["culprits"]![0]!.ToString(), "the culprit");
            Assert.Contains("Culprit: Mod06.esp", sj["say"]!.ToString(), "in words");
            var plain = Cli("bisect", "cell", "status", "--state", state);
            Assert.Contains("Culprit: Mod06.esp", plain.Out, "plain status");
            var late = Cli("bisect", "cell", "record", "--verdict", "crash", "--state", state);
            Assert.Equal(1, late.Code, "nothing to record after the end");

            // a new one over a finished one, then abort
            var fresh = Cli("bisect", "cell", "init", "--cell", "WhiterunBanneredMare", "--candidates", "A.esp;B.esp", "--state", state, "--json");
            Assert.Equal(0, fresh.Code, "a finished bisect can be replaced: " + fresh.Err);
            Assert.Equal("InProgress", JsonNode.Parse(fresh.Out)!["status"]!.ToString(), "planned");
            var bad = Cli("bisect", "cell", "record", "--verdict", "maybe", "--state", state);
            Assert.Equal(1, bad.Code, "an unknown verdict");
            var ab = Cli("bisect", "cell", "abort", "--state", state, "--json");
            Assert.Equal("Aborted", JsonNode.Parse(ab.Out)!["status"]!.ToString(), "aborted");
            Assert.Equal(1, Cli("bisect", "cell", "next", "--state", Path.Combine(dir, "missing.json")).Code, "no state file");
            Assert.Equal(1, Cli("bisect", "cell", "frob", "--state", state).Code, "an unknown action");
            Assert.Equal(1, Cli("bisect", "cell", "init", "--cell", "x y z!", "--candidates", "A.esp", "--state", Path.Combine(dir, "n.json")).Code, "a bad cell");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Cli_reads_the_masters_from_the_profile()
    {
        using var s = new Sandbox(new Dictionary<string, string> { ["mods/Town/Town.esp"] = "", ["mods/Patch/Town Patch.esp"] = "" });
        static byte[] Plugin(params string[] masters)
        {
            var subs = masters.SelectMany(m => "MAST"u8.ToArray().Concat(BitConverter.GetBytes((ushort)(m.Length + 1))).Concat(System.Text.Encoding.ASCII.GetBytes(m + "\0"))).ToArray();
            return [.. "TES4"u8, .. BitConverter.GetBytes(subs.Length), .. new byte[16], .. subs];
        }
        File.WriteAllBytes(Path.Combine(s.Root, "mods/Town/Town.esp"), Plugin("Skyrim.esm"));
        File.WriteAllBytes(Path.Combine(s.Root, "mods/Patch/Town Patch.esp"), Plugin("Skyrim.esm", "Town.esp"));
        var (code, text) = s.Run("bisect", "cell", "init", "--cell", "Tamriel:5,-1", "--candidates", "Town.esp;Town Patch.esp");
        Assert.Equal(0, code, "init: " + text);
        var state = File.ReadAllText(Path.Combine(s.Ws, "state", "bisect", "cell.json"));
        Assert.True(state.Contains("\"Town Patch.esp\": [", StringComparison.OrdinalIgnoreCase), "the patch's master is known, so it never runs without it: " + state[..Math.Min(900, state.Length)]);
        s.Run("bisect", "cell", "abort");
        (code, text) = s.Run("bisect", "cell", "init", "--cell", "Tamriel:5,-1", "--candidates", "Town.esp;Twon.esp");
        Assert.Equal(1, code, "a name with a slip");
        Assert.Contains("not in this profile: Twon.esp", text, "names it");
    }

    [Test]
    public static void Cli_skip_switches_do_not_swallow_values()
    {
        var dir = Temp("sw");
        try
        {
            var state = Path.Combine(dir, "cell.json");
            var r = Cli("bisect", "cell", "init", "--skip-baseline", "--cell", "3,4", "--skip-floor", "--no-confirm", "--candidates", "A.esp,B.esp,C.esp,D.esp",
                "--clean-repeats", "1", "--state", state, "--json");
            Assert.Equal(0, r.Code, "init: " + r.Err);
            var j = JsonNode.Parse(r.Out)!;
            Assert.Equal("Search", j["phase"]!.ToString(), "straight to the search");
            Assert.Equal(false, j["options"]!["confirm_final"]!.GetValue<bool>(), "no final rerun");
            var help = Cli("help", "bisect");
            Assert.Contains("bisect cell init", help.Out, "help names it");
        }
        finally { Directory.Delete(dir, true); }
    }
}
