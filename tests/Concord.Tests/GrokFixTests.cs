using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.HouseCarl;
using Concord.Core.Map;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Grok's 18 Dec reviews applied (lane concordgrokfix1219): background jobs say their results are not ready and
/// guard the workspace they write, a cancel says what may be half-written, the houseCARL binding fails closed, settings set
/// stays in staging\settings-set, which --out stays in the workspace. The approval token: McpGroupsTests; the b3 fixes:
/// OpsToolsTests.</summary>
public static class GrokFixTests
{
    private static void Refused(Func<object?> act, string what)
    {
        try { act(); }
        catch (InvalidOperationException) { return; }
        Assert.True(false, what);
    }

    /// <summary>A job that runs ~30 s and ignores its arguments (a batch file), so its command line can be any Concord one.</summary>
    private static McpServer.Job SlowJob(string dir, params string[] cmd)
    {
        var slow = Path.Combine(dir, "slow.cmd");
        File.WriteAllText(slow, "@ping -n 30 127.0.0.1 >nul\r\n");
        return McpServer.StartJob(cmd[0], "concord_" + cmd[0], cmd, exe: slow);
    }

    [Test]
    public static void Jobs_say_not_ready_and_guard_the_workspace_they_write()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-").FullName;
        var ws = Path.Combine(dir, "ws");
        Directory.CreateDirectory(ws);
        McpServer.Job? extract = null, records = null;
        try
        {
            extract = SlowJob(dir, "extract", "--workspace", ws);
            var started = McpServer.StartedText(extract, null);
            Assert.Contains("NOT ready yet", started, "the first answer says the results are not ready");
            Assert.Contains($"action=jobs id={extract.Id} wait=", started, "and how to wait for them");

            McpServer.Call Call(string tool, JsonObject args) => McpServer.Prepare(tool, args).Call!;
            var which = Call("concord_look", new JsonObject { ["action"] = "which", ["paths"] = new JsonArray("a.esp"), ["workspace"] = ws });
            var (refusal, _) = McpServer.JobConflict(which, which.Cmd!);
            Assert.Contains($"job {extract.Id} (extract) is still writing this workspace; wait for it", refusal ?? "", "a read during extract is refused");
            var elsewhere = Call("concord_look", new JsonObject { ["action"] = "which", ["paths"] = new JsonArray("a.esp"), ["workspace"] = ws + "-other" });
            Assert.True(McpServer.JobConflict(elsewhere, elsewhere.Cmd!) == (null, null), "another workspace is free");
            var second = Call("concord_scan", new JsonObject { ["action"] = "records", ["workspace"] = ws });
            var (r2, wait) = McpServer.JobConflict(second, second.Cmd!);
            Assert.True(r2 == null && wait!.Contains("this job waits for it first"), "a second job says it waits for the lock");
            Assert.Contains("waits for it first", McpServer.StartedText(extract, wait), "in its first answer");
            var deps = Call("concord_scan", new JsonObject { ["action"] = "deps", ["background"] = false, ["workspace"] = ws });
            Assert.Contains("ran after it", McpServer.JobConflict(deps, deps.Cmd!).Note ?? "", "a write says it waited");

            McpServer.CancelAction(new JsonObject { ["id"] = extract.Id });
            extract.Done.Task.Wait(TimeSpan.FromSeconds(20));
            records = SlowJob(dir, "records", "--workspace", ws);
            var (r3, note) = McpServer.JobConflict(which, which.Cmd!);
            Assert.True(r3 == null && note!.Contains("data before it ends"), "a read beside records answers, with a note (the documented flow)");

            var cancelled = McpServer.CancelAction(new JsonObject { ["id"] = records.Id }).Text;
            Assert.Contains("half-written", cancelled, "a cancel says what may be half-written");
            Assert.False(cancelled.Contains("did not happen"), "and no longer promises nothing changed");
            records.Done.Task.Wait(TimeSpan.FromSeconds(20));
            Assert.True(McpServer.RunningOn(ws).Count == 0, "no job runs on it now");
        }
        finally
        {
            foreach (var j in new[] { extract, records }) if (j is { Ended: null }) { j.Cancel.Cancel(); j.Done.Task.Wait(TimeSpan.FromSeconds(20)); }
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public static void HouseCarl_binding_fails_closed_and_says_what_it_proved()
    {
        Assert.Contains("unknown", HouseCarlClient.StatusFailed("timed out"), "a failed status refuses: the list is unknown");
        Assert.Equal("checked", HouseCarlClient.BindingState("load order status — profile 'Main'\ninstance: C:\\MO2\n"), "both read");
        Assert.True(HouseCarlClient.BindingState("profile 'Main'").StartsWith("profile only"), "profile only");
        Assert.True(HouseCarlClient.BindingState("Instance = C:\\MO2\nprofile \"Main\"").StartsWith("not checked"), "a changed format is not checked");
        Assert.Null(HouseCarlClient.StatusInstance("Instance = C:\\MO2"), "and names no instance (recorded as unknown, not the workspace's)");
        Assert.True(HouseCarlClient.ProfileFileBusy("error: the MO2 profile file 'plugins.txt' is held open by another process right now, so the load " +
            "order could not be read (MO2 holds these while it re-sorts). Nothing was changed; run this again in a moment."), "MO2 re-sorting is asked again (smoke 19 Dec)");
        Assert.False(HouseCarlClient.ProfileFileBusy("error: plugin X has a missing master"), "another error is not");
        var src = new RecordsSource("Main", "2026-12-19T09:00:00", 3, null, "not checked: x");
        Assert.True(src.Instance == null && src.Binding!.StartsWith("not checked"), "records-source.json keeps unknown as unknown");
    }

    [Test]
    public static void HouseCarl_binding_check_is_kept_across_runs_until_something_it_depends_on_changes()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-").FullName;
        var before = HouseCarlClient.BindingCacheFile;
        try
        {
            HouseCarlClient.BindingCacheFile = Path.Combine(dir, "binding.json");
            var server = Path.Combine(dir, "server");
            var inst = Path.Combine(dir, "mo2");
            Directory.CreateDirectory(server);
            Directory.CreateDirectory(inst);
            var exe = Path.Combine(server, "housecarl-mcp.exe");
            File.WriteAllText(exe, "x");
            File.WriteAllText(Path.Combine(server, "houseCARL.user.json"), "{\"instance\":\"a\"}");
            File.WriteAllText(Path.Combine(inst, "ModOrganizer.ini"), "selected_profile=Main");
            var key = HouseCarlClient.BindingCacheKey(exe, (inst, "Main"))!;
            Assert.Null(HouseCarlClient.CachedBinding(key), "nothing stored yet");
            File.WriteAllText(HouseCarlClient.BindingCacheFile,
                new JsonObject { [key] = new JsonObject { ["instance"] = inst, ["binding"] = "checked", ["at"] = DateTime.Now.ToString("s") } }.ToJsonString());
            Assert.Equal("checked", HouseCarlClient.CachedBinding(key)?.Binding, "a passed check is reused");
            Assert.True(HouseCarlClient.BindingCacheKey(exe, (inst, "Other")) != key, "another profile is another check");
            File.WriteAllText(Path.Combine(server, "houseCARL.user.json"), "{\"instance\":\"b-changed\"}");
            Assert.True(HouseCarlClient.BindingCacheKey(exe, (inst, "Main")) != key, "houseCARL's settings changed: checked again");
            File.WriteAllText(HouseCarlClient.BindingCacheFile,
                new JsonObject { [key] = new JsonObject { ["binding"] = "checked", ["at"] = DateTime.Now.AddDays(-1).ToString("s") } }.ToJsonString());
            Assert.Null(HouseCarlClient.CachedBinding(key), "an old check is not reused");
        }
        finally { HouseCarlClient.BindingCacheFile = before; Directory.Delete(dir, true); }
    }

    [Test]
    public static void Settings_set_into_stays_in_its_folder()
    {
        var staging = Directory.CreateTempSubdirectory("concord-test-").FullName;
        try
        {
            var root = Path.Combine(staging, "settings-set");
            foreach (var bad in new[] { "..", ".", " . ", "...", "" })
                Refused(() => SettingsStage.FolderFor(staging, bad), $"into='{bad}' is refused");
            Assert.Equal(Path.Combine(root, "My Patch"), SettingsStage.FolderFor(staging, "My Patch"), "a name is a folder in settings-set");
            Assert.Equal(root, Path.GetDirectoryName(SettingsStage.FolderFor(staging, "../../x")), "separators never climb out");
            Assert.Equal(Path.Combine(root, SettingsStage.DefaultFolder), SettingsStage.FolderFor(staging, null), "the default");
        }
        finally { Directory.Delete(staging, true); }
    }

    [Test]
    public static void Which_out_stays_in_the_workspace()
    {
        using var s = new Sandbox();
        var ws = Workspace.Open(s.Ws);
        Assert.Equal(Path.Combine(ws.StateDir, "w.jsonl"), Concord.Cli.Program.InWorkspace(ws, "w.jsonl"), "a relative name goes to state\\");
        Assert.Equal(Path.Combine(ws.Root, "x", "w.jsonl"), Concord.Cli.Program.InWorkspace(ws, Path.Combine(ws.Root, "x", "w.jsonl")), "a path in the workspace");
        Refused(() => Concord.Cli.Program.InWorkspace(ws, Path.Combine(s.Root, "elsewhere.jsonl")), "outside it is refused");
        Refused(() => Concord.Cli.Program.InWorkspace(ws, @"..\..\escape.jsonl"), "so is a climb out");
        Assert.Null(Concord.Cli.Program.InWorkspace(ws, null), "no --out: the default");
    }
}
