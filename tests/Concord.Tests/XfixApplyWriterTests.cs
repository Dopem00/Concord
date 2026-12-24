using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Xfix;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>The xEdit ports' own override plugin writer (XfixPatchWriter) and its verifier, for Stacked Duplicates (P2a),
/// Clean Invalid Keywords (P2b), NPC Gear Duplicates (P3), Relevel Gear (P5, opt-in) and Z-Range (P6): synthetic Skyrim SE
/// plugins built byte by byte in temp folders; plan -> write -> verify, the patch loaded leaves nothing to fix, dry runs
/// write nothing, an input plugin is never overwritten, the verifier catches corruption, Relevel refuses without its
/// opt-in, and a ref a script, link or quest needs is never disabled.</summary>
public static class XfixApplyWriterTests
{
    private static string Dir() => Directory.CreateTempSubdirectory("concord-xfix-apply-").FullName;
    private static XfixLoadOrder Order(string d, params string[] names) => XfixLoadOrder.Build(names.Select(n => (n, Path.Combine(d, n))));
    private static string Arg(string d, params string[] names) => string.Join(",", names.Select(n => Path.Combine(d, n)));
    private static byte[] U16(ushort v) => [(byte)v, (byte)(v >> 8)];
    private static byte[] Edid(string s) => Sub("EDID", Z(s));
    private static uint Sg(string s) => EspRecords.Sig(s);

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    private static List<EspRecord> Records(string path)
    {
        var l = new List<EspRecord>();
        Assert.True(EspRecords.Walk(path, null, l.Add), "the patch walks to its end");
        return l;
    }

    private static Dictionary<string, byte[]> Snapshot(string d) => Directory.GetFiles(d).ToDictionary(f => f, File.ReadAllBytes);

    private static void Untouched(Dictionary<string, byte[]> before)
    {
        foreach (var (f, b) in before) Assert.True(b.SequenceEqual(File.ReadAllBytes(f)), $"{Path.GetFileName(f)} untouched");
    }

    /// <summary>Writes the plan to a new file in d and verifies it; returns the path.</summary>
    private static string WriteVerified(string d, XfixLoadOrder lo, XfixPatchPlan plan, string name)
    {
        var path = Path.Combine(d, name);
        Assert.Null(UdrPatchWriter.Refusal(path, lo), "a new file is accepted");
        Assert.True(plan.Bytes.Length > 0, "something to write: " + string.Join(" | ", plan.Preview(lo, path, true)));
        UdrPatchWriter.Write(path, plan.Bytes);
        var v = XfixPatchVerifier.Verify(path, lo, plan);
        Assert.True(v.Ok, string.Join("; ", v.Problems));
        Assert.True(v.Passed.Any(p => p.Contains("exactly the planned one")), "every record checked against the plan");
        Assert.True(v.Passed.Any(p => p.Contains("only the planned fields changed")), "and against the originals on disk");
        return path;
    }

    // ---- P2b Clean Invalid Keywords ----

    /// <summary>A.esm: a static and a weapon. Other.esm: a keyword and an enchantment. Mod.esp (masters Other, A: the reverse
    /// of the load order) wins the weapon with one good keyword and three bad ones, an enchantment and critical data.</summary>
    private static string KeywordPlugins(string d)
    {
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x801, Edid("Rock")))
            .Top("WEAP", Record("WEAP", 0x802, Cat(Edid("BadSword"), Sub("FULL", Z("Bad Sword")), Sub("KSIZ", U32(1)), Sub("KWDA", U32(0)))))
            .Save(d, "A.esm");
        new EspBuilder()
            .Top("KYWD", Record("KYWD", 0x800, Edid("WeapTypeSword")))
            .Top("ENCH", Record("ENCH", 0x801, Edid("EnchFire")))
            .Save(d, "Other.esm");
        new EspBuilder().Master("Other.esm").Master("A.esm")
            .Top("WEAP", Record("WEAP", 0x01000802, Cat(Edid("BadSword"), Sub("FULL", Z("Bad Sword")), Sub("EITM", U32(0x00000801)),
                Sub("KSIZ", U32(4)), Sub("KWDA", U32(0x00000800, 0, 0x01000801, 0x05000001)),
                Sub("DATA", Cat(U32(10), F32(2), U16(5))), Sub("DNAM", new byte[100]), Sub("CRDT", Cat(new byte[16], U32(0), new byte[4]))), compress: true))
            .Save(d, "Mod.esp");
        return d;
    }

    private static readonly string[] KwNames = ["A.esm", "Other.esm", "Mod.esp"];

    [Test]
    public static void Keywords_patch_removes_the_bad_entries_and_verifies()
    {
        var d = KeywordPlugins(Dir());
        var before = Snapshot(d);
        var lo = Order(d, KwNames);
        var r = InvalidKeywords.Run(lo);
        Assert.Equal(3, r.Findings.Count, "blank, not a keyword, not found");
        var plan = XfixPatchWriter.Keywords(lo, r, esl: true);
        Assert.Equal(3, plan.PlannedEdits, "three planned removals");
        Assert.Equal(3, plan.Edits, "all three written");
        Assert.Equal("A.esm|Other.esm", string.Join("|", plan.Masters), "masters in load order");
        var path = WriteVerified(d, lo, plan, "Keyword Patch.esp");

        var w = Records(path).Single(x => x.Signature == "WEAP");
        Assert.Equal(0x00000802u, w.FormId, "an override of A.esm's weapon");
        Assert.Equal(0x01000800u, BinaryPrimitives.ReadUInt32LittleEndian(w.Sub(Sg("KWDA"))!.Value.Span), "the good keyword, moved onto the patch's masters");
        Assert.Equal(4, w.Sub(Sg("KWDA"))!.Value.Length, "only it is left");
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(w.Sub(Sg("KSIZ"))!.Value.Span), "KSIZ follows");
        Assert.Equal(0x01000801u, BinaryPrimitives.ReadUInt32LittleEndian(w.Sub(Sg("EITM"))!.Value.Span), "the enchantment remapped");
        Assert.Equal("Bad Sword", w.Text(Sg("FULL")), "the name kept");
        Assert.Equal(10, w.Sub(Sg("DATA"))!.Value.Length, "the stats kept");
        Assert.True(w.Has(Sg("CRDT")) && w.Has(Sg("DNAM")), "every other field kept");
        Assert.True(EspHeader.Read(path).Light, "--esl sets the light flag");
        Untouched(before);

        var after = InvalidKeywords.Run(XfixLoadOrder.Build(KwNames.Append("Keyword Patch.esp").Select(n => (n, Path.Combine(d, n)))));
        Assert.Equal(0, after.Findings.Count, "with the patch loaded nothing is left to clean");
    }

    [Test]
    public static void Writer_dry_run_writes_nothing_and_keeps_the_xedit_card_keys()
    {
        var d = KeywordPlugins(Dir());
        var outPath = Path.Combine(d, "Dry.esp");
        var before = Snapshot(d);
        var (code, text) = Cli("xfix", "keywords", "--plugins", Arg(d, KwNames), "--out", outPath, "--dry-run");
        Assert.Equal(0, code, text);
        Assert.False(File.Exists(outPath), "no file on a dry run");
        Assert.Equal(before.Count, Directory.GetFiles(d).Length, "no temp file either");
        Assert.Contains("dry run: nothing written", text, "plain words");
        Assert.Contains("WEAP 00000802 BadSword (from Mod.esp): keyword entry 3 removed", text, "each edit named");
        Assert.Contains("the original plugins are not edited", text, "originals named");

        var (jc, jt) = Cli("xfix", "keywords", "--plugins", Arg(d, KwNames), "--out", outPath, "--dry-run", "--json");
        Assert.Equal(0, jc, jt);
        var j = JsonNode.Parse(jt[jt.IndexOf('{')..])!;
        foreach (var k in new[] { "port", "title", "credit", "summary", "counts", "findings", "items", "more", "report", "plan", "edits", "patches", "originalsEdited", "written" })
            Assert.True(j.AsObject().ContainsKey(k), $"the xEdit Checks card key {k} is still there");
        Assert.False(j["written"]!.GetValue<bool>(), "nothing written");
        Assert.False(j["originalsEdited"]!.GetValue<bool>(), "originals never edited");
        var pw = j["patchWrite"]!;
        Assert.True(pw["dryRun"]!.GetValue<bool>() && !pw["written"]!.GetValue<bool>(), "dry run in the additive patchWrite");
        Assert.Equal(3, pw["edits"]!.GetValue<int>(), "three edits previewed");
        Assert.False(File.Exists(outPath), "still no file");
        Untouched(before);

        // and for real: written, verified, the card says written
        var (wc, wt) = Cli("xfix", "keywords", "--plugins", Arg(d, KwNames), "--out", outPath, "--json");
        Assert.Equal(0, wc, wt);
        var wj = JsonNode.Parse(wt[wt.IndexOf('{')..])!;
        Assert.True(wj["written"]!.GetValue<bool>(), "written");
        Assert.True(wj["patchWrite"]!["verify"]!["ok"]!.GetValue<bool>(), "verified from disk");
        Assert.True(File.Exists(outPath), "the new file");
        Untouched(before);
    }

    [Test]
    public static void Writer_never_overwrites_an_input_or_an_existing_file()
    {
        var d = KeywordPlugins(Dir());
        var before = Snapshot(d);
        foreach (var target in new[] { "Mod.esp", "A.esm" })
        {
            var (code, text) = Cli("xfix", "keywords", "--plugins", Arg(d, KwNames), "--out", Path.Combine(d, target));
            Assert.True(code != 0, text);
            Assert.Contains("input plugins", text, $"{target}: says why");
        }
        File.WriteAllText(Path.Combine(d, "Old.esp"), "x");
        var (c2, t2) = Cli("xfix", "stacked", "--plugins", Arg(d, KwNames), "--out", Path.Combine(d, "Old.esp"));
        Assert.True(c2 != 0 && t2.Contains("already exists"), t2);
        Assert.Equal("x", File.ReadAllText(Path.Combine(d, "Old.esp")), "an existing file is not overwritten");
        var (c3, t3) = Cli("xfix", "keywords", "--plugins", Arg(d, KwNames), "--out", Path.Combine(d, "P.esp"), "--apply");
        Assert.True(c3 != 0 && t3.Contains("pick one"), "--apply (houseCARL) and --out PATCH.esp (Concord) are one or the other: " + t3);
        Untouched(before);
    }

    [Test]
    public static void Verifier_catches_corruption_and_unplanned_edits()
    {
        var d = KeywordPlugins(Dir());
        var lo = Order(d, KwNames);
        var plan = XfixPatchWriter.Keywords(lo, InvalidKeywords.Run(lo), esl: false);
        var path = WriteVerified(d, lo, plan, "P.esp");
        var good = File.ReadAllBytes(path);
        int Find(string sig, int from = 0)
        {
            var s = Encoding.ASCII.GetBytes(sig);
            for (var i = from; i + 4 <= good.Length; i++) if (good.AsSpan(i, 4).SequenceEqual(s)) return i;
            return -1;
        }

        // a planned value changed: the keyword points somewhere else
        var b = (byte[])good.Clone();
        b[Find("KWDA") + 6] ^= 0x01;
        var v = XfixPatchVerifier.Verify(b, path, lo, plan);
        Assert.False(v.Ok, "a changed keyword");
        Assert.True(v.Problems.Any(p => p.Contains("not what the plan wrote")), string.Join("; ", v.Problems));

        // a field no edit touches changed: the name
        b = (byte[])good.Clone();
        b[Find("FULL") + 6] = (byte)'X';
        v = XfixPatchVerifier.Verify(b, path, lo, plan);
        Assert.True(v.Problems.Any(p => p.Contains("no planned edit touches")), "an unplanned edit is caught: " + string.Join("; ", v.Problems));

        // a header flag nobody planned
        b = (byte[])good.Clone();
        b[Find("WEAP", Find("GRUP") + 12) + 9] |= 0x08;   // 0x800 Initially Disabled
        v = XfixPatchVerifier.Verify(b, path, lo, plan);
        Assert.True(v.Problems.Any(p => p.Contains("flags")), "an unplanned flag: " + string.Join("; ", v.Problems));

        // a broken size
        b = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(Find("GRUP") + 4), 9999);
        Assert.True(XfixPatchVerifier.Verify(b, path, lo, plan).Problems.Any(p => p.Contains("bytes")), "a bad group size");

        // cut short
        Assert.False(XfixPatchVerifier.Verify(good[..^3], path, lo, plan).Ok, "a truncated file");

        // a record nobody planned: the same weapon renumbered to A.esm's static
        b = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(Find("WEAP", Find("GRUP") + 12) + 12), 0x00000801);
        v = XfixPatchVerifier.Verify(b, path, lo, plan);
        Assert.True(v.Problems.Any(p => p.Contains("not in the plan")) && v.Problems.Any(p => p.Contains("planned but not in the patch")),
            "an extra record and a missing one: " + string.Join("; ", v.Problems));

        Assert.True(XfixPatchVerifier.Verify(good, path, lo, plan).Ok, "the written file itself still verifies");
    }

    [Test]
    public static void Writer_leaves_out_records_it_cannot_copy_safely()
    {
        var d = Dir();
        new EspBuilder()
            .Top("WEAP",
                Record("WEAP", 0x800, Cat(Edid("Odd"), Sub("ZZZZ", U32(0x800)), Sub("KSIZ", U32(1)), Sub("KWDA", U32(0)))),
                Record("WEAP", 0x801, Cat(Edid("Named"), Sub("FULL", U32(7)), Sub("KSIZ", U32(1)), Sub("KWDA", U32(0)))))
            .Save(d, "L.esm");
        var bytes = File.ReadAllBytes(Path.Combine(d, "L.esm"));
        bytes[8] |= 0x80;   // localized
        File.WriteAllBytes(Path.Combine(d, "L.esm"), bytes);
        var lo = Order(d, "L.esm");
        var plan = XfixPatchWriter.Keywords(lo, InvalidKeywords.Run(lo), esl: false);
        Assert.Equal(0, plan.Records.Count, "nothing written");
        Assert.Equal(0, plan.Bytes.Length, "no bytes");
        Assert.True(plan.Skipped.Any(s => s.Why.Contains("field ZZZZ has a layout Concord does not know")), "an unknown field");
        Assert.True(plan.Skipped.Any(s => s.Why.Contains("localized plugin")), "a localized name");
        Assert.Contains("nothing to write", string.Join("\n", plan.Preview(lo, Path.Combine(d, "P.esp"), false)), "said in plain words");
    }

    [Test]
    public static void Field_layouts_read_script_properties_and_alternate_textures()
    {
        var vmad = Vmad(0x00000800);
        var offs = XfixFieldLayout.Vmad(vmad);
        Assert.NotNull(offs, "VMAD reads to its end");
        Assert.Equal(0x00000800u, BinaryPrimitives.ReadUInt32LittleEndian(vmad.AsSpan(offs![0])), "the object property's FormID");
        Assert.Null(XfixFieldLayout.Vmad([.. vmad, 1, 2, 3]), "trailing data (fragments): not known");
        var mods = Cat(U32(1), U32(3), Encoding.ASCII.GetBytes("abc"), U32(0x01000801), U32(2));
        Assert.Equal("11", string.Join(",", XfixFieldLayout.AltTextures(mods)!), "alternate texture set FormID");
        Assert.Equal("16", string.Join(",", XfixFieldLayout.Fids(Sg("WEAP"), Sg("CRDT"), new byte[24])!), "SSE critical data spell");
        Assert.Null(XfixFieldLayout.Fids(Sg("NPC_"), Sg("COED"), U32(0x01000801, 0x01000802, 0)), "owner data depends on the owner: not known");
        Assert.Equal("0", string.Join(",", XfixFieldLayout.Fids(Sg("LVLI"), Sg("COED"), U32(0x01000801, uint.MaxValue, 0))!), "no global and no rank: only the owner is a FormID");
        Assert.Equal("0,4,8", string.Join(",", XfixFieldLayout.Fids(Sg("ARMO"), Sg("MODL"), new byte[12])!), "ARMO MODL is armatures, not a path");
    }

    /// <summary>One script with one object property (format 2: unused, alias, FormID).</summary>
    private static byte[] Vmad(uint target) =>
        Cat(U16(5), U16(2), U16(1), U16(8), Encoding.ASCII.GetBytes("MyScript"), [0], U16(1), U16(6), Encoding.ASCII.GetBytes("Target"), [1, 1],
            U16(0), U16(0xFFFF), U32(target));

    // ---- P2a Stacked Duplicates ----

    private static byte[] Refr(uint id, uint baseRaw, float x, float y, float z, params byte[][] extra) =>
        Record("REFR", id, Cat([Sub("NAME", U32(baseRaw)), .. extra, Sub("DATA", F32(x, y, z, 0, 0, 0))]));

    private static string StackPlugins(string d)
    {
        new EspBuilder()
            .Top("STAT",
                Record("STAT", 0x800, Cat(Edid("RockA"), Sub("MODL", Z("Meshes\\Rock01.nif")))),
                Record("STAT", 0x801, Cat(Edid("RockB"), Sub("MODL", Z("rock01.nif")))))
            .Interior(0x900, Edid("Room"),
                Refr(0x901, 0x800, 100, 200, 300),
                Refr(0x902, 0x800, 500, 0, 0, Sub("XESP", U32(0x905, 0))),
                Refr(0x903, 0x800, 900, 0, 0, Sub("XOWN", U32(0x801))),
                Refr(0x904, 0x800, -400, 0, 0),
                Refr(0x905, 0x801, 0, 0, 1000))
            .Save(d, "A.esm");
        new EspBuilder().Master("A.esm")
            .Interior(0x900, Edid("Room"),
                Refr(0x01000A01, 0x801, 100.4f, 199.6f, 300),
                Refr(0x01000A02, 0x800, 500, 0, 0),
                Refr(0x01000A03, 0x800, 900, 0, 0, Edid("QuestRock")),
                Refr(0x01000A04, 0x800, -400, 0, 0, Edid("LinkedRock")))
            .Top("ACTI", Record("ACTI", 0x01000B00, Sub("XLKR", U32(0, 0x904))))
            .Save(d, "B.esp");
        return d;
    }

    [Test]
    public static void Stacked_patch_disables_losing_copies_and_never_a_protected_ref()
    {
        var d = StackPlugins(Dir());
        var before = Snapshot(d);
        var lo = Order(d, "A.esm", "B.esp");
        var r = StackedDuplicates.Run(lo);
        var plan = XfixPatchWriter.Stacked(lo, r, esl: false);
        Assert.Equal("00000901|00000903", string.Join("|", plan.Records.Select(x => lo.FormKey(x.Record)).Order()), "the two plain losing copies");
        Assert.Equal(2, plan.Protected.Count, "the enable-parent pair and the linked one are left alone");
        var preview = string.Join("\n", plan.Preview(lo, Path.Combine(d, "S.esp"), true));
        Assert.Contains("2 ref(s) never disabled because a script, link or quest needs them", preview, "the preview says which refs and why");
        Assert.Contains("00000904", preview, "the linked ref named");
        Assert.Contains("other records point at it", preview, "with its reason");
        Assert.Contains("00000902", preview, "the enable-parent ref named");
        Assert.Contains("Initially Disabled set", preview, "the edit in plain words");
        var path = WriteVerified(d, lo, plan, "S.esp");

        var recs = Records(path);
        Assert.Equal("A.esm", string.Join("|", EspHeader.Read(path).Masters), "one master");
        var refs = recs.Where(x => x.Signature == "REFR").ToList();
        Assert.Equal("901|903", string.Join("|", refs.Select(x => x.FormId.ToString("X")).Order()), "only the planned copies");
        Assert.True(refs.All(x => x.InitiallyDisabled && !x.Deleted), "Initially Disabled, never deleted");
        Assert.True(refs.All(x => BinaryPrimitives.ReadSingleLittleEndian(x.Sub(Sg("DATA"))!.Value.Span[8..]) != -30000f), "never moved");
        Assert.Equal(0x801u, BinaryPrimitives.ReadUInt32LittleEndian(refs.Single(x => x.FormId == 0x903).Sub(Sg("XOWN"))!.Value.Span), "every other field kept (ownership)");
        Assert.True(refs.All(x => x.ParentCell == 0x900), "inside the cell");
        Assert.True(recs.Any(x => x.Signature == "CELL" && x.Text(Sg("EDID")) == "Room"), "the cell copied");
        Untouched(before);

        var after = StackedDuplicates.Run(XfixLoadOrder.Build(new[] { "A.esm", "B.esp", "S.esp" }.Select(n => (n, Path.Combine(d, n)))));
        Assert.Equal(0, after.ToDisable, "with the patch loaded no losing copy is left");
    }

    [Test]
    public static void Stacked_writer_refuses_to_disable_a_ref_a_script_link_or_quest_needs()
    {
        var d = StackPlugins(Dir());
        var lo = Order(d, "A.esm", "B.esp");
        // a plan that asks for it anyway (an old manifest, a hand edit): the writer checks each copy once more
        var ops = new[] { "000902:A.esm", "000A03:B.esp" }.Select(id => new JsonObject
            { ["formid"] = id, ["field_path"] = "MajorRecordFlagsRaw", ["op"] = "Set", ["value"] = "2048" });
        var plan = XfixPatchWriter.Build(lo, StackedDuplicates.Port, StackedDuplicates.PatchBase, "test", ops, false, null, XfixPatchWriter.ProtectedRef);
        Assert.Equal(0, plan.Records.Count, "neither is written");
        Assert.True(plan.Skipped.All(s => s.Why.StartsWith(XfixPatchPlan.ProtectedPrefix)), "both skipped as protected");
        Assert.Contains("has an enable parent", plan.Skipped.Single(s => s.Record == XfixLoadOrder.Key(0, 0x902)).Why, "the enable parent named");
        Assert.Contains("has an Editor ID", plan.Skipped.Single(s => s.Record == XfixLoadOrder.Key(1, 0xA03)).Why, "the quest's Editor ID named");
        var preview = string.Join("\n", plan.Preview(lo, Path.Combine(d, "S.esp"), true));
        Assert.Contains("never disabled because a script, link or quest needs them", preview, "the preview says so");
        Assert.Contains("01000A03", preview, "and names the ref");
    }

    // ---- P3 NPC Gear Duplicates ----

    private static byte[] Armor(uint id, string edid, uint slots) => Record("ARMO", id, Cat(Edid(edid), Sub("BOD2", U32(slots, 0))));
    private static byte[] Weapon(uint id, string edid, byte anim) => Record("WEAP", id, Cat(Edid(edid), Sub("DNAM", [anim, .. new byte[99]])));
    private static byte[] Cnto(uint item, int count) => Sub("CNTO", Cat(U32(item), BitConverter.GetBytes(count)));
    private static byte[] Npc(uint id, string edid, params byte[][] subs) =>
        Record("NPC_", id, Cat([Edid(edid), Sub("ACBS", new byte[24]), Sub("RNAM", U32(0x7)), Sub("COCT", U32((uint)subs.Count(s => s[0] == 'C'))), .. subs]));
    private static byte[] Lvlo(uint item, ushort count) => Sub("LVLO", Cat(U16(1), new byte[2], U32(item), U16(count), new byte[2]));
    private static byte[] Lvli(uint id, string edid, byte flags, params byte[][] entries) =>
        Record("LVLI", id, Cat([Edid(edid), Sub("LVLF", [flags]), Sub("LLCT", [(byte)entries.Length]), .. entries]));

    private static string GearPlugins(string d)
    {
        new EspBuilder()
            .Top("ARMO", Armor(0x800, "CuirassA", 0x4), Armor(0x801, "CuirassB", 0x4), Armor(0x802, "Boots", 0x80))
            .Top("WEAP", Weapon(0x810, "Sword", 1), Weapon(0x811, "Sword2", 1), Weapon(0x812, "Bow", 7), Weapon(0x813, "Bow2", 7))
            .Top("AMMO", Record("AMMO", 0x820, Edid("Arrows")))
            .Top("NPC_",
                Npc(0x830, "Bandit", Cnto(0x800, 1), Cnto(0x810, 1), Cnto(0x811, 1), Cnto(0x812, 1), Cnto(0x820, 50), Cnto(0x802, 3)),
                Npc(0x833, "Outfitted", Cnto(0x800, 1), Cnto(0x810, 1), Sub("DOFT", U32(0x840))),
                Npc(0x835, "Lists", Cnto(0x850, 1)))
            .Top("OTFT", Record("OTFT", 0x840, Cat(Edid("Outfit"), Sub("INAM", U32(0x800, 0x802, 0x801)))))
            .Top("LVLI", Lvli(0x850, "UseAllKit", 0x04, Lvlo(0x800, 1), Lvlo(0x801, 1), Lvlo(0x820, 40)))
            .Save(d, "Skyrim.esm");
        new EspBuilder().Master("Skyrim.esm")
            .Top("NPC_", Npc(0x830, "Bandit", Cnto(0x800, 1), Cnto(0x810, 1), Cnto(0x811, 1), Cnto(0x812, 1), Cnto(0x820, 50), Cnto(0x802, 3),
                Cnto(0x801, 1), Cnto(0x813, 1)))
            .Save(d, "B.esp");
        return d;
    }

    [Test]
    public static void Gear_patch_removes_duplicates_fixes_counts_and_verifies()
    {
        var d = GearPlugins(Dir());
        var before = Snapshot(d);
        var lo = Order(d, "Skyrim.esm", "B.esp");
        var r = NpcGearDuplicates.Run(lo);
        var planned = r.Changes.Count(c => c.Action == "edit");
        Assert.True(planned >= 6, "the fixture has work: " + planned);
        var plan = XfixPatchWriter.Gear(lo, r, esl: false);
        Assert.Equal(plan.PlannedEdits, plan.Edits, "every planned edit written: " + string.Join(" | ", plan.Skipped.Select(s => s.Why)));
        var path = WriteVerified(d, lo, plan, "Gear Patch.esp");

        var recs = Records(path);
        var bandit = recs.Single(x => x.Signature == "NPC_" && x.FormId == 0x830);
        var items = bandit.Subs().Where(s => s.Sig == Sg("CNTO")).Select(s => (BinaryPrimitives.ReadUInt32LittleEndian(s.Data.Span),
            BinaryPrimitives.ReadInt32LittleEndian(s.Data.Span[4..]))).ToList();
        Assert.Equal("810x1|811x1|820x20|802x1|801x1|813x1", string.Join("|", items.Select(i => $"{i.Item1:X}x{i.Item2}")),
            "the older cuirass and bow gone, two swords kept, ammo capped, boots to 1");
        Assert.Equal(6u, BinaryPrimitives.ReadUInt32LittleEndian(bandit.Sub(Sg("COCT"))!.Value.Span), "COCT follows");
        Assert.Equal(0x7u, BinaryPrimitives.ReadUInt32LittleEndian(bandit.Sub(Sg("RNAM"))!.Value.Span), "the race kept");
        var outfit = recs.Single(x => x.Signature == "OTFT");
        Assert.Equal(8, outfit.Sub(Sg("INAM"))!.Value.Length, "the outfit's second cuirass gone");
        var kit = recs.Single(x => x.Signature == "LVLI");
        Assert.Equal(2, kit.Sub(Sg("LLCT"))!.Value.Span[0], "LLCT follows");
        Untouched(before);

        var after = NpcGearDuplicates.Run(XfixLoadOrder.Build(new[] { "Skyrim.esm", "B.esp", "Gear Patch.esp" }.Select(n => (n, Path.Combine(d, n)))));
        Assert.Equal(0, after.Changes.Count(c => c.Action == "edit"), "with the patch loaded no duplicate gear is left: " +
            string.Join(" | ", after.Changes.Select(c => NpcGearDuplicates.LogLine(XfixLoadOrder.Build(new[] { "Skyrim.esm", "B.esp", "Gear Patch.esp" }.Select(n => (n, Path.Combine(d, n)))), c))));
    }

    // ---- P6 Z-Range ----

    private static string ZPlugins(string d)
    {
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x800, Edid("Rock")))
            .Interior(0x900, Edid("Deep"),
                Refr(0x901, 0x800, 10, 20, -35000),
                Refr(0x902, 0x800, 10, 20, 100),
                Refr(0x903, 0x800, 10, 20, 40000))
            .Top("WRLD", Cat(Record("WRLD", 0xA00, Edid("Tamriel")),
                Group(0xA00, 1, Group(UdrPatchWriter.GridLabel(0, -1), 4, Group(UdrPatchWriter.GridLabel(0, -1), 5,
                    Record("CELL", 0xA01, Cat(Edid("Outside"), Sub("XCLC", Cat(U32(3, unchecked((uint)-2)), new byte[4])))),
                    Group(0xA01, 6, Group(0xA01, 9, Refr(0xA02, 0x800, 5, 6, -50000, Sub("XSCL", F32(2))))))))))
            .Save(d, "A.esm");
        new EspBuilder().Top("KYWD", Record("KYWD", 0x800, Edid("Marker"))).Save(d, "Other.esm");
        new EspBuilder().Master("Other.esm").Master("A.esm")
            .Interior(0x01000900, Edid("Deep"),
                Record("REFR", 0x01000901, Cat(Sub("VMAD", Vmad(0x00000800)), Sub("NAME", U32(0x01000800)), Sub("DATA", F32(10, 20, -35000, 0, 0, 0)))))
            .Save(d, "Mod.esp");
        return d;
    }

    private static readonly string[] ZNames = ["A.esm", "Other.esm", "Mod.esp"];

    [Test]
    public static void Zrange_patch_moves_refs_below_the_band_to_minus_30000()
    {
        var d = ZPlugins(Dir());
        var before = Snapshot(d);
        var lo = Order(d, ZNames);
        var r = ZRange.Run(lo);
        var plan = XfixPatchWriter.ZRangeRefs(lo, r, esl: false);
        Assert.Equal("00000901|00000A02", string.Join("|", plan.Records.Select(x => lo.FormKey(x.Record)).Order()), "the two below the band; the one above is report only");
        Assert.Equal("A.esm|Other.esm", string.Join("|", plan.Masters), "masters in load order");
        Assert.Equal("2 1", $"{plan.Cells} {plan.Worlds}", "one interior + one exterior cell, one worldspace");
        var path = WriteVerified(d, lo, plan, "Z Patch.esp");

        var refs = Records(path).Where(x => x.Signature == "REFR").ToDictionary(x => x.FormId);
        foreach (var x in refs.Values) Assert.Equal(-30000f, BinaryPrimitives.ReadSingleLittleEndian(x.Sub(Sg("DATA"))!.Value.Span[8..]), "z -30000");
        Assert.Equal(5f, BinaryPrimitives.ReadSingleLittleEndian(refs[0xA02].Sub(Sg("DATA"))!.Value.Span), "x kept");
        Assert.True(refs[0xA02].Has(Sg("XSCL")), "scale kept");
        Assert.Equal(0xA00u, refs[0xA02].ParentWorld, "inside its worldspace");
        var vm = refs[0x901].Sub(Sg("VMAD"))!.Value.ToArray();
        Assert.Equal(0x01000800u, BinaryPrimitives.ReadUInt32LittleEndian(vm.AsSpan(XfixFieldLayout.Vmad(vm)![0])), "the script property's FormID moved onto the patch's masters");
        Assert.Equal(0x00000800u, BinaryPrimitives.ReadUInt32LittleEndian(refs[0x901].Sub(Sg("NAME"))!.Value.Span), "the base remapped to A.esm");
        Assert.False(refs.ContainsKey(0x903), "above the band: not written");
        Untouched(before);

        var after = ZRange.Run(XfixLoadOrder.Build(ZNames.Append("Z Patch.esp").Select(n => (n, Path.Combine(d, n)))));
        Assert.Equal(0, after.Findings.Count(f => f.Kind == "ref" && f.ZMin < -ZRange.Limit), "with the patch loaded nothing is below the band");
    }

    // ---- P5 Relevel Gear (opt-in) ----

    private static byte[] WeapRec(uint id, string edid, string name, uint kw, uint value, float weight, ushort dmg) =>
        Record("WEAP", id, Cat(Edid(edid), Sub("FULL", Z(name)), Sub("KSIZ", U32(1)), Sub("KWDA", U32(kw)),
            Sub("DATA", Cat(U32(value), F32(weight), U16(dmg))), Sub("DNAM", [1, .. new byte[99]])));

    private static string RelevelPlugins(string d)
    {
        new EspBuilder()
            .Top("KYWD", Record("KYWD", 0x800, Edid("WeapMaterialIron")), Record("KYWD", 0x801, Edid("WeapMaterialDaedric")),
                Record("KYWD", 0x802, Edid("ArmorMaterialHide")))
            .Top("WEAP", WeapRec(0x810, "IronSword", "Iron Sword", 0x800, 25, 9, 7), WeapRec(0x811, "DaedricSword", "Daedric Sword", 0x801, 1250, 16, 14),
                WeapRec(0x813, "RustySword", "Rusty Blade", 0x800, 99, 12, 3))
            .Top("ARMO", Record("ARMO", 0x812, Cat(Edid("ArmorHideCuirass"), Sub("FULL", Z("Hide Armor")), Sub("BOD2", U32(0x4, 0)), Sub("KSIZ", U32(1)),
                Sub("KWDA", U32(0x802)), Sub("DATA", Cat(U32(50), F32(5))), Sub("DNAM", U32(2000)))))
            .Top("LVLI", Record("LVLI", 0x820, Cat([Edid("LItemWeaponsAll"), Sub("LVLF", [0]), Sub("LLCT", [4]),
                .. new (ushort L, uint R)[] { (1, 0x811), (3, 0x810), (1, 0x812), (1, 0x813) }.Select(e => Sub("LVLO", Cat(U16(e.L), U16(0), U32(e.R), U16(1), U16(0))))])))
            .Save(d, "Gear.esm");
        return d;
    }

    [Test]
    public static void Relevel_patch_writes_the_opt_in_plan_and_verifies()
    {
        var d = RelevelPlugins(Dir());
        var before = Snapshot(d);
        var lo = Order(d, "Gear.esm");
        var m = RelevelGear.Read(lo);
        var r = RelevelGear.Run(m, new RelevelSettings());
        Assert.False(r.Halted, "every material known");
        Assert.True(r.Changes.Count > 0 && r.Stats.Count > 0, "levels and stats to change");
        var plan = XfixPatchWriter.Relevel(lo, m, r, esl: false);
        Assert.Equal(plan.PlannedEdits, plan.Edits, "every planned edit written: " + string.Join(" | ", plan.Skipped.Select(s => s.Why)));
        var path = WriteVerified(d, lo, plan, "Relevel Patch.esp");

        var recs = Records(path);
        var list = recs.Single(x => x.Signature == "LVLI");
        var levels = list.Subs().Where(s => s.Sig == Sg("LVLO")).Select(s => $"{BinaryPrimitives.ReadUInt16LittleEndian(s.Data.Span)}:{BinaryPrimitives.ReadUInt32LittleEndian(s.Data.Span[4..]):X}").ToList();
        Assert.Equal("811:75", levels.Select(l => $"{l.Split(':')[1]}:{l.Split(':')[0]}").Last(), "Daedric at 75, sorted last: " + string.Join(" ", levels));
        Assert.True(levels.Take(3).All(l => l.StartsWith("1:")), "the rest at level 1: " + string.Join(" ", levels));
        var rusty = recs.Single(x => x.Signature == "WEAP" && x.FormId == 0x813).Sub(Sg("DATA"))!.Value.Span;
        Assert.Equal("25 9 7", $"{BinaryPrimitives.ReadUInt32LittleEndian(rusty)} {BinaryPrimitives.ReadSingleLittleEndian(rusty[4..])} {BinaryPrimitives.ReadUInt16LittleEndian(rusty[8..])}",
            "UESP iron sword stats");
        Untouched(before);

        var again = RelevelGear.Run(RelevelGear.Read(XfixLoadOrder.Build(new[] { "Gear.esm", "Relevel Patch.esp" }.Select(n => (n, Path.Combine(d, n))))), new RelevelSettings());
        Assert.Equal(0, again.Changes.Count + again.Stats.Count, "with the patch loaded there is nothing left to relevel");
    }

    [Test]
    public static void Relevel_writer_refuses_without_the_opt_in_and_stays_a_preview_without_out()
    {
        var d = RelevelPlugins(Dir());
        var before = Snapshot(d);
        var outPath = Path.Combine(d, "R.esp");
        var (code, text) = Cli("xfix", "relevel", "--plugins", Path.Combine(d, "Gear.esm"), "--out", outPath);
        Assert.Equal(2, code, text);
        Assert.Contains("opt-in", text, "refused in plain words");
        Assert.False(File.Exists(outPath), "nothing written without --opt-in-relevel");

        var (c1, t1) = Cli("xfix", "relevel", "--opt-in-relevel", "--plugins", Path.Combine(d, "Gear.esm"));
        Assert.Equal(0, c1, t1);
        Assert.Contains("Dry run: a preview only", t1, "without --out: a preview");
        Assert.Equal(before.Count, Directory.GetFiles(d).Length, "no file made");

        var (c2, t2) = Cli("xfix", "relevel", "--opt-in-relevel", "--plugins", Path.Combine(d, "Gear.esm"), "--out", outPath, "--dry-run");
        Assert.Equal(0, c2, t2);
        Assert.Contains("dry run: nothing written", t2, "--dry-run previews the patch");
        Assert.False(File.Exists(outPath), "still nothing");

        var (c3, t3) = Cli("xfix", "relevel", "--opt-in-relevel", "--plugins", Path.Combine(d, "Gear.esm"), "--out", outPath, "--json");
        Assert.Equal(0, c3, t3);
        var j = JsonNode.Parse(t3[t3.IndexOf('{')..])!;
        Assert.True(j["patchWrite"]!["verify"]!["ok"]!.GetValue<bool>(), "written and verified");
        Assert.True(File.Exists(outPath), "the new plugin");
        Untouched(before);
    }
}
