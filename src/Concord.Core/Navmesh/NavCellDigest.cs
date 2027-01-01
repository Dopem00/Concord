using Concord.Core.Formats;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Concord.Core.Navmesh;

/// <summary>A fast, fixed 64-bit hash (no per-process seed, so a stamp written today matches tomorrow's). Not for security:
/// it tells "the same input" from "a changed input".</summary>
public static class H64
{
    private const ulong P1 = 0x9E3779B185EBCA87, P2 = 0xC2B2AE3D27D4EB4F, P3 = 0x165667B19E3779F9;

    public static ulong Mix(ulong h)
    {
        h ^= h >> 33; h *= 0xFF51AFD7ED558CCD;
        h ^= h >> 33; h *= 0xC4CEB9FE1A85EC53;
        return h ^ (h >> 33);
    }

    public static ulong Bytes(ReadOnlySpan<byte> d, ulong seed = 0)
    {
        var h = seed ^ P3 ^ ((ulong)d.Length * P1);
        var i = 0;
        for (; i + 8 <= d.Length; i += 8)
        {
            var k = BinaryPrimitives.ReadUInt64LittleEndian(d[i..]) * P2;
            h ^= BitOperations.RotateLeft(k, 31) * P1;
            h = BitOperations.RotateLeft(h, 27) * P1 + P3;
        }
        for (; i < d.Length; i++) h = BitOperations.RotateLeft(h ^ (d[i] * P3), 11) * P1;
        return Mix(h);
    }

    public static ulong Add(ulong h, ulong v) => Mix(h ^ (v + P1 + (h << 6) + (h >> 2)));

    public static ulong Str(string s) => Bytes(Encoding.UTF8.GetBytes(s));

    public static string Hex(ulong h) => h.ToString("x16");
}

/// <summary>One navmesh-relevant record of one plugin, as its file has it (FormIDs file-local). Kind: CELL, LAND, NAVM,
/// REFR, ACHR, a placeable base (STAT, DOOR, ...) or WRLD. Cell / World: the cell and worldspace groups it sits in (for a
/// CELL: itself and its world). Grid: an exterior REFR / ACHR's cell by its position, or a CELL's XCLC. Hash: the fields
/// that can change navmesh (NavStamp's docs list them). Text: a CELL's / WRLD's editor id, a base's model path.</summary>
public struct DigestItem
{
    public byte Kind, Bits;
    public uint Fid, Flags, Cell, World, Base;
    public int Gx, Gy;
    public ulong Hash;
    public string? Text;

    public const byte Interior = 1, HasGrid = 2;
    public readonly bool IsInterior => (Bits & Interior) != 0;
    public readonly bool Gridded => (Bits & HasGrid) != 0;
    public readonly bool Deleted => (Flags & Rec.FDeleted) != 0;
}

/// <summary>What one plugin holds that can change navmesh, read once and cached by the plugin file's size and time
/// (cache\navcells\&lt;plugin&gt;.ncd). Only the WRLD / CELL groups and the placeable base groups are read; record bodies
/// are inflated only where a field is needed (CELL, LAND, REFR / ACHR, bases); a NAVM is hashed as stored.</summary>
public sealed class NavCellDigest
{
    public const byte KCell = 1, KLand = 2, KNavm = 3, KRefr = 4, KAchr = 5, KBase = 6, KWrld = 7;
    private const uint Magic = 0x4443434E; // "NCCD"
    public const int FormatVersion = 1;

    public string Name = "";
    public string[] Masters = [];
    public List<DigestItem> Items = [];
    public List<string> Errors = [];

    /// <summary>The base records a placed reference can stand on: anything with a model the engine gives collision.</summary>
    public static readonly string[] BaseSigs =
        ["STAT", "SCOL", "MSTT", "FURN", "DOOR", "ACTI", "TACT", "CONT", "TREE", "FLOR", "LIGH", "MISC", "WEAP", "AMMO", "BOOK",
         "ALCH", "INGR", "KEYM", "SLGM", "APPA", "ARMO"];
    private static readonly HashSet<uint> Bases = [.. BaseSigs.Select(Rec.Sig)];

    /// <summary>Header flags left out of the hash: compressed (how it is stored), and on a base "has distant LOD" (0x8000)
    /// and on a reference "is full LOD" (0x10000), which LOD tools flip on thousands of records without moving anything.</summary>
    private const uint BaseFlagsOut = Rec.FCompressed | 0x8000, RefFlagsOut = Rec.FCompressed | 0x10000;

    private static readonly uint Land = Rec.Sig("LAND"), Achr = Rec.Sig("ACHR"), Edid = Rec.Sig("EDID"), Data = Rec.Sig("DATA"),
        Xclc = Rec.Sig("XCLC"), Xclw = Rec.Sig("XCLW"), Xcwt = Rec.Sig("XCWT"), Vhgt = Rec.Sig("VHGT"), Name_ = Rec.Sig("NAME"),
        Xscl = Rec.Sig("XSCL"), Xesp = Rec.Sig("XESP"), Xtel = Rec.Sig("XTEL"), Xprm = Rec.Sig("XPRM"), Xmbo = Rec.Sig("XMBO"),
        Modl = Rec.Sig("MODL"), Mod2 = Rec.Sig("MOD2"), Obnd = Rec.Sig("OBND"), Onam = Rec.Sig("ONAM"), Armo = Rec.Sig("ARMO"),
        Scol = Rec.Sig("SCOL");

    // the REFR / ACHR fields that can move ground: base, position + rotation, scale, enable parent, door teleport,
    // primitive (collision box) bounds and bound half-extents
    private static readonly HashSet<uint> RefFields = [Name_, Data, Xscl, Xesp, Xtel, Xprm, Xmbo];
    private static readonly HashSet<uint> CellFields = [Data, Xclc, Xclw, Xcwt];

    public const float CellSize = 4096f;

    public static NavCellDigest Read(string path, string name) => Read(File.ReadAllBytes(path), name);

    public static NavCellDigest Read(byte[] b, string name)
    {
        var p = new NavCellDigest { Name = name };
        if (b.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(b) != 0x34534554) { p.Errors.Add("not a TES4 plugin"); return p; }
        var hsize = EspRecords.Size(b.AsSpan(4));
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
        p.Masters = [.. masters];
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
            if (label is Rec.Wrld or Rec.Cell || Bases.Contains(label)) p.Walk(b, pos + 24, pos + gsize, label, 0, 0);
            pos += gsize;
        }
        return p;
    }

    private void Walk(byte[] b, int pos, int end, uint top, uint world, uint cell)
    {
        while (pos + 24 <= end)
        {
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos));
            var size = EspRecords.Size(b.AsSpan(pos + 4));
            if (sig == Rec.Grup)
            {
                if (size < 24 || pos + size > end) { Errors.Add($"bad group at {pos}"); return; }
                var label = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
                var type = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(pos + 12));
                var (w, c) = type switch
                {
                    1 => (label, 0u),
                    2 or 3 => (0u, 0u),          // interior blocks: no world
                    6 or 8 or 9 or 10 => (world, label),
                    _ => (world, cell),
                };
                Walk(b, pos + 24, pos + size, top, w, c);
                pos += size;
                continue;
            }
            if (pos + 24 + size > end) { Errors.Add($"record past its group at {pos}"); return; }
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
            var fid = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12));
            var raw = b.AsSpan(pos + 24, size);
            try
            {
                if (sig == Rec.Cell) ReadCell(raw, flags, fid, world);
                else if (sig == Rec.Wrld) ReadWorld(raw, flags, fid);
                else if (sig == Rec.Navm)
                    Items.Add(new DigestItem { Kind = KNavm, Fid = fid, Flags = flags, Cell = cell, World = world, Hash = H64.Bytes(raw, flags & ~Rec.FCompressed) });
                else if (sig == Land) ReadLand(raw, flags, fid, cell, world);
                else if (sig == Rec.Refr || sig == Achr) ReadRef(sig == Achr ? KAchr : KRefr, raw, flags, fid, cell, world);
                else if (sig == top && Bases.Contains(sig)) ReadBase(sig, raw, flags, fid);
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
                Errors.Add($"{Encoding.ASCII.GetString(BitConverter.GetBytes(sig))} {fid:X8}: {e.Message}");
            }
            pos += 24 + size;
        }
    }

    /// <summary>A hash over the chosen subrecords (signature + payload, in file order) and the header flags.</summary>
    private static ulong Fields(byte[] d, HashSet<uint> keep, uint flags)
    {
        var h = H64.Mix(flags + 0x51u);
        foreach (var (s, o, l) in Rec.Subs(d))
            if (keep.Contains(s)) h = H64.Add(h, H64.Bytes(d.AsSpan(o, l), s));
        return h;
    }

    private void ReadWorld(ReadOnlySpan<byte> raw, uint flags, uint fid)
    {
        string? edid = null;
        if ((flags & Rec.FDeleted) == 0)
        {
            var d = Rec.Body(raw, flags);
            foreach (var (s, o, l) in Rec.Subs(d))
                if (s == Edid) { edid = Encoding.Latin1.GetString(d, o, l).TrimEnd('\0'); break; }
        }
        Items.Add(new DigestItem { Kind = KWrld, Fid = fid, Flags = flags, World = fid, Text = edid });
    }

    private void ReadCell(ReadOnlySpan<byte> raw, uint flags, uint fid, uint world)
    {
        var it = new DigestItem { Kind = KCell, Fid = fid, Flags = flags, Cell = fid, World = world };
        var d = raw.Length > 0 ? Rec.Body(raw, flags) : [];
        foreach (var (s, o, l) in Rec.Subs(d))
        {
            if (s == Xclc && l >= 8) { it.Bits |= DigestItem.HasGrid; it.Gx = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o)); it.Gy = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o + 4)); }
            else if (s == Edid) it.Text = Encoding.Latin1.GetString(d, o, l).TrimEnd('\0');
            else if (s == Data && l >= 1 && (d[o] & 1) != 0) it.Bits |= DigestItem.Interior;
        }
        // XCLC: only the grid (its land-hide flags are not ground the navmesh stands on)
        var h = H64.Mix((flags & ~Rec.FCompressed) + 0x51u);
        foreach (var (s, o, l) in Rec.Subs(d))
            if (CellFields.Contains(s)) h = H64.Add(h, H64.Bytes(d.AsSpan(o, s == Xclc ? Math.Min(l, 8) : l), s));
        it.Hash = h;
        Items.Add(it);
    }

    private void ReadLand(ReadOnlySpan<byte> raw, uint flags, uint fid, uint cell, uint world)
    {
        var d = raw.Length > 0 ? Rec.Body(raw, flags) : [];
        var h = H64.Mix((flags & ~Rec.FCompressed) + 0x51u);
        foreach (var (s, o, l) in Rec.Subs(d))
            if (s == Vhgt || s == Data) h = H64.Add(h, H64.Bytes(d.AsSpan(o, l), s)); // the height map and its flags
        Items.Add(new DigestItem { Kind = KLand, Fid = fid, Flags = flags, Cell = cell, World = world, Hash = h });
    }

    private void ReadRef(byte kind, ReadOnlySpan<byte> raw, uint flags, uint fid, uint cell, uint world)
    {
        var it = new DigestItem { Kind = kind, Fid = fid, Flags = flags, Cell = cell, World = world };
        var d = raw.Length > 0 ? Rec.Body(raw, flags) : [];
        foreach (var (s, o, l) in Rec.Subs(d))
        {
            if (s == Name_ && l >= 4) it.Base = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
            else if (s == Data && l >= 8 && world != 0)
            {
                // an exterior reference belongs to the cell its position is in (persistent ones sit in the world's
                // persistent cell in the file)
                var x = BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(o));
                var y = BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(o + 4));
                if (float.IsFinite(x) && float.IsFinite(y) && Math.Abs(x) < 1e8 && Math.Abs(y) < 1e8)
                {
                    it.Gx = (int)MathF.Floor(x / CellSize);
                    it.Gy = (int)MathF.Floor(y / CellSize);
                    it.Bits |= DigestItem.HasGrid;
                }
            }
        }
        it.Hash = Fields(d, RefFields, flags & ~RefFlagsOut);
        Items.Add(it);
    }

    private void ReadBase(uint sig, ReadOnlySpan<byte> raw, uint flags, uint fid)
    {
        var d = raw.Length > 0 ? Rec.Body(raw, flags) : [];
        string? model = null;
        var h = H64.Mix((flags & ~BaseFlagsOut) + sig);
        var modelSig = sig == Armo ? Mod2 : Modl;
        foreach (var (s, o, l) in Rec.Subs(d))
        {
            if (s == modelSig && model == null)
            {
                model = ModelPath(Encoding.Latin1.GetString(d, o, l).TrimEnd('\0'));
                if (model != null) h = H64.Add(h, H64.Str(model));
            }
            else if (s == Obnd || sig == Scol && (s == Onam || s == Data)) h = H64.Add(h, H64.Bytes(d.AsSpan(o, l), s));
        }
        Items.Add(new DigestItem { Kind = KBase, Fid = fid, Flags = flags, Hash = h, Text = model });
    }

    /// <summary>A MODL value as a virtual Data path: "meshes/" + the relative path, lower case, forward slashes.</summary>
    public static string? ModelPath(string modl)
    {
        var p = modl.Trim().Replace('\\', '/').TrimStart('/').ToLowerInvariant();
        if (p.Length == 0) return null;
        return p.StartsWith("meshes/", StringComparison.Ordinal) ? p : "meshes/" + p;
    }

    // ---------------------------------------------------------------- cache

    /// <summary>The cache file of one plugin in the cache folder.</summary>
    public static string CacheFile(string dir, string plugin) => Path.Combine(dir, plugin.ToLowerInvariant() + ".ncd");

    /// <summary>The cached digest when it was made from this exact file (path, size, time), else null.</summary>
    public static NavCellDigest? Load(string file, string path, long size, long mtime)
    {
        if (!File.Exists(file)) return null;
        try
        {
            using var br = new BinaryReader(new BufferedStream(File.OpenRead(file), 1 << 16), Encoding.UTF8);
            if (br.ReadUInt32() != Magic || br.ReadInt32() != FormatVersion) return null;
            if (!string.Equals(br.ReadString(), path, StringComparison.OrdinalIgnoreCase) || br.ReadInt64() != size || br.ReadInt64() != mtime) return null;
            var d = new NavCellDigest { Name = br.ReadString() };
            var masters = br.ReadInt32();
            if (masters < 0 || masters > br.BaseStream.Length) return null;
            d.Masters = new string[masters];
            for (var i = 0; i < d.Masters.Length; i++) d.Masters[i] = br.ReadString();
            var n = br.ReadInt32();
            if (n < 0 || n > 50_000_000 || n > br.BaseStream.Length / 39) return null; // an item takes 39 bytes or more
            d.Items = new List<DigestItem>(n);
            for (var i = 0; i < n; i++)
            {
                var it = new DigestItem
                {
                    Kind = br.ReadByte(), Bits = br.ReadByte(), Fid = br.ReadUInt32(), Flags = br.ReadUInt32(), Cell = br.ReadUInt32(),
                    World = br.ReadUInt32(), Base = br.ReadUInt32(), Gx = br.ReadInt32(), Gy = br.ReadInt32(), Hash = br.ReadUInt64(),
                };
                if (br.ReadBoolean()) it.Text = br.ReadString();
                d.Items.Add(it);
            }
            var errors = br.ReadInt32();
            for (var i = 0; i < errors; i++) d.Errors.Add(br.ReadString());
            return d;
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            return null; // a damaged cache file is read again from the plugin
        }
    }

    public void Save(string file, string path, long size, long mtime)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Util.AtomicFile.Write(file, s =>
        {
            using var bw = new BinaryWriter(new BufferedStream(s, 1 << 16), Encoding.UTF8, leaveOpen: true);
            bw.Write(Magic); bw.Write(FormatVersion); bw.Write(path); bw.Write(size); bw.Write(mtime);
            bw.Write(Name);
            bw.Write(Masters.Length);
            foreach (var m in Masters) bw.Write(m);
            bw.Write(Items.Count);
            foreach (var it in Items)
            {
                bw.Write(it.Kind); bw.Write(it.Bits); bw.Write(it.Fid); bw.Write(it.Flags); bw.Write(it.Cell); bw.Write(it.World);
                bw.Write(it.Base); bw.Write(it.Gx); bw.Write(it.Gy); bw.Write(it.Hash);
                bw.Write(it.Text != null);
                if (it.Text != null) bw.Write(it.Text);
            }
            bw.Write(Errors.Count);
            foreach (var e in Errors) bw.Write(e);
            bw.Flush();
        });
    }
}
