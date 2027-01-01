using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>The names of a NIF's shapes, and the points of the moving ones. Reads the header (version 20.2.0.7, Skyrim LE and
/// SE) and of each shape block only what is asked; null when the file is another version or its header does not add up.</summary>
public static class NifShapes
{
    static NifShapes() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static readonly HashSet<string> ShapeTypes = ["NiTriShape", "NiTriStrips", "BSTriShape", "BSDynamicTriShape", "BSSubIndexTriShape",
        "BSLODTriShape", "BSMeshLODTriShape", "BSSegmentedTriShape"];

    public static List<string>? Read(Stream s) => Tried(s, null);

    /// <summary>The points of each BSDynamicTriShape (the shape a baked face is stored in) by its name: x, y, z of each vertex,
    /// one after the other. A shape whose block does not add up is left out.</summary>
    public static Dictionary<string, float[]>? Points(Stream s)
    {
        var points = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        return Tried(s, (type, name, at, size) =>
        {
            if (type == "BSDynamicTriShape" && Dynamic(s, at, size) is { } p) points[name] = p;
        }) != null ? points : null;
    }

    private static List<string>? Tried(Stream s, Action<string, string, long, uint>? each)
    {
        try { return Parse(s, each); }
        catch (Exception e) when (e is EndOfStreamException or ArgumentException or OverflowException) { return null; }
    }

    /// <summary>The points stand at the block's end, four numbers each, behind their size in bytes.</summary>
    private static float[]? Dynamic(Stream s, long at, uint size)
    {
        s.Position = at + 4;
        // past the extra data's links: controller, flags, transform, collision, bounds, skin, shader, alpha, vertex layout, triangles
        var count = at + 4 + 4L + 4L * U32(s) + 100 + 2;
        if (count + 2 > at + size) return null;
        s.Position = count;
        var n = U16(s);
        if (n == 0 || count + 2 + 4 + 16L * n > at + size) return null;
        s.Position = at + size - 16L * n - 4;
        if (U32(s) != 16u * n) return null;
        var raw = new byte[16 * n];
        s.ReadExactly(raw);
        var p = new float[3 * n];
        for (var i = 0; i < p.Length; i++) p[i] = BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(i / 3 * 16 + i % 3 * 4));
        return p;
    }

    private static List<string>? Parse(Stream s, Action<string, string, long, uint>? each)
    {
        for (var i = 0; ; i++)
        {
            var c = s.ReadByte();
            if (c < 0 || i > 80) return null;
            if (c == '\n') break;
        }
        if (U32(s) != 0x14020007) return null;
        s.Position++; // endian
        var userVersion = U32(s);
        var numBlocks = Count(s, 6);
        if (userVersion >= 10)
        {
            var bsver = U32(s);
            Short(s); // author
            if (bsver > 130) s.Position += 4;
            if (bsver < 131) Short(s); // process script
            Short(s); // export script
            if (bsver >= 103) Short(s); // max filepath
        }
        var types = new string[U16(s)];
        for (var i = 0; i < types.Length; i++) types[i] = Sized(s);
        var typeIdx = new int[numBlocks];
        for (var i = 0; i < numBlocks; i++) typeIdx[i] = U16(s) & 0x7FFF;
        var sizes = new uint[numBlocks];
        for (var i = 0; i < numBlocks; i++) sizes[i] = U32(s);
        var strings = new string[Count(s, 4)];
        s.Position += 4; // max string length
        for (var i = 0; i < strings.Length; i++) strings[i] = Sized(s);
        var at = 4L * U32(s) + s.Position; // past the groups
        var result = new List<string>();
        for (var i = 0; i < numBlocks; i++)
        {
            if (typeIdx[i] >= types.Length || at + sizes[i] > s.Length) return null;
            if (ShapeTypes.Contains(types[typeIdx[i]]))
            {
                s.Position = at;
                var name = U32(s);
                if (name != uint.MaxValue && name >= strings.Length) return null;
                if (name != uint.MaxValue)
                {
                    result.Add(strings[name]);
                    each?.Invoke(types[typeIdx[i]], strings[name], at, sizes[i]);
                }
            }
            at += sizes[i];
        }
        return result;
    }

    /// <summary>A count of things of at least that many bytes each: one the file has no room for is a damaged header.</summary>
    private static int Count(Stream s, int each)
    {
        var n = U32(s);
        return n * (long)each <= s.Length ? (int)n : throw new ArgumentException("a count past the end of the file");
    }

    private static ushort U16(Stream s)
    {
        Span<byte> b = stackalloc byte[2];
        s.ReadExactly(b);
        return BinaryPrimitives.ReadUInt16LittleEndian(b);
    }

    private static uint U32(Stream s)
    {
        Span<byte> b = stackalloc byte[4];
        s.ReadExactly(b);
        return BinaryPrimitives.ReadUInt32LittleEndian(b);
    }

    private static void Short(Stream s)
    {
        var n = s.ReadByte();
        s.Position += Math.Max(n, 0);
    }

    private static string Sized(Stream s)
    {
        var b = new byte[Count(s, 1)];
        s.ReadExactly(b);
        return Encoding.GetEncoding(1252).GetString(b).TrimEnd('\0');
    }
}
