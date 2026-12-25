using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Vfs;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>"What changed this place?": the ground, small moves far from the middle, and names with accents (faults the
/// readers of 0.2.3 found, 25 Dec 2026).</summary>
public static class Small024PlaceTests
{
    private const uint Tamriel = 0x3C, Here = 0x1000, East = 0x1001, Rock = 0x2000, HereLand = 0x4000, EastLand = 0x4001, Stone = 0x5000, StoneTwo = 0x5001;

    private sealed class Bench : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("concord-s24p-").FullName;
        private readonly List<string> _names = [];
        private readonly List<PlaceIndex> _open = [];
        public Bench Raw(string name, byte[] bytes) { File.WriteAllBytes(Path.Combine(Dir, name), bytes); if (!_names.Contains(name)) _names.Add(name); return this; }
        public Bench Add(string name, Action<EspBuilder> fill) { var b = new EspBuilder(); fill(b); return Raw(name, b.Build()); }
        public Bench Mod(string name, Action<EspBuilder> fill) => Add(name, b => { b.Master("Skyrim.esm"); fill(b); });
        public PlaceReport Report()
        {
            var i = new PlaceIndex([.. _names.Select(n => new ClashIndex.Active(n, n == "Skyrim.esm" ? VirtualData.GameLayer : Path.GetFileNameWithoutExtension(n), Path.Combine(Dir, n)))], null);
            _open.Add(i);
            return new(i);
        }
        public PlaceAnswer Ask(string asked, string? world = null) => Report().Ask(asked, world);
        public void Dispose() { foreach (var i in _open) i.Dispose(); TestSupport.Fence.Recycle(Path.GetTempPath(), Dir); }
    }

    private static byte[] Cell(uint id, int x, int y, byte hide = 0, bool zip = false, params byte[][] more) =>
        Record("CELL", id, Cat([Sub("DATA", [2, 0]), Sub("XCLC", [.. U32((uint)x, (uint)y), hide, 0, 0, 0]), .. more]), 0, zip);
    private static byte[] Refr(uint id, uint of, float x, float y, uint flags = 0, bool zip = false) =>
        Record("REFR", id, Cat(Sub("NAME", U32(of)), Sub("DATA", F32(x, y, 0, 0, 0, 0))), flags, zip);
    private static byte[] Vhgt(int height)
    {
        var d = new byte[4 + 33 * 33 + 3];
        BitConverter.GetBytes(height / 8f).CopyTo(d, 0);
        return Sub("VHGT", d);
    }
    private static byte[] Colour(byte c) => Sub("VCLR", [.. Enumerable.Repeat(c, 33 * 33 * 3)]);
    private static byte[] Land(uint id, int height, bool zip = false, params byte[][] more) => Record("LAND", id, Cat([Sub("DATA", U32(1)), Vhgt(height), .. more]), 0, zip);

    private static byte[] Wrld(uint id, string edid, string name, params byte[][] more) => Record("WRLD", id, Cat([Sub("EDID", Z(edid)), Sub("FULL", Z(name)), .. more]));
    private static byte[] Kids(uint world, params (byte[] Cell, byte[][] Kids)[] cells) =>
        Group(world, 1, Group(0, 4, Group(0, 5, [.. cells.SelectMany(c => new[] { c.Cell, c.Kids.Length == 0 ? [] : Group(BitConverter.ToUInt32(c.Cell, 12), 6, Group(BitConverter.ToUInt32(c.Cell, 12), 9, c.Kids)) })])));
    private static void World(EspBuilder b, params (byte[] Cell, byte[][] Kids)[] cells) => b.Top("WRLD", Wrld(Tamriel, "Tamriel", "Skyrim"), Kids(Tamriel, cells));

    private const float X = 5 * 4096 + 100, Y = -3 * 4096 + 100;
    private static Bench Game(bool zip = false)
    {
        var b = new Bench();
        b.Add("Skyrim.esm", e =>
        {
            e.Top("STAT", Record("STAT", Rock, Sub("EDID", Z("RockCliff01"))));
            World(e, (Cell(Here, 5, -3, zip: zip), [Land(HereLand, 800, zip), Refr(Stone, Rock, X, Y, zip: zip), Refr(StoneTwo, Rock, X + 9, Y, zip: zip)]), (Cell(East, 6, -3, zip: zip), [Land(EastLand, 800, zip)]));
        });
        return b;
    }
    private static PlaceKind Kind(PlaceAnswer a, string kind) => a.Kinds.Single(k => k.Kind == kind);

    [Test]
    public static void A_last_ground_that_cannot_be_unpacked()
    {
        using var b = Game();
        b.Mod("Hills.esp", e => World(e, (Cell(Here, 5, -3), [Land(HereLand, 880)])));
        var bad = Record("LAND", HereLand, [1, 2, 0, 0, 9, 9, 9, 9, 9, 9], EspRecord.FlagCompressed);
        b.Mod("Broken.esp", e => World(e, (Cell(Here, 5, -3), [bad])));
        var a = b.Ask("5,-3");
        var land = Kind(a, "land");
        Assert.False(land.Rows.Any(r => r.Plugin == "Broken.esp"), "a ground nobody could read is not said to be used");
        Assert.True(a.NotChecked.Any(x => x.Contains("Broken.esp")) && a.Say.Contains("1 plugin could not be read in full, so more may be lost"), "it is named as not read: " + a.Say);
        Assert.False(land.Rows.Single(r => r.Plugin == "Hills.esp").Result == PlaceRow.Lost && land.Say.Contains("Hills shapes the ground"), "not both");
    }

    [Test]
    public static void A_mod_that_deletes_the_ground_is_named()
    {
        using var b = Game();
        b.Mod("Hole.esp", e => World(e, (Cell(Here, 5, -3), [Record("LAND", HereLand, [], EspRecord.FlagDeleted)])));
        var a = b.Ask("5,-3");
        Assert.True(Kind(a, "land").Rows.Count > 0 || a.Say.Contains("1 plugin"), "a mod that deletes the ground is named somewhere: " + a.Say);
    }

    [Test]
    public static void A_stone_moved_a_little_far_from_the_middle_of_the_map()
    {
        // Riften lies at about 43, -24: 176,000 units east of the middle
        var said = new List<string>();
        foreach (var (cx, cy) in new[] { (1, 1), (5, -3), (43, -24), (-40, 25) })
            foreach (var by in new[] { 1f, 4f, 15f })
            {
                using var b = new Bench();
                float x = cx * 4096 + 300, y = cy * 4096 + 300;
                b.Add("Skyrim.esm", e => { e.Top("STAT", Record("STAT", Rock, Sub("EDID", Z("Rock")))); World(e, (Cell(Here, cx, cy), [Refr(Stone, Rock, x, y)])); });
                b.Mod("Nudge.esp", e => World(e, (Cell(Here, cx, cy), [Refr(Stone, Rock, x + by, y)])));
                var a = b.Ask($"{cx},{cy}");
                if (Kind(a, "objects").Rows.Single().Result != PlaceRow.Used) said.Add($"cell {cx}, {cy}, moved {by} units ({by / 70 * 100:0} cm): {a.Say}");
            }
        
        Assert.Equal(0, said.Count, "a moved stone is a change wherever it lies");
    }

    [Test]
    public static void Accents_do_not_hide_a_place()
    {
        foreach (var (typed, name) in new[] { ("Cafe", "Café"), ("Kovir Strasse", "Kovir Straße"), ("RIVERE", "Rivère"), ("lodz", "Łódź") })
            Assert.Equal(PlaceFind.Plain(name), PlaceFind.Plain(typed), typed);
    }
}
