using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Update;
using Concord.Core.Util;
using LiveFile = Concord.Core.Update.LiveFile;

namespace Concord.Tests;

/// <summary>0.2.2, the faults of the 22 Dec sweep of a 3,000-mod list: a command that writes names its workspace, the plan
/// keeps the installed variant, a file is gone only when its version is, risk words are read in their sentence, and 'nexus'
/// says the same as 'updates'. Made-up pages.</summary>
public static class UpdMatchTests
{
    private static readonly long Day0 = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
    private static LiveFile F(long id, string name, string version, string category, int day, params string[] log) =>
        new(id, name, version, category, Day0 + day * 86400L, Changelog: log.Length > 0 ? [.. log] : null);
    private static PlanRow Row(string folder, string? version, string fileId, string pageVersion, params LiveFile[] files)
    {
        var page = new LivePage { ModId = "42", Name = folder, Version = pageVersion, Status = "published", Files = [.. files] };
        var r = UpdatePlan.Analyze(new InstalledMod(folder, "42", version, fileId.Length > 0 ? [fileId] : [], null, 0), page);
        UpdatePlan.Tier(r, [], false);
        return r;
    }

    // ---- 1. a command that writes needs its workspace named ----

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    private static string Snapshot(string dir) => string.Join("\n", Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(f => $"{f}|{new FileInfo(f).Length}|{File.GetLastWriteTimeUtc(f).Ticks}"));

    /// <summary>The sandbox's workspace as this PC's last one, nothing else naming it.</summary>
    private static void LastUsed(Sandbox sb, Action body)
    {
        var last = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Concord", "last-workspace.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(last)!);
        var had = File.Exists(last) ? File.ReadAllBytes(last) : null;
        var keep = new[] { "CONCORD_WORKSPACE", "CONCORD_OFFLINE" }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            File.WriteAllText(last, sb.Ws);
            Environment.SetEnvironmentVariable("CONCORD_WORKSPACE", null);
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
            body();
        }
        finally
        {
            foreach (var (k, v) in keep) Environment.SetEnvironmentVariable(k, v);
            if (had != null) File.WriteAllBytes(last, had); else File.Delete(last);
        }
    }

    [Test]
    public static void A_command_that_writes_never_takes_the_last_used_workspace()
    {
        using var sb = new Sandbox();
        LastUsed(sb, () =>
        {
            var before = Snapshot(sb.Ws);
            foreach (var c in new[] { "updates", "nexus", "extract", "records", "health", "session", "crashes", "setup", "settings", "ignore add X", "pin add X",
                         "mo2 list", "mo2 begin", "itm status", "navmesh status", "redo add X", "installs show", "fixit list" })
            {
                var (code, text) = Cli(c.Split(' '));
                Assert.Equal(1, code, $"'{c}' is refused ({text.Trim()})");
                Assert.Contains("which workspace?", text, $"'{c}' says why");
                Assert.Contains($"--workspace \"{sb.Ws}\"", text, $"'{c}' names the last one, to copy");
            }
            Assert.Equal(before, Snapshot(sb.Ws), "not one file of it was touched, the lock's note included");
        });
    }

    [Test]
    public static void A_command_that_only_reads_still_finds_the_last_used_workspace()
    {
        using var sb = new Sandbox();
        LastUsed(sb, () =>
        {
            var before = Snapshot(sb.Ws);
            foreach (var c in new[] { "status", "ignore list", "pin list", "redo list", "settings changes", "which skse/plugins/configmod.ini", "symptom npc-no-attack" })
            {
                var (code, text) = Cli(c.Split(' '));
                Assert.False(text.Contains("which workspace?"), $"'{c}' runs");
                Assert.True(code is 0 or 2, $"'{c}' works ({text.Trim()})");
            }
            Assert.Equal(before, Snapshot(sb.Ws), "and leaves nothing behind");
            Environment.SetEnvironmentVariable("CONCORD_WORKSPACE", sb.Ws);
            var (added, said) = Cli("ignore", "add", "Config Mod");
            Assert.Equal(0, added, "CONCORD_WORKSPACE names it for a writer too: " + said);
        });
    }

    [Test]
    public static void The_mcp_server_writes_only_into_a_workspace_a_call_named()
    {
        using var sb = new Sandbox();
        var home = Path.Combine(sb.Root, "home");
        var vars = new[] { "LOCALAPPDATA", "APPDATA", "USERPROFILE" };
        foreach (var v in vars) Directory.CreateDirectory(Path.Combine(home, v));
        sb.Write("home/LOCALAPPDATA/Concord/last-workspace.txt", sb.Ws);
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "concord.exe"), "mcp")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false), StandardOutputEncoding = new System.Text.UTF8Encoding(false),
        };
        foreach (var v in vars) psi.Environment[v] = Path.Combine(home, v);
        psi.Environment["CONCORD_OFFLINE"] = "1";
        psi.Environment.Remove("CONCORD_WORKSPACE");
        using var answers = new System.Collections.Concurrent.BlockingCollection<string>();
        using var p = System.Diagnostics.Process.Start(psi)!;
        try
        {
            p.OutputDataReceived += (_, e) => { if (e.Data != null && JsonNode.Parse(e.Data) is JsonObject o && o["id"] != null) answers.Add(e.Data); };
            p.ErrorDataReceived += (_, _) => { };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            void Send(JsonObject m) { m["jsonrpc"] = "2.0"; p.StandardInput.Write(m.ToJsonString() + "\n"); p.StandardInput.Flush(); }
            string Answer() { Assert.True(answers.TryTake(out var a, TimeSpan.FromSeconds(60)), "an answer in 60 s"); return a!; }
            string Ignore(int id, string? ws)
            {
                var a = new JsonObject { ["action"] = "ignore add", ["mods"] = new JsonArray("Config Mod") };
                if (ws != null) a["workspace"] = ws;
                Send(new JsonObject { ["id"] = id, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "concord_workspace", ["arguments"] = a } });
                return Answer();
            }
            Send(new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" } } });
            Answer();
            Send(new JsonObject { ["method"] = "notifications/initialized" });

            var file = Path.Combine(sb.Ws, "ignore.txt");
            Assert.Contains("which workspace?", Ignore(2, null), "nobody named one: refused");
            Assert.False(File.Exists(file), "nothing written");
            var named = Ignore(3, sb.Ws);
            Assert.True(File.Exists(file), "named: written: " + named);
            File.Delete(file);
            var later = Ignore(4, null);
            Assert.True(File.Exists(file), "named once, it is this server's workspace: " + later);
        }
        finally
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            p.WaitForExit(5000);
        }
    }

    // ---- 2. the installed variant, versions without a file id, the same version ----

    [Test]
    public static void The_plan_keeps_the_installed_variant()
    {
        var size = Row("Landscapes 2k", "1.0", "10", "1.1", F(10, "Landscapes 2k", "1.0", "OLD_VERSION", 0), F(11, "Landscapes 1k", "1.0", "OLD_VERSION", 0),
            F(20, "Landscapes 2k", "1.1", "MAIN", 10), F(21, "Landscapes 1k", "1.1", "MAIN", 10));
        Assert.Equal(20L, size.Successor?.FileId ?? 0, "the 2k file, although the 1k one has the higher id");
        var pixels = Row("Landscapes", "1.0", "10", "1.1", F(10, "Landscapes 2048", "1.0", "OLD_VERSION", 0), F(20, "Landscapes 2K", "1.1", "MAIN", 10),
            F(21, "Landscapes 4K", "1.1", "MAIN", 11));
        Assert.Equal(20L, pixels.Successor?.FileId ?? 0, "2048 is 2K");
        var only = Row("Landscapes 2k", "1.0", "10", "1.1", F(10, "Landscapes 2k", "1.0", "OLD_VERSION", 0), F(21, "Landscapes 1k", "1.1", "MAIN", 10));
        Assert.Null(only.Successor, "another size is never the update");
        var addon = Row("Talents - Smithing Addon", "5.0", "11", "6.0", F(10, "Talents", "5.0", "OLD_VERSION", 0), F(11, "Talents - Smithing Addon", "5.0", "OLD_VERSION", 0),
            F(20, "Talents", "6.0", "MAIN", 10));
        Assert.Null(addon.Successor, "an add-on is not replaced by the main file");
    }

    [Test]
    public static void Without_a_file_id_the_version_numbers_decide()
    {
        var old = Row("Marriages", "2.8.0", "", "2.11.5", F(10, "Marriages", "2.8.0", "OLD_VERSION", 0), F(20, "Marriages", "2.11.5", "MAIN", 10));
        Assert.Equal(20L, old.Successor?.FileId ?? 0, "2.11.5 is newer than 2.8.0");
        Assert.True(old.Tier is not "-" and not "1", "proposed, but not as safe: it was found by its version only: " + old.Tier);
        var same = Row("Marriages", "2.11.5", "", "2.11.5", F(10, "Marriages", "2.8.0", "OLD_VERSION", 0), F(20, "Marriages", "2.11.5", "MAIN", 10));
        Assert.Equal("-", same.Tier, "the newest version is installed");
    }

    [Test]
    public static void The_same_version_is_no_update()
    {
        var r = Row("LOD Resources SE", "Alpha-60", "10", "Alpha-60", F(10, "LOD Resources SE 3", "3.00-Alpha-60", "OLD_VERSION", 0), F(20, "LOD Resources SE 3", "Alpha-60", "MAIN", 3));
        Assert.Equal("-", r.Tier, "Alpha-60 uploaded again: " + string.Join("; ", r.Why));
        // MO2 kept the file id of Alpha-59, its version says Alpha-60
        var nexus = Nexus(new() { ["LOD Resources SE"] = Meta("701", "Alpha-60", "10") }, new()
        {
            ["701"] = (Info("701", "LOD Resources SE 3", "Alpha-60"), Files((10, "LOD Resources SE 3.00", "Alpha-59", "OLD_VERSION"), (20, "LOD Resources SE 3.00", "Alpha-60", "MAIN"))),
        }, out _);
        Assert.Equal("current", nexus.Mods.Single().Verdict, "nor does 'nexus' call it outdated: " + nexus.Mods.Single().Newest);
    }

    // ---- 4. by hand and gone ----

    [Test]
    public static void Files_beside_the_installed_one_are_not_put_on_the_by_hand_list()
    {
        var r = Row("Wolves PBR", "1.0", "10", "1.1", F(10, "Wolves PBR", "1.0", "MAIN", 0), F(11, "Bears PBR", "1.0", "MAIN", 1), F(20, "Giants Overhaul", "1.1", "MAIN", 10));
        Assert.Equal("-", r.Tier, "a new file of another creature says nothing about the wolves: " + string.Join("; ", r.Why));
        var lead = Row("Wolves PBR", "1.0", "10", "1.1", F(10, "Wolves PBR", "1.0", "MAIN", 0), F(20, "Wolves PBR Complete", "1.1", "MAIN", 10));
        Assert.Equal("Q", lead.Tier, "a longer name of the same file is worth a look");
    }

    [Test]
    public static void A_file_is_gone_only_when_its_version_is_no_longer_offered()
    {
        var here = Row("Talking NPCs", "1.4.2", "9", "1.4.2", F(20, "Talking NPCs", "1.4.2", "MAIN", 10));
        Assert.Equal("CURRENT", here.Verdict, "the id is not listed, the version is the main file");
        Assert.Equal("-", here.Tier, "nothing to do");
        var gone = Row("Talking NPCs", "1.3.0", "9", "0.9", F(20, "Another Thing", "0.9", "MAIN", 10));
        Assert.Equal("FILE-GONE", gone.Verdict, "neither the id nor the version is there");
    }

    // ---- 5. risk words in their sentence ----

    [Test]
    public static void Risk_words_are_read_in_their_sentence()
    {
        PlanRow With(string log) => Row("Main File", "1.0", "10", "1.1", F(10, "Main File 1.0", "1.0", "OLD_VERSION", 0), F(20, "Main File 1.1", "1.1", "MAIN", 10, log));
        foreach (var fine in new[]
                 {
                     "Updated the RC: Bolts Expanded patch", "Added experimental, untested, support for 1.6.x", "added experimental vr support", "The glow is no longer experimental",
                 })
            Assert.False(With(fine).ChangelogFlags.Contains("pre-release"), $"stable: '{fine}'");
        Assert.False(With("No new game needed").ChangelogFlags.Contains("new game"), "a negation");
        foreach (var early in new[] { "Beta of the upcoming v4.2.0", "This is an experimental build", "this upload is a broken build, use 1.0", "2.0 beta" })
            Assert.Equal("H", With(early).Tier, $"held: '{early}'");
        Assert.True(With("Needs a new game").ChangelogFlags.Contains("new game"), "said plainly");
    }

    // ---- 2 and 6. 'nexus': the same matcher, hard requirements only ----

    private static NexusReport Nexus(Dictionary<string, string> metas, Dictionary<string, (string Info, string Files)> pages, out string md)
    {
        var (direct, gap, tools) = (NexusFacts.Direct, NexusFacts.DirectGap, Concord.Core.Setup.ToolFinder.ConcordDirOverride);
        var vars = new[] { "USERPROFILE", "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CONCORD_HOUSECARL", "HOUSECARL_DATA_DIR", "CONCORD_OFFLINE" }
            .ToDictionary(v => v, Environment.GetEnvironmentVariable);
        var root = Directory.CreateTempSubdirectory("concord-updmatch-").FullName;
        static IEnumerable<string> Ids(string q, char kind) => System.Text.RegularExpressions.Regex.Matches(q, $@"\b{kind}(\d+):").Select(m => m.Groups[1].Value);
        try
        {
            foreach (var v in vars.Keys) Environment.SetEnvironmentVariable(v, v is "USERPROFILE" or "CLAUDE_CONFIG_DIR" or "CODEX_HOME" ? root : null);
            Concord.Core.Setup.ToolFinder.ConcordDirOverride = root;
            NexusFacts.Direct = q => "{\"data\":{" + string.Join(",", Ids(q, 'm').Select(i => $"\"m{i}\":{pages[i].Info}")
                .Concat(Ids(q, 'f').Select(i => $"\"f{i}\":{pages[i].Files}"))) + "}}";
            NexusFacts.DirectGap = TimeSpan.Zero;
            using var s = new Sandbox(metas.ToDictionary(m => $"mods/{m.Key}/meta.ini", m => m.Value));
            var (code, text) = s.Run("nexus", "--refresh");
            Assert.Equal(0, code, text);
            md = File.ReadAllText(s.State("nexus.md"));
            return Assert.NotNull(Json.Read<NexusReport>(s.State("nexus.json")), "nexus.json");
        }
        finally
        {
            foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
            Concord.Core.Setup.ToolFinder.ConcordDirOverride = tools;
            (NexusFacts.Direct, NexusFacts.DirectGap) = (direct, gap);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Meta(string id, string version, string? file = "1") =>
        $"[General]\ngameName=SkyrimSE\nmodid={id}\nversion={version}\n" + (file != null ? $"[installedFiles]\n1\\modid={id}\n1\\fileid={file}\n" : "");
    private static string Info(string id, string name, string version, params (string Id, string Name, string Notes)[] needs) =>
        $"{{\"modId\":{id},\"name\":\"{name}\",\"version\":\"{version}\",\"status\":\"published\",\"modRequirements\":{{\"nexusRequirements\":{{\"nodes\":[" +
        string.Join(",", needs.Select(n => $"{{\"modId\":\"{n.Id}\",\"modName\":\"{n.Name}\",\"notes\":\"{n.Notes}\",\"externalRequirement\":false}}")) + "]}}}";
    private static string Files(params (long Id, string Name, string Version, string Category)[] files) =>
        "[" + string.Join(",", files.Select(f => $"{{\"fileId\":{f.Id},\"name\":\"{f.Name}\",\"version\":\"{f.Version}\",\"category\":\"{f.Category}\"}}")) + "]";

    [Test]
    public static void Nexus_and_updates_use_one_matcher()
    {
        var r = Nexus(new() { ["Landscapes 2k"] = Meta("701", "1.0", "10"), ["Marriages"] = Meta("702", "2.8.0", null), ["Milestone"] = Meta("703", "1.0", "10") }, new()
        {
            ["701"] = (Info("701", "Landscapes", "1.1"), Files((10, "Landscapes 2k", "1.0", "OLD_VERSION"), (11, "Landscapes 1k", "1.0", "OLD_VERSION"),
                (20, "Landscapes 2k", "1.1", "MAIN"), (21, "Landscapes 1k", "1.1", "MAIN"))),
            ["702"] = (Info("702", "Marriages", "2.11.5"), Files((10, "Marriages", "2.8.0", "OLD_VERSION"), (20, "Marriages", "2.11.5", "MAIN"))),
            ["703"] = (Info("703", "Milestone", "2.0"), Files((10, "Milestone", "1.0", "OLD_VERSION"), (20, "Milestone - Reworked", "2.0", "MAIN"))),
        }, out _);
        string Newest(string id) { var m = r.Mods.Single(x => x.ModId == id); return $"{m.Verdict}: {m.Newest}"; }
        Assert.Contains("outdated: Landscapes 2k v1.1 (file #20)", Newest("701"), "the installed size");
        Assert.Contains("outdated: Marriages v2.11.5 (file #20)", Newest("702"), "no file id: by version");
        Assert.Contains("outdated: Milestone - Reworked v2.0 (file #20)", Newest("703"), "the retired file's renamed successor");
    }

    [Test]
    public static void Only_hard_requirements_that_nothing_here_meets_are_listed()
    {
        var main = Files((1, "Main", "1.0", "MAIN"));
        var r = Nexus(new() { ["Fancy Lights"] = Meta("701", "1.0"), ["Glow"] = Meta("702", "1.0"), ["Open Shaders"] = Meta("180419", "1.0"), ["Curves"] = Meta("30174", "1.0") }, new()
        {
            ["701"] = (Info("701", "Fancy Lights", "1.0", ("86492", "Community Shaders", ""), ("900", "Lamp Core", ""), ("901", "Snow Mod", "only for the snow patch"),
                ("902", "Fog", "optional")), main),
            ["702"] = (Info("702", "Glow", "1.0", ("900", "Lamp Core", ""), ("30174", "Curves", ""), ("198", "Another Body", "")), main),
            ["180419"] = (Info("180419", "Open Shaders", "1.0"), main),
            ["30174"] = (Info("30174", "Curves", "1.0"), main),
        }, out var md);
        var open = r.Mods.SelectMany(m => m.Requirements).Where(q => q.Kind == "required" && q.InstalledAs == null && !q.External).ToList();
        Assert.Equal("900,900", string.Join(",", open.Select(q => q.ModId)),
            "Open Shaders stands in for Community Shaders, one of two bodies is enough, a patch's mod is not required: only Lamp Core is missing");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(md, @"Lamp Core \[900\]"), "and is one line of the report, with both mods");
    }

    // ---- 7. help ----

    [Test]
    public static void Help_takes_the_same_words_in_both_places()
    {
        var (code, text) = Cli("help", "topic=updates");
        Assert.Equal(0, code, text);
        Assert.Equal(Cli("help", "updates").Text, text, "help topic=updates is help updates");
    }
}
