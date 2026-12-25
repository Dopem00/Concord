using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Checks beside each other (checkspeed_1223): the plugin check and the quick checks hold the workspace lock
/// shared, a writer holds it alone, and a small PC runs one after another.</summary>
public static class SideBySideTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(50);

    private static bool Busy(Func<IDisposable> take)
    {
        try { take().Dispose(); return false; }
        catch (IOException) { return true; }
    }

    [Test]
    public static void The_plugin_check_and_a_quick_check_hold_the_workspace_together_and_a_writer_waits_for_both()
    {
        var ws = Path.Combine(Path.GetTempPath(), "concord-sbs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ws);
        try
        {
            var plugins = WorkspaceLock.AcquireShared(ws, WorkspaceLock.PluginCheckLock, Soon, null, "concord hccheck (pid 11, since 10:00:00)");
            Assert.True(WorkspaceLock.Held(ws), "one check alone counts as held");
            Assert.Equal("concord hccheck (pid 11, since 10:00:00)", WorkspaceLock.Holder(ws), "named");
            var quick = WorkspaceLock.AcquireShared(ws, WorkspaceLock.QuickCheckLock, Soon, null, "concord dlls (pid 12, since 10:00:05)");
            Assert.Equal("concord hccheck (pid 11, since 10:00:00) and concord dlls (pid 12, since 10:00:05)", WorkspaceLock.Holder(ws), "both named");
            Assert.True(Busy(() => WorkspaceLock.AcquireShared(ws, WorkspaceLock.PluginCheckLock, Soon)), "a second plugin check waits");
            Assert.True(Busy(() => WorkspaceLock.AcquireShared(ws, WorkspaceLock.QuickCheckLock, Soon)), "a second quick check waits");
            var said = new List<string>();
            Assert.True(Busy(() => WorkspaceLock.Acquire(ws, Soon, said.Add)), "a writer waits");
            Assert.Contains("concord hccheck (pid 11", said.FirstOrDefault() ?? "", "and says for whom");
            plugins.Dispose();
            Assert.True(Busy(() => WorkspaceLock.Acquire(ws, Soon)), "still waits for the quick one");
            quick.Dispose();
            Assert.False(WorkspaceLock.Held(ws), "released");
            using (WorkspaceLock.Acquire(ws, Soon, null, "concord extract (pid 13, since 10:01:00)"))
            {
                Assert.True(Busy(() => WorkspaceLock.AcquireShared(ws, WorkspaceLock.PluginCheckLock, Soon)), "a check waits for a writer");
                Assert.False(File.Exists(Path.Combine(ws, "state", WorkspaceLock.PluginCheckLock)) && Busy(() => WorkspaceLock.Acquire(ws, Soon, null, null, WorkspaceLock.PluginCheckLock)),
                    "and gives its own lock back when it gives up");
                Assert.Equal("concord extract (pid 13, since 10:01:00)", WorkspaceLock.Holder(ws), "the writer is named, not the last check");
            }
        }
        finally { Directory.Delete(ws, true); }
    }

    [Test]
    public static void Only_the_checks_that_write_their_own_report_share_the_lock()
    {
        Assert.Equal(WorkspaceLock.PluginCheckLock, Concord.Cli.Program.OwnCheckLock(["hccheck", "--force"]), "the plugin check");
        foreach (var quick in new[] { "deps", "dlls", "loot" }) Assert.Equal(WorkspaceLock.QuickCheckLock, Concord.Cli.Program.OwnCheckLock([quick]), quick);
        foreach (var alone in new[] { "extract", "records", "sheet", "inventory", "map", "fixit", "health" })
            Assert.True(Concord.Cli.Program.OwnCheckLock([alone]) == null, alone + " holds the workspace alone");
    }

    /// <summary>Lead note 25 Dec: "concord itm --workspace W undo PLUGIN" did not wait for another Concord that was writing,
    /// because the lock went by the second word typed, and that was "--workspace".</summary>
    [Test]
    public static void An_option_before_the_action_does_not_change_who_waits()
    {
        var wrong = new List<string>();
        var actions = Concord.Cli.Program.Subcommands.SelectMany(kv => kv.Value.Select(v => (kv.Key, v)))
            .Concat([("ledger", "record"), ("ledger", "import"), ("ledger", "mark-good"), ("ledger", "repair"), ("ledger", "since-good"), ("crashes", "verdict"),
                ("upstream", "show"), ("papyrus", "lint"), ("nexus", "find-file"), ("nexus", "dependents"), ("live", "status"), ("live", "apply"), ("saves", "clean"), ("saves", "list")]);
        foreach (var (command, action) in actions)
            foreach (var last in new string[][] { [], ["--apply"], ["--yes"], ["--dry-run"] })
            {
                string[] plain = [command, action, "x", "--workspace", "W", "--json", .. last], first = [command, "--workspace", "W", "--json", action, "x", .. last];
                if (Concord.Cli.Program.Writes(plain) != Concord.Cli.Program.Writes(first)) wrong.Add("lock: " + string.Join(" ", first));
                if (Concord.Cli.Program.LeavesFiles(plain) != Concord.Cli.Program.LeavesFiles(first)) wrong.Add("workspace: " + string.Join(" ", first));
            }
        Assert.True(wrong.Count == 0, $"{wrong.Count} differ: {string.Join("; ", wrong.Take(12))}");
        Assert.True(Concord.Cli.Program.ActionFirst(["patches", "--pair", "A.esp", "undo.esp"]) is ["patches", "--pair", ..], "a word that is no action stays where it is");
        Assert.True(Concord.Cli.Program.ActionFirst(["itm", "--plugin", "undo", "status"]) is ["itm", "status", "--plugin", "undo"], "an option's value is no action");
        Assert.True(Concord.Cli.Program.ActionFirst(["bisect", "--good", "objects"]) is ["bisect", "objects", "--good"], "--good is a switch of bisect objects");
        Assert.True(Concord.Cli.Program.ActionFirst(["bisect", "--good", "A.esp", "objects"]) is ["bisect", "objects", "--good", "A.esp"], "and has a value elsewhere");
        Assert.True(Concord.Cli.Program.ActionFirst(["nexus", "--use-wham-exe", "find-file", "X.esp"]) is ["nexus", "find-file", ..], "a bare option takes no word");
        Assert.Equal("write|OURS.esp|NEW.esp", string.Join("|", Concord.Cli.Program.Positional(["write", "--in-place", "OURS.esp", "--allow-overwrite", "NEW.esp"])), "nor here");
    }

    /// <summary>concord_patches has no apply: an AI app sees the preview of a refresh or an undo, and its text says who does the rest.</summary>
    [Test]
    public static void An_AI_app_only_looks_at_a_refresh_of_the_patches()
    {
        foreach (var words in new[] { new[] { "refresh", "--apply" }, ["undo", "20261225-1", "--apply"], ["refresh", "--APPLY=1"] })
            Assert.Contains("not taken here", Concord.Cli.McpServer.OptionText(new System.Text.Json.Nodes.JsonObject
                { ["args"] = new System.Text.Json.Nodes.JsonArray([.. words.Select(x => (System.Text.Json.Nodes.JsonNode)x)]) }) ?? "", string.Join(" ", words));
    }

    /// <summary>What the AI app's user is asked names the plugin the command writes, not an option in front of it.</summary>
    [Test]
    public static void The_question_names_the_plugin_behind_the_options()
    {
        static string Asks(string command, params string[] args) => Concord.Cli.McpServer.OutsideWrite(command, new System.Text.Json.Nodes.JsonObject
            { ["apply"] = true, ["args"] = new System.Text.Json.Nodes.JsonArray([.. args.Select(x => (System.Text.Json.Nodes.JsonNode)x)]) })!;
        Assert.Contains("REWRITE the plugin OURS.esp IN PLACE", Asks("plugin", "write", "--in-place", "OURS.esp", "NEW.esp"), "in place");
        Assert.Contains("patch plugin for OURS.esp into", Asks("plugin", "write", "--old", "A.esp", "OURS.esp", "NEW.esp"), "a new patch");
        Assert.Contains("UNDO the plugin update 20261225-1:", Asks("plugin", "undo", "--json", "20261225-1"), "undo");
        Assert.Contains("UNDO the patch 20261225-2 and every write before it", Asks("clashes_fix", "undo", "--all", "20261225-2"), "undo of a choice");
    }

    [Test]
    public static void A_command_with_its_options_first_waits_for_a_slow_writer()
    {
        using var s = new Sandbox();
        var wait = Concord.Cli.Program.LockWait;
        try
        {
            string[][] writers = [["itm", "--workspace", s.Ws, "undo", "A.esp"], ["ignore", "--workspace", s.Ws, "add", "A Mod"], ["clashes", "--workspace", s.Ws, "--yes", "fix"],
                ["mo2", "--apply", "--workspace", s.Ws, "undo", "1"], ["ledger", "--workspace", s.Ws, "mark-good"]];
            Concord.Cli.Program.LockWait = TimeSpan.FromMilliseconds(300);
            using (WorkspaceLock.Acquire(s.Ws, who: "concord extract (pid 1, since 09:00:00)"))
                foreach (var w in writers)
                {
                    var (code, text) = s.Run(w);
                    Assert.Equal(Concord.Cli.Program.ExitCodes.Busy, code, string.Join(" ", w) + ": " + text);
                }
            // and it does its work once the other one is through
            Concord.Cli.Program.LockWait = TimeSpan.FromSeconds(30);
            using var holds = new ManualResetEventSlim();
            var ended = DateTime.MaxValue;
            var slow = Task.Run(() =>
            {
                using var held = WorkspaceLock.Acquire(s.Ws, who: "concord extract (pid 1, since 09:00:00)");
                holds.Set();
                Thread.Sleep(1500);
                ended = DateTime.UtcNow;
            });
            holds.Wait();
            var (done, said) = s.Run("ignore", "--workspace", s.Ws, "add", "--force", "A Mod");
            var after = DateTime.UtcNow;
            slow.Wait();
            Assert.Equal(0, done, said);
            Assert.True(after >= ended, "it waited for the writer");
        }
        finally { Concord.Cli.Program.LockWait = wait; }
    }

    [Test]
    public static void A_cancel_file_can_name_two_runs()
    {
        var f = Path.Combine(Path.GetTempPath(), "concord-cancel-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(f, "pid 11\npid 12\nasked 2026-12-23T10:00:00\n");
            Assert.True(Concord.Core.Util.Cancel.ForThisProcess(f, 11), "the first");
            Assert.True(Concord.Core.Util.Cancel.ForThisProcess(f, 12), "the second");
            Assert.False(Concord.Core.Util.Cancel.ForThisProcess(f, 1), "no other");
        }
        finally { File.Delete(f); }
    }

    [Test]
    public static void A_small_PC_has_4_cores_or_16_GB_or_less()
    {
        Assert.True(SmallPc.Is(4, 64L << 30), "4 cores");
        Assert.True(SmallPc.Is(16, 16L << 30), "16 GB");
        Assert.False(SmallPc.Is(6, 24L << 30), "6 cores, 24 GB");
        Assert.False(SmallPc.Is(16, 32L << 30), "16 cores, 32 GB");
    }
}
