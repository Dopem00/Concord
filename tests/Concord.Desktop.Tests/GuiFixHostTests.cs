using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>The slim window test findings of 21 Dec 2026 that sit in the host (lane guifixcli1221).</summary>
public static class GuiFixHostTests
{
    private static (BridgeHost Host, FakeUi Ui) Make(string settings)
    {
        var ui = new FakeUi();
        return (new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(1) }, ui, new FakeCli()), ui);
    }

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    /// <summary>no-AI S2 14: "Finished today" was empty after a close + start though four checks had run. The page
    /// remembers each finished job through the host; the next window gets them back, with runs that ended unwatched.</summary>
    [Test]
    public static async Task FinishedChecksSurviveARestart()
    {
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        var (h, _) = Make(settings);
        var inst = Fake.Instance("Main");
        var use = await Ask(h, "workspace.use", new JsonObject { ["instance"] = inst, ["profile"] = "Main" });
        Assert.True(Json.Ok(use), "workspace.use: " + Json.Text(use));
        var root = use["data"]!["workspace"]!["root"]!.GetValue<string>();
        var now = DateTime.Now.ToString("s");
        JsonObject Job(string id, string state) => new() { ["id"] = id, ["title"] = "Check again", ["state"] = state, ["started"] = now, ["ended"] = now, ["steps"] = new JsonArray() };
        Assert.True(Json.Ok(await Ask(h, "runs.remember", new JsonObject { ["job"] = Job("j1", "done") })), "a finished job is kept");
        var running = await Ask(h, "runs.remember", new JsonObject { ["job"] = Job("j2", "running") });
        Assert.False(running["data"]!["kept"]!.GetValue<bool>(), "a running job is not");
        Assert.True(Json.Ok(await Ask(h, "runs.remember", new JsonObject { ["job"] = Job("j1", "stopped") })), "the same id again");
        Assert.Equal("bad-field", Json.Code(await Ask(h, "runs.remember", new JsonObject { ["job"] = "x" })), "a job must be an object");
        h.Dispose();

        Directory.CreateDirectory(RunningFile.FinishedDir(root));
        File.WriteAllText(Path.Combine(RunningFile.FinishedDir(root), "20261221-030000-1.json"),
            $$"""{"runId":"r9","pid":1,"startTicks":1,"argv":["hccheck"],"started":"{{now}}","outcome":"ended-unwatched","ended":"{{now}}"}""");
        File.WriteAllText(Path.Combine(RunningFile.FinishedDir(root), "20261221-030001-2.json"),
            $$"""{"runId":"r8","pid":2,"startTicks":1,"argv":["crashes"],"started":"{{now}}","outcome":"ok","ended":"{{now}}"}""");

        var (h2, _) = Make(settings);
        var hist = await Ask(h2, "runs.history");
        Assert.True(Json.Ok(hist), "runs.history: " + Json.Text(hist));
        var jobs = hist["data"]!["jobs"]!.AsArray();
        Assert.Equal(1, jobs.Count, "one job, the later copy");
        Assert.Equal("stopped", jobs[0]!["state"]!.GetValue<string>(), "its last state");
        var unwatched = hist["data"]!["unwatched"]!.AsArray();
        Assert.Equal(1, unwatched.Count, "only the run that ended unwatched");
        Assert.Equal("r9", unwatched[0]!["runId"]!.GetValue<string>(), "with its run id");
        h2.Dispose();
    }

    /// <summary>rc020d: a running check's total goes by each step's last times, also when the last check is older than the
    /// two days the page lists; a stopped job and a failed step give none.</summary>
    [Test]
    public static async Task RunsHistoryKeepsTheStepTimesPastTwoDays()
    {
        var root = Temp.Dir("times");
        JsonObject Step(string id, string state, double s) => new() { ["id"] = id, ["state"] = state, ["elapsed_s"] = s, ["part"] = "reading mod data", ["part_e0"] = 43.4,
            ["parts"] = new JsonArray { new JsonArray { "fingerprinting mods", 29.4 } }, ["marks"] = new JsonArray { 1 } };
        JsonObject Job(string id, string state, int daysAgo, params JsonNode[] steps) => new() { ["id"] = id, ["state"] = state, ["started"] = DateTime.Now.AddDays(-daysAgo).ToString("s"),
            ["ended"] = DateTime.Now.AddDays(-daysAgo).ToString("s"), ["steps"] = new JsonArray(steps) };
        Assert.True(RunHistory.Remember(root, Job("j1", "done", 20, Step("extract", "done", 200), Step("loot", "done", 10))), "kept");
        Assert.True(RunHistory.Remember(root, Job("j2", "done", 9, Step("extract", "done", 103))), "kept");
        Assert.True(RunHistory.Remember(root, Job("j3", "stopped", 8, Step("extract", "stopped", 4))), "kept");
        Assert.Equal(0, RunHistory.Read(root).Count, "nothing of the last two days");
        var t = RunHistory.Times(root);
        Assert.Equal(103d, t["extract"]!["elapsed_s"]!.GetValue<double>(), "the last finished check's time");
        Assert.Equal("fingerprinting mods", t["extract"]!["parts"]![0]![0]!.GetValue<string>(), "with its parts");
        Assert.True(t["extract"]!["marks"] is null, "only what the total needs");
        Assert.Equal(10d, t["loot"]!["elapsed_s"]!.GetValue<double>(), "a step only the older check ran");
        Assert.Equal(0, RunHistory.Times(Temp.Dir("times0")).Count, "no history: no times");
        await Task.CompletedTask;
    }

    /// <summary>AI 4 / no-AI 9: pages waited minutes with no word while another Concord held the list. runs.current says
    /// at once who holds the write lock; nobody: null.</summary>
    [Test]
    public static async Task RunsCurrentSaysWhoHoldsTheList()
    {
        var (h, _) = Make(Path.Combine(Temp.Dir("gui"), "settings.json"));
        var use = await Ask(h, "workspace.use", new JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" });
        var root = use["data"]!["workspace"]!["root"]!.GetValue<string>();
        var state = Directory.CreateDirectory(Path.Combine(root, "state")).FullName;
        Assert.True((await Ask(h, "runs.current"))["data"]!["busy"] is null, "nobody holds it");
        using (new FileStream(Path.Combine(state, ".write.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            File.WriteAllText(Path.Combine(state, ".write.lock.who"), "concord extract (pid 42, since 03:00:00)");
            var busy = (await Ask(h, "runs.current"))["data"]!["busy"]!;
            Assert.Equal("busy: concord extract (pid 42, since 03:00:00)", busy["line"]!.GetValue<string>(), "says who");
        }
        // a check that shares the lock: held all the same, and named by its own line
        using (new FileStream(Path.Combine(state, ".hccheck.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        using (new FileStream(Path.Combine(state, ".write.lock"), FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read))
        {
            File.WriteAllText(Path.Combine(state, ".hccheck.lock.who"), "concord hccheck (pid 43, since 03:05:00)");
            Assert.Equal("busy: concord hccheck (pid 43, since 03:05:00)", (await Ask(h, "runs.current"))["data"]!["busy"]!["line"]!.GetValue<string>(), "a shared holder");
        }
        Assert.True((await Ask(h, "runs.current"))["data"]!["busy"] is null, "free again");
        h.Dispose();
    }

    /// <summary>no-AI S3 26 + Grok p346 (3): window.json held a serialized Rectangle beside the five fields; a size saved at
    /// one scale was reused at another; the scale is now kept and the size rescaled.</summary>
    [Test]
    public static void WindowJsonKeepsItsFieldsAndRescales()
    {
        var file = Path.Combine(Temp.Dir("gui"), "window.json");
        new Concord.Desktop.Host.WindowPlace(10, 20, 1500, 900, true, 144).Save(file);
        var o = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        Assert.Equal("x,y,width,height,maximized,dpi", string.Join(",", o.Select(kv => kv.Key)), "only the place's own fields");
        Assert.Equal(new Concord.Desktop.Host.WindowPlace(10, 20, 1500, 900, true, 144), Concord.Desktop.Host.WindowPlace.Load(file), "read back");
        var at96 = Concord.Desktop.Host.WindowPlace.Load(file)!.At(96);
        Assert.Equal(new Concord.Desktop.Host.WindowPlace(10, 20, 1000, 600, true, 96), at96, "150 % -> 100 %: the same size against the page");
        File.WriteAllText(file, """{"x":1,"y":2,"width":1000,"height":700,"maximized":false}""");
        var old = Concord.Desktop.Host.WindowPlace.Load(file)!;
        Assert.Equal(0, old.Dpi, "a file from before: scale not known");
        Assert.Equal(old, old.At(144), "kept as it is");
    }
}
