using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>ROADMAP 4.1: crash -> named cause -> fix plan -> tracked fix -> did it come back (CrashLoop, concord crash loop).</summary>
public static class CrashLoopTests
{
    private static readonly DateTime Day = new(2026, 12, 20, 12, 0, 0);

    /// <summary>A Crash Logger log: the exception at module+offset, an Address Library id on frame 0 for the game, extra
    /// frames and objects near the crash.</summary>
    private static string Log(DateTime at, string module = "SkyrimSE.exe", string offset = "01B4D9F", string? id = "13663",
        string exception = "EXCEPTION_ACCESS_VIOLATION", string[]? frames = null, string[]? plugins = null) =>
        $"CRASH TIME: {at:yyyy-MM-dd HH:mm:ss}\nSkyrim SSE v1.7.104\nCrashLoggerSSE v1-29-3-0\n\n" +
        $"Unhandled exception \"{exception}\" at 0x7FF6B3684D9F {module}+{offset}\tcmp [rdi], eax\n\n" +
        "SYSTEM SPECS:\n\tProcess Uptime: 00:11:26 (686426ms)\n\n" +
        "CALL STACK ([P]robable / [S]tack scan):\n" +
        $"\t[ 0][P] 0x7FF6B3684D9F                   {module}+{offset}{(id != null ? $" -> {id}+0x1F" : "")}\tcmp [rdi], eax\n" +
        string.Concat((frames ?? []).Select((f, i) => $"\t[ {i + 1}][P] 0x7FF6B39B4D59                   SkyrimSE.exe+04E4D59\tmov eax, [rdi] |  {f}\n")) +
        "\nPOSSIBLE RELEVANT OBJECTS:\n" +
        string.Concat((plugins ?? []).Select(p => $"\tRSP+50: (TESObjectREFR*) \"Door\" [0x00012345] (\"{p}\")\n")) +
        "\nSKSE PLUGINS:\n\tCrashLogger.dll\n";

    private static string Write(string dir, DateTime at, string text)
    {
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, $"crash-{at:yyyy-MM-dd-HH-mm-ss}.log");
        File.WriteAllText(f, text);
        return f;
    }

    private static string Temp() => Directory.CreateTempSubdirectory("concord-crashloop-").FullName;

    private static List<KnownFix> Fixes() =>
    [
        new("t-door", "Test Door Fix", "Someone", false, "https://example.invalid/door", "a null cell in a door path", "a test",
            [new CrashAt(new Regex(@"^SkyrimSE\.exe\+0*1B4D9F$", RegexOptions.IgnoreCase), null)],
            [new CrashAt(new Regex("TeleportDoorSearch::", RegexOptions.IgnoreCase), null)], []),
    ];

    [Test]
    public static void Signatures_match_across_repeated_crash_logs()
    {
        var dir = Temp();
        try
        {
            var a = CrashLoop.SignatureOf(CrashLogs.Parse(Write(dir, Day, Log(Day))))!;
            var b = CrashLoop.SignatureOf(CrashLogs.Parse(Write(dir, Day.AddHours(3), Log(Day.AddHours(3), offset: "1B4D9F"))))!;
            Assert.Equal("EXCEPTION_ACCESS_VIOLATION@skyrimse.exe+1B4D9F", a.Key, "the normalized key (no leading zeros, module lower case)");
            Assert.Equal(a.Key, b.Key, "the same crash in two sessions has one key");
            Assert.Equal("EXCEPTION_ACCESS_VIOLATION@skyrimse.exe#13663", a.IdKey, "the Address Library id key");
            Assert.True(a.Matches(b), "the same crash matches");
            // another game build: the offset moved, the Address Library id did not
            var moved = CrashLoop.SignatureOf(CrashLogs.Parse(Write(dir, Day.AddHours(4), Log(Day.AddHours(4), offset: "01C0000"))))!;
            Assert.True(a.Matches(moved), "same id, moved offset: the same crash");
            var other = CrashLoop.SignatureOf(CrashLogs.Parse(Write(dir, Day.AddHours(5), Log(Day.AddHours(5), offset: "0200000", id: "99999"))))!;
            Assert.False(a.Matches(other), "another place is another crash");
            var otherExc = CrashLoop.SignatureOf(CrashLogs.Parse(Write(dir, Day.AddHours(6), Log(Day.AddHours(6), exception: "EXCEPTION_STACK_OVERFLOW"))))!;
            Assert.False(a.Matches(otherExc), "another exception is another crash");
            // typed forms
            Assert.Equal(a.Key, CrashLoop.ParseSignature("EXCEPTION_ACCESS_VIOLATION at SkyrimSE.exe+01B4D9F")!.Key, "'concord crashes' form");
            Assert.Equal(a.Key, CrashLoop.ParseSignature(a.Key)!.Key, "the stored form reads back");
            Assert.True(CrashLoop.ParseSignature("SkyrimSE.exe+1b4d9f")!.Matches(a), "no exception typed: any exception");
            Assert.True(CrashLoop.ParseSignature("EXCEPTION_ACCESS_VIOLATION@SkyrimSE.exe#13663")!.Matches(moved), "by id only");
            Assert.Null(CrashLoop.ParseSignature("not a signature"), "nonsense is refused");
            Assert.Null(CrashLoop.SignatureOf(new CrashLog { File = "x.log" }), "an unreadable log has no signature");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Named_cause_and_plan_known_fix_and_fallbacks()
    {
        var dir = Temp();
        try
        {
            var known = CrashLoop.Read(Write(dir, Day, Log(Day, frames: ["TeleportDoorSearch::ExpandNode"])), Fixes());
            Assert.Equal("install-fix", known.Plan.Kind, "a known fix is the plan");
            Assert.Equal(("Test Door Fix", "t-door", "https://example.invalid/door"), (known.Plan.Cause, known.Plan.CauseId, known.Plan.Url), "the named cause");
            Assert.True(known.Plan.Steps.Count > 0 && known.Plan.Preview.Length > 0 && known.Plan.Undo.Contains("Disable"), "steps, preview and undo");
            Assert.True(known.Sha256 is { Length: 64 }, "the log's hash");

            // the same place without the stack the fix needs: not that fix
            var noStack = CrashLoop.Read(Write(dir, Day.AddMinutes(1), Log(Day.AddMinutes(1), plugins: ["Suspect.esp"])), Fixes());
            Assert.Equal("review-plugins", noStack.Plan.Kind, "game code with a plugin near: review it");
            Assert.Contains("Suspect.esp", noStack.Plan.Cause, "the plugin is named");
            Assert.Null(noStack.Plan.CauseId, "no known fix");

            var dll = CrashLoop.Read(Write(dir, Day.AddMinutes(2), Log(Day.AddMinutes(2), module: "SomeMod.dll", offset: "0004C5F", id: null)), Fixes());
            Assert.Equal("update-or-disable-dll", dll.Plan.Kind, "a mod's own DLL: update or disable it");
            Assert.Contains("SomeMod.dll", dll.Plan.Cause, "the DLL is named");
            Assert.Contains("concord mo2 rollback", dll.Plan.Undo, "undo through the safe window");

            var host = CrashLoop.Read(Write(dir, Day.AddMinutes(3), Log(Day.AddMinutes(3), module: "tbbmalloc.dll", offset: "0001234", id: null)), Fixes());
            Assert.Equal("manual-review", host.Plan.Kind, "a host DLL with nothing near: never put on that DLL");

            var bad = Path.Combine(dir, "crash-2026-12-20-13-00-00.log");
            File.WriteAllText(bad, "CRASH TIME: 2026-12-20 13:00:00\ncut off\n");
            var unread = CrashLoop.Read(bad, Fixes());
            Assert.Null(unread.Signature, "no signature");
            Assert.Equal("manual-review", unread.Plan.Kind, "an unreadable log: read it by hand");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Tracked_fix_goes_pending_then_resolved_then_recurred()
    {
        var dir = Temp();
        var logs = Path.Combine(dir, "SKSE");
        var store = Path.Combine(dir, "state", "crash-loop.json");
        try
        {
            var baseline = Write(logs, Day, Log(Day));
            var sig = CrashLoop.SignatureOf(CrashLogs.Parse(baseline))!;
            var t = CrashLoop.Track(store, sig, "Test Door Fix", "installed Test Door Fix", baseline, Day.AddMinutes(30));
            Assert.Equal(CrashFixStatus.PendingVerification, t.Status, "pending at first");
            Assert.True(t.Id.StartsWith("cf-") && t.BaselineSha256 is { Length: 64 }, "id and baseline hash");

            var now = Day.AddHours(1);
            var r = CrashLoop.VerifyOutcome(store, logs, [], 1, now).Single();
            Assert.Equal(CrashFixStatus.PendingVerification, r.Status, "nothing played since: pending");
            Assert.Contains("Not known yet (0 of 1 clean run", r.Summary, "pending summary");

            // a session before the fix does not count; one after it without a crash does
            var sessions = new List<PlayedSession>
            {
                new(Day.AddMinutes(-10), Day.AddMinutes(5), "before"),
                new(Day.AddHours(2), Day.AddHours(3), "after, clean"),
            };
            now = Day.AddHours(4);
            r = CrashLoop.VerifyOutcome(store, logs, sessions, 1, now).Single();
            Assert.Equal(CrashFixStatus.Resolved, r.Status, "one clean session after the fix");
            Assert.Equal("Fix for Test Door Fix — did it come back? No (1 clean run since fix)", r.Summary, "resolved summary");
            r = CrashLoop.VerifyOutcome(store, logs, sessions, 2, now).Single();
            Assert.Equal(CrashFixStatus.PendingVerification, r.Status, "two needed, one seen");

            // a check-in is a clean run too
            CrashLoop.CheckIn(store, Day.AddHours(5), "played an hour");
            r = CrashLoop.VerifyOutcome(store, logs, sessions, 2, Day.AddHours(6)).Single();
            Assert.Equal(CrashFixStatus.Resolved, r.Status, "session + check-in = two clean runs");
            Assert.Contains("No (2 clean runs since fix)", r.Summary, "plural");

            // the crash comes back in a later session
            var again = Day.AddHours(7);
            Write(logs, again, Log(again, offset: "1B4D9F"));
            sessions.Add(new(again.AddMinutes(-20), again, "after, crashed"));
            r = CrashLoop.VerifyOutcome(store, logs, sessions, 1, Day.AddHours(8)).Single();
            Assert.Equal(CrashFixStatus.Recurred, r.Status, "the same signature again");
            Assert.Equal(1, r.Recurrences.Count, "one recurrence");
            Assert.Equal(again.ToString("s"), r.Recurrences[0].At, "its time");
            Assert.Contains("Yes — recurred 1x, last at 2026-12-20 19:00:00", r.Summary, "recurred summary");
            Assert.Equal(CrashFixStatus.Recurred, CrashLoop.Load(store).Fixes.Single().Status, "the store was written back");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_different_crash_after_the_fix_is_not_a_recurrence()
    {
        var dir = Temp();
        var logs = Path.Combine(dir, "SKSE");
        var store = Path.Combine(dir, "crash-loop.json");
        try
        {
            var baseline = Write(logs, Day, Log(Day));
            CrashLoop.Track(store, CrashLoop.SignatureOf(CrashLogs.Parse(baseline))!, "Test Door Fix", "installed it", baseline, Day.AddMinutes(30));
            var other = Day.AddHours(2);
            Write(logs, other, Log(other, module: "SomeMod.dll", offset: "0004C5F", id: null));
            // a copy of the baseline log with a later name is not a new crash
            File.Copy(baseline, Path.Combine(logs, $"crash-{Day.AddHours(2.5):yyyy-MM-dd-HH-mm-ss}.log"));
            var sessions = new List<PlayedSession> { new(other.AddMinutes(-30), other, "crashed elsewhere") };
            var r = CrashLoop.VerifyOutcome(store, logs, sessions, 1, Day.AddHours(5)).Single();
            Assert.Equal(CrashFixStatus.PendingVerification, r.Status, "not recurred, and that session was not clean");
            Assert.Equal(0, r.Recurrences.Count, "no recurrence");
            Assert.Equal(1, r.OtherCrashes.Count, "the other crash is named");
            Assert.Equal("EXCEPTION_ACCESS_VIOLATION@somemod.dll+4C5F", r.OtherCrashes[0].Signature, "with its own signature");
            Assert.Contains("a different crash came since", r.Summary, "said in the summary");

            CrashLoop.CheckIn(store, Day.AddHours(6), null);
            r = CrashLoop.VerifyOutcome(store, logs, sessions, 1, Day.AddHours(7)).Single();
            Assert.Equal(CrashFixStatus.Resolved, r.Status, "a clean run later: resolved, the other crash still named");
            Assert.Contains("No (1 clean run since fix); a different crash came since", r.Summary, "resolved with the other crash noted");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_new_fix_for_the_same_crash_supersedes_the_open_one()
    {
        var dir = Temp();
        var store = Path.Combine(dir, "crash-loop.json");
        try
        {
            var sig = CrashLoop.ParseSignature("EXCEPTION_ACCESS_VIOLATION at SkyrimSE.exe+01B4D9F")!;
            var first = CrashLoop.Track(store, sig, "the door crash", "tried a setting", null, Day);
            var second = CrashLoop.Track(store, sig, "the door crash", "installed Test Door Fix", null, Day.AddHours(1));
            var other = CrashLoop.Track(store, CrashLoop.ParseSignature("SomeMod.dll+4C5F")!, "SomeMod", "updated SomeMod", null, Day.AddHours(1));
            var s = CrashLoop.Load(store);
            Assert.Equal(CrashFixStatus.Superseded, s.Fixes.Single(f => f.Id == first.Id).Status, "the older fix is superseded");
            Assert.Equal(second.Id, s.Fixes.Single(f => f.Id == first.Id).SupersededBy, "by the newer one");
            Assert.Equal(CrashFixStatus.PendingVerification, s.Fixes.Single(f => f.Id == other.Id).Status, "another signature is untouched");
            var r = CrashLoop.VerifyOutcome(store, Path.Combine(dir, "none"), [], 1, Day.AddHours(2));
            Assert.Equal(CrashFixStatus.Superseded, r.Single(f => f.Id == first.Id).Status, "verify keeps it superseded");
            Assert.Contains("replaced by a later fix", r.Single(f => f.Id == first.Id).Summary, "said so");
            var threw = false;
            try { CrashLoop.Track(store, sig, "x", " ", null, Day); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "a fix needs words");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Store_json_and_plain_rendering()
    {
        var dir = Temp();
        var store = Path.Combine(dir, "crash-loop.json");
        try
        {
            var t = CrashLoop.Track(store, CrashLoop.ParseSignature("EXCEPTION_ACCESS_VIOLATION@skyrimse.exe+1B4D9F#13663")!, "Test Door Fix", "installed it", null, Day);
            var o = JsonNode.Parse(File.ReadAllText(store))!["fixes"]!.AsArray().Single()!;
            Assert.Equal("PendingVerification", o["status"]!.GetValue<string>(), "status as a word");
            Assert.Equal(("13663", "2026-12-20T12:00:00", "installed it"), (o["address_id"]!.GetValue<string>(), o["tracked_at"]!.GetValue<string>(),
                o["fix"]!.GetValue<string>()), "snake_case fields");
            var text = CrashLoop.Render(CrashLoop.Load(store).Fixes);
            Assert.Contains($"[PendingVerification] {t.Id}: Fix for Test Door Fix — did it come back? Not known yet", text, "the plain line");
            Assert.Contains("(Address Library id 13663)", text, "the id");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Cli_crash_loop_plan_track_verify_status()
    {
        using var s = new Sandbox();
        var file = Path.Combine(s.Root, "knownfixes.json");
        File.WriteAllText(file, """
            { "fixes": [ { "id": "t-door", "name": "Test Door Fix", "author": "Someone", "url": "https://example.invalid/door", "fixes": "a test",
              "match": { "crash": ["^SkyrimSE\\.exe\\+0*1B4D9F$"] } } ] }
            """);
        KnownFixes.FileOverride = file;
        try
        {
            var logs = Path.Combine(s.MyGames, "SKSE");
            var at = DateTime.Now.AddHours(-2);
            var baseline = Write(logs, at, Log(at));
            Assert.True(Concord.Cli.Program.Commands.ContainsKey("crash"), "crash in the command table");
            Assert.Equal(1, s.Run("crash", "loop", "nonsense").Code, "an unknown action is a usage error");
            Assert.False(Concord.Cli.Program.Writes(["crash", "loop", "status"]), "status reads");
            Assert.True(Concord.Cli.Program.Writes(["crash", "loop", "track", "--fix", "x"]), "track writes");

            var (code, text) = s.Run("crash", "loop", "plan", "--dir", logs, "--json");
            Assert.Equal(0, code, "plan: " + text);
            var plan = JsonNode.Parse(text[text.IndexOf('{')..])!;
            Assert.Equal("EXCEPTION_ACCESS_VIOLATION@skyrimse.exe+1B4D9F", plan["signature"]!.GetValue<string>(), "the latest log's signature");
            Assert.Equal(("install-fix", "Test Door Fix"), (plan["plan"]!["kind"]!.GetValue<string>(), plan["plan"]!["cause"]!.GetValue<string>()), "the known fix");

            (code, text) = s.Run("crash", "loop", "plan", baseline);
            Assert.Equal(0, code, "plan text: " + text);
            Assert.Contains("cause: Test Door Fix", text, "plain cause");
            Assert.Contains("to undo:", text, "the undo line");

            (code, text) = s.Run("crash", "loop", "track", "--crash-log", baseline, "--fix", "installed Test Door Fix", "--json");
            Assert.Equal(0, code, "track: " + text);
            var tracked = JsonNode.Parse(text[text.IndexOf('{')..])!;
            Assert.Equal("Test Door Fix", tracked["cause"]!.GetValue<string>(), "the cause from the log");
            Assert.Equal("13663", tracked["address_id"]!.GetValue<string>(), "the id from the log");
            Assert.True(File.Exists(Path.Combine(s.Ws, "decisions", "crash-loop.json")), "the workspace's store");

            // a log named as the crash check names it (the window's Watch for it): found in the folder that check read
            Json.Write(s.State("crashes.json"), new CrashReport { Folder = logs, Logs = 1 });
            (code, text) = s.Run("crash", "loop", "track", "--store", Path.Combine(s.Root, "named.json"), "--workspace", s.Ws, "--crash-log", Path.GetFileName(baseline), "--fix", "the same by name", "--json");
            Assert.Equal(0, code, "track by the crash list's name: " + text);
            // the log was deleted since: the signature the crash check kept is watched
            Json.Write(s.State("crashes.json"), new CrashReport { Folder = logs, Logs = 1, Groups = [new CrashGroup { Signature = "EXCEPTION_ACCESS_VIOLATION at Snow.dll+0012AB", Where = "mod 'Snowy Paths'", Files = ["deleted.log"] }] });
            (code, text) = s.Run("crash", "loop", "track", "--store", Path.Combine(s.Root, "gone.json"), "--workspace", s.Ws, "--crash-log", "deleted.log", "--fix", "updated it", "--json");
            Assert.Equal(0, code, "a deleted log of the list: " + text);
            Assert.True(text.Contains("snow.dll", StringComparison.OrdinalIgnoreCase) && text.Contains("Snowy Paths"), "its signature and cause: " + text);
            Assert.Equal(1, s.Run("crash", "loop", "track", "--crash-log", "not-there.log", "--fix", "x").Code, "a log that is not there");

            (code, text) = s.Run("crash", "loop", "track", "--signature", "nonsense", "--cause", "x", "--fix", "y");
            Assert.Equal(1, code, "a bad signature is refused");

            (code, text) = s.Run("crash", "loop", "verify", "--dir", logs);
            Assert.Equal(0, code, "verify: " + text);
            Assert.Contains("did it come back? Not known yet", text, "pending");

            Assert.Equal(0, s.Run("crash", "loop", "checkin", "--note", "clean hour").Code, "check-in");
            (code, text) = s.Run("crash", "loop", "verify", "--dir", logs, "--json");
            Assert.Equal(0, code, "verify json: " + text);
            var v = JsonNode.Parse(text[text.IndexOf('{')..])!;
            Assert.Equal("Resolved", v["fixes"]!.AsArray().Single()!["status"]!.GetValue<string>(), "a check-in resolves it");

            var later = DateTime.Now.AddMinutes(1);
            Write(logs, later, Log(later));
            (code, text) = s.Run("crash", "loop", "verify", "--dir", logs, "--sessions", "1");
            Assert.Equal(2, code, "a recurrence finishes with warnings: " + text);
            Assert.Contains("Yes — recurred 1x", text, "recurred");
            Assert.Equal(1, s.Run("crash", "loop", "verify", "--dir", logs, "--sessions", "0").Code, "--sessions 0 is refused");

            (code, text) = s.Run("crash", "loop", "status", "--json");
            Assert.Equal(0, code, "status: " + text);
            var st = JsonNode.Parse(text[text.IndexOf('{')..])!;
            Assert.Equal("Recurred", st["fixes"]!.AsArray().Single()!["status"]!.GetValue<string>(), "status reads the store");
            Assert.Equal(1, st["check_ins"]!.AsArray().Count, "the check-in");
            (code, text) = s.Run("crash", "loop", "status");
            Assert.Contains("1 tracked fix(es): 1 Recurred", text, "plain status");

            // an explicit store needs no workspace default
            var own = Path.Combine(s.Root, "own", "loop.json");
            (code, text) = s.Run("crash", "loop", "track", "--store", own, "--signature", "SomeMod.dll+4C5F", "--cause", "SomeMod", "--fix", "updated it");
            Assert.Equal(0, code, "track --store: " + text);
            Assert.True(File.Exists(own), "written to --store");
        }
        finally { KnownFixes.FileOverride = null; }
    }
}
