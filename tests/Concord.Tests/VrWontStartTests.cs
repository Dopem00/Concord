using Concord.Core.Mo2;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>WontStart full Skyrim VR support: SkyrimVR.exe, SKSEVR (including Root Builder), VR Address Library CSV,
/// Skyrim VR ESL Support for 1.71 headers, and sksevr.log / sksevr_loader.log.</summary>
public static class VrWontStartTests
{
    private static void SetupVrRig(string root, bool withSkse, bool rootBuilderSkse, bool withAddrLib, string? skseLog)
    {
        var game = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(game, "Data"));
        File.WriteAllText(Path.Combine(root, "ModOrganizer.ini"),
            $"[General]\ngameName=Skyrim VR\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
        File.WriteAllBytes(Path.Combine(game, "SkyrimVR.exe"), [1]);
        foreach (var esm in new[] { "Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm", "SkyrimVR.esm" })
            File.WriteAllBytes(Path.Combine(game, "Data", esm), MinimalEsm(1.70f));

        var mods = new List<string> { "+SomeDllMod" };
        Directory.CreateDirectory(Path.Combine(root, "mods", "SomeDllMod", "SKSE", "Plugins"));
        File.WriteAllBytes(Path.Combine(root, "mods", "SomeDllMod", "SKSE", "Plugins", "SomeVr.dll"), [1]);

        if (withSkse)
        {
            var target = rootBuilderSkse
                ? Directory.CreateDirectory(Path.Combine(root, "mods", "VR Boot", "Root")).FullName
                : game;
            if (rootBuilderSkse) mods.Add("+VR Boot");
            File.WriteAllBytes(Path.Combine(target, "sksevr_loader.exe"), [1]);
            File.WriteAllBytes(Path.Combine(target, "sksevr_1_4_15.dll"), [1]);
        }
        if (withAddrLib)
        {
            mods.Add("+VR AddrLib");
            var alDir = Directory.CreateDirectory(Path.Combine(root, "mods", "VR AddrLib", "SKSE", "Plugins")).FullName;
            File.WriteAllText(Path.Combine(alDir, "version-1-4-15-0.csv"), "id,offset\n1,0.324.0\n5115,0089dc0\n");
        }
        var prof = Directory.CreateDirectory(Path.Combine(root, "profiles", "Test")).FullName;
        File.WriteAllText(Path.Combine(prof, "modlist.txt"), string.Join("\n", mods) + "\n");
        File.WriteAllText(Path.Combine(prof, "plugins.txt"), "");
        File.WriteAllText(Path.Combine(prof, "loadorder.txt"), "");
        Directory.CreateDirectory(Path.Combine(root, "overwrite"));

        if (skseLog != null)
        {
            var skseDir = Directory.CreateDirectory(Path.Combine(root, "MyGames", "SKSE")).FullName;
            var logPath = Path.Combine(skseDir, "sksevr.log");
            File.WriteAllText(logPath, skseLog);
            // ensure mod DLL predates the log
            File.SetCreationTimeUtc(Path.Combine(root, "mods", "SomeDllMod", "SKSE", "Plugins", "SomeVr.dll"), DateTime.UtcNow.AddDays(-2));
            File.SetLastWriteTimeUtc(Path.Combine(root, "mods", "SomeDllMod", "SKSE", "Plugins", "SomeVr.dll"), DateTime.UtcNow.AddDays(-2));
        }
    }

    private static byte[] MinimalEsm(float version)
    {
        var b = new byte[24 + 6 + 12];
        System.Text.Encoding.ASCII.GetBytes("TES4").CopyTo(b, 0);
        BitConverter.GetBytes(18).CopyTo(b, 4);
        System.Text.Encoding.ASCII.GetBytes("HEDR").CopyTo(b, 24);
        BitConverter.GetBytes((ushort)12).CopyTo(b, 28);
        BitConverter.GetBytes(version).CopyTo(b, 30);
        return b;
    }

    private static WontStartReport RunWithVersion(string root, string gameVersion = "1.4.15.0", string skseVersion = "0.2.0.12")
    {
        var prev = WontStart.FileVersion;
        WontStart.FileVersion = f => Path.GetFileName(f).Equals("SkyrimVR.exe", StringComparison.OrdinalIgnoreCase) ? gameVersion : skseVersion;
        try
        {
            var inst = new Instance(root);
            return WontStart.Run(inst.Profile("Test"), new WontStartInput { MyGames = Path.Combine(root, "MyGames"), Now = DateTime.Now });
        }
        finally { WontStart.FileVersion = prev; }
    }

    [Test]
    public static void WontStart_runs_all_checks_on_healthy_Skyrim_VR_including_Root_Builder()
    {
        var root = Directory.CreateTempSubdirectory("concord-vr-ws-ok-").FullName;
        try
        {
            var game = Path.Combine(root, "game");
            var log =
                $"SKSEVR runtime: initialize (version = 2.0.12 010400F1 {DateTime.UtcNow.ToFileTimeUtc():X16}, os = 6.2 (9200))\n" +
                $"plugin directory = {game}\\Data\\SKSE\\Plugins\\\n" +
                $"checking plugin {game}\\Data\\SKSE\\Plugins\\\\SomeVr.dll\n" +
                $"plugin {game}\\Data\\SKSE\\Plugins\\\\SomeVr.dll (00000001 SomeVr 01000000) loaded correctly (handle 1)\n";
            SetupVrRig(root, withSkse: true, rootBuilderSkse: true, withAddrLib: true, skseLog: log);

            var r = RunWithVersion(root);
            Assert.Equal("1.4.15.0", r.Game, "reports SkyrimVR.exe version");
            Assert.Equal("2.0.12", r.Skse, "reports SKSEVR version from Root Builder");
            Assert.Equal(0, r.Stops, "no stops: " + string.Join(" | ", r.Findings.Select(f => f.Title)));
            Assert.Equal("ok", r.Checks.Single(c => c.Number == 1).State, "check 1 ok");
            Assert.Equal("ok", r.Checks.Single(c => c.Number == 2).State, "check 2 (SKSEVR) ok");
            Assert.Equal("ok", r.Checks.Single(c => c.Number == 3).State, "check 3 (VR Address Library) ok");
            Assert.Equal("ok", r.Checks.Single(c => c.Number == 7).State, "check 7 (sksevr.log) ok");
            Assert.True(r.Logs.Any(l => l.Path.EndsWith("sksevr.log", StringComparison.OrdinalIgnoreCase)), "logs list names sksevr.log");
            Assert.True(r.Logs.Any(l => l.Path.EndsWith("sksevr_loader.log", StringComparison.OrdinalIgnoreCase)), "logs list names sksevr_loader.log");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Test]
    public static void WontStart_catches_missing_SKSEVR_missing_VR_Address_Library_and_failed_sksevr_plugin()
    {
        var root = Directory.CreateTempSubdirectory("concord-vr-ws-bad-").FullName;
        try
        {
            var game = Path.Combine(root, "game");
            var log =
                $"SKSEVR runtime: initialize (version = 2.0.12 010400F1 {DateTime.UtcNow.ToFileTimeUtc():X16}, os = 6.2 (9200))\n" +
                $"plugin directory = {game}\\Data\\SKSE\\Plugins\\\n" +
                $"checking plugin {game}\\Data\\SKSE\\Plugins\\\\SomeVr.dll\n" +
                $"couldn't load plugin {game}\\Data\\SKSE\\Plugins\\\\SomeVr.dll (Error 126)\n";
            SetupVrRig(root, withSkse: false, rootBuilderSkse: false, withAddrLib: false, skseLog: log);

            var r = RunWithVersion(root);
            Assert.True(r.Findings.Any(f => f.Kind == "skse-missing" && f.Severity == WontStart.Stops),
                "flags missing SKSEVR as stop: " + string.Join(" | ", r.Findings.Select(f => $"{f.Kind}:{f.Severity}")));
            Assert.True(r.Findings.Any(f => f.Kind == "address-library" && (f.Link ?? "").Contains("58101")),
                "flags missing VR Address Library with Nexus 58101 link");
            Assert.True(r.Findings.Any(f => f.Kind == "skse-dll" && f.Title.Contains("SomeVr.dll")),
                "flags plugin failure from sksevr.log");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
