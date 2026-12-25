using System.Text;
using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>concord takeout on made-up lists and made-up saves.</summary>
public static class TakeOutTests
{
    // ---------------------------------------------------------------- a made-up save

    /// <summary>Three-byte reference: number i (from 1) of the save's list of ids.</summary>
    private static byte[] At(int i) => [(byte)(i >> 16), (byte)(i >> 8), (byte)i];

    private sealed class MadeSave
    {
        public string[] Plugins = ["Skyrim.esm"], Light = [];
        public uint[] Ids = [];
        public (int Id, byte Type)[] Changes = [];
        public string[] Scripts = [];
        public (int Script, int Id)[] Instances = [];
        /// <summary>Stacks in the middle of running, one frame each, by script number; -1 = one that cannot be read.</summary>
        public int[] Running = [];
        public int[] Queued = [];

        public byte[] Bytes()
        {
            static byte[] Made(Action<BinaryWriter> write)
            {
                var ms = new MemoryStream();
                write(new BinaryWriter(ms));
                return ms.ToArray();
            }
            static void S(BinaryWriter w, string s) { w.Write((ushort)s.Length); w.Write(Encoding.Latin1.GetBytes(s)); }
            var pap = Made(p =>
            {
                p.Write((ushort)6);
                string[] texts = [.. Scripts, "Quest", "OnUpdate", ""];
                ushort quest = (ushort)Scripts.Length, call = (ushort)(quest + 1), none = (ushort)(quest + 2);
                void Null() { p.Write((byte)0); p.Write(0u); }
                p.Write(texts.Length);
                foreach (var t in texts) S(p, t);
                p.Write(Scripts.Length);
                for (var i = 0; i < Scripts.Length; i++) { p.Write((ushort)i); p.Write(quest); p.Write(0u); }
                p.Write(Instances.Length);
                for (var i = 0; i < Instances.Length; i++)
                {
                    p.Write((ulong)(i + 1)); p.Write((ushort)Instances[i].Script); p.Write(0u); p.Write(At(Instances[i].Id)); p.Write((byte)0);
                }
                p.Write(0u); p.Write(0u); p.Write(0u);          // references, arrays, runtime
                p.Write(Running.Length);
                for (var i = 0; i < Running.Length; i++) { p.Write((uint)(i + 1)); p.Write((byte)0); }
                for (var i = 0; i < Instances.Length; i++) { p.Write((ulong)(i + 1)); p.Write((byte)0); p.Write(none); p.Write(0u); p.Write(0u); }
                for (var i = 0; i < Running.Length; i++)
                {
                    p.Write((uint)(i + 1)); p.Write((byte)3); p.Write((byte)2);
                    if (Running[i] < 0) { p.Write((byte)99); continue; }
                    Null(); p.Write((byte)0); p.Write((byte)0); p.Write((byte)0);
                    p.Write(1u);                                // one frame: no variables, a named function without code
                    p.Write(0u); p.Write((byte)1); p.Write((byte)0);
                    p.Write((ushort)Running[i]); p.Write(none); p.Write(call);
                    p.Write((byte)0); p.Write((byte)0); p.Write(none); p.Write(none); p.Write(0u); p.Write((byte)0);
                    p.Write((ushort)0); p.Write((ushort)0); p.Write((ushort)0); p.Write(0u);
                    Null();
                    p.Write((byte)0);
                }
                p.Write(Queued.Length);
                foreach (var q in Queued) { p.Write((byte)1); p.Write(1u); p.Write((byte)1); p.Write((byte)0); p.Write((ushort)q); p.Write(call); Null(); p.Write(0u); }
                p.Write(0u); p.Write(0u);                       // suspended, twice
            });
            var plugins = Made(p =>
            {
                p.Write((byte)Plugins.Length);
                foreach (var x in Plugins) S(p, x);
                p.Write((ushort)Light.Length);
                foreach (var x in Light) S(p, x);
            });
            var changes = Made(p =>
            {
                foreach (var c in Changes) { p.Write(At(c.Id)); p.Write(1u); p.Write(c.Type); p.Write((byte)74); p.Write((byte)2); p.Write((byte)0); p.Write(new byte[2]); }
            });
            var ids = Made(p => { p.Write(Ids.Length); foreach (var x in Ids) p.Write(x); });
            var body = Made(b =>
            {
                b.Write((byte)78); b.Write((uint)plugins.Length); b.Write(plugins);
                var after = 5 + plugins.Length + 100;
                var t = new uint[25];
                t[2] = t[3] = t[4] = (uint)after;
                t[5] = (uint)(after + changes.Length);
                t[0] = t[1] = (uint)(after + changes.Length + 8 + pap.Length);
                t[9] = (uint)Changes.Length;
                foreach (var x in t) b.Write(x);
                b.Write(changes); b.Write(1001u); b.Write((uint)pap.Length); b.Write(pap); b.Write(ids);
            });
            return Made(f =>
            {
                f.Write(Encoding.ASCII.GetBytes("TESV_SAVEGAME")); f.Write(14u); f.Write(12u); f.Write(1u); f.Write(1u); f.Write((ushort)0);
                f.Write(new byte[4]); f.Write(body);
            });
        }
    }

    // ---------------------------------------------------------------- a made-up list

    private static byte[] Edid(string name) => EspBuilder.Sub("EDID", EspBuilder.Z(name));

    /// <summary>A sandbox with these mods (first = highest) and their files; the plugins active in this order.</summary>
    private static Sandbox List((string Path, byte[] Bytes)[] files, params string[] active)
    {
        var sb = new Sandbox(files.Select(f => f.Path.Split('/')[0]).Distinct().ToDictionary(m => $"mods/{m}/readme.txt", _ => "made up"));
        foreach (var (path, bytes) in files)
        {
            var at = Path.Combine(sb.Root, "mods", path);
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            File.WriteAllBytes(at, bytes);
        }
        sb.Write("profiles/Test/plugins.txt", string.Concat(active.Select(p => "*" + p + "\r\n")));
        sb.Write("profiles/Test/loadorder.txt", string.Concat(active.Select(p => p + "\r\n")));
        sb.Write("profiles/Test/settings.ini", "[General]\nLocalSaves=true\n");
        return sb;
    }

    private static string Put(Sandbox sb, string name, byte[] save)
    {
        var dir = Path.Combine(sb.Root, "profiles", "Test", "saves");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".ess"), save);
        return Path.Combine(dir, name + ".ess");
    }

    private static TakeOutReport Look(Sandbox sb, string mod, string? save) => TakeOut.Build(new Profile(new Instance(sb.Root), "Test"), mod, save, sb.State("scripts.jsonl"));
    private static byte[] Text(string s) => Encoding.UTF8.GetBytes(s);

    private static string Thrown(Action a)
    {
        try { a(); return ""; }
        catch (InvalidOperationException e) { return e.Message; }
    }

    // ---------------------------------------------------------------- the seven cases

    [Test]
    public static void A_texture_mod_leaves_nothing()
    {
        using var sb = List([("Stone Walls/textures/wall.dds", [1]), ("Stone Walls/textures/roof.dds", [1]), ("Old Walls/textures/wall.dds", [2])]);
        var save = Put(sb, "Save 1", new MadeSave { Scripts = ["OtherScript"], Instances = [(0, 0)] }.Bytes());
        var r = Look(sb, "stone walls", save);
        Assert.Equal("", string.Join(" / ", r.NotRead.Where(x => !x.Contains(".skse"))), "everything read");
        Assert.Equal("nothing", r.Answer, "answer");
        Assert.Equal(TakeOut.AnswerNothing, r.AnswerLine, "in words");
        Assert.Equal("Old Walls 1 textures/wall.dds", string.Join(", ", r.Replaced.Select(x => $"{x.Name} {x.Count} {x.Examples[0]}")), "the other mod's file comes back");
        Assert.Equal("textures 1 textures/roof.dds", string.Join(", ", r.Gone.Select(x => $"{x.Name} {x.Count} {x.Examples[0]}")), "nobody else has the roof");
        Assert.Equal("unknown", r.Save!.MadeWithout, "no plugin: the save does not tell");
    }

    [Test]
    public static void A_mod_with_a_script_and_a_running_stack()
    {
        var esp = new EspBuilder().Master("Skyrim.esm").Top("QUST", EspBuilder.Record("QUST", 0x01000800, Edid("DragonHuntQuest")))
            .Top("WEAP", EspBuilder.Record("WEAP", 0x01000801, Edid("DragonHuntBow"))).Build();
        using var sb = List([("Dragon Hunt/DragonHunt.esp", esp), ("Dragon Hunt/scripts/DragonHuntScript.pex", [0]), ("Dragon Hunt/scripts/DragonHuntOld.pex", [0]),
            ("Dragon Hunt/scripts/DragonHuntNew.pex", [0])], "DragonHunt.esp");
        var save = Put(sb, "Save 2", new MadeSave
        {
            Plugins = ["Skyrim.esm", "DragonHunt.esp"], Ids = [0x01000800, 0x01000801, 0x00000014], Changes = [(1, 8), (3, 1)],
            Scripts = ["DragonHuntScript", "OtherScript", "DragonHuntOld"], Instances = [(0, 1), (0, 1), (1, 1), (1, 3)], Running = [1, 0], Queued = [0],
        }.Bytes());
        var before = File.ReadAllBytes(save);
        var r = Look(sb, "Dragon Hunt", save);
        var s = r.Save!;
        Assert.True(s.Complete, "read whole: " + string.Join(" / ", r.NotRead));
        Assert.Equal("leaves", r.Answer, "answer");
        Assert.Equal("dragonhuntscript 2 1 1 0", string.Join(", ", s.Scripts.Select(x => $"{x.Name} {x.Used} {x.Running} {x.Waiting} {x.Paused}")), "its script, a running and a waiting call");
        Assert.Equal("dragonhuntold", string.Join(",", s.ScriptsOnlyListed), "a script the save only lists; one it does not know is not named");
        Assert.Equal("quests 1 DragonHuntQuest", string.Join(", ", s.Quests.Select(x => $"{x.Kind} {x.Count} {x.Names[0]}")), "its quest");
        Assert.Equal("weapons 1 DragonHuntBow", string.Join(", ", s.Items.Select(x => $"{x.Kind} {x.Count} {x.Names[0]}")), "its bow");
        Assert.Equal("OtherScript 1", string.Join(", ", s.OthersScripts.Select(x => $"{x.Name} {x.Count}")), "another mod's script on its quest");
        Assert.Equal(0, s.Changed.Count, "the player's own change is not the mod's");
        Assert.Equal("no", s.MadeWithout, "made with it");
        Assert.True(before.SequenceEqual(File.ReadAllBytes(save)), "the save is as it was");
        Assert.False(r.Render().Contains("safe", StringComparison.OrdinalIgnoreCase), "the word stays out");
    }

    [Test]
    public static void A_master_others_need()
    {
        using var sb = List([("Big Quest/Quest.esp", new EspBuilder().Master("Lib.esm").Build()), ("Big Quest - Lib Patch/Patch.esp", new EspBuilder().Master("Quest.esp").Build()),
            ("Lib/Lib.esm", new EspBuilder().Build()), ("Lone/Lone.esp", new EspBuilder().Build()),
            ("Lone/Lone_DISTR.ini", Text("; Lib.esm in a remark\nSpell = 0x800~Lib.esm|NONE\nSpell = 0x800~OtherLib.esm|NONE\n"))], "Lib.esm", "Quest.esp", "Patch.esp", "Lone.esp");
        var save = Put(sb, "Save 3", new MadeSave().Bytes());
        var r = Look(sb, "Lib", save);
        Assert.Equal("do-not", r.Answer, "answer");
        Assert.Equal(TakeOut.AnswerDoNot, r.AnswerLine, "in words");
        Assert.Equal("Quest.esp plugin , Patch.esp patch Quest.esp", string.Join(", ", r.Needs.Select(n => $"{n.Plugin} {n.Kind} {n.Through}")), "both, one through the other");
        Assert.Contains("Quest.esp and Patch.esp need Lib.esm.", r.Blockers.Single(), "why");
        Assert.Equal("2 Lib.esm", string.Join(", ", r.Lines.Select(l => $"{l.Line} {l.Names}")), "one line names it; the remark and OtherLib.esm do not");
        Assert.Equal("nothing", Look(sb, "Lone", save).Answer, "nobody needs Lone");
    }

    [Test]
    public static void Several_plugins_one_of_them_elsewhere_too()
    {
        var quest = new EspBuilder().Top("QUST", EspBuilder.Record("QUST", 0x00000800, Edid("SomeQuest"))).Build();
        using var sb = List([("Trio/One.esp", quest), ("Trio/Two.esp", quest), ("Trio/Shared.esp", quest), ("Copy/Shared.esp", quest)], "One.esp", "Two.esp", "Shared.esp");
        var save = Put(sb, "Save 4", new MadeSave { Plugins = ["Skyrim.esm", "Shared.esp", "Two.esp", "One.esp"], Ids = [0x01000800, 0x02000800, 0x03000800], Changes = [(1, 8), (2, 8), (3, 8)] }.Bytes());
        var r = Look(sb, "Trio", save);
        Assert.Equal("One.esp -, Shared.esp Copy, Two.esp -", string.Join(", ", r.Plugins.Select(p => $"{p.Name} {p.StaysFrom ?? "-"}")), "Shared.esp stays, from Copy");
        Assert.Equal(2, r.Save!.Quests.Single().Count, "the quests of the two that leave, by the save's own order");
        Assert.Equal("leaves", r.Answer, "answer");
    }

    [Test]
    public static void A_light_plugin()
    {
        var small = new EspBuilder().Light().Top("ARMO", EspBuilder.Record("ARMO", 0x00000800, Edid("SmallHat"))).Build();
        using var sb = List([("Small Hat/Hat.esl", small), ("Other Hat/Other.esl", small)], "Other.esl", "Hat.esl");
        var r = Look(sb, "Small Hat", Put(sb, "Save 5", new MadeSave { Light = ["Other.esl", "Hat.esl"], Ids = [0xFE001800, 0xFE000800] }.Bytes()));
        Assert.Equal("armor and clothes 1 SmallHat", string.Join(", ", r.Save!.Items.Select(x => $"{x.Kind} {x.Count} {x.Names[0]}")), "its one hat, not the other mod's");
        Assert.Equal("leaves", r.Answer, "answer");
        var without = Look(sb, "Small Hat", Put(sb, "Save 6", new MadeSave { Light = ["Other.esl"], Ids = [0xFE000800] }.Bytes()));
        Assert.Equal("nothing yes", $"{without.Answer} {without.Save!.MadeWithout}", "a save made without it");
    }

    [Test]
    public static void Things_go_by_the_name_the_game_shows()
    {
        static byte[] Full(string name) => EspBuilder.Sub("FULL", EspBuilder.Z(name));
        static byte[][] Records() => [EspBuilder.Record("WEAP", 0x01000801, [.. Edid("SF_Bow"), .. Full("Bow of the Hunt")]), EspBuilder.Record("WEAP", 0x01000802, [.. Edid("SF_BowOld"), .. Full("Bow of the Hunt")]),
            EspBuilder.Record("WEAP", 0x01000803, [.. Edid("SF_Bell"), .. Full("Silver Bell")]), EspBuilder.Record("WEAP", 0x01000804, Edid("SF_NoName"))];
        var ids = new uint[] { 0x01000801, 0x01000802, 0x01000803, 0x01000804 };
        string Names(byte[] esp)
        {
            using var sb = List([("Silver Fair/Fair.esp", esp)], "Fair.esp");
            return string.Join(", ", Look(sb, "Silver Fair", Put(sb, "Save 8", new MadeSave { Plugins = ["Skyrim.esm", "Fair.esp"], Ids = ids }.Bytes())).Save!.Items.Single().Names);
        }
        Assert.Equal("Bow of the Hunt (SF_Bow), Bow of the Hunt (SF_BowOld), SF_NoName, Silver Bell", Names(new EspBuilder().Master("Skyrim.esm").Top("WEAP", Records()).Build()),
            "the name of the game; the maker's name where there is none, and beside it where two are called the same");
        Assert.Equal("SF_Bell, SF_Bow, SF_BowOld, SF_NoName", Names(new EspBuilder().Master("Skyrim.esm").Localized().Top("WEAP", Records().Select(r => r).ToArray()).Build()),
            "a plugin whose names are numbers into its string files");
    }

    [Test]
    public static void No_save()
    {
        using var sb = List([("Lib/Lib.esm", new EspBuilder().Build()), ("Quest/Quest.esp", new EspBuilder().Master("Lib.esm").Build())], "Lib.esm", "Quest.esp");
        var r = Look(sb, "Quest", null);
        Assert.Equal("none", r.Answer, "no save, no answer about one");
        Assert.True(r.AnswerLine.Length > 0 && r.AnswerLine != TakeOut.AnswerNothing, r.AnswerLine);
        Assert.Equal("do-not", Look(sb, "Lib", null).Answer, "a master is needed with or without a save");
        Assert.Equal("no mod \"Nobody\" in this profile's list", Thrown(() => Look(sb, "Nobody", null)), "a name that is not there");
    }

    [Test]
    public static void A_broken_save()
    {
        using var sb = List([("Tale/Tale.esp", new EspBuilder().Build()), ("Tale/scripts/TaleScript.pex", [0]), ("Other/scripts/Other.pex", [0])], "Tale.esp");
        var whole = new MadeSave { Plugins = ["Skyrim.esm", "Tale.esp"], Scripts = ["TaleScript"], Instances = [(0, 0)], Ids = [0x14] }.Bytes();
        foreach (var (name, bytes) in new[] { ("empty", Array.Empty<byte>()), ("text", Text("this is no save, only a long line of text that somebody renamed to .ess by mistake, or so it seems")), ("cut", whole[..60]) })
        {
            var r = Look(sb, "Tale", Put(sb, name, bytes));
            Assert.Equal("none False", $"{r.Answer} {r.Save!.Opened}", $"{name}: no answer");
            Assert.True(r.NotRead.Any(x => x.StartsWith($"the save {name}.ess")), $"{name}: said ({string.Join(" / ", r.NotRead)})");
        }
        // cut behind the scripts: what was found counts; for a mod nothing was found of there is no answer
        var most = Put(sb, "most", whole[..^6]);
        var tale = Look(sb, "Tale", most);
        Assert.Equal("leaves False", $"{tale.Answer} {tale.Save!.Complete}", "its script was still found");
        Assert.Equal("none", Look(sb, "Other", most).Answer, "nothing found in a part of a save is not nothing found");
        // a running call that cannot be read: only a mod whose script the save knows is in doubt
        var call = Put(sb, "call", new MadeSave { Scripts = ["TaleScript", "SomeScript"], Running = [-1, 1] }.Bytes());
        tale = Look(sb, "Tale", call);
        Assert.True(tale.NotRead.Any(x => x.Contains("running calls could not be read")), string.Join(" / ", tale.NotRead));
        Assert.Equal("nothing", Look(sb, "Other", call).Answer, "the save does not know Other's script");
    }

    // ---------------------------------------------------------------- other mods' scripts, frameworks, the command

    [Test]
    public static void Other_mods_scripts_and_a_reader_of_settings_files()
    {
        using var sb = List([("Lib/scripts/LibNative.pex", [0]), ("Lib/scripts/LibBase.pex", [0]), ("Lib/skse/plugins/po3_SpellPerkItemDistributor.dll", [0]),
            ("Calls/scripts/Calls.pex", [0]), ("Names/scripts/Names.pex", [0]), ("Names/Names_DISTR.ini", Text("Spell = 0x1|NONE\n"))]);
        string[] no = [];
        object[] lines =
        [
            new { name = "LibNative", layer = "Lib", loose = true, needs = no, listens = no, sends = no, natives = new[] { "Do" } },
            new { name = "Calls", layer = "Calls", loose = true, needs = new[] { "LibNative" }, listens = no, sends = no },
            new { name = "Names", layer = "Names", loose = true, needs = new[] { "LibBase" }, listens = no, sends = no },
        ];
        File.WriteAllText(sb.State("scripts.jsonl"), string.Concat(lines.Select(l => JsonSerializer.Serialize(l) + "\n")));
        var r = Look(sb, "Lib", null);
        Assert.Equal("Names True, Calls True, Names False", string.Join(", ", r.Leans.Select(x => $"{x.Mod} {x.Hard}")), "the settings file and the native call are needs, the mention is not");
        Assert.Equal(2, r.Blockers.Count, string.Join(" / ", r.Blockers));
        Assert.Equal("do-not", r.Answer, "answer");
        Assert.Equal("none", Look(sb, "Names", null).Answer, "Names is needed by nobody");
    }

    [Test]
    public static void The_command_writes_its_report_and_nothing_else()
    {
        using var sb = List([("Tale/Tale.esp", new EspBuilder().Build())], "Tale.esp");
        JsonElement Asked(params string[] more)
        {
            var (code, text, err) = sb.RunSplit(["takeout", "Tale", "--json", .. more]);
            Assert.Equal(0, code, "takeout: " + err + text);
            return JsonDocument.Parse(text).RootElement;
        }
        Assert.Equal("none", Asked().GetProperty("answer").GetString(), "no save yet, and no failure");
        File.SetLastWriteTimeUtc(Put(sb, "Old", new MadeSave { Plugins = ["Skyrim.esm", "Tale.esp"] }.Bytes()), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Put(sb, "New", new MadeSave().Bytes());
        var modlist = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        var list = File.ReadAllText(modlist);
        var j = Asked();
        Assert.Equal("New.ess yes", $"{j.GetProperty("save").GetString()} {j.GetProperty("made_without").GetString()}", "the newest save by itself");
        Assert.True(File.Exists(j.GetProperty("file").GetString()) && File.Exists(sb.State("takeout/Tale.md")), "both files");
        Assert.Equal("Old.ess", Asked("--save", "Old").GetProperty("save").GetString(), "the named one");
        Assert.Equal(1, sb.Run("takeout", "Tale", "--save", "Gone").Code, "a save that is not there");
        Assert.Contains("Did you mean \"Tale\"", sb.Run("takeout", "Tal").Text, "a name nearly right");
        Assert.Equal(list, File.ReadAllText(modlist), "the list is as it was");
    }

    // ---------------------------------------------------------------- found by the review (lane trirev)

    /// <summary>A made SKSE file: one block of one program file, with this many bytes promised.</summary>
    private static byte[] Skse(uint uid, uint records, uint promised, byte[] held)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Text("SKSE")); w.Write(1u); w.Write(0u); w.Write(0u); w.Write(1u);
        w.Write(uid); w.Write(records); w.Write(promised); w.Write(held);
        return ms.ToArray();
    }

    [Test]
    public static void A_plugin_name_with_other_letters_is_found_in_the_save()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var quest = new EspBuilder().Top("QUST", EspBuilder.Record("QUST", 0x00000800, Edid("LampQuest"))).Build();
        // the game writes the name in Windows' own code page of that PC
        foreach (var (name, page) in new[] { ("Фонари.esp", 1251), ("Işık Köşesi.esp", 1254), ("ランプ.esp", 932), ("Фонари.esp", 65001) })
        {
            using var sb = List([("Lamps/" + name, quest)], name);
            var inSave = Encoding.Latin1.GetString(Encoding.GetEncoding(page).GetBytes(name));
            var r = Look(sb, "Lamps", Put(sb, "Save", new MadeSave { Plugins = ["Skyrim.esm", inSave], Ids = [0x01000800], Changes = [(1, 8)] }.Bytes()));
            Assert.Equal("leaves no LampQuest", $"{r.Answer} {r.Save!.MadeWithout} {r.Save.Quests.FirstOrDefault()?.Names[0]}", $"{name} in code page {page}");
        }
    }

    [Test]
    public static void A_damaged_SKSE_file_is_said_and_hides_nothing_of_the_save()
    {
        var quest = new EspBuilder().Top("QUST", EspBuilder.Record("QUST", 0x00000800, Edid("TaleQuest"))).Build();
        using var sb = List([("Tale/Tale.esp", quest), ("Walls/textures/wall.dds", [1])], "Tale.esp");
        var save = Put(sb, "Save", new MadeSave { Plugins = ["Skyrim.esm", "Tale.esp"], Ids = [0x01000800], Changes = [(1, 8)] }.Bytes());
        var skse = Path.ChangeExtension(save, ".skse");
        foreach (var (what, bytes) in new[] { ("cut", Skse(0x41424344, 1, 5000, [1, 2, 3])), ("no length", Skse(0x41424344, 1, 0xF0000000, [1, 2, 3])), ("text", Text("this is something else")) })
        {
            File.WriteAllBytes(skse, bytes);
            var r = Look(sb, "Tale", save);
            Assert.Equal("leaves TaleQuest", $"{r.Answer} {r.Save!.Quests.FirstOrDefault()?.Names[0]}", $"{what}: the save itself is still read ({string.Join(" / ", r.NotRead)})");
            Assert.True(r.NotRead.Any(x => x.Contains("Save.skse")), $"{what}: said ({string.Join(" / ", r.NotRead)})");
            Assert.Equal("none", Look(sb, "Walls", save).Answer, $"{what}: nothing found in a part is not nothing found");
        }
        File.WriteAllBytes(skse, Skse(0x41424344, 0, 0, []));
        using (new FileStream(skse, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal("leaves", Look(sb, "Tale", save).Answer, "in use: the save itself is still read");
        Assert.Equal("nothing", Look(sb, "Walls", save).Answer, "a whole one is read");
    }

    [Test]
    public static void A_part_of_the_mod_that_cannot_be_read_gives_no_all_clear()
    {
        using var sb = List([("Tale/Tale.esp", new EspBuilder().Build()), ("Tale/Tale.bsa", Text("this is no archive at all, only text")), ("Shut/scripts/ShutScript.pex", [0])], "Tale.esp");
        var save = Put(sb, "Save", new MadeSave { Scripts = ["TaleScript", "ShutScript"], Instances = [(0, 0), (1, 0)] }.Bytes());
        var r = Look(sb, "Tale", save);
        Assert.Equal("none", r.Answer, "its scripts may be in the archive: " + r.AnswerLine);
        Assert.Contains("Part of the mod could not be read", r.AnswerLine, "why");
        var dir = Path.Combine(sb.Root, "mods", "Shut", "scripts");
        var me = Environment.UserName;
        void Rights(string what)
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls.exe", '"' + dir + "\" " + what) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
        }
        Rights($"/deny \"{me}:(RD)\"");
        try
        {
            r = Look(sb, "Shut", save);
            Assert.Equal("none", r.Answer, "a folder that does not open: " + r.AnswerLine);
            Assert.True(r.NotRead.Any(x => x.Contains("scripts")), "named: " + string.Join(" / ", r.NotRead));
        }
        finally { Rights($"/remove:d \"{me}\""); }
        Assert.Equal("leaves", Look(sb, "Shut", save).Answer, "open again");
    }

    [Test]
    public static void A_longer_name_that_ends_the_same_is_another_plugin()
    {
        using var sb = List([("Lib/Lib.esm", new EspBuilder().Build()),
            ("Lone/Lone_DISTR.ini", Text("Spell = 0x800~Big Lib.esm|NONE\nSpell = 0x800~My-Lib.esm|NONE\nSpell = 0x800~Lib.esm|NONE\nSpell = 0x800 - Lib.esm|NONE\nSpell = 0x1~Other.esp|-Lib.esm\nSpell = 0x1~Other.esp|A.esp, Lib.esm\n"))], "Lib.esm");
        Assert.Equal("3 4 5 6", string.Join(" ", Look(sb, "Lib", null).Lines.Select(l => l.Line)), "the lines that name Lib.esm");
    }

    [Test]
    public static void What_the_command_and_the_report_say_about_the_save()
    {
        using var sb = List([("Tale/Tale.esp", new EspBuilder().Build()), ("Tale/scripts/TaleScript.pex", [0])], "Tale.esp");
        Put(sb, "With", new MadeSave { Plugins = ["Skyrim.esm", "Tale.esp"] }.Bytes());
        var said = sb.Run("takeout", "Tale", "--save", "With").Text;
        Assert.Contains("the game says that content is missing", said, "nothing found, but the game asks when it loads this save");
        Assert.Contains("the game says that content is missing", File.ReadAllText(sb.State("takeout/Tale.md")), "in the report too");
        // ReSaver++ removes only what has lost its mod: with the mod on there is nothing to clean yet
        Put(sb, "Without", new MadeSave { Scripts = ["TaleScript"], Instances = [(0, 0)] }.Bytes());
        said = sb.Run("takeout", "Tale", "--save", "Without").Text;
        Assert.False(said.Contains("saves clean"), "no cleaned copy while the mod is on: " + said);
        var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        File.WriteAllText(list, File.ReadAllText(list).Replace("+Tale", "-Tale"));
        Assert.Contains("saves clean \"Without\" --yes", sb.Run("takeout", "Tale", "--save", "Without").Text, "once it is off");
    }
}
