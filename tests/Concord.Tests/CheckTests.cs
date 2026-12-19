using System.Text;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>The S11 checks on game files and logs: sound file headers (AudioCheck), Papyrus log triage, crash verdicts.</summary>
public static class CheckTests
{
    private static byte[] Wav(ushort tag, ushort channels = 1, uint rate = 44100, ushort bits = 16, bool extensible = false, ushort sub = 1)
    {
        var fmt = new List<byte>();
        fmt.AddRange(BitConverter.GetBytes(extensible ? (ushort)0xFFFE : tag));
        fmt.AddRange(BitConverter.GetBytes(channels));
        fmt.AddRange(BitConverter.GetBytes(rate));
        fmt.AddRange(BitConverter.GetBytes(rate * channels * bits / 8));
        fmt.AddRange(BitConverter.GetBytes((ushort)(channels * bits / 8)));
        fmt.AddRange(BitConverter.GetBytes(bits));
        if (extensible)
        {
            fmt.AddRange(BitConverter.GetBytes((ushort)22));
            fmt.AddRange(BitConverter.GetBytes(bits));
            fmt.AddRange(BitConverter.GetBytes(0u));
            fmt.AddRange(BitConverter.GetBytes(sub));
            fmt.AddRange(new byte[14]);
        }
        var b = new List<byte>();
        b.AddRange(Encoding.ASCII.GetBytes("RIFF")); b.AddRange(BitConverter.GetBytes(0u)); b.AddRange(Encoding.ASCII.GetBytes(tag == 0x0161 ? "XWMA" : "WAVE"));
        b.AddRange(Encoding.ASCII.GetBytes("fmt ")); b.AddRange(BitConverter.GetBytes((uint)fmt.Count)); b.AddRange(fmt);
        b.AddRange(Encoding.ASCII.GetBytes("data")); b.AddRange(BitConverter.GetBytes(0u));
        return b.ToArray();
    }

    [Test]
    public static void Audio_headers()
    {
        Assert.Null(AudioCheck.Judge(".wav", Wav(1)).Level, "16-bit PCM mono 44.1 kHz is fine");
        Assert.Equal("bad", AudioCheck.Judge(".wav", Wav(3, bits: 32)).Level, "IEEE float");
        Assert.Equal("bad", AudioCheck.Judge(".wav", Wav(2)).Level, "MS ADPCM");
        Assert.Equal("odd", AudioCheck.Judge(".wav", Wav(1, bits: 24)).Level, "24-bit PCM");
        Assert.Equal("odd", AudioCheck.Judge(".wav", Wav(1, rate: 96000)).Level, "96 kHz");
        Assert.Equal("odd", AudioCheck.Judge(".wav", Wav(1, extensible: true)).Level, "extensible PCM");
        Assert.Equal("bad", AudioCheck.Judge(".wav", Wav(1, extensible: true, sub: 3, bits: 32)).Level, "extensible float");
        Assert.Null(AudioCheck.Judge(".xwm", Wav(0x0161, channels: 2)).Level, "WMA in XWM");
        Assert.Equal("bad", AudioCheck.Judge(".wav", Encoding.ASCII.GetBytes("not audio at all")).Level, "no RIFF header");
    }

    [Test]
    public static void Papyrus_log_triage()
    {
        var file = Path.Combine(Path.GetTempPath(), $"concord-test-{Guid.NewGuid():N}.log");
        File.WriteAllLines(file,
        [
            "[10/19/2026 - 01:00:00AM] Papyrus log opened (PC)",
            "[10/19/2026 - 01:00:01AM] error: Cannot call IsInCombat() on a None object, aborting function call",
            "stack:",
            "\t[foo (01000801)].MyScript.OnUpdate() - \"MyScript.psc\" Line ?",
            "[10/19/2026 - 01:00:02AM] error: Cannot call IsInCombat() on a None object, aborting function call",
            "stack:",
            "\t[foo (01000802)].MyScript.OnUpdate() - \"MyScript.psc\" Line ?",
            "[10/19/2026 - 01:00:03AM] error: File \"Optional.esp\" does not exist or is not currently loaded.",
            "stack:",
            "\t<unknown self>.Game.GetFormFromFile() - \"<native>\" Line ?",
            "\t[q (02000800)].OtherScript.OnInit() - \"OtherScript.psc\" Line ?",
            "[10/19/2026 - 01:00:04AM] warning: Property Foo on script OldScript attached to  (03000800) cannot be initialized because the script no longer contains that property",
            "[10/19/2026 - 01:00:05AM] error: Native static function IsAmiiboSupported could find no matching static function on linked type Game. Function will not be bound.",
            "[10/19/2026 - 01:00:06AM] error: Native static function DoIt could find no matching static function on linked type ModApi. Function will not be bound.",
        ]);
        try
        {
            var r = PapyrusTriage.Read(file, s => s switch { "MyScript" => "ModA", "OtherScript" => "ModB", "OldScript" => "ModC", "Game" => "SKSE scripts", "ModApi" => "ModD", _ => null });
            var none = r.Groups.Single(g => g.Kind == "none-call");
            Assert.Equal(2, none.Count, "two None calls folded into one group");
            Assert.True(none.Counts && none.Mod == "ModA", "a None call counts against MyScript's mod");
            var probe = r.Groups.Single(g => g.Kind == "missing-plugin");
            Assert.True(probe.Script == "OtherScript" && !probe.Counts, "a soft-dependency probe: the caller, not counted");
            Assert.False(r.Groups.Single(g => g.Kind == "property-gone").Counts, "a property left in the save is not counted");
            Assert.False(r.Groups.Single(g => g.Kind == "native-unbound" && g.Script == "Game").Counts, "console-only Amiibo natives are not counted");
            Assert.True(r.Groups.Single(g => g.Kind == "native-unbound" && g.Script == "ModApi").Counts, "a DLL that lacks a native counts");
        }
        finally { File.Delete(file); }
    }

    [Test]
    public static void Crash_verdicts()
    {
        CrashLog Log(string file, int day) => new() { File = file, Time = new DateTime(2026, 10, day), Exception = "EXCEPTION_ACCESS_VIOLATION", Location = "SkyrimSE.exe+0EDBD16", AddressId = "70171" };
        var logs = new[] { Log("a.log", 6), Log("b.log", 6), Log("c.log", 14) };
        var sig = "EXCEPTION_ACCESS_VIOLATION at SkyrimSE.exe+0EDBD16";
        var none = CrashLogs.Triage("x", logs, null);
        Assert.False(none.Groups[0].Counts, "no verdict and no mod DLL: put on no mod");
        var fixedBefore = CrashLogs.Triage("x", logs, null, [new CrashVerdict { Signature = sig, Exception = "EXCEPTION_ACCESS_VIOLATION", Verdict = "fixed", Mod = "RaceMenu", At = "2026-10-10T00:00:00" }]);
        Assert.True(fixedBefore.Groups[0].Reopened && fixedBefore.Groups[0].Counts, "a crash after 'fixed' reopens it");
        var fixedAfter = CrashLogs.Triage("x", logs, null, [new CrashVerdict { Signature = sig, Exception = "EXCEPTION_ACCESS_VIOLATION", Verdict = "fixed", Mod = "RaceMenu", At = "2026-10-15T00:00:00" }]);
        Assert.False(fixedAfter.Groups[0].Counts, "fixed, and nothing since");
        var byId = CrashLogs.Triage("x", logs, null, [new CrashVerdict { Signature = "EXCEPTION_ACCESS_VIOLATION at SkyrimSE.exe+0EDBD00", AddressId = "70171", Exception = "EXCEPTION_ACCESS_VIOLATION", Verdict = "harmless" }]);
        Assert.Equal("harmless", byId.Groups[0].Verdict, "matched by Address Library id after a game update moved the offset");
        Assert.False(byId.Groups[0].Counts, "harmless never counts");
    }
}
