using Concord.Cli;
using Concord.Core.Decide;
using Concord.Core.Map;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Review 3 batch 4 (speed): work done once per run instead of per mod / text / plugin gives the same results,
/// and the MCP child runner stops at its timeout and caps what it hands Claude.</summary>
public static class SpeedTests
{
    [Test]
    public static void Archive_order_is_the_ini_lists_then_each_plugins_own_archives()
    {
        var archives = new[] { "skyrim - misc.bsa", "a.bsa", "a - textures.bsa", "a - b.bsa", "a - b - textures.bsa", "c.bsa", "orphan.bsa" };
        var order = VirtualData.ArchiveOrder(["Skyrim - Misc.bsa", "Missing.bsa", "skyrim - misc.bsa"], ["Skyrim.esm", "A - B.esp", "A.esp", "C.esl"], archives);
        Assert.Equal("skyrim - misc.bsa | a - b - textures.bsa | a - b.bsa | a - textures.bsa | a.bsa | c.bsa", string.Join(" | ", order),
            "INI archives first (once, lower case, only existing ones); per plugin its <stem>.bsa and <stem> - textures.bsa, sorted, each once");
    }

    [Test]
    public static void A_plugin_loads_only_its_own_bsa_and_its_textures_bsa()
    {
        // SSE (libloot's tes5se rule): "<plugin>.bsa" and "<plugin> - Textures.bsa"; any other suffix loads only from the INI
        var archives = new[] { "a.bsa", "a - textures.bsa", "a - extra.bsa", "a - b.bsa", "a - b - textures.bsa" };
        Assert.Equal("a - textures.bsa | a.bsa", string.Join(" | ", VirtualData.ArchiveOrder([], ["A.esp"], archives)), "A.esp");
        Assert.Equal("a - extra.bsa | a - textures.bsa | a.bsa",
            string.Join(" | ", VirtualData.ArchiveOrder(["A - Extra.bsa"], ["A.esp"], archives)), "an INI-listed archive still loads");
    }

    [Test]
    public static void World_check_names_match_whole_words_only()
    {
        var rules = SnWorldCheck.Rules("submodules/system_head/0010_setting.prompt",
            "## The world\nIn the hold the jarl of Falkreath never trusts strangers, and the guards of Falkreath never sleep.\n");
        var texts = new List<SnSpecText>
        {
            new("bridge", "a", "workspace", "f", "The guards of Falkreath met strangers at the gate.", true, true),
            new("bridge", "b", "workspace", "f", "The guards of Falkreathshire met strangers at the gate.", true, true),
        };
        var r = SnWorldCheck.Check(rules, [], texts, new());
        Assert.Contains("names Falkreath", string.Join("; ", r.Findings.Where(f => f.Spec == "a").Select(f => f.Why)), "the name as a word");
        Assert.False(r.Findings.Any(f => f.Spec == "b" && f.Why.Contains("names")), "not inside a longer word");
    }

    [Test]
    public static void Library_export_and_match_give_the_same_with_the_shared_run_data()
    {
        var lib = Directory.CreateTempSubdirectory("concord-speed-").FullName;
        try
        {
            using var s = DecisionLibraryTests.List(DecisionLibraryTests.Ini, "menu v1");
            var ws = Workspace.Open(s.Ws);
            Questions.SaveAnswer(ws, new Answer(Questions.All(ws).First(q => q.When.Trim() == "always").Id, "yes", "2026-10-20", null, "user"));
            Json.Write(SettingDecisions.FileFor(ws, "Config Mod"), new SettingDecisionFile
            {
                Mod = "Config Mod", DecidedBy = "claude",
                Settings =
                [
                    new() { Id = DecisionLibraryTests.Key(ws, "iMode"), Value = "3", Reason = "fits", Source = "taste" },
                    new() { Id = DecisionLibraryTests.Key(ws, "fChance"), Value = "40", Reason = "more", Source = "default-confirmed" },
                ],
            });
            var cache = HashCache.Load(ws);
            var ctx = s.Load(needsRecords: false);
            var proofs = new DecisionLibrary.Proofs(ctx, cache);
            var shared = DecisionLibrary.Load(ws);
            string Plain(DecisionEntry? e) { var c = Json.Clone(e!); c.ExportedAt = ""; return Json.Serialize(c); }
            var (alone, _) = DecisionLibrary.Export(ctx, "Config Mod", cache, proofs);
            var (with, _) = DecisionLibrary.Export(ctx, "Config Mod", cache, proofs, shared);
            Assert.Equal(Plain(alone), Plain(with), "export");
            Assert.Equal(2, with!.Settings.Count, "both rows stored");
            Json.Write(DecisionLibrary.EntryFile(lib, with), with);
            File.Delete(SettingDecisions.FileFor(ws, "Config Mod"));
            var library = DecisionLibrary.LoadLibrary([lib], new RunLog { Quiet = true });
            var m1 = DecisionLibrary.Match(ctx, "Config Mod", library, cache, proofs);
            var m2 = DecisionLibrary.Match(ctx, "Config Mod", library, cache, proofs, shared);
            Assert.Equal(Json.Serialize(m1), Json.Serialize(m2), "match");
            Assert.Equal(2, m2.Reused.Count, "both reused");
        }
        finally { Directory.Delete(lib, true); }
    }

    [Test]
    public static void The_table_cache_returns_the_stored_table_once_per_mod()
    {
        using var s = new Sandbox();
        s.FakeRecords();
        var ctx = s.Load(needsRecords: true);
        var links = new Lazy<McmLinks>(() => new McmLinks(ctx));
        var ingame = new Lazy<List<InGameMenu>>(() => InGameMenus.Find(ctx));
        var direct = FeatureDrafts.Table(ctx, "Config Mod", links, ingame);
        var cache = new FeatureDrafts.TableCache(ctx);
        var first = cache.Get("Config Mod");
        Assert.Equal(Json.Serialize(direct), Json.Serialize(first), "the same table");
        Assert.True(ReferenceEquals(first, cache.Get("config mod")), "read once per mod (any case)");
    }

    [Test]
    public static void Mcp_answers_are_capped_and_the_full_text_is_saved()
    {
        var ws = Directory.CreateTempSubdirectory("concord-mcp-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(ws, "state"));
            Assert.Equal("short", McpServer.Cap("short", "concord_x", ws), "a short answer is unchanged");
            var text = "HEAD" + new string('x', 50_000) + "TAIL";
            var capped = McpServer.Cap(text, "concord_x", ws);
            Assert.True(capped.Length < McpServer.MaxText + 400, $"capped ({capped.Length})");
            Assert.True(capped.StartsWith("HEAD") && capped.EndsWith("TAIL"), "start and end kept");
            var file = capped.Split("the full output: ")[1].Split(" ...]")[0];
            Assert.True(Path.GetDirectoryName(file) == Path.Combine(ws, "state") && Path.GetFileName(file).StartsWith("mcp-out-concord_x-"), "the answer says where the rest is");
            Assert.Equal(text, File.ReadAllText(file), "the whole output saved");
        }
        finally { Directory.Delete(ws, true); }
    }

    [Test]
    public static void Mcp_calls_have_a_timeout_and_a_hung_child_is_killed()
    {
        Assert.Equal(TimeSpan.FromMinutes(20), McpServer.TimeoutFor("concord_extract", ["extract"]), "the default");
        Assert.Equal(TimeSpan.FromSeconds(100) + TimeSpan.FromMinutes(5), McpServer.TimeoutFor("concord_live", ["live", "dump", "--wait", "100"]), "a wait");
        Assert.Equal(TimeSpan.FromMinutes(65), McpServer.TimeoutFor("concord_live", ["live", "dump"]), "live's default wait");
        if (!OperatingSystem.IsWindows()) return;
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (code, text) = McpServer.RunChild(["/c", "ping -n 30 127.0.0.1 >nul"], TimeSpan.FromSeconds(1), CancellationToken.None, cmd).GetAwaiter().GetResult();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), $"stopped at the timeout ({sw.Elapsed.TotalSeconds:0.0} s)");
        Assert.Equal(-1, code, "a stopped call's code");
        Assert.Contains("the timeout", text, "the answer says why");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var (_, cancelled) = McpServer.RunChild(["/c", "ping -n 30 127.0.0.1 >nul"], TimeSpan.FromMinutes(5), cts.Token, cmd).GetAwaiter().GetResult();
        Assert.Contains("cancelled", cancelled, "a cancelled call is stopped too");
    }
}
