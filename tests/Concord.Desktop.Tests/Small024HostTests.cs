using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>The commands that only read: at most 6 at the same time and one of a kind (live023 had 355 'concord status').</summary>
public static class Small024HostTests
{
    private static async Task<(BridgeHost Host, FakeUi Ui, string Notes)> Make(int ms, TimeSpan? slow = null)
    {
        var ui = new FakeUi();
        var notes = Temp.Dir("reads");
        Environment.SetEnvironmentVariable(Fake.ModeVar, "read");
        Environment.SetEnvironmentVariable(Fake.ArgVar, $"{ms}|{notes}");
        var h = new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = Path.Combine(Temp.Dir("gui"), "settings.json"), StopGrace = TimeSpan.FromSeconds(1), SlowRead = slow ?? TimeSpan.FromMinutes(10) }, ui, new FakeCli());
        var used = Json.Parse(await h.HandleAsync(Json.Req("workspace.use", new JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" })));
        Assert.True(Json.Ok(used), "workspace.use: " + Json.Text(used));
        return (h, ui, notes);
    }

    private static async Task<JsonObject> Read(BridgeHost h, params string[] args)
    {
        var r = Json.Parse(await h.HandleAsync(Json.Req("run", new JsonObject { ["args"] = Json.Arr(args), ["track"] = false })));
        Assert.True(Json.Ok(r), "run: " + Json.Text(r));
        return (JsonObject)r["data"]!;
    }

    private static string Id(JsonObject run) => run["runId"]!.GetValue<string>();

    /// <summary>The most that ran at the same moment, out of the notes the fake programs wrote.</summary>
    private static (int Runs, int Most) Together(string notes, string? kind = null)
    {
        var ran = Directory.GetFiles(notes).Select(f => File.ReadAllText(f).Split('|')).Where(p => kind == null || p[0] == kind)
            .Select(p => (From: long.Parse(p[1]), To: long.Parse(p[2]))).ToList();
        return (ran.Count, ran.Select(a => ran.Count(b => b.From <= a.From && a.From < b.To)).DefaultIfEmpty().Max());
    }

    [Test]
    public static Task OneStatusAtATimeHoweverOftenItIsAsked() => AskAgainAndAgain(ms: 1500, every: 100, times: 40);

    /// <summary>The case out of the review in real time: a status that needs 60 s, asked every 5 s for 5 minutes. Only
    /// with CONCORD_LONG_TESTS=1, it takes 7 minutes.</summary>
    [Test]
    public static Task AStatusOfAMinuteAskedForFiveMinutes() =>
        Environment.GetEnvironmentVariable("CONCORD_LONG_TESTS") == "1" ? AskAgainAndAgain(ms: 60_000, every: 5000, times: 60) : Task.CompletedTask;

    private static async Task AskAgainAndAgain(int ms, int every, int times)
    {
        var (h, ui, notes) = await Make(ms);
        var ids = new List<string>();
        for (var i = 0; i < times; i++)
        {
            ids.Add(Id(await Read(h, "status")));
            await Task.Delay(every);
        }
        foreach (var id in ids)
        {
            var exit = await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == id, seconds: 60 + ms / 1000 * 3);
            Assert.Equal(0, exit["data"]!["code"]!.GetValue<int>(), "every one who asked gets the end");
            Assert.Equal(1, ui.Events("run.output").Count(e => e["data"]!["runId"]!.GetValue<string>() == id && e["data"]!["line"]!.GetValue<string>() == "answer status"), "and the answer, once");
        }
        var (runs, most) = Together(notes);
        Assert.Equal(1, most, "of one kind one runs");
        Assert.True(runs >= 2, "who asks while one runs is asked for anew: the files may have changed");
        Assert.True(runs <= times * (long)every / ms + 3, $"{runs} runs for {times} questions");
    }

    [Test]
    public static async Task SixQuestionsAtATimeAndTheOthersSayThatTheyWait()
    {
        var (h, ui, notes) = await Make(3000);
        string[] kinds = ["status --json", "status", "tools --json", "which --conflicts", "crashes", "deps", "saves list", "session --list", "recipe list", "loot"];
        var asked = new List<JsonObject>();
        foreach (var k in kinds) asked.Add(await Read(h, k.Split(' ')));
        foreach (var a in asked) await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == Id(a));
        var (runs, most) = Together(notes);
        Assert.Equal(kinds.Length, runs, "all were answered");
        Assert.True(most <= BridgeHost.MostReading, $"{most} at the same time");
        var waited = ui.Events("run.waiting").Select(e => e["data"]!["line"]!.GetValue<string>()).ToList();
        Assert.True(waited.Count >= kinds.Length - BridgeHost.MostReading, $"{waited.Count} said that they wait");
        Assert.True(waited.All(w => w == "waiting: Concord answers 6 questions at the same time"), string.Join(" / ", waited.Distinct()));
    }

    [Test]
    public static async Task AQuestionThatHangsDoesNotHoldUpTheOthers()
    {
        var (h, ui, notes) = await Make(12000, TimeSpan.FromMilliseconds(500));
        foreach (var k in new[] { "status --json", "status", "tools --json", "which --conflicts", "crashes", "deps" }) await Read(h, k.Split(' '));
        var next = Id(await Read(h, "loot"));
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == next);
        Assert.Equal(0, Directory.GetFiles(notes).Length, "it started before one of the six was done");
        Assert.Equal(0, (await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == next))["data"]!["code"]!.GetValue<int>(), "and has its answer");
    }

    [Test]
    public static async Task AStoppedQuestionThatWaitsNeverStarts()
    {
        var (h, ui, notes) = await Make(3000);
        var first = Id(await Read(h, "status"));
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == first);
        var (second, third) = (Id(await Read(h, "status")), Id(await Read(h, "status")));
        async Task<string> Stop(string id) => Json.Parse(await h.HandleAsync(Json.Req("stop", new JsonObject { ["runId"] = id })))["data"]!["result"]!.GetValue<string>();
        async Task Stopped(string id) => Assert.Equal("stopped", (await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == id))["data"]!["outcome"]!.GetValue<string>(), "its end is told");
        Assert.Equal("ended", await Stop(second), "the third waits for the same answer: it is asked");
        Assert.Equal("dequeued", await Stop(third), "the third gives up");
        await Stopped(third);
        Assert.Equal("dequeued", await Stop(second), "now nobody waits for it");
        await Stopped(second);
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == first);
        var last = Id(await Read(h, "status"));
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == last);
        Assert.Equal(2, Directory.GetFiles(notes).Length, "the first and the last ran");
    }

    [Test]
    public static async Task AQuestionThatFailsLetsTheNextOneRun()
    {
        var (h, ui, _) = await Make(10);
        Environment.SetEnvironmentVariable(Fake.ModeVar, "no such mode");
        for (var i = 0; i < 8; i++)
        {
            var id = Id(await Read(h, "status"));
            Assert.Equal(1, (await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == id))["data"]!["code"]!.GetValue<int>(), "the failure is told");
        }
    }
}
