using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Bug report of 25 December 2026: "concord picked up 3 skse plugins saying they dont work for my version which
/// is factually untrue". A plugin that loads is never called refused: the rules are SKSE's own, and SKSE's log of the last
/// start beats them - when it speaks of this very file and this very game.</summary>
public static class SkseVerdictTests
{
    private static uint Unix(int y, int m, int d) => (uint)new DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    /// <summary>CheckPluginCompatibility of SKSE 2.3.1 (PluginManager.cpp), written down line by line; before 2.3.1 without
    /// the link-date rule.</summary>
    private static bool SkseLoads(SkseDllHeader h, uint runtime, uint skse)
    {
        if (h.DataVersion == 0 || h.Name!.Length == 0 || (h.Independence & ~7u) != 0) return false;
        var independent = (h.Independence & 3) != 0;
        if ((h.Independence & 1) != 0 && (h.IndependenceEx & 2) == 0 && skse >= SkseDll.Pack("2.3.1") && h.LinkTime is >= 520128000 and < 1748217600)
            independent = false;
        if (independent && runtime >= SkseDll.Pack("1.6.629") && (h.Independence & 4) == 0 && (h.IndependenceEx & 1) == 0) return false;
        if (!independent && !h.Compatible!.Any(c => SkseDll.Pack(c) == runtime)) return false;
        return h.XseMinimum == null || SkseDll.Pack(h.XseMinimum) <= skse;
    }

    [Test]
    public static void The_rules_say_what_SKSE_says_for_every_header()
    {
        var wrong = new List<string>();
        var n = 0;
        foreach (var (game, skse) in new[] { ("1.6.353.0", "2.1.5"), ("1.6.640.0", "2.2.3"), ("1.6.1170.0", "2.2.6"), ("1.7.104.0", "2.3.1") })
            foreach (var data in new uint[] { 0, 1, 2 })
                foreach (var name in new[] { "Test", "" })
                    foreach (var independence in Enumerable.Range(0, 9).Select(i => (uint)i))
                        foreach (var ex in new uint[] { 0, 1, 2, 3 })
                            foreach (var linked in new[] { Unix(2024, 1, 1), Unix(2025, 6, 1) })
                                foreach (var list in new[] { new List<string>(), ["1.5.97.0"], ["1.5.97.0", game] })
                                    foreach (var minimum in new[] { null, "2.0.0.0", "9.0.0.0" })
                                    {
                                        n++;
                                        var h = new SkseDllHeader("version-data", linked, data, name, "", "1.0.0.0", independence, ex, list, minimum, false);
                                        var loads = SkseLoads(h, SkseDll.Pack(game), SkseDll.Pack(skse));
                                        var said = SkseDlls.Judge(h, game, skse);
                                        if (said.Verdict != (loads ? "ok" : "refused")) wrong.Add($"{game} data {data} '{name}' {independence}/{ex} [{string.Join(",", list)}] min {minimum}: {said.Verdict} - {said.Why}");
                                    }
        Assert.Equal(0, wrong.Count, $"of {n} headers; first: {string.Join(" | ", wrong.Take(4))}");
    }

    [Test]
    public static void No_game_version_means_not_judged_and_never_refused()
    {
        var list = new SkseDllHeader("version-data", Unix(2025, 1, 1), 1, "Test", Compatible: ["1.6.1170.0"], Query: false);
        Assert.Equal("unknown", SkseDlls.Judge(list, null, null).Verdict, "a list of versions, and no game version to look for");
        Assert.Contains("did not find out your game version", SkseDlls.Judge(list, null, null).Why, "says what is missing");
        Assert.Equal("unknown", SkseDlls.Judge(new SkseDllHeader("query-only", Unix(2020, 1, 1)), null, null).Verdict, "an SE plugin");
        // an Address Library plugin for 1.6 and newer does not load on 1.5.97, and one for the old structures not from 1.6.629 on
        Assert.Equal("unknown", SkseDlls.Judge(list with { Independence = SkseDll.AddressLibraryPostAE | SkseDll.StructsPost629 }, null, null).Verdict, "Address Library");
        Assert.Equal("unknown", SkseDlls.Judge(list with { DataVersion = 0 }, null, null).Verdict, "1.5.97 does not look at the version data");
        Assert.Equal("unknown", SkseDlls.Judge(new SkseDllHeader("version-data", Unix(2025, 1, 1)), "1.6.1170.0", "2.2.6").Verdict, "version data that could not be read");
    }

    [Test]
    public static void On_1_5_97_and_VR_the_old_entry_decides()
    {
        // a plugin built for every game at once: its AE list does not name 1.5.97, and SKSE 2.0.20 never looks at it
        var both = new SkseDllHeader("version-data", Unix(2024, 1, 1), 1, "Test", Compatible: ["1.6.1170.0"], Query: true);
        Assert.Equal("ok", SkseDlls.Judge(both, "1.5.97.0", "2.0.20").Verdict, "SKSEPlugin_Query is there");
        Assert.Equal("ok", SkseDlls.Judge(both, "1.4.15.0", "2.0.12").Verdict, "VR");
        Assert.Equal("refused", SkseDlls.Judge(both with { Query = false }, "1.5.97.0", "2.0.20").Verdict, "AE only");
        Assert.Equal("unknown", SkseDlls.Judge(both with { Query = null }, "1.5.97.0", "2.0.20").Verdict, "a catalog from before 0.2.4");
        Assert.Equal(true, SkseDll.Read(Plugin("Both", ["SKSEPlugin_Load", "SKSEPlugin_Query", "SKSEPlugin_Version"]))!.Query, "read from the file");
        Assert.Equal(false, SkseDll.Read(Plugin("Ae", ["SKSEPlugin_Load", "SKSEPlugin_Version"]))!.Query, "AE only");
    }

    // what the user's window said, 25 December: file, the versions its list names, the SKSE it asks for
    private static readonly (string Mod, string File, string[] Compatible, string? Minimum)[] Reported =
    [
        ("Frozen Lakes", "frozenlakes.dll", ["1.6.318.0", "1.6.323.0", "1.6.342.0", "1.6.353.0", "1.6.629.0", "1.6.640.0", "1.6.659.1", "1.6.1130.0", "1.6.1170.0", "1.6.1179.1", "1.7.99.0", "1.7.104.0"], null),
        ("TDM Target Lock Extension Patch", "truedirectionalmovement.dll", ["1.6.1170.0"], "2.2.3.0"),
        ("Yun Archive 1.0.2 Beta MO2", "privatearchive.dll", ["1.6.640.0", "1.6.659.0", "1.6.1170.0", "1.6.1179.0"], null),
    ];

    /// <summary>A list on game 1.5.97 with SKSE 2.0.20 and the three reported plugins; old: also with the entry SKSE for 1.5.97 asks.</summary>
    private static Sandbox On1597(bool old)
    {
        var sb = new Sandbox();
        var game = Path.Combine(sb.Root, "game");
        File.WriteAllBytes(Path.Combine(game, "SkyrimSE.exe"), Versioned("1.5.97.0"));
        File.WriteAllBytes(Path.Combine(game, "skse64_1_5_97.dll"), Versioned("0.2.0.20"));
        foreach (var (mod, file, compatible, minimum) in Reported)
        {
            var b = Plugin(Path.GetFileNameWithoutExtension(file), old ? ["SKSEPlugin_Load", "SKSEPlugin_Query", "SKSEPlugin_Version"] : ["SKSEPlugin_Load", "SKSEPlugin_Version"]);
            for (var i = 0; i < compatible.Length; i++) BitConverter.GetBytes(SkseDll.Pack(compatible[i])).CopyTo(b, 0x400 + 780 + 4 * i);
            if (minimum != null) BitConverter.GetBytes(SkseDll.Pack(minimum)).CopyTo(b, 0x400 + 844);
            var dir = Directory.CreateDirectory(Path.Combine(sb.Root, "mods", mod, "SKSE", "Plugins")).FullName;
            File.WriteAllBytes(Path.Combine(dir, file), b);
        }
        var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        File.WriteAllText(list, File.ReadAllText(list) + string.Concat(Reported.Select(r => $"+{r.Mod}\n")));
        File.Delete(Path.Combine(sb.Root, "mods", "Dll Mod", "SKSE", "Plugins", "DllMod.dll"));
        Assert.Equal(0, sb.Run("extract").Code, "extract");
        return sb;
    }

    /// <summary>A PE file whose version is this one (the .NET library's, with its two version fields written over).</summary>
    private static byte[] Versioned(string version)
    {
        var b = File.ReadAllBytes(typeof(object).Assembly.Location);
        var key = Encoding.Unicode.GetBytes("FileVersion\0");
        var at = b.AsSpan().LastIndexOf(key) + key.Length;
        while (b[at] == 0) at += 2;
        var end = at;
        while (b[end] != 0) end += 2;
        Assert.True(end - at >= version.Length * 2, "room for it");
        Array.Clear(b, at, end - at);
        Encoding.Unicode.GetBytes(version).CopyTo(b, at);
        var fixedInfo = b.AsSpan().LastIndexOf(BitConverter.GetBytes(0xFEEF04BD));
        var v = version.Split('.').Select(uint.Parse).ToArray();
        BitConverter.GetBytes(v[0] << 16 | v[1]).CopyTo(b, fixedInfo + 8);
        BitConverter.GetBytes(v[2] << 16 | v[3]).CopyTo(b, fixedInfo + 12);
        return b;
    }

    /// <summary>What a player reads: the check's note, its report, the health summary and the early report.</summary>
    private static string Everywhere(Sandbox sb)
    {
        Assert.True(sb.Run("dlls", "--my-games", sb.MyGames).Code is 0 or 2, "dlls");
        Assert.Contains("\"runtime\": \"1.5.97.0\"", File.ReadAllText(sb.State("skse-dlls.json")), "the game version");
        Assert.Contains("\"skse\": \"2.0.20\"", File.ReadAllText(sb.State("skse-dlls.json")), "the SKSE version");
        return File.ReadAllText(sb.State("skse-dlls.md")) + sb.Run("health").Text;
    }

    [Test]
    public static void The_three_reported_plugins_on_1_5_97()
    {
        using (var sb = On1597(old: true))
        {
            var said = Everywhere(sb);
            foreach (var (_, file, _, _) in Reported) Assert.Equal("ok", Text(Row(sb, file), "verdict"), file + " has the entry SKSE 2.0.20 asks");
            Assert.False(said.Contains("built only for") || said.Contains("needs SKSE 2.2.3") || said.Contains("will not load on your game"), "nothing is called wrong: " + said);
            Assert.Contains("All fit your game version (1.5.97.0", said, "the health summary");
        }
        using (var sb = On1597(old: false))
        {
            var said = Everywhere(sb);
            foreach (var (_, file, _, _) in Reported)
            {
                Assert.Equal("refused", Text(Row(sb, file), "verdict"), file + " has no entry SKSE 2.0.20 can ask");
                Assert.Contains("built only for game 1.6 and newer", Text(Row(sb, file), "why"), "and says that, not a list of versions");
            }
            Assert.Contains("3 SKSE plugins will not load on your game (1.5.97.0)", said, "the health summary");
        }
    }

    [Test]
    public static void What_an_older_Concord_said_about_1_5_97_is_not_repeated()
    {
        using var sb = On1597(old: true);
        // the note and the catalogs 0.2.2 left: no word on the old entry, and its three wrong verdicts
        Everywhere(sb);
        foreach (var f in Directory.GetFiles(sb.Ws, "*.json", SearchOption.AllDirectories))
        {
            var was = File.ReadAllText(f);
            var now = System.Text.RegularExpressions.Regex.Replace(was, @",\s*""(query|bit32)"": ?(true|false)", "");
            if (now != was) File.WriteAllText(f, now);
        }
        var note = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(sb.State("skse-dlls.json")))!;
        foreach (var d in note["dlls"]!.AsArray())
        {
            var skse = d!["file"]!.GetValue<string>().EndsWith("truedirectionalmovement.dll", StringComparison.OrdinalIgnoreCase);
            (d["verdict"], d["basis"]) = ("refused", skse ? "SKSE minimum" : "runtime list");
            d["why"] = skse ? "needs SKSE 2.2.3.0; installed 2.0.20" : "built only for 1.6.640.0; the game is 1.5.97.0";
        }
        File.WriteAllText(sb.State("skse-dlls.json"), note.ToJsonString());
        var said = sb.Run("health").Text;
        Assert.False(said.Contains("will not load on your game"), "before the next check: " + said);
        Assert.Contains("Check again", said, "it says what to do");
        // the next check reads the files again
        foreach (var (_, file, _, _) in Reported) Assert.Equal("ok", Text(Row(sb, file), "verdict"), file);
        Assert.Contains("All fit your game version (1.5.97.0", sb.Run("health").Text, "after it");
    }

    [Test]
    public static void The_shop_the_game_is_from_does_not_matter()
    {
        // SKSE's number for GOG's 1.6.1179 ends in 1; the game's own file says 1.6.1179.0
        var gog = new SkseDllHeader("version-data", Unix(2025, 1, 1), 1, "Test", Compatible: ["1.6.1179.1"], Query: false);
        Assert.Equal("ok", SkseDlls.Judge(gog, "1.6.1179.0", "2.2.6").Verdict, "GOG");
    }

    [Test]
    public static void SKSEs_log_of_the_last_start_beats_the_rules()
    {
        using var sb = Game(out var runtime);
        Log(sb, runtime, "plugin Old.dll (00000001 Old 01000000) loaded correctly (handle 5)\n");
        var row = Row(sb, "old.dll");
        Assert.Equal("ok", Text(row, "verdict"), $"SKSE loaded it ({row})");
        Assert.Equal("SKSE log", Text(row, "basis"), "and Concord says how it knows");
        Assert.Contains("refused", Text(row, "rules"), "what the rules alone would have said is kept");
        Assert.Contains("Old.dll`: rules say refused", File.ReadAllText(sb.State("skse-dlls.md")), "the report lists the difference");
    }

    [Test]
    public static void A_log_of_another_game_or_an_older_file_proves_nothing()
    {
        const string line = "plugin Old.dll (00000001 Old 01000000) loaded correctly (handle 5)\n";
        using var sb = Game(out var runtime);
        Log(sb, "1.6.640.0", line);
        Assert.Equal("refused", Text(Row(sb, "old.dll"), "verdict"), "the log is from another game version");
        Assert.Contains("another", Notes(sb), "says so");
        Log(sb, runtime, line, @"C:\Another Skyrim");
        Assert.Equal("refused", Text(Row(sb, "old.dll"), "verdict"), "the log is from another copy of the game");
        Assert.Contains("another copy of the game", Notes(sb), "says so");
        Log(sb, runtime, line);
        File.SetLastWriteTime(Path.Combine(sb.MyGames, "SKSE", "skse64.log"), DateTime.Now.AddDays(-1));
        Assert.Equal("refused", Text(Row(sb, "old.dll"), "verdict"), "the DLL came after the log");
        Assert.Contains("SKSE's log does not speak of 1 DLL(s)", Notes(sb), "says so");
    }

    [Test]
    public static void The_log_speaks_of_the_file_it_saw()
    {
        using var sb = Game(out var runtime);
        Log(sb, runtime, "plugin Old.dll (00000001 Old 02000000) loaded correctly (handle 5)\n");
        Assert.Equal("refused", Text(Row(sb, "old.dll"), "verdict"), "the log names version 2, this file is version 1");
        Log(sb, runtime, "plugin Old.dll (00000001 Other 01000000) loaded correctly (handle 5)\n");
        Assert.Equal("refused", Text(Row(sb, "old.dll"), "verdict"), "the log names another plugin");

        // a second mod has another build of the same version: SKSE's word counts only while the list is as it was
        Log(sb, runtime, "plugin Old.dll (00000001 Old 01000000) loaded correctly (handle 5)\n");
        var plugins = Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "Config Mod", "SKSE", "Plugins")).FullName;
        File.WriteAllBytes(Path.Combine(plugins, "Old.dll"), [.. Plugin("Old", ["SKSEPlugin_Load", "SKSEPlugin_Version"], "1.6.640.0"), 0]);
        var long_ago = DateTime.Now.AddDays(-2);
        File.SetCreationTime(Path.Combine(plugins, "Old.dll"), long_ago);
        File.SetLastWriteTime(Path.Combine(plugins, "Old.dll"), long_ago);
        Assert.Equal(0, sb.Run("extract").Code, "extract");
        Assert.Equal("ok", Winner(sb), "the list is as it was at the last start");
        File.SetLastWriteTime(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"), DateTime.Now.AddMinutes(5));
        Assert.Equal("refused", Winner(sb), "the list changed since: the log may speak of the other mod's file");
    }

    [Test]
    public static void What_SKSE_missed_may_be_there_since()
    {
        using var sb = Game(out var runtime);
        const string line = "plugin Old.dll (00000001 Old 01000000) disabled, address library needs to be updated 0 (handle 0)\n";
        Log(sb, runtime, line);
        Assert.Contains("address library", Text(Row(sb, "old.dll"), "log"), "SKSE missed it");
        File.SetLastWriteTime(Path.Combine(sb.MyGames, "SKSE", "skse64.log"), DateTime.Now.AddMinutes(1));
        sb.Write("mods/Config Mod/SKSE/Plugins/" + Concord.Core.Formats.AddressLibrary.FileName(runtime), "x");
        File.SetLastWriteTime(Path.Combine(sb.Root, "mods", "Config Mod", "SKSE", "Plugins", Concord.Core.Formats.AddressLibrary.FileName(runtime)), DateTime.Now.AddMinutes(2));
        Assert.Equal("", Text(Row(sb, "old.dll"), "log"), "the Address Library came after the log: what it says about it is old");
    }

    [Test]
    public static void An_old_log_does_not_say_that_the_crash_logger_failed()
    {
        using var sb = Game(out var runtime);
        const string line = "checking plugin CrashLogger.dll\nplugin CrashLogger.dll (00000001 CrashLogger 01000000) disabled, incompatible with current runtime version 0 (handle 0)\n";
        var dll = Path.Combine(sb.Root, "mods", "Dll Mod", "SKSE", "Plugins", "CrashLogger.dll");
        File.WriteAllBytes(dll, Plugin("CrashLogger", ["SKSEPlugin_Load", "SKSEPlugin_Version"], "1.6.640.0"));
        bool Failed()
        {
            sb.Run("logs", "check", "--my-games", sb.MyGames);
            return File.ReadAllText(sb.State("logging.json")).Contains("crash-logger-load");
        }
        Log(sb, runtime, line);
        Assert.True(Failed(), "the log of this game and this file counts");
        Log(sb, "1.6.640.0", line);
        Assert.False(Failed(), "a log of another game version does not");
        Log(sb, runtime, line);
        File.SetLastWriteTime(dll, DateTime.Now.AddMinutes(5));
        Assert.False(Failed(), "nor one from before the file was replaced");
    }

    [Test]
    public static void The_log_of_another_SKSE_is_not_used()
    {
        using var sb = Game(out var runtime);
        Log(sb, runtime, "plugin Old.dll (00000001 Old 01000000) loaded correctly (handle 5)\n");
        File.Copy(typeof(object).Assembly.Location, Path.Combine(sb.Root, "game", $"skse64_{string.Join("_", runtime.Split('.').Take(3))}.dll"));
        Assert.Equal("refused", Text(Row(sb, "old.dll"), "verdict"), "SKSE was changed since");
        Assert.Contains("another SKSE version", Notes(sb), "says so");
    }

    [Test]
    public static void The_health_line_promises_only_what_is_known()
    {
        using var sb = Game(out var runtime);
        void Is(string verdict, string? said, string level, string say)
        {
            var row = new SkseDllRow("A Mod", "SKSE/Plugins/A.dll", true, "version-data", "A", "1.0.0.0", "2025-06-01", "Address Library", verdict, "", said);
            Json.Write(SkseDlls.FileFor(Workspace.Open(sb.Ws)), new SkseDllReport("2026-12-25T10:00:00", runtime, "2.3.1", null, null, [row], []));
            var line = Concord.Core.Verify.HealthCheck.Build(Workspace.Open(sb.Ws), DateTime.Now).Lines.Single(l => l.Area == "SKSE plugins");
            Assert.Equal(level, line.Level, line.Say);
            Assert.Contains(say, line.Say, "what it says");
        }
        Is("ok", null, "ok", "All fit your game version");
        Is("ok", "loaded correctly", "ok", "All fit your game version");
        Is("ok", "disabled, fatal error", "look", "did not load at the last start");
        Is("unknown", "disabled, fatal error", "look", "did not load at the last start");
        Is("unknown", null, "look", "cannot judge 1");
        Is("refused", null, "needs", "will not load");
    }

    [Test]
    public static void The_early_report_counts_only_what_the_log_says()
    {
        using var sb = Game(out var runtime);
        sb.FakeRecords();
        string Said(SkseDllRow row, string? game)
        {
            Json.Write(SkseDlls.FileFor(Workspace.Open(sb.Ws)), new SkseDllReport("2026-12-25T10:00:00", game, null, "skse64.log", null, [row], []));
            var (code, text) = sb.Run("report", "early");
            Assert.Equal(0, code, text);
            return File.ReadAllLines(Directory.GetFiles(sb.Ws, "early*.md", SearchOption.AllDirectories).Single()).Single(l => l.StartsWith("- SKSE plugins (", StringComparison.Ordinal));
        }
        var row = new SkseDllRow("A Mod", "SKSE/Plugins/A.dll", true, "version-data", "A", "1.0.0.0", "2025-06-01", "Address Library", "ok", "", null);
        // the log's word on this file is not used (another file since): then it is no proof that nothing failed
        Assert.Contains("0 of 1 loaded", Said(row, runtime), "nothing is known of this one");
        Assert.Contains("1 of 1 loaded", Said(row with { Log = "loaded correctly" }, runtime), "this one is proven");
        Assert.Contains("game ?, SKSE ?", Said(row, null), "a version that is not known");
    }

    private const string Loaded = "plugin Old.dll (00000001 Old 01000000) loaded correctly (handle 5)\n";

    /// <summary>A file of a mod, put there long before the last start.</summary>
    private static void Old(Sandbox sb, string rel, byte[] bytes)
    {
        var path = Path.Combine(sb.Root, "mods", rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        File.SetCreationTime(path, DateTime.Now.AddDays(-2));
        File.SetLastWriteTime(path, DateTime.Now.AddDays(-2));
    }

    private static void ListChanged(Sandbox sb) => File.SetLastWriteTime(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"), DateTime.Now.AddMinutes(5));

    [Test]
    public static void A_log_without_its_first_line_proves_nothing()
    {
        using var sb = Game(out _);
        sb.Write("My Games/SKSE/skse64.log", Loaded);
        Assert.Equal("refused", Text(Row(sb, "old.dll"), "verdict"), "nobody knows which game wrote it");
        Assert.Contains("first line", Notes(sb), "says so");
    }

    [Test]
    public static void A_file_put_in_while_the_game_ran_was_not_seen()
    {
        using var sb = Game(out var runtime);
        Log(sb, runtime, Loaded, start: DateTime.Now.AddHours(-3));
        Assert.Equal("refused", Text(Row(sb, "old.dll"), "verdict"), "the game started three hours ago, the file came since");
        Assert.Contains("SKSE's log does not speak of 1 DLL(s)", Notes(sb), "says so");
    }

    [Test]
    public static void The_log_line_of_the_other_kind_of_build_is_not_this_files()
    {
        using var sb = Game(out var runtime);
        Old(sb, "Dll Mod/SKSE/Plugins/Old.dll", Plugin("Old", ["SKSEPlugin_Load", "SKSEPlugin_Query"]));
        Assert.Equal(0, sb.Run("extract").Code, "extract");
        Log(sb, runtime, Loaded);
        Assert.Equal("refused", Winner(sb), "a build for 1.5.97 has no version data, so SKSE read this name in another file");
        Old(sb, "Dll Mod/SKSE/Plugins/Old.dll", Plugin("Old", ["SKSEPlugin_Load", "SKSEPlugin_Version"], runtime));
        Assert.Equal(0, sb.Run("extract").Code, "extract");
        Log(sb, runtime, "plugin Old.dll (00000000  00000000) no version data 0 (handle 0)\n");
        Assert.Equal("", Text(Row(sb, "old.dll"), "log"), "this file has version data: SKSE saw another one");
    }

    [Test]
    public static void A_copy_in_a_mod_that_is_off_now_may_be_the_one_SKSE_saw()
    {
        using var sb = Game(out var runtime);
        Log(sb, runtime, Loaded);
        Old(sb, "Off Mod/SKSE/Plugins/Old.dll", [.. Plugin("Old", ["SKSEPlugin_Load", "SKSEPlugin_Version"], runtime), 0]);
        Assert.Equal("ok", Winner(sb), "the list is as it was");
        ListChanged(sb);
        Assert.Equal("refused", Winner(sb), "the mod was switched off since");
    }

    [Test]
    public static void A_mod_folder_that_cannot_be_read_does_not_end_the_check()
    {
        using var sb = Game(out var runtime);
        Log(sb, runtime, Loaded);
        Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "Off Mod", "SKSE"));
        // a link that leads nowhere
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(sb.Root, "mods", "Off Mod", "SKSE", "Plugins")}\" \"{Path.Combine(sb.Root, "nowhere")}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!)
            p.WaitForExit();
        Assert.True(Directory.Exists(Path.Combine(sb.Root, "mods", "Off Mod", "SKSE", "Plugins")), "the link is there");
        ListChanged(sb);
        Assert.Equal("ok", Winner(sb), "the other mods are judged");
    }

    [Test]
    public static void An_Address_Library_switched_on_since_the_log()
    {
        using var sb = Game(out var runtime);
        Log(sb, runtime, "plugin Old.dll (00000001 Old 01000000) disabled, address library needs to be updated 0 (handle 0)\n");
        Old(sb, "Config Mod/SKSE/Plugins/" + Concord.Core.Formats.AddressLibrary.FileName(runtime), [1]);
        Assert.Contains("address library", Text(Row(sb, "old.dll"), "log"), "SKSE missed it, and the list is as it was");
        ListChanged(sb);
        Assert.Equal("", Text(Row(sb, "old.dll"), "log"), "the mod with the old file was switched on since");
    }

    [Test]
    public static void A_name_with_letters_beyond_English_is_still_the_same_name()
    {
        using var sb = Game(out var runtime);
        var dll = Plugin("Old", ["SKSEPlugin_Load", "SKSEPlugin_Version"], "1.6.640.0");
        Encoding.UTF8.GetBytes("Schöne Größe").CopyTo(dll, 0x408);
        Old(sb, "Dll Mod/SKSE/Plugins/Old.dll", dll);
        Assert.Equal(0, sb.Run("extract").Code, "extract");
        Log(sb, runtime, "plugin Old.dll (00000001 Schöne Größe 01000000) loaded correctly (handle 5)\n");
        Assert.Equal("ok", Text(Row(sb, "old.dll"), "verdict"), "SKSE loaded it");
        Assert.Equal("ok", SkseDlls.Judge(SkseDll.Read(Plugin(" ", ["SKSEPlugin_Version"], "1.6.1170.0"))!, "1.6.1170.0", "2.2.6").Verdict, "SKSE takes a name of one space");
    }

    [Test]
    public static void A_32_bit_plugin_loads_on_no_Special_Edition()
    {
        var old = SkseDll.Read(Pe32(Plugin("Le", ["SKSEPlugin_Load", "SKSEPlugin_Query"])));
        foreach (var (game, skse) in new[] { ("1.4.15.0", "2.0.12"), ("1.5.97.0", "2.0.20"), ("1.6.1170.0", "2.2.6") })
        {
            Assert.Equal("refused", SkseDlls.Judge(old!, game, skse).Verdict, game);
            Assert.Contains("32-bit", SkseDlls.Judge(old!, game, skse).Why, "says why");
        }
        Assert.Equal("helper", SkseDlls.Judge(SkseDll.Read(Pe32(Plugin("Le", ["Other"])))!, "1.5.97.0", "2.0.20").Verdict, "no plugin");
        // a catalog from before 0.2.4 does not say it: not refused for that
        Assert.Equal("ok", SkseDlls.Judge(new SkseDllHeader("query-only", Unix(2020, 1, 1)), "1.5.97.0", "2.0.20").Verdict, "an old catalog");
    }

    private static byte[] Pe32(byte[] b)
    {
        const int opt = 0x58;
        BitConverter.GetBytes((ushort)0x14C).CopyTo(b, 0x44);
        BitConverter.GetBytes((ushort)0x10B).CopyTo(b, opt);
        Array.Copy(b, opt + 112, b, opt + 96, 8);
        return b;
    }

    [Test]
    public static void A_damaged_file_is_not_judged_and_stops_nothing()
    {
        var good = Plugin("Cut", ["SKSEPlugin_Load", "SKSEPlugin_Version"], "1.6.1170.0");
        Assert.Equal("ok", SkseDlls.Judge(SkseDll.Read(good)!, "1.6.1170.0", "2.2.6").Verdict, "whole");
        // cut off in the version data (a download that stopped)
        Assert.Equal("unknown", SkseDlls.Judge(SkseDll.Read(good[..0x500])!, "1.6.1170.0", "2.2.6").Verdict, "cut off");
        for (var n = 0; n < good.Length; n += 7) SkseDll.Read(good[..n]);
        // made-up numbers in every field of the headers
        foreach (var value in new[] { 0x7FFFFFFFu, 0x80000000u, 0xFFFFFFFFu, 0x7FFFFF00u })
            for (var at = 0x3C; at < 0x340; at += 2)
            {
                var b = (byte[])good.Clone();
                BitConverter.GetBytes(value).CopyTo(b, at);
                SkseDll.Read(b);
            }
    }

    /// <summary>The note a Concord before 0.2.4 left on 1.5.97: a list or plan made from it says that the check is due, is never
    /// an all-clear, and its own old steps are not read back (joinrev024_1225).</summary>
    [Test]
    public static void Steps_made_from_an_old_note_give_no_all_clear()
    {
        using var sb = Game(out _);
        var ws = Workspace.Open(sb.Ws);
        var row = new SkseDllRow("A Mod", "SKSE/Plugins/A.dll", true, "version-data", "A", "1.0.0.0", "2025-06-01", "runtime list", "refused", "built only for 1.6.640.0; the game is 1.5.97.0", null);
        foreach (var r in new[] { row, row with { Basis = "Address Library", Verdict = "ok" } })
            foreach (var game in new[] { "1.5.97.0", null })
            {
                Json.Write(SkseDlls.FileFor(ws), new SkseDllReport("2026-12-20T10:00:00", game, "2.0.20", null, null, [r], []));
                var old = Json.Read<SkseDllReport>(SkseDlls.FileFor(ws))!;
                var fix = Concord.Core.Verify.FixIt.Build(old, null, _ => (null, null), DateTime.Now);
                Assert.True(fix.Items.Count == 0 && fix.Missing.Any(m => m.Contains("older Concord")), $"{r.Verdict} on {game}: {string.Join(" | ", fix.Missing)}");
                Assert.True(System.Text.Json.Nodes.JsonNode.Parse(sb.Run("status", "--json").Text)!["cards"]!["skse_dlls"]!["stale"]!.GetValue<bool>(), $"{r.Verdict} on {game}: Check again runs it");
                var line = Concord.Core.Verify.HealthCheck.Build(ws, DateTime.Now).Lines.Single(l => l.Area == "SKSE plugins");
                Assert.True(line.Level == "look" && line.Say.Contains("older Concord"), $"{r.Verdict} on {game}, health: {line.Say}");
                var loaded = Json.Read<SkseDllReport>(Write(old with { Dlls = [r with { Log = "loaded correctly" }] }))!;
                Assert.Equal(0, loaded.OldJudged, "what SKSE's log proves stays");
            }
        string Write(SkseDllReport x) { var f = Path.Combine(ws.StateDir, "x.json"); Json.Write(f, x); return f; }
        var file = Path.Combine(ws.StateDir, "fixit.json");
        foreach (var (game, rules, left) in new[] { ("1.5.97.0", 0, 0), (null, 0, 0), ("1.5.97.0", 1, 1), ("1.6.1170.0", 0, 1) })
        {
            Json.Write(file, new Concord.Core.Verify.FixItReport { Runtime = game, Rules = rules, Items = [new("dll", "Install", null, "")] });
            Assert.Equal(left, Json.Read<Concord.Core.Verify.FixItReport>(file)!.Items.Count, $"stored steps, game {game}, rules {rules}");
        }
    }

    [Test]
    public static void Without_a_game_version_nothing_is_said_to_fit()
    {
        using var sb = Game(out _);
        var row = new SkseDllRow("A Mod", "SKSE/Plugins/A.dll", true, "version-data", "A", "1.0.0.0", "2025-06-01", "-", "unknown", "", null);
        Concord.Core.Verify.HealthLine Line(SkseDllReport r)
        {
            Json.Write(SkseDlls.FileFor(Workspace.Open(sb.Ws)), r);
            return Concord.Core.Verify.HealthCheck.Build(Workspace.Open(sb.Ws), DateTime.Now).Lines.Single(l => l.Area == "SKSE plugins");
        }
        var none = Line(new SkseDllReport("2026-12-25T10:00:00", null, null, null, null, [row], []));
        Assert.Equal("look", none.Level, none.Say);
        Assert.Contains("did not find your game version", none.Say, "the reason, not only the number");
        // 0.2.3 on VR: no game version, and still "refused" by the list of versions, which was compared with nothing
        var vr = Line(new SkseDllReport("2026-12-20T10:00:00", null, null, null, null, [row with { Basis = "runtime list", Verdict = "refused", Why = "built only for 1.6.1170.0; the game is ?" }], []));
        Assert.True(vr.Level == "look" && !vr.Say.Contains("will not load") && vr.Say.Contains("did not find your game version"), "an old note without a game version is not repeated: " + vr.Say);
        Assert.Contains("check again", vr.Say, "and what to do");
        var noSkse = Line(new SkseDllReport("2026-12-25T10:00:00", "1.6.1170.0", null, null, null, [row with { Verdict = "ok" }], []));
        Assert.True(!noSkse.Say.Contains('?'), $"no question mark for the SKSE that was not found ({noSkse.Say})");
    }

    [Test]
    public static void The_log_of_1_5_97_names_whole_paths()
    {
        using var sb = new Sandbox();
        sb.Write("skse64.log", "plugin C:\\Games\\Skyrim\\Data\\SKSE\\Plugins\\Old.dll (00000001 Old 01000000) loaded correctly (handle 5)\n");
        Assert.Equal("loaded correctly", SkseDlls.ReadLog(Path.Combine(sb.Root, "skse64.log")).GetValueOrDefault("old.dll") ?? "none", "by file name");
    }

    /// <summary>A sandbox whose game has a real version (10.0, any .NET file: newer than 1.6.629) and one plugin built only for
    /// 1.6.640 (the rules refuse it).</summary>
    private static Sandbox Game(out string runtime)
    {
        var sb = new Sandbox();
        var exe = Path.Combine(sb.Root, "game", "SkyrimSE.exe");
        File.Copy(typeof(object).Assembly.Location, exe);
        runtime = FileVersionInfo.GetVersionInfo(exe).FileVersion!.Replace(",", ".").Replace(" ", "");
        var dll = Path.Combine(sb.Root, "mods", "Dll Mod", "SKSE", "Plugins", "Old.dll");
        File.WriteAllBytes(dll, Plugin("Old", ["SKSEPlugin_Load", "SKSEPlugin_Version"], "1.6.640.0"));
        Assert.Equal(0, sb.Run("extract").Code, "extract");
        return sb;
    }

    // the head names the moment the game started (a FILETIME); SKSE goes on writing the file while the game runs
    private static void Log(Sandbox sb, string runtime, string lines, string? game = null, DateTime? start = null) =>
        sb.Write("My Games/SKSE/skse64.log", $"SKSE64 runtime: initialize (version = 2.3.1 {SkseDll.Pack(runtime):X8} {(start ?? DateTime.Now).ToFileTimeUtc():X16}, os = 6.2 (9200))\n" +
            $"plugin directory = {game ?? Path.Combine(sb.Root, "game")}\\Data\\SKSE\\Plugins\\\n" + lines);

    private static JsonElement Row(Sandbox sb, string file)
    {
        var (code, text) = sb.Run("dlls", "--my-games", sb.MyGames);
        Assert.True(code is 0 or 2, $"dlls runs ({text.Trim()})");
        using var doc = JsonDocument.Parse(File.ReadAllText(sb.State("skse-dlls.json")));
        return doc.RootElement.GetProperty("dlls").EnumerateArray().Single(d => d.GetProperty("file").GetString()!.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase)).Clone();
    }

    // the verdict of the copy that wins
    private static string Winner(Sandbox sb)
    {
        sb.Run("dlls", "--my-games", sb.MyGames);
        using var doc = JsonDocument.Parse(File.ReadAllText(sb.State("skse-dlls.json")));
        return Text(doc.RootElement.GetProperty("dlls").EnumerateArray().Single(d => d.GetProperty("wins").GetBoolean() && d.GetProperty("file").GetString()!.EndsWith("/old.dll", StringComparison.OrdinalIgnoreCase)), "verdict");
    }

    private static string Text(JsonElement row, string field) => row.TryGetProperty(field, out var v) ? v.GetString() ?? "" : "";

    private static string Notes(Sandbox sb)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(sb.State("skse-dlls.json")));
        return string.Join("\n", doc.RootElement.GetProperty("notes").EnumerateArray().Select(n => n.GetString()));
    }

    /// <summary>CompanionPackageTests.FakeDll with the whole version block behind it (dataVersion 1, one compatible version).</summary>
    private static byte[] Plugin(string name, string[] exports, string? compatible = null)
    {
        var b = CompanionPackageTests.FakeDll(name, "1.0.0", exports);
        Array.Resize(ref b, 0xA00);
        // the section grows with it (its header: virtual size, raw size)
        const int section = 0x58 + 240;
        BitConverter.GetBytes(0x800u).CopyTo(b, section + 8);
        BitConverter.GetBytes(0x800u).CopyTo(b, section + 16);
        if (compatible != null) BitConverter.GetBytes(SkseDll.Pack(compatible)).CopyTo(b, 0x400 + 780);
        return b;
    }
}
