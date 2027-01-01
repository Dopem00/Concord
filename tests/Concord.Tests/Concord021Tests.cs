using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Concord 0.2.1 quick wins (ROADMAP 1): copy for help, the logging check, log copies, the health check.</summary>
public static class Concord021Tests
{
    /// <summary>A crash log as Crash Logger writes it, naming a user folder (a Papyrus path, a DLL's path).</summary>
    internal const string CrashLog =
        "CRASH TIME: 2026-12-18 02:00:15\nSkyrim SSE v1.7.104\nCrashLoggerSSE v1-29-3-0 Dec 14 2026 05:54:35\n\n" +
        "Unhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF6B3684D9F SkyrimSE.exe+01B4D9F\tcmp [rdi], eax |  Mutex::Lock1\n" +
        "Exception Flags: 0x00000000 (Continuable)\n\nSYSTEM SPECS:\n\tProcess Uptime: 00:11:26 (686426ms)\n\n" +
        "CALL STACK ([P]robable / [S]tack scan):\n\t[ 0][P] 0x7FF6B3684D9F                   SkyrimSE.exe+01B4D9F\tcmp [rdi], eax -> 13663+0x1F\tcmp [rdi], eax\n" +
        "\t[ 1][P] 0x7FFA00001000                   SomeMod.dll+0001000\n\n" +
        "POSSIBLE RELEVANT OBJECTS:\n\tRSP+48: (TESObjectREFR*) File: \"C:\\Users\\Jane Doe\\Documents\\x.esp\" (\"Some Plugin.esp\")\n\n" +
        "SKSE PLUGINS:\n\tSomeMod.dll v1\n";

    [Test]
    public static void Share_AnonymizesUserFolders()
    {
        var home = @"C:\Users\Jane Doe";
        var t = HelpText.Anonymize(@"log at C:\Users\Jane Doe\Documents\My Games\x.log and c:/users/jane doe/AppData, other D:\Users\bob\y", home);
        Assert.False(t.Contains("Jane", StringComparison.OrdinalIgnoreCase), "this user's name is gone: " + t);
        Assert.False(t.Contains("bob"), "another user folder too: " + t);
        Assert.Contains(@"%USERPROFILE%\Documents\My Games\x.log", t, "the rest of the path stays");
        Assert.Equal("CrashLoggerSSE v1-29-3-0", HelpText.LoggerOf("CrashLoggerSSE v1-29-3-0 Dec 14 2026 05:54:35"), "Crash Logger's header");
        Assert.Equal("Trainwreck v1.3.0", HelpText.LoggerOf("Trainwreck v1.3.0"), "Trainwreck's header");
        Assert.Null(HelpText.LoggerOf("Skyrim SSE v1.7.104"), "the game line is no logger");
    }

    [Test]
    public static void Share_ForCrash_NamesCauseFixVersions()
    {
        var g = new CrashGroup
        {
            Exception = "EXCEPTION_ACCESS_VIOLATION", Location = "SkyrimSE.exe+01B4D9F", AddressId = "13663", Where = "the game",
            Files = ["crash-2026-12-17-01-00-00.log", "crash-2026-12-18-02-00-15.log"], First = new DateTime(2026, 12, 17, 1, 0, 0),
            Last = new DateTime(2026, 12, 18, 2, 0, 15), ShortestUptime = TimeSpan.FromMinutes(11), LongestUptime = TimeSpan.FromMinutes(40),
            FamilyLabel = "door paths to a cell that is gone", Game = "Skyrim SSE v1.7.104", Logger = "CrashLoggerSSE v1-29-3-0",
            Plugins = [@"C:\Users\Jane\Plugin.esp in 2 of 2"],
            KnownFixes = [new KnownFixRef("doorpath", "Door Path Null Cell Fix", "https://www.nexusmods.com/skyrimspecialedition/mods/203747", true, "KNOWN FIX: ...", "rules")],
        };
        var t = HelpText.ForCrash(g, new HelpText.Versions(null, "2.2.6", null, "0.2.1"), @"C:\Users\Jane");
        Assert.Contains("**Skyrim crash: EXCEPTION_ACCESS_VIOLATION in the game**", t, "headline");
        Assert.Contains("Address Library id 13663", t, "the id");
        Assert.Contains("2 times, 2026-12-17 to 2026-12-18", t, "how often");
        Assert.Contains("Named cause: door paths to a cell that is gone", t, "the family is the named cause");
        Assert.Contains("Known fix: Door Path Null Cell Fix (https://www.nexusmods.com/skyrimspecialedition/mods/203747): not installed", t, "the fix");
        Assert.Contains("Versions: Skyrim SSE v1.7.104, SKSE 2.2.6, CrashLoggerSSE v1-29-3-0, Concord 0.2.1", t, "versions");
        Assert.Contains("Newest log: crash-2026-12-18-02-00-15.log", t, "the newest log");
        Assert.False(t.Contains("Jane"), "no user name: " + t);
        Assert.Equal($"(Made with Concord: {HelpText.Page})", t.Split('\n')[^1], "the last line says where it came from");
        Assert.Equal(2, t.Split(HelpText.Page).Length, "the link once");
        Assert.Equal($"(Made with Concord: {HelpText.Page})", HelpText.ForFinding("x", null, null, [], new HelpText.Versions()).Split('\n')[^1], "a finding's too");

        // nothing names a cause: said so, as leads
        var bare = HelpText.ForCrash(new CrashGroup { Exception = "E", Location = "x.dll+1", Where = "a DLL", Files = ["a.log"] }, new HelpText.Versions());
        Assert.Contains("none named yet", bare, "no cause made up");
        Assert.Contains("none known for this crash", bare, "no fix made up");
        Assert.False(bare.Contains("Versions:"), "no versions line without versions");
        // an old log, another game now: today's SKSE is not named beside the old game (stranger test, 23 Dec)
        g.Game = "Skyrim SSE v1.6.1170";
        var old = HelpText.ForCrash(g, new HelpText.Versions("Skyrim 1.7.104.0", "2.3.1", null, "0.2.2"));
        Assert.Contains("- Versions: Skyrim SSE v1.6.1170, CrashLoggerSSE v1-29-3-0, Concord 0.2.2", old, "what crashed");
        Assert.Contains("- Now installed: Skyrim 1.7.104.0, SKSE 2.3.1", old, "and what is installed now");
        g.Game = "Skyrim SSE v1.7.104";
        Assert.False(HelpText.ForCrash(g, new HelpText.Versions("Skyrim 1.7.104.0", "2.3.1")).Contains("Now installed"), "the same game: one line");
        // a verdict wins over the code's guess
        Assert.Contains("marked as caused by the mod Bad Mod", HelpText.ForCrash(new CrashGroup { Exception = "E", Location = "x", Where = "w", Verdict = "understood", Mod = "Bad Mod" }, new HelpText.Versions()), "the user's verdict");
    }

    /// <summary>A crash older than its installed fix needs a tick, not the user; one that came after the fix does.</summary>
    [Test]
    public static void Health_a_crash_older_than_its_fix_is_no_needs_you()
    {
        using var sb = new Sandbox();
        var ws = Concord.Core.Work.Workspace.Open(sb.Ws);
        string Level(bool since)
        {
            Json.Write(Path.Combine(ws.StateDir, "crashes.json"), new CrashReport { Logs = 1, Groups = [new CrashGroup { Number = 1, Exception = "E", Location = "x+1", Where = "the game",
                Counts = true, Files = ["a.log"], KnownFixes = [new KnownFixRef("f", "Fix", "u", true, "KNOWN FIX: ...", "rules") { InstalledIn = "Fix", CrashedSince = since }] }] });
            return HealthCheck.Build(ws, DateTime.Now).Lines.First(l => l.Area == "Crashes").Level;
        }
        Assert.Equal("look", Level(false), "the fix went in after the crash");
        Assert.Equal("needs", Level(true), "it crashed again with the fix in");
    }

    [Test]
    public static void Share_CrashesCli_WritesAndPrintsShare()
    {
        using var sb = new Sandbox();
        sb.Write("My Games/SKSE/crash-2026-12-18-02-00-15.log", CrashLog);
        var skse = Path.Combine(sb.MyGames, "SKSE");
        var (code, text) = sb.Run("crashes", "--dir", skse);
        Assert.Equal(0, code, "crashes: " + text);
        var r = Assert.NotNull(Json.Read<CrashReport>(sb.State("crashes.json")), "crashes.json");
        var g = r.Groups.Single();
        Assert.Equal("Skyrim SSE v1.7.104", g.Game, "the game from the header");
        Assert.Equal("CrashLoggerSSE v1-29-3-0", g.Logger, "the logger from the header");
        Assert.Contains("CrashLoggerSSE v1-29-3-0", g.Share ?? "", "crashes.json carries the share text");
        Assert.False((g.Share ?? "").Contains("Jane Doe"), "without the user's folder: " + g.Share);

        var (c2, shared) = sb.Run("crashes", "--share", "1");
        Assert.Equal(0, c2, "crashes --share 1: " + shared);
        Assert.Equal(g.Share!.Trim(), shared.Trim(), "--share prints the stored text");
        Assert.Contains("**Skyrim crash:", sb.Run("crashes", "--share", g.Signature).Text, "by signature too");
        Assert.True(sb.Run("crashes", "--share", "9").Code != 0, "an unknown number fails");
        Assert.True(sb.Run("crashes", "--share").Code != 0, "--share without a number fails");
    }

    /// <summary>A sandbox with Crash Logger, SKSE's log of a start and Papyrus logging on in My Games' Skyrim.ini.</summary>
    private static Sandbox LoggingSandbox(string? skseLog = null)
    {
        var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Crash Logger SSE/SKSE/Plugins/CrashLogger.dll"] = "x",
            ["mods/Crash Logger SSE/SKSE/Plugins/CrashLogger.ini"] = "[Debug]\nCrashlog Directory = \"\"\n",
        });
        sb.Write("My Games/SKSE/skse64.log", skseLog ?? "checking plugin CrashLogger.dll\nplugin CrashLogger.dll (00000001 CrashLogger 00000001) loaded correctly (handle 1)\n");
        sb.Write("My Games/Skyrim.ini", PapyrusOn);
        return sb;
    }

    private const string PapyrusOn = "[Papyrus]\nbEnableLogging=1\nbEnableTrace=1\nbLoadDebugInformation=0\n";

    /// <summary>Skyrim VR writes sksevr.log: a crash logger it refused is said there.</summary>
    [Test]
    public static void Logging_reads_the_log_of_VR()
    {
        using var vr = LoggingSandbox($"SKSE64 runtime: initialize (version = 2.0.12 01040F10 {DateTime.Now.AddMinutes(1).ToFileTimeUtc():X16}, os = 6.2 (9200))\nchecking plugin CrashLogger.dll\nplugin CrashLogger.dll (00000001 CrashLogger 00000001) reported as incompatible during query (handle 0)\n");
        File.Move(Path.Combine(vr.MyGames, "SKSE", "skse64.log"), Path.Combine(vr.MyGames, "SKSE", "sksevr.log"));
        Directory.CreateDirectory(Path.Combine(vr.Root, "game"));
        File.Delete(Path.Combine(vr.Root, "game", "SkyrimSE.exe"));
        File.WriteAllText(Path.Combine(vr.Root, "game", "SkyrimVR.exe"), "x");
        Assert.Contains("incompatible", Logging(vr).Findings.SingleOrDefault(f => f.Id == "crash-logger-load")?.Say ?? "", "VR's log is read too");
    }

    private static LoggingReport Logging(Sandbox sb)
    {
        var (code, text) = sb.Run("logs", "check", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "logs check: " + text);
        return Assert.NotNull(Json.Read<LoggingReport>(sb.State("logging.json")), "logging.json");
    }

    [Test]
    public static void Logging_FindsLoggerPapyrusAndGuidesTheFix()
    {
        using var sb = LoggingSandbox();
        var r = Logging(sb);
        var ini = Path.Combine(sb.MyGames, "Skyrim.ini");
        Assert.Equal("ok", r.Findings.Single(f => f.Id == "crash-logger").Level, "Crash Logger is installed");
        Assert.Equal("ok", r.Findings.Single(f => f.Id == "skse-log").Level, "SKSE's log is there");
        Assert.True(r.PapyrusLogging, "Papyrus logging on, from Skyrim.ini");
        Assert.Equal(ini, r.IniFile, "the Skyrim.ini the game reads");
        var pap = r.Findings.Single(f => f.Id == "papyrus-logging");
        Assert.True(pap.Level == "look" && pap.Fix == "papyrus-off", "on: look, with the off step");
        Assert.Contains("bEnableTrace", pap.Say, "the costly extra named");
        Assert.Contains(ini, pap.Do ?? "", "what to do names the file");
        Assert.False(r.Findings.Any(f => f.Id == "crash-log-folder"), "an empty Crashlog Directory is the SKSE folder");

        // the guided step: the file and the exact lines; Concord writes nothing (no MO2 mod, Skyrim.ini as it was)
        var (gc, guide) = sb.Run("logs", "fix", "papyrus-off", "--my-games", sb.MyGames);
        Assert.Equal(0, gc, "guide: " + guide);
        Assert.Contains($"open {ini} and set these lines", guide, "the file the game reads");
        Assert.Contains("      [Papyrus]", guide, "the section");
        Assert.Contains("      bEnableLogging=0", guide, "logging off");
        Assert.Contains("      bEnableTrace=0", guide, "tracing off");
        Assert.Contains("does not change your INI files", guide, "said");
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", "Concord - Logging")), "no Concord mod (MO2 does not apply INI Tweaks)");
        Assert.Equal(PapyrusOn, File.ReadAllText(ini), "Skyrim.ini untouched");
        Assert.Contains("bEnableLogging=1", sb.Run("logs", "fix", "papyrus-on", "--my-games", sb.MyGames).Text, "on for a hunt: logging on");

        // --apply is refused with the reason, and still writes nothing
        var (ac, applied) = sb.Run("logs", "fix", "papyrus-off", "--apply", "--my-games", sb.MyGames);
        Assert.True(ac != 0, "--apply refused: " + applied);
        Assert.Contains("INI Tweaks", applied, "with the reason");
        Assert.Equal(PapyrusOn, File.ReadAllText(ini), "Skyrim.ini still untouched");

        // MO2's initweaks.ini is not applied to the game (Grok p384 must-fix): a tweak turning logging off changes nothing
        sb.Write("profiles/Test/initweaks.ini", "[Papyrus]\nbEnableLogging=0\nbEnableTrace=0\n");
        Assert.True(Logging(sb).PapyrusLogging, "initweaks.ini is not read as in effect: still on");

        // a file that wins over Skyrim.ini is named in the guide
        sb.Write("My Games/SkyrimCustom.ini", "[Papyrus]\nbEnableTrace=1\n");
        var rc = Logging(sb);
        Assert.Equal("SkyrimCustom.ini", rc.PapyrusFrom.GetValueOrDefault("bEnableTrace"), "SkyrimCustom.ini sets bEnableTrace");
        Assert.Contains("bEnableTrace is also set in SkyrimCustom.ini", sb.Run("logs", "fix", "papyrus-off", "--my-games", sb.MyGames).Text, "change it there too");

        // off: the on-for-a-hunt step offered
        sb.Write("My Games/Skyrim.ini", "[Papyrus]\nbEnableLogging=0\n");
        File.Delete(Path.Combine(sb.MyGames, "SkyrimCustom.ini"));
        var off = Logging(sb);
        Assert.False(off.PapyrusLogging, "off");
        Assert.Equal("papyrus-on", off.Findings.Single(f => f.Id == "papyrus-logging").Fix, "off offers on for a hunt");

        Assert.True(sb.Run("logs", "fix", "undo").Code != 0, "no undo: Concord made nothing");
        Assert.True(sb.Run("logs", "fix", "bogus").Code != 0, "an unknown fix fails");
    }

    [Test]
    public static void Logging_NoLoggerNotLoadingOtherFolder()
    {
        using var none = new Sandbox();
        none.Write("My Games/SKSE/skse64.log", "x\n");
        var r = Logging(none);
        var cl = r.Findings.Single(f => f.Id == "crash-logger");
        Assert.True(cl.Level == "needs" && cl.Link == LoggingCheck.CrashLoggerPage, "no crash logger: needs, with its page");
        Assert.False(r.PapyrusLogging, "no INI: off");

        using var bad = LoggingSandbox("SKSE64 runtime: initialize (version = 2.3.1 01070680 0, os = 6.2 (9200))\nchecking plugin CrashLogger.dll\nplugin CrashLogger.dll (00000001 CrashLogger 00000001) disabled, incompatible with current runtime version\n");
        bad.Write("mods/Crash Logger SSE/SKSE/Plugins/CrashLogger.ini", "[Debug]\nCrashlog Directory = \"D:\\Crashes\"\n");
        var rb = Logging(bad);
        Assert.Contains("incompatible", rb.Findings.Single(f => f.Id == "crash-logger-load").Say, "SKSE's own line");
        Assert.Contains(@"D:\Crashes", rb.Findings.Single(f => f.Id == "crash-log-folder").Say, "the other folder named");

        // the player put the right file in since: SKSE's log speaks of the one before it
        File.SetLastWriteTime(Path.Combine(bad.MyGames, "SKSE", "skse64.log"), DateTime.Now.AddDays(-1));
        var since = Logging(bad);
        Assert.False(since.Findings.Any(f => f.Id == "crash-logger-load"), "a newer file: the old start says nothing about it");
        Assert.Contains("Start the game once", since.Findings.Single(f => f.Id == "crash-logger-new").Do ?? "", "and what comes next");

        // a crash logger made for the game before 1.6: SKSE finds no version data in it and passes it by
        using var se = LoggingSandbox($"SKSE64 runtime: initialize (version = 2.3.1 01070680 {DateTime.Now.AddMinutes(1).ToFileTimeUtc():X16}, os = 6.2 (9200))\nchecking plugin CrashLogger.dll\nplugin CrashLogger.dll (00000000  00000000) no version data 0 (handle 0)\n");
        Assert.Contains("another game version", Logging(se).Findings.SingleOrDefault(f => f.Id == "crash-logger-load")?.Say ?? "", "not taken either: no all-clear");

        // put in while the game ran: SKSE went on writing its log, but it looked at the start
        using var during = LoggingSandbox($"SKSE64 runtime: initialize (version = 2.3.1 01070680 {DateTime.Now.AddHours(-3).ToFileTimeUtc():X16}, os = 6.2 (9200))\nchecking plugin CrashLogger.dll\nplugin CrashLogger.dll (00000001 CrashLogger 00000001) disabled, incompatible with current runtime version\n");
        Assert.True(Logging(during).Findings.Any(f => f.Id == "crash-logger-new"), "newer than the start, not than the file");

        // Trainwreck alone writes crash logs too: the setup says so like the logging check
        using var tw = new Sandbox(new Dictionary<string, string> { ["mods/Trainwreck/SKSE/Plugins/Trainwreck.dll"] = "x" });
        Assert.Equal("ok", Concord.Core.Setup.Preflight.Run(new Concord.Core.Mo2.Instance(tw.Root), "Test").Checks.Single(c => c.Id == "crash_logger").Status, "Trainwreck counts");

        // SKSE 2.0.20 (game 1.5.97) names the whole path
        const string dir = @"D:\SkyrimSE\Data\SKSE\Plugins\\";
        using var paths = LoggingSandbox($"SKSE64 runtime: initialize (version = 2.0.20 01050610 {DateTime.Now.AddMinutes(1).ToFileTimeUtc():X16}, os = 6.2 (9200))\nchecking plugin {dir}CrashLogger.dll\nplugin {dir}CrashLogger.dll (00000001 CrashLogger 00000001) loaded correctly (handle 1)\n");
        Assert.False(Logging(paths).Findings.Any(f => f.Id == "crash-logger-load"), "it loaded");

        // .NET Script Framework writes the crash logs of many lists for 1.5.97
        using var net = new Sandbox(new Dictionary<string, string> { ["mods/NET Script Framework/NetScriptFramework/NetScriptFramework.config.txt"] = "x" });
        Assert.Equal("ok", Logging(net).Findings.Single(f => f.Id == "crash-logger").Level, "a crash logger too");
        Assert.Equal("ok", Setup(net), "the setup says the same");

        // a crash logger in Overwrite counts for the setup as it does for the logging check
        using var over = new Sandbox(new Dictionary<string, string> { ["overwrite/SKSE/Plugins/CrashLogger.dll"] = "x" });
        Assert.Equal("ok", Logging(over).Findings.Single(f => f.Id == "crash-logger").Level, "Overwrite");
        Assert.Equal("ok", Setup(over), "Overwrite, the setup");
        static string Setup(Sandbox sb) => Concord.Core.Setup.Preflight.Run(new Concord.Core.Mo2.Instance(sb.Root), "Test").Checks.Single(c => c.Id == "crash_logger").Status;

        // two crash loggers, one of them loaded: a crash does leave a log
        using var two = LoggingSandbox("SKSE64 runtime: initialize (version = 2.2.6 01064920 0, os = 6.2 (9200))\nchecking plugin CrashLogger.dll\nchecking plugin Trainwreck.dll\nplugin CrashLogger.dll (00000001 CrashLogger 00000001) disabled, incompatible with current runtime version\nplugin Trainwreck.dll (00000001 Trainwreck 00000001) loaded correctly (handle 1)\n");
        two.Write("mods/Crash Logger SSE/SKSE/Plugins/Trainwreck.dll", "x");
        File.SetLastWriteTime(Path.Combine(two.MyGames, "SKSE", "skse64.log"), DateTime.Now.AddMinutes(5));
        var rt = Logging(two);
        Assert.False(rt.Findings.Any(f => f.Id == "crash-logger-load"), "the other one writes the logs");
        Assert.Contains("Crash Logger did not load", rt.Findings.Single(f => f.Id == "crash-logger").Say, "says which of the two");

        using var old = new Sandbox();
        old.Write("My Games/SKSE/skse64.log", "x\n");
        File.SetLastWriteTime(Path.Combine(old.MyGames, "SKSE", "skse64.log"), DateTime.Now.AddDays(-90));
        Assert.Equal("look", Logging(old).Findings.Single(f => f.Id == "skse-log").Level, "a 90-day-old SKSE log is stale");
    }

    [Test]
    public static void Logging_McpActionsAndTheUsersYes()
    {
        var (check, cargs, cp) = Concord.Cli.McpServer.Resolve("concord_logs", new System.Text.Json.Nodes.JsonObject { ["action"] = "logging check" });
        Assert.Null(cp, "logging check resolves");
        Assert.Equal("logs check", string.Join(" ", check!.Tool.Args(cargs).Where(x => !x.StartsWith("--work")).Take(2)), "logging check -> concord logs check");
        var (_, _, missing) = Concord.Cli.McpServer.Resolve("concord_logs", new System.Text.Json.Nodes.JsonObject { ["action"] = "logging fix" });
        Assert.Contains("fix", missing ?? "", "a fix names which one");
        var own = new System.Text.Json.Nodes.JsonObject { ["action"] = "fix", ["fix"] = "papyrus-off" };
        Assert.Null(Concord.Cli.McpServer.OutsideWrite("logging", own), "the guided step needs no yes");
        own["apply"] = true;
        Assert.Null(Concord.Cli.McpServer.OutsideWrite("logging", own), "nor with apply: Concord writes no INI");
        var (_, _, ap) = Concord.Cli.McpServer.Resolve("concord_logs", new System.Text.Json.Nodes.JsonObject { ["action"] = "logging fix", ["fix"] = "papyrus-on", ["apply"] = true });
        Assert.Contains("'apply' is not an argument", ap ?? "", "apply is gone: Concord writes no INI");
        var (fix, fargs, fp) = Concord.Cli.McpServer.Resolve("concord_logs", new System.Text.Json.Nodes.JsonObject { ["action"] = "logging fix", ["fix"] = "papyrus-on" });
        Assert.Null(fp, "logging fix resolves");
        var argv = fix!.Tool.Args(fargs);
        Assert.True(argv.Take(3).SequenceEqual(["logs", "fix", "papyrus-on"]) && !argv.Contains("--apply"), "-> concord logs fix papyrus-on, never --apply: " + string.Join(" ", argv));
        var (share, sargs, sp) = Concord.Cli.McpServer.Resolve("concord_logs", new System.Text.Json.Nodes.JsonObject { ["action"] = "crashes", ["share"] = "2" });
        Assert.Null(sp, "crashes share= resolves");
        var sv = share!.Tool.Args(sargs);
        Assert.True(sv[0] == "crashes" && sv.SkipWhile(x => x != "--share").Skip(1).FirstOrDefault() == "2", "-> concord crashes --share 2: " + string.Join(" ", sv));
    }

    /// <summary>My Games with one game session started at 2026-12-18 01:50: SKSE's log, a plugin's log, the Papyrus log and a
    /// crash at 02:00:15; an older plugin log from the session before.</summary>
    private static DateTime SessionAt(Sandbox sb)
    {
        var start = new DateTime(2026, 12, 18, 1, 50, 0);
        sb.Write("My Games/SKSE/skse64.log", "checking plugin X.dll\n");
        sb.Write("My Games/SKSE/SomePlugin.log", "plugin log\n");
        sb.Write("My Games/SKSE/OldPlugin.log", "from the session before\n");
        sb.Write("My Games/SKSE/crash-2026-12-18-02-00-15.log", CrashLog);
        sb.Write("My Games/SKSE/crash-2026-12-10-02-00-15.log", CrashLog.Replace("2026-12-18", "2026-12-10"));
        var skse = Path.Combine(sb.MyGames, "SKSE");
        File.SetLastWriteTime(Path.Combine(skse, "skse64.log"), start);
        File.SetLastWriteTime(Path.Combine(skse, "SomePlugin.log"), start.AddMinutes(30));
        File.SetLastWriteTime(Path.Combine(skse, "OldPlugin.log"), start.AddDays(-3));
        File.SetLastWriteTime(Path.Combine(sb.MyGames, "Logs", "Script", "Papyrus.0.log"), start.AddMinutes(31));
        return start;
    }

    [Test]
    public static void LogCopies_KeepsTheSessionOnceAndCaps()
    {
        using var sb = new Sandbox();
        SessionAt(sb);
        var (code, text) = sb.Run("logs", "keep", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "logs keep: " + text);
        Assert.Contains("kept the game session of 2026-12-18 01:50", text, "said");
        var dir = Path.Combine(LogCopies.Dir(sb.Ws), "2026-12-18_01-50-00");
        var s = Assert.NotNull(Json.Read<KeptSession>(Path.Combine(dir, LogCopies.IndexFile)), "the session's index");
        Assert.Equal("crash-2026-12-18-02-00-15.log", string.Join(",", s.Crashes), "this session's crash only, not the one before");
        foreach (var f in new[] { "crash/crash-2026-12-18-02-00-15.log", "skse/skse64.log", "skse/SomePlugin.log", "papyrus/Papyrus.0.log" })
        {
            Assert.True(s.Files.Contains(f), $"{f} listed: {string.Join(", ", s.Files)}");
            Assert.True(File.Exists(Path.Combine(dir, f)), f + " copied");
        }
        Assert.False(s.Files.Any(f => f.Contains("OldPlugin")), "a plugin log of an older session is left out");
        Assert.Contains("kept already", sb.Run("logs", "keep", "--my-games", sb.MyGames).Text, "copied once");
        Assert.Contains("is running", LogCopies.Keep(sb.Ws, sb.MyGames, gameRunning: true, 30, 1 << 30).Say, "waits while the game runs");

        // the cap: two more sessions with a cap of two removes the oldest; a byte cap keeps the newest anyway
        var skseLog = Path.Combine(sb.MyGames, "SKSE", "skse64.log");
        File.SetLastWriteTime(skseLog, new DateTime(2026, 12, 19, 10, 0, 0));
        Assert.NotNull(LogCopies.Keep(sb.Ws, sb.MyGames, false, 2, 1 << 30).Copied, "a second session");
        File.SetLastWriteTime(skseLog, new DateTime(2026, 12, 20, 10, 0, 0));
        var third = LogCopies.Keep(sb.Ws, sb.MyGames, false, 2, 1 << 30);
        Assert.Equal("2026-12-18_01-50-00", string.Join(",", third.Removed), "the oldest goes past two sessions");
        Assert.Equal(2, LogCopies.Sessions(sb.Ws).Count, "two kept");
        File.SetLastWriteTime(skseLog, new DateTime(2026, 12, 21, 10, 0, 0));
        Assert.Equal(1, LogCopies.Keep(sb.Ws, sb.MyGames, false, 30, 1).Sessions.Count, "over the byte cap only the newest stays");
        Assert.True(File.Exists(skseLog), "the game's own logs are never touched");
    }

    [Test]
    public static void LogCopies_CrashesCountKeptSessions()
    {
        using var sb = new Sandbox();
        SessionAt(sb);
        Assert.Equal(0, sb.Run("logs", "keep", "--my-games", sb.MyGames).Code, "keep");
        // the game's folder lost the crash log (Crash Logger prunes old ones): the kept copy still counts
        var skse = Path.Combine(sb.MyGames, "SKSE");
        File.Delete(Path.Combine(skse, "crash-2026-12-18-02-00-15.log"));
        var (code, text) = sb.Run("crashes", "--dir", skse);
        Assert.Equal(0, code, "crashes: " + text);
        var g = Assert.NotNull(Json.Read<CrashReport>(sb.State("crashes.json")), "crashes.json").Groups.Single();
        Assert.Equal(2, g.Files.Count, "the live log and the kept one");
        Assert.True(g.SessionsKept == 1 && g.SessionsWith == 1, $"in 1 of 1 kept sessions ({g.SessionsWith}/{g.SessionsKept})");
        Assert.Contains("in 1 of the last 1 game sessions", g.Share ?? "", "copy for help says it");
    }

    [Test]
    public static void Health_OneSummaryFromTheNotes()
    {
        using var sb = new Sandbox();
        // nothing checked yet: every part says so with its step, nothing made up
        var (c0, t0) = sb.Run("health", "--my-games", sb.MyGames);
        Assert.Equal(0, c0, "health: " + t0);
        var h0 = Assert.NotNull(Json.Read<HealthSummary>(sb.State("health-check.json")), "health-check.json");
        Assert.Equal("concord crashes", h0.Lines.Single(l => l.Area == "Crashes").Next, "crashes not checked: its step");
        Assert.Equal("concord saves", h0.Lines.Single(l => l.Area == "Saves").Next, "saves not checked: its step");
        Assert.Equal("needs", h0.Lines.Single(l => l.Area == "Logging").Level, "no crash logger: the health check ran the logging check");
        Assert.Contains("not checked yet", h0.Headline, "the headline says parts are not checked");

        SessionAt(sb);
        Assert.Equal(0, sb.Run("crashes", "--dir", Path.Combine(sb.MyGames, "SKSE")).Code, "crashes");
        var (code, text) = sb.Run("health", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "health: " + text);
        var h = Assert.NotNull(Json.Read<HealthSummary>(sb.State("health-check.json")), "health-check.json");
        var crash = h.Lines.Single(l => l.Area == "Crashes");
        Assert.Contains("1 different crash in 2 crash logs", crash.Say, "the crash line: " + crash.Say);
        Assert.Equal("needs", h.Level, "the worst line decides");
        Assert.Contains("need you now", h.Headline, "headline: " + h.Headline);
        Assert.Equal("needs", h.Lines.Single(l => l.Area == "Plugins").Level, "this made-up game has none of its own files: " + h.Lines.Single(l => l.Area == "Plugins").Say);
        Assert.Contains("the last 1 game session", h.Lines.Single(l => l.Area == "Log copies").Say, "health kept the session's logs");
        Assert.Equal(File.GetLastWriteTime(sb.State("crashes.json")).ToString("yyyy-MM-dd HH:mm"), crash.Checked, "the crash line says when it was checked");
        Assert.Contains($"(checked {crash.Checked})", text, "printed too");
        Assert.Null(h.Lines.Single(l => l.Area == "Saves").Checked, "a part never checked has no date");
        Assert.True(File.Exists(sb.State("health-check.md")) && text.Contains("[needs you]"), "the printed summary, worst first");
        Assert.True(text.Split('\n').Length < 16, "short enough to read in a minute");
        if (Environment.GetEnvironmentVariable("CONCORD_SHOW_HEALTH") == "1") Console.WriteLine(text);

        var (tool, args, problem) = Concord.Cli.McpServer.Resolve("concord_workspace", new System.Text.Json.Nodes.JsonObject { ["action"] = "health" });
        Assert.Null(problem, "concord_workspace action=health resolves");
        Assert.Equal("health", tool!.Tool.Args(args)[0], "-> concord health");
    }
}
