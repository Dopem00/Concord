using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Verify;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>Finds the cell a question means: grid numbers, a cell, a map marker, a location, or a cell id.</summary>
public sealed partial class PlaceFind
{
    private static readonly uint Lctn = EspRecords.Sig("LCTN");

    /// <summary>One plugin's version of a cell.</summary>
    internal sealed record At(int Plugin, PlaceCell Cell);

    /// <summary>X, Y: where the cell is by the newest version that says so.</summary>
    internal sealed class CellPlace
    {
        public required ulong Key { get; init; }
        public ulong World { get; set; }
        public int Kind { get; set; }
        public int X { get; set; } = PlaceIndex.Nowhere;
        public int Y { get; set; } = PlaceIndex.Nowhere;
        /// <summary>In load order; the last one is used in the game.</summary>
        public List<At> Versions { get; } = [];
        public bool HasGrid => Kind == PlaceCell.Outside && X != PlaceIndex.Nowhere;
    }

    /// <summary>What a question came to: one cell, places to pick from, or only words why not.</summary>
    internal sealed record Found(CellPlace? Cell, List<PlaceMatch> Matches, int Count, string Say)
    {
        public Found(string say) : this(null, [], 0, say) { }
    }

    private const int MatchesShown = 40;

    private readonly PlaceIndex _index;
    private readonly Dictionary<ulong, CellPlace> _cells = [];
    private readonly Dictionary<(ulong World, int X, int Y), List<CellPlace>> _grid = [];
    private readonly ulong _tamriel;

    public PlaceFind(PlaceIndex index)
    {
        _index = index;
        foreach (var (plugin, key, world, cell) in index.Cells())
        {
            if (!_cells.TryGetValue(key, out var c)) _cells[key] = c = new CellPlace { Key = key };
            c.Versions.Add(new At(plugin, cell));
            c.World = world;
            c.Kind = cell.Kind;
            if (cell.X != PlaceIndex.Nowhere) (c.X, c.Y) = (cell.X, cell.Y);
        }
        foreach (var c in _cells.Values)
            if (c.HasGrid)
            {
                if (!_grid.TryGetValue((c.World, c.X, c.Y), out var l)) _grid[(c.World, c.X, c.Y)] = l = [];
                l.Add(c);
            }
        _tamriel = index.KeyOf("00003C:Skyrim.esm");
    }

    internal IReadOnlyCollection<CellPlace> Cells => _cells.Values;
    /// <summary>The cell records on one grid square: one, or more when mods each made their own. The one loaded last is last.</summary>
    internal IReadOnlyList<CellPlace> OnGrid(ulong world, int x, int y) =>
        _grid.TryGetValue((world, x, y), out var l) ? [.. l.OrderBy(c => c.Versions[^1].Plugin)] : [];

    // ------------------------------------------------------------ names

    internal string CellName(CellPlace c) => Latest(c, v => _index.Said(v.Plugin, v.Cell.Full, v.Cell.FullId));
    internal string CellEditorId(CellPlace c) => Latest(c, v => _index.Said(v.Plugin, v.Cell.Edid));

    private static string Latest(CellPlace c, Func<At, string> of)
    {
        for (var i = c.Versions.Count - 1; i >= 0; i--)
            if (of(c.Versions[i]) is { Length: > 0 } s) return s;
        return "";
    }

    internal string WorldName(ulong world) => _index.Name(world) is { Length: > 0 } n ? n : _index.Id(world);

    /// <summary>The location the game uses for the cell; None for none.</summary>
    internal ulong LocationOf(CellPlace c) =>
        c.Versions[^1] is var v && v.Cell.Location != 0 ? _index.Resolve(v.Plugin, v.Cell.Location) : XfixLoadOrder.None;

    internal string Called(CellPlace c) =>
        CellName(c) is { Length: > 0 } n ? n : CellEditorId(c) is { Length: > 0 } e ? e
        : c.HasGrid ? $"cell {c.X}, {c.Y}" : $"cell {_index.Id(c.Key)}";

    private string Where(CellPlace c) =>
        c.HasGrid ? $"{WorldName(c.World)}, grid {c.X}, {c.Y}" : c.Kind == PlaceCell.Inside ? "inside" : WorldName(c.World);

    private PlaceMatch Match(CellPlace c) => new(Called(c) is var n && CellEditorId(c) is { Length: > 0 } e && e != n ? $"{n} ({e})" : n, "cell", Where(c), _index.Id(c.Key));

    // ------------------------------------------------------------ the question

    [GeneratedRegex(@"^\s*\(?\s*([-+]?\d{1,4})\s*[,;\s]\s*([-+]?\d{1,4})\s*\)?\s*$")]
    private static partial Regex GridWords();

    /// <summary>asked: as typed. world: the worldspace for grid numbers, null for Skyrim's own.</summary>
    internal Found Ask(string asked, string? world = null)
    {
        asked = asked.Trim();
        if (asked.Length == 0) return new Found("Type a place name, a cell name or grid numbers like 4, -12.");
        if (GridWords().Match(asked) is { Success: true } g)
            return OnNumbers(int.Parse(g.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(g.Groups[2].Value, CultureInfo.InvariantCulture), world);
        if (_index.KeyOf(asked) is var key && key != XfixLoadOrder.None) return OnId(key, asked);
        return OnName(asked);
    }

    private Found OnNumbers(int x, int y, string? world)
    {
        var w = _tamriel;
        if (!string.IsNullOrWhiteSpace(world))
        {
            var worlds = Worlds().Where(p => Plain(p.Name) == Plain(world) || Plain(p.EditorId) == Plain(world) || _index.Id(p.Key).Equals(world.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (worlds.Count == 0) return new Found($"No world is called \"{world.Trim()}\" in this list.");
            if (worlds.Count > 1 && worlds.Where(p => OnGrid(p.Key, x, y).Count > 0).ToList() is { Count: > 0 } having) worlds = having;
            if (worlds.Count > 1)
                return Several([.. worlds.SelectMany(p => OnGrid(p.Key, x, y)).Select(Match)], $"{worlds.Count} worlds are called \"{world.Trim()}\". Pick one.");
            w = worlds[0].Key;
        }
        if (OnGrid(w, x, y) is { Count: > 0 } here) return new Found(here[^1], [], 0, "");
        var others = _grid.Where(e => e.Key.X == x && e.Key.Y == y).Select(e => e.Value[^1]).ToList();
        var none = w == XfixLoadOrder.None ? "Skyrim's own world is not in this list." : $"{WorldName(w)} has no cell at {x}, {y}.";
        return others.Count == 0 ? new Found(none) : Several([.. others.Select(Match)], none + " These worlds have one.");
    }

    private Found OnId(ulong key, string asked)
    {
        if (_cells.TryGetValue(key, out var cell)) return cell.Kind == PlaceCell.NoGrid ? OnWorld(cell.World) : new Found(cell, [], 0, "");
        if (_index.Names().LastOrDefault(n => n.Key == key) is { Name.Sig: not 0 } n)
        {
            if (n.Name.Sig == Lctn) return OnLocation(key);
            if (n.Name.Sig == EspRecords.Wrld) return OnWorld(key);
        }
        if (_index.Far().LastOrDefault(r => r.Key == key) is { Ref.Sig: not 0 } r)
            return r.Ref.X != PlaceIndex.Nowhere && OnGrid(r.World, r.Ref.X, r.Ref.Y) is { Count: > 0 } here ? new Found(here[^1], [], 0, "")
                : new Found($"{asked} stands where the world has no cell.");
        return new Found($"{asked} is no cell, location or map marker of this list.");
    }

    private Found OnWorld(ulong key) =>
        new($"{WorldName(key)} is a whole world. Type grid numbers like 4, -12 and pick this world.");

    private Found OnLocation(ulong key)
    {
        var name = _index.Name(key) ?? _index.Id(key);
        var cells = _cells.Values.Where(c => LocationOf(c) == key).ToList();
        if (cells.Count == 0) return new Found($"No cell belongs to the location {name}.");
        if (cells.Count == 1) return new Found(cells[0], [], 0, "");
        return Several([.. cells.OrderBy(c => c.HasGrid).ThenBy(c => c.X).ThenBy(c => c.Y).Select(Match)], $"{name} has {cells.Count} cells. Pick one.");
    }

    private static Found Several(List<PlaceMatch> all, string say) => new(null, [.. all.Take(MatchesShown)], all.Count, say);

    private Found OnName(string asked)
    {
        var want = Plain(asked);
        if (want.Length == 0) return new Found($"\"{asked}\" has no letters or numbers to look for.");
        var exact = Called(asked, n => n == want);
        var all = exact.Count > 0 || want.Length < 3 ? exact : Called(asked, n => n.Contains(want, StringComparison.Ordinal));
        if (all.Count == 0) return new Found($"No cell, map marker, location or world of this list is called \"{asked}\".");
        // the same cell by two names is one answer
        if (all.DistinctBy(m => m.Cell?.Key ?? m.Other).Count() == 1)
            return all[0].Cell is { } c ? new Found(c, [], 0, "") : OnId(all[0].Other, asked);
        return Several([.. all.Select(m => m.Match)], exact.Count > 0
            ? $"{all.Count} places are called \"{asked}\". Pick one." : $"{all.Count} places have \"{asked}\" in their name. Pick one.");
    }

    /// <summary>Other: the location or world, when it is no cell.</summary>
    private List<(PlaceMatch Match, CellPlace? Cell, ulong Other)> Called(string asked, Func<string, bool> fits)
    {
        var found = new List<(PlaceMatch, CellPlace?, ulong)>();
        foreach (var c in _cells.Values)
            if (c.Kind != PlaceCell.NoGrid && (fits(Plain(CellName(c))) || fits(Plain(CellEditorId(c))))) found.Add((Match(c), c, XfixLoadOrder.None));
        found.Sort((a, b) => string.Compare(a.Item1.Name, b.Item1.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var n in Named(PlaceIndex.Marker))
            if (fits(Plain(n.Name)) && n.X != PlaceIndex.Nowhere && OnGrid(n.World, n.X, n.Y) is { Count: > 0 } at)
                found.Add((new PlaceMatch(n.Name, "map marker", Where(at[^1]), _index.Id(at[^1].Key)), at[^1], XfixLoadOrder.None));
        foreach (var n in Named(Lctn))
            if (fits(Plain(n.Name)) || fits(Plain(n.EditorId)))
                if (_cells.Values.Count(c => LocationOf(c) == n.Key) is > 0 and var cells)
                    found.Add((new PlaceMatch(n.Name.Length > 0 ? n.Name : n.EditorId, "location", cells == 1 ? "1 cell" : $"{cells} cells", _index.Id(n.Key)), null, n.Key));
        foreach (var n in Worlds())
            if (fits(Plain(n.Name)) || fits(Plain(n.EditorId)))
                found.Add((new PlaceMatch(n.Name.Length > 0 ? n.Name : n.EditorId, "world", "needs grid numbers", _index.Id(n.Key)), null, n.Key));
        return found;
    }

    private IEnumerable<(ulong Key, string Name, string EditorId, ulong World, int X, int Y)> Worlds() => Named(EspRecords.Wrld);

    /// <summary>One entry per record, as the last plugin that names it has it.</summary>
    private List<(ulong Key, string Name, string EditorId, ulong World, int X, int Y)> Named(uint sig)
    {
        var found = new Dictionary<ulong, (ulong Key, string Name, string EditorId, ulong World, int X, int Y)>();
        foreach (var (plugin, key, world, n) in _index.Names())
            if (n.Sig == sig)
            {
                var old = found.GetValueOrDefault(key);
                string name = _index.Said(plugin, n.Full, n.FullId), edid = _index.Said(plugin, n.Edid);
                found[key] = (key, name.Length > 0 ? name : old.Name ?? "", edid.Length > 0 ? edid : old.EditorId ?? "", world, n.X, n.Y);
            }
        return [.. found.Values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Small letters and digits only: "Bleak Falls Barrow" and "bleakfallsbarrow" are one name.</summary>
    internal static string Plain(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (char.IsLetterOrDigit(ch))
                if (char.ToLowerInvariant(ch) is var low && Accents.IndexOf(low) is >= 0 and var at) sb.Append(Bare[at]);
                else sb.Append(low switch { 'ß' => "ss", 'æ' => "ae", 'œ' => "oe", 'þ' => "th", _ => low.ToString() });
        return sb.ToString();
    }

    // Normalize does nothing in Concord (InvariantGlobalization), so the letters with a mark stand here
    private const string Accents = "àáâãäåāăąçćčďđðèéêëēėęěğģìíîïīįıķĺļľłñńņňòóôõöøōőŕřśşšșţťțùúûüūůűųýÿźżž",
        Bare = "aaaaaaaaacccdddeeeeeeeeggiiiiiiikllllnnnnoooooooorrsssstttuuuuuuuuyyzzz";

    // ------------------------------------------------------------ from a crash or a save

    /// <summary>The cell a crash log names. A log from an older load order can name a wrong one by its number, so the name in
    /// the log must fit too; if it does not, the name is looked for.</summary>
    internal Found FromCrash(IEnumerable<CrashObject> near)
    {
        var asked = new List<string>();
        foreach (var o in near)
        {
            if (string.IsNullOrWhiteSpace(o.Cell) && string.IsNullOrWhiteSpace(o.CellId)) continue;
            var name = Plain(o.Cell);
            if (uint.TryParse(o.CellId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) && _index.KeyOfRunning(id) is var key &&
                key != XfixLoadOrder.None && _cells.TryGetValue(key, out var c) && c.Kind != PlaceCell.NoGrid &&
                (name.Length == 0 || name == Plain(CellName(c)) || name == Plain(CellEditorId(c)))) return new Found(c, [], 0, "");
            if (name.Length > 0 && !asked.Contains(o.Cell!)) asked.Add(o.Cell!);
        }
        if (asked.Count == 0) return new Found("The crash log names no cell.");
        foreach (var name in asked)
            if (OnName(name) is var f && (f.Cell != null || f.Count > 0)) return f;
        return new Found($"The crash log names the cell \"{asked[0]}\". This list has no such cell: the log may be from another list.");
    }

    /// <summary>A save's header has only the name of the place, never the cell, so this always offers and never answers.</summary>
    internal Found FromSave(string location)
    {
        if (string.IsNullOrWhiteSpace(location)) return new Found("The save names no place.");
        var f = OnName(location.Trim());
        if (f.Cell is { } c) f = Several([Match(c)], "");
        return f with
        {
            Say = f.Count == 0 ? $"The save was made in \"{location.Trim()}\". No place of this list has that name."
                : $"The save was made in \"{location.Trim()}\". A save's header does not name the cell. Pick the one you mean.",
        };
    }
}
