using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Vfs;
using Concord.Core.Verify;
using Concord.Core.Work;
using static Concord.Tests.NexusContentsFixtures;

namespace Concord.Tests;

/// <summary>Lane wontstart: concord wontstart. One made-up list per fault, one with three, a healthy one, one without SKSE,
/// one without a log; and wontstart off with its undo.</summary>
public static class WontStartTests
{
    private const string GameVersion = "1.6.1170.0";
    private static readonly DateTime Now = new(2026, 12, 24, 3, 0, 0);
    private static readonly HashSet<string> None = [];
    private static readonly string[] Base = ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];

    /// <summary>A healthy list: game 1.6.1170, SKSE for it, Address Library, one SKSE plugin that needs it, a crash logger,
    /// SKSE's log, one mod with a plugin. Each test breaks its own part.</summary>
    internal sealed class Rig : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-wontstart-").FullName;
        public string Game = GameVersion;
        public string? Catalog;
        public List<GoodMark> Marks = [];
        private readonly List<string> _mods = [], _plugins = [];

        public Rig()
        {
            File.WriteAllText(P("ModOrganizer.ini"), $"[General]\ngamePath={P("game").Replace('\\', '/')}\nselected_profile=Test\n");
            Bytes("game/SkyrimSE.exe", [1]);
            Bytes("game/skse64_loader.exe", [1]);
            Bytes("game/skse64_1_6_1170.dll", [1]);
            foreach (var m in Base) Bytes("game/Data/" + m, Plugin());
            Mod("Address Library");
            Bytes("mods/Address Library/SKSE/Plugins/versionlib-1-6-1170-0.bin", Library(1, 6, 1170));
            Mod("Dll Mod");
            Bytes("mods/Dll Mod/SKSE/Plugins/DllMod.dll", Dll(1));
            Mod("Crash Logger");
            Bytes("mods/Crash Logger/SKSE/Plugins/CrashLogger.dll", Dll(1));
            Mod("Lanterns", ("Lantern.esp", Plugin("Skyrim.esm")));
            Log("DllMod.dll", "CrashLogger.dll");
            Directory.CreateDirectory(P("overwrite"));
        }

        public string P(string rel) => TestSupport.Fence.Own(Root, Path.Combine(Root, rel.Replace('/', Path.DirectorySeparatorChar)));
        public string Profile => P("profiles/Test");
        public string MyGames => P("My Games");

        public void Bytes(string rel, byte[] b)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(P(rel))!);
            File.WriteAllBytes(P(rel), b);
        }

        public void Mod(string name, params (string File, byte[] Bytes)[] plugins) => Mod(name, true, true, plugins);

        public void Mod(string name, bool on, bool ticked, params (string File, byte[] Bytes)[] plugins)
        {
            Directory.CreateDirectory(P("mods/" + name));
            _mods.Insert(0, (on ? "+" : "-") + name);
            foreach (var (f, b) in plugins)
            {
                Bytes($"mods/{name}/{f}", b);
                if (on) _plugins.Add((ticked ? "*" : "") + f);
            }
            Directory.CreateDirectory(Profile);
            File.WriteAllText(P("profiles/Test/modlist.txt"), "# MO2\r\n" + string.Concat(_mods.Select(m => m + "\r\n")));
            File.WriteAllText(P("profiles/Test/plugins.txt"), "# MO2\r\n" + string.Concat(_plugins.Select(m => m + "\r\n")));
        }

        /// <summary>SKSE's log, a minute after the DLLs; "X.dll!reason" = that one failed.</summary>
        public void Log(params string[] dlls)
        {
            var sb = new StringBuilder($"SKSE64 runtime: initialize (version = 2.2.6 {Concord.Core.Extract.SkseDll.Pack(Game):X8} 0, os = 6.2 (9200))\n");
            foreach (var d in dlls.Select(x => x.Split('!')))
                sb.Append($"checking plugin {d[0]}\n").Append($"plugin {d[0]} (00000001 {Path.GetFileNameWithoutExtension(d[0])} 00000001) {(d.Length > 1 ? d[1] : "loaded correctly")} (handle {(d.Length > 1 ? 0 : 1)})\n");
            Bytes("My Games/SKSE/skse64.log", Encoding.ASCII.GetBytes(sb.ToString()));
            File.SetLastWriteTime(P("My Games/SKSE/skse64.log"), DateTime.Now.AddMinutes(1));
        }

        public void CrashLog(DateTime at, string location, string uptime) => Bytes($"My Games/SKSE/crash-{at:yyyy-MM-dd-HH-mm-ss}.log", Encoding.ASCII.GetBytes(
            $"Skyrim SSE v1.6.1170\nCrashLoggerSSE v1-15-0-0\nCRASH TIME: {at:yyyy-MM-dd HH:mm:ss}\n\nUnhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF6B3684D9F {location}\tcmp [rdi], eax\n\nSYSTEM SPECS:\n\tProcess Uptime: {uptime} (1ms)\n"));

        public void Save(DateTime at)
        {
            Bytes("My Games/Saves/Save1.ess", [1]);
            File.SetLastWriteTime(P("My Games/Saves/Save1.ess"), at);
        }

        public WontStartReport Run()
        {
            WontStart.FileVersion = f => Path.GetFileName(f) is "SkyrimSE.exe" or "SkyrimVR.exe" ? Game
                : Path.GetFileName(f).StartsWith("skse64_") ? "0.2.2.6"
                : Path.GetFileName(f).StartsWith("sksevr_") ? "0.2.0.12" : null;
            try { return WontStart.Run(new Instance(Root).Profile("Test"), new WontStartInput { MyGames = MyGames, Now = Now, Marks = Marks, CatalogDir = Catalog }); }
            finally { WontStart.FileVersion = WontStart.WindowsVersion; }
        }

        public void Dispose()
        {
            try { Directory.Delete(TestSupport.Fence.Own(Path.GetTempPath(), Root), true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ------------------------------------------------------------------------------------------------ made-up files

    internal static byte[] Plugin(params string[] masters) => Plugin(1.7f, 0, masters);

    internal static byte[] Plugin(float version, uint flags, params string[] masters)
    {
        byte[] body = [.. EspBuilder.Sub("HEDR", [.. EspBuilder.F32(version), .. EspBuilder.U32(0, 0x800)])];
        foreach (var m in masters) body = [.. body, .. EspBuilder.Sub("MAST", EspBuilder.Z(m)), .. EspBuilder.Sub("DATA", new byte[8])];
        return EspBuilder.Record("TES4", 0, body, flags);
    }

    /// <summary>Address Library, format 2, with one entry (id 1 at offset 1).</summary>
    private static byte[] Library(int a, int b, int c) =>
        [.. EspBuilder.U32(2, (uint)a, (uint)b, (uint)c, 0, 12), .. Encoding.ASCII.GetBytes("SkyrimSE.exe"), .. EspBuilder.U32(8, 1), 0x11, 1, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>A 64-bit DLL with nothing but SKSE's version data; independence 1 = it uses Address Library.</summary>
    private static byte[] Dll(uint independence)
    {
        var b = new byte[0x800];
        void W(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), v);
        void H(int o, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o), v);
        const int pe = 0x40, opt = pe + 24, sec = opt + 240, raw = 0x200, va = 0x1000;
        b[0] = (byte)'M'; b[1] = (byte)'Z';
        W(0x3C, pe); W(pe, 0x4550); H(pe + 4, 0x8664); H(pe + 6, 1); H(pe + 20, 240);
        H(opt, 0x20B); W(opt + 112, va); W(opt + 116, 0x80);                                  // the export table
        W(sec + 8, 0x600); W(sec + 12, va); W(sec + 16, 0x600); W(sec + 20, raw);             // one section
        W(raw + 20, 1); W(raw + 24, 1); W(raw + 28, va + 0x40); W(raw + 32, va + 0x44); W(raw + 36, va + 0x48);
        W(raw + 0x40, va + 0x100); W(raw + 0x44, va + 0x50);
        Encoding.ASCII.GetBytes("SKSEPlugin_Version").CopyTo(b, raw + 0x50);
        W(raw + 0x100, 1); W(raw + 0x100 + 776, independence);
        return b;
    }

    /// <summary>The list's only finding, in this check with this severity.</summary>
    private static WontStartFinding Only(WontStartReport r, int check, string severity)
    {
        Assert.Equal(1, r.Findings.Count, "one finding and no more: " + string.Join(" | ", r.Findings.Select(f => $"{f.Check} {f.Title}")));
        Assert.Equal(check, r.Findings[0].Check, "the check");
        Assert.Equal(severity, r.Findings[0].Severity, "the severity");
        return r.Findings[0];
    }

    private static (int Exit, string Out, string Err) Cli(params string[] args)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        return (Concord.Cli.Program.RunCatalog(args, o, e), o.ToString(), e.ToString());
    }

    /// <summary>What "The game does not start" in "What do you see in the game?" says about the healthy list.</summary>
    internal static SymptomReport NoStartOfAHealthyList()
    {
        using var rig = new Rig();
        WontStart.FileVersion = f => Path.GetFileName(f) == "SkyrimSE.exe" ? rig.Game : Path.GetFileName(f).StartsWith("skse64_") ? "0.2.2.6" : null;
        var profile = new Instance(rig.Root).Profile("Test");
        try { return Symptoms.Run(Symptoms.Load().First(s => s.Id == "no-start"), profile, VirtualData.Build(profile), new WontStartInput { MyGames = rig.MyGames, Now = Now }); }
        finally { WontStart.FileVersion = WontStart.WindowsVersion; }
    }

    // ------------------------------------------------------------------------------------------------ the list as a whole

    [Test]
    public static void A_healthy_list_reports_nothing_and_does_not_guess()
    {
        using var rig = new Rig();
        var r = rig.Run();
        Assert.Equal(0, r.Findings.Count, "nothing to report: " + string.Join(" | ", r.Findings.Select(f => f.Title + ": " + f.What)));
        Assert.Equal(8, r.Checks.Count, "eight checks ran");
        Assert.True(r.Checks.All(c => c.State == "ok"), "all are ok: " + string.Join(" | ", r.Checks.Select(c => c.State)));
        Assert.Contains("Concord does not know why", r.Answer, "it names no cause");
        Assert.True(r.Logs.Count > 1 && r.Logs.Any(l => l.Path.EndsWith("skse64.log") && l.There), "the logs to look at are named");
        Assert.True(r.NotChecked.Count > 0, "it says what it did not check");
        Assert.Equal("2.2.6", r.Skse, "SKSE's version");
    }

    [Test]
    public static void Three_faults_come_in_the_order_of_the_checks_with_what_stops_first()
    {
        using var rig = new Rig();
        rig.Mod("Needy", ("Needy.esp", Plugin("Gone.esm")));                                               // 4 stops
        rig.Log("DllMod.dll!disabled, incompatible with current version of the game", "CrashLogger.dll");  // 7 may
        File.Move(rig.P("game/skse64_1_6_1170.dll"), rig.P("game/skse64_1_5_97.dll"));                     // 2 stops
        var r = rig.Run();
        Assert.Equal("2,4,7", string.Join(",", r.Findings.Select(f => f.Check)), "the order");
        Assert.Equal((2, 1), (r.Stops, r.May), "two stop it, one may");
        Assert.Contains("SKSE", r.Answer, "one answer first");
        Assert.True(!r.Answer.Contains("Gone.esm"), "and only one");
    }

    [Test]
    public static void What_stops_the_start_comes_before_an_earlier_check_that_only_may()
    {
        using var rig = new Rig();
        // nobody says he needs Address Library: "may"; the master of a later check stops
        rig.Bytes("mods/Dll Mod/SKSE/Plugins/DllMod.dll", Dll(0));
        rig.Bytes("mods/Crash Logger/SKSE/Plugins/CrashLogger.dll", Dll(0));
        rig.Log("DllMod.dll", "CrashLogger.dll");
        File.Delete(rig.P("mods/Address Library/SKSE/Plugins/versionlib-1-6-1170-0.bin"));
        rig.Mod("Needy", ("Needy.esp", Plugin("Gone.esm")));
        var r = rig.Run();
        Assert.Equal("4,3", string.Join(",", r.Findings.Select(f => f.Check)), "the certain one first");
        Assert.Contains("Gone.esm", r.Answer, "it is the answer");
    }

    // ------------------------------------------------------------------------------------------------ 1 the game

    [Test]
    public static void A_missing_exe_or_master_file_of_the_game_stops_the_start()
    {
        using (var rig = new Rig())
        {
            File.Delete(rig.P("game/Data/Dawnguard.esm"));
            var f = Only(rig.Run(), 1, WontStart.Stops);
            Assert.Contains("Dawnguard.esm", f.Title + f.What, "the file is named");
        }
        using (var rig = new Rig())
        {
            File.Delete(rig.P("game/SkyrimSE.exe"));
            var r = rig.Run();
            Assert.Equal((1, WontStart.Stops), (r.Findings[0].Check, r.Findings[0].Severity), "no game file");
            Assert.True(r.Findings.Skip(1).All(f => f.Severity == WontStart.Unknown), "SKSE and Address Library cannot be judged then");
        }
    }

    [Test]
    public static void An_unreadable_game_version_is_could_not_check()
    {
        using var rig = new Rig { Game = "?" };
        var r = rig.Run();
        Assert.True(r.Findings.Any(f => f.Check == 1) && r.Findings.All(f => f.Severity == WontStart.Unknown), "none is called broken");
        Assert.Equal("could not check,could not check,could not check", string.Join(",", r.Checks.Take(3).Select(c => c.State)), "nor fine");
        Assert.Contains("could not check", r.Answer, "the answer says so");
    }

    // ------------------------------------------------------------------------------------------------ 2 SKSE

    [Test]
    public static void SKSE_for_another_game_version_stops_the_start()
    {
        using var rig = new Rig();
        File.Move(rig.P("game/skse64_1_6_1170.dll"), rig.P("game/skse64_1_6_640.dll"));
        var f = Only(rig.Run(), 2, WontStart.Stops);
        Assert.Contains("1.6.640", f.What, "what it is for");
        Assert.Contains("1.6.1170", f.What, "what the game is");
    }

    [Test]
    public static void A_list_with_SKSE_plugins_and_no_SKSE_is_told_so()
    {
        using var rig = new Rig();
        File.Delete(rig.P("game/skse64_1_6_1170.dll"));
        File.Delete(rig.P("game/skse64_loader.exe"));
        Assert.Equal("skse-missing", Only(rig.Run(), 2, WontStart.Stops).Kind, "no SKSE");
    }

    [Test]
    public static void A_list_without_SKSE_and_without_SKSE_plugins_is_fine()
    {
        using var rig = new Rig();
        File.Delete(rig.P("game/skse64_1_6_1170.dll"));
        File.Delete(rig.P("game/skse64_loader.exe"));
        foreach (var m in new[] { "Address Library", "Dll Mod", "Crash Logger" }) Directory.Delete(rig.P("mods/" + m + "/SKSE"), true);
        File.Delete(rig.P("My Games/SKSE/skse64.log"));
        var r = rig.Run();
        Assert.True(r.Findings.All(f => f.Check == 8 && f.Severity == WontStart.Unknown), "at most the crash logger is asked for: " + string.Join(" | ", r.Findings.Select(f => f.Title)));
        Assert.Equal("not needed,not needed,not needed", string.Join(",", r.Checks.Where(c => c.Number is 2 or 3 or 7).Select(c => c.State)), "the SKSE checks do not apply");
    }

    /// <summary>.NET Script Framework writes the crash logs of many lists for 1.5.97, into its own folder; on 1.6 it does not run.</summary>
    [Test]
    public static void NET_Script_Framework_is_a_crash_logger_before_1_6()
    {
        using var rig = new Rig();
        Directory.Delete(rig.P("mods/Crash Logger/SKSE"), true);
        rig.Bytes("overwrite/NetScriptFramework/Crash/old.txt", [1]);
        string Eight() => string.Join(",", rig.Run().Findings.Where(f => f.Check == 8).Select(f => f.Kind));
        rig.Game = "1.5.97.0";
        Assert.Equal("no-crash-logger", Eight(), "old logs in Overwrite are no crash logger");
        rig.Bytes("mods/Dll Mod/NetScriptFramework/Plugins/Some.dll", [1]);
        Assert.True(Eight() != "other-crash-logger", "a mod with a plugin for it is not the framework: " + Eight());
        rig.Bytes("mods/Dll Mod/NetScriptFramework/NetScriptFramework.config.txt", [1]);
        Assert.Equal("other-crash-logger", Eight(), "1.5.97");
        rig.Game = GameVersion;
        Assert.Equal("no-crash-logger", Eight(), "1.6");
    }

    [Test]
    public static void SKSE_in_a_mods_Root_folder_counts_and_a_missing_loader_is_named()
    {
        using var rig = new Rig();
        rig.Mod("SKSE");
        Directory.CreateDirectory(rig.P("mods/SKSE/Root"));
        foreach (var f in new[] { "skse64_loader.exe", "skse64_1_6_1170.dll" }) File.Move(rig.P("game/" + f), rig.P("mods/SKSE/Root/" + f));
        Assert.Equal(0, rig.Run().Findings.Count, "Root Builder's place");
        File.Delete(rig.P("mods/SKSE/Root/skse64_loader.exe"));
        Assert.Contains("skse64_loader.exe", Only(rig.Run(), 2, WontStart.Stops).Title, "the start program");
    }

    // ------------------------------------------------------------------------------------------------ 3 Address Library

    [Test]
    public static void A_missing_Address_Library_stops_the_start_when_a_plugin_says_it_needs_it()
    {
        using var rig = new Rig();
        File.Move(rig.P("mods/Address Library/SKSE/Plugins/versionlib-1-6-1170-0.bin"), rig.P("mods/Address Library/SKSE/Plugins/versionlib-1-6-640-0.bin"));
        var f = Only(rig.Run(), 3, WontStart.Stops);
        Assert.Contains("1.6.640", f.What, "the version it has");
        Assert.True(f.What.Contains("DllMod.dll") || f.What.Contains("CrashLogger.dll"), "who needs it");
    }

    [Test]
    public static void An_Address_Library_file_with_the_wrong_content_is_found()
    {
        using var rig = new Rig();
        rig.Bytes("mods/Address Library/SKSE/Plugins/versionlib-1-6-1170-0.bin", Library(1, 6, 640));
        var f = Only(rig.Run(), 3, WontStart.Stops);
        Assert.Contains("1.6.640", f.What, "a renamed file");
        Assert.Equal("Address Library", f.Mod, "the mod");
        rig.Bytes("mods/Address Library/SKSE/Plugins/versionlib-1-6-1170-0.bin", [1, 2, 3]);
        Assert.Equal("address-library-damaged", Only(rig.Run(), 3, WontStart.Stops).Kind, "a broken file");
    }

    // ------------------------------------------------------------------------------------------------ 4 masters

    [Test]
    public static void A_master_nobody_has_names_the_mod_that_needs_it_and_offers_to_turn_it_off()
    {
        using var rig = new Rig();
        rig.Mod("Needy", ("Needy.esp", Plugin("Skyrim.esm", "Gone.esm")));
        var f = Only(rig.Run(), 4, WontStart.Stops);
        Assert.Contains("Gone.esm", f.Title, "the master");
        Assert.Equal("master-missing", f.Kind, "missing");
        Assert.Equal("Needy", f.Mod, "the mod");
        Assert.Null(f.Link, "no guess where it comes from");
        Assert.Equal("wontstart off --needs Gone.esm", string.Join(" ", f.Fixes.Single().Command), "the button");
    }

    [Test]
    public static void A_missing_master_names_its_mod_when_the_saved_Nexus_pages_know_it()
    {
        using var rig = new Rig();
        rig.Mod("Needy", ("Needy.esp", Plugin("Gone.esm")));
        rig.Catalog = rig.P("catalogue");
        Directory.CreateDirectory(rig.P("in"));
        var page = WritePageEnvelope(rig.P("in"), 9101, PageData(9101, "The Gone Mod", [new FileRow(501, "Main", "MAIN", 1700000000)]), "2026-03-05T10:00:00Z");
        var files = WriteContentsEnvelope(rig.P("in"), 9101, 501, WholeListing(Listing(9101, 501, ["Data/Gone.esm"]), 1), "2026-03-05T10:00:00Z");
        var (exit, _, err) = Cli("--store", rig.Catalog, "import", page, files, "--format", "json");
        Assert.Equal(0, exit, "import: " + err);
        var f = Only(rig.Run(), 4, WontStart.Stops);
        Assert.Contains("The Gone Mod", f.What + f.Do, "the mod's name");
        Assert.Contains("mods/9101", f.Link ?? "", "its page");
    }

    [Test]
    public static void A_master_that_is_unticked_or_in_a_mod_that_is_off_offers_to_turn_it_on()
    {
        using (var rig = new Rig())
        {
            rig.Mod("Core", true, false, ("Core.esm", Plugin()));
            rig.Mod("Needy", ("Needy.esp", Plugin("Core.esm")), ("Needy2.esp", Plugin("Core.esm")));
            var f = Only(rig.Run(), 4, WontStart.Stops);
            Assert.Equal("master-unticked", f.Kind, "unticked");
            Assert.Equal("mo2 set --plugin Core.esm --on", string.Join(" ", f.Fixes[0].Command), "tick it");
            Assert.Equal(2, f.Plugins.Count, "both that need it");
        }
        using (var rig = new Rig())
        {
            rig.Mod("Core", false, false, ("Core.esm", Plugin()));
            rig.Mod("Needy", ("Needy.esp", Plugin("Core.esm")));
            var f = Only(rig.Run(), 4, WontStart.Stops);
            Assert.Equal("master-mod-off", f.Kind, "in a mod that is off");
            Assert.Equal("mo2 set --mod Core --on --with-plugins", string.Join(" ", f.Fixes[0].Command), "turn the mod on");
        }
    }

    [Test]
    public static void A_damaged_plugin_may_stop_the_start()
    {
        using var rig = new Rig();
        rig.Mod("Broken", ("Broken.esp", []));
        var f = Only(rig.Run(), 4, WontStart.May);
        Assert.Contains("Broken.esp", f.Title, "the plugin");
        Assert.Equal("Broken", f.Mod, "the mod");
    }

    // ------------------------------------------------------------------------------------------------ 5, 6

    [Test]
    public static void One_full_plugin_too_many_may_stop_the_start_and_the_last_slot_does_not()
    {
        using var rig = new Rig();
        // the game's five and Lantern.esp are there already
        rig.Mod("Many", Enumerable.Range(0, EslSlots.FullLimit - 6).Select(i => ($"Many{i}.esp", Plugin())).ToArray());
        Assert.Equal(0, rig.Run().Findings.Count, "the last slot is still free to use");
        rig.Mod("One More", ("Last.esp", Plugin()));
        Assert.Equal("too-many-full", Only(rig.Run(), 5, WontStart.May).Kind, "one more is too many");
    }

    [Test]
    public static void Too_many_light_plugins_may_stop_the_start()
    {
        using var rig = new Rig();
        rig.Mod("Many", Enumerable.Range(0, EslSlots.LightLimit + 2).Select(i => ($"L{i}.esp", Plugin(1.7f, 0x200))).ToArray());
        var f = Only(rig.Run(), 5, WontStart.May);
        Assert.Equal("too-many-light", f.Kind, "light ones");
        Assert.Contains("2 light plugins", f.Title, "how many too many");
    }

    [Test]
    public static void A_plugin_for_a_newer_game_may_stop_an_older_one_unless_the_backport_is_there()
    {
        using var rig = new Rig { Game = "1.6.640.0" };
        File.Move(rig.P("game/skse64_1_6_1170.dll"), rig.P("game/skse64_1_6_640.dll"));
        rig.Bytes("mods/Address Library/SKSE/Plugins/versionlib-1-6-640-0.bin", Library(1, 6, 640));
        rig.Log("DllMod.dll", "CrashLogger.dll");
        rig.Mod("New Mod", ("New.esp", Plugin(1.71f, 0)));
        var f = Only(rig.Run(), 6, WontStart.May);
        Assert.Contains("New.esp", f.Title + f.What, "the plugin");
        Assert.Equal("New Mod", f.Mod, "the mod");
        rig.Mod("BEES");
        rig.Bytes("mods/BEES/SKSE/Plugins/BackportedESLSupport.dll", Dll(1));
        rig.Log("DllMod.dll", "CrashLogger.dll", "BackportedESLSupport.dll");
        Assert.Equal(0, rig.Run().Findings.Count, "with the backport it is fine");
    }

    // ------------------------------------------------------------------------------------------------ 7 SKSE's log

    [Test]
    public static void A_DLL_that_SKSE_turned_away_is_named_with_SKSEs_words()
    {
        using var rig = new Rig();
        rig.Log("DllMod.dll!disabled, incompatible with current version of the game", "CrashLogger.dll", "Removed.dll!couldn't load plugin");
        var f = Only(rig.Run(), 7, WontStart.May);
        Assert.Contains("DllMod.dll", f.Title, "the DLL; one that is gone from the list does not count");
        Assert.Contains("incompatible with current version", f.What, "SKSE's words");
        Assert.Equal("Dll Mod", f.Mod, "the mod");
        Assert.Equal("mo2 set --mod Dll Mod --off --with-plugins", string.Join(" ", f.Fixes.Single().Command), "the button");
        // the player put a new file in after that start: the old log says nothing about it
        File.SetLastWriteTime(rig.P("mods/Dll Mod/SKSE/Plugins/DllMod.dll"), DateTime.Now.AddHours(1));
        Assert.True(rig.Run().Findings.All(x => x.Severity == WontStart.Unknown), "a newer DLL is not judged by the old log");
    }

    [Test]
    public static void Without_SKSEs_log_the_answer_is_could_not_check_and_not_fine()
    {
        using var rig = new Rig();
        File.Delete(rig.P("My Games/SKSE/skse64.log"));
        var r = rig.Run();
        Only(r, 7, WontStart.Unknown);
        Assert.Equal(WontStart.Unknown, r.Checks.Single(c => c.Number == 7).State, "the check's own line");
        Assert.Contains("could not check", r.Answer, "the answer says so");
        rig.Log();
        Only(rig.Run(), 7, WontStart.Unknown);
    }

    [Test]
    public static void SKSEs_log_of_another_profile_does_not_count()
    {
        using var rig = new Rig();
        rig.Log("DllMod.dll!disabled, incompatible with current version of the game");
        var at = File.GetLastWriteTimeUtc(rig.P("My Games/SKSE/skse64.log"));
        rig.Bytes($"logs/usvfs-{at.AddMinutes(-5):yyyy-MM-dd_HH-mm-ss}.log", Encoding.ASCII.GetBytes($"inithooks called for SkyrimSE.exe\n{rig.P("profiles")}\\Other\\plugins.txt\n"));
        File.SetLastWriteTimeUtc(Directory.GetFiles(rig.P("logs")).Single(), at.AddMinutes(1));
        Assert.Contains("Other", Only(rig.Run(), 7, WontStart.Unknown).What, "whose log it is");
    }

    [Test]
    public static void SKSEs_log_of_another_copy_of_the_game_does_not_count()
    {
        using var rig = new Rig();
        rig.Log("DllMod.dll!disabled, incompatible with current version of the game");
        var log = rig.P("My Games/SKSE/skse64.log");
        var at = File.GetLastWriteTimeUtc(log);
        File.WriteAllText(log, File.ReadAllText(log).Replace("checking plugin", "plugin directory = C:\\Another Skyrim\\Data\\SKSE\\Plugins\\\nchecking plugin"));
        File.SetLastWriteTimeUtc(log, at);
        Assert.Contains("another copy of the game", Only(rig.Run(), 7, WontStart.Unknown).What, "says why");
    }

    // ------------------------------------------------------------------------------------------------ 8 the crash log

    [Test]
    public static void A_crash_at_the_start_counts_only_when_it_is_newer_than_the_last_good_start()
    {
        using var rig = new Rig();
        rig.CrashLog(Now.AddHours(-1), "DllMod.dll+0012345", "00:00:14");
        rig.Save(Now.AddDays(-1));
        var f = Only(rig.Run(), 8, WontStart.May);
        Assert.Equal("Dll Mod", f.Mod, "the DLL's mod");
        rig.Save(Now.AddMinutes(-30));
        Assert.Equal(0, rig.Run().Findings.Count, "a save after it: the game ran since");
        rig.Save(Now.AddDays(-1));
        rig.Marks = [new GoodMark { When = Now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ss"), Profile = "Test" }];
        Assert.Equal(0, rig.Run().Findings.Count, "a good mark after it");
    }

    [Test]
    public static void A_crash_in_the_game_itself_names_no_mod_and_a_late_crash_is_no_failed_start()
    {
        using var rig = new Rig();
        rig.CrashLog(Now.AddHours(-1), "SkyrimSE.exe+01B4D9F", "00:00:14");
        Assert.Null(Only(rig.Run(), 8, WontStart.May).Mod, "no guess");
        rig.CrashLog(Now.AddMinutes(-20), "SkyrimSE.exe+01B4D9F", "00:41:14");
        Assert.Equal(0, rig.Run().Findings.Count, "41 minutes in: the start was fine");
    }

    // ------------------------------------------------------------------------------------------------ off and undo

    private static (Rig Rig, Workspace Ws) Chain()
    {
        var rig = new Rig();
        rig.Mod("Needy", ("Needy.esp", Plugin("Gone.esm")), ("Patch.esp", Plugin("needy.esp")), ("PatchOfPatch.esp", Plugin("Patch.esp")));
        rig.Mod("Damaged", ("Damaged.esp", []));
        var root = rig.P("ws");
        Workspace.Init(new Instance(rig.Root), "Test", root);
        return (rig, Workspace.Open(root));
    }

    private static (int Code, string Out, string Err) Off(Workspace ws, ISet<string> running, params string[] kv)
    {
        var o = new Dictionary<string, string> { ["json"] = "true" };
        for (var i = 0; i < kv.Length; i += 2) o[kv[i]] = kv[i + 1];
        var (so, se) = (new StringWriter(), new StringWriter());
        var (a, b) = (Console.Out, Console.Error);
        Console.SetOut(so);
        Console.SetError(se);
        try { return (Concord.Cli.Program.RunWontStartOff(ws, o, running, Now), so.ToString(), se.ToString()); }
        catch (InvalidOperationException e) { return (1, so.ToString(), e.Message); }
        finally { Console.SetOut(a); Console.SetError(b); }
    }

    private static string Field(string json, string name) => JsonDocument.Parse(json).RootElement.GetProperty(name).GetString()!;

    [Test]
    public static void Off_takes_everything_that_needs_the_master_in_one_step_and_undo_gives_the_same_bytes()
    {
        var (rig, ws) = Chain();
        using (rig)
        {
            var file = Path.Combine(rig.Profile, "plugins.txt");
            var before = File.ReadAllBytes(file);
            var mods = File.ReadAllBytes(Path.Combine(rig.Profile, "modlist.txt"));
            var lockFile = rig.P("lock.txt");
            var (code, text, err) = Off(ws, None, "needs", "GONE.esm");
            Assert.Equal(0, code, "the preview: " + err);
            foreach (var p in new[] { "Needy.esp", "Patch.esp", "PatchOfPatch.esp" }) Assert.Contains(p, text, "the preview names it");
            Assert.Contains("Damaged.esp", text, "one whose needs are not known is named");
            Assert.True(File.ReadAllBytes(file).SequenceEqual(before), "a preview changes nothing");
            var (code2, text2, err2) = Off(ws, None, "needs", "GONE.esm", "apply", "true", "sha", Field(text, "sha"), "lock", lockFile, "holder", "test");
            Assert.Equal(0, code2, "the change: " + err2);
            Assert.Equal("# MO2|*Lantern.esp|Needy.esp|Patch.esp|PatchOfPatch.esp|*Damaged.esp|", File.ReadAllText(file).Replace("\r\n", "|"), "three ticks gone, nothing else");
            Assert.True(File.ReadAllBytes(Path.Combine(rig.Profile, "modlist.txt")).SequenceEqual(mods), "the mods stay on");
            Assert.True(rig.Run().Findings.All(f => f.Kind != "master-missing"), "the missing master is no fault any more");
            Mo2Edit.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Ledger.FileFor(ws.Root), Field(text2, "id"), lockFile, "test", None, "user", Now.AddMinutes(1));
            Assert.True(File.ReadAllBytes(file).SequenceEqual(before), "undo: byte for byte");
        }
    }

    [Test]
    public static void Off_refuses_a_changed_list_a_missing_preview_and_a_running_MO2()
    {
        var (rig, ws) = Chain();
        using (rig)
        {
            var file = Path.Combine(rig.Profile, "plugins.txt");
            string Sha() => Field(Off(ws, None, "plugin", "Needy.esp").Out, "sha");
            var old = Sha();
            var lockFile = rig.P("lock.txt");
            Assert.Contains("preview first", Off(ws, None, "plugin", "Needy.esp", "apply", "true").Err, "no code");
            File.AppendAllText(file, "*New.esp\r\n");
            var now = File.ReadAllBytes(file);
            Assert.Contains("changed since the preview", Off(ws, None, "plugin", "Needy.esp", "apply", "true", "sha", old, "lock", lockFile).Err, "the list changed");
            foreach (var program in new[] { "ModOrganizer", "SkyrimSE" })
            {
                var (code, _, err) = Off(ws, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { program }, "plugin", "Needy.esp", "apply", "true", "sha", Sha(), "lock", lockFile);
                Assert.True(code != 0 && err.Length > 0, program + " runs");
            }
            Assert.True(File.ReadAllBytes(file).SequenceEqual(now), "nothing was written");
            Assert.True(Off(ws, None, "plugin", "Skyrim.esm").Code != 0, "the game's own file has no tick");
            Assert.True(Off(ws, None, "needs", "Nobody.esm").Code != 0, "nothing needs it");
        }
    }

    [Test]
    public static void Undo_stops_when_somebody_changed_the_list_since()
    {
        var (rig, ws) = Chain();
        using (rig)
        {
            var lockFile = rig.P("lock.txt");
            var sha = Field(Off(ws, None, "plugin", "Needy.esp").Out, "sha");
            var id = Field(Off(ws, None, "plugin", "Needy.esp", "apply", "true", "sha", sha, "lock", lockFile, "holder", "test").Out, "id");
            var file = Path.Combine(rig.Profile, "plugins.txt");
            File.AppendAllText(file, "*Mine.esp\r\n");
            var mine = File.ReadAllBytes(file);
            var refused = false;
            try { Mo2Edit.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Ledger.FileFor(ws.Root), id, lockFile, "test", None, "user", Now.AddMinutes(1)); }
            catch (InvalidOperationException) { refused = true; }
            Assert.True(refused, "undo refuses");
            Assert.True(File.ReadAllBytes(file).SequenceEqual(mine), "the player's line stays");
        }
    }

    // ------------------------------------------------------------------------------------------------ the review of 24 Dec

    [Test]
    public static void A_mod_folder_Windows_does_not_open_is_named_and_the_other_checks_still_run()
    {
        using var rig = new Rig();
        rig.Mod("Needy", ("Needy.esp", Plugin("Gone.esm")));
        rig.Mod("Closé 日本", ("Inside.esp", Plugin("Skyrim.esm")));
        // a link whose target is gone: Windows says "path not found" as soon as it is opened
        Directory.CreateDirectory(rig.P("elsewhere"));
        Directory.Delete(rig.P("mods/Closé 日本"), true);
        Junction(rig.P("mods/Closé 日本"), rig.P("elsewhere"));
        Directory.Delete(rig.P("elsewhere"));
        var r = rig.Run();
        Assert.Contains("Gone.esm", r.Answer, "the fault that stops the start is still the answer");
        var f = r.Findings.Single(x => x.Severity == WontStart.Unknown);
        Assert.Contains("Closé 日本", f.What, "the folder nobody could look into");
    }

    private static void Junction(string link, string target)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode, "the link was made");
    }

    [Test]
    public static void A_plugin_the_game_loads_by_itself_gets_no_button_to_turn_it_off()
    {
        using var rig = new Rig { Game = "1.6.640.0" };
        File.Move(rig.P("game/skse64_1_6_1170.dll"), rig.P("game/skse64_1_6_640.dll"));
        rig.Bytes("mods/Address Library/SKSE/Plugins/versionlib-1-6-640-0.bin", Library(1, 6, 640));
        rig.Log("DllMod.dll", "CrashLogger.dll");
        File.WriteAllText(rig.P("game/Skyrim.ccc"), "ccBroken.esl\r\nccNew.esl\r\n");
        rig.Bytes("game/Data/ccBroken.esl", []);
        rig.Bytes("game/Data/ccNew.esl", Plugin(1.71f, 0));
        // loadorder.txt does not know the two yet: what needs one of them still has its master
        rig.Mod("Needy", ("Needy.esp", Plugin("ccNew.esl")));
        var r = rig.Run();
        Assert.Equal(2, r.Findings.Count, "both are found: " + string.Join(" | ", r.Findings.Select(f => f.Title)));
        Assert.True(r.Findings.All(f => f.Fixes.Count == 0), "neither has a tick, so 'wontstart off' would only refuse");
        Assert.False(r.Findings.Any(f => f.What.Contains("It is ticked")), "nor does the text say it is ticked");
    }

    [Test]
    public static void A_master_the_plugin_list_does_not_have_yet_gets_no_tick_button()
    {
        using var rig = new Rig();
        rig.Mod("Needy", ("Needy.esp", Plugin("Fresh.esm")));
        rig.Bytes("mods/Lanterns/Fresh.esm", Plugin());
        var f = Only(rig.Run(), 4, WontStart.Stops);
        Assert.False(f.Fixes.Any(x => x.Command[0] == "mo2"), "'mo2 set --plugin' finds no line for it");
        Assert.Contains("start Mod Organizer", f.Do, "what brings it into the list");
    }

    [Test]
    public static void A_DLL_put_in_after_the_start_is_not_judged_by_the_old_log_whatever_date_its_archive_gave_it()
    {
        using var rig = new Rig();
        rig.Log("DllMod.dll!disabled, incompatible with current version of the game", "CrashLogger.dll");
        File.SetLastWriteTime(rig.P("My Games/SKSE/skse64.log"), DateTime.Now.AddHours(-1));
        foreach (var dll in new[] { "mods/Dll Mod/SKSE/Plugins/DllMod.dll", "mods/Crash Logger/SKSE/Plugins/CrashLogger.dll" })
            File.SetLastWriteTime(rig.P(dll), DateTime.Now.AddYears(-1));
        Only(rig.Run(), 7, WontStart.Unknown);
    }

    [Test]
    public static void A_crash_log_without_the_games_running_time_is_not_called_a_failed_start()
    {
        using var rig = new Rig();
        rig.CrashLog(Now.AddHours(-1), "DllMod.dll+0012345", "unknown");
        var f = Only(rig.Run(), 8, WontStart.May);
        Assert.False(f.Title.Contains("at its last start"), "the log does not say when it was: " + f.Title);
        Assert.Contains("does not say how long the game had run", f.What, "said plainly");
    }

    [Test]
    public static void A_crash_before_a_newer_start_is_not_the_last_start()
    {
        using var rig = new Rig();
        // SKSE's log is written at every start; the Rig's is newer than this crash by days
        File.SetLastWriteTime(rig.P("My Games/SKSE/skse64.log"), Now);
        rig.CrashLog(Now.AddDays(-9), "DllMod.dll+0012345", "00:00:14");
        var f = rig.Run().Findings.Single(x => x.Check == 8);
        Assert.False(f.Title.Contains("at its last start"), f.Title);
        Assert.Contains("started again since", f.What, "said plainly");
    }

    [Test]
    public static void The_crash_log_in_the_list_of_logs_is_the_one_the_check_looked_at()
    {
        using var rig = new Rig();
        rig.CrashLog(Now.AddHours(-1), "SkyrimSE.exe+01B4D9F", "00:41:14");
        File.Move(Directory.GetFiles(rig.P("My Games/SKSE"), "crash-*.log").Single(), rig.P("My Games/SKSE/crash-old.log"));
        File.SetLastWriteTime(rig.P("My Games/SKSE/crash-old.log"), Now.AddYears(-1));
        rig.CrashLog(Now.AddHours(-2), "SkyrimSE.exe+01B4D9F", "00:41:14");
        Assert.True(!rig.Run().Logs.Single(l => l.Name.Contains("crash")).Path.EndsWith("crash-old.log"), "not the renamed old one");
    }

    [Test]
    public static void Skyrim_VR_is_not_told_that_its_exe_and_SKSE_are_missing()
    {
        using var rig = new Rig { Game = "1.4.15.0" };
        foreach (var f in new[] { "SkyrimSE.exe", "skse64_loader.exe", "skse64_1_6_1170.dll" }) File.Delete(rig.P("game/" + f));
        rig.Bytes("game/SkyrimVR.exe", [1]);
        rig.Bytes("game/Data/SkyrimVR.esm", Plugin());
        rig.Bytes("game/sksevr_loader.exe", [1]);
        rig.Bytes("game/sksevr_1_4_15.dll", [1]);
        rig.Bytes("mods/Address Library/SKSE/Plugins/version-1-4-15-0.csv", Encoding.UTF8.GetBytes("id,offset\n1,0.324.0\n5115,0089dc0\n"));
        var r = rig.Run();
        Assert.Equal(0, r.Stops, "nothing stops it: " + string.Join(" | ", r.Findings.Select(f => f.Title)));
        Assert.Equal("1.4.15.0", r.Game, "SkyrimVR.exe version read");
    }

    [Test]
    public static void An_empty_profile_gets_an_answer()
    {
        using var rig = new Rig();
        File.Delete(rig.P("profiles/Test/plugins.txt"));
        File.Delete(rig.P("profiles/Test/modlist.txt"));
        Assert.Equal(0, rig.Run().Stops, "no list is no fault that stops the start");
    }

    [Test]
    public static void Off_names_what_sits_in_a_folder_that_does_not_open()
    {
        var (rig, ws) = Chain();
        using var _ = rig;
        rig.Mod("Closed", ("Closed.esp", Plugin("Needy.esp")));
        File.Delete(rig.P("mods/Closed/Closed.esp"));
        Directory.Delete(rig.P("mods/Closed"), true);
        Directory.CreateDirectory(rig.P("elsewhere"));
        Junction(rig.P("mods/Closed"), rig.P("elsewhere"));
        Directory.Delete(rig.P("elsewhere"));
        rig.Run(); // writes the lists
        var (code, text, err) = Off(ws, new HashSet<string>(), "needs", "Gone.esm");
        Assert.Equal(0, code, "a preview, no stack trace: " + err);
        Assert.Contains("Closed.esp", text, "what it needs is not known, and the preview says so");
    }
}
