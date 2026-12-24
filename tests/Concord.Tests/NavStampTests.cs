using System.Text;
using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Navmesh;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Per-cell navmesh input stamps and the navmesh patch's out-of-date check (lane w021-navstamp).</summary>
public static class NavStampTests
{
    // ---------------------------------------------------------------- plugin bytes

    private static byte[] Sub(string sig, byte[] d) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)d.Length), .. d];
    private static byte[] Z(string s) => [.. Encoding.ASCII.GetBytes(s), 0];

    private static byte[] Rec(string sig, uint flags, uint fid, byte[] body) =>
        [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((uint)body.Length), .. BitConverter.GetBytes(flags), .. BitConverter.GetBytes(fid),
         .. new byte[4], .. BitConverter.GetBytes((ushort)44), .. new byte[2], .. body];

    private static byte[] Grup(uint label, int type, byte[] content) =>
        [.. "GRUP"u8, .. BitConverter.GetBytes((uint)(24 + content.Length)), .. BitConverter.GetBytes(label), .. BitConverter.GetBytes(type), .. new byte[8], .. content];

    private static uint L(string sig) => (uint)(sig[0] | sig[1] << 8 | sig[2] << 16 | sig[3] << 24);

    private static byte[] Plugin(string[] masters, params byte[][] groups)
    {
        var h = Sub("HEDR", [.. BitConverter.GetBytes(1.71f), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(0x800)]);
        foreach (var m in masters) h = [.. h, .. Sub("MAST", Z(m)), .. Sub("DATA", new byte[8])];
        byte[] b = Rec("TES4", 0, 0, h);
        foreach (var g in groups) b = [.. b, .. g];
        return b;
    }

    private const uint World = 0x3C, PersistentCell = 0x3D, CellA = 0x200, CellB = 0x300, Inn = 0x400;
    private const uint StatA = 0x10, StatB = 0x11, Door = 0x12, Npc = 0x13;
    private const string KeyA = "x:00003c:skyrim.esm:4,-3", KeyB = "x:00003c:skyrim.esm:5,-3", KeyInn = "i:000400:skyrim.esm";

    /// <summary>A placed reference: base, position, optional extra subrecords.</summary>
    private static byte[] Ref(string sig, uint fid, uint baseFid, float x, float y, uint flags = 0, byte[]? extra = null) =>
        Rec(sig, flags, fid, [.. Sub("NAME", BitConverter.GetBytes(baseFid)),
            .. Sub("DATA", [.. BitConverter.GetBytes(x), .. BitConverter.GetBytes(y), .. BitConverter.GetBytes(0f), .. new byte[12]]), .. extra ?? []]);

    private static byte[] ExtCell(uint fid, int gx, int gy, string edid) =>
        Rec("CELL", 0, fid, [.. Sub("EDID", Z(edid)), .. Sub("DATA", [2]), .. Sub("XCLC", [.. BitConverter.GetBytes(gx), .. BitConverter.GetBytes(gy), .. new byte[4]])]);

    private static float In(int g) => g * 4096f + 100f;

    /// <summary>The WRLD group: Tamriel, its persistent cell (one persistent REFR placed in 4,-3 by position) and the
    /// exterior cells 4,-3 (LAND, NAVM, a REFR of StatA) and 5,-3 (a REFR of StatB); cellRefs replaces each cell's children.</summary>
    private static byte[] Worlds(byte[]? aChildren = null, byte[]? bChildren = null, bool withCells = true)
    {
        var persistent = Rec("CELL", 0, PersistentCell, Sub("DATA", [2]));
        var pChildren = Grup(PersistentCell, 6, Grup(PersistentCell, 8, Ref("REFR", 0x100, StatA, In(4), In(-3))));
        aChildren ??= [.. Rec("LAND", 0, 0x201, [.. Sub("DATA", [1, 0, 0, 0]), .. Sub("VHGT", new byte[16])]),
            .. Rec("NAVM", 0, 0x202, Sub("NVNM", new byte[32])), .. Ref("REFR", 0x203, StatA, In(4) + 50, In(-3) + 50)];
        bChildren ??= Ref("REFR", 0x301, StatB, In(5), In(-3));
        byte[] cells = withCells
            ? [.. ExtCell(CellA, 4, -3, "WhiterunExterior01"), .. Grup(CellA, 6, Grup(CellA, 9, aChildren)),
               .. ExtCell(CellB, 5, -3, "WhiterunExterior02"), .. Grup(CellB, 6, Grup(CellB, 9, bChildren))]
            : [];
        var block = Grup(0, 4, Grup(0, 5, cells));
        var wrld = Rec("WRLD", 0, World, Sub("EDID", Z("Tamriel")));
        return Grup(L("WRLD"), 0, [.. wrld, .. Grup(World, 1, [.. persistent, .. pChildren, .. block])]);
    }

    private static byte[] Interiors(byte[]? children = null)
    {
        var cell = Rec("CELL", 0, Inn, [.. Sub("EDID", Z("BanneredMare")), .. Sub("DATA", [1])]);
        children ??= [.. Ref("REFR", 0x401, Door, 10, 10), .. Ref("ACHR", 0x402, Npc, 20, 20)];
        return Grup(L("CELL"), 0, Grup(0, 2, Grup(0, 3, [.. cell, .. Grup(Inn, 6, Grup(Inn, 9, children))])));
    }

    private static byte[] Base(string sig, uint fid, string? model, uint flags = 0, byte obnd = 8) =>
        Rec(sig, flags, fid, [.. Sub("EDID", Z(sig + fid)), .. Sub("OBND", Enumerable.Repeat(obnd, 12).ToArray()), .. model == null ? [] : Sub("MODL", Z(model))]);

    private static byte[] Skyrim() => Plugin([], Grup(L("STAT"), 0, [.. Base("STAT", StatA, @"Arch\a.nif"), .. Base("STAT", StatB, @"Arch\b.nif")]),
        Grup(L("DOOR"), 0, Base("DOOR", Door, "door.nif")), Grup(L("NPC_"), 0, Rec("NPC_", 0, Npc, Sub("EDID", Z("Bob")))), Interiors(), Worlds());

    /// <summary>The same placements by name; a master's records are numbered through master index 0.</summary>
    private static ModelSource Models(string path) => new("Skyrim - Meshes0.bsa", H64.Str(path));

    private static StampResult Build(Func<string, ModelSource>? model, params (string Name, byte[] Bytes)[] plugins)
    {
        var dir = Directory.CreateTempSubdirectory("concord-navstamp-").FullName;
        try
        {
            var order = plugins.Select(p => { var f = Path.Combine(dir, p.Name); File.WriteAllBytes(f, p.Bytes); return (p.Name, f); }).ToList();
            return NavStamp.Build(order, model ?? Models, null);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static Dictionary<string, CellStamp> ByKey(StampResult r) => r.Cells.ToDictionary(c => c.Key);

    // ---------------------------------------------------------------- tests

    [Test]
    public static void The_digest_reads_cells_land_navmesh_refs_and_bases()
    {
        var d = NavCellDigest.Read(Skyrim(), "Skyrim.esm");
        Assert.Equal(0, d.Errors.Count, "no read errors: " + string.Join("; ", d.Errors));
        int K(byte k) => d.Items.Count(i => i.Kind == k);
        Assert.Equal(4, K(NavCellDigest.KCell), "the persistent cell, two exterior cells and the inn");
        Assert.Equal(1, K(NavCellDigest.KWrld), "Tamriel");
        Assert.Equal(1, K(NavCellDigest.KLand), "LAND");
        Assert.Equal(1, K(NavCellDigest.KNavm), "NAVM");
        Assert.Equal(4, K(NavCellDigest.KRefr), "four REFR");
        Assert.Equal(1, K(NavCellDigest.KAchr), "one ACHR");
        Assert.Equal(3, K(NavCellDigest.KBase), "two STAT and a DOOR (NPC_ is no base a navmesh stands on)");
        var p = d.Items.Single(i => i.Fid == 0x100);
        Assert.True(p.Gridded && p.Gx == 4 && p.Gy == -3, "the persistent reference is placed by its position");
        Assert.Equal(PersistentCell, p.Cell, "it sits in the persistent cell in the file");
        Assert.Equal("meshes/arch/a.nif", d.Items.Single(i => i.Fid == StatA).Text, "the model as a Data path");
        Assert.True(d.Items.Single(i => i.Fid == Inn).IsInterior, "the inn is an interior");
        Assert.Equal("meshes/x.nif", NavCellDigest.ModelPath(@"Meshes\X.nif"), "a model already under meshes keeps one prefix");
    }

    [Test]
    public static void Stamps_place_each_record_in_its_cell_and_repeat_exactly()
    {
        var r = Build(null, ("Skyrim.esm", Skyrim()));
        var c = ByKey(r);
        Assert.Equal(3, r.Cells.Count, "two exterior cells and the inn (the persistent cell is no cell of its own)");
        Assert.Equal(0, r.Unplaced, "every record placed");
        var a = c[KeyA];
        Assert.Equal("Tamriel", a.World, "the worldspace by its editor id");
        Assert.Equal((4, -3), (a.X, a.Y), "the grid");
        Assert.Equal("WhiterunExterior01", a.Cell, "the cell's editor id");
        Assert.Equal(2, a.Refs, "the temporary REFR and the persistent one placed by position");
        Assert.Equal(1, a.Navm, "one NAVM");
        Assert.True(a.Land, "LAND");
        Assert.Equal("Skyrim.esm", string.Join(",", a.Plugins.Keys), "one plugin");
        Assert.Equal("Skyrim - Meshes0.bsa", string.Join(",", a.Files.Keys), "the model's archive");
        Assert.Equal(2, c[KeyInn].Refs, "the door and the actor");
        Assert.True(c[KeyInn].Interior, "interior");

        var again = ByKey(Build(null, ("Skyrim.esm", Skyrim())));
        Assert.True(r.Cells.All(x => again[x.Key].Stamp == x.Stamp), "the same list gives the same stamps");
        // a plugin that touches nothing navmesh-related changes no stamp
        var empty = Plugin(["Skyrim.esm"], Grup(L("NPC_"), 0, Rec("NPC_", 0, 0x01000800, Sub("EDID", Z("Other")))));
        var withEmpty = ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Empty.esp", empty)));
        Assert.True(r.Cells.All(x => withEmpty[x.Key].Stamp == x.Stamp && !withEmpty[x.Key].Plugins.ContainsKey("Empty.esp")), "an unrelated plugin");
    }

    [Test]
    public static void A_change_moves_only_its_cells_and_names_who_made_it()
    {
        var before = ByKey(Build(null, ("Skyrim.esm", Skyrim())));
        // Town.esp moves the 5,-3 reference into 4,-3
        var town = Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(4) + 300, In(-3) + 300), aChildren: []));
        var after = ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Town.esp", town)));
        Assert.True(before[KeyA].Stamp != after[KeyA].Stamp, "4,-3 gained a reference");
        Assert.True(before[KeyB].Stamp != after[KeyB].Stamp, "5,-3 lost it");
        Assert.Equal(before[KeyInn].Stamp, after[KeyInn].Stamp, "the inn is untouched");
        Assert.Equal(3, after[KeyA].Refs, "the moved reference counts in its new cell");
        Assert.Equal(0, after[KeyB].Refs, "and no longer in the old one");
        Assert.True(after[KeyA].Plugins.ContainsKey("Town.esp"), "the mover is a contributor of the new cell");
        Assert.True(before[KeyA].Plugins["Skyrim.esm"] != after[KeyA].Plugins["Skyrim.esm"], "the base's part follows (StatB is placed there now)");

        // fields that cannot move ground: ownership on a reference, distant LOD on a base, change nothing
        var own = Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5), In(-3), extra: Sub("XOWN", BitConverter.GetBytes(Npc))), aChildren: []));
        var lod = Plugin(["Skyrim.esm"], Grup(L("STAT"), 0, Base("STAT", StatB, @"Arch\b.nif", flags: 0x8000)));
        var quiet = ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Owner.esp", own), ("Lod.esp", lod)));
        Assert.True(before.Values.All(x => quiet[x.Key].Stamp == x.Stamp), "ownership and a LOD flag change no stamp");
        Assert.True(quiet[KeyB].Plugins.ContainsKey("Owner.esp") && quiet[KeyB].Plugins.ContainsKey("Lod.esp"), "both are still listed as contributors");

        // a base's new model in a later plugin changes every cell that places it, and names that plugin
        var remodel = Plugin(["Skyrim.esm"], Grup(L("STAT"), 0, Base("STAT", StatA, @"Arch\a_new.nif")));
        var re = ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Remodel.esp", remodel)));
        Assert.True(re[KeyA].Stamp != before[KeyA].Stamp && re[KeyA].Plugins.ContainsKey("Remodel.esp"), "4,-3 places StatA");
        Assert.Equal(before[KeyB].Stamp, re[KeyB].Stamp, "5,-3 does not");
        // a bigger collision bound (OBND) changes it too
        var bigger = Plugin(["Skyrim.esm"], Grup(L("STAT"), 0, Base("STAT", StatA, @"Arch\a.nif", obnd: 9)));
        Assert.True(ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Bigger.esp", bigger)))[KeyA].Stamp != before[KeyA].Stamp, "OBND");
    }

    [Test]
    public static void Stamps_depend_on_winners_not_on_where_an_unrelated_plugin_loads()
    {
        var town = Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5) + 10, In(-3)), aChildren: []));
        var empty = Plugin(["Skyrim.esm"], Grup(L("NPC_"), 0, Rec("NPC_", 0, 0x01000800, Sub("EDID", Z("Other")))));
        var one = ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Empty.esp", empty), ("Town.esp", town)));
        var two = ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Town.esp", town), ("Empty.esp", empty)));
        Assert.True(one.Values.All(c => two[c.Key].Stamp == c.Stamp), "owners are named, not numbered");
        // a deleted override (no position of its own) stays in the cell its last version was in
        var del = Plugin(["Skyrim.esm"], Worlds(bChildren: Rec("REFR", 0x20, 0x301, []), aChildren: []));
        var d = ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Del.esp", del)));
        Assert.True(d[KeyB].Plugins.ContainsKey("Del.esp") && d[KeyB].Refs == 0, "the deletion is in 5,-3, and no longer counted as a reference");
    }

    [Test]
    public static void A_model_file_change_touches_the_cells_that_use_it()
    {
        var before = ByKey(Build(null, ("Skyrim.esm", Skyrim())));
        ModelSource Loose(string p) => p == "meshes/arch/a.nif" ? new("loose:Better Arches", 42) : Models(p);
        var after = ByKey(Build(Loose, ("Skyrim.esm", Skyrim())));
        Assert.True(after[KeyA].Stamp != before[KeyA].Stamp, "4,-3 uses a.nif");
        Assert.True(after[KeyA].Files.ContainsKey("loose:Better Arches"), "the loose file's mod is a contributor");
        Assert.Equal(before[KeyB].Stamp, after[KeyB].Stamp, "5,-3 does not use it");
        Assert.Equal(before[KeyA].Plugins["Skyrim.esm"], after[KeyA].Plugins["Skyrim.esm"], "the plugin's part is unchanged");
    }

    [Test]
    public static void The_cache_reads_again_only_a_changed_plugin()
    {
        var dir = Directory.CreateTempSubdirectory("concord-navstamp-cache-").FullName;
        try
        {
            var sky = Path.Combine(dir, "Skyrim.esm");
            var town = Path.Combine(dir, "Town.esp");
            File.WriteAllBytes(sky, Skyrim());
            File.WriteAllBytes(town, Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5) + 10, In(-3)), aChildren: [])));
            var order = new List<(string, string)> { ("Skyrim.esm", sky), ("Town.esp", town) };
            var cache = Path.Combine(dir, "cache");
            var first = NavStamp.Build(order, Models, cache);
            Assert.Equal(2, first.PluginsRead, "a first run reads both");
            var second = NavStamp.Build(order, Models, cache);
            Assert.Equal(0, second.PluginsRead, "nothing changed: nothing read");
            Assert.Equal(2, second.PluginsReused, "both from the cache");
            Assert.True(first.Cells.Zip(second.Cells).All(x => x.First.Key == x.Second.Key && x.First.Stamp == x.Second.Stamp), "the cache gives the same stamps");

            File.WriteAllBytes(town, Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5) + 900, In(-3)), aChildren: [])));
            File.SetLastWriteTimeUtc(town, DateTime.UtcNow.AddMinutes(1));
            var third = NavStamp.Build(order, Models, cache);
            Assert.Equal(1, third.PluginsRead, "only the changed plugin is read");
            Assert.Equal(1, third.PluginsReused, "the master from the cache");
            var changed = NavStamp.Changed(second.Cells.ToDictionary(c => c.Key, c => c.Stamp), third);
            Assert.Equal(KeyB, string.Join(",", changed), "the one cell the edit is in");

            // a damaged cache file is read again from the plugin
            File.WriteAllText(NavCellDigest.CacheFile(cache, "Skyrim.esm"), "junk");
            var fourth = NavStamp.Build(order, Models, cache);
            Assert.Equal(1, fourth.PluginsRead, "the damaged one read again");
            Assert.True(third.Cells.Zip(fourth.Cells).All(x => x.First.Stamp == x.Second.Stamp), "same stamps");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_file_and_the_sidecar_round_trip_and_status_names_the_mods()
    {
        var dir = Directory.CreateTempSubdirectory("concord-navstamp-file-").FullName;
        try
        {
            var baked = Build(null, ("Skyrim.esm", Skyrim()));
            var file = Path.Combine(dir, "navmesh-cells.json");
            NavStamp.Write(file, new NavStamp.Header("2026-12-22T10:00:00", "Test", ["Skyrim.esm"], [], [], null, null), baked);
            var (stamps, taken) = NavStamp.ReadStamps(file);
            Assert.Equal("2026-12-22T10:00:00", taken, "taken");
            Assert.True(baked.Cells.All(c => stamps[c.Key] == c.Stamp), "the file holds each cell's stamp");
            var j = JsonNode.Parse(File.ReadAllText(file))!;
            Assert.Equal(NavStamp.Format, j["format"]!.GetValue<string>(), "the format");
            var a = j["cells"]!.AsArray().First(c => c!["key"]!.GetValue<string>() == KeyA)!;
            Assert.Equal("Tamriel", a["world"]!.GetValue<string>(), "world");
            Assert.True(a["plugins"]!["Skyrim.esm"] != null && a["files"]!["Skyrim - Meshes0.bsa"] != null, "parts by name");

            // the sidecar: the baked cells plus one the list will no longer have
            var sidecar = Path.Combine(dir, "NavPatch.navstamp.json");
            var gone = new CellStamp { Key = "x:00003c:skyrim.esm:99,99", World = "Tamriel", X = 99, Y = 99, Stamp = "0000000000000001" };
            NavStamp.WriteSidecar(sidecar, "NavPatch.esp", "2026-12-22T10:00:00", [.. baked.Cells, gone]);
            string ModOf(string who) => who == "Town.esp" ? "Town Mod" : who == "Skyrim.esm" ? "the base game" : who;

            var same = NavStamp.Compare("NavPatch.esp", "Nav Patch", sidecar, ByKey(baked), ModOf);
            Assert.Equal(0, same.Changed, "nothing changed");
            Assert.Equal(1, same.Gone, "the cell that is gone");
            Assert.Equal(4, same.Cells, "four cells baked");

            var town = Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5) + 10, In(-3)), aChildren: []));
            var now = Build(null, ("Skyrim.esm", Skyrim()), ("Town.esp", town));
            var s = NavStamp.Compare("NavPatch.esp", "Nav Patch", sidecar, ByKey(now), ModOf);
            Assert.Equal(1, s.Changed, "5,-3 changed");
            Assert.Equal(2, s.OutOfDate, "and one is gone");
            Assert.Equal("Town Mod", s.By.Single().Mod, "the mod that changed it, by its MO2 name");
            Assert.Equal(KeyB, s.Rows.Single(r => r.State == "changed").Key, "the cell");
            var say = NavStamp.Say(s);
            Assert.Contains("your navmesh patch NavPatch.esp is out of date for 2 cells (Town Mod changed 1)", say, "plain words: " + say);
            Assert.Contains("1 cell is gone", say, "the gone cell");

            // up to date (a sidecar of exactly today's cells)
            NavStamp.WriteSidecar(sidecar, "NavPatch.esp", "2026-12-22T11:00:00", now.Cells);
            var ok = NavStamp.Compare("NavPatch.esp", null, sidecar, ByKey(now), ModOf);
            Assert.Equal(0, ok.OutOfDate, "up to date");
            Assert.Contains("is up to date (3 cells)", NavStamp.Say(ok), "says so");

            // a sidecar that is not one
            File.WriteAllText(sidecar, """{"format":"something else"}""");
            Assert.Contains("not a concord-navstamp/1 sidecar", NavStamp.Compare("NavPatch.esp", null, sidecar, ByKey(now), ModOf).Error ?? "", "named");
            File.WriteAllText(sidecar, "{");
            Assert.Contains("could not be read", NavStamp.Compare("NavPatch.esp", null, sidecar, ByKey(now), ModOf).Error ?? "", "named");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Status_names_the_mod_whose_file_changed_not_the_master_it_overrode()
    {
        var dir = Directory.CreateTempSubdirectory("concord-navstamp-who-").FullName;
        try
        {
            // baked with Town.esp already in the list; its update also takes over the 4,-3 reference of Skyrim.esm, so the
            // base game's part of 4,-3 changes too (it lost a record) although Skyrim.esm is the same file
            var v1 = Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5) + 10, In(-3)), aChildren: []));
            var v2 = Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5) + 10, In(-3)),
                aChildren: Ref("REFR", 0x203, StatA, In(4) + 900, In(-3) + 50)));
            var baked = Build(null, ("Skyrim.esm", Skyrim()), ("Town.esp", v1));
            var then = new Dictionary<string, string> { ["Skyrim.esm"] = "aaaa", ["Town.esp"] = "bbbb" };
            var sidecar = Path.Combine(dir, "NavPatch.navstamp.json");
            NavStamp.WriteSidecar(sidecar, "NavPatch.esp", "2026-12-22T10:00:00", baked.Cells, then);
            var now = ByKey(Build(null, ("Skyrim.esm", Skyrim()), ("Town.esp", v2)));
            Assert.True(now[KeyA].Plugins["Skyrim.esm"] != baked.Cells.Single(c => c.Key == KeyA).Plugins["Skyrim.esm"], "the master's part moved");
            string ModOf(string who) => who == "Town.esp" ? "Town Mod" : "the base game";
            var s = NavStamp.Compare("NavPatch.esp", null, sidecar, now, ModOf, new Dictionary<string, string> { ["Skyrim.esm"] = "aaaa", ["Town.esp"] = "cccc" });
            Assert.Equal("Town Mod", string.Join(",", s.By.Select(b => b.Mod)), "only the mod whose file changed");
            // without the sidecar's inputs every changed part is named (the safe fallback)
            NavStamp.WriteSidecar(sidecar, "NavPatch.esp", "2026-12-22T10:00:00", baked.Cells);
            var all = NavStamp.Compare("NavPatch.esp", null, sidecar, now, ModOf, new Dictionary<string, string>());
            Assert.Equal("Town Mod,the base game", string.Join(",", all.By.Select(b => b.Mod).Order(StringComparer.Ordinal)), "both, without fingerprints");
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>A sandbox list: Skyrim.esm in the game's Data, Town.esp in its own mod, NavPatch.esp (a generated patch whose
    /// sidecar is written from the first stamps) in another.</summary>
    private static Sandbox NavList()
    {
        var sb = new Sandbox(new Dictionary<string, string> { ["mods/Town Mod/readme.txt"] = "town", ["mods/Nav Patch/readme.txt"] = "patch" });
        File.WriteAllBytes(Path.Combine(sb.Root, "game", "Data", "Skyrim.esm"), Skyrim());
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Town Mod", "Town.esp"),
            Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5) + 10, In(-3)), aChildren: [])));
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Nav Patch", "NavPatch.esp"),
            Plugin(["Skyrim.esm"], Worlds(aChildren: Rec("NAVM", 0, 0x202, Sub("NVNM", new byte[40])), bChildren: [])));
        sb.Write("profiles/Test/plugins.txt", "*Town.esp\n*NavPatch.esp\n");
        sb.Write("profiles/Test/loadorder.txt", "Skyrim.esm\nTown.esp\nNavPatch.esp\n");
        return sb;
    }

    [Test]
    public static void Cli_cells_then_status_finds_the_out_of_date_patch()
    {
        using var sb = NavList();
        var (code, text) = sb.Run("navmesh", "cells");
        Assert.Equal(0, code, "navmesh cells: " + text);
        Assert.Contains("3 cells (2 exterior in 1 worldspaces, 1 interior) from 3 plugins", text, "the summary");
        var file = sb.State("navmesh-cells.json");
        var j = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal(3, j["cells"]!.AsArray().Count, "three cells");
        Assert.True(j["cells"]!.AsArray().Any(c => c!["plugins"]!["NavPatch.esp"] != null), "without a sidecar the patch is an input like any plugin");

        // the generator bakes and installs the sidecar next to its patch: from now on the patch is no input
        var (cold, _) = sb.Run("navmesh", "cells", "--exclude", "NavPatch.esp");
        Assert.Equal(0, cold, "cells without the patch");
        var cells = JsonNode.Parse(File.ReadAllText(file))!["cells"]!.AsArray();
        var side = new JsonObject { ["format"] = NavStamp.SidecarFormat, ["plugin"] = "NavPatch.esp", ["baked"] = "2026-12-22T12:00:00" };
        var sc = new JsonObject();
        foreach (var c in cells) { var o = c!.DeepClone().AsObject(); var k = o["key"]!.GetValue<string>(); o.Remove("key"); sc[k] = o; }
        side["cells"] = sc;
        side["inputs"] = JsonNode.Parse(File.ReadAllText(file))!["inputs"]!.DeepClone();
        File.WriteAllText(Path.Combine(sb.Root, "mods", "Nav Patch", "NavPatch.navstamp.json"), side.ToJsonString());

        (code, text) = sb.Run("navmesh", "status");
        Assert.Equal(0, code, "up to date: " + text);
        Assert.Contains("navmesh patch NavPatch.esp is up to date (3 cells)", text, "says so");
        var excluded = JsonNode.Parse(File.ReadAllText(file))!["excluded"]!.AsArray();
        Assert.Equal("NavPatch.esp", excluded.Single()!["plugin"]!.GetValue<string>(), "the patch with a sidecar is left out of the stamps");

        // Town Mod is updated: its reference moves
        var town = Path.Combine(sb.Root, "mods", "Town Mod", "Town.esp");
        File.WriteAllBytes(town, Plugin(["Skyrim.esm"], Worlds(bChildren: Ref("REFR", 0x301, StatB, In(5) + 700, In(-3)), aChildren: [])));
        File.SetLastWriteTimeUtc(town, DateTime.UtcNow.AddMinutes(2));
        (code, text) = sb.Run("navmesh", "status");
        Assert.Equal(1, code, "out of date: exit 1 (" + text + ")");
        Assert.Contains("your navmesh patch NavPatch.esp is out of date for 1 cell (Town Mod changed 1)", text, "plain words with the mod");
        var st = JsonNode.Parse(File.ReadAllText(sb.State(Path.Combine("navmesh", "patch-status.json"))))!;
        Assert.Equal(1, st["out_of_date"]!.GetValue<int>(), "the note");
        Assert.Equal("Nav Patch", st["patches"]![0]!["mod"]!.GetValue<string>(), "the patch's mod");
        Assert.Equal(KeyB, st["patches"]![0]!["rows"]![0]!["key"]!.GetValue<string>(), "the cell");

        // --json: the note's shape on stdout alone
        var (jc, jout, _) = sb.RunSplit("navmesh", "status", "--json");
        Assert.Equal(1, jc, "json exit");
        Assert.Equal(NavStamp.StatusFormat, JsonNode.Parse(jout)!["format"]!.GetValue<string>(), "json on stdout");
        var (cc, cout, _) = sb.RunSplit("navmesh", "cells", "--json");
        Assert.Equal(0, cc, "cells --json");
        Assert.Equal(0, JsonNode.Parse(cout)!["plugins_read"]!.GetValue<int>(), "nothing read again: every plugin from the cache");

        // the health plan says it in plain words
        var ws = Concord.Core.Work.Workspace.Open(sb.Ws);
        var plan = HealthFixes.Build(ws, DateTime.Now);
        var a = plan.Actions.Single(x => x.Id == "navmesh-patch-stale");
        Assert.Equal("Your navmesh patch is out of date for 1 cell", a.Title, "the title");
        Assert.Contains("Town Mod changed 1", a.Why, "who");
        Assert.Equal("concord navmesh status", a.Command, "the command");
        Assert.True(a.Runs.All(r => !HealthFixes.IsWrite(r)), "only a read runs");
        Assert.Equal("fresh", plan.Sources.Single(s => s.Name == "navmesh-patch").State, "a source");
    }

    [Test]
    public static void Mcp_lists_the_navmesh_actions_in_the_scan_group()
    {
        var g = McpServer.Grouped["concord_scan"];
        Assert.True(g.Actions.Any(x => x.Name == "navmesh cells") && g.Actions.Any(x => x.Name == "navmesh status"), "both actions");
        Assert.Contains("navmesh: stamps for the navmesh generator", g.Listed.Description, "the one line");
        var t = McpServer.Tools.First(x => x.Name == "concord_navmesh");
        Assert.Equal("navmesh cells --force", string.Join(" ", t.Args(new JsonObject { ["action"] = "cells", ["force"] = true })), "CLI words");
        Assert.Equal("navmesh status", string.Join(" ", t.Args(new JsonObject { ["action"] = "status" })), "status");
        Assert.True(McpAnnotations.For("concord_navmesh")["readOnlyHint"]!.GetValue<bool>(), "read only");
    }
}
