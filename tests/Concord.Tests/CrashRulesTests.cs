using System.Text.RegularExpressions;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>The crash signatures added in 0.2.2 and 0.2.4: every one is read from a made-up log in Crash Logger's format (the parser
/// finds the location, then the rules are asked), and a near miss of each must name nothing.</summary>
public static class CrashRulesTests
{
    private const string Violation = "EXCEPTION_ACCESS_VIOLATION";

    /// <summary>A Crash Logger log. <paramref name="at"/> is what follows the address on the exception line; null = an address in
    /// no module.</summary>
    private static string Log(string game, string? at, string body = "", string exception = Violation)
    {
        var vr = game == "vr";
        return "CRASH TIME: 2026-12-23 12:00:00\n" + (vr ? "Skyrim VR v1.4.15" : "Skyrim SSE v" + game) + "\nCrashLoggerSSE v1-29-3-0\n\n" +
               $"Unhandled exception \"{exception}\" at 0x7FF6B3684D9F{(at == null ? "" : " " + at)}\n\n" +
               "SYSTEM SPECS:\n\tOS: Microsoft Windows 11 Pro\n\n" +
               $"PROBABLE CALL STACK:\n{body}\n\n" +
               "SKSE PLUGINS:\n\tCrashLogger.dll\n";
    }

    private static string Ids(string dir, string log)
    {
        var f = Path.Combine(dir, "crash-2026-12-23-12-00-00.log");
        File.WriteAllText(f, log);
        var hit = KnownFixes.ForCrash(KnownFixes.Load(), CrashLogs.Parse(f).Location, () => log);
        return string.Join(",", hit.Select(x => x.Id).Order(StringComparer.Ordinal));
    }

    private static void InTemp(Action<string> test)
    {
        var dir = Directory.CreateTempSubdirectory("concord-crashrules-").FullName;
        try { test(dir); }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Each_new_signature_matches_its_log_and_not_a_near_miss() => InTemp(dir =>
    {
        const string ostim = "\t[ 1] 0x1 SkyrimSE.exe+0AF1111\n\tRBX: (hkbBehaviorGraph::GlobalTransitionData*)\n\tName: \"RootBehaviorGraph\"";
        const string preview = "\tRDI: (InventoryMenu*)\n\tRSI: (Inventory3DManager*)";
        const string pathing = "\t[ 0] 0x1 ntdll.dll+0012345\tmovdqa [rsp+0x20], xmm0\n\t[ 1] 0x1 CombatPathingRevolution.dll+00D115B\n\t[ 2] 0x1 CombatPathingRevolution.dll+0023852";
        const string gore = "maximum-carnage.dll+0012345\tmov rax, [rcx+0x1A]";
        var cases = new (string Ids, string Log, string Why)[]
        {
            ("racemenu-cosave-load-crash-fix", Log("1.6.1170", "skee64.dll+0075292\tand rax, [r9+0x08]"), "RaceMenu: the instruction its page shows"),
            ("", Log("1.6.1170", "skee64.dll+0075292\tmov rax, [r9+0x08]"), "RaceMenu: another version has other code there"),
            ("", Log("1.6.1170", "skee64.dll+0075293\tand rax, [r9+0x08]"), "RaceMenu: another address"),

            ("cs-mesh-without-data,nitrishape-data-crash-fix", Log("1.7.104", "SkyrimSE.exe+0EDBD16\tmov rax, [rcx]"), "mesh data: the address two fixes are made for"),
            ("nitrishape-data-crash-fix", Log("1.7.104", "SkyrimSE.exe+101B1A8\tmov rax, [rcx]"), "mesh data: the second address"),
            ("", Log("1.6.1170", "SkyrimSE.exe+101B1A8\tmov rax, [rcx]"), "mesh data: another game build"),

            ("ostim-node-diet", Log("1.7.104", "SkyrimSE.exe+0AF724B\tmov rax, [rcx]", ostim), "OStim: both names in the log"),
            ("", Log("1.7.104", "SkyrimSE.exe+0AF724B\tmov rax, [rcx]", ostim.Replace("RootBehaviorGraph", "Other")), "OStim: one name missing"),

            ("shape-buffer-release-null-fix", Log("1.6.1170", "SkyrimSE.exe+0E4774A\tmov rax, [rcx]", "\tRCX 0x0                (size_t) [0]"), "shape buffer: RCX is 0"),
            ("", Log("1.6.1170", "SkyrimSE.exe+0E4774A\tmov rax, [rcx]", "\tRCX 0x0A1B             (size_t) [2587]\n\tRDX 0x0                (size_t) [0]"), "shape buffer: RCX is something"),

            ("change-equip-crash-fix", Log("1.6.1170", "SkyrimSE.exe+0155024\tmov rax, [rcx]", preview), "item preview"),
            ("", Log("1.7.104", "SkyrimSE.exe+0155024\tmov rax, [rcx]", preview), "item preview: not on 1.7.104, as its page says"),
            ("", Log("1.6.1170", "SkyrimSE.exe+0155024\tmov rax, [rcx]", "\tRDI: (InventoryMenu*)"), "item preview: no preview in the log"),

            ("jcontainers-save-wipe-fix", Log("1.7.104", "JContainers64.dll+01911D8\tmov rax, [r9]"), "JContainers"),
            ("", Log("1.7.104", "JContainers64.dll+11911D8\tmov rax, [r9]"), "JContainers: another address"),

            ("biped-root-uaf-fix,cfc-freed-skeleton", Log("1.5.97", "SkyrimSE.exe+0D419DD\tmov rax, [rcx]", "\t[ 1] 0x1 SkyrimSE.exe+01C6A1F -> 15496+0xFF\n\tRBX: (BipedAnim*)"), "freed skeleton: both fixes are made for it"),
            ("", Log("1.5.97", "SkyrimSE.exe+0D419DD\tmov rax, [rcx]", "\t[ 1] 0x1 SkyrimSE.exe+01C6A1F -> 115496+0xFF"), "freed skeleton: another caller"),

            ("keyboard-buffer-crash-fix", Log("1.6.1170", "SkyrimSE.exe+0CDE0A2\tmovzx eax, [rcx]", "\tRDI: (BSWin32KeyboardDevice*)"), "keyboard"),
            ("", Log("1.6.1170", "SkyrimSE.exe+0CDE0A2\tmovzx eax, [rcx]", "\tRDI: (BSWin32MouseDevice*)"), "keyboard: the mouse"),

            ("combat-pathing-revolution-ng", Log("1.5.97", "ntdll.dll+0012345\tmovdqa [rsp+0x20], xmm0", pathing), "Combat Pathing Revolution"),
            ("", Log("1.5.97", "ntdll.dll+0012345\tmovdqa [rsp+0x20], xmm0", pathing.Replace("00D115B", "00D115C")), "Combat Pathing Revolution: another frame"),
            ("", Log("1.5.97", "ntdll.dll+0012345\tmovdqa [rsp+0x20], xmm0", "\tCombatPathingRevolution.dll"), "Combat Pathing Revolution: only installed"),

            ("maximum-carnage-null-guard", Log("1.7.104", gore, "Exception Information: Tried to read memory at 0x00000000001A"), "Maximum Carnage: nothing there"),
            ("", Log("1.7.104", gore, "Exception Information: Tried to read memory at 0x01C2A3B4001A"), "Maximum Carnage: a real address"),

            ("cfc-startup-hook", Log("1.7.104", null, "\t[0] 0x7FF6B3684D9F\n\t[1] 0x7FF6A0CF9670 SkyrimSE.exe+0CF9670\tmov rax, [rcx]", "EXCEPTION_BREAKPOINT"), "a hook that is not finished"),
            ("", Log("1.7.104", null, "\t[0] 0x7FF6B3684D9F\n\t[1] 0x7FF6A0CF9670 SkyrimSE.exe+0CF9670\tmov rax, [rcx]"), "a hook: another exception"),
            ("", Log("1.7.104", "SkyrimSE.exe+0CF9670\tint3", "", "EXCEPTION_BREAKPOINT"), "a hook: a breakpoint inside the game itself"),
        };
        foreach (var (ids, log, why) in cases) Assert.Equal(ids, Ids(dir, log), why);
    });

    [Test]
    public static void The_0_2_4_signatures_match_their_log_and_not_a_near_miss() => InTemp(dir =>
    {
        const string light = "\tRBX: (ShadowSceneNode*)", zero = "EXCEPTION_INT_DIVIDE_BY_ZERO";
        const string nobody = "Exception Information: Tried to read memory at 0x000000000038", leftovers = "Exception Information: Tried to read memory at 0x01C2A3B40018\n";
        const string journal = "\t[ 4] 0x1 QuestJournalOverhaul.dll+001D745";
        const string keyboard = "\tRDI: (BSWin32KeyboardDevice*)";
        static string Empty(string at) => $"Exception Information: Tried to read memory at 0x{at.PadLeft(12, '0')}\n";
        static string At(string at) => $"SkyrimSE.exe+{at}\tmov rax, [rcx]";
        static string Frame(string at, string id) => $"\t[ 0] 0x1 SkyrimSE.exe+{at} -> {id}\n";
        var cases = new (string Ids, string Log, string Why)[]
        {
            ("ef-quit-leak-report", Log("1.7.104", At("1193E50")), "closing the game, 1.7.104"),
            ("ef-quit-leak-report", Log("1.5.97", At("0FFFF00")), "closing the game, 1.5.97"),
            ("ef-quit-leak-report", Log("1.6.1170", At("10EA559")), "closing the game: the call itself"),
            ("ef-quit-leak-report", Log("1.6.353", At("1000050"), Frame("1000050", "87837+0x50")), "closing the game: a build known by its id only"),
            ("", Log("1.6.1170", At("1193E50")), "closing the game: another build's address"),
            ("", Log("1.7.104", At("1193E51")), "closing the game: another address"),
            ("", Log("1.7.104", At("1193E71"), Frame("1193E71", "87837+0x71")), "closing the game: another place in the function, which Engine Fixes leaves as it is"),

            ("ef-no-ai-process", Log("1.6.1170", At("06D88F0"), Empty("F0") + "\t[ 1] 0x1 SkyrimSE.exe+06C9E21"), "no AI: the first caller"),
            ("ef-no-ai-process", Log("1.7.104", At("06EB4B0"), Empty("F8") + "\t[ 1] 0x1 SkyrimSE.exe+086B62B -> 47338+0x5B"), "no AI: the other function and caller"),
            ("", Log("1.6.1170", At("06D88F0"), Empty("F0") + "\t[ 1] 0x1 SkyrimSE.exe+06C9E22"), "no AI: another caller"),
            ("", Log("1.6.1170", At("06D88F0"), leftovers + "\t[ 1] 0x1 SkyrimSE.exe+06C9E21"), "no AI: something else is there"),
            ("ef-no-ai-process", Log("1.6.353", At("0500000"), Empty("F0") + Frame("0500000", "39195+0x0") + "\t[ 1] 0x1 SkyrimSE.exe+0500100 -> 38899+0x71"), "no AI: a build known by its ids only"),

            ("ef-face-morph-no-head", Log("1.6.1179", At("043031C"), Empty("24")), "face without a head"),
            ("", Log("1.6.1179", At("043031C"), leftovers), "face without a head: something else is there"),
            ("", Log("1.6.1179", At("04301DC"), Empty("24")), "face without a head: another build's address"),
            ("ef-hit-without-weapon", Log("1.6.640", At("0781144"), Empty("1A")), "hit without a weapon"),
            ("", Log("1.6.640", At("0781144"), leftovers), "hit without a weapon: something else is there"),
            ("", Log("1.6.640", At("0781145"), Empty("1A")), "hit without a weapon: another address"),
            ("ef-armor-node", Log("1.6.1170", At("0217E1F"), Empty("130")), "armor node"),
            ("", Log("1.6.1170", At("0217E1F"), leftovers), "armor node: something else is there"),
            ("", Log("1.6.1170", At("0217E10"), Empty("130") + Frame("0217E10", "15712+0x580")), "armor node: another place in the function"),
            ("ef-texture-load", Log("1.5.97", At("0D6DDDA")), "texture"),
            ("", Log("1.6.1170", At("0D6DDDA")), "texture: 1.5.97 only"),

            ("ef-light-list", Log("1.7.104", At("150E416"), Empty("18")), "light list, nothing about ShadowSceneNode in the log"),
            ("ef-light-list,shadow-scene-node-crash-fix", Log("1.7.104", At("150E416"), Empty("18") + Frame("150E416", "106342+0x16") + light), "light list: both fixes are made for it"),
            ("shadow-scene-node-crash-fix", Log("1.7.104", At("150E416"), leftovers + Frame("150E416", "106342+0x16") + light), "light list: a light with leftovers in it, which Engine Fixes does not repair"),
            ("shadow-scene-node-crash-fix", Log("1.6.1170", At("14A2600"), Frame("14A2600", "106342+0xD0") + light), "a deleted light"),
            ("", Log("1.6.1170", At("14A2600"), Frame("14A2600", "106342+0xD0")), "a deleted light: no ShadowSceneNode in the log"),
            ("", Log("1.6.1170", At("14A2600"), Frame("14A2600", "106343+0xD0") + light), "a deleted light: another function"),
            ("", Log("1.5.97", At("14A2600"), Frame("14A2600", "106342+0xD0") + light), "a deleted light: an AE id in a 1.5.97 log"),

            ("thunder-crash-fix", Log("1.6.1170", At("040D171"), "", zero), "thunder"),
            ("thunder-crash-fix", Log("1.5.97", At("03B3900"), Frame("03B3900", "25688+0x260"), zero), "thunder, 1.5.97"),
            ("", Log("1.6.1170", At("040D171")), "thunder: another exception"),

            ("block-condition-crash-fix", Log("1.7.104", At("06AEF73"), nobody), "nobody blocks"),
            ("", Log("1.7.104", At("06AEF73"), nobody.Replace("000000000038", "01C2A3B40038")), "somebody is there"),

            ("precision-trail-crash-fix", Log("1.6.1170", "Precision.dll+00FDDC7\tmov rax, [rcx]"), "Precision"),
            ("", Log("1.6.1170", "Precision.dll+00FDDC8\tmov rax, [rcx]"), "Precision: another address"),

            ("quest-journal-overhaul-crash-fix", Log("1.5.97", At("0EC825B"), journal), "quest log"),
            ("", Log("1.5.97", At("0EC825B"), "\tQuestJournalOverhaul.dll"), "quest log: the mod is only installed"),
            ("", Log("1.6.1170", At("0EC825B"), journal), "quest log: another build"),

            ("keyboard-buffer-crash-fix", Log("1.7.104", At("0E128B2"), keyboard), "keyboard, 1.7.104"),
            ("keyboard-buffer-crash-fix", Log("1.6.1179", At("0CDFB52"), keyboard), "keyboard, 1.6.1179"),
            ("", Log("1.7.104", At("0CDE0A2"), keyboard), "keyboard: 1.6.1170's address in a 1.7.104 log"),
            ("", Log("1.6.640", At("0C52EC2"), Frame("0C52EC2", "68782+0xF2") + keyboard), "keyboard: the fix does not support 1.6.640"),
            ("", Log("1.7.104", At("0E128B2")), "keyboard: no keyboard in the log"),
        };
        foreach (var (ids, log, why) in cases) Assert.Equal(ids, Ids(dir, log), why);
    });

    /// <summary>What a log of each Crash Fix Compendium crash has to say besides its address.</summary>
    private static readonly Dictionary<string, string> Compendium = new()
    {
        ["cfc-audio-format"] = "BSXAudio2", ["cfc-collision-material"] = "", ["cfc-decal-vertex"] = "BSTempEffectSimpleDecal",
        ["cfc-disabled-attacker"] = "PendingHit", ["cfc-foot-ik"] = "hkbFootIkDriver", ["cfc-free-camera"] = "CombatGroup",
        ["cfc-freed-skeleton"] = "LookupBoneNodeByName", ["cfc-is-hostile"] = "IsHostileToActor", ["cfc-is-in-combat"] = "GetDisplayFullName",
        ["cfc-nif-string"] = "NiObjectNET", ["cfc-pack-freed-object"] = "PackHandle", ["cfc-path-follower-race"] = "MovementAgentPathFollowerVirtual",
        ["cfc-path-idle"] = "MovementMessagePlayIdle", ["cfc-racemenu-overlay"] = "SKSETaskInstallOverlay", ["cfc-racemenu-texture-set"] = "BGSTextureSet",
        ["cfc-ragdoll-world-lock"] = "hkbRagdollDriver", ["cfc-sandbox-location"] = "", ["cfc-shout-empty-word"] = "MagicMenu",
        ["cfc-skinned-decal"] = "BGSDecal", ["cfc-skse-stack-lookup"] = "", ["cfc-smoothcam-load"] = "SmoothCam.dll",
        ["cfc-stale-item-rows"] = "Inventory3DManager", ["cfc-trap-body"] = "TrapEntry", ["cfc-trespass-pursue"] = "BGSProcedurePursue",
        ["cfc-unequip-walk"] = "VisitWornItems",
    };

    [Test]
    public static void Compendium_addresses_match_on_their_own_game_build_only() => InTemp(dir =>
    {
        var fixes = KnownFixes.Load().Where(f => f.Id.StartsWith("cfc-", StringComparison.Ordinal)).ToList();
        // these two need the exception line or a second address too: tested by name
        var byName = new[] { "cfc-startup-hook", "cfc-detection-listener" };
        Assert.Equal("", string.Join(",", fixes.Select(f => f.Id).Except(byName).Except(Compendium.Keys)), "every Compendium entry has its log here");
        var tried = 0;
        foreach (var f in fixes.Where(f => Compendium.ContainsKey(f.Id)))
            foreach (var c in f.Crash)
            {
                var m = Regex.Match(c.At.ToString(), @"^\^(?<dll>[\w\\.\-]+)\\\+0\*(?<hex>[0-9A-F]+)\$$");
                if (!m.Success) continue;
                string At(string hex) => m.Groups["dll"].Value.Replace("\\", "") + "+" + hex.PadLeft(7, '0') + "\tmov rax, [rcx]";
                var hex = m.Groups["hex"].Value;
                var game = c.Runtime ?? "1.6.1170";
                var body = "\t[ 1] 0x1 " + Compendium[f.Id];
                Assert.True(Ids(dir, Log(game, At(hex), body)).Split(',').Contains(f.Id), $"{f.Id}: {hex} on {game}");
                Assert.False(Ids(dir, Log(game, At("9" + hex.PadLeft(7, '0')), body)).Split(',').Contains(f.Id), $"{f.Id}: another address on {game}");
                if (c.Runtime != null && !f.Crash.Any(o => o != c && o.At.ToString() == c.At.ToString()))
                    Assert.False(Ids(dir, Log(game == "1.5.97" ? "1.6.640" : "1.5.97", At(hex), body)).Split(',').Contains(f.Id), $"{f.Id}: {hex} is an address of {game} only");
                if (f.Stack.Count + f.StackAll.Count > 0)
                    Assert.False(Ids(dir, Log(game, At(hex), "\t[ 1] 0x1 Something")).Split(',').Contains(f.Id), $"{f.Id}: {hex} without its frame");
                tried++;
            }
        Assert.True(tried > 200, $"addresses tried: {tried}");
    });

    [Test]
    public static void Compendium_detection_listener_needs_its_exact_caller() => InTemp(dir =>
    {
        const string at = "VCRUNTIME140.dll+0001234\tmov rax, [rcx]";
        Assert.Equal("cfc-detection-listener", Ids(dir, Log("1.7.104", at, "\t[ 1] 0x1 SkyrimSE.exe+07C44A8\n\tRBX: (ActorKnowledge*)")), "the copy it makes");
        Assert.Equal("", Ids(dir, Log("1.7.104", at, "\t[ 1] 0x1 SkyrimSE.exe+07C44A9\n\tRBX: (ActorKnowledge*)")), "another caller");
        Assert.Equal("", Ids(dir, Log("1.7.104", at, "\t[ 1] 0x1 SkyrimSE.exe+07C44A8")), "no ActorKnowledge");
    });
}
