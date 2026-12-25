using System.Text.Json.Nodes;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>progress020 (the owner's 0.2.0 test, 22 Dec): every step's long loops count by time (RunLog.Meter), each part
/// with its own name and count, a line at least every ~2 s while a step works, and the terminal kept readable.</summary>
public static class ProgressMeterTests
{
    /// <summary>The JSON lines a piece of work writes in jsonl mode (step "extract").</summary>
    private static List<JsonObject> Jsonl(Action work)
    {
        var sw = new StringWriter();
        var err = Console.Error;
        (RunLog.Jsonl, RunLog.Step) = (true, "extract");
        Console.SetError(TextWriter.Synchronized(sw));
        try { work(); }
        finally { Console.SetError(err); (RunLog.Jsonl, RunLog.Step) = (false, ""); }
        return sw.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => (JsonObject)JsonNode.Parse(l.Trim())!).ToList();
    }

    private static string? Part(JsonObject o) => o["part"]?.GetValue<string>();
    private static long Done(JsonObject o) => o["done"]!.GetValue<long>();

    [Test]
    public static void A_part_counts_by_time_not_by_items()
    {
        var was = RunLog.Meter.JsonlEvery;
        RunLog.Meter.JsonlEvery = TimeSpan.FromMilliseconds(100);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var lines = Jsonl(() =>
            {
                using var m = new RunLog { Quiet = true }.Part("fingerprinting mods", 4225, "mods");
                // 4,225 items in ~0.5 s, from several threads: about one line per 100 ms, not one per n items
                Parallel.For(0, 4225, new ParallelOptions { MaxDegreeOfParallelism = 4 }, _ => { Thread.SpinWait(20_000); m.Tick(); });
                Thread.Sleep(450);
            });
            // the bound follows the time it really took: on a busy PC the same items took 4 s and 44 lines (23 Dec)
            var most = clock.ElapsedMilliseconds / 100 + 6;
            var counted = lines.Where(o => Part(o) == "fingerprinting mods").ToList();
            Assert.Equal(0L, Done(counted[0]), "the part's first line comes at once, at 0");
            Assert.Equal(4225L, Done(counted[^1]), "its last line is its total");
            Assert.Equal(4225L, counted[^1]["total"]!.GetValue<long>(), "with the total");
            Assert.True(counted.Count >= 3 && counted.Count <= most, $"lines by time, not per item: {counted.Count}, at most {most}");
            Assert.True(counted.Select(Done).SequenceEqual(counted.Select(Done).Order()), "the count never goes back");
            Assert.Equal("fingerprinting mods: 4,225 of 4,225 mods", counted[^1]["line"]!.GetValue<string>(), "one format: part: done of total unit");
        }
        finally { RunLog.Meter.JsonlEvery = was; }
    }

    [Test]
    public static void Each_part_has_its_own_name_and_count()
    {
        var log = new RunLog { Quiet = true };
        var lines = Jsonl(() =>
        {
            using (var a = log.Part("Nexus page facts", 40, "pages"))
            {
                a.Tick(20);
                // another line's "x/y" while a part counts is its text only: the part alone gives the count
                RunLog.Line("Nexus: 12/99 something else");
                a.Tick(20);
            }
            using (var b = log.Part("Nexus file lists", 6, "pages")) b.Tick(6);
            RunLog.Line("after: 5/10 counted again");
        });
        var parts = lines.Where(o => o["done"] != null).Select(o => (Part(o), Done(o))).ToList();
        Assert.Equal("Nexus page facts", parts[0].Item1, "first part");
        Assert.Equal(40L, parts.Where(p => p.Item1 == "Nexus page facts").Max(p => p.Item2), "it reaches its own total");
        var i = parts.FindIndex(p => p.Item1 == "Nexus file lists");
        Assert.True(i > 0 && parts[i].Item2 == 0, "the next part starts at 0 under its own name");
        Assert.False(lines.Any(o => o["line"]?.GetValue<string>() == "Nexus: 12/99 something else" && o["done"] != null), "no count from another line during a part");
        Assert.True(lines.Any(o => o["line"]?.GetValue<string>() == "after: 5/10 counted again" && Done(o) == 5), "after the parts, an x/y line counts as before");
    }

    [Test]
    public static void A_part_that_does_not_move_still_says_so_every_2_s()
    {
        var lines = Jsonl(() =>
        {
            using var m = new RunLog { Quiet = true }.Part("Nexus page facts", 2397, "pages");
            m.Tick(20);
            Thread.Sleep(4700); // one slow batch
        });
        var still = lines.Where(o => o["line"]?.GetValue<string>()?.Contains(", working ") == true).ToList();
        Assert.True(still.Count >= 2, $"a line about every 2 s while the count stands still ({still.Count})");
        Assert.True(still.All(o => Part(o) == "Nexus page facts" && Done(o) == 20), "with the live count");
        var t = lines.Select(o => o["elapsed_s"]!.GetValue<double>()).ToList();
        Assert.True(t.Zip(t.Skip(1), (a, b) => b - a).Max() < 3.0, "never more than ~2-3 s without a line");
    }

    [Test]
    public static void A_part_inside_another_counts_silently_until_the_shown_one_ends()
    {
        var log = new RunLog { Quiet = true };
        var lines = Jsonl(() =>
        {
            var outer = log.Part("reading the mods' catalogs", 10, "mods");
            using (var inner = log.Part("listing the mod folders", 5, "folders")) inner.Tick(5);
            outer.Tick(10);
            outer.Dispose();
        });
        Assert.False(lines.Any(o => Part(o) == "listing the mod folders"), "the part beside the shown one prints nothing");
        Assert.Equal(10L, lines.Where(o => Part(o) == "reading the mods' catalogs").Max(Done), "the shown one counts to its end");
    }

    [Test]
    public static void The_terminal_stays_readable()
    {
        var sw = new StringWriter();
        var err = Console.Error;
        Console.SetError(sw);
        var log = new RunLog();
        try
        {
            // a part done within seconds prints nothing in a terminal; the run log keeps nothing of it either
            using (var m = log.Part("reading the plugin headers", 3768, "plugins")) m.Tick(3768);
            log.Info("plugins: 3768 active");
        }
        finally { Console.SetError(err); }
        Assert.False(sw.ToString().Contains("reading the plugin headers"), "a quick part: nothing in the terminal");
        Assert.Equal(1, log.Lines.Count, "only the line the command printed");
        Assert.Equal(TimeSpan.FromSeconds(5), RunLog.HeartbeatEvery, "a terminal: a heartbeat every 5 s");
        RunLog.Jsonl = true;
        try { Assert.Equal(TimeSpan.FromSeconds(2), RunLog.HeartbeatEvery, "the window: every 2 s (was 20 s)"); }
        finally { RunLog.Jsonl = false; }
    }

    /// <summary>A console that takes no line for a while: every write waits until it is let go.</summary>
    private sealed class Stuck(StringWriter to) : TextWriter
    {
        public readonly ManualResetEventSlim Go = new(false);
        public int Waiting;
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
        public override void WriteLine(string? s) { Interlocked.Increment(ref Waiting); Go.Wait(); lock (to) to.WriteLine(s); }
    }

    [Test]
    public static void A_stall_does_not_print_the_same_line_many_times()
    {
        // 0.2.2: after a stall of 1 min 46 s the extract step printed one line 62 times in one second
        var err = Console.Error;
        var sw = new StringWriter();
        var stuck = new Stuck(sw);
        (RunLog.Jsonl, RunLog.Step) = (true, "extract");
        var m = new RunLog { Quiet = true }.Part("reading mod data", 4225, "mods");
        try
        {
            Console.SetError(stuck);
            Thread.Sleep(4500); // the heartbeat is due after 2 s and asked for every 250 ms
        }
        finally
        {
            stuck.Go.Set();
            Thread.Sleep(50);
            m.Dispose();
            Console.SetError(err);
            (RunLog.Jsonl, RunLog.Step) = (false, "");
        }
        string all;
        lock (sw) all = sw.ToString();
        var count = all.Split((char)10).Count(l => l.Contains("reading mod data", StringComparison.Ordinal));
        Assert.True(count is >= 1 and <= 4, $"one stall, a line or two when it ends: {count}");
    }

    /// <summary>R4: houseCARL 2.2.3 sends nothing inside a housecarl_check call (no notifications/progress for a
    /// progressToken, its to_file written at the end; tested 22 Dec), so between part ends the check gives an "about"
    /// estimate from the parts answered so far, over the processes that run side by side.</summary>
    [Test]
    public static void The_plugin_check_estimates_from_the_parts_answered()
    {
        Assert.Equal(null, Concord.Core.Verify.HcCheck.EstimateLeft([(0.1, 30.0)], 0, 0, 3), "nothing answered yet: no estimate");
        // two tenths of the list took 60 s each (600 s a whole list); open: one tenth running for 30 s, two not started
        var left = Concord.Core.Verify.HcCheck.EstimateLeft([(0.1, 30.0), (0.1, null), (0.1, null)], 0.2, 120, 3)!.Value;
        Assert.True(Math.Abs(left - 50) < 0.01, $"(30 + 60 + 60) s of work on 3 processes: 50 s ({left})");
        var past = Concord.Core.Verify.HcCheck.EstimateLeft([(0.1, 100.0)], 0.2, 120, 3)!.Value;
        Assert.True(past < 0, $"a part running past what the others took: below 0, 'taking longer' ({past})");
        var lines = Jsonl(() =>
        {
            using var m = new RunLog { Quiet = true }.Part("houseCARL check", 3689, "plugins checked").Eta(() => 300);
            m.Tick(125);
        });
        // the part's first line comes as it opens, before its estimate is attached (none before a part is answered anyway)
        var counted = lines.Where(o => Part(o) == "houseCARL check" && Done(o) == 125).ToList();
        Assert.True(counted.Count > 0 && counted.All(o => o["eta_s"]?.GetValue<double>() == 300), "the window gets it with every line after");
    }

    [Test]
    public static void The_watchdog_repeats_the_last_line_without_a_count()
    {
        var was = RunLog.WatchdogAfter;
        RunLog.WatchdogAfter = TimeSpan.FromMilliseconds(300);
        try
        {
            var lines = Jsonl(() =>
            {
                using var dog = RunLog.Watchdog();
                new RunLog().Info("SKSE plugins: reading");
                Thread.Sleep(3000); // the timer ticks every 500 ms; a busy PC skips some
            });
            var still = lines.Where(o => o["still"] != null).ToList();
            Assert.True(still.Count >= 2, $"a line when nothing was said for a while ({still.Count})");
            Assert.True(still.All(o => o["line"]!.GetValue<string>().StartsWith("SKSE plugins: reading - still working, ")), "the last line, with how long it has been");
            Assert.True(still.All(o => o["done"] == null), "no count: the part's count stays as it was");
        }
        finally { RunLog.WatchdogAfter = was; }
    }
}
