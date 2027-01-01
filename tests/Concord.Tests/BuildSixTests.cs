using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Concord.Cli;
using Concord.Core.Deliver;
using Concord.Core.HouseCarl;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Build round 6 (19 Dec): Grok's still-open points (the release check never prints what it searched for, the
/// workspace guard sees any writer and covers resources/read, the houseCARL binding key), configured launch checks, the
/// known fixes' public pages.</summary>
public static class BuildSixTests
{
    private static string Temp(string name) => Directory.CreateTempSubdirectory("concord-b6-" + name + "-").FullName;

    [Test]
    public static void Release_check_never_prints_the_identity_it_searched_for()
    {
        var dir = Temp("rel");
        try
        {
            var zip = Path.Combine(dir, "Mod-1.0.zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("SKSE/Plugins/Mod.dll").Open(), Encoding.Unicode)) w.Write(@"built by Jane Public in D:\Work\zorkuser\out");
                using (var w = new StreamWriter(z.CreateEntry("SKSE/Plugins/Mod/README.md").Open())) w.Write(@"mail jane.public@example.org; logs in C:\Users\zorkuser\Documents\x");
                using (var w = new StreamWriter(z.CreateEntry("SKSE/Plugins/Mod/LICENSE.txt").Open())) w.Write("GPL");
            }
            var terms = ReleaseCheck.DefaultTerms("zorkuser");
            var r = ReleaseCheck.Check([zip], terms, "zorkuser", ["Jane Public", "jane.public@example.org"]);
            r.Notes.Add(ReleaseCheck.TermsNote(terms.Count, 0));
            var report = ReleaseCheck.Render(r) + "\n" + ReleaseCheck.Summary(r) + "\n" + string.Join("\n", r.PathPrefixes.Keys);
            foreach (var secret in new[] { "Jane Public", "J.a.n.e", "jane.public@example.org", "zorkuser" })
                Assert.False(report.Contains(secret, StringComparison.OrdinalIgnoreCase), $"the report prints '{secret}':\n{report}");
            Assert.True(r.Findings.Count(f => f.Severity == "error" && f.Check == "privacy") >= 3, "the hits are still errors: " + string.Join("; ", r.Findings.Select(f => f.What)));
            Assert.Contains("<the account name>", report, "named by kind");
            Assert.Contains("<an identity name>", report, "named by kind");
            Assert.Contains("<an identity e-mail>", report, "named by kind");
            Assert.Contains("counted, never printed", report, "the terms line counts");
            Assert.Equal("a zorkusercat b", ReleaseCheck.Mask("a zorkusercat b", ["zorkuser"], "zorkuser"), "a longer word is no word hit");
            Assert.Equal(@"C:\Users\<the account name>\x", ReleaseCheck.Mask(@"C:\Users\ZorkUser\x", ["zorkuser"], "zorkuser"), "masked as a path part, any case");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_guard_sees_a_writer_outside_this_server_and_covers_resources()
    {
        var dir = Temp("lock");
        var ws = Path.Combine(dir, "ws");
        Directory.CreateDirectory(Path.Combine(ws, "state"));
        var lastWs = McpServer.LastWorkspace;
        try
        {
            Assert.True(McpServer.Conflict(ws, "which", false, false) == (null, null), "nothing holds it");
            // another process's extract (a CLI run, another session's server): its lock and its own line
            using (new FileStream(Path.Combine(ws, "state", ".write.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                File.WriteAllText(Path.Combine(ws, "state", ".write.lock.who"), "concord extract --workspace (pid 4242, since 15:00:00)");
                Assert.True(WorkspaceLock.Held(ws), "held");
                var (refusal, _) = McpServer.Conflict(ws, "which", false, false);
                Assert.Contains("pid 4242", refusal ?? "", "a read during another process's extract is refused, naming it");
                Assert.Contains("Nothing was read", refusal ?? "", "refused");
                var (r2, note) = McpServer.Conflict(ws, "session", false, false);
                Assert.True(r2 == null && (note ?? "").Contains("data before it ends"), "a logs read gets a note");
                Assert.Contains("waits for it first", McpServer.Conflict(ws, "deps", false, true).Note ?? "", "a write says it waits");

                McpServer.LastWorkspace = ws;
                var (text, why) = McpServer.ReadResource("concord://mod/Some Mod", CancellationToken.None).GetAwaiter().GetResult();
                Assert.True(text == null && (why ?? "").Contains("Nothing was read"), "concord://mod is refused during an extract: " + why);
                var (_, whyCrash) = McpServer.ReadResource("concord://crash/1", CancellationToken.None).GetAwaiter().GetResult();
                Assert.False((whyCrash ?? "").Contains("Nothing was read"), "a crash page (logs) is not refused: " + whyCrash);

                File.WriteAllText(Path.Combine(ws, "state", ".write.lock.who"), "concord records --workspace (pid 4243, since 15:00:00)");
                var (r3, n3) = McpServer.Conflict(ws, "which", false, false);
                Assert.True(r3 == null && (n3 ?? "").Contains("pid 4243"), "beside records: a note");
            }
            Assert.False(WorkspaceLock.Held(ws), "released");
            Assert.True(McpServer.Conflict(ws, "which", false, false) == (null, null), "free again");
        }
        finally
        {
            McpServer.LastWorkspace = lastWs;
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public static void The_binding_key_follows_housecarl_env_data_folder_and_dlls()
    {
        var dir = Temp("bind");
        var saved = HouseCarlClient.BindingEnv.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var v in HouseCarlClient.BindingEnv) Environment.SetEnvironmentVariable(v, null);
            var exe = Path.Combine(dir, "housecarl-mcp.exe");
            File.WriteAllText(exe, "x");
            File.WriteAllText(Path.Combine(dir, "houseCARL.user.json"), "{}");
            var want = (Path.Combine(dir, "mo2"), "Default");
            var k0 = HouseCarlClient.BindingCacheKey(exe, want);
            Assert.Equal(k0, HouseCarlClient.BindingCacheKey(exe, want), "stable");
            File.WriteAllText(Path.Combine(dir, "housecarl-mcp.dll"), "v2");
            var k1 = HouseCarlClient.BindingCacheKey(exe, want);
            Assert.True(k1 != k0, "a DLL beside the exe is part of it (an update that keeps the apphost)");
            // concordfix1220: houseCARL's process gets the workspace's instance (ChildEnvironment), so Concord's own value of
            // the variable never reaches it and is no part of the key; the instance wanted is
            Environment.SetEnvironmentVariable("HouseCarl__Mo2InstanceDir", @"D:\Other MO2");
            var k2 = HouseCarlClient.BindingCacheKey(exe, want);
            Assert.Equal(k1, k2, "Concord's own instance variable is replaced for houseCARL");
            Assert.True(HouseCarlClient.BindingCacheKey(exe, (Path.Combine(dir, "mo2b"), "Default")) != k2, "the instance houseCARL is given");
            var data = Path.Combine(dir, "data");
            Directory.CreateDirectory(data);
            Environment.SetEnvironmentVariable("HOUSECARL_DATA_DIR", data);
            var k3 = HouseCarlClient.BindingCacheKey(exe, want);
            Assert.True(k3 != k2, "the data folder variable");
            File.WriteAllText(Path.Combine(data, "houseCARL.user.json"), "{\"Mo2InstanceDir\": \"E:/x\"}");
            Assert.True(HouseCarlClient.BindingCacheKey(exe, want) != k3, "the settings file in that folder");
        }
        finally
        {
            foreach (var (k, v) in saved) Environment.SetEnvironmentVariable(k, v);
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public static void Configured_launch_checks_fail_on_a_non_zero_exit()
    {
        var r = new LaunchReport();
        LaunchCheck.CommandCheck C(string name, string exit) => new()
        {
            Name = name, Command = ["cmd.exe", "/c", $"echo line one & exit {exit}"], Ok = "fine", Fail = "do the thing", SkipCodes = [2], SkipNote = "nothing to check",
        };
        LaunchCheck.RunCommands(r, [C("zero", "0"), C("one", "1"), C("two", "2"), new LaunchCheck.CommandCheck { Name = "gone", Command = ["no-such-program-b6.exe"] }]);
        var by = r.Items.ToDictionary(i => i.Name);
        Assert.True(by["zero"].Ok && by["zero"].What.StartsWith("fine"), "exit 0 passes: " + by["zero"].What);
        Assert.True(!by["one"].Ok && by["one"].What.Contains("exit 1: do the thing") && by["one"].What.Contains("line one"), "exit 1 fails with its first lines: " + by["one"].What);
        Assert.True(by["two"].Ok && by["two"].What.StartsWith("nothing to check"), "a skip code passes with its note");
        Assert.True(!by["gone"].Ok && by["gone"].What.StartsWith("could not start"), "a missing program fails");
        Assert.False(r.Ready, "not ready");

        var old = PrivatePack.Override;
        try
        {
            PrivatePack.Override = [];
            Assert.Equal(0, LaunchCheck.Commands().Count, "public Concord ships no configured command");
            var packs = Path.Combine(AppContext.BaseDirectory, "rules", "private");
            if (Directory.Exists(packs) && Directory.GetDirectories(packs).FirstOrDefault() is { } own)
            {
                PrivatePack.Override = [own];
                var c = LaunchCheck.Commands().Single();
                Assert.True(c.Command.Contains("check") && c.SkipCodes.SequenceEqual([2]) && c.TimeoutS == 120, "the private pack's pmv check (exit 2 = no folder, skipped)");
            }
        }
        finally { PrivatePack.Override = old; }
    }

    /// <summary>R10: saved full outputs stop piling up (the newest KeepOutputs, none older than a day).</summary>
    [Test]
    public static void Saved_mcp_outputs_keep_only_the_newest()
    {
        var dir = Temp("out");
        try
        {
            for (var i = 0; i < McpServer.KeepOutputs + 5; i++)
            {
                var f = Path.Combine(dir, $"mcp-out-concord_look-{i:000}.txt");
                File.WriteAllText(f, "x");
                File.SetLastWriteTime(f, DateTime.Now.AddMinutes(-i));
            }
            var stale = Path.Combine(dir, "mcp-out-concord_keys-old.txt");
            File.WriteAllText(stale, "x");
            File.SetLastWriteTime(stale, DateTime.Now.AddDays(-2));
            File.WriteAllText(Path.Combine(dir, "mcp-notes.txt"), "not ours to prune");
            var gone = McpServer.OldOutputs(dir).Select(Path.GetFileName).ToHashSet();
            Assert.Equal(6, gone.Count, "the 5 past the newest 40 and the 2-day-old one: " + string.Join(", ", gone));
            Assert.True(gone.Contains("mcp-out-concord_keys-old.txt") && gone.Contains($"mcp-out-concord_look-{McpServer.KeepOutputs + 4:000}.txt"), "the oldest go");
            Assert.False(gone.Contains("mcp-out-concord_look-000.txt") || gone.Contains("mcp-notes.txt"), "the newest and other files stay");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Our_known_fixes_link_their_pages_and_say_who_made_them()
    {
        var fixes = KnownFixes.Load();
        foreach (var (id, mod) in new[] { ("papyrus-long-string", "203904"), ("door-path-null-cell", "203747"), ("facemorphlock", "203632") })
        {
            var f = fixes.Single(x => x.Id == id);
            Assert.True(f.Own && f.Url.EndsWith("/mods/" + mod), $"{id}: own, page {mod}");
            Assert.Contains("by Concord's author", f.Line, "said plainly");
        }
        Assert.Contains("SE 1.5.97", fixes.Single(x => x.Id == "papyrus-long-string").Line, "1.1.0's runtimes");
        Assert.Contains("Creation Engine Tweaks", fixes.Single(x => x.Id == "door-path-null-cell").Line, "1.0.2 beside CET's door cache");
        Assert.Equal(0, KnownFixes.ForCrash(fixes, "SkyrimSE.exe+01B4D9F", () => "").Count(f => f.Id == "facemorphlock"), "a freeze fix matches no crash");
    }
}
