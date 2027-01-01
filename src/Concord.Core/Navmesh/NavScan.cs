using Concord.Core.Formats;
using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Navmesh;

public readonly record struct CellRec(uint Fid, uint Flags, bool HasRecord, uint World, bool HasGrid, int GX, int GY, string? Edid, bool Interior);

public sealed record NavmRec(uint Fid, uint Flags, int Cell, byte[] Raw, NavSummary? Summary, string? Error);

public sealed class RefRec
{
    public uint Fid, Flags, Base;
    public int Cell;
    public Vec3 Pos, Rot;
    public uint XtelDoor;
    public Vec3 XtelPos;
    public bool HasXtel, HasXndp, Xmrk;
    public uint XndpNav;
    public ushort XndpTri;
    public string? Edid;
}

/// <summary>What one plugin carries for navmesh work, file-local. Read in one pass over the plugin file (no
/// houseCARL): CELL / WRLD headers, every NAVM (raw, plus a summary), the NAVI record's NVMI / NVPP / NVER, the DOOR /
/// FURN / IDLM base records, and every REFR placed in a cell.</summary>
public sealed class PluginNav
{
    public string Name = "";
    public string[] Masters = [];
    public uint Flags;
    public List<CellRec> Cells = [];
    public List<(uint Fid, string? Edid)> Worlds = [];
    public List<NavmRec> Navms = [];
    public List<byte[]> Nvmi = [];
    public byte[]? Nvpp, Nver;
    public ushort NaviVersion = 44, NaviUnknown;
    public Dictionary<uint, (string Sig, string Edid)> Bases = [];
    public List<RefRec> Refs = [];
    public List<string> Errors = [];

    public static PluginNav Read(string path, string name)
    {
        var data = File.ReadAllBytes(path);
        return Read(data, name);
    }

    public static PluginNav Read(byte[] b, string name)
    {
        var p = new PluginNav { Name = name };
        if (b.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(b) != 0x34534554) { p.Errors.Add("not a TES4 plugin"); return p; }
        var hsize = EspRecords.Size(b.AsSpan(4));
        p.Flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8));
        var masters = new List<string>();
        var h = b.AsSpan(24, Math.Min(hsize, b.Length - 24));
        for (var i = 0; i + 6 <= h.Length;)
        {
            int len = BinaryPrimitives.ReadUInt16LittleEndian(h[(i + 4)..]);
            if (i + 6 + len > h.Length) break;
            if (h[i] == 'M' && h[i + 1] == 'A' && h[i + 2] == 'S' && h[i + 3] == 'T')
                masters.Add(EspRecords.PluginName(h.Slice(i + 6, len)));
            i += 6 + len;
        }
        p.Masters = masters.ToArray();
        var pos = 24 + hsize;
        while (pos + 24 <= b.Length)
        {
            var gsize = EspRecords.Size(b.AsSpan(pos + 4));
            var label = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
            if (BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos)) != Rec.Grup || gsize < 24 || pos + gsize > b.Length)
            {
                p.Errors.Add($"bad top-level group at {pos}");
                break;
            }
            if (label is Rec.Wrld or Rec.Cell or Rec.Navi or Rec.Door or Rec.Furn or Rec.Idlm)
                p.Walk(b, pos + 24, pos + gsize, new Ctx(label, 0, -1, -1, []));
            pos += gsize;
        }
        return p;
    }

    private sealed record Ctx(uint Top, uint World, int Cell, int LastCell, (int Type, uint Label)[] Path);

    private void Walk(byte[] b, int pos, int end, Ctx ctx)
    {
        var lastCell = -1;
        while (pos + 24 <= end)
        {
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos));
            var size = EspRecords.Size(b.AsSpan(pos + 4));
            if (sig == Rec.Grup)
            {
                if (size < 24 || pos + size > end) { Errors.Add($"bad group at {pos}"); return; }
                var label = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
                var type = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(pos + 12));
                var c = ctx;
                switch (type)
                {
                    case 1: c = ctx with { World = label, Path = [] }; break;
                    case 2 or 4: c = ctx with { Path = [(type, label)] }; break;
                    case 3 or 5: c = ctx with { Path = [.. ctx.Path.Take(1), (type, label)] }; break;
                    case 6:
                        var ci = lastCell;
                        if (ci < 0 || Cells[ci].Fid != label)
                        {
                            Cells.Add(new CellRec(label, 0, false, ctx.World, false, 0, 0, null, false));
                            ci = Cells.Count - 1;
                        }
                        c = ctx with { Cell = ci };
                        break;
                }
                Walk(b, pos + 24, pos + size, c);
                pos += size;
                continue;
            }
            if (pos + 24 + size > end) { Errors.Add($"record past its group at {pos}"); return; }
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
            var fid = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12));
            var raw = b.AsSpan(pos + 24, size);
            try
            {
                switch (sig)
                {
                    case Rec.Cell: lastCell = ReadCell(raw, flags, fid, ctx.World); break;
                    case Rec.Wrld:
                        string? wed = null;
                        if ((flags & Rec.FDeleted) == 0)
                        {
                            var wd = Rec.Body(raw, flags);
                            foreach (var (s2, o2, l2) in Rec.Subs(wd))
                                if (s2 == 0x44494445) { wed = Encoding.Latin1.GetString(wd, o2, l2).TrimEnd('\0'); break; }
                        }
                        Worlds.Add((fid, wed));
                        break;
                    case Rec.Navm: ReadNavm(raw, flags, fid, ctx.Cell); break;
                    case Rec.Refr: ReadRefr(raw, flags, fid, ctx.Cell); break;
                    case Rec.Navi:
                        NaviVersion = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(pos + 20));
                        NaviUnknown = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(pos + 22));
                        ReadNavi(raw, flags);
                        break;
                    case Rec.Door or Rec.Furn or Rec.Idlm when ctx.Top == sig:
                        var d = (flags & Rec.FDeleted) != 0 ? [] : Rec.Body(raw, flags);
                        string edid = "";
                        foreach (var (s, o, l) in Rec.Subs(d))
                            if (s == 0x44494445) { edid = Encoding.Latin1.GetString(d, o, l).TrimEnd('\0'); break; }
                        Bases[fid] = (Encoding.ASCII.GetString(BitConverter.GetBytes(sig)), edid);
                        break;
                }
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
                Errors.Add($"{Encoding.ASCII.GetString(BitConverter.GetBytes(sig))} {fid:X8}: {e.Message}");
            }
            pos += 24 + size;
        }
    }

    private int ReadCell(ReadOnlySpan<byte> raw, uint flags, uint fid, uint world)
    {
        bool hasGrid = false, interior = false;
        int gx = 0, gy = 0;
        string? edid = null;
        if ((flags & Rec.FDeleted) == 0)
        {
            var d = Rec.Body(raw, flags);
            foreach (var (s, o, l) in Rec.Subs(d))
            {
                if (s == 0x434C4358 && l >= 8) { hasGrid = true; gx = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o)); gy = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o + 4)); } // XCLC
                else if (s == 0x44494445) edid = Encoding.Latin1.GetString(d, o, l).TrimEnd('\0');                    // EDID
                else if (s == 0x41544144 && l >= 1) interior = (d[o] & 1) != 0;                                          // DATA
            }
        }
        Cells.Add(new CellRec(fid, flags, true, world, hasGrid, gx, gy, edid, interior));
        return Cells.Count - 1;
    }

    private void ReadNavm(ReadOnlySpan<byte> raw, uint flags, uint fid, int cell)
    {
        NavSummary? s = null;
        string? err = null;
        if ((flags & Rec.FDeleted) == 0)
        {
            try
            {
                var d = Rec.Body(raw, flags);
                err = "no NVNM";
                foreach (var (sg, off, len) in Rec.Subs(d))
                    if (sg == 0x4D4E564E) { s = NavSummary.Of(d.AsSpan(off, len)); err = null; break; }   // NVNM
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException) { err = e.Message; }
        }
        Navms.Add(new NavmRec(fid, flags, cell, raw.ToArray(), s, err));
    }

    private void ReadRefr(ReadOnlySpan<byte> raw, uint flags, uint fid, int cell)
    {
        var r = new RefRec { Fid = fid, Flags = flags, Cell = cell };
        if (raw.Length > 0)
        {
            var d = Rec.Body(raw, flags);
            foreach (var (s, o, l) in Rec.Subs(d))
            {
                var v = d.AsSpan(o, l);
                switch (s)
                {
                    case 0x454D414E when l >= 4: r.Base = BinaryPrimitives.ReadUInt32LittleEndian(v); break;                       // NAME
                    case 0x41544144 when l >= 24:                                                                                   // DATA
                        r.Pos = new Vec3(BinaryPrimitives.ReadSingleLittleEndian(v), BinaryPrimitives.ReadSingleLittleEndian(v[4..]), BinaryPrimitives.ReadSingleLittleEndian(v[8..]));
                        r.Rot = new Vec3(BinaryPrimitives.ReadSingleLittleEndian(v[12..]), BinaryPrimitives.ReadSingleLittleEndian(v[16..]), BinaryPrimitives.ReadSingleLittleEndian(v[20..]));
                        break;
                    case 0x4C455458 when l >= 16:                                                                                   // XTEL
                        r.HasXtel = true; r.XtelDoor = BinaryPrimitives.ReadUInt32LittleEndian(v);
                        r.XtelPos = new Vec3(BinaryPrimitives.ReadSingleLittleEndian(v[4..]), BinaryPrimitives.ReadSingleLittleEndian(v[8..]), BinaryPrimitives.ReadSingleLittleEndian(v[12..]));
                        break;
                    case 0x50444E58 when l >= 6:                                                                                    // XNDP
                        r.HasXndp = true; r.XndpNav = BinaryPrimitives.ReadUInt32LittleEndian(v); r.XndpTri = BinaryPrimitives.ReadUInt16LittleEndian(v[4..]);
                        break;
                    case 0x4B524D58: r.Xmrk = true; break;                                                                         // XMRK
                    case 0x44494445: r.Edid = Encoding.Latin1.GetString(v).TrimEnd('\0'); break;
                }
            }
        }
        Refs.Add(r);
    }

    private void ReadNavi(ReadOnlySpan<byte> raw, uint flags)
    {
        var d = Rec.Body(raw, flags);
        foreach (var (s, o, l) in Rec.Subs(d))
        {
            var v = d.AsSpan(o, l).ToArray();
            if (s == 0x494D564E) Nvmi.Add(v);       // NVMI
            else if (s == 0x5050564E) Nvpp = v;     // NVPP
            else if (s == 0x5245564E) Nver = v;     // NVER
        }
    }
}
