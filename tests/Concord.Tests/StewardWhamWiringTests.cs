using Concord.Core.Steward.Wham;

namespace Concord.Tests;

/// <summary>stewardwham1221: `concord patches wham` in the command table (routed before a workspace is opened), its
/// help, no workspace lock, and WHAM in `concord tools`.</summary>
public static class StewardWhamWiringTests
{
    static (int Code, string Text) Run(params string[] args)
    {
        var (o, e) = (Console.Out, Console.Error);
        var sw = new StringWriter();
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    [Test]
    public static void HelpListsWhamAndItRunsWithoutAWorkspace()
    {
        var (code, text) = Run("help", "patches");
        Assert.Equal(0, code, text);
        foreach (var a in new[] { "patches local", "patches wham", "search-files", "dependents", "candidate pages, not patches" })
            Assert.Contains(a, text, "help names " + a);
        Assert.False(Concord.Cli.Program.Writes(["patches", "wham", "search-files"]), "no workspace lock: it writes one new file");
        var before = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        var noWorkspace = Path.Combine(Path.GetTempPath(), "concord-no-such-workspace-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        try
        {
            (code, text) = Run("patches", "wham", "dependents", "9101", "--out", Path.Combine(noWorkspace, "d.json"));
            Assert.Equal(2, code, text);
            Assert.Contains("Nexus was not asked", text, "the offline refusal (no saved answer), not a workspace error");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_OFFLINE", before); }
        Assert.False(Directory.Exists(noWorkspace), "nothing written");
    }

    [Test]
    public static void WhamIsAKnownToolThatToolsSetRemembers()
    {
        var tool = Concord.Core.Setup.ToolFinder.Get("wham");
        Assert.Equal(Wham.Program, tool.Program, "program file");
        Assert.Contains("cecell/wham-nexus-api-tool", tool.Page, "where to get it");
        var dir = Directory.CreateTempSubdirectory("concord-wham-tool-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, Wham.Program), "synthetic; never launched");
            var (code, text) = Run("tools", "set", "wham", dir);
            Assert.Equal(0, code, text);
            Assert.Equal(Path.Combine(dir, Wham.Program), Wham.Locate(null, () => null).Path, "the remembered path is used");
            (code, text) = Run("tools", "list");
            Assert.Contains("wham", text, "listed");
            Assert.Contains(Path.Combine(dir, Wham.Program), text, "with where it was found");
        }
        finally
        {
            Concord.Core.Setup.ToolFinder.Forget("wham");
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
