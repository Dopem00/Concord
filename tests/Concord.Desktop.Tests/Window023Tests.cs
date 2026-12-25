using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;
using Concord.Desktop.Host;

namespace Concord.Desktop.Tests;

/// <summary>Concord 0.2.3, the window itself: a slow read holds up no other answer, a picker opens behind the message that
/// asked for it.</summary>
public static class Window023Tests
{
    private static BridgeHost Make(FakeUi ui) =>
        new(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = Path.Combine(Temp.Dir("gui"), "settings.json"), StopGrace = TimeSpan.FromSeconds(1) }, ui, new FakeCli());

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    private static async Task<string> UseList(BridgeHost h, string profile = "Main")
    {
        var r = await Ask(h, "workspace.use", new JsonObject { ["instance"] = Fake.Instance(profile), ["profile"] = profile });
        var root = r["data"]!["workspace"]!["root"]!.GetValue<string>();
        Directory.CreateDirectory(Path.Combine(root, "state"));
        return root;
    }

    [Test]
    public static async Task ASlowReadHoldsUpNoOtherAnswer()
    {
        var h = Make(new FakeUi());
        var root = await UseList(h);
        var file = Path.Combine(root, "state", "big.json");
        File.WriteAllText(file, """{"a":1}""");
        Task<JsonObject> slow;
        // held by somebody else: the read tries again for half a second, as long as a big file on a slow disk takes
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            slow = Ask(h, "read", new JsonObject { ["path"] = "state/big.json" });
            Assert.False(slow.IsCompleted, "the window's thread waited for the read");
            Assert.True(Json.Ok(await Ask(h, "settings.get")), "another answer meanwhile");
            Assert.False(slow.IsCompleted, "the other answer came first");
        }
        var r = await slow;
        Assert.True(Json.Ok(r), "and the read itself: " + Json.Text(r));
        Assert.Equal(1, r["data"]!["json"]!["a"]!.GetValue<int>(), "its content");
    }

    /// <summary>A read belongs to the list that was open when the page asked, also when another list is picked before it is done.</summary>
    [Test]
    public static async Task AReadStaysWithTheListItWasAskedFor()
    {
        var h = Make(new FakeUi());
        var root = await UseList(h);
        for (var i = 0; i < 40; i++) File.WriteAllText(Path.Combine(root, "state", $"f{i}.json"), """{"list":"first"}""");
        var reads = Enumerable.Range(0, 40).Select(i => Ask(h, "read", new JsonObject { ["path"] = $"state/f{i}.json" })).ToList();
        await UseList(h, "Other");
        foreach (var r in await Task.WhenAll(reads)) Assert.Equal("first", r["data"]?["json"]?["list"]?.GetValue<string>(), "read of the first list: " + Json.Text(r));
        Assert.Equal("not-found", (await Ask(h, "read", new JsonObject { ["path"] = "state/f1.json" }))["error"]?["code"]?.GetValue<string>(), "the other list has none");
    }

    /// <summary>Checks that end together are all kept, and read whole while others are written.</summary>
    [Test]
    public static async Task ChecksKeptAtTheSameTimeAreAllThere()
    {
        var h = Make(new FakeUi());
        await UseList(h);
        var all = new List<Task<JsonObject>>();
        for (var i = 0; i < 30; i++)
        {
            all.Add(Ask(h, "runs.remember", new JsonObject { ["job"] = new JsonObject { ["id"] = "j" + i, ["state"] = "done", ["started"] = DateTime.Now.ToString("s") } }));
            all.Add(Ask(h, "runs.history"));
        }
        foreach (var r in await Task.WhenAll(all)) Assert.True(Json.Ok(r), Json.Text(r));
        Assert.Equal(30, ((JsonArray)(await Ask(h, "runs.history"))["data"]!["jobs"]!).Count, "kept checks");
    }

    [Test]
    public static async Task APickerOpensBehindTheMessageThatAskedForIt()
    {
        var line = new Queue<Action>();
        var d = new OneDialog(line.Enqueue);
        var opened = 0;
        var first = d.Show(() => { opened++; return "C:/one"; });
        Assert.Equal(0, opened, "opened inside the page's message");
        Assert.False(first.IsCompleted, "answered before it was open");
        var second = d.Show(() => { opened++; return "C:/two"; });
        Assert.Equal(null, await second, "a second picker beside the first: cancelled");
        while (line.TryDequeue(out var a)) a();
        Assert.Equal("C:/one", await first, "the first one's answer");
        Assert.Equal(1, opened, "pickers opened");
        var broken = d.Show(() => throw new InvalidOperationException("no window"));
        line.Dequeue()();
        try { await broken; Assert.True(false, "its error was lost"); } catch (InvalidOperationException) { }
        var third = d.Show(() => "C:/three");
        line.Dequeue()();
        Assert.Equal("C:/three", await third, "after an error the next one opens");
    }

    /// <summary>The window put a new page in the place of one that heard nothing any more: it gets the check with hello, and
    /// each step it asks for again is the run that is there, not a second one.</summary>
    [Test]
    public static async Task ANewPageGoesOnWithTheRunningCheck()
    {
        var ui = new FakeUi();
        var h = Make(ui);
        await UseList(h);
        JsonObject Step(string key, int n, string cmd) => new() { ["args"] = Json.Arr(cmd), ["track"] = true, ["job"] = key, ["step"] = n };
        async Task<JsonObject> Run(string key, int n, string cmd) => (JsonObject)(await Ask(h, "run", Step(key, n, cmd)))["data"]!;
        static string Id(JsonObject r) => r["runId"]!.GetValue<string>();
        var kept = await Ask(h, "runs.keep", new JsonObject { ["key"] = "k1", ["online"] = true, ["job"] = new JsonObject { ["id"] = "j1", ["title"] = "Full check" } });
        Assert.True(Json.Ok(kept), Json.Text(kept));
        Environment.SetEnvironmentVariable(Fake.ModeVar, "progress");
        Environment.SetEnvironmentVariable(Fake.ArgVar, "1");
        var first = await Run("k1", 0, "crashes");
        Assert.True(first["was"] == null, "new");
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == Id(first));
        Environment.SetEnvironmentVariable(Fake.ModeVar, "cancel");
        var second = await Run("k1", 1, "records");
        await ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == Id(second));
        var third = await Run("k1", 2, "deps");
        await Task.Delay(1100);

        // the new page
        var jobs = (JsonArray)(await Ask(h, "hello"))["data"]!["jobs"]!;
        Assert.Equal(1, jobs.Count, "checks handed over");
        Assert.Equal("Full check", jobs[0]!["job"]!["title"]!.GetValue<string>(), "the check");
        Assert.True(jobs[0]!["online"]!.GetValue<bool>(), "as it was started");
        var again = new[] { await Run("k1", 0, "crashes"), await Run("k1", 1, "records"), await Run("k1", 2, "deps") };
        Assert.Equal($"{Id(first)} {Id(second)} {Id(third)}", string.Join(" ", again.Select(Id)), "the same runs");
        Assert.Equal("ended", again[0]["was"]!["state"]!.GetValue<string>(), "the first");
        var end = again[0]["was"]!["end"]!;
        Assert.Equal("1 failed something failed here", $"{end["code"]} {end["outcome"]} {end["errorLine"]}", "how it ended");
        Assert.True(end["tail"] is JsonArray { Count: > 0 }, "its last lines");
        Assert.Equal("running", again[1]["was"]!["state"]!.GetValue<string>(), "the second");
        Assert.True(again[1]["was"]!["seconds"]!.GetValue<double>() >= 1, "its time goes on");
        Assert.Equal("queued", again[2]["was"]!["state"]!.GetValue<string>(), "the third");
        Assert.True(again[2]["queued"]!.GetValue<bool>() && again[2]["waiting"] != null, "and what it waits for");
        Assert.Equal(2, ui.Events("run.started").Count, "nothing was started twice");
        Assert.False(Id(await Run("k2", 0, "saves")) == Id(first), "another check has its own runs");

        await Ask(h, "stop", new JsonObject { ["runId"] = Id(third) });
        await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == Id(third));
        Assert.Equal("stopped", (await Run("k1", 2, "deps"))["was"]!["end"]!["outcome"]!.GetValue<string>(), "stopped before it started");
        await Ask(h, "runs.keep", new JsonObject { ["key"] = "k1", ["over"] = true });
        Assert.Equal(0, ((JsonArray)(await Ask(h, "hello"))["data"]!["jobs"]!).Count, "a check that is over is not handed over");
        h.Dispose();
    }
}
