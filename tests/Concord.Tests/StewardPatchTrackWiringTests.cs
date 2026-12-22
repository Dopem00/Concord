using System.Text.Json.Nodes;

namespace Concord.Tests;

/// <summary>stewardtrack1221: `concord patches facts | track | plan | next | capture | import | compare | review | stash |
/// order` in the command table (routed before patches opens a workspace), its help, and no workspace lock.</summary>
public static class StewardPatchTrackWiringTests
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
    public static void HelpNamesPatchTrackingAndItTakesNoLock()
    {
        var (code, text) = Run("help", "patches");
        Assert.Equal(0, code, text);
        foreach (var a in new[] { "patches track", "patches capture", "patches compare", "patches review", "patches stash", "patches order",
                     "patches local", "patches search", "Piranha91" })
            Assert.Contains(a, text, "help names " + a);
        foreach (var verb in new[] { "track", "capture", "compare", "review", "stash", "order", "facts" })
            Assert.False(Concord.Cli.Program.Writes(["patches", verb]), $"patches {verb}: new files only, no workspace lock");
    }

    [Test]
    public static void TrackingRunsThroughTheCommandTableWithoutAWorkspace()
    {
        using var f = new StewardPatchTrackTests.Flow();
        var outFile = Path.Combine(f.Root, "groups.json");
        var (code, text) = Run("patches", "stash", "--facts", f.Facts, "--group", "City", StewardPatchTrackTests.JK, StewardPatchTrackTests.PATCH, "--out", outFile);
        Assert.Equal(0, code, text);
        Assert.Equal("plugin-groups", JsonNode.Parse(File.ReadAllText(outFile))!["kind"]!.GetValue<string>(), "groups written");
        var facts = Path.Combine(f.Root, "facts-cli.json");
        (code, text) = Run("patches", "facts", "--instance", f.Inst, "--profile", "P", "--out", facts);
        Assert.Equal(0, code, text);
        Assert.Contains("10 active plugins", text, "facts summary");
        (code, text) = Run("patches", "compare");
        Assert.Equal(2, code, text);
        Assert.Contains("needs --current", text, "refused by name");
        // patch age's `patches review prepare | collect` (lane 7) is not taken by patch tracking's `patches review --snapshot`
        (code, text) = Run("patches", "review", "prepare", "--workspace", Path.Combine(f.Root, "no-workspace"));
        Assert.False(text.Contains("not an option of patches review"), "review prepare passed on: " + text);
        // all four patch age review steps go to patch age (stewardmerge2_1221: local and housecarl too)
        foreach (var step in new[] { "local", "housecarl", "collect" })
        {
            (code, text) = Run("patches", "review", step);
            Assert.Equal(2, code, text);
            Assert.Contains($"review {step} needs --plan", text, $"review {step} is patch age's");
        }
        (code, text) = Run("patches", "review", "--snapshot", Path.Combine(f.Root, "none.json"));
        Assert.Contains("review needs --id", text, "review --snapshot is patch tracking's");
    }
}
