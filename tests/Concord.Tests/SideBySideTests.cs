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
