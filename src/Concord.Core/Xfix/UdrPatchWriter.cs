using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>One ref the patch overrides: the record, where its body comes from, the cell / worldspace and children group it
/// goes in, its flags before and after, its position before (z goes to -30000) and the fields left out of the override.</summary>
public sealed record UdrPatchRef(ulong Record, string Sig, string Source, ulong Cell, ulong World, int ChildGroup, uint FlagsFrom,
    uint FlagsTo, float[] Position, List<string> Dropped);

/// <summary>A finding the patch does not write, and why (a deleted navmesh, a generator's output, nothing to restore from...).</summary>
public sealed record UdrPatchSkip(ulong Record, string Sig, string Why);

/// <summary>The UDR override patch before it is written: the refs, the skipped findings, the masters, the parent cells and
/// worldspaces copied, the record + group count of HEDR and the bytes. EslEligible: the patch defines no record of its own
/// (every record is an override), so it may carry the light flag.</summary>
public sealed class UdrPatchPlan
{
    public List<UdrPatchRef> Refs = [];
    public List<UdrPatchSkip> Skipped = [];
    public List<string> Masters = [];
    public List<string> Notes = [];
    public int Cells, Worlds, NavmeshesSkipped, HedrCount;
    public bool Esl, EslEligible = true;
    public byte[] Bytes = [];

    public List<string> Preview(XfixLoadOrder lo, string outPath, bool dryRun)
    {
        var l = new List<string>
        {
            $"UDR override patch: {Refs.Count:N0} deleted ref(s) undeleted, Initially Disabled and sunk to z {UdrCheck.SinkZ:0}" +
            $" ({Cells:N0} parent cell(s), {Worlds:N0} worldspace(s) copied unchanged as overrides)",
        };
        foreach (var r in Refs.Take(50))
            l.Add($"  {r.Sig} {lo.FormKey(r.Record)}: restored from {r.Source}, flags {r.FlagsFrom:X8} -> {r.FlagsTo:X8}, z {r.Position[2]:0.###} -> {UdrCheck.SinkZ:0}" +
                  (r.Dropped.Count > 0 ? $"; left out: {string.Join(", ", r.Dropped)}" : ""));
        if (Refs.Count > 50) l.Add($"  ... {Refs.Count - 50:N0} more (--json lists every one)");
        if (NavmeshesSkipped > 0) l.Add($"  {NavmeshesSkipped:N0} deleted navmesh(es) skipped: never sunk to -30000, they go to Navmesh Doctor");
        foreach (var g in Skipped.Where(s => s.Sig != "NAVM").GroupBy(s => s.Why)) l.Add($"  {g.Count():N0} skipped: {g.Key}");
        l.Add($"  masters the patch needs ({Masters.Count}): {string.Join(", ", Masters)}");
        l.Add($"  records and groups (HEDR): {HedrCount:N0}");
        l.Add($"  ESL flag: {(Esl ? "yes" : "no")} ({(EslEligible ? "eligible: the patch adds no records of its own" : "not eligible")}; --esl sets it)");
        foreach (var n in Notes) l.Add("  note: " + n);
        l.Add(dryRun ? $"  dry run: nothing written; {outPath} would be {Bytes.Length:N0} bytes" : $"  written: {outPath} ({Bytes.Length:N0} bytes)");
        l.Add("  the original plugins are not edited; load the patch after every plugin above");
        return l;
    }

    public JsonObject Json(XfixLoadOrder lo, string outPath, bool dryRun) => new()
    {
        ["out"] = outPath,
        ["dryRun"] = dryRun,
        ["bytes"] = Bytes.Length,
        ["written"] = !dryRun,
        ["refs"] = new JsonArray(Refs.Select(r => (JsonNode)new JsonObject
        {
            ["formId"] = lo.FormKey(r.Record), ["housecarlId"] = lo.HouseCarlId(r.Record), ["sig"] = r.Sig, ["source"] = r.Source,
            ["childGroup"] = r.ChildGroup, ["flagsFrom"] = r.FlagsFrom.ToString("X8"), ["flagsTo"] = r.FlagsTo.ToString("X8"),
            ["positionFrom"] = new JsonArray(r.Position[0], r.Position[1], r.Position[2]),
            ["positionTo"] = new JsonArray(r.Position[0], r.Position[1], UdrCheck.SinkZ),
            ["leftOut"] = new JsonArray(r.Dropped.Select(d => (JsonNode)d).ToArray()),
        }).ToArray()),
        ["skipped"] = new JsonArray(Skipped.Select(s => (JsonNode)new JsonObject
            { ["formId"] = lo.FormKey(s.Record), ["sig"] = s.Sig, ["why"] = s.Why }).ToArray()),
        ["navmeshesSkipped"] = NavmeshesSkipped,
        ["cells"] = Cells,
        ["worldspaces"] = Worlds,
        ["masters"] = new JsonArray(Masters.Select(m => (JsonNode)m).ToArray()),
        ["hedrCount"] = HedrCount,
        ["esl"] = Esl,
        ["eslEligible"] = EslEligible,
        ["originalsEdited"] = false,
        ["notes"] = new JsonArray(Notes.Select(n => (JsonNode)n).ToArray()),
    };
}

/// <summary>Writes xEdit's Undelete and Disable References as a binary override plugin of Concord's own (pure C#, no
/// houseCARL): per planned UDR the record restored from its last version that is not deleted, Deleted cleared, Initially
/// Disabled set, z moved to -30000 (x, y and rotation kept), the base object (NAME) kept. A disabled, sunk ref needs no more
/// than that, so the override carries EDID, NAME, XSCL and DATA and leaves the rest out (Enable Parent, links, scripts:
/// they never run on a disabled ref); the fields left out are listed. The parent cell (and worldspace) are copied unchanged
/// from their winning version, their FormIDs moved onto the patch's master list, so the override changes nothing else.
/// Deleted navmeshes are never written: they go to Navmesh Doctor. The plugin is written only to a new file, never over an
/// input, and verified from disk (UdrPatchVerifier).</summary>
public static class UdrPatchWriter
{
    public const string Author = "Concord";
    public const int MaxMasters = 254;

    private static readonly HashSet<uint> RefSet = UdrCheck.RefSigs.Select(EspRecords.Sig).ToHashSet();
    private static uint S(string s) => EspRecords.Sig(s);

    /// <summary>The ref fields the override keeps; NAME is a FormID.</summary>
    private static readonly HashSet<uint> RefKeep = [S("EDID"), S("NAME"), S("XSCL"), S("DATA")];

    /// <summary>CELL fields that are one FormID or an array of FormIDs (Skyrim SE layout); the rest hold no FormID.</summary>
    internal static readonly HashSet<uint> CellFids = [S("LTMP"), S("XCLR"), S("XLCN"), S("XCWT"), S("XOWN"), S("XILL"), S("XCCM"), S("XCAS"), S("XEZN"), S("XCMO"), S("XCIM")];
    internal static readonly HashSet<uint> CellPlain = [S("EDID"), S("FULL"), S("DATA"), S("XCLC"), S("XCLL"), S("TVDT"), S("MHDT"), S("LNAM"), S("XCLW"), S("XNAM"),
        S("XWCN"), S("XWCS"), S("XWCU"), S("XRNK"), S("XWEM")];
    internal static readonly HashSet<uint> WorldFids = [S("XLCN"), S("WNAM"), S("CNAM"), S("NAM2"), S("NAM3"), S("ZNAM"), S("INAM"), S("LTMP"), S("XEZN")];
    internal static readonly HashSet<uint> WorldPlain = [S("EDID"), S("FULL"), S("PNAM"), S("NAM4"), S("DNAM"), S("MNAM"), S("NAMA"), S("DATA"), S("NAM0"), S("NAM9"),
        S("NNAM"), S("XNAM"), S("TNAM"), S("UNAM"), S("XWEM"), S("ICON"), S("MHDT"), S("MODL"), S("MODT"), S("ONAM"), S("CLSZ")];
    private static readonly uint Full = S("FULL"), Rnam = S("RNAM"), Ofst = S("OFST"), Xclc = S("XCLC"), Data = S("DATA");

    /// <summary>A subrecord to write: its data as read, the plugin it was read from and the offsets of the FormIDs in it.</summary>
    internal sealed record Field(uint Sig, byte[] Data, int Plugin, int[] Fids);

    /// <summary>A record to write; FormVersion / Version2 are the source record's header values (its data is in that layout).</summary>
    internal sealed record Rec(uint Sig, uint Flags, ulong Key, int Plugin, List<Field> Fields, ushort FormVersion = 44, ushort Version2 = 0);

    /// <summary>The refusal in plain words, or null when outPath is a safe new file: .esp / .esl, not an input, not the name
    /// of a plugin in the load order, not an existing file, in an existing folder.</summary>
    public static string? Refusal(string outPath, XfixLoadOrder lo)
    {
        var full = Path.GetFullPath(outPath);
        if (lo.Plugins.Any(p => p.Path.Length > 0 && string.Equals(Path.GetFullPath(p.Path), full, StringComparison.OrdinalIgnoreCase)))
            return $"{outPath} is one of the input plugins: the patch is always a new file, the originals are never edited";
        var ext = Path.GetExtension(outPath).ToLowerInvariant();
        if (ext is not (".esp" or ".esl")) return $"--out must end in .esp or .esl (got '{Path.GetFileName(outPath)}')";
        var name = Path.GetFileName(outPath);
        if (lo.IndexOf(name) >= 0 || lo.Plugins.Any(p => p.MasterNames.Any(m => m.Equals(name, StringComparison.OrdinalIgnoreCase))))
            return $"{name} is the name of a plugin in this load order: pick a new name";
        if (File.Exists(full)) return $"{outPath} already exists: the patch is only written to a new file (pick a new name, or remove the old one yourself)";
        if (Path.GetDirectoryName(full) is { } dir && !Directory.Exists(dir)) return $"no folder {dir}";
        return null;
    }

    /// <summary>Builds the patch for a UDR report: reads every plugin once more for the planned refs' source versions and the
    /// winning versions of their cells and worldspaces, then encodes the plugin.</summary>
    public static UdrPatchPlan Build(XfixLoadOrder lo, UdrReport report, bool esl, Action<string>? say = null)
    {
        var plan = new UdrPatchPlan { Esl = esl };
        foreach (var n in report.DeletedNavmeshes)
        {
            plan.NavmeshesSkipped++;
            plan.Skipped.Add(new UdrPatchSkip(n.Record, "NAVM", "deleted navmesh: flagged for Navmesh Doctor, never sunk to -30000"));
        }
        var wanted = new Dictionary<ulong, (UdrFinding F, int Source)>();
        foreach (var f in report.Udrs)
        {
            if (f.Plan.Count == 0 || f.Source.Length == 0) plan.Skipped.Add(new UdrPatchSkip(f.Record, f.Sig, f.Action));
            else if (f.Cell == XfixLoadOrder.None) plan.Skipped.Add(new UdrPatchSkip(f.Record, f.Sig, "not inside a cell: no place to write the override"));
            else wanted[f.Record] = (f, lo.IndexOf(f.Source));
        }
        var cellKeys = wanted.Values.Select(w => w.F.Cell).ToHashSet();
        var worldKeys = wanted.Values.Where(w => w.F.World != XfixLoadOrder.None).Select(w => w.F.World).ToHashSet();

        say?.Invoke($"reading the source versions of {wanted.Count:N0} refs and their {cellKeys.Count:N0} cells");
        var src = new Dictionary<ulong, (int P, EspRecord R)>();
        var cells = new Dictionary<ulong, (int P, EspRecord R)>();
        var worlds = new Dictionary<ulong, (int P, EspRecord R)>();
        var others = new Dictionary<ulong, string>();
        lo.Walk(s => RefSet.Contains(s) || s == EspRecords.Cell || s == EspRecords.Wrld, (p, r) =>
        {
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            if (XfixCommon.IsPortPatch(lo.Plugins[p].Name))
            {
                if (wanted.ContainsKey(key) && !XfixCommon.IsPatchOf(lo.Plugins[p].Name, UdrCheck.PatchBase)) others[key] = lo.Plugins[p].Name;
                return;
            }
            if (r.Partial && (cells.ContainsKey(key) || worlds.ContainsKey(key))) return;
            if (r.Sig == EspRecords.Cell) { if (cellKeys.Contains(key) && !r.Deleted) cells[key] = (p, r); }
            else if (r.Sig == EspRecords.Wrld) { if (worldKeys.Contains(key) && !r.Deleted) worlds[key] = (p, r); }
            else if (wanted.TryGetValue(key, out var w) && w.Source == p && !r.Deleted) src[key] = (p, r);
        });

        // the refs, cell by cell
        var refsByCell = new Dictionary<ulong, List<(Rec Rec, int Group)>>();
        foreach (var (key, (f, _)) in wanted.OrderBy(w => w.Key))
        {
            if (!src.TryGetValue(key, out var s)) { plan.Skipped.Add(new UdrPatchSkip(key, f.Sig, $"its version in {f.Source} could not be read")); continue; }
            if (others.TryGetValue(key, out var other)) { plan.Skipped.Add(new UdrPatchSkip(key, f.Sig, XfixCommon.TakesBack(other))); continue; }
            if (!cells.ContainsKey(f.Cell)) { plan.Skipped.Add(new UdrPatchSkip(key, f.Sig, "its cell record was not found in the plugins read")); continue; }
            if (f.World != XfixLoadOrder.None && !worlds.ContainsKey(f.World)) { plan.Skipped.Add(new UdrPatchSkip(key, f.Sig, "its worldspace record was not found in the plugins read")); continue; }
            if ((lo.NameLost(cells[f.Cell].P, cells[f.Cell].R, "cell") ??
                 (f.World == XfixLoadOrder.None ? null : lo.NameLost(worlds[f.World].P, worlds[f.World].R, "worldspace"))) is { } lost)
            { plan.Skipped.Add(new UdrPatchSkip(key, f.Sig, lost)); continue; }
            var group = s.R.ChildGroup is 8 or 10 ? s.R.ChildGroup : 9;
            var fields = new List<Field>();
            var dropped = new List<string>();
            float[]? pos = null;
            foreach (var (sig, d) in s.R.Subs())
            {
                if (!RefKeep.Contains(sig)) { var nm = EspRecords.SigName(sig); if (!dropped.Contains(nm)) dropped.Add(nm); continue; }
                var data = d.ToArray();
                if (sig == Data)
                {
                    if (data.Length < 12) continue;
                    pos = [.. Enumerable.Range(0, Math.Min(6, data.Length / 4)).Select(i => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(4 * i)))];
                    BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(8), UdrCheck.SinkZ);
                }
                fields.Add(new Field(sig, data, s.P, sig == S("NAME") && data.Length >= 4 ? [0] : []));
            }
            if (pos == null) { plan.Skipped.Add(new UdrPatchSkip(key, f.Sig, "no position (DATA) to sink")); continue; }
            if (!fields.Any(x => x.Sig == S("NAME"))) { plan.Skipped.Add(new UdrPatchSkip(key, f.Sig, "no base object (NAME)")); continue; }
            var flags = (s.R.Flags & ~(EspRecord.FlagDeleted | EspRecord.FlagCompressed)) | EspRecord.FlagInitiallyDisabled;
            var rec = new Rec(s.R.Sig, flags, key, s.P, fields, s.R.FormVersion, s.R.Version2);
            (refsByCell.TryGetValue(f.Cell, out var lst) ? lst : refsByCell[f.Cell] = []).Add((rec, group));
            plan.Refs.Add(new UdrPatchRef(key, EspRecords.SigName(s.R.Sig), f.Source, f.Cell, f.World, group, s.R.Flags, flags, pos, dropped));
        }

        // the parent cells and worldspaces, copied unchanged
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        var cellRecs = new Dictionary<ulong, (Rec Rec, ulong World, (int X, int Y)? Grid)>();
        foreach (var ck in refsByCell.Keys)
        {
            var (p, r) = cells[ck];
            var world = plan.Refs.First(x => x.Cell == ck).World;
            cellRecs[ck] = (Copy(lo, plan.Notes, p, r, ck, CellFids, CellPlain, unknown, "cell"), world, world == XfixLoadOrder.None ? null : GridOf(r));
        }
        var worldRecs = cellRecs.Values.Select(c => c.World).Where(w => w != XfixLoadOrder.None).Distinct()
            .ToDictionary(w => w, w => Copy(lo, plan.Notes, worlds[w].P, worlds[w].R, w, WorldFids, WorldPlain, unknown, "worldspace"));
        if (unknown.Count > 0) plan.Notes.Add($"copied as they are (layout not known to hold no FormID): {string.Join(", ", unknown)}");
        plan.Cells = cellRecs.Count;
        plan.Worlds = worldRecs.Count;

        // masters: every plugin a written FormID names, in load order
        var used = new SortedSet<int>();
        var unresolved = 0;
        void Use(ulong k) => used.Add(XfixLoadOrder.PluginOf(k));
        var all = refsByCell.Values.SelectMany(x => x.Select(y => y.Rec)).Concat(cellRecs.Values.Select(c => c.Rec)).Concat(worldRecs.Values).ToList();
        foreach (var rec in all)
        {
            Use(rec.Key);
            foreach (var fl in rec.Fields)
                foreach (var off in fl.Fids)
                {
                    var raw = BinaryPrimitives.ReadUInt32LittleEndian(fl.Data.AsSpan(off));
                    if (raw == 0) continue;
                    var k = lo.Resolve(fl.Plugin, raw);
                    if (k == XfixLoadOrder.None) unresolved++; else Use(k);
                }
        }
        if (unresolved > 0) plan.Notes.Add($"{unresolved:N0} FormID(s) point into a plugin that is not loaded: written as 0 (none)");
        plan.Masters = used.Select(i => lo.Plugins[i].Name).ToList();
        if (plan.Masters.Count > MaxMasters)
        {
            plan.Notes.Add($"the patch would need {plan.Masters.Count} masters (at most {MaxMasters}): nothing can be written");
            return plan;
        }
        if (plan.Refs.Count == 0) return plan;
        var slot = used.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => (uint)x.i);
        uint Raw(ulong k) => slot[XfixLoadOrder.PluginOf(k)] << 24 | XfixLoadOrder.ObjectOf(k);

        // encode
        var count = 0;
        byte[] Record(Rec rec)
        {
            count++;
            using var body = new MemoryStream();
            foreach (var fl in rec.Fields)
            {
                var d = (byte[])fl.Data.Clone();
                foreach (var off in fl.Fids)
                {
                    var raw = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(off));
                    var k = raw == 0 ? XfixLoadOrder.None : lo.Resolve(fl.Plugin, raw);
                    BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(off), k == XfixLoadOrder.None ? 0 : Raw(k));
                }
                WriteSub(body, fl.Sig, d);
            }
            return RecordBytes(rec.Sig, rec.Flags, Raw(rec.Key), body.ToArray(), rec.FormVersion, rec.Version2);
        }
        byte[] Group(uint label, int type, IEnumerable<byte[]> content)
        {
            count++;
            return GroupBytes(label, type, content.SelectMany(c => c).ToArray());
        }
        IEnumerable<byte[]> CellWithChildren(ulong ck)
        {
            var raw = Raw(ck);
            yield return Record(cellRecs[ck].Rec);
            var byGroup = refsByCell[ck].GroupBy(x => x.Group).OrderBy(g => g.Key)
                .Select(g => Group(raw, g.Key, g.OrderBy(x => x.Rec.Key).Select(x => Record(x.Rec)))).ToList();
            yield return Group(raw, 6, byGroup);
        }

        var tops = new List<byte[]>();
        var interiors = cellRecs.Where(c => c.Value.World == XfixLoadOrder.None).Select(c => c.Key).ToList();
        if (interiors.Count > 0)
        {
            var blocks = interiors.GroupBy(k => (int)(XfixLoadOrder.ObjectOf(k) % 10)).OrderBy(g => g.Key).Select(b =>
                Group((uint)b.Key, 2, b.GroupBy(k => (int)(XfixLoadOrder.ObjectOf(k) / 10 % 10)).OrderBy(g => g.Key).Select(sb =>
                    Group((uint)sb.Key, 3, sb.OrderBy(k => k).SelectMany(k => CellWithChildren(k).ToList()))).ToList())).ToList();
            tops.Add(Group(EspRecords.Cell, 0, blocks));
        }
        if (worldRecs.Count > 0)
        {
            var content = new List<byte[]>();
            foreach (var wk in worldRecs.Keys.OrderBy(k => k))
            {
                content.Add(Record(worldRecs[wk]));
                var mine = cellRecs.Where(c => c.Value.World == wk).ToList();
                var children = mine.Where(c => c.Value.Grid == null).OrderBy(c => c.Key).SelectMany(c => CellWithChildren(c.Key).ToList()).ToList();
                foreach (var b in mine.Where(c => c.Value.Grid != null).GroupBy(c => (c.Value.Grid!.Value.X >> 5, c.Value.Grid!.Value.Y >> 5)).OrderBy(g => g.Key))
                    children.Add(Group(GridLabel(b.Key.Item1, b.Key.Item2), 4, b.GroupBy(c => (c.Value.Grid!.Value.X >> 3, c.Value.Grid!.Value.Y >> 3)).OrderBy(g => g.Key)
                        .Select(sb => Group(GridLabel(sb.Key.Item1, sb.Key.Item2), 5, sb.OrderBy(c => c.Key).SelectMany(c => CellWithChildren(c.Key).ToList()))).ToList()));
                content.Add(Group(Raw(wk), 1, children));
            }
            tops.Add(Group(EspRecords.Wrld, 0, content));
        }
        plan.HedrCount = count;
        using var ms = new MemoryStream();
        ms.Write(Header(plan, count));
        foreach (var t in tops) ms.Write(t);
        plan.Bytes = ms.ToArray();
        return plan;
    }

    /// <summary>An exterior block / sub-block label: grid Y in the low 16 bits, X in the high 16 (the file's order).</summary>
    public static uint GridLabel(int x, int y) => (uint)(ushort)(short)y | (uint)(ushort)(short)x << 16;

    /// <summary>The place of an outside cell in its world; null for the cell of a world's persistent objects, which has a grid
    /// field too (0, 0) but belongs right under the world, not into a block.</summary>
    internal static (int X, int Y)? GridOf(EspRecord cell) => (cell.Flags & EspRecord.FlagPersistent) == 0 && cell.Sub(Xclc) is { Length: >= 8 } g
        ? (BinaryPrimitives.ReadInt32LittleEndian(g.Span), BinaryPrimitives.ReadInt32LittleEndian(g.Span[4..])) : null;

    internal static Rec Copy(XfixLoadOrder lo, List<string> notes, int p, EspRecord r, ulong key, HashSet<uint> fids, HashSet<uint> plain,
        SortedSet<string> unknown, string what)
    {
        var localized = EspHeaderLocalized(lo.Plugins[p].Path);
        var fields = new List<Field>();
        foreach (var (sig, d) in r.Subs())
        {
            var data = d.ToArray();
            if (sig == Ofst) continue;   // file offsets into the source plugin: meaningless in another file
            if (sig == Full && localized)
            {
                // the id only works in its own plugin: the patch gets the text itself
                if (lo.NameText(p, data) is not { } text) notes.Add($"the {what} {lo.FormKey(key)} has no name in this patch: its text is not in {lo.Plugins[p].Name}'s .strings file");
                else if (text.Length > 0) fields.Add(new Field(sig, text, p, []));
                continue;
            }
            int[] offs;
            if (fids.Contains(sig)) offs = [.. Enumerable.Range(0, data.Length / 4).Select(i => 4 * i)];
            else if (sig == Rnam && data.Length >= 8)
            {
                var n = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)), (uint)((data.Length - 8) / 8));
                offs = [.. Enumerable.Range(0, n).Select(i => 8 + 8 * i)];
            }
            else
            {
                offs = [];
                if (!plain.Contains(sig)) unknown.Add($"{EspRecords.SigName(r.Sig)}.{EspRecords.SigName(sig)}");
            }
            fields.Add(new Field(sig, data, p, offs));
        }
        return new Rec(r.Sig, r.Flags & ~(EspRecord.FlagDeleted | EspRecord.FlagCompressed), key, p, fields, r.FormVersion, r.Version2);
    }

    private static readonly Dictionary<string, bool> LocalizedCache = new(StringComparer.OrdinalIgnoreCase);

    internal static bool EspHeaderLocalized(string path)
    {
        lock (LocalizedCache)
        {
            if (LocalizedCache.TryGetValue(path, out var v)) return v;
            try { v = EspHeader.Read(path).Localized; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or EndOfStreamException) { v = false; }
            return LocalizedCache[path] = v;
        }
    }

    private static byte[] Header(UdrPatchPlan plan, int count)
    {
        using var hs = new MemoryStream();
        var hedr = new byte[12];
        BinaryPrimitives.WriteSingleLittleEndian(hedr, 1.71f);
        BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(4), (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(8), 0x800);   // next object id: the patch defines none
        WriteSub(hs, S("HEDR"), hedr);
        WriteSub(hs, S("CNAM"), ZString(Author));
        WriteSub(hs, S("SNAM"), ZString($"Concord UDR override patch: {plan.Refs.Count} deleted reference(s) undeleted, disabled and sunk to z -30000 " +
                                         "(xEdit's Undelete and Disable References). Load it after its masters."));
        foreach (var m in plan.Masters)
        {
            WriteSub(hs, S("MAST"), EspRecords.PluginNameBytes(m));
            WriteSub(hs, S("DATA"), new byte[8]);
        }
        return RecordBytes(EspRecords.Tes4, plan.Esl ? 0x200u : 0u, 0, hs.ToArray());
    }

    internal static byte[] ZString(string s) => [.. Encoding.GetEncoding(1252).GetBytes(s), 0];

    /// <summary>A subrecord; data over 65535 bytes goes behind an XXXX size prefix.</summary>
    internal static void WriteSub(Stream s, uint sig, byte[] data)
    {
        Span<byte> h = stackalloc byte[6];
        if (data.Length > ushort.MaxValue)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(h, EspRecords.Xxxx);
            BinaryPrimitives.WriteUInt16LittleEndian(h[4..], 4);
            s.Write(h);
            Span<byte> n = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(n, (uint)data.Length);
            s.Write(n);
            BinaryPrimitives.WriteUInt32LittleEndian(h, sig);
            BinaryPrimitives.WriteUInt16LittleEndian(h[4..], 0);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(h, sig);
            BinaryPrimitives.WriteUInt16LittleEndian(h[4..], (ushort)data.Length);
        }
        s.Write(h);
        s.Write(data);
    }

    /// <summary>A record: 24-byte header (signature, data size, flags, FormID, version control 0, form version, version 2) +
    /// data. A copied record keeps its source's form version: its data is in that version's layout (the game and Mutagen
    /// read some fields, BOD2 for one, by it); a record of Concord's own (the TES4 header) is 44, Skyrim SE's.</summary>
    internal static byte[] RecordBytes(uint sig, uint flags, uint formId, byte[] data, ushort formVersion = 44, ushort version2 = 0)
    {
        var b = new byte[24 + data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(b, sig);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), formId);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(20), formVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(22), version2);
        data.CopyTo(b, 24);
        return b;
    }

    internal static byte[] GroupBytes(uint label, int type, byte[] content)
    {
        var b = new byte[24 + content.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(b, EspRecords.Grup);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)b.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), label);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), type);
        content.CopyTo(b, 24);
        return b;
    }

    /// <summary>Writes the bytes to a new file only: through a temporary file in the same folder, moved without overwrite.</summary>
    public static void Write(string outPath, byte[] bytes)
    {
        var full = Path.GetFullPath(outPath);
        var tmp = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, full, overwrite: false);
            Util.AtomicFile.WrittenForTest?.Invoke();
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}

/// <summary>The verifier's answer: problems (the patch is not safe to load), warnings and the checks passed.</summary>
public sealed class UdrVerifyResult
{
    public string Path = "";
    public List<string> Problems = [], Warnings = [], Passed = [];
    public List<string> Masters = [];
    public bool Esl;
    public uint? HedrCount;
    public int Records, Groups, Refs, Cells, Worlds;
    public bool Ok => Problems.Count == 0;

    public JsonObject Json() => new()
    {
        ["path"] = Path, ["ok"] = Ok, ["esl"] = Esl, ["hedrCount"] = HedrCount, ["records"] = Records, ["groups"] = Groups, ["refs"] = Refs,
        ["cells"] = Cells, ["worldspaces"] = Worlds,
        ["masters"] = new JsonArray(Masters.Select(m => (JsonNode)m).ToArray()),
        ["problems"] = new JsonArray(Problems.Select(m => (JsonNode)m).ToArray()),
        ["warnings"] = new JsonArray(Warnings.Select(m => (JsonNode)m).ToArray()),
        ["passed"] = new JsonArray(Passed.Select(m => (JsonNode)m).ToArray()),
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

/// <summary>Re-reads a UDR override patch and checks it: the TES4 header (HEDR, masters each with DATA, the record count),
/// every group, record and subrecord size byte for byte, the group nesting (a cell's children right after it, labels that
/// match), no record marked Deleted, no navmesh, no record of its own (overrides only, so ESL-safe), and every ref Initially
/// Disabled with its base object and z at -30000.</summary>
public static class UdrPatchVerifier
{
    private static readonly HashSet<uint> RefSet = UdrCheck.RefSigs.Select(EspRecords.Sig).ToHashSet();
    private static readonly uint Hedr = EspRecords.Sig("HEDR"), Mast = EspRecords.Sig("MAST"), Data = EspRecords.Sig("DATA"),
        Name = EspRecords.Sig("NAME"), Navm = EspRecords.Sig("NAVM");

    public static UdrVerifyResult Verify(string path) => Verify(File.ReadAllBytes(path), path);

    public static UdrVerifyResult Verify(byte[] b, string path)
    {
        var r = new UdrVerifyResult { Path = path };
        if (b.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(b) != EspRecords.Tes4) { r.Problems.Add("no TES4 header: not a Skyrim plugin"); return r; }
        var hsize = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4));
        if (24 + (long)hsize > b.Length) { r.Problems.Add($"the TES4 header says {hsize} bytes, only {b.Length - 24} follow"); return r; }
        r.Esl = (BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8)) & 0x200) != 0;
        var hsubs = Subs(b.AsSpan(24, (int)hsize), out var herr);
        if (herr != null) r.Problems.Add("TES4 header framing: " + herr);
        for (var i = 0; i < hsubs.Count; i++)
        {
            var (sig, d) = hsubs[i];
            if (sig == Hedr)
            {
                if (d.Length != 12) r.Problems.Add($"HEDR is {d.Length} bytes, not 12");
                else r.HedrCount = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4));
            }
            else if (sig == Mast)
            {
                r.Masters.Add(EspRecords.PluginName(d));
                if (i + 1 >= hsubs.Count || hsubs[i + 1].Sig != Data || hsubs[i + 1].Data.Length != 8)
                    r.Problems.Add($"master {EspRecords.PluginName(d)} has no 8-byte DATA after it");
            }
        }
        if (r.HedrCount == null) r.Problems.Add("no HEDR in the TES4 header");
        if (r.Masters.Count == 0) r.Problems.Add("no masters: an override patch names the plugins it overrides");
        if (r.Masters.Count > UdrPatchWriter.MaxMasters) r.Problems.Add($"{r.Masters.Count} masters: more than {UdrPatchWriter.MaxMasters}");
        var dup = r.Masters.GroupBy(m => m, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dup.Count > 0) r.Problems.Add("a master is named twice: " + string.Join(", ", dup));

        var st = new State();
        var before = r.Problems.Count;
        Walk(b, 24 + (int)hsize, b.Length, null, r, st);
        if (r.Problems.Count == before) r.Passed.Add($"every group, record and subrecord size matches byte for byte ({r.Groups:N0} groups, {r.Records:N0} records)");
        if (r.HedrCount is { } hc)
        {
            if (hc != r.Records + r.Groups) r.Problems.Add($"HEDR counts {hc:N0} records and groups, the file holds {r.Records + r.Groups:N0}");
            else r.Passed.Add($"HEDR record count {hc:N0} matches the file");
        }
        if (st.Deleted == 0) r.Passed.Add("no record is marked Deleted (0x20)");
        if (r.Refs == 0) r.Warnings.Add("no refs in the patch");
        else if (st.RefBad == 0)
            r.Passed.Add($"all {r.Refs:N0} refs are Initially Disabled (0x800) with their base object and z at -30000");
        if (r.Esl) r.Passed.Add("ESL flag set; the patch adds no records of its own");
        return r;
    }

    private static List<(uint Sig, byte[] Data)> Subs(ReadOnlySpan<byte> b, out string? err)
    {
        err = null;
        var l = new List<(uint, byte[])>();
        uint big = 0;
        var i = 0;
        while (i < b.Length)
        {
            if (i + 6 > b.Length) { err = $"{b.Length - i} stray byte(s) at the end"; break; }
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
            int len = BinaryPrimitives.ReadUInt16LittleEndian(b[(i + 4)..]);
            if (sig == EspRecords.Xxxx && len == 4)
            {
                if (i + 10 > b.Length) { err = "XXXX cut off"; break; }
                big = BinaryPrimitives.ReadUInt32LittleEndian(b[(i + 6)..]);
                i += 10;
                continue;
            }
            var size = big != 0 ? (long)big : len;
            big = 0;
            if (i + 6 + size > b.Length) { err = $"{EspRecords.SigName(sig)} says {size} bytes, only {b.Length - i - 6} follow"; break; }
            l.Add((sig, b.Slice(i + 6, (int)size).ToArray()));
            i += 6 + (int)size;
        }
        return l;
    }

    /// <summary>Walks [pos, end): groups nest exactly, records fit; parent is the enclosing group (type, label) and the record
    /// just before a children group is checked against its label.</summary>
    private sealed class State { public int Deleted, RefBad; }

    private static void Walk(byte[] b, int pos, int end, (int Type, uint Label)? parent, UdrVerifyResult r, State st)
    {
        uint? lastCell = null, lastWorld = null;
        while (pos < end)
        {
            if (pos + 24 > end) { r.Problems.Add($"{end - pos} stray byte(s) at offset {pos}"); return; }
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 4));
            if (sig == EspRecords.Grup)
            {
                r.Groups++;
                var label = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
                var type = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(pos + 12));
                if (size < 24 || pos + (long)size > end)
                {
                    r.Problems.Add($"group at offset {pos} (type {type}) says {size} bytes, its parent leaves {end - pos}");
                    return;
                }
                if (parent == null && type != 0) r.Problems.Add($"top-level group at offset {pos} has type {type}, not 0");
                if (type == 6 && lastCell != label) r.Problems.Add($"cell children group {label:X8} at offset {pos} does not follow its CELL record");
                if (type == 1 && lastWorld != label) r.Problems.Add($"world children group {label:X8} at offset {pos} does not follow its WRLD record");
                if (type is 8 or 9 or 10 && (parent is not { Type: 6 } pp || pp.Label != label))
                    r.Problems.Add($"children group type {type} ({label:X8}) at offset {pos} is not inside its cell's children group");
                Walk(b, pos + 24, pos + (int)size, (type, label), r, st);
                pos += (int)size;
                lastCell = null;
                continue;
            }
            if (pos + 24L + size > end)
            {
                r.Problems.Add($"{EspRecords.SigName(sig)} at offset {pos} says {size} bytes, its group leaves {end - pos - 24}");
                return;
            }
            r.Records++;
            var name = EspRecords.SigName(sig);
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
            var fid = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12));
            var raw = b.AsSpan(pos + 24, (int)size);
            if ((fid >> 24) >= r.Masters.Count)
                r.Problems.Add($"{name} {fid:X8} is a record of the patch's own (master index {fid >> 24:X2}, {r.Masters.Count} masters): a UDR patch only overrides");
            if ((flags & EspRecord.FlagDeleted) != 0) { st.Deleted++; r.Problems.Add($"{name} {fid:X8} is still marked Deleted (0x20)"); }
            if (sig == Navm) r.Problems.Add($"NAVM {fid:X8} is in the patch: deleted navmeshes go to Navmesh Doctor, never into the UDR patch");
            var body = EspRecords.Body(raw, (flags & EspRecord.FlagCompressed) != 0);
            if (body == null) { r.Problems.Add($"{name} {fid:X8}: compressed data does not inflate"); pos += 24 + (int)size; continue; }
            var subs = Subs(body, out var err);
            if (err != null) r.Problems.Add($"{name} {fid:X8} subrecord framing: {err}");
            if (sig == EspRecords.Cell) { r.Cells++; lastCell = fid; }
            else lastCell = null;
            if (sig == EspRecords.Wrld) { r.Worlds++; lastWorld = fid; }
            if (RefSet.Contains(sig))
            {
                r.Refs++;
                var bad = r.Problems.Count;
                if (parent is not { Type: 8 or 9 or 10 }) r.Problems.Add($"{name} {fid:X8} is not inside a cell's children group");
                if ((flags & EspRecord.FlagInitiallyDisabled) == 0) r.Problems.Add($"{name} {fid:X8} is not Initially Disabled (0x800)");
                if (!subs.Any(s => s.Sig == Name && s.Data.Length == 4)) r.Problems.Add($"{name} {fid:X8} has no base object (NAME)");
                var data = subs.FirstOrDefault(s => s.Sig == Data).Data;
                if (data is not { Length: >= 12 }) r.Problems.Add($"{name} {fid:X8} has no position (DATA)");
                else if (BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(8)) is var z && z != UdrCheck.SinkZ)
                    r.Problems.Add($"{name} {fid:X8} has z {z} (not -30000)");
                if (r.Problems.Count > bad) st.RefBad++;
            }
            pos += 24 + (int)size;
        }
    }
}
