using System.Buffers.Binary;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>The ground of exterior cells: every plugin's heights, and whether a cell's edges meet the four next to it. A cell
/// has 33 x 33 points; its last row and column stand on the first ones of the next cell, so both must have the same height.</summary>
internal sealed class PlaceLand(PlaceIndex index, PlaceFind find)
{
    private static readonly uint Land = EspRecords.Sig("LAND"), Vhgt = EspRecords.Sig("VHGT"), Xclc = EspRecords.Sig("XCLC"),
        Wnam = EspRecords.Sig("WNAM"), Pnam = EspRecords.Sig("PNAM");

    public const int Side = 33;
    /// <summary>A gap below this many units is not counted: heights are stored in steps of 8, so two tools can round one point
    /// a step or two apart.</summary>
    public const int Gap = 16;
    /// <summary>Two shapes closer than this everywhere are one.</summary>
    private const float SameHeight = 1f;

    /// <summary>One plugin's ground. Heights: 33 rows of 33 from the south-west corner, in game units; null when it has none.</summary>
    public sealed record Ground(int Plugin, ClashLink Link, float[]? Heights);

    private readonly Dictionary<(ulong World, int X, int Y), List<Ground>> _known = [];
    private readonly Dictionary<(ulong, int, int, bool), int> _hidden = [];
    private readonly Dictionary<ulong, ulong> _landOf = [];

    /// <summary>The game's five master files, and the sixth of Skyrim VR: what they hold is "the game", not a mod.</summary>
    private static readonly HashSet<string> GameFiles = new(StringComparer.OrdinalIgnoreCase)
        { "Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm", "SkyrimVR.esm" };

    public bool IsGame(int plugin) => GameFiles.Contains(index.Plugins[plugin].Name);

    /// <summary>The world whose ground is drawn: a city's or an instance's world can use its parent's.</summary>
    public ulong LandWorld(ulong world)
    {
        if (_landOf.TryGetValue(world, out var known)) return known;
        var at = world;
        for (var i = 0; i < 5; i++)
        {
            if (index.Find(at) is not { } link || index.Read(link) is not { } r || r.Sub(Pnam) is not { Length: >= 1 } p || (p.Span[0] & 1) == 0 ||
                r.Sub(Wnam) is not { Length: 4 } w) break;
            var parent = index.Resolve(link.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(w.Span));
            if (parent == XfixLoadOrder.None) break;
            at = parent;
        }
        return _landOf[world] = at;
    }

    /// <summary>Every plugin's ground on this grid square, in load order; the last one is drawn.</summary>
    public List<Ground> At(ulong world, int x, int y)
    {
        if (_known.TryGetValue((world, x, y), out var known)) return known;
        var found = new List<Ground>();
        foreach (var v in find.OnGrid(world, x, y).SelectMany(c => c.Versions).OrderBy(v => v.Plugin))
            foreach (var h in index.Kids(v.Plugin, v.Cell))
                if (h.Sig == Land && !h.Deleted)
                {
                    var link = new ClashLink(v.Plugin, h);
                    if (index.Read(link) is not { } r) continue; // the index says which record it could not read
                    var heights = r.Sub(Vhgt) is { } d ? Heights(d.Span) : null;
                    // most plugins hold a copy: keep one array for all of them
                    if (heights != null && found.FirstOrDefault(g => g.Heights != null && Same(g.Heights, heights)) is { } twin) heights = twin.Heights;
                    found.Add(new Ground(v.Plugin, link, heights));
                }
        return _known[(world, x, y)] = found;
    }

    /// <summary>The plugins that delete the ground on this grid square, in load order.</summary>
    public List<int> DeletedBy(ulong world, int x, int y) =>
        [.. find.OnGrid(world, x, y).SelectMany(c => c.Versions).Where(v => index.Kids(v.Plugin, v.Cell).Any(h => h.Sig == Land && h.Deleted)).Select(v => v.Plugin).Distinct().Order()];

    /// <summary>The ground that is drawn: the last one. Null when that one has no heights, whatever an earlier one has.</summary>
    public static Ground? Drawn(IEnumerable<Ground> all) => all.LastOrDefault() is { Heights: not null } g ? g : null;

    /// <summary>VHGT: a start height, then 33 x 33 steps. The first step of a row counts from the first point of the row below,
    /// the others from the point before.</summary>
    internal static float[]? Heights(ReadOnlySpan<byte> d)
    {
        if (d.Length < 4 + Side * Side) return null;
        var h = new float[Side * Side];
        var row = BinaryPrimitives.ReadSingleLittleEndian(d);
        if (!float.IsFinite(row)) return null;
        for (var r = 0; r < Side; r++)
        {
            row += (sbyte)d[4 + r * Side];
            var at = row;
            h[r * Side] = at * 8;
            for (var c = 1; c < Side; c++) h[r * Side + c] = (at += (sbyte)d[4 + r * Side + c]) * 8;
        }
        return h;
    }

    public static bool Same(float[]? a, float[]? b) => ReferenceEquals(a, b) || a != null && b != null && Apart(a, b).Points == 0;

    /// <summary>How many points differ, and by how much at most.</summary>
    public static (int Points, float Most) Apart(float[] a, float[] b)
    {
        var (points, most) = (0, 0f);
        for (var i = 0; i < a.Length; i++)
            if (MathF.Abs(a[i] - b[i]) is var gap && gap >= SameHeight) { points++; most = MathF.Max(most, gap); }
        return (points, most);
    }

    // ------------------------------------------------------------ edges

    public static readonly (string Name, int X, int Y)[] Sides = [("north", 0, 1), ("east", 1, 0), ("south", 0, -1), ("west", -1, 0)];

    /// <summary>Which quarters of the ground are not drawn (a mod hides them under a cave mouth or a city): bits south-west,
    /// south-east, north-west, north-east.</summary>
    internal int Hidden(ulong world, int x, int y, bool game)
    {
        if (_hidden.TryGetValue((world, x, y, game), out var known)) return known;
        var bits = 0;
        var last = find.OnGrid(world, x, y).SelectMany(c => c.Versions).Where(v => !game || IsGame(v.Plugin)).MaxBy(v => v.Plugin);
        if (last != null && index.Read(new ClashLink(last.Plugin, last.Cell.Head))?.Sub(Xclc) is { Length: >= 12 } d)
            bits = d.Span[8] & 15;
        return _hidden[(world, x, y, game)] = bits;
    }

    /// <summary>Point i of an edge is drawn: one of the quarters it borders is.</summary>
    internal static bool Drawn(int hidden, int side, int i)
    {
        // the two quarters along the edge, from west to east or from south to north
        var (first, second) = side switch { 0 => (4, 8), 1 => (2, 8), 2 => (1, 2), _ => (1, 4) };
        return i <= Side / 2 && (hidden & first) == 0 || i >= Side / 2 && (hidden & second) == 0;
    }

    internal static float Edge(float[] h, int side, int i) => side switch
    {
        0 => h[(Side - 1) * Side + i],
        1 => h[i * Side + Side - 1],
        2 => h[i],
        _ => h[i * Side],
    };

    /// <summary>How far mine and the ground next to it on that side are apart: points with a gap that is drawn, and the widest.
    /// Null when the next cell has no ground.</summary>
    private (int Points, float Most, Ground Next)? Tear(float[] mine, ulong world, int x, int y, int side, bool game = false)
    {
        var (nx, ny) = (x + Sides[side].X, y + Sides[side].Y);
        if (Drawn(At(world, nx, ny).Where(g => !game || IsGame(g.Plugin))) is not { } next) return null;
        var (points, most) = (0, 0f);
        for (var i = 0; i < Side; i++)
            if (MathF.Abs(Edge(mine, side, i) - Edge(next.Heights!, (side + 2) % 4, i)) is var gap && gap >= Gap &&
                Drawn(Hidden(world, x, y, game), side, i) && Drawn(Hidden(world, nx, ny, game), (side + 2) % 4, i))
            {
                points++;
                most = MathF.Max(most, gap);
            }
        return (points, most, next);
    }

    /// <summary>The plugin that first gave this cell the ground that is drawn; it can be an earlier one than the last.</summary>
    public static Ground Author(List<Ground> all, Ground used) => all.First(g => Same(g.Heights, used.Heights));

    /// <summary>The edges of the ground that is drawn that do not meet the next cell's. InGame: the game's own files have the
    /// gap too, as wide.</summary>
    public List<(int Side, int Points, float Most, bool InGame, Ground Here, Ground There)> Tears(ulong world, int x, int y)
    {
        var found = new List<(int, int, float, bool, Ground, Ground)>();
        var all = At(world, x, y);
        if (Drawn(all) is not { } used) return found;
        var old = Drawn(all.Where(g => IsGame(g.Plugin)));
        for (var s = 0; s < 4; s++)
        {
            if (Tear(used.Heights!, world, x, y, s) is not { Points: > 0 } t) continue;
            var before = old != null ? Tear(old.Heights!, world, x, y, s, game: true) : null;
            found.Add((s, t.Points, t.Most, before is { Points: > 0 } b && b.Most >= t.Most * 0.9f, Author(all, used),
                Author(At(world, x + Sides[s].X, y + Sides[s].Y), t.Next)));
        }
        return found;
    }

    /// <summary>The edges that would open, or open wider, with these heights instead of the drawn ones.</summary>
    public int NewTears(float[] instead, ulong world, int x, int y)
    {
        if (Drawn(At(world, x, y)) is not { } used) return 0;
        var open = 0;
        for (var s = 0; s < 4; s++)
            if (Tear(instead, world, x, y, s) is { Points: > 0 } t && !(Tear(used.Heights!, world, x, y, s) is { Points: > 0 } now && now.Most + SameHeight > t.Most)) open++;
        return open;
    }

    /// <summary>Forgets the ground of other worlds and of the columns before x, for a walk over a whole world.</summary>
    public void ForgetBefore(ulong world, int x)
    {
        foreach (var k in _known.Keys.Where(k => k.World != world || k.X < x).ToList()) _known.Remove(k);
    }
}
