using Concord.Core.Deps;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Lane guione1221 (21 Dec 2026): houseCARL is recommended, not required (the user's words). Concord runs and
/// gives its results without it: the setup check blocks nothing, the first check's quick look finishes, and the Nexus
/// facts come from Concord's own keyless request to Nexus.</summary>
public static class GuiOneTests
{
    /// <summary>Hides every place houseCARL could be found (home, Claude Code, Codex, Concord's tools folder and the folder
    /// beside it, the pin), and Nexus behind a fake; everything put back after.</summary>
    private sealed class NoHouseCarl : IDisposable
    {
        private static readonly string[] Vars = ["USERPROFILE", "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CONCORD_HOUSECARL", "HOUSECARL_DATA_DIR", "CONCORD_OFFLINE"];
        private readonly Dictionary<string, string?> _saved = Vars.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        private readonly string? _dir = ToolFinder.ConcordDirOverride;
        private readonly Func<string, string?> _direct = NexusFacts.Direct;
        private readonly TimeSpan _gap = NexusFacts.DirectGap;
        public readonly string Root = Directory.CreateTempSubdirectory("concord-nohc-").FullName;
        public readonly List<string> Asked = [];

        public NoHouseCarl()
        {
            var home = Path.Combine(Root, "home");
            Directory.CreateDirectory(home);
            foreach (var v in Vars) Environment.SetEnvironmentVariable(v, null);
            Environment.SetEnvironmentVariable("USERPROFILE", home);
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", home);
            Environment.SetEnvironmentVariable("CODEX_HOME", Path.Combine(home, ".codex"));
            ToolFinder.ConcordDirOverride = Path.Combine(Root, "Concord");
            Directory.CreateDirectory(ToolFinder.ConcordDirOverride);
            NexusFacts.DirectGap = TimeSpan.Zero;
            NexusFacts.Direct = q =>
            {
                lock (Asked) Asked.Add(q);
                // the page facts and the file list of mod 123, as Nexus's GraphQL answers them
                return q.Contains("m123:")
                    ? "{\"data\":{\"m123\":{\"modId\":123,\"name\":\"Fake Page\",\"version\":\"1.1\",\"updatedAt\":\"2026-12-01T00:00:00Z\"," +
                      "\"status\":\"published\",\"endorsements\":5,\"downloads\":10,\"modRequirements\":{\"nexusRequirements\":{\"nodes\":[]}}}}}"
                    : q.Contains("f123:")
                        ? "{\"data\":{\"f123\":[{\"fileId\":456,\"name\":\"Main\",\"version\":\"1.1\",\"category\":\"MAIN\"}]}}"
                        : "{\"data\":null,\"errors\":[{\"message\":\"Mod not found\"}]}";
            };
        }

        public void Dispose()
        {
            foreach (var (k, v) in _saved) Environment.SetEnvironmentVariable(k, v);
            ToolFinder.ConcordDirOverride = _dir;
            NexusFacts.Direct = _direct;
            NexusFacts.DirectGap = _gap;
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Test]
    public static void Without_houseCARL_the_first_check_runs_and_Nexus_is_asked_directly()
    {
        using var nohc = new NoHouseCarl();
        Assert.Null(Concord.Core.HouseCarl.HouseCarlClient.Locate().Path, "houseCARL is nowhere");
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Nexus Mod/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=123\nversion=1.1\n[installedFiles]\n1\\modid=123\n1\\fileid=456\n",
            ["mods/Nexus Mod/NexusMod.esp"] = "x",
        });

        // the setup check: houseCARL is a row of what it adds, never a block
        var pre = Preflight.Run(new Instance(sb.Root), "Test");
        // (the sandbox has no game, so other required rows are missing; none of them is houseCARL)
        Assert.False(pre.Checks.Any(c => c.Group == "required" && c.Id == "housecarl"), "houseCARL missing blocks nothing");
        var row = pre.Checks.Single(c => c.Id == "housecarl");
        Assert.True(row.Group != "required" && row.Status == "info", $"a recommended row ({row.Group}, {row.Status})");
        Assert.Contains("recommended, not required", row.Name, "said so");
        var list = Checklist.Build(pre, new Instance(sb.Root), "solo", []);
        var hc = list.Rows.Single(r => r.Id == "housecarl");
        Assert.True(hc.Recommended && hc.Need != "required", "Get ready: Recommended, not required");
        Assert.Contains("181738", hc.Link ?? "", "with its download page");
        Assert.Contains("the plugin check", hc.Adds, "and what it adds");
        Assert.Contains("Recommended (not required)", Checklist.Render(list), "the console print too");

        // extract (run by the sandbox) asked Nexus itself: the page facts are there
        Assert.True(nohc.Asked.Count > 0, "Concord asked Nexus itself");
        var nexus = Assert.NotNull(Json.Read<NexusReport>(sb.State("nexus.json")), "nexus.json");
        Assert.Equal("Fake Page", nexus.Mods.Single().PageName, "the page facts without houseCARL");
        Assert.Equal("current", nexus.Mods.Single().Verdict, "and the installed file's verdict");
        Assert.True(nexus.Problems.Count == 0, "no problems: " + string.Join("; ", nexus.Problems));

        // the quick look's other steps finish; none of them needs houseCARL
        foreach (var step in new[] { new[] { "crashes", "--my-games", sb.MyGames }, ["dlls", "--my-games", sb.MyGames], ["loot"], ["which", "--conflicts"],
                     ["saves", "--my-games", sb.MyGames] })
        {
            var (code, text) = sb.Run(step);
            Assert.False(text.Contains("houseCARL not found"), $"'concord {step[0]}' never asks for houseCARL ({text.Trim()})");
            Assert.True(code is 0 or 2 || step[0] == "saves" && text.Contains("no save"), $"'concord {step[0]}' finishes (exit {code}: {text.Trim()})");
        }
        // the plugin check is the part that needs it: it says so, with its page
        var (rc, rtext) = sb.Run("records");
        Assert.True(rc != 0 && rtext.Contains("houseCARL not found") && rtext.Contains("181738"), $"records says what it needs ({rtext.Trim()})");
    }

    /// <summary>Nexus's own answer read the way houseCARL's is: the data object; a batch Nexus nulled for one unknown page
    /// becomes its error text, which the query splits.</summary>
    [Test]
    public static void Nexus_direct_answers_read_like_houseCARLs()
    {
        Assert.Equal("{\"m1\":{\"name\":\"A\"}}", NexusFacts.DirectAnswer("{\"data\":{\"m1\":{\"name\":\"A\"}}}"), "the data object");
        Assert.Equal("Mod not found", NexusFacts.DirectAnswer("{\"data\":null,\"errors\":[{\"message\":\"Mod not found\"}]}"), "a nulled batch: the error text");
        Assert.Equal("<html>", NexusFacts.DirectAnswer("<html>"), "anything else as it came");
    }
}
