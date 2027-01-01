using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>One record of a plugin as stored in the file: signature, header flags, the raw FormID (master index in the high
/// byte, the plugin's own master list), the body (inflated when the record was compressed) and, for a record inside a cell's
/// children group, the raw FormID of that cell (ParentCell) and of its worldspace (ParentWorld, 0 for an interior).
/// ChildGroup is the children group type it sits in (8 persistent, 9 temporary, 10 visible distant; 0 outside a cell).
/// FormVersion and Version2: the header's last two 16-bit fields (44 for Skyrim SE; 43 and lower for Oldrim-era records), kept
/// so a copy of the record says which layout its data is in.</summary>
public sealed class EspRecord
{
    public uint Sig { get; init; }
    public uint Flags { get; init; }
    public uint FormId { get; init; }
    public byte[] Body { get; init; } = [];
    public uint ParentCell { get; init; }
    public uint ParentWorld { get; init; }
    public int ChildGroup { get; init; }
    public ushort FormVersion { get; init; }
    public ushort Version2 { get; init; }

    public const uint FlagDeleted = 0x20, FlagPersistent = 0x400, FlagInitiallyDisabled = 0x800, FlagPartial = 0x4000, FlagCompressed = 0x40000;
    public bool Deleted => (Flags & FlagDeleted) != 0;
    /// <summary>A cell or worldspace that only holds the records in it (xEdit's partial form): its own fields are not used.</summary>
    public bool Partial => (Flags & FlagPartial) != 0;
    public bool InitiallyDisabled => (Flags & FlagInitiallyDisabled) != 0;
    public string Signature => EspRecords.SigName(Sig);

    /// <summary>The subrecords in file order: signature and data (an XXXX size prefix is applied, not returned).</summary>
    public IEnumerable<(uint Sig, ReadOnlyMemory<byte> Data)> Subs()
    {
        var b = Body;
        uint big = 0;
        for (var i = 0; i + 6 <= b.Length;)
        {
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i));
            int len = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(i + 4));
            if (sig == EspRecords.Xxxx && len == 4 && i + 10 <= b.Length)
            {
                big = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i + 6));
                i += 10;
                continue;
            }
            var size = big != 0 ? (int)big : len;
            big = 0;
            if (i + 6 + size > b.Length) yield break;
            yield return (sig, new ReadOnlyMemory<byte>(b, i + 6, size));
            i += 6 + size;
        }
    }

    /// <summary>The first subrecord with this signature, or null.</summary>
    public ReadOnlyMemory<byte>? Sub(uint sig)
    {
        foreach (var (s, d) in Subs()) if (s == sig) return d;
        return null;
    }

    public bool Has(uint sig) => Sub(sig) != null;

    /// <summary>A zero-terminated string subrecord (EditorID, model path) as Windows-1252 text, "" when absent.</summary>
    public string Text(uint sig) => Sub(sig) is { } d ? EspRecords.ZString(d.Span) : "";
}

/// <summary>Walks every record of a plugin file, group by group, the way EspCensus counts them, and hands the records whose
/// signature is wanted to a callback with their body (inflated) and the cell / worldspace they sit in. Reads the file once;
/// a damaged file stops the walk where it breaks (the caller is told by the return value).</summary>
public static class EspRecords
{
    public const uint Grup = 0x50555247, Xxxx = 0x58585858, Cell = 0x4C4C4543, Wrld = 0x444C5257, Tes4 = 0x34534554;

    static EspRecords() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static uint Sig(string s) => (uint)(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24);

    /// <summary>A size field as a number to add to a place in the file. One that no plugin can have (a broken file) comes back
    /// as 1 GB: past the end of any plugin, and never below zero, where a walk would go back or stand still.</summary>
    public static int Size(ReadOnlySpan<byte> at) => (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(at), 0x3FFFFFFF);

    public static string SigName(uint sig) =>
        string.Create(4, sig, (c, v) => { for (var i = 0; i < 4; i++) c[i] = (char)((v >> (8 * i)) & 0xFF); });

    public static string ZString(ReadOnlySpan<byte> d)
    {
        var end = d.IndexOf((byte)0);
        return Encoding.GetEncoding(1252).GetString(end < 0 ? d : d[..end]);
    }

    /// <summary>A plugin's name as a header holds it (MAST), read as plugins.txt is: the game knows plugins by the names Windows' own code
    /// page gives them. Read as code page 1252, a name with Cyrillic, Turkish, Polish or Japanese letters is no plugin of the list.</summary>
    public static string PluginName(ReadOnlySpan<byte> d)
    {
        var end = d.IndexOf((byte)0);
        return Util.ListText.Decode((end < 0 ? d : d[..end]).ToArray());
    }

    /// <summary>The bytes PluginName reads back, with the 0 at the end; UTF-8 for a name this Windows' code page has no letters for.</summary>
    public static byte[] PluginNameBytes(string name) => [.. Util.ListText.EncodeAnsi(name) ?? Encoding.UTF8.GetBytes(name), 0];

    /// <summary>Walks the file at path; false when the file is not a plugin or breaks off (records up to the break were
    /// visited). want: the signatures to inflate and hand on (null = every record).</summary>
    public static bool Walk(string path, Func<uint, bool>? want, Action<EspRecord> visit)
    {
        byte[] data;
        try { data = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        return Walk(data, want, visit);
    }

    public static bool Walk(byte[] data, Func<uint, bool>? want, Action<EspRecord> visit)
    {
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != Tes4) return false;
        var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
        long pos = 24L + headerSize;
        // open groups: end, type, label
        var groups = new Stack<(long End, int Type, uint Label)>();
        while (pos < data.Length)
        {
            while (groups.Count > 0 && pos >= groups.Peek().End) groups.Pop();
            if (pos + 24 > data.Length) return false;
            var p = (int)pos;
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 4));
            if (sig == Grup)
            {
                if (size < 24 || pos + size > data.Length) return false;
                var label = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 8));
                var type = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 12));
                groups.Push((pos + size, type, label));
                pos += 24;
                continue;
            }
            if (pos + 24L + size > data.Length) return false;
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 8));
            var formId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 12));
            var formVersion = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 20));
            var version2 = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 22));
            if (want == null || want(sig))
            {
                var body = Body(data.AsSpan(p + 24, (int)size), (flags & EspRecord.FlagCompressed) != 0);
                if (body != null)
                {
                    uint cell = 0, world = 0;
                    var child = 0;
                    foreach (var g in groups)
                    {
                        if (cell == 0 && g.Type is 6 or 8 or 9 or 10)
                        {
                            cell = g.Label;
                            if (g.Type != 6) child = g.Type;
                        }
                        if (g.Type == 1) { world = g.Label; break; }
                    }
                    visit(new EspRecord
                    {
                        Sig = sig, Flags = flags, FormId = formId, Body = body, ParentCell = cell, ParentWorld = world,
                        ChildGroup = child, FormVersion = formVersion, Version2 = version2,
                    });
                }
            }
            pos += 24 + size;
        }
        return true;
    }

    /// <summary>Every record header of the file (signature, flags, raw FormID) without reading a body: the fast pass that
    /// says which records exist and of what type. False when the file is not a plugin or breaks off.</summary>
    public static bool Headers(string path, Action<uint, uint, uint> visit)
    {
        byte[] data;
        try { data = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != Tes4) return false;
        long pos = 24L + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
        while (pos < data.Length)
        {
            if (pos + 24 > data.Length) return false;
            var p = (int)pos;
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 4));
            if (sig == Grup)
            {
                if (size < 24 || pos + size > data.Length) return false;
                pos += 24;
                continue;
            }
            if (pos + 24L + size > data.Length) return false;
            visit(sig, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 8)), BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 12)));
            pos += 24 + size;
        }
        return true;
    }

    /// <summary>The record body, inflated when compressed; null when the zlib stream is broken.</summary>
    public static byte[]? Body(ReadOnlySpan<byte> raw, bool compressed)
    {
        if (!compressed) return raw.ToArray();
        if (raw.Length < 4) return null;
        var expect = BinaryPrimitives.ReadUInt32LittleEndian(raw);
        try
        {
            using var z = new ZLibStream(new MemoryStream(raw[4..].ToArray()), CompressionMode.Decompress);
            var outBuf = new byte[Math.Min(expect, (raw.Length + 1L) * 1040)];   // zlib never packs tighter: a bigger size is a broken one
            var read = 0;
            while (read < outBuf.Length)
            {
                var n = z.Read(outBuf, read, outBuf.Length - read);
                if (n == 0) break;
                read += n;
            }
            return read == outBuf.Length ? outBuf : outBuf[..read];
        }
        catch (InvalidDataException) { return null; }
    }
}
