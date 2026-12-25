using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>concord eslifier (lane concordesl2_1221): slot pressure and picks by ESLifier's own rules, finding the
/// user's ESLifier without starting it, and the after-check over an output laid out as ESLifier writes it
/// (ESLifier_Data\esl_flagged.json, compacted_and_patched.json, Form_ID_Maps\&lt;plugin&gt;_FormIdMap.txt, the output
/// folder with patched dependents and renamed FaceGen). No ESLifier is run; its exe here is a text file.</summary>
public static class EslifierTests
{
    /// <summary>A plugin: TES4 (light flag, masters) and one GRUP of records (signature, local number); the record's master
    /// byte is the master count (a new record) unless override is set.</summary>
    internal static byte[] Plugin(string[] masters, (string Sig, int Id)[] records, bool light = false, bool esm = false, int overrides = 0)
    {
        var hdr = new MemoryStream();
        void Field(string sig, byte[] v) { hdr.Write(Encoding.ASCII.GetBytes(sig)); hdr.Write(BitConverter.GetBytes((ushort)v.Length)); hdr.Write(v); }
        var hedr = new byte[12];
        BitConverter.GetBytes(1.71f).CopyTo(hedr, 0);
        BitConverter.GetBytes(records.Length).CopyTo(hedr, 4);
        Field("HEDR", hedr);
        foreach (var m in masters) { Field("MAST", Encoding.ASCII.GetBytes(m + "\0")); Field("DATA", new byte[8]); }
        var body = new MemoryStream();
        void Record(string sig, int id, int masterByte)
        {
            body.Write(Encoding.ASCII.GetBytes(sig));
            body.Write(BitConverter.GetBytes(4));           // data size
            body.Write(new byte[4]);                         // flags
            body.Write(BitConverter.GetBytes(id | masterByte << 24));
            body.Write(new byte[8]);
            body.Write(Encoding.ASCII.GetBytes("EDID"));     // 4 bytes of data
        }
        foreach (var (sig, id) in records) Record(sig, id, masters.Length);
        for (var i = 0; i < overrides; i++) Record("NPC_", 0x100 + i, 0);
        var grup = new MemoryStream();
        grup.Write("GRUP"u8);
        grup.Write(BitConverter.GetBytes((int)body.Length + 24));
        grup.Write(new byte[16]);
        body.Position = 0;
        body.CopyTo(grup);
        var all = new MemoryStream();
        all.Write("TES4"u8);
        all.Write(BitConverter.GetBytes((int)hdr.Length));
        all.Write(BitConverter.GetBytes((light ? EspHeader.FlagLight : 0) | (esm ? EspHeader.FlagMaster : 0)));
        all.Write(new byte[12]);
        hdr.Position = 0;
        hdr.CopyTo(all);
        grup.Position = 0;
        grup.CopyTo(all);
        return all.ToArray();
    }

    private static void Put(string root, string rel, byte[] bytes)
    {
        var f = Path.Combine(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, bytes);
    }

    private static Sandbox ListWithPlugins(string? outputMod = null)
    {
        var mods = new Dictionary<string, string>
        {
            ["mods/Big Mod/readme.txt"] = "big", ["mods/Small Mod/readme.txt"] = "small", ["mods/Dep Mod/readme.txt"] = "dep",
            ["mods/Dep Two/readme.txt"] = "dep2", ["mods/Light Mod/readme.txt"] = "light", ["mods/Gen/readme.txt"] = "gen",
            ["mods/Huge Mod/readme.txt"] = "huge", ["mods/Npc Mod/SKSE/Plugins/SkyrimNet.dll"] = "SkyrimNet",
        };
        if (outputMod != null) mods[$"mods/{outputMod}/readme.txt"] = "output";
        var sb = new Sandbox(mods);
        var m = Path.Combine(sb.Root, "mods");
        Put(sb.Root, "game/Data/Skyrim.esm", Plugin([], [("NPC_", 0x7)], esm: true));
        // needs renumbering: a number above 0xFFF; two people (SkyrimNet warning) and a worldspace
        Put(m, "Big Mod/BigMod.esp", Plugin(["Skyrim.esm"], [("NPC_", 0x1234), ("NPC_", 0x0801), ("WRLD", 0x0802)], overrides: 2));
        Put(m, "Big Mod/meshes/actors/character/facegendata/facegeom/BigMod.esp/00001234.nif", Encoding.ASCII.GetBytes("face"));
        Put(m, "Big Mod/sound/voice/BigMod.esp/malecommoner/BigModTopic_00001234_1.fuz", Encoding.ASCII.GetBytes("voice"));
        // flag only: every number within 0xFFF
        Put(m, "Small Mod/SmallMod.esp", Plugin(["Skyrim.esm"], [("MISC", 0x0800), ("MISC", 0x0FFF)]));
        Put(m, "Dep Mod/DepMod.esp", Plugin(["Skyrim.esm", "BigMod.esp"], [("MISC", 0x0900)]));
        Put(m, "Dep Two/DepTwo.esp", Plugin(["Skyrim.esm", "BigMod.esp"], [("MISC", 0x0901)]));
        Put(m, "Light Mod/LightMod.esp", Plugin(["Skyrim.esm"], [("MISC", 0x0801)], light: true));
        Put(m, "Gen/DynDOLOD.esp", Plugin(["Skyrim.esm"], [("STAT", 0x0801)]));
        // too many new records for a light plugin: no Skyrim.esm master caps it at 2048
        Put(m, "Huge Mod/Huge.esp", Plugin(["Update.esm"], Enumerable.Range(0, 2049).Select(i => ("MISC", 0x800 + i)).ToArray()));
        Put(sb.Root, "game/Data/Update.esm", Plugin(["Skyrim.esm"], [], esm: true));
        // the SKSE plugin names SmallMod.esp (a lookup by number)
        Put(m, "Npc Mod/SKSE/Plugins/SkyrimNet.dll", Encoding.ASCII.GetBytes("MZ\0\0LookupForm\0SmallMod.esp\0"));
        sb.Write("profiles/Test/plugins.txt", "*BigMod.esp\n*SmallMod.esp\n*DepMod.esp\n*DepTwo.esp\n*LightMod.esp\n*DynDOLOD.esp\n*Huge.esp\n");
        sb.Write("profiles/Test/loadorder.txt", "Skyrim.esm\nUpdate.esm\nBigMod.esp\nSmallMod.esp\nDepMod.esp\nDepTwo.esp\nLightMod.esp\nDynDOLOD.esp\nHuge.esp\n");
        return sb;
    }

    [Test]
    public static void Slots_judge_by_eslifier_rules_and_warn()
    {
        using var sb = ListWithPlugins();
        var profile = new Instance(sb.Root).Profile("Test");
        var r = EslSlots.Scan(profile, ["Skyrim.esm", "BigMod.esp", "SmallMod.esp"], "Save1.ess");
        Assert.Equal(8, r.Full, "Skyrim, Update and six full plugins");
        Assert.Equal(1, r.Light, "LightMod.esp");
        Assert.Equal("no-need", r.Pressure, "246 slots free");
        EslPlugin P(string n) => r.Plugins.First(p => p.Name == n);
        Assert.Equal("needs-compacting", P("BigMod.esp").Pick, "0x1234 is above 0xFFF");
        Assert.Equal(3, P("BigMod.esp").NewRecords, "overrides (master byte 0) are not new records");
        Assert.Equal("DepMod.esp, DepTwo.esp", string.Join(", ", P("BigMod.esp").Dependents.Order()), "its dependents");
        Assert.Equal("flag-only", P("SmallMod.esp").Pick, "0x800-0xFFF: flag only");
        Assert.Equal("generator", P("DynDOLOD.esp").Pick, "generator output is never a pick");
        Assert.Equal("not-eligible", P("Huge.esp").Pick, "2049 new records over the 2048 cap");
        Assert.Contains("Skyrim.esm", P("Huge.esp").CapWhy, "why the cap is 2048");
        var big = string.Join(" | ", P("BigMod.esp").Warnings);
        Assert.Contains("breaks that save", big, "renumbering a plugin the save uses");
        Assert.Contains("SkyrimNet", big, "SkyrimNet keeps people by number");
        Assert.Contains("worldspace", big, "new WRLD");
        Assert.Contains("2 other plugins", big, "dependents patched by ESLifier");
        var small = string.Join(" | ", P("SmallMod.esp").Warnings);
        Assert.Contains("SkyrimNet.dll", small, "the DLL that names it");
        Assert.Contains("test on a copy", small, "flag-only in the save: test on a copy");
        Assert.True(r.Plugins[0].Pick == "flag-only", "flag-only picks first");
        Assert.Contains("6 free", EslSlots.Summary(new EslSlotsReport { Full = 248, Light = 10, Pressure = "tight" }), "the summary counts free slots");
    }

    [Test]
    public static void Slots_cli_writes_the_plan()
    {
        using var sb = ListWithPlugins();
        var (code, text) = sb.Run("eslifier", "slots", "--no-save");
        Assert.Equal(0, code, "eslifier slots: " + text);
        Assert.Contains("can be made light as they are", text, "the summary");
        var plan = Concord.Core.Util.Json.Read<EslSlotsReport>(sb.State("eslifier-slots.json"))!;
        Assert.Equal(3, plan.FlagOnly, "SmallMod and the two dependents (their new records sit in the light range)");
        Assert.Equal(1, plan.NeedsCompacting, "BigMod");
        Assert.True(File.ReadAllText(sb.State("eslifier-slots.md")).Contains("Only by renumbering"), "the page");
    }

    [Test]
    public static void Slots_find_and_check_answer_json_on_stdout()
    {
        using var sb = ListWithPlugins();
        var tools = Directory.CreateTempSubdirectory("concord-esl-tools-").FullName;
        ToolFinder.ConcordDirOverride = tools;
        try
        {
            // slots: the report alone on stdout, the plan still written
            var (code, stdout, stderr) = sb.RunSplit("eslifier", "slots", "--no-save", "--json");
            Assert.Equal(0, code, "slots --json: " + stderr);
            var slots = JsonNode.Parse(stdout)!.AsObject();
            Assert.Equal(1, slots["needs_compacting"]!.GetValue<int>(), "BigMod, snake_case as the state file");
            Assert.Equal(3, slots["flag_only"]!.GetValue<int>(), "SmallMod and the two dependents");
            Assert.True(slots["plugins"]!.AsArray().Any(p => p!["name"]!.GetValue<string>() == "BigMod.esp" && p["pick"]!.GetValue<string>() == "needs-compacting"), "per plugin picks");
            Assert.False(stdout.Contains("->"), "no human lines on stdout");
            Assert.True(File.Exists(sb.State("eslifier-slots.json")) && File.Exists(sb.State("eslifier-slots.md")), "the state files still written");
            Assert.Contains("can be made light as they are", sb.Run("eslifier", "slots", "--no-save").Text, "plain output unchanged");

            // find: not installed is exit 2 with found false, still one object
            (code, stdout, stderr) = sb.RunSplit("eslifier", "find", "--json");
            Assert.Equal(2, code, "nothing installed");
            var none = JsonNode.Parse(stdout)!.AsObject();
            Assert.False(none["found"]!.GetValue<bool>(), "found: false");
            Assert.Contains("145168", none["notes"]!.ToJsonString(), "where to get it");

            var esl = Path.Combine(sb.Root, "Tools", "ESLifier");
            var data = Path.Combine(esl, "ESLifier_Data");
            var output = Path.Combine(sb.Root, "mods", "ESLifier Output");
            Put(esl, "ESLifier-SSE.exe", Encoding.ASCII.GetBytes("not a program"));
            File.AppendAllText(Path.Combine(sb.Root, "ModOrganizer.ini"), $"[Plugins]\nESLifier\\ESLifier%20Folder={esl.Replace('\\', '/')}\n");
            Put(data, "settings.json", Encoding.UTF8.GetBytes(new JsonObject
            {
                ["mod_manager_mode"] = 2, ["mo2_base_path"] = sb.Root, ["mo2_profile"] = "Test",
                ["output_folder_path"] = Path.Combine(sb.Root, "mods"), ["output_folder_name"] = "ESLifier Output",
            }.ToJsonString()));
            (code, stdout, stderr) = sb.RunSplit("eslifier", "find", "--json");
            Assert.Equal(0, code, "found: " + stderr);
            var found = JsonNode.Parse(stdout)!.AsObject();
            Assert.True(found["found"]!.GetValue<bool>(), "found: true");
            Assert.Equal(Path.Combine(esl, "ESLifier-SSE.exe"), found["exe"]!.GetValue<string>(), "the exe");
            Assert.Equal("ESLifier Output", found["output_mod"]!.GetValue<string>(), "the output mod");
            var checks = found["checks"]!.AsArray();
            Assert.True(checks.Count > 0 && checks.All(c => c!["ok"] != null && c["line"] != null), "checks as {ok, line}");
            Assert.True(checks.Any(c => c!["ok"]!.GetValue<bool>() && c["line"]!.GetValue<string>().Contains("reads MO2")), "MO2 mode check");

            // check: SmallMod flagged but no output copy -> exit 2, rows on stdout, the state files written
            Put(data, "esl_flagged.json", Encoding.UTF8.GetBytes("[\"SmallMod.esp\"]"));
            Directory.CreateDirectory(output);
            (code, stdout, stderr) = sb.RunSplit("eslifier", "check", "--json");
            Assert.Equal(2, code, "something missing: " + stderr);
            var check = JsonNode.Parse(stdout)!.AsObject();
            Assert.Contains("SmallMod.esp", check["flagged"]!.ToJsonString(), "what ESLifier flagged");
            Assert.True(check["rows"]!.AsArray().Any(r => r!["state"]!.GetValue<string>() == "missing" && r["plugin"]!.GetValue<string>() == "SmallMod.esp"),
                "the missing output plugin: " + stdout);
            Assert.True(File.Exists(sb.State("eslifier-check.json")) && File.Exists(sb.State("eslifier-check.md")), "the check's state files");
            Assert.False(stdout.Contains("->"), "no human lines on stdout");
        }
        finally
        {
            ToolFinder.ConcordDirOverride = null;
            Directory.Delete(tools, true);
        }
    }

    /// <summary>An uncompressed save (.ess) with these plugin lists and an empty Papyrus section, enough for
    /// SaveList.Read(plugins: true).</summary>
    internal static byte[] Ess(int number, string[] plugins, string[] light)
    {
        var cp = Encoding.Latin1;
        void W(BinaryWriter w, string t) { w.Write((ushort)t.Length); w.Write(cp.GetBytes(t)); }
        var head = new MemoryStream();
        var h = new BinaryWriter(head);
        h.Write(12u); h.Write((uint)number); W(h, "Hero"); h.Write(1u); W(h, "Whiterun"); W(h, "001.00.00");
        h.Write(0u); h.Write(0u); h.Write((ushort)0);   // no screenshot, no compression
        var info = new MemoryStream();
        var i = new BinaryWriter(info);
        i.Write((byte)plugins.Length);
        foreach (var p in plugins) W(i, p);
        i.Write((ushort)light.Length);
        foreach (var p in light) W(i, p);
        var f = new MemoryStream();
        var fw = new BinaryWriter(f);
        fw.Write(Encoding.ASCII.GetBytes("TESV_SAVEGAME"));
        fw.Write((uint)head.Length); fw.Write(head.ToArray());
        fw.Write((byte)78); fw.Write((uint)info.Length); fw.Write(info.ToArray());
        var q = 1 + 4 + (int)info.Length + 100;
        var table = new uint[25];
        table[2] = (uint)q; table[5] = (uint)q;
        foreach (var t in table) fw.Write(t);
        fw.Write(1001u); fw.Write(0u);                     // global data 1001 (Papyrus), empty
        return f.ToArray();
    }

    [Test]
    public static void Slots_read_every_save_unless_one_is_named()
    {
        using var sb = ListWithPlugins();
        sb.Write("profiles/Test/settings.ini", "[General]\nLocalSaves=true\n");
        var folder = Path.Combine(sb.Root, "profiles", "Test", "saves");
        var now = DateTime.UtcNow;
        foreach (var (name, n, plugins, age) in new[]
                 {
                     ("Save3.ess", 3, new[] { "Skyrim.esm", "SmallMod.esp" }, 0),
                     ("Save2.ess", 2, new[] { "Skyrim.esm", "BigMod.esp", "SmallMod.esp" }, 1),
                     ("Save1.ess", 1, new[] { "Skyrim.esm", "BigMod.esp" }, 2),
                 })
        {
            Put(folder, name, Ess(n, plugins, ["LightMod.esp"]));
            File.SetLastWriteTimeUtc(Path.Combine(folder, name), now.AddHours(-age));
        }
        Put(folder, "Broken.ess", Encoding.ASCII.GetBytes("not a save"));
        File.SetLastWriteTimeUtc(Path.Combine(folder, "Broken.ess"), now.AddHours(-3));

        var problems = new List<string>();
        var saves = EslSlots.ReadSaves(folder, null, problems);
        Assert.Equal("Save3.ess|Save2.ess|Save1.ess", string.Join("|", saves.Select(s => s.Save)), "every readable save, newest first");
        Assert.Contains("Broken.ess", problems.Single(), "the unreadable save is named, not fatal");
        var r = EslSlots.Scan(EslSlotsProfile(sb), saves);
        Assert.Equal("Save3.ess", r.Save, "the newest");
        Assert.Equal(3, r.Saves.Count, "all three read");
        EslPlugin P(string n) => r.Plugins.First(p => p.Name == n);
        Assert.Equal("Save2.ess|Save1.ess", string.Join("|", P("BigMod.esp").InSaves), "the newest save lacks BigMod; two older saves use it");
        Assert.True(P("BigMod.esp").InSave == true, "an older save counts");
        var big = string.Join(" | ", P("BigMod.esp").Warnings);
        Assert.Contains("2 older saves use this plugin (the newest of them: Save2.ess)", big, "older saves are named");
        Assert.Contains("breaks those saves", big, "plural");
        var small = string.Join(" | ", P("SmallMod.esp").Warnings);
        Assert.Contains("Your newest save (Save3.ess) and 1 older save use this plugin", small, "newest plus one older");
        Assert.Contains("test on a copy of those saves", small, "plural");
        Assert.True(P("DepMod.esp").InSave == false && P("DepMod.esp").InSaves.Count == 0, "no save uses DepMod");
        Assert.Contains("Saves read: 3", EslSlots.Render(r), "the page says how many saves were read");

        // --save still targets one save
        var one = EslSlots.ReadSaves(folder, "Save1", problems = []);
        Assert.Equal("Save1.ess", one.Single().Save, "only the save named");
        var r1 = EslSlots.Scan(EslSlotsProfile(sb), one);
        Assert.Contains("Your save Save1.ess uses this plugin", string.Join(" | ", r1.Plugins.First(p => p.Name == "BigMod.esp").Warnings), "one save");
        Assert.True(r1.Plugins.First(p => p.Name == "SmallMod.esp").InSave == false, "SmallMod is not in Save1");

        // the CLI reads them all by default, one with --save
        var (code, text) = sb.Run("eslifier", "slots", "--no-dlls");
        Assert.Equal(0, code, "eslifier slots: " + text);
        var plan = Concord.Core.Util.Json.Read<EslSlotsReport>(sb.State("eslifier-slots.json"))!;
        Assert.Equal(3, plan.Saves.Count, "every save");
        Assert.True(plan.Notes.Any(n => n.Contains("Broken.ess")), "the unreadable save is in the notes");
        (code, text) = sb.Run("eslifier", "slots", "--no-dlls", "--save", "Save2");
        Assert.Equal(0, code, "eslifier slots --save: " + text);
        plan = Concord.Core.Util.Json.Read<EslSlotsReport>(sb.State("eslifier-slots.json"))!;
        Assert.Equal("Save2.ess", plan.Saves.Single(), "only the save named");
    }

    private static Profile EslSlotsProfile(Sandbox sb) => new Instance(sb.Root).Profile("Test");

    [Test]
    public static void Renumbering_reason_counts_one_or_many()
    {
        var dir = Directory.CreateTempSubdirectory("concord-esl-").FullName;
        try
        {
            EslPlugin J(string name, (string, int)[] records)
            {
                var f = Path.Combine(dir, name);
                File.WriteAllBytes(f, Plugin(["Skyrim.esm"], records));
                return EslSlots.Judge(name, "Mod", f, EspHeader.Read(f), false);
            }
            var one = J("One.esp", [("MISC", 0x1234)]);
            Assert.Equal("needs-compacting", one.Pick, "above 0xFFF");
            Assert.Contains("1 new record fits, but its number goes up to 001234: ESLifier must renumber it (compact) and patch every file that points at it", one.Why, "singular");
            var two = J("Two.esp", [("MISC", 0x0800), ("MISC", 0x1235)]);
            Assert.Contains("2 new records fit, but their numbers go up to 001235: ESLifier must renumber them (compact) and patch every file that points at them", two.Why, "plural");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Slots_know_the_game_version_and_the_header()
    {
        using var sb = ListWithPlugins();
        var m = Path.Combine(sb.Root, "mods");
        var low = Plugin(["Skyrim.esm"], [("MISC", 0x0100), ("MISC", 0x0900)]);
        Put(m, "Dep Mod/Low.esp", low);
        BitConverter.GetBytes(1.70f).CopyTo(low, 30);   // HEDR, the version
        Put(m, "Dep Mod/LowOld.esp", low);
        Put(m, "Dep Mod/Many.esp", Plugin(["Skyrim.esm"], Enumerable.Range(0, 2049).Select(i => ("MISC", 0x700 + i)).ToArray()));
        const string all = "BigMod.esp SmallMod.esp Low.esp LowOld.esp Many.esp";
        sb.Write("profiles/Test/plugins.txt", string.Concat(all.Split(' ').Select(p => $"*{p}\n")));
        sb.Write("profiles/Test/loadorder.txt", "Skyrim.esm\nUpdate.esm\n" + all.Replace(' ', '\n') + "\n");
        EslSlotsReport At(string? game) => EslSlots.Scan(EslSlotsProfile(sb), null, true, game);
        string Picks(EslSlotsReport r) => string.Join(" ", new[] { "SmallMod.esp", "Low.esp", "LowOld.esp", "Many.esp" }.Select(n => r.Plugins.First(p => p.Name == n).Pick));

        // a new game: the wide range, but only with the header 1.71
        var now = At("1.6.1170.0");
        Assert.Equal("flag-only flag-only flag-only flag-only", Picks(now), "1.6.1170 takes 4,096 records from 000 on");
        Assert.Contains("this one says 1.70", string.Join(" | ", now.Plugins.First(p => p.Name == "LowOld.esp").Warnings), "the old header");
        Assert.False(now.Plugins.First(p => p.Name == "Low.esp").Warnings.Any(w => w.Contains("1.71")), "the header is 1.71 already");
        Assert.False(now.Plugins.First(p => p.Name == "SmallMod.esp").Warnings.Any(w => w.Contains("1.71")), "no number below 800");

        // an older one: 2,048 records from 800 on
        var old = At("1.5.97.0");
        Assert.Equal("flag-only needs-compacting needs-compacting not-eligible", Picks(old), "1.5.97");
        Assert.Contains("on this game a light plugin's numbers start at 000800", old.Plugins.First(p => p.Name == "Low.esp").Why, "why");
        Assert.Contains("the game is older than 1.6.1130", old.Plugins.First(p => p.Name == "Many.esp").Why, "why 2,048");
        Assert.True(old.Notes.Any(n => n.Contains("your game is 1.5.97.0")), "the note names the version");
        Assert.Equal(Picks(old), Picks(At(null)), "version not known: the stricter rule");
        Assert.True(At(null).Notes.Any(n => n.Contains("version could not be read")), "and it says so");

        // the older one with Backported Extended ESL Support
        Put(m, "Dep Mod/SKSE/Plugins/BackportedESLSupport.dll", Encoding.ASCII.GetBytes("MZ"));
        Assert.Equal(Picks(now), Picks(At("1.5.97.0")), "with the mod, as on a new game");
    }

    [Test]
    public static void SkyrimNet_warning_says_may()
    {
        using var sb = ListWithPlugins();
        var r = EslSlots.Scan(EslSlotsProfile(sb), null, null);
        var w = r.Plugins.First(p => p.Name == "BigMod.esp").Warnings.Single(x => x.Contains("SkyrimNet"));
        Assert.Contains("renumbering may break the links to their saved history and memories", w, "a possibility, not a certainty");
        Assert.True(!w.Contains("lose their history"), "no absolute claim");
    }

    [Test]
    public static void Find_never_starts_and_reads_its_settings()
    {
        using var sb = ListWithPlugins();
        var tools = Directory.CreateTempSubdirectory("concord-esl-tools-").FullName;
        ToolFinder.ConcordDirOverride = tools;
        try
        {
            var profile = new Instance(sb.Root).Profile("Test");
            var none = EslifierFinder.Find(profile);
            Assert.Null(none.Exe, "nothing installed");
            Assert.Contains("145168", string.Join(" ", none.Notes), "where to get it");

            // the ESLifier MO2 plugin's setting in ModOrganizer.ini (QSettings writes the space as %20)
            var esl = Path.Combine(sb.Root, "Tools", "ESLifier");
            Put(esl, "ESLifier-SSE.exe", Encoding.ASCII.GetBytes("not a program"));
            File.AppendAllText(Path.Combine(sb.Root, "ModOrganizer.ini"), $"[Plugins]\nESLifier\\ESLifier%20Folder={esl.Replace('\\', '/')}\n");
            var f = EslifierFinder.Find(profile);
            Assert.Equal(Path.Combine(esl, "ESLifier-SSE.exe"), f.Exe, "found through the MO2 plugin setting");
            Assert.Contains("MO2 plugin", f.Where, "says where");
            Assert.Contains("no settings yet", string.Join(" ", f.Checks.Select(c => c.Line)), "never opened yet");

            Put(esl, "ESLifier_Data/settings.json", Encoding.UTF8.GetBytes(new JsonObject
            {
                ["mod_manager_mode"] = 2, ["mo2_base_path"] = sb.Root, ["mo2_profile"] = "Other",
                ["output_folder_path"] = Path.Combine(sb.Root, "mods"), ["output_folder_name"] = "ESLifier Output",
            }.ToJsonString()));
            f = EslifierFinder.Find(profile);
            Assert.True(f.Checks.Any(c => c.Ok && c.Line.Contains("reads MO2")), "MO2 mode");
            Assert.True(f.Checks.Any(c => !c.Ok && c.Line.Contains("Other")), "the wrong profile (issue 133)");
            Assert.Equal("ESLifier Output", f.OutputMod, "an output folder inside the mods folder is a mod");

            // open without --launch only prints the checklist: the fake exe would fail to start if it were run
            var (code, text) = sb.Run("eslifier", "open");
            Assert.Equal(0, code, "open: " + text);
            Assert.Contains("not started", text, "no window without --launch");
        }
        finally
        {
            ToolFinder.ConcordDirOverride = null;
            Directory.Delete(tools, true);
        }
    }

    [Test]
    public static void Check_reads_the_output_and_says_what_is_missing()
    {
        using var sb = ListWithPlugins("ESLifier Output");
        var root = sb.Root;
        var mods = Path.Combine(root, "mods");
        // the output mod at the bottom of the list (highest priority = first line of modlist.txt)
        var modlist = File.ReadAllLines(Path.Combine(root, "profiles", "Test", "modlist.txt")).Where(l => !l.Contains("ESLifier Output"));
        File.WriteAllLines(Path.Combine(root, "profiles", "Test", "modlist.txt"), modlist.Prepend("+ESLifier Output"));
        Assert.Equal(0, sb.Run("eslifier", "slots", "--no-save").Code, "the plan first");

        // ESLifier's records and output: BigMod compacted (0x001234 -> 0x000001), DepMod patched, DepTwo NOT; SmallMod flagged
        var esl = Path.Combine(root, "Tools", "ESLifier");
        var data = Path.Combine(esl, "ESLifier_Data");
        Put(esl, "ESLifier-SSE.exe", Encoding.ASCII.GetBytes("x"));
        Put(data, "settings.json", Encoding.UTF8.GetBytes(new JsonObject
        {
            ["mod_manager_mode"] = 2, ["mo2_base_path"] = root, ["mo2_profile"] = "Test", ["output_folder_path"] = mods, ["output_folder_name"] = "ESLifier Output",
        }.ToJsonString()));
        Put(data, "esl_flagged.json", Encoding.UTF8.GetBytes("[\"SmallMod.esp\"]"));
        Put(data, "compacted_and_patched.json", Encoding.UTF8.GetBytes(new JsonObject
        {
            ["BigMod.esp"] = new JsonArray("bigmod.esp", "depmod.esp",
                "meshes\\actors\\character\\facegendata\\facegeom\\bigmod.esp\\00001234.nif",
                "meshes\\actors\\character\\facegendata\\facegeom\\bigmod.esp\\00000001.nif"),
        }.ToJsonString()));
        Put(data, "Form_ID_Maps/bigmod.esp_FormIdMap.txt", Encoding.ASCII.GetBytes("34120001|01000001\n01080001|01080001\n"));
        Put(data, "ESLifier.log", Encoding.ASCII.GetBytes("Possible missing patcher for: SKSE\\Plugins\\Odd\\bigmod.cfg\n"));
        var output = Path.Combine(mods, "ESLifier Output");
        Put(output, "BigMod.esp", Plugin(["Skyrim.esm"], [("NPC_", 0x0001), ("NPC_", 0x0801), ("WRLD", 0x0802)], light: true));
        Put(output, "SmallMod.esp", Plugin(["Skyrim.esm"], [("MISC", 0x0800), ("MISC", 0x0FFF)], light: true));
        Put(output, "DepMod.esp", Plugin(["Skyrim.esm", "BigMod.esp"], [("MISC", 0x0900)]));
        Put(output, "meshes/actors/character/facegendata/facegeom/BigMod.esp/00000001.nif", Encoding.ASCII.GetBytes("face"));
        // a plugin whose own mod is gone (issue 143)
        Put(output, "Gone.esp", Plugin(["Skyrim.esm"], [], light: true));

        var tools = Directory.CreateTempSubdirectory("concord-esl-tools-").FullName;
        ToolFinder.ConcordDirOverride = tools;
        try
        {
            var (code, text) = sb.Run("eslifier", "check", "--eslifier", esl);
            Assert.Equal(2, code, "something is missing: " + text);
            var r = Concord.Core.Util.Json.Read<JsonObject>(sb.State("eslifier-check.json"))!;
            var rows = r["rows"]!.AsArray().Select(x => (State: x!["state"]!.GetValue<string>(), Line: x["line"]!.GetValue<string>())).ToList();
            bool Has(string state, string words) => rows.Any(x => x.State == state && x.Line.Contains(words));
            Assert.True(Has("ok", "BigMod.esp is light"), "the compacted plugin is light in the output");
            Assert.True(Has("ok", "SmallMod.esp is light"), "the flagged plugin is light");
            Assert.True(Has("missing", "DepTwo.esp uses BigMod.esp"), "the unpatched dependent from the plan: " + string.Join(" / ", rows));
            Assert.False(Has("missing", "DepMod.esp uses"), "the patched dependent is fine");
            Assert.True(Has("missing", "FaceGen or voice"), "the voice file has no copy under the new number");
            Assert.True(rows.Any(x => x.State == "missing" && x.Line.Contains("bigmodtopic_00001234_1.fuz")), "names the voice file");
            Assert.True(Has("stale", "Gone.esp"), "an output plugin whose mod is gone");
            Assert.True(Has("ok", "Every file of the output wins"), "the output mod is last");
            Assert.True(Has("warn", "missing patchers"), "the log's unpatched files");
            Assert.Equal(1, r["log_lines"]!.AsArray().Count, "one log line");
        }
        finally
        {
            ToolFinder.ConcordDirOverride = null;
            Directory.Delete(tools, true);
        }

        // the output untucked: said, and nothing it made counts
        File.WriteAllLines(Path.Combine(root, "profiles", "Test", "modlist.txt"),
            File.ReadAllLines(Path.Combine(root, "profiles", "Test", "modlist.txt")).Select(l => l == "+ESLifier Output" ? "-ESLifier Output" : l));
        var off = EslifierCheck.Run(new Instance(root).Profile("Test"), data, output, null, null);
        Assert.True(off.Rows.Any(x => x.State == "missing" && x.Line.Contains("not ticked")), "the output mod is off");
        Assert.True(off.Rows.Any(x => x.State == "warn" && x.Line.Contains("No Concord plan")), "no plan: dependents read now");
        Assert.True(off.Rows.Any(x => x.State == "missing" && x.Line.Contains("DepTwo.esp")), "still found from the profile");
    }

    [Test]
    public static void Form_id_map_and_id_places()
    {
        var dir = Directory.CreateTempSubdirectory("concord-esl-").FullName;
        try
        {
            var f = Path.Combine(dir, "x_FormIdMap.txt");
            File.WriteAllText(f, "34120001|01000001\nbad\n");
            var map = EslifierCheck.ReadFormIdMap(f)!;
            Assert.Equal("000001", map["001234"], "little-endian bytes, master byte last");
            Assert.Equal(1, map.Count, "a bad line is skipped");
            Assert.Null(EslifierCheck.ReadFormIdMap(Path.Combine(dir, "none.txt")), "no map");
        }
        finally { Directory.Delete(dir, true); }
        const string face = "meshes/actors/character/facegendata/facegeom/bigmod.esp/00001234.nif";
        Assert.Equal("001234", face.Substring(EslifierCheck.IdSpan(face, "bigmod.esp"), 6), "FaceGen: the last six digits");
        const string voice = "sound/voice/bigmod.esp/malecommoner/topic_00001234_1.fuz";
        Assert.Equal("001234", voice.Substring(EslifierCheck.IdSpan(voice, "bigmod.esp"), 6), "voice: before the last underscore");
        Assert.Equal(-1, EslifierCheck.IdSpan("textures/rock.dds", "bigmod.esp"), "other files");
    }
}
