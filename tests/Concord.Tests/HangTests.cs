using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>A houseCARL stand-in: this test program started with CONCORD_FAKE_HOUSECARL=mode (the tests point
/// CONCORD_HOUSECARL at it). It answers initialize, then tools/call by mode: ok (writes to_file), hang (never answers,
/// no CPU), busy (never answers, spins), close (exits), hang-first (hangs while the file CONCORD_FAKE_HOUSECARL_MARK is
/// missing, which it then writes, so a second process answers), env (writes its HouseCarl__Mo2InstanceDir into that file,
/// then answers as ok).</summary>
public static class FakeHouseCarl
{
    public const string ModeVar = "CONCORD_FAKE_HOUSECARL";
    public const string MarkVar = "CONCORD_FAKE_HOUSECARL_MARK";

    public static int Run(string mode)
    {
        Console.Error.WriteLine($"fake houseCARL ({mode}) started");
        // "env": the MO2 instance variable this process got, into the mark file (then answers as "ok")
        if (mode == "env")
        {
            File.WriteAllText(Environment.GetEnvironmentVariable(MarkVar)!, Environment.GetEnvironmentVariable("HouseCarl__Mo2InstanceDir") ?? "<unset>");
            mode = "ok";
        }
        string? line;
        while ((line = Console.In.ReadLine()) != null)
        {
            var msg = JsonNode.Parse(line);
            var id = msg?["id"];
            var method = msg?["method"]?.GetValue<string>();
            if (id == null) continue;
            if (method == "initialize") { Answer(id, new JsonObject { ["serverInfo"] = new JsonObject { ["name"] = "fake" } }); continue; }
            var m = mode;
            if (m == "hang-first")
            {
                var mark = Environment.GetEnvironmentVariable(MarkVar)!;
                if (File.Exists(mark)) m = "ok";
                else { File.WriteAllText(mark, "1"); m = "hang"; }
            }
            Console.Error.WriteLine($"fake houseCARL: {method} -> {m}");
            switch (m)
            {
                case "hang": Thread.Sleep(Timeout.Infinite); break;
                case "busy": for (var x = 0L; ; x++) if (x == long.MaxValue) Console.Write(""); // never answers
                case "close": Console.Error.WriteLine("fake houseCARL: Unhandled exception. System.OutOfMemoryException"); return 3;
                default:
                    if (msg?["params"]?["arguments"]?["to_file"]?.GetValue<string>() is { } to) File.WriteAllText(to, "{\"family\":\"errors\"}\n");
                    Answer(id, new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "ok" }) });
                    break;
            }
        }
        return 0;
    }

    private static void Answer(JsonNode id, JsonObject result)
    {
        Console.Out.WriteLine(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result }.ToJsonString());
        Console.Out.Flush();
    }

    /// <summary>Runs body with houseCARL replaced by the fake in mode (stall after stallS seconds), then puts everything back.</summary>
    public static void With(string mode, int stallS, Action<string> body)
    {
        var dir = Directory.CreateTempSubdirectory("concord-fakehc-").FullName;
        var vars = new Dictionary<string, string?>
        {
            ["CONCORD_HOUSECARL"] = Path.Combine(AppContext.BaseDirectory, "Concord.Tests.exe"),
            [ModeVar] = mode, [MarkVar] = Path.Combine(dir, "mark"), ["CONCORD_HC_STALL_S"] = stallS.ToString(),
        };
        var before = vars.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        var expected = HouseCarlClient.Expected;
        HouseCarlClient.Expected = null;
        try
        {
            foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
            body(dir);
        }
        finally
        {
            foreach (var (k, v) in before) Environment.SetEnvironmentVariable(k, v);
            HouseCarlClient.Expected = expected;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}

public static class HangTests
{
    private static (string? Error, List<string> Retries, double Seconds) Call(string mode, int stallS, TimeSpan timeout, CancellationToken cancel = default)
    {
        string? error = null;
        var retries = new List<string>();
        var sw = Stopwatch.StartNew();
        FakeHouseCarl.With(mode, stallS, dir =>
        {
            var was = HouseCarlClient.Retried;
            HouseCarlClient.Retried = retries.Add;
            HouseCarlClient? hc = null;
            try
            {
                var r = new JsonObject { ["to_file"] = Path.Combine(dir, "out.jsonl") };
                HouseCarlClient.CallFresh(ref hc, "housecarl_check", r, timeout, "part 2 of 9 (A.esp, B.esp and 40 more)", cancel);
                Assert.True(File.Exists(Path.Combine(dir, "out.jsonl")), "the answer was written");
            }
            catch (InvalidOperationException e) { error = e.Message; }
            finally
            {
                hc?.Dispose();
                HouseCarlClient.Retried = was;
            }
        });
        return (error, retries, sw.Elapsed.TotalSeconds);
    }

    [Test]
    public static void A_stuck_houseCARL_is_noticed_asked_again_once_then_named()
    {
        var (error, retries, s) = Call("hang", 3, TimeSpan.FromMinutes(5));
        var e = Assert.NotNull(error, "a houseCARL that never answers fails");
        Assert.Contains("failed twice for part 2 of 9 (A.esp, B.esp and 40 more)", e, "the part and its plugins are named");
        Assert.Contains("stopped working", e, "why: no output and no CPU time");
        Assert.Contains("fake houseCARL: tools/call -> hang", e, "houseCARL's last log lines are in the message");
        Assert.Equal(1, retries.Count, "asked once more on a fresh process");
        Assert.True(s < 40, $"noticed within the stall time, not the 5-minute wall ({s:0} s)");
    }

    [Test]
    public static void A_houseCARL_that_dies_fails_fast_with_its_exit_code()
    {
        var (error, retries, s) = Call("close", 3, TimeSpan.FromMinutes(5));
        var e = Assert.NotNull(error, "a houseCARL that exits fails");
        Assert.Contains("closed the connection", e, "said as a closed connection");
        Assert.Contains("OutOfMemoryException", e, "its last stderr line is kept");
        Assert.Equal(1, retries.Count, "asked once more");
        Assert.True(s < 30, $"at once ({s:0} s)");
    }

    [Test]
    public static void A_busy_houseCARL_stops_at_the_part_timeout()
    {
        var (error, _, s) = Call("busy", 300, TimeSpan.FromSeconds(4));
        var e = Assert.NotNull(error, "a call that never ends fails");
        Assert.Contains("did not answer within 4 s", e, "the wall of the part, not 30 minutes");
        Assert.True(s < 40, $"two tries of 4 s ({s:0} s)");
    }

    [Test]
    public static void A_part_that_hangs_once_is_answered_by_a_fresh_process()
    {
        var (error, retries, _) = Call("hang-first", 3, TimeSpan.FromMinutes(5));
        Assert.Null(error, "the second process answered");
        Assert.Equal(1, retries.Count, "one retry");
        Assert.Contains("asking again on a fresh houseCARL process", retries[0], "said in the log");
    }

    [Test]
    public static void A_failed_part_stops_the_other_waiting_calls()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var sw = Stopwatch.StartNew();
        var cancelled = false;
        FakeHouseCarl.With("hang", 300, _ =>
        {
            using var hc = HouseCarlClient.Start();
            try { hc.CallTool("housecarl_check", new JsonObject(), TimeSpan.FromMinutes(5), stop.Token); }
            catch (OperationCanceledException) { cancelled = true; }
        });
        Assert.True(cancelled, "the wait ends when another part failed");
        Assert.True(sw.Elapsed.TotalSeconds < 20, $"at once ({sw.Elapsed.TotalSeconds:0} s)");
    }

    [Test]
    public static void Dialogue_seed_parts_join_into_one_calls_file()
    {
        var dir = Directory.CreateTempSubdirectory("concord-seeds").FullName;
        try
        {
            string Part(string name, int total, string note, params string[] quests)
            {
                var f = Path.Combine(dir, name);
                File.WriteAllLines(f, quests.Select(q => new JsonObject { ["family"] = "dialogue", ["class"] = "silent_line", ["formid"] = q }.ToJsonString())
                    .Prepend(new JsonObject
                    {
                        ["housecarl_artifact"] = 1, ["query"] = new JsonObject { ["findings"] = "dialogue" }, ["row_count"] = quests.Length,
                        ["total"] = total, ["epoch"] = "e1", ["notes"] = new JsonArray("same note", note),
                    }.ToJsonString()));
                return f;
            }
            var file = Path.Combine(dir, "out.jsonl");
            HcCheck.JoinSeeds([Part("a", 2, "n1", "01:Q.esp", "02:Q.esp"), Part("b", 1, "n1", "03:Q.esp"), Part("c", 0, "n2")], file);
            var lines = File.ReadAllLines(file);
            var m = JsonNode.Parse(lines[0])!;
            Assert.Equal(3, m["total"]!.GetValue<int>(), "totals summed");
            Assert.Equal(3, m["row_count"]!.GetValue<int>(), "rows counted");
            Assert.Equal("[\"same note\",\"n1\",\"n2\"]", m["notes"]!.ToJsonString(), "notes once each, in order");
            Assert.Equal("dialogue", m["query"]!["findings"]!.ToString(), "the first part's manifest otherwise");
            Assert.Equal("01:Q.esp|02:Q.esp|03:Q.esp", string.Join("|", lines.Skip(1).Select(l => JsonNode.Parse(l)!["formid"]!.ToString())), "seed order");
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Runs body with CONCORD_HC_PROCS=n and PeakSlots reset, then puts CONCORD_HC_PROCS back.</summary>
    private static void WithProcs(int n, Action body)
    {
        var was = Environment.GetEnvironmentVariable("CONCORD_HC_PROCS");
        Environment.SetEnvironmentVariable("CONCORD_HC_PROCS", n.ToString());
        HcCheck.PeakSlots = 0;
        try { body(); }
        finally { Environment.SetEnvironmentVariable("CONCORD_HC_PROCS", was); }
    }

    [Test]
    public static void The_sweeps_of_one_run_share_one_process_limit()
    {
        WithProcs(3, () =>
        {
            // three sweeps (facegen, dialogue, changed) of three workers each, as the reuse path starts them
            var done = 0;
            var sweeps = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
                Task.WaitAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
                {
                    using (HcCheck.Slot()) Thread.Sleep(60);
                    Interlocked.Increment(ref done);
                })).ToArray()))).ToArray();
            Assert.True(Task.WaitAll(sweeps, TimeSpan.FromSeconds(30)), "every worker got a slot in the end");
            Assert.Equal(9, done, "all nine ran");
            Assert.Equal(3, HcCheck.PeakSlots, "never more than 3 processes at once, not 9");
        });
    }

    [Test]
    public static void CONCORD_HC_PROCS_sets_the_shared_limit()
    {
        WithProcs(1, () =>
        {
            Parallel.For(0, 6, _ => { using (HcCheck.Slot()) Thread.Sleep(20); });
            Assert.Equal(1, HcCheck.PeakSlots, "one at a time");
        });
    }

    [Test]
    public static void A_failed_sweep_stops_waiting_for_a_slot_and_slots_go_back_once()
    {
        WithProcs(1, () =>
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            var held = HcCheck.Slot();
            var cancelled = false;
            var sw = Stopwatch.StartNew();
            try { HcCheck.Slot(stop.Token).Dispose(); }
            catch (OperationCanceledException) { cancelled = true; }
            Assert.True(cancelled, "the wait ends when the sweep is cancelled");
            Assert.True(sw.Elapsed.TotalSeconds < 5, $"at once ({sw.Elapsed.TotalSeconds:0.0} s)");
            held.Dispose();
            held.Dispose(); // a second Dispose gives nothing back
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var again = HcCheck.Slot(wait.Token);
            using var none = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            cancelled = false;
            try { HcCheck.Slot(none.Token).Dispose(); }
            catch (OperationCanceledException) { cancelled = true; }
            Assert.True(cancelled, "the slot went back once: the limit still holds");
        });
    }

    [Test]
    public static void Part_timeouts_follow_the_part_size()
    {
        Assert.Equal(60.0, HcCheck.PartTimeout(1).TotalMinutes, "the whole list");
        Assert.True(Math.Abs(HcCheck.PartTimeout(1.0 / 12).TotalMinutes - 14.17) < 0.01, "one of 12 equal chunks");
        Assert.Equal(10.0, HcCheck.PartTimeout(0).TotalMinutes, "the floor");
    }
}
