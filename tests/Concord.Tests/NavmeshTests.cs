using System.Text;
using Concord.Core.Navmesh;

namespace Concord.Tests;

/// <summary>The navmesh doctor on small built plugins: a world with three navmeshes in a row (A | B | C, 100 u squares),
/// NVMI entries and NAVI preferred paths, and override plugins that delete, sink (retire) or bring back a mesh.</summary>
public static class NavmeshTests
{
    private const uint World = 0x3C, Cell = 0xD74, NaviFid = 0x012FB4;
    private const uint A = 0x800, B = 0x801, C = 0x802;

    // ---------------------------------------------------------------- plugin bytes

    private static byte[] Sub(string sig, byte[] d) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)d.Length), .. d];

    private static byte[] Rec(string sig, uint flags, uint fid, byte[] body) =>
        [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes(body.Length), .. BitConverter.GetBytes(flags), .. BitConverter.GetBytes(fid),
         .. new byte[4], .. BitConverter.GetBytes((ushort)44), .. new byte[2], .. body];

    private static byte[] Grup(byte[] label, int type, byte[] content) =>
        [.. Encoding.ASCII.GetBytes("GRUP"), .. BitConverter.GetBytes(24 + content.Length), .. label, .. BitConverter.GetBytes(type), .. new byte[8], .. content];

    private static byte[] Label(string sig) => Encoding.ASCII.GetBytes(sig);
    private static byte[] Label(uint v) => BitConverter.GetBytes(v);

    private static byte[] Plugin(string[] masters, params byte[][] groups)
    {
        var h = Sub("HEDR", [.. BitConverter.GetBytes(1.71f), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(0x800)]);
        foreach (var m in masters) h = [.. h, .. Sub("MAST", [.. Encoding.ASCII.GetBytes(m), 0]), .. Sub("DATA", new byte[8])];
        byte[] b = Rec("TES4", 0, 0, h);
        foreach (var g in groups) b = [.. b, .. g];
        return b;
    }

    /// <summary>The WRLD top group: the world, one exterior cell (0,0) and its navmeshes.</summary>
    private static byte[] Worlds(uint worldFid, uint cellFid, params byte[][] navms)
    {
        var cell = Rec("CELL", 0, cellFid, [.. Sub("EDID", [.. "TestCell"u8, 0]), .. Sub("DATA", [2]), .. Sub("XCLC", new byte[12])]);
        var temp = Grup(Label(cellFid), 9, navms.SelectMany(x => x).ToArray());
        var cellChildren = Grup(Label(cellFid), 6, temp);
        var sub = Grup(Label(0u), 5, [.. cell, .. cellChildren]);
        var block = Grup(Label(0u), 4, sub);
        var world = Rec("WRLD", 0, worldFid, Sub("EDID", [.. "TestWorld"u8, 0]));
        return Grup(Label("WRLD"), 0, [.. world, .. Grup(Label(worldFid), 1, block)]);
    }

    /// <summary>A 100 u square mesh at x0..x0+100, two triangles: T0 (v0 v1 v2, edge 1 = the east side x0+100) and
    /// T1 (v0 v2 v3, edge 2 = the west side x0). east / west: (navmesh, its triangle) to link that side to, or null.</summary>
    private static Nvnm Square(float x0, float z, uint worldFid, (uint Nav, short Tri)? east, (uint Nav, short Tri)? west)
    {
        var links = new List<EdgeLink>();
        short n1 = -1, n2 = -1;
        ushort f0 = 0, f1 = 0;
        if (east is { } e) { links.Add(new EdgeLink(0, e.Nav, e.Tri)); n1 = (short)(links.Count - 1); f0 = 1 << 1; }
        if (west is { } w) { links.Add(new EdgeLink(0, w.Nav, w.Tri)); n2 = (short)(links.Count - 1); f1 = 1 << 2; }
        return new Nvnm
        {
            Version = 12, World = worldFid, CellRef = new byte[4],
            V = [new(x0, 0, z), new(x0 + 100, 0, z), new(x0 + 100, 100, z), new(x0, 100, z)],
            T = [new Tri(0, 1, 2, -1, n1, 1, f0, 0), new Tri(0, 2, 3, 0, -1, n2, f1, 0)],
            Links = links.ToArray(), Div = 0, Min = new(x0, 0, z), Max = new(x0 + 100, 100, z),
        };
    }

    private static byte[] Navm(uint fid, Nvnm n, uint flags = 0) => Rec("NAVM", flags, fid, flags == 0x20 ? [] : Sub("NVNM", n.Encode()));

    private static byte[] NvmiEntry(uint nav, Vec3 at, uint[] merged, uint world = World)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(nav); w.Write(0u); w.Write(at.X); w.Write(at.Y); w.Write(at.Z); w.Write(0u);
        w.Write(merged.Length); foreach (var m in merged) w.Write(m);
        w.Write(0); w.Write(0);         // preferred, doors
        w.Write((byte)0);               // no island
        w.Write(0u); w.Write(world); w.Write(0u);
        w.Flush();
        return ms.ToArray();
    }

    private static byte[] Navi(IEnumerable<byte[]> nvmi, Nvpp? nvpp)
    {
        var body = Sub("NVER", BitConverter.GetBytes(12u));
        foreach (var e in nvmi) body = [.. body, .. Sub("NVMI", e)];
        if (nvpp != null) body = [.. body, .. Sub("NVPP", nvpp.Encode())];
        return Grup(Label("NAVI"), 0, Rec("NAVI", 0, NaviFid, body));
    }

    // ---------------------------------------------------------------- the base game: A <-> B, B -> C (one-way unless twoWay)

    private static byte[] Base(bool twoWayBC = true, bool nvmiForC = true)
    {
        var a = Square(0, 0, World, (B, 1), null);
        var b = Square(100, 0, World, (C, 1), (A, 0));
        var c = Square(200, 0, World, null, twoWayBC ? (B, 0) : null);
        var nvmi = new List<byte[]>
        {
            NvmiEntry(A, new(50, 50, 0), [B]),
            NvmiEntry(B, new(150, 50, 0), [A, C]),
        };
        if (nvmiForC) nvmi.Add(NvmiEntry(C, new(250, 50, 0), [B]));
        var nvpp = new Nvpp { Paths = [[A], [A, B, C], [C, B, A], [C]], Index = [(A, 0), (C, 1)] };
        return Plugin([], Worlds(World, Cell, Navm(A, a), Navm(B, b), Navm(C, c)), Navi(nvmi, nvpp));
    }

    /// <summary>An override of B (FormIDs through master index 0 = Skyrim.esm): at height z, or deleted.</summary>
    private static byte[] OverrideB(float z, bool delete = false) =>
        Plugin(["Skyrim.esm"], Worlds(World, Cell, Navm(B, Square(100, z, World, (C, 1), (A, 0)), delete ? 0x20u : 0)));

    private static NavChecker Check(params (string Name, byte[] Bytes)[] plugins)
    {
        var c = new NavChecker(NavIndex.Merge(plugins.Select(p => PluginNav.Read(p.Bytes, p.Name))));
        c.Run();
        return c;
    }

    // ---------------------------------------------------------------- tests

    [Test]
    public static void Nvnm_parse_then_encode_is_byte_exact()
    {
        var raw = Square(0, 12.5f, World, (B, 1), (C, 0)).Encode();
        Assert.True(Nvnm.Parse(raw).Encode().AsSpan().SequenceEqual(raw), "NVNM round trip");
        var nvpp = new Nvpp { Paths = [[A, B], [B]], Index = [(A, 0), (B, 1)] }.Encode();
        Assert.True(Nvpp.Parse(nvpp).Encode().AsSpan().SequenceEqual(nvpp), "NVPP round trip");
    }

    [Test]
    public static void The_plugin_reader_finds_cells_navmeshes_and_navi()
    {
        var p = PluginNav.Read(Base(), "Skyrim.esm");
        Assert.Equal(0, p.Errors.Count, "no read errors: " + string.Join("; ", p.Errors));
        Assert.Equal(3, p.Navms.Count, "three navmeshes");
        Assert.True(p.Navms.All(n => n.Summary is { Tris: 2 }), "each summarised");
        Assert.True(p.Cells.Any(c => c.HasGrid && c.Edid == "TestCell"), "the exterior cell");
        Assert.Equal(3, p.Nvmi.Count, "NVMI entries");
        Assert.NotNull(p.Nvpp, "NVPP");
    }

    [Test]
    public static void A_clean_list_has_no_portal_nvmi_or_path_findings()
    {
        var c = Check(("Skyrim.esm", Base()));
        Assert.Equal(3, c.Meshes.Length, "three live meshes");
        var bad = c.F.Where(f => f.Check is "A" or "B" or "C" or "E" or "P").Select(f => f.Code + " " + f.What).ToList();
        Assert.Equal(0, bad.Count, "no findings: " + string.Join("; ", bad));
        Assert.Equal(0, Convert.ToInt32(c.Stats["nvpp_broken"]), "preferred paths intact");
    }

    [Test]
    public static void A_one_way_portal_and_a_missing_nvmi_are_found()
    {
        var c = Check(("Skyrim.esm", Base(twoWayBC: false, nvmiForC: false)));
        var oneWay = c.F.Where(f => f.Code == "C.one_way").ToList();
        Assert.Equal(1, oneWay.Count, "one one-way portal");
        Assert.Equal("000801:Skyrim.esm", oneWay[0].S("navm"), "from B");
        Assert.Equal("000802:Skyrim.esm", oneWay[0].S("target"), "into C");
        var none = c.F.Single(f => f.Code == "E.no_nvmi");
        Assert.Equal("crash", none.Sev, "no NVMI at all is crash-class");
        Assert.Equal("000802:Skyrim.esm", none.S("navm"), "C has no NVMI");
    }

    [Test]
    public static void A_deleted_mesh_still_referenced_is_found()
    {
        var c = Check(("Skyrim.esm", Base()), ("Del.esp", OverrideB(0, delete: true)));
        Assert.True(c.Deleted.Contains(new FKey("skyrim.esm", B)), "B deleted");
        Assert.Equal(2, c.F.Count(f => f.Code == "B.portal_into_deleted"), "A and C still link into it");
        Assert.True(c.F.Any(f => f.Code == "B.deleted_has_nvmi"), "its NVMI entry still wins");
        Assert.True(c.F.Any(f => f.Code == "B.nvmi_lists_deleted"), "neighbours still list it");
        Assert.True(c.F.Any(f => f.Code == "P.path_broken"), "the preferred path through it is broken");
    }

    [Test]
    public static void Retired_then_brought_back_keeps_who_did_what()
    {
        var sunk = Check(("Skyrim.esm", Base()), ("Overhaul.esp", OverrideB(-30000)));
        var key = new FKey("skyrim.esm", B);
        Assert.True(sunk.Retired.ContainsKey(key), "sunk below -20000 = retired");
        Assert.Equal("Overhaul.esp", sunk.P(sunk.Retired[key].By), "retired by the overhaul");
        Assert.True(sunk.F.Any(f => f.Code == "C.into_retired"), "portals into a retired mesh");
        var stale = sunk.F.Single(f => f.Code == "P.stale");
        Assert.Contains("2 of 4", stale.What, "two of the four precomputed paths run through B");

        var back = Check(("Skyrim.esm", Base()), ("Overhaul.esp", OverrideB(-30000)), ("Later.esp", OverrideB(0)));
        Assert.False(back.Retired.ContainsKey(key), "live again");
        var p = back.BroughtBack[key];
        Assert.Equal("Overhaul.esp", back.P(p.RetiredBy), "who retired it");
        Assert.Equal("Later.esp", back.P(p.BackBy!.Value), "who brought it back");
    }

    [Test]
    public static void Base_game_findings_are_marked_inherited()
    {
        var vanilla = Check(("Skyrim.esm", Base(twoWayBC: false)));
        var list = Check(("Skyrim.esm", Base(twoWayBC: false)), ("Del.esp", OverrideB(0, delete: true)));
        list.MarkInherited(vanilla.F);
        var oneWayFromVanilla = Check(("Skyrim.esm", Base(twoWayBC: false)));
        oneWayFromVanilla.MarkInherited(vanilla.F);
        Assert.True(oneWayFromVanilla.F.Where(f => f.Code == "C.one_way").All(f => f.Inherited), "the base game's own one-way portal is inherited");
        Assert.True(list.F.Where(f => f.Code == "B.portal_into_deleted").All(f => !f.Inherited), "the delete is new");
    }

    [Test]
    public static void The_nvpp_plan_prefers_two_way_hops_and_flags_one_way()
    {
        var c = Check(("Skyrim.esm", Base(twoWayBC: false)));
        var plan = Assert.NotNull(NavPlan.Nvpp(c), "a plan");
        var ac = plan.Rows.Single(r => r.From == "000800:Skyrim.esm" && r.To == "000802:Skyrim.esm");
        Assert.Equal("strict", ac.Mode, "A -> C on NVMI-consistent edges");
        Assert.Equal(3, ac.Len, "A B C");
        Assert.Equal(1, ac.OneWayHops.Count, "B -> C flagged");
        Assert.Contains("000801", ac.OneWayHops[0], "the hop from B");
        var ca = plan.Rows.Single(r => r.From == "000802:Skyrim.esm" && r.To == "000800:Skyrim.esm");
        Assert.Equal("UNREACHABLE", ca.Mode, "no way back against a one-way portal");

        var two = Assert.NotNull(NavPlan.Nvpp(Check(("Skyrim.esm", Base()))), "a plan");
        Assert.True(two.Rows.All(r => r.OneWayHops.Count == 0 && r.Mode == "strict"), "two-way everywhere: nothing flagged");
        Assert.Equal(0, two.Verify.Count, "in-memory verify");
    }

    [Test]
    public static void The_nvpp_plan_replaces_a_dead_hub()
    {
        // A, the first hub, sunk: the plan takes the nearest live mesh in the same world
        var sinkA = Plugin(["Skyrim.esm"], Worlds(World, Cell, Navm(A, Square(0, -30000, World, (B, 1), null))));
        var c = Check(("Skyrim.esm", Base()), ("Overhaul.esp", sinkA));
        Assert.True(c.F.Any(f => f.Code == "P.hub_dead"), "the dead hub is a finding");
        var plan = Assert.NotNull(NavPlan.Nvpp(c), "a plan");
        Assert.Equal(1, plan.Replaced.Count, "one hub replaced");
        Assert.Equal("000801:Skyrim.esm", plan.Replaced[0].New, "B is nearest to A's old centre");
    }

    [Test]
    public static void The_diff_names_a_changed_mesh_and_its_moved_portal_targets()
    {
        var before = NavStore.Take(Check(("Skyrim.esm", Base())));
        var after = NavStore.Take(Check(("Skyrim.esm", Base()), ("Raise.esp", OverrideB(200))));
        var d = NavStore.Diff(before, after);
        Assert.Equal(1, d.Changed, "B changed");
        Assert.True(d.MovedLinks >= 2, "A's and C's portals into B now point at triangles that moved");
        Assert.Contains("Raise.esp", string.Join("\n", d.Lines), "the new winner is named");
        Assert.Equal(0, NavStore.Diff(before, NavStore.Take(Check(("Skyrim.esm", Base())))).Changed, "no change, no lines");
    }

    [Test]
    public static void Store_round_trips_the_snapshot()
    {
        var dir = Directory.CreateTempSubdirectory("concord-nav-").FullName;
        try
        {
            var c = Check(("Skyrim.esm", Base(twoWayBC: false)));
            NavStore.WriteFindings(dir, c);
            NavStore.Save(dir, NavStore.Take(c));
            var s = Assert.NotNull(NavStore.Load(dir), "loaded");
            Assert.Equal(3, s.Meshes.Count, "three meshes");
            Assert.True(File.ReadAllText(Path.Combine(dir, "findings.tsv")).Contains("C.one_way") ||
                        File.ReadAllText(Path.Combine(dir, "findings.jsonl")).Contains("C.one_way"), "findings written");
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---------------------------------------------------------------- the bake pre-flight, the report, the baseline guard (concordnav1221)

    private const uint DoorBase = 0x900, DoorRef = 0x901;

    /// <summary>A 100 u square in exterior grid (gx, gy), its west side on the cell's west border (x = gx * 4096). east: a
    /// link of the given type from its east side (edge 1 of T0). brokenAdjacency: T0 says T1 is its edge-0 neighbour but T1
    /// does not point back (a one-sided adjacency, the generator's "invalid triangle adjacency").</summary>
    private static Nvnm GridSquare(int gx, int gy, (uint Nav, short Tri, uint Type)? east = null, bool brokenAdjacency = false)
    {
        float x0 = gx * 4096f, y0 = gy * 4096f + 1000;
        var links = new List<EdgeLink>();
        short n1 = -1;
        ushort f0 = 0;
        if (east is { } e) { links.Add(new EdgeLink(e.Type, e.Nav, e.Tri)); n1 = 0; f0 = 1 << 1; }
        var cellRef = new byte[4];
        BitConverter.GetBytes((short)gy).CopyTo(cellRef, 0);
        BitConverter.GetBytes((short)gx).CopyTo(cellRef, 2);
        // T0 = (v0 v1 v2): edge 2 (v2 -> v0) is shared with T1 = (v0 v2 v3) edge 0 (v0 -> v2)
        return new Nvnm
        {
            Version = 12, World = World, CellRef = cellRef,
            V = [new(x0, y0, 0), new(x0 + 100, y0, 0), new(x0 + 100, y0 + 100, 0), new(x0, y0 + 100, 0)],
            T = [new Tri(0, 1, 2, brokenAdjacency ? (short)1 : (short)-1, n1, 1, f0, 0), new Tri(0, 2, 3, 0, -1, -1, 0, 0)],
            Links = links.ToArray(), Min = new(x0, y0, 0), Max = new(x0 + 100, y0 + 100, 0),
        };
    }

    private static byte[] DoorGroup() =>
        Grup(Label("DOOR"), 0, Rec("DOOR", 0, DoorBase, Sub("EDID", [.. "TestDoor"u8, 0])));

    private static byte[] DoorRefr(Vec3 at, uint nav, ushort tri, uint flags = 0) =>
        Rec("REFR", flags, DoorRef, [.. Sub("NAME", BitConverter.GetBytes(DoorBase)),
            .. Sub("DATA", [.. BitConverter.GetBytes(at.X), .. BitConverter.GetBytes(at.Y), .. BitConverter.GetBytes(at.Z), .. new byte[12]]),
            .. Sub("XNDP", [.. BitConverter.GetBytes(nav), .. BitConverter.GetBytes(tri), 0, 0])]);

    private static NavPreflight.Result Preflight(string cells, params byte[][] records)
    {
        var plugin = Plugin([], Worlds(World, Cell, records), DoorGroup());
        var c = Check(("Skyrim.esm", plugin));
        var w = NavPreflight.FindWorld(c, "TestWorld");
        Assert.True(w != null, "the world by its EditorID");
        var world = w!.Value;
        return new NavPreflight(c, world).Run(NavPreflight.ParseCells(cells));
    }

    private static NavPreflight.CellRow Row(NavPreflight.Result r, int x, int y) => r.Rows.Single(w => w.Grid == (x, y));

    [Test]
    public static void Preflight_cells_parse_lists_and_ranges()
    {
        var s = NavPreflight.ParseCells("2..3,-12..-11; 7,1 -1,-1");
        Assert.Equal(6, s.Count, "a 2 x 2 range and two cells");
        Assert.True(s.Contains((3, -11)) && s.Contains((7, 1)) && s.Contains((-1, -1)), "every cell named");
        Assert.Equal(4, NavPreflight.ParseCells("3..2,0..1").Count, "a range given backwards");
    }

    [Test]
    public static void Preflight_leaves_out_both_ends_of_an_enable_disable_portal()
    {
        // A (0,0) | B (1,0) -type 3-> C (2,0): B and C hold an enable/disable portal, A bakes
        var r = Preflight("0..2,0",
            Navm(A, GridSquare(0, 0)), Navm(B, GridSquare(1, 0, east: (C, 0, 3))), Navm(C, GridSquare(2, 0)));
        Assert.True(Row(r, 0, 0).Bake, "A bakes");
        Assert.False(Row(r, 1, 0).Bake, "B left out");
        Assert.Equal("traversal", Row(r, 1, 0).Why[0].Code, "B: traversal");
        Assert.Equal("traversal", Row(r, 2, 0).Why[0].Code, "C: traversal (the other end)");
        Assert.Equal(1, r.Bakes, "one of three bakes");
    }

    [Test]
    public static void Preflight_leaves_out_a_cell_whose_authored_neighbour_has_a_broken_adjacency()
    {
        // only (0,0) bakes; (1,0)'s mesh B stays authored, sits on the shared border x = 4096, and T0 -> T1 is one-sided
        var bad = Preflight("0,0", Navm(A, GridSquare(0, 0)), Navm(B, GridSquare(1, 0, brokenAdjacency: true)));
        Assert.False(Row(bad, 0, 0).Bake, "left out");
        Assert.Equal("neighbour_bad_mesh", Row(bad, 0, 0).Why[0].Code, "the neighbour's fault");
        Assert.Contains("not reciprocal", Row(bad, 0, 0).Why[0].Evidence, "the triangle named");
        var good = Preflight("0,0", Navm(A, GridSquare(0, 0)), Navm(B, GridSquare(1, 0)));
        Assert.True(Row(good, 0, 0).Bake, "a clean neighbour: bakes");
        var both = Preflight("0..1,0", Navm(A, GridSquare(0, 0)), Navm(B, GridSquare(1, 0, brokenAdjacency: true)));
        Assert.True(Row(both, 0, 0).Bake && Row(both, 1, 0).Bake, "baked together, the broken neighbour is replaced");
    }

    [Test]
    public static void Preflight_door_checks_follow_the_door_and_settle()
    {
        // a door in (1,0) tied (XNDP) to A in (0,0): baking (0,0) alone leaves the door without its cell
        var door = DoorRefr(new Vec3(4096 + 500, 1050, 0), A, 0);
        var alone = Preflight("0,0", Navm(A, GridSquare(0, 0)), Navm(B, GridSquare(1, 0)), door);
        Assert.Equal("door_cell_not_baked", Row(alone, 0, 0).Why[0].Code, "the door's own cell is not baked");
        var together = Preflight("0..1,0", Navm(A, GridSquare(0, 0)), Navm(B, GridSquare(1, 0)), door);
        Assert.True(Row(together, 0, 0).Bake, "with the door's cell: bakes");
        var off = Preflight("0..1,0", Navm(A, GridSquare(0, 0)), Navm(B, GridSquare(1, 0)), DoorRefr(new Vec3(4096 + 500, 1050, 0), A, 0, flags: 0x800));
        Assert.Equal("door_disabled", Row(off, 0, 0).Why[0].Code, "an initially disabled door: no ground at it");
        Assert.True(off.Notes.Any(n => n.Contains("candidate cache")), "what it cannot see is said");
    }

    [Test]
    public static void Preflight_reads_earlier_bake_reports()
    {
        var dir = Directory.CreateTempSubdirectory("concord-navpf-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "r1"));
            File.WriteAllText(Path.Combine(dir, "r1", "batch-report.json"),
                "{\"cells\": [{\"form_id\": \"00000D74\", \"status\": \"skipped_generation_failed\", \"error\": \"collision height range exceeds the vertical span limit: 40000.0 Skyrim units at voxel height 2\"}]}");
            var rep = NavPreflight.ReadReports(dir);
            Assert.True(rep.ContainsKey(0xD74), "the cell's result read");
            var plugin = Plugin([], WorldsAt(World, Cell, 0, 0, Navm(A, GridSquare(0, 0))));
            var c = Check(("Skyrim.esm", plugin));
            var r = new NavPreflight(c, NavPreflight.FindWorld(c, "TestWorld")!.Value).Run([(0, 0)], reports: rep, voxelHeight: 4);
            Assert.Equal("vertical_span", Row(r, 0, 0).Why[0].Code, "40000 > 32764 at voxel 4");
            var r8 = new NavPreflight(c, NavPreflight.FindWorld(c, "TestWorld")!.Value).Run([(0, 0)], reports: rep, voxelHeight: 8);
            Assert.True(Row(r8, 0, 0).Bake, "fits at voxel 8 (65528)");
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Like Worlds, but the cell carries its grid (XCLC) so the pre-flight can name its FormID.</summary>
    private static byte[] WorldsAt(uint worldFid, uint cellFid, int gx, int gy, params byte[][] navms)
    {
        var cell = Rec("CELL", 0, cellFid, [.. Sub("EDID", [.. "GridCell"u8, 0]), .. Sub("DATA", [2]),
            .. Sub("XCLC", [.. BitConverter.GetBytes(gx), .. BitConverter.GetBytes(gy), .. new byte[4]])]);
        var temp = Grup(Label(cellFid), 9, navms.SelectMany(x => x).ToArray());
        var sub = Grup(Label(0u), 5, [.. cell, .. Grup(Label(cellFid), 6, temp)]);
        var world = Rec("WRLD", 0, worldFid, Sub("EDID", [.. "TestWorld"u8, 0]));
        return Grup(Label("WRLD"), 0, [.. world, .. Grup(Label(worldFid), 1, Grup(Label(0u), 4, sub))]);
    }

    [Test]
    public static void The_report_scores_the_base_game_100_and_names_whose_navmesh_wins()
    {
        var vanilla = Check(("Skyrim.esm", Base()));
        vanilla.MarkInherited(vanilla.F);
        Assert.Equal(100, NavReport.Score(vanilla).Score, "nothing new: 100");
        var list = Check(("Skyrim.esm", Base()), ("Del.esp", OverrideB(0, delete: true)));
        list.MarkInherited(vanilla.F);
        var r = NavReport.Build(list);
        Assert.True(r.score < 100 && r.score >= 0, $"a deleted mesh still linked costs points ({r.score})");
        Assert.True(r.parts[0].Count > 0, "crash-class part counted");
        Assert.True(r.spots.Count > 0, "a worst place");
        Assert.True(r.spots[0].Problems.All(p => p.Words != p.Code), "problems in words, not codes");
        Assert.Contains("crash", string.Join(" ", r.spots[0].Problems.Select(p => p.Words)), "the crash risk said in words");
        Assert.True(NavReport.Lines(r).Any(l => l.StartsWith("Navmesh score:")), "plain lines");
        Assert.Equal("join into a deleted navmesh, which can crash the game", NavReport.Words("B.portal_into_deleted", 1), "singular");
    }

    [Test]
    public static void The_report_scores_more_problems_lower_but_never_below_zero()
    {
        var vanilla = Check(("Skyrim.esm", Base()));
        var one = NavReport.Score(Check(("Skyrim.esm", Base(twoWayBC: false)))).Score;
        var two = NavReport.Score(Check(("Skyrim.esm", Base(twoWayBC: false, nvmiForC: false)))).Score;
        Assert.True(one <= 100 && two < one, $"more problems, lower score ({one} then {two})");
        Assert.Equal("healthy", NavReport.Verdict(95), "words for the score");
        Assert.Equal("many problems", NavReport.Verdict(0), "the floor");
    }

    [Test]
    public static void The_base_game_pass_cannot_take_the_check_down()
    {
        // concordnav1221: a list with no readable base game (only a mod's plugin) used to run the vanilla pass on nothing;
        // now it is skipped with a reason and the check keeps its findings
        var c = Check(("Mod.esp", Base()));
        var note = Concord.Cli.Program.NavmeshBaseline(c);
        Assert.NotNull(note, "skipped, with a reason");
        Assert.Contains("base-game", note!, "the reason names the base game");
        Assert.True(c.F.All(f => !f.Inherited), "nothing netted out");
        var withBase = Check(("Skyrim.esm", Base(twoWayBC: false)), ("Mod.esp", OverrideB(0)));
        Assert.Null(Concord.Cli.Program.NavmeshBaseline(withBase), "a normal list: done");
        Assert.True(withBase.F.Any(f => f.Inherited), "the base game's own one-way portal netted out");
    }

    [Test]
    public static void Navmesh_is_a_cli_command_with_help_and_no_workspace_lock()
    {
        // concord-navmesh-port: CLI only for now (the concord_scan "navmesh" action and the Desktop page come later,
        // inside the 33,000-character tools/list budget)
        Assert.True(Concord.Cli.Program.Commands.ContainsKey("navmesh"), "navmesh in the command table");
        Assert.False(Concord.Cli.Program.Writes(["navmesh", "preflight", "1,2"]), "navmesh writes only state\\navmesh\\");
        var before = Console.Out;
        var o = new StringWriter();
        Console.SetOut(o);
        int code;
        try { code = Concord.Cli.Program.Dispatch(["help", "navmesh"]); }
        finally { Console.SetOut(before); }
        Assert.Equal(0, code, "help navmesh");
        Assert.Contains("navmesh preflight CELLS", o.ToString(), "help navmesh shows the pre-flight");
        Assert.Contains("show [--json]", o.ToString(), "and show");
    }

    [Test]
    public static void Navmesh_doctor_and_nvpp_patch_share_one_command_tree()
    {
        // concord-next merge: the doctor (concord-navmesh-port) and the NAVI / NVPP patch (concord-nvpp-patch) are one
        // "navmesh" command; nvpp needs no workspace, an unknown action is refused before any workspace is opened
        var before = Console.Out;
        var o = new StringWriter();
        Console.SetOut(o);
        var beforeErr = Console.Error;
        Console.SetError(o);
        int help, bad, nvppBad;
        try
        {
            help = Concord.Cli.Program.Dispatch(["help", "navmesh"]);
            bad = Concord.Cli.Program.Dispatch(["navmesh", "bake"]);
            nvppBad = Concord.Cli.Program.Dispatch(["navmesh", "nvpp", "fix"]);
        }
        finally { Console.SetOut(before); Console.SetError(beforeErr); }
        var text = o.ToString();
        Assert.Equal(0, help, "help navmesh");
        foreach (var line in new[] { "navmesh check", "navmesh preflight CELLS", "plan nvpp", "navmesh nvpp check", "navmesh nvpp patch", "navmesh nvpp verify" })
            Assert.Contains(line, text, $"help navmesh lists '{line}'");
        Assert.Equal(1, bad, "an unknown navmesh action");
        Assert.Equal(1, nvppBad, "an unknown nvpp verb");
        Assert.Contains("check|patch|verify", text, "the nvpp verbs named");
        Assert.False(Concord.Cli.Program.Writes(["navmesh", "check"]), "the doctor never takes the workspace lock");
        Assert.False(Concord.Cli.Program.Writes(["navmesh", "nvpp", "patch"]), "nor does the patch");
    }

    // ---------------------------------------------------------------- Z: the z band (PORTS.md P6) in the doctor and the health plan

    /// <summary>An override of B whose vertex v2 sits at z (the rest at 0), or the whole square at z when whole.</summary>
    private static byte[] OverrideBVertex(float z, bool whole = false)
    {
        var n = Square(100, whole ? z : 0, World, (C, 1), (A, 0));
        if (!whole) n.V[2] = new Vec3(200, 100, z);
        return Plugin(["Skyrim.esm"], Worlds(World, Cell, Navm(B, n)));
    }

    [Test]
    public static void Z_band_in_band_navmeshes_have_no_z_findings()
    {
        Assert.Equal(0, Check(("Skyrim.esm", Base())).F.Count(f => f.Check == "Z"), "the base game: every vertex at 0");
        var edge = Check(("Skyrim.esm", Base()), ("Overhaul.esp", OverrideB(-30000)));
        Assert.Equal(0, edge.F.Count(f => f.Code == "Z.out_of_band"), "exactly -30,000 is inside the band (xfix z-range's rule)");
        Assert.Equal(0, NavReport.Build(edge).z_band!.Count, "no z rows in the report");
    }

    [Test]
    public static void Z_band_a_live_navmesh_with_a_vertex_below_is_reported_with_formid_plugin_and_range()
    {
        var c = Check(("Skyrim.esm", Base()), ("Bad.esp", OverrideBVertex(-40000)));
        Assert.False(c.Retired.ContainsKey(new FKey("skyrim.esm", B)), "one stray vertex: B is still live, not sunk on purpose");
        var z = c.F.Single(f => f.Code == "Z.out_of_band");
        Assert.Equal("Z", z.Check, "check Z");
        Assert.Equal("bad", z.Sev, "a live navmesh out of band is bad");
        Assert.Equal("000801:Skyrim.esm", z.S("navm"), "the navmesh's FormKey");
        Assert.Equal("Bad.esp", z.S("winner"), "the plugin that wins it");
        Assert.Equal(-40000.0, Convert.ToDouble(z.D["zmin"]), "lowest z");
        Assert.Equal(0.0, Convert.ToDouble(z.D["zmax"]), "highest z");
        Assert.Equal(1, Convert.ToInt32(z.D["out_of_band"]), "one vertex out");
        Assert.Equal(4, Convert.ToInt32(z.D["vertices"]), "of four");
        Assert.Contains("1 of 4 vertices outside the z band", z.What, "said in words");
        Assert.True(z.Id.StartsWith("Z-", StringComparison.Ordinal), "an id of its own: " + z.Id);

        var r = NavReport.Build(c);
        var row = r.z_band!.Single();
        Assert.Equal("000801:Skyrim.esm", row.Navmesh, "report row: FormKey");
        Assert.Equal("Bad.esp", row.Plugin, "report row: plugin");
        Assert.Equal(1, row.OutOfBand, "report row: vertices out");
        Assert.True(NavReport.Lines(r).Any(l => l.StartsWith("Navmeshes outside the z band", StringComparison.Ordinal)), "navmesh show has the z rows");
        Assert.True(NavReport.Lines(r).Any(l => l.Contains("000801:Skyrim.esm (Bad.esp): z -40000 to 0, 1 of 4 vertices outside")), "and names the navmesh");
        Assert.Contains("z band", NavReport.Words("Z.out_of_band", 1), "the code in words");
    }

    [Test]
    public static void Z_band_findings_score_in_their_own_bucket_not_as_broken_links()
    {
        var clean = NavReport.Score(Check(("Skyrim.esm", Base()), ("Overhaul.esp", OverrideB(-30000))));
        var zp = clean.Parts.Single(p => p.Name == NavReport.ZPart);
        Assert.Equal(0, zp.Count, "in band: the z bucket is empty");
        Assert.Equal(100.0, clean.Parts.Sum(p => p.Max), "the five buckets add up to 100");

        var (score, parts) = NavReport.Score(Check(("Skyrim.esm", Base()), ("Bad.esp", OverrideBVertex(-40000))));
        var z = parts.Single(p => p.Name == NavReport.ZPart);
        Assert.Equal(1, z.Count, "the live navmesh out of band counts in the z bucket");
        Assert.True(z.Lost > 0 && z.Max == 10, $"and costs points there: -{z.Lost} of {z.Max}");
        Assert.Equal(0, parts.Single(p => p.Name == "broken links").Count, "not lumped under broken links");
        Assert.Equal((int)Math.Round(100 - parts.Sum(p => p.Lost)), score, "the score is 100 minus every bucket");
        Assert.Contains("z band", NavReport.ZPart, "the bucket's label names the z band");

        var r = NavReport.Build(Check(("Skyrim.esm", Base()), ("Bad.esp", OverrideBVertex(-40000))));
        Assert.True(NavReport.Lines(r).Any(l => l.Contains("for 1 " + NavReport.ZPart)), "navmesh show names the bucket");

        // a navmesh a mod sank on purpose is minor: no bucket counts it
        var sunk = NavReport.Score(Check(("Skyrim.esm", Base()), ("Overhaul.esp", OverrideB(-35000)))).Parts;
        Assert.Equal(0, sunk.Single(p => p.Name == NavReport.ZPart).Count, "retired: not scored");
    }

    [Test]
    public static void Z_band_sunk_and_raised_navmeshes_are_told_apart()
    {
        var sunk = Check(("Skyrim.esm", Base()), ("Overhaul.esp", OverrideB(-35000)));
        var s = sunk.F.Single(f => f.Code == "Z.out_of_band");
        Assert.Equal("minor", s.Sev, "a retired (sunk on purpose) navmesh is minor");
        Assert.True(s.D["retired"] is true, "flagged retired");
        Assert.Equal(4, Convert.ToInt32(s.D["below"]), "all four below");
        Assert.Contains("retired by Overhaul.esp", s.What, "who sank it");

        var up = Check(("Skyrim.esm", Base()), ("Up.esp", OverrideBVertex(31000)));
        var u = up.F.Single(f => f.Code == "Z.out_of_band");
        Assert.Equal("bad", u.Sev, "live and above");
        Assert.Equal(1, Convert.ToInt32(u.D["above"]), "one above");
        Assert.Equal(31000.0, Convert.ToDouble(u.D["zmax"]), "highest z");

        // inherited from the base game: netted out like every other check
        var vanilla = Check(("Skyrim.esm", Base()), ("Up.esp", OverrideBVertex(31000)));
        up.MarkInherited(vanilla.F);
        Assert.True(u.Inherited, "the same navmesh out of band in the baseline is inherited");
        Assert.Equal(0, NavReport.Build(up).z_band!.Count, "and left out of the report's z rows");
    }

    [Test]
    public static void Z_band_and_nvpp_findings_reach_the_health_plan_from_the_scan_state()
    {
        var dir = Directory.CreateTempSubdirectory("concord-navz-").FullName;
        try
        {
            Assert.Null(Concord.Core.Verify.HealthFixes.ReadNavmesh(dir, DateTime.Now, TimeSpan.FromDays(7)).Src, "no scan yet: no source, no gap");
            // B: one vertex at -40000 (Z) and deleted C behind the preferred path (P)
            var delC = Plugin(["Skyrim.esm"], Worlds(World, Cell, Navm(C, Square(200, 0, World, null, (B, 0)), 0x20)));
            var c = Check(("Skyrim.esm", Base()), ("Bad.esp", OverrideBVertex(-40000)), ("Del.esp", delC));
            NavStore.WriteFindings(dir, c);
            var (note, src) = Concord.Core.Verify.HealthFixes.ReadNavmesh(dir, DateTime.Now, TimeSpan.FromDays(7));
            Assert.Equal("fresh", Assert.NotNull(src, "a source").State, "just written");
            var n = Assert.NotNull(note, "the note");
            Assert.Equal(1, n.ZBand.Count, "one navmesh out of band");
            Assert.Contains("000801:Skyrim.esm (Bad.esp) z -40000 to 0", n.ZBand[0], "FormKey, plugin, range");
            Assert.Equal(1, n.LiveZ, "live");
            Assert.True(n.Nvpp.Count > 0, "NVPP findings counted: " + string.Join(", ", n.Nvpp.Select(x => $"{x.Key}={x.Value}")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
