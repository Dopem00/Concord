using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>One game setting (GMST) or global variable (GLOB) as one plugin sets it. Kind "gmst" / "glob"; Value as the
/// game reads it (float, int, bool 0/1, text; a localized plugin's text is a string id: "lstring 1234"); Type: GMST by
/// its EditorID's first letter (f, i, b, s, u), GLOB by FNAM (f float, s short, l long).</summary>
public sealed record GameForm(string Kind, string EditorId, uint FormId, string Value, string Type);

/// <summary>Reads only the GMST and GLOB top groups of a plugin: every other group is skipped by its size, so a large
/// plugin costs a few dozen seeks. Compressed records are inflated. Record contents beyond these two types are
/// houseCARL's job (Esp.cs: header only).</summary>
public static class EspGameForms
{
    private const uint Grup = 0x50555247, Gmst = 0x54534D47, Glob = 0x424F4C47; // "GRUP", "GMST", "GLOB"
    private const uint FlagCompressed = 0x00040000;

    static EspGameForms() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static List<GameForm> Read(string path)
    {
        var list = new List<GameForm>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
        var head = new byte[24];
        if (fs.Length < 24 || fs.Read(head, 0, 24) != 24 || BinaryPrimitives.ReadUInt32LittleEndian(head) != 0x34534554) // "TES4"
            throw new InvalidDataException($"not a Skyrim plugin: {path}");
        var localized = (BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8)) & 0x80) != 0;
        var pos = 24L + BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
        while (pos + 24 <= fs.Length)
        {
            fs.Position = pos;
            if (fs.Read(head, 0, 24) != 24) break;
            if (BinaryPrimitives.ReadUInt32LittleEndian(head) != Grup) break; // a top level holds only groups
            var size = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            var label = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
            if (size < 24 || pos + size > fs.Length) break;
            if (label is Gmst or Glob)
            {
                var body = new byte[size - 24];
                if (fs.Read(body, 0, body.Length) != body.Length) break;
                Records(body, label == Gmst ? "gmst" : "glob", localized, list);
            }
            pos += size;
        }
        return list;
    }

    private static void Records(byte[] g, string kind, bool localized, List<GameForm> into)
    {
        var i = 0;
        while (i + 24 <= g.Length)
        {
            var type = BinaryPrimitives.ReadUInt32LittleEndian(g.AsSpan(i));
            var size = EspRecords.Size(g.AsSpan(i + 4));
            if (type == Grup) { i += Math.Max(24, size); continue; }
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(g.AsSpan(i + 8));
            var id = BinaryPrimitives.ReadUInt32LittleEndian(g.AsSpan(i + 12));
            if (i + 24 + size > g.Length) break;
            var data = g.AsSpan(i + 24, size).ToArray();
            i += 24 + size;
            if ((flags & 0x20) != 0) continue; // deleted
            if ((flags & FlagCompressed) != 0 && data.Length >= 4)
                try
                {
                    using var z = new ZLibStream(new MemoryStream(data, 4, data.Length - 4), CompressionMode.Decompress);
                    var outp = new MemoryStream();
                    z.CopyTo(outp);
                    data = outp.ToArray();
                }
                catch (InvalidDataException) { continue; }
            if (Parse(data, kind, id, localized) is { } f) into.Add(f);
        }
    }

    private static GameForm? Parse(byte[] d, string kind, uint id, bool localized)
    {
        string? edid = null;
        byte[]? value = null;
        char globType = 'f';
        var i = 0;
        var big = 0;
        while (i + 6 <= d.Length)
        {
            var typ = Encoding.ASCII.GetString(d, i, 4);
            int len = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(i + 4));
            if (big > 0) { len = big; big = 0; }
            if (i + 6 + len > d.Length) break;
            var v = d.AsSpan(i + 6, len);
            switch (typ)
            {
                case "XXXX" when len == 4: big = (int)BinaryPrimitives.ReadUInt32LittleEndian(v); break;
                case "EDID": edid = Z(v); break;
                case "DATA" when kind == "gmst": value = v.ToArray(); break;
                case "FNAM" when kind == "glob" && len >= 1: globType = (char)v[0]; break;
                case "FLTV" when kind == "glob": value = v.ToArray(); break;
            }
            i += 6 + len;
        }
        if (edid == null || value == null) return null;
        if (kind == "glob")
        {
            var f = value.Length >= 4 ? BinaryPrimitives.ReadSingleLittleEndian(value) : 0f;
            var t = globType switch { 's' => "short", 'l' => "long", _ => "float" };
            return new GameForm("glob", edid, id, t == "float" ? Num(f) : ((long)f).ToString(), t);
        }
        var prefix = char.ToLowerInvariant(edid[0]);
        string val = prefix switch
        {
            'f' when value.Length >= 4 => Num(BinaryPrimitives.ReadSingleLittleEndian(value)),
            'i' when value.Length >= 4 => BinaryPrimitives.ReadInt32LittleEndian(value).ToString(),
            'u' when value.Length >= 4 => BinaryPrimitives.ReadUInt32LittleEndian(value).ToString(),
            'b' when value.Length >= 1 => value[0] != 0 ? "1" : "0",
            's' when localized && value.Length >= 4 => "lstring " + BinaryPrimitives.ReadUInt32LittleEndian(value),
            's' => Z(value),
            _ => Convert.ToHexString(value),
        };
        return new GameForm("gmst", edid, id, val, prefix.ToString());
    }

    private static string Num(float f) => f.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    private static string Z(ReadOnlySpan<byte> v)
    {
        var n = v.IndexOf((byte)0);
        return Encoding.GetEncoding(1252).GetString(n >= 0 ? v[..n] : v);
    }
}
