using System.Text;

namespace Concord.Core.Formats;

/// <summary>A PE image read for comparing two builds: sections, data directories, exports, debug entries (CodeView PDB
/// path). Only what the compare needs; no dependency.</summary>
public sealed class PeImage
{
    public sealed record Section(string Name, uint Va, uint VSize, uint RawPtr, uint RawSize);
    public sealed record Debug(uint Type, uint Size, uint TimeStamp, uint RawPtr, string? Pdb);

    public byte[] Bytes { get; }
    public uint TimeDateStamp { get; }
    public uint CheckSum { get; }
    public int PeOffset { get; }
    public List<Section> Sections { get; } = [];
    public List<(uint Va, uint Size)> Directories { get; } = [];
    public List<(int Ordinal, string Name, uint Rva)> Exports { get; } = [];
    public List<Debug> DebugEntries { get; } = [];

    private static readonly string[] DirNames =
        ["EXPORT", "IMPORT", "RESOURCE", "EXCEPTION", "SECURITY", "BASERELOC", "DEBUG", "ARCHITECTURE", "GLOBALPTR", "TLS",
         "LOAD_CONFIG", "BOUND_IMPORT", "IAT", "DELAY_IMPORT", "COM_DESCRIPTOR", "RESERVED"];

    public static string DirName(int i) => i < DirNames.Length ? DirNames[i] : $"DIR{i}";

    public PeImage(byte[] b)
    {
        Bytes = b;
        if (b.Length < 0x40 || b[0] != 'M' || b[1] != 'Z') throw new InvalidDataException("not a PE file (no MZ header)");
        PeOffset = BitConverter.ToInt32(b, 0x3C);
        if (PeOffset <= 0 || PeOffset + 24 > b.Length || BitConverter.ToUInt32(b, PeOffset) != 0x4550) throw new InvalidDataException("not a PE file (no PE signature)");
        var coff = PeOffset + 4;
        int nSections = BitConverter.ToUInt16(b, coff + 2);
        TimeDateStamp = BitConverter.ToUInt32(b, coff + 4);
        int optSize = BitConverter.ToUInt16(b, coff + 16);
        var opt = coff + 20;
        var magic = BitConverter.ToUInt16(b, opt);
        var pe32Plus = magic == 0x20B;
        CheckSum = BitConverter.ToUInt32(b, opt + 64);
        var nDirsAt = opt + (pe32Plus ? 108 : 92);
        var nDirs = (int)Math.Min(BitConverter.ToUInt32(b, nDirsAt), 16);
        for (var i = 0; i < nDirs; i++) Directories.Add((BitConverter.ToUInt32(b, nDirsAt + 4 + i * 8), BitConverter.ToUInt32(b, nDirsAt + 8 + i * 8)));
        var sec = opt + optSize;
        for (var i = 0; i < nSections; i++)
        {
            var o = sec + i * 40;
            var name = Encoding.ASCII.GetString(b, o, 8).TrimEnd('\0');
            Sections.Add(new Section(name, BitConverter.ToUInt32(b, o + 12), BitConverter.ToUInt32(b, o + 8), BitConverter.ToUInt32(b, o + 20), BitConverter.ToUInt32(b, o + 16)));
        }
        ReadExports();
        ReadDebug();
    }

    public int? RvaToOffset(uint rva)
    {
        foreach (var s in Sections)
            if (rva >= s.Va && rva < s.Va + Math.Max(s.VSize, s.RawSize))
            {
                var off = (long)s.RawPtr + rva - s.Va;
                return off < Bytes.Length ? (int)off : null;
            }
        return null;
    }

    private string CString(int off)
    {
        var end = off;
        while (end < Bytes.Length && Bytes[end] != 0) end++;
        return Encoding.ASCII.GetString(Bytes, off, end - off);
    }

    private void ReadExports()
    {
        if (Directories.Count < 1 || Directories[0].Size == 0 || RvaToOffset(Directories[0].Va) is not { } d) return;
        var b = Bytes;
        var ordBase = BitConverter.ToInt32(b, d + 16);
        var nFuncs = BitConverter.ToInt32(b, d + 20);
        var nNames = BitConverter.ToInt32(b, d + 24);
        if (RvaToOffset(BitConverter.ToUInt32(b, d + 28)) is not { } funcs) return;
        var names = RvaToOffset(BitConverter.ToUInt32(b, d + 32));
        var ords = RvaToOffset(BitConverter.ToUInt32(b, d + 36));
        var named = new Dictionary<int, string>();
        if (names is { } n && ords is { } o)
            for (var i = 0; i < nNames && i < 65536; i++)
                if (RvaToOffset(BitConverter.ToUInt32(b, n + i * 4)) is { } s) named[BitConverter.ToUInt16(b, o + i * 2)] = CString(s);
        for (var i = 0; i < nFuncs && i < 65536; i++)
        {
            var rva = BitConverter.ToUInt32(b, funcs + i * 4);
            if (rva != 0) Exports.Add((ordBase + i, named.GetValueOrDefault(i, ""), rva));
        }
    }

    private void ReadDebug()
    {
        if (Directories.Count < 7 || Directories[6].Size == 0 || RvaToOffset(Directories[6].Va) is not { } d) return;
        var count = (int)(Directories[6].Size / 28);
        for (var i = 0; i < count; i++)
        {
            var o = d + i * 28;
            if (o + 28 > Bytes.Length) break;
            var type = BitConverter.ToUInt32(Bytes, o + 12);
            var size = BitConverter.ToUInt32(Bytes, o + 16);
            var ptr = BitConverter.ToUInt32(Bytes, o + 24);
            string? pdb = null;
            // CodeView RSDS: signature, 16-byte GUID, age, then the PDB path
            if (type == 2 && ptr + 24 < Bytes.Length && BitConverter.ToUInt32(Bytes, (int)ptr) == 0x53445352)
                pdb = CString((int)ptr + 24);
            DebugEntries.Add(new Debug(type, size, BitConverter.ToUInt32(Bytes, o + 4), ptr, pdb));
        }
    }

    /// <summary>Where a file offset lies: "headers", a section, plus a data directory or a debug entry's data.</summary>
    public string Where(long off, out uint rva)
    {
        rva = (uint)off;
        foreach (var s in Sections)
        {
            if (off < s.RawPtr || off >= s.RawPtr + s.RawSize) continue;
            rva = (uint)(s.Va + off - s.RawPtr);
            var label = s.Name;
            for (var i = 0; i < Directories.Count; i++)
                if (Directories[i].Size > 0 && rva >= Directories[i].Va && rva < Directories[i].Va + Directories[i].Size) label += "/" + DirName(i);
            foreach (var dbg in DebugEntries)
                if (off >= dbg.RawPtr && off < dbg.RawPtr + dbg.Size) label += $"/debugdata(type {dbg.Type})";
            return label;
        }
        return "headers";
    }
}

/// <summary>Two builds of one DLL compared (the pecompare method of the 18 Dec fmrebuild lane): exports, section layout and
/// bytes, every differing byte range with where it lies. Verdict SAME-CODE when exports and section layout match, .text is
/// byte-identical and every difference is a known build stamp: the link time, the debug directory and CodeView GUID, or
/// MSVC's anonymous-namespace tag (?A0x........, hashed from the source path) in RTTI names.</summary>
public static class PeCompare
{
    public sealed record Range(long From, long To, string Where, uint Rva, string Old, string New, string Kind);

    public sealed class Result
    {
        public bool ExportsSame { get; set; }
        public bool LayoutSame { get; set; }
        public bool TextSame { get; set; }
        public long OldSize { get; set; }
        public long NewSize { get; set; }
        public int DiffBytes { get; set; }
        public List<Range> Ranges { get; set; } = [];
        public List<string> Sections { get; set; } = [];
        public List<string> Exports { get; set; } = [];
        public string? OldPdb { get; set; }
        public string? NewPdb { get; set; }
        /// <summary>SAME-CODE | DIFFERENT-CODE | DIFFERENT-LAYOUT</summary>
        public string Verdict { get; set; } = "";
        public List<string> Notes { get; set; } = [];
    }

    public static Result Compare(byte[] oldBytes, byte[] newBytes)
    {
        var o = new PeImage(oldBytes);
        var n = new PeImage(newBytes);
        var r = new Result { OldSize = oldBytes.Length, NewSize = newBytes.Length };
        r.ExportsSame = o.Exports.SequenceEqual(n.Exports);
        r.Exports = o.Exports.Select(e => $"{e.Ordinal} {e.Name} {e.Rva:x8}").ToList();
        r.LayoutSame = o.Sections.Count == n.Sections.Count && o.Sections.Zip(n.Sections).All(p =>
            p.First.Name == p.Second.Name && p.First.Va == p.Second.Va && p.First.VSize == p.Second.VSize && p.First.RawSize == p.Second.RawSize);
        foreach (var (a, b) in o.Sections.Zip(n.Sections))
        {
            var same = Span(oldBytes, a.RawPtr, a.RawSize).SequenceEqual(Span(newBytes, b.RawPtr, b.RawSize));
            if (a.Name == ".text") r.TextSame = same;
            r.Sections.Add($"{a.Name,-8} va {a.Va:x8}/{b.Va:x8} vsize {a.VSize,9}/{b.VSize,-9} raw {a.RawSize,9}/{b.RawSize,-9} bytes-identical={same}");
        }
        if (o.Sections.Count != n.Sections.Count) r.Notes.Add("section count differs");
        r.OldPdb = o.DebugEntries.FirstOrDefault(d => d.Pdb != null)?.Pdb;
        r.NewPdb = n.DebugEntries.FirstOrDefault(d => d.Pdb != null)?.Pdb;
        var len = Math.Min(oldBytes.Length, newBytes.Length);
        long start = -1;
        for (var i = 0; i <= len; i++)
        {
            var differs = i < len && oldBytes[i] != newBytes[i];
            if (differs) { r.DiffBytes++; if (start < 0) start = i; continue; }
            if (start < 0) continue;
            var where = o.Where(start, out var rva);
            var kind = Classify(o, n, oldBytes, newBytes, start, i - 1, where);
            r.Ranges.Add(new Range(start, i - 1, where, rva, Hex(oldBytes, start, i - start), Hex(newBytes, start, i - start), kind));
            start = -1;
        }
        if (oldBytes.Length != newBytes.Length) r.Notes.Add($"file sizes differ: {oldBytes.Length} vs {newBytes.Length}");
        r.Verdict = !r.LayoutSame || oldBytes.Length != newBytes.Length ? "DIFFERENT-LAYOUT"
            : r.ExportsSame && r.TextSame && r.Ranges.All(x => x.Kind != "code/data") ? "SAME-CODE" : "DIFFERENT-CODE";
        return r;
    }

    private static ReadOnlySpan<byte> Span(byte[] b, uint ptr, uint size) =>
        ptr >= b.Length ? ReadOnlySpan<byte>.Empty : b.AsSpan((int)ptr, (int)Math.Min(size, (uint)(b.Length - ptr)));

    private static string Hex(byte[] b, long from, long count) => Convert.ToHexString(b, (int)from, (int)Math.Min(count, 48)).ToLowerInvariant();

    /// <summary>timestamp | debug | anon-namespace-tag | code/data.</summary>
    private static string Classify(PeImage o, PeImage n, byte[] a, byte[] b, long from, long to, string where)
    {
        if (where == "headers") return "timestamp";
        if (where.Contains("/DEBUG") || where.Contains("debugdata")) return "debug";
        // MSVC's anonymous-namespace tag: "?A0x" + 8 hex digits; the differing bytes are inside the 8 digits
        for (var s = Math.Max(0, from - 12); s <= from; s++)
            if (s + 12 <= a.Length && a[s] == '?' && a[s + 1] == 'A' && a[s + 2] == '0' && a[s + 3] == 'x' && to < s + 12 &&
                b[s] == '?' && b[s + 1] == 'A' && b[s + 2] == '0' && b[s + 3] == 'x')
                return "anon-namespace-tag";
        // the link time copied elsewhere (rare outside the debug directory): all four bytes stand there, the old time in the
        // old file and the new one in the new; one changed byte that happens to equal a byte of the time is code
        for (var s = Math.Max(0, from - 3); s <= from; s++)
            if (to < s + 4 && s + 4 <= a.Length && s + 4 <= b.Length &&
                BitConverter.ToUInt32(a, (int)s) == o.TimeDateStamp && BitConverter.ToUInt32(b, (int)s) == n.TimeDateStamp) return "timestamp";
        return "code/data";
    }

    public static string Render(Result r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"verdict: {r.Verdict} (exports identical={r.ExportsSame}, layout identical={r.LayoutSame}, .text identical={r.TextSame})");
        sb.AppendLine($"file size old={r.OldSize} new={r.NewSize}; differing bytes: {r.DiffBytes} in {r.Ranges.Count} range(s)");
        foreach (var n in r.Notes) sb.AppendLine("NOTE: " + n);
        sb.AppendLine($"pdb old={r.OldPdb ?? "-"} new={r.NewPdb ?? "-"}");
        sb.AppendLine("exports:");
        foreach (var e in r.Exports) sb.AppendLine("  " + e);
        sb.AppendLine("sections:");
        foreach (var s in r.Sections) sb.AppendLine("  " + s);
        foreach (var g in r.Ranges.GroupBy(x => x.Kind)) sb.AppendLine($"{g.Key}: {g.Count()} range(s), {g.Sum(x => x.To - x.From + 1)} bytes");
        foreach (var x in r.Ranges.Take(200))
            sb.AppendLine($"  file {x.From:x6}-{x.To:x6} ({x.To - x.From + 1} bytes) rva {x.Rva:x8} in {x.Where} [{x.Kind}]\n    old: {x.Old} | new: {x.New}");
        return sb.ToString();
    }
}
