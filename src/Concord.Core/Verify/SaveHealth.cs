using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Verify;

/// <summary>One Papyrus string-table entry near or over the engine's limit: its index, length and what holds it (a script
/// member, an array element, a stack-frame local, a queued call / suspended stack argument). The text is never kept.</summary>
public sealed class LongString
{
    public int Index { get; set; }
    public int Bytes { get; set; }
    public List<string> HeldBy { get; set; } = [];
}

public sealed class NameCount
{
    public string Name { get; set; } = "";
    public long Count { get; set; }
    public NameCount() { }
    public NameCount(string name, long count) => (Name, Count) = (name, count);
}

/// <summary>StorageUtil (PapyrusUtil's co-save data) by family, key prefix and chunk, and the biggest single values.</summary>
public sealed class StorageUsage
{
    public sealed class Group
    {
        public string Name { get; set; } = "";
        public long Keys { get; set; }
        public long Values { get; set; }
        public long Bytes { get; set; }
    }
    public sealed class Big
    {
        public long Bytes { get; set; }
        public string Chunk { get; set; } = "";
        public string Object { get; set; } = "";
        public string Key { get; set; } = "";
        public long Values { get; set; }
    }
    public List<Group> Families { get; set; } = [];
    public List<Group> Prefixes { get; set; } = [];
    public Dictionary<string, long> ChunkBytes { get; set; } = new();
    public List<Big> Biggest { get; set; } = [];
    public List<string> Errors { get; set; } = [];
    public long TotalBytes => ChunkBytes.Values.Sum();
}

public sealed class SaveHealthReport
{
    public string Save { get; set; } = "";
    public string Path { get; set; } = "";
    public string Written { get; set; } = "";
    public long FileBytes { get; set; }
    public int FormVersion { get; set; }
    public int Compression { get; set; }
    public long BodyBytes { get; set; }
    public long PapyrusBytes { get; set; }
    public int ChangeForms { get; set; }
    public long StringBytes { get; set; }
    public string? ParseError { get; set; }
    public Dictionary<string, long> Counts { get; set; } = new();
    public int StringRefBytes { get; set; }
    public long ArrayElements { get; set; }
    public int ActiveResynced { get; set; }
    public long TailBytes { get; set; }
    public List<LongString> LongStrings { get; set; } = [];
    public List<LongString> NearStrings { get; set; } = [];
    public List<NameCount> InstancesByScript { get; set; } = [];
    public List<NameCount> ActiveByScript { get; set; } = [];
    public List<NameCount> FramesByFunction { get; set; } = [];
    public List<NameCount> QueuedByScript { get; set; } = [];
    public List<NameCount> SuspendedByScript { get; set; } = [];
    public List<NameCount> DeepStacks { get; set; } = [];
    public long? CoSaveBytes { get; set; }
    public List<NameCount> CoSaveBlocks { get; set; } = [];
    public StorageUsage? Storage { get; set; }
    public string Verdict { get; set; } = "OK";
    public string VerdictLine { get; set; } = "";
    /// <summary>Fix mods recommended for what was found (KnownFixes), one line each.</summary>
    public List<string> Fixes { get; set; } = [];
    public double Seconds { get; set; }
}

/// <summary>Thresholds of the verdict: near = strings this long count as near the limit; risky stack and StorageUtil sizes.</summary>
public sealed record SaveThresholds(int Near = 3800, int RiskySuspended = 250, int RiskyActive = 500, int RiskyStorageMb = 96, int Top = 25);

/// <summary>Save health (concord saves; ported from a savedoctor.py of the author's): a Skyrim SE save (.ess, LZ4 or zlib) and
/// its co-save, read-only into memory. The Papyrus section is parsed whole (string table, script / instance / reference /
/// array tables and data, active stacks with every frame and opcode, queued calls, suspended stacks) to find
/// strings of 4096+ bytes (a crash on load at engine ID 104661 unless a long-string fix is installed) and what holds them,
/// script bloat and stuck stacks; StorageUtil is sized by key prefix. Verdict OK / RISKY / WILL CRASH. Format notes (SE
/// 1.6 / 1.7, form 78, Papyrus header 6): file-location offsets count the header and screenshot; global table 3 holds one
/// more entry than its count; Papyrus is global type 1001; string refs are u32 once the table holds more than 0xFFFF
/// strings (sized from the script table); VM handles are 64-bit, stack ids 32-bit.</summary>
public static class SaveHealth
{
    public const int Limit = 4096;

    public sealed class ParseException(string m) : Exception(m);

    private sealed class R(byte[] b, int p)
    {
        public readonly byte[] B = b;
        public int P = p;
        public int SRef = 4;
        public byte U8() => B[P++];
        public ushort U16() { var v = BinaryPrimitives.ReadUInt16LittleEndian(B.AsSpan(P)); P += 2; return v; }
        public uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(B.AsSpan(P)); P += 4; return v; }
        public ulong U64() { var v = BinaryPrimitives.ReadUInt64LittleEndian(B.AsSpan(P)); P += 8; return v; }
        public uint S() => SRef == 2 ? U16() : U32();
    }

    // ---------------------------------------------------------------- container
    /// <summary>The decompressed body and the Papyrus section in it.</summary>
    public static (byte[] Body, int PapyrusOffset, int PapyrusLength, int Version, int Compression, int ChangeForms) ReadEss(byte[] b)
    {
        if (b.Length < 30 || Encoding.ASCII.GetString(b, 0, 13) != "TESV_SAVEGAME") throw new ParseException("not a Skyrim SE save (no TESV_SAVEGAME header)");
        var hs = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(13));
        var he = 17 + hs;
        var version = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(17));
        var w = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(he - 10));
        var h = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(he - 6));
        var ct = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(he - 2));
        var p = he + (int)(w * h * 4);
        byte[] body;
        if (ct == 0) body = b[p..];
        else
        {
            var ulen = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p));
            var clen = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p + 4));
            if (p + 8 + clen > b.Length) throw new ParseException("the compressed body runs past the end of the file");
            body = new byte[ulen];
            if (ct == 2)
            {
                var n = K4os.Compression.LZ4.LZ4Codec.Decode(b, p + 8, clen, body, 0, ulen);
                if (n != ulen) throw new ParseException($"LZ4 body: {n} of {ulen} bytes decoded");
            }
            else if (ct == 1)
            {
                using var z = new System.IO.Compression.ZLibStream(new MemoryStream(b, p + 8, clen), System.IO.Compression.CompressionMode.Decompress);
                var read = 0;
                while (read < ulen && z.Read(body, read, ulen - read) is > 0 and var got) read += got;
            }
            else throw new ParseException($"unknown compression {ct}");
        }
        var q = 1;
        var pis = (int)BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(q));
        q += 4 + pis;
        var flt = Enumerable.Range(0, 10).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(q + i * 4))).ToArray();
        q += 100;
        var delta = (int)flt[2] - q;                     // table offsets count the header + screenshot
        var o = (int)flt[5] - delta;
        int? po = null, pl = null;
        for (var i = 0; i < flt[8] + 1 && o + 8 <= body.Length; i++)   // table 3's count is one short in SE saves
        {
            var t = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(o));
            var l = (int)BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(o + 4));
            if (t is < 1000 or > 1010) break;
            if (t == 1001) (po, pl) = (o + 8, l);
            o += 8 + l;
        }
        if (po == null) throw new ParseException("Papyrus section (global data 1001) not found");
        return (body, po.Value, pl!.Value, version, ct, (int)flt[9]);
    }

    // ---------------------------------------------------------------- Papyrus
    private static readonly int[] OpArgs = [0, 3, 3, 3, 3, 3, 3, 3, 3, 3, 2, 2, 2, 2, 2, 3, 3, 3, 3, 3, 1, 2, 2, 3, 2, 3, 1, 3, 3, 3, 2, 2, 3, 3, 4, 4];

    private sealed class Papyrus
    {
        public readonly byte[] B;
        public readonly int Off, End;
        public readonly List<(int Pos, int Len)> Strings = [];
        public int AfterStrings;
        public HashSet<uint> Watch = [];
        public readonly Dictionary<uint, List<string>> Holders = new();
        public readonly Dictionary<uint, (uint Parent, List<uint> Members)> Scripts = new();
        public Dictionary<string, long> InstCount = new(), ActiveByScript = new(), Frames = new(), Msg = new(), Susp = new();
        public List<(int Depth, string Top)> Deep = [];
        public Dictionary<string, long> Counts = new();
        public int SRef, ActiveFailed;
        public long ArrayElems, Tail;
        public bool Parsed;

        public Papyrus(byte[] b, int off, int len) { B = b; Off = off; End = off + len; }

        public string Sval(uint i) => i < Strings.Count ? Encoding.Latin1.GetString(B, Strings[(int)i].Pos, Strings[(int)i].Len) : $"?{i}";

        public void ReadStrings()
        {
            var r = new R(B, Off);
            r.U16();
            var n = r.U32();
            for (var i = 0; i < n; i++)
            {
                var l = r.U16();
                Strings.Add((r.P, l));
                r.P += l;
            }
            AfterStrings = r.P;
        }

        private static void Inc(Dictionary<string, long> d, string k, long by = 1) => d[k] = d.GetValueOrDefault(k) + by;

        private void Hold(uint i, Func<string> where)
        {
            if (!Watch.Contains(i)) return;
            if (!Holders.TryGetValue(i, out var l)) Holders[i] = l = [];
            l.Add(where());
        }

        private int Var(R r, Func<string>? where = null)
        {
            var t = r.U8();
            switch (t)
            {
                case 0 or 3 or 4 or 5: r.P += 4; break;
                case >= 12 and <= 15: r.P += 8; break;
                case 2:
                    var i = r.S();
                    if (where != null) Hold(i, where);
                    break;
                case 1 or 11: r.S(); r.P += 8; break;
                default: throw new ParseException($"variable type {t} at {r.P - 1}");
            }
            return t;
        }

        private void Vars(R r, long n, Func<long, string>? where = null)
        {
            for (long k = 0; k < n; k++)
            {
                var kk = k;
                Var(r, where != null ? () => where(kk) : null);
            }
        }

        private bool CheckScriptTable(int sref)
        {
            var r = new R(B, AfterStrings) { SRef = sref };
            try
            {
                var n = r.U32();
                if (n > 200000) return false;
                var ns = (uint)Strings.Count;
                for (var k = 0; k < Math.Min(n, 50); k++)
                {
                    uint a = r.S(), t = r.S();
                    var m = r.U32();
                    if (a >= ns || t >= ns || m > 5000) return false;
                    for (var j = 0; j < m; j++)
                        if (r.S() >= ns || r.S() >= ns) return false;
                }
                return true;
            }
            catch (ArgumentOutOfRangeException) { return false; }
        }

        private string MemberName(uint sn, long k)
        {
            var chain = new List<List<uint>>();
            var seen = new HashSet<uint>();
            var cur = sn;
            while (Scripts.TryGetValue(cur, out var d) && seen.Add(cur)) { chain.Add(d.Members); cur = d.Parent; }
            var mem = Enumerable.Reverse(chain).SelectMany(x => x).ToList();
            return k >= 0 && k < mem.Count ? Sval(mem[(int)k]) : $"#{k}";
        }

        public void Parse()
        {
            var r = new R(B, AfterStrings);
            SRef = Strings.Count > 0xFFFF && CheckScriptTable(4) ? 4 : CheckScriptTable(2) ? 2 : CheckScriptTable(4) ? 4
                : throw new ParseException("cannot size the string references");
            r.SRef = SRef;
            var ns = r.U32();
            for (var i = 0; i < ns; i++)
            {
                uint name = r.S(), type = r.S();
                var m = r.U32();
                var members = new List<uint>();
                for (var j = 0; j < m; j++) { members.Add(r.S()); r.S(); }
                Scripts[name] = (type, members);
            }
            var ninst = r.U32();
            var instScript = new Dictionary<ulong, uint>();
            for (var i = 0; i < ninst; i++)
            {
                var id = r.U64();
                var sn = r.S();
                r.P += 2 + 2 + 3 + 1;
                instScript[id] = sn;
            }
            foreach (var g in instScript.Values.GroupBy(x => x)) InstCount[Sval(g.Key)] = g.Count();
            var nref = r.U32();
            for (var i = 0; i < nref; i++) { r.U64(); r.S(); }
            var narr = r.U32();
            var arrays = new List<(ulong Id, byte Type, uint Len)>();
            for (var i = 0; i < narr; i++)
            {
                var id = r.U64();
                var at = r.U8();
                if (at is 1 or 11) r.S();
                arrays.Add((id, at, r.U32()));
            }
            ArrayElems = arrays.Sum(a => (long)a.Len);
            r.U32();    // Papyrus runtime
            var nact = r.U32();
            var actives = new List<uint>();
            for (var i = 0; i < nact; i++) { actives.Add(r.U32()); r.U8(); }
            Counts = new() { ["script_defs"] = Scripts.Count, ["instances"] = ninst, ["references"] = nref, ["arrays"] = narr, ["active_scripts"] = nact, ["strings"] = Strings.Count };
            for (var i = 0; i < ninst; i++)
            {
                var id = r.U64();
                var flag = r.U8();
                r.S(); r.U32();
                if ((flag & 4) != 0) r.U32();
                var m = r.U32();
                var sn = instScript.TryGetValue(id, out var x) ? x : (uint?)null;
                Vars(r, m, k => $"member {(sn != null ? Sval(sn.Value) : "?")}.{(sn != null ? MemberName(sn.Value, k) : $"#{k}")}");
            }
            for (var i = 0; i < nref; i++)
            {
                r.U64();
                var flag = r.U8();
                var t = r.S();
                r.U32();
                if ((flag & 4) != 0) r.U32();
                var m = r.U32();
                Vars(r, m, k => $"struct-ref {Sval(t)} #{k}");
            }
            foreach (var (id, _, len) in arrays)
            {
                var rid = r.U64();
                if (rid != id) throw new ParseException($"array data out of step ({rid} != {id})");
                Vars(r, len, k => $"array {id:X} [{k}]");
            }
            for (var i = 0; i < actives.Count; i++)
            {
                uint? next = i + 1 < actives.Count ? actives[i + 1] : null;
                var start = r.P;
                try
                {
                    if (r.U32() != actives[i]) throw new ParseException("active id");
                    var (top, depth) = Active(r);
                    if (next != null && BinaryPrimitives.ReadUInt32LittleEndian(B.AsSpan(r.P)) != next) throw new ParseException("not at the next active script");
                    Inc(ActiveByScript, top);
                    if (depth >= 30) Deep.Add((depth, top));
                }
                catch (Exception e) when (e is ParseException or ArgumentOutOfRangeException or IndexOutOfRangeException)
                {
                    ActiveFailed++;
                    if (next == null) throw new ParseException("the last active script did not parse; stopped before the message queues");
                    // resync on the next id followed by major version 3
                    var pat = new byte[5];
                    BinaryPrimitives.WriteUInt32LittleEndian(pat, next.Value);
                    pat[4] = 3;
                    var j = B.AsSpan(start + 5, End - start - 5).IndexOf(pat);
                    if (j < 0) throw new ParseException("lost step in the active scripts");
                    r.P = start + 5 + j;
                    Inc(ActiveByScript, "<unparsed>");
                }
            }
            var nmsg = r.U32();
            for (var i = 0; i < nmsg; i++)
            {
                var u = r.U8();
                if (u > 2) continue;
                r.U32();
                if (r.U8() != 0) Inc(Msg, Fmd(r, "queued call"));
            }
            for (var which = 0; which < 2; which++)
            {
                var n = r.U32();
                for (var i = 0; i < n; i++)
                {
                    r.U32();
                    if (r.U8() != 0) Inc(Susp, Fmd(r, "suspended stack"));
                    else Inc(Susp, "<no data>");
                }
            }
            Counts["function_messages"] = nmsg;
            Counts["suspended_stacks"] = Susp.Values.Sum();
            Tail = End - r.P;
            Parsed = true;
        }

        private string Fmd(R r, string kind)
        {
            r.U8();
            uint sn = r.S(), ev = r.S();
            var name = $"{Sval(sn)}.{Sval(ev)}";
            Var(r, () => $"{kind} {name} self");
            var n = r.U32();
            Vars(r, n, k => $"{kind} {name} arg{k}");
            return Sval(sn);
        }

        private (string Top, int Depth) Active(R r)
        {
            r.U8(); r.U8();
            Var(r);
            var flag = r.U8();
            r.U8();
            if ((flag & 1) != 0) r.U32();
            var u3 = r.U8();
            if (u3 != 0) Unknown4(r, u3);
            var nf = r.U32();
            if (nf > 2000) throw new ParseException("frame count");
            string? top = null;
            for (var f = 0; f < nf; f++)
            {
                var sn = FrameRead(r);
                if (f == 0) top = sn;
            }
            if (nf > 0) r.U8();
            return (top ?? "<empty>", (int)nf);
        }

        private void Unknown4(R r, byte u3)
        {
            // 1 / 2 / 3 carry a type name and its data (QuestStage, Scene*Results); a size Concord does not know resyncs
            string t;
            if (u3 is 1 or 3) { r.S(); r.U64(); t = Sval(r.S()); }
            else if (u3 == 2) { Var(r); t = Sval(r.S()); }
            else throw new ParseException($"unknown3={u3}");
            switch (t)
            {
                case "QuestStage": r.S(); r.U32(); r.S(); r.U8(); break;
                case "ScenePhaseResults" or "SceneActionResults": r.S(); r.U32(); r.U32(); break;
                case "SceneResults": r.S(); r.U32(); break;
                default: throw new ParseException($"unknown4 type {t}");
            }
        }

        private string FrameRead(R r)
        {
            var nvar = r.U32();
            var flag = r.U8();
            var ftype = r.U8();
            if (ftype > 2) throw new ParseException($"function type {ftype}");
            var sn = r.S();
            r.S();
            var ev = r.S();
            if ((flag & 1) == 0 && ftype == 0) r.S();
            r.U8(); r.U8();
            r.S(); r.S(); r.U32(); r.U8();
            var names = new List<uint>();
            for (int i = 0, n = r.U16(); i < n; i++) { names.Add(r.S()); r.S(); }
            for (int i = 0, n = r.U16(); i < n; i++) { names.Add(r.S()); r.S(); }
            var nop = r.U16();
            for (var i = 0; i < nop; i++)
            {
                var op = r.U8();
                if (op >= OpArgs.Length) throw new ParseException($"opcode {op}");
                for (var a = 0; a < OpArgs[op]; a++) Param(r);
                if (op is 0x17 or 0x18 or 0x19)
                {
                    var (t, v) = Param(r);
                    if (t != 3 || v > 64) throw new ParseException("vararg count");
                    for (var a = 0; a < v; a++) Param(r);
                }
            }
            var ip = r.U32();
            if (nop > 0 && ip > nop) throw new ParseException($"ip {ip} > {nop}");
            var fname = $"{Sval(sn)}.{Sval(ev)}";
            Var(r, () => $"stack frame {fname} self");
            Vars(r, nvar, k => $"stack frame {fname} {(k < names.Count ? Sval(names[(int)k]) : $"#{k}")}");
            Inc(Frames, fname);
            return Sval(sn);
        }

        private (byte T, uint V) Param(R r)
        {
            var t = r.U8();
            switch (t)
            {
                case 0: return (t, 0);
                case 1 or 2:
                    var i = r.S();
                    if (t == 2) Hold(i, () => "opcode literal");
                    return (t, i);
                case 3 or 4: return (t, r.U32());
                case 5: return (t, r.U8());
                default: throw new ParseException($"param type {t}");
            }
        }
    }

    // ---------------------------------------------------------------- co-save: StorageUtil
    private const uint PapyrusUtilUid = 0x424510A2;

    private static string FourCc(uint v)
    {
        var s = new string([(char)(v >> 24 & 0xFF), (char)(v >> 16 & 0xFF), (char)(v >> 8 & 0xFF), (char)(v & 0xFF)]);
        return s.All(c => c is >= ' ' and <= '~') ? s : $"0x{v:X8}";
    }

    private static string PrefixOf(string k)
    {
        k = k.ToLowerInvariant();
        foreach (var sep in new[] { '.', '_', ':' })
            if (k.Contains(sep)) return k[..k.IndexOf(sep)];
        return k;
    }

    /// <summary>"mod.area.key" -> "mod.area" for the families named, else the first part.</summary>
    private static string Prefix2(string k, IReadOnlyCollection<string> deep)
    {
        var p = PrefixOf(k);
        if (deep.Contains(p) && k.Contains('.')) return string.Join(".", k.ToLowerInvariant().Split('.').Take(2));
        return p;
    }

    /// <summary>The co-save's blocks by plugin and the StorageUtil sizes (families: the key prefixes given, each
    /// "x.*", the rest "others").</summary>
    public static (long Size, List<NameCount> Blocks, StorageUsage? Storage) ReadCoSave(string path, IReadOnlyList<string> families, int top)
    {
        var b = Util.LiveFile.ReadAllBytes(path); // the game may write the next co-save now: read with sharing
        if (b.Length < 20 || Encoding.ASCII.GetString(b, 0, 4) != "SKSE") throw new ParseException($"{System.IO.Path.GetFileName(path)} is no SKSE co-save");
        var n = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(16));
        var off = 20;
        var blocks = new List<NameCount>();
        var pu = new List<(string Type, int Start, int Len)>();
        for (var i = 0; i < n && off + 12 <= b.Length; i++)
        {
            uint uid = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(off)), nch = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(off + 4)),
                ln = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(off + 8));
            off += 12;
            blocks.Add(new NameCount(uid == 0 ? "SKSE" : FourCc(uid), ln));
            if (uid == PapyrusUtilUid)
            {
                var o = off;
                for (var c = 0; c < nch && o + 12 <= b.Length; c++)
                {
                    var t = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));
                    var l = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o + 8));
                    o += 12;
                    pu.Add((FourCc(t), o, Math.Min(l, b.Length - o)));
                    o += l;
                }
            }
            off += (int)ln;
        }
        return (b.Length, blocks.OrderByDescending(x => x.Count).ToList(), pu.Count > 0 ? Storage(b, pu, families, top) : null);
    }

    private static StorageUsage Storage(byte[] b, List<(string Type, int Start, int Len)> pu, IReadOnlyList<string> families, int top)
    {
        var u = new StorageUsage();
        var fam = new Dictionary<string, StorageUsage.Group>();
        var pref = new Dictionary<string, StorageUsage.Group>();
        var biggest = new List<StorageUsage.Big>();
        string FamilyOf(string k) => families.FirstOrDefault(f => PrefixOf(k) == f) is { } f ? f + ".*" : "others";
        void Add(Dictionary<string, StorageUsage.Group> d, string key, long values, long bytes)
        {
            if (!d.TryGetValue(key, out var g)) d[key] = g = new StorageUsage.Group { Name = key };
            g.Keys++;
            g.Values += values;
            g.Bytes += bytes;
        }
        foreach (var (typ, start, len) in pu)
        {
            u.ChunkBytes[typ] = u.ChunkBytes.GetValueOrDefault(typ) + len;
            if (typ is not ("INTV" or "FLOV" or "STRV" or "FORV" or "INTL" or "FLOL" or "STRL" or "FORL")) continue;
            var isList = typ.EndsWith('L');
            var toks = Encoding.Latin1.GetString(b, start, len).Split(' ');
            var i = 0;
            try
            {
                var nobj = long.Parse(toks[i++]);
                for (long o = 0; o < nobj; o++)
                {
                    if (i >= toks.Length - 1) break;     // the header count also counts objects that were not written
                    var obj = long.Parse(toks[i]);
                    var nk = long.Parse(toks[i + 1]);
                    i += 2;
                    for (long k = 0; k < nk; k++)
                    {
                        var key = toks[i++];
                        long nb, nv;
                        if (isList)
                        {
                            var cnt = int.Parse(toks[i++]);
                            nb = cnt;
                            for (var j = 0; j < cnt; j++) nb += toks[i + j].Length;
                            i += cnt;
                            nv = cnt;
                        }
                        else { nb = toks[i++].Length + 1; nv = 1; }
                        var kk = key == "\x1b" ? "" : key.Replace('\x07', ' ');
                        nb += key.Length + 1;
                        Add(fam, FamilyOf(kk), nv, nb);
                        Add(pref, Prefix2(kk, families), nv, nb);
                        biggest.Add(new StorageUsage.Big { Bytes = nb, Chunk = typ, Object = $"{obj & 0xFFFFFFFF:X8}", Key = kk, Values = nv });
                    }
                }
            }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException or OverflowException)
            {
                u.Errors.Add($"{typ}: {e.GetType().Name} at token {i}");
            }
        }
        u.Families = fam.Values.OrderByDescending(g => g.Bytes).ToList();
        u.Prefixes = pref.Values.OrderByDescending(g => g.Bytes).ToList();
        u.Biggest = biggest.OrderByDescending(x => x.Bytes).Take(top).ToList();
        return u;
    }

    // ---------------------------------------------------------------- the report
    public static SaveHealthReport Check(string ess, SaveThresholds th, IReadOnlyList<string>? families = null)
    {
        families ??= [];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var fi = new FileInfo(ess);
        var o = new SaveHealthReport { Save = fi.Name, Path = fi.FullName, FileBytes = fi.Length, Written = fi.LastWriteTime.ToString("s") };
        var (body, po, pl, version, ct, changeForms) = ReadEss(Util.LiveFile.ReadAllBytes(ess));
        (o.FormVersion, o.Compression, o.BodyBytes, o.PapyrusBytes, o.ChangeForms) = (version, ct, body.Length, pl, changeForms);
        var pap = new Papyrus(body, po, pl);
        pap.ReadStrings();
        var longIdx = new List<int>();
        var nearIdx = new List<int>();
        for (var i = 0; i < pap.Strings.Count; i++)
            if (pap.Strings[i].Len >= th.Near) (pap.Strings[i].Len >= Limit ? longIdx : nearIdx).Add(i);
        o.StringBytes = pap.Strings.Sum(s => (long)s.Len);
        pap.Watch = longIdx.Concat(nearIdx).Select(i => (uint)i).ToHashSet();
        try { pap.Parse(); }
        catch (Exception e) when (e is ParseException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            o.ParseError = e is ParseException ? e.Message : $"ran past the section ({e.GetType().Name})";
        }
        LongString Row(int i) => new()
        {
            Index = i, Bytes = pap.Strings[i].Len,
            HeldBy = pap.Holders.TryGetValue((uint)i, out var h) && h.Count > 0
                ? h.GroupBy(x => x).OrderByDescending(g => g.Count()).Take(6).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key).ToList()
                : ["(no live holder found)"],
        };
        o.LongStrings = longIdx.OrderByDescending(i => pap.Strings[i].Len).Select(Row).ToList();
        o.NearStrings = nearIdx.OrderByDescending(i => pap.Strings[i].Len).Select(Row).ToList();
        static List<NameCount> TopOf(Dictionary<string, long> d, int n) => d.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Take(n).Select(x => new NameCount(x.Key, x.Value)).ToList();
        o.Counts = pap.Counts;
        o.StringRefBytes = pap.SRef;
        o.ArrayElements = pap.ArrayElems;
        o.ActiveResynced = pap.ActiveFailed;
        o.TailBytes = pap.Tail;
        o.InstancesByScript = TopOf(pap.InstCount, th.Top);
        o.ActiveByScript = TopOf(pap.ActiveByScript, th.Top);
        o.FramesByFunction = TopOf(pap.Frames, th.Top);
        o.QueuedByScript = TopOf(pap.Msg, th.Top);
        o.SuspendedByScript = TopOf(pap.Susp, th.Top);
        o.DeepStacks = pap.Deep.OrderByDescending(d => d.Depth).Take(10).Select(d => new NameCount(d.Top, d.Depth)).ToList();
        var sk = System.IO.Path.ChangeExtension(ess, ".skse");
        if (File.Exists(sk))
        {
            try { (o.CoSaveBytes, o.CoSaveBlocks, o.Storage) = ReadCoSave(sk, families, th.Top); }
            // the .skse is a file of its own: in use or damaged, it must not take the reading of the save with it
            catch (Exception e) when (e is ParseException or IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
            {
                o.ParseError = (o.ParseError != null ? o.ParseError + "; " : "") + (e is ArgumentException or OverflowException ? $"{System.IO.Path.GetFileName(sk)} is damaged or cut short" : e.Message);
            }
        }
        // the verdict
        var why = new List<string>();
        o.Verdict = o.LongStrings.Count > 0 ? "WILL CRASH" : "OK";
        if (o.LongStrings.Count > 0)
            why.Add($"{o.LongStrings.Count} Papyrus string(s) >= {Limit} bytes (longest {o.LongStrings[0].Bytes}) - the save loads only with a long-string fix (engine ID 104661)");
        if (o.NearStrings.Count > 0) why.Add($"{o.NearStrings.Count} string(s) {th.Near}-{Limit - 1} bytes");
        var susp = o.Counts.GetValueOrDefault("suspended_stacks");
        var act = o.Counts.GetValueOrDefault("active_scripts");
        if (susp >= th.RiskySuspended) why.Add($"{susp} suspended stacks (>= {th.RiskySuspended})");
        if (act >= th.RiskyActive) why.Add($"{act} active stacks (>= {th.RiskyActive})");
        var puBytes = o.Storage?.TotalBytes ?? 0;
        if (puBytes >= th.RiskyStorageMb * 1048576L) why.Add($"StorageUtil {puBytes / 1048576.0:0.0} MB (>= {th.RiskyStorageMb} MB)");
        if (o.ParseError != null) why.Add("the Papyrus parse stopped: " + o.ParseError);
        if (o.Verdict == "OK" && why.Count > 0) o.Verdict = "RISKY";
        var notes = new List<string> { $"{act} active / {susp} suspended stacks, {o.Counts.GetValueOrDefault("function_messages")} queued calls" };
        if (o.Storage != null) notes.Add($"StorageUtil {puBytes / 1048576.0:0.0} MB");
        var hold = o.LongStrings.Concat(o.NearStrings).SelectMany(s => s.HeldBy).GroupBy(h => h.Split(" x")[0]).OrderByDescending(g => g.Count()).Take(3).Select(g => g.Key).ToList();
        if (hold.Count > 0) notes.Add("long strings held by " + string.Join(", ", hold));
        o.VerdictLine = $"{o.Verdict}: {(why.Count > 0 ? string.Join("; ", why) : $"no string at or near the {Limit} limit")} [{string.Join("; ", notes)}]";
        if (o.LongStrings.Count > 0) o.Fixes.Add("Fix: " + KnownFixes.LongStringFix());
        else if (o.NearStrings.Count > 0) o.Fixes.Add($"Near the limit: one more step and the save will not load - {KnownFixes.LongStringFix()}");
        o.Seconds = Math.Round(sw.Elapsed.TotalSeconds, 1);
        return o;
    }

    private static string Kb(long n) => n < 1048576 ? $"{n / 1024.0:0.0} KB" : $"{n / 1048576.0:0.00} MB";

    public static string Render(SaveHealthReport o)
    {
        var sb = new StringBuilder();
        void L(string s = "") => sb.AppendLine(s);
        L($"# Save health: {o.Save}");
        L();
        L($"**Verdict: {o.VerdictLine}**");
        L();
        foreach (var f in o.Fixes) L($"**{f}**");
        if (o.Fixes.Count > 0) L();
        L($"- written {o.Written}; file {Kb(o.FileBytes)}, body {Kb(o.BodyBytes)}, Papyrus {Kb(o.PapyrusBytes)} ({o.Counts.GetValueOrDefault("strings")} strings, " +
          $"{Kb(o.StringBytes)} of string text), change forms {o.ChangeForms}, co-save {(o.CoSaveBytes != null ? Kb(o.CoSaveBytes.Value) : "none")}");
        if (o.ParseError != null) L($"- Papyrus parse stopped early: {o.ParseError} (the parts after that point are missing)");
        if (o.Counts.Count > 0)
        {
            L("- " + string.Join(", ", o.Counts.Select(x => $"{x.Key} {x.Value}")));
            L($"- array elements {o.ArrayElements}, string refs {o.StringRefBytes} bytes, unparsed tail {o.TailBytes} bytes, active stacks resynced {o.ActiveResynced}");
        }
        L();
        L("## 1. Long Papyrus strings (text never shown)");
        foreach (var (title, rows) in new[] { ($">= {Limit} bytes (a crash on load without a long-string fix)", o.LongStrings), ("near the limit", o.NearStrings) })
        {
            L();
            L($"### {title}: {rows.Count}");
            if (rows.Count == 0) continue;
            L("| bytes | string # | held by |");
            L("|---:|---:|---|");
            foreach (var s in rows) L($"| {s.Bytes} | {s.Index} | {string.Join("; ", s.HeldBy).Replace("|", "/")} |");
        }
        L();
        L("## 2. Scripts");
        foreach (var (title, rows) in new[] { ("Script instances by script", o.InstancesByScript), ("Active stacks by script (top frame)", o.ActiveByScript),
                     ("Stack frames by function (every frame of the active stacks)", o.FramesByFunction), ("Queued function calls by script", o.QueuedByScript),
                     ("Suspended stacks by script", o.SuspendedByScript) })
        {
            L();
            L($"### {title} ({rows.Count} shown)");
            if (rows.Count == 0) continue;
            L("| script | count |");
            L("|---|---:|");
            foreach (var r in rows) L($"| {r.Name} | {r.Count} |");
        }
        if (o.DeepStacks.Count > 0) sb.AppendLine().AppendLine("Deep stacks (>= 30 frames): " + string.Join(", ", o.DeepStacks.Select(d => $"{d.Name} ({d.Count})")));
        L();
        L("## 3. StorageUtil (PapyrusUtil co-save)");
        if (o.Storage is { } st)
        {
            L();
            L("| family | keys | values | bytes |");
            L("|---|---:|---:|---:|");
            foreach (var g in st.Families) L($"| {g.Name} | {g.Keys} | {g.Values} | {Kb(g.Bytes)} |");
            L();
            L("PapyrusUtil chunks: " + string.Join(", ", st.ChunkBytes.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {Kb(x.Value)}")));
            if (st.Errors.Count > 0) sb.AppendLine().AppendLine("Parse problems: " + string.Join("; ", st.Errors));
            L();
            L($"### Key prefixes (top {Math.Min(30, st.Prefixes.Count)} by bytes)");
            L("| prefix | keys | values | bytes |");
            L("|---|---:|---:|---:|");
            foreach (var g in st.Prefixes.Take(30)) L($"| {(g.Name.Length > 0 ? g.Name : "(empty)")} | {g.Keys} | {g.Values} | {Kb(g.Bytes)} |");
            L();
            L("### Biggest single values (values never shown)");
            L("| bytes | chunk | object | key | values |");
            L("|---:|---|---|---|---:|");
            foreach (var x in st.Biggest) L($"| {Kb(x.Bytes)} | {x.Chunk} | {x.Object} | {x.Key.Replace("|", "/")} | {x.Values} |");
        }
        else L("(no co-save, or no PapyrusUtil data in it)");
        if (o.CoSaveBlocks.Count > 0)
        {
            L();
            L("### Co-save blocks by SKSE plugin");
            L("| plugin | bytes |");
            L("|---|---:|");
            foreach (var p in o.CoSaveBlocks.Take(20)) L($"| {p.Name} | {Kb(p.Count)} |");
        }
        L();
        L($"_{o.Seconds} s_");
        return sb.ToString();
    }

    /// <summary>The StorageUtil part for the co-save report (concord cosave): families, the top key prefixes, chunks.</summary>
    public static string RenderStorage(StorageUsage st)
    {
        var sb = new StringBuilder();
        sb.AppendLine().AppendLine($"## StorageUtil (PapyrusUtil), {Kb(st.TotalBytes)}").AppendLine();
        sb.AppendLine("Keys, values and bytes by family and key prefix (values never shown); 'concord saves' gives the whole save's health.").AppendLine();
        sb.AppendLine("| family / prefix | keys | values | bytes |").AppendLine("|---|---:|---:|---:|");
        foreach (var g in st.Families) sb.AppendLine($"| {g.Name} | {g.Keys} | {g.Values} | {Kb(g.Bytes)} |");
        foreach (var g in st.Prefixes.Take(15)) sb.AppendLine($"| {(g.Name.Length > 0 ? g.Name : "(empty)")} | {g.Keys} | {g.Values} | {Kb(g.Bytes)} |");
        sb.AppendLine().AppendLine("Chunks: " + string.Join(", ", st.ChunkBytes.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {Kb(x.Value)}")));
        if (st.Errors.Count > 0) sb.AppendLine().AppendLine("Parse problems: " + string.Join("; ", st.Errors));
        return sb.ToString();
    }

    /// <summary>Two saves side by side: counts, stacks, StorageUtil prefixes and co-save blocks that changed (bigger
    /// first) - e.g. a co-save that doubled in two game hours.</summary>
    public static string Compare(SaveHealthReport a, SaveHealthReport b)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Save health: {a.Save} -> {b.Save}").AppendLine();
        sb.AppendLine($"- verdict {a.Verdict} -> {b.Verdict}; file {Kb(a.FileBytes)} -> {Kb(b.FileBytes)}; co-save {(a.CoSaveBytes is { } x ? Kb(x) : "none")} -> {(b.CoSaveBytes is { } y ? Kb(y) : "none")}; " +
                      $"StorageUtil {Kb(a.Storage?.TotalBytes ?? 0)} -> {Kb(b.Storage?.TotalBytes ?? 0)}");
        sb.AppendLine($"- long strings {a.LongStrings.Count} -> {b.LongStrings.Count}, near {a.NearStrings.Count} -> {b.NearStrings.Count}");
        foreach (var k in a.Counts.Keys.Union(b.Counts.Keys))
            if (a.Counts.GetValueOrDefault(k) != b.Counts.GetValueOrDefault(k)) sb.AppendLine($"- {k} {a.Counts.GetValueOrDefault(k)} -> {b.Counts.GetValueOrDefault(k)}");
        void Table(string title, Dictionary<string, long> x, Dictionary<string, long> y, Func<long, string> fmt)
        {
            var rows = x.Keys.Union(y.Keys).Select(k => (k, a: x.GetValueOrDefault(k), b: y.GetValueOrDefault(k))).Where(r => r.a != r.b)
                .OrderByDescending(r => Math.Abs(r.b - r.a)).Take(20).ToList();
            sb.AppendLine().AppendLine($"## {title} ({rows.Count} changed, biggest change first)");
            if (rows.Count == 0) return;
            sb.AppendLine("| name | before | after | change |").AppendLine("|---|---:|---:|---:|");
            foreach (var r in rows) sb.AppendLine($"| {(r.k.Length > 0 ? r.k : "(empty)")} | {fmt(r.a)} | {fmt(r.b)} | {(r.b >= r.a ? "+" : "-")}{fmt(Math.Abs(r.b - r.a))} |");
        }
        Table("StorageUtil key prefixes (bytes)", a.Storage?.Prefixes.ToDictionary(g => g.Name, g => g.Bytes) ?? new(), b.Storage?.Prefixes.ToDictionary(g => g.Name, g => g.Bytes) ?? new(), Kb);
        Table("Co-save blocks (bytes)", a.CoSaveBlocks.GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.Sum(x => x.Count)), b.CoSaveBlocks.GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.Sum(x => x.Count)), Kb);
        Table("Script instances", a.InstancesByScript.ToDictionary(x => x.Name, x => x.Count), b.InstancesByScript.ToDictionary(x => x.Name, x => x.Count), n => n.ToString());
        Table("Active stacks by script", a.ActiveByScript.ToDictionary(x => x.Name, x => x.Count), b.ActiveByScript.ToDictionary(x => x.Name, x => x.Count), n => n.ToString());
        Table("Suspended stacks by script", a.SuspendedByScript.ToDictionary(x => x.Name, x => x.Count), b.SuspendedByScript.ToDictionary(x => x.Name, x => x.Count), n => n.ToString());
        return sb.ToString();
    }
}
