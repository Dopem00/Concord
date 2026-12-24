using System.Buffers.Binary;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>Where the FormIDs sit in the subrecords of the record types the xEdit port patches override (Skyrim SE
/// layouts, as xEdit defines them): items (WEAP ARMO AMMO MISC ALCH INGR BOOK SCRL KEYM SLGM APPA), NPC_, OTFT, LVLI,
/// LVLN and placed objects (REFR, ACHR). A whole record is copied into the patch, so every FormID in it has to move onto the
/// patch's master list; a subrecord this table does not know may hold a FormID, so Fids answers null and the writer leaves
/// that record out (with the reason) instead of guessing. Lstring: the subrecords that are string ids in a localized
/// plugin.</summary>
public static class XfixFieldLayout
{
    private enum K { Plain, Lstr, All, Vmad, Mods, At }

    private static uint S(string s) => EspRecords.Sig(s);

    public static readonly string[] ItemSigs = ["WEAP", "ARMO", "AMMO", "MISC", "ALCH", "INGR", "BOOK", "SCRL", "KEYM", "SLGM", "APPA"];
    public static readonly string[] RefSigs = ["REFR", "ACHR"];
    public static readonly string[] Sigs = [.. ItemSigs, "NPC_", "OTFT", "LVLI", "LVLN", .. RefSigs];

    private static readonly Dictionary<uint, Dictionary<uint, (K Kind, int[] At)>> Table = BuildTable();

    private static Dictionary<uint, Dictionary<uint, (K, int[])>> BuildTable()
    {
        var t = new Dictionary<uint, Dictionary<uint, (K, int[])>>();
        void Add(string rec, K k, params string[] subs)
        {
            if (!t.TryGetValue(S(rec), out var d)) t[S(rec)] = d = [];
            foreach (var s in subs) d[S(s)] = (k, []);
        }
        void At(string rec, string sub, params int[] at)
        {
            if (!t.TryGetValue(S(rec), out var d)) t[S(rec)] = d = [];
            d[S(sub)] = (K.At, at);
        }
        foreach (var r in ItemSigs)
        {
            Add(r, K.Plain, "EDID", "OBND", "MODL", "MODT", "MOD2", "MO2T", "MOD3", "MO3T", "MOD4", "MO4T", "MOD5", "MO5T", "ICON", "MICO",
                "ICO2", "MIC2", "KSIZ", "EAMT", "DATA");
            Add(r, K.Lstr, "FULL", "DESC");
            Add(r, K.All, "KWDA", "YNAM", "ZNAM", "ETYP", "BIDS", "BAMT", "EITM");
            Add(r, K.Vmad, "VMAD");
            Add(r, K.Mods, "MODS", "MO2S", "MO3S", "MO4S", "MO5S");
        }
        // what happens when the object is damaged: DSTD has the explosion at 8 and the debris at 12
        foreach (var r in (string[])[.. ItemSigs, "NPC_"])
        {
            Add(r, K.Plain, "DEST", "DMDL", "DMDT", "DSTF");
            Add(r, K.Mods, "DMDS");
            At(r, "DSTD", 8, 12);
        }
        // WEAP: DATA value / weight / damage, DNAM animation data, VNAM detection level, NNAM embedded node: no FormIDs;
        // CRDT is read by its length (SSE 24 bytes, the spell at 16; LE 16 bytes, at 12)
        Add("WEAP", K.Plain, "DNAM", "VNAM", "NNAM");
        Add("WEAP", K.All, "INAM", "WNAM", "SNAM", "XNAM", "NAM7", "TNAM", "UNAM", "NAM9", "NAM8", "CNAM");
        // ARMO: MODL is a list of armature (ARMA) FormIDs here, not a model path
        Add("ARMO", K.Plain, "DNAM", "BODT", "BOD2", "BMCT");
        Add("ARMO", K.All, "MODL", "RNAM", "TNAM");
        At("AMMO", "DATA", 0);
        Add("AMMO", K.Lstr, "ONAM");
        At("ALCH", "ENIT", 8, 16);
        Add("ALCH", K.All, "EFID");
        Add("ALCH", K.Plain, "EFIT");
        Add("INGR", K.Plain, "ENIT", "EFIT");
        Add("INGR", K.All, "EFID");
        Add("BOOK", K.All, "INAM");
        Add("BOOK", K.Lstr, "CNAM");
        Add("SCRL", K.All, "MDOB", "EFID");
        Add("SCRL", K.Plain, "EFIT");
        At("SCRL", "SPIT", 32);
        Add("SLGM", K.Plain, "SOUL", "SLCP");
        Add("SLGM", K.All, "NAM0");
        Add("APPA", K.Plain, "QUAL");

        Add("NPC_", K.Plain, "EDID", "OBND", "ACBS", "SPCT", "ATKE", "PRKZ", "COCT", "AIDT", "DATA", "DNAM", "NAM5", "NAM6", "NAM7", "NAM8",
            "CSDT", "CSDC", "QNAM", "NAM9", "NAMA", "TINI", "TINC", "TINV", "TIAS", "KSIZ");
        Add("NPC_", K.Lstr, "FULL", "SHRT");
        Add("NPC_", K.All, "INAM", "VTCK", "TPLT", "RNAM", "SPLO", "WNAM", "ANAM", "ATKR", "SPOR", "OCOR", "GWOR", "ECOR", "PKID", "KWDA",
            "CNAM", "PNAM", "HCLF", "ZNAM", "GNAM", "CSDI", "CSCR", "DOFT", "SOFT", "DPLT", "CRIF", "FTST");
        Add("NPC_", K.Vmad, "VMAD");
        At("NPC_", "SNAM", 0);
        At("NPC_", "PRKR", 0);
        At("NPC_", "CNTO", 0);
        At("NPC_", "ATKD", 8, 28);

        Add("OTFT", K.Plain, "EDID");
        Add("OTFT", K.All, "INAM");
        foreach (var r in new[] { "LVLI", "LVLN" })
        {
            Add(r, K.Plain, "EDID", "OBND", "LVLD", "LVLF", "LLCT", "MODL", "MODT");
            Add(r, K.All, "LVLG");
            At(r, "LVLO", 4);
        }

        foreach (var r in RefSigs)
        {
            Add(r, K.Plain, "EDID", "DATA", "XSCL", "XAPD", "XRNK", "XCNT", "XCHG", "XHLP", "XMBO", "XPRM", "XOCP", "XPTL", "XRMR", "XRGD",
                "XRGB", "XRDS", "XLIG", "XALP", "XLCM", "XTRI", "XHTW", "XFVC", "XACT", "XMRK", "FNAM", "TNAM", "XIS2", "XIBS", "XCZA", "XCVL",
                "XCVR", "XLOD", "XPDD", "XPRD", "XPPA", "XWCN", "XWCS", "XWCU", "XMBP");
            Add(r, K.Lstr, "FULL");
            Add(r, K.All, "NAME", "XLKR", "XTNM", "XLRT", "XEZN", "XOWN", "XLCN", "XLRL", "XPOD", "LNAM", "INAM", "XLRM", "XEMI", "XLIB",
                "XATR", "XLTW", "XMBR", "XSPC", "XMRC", "XCZR", "XCZC", "XHOR");
            Add(r, K.Vmad, "VMAD");
            At(r, "XESP", 0);
            At(r, "XNDP", 0);
            At(r, "XAPR", 0);
            At(r, "XLOC", 4);
            At(r, "XPWR", 0);
        }
        return t;
    }

    public static bool Supported(uint recSig) => Table.ContainsKey(recSig);

    /// <summary>True for a subrecord that holds a string id when its plugin is localized.</summary>
    public static bool Lstring(uint recSig, uint subSig) =>
        Table.TryGetValue(recSig, out var d) && d.TryGetValue(subSig, out var k) && k.Kind == K.Lstr;

    /// <summary>The byte offsets of the FormIDs in one subrecord, or null when its layout is not known (or the data does
    /// not fit the layout).</summary>
    public static int[]? Fids(uint recSig, uint subSig, ReadOnlySpan<byte> d)
    {
        if (!Table.TryGetValue(recSig, out var t)) return null;
        // the few that depend on the data or its length
        if (recSig == S("WEAP") && subSig == S("CRDT")) return d.Length switch { 24 => [16], 16 => [12], _ => null };
        if (recSig == S("BOOK") && subSig == S("DATA")) return d.Length < 8 ? null : (d[0] & 0x04) != 0 ? [4] : [];
        if (subSig == S("PDTO") && (recSig == S("ACHR") || recSig == S("REFR")))
            return d.Length < 8 ? null : BinaryPrimitives.ReadUInt32LittleEndian(d) == 0 ? [4] : [];
        // the owner of an entry, then the owner's global (an NPC) or a rank (a faction), then a condition: which of the two only
        // the owner's record says, except when there is none (0) or the rank is -1
        if (subSig == S("COED") && (recSig == S("NPC_") || recSig == S("LVLI") || recSig == S("LVLN")))
            return d.Length == 12 && BinaryPrimitives.ReadUInt32LittleEndian(d[4..]) is 0 or uint.MaxValue ? [0] : null;
        // open by default: a mark without data
        if (recSig == S("REFR") && subSig == S("ONAM")) return d.Length == 0 ? [] : null;
        if (recSig == S("REFR") && subSig == S("XTEL")) return d.Length == 32 ? [0] : null;
        if (!t.TryGetValue(subSig, out var k)) return null;
        switch (k.Kind)
        {
            case K.Plain:
            case K.Lstr:
                return [];
            case K.All:
                return d.Length % 4 != 0 ? null : [.. Enumerable.Range(0, d.Length / 4).Select(i => 4 * i)];
            case K.At:
                var dl = d.Length;
                return k.At.All(o => o + 4 <= dl) ? k.At : null;
            case K.Vmad:
                return Vmad(d);
            default:
                return AltTextures(d);
        }
    }

    /// <summary>Script data (VMAD) of a record without fragments: the object properties' FormIDs. Null when the data does
    /// not read to its exact end (fragments, an unknown property type).</summary>
    public static int[]? Vmad(ReadOnlySpan<byte> d)
    {
        if (d.Length < 6) return null;
        var ver = BinaryPrimitives.ReadInt16LittleEndian(d);
        var fmt = BinaryPrimitives.ReadInt16LittleEndian(d[2..]);
        int n = BinaryPrimitives.ReadUInt16LittleEndian(d[4..]);
        var i = 6;
        var offs = new List<int>();
        var len = d.Length;
        bool Str(ReadOnlySpan<byte> b)
        {
            if (i + 2 > len) return false;
            i += 2 + BinaryPrimitives.ReadUInt16LittleEndian(b[i..]);
            return i <= len;
        }
        bool Obj()
        {
            if (i + 8 > len) return false;
            offs.Add(fmt == 1 ? i : i + 4);   // format 1: FormID, alias, unused; format 2: unused, alias, FormID
            i += 8;
            return true;
        }
        uint Count(ReadOnlySpan<byte> b)
        {
            if (i + 4 > len) return uint.MaxValue;
            var c = BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
            i += 4;
            return c;
        }
        for (var s = 0; s < n; s++)
        {
            if (!Str(d)) return null;
            if (ver >= 4) i++;
            if (i + 2 > len) return null;
            int props = BinaryPrimitives.ReadUInt16LittleEndian(d[i..]);
            i += 2;
            for (var p = 0; p < props; p++)
            {
                if (!Str(d) || i + 1 > len) return null;
                var type = d[i++];
                if (ver >= 4) i++;
                if (i > len) return null;
                switch (type)
                {
                    case 1: if (!Obj()) return null; break;
                    case 2: if (!Str(d)) return null; break;
                    case 3 or 4: i += 4; break;
                    case 5: i += 1; break;
                    case 11:
                    {
                        var c = Count(d);
                        if (c > 100000) return null;
                        for (var j = 0; j < c; j++) if (!Obj()) return null;
                        break;
                    }
                    case 12:
                    {
                        var c = Count(d);
                        if (c > 100000) return null;
                        for (var j = 0; j < c; j++) if (!Str(d)) return null;
                        break;
                    }
                    case 13 or 14:
                    {
                        var c = Count(d);
                        if (c > 100000) return null;
                        i += 4 * (int)c;
                        break;
                    }
                    case 15:
                    {
                        var c = Count(d);
                        if (c > 100000) return null;
                        i += (int)c;
                        break;
                    }
                    default: return null;
                }
                if (i > len) return null;
            }
        }
        return i == len ? [.. offs] : null;
    }

    /// <summary>Alternate textures (MODS / MO2S ...): count, then per entry a sized name, the texture set's FormID and an
    /// index.</summary>
    public static int[]? AltTextures(ReadOnlySpan<byte> d)
    {
        if (d.Length < 4) return null;
        var n = BinaryPrimitives.ReadUInt32LittleEndian(d);
        var i = 4;
        var offs = new List<int>();
        for (var e = 0; e < n; e++)
        {
            if (i + 4 > d.Length) return null;
            var sl = BinaryPrimitives.ReadUInt32LittleEndian(d[i..]);
            if (sl > d.Length) return null;
            i += 4 + (int)sl;
            if (i + 8 > d.Length) return null;
            offs.Add(i);
            i += 8;
        }
        return i == d.Length ? [.. offs] : null;
    }

    private static readonly uint Rnam = S("RNAM"), Ofst = S("OFST");

    /// <summary>A parent cell or worldspace (copied unchanged around the refs, as the UDR patch does): FormID offsets from
    /// UdrPatchWriter's tables, the large references (RNAM) by their count; a subrecord those tables do not name is copied
    /// as it is (known false).</summary>
    public static int[] ContainerFids(uint recSig, uint subSig, ReadOnlySpan<byte> d, out bool known)
    {
        var cell = recSig == EspRecords.Cell;
        var fids = cell ? UdrPatchWriter.CellFids : UdrPatchWriter.WorldFids;
        var plain = cell ? UdrPatchWriter.CellPlain : UdrPatchWriter.WorldPlain;
        known = true;
        if (fids.Contains(subSig)) return [.. Enumerable.Range(0, d.Length / 4).Select(i => 4 * i)];
        if (subSig == Rnam && d.Length >= 8)
        {
            var n = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(d[4..]), (uint)((d.Length - 8) / 8));
            return [.. Enumerable.Range(0, n).Select(i => 8 + 8 * i)];
        }
        if (!plain.Contains(subSig) && subSig != Ofst) known = false;
        return [];
    }
}
