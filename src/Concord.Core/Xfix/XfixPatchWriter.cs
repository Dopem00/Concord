using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>One record the patch overrides: the record, its type and Editor ID, the plugin whose winning version was copied,
/// the planned edits in plain words and the subrecords they may change ("(flags)" = the record header flags).</summary>
public sealed record XfixPatchRecord(ulong Record, string Sig, string EditorId, string Source, List<string> Edits, string[] Touched);

/// <summary>A planned record the patch does not write, and why.</summary>
public sealed record XfixPatchSkip(ulong Record, string Sig, string Why);

/// <summary>An xEdit port's override patch before it is written: the records with their edits, the skipped ones, the refs
/// left alone on purpose (Stacked Duplicates: a script, link or quest needs them), the masters, the parent cells and
/// worldspaces copied around placed objects, the record + group count of HEDR and the bytes.</summary>
public sealed class XfixPatchPlan
{
    public string Port = "", Title = "";
    public List<XfixPatchRecord> Records = [];
    public List<XfixPatchSkip> Skipped = [];
    public List<string> Protected = [];
    public List<string> Masters = [];
    public List<string> Notes = [];
    public int PlannedEdits, Cells, Worlds, HedrCount;
    public bool Esl;
    public byte[] Bytes = [];
    public int Edits => Records.Sum(r => r.Edits.Count);

    /// <summary>What the verifier expects to read back: per record key, the normalized record (fields with FormIDs as load
    /// order keys), the plugin it was copied from, the subrecords the plan may change and the header flag bits it may change.</summary>
    internal readonly Dictionary<ulong, XfixPatchWriter.Expect> Expected = [];

    public const string ProtectedPrefix = "protected: a script, link or quest needs it";

    public List<string> Preview(XfixLoadOrder lo, string outPath, bool dryRun)
    {
        var l = new List<string>
        {
            $"{Title}: {Edits:N0} edit(s) on {Records.Count:N0} record(s), of {PlannedEdits:N0} planned" +
            (Cells + Worlds > 0 ? $" ({Cells:N0} parent cell(s), {Worlds:N0} worldspace(s) copied unchanged as overrides)" : ""),
        };
        foreach (var r in Records.Take(50))
            l.Add($"  {r.Sig} {lo.FormKey(r.Record)}{(r.EditorId.Length > 0 ? " " + r.EditorId : "")} (from {r.Source}): {string.Join("; ", r.Edits)}");
        if (Records.Count > 50) l.Add($"  ... {Records.Count - 50:N0} more (--json lists every one)");
        var guarded = Skipped.Where(s => s.Why.StartsWith(ProtectedPrefix, StringComparison.Ordinal)).ToList();
        if (Protected.Count + guarded.Count > 0)
        {
            l.Add($"  {Protected.Count + guarded.Count:N0} ref(s) never disabled because a script, link or quest needs them:");
            foreach (var p in Protected.Take(50)) l.Add("    " + p);
            foreach (var g in guarded.Take(Math.Max(0, 50 - Protected.Count))) l.Add($"    {g.Sig} {lo.FormKey(g.Record)}: {g.Why}");
            if (Protected.Count + guarded.Count > 50) l.Add($"    ... {Protected.Count + guarded.Count - 50:N0} more (--json lists every one)");
        }
        foreach (var g in Skipped.Where(s => !s.Why.StartsWith(ProtectedPrefix, StringComparison.Ordinal)).GroupBy(s => s.Why))
            l.Add($"  {g.Count():N0} skipped: {g.Key}" + (g.Count() <= 3 ? $" ({string.Join(", ", g.Select(s => $"{s.Sig} {lo.FormKey(s.Record)}"))})" : ""));
        l.Add($"  masters the patch needs ({Masters.Count}): {string.Join(", ", Masters)}");
        l.Add($"  records and groups (HEDR): {HedrCount:N0}");
        l.Add($"  ESL flag: {(Esl ? "yes" : "no")} (eligible: the patch adds no records of its own; --esl sets it)");
        foreach (var n in Notes) l.Add("  note: " + n);
        if (Bytes.Length == 0) l.Add($"  nothing to write: {outPath} was not made");
        else l.Add(dryRun ? $"  dry run: nothing written; {outPath} would be {Bytes.Length:N0} bytes" : $"  written: {outPath} ({Bytes.Length:N0} bytes)");
        l.Add("  the original plugins are not edited; the patch is a new file: load it after every plugin above, untick it to undo");
        return l;
    }

    public JsonObject Json(XfixLoadOrder lo, string outPath, bool dryRun) => new()
    {
        ["port"] = Port,
        ["out"] = outPath,
        ["dryRun"] = dryRun,
        ["bytes"] = Bytes.Length,
        ["written"] = !dryRun && Bytes.Length > 0,
        ["plannedEdits"] = PlannedEdits,
        ["edits"] = Edits,
        ["records"] = new JsonArray(Records.Select(r => (JsonNode)new JsonObject
        {
            ["formId"] = lo.FormKey(r.Record), ["housecarlId"] = lo.HouseCarlId(r.Record), ["sig"] = r.Sig, ["editorId"] = r.EditorId,
            ["source"] = r.Source, ["edits"] = new JsonArray(r.Edits.Select(e => (JsonNode)e).ToArray()),
        }).ToArray()),
        ["skipped"] = new JsonArray(Skipped.Select(s => (JsonNode)new JsonObject { ["formId"] = lo.FormKey(s.Record), ["sig"] = s.Sig, ["why"] = s.Why }).ToArray()),
        ["protected"] = new JsonArray(Protected.Select(p => (JsonNode)p).ToArray()),
        ["cells"] = Cells,
        ["worldspaces"] = Worlds,
        ["masters"] = new JsonArray(Masters.Select(m => (JsonNode)m).ToArray()),
        ["hedrCount"] = HedrCount,
        ["esl"] = Esl,
        ["eslEligible"] = true,
        ["originalsEdited"] = false,
        ["notes"] = new JsonArray(Notes.Select(n => (JsonNode)n).ToArray()),
    };
}

/// <summary>Writes an xEdit port's planned edits as a binary override plugin of Concord's own (pure C#, no houseCARL):
/// the same edits the port's houseCARL manifest names (its Ops), applied to a full copy of each record's winning version
/// (the last plugin that has it, the port patches left out). Every subrecord is kept; the FormIDs in it are moved onto the
/// patch's master list by XfixFieldLayout, and a record with a subrecord whose layout is not known, a record whose names are
/// string ids of a localized plugin, or an edit that does not fit the record is left out with the reason instead. Placed
/// objects go inside a copy of their parent cell (and worldspace), as the UDR patch does. The plugin is written only to a
/// new file, never over an input (UdrPatchWriter.Refusal / Write), and read back by XfixPatchVerifier.</summary>
public static class XfixPatchWriter
{
    internal sealed record Expect(uint Sig, uint Flags, List<string> Fields, int Source, HashSet<uint> Touched, uint FlagBits);

    internal sealed class Field(uint sig, byte[] data, int[] fids)
    {
        public uint Sig = sig;
        public byte[] Data = data;
        public int[] Fids = fids;
        /// <summary>The records the FormIDs name, in the order of Fids, for a field put together from two plugins (each has
        /// its own master numbers). Null: read them from Data with the record's plugin.</summary>
        public ulong[]? Keys;

        public ulong KeyAt(XfixLoadOrder lo, int plugin, int i) => Keys != null ? Keys[i]
            : lo.Resolve(plugin, BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(Fids[i])));
    }

    internal sealed class Rec
    {
        public uint Sig, Flags;
        public ushort FormVersion = 44, Version2;
        public ulong Key;
        public int Plugin;
        public List<Field> Fields = [];
        public HashSet<uint> Touched = [];
        public uint FlagBits;
    }

    /// <summary>A record ready to be placed: for a placed object its cell, worldspace (None for an interior) and group.</summary>
    internal sealed record Draft(Rec Rec, ulong Cell, ulong World, int Group, string Edid, List<string> Edits);

    private sealed record Op(string Path, string Kind, string Key, string Value);

    private static uint S(string s) => EspRecords.Sig(s);

    private static readonly uint Kwda = S("KWDA"), Ksiz = S("KSIZ"), Cnto = S("CNTO"), Coct = S("COCT"), Coed = S("COED"), Inam = S("INAM"),
        Lvlo = S("LVLO"), Llct = S("LLCT"), Data = S("DATA"), Dnam = S("DNAM"), Edid = S("EDID"), Full = S("FULL"), Ofst = S("OFST"),
        Npc = S("NPC_"), Otft = S("OTFT"), Weap = S("WEAP"), Armo = S("ARMO"), Vmad = S("VMAD"), Xmrk = S("XMRK"),
        Xtel = S("XTEL"), Xlkr = S("XLKR"), Xlrt = S("XLRT"), Xapd = S("XAPD"), Xndp = S("XNDP"), Xesp = S("XESP");

    internal const uint FlagsToken = 0xFFFFFFFF;

    private static readonly HashSet<uint> RefSet = XfixFieldLayout.RefSigs.Select(EspRecords.Sig).ToHashSet();

    /// <summary>The order Skyrim SE keeps its top groups in (the ones a port patch can hold).</summary>
    private static readonly string[] TopOrder = ["SCRL", "ARMO", "BOOK", "INGR", "MISC", "APPA", "WEAP", "AMMO", "NPC_", "LVLN", "KEYM", "ALCH",
        "SLGM", "LVLI", "CELL", "WRLD", "OTFT"];

    // ---- the five ports ----

    /// <summary>Stacked Duplicates (P2a): Initially Disabled on an override of each losing copy, never the -30,000 move. A copy a
    /// script, link or quest needs is never written: the port leaves such pairs alone (listed as Protected) and the writer
    /// checks each copy once more (Editor ID, scripts, map marker, teleport, linked refs, location ref type, activate
    /// parents, navmesh door, enable parent).</summary>
    public static XfixPatchPlan Stacked(XfixLoadOrder lo, StackedReport r, bool esl, Action<string>? say = null)
    {
        var plan = Build(lo, StackedDuplicates.Port, StackedDuplicates.PatchBase, "Stacked Duplicates patch (losing copies Initially Disabled, never moved)",
            StackedDuplicates.Ops(lo, r).SelectMany(p => p), esl, say, ProtectedRef);
        plan.Protected = r.Pairs.Where(p => p.Action.StartsWith("left alone: both copies matter", StringComparison.Ordinal) ||
                                            p.Action.StartsWith("left alone: has an enable parent", StringComparison.Ordinal))
            .Select(p => $"{lo.FormKey(p.Copy)} {p.Object} in {p.CellLabel} ({p.CopyWinner}): {p.Action["left alone: ".Length..]}").ToList();
        return plan;
    }

    public static string? ProtectedRef(EspRecord r)
    {
        var why = new List<string>();
        foreach (var (sig, _) in r.Subs())
        {
            var w = sig == Edid ? "has an Editor ID" : sig == Vmad ? "has scripts" : sig == Xmrk ? "is a map marker" : sig == Xtel ? "is a door teleport"
                : sig == Xlkr ? "has linked refs" : sig == Xlrt ? "has a location ref type" : sig == Xapd ? "has activate parents"
                : sig == Xndp ? "has a navmesh door link" : sig == Xesp ? "has an enable parent" : null;
            if (w != null && !why.Contains(w)) why.Add(w);
        }
        return why.Count == 0 ? null : $"{XfixPatchPlan.ProtectedPrefix} ({string.Join(", ", why)}): never disabled";
    }

    /// <summary>Clean Invalid Keywords (P2b): the blank and broken keyword entries removed (KWDA, KSIZ).</summary>
    public static XfixPatchPlan Keywords(XfixLoadOrder lo, KeywordReport r, bool esl, Action<string>? say = null) =>
        Build(lo, InvalidKeywords.Port, InvalidKeywords.PatchBase, "Clean Invalid Keywords patch (blank and broken keyword entries removed)",
            InvalidKeywords.Ops(lo, r).SelectMany(p => p), esl, say);

    /// <summary>NPC Gear Duplicates (P3): duplicate and same-slot entries removed, worn counts to 1, ammo stacks capped.</summary>
    public static XfixPatchPlan Gear(XfixLoadOrder lo, GearReport r, bool esl, Action<string>? say = null) =>
        Build(lo, NpcGearDuplicates.Port, NpcGearDuplicates.PatchBase, "NPC Gear Duplicates patch (duplicate gear removed, counts fixed)",
            NpcGearDuplicates.Ops(lo, r).SelectMany(p => p), esl, say);

    /// <summary>Z-Range (P6): each ref below -30,000 moved to z -30,000, x and y kept.</summary>
    public static XfixPatchPlan ZRangeRefs(XfixLoadOrder lo, ZReport r, bool esl, Action<string>? say = null)
    {
        var xy = ZRange.Positions(lo, r);
        return Build(lo, ZRange.Port, ZRange.PatchBase, "Z-Range patch (refs below the band moved to z -30000)",
            ZRange.Ops(lo, r, k => xy.TryGetValue(k, out var v) ? v : null).SelectMany(p => p), esl, say);
    }

    /// <summary>Relevel Gear (P5, opt-in only: the caller refuses without --opt-in-relevel): the new list levels and the item
    /// stats. A run that halted on unknown materials has no plan to write.</summary>
    public static XfixPatchPlan Relevel(XfixLoadOrder lo, RelevelModel m, RelevelResult r, bool esl, Action<string>? say = null)
    {
        if (r.Halted)
            return new XfixPatchPlan { Port = RelevelGear.Port, Title = "Relevel Gear patch (opt-in)", Esl = esl,
                Notes = { "the run stopped on materials that need classifying: nothing is planned, so nothing can be written" } };
        var plan = Build(lo, RelevelGear.Port, RelevelGear.PatchBase, "Relevel Gear patch (opt-in: leveled list levels and item stats)",
            RelevelGear.Ops(m, r).SelectMany(p => p), esl, say);
        if (r.NeedsSort.Count > 0) plan.Notes.Add($"{r.NeedsSort.Count:N0} list(s) carry entry extra data: their levels are set in place, sort them by level by hand");
        return plan;
    }

    // ---- the writer ----

    /// <summary>Builds the patch from a port's houseCARL edits (formid "XXXXXX:Plugin.esp", field_path, op, key / value), in
    /// the order given. guard: a reason to leave a target out, asked of its winning version.</summary>
    public static XfixPatchPlan Build(XfixLoadOrder lo, string port, string patchBase, string title, IEnumerable<JsonObject> ops, bool esl, Action<string>? say = null,
        Func<EspRecord, string?>? guard = null)
    {
        var plan = new XfixPatchPlan { Port = port, Title = title, Esl = esl };
        var byKey = new Dictionary<ulong, List<Op>>();
        var order = new List<ulong>();
        foreach (var o in ops)
        {
            plan.PlannedEdits++;
            var id = o["formid"]?.ToString() ?? "";
            var key = ParseId(lo, id);
            if (key == XfixLoadOrder.None) { plan.Notes.Add($"edit on {id}: its plugin is not in the load order, left out"); continue; }
            if (!byKey.TryGetValue(key, out var l)) { byKey[key] = l = []; order.Add(key); }
            l.Add(new Op(o["field_path"]?.ToString() ?? "", o["op"]?.ToString() ?? "", o["key"]?.ToString() ?? "", o["value"]?.ToString() ?? ""));
        }
        if (order.Count == 0) return plan;

        say?.Invoke($"reading the winning versions of {order.Count:N0} record(s)");
        var want = XfixFieldLayout.Sigs.Select(EspRecords.Sig).ToHashSet();
        var winners = new Dictionary<ulong, (int P, EspRecord R)>();
        var others = new Dictionary<ulong, string>();
        lo.Walk(want.Contains, (p, r) =>
        {
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None || !byKey.ContainsKey(key)) return;
            if (!XfixCommon.IsPortPatch(lo.Plugins[p].Name)) winners[key] = (p, r);
            else if (!XfixCommon.IsPatchOf(lo.Plugins[p].Name, patchBase)) others[key] = lo.Plugins[p].Name;
        });

        var recs = new List<Draft>();
        foreach (var key in order)
        {
            var sig0 = "?";
            if (!winners.TryGetValue(key, out var w)) { plan.Skipped.Add(new XfixPatchSkip(key, sig0, "no version of it was found in the plugins read")); continue; }
            var (p, r) = w;
            var sig = r.Signature;
            var src = lo.Plugins[p].Name;
            if (others.TryGetValue(key, out var other)) { plan.Skipped.Add(new XfixPatchSkip(key, sig, XfixCommon.TakesBack(other))); continue; }
            if (r.Deleted) { plan.Skipped.Add(new XfixPatchSkip(key, sig, $"its winning version ({src}) is deleted")); continue; }
            if (XfixCommon.IsGenerated(src)) { plan.Skipped.Add(new XfixPatchSkip(key, sig, $"{src} is a generator's output (rerun the generator)")); continue; }
            if (guard?.Invoke(r) is { } g) { plan.Skipped.Add(new XfixPatchSkip(key, sig, g)); continue; }
            var rec = new Rec { Sig = r.Sig, Flags = r.Flags & ~(EspRecord.FlagCompressed | EspRecord.FlagDeleted), Key = key, Plugin = p, FormVersion = r.FormVersion, Version2 = r.Version2 };
            string? why = null;
            var localized = UdrPatchWriter.EspHeaderLocalized(lo.Plugins[p].Path);
            foreach (var (s, d) in r.Subs())
            {
                if (XfixFieldLayout.Fids(r.Sig, s, d.Span) is not { } f)
                {
                    why = $"its field {EspRecords.SigName(s)} has a layout Concord does not know (it may hold FormIDs): left for houseCARL --apply";
                    break;
                }
                if (localized && XfixFieldLayout.Lstring(r.Sig, s))
                {
                    why = $"{src} is a localized plugin: its names are string ids that only work there, left for houseCARL --apply";
                    break;
                }
                rec.Fields.Add(new Field(s, d.ToArray(), f));
            }
            var edits = new List<string>();
            if (why == null)
                foreach (var op in byKey[key])
                    if (Apply(lo, rec, op, edits) is { } bad) { why = bad; break; }
            if (why != null) { plan.Skipped.Add(new XfixPatchSkip(key, sig, why)); continue; }
            ulong cell = XfixLoadOrder.None, world = XfixLoadOrder.None;
            var group = 0;
            if (RefSet.Contains(r.Sig))
            {
                cell = r.ParentCell == 0 ? XfixLoadOrder.None : lo.Resolve(p, r.ParentCell);
                world = r.ParentWorld == 0 ? XfixLoadOrder.None : lo.Resolve(p, r.ParentWorld);
                group = r.ChildGroup is 8 or 10 ? r.ChildGroup : 9;
                if (cell == XfixLoadOrder.None) { plan.Skipped.Add(new XfixPatchSkip(key, sig, "not inside a cell: no place to write the override")); continue; }
            }
            recs.Add(new Draft(rec, cell, world, group, r.Text(Edid), edits));
        }
        return Finish(lo, plan, recs, $"concord xfix {port}", say);
    }

    /// <summary>Puts the records into the plugin: parent cells and worldspaces around placed objects, masters, FormIDs, groups,
    /// header. by: the command named in the plugin's description. texts: a localized plugin's text by its number, for the
    /// names of cells and worldspaces (null: from the .strings files). A record whose cell would lose its name is left out. skip: plugins no cell
    /// or worldspace is taken from, a generator's output for example. ports: also from Concord's other patches, for a plugin that
    /// comes after them and must not take back what was chosen there.</summary>
    internal static XfixPatchPlan Finish(XfixLoadOrder lo, XfixPatchPlan plan, List<Draft> recs, string by, Action<string>? say = null,
        Func<int, uint, byte[]?>? texts = null, Func<string, bool>? skip = null, bool ports = false)
    {
        // the parent cells and worldspaces of the refs, copied unchanged from their winning versions
        var cellKeys = recs.Where(x => x.Cell != XfixLoadOrder.None).Select(x => x.Cell).ToHashSet();
        var worldKeys = recs.Where(x => x.World != XfixLoadOrder.None).Select(x => x.World).ToHashSet();
        var cells = new Dictionary<ulong, (int P, EspRecord R)>();
        var worlds = new Dictionary<ulong, (int P, EspRecord R)>();
        if (cellKeys.Count > 0)
        {
            say?.Invoke($"reading the {cellKeys.Count:N0} parent cell(s)");
            lo.Walk(s => s == EspRecords.Cell || s == EspRecords.Wrld, (p, r) =>
            {
                if (!ports && XfixCommon.IsPortPatch(lo.Plugins[p].Name) || skip?.Invoke(lo.Plugins[p].Name) == true) return;
                var key = lo.Resolve(p, r.FormId);
                if (key == XfixLoadOrder.None || r.Deleted || r.Partial && (cells.ContainsKey(key) || worlds.ContainsKey(key))) return;
                if (r.Sig == EspRecords.Cell && cellKeys.Contains(key)) cells[key] = (p, r);
                else if (r.Sig == EspRecords.Wrld && worldKeys.Contains(key)) worlds[key] = (p, r);
            });
        }
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        var cellRecs = new Dictionary<ulong, (Rec Rec, ulong World, (int X, int Y)? Grid)>();
        var worldRecs = new Dictionary<ulong, Rec>();
        var refsByCell = new Dictionary<ulong, List<(Rec Rec, int Group)>>();
        var written = new List<(Rec Rec, string Edid, List<string> Edits)>();
        foreach (var x in recs)
        {
            if (x.Cell != XfixLoadOrder.None)
            {
                if (!cells.TryGetValue(x.Cell, out var c)) { plan.Skipped.Add(new XfixPatchSkip(x.Rec.Key, EspRecords.SigName(x.Rec.Sig), "its cell record was not found in the plugins read")); continue; }
                if (x.World != XfixLoadOrder.None && !worlds.ContainsKey(x.World)) { plan.Skipped.Add(new XfixPatchSkip(x.Rec.Key, EspRecords.SigName(x.Rec.Sig), "its worldspace record was not found in the plugins read")); continue; }
                if ((lo.NameLost(c.P, c.R, "cell", texts) ?? (x.World == XfixLoadOrder.None ? null : lo.NameLost(worlds[x.World].P, worlds[x.World].R, "worldspace", texts))) is { } lost)
                { plan.Skipped.Add(new XfixPatchSkip(x.Rec.Key, EspRecords.SigName(x.Rec.Sig), lost)); continue; }
                if (!cellRecs.ContainsKey(x.Cell))
                    cellRecs[x.Cell] = (Container(lo, plan, c.P, c.R, x.Cell, unknown, texts), x.World, x.World == XfixLoadOrder.None ? null : UdrPatchWriter.GridOf(c.R));
                if (x.World != XfixLoadOrder.None && !worldRecs.ContainsKey(x.World))
                    worldRecs[x.World] = Container(lo, plan, worlds[x.World].P, worlds[x.World].R, x.World, unknown, texts);
                (refsByCell.TryGetValue(x.Cell, out var lst) ? lst : refsByCell[x.Cell] = []).Add((x.Rec, x.Group));
            }
            written.Add((x.Rec, x.Edid, x.Edits));
        }
        if (unknown.Count > 0) plan.Notes.Add($"copied as they are (layout not known to hold no FormID): {string.Join(", ", unknown)}");
        plan.Cells = cellRecs.Count;
        plan.Worlds = worldRecs.Count;

        // masters: every plugin a written FormID names, in load order
        var all = written.Select(x => x.Rec).Concat(cellRecs.Values.Select(c => c.Rec)).Concat(worldRecs.Values).ToList();
        var used = new SortedSet<int>();
        var unresolved = 0;
        foreach (var rec in all)
        {
            used.Add(XfixLoadOrder.PluginOf(rec.Key));
            foreach (var fl in rec.Fields)
                for (var i = 0; i < fl.Fids.Length; i++)
                {
                    if (BinaryPrimitives.ReadUInt32LittleEndian(fl.Data.AsSpan(fl.Fids[i])) == 0) continue;
                    var k = fl.KeyAt(lo, rec.Plugin, i);
                    if (k == XfixLoadOrder.None) unresolved++; else used.Add(XfixLoadOrder.PluginOf(k));
                }
        }
        if (unresolved > 0) plan.Notes.Add($"{unresolved:N0} FormID(s) point into a plugin that is not loaded: written as 0 (none), as the game reads them");
        plan.Masters = used.Select(i => lo.Plugins[i].Name).ToList();
        if (plan.Masters.Count > UdrPatchWriter.MaxMasters)
        {
            plan.Notes.Add($"the patch would need {plan.Masters.Count} masters (at most {UdrPatchWriter.MaxMasters}): nothing can be written; " +
                           "run the port on fewer plugins or use --plan / --apply (houseCARL splits it)");
            return plan;
        }
        if (written.Count == 0) return plan;
        foreach (var (rec, edid, edits) in written)
        {
            var touched = rec.Touched.Where(t => t != FlagsToken).Select(EspRecords.SigName).Order(StringComparer.Ordinal).ToList();
            if (rec.Touched.Contains(FlagsToken)) touched.Add("(flags)");
            plan.Records.Add(new XfixPatchRecord(rec.Key, EspRecords.SigName(rec.Sig), edid, lo.Plugins[rec.Plugin].Name, edits, [.. touched]));
        }
        foreach (var rec in all)
            plan.Expected[rec.Key] = new Expect(rec.Sig, rec.Flags, [.. rec.Fields.Select(f => NormalizeOne(f.Sig, f.Data, f.Fids, (i, _) => f.KeyAt(lo, rec.Plugin, i)))],
                rec.Plugin, rec.Touched, rec.FlagBits);

        var slot = used.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => (uint)x.i);
        uint Raw(ulong k) => slot[XfixLoadOrder.PluginOf(k)] << 24 | XfixLoadOrder.ObjectOf(k);
        var count = 0;
        byte[] Record(Rec rec)
        {
            count++;
            using var body = new MemoryStream();
            foreach (var fl in rec.Fields)
            {
                var d = (byte[])fl.Data.Clone();
                for (var i = 0; i < fl.Fids.Length; i++)
                {
                    var at = d.AsSpan(fl.Fids[i]);
                    var k = BinaryPrimitives.ReadUInt32LittleEndian(at) == 0 ? XfixLoadOrder.None : fl.KeyAt(lo, rec.Plugin, i);
                    BinaryPrimitives.WriteUInt32LittleEndian(at, k == XfixLoadOrder.None ? 0 : Raw(k));
                }
                UdrPatchWriter.WriteSub(body, fl.Sig, d);
            }
            return UdrPatchWriter.RecordBytes(rec.Sig, rec.Flags, Raw(rec.Key), body.ToArray(), rec.FormVersion, rec.Version2);
        }
        byte[] Group(uint label, int type, IEnumerable<byte[]> content)
        {
            count++;
            return UdrPatchWriter.GroupBytes(label, type, content.SelectMany(c => c).ToArray());
        }
        IEnumerable<byte[]> CellWithChildren(ulong ck)
        {
            var raw = Raw(ck);
            yield return Record(cellRecs[ck].Rec);
            var byGroup = refsByCell[ck].GroupBy(x => x.Group).OrderBy(g => g.Key)
                .Select(g => Group(raw, g.Key, g.OrderBy(x => Raw(x.Rec.Key)).Select(x => Record(x.Rec)))).ToList();
            yield return Group(raw, 6, byGroup);
        }

        var tops = new List<byte[]>();
        foreach (var top in TopOrder)
        {
            var ts = S(top);
            if (ts == EspRecords.Cell)
            {
                var interiors = cellRecs.Where(c => c.Value.World == XfixLoadOrder.None).Select(c => c.Key).ToList();
                if (interiors.Count == 0) continue;
                var blocks = interiors.GroupBy(k => (int)(XfixLoadOrder.ObjectOf(k) % 10)).OrderBy(g => g.Key).Select(b =>
                    Group((uint)b.Key, 2, b.GroupBy(k => (int)(XfixLoadOrder.ObjectOf(k) / 10 % 10)).OrderBy(g => g.Key).Select(sb =>
                        Group((uint)sb.Key, 3, sb.OrderBy(Raw).SelectMany(k => CellWithChildren(k).ToList()))).ToList())).ToList();
                tops.Add(Group(EspRecords.Cell, 0, blocks));
            }
            else if (ts == EspRecords.Wrld)
            {
                if (worldRecs.Count == 0) continue;
                var content = new List<byte[]>();
                foreach (var wk in worldRecs.Keys.OrderBy(Raw))
                {
                    content.Add(Record(worldRecs[wk]));
                    var mine = cellRecs.Where(c => c.Value.World == wk).ToList();
                    var children = mine.Where(c => c.Value.Grid == null).OrderBy(c => Raw(c.Key)).SelectMany(c => CellWithChildren(c.Key).ToList()).ToList();
                    foreach (var b in mine.Where(c => c.Value.Grid != null).GroupBy(c => (c.Value.Grid!.Value.X >> 5, c.Value.Grid!.Value.Y >> 5)).OrderBy(g => g.Key))
                        children.Add(Group(UdrPatchWriter.GridLabel(b.Key.Item1, b.Key.Item2), 4, b.GroupBy(c => (c.Value.Grid!.Value.X >> 3, c.Value.Grid!.Value.Y >> 3)).OrderBy(g => g.Key)
                            .Select(sb => Group(UdrPatchWriter.GridLabel(sb.Key.Item1, sb.Key.Item2), 5, sb.OrderBy(c => Raw(c.Key)).SelectMany(c => CellWithChildren(c.Key).ToList()))).ToList()));
                    content.Add(Group(Raw(wk), 1, children));
                }
                tops.Add(Group(EspRecords.Wrld, 0, content));
            }
            else
            {
                var mine = written.Where(x => x.Rec.Sig == ts && !RefSet.Contains(x.Rec.Sig)).Select(x => x.Rec).OrderBy(x => Raw(x.Key)).ToList();
                if (mine.Count > 0) tops.Add(Group(ts, 0, mine.Select(Record).ToList()));
            }
        }
        plan.HedrCount = count;
        using var ms = new MemoryStream();
        using (var hs = new MemoryStream())
        {
            var hedr = new byte[12];
            BinaryPrimitives.WriteSingleLittleEndian(hedr, 1.71f);
            BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(4), (uint)count);
            BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(8), 0x800);   // next object id: the patch defines none
            UdrPatchWriter.WriteSub(hs, S("HEDR"), hedr);
            UdrPatchWriter.WriteSub(hs, S("CNAM"), UdrPatchWriter.ZString(UdrPatchWriter.Author));
            UdrPatchWriter.WriteSub(hs, S("SNAM"), UdrPatchWriter.ZString($"Concord {plan.Title}: {plan.Edits} edit(s) on {plan.Records.Count} record(s) " +
                                                                          $"({by}). Load it after its masters."));
            foreach (var m in plan.Masters)
            {
                UdrPatchWriter.WriteSub(hs, S("MAST"), EspRecords.PluginNameBytes(m));
                UdrPatchWriter.WriteSub(hs, S("DATA"), new byte[8]);
            }
            ms.Write(UdrPatchWriter.RecordBytes(EspRecords.Tes4, plan.Esl ? 0x200u : 0u, 0, hs.ToArray()));
        }
        foreach (var t in tops) ms.Write(t);
        plan.Bytes = ms.ToArray();
        return plan;
    }

    private static ulong ParseId(XfixLoadOrder lo, string id)
    {
        var c = id.IndexOf(':');
        if (c <= 0) return XfixLoadOrder.None;
        var p = lo.IndexOf(id[(c + 1)..]);
        if (p < 0 || !uint.TryParse(id[..c], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var obj)) return XfixLoadOrder.None;
        return XfixLoadOrder.Key(p, obj);
    }

    private static Rec Container(XfixLoadOrder lo, XfixPatchPlan plan, int p, EspRecord r, ulong key, SortedSet<string> unknown,
        Func<int, uint, byte[]?>? texts)
    {
        var localized = UdrPatchWriter.EspHeaderLocalized(lo.Plugins[p].Path);
        var rec = new Rec { Sig = r.Sig, Flags = r.Flags & ~(EspRecord.FlagDeleted | EspRecord.FlagCompressed), Key = key, Plugin = p, FormVersion = r.FormVersion, Version2 = r.Version2 };
        rec.Touched.Add(Ofst);
        foreach (var (sig, d) in r.Subs())
        {
            if (sig == Ofst) continue;   // file offsets into the source plugin: meaningless in another file
            if (sig == Full && localized)
            {
                // the id only works in its own plugin: the patch gets the text itself
                rec.Touched.Add(Full);
                if (lo.NameText(p, d.Span, texts) is { Length: > 0 } text) rec.Fields.Add(new Field(sig, text, []));
                continue;
            }
            var f = XfixFieldLayout.ContainerFids(r.Sig, sig, d.Span, out var known);
            if (!known) unknown.Add($"{EspRecords.SigName(r.Sig)}.{EspRecords.SigName(sig)}");
            rec.Fields.Add(new Field(sig, d.ToArray(), f));
        }
        return rec;
    }

    /// <summary>One houseCARL edit applied to the record; null when done, else why the record is left out.</summary>
    private static string? Apply(XfixLoadOrder lo, Rec rec, Op op, List<string> edits)
    {
        var sig = EspRecords.SigName(rec.Sig);
        var inv = CultureInfo.InvariantCulture;
        int Index(string s) => int.TryParse(s, NumberStyles.Integer, inv, out var i) ? i : -1;
        Field? First(uint s) => rec.Fields.FirstOrDefault(f => f.Sig == s);
        string Unsupported() => $"the planned edit {op.Kind} {op.Path} on a {sig} is not one Concord's writer makes: left for houseCARL --apply";

        if (op.Path == "MajorRecordFlagsRaw" && op.Kind == "Set")
        {
            if (!int.TryParse(op.Value, NumberStyles.Integer, inv, out var v)) return $"flags value '{op.Value}' is not a number";
            var to = (uint)v & ~(EspRecord.FlagCompressed | EspRecord.FlagDeleted);
            var from = rec.Flags;
            rec.Flags = to;
            rec.Touched.Add(FlagsToken);
            rec.FlagBits |= from ^ to;
            edits.Add((from ^ to) == EspRecord.FlagInitiallyDisabled && (to & EspRecord.FlagInitiallyDisabled) != 0
                ? $"Initially Disabled set (flags {from:X8} -> {to:X8})" : $"flags {from:X8} -> {to:X8}");
            return null;
        }
        if (op.Path == "Placement.Position" && op.Kind == "Set" && RefSet.Contains(rec.Sig))
        {
            var parts = op.Value.Split(',');
            if (parts.Length != 3 || !parts.All(x => float.TryParse(x, NumberStyles.Float, inv, out _))) return $"position '{op.Value}' is not x,y,z";
            if (First(Data) is not { Data.Length: >= 12 } d) return "no position (DATA) to set";
            var old = Enumerable.Range(0, 3).Select(i => BinaryPrimitives.ReadSingleLittleEndian(d.Data.AsSpan(4 * i))).ToArray();
            for (var i = 0; i < 3; i++) BinaryPrimitives.WriteSingleLittleEndian(d.Data.AsSpan(4 * i), float.Parse(parts[i], NumberStyles.Float, inv));
            rec.Touched.Add(Data);
            var nz = BinaryPrimitives.ReadSingleLittleEndian(d.Data.AsSpan(8));
            edits.Add(old[0] == BinaryPrimitives.ReadSingleLittleEndian(d.Data) && old[1] == BinaryPrimitives.ReadSingleLittleEndian(d.Data.AsSpan(4))
                ? $"z {old[2].ToString("0.###", inv)} -> {nz.ToString("0.###", inv)} (x, y kept)" : $"position -> {op.Value}");
            return null;
        }
        if (op.Path == "Keywords" && op.Kind == "Remove")
        {
            var i = Index(op.Key);
            if (First(Kwda) is not { } kw || i < 0 || 4 * i + 4 > kw.Data.Length) return $"keyword entry {op.Key} is past the list (the winner changed since the plan?)";
            var raw = BinaryPrimitives.ReadUInt32LittleEndian(kw.Data.AsSpan(4 * i));
            kw.Data = [.. kw.Data.AsSpan(0, 4 * i), .. kw.Data.AsSpan(4 * i + 4)];
            kw.Fids = [.. Enumerable.Range(0, kw.Data.Length / 4).Select(x => 4 * x)];
            var n = kw.Data.Length / 4;
            if (n == 0) rec.Fields.RemoveAll(f => f.Sig == Kwda || f.Sig == Ksiz);
            else if (First(Ksiz) is { Data.Length: >= 4 } ks) BinaryPrimitives.WriteUInt32LittleEndian(ks.Data, (uint)n);
            rec.Touched.UnionWith([Kwda, Ksiz]);
            edits.Add($"keyword entry {i} removed ({(raw == 0 ? "blank" : lo.Resolve(rec.Plugin, raw) is var k && k != XfixLoadOrder.None ? lo.FormKey(k) : raw.ToString("X8"))})");
            return null;
        }
        var list = op.Path.StartsWith("Items", StringComparison.Ordinal) ? "Items" : op.Path.StartsWith("Entries", StringComparison.Ordinal) ? "Entries" : "";
        if (list == "Items" && rec.Sig == Otft)
        {
            if (op.Path != "Items" || op.Kind != "Remove") return Unsupported();
            var i = Index(op.Key);
            if (First(Inam) is not { } inam || i < 0 || 4 * i + 4 > inam.Data.Length) return $"outfit entry {op.Key} is past the list (the winner changed since the plan?)";
            var raw = BinaryPrimitives.ReadUInt32LittleEndian(inam.Data.AsSpan(4 * i));
            inam.Data = [.. inam.Data.AsSpan(0, 4 * i), .. inam.Data.AsSpan(4 * i + 4)];
            inam.Fids = [.. Enumerable.Range(0, inam.Data.Length / 4).Select(x => 4 * x)];
            rec.Touched.Add(Inam);
            edits.Add($"outfit entry {i} removed ({Label(lo, rec, raw)})");
            return null;
        }
        if (list.Length > 0 && (list == "Items" ? rec.Sig == Npc : sig is "LVLI" or "LVLN"))
        {
            var entrySig = list == "Items" ? Cnto : Lvlo;
            var countSig = list == "Items" ? Coct : Llct;
            var entries = rec.Fields.Select((f, i) => (f, i)).Where(x => x.f.Sig == entrySig).Select(x => x.i).ToList();
            if (op.Path == list && op.Kind == "Remove")
            {
                var i = Index(op.Key);
                if (i < 0 || i >= entries.Count) return $"{(list == "Items" ? "item" : "list")} entry {op.Key} is past the list (the winner changed since the plan?)";
                var at = entries[i];
                var item = rec.Fields[at];
                var raw = BinaryPrimitives.ReadUInt32LittleEndian(item.Data.AsSpan(list == "Items" ? 0 : 4));
                var drop = at + 1 < rec.Fields.Count && rec.Fields[at + 1].Sig == Coed ? 2 : 1;
                rec.Fields.RemoveRange(at, drop);
                var n = entries.Count - 1;
                if (First(countSig) is { } c)
                {
                    if (n == 0 && list == "Items") rec.Fields.Remove(c);
                    else if (list == "Items" && c.Data.Length >= 4) BinaryPrimitives.WriteUInt32LittleEndian(c.Data, (uint)n);
                    else if (c.Data.Length >= 1) c.Data[0] = (byte)n;
                }
                rec.Touched.UnionWith([entrySig, countSig, Coed]);
                edits.Add($"{(list == "Items" ? "item" : "list")} entry {i} removed ({Label(lo, rec, raw)})");
                return null;
            }
            // Items[i].Item.Count, Entries[i].Data.Level / Count / Reference
            var m = System.Text.RegularExpressions.Regex.Match(op.Path, @"^(Items|Entries)\[(\d+)\]\.(Item\.Count|Data\.Level|Data\.Count|Data\.Reference)$");
            if (!m.Success || op.Kind != "Set") return Unsupported();
            var ix = int.Parse(m.Groups[2].Value, inv);
            if (ix >= entries.Count) return $"entry {ix} is past the list (the winner changed since the plan?)";
            var e = rec.Fields[entries[ix]];
            var what = m.Groups[3].Value;
            rec.Touched.Add(entrySig);
            if (what == "Data.Reference")
            {
                var k = ParseId(lo, op.Value);
                if (k == XfixLoadOrder.None || e.Data.Length < 8) return $"list entry {ix}: reference '{op.Value}' is not in the load order";
                if (lo.RawIn(rec.Plugin, k) is not { } raw) return $"list entry {ix}: {lo.Plugins[rec.Plugin].Name} cannot name {op.Value} (not one of its masters)";
                var was = BinaryPrimitives.ReadUInt32LittleEndian(e.Data.AsSpan(4));
                BinaryPrimitives.WriteUInt32LittleEndian(e.Data.AsSpan(4), raw);
                edits.Add($"list entry {ix} item {Label(lo, rec, was)} -> {lo.FormKey(k)}");
                return null;
            }
            if (!int.TryParse(op.Value, NumberStyles.Integer, inv, out var val)) return $"'{op.Value}' is not a number";
            if (what == "Item.Count")
            {
                if (e.Data.Length < 8) return $"item entry {ix} has no count";
                var was = BinaryPrimitives.ReadInt32LittleEndian(e.Data.AsSpan(4));
                BinaryPrimitives.WriteInt32LittleEndian(e.Data.AsSpan(4), val);
                edits.Add($"item entry {ix} ({Label(lo, rec, BinaryPrimitives.ReadUInt32LittleEndian(e.Data))}) count {was} -> {val}");
                return null;
            }
            var off = what == "Data.Level" ? 0 : 8;
            if (e.Data.Length < off + 2 || val is < 0 or > ushort.MaxValue) return $"list entry {ix}: {what} {val} does not fit";
            var old = BinaryPrimitives.ReadUInt16LittleEndian(e.Data.AsSpan(off));
            BinaryPrimitives.WriteUInt16LittleEndian(e.Data.AsSpan(off), (ushort)val);
            edits.Add($"list entry {ix} {(off == 0 ? "level" : "count")} {old} -> {val}");
            return null;
        }
        if (op.Kind == "Set" && (rec.Sig == Weap && op.Path.StartsWith("BasicStats.", StringComparison.Ordinal) || rec.Sig == Armo && op.Path is "Weight" or "Value" or "ArmorRating"))
        {
            var stat = op.Path.Replace("BasicStats.", "");
            var fs = stat == "ArmorRating" ? Dnam : Data;
            var off = stat switch { "Value" => 0, "Weight" => 4, "Damage" => 8, _ => 0 };
            var size = stat == "Damage" ? 2 : 4;
            if (First(fs) is not { } f || f.Data.Length < off + size) return $"no {EspRecords.SigName(fs)} to set {stat} in";
            rec.Touched.Add(fs);
            if (stat == "Weight")
            {
                if (!float.TryParse(op.Value, NumberStyles.Float, inv, out var w)) return $"weight '{op.Value}' is not a number";
                var was = BinaryPrimitives.ReadSingleLittleEndian(f.Data.AsSpan(4));
                BinaryPrimitives.WriteSingleLittleEndian(f.Data.AsSpan(4), w);
                edits.Add($"weight {was.ToString("0.###", inv)} -> {w.ToString("0.###", inv)}");
                return null;
            }
            if (stat == "ArmorRating")
            {
                if (!double.TryParse(op.Value, NumberStyles.Float, inv, out var ar)) return $"armor rating '{op.Value}' is not a number";
                var was = BinaryPrimitives.ReadInt32LittleEndian(f.Data);
                var to = (int)Math.Round(ar * 100, MidpointRounding.AwayFromZero);
                BinaryPrimitives.WriteInt32LittleEndian(f.Data, to);
                edits.Add($"armor rating {(was / 100.0).ToString("0.##", inv)} -> {(to / 100.0).ToString("0.##", inv)}");
                return null;
            }
            if (!int.TryParse(op.Value, NumberStyles.Integer, inv, out var iv)) return $"{stat} '{op.Value}' is not a number";
            if (stat == "Damage")
            {
                if (iv is < 0 or > ushort.MaxValue) return $"damage {iv} does not fit";
                var was = BinaryPrimitives.ReadUInt16LittleEndian(f.Data.AsSpan(8));
                BinaryPrimitives.WriteUInt16LittleEndian(f.Data.AsSpan(8), (ushort)iv);
                edits.Add($"damage {was} -> {iv}");
            }
            else if (stat == "Value")
            {
                var was = BinaryPrimitives.ReadInt32LittleEndian(f.Data);
                BinaryPrimitives.WriteInt32LittleEndian(f.Data, iv);
                edits.Add($"value {was} -> {iv}");
            }
            else return Unsupported();
            return null;
        }
        return Unsupported();
    }

    private static string Label(XfixLoadOrder lo, Rec rec, uint raw) =>
        raw == 0 ? "none" : lo.Resolve(rec.Plugin, raw) is var k && k != XfixLoadOrder.None ? lo.FormKey(k) : raw.ToString("X8");

    /// <summary>A record's fields with every FormID turned into its load-order key (through resolve), the rest as bytes:
    /// two versions of a record in different plugins compare equal when they say the same thing.</summary>
    internal static List<string> Normalize(uint recSig, IEnumerable<(uint Sig, byte[] Data, int[] Fids)> fields, Func<uint, ulong> resolve)
    {
        return [.. fields.Select(f => NormalizeOne(f.Sig, f.Data, f.Fids, (_, raw) => resolve(raw)))];
    }

    /// <summary>One field of Normalize. resolve gets the FormID's place in fids and its raw value.</summary>
    private static string NormalizeOne(uint sig, byte[] data, int[] fids, Func<int, uint, ulong> resolve)
    {
        var plain = (byte[])data.Clone();
        var keys = new List<string>();
        for (var i = 0; i < fids.Length; i++)
        {
            var raw = BinaryPrimitives.ReadUInt32LittleEndian(plain.AsSpan(fids[i]));
            var k = raw == 0 ? XfixLoadOrder.None : resolve(i, raw);
            keys.Add(k == XfixLoadOrder.None ? "none" : k.ToString("X"));
            BinaryPrimitives.WriteUInt32LittleEndian(plain.AsSpan(fids[i]), 0);
        }
        return $"{EspRecords.SigName(sig)}:{Convert.ToHexString(plain)}:{string.Join(",", keys)}";
    }

    /// <summary>The FormID offsets of one subrecord as the writer used them (items, NPCs, lists and refs by XfixFieldLayout,
    /// cells and worldspaces by the UDR tables, the ground by LandFids); null when not known.</summary>
    internal static int[]? FidsOf(uint recSig, uint subSig, ReadOnlySpan<byte> d) =>
        recSig == EspRecords.Cell || recSig == EspRecords.Wrld ? XfixFieldLayout.ContainerFids(recSig, subSig, d, out _)
            : recSig == S("LAND") ? LandFids(subSig, d) : XfixFieldLayout.Fids(recSig, subSig, d);

    /// <summary>LAND: only the two kinds of layer name a texture. Not in XfixFieldLayout's table: no port edits the ground.</summary>
    private static int[]? LandFids(uint subSig, ReadOnlySpan<byte> d) => EspRecords.SigName(subSig) switch
    {
        "BTXT" or "ATXT" => d.Length == 8 ? [0] : null,
        "DATA" or "VNML" or "VHGT" or "VCLR" or "VTXT" or "MPCD" => [],
        _ => null,
    };
}

/// <summary>The verifier's answer: problems (the patch is not safe to load), warnings and the checks passed.</summary>
public sealed class XfixPatchVerifyResult
{
    public string Path = "";
    public List<string> Problems = [], Warnings = [], Passed = [];
    public List<string> Masters = [];
    public bool Esl;
    public uint? HedrCount;
    public int Records, Groups, Overrides;
    public bool Ok => Problems.Count == 0;

    public JsonObject Json() => new()
    {
        ["path"] = Path, ["ok"] = Ok, ["esl"] = Esl, ["hedrCount"] = HedrCount, ["records"] = Records, ["groups"] = Groups, ["overrides"] = Overrides,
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

/// <summary>Re-reads a port's override patch from disk and checks it against its plan: the TES4 header (HEDR, masters each
/// with DATA, the record + group count, the masters the plan named, in its order), every group, record and subrecord size
/// byte for byte, the group nesting, no record marked Deleted and none of its own (overrides only, so ESL-safe); then every
/// record is exactly the one planned (each field, FormIDs read through the patch's masters, equal to the winner with the
/// planned edits; no record more, none missing) and, compared with its winning version read again from that plugin's file,
/// differs only in the subrecords and header flags the planned edits change.</summary>
public static class XfixPatchVerifier
{
    private static readonly uint Hedr = EspRecords.Sig("HEDR"), Mast = EspRecords.Sig("MAST"), Data = EspRecords.Sig("DATA");

    public static XfixPatchVerifyResult Verify(string path, XfixLoadOrder lo, XfixPatchPlan plan) => Verify(File.ReadAllBytes(path), path, lo, plan);

    public static XfixPatchVerifyResult Verify(byte[] b, string path, XfixLoadOrder lo, XfixPatchPlan plan)
    {
        var r = new XfixPatchVerifyResult { Path = path };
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
        if (!r.Masters.SequenceEqual(plan.Masters, StringComparer.OrdinalIgnoreCase))
            r.Problems.Add($"masters {string.Join(", ", r.Masters)} are not the planned {string.Join(", ", plan.Masters)}");
        if (r.Esl != plan.Esl) r.Problems.Add($"ESL flag is {(r.Esl ? "set" : "not set")}, the plan says {(plan.Esl ? "set" : "not set")}");
        var slots = r.Masters.Select(lo.IndexOf).ToArray();

        var recs = new List<(uint Sig, uint Flags, uint Fid, byte[] Body)>();
        var before = r.Problems.Count;
        Walk(b, 24 + (int)hsize, b.Length, null, r, recs);
        if (r.Problems.Count == before) r.Passed.Add($"every group, record and subrecord size matches byte for byte ({r.Groups:N0} groups, {r.Records:N0} records)");
        if (r.HedrCount is { } hc)
        {
            if (hc != r.Records + r.Groups) r.Problems.Add($"HEDR counts {hc:N0} records and groups, the file holds {r.Records + r.Groups:N0}");
            else r.Passed.Add($"HEDR record count {hc:N0} matches the file");
        }

        // each record against the plan
        ulong KeyOf(uint raw)
        {
            if (raw == 0) return XfixLoadOrder.None;
            var hi = (int)(raw >> 24);
            return hi < slots.Length && slots[hi] >= 0 ? lo.KeyIn(slots[hi], raw) : XfixLoadOrder.None;
        }
        var seen = new Dictionary<ulong, (uint Sig, uint Flags, List<(uint, byte[], int[])> Fields)>();
        var bad = r.Problems.Count;
        foreach (var (sig, flags, fid, body) in recs)
        {
            var name = $"{EspRecords.SigName(sig)} {fid:X8}";
            if ((fid >> 24) >= r.Masters.Count) { r.Problems.Add($"{name} is a record of the patch's own (master index {fid >> 24:X2}): a port patch only overrides"); continue; }
            var key = KeyOf(fid);
            if (key == XfixLoadOrder.None) { r.Problems.Add($"{name}: its master {r.Masters[(int)(fid >> 24)]} is not in the load order"); continue; }
            if (!plan.Expected.TryGetValue(key, out var exp)) { r.Problems.Add($"{name} ({lo.FormKey(key)}) is not in the plan: an edit nobody planned"); continue; }
            if (seen.ContainsKey(key)) { r.Problems.Add($"{name} is in the patch twice"); continue; }
            var fields = new List<(uint, byte[], int[])>();
            var ok = true;
            var subs = Subs(body, out var err);
            if (err != null) { r.Problems.Add($"{name} subrecord framing: {err}"); ok = false; }
            foreach (var (s, d) in subs)
            {
                if (XfixPatchWriter.FidsOf(sig, s, d) is not { } f) { r.Problems.Add($"{name}: field {EspRecords.SigName(s)} does not read with its layout"); ok = false; break; }
                fields.Add((s, d, f));
            }
            if (!ok) continue;
            seen[key] = (sig, flags, fields);
            if (sig != exp.Sig) { r.Problems.Add($"{name} is a {EspRecords.SigName(sig)}, the plan wrote a {EspRecords.SigName(exp.Sig)}"); continue; }
            if (flags != exp.Flags) r.Problems.Add($"{name} has flags {flags:X8}, the plan says {exp.Flags:X8}");
            var got = XfixPatchWriter.Normalize(sig, fields, KeyOf);
            if (!got.SequenceEqual(exp.Fields))
            {
                var at = Enumerable.Range(0, Math.Min(got.Count, exp.Fields.Count)).FirstOrDefault(i => got[i] != exp.Fields[i], Math.Min(got.Count, exp.Fields.Count));
                r.Problems.Add($"{name} ({lo.FormKey(key)}) is not what the plan wrote: " + (at < got.Count && at < exp.Fields.Count
                    ? $"field {at + 1} ({got[at].Split(':')[0]}) differs" : $"{got.Count} fields read, {exp.Fields.Count} planned"));
            }
        }
        foreach (var k in plan.Expected.Keys.Where(k => !seen.ContainsKey(k))) r.Problems.Add($"{lo.FormKey(k)} is planned but not in the patch");
        r.Overrides = plan.Records.Count(x => seen.ContainsKey(x.Record));
        if (r.Problems.Count == bad)
            r.Passed.Add($"every record is exactly the planned one: {r.Overrides:N0} override(s) with {plan.Edits:N0} edit(s), " +
                         $"{seen.Count - r.Overrides:N0} parent cell(s) / worldspace(s), none more, none missing");

        // and against the winning versions on disk: nothing but the planned fields changed
        bad = r.Problems.Count;
        var bySource = plan.Expected.Where(e => seen.ContainsKey(e.Key)).GroupBy(e => e.Value.Source);
        foreach (var g in bySource)
        {
            var p = g.Key;
            var want = g.Select(e => e.Key).ToHashSet();
            var src = new Dictionary<ulong, EspRecord>();
            EspRecords.Walk(lo.Plugins[p].Path, null, rec =>
            {
                var k = lo.Resolve(p, rec.FormId);
                if (want.Contains(k)) src[k] = rec;
            });
            foreach (var key in want)
            {
                var exp = plan.Expected[key];
                if (!src.TryGetValue(key, out var s)) { r.Problems.Add($"{lo.FormKey(key)}: its version in {lo.Plugins[p].Name} could not be read again"); continue; }
                var (sig, flags, fields) = seen[key];
                var flagDiff = ((s.Flags & ~(EspRecord.FlagCompressed | EspRecord.FlagDeleted)) ^ flags) & ~exp.FlagBits;
                if (flagDiff != 0) r.Problems.Add($"{lo.FormKey(key)}: header flags {flagDiff:X8} changed, no planned edit sets them");
                var srcFields = new List<(uint, byte[], int[])>();
                foreach (var (ss, d) in s.Subs())
                    srcFields.Add((ss, d.ToArray(), XfixPatchWriter.FidsOf(s.Sig, ss, d.Span) ?? []));
                var a = XfixPatchWriter.Normalize(sig, srcFields.Where(f => !exp.Touched.Contains(f.Item1)), raw => lo.Resolve(p, raw));
                var w = XfixPatchWriter.Normalize(sig, fields.Where(f => !exp.Touched.Contains(f.Item1)), KeyOf);
                if (!a.SequenceEqual(w))
                    r.Problems.Add($"{lo.FormKey(key)}: a field no planned edit touches differs from {lo.Plugins[p].Name}'s version");
            }
        }
        if (r.Problems.Count == bad && seen.Count > 0)
            r.Passed.Add("compared with the winning versions on disk, only the planned fields changed (the originals are untouched)");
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

    private static void Walk(byte[] b, int pos, int end, (int Type, uint Label)? parent, XfixPatchVerifyResult r, List<(uint, uint, uint, byte[])> recs)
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
                Walk(b, pos + 24, pos + (int)size, (type, label), r, recs);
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
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
            var fid = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12));
            var name = $"{EspRecords.SigName(sig)} {fid:X8}";
            if ((flags & EspRecord.FlagDeleted) != 0) r.Problems.Add($"{name} is marked Deleted (0x20)");
            if (parent is { Type: 0 } top && top.Label != sig && sig != EspRecords.Cell)
                r.Problems.Add($"{name} sits in the {EspRecords.SigName(top.Label)} top group");
            var body = EspRecords.Body(b.AsSpan(pos + 24, (int)size), (flags & EspRecord.FlagCompressed) != 0);
            if (body == null) r.Problems.Add($"{name}: compressed data does not inflate");
            else recs.Add((sig, flags & ~EspRecord.FlagCompressed, fid, body));
            if (sig == EspRecords.Cell) lastCell = fid; else lastCell = null;
            if (sig == EspRecords.Wrld) lastWorld = fid;
            if (sig is var s && (s == EspRecords.Sig("REFR") || s == EspRecords.Sig("ACHR")) && parent is not { Type: 8 or 9 or 10 })
                r.Problems.Add($"{name} is not inside a cell's children group");
            pos += 24 + (int)size;
        }
    }
}
