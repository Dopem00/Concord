using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace Concord.Core.Navmesh.NaviPatch;

/// <summary>The verifier's answer: problems (the patch is not safe to load as it is), warnings, and the checks passed.</summary>
public sealed class NaviVerifyResult
{
    public string Path = "";
    public List<string> Problems = [], Warnings = [], Passed = [];
    public List<string> Masters = [];
    public bool Esl;
    public uint? Nver;
    public int Records, Nvmi, Hubs, Paths;
    public bool Ok => Problems.Count == 0;

    public JsonObject Json() => new()
    {
        ["path"] = Path, ["ok"] = Ok, ["esl"] = Esl, ["nver"] = Nver, ["records"] = Records, ["nvmi"] = Nvmi, ["hubs"] = Hubs, ["paths"] = Paths,
        ["masters"] = new JsonArray(Masters.Select(m => (JsonNode)m!).ToArray()),
        ["problems"] = new JsonArray(Problems.Select(m => (JsonNode)m!).ToArray()),
        ["warnings"] = new JsonArray(Warnings.Select(m => (JsonNode)m!).ToArray()),
        ["passed"] = new JsonArray(Passed.Select(m => (JsonNode)m!).ToArray()),
    };

    public List<string> Lines()
    {
        var l = new List<string> { $"{(Ok ? "verified" : "NOT verified")}: {Path}" };
        l.AddRange(Problems.Select(p => "  problem: " + p));
        l.AddRange(Warnings.Select(w => "  warning: " + w));
        l.AddRange(Passed.Select(p => "  ok: " + p));
        return l;
    }
}

/// <summary>Re-reads a NAVI patch from disk and checks it: TES4 header and record count, group and record sizes, the
/// subrecord framing byte for byte, NVER, every NVMI and the NVPP readable and re-encoding to the same bytes, no duplicate
/// NVMI, no FormID that points nowhere; with the input plugins, no reference to a gone navmesh and every winning navmesh
/// accounted for.</summary>
public static class NaviVerifier
{
    public static NaviVerifyResult Verify(string path, IEnumerable<NaviPlugin>? inputs = null) =>
        Verify(File.ReadAllBytes(path), System.IO.Path.GetFileName(path), inputs, path);

    public static NaviVerifyResult Verify(byte[] b, string name, IEnumerable<NaviPlugin>? inputs = null, string? path = null)
    {
        var r = new NaviVerifyResult { Path = path ?? name };
        if (b.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(b) != NaviSig.Tes4) { r.Problems.Add("no TES4 header: not a Skyrim plugin"); return r; }
        var hsize = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4));
        if (24 + (long)hsize > b.Length) { r.Problems.Add($"the TES4 header says {hsize} bytes, only {b.Length - 24} follow"); return r; }
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8));
        r.Esl = (flags & NaviSig.FLight) != 0;
        var hsubs = NaviFraming.Read(b.AsSpan(24, (int)hsize), out var herr);
        if (herr != null) r.Problems.Add("TES4 header framing: " + herr);
        uint? hedrCount = null;
        for (var i = 0; i < hsubs.Count; i++)
        {
            var s = hsubs[i];
            if (s.Sig == NaviSig.Hedr)
            {
                if (s.Data.Length != 12) r.Problems.Add($"HEDR is {s.Data.Length} bytes, not 12");
                else hedrCount = BinaryPrimitives.ReadUInt32LittleEndian(s.Data.AsSpan(4));
            }
            else if (s.Sig == NaviSig.Mast)
            {
                r.Masters.Add(Formats.EspRecords.PluginName(s.Data));
                if (i + 1 >= hsubs.Count || hsubs[i + 1].Sig != NaviSig.Data || hsubs[i + 1].Data.Length != 8)
                    r.Problems.Add($"master {r.Masters[^1]} has no 8-byte DATA after it");
            }
        }
        if (hedrCount == null) r.Problems.Add("the TES4 header has no HEDR");
        if (r.Masters.Count == 0) r.Problems.Add("the patch names no masters, so the NAVI record it overrides has no plugin");

        // groups and records: every size exact
        var navi = new List<(int Pos, uint Size, uint Flags, uint Fid)>();
        var counted = 0;
        var pos = 24 + (int)hsize;
        var framingOk = herr == null;
        void Walk(int p, int end, int depth)
        {
            while (p < end)
            {
                if (p + 24 > end) { r.Problems.Add($"{end - p} stray byte(s) at offset {p}"); framingOk = false; return; }
                var sig = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p));
                var size = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p + 4));
                counted++;
                if (sig == NaviSig.Grup)
                {
                    if (size < 24 || p + (long)size > end) { r.Problems.Add($"GRUP at offset {p} says {size} bytes, past {(depth == 0 ? "the end of the file" : "its parent group")}"); framingOk = false; return; }
                    var label = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p + 8));
                    if (depth == 0 && label != NaviSig.Navi) r.Warnings.Add($"a top-level group {NaviSig.Name(label)}: a NAVI patch holds only GRUP NAVI");
                    Walk(p + 24, p + (int)size, depth + 1);
                    p += (int)size;
                    continue;
                }
                if (depth == 0) { r.Problems.Add($"{NaviSig.Name(sig)} at offset {p} outside any group"); framingOk = false; return; }
                if (p + 24 + (long)size > end) { r.Problems.Add($"{NaviSig.Name(sig)} at offset {p} says {size} bytes, past its group"); framingOk = false; return; }
                if (sig == NaviSig.Navi)
                    navi.Add((p, size, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p + 8)), BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p + 12))));
                else r.Warnings.Add($"a {NaviSig.Name(sig)} record: a NAVI patch holds only the NAVI record");
                p += 24 + (int)size;
            }
        }
        Walk(pos, b.Length, 0);
        r.Records = counted;
        if (hedrCount is { } hc)
        {
            if (hc == counted) r.Passed.Add($"TES4 header: HEDR record count {hc} matches the groups and records in the file");
            else r.Problems.Add($"HEDR says {hc} records, the file holds {counted} groups and records");
        }
        if (framingOk) r.Passed.Add("every group and record size ends exactly where the next begins");
        if (navi.Count != 1) { r.Problems.Add(navi.Count == 0 ? "no NAVI record" : $"{navi.Count} NAVI records (one expected)"); if (navi.Count == 0) return r; }

        var (np, nsize, nflags, nfid) = navi[0];
        var own = (uint)r.Masters.Count;
        if (nfid >> 24 >= own) r.Problems.Add($"the NAVI record's FormID {nfid:X8} points into the patch itself (no master owns it)");
        else if ((nfid & 0xFFFFFF) != NaviSig.NaviObjectId || !r.Masters[(int)(nfid >> 24)].Equals("Skyrim.esm", StringComparison.OrdinalIgnoreCase))
            r.Warnings.Add($"the NAVI record is {nfid & 0xFFFFFF:X6}:{r.Masters[(int)(nfid >> 24)]}, not Skyrim.esm's 012FB4");
        byte[] body;
        try { body = NaviFraming.Body(b.AsSpan(np + 24, (int)nsize), nflags); }
        catch (Exception e) when (e is InvalidDataException or IOException) { r.Problems.Add("the NAVI record cannot be inflated: " + e.Message); return r; }
        var subs = NaviFraming.Read(body, out var nerr);
        if (nerr != null) r.Problems.Add("NAVI subrecord framing: " + nerr);
        else if (NaviFraming.Encode(subs).AsSpan().SequenceEqual(body)) r.Passed.Add($"NAVI subrecord framing byte-exact ({subs.Count} fields, {body.Length:N0} bytes)");
        else r.Problems.Add("the NAVI fields do not re-encode to the same bytes (a size field is off)");

        var nvers = subs.Where(s => s.Sig == NaviSig.Nver).ToList();
        if (nvers.Count != 1 || nvers[0].Data.Length != 4) r.Problems.Add($"NVER: {nvers.Count} field(s){(nvers.Count == 1 ? $" of {nvers[0].Data.Length} bytes" : "")}, one of 4 bytes expected");
        else
        {
            r.Nver = BinaryPrimitives.ReadUInt32LittleEndian(nvers[0].Data);
            if (r.Nver == NaviSig.NverSse) r.Passed.Add($"NVER {r.Nver}");
            else r.Problems.Add($"NVER {r.Nver}, Skyrim SE / AE uses {NaviSig.NverSse}");
        }

        // FormIDs: no reference into the patch itself (it defines no records); with inputs, none to a gone navmesh
        var res = new NaviResolver(r.Masters, name);
        NaviAnalysis? a = null;
        if (inputs != null)
        {
            var list = inputs.Where(p => !p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            a = NaviAnalysis.Run(list);
            foreach (var m in r.Masters.Where(m => !a.Order.Contains(m, StringComparer.OrdinalIgnoreCase)))
                r.Warnings.Add($"master {m} is not among the plugins read or their masters");
        }
        var dangling = new List<string>();
        void Ref(uint fid, string where, bool navmesh, bool zeroOk = false)
        {
            if (fid == 0) { if (!zeroOk) dangling.Add($"{where}: a NULL FormID"); return; }
            if (fid >> 24 >= own) { dangling.Add($"{where}: {fid:X8} points into the patch, which defines no records"); return; }
            if (navmesh && a != null && a.State(res.Key(fid)) is var st && NaviAnalysis.Dead(st))
                dangling.Add($"{where}: navmesh {a.K(res.Key(fid))} is {(st == NavState.Deleted ? "deleted" : "missing")}");
        }

        var seenNav = new Dictionary<uint, int>();
        var indoors = 0;
        var nvmiOk = true;
        foreach (var s in subs.Where(s => s.Sig == NaviSig.Nvmi))
        {
            r.Nvmi++;
            NvmiEntry e;
            try { e = NvmiEntry.Parse(s.Data); }
            catch (Exception ex) when (ex is InvalidDataException or OverflowException) { r.Problems.Add($"NVMI #{r.Nvmi} cannot be read: {ex.Message}"); nvmiOk = false; continue; }
            if (!e.Encode().AsSpan().SequenceEqual(s.Data)) { r.Problems.Add($"NVMI #{r.Nvmi} does not re-encode to the same bytes"); nvmiOk = false; }
            seenNav[e.Nav] = seenNav.GetValueOrDefault(e.Nav) + 1;
            var w = $"NVMI {e.Nav:X8}";
            Ref(e.Nav, w, true);
            if (e.World == 0 && a != null && a.NavmWin.TryGetValue(res.Key(e.Nav), out var floor) && floor.M.Head is { World: not 0 }) indoors++;
            foreach (var m in e.Merged) Ref(m, w + " merged-to", true);
            foreach (var p in e.Preferred) Ref(p, w + " preferred-merges", true);
            foreach (var (_, d) in e.Doors) Ref(d, w + " door", false, true);
            Ref(e.World, w + " worldspace", false, true);
            if (!e.Exterior) Ref(e.ParentCell, w + " cell", false);
        }
        if (nvmiOk && r.Nvmi > 0) r.Passed.Add($"{r.Nvmi} NVMI entries read and re-encode byte for byte");
        if (indoors > 0)
            r.Problems.Add($"{indoors} outdoor navmesh(es) are listed in the wrong cell. Concord before 0.2.4 did that with some navmeshes outdoors: write this patch again");
        if (a == null && r.Nvmi > 0)
            r.Warnings.Add("not checked: outdoor navmeshes listed in the wrong cell. Name the plugins this patch was made from with --plugins (whole paths) to check that too");
        var dups = seenNav.Where(kv => kv.Value > 1).ToList();
        if (dups.Count > 0) r.Problems.Add($"{dups.Count} navmesh(es) with more than one NVMI entry: {string.Join(", ", dups.Take(5).Select(d => $"{d.Key:X8} x{d.Value}"))}");
        else r.Passed.Add("no duplicate NVMI entries");

        var nvpps = subs.Where(s => s.Sig == NaviSig.Nvpp).ToList();
        if (nvpps.Count > 1) r.Problems.Add($"{nvpps.Count} NVPP fields (one expected)");
        if (nvpps.Count >= 1)
        {
            try
            {
                var n = NvppData.Parse(nvpps[0].Data);
                r.Hubs = n.Index.Count;
                r.Paths = n.Paths.Count;
                if (!n.Encode().AsSpan().SequenceEqual(nvpps[0].Data)) r.Problems.Add("NVPP does not re-encode to the same bytes");
                else r.Passed.Add($"NVPP read and re-encodes byte for byte ({n.Index.Count} hubs, {n.Paths.Count} paths)");
                if (n.IsMatrix) r.Passed.Add("NVPP paths are the hubs' n x n matrix, ordinals 0..n-1");
                else r.Warnings.Add($"NVPP has {n.Paths.Count} paths for {n.Index.Count} hubs (n x n expected) or its ordinals are not 0..n-1");
                for (var i = 0; i < n.Paths.Count; i++)
                    foreach (var f in n.Paths[i]) Ref(f, $"NVPP path {i}", true);
                foreach (var (h, o) in n.Index) Ref(h, $"NVPP hub ordinal {o}", true);
            }
            catch (Exception ex) when (ex is InvalidDataException or OverflowException) { r.Problems.Add("NVPP cannot be read: " + ex.Message); }
        }
        foreach (var s in subs.Where(s => s.Sig == NaviSig.Nvsi && s.Data.Length % 4 == 0))
            for (var i = 0; i < s.Data.Length; i += 4) Ref(BinaryPrimitives.ReadUInt32LittleEndian(s.Data.AsSpan(i)), "NVSI", true);

        if (dangling.Count == 0) r.Passed.Add(a != null ? "no dangling reference: every navmesh named is live (or in a plugin not read)" : "no FormID points into the patch itself");
        else
        {
            r.Problems.Add($"{dangling.Count} dangling reference(s)");
            r.Problems.AddRange(dangling.Take(20).Select(d => "  " + d));
        }

        if (a != null)
        {
            var have = seenNav.Keys.Where(f => f != 0 && f >> 24 < own).Select(res.Key).ToHashSet();
            var lost = a.NavmWin.Where(kv => !kv.Value.M.Deleted && !have.Contains(kv.Key)).ToList();
            var hard = lost.Where(kv => kv.Value.M.Head != null).ToList();
            if (hard.Count > 0)
                r.Problems.Add($"{hard.Count} winning navmesh(es) with no NVMI entry in the patch: {string.Join(", ", hard.Take(5).Select(kv => a.K(kv.Key)))}");
            else r.Passed.Add($"every winning navmesh accounted for ({a.NavmWin.Count(kv => !kv.Value.M.Deleted)} live)");
            if (lost.Count > hard.Count)
                r.Warnings.Add($"{lost.Count - hard.Count} winning navmesh(es) unreadable, so not in the patch: {string.Join(", ", lost.Except(hard).Take(5).Select(kv => a.K(kv.Key)))}");
        }
        return r;
    }
}
