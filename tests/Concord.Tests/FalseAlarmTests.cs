using Concord.Core.Decide;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>Alarms that were false on a real list (24 Dec 2026), each with the real fault next to it that must stay.</summary>
public static class FalseAlarmTests
{
    private static PluginSummary Plugin(string name, bool active) => new(name, "Mod " + name, active, false, false, false, 1, []);

    /// <summary>What LOOT's masterlist says about "A Patch.esp", which does not go with Other.esp, other DLLs and any Old*.esp.</summary>
    private static string Clashes(bool ticked, params (string Name, bool Active)[] others)
    {
        using var sb = new Sandbox(others.Append(("A Patch.esp", ticked)).ToDictionary(p => $"mods/Mod {p.Item1}/{p.Item1}", _ => "x"));
        sb.Write("masterlist.yaml", "plugins:\n  - name: 'A Patch.esp'\n    inc:\n      - 'Other.esp'\n      - 'SKSE/Plugins/DllMod.dll'\n      - 'Old.*\\.esp'\n");
        var inst = new Instance(sb.Root);
        var r = Loot.Check(Path.Combine(sb.Root, "masterlist.yaml"), inst, VirtualData.Build(inst.Profile("Test")),
            [Plugin("A Patch.esp", ticked), .. others.Select(o => Plugin(o.Name, o.Active))], Path.Combine(sb.Root, "crc.json"));
        return string.Join("; ", r.Plugins.SelectMany(p => p.Findings).Select(f => f.Text));
    }

    [Test]
    public static void Loot_only_finds_ticked_plugins_incompatible()
    {
        const string dll = "incompatible with SKSE/Plugins/DllMod.dll, which is installed";
        Assert.Equal(dll, Clashes(true, ("Other.esp", false), ("Old Way.esp", false)), "plugins that are not ticked do nothing in the game; the DLL does");
        Assert.Equal("", Clashes(false, ("Other.esp", true)), "nor does this one when it is not ticked itself");
        Assert.Equal($"incompatible with Other.esp, which is installed; {dll}; incompatible with Old.*\\.esp, which is installed",
            Clashes(true, ("Other.esp", true), ("Old Way.esp", true)), "ticked ones clash");
    }

    private static string? In(string loader, string folder)
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Loader/SKSE/Plugins/Loader.dll"] = "MZ\0\0", [$"mods/Steps/SKSE/Plugins/{folder}/Steps.dll"] = "x",
        });
        File.WriteAllBytes(Path.Combine(sb.Root, "mods/Loader/SKSE/Plugins/Loader.dll"), [77, 90, 0, .. System.Text.Encoding.Unicode.GetBytes(loader + "\0")]);
        var data = VirtualData.Build(new Instance(sb.Root).Profile("Test"));
        var cause = new KnownCause(Fix(), "", "", [new CauseMod("Steps", null, "", "SKSE/Plugins/Steps.dll")]);
        Assert.Equal(KnownCauseRef.Of(cause, data).Mods[0].In, KnownFixes.Installed(Fix(), data)?.Mod, "a fix is looked up the same way");
        return KnownCauseRef.Of(cause, data).Mods[0].In;
    }

    private static KnownFix Fix() => new("steps", "Steps DLL", "", false, "", "", "", [], [], []) { InstalledBy = ["Steps.dll"] };

    [Test]
    public static void A_dll_in_the_folder_of_a_loader_is_in_the_list()
    {
        Assert.Equal("Steps", In(@"Data\SKSE\Plugins\Legacy", "Legacy"), "the loader names the folder");
        Assert.Null(In(@"Data\SKSE\Plugins\Legacy", "Backup"), "no loader reads a backup folder");
        Assert.Null(In(@"Data\SKSE\Plugins\LegacyHost.ini", "Legacy"), "only a longer name that starts the same");
    }

    private static byte[] If(ushort function, uint first, uint value = 0x3F800000, byte op = 0, uint alias = 0xFFFFFFFF, byte on = 0) =>
        Sub("CTDA", Cat([op, 0, 0, 0], U32(value), [(byte)function, (byte)(function >> 8), 0, 0], U32(first, 0, on, 0), U32(alias)));

    private static byte[] Line(uint id, uint after, int flags, params byte[][] conditions) =>
        Record("INFO", id, Cat([Sub("ENAM", [(byte)flags, (byte)(flags >> 8), 0, 0]), Sub("PNAM", U32(after)), .. conditions]));

    /// <summary>What answers instead of line 801, which stands behind line 800 in one topic.</summary>
    private static string? Behind(byte[] first, byte[] second, string subtype = "CUST")
    {
        var dir = Directory.CreateTempSubdirectory("concord-lines-").FullName;
        new EspBuilder().Top("DIAL", Record("DIAL", 0x700, Sub("SNAM", System.Text.Encoding.ASCII.GetBytes(subtype))),
            Group(0x700, 7, Cat(first, second))).Save(dir, "Talk.esp");
        return LineOrder.NeverReached(["000801:Talk.esp"], [("Talk.esp", Path.Combine(dir, "Talk.esp"))]).GetValueOrDefault("000801:Talk.esp");
    }

    [Test]
    public static void A_line_behind_one_that_always_answers_first_is_never_reached()
    {
        const ushort isId = 72, stage = 58;
        const string first = "000800:Talk.esp";
        Assert.Equal(first, Behind(Line(0x800, 0, 0), Line(0x801, 0x800, 0, If(isId, 0x900))), "the first line has no condition");
        Assert.Equal(first, Behind(Line(0x800, 0, 0, If(isId, 0x900)), Line(0x801, 0x800, 0, If(isId, 0x900), If(stage, 0x901))), "it holds every time the second does");
        Assert.Equal(first, Behind(Line(0x800, 0, 0, If(isId, 0x900, op: 1), If(isId, 0x902)), Line(0x801, 0x800, 0, If(isId, 0x902))), "one of two is enough");
        // lines that do play
        Assert.Null(Behind(Line(0x800, 0x801, 0), Line(0x801, 0, 0, If(isId, 0x900))), "it stands first");
        Assert.Null(Behind(Line(0x800, 0, 0, If(isId, 0x900), If(stage, 0x901)), Line(0x801, 0x800, 0, If(isId, 0x900))), "the first asks for more");
        Assert.Null(Behind(Line(0x800, 0, 0, If(isId, 0x900)), Line(0x801, 0x800, 0, If(isId, 0x902))), "someone else says it");
        Assert.Null(Behind(Line(0x800, 0, 0, If(isId, 0x900, alias: 3, on: 5)), Line(0x801, 0x800, 0, If(isId, 0x900, alias: 4, on: 5))), "asked of another person of the quest");
        Assert.Equal(first, Behind(Line(0x800, 0, 0, If(isId, 0x900, alias: 3, on: 5)), Line(0x801, 0x800, 0, If(isId, 0x900, alias: 3, on: 5))), "asked of the same person");
        Assert.Null(Behind(Line(0x800, 0, 0, If(stage, 0x901, 0x40A00000)), Line(0x801, 0x800, 0, If(stage, 0x901, 0x41200000))), "another number");
        Assert.Null(Behind(Line(0x800, 0, 0, If(isId, 0x902)), Line(0x801, 0x800, 0, If(isId, 0x900, op: 1), If(isId, 0x902))), "the second also holds without it");
        Assert.Null(Behind(Line(0x800, 0, 0, If(77, 0, 0x42480000)), Line(0x801, 0x800, 0, If(77, 0, 0x42480000))), "every line rolls its own dice");
        byte[] Named(string variable) => Cat(If(630, 0x900), Sub("CIS2", Z(variable)));
        Assert.Null(Behind(Line(0x800, 0, 0, Named("::A_var")), Line(0x801, 0x800, 0, Named("::B_var"))), "two different script variables");
        Assert.Equal(first, Behind(Line(0x800, 0, 0, Named("::A_var")), Line(0x801, 0x800, 0, Named("::a_VAR"))), "the same one");
        foreach (var (flag, what) in new[] { (0x02, "random"), (0x04, "said once"), (0x08, "said when the player presses activate"), (0x80, "said when the player walks away"), (0x100, "said when the player walks away, unseen"), (0x20, "the last random one"), (0x40, "goes on to the next line") })
            Assert.Null(Behind(Line(0x800, 0, flag), Line(0x801, 0x800, 0)), "the first line is " + what);
        Assert.Null(Behind(Record("INFO", 0x800, [], Core.Formats.EspRecord.FlagDeleted), Line(0x801, 0x800, 0)), "the first line is deleted");
        Assert.Null(Behind(Line(0x800, 0, 0), Line(0x801, 0x800, 0), "IDAT"), "lines others borrow are not played in order");
    }

    [Test]
    public static void A_missing_fragment_is_only_unused_when_nothing_in_the_game_runs_it()
    {
        var behind = new Dictionary<string, string> { ["000801:Talk.esp"] = "000800:Talk.esp" };
        string? Why(string script, int stages, params string[] infos) => Core.Extract.MissingFragment.WhyUnused(script, infos, stages, behind);
        Assert.Contains("000800:Talk.esp stands before it", Why("TIF__01000801", 0, "000801:Talk.esp")!, "the line never plays");
        Assert.Contains("marked it for deletion", Why("DELETE_ME_TIF__05968AB0", 0, "000802:Talk.esp")!, "its author says so");
        Assert.Null(Why("TIF__01000801", 0, "000801:Talk.esp", "000802:Talk.esp"), "a second line runs it");
        Assert.Null(Why("TIF__01000801", 1, "000801:Talk.esp"), "a quest stage runs it");
        Assert.Null(Why("QF_Quest_01000801", 1), "a quest");
    }

    private static CrashLog Crash(string file, string? game, int day, string at = "SkyrimSE.exe+0EDBD16") =>
        new() { File = file, Time = new DateTime(2026, 12, day), Exception = "EXCEPTION_ACCESS_VIOLATION", Location = at, Game = game };

    [Test]
    public static void Crashes_of_another_game_version_stand_last_and_ask_for_nothing()
    {
        var fix = new KnownFixRef("snow", "Snow Cure", "https://example.invalid/1", false, "made for it", "test");
        CrashReport Of(string? runtime, params CrashLog[] logs)
        {
            var r = CrashLogs.Triage("x", logs, null, [new CrashVerdict { Signature = "EXCEPTION_ACCESS_VIOLATION at SkyrimSE.exe+0EDBD16", Exception = "EXCEPTION_ACCESS_VIOLATION", Verdict = "confirmed", Mod = "Snow", At = "2026-12-01T00:00:00" }], runtime: runtime);
            foreach (var g in r.Groups.Where(g => g.Location == "SkyrimSE.exe+0EDBD16")) g.KnownFixes.Add(fix);
            return r;
        }
        int Fixes(CrashReport r) => FixIt.Build(null, r, _ => (null, null), new DateTime(2026, 12, 25)).Items.Count(i => i.Kind == "known-fix");
        CrashLog other = Crash("new.log", "Skyrim SSE v1.7.104", 2, "other.dll+1"), old = Crash("a.log", "SkyrimSE v1.6.1170", 20);
        var r = Of("1.7.104.0", old, other);
        Assert.Equal("other.dll+1", r.Groups[0].Location, "today's crash first, though the old one has the later date");
        Assert.Equal((2, "1.6.1170"), (r.Groups[1].Number, r.Groups[1].OldGame), "the old one last, with its game version");
        Assert.Equal((false, 0), (r.Groups[1].Counts, Fixes(r)), "against no mod, and no fix to install");
        Assert.Contains("# Old crashes, from another game version", CrashLogs.Render(r), "its own part of the report");
        // the real ones: today's game, a log that names no game, one of the logs on today's game, today's game unknown
        foreach (var (what, x) in new[] { ("today's", Of("1.7.104.0", Crash("a.log", "Skyrim SSE v1.7.104", 20))), ("no version in the log", Of("1.7.104.0", Crash("a.log", null, 20))),
            ("both", Of("1.7.104.0", old, Crash("b.log", "Skyrim SSE v1.7.104", 1))), ("today's unknown", Of(null, old)) })
            Assert.Equal((null, true, 1), (x.Groups.Single().OldGame, x.Groups.Single().Counts, Fixes(x)), what);
    }

    /// <summary>'which --conflicts' over these files; an archive's own files hold their path as text.</summary>
    private static System.Text.Json.Nodes.JsonNode Conflicts(Dictionary<string, string> files, (string Mod, string[] Paths)? archive = null, string? old = null, string under = "interface", long budget = 1L << 26)
    {
        using var s = new Sandbox(files);
        if (old != null) File.SetLastWriteTimeUtc(Path.Combine(s.Root, old), DateTime.UtcNow.AddDays(-30));
        if (archive is var (mod, paths))
        {
            s.Write($"mods/{mod}/Pack.esp", "x");
            DarkFaceTests.WriteBsa(Path.Combine(s.Root, "mods", mod, "Pack.bsa"), paths.Select(p => (p, p)).ToArray());
            File.WriteAllText(Path.Combine(s.Root, "profiles", "Test", "plugins.txt"), "*Pack.esp\n");
            File.WriteAllText(Path.Combine(s.Root, "profiles", "Test", "loadorder.txt"), "Pack.esp\n");
        }
        var (code, text) = s.Run("which", "--conflicts", "--under", under);
        Assert.Equal(0, code, text);
        if (budget > 0) return System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(s.State("conflicts.summary.json")))!;
        var ws = Concord.Core.Work.Workspace.Open(s.Ws);
        var r = Concord.Core.Vfs.Conflicts.Find(ws, VirtualData.Build(ws.OpenProfile(new Instance(ws.Config.Instance)), new Concord.Core.Util.RunLog { Quiet = true }), under, null, budget);
        return Concord.Core.Vfs.Conflicts.Summary(r, under, null, "");
    }

    private static string Pairs(System.Text.Json.Nodes.JsonNode j) => string.Join("|", j["pairs"]!.AsArray().Select(p => $"{p!["winner"]} > {p["loser"]} {p["paths"]}"));

    [Test]
    public static void A_mod_over_its_own_archive_is_no_conflict_but_over_another_mods_it_is()
    {
        var own = Conflicts(new() { ["mods/Lic/Interface/a.txt"] = "loose and different" }, ("Lic", ["interface/a.txt"]));
        Assert.Equal((1, 0, ""), ((int)own["paths"]!, (int)own["differ"]!, Pairs(own)), "one mod, two forms");
        Assert.Equal("Lic 1", $"{own["own_archive"]![0]!["mod"]} {own["own_archive"]![0]!["paths"]}", "counted apart, not hidden");
        var other = Conflicts(new() { ["mods/Lic/Interface/a.txt"] = "loose and different", ["mods/Pack/Interface/b.txt"] = "x" }, ("Pack", ["interface/a.txt"]));
        Assert.Equal((1, "Lic > Pack 1"), ((int)other["differ"]!, Pairs(other)), "another mod's archive loses: a conflict");
        var both = Conflicts(new() { ["mods/Lic/Interface/a.txt"] = "loose and different", ["mods/Other/Interface/a.txt"] = "a third" }, ("Lic", ["interface/a.txt"]));
        Assert.Equal(1, (int)both["differ"]!, "its own archive between them does not hide the other mod");
        // loose scripts left over from an older version beat the new archive: no conflict of two mods, but said
        var left = Conflicts(new() { ["mods/Lic/Scripts/a.pex"] = "the old script" }, ("Lic", ["scripts/a.pex"]), under: "scripts");
        Assert.Equal(0, (int)left["differ"]!, "one mod");
        Assert.Contains("own archive: Lic (1)", left["notes"]!.ToJsonString(), "and a word about it");
        Assert.Equal(0, own["notes"]!.AsArray().Count, "no word about other files");
    }

    [Test]
    public static void Two_files_of_one_size_that_nobody_compared_do_not_differ()
    {
        // an archive's file holds its path as text: another mod's file with the same number of letters, and the same text
        Dictionary<string, string> Loose(string text) => new() { ["mods/Lic/Interface/a.txt"] = text, ["mods/Pack/Interface/b.txt"] = "x" };
        foreach (var (what, text, budget, want) in new[] { ("same size, not read", "INTERFACE/B.TXT", 0L, (0, 0, 1)), ("same size, read", "INTERFACE/B.TXT", 1L << 26, (1, 0, 0)),
            ("another size needs no reading", "longer than the other one", 0L, (1, 0, 0)) })
        {
            var r = Conflicts(Loose(text), ("Pack", ["interface/a.txt"]), budget: budget);
            Assert.Equal(want, ((int)r["differ"]!, (int)r["identical"]!, (int)r["unknown"]!), what);
            Assert.Equal(want.Item1 == 1 ? "Lic > Pack 1" : "", Pairs(r), what);
        }
    }

    [Test]
    public static void A_tools_result_over_the_mods_it_was_made_from_is_as_intended_the_other_way_round_is_not()
    {
        // the mods of a sandbox: the first one named wins
        var made = Conflicts(new() { ["mods/BodySlide Output/Interface/a.txt"] = "built", ["mods/Dress/Interface/a.txt"] = "raw", ["mods/Skin/Interface/a.txt"] = "raw too" });
        Assert.Equal((0, ""), ((int)made["differ"]!, Pairs(made)), "the built file is meant to win");
        Assert.Equal("BodySlide Output 1", $"{made["made"]![0]!["mod"]} {made["made"]![0]!["paths"]}", "one line for the tool");
        Assert.Equal(0, (int)Conflicts(new() { ["mods/Grass/Interface/a.txt"] = "new", ["mods/Grass/ParallaxGen_Diff.json"] = "{}", ["mods/Dress/Interface/a.txt"] = "raw" })["differ"]!, "known by the tool's own file");
        // the mod was updated after the tool ran
        var stale = Conflicts(new() { ["mods/BodySlide Output/Interface/a.txt"] = "built", ["mods/Dress/Interface/a.txt"] = "raw" }, old: "mods/BodySlide Output/Interface/a.txt");
        Assert.Equal((1, "BodySlide Output > Dress 1"), ((int)stale["differ"]!, Pairs(stale)), "older than what it hides: listed");
        Assert.Contains("hide: BodySlide Output (1)", stale["notes"]!.ToJsonString().Replace("\\u0027", "'"), "and which tool to run again");
        Assert.Equal(0, (int)Conflicts(new() { ["mods/BodySlide Output/Interface/a.txt"] = "built", ["mods/Dress/Interface/a.txt"] = "raw" }, old: "mods/Dress/Interface/a.txt")["differ"]!, "newer than what it hides");
        foreach (var (what, first, second) in new[] { ("two mods", "Coat", "Dress"), ("a mod hides a tool's result: build again or move it", "Dress", "BodySlide Output"),
            ("two tools: which ran last matters", "VRAMr Output", "BodySlide Output - Test"), ("a mod with the word in its name", "Auto Output Switch - Redux", "Dress") })
            Assert.Equal($"{first} > {second} 1", Pairs(Conflicts(new() { [$"mods/{first}/Interface/a.txt"] = "one", [$"mods/{second}/Interface/a.txt"] = "two!" })), what);
    }

    // ---- keys ----

    private static Binding Key(int code, string mod, string label, string? help = null, string? setting = null, string? proven = null) =>
        new(code, Hotkeys.Name(code), mod, setting ?? $"mcmhelper:{mod}|iKey:Keys", label, "page", "SKSE", null, false, help, null, null, proven, proven != null ? "OnKeyDown" : null);

    private static string? KeyVerdict(params Binding[] keys) =>
        (string?)Hotkeys.Summary([.. keys])["clashes"]!.AsArray().SingleOrDefault()?["verdict"];

    [Test]
    public static void A_key_that_is_only_held_with_another_is_no_clash_and_one_that_acts_alone_is()
    {
        var follow = Key(42, "Footsteps", "Modifier", "Key to hold before pressing the follow key. Defaults to Left Shift.");
        var rings = Key(42, "Rings", "Finger select modifier", "Hold this key while equipping a ring to choose a finger.");
        var equip = Key(42, "MCM Helper", "Equip Mode", "Default: Shift", "mcmhelper:SKY UI|iEquipModeKey:Controls");
        var down = Key(42, "Debug Menu", "Descend hotkey", "Key to descend when free cam is locked to z-plane. (default: lshift)");
        Assert.Equal("probably-no-clash", KeyVerdict(follow, rings), "two modifiers");
        Assert.Equal("probably-no-clash", KeyVerdict(follow, rings, equip, down), "modifiers, a key of the inventory menu, a key of the free camera");
        // real: a key that does something when it is pressed alone
        Assert.Equal("judge", KeyVerdict(follow, Key(42, "Dodge", "Dodge")), "Shift alone dodges, Shift + X follows");
        Assert.Equal("judge", KeyVerdict(Key(42, "Dodge", "Dodge"), Key(42, "Roll", "Roll")), "two keys that act alone");
        Assert.Equal("clash", KeyVerdict(Key(42, "Dodge", "Speed modifier", proven: "always"), Key(42, "Roll", "Roll modifier", proven: "always")), "the scripts act on the key itself");
        Assert.Equal("judge", KeyVerdict(Key(34, "Dodge", "Speed modifier"), Key(34, "Roll", "Roll modifier")), "G is no modifier key");
        Assert.Equal("judge", KeyVerdict(equip, Key(42, "Search", "Equip in the menu")), "two keys of the inventory menu");
        // SkyUI's group hotkeys work in the game
        Assert.Equal("judge", KeyVerdict(Key(59, "MCM Helper", "Group 1", null, "mcmhelper:SKY UI|iFavoriteGroupUseHotkey1:Controls"), Key(59, "Free", "Down", "when free cam is on")), "a favourites group key");
    }

    [Test]
    public static void A_mods_saved_setting_files_are_one_key_and_it_still_meets_another_mods()
    {
        static Binding Saved(string file) => Key(49, "Fishing", "int.key", null, $"config:skse/plugins/fishing/{file}.json#int.key");
        var slots = new[] { Saved("defaultfishingsettings"), Saved("fishingsettings1"), Saved("fishingsettings2") };
        var c = Hotkeys.Clashes([.. slots, Key(49, "Weather", "Status key")]).Single();
        Assert.Equal("Fishing, Weather", string.Join(", ", c.Select(b => b.Mod)), "each mod once");
        Assert.Contains("default", c.First().Setting, "the default file stands for the mod");
        Assert.Equal(1, Hotkeys.Clashes([.. slots, Saved("fishingsettings3") with { Code = 50 }, Key(50, "Weather", "Status key")]).Count, "a saved file with another key may be the one in use");
        // numbered files without a default beside them may be in use
        Assert.Equal(3, Hotkeys.Clashes([Saved("keys1"), Saved("keys2"), Key(49, "Weather", "Status key")]).Single().Count(), "numbered files alone");
    }

    // ---- scripts without their parent ----

    private static string Unlinked(string script, string parent, string on = "Quest", params ScriptSummary[] others) => Unlinked(script, parent, on, "other", others);

    private static string Unlinked(string script, string parent, string on, string source, params ScriptSummary[] others)
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [$"mods/Innkeeper/Scripts/Source/{source}.psc"] = "x" });
        var store = new ScriptStore(VirtualData.Build(new Instance(sb.Root).Profile("Test")));
        return ScriptClassifier.Classify([Script(script, parent), .. others], [new(script, "000800:Innkeeper.esp", "Q", on, "Innkeeper.esp", "script")], store).Single(u => u.Script == script).Verdict;
    }

    private static ScriptSummary Script(string name, string? parent = null, string mod = "Innkeeper", params string[] needs) =>
        new(name, mod, true, parent, parent != null ? [parent, .. needs] : [.. needs], [], []);

    [Test]
    public static void An_add_on_quest_for_a_mod_that_is_not_there_is_not_used_and_a_lost_parent_is_broken()
    {
        var main = Script("inn_Main");
        Assert.Equal("broken", Unlinked("inn_Feast", "harvest_QuestTemplate", "Quest", "harvest_QuestTemplate", main), "its source is here, so the compiled script got lost");
        Assert.Equal("inert", Unlinked("inn_Feast", "harvest_QuestTemplate", "Quest", main), "the mod it was written for is not there");
        // real faults
        Assert.Equal("broken", Unlinked("inn_Feast", "harvest_QuestTemplate", "Quest", main, Script("harvest_Monitor", null, "Harvest")), "the mod is there and lost a script");
        Assert.Equal("broken", Unlinked("inn_Feast", "inn_Base", "Quest", main), "the mod's own script is lost");
        Assert.Equal("broken", Unlinked("inn_Feast", "harvest_QuestTemplate", "Quest", main, Script("inn_Auction", null, "Innkeeper", "inn_Feast")), "another script needs it");
        Assert.Equal("broken", Unlinked("inn_Feast", "harvest_QuestTemplate", "Quest", Script("inn_Other", "harvest_Base")), "the whole mod builds on it");
        Assert.Equal("broken", Unlinked("inn_Feast", "harvest_QuestTemplate", "Npc", main), "a person has it");
        Assert.Equal("broken", Unlinked("inn_Feast", "harvestQuestTemplate", "Quest", main), "nothing says whose script it is");
    }
}
