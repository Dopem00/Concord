using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>The runner (DESIGN 8 "Child processes", MVP_PLAN test 2 and 8): arguments as a list, both streams together,
/// progress lines, exit codes, Stop gentle and by tree, a check that outlives its window.</summary>
public static class RunnerTests
{
    private static async Task<(RunResult Result, List<RunEvent> Events)> RunFake(string mode, string? arg = null, IReadOnlyList<string>? argv = null, string? workspace = null)
    {
        var events = new List<RunEvent>();
        var env = new Dictionary<string, string?> { [Fake.ModeVar] = mode, [Fake.ArgVar] = arg };
        var h = new ConcordRunner(Fake.Exe).Start(argv ?? [], env, workspace, e => { lock (events) events.Add(e); });
        var r = await h.Completion.WaitAsync(TimeSpan.FromMinutes(2));
        lock (events) return (r, events.ToList());
    }

    private static string Stdout(List<RunEvent> events) =>
        string.Join("\n", events.OfType<RunEvent.Output>().Where(o => o.Stream == "stdout").Select(o => o.Line));

    /// <summary>M3 as lane B built it: the JSON lines' text reaches run.output as plain text, the start / end events and
    /// the counted readings do not, progress comes through, the tail holds plain lines, exit 4 = stopped (Grok p329 answer 3).</summary>
    [Test]
    public static async Task JsonlLinesAreUnwrapped()
    {
        var (r, ev) = await RunFake("jsonl");
        var lines = ev.OfType<RunEvent.Output>().Select(o => o.Line).ToList();
        Assert.False(lines.Any(l => l.TrimStart().StartsWith('{')), "no raw JSON line in the output: " + string.Join(" | ", lines));
        Assert.True(lines.Contains("translations: 12 keys; scripts known: 3") && lines.Contains("extracted 2/4 mods"), "the log text, plain");
        Assert.Equal(2, ev.OfType<RunEvent.Progressed>().Count(), "two progress readings (2/4 and 4/4)");
        Assert.Equal(Outcome.Stopped, r.Outcome, "exit 4 = stopped");
        Assert.True(r.Tail != null && r.Tail.Contains("extracted 2/4 mods") && !r.Tail.Any(t => t.StartsWith('{')), "the tail: plain lines");
    }

    /// <summary>Grok p338 note 2: the end event's "error" key is the run's errorKey, whatever the message says; a run
    /// without one keeps the key matched from its error line.</summary>
    [Test]
    public static async Task EndEventErrorKeyWins()
    {
        var (r, ev) = await RunFake("nosaves");
        Assert.Equal(Outcome.Failed, r.Outcome, "exit 1 = failed");
        Assert.Equal("no-saves", r.ErrorKey, "the CLI's key");
        Assert.Equal("something worded otherwise in a later release", r.ErrorLine, "the message is kept for Technical detail");
        Assert.False(ev.OfType<RunEvent.Output>().Any(o => o.Line.TrimStart().StartsWith('{')), "the end event is not shown as output");
        var (busy, _) = await RunFake("lockmsg");
        Assert.Equal("busy", busy.ErrorKey, "no end event: the key from the message, as before");
        Assert.Equal(null, Progress.ErrorKeyOf("""{"event":"start","error":"x"}"""), "only the end event");
        Assert.Equal(null, Progress.ErrorKeyOf("""{"event":"end","exit":0}"""), "an end without a key");
        Assert.Equal(null, Progress.ErrorKeyOf("{not json}"), "not JSON");
    }

    [Test]
    public static async Task ArgumentsReachConcordIntact()
    {
        string[] odd = ["which", "meshes\\a b.nif", "Mod \"Quoted\" & Co", "ü 日本 ä", "trailing\\", "", "--x=1 2"];
        var (r, ev) = await RunFake("echo", argv: odd);
        Assert.Equal(Outcome.Ok, r.Outcome, "outcome");
        var got = JsonNode.Parse(Stdout(ev))!["args"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();
        Assert.Equal(string.Join("|", odd), string.Join("|", got), "every argument as it was sent");
        Assert.Equal(Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\'), JsonNode.Parse(Stdout(ev))!["cwd"]!.GetValue<string>().TrimEnd('\\'), "working folder = concord.exe's folder");
    }

    [Test]
    public static async Task ProgressLinesAndExitCodes()
    {
        var (ok, ev) = await RunFake("progress", "0");
        Assert.Equal(Outcome.Ok, ok.Outcome, "exit 0");
        var prog = ev.OfType<RunEvent.Progressed>().Select(p => p.Line).ToList();
        Assert.Equal(3, prog.Count, "two JSON lines and one log line");
        Assert.Equal(new ProgressLine("records", 3, 3, 1.0), prog[1], "JSON progress");
        Assert.Equal(new ProgressLine("hccheck", 10, 40, 2.0), prog[2], "log-line fallback");
        Assert.False(ev.OfType<RunEvent.Output>().Any(o => o.Line.StartsWith('{')), "JSON progress lines are not shown as output");
        Assert.Equal("result line", Stdout(ev), "stdout");
        Assert.Equal(Outcome.Failed, (await RunFake("progress", "1")).Result.Outcome, "exit 1");
        Assert.Equal("something failed here", (await RunFake("progress", "1")).Result.ErrorLine, "the error: line");
        Assert.Equal(Outcome.Warnings, (await RunFake("progress", "2")).Result.Outcome, "exit 2");
        Assert.Equal(Outcome.Busy, (await RunFake("progress", "3")).Result.Outcome, "exit 3 = busy (M16)");
        Assert.Equal(Outcome.Failed, (await RunFake("progress", "7")).Result.Outcome, "another code");
        var (busy, bev) = await RunFake("lockmsg");
        Assert.Equal(Outcome.Busy, busy.Outcome, "today's lock timeout: exit 1 + its message");
        Assert.Equal("busy", busy.ErrorKey, "error key");
        Assert.True(bev.OfType<RunEvent.Waiting>().Any(), "the waiting-for-the-lock line is an event");
    }

    [Test]
    public static async Task BothStreamsReadTogether()
    {
        var sw = Stopwatch.StartNew();
        var (r, ev) = await RunFake("flood");
        Assert.Equal(Outcome.Ok, r.Outcome, "a child writing 10 MB to each stream ends");
        Assert.Equal(20_000, ev.OfType<RunEvent.Output>().Count(), "every line of both streams");
        Assert.True(sw.Elapsed < TimeSpan.FromMinutes(1), $"no stall ({sw.Elapsed.TotalSeconds:F0} s)");
    }

    [Test]
    public static async Task StopGentleRemovesCancelFile()
    {
        var ws = Temp.Dir("ws");
        var h = new ConcordRunner(Fake.Exe).Start(["extract", "--workspace", ws], new Dictionary<string, string?> { [Fake.ModeVar] = "cancel" }, ws, _ => { });
        await Task.Delay(500);
        var how = await h.StopAsync(TimeSpan.FromMinutes(1));
        Assert.Equal("gentle", how, "ended by the cancel file");
        Assert.Equal(Outcome.Stopped, (await h.Completion).Outcome, "outcome");
        Assert.False(File.Exists(CancelFile.PathFor(ws)), "gui\\cancel removed, so the next run does not stop at once");
    }

    [Test]
    public static async Task StopKillsTheWholeTree()
    {
        var ws = Temp.Dir("ws");
        var pids = Path.Combine(ws, "pids.txt");
        var h = new ConcordRunner(Fake.Exe).Start(["records", "--workspace", ws], new Dictionary<string, string?> { [Fake.ModeVar] = "ignore", [Fake.ArgVar] = pids }, ws, _ => { });
        for (var i = 0; i < 600 && !File.Exists(pids); i++) await Task.Delay(100);
        var ids = File.ReadAllLines(pids).Where(l => l.Length > 0).Select(int.Parse).ToList();
        Assert.Equal(2, ids.Count, "concord and its child (houseCARL) started");
        var how = await h.StopAsync(TimeSpan.FromSeconds(1));
        Assert.Equal("killed", how, "it ignored the cancel file");
        Assert.Equal(Outcome.Killed, (await h.Completion).Outcome, "outcome");
        await Task.Delay(500);
        foreach (var id in ids) Assert.False(Alive(id), $"pid {id} ended (tree kill)");
        Assert.False(File.Exists(CancelFile.PathFor(ws)), "gui\\cancel removed after a kill too");
    }

    private static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
    }

    [Test]
    public static async Task CheckOutlivesTheWindow()
    {
        var marker = Path.Combine(Temp.Dir("life"), "done.txt");
        // the fake window starts a check through the runner and exits at once (its pipes close with it)
        var psi = new ProcessStartInfo(Fake.Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        psi.Environment[Fake.ModeVar] = "host";
        psi.Environment[Fake.ArgVar] = marker;
        using var window = Process.Start(psi)!;
        var childPid = int.Parse((await window.StandardOutput.ReadLineAsync())!.Trim());
        await window.WaitForExitAsync();
        Assert.True(Alive(childPid) || File.Exists(marker), "the check still runs after its window ended");
        for (var i = 0; i < 600 && !File.Exists(marker); i++) await Task.Delay(100);
        Assert.Equal("finished", File.Exists(marker) ? File.ReadAllText(marker) : "(no file)", "the check finished and wrote its result");
    }

    [Test]
    public static void ProgressParser()
    {
        Assert.Equal(new ProgressLine("records", 660, 1031, 44.0), Progress.Parse("[   44.0s] records: 660/1031 plugins"), "log line");
        Assert.Equal(new ProgressLine("fingerprinted", 1000, 1248, 3.5), Progress.Parse("[    3.5s] fingerprinted 1000/1248 mods (5 files hashed so far)"), "fingerprint line");
        Assert.Equal(new ProgressLine("extract", 5, null, null), Progress.Parse("""{"step":"extract","done":5}"""), "JSON without total");
        // progress020: a count names the part of the step it belongs to; the page starts its count and estimate again on a new one
        Assert.Equal(new ProgressLine("extract", 120, 2397, 31.0, "Nexus page facts"),
            Progress.Parse("""{"step":"extract","part":"Nexus page facts","line":"Nexus page facts: 120/2397 pages","elapsed_s":31.0,"done":120,"total":2397}"""), "a part's count");
        Assert.Equal(300.5, Progress.Parse("""{"step":"hccheck","part":"houseCARL check","done":125,"total":3689,"eta_s":300.5}""")!.EtaS, "a part's own estimate");
        Assert.Equal("mods", Progress.Parse("""{"step":"extract","what":"mods","done":4,"total":4}""")!.Part, "an older CLI's \"what\" names the part too");
        Assert.Equal(null, Progress.Parse("[    1.0s] WARNING: something 3/4"), "a warning is no progress");
        Assert.Equal(null, Progress.Parse("""{"done":5}"""), "JSON without a step");
        Assert.Equal(null, Progress.Parse("{not json}"), "broken JSON");
    }

    [Test]
    public static void ErrorKeys()
    {
        Assert.Equal("profile-not-selected", Outcome.Match("houseCARL reads the profile MO2 has selected ('Testing'), but this workspace is for 'Main' - select 'Main' in MO2"), "profile refusal");
        Assert.Equal("profile-gone", Outcome.Match(@"profile 'Old' is not in C:\MO2\profiles; profiles there: Main"), "profile gone");
        Assert.Equal("housecarl-other-instance", Outcome.Match("houseCARL reads the MO2 instance D:\\Other (profile 'X'), but this workspace is for C:\\MO2"), "other instance");
        Assert.Equal("no-instance", Outcome.Match("--instance DIR is required: the folder that holds ModOrganizer.ini"), "no instance");
        Assert.Equal("housecarl-slow", Outcome.Match("error: houseCARL's load_order_status failed: houseCARL load_order_status did not answer within 120 s"), "slow is not another instance");
        Assert.Equal("housecarl-down", Outcome.Match("error: houseCARL's load_order_status failed: houseCARL exited (code 3) before it answered"), "nor is one that ended");
        Assert.Equal(null, Outcome.Match("something else"), "unknown");
    }
}
