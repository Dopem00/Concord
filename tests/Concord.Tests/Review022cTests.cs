using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Verify;
using Concord.Core.Work;
using LiveFile = Concord.Core.Update.LiveFile;

namespace Concord.Tests;

/// <summary>Review of 0.2.2, 24 Dec, part C: where Concord said something wrong with a sure voice. Made-up pages, lists and
/// logs.</summary>
public static class Review022cTests
{
    private static readonly long Day0 = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
    private static LiveFile F(long id, string name, string version, string category, int day) => new(id, name, version, category, Day0 + day * 86400L);

    private static PlanRow Row(string folder, string version, string fileId, params LiveFile[] files) =>
        UpdatePlan.Analyze(new InstalledMod(folder, "42", version, [fileId], null, 0),
            new LivePage { ModId = "42", Name = folder, Version = version, Status = "published", Files = [.. files] });

    // ---- update matching ----

    /// <summary>One file per game version: the AE build is a DLL that does not load on 1.5.97, no update of the SE one.</summary>
    [Test]
    public static void The_file_for_another_game_version_is_no_update()
    {
        foreach (var (se, ae) in new[] { ("My Plugin SE (1.5.97)", "My Plugin AE (1.6.1170)"), ("My Plugin - SE", "My Plugin - AE"),
                     ("My Plugin 1.5.97", "My Plugin 1.6.x"), ("MyPlugin_AE", "MyPlugin_VR") })
        {
            var r = Row("My Plugin", "1.0", "1", F(1, se, "1.0", "MAIN", 0), F(2, ae, "1.1", "MAIN", 9));
            Assert.Equal("CURRENT", r.Verdict, $"'{se}' with a newer '{ae}'");
            Assert.Null(r.Successor, $"'{ae}' named as the update of '{se}'");

            var old = Row("My Plugin", "1.0", "1", F(1, se, "1.0", "OLD_VERSION", 0), F(2, se, "1.1", "MAIN", 9), F(3, ae, "1.1", "MAIN", 10));
            Assert.Equal(2L, old.Successor?.FileId ?? 0, $"a retired '{se}' goes on in its own line, not in '{ae}'");
            Assert.Null(Row("My Plugin", "1.0", "1", F(1, se, "1.0", "OLD_VERSION", 0), F(3, ae, "1.1", "MAIN", 10)).Successor,
                $"only '{ae}' is left: no update for '{se}'");
        }
    }

    /// <summary>A name that states no game version, or both, still goes on as before.</summary>
    [Test]
    public static void A_file_for_all_game_versions_still_follows()
    {
        foreach (var (from, to) in new[] { ("My Plugin SE", "My Plugin"), ("My Plugin", "My Plugin AE"), ("My Plugin SE", "My Plugin SE-AE"),
                     ("My Plugin SE", "My Plugin NG"), ("My Plugin 1.6.640", "My Plugin 1.6.1170") })
            Assert.Equal(2L, Row("My Plugin", "1.0", "1", F(1, from, "1.0", "MAIN", 0), F(2, to, "1.1", "MAIN", 9)).Successor?.FileId ?? 0, $"'{from}' -> '{to}'");
    }

    /// <summary>Names without a Latin letter had no words left, so any two of them were the same file.</summary>
    [Test]
    public static void Two_names_in_another_script_are_two_files()
    {
        foreach (var (a, b) in new[] { ("Русская озвучка", "Текстуры"), ("日本語化", "追加テクスチャ"), ("Türkçe Ses", "Türkçe Yazı") })
        {
            Assert.False(UpdatePlan.SameName(a, b), $"'{a}' and '{b}'");
            Assert.True(UpdatePlan.SameName(a + " 1.0", a + " v2.1"), $"'{a}' in two versions");
            Assert.Equal("CURRENT", Row("Mod", "1.0", "1", F(1, a, "1.0", "MAIN", 0), F(2, b, "1.1", "MAIN", 9)).Verdict, $"'{b}' beside '{a}'");
        }
    }

    // ---- the file of a page (Fix it) ----

    private static FileAdvice Pick(string game, params PageFile[] files) => FixItFiles.Choose(
        new FixItem("dll", "Install the file of \"Snow\" made for your game version.", "https://www.nexusmods.com/skyrimspecialedition/mods/9100", "why"),
        new FilePage { ModId = "9100", Asked = "2026-12-22T10:00:00", Files = [.. files] }, game, null);

    private static PageFile P(long id, string name, string about) => new(id, name, "1.0", "MAIN", 1_780_000_000, 2048, about);

    /// <summary>One "not" in a sentence turned all its versions round: the right file was listed as "not for 1.6.1170".</summary>
    [Test]
    public static void For_one_version_and_not_for_another_says_two_things()
    {
        foreach (var text in new[] { "For 1.6.1170, not for 1.5.97", "For 1.6.1170 (not 1.5.97)", "For 1.6.1170 but not for 1.5.97", "Works on 1.6.1170 and not on 1.5.97",
                     "Not for 1.5.97, only for 1.6.1170", "Doesn't work on 1.5.97, but only on 1.6.1170" })
        {
            var a = Pick("1.6.1170.0", P(1, "Snow", text));
            Assert.Equal(("sure", 1L), (a.State, a.File?.FileId ?? 0), $"{text}: {a.Say}");
            Assert.Equal("none", Pick("1.5.97.0", P(1, "Snow", text)).State, text);
        }
        foreach (var text in new[] { "Not for 1.5.97, 1.6.640 or 1.6.1170", "1.5.97 and 1.6.1170 are not supported" })
            Assert.Equal("none", Pick("1.6.1170.0", P(1, "Snow", text)).State, text);
    }

    /// <summary>"On 1.5.97 take the other file" in the text of the AE file made it the sure file for 1.5.97.</summary>
    [Test]
    public static void A_file_named_for_another_version_is_never_the_sure_one()
    {
        var ae = P(2, "Snow 1.6.1170", "If you play on 1.5.97 take the other file");
        var a = Pick("1.5.97.0", ae);
        Assert.False(a.State == "sure", a.Say);
        Assert.Equal(("sure", 1L), (Pick("1.5.97.0", P(1, "Snow 1.5.97", ""), ae).State, Pick("1.5.97.0", P(1, "Snow 1.5.97", ""), ae).File!.FileId), "its own file is there");
    }

    // ---- crashes ----

    private static string Log(string game, string at, string body = "", string time = "2026-12-23 12:00:00") =>
        $"CRASH TIME: {time}\n{game}\nCrashLoggerSSE v1-29-3-0\n\nUnhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF6B3684D9F {at}\n\n" +
        $"PROBABLE CALL STACK:\n{body}\n\nSKSE PLUGINS:\n\tCrashLogger.dll\n";

    private static CrashLog Parsed(Sandbox sb, string text)
    {
        sb.Write("one/crash-2026-12-23-12-00-00.log", text);
        return CrashLogs.Parse(Path.Combine(sb.Root, "one", "crash-2026-12-23-12-00-00.log"));
    }

    /// <summary>The fix is in the list by its folder's name only: when it came is not known, so nothing is said of it.</summary>
    [Test]
    public static void A_plan_does_not_call_a_crash_older_than_a_fix_without_knowing()
    {
        var fixes = KnownFixes.Load();
        var fix = fixes.First(x => x.Id == "shape-buffer-release-null-fix");
        using var sb = new Sandbox(new Dictionary<string, string> { [$"mods/{fix.Name}/readme.txt"] = "x" });
        var data = VirtualData.Build(Workspace.Open(sb.Ws).OpenProfile(new Instance(sb.Root)));
        var text = Log("Skyrim SSE v1.6.1170", "SkyrimSE.exe+0E4774A\tmov rax, [rcx]", "\tRCX 0x0                (size_t) [0]");
        var log = Parsed(sb, text);
        var plan = CrashLoop.Plan(log, CrashLoop.SignatureOf(log), fixes, data, () => text);
        Assert.Equal("check-installed-fix", plan.Kind, "the list has it by its folder's name");
        Assert.False(plan.Steps.Any(s => s.Contains("older than the fix") || s.Contains("AFTER")), "no order claimed: " + string.Join(" | ", plan.Steps));
    }

    /// <summary>Skyrim VR's own exe and SKSE were "a DLL no mod of this list has", and a plan sent the player after a mod.</summary>
    [Test]
    public static void Skyrim_VR_and_its_SKSE_are_no_mod()
    {
        using var sb = new Sandbox();
        var exe = Parsed(sb, Log("SkyrimVR v1.4.15", "SkyrimVR.exe+0123456\tmov rax, [rcx]", "\t[ 0] 0x1 SkyrimVR.exe+0123456\n\t[ 1] 0x1 sksevr_1_4_15.dll+0001234"));
        Assert.Equal("the game", CrashLogs.Triage(sb.Root, [exe], null).Groups.Single().Where, "the VR game");
        var skse = Parsed(sb, Log("SkyrimVR v1.4.15", "sksevr_1_4_15.dll+0001234\tmov rax, [rcx]"));
        Assert.Equal("SKSE", CrashLogs.Triage(sb.Root, [skse], null).Groups.Single().Where, "SKSE VR");
        var steps = string.Join(" | ", CrashLoop.Plan(skse, CrashLoop.SignatureOf(skse), [], null, () => "").Steps);
        Assert.False(steps.Contains("the mod that ships it"), "SKSE VR is no mod to update: " + steps);
    }

    /// <summary>A crash place seen under two causes: the fix of the oldest log was named for today's crash.</summary>
    [Test]
    public static void A_known_fix_is_read_from_the_newest_log()
    {
        using var sb = new Sandbox();
        const string at = "SkyrimSE.exe+0CC90CF\tmov rax, [rcx]";
        sb.Write("My Games/SKSE/crash-2026-12-01-12-00-00.log", Log("Skyrim SSE v1.6.1170", at, "\tRBX: (CombatGroup*)", "2026-12-01 12:00:00"));
        sb.Write("My Games/SKSE/crash-2026-12-20-12-00-00.log", Log("Skyrim SSE v1.6.1170", at, "\t[ 1] 0x1 SkyrimSE.exe+0231AE5 VisitWornItems", "2026-12-20 12:00:00"));
        var (code, text) = sb.Run("crashes", "--dir", Path.Combine(sb.MyGames, "SKSE"));
        Assert.Equal(0, code, text);
        var g = Json.Read<CrashReport>(sb.State("crashes.json"))!.Groups.Single();
        Assert.Equal("cfc-unequip-walk", string.Join(",", g.KnownFixes.Select(f => f.Id)), "the newest log's cause");
    }

    /// <summary>The crash place IS LockForRead: its name in the log tells nothing about worn items.</summary>
    [Test]
    public static void The_lock_routine_alone_is_no_worn_items_crash()
    {
        var hit = KnownFixes.ForCrash(KnownFixes.Load(), "SkyrimSE.exe+0CC90CF", () => Log("Skyrim SSE v1.6.1170", "SkyrimSE.exe+0CC90CF\tmov rax, [rcx]",
            "\t[ 0] 0x1 SkyrimSE.exe+0CC90CF -> 68233+0xF\tBSReadWriteLock::LockForRead\n\t[ 1] 0x1 SkyrimSE.exe+0111111\tTESForm::Something"));
        Assert.Equal("", string.Join(",", hit.Select(x => x.Id)), "no frame of the worn items walk");
    }

    /// <summary>A DLL with a space in its name: the log counted as unreadable.</summary>
    [Test]
    public static void A_dll_with_a_space_in_its_name_is_read()
    {
        using var sb = new Sandbox();
        Assert.Equal("My Cool Mod.dll+0012345", Parsed(sb, Log("Skyrim SSE v1.6.1170", "My Cool Mod.dll+0012345\tmov rax, [rcx+0x10]")).Location, "the crash place");
        Assert.Equal("SkyrimSE.exe+0123456", Parsed(sb, Log("Skyrim SSE v1.6.1170", "SkyrimSE.exe+0123456\tcall My Mod.dll+0012345")).Location, "a usual place stays");
    }
}
