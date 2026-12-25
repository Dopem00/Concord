using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Vfs;
using Concord.Core.Xfix;

namespace Concord.Tests;

/// <summary>Builds small plugin files byte by byte for the xEdit port tests: a TES4 header with masters, then top groups
/// of records, a cell with its children, all uncompressed unless asked.</summary>
public sealed class EspBuilder
{
    private readonly List<string> _masters = [];
    private readonly MemoryStream _body = new();
    private uint _flags;

    public static byte[] Sub(string sig, byte[] data)
    {
        var b = new byte[6 + data.Length];
        Encoding.ASCII.GetBytes(sig).CopyTo(b, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), (ushort)data.Length);
        data.CopyTo(b, 6);
        return b;
    }

    public static byte[] Z(string s) => [.. Encoding.ASCII.GetBytes(s), 0];
    public static byte[] U32(params uint[] v)
    {
        var b = new byte[4 * v.Length];
        for (var i = 0; i < v.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4 * i), v[i]);
        return b;
    }
    public static byte[] F32(params float[] v)
    {
        var b = new byte[4 * v.Length];
        for (var i = 0; i < v.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(4 * i), v[i]);
        return b;
    }
    public static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    public EspBuilder Master(string name) { _masters.Add(name); return this; }
    public EspBuilder Light() { _flags |= 0x200; return this; }
    public EspBuilder Localized() { _flags |= 0x80; return this; }

    public static byte[] Record(string sig, uint formId, byte[] body, uint flags = 0, bool compress = false)
    {
        if (compress)
        {
            using var ms = new MemoryStream();
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(body);
            body = [.. U32((uint)body.Length), .. ms.ToArray()];
            flags |= EspRecord.FlagCompressed;
        }
        var h = new byte[24];
        Encoding.ASCII.GetBytes(sig).CopyTo(h, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), (uint)body.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(12), formId);
        return [.. h, .. body];
    }

    public static byte[] Group(uint label, int type, params byte[][] content)
    {
        var inner = content.SelectMany(c => c).ToArray();
        var h = new byte[24];
        Encoding.ASCII.GetBytes("GRUP").CopyTo(h, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), (uint)(24 + inner.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8), label);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(12), type);
        return [.. h, .. inner];
    }

    public static uint Label(string sig) => EspRecords.Sig(sig);

    /// <summary>A top group of one record type.</summary>
    public EspBuilder Top(string sig, params byte[][] records) { _body.Write(Group(Label(sig), 0, records)); return this; }

    /// <summary>An interior cell (top CELL group, block 0, sub-block 0) with its temporary children.</summary>
    public EspBuilder Interior(uint cell, byte[] cellBody, params byte[][] refs)
    {
        var children = Group(cell, 6, Group(cell, 9, refs));
        _body.Write(Group(Label("CELL"), 0, Group(0, 2, Group(0, 3, Record("CELL", cell, cellBody), children))));
        return this;
    }

    public byte[] Build()
    {
        var hdr = Cat(Sub("HEDR", Cat(F32(1.71f), U32(1, 0x800))),
            _masters.SelectMany(m => Cat(Sub("MAST", Z(m)), Sub("DATA", new byte[8]))).ToArray());
        return [.. Record("TES4", 0, hdr, _flags), .. _body.ToArray()];
    }

    public string Save(string dir, string name)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, Build());
        return path;
    }
}

public static class XfixTests
{
    private static string Dir() => Directory.CreateTempSubdirectory("concord-xfix-").FullName;

    private static byte[] Refr(uint formId, uint baseRaw, float x, float y, float z, params byte[][] extra) =>
        EspBuilder.Record("REFR", formId, EspBuilder.Cat([EspBuilder.Sub("NAME", EspBuilder.U32(baseRaw)),
            .. extra, EspBuilder.Sub("DATA", EspBuilder.F32(x, y, z, 0, 0, 1.5708f))]));

    private static XfixLoadOrder Order(string dir, params string[] names) =>
        XfixLoadOrder.Build(names.Select(n => (n, Path.Combine(dir, n))));

    [Test]
    public static void Load_order_resolves_raw_formids_through_each_plugins_masters()
    {
        var d = Dir();
        new EspBuilder().Save(d, "A.esm");
        new EspBuilder().Light().Master("A.esm").Save(d, "L.esp");
        new EspBuilder().Master("A.esm").Master("L.esp").Save(d, "B.esp");
        var lo = Order(d, "A.esm", "L.esp", "B.esp", "Missing.esp");
        Assert.Equal(3, lo.Plugins.Count, "a plugin with no file is left out");
        Assert.Equal(XfixLoadOrder.Key(0, 0x800), lo.Resolve(2, 0x00000800), "index 0 = A.esm");
        Assert.Equal(XfixLoadOrder.Key(1, 0x801), lo.Resolve(2, 0x01000801), "index 1 = L.esp");
        Assert.Equal(XfixLoadOrder.Key(2, 0x802), lo.Resolve(2, 0x02000802), "the plugin's own slot");
        Assert.Equal(XfixLoadOrder.Key(2, 0x802), lo.Resolve(2, 0x03000802), "past its own slot: the plugin itself, as the game and xEdit read it");
        Assert.Equal(XfixLoadOrder.None, lo.Resolve(2, 0), "blank");
        Assert.Equal("FE000801", lo.FormKey(XfixLoadOrder.Key(1, 0x801)), "light plugin: FE + index + 12-bit id");
        Assert.Equal("01000802", lo.FormKey(XfixLoadOrder.Key(2, 0x802)), "B.esp is the second full plugin");
        Assert.Equal("000801:L.esp", lo.HouseCarlId(XfixLoadOrder.Key(1, 0x801)), "houseCARL's form");
        Assert.Equal(0x01000800u, lo.RawIn(1, XfixLoadOrder.Key(1, 0x800)) ?? 0, "L.esp names its own records at index 1");
    }

    [Test]
    public static void Records_are_walked_with_their_cell_and_compressed_bodies_inflated()
    {
        var d = Dir();
        new EspBuilder()
            .Top("WEAP", EspBuilder.Record("WEAP", 0x800, EspBuilder.Sub("EDID", EspBuilder.Z("Sword")), compress: true))
            .Interior(0x900, EspBuilder.Sub("EDID", EspBuilder.Z("Room")), Refr(0x901, 0x800, 1, 2, 3))
            .Save(d, "A.esm");
        var seen = new List<(string, uint, uint, string)>();
        Assert.True(EspRecords.Walk(Path.Combine(d, "A.esm"), null, r => seen.Add((r.Signature, r.FormId, r.ParentCell, r.Text(EspRecords.Sig("EDID"))))), "walks to the end");
        Assert.Equal("WEAP 800 0 Sword|CELL 900 0 Room|REFR 901 900 ", string.Join("|", seen.Select(s => $"{s.Item1} {s.Item2:X} {s.Item3:X} {s.Item4}")), "records, cells, refs");
    }

    private static string KeywordFixture(string d)
    {
        // A.esm: a keyword, a static and a weapon whose keyword list holds one good entry and four bad ones; B.esp overrides
        // a second weapon with a clean list (only the winner counts)
        var kwda = EspBuilder.U32(0, 0x800, 0x801, 0x999, 0x05000001);
        new EspBuilder()
            .Top("KYWD", EspBuilder.Record("KYWD", 0x800, EspBuilder.Sub("EDID", EspBuilder.Z("WeapTypeSword"))))
            .Top("STAT", EspBuilder.Record("STAT", 0x801, EspBuilder.Sub("EDID", EspBuilder.Z("Rock"))))
            .Top("WEAP",
                EspBuilder.Record("WEAP", 0x802, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z("BadSword")),
                    EspBuilder.Sub("KSIZ", EspBuilder.U32(5)), EspBuilder.Sub("KWDA", kwda))),
                EspBuilder.Record("WEAP", 0x803, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z("FixedSword")),
                    EspBuilder.Sub("KSIZ", EspBuilder.U32(1)), EspBuilder.Sub("KWDA", EspBuilder.U32(0))), compress: true))
            .Save(d, "A.esm");
        new EspBuilder().Master("A.esm")
            .Top("WEAP", EspBuilder.Record("WEAP", 0x803, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z("FixedSword")),
                EspBuilder.Sub("KSIZ", EspBuilder.U32(1)), EspBuilder.Sub("KWDA", EspBuilder.U32(0x800)))))
            .Save(d, "B.esp");
        return d;
    }

    [Test]
    public static void Invalid_keywords_finds_blank_missing_and_wrong_type_entries_on_winners()
    {
        var d = KeywordFixture(Dir());
        var lo = Order(d, "A.esm", "B.esp");
        var r = InvalidKeywords.Run(lo);
        Assert.Equal(2, r.RecordsChecked, "two weapons with keywords");
        Assert.Equal(6, r.EntriesChecked, "five + one entries (the winner's list for the overridden one)");
        Assert.Equal("0 blank (NULL)|2 not a keyword (STAT)|3 not found|4 not found",
            string.Join("|", r.Findings.Select(f => $"{f.Index} {f.Reason}")), "Duke's three reasons, the good entry kept");
        Assert.True(r.Findings.All(f => f.Record == XfixLoadOrder.Key(0, 0x802) && f.Action == "remove"), "only the bad weapon");
        Assert.Equal("  - BadSword [WEAP:00000802]: removed keyword [STAT:00000801] (not a keyword (STAT))",
            InvalidKeywords.LogLine(lo, r.Findings[1]), "Duke's log line");
        var ops = InvalidKeywords.Ops(lo, r);
        Assert.Equal(1, ops.Count, "one patch");
        Assert.Equal("4,3,2,0", string.Join(",", ops[0].Select(o => o["key"]!.ToString())), "removed by position, highest first");
        Assert.True(ops[0].All(o => o["formid"]!.ToString() == "000802:A.esm" && o["field_path"]!.ToString() == "Keywords" && o["op"]!.ToString() == "Remove"),
            "houseCARL's Remove on Keywords of the record");
        Assert.Contains("Found 4 bad keyword entries on 1 record(s)", InvalidKeywords.Render(lo, r, "Test"), "report");
        Assert.Contains("nicktheduke", InvalidKeywords.Render(lo, r, "Test"), "credit line");
    }

    [Test]
    public static void Invalid_keywords_leaves_a_generator_output_winner_alone()
    {
        var d = Dir();
        new EspBuilder().Top("WEAP", EspBuilder.Record("WEAP", 0x802, EspBuilder.Sub("KWDA", EspBuilder.U32(0)))).Save(d, "A.esm");
        new EspBuilder().Master("A.esm").Top("WEAP", EspBuilder.Record("WEAP", 0x802, EspBuilder.Sub("KWDA", EspBuilder.U32(0)))).Save(d, "Synthesis.esp");
        var lo = Order(d, "A.esm", "Synthesis.esp");
        var r = InvalidKeywords.Run(lo);
        Assert.Equal(1, r.Findings.Count, "reported");
        Assert.Contains("generator", r.Findings[0].Action, "not patched: the generator's input is the place");
        Assert.Equal(0, InvalidKeywords.Ops(lo, r).Count, "no edit");
    }

    [Test]
    public static void Edits_split_at_the_master_limit_in_order()
    {
        var edits = Enumerable.Range(0, 5).Select(i => (i, (IReadOnlyCollection<string>)new[] { "Skyrim.esm", $"M{i}.esp" }));
        var parts = XfixCommon.SplitByMasters(edits, 3);
        Assert.Equal("0,1|2,3|4", string.Join("|", parts.Select(p => string.Join(",", p))), "a new part when the next edit's masters would pass the limit");
    }

    private static string StackFixture(string d)
    {
        // A.esm: two statics with one mesh, a marker, an interior cell with four objects; B.esp overrides the cell and puts
        // copies on top of them: a plain copy (A's loses), a copy of an object with an enable parent, a copy with an Editor
        // ID (B's is load-bearing, A's plain copy goes), a copy with an Editor ID of an object a linked ref points at (both
        // matter), a marker stack and a copy two units off
        new EspBuilder()
            .Top("STAT",
                EspBuilder.Record("STAT", 0x800, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z("RockA")), EspBuilder.Sub("MODL", EspBuilder.Z("Meshes\\Rock01.nif")))),
                EspBuilder.Record("STAT", 0x801, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z("RockB")), EspBuilder.Sub("MODL", EspBuilder.Z("rock01.nif")))),
                EspBuilder.Record("STAT", 0x802, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z("XMarkerHeading")), EspBuilder.Sub("MODL", EspBuilder.Z("marker.nif")))))
            .Interior(0x900, EspBuilder.Sub("EDID", EspBuilder.Z("Room")),
                Refr(0x901, 0x800, 100, 200, 300),
                Refr(0x902, 0x800, 500, 0, 0, EspBuilder.Sub("XESP", EspBuilder.U32(0x905, 0))),
                Refr(0x903, 0x800, 900, 0, 0),
                Refr(0x904, 0x800, -400, 0, 0),
                Refr(0x905, 0x802, 0, 0, 0),
                Refr(0x906, 0x800, 0, 0, 50))
            .Save(d, "A.esm");
        new EspBuilder().Master("A.esm")
            .Interior(0x900, EspBuilder.Sub("EDID", EspBuilder.Z("Room")),
                Refr(0x01000A01, 0x801, 100.4f, 199.6f, 300), // same mesh as RockA, within a unit
                Refr(0x01000A02, 0x800, 500, 0, 0),
                Refr(0x01000A03, 0x800, 900, 0, 0, EspBuilder.Sub("EDID", EspBuilder.Z("QuestRock"))),
                Refr(0x01000A04, 0x800, -400, 0, 0, EspBuilder.Sub("EDID", EspBuilder.Z("LinkedRock"))),
                Refr(0x01000A05, 0x802, 0, 0, 0),
                Refr(0x01000A06, 0x800, 0, 0, 52)) // two units off: no stack
            .Top("ACTI", EspBuilder.Record("ACTI", 0x01000B00, EspBuilder.Sub("XLKR", EspBuilder.U32(0, 0x904))))
            .Save(d, "B.esp");
        return d;
    }

    [Test]
    public static void Stacked_duplicates_keeps_the_later_copy_unless_the_other_is_load_bearing()
    {
        var d = StackFixture(Dir());
        var lo = Order(d, "A.esm", "B.esp");
        var r = StackedDuplicates.Run(lo);
        string Row(StackPair p) => $"{lo.FormKey(p.Kept)} {lo.FormKey(p.Copy)} {p.Action}";
        var rows = r.Pairs.Select(Row).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(4, rows.Count, "four stacks (the marker and the two-unit pair are no stack): " + string.Join(" | ", rows));
        Assert.True(rows.Contains("01000A01 00000901 disable"), "same mesh, B loads later: A's copy goes");
        Assert.True(rows.Contains("01000A02 00000902 left alone: has an enable parent (often a deliberate swap)"), "enable parent");
        Assert.True(rows.Contains("01000A03 00000903 disable"), "B's has an Editor ID and stays, A's plain copy goes");
        Assert.True(rows.Any(x => x.StartsWith("01000A04 00000904 left alone: both copies matter (other records point at it: B.esp ACTI:01000B00 in XLKR)")),
            "a linked ref points at A's copy: both stay, and the report says who");
        var ops = StackedDuplicates.Ops(lo, r);
        Assert.Equal("000901:A.esm 2048|000903:A.esm 2048", string.Join("|", ops.SelectMany(p => p).Select(o => $"{o["formid"]} {o["value"]}").Order()),
            "Initially Disabled (0x800) on the losing copies' winners");
        Assert.Contains("Kept FormID", string.Join("\n", StackedDuplicates.CsvLines(lo, r, false)), "Duke's CSV columns");
        Assert.Contains("-> report only", StackedDuplicates.LogLine(lo, r.Pairs.First(p => p.Action == "disable"), false), "report wording without a patch");
    }

    [Test]
    public static void Landscape_and_worldspace_blobs_never_point_at_a_placed_object()
    {
        // a real list (22 Dec, against Duke's 17 Nov run): a LAND height map whose bytes happened to equal a stacked object's
        // FormID made that copy "load-bearing", so the port kept Skyrim.esm's copy where Duke keeps the later mod's
        var d = Dir();
        new EspBuilder().Top("STAT", EspBuilder.Record("STAT", 0x800, EspBuilder.Sub("EDID", EspBuilder.Z("Rock"))))
            .Interior(0x900, [], Refr(0x12345, 0x800, 0, 0, 0), Refr(0x12346, 0x800, 0, 0, 0)).Save(d, "A.esm");
        var hit = EspBuilder.U32(7, 0x00012345, 9);
        new EspBuilder().Master("A.esm")
            .Top("LAND", EspBuilder.Record("LAND", 0x01000C00, EspBuilder.Cat(EspBuilder.Sub("VHGT", hit), EspBuilder.Sub("VNML", hit),
                EspBuilder.Sub("VCLR", hit), EspBuilder.Sub("VTXT", hit))))
            .Top("WRLD", EspBuilder.Record("WRLD", 0x01000C01, EspBuilder.Cat(EspBuilder.Sub("OFST", hit), EspBuilder.Sub("MHDT", hit))))
            .Top("MISC", EspBuilder.Record("MISC", 0x01000C02, EspBuilder.Sub("DATA", EspBuilder.U32(0x00012346))))
            .Save(d, "B.esp");
        var lo = Order(d, "A.esm", "B.esp");
        var refs = RefScan.Referenced(lo, [XfixLoadOrder.Key(0, 0x12345), XfixLoadOrder.Key(0, 0x12346)]);
        Assert.False(refs.ContainsKey(XfixLoadOrder.Key(0, 0x12345)), "height map, normals, colours, texture blends, offset table: no links");
        Assert.Equal("B.esp MISC:01000C02 in DATA", refs.GetValueOrDefault(XfixLoadOrder.Key(0, 0x12346)), "other data still errs towards in use");
    }

    [Test]
    public static void Stacked_duplicates_skips_cells_only_one_plugin_touches()
    {
        var d = Dir();
        new EspBuilder().Top("STAT", EspBuilder.Record("STAT", 0x800, EspBuilder.Sub("EDID", EspBuilder.Z("Rock"))))
            .Interior(0x900, [], Refr(0x901, 0x800, 0, 0, 0), Refr(0x902, 0x800, 0, 0, 0)).Save(d, "A.esm");
        var r = StackedDuplicates.Run(Order(d, "A.esm"));
        Assert.Equal(0, r.Pairs.Count, "a stack inside one plugin is not this script's job by default");
        Assert.Equal(1, r.CellsSkipped, "counted as skipped");
        var all = StackedDuplicates.Run(Order(d, "A.esm"), new StackedSettings { SkipSinglePluginCells = false });
        Assert.Equal(1, all.Pairs.Count, "SKIP_SINGLE_PLUGIN_CELLS off: reported");
        Assert.Equal("00000901", Order(d, "A.esm").FormKey(all.Pairs[0].Kept), "two copies from one plugin keep the lower FormID");
    }

    [Test]
    public static void Rotation_buckets_follow_dukes_rounding()
    {
        Assert.Equal(90, StackedDuplicates.RotBucket(1.5708, 1), "radians to degrees");
        Assert.Equal(0, StackedDuplicates.RotBucket(6.2831, 1), "359.99 folds onto 0");
        Assert.Equal(359, StackedDuplicates.RotBucket(-0.0175, 1), "negative angles fold into 0..359");
        Assert.Equal(400, StackedDuplicates.RotBucket(400, 1) + 360, "past 2 pi it is degrees already (40 + 360)");
        Assert.Equal(2, StackedDuplicates.Bucket(2.5, 1), "Delphi rounds halves to even");
    }

    [Test]
    public static void Navmesh_door_links_are_read_by_layout()
    {
        var nvnm = EspBuilder.Cat(EspBuilder.U32(12, 0xA5E9A03C, 0x3C, 0x900), EspBuilder.U32(1), EspBuilder.F32(1, 2, 3),
            EspBuilder.U32(1), new byte[16], EspBuilder.U32(1), EspBuilder.U32(0), EspBuilder.U32(0x01000777), new byte[2],
            EspBuilder.U32(1), new byte[2], EspBuilder.U32(0), EspBuilder.U32(0x01000904));
        Assert.Equal("3C,900,1000777,1000904", string.Join(",", RefScan.NavmeshLinks(nvnm).Select(x => x.ToString("X"))),
            "world, cell, edge-link navmesh, door");
    }

    internal static byte[] Nif(params string[] textures)
    {
        static byte[] Sized(string s) => [.. EspBuilder.U32((uint)s.Length), .. Encoding.ASCII.GetBytes(s)];
        static byte[] Short(string s) => [(byte)(s.Length + 1), .. Encoding.ASCII.GetBytes(s), 0];
        var block = EspBuilder.Cat(EspBuilder.U32((uint)textures.Length), textures.SelectMany(Sized).ToArray());
        return EspBuilder.Cat(Encoding.ASCII.GetBytes("Gamebryo File Format, Version 20.2.0.7\n"), EspBuilder.U32(0x14020007), [1],
            EspBuilder.U32(12), EspBuilder.U32(1), EspBuilder.U32(100), Short("x"), Short(""), Short(""),
            [1, 0], Sized("BSShaderTextureSet"), [0, 0], EspBuilder.U32((uint)block.Length), EspBuilder.U32(0, 0), EspBuilder.U32(0), block);
    }

    [Test]
    public static void Nif_texture_sets_are_read()
    {
        Assert.Equal("textures\\a_d.dds|textures\\a_n.dds", string.Join("|", NifTextures.Read(Nif("textures\\a_d.dds", "textures\\a_n.dds", "")) ?? []),
            "every slot with a path, empty slots dropped");
        Assert.Null(NifTextures.Read(Encoding.ASCII.GetBytes("Gamebryo File Format, Version 10.0.1.0\n....")), "other versions: not read");
    }

    [Test]
    public static void Missing_assets_reports_meshes_textures_and_facegen_as_broken_or_unused()
    {
        var d = Dir();
        var data = Path.Combine(d, "data");
        Directory.CreateDirectory(Path.Combine(data, "meshes"));
        File.WriteAllBytes(Path.Combine(data, "meshes", "ok.nif"), Nif("textures\\here.dds", "textures\\gone.dds"));
        File.WriteAllText(Path.Combine(data, "here.dds"), "");
        var v = new VirtualData();
        void Add(string rel, string full) => v.Files[rel] = [new Provider("Mod", true, full, null)];
        Add("meshes/ok.nif", Path.Combine(data, "meshes", "ok.nif"));
        Add("textures/here.dds", Path.Combine(data, "here.dds"));
        // ACBS: flags 0, template flags 0; race with the FaceGen head flag (DATA flags at 32 = 2)
        var acbs = new byte[24];
        var raceData = new byte[36];
        BinaryPrimitives.WriteUInt32LittleEndian(raceData.AsSpan(32), 2);
        new EspBuilder()
            .Top("RACE", EspBuilder.Record("RACE", 0x810, EspBuilder.Sub("DATA", raceData)))
            .Top("STAT",
                EspBuilder.Record("STAT", 0x800, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z("NoMesh")), EspBuilder.Sub("MODL", EspBuilder.Z("Data\\Meshes\\gone.nif")))),
                EspBuilder.Record("STAT", 0x801, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z("HasMesh")), EspBuilder.Sub("MODL", EspBuilder.Z("ok.nif")))))
            .Top("TXST", EspBuilder.Record("TXST", 0x802, EspBuilder.Cat(EspBuilder.Sub("TX00", EspBuilder.Z("here.dds")), EspBuilder.Sub("TX01", EspBuilder.Z("missing_n.dds")))))
            .Top("NPC_", EspBuilder.Record("NPC_", 0x803, EspBuilder.Cat(EspBuilder.Sub("ACBS", acbs), EspBuilder.Sub("RNAM", EspBuilder.U32(0x810)))))
            .Interior(0x900, [], Refr(0x901, 0x801, 0, 0, 0))
            .Save(d, "Mod.esp");
        var lo = Order(d, "Mod.esp");
        var r = MissingAssets.Run(lo, v);
        var rows = r.Findings.Select(f => $"{f.Category.Split(' ')[0]} {f.Kind} {f.EditorId}{f.Sig} {f.Missing}").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(string.Join("\n", new[]
        {
            "BROKEN Texture (inside mesh) HasMeshSTAT textures\\gone.dds",
            "UNUSED FaceGen face tint NPC_ textures\\actors\\character\\facegendata\\facetint\\mod.esp\\00000803.dds",
            "UNUSED FaceGen head mesh NPC_ meshes\\actors\\character\\facegendata\\facegeom\\mod.esp\\00000803.nif",
            "UNUSED Mesh NoMeshSTAT meshes\\gone.nif",
            "UNUSED Texture (texture set) TXST textures\\missing_n.dds",
        }.Order(StringComparer.Ordinal)), string.Join("\n", rows), "Duke's kinds; the placed static is in use");
        Assert.Equal(1, r.Nifs, "one mesh read");
        Assert.Contains("Category,Kind,Editor ID,Type,FormID,Winning plugin,Missing file,Note", string.Join("\n", MissingAssets.CsvLines(lo, r)), "Duke's CSV columns");
    }

    [Test]
    public static void Missing_assets_leaves_the_players_face_alone()
    {
        var d = Dir();
        var acbs = new byte[24];
        var raceData = new byte[36];
        BinaryPrimitives.WriteUInt32LittleEndian(raceData.AsSpan(32), 2);
        new EspBuilder()
            .Top("RACE", EspBuilder.Record("RACE", 0x810, EspBuilder.Sub("DATA", raceData)))
            .Top("NPC_",
                EspBuilder.Record("NPC_", 0x7, EspBuilder.Cat(EspBuilder.Sub("ACBS", acbs), EspBuilder.Sub("RNAM", EspBuilder.U32(0x810)))),
                EspBuilder.Record("NPC_", 0x803, EspBuilder.Cat(EspBuilder.Sub("ACBS", acbs), EspBuilder.Sub("RNAM", EspBuilder.U32(0x810)))))
            .Save(d, "Skyrim.esm");
        var r = MissingAssets.Run(Order(d, "Skyrim.esm"), new VirtualData(), new MissingSettings { SkipOfficialWinners = false });
        Assert.Equal("00000803,00000803", string.Join(",", r.Findings.Select(f => XfixLoadOrder.ObjectOf(f.Record).ToString("X8"))),
            "the other NPC's head and tint are missing; the player's face comes from the character menu");
    }

    [Test]
    public static void Missing_assets_paths_are_normalised_like_dukes()
    {
        Assert.Equal("meshes\\a\\b.nif", MissingAssets.Norm("Data/Meshes/A/B.nif", "meshes"), "data prefix and case");
        Assert.Equal("meshes\\a.nif", MissingAssets.Norm("C:\\Games\\Skyrim\\Data\\meshes\\a.nif", "meshes"), "a full path is cut at \\meshes\\");
        Assert.Equal("textures\\x.dds", MissingAssets.Norm("\\x.dds", "textures"), "the folder is added");
        Assert.Equal("", MissingAssets.Norm("  ", "textures"), "empty");
    }

    [Test]
    public static void Xfix_command_writes_report_csv_and_houseCARL_plan_without_houseCARL()
    {
        using var sb = new Sandbox();
        var mod = Path.Combine(sb.Root, "mods", "Keyword Mod");
        KeywordFixture(mod);
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"), "+Keyword Mod\n+Config Mod\n+Dll Mod\n");
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "plugins.txt"), "*A.esm\n*B.esp\n");
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "loadorder.txt"), "A.esm\nB.esp\n");
        var outDir = Path.Combine(sb.Root, "xfix-out");
        var (code, text) = sb.Run("xfix", "invalid-keywords", "--plan", "--out", outDir);
        Assert.Equal(0, code, text);
        Assert.Contains("4 bad on 1 records", text, "summary line");
        Assert.True(File.Exists(Path.Combine(outDir, "Clean Invalid Keywords.csv")), "CSV");
        Assert.Contains("removed keyword", File.ReadAllText(Path.Combine(outDir, "Clean Invalid Keywords.log")), "Duke's log lines");
        Assert.Contains("\"Remove\"", File.ReadAllText(Path.Combine(outDir, "Concord - Clean Invalid Keywords Patch.ops.json")), "the houseCARL manifest");
        Assert.Contains("Patch plan", File.ReadAllText(Path.Combine(outDir, "report.md")), "report");
        var (bad, why) = sb.Run("xfix", "missing-assets", "--plan");
        Assert.True(bad != 0 && why.Contains("report only"), "Missing Assets has no patch");
    }

    [Test]
    public static void Xfix_short_names_and_json_answer_for_the_window()
    {
        using var sb = new Sandbox();
        KeywordFixture(Path.Combine(sb.Root, "mods", "Keyword Mod"));
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"), "+Keyword Mod\n+Config Mod\n+Dll Mod\n");
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "plugins.txt"), "*A.esm\n*B.esp\n");
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "loadorder.txt"), "A.esm\nB.esp\n");
        var (code, so, se) = sb.RunSplit("xfix", "keywords", "--plan", "--json");
        Assert.Equal(0, code, se);
        var js = System.Text.Json.Nodes.JsonNode.Parse(so)!;
        Assert.Equal("invalid-keywords", js["port"]!.GetValue<string>(), "the short name is the port");
        Assert.Equal(4, js["findings"]!.GetValue<int>(), "findings");
        Assert.Equal(4, js["counts"]!["bad"]!.GetValue<int>(), "counts");
        Assert.Equal(4, js["items"]!.AsArray().Count, "the top items as plain lines");
        Assert.Contains("removed keyword", js["items"]![0]!.GetValue<string>(), "Duke's log words");
        Assert.True(js["plan"]!.GetValue<bool>() && js["edits"]!.GetValue<int>() > 0, "--plan: the planned edits");
        Assert.Equal("Concord - Clean Invalid Keywords Patch.esp", js["patches"]![0]!.GetValue<string>(), "the patch the plan would make");
        Assert.False(js["originalsEdited"]!.GetValue<bool>() || js["written"]!.GetValue<bool>(), "a preview writes no plugin");
        Assert.True(File.Exists(js["report"]!.GetValue<string>()), "the report it names");
        Assert.Contains("Clean Invalid Keywords:", se, "the plain lines go to stderr with --json");
        var (c2, so2, _) = sb.RunSplit("xfix", "assets", "--json");
        Assert.Equal(0, c2, so2);
        Assert.Equal("missing-assets", System.Text.Json.Nodes.JsonNode.Parse(so2)!["port"]!.GetValue<string>(), "xfix assets is Missing Assets");
        foreach (var (word, port) in new[] { ("stacked", "stacked-duplicates"), ("gear", "npc-gear-duplicates"), ("zrange", "z-range"), ("ZRange", "z-range"), ("udr", "udr") })
            Assert.Equal(port, Concord.Cli.Program.XfixPortName(word), word);
        Assert.True(Concord.Cli.Program.FullCapabilities.Contains("xfix-json"), "the window's card asks for xfix-json");
    }

    // ---- NPC Gear Duplicates: the cases Duke's script names (dual wielders, miners and woodcutters, the player, template
    // inventories, the default outfit, Use All and death item lists, never losing gear) ----

    private static byte[] Edid(string s) => EspBuilder.Sub("EDID", EspBuilder.Z(s));
    private static byte[] Armor(uint id, string edid, uint slots) =>
        EspBuilder.Record("ARMO", id, EspBuilder.Cat(Edid(edid), EspBuilder.Sub("BOD2", EspBuilder.U32(slots, 0))));
    private static byte[] Weapon(uint id, string edid, byte anim) =>
        EspBuilder.Record("WEAP", id, EspBuilder.Cat(Edid(edid), EspBuilder.Sub("DNAM", [anim, .. new byte[99]])));
    private static byte[] Cnto(uint item, int count) => EspBuilder.Sub("CNTO", EspBuilder.Cat(EspBuilder.U32(item), BitConverter.GetBytes(count)));
    private static byte[] Acbs(ushort templateFlags)
    {
        var b = new byte[24];
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(18), templateFlags);
        return EspBuilder.Sub("ACBS", b);
    }
    private static byte[] Npc(uint id, string edid, params byte[][] subs) => EspBuilder.Record("NPC_", id, EspBuilder.Cat([Edid(edid), Acbs(0), .. subs]));
    private static byte[] Lvlo(uint item, ushort count) =>
        EspBuilder.Sub("LVLO", EspBuilder.Cat(BitConverter.GetBytes((ushort)1), new byte[2], EspBuilder.U32(item), BitConverter.GetBytes(count), new byte[2]));
    private static byte[] Lvli(uint id, string edid, byte flags, params byte[][] entries) =>
        EspBuilder.Record("LVLI", id, EspBuilder.Cat([Edid(edid), EspBuilder.Sub("LVLF", [flags]), EspBuilder.Sub("LLCT", [(byte)entries.Length]), .. entries]));

    private const uint CuirassA = 0x800, CuirassB = 0x801, Boots = 0x802, Robes = 0x803, Sword = 0x810, Sword2 = 0x811,
        Bow = 0x812, Bow2 = 0x813, Pickaxe = 0x814, WoodAxe = 0x815, Greatsword = 0x816, Arrows = 0x820;

    private static string GearFixture(string d)
    {
        // Skyrim.esm: the gear, the player, NPCs, an outfit and lists; B.esp overrides two NPCs and adds an item to each
        new EspBuilder()
            .Top("ARMO", Armor(CuirassA, "CuirassA", 0x4), Armor(CuirassB, "CuirassB", 0x4), Armor(Boots, "Boots", 0x80),
                Armor(Robes, "Robes", 0x84))
            .Top("WEAP", Weapon(Sword, "Sword", 1), Weapon(Sword2, "Sword2", 1), Weapon(Bow, "Bow", 7), Weapon(Bow2, "Bow2", 7),
                Weapon(Pickaxe, "Pickaxe", 6), Weapon(WoodAxe, "Axe01", 6), Weapon(Greatsword, "Greatsword", 5))
            .Top("AMMO", EspBuilder.Record("AMMO", Arrows, Edid("Arrows")))
            .Top("NPC_",
                Npc(0x7, "Player", Cnto(CuirassA, 1), Cnto(CuirassB, 1)),
                Npc(0x830, "Bandit", Cnto(CuirassA, 1), Cnto(Sword, 1), Cnto(Sword2, 1), Cnto(Bow, 1), Cnto(Arrows, 50), Cnto(Boots, 3)),
                Npc(0x831, "Miner", Cnto(Pickaxe, 1), Cnto(WoodAxe, 1), Cnto(Greatsword, 1)),
                EspBuilder.Record("NPC_", 0x832, EspBuilder.Cat(Edid("Templated"), Acbs(0x100), EspBuilder.Sub("TPLT", EspBuilder.U32(0x830)),
                    Cnto(CuirassA, 1), Cnto(CuirassB, 1))),
                Npc(0x833, "Outfitted", Cnto(CuirassA, 1), Cnto(Sword, 1), EspBuilder.Sub("DOFT", EspBuilder.U32(0x840))),
                Npc(0x834, "Robed", Cnto(Robes, 1)),
                Npc(0x835, "Lists", Cnto(0x850, 1), Cnto(0x851, 1), EspBuilder.Sub("INAM", EspBuilder.U32(0x852))))
            .Top("OTFT", EspBuilder.Record("OTFT", 0x840, EspBuilder.Cat(Edid("Outfit"), EspBuilder.Sub("INAM", EspBuilder.U32(CuirassA, Boots, CuirassB)))))
            .Top("LVLI",
                Lvli(0x850, "UseAllKit", 0x04, Lvlo(CuirassA, 1), Lvlo(CuirassB, 1), Lvlo(Arrows, 40)),
                Lvli(0x851, "MixedPick", 0x00, Lvlo(Sword, 1), Lvlo(Boots, 1)),
                Lvli(0x852, "DeathUseAll", 0x04, Lvlo(Bow, 1), Lvlo(Bow2, 1)))
            .Save(d, "Skyrim.esm");
        new EspBuilder().Master("Skyrim.esm")
            .Top("NPC_",
                Npc(0x830, "Bandit", Cnto(CuirassA, 1), Cnto(Sword, 1), Cnto(Sword2, 1), Cnto(Bow, 1), Cnto(Arrows, 50), Cnto(Boots, 3),
                    Cnto(CuirassB, 1), Cnto(Bow2, 1)),
                Npc(0x834, "Robed", Cnto(Robes, 1), Cnto(CuirassB, 1)))
            .Save(d, "B.esp");
        return d;
    }

    private static string Changes(GearReport r, ulong rec) =>
        string.Join("|", r.Changes.Where(c => c.Record == rec).Select(c => $"{c.Index} {c.Change} {c.ItemLabel.Split(' ')[0]} {c.From}->{c.To}"));

    [Test]
    public static void Gear_duplicates_keep_the_newest_mods_entry_and_fix_counts()
    {
        var lo = Order(GearFixture(Dir()), "Skyrim.esm", "B.esp");
        var r = NpcGearDuplicates.Run(lo);
        // Bandit: B.esp added CuirassB and Bow2, so the older CuirassA and Bow go; swords stay (dual wield), 50 arrows -> 20,
        // three boots -> 1
        Assert.Equal("4 ammo Arrows 50->20|3 remove Bow 1->0|5 count Boots 3->1|0 remove CuirassA 1->0",
            Changes(r, XfixLoadOrder.Key(0, 0x830)), "newest mod's entries kept, one-handers kept, counts fixed (xEdit's order: items by FormID, last first)");
        var bow = r.Changes.Single(c => c.Record == XfixLoadOrder.Key(0, 0x830) && c.Index == 3);
        Assert.Equal("same slot as Bow2 [WEAP:00000813] from B.esp; this one came from Skyrim.esm", bow.Reason, "Duke's reason text");
        Assert.Equal("  - Bandit [NPC_:00000830]: removed Bow [WEAP:00000812] (same slot as Bow2 [WEAP:00000813] from B.esp; this one came from Skyrim.esm)",
            NpcGearDuplicates.LogLine(lo, bow), "Duke's log line");
    }

    [Test]
    public static void Gear_duplicates_read_an_over_indexed_own_formid_as_the_plugins_own_record()
    {
        // a real list (22 Dec, against Duke's 17 Nov run): DH SIB_Clothes.esp (4 masters) puts its own circlet into Skyrim.esm's
        // UlfricOutfit as 05000868; the game and xEdit read that as its own record, so Ulfric's gag (same slot) goes
        var d = Dir();
        new EspBuilder()
            .Top("ARMO", Armor(0x800, "ArmorGag", 0x1000))
            .Top("NPC_", Npc(0x830, "Ulfric", Cnto(0x800, 1), EspBuilder.Sub("DOFT", EspBuilder.U32(0x840))))
            .Top("OTFT", EspBuilder.Record("OTFT", 0x840, EspBuilder.Cat(Edid("UlfricOutfit"), EspBuilder.Sub("INAM", EspBuilder.U32(0x800)))))
            .Save(d, "Skyrim.esm");
        new EspBuilder().Master("Skyrim.esm")
            .Top("ARMO", Armor(0x01000868, "Circlet", 0x1000))
            .Top("OTFT", EspBuilder.Record("OTFT", 0x840, EspBuilder.Cat(Edid("UlfricOutfit"), EspBuilder.Sub("INAM", EspBuilder.U32(0x05000868)))))
            .Save(d, "SIB.esp");
        var lo = Order(d, "Skyrim.esm", "SIB.esp");
        Assert.Equal(XfixLoadOrder.Key(1, 0x868), lo.Resolve(1, 0x05000868), "index 5 in a plugin with one master: the plugin itself");
        var r = NpcGearDuplicates.Run(lo);
        Assert.Equal("0 remove ArmorGag 1->0", Changes(r, XfixLoadOrder.Key(0, 0x830)), "the gag shares the outfit circlet's slot");
    }

    [Test]
    public static void Gear_duplicates_count_misc_entries_in_a_pick_one_list_as_no_slot()
    {
        // a real list (22 Dec): PALEGORE's SDL_CreeperMurderTrophies picks one of 24 entries, 8 of them rings; Duke reads the
        // misc items as filling no slot, so the list always fills none and the NPC's count of 10 stays
        var d = Dir();
        new EspBuilder()
            .Top("ARMO", Armor(0x800, "Ring", 0x40))
            .Top("MISC", EspBuilder.Record("MISC", 0x801, Edid("Trophy")))
            .Top("NPC_", Npc(0x830, "Prowler", Cnto(0x850, 10)), Npc(0x831, "Collector", Cnto(0x851, 10)))
            .Top("LVLI", Lvli(0x850, "PickOne", 0x03, Lvlo(0x801, 1), Lvlo(0x800, 1)),
                Lvli(0x851, "AllOfThem", 0x04, Lvlo(0x801, 1), Lvlo(0x800, 1)))
            .Save(d, "Skyrim.esm");
        var r = NpcGearDuplicates.Run(Order(d, "Skyrim.esm"));
        Assert.Equal("", Changes(r, XfixLoadOrder.Key(0, 0x830)), "a pick-one list with a misc item always fills no slot");
        Assert.Equal("0 count AllOfThem 10->1", Changes(r, XfixLoadOrder.Key(0, 0x831)), "a Use All list hands out the ring: worn count to 1");
    }

    [Test]
    public static void Gear_duplicates_leave_tools_the_player_and_template_inventories_alone()
    {
        var lo = Order(GearFixture(Dir()), "Skyrim.esm", "B.esp");
        var r = NpcGearDuplicates.Run(lo);
        Assert.Equal("", Changes(r, XfixLoadOrder.Key(0, 0x831)), "pickaxe and woodcutter's axe never count against the greatsword");
        Assert.Equal("", Changes(r, XfixLoadOrder.Key(0, 0x7)), "the player's starting inventory");
        Assert.Equal("", Changes(r, XfixLoadOrder.Key(0, 0x832)), "inventory from the template");
        Assert.Equal(1, r.TemplateSkipped, "counted as skipped");
    }

    [Test]
    public static void Gear_duplicates_check_outfits_lists_and_never_lose_gear()
    {
        var lo = Order(GearFixture(Dir()), "Skyrim.esm", "B.esp");
        var r = NpcGearDuplicates.Run(lo);
        Assert.Equal("0 remove CuirassA 1->0", Changes(r, XfixLoadOrder.Key(0, 0x833)), "the outfit fills that slot");
        Assert.Contains("default outfit Outfit [OTFT:00000840]", r.Changes.Single(c => c.Record == XfixLoadOrder.Key(0, 0x833)).Reason, "reason names the outfit");
        Assert.Equal("2 remove CuirassB 1->0", Changes(r, XfixLoadOrder.Key(0, 0x840)), "two cuirasses in the outfit: same plugin, the later entry goes");
        var robed = r.Changes.Single(c => c.Record == XfixLoadOrder.Key(0, 0x834));
        Assert.True(robed.ItemLabel.StartsWith("CuirassB") && robed.Reason.EndsWith("kept the entry that covers both"),
            "the newer cuirass goes because the robes also give the feet slot");
        Assert.Equal("2 ammo Arrows 40->20|1 remove CuirassB 1->0", Changes(r, XfixLoadOrder.Key(0, 0x850)), "Use All list: clash + ammo cap");
        Assert.Equal("", Changes(r, XfixLoadOrder.Key(0, 0x851)), "a list that picks one entry is never a clash");
        Assert.Equal("1 remove Bow2 1->0", Changes(r, XfixLoadOrder.Key(0, 0x852)), "Use All death item list");
        Assert.Equal("", Changes(r, XfixLoadOrder.Key(0, 0x835)), "a mixed pick list fills no slot, so no clash with the kit");
    }

    [Test]
    public static void Gear_duplicates_plan_sets_counts_then_removes_highest_first()
    {
        var lo = Order(GearFixture(Dir()), "Skyrim.esm", "B.esp");
        var ops = NpcGearDuplicates.Ops(lo, NpcGearDuplicates.Run(lo));
        Assert.Equal(1, ops.Count, "one patch");
        var bandit = ops[0].Where(o => o["formid"]!.ToString() == "000830:Skyrim.esm").Select(o => $"{o["op"]} {o["field_path"]} {o["key"]}{o["value"]}");
        Assert.Equal("Set Items[4].Item.Count 20|Set Items[5].Item.Count 1|Remove Items 3|Remove Items 0", string.Join("|", bandit), "counts by original position, then removals");
        Assert.True(ops[0].Any(o => o["formid"]!.ToString() == "000850:Skyrim.esm" && o["field_path"]!.ToString() == "Entries[2].Data.Count"), "list counts");
        Assert.True(ops[0].Any(o => o["formid"]!.ToString() == "000840:Skyrim.esm" && o["field_path"]!.ToString() == "Items" && o["key"]!.ToString() == "2"), "outfit removal");
        var oldest = NpcGearDuplicates.Run(lo, new GearSettings { KeepNewestMod = false });
        Assert.Contains("remove CuirassB", Changes(oldest, XfixLoadOrder.Key(0, 0x830)), "KEEP_NEWEST_MOD = False keeps the oldest");
    }

    [Test]
    public static void Weapon_class_follows_animation_type_then_keywords()
    {
        Assert.Equal("bow", NpcGearDuplicates.WeaponClassOf(7, _ => false, () => false), "animation type");
        Assert.Equal("warhammer", NpcGearDuplicates.WeaponClassOf(6, k => k == "warhammer", () => false), "two-hand axe with a warhammer keyword");
        Assert.Equal("battleaxe", NpcGearDuplicates.WeaponClassOf(6, _ => false, () => false), "two-hand axe");
        Assert.Equal("greatsword", NpcGearDuplicates.WeaponClassOf(-1, k => k == "weaptypegreatsword", () => false), "no animation data: keywords, greatsword before sword");
        Assert.Equal("weapon", NpcGearDuplicates.WeaponClassOf(42, _ => false, () => false), "unknown");
    }

    // ---- Z-range (Rob's z-range scripts, with Kojak) ----

    private static byte[] Navm(uint id, params float[] zs)
    {
        var verts = zs.SelectMany(z => EspBuilder.F32(10, 20, z)).ToArray();
        var nvnm = EspBuilder.Cat(EspBuilder.U32(12, 0xA5E9A03C, 0, 0x900, (uint)zs.Length), verts, EspBuilder.U32(0, 0, 0));
        return EspBuilder.Record("NAVM", id, EspBuilder.Sub("NVNM", nvnm));
    }

    [Test]
    public static void Z_range_finds_objects_and_navmeshes_outside_the_band()
    {
        var d = Dir();
        new EspBuilder()
            .Interior(0x900, Edid("Cave"), Refr(0x901, 0x800, 1, 2, -40000), Refr(0x902, 0x800, 1, 2, 35000), Refr(0x903, 0x800, 1, 2, 100),
                Navm(0x904, 0, -31700, 5), Navm(0x905, 0, 10, 20))
            .Save(d, "A.esm");
        new EspBuilder().Master("A.esm")
            .Interior(0x900, Edid("Cave"), Refr(0x903, 0x800, 1, 2, -30001), EspBuilder.Record("NAVM", 0x905, [], EspRecord.FlagDeleted))
            .Save(d, "B.esp");
        var lo = Order(d, "A.esm", "B.esp");
        var r = ZRange.Run(lo);
        Assert.Equal(3, r.Of("ref"), "two below (one moved there by B.esp's override), one above");
        Assert.Equal(1, r.Of("navmesh"), "one navmesh reaches below");
        Assert.Equal(1, r.Of("deleted navmesh"), "B.esp deletes a navmesh");
        var nav = r.Findings.Single(f => f.Kind == "navmesh");
        Assert.Equal(-31700f, nav.ZMin, "lowest vertex");
        Assert.Equal("Cave", nav.CellLabel, "cell name");
        var moves = r.Findings.Where(f => f.Action == "set z to -30000").Select(f => lo.FormKey(f.Record)).OrderBy(x => x);
        Assert.Equal("00000901,00000903", string.Join(",", moves), "only objects below the band are moved");
        var xy = ZRange.Positions(lo, r);
        var ops = ZRange.Ops(lo, r, k => xy.TryGetValue(k, out var v) ? v : null);
        Assert.Equal("000901:A.esm=1,2,-30000|000903:A.esm=1,2,-30000",
            string.Join("|", ops[0].Select(o => $"{o["formid"]}={o["value"]}").OrderBy(x => x)), "x and y kept, z -30000");
        Assert.Contains("robertgk2017", ZRange.Render(lo, r, "Test"), "credit line");
    }

    [Test]
    public static void Z_range_plan_skips_refs_that_would_not_move()
    {
        var d = Dir();
        new EspBuilder()
            .Interior(0x900, Edid("Cave"), Refr(0x901, 0x800, 1, 2, -40000), Refr(0x902, 0x800, 3, 4, -35000))
            .Save(d, "A.esm");
        var lo = Order(d, "A.esm");
        var r = ZRange.Run(lo);
        var low = r.Findings.Single(f => f.Record == XfixLoadOrder.Key(0, 0x901));
        // a ref already at -30000 (a finding built by hand: Run keeps the band inclusive) and one whose x and y are unread
        var atLimit = low with { ZMin = -30000f, ZMax = -30000f };
        var noXy = r.Findings.Single(f => f.Record == XfixLoadOrder.Key(0, 0x902));
        var ops = ZRange.Ops(lo, new ZReport(r.Refs, r.Navmeshes, [atLimit, noXy], []), k => k == noXy.Record ? null : (1f, 2f));
        Assert.Equal(0, ops.Sum(p => p.Count), "no edit for a ref that would not move, none that would send a ref to 0,0");
        ops = ZRange.Ops(lo, r, k => k == noXy.Record ? null : (1f, 2f));
        Assert.Equal("000901:A.esm=1,2,-30000", string.Join("|", ops.SelectMany(p => p).Select(o => $"{o["formid"]}={o["value"]}")), "the real move stays");
    }

    [Test]
    public static void Xfix_takes_the_workspace_lock_only_to_apply()
    {
        Assert.False(Concord.Cli.Program.Writes(["xfix", "z-range"]), "a report writes only its run folder");
        Assert.False(Concord.Cli.Program.Writes(["xfix", "npc-gear-duplicates", "--plan"]), "a plan writes only its run folder");
        Assert.False(Concord.Cli.Program.Writes(["xfix", "stacked-duplicates", "--apply", "--dry-run"]), "a dry run writes nothing");
        Assert.True(Concord.Cli.Program.Writes(["xfix", "z-range", "--apply"]), "--apply writes the patch: it waits for other writers");
        Assert.True(Concord.Cli.Program.Writes(["xfix", "invalid-keywords", "--plan", "--APPLY"]), "any case");
    }
}
