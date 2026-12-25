using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>concordfix1220 (20 Dec): standalone tools found with no Windows setting - a remembered path (concord tools set),
/// Concord's tools folder, a houseCARL folder beside Concord's, Claude Code, Codex; CONCORD_HOUSECARL an explicit pin;
/// houseCARL started with the workspace's MO2 instance in its own environment only.</summary>
public static class ToolFinderTests
{
    /// <summary>A temp layout (root\Concord = Concord's folder, root\home, root\codex) with CONCORD_HOUSECARL, CODEX_HOME,
    /// USERPROFILE and CLAUDE_CONFIG_DIR taken out of the way and everything put back after.</summary>
    private static void With(Action<string> body)
    {
        var root = Directory.CreateTempSubdirectory("concord-tools-").FullName;
        var vars = new Dictionary<string, string?>
        {
            ["CONCORD_HOUSECARL"] = null, ["CODEX_HOME"] = Path.Combine(root, "codex"),
            // the real home's Claude Code install stays out (HouseCarlClient.Home reads USERPROFILE first)
            ["USERPROFILE"] = Path.Combine(root, "home"), ["CLAUDE_CONFIG_DIR"] = Path.Combine(root, "claudecfg"),
        };
        var before = vars.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
            ToolFinder.ConcordDirOverride = Path.Combine(root, "Concord");
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            foreach (var t in ToolFinder.Known) ToolFinder.Forget(t.Name);
            body(root);
        }
        finally
        {
            foreach (var t in ToolFinder.Known) ToolFinder.Forget(t.Name);
            ToolFinder.ConcordDirOverride = null;
            ToolInstall.ProbeOverride = null;
            foreach (var (k, v) in before) Environment.SetEnvironmentVariable(k, v);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return Path.GetFullPath(path);
    }

    private static ToolFinder.Found Locate(string root) =>
        HouseCarlClient.Locate(Path.Combine(root, "home"), null, Path.Combine(root, "cwd"));

    [Test]
    public static void HouseCarl_installed_like_a_mod_is_found_last()
    {
        With(root =>
        {
            var mods = Directory.CreateDirectory(Path.Combine(root, "mods")).FullName;
            ToolFinder.Found Look() => HouseCarlClient.Locate(Path.Combine(root, "home"), null, Path.Combine(root, "cwd"), mods);
            Touch(Path.Combine(mods, "Deep", "a", "b", "c", "housecarl-mcp.exe"));
            Assert.Null(Look().Path, "a mod is not searched through");
            var other = Touch(Path.Combine(mods, "Some name", "housecarl", "server", "housecarl-mcp.exe"));
            Assert.Equal(other, Look().Path, "its usual place in a mod with any name");
            var named = Touch(Path.Combine(mods, "houseCARL 2.2.3", "housecarl", "server", "housecarl-mcp.exe"));
            Assert.Equal(named, Look().Path, "a mod with its name first");
            var claude = Touch(Path.Combine(root, "home", ".claude", "skills", "housecarl", "server", "housecarl-mcp.exe"));
            Assert.Equal(claude, Look().Path, "every other place comes before the mods folder");
        });
    }

    [Test]
    public static void HouseCarl_search_order_set_path_tools_folder_beside_Claude_Code_Codex()
    {
        With(root =>
        {
            var codex = Touch(Path.Combine(root, "codexhc", "housecarl-mcp.exe"));
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root, "codex")).FullName, "config.toml"),
                $"[mcp_servers.housecarl]\ncommand = '{codex}'\ntool_timeout_sec = 600\n");
            var claude = Touch(Path.Combine(root, "home", ".claude", "skills", "housecarl", "server", "housecarl-mcp.exe"));
            var beside = Touch(Path.Combine(root, "houseCARL", "housecarl", "server", "housecarl-mcp.exe"));
            var tools = Touch(Path.Combine(ToolFinder.ToolsDir, "houseCARL-2.2.3", "housecarl", "server", "housecarl-mcp.exe"));
            var mine = Touch(Path.Combine(root, "elsewhere", "server", "housecarl-mcp.exe"));
            ToolFinder.Remember("housecarl", Path.Combine(root, "elsewhere"));

            var f = Locate(root);
            Assert.Equal(mine, f.Path, "the remembered path wins");
            Assert.Contains("concord tools set", f.Where, "said where");
            ToolFinder.Forget("housecarl");
            f = Locate(root);
            Assert.Equal(tools, f.Path, "then Concord's tools folder (three folders down: a zip unpacked into its own folder)");
            Assert.Equal("Concord's tools folder", f.Where, "said where");
            File.Delete(tools);
            Assert.Equal(beside, Locate(root).Path, "then a houseCARL folder next to Concord's");
            File.Delete(beside);
            Assert.Equal(claude, Locate(root).Path, "then Claude Code's skill install");
            File.Delete(claude);
            f = Locate(root);
            Assert.Equal(codex, f.Path, "then Codex's config.toml [mcp_servers.housecarl] command");
            Assert.Equal("Codex's houseCARL", f.Where, "said where");
            File.Delete(codex);
            var own = Touch(Path.Combine(Concord.Core.Util.UserFolders.LocalAppData(), "houseCARL", "server", "housecarl-mcp.exe"));
            try { Assert.Equal(own, Locate(root).Path, "then houseCARL's own Codex install"); }
            finally { File.Delete(own); }
            f = Locate(root);
            Assert.Null(f.Path, "nowhere");
            var e = Throws<FileNotFoundException>(() => HouseCarlClient.FindServer(Path.Combine(root, "home"), null, Path.Combine(root, "cwd")), "FindServer");
            Assert.Contains("nexusmods.com/skyrimspecialedition/mods/181738", e.Message, "the Nexus page");
            Assert.Contains("concord tools set housecarl", e.Message, "the set command");
            Assert.Contains("tools folder", e.Message, "the tools folder");
            Assert.False(e.Message.Contains("Claude Code"), "no 'install it in Claude Code'");
        });
    }

    [Test]
    public static void A_remembered_path_that_is_gone_falls_through_with_a_note()
    {
        With(root =>
        {
            var gone = Touch(Path.Combine(root, "old", "housecarl-mcp.exe"));
            ToolFinder.Remember("housecarl", gone);
            File.Delete(gone);
            var tools = Touch(Path.Combine(ToolFinder.ToolsDir, "housecarl", "server", "housecarl-mcp.exe"));
            var f = Locate(root);
            Assert.Equal(tools, f.Path, "the next place");
            Assert.True(f.Notes.Any(n => n.Contains("is gone") && n.Contains(gone)), $"the note names the gone path ({string.Join(" | ", f.Notes)})");
        });
    }

    [Test]
    public static void CONCORD_HOUSECARL_stays_an_explicit_pin()
    {
        With(root =>
        {
            Touch(Path.Combine(ToolFinder.ToolsDir, "housecarl", "server", "housecarl-mcp.exe"));
            var pin = Touch(Path.Combine(root, "pin", "housecarl-mcp.exe"));
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", pin);
            Assert.Equal(pin, Locate(root).Path, "the pin wins (two houseCARL releases compared; the tests' fake server)");
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", Path.Combine(root, "nothing.exe"));
            Assert.Null(Locate(root).Path, "a pin that names no file is not passed over");
            var e = Throws<FileNotFoundException>(() => HouseCarlClient.FindServer(Path.Combine(root, "home"), null, root), "FindServer");
            Assert.Contains("CONCORD_HOUSECARL names no file", e.Message, "said why");
        });
    }

    [Test]
    public static void Tools_folder_depth_and_set_paths_are_checked()
    {
        With(root =>
        {
            Touch(Path.Combine(ToolFinder.ToolsDir, "a", "b", "c", "d", "e", "f", "g", "ffmpeg.exe"));
            Assert.Null(ToolFinder.InFolder(ToolFinder.ToolsDir, "ffmpeg.exe"), "seven folders down is too deep");
            var three = Touch(Path.Combine(ToolFinder.ToolsDir, "z", "y", "x", "ffmpeg.exe"));
            Assert.Equal(three, ToolFinder.InFolder(ToolFinder.ToolsDir, "ffmpeg.exe"), "three folders down");
            var shallow = Touch(Path.Combine(ToolFinder.ToolsDir, "zz", "ffmpeg.exe"));
            Assert.Equal(shallow, ToolFinder.Find("ffmpeg").Path, "the shallowest first");
            var wrong = Touch(Path.Combine(root, "x", "other.exe"));
            Throws<FileNotFoundException>(() => ToolFinder.Remember("ffmpeg", wrong), "another program file is refused");
            Throws<ArgumentException>(() => ToolFinder.Remember("nope", wrong), "an unknown tool is refused");
            var cli = Touch(Path.Combine(root, "rs", "ReSaverPP", "resaverpp-cli.exe"));
            Assert.Equal(cli, ToolFinder.Remember("resaver", Path.Combine(root, "rs")), "a folder resolves to its program file");
            Assert.Equal(cli, Concord.Core.Verify.ReSaver.Find(null, null), "ReSaver++ uses the set path");
            var given = Touch(Path.Combine(root, "given", "resaverpp-cli.exe"));
            Assert.Equal(given, Concord.Core.Verify.ReSaver.Find(given, null), "--resaver still wins");
            ToolFinder.Forget("resaver");
            var inTools = Touch(Path.Combine(ToolFinder.ToolsDir, "ReSaverPP-111", "resaverpp-cli.exe"));
            Assert.Equal(inTools, Concord.Core.Verify.ReSaver.Find(null, null), "ReSaver++ from the tools folder");
            Assert.Contains("concord tools set resaver", Concord.Core.Verify.ReSaver.Where, "the not-found text names the set command");
            Assert.Contains("its own folder inside Concord's tools folder (" + Path.Combine(ToolFinder.ToolsDir, "ReSaver++") + ")",
                Concord.Core.Verify.ReSaver.Where, "the ReSaver++ hint names its own folder");
            Assert.Contains("its own folder inside Concord's tools folder (" + Path.Combine(ToolFinder.ToolsDir, "houseCARL") + ")",
                ToolFinder.Missing("housecarl"), "every tool's hint names its own folder");
            var pit = Touch(Path.Combine(ToolFinder.ToolsDir, "pitfalls", "papyrus-pitfalls.exe"));
            Assert.Equal(pit, Concord.Core.Papyrus.PapyrusLint.FindPitfalls(null)?.Exe, "Papyrus Pitfalls from the tools folder");
        });
    }

    [Test]
    public static void Tools_command_sets_lists_and_forgets()
    {
        With(root =>
        {
            var exe = Touch(Path.Combine(root, "hc", "server", "housecarl-mcp.exe"));
            var (code, text) = Cli("tools", "set", "housecarl", Path.Combine(root, "hc"));
            Assert.Equal(0, code, $"set ({text.Trim()})");
            Assert.Contains(exe, text, "the program file stored");
            var stored = JsonNode.Parse(File.ReadAllText(ToolFinder.SettingsFile))?["housecarl"]?.GetValue<string>();
            Assert.Equal(exe, stored, "in tools.json beside last-workspace.txt");
            (code, text) = Cli("tools");
            Assert.Equal(0, code, "list");
            Assert.Contains(exe, text, "list shows it");
            Assert.Contains("the path you set", text, "and where it came from");
            (code, text) = Cli("tools", "forget", "housecarl");
            Assert.Contains("forgotten", text, "forget");
            Assert.Null(ToolFinder.Remembered("housecarl"), "gone from the file");
            (code, _) = Cli("tools", "set", "housecarl", Path.Combine(root, "nowhere"));
            Assert.True(code != 0, "a path with no program file fails");
            (code, _) = Cli("tools", "bogus");
            Assert.True(code != 0, "an unknown action fails");
        });
    }

    private static T Throws<T>(Action act, string what) where T : Exception
    {
        try { act(); }
        catch (T e) { return e; }
        throw new AssertException($"{what}: expected {typeof(T).Name}");
    }

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    [Test]
    public static void HouseCarl_gets_the_workspace_instance_in_its_own_environment_only()
    {
        var inst = Directory.CreateTempSubdirectory("concord-inst-").FullName;
        File.WriteAllText(Path.Combine(inst, "ModOrganizer.ini"), "[General]\ngamePath=C:/nowhere\nselected_profile=Test\n");
        Directory.CreateDirectory(Path.Combine(inst, "profiles", "Test"));
        try
        {
            Assert.Equal(Path.GetFullPath(inst), HouseCarlClient.ChildEnvironment((inst, "Test"))["HouseCarl__Mo2InstanceDir"], "the instance");
            Assert.Equal(0, HouseCarlClient.ChildEnvironment(null).Count, "nothing without a workspace");
            Assert.Null(Environment.GetEnvironmentVariable("HouseCarl__Mo2InstanceDir"), "Concord's own environment is not changed");
            var other = Path.Combine(inst, "other");
            Assert.True(HouseCarlClient.BindingCacheKey("x.exe", (inst, "Test")) != HouseCarlClient.BindingCacheKey("x.exe", (other, "Test")),
                "the binding cache key follows the instance houseCARL is given");
            FakeHouseCarl.With("env", 30, dir =>
            {
                var mark = Path.Combine(dir, "mark");
                HouseCarlClient.Expected = (inst, "Test");
                try { HouseCarlClient.Start().Dispose(); }
                catch (InvalidOperationException) { } // the fake's status names no instance: the binding check refuses, as it should
                finally { HouseCarlClient.Expected = null; }
                Assert.Equal(Path.GetFullPath(inst), File.ReadAllText(mark), "the started houseCARL got the workspace's instance");
                HouseCarlClient.Start(profileIndependent: true).Dispose();
                Assert.Equal("<unset>", File.ReadAllText(mark), "no workspace: nothing passed");
            });
            Assert.Null(Environment.GetEnvironmentVariable("HouseCarl__Mo2InstanceDir"), "still not in Concord's own environment");
        }
        finally { try { Directory.Delete(inst, true); } catch (IOException) { } }
    }

    [Test]
    public static void Setup_says_where_houseCARL_is_and_which_instance_it_reads()
    {
        using var sb = new Sandbox();
        With(root =>
        {
            SetupCheck Row() => Preflight.Run(new Concord.Core.Mo2.Instance(sb.Root), "Test").Checks.Single(c => c.Id == "housecarl");
            var starts = false;
            ToolInstall.ProbeOverride = (_, _) => (starts, starts ? "it answered" : "it ended at once");
            var exe = Touch(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "housecarl", "server", "housecarl-mcp.exe"));
            var r = Row();
            Assert.Equal("info", r.Status, "there, but it does not start: not found (tooldrop_1224)");
            Assert.Contains("it does not start: it ended at once", r.Detail, "said why");
            starts = true;
            r = Row();
            Assert.Contains("found in Concord's tools folder", r.Detail, "where");
            Assert.Contains("this workspace's, given by Concord", r.Detail, "a fresh houseCARL reads the workspace's instance");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(exe)!, "houseCARL.user.json"),
                new JsonObject { ["Mo2InstanceDir"] = Path.Combine(root, "Another MO2") }.ToJsonString());
            r = Row();
            Assert.Contains("this workspace's (houseCARL's own setting is", r.Detail, "houseCARL set to another instance: Concord starts it with this one (0.2.2)");
            Assert.True(r.Fix?.Contains("another MO2 instance") != true, "nothing for the person to change");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(exe)!, "houseCARL.user.json"),
                new JsonObject { ["Mo2InstanceDir"] = sb.Root + "\\" }.ToJsonString());
            Assert.Contains("houseCARL's own setting", Row().Detail, "its own setting, the same instance");
            Assert.True(Row().Fix?.Contains("another MO2 instance") != true, "the same instance is no problem");
            File.Delete(exe);
            r = Row();
            Assert.Equal("info", r.Status, "nowhere: recommended, not required (guione1221), so not a missing requirement");
            Assert.Contains("nexusmods.com/skyrimspecialedition/mods/181738", r.Fix ?? "", "the Nexus page");
            Assert.Contains("concord tools set housecarl", r.Fix ?? "", "the set command");
            Assert.False((r.Fix ?? "").Contains("Claude Code"), "no 'install it in Claude Code'");
        });
    }

    /// <summary>rel012b (21 Dec): a long wait prints a progress line when nothing else was printed for a while, and
    /// stays quiet while other lines come; the setup questions say they are the AI side's.</summary>
    [Test]
    public static void Long_waits_print_progress_lines()
    {
        var log = new Concord.Core.Util.RunLog { Quiet = true };
        var n = 0;
        using (log.Heartbeat(() => $"still working {++n}", TimeSpan.FromMilliseconds(100)))
            Thread.Sleep(700);
        var beats = log.Lines.Count(l => l.Contains("still working"));
        Assert.True(beats >= 2, $"a line about every 100 ms of silence ({beats})");
        Thread.Sleep(300);
        Assert.Equal(beats, log.Lines.Count(l => l.Contains("still working")), "nothing after the wait ends");
        var busy = new Concord.Core.Util.RunLog { Quiet = true };
        using (busy.Heartbeat(() => "still working", TimeSpan.FromMilliseconds(300)))
            for (var i = 0; i < 10; i++) { busy.Info("a line"); Thread.Sleep(50); }
        Assert.Equal(0, busy.Lines.Count(l => l.Contains("still working")), "no heartbeat while other lines come");
        var bad = new Concord.Core.Util.RunLog { Quiet = true };
        using (bad.Heartbeat(() => throw new InvalidOperationException("x"), TimeSpan.FromMilliseconds(50)))
            Thread.Sleep(200);
        Assert.Contains("ignore them", Concord.Core.Setup.Preflight.QuestionsAreForAi, "setup questions: fine to ignore without an AI app");
    }

    /// <summary>24 Dec 2026, seen once on a busy PC: a line on its way when the wait ended still came after it.</summary>
    [Test]
    public static void A_progress_line_on_its_way_does_not_come_after_the_wait()
    {
        var log = new Concord.Core.Util.RunLog { Quiet = true };
        using var asked = new ManualResetEventSlim();
        using var over = new ManualResetEventSlim();
        using (log.Heartbeat(() => { asked.Set(); over.Wait(5000); return "still working"; }, TimeSpan.FromMilliseconds(40)))
            Assert.True(asked.Wait(5000), "a line is on its way");
        log.Info("the next step");
        over.Set();
        Thread.Sleep(200);
        Assert.Equal(1, log.Lines.Count, "only the next step's line: " + string.Join(" | ", log.Lines));
    }

    [Test]
    public static void Version_comes_from_one_place()
    {
        var program = typeof(Concord.Cli.Program).Assembly.GetName().Version?.ToString(3);
        Assert.Equal("0.2.4", program, "Concord.csproj <Version>");
        var repo = Concord.Core.Live.CompanionPackage.Repo();
        if (repo == null) return;
        var plugin = JsonNode.Parse(File.ReadAllText(Path.Combine(repo, "plugin", ".claude-plugin", "plugin.json")))?["version"]?.GetValue<string>();
        Assert.Equal(program, plugin, "the Claude Code plugin manifest says the same");
        foreach (var f in new[] { "src/Concord.Core/HouseCarl/HouseCarlClient.cs", "src/Concord/McpServer.cs" })
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(Path.Combine(repo, f)), "\"0\\.1\\.\\d+\""), $"no version literal in {f}");
    }

    private static void SamePath(string expected, string? actual, string what) =>
        Assert.True(string.Equals(Path.GetFullPath(expected), actual == null ? null : Path.GetFullPath(actual), StringComparison.OrdinalIgnoreCase), $"{what}: got {actual}, want {expected}");

    /// <summary>tooldrop020 (the owner, 22 Dec): ReSaver++'s download unpacks to ReSaverPP. A folder of that spelling next to
    /// Concord's folder or inside its tools folder is found; ReSaverPP.exe (its window) names resaverpp-cli.exe beside it;
    /// MO2's list of programs is said by name.</summary>
    [Test]
    public static void ReSaver_is_found_under_its_other_spelling_and_its_window_names_the_cli()
    {
        With(root =>
        {
            var envBefore = Environment.GetEnvironmentVariable("CONCORD_RESAVER");
            Environment.SetEnvironmentVariable("CONCORD_RESAVER", null);
            try
            {
                var tool = ToolFinder.Get("resaver");
                Assert.Equal("ReSaver++,ReSaverPP", string.Join(",", tool.FolderNames), "the label, then the one other spelling");
                Assert.Equal("houseCARL", string.Join(",", ToolFinder.Get("housecarl").FolderNames), "houseCARL has no other spelling");

                // next to Concord's folder: resaverpp (Windows folder names ignore case), then ReSaver++ itself
                var beside = Touch(Path.Combine(root, "resaverpp", "resaverpp-cli.exe"));
                Touch(Path.Combine(root, "resaverpp", "ReSaverPP.exe"));
                var f = ToolFinder.Find("resaver");
                SamePath(beside, f.Path, "a resaverpp folder next to Concord's");
                Assert.Equal("a ReSaverPP folder next to Concord's", f.Where, "said where");
                SamePath(beside, Concord.Core.Verify.ReSaver.Find(null, null), "ReSaver.Find (setup, saves) finds it too");
                File.Delete(beside);
                var label = Touch(Path.Combine(root, "ReSaver++", "x", "resaverpp-cli.exe"));
                SamePath(label, ToolFinder.Find("resaver").Path, "a ReSaver++ folder next to Concord's (a folder down)");
                File.Delete(label);

                // in Concord's tools folder under the other spelling
                var inTools = Touch(Path.Combine(ToolFinder.ToolsDir, "ReSaverPP", "resaverpp-cli.exe"));
                var gui = Touch(Path.Combine(ToolFinder.ToolsDir, "ReSaverPP", "ReSaverPP.exe"));
                f = Concord.Core.Verify.ReSaver.Locate(null);
                SamePath(inTools, f.Path, "tools\\ReSaverPP");
                Assert.Equal("Concord's tools folder", f.Where, "said where");

                // the window's exe names the CLI beside it; without the CLI there is nothing to set
                SamePath(inTools, ToolFinder.Resolve(gui, "resaverpp-cli.exe"), "ReSaverPP.exe -> resaverpp-cli.exe");
                Assert.Null(ToolFinder.Resolve(gui, "housecarl-mcp.exe"), "ReSaverPP.exe is never another tool's program");
                SamePath(inTools, ToolFinder.Remember("resaver", gui), "concord tools set resaver ReSaverPP.exe stores the CLI");
                Assert.Equal("Concord's tools folder", Concord.Core.Verify.ReSaver.Locate(null).Where, "in the tools folder it is Concord's copy, whoever wrote the setting");
                ToolFinder.Forget("resaver");
                File.Delete(inTools);
                Assert.Null(ToolFinder.Resolve(gui, "resaverpp-cli.exe"), "the window alone: nothing");
                Throws<FileNotFoundException>(() => ToolFinder.Remember("resaver", gui), "and tools set refuses it");
                File.Delete(gui);

                // MO2's list of programs ([customExecutables], read only)
                var mo2Exe = Touch(Path.Combine(root, "mo2tools", "ReSaverPP", "ReSaverPP.exe"));
                var mo2Cli = Touch(Path.Combine(root, "mo2tools", "ReSaverPP", "resaverpp-cli.exe"));
                var inst = Directory.CreateDirectory(Path.Combine(root, "MO2")).FullName;
                File.WriteAllText(Path.Combine(inst, "ModOrganizer.ini"), $"[customExecutables]\nsize=1\n1\\title=ReSaver++\n1\\binary={mo2Exe.Replace('\\', '/')}\n");
                SamePath(mo2Cli, Concord.Core.Verify.ReSaver.InMo2(inst), "MO2's ReSaverPP.exe entry: the CLI in its folder");
                f = Concord.Core.Verify.ReSaver.Locate(inst);
                // a private rules pack that names ReSaver++ (this repository's own) comes before MO2's list
                if (Concord.Core.Util.PrivatePack.Setting("resaver") == null)
                {
                    SamePath(mo2Cli, f.Path, "Locate: MO2's list of programs");
                    Assert.Equal("MO2's list of programs", f.Where, "said by name");
                }
                else Assert.Equal("a private pack", f.Where, "the pack's setting, said by name");
            }
            finally { Environment.SetEnvironmentVariable("CONCORD_RESAVER", envBefore); }
        });
    }
}
