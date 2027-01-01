using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>One record the face check can depend on. Id as houseCARL names it ('01328D:Skyrim.esm': the local id and the
/// plugin that defines the record); Digest over the record's bytes (a RACE's starts with "1|" when its heads are baked,
/// "0|" when not); EditorId "" when it has none; Refs: an NPC's template, a leveled list's and a form list's entries.</summary>
public sealed record FaceRecord(string Sig, string Id, string Digest, string EditorId, List<string> Refs)
{
    public override string ToString() => $"{Sig}\t{Id}\t{Digest}\t{EditorId}\t{string.Join('*', Refs)}";
    public static FaceRecord Parse(string line)
    {
        var f = line.Split('\t');
        return new FaceRecord(f[0], f[1], f[2], f[3], f[4].Length == 0 ? [] : [.. f[4].Split('*')]);
    }
}

/// <summary>What the face check can depend on in one plugin (HcCheck.FaceStore): its header (flags and masters) as one
/// token and its records of EspNpcs.Types, in file order.</summary>
public sealed record FaceRecords(string Header, List<FaceRecord> Records);

/// <summary>Reads FaceRecords. Only the TES4 header and the top groups of Types are read; every other group is skipped by
/// its size.</summary>
public static class EspNpcs
{
    private const uint Grup = 0x50555247; // "GRUP"
    /// <summary>NPCs, their races, the lists a SkyPatcher face line can go through (leveled NPCs, form lists) and what its
    /// filters name.</summary>
    public static readonly string[] Types = ["NPC_", "RACE", "LVLN", "FLST", "FACT", "KYWD", "CLAS", "VTYP", "CSTY"];
    private static readonly Dictionary<uint, string> Wanted = Types.ToDictionary(t => BinaryPrimitives.ReadUInt32LittleEndian(Encoding.ASCII.GetBytes(t)));

    static EspNpcs() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Null when the file is no plugin this walk can read (the caller then sweeps the whole list).</summary>
    public static FaceRecords? Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
            var head = new byte[24];
            if (fs.Length < 24 || fs.ReadAtLeast(head, 24, false) != 24 || BinaryPrimitives.ReadUInt32LittleEndian(head) != 0x34534554) return null; // "TES4"
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
            if (24L + headerSize > fs.Length) return null;
            var header = new byte[headerSize];
            fs.ReadExactly(header);
            var masters = Masters(header);
            var self = Path.GetFileName(path);
            string Id(uint raw) => $"{raw & 0xFFFFFF:X6}:{((int)(raw >> 24) < masters.Count ? masters[(int)(raw >> 24)] : self)}";
            var records = new List<FaceRecord>();
            var pos = 24L + headerSize;
            while (pos < fs.Length)
            {
                if (pos + 24 > fs.Length) return null;
                fs.Position = pos;
                fs.ReadExactly(head);
                if (BinaryPrimitives.ReadUInt32LittleEndian(head) != Grup) return null; // a top level holds only groups
                var size = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
                if (size < 24 || pos + size > fs.Length) return null;
                if (Wanted.ContainsKey(BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8))))
                {
                    var body = new byte[size - 24];
                    fs.ReadExactly(body);
                    for (var i = 0; i + 24 <= body.Length;)
                    {
                        var sig = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(i));
                        var len = EspRecords.Size(body.AsSpan(i + 4));
                        if (sig == Grup) { i += Math.Max(24, len); continue; }
                        if (!Wanted.TryGetValue(sig, out var type) || i + 24L + len > body.Length) return null;
                        if (One(type, body.AsSpan(i, 24 + len), Id) is not { } r) return null;
                        records.Add(r);
                        i += 24 + len;
                    }
                }
                pos += size;
            }
            return new FaceRecords($"{flags:X8} {string.Join('*', masters)}", records);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    private static FaceRecord? One(string type, ReadOnlySpan<byte> record, Func<uint, string> id)
    {
        var data = record[24..];
        if ((BinaryPrimitives.ReadUInt32LittleEndian(record[8..]) & 0x00040000) != 0) // compressed: u32 size + zlib
        {
            if (data.Length < 4) return null;
            using var z = new ZLibStream(new MemoryStream(data[4..].ToArray()), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            z.CopyTo(ms);
            data = ms.ToArray();
        }
        var (edid, baked) = ("", false);
        var refs = new List<string>();
        for (int p = 0, big = -1; p + 6 <= data.Length;)
        {
            var size = big >= 0 ? big : BinaryPrimitives.ReadUInt16LittleEndian(data[(p + 4)..]);
            var sub = data.Slice(p, 4);
            if (size < 0 || p + 6L + size > data.Length) break;
            var v = data.Slice(p + 6, size);
            p += 6 + size;
            big = -1;
            if (sub.SequenceEqual("XXXX"u8) && size >= 4) big = BinaryPrimitives.ReadInt32LittleEndian(v);
            else if (sub.SequenceEqual("EDID"u8)) edid = Encoding.Latin1.GetString(v).TrimEnd('\0').Replace('\t', ' ').Replace('\n', ' ');
            else if (size >= 4 && (type == "NPC_" && sub.SequenceEqual("TPLT"u8) || type == "FLST" && sub.SequenceEqual("LNAM"u8)))
                refs.Add(id(BinaryPrimitives.ReadUInt32LittleEndian(v)));
            else if (type == "LVLN" && size >= 8 && sub.SequenceEqual("LVLO"u8)) refs.Add(id(BinaryPrimitives.ReadUInt32LittleEndian(v[4..])));
            else if (type == "RACE" && size >= 36 && sub.SequenceEqual("DATA"u8)) baked = (v[32] & 0x2) != 0; // FaceGenHead
        }
        // the record as it stands in the file, its flags and form version with it (not the time stamp between them)
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(record[..16]);
        sha.AppendData(record[20..]);
        var digest = Convert.ToHexString(sha.GetHashAndReset().AsSpan(0, 8));
        return new FaceRecord(type, id(BinaryPrimitives.ReadUInt32LittleEndian(record[12..])), type == "RACE" ? (baked ? "1|" : "0|") + digest : digest, edid, refs);
    }

    private static List<string> Masters(byte[] h)
    {
        var list = new List<string>();
        for (var i = 0; i + 6 <= h.Length;)
        {
            int len = BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(i + 4));
            if (i + 6 + len > h.Length) break;
            if (h[i] == 'M' && h[i + 1] == 'A' && h[i + 2] == 'S' && h[i + 3] == 'T')
                list.Add(EspRecords.PluginName(h.AsSpan(i + 6, len)));
            i += 6 + len;
        }
        return list;
    }
}
