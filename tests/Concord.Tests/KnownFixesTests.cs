using Concord.Core.Deps;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Community known fixes (rules\knownfixes.json, 0.1.1): offsets of one game build, frames that must all be
/// there, the SKSE plugin check's and Papyrus log's patterns, LOOT's own fix suggestions; and real signatures from crash
/// logs read on the author's machine.</summary>
public static class KnownFixesTests
{
    private static string Ids(IEnumerable<KnownFix> f) => string.Join(",", f.Select(x => x.Id).Order(StringComparer.Ordinal));

    [Test]
    public static void Runtime_is_read_from_the_log_header()
    {
        Assert.Equal("1.7.104", KnownFixes.Runtime("CRASH TIME: 2026-12-18 02:00:15\nSkyrim SSE v1.7.104\nCrashLoggerSSE v1-29-3-0"), "Crash Logger");
        Assert.Equal("1.6.1170", KnownFixes.Runtime("SkyrimSE v1.6.1170\ntrainwreck v1.4.0"), "Trainwreck");
        Assert.Equal("vr", KnownFixes.Runtime("Skyrim VR v1.4.15\nCrashLoggerVR"), "VR");
        Assert.Null(KnownFixes.Runtime("no header here"), "nothing said");
    }

    [Test]
    public static void An_offset_of_one_game_build_matches_only_a_log_of_that_build()
    {
        var fixes = KnownFixes.Load();
        Assert.Equal("cs-enable-light", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+026FDD3", () => "SkyrimSE v1.6.1170")), "1.6.1170 offset on 1.6.1170");
        Assert.Equal("", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+026FDD3", () => "Skyrim SSE v1.7.104")), "the same offset on 1.7.104 is another function");
        Assert.Equal("cs-enable-light", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+0275513", () => "Skyrim SSE v1.7.104")), "its 1.7.104 offset");
        Assert.Equal("", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+026FDD3", () => "")), "a log that does not say its build matches no build's offset");
        Assert.Equal("cs-enable-light", Ids(KnownFixes.ForCrash(fixes, "SkyrimVR.exe+02318D3", () => "Skyrim VR v1.4.15")), "VR");
    }

    /// <summary>Signatures of real crash logs (the author's SKSE folder, read-only): header and exception line as written.</summary>
    [Test]
    public static void Real_crash_logs_name_their_fixes()
    {
        var fixes = KnownFixes.Load();
        // Crashlogs/2024-06-19-00-32-32.log (Trainwreck, 1.6.1170)
        const string enable = "SkyrimSE v1.6.1170\ntrainwreck v1.4.0\n\nUnhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF62C3CFDD3 SkyrimSE.exe+026FDD3";
        Assert.Equal("cs-enable-light", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+026FDD3", () => enable)), "2024-06-19: Chicken Soup's NPC enable fix");
        // Crashlogs/2024-06-17-23-50-41.log: a DLL's own offset counts on any build
        const string xwma = "SkyrimSE v1.6.1170\ntrainwreck v1.4.0\n\nUnhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FFFC570CD25 XAudio2_7.dll+002CD25";
        Assert.Equal("cs-xwma-table", Ids(KnownFixes.ForCrash(fixes, "XAudio2_7.dll+002CD25", () => xwma)), "2024-06-17: a broken xWMA packet table");
        // crash-2026-12-18-02-00-15.log (Crash Logger, 1.7.104): our own fix still comes first and alone
        const string door = "CRASH TIME: 2026-12-18 02:00:15\nSkyrim SSE v1.7.104\nCrashLoggerSSE v1-29-3-0\n\nPROBABLE CALL STACK:\n\t[ 3] 0x7FF6B3684D9F TeleportDoorSearch::ExpandNode_4E4D59";
        Assert.Equal("door-path-null-cell", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+01B4D9F", () => door)), "2026-12-18: Door Path Null Cell Fix");
        // crash-2026-12-17-18-03-20.log: a GPU driver crash no fix mod is made for
        Assert.Equal("", Ids(KnownFixes.ForCrash(fixes, "nvwgf2umx.dll+03F7C3A", () => "Skyrim SSE v1.7.104")), "a driver crash names no fix");
    }

    [Test]
    public static void One_address_three_fixes_the_stack_tells_which()
    {
        var fixes = KnownFixes.Load();
        const string at = "SkyrimSE.exe+0CC90CF", head = "Skyrim SSE v1.6.1170\n";
        Assert.Equal("cfc-is-in-combat", Ids(KnownFixes.ForCrash(fixes, at, () => head + "TESObjectREFR::GetDisplayFullName")), "console IsInCombat");
        Assert.Equal("cfc-unequip-walk", Ids(KnownFixes.ForCrash(fixes, at, () => head + "BSReadWriteLock::LockForRead\nExtraDataList::IsWorn")), "worn items");
        Assert.Equal("cfc-free-camera", Ids(KnownFixes.ForCrash(fixes, at, () => head + "(CombatGroup*)")), "free camera");
        Assert.Equal("", Ids(KnownFixes.ForCrash(fixes, at, () => head + "something else")), "none without its frame");
    }

    [Test]
    public static void Every_frame_of_stack_all_must_be_there()
    {
        var fixes = KnownFixes.Load();
        const string both = "Skyrim SSE v1.7.104\nUnhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x1 SkyrimSE.exe+0123456\n(BGSWaterCollisionManager::bhkWaterfall*)";
        Assert.Equal("bgs-water-collision-crashfix", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+0123456", () => both)), "the water object on an access violation");
        Assert.Equal("", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+0123456", () => "Skyrim SSE v1.7.104\n(BGSWaterCollisionManager::bhkWaterfall*)")), "not without the access violation");
        Assert.Equal("water-collision-crash-fix-ng", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+051E253", () => "SkyrimSE v1.6.1170\n")), "the NG fix by its page's two AE addresses");
        Assert.Equal("", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+051E253", () => "Skyrim SSE v1.7.104\n")), "not on another build: the page gives AE 1.6.1170's");
    }

    [Test]
    public static void Stack_all_searches_the_whole_log()
    {
        var fixes = KnownFixes.Load();
        const string at = "SkyrimSE.exe+10EA1D2", head = "Skyrim SSE v1.6.1170\n";
        // SmoothCam need not be on the stack: SmoothCam.dll in the plugin list (it is installed) is enough
        Assert.Equal("cfc-smoothcam-load", Ids(KnownFixes.ForCrash(fixes, at, () => head + "SKSE PLUGINS:\n\tSmoothCam.dll v1.6\n")), "SmoothCam installed");
        Assert.Equal("", Ids(KnownFixes.ForCrash(fixes, at, () => head + "SKSE PLUGINS:\n\tpo3_Tweaks.dll\n")), "not without SmoothCam");
        // Chicken Soup's settings that carry addresses in chickensoup.ini (1.0.5)
        Assert.Equal("cs-script-save-count", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+14B6FCC", () => "Skyrim SSE v1.7.104\n")), "bScriptSaveCount on 1.7.104");
        Assert.Equal("cs-missing-base", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+02EDB5A", () => "Skyrim SSE v1.6.640\n")), "bMissingBaseObject on 1.6.640");
        Assert.Equal("cfc-unequip-walk", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+015F0D8", () => head + "ExtraDataList::IsWorn")), "UnequipWalk's fourth site");
    }

    [Test]
    public static void A_missing_address_library_names_it()
    {
        var fixes = KnownFixes.Load();
        var rows = new[]
        {
            new SkseDllRow("Mod A", "SKSE/Plugins/a.dll", true, "version-data", "A", "1.0", "2026-01-01", "Address Library v5", "ok", "loads on any runtime with its Address Library file", null),
            new SkseDllRow("Mod B", "SKSE/Plugins/b.dll", false, "version-data", "B", "1.0", "2026-01-01", "Address Library", "ok", "", null),
        };
        var missing = KnownFixes.DllLines(rows, "1.7.104.0", _ => false);
        Assert.True(missing.Contains("Address Library: no versionlib-1-7-104-0.bin"), "the database line: " + string.Join(" | ", missing));
        Assert.Equal(1, missing.Count(l => l.StartsWith("a.dll: ok Address Library v5", StringComparison.Ordinal)), "winning DLLs only");
        Assert.Equal("address-library", Ids(KnownFixes.ForDlls(fixes, missing)), "Address Library named");
        Assert.Contains("mods/32444", KnownFixes.ForDlls(fixes, missing).Single().Line, "linked");
        Assert.Equal("", Ids(KnownFixes.ForDlls(fixes, KnownFixes.DllLines(rows, "1.7.104.0", f => f == "skse/plugins/versionlib-1-7-104-0.bin"))), "present: nothing");
        Assert.True(KnownFixes.DllLines(rows, "1.5.97.0", _ => false).Contains("Address Library: no version-1-5-97-0.bin"), "SE's file name");
    }

    [Test]
    public static void Papyrus_and_log_patterns_come_from_the_data()
    {
        var dir = Directory.CreateTempSubdirectory("concord-kf-").FullName;
        try
        {
            var file = Path.Combine(dir, "knownfixes.json");
            File.WriteAllText(file, """
                { "fixes": [ { "id": "t", "name": "Test Fix", "author": "Someone", "url": "https://example.invalid/1", "fixes": "a test",
                  "match": { "papyrus": ["^WIDeadBodyCleanupScript: .*None"], "crash": [{ "at": "^SkyrimSE\\.exe\\+0*ABC$", "runtime": "1.6.640" }] } } ] }
                """);
            KnownFixes.FileOverride = file;
            var fixes = KnownFixes.Load();
            Assert.Equal("t", Ids(KnownFixes.ForPapyrus(fixes, ["Other: x", "WIDeadBodyCleanupScript: Cannot call Foo() on a None object"])), "papyrus group");
            Assert.Equal("", Ids(KnownFixes.ForPapyrus(fixes, ["Other: None"])), "another script");
            Assert.Equal("t", Ids(KnownFixes.ForCrash(fixes, "SkyrimSE.exe+0ABC", () => "SkyrimSE v1.6.640")), "an {at, runtime} entry");
            Assert.Equal("KNOWN FIX: Test Fix by Someone (https://example.invalid/1) - a test", fixes.Single().Line, "the line format");
        }
        finally { KnownFixes.FileOverride = null; Directory.Delete(dir, true); }
    }

    [Test]
    public static void Loot_fix_suggestions_pass_through()
    {
        var r = new LootReport();
        r.Plugins.Add(new LootPlugin
        {
            Plugin = "A.esp", Active = true,
            Findings = [new LootFinding("warn", "Use the [A - B Patch](https://www.nexusmods.com/skyrimspecialedition/mods/1) with B."), new LootFinding("dirty", "3 ITM")],
        });
        r.Plugins.Add(new LootPlugin { Plugin = "Off.esp", Active = false, Findings = [new LootFinding("error", "[X](https://x.invalid/)")] });
        var lines = KnownFixes.FromLoot(r);
        Assert.Equal(1, lines.Count, "active plugins' linked messages only");
        Assert.Equal("KNOWN FIX: A - B Patch by LOOT's masterlist (https://www.nexusmods.com/skyrimspecialedition/mods/1) - A.esp: Use the A - B Patch with B.", lines[0], "the line format");
    }

    [Test]
    public static void Every_shipped_fix_is_sourced_and_checkable()
    {
        var builds = new HashSet<string> { "1.5.97", "1.6.640", "1.6.1170", "1.6.1179", "1.7.104", "vr" };
        foreach (var f in KnownFixes.Load())
        {
            Assert.True(f.Url.StartsWith("https://www.nexusmods.com/skyrimspecialedition/mods/", StringComparison.Ordinal), $"{f.Id}: a Nexus page");
            Assert.True(f.Author.Length > 1 && f.Source.Length > 10 && f.Fixes.Length > 10, $"{f.Id}: author, source, what");
            Assert.True(f.Crash.Count + f.Log.Count + f.Dll.Count + f.Papyrus.Count > 0 || f.Id == "facemorphlock", $"{f.Id}: something to match");
            Assert.True(f.Crash.All(c => c.Runtime == null || builds.Contains(c.Runtime)), $"{f.Id}: a known game build");
        }
    }
}
