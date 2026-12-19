using System.Buffers.Binary;

namespace Concord.Core.Formats;

/// <summary>An Address Library for SKSE Plugins database, read-only: id -> RVA (offset from the image base). Formats as
/// CommonLibSSE's REL/IDDB reads them, detected from the first bytes:
///   1 / 2  version-*.bin (SE 1.5.x) / versionlib-*.bin (AE 1.6.x): i32 format, i32 version[4], i32 nameLen, name,
///          i32 pointerSize, i32 count, then count packed (id, offset) records - one type byte (low nibble: how the id is
///          stored, high nibble: how the offset is stored; bit 3 = delta in pointer-size units)
///   5      versionlib-*.bin (AE 1.7.99+): a 96-byte header (i32 format, u32 version[4], char name[64], i32 pointerSize,
///          i32 dataFormat, i32 count), then u32 offset[count] indexed by id (0 = no such id)
/// Ported from SKSE Address Tools (addrlib.py, GPL-3.0, same author line as Concord).</summary>
public sealed class AddressLibrary
{
    public int Format { get; }
    public string Version { get; }
    private readonly Dictionary<ulong, uint> _offsets;
    private ulong[]? _sortedRvas;
    private Dictionary<uint, ulong>? _firstIdAt;

    private AddressLibrary(int format, string version, Dictionary<ulong, uint> offsets)
    {
        Format = format;
        Version = version;
        _offsets = offsets;
    }

    public int Count => _offsets.Count;
    public bool Has(ulong id) => _offsets.ContainsKey(id);
    public uint? Rva(ulong id) => _offsets.TryGetValue(id, out var v) ? v : null;
    /// <summary>The highest known address: about the end of the game's code and data.</summary>
    public uint MaxRva => _offsets.Count == 0 ? 0 : _offsets.Values.Max();

    /// <summary>The id whose address is the highest known one at or below rva, and the offset into it (a crash address or
    /// a hook site "SkyrimSE+4E4D54" -> ID 30933 +0x64), or null below every known address.</summary>
    public (ulong Id, uint Offset)? Containing(uint rva)
    {
        if (_sortedRvas == null)
        {
            _firstIdAt = new();
            foreach (var (id, v) in _offsets.OrderBy(x => x.Key))
                _firstIdAt.TryAdd(v, id);
            _sortedRvas = _firstIdAt.Keys.Select(x => (ulong)x).Order().ToArray();
        }
        var k = Array.BinarySearch(_sortedRvas, (ulong)rva);
        if (k < 0) k = ~k - 1;
        if (k < 0) return null;
        var at = (uint)_sortedRvas[k];
        return (_firstIdAt![at], rva - at);
    }

    /// <summary>Reads a database file. Throws InvalidDataException when it is none Concord can read.</summary>
    public static AddressLibrary Read(string path) => Parse(File.ReadAllBytes(path), Path.GetFileName(path));

    public static AddressLibrary Parse(byte[] b, string name = "")
    {
        if (b.Length < 8) throw new InvalidDataException($"{name}: too short for an Address Library database");
        var format = BinaryPrimitives.ReadInt32LittleEndian(b);
        return format switch
        {
            5 => ParseV5(b, name),
            1 or 2 => ParsePacked(b, name, format),
            _ => throw new InvalidDataException($"{name}: Address Library format {format} is not one Concord reads (1, 2, 5)"),
        };
    }

    private static AddressLibrary ParseV5(byte[] b, string name)
    {
        if (b.Length < 96) throw new InvalidDataException($"{name}: shorter than the 96-byte format-5 header");
        var version = string.Join(".", Enumerable.Range(0, 4).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4 + i * 4))));
        var count = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(92));
        if (count < 0 || 96L + 4L * count > b.Length) throw new InvalidDataException($"{name}: count {count} runs past the end of the file");
        var map = new Dictionary<ulong, uint>(count);
        for (var i = 0; i < count; i++)
        {
            var v = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(96 + i * 4));
            if (v != 0) map[(ulong)i] = v;
        }
        return new AddressLibrary(5, version, map);
    }

    private static AddressLibrary ParsePacked(byte[] b, string name, int format)
    {
        var o = 4;
        void Need(int n) { if (o + n > b.Length) throw new InvalidDataException($"{name}: truncated at byte {o}"); }
        int I32() { Need(4); var v = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o)); o += 4; return v; }
        byte U8() { Need(1); return b[o++]; }
        ushort U16() { Need(2); var v = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o)); o += 2; return v; }
        uint U32() { Need(4); var v = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o)); o += 4; return v; }
        ulong U64() { Need(8); var v = BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(o)); o += 8; return v; }

        var version = string.Join(".", Enumerable.Range(0, 4).Select(_ => I32()));
        var nameLen = I32();
        if (nameLen is < 0 or > 4096) throw new InvalidDataException($"{name}: bad name length {nameLen}");
        Need(nameLen);
        o += nameLen;
        var ps = I32();
        var count = I32();
        if (ps <= 0 || count < 0) throw new InvalidDataException($"{name}: bad header (pointer size {ps}, count {count})");
        var map = new Dictionary<ulong, uint>(count);
        ulong pid = 0, poff = 0;
        for (var n = 0; n < count; n++)
        {
            var t = U8();
            int lo = t & 0xF, hi = t >> 4;
            var id = lo switch
            {
                0 => U64(),
                1 => pid + 1,
                2 => pid + U8(),
                3 => pid - U8(),
                4 => pid + U16(),
                5 => pid - U16(),
                6 => U16(),
                7 => U32(),
                _ => throw new InvalidDataException($"{name}: bad id code {lo} at byte {o - 1}"),
            };
            var tp = (hi & 8) != 0 ? poff / (ulong)ps : poff;
            var off = (hi & 7) switch
            {
                0 => U64(),
                1 => tp + 1,
                2 => tp + U8(),
                3 => tp - U8(),
                4 => tp + U16(),
                5 => tp - U16(),
                6 => U16(),
                _ => U32(),
            };
            if ((hi & 8) != 0) off *= (ulong)ps;
            map[id] = (uint)off;
            pid = id;
            poff = off;
        }
        return new AddressLibrary(format, version, map);
    }

    /// <summary>The database file name a runtime reads ("1.7.104.0" -> versionlib-1-7-104-0.bin; 1.5.x -> version-*.bin).</summary>
    public static string FileName(string runtime)
    {
        var v = string.Join("-", runtime.Split('.').Concat(["0", "0", "0", "0"]).Take(4));
        return runtime.StartsWith("1.5.", StringComparison.Ordinal) ? $"version-{v}.bin" : $"versionlib-{v}.bin";
    }
}
