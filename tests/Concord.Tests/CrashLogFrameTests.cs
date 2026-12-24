using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>CrashLogs' frame parser: the Address Library id ("-> 13663+0x1F") on the crash's own frame, wherever Crash Logger
/// puts it on the line (right after module+offset, or after the instruction and the "| Symbol").</summary>
public static class CrashLogFrameTests
{
    private static string Log(string frame0, string location = "SkyrimSE.exe+01B4D9F") =>
        "CRASH TIME: 2026-12-20 12:00:00\nSkyrim SSE v1.7.104\nCrashLoggerSSE v1-29-3-0\n\n" +
        $"Unhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF6B3684D9F {location}\tcmp [rdi], eax\n\n" +
        "SYSTEM SPECS:\n\tProcess Uptime: 00:11:26 (686426ms)\n\n" +
        "CALL STACK ([P]robable / [S]tack scan):\n" +
        $"\t[ 0][P] 0x7FF6B3684D9F                   {frame0}\n" +
        "\t[ 1][P] 0x7FFA00001000                   SomeMod.dll+0001000\n\n" +
        "SKSE PLUGINS:\n\tCrashLogger.dll\n";

    private static CrashLog Parse(string dir, string name, string text)
    {
        var f = Path.Combine(dir, name);
        File.WriteAllText(f, text);
        return CrashLogs.Parse(f);
    }

    [Test]
    public static void AddressId_parses_in_every_frame_layout()
    {
        var dir = Directory.CreateTempSubdirectory("concord-crashframe-").FullName;
        try
        {
            var cases = new (string Frame, string? Id, string Why)[]
            {
                ("SkyrimSE.exe+01B4D9F -> 13663+0x1F\tcmp [rdi], eax", "13663", "right after module+offset"),
                ("SkyrimSE.exe+01B4D9F\tmov eax, [rdi] |  TeleportDoorSearch::Find -> 13663+0x1F", "13663", "after '| Symbol'"),
                ("SkyrimSE.exe+01B4D9F | Symbol -> 13663+0x1F", "13663", "'| Symbol ->' with no instruction"),
                ("SkyrimSE.exe+01B4D9F\tcmp [rdi], eax -> 13663+0x1F\tcmp [rdi], eax", "13663", "after the instruction"),
                ("SkyrimSE.exe+01B4D9F\tmov rax, [rcx+0x10] |  Mutex::Lock1", null, "no id: a hex operand is no id"),
                ("SkyrimSE.exe+01B4D9F", null, "a bare frame"),
            };
            var i = 0;
            foreach (var (frame, id, why) in cases)
            {
                var log = Parse(dir, $"crash-2026-12-20-12-00-{i++:00}.log", Log(frame));
                Assert.Equal("SkyrimSE.exe+01B4D9F", log.Location, "the location stays whole: " + why);
                Assert.Equal(id, log.AddressId, why);
            }
            // the id belongs to the crash's own frame only
            var other = Parse(dir, "crash-2026-12-20-12-01-00.log", Log("SkyrimSE.exe+0200000 | Symbol -> 99999+0x4"));
            Assert.Null(other.AddressId, "an id on another frame than the crash's is not the crash's");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_newest_crash_stands_first_however_often_an_old_one_happened()
    {
        var dir = Directory.CreateTempSubdirectory("concord-crashorder-").FullName;
        try
        {
            var logs = new List<CrashLog>();
            foreach (var t in new[] { "2024-06-01-10-00-00", "2024-06-02-10-00-00" })
                logs.Add(Parse(dir, $"crash-{t}.log", Log("SkyrimSE.exe+0111111", "SkyrimSE.exe+0111111").Replace("2026-12-20 12:00:00", t[..10] + " 10:00:00")));
            logs.Add(Parse(dir, "crash-2026-12-20-12-00-00.log", Log("SkyrimSE.exe+01B4D9F")));
            var r = CrashLogs.Triage(dir, logs, null);
            Assert.Equal("SkyrimSE.exe+01B4D9F|SkyrimSE.exe+0111111", string.Join("|", r.Groups.Select(g => g.Location)), "one crash of 2026 above two of 2024");
            Assert.Equal("1|2", string.Join("|", r.Groups.Select(g => g.Number)), "numbered in that order");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void CrashLoop_matches_by_id_from_a_symbol_frame()
    {
        var dir = Directory.CreateTempSubdirectory("concord-crashframe-").FullName;
        try
        {
            var a = CrashLoop.SignatureOf(Parse(dir, "crash-2026-12-20-12-00-00.log",
                Log("SkyrimSE.exe+01B4D9F\tmov eax, [rdi] |  TeleportDoorSearch::Find -> 13663+0x1F")))!;
            // another game build: the offset moved, the id did not
            var moved = CrashLoop.SignatureOf(Parse(dir, "crash-2026-12-20-13-00-00.log",
                Log("SkyrimSE.exe+01C0000 | TeleportDoorSearch::Find -> 13663+0x1F", "SkyrimSE.exe+01C0000")))!;
            Assert.Equal("EXCEPTION_ACCESS_VIOLATION@skyrimse.exe#13663", a.IdKey, "the id key from a '| Symbol' frame");
            Assert.True(a.Matches(moved), "same id, moved offset: the same crash");
            Assert.True(moved.Matches(a), "both ways");
            var otherId = CrashLoop.SignatureOf(Parse(dir, "crash-2026-12-20-14-00-00.log",
                Log("SkyrimSE.exe+01C0000 | Other::Thing -> 12345+0x2", "SkyrimSE.exe+01C0000")))!;
            Assert.False(a.Matches(otherId), "another id at another offset is another crash");
        }
        finally { Directory.Delete(dir, true); }
    }
}
