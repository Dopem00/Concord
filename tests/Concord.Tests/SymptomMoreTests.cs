using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>The other symptoms of rules\symptoms.json (lane symptoms024_1224): each cause once in a made-up list that has it and
/// once in one that has not, and the lists where a mod already repairs it.</summary>
public static partial class SymptomTests
{
    private const string Prefs = "profiles/Test/skyrimprefs.ini", GameIniFile = "profiles/Test/skyrim.ini", Body = "meshes/actors/character/";
    private static readonly byte[] Any = B("x");

    /// <summary>One cause, there and not there. Gives back what the finding says it read.</summary>
    private static string Case(string symptom, string rule, string mod, string file, Action<List> there, Action<List> gone, string group = "possible")
    {
        using var bad = new List();
        there(bad);
        var proof = Shown(bad.Ask(symptom), group, rule, mod, file);
        NotThere(symptom, rule, gone);
        return proof;
    }

    private static void NotThere(string symptom, string rule, Action<List> gone)
    {
        using var good = new List();
        gone(good);
        var r = good.Ask(symptom);
        Assert.True(Fine(r, rule), $"{symptom}/{rule} is fine: {Rules(r)}");
    }

    /// <summary>A value in the profile's INI: the one that is the cause, and one that is not.</summary>
    private static void Ini(string symptom, string rule, string ini, string section, string bad, string good, string group = "possible")
    {
        var proof = Case(symptom, rule, "Your profile", Path.GetFileName(ini), l => l.Text(ini, $"[{section}]\n{bad}\n"), l => l.Text(ini, $"[{section}]\n{good}\n"), group);
        Assert.Contains(bad.Split('\n')[^1].Split('=')[0], proof, rule + ": the key");
        // the same key under another heading is another setting
        if (!bad.Contains('\n')) NotThere(symptom, rule, l => l.Text(ini, $"[Other]\n{bad}\n"));
    }

    /// <summary>The settings file of a DLL: only a DLL that is there, that the game loads and that has this setting reads it.</summary>
    private static void ModIni(string symptom, string rule, string dll, string rel, string bad, string good, string version = "1.0.0", string? other = null)
    {
        (string, byte[])[] With(string text, byte[] file) => [("SKSE/Plugins/" + dll, file), (rel, B(text))];
        Case(symptom, rule, "Settings", Path.GetFileName(rel), l => l.Mod("Settings", 0, "1", With(bad, Dll(true, version))), l => l.Mod("Settings", 0, "1", With(good, Dll(true, version))));
        NotThere(symptom, rule, l => l.Mod("Settings", 0, "1", (rel, B(bad))));
        if (other != null) NotThere(symptom, rule, l => l.Mod("Settings", 0, "1", With(bad, Dll(true, other))));
        Silent(symptom, rule, l => l.Mod("Settings", 0, "1", With(bad, Dll(false, version))));
    }

    /// <summary>Neither a cause nor "this is fine": Concord says nothing about it.</summary>
    private static void Silent(string symptom, string rule, Action<List> make)
    {
        using var l = new List();
        make(l);
        var r = l.Ask(symptom);
        Assert.True(new[] { "found", "possible", "fine" }.All(g => Hit(r, g, rule) == null), $"{symptom}/{rule} is not named: {Rules(r)}");
    }

    /// <summary>Concord could not look: said so, and not "this is fine".</summary>
    private static void NotLooked(string symptom, string rule, Action<List> make)
    {
        using var l = new List();
        make(l);
        var r = l.Ask(symptom);
        Assert.True(Hit(r, "unchecked", rule) != null && new[] { "found", "possible", "fine" }.All(g => Hit(r, g, rule) == null), $"{symptom}/{rule} is not checked: {Rules(r)}");
    }

    private static void Refused(string symptom, string rule, string dll) =>
        Case(symptom, rule, "The DLL", dll.ToLowerInvariant(), l => l.Mod("The DLL", 0, "1", ("SKSE/Plugins/" + dll, Dll(false))), l => l.Mod("The DLL", 0, "1", ("SKSE/Plugins/" + dll, Dll(true))));

    /// <summary>An archive no plugin opens; the same one with its plugin; and one whose file another mod has too.</summary>
    private static void Idle(string symptom, string rule, string rel)
    {
        void Archive(List l, params (string, byte[])[] files)
        {
            l.Mod("Loose Archive", 0, "1", [("readme.txt", Any), .. files]);
            DarkFaceTests.WriteBsa(Path.Combine(l.Root, "mods", "Loose Archive", "Stuff.bsa"), [(rel, "x")]);
        }
        Case(symptom, rule, "Loose Archive", "Stuff.bsa", l => Archive(l), l => Archive(l, ("Stuff.esp", Patch("GMST", Gmst(0x01000800, "fMine", 1)))));
        NotThere(symptom, rule, l => { Archive(l); l.Mod("Same file", 0, "1", (rel, Any)); });
        // the settings of the game or of a plugin can name it too
        NotThere(symptom, rule, l => { Archive(l); l.Text("profiles/Test/SkyrimCustom.ini", "[Archive]\nsResourceArchiveList2=Stuff.bsa\n"); });
        NotThere(symptom, rule, l => { Archive(l); l.Mod("Names it", 0, "1", ("Names.esp", Patch("GMST", Gmst(0x01000800, "fMine", 1))), ("Names.ini", B("[Archive]\nsResourceArchiveList2=Stuff.bsa\n"))); });
    }

    private static byte[] Model(string sig, uint id, string name, string path, string part = "MODL") =>
        EspBuilder.Record(sig, id, EspBuilder.Cat(Edid(name), EspBuilder.Sub(part, EspBuilder.Z(path))));

    /// <summary>A plugin with these records and a list that names each of them: what nothing names is never seen in the game.</summary>
    private static byte[] Used(string sig, params byte[][] records) => new EspBuilder().Master("Skyrim.esm").Top(sig, records)
        .Top("FLST", EspBuilder.Record("FLST", 0x01000900, EspBuilder.Cat([Edid("MyList"), .. records.Select((_, i) => EspBuilder.Sub("LNAM", EspBuilder.U32(0x01000800u + (uint)i)))]))).Build();

    /// <summary>A plugin with one more bit in the flags of its header.</summary>
    private static byte[] Flag(byte[] plugin, byte bit) { plugin[8] |= bit; return plugin; }

    /// <summary>A compiled script with nothing but its name and what it is made from.</summary>
    private static byte[] Pex(string name, string parent)
    {
        byte[] U16(int n) => [(byte)(n >> 8), (byte)n];
        byte[] S(string s) => [.. U16(s.Length), .. Encoding.ASCII.GetBytes(s)];
        byte[] body = [.. U16(1), .. U16(2), 0, 0, 0, 0, .. U16(2), .. U16(0), .. U16(0), .. U16(0)]; // parent, words, flags, state, variables, properties, states
        return [0xFA, 0x57, 0xC0, 0xDE, 3, 2, 0, 1, .. new byte[8], .. S(name + ".psc"), .. S(""), .. S(""),
            .. U16(3), .. S(name), .. S(parent), .. S(""), 0, .. U16(0), .. U16(1), .. U16(0), 0, 0, 0, (byte)(body.Length + 4), .. body];
    }

    // ---------------------------------------------------------------- start, loading, saves

    [Test]
    public static void What_stops_the_start_comes_from_the_start_check()
    {
        static List<JsonObject> Lines(JsonObject r) => new[] { "found", "possible" }.SelectMany(g => r[g]!.AsArray().OfType<JsonObject>())
            .Where(f => f["rule"]!.GetValue<string>().Equals("start-4", StringComparison.Ordinal) && f["evidence"]!.ToJsonString().Contains("Needs.esp", StringComparison.Ordinal)).ToList();
        using var bad = new List().Mod("Patch", 0, "1", ("Needs.esp", new EspBuilder().Master("Skyrim.esm").Master("Gone.esm").Top("GMST", Gmst(0x200, "fCombatDistance", 141f)).Build()));
        var r = bad.Ask("no-start");
        Assert.True(Lines(r).Count > 0, "names the plugin: " + Rules(r));
        Assert.True(r["found"]!.AsArray().Count > 0, "a missing master is a proof: " + Rules(r));
        // the rule's findings carry the numbers of the start check, not its own name
        SeenShown.Add("no-start/start-check");
        using var good = new List().Mod("Patch", 0, "1", ("Needs.esp", Patch("GMST", Gmst(0x200, "fCombatDistance", 141f))));
        r = good.Ask("no-start");
        Assert.Equal(0, Lines(r).Count, "nothing about it: " + string.Join(" ", Lines(r).Select(f => f.ToJsonString())));
        var healthy = WontStartTests.NoStartOfAHealthyList();
        Assert.True(healthy.Fine.Any(f => f.Rule == "start-check") && healthy.Found.Count == 0, "a healthy list is fine");
        SeenFine.Add("no-start/start-check");
    }

    [Test]
    public static void A_key_list_of_another_game_version_is_possible()
    {
        const string rel = "interface/controls/pc/controlmap.txt";
        byte[] Keys(int blocks) => B("// a comment\r\n" + string.Concat(Enumerable.Range(0, blocks).Select(i => $"Key{i}\t0x1\t0xff\r\nMore{i}\t0x2\r\n\r\n")));
        foreach (var symptom in new[] { "no-start", "keys-wrong" })
            Assert.Contains("17", Case(symptom, "key-list-version", "Keys", "controlmap.txt", l => l.Mod("Keys", 0, "1", (rel, Keys(17))), l => l.Mod("Keys", 0, "1", (rel, Keys(18)))), "how many blocks");
        NotThere("keys-wrong", "key-list-version", l => l.Mod("Keys", 0, "1", (rel, Keys(9))));
    }

    [Test]
    public static void Loading_without_an_end()
    {
        byte[] Npcs(bool master) => Flag(Patch("GMST", Gmst(0x01000800, "fMine", 1)), (byte)(master ? 1 : 0));
        Case("endless-loading", "npcs-3d-master", "People", "3DNPC.esp", l => l.Mod("People", 0, "1", ("3DNPC.esp", Npcs(true))), l => l.Mod("People", 0, "1", ("3DNPC.esp", Npcs(false))));
        NotThere("endless-loading", "npcs-3d-master", l => l.Mod("People", 0, "1", ("3DNPC.esp", Npcs(true))).Mod("Its fix", 131848));
        Ini("endless-loading", "load-wait", GameIniFile, "Papyrus", "fPostLoadUpdateTimeMS=60000", "fPostLoadUpdateTimeMS=2000");
    }

    [Test]
    public static void A_save_made_with_a_plugin_that_is_gone()
    {
        void Save(List l, byte[] save) => l.Text("profiles/Test/settings.ini", "[General]\nLocalSettings=true\nLocalSaves=true\n").Bytes("profiles/Test/saves/one.ess", save);
        void Mine(List l) => l.Mod("Mine", 0, "1", ("Mine.esp", Patch("GMST", Gmst(0x01000800, "fMine", 1))));
        Assert.Contains("Lost.esp", Case("save-not-loading", "save-plugins", "Your newest save", "one.ess",
            l => { Mine(l); Save(l, EslifierTests.Ess(1, ["Skyrim.esm", "Mine.esp", "Lost.esp"], [])); },
            l => { Mine(l); Save(l, EslifierTests.Ess(1, ["Skyrim.esm", "Mine.esp"], [])); }), "which plugin");
        NotLooked("save-not-loading", "save-plugins", l => Save(l, EslifierTests.Ess(1, ["Skyrim.esm"], [])[..60])); // a save Concord cannot read is not a broken one
        using var none = new List().Text("profiles/Test/settings.ini", "[General]\nLocalSettings=true\nLocalSaves=true\n");
        var r = none.Ask("save-not-loading");
        Assert.True(Hit(r, "unchecked", "save-plugins") != null && Hit(r, "fine", "save-plugins") == null, "no save, no answer: " + Rules(r));
    }

    [Test]
    public static void The_limit_of_open_files()
    {
        Case("save-not-loading", "files-limit", "Your list", "enginefixes.dll", _ => { }, l => l.Mod("Fixes", 0, "1", ("SKSE/Plugins/EngineFixes.dll", Dll(true))));
        Silent("save-not-loading", "files-limit", l => l.Mod("Fixes", 0, "1", ("SKSE/Plugins/EngineFixes.dll", Dll(false)))); // there, but the game refuses it
        const string toml = "SKSE/Plugins/EngineFixes.toml";
        // its version 7 has new names for the settings
        ModIni("save-not-loading", "files-limit-off", "EngineFixes.dll", toml, "[Patches]\nbMaxStdIO = false # off\n", "[Patches]\nbMaxStdIO = true\n", "7.0.1", "6.2.0");
        ModIni("save-not-loading", "files-limit-old", "EngineFixes.dll", toml, "[Patches]\nMaxStdio = -1\n", "[Patches]\nMaxStdio = 8192\n", "6.2.0", "7.0.1");
        ModIni("no-achievements", "achievements-off", "EngineFixes.dll", toml, "[Patches]\nbEnableAchievementsWithMods = false\n", "[Patches]\nbEnableAchievementsWithMods = true\n", "7.0.1", "6.2.0");
        ModIni("no-achievements", "achievements-off-old", "EngineFixes.dll", toml, "[Patches]\nEnableAchievementsWithMods = false\n", "[Patches]\nEnableAchievementsWithMods = true\n", "6.2.0", "7.0.1");
        foreach (var other in new[] { 245, 192203 }) // another mod already brings them back
            NotThere("no-achievements", "achievements-off", l => l.Mod("Fixes", 0, "1", ("SKSE/Plugins/EngineFixes.dll", Dll(true, "7.0.1")), (toml, B("[Patches]\nbEnableAchievementsWithMods = false\n"))).Mod("The other way", other));
        Refused("save-not-loading", "engine-fixes-refused", "EngineFixes.dll");
        Refused("no-achievements", "engine-fixes-refused", "EngineFixes.dll");
    }

    // ---------------------------------------------------------------- looks

    [Test]
    public static void Missing_textures_and_meshes()
    {
        var pot = ("Pots.esp", Used("STAT", Model("STAT", 0x01000800, "MyPot", @"x\pot.nif")));
        var mesh = ("meshes/x/pot.nif", XfixTests.Nif(@"textures\x\pot.dds", @"textures\x\pot_n.dds"));
        // a missing normal map (pot_n) says nothing about purple
        Assert.Contains("pot.dds", Case("purple", "textures-missing", "Pots", "Pots.esp",
            l => l.Mod("Pots", 0, "1", pot, mesh, ("textures/x/pot_n.dds", Any)), l => l.Mod("Pots", 0, "1", pot, mesh, ("textures/x/pot.dds", Any))), "the texture");
        Assert.Contains("pot.nif", Case("red-mark", "meshes-missing", "Pots", "Pots.esp", l => l.Mod("Pots", 0, "1", pot), l => l.Mod("Pots", 0, "1", pot, mesh)), "the mesh");
        var robe = ("Robe.esp", Used("ARMA", Model("ARMA", 0x01000800, "MyRobeAA", @"x\robe_1.nif", "MOD2")));
        Case("invisible-parts", "armour-missing", "Robe", "Robe.esp", l => l.Mod("Robe", 0, "1", robe), l => l.Mod("Robe", 0, "1", robe, ("meshes/x/robe_1.nif", Any)));
        var hair = ("Hair.esp", Used("HDPT", Model("HDPT", 0x01000800, "MyHair", @"x\hair.nif")));
        Case("invisible-parts", "head-parts-missing", "Hair", "Hair.esp", l => l.Mod("Hair", 0, "1", hair), l => l.Mod("Hair", 0, "1", hair, ("meshes/x/hair.nif", Any)));
    }

    [Test]
    public static void Missing_files_that_say_nothing()
    {
        var pot = Model("STAT", 0x01000800, "MyPot", @"x\pot.nif");
        var mesh = ("meshes/x/pot.nif", XfixTests.Nif(@"textures\x\pot.dds"));
        // no place, list or person has this pot: nobody sees it
        NotThere("red-mark", "meshes-missing", l => l.Mod("Pots", 0, "1", ("Pots.esp", Patch("STAT", pot))));
        NotThere("purple", "textures-missing", l => l.Mod("Pots", 0, "1", ("Pots.esp", Patch("STAT", pot)), mesh));
        // the record gives the mesh other textures
        var swapped = EspBuilder.Record("STAT", 0x01000800, EspBuilder.Cat(Edid("MyPot"), EspBuilder.Sub("MODL", EspBuilder.Z(@"x\pot.nif")), EspBuilder.Sub("MODS", new byte[4])));
        NotThere("purple", "textures-missing", l => l.Mod("Pots", 0, "1", ("Pots.esp", Used("STAT", swapped)), mesh));
        // the game's own record names the same missing file
        void Game(List l, uint id) => l.Bytes("game/Data/Skyrim.esm", new EspBuilder().Top("STAT", Model("STAT", 0x700, "GamePot", @"x\pot.nif")).Build()).Mod("Pots", 0, "1", ("Pots.esp",
            new EspBuilder().Master("Skyrim.esm").Top("STAT", Model("STAT", id, "GamePot", @"x\pot.nif")).Top("FLST", EspBuilder.Record("FLST", 0x01000900, EspBuilder.Sub("LNAM", EspBuilder.U32(id)))).Build()));
        Case("red-mark", "meshes-missing", "Pots", "Pots.esp", l => Game(l, 0x01000800), l => Game(l, 0x700));
        // a mesh Concord cannot read may lack anything
        using var damaged = new List().Mod("Pots", 0, "1", ("Pots.esp", Used("STAT", pot)), ("meshes/x/pot.nif", B("not a mesh")));
        var r = damaged.Ask("purple");
        Assert.True(!Fine(r, "textures-missing") && Hit(r, "possible", "textures-missing") == null, "a damaged mesh: " + Rules(r));
    }

    [Test]
    public static void Armour_that_is_missing_for_one_body_weight()
    {
        // DNAM: priority of men and women, then their weight slider (2 = on)
        void Robe(List l, byte men, params (string, byte[])[] files) => l.Mod("Robe", 0, "1", [("Robe.esp", Used("ARMA", EspBuilder.Record("ARMA", 0x01000800,
            EspBuilder.Cat(Edid("MyRobeAA"), EspBuilder.Sub("DNAM", [0, 0, men, 0, 0, 0, 0, 0, 0, 0, 0, 0]), EspBuilder.Sub("MOD2", EspBuilder.Z(@"x\robe_1.nif")))))), .. files]);
        var heavy = ("meshes/x/robe_1.nif", Any);
        Assert.Contains("robe_0.nif", Case("invisible-parts", "armour-missing", "Robe", "Robe.esp", l => Robe(l, 2, heavy), l => Robe(l, 2, heavy, ("meshes/x/robe_0.nif", Any))), "the other file");
        NotThere("invisible-parts", "armour-missing", l => Robe(l, 0, heavy)); // no slider: one file is enough
    }

    [Test]
    public static void Archives_the_game_does_not_open()
    {
        void Archive(List l, byte version)
        {
            l.Mod("Packed", 0, "1", ("Packed.esp", Patch("GMST", Gmst(0x01000800, "fMine", 1))));
            var file = Path.Combine(l.Root, "mods", "Packed", "Packed.bsa");
            DarkFaceTests.WriteBsa(file, [("textures/x/a.dds", "x")]);
            var b = File.ReadAllBytes(file);
            b[4] = version;
            File.WriteAllBytes(TestSupport.Fence.Own(l.Root, file), b);
        }
        foreach (var symptom in new[] { "purple", "red-mark", "invisible-parts" }) Case(symptom, "archive-old", "Packed", "Packed.bsa", l => Archive(l, 104), l => Archive(l, 105));
        Case("purple", "archive-old", "Packed", "Packed.bsa", l => Archive(l, 103), l => Archive(l, 105));
        // what lies in such an archive counts as there, so nothing can be called complete
        foreach (var (symptom, rule) in new[] { ("purple", "textures-missing"), ("red-mark", "meshes-missing"), ("invisible-parts", "armour-missing") }) NotLooked(symptom, rule, l => Archive(l, 104));
        Idle("purple", "texture-archive-idle", "textures/x/a.dds");
        Idle("red-mark", "mesh-archive-idle", "meshes/x/a.nif");
        Idle("invisible-parts", "mesh-archive-idle", "meshes/x/a.nif");
        Idle("dark-face", "face-archive-idle", "meshes/actors/character/facegendata/facegeom/skyrim.esm/00013bbf.nif");
        Idle("no-sound", "sound-archive-idle", "sound/fx/a.wav");
        Idle("no-voices", "voice-archive-idle", "sound/voice/mine.esp/femalenord/a.fuz");
    }

    [Test]
    public static void Archives_and_the_games_own_list()
    {
        foreach (var (symptom, archive) in new[] { ("purple", "Skyrim - Textures5.bsa"), ("red-mark", "Skyrim - Meshes1.bsa") })
        {
            void Listed(List l, string list)
            {
                DarkFaceTests.WriteBsa(Path.Combine(l.Root, "game", "Data", archive), [("textures/x/a.dds", "x")]);
                l.Text(GameIniFile, $"[Archive]\nsResourceArchiveList=Skyrim - Misc.bsa\nsResourceArchiveList2={list}\n");
            }
            Assert.Contains(archive, Case(symptom, "game-archive-unlisted", "Your profile", "skyrim.ini", l => Listed(l, "Skyrim - Animations.bsa"), l => Listed(l, "Skyrim - Animations.bsa, " + archive)), "which archive");
            Assert.Contains("sResourceArchiveList2", Case(symptom, "game-archive-unlisted", "Your profile", "skyrim.ini", l => Listed(l, "Skyrim - Animations.bsa"), l => Listed(l, "Skyrim - Animations.bsa, " + archive)), "which line");
        }
        void Names(List l, string archive, bool there = false)
        {
            if (there) DarkFaceTests.WriteBsa(Path.Combine(l.Root, "game", "Data", archive), [("sound/fx/a.wav", "x")]);
            l.Text(GameIniFile, $"[Archive]\nsResourceArchiveList=Skyrim - Animations.bsa, {archive}\n");
        }
        Assert.Contains("Skyrim - Sounds.bsa", Case("no-sound", "sound-archive", "Your profile", "skyrim.ini", l => Names(l, "Skyrim - Sounds.bsa"), l => Names(l, "Skyrim - Sounds.bsa", true)), "which archive");
        Case("no-voices", "voice-archive", "Your profile", "skyrim.ini", l => Names(l, "Skyrim - Voices_en0.bsa"), l => Names(l, "Skyrim - Voices_en0.bsa", true));
    }

    [Test]
    public static void Dark_faces_and_necks()
    {
        const string mesh = Body + "facegendata/facegeom/skyrim.esm/00013bbf.nif";
        void Face(List l, string shape) => l.Mod("People", 0, "1", ("People.esp", DarkFaceTests.FacePlugin("Skyrim.esm", ["MyHair"], "00013BBF")), (mesh, Encoding.ASCII.GetBytes(DarkFaceTests.Head("x", shape))));
        Assert.Contains("People.esp", Case("dark-face", "face-files", "People", "00013bbf.nif", l => Face(l, "OtherHair"), l => Face(l, "MyHair")), "whose record wins");
        NotThere("dark-face", "face-files", l => { Face(l, "OtherHair"); l.Mod("Its fix", 42441); });
        // the game's own face file, and a mod that gives the person other hair
        void Own(List l, string shape)
        {
            l.Mod("People", 0, "1", ("People.esp", DarkFaceTests.FacePlugin("Skyrim.esm", ["MyHair"], "00013BBF")));
            DarkFaceTests.WriteBsa(Path.Combine(l.Root, "game", "Data", "Skyrim - Meshes1.bsa"), [(mesh, DarkFaceTests.Head("x", shape))]);
        }
        Case("dark-face", "face-files", "The game's Data folder", "00013bbf.nif", l => Own(l, "OtherHair"), l => Own(l, "MyHair"));
        foreach (var (rule, sex) in new[] { ("skin-mixed-female", "female"), ("skin-mixed-male", "male") })
        {
            string head = $"textures/actors/character/{sex}/{sex}head_msn.dds", body = $"textures/actors/character/{sex}/{sex}body_1_msn.dds";
            Case("neck-seam", rule, "Skin A", $"{sex}head_msn.dds", l => l.Mod("Skin A", 0, "1", (head, Any)).Mod("Skin B", 0, "1", (body, Any)), l => l.Mod("Skin A", 0, "1", (head, Any), (body, Any)));
        }
    }

    [Test]
    public static void Bodies_that_do_not_move_right()
    {
        (string, byte[]) patch = ("Nemesis_Engine/mod/jump/info.ini", B("name=Jumps\nauthor=x\n"));
        (string, byte[])[] output = [(AnimData, B(Data(20, 20, 8))), (Master, B("p"))];
        Case("t-pose", "engine-missing", "Jumps", "info.ini", l => l.Mod("Jumps", 0, "1", patch), l => l.Mod("Jumps", 0, "1", patch).Mod("Output", 0, "1", output));
        (string, byte[]) fnis = (Body + "animations/Dances/FNIS_Dances_List.txt", B("b a a.hkx"));
        Case("t-pose", "fnis-missing", "Dances", "fnis_dances_list.txt", l => l.Mod("Dances", 0, "1", fnis), l => l.Mod("Dances", 0, "1", fnis).Mod("Output", 0, "1", output));
        (string, byte[]) Seen(string code) => ("Pandora_Engine/ActiveMods.json", B($$"""[{"code":"{{code}}","active":false,"priority":1}]"""));
        // a patch the player left out on purpose is no fault here
        Case("t-pose", "engine-patches", "Jumps", "info.ini", l => l.Mod("Jumps", 0, "1", patch).Mod("Output", 0, "1", [.. output, Seen("other")]),
            l => l.Mod("Jumps", 0, "1", patch).Mod("Output", 0, "1", [.. output, Seen("jump")]));
        Case("t-pose", "engine-mixed", "Nemesis", "0_master.hkx", l => l.Mod("Pandora", 0, "1", output).Mod("Nemesis", 0, "1", output[1]), l => l.Mod("Pandora", 0, "1", output));
        Case("t-pose", "old-animations", "Idles", "idle.hkx", l => l.Mod("Idles", 0, "1", (Body + "animations/idle.hkx", Hkx(4))), l => l.Mod("Idles", 0, "1", (Body + "animations/idle.hkx", Hkx(8))));
        NotThere("t-pose", "old-animations", l => l.Mod("Idles", 0, "1", (Body + "animations/idle.hkx", Hkx(4))).Mod("Its fix", 168903));
        const string skeleton = Body + "character assets/skeleton.nif";
        void Two(List l, bool first)
        {
            if (first) l.Mod("Big Skeleton", 1988, "1", (skeleton, Any));
            l.Mod("Other", 0, "1", (skeleton, Any));
            if (!first) l.Mod("Big Skeleton", 1988, "1", (skeleton, Any));
        }
        Assert.Contains("Big Skeleton", Case("weapon-place", "skeleton-covered", "Other", "skeleton.nif", l => Two(l, true), l => Two(l, false)), "whose file is covered");
        NotThere("weapon-place", "skeleton-covered", l => l.Mod("Other", 0, "1", (skeleton, Any)));
        Case("weapon-place", "sheath-skeleton", "Sheaths", "meta.ini", l => l.Mod("Sheaths", 50049), l => l.Mod("Sheaths", 50049).Mod("Big Skeleton", 1988));
        // the other mod with these places has them from its version 1.7.2 on
        Case("weapon-place", "sheath-skeleton", "Sheaths", "meta.ini", l => l.Mod("Sheaths", 50049).Mod("Displays", 62001, "1.7.1"), l => l.Mod("Sheaths", 50049).Mod("Displays", 62001, "1.7.2"));
    }

    [Test]
    public static void Cloth_and_hair_that_stand_still()
    {
        (string, byte[]) settings = ("SKSE/Plugins/hdtSkinnedMeshConfigs/robe.xml", B("<system/>"));
        Case("smp-still", "smp-missing", "Robe", "robe.xml", l => l.Mod("Robe", 0, "1", settings), l => l.Mod("Robe", 0, "1", settings).Mod("SMP", 0, "1", ("SKSE/Plugins/hdtSMP64.dll", Dll(true))));
        Silent("smp-still", "smp-missing", l => l.Mod("Robe", 0, "1", settings).Mod("SMP", 0, "1", ("SKSE/Plugins/hdtSMP64.dll", Dll(false))));
        NotThere("smp-still", "smp-missing", l => l.Mod("Other", 0, "1", ("textures/a.dds", Any)));
        Refused("smp-still", "smp-refused", "hdtSMP64.dll");
        Case("smp-still", "smp-two", "Old SMP", "meta.ini", l => l.Mod("SMP", 57339, "1", ("a.dds", Any)).Mod("Old SMP", 30872, "1", ("b.dds", Any)), l => l.Mod("SMP", 57339, "1", ("a.dds", Any)));
    }

    [Test]
    public static void No_grass()
    {
        (string, byte[])[] Cache(string only, string use = "true", string more = "") =>
            [("SKSE/Plugins/GrassControl.dll", Dll(true)), ("SKSE/Plugins/GrassControl.ini", B($"[GrassConfig]\nUse-grass-cache = {use}\nOnly-load-from-cache = {only}\n{more}"))];
        Case("no-grass", "grass-cache", "Grass", "grasscontrol.ini", l => l.Mod("Grass", 0, "1", Cache("True")), l => l.Mod("Grass", 0, "1", Cache("True")).Mod("Cache", 0, "1", ("Grass/Tamrielx0001y0001.cgid", Any)));
        NotThere("no-grass", "grass-cache", l => l.Mod("Grass", 0, "1", Cache("false")));
        NotThere("no-grass", "grass-cache", l => l.Mod("Grass", 0, "1", Cache("true", "false")));
        NotThere("no-grass", "grass-cache", l => l.Mod("Grass", 0, "1", Cache("true")[1])); // the settings of a mod that is gone
        // three other ways the grass gets into the game
        Silent("no-grass", "grass-cache", l => l.Text("game/PrecacheGrass.txt", "").Mod("Grass", 0, "1", Cache("true")));
        foreach (var way in new[] { "Updating-Cache", "Load-from-BSA" }) Silent("no-grass", "grass-cache", l => l.Mod("Grass", 0, "1", Cache("true", "true", way + " = true\n")));
        Ini("no-grass", "grass-off", GameIniFile, "Grass", "bAllowCreateGrass=0", "bAllowCreateGrass=1");
        NotThere("no-grass", "grass-off", l => l.Text(GameIniFile, "[Grass]\nbAllowCreateGrass=0\n").Mod("Grass", 0, "1", ("SKSE/Plugins/GrassControl.dll", Dll(true))));
    }

    [Test]
    public static void Two_mods_for_one_job()
    {
        foreach (var (symptom, rule, a, b) in new[] { ("sky-water", "two-weathers", 12125, 24791), ("sky-water", "two-waters", 37061, 22962), ("follower-trouble", "two-frameworks", 55653, 6656),
                     ("scripts-late", "papyrus-two", 202134, 77779), ("scripts-late", "papyrus-recursion", 202134, 76867) })
        {
            var (one, two) = (("textures/one.dds", Any), ("textures/two.dds", Any));
            Case(symptom, rule, "One", "meta.ini", l => l.Mod("One", a, "1", one).Mod("Two", b, "1", two), l => l.Mod("One", a, "1", one));
            NotThere(symptom, rule, l => l.Mod("Two", b, "1", two));
            // a mod that is on and does nothing: another one covers all it has, or its plugin is off (only .esp go into the made-up list)
            NotThere(symptom, rule, l => l.Mod("One", a, "1", one).Mod("Two", b, "1", two).Mod("Over it", 0, "1", two));
            NotThere(symptom, rule, l => l.Mod("One", a, "1", one).Mod("Two", b, "1", two, ("Two.esl", Patch("GMST", Gmst(0x01000800, "fMine", 1)))));
        }
        NotThere("sky-water", "two-waters", l => l.Mod("One", 2182, "1", ("textures/one.dds", Any)).Mod("Two", 22962, "1", ("textures/two.dds", Any))); // these two may be used together
    }

    // ---------------------------------------------------------------- people, quests, sound, text

    [Test]
    public static void Follower_scripts_of_another_mod()
    {
        const string rel = "scripts/dialoguefollowerscript.pex";
        Case("follower-trouble", "follower-scripts", "Other", "dialoguefollowerscript.pex", l => l.Mod("Followers+", 6656, "1", (rel, Any)).Mod("Other", 0, "1", (rel, Any)),
            l => l.Mod("Other", 0, "1", (rel, Any)).Mod("Followers+", 6656, "1", (rel, Any)));
    }

    [Test]
    public static void Dialogue_of_a_quest_that_is_not_in_the_seq_file()
    {
        byte[] Quest(byte flags) => new EspBuilder().Master("Skyrim.esm")
            .Top("QUST", EspBuilder.Record("QUST", 0x01000800, EspBuilder.Cat(Edid("MyTalk"), EspBuilder.Sub("DNAM", [flags, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]))))
            .Top("DIAL", EspBuilder.Record("DIAL", 0x01000801, EspBuilder.Cat(Edid("MyTopic"), EspBuilder.Sub("QNAM", EspBuilder.U32(0x01000800))))).Build();
        Assert.Contains("MyTalk", Case("mod-dialogue-missing", "seq-missing", "Talk", "Talk.esp", l => l.Mod("Talk", 0, "1", ("Talk.esp", Quest(1))),
            l => l.Mod("Talk", 0, "1", ("Talk.esp", Quest(1)), ("SEQ/Talk.seq", EspBuilder.U32(0x01000800)))), "which quest");
        NotThere("mod-dialogue-missing", "seq-missing", l => l.Mod("Talk", 0, "1", ("Talk.esp", Quest(0)))); // does not start by itself
        using var other = new List().Mod("Talk", 0, "1", ("Talk.esp", Quest(1)), ("SEQ/Talk.seq", EspBuilder.U32(0x01000900)));
        Shown(other.Ask("mod-dialogue-missing"), "possible", "seq-missing", "Talk", "Talk.esp"); // a list that forgot it
    }

    [Test]
    public static void Volumes_at_zero()
    {
        foreach (var symptom in new[] { "no-sound", "no-voices" }) Ini(symptom, "volume-all", Prefs, "AudioMenu", "fAudioMasterVolume=0.0000", "fAudioMasterVolume=0.5000", "found");
        foreach (var (symptom, rule, sound, group) in new[] { ("no-sound", "volume-effects", 94881, "possible"), ("no-sound", "volume-steps", 1007612, "possible"),
                     ("no-sound", "volume-music", 466532, "possible"), ("no-voices", "volume-voice", 554685, "found") })
        {
            Ini(symptom, rule, Prefs, "AudioMenu", $"fVal4=1.0000\nuID3={sound}\nfVal3=0.0000", $"fVal4=0.0000\nuID3={sound}\nfVal3=1.0000", group);
            NotThere(symptom, rule, l => l.Text(Prefs, "[AudioMenu]\nuID3=12\nfVal3=0.0000\n"));
        }
        using var none = new List();
        var r = none.Ask("no-sound");
        Assert.True(Hit(r, "unchecked", "volume-all") != null && Hit(r, "fine", "volume-all") == null, "no skyrimprefs.ini, no answer: " + Rules(r));
    }

    [Test]
    public static void Lines_that_rush_by()
    {
        const string dll = "SKSE/Plugins/Fuz Ro D'oh.dll";
        Case("dialogue-too-fast", "silent-voice", "Your list", "fuz ro d'oh.dll", _ => { }, l => l.Mod("Silent", 0, "1", (dll, Dll(true))));
        Silent("dialogue-too-fast", "silent-voice", l => l.Mod("Silent", 0, "1", (dll, Dll(false))));
        Refused("dialogue-too-fast", "silent-voice-refused", "Fuz Ro D'oh.dll");
        Ini("dialogue-too-fast", "subtitles-off", Prefs, "Interface", "bDialogueSubtitles=0", "bDialogueSubtitles=1");
    }

    [Test]
    public static void Texts_that_are_missing()
    {
        byte[] wide = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("$A\tB\r\n")];
        void Menu(List l, byte[] text, string language = "ENGLISH") => l.Mod("Menu", 0, "1", ("Menu.esp", Patch("GMST", Gmst(0x01000800, "fMine", 1))), ("interface/translations/Menu_english.txt", text))
            .Text(GameIniFile, $"[General]\nsLanguage={language}\n");
        Case("dollar-words", "menu-texts", "Menu", "menu_english.txt", l => Menu(l, B("$A\tB\r\n")), l => Menu(l, wide));
        Assert.Contains("german", Case("dollar-words", "menu-texts", "Menu", "menu_english.txt", l => Menu(l, wide, "GERMAN"),
            l => { Menu(l, wide, "GERMAN"); l.Mod("Its texts", 0, "1", ("interface/translations/menu_german.txt", wide)); }), "the language");
        NotThere("dollar-words", "menu-texts", l => { Menu(l, wide, "GERMAN"); l.Mod("Its fix", 22603); });
        var plugin = ("Texts.esp", Flag(Patch("GMST", Gmst(0x01000800, "fMine", 1)), 0x80));
        Case("lookup-failed", "plugin-texts", "Texts", "Texts.esp", l => l.Mod("Texts", 0, "1", plugin), l => l.Mod("Texts", 0, "1", plugin, ("strings/Texts_english.strings", Any)));
        // without the game's language Concord cannot say which file is missing
        NotLooked("dollar-words", "menu-texts", l => { Menu(l, wide); l.Text(GameIniFile, "[General]\n"); });
        NotLooked("lookup-failed", "plugin-texts", l => l.Text(GameIniFile, "[General]\n").Mod("Texts", 0, "1", plugin));
        NotThere("lookup-failed", "plugin-texts", l => l.Mod("Texts", 0, "1", ("Texts.esp", Patch("GMST", Gmst(0x01000800, "fMine", 1)))));
    }

    // ---------------------------------------------------------------- menus, keys, speed

    [Test]
    public static void Mod_menus_that_are_missing()
    {
        var plain = Patch("GMST", Gmst(0x01000800, "fMine", 1));
        Case("mod-menu-missing", "skyui", "Your list", "SkyUI_SE.esp", _ => { }, l => l.Mod("SkyUI", 0, "1", ("SkyUI_SE.esp", plain)));
        (string, byte[])[] menu = [("Mine.esp", plain), ("MCM/Config/Mine/config.json", B("{}"))];
        Case("mod-menu-missing", "mcm-helper", "Mine", "config.json", l => l.Mod("Mine", 0, "1", menu), l => l.Mod("Mine", 0, "1", menu).Mod("Helper", 0, "1", ("SKSE/Plugins/MCMHelper.dll", Dll(true))));
        NotThere("mod-menu-missing", "mcm-helper", l => l.Mod("Mine", 0, "1", menu[1])); // its plugin is not there: no menu is expected
        Refused("mod-menu-missing", "mcm-helper-refused", "MCMHelper.dll");
        void Menus(List l, int count) => l.Mod("Many", 0, "1", ("Many.esp", Patch("QUST", [.. Enumerable.Range(0, count).Select(i => EspBuilder.Record("QUST", 0x01000800u + (uint)i,
                EspBuilder.Cat(Edid("Menu" + i), ClashLab.Vmad([], ClashLab.Script("MyMenu", 0)))))])),
            ("scripts/MyMenu.pex", Pex("MyMenu", "MyBase")), ("scripts/MyBase.pex", Pex("MyBase", "SKI_ConfigBase")));
        Assert.Contains("129", Case("mod-menu-missing", "menu-limit", "Your list", "1 plugin", l => Menus(l, 129), l => Menus(l, 128)), "how many");
        NotThere("mod-menu-missing", "menu-limit", l => { Menus(l, 129); l.Mod("Its fix", 180186); });
    }

    [Test]
    public static void Keys_controllers_and_mice()
    {
        (string, byte[]) keys = ("interface/controls/pc/controlmap.txt", B("Forward\t0x11\n"));
        Assert.Contains("ControlMap_Custom.txt", Case("keys-wrong", "own-keys", "Keys", "controlmap.txt", l => l.Text("game/ControlMap_Custom.txt", "x").Mod("Keys", 0, "1", keys), l => l.Mod("Keys", 0, "1", keys)), "the file that covers it");
        NotThere("keys-wrong", "own-keys", l => l.Text("game/ControlMap_Custom.txt", "x"));
        Ini("controller-dead", "controller-off", Prefs, "MAIN", "bGamepadEnable=0", "bGamepadEnable=1", "found");
        Ini("mouse-dead", "controller-on", Prefs, "MAIN", "bGamepadEnable=1", "bGamepadEnable=0");
        NotThere("mouse-dead", "controller-on", l => l.Text(Prefs, "[MAIN]\nbGamepadEnable=1\n").Mod("Switch", 54309));
        Case("no-achievements", "achievements-mod", "Your list", "enginefixes.dll", _ => { }, l => l.Mod("Fixes", 0, "1", ("SKSE/Plugins/EngineFixes.dll", Dll(true))));
        NotThere("no-achievements", "achievements-mod", l => l.Mod("The other way", 192203));
    }

    [Test]
    public static void Settings_that_cost_speed()
    {
        Ini("stutter", "grids", GameIniFile, "General", "uGridsToLoad=7", "uGridsToLoad=5");
        Ini("stutter", "script-log", GameIniFile, "Papyrus", "bEnableLogging=1", "bEnableLogging=0");
        Ini("stutter", "script-profiling", GameIniFile, "Papyrus", "bEnableProfiling=1", "bEnableProfiling=0");
        Ini("scripts-late", "script-time", GameIniFile, "Papyrus", "fUpdateBudgetMS=0.2", "fUpdateBudgetMS=1.2");
        Ini("scripts-late", "script-memory", GameIniFile, "Papyrus", "iMaxAllocatedMemoryBytes=2147483647", "iMaxAllocatedMemoryBytes=153600");
        Ini("physics-wild", "fps-open", Prefs, "Display", "bLockFramerate=0", "bLockFramerate=1");
        NotThere("physics-wild", "fps-open", l => l.Text(Prefs, "[Display]\nbLockFramerate=0\n").Mod("Tweaks", 0, "1", ("SKSE/Plugins/SSEDisplayTweaks.dll", Dll(true))));
        ModIni("physics-wild", "tweaks-physics-off", "SSEDisplayTweaks.dll", "SKSE/Plugins/SSEDisplayTweaks.ini", "[HAVOK]\nEnabled=false\n", "[HAVOK]\nEnabled=true\n[Other]\nEnabled=false\n");
        // the player's own file wins over the one of the mod
        (string, byte[])[] Tweaks(string mod, string own) =>
            [("SKSE/Plugins/SSEDisplayTweaks.dll", Dll(true)), ("SKSE/Plugins/SSEDisplayTweaks.ini", B($"[HAVOK]\nEnabled={mod}\n")), ("SKSE/Plugins/SSEDisplayTweaks_Custom.ini", B($"[HAVOK]\nEnabled={own}\n"))];
        Case("physics-wild", "tweaks-physics-off", "Settings", "ssedisplaytweaks_custom.ini", l => l.Mod("Settings", 0, "1", Tweaks("true", "false")), l => l.Mod("Settings", 0, "1", Tweaks("false", "true")));
        NotThere("physics-wild", "tweaks-physics-off", l => l.Mod("Settings", 0, "1", Tweaks("false", "false")).Mod("Its fix", 18160));
        Refused("physics-wild", "tweaks-refused", "SSEDisplayTweaks.dll");
    }

    // ---------------------------------------------------------------- the table

    /// <summary>What players type, and the symptom that has to be among those Concord offers.</summary>
    [Test]
    public static void Every_symptom_is_found_by_the_words_players_use()
    {
        var all = Symptoms.Load();
        (string Words, string Id)[] asked =
        [
            ("skyrim wont start", "no-start"), ("infinite loading screen", "endless-loading"), ("cant load my save", "save-not-loading"), ("everything is purple", "purple"),
            ("red exclamation mark", "red-mark"), ("invisible armor", "invisible-parts"), ("black face bug", "dark-face"), ("neck seam", "neck-seam"), ("t pose", "t-pose"),
            ("weapons floating", "weapon-place"), ("hair physics not working", "smp-still"), ("no grass", "no-grass"), ("two weather mods", "sky-water"), ("followers dont follow me", "follower-trouble"),
            ("dialogue option missing", "mod-dialogue-missing"), ("no sound", "no-sound"), ("npcs dont talk", "no-voices"), ("subtitles too fast", "dialogue-too-fast"),
            ("dollar signs in menu", "dollar-words"), ("lookup failed", "lookup-failed"), ("mcm not showing", "mod-menu-missing"), ("hotkeys not working", "keys-wrong"),
            ("controller not working", "controller-dead"), ("mouse not working", "mouse-dead"), ("achievements disabled", "no-achievements"), ("stuttering", "stutter"),
            ("script lag", "scripts-late"), ("physics going crazy", "physics-wild"),
            ("too dark", "sky-water"), ("naked npcs", "invisible-parts"), ("lydia wont follow me", "follower-trouble"), ("keeps crashing", "no-start"), ("red exclamation point", "red-mark"),
            ("no cursor", "mouse-dead"), ("mcm not loading", "mod-menu-missing"), ("names blank", "lookup-failed"), ("npc talks too fast", "dialogue-too-fast"),
            ("no sound when hitting", "no-sound"), ("purple sky", "purple"), ("enemies just stand there", "npc-no-attack"), ("enemies ignore me", "npc-no-attack"),
        ];
        var missed = asked.Where(a => !Symptoms.Fitting(all, a.Words).Any(s => s.Id == a.Id)).Select(a => $"'{a.Words}' offers [{string.Join(", ", Symptoms.Fitting(all, a.Words).Select(s => s.Id))}], not {a.Id}").ToList();
        Assert.Equal("", string.Join("; ", missed), "the words");
        Assert.Equal(all.Count, asked.Select(a => a.Id).Append("npc-no-attack").Distinct().Count(), "every symptom of the table is asked for");
    }

    /// <summary>Five made-up beginners who type what they see, in their own words. The right symptom has to come first, and never more
    /// than three when no symptom fits every word. The same list is asked of the window's own search in pages.test.js.</summary>
    [Test]
    public static void A_beginners_own_sentence_leads_to_the_right_symptom()
    {
        var all = Symptoms.Load();
        (string Words, string Ids)[] asked =
        [
            ("my lydia is standing there and bandits kill me and she does nothing", "follower-trouble"),
            ("the bandits just stare at me", "npc-no-attack"),
            ("everyone has a black face", "dark-face"),
            ("whiterun is pink", "purple"),
            ("hair is missing on my npcs", "invisible-parts"),
            ("game crashes while playing", "no-start"),
            ("ctd when fast traveling", "no-start"),
            ("it freezes when i go into a house", "endless-loading stutter"),
            ("stuck on the loading screen with the fog", "endless-loading no-start"),
            ("skyrim closes when i press play", "no-start save-not-loading"),
            ("my cape does not wobble", "smp-still"),
            ("sword is floating behind my back", "weapon-place follower-trouble"),
            ("boobs dont jiggle", "smp-still"),
            ("there is a line between head and body", "neck-seam invisible-parts"),
            ("my armor is see through", "invisible-parts purple neck-seam"),
            ("I hear nothing when people talk", "no-voices"),
            ("skyui settings page is empty", "mod-menu-missing"),
            ("there are weird words with dollar in the menu", "dollar-words"),
            ("E key doesnt open doors", "keys-wrong"),
            ("ps4 pad is not recognized", "controller-dead"),
            ("plates and cups explode when i enter a room", "physics-wild"),
            ("my fps is really bad in riften", "stutter"),
            ("spells take 10 seconds to work", "scripts-late"),
            ("people walk without moving their feet", "t-pose"),
            ("the save says missing content and wont open", "save-not-loading"),
            ("ground is bare no plants", "no-grass"),
            ("cart ride at the start goes crazy", "physics-wild"),
            ("big red ! in the air", "red-mark smp-still"),
            ("water has squares", "sky-water"),
            ("quest marker for the new mod never came", "mod-dialogue-missing red-mark"),
            ("achievement didnt pop", "no-achievements"),
            ("crash", "no-start"),
            ("npc wont fight", "npc-no-attack"),
            ("enemies dont hit me", "npc-no-attack"),
            ("they circle around me but never swing", "npc-no-attack"),
            // a second reader's
            ("skyrim wont open", "no-start"),
            ("game wont open", "no-start"),
            ("skyrim doesnt open", "no-start"),
            ("rain is falling inside houses", "sky-water"),
            ("npcs dont talk, only subtitles", "no-voices"),
            ("serana wont come with me", "follower-trouble physics-wild"),
            ("wolves run at me and then do nothing", "npc-no-attack dialogue-too-fast"),
            ("draugr just walk around me", "t-pose npc-no-attack"),
            ("menu says $SKI_something", "dollar-words"),
            ("mcm wont open", "mod-menu-missing"),
            ("the mod menu doesnt open", "no-start mod-menu-missing"),
            ("game does not open", "no-start"),
            ("weather mod not working", "sky-water"),
        ];
        string Offered(string words) => string.Join(" ", (Symptoms.Fitting(all, words) is { Count: > 0 } fits ? fits : Symptoms.Near(all, words)).Select(s => s.Id));
        Assert.Equal("", string.Join("; ", asked.Where(a => Offered(a.Words) != a.Ids).Select(a => $"'{a.Words}' offers [{Offered(a.Words)}]")), "the sentences");
        foreach (var w in new[] { "", "the and is", "xyzzy", "not npc", "how do i cook soup", "the carriage driver is missing" }) Assert.Equal(0, Symptoms.Near(all, w).Count, "nothing near: " + w);
    }

    /// <summary>A check that takes too long is stopped, says so, and never counts as fine.</summary>
    [Test]
    public static void A_check_that_takes_too_long_is_stopped_and_says_so()
    {
        var limit = Symptoms.Limit;
        using var faces = new List();
        faces.Mod("People", 0, "1", ("People.esp", DarkFaceTests.FacePlugin("Skyrim.esm", ["MyHair"], "00013BBF")),
            (Body + "facegendata/facegeom/skyrim.esm/00013bbf.nif", Encoding.ASCII.GetBytes(DarkFaceTests.Head("x", "OtherHair")))).Mod("Quiet Mod");
        DarkFaceTests.WriteBsa(Path.Combine(faces.Root, "mods", "Quiet Mod", "Quiet.bsa"), [(Body + "facegendata/facegeom/skyrim.esm/00013bc0.nif", "x")]);
        using var two = new List();
        two.Mod("People", 0, "1", ("People.esp", DarkFaceTests.FacePlugin("Skyrim.esm", ["MyHair"], "00013BBF", "00013BC1")),
            (Body + "facegendata/facegeom/skyrim.esm/00013bbf.nif", Encoding.ASCII.GetBytes(DarkFaceTests.Head("x", "OtherHair"))),
            (Body + "facegendata/facegeom/skyrim.esm/00013bc1.nif", Encoding.ASCII.GetBytes(DarkFaceTests.Head("x", "OtherHair")))).Mod("Quiet Mod");
        foreach (var n in new[] { "0", "2" }) DarkFaceTests.WriteBsa(Path.Combine(two.Root, "mods", "Quiet Mod", $"Quiet{n}.bsa"), [(Body + $"facegendata/facegeom/skyrim.esm/00013bc{n}.nif", "x")]);
        using var l = new List().Mod("Race Mod", 0, "1", ("Races.esp", Patch("RACE", Race(0x100, "NordRace", 0))))
            .Mod("Pots", 0, "1", ("Pots.esp", Used("STAT", Model("STAT", 0x01000800, "MyPot", @"x\pot.nif"))), ("meshes/x/pot.nif", XfixTests.Nif(@"textures\x\pot.dds")));
        try
        {
            Symptoms.Limit = TimeSpan.Zero;
            foreach (var (list, symptom, rules) in new[] { (l, "npc-no-attack", new[] { "race-attacks", "combat-style" }), (l, "purple", new[] { "textures-missing" }),
                (faces, "dark-face", new[] { "face-files", "face-archive-idle" }) })
            {
                var r = list.Ask(symptom);
                foreach (var rule in rules)
                {
                    Assert.True(!Fine(r, rule) && Hit(r, "possible", rule) == null, rule + " is not called fine");
                    Assert.Contains("not looked at to the end", Hit(r, "unchecked", rule)?["text"]?.GetValue<string>() ?? "", rule + " says that it was stopped");
                }
            }
        }
        finally { Symptoms.Limit = limit; }
        // reading the heads is one long piece of the face check: it asks before each plugin, not only between two faces
        var asked = 0;
        new FaceHeads(Concord.Core.Vfs.VirtualData.Build(new Concord.Core.Mo2.Instance(faces.Root).Profile("Test")), ["Skyrim.esm", "People.esp"], () => asked++).Need("013BBF:Skyrim.esm");
        Assert.Equal(2, asked, "asked before each plugin");
        Shown(l.Ask(), "possible", "race-attacks", "Race Mod", "Races.esp");
        // what it had seen when it was stopped stays, and is still not called all
        var over = Symptoms.Over;
        foreach (var rule in new[] { "face-files", "face-archive-idle" })
        {
            var kept = false;
            for (var stop = 1; stop < 60 && !kept; stop++)
            {
                var (steps, last) = (0, TimeSpan.MaxValue);
                // the clock begins anew with each rule; every rule gets the same number of steps
                Symptoms.Over = t => { steps = t < last ? 1 : steps + 1; last = t; return steps > stop; };
                try { var r = two.Ask("dark-face"); kept = Hit(r, "possible", rule) != null && (Hit(r, "unchecked", rule)?["text"]?.GetValue<string>() ?? "").Contains("not looked at to the end"); }
                finally { Symptoms.Over = over; }
            }
            Assert.True(kept, rule + " keeps the fault it had found before it was stopped");
        }
        foreach (var rule in new[] { "face-files", "face-archive-idle" }) Assert.True(Hit(faces.Ask("dark-face"), "possible", rule) != null, rule + " is there with time enough");
    }

    /// <summary>A rule without a test is a guess. This runs every other test here and asks which rules they ran: each rule of each
    /// symptom has to speak on a list with its fault and to say "fine" on one without it.</summary>
    [Test]
    public static void Every_rule_of_the_table_is_run_with_and_without_its_fault()
    {
        SeenShown.Clear();
        SeenFine.Clear();
        foreach (var m in typeof(SymptomTests).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.GetCustomAttribute<TestAttribute>() != null && m.Name != nameof(Every_rule_of_the_table_is_run_with_and_without_its_fault)))
            m.Invoke(null, null);
        var all = Symptoms.Load().SelectMany(s => s.Rules.Select(r => $"{s.Id}/{r["id"]}")).ToList();
        Assert.Equal("", string.Join(", ", all.Except(SeenShown)), "never seen to speak");
        Assert.Equal("", string.Join(", ", all.Except(SeenFine)), "never seen to be fine");
    }
}
