using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

// What a record is and where it stands, from the records it points at.
public sealed partial class ClashStory
{
    private readonly ConcurrentDictionary<ulong, ClashVersion?> _versions = new();
    private readonly ConcurrentDictionary<int, Lazy<Dictionary<ulong, string>>> _routines = new();
    private readonly ConcurrentDictionary<int, Lazy<Dictionary<ulong, ClashLink>>> _placed = new();
    private readonly ConcurrentDictionary<ulong, Lazy<Dictionary<(int, int), ulong>>> _grids = new();

    /// <summary>The version of a record the game uses, read once.</summary>
    private ClashVersion? Used(ulong key) => key == XfixLoadOrder.None ? null : _versions.GetOrAdd(key, k => source.Find(k) is { } l ? _fields.Read(l) : null);

    private ClashThing Thing(ClashRow row, ClashLink[] links)
    {
        var name = Plain(row.Name);
        switch (row.Type)
        {
            case "REFR": return Placed(links);
            case "ACHR":
            {
                var who = Base(links) is { } b ? Named(Used(b)) : null;
                return new((who ?? "A person or creature") + Where(links), who ?? "This person", ThingKind.Person);
            }
            case "NPC_":
            {
                var at = links.Length > 0 && Stands(links[0].Plugin, Key(row.Id)) is { } there ? Where([there]) : "";
                return new((name ?? "Somebody without a name") + at, name ?? "This person", ThingKind.Person);
            }
            case "PACK":
            {
                var who = links.Select(l => Whose(l.Plugin, Key(row.Id))).FirstOrDefault(n => n != null);
                var about = string.Join(", ", new[] { Activity(row.EditorId ?? ""), links.Length > 0 ? Hours(links[0]) : null }.OfType<string>());
                return new($"A daily routine{(who == null ? "" : $" of {who}")}{(about == "" ? "" : $" ({about})")}", "The routine", Person: who);
            }
            case "CELL":
            {
                var place = name ?? (links.Length > 0 ? CellPlace(links[0]) : null);
                return new(place == null ? "A piece of land without a name" : name == null ? $"A piece of land near {place}" : $"The place {place}", "This place");
            }
            case "WRLD": return new(name == null ? "The settings of a whole area" : $"The settings of the area “{name}”", "This area");
            case "QUST": return new(name == null ? "A quest that runs in the background" : $"The quest “{name}”", "The quest");
            case "SCEN": return new("A scene where people talk or act together", "The scene");
            case "INFO": return new("Something a person says", "The line");
            case "DIAL": return new(name == null ? "Something people talk about" : $"Something people talk about: “{Short(name)}”", "The topic");
            case "LCTN": return new(name == null ? "A place on the map" : $"The place {name}", "The place");
            case "LAND": return new($"The ground{Where(links)}", "The ground");
            case "NAVM": return new($"A walking path{Where(links)}", "The path");
        }
        return name != null ? new($"{name} ({ClashReport.Kind(row.Type)})", name) : new($"Something without a name ({ClashReport.Kind(row.Type)})", "It");
    }

    private static string? Plain(string? s) => string.IsNullOrWhiteSpace(s) ? null : Tags().Replace(s, "").Trim() is { Length: > 0 } t ? t : null;
    private static string Short(string s) => s.Length > 60 ? s[..60].TrimEnd() + " ..." : s;
    /// <summary>The name in the game. The base game has a few things its makers left with the name "test".</summary>
    private static string? Named(ClashVersion? v) => Plain(v?.Name) is { } n && !n.Equals("test", StringComparison.OrdinalIgnoreCase) ? n : null;

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    // ---------------------------------------------------------------- a placed object

    private ulong? Base(ClashLink[] links) => links.Length > 0 && First(links[0], "NAME") is { Length: 4 } n ? source.Resolve(links[0].Plugin, BinaryPrimitives.ReadUInt32LittleEndian(n)) : null;

    /// <summary>The first subrecord of a kind in one version, null when it has none.</summary>
    private byte[]? First(ClashLink link, string sig) => source.Read(link)?.Sub(EspRecords.Sig(sig)) is { } d ? d.ToArray() : null;

    private ClashThing Placed(ClashLink[] links)
    {
        var where = Where(links);
        if (Base(links) is not { } key || Used(key) is not { } b) return new($"Something{where}", "It", ThingKind.Hidden);
        var (type, id, name) = (b.Type, b.EditorId ?? "", Named(b));
        bool Is(string part) => id.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (type is "IDLM" or "FURN")
        {
            foreach (var (part, spot, does) in Spots)
                if (Is(part)) return new($"A spot{where} where people {spot}", "The spot", ThingKind.Spot, does);
            if (Is("bed")) return new($"{A((name ?? "bed").ToLowerInvariant())}{where}", $"The {(name ?? "bed").ToLowerInvariant()}", ThingKind.Bed);
            if (Seats.FirstOrDefault(Is) is { } seat) return new($"{A((name ?? seat).ToLowerInvariant())}{where}", $"The {(name ?? seat).ToLowerInvariant()}", ThingKind.Seat);
            return name != null ? new($"{A(name)}{where}", $"The {name.ToLowerInvariant()}") : new($"A spot{where} where people stop and do something", "The spot", ThingKind.Spot, "does something");
        }
        if (Is("Marker")) return new($"An invisible marker{where}", "The marker", ThingKind.Hidden);
        if (type == "ACTI" && name == null) return new($"An invisible trigger{where}", "The trigger", ThingKind.Hidden);
        var noun = name ?? Nouns.GetValueOrDefault(type) ?? "thing";
        var seen = name == null && type is "STAT" or "MSTT" or "TREE" ? Scenery(id) : null;
        return new($"{A(noun)}{(seen == null ? "" : $" (“{seen}”)")}{where}", $"The {noun}");
    }

    private static string Upper(string s) => char.ToUpperInvariant(s[0]) + s[1..];
    private static string A(string word) => Owned().IsMatch(word) ? Upper(word) : ("aeiouAEIOU".Contains(word[0]) ? "An " : "A ") + word;

    /// <summary>"The Lady Stone", "Ysgramor's Tomb": no "a" before it.</summary>
    [GeneratedRegex(@"^(the|an?) |['’]s\b", RegexOptions.IgnoreCase)]
    private static partial Regex Owned();

    /// <summary>What people do at an idle marker, by words in its editor id. The first that fits counts.</summary>
    private static readonly (string Part, string Spot, string Does)[] Spots =
    [
        ("RailLean", "lean on a railing", "leans on the railing"), ("TableLean", "lean on a table", "leans on the table"), ("LeanTable", "lean on a table", "leans on the table"),
        ("CounterLean", "lean on a counter", "leans on the counter"), ("BarLean", "lean on a counter", "leans on the counter"), ("Lean", "lean on a wall", "leans on the wall"),
        ("SitLedge", "sit on a ledge", "sits on the ledge"), ("LedgeSit", "sit on a ledge", "sits on the ledge"), ("SitCross", "sit on the ground", "sits on the ground"),
        ("SitGround", "sit on the ground", "sits on the ground"), ("Sweep", "sweep the floor", "sweeps the floor"), ("Pray", "pray", "prays"), ("WarmHands", "warm their hands", "warms up"),
        ("WarmArms", "warm up", "warms up"), ("Beggar", "beg", "begs"), ("TableExamine", "look at something on a table", "looks at something on the table"),
        ("WallExamine", "look at something on a wall", "looks at something on the wall"), ("PickaxeMin", "dig for ore", "digs for ore"), ("ChopWood", "chop wood", "chops wood"),
        ("BucketCarry", "fetch water with a bucket", "fetches water"), ("HammerWall", "hammer on a wall", "hammers on the wall"), ("WoodChop", "chop wood", "chops wood"), ("Tanning", "tan leather", "tans leather"),
    ];
    private static readonly string[] Seats = ["chair", "bench", "stool", "throne"];
    private static readonly Dictionary<string, string> Nouns = new(StringComparer.Ordinal)
    {
        ["STAT"] = "piece of scenery", ["MSTT"] = "piece of scenery", ["TREE"] = "tree or bush", ["LIGH"] = "light", ["DOOR"] = "door", ["CONT"] = "container", ["FLOR"] = "plant",
        ["SOUN"] = "sound", ["TXST"] = "mark on a wall or floor", ["LVLI"] = "random item", ["LVLN"] = "random enemy", ["WEAP"] = "weapon", ["ARMO"] = "piece of armor",
        ["BOOK"] = "book", ["MISC"] = "thing to pick up", ["ALCH"] = "food or potion", ["INGR"] = "plant or ingredient", ["ACTI"] = "thing to use",
    };

    /// <summary>"RiftenStoneWall02" as "riften stone wall", null when there is nothing to read in it.</summary>
    private static string? Scenery(string id) =>
        string.Join(' ', Words().Matches(id).Select(m => m.Value).Where(w => w.Length > 2)).ToLowerInvariant() is { Length: > 0 } words ? words : null;

    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+")]
    private static partial Regex Words();

    // ---------------------------------------------------------------- where

    private const float CellSize = 4096;
    /// <summary>How many squares away a named place is still "near".</summary>
    private const int Near = 4;
    private const string Skyrim = "00003C:Skyrim.esm";

    /// <summary>" in The Bee and Barb", " near Riverwood", "" when nothing names it. Asks the version that placed it.</summary>
    private string Where(ClashLink[] links)
    {
        if (links.Length == 0 || links[0].Head.Parent == 0) return "";
        var l = links[0];
        var cell = Used(source.Resolve(l.Plugin, l.Head.Parent));
        if (l.Head.World == 0) return (Named(cell) ?? LocationOf(cell)) is { } inside ? $" in {inside}" : " indoors";
        var world = source.Resolve(l.Plugin, l.Head.World);
        var name = Named(Used(world));
        // a town with walls is a world of its own
        if (name != null && source.Id(world) != Skyrim) return $" in {name}";
        var near = LocationOf(cell) ?? (First(l, "DATA") is { Length: 24 } d
            ? NearestPlace(world, BinaryPrimitives.ReadSingleLittleEndian(d), BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(4))) : null);
        return near != null ? $" near {near}" : name != null ? $" somewhere in {name}" : " outdoors";
    }

    /// <summary>The name of the place a cell belongs to.</summary>
    private string? LocationOf(ClashVersion? cell) => cell != null && cell["XLCN"] is [{ Data.Length: 4 } x, ..] ? Named(Used(source.Resolve(cell.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(x.Data)))) : null;

    private string? CellPlace(ClashLink l) => LocationOf(_fields.Read(l)) ?? (l.Head.World != 0 && First(l, "XCLC") is { Length: >= 8 } at
        ? NearestPlace(source.Resolve(l.Plugin, l.Head.World), (BinaryPrimitives.ReadInt32LittleEndian(at) + 0.5f) * CellSize, (BinaryPrimitives.ReadInt32LittleEndian(at.AsSpan(4)) + 0.5f) * CellSize) : null);

    private string? NearestPlace(ulong world, float x, float y)
    {
        if (world == XfixLoadOrder.None) return null;
        var grid = _grids.GetOrAdd(world, w => new(() => Grid(w))).Value;
        int cx = (int)MathF.Floor(x / CellSize), cy = (int)MathF.Floor(y / CellSize);
        return Enumerable.Range(-Near, 2 * Near + 1).SelectMany(dx => Enumerable.Range(-Near, 2 * Near + 1).Select(dy => (dx, dy))).OrderBy(d => d.dx * d.dx + d.dy * d.dy)
            .Select(d => grid.TryGetValue((cx + d.dx, cy + d.dy), out var place) ? Named(Used(place)) : null).FirstOrDefault(n => n != null);
    }

    /// <summary>The squares of a world that belong to a place, as the plugin that made the world has them.</summary>
    private Dictionary<(int, int), ulong> Grid(ulong world)
    {
        var grid = new Dictionary<(int, int), ulong>();
        var p = XfixLoadOrder.PluginOf(world);
        foreach (var l in source.OfType(p, "CELL"))
            if (l.Head.World != 0 && source.Resolve(p, l.Head.World) == world && First(l, "XLCN") is { Length: 4 } x && First(l, "XCLC") is { Length: >= 8 } at)
                grid[(BinaryPrimitives.ReadInt32LittleEndian(at), BinaryPrimitives.ReadInt32LittleEndian(at.AsSpan(4)))] = source.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(x));
        return grid;
    }

    /// <summary>The first spot in a plugin where a person stands.</summary>
    private ClashLink? Stands(int plugin, ulong? person)
    {
        if (person is not { } key) return null;
        return _placed.GetOrAdd(plugin, p => new(() =>
        {
            var at = new Dictionary<ulong, ClashLink>();
            foreach (var l in source.OfType(p, "ACHR"))
                if (First(l, "NAME") is { Length: 4 } n) at.TryAdd(source.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(n)), l);
            return at;
        })).Value.TryGetValue(key, out var link) ? link : null;
    }

    // ---------------------------------------------------------------- daily routines

    /// <summary>Who follows a routine in a plugin: a person, or somebody in a quest.</summary>
    private string? Whose(int plugin, ulong? routine)
    {
        if (routine is not { } key) return null;
        return _routines.GetOrAdd(plugin, p => new(() =>
        {
            var whose = new Dictionary<ulong, string>();
            foreach (var (type, sig) in new[] { ("NPC_", EspRecords.Sig("PKID")), ("QUST", EspRecords.Sig("ALPC")) })
                foreach (var l in source.OfType(p, type))
                {
                    if (source.Read(l) is not { } r || !r.Has(sig) || Named(_fields.Read(l)) is not { } name) continue;
                    foreach (var (s, d) in r.Subs())
                        if (s == sig && d.Length >= 4)
                            whose.TryAdd(source.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(d.Span)), type == "NPC_" ? name : $"somebody in the quest “{name}”");
                }
            return whose;
        })).Value.GetValueOrDefault(key);
    }

    private static string? Activity(string id) =>
        id.Contains("Sleep", StringComparison.OrdinalIgnoreCase) ? "sleeping" : Eating().IsMatch(id) ? "eating" : id.Contains("Sandbox", StringComparison.OrdinalIgnoreCase) ? "free time" : null;

    [GeneratedRegex("Eat(?![a-z])|Dinner|Lunch|Breakfast")]
    private static partial Regex Eating();

    private string? Hours(ClashLink l)
    {
        if (First(l, "PSDT") is not { Length: >= 12 } s) return null;
        int from = (sbyte)s[3], minutes = BinaryPrimitives.ReadInt32LittleEndian(s.AsSpan(8));
        return from is < 0 or > 23 || minutes is < 60 or >= 24 * 60 ? null : $"from {from}:00 to {(from + minutes / 60) % 24}:00";
    }
}
