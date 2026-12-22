using System.Text.Json.Nodes;
using Concord.Cli;

namespace Concord.Tests;

/// <summary>stewardpatchsearch1221: `concord patches search | candidates` in the command table (routed before patches
/// opens a workspace), its help, and no workspace lock.</summary>
public static class StewardPatchSearchWiringTests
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
    public static void HelpNamesSearchAndCandidatesAndTheyTakeNoLock()
    {
        var (code, text) = Run("help", "patches");
        Assert.Equal(0, code, text);
        foreach (var a in new[] { "patches search", "patches candidates build", "candidate, not a fix", "patches local" }) Assert.Contains(a, text, "help names " + a);
        Assert.False(Concord.Cli.Program.Writes(["patches", "search"]), "new evidence folders only: no workspace lock");
        Assert.False(Concord.Cli.Program.Writes(["patches", "candidates", "build"]), "new record files only: no workspace lock");
    }

    [Test]
    public static void SearchAndCandidatesRunThroughTheCommandTableWithoutAWorkspace()
    {
        var root = Path.Combine(Path.GetTempPath(), "concord-steward-psw-" + Guid.NewGuid().ToString("N"));
        try
        {
            var outDir = Path.Combine(root, "search");
            var (code, text) = Run("patches", "search", "--pair", "Alpha.esp=9101=Alpha", "--pair", "Beta.esp=9102=Beta", "--offline",
                "--store", Path.Combine(root, "catalogue"), "--out", outDir);
            Assert.Equal(0, code, text);
            Assert.Contains("\"absenceClaimable\":false", text, "nothing held: absence not claimable");
            var rec = Path.Combine(root, "candidates.json");
            (code, text) = Run("patches", "candidates", "build", "--search", Path.Combine(outDir, "patch-search.json"), "--out", rec);
            Assert.Equal(0, code, text);
            (code, text) = Run("patches", "candidates", "check", rec);
            Assert.Equal(0, code, text);
            var doc = JsonNode.Parse(File.ReadAllText(rec))!;
            Assert.False(doc["pairs"]![0]!["absence"]!["claimable"]!.GetValue<bool>(), "pages not held are unread sources");
            (code, text) = Run("patches", "search", "--pair", "Alpha.esp=9101=Alpha");
            Assert.Equal(2, code, text);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
