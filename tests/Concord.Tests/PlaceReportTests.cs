using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Vfs;
using Concord.Core.Verify;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>"What changed this place?": who changes a cell, who wins, what is lost, and edges of the ground that do not meet.
/// Small plugins built byte by byte in a temp folder.</summary>
public static class PlaceReportTests
{
    private const uint Tamriel = 0x3C, Here = 0x1000, East = 0x1001, Rock = 0x2000, Lamp = 0x2001, Den = 0x3000, HereLand = 0x4000, EastLand = 0x4001,
        Stone = 0x5000, StoneTwo = 0x5001, FarStone = 0x5002, Light = 0x5003, DenStone = 0x5004, Path1 = 0x6000, Hold = 0x7000, MarkerRef = 0x7001;
    private const uint Deleted = 0x20, Off = 0x800;

    private sealed class Bench : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("concord-place-").FullName;
        public string? Cache;
        private readonly List<string> _names = [];
        private readonly List<PlaceIndex> _open = [];

        public Bench Add(string name, Action<EspBuilder> fill)
        {
            var b = new EspBuilder();
            fill(b);
            b.Save(Dir, name);
            if (!_names.Contains(name)) _names.Add(name);
            return this;
        }

        public Bench Mod(string name, Action<EspBuilder> fill) => Add(name, b => { b.Master("Skyrim.esm"); fill(b); });

        public PlaceIndex Index()
        {
            var i = new PlaceIndex([.. _names.Select(n => new ClashIndex.Active(n, n == "Skyrim.esm" ? VirtualData.GameLayer : Path.GetFileNameWithoutExtension(n), Path.Combine(Dir, n)))], Cache);
            _open.Add(i);
            return i;
        }

        public PlaceReport Report() => new(Index());
        public PlaceAnswer Ask(string asked, string? world = null) => Report().Ask(asked, world);

        public void Dispose()
        {
            foreach (var i in _open) i.Dispose();
            Directory.Delete(Dir, true);
        }
    }

    // ------------------------------------------------------------ records

    private static byte[] Cell(uint id, int x, int y, string edid = "", string name = "", uint location = 0, byte hide = 0, params byte[][] more) =>
        Record("CELL", id, Cat([edid.Length > 0 ? Sub("EDID", Z(edid)) : [], name.Length > 0 ? Sub("FULL", Z(name)) : [], Sub("DATA", [2, 0]),
            Sub("XCLC", [.. U32((uint)x, (uint)y), hide, 0, 0, 0]), location != 0 ? Sub("XLCN", U32(location)) : [], .. more]));

    private static byte[] InsideCell(uint id, string edid, string name, params byte[][] more) =>
        Record("CELL", id, InsideBody(edid, name, more));

    private static byte[] InsideBody(string edid, string name, params byte[][] more) =>
        Cat([Sub("EDID", Z(edid)), Sub("FULL", Z(name)), Sub("DATA", [1, 0]), .. more]);

    private static byte[] Refr(uint id, uint of, float x, float y, float z = 0, uint flags = 0, params byte[][] more) =>
        Record("REFR", id, Cat([Sub("NAME", U32(of)), .. more, Sub("DATA", F32(x, y, z, 0, 0, 0))]), flags);

    private static byte[] Navm(uint id, byte what) => Record("NAVM", id, Sub("NVNM", [12, 0, 0, 0, what, 0, 0, 0]));

    /// <summary>Flat ground at that height (a multiple of 8), with bump added on the whole east column.</summary>
    private static byte[] Land(uint id, int height, int bump = 0, byte colour = 0)
    {
        var d = new byte[4 + 33 * 33 + 3];
        BitConverter.GetBytes(height / 8f).CopyTo(d, 0);
        for (var r = 0; r < 33; r++) d[4 + r * 33 + 32] = (byte)(sbyte)(bump / 8);
        return Record("LAND", id, Cat(Sub("DATA", U32(1)), Sub("VHGT", d), colour != 0 ? Sub("VCLR", [.. Enumerable.Repeat(colour, 33 * 33 * 3)]) : []));
    }

    /// <summary>The world with its cells; kids: a cell and what stands in it. far: kept with the world.</summary>
    private static void World(EspBuilder b, byte[]? far, params (byte[] Cell, byte[][] Kids)[] cells)
    {
        uint IdOf(byte[] record) => BitConverter.ToUInt32(record, 12);
        var kept = Record("CELL", 0xD74, Cat(Sub("DATA", [2, 0]), Sub("XCLC", new byte[12])), 0x400);
        b.Top("WRLD", Record("WRLD", Tamriel, Cat(Sub("EDID", Z("Tamriel")), Sub("FULL", Z("Skyrim")))), Group(Tamriel, 1,
            Cat(far == null ? [] : Cat(kept, Group(0xD74, 6, Group(0xD74, 8, far)))),
            Group(0, 4, Group(0, 5, [.. cells.SelectMany(c => new[] { c.Cell, c.Kids.Length == 0 ? [] : Group(IdOf(c.Cell), 6, Group(IdOf(c.Cell), 9, c.Kids)) })]))));
    }

    private static byte[] HereCell(params byte[][] more) => Cell(Here, 5, -3, "FarmExterior", "Old Farm", Hold, 0, more);
    private static byte[] EastCell(byte hide = 0) => Cell(East, 6, -3, hide: hide);
    /// <summary>A spot inside cell 5, -3.</summary>
    private const float X = 5 * 4096 + 100, Y = -3 * 4096 + 100;

    /// <summary>The game: two cells side by side, a den, things standing about.</summary>
    private static Bench Game()
    {
        var b = new Bench();
        b.Add("Skyrim.esm", e =>
        {
            e.Top("STAT", Record("STAT", Rock, Cat(Sub("EDID", Z("RockCliff01")), Sub("OBND", new byte[12]))));
            e.Top("LIGH", Record("LIGH", Lamp, Cat(Sub("EDID", Z("TorchLight")), Sub("DATA", new byte[48]))));
            e.Top("LCTN", Record("LCTN", Hold, Cat(Sub("EDID", Z("FarmLocation")), Sub("FULL", Z("Old Farm Lands")))));
            e.Interior(Den, InsideBody("WolfDen01", "Wolf Den"), Refr(DenStone, Rock, 10, 20));
            World(e, Refr(FarStone, Rock, X, Y), (HereCell(), [Land(HereLand, 800), Refr(Stone, Rock, X, Y), Refr(StoneTwo, Rock, X + 9, Y), Refr(Light, Lamp, X, Y + 9), Navm(Path1, 1)]),
                (EastCell(), [Land(EastLand, 800)]));
        });
        return b;
    }

    private static PlaceKind Kind(PlaceAnswer a, string kind) => a.Kinds.Single(k => k.Kind == kind);
    private static PlaceRow Row(PlaceAnswer a, string kind, string plugin) => Kind(a, kind).Rows.Single(r => r.Plugin == plugin);

    // ------------------------------------------------------------ who wins

    [Test]
    public static void Place_no_mod_changes_it()
    {
        using var b = Game();
        var a = b.Ask("5, -3");
        Assert.Equal("Old Farm", a.Place!.Name, "name");
        Assert.Equal("001000:Skyrim.esm", a.Place.Id, "id");
        Assert.Equal("Skyrim", a.Place.World, "world");
        Assert.Equal("Old Farm Lands", a.Place.Location, "location");
        Assert.Equal("No mod changes this place. It is as the game made it.", a.Say, "say");
        Assert.Equal("land,objects,navmesh,light", string.Join(',', a.Kinds.Select(k => k.Kind)), "kinds");
        Assert.Equal(0, a.Kinds.Sum(k => k.Rows.Count), "rows");
        Assert.Equal("The ground has the game's own shape.", Kind(a, "land").Say, "land");
        Assert.Equal(0, a.Tears.Count, "tears");
        Assert.True(a.NotChecked.Count >= 3, "says what it did not check");
    }

    /// <summary>A plugin that is cut off may change the place too: "Nothing is lost" does not stand alone then.</summary>
    [Test]
    public static void Place_says_when_a_plugin_could_not_be_read()
    {
        using var b = Game();
        b.Mod("Broken.esp", e => World(e, null, (HereCell(), [Land(HereLand, 880)])));
        var file = Path.Combine(b.Dir, "Broken.esp");
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..^700]);
        Assert.Equal("No mod that Concord could read changes this place. 1 plugin could not be read in full.", b.Ask("5, -3").Say, "alone");
        b.Mod("Roads.esp", e => World(e, null, (HereCell(), [Land(HereLand, 960)])));
        var say = b.Ask("5, -3").Say;
        Assert.True(say.StartsWith("1 plugin changes this place. Nothing is lost.") && say.EndsWith("1 plugin could not be read in full, so more may be lost."), say);
    }

    [Test]
    public static void Place_two_mods_on_one_ground_the_last_wins_and_the_other_is_lost()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 880)])));
        b.Mod("Roads.esp", e => World(e, null, (HereCell(), [Land(HereLand, 960)])));
        b.Mod("Copy.esp", e => World(e, null, (HereCell(), [])));
        var a = b.Ask("5 -3");
        Assert.Equal("Roads shapes the ground here. Hills had another shape; it is lost.", Kind(a, "land").Say, "land");
        Assert.Equal(PlaceRow.Lost, Row(a, "land", "Hills.esp").Result, "hills");
        Assert.Equal("Roads.esp", Row(a, "land", "Hills.esp").Items.Single().By, "by");
        Assert.Equal(PlaceRow.Used, Row(a, "land", "Roads.esp").Result, "roads");
        Assert.True(Row(a, "land", "Roads.esp").Say.Contains("1,089 of 1,089 points moved, up to 2.3 m"), Row(a, "land", "Roads.esp").Say);
        Assert.Equal("Hills.esp", a.Swaps.Single().Plugin, "swap");
        Assert.True(a.Say.StartsWith("2 plugins change this place. 1 loses some or all of it"), a.Say);
        Assert.Equal(PlaceRow.Same, Row(a, "light", "Copy.esp").Result, "a copy of the cell changes nothing");
    }

    [Test]
    public static void Place_many_lost_grounds_are_said_in_one_sentence()
    {
        using var b = Game();
        for (var i = 0; i < 6; i++)
        {
            var at = i;
            b.Mod($"Hill{i}.esp", e => World(e, null, (HereCell(), [Land(HereLand, 880 + 40 * at)])));
        }
        var a = b.Ask("5,-3");
        Assert.Equal("Hill5 shapes the ground here. 5 others had another shape; theirs is lost: Hill0, Hill1, Hill2 and 2 more.", Kind(a, "land").Say, "land");
    }

    [Test]
    public static void Place_a_copy_of_the_games_ground_loaded_last_hides_a_mods_ground()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 880, colour: 9)])));
        b.Mod("Houses.esp", e => World(e, null, (HereCell(), [Land(HereLand, 800)])));
        var a = b.Ask("Old Farm");
        Assert.Equal("The ground has the game's own shape, because Houses loads last and holds it. Hills had another shape; it is lost.", Kind(a, "land").Say, "land");
        Assert.Equal(PlaceRow.Hides, Row(a, "land", "Houses.esp").Result, "houses");
        Assert.Equal("ground shape,ground colour", string.Join(',', Row(a, "land", "Hills.esp").Items.Select(i => i.Name)), "both are lost");
    }

    [Test]
    public static void Place_a_patch_made_on_another_mod_is_measured_against_that_mod()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 880), Refr(Stone, Rock, X + 50, Y)])));
        b.Mod("Patch.esp", e => { e.Master("Hills.esp"); World(e, null, (HereCell(), [Land(HereLand, 880), Refr(Stone, Rock, X + 50, Y, 7)])); });
        var a = b.Ask("5,-3");
        Assert.Equal("Hills shapes the ground here. Patch loads last and holds the same shape.", Kind(a, "land").Say, "land");
        Assert.Equal(PlaceRow.Used, Row(a, "land", "Hills.esp").Result, "hills");
        Assert.Equal(PlaceRow.Same, Row(a, "land", "Patch.esp").Result, "patch holds a copy");
        Assert.Equal("moved", Row(a, "objects", "Patch.esp").Items.Single().What, "patch moved the stone");
    }

    // ------------------------------------------------------------ edges

    [Test]
    public static void Place_an_edge_that_does_not_meet_is_named()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 800, bump: 88)])));
        var a = b.Ask("5,-3");
        var t = a.Tears.Single();
        Assert.Equal(("east", 6, -3, 33, 88, false), (t.Side, t.X, t.Y, t.Points, t.Units, t.InGame), "tear");
        Assert.Equal("The east edge does not meet cell 6, -3: up to 1.3 m apart at 33 of 33 points. Hills shapes this side, the game the other.", t.Say, "say");
        Assert.True(a.Say.EndsWith("The ground does not meet the next cell on 1 side."), a.Say);
        var other = b.Ask("6,-3").Tears.Single();
        Assert.Equal(("west", 5, -3), (other.Side, other.X, other.Y), "seen from the other side");
        Assert.Equal("The west edge does not meet cell 5, -3: up to 1.3 m apart at 33 of 33 points. The game shapes this side, Hills the other.", other.Say, "say from there");
    }

    [Test]
    public static void Place_edges_that_meet_make_no_tear()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 800, bump: 88)]), (EastCell(), [Land(EastLand, 888)])));
        b.Mod("Small.esp", e => World(e, null, (HereCell(), [Land(HereLand, 800, bump: 80)])));
        Assert.Equal(0, b.Ask("5,-3").Tears.Count, "one step of 8 units is rounding, not a gap");
        Assert.Equal(0, b.Ask("6,-3").Tears.Count, "the next cell");
    }

    [Test]
    public static void Place_ground_that_is_not_drawn_makes_no_tear()
    {
        using var b = Game();
        // both east quarters of the ground are hidden: south-east 2, north-east 8
        b.Mod("Hills.esp", e => World(e, null, (Cell(Here, 5, -3, "FarmExterior", "Old Farm", Hold, 2 | 8), [Land(HereLand, 800, bump: 88)])));
        Assert.Equal(0, b.Ask("5,-3").Tears.Count, "hidden");
        b.Mod("Hills.esp", e => World(e, null, (Cell(Here, 5, -3, "FarmExterior", "Old Farm", Hold, 2), [Land(HereLand, 800, bump: 88)])));
        Assert.Equal(17, b.Ask("5,-3").Tears.Single().Points, "the north half is drawn");
    }

    [Test]
    public static void Place_a_gap_the_game_has_itself_is_not_blamed_on_a_mod()
    {
        using var b = new Bench();
        b.Add("Skyrim.esm", e => World(e, null, (HereCell(), [Land(HereLand, 800)]), (EastCell(), [Land(EastLand, 1200)])));
        var a = b.Ask("5,-3");
        Assert.True(a.Tears.Single().InGame, "in the game");
        Assert.True(a.Tears[0].Say.EndsWith("The game's own files have this gap too."), a.Tears[0].Say);
        Assert.Equal("No mod changes this place. It is as the game made it.", a.Say, "not in the sentence");
    }

    [Test]
    public static void Place_says_whether_the_lost_ground_would_fit()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 800, bump: 88)])));
        b.Mod("Inner.esp", e => World(e, null, (HereCell(), [Land(HereLand, 800, bump: 8)])));
        b.Mod("Last.esp", e => World(e, null, (HereCell(), [Land(HereLand, 800)])));
        var a = b.Ask("5,-3");
        Assert.Equal("Hills.esp False 1,Inner.esp True 0", string.Join(',', a.Swaps.Select(s => $"{s.Plugin} {s.Fits} {s.NewTears}")), "swaps");
        var all = b.Report().Survey();
        Assert.Equal((2, 1, 0, 0, 1, 2, 1), (all.Cells, all.TouchedByMods, all.ShapedByMods, all.Gaps, all.CellsWithALostShape, all.LostShapes, all.WouldFit), "survey");
    }

    // ------------------------------------------------------------ objects, navmesh, light

    [Test]
    public static void Place_a_deleted_object_and_what_it_takes_from_another_mod()
    {
        using var b = Game();
        b.Mod("Mover.esp", e => World(e, null, (HereCell(), [Refr(Stone, Rock, X + 40, Y), Refr(StoneTwo, Rock, X + 60, Y)])));
        b.Mod("Clear.esp", e => World(e, null, (HereCell(), [Record("REFR", Stone, [], Deleted)])));
        b.Mod("Quiet.esp", e => World(e, null, (HereCell(), [Refr(Light, Lamp, X, Y + 9, 0, Off)])));
        var a = b.Ask("5,-3");
        var gone = Row(a, "objects", "Clear.esp");
        Assert.Equal((PlaceRow.Used, "deleted", "RockCliff01", "005000:Skyrim.esm"), (gone.Result, gone.Items.Single().What, gone.Items[0].Name, gone.Items[0].Id), "deleted");
        var moved = Row(a, "objects", "Mover.esp");
        Assert.Equal(PlaceRow.Partly, moved.Result, "one lost, one used");
        Assert.Equal("005000:Skyrim.esm moved False Clear.esp,005001:Skyrim.esm moved True ", string.Join(',', moved.Items.Select(i => $"{i.Id} {i.What} {i.Used} {i.By}")), "lost first");
        Assert.True(moved.Say.Contains("Lost: 1 moved; Clear is used."), moved.Say);
        b.Mod("Other.esp", e => World(e, null, (HereCell(), [Refr(StoneTwo, Rock, X + 80, Y)])));
        moved = Row(b.Ask("5,-3"), "objects", "Mover.esp");
        Assert.True(moved.Say.Contains("Lost: 2 moved; Clear and Other are used."), moved.Say);
        Assert.Equal("switched off", Row(a, "light", "Quiet.esp").Items.Single().What, "a lamp counts as light");
        Assert.False(Kind(a, "objects").Rows.Any(r => r.Plugin == "Quiet.esp"), "and not as an object");
    }

    [Test]
    public static void Place_the_spot_of_an_object_that_is_not_there_is_no_loss()
    {
        using var b = Game();
        b.Mod("First.esp", e => World(e, null, (HereCell(), [Refr(Stone, Rock, X + 40, Y, 0, Off), Refr(StoneTwo, Lamp, X + 40, Y)])));
        b.Mod("Second.esp", e => World(e, null, (HereCell(), [Refr(Stone, Rock, X + 90, Y, 0, Off), Refr(StoneTwo, Lamp, X + 90, Y)])));
        var a = b.Ask("5,-3");
        Assert.Equal("In the game: 1 switched off.", Row(a, "objects", "First.esp").Say, "off in both: where it was put does not matter");
        var light = Row(a, "light", "First.esp").Items.Single();
        Assert.Equal(("moved", false, "Second.esp"), (light.What, light.Used, light.By), "the new object is used, only its spot is lost");
    }

    [Test]
    public static void Place_new_objects_and_ones_kept_with_the_world()
    {
        using var b = Game();
        b.Mod("Camp.esp", e => World(e, Cat(Refr(0x01000800, Rock, X, Y), Refr(FarStone, Rock, X + 5, Y), Refr(0x01000801, Rock, X + 4096, Y)), (HereCell(), [Refr(0x01000802, Rock, X, Y)])));
        var row = Row(b.Ask("5,-3"), "objects", "Camp.esp");
        Assert.Equal("In the game: 2 added, 1 moved.", row.Say, "the one of the next cell is not here");
        Assert.True(row.Items.Any(i => i.Id == "000802:Camp.esp" && i.What == "added"), "ids");
        Assert.Equal("In the game: 1 added.", Row(b.Ask("6,-3"), "objects", "Camp.esp").Say, "next cell");
    }

    [Test]
    public static void Place_navmesh_and_light_of_the_cell()
    {
        using var b = Game();
        b.Mod("Walk.esp", e => World(e, null, (HereCell(), [Navm(Path1, 2)])));
        b.Mod("Water.esp", e => World(e, null, (HereCell(Sub("XCLW", F32(500))), [Navm(Path1, 1)])));
        var a = b.Ask("5,-3");
        Assert.Equal((PlaceRow.Lost, PlaceRow.Hides), (Row(a, "navmesh", "Walk.esp").Result, Row(a, "navmesh", "Water.esp").Result), "navmesh");
        Assert.Equal(PlaceRow.Used, Row(a, "light", "Water.esp").Result, "water height");
        Assert.Equal("this cell", Row(a, "light", "Water.esp").Items.Single().Name, "of the cell");
    }

    [Test]
    public static void Place_an_interior_has_no_ground()
    {
        using var b = Game();
        b.Mod("Den.esp", e => e.Interior(Den, InsideBody("WolfDen01", "Wolf Den"), Refr(DenStone, Rock, 99, 20), Refr(0x01000900, Rock, 1, 1)));
        var a = b.Ask("wolf den");
        Assert.Equal(("Wolf Den", null, (int?)null), (a.Place!.Name, a.Place.World, a.Place.X), "place");
        Assert.Equal("objects,navmesh,light", string.Join(',', a.Kinds.Select(k => k.Kind)), "no land");
        Assert.Equal("In the game: 1 added, 1 moved.", Row(a, "objects", "Den.esp").Say, "objects");
        Assert.Equal("Wolf Den", b.Ask("WolfDen01").Place?.Name, "by editor id");
        Assert.Equal("Wolf Den", b.Ask("003000:Skyrim.esm").Place?.Name, "by id");
    }

    // ------------------------------------------------------------ which place

    /// <summary>A ticked plugin with a cell in the world of a master that is not there (review 3, 25 Dec): it stopped the whole
    /// question with "this is a bug in Concord".</summary>
    [Test]
    public static void Place_a_cell_in_the_world_of_a_missing_master_is_left_out()
    {
        using var b = Game();
        b.Add("Orphan.esp", e =>
        {
            e.Master("Skyrim.esm").Master("Gone.esm");
            // its group for the world of Gone.esm, with one named cell at 30, 30 and a stone in it
            e.Top("WRLD", Record("WRLD", 0x01000800, Cat(Sub("EDID", Z("GoneIsle")), Sub("FULL", Z("Gone Isle")))), Group(0x01000800, 1, Group(0, 4, Group(0, 5,
                Record("CELL", 0x02000900, Cat(Sub("EDID", Z("OrphanCamp")), Sub("DATA", [2, 0]), Sub("XCLC", [.. U32(30, 30), 0, 0, 0, 0]))),
                Group(0x02000900, 6, Group(0x02000900, 9, Refr(0x02000901, Rock, 30 * 4096 + 5, 30 * 4096 + 5)))))));
        });
        foreach (var asked in new[] { "30,30", "camp", "OrphanCamp", "000900:Orphan.esp", "000901:Orphan.esp" })
        {
            var a = b.Ask(asked);
            Assert.True(a.Place == null && a.Say.Length > 0, asked + ": " + a.Say);
            Assert.True(a.NotChecked.Any(n => n.Contains("Orphan.esp")), asked + " names the plugin that could not be placed: " + string.Join(" | ", a.NotChecked));
        }
        Assert.Equal("Old Farm", b.Ask("5,-3").Place?.Name, "every other place as before");
    }

    [Test]
    public static void Place_a_name_with_several_matches_offers_them()
    {
        using var b = Game();
        b.Mod("Dens.esp", e =>
        {
            e.Interior(0x01000A00, InsideBody("WolfDen02", "Wolf Den"));
            World(e, Refr(0x01000A01, 0x10, X, Y, 0, 0, Sub("XMRK", []), Sub("FNAM", [0]), Sub("FULL", Z("Wolf Den"))));
        });
        var a = b.Ask("Wolf Den");
        Assert.True(a.Place == null, "no guess");
        Assert.Equal(3, a.MatchCount, "count");
        Assert.Equal("cell,cell,map marker", string.Join(',', a.Matches.Select(m => m.Kind).Order()), "kinds");
        foreach (var m in a.Matches) Assert.NotNull(b.Ask(m.Ask).Place, m.Ask + " answers");
        Assert.Equal("001000:Skyrim.esm", a.Matches.Single(m => m.Kind == "map marker").Ask, "a marker means the cell it stands in");
        Assert.Equal(3, b.Ask("wolfden").MatchCount, "part of a name");
        var none = b.Ask("Blackreach");
        Assert.True(none.Place == null && none.MatchCount == 0 && none.Say.Contains("Blackreach"), none.Say);
        Assert.True(b.Ask("70,70").Say.Contains("no cell at 70, 70"), "no such numbers");
        Assert.True(b.Ask("5,-3", "Nowhere").Say.Contains("No world is called"), "no such world");
    }

    [Test]
    public static void Place_from_a_crash_and_from_a_save()
    {
        using var b = Game();
        var r = b.Report();
        Assert.Equal("Old Farm", r.AskCrash([new CrashObject { Cell = "FarmExterior", CellId = "00001000" }], "crash.log").Place?.Name, "by id");
        Assert.Equal("Wolf Den", r.AskCrash([new CrashObject { Cell = "WolfDen01", CellId = "00001000" }], "crash.log").Place?.Name, "a number that no longer fits its name");
        Assert.Equal("The crash log names no cell.", r.AskCrash([new CrashObject()], "crash.log").Say, "none");
        var save = r.AskSave("Wolf Den", "Save 4");
        Assert.True(save.Place == null, "a save never answers by itself");
        Assert.Equal(1, save.MatchCount, "it offers");
        Assert.True(save.Say.Contains("does not name the cell"), save.Say);
        Assert.Equal("Save 4", save.From, "from");
    }

    [Test]
    public static void Place_remembers_plugins_and_reads_a_changed_one_again()
    {
        using var b = Game();
        b.Cache = Path.Combine(b.Dir, "places.bin");
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 880)])));
        Assert.Equal(2, b.Index().ReadAgain, "first");
        var again = b.Ask("Old Farm");
        Assert.Equal(0, again.ReadAgain, "second");
        Assert.Equal("Hills shapes the ground here.", Kind(again, "land").Say, "same answer from the cache");
        foreach (var f in new[] { "Hills.esp" }) File.SetLastWriteTimeUtc(Path.Combine(b.Dir, f), DateTime.UtcNow.AddMinutes(-5));
        Assert.Equal(1, b.Index().ReadAgain, "changed file");
        File.WriteAllBytes(b.Cache, [1, 2, 3]);
        Assert.Equal(2, b.Index().ReadAgain, "a broken cache is made anew");
    }

    [Test]
    public static void Place_a_plugin_that_breaks_off_is_named()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 880)])));
        var file = Path.Combine(b.Dir, "Hills.esp");
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..^300]);
        var a = b.Ask("5,-3");
        Assert.True(a.NotChecked.Any(n => n.StartsWith("Hills.esp: ")), string.Join('|', a.NotChecked));
    }

    // ------------------------------------------------------------ found by the review of 24 Dec

    /// <summary>The file ends before its last record does.</summary>
    private static void BreakOff(Bench b, string name)
    {
        var file = Path.Combine(b.Dir, name);
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..^20]);
    }

    [Test]
    public static void Place_the_world_s_own_cell_is_no_place()
    {
        using var b = Game();
        b.Mod("Camp.esp", e => World(e, Refr(FarStone, Rock, X + 5, Y)));
        var a = b.Ask("000D74:Skyrim.esm");
        Assert.True(a.Place == null, "no place: " + a.Say);
        Assert.True(a.Say.Contains("Skyrim is a whole world"), a.Say);
    }

    [Test]
    public static void Place_an_object_from_far_away_is_moved_not_added()
    {
        using var b = Game();
        b.Mod("Mover.esp", e => World(e, null, (HereCell(), [Refr(DenStone, Rock, X + 40, Y), Refr(0x01000800, Rock, X, Y)])));
        Assert.Equal("In the game: 1 added, 1 moved.", Row(b.Ask("5,-3"), "objects", "Mover.esp").Say, "the stone of the den is the game's");
        b.Mod("Mover.esp", e => World(e, null, (HereCell(), [Refr(0x5999, Rock, X + 40, Y)])));
        Assert.Equal("In the game: 1 added.", Row(b.Ask("5,-3"), "objects", "Mover.esp").Say, "a number of the game's that the game does not have");
    }

    [Test]
    public static void Place_what_an_unread_plugin_made_is_not_added_by_the_next()
    {
        using var b = Game();
        b.Mod("Camp.esp", e => World(e, null, (Cell(0x01000900, 9, 9), [Land(0x01000901, 800), Refr(0x01000902, Rock, 9 * 4096 + 5, 9 * 4096 + 5)])));
        b.Add("Patch.esp", e =>
        {
            e.Master("Skyrim.esm").Master("Camp.esp");
            World(e, null, (Cell(0x01000900, 9, 9), [Land(0x01000901, 880), Refr(0x01000902, Rock, 9 * 4096 + 50, 9 * 4096 + 5)]));
        });
        Assert.Equal("In the game: 1 added.", Row(b.Ask("9,9"), "objects", "Camp.esp").Say, "all read");
        BreakOff(b, "Camp.esp");
        var a = b.Ask("9,9");
        Assert.True(a.NotChecked.Any(n => n.StartsWith("Camp.esp: ")), "named");
        foreach (var kind in new[] { "land", "objects", "light" })
            Assert.Equal("changed", Row(a, kind, "Patch.esp").Items.Single().What, kind);
        Assert.False(Row(a, "land", "Patch.esp").Say.Contains("Made this ground"), "the ground is Camp's");
    }

    [Test]
    public static void Place_low_record_numbers_belong_to_the_first_master()
    {
        using var b = Game();
        b.Mod("Low.esp", e => e.Interior(0x01000500, InsideBody("LowDen", "Low Den"), Refr(0x01000501, Rock, 10, 20)));
        b.Add("Patch.esp", e => { e.Master("Low.esp"); e.Interior(0x500, InsideBody("LowDen", "Low Den"), Refr(0x501, 0x502, 50, 20)); });
        var a = b.Ask("Low Den");
        Assert.Equal("000500:Low.esp", a.Place?.Id, a.Say);
        var row = Row(a, "objects", "Patch.esp");
        Assert.Equal(("000501:Low.esp", PlaceRow.Used), (row.Items.Single().Id, row.Result), "the patch changes Low's object");
        Assert.Equal("In the game: 1 added.", Row(a, "objects", "Low.esp").Say, "Low added it");
    }

    [Test]
    public static void Place_nothing_found_with_an_unread_plugin_says_so()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, null, (HereCell(), [Land(HereLand, 880)])));
        BreakOff(b, "Hills.esp");
        var a = b.Ask("5,-3");
        Assert.False(a.Say.Contains("It is as the game made it"), a.Say);
        Assert.True(a.Say.Contains("1 plugin could not be read"), a.Say);
    }

    [Test]
    public static void Place_an_answer_that_cannot_be_kept_is_still_an_answer()
    {
        using var b = Game();
        var a = b.Ask("5,-3");
        File.WriteAllLines(Path.Combine(b.Dir, "ModOrganizer.ini"), ["[General]", $"gamePath={b.Dir.Replace('\\', '/')}", "selected_profile=Test"]);
        Directory.CreateDirectory(Path.Combine(b.Dir, "profiles", "Test"));
        var ws = Concord.Core.Work.Workspace.Init(new Instance(b.Dir), "Test", Path.Combine(b.Dir, "ws"));
        a.Save(ws);
        var file = PlaceAnswer.FileFor(ws);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try { a.Save(ws); }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
    }

    /// <summary>The whole command on a list with one mod installed ten days ago and one an hour ago.</summary>
    private static void Command(Action<Func<string[], (int Code, string Out, string Err)>, string> test)
    {
        using var b = Game();
        var games = Path.Combine(b.Dir, "my games");
        Directory.CreateDirectory(games);
        void To(string dir, string name)
        {
            Directory.CreateDirectory(Path.Combine(b.Dir, dir));
            if (File.Exists(Path.Combine(b.Dir, name))) File.Move(Path.Combine(b.Dir, name), Path.Combine(b.Dir, dir, name));
        }
        void Mod(string mod, string name, DateTime born)
        {
            b.Add(name, e => { e.Master("Skyrim.esm"); World(e, null, (HereCell(), [Refr(0x01000900, Rock, X, Y + 50)])); });
            To($"mods/{mod}", name);
            File.SetCreationTime(Path.Combine(b.Dir, "mods", mod, name), born);
            File.SetLastWriteTime(Path.Combine(b.Dir, "mods", mod, name), new DateTime(2019, 5, 1));
            Directory.SetCreationTime(Path.Combine(b.Dir, "mods", mod), born);
        }
        To("Game/Data", "Skyrim.esm");
        Mod("Old Walls", "Old.esp", DateTime.Now.AddDays(-10));
        Mod("New Barn", "New.esp", DateTime.Now.AddHours(-1));
        File.WriteAllLines(Path.Combine(b.Dir, "ModOrganizer.ini"), ["[General]", $"gamePath={Path.Combine(b.Dir, "Game").Replace('\\', '/')}", "selected_profile=Test"]);
        var profile = Path.Combine(b.Dir, "profiles", "Test");
        Directory.CreateDirectory(profile);
        File.WriteAllLines(Path.Combine(profile, "modlist.txt"), ["+New Barn", "+Old Walls"]);
        File.WriteAllLines(Path.Combine(profile, "plugins.txt"), ["*Skyrim.esm", "*Old.esp", "*New.esp"]);
        File.WriteAllLines(Path.Combine(profile, "loadorder.txt"), ["Skyrim.esm", "Old.esp", "New.esp"]);
        var ws = Path.Combine(b.Dir, "ws");
        Concord.Core.Work.Workspace.Init(new Instance(b.Dir), "Test", ws);
        test(args =>
        {
            var (o, e) = (Console.Out, Console.Error);
            var (so, se) = (new StringWriter(), new StringWriter());
            Console.SetOut(so);
            Console.SetError(se);
            try { return (Concord.Cli.Program.Dispatch(["place", .. args, "--my-games", games, "--workspace", ws]), so.ToString(), se.ToString()); }
            finally { Console.SetOut(o); Console.SetError(e); }
        }, games);
    }

    [Test]
    public static void Place_since_a_date_names_what_came_after_it() => Command((run, games) =>
    {
        var day = DateTime.Now.AddDays(-2).ToString("yyyy-MM-dd");
        var (code, text, err) = run(["Old Farm", "--since", day]);
        Assert.Equal(0, code, err);
        Assert.Contains("1 mod changed this place: New Barn.", text.Split('\n')[1], "the sentence on top");
        Assert.Contains("installed", text, "what happened");
        Assert.False(text.Contains("[used] Old.esp"), "the older one is not listed: " + text);
        Assert.Contains("1 more without a known change since then", text, "but counted");
        Assert.Contains(PlaceDates.Blind, text, "what it cannot see");

        var all = run(["Old Farm"]).Out;
        Assert.Contains("Newest change: New Barn, installed", all.Split('\n')[1], "without a time");
        Assert.True(all.IndexOf("New.esp") is > 0 and var n && n < all.IndexOf("Old.esp"), "newest first");
    });

    /// <summary>A mod that went off has no row any more: the first line must not say that no mod changed the place.</summary>
    [Test]
    public static void Place_since_names_a_mod_that_was_turned_off() => Command((run, games) =>
    {
        var day = DateTime.Now.AddDays(-2).ToString("yyyy-MM-dd");
        run(["Old Farm"]);
        var profile = Path.Combine(Path.GetDirectoryName(games)!, "profiles", "Test");
        File.WriteAllLines(Path.Combine(profile, "modlist.txt"), ["-New Barn", "+Old Walls"]);
        var (code, text, err) = run(["Old Farm", "--since", day]);
        Assert.Equal(0, code, err);
        var line = text.Split('\n')[1];
        Assert.Contains("No mod that is on now changed this place since", line, "only of those that are on: " + text);
        Assert.Contains("Turned off or removed since then: New Barn.", text, "and which one went");
        Assert.Contains("New.esp: Its file is not there: the mod is off or was removed.", text, "not called missing: " + text);
        text = run(["farm", "--since", day]).Out;
        Assert.Contains($"concord place 001000:Skyrim.esm --since {day}", text, "a list of places keeps the time asked for: " + text);
    });

    [Test]
    public static void Place_since_in_json() => Command((run, games) =>
    {
        var day = DateTime.Now.AddDays(-2).ToString("yyyy-MM-dd");
        var d = System.Text.Json.Nodes.JsonNode.Parse(run(["Old Farm", "--since", day, "--json"]).Out)!;
        Assert.Equal("New Barn", string.Join(",", d["since"]!["changed"]!.AsArray().Select(x => (string?)x)), "changed");
        var rows = d["kinds"]!.AsArray().SelectMany(k => k!["rows"]!.AsArray()).ToList();
        Assert.True(rows.All(r => (string?)r!["dates"]![0]!["what"] == "installed"), "every row has its date");
        Assert.True(rows.All(r => ((string)r!["date_say"]!).StartsWith("installed ") && !((string)r["date_say"]!).Contains("today")), "and says it for any day");
        Assert.Null(System.Text.Json.Nodes.JsonNode.Parse(run(["Old Farm", "--json"]).Out)!["since"], "not asked, not there");
    });

    [Test]
    public static void Place_since_a_time_it_cannot_use() => Command((run, games) =>
    {
        foreach (var (asked, says) in new[] { ("whenever", "--since takes yesterday, played, all or a date"), ("2999-01-01", "has not come yet"), ("played", "no save and no game log was found") })
        {
            var (code, _, err) = run(["Old Farm", "--since", asked]);
            Assert.True(code != 0, asked);
            Assert.Contains(says, err, asked);
        }
        Directory.CreateDirectory(Path.Combine(games, "Saves"));
        File.WriteAllText(Path.Combine(games, "Saves", "Save 1.ess"), "x");
        File.SetLastWriteTime(Path.Combine(games, "Saves", "Save 1.ess"), DateTime.Now.AddMinutes(-10));
        Assert.Contains("No mod changed this place since you last played (", run(["Old Farm", "--since", "played"]).Out, "nothing came after the save");
    });

    [Test]
    public static void Place_ai_apps_run_the_same_command()
    {
        Assert.True(Concord.Cli.McpServer.Grouped["concord_look"].Actions.Any(a => a.Name == "place"), "in concord_look");
        var tool = Concord.Cli.McpServer.Tools.First(x => x.Name == "concord_place");
        Assert.Contains("place|Old Farm|--since|yesterday", string.Join("|", tool.Args(new() { ["name"] = "Old Farm", ["since"] = "yesterday" })), "a place");
        Assert.Contains("place|--crash|--since|played", string.Join("|", tool.Args(new() { ["name"] = "crash", ["since"] = "played" })), "the newest crash");
    }
}
