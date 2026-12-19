using System.IO.Compression;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>The script names in one record's VMAD, read straight from the plugin file. A fallback for the few records
/// houseCARL (Mutagen) cannot parse (field report 21 Oct finding 5: 2 of 1.6M records, both quests whose VMAD fragment
/// part trips it). Only the script list is read: names, then each property skipped by its type, so a damaged
/// fragment / alias section after it does not matter.</summary>
public static class EspVmad
{
    /// <param name="formId">"XXXXXX:Defining.esp", as houseCARL writes it.</param>
    /// <returns>The script names, or null when the record or its VMAD is not in the file.</returns>
    public static List<string>? Scripts(string path, string type, string formId)
    {
        var colon = formId.IndexOf(':');
        if (colon != 6 || !uint.TryParse(formId[..6], System.Globalization.NumberStyles.HexNumber, null, out var obj)) return null;
        var definer = formId[(colon + 1)..];
        var header = EspHeader.Read(path);
        var index = header.Masters.FindIndex(m => m.Equals(definer, StringComparison.OrdinalIgnoreCase));
        if (index < 0) index = header.Masters.Count;   // the file's own record
        var local = ((uint)index << 24) | obj;
        var data = File.ReadAllBytes(path);
        var pos = 24 + (int)BitConverter.ToUInt32(data, 4);   // past the TES4 record
        var sig = Encoding.ASCII.GetBytes(type);
        while (pos + 24 <= data.Length)
        {
            var size = (int)BitConverter.ToUInt32(data, pos + 4);
            if (!data.AsSpan(pos, 4).SequenceEqual("GRUP"u8)) return null;
            if (data.AsSpan(pos + 8, 4).SequenceEqual(sig) && BitConverter.ToInt32(data, pos + 12) == 0)
                return Find(data, pos + 24, pos + size, sig, local);
            pos += size;
        }
        return null;
    }

    private static List<string>? Find(byte[] data, int pos, int end, byte[] sig, uint local)
    {
        while (pos + 24 <= end)
        {
            var size = (int)BitConverter.ToUInt32(data, pos + 4);
            if (data.AsSpan(pos, 4).SequenceEqual("GRUP"u8)) { pos += size; continue; }   // child groups (none for quests)
            if (data.AsSpan(pos, 4).SequenceEqual(sig) && BitConverter.ToUInt32(data, pos + 12) == local)
            {
                var body = data.AsSpan(pos + 24, size).ToArray();
                if ((BitConverter.ToUInt32(data, pos + 8) & 0x00040000) != 0)   // compressed: u32 size + zlib
                {
                    using var z = new ZLibStream(new MemoryStream(body, 4, body.Length - 4), CompressionMode.Decompress);
                    using var ms = new MemoryStream();
                    z.CopyTo(ms);
                    body = ms.ToArray();
                }
                return Vmad(body);
            }
            pos += 24 + size;
        }
        return null;
    }

    /// <summary>The script names of the VMAD subrecord in a record body (subrecords: 4-byte type, u16 size; XXXX = the
    /// next one's u32 size).</summary>
    public static List<string>? Vmad(byte[] body)
    {
        for (int p = 0, big = -1; p + 6 <= body.Length;)
        {
            var size = big >= 0 ? big : BitConverter.ToUInt16(body, p + 4);
            big = -1;
            if (body.AsSpan(p, 4).SequenceEqual("XXXX"u8)) { big = (int)BitConverter.ToUInt32(body, p + 6); p += 6 + 4; continue; }
            if (body.AsSpan(p, 4).SequenceEqual("VMAD"u8)) return ScriptNames(body.AsSpan(p + 6, Math.Min(size, body.Length - p - 6)));
            p += 6 + size;
        }
        return null;
    }

    private static List<string> ScriptNames(ReadOnlySpan<byte> v)
    {
        var names = new List<string>();
        var p = 0;
        try
        {
            var version = BitConverter.ToInt16(v[p..]); p += 4;   // version, object format
            int count = BitConverter.ToUInt16(v[p..]); p += 2;
            for (var s = 0; s < count; s++)
            {
                names.Add(WString(v, ref p).TrimEnd('\0', ' '));
                if (version >= 4) p++;   // status
                int props = BitConverter.ToUInt16(v[p..]); p += 2;
                for (var i = 0; i < props; i++)
                {
                    WString(v, ref p);
                    var kind = v[p++];
                    if (version >= 4) p++;
                    p += kind switch
                    {
                        1 => 8, 3 or 4 => 4, 5 => 1,
                        2 => 2 + BitConverter.ToUInt16(v[p..]),
                        11 => 4 + 8 * (int)BitConverter.ToUInt32(v[p..]),
                        13 or 14 => 4 + 4 * (int)BitConverter.ToUInt32(v[p..]),
                        15 => 4 + (int)BitConverter.ToUInt32(v[p..]),
                        12 => StringArray(v, p),
                        _ => throw new InvalidDataException($"property type {kind}"),
                    };
                }
            }
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException) { }
        return names;   // the names read before any damage
    }

    private static int StringArray(ReadOnlySpan<byte> v, int p)
    {
        var start = p;
        var n = (int)BitConverter.ToUInt32(v[p..]); p += 4;
        for (var i = 0; i < n; i++) WString(v, ref p);
        return p - start;
    }

    private static string WString(ReadOnlySpan<byte> v, ref int p)
    {
        int n = BitConverter.ToUInt16(v[p..]);
        var s = Encoding.Latin1.GetString(v.Slice(p + 2, n));
        p += 2 + n;
        return s;
    }
}
