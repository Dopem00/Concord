using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>The hang / crash recorders at their 20 Dec versions: BlackBox 1.9.4 (Session_*.log, LastSession.txt beside
/// Hang_*.txt), The Watcher v17 (events_*.log, SessionHistory.txt, LastSession.txt, status.json beside its capture folders)
/// and Lean Crash Helper NG 1.0.0 (crash-*.html beside Crash Logger's log, LeanCrashHelperNG-hooks.txt).
/// Fixtures\diagnose\recorders holds cut-down copies of the 20 Dec files (no paths, no save names).</summary>
public static class RecorderTests
{
    private static string Skse => Path.Combine(Fixtures.Dir, "diagnose", "recorders", "SKSE");
    private static List<string> Dirs => [Path.Combine(Skse, "TheWatcher"), Path.Combine(Skse, "BlackBox")];
    private static DateTime T(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    [Test]
    public static void One_freeze_seen_by_two_recorders_is_one_row()
    {
        var r = SkyrimDiag.Read(Dirs, crashDir: Skse);
        Assert.False(r.Any(x => x.Tool == SkyrimDiag.CrashLogger), "a Crash Logger log is never a row of its own");
        // 12:40: The Watcher's capture leads; its event line, its stall report and BlackBox's [STALL] lines are the same freeze
        var stall = r.Where(x => x.At >= T("2026-12-20 12:39:00") && x.At <= T("2026-12-20 12:42:00") && x.Kind is "hang" or "stall").ToList();
        Assert.Equal(1, stall.Count, "one row: " + string.Join(" / ", stall.Select(x => $"{x.Tool} {x.Kind} {x.At:T}")));
        var s = stall[0];
        Assert.Equal("TheWatcher hang", $"{s.Tool} {s.Kind}", "the capture leads");
        Assert.Equal("The Bannered Mare", s.Where, "where");
        Assert.Equal("independent_emergency_20261220_124019_987_1", SkyrimDiag.Label(s), "named by its capture folder");
        var also = string.Join("|", s.Also ?? []);
        Assert.Contains("TheWatcher stall (events_20261220_122534.log)", also, "The Watcher's event line");
        Assert.Contains("TheWatcher stall (stall_20261220_124034_1)", also, "The Watcher's stall report");
        Assert.Contains("BlackBox stall (Session_2026-12-20_12-23-02.log)", also, "BlackBox's [STALL] lines");
        // 00:30: The Watcher's capture, BlackBox's Hang_*.txt and The Watcher's history line (282 s before the close)
        var hang = r.Single(x => x.At.Date == new DateTime(2026, 12, 20) && x.At.Hour == 0);
        Assert.Equal("TheWatcher", hang.Tool, "the earlier report file leads");
        Assert.Contains("BlackBox hang (Hang_2026-12-20_00-30-26.txt)", string.Join("|", hang.Also ?? []), "BlackBox's report");
        Assert.Contains("TheWatcher freeze (SessionHistory.txt)", string.Join("|", hang.Also ?? []), "the history: FROZE (no frame for 282 s)");
        Assert.True(hang.Suspects.Contains("onnxruntime_fateless.dll"), "BlackBox's suspects join the row: " + string.Join(", ", hang.Suspects));
        Assert.Contains("- also: ", SkyrimDiag.Render(r), "the rendered row names the others");
    }

    [Test]
    public static void Session_files_give_stalls_loading_screens_and_ends()
    {
        var r = SkyrimDiag.Read(Dirs, crashDir: Skse);
        var loads = r.Where(x => x.Tool == "BlackBox" && x.Kind == "loading screen").ToList();
        Assert.Equal(3, loads.Count, "only the loading screens BlackBox marks slow: " + string.Join(" / ", loads.Select(x => x.Verdict)));
        Assert.Equal("Skyrim 5,-11", loads[0].Where, "the destination, newest first");
        var longLoad = r.Single(x => x.Tool == "TheWatcher" && x.Kind == "loading screen");
        Assert.Contains("LONG LOAD open 60s", longLoad.Verdict ?? "", "The Watcher's LONG LOAD");
        Assert.Equal("The Bannered Mare", longLoad.Where, "the cell of the last CELL line");
        var crashed = r.Single(x => x.Tool == "TheWatcher" && x.Kind == "crash");
        Assert.Equal(T("2026-12-18 06:44:46"), crashed.At, "SessionHistory: CRASHED");
        Assert.Equal("Whiterun", crashed.Where, "an exterior cell is named by its location");
        Assert.False(r.Any(x => Path.GetFileName(x.File) is "LastSession.txt" or "status.json"), "a normal end and a running game are no rows");
    }

    [Test]
    public static void Lean_crash_helper_page_goes_with_its_crash()
    {
        var r = SkyrimDiag.Read(Dirs, crashDir: Skse);
        // 06:24: the page, the hooks list, Crash Logger's log and BlackBox's "did not end cleanly" are one crash
        var c = r.Single(x => x.At == T("2026-12-20 06:24:27"));
        Assert.Equal(LeanCrashHelper.Tool, c.Tool, "the page leads");
        Assert.Contains("run code where there is none", c.Verdict ?? "", "its 'In short'");
        Assert.True(c.Suspects.Contains("MultithreadedPhysicsNG.dll (hooks SkyrimSE.exe+BCF4FC on the crash path)"), "hooks on the path: " + string.Join(", ", c.Suspects));
        var also = string.Join("|", c.Also ?? []);
        Assert.Contains("CrashLogger crash (crash-2026-12-20-06-24-27.log)", also, "the crash log of the same crash");
        Assert.Contains("BlackBox unclean end (Session_2026-12-20_06-23-13.log)", also, "BlackBox: the session did not end cleanly");
        var cet = r.Single(x => x.At == T("2026-12-18 02:00:15"));
        Assert.Equal("cetweaks.dll", cet.Suspects[0], "what it points to, the part of the crash itself first");

        // crashes: the page beside a log is shown with its group, and with a log no group takes (a null call)
        var report = CrashLogs.Triage(Skse, CrashLogs.Read(Skse), null);
        var g = report.Groups.Single(x => x.Files.Contains("crash-2026-12-18-02-00-15.log"));
        Assert.Contains("crash-2026-12-18-02-00-15.html: ", g.Explained.Single(), "the group's explanation");
        Assert.Contains("cetweaks.dll", g.Explained[0], "with what it points to");
        Assert.Contains("crash-2026-12-20-06-24-27.html", string.Join("|", report.UnparsedExplained), "the null call's page");
        Assert.Contains("explained by Lean Crash Helper NG", CrashLogs.Render(report), "in crashes.md");
        // session: with the crash
        var sc = SessionReport.Crashes(Skse, T("2026-12-18 00:00:00"), T("2026-12-18 12:00:00"), new SessionRules(), null).Single();
        Assert.Contains("cetweaks.dll", sc.Explained ?? "", "the session's crash line carries it");
    }

    [Test]
    public static void Session_leaves_out_what_it_lists_itself()
    {
        var r = SkyrimDiag.Read(Dirs, crashDir: Skse, shownElsewhere: ["BlackBox", LeanCrashHelper.Tool]);
        Assert.False(r.Any(x => x.Tool == "BlackBox" && x.Kind == "loading screen"), "BlackBox's own lines are in the session's BlackBox part");
        Assert.False(r.Any(x => x.At == T("2026-12-20 06:24:27")), "a crash only the page, the log and BlackBox saw is in the crash list");
        Assert.True(r.Any(x => x.At == T("2026-12-20 12:40:19")), "an event The Watcher saw too stays");
    }

    [Test]
    public static void Other_endings_and_the_live_status()
    {
        var dir = Directory.CreateTempSubdirectory("concord-rec-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "LastSession.txt"),
                "Previous session: Session_2026-12-21_10-00-00.log\nStarted 2026-12-21 10:00:00, last record 2026-12-21 10:20:05\n" +
                "Result: crashed: a null pointer in SkyrimNet.dll\n\nWhat the recorder saw last:\n  Location: Whiterun 4,-2 | Skyrim [Tamriel] exterior\n" +
                "  2026-12-21 10:20:04.100 [EXC] first-chance ACCESS_VIOLATION (0xC0000005) at SkyrimNet.dll+1234 reading 0x0 thread 1\n");
            File.WriteAllText(Path.Combine(dir, "status.json"),
                "{\"time\":\"2026-12-21 11:00:00\",\"state\":\"stalled\",\"heartbeat_age_ms\":12000,\"stall_episode\":true,\"context\":\"cell 0001605E 'The Bannered Mare' (interior) | location 'The Bannered Mare'\"}");
            File.WriteAllText(Path.Combine(dir, "Session_2026-12-21_11-30-00.log"),
                "2026-12-21 11:30:00.000 [INFO] BlackBox 1.9.4 on Skyrim 1.7.104\n2026-12-21 11:31:00.000 [CELL] Breezehome | interior\n" +
                "2026-12-21 11:32:00.000 [MEM] PAGING started: RAM 96% in use\n2026-12-21 11:33:00.000 [STALL] main thread has not run a frame task for 15.0 s\n");
            var r = SkyrimDiag.Read([dir]);
            var crash = r.Single(x => x.Kind == "crash");
            Assert.Equal(T("2026-12-21 10:20:05"), crash.At, "at its last record");
            Assert.Equal("SkyrimNet.dll", crash.Suspects.Single(), "the module of the last exception");
            Assert.Equal("Whiterun 4,-2", crash.Where, "where");
            var live = r.Single(x => Path.GetFileName(x.File) == "status.json");
            Assert.Contains("live status: stalled, last frame 12 s ago", live.Verdict ?? "", "the live status while it stalls");
            Assert.Equal("ram", r.Single(x => x.Kind == "ram").Kind, "[MEM] PAGING");
            var hang = r.Single(x => x.Kind == "hang");
            Assert.Equal("Breezehome", hang.Where, "a stall that never resumed is a hang, at the last cell");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static DiagReport Rep(string tool, string kind, string at, string file, string? where = null) =>
        new(tool, kind, T(at), file, null, [], null, null, where);

    [Test]
    public static void Two_crashes_a_minute_apart_stay_two()
    {
        // 18 Dec: a session crashed at 05:43:12 (The Watcher's history) and the next launch crashed at startup 64 s later
        // (Crash Logger's log and Lean Crash Helper NG's page of 05:44:16)
        var rows = SkyrimDiag.Merge([
            Rep("TheWatcher", "crash", "2026-12-18 05:43:12", @"TheWatcher\SessionHistory.txt"),
            Rep(SkyrimDiag.CrashLogger, "crash", "2026-12-18 05:44:16", "crash-2026-12-18-05-44-16.log"),
            Rep(LeanCrashHelper.Tool, "crash", "2026-12-18 05:44:16", "crash-2026-12-18-05-44-16.html")]);
        Assert.Equal(2, rows.Count, "two crashes: " + string.Join(" / ", rows.Select(x => $"{x.Tool} {x.At:T}")));
        Assert.True(rows.Single(x => x.Tool == "TheWatcher").Also == null, "the first crash keeps no partner");
        Assert.Equal("CrashLogger crash (crash-2026-12-18-05-44-16.log)", rows.Single(x => x.Tool == LeanCrashHelper.Tool).Also!.Single(), "the second goes with its log");
    }

    [Test]
    public static void A_trainwreck_log_goes_with_its_crash()
    {
        var dir = Directory.CreateTempSubdirectory("concord-rec-").FullName;
        try
        {
            var w = Directory.CreateDirectory(Path.Combine(dir, "TheWatcher")).FullName;
            var tw = Directory.CreateDirectory(Path.Combine(dir, CrashLogs.TrainwreckFolder)).FullName;
            File.WriteAllText(Path.Combine(w, "SessionHistory.txt"),
                "2026-12-21 09:00:05  CRASHED: 0xC0000005  |  CELL 0001605E 'The Bannered Mare' (interior) location 'The Bannered Mare'\n");
            File.WriteAllText(Path.Combine(tw, "2026-12-21-09-00-00.log"), "Skyrim SSE v1.6.1170\nUnhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF6\n");
            File.WriteAllText(Path.Combine(tw, "2026-12-21-10-00-00.log"), "Skyrim SSE v1.6.1170\n");
            var r = SkyrimDiag.Read([w], crashDir: dir);
            Assert.False(r.Any(x => x.Tool == SkyrimDiag.Trainwreck), "a Trainwreck log is never a row of its own");
            var c = r.Single(x => x.Kind == "crash");
            Assert.Equal("TheWatcher", c.Tool, "the recorder's row leads");
            Assert.Equal("Trainwreck crash (2026-12-21-09-00-00.log)", (c.Also ?? []).Single(), "the Trainwreck log of the same crash");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_row_spans_one_window_from_its_first_report()
    {
        // three stalls of three sources 100 s apart: the third is past 120 s from the first, a row of its own
        var rows = SkyrimDiag.Merge([
            Rep("BlackBox", "stall", "2026-12-21 10:00:00", @"BlackBox\Session_2026-12-21_09-00-00.log"),
            Rep("TheWatcher", "stall", "2026-12-21 10:01:40", @"TheWatcher\events_20261221_090000.log"),
            Rep("TheWatcher", "stall", "2026-12-21 10:03:20", @"TheWatcher\stall_20261221_100320_1\stacks.txt")]);
        Assert.Equal(2, rows.Count, "no chaining: " + string.Join(" / ", rows.Select(x => $"{x.Tool} {x.At:T}")));
    }

    [Test]
    public static void A_copy_keeps_the_richer_report()
    {
        // BlackBox's unclean end at one time from its Session_*.log line and from LastSession.txt (with the location)
        var r = SkyrimDiag.Unique([
            Rep("BlackBox", "unclean end", "2026-12-21 10:20:05", @"BlackBox\Session_2026-12-21_10-00-00.log"),
            Rep("BlackBox", "unclean end", "2026-12-21 10:20:05", @"BlackBox\LastSession.txt", "Whiterun 4,-2")]);
        Assert.Equal("Whiterun 4,-2", r.Single().Where, "LastSession.txt wins the tie");
    }

    [Test]
    public static void Apostrophes_unknown_destinations_and_every_fault_line()
    {
        var dir = Directory.CreateTempSubdirectory("concord-rec-").FullName;
        try
        {
            var w = Directory.CreateDirectory(Path.Combine(dir, "TheWatcher")).FullName;
            var b = Directory.CreateDirectory(Path.Combine(dir, "BlackBox")).FullName;
            File.WriteAllText(Path.Combine(w, "events_20261221_080000.log"),
                "[2026-12-21 08:00:00.000] SESSION START  The Watcher version 17\n" +
                "[2026-12-21 08:01:00.000] CELL 000918D3 'Uthgerd's House' (interior) location 'Uthgerd's House'\n" +
                "[2026-12-21 08:02:00.000] WARNING main thread did not finish a frame for 8.0s\n");
            File.WriteAllText(Path.Combine(w, "SessionHistory.txt"),
                "2026-12-21 09:00:00  CRASHED: 0xC0000005  |  CELL 000918D3 'Uthgerd's House' (interior) location 'Uthgerd's House'\n");
            File.WriteAllText(Path.Combine(w, "LastSession.txt"),
                "Started: 2026-12-21 11:00:00   Ended: 2026-12-21 12:00:00\nHow it ended: CRASHED: 0xC0000005\n" +
                "Last place: CELL 0001605E 'The Bannered Mare' (interior) location 'The Bannered Mare'\n\n" +
                "Errors the game kept running through (handled errors, counted while it ran), by module:\n" +
                "  cetweaks.dll\n    12 x 0xE06D7363 C++ exception\n    215 x 0xC0000005 access violation (read or write of bad memory)\n" +
                "  KERNELBASE.dll\n    9787 x 0xE06D7363 C++ exception\n");
            File.WriteAllText(Path.Combine(b, "Session_2026-12-21_13-00-00.log"),
                "2026-12-21 13:00:00.000 [INFO] BlackBox 1.9.4 on Skyrim 1.7.104\n2026-12-21 13:16:00.000 [CELL] Breezehome | interior\n" +
                "2026-12-21 13:21:25.000 [LOAD] loading screen 30.0 s: Breezehome -> ??? (slow)\n");
            var r = SkyrimDiag.Read([w, b]);
            Assert.Equal("Uthgerd's House", r.Single(x => x.Kind == "stall").Where, "an events CELL line with an apostrophe");
            Assert.Equal("Uthgerd's House", r.Single(x => x.At == T("2026-12-21 09:00:00")).Where, "a history CELL with an apostrophe");
            var last = r.Single(x => x.At == T("2026-12-21 12:00:00"));
            Assert.Equal("cetweaks.dll (215 caught access violations)", last.Suspects.Single(), "the access violations under another code first");
            Assert.Equal("The Bannered Mare", last.Where, "last place");
            var load = r.Single(x => x.Kind == "loading screen");
            Assert.Equal("Breezehome", load.Where, "\"???\" as the destination: the last cell");
            Assert.False(SkyrimDiag.Render(r).Contains("at ???"), "no 'at ???'");
        }
        finally { Directory.Delete(dir, true); }
    }
}
