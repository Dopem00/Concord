using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Skyrim VR edition detection, game-matched My Games log resolution, and VR session/process/hook/LOOT checks.</summary>
public static class VrEditionAndLogsTests
{
    /// <summary>A real PE image whose FileVersion is overwritten to the given dotted version.</summary>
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

    private static Sandbox VrSandbox(bool rootBuilderSkse)
    {
        var sb = new Sandbox();
        var game = Path.Combine(sb.Root, "game");
        File.WriteAllText(Path.Combine(sb.Root, "ModOrganizer.ini"),
            $"[General]\ngameName=Skyrim VR\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
        File.WriteAllBytes(Path.Combine(game, "SkyrimVR.exe"), Versioned("1.4.15.0"));
        if (rootBuilderSkse)
        {
            var rootDir = Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "VR Boot", "Root")).FullName;
            File.WriteAllBytes(Path.Combine(rootDir, "sksevr_1_4_15.dll"), Versioned("0.2.0.12"));
            File.WriteAllBytes(Path.Combine(rootDir, "sksevr_loader.exe"), Versioned("0.2.0.12"));
            var ml = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
            File.WriteAllText(ml, "+VR Boot\n" + File.ReadAllText(ml));
        }
        else
        {
            File.WriteAllBytes(Path.Combine(game, "sksevr_1_4_15.dll"), Versioned("0.2.0.12"));
            File.WriteAllBytes(Path.Combine(game, "sksevr_loader.exe"), Versioned("0.2.0.12"));
        }
        sb.Write("mods/VR AddrLib/SKSE/Plugins/version-1-4-15-0.csv", "id,offset\n1,0.324.0\n5115,0089dc0\n");
        var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        File.WriteAllText(list, "+VR AddrLib\n" + File.ReadAllText(list));
        return sb;
    }

    [Test]
    public static void Preflight_detects_Skyrim_VR_SKSEVR_and_VR_Address_Library()
    {
        foreach (var rootBuilder in new[] { false, true })
        {
            using var sb = VrSandbox(rootBuilder);
            var inst = new Instance(sb.Root);
            var pre = Preflight.Run(inst, "Test", Workspace.Open(sb.Ws));
            var game = pre.Checks.Single(c => c.Id == "game");
            var skse = pre.Checks.Single(c => c.Id == "skse");
            var al = pre.Checks.Single(c => c.Id == "address_library");

            Assert.Equal("ok", game.Status, $"game (rootBuilder={rootBuilder}): {game.Detail}");
            Assert.Contains("SkyrimVR.exe 1.4.15.0", game.Detail, "game detail names SkyrimVR.exe");
            Assert.Equal("ok", skse.Status, $"skse (rootBuilder={rootBuilder}): {skse.Detail}");
            Assert.Contains("sksevr_1_4_15.dll", skse.Detail, "skse detail names sksevr dll");
            if (rootBuilder) Assert.Contains("Root Builder", skse.Detail, "notes Root Builder");
            Assert.Equal("ok", al.Status, $"address library (rootBuilder={rootBuilder}): {al.Detail}");
            Assert.Contains("version-1-4-15-0.csv", al.Detail, "names VR CSV database");

            var checklist = Checklist.Build(pre, inst, "solo", []);
            Assert.Contains("VR", checklist.Rows.Single(r => r.Id == "game").Name, "checklist game row names VR");
            Assert.Contains("SKSEVR", checklist.Rows.Single(r => r.Id == "skse").Name, "checklist skse row names SKSEVR");
            Assert.Contains("58101", checklist.Rows.Single(r => r.Id == "address_library").Link ?? "", "checklist links VR Address Library");
        }
    }

    [Test]
    public static void Logs_where_prefers_workspace_edition_over_newer_other_edition_logs()
    {
        var home = Directory.CreateTempSubdirectory("concord-vr-home-").FullName;
        var prevDocs = Environment.GetEnvironmentVariable("CONCORD_DOCUMENTS");
        var prevApp = Environment.GetEnvironmentVariable("CONCORD_APPDATA");
        try
        {
            var docs = Path.Combine(home, "Documents");
            Environment.SetEnvironmentVariable("CONCORD_DOCUMENTS", docs);
            Environment.SetEnvironmentVariable("CONCORD_APPDATA", Path.Combine(home, "AppData"));

            var seDir = Directory.CreateDirectory(Path.Combine(docs, "My Games", "Skyrim Special Edition", "SKSE")).FullName;
            var vrDir = Directory.CreateDirectory(Path.Combine(docs, "My Games", "Skyrim VR", "SKSE")).FullName;
            var seLog = Path.Combine(seDir, "skse64.log");
            var vrLog = Path.Combine(vrDir, "sksevr.log");
            File.WriteAllText(seLog, "SKSE64 runtime\n");
            File.WriteAllText(vrLog, "SKSEVR runtime\n");
            // SE log is much newer than VR log
            File.SetLastWriteTime(vrLog, DateTime.Now.AddDays(-5));
            File.SetLastWriteTime(seLog, DateTime.Now);

            using var vrSb = VrSandbox(rootBuilderSkse: false);
            var (code, text, err) = vrSb.RunSplit("logs", "where", "--json");
            Assert.Equal(0, code, "logs where on VR: " + err);
            var j = JsonNode.Parse(text)!.AsObject();
            Assert.Equal(Path.Combine(docs, "My Games", "Skyrim VR"), j["my_games"]!.GetValue<string>(),
                "VR workspace must pick My Games\\Skyrim VR even when SE log is newer");

            // Flip timestamps: VR newer than SE; an SE workspace must still pick SE
            File.SetLastWriteTime(seLog, DateTime.Now.AddDays(-5));
            File.SetLastWriteTime(vrLog, DateTime.Now);
            using var seSb = new Sandbox();
            File.WriteAllBytes(Path.Combine(seSb.Root, "game", "SkyrimSE.exe"), Versioned("1.6.1170.0"));
            var (seCode, seText, seErr) = seSb.RunSplit("logs", "where", "--json");
            Assert.Equal(0, seCode, "logs where on SE: " + seErr);
            var sej = JsonNode.Parse(seText)!.AsObject();
            Assert.Equal(Path.Combine(docs, "My Games", "Skyrim Special Edition"), sej["my_games"]!.GetValue<string>(),
                "SE workspace must pick My Games\\Skyrim Special Edition even when VR log is newer");

            // Missing message in VR folder should name sksevr.log
            File.Delete(vrLog);
            var missing = GameFolders.Missing(Path.Combine(docs, "My Games", "Skyrim VR"));
            Assert.True(missing.Any(m => m.Contains("sksevr.log")), "VR missing note names sksevr.log: " + string.Join(" | ", missing));
        }
        finally
        {
            Environment.SetEnvironmentVariable("CONCORD_DOCUMENTS", prevDocs);
            Environment.SetEnvironmentVariable("CONCORD_APPDATA", prevApp);
            try { Directory.Delete(home, true); } catch (IOException) { }
        }
    }

    [Test]
    public static void Sessions_attributes_SkyrimVR_usvfs_logs_to_profile()
    {
        var dir = Directory.CreateTempSubdirectory("concord-vr-sess-").FullName;
        try
        {
            var logs = Directory.CreateDirectory(Path.Combine(dir, "logs")).FullName;
            var start = DateTime.UtcNow.AddMinutes(-5);
            var logPath = Path.Combine(logs, $"usvfs-{start:yyyy-MM-dd_HH-mm-ss}.log");
            File.WriteAllText(logPath,
                "inithooks called mod_organizer_instance in process C:\\Games\\SkyrimVR\\SkyrimVR.exe:1234\n" +
                "mapped C:/MO2/profiles/VRProfile/plugins.txt\n");
            File.SetLastWriteTimeUtc(logPath, start.AddMinutes(1));

            var profile = Sessions.ProfileAt(dir, start.AddSeconds(30));
            Assert.Equal("VRProfile", profile, "usvfs log with SkyrimVR.exe must attribute to VRProfile");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Test]
    public static void HookMap_and_LeanCrashHelper_parse_SkyrimVR_offsets()
    {
        // Minimal valid format-5 Address Library database mapping id 5115 -> RVA 0x1000
        var buf = new byte[96 + 4 * 5116];
        BitConverter.GetBytes(5).CopyTo(buf, 0);
        BitConverter.GetBytes(1u).CopyTo(buf, 4);
        BitConverter.GetBytes(4u).CopyTo(buf, 8);
        BitConverter.GetBytes(15u).CopyTo(buf, 12);
        BitConverter.GetBytes(8).CopyTo(buf, 84);
        BitConverter.GetBytes(5116).CopyTo(buf, 92);
        BitConverter.GetBytes(0x1000u).CopyTo(buf, 96 + 5115 * 4);
        var lib = AddressLibrary.Parse(buf, "test.bin");

        var sites = HookMap.ReadLog("Mod.dll", "Mod.log", ["Hooked Foo at SkyrimVR.exe+1010"], lib);
        Assert.Equal(1, sites.Count, "HookMap must recognize SkyrimVR.exe+RVA");
        Assert.Equal(5115ul, sites[0].Id, "mapped to id 5115");
        Assert.Equal(0x10u, sites[0].Offset, "mapped offset +0x10");

        var tmp = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tmp, "time 2026-12-20 12:00:00\nexception EXCEPTION_ACCESS_VIOLATION\nhook SkyrimVR.exe+1010 1 call Mod.dll+50\n");
            var hooks = LeanCrashHelper.ReadHooks(tmp);
            Assert.Equal(1, hooks.Hooks.Count, "LeanCrashHelper must parse hook SkyrimVR.exe+RVA");
            Assert.Equal(0x1010u, hooks.Hooks[0].Rva, "RVA");
        }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }

    [Test]
    public static void ListDates_Played_reads_sksevr_log_and_process_guards_include_sksevr_loader()
    {
        using var sb = VrSandbox(rootBuilderSkse: false);
        var vrMyGames = Directory.CreateDirectory(Path.Combine(sb.Root, "VRMyGames", "SKSE")).Parent!.FullName;
        var log = Path.Combine(vrMyGames, "SKSE", "sksevr.log");
        File.WriteAllText(log, "SKSEVR runtime\n");
        var stamp = DateTime.Now.AddMinutes(-10);
        File.SetLastWriteTime(log, stamp);

        var played = new ListDates(Workspace.Open(sb.Ws), new Instance(sb.Root).Profile("Test")).Played(vrMyGames);
        Assert.NotNull(played, "ListDates.Played must recognize sksevr.log");

        Assert.True(Mo2Change.Game.Contains("sksevr_loader", StringComparer.OrdinalIgnoreCase), "Mo2Change.Game includes sksevr_loader");

        // LOOT masterlist prefers Skyrim VR folder on VR instances
        var local = Directory.CreateTempSubdirectory("concord-vr-loot-").FullName;
        var prevLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", local);
            var vrLoot = Path.Combine(local, "LOOT", "games", "Skyrim VR", "masterlist.yaml");
            Directory.CreateDirectory(Path.GetDirectoryName(vrLoot)!);
            File.WriteAllText(vrLoot, "plugins: []\n");
            Assert.Equal(vrLoot, Loot.DefaultMasterlist(new Instance(sb.Root)), "VR instance uses LOOT Skyrim VR masterlist");
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", prevLocal);
            try { Directory.Delete(local, true); } catch (IOException) { }
        }
    }
}
