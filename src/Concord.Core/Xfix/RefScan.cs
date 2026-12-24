using System.Buffers.Binary;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>Which of a set of records something else in the load order points at: xEdit's ReferencedByCount &gt; 0, read
/// from the files. Every record of every plugin that can name a target (it defines it or has its plugin as a master) is
/// read; each subrecord's 4-byte-aligned values are matched against the targets' raw FormIDs in that plugin's master
/// space, and VMAD (script properties), whose FormIDs follow strings, at every byte; NVNM is read by its layout
/// (NavmeshLinks). Text subrecords (EditorID, names, model paths) and binary blobs (landscape, offset tables) are
/// skipped. A record does not count as pointing at itself. An unrelated value that happens to equal a target's FormID counts too: the answer errs towards "in use", the
/// safe side for both ports that ask (Stacked Duplicates leaves such a copy alone, Missing Assets calls it BROKEN).</summary>
public static class RefScan
{
    private static readonly HashSet<uint> TextSubs = new[]
    {
        "EDID", "FULL", "DESC", "MODL", "MOD2", "MOD3", "MOD4", "MOD5", "ICON", "MICO", "ICO2", "MIC2", "TX00", "TX01", "TX02",
        "TX03", "TX04", "TX05", "TX06", "TX07", "ITXT", "MODT", "MO2T", "MO3T", "MO4T", "MO5T", "DMDL", "DMDT",
    }.Select(EspRecords.Sig).ToHashSet();

    /// <summary>Binary data that holds no FormIDs: a landscape's heights, normals, vertex colours and texture blends, a
    /// worldspace's offset table and height map. Their bytes are read as values nowhere, so they never count as pointing
    /// at anything (seen on a real list, 22 Dec: two Skyrim.esm LAND height maps "pointed at" two stacked objects, which turned
    /// round which copy Stacked Duplicates kept).</summary>
    private static readonly HashSet<uint> BlobSubs = new[] { "VHGT", "VNML", "VCLR", "VTXT", "OFST", "MHDT" }
        .Select(EspRecords.Sig).ToHashSet();

    private static readonly uint Vmad = EspRecords.Sig("VMAD"), Nvnm = EspRecords.Sig("NVNM");

    /// <summary>Subrecords that hold links to placed objects and other records (enable parent, linked refs, teleport, activate
    /// parents, patrol, multibound, alias forced refs, package targets, conditions, location refs, form lists, scripts,
    /// navmesh doors, a placed object's base, leveled list and container entries, outfit items, spells, perks, keywords). A target whose raw FormID is a small number (master index 0 and object id below 0x10000, e.g.
    /// 0x00000817) is only matched in these: anywhere else such a value is far more often a count or a flag than a link.</summary>
    private static readonly HashSet<uint> LinkSubs = new[]
    {
        "XESP", "XLKR", "XTEL", "XAPR", "XPOD", "XMBR", "XNDP", "XLRL", "XRMR", "XEMI", "XLCN", "ALFR", "ALFL", "ALCO", "ALEQ",
        "PLDT", "PLD2", "PTDA", "PKDT", "CTDA", "LCPR", "LCUN", "LCSR", "LCEP", "LCEC", "ACPR", "ACUN", "ACSR", "ACEP", "ACEC",
        "MNAM", "LNAM", "VMAD", "NVNM", "XOWN", "PDTO", "QSTA", "NAME", "LVLO", "CNTO", "INAM", "SPLO", "PRKR", "KWDA",
    }.Select(EspRecords.Sig).ToHashSet();

    /// <summary>The targets (keys) that at least one record other than themselves points at, each with the first one found
    /// ("Plugin.esp SIG:FORMID in SUB"), so a report can say who.</summary>
    public static Dictionary<ulong, string> Referenced(XfixLoadOrder lo, IReadOnlyCollection<ulong> targets, Action<int, int>? progress = null)
    {
        var hit = new Dictionary<ulong, string>();
        if (targets.Count == 0) return hit;
        var byPlugin = targets.GroupBy(XfixLoadOrder.PluginOf).ToDictionary(g => g.Key, g => g.ToList());
        for (var p = 0; p < lo.Plugins.Count; p++)
        {
            progress?.Invoke(p, lo.Plugins.Count);
            // the targets this plugin can name, in its own master space
            var raw = new Dictionary<uint, ulong>();
            var small = false;
            foreach (var (def, keys) in byPlugin)
                if (def == p || lo.Plugins[p].Masters.Contains(def))
                    foreach (var k in keys)
                        if (!hit.ContainsKey(k) && lo.RawIn(p, k) is { } r)
                        {
                            raw[r] = k;
                            small |= r < 0x10000;
                        }
            if (raw.Count == 0) continue;
            var pi = p;
            EspRecords.Walk(lo.Plugins[p].Path, null, rec =>
            {
                var self = lo.Resolve(pi, rec.FormId);
                foreach (var (sig, data) in rec.Subs())
                {
                    if (TextSubs.Contains(sig) || BlobSubs.Contains(sig)) continue;
                    var s = data.Span;
                    if (sig == Nvnm)
                    {
                        foreach (var v in NavmeshLinks(s))
                            if (raw.TryGetValue(v, out var nk) && nk != self && !hit.ContainsKey(nk))
                                hit[nk] = $"{lo.Plugins[pi].Name} {rec.Signature}:{(self == XfixLoadOrder.None ? rec.FormId.ToString("X8") : lo.FormKey(self))} in NVNM";
                        continue;
                    }
                    var step = sig == Vmad ? 1 : 4;
                    var links = !small || LinkSubs.Contains(sig);
                    for (var i = 0; i + 4 <= s.Length; i += step)
                    {
                        var v = BinaryPrimitives.ReadUInt32LittleEndian(s[i..]);
                        if ((links || v >= 0x10000) && raw.TryGetValue(v, out var k) && k != self && !hit.ContainsKey(k))
                            hit[k] = $"{lo.Plugins[pi].Name} {rec.Signature}:{(self == XfixLoadOrder.None ? rec.FormId.ToString("X8") : lo.FormKey(self))} in {EspRecords.SigName(sig)}";
                    }
                }
            });
        }
        return hit;
    }

    /// <summary>The FormIDs a navmesh's NVNM names: its parent worldspace and cell, the navmeshes of its edge links and its
    /// door references. Layout: version, magic, parent world, parent cell or grid, vertices (12 bytes each), triangles (16),
    /// edge links (type, navmesh, triangle: 10), door triangles (triangle, type, door: 10). A layout that does not add up
    /// gives what was read so far.</summary>
    public static List<uint> NavmeshLinks(ReadOnlySpan<byte> s)
    {
        var r = new List<uint>();
        if (s.Length < 20) return r;
        r.Add(BinaryPrimitives.ReadUInt32LittleEndian(s[8..]));
        r.Add(BinaryPrimitives.ReadUInt32LittleEndian(s[12..]));
        var p = 16;
        bool Skip(ReadOnlySpan<byte> d, int each)
        {
            if (p + 4 > d.Length) return false;
            var n = BinaryPrimitives.ReadInt32LittleEndian(d[p..]);
            if (n < 0 || p + 4 + (long)n * each > d.Length) return false;
            p += 4 + n * each;
            return true;
        }
        if (!Skip(s, 12) || !Skip(s, 16)) return r;
        if (p + 4 > s.Length) return r;
        var links = BinaryPrimitives.ReadInt32LittleEndian(s[p..]);
        if (links < 0 || p + 4 + (long)links * 10 > s.Length) return r;
        for (var i = 0; i < links; i++) r.Add(BinaryPrimitives.ReadUInt32LittleEndian(s[(p + 4 + i * 10 + 4)..]));
        p += 4 + links * 10;
        if (p + 4 > s.Length) return r;
        var doors = BinaryPrimitives.ReadInt32LittleEndian(s[p..]);
        if (doors < 0 || p + 4 + (long)doors * 10 > s.Length) return r;
        for (var i = 0; i < doors; i++) r.Add(BinaryPrimitives.ReadUInt32LittleEndian(s[(p + 4 + i * 10 + 6)..]));
        return r;
    }
}
