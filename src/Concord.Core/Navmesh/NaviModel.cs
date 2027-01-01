using System.Buffers.Binary;

namespace Concord.Core.Navmesh.NaviPatch;

/// <summary>A record's global identity: the plugin that defines it (lower case) and its 24-bit object id (the same
/// shape as the navmesh doctor's FKey: "069688:skyrim.esm").</summary>
public readonly record struct NaviKey(string Owner, uint Id)
{
    public override string ToString() => $"{Id:X6}:{Owner}";
}

/// <summary>File-local FormID -> global key for one plugin (its masters by index, then itself).</summary>
public sealed class NaviResolver(IReadOnlyList<string> masters, string self)
{
    private readonly string[] _ml = masters.Select(m => m.ToLowerInvariant()).ToArray();
    private readonly string _me = self.ToLowerInvariant();

    /// <summary>Null for FormID 0 (no record).</summary>
    public NaviKey? this[uint fid] => fid == 0 ? null : Key(fid);
    public NaviKey Key(uint fid) => new((fid >> 24) < _ml.Length ? _ml[fid >> 24] : _me, fid & 0xFFFFFF);
}

public readonly record struct NaviVec(float X, float Y, float Z);

/// <summary>One NVMI entry of the NAVI record (navmesh info), FormIDs file-local. Layout (SSE): navmesh, flags,
/// approximate location, preferred-merges value, merged-to list, preferred-merges list, linked doors (CRC + door ref),
/// an island flag with island data, then the pathing cell: CRC, worldspace, parent (exterior: int16 grid Y, int16 grid X;
/// interior: the CELL's FormID). Parse -> Encode is byte-exact.</summary>
public sealed class NvmiEntry
{
    public uint Nav, Flags, Pmf, Crc, World;
    public NaviVec Loc;
    public uint[] Merged = [], Preferred = [];
    public (uint Crc, uint Door)[] Doors = [];
    public byte IslandFlag;
    public byte[] IslandRaw = [];
    public byte[] Parent = new byte[4];

    public bool Exterior => World != 0;
    public uint ParentCell => Exterior ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(Parent);

    public static NvmiEntry Parse(byte[] d)
    {
        var e = new NvmiEntry();
        var q = 0;
        void Need(int n) { if (q + n > d.Length) throw new InvalidDataException($"NVMI of {d.Length} bytes ends inside a field at offset {q}"); }
        uint U32() { Need(4); var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q)); q += 4; return v; }
        float F() { Need(4); var v = BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(q)); q += 4; return v; }
        uint[] Arr()
        {
            var n = U32();
            if (n > (d.Length - q) / 4) throw new InvalidDataException($"NVMI list of {n} FormIDs is longer than the entry");
            var a = new uint[n];
            for (var i = 0; i < n; i++) a[i] = U32();
            return a;
        }
        e.Nav = U32(); e.Flags = U32();
        e.Loc = new NaviVec(F(), F(), F());
        e.Pmf = U32();
        e.Merged = Arr();
        e.Preferred = Arr();
        var nd = U32();
        if (nd > (d.Length - q) / 8) throw new InvalidDataException($"NVMI door list of {nd} is longer than the entry");
        e.Doors = new (uint, uint)[nd];
        for (var i = 0; i < nd; i++) e.Doors[i] = (U32(), U32());
        Need(1);
        e.IslandFlag = d[q]; q += 1;
        if (e.IslandFlag != 0)
        {
            var start = q;
            q += 24;                                   // island min, max
            var tris = U32();
            if (tris > (d.Length - q) / 6) throw new InvalidDataException("NVMI island triangles past the entry");
            q += 6 * (int)tris;
            var verts = U32();
            if (verts > (d.Length - q) / 12) throw new InvalidDataException("NVMI island vertices past the entry");
            q += 12 * (int)verts;
            Need(0);
            e.IslandRaw = d.AsSpan(start, q - start).ToArray();
        }
        e.Crc = U32(); e.World = U32();
        Need(4);
        e.Parent = d.AsSpan(q, 4).ToArray(); q += 4;
        if (q != d.Length) throw new InvalidDataException($"NVMI of {d.Length} bytes, {d.Length - q} left after the last field");
        return e;
    }

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Nav); w.Write(Flags); w.Write(Loc.X); w.Write(Loc.Y); w.Write(Loc.Z); w.Write(Pmf);
        w.Write(Merged.Length); foreach (var m in Merged) w.Write(m);
        w.Write(Preferred.Length); foreach (var p in Preferred) w.Write(p);
        w.Write(Doors.Length); foreach (var (c, door) in Doors) { w.Write(c); w.Write(door); }
        w.Write(IslandFlag);
        if (IslandFlag != 0) w.Write(IslandRaw);
        w.Write(Crc); w.Write(World); w.Write(Parent);
        w.Flush();
        return ms.ToArray();
    }
}

/// <summary>NVPP, the NAVI record's preferred pathing: the precomputed long-distance paths between hub navmeshes (a hub
/// count n gives n x n paths, ordered from-hub ordinal x to-hub ordinal, each a list of navmesh FormIDs) and the hub index
/// (hub navmesh -> its ordinal). FormIDs file-local. Parse -> Encode is byte-exact.</summary>
public sealed class NvppData
{
    public List<uint[]> Paths = [];
    public List<(uint Hub, uint Ordinal)> Index = [];

    /// <summary>True when the paths form the n x n matrix of the index's ordinals 0..n-1.</summary>
    public bool IsMatrix =>
        Paths.Count == Index.Count * Index.Count &&
        Index.Select(i => i.Ordinal).OrderBy(o => o).SequenceEqual(Enumerable.Range(0, Index.Count).Select(o => (uint)o));

    public static NvppData Parse(byte[] d)
    {
        var r = new NvppData();
        var q = 0;
        uint U32()
        {
            if (q + 4 > d.Length) throw new InvalidDataException($"NVPP of {d.Length} bytes ends inside a field at offset {q}");
            var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q)); q += 4; return v;
        }
        var n = U32();
        for (var i = 0; i < n; i++)
        {
            var c = U32();
            if (c > (d.Length - q) / 4) throw new InvalidDataException($"NVPP path {i} of {c} navmeshes is longer than the field");
            var p = new uint[c];
            for (var j = 0; j < c; j++) p[j] = U32();
            r.Paths.Add(p);
        }
        var m = U32();
        if (m > (d.Length - q) / 8) throw new InvalidDataException($"NVPP hub index of {m} is longer than the field");
        for (var i = 0; i < m; i++) r.Index.Add((U32(), U32()));
        if (q != d.Length) throw new InvalidDataException($"NVPP of {d.Length} bytes, {d.Length - q} left after the hub index");
        return r;
    }

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Paths.Count);
        foreach (var p in Paths) { w.Write(p.Length); foreach (var f in p) w.Write(f); }
        w.Write(Index.Count);
        foreach (var (h, o) in Index) { w.Write(h); w.Write(o); }
        w.Flush();
        return ms.ToArray();
    }
}

/// <summary>What the NAVI patch needs from a NAVM's NVNM geometry: the pathing cell (CRC, worldspace, parent), the
/// vertex centre, the navmeshes its edge links reach (the mesh-level portal graph) and its door triangles.</summary>
public sealed class NvnmHead
{
    public uint Version, Crc, World;
    public byte[] CellRef = new byte[4];
    public NaviVec Centre;
    public uint[] LinkNavs = [];
    public (uint Crc, uint Door)[] Doors = [];

    public static NvnmHead Parse(byte[] d)
    {
        var h = new NvnmHead();
        var q = 0;
        void Need(int n) { if (q + n > d.Length) throw new InvalidDataException($"NVNM of {d.Length} bytes ends inside a field at offset {q}"); }
        uint U32() { Need(4); var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q)); q += 4; return v; }
        h.Version = U32(); h.Crc = U32(); h.World = U32();
        Need(4);
        h.CellRef = d.AsSpan(q, 4).ToArray(); q += 4;
        var nv = U32();
        Need(checked((int)nv * 12));
        double sx = 0, sy = 0, sz = 0;
        for (var i = 0; i < nv; i++)
        {
            sx += BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(q));
            sy += BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(q + 4));
            sz += BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(q + 8));
            q += 12;
        }
        if (nv > 0) h.Centre = new NaviVec((float)(sx / nv), (float)(sy / nv), (float)(sz / nv));
        var nt = U32();
        Need(checked((int)nt * 16));
        q += 16 * (int)nt;
        var nl = U32();
        Need(checked((int)nl * 10));
        var links = new List<uint>();
        for (var i = 0; i < nl; i++) { links.Add(BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q + 4))); q += 10; }
        h.LinkNavs = links.Distinct().ToArray();
        var nd = U32();
        Need(checked((int)nd * 10));
        h.Doors = new (uint, uint)[nd];
        for (var i = 0; i < nd; i++)
        {
            h.Doors[i] = (BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q + 2)), BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q + 6)));
            q += 10;
        }
        return h;
    }
}
