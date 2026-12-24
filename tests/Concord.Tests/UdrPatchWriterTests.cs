using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Xfix;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>The UDR override plugin writer and its verifier (xEdit's Undelete and Disable References, written by Concord
/// itself): synthetic Skyrim SE plugins built byte by byte in temp folders, an interior and an exterior cell, a deleted
/// navmesh that must stay out, master remapping, dry run, refusals and a verifier that catches corruption.</summary>
public static class UdrPatchWriterTests
{
    private static string Dir() => Directory.CreateTempSubdirectory("concord-udr-patch-").FullName;

    private static byte[] Refr(string sig, uint id, uint baseRaw, float z, params byte[][] extra) =>
        Record(sig, id, Cat([Sub("NAME", U32(baseRaw)), .. extra, Sub("DATA", F32(100, 200, z, 0.5f, 0, 1.25f))]));

    private static byte[] Deleted(string sig, uint id) => Record(sig, id, [], EspRecord.FlagDeleted);

    private static byte[] Exterior(uint world, byte[] worldBody, uint cell, int x, int y, params byte[][] refs) =>
        Cat(Record("WRLD", world, worldBody),
            Group(world, 1, Group(UdrPatchWriter.GridLabel(x >> 5, y >> 5), 4, Group(UdrPatchWriter.GridLabel(x >> 3, y >> 3), 5,
                Record("CELL", cell, Cat(Sub("EDID", Z("Outside")), Sub("XCLC", Cat(U32((uint)x, (uint)y), new byte[4])))),
                Group(cell, 6, Group(cell, 9, refs))))));

    /// <summary>Base.esm places a rock (REFR, with an enable parent and a scale), an actor (ACHR), a navmesh in an interior,
    /// and a rock outside; Other.esm holds a lighting template; Cleaner.esp (masters Other, Base: the reverse of the load
    /// order) deletes all four and gives the interior cell the lighting template.</summary>
    private static string Plugins(string d)
    {
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock"))))
            .Interior(0x900, Sub("EDID", Z("TestRoom")),
                Refr("REFR", 0x901, 0x800, 50, Sub("XESP", U32(0x14, 0)), Sub("XSCL", F32(2))),
                Refr("ACHR", 0x902, 0x800, 60),
                Record("NAVM", 0x904, Sub("NVNM", new byte[20])))
            .Top("WRLD", Exterior(0xA00, Sub("EDID", Z("Tamriel")), 0xA01, 3, -2, Refr("REFR", 0xA02, 0x800, -10)))
            .Save(d, "Base.esm");
        new EspBuilder().Top("LGTM", Record("LGTM", 0x805, Sub("EDID", Z("Dim")))).Save(d, "Other.esm");
        new EspBuilder().Master("Other.esm").Master("Base.esm")
            .Interior(0x01000900, Cat(Sub("EDID", Z("TestRoom")), Sub("LTMP", U32(0x00000805))),
                Deleted("REFR", 0x01000901), Deleted("ACHR", 0x01000902), Deleted("NAVM", 0x01000904))
            .Top("WRLD", Exterior(0x01000A00, Cat(Sub("EDID", Z("Tamriel")), Sub("CNAM", U32(0x01000800))), 0x01000A01, 3, -2,
                Deleted("REFR", 0x01000A02)))
            .Save(d, "Cleaner.esp");
        return d;
    }

    private static readonly string[] Names = ["Base.esm", "Other.esm", "Cleaner.esp"];
    private static XfixLoadOrder Order(string d, params string[] names) => XfixLoadOrder.Build(names.Select(n => (n, Path.Combine(d, n))));
    private static string PluginArg(string d) => string.Join(",", Names.Select(n => Path.Combine(d, n)));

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

    private static float ZOf(EspRecord r) => BinaryPrimitives.ReadSingleLittleEndian(r.Sub(EspRecords.Sig("DATA"))!.Value.Span[8..]);

    private static (string Path, UdrPatchPlan Plan, XfixLoadOrder Lo) Written(string d, string name = "UDR Patch.esp", bool esl = false)
    {
        var lo = Order(d, Names);
        var plan = UdrPatchWriter.Build(lo, UdrCheck.Run(lo), esl);
        var path = Path.Combine(d, name);
        Assert.Null(UdrPatchWriter.Refusal(path, lo), "a new file is accepted");
        UdrPatchWriter.Write(path, plan.Bytes);
        return (path, plan, lo);
    }

    [Test]
    public static void Udr_patch_undeletes_disables_and_sinks_refs_and_leaves_the_navmesh_out()
    {
        var d = Plugins(Dir());
        var originals = Names.ToDictionary(n => n, n => File.ReadAllBytes(Path.Combine(d, n)));
        var (path, plan, lo) = Written(d);

        Assert.Equal(3, plan.Refs.Count, "REFR + ACHR inside, REFR outside");
        Assert.Equal(1, plan.NavmeshesSkipped, "the deleted navmesh is skipped");
        Assert.True(plan.Skipped.Any(s => s.Sig == "NAVM" && s.Why.Contains("Navmesh Doctor")), "and sent to Navmesh Doctor");
        Assert.Equal("Base.esm|Other.esm", string.Join("|", plan.Masters), "masters in load order: the records' plugin and the template's");
        Assert.Equal(17, plan.HedrCount, "8 interior + 9 exterior records and groups");
        Assert.True(plan.EslEligible, "overrides only: ESL eligible");
        Assert.False(plan.Esl, "no light flag unless asked");

        var v = UdrPatchVerifier.Verify(path);
        Assert.True(v.Ok, string.Join("; ", v.Problems));
        Assert.Equal(3, v.Refs, "three refs read back");
        Assert.Equal(17u, v.HedrCount!.Value, "HEDR count read back");
        Assert.True(v.Passed.Any(p => p.Contains("byte for byte")), "sizes checked");

        var h = EspHeader.Read(path);
        Assert.Equal("Base.esm|Other.esm", string.Join("|", h.Masters), "TES4 masters");
        var recs = Records(path);
        Assert.False(recs.Any(r => r.Signature == "NAVM"), "no navmesh written");
        Assert.False(recs.Any(r => r.Deleted), "no record marked Deleted");
        var refr = recs.Single(r => r.FormId == 0x00000901);
        Assert.True(refr.InitiallyDisabled, "Initially Disabled set");
        Assert.Equal(-30000f, ZOf(refr), "z sunk");
        var data = refr.Sub(EspRecords.Sig("DATA"))!.Value.Span;
        Assert.Equal(100f, BinaryPrimitives.ReadSingleLittleEndian(data), "x kept");
        Assert.Equal(200f, BinaryPrimitives.ReadSingleLittleEndian(data[4..]), "y kept");
        Assert.Equal(1.25f, BinaryPrimitives.ReadSingleLittleEndian(data[20..]), "rotation kept");
        Assert.Equal(0x00000800u, BinaryPrimitives.ReadUInt32LittleEndian(refr.Sub(EspRecords.Sig("NAME"))!.Value.Span), "base object kept");
        Assert.True(refr.Has(EspRecords.Sig("XSCL")), "scale kept");
        Assert.False(refr.Has(EspRecords.Sig("XESP")), "enable parent cleared");
        Assert.Equal(0x00000900u, refr.ParentCell, "in its interior cell");
        Assert.True(plan.Refs.Single(r => r.Record == XfixLoadOrder.Key(0, 0x901)).Dropped.Contains("XESP"), "the preview names what was left out");
        Assert.Equal("ACHR", recs.Single(r => r.FormId == 0x00000902).Signature, "the actor too");
        var outside = recs.Single(r => r.FormId == 0x00000A02);
        Assert.Equal(-30000f, ZOf(outside), "the exterior ref sunk");
        Assert.Equal(0x00000A00u, outside.ParentWorld, "inside its worldspace");
        Assert.Equal(0x00000A01u, outside.ParentCell, "inside its exterior cell");
        var cell = recs.Single(r => r.Signature == "CELL" && r.FormId == 0x00000900);
        Assert.Equal(0x01000805u, BinaryPrimitives.ReadUInt32LittleEndian(cell.Sub(EspRecords.Sig("LTMP"))!.Value.Span),
            "the winning cell copied, its lighting template moved onto the patch's masters");
        var wrld = recs.Single(r => r.Signature == "WRLD");
        Assert.Equal(0x00000800u, BinaryPrimitives.ReadUInt32LittleEndian(wrld.Sub(EspRecords.Sig("CNAM"))!.Value.Span), "worldspace FormIDs remapped");

        foreach (var (n, b) in originals) Assert.True(b.SequenceEqual(File.ReadAllBytes(Path.Combine(d, n))), $"{n} untouched");

        // loaded after the plugins, the patch wins: no deleted ref wins any more
        var after = XfixLoadOrder.Build(Names.Append("UDR Patch.esp").Select(n => (n, Path.Combine(d, n))));
        var r2 = UdrCheck.Run(after);
        Assert.Equal(0, r2.Udrs.Count, "no UDR left with the patch loaded");
        Assert.Equal(1, r2.DeletedNavmeshes.Count, "the navmesh is still Navmesh Doctor's");
    }

    [Test]
    public static void Udr_patch_esl_flag_on_request()
    {
        var d = Plugins(Dir());
        var (path, plan, _) = Written(d, "UDR Light.esp", esl: true);
        Assert.True(plan.Esl, "asked for");
        Assert.True(EspHeader.Read(path).Light, "TES4 light flag");
        var v = UdrPatchVerifier.Verify(path);
        Assert.True(v.Ok && v.Esl, string.Join("; ", v.Problems));
    }

    [Test]
    public static void Udr_patch_refuses_inputs_load_order_names_and_existing_files()
    {
        var d = Plugins(Dir());
        var lo = Order(d, Names);
        Assert.Contains("input plugins", UdrPatchWriter.Refusal(Path.Combine(d, "Cleaner.esp"), lo) ?? "", "an input");
        var elsewhere = Directory.CreateDirectory(Path.Combine(d, "elsewhere")).FullName;
        Assert.Contains("name of a plugin", UdrPatchWriter.Refusal(Path.Combine(elsewhere, "cleaner.ESP"), lo) ?? "", "a load-order name, any case");
        File.WriteAllText(Path.Combine(d, "Old.esp"), "x");
        Assert.Contains("already exists", UdrPatchWriter.Refusal(Path.Combine(d, "Old.esp"), lo) ?? "", "an existing file");
        Assert.Contains(".esp or .esl", UdrPatchWriter.Refusal(Path.Combine(d, "Patch.esm"), lo) ?? "", "not a master");
        Assert.Contains("no folder", UdrPatchWriter.Refusal(Path.Combine(d, "nope", "P.esp"), lo) ?? "", "a missing folder");

        var before = File.ReadAllBytes(Path.Combine(d, "Base.esm"));
        var (code, text) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--out", Path.Combine(d, "Base.esm"));
        Assert.True(code != 0, text);
        Assert.Contains("input plugins", text, "says why");
        Assert.True(before.SequenceEqual(File.ReadAllBytes(Path.Combine(d, "Base.esm"))), "the original is not overwritten");
        var (c2, t2) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--out", Path.Combine(d, "Old.esp"));
        Assert.True(c2 != 0 && t2.Contains("already exists"), t2);
        Assert.Equal("x", File.ReadAllText(Path.Combine(d, "Old.esp")), "an existing file is not overwritten");
    }

    [Test]
    public static void Udr_patch_dry_run_writes_nothing_and_names_records_and_masters()
    {
        var d = Plugins(Dir());
        var outPath = Path.Combine(d, "Dry.esp");
        var filesBefore = Directory.GetFiles(d).Length;
        var (code, text) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--out", outPath, "--dry-run");
        Assert.Equal(0, code, text);
        Assert.False(File.Exists(outPath), "no file on a dry run");
        Assert.Equal(filesBefore, Directory.GetFiles(d).Length, "no temp file either");
        Assert.Contains("dry run: nothing written", text, "plain words");
        Assert.Contains("masters the patch needs (2): Base.esm, Other.esm", text, "masters named");
        Assert.Contains("REFR 00000901", text, "records named");
        Assert.Contains("ACHR 00000902", text, "the actor named");
        Assert.Contains("Navmesh Doctor", text, "the navmesh sent on");

        var (jc, jt) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--out", outPath, "--dry-run", "--json");
        Assert.Equal(0, jc, jt);
        var dj = JsonNode.Parse(jt[jt.IndexOf('{')..])!;
        var pw = dj["patchWrite"]!;
        Assert.True(pw["dryRun"]!.GetValue<bool>() && !pw["written"]!.GetValue<bool>(), "dry run in JSON");
        // the xEdit Checks card's keys (XfixJsonAnswer) ride along on the patch path too
        Assert.True(dj["title"] != null && dj["items"] != null && dj["plan"]!.GetValue<bool>() && !dj["written"]!.GetValue<bool>(), "answer keys on a dry run");
        Assert.Equal(3, pw["refs"]!.AsArray().Count, "three refs previewed");
        Assert.True(pw["bytes"]!.GetValue<int>() > 0, "the size it would have");
        Assert.Null(pw["verify"], "nothing to verify");
        Assert.False(File.Exists(outPath), "still no file");
    }

    private static int Find(byte[] b, string sig, int from = 0)
    {
        var s = Encoding.ASCII.GetBytes(sig);
        for (var i = from; i + 4 <= b.Length; i++)
            if (b.AsSpan(i, 4).SequenceEqual(s)) return i;
        return -1;
    }

    [Test]
    public static void Udr_verifier_catches_a_deleted_flag_a_wrong_z_and_a_bad_group_size()
    {
        var d = Plugins(Dir());
        var (path, _, _) = Written(d);
        var good = File.ReadAllBytes(path);
        var refr = Find(good, "REFR", 24 + (int)BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(4)));
        Assert.True(refr > 0, "a REFR in the patch");

        var del = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(del.AsSpan(refr + 8), BinaryPrimitives.ReadUInt32LittleEndian(del.AsSpan(refr + 8)) | EspRecord.FlagDeleted);
        var v1 = UdrPatchVerifier.Verify(del, "deleted.esp");
        Assert.False(v1.Ok, "a Deleted flag fails");
        Assert.True(v1.Problems.Any(p => p.Contains("Deleted (0x20)")), string.Join("; ", v1.Problems));

        var noDis = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(noDis.AsSpan(refr + 8), BinaryPrimitives.ReadUInt32LittleEndian(noDis.AsSpan(refr + 8)) & ~EspRecord.FlagInitiallyDisabled);
        Assert.True(UdrPatchVerifier.Verify(noDis, "enabled.esp").Problems.Any(p => p.Contains("Initially Disabled")), "a ref left enabled fails");

        var z = (byte[])good.Clone();
        var data = Find(z, "DATA", refr + 24);
        BinaryPrimitives.WriteSingleLittleEndian(z.AsSpan(data + 6 + 8), 50f);
        var v2 = UdrPatchVerifier.Verify(z, "z.esp");
        Assert.True(v2.Problems.Any(p => p.Contains("z 50")), string.Join("; ", v2.Problems));

        var grup = (byte[])good.Clone();
        var g = Find(grup, "GRUP");
        BinaryPrimitives.WriteUInt32LittleEndian(grup.AsSpan(g + 4), BinaryPrimitives.ReadUInt32LittleEndian(grup.AsSpan(g + 4)) + 100000);
        var v3 = UdrPatchVerifier.Verify(grup, "grup.esp");
        Assert.False(v3.Ok, "a group size that runs past the file fails");
        Assert.True(v3.Problems.Any(p => p.Contains("group at offset")), string.Join("; ", v3.Problems));

        var inner = (byte[])good.Clone();
        var g2 = Find(inner, "GRUP", g + 24);   // the first block group, inside the CELL top group
        BinaryPrimitives.WriteUInt32LittleEndian(inner.AsSpan(g2 + 4), BinaryPrimitives.ReadUInt32LittleEndian(inner.AsSpan(g2 + 4)) - 6);
        Assert.False(UdrPatchVerifier.Verify(inner, "inner.esp").Ok, "a group size that cuts a record fails");

        var sub = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(sub.AsSpan(data + 4), 30);
        Assert.True(UdrPatchVerifier.Verify(sub, "sub.esp").Problems.Any(p => p.Contains("framing")), "a subrecord size that overruns its record fails");

        var count = (byte[])good.Clone();
        var hedr = Find(count, "HEDR");
        BinaryPrimitives.WriteUInt32LittleEndian(count.AsSpan(hedr + 6 + 4), 99);
        Assert.True(UdrPatchVerifier.Verify(count, "count.esp").Problems.Any(p => p.Contains("HEDR counts 99")), "a wrong record count fails");

        Assert.False(UdrPatchVerifier.Verify([1, 2, 3], "junk.esp").Ok, "not a plugin");
        Assert.True(UdrPatchVerifier.Verify(good, "good.esp").Ok, "the untouched bytes still verify");
    }

    [Test]
    public static void Udr_verifier_refuses_a_navmesh_and_records_of_its_own()
    {
        var d = Dir();
        var bad = new EspBuilder().Master("Base.esm")
            .Interior(0x00000900, Sub("EDID", Z("Room")), Record("NAVM", 0x00000904, Sub("NVNM", new byte[8])), Refr("REFR", 0x01000901, 0x800, -30000))
            .Save(d, "Bad.esp");
        var v = UdrPatchVerifier.Verify(bad);
        Assert.True(v.Problems.Any(p => p.Contains("NAVM 00000904")), "a navmesh is refused");
        Assert.True(v.Problems.Any(p => p.Contains("record of the patch's own")), "a new record is refused");
        Assert.True(v.Problems.Any(p => p.Contains("Initially Disabled")), "an enabled ref is refused");
    }

    [Test]
    public static void Udr_patch_cli_writes_verifies_and_prints_plain_words_and_json()
    {
        var d = Plugins(Dir());
        var outPath = Path.Combine(d, "CLI Patch.esp");
        var (code, text) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--out", outPath);
        Assert.Equal(0, code, text);
        Assert.True(File.Exists(outPath), "written");
        Assert.Contains("3 deleted refs (UDRs)", text, "plain-word summary");
        Assert.Contains("written: ", text, "says it wrote");
        Assert.Contains("verified: ", text, "and verified it from disk");

        var (vc, vt) = Cli("xfix", "udr", "verify", "--patch", outPath);
        Assert.Equal(0, vc, vt);
        Assert.Contains("verified: ", vt, "plain words");
        Assert.Contains("z at -30000", vt, "names the check");
        var (jc, jt) = Cli("xfix", "udr", "verify", "--patch", outPath, "--json");
        Assert.Equal(0, jc, jt);
        var js = JsonNode.Parse(jt[jt.IndexOf('{')..])!;
        Assert.True(js["ok"]!.GetValue<bool>(), "ok in JSON");
        Assert.Equal(3, js["refs"]!.GetValue<int>(), "refs in JSON");

        var out2 = Path.Combine(d, "CLI Light.esl");
        var (wc, wt) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--out", out2, "--json");
        Assert.Equal(0, wc, wt);
        var wj = JsonNode.Parse(wt[wt.IndexOf('{')..])!;
        var pw = wj["patchWrite"]!;
        Assert.True(pw["written"]!.GetValue<bool>() && pw["verify"]!["ok"]!.GetValue<bool>(), "written and verified in JSON");
        Assert.True(wj["written"]!.GetValue<bool>() && wj["findings"] != null, "answer keys say written");
        Assert.True(pw["esl"]!.GetValue<bool>(), ".esl is light");
        Assert.False(pw["originalsEdited"]!.GetValue<bool>(), "originals not edited");

        var broken = File.ReadAllBytes(outPath);
        var refr = Find(broken, "REFR", 24 + (int)BinaryPrimitives.ReadUInt32LittleEndian(broken.AsSpan(4)));
        broken[refr + 8] |= (byte)EspRecord.FlagDeleted;
        var bp = Path.Combine(d, "Broken.esp");
        File.WriteAllBytes(bp, broken);
        var (bc, bt) = Cli("xfix", "udr", "verify", "--patch", bp);
        Assert.Equal(1, bc, bt);
        Assert.Contains("NOT verified", bt, "plain words");

        var (nc, nt) = Cli("xfix", "udr", "verify");
        Assert.True(nc != 0 && nt.Contains("--patch"), "usage without --patch");
        var (mc, mt) = Cli("xfix", "udr", "verify", "--patch", Path.Combine(d, "nope.esp"));
        Assert.True(mc != 0 && mt.Contains("no such file"), "a missing patch");
    }

    [Test]
    public static void Udr_patch_json_names_the_out_file_in_patch_and_every_action()
    {
        var d = Plugins(Dir());
        var outPath = Path.Combine(d, "My UDR Fix.esp");
        void NamesIt(JsonNode j, string file, string what)
        {
            Assert.Equal(file, j["patch"]!.GetValue<string>(), what + ": patch is the file name");
            var refs = j["refs"]!.AsArray();
            Assert.Equal(3, refs.Count, what + ": three planned refs");
            foreach (var r in refs) Assert.Equal("override in " + file, r!["action"]!.GetValue<string>(), what + ": action names the file");
            Assert.False(j.ToJsonString().Contains(UdrCheck.PatchBase), what + ": the default plan file is not named");
        }

        var (dc, dt) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--out", outPath, "--dry-run", "--json");
        Assert.Equal(0, dc, dt);
        var dj = JsonNode.Parse(dt[dt.IndexOf('{')..])!;
        NamesIt(dj, "My UDR Fix.esp", "dry run");
        Assert.Equal(outPath, dj["patchWrite"]!["out"]!.GetValue<string>(), "patchWrite.out keeps the full path");

        var (wc, wt) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--out", outPath, "--json");
        Assert.Equal(0, wc, wt);
        var wj = JsonNode.Parse(wt[wt.IndexOf('{')..])!;
        NamesIt(wj, "My UDR Fix.esp", "written");
        Assert.True(wj["written"]!.GetValue<bool>() && File.Exists(outPath), "written");
    }

    [Test]
    public static void Udr_plan_json_keeps_the_default_patch_name_without_a_patch_out()
    {
        // the report folder (--out DIR) and --plan alone keep the default plan file
        var d = Plugins(Dir());
        var rep = Path.Combine(d, "report");
        var (pc, pt) = Cli("xfix", "udr", "--plugins", PluginArg(d), "--plan", "--out", rep, "--json");
        Assert.Equal(0, pc, pt);
        var pj = JsonNode.Parse(pt[pt.IndexOf('{')..])!;
        var dflt = UdrCheck.PatchBase + ".esp";
        Assert.Equal(dflt, pj["patch"]!.GetValue<string>(), "default patch name");
        foreach (var r in pj["refs"]!.AsArray()) Assert.Equal("override in " + dflt, r!["action"]!.GetValue<string>(), "default action");
        Assert.True(File.Exists(Path.Combine(rep, "udr-plan.json")), "the report folder is still a folder");
        var lo = Order(d, Names);
        var direct = UdrCheck.ToJson(lo, UdrCheck.Run(lo), true);
        Assert.Equal(dflt, direct["patch"]!.GetValue<string>(), "ToJson without a file name keeps the default");
    }

    [Test]
    public static void Udr_patch_with_nothing_to_restore_writes_no_file()
    {
        var d = Dir();
        new EspBuilder().Interior(0x900, Sub("EDID", Z("Room")), Deleted("REFR", 0x901)).Save(d, "Self.esm");
        var outPath = Path.Combine(d, "Empty.esp");
        var (code, text) = Cli("xfix", "udr", "--plugins", Path.Combine(d, "Self.esm"), "--out", outPath);
        Assert.Equal(0, code, text);
        Assert.Contains("Nothing to write", text, "plain words");
        Assert.False(File.Exists(outPath), "no empty patch");
    }

    /// <summary>Review 22 Dec, S12: a cell whose name is a string id gets the text from the .strings file beside the plugin;
    /// without the text its refs are left out.</summary>
    [Test]
    public static void Localized_names_are_written_as_text_or_the_refs_are_left_out()
    {
        foreach (var known in new[] { false, true })
        {
            using var sb = new Sandbox(new Dictionary<string, string> { ["mods/M/readme.txt"] = "x" });
            var d = Path.Combine(sb.Root, "mods", "M");
            var room = Cat(Sub("EDID", Z("Room")), Sub("FULL", U32(7)), Sub("DATA", new byte[] { 1, 0 }));
            byte[] Refr(uint id, uint flags) => Record("REFR", id, Cat(Sub("NAME", U32(0x800)), Sub("DATA", F32(1, 2, 3, 0, 0, 0))), flags);
            new EspBuilder().Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock")))).Interior(0x900, room, Refr(0x901, 0)).Save(d, "A.esm");
            new EspBuilder().Master("A.esm").Interior(0x900, room, Refr(0x901, 0x20)).Save(d, "B.esp");
            foreach (var f in new[] { "A.esm", "B.esp" })
            {
                var b = File.ReadAllBytes(Path.Combine(d, f));
                b[8] |= 0x80;
                File.WriteAllBytes(Path.Combine(d, f), b);
                if (known) sb.Write($"mods/M/Strings/{Path.GetFileNameWithoutExtension(f)}_english.strings", "\u0001\0\0\0\u0005\0\0\0\u0007\0\0\0\0\0\0\0Cave\0");
            }
            var lo = Order(d, "A.esm", "B.esp");
            var plan = UdrPatchWriter.Build(lo, UdrCheck.Run(lo), false);
            Assert.Equal(known ? "1 0" : "0 1", $"{plan.Refs.Count} {plan.Skipped.Count(s => s.Why.Contains(".strings file"))}", "written with the name, or left out with the reason");
            if (known) Assert.True(System.Text.Encoding.Latin1.GetString(plan.Bytes).Contains("FULL\u0005\0Cave\0"), "the text is in the patch");
        }
    }
}
