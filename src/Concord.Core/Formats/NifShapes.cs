using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>The names of a NIF's shapes. Reads the header (version 20.2.0.7, Skyrim LE and SE) and of each shape block only
/// its name; null when the file is another version or its header does not add up.</summary>
public static class NifShapes
{
    static NifShapes() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static readonly HashSet<string> ShapeTypes = ["NiTriShape", "NiTriStrips", "BSTriShape", "BSDynamicTriShape", "BSSubIndexTriShape",
        "BSLODTriShape", "BSMeshLODTriShape", "BSSegmentedTriShape"];

    public static List<string>? Read(Stream s)
    {
        try { return Parse(s); }
        catch (Exception e) when (e is EndOfStreamException or ArgumentException or OverflowException) { return null; }
    }

    private static List<string>? Parse(Stream s)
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
                if (name != uint.MaxValue) result.Add(strings[name]);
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
