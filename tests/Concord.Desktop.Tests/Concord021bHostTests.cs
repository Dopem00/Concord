using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Concord 0.2.1 quick win 5 in the host: a concord.exe that cannot start .NET, or that Windows will not start,
/// ends with a key the page has one clear line and a link for, not a bare exit code.</summary>
public static class Concord021bHostTests
{
    [Test]
    public static async Task NoDotnetIsNamed()
    {
        var env = new Dictionary<string, string?> { [Fake.ModeVar] = "nodotnet" };
        var h = new ConcordRunner(Fake.Exe).Start([], env, null, _ => { });
        var r = await h.Completion.WaitAsync(TimeSpan.FromMinutes(2));
        Assert.Equal(unchecked((int)0x80008096), r.Code, "the host status code comes through");
        Assert.Equal(Outcome.Failed, r.Outcome, "a failed run");
        Assert.Equal("dotnet", r.ErrorKey, "named by key");
        Assert.True((r.Tail ?? []).Any(l => l.Contains("install or update .NET")), "the apphost's own text stays in the tail (Technical detail)");
    }

    [Test]
    public static void HostStatusRange()
    {
        Assert.Equal("dotnet", Outcome.HostFailure(unchecked((int)0x80008083)), "hostfxr missing (no .NET at all)");
        Assert.Equal("dotnet", Outcome.HostFailure(unchecked((int)0x8000809c)), "framework too old");
        Assert.Equal<string?>(null, Outcome.HostFailure(1), "exit 1 is Concord's own");
        Assert.Equal<string?>(null, Outcome.HostFailure(-1), "-1 is not a host status");
        Assert.Equal<string?>(null, Outcome.HostFailure(unchecked((int)0xC0000005)), "a crash is not a host status");
    }

    [Test]
    public static void MissingExeIsStartFailed()
    {
        var gone = Path.Combine(Temp.Dir("gone"), "concord.exe");
        var e = Assert.Throws<BridgeError>(() => new ConcordRunner(gone).Start([], new Dictionary<string, string?>(), null, _ => { }), "a missing concord.exe");
        Assert.Equal("start-failed", e.Code, "keyed start-failed");
    }
}
