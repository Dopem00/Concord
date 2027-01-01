using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>A houseCARL stand-in: this test program started with CONCORD_FAKE_HOUSECARL=mode (the tests point
/// CONCORD_HOUSECARL at it). It answers initialize, then tools/call by mode: ok (writes to_file), hang (never answers,
/// no CPU; its process id goes into the mark file), chatty (as hang, but a line that is no answer 20 times a second, for a minute),
/// held (refuses: MO2 has its profile file open), busy (never answers, spins), close (exits), hang-first (hangs while the file
/// CONCORD_FAKE_HOUSECARL_MARK is missing, which it then writes, so a second process answers), env (writes its
/// HouseCarl__Mo2InstanceDir into that file, then answers as ok).</summary>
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
        // "no-dotnet": how houseCARL's exe ends on a PC without .NET (its own code never runs)
        if (mode == "no-dotnet")
        {
            File.AppendAllText(Environment.GetEnvironmentVariable(MarkVar)!, "started ");
            Console.Error.WriteLine("You must install .NET to run this application.");
            return unchecked((int)0x80008083);
        }
        // "bound": answers which MO2 instance it reads, as houseCARL 2.2.3 does: its settings folder first, then the variable
        var reads = Environment.GetEnvironmentVariable("HOUSECARL_DATA_DIR") is { Length: > 0 } data && File.Exists(Path.Combine(data, "houseCARL.user.json"))
            ? JsonNode.Parse(File.ReadAllText(Path.Combine(data, "houseCARL.user.json")))!["Mo2InstanceDir"]!.GetValue<string>()
            : Environment.GetEnvironmentVariable("HouseCarl__Mo2InstanceDir");
        string? line;
        while ((line = Console.In.ReadLine()) != null)
        {
            var msg = JsonNode.Parse(line);
            var id = msg?["id"];
            var method = msg?["method"]?.GetValue<string>();
            if (id == null) continue;
            if (method == "initialize" && mode == "deaf")
            {
                File.WriteAllText(Environment.GetEnvironmentVariable(MarkVar)!, Environment.ProcessId.ToString());
                Thread.Sleep(Timeout.Infinite);
            }
            if (method == "initialize") { Answer(id, new JsonObject { ["serverInfo"] = new JsonObject { ["name"] = "fake" } }); continue; }
            var m = mode;
            if (m == "hang-first")
            {
                var mark = Environment.GetEnvironmentVariable(MarkVar)!;
                if (File.Exists(mark)) m = "ok";
                else { File.WriteAllText(mark, "1"); m = "hang"; }
            }
            Console.Error.WriteLine($"fake houseCARL: {method} -> {m}");
            if (mode is "hang" or "chatty" or "held" && Environment.GetEnvironmentVariable(MarkVar) is { } asked) File.AppendAllText(asked, $"{Environment.ProcessId} ");
            switch (m)
            {
                case "held":
                    Answer(id, new JsonObject { ["isError"] = true, ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "error: the MO2 profile file 'plugins.txt' is held open by another process right now. Nothing was changed." }) });
                    break;
                case "chatty":
                    for (var i = 0; i < 1200; i++) { Console.Out.WriteLine("""{"jsonrpc":"2.0","method":"notifications/message"}"""); Console.Out.Flush(); Thread.Sleep(50); }
                    return 3;
                case "list":
                    if (!List(id, msg!["params"]!["name"]!.GetValue<string>(), msg["params"]!["arguments"]!.AsObject())) return 3;
                    break;
                case "hang": Thread.Sleep(Timeout.Infinite); break;
                case "busy": for (var x = 0L; ; x++) if (x == long.MaxValue) Console.Write(""); // never answers
                case "bound":
                    Answer(id, new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = $"load order status - profile 'Test'\ninstance: {reads}" }) });
                    break;
                case "no-profile":
                    Answer(id, new JsonObject { ["isError"] = true, ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "InvalidOperationException: capture this in a bug report" }) });
                    break;
                case "close": Console.Error.WriteLine("fake houseCARL: Unhandled exception. System.OutOfMemoryException"); return 3;
                default:
                    if (msg?["params"]?["arguments"]?["to_file"]?.GetValue<string>() is { } to) File.WriteAllText(to, "{\"family\":\"errors\"}\n");
                    Answer(id, new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "ok" }) });
                    break;
            }
        }
        return 0;
    }

    /// <summary>"list": plugins by what is in their name. "Unread": left out of the session, so a question that names it is
    /// refused whole, one name at a time (houseCARL 2.2.3, 25 Dec); "Odd": refused over it without a name; "Kill": the process
    /// ends (also over the whole order); "Cut": the answer file ends in the middle of a row; "Half": the last of
    /// several families refuses. Every other one has one row.
    /// False: the process ends.</summary>
    private static bool List(JsonNode id, string tool, JsonObject args)
    {
        var records = tool == "housecarl_records";
        var head = records ? HouseCarlRefusalTests.Heading + "\n  error: " : "error: ";
        List<string> Names(JsonNode? list) => (list as JsonArray)?.Select(n => n!.GetValue<string>())
            .SelectMany(n => n.StartsWith('@') ? File.ReadAllLines(n[1..]) : [n]).Where(n => n.Length > 0).ToList() ?? [];
        var whole = args["plugins"] == null;
        var named = Names(args["plugins"] is JsonObject o ? o["names"] : args["plugins"]);
        var ids = Names(args["formids"] ?? args["seeds"]);
        void Refuse(string why) => Answer(id, new JsonObject { ["isError"] = true, ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = head + why }) });
        if (Environment.GetEnvironmentVariable(KillAllVar) == "1") return false;
        if (named.Find(n => n.Contains("Unread")) is { } bad)
        {
            // several families: each refuses in its own section, and the call is no error (houseCARL 2.2.3)
            if (args["findings"] is JsonArray { Count: > 1 } families)
            {
                var said = "check — derived-findings sweep\nfindings= answered for NO family: every family this call selected refused. It did NOT answer for: x\n" +
                           string.Concat(families.Select(f => $"\n[{f}] a heading\nplugin '{bad}' was excluded from this session because it could not be parsed (Mutagen could not read it through) — Mutagen read 4 record(s) before it stopped: Unexpected data\n"));
                Answer(id, new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = said }) });
                return true;
            }
            Refuse($"plugin '{bad}' was excluded from this session: Mutagen could not read it through — Mutagen read 4 record(s) before it stopped: {(bad.Contains("Busy") ? "it is being used by another process" : "Unexpected data")}");
            return true;
        }
        var touched = ids.Count > 0 ? ids : named;
        if (whole && Environment.GetEnvironmentVariable(KillWholeVar) == "1" || touched.Any(n => n.Contains("Kill"))) return false;
        if (touched.Any(n => n.Contains("Odd"))) { Refuse("Object reference not set to an instance of an object."); return true; }
        var rows = new List<string>();
        foreach (var n in touched)
            rows.Add(records
                ? new JsonObject { ["formid"] = $"000800:{n}", ["type"] = "Quest", ["editorid"] = "Q" + n, ["winner"] = n, ["fields"] = new JsonArray(new JsonObject { ["path"] = "VirtualMachineAdapter.Scripts[0].Name", ["value"] = "S" + n }) }.ToJsonString()
                : new JsonObject { ["family"] = args["findings"]![0]!.GetValue<string>(), ["class"] = "dangling", ["plugin"] = n[(n.IndexOf(':') + 1)..], ["formid"] = n.Contains(':') ? n : $"000800:{n}", ["target"] = $"000900:Gone{n.Length}.esp" }.ToJsonString());
        if (args["to_file"]?.GetValue<string>() is { } to)
        {
            var text = string.Join("\n", rows.Prepend(new JsonObject { ["housecarl_artifact"] = 1, ["tool"] = tool, ["epoch"] = "e1", ["total"] = rows.Count, ["row_count"] = rows.Count }.ToJsonString())) + "\n";
            File.WriteAllText(to, touched.Any(n => n.Contains("Cut")) ? text[..^20] : text);
        }
        // "Half": the last family refuses, the others answer, and the call is no error
        var half = !records && args["findings"] is JsonArray { Count: > 1 } several && touched.Any(n => n.Contains("Half")) ? several[^1]!.ToString() : null;
        Answer(id, new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = half == null ? "{\"groups\":[{\"key\":\"QUST\",\"count\":1}]}"
            : $"check — derived-findings sweep\nfindings= selected, and this response answers for: errors. It did NOT answer for: {half} — that family's own section states why, and its findings are absent rather than clean.\n\n[errors] a heading\n1 finding\n\n[{half}] a heading\n{(touched.Find(n => n.Contains("Lone")) is { } lone ? $"plugin '{lone}' was excluded from this session: Unexpected data" : "no such folder")}\n" }) });
        return true;
    }

    /// <summary>"list": the process ends over a question about the whole order.</summary>
    public const string KillAllVar = "CONCORD_FAKE_HOUSECARL_KILL_ALL";
    public const string KillWholeVar = "CONCORD_FAKE_HOUSECARL_KILL_WHOLE";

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
    /// <summary>Looks: how often the last try looked at the process before its limit (HouseCarlFailedException.Looks).</summary>
    private static (string? Error, List<string> Retries, double Seconds, int Looks) Call(string mode, int stallS, TimeSpan timeout, CancellationToken cancel = default)
    {
        string? error = null;
        var looks = 0;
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
            catch (InvalidOperationException e) { error = e.Message; looks = (e.InnerException as HouseCarlFailedException)?.Looks ?? 0; }
            finally
            {
                hc?.Dispose();
                HouseCarlClient.Retried = was;
            }
        });
        return (error, retries, sw.Elapsed.TotalSeconds, looks);
    }

    [Test]
    public static void A_stuck_houseCARL_is_noticed_asked_again_once_then_named()
    {
        // on a very busy PC houseCARL needs more than 3 s for its first word: the silence that counts as stuck is as long as a
        // whole call that is answered takes here and now, 3 s at least
        var (answered, _, s, _) = Call("ok", 300, TimeSpan.FromMinutes(5));
        Assert.Null(answered, "a call that is answered");
        var stall = Math.Max(3, (int)Math.Ceiling(s));
        var (error, retries, _, looks) = Call("hang", stall, TimeSpan.FromMinutes(5));
        var e = Assert.NotNull(error, "a houseCARL that never answers fails");
        Assert.Contains("failed twice for part 2 of 9 (A.esp, B.esp and 40 more)", e, "the part and its plugins are named");
        Assert.Contains("stopped working", e, "why: no output and no CPU time");
        Assert.Contains("fake houseCARL: tools/call -> hang", e, "houseCARL's last log lines are in the message");
        Assert.Equal(1, retries.Count, "asked once more on a fresh process");
        Assert.True(looks > 0 && looks <= 2 * stall + 4, $"noticed after the {stall} s of silence (two looks a second), not at the 5-minute wall ({looks} looks)");
    }

    [Test]
    public static void A_houseCARL_that_dies_fails_fast_with_its_exit_code()
    {
        var (error, retries, s, _) = Call("close", 3, TimeSpan.FromMinutes(5));
        var e = Assert.NotNull(error, "a houseCARL that exits fails");
        Assert.Contains("closed the connection", e, "said as a closed connection");
        Assert.Contains("OutOfMemoryException", e, "its last stderr line is kept");
        Assert.Equal(1, retries.Count, "asked once more");
        Assert.True(s < 30, $"at once ({s:0} s)");
    }

    [Test]
    public static void A_houseCARL_that_never_answers_its_start_is_ended()
    {
        FakeHouseCarl.With("deaf", 30, dir =>
        {
            var said = "";
            try { HouseCarlClient.Start(null, true, TimeSpan.FromSeconds(4)).Dispose(); }
            catch (Exception e) when (e is TimeoutException or InvalidOperationException) { said = e.Message; }
            Assert.True(said != "", "the start says that it failed");
            var pid = int.Parse(File.ReadAllText(Path.Combine(dir, "mark")));
            var gone = false;
            try { using var p = System.Diagnostics.Process.GetProcessById(pid); gone = p.WaitForExit(3000); if (!gone) p.Kill(); }
            catch (ArgumentException) { gone = true; }
            Assert.True(gone, "no houseCARL is left behind");
        });
    }

    [Test]
    public static void A_houseCARL_without_NET_says_what_to_install()
    {
        string? started = null;
        var error = "";
        FakeHouseCarl.With("no-dotnet", 30, dir =>
        {
            HouseCarlClient? hc = null;
            try { HouseCarlClient.CallFresh(ref hc, "housecarl_check", [], TimeSpan.FromMinutes(1), "part 1 of 1 (A.esp)"); }
            catch (InvalidOperationException e) { error = e.Message; }
            finally { hc?.Dispose(); }
            started = File.ReadAllText(Path.Combine(dir, "mark"));
        });
        Assert.True(error.StartsWith("houseCARL needs the .NET 10 Runtime, and this PC does not have it", StringComparison.Ordinal), "the reason first: " + error);
        Assert.Contains("https://dotnet.microsoft.com/download/dotnet/10.0", error, "and where it is");
        Assert.Equal("started ", started, "a second try would end the same way");
    }

    [Test]
    public static void A_busy_houseCARL_stops_at_the_part_timeout()
    {
        var (error, _, _, looks) = Call("busy", 300, TimeSpan.FromSeconds(4));
        var e = Assert.NotNull(error, "a call that never ends fails");
        Assert.Contains("did not answer within 4 s", e, "the wall of the part, not 30 minutes");
        Assert.True(looks is > 0 and <= 12, $"at 4 s, two looks a second ({looks} looks)");
    }

    [Test]
    public static void With_more_time_neither_the_timeout_nor_the_silence_ends_it_early()
    {
        var before = Environment.GetEnvironmentVariable("CONCORD_HC_WAIT_S");
        try
        {
            Environment.SetEnvironmentVariable("CONCORD_HC_WAIT_S", "8");
            Assert.Contains("did not answer within 8 s", Assert.NotNull(Call("busy", 300, TimeSpan.FromSeconds(2)).Error, "it still ends"), "the longer wait");
            Environment.SetEnvironmentVariable("CONCORD_HC_WAIT_S", "32");
            var (error, _, seconds, _) = Call("hang", 1, TimeSpan.FromSeconds(60));
            Assert.NotNull(error, "a hang still ends");
            Assert.True(seconds >= 8, $"after a quarter of it, not after 1 s ({seconds:0} s)");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_HC_WAIT_S", before); }
    }

    [Test]
    public static void A_part_that_hangs_once_is_answered_by_a_fresh_process()
    {
        var (error, retries, _, _) = Call("hang-first", 3, TimeSpan.FromMinutes(5));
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
            // (threads of their own, and a slot is held until three are taken: on a busy PC the thread pool ran only two of
            // the nine at a time, 23 Dec)
            var done = 0;
            using var three = new CountdownEvent(3);
            var workers = Enumerable.Range(0, 9).Select(_ => new Thread(() =>
            {
                using (HcCheck.Slot())
                {
                    lock (three) if (!three.IsSet) three.Signal();
                    three.Wait(20_000);
                    Thread.Sleep(60);
                }
                Interlocked.Increment(ref done);
            }) { IsBackground = true }).ToList();
            workers.ForEach(t => t.Start());
            Assert.True(workers.All(t => t.Join(TimeSpan.FromSeconds(30))), "every worker got a slot in the end");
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
