using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Concord.Core.Navmesh.NaviPatch;

/// <summary>Record and subrecord signatures and flags of a Skyrim SE / AE plugin, as little-endian uint32s.</summary>
public static class NaviSig
{
    public static readonly uint Tes4 = Of("TES4"), Grup = Of("GRUP"), Navi = Of("NAVI"), Navm = Of("NAVM"), Nver = Of("NVER"),
        Nvmi = Of("NVMI"), Nvpp = Of("NVPP"), Nvsi = Of("NVSI"), Nvnm = Of("NVNM"), Xxxx = Of("XXXX"), Hedr = Of("HEDR"),
        Mast = Of("MAST"), Data = Of("DATA"), Cnam = Of("CNAM"), Snam = Of("SNAM");

    public const uint FMaster = 0x1, FDeleted = 0x20, FLocalized = 0x80, FLight = 0x200, FCompressed = 0x40000;

    /// <summary>The NAVI record's FormID in Skyrim.esm (one NAVI per game; every plugin's NAVI overrides it).</summary>
    public const uint NaviObjectId = 0x012FB4;

    /// <summary>NVER of Skyrim SE / AE.</summary>
    public const uint NverSse = 12;

    public static uint Of(string s) => (uint)(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24);
    public static string Name(uint sig) => Encoding.ASCII.GetString(BitConverter.GetBytes(sig));
}

/// <summary>One subrecord: its signature and payload (an XXXX-prefixed large field arrives already joined).</summary>
public sealed record NaviSub(uint Sig, byte[] Data)
{
    public string Name => NaviSig.Name(Sig);
}

/// <summary>Subrecord framing: read a record body exactly (every byte accounted for) and write it back, with the XXXX
/// prefix for a payload over 65,535 bytes. Parse -> Write is byte-exact for a body written this way.</summary>
public static class NaviFraming
{
    /// <summary>The subrecords of a record body. <paramref name="error"/> says where the framing broke (a field past the
    /// end, bytes left over); the fields before the break are returned.</summary>
    public static List<NaviSub> Read(ReadOnlySpan<byte> d, out string? error)
    {
        var list = new List<NaviSub>();
        error = null;
        var i = 0;
        uint? big = null;
        while (i < d.Length)
        {
            if (i + 6 > d.Length) { error = $"{d.Length - i} stray byte(s) at the end of the record (offset {i})"; break; }
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(d[i..]);
            int len = BinaryPrimitives.ReadUInt16LittleEndian(d[(i + 4)..]);
            i += 6;
            if (sig == NaviSig.Xxxx)
            {
                if (len != 4 || i + 4 > d.Length) { error = $"XXXX field of size {len} at offset {i - 6}"; break; }
                big = BinaryPrimitives.ReadUInt32LittleEndian(d[i..]);
                i += 4;
                continue;
            }
            if (big is { } b) { len = checked((int)b); big = null; }
            if (i + len > d.Length) { error = $"{NaviSig.Name(sig)} of {len} bytes runs past the record's end (offset {i - 6})"; break; }
            list.Add(new NaviSub(sig, d.Slice(i, len).ToArray()));
            i += len;
        }
        if (error == null && big != null) error = "XXXX with no field after it";
        return list;
    }

    public static void Write(BinaryWriter w, uint sig, ReadOnlySpan<byte> data)
    {
        if (data.Length > ushort.MaxValue)
        {
            w.Write(NaviSig.Xxxx); w.Write((ushort)4); w.Write((uint)data.Length);
            w.Write(sig); w.Write((ushort)0);
        }
        else { w.Write(sig); w.Write((ushort)data.Length); }
        w.Write(data);
    }

    public static byte[] Encode(IEnumerable<NaviSub> subs)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        foreach (var s in subs) Write(w, s.Sig, s.Data);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>A record's body: inflated when the record is compressed (uint32 size, then zlib).</summary>
    public static byte[] Body(ReadOnlySpan<byte> raw, uint flags)
    {
        if ((flags & NaviSig.FCompressed) == 0) return raw.ToArray();
        if (raw.Length < 4) throw new InvalidDataException("compressed record shorter than its size field");
        var size = BinaryPrimitives.ReadUInt32LittleEndian(raw);
        using var z = new ZLibStream(new MemoryStream(raw[4..].ToArray()), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        z.CopyTo(ms);
        if (ms.Length != size) throw new InvalidDataException($"compressed record inflates to {ms.Length} bytes, its header says {size}");
        return ms.ToArray();
    }

    /// <summary>A zero-terminated Windows-1252 string field.</summary>
    public static byte[] ZString(string s)
    {
        var b = Encoding.Latin1.GetBytes(s);
        var r = new byte[b.Length + 1];
        b.CopyTo(r, 0);
        return r;
    }

    public static string FromZString(byte[] d) => Encoding.Latin1.GetString(d).TrimEnd('\0');
}
