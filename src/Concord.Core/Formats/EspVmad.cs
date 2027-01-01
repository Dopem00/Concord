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
        var pos = 24 + EspRecords.Size(data.AsSpan(4));   // past the TES4 record
        var sig = Encoding.ASCII.GetBytes(type);
        while (pos + 24 <= data.Length)
        {
            var size = EspRecords.Size(data.AsSpan(pos + 4));
            if (!data.AsSpan(pos, 4).SequenceEqual("GRUP"u8) || size < 24 || pos + size > data.Length) return null;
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
            var size = EspRecords.Size(data.AsSpan(pos + 4));
            if (data.AsSpan(pos, 4).SequenceEqual("GRUP"u8)) { pos += Math.Max(24, size); continue; }   // child groups (none for quests)
            if (pos + 24 + size > end) return null;   // the file breaks off
            if (data.AsSpan(pos, 4).SequenceEqual(sig) && BitConverter.ToUInt32(data, pos + 12) == local)
            {
                var body = data.AsSpan(pos + 24, size).ToArray();
                if ((BitConverter.ToUInt32(data, pos + 8) & 0x00040000) != 0)   // compressed: u32 size + zlib
                {
                    if (body.Length < 4) return null;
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
    public static List<string>? Vmad(byte[] body) => Section(body) is var v && !v.IsEmpty ? ScriptNames(v, out _) : null;

    private static ReadOnlySpan<byte> Section(ReadOnlySpan<byte> body)
    {
        for (int p = 0, big = -1; p + 6 <= body.Length;)
        {
            var size = big >= 0 ? big : BitConverter.ToUInt16(body[(p + 4)..]);
            big = -1;
            if (body.Slice(p, 4).SequenceEqual("XXXX"u8) && p + 10 <= body.Length) { big = EspRecords.Size(body[(p + 6)..]); p += 6 + 4; continue; }
            if (body.Slice(p, 4).SequenceEqual("VMAD"u8)) return body.Slice(p + 6, Math.Min(size, body.Length - p - 6));
            p += 6 + size;
        }
        return default;
    }

    /// <summary>Every script class the plugin's records carry (quest aliases' too), sorted, each once. After a quest's own
    /// script list come its fragments and its aliases' scripts, which are read loosely: every length-prefixed word there
    /// that could be a class name counts, so a name too many is possible and one too few is not. Null when the file is no
    /// plugin this walk can read.</summary>
    public static List<string>? Classes(string path)
    {
        try
        {
            var data = File.ReadAllBytes(path);
            if (data.Length < 24 || !data.AsSpan(0, 4).SequenceEqual("TES4"u8)) return null;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var pos = 24L + BitConverter.ToUInt32(data, 4); pos + 24 <= data.Length;)
            {
                var at = (int)pos;
                var size = BitConverter.ToUInt32(data, at + 4);
                if (data.AsSpan(at, 4).SequenceEqual("GRUP"u8)) { pos += 24; continue; }   // its records follow
                if (pos + 24 + size > data.Length) return null;
                pos += 24 + size;
                ReadOnlySpan<byte> body = data.AsSpan(at + 24, (int)size);
                if ((BitConverter.ToUInt32(data, at + 8) & 0x00040000) != 0)
                {
                    if (size < 4) return null;
                    using var z = new ZLibStream(new MemoryStream(data, at + 28, (int)size - 4), CompressionMode.Decompress);
                    using var ms = new MemoryStream();
                    z.CopyTo(ms);
                    body = ms.ToArray();
                }
                var v = Section(body);
                if (v.IsEmpty) continue;
                names.UnionWith(ScriptNames(v, out var end));
                // a quest, or a script list this walk cannot read to its end
                if (end < 0 || data.AsSpan(at, 4).SequenceEqual("QUST"u8)) Words(v[Math.Max(0, end)..], names);
            }
            return names.Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// <summary>Every length-prefixed word of the bytes that could be a Papyrus class name.</summary>
    private static void Words(ReadOnlySpan<byte> v, HashSet<string> names)
    {
        for (var i = 0; i + 3 <= v.Length; i++)
        {
            int n = BitConverter.ToUInt16(v[i..]);
            if (n is < 1 or > 255 || i + 2 + n > v.Length) continue;
            var w = v.Slice(i + 2, n);
            var fits = true;
            foreach (var b in w) fits &= char.IsAsciiLetterOrDigit((char)b) || b is (byte)'_' or (byte)':';
            if (fits) names.Add(Encoding.Latin1.GetString(w));
        }
    }

    /// <param name="end">Where the script list ends; -1 when it could not be read to its end.</param>
    private static List<string> ScriptNames(ReadOnlySpan<byte> v, out int end)
    {
        var names = new List<string>();
        var p = 0;
        end = -1;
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
            if (p <= v.Length) end = p;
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
