using Concord.Core.Mo2;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>Fix round (18 Dec, lane concordfix1218): the menus AccessViolation and the robustness lane's findings F1-F5.</summary>
public static class FixLaneTests
{
    [Test]
    public static void The_cli_runs_without_background_GC()
    {
        // the rare AccessViolation in a warm `menus` run matched a .NET write-barrier switch race under background GC
        // (dotnet/runtime#131476); the parser alone survived 61k parallel parses. The runtime setting is the fix.
        var cfg = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "concord.runtimeconfig.json"));
        Assert.Contains("\"System.GC.Concurrent\": false", cfg, "concord.runtimeconfig.json turns background GC off");
        Assert.Contains("\"System.GC.Server\": true", cfg, "server GC stays on");
    }

    [Test]
    public static void Setup_says_a_game_folder_on_a_missing_drive_instead_of_crashing()
    {
        using var sb = new Sandbox();
        // a drive letter that is not mapped on this PC
        var letter = "QRSTUVWXYZ".First(c => !DriveInfo.GetDrives().Any(d => d.Name.StartsWith(c)));
        var gone = $@"{letter}:\NoSuchGame\Skyrim Special Edition";
        File.WriteAllText(Path.Combine(sb.Root, "ModOrganizer.ini"), $"[General]\ngamePath={gone.Replace('\\', '/')}\nselected_profile=Test\n");
        var r = Preflight.Run(new Instance(sb.Root), "Test");
        Assert.True(r.Checks.Any(c => c.Status == "missing" && c.Detail.Contains("NoSuchGame")), "the missing game folder is a check line");
    }

    [Test]
    public static void An_unknown_profile_names_the_profiles_there()
    {
        using var sb = new Sandbox();
        var message = "";
        try { new Instance(sb.Root).Profile("Gone"); }
        catch (DirectoryNotFoundException e) { message = e.Message; }
        Assert.Contains("profile 'Gone'", message, "the asked name");
        Assert.Contains("profiles there: Test", message, "the names to pick from");
        Assert.Contains("--profile", message, "what to do");
    }

    [Test]
    public static void Piped_output_is_utf8()
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "concord.exe"), "init --instance \"C:\\no such ü 日本\"")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        psi.Environment.Remove("CONCORD_UTF8");
        using var p = System.Diagnostics.Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.Contains("ü 日本", text, "the instance name prints as it is");
    }

    [Test]
    public static void Setup_tells_this_instances_MO2_from_another()
    {
        using var sb = new Sandbox();
        var inst = new Instance(sb.Root);
        Assert.Equal(null, Preflight.Mo2Running(inst, []), "no MO2");
        Assert.Equal("MO2 (this instance)", Preflight.Mo2Running(inst, [Path.Combine(sb.Root, "ModOrganizer.exe")]), "portable instance's own exe");
        Assert.Equal("an MO2 (maybe another instance)", Preflight.Mo2Running(inst, [@"C:\Other\ModOrganizer.exe", null]), "another exe");
    }

    [Test]
    public static void A_mod_listed_twice_counts_once_and_inventory_runs()
    {
        using var sb = new Sandbox();
        sb.Write("profiles/Test/modlist.txt", "+Config Mod\n+Config Mod\n+Dll Mod\n");
        var p = new Instance(sb.Root).Profile("Test");
        Assert.Equal(1, p.ModList().Count(m => m.Name == "Config Mod"), "one entry");
        Assert.True(p.Problems.Any(x => x.Contains("listed twice")), "said");
        var (code, text) = sb.Run("inventory");
        Assert.Equal(0, code, $"inventory runs ({text.Trim()})");
    }

    [Test]
    public static void A_bare_plus_line_is_not_the_whole_mods_folder()
    {
        using var sb = new Sandbox();
        sb.Write("profiles/Test/modlist.txt", "+\n+ \n+..\n+Config Mod\n");
        var p = new Instance(sb.Root).Profile("Test");
        Assert.Equal("Config Mod", string.Join(",", p.EnabledModsLowToHigh()), "only the real mod");
        Assert.Equal(3, p.Problems.Count(x => x.Contains("names no mod folder")), "each skipped line said");
    }

    [Test]
    public static void Spaces_around_list_lines_are_trimmed()
    {
        using var sb = new Sandbox();
        sb.Write("profiles/Test/modlist.txt", "  +Config Mod\n+Dll Mod   \n+Third\t\n");
        sb.Write("profiles/Test/plugins.txt", "*ConfigMod.esp \n *Leading.esp\n");
        var p = new Instance(sb.Root).Profile("Test");
        Assert.Equal("Third,Dll Mod,Config Mod", string.Join(",", p.EnabledModsLowToHigh()), "names as MO2 shows them, all enabled");
        Assert.Equal("ConfigMod.esp,Leading.esp", string.Join(",", p.Plugins().Where(x => x.Active).Select(x => x.Name)), "plugin names trimmed");
    }

    [Test]
    public static void Stray_plugins_txt_lines_are_skipped()
    {
        using var sb = new Sandbox();
        sb.Write("profiles/Test/plugins.txt", "*\n*Real.esp\ngarbage line without extension\nOff.esm\n");
        var p = new Instance(sb.Root).Profile("Test");
        Assert.Equal("Real.esp,Off.esm", string.Join(",", p.Plugins().Select(x => x.Name)), "only plugin names");
        Assert.Equal(2, p.Problems.Count(x => x.Contains("not a plugin name")), "both stray lines said");
    }

    [Test]
    public static void A_Latin1_modlist_keeps_its_accents()
    {
        using var sb = new Sandbox();
        File.WriteAllBytes(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"), System.Text.Encoding.Latin1.GetBytes("+Café Mod\n+Config Mod\n"));
        var p = new Instance(sb.Root).Profile("Test");
        Assert.True(p.ModList().Any(m => m.Name == "Café Mod"), "the name read right");
        Assert.True(p.Problems.Any(x => x.Contains("not UTF-8")), "said");
    }

    [Test]
    public static void A_missing_game_folder_stops_with_what_to_fix()
    {
        using var sb = new Sandbox();
        Directory.Delete(Path.Combine(sb.Root, "game"), true);
        var (code, text) = sb.Run("inventory");
        Assert.Equal(1, code, "a stop, not a run on half the data");
        Assert.Contains("fix the game path in MO2", text, "what to do");
        Assert.True(!text.Contains("bug in Concord"), "not reported as a bug");
    }

    [Test]
    public static void Pex_for_an_unknown_script_is_not_a_success()
    {
        using var sb = new Sandbox();
        Assert.Equal(1, sb.Run("pex", "NoSuchScript").Code, "nothing found: rc 1");
    }

    [Test]
    public static void Verify_flags_a_last_session_of_another_list()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Plugin Mod/SKSE/Plugins/Ours.dll"] = "x" });
        var data = Concord.Core.Vfs.VirtualData.Build(new Instance(sb.Root).Profile("Test"));
        var foreign = Concord.Core.Verify.Verifier.ForeignSession(["Ours.dll", "A.dll", "B.dll", "C.dll", "D.dll"], data);
        Assert.Contains("not started from this list (1 of its 5", foreign ?? "", "mostly other DLLs: flagged");
        Assert.Equal(null, Concord.Core.Verify.Verifier.ForeignSession(["Ours.dll", "DllMod.dll", "A.dll", "B.dll"], data), "half ours: not flagged");
    }

    [Test]
    public static void A_crash_of_another_list_counts_against_no_mod()
    {
        // the crash sits in this list's DLL, but the session loaded mostly other DLLs: another MO2 instance crashed
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Plugin Mod/SKSE/Plugins/Ours.dll"] = "x" });
        var data = Concord.Core.Vfs.VirtualData.Build(new Instance(sb.Root).Profile("Test"));
        string Log(params string[] dlls) =>
            "CRASH TIME: 2026-12-18 08:03:51\nUnhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF600000000 Ours.dll+0001234\n" +
            "SKSE PLUGINS:\n" + string.Concat(dlls.Select(d => $"\t{d} md5:00\n")) + "GAME STATE:\n";
        sb.Write("crash/crash-a.log", Log("Ours.dll", "A.dll", "B.dll", "C.dll", "D.dll"));
        var parsed = Concord.Core.Verify.CrashLogs.Parse(Path.Combine(sb.Root, "crash", "crash-a.log"));
        Assert.Equal("Ours.dll,A.dll,B.dll,C.dll,D.dll", string.Join(",", parsed.SksePlugins), "the session's SKSE plugin list");
        var r = Concord.Core.Verify.CrashLogs.Triage("crash", [parsed], data);
        Assert.True(r.Groups[0].OtherProfileOnly && !r.Groups[0].Counts, "another list's crash does not count");
        sb.Write("crash/crash-b.log", Log("Ours.dll", "DllMod.dll", "A.dll", "B.dll"));
        var own = Concord.Core.Verify.CrashLogs.Triage("crash", [Concord.Core.Verify.CrashLogs.Parse(Path.Combine(sb.Root, "crash", "crash-b.log"))], data);
        Assert.True(own.Groups[0].Counts, "this list's crash in its own DLL counts");
    }

    [Test]
    public static void An_ini_section_header_may_carry_a_comment()
    {
        using var sb = new Sandbox();
        sb.Write("Skyrim.ini", "﻿[Display] ; my gamma\r\nfGamma=1.0\r\n[Unterminated\r\nkey=val\r\n[General]\r\nsLanguage=ENGLISH\r\n");
        var rows = Concord.Core.Map.GameInis.Parse(Path.Combine(sb.Root, "Skyrim.ini"));
        Assert.Equal("Display.fGamma,General.sLanguage", string.Join(",", rows.Select(r => $"{r.Section}.{r.Key}")), "the header rule of IniLine");
        sb.Write("meta.ini", "[General] ; hand note\r\nversion=1.2\r\n");
        Assert.Equal("1.2", IniFile.Load(Path.Combine(sb.Root, "meta.ini")).Get("General", "version") ?? "null", "MO2 ini: the same rule");
    }

    [Test]
    public static void The_mcp_server_keeps_its_own_default_workspace()
    {
        // an init in another session rewrites last-workspace.txt; this server's calls stay on the workspace they began with
        // (a temp file stands in for %LOCALAPPDATA%\Concord\last-workspace.txt: the real one is other sessions' default)
        using var sb = new Sandbox();
        var last = Path.Combine(sb.Root, "last-workspace.txt");
        File.WriteAllText(last, @"C:\first");
        var first = Concord.Cli.McpServer.Pinned(last);
        File.WriteAllText(last, @"C:\another session's workspace");
        Assert.Equal(first, Concord.Cli.McpServer.Pinned(last), "pinned at first use");
        Assert.True(first != @"C:\another session's workspace", "the other session's init did not move it");
        Assert.Equal(@"C:\ws\x", Concord.Cli.McpServer.InitWorkspace("workspace: C:\\ws\\x\r\ninstance:  C:\\i\r\n"), "an init through the server names its workspace");
    }

    [Test]
    public static void Every_winning_dll_is_in_the_dll_report()
    {
        // a DLL with no current catalog entry (in overwrite, or its mod changed since extract) was left out of `dlls`
        using var sb = new Sandbox();
        sb.Write("overwrite/SKSE/Plugins/Late.dll", "not a PE file either");
        var (code, text) = sb.Run("dlls");
        Assert.True(code is 0 or 2, $"dlls runs ({text.Trim()})");
        var json = File.ReadAllText(sb.State("skse-dlls.json"));
        Assert.Contains("skse/plugins/late.dll", json.ToLowerInvariant(), "the overwrite DLL is a row");
        Assert.Contains("skse/plugins/dllmod.dll", json.ToLowerInvariant(), "the catalogued one still is");
    }

    [Test]
    public static void The_skse_log_names_a_dll_in_any_case()
    {
        using var sb = new Sandbox();
        sb.Write("skse64.log", "plugin DynDOLOD.DLL (00000001 DynDOLOD 030002B0) loaded correctly (handle 5)\n" +
                               "plugin po3_Tweaks.dll (00000001 po3_Tweaks 00010600) loaded correctly (handle 6)\n" +
                               "plugin Old.dll (00000001 Old 00000001) disabled, incompatible with current version of the game 0 (handle 0)\n");
        var log = Concord.Core.Deps.SkseDlls.ReadLog(Path.Combine(sb.Root, "skse64.log"));
        Assert.Equal("loaded correctly", log.GetValueOrDefault("dyndolod.dll") ?? "none", "upper-case .DLL read");
        Assert.Equal("disabled, incompatible with current version of the game", log.GetValueOrDefault("old.dll") ?? "none", "SKSE's error number 0 is no part of the sentence");
        Assert.Equal(3, log.Count, "all lines");
    }

    [Test]
    public static void An_esl_is_light_and_a_master_whatever_its_header()
    {
        // TES4 header with no flags at all (CritterSpawnMaster.esl ships one)
        static byte[] Tes4(uint flags)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write("TES4"u8); w.Write(18u); w.Write(flags); w.Write(0u); w.Write(0u); w.Write((ushort)44); w.Write((ushort)0);
            w.Write("HEDR"u8); w.Write((ushort)12); w.Write(1.7f); w.Write(3u); w.Write(0x800u);
            return ms.ToArray();
        }
        using var sb = new Sandbox();
        Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "Config Mod"));
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "NoFlags.esl"), Tes4(0));
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Plain.esp"), Tes4(0));
        sb.Write("profiles/Test/plugins.txt", "*NoFlags.esl\n*Plain.esp\n");
        Assert.Equal(0, sb.Run("inventory").Code, "inventory");
        var (code, text) = sb.Run("deps");
        Assert.True(code is 0 or 2, $"deps runs ({text.Trim()})");
        var plugins = System.Text.Json.JsonDocument.Parse(File.ReadAllText(sb.State("plugins.json"))).RootElement;
        System.Text.Json.JsonElement Of(string n) => plugins.EnumerateArray().First(p => p.GetProperty("name").GetString() == n);
        Assert.True(Of("NoFlags.esl").GetProperty("light").GetBoolean() && Of("NoFlags.esl").GetProperty("master_flag").GetBoolean(), ".esl: light + master");
        Assert.True(!Of("Plain.esp").GetProperty("light").GetBoolean() && !Of("Plain.esp").GetProperty("master_flag").GetBoolean(), ".esp with no flags: neither");
    }

    [Test]
    public static void A_loot_file_condition_is_true_for_a_folder()
    {
        // libloot's file() is true for a folder that exists ("New Legion textures" error was false)
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Tex Mod/Textures/Armor_Replacer/2_Legion/a.dds"] = "x" });
        sb.Write("masterlist.yaml", "globals:\n" +
                                    "  - type: say\n    content: 'folder seen'\n    condition: 'file(\"Textures/Armor_Replacer/2_Legion\")'\n" +
                                    "  - type: say\n    content: 'no such folder'\n    condition: 'file(\"Textures/Armor_Replacer/9_None\")'\n");
        var inst = new Instance(sb.Root);
        var data = Concord.Core.Vfs.VirtualData.Build(inst.Profile("Test"));
        var r = Concord.Core.Deps.Loot.Check(Path.Combine(sb.Root, "masterlist.yaml"), inst, data, [], Path.Combine(sb.Root, "crc.json"));
        Assert.Equal("folder seen", string.Join(",", r.General.Select(g => g.Text)), "the folder counts, a missing one does not");
    }

    [Test]
    public static void An_option_without_its_value_says_so()
    {
        using var sb = new Sandbox();
        var (code, text) = sb.Run("status", "--profile");
        Assert.Equal(1, code, "a usage error");
        Assert.Contains("--profile needs a value", text, "not the text 'true'");
        var err = Console.Error;
        Console.SetError(new StringWriter());
        try { Assert.Equal(1, Concord.Cli.Program.Dispatch(["init", "--instance"]), "init --instance with no folder stops"); }
        finally { Console.SetError(err); }
    }

    [Test]
    public static void Help_for_one_command_prints_its_lines_and_never_runs_it()
    {
        using var sb = new Sandbox();
        var (code, text) = sb.Run("extract", "--help");
        Assert.Equal(0, code, "help, not a run");
        Assert.Contains("extract [--force]", text, "its usage line");
        Assert.True(!text.Contains("hotkeys") && !text.Contains("extracted"), $"only that line, nothing ran ({text.Trim()})");
        var sw = new StringWriter();
        var o = Console.Out;
        Console.SetOut(sw);
        try { Assert.Equal(0, Concord.Cli.Program.Dispatch(["help", "crashes"]), "help CMD"); }
        finally { Console.SetOut(o); }
        Assert.Contains("crashes verdict", sw.ToString(), "both crashes lines");
    }

    [Test]
    public static void A_local_ini_profile_with_no_inis_says_so()
    {
        using var sb = new Sandbox();
        sb.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        var (code, text) = sb.Run("report", "gameini");
        Assert.Equal(0, code, $"runs ({text.Trim()})");
        Assert.Contains("has none yet", text, "not a silent zero");
    }

    [Test]
    public static void A_command_without_records_names_only_the_step_it_needs()
    {
        using var sb = new Sandbox();
        File.Delete(sb.State("extract-summary.json"));
        var text = sb.Run("report", "gameini").Text;
        Assert.Contains("run 'concord extract'", text, "the step it needs");
        Assert.True(!text.Contains("concord records"), $"records not named ({text.Trim()})");
    }

    [Test]
    public static void HouseCarl_is_found_at_project_scope_and_under_CLAUDE_CONFIG_DIR()
    {
        if (Environment.GetEnvironmentVariable("CONCORD_HOUSECARL") is { Length: > 0 }) return; // pinned on this machine
        using var sb = new Sandbox();
        var exe = Path.Combine(sb.Root, "hc", "housecarl-mcp.exe");
        sb.Write("hc/housecarl-mcp.exe", "x");
        var json = exe.Replace("\\", "\\\\");
        sb.Write("cfg/.claude.json", $"{{\"projects\":{{\"C:/x\":{{\"mcpServers\":{{\"housecarl\":{{\"command\":\"{json}\"}}}}}}}}}}");
        Assert.Equal(exe, Concord.Core.HouseCarl.HouseCarlClient.FindServer(Path.Combine(sb.Root, "nohome"), Path.Combine(sb.Root, "cfg"), sb.Root),
            "project-scope entry in CLAUDE_CONFIG_DIR's .claude.json");
        sb.Write("plugdir/plugins/cache/housecarl/1.0/server/housecarl-mcp.exe", "x");
        Assert.Contains("plugins", Concord.Core.HouseCarl.HouseCarlClient.FindServer(Path.Combine(sb.Root, "nohome"), Path.Combine(sb.Root, "plugdir"), sb.Root),
            "a Claude Code plugin install");
    }

    [Test]
    public static void Setup_without_houseCARL_is_a_check_line_not_a_crash()
    {
        using var sb = new Sandbox();
        var before = Environment.GetEnvironmentVariable("CONCORD_HOUSECARL");
        Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", Path.Combine(sb.Root, "no-housecarl.exe"));
        try
        {
            var r = Preflight.Run(new Instance(sb.Root), "Test");
            // recommended, not required (guione1221, the user 21 Dec): a row of what it adds, no block
            Assert.True(r.Checks.Any(c => c.Id == "housecarl" && c.Status == "info" && c.Group != "required"), "the not-found row");
            Assert.False(r.Checks.Any(c => c.Group == "required" && c.Id == "housecarl"), "houseCARL missing blocks nothing");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", before); }
    }

    private static Sandbox HelperMenu() => new(new Dictionary<string, string>
    {
        ["mods/Helper Mod/MCM/Config/Helper_Id/config.json"] =
            "{\"modName\":\"Helper_Id\",\"displayName\":\"Helper Shown\",\"pages\":[{\"pageDisplayName\":\"Main\",\"content\":[" +
            "{\"id\":\"iSize:General\",\"text\":\"Size\",\"type\":\"slider\",\"valueOptions\":{\"min\":0,\"max\":10,\"step\":1}}]}]}",
        ["mods/Helper Mod/MCM/Config/Helper_Id/settings.ini"] = "[General]\niSize=1\n",
    });

    [Test]
    public static void Mcm_helper_user_values_come_from_the_modName_file()
    {
        // MCM Helper keeps the user's values in MCM\Settings\<modName>.ini (the MCM\Config folder), not <displayName>.ini
        using var sb = HelperMenu();
        sb.Write("mods/Helper Mod/MCM/Settings/Helper_Id.ini", "[General]\niSize=2\n");
        sb.Run("extract");
        var text = sb.Run("sheet", "Helper Mod").Text;
        Assert.Contains("live=2", text, $"the user's value is read ({text.Trim()})");
        Assert.Contains("MCM\\Settings\\helper_id.ini", text, "delivered to the file MCM Helper reads");
        Assert.True(!text.Contains("Helper Shown.ini"), "not the display name");
    }

    [Test]
    public static void Mcm_helper_user_values_only_in_overwrite_are_read()
    {
        // the game writes MCM\Settings\*.ini, so in a stock MO2 setup they exist only in overwrite
        using var sb = HelperMenu();
        sb.Write("overwrite/MCM/Settings/Helper_Id.ini", "[General]\niSize=3\n");
        var text = sb.Run("sheet", "Helper Mod").Text;
        Assert.Contains("live=3", text, $"the overwrite value is read ({text.Trim()})");
    }

    [Test]
    public static void Setup_is_tested_against_the_houseCARL_in_use()
    {
        Assert.Equal("2.2", string.Join(".", Preflight.TestedHouseCarl.Split('.').Take(2)), "houseCARL 2.2.x is what the 18 Dec rounds ran on");
    }
}
