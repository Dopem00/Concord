using System.IO.Compression;
using System.Text;
using Concord.Core.Formats;

namespace Concord.Tests;

/// <summary>Deep speed round (18 Dec): a plugin's record census is read from the plugin file (EspCensus) instead of two
/// houseCARL aggregate calls per plugin (~525 s on 3,687 plugins, now ~1 s); the counts equal houseCARL's on that list.</summary>
public static class CensusSpeedTests
{
    [Test]
    public static void Census_counts_own_records_as_defined_and_masters_records_as_overrides()
    {
        var p = Plugin(["Skyrim.esm"],
            Group("NPC_", Record("NPC_", 0x00000801), Record("NPC_", 0x00000802), Record("NPC_", 0x01000803)),
            Group("WEAP", Record("WEAP", 0x00012EB7)));
        var (defined, touched) = EspCensus.Count(p)!.Value;
        Assert.Equal("Npc=1", Text(defined), "the record of the plugin's own index is defined; master 0's are not");
        Assert.Equal("Npc=3 Weapon=1", Text(touched), "every record counts as touched, by its type name");
    }

    [Test]
    public static void Census_names_game_settings_and_globals_by_their_value()
    {
        var p = Plugin([],
            Group("GMST", Record("GMST", 0x800, Sub("EDID", "fFoo\0")), Record("GMST", 0x801, Sub("EDID", "iBar\0")),
                Record("GMST", 0x802, Sub("EDID", "sBaz\0"))),
            Group("GLOB", Record("GLOB", 0x803, Sub("EDID", "G1\0"), Sub("FNAM", "s")),
                Record("GLOB", 0x804, Sub("EDID", "G2\0"), Sub("FNAM", "l")),
                Compressed("GLOB", 0x805, Sub("EDID", "G3\0"), Sub("FNAM", "f"))));
        var (defined, _) = EspCensus.Count(p)!.Value;
        Assert.Equal("GameSettingFloat=1 GameSettingInt=1 GameSettingString=1 GlobalFloat=1 GlobalInt=1 GlobalShort=1", Text(defined),
            "GMST by the EditorID's letter, GLOB by FNAM (a compressed body too)");
    }

    [Test]
    public static void Census_orders_like_houseCARLs_aggregate()
    {
        var p = Plugin([], Group("KYWD", Record("KYWD", 0x800)), Group("STAT", Record("STAT", 0x801), Record("STAT", 0x802)),
            Group("ACTI", Record("ACTI", 0x803)));
        var (defined, _) = EspCensus.Count(p)!.Value;
        Assert.Equal("Static,Activator,Keyword", string.Join(",", defined.Keys), "most first, ties by name");
    }

    [Test]
    public static void Census_leaves_out_a_persistent_cell_after_the_exterior_blocks()
    {
        // the record library reads a world's persistent cell only before its blocks (Dousing Off - Lux Orbis Patch.esp)
        var world = Group(0x3C, 1,
            Group(0, 4, Group(0, 5, Record("CELL", 0x01000900), Group(0x01000900, 6, Group(0x01000900, 9, Record("REFR", 0x801))))),
            Record("CELL", 0x01000D74), Group(0x01000D74, 6, Group(0x01000D74, 8, Record("REFR", 0x802), Record("REFR", 0x803))));
        var p = Plugin(["Skyrim.esm"], Group("WRLD", Record("WRLD", 0x0100003C), world));
        var (_, touched) = EspCensus.Count(p)!.Value;
        Assert.Equal("Cell=1 PlacedObject=1 Worldspace=1", Text(touched), "the late persistent cell and its references are not counted");

        var early = Group(0x3C, 1, Record("CELL", 0x01000D74), Group(0x01000D74, 6, Group(0x01000D74, 8, Record("REFR", 0x802))),
            Group(0, 4, Group(0, 5, Record("CELL", 0x01000900))));
        (_, touched) = EspCensus.Count(Plugin(["Skyrim.esm"], Group("WRLD", Record("WRLD", 0x0100003C), early)))!.Value;
        Assert.Equal("Cell=2 PlacedObject=1 Worldspace=1", Text(touched), "a persistent cell before the blocks counts");
    }

    [Test]
    public static void Census_gives_up_on_what_it_cannot_read()
    {
        Assert.Null(EspCensus.Count(Encoding.ASCII.GetBytes("not a plugin at all, no")), "not a plugin");
        var p = Plugin([], Group("NPC_", Record("NPC_", 0x800)));
        Assert.Null(EspCensus.Count(p[..^3]), "a cut file");
        Assert.Null(EspCensus.Count(Plugin([], Group("XXXX", Record("XXXX", 0x800)))), "a type the record library does not know");
    }

    private static string Text(Dictionary<string, int> d) =>
        string.Join(" ", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

    private static byte[] Plugin(string[] masters, params byte[][] body)
    {
        var header = masters.SelectMany(m => Sub("MAST", m + "\0").Concat(Sub("DATA", "\0\0\0\0\0\0\0\0"))).ToArray();
        return Record("TES4", 0, header).Concat(body.SelectMany(b => b)).ToArray();
    }

    private static byte[] Sub(string sig, string value)
    {
        var v = Encoding.ASCII.GetBytes(value);
        return Encoding.ASCII.GetBytes(sig).Concat(BitConverter.GetBytes((ushort)v.Length)).Concat(v).ToArray();
    }

    private static byte[] Record(string sig, uint formId, params byte[][] subs) => Record(sig, formId, subs.SelectMany(s => s).ToArray());

    private static byte[] Record(string sig, uint formId, byte[] body, uint flags = 0) =>
        Encoding.ASCII.GetBytes(sig).Concat(BitConverter.GetBytes((uint)body.Length)).Concat(BitConverter.GetBytes(flags))
            .Concat(BitConverter.GetBytes(formId)).Concat(new byte[8]).Concat(body).ToArray();

    private static byte[] Compressed(string sig, uint formId, params byte[][] subs)
    {
        var raw = subs.SelectMany(s => s).ToArray();
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw);
        return Record(sig, formId, BitConverter.GetBytes((uint)raw.Length).Concat(ms.ToArray()).ToArray(), 0x40000);
    }

    private static byte[] Group(string label, params byte[][] content) =>
        Group(BitConverter.ToUInt32(Encoding.ASCII.GetBytes(label)), 0, content);

    private static byte[] Group(uint label, int type, params byte[][] content)
    {
        var body = content.SelectMany(c => c).ToArray();
        return Encoding.ASCII.GetBytes("GRUP").Concat(BitConverter.GetBytes((uint)(24 + body.Length))).Concat(BitConverter.GetBytes(label))
            .Concat(BitConverter.GetBytes(type)).Concat(new byte[8]).Concat(body).ToArray();
    }
}
