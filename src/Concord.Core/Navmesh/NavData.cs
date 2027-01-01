using System.Buffers.Binary;
using System.IO.Compression;

namespace Concord.Core.Navmesh;

/// <summary>A record's global identity: the plugin that defines it (lower case) and its 24-bit object id.</summary>
public readonly record struct FKey(string Owner, uint Id)
{
    public override string ToString() => $"{Id:X6}:{Owner}";

    /// <summary>"069688:Skyrim.esm" -> key (owner lower-cased). Null when it is not that shape.</summary>
    public static FKey? Parse(string s)
    {
        var i = s.IndexOf(':');
        if (i <= 0 || i > 8) return null;
        try { return new FKey(s[(i + 1)..].Trim().ToLowerInvariant(), Convert.ToUInt32(s[..i], 16) & 0xFFFFFF); }
        catch (FormatException) { return null; }
    }
}

/// <summary>File-local FormID -> global key, for one plugin (its masters, then itself).</summary>
public sealed class Resolver(IReadOnlyList<string> masters, string self)
{
    private readonly string[] _ml = masters.Select(m => string.Intern(m.ToLowerInvariant())).ToArray();
    private readonly string _me = string.Intern(self.ToLowerInvariant());

    public FKey? this[uint fid] => fid == 0 ? null : new FKey((fid >> 24) < _ml.Length ? _ml[fid >> 24] : _me, fid & 0xFFFFFF);
    public FKey Key(uint fid) => new((fid >> 24) < _ml.Length ? _ml[fid >> 24] : _me, fid & 0xFFFFFF);
}

public readonly record struct Vec3(float X, float Y, float Z);

/// <summary>One NVNM triangle: three vertex indices, three neighbours (a triangle index, or with the edge's flag bit an
/// index into the edge links), flags (bits 0-2: edge is a portal) and cover flags.</summary>
public readonly record struct Tri(short A, short B, short C, short N0, short N1, short N2, ushort Flags, ushort Cover)
{
    public short V(int i) => i switch { 0 => A, 1 => B, _ => C };
    public short N(int e) => e switch { 0 => N0, 1 => N1, _ => N2 };
    public bool Portal(int e) => (Flags & (1 << e)) != 0;
}

public readonly record struct EdgeLink(uint Type, uint Nav, short Tri);
public readonly record struct DoorTri(short Tri, uint Crc, uint Door);

/// <summary>NAVM geometry (SSE NVNM version 12). FormIDs stay file-local; parse -> Encode is byte-exact.</summary>
public sealed class Nvnm
{
    public uint Version, Crc, World;
    public byte[] CellRef = new byte[4];   // exterior: int16 grid Y, int16 grid X; interior: the parent CELL's FormID
    public Vec3[] V = [];
    public Tri[] T = [];
    public EdgeLink[] Links = [];
    public DoorTri[] Doors = [];
    public ushort[] Cover = [];
    public uint Div;
    public float MaxDx, MaxDy;
    public Vec3 Min, Max;
    public ushort[][] Grid = [];
    public byte[] Tail = [];

    public (int X, int Y)? GridXY => World == 0 ? null : (BinaryPrimitives.ReadInt16LittleEndian(CellRef.AsSpan(2)), BinaryPrimitives.ReadInt16LittleEndian(CellRef));
    public uint ParentCell => World == 0 ? BinaryPrimitives.ReadUInt32LittleEndian(CellRef) : 0;

    public static Nvnm Parse(ReadOnlySpan<byte> span) => Parse(span.ToArray());

    public static Nvnm Parse(byte[] d)
    {
        var r = new Nvnm();
        var q = 0;
        uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q)); q += 4; return v; }
        float F() { var v = BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(q)); q += 4; return v; }
        r.Version = U32(); r.Crc = U32(); r.World = U32();
        r.CellRef = d.AsSpan(q, 4).ToArray(); q += 4;
        var n = (int)U32();
        r.V = new Vec3[n];
        for (var i = 0; i < n; i++) r.V[i] = new Vec3(F(), F(), F());
        n = (int)U32();
        r.T = new Tri[n];
        for (var i = 0; i < n; i++)
        {
            var s = d.AsSpan(q, 16);
            r.T[i] = new Tri(BinaryPrimitives.ReadInt16LittleEndian(s), BinaryPrimitives.ReadInt16LittleEndian(s[2..]),
                BinaryPrimitives.ReadInt16LittleEndian(s[4..]), BinaryPrimitives.ReadInt16LittleEndian(s[6..]),
                BinaryPrimitives.ReadInt16LittleEndian(s[8..]), BinaryPrimitives.ReadInt16LittleEndian(s[10..]),
                BinaryPrimitives.ReadUInt16LittleEndian(s[12..]), BinaryPrimitives.ReadUInt16LittleEndian(s[14..]));
            q += 16;
        }
        n = (int)U32();
        r.Links = new EdgeLink[n];
        for (var i = 0; i < n; i++)
        {
            r.Links[i] = new EdgeLink(BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q)), BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q + 4)),
                BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(q + 8)));
            q += 10;
        }
        n = (int)U32();
        r.Doors = new DoorTri[n];
        for (var i = 0; i < n; i++)
        {
            r.Doors[i] = new DoorTri(BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(q)), BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q + 2)),
                BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q + 6)));
            q += 10;
        }
        n = (int)U32();
        r.Cover = new ushort[n];
        for (var i = 0; i < n; i++) { r.Cover[i] = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(q)); q += 2; }
        r.Div = U32(); r.MaxDx = F(); r.MaxDy = F();
        r.Min = new Vec3(F(), F(), F());
        r.Max = new Vec3(F(), F(), F());
        var cells = checked((int)(r.Div * r.Div));
        r.Grid = new ushort[cells][];
        for (var c = 0; c < cells; c++)
        {
            var k = (int)U32();
            var g = new ushort[k];
            for (var i = 0; i < k; i++) { g[i] = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(q)); q += 2; }
            r.Grid[c] = g;
        }
        r.Tail = d.AsSpan(q).ToArray();
        return r;
    }

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Version); w.Write(Crc); w.Write(World); w.Write(CellRef);
        w.Write(V.Length); foreach (var v in V) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        w.Write(T.Length);
        foreach (var t in T) { w.Write(t.A); w.Write(t.B); w.Write(t.C); w.Write(t.N0); w.Write(t.N1); w.Write(t.N2); w.Write(t.Flags); w.Write(t.Cover); }
        w.Write(Links.Length); foreach (var l in Links) { w.Write(l.Type); w.Write(l.Nav); w.Write(l.Tri); }
        w.Write(Doors.Length); foreach (var x in Doors) { w.Write(x.Tri); w.Write(x.Crc); w.Write(x.Door); }
        w.Write(Cover.Length); foreach (var c in Cover) w.Write(c);
        w.Write(Div); w.Write(MaxDx); w.Write(MaxDy);
        w.Write(Min.X); w.Write(Min.Y); w.Write(Min.Z); w.Write(Max.X); w.Write(Max.Y); w.Write(Max.Z);
        foreach (var g in Grid) { w.Write(g.Length); foreach (var i in g) w.Write(i); }
        w.Write(Tail);
        w.Flush();
        return ms.ToArray();
    }
}

/// <summary>Cheap per-version numbers, read for every NAVM version (not only winners): enough for provenance.</summary>
public sealed record NavSummary(uint World, int Verts, int Tris, int Links, int Doors, int PortalEdges,
    float ZMin, float ZMax, float ZMed, float Cx, float Cy, ulong Hash)
{
    public static NavSummary Of(ReadOnlySpan<byte> d)
    {
        var world = BinaryPrimitives.ReadUInt32LittleEndian(d[8..]);
        var nv = (int)BinaryPrimitives.ReadUInt32LittleEndian(d[16..]);
        var q = 20;
        var zs = new float[Math.Max(1, nv)];
        double sx = 0, sy = 0;
        for (var i = 0; i < nv; i++)
        {
            sx += BinaryPrimitives.ReadSingleLittleEndian(d[(q + 12 * i)..]);
            sy += BinaryPrimitives.ReadSingleLittleEndian(d[(q + 12 * i + 4)..]);
            zs[i] = BinaryPrimitives.ReadSingleLittleEndian(d[(q + 12 * i + 8)..]);
        }
        q += 12 * nv;
        var nt = (int)BinaryPrimitives.ReadUInt32LittleEndian(d[q..]); q += 4;
        var ext = 0;
        for (var i = 0; i < nt; i++)
        {
            var fl = BinaryPrimitives.ReadUInt16LittleEndian(d[(q + 16 * i + 12)..]);
            ext += (fl & 1) + ((fl >> 1) & 1) + ((fl >> 2) & 1);
        }
        q += 16 * nt;
        var nl = (int)BinaryPrimitives.ReadUInt32LittleEndian(d[q..]); q += 4 + 10 * nl;
        var nd = (int)BinaryPrimitives.ReadUInt32LittleEndian(d[q..]);
        Array.Sort(zs, 0, Math.Max(1, nv));
        return new NavSummary(world, nv, nt, nl, nd, ext, zs[0], zs[Math.Max(1, nv) - 1], zs[Math.Max(1, nv) / 2],
            nv > 0 ? (float)(sx / nv) : 0, nv > 0 ? (float)(sy / nv) : 0, Fnv(d));
    }

    public static ulong Fnv(ReadOnlySpan<byte> d)
    {
        var h = 14695981039346656037UL;
        foreach (var b in d) { h ^= b; h *= 1099511628211UL; }
        return h;
    }
}

/// <summary>One NVMI entry of the NAVI record. FormIDs file-local. Flag 0x20 comes with island data and is normal
/// (~14k vanilla entries carry it): it is not a "retired" mark.</summary>
public sealed class Nvmi
{
    public uint Nav, Flags, Pmf, Unk2, World;
    public Vec3 Loc;
    public uint[] Merged = [], Preferred = [];
    public (uint Unk, uint Door)[] Doors = [];
    public byte IslandFlag;
    public Vec3 IslandMin, IslandMax;
    public int IslandTris, IslandVerts;
    public byte[] IslandRaw = [];
    public byte[] Parent = new byte[4];

    public static Nvmi Parse(ReadOnlySpan<byte> span) => Parse(span.ToArray());

    public static Nvmi Parse(byte[] d)
    {
        var e = new Nvmi();
        var q = 0;
        uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q)); q += 4; return v; }
        float F() { var v = BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(q)); q += 4; return v; }
        e.Nav = U32(); e.Flags = U32();
        e.Loc = new Vec3(F(), F(), F());
        e.Pmf = U32();
        uint[] Arr() { var n = (int)U32(); var a = new uint[n]; for (var i = 0; i < n; i++) a[i] = U32(); return a; }
        e.Merged = Arr();
        e.Preferred = Arr();
        var nd = (int)U32();
        e.Doors = new (uint, uint)[nd];
        for (var i = 0; i < nd; i++) e.Doors[i] = (U32(), U32());
        e.IslandFlag = d[q]; q += 1;
        if (e.IslandFlag != 0)
        {
            var start = q;
            e.IslandMin = new Vec3(F(), F(), F());
            e.IslandMax = new Vec3(F(), F(), F());
            e.IslandTris = (int)U32(); q += 6 * e.IslandTris;
            e.IslandVerts = (int)U32(); q += 12 * e.IslandVerts;
            e.IslandRaw = d.AsSpan(start, q - start).ToArray();
        }
        e.Unk2 = U32(); e.World = U32();
        e.Parent = d.AsSpan(q, 4).ToArray(); q += 4;
        if (q != d.Length) throw new InvalidDataException($"NVMI size {d.Length}, read {q}");
        return e;
    }
}

/// <summary>NAVI preferred pathing: hub navmeshes and the precomputed long-distance paths between them (ordered
/// from-hub ordinal x to-hub ordinal; the index maps each hub to its ordinal).</summary>
public sealed class Nvpp
{
    public List<uint[]> Paths = [];
    public List<(uint Hub, uint Ordinal)> Index = [];

    public static Nvpp Parse(ReadOnlySpan<byte> span) => Parse(span.ToArray());

    public static Nvpp Parse(byte[] d)
    {
        var r = new Nvpp();
        var q = 0;
        uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(q)); q += 4; return v; }
        var n = (int)U32();
        for (var i = 0; i < n; i++)
        {
            var c = (int)U32();
            var p = new uint[c];
            for (var j = 0; j < c; j++) p[j] = U32();
            r.Paths.Add(p);
        }
        var m = (int)U32();
        for (var i = 0; i < m; i++) r.Index.Add((U32(), U32()));
        if (q != d.Length) throw new InvalidDataException($"NVPP size {d.Length}, read {q}");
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

internal static class Rec
{
    public const uint Grup = 0x50555247, Cell = 0x4C4C4543, Wrld = 0x444C5257, Navm = 0x4D56414E, Navi = 0x4956414E,
        Refr = 0x52464552, Door = 0x524F4F44, Furn = 0x4E525546, Idlm = 0x4D4C4449;
    public const uint FDeleted = 0x20, FDisabled = 0x800, FCompressed = 0x40000, FEsl = 0x200;

    public static uint Sig(string s) => (uint)(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24);

    public static byte[] Body(ReadOnlySpan<byte> raw, uint flags)
    {
        if ((flags & FCompressed) == 0) return raw.ToArray();
        if (raw.Length < 4) return [];
        using var z = new ZLibStream(new MemoryStream(raw[4..].ToArray()), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        z.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>(sig, payload) of every subrecord, with XXXX large fields.</summary>
    public static IEnumerable<(uint Sig, int Off, int Len)> Subs(byte[] d)
    {
        var i = 0;
        uint big = 0;
        var hasBig = false;
        while (i + 6 <= d.Length)
        {
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(i));
            int len = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(i + 4));
            i += 6;
            if (sig == 0x58585858) { big = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(i)); hasBig = true; i += len; continue; }
            if (hasBig) { len = (int)big; hasBig = false; }
            if (i + len > d.Length) yield break;
            yield return (sig, i, len);
            i += len;
        }
    }
}
