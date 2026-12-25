using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>What the parts of 0.2.3 do to each other (review seam023_1224), the window's side.</summary>
public static class Seam023HostTests
{
    /// <summary>Another program has history.json open for a moment: the checks in it are not thrown away.</summary>
    [Test]
    public static void AFileInUseDoesNotEmptyTheHistory()
    {
        var root = Temp.Dir("hist");
        JsonObject Job(string id) => new() { ["id"] = id, ["state"] = "done", ["started"] = DateTime.Now.ToString("s"), ["ended"] = DateTime.Now.ToString("s") };
        for (var i = 0; i < 20; i++) RunHistory.Remember(root, Job("j" + i));
        // a scanner or a copy program holds it for a moment: the read fails, the write waits until it is free again
        var held = new FileStream(RunHistory.PathFor(root), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var free = Task.Run(async () => { await Task.Delay(60); held.Dispose(); });
        RunHistory.Remember(root, Job("new"));
        free.Wait();
        Assert.Equal(21, RunHistory.Read(root).Count, "the 20 checks and the new one");
        // held for longer than Concord waits: the new one is not kept, the others stay
        using (new FileStream(RunHistory.PathFor(root), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(() => RunHistory.Remember(root, Job("too late")), "says so");
        Assert.Equal(21, RunHistory.Read(root).Count, "nothing is thrown away");
        // a broken file starts anew
        File.WriteAllText(RunHistory.PathFor(root), "[{");
        RunHistory.Remember(root, Job("first"));
        Assert.Equal(1, RunHistory.Read(root).Count, "a broken file");
    }
}
