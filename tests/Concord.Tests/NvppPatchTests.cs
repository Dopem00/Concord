using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Concord.Core.Navmesh.NaviPatch;

namespace Concord.Tests;

/// <summary>The NAVI / NVPP patch (ROADMAP 2.10) on synthetic Skyrim SE plugins written byte by byte: Skyrim.esm with six
/// navmeshes, their NVMI and a three-hub NVPP; ModA.esp deleting hub C, adding a navmesh with no NVMI, moving F to
/// another cell, carrying a stale and a duplicate NVMI and NVER 11; ModB.esp overriding D (compressed) and nothing else.</summary>
public static class NvppPatchTests
{
    private const uint W = 0xD74, Crc = 0xA5E9A03C, A = 0x100, B = 0x101, C = 0x102, D = 0x103, E = 0x104, F = 0x105, New = 0x01000800, Ghost = 0x01000801;

    // ---- plugin bytes -------------------------------------------------------------------------------------------------
    private static byte[] Sub(string sig, byte[] d)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        NaviFraming.Write(w, NaviSig.Of(sig), d);
        w.Flush();
        return ms.ToArray();
    }

    private static byte[] Rec(string sig, uint fid, uint flags, params byte[][] subs)
    {
        var body = subs.SelectMany(s => s).ToArray();
        if ((flags & NaviSig.FCompressed) != 0)
        {
            using var zs = new MemoryStream();
            using (var z = new ZLibStream(zs, CompressionLevel.Optimal, true)) z.Write(body);
            body = [.. BitConverter.GetBytes(body.Length), .. zs.ToArray()];
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(NaviSig.Of(sig)); w.Write(body.Length); w.Write(flags); w.Write(fid); w.Write(0u); w.Write((ushort)44); w.Write((ushort)0);
        w.Write(body);
        w.Flush();
        return ms.ToArray();
    }

    private static byte[] Grup(string label, int type, params byte[][] parts)
    {
        var inner = parts.SelectMany(p => p).ToArray();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(NaviSig.Grup); w.Write(24 + inner.Length); w.Write(NaviSig.Of(label)); w.Write(type); w.Write(0u); w.Write(0u);
        w.Write(inner);
        w.Flush();
        return ms.ToArray();
    }

    private static byte[] Plugin(string[] masters, params byte[][] groups)
    {
        var hedr = new byte[12];
        BinaryPrimitives.WriteSingleLittleEndian(hedr, 1.71f);
        var head = new List<byte>(Sub("HEDR", hedr));
        head.AddRange(Sub("CNAM", NaviFraming.ZString("test")));
        foreach (var m in masters) { head.AddRange(Sub("MAST", NaviFraming.ZString(m))); head.AddRange(Sub("DATA", new byte[8])); }
        return [.. Rec("TES4", 0, 0, [.. head]), .. groups.SelectMany(g => g)];
    }

    private static byte[] Grid(short x, short y) => [.. BitConverter.GetBytes(y), .. BitConverter.GetBytes(x)];

    private static byte[] Nvnm(uint world, byte[] cellRef, uint[] links, (float, float, float)[]? verts = null, (uint, uint)[]? doors = null)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(12u); w.Write(Crc); w.Write(world); w.Write(cellRef);
        verts ??= [(0, 0, 0), (100, 0, 0), (0, 100, 0)];
        w.Write(verts.Length); foreach (var (x, y, z) in verts) { w.Write(x); w.Write(y); w.Write(z); }
        w.Write(0);                                                                 // triangles
        w.Write(links.Length); foreach (var l in links) { w.Write(0u); w.Write(l); w.Write((short)0); }
        doors ??= [];
        w.Write(doors.Length); foreach (var (c, d) in doors) { w.Write((short)0); w.Write(c); w.Write(d); }
        w.Write(0); w.Write(0u); w.Write(0f); w.Write(0f);                           // cover, divisor, max dx / dy
        for (var i = 0; i < 6; i++) w.Write(0f);                                    // bounds
        w.Flush();
        return ms.ToArray();
    }

    private static byte[] Navm(uint fid, uint world, byte[] cellRef, uint[] links, uint flags = 0, (float, float, float)[]? verts = null) =>
        (flags & NaviSig.FDeleted) != 0 ? Rec("NAVM", fid, flags) : Rec("NAVM", fid, flags, Sub("NVNM", Nvnm(world, cellRef, links, verts)));

    private static NvmiEntry Ext(uint nav, byte[] grid, uint[]? merged = null) => new()
        { Nav = nav, Loc = new NaviVec(1, 2, 3), Merged = merged ?? [], Crc = Crc, World = W, Parent = grid };

    private static byte[] Nvpp(List<uint[]> paths, List<(uint, uint)> index) => new NvppData { Paths = paths, Index = index }.Encode();

    /// <summary>Writes Skyrim.esm, ModA.esp, ModB.esp into a new temp folder; returns it.</summary>
    private static string Scenario()
    {
        var dir = Directory.CreateTempSubdirectory("concord-nvpp-").FullName;
        var island = new List<byte>();
        for (var i = 0; i < 6; i++) island.AddRange(BitConverter.GetBytes(1f));
        island.AddRange(BitConverter.GetBytes(1)); island.AddRange(new byte[6]);
        island.AddRange(BitConverter.GetBytes(1)); island.AddRange(new byte[12]);
        var nvA = Ext(A, Grid(0, 0)); nvA.IslandFlag = 1; nvA.IslandRaw = [.. island]; nvA.Flags = 0x20;
        var nvE = Ext(E, Grid(3, 0)); nvE.Doors = [(Crc, 0x300)];
        var nvF = new NvmiEntry { Nav = F, Crc = Crc, World = 0, Parent = BitConverter.GetBytes(0x200u) };
        var skyrim = Plugin([],
            Grup("WRLD", 0, Grup("WRLD", 1,
                Navm(A, W, Grid(0, 0), [B]), Navm(B, W, Grid(1, 0), [A, C, D]), Navm(C, W, Grid(2, 0), [B, E]),
                Navm(D, W, Grid(1, 1), [B, E]), Navm(E, W, Grid(3, 0), [C, D]))),
            Grup("CELL", 0, Grup("CELL", 6, Navm(F, 0, BitConverter.GetBytes(0x200u), []))),
            Grup("NAVI", 0, Rec("NAVI", NaviSig.NaviObjectId, 0,
                Sub("NVER", BitConverter.GetBytes(12u)),
                Sub("NVMI", nvA.Encode()), Sub("NVMI", Ext(B, Grid(1, 0), [C]).Encode()), Sub("NVMI", Ext(C, Grid(2, 0), [B]).Encode()),
                Sub("NVMI", Ext(D, Grid(1, 1)).Encode()), Sub("NVMI", nvE.Encode()), Sub("NVMI", nvF.Encode()),
                // hubs A (0), E (1), C (2); 3 x 3 paths
                Sub("NVPP", Nvpp([[A], [A, B, C, E], [A, B, C], [E, C, B, A], [E], [E, C], [C, B, A], [C, E], [C]],
                    [(A, 0), (E, 1), (C, 2)])))));
        var modA = Plugin(["Skyrim.esm"],
            Grup("WRLD", 0, Grup("WRLD", 1, Navm(C, 0, [], [], NaviSig.FDeleted), Navm(New, W, Grid(5, 5), [B], 0, [(10, 20, 30), (30, 40, 50)]))),
            Grup("CELL", 0, Navm(F, 0, BitConverter.GetBytes(0x201u), [])),
            Grup("NAVI", 0, Rec("NAVI", NaviSig.NaviObjectId, 0,
                Sub("NVER", BitConverter.GetBytes(11u)),
                Sub("NVMI", Ext(Ghost, Grid(9, 9)).Encode()), Sub("NVMI", Ext(A, Grid(0, 0)).Encode()), Sub("NVMI", Ext(A, Grid(0, 0)).Encode()))));
        var modB = Plugin(["Skyrim.esm"], Grup("WRLD", 0, Navm(D, W, Grid(1, 1), [B, E], NaviSig.FCompressed)));
        File.WriteAllBytes(Path.Combine(dir, "Skyrim.esm"), skyrim);
        File.WriteAllBytes(Path.Combine(dir, "ModA.esp"), modA);
        File.WriteAllBytes(Path.Combine(dir, "ModB.esp"), modB);
        return dir;
    }

    private static List<NaviPlugin> Read(string dir, params string[] names) =>
        (names.Length > 0 ? names : ["Skyrim.esm", "ModA.esp", "ModB.esp"]).Select(n => NaviPlugin.Read(Path.Combine(dir, n))).ToList();

    private static string Plugins(string dir, params string[] names) =>
        string.Join(",", (names.Length > 0 ? names : ["Skyrim.esm", "ModA.esp", "ModB.esp"]).Select(n => Path.Combine(dir, n)));

    private static void Clean(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    private static NaviKey K(uint fid, string owner = "skyrim.esm") => new(owner, fid & 0xFFFFFF);

    // ---- parsing ------------------------------------------------------------------------------------------------------
    [Test]
    public static void Parses_tes4_navi_nver_nvmi_nvpp_and_navm()
    {
        var dir = Scenario();
        try
        {
            var p = Read(dir);
            var sky = p[0];
            Assert.Equal(0, sky.Errors.Count, "Skyrim.esm reads clean: " + string.Join("; ", sky.Errors));
            Assert.True(sky.HasNavi, "a NAVI record");
            Assert.Equal(NaviSig.NaviObjectId, sky.NaviFid, "the NAVI FormID");
            Assert.Equal(12u, sky.Nver, "NVER");
            Assert.Equal(6, sky.Nvmi.Count, "six NVMI entries");
            Assert.True(sky.Nvmi.All(x => x.Entry != null), "every NVMI parses");
            Assert.Equal(1, (int)sky.Nvmi[0].Entry!.IslandFlag, "island data read");
            Assert.Equal(0x300u, sky.Nvmi[4].Entry!.Doors[0].Door, "a linked door");
            Assert.Equal(9, sky.Nvpp!.Paths.Count, "nine NVPP paths");
            Assert.True(sky.Nvpp.IsMatrix, "3 hubs x 3 paths");
            Assert.Equal(6, sky.Navms.Count, "six NAVMs found in WRLD and CELL groups");
            Assert.Equal("Skyrim.esm", p[1].Masters.Single(), "ModA's master");
            Assert.Equal(11u, p[1].Nver, "ModA's NVER");
            Assert.True(p[1].Navms.Single(m => m.Fid == C).Deleted, "ModA deletes C");
            var compressed = p[2].Navms.Single();
            Assert.True(compressed.Head != null && compressed.Head.LinkNavs.Length == 2, "a compressed NAVM inflates and reads");
            // byte-exact round trips
            foreach (var (raw, e, _) in sky.Nvmi) Assert.True(e!.Encode().AsSpan().SequenceEqual(raw), "NVMI parse -> encode is byte-exact");
            Assert.True(sky.Nvpp.Encode().AsSpan().SequenceEqual(sky.NvppRaw), "NVPP parse -> encode is byte-exact");
        }
        finally { Clean(dir); }
    }

    [Test]
    public static void Large_fields_use_xxxx_and_round_trip()
    {
        var big = new byte[70000];
        new Random(5).NextBytes(big);
        var body = NaviFraming.Encode([new NaviSub(NaviSig.Nver, BitConverter.GetBytes(12u)), new NaviSub(NaviSig.Nvpp, big)]);
        Assert.Equal(NaviSig.Xxxx, BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(10)), "XXXX before the large field");
        var back = NaviFraming.Read(body, out var err);
        Assert.Null(err, "no framing error");
        Assert.Equal(2, back.Count, "two fields");
        Assert.True(back[1].Data.AsSpan().SequenceEqual(big), "the large field intact");
        Assert.True(NaviFraming.Encode(back).AsSpan().SequenceEqual(body), "re-encode byte-exact");
        NaviFraming.Read(body.AsSpan(0, body.Length - 1), out var cut);
        Assert.NotNull(cut, "a field cut short is a framing error");
    }

    [Test]
    public static void Bad_nvmi_size_is_refused()
    {
        var raw = Ext(A, Grid(0, 0)).Encode();
        try { NvmiEntry.Parse([.. raw, 0]); throw new AssertException("a byte too many was read as fine"); }
        catch (InvalidDataException) { }
        try { NvmiEntry.Parse(raw[..^2]); throw new AssertException("a short entry was read as fine"); }
        catch (InvalidDataException) { }
    }

    // ---- defects ------------------------------------------------------------------------------------------------------
    [Test]
    public static void Detects_every_defect_kind()
    {
        var dir = Scenario();
        try
        {
            var a = NaviAnalysis.Run(Read(dir));
            int N(string code) => a.Defects.Count(d => d.Code == code);
            Assert.Equal(1, N("nver.mismatch"), "ModA's NVER 11");
            Assert.Equal(1, N("nvmi.duplicate"), "ModA's two NVMI for A");
            Assert.Equal(1, N("nvmi.stale_deleted"), "NVMI for deleted C");
            Assert.Equal(1, N("nvmi.stale_missing"), "NVMI for ModA's 000801, which has no navmesh");
            Assert.Equal(1, N("nvmi.dangling_neighbour"), "B's merged list names C");
            Assert.Equal(1, N("nvmi.parent_mismatch"), "F moved to cell 201 by ModA, its NVMI says 200");
            Assert.Equal(1, N("nvmi.missing"), "ModA's new navmesh 000800 has no NVMI");
            Assert.Equal(1, N("nvpp.dangling_hub"), "hub C");
            Assert.Equal(7, N("nvpp.dangling_path"), "the seven paths through C");
            Assert.Equal(0, N("plugin.unreadable"), "no damage");
            Assert.Equal(NavState.Deleted, a.State(K(C)), "C deleted");
            Assert.Equal(NavState.Missing, a.State(K(Ghost, "moda.esp")), "000801 missing");
            Assert.Equal(NavState.Live, a.State(K(D)), "D live (ModB's override)");
            Assert.Equal("Skyrim.esm", a.Plugins[a.NvppWinner!.Value].Name, "NVPP winner");
            Assert.Equal("ModA.esp", a.Plugins[a.NaviWinner!.Value].Name, "NAVI winner");
            Assert.Contains("deleted by ModA.esp", a.Defects.First(d => d.Code == "nvmi.stale_deleted").What, "plain words name who deleted it");
        }
        finally { Clean(dir); }
    }

    [Test]
    public static void A_plugin_not_read_is_unverified_not_stale()
    {
        var dir = Scenario();
        try
        {
            var a = NaviAnalysis.Run(Read(dir, "ModA.esp"));
            Assert.Equal(NavState.Unverified, a.State(K(A)), "Skyrim.esm's A cannot be judged without Skyrim.esm");
            Assert.False(a.Defects.Any(d => d.Code.StartsWith("nvmi.stale") && d.Navmesh!.Contains("Skyrim")), "nothing of Skyrim.esm called stale");
            Assert.Equal(1, a.Defects.Count(d => d.Code == "nvmi.stale_missing"), "ModA's own ghost still found");
            var plan = NaviPatchBuilder.Build(a, false);
            Assert.True(plan.Unverified > 0, "unverified references counted");
            Assert.True(plan.Nvmi.Any(e => e.Nav == K(A)), "A's NVMI kept");
        }
        finally { Clean(dir); }
    }

    /// <summary>An NVPP whose paths are not the hubs' n x n: a defect, paths repaired one by one, a warning (not a
    /// failure) from the verifier.</summary>
    [Test]
    public static void Nvpp_of_the_wrong_shape_is_repaired_path_by_path()
    {
        var one = Plugin([],
            Grup("WRLD", 0, Navm(A, W, Grid(0, 0), [B]), Navm(B, W, Grid(1, 0), [A]), Navm(C, 0, [], [], NaviSig.FDeleted)),
            Grup("NAVI", 0, Rec("NAVI", NaviSig.NaviObjectId, 0, Sub("NVER", BitConverter.GetBytes(12u)),
                Sub("NVMI", Ext(A, Grid(0, 0)).Encode()), Sub("NVMI", Ext(B, Grid(1, 0)).Encode()),
                Sub("NVPP", Nvpp([[A, C, B], [], [C]], [(A, 0), (B, 1)])))));
        var p = new List<NaviPlugin> { NaviPlugin.Read(one, "Skyrim.esm") };
        var a = NaviAnalysis.Run(p);
        Assert.Equal(1, a.Defects.Count(d => d.Code == "nvpp.shape"), "3 paths for 2 hubs");
        var plan = NaviPatchBuilder.Build(a, false);
        Assert.Equal(3, plan.Paths.Count, "the shape kept");
        Assert.Equal("100,101", string.Join(",", plan.Paths[0].Select(k => k!.Value.Id.ToString("X"))), "A -> B rerouted around C");
        Assert.Equal(1, plan.PathsKept, "the empty path kept");
        Assert.Equal(1, plan.PathsUnreachable, "the path of only C has nothing left");
        var v = NaviVerifier.Verify(plan.Encode(), "P.esp", p);
        Assert.True(v.Ok, "verifies: " + string.Join("; ", v.Problems));
        Assert.True(v.Warnings.Any(w => w.Contains("n x n expected")), "the shape is a warning");
    }

    // ---- the patch ----------------------------------------------------------------------------------------------------
    [Test]
    public static void Patch_repairs_and_needs_minimal_masters()
    {
        var dir = Scenario();
        try
        {
            var plan = NaviPatchBuilder.Build(NaviAnalysis.Run(Read(dir)), false);
            Assert.Equal("Skyrim.esm|ModA.esp", string.Join("|", plan.Masters), "ModB.esp is no master: nothing of it is referenced");
            Assert.Equal(6, plan.Nvmi.Count, "A, B, D, E, F + the rebuilt 000800");
            Assert.Equal(2, plan.NvmiPruned, "C and 000801 dropped");
            Assert.Equal(2, plan.NvmiRepaired, "B (dead neighbour) and F (cell)");
            Assert.Equal(1, plan.NvmiRebuilt, "000800 rebuilt");
            Assert.Equal(3, plan.NvmiKept, "A, D, E kept");
            var b = plan.Nvmi.Single(e => e.Nav == K(B));
            Assert.Equal(0, b.Merged.Count, "C gone from B's merged list");
            var f = plan.Nvmi.Single(e => e.Nav == K(F));
            Assert.Equal(K(0x201), f.ParentCell!.Value, "F's cell from its navmesh");
            var nw = plan.Nvmi.Single(e => e.Nav == K(New, "moda.esp"));
            Assert.Equal("rebuilt", nw.Action, "the new navmesh's entry is rebuilt");
            Assert.Equal(20f, nw.Loc.X, "its location is the vertex centre");
            Assert.Equal(0, (int)plan.Nvmi.Single(e => e.Nav == K(A)).IslandFlag, "A's NVMI winner is ModA's (no island data)");
            Assert.Equal(2, plan.Hubs.Count, "hub C dropped");
            Assert.Equal(1, plan.HubsPruned, "one hub dropped");
            Assert.Equal(4, plan.Paths.Count, "2 x 2 paths");
            Assert.Equal("A,B,D,E", string.Join(",", plan.Paths[1].Select(k => k!.Value.Id == A ? "A" : k.Value.Id == B ? "B" : k.Value.Id == D ? "D" : k.Value.Id == E ? "E" : "?")),
                "A -> E rerouted around C through D");
            Assert.Equal(2, plan.PathsRerouted, "A -> E and E -> A rerouted");
            Assert.Equal(2, plan.PathsKept, "A -> A and E -> E kept");
            Assert.Equal(0, plan.PathsUnreachable, "every path has a live route");
            Assert.Equal("0,1", string.Join(",", plan.Hubs.Select(h => h.Ordinal)), "the hubs renumbered 0..n-1");
        }
        finally { Clean(dir); }
    }

    [Test]
    public static void Patch_writes_esl_flag_only_when_asked_and_verifies()
    {
        var dir = Scenario();
        try
        {
            var inputs = Read(dir);
            foreach (var esl in new[] { false, true })
            {
                var plan = NaviPatchBuilder.Build(NaviAnalysis.Run(inputs), esl);
                var outPath = Path.Combine(dir, esl ? "Light.esp" : "Plain.esp");
                NaviPatchWriter.Write(outPath, plan.Encode());
                var flags = BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(outPath).AsSpan(8));
                Assert.Equal(esl ? NaviSig.FLight : 0u, flags, $"TES4 flags (esl {esl})");
                var v = NaviVerifier.Verify(outPath, inputs);
                Assert.True(v.Ok, $"the patch verifies (esl {esl}): {string.Join("; ", v.Problems)}");
                Assert.Equal(esl, v.Esl, "the verifier sees the flag");
                Assert.Equal(2, v.Records, "one GRUP + one NAVI");
                Assert.Equal(12u, v.Nver, "NVER 12 written");
                Assert.Equal(6, v.Nvmi, "six NVMI");
                Assert.Equal(4, v.Paths, "four paths");
                Assert.True(v.Passed.Any(p => p.Contains("byte-exact")), "framing byte-exact");
                Assert.True(v.Passed.Any(p => p.Contains("every winning navmesh accounted for")), "every winning navmesh accounted for");
                // and the patch reads back as a plugin
                var back = NaviPlugin.Read(outPath);
                Assert.Equal(0, back.Errors.Count, "the patch reads clean");
                Assert.Equal("Skyrim.esm|ModA.esp", string.Join("|", back.Masters), "masters on disk");
            }
        }
        finally { Clean(dir); }
    }

    // ---- what the game's own table said (round 1b, 25 Dec) ------------------------------------------------------------
    [Test]
    public static void A_navmesh_outdoors_that_names_only_its_cell_stays_on_its_square()
    {
        // XCLC in the cell's record; no XCLC, the navmesh's middle counts; the persistent cell says 0, 0 and lies on no square
        foreach (var (known, persistent) in new[] { (true, false), (false, false), (true, true) })
        {
            var cell = Rec("CELL", 0x200, 0, [Sub("DATA", [2, 0]), .. known ? new[] { Sub("XCLC", [.. BitConverter.GetBytes(persistent ? 0 : -5), .. BitConverter.GetBytes(persistent ? 0 : -4), .. new byte[4]]) } : []]);
            const float x = -5 * 4096 + 50, y = -4 * 4096 + 50;
            var floor = Grup("CELL", 6, Grup("CELL", 9, Navm(A, 0, BitConverter.GetBytes(0x200u), [], 0, [(x, y, 0), (x + 100, y, 0), (x, y + 100, 0)])));
            NaviPlugin With(params NvmiEntry[] entries) => NaviPlugin.Read(Plugin([],
                Grup("NAVI", 0, Rec("NAVI", NaviSig.NaviObjectId, 0, [Sub("NVER", BitConverter.GetBytes(12u)), .. entries.Select(e => Sub("NVMI", e.Encode()))])),
                Grup("WRLD", 0, Rec("WRLD", W, 0), Grup("\x74\x0D\0\0", 1, persistent ? [cell, floor] : [Grup("\0\0\0\0", 4, Grup("\0\0\0\0", 5, cell, floor))]))), "Skyrim.esm");
            Assert.Equal(0, NaviAnalysis.Run([With(Ext(A, Grid(-5, -4)))]).Defects.Count(d => d.Code == "nvmi.parent_mismatch"), "its entry is right as it is");
            var made = NaviPlugin.Read(NaviPatchBuilder.Build(NaviAnalysis.Run([With()]), true).Encode(), "P.esp").Nvmi.Single(n => n.Entry!.Nav == A).Entry!;
            Assert.True(made.World == W && made.Parent.SequenceEqual(Grid(-5, -4)), "and a new one says the same");
        }
    }

    /// <summary>Concord 0.2.0 to 0.2.3 wrote the cell into them, and the game looked for them in vain.</summary>
    [Test]
    public static void A_patch_with_an_outdoor_navmesh_in_a_cell_is_told_to_be_written_again()
    {
        var game = NaviPlugin.Read(Plugin([], Grup("NAVI", 0, Rec("NAVI", NaviSig.NaviObjectId, 0, Sub("NVER", BitConverter.GetBytes(12u)), Sub("NVMI", Ext(A, Grid(0, 0)).Encode()))),
            Grup("WRLD", 0, Rec("WRLD", W, 0), Grup("\x74\x0D\0\0", 1, Navm(A, 0, BitConverter.GetBytes(0x200u), [])))), "Skyrim.esm");
        var old = Plugin(["Skyrim.esm"], Grup("NAVI", 0, Rec("NAVI", NaviSig.NaviObjectId, 0, Sub("NVER", BitConverter.GetBytes(12u)),
            Sub("NVMI", new NvmiEntry { Nav = A, Crc = Crc, World = 0, Parent = BitConverter.GetBytes(0x200u) }.Encode()))));
        Assert.Contains("write this patch again", string.Join("; ", NaviVerifier.Verify(old, "P.esp", [game]).Problems), "the check says so");
        Assert.Contains("Name the plugins this patch was made from with --plugins (whole paths)", string.Join("; ", NaviVerifier.Verify(old, "P.esp").Warnings), "without the plugins it says what it did not check");
        // and a plugin that has taken such an entry over is put right
        var made = NaviPatchBuilder.Build(NaviAnalysis.Run([game, NaviPlugin.Read(old, "Merged.esp")]), true).Encode();
        Assert.Equal(W, NaviPlugin.Read(made, "P.esp").Nvmi.Single(n => n.Entry!.Nav == A).Entry!.World, "back on its square");
        Assert.False(string.Join("; ", NaviVerifier.Verify(made, "P.esp", [game]).Problems).Contains("again"), "a new patch is not told so");
    }

    [Test]
    public static void Verifier_catches_corruption()
    {
        var dir = Scenario();
        try
        {
            var inputs = Read(dir);
            var plan = NaviPatchBuilder.Build(NaviAnalysis.Run(inputs), false);
            var good = plan.Encode();
            Assert.True(NaviVerifier.Verify(good, "P.esp", inputs).Ok, "the good patch verifies");

            // a GRUP size off by 4
            var bad = good.ToArray();
            var gpos = 24 + BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(4));
            BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(gpos + 4), BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(gpos + 4)) + 4);
            var v1 = NaviVerifier.Verify(bad, "P.esp", inputs);
            Assert.False(v1.Ok, "a wrong group size fails");
            Assert.Contains("GRUP", string.Join("; ", v1.Problems), "the problem names the group");

            // a NAVI record size off by 2 (the subrecords no longer fill it)
            var bad2 = good.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(bad2.AsSpan(gpos + 24 + 4), BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(gpos + 24 + 4)) - 2);
            Assert.False(NaviVerifier.Verify(bad2, "P.esp", inputs).Ok, "a wrong record size fails");

            // a dangling NVPP reference: a path through deleted C
            plan.Paths[1] = [K(A), K(C), K(E)];
            var v3 = NaviVerifier.Verify(plan.Encode(), "P.esp", inputs);
            Assert.False(v3.Ok, "a path through a deleted navmesh fails");
            Assert.Contains("deleted", string.Join("; ", v3.Problems), "the dangling navmesh named");

            // a duplicate NVMI
            var plan2 = NaviPatchBuilder.Build(NaviAnalysis.Run(inputs), false);
            plan2.Nvmi.Add(plan2.Nvmi[0]);
            var v4 = NaviVerifier.Verify(plan2.Encode(), "P.esp", inputs);
            Assert.False(v4.Ok, "a duplicate NVMI fails");
            Assert.Contains("more than one NVMI", string.Join("; ", v4.Problems), "the duplicate named");

            // a winning navmesh left out
            var plan3 = NaviPatchBuilder.Build(NaviAnalysis.Run(inputs), false);
            plan3.Nvmi.RemoveAll(e => e.Nav == K(D));
            var v5 = NaviVerifier.Verify(plan3.Encode(), "P.esp", inputs);
            Assert.Contains("no NVMI entry in the patch", string.Join("; ", v5.Problems), "a winning navmesh not accounted for");

            // HEDR record count wrong
            var bad6 = good.ToArray();
            var hedrAt = 24 + 6;
            BinaryPrimitives.WriteUInt32LittleEndian(bad6.AsSpan(hedrAt + 4), 7);
            Assert.Contains("HEDR says 7", string.Join("; ", NaviVerifier.Verify(bad6, "P.esp").Problems), "the record count checked");
        }
        finally { Clean(dir); }
    }

    // ---- the command line ---------------------------------------------------------------------------------------------
    [Test]
    public static void Cli_check_lists_defects_plain_and_json()
    {
        var dir = Scenario();
        try
        {
            var (code, text) = Cli("navmesh", "nvpp", "check", "--plugins", Plugins(dir));
            Assert.Equal(2, code, "defects found: exit 2");
            Assert.Contains("defects found: 15", text, "the count in plain words");
            Assert.Contains("[nvpp.dangling_hub]", text, "a defect code");
            Assert.Contains("-> a patch:", text, "what a patch does about it");
            var (jcode, json) = Cli("navmesh", "nvpp", "check", "--plugins", Plugins(dir), "--json");
            Assert.Equal(2, jcode, "json: exit 2 too");
            var j = JsonNode.Parse(json)!;
            Assert.Equal(15, j["defect_count"]!.GetValue<int>(), "defect_count");
            Assert.Equal("ModA.esp", j["navi_winner"]!.GetValue<string>(), "navi_winner");
            Assert.Equal(3, j["plugins"]!.AsArray().Count, "three plugins");
            var (clean, ctext) = Cli("navmesh", "nvpp", "check", "--plugins", Plugins(dir, "Skyrim.esm"));
            Assert.Equal(0, clean, "Skyrim.esm alone has no defect: " + ctext);
            Assert.Contains("no defects found", ctext, "said in plain words");
        }
        finally { Clean(dir); }
    }

    [Test]
    public static void Cli_dry_run_writes_nothing()
    {
        var dir = Scenario();
        try
        {
            var before = Directory.GetFiles(dir).Length;
            var outPath = Path.Combine(dir, "NaviPatch.esp");
            var (code, text) = Cli("navmesh", "nvpp", "patch", "--plugins", Plugins(dir), "--out", outPath, "--dry-run");
            Assert.Equal(0, code, "a dry run: " + text);
            Assert.False(File.Exists(outPath), "no patch file");
            Assert.Equal(before, Directory.GetFiles(dir).Length, "no file at all (no temporary left)");
            Assert.Contains("dry run: nothing written", text, "said in plain words");
            Assert.Contains("masters the patch needs (2): Skyrim.esm, ModA.esp", text, "the masters");
            Assert.Contains("1 rebuilt from their navmesh", text, "the NVMI counts");
            Assert.Contains("2 rerouted", text, "the NVPP counts");
            var (jcode, json) = Cli("navmesh", "nvpp", "patch", "--plugins", Plugins(dir), "--out", outPath, "--dry-run", "--json");
            Assert.Equal(0, jcode, "json dry run");
            var j = JsonNode.Parse(json)!;
            Assert.True(j["dry_run"]!.GetValue<bool>(), "dry_run");
            Assert.True(j["bytes"]!.GetValue<long>() > 100, "the size it would have");
            Assert.Equal(2, j["nvmi"]!["pruned"]!.GetValue<int>(), "nvmi.pruned");
            Assert.False(File.Exists(outPath), "still no file");
        }
        finally { Clean(dir); }
    }

    [Test]
    public static void Cli_patch_writes_verifies_and_refuses_to_overwrite()
    {
        var dir = Scenario();
        try
        {
            var outPath = Path.Combine(dir, "NaviPatch.esp");
            var (code, text) = Cli("navmesh", "nvpp", "patch", "--plugins", Plugins(dir), "--out", outPath, "--esl");
            Assert.Equal(0, code, "written: " + text);
            Assert.True(File.Exists(outPath), "the patch exists");
            Assert.Contains("verified:", text, "verified from disk after writing");
            Assert.Contains("ESL flag: yes", text, "the ESL flag");
            var bytes = File.ReadAllBytes(outPath);

            var (again, atext) = Cli("navmesh", "nvpp", "patch", "--plugins", Plugins(dir), "--out", outPath);
            Assert.Equal(1, again, "an existing file is refused");
            Assert.Contains("already exists", atext, "said why");
            Assert.True(File.ReadAllBytes(outPath).AsSpan().SequenceEqual(bytes), "the existing file untouched");

            var modA = Path.Combine(dir, "ModA.esp");
            var origA = File.ReadAllBytes(modA);
            var (over, otext) = Cli("navmesh", "nvpp", "patch", "--plugins", Plugins(dir), "--out", modA);
            Assert.Equal(1, over, "an input plugin is refused as --out");
            Assert.Contains("input plugins", otext, "said why");
            Assert.True(File.ReadAllBytes(modA).AsSpan().SequenceEqual(origA), "the input untouched");

            var (named, ntext) = Cli("navmesh", "nvpp", "patch", "--plugins", Plugins(dir), "--out", Path.Combine(dir, "sub", "ModB.esp"));
            Assert.Equal(1, named, "a load-order plugin's name is refused");
            Assert.Contains("name of a plugin", ntext, "said why");

            var (vcode, vtext) = Cli("navmesh", "nvpp", "verify", "--patch", outPath, "--plugins", Plugins(dir));
            Assert.Equal(0, vcode, "verify: " + vtext);
            var (vj, vjson) = Cli("navmesh", "nvpp", "verify", "--patch", outPath, "--json");
            Assert.Equal(0, vj, "verify without plugins");
            var j = JsonNode.Parse(vjson)!;
            Assert.True(j["ok"]!.GetValue<bool>() && j["esl"]!.GetValue<bool>(), "ok + esl in JSON");

            var broken = Path.Combine(dir, "Broken.esp");
            var b2 = bytes.ToArray();
            b2[^1] ^= 0xFF; b2 = b2[..^3];
            File.WriteAllBytes(broken, b2);
            var (bcode, btext) = Cli("navmesh", "nvpp", "verify", "--patch", broken);
            Assert.Equal(1, bcode, "a cut file does not verify: " + btext);
            Assert.Contains("NOT verified", btext, "said in plain words");
        }
        finally { Clean(dir); }
    }

    [Test]
    public static void Cli_usage_and_wiring()
    {
        Assert.True(Concord.Cli.Program.Commands.ContainsKey("navmesh"), "navmesh in the command table");
        var (help, htext) = Cli("help", "navmesh");
        Assert.Equal(0, help, "help navmesh");
        Assert.Contains("navmesh nvpp patch", htext, "the usage lines");
        var (bad, btext) = Cli("navmesh", "nvpp", "fix");
        Assert.Equal(1, bad, "an unknown verb");
        Assert.Contains("check|patch|verify", btext, "the verbs named");
        var (sub, stext) = Cli("navmesh", "bake");
        Assert.Equal(1, sub, "an unknown action");
        var (none, ntext) = Cli("navmesh", "nvpp", "check");
        Assert.Equal(1, none, "check without --plugins");
        Assert.Contains("--plugins", ntext, "the usage says what is missing");
        var (miss, mtext) = Cli("navmesh", "nvpp", "check", "--plugins", Path.Combine(Path.GetTempPath(), "no-such-plugin-" + Guid.NewGuid() + ".esp"));
        Assert.Equal(1, miss, "a missing plugin file");
        Assert.Contains("no such plugin file", mtext, "said in plain words");
        Assert.False(Concord.Cli.Program.Writes(["navmesh", "nvpp", "patch"]), "never takes the workspace lock");
        _ = stext;
    }

    // ---- the reroute: the Navmesh Doctor's weighted Dijkstra (NavPlan.ShortestPath) ------------------------------------
    private const uint P1 = 0x101, P2 = 0x102, X = 0x103, T = 0x104, Dead = 0x105;

    /// <summary>A one-triangle navmesh centred on (x, y).</summary>
    private static byte[] At(uint fid, float x, float y, uint[] links) =>
        Navm(fid, W, Grid(0, 0), links, 0, [(x - 50, y - 50, 0), (x + 50, y - 50, 0), (x, y + 100, 0)]);

    /// <summary>Hubs A (0, 0) and T (3000, 0); their stored paths run through Dead (deleted). Two live ways from A to T: a
    /// straight road of three hops A - P1 - P2 - T (3,000 u), and a detour of two hops A - X - T over X at (1500, 50000).
    /// connected: false leaves A and T with no portals at all.</summary>
    private static List<NaviPlugin> Weighted(bool connected = true)
    {
        var navms = connected
            ? new[] { At(A, 0, 0, [P1, X]), At(P1, 1000, 0, [A, P2]), At(P2, 2000, 0, [P1, T]), At(X, 1500, 50000, [A, T]), At(T, 3000, 0, [P2, X]) }
            : new[] { At(A, 0, 0, []), At(T, 3000, 0, []) };
        var keys = connected ? new[] { A, P1, P2, X, T } : new[] { A, T };
        var nvmi = keys.Select(k => Sub("NVMI", Ext(k, Grid(0, 0)).Encode())).ToArray();
        var one = Plugin([],
            Grup("WRLD", 0, navms.Append(Navm(Dead, 0, [], [], NaviSig.FDeleted)).ToArray()),
            Grup("NAVI", 0, Rec("NAVI", NaviSig.NaviObjectId, 0,
                [Sub("NVER", BitConverter.GetBytes(12u)), .. nvmi, Sub("NVPP", Nvpp([[A], [A, Dead, T], [T, Dead, A], [T]], [(A, 0), (T, 1)]))])));
        return [NaviPlugin.Read(one, "Skyrim.esm")];
    }

    private static string Ids(IEnumerable<NaviKey?> p) => string.Join(",", p.Select(k => k!.Value.Id.ToString("X")));

    [Test]
    public static void Reroute_takes_the_weighted_shortest_path_not_the_fewest_hops()
    {
        var p = Weighted();
        var a = NaviAnalysis.Run(p);
        var plan = NaviPatchBuilder.Build(a, false);
        // what the old breadth-first search took: the fewest navmeshes, through the far detour
        var g = NaviPatchBuilder.Graph(a, plan);
        var hops = Assert.NotNull(Concord.Core.Navmesh.NavPlan.ShortestPath(K(A), K(T), u => g.Adj[u].Select(v => (v, 1.0))), "a hop-count route");
        Assert.Equal("100,103,104", Ids(hops.Select(k => (NaviKey?)k)), "by hop count: A - X - T");
        Assert.True(g.Cost(K(A), K(P1)) + g.Cost(K(P1), K(P2)) + g.Cost(K(P2), K(T)) < g.Cost(K(A), K(X)) + g.Cost(K(X), K(T)), "the road is shorter by weight");
        // the patch: the doctor's weighted route
        Assert.Equal("100,101,102,104", Ids(plan.Paths[1]), "A -> T over the road A - P1 - P2 - T");
        Assert.Equal("104,102,101,100", Ids(plan.Paths[2]), "T -> A back over the road");
        Assert.Equal(2, plan.PathsRerouted, "both broken paths rerouted");
        Assert.Equal(2, plan.PathsKept, "A -> A and T -> T kept");
        Assert.Equal(0, plan.PathsUnreachable, "no direct hop");
        var v = NaviVerifier.Verify(plan.Encode(), "P.esp", p);
        Assert.True(v.Ok, "round trip verifies: " + string.Join("; ", v.Problems));
        Assert.Contains("2 rerouted, 0 cut to a direct hop", string.Join("\n", plan.Preview("P.esp", true, 0)), "the preview counts");
    }

    [Test]
    public static void Reroute_falls_back_to_a_direct_hop_only_when_no_live_route_exists()
    {
        var p = Weighted(connected: false);
        var plan = NaviPatchBuilder.Build(NaviAnalysis.Run(p), false);
        Assert.Equal("100,104", Ids(plan.Paths[1]), "A -> T: no live route, the direct hop [A, T]");
        Assert.Equal("104,100", Ids(plan.Paths[2]), "T -> A: the direct hop [T, A]");
        Assert.Equal(0, plan.PathsRerouted, "nothing rerouted");
        Assert.Equal(2, plan.PathsUnreachable, "two direct hops counted");
        var v = NaviVerifier.Verify(plan.Encode(), "P.esp", p);
        Assert.True(v.Ok, "round trip verifies: " + string.Join("; ", v.Problems));
        Assert.Null(Concord.Core.Navmesh.NavPlan.ShortestPath(1, 2, _ => Enumerable.Empty<(int, double)>()), "the shared router: no edge, no route");
        Assert.Equal("7", string.Join(",", Concord.Core.Navmesh.NavPlan.ShortestPath(7, 7, _ => Enumerable.Empty<(int, double)>())!), "src is dst: [src]");
    }
}
