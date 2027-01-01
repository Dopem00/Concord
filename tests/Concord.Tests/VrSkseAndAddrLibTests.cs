using System.Text;
using System.Text.Json;
using Concord.Core.Deps;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>VR Address Library CSV parsing, Root Builder SKSEVR detection, and sksevr_*.dll scanning in NativeCheck.</summary>
public static class VrSkseAndAddrLibTests
{
    private static byte[] Versioned(string version)
    {
        var b = File.ReadAllBytes(typeof(object).Assembly.Location);
        var key = Encoding.Unicode.GetBytes("FileVersion\0");
        var at = b.AsSpan().LastIndexOf(key) + key.Length;
        while (b[at] == 0) at += 2;
        var end = at;
        while (b[end] != 0) end += 2;
        Assert.True(end - at >= version.Length * 2, "room for version");
        Array.Clear(b, at, end - at);
        Encoding.Unicode.GetBytes(version).CopyTo(b, at);
        var fixedInfo = b.AsSpan().LastIndexOf(BitConverter.GetBytes(0xFEEF04BD));
        var v = version.Split('.').Select(uint.Parse).ToArray();
        BitConverter.GetBytes(v[0] << 16 | v[1]).CopyTo(b, fixedInfo + 8);
        BitConverter.GetBytes(v[2] << 16 | v[3]).CopyTo(b, fixedInfo + 12);
        return b;
    }

    [Test]
    public static void AddressLibrary_FileName_and_Parse_support_Skyrim_VR_CSV()
    {
        Assert.Equal("version-1-4-15-0.csv", AddressLibrary.FileName("1.4.15.0"), "VR 1.4.15 uses version-1-4-15-0.csv");
        Assert.Equal("version-1-5-97-0.bin", AddressLibrary.FileName("1.5.97.0"), "SE 1.5.97 keeps version-*.bin");
        Assert.Equal("versionlib-1-6-1170-0.bin", AddressLibrary.FileName("1.6.1170.0"), "AE 1.6+ keeps versionlib-*.bin");

        var csv = "id,offset\n2,0.324.0\n5115,0089dc0\n5116,0089e40\n";
        var lib = AddressLibrary.Parse(Encoding.UTF8.GetBytes(csv), "version-1-4-15-0.csv");
        Assert.Equal(2, lib.Count, "entry count");
        Assert.Equal("0.324.0", lib.Version, "VR Address Library version");
        Assert.Equal(0x89dc0u, lib.Rva(5115), "id 5115 RVA");
        Assert.Equal(0x89e40u, lib.Rva(5116), "id 5116 RVA");
        var hit = lib.Containing(0x89dd0u);
        Assert.True(hit is { Id: 5115, Offset: 0x10 }, $"Containing maps RVA to (5115, 0x10), got {hit}");

        // Truncated CSV (header says 3 entries, only 1 present) must throw InvalidDataException
        var bad = "id,offset\n3,0.324.0\n5115,0089dc0\n";
        var threw = false;
        try { AddressLibrary.Parse(Encoding.UTF8.GetBytes(bad), "version-1-4-15-0.csv"); }
        catch (InvalidDataException) { threw = true; }
        Assert.True(threw, "count mismatch in VR CSV throws InvalidDataException");
    }

    [Test]
    public static void SkseDlls_Build_detects_Root_Builder_SKSEVR_and_scans_sksevr_dll_for_natives()
    {
        foreach (var rootBuilder in new[] { false, true })
        {
            using var sb = new Sandbox();
            var game = Path.Combine(sb.Root, "game");
            File.WriteAllText(Path.Combine(sb.Root, "ModOrganizer.ini"),
                $"[General]\ngameName=Skyrim VR\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
            File.WriteAllBytes(Path.Combine(game, "SkyrimVR.exe"), Versioned("1.4.15.0"));

            // Put SKSEVR runtime DLL either in game folder or in an enabled mod's Root\ folder (Root Builder)
            // Embed printable ASCII script & native names as SKSEVR's runtime DLL does
            var skseBytes = Versioned("0.2.0.12").Concat(Encoding.ASCII.GetBytes("\0Actor\0GetWarmthRating\0SKSE\0GetVersion\0")).ToArray();
            if (rootBuilder)
            {
                var rootDir = Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "VR Boot", "Root")).FullName;
                File.WriteAllBytes(Path.Combine(rootDir, "sksevr_1_4_15.dll"), skseBytes);
                var ml = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
                File.WriteAllText(ml, "+VR Boot\n" + File.ReadAllText(ml));
            }
            else
            {
                File.WriteAllBytes(Path.Combine(game, "sksevr_1_4_15.dll"), skseBytes);
            }

            // Simulate SKSE scripts with natives (as shipped by SKSEVR's Data\Scripts) + attachment so NativeCheck includes them
            sb.FakeRecords();
            Json.WriteLines(sb.State("scripts.jsonl"), [
                new ScriptSummary("Actor", "SKSE Scripts", true, null, [], [], [], ["GetWarmthRating"]),
                new ScriptSummary("SKSE", "SKSE Scripts", true, null, [], [], [], ["GetVersion"]),
            ]);
            Json.WriteLines(sb.State("attachments.jsonl"), [
                new Concord.Core.Extract.ScriptAttachment("Actor", "00000014", "Player", "NPC_", "Skyrim.esm", "vmad"),
                new Concord.Core.Extract.ScriptAttachment("SKSE", "00000015", "SkseQst", "QUST", "Skyrim.esm", "vmad"),
            ]);

            var (code, text) = sb.Run("dlls", "--my-games", sb.MyGames);
            Assert.True(code is 0 or 2, $"dlls runs (rootBuilder={rootBuilder}): {text}");
            var report = Json.Read<SkseDllReport>(sb.State("skse-dlls.json"))!;
            Assert.Equal("1.4.15.0", report.Runtime, $"runtime detected (rootBuilder={rootBuilder})");
            Assert.Equal("2.0.12", report.Skse, $"SKSEVR version detected (rootBuilder={rootBuilder})");
            Assert.NotNull(report.Natives, "natives checked");
            Assert.Equal(0, report.Natives!.Count,
                $"sksevr_1_4_15.dll provides Actor.GetWarmthRating and SKSE.GetVersion (rootBuilder={rootBuilder}); got: " +
                string.Join(" | ", report.Natives.Select(n => $"{n.Script}:{n.Level}({string.Join(",", n.Missing)})")));
        }
    }
}
