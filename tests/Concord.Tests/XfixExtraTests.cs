using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Xfix;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>The opt-in Relevel Gear port (Duke + UESP tables) and the UDR read side + override planner, on synthetic models
/// and plugins built byte by byte in temp folders.</summary>
public static class XfixExtraTests
{
    private static string Dir() => Directory.CreateTempSubdirectory("concord-xfix-extra-").FullName;

    // ---- Relevel Gear on in-memory models ----

    private static RgItem Weap(ulong key, string name, string kw, int anim = 1, bool ench = false, float wt = 0, int val = 0, int dmg = 0, params string[] more) =>
        new(key, "WEAP", name.Replace(" ", ""), name, [kw, .. more], ench, -1, 0, anim, wt, val, dmg, "Test.esm", $"test.esm:{key:X6}");

    private static RgItem Armo(ulong key, string name, string kw, int type, uint fp, float wt = 0, int val = 0, int ar = 0, params string[] more) =>
        new(key, "ARMO", name.Replace(" ", ""), name, [kw, .. more], false, type, fp, -1, wt, val, ar, "Test.esm", $"test.esm:{key:X6}");

    private static RgList Lst(ulong key, string edid, params (int Level, ulong Ref)[] entries) =>
        new(key, edid, 0, entries.Select(e => new RgEntry(e.Level, e.Ref, 1)).ToList(), "Test.esm");

    private static RelevelModel Model(IEnumerable<RgItem> items, params RgList[] lists)
    {
        var m = new RelevelModel();
        foreach (var i in items) m.Items[i.Key] = i;
        foreach (var l in lists) m.Lists[l.Key] = l;
        return m;
    }

    private static readonly RgItem IronSword = Weap(0x10, "Iron Sword", "WeapMaterialIron", wt: 9, val: 25, dmg: 7);
    private static readonly RgItem SteelSword = Weap(0x11, "Steel Sword", "WeapMaterialSteel", wt: 10, val: 45, dmg: 8);
    private static readonly RgItem DaedricSwordFire = Weap(0x12, "Daedric Sword of Burning", "WeapMaterialDaedric", ench: true, wt: 16, val: 1250, dmg: 14);
    private static readonly RgItem ElvenCuirass = Armo(0x13, "Elven Armor", "ArmorMaterialElven", 0, 0x4, wt: 4, val: 225, ar: 2900);
    private static readonly RgItem Warhammer = Weap(0x14, "Ebony Warhammer", "WeapMaterialEbony", anim: 6, wt: 30, val: 1725, dmg: 25, more: "WeapTypeWarhammer");

    private static string Levels(RelevelResult r) =>
        string.Join("|", r.Changes.Select(c => $"{c.Index}:{c.From}->{c.To}{(c.Change == "remove" ? " remove" : "")}"));

    [Test]
    public static void Relevel_material_tiers_match_the_UESP_tables()
    {
        Assert.Equal(1, RelevelGear.WeaponLevels["Iron"], "Iron weapons from level 1");
        Assert.Equal(10, RelevelGear.WeaponLevels["Steel"], "Steel 10");
        Assert.Equal(25, RelevelGear.WeaponLevels["Dwarven"], "Dwarven 25");
        Assert.Equal(30, RelevelGear.WeaponLevels["Elven"], "Elven 30");
        Assert.Equal(20, RelevelGear.WeaponLevels["Orcish"], "Orcish 20");
        Assert.Equal(65, RelevelGear.WeaponLevels["Ebony"], "Ebony 65");
        Assert.Equal(60, RelevelGear.WeaponLevels["Glass"], "Glass 60");
        Assert.Equal(75, RelevelGear.WeaponLevels["Daedric"], "Daedric 75");
        Assert.Equal((1, "L"), RelevelGear.ArmorLevels["Hide"], "Hide / Fur light 1");
        Assert.Equal((5, "L"), RelevelGear.ArmorLevels["Leather"], "Leather 5");
        Assert.Equal((30, "L"), RelevelGear.ArmorLevels["Scaled"], "Scaled 30");
        Assert.Equal((65, "H"), RelevelGear.ArmorLevels["Dragonplate"], "Dragonplate heavy 65");
        Assert.Equal((75, "L"), RelevelGear.ArmorLevels["Dragonscale"], "Dragonscale light 75");
        Assert.Equal((65, "H"), RelevelGear.ArmorLevels["StalhrimHeavy"], "Stalhrim heavy 65");
        Assert.Equal((75, "H"), RelevelGear.ArmorLevels["Daedric"], "Daedric heavy 75");
        Assert.Equal("Hide", RelevelGear.ArmorKeywords["ArmorMaterialHide"], "keyword -> group");
        Assert.Equal((16.0, 1250, 14.0), RelevelGear.WeaponStats["Daedric|Sword"], "UESP Daedric sword stats");
        Assert.Equal((50.0, 3200, 49.0), RelevelGear.ArmorStats["Daedric|Body"], "UESP Daedric armor stats");
        Assert.True(RelevelGear.NameMatch("~guard", "guard armor") && !RelevelGear.NameMatch("~guard", "dawnguard armor"), "~ = whole word");
        Assert.Equal("Warhammer", RelevelGear.WeapKind(Warhammer), "two-handed axe + WeapTypeWarhammer");
        Assert.Equal("Body", RelevelGear.ArmorSlot(ElvenCuirass), "body slot from first person flags");
    }

    [Test]
    public static void Relevel_level_scale_round_up_and_enchanted_offset()
    {
        var s = new RelevelSettings();
        Assert.Equal(75, RelevelGear.ScaledLevel(75, s), "scale 1: as listed");
        Assert.Equal(1, RelevelGear.ScaledLevel(1, new RelevelSettings { LevelScale = 3 }), "level 1 stays 1");
        Assert.Equal(38, RelevelGear.ScaledLevel(75, new RelevelSettings { LevelScale = 0.5 }), "0.5 = Daedric around 38 (Duke's note)");
        Assert.Equal(40, RelevelGear.ScaledLevel(75, new RelevelSettings { LevelScale = 0.5, RoundUpTo = 5 }), "rounded up to a multiple of 5");
        Assert.Equal(10, RelevelGear.ScaledLevel(10, new RelevelSettings { RoundUpTo = 5 }), "a multiple stays");

        var list = Lst(0x100, "LItemWeapons", (5, IronSword.Key), (1, SteelSword.Key), (1, DaedricSwordFire.Key), (1, ElvenCuirass.Key));
        var m = Model([IronSword, SteelSword, DaedricSwordFire, ElvenCuirass], list);
        var r = RelevelGear.Run(m, new RelevelSettings());
        Assert.False(r.Halted, "every material known");
        Assert.Equal("0:5->1|1:1->10|2:1->76|3:1->20", Levels(r), "material levels; enchanted Daedric = 75 + 1");
        Assert.Equal(1, r.ListsChanged, "one list");
        var r2 = RelevelGear.Run(m, new RelevelSettings { LevelScale = 0.5, RoundUpTo = 5, EnchantedOffset = 3 });
        Assert.Equal("0:5->1|1:1->5|2:1->43|3:1->10", Levels(r2), "scaled, rounded to 5, enchanted +3");
    }

    [Test]
    public static void Relevel_adjusts_item_stats_only_when_asked_and_skips_uniques()
    {
        var off = Weap(0x20, "Iron Sword", "WeapMaterialIron", wt: 12, val: 99, dmg: 3);
        var unique = Weap(0x21, "Chillrend", "WeapMaterialGlass", wt: 1, val: 1, dmg: 1, more: "MagicDisallowEnchanting");
        var cuirass = Armo(0x22, "Glass Armor", "ArmorMaterialGlass", 0, 0x4, wt: 1, val: 1, ar: 100);
        var m = Model([off, unique, cuirass, IronSword], Lst(0x100, "LItemMixed", (1, off.Key), (60, unique.Key), (60, cuirass.Key), (1, IronSword.Key)));
        var r = RelevelGear.Run(m, new RelevelSettings());
        Assert.Equal("Iron Sword 12->9 99->25 3->7|Glass Armor 1->7 1->900 100->3800",
            string.Join("|", r.Stats.Select(s => $"{s.Label.Split(" [")[0]} {s.WeightFrom}->{s.WeightTo} {s.ValueFrom}->{s.ValueTo} {s.ThirdFrom}->{s.ThirdTo}")),
            "UESP stats (armor rating x100); the unique and the item already right untouched");
        Assert.Equal(0, RelevelGear.Run(m, new RelevelSettings { AdjustItemStats = false }).Stats.Count, "AdjustItemStats off");
    }

    [Test]
    public static void Relevel_skips_use_all_tiered_and_unique_lists()
    {
        var kit = new RgList(0x100, "NPCKitWeapons", 4, [new RgEntry(5, IronSword.Key, 1)], "Test.esm");
        var tier1 = Weap(0x30, "Nightingale Blade", "WeapMaterialEbony");
        var tier2 = Weap(0x31, "Nightingale Blade", "WeapMaterialEbony");
        var tiered = Lst(0x101, "TGNightingaleBladeList", (5, tier1.Key), (20, tier2.Key));
        var artifact = Weap(0x32, "Mace of Molag Bal", "WeapMaterialDaedric", anim: 4, more: "DaedricArtifact");
        var shrine = Lst(0x102, "DA_MolagReward", (1, artifact.Key));
        var m = Model([IronSword, tier1, tier2, artifact], kit, tiered, shrine);
        var r = RelevelGear.Run(m, new RelevelSettings());
        Assert.Equal(0, r.Changes.Count, "all three lists left alone");
        Assert.Equal(3, r.ListsSkipped, "three skipped");
        Assert.Contains("Use All", string.Join("|", r.Skipped.Select(s => s.Reason)), "reason named");
        var open = RelevelGear.Run(m, new RelevelSettings { SkipUseAllLists = false, SkipTieredUniqueLists = false });
        Assert.Equal(3, open.ListsChanged, "with both off every list changes");
    }

    [Test]
    public static void Relevel_boss_and_unique_word_filters()
    {
        var named = Weap(0x40, "Grimsever", "WeapMaterialSteel");
        var random = Lst(0x100, "LItemBanditWeapons", (1, IronSword.Key), (3, named.Key));
        var boss = Lst(0x101, "LItemBossWeapons", (1, IronSword.Key), (3, named.Key));
        var m = Model([IronSword, named], random, boss);
        var s = new RelevelSettings { Ledger = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [named.LedgerKey] = -2 } };
        var r = RelevelGear.Run(m, s);
        Assert.Equal("1:3->3 remove", Levels(r), "a ledger-named item leaves the random list; the boss list keeps it");
        var skip = RelevelGear.Run(m, new RelevelSettings { SkipListWords = "Boss;Unique" });
        Assert.Equal(1, skip.ListsSkipped, "SkipListWords leaves the boss list alone");
        Assert.True(skip.Changes.All(c => c.List == random.Key), "only the random list changes");
        Assert.True(RelevelGear.ContainsAnyWord("DLC2DragonPriestBossList", "x;dragonpriest"), "words are case-insensitive substrings");
    }

    [Test]
    public static void Relevel_sublists_take_their_lowest_level_up_to_the_depth_cap()
    {
        var leaf = Lst(0x103, "Leaf", (1, SteelSword.Key));
        var mid = Lst(0x102, "Mid", (1, leaf.Key));
        var top = Lst(0x101, "Top", (1, mid.Key), (2, IronSword.Key));
        var m = Model([IronSword, SteelSword], top, mid, leaf);
        var r = RelevelGear.Run(m, new RelevelSettings());
        Assert.Equal("0:1->10|1:2->1", Levels(r.Changes.Where(c => c.List == top.Key)), "the sub-list entry gets 10 (Steel, two lists down)");
        var capped = RelevelGear.Run(m, new RelevelSettings { SublistDepth = 1 });
        Assert.Equal("1:2->1", Levels(capped.Changes.Where(c => c.List == top.Key)), "SublistDepth 1: Mid cannot look into Leaf, its entry is left alone");
        var loop = Lst(0x104, "Loop", (1, 0x105));
        var loop2 = Lst(0x105, "Loop2", (1, 0x104));
        Assert.Equal(0, RelevelGear.Run(Model([], loop, loop2), new RelevelSettings()).Changes.Count, "a list loop ends");
    }

    private static string Levels(IEnumerable<RgLevelChange> c) => string.Join("|", c.Select(x => $"{x.Index}:{x.From}->{x.To}"));

    [Test]
    public static void Relevel_halts_on_unknown_material_with_a_needs_classification_list()
    {
        var odd = Weap(0x50, "Mithril Sword", "WeapMaterialMithrilX");
        var bare = Weap(0x51, "Stick", "SomeKeyword");
        var m = Model([odd, bare, IronSword], Lst(0x100, "LItemWeapons", (1, odd.Key), (1, bare.Key), (5, IronSword.Key)));
        var r = RelevelGear.Run(m, new RelevelSettings());
        Assert.True(r.Halted, "stopped");
        Assert.Equal(0, r.Changes.Count, "nothing planned");
        Assert.Equal("WEAP WeapMaterialMithrilX 1", string.Join("|", r.Unknown.Select(u => $"{u.Sig} {u.Keyword} {u.Count}")), "the unknown keyword");
        Assert.Equal(1, r.NoMaterial.Count, "the stick has no material keyword");
        var text = string.Join("\n", RelevelGear.NeedsClassification(r));
        Assert.Contains("Weapon keyword: WeapMaterialMithrilX", text, "Needs Classification");
        Assert.Contains("Mithril Sword", text, "with a sample");
        Assert.Contains("stopped", RelevelGear.Summary(r), "plain words");
        var go = RelevelGear.Run(m, new RelevelSettings { HaltOnUnknownMaterial = false });
        Assert.Equal("2:5->1", Levels(go), "not halting: known gear releveled, unknown left alone");
        Assert.True(RelevelGear.Run(m, new RelevelSettings { HaltOnUnknownMaterial = false, HaltOnNoMaterial = true }).Halted, "HaltOnNoMaterial");
        var user = new RelevelSettings();
        user.UserWeapon["WeapMaterialMithrilX"] = "Steel";
        Assert.Equal("0:1->10|2:5->1", Levels(RelevelGear.Run(m, user)), "classified by the user: Steel");
        var own = new RelevelSettings();
        own.UserWeapon["WeapMaterialMithrilX"] = "#33";
        Assert.Equal("0:1->33|2:5->1", Levels(RelevelGear.Run(m, own)), "an own level");
    }

    [Test]
    public static void Relevel_plan_keeps_lists_sorted_by_level()
    {
        var list = Lst(0x100, "LItemWeapons", (1, SteelSword.Key), (5, IronSword.Key));
        var m = Model([IronSword, SteelSword], list);
        var r = RelevelGear.Run(m, new RelevelSettings { AdjustItemStats = false });
        var ops = RelevelGear.Ops(m, r);
        Assert.Equal(1, ops.Count, "one part");
        Assert.Equal("Entries[0].Data.Reference=00000010|Entries[1].Data.Level=10|Entries[1].Data.Reference=00000011",
            string.Join("|", ops[0].Select(o => $"{o["field_path"]}={o["value"]}")), "rewritten in level order: Iron (1) moves into the first slot, Steel 10 second");
        var js = RelevelGear.ToJson(m, r, new RelevelSettings());
        Assert.Equal(true, js["dryRun"]!.GetValue<bool>(), "dry run by default");
        Assert.Equal(false, js["pluginsEdited"]!.GetValue<bool>(), "never edits a plugin");
        Assert.Contains("UESP", js["credit"]!.ToString(), "UESP credited");
        Assert.Contains("nicktheduke", js["credit"]!.ToString(), "Duke credited");
        Assert.Contains("Loot Patcher", js["alternative"]!.ToString(), "the alternative named");
    }

    // ---- Relevel Gear from plugin files ----

    private static byte[] U16(ushort v) => [(byte)v, (byte)(v >> 8)];

    private static byte[] WeapRec(uint id, string edid, string name, uint kw, byte anim, uint value, float weight, ushort dmg) =>
        Record("WEAP", id, Cat(Sub("EDID", Z(edid)), Sub("FULL", Z(name)), Sub("KSIZ", U32(1)), Sub("KWDA", U32(kw)),
            Sub("DATA", Cat(U32(value), F32(weight), U16(dmg))), Sub("DNAM", [anim, .. new byte[99]])));

    private static byte[] ArmoRec(uint id, string edid, string name, uint kw, uint fp, uint type, uint value, float weight, uint ar) =>
        Record("ARMO", id, Cat(Sub("EDID", Z(edid)), Sub("FULL", Z(name)), Sub("BOD2", U32(fp, type)), Sub("KSIZ", U32(1)), Sub("KWDA", U32(kw)),
            Sub("DATA", Cat(U32(value), F32(weight))), Sub("DNAM", U32(ar))));

    private static byte[] LvliRec(uint id, string edid, byte flags, params (ushort Level, uint Ref)[] entries) =>
        Record("LVLI", id, Cat([Sub("EDID", Z(edid)), Sub("LVLF", [flags]), Sub("LLCT", [(byte)entries.Length]),
            .. entries.Select(e => Sub("LVLO", Cat(U16(e.Level), U16(0), U32(e.Ref), U16(1), U16(0))))]));

    private static string GearPlugin(string d)
    {
        new EspBuilder()
            .Top("KYWD", Record("KYWD", 0x800, Sub("EDID", Z("WeapMaterialIron"))), Record("KYWD", 0x801, Sub("EDID", Z("WeapMaterialDaedric"))),
                Record("KYWD", 0x802, Sub("EDID", Z("ArmorMaterialHide"))), Record("KYWD", 0x803, Sub("EDID", Z("WeapMaterialNewThing"))))
            .Top("WEAP", WeapRec(0x810, "IronSword", "Iron Sword", 0x800, 1, 25, 9, 7), WeapRec(0x811, "DaedricSword", "Daedric Sword", 0x801, 1, 1250, 16, 14))
            .Top("ARMO", ArmoRec(0x812, "ArmorHideCuirass", "Hide Armor", 0x802, 0x4, 0, 50, 5, 2000))
            .Top("LVLI", LvliRec(0x820, "LItemWeaponsAll", 0, (1, 0x811), (3, 0x810), (1, 0x812)))
            .Save(d, "Gear.esm");
        // a mod gives the Iron Sword an unknown material and overrides nothing else
        new EspBuilder().Master("Gear.esm")
            .Top("WEAP", WeapRec(0x810, "IronSword", "Iron Sword", 0x803, 1, 25, 9, 7))
            .Save(d, "Mod.esp");
        return d;
    }

    [Test]
    public static void Relevel_reads_winning_gear_and_lists_from_plugin_files()
    {
        var d = GearPlugin(Dir());
        var lo = XfixLoadOrder.Build(new[] { "Gear.esm" }.Select(n => (n, Path.Combine(d, n))));
        var m = RelevelGear.Read(lo);
        Assert.Equal(3, m.Items.Count, "two weapons, one armor");
        Assert.Equal(1, m.Lists.Count, "one list");
        Assert.Equal("WeapMaterialDaedric", m.Items[XfixLoadOrder.Key(0, 0x811)].Keywords[0], "keyword EditorIDs resolved");
        var r = RelevelGear.Run(m, new RelevelSettings());
        Assert.Equal("0:1->75|1:3->1", Levels(r), "Daedric 75, Iron 1, Hide already 1");
        Assert.Contains("LIST LItemWeaponsAll [00000820] (Gear.esm)", string.Join("\n", RelevelGear.LogLines(m, r, new RelevelSettings())), "log names the list");

        var lo2 = XfixLoadOrder.Build(new[] { "Gear.esm", "Mod.esp" }.Select(n => (n, Path.Combine(d, n))));
        var r2 = RelevelGear.Run(RelevelGear.Read(lo2), new RelevelSettings());
        Assert.True(r2.Halted, "the winning Iron Sword now has an unknown material");
        Assert.Equal("WeapMaterialNewThing", r2.Unknown[0].Keyword, "named for classification");
    }

    // ---- CLI ----

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    [Test]
    public static void Relevel_refuses_without_the_opt_in_flag()
    {
        var d = GearPlugin(Dir());
        var outDir = Path.Combine(d, "out");
        var (code, text) = Cli("xfix", "relevel", "--plugins", Path.Combine(d, "Gear.esm"), "--out", outDir);
        Assert.True(code != 0, "refused");
        Assert.Contains("opt-in only", text, "says why");
        Assert.Contains("game balance", text, "plain words: it changes balance");
        Assert.Contains("--opt-in-relevel", text, "names the flag");
        Assert.Contains("Loot Patcher", text, "names the alternative");
        Assert.False(Directory.Exists(outDir), "nothing read, nothing written");
    }

    [Test]
    public static void Relevel_cli_previews_with_plain_words_json_and_a_manifest_on_request()
    {
        var d = GearPlugin(Dir());
        var gear = Path.Combine(d, "Gear.esm");
        var outDir = Path.Combine(d, "out");
        var (code, text) = Cli("xfix", "relevel", "--opt-in-relevel", "--plugins", gear, "--out", outDir);
        Assert.Equal(0, code, text);
        Assert.Contains("2 entries releveled", text, "plain-word summary");
        Assert.Contains("Dry run", text, "a preview");
        Assert.True(File.Exists(Path.Combine(outDir, "report.md")) && File.Exists(Path.Combine(outDir, "relevel-plan.json")), "report + plan");
        Assert.False(Directory.EnumerateFiles(outDir, "*.ops.json").Any(), "no manifest on a dry run");

        var (jc, jt) = Cli("xfix", "relevel", "--opt-in-relevel", "--plugins", gear, "--scale", "0.5", "--round-up", "5", "--enchanted-offset", "2", "--json");
        Assert.Equal(0, jc, jt);
        var js = JsonNode.Parse(jt[jt.IndexOf('{')..])!;
        Assert.Equal(40, js["settings"]!["daedricLevel"]!.GetValue<int>(), "scale 0.5 rounded up to 5");
        Assert.Equal(40, js["changes"]![0]!["to"]!.GetValue<int>(), "Daedric sword at 40");

        var out2 = Path.Combine(d, "out2");
        var (pc, pt) = Cli("xfix", "relevel", "--opt-in-relevel", "--write-plan", "--plugins", gear, "--out", out2);
        Assert.Equal(0, pc, pt);
        Assert.Contains("Entries[2].Data.Level", File.ReadAllText(Path.Combine(out2, RelevelGear.PatchBase + ".ops.json")), "houseCARL manifest");

        var (hc, ht) = Cli("xfix", "relevel", "--opt-in-relevel", "--plugins", gear + ";" + Path.Combine(d, "Mod.esp"), "--out", Path.Combine(d, "out3"));
        Assert.Equal(3, hc, "halted: exit 3");
        Assert.Contains("stopped", ht, "plain words");
        Assert.True(File.Exists(Path.Combine(d, "out3", "Relevel Gear - Needs Classification.txt")), "Needs Classification written");

        var (bc, bt) = Cli("xfix", "relevel", "--opt-in-relevel", "--plugins", gear, "--scale", "zero");
        Assert.True(bc != 0 && bt.Contains("--scale"), "a bad number is refused");
    }

    // ---- UDR ----

    private static byte[] Refr(string sig, uint id, uint baseRaw, float z, uint flags = 0, params byte[][] extra) =>
        Record(sig, id, Cat([Sub("NAME", U32(baseRaw)), .. extra, Sub("DATA", F32(100, 200, z, 0, 0, 0))]), flags);

    private static byte[] Deleted(string sig, uint id) => Record(sig, id, [], EspRecord.FlagDeleted);

    private static string UdrPlugins(string d)
    {
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock"))))
            .Interior(0x900, Sub("EDID", Z("TestRoom")),
                Refr("REFR", 0x901, 0x800, 50, 0, Sub("XESP", U32(0x14, 0))),
                Refr("ACHR", 0x902, 0x800, 60),
                Refr("REFR", 0x903, 0x800, 70),
                Refr("PGRE", 0x905, 0x800, 80),
                Record("NAVM", 0x904, Sub("NVNM", new byte[20])))
            .Save(d, "Base.esm");
        new EspBuilder().Master("Base.esm")
            .Interior(0x900, Sub("EDID", Z("TestRoom")),
                Deleted("REFR", 0x901), Deleted("ACHR", 0x902), Deleted("PGRE", 0x905), Deleted("NAVM", 0x904), Deleted("REFR", 0x01000A00))
            .Save(d, "Cleaner.esp");
        // a later plugin brings the PGRE back: its winner is not deleted
        new EspBuilder().Master("Base.esm")
            .Interior(0x900, Sub("EDID", Z("TestRoom")), Refr("PGRE", 0x905, 0x800, 80))
            .Save(d, "Restore.esp");
        return d;
    }

    private static XfixLoadOrder Order(string d, params string[] names) => XfixLoadOrder.Build(names.Select(n => (n, Path.Combine(d, n))));

    [Test]
    public static void Udr_finds_deleted_refs_and_keeps_deleted_navmeshes_apart()
    {
        var d = UdrPlugins(Dir());
        var lo = Order(d, "Base.esm", "Cleaner.esp", "Restore.esp");
        var r = UdrCheck.Run(lo);
        Assert.Equal("ACHR 00000902|REFR 00000901|REFR 01000A00", string.Join("|", r.Udrs.Select(f => $"{f.Sig} {lo.FormKey(f.Record)}").Order()),
            "deleted REFR / ACHR winners; the restored PGRE is not one");
        Assert.Equal(1, r.DeletedNavmeshes.Count, "the deleted NAVM is listed apart");
        Assert.True(r.DeletedNavmeshes[0].Plan.Count == 0 && r.DeletedNavmeshes[0].Action.Contains("Navmesh Doctor"), "never planned: Navmesh Doctor");
        Assert.Equal("3 deleted refs (UDRs) across 1 plugins; 1 deleted NAVMs flagged for Navmesh Doctor (2 planned as overrides, 1 left alone).",
            UdrCheck.Summary(r), "plain-word summary");
        var own = r.Udrs.Single(f => f.Record == XfixLoadOrder.Key(1, 0xA00));
        Assert.True(own.Plan.Count == 0 && own.Source == "", "a ref with no earlier version is reported only");
        var refr = r.Udrs.Single(f => f.Record == XfixLoadOrder.Key(0, 0x901));
        Assert.Equal("Cleaner.esp", refr.Winner, "winning plugin");
        Assert.Equal("Base.esm", refr.Source, "restored from the last version that is not deleted");
        Assert.Equal("TestRoom", refr.CellLabel, "cell context");
        Assert.Contains("clear Enable Parent", string.Join("|", refr.Plan), "XESP cleared");
        Assert.False(r.Udrs.Single(f => f.Record == XfixLoadOrder.Key(0, 0x902)).Plan.Any(p => p.Contains("Enable Parent")), "no XESP, nothing to clear");
    }

    [Test]
    public static void Udr_plan_undeletes_disables_and_sinks_without_touching_the_originals()
    {
        var d = UdrPlugins(Dir());
        var before = Directory.GetFiles(d).ToDictionary(f => f, File.ReadAllBytes);
        var lo = Order(d, "Base.esm", "Cleaner.esp", "Restore.esp");
        var r = UdrCheck.Run(lo);
        var js = UdrCheck.ToJson(lo, r, plan: true);
        Assert.Equal(false, js["originalsEdited"]!.GetValue<bool>(), "the originals are never edited");
        Assert.Equal(UdrCheck.PatchBase + ".esp", js["patch"]!.ToString(), "a Concord override plugin");
        var refr = js["refs"]!.AsArray().Single(x => x!["formId"]!.ToString() == "00000901")!;
        Assert.Equal("00000800", refr["flagsTo"]!.ToString(), "Initially Disabled set, Deleted cleared");
        Assert.Equal(true, refr["initiallyDisabled"]!.GetValue<bool>(), "initially disabled");
        Assert.Equal(true, refr["clearEnableParent"]!.GetValue<bool>(), "enable parent cleared");
        Assert.Equal("[100,200,-30000]", refr["positionTo"]!.ToJsonString(), "z -30000, x and y kept");
        Assert.Equal("[100,200,50]", refr["positionFrom"]!.ToJsonString(), "from the restored version");
        Assert.Equal(4, refr["steps"]!.AsArray().Count, "undelete, disable, clear enable parent, sink");
        Assert.Null(js["navmeshes"]![0]!["steps"], "no steps for a navmesh");
        Assert.True(Directory.GetFiles(d).All(f => before[f].AsSpan().SequenceEqual(File.ReadAllBytes(f))), "plugin files unchanged");
        Assert.Null(UdrCheck.ToJson(lo, r, plan: false)["refs"]![0]!["steps"], "no plan without --plan");
    }

    [Test]
    public static void Udr_clean_load_order_has_none()
    {
        var d = UdrPlugins(Dir());
        var lo = Order(d, "Base.esm", "Restore.esp");
        var r = UdrCheck.Run(lo);
        Assert.Equal(0, r.Findings.Count, "no deleted winners");
        Assert.Equal(5, r.Refs + r.Navmeshes, "four refs and a navmesh checked");
        Assert.Contains("0 UDRs", UdrCheck.Summary(r), "plain words");
    }

    [Test]
    public static void Udr_cli_prints_plain_words_and_json_and_writes_the_plan()
    {
        var d = UdrPlugins(Dir());
        var plugins = string.Join(";", new[] { "Base.esm", "Cleaner.esp", "Restore.esp" }.Select(n => Path.Combine(d, n)));
        var outDir = Path.Combine(d, "out");
        var (code, text) = Cli("xfix", "udr", "--plugins", plugins, "--plan", "--out", outDir);
        Assert.Equal(0, code, text);
        Assert.Contains("3 deleted refs (UDRs) across 1 plugins; 1 deleted NAVMs flagged for Navmesh Doctor", text, "summary");
        Assert.Contains("move z to -30000", text, "plan lines");
        Assert.True(File.Exists(Path.Combine(outDir, "udr-plan.json")) && File.Exists(Path.Combine(outDir, "UDR.csv")), "plan + CSV");
        Assert.Contains("Initially Disabled", File.ReadAllText(Path.Combine(outDir, "report.md")), "report");
        var (jc, jt) = Cli("xfix", "udr", "--plugins", plugins, "--json");
        Assert.Equal(0, jc, jt);
        var js = JsonNode.Parse(jt[jt.IndexOf('{')..])!;
        Assert.Equal(3, js["udrs"]!.GetValue<int>(), "JSON count");
        Assert.Equal(1, js["deletedNavmeshes"]!.GetValue<int>(), "JSON navmeshes");
        Assert.Equal(4, js["findings"]!.GetValue<int>(), "the window's keys: findings (refs and navmeshes)");
        Assert.Equal(3, js["counts"]!["udrs"]!.GetValue<int>(), "the window's keys: counts");
        Assert.Equal(4, js["items"]!.AsArray().Count, "the window's keys: the top items");
        Assert.Contains("deleted by", js["items"]![0]!.GetValue<string>(), "plain log words");
        Assert.False(js["written"]!.GetValue<bool>(), "nothing written");
        var (mc, mt) = Cli("xfix", "udr", "--plugins", Path.Combine(d, "Nope.esp"));
        Assert.True(mc != 0 && mt.Contains("no file"), "a missing plugin is named");
    }

    [Test]
    public static void Udr_cli_reads_the_workspace_profile()
    {
        using var sb = new Sandbox();
        UdrPlugins(Path.Combine(sb.Root, "mods", "Udr Mod"));
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"), "+Udr Mod\n+Config Mod\n+Dll Mod\n");
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "plugins.txt"), "*Base.esm\n*Cleaner.esp\n");
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "loadorder.txt"), "Base.esm\nCleaner.esp\n");
        var (code, text) = sb.Run("xfix", "udr", "--plan");
        Assert.Equal(0, code, text);
        Assert.Contains("4 deleted refs (UDRs) across 1 plugins", text, "the PGRE stays deleted without Restore.esp");
        Assert.True(Directory.EnumerateFiles(Path.Combine(sb.Ws, "xfix", "udr"), "udr-plan.json", SearchOption.AllDirectories).Any(), "run folder in the workspace");
    }
}
