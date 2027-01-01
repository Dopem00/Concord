using System.Buffers.Binary;

namespace Concord.Core.Navmesh.NaviPatch;

/// <summary>One NAVM record as the NAVI patch sees it: FormID (file-local), flags, and its NVNM head when it is not
/// deleted and readable.</summary>
public sealed record NaviNavm(uint Fid, uint Flags, NvnmHead? Head, string? Error)
{
    public bool Deleted => (Flags & NaviSig.FDeleted) != 0;
}

/// <summary>What one plugin carries for NAVI work, file-local, read in one pass with no houseCARL: the TES4 header
/// (masters, flags, HEDR record count), every NAVM (in any WRLD / CELL group) and the NAVI record's NVER / NVMI / NVPP /
/// NVSI (other NAVI fields kept as they are).</summary>
public sealed class NaviPlugin
{
    public string Name = "", Path = "";
    public uint Flags;
    public uint? HedrRecords;
    public List<string> Masters = [];
    public List<NaviNavm> Navms = [];
    public bool HasNavi;
    public uint NaviFid, NaviFlags;
    public ushort NaviVersion = 44, NaviUnknown;
    public uint? Nver;
    public List<(byte[] Raw, NvmiEntry? Entry, string? Error)> Nvmi = [];
    public byte[]? NvppRaw;
    public NvppData? Nvpp;
    public string? NvppError;
    public uint[]? Nvsi;
    public List<NaviSub> OtherNaviFields = [];
    public List<string> Errors = [];
    public NaviResolver R = new([], "");

    public bool Light => (Flags & NaviSig.FLight) != 0;

    public static NaviPlugin Read(string path) => Read(File.ReadAllBytes(path), System.IO.Path.GetFileName(path), path);

    public static NaviPlugin Read(byte[] b, string name, string path = "")
    {
        var p = new NaviPlugin { Name = name, Path = path };
        if (b.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(b) != NaviSig.Tes4)
        {
            p.Errors.Add("not a Skyrim plugin (no TES4 header)");
            return p;
        }
        var hsize = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4));
        if (24 + (long)hsize > b.Length)
        {
            p.Errors.Add($"the TES4 header says {hsize} bytes, the file has {b.Length - 24} after it");
            return p;
        }
        p.Flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8));
        var hsubs = NaviFraming.Read(b.AsSpan(24, (int)hsize), out var herr);
        foreach (var s in hsubs)
        {
            if (s.Sig == NaviSig.Mast) p.Masters.Add(Formats.EspRecords.PluginName(s.Data));
            else if (s.Sig == NaviSig.Hedr && s.Data.Length >= 8) p.HedrRecords = BinaryPrimitives.ReadUInt32LittleEndian(s.Data.AsSpan(4));
        }
        if (herr != null) p.Errors.Add("TES4 header: " + herr);
        p.R = new NaviResolver(p.Masters, name);
        var pos = 24 + (int)hsize;
        while (pos < b.Length)
        {
            if (pos + 24 > b.Length || BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos)) != NaviSig.Grup)
            {
                p.Errors.Add($"no top-level group at offset {pos}");
                break;
            }
            var gsize = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 4));
            if (gsize < 24 || pos + (long)gsize > b.Length)
            {
                p.Errors.Add($"top-level group at offset {pos} says {gsize} bytes, past the end of the file");
                break;
            }
            var label = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
            // NAVM lives under WRLD and CELL; NAVI has its own group. Nothing else holds navmesh data.
            if (label == NaviSig.Navi || label == NaviSig.Of("WRLD") || label == NaviSig.Of("CELL"))
                p.Walk(b, pos + 24, pos + (int)gsize);
            pos += (int)gsize;
        }
        return p;
    }

    /// <summary>world: the worldspace whose group this is in, top: directly in it, cell: where its cell's record begins.</summary>
    private void Walk(byte[] b, int pos, int end, uint world = 0, int cell = -1, bool top = false)
    {
        while (pos < end)
        {
            if (pos + 24 > end) { Errors.Add($"{end - pos} stray byte(s) at the end of a group (offset {pos})"); return; }
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 4));
            if (sig == NaviSig.Grup)
            {
                if (size < 24 || pos + (long)size > end) { Errors.Add($"group at offset {pos} says {size} bytes, past its parent"); return; }
                var ofWorld = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12)) == 1;
                Walk(b, pos + 24, pos + (int)size, ofWorld ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8)) : world, cell, ofWorld);
                pos += (int)size;
                continue;
            }
            if (pos + 24 + (long)size > end) { Errors.Add($"{NaviSig.Name(sig)} at offset {pos} says {size} bytes, past its group"); return; }
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
            var fid = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12));
            var raw = b.AsSpan(pos + 24, (int)size);
            if (sig == NaviSig.Of("CELL")) cell = top ? -1 : pos;               // the worldspace's persistent cell lies on no square
            try
            {
                if (sig == NaviSig.Navm)
                {
                    ReadNavm(raw, flags, fid);
                    if (world != 0 && Navms[^1].Head is { World: 0 } h) (h.World, h.CellRef) = (world, Square(b, cell, h.Centre));
                }
                else if (sig == NaviSig.Navi)
                {
                    NaviVersion = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(pos + 20));
                    NaviUnknown = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(pos + 22));
                    ReadNavi(raw, flags, fid);
                }
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException)
            {
                Errors.Add($"{NaviSig.Name(sig)} {fid:X8}: {e.Message}");
            }
            pos += 24 + (int)size;
        }
    }

    /// <summary>The square of an outdoor cell the way an entry has it. Some navmeshes outdoors name their cell alone, as one
    /// indoors does (75 of 20,203 on a big list), but the entries of all of them have worldspace and square: the game looks for
    /// them there. Taken from the cell's record, else from the navmesh's middle.</summary>
    private static byte[] Square(byte[] b, int cell, NaviVec middle)
    {
        var (x, y) = ((int)Math.Floor(middle.X / 4096), (int)Math.Floor(middle.Y / 4096));
        if (cell >= 0)
        {
            var raw = b.AsSpan(cell + 24, (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(cell + 4)));
            var at = NaviFraming.Read(NaviFraming.Body(raw, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(cell + 8))), out _).FirstOrDefault(s => s.Sig == NaviSig.Of("XCLC"))?.Data;
            if (at is { Length: >= 8 }) (x, y) = (BinaryPrimitives.ReadInt32LittleEndian(at), BinaryPrimitives.ReadInt32LittleEndian(at.AsSpan(4)));
        }
        var square = new byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(square, (short)y);
        BinaryPrimitives.WriteInt16LittleEndian(square.AsSpan(2), (short)x);
        return square;
    }

    private void ReadNavm(ReadOnlySpan<byte> raw, uint flags, uint fid)
    {
        if ((flags & NaviSig.FDeleted) != 0) { Navms.Add(new NaviNavm(fid, flags, null, null)); return; }
        NvnmHead? head = null;
        string? err = "no NVNM";
        try
        {
            var subs = NaviFraming.Read(NaviFraming.Body(raw, flags), out var ferr);
            if (subs.FirstOrDefault(s => s.Sig == NaviSig.Nvnm) is { } nv) { head = NvnmHead.Parse(nv.Data); err = null; }
            else if (ferr != null) err = ferr;
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException) { err = e.Message; }
        Navms.Add(new NaviNavm(fid, flags, head, err));
    }

    private void ReadNavi(ReadOnlySpan<byte> raw, uint flags, uint fid)
    {
        if (HasNavi) Errors.Add($"a second NAVI record ({fid:X8}); the last one is used");
        HasNavi = true;
        NaviFid = fid;
        NaviFlags = flags;
        Nvmi.Clear(); OtherNaviFields.Clear(); Nver = null; NvppRaw = null; Nvpp = null; NvppError = null; Nvsi = null;
        if ((flags & NaviSig.FDeleted) != 0) { Errors.Add("the NAVI record is marked deleted"); return; }
        var subs = NaviFraming.Read(NaviFraming.Body(raw, flags), out var err);
        if (err != null) Errors.Add("NAVI: " + err);
        foreach (var s in subs)
        {
            if (s.Sig == NaviSig.Nver && s.Data.Length == 4) Nver = BinaryPrimitives.ReadUInt32LittleEndian(s.Data);
            else if (s.Sig == NaviSig.Nvmi)
            {
                try { Nvmi.Add((s.Data, NvmiEntry.Parse(s.Data), null)); }
                catch (Exception e) when (e is InvalidDataException or OverflowException) { Nvmi.Add((s.Data, null, e.Message)); }
            }
            else if (s.Sig == NaviSig.Nvpp)
            {
                NvppRaw = s.Data;
                try { Nvpp = NvppData.Parse(s.Data); }
                catch (Exception e) when (e is InvalidDataException or OverflowException) { NvppError = e.Message; }
            }
            else if (s.Sig == NaviSig.Nvsi && s.Data.Length % 4 == 0)
                Nvsi = Enumerable.Range(0, s.Data.Length / 4).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(s.Data.AsSpan(4 * i))).ToArray();
            else OtherNaviFields.Add(s);
        }
    }
}
