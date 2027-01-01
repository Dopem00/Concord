using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>The texture paths a NIF names: every BSShaderTextureSet's slots and a BSEffectShaderProperty's source and
/// greyscale textures (the two texture fields an effect shader has in Skyrim). Reads the NIF header (version 20.2.0.7,
/// Skyrim LE and SE) for the block types and sizes and then only those blocks; any other NIF version, or a header that does
/// not add up, gives null ("could not read", as Duke's script logs it).</summary>
public static class NifTextures
{
    static NifTextures() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static List<string>? Read(byte[] nif)
    {
        try { return Parse(nif); }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException) { return null; }
    }

    private static List<string>? Parse(byte[] b)
    {
        var nl = Array.IndexOf(b, (byte)'\n');
        if (nl < 0 || nl > 80) return null;
        var p = nl + 1;
        var version = U32(b, ref p);
        if (version != 0x14020007) return null;
        p++; // endian
        var userVersion = U32(b, ref p);
        var numBlocks = (int)U32(b, ref p);
        uint bsver = 0;
        if (userVersion >= 10)
        {
            bsver = U32(b, ref p);
            p += 1 + b[p]; // author
            if (bsver > 130) p += 4;
            if (bsver < 131) p += 1 + b[p]; // process script
            p += 1 + b[p]; // export script
            if (bsver >= 103) p += 1 + b[p]; // max filepath
        }
        var numTypes = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(p));
        p += 2;
        var types = new string[numTypes];
        for (var i = 0; i < numTypes; i++) types[i] = Sized(b, ref p);
        var typeIdx = new int[numBlocks];
        for (var i = 0; i < numBlocks; i++) { typeIdx[i] = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(p)) & 0x7FFF; p += 2; }
        var sizes = new int[numBlocks];
        for (var i = 0; i < numBlocks; i++) sizes[i] = (int)U32(b, ref p);
        var numStrings = (int)U32(b, ref p);
        p += 4; // max string length
        for (var i = 0; i < numStrings; i++) p += 4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p));
        var numGroups = (int)U32(b, ref p);
        p += 4 * numGroups;
        var result = new List<string>();
        for (var i = 0; i < numBlocks; i++)
        {
            var start = p;
            if (typeIdx[i] >= types.Length) return null;
            switch (types[typeIdx[i]])
            {
                case "BSShaderTextureSet":
                {
                    var n = (int)U32(b, ref p);
                    for (var t = 0; t < n; t++) result.Add(Sized(b, ref p));
                    break;
                }
                case "BSEffectShaderProperty":
                {
                    p += 4; // name
                    var extra = (int)U32(b, ref p);
                    p += 4 * extra + 4; // extra data refs, controller
                    p += 8 + 16; // shader flags 1 + 2, UV offset + scale
                    result.Add(Sized(b, ref p));
                    p += 4 + 16 + 16 + 4 + 4; // clamp mode bytes, falloff, base color, color scale, soft falloff depth
                    result.Add(Sized(b, ref p));
                    if (bsver >= 130) { result.Add(Sized(b, ref p)); result.Add(Sized(b, ref p)); result.Add(Sized(b, ref p)); }
                    break;
                }
            }
            p = start + sizes[i];
        }
        return result.Where(t => t.Trim().Length > 0).ToList();
    }

    private static uint U32(byte[] b, ref int p)
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p));
        p += 4;
        return v;
    }

    private static string Sized(byte[] b, ref int p)
    {
        var n = (int)U32(b, ref p);
        if (n < 0 || p + n > b.Length) throw new ArgumentOutOfRangeException(nameof(b));
        var s = Encoding.GetEncoding(1252).GetString(b, p, n).TrimEnd('\0');
        p += n;
        return s;
    }
}
