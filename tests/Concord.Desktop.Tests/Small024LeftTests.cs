using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;
using Concord.TestSupport;

namespace Concord.Desktop.Tests;

/// <summary>The window is closed during a check: the next start goes on with the steps that are missing (firstday023 F15,
/// F16: the page promised it, and only the running step finished).</summary>
public static class Small024LeftTests
{
    private const string Key = "j1|2026-12-25T01:00:00.000Z";
    private static readonly string[] Steps = ["crashes", "dlls", "which --conflicts"];

    private sealed record Window(BridgeHost Host, FakeUi Ui, string Root);

    private static async Task<JsonObject> Ask(BridgeHost h, string type, JsonObject? fields = null) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));

    private static BridgeHost Open(string settings, FakeUi ui) =>
        new(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(1) }, ui, new FakeCli());

    private static void Program(string mode, string arg = "1")
    {
        Environment.SetEnvironmentVariable(Fake.ModeVar, mode);
        Environment.SetEnvironmentVariable(Fake.ArgVar, arg);
    }

    /// <summary>A window with the check just started; no step runs yet.</summary>
    private static async Task<(Window W, string Settings)> Start(params string[] steps)
    {
        var (ui, settings) = (new FakeUi(), Path.Combine(Temp.Dir("gui"), "settings.json"));
        var h = Open(settings, ui);
        var used = await Ask(h, "workspace.use", new JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" });
        var root = used["data"]!["workspace"]!["root"]!.GetValue<string>();
        Directory.CreateDirectory(Path.Combine(root, "state"));
        await Ask(h, "runs.keep", new JsonObject { ["key"] = Key, ["online"] = true, ["job"] = new JsonObject { ["id"] = "j1", ["title"] = "Full check", ["started"] = Key[3..],
            ["steps"] = new JsonArray([.. steps.Select(s => (JsonNode)new JsonObject { ["label"] = s, ["args"] = Json.Arr(s.Split(' ')) })]) } });
        return (new Window(h, ui, root), settings);
    }

    private static async Task<JsonObject> Run(BridgeHost h, string key, int step) => (JsonObject)(await Ask(h, "run",
        new JsonObject { ["args"] = Json.Arr(Steps[step].Split(' ')), ["track"] = true, ["job"] = key, ["step"] = step }))["data"]!;

    private static string Id(JsonObject run) => run["runId"]!.GetValue<string>();
    private static Task<JsonObject> Exit(FakeUi ui, JsonObject run) => ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == Id(run));
    private static Task Started(FakeUi ui, JsonObject run) => ui.WaitFor("run.started", e => e["data"]!["runId"]!.GetValue<string>() == Id(run));

    /// <summary>The next start of the window, and the check it goes on with.</summary>
    private static async Task<(Window W, string Key, string Missing)> Again(string settings, string root)
    {
        var ui = new FakeUi();
        var h = Open(settings, ui);
        var hello = (await Ask(h, "hello"))["data"]!;
        var jobs = (JsonArray)hello["jobs"]!;
        Assert.Equal(1, jobs.Count, "the check goes on");
        Assert.True(hello["running"]!["adopted"] == null, "and its running step is not shown a second time as a check of its own");
        var job = jobs[0]!["job"]!;
        Assert.Equal("Full check", job["title"]!.GetValue<string>(), "its name");
        Assert.False(jobs[0]!["online"]!.GetValue<bool>(), "the yes to the internet was given to the window before");
        var key = jobs[0]!["key"]!.GetValue<string>();
        Assert.False(key == Key, "a check of this window");
        Assert.Equal($"{job["id"]}|{job["started"]}", key, "the page's own name for it");
        return (new Window(h, ui, root), key, string.Join(",", ((JsonArray)job["resumed"]!).Select(x => x!.GetValue<int>())));
    }

    private static async Task NoneUnwatched(BridgeHost h) =>
        Assert.Equal(0, ((JsonArray)(await Ask(h, "runs.history"))["data"]!["unwatched"]!).Count, "no line 'Ended while the window was closed' beside it");

    private static async Task Finish(Window w, string key)
    {
        await Ask(w.Host, "runs.keep", new JsonObject { ["key"] = key, ["over"] = true });
        Assert.False(File.Exists(LeftChecks.PathFor(w.Root)), "a check that is over is not gone on with");
        w.Host.Dispose();
    }

    [Test]
    public static async Task ClosedBeforeTheFirstStepStarted()
    {
        var (w, settings) = await Start(Steps);
        w.Host.Dispose();
        Program("progress");
        var (two, key, missing) = await Again(settings, w.Root);
        Assert.Equal("0,1,2", missing, "all of it is missing");
        Assert.True((await Run(two.Host, key, 0))["was"] == null, "and starts now");
        await Finish(two, key);
    }

    /// <summary>The page hears of a run only once its note is on the disk: a window closed in that moment left a program the next
    /// one did not know, and the same step was started a second time beside it.</summary>
    [Test]
    public static async Task ARunIsWrittenDownBeforeThePageHearsOfIt()
    {
        var (w, _) = await Start(Steps);
        var noted = new List<bool>();
        w.Ui.Sent = e => { if (e["event"]?.GetValue<string>() == "run.started") lock (noted) noted.Add(RunningFile.Of(w.Root, e["data"]!["runId"]!.GetValue<string>()) != null); };
        Program("progress");
        await Exit(w.Ui, await Run(w.Host, Key, 0));
        lock (noted) Assert.Equal("True", string.Join(",", noted), "running.json names it when the page is told");
        await Finish(w, Key);
    }

    [Test]
    public static async Task ClosedInEveryStepWhileItGoesOn()
    {
        for (var at = 0; at < Steps.Length; at++)
        {
            var (w, settings) = await Start(Steps);
            var files = new[] { "crashes.json", "skse-dlls.json", "conflicts.summary.json" }.Select(f => Path.Combine(w.Root, "state", f)).ToArray();
            for (var i = 0; i < at; i++)
            {
                Program("slowwrite", files[i]);
                await Exit(w.Ui, await Run(w.Host, Key, i));
            }
            Program("slowwrite", files[at]);
            var running = await Run(w.Host, Key, at);
            await Started(w.Ui, running);
            w.Host.Dispose();

            var (two, key, missing) = await Again(settings, w.Root);
            Assert.Equal(string.Join(",", Enumerable.Range(at, Steps.Length - at)), missing, $"closed in step {at}: what is missing");
            for (var i = 0; i < at; i++)
            {
                var was = (await Run(two.Host, key, i))["was"]!;
                Assert.Equal("ended ok", $"{was["state"]} {was["end"]!["outcome"]}", $"step {i} is not done again");
                Assert.True(was["end"]!["seconds"]!.GetValue<double>() >= 2, "with the time it took");
            }
            var again = await Run(two.Host, key, at);
            Assert.Equal(Id(running), Id(again), "the step that still runs is waited for");
            Assert.Equal("running", again["was"]!["state"]!.GetValue<string>(), "and shown as running");
            Assert.Equal("ok", (await Exit(two.Ui, again))["data"]!["outcome"]!.GetValue<string>(), "its result is there");
            if (at + 1 < Steps.Length)
            {
                Program("progress");
                Assert.True((await Run(two.Host, key, at + 1))["was"] == null, "the next one starts");
            }
            await NoneUnwatched(two.Host);
            await Finish(two, key);
        }
    }

    /// <summary>One step that is not known there, and the whole check is not gone on with.</summary>
    [Test]
    public static void EveryStepTheWindowNamesCanGoOn()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Concord.Desktop", "web", "js", "core", "util.js"))) dir = dir.Parent;
        var js = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Concord.Desktop", "web", "js", "core", "util.js"));
        var at = js.IndexOf("C.STEP_LABEL = {", StringComparison.Ordinal);
        var ids = System.Text.RegularExpressions.Regex.Matches(js[at..js.IndexOf("};", at, StringComparison.Ordinal)], @"[{,]\s*""?([a-z-]+)""?: """).Select(m => m.Groups[1].Value).ToList();
        Assert.True(ids.Contains("lost") && ids.Count > 12, $"{ids.Count} steps read");
        var root = Temp.Dir("steps");
        foreach (var id in ids)
        {
            var args = new JsonArray([.. (id == "conflicts" ? "which --conflicts" : id.Replace('-', ' ')).Split(' ').Select(a => (JsonNode)a)]);
            Assert.True(LeftChecks.Keep(root, "k", new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["args"] = args }) }, null), id);
        }
    }

    [Test]
    public static async Task AStepThatFinishedWhileTheWindowWasClosedIsDone()
    {
        var (w, settings) = await Start(Steps);
        var file = Path.Combine(w.Root, "state", "crashes.json");
        Program("slowwrite", file);
        var first = await Run(w.Host, Key, 0);
        await Started(w.Ui, first);
        w.Host.Dispose();
        for (var i = 0; i < 100 && !File.Exists(file); i++) await Task.Delay(100);
        await Task.Delay(1000);
        var (two, key, missing) = await Again(settings, w.Root);
        Assert.Equal("1,2", missing, "the others are missing");
        Assert.Equal("ok", (await Run(two.Host, key, 0))["was"]!["end"]!["outcome"]!.GetValue<string>(), "it is done");
        await NoneUnwatched(two.Host);
        two.Host.Dispose();
        // closed once more before anything started
        var (three, last, still) = await Again(settings, w.Root);
        Assert.Equal("1,2", still, "the same after another start");
        await Finish(three, last);
    }

    [Test]
    public static async Task AStepWithoutAResultIsNotDone()
    {
        var (w, settings) = await Start(Steps);
        // an old result is none of this step's
        File.WriteAllText(Path.Combine(w.Root, "state", "crashes.json"), "{}");
        await Task.Delay(50);
        Program("slowwrite", Path.Combine(Temp.Dir("else"), "x"));
        var first = await Run(w.Host, Key, 0);
        await Started(w.Ui, first);
        w.Host.Dispose();
        var (two, key, missing) = await Again(settings, w.Root);
        Assert.Equal("0,1,2", missing, "all of it");
        var end = (await Exit(two.Ui, await Run(two.Host, key, 0)))["data"]!;
        Assert.Equal("again", end["errorKey"]?.GetValue<string>(), "it ended with nothing to show: the page asks for it once more");
        var second = await Run(two.Host, key, 0);
        Assert.True(second["was"] == null, "it starts anew");
        await Started(two.Ui, second);
        two.Host.Dispose();
        for (var i = 0; i < 100 && RunningFile.Of(w.Root, Id(second)) is { } r && RunningFile.IsAlive(r); i++) await Task.Delay(100);
        // twice nothing: a step that takes the PC down must not start by itself at every start
        var (three, last, still) = await Again(settings, w.Root);
        Assert.Equal("0,1,2", still, "nothing of it is done");
        end = (await Run(three.Host, last, 0))["was"]!["end"]!;
        Assert.Equal("failed", end["outcome"]!.GetValue<string>(), "it waits for the person");
        Assert.True(end["errorLine"]!.GetValue<string>().Contains("Press Try again"), "in plain words");
        Assert.Equal("started-twice", end["errorKey"]?.GetValue<string>(), "and not as a word about houseCARL");
        await Finish(three, last);
    }

    /// <summary>The same step ends without a result in one window after the other (no save yet): it never took the PC down,
    /// so it is not "started twice".</summary>
    [Test]
    public static async Task AStepThatFailsInFrontOfTheWindowIsNoTry()
    {
        var (w, settings) = await Start(Steps);
        var key = Key;
        for (var i = 1; i < 5; i++)
        {
            Program("nosaves");
            var run = await Run(w.Host, key, 0);
            Assert.True(run["was"] == null, $"window {i}: it starts");
            Assert.Equal("failed", (await Exit(w.Ui, run))["data"]!["outcome"]!.GetValue<string>(), "and fails");
            w.Host.Dispose();
            (w, key, var missing) = await Again(settings, w.Root);
            Assert.Equal("0,1,2", missing, "not done");
        }
        await Finish(w, key);
    }

    /// <summary>A check with its first step done, and its window closed.</summary>
    private static async Task<(string Root, string Settings, string Instance)> FirstStepDone()
    {
        var (w, settings) = await Start(Steps);
        Program("slowwrite", Path.Combine(w.Root, "state", "crashes.json"));
        await Exit(w.Ui, await Run(w.Host, Key, 0));
        w.Host.Dispose();
        Program("progress");
        return (w.Root, settings, WindowSettings.Load(settings).Workspace!.Instance);
    }

    [Test]
    public static async Task AListThatChangedIsReadFromTheStart()
    {
        var (root, settings, instance) = await FirstStepDone();
        File.WriteAllText(Fence.Own(instance, Path.Combine(instance, "profiles", "Main", "modlist.txt")), "+A new mod\r\n");
        var (two, key, missing) = await Again(settings, root);
        Assert.Equal("0,1,2", missing, "what was read is about the list before");
        Assert.True((await Run(two.Host, key, 0))["was"] == null, "so it is read again");
        await Finish(two, key);
    }

    /// <summary>A step tried twice waits for the person, but not when the list is another one now.</summary>
    [Test]
    public static async Task AStepTriedTwiceStartsAgainForAChangedList()
    {
        var (root, settings, instance) = await FirstStepDone();
        var c = LeftChecks.Read(root).Single();
        LeftChecks.Replace(root, c.Key, c with { Steps = [.. c.Steps.Select((s, i) => i == 1 ? s with { Tries = LeftChecks.TriesAlone } : s)] });
        File.WriteAllText(Fence.Own(instance, Path.Combine(instance, "profiles", "Main", "modlist.txt")), "+A new mod\r\n");
        var (two, key, missing) = await Again(settings, root);
        Assert.Equal("0,1,2", missing, "from the start");
        Assert.True((await Run(two.Host, key, 1))["was"] == null, "the tries were about the list before");
        await Finish(two, key);
    }

    [Test]
    public static async Task ACheckOfAnotherDayIsMadeFromTheStart()
    {
        var (root, settings, _) = await FirstStepDone();
        var c = LeftChecks.Read(root).Single();
        LeftChecks.Replace(root, c.Key, c with { Steps = [.. c.Steps.Select(s => s with { Started = s.Started?.AddHours(-13) })] });
        var (two, key, missing) = await Again(settings, root);
        Assert.Equal("0,1,2", missing, "13 hours old");
        await Finish(two, key);
    }

    [Test]
    public static async Task TheCheckOfAWindowThatIsStillOpenIsNotTaken()
    {
        var (root, settings, _) = await FirstStepDone();
        using (var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/k") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true })!)
            try
            {
                var c = LeftChecks.Read(root).Single();
                LeftChecks.Replace(root, c.Key, c with { Owner = LeftChecks.OwnerOf(other) });
                var h = Open(settings, new FakeUi());
                Assert.Equal(0, ((JsonArray)(await Ask(h, "hello"))["data"]!["jobs"]!).Count, "two windows do not drive one check");
                h.Dispose();
                Assert.Equal(c.Key, LeftChecks.Read(root).Single().Key, "and its note stays as it was");
            }
            finally { other.Kill(); other.WaitForExit(); }
        var (two, key, _) = await Again(settings, root);
        await Finish(two, key);
    }

    [Test]
    public static async Task ACheckThatWasStoppedDoesNotComeBack()
    {
        var (w, settings) = await Start(Steps);
        Program("cancel");
        var run = await Run(w.Host, Key, 0);
        await Started(w.Ui, run);
        await Ask(w.Host, "stop", new JsonObject { ["runId"] = Id(run) });
        // the page had no time to say that the check is over
        w.Host.Dispose();
        var h = Open(settings, new FakeUi());
        Assert.Equal(0, ((JsonArray)(await Ask(h, "hello"))["data"]!["jobs"]!).Count, "stopped is stopped");
        h.Dispose();
    }

    [Test]
    public static async Task ADamagedNoteDoesNotKeepTheWindowFromOpening()
    {
        foreach (var text in new[] { "[null]", "[{}]", """[{"Key":"a","Job":{},"Steps":null}]""", """[{"Key":"a","Job":{},"Steps":[null]}]""", "{}", "[", "" })
        {
            var (w, settings) = await Start(Steps);
            w.Host.Dispose();
            File.WriteAllText(Fence.Own(w.Root, LeftChecks.PathFor(w.Root)), text);
            var h = Open(settings, new FakeUi());
            Assert.Equal(0, ((JsonArray)(await Ask(h, "hello"))["data"]!["jobs"]!).Count, text);
            h.Dispose();
        }
    }

    [Test]
    public static async Task ANexusLookupWithoutAnAnswerIsNotDone()
    {
        var (w, _) = await Start("nexus", "loot");
        var file = Fence.Own(w.Root, Path.Combine(w.Root, "state", "nexus.json"));
        var step = new LeftChecks.Step(["nexus"], "r", DateTime.UtcNow.AddMinutes(-1), false, 0);
        File.WriteAllText(file, """{"taken":"2026-12-20T10:00:00","no_answer":"2026-12-25T01:00:00"}""");
        Assert.True(LeftChecks.Made(w.Root, step) == null, "the note that Nexus did not answer is no result");
        File.WriteAllText(file, """{"taken":"2026-12-25T01:00:00","no_answer":null}""");
        Assert.True(LeftChecks.Made(w.Root, step) != null, "an answer is");
        w.Host.Dispose();
    }

    [Test]
    public static async Task ThePageIsToldWhetherACheckWouldGoOn()
    {
        foreach (var (step, kept) in new[] { ("updates plan --refresh", true), ("logs check", true), ("saves Save12", false) })
        {
            var (w, _) = await Start("crashes");
            var said = await Ask(w.Host, "runs.keep", new JsonObject { ["key"] = "j2|x", ["job"] = new JsonObject { ["id"] = "j2", ["steps"] = new JsonArray(new JsonObject { ["args"] = Json.Arr(step.Split(' ')) }) } });
            Assert.Equal(kept, said["data"]!["kept"]!.GetValue<bool>(), step);
            w.Host.Dispose();
        }
    }

    [Test]
    public static async Task StopReachesTheStepTheClosedWindowStarted()
    {
        var (w, settings) = await Start(Steps);
        Program("cancel");
        await Started(w.Ui, await Run(w.Host, Key, 0));
        w.Host.Dispose();
        var (two, key, _) = await Again(settings, w.Root);
        var again = await Run(two.Host, key, 0);
        await Ask(two.Host, "stop", new JsonObject { ["runId"] = Id(again) });
        Assert.Equal("stopped", (await Exit(two.Ui, again))["data"]!["outcome"]!.GetValue<string>(), "stopped, not failed");
        await Finish(two, key);
    }

    [Test]
    public static async Task OnlyChecksThatJustReadAreGoneOnWith()
    {
        foreach (var step in new[] { "saves Save12", "mo2 deploy", "tools get housecarl", "which --conflicts --all" })
        {
            var (w, settings) = await Start("crashes", step);
            Assert.False(File.Exists(LeftChecks.PathFor(w.Root)), step);
            w.Host.Dispose();
            var h = Open(settings, new FakeUi());
            Assert.Equal(0, ((JsonArray)(await Ask(h, "hello"))["data"]!["jobs"]!).Count, step);
            h.Dispose();
        }
    }
}
