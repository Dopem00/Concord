using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>'concord symptom npc-no-attack' (lane noattack_1224): for each rule of rules\symptoms.json a made-up list that has
/// the fault and one that has not. Everything goes through the command line, as a player runs it.</summary>
public static partial class SymptomTests
{
    private const string AnimData = "meshes/animationdatasinglefile.txt", Master = "meshes/actors/character/behaviors/0_master.hkx";

    // ---------------------------------------------------------------- the made-up list

    /// <summary>A small MO2 folder: a game with Skyrim.esm (a race with attacks, combat styles, the combat reach) and the
    /// game's animation data in its archive, and the mods a test adds. The last mod added wins.</summary>
    private sealed class List : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-symptom-").FullName;
        private readonly List<string> _mods = [], _plugins = [];

        public List()
        {
            Text("ModOrganizer.ini", $"[General]\ngamePath={Path.Combine(Root, "game").Replace('\\', '/')}\nselected_profile=Test\n");
            Bytes("game/Data/Skyrim.esm", new EspBuilder().Top("GMST", Gmst(0x200, "fCombatDistance", 141f))
                .Top("RACE", Race(0x100, "NordRace", 3), Race(0x101, "HareRace", 0))
                .Top("CSTY", Style(0x300, "csBandit", 0.5f, 0.5f), Style(0x301, "csChicken", 0, 0)).Build());
            DarkFaceTests.WriteBsa(Path.Combine(Root, "game", "Data", "Skyrim - Animations.bsa"), [(AnimData, Data(20, 20, 8)), (Master, "game")]);
            Directory.CreateDirectory(Path.Combine(Root, "overwrite"));
            Directory.CreateDirectory(Path.Combine(Root, "my"));
            // a game with a version, and a profile with its own INI files
            File.Copy(typeof(object).Assembly.Location, Path.Combine(Root, "game", "SkyrimSE.exe"));
            Text("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        }

        public List Text(string rel, string text) => Bytes(rel, Encoding.UTF8.GetBytes(text));

        public List Bytes(string rel, byte[] data)
        {
            var file = TestSupport.Fence.Own(Root, Path.Combine(Root, rel));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, data);
            return this;
        }

        public List Mod(string name, int nexus = 0, string version = "1.0", params (string Rel, byte[] Data)[] files)
        {
            _mods.Add(name);
            Text($"mods/{name}/meta.ini", $"[General]\nmodid={nexus}\nversion={version}\n");
            foreach (var (rel, data) in files)
            {
                Bytes($"mods/{name}/{rel}", data);
                if (rel.EndsWith(".esp", StringComparison.Ordinal)) _plugins.Add(rel);
            }
            return this;
        }

        public (int Code, string Out, string Err) Run(params string[] args)
        {
            Text("profiles/Test/modlist.txt", string.Concat(_mods.AsEnumerable().Reverse().Select(m => $"+{m}\n")));
            Text("profiles/Test/plugins.txt", string.Concat(_plugins.Select(p => $"*{p}\n")));
            Text("profiles/Test/loadorder.txt", "Skyrim.esm\n" + string.Concat(_plugins.Select(p => $"{p}\n")));
            if (!File.Exists(Path.Combine(Root, "profiles", "Test", "skyrim.ini"))) Text("profiles/Test/skyrim.ini", "[General]\nsLanguage=ENGLISH\n");
            var ws = Path.Combine(Root, "ws");
            if (!Directory.Exists(ws)) Workspace.Init(new Instance(Root), "Test", ws);
            var (so, se, o, e) = (new StringWriter(), new StringWriter(), Console.Out, Console.Error);
            Console.SetOut(so);
            Console.SetError(se);
            try { return (Concord.Cli.Program.Dispatch([.. args, "--workspace", ws]), so.ToString(), se.ToString()); }
            finally { Console.SetOut(o); Console.SetError(e); }
        }

        public JsonObject Ask(string symptom = "npc-no-attack")
        {
            // the game's own folder in Documents is a made-up one too
            var (code, text, err) = Run("symptom", symptom, "--json", "--my-games", Path.Combine(Root, "my"));
            Assert.Equal(0, code, $"symptom {symptom} --json: {err.Trim()}");
            return JsonNode.Parse(text)!.AsObject();
        }

        public void Dispose() { try { TestSupport.Fence.Recycle(Path.GetTempPath(), Root); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    private static byte[] Edid(string s) => EspBuilder.Sub("EDID", EspBuilder.Z(s));
    private static byte[] Gmst(uint id, string name, float v) => EspBuilder.Record("GMST", id, EspBuilder.Cat(Edid(name), EspBuilder.Sub("DATA", EspBuilder.F32(v))));

    private static byte[] Race(uint id, string name, int attacks) => EspBuilder.Record("RACE", id, EspBuilder.Cat([Edid(name),
        .. Enumerable.Range(0, attacks).SelectMany(i => new[] { EspBuilder.Sub("ATKD", new byte[44]), EspBuilder.Sub("ATKE", EspBuilder.Z("attackStart" + i)) })]));

    private static byte[] Style(uint id, string name, float offensive, float group) => EspBuilder.Record("CSTY", id, EspBuilder.Cat(Edid(name),
        EspBuilder.Sub("CSGD", EspBuilder.F32(offensive, 0.5f, group, 1, 1, 1, 1, 1, 0, 0.2f))));

    private static byte[] Patch(string sig, params byte[][] records) => new EspBuilder().Master("Skyrim.esm").Top(sig, records).Build();

    /// <summary>An animation data file with three bodies; each number is how many of a body's animations hold a hit moment.</summary>
    private static string Data(int men, int women, int trolls)
    {
        var sb = new StringBuilder("3\r\nDefaultMale.txt\r\nDefaultFemale.txt\r\nTrollProject.txt\r\n");
        foreach (var hits in new[] { men, women, trolls })
        {
            var lines = new List<string> { "1", "2", "Behaviors\\a.hkx", "Characters\\b.hkx", "1" };
            for (var i = 0; i < 30; i++)
            {
                lines.AddRange([$"Clip{i}", $"{i}", "1", "0", "0"]);
                lines.AddRange(i < hits ? ["2", "preHitFrame:0.4", "HitFrame:0.5"] : ["1", "FootLeft:0.1"]);
                lines.Add("");
            }
            sb.Append(lines.Count).Append("\r\n").Append(string.Concat(lines.Select(l => l + "\r\n")));
            // the second block: where the body moves to
            sb.Append("5\r\n0\r\n1.5\r\n1\r\n1.5 0 0 0\r\n\r\n");
        }
        return sb.ToString();
    }

    /// <summary>The start of an animation file: Havok's mark, then the size of a pointer (4: the old game, 8: Special Edition).</summary>
    private static byte[] Hkx(byte pointer) => [0x57, 0xE0, 0xE0, 0x57, 0x10, 0xC0, 0xC0, 0x10, 0, 0, 0, 0, 8, 0, 0, 0, pointer, 1, 0, 1, .. new byte[44]];

    private static byte[] Dll(bool everyGame, string version = "1.0.0")
    {
        var b = new byte[0xA00];
        CompanionPackageTests.FakeDll("Attack", version, ["SKSEPlugin_Load", "SKSEPlugin_Version"]).CopyTo(b, 0);
        if (everyGame) BitConverter.GetBytes(6u).CopyTo(b, 0x400 + 776); // finds its places by signature, and knows the structures since 1.6.629: every game version
        return b;
    }

    // ---------------------------------------------------------------- reading an answer

    private static JsonObject? Hit(JsonObject r, string group, string rule) =>
        r[group]!.AsArray().OfType<JsonObject>().FirstOrDefault(f => f["rule"]!.GetValue<string>() == rule);

    private static bool Fine(JsonObject r, string rule)
    {
        var fine = Hit(r, "fine", rule) != null && Hit(r, "found", rule) == null && Hit(r, "possible", rule) == null;
        if (fine) SeenFine.Add($"{r["id"]}/{rule}");
        return fine;
    }

    /// <summary>The rules a test has run on a list with the fault, and on one without it, as symptom/rule.</summary>
    private static readonly HashSet<string> SeenShown = [], SeenFine = [];

    /// <summary>The finding with its proof: a mod, a file, what Concord read there, what to do and where that is known from.</summary>
    private static string Shown(JsonObject r, string group, string rule, string mod, string file)
    {
        var f = Assert.NotNull(Hit(r, group, rule), $"{rule} under '{group}': {Rules(r)}");
        var e = Assert.NotNull(f["evidence"]!.AsArray().OfType<JsonObject>().FirstOrDefault(x => x["mod"]?.GetValue<string>() == mod),
            $"{rule}: a line for {mod} in {f["evidence"]!.ToJsonString()}");
        Assert.Contains(file, e["file"]!.GetValue<string>(), rule + ": the file");
        Assert.True(f["do"]!.GetValue<string>().Length > 20, rule + ": what to do");
        Assert.True(f["source"]!.GetValue<string>().Length > 5, rule + ": the source");
        SeenShown.Add($"{r["id"]}/{rule}");
        return e["proof"]!.GetValue<string>();
    }

    private static string Rules(JsonObject r) => string.Join("; ", new[] { "found", "possible", "fine", "unchecked" }
        .Select(g => g + ": " + string.Join(", ", r[g]!.AsArray().Select(x => x!["rule"]!.GetValue<string>()))));

    // ---------------------------------------------------------------- the rules, each with and without its fault

    [Test]
    public static void A_healthy_list_has_nothing_found_and_nothing_possible()
    {
        using var l = new List().Mod("Pandora Output", 0, "1", (AnimData, B(Data(20, 20, 8))), (Master, B("pandora")),
            ("Pandora_Engine/ActiveMods.json", B("[]"))).Mod("Textures");
        var r = l.Ask();
        Assert.Equal(0, r["found"]!.AsArray().Count, "found: " + Rules(r));
        Assert.Equal(0, r["possible"]!.AsArray().Count, "possible: " + Rules(r));
        Assert.True(r["fine"]!.AsArray().Count >= 8, "looked at and fine: " + Rules(r));
        Assert.True(r["unseen"]!.AsArray().Count >= 3, "says what files cannot show");
    }

    /// <summary>"Found" is a promise: the file alone proves the fault, in every list. Who adds a rule here says why in its source.</summary>
    [Test]
    public static void Only_a_switch_in_the_games_own_settings_may_say_found()
    {
        var found = Symptoms.Load().SelectMany(s => s.Rules).Where(r => r["found"] != null).Select(r => r["id"]!.GetValue<string>()).Distinct().Order(StringComparer.Ordinal);
        Assert.Equal("controller-off, volume-all, volume-voice", string.Join(", ", found), "the rules that may say 'Found'");
    }

    [Test]
    public static void Attack_animations_cut_from_the_animation_data_are_possible()
    {
        using var bad = new List().Mod("Engine Output", 0, "1", (AnimData, B(Data(1, 20, 8))));
        var proof = Shown(bad.Ask(), "possible", "animation-data", "Engine Output", "animationdatasinglefile.txt");
        Assert.True(proof.Contains("DefaultMale") && proof.Contains("1 of 20"), proof);
        Assert.False(proof.Contains("DefaultFemale"), "only the body that lost some: " + proof);
        using var good = new List().Mod("Engine Output", 0, "1", (AnimData, B(Data(18, 20, 8))));
        Assert.True(Fine(good.Ask(), "animation-data"), "a few less is no fault");
        // the file that loses in MO2 does not count
        using var hidden = new List().Mod("Old Output", 0, "1", (AnimData, B(Data(1, 20, 8)))).Mod("New Output", 0, "1", (AnimData, B(Data(20, 20, 8))));
        Assert.True(Fine(hidden.Ask(), "animation-data"), "the winner is whole");
    }

    [Test]
    public static void An_animation_data_file_that_breaks_off_is_possible_not_found()
    {
        using var l = new List().Mod("Engine Output", 0, "1", (AnimData, B(Data(20, 20, 8)[..900])));
        var r = l.Ask();
        Shown(r, "possible", "animation-data", "Engine Output", "animationdatasinglefile.txt");
        Assert.True(Hit(r, "found", "animation-data") == null, "no proof, so not found");
    }

    [Test]
    public static void A_race_that_lost_its_attacks_is_possible()
    {
        using var bad = new List().Mod("Race Mod", 0, "1", ("Races.esp", Patch("RACE", Race(0x100, "NordRace", 0))));
        Assert.Contains("NordRace", Shown(bad.Ask(), "possible", "race-attacks", "Race Mod", "Races.esp"), "which race");
        using var good = new List().Mod("Race Mod", 0, "1", ("Races.esp", Patch("RACE", Race(0x100, "NordRace", 2), Race(0x101, "HareRace", 0), Race(0x01000800, "MyRace", 0))));
        Assert.True(Fine(good.Ask(), "race-attacks"), "attacks left, a race that never had any, a new race");
        using var repaired = new List().Mod("Race Mod", 0, "1", ("Races.esp", Patch("RACE", Race(0x100, "NordRace", 0))))
            .Mod("Fix", 0, "1", ("Fix.esp", Patch("RACE", Race(0x100, "NordRace", 3))));
        Assert.True(Fine(repaired.Ask(), "race-attacks"), "a later plugin gives them back");
    }

    [Test]
    public static void A_combat_style_changed_to_never_attack_is_possible()
    {
        using var bad = new List().Mod("AI Mod", 0, "1", ("AI.esp", Patch("CSTY", Style(0x300, "csBandit", 0, 0))));
        Assert.Contains("csBandit", Shown(bad.Ask(), "possible", "combat-style", "AI Mod", "AI.esp"), "which style");
        using var half = new List().Mod("AI Mod", 0, "1", ("AI.esp", Patch("CSTY", Style(0x300, "csBandit", 0.5f, 0))));
        Shown(half.Ask(), "possible", "combat-style", "AI Mod", "AI.esp");
        using var good = new List().Mod("AI Mod", 0, "1", ("AI.esp", Patch("CSTY", Style(0x300, "csBandit", 0.1f, 0.2f), Style(0x301, "csChicken", 0, 0), Style(0x01000800, "csMage", 0, 0))));
        Assert.True(Fine(good.Ask(), "combat-style"), "lower, 0 before too, and a new style");
    }

    [Test]
    public static void A_combat_reach_of_almost_nothing_is_possible()
    {
        using var bad = new List().Mod("Reach", 0, "1", ("Reach.esp", Patch("GMST", Gmst(0x200, "fCombatDistance", 1f))));
        Assert.Contains("141", Shown(bad.Ask(), "possible", "combat-reach", "Reach", "Reach.esp"), "the game's own value");
        using var good = new List().Mod("Reach", 0, "1", ("Reach.esp", Patch("GMST", Gmst(0x200, "fCombatDistance", 110f))));
        Assert.True(Fine(good.Ask(), "combat-reach"), "a little shorter is a choice");
    }

    [Test]
    public static void A_start_up_command_that_switches_combat_off_is_possible()
    {
        using var bad = new List().Text("profiles/Test/skyrim.ini", "[General]\nsStartingConsoleCommand=tgm;TCAI\n");
        Assert.Contains("TCAI", Shown(bad.Ask(), "possible", "startup-command", "Your profile", "skyrim.ini"), "the command");
        using var good = new List().Text("profiles/Test/skyrim.ini", "[General]\nsStartingConsoleCommand=coc tailtown\n");
        Assert.True(Fine(good.Ask(), "startup-command"), "'tai' inside another word is no command");
    }

    [Test]
    public static void A_circling_mod_set_to_0_attackers_is_possible_and_the_first_step()
    {
        const string ini = "SKSE/Plugins/WaitYourTurn/Settings.ini";
        using var bad = new List().Mod("My Turns", 185557, "1.1.0", (ini, B("[Main]\niMaxAttackers = 0\n")));
        var r = bad.Ask();
        Assert.Contains("iMaxAttackers", Shown(r, "possible", "attackers-setting", "My Turns", "Settings.ini"), "the setting");
        Assert.Equal("attackers-setting", r["possible"]!.AsArray()[0]!["rule"]!.GetValue<string>(), "first of the steps");
        using var good = new List().Mod("My Turns", 185557, "1.1.0", (ini, B("[Main]\niMaxAttackers = 2\n")));
        Assert.True(Fine(good.Ask(), "attackers-setting"), "two may attack");
    }

    [Test]
    public static void An_old_circling_mod_and_two_of_them_are_possible_and_so_is_one()
    {
        using var old = new List().Mod("My Turns", 185557, "1.0.4");
        Assert.Contains("1.0.4", Shown(old.Ask(), "possible", "circling-old", "My Turns", "meta.ini"), "the version");
        using var two = new List().Mod("My Turns", 185557, "1.1.0").Mod("Better AI", 196872, "1.3.7");
        var r = two.Ask();
        Shown(r, "possible", "circling-two", "Better AI", "meta.ini");
        Assert.True(Fine(r, "circling-old"), "1.1.0 is not old");
        using var one = new List().Mod("Better AI", 196872, "1.3.7");
        r = one.Ask();
        Assert.True(Fine(r, "circling-two"), "one is not two");
        Shown(r, "possible", "circling-one", "Better AI", "meta.ini");
        using var none = new List().Mod("Other", 12, "1");
        r = none.Ask();
        Assert.True(Fine(r, "circling-one") && Fine(r, "circling-old") && Fine(r, "exhaustion"), Rules(r));
        // the same mod in two folders (a main file and its patch) is one mod
        using var twice = new List().Mod("Better AI", 196872, "1.3.7").Mod("Better AI - patch", 196872, "1.3.7");
        Assert.True(Fine(twice.Ask(), "circling-two"), "two folders of one mod");
    }

    [Test]
    public static void A_mod_installed_by_hand_is_known_by_the_exact_name_of_its_folder()
    {
        using var hand = new List().Mod("wait your turn", 0, "d2026.12.1");
        Assert.Contains("name of its folder", Shown(hand.Ask(), "possible", "circling-one", "wait your turn", "meta.ini"), "how it is known");
        // a longer name, or a Nexus number that says something else, is another mod
        using var other = new List().Mod("Valhalla Combat - Survival Patch").Mod("Wait Your Turn", 12);
        var r = other.Ask();
        Assert.True(Fine(r, "circling-one") && Fine(r, "exhaustion"), Rules(r));
        // no Nexus number, no version to trust
        using var redux = new List().Mod("Wait Your Turn Redux", 0, "1.0.0");
        r = redux.Ask();
        Assert.True(Hit(r, "fine", "circling-old") == null && Hit(r, "possible", "circling-old") == null, "the version of a hand-made folder says nothing, good or bad: " + Rules(r));
        Assert.Contains("Wait Your Turn Redux", Hit(r, "unchecked", "circling-old")!["text"]!.GetValue<string>(), "and says it does not know");
        // Mod Organizer keeps the line of a mod whose folder was deleted
        using var gone = new List().Mod("Wait Your Turn");
        TestSupport.Fence.Recycle(gone.Root, Path.Combine(gone.Root, "mods", "Wait Your Turn"));
        Assert.True(Fine(gone.Ask(), "circling-one"), "the folder is not there");
    }

    [Test]
    public static void An_exhaustion_mod_is_possible()
    {
        using var l = new List().Mod("Stamina", 64741, "1.3.3");
        Shown(l.Ask(), "possible", "exhaustion", "Stamina", "meta.ini");
    }

    [Test]
    public static void An_animation_patch_the_engine_does_not_know_is_possible()
    {
        (string, byte[]) Info(string code, string name) => ($"Nemesis_Engine/mod/{code}/info.ini", B($"name={name}\nauthor=x\n"));
        (string, byte[])[] Output(string list) => [(AnimData, B(Data(20, 20, 8))), (Master, B("p")), ("Pandora_Engine/ActiveMods.json", B(list))];
        using var bad = new List().Mod("New Combos", 0, "1", Info("combo", "Combo Attacks")).Mod("Output", 0, "1", Output("""[{"code":"other","active":true,"priority":1}]"""));
        Assert.Contains("combo", Shown(bad.Ask(), "possible", "engine-patches", "New Combos", "info.ini"), "the patch");
        using var off = new List().Mod("New Combos", 0, "1", Info("combo", "Combo Attacks")).Mod("Output", 0, "1", Output("""[{"code":"combo","active":false,"priority":1}]"""));
        Assert.Contains("not ticked", Shown(off.Ask(), "possible", "engine-patches", "New Combos", "info.ini"), "known, but off");
        using var good = new List().Mod("New Combos", 0, "1", Info("combo", "Combo Attacks")).Mod("Jumps", 0, "1", Info("jump", "Higher jumps"))
            .Mod("Output", 0, "1", Output("""[{"code":"Combo","active":true,"priority":1},{"code":"jump","active":false,"priority":2}]"""));
        Assert.True(Fine(good.Ask(), "engine-patches"), "ticked, and a jump patch left out on purpose");
        using var nemesis = new List().Mod("New Combos", 0, "1", Info("combo", "Combo Attacks")).Mod("Output", 0, "1", (AnimData, B(Data(20, 20, 8))), (Master, B("p")));
        Assert.NotNull(Hit(nemesis.Ask(), "unchecked", "engine-patches"), "without Pandora's list Concord says it could not look");
    }

    [Test]
    public static void Animation_patches_without_any_made_files_are_possible()
    {
        using var bad = new List().Mod("New Combos", 0, "1", ("Nemesis_Engine/mod/combo/info.ini", B("name=Combo Attacks\n")));
        Shown(bad.Ask(), "possible", "engine-missing", "New Combos", "info.ini");
        using var good = new List().Mod("New Combos", 0, "1", ("Nemesis_Engine/mod/combo/info.ini", B("name=Combo Attacks\n")))
            .Mod("Output", 0, "1", (Master, B("p")), (AnimData, B(Data(20, 20, 8))));
        Assert.True(Fine(good.Ask(), "engine-missing"), "the files are there");
    }

    [Test]
    public static void Core_animation_files_from_two_mods_are_possible()
    {
        using var bad = new List().Mod("Output", 0, "1", (AnimData, B(Data(20, 20, 8))), (Master, B("p"))).Mod("Old Skeleton", 0, "1", (Master, B("old")));
        Assert.Contains("Output", Shown(bad.Ask(), "possible", "engine-mixed", "Old Skeleton", "0_master.hkx"), "the other mod too");
        using var good = new List().Mod("Old Skeleton", 0, "1", (Master, B("old"))).Mod("Output", 0, "1", (AnimData, B(Data(20, 20, 8))), (Master, B("p")));
        Assert.True(Fine(good.Ask(), "engine-mixed"), "the output wins both");
    }

    [Test]
    public static void An_attack_mods_plugin_the_game_refuses_is_possible()
    {
        using var bad = new List().Mod("Combo AI", 72014, "1", ("SKSE/Plugins/Any.dll", Dll(false)));
        Shown(bad.Ask(), "possible", "attack-plugin", "Combo AI", "Any.dll");
        using var good = new List().Mod("Combo AI", 72014, "1", ("SKSE/Plugins/Any.dll", Dll(true))).Mod("Weather", 5, "1", ("SKSE/Plugins/Rain.dll", Dll(false)));
        Assert.True(Fine(good.Ask(), "attack-plugin"), "it loads, and a weather plugin has nothing to do with attacks");
    }

    [Test]
    public static void An_attack_animation_for_the_old_game_or_an_empty_one_is_possible()
    {
        using var bad = new List().Mod("Old Swings", 0, "1", ("meshes/actors/character/animations/1hm_attackright.hkx", Hkx(4)),
            ("meshes/actors/character/animations/1hm_attackleft.hkx", []));
        var r = bad.Ask();
        Shown(r, "possible", "attack-animations", "Old Swings", "1hm_attack");
        Assert.Equal(2, Hit(r, "possible", "attack-animations")!["evidence"]!.AsArray().Count, "both files");
        using var good = new List().Mod("Swings", 0, "1", ("meshes/actors/character/animations/1hm_attackright.hkx", Hkx(8)),
            ("meshes/actors/character/animations/idle.hkx", Hkx(4)));
        Assert.True(Fine(good.Ask(), "attack-animations"), "for this game; an idle is no attack");
    }

    [Test]
    public static void What_could_not_be_read_is_not_called_fine()
    {
        using var l = new List().Mod("Combo AI", 72014, "1", ("SKSE/Plugins/Any.dll", Dll(true)))
            .Mod("Swings", 0, "1", ("meshes/actors/character/animations/1hm_attackright.hkx", Hkx(8)))
            .Mod("Broken", 0, "1", ("Broken.esp", B("no plugin")), ("Broken.bsa", B("no archive")));
        JsonObject r;
        using (Lock(l, "mods/Combo AI/SKSE/Plugins/Any.dll"))
        using (Lock(l, "mods/Swings/meshes/actors/character/animations/1hm_attackright.hkx"))
            r = l.Ask();
        foreach (var rule in new[] { "attack-plugin", "attack-animations", "race-attacks", "combat-style", "combat-reach" })
            Assert.True(Hit(r, "fine", rule) == null, $"{rule} is not fine: {Rules(r)}");
        Assert.Contains("Any.dll", Hit(r, "unchecked", "attack-plugin")!["text"]!.GetValue<string>(), "names the DLL");
        Assert.Contains("1hm_attackright.hkx", Hit(r, "unchecked", "attack-animations")!["text"]!.GetValue<string>(), "names the animation");
        Assert.Contains("Broken.esp", Hit(r, "unchecked", "plugins")!["text"]!.GetValue<string>(), "names the plugin");
        Assert.Contains("Broken.bsa", Hit(r, "unchecked", "archives")!["text"]!.GetValue<string>(), "names the archive");
        Assert.True(Hit(r, "fine", "startup-command") != null, "the other rules still answer: " + Rules(r));
    }

    [Test]
    public static void One_locked_ini_does_not_end_the_look()
    {
        using var l = new List().Text("profiles/Test/skyrimcustom.ini", "[General]\n");
        using var held = Lock(l, "profiles/Test/skyrimcustom.ini");
        var r = l.Ask();
        Assert.True(Hit(r, "unchecked", "startup-command") != null && Hit(r, "fine", "startup-command") == null, "not looked at, and says so: " + Rules(r));
        Assert.True(Hit(r, "fine", "circling-one") != null, "the other rules still answer");
    }

    private static FileStream Lock(List l, string rel) => new(Path.Combine(l.Root, rel), FileMode.Open, FileAccess.Read, FileShare.None);

    // ---------------------------------------------------------------- the command

    [Test]
    public static void The_text_says_found_then_possible_then_fine_then_what_files_cannot_show()
    {
        using var l = new List().Text("profiles/Test/skyrimprefs.ini", "[AudioMenu]\nfAudioMasterVolume=0\nuID3=466532\nfVal3=0\n");
        var (code, text, err) = l.Run("symptom", "no-sound");
        Assert.Equal(0, code, err);
        var at = new[] { "FOUND", "POSSIBLE", "LOOKED AT AND FINE", "CANNOT BE SEEN" }.Select(h => text.IndexOf(h, StringComparison.Ordinal)).ToList();
        Assert.True(at.All(i => i >= 0) && at.SequenceEqual(at.Order()), $"the order of the parts ({string.Join(", ", at)}): {text}");
        foreach (var s in new[] { "Your profile", "skyrimprefs.ini", "What to do", "https://" }) Assert.Contains(s, text, "the text");
        Assert.False(text.Contains("this is the cause", StringComparison.OrdinalIgnoreCase), "no verdict");
    }

    [Test]
    public static void The_command_lists_the_symptoms_and_takes_the_words_a_player_types()
    {
        using var l = new List();
        var (code, text, _) = l.Run("symptom", "list", "--json");
        Assert.Equal(0, code, "symptom list");
        var all = JsonNode.Parse(text)!["symptoms"]!.AsArray();
        Assert.True(all.Count >= 25, $"the symptoms: {all.Count}");
        Assert.True(all.All(s => s!["group"]!.GetValue<string>().Length > 3), "each has its group");
        var fight = all.OfType<JsonObject>().Single(s => s["id"]!.GetValue<string>() == "npc-no-attack");
        foreach (var w in new[] { "not attacking", "stand", "circle", "block only" })
            Assert.True(fight["words"]!.AsArray().Any(x => x!.GetValue<string>() == w), "search word: " + w);
        Assert.Equal(0, l.Run("symptom", "not attacking").Code, "a search word finds it");
        var (bad, _, err) = l.Run("symptom", "dragons-sing");
        Assert.True(bad != 0, "an unknown one is an error");
        Assert.Contains("npc-no-attack", err, "and the error names those there are");
    }

    /// <summary>The same phrases as the window's search (web/full/tests/pages.test.js).</summary>
    [Test]
    public static void A_symptom_is_found_by_a_players_own_words()
    {
        var all = Symptoms.Load();
        foreach (var w in new[] { "won't attack", "npcs dont attack", "he won't attack him", "NPCs won’t fight", "wont fight back", "enemies just stand there", "bandits don't hit me", "nobody attacks me", "followers not attacking", "they stopped fighting", "enemy doesnt swing", "guards are doing nothing", "standing still in combat", "combat ai broken", "stuck in combat stance", "no one attacks", "npc wont attack!", "npcs not hitting me", "enemies stopped swinging", "enemies circle me and never strike" })
            Assert.True(Symptoms.Fitting(all, w).Any(s => s.Id == "npc-no-attack"), "found by: " + w);
        foreach (var w in new[] { "", "the", "dragons fly backwards", "combat music wont stop", "my horse is gone", "doors dont open" })
            Assert.True(Symptoms.Find(all, w) == null, "finds nothing: " + w);
    }

    [Test]
    public static void A_word_that_fits_two_symptoms_picks_none()
    {
        static Symptom S(string id, params string[] words) => new(id, "", id, "", [.. words], [], []);
        Symptom[] all = [S("a", "doors stay shut"), S("b", "shut", "eyes shut")];
        Assert.Equal("b", Symptoms.Find(all, "shut")?.Id, "a whole search word comes first");
        Assert.True(Symptoms.Find(all, "shuts") == null, "two fit");
        Assert.Equal("a", Symptoms.Find(all, "the door shuts")?.Id, "one fits");
    }

    [Test]
    public static void A_look_changes_nothing_in_the_list()
    {
        using var l = new List().Mod("Better AI", 196872, "1.3.7");
        l.Ask();
        string State() => string.Join("\n", Directory.EnumerateFiles(l.Root, "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(Path.Combine(l.Root, "ws"), StringComparison.Ordinal)).Order()
            .Select(f => $"{f} {new FileInfo(f).Length} {(f.Contains("profiles") ? 0 : File.GetLastWriteTimeUtc(f).Ticks)}")); // Run writes the profile again
        var before = State();
        l.Ask();
        Assert.Equal(before, State(), "the MO2 folder");
    }

    /// <summary>What a beginner is told to do can be undone, and starts with what costs least.</summary>
    [Test]
    public static void Every_step_is_safe_for_a_beginner()
    {
        var steps = Symptoms.Load().SelectMany(s => s.Rules.SelectMany(r => new[] { "found", "possible" }.Where(l => r[l] is JsonObject).Select(l => (Id: $"{s.Id}/{r["id"]}", Do: r[l]!["do"]!.GetValue<string>())))
            .Concat(s.Unseen.Select(u => (Id: $"{s.Id}/unseen '{u.Text}'", u.Do)))).ToList();
        bool Has(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase);
        string First(string text) => Regex.Split(text, @"(?<=[.?!])\s")[0];
        string Wrong(Func<string, bool> wrong) => string.Join("; ", steps.Where(s => wrong(s.Do)).Select(s => s.Id));
        Assert.True(steps.Count > 150, "all of them are read: " + steps.Count);
        Assert.Equal("", Wrong(d => Has(d, @"text editor|in this file|this line") && !Has(d, "make a copy of (the|this) file")), "a file is changed without a copy of it");
        Assert.Equal("", Wrong(d => Has(d, @"switch (this mod|the mod|the others?|the older one|half|\w+( \w+)* NG|Recursion Monitor) off|switch off (half|an?|the|this)") && !Has(d, "copy (your|of this) save")), "a mod is switched off without a copy of the save");
        Assert.Equal("", Wrong(d => Has(d, "move it below the others in both lists") && !(Has(d, "copy your profile") && Has(d, "put it back"))), "a whole mod is moved without a way back");
        Assert.Equal("", Wrong(d => Regex.Match(d, @"switch [^.]{0,60}off", RegexOptions.IgnoreCase) is { Success: true } off && Regex.Match(d, "copy (your|of this) save", RegexOptions.IgnoreCase) is { Success: true } copy &&
            copy.Index > off.Index), "the copy of the save comes after the mod is off");
        Assert.Equal("", Wrong(d => Regex.IsMatch(d, "(Press the same key|Close the console).*(Press the same key|Close the console)")), "said twice");
        Assert.Equal("", Wrong(d => Has(First(d), @"^install .*\bagain\b")), "'install it again' comes first");
        Assert.Equal("", Wrong(d => Has(First(d), "new game") && !Has(d, "in a running game")), "a new game comes first");
        Assert.Equal("", Wrong(d => Has(d, @"\b(delete|clean your save|reset your)\b")), "something is lost for good");
    }

    /// <summary>The next symptom is one entry in the table: every text a player reads is there, and every rule names its source.</summary>
    [Test]
    public static void The_table_is_whole()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(ContractTests.Repo(), "rules", "symptoms.json")))!;
        var symptoms = root["symptoms"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.Equal(symptoms.Count, symptoms.Select(s => s["id"]!.GetValue<string>()).Distinct().Count(), "every symptom has its own id");
        foreach (var s in symptoms)
        {
            Assert.True(s["group"]!.GetValue<string>().Length > 3 && s["words"]!.AsArray().Count >= 3 && s["unseen"]!.AsArray().Count >= 1, s["id"] + ": group, words and what files cannot show");
            var rules = s["rules"]!.AsArray().OfType<JsonObject>().ToList();
            Assert.Equal(rules.Count, rules.Select(r => r["id"]!.GetValue<string>()).Distinct().Count(), "every rule has its own id");
            foreach (var r in rules)
            {
                var id = r["id"]!.GetValue<string>();
                Assert.True(r["found"] != null || r["possible"] != null || r["check"]!.GetValue<string>() == "cannot-start", id + ": says something");
                foreach (var level in new[] { "found", "possible" })
                    if (r[level] is JsonObject t) Assert.True(t["say"]!.GetValue<string>().Length > 10 && t["do"]!.GetValue<string>().Length > 20, $"{id} {level}: its words");
                Assert.True(r["fine"]!.GetValue<string>().Length > 10 && r["title"]!.GetValue<string>().Length > 3 && r["source"]!.GetValue<string>().Length > 5,
                    id + ": title, fine and source");
            }
        }
    }
}
