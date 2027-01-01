using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Small words the last look at 0.2.4 found wrong.</summary>
public static class Small025Tests
{
    private static string Line(Sandbox sb, string area) => HealthCheck.Build(Workspace.Open(sb.Ws), DateTime.Now).Lines.First(l => l.Area == area).Say;

    [Test]
    public static void The_health_line_counts_plugins_and_files_by_themselves()
    {
        using var sb = new Sandbox();
        void Lines(params string[] lines) => Json.Write(sb.State("health.json"), new JsonObject { ["missing_masters"] = new JsonArray([.. lines.Select(l => (JsonNode)JsonValue.Create(l))]) });
        Lines("A.esp needs One.esm (not active)", "A.esp needs Two.esm (not active)");
        Assert.Contains("1 plugin needs 2 masters that are not active", Line(sb, "Plugins"), "one plugin, two files");
        Lines("A.esp needs One.esm (not active)", "B.esp needs One.esm (not active)");
        Assert.Contains("2 plugins need a master that is not active", Line(sb, "Plugins"), "two plugins, one file");
    }

    [Test]
    public static void Without_a_game_version_no_line_says_that_all_fit()
    {
        using var sb = new Sandbox();
        Json.Write(SkseDlls.FileFor(Workspace.Open(sb.Ws)), new SkseDllReport("2026-12-25T10:00:00", null, null, null, null, [], []));
        var say = Line(sb, "SKSE plugins");
        Assert.True(!say.Contains('?') && !say.Contains("All fit"), say);
    }

    [Test]
    public static void A_made_up_version_of_a_DLL_is_not_named()
    {
        string Why(params string[] built) => SkseDlls.Judge(new SkseDllHeader("version-data", 0) { Compatible = [.. built] }, null, null).Why;
        Assert.False(Why("1.0.0.0").Contains("built for"), Why("1.0.0.0"));
        Assert.Contains("(it is built for 1.6.1170.0)", Why("1.0.0.0", "1.6.1170.0", "1.6.1170.0"), "each once");
    }

    [Test]
    public static void The_help_names_the_ways_to_a_newer_tool()
    {
        using var sb = new Sandbox();
        var help = sb.Run("help", "tools").Text;
        foreach (var s in new[] { "tools newer", "tools update NAME" }) Assert.Contains(s, help, s);
    }
}
