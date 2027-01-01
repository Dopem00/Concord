using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Update;

/// <summary>One subrecord of a record: its name ("CTDA#2" for the second CTDA), signature and data.</summary>
public sealed record PuField(string Name, uint Sig, byte[] Data);

/// <summary>One record of a plugin as read for the update: header values, fields, how many groups it sits in (1 = directly
/// in a top group) and where its bytes are in the file.</summary>
public sealed class PuRecord
{
    public uint Sig, FormId, Flags;
    public ushort FormVersion, Version2;
    public List<PuField> Fields = [];
    public string? EditorId;
    public int Depth, Start, Size;
    public uint Local => FormId & 0xFFFFFF;
    public int Index => (int)(FormId >> 24);
    public string SigName => EspRecords.SigName(Sig);
}

/// <summary>A plugin file read whole: TES4 header values (flags, HEDR count and next object id, masters) and every record
/// with its fields (compressed ones inflated). Key = "own:XXXXXX" for the plugin's own records, "Master.esm:XXXXXX" for
/// overrides.</summary>
public sealed class PuPlugin
{
    public string Path = "", Name = "";
    public List<string> Masters = [];
    public uint HeaderFlags, NextId, HedrCount;
    public int HeaderSize, HedrAt = -1;
    public byte[] Bytes = [];
    public List<PuRecord> Records = [];
    public Dictionary<string, PuRecord> ByKey = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<uint, PuRecord> ByFormId = [];
    /// <summary>The top groups' labels (record types) in file order.</summary>
    public List<uint> TopGroups = [];
    public int GroupCount;
    public uint OwnIndex => (uint)Masters.Count;
    public bool Light => (HeaderFlags & EspHeader.FlagLight) != 0;
    public bool Localized => (HeaderFlags & EspHeader.FlagLocalized) != 0;
    public HashSet<uint> OwnLocals => Records.Where(r => r.Index >= Masters.Count).Select(r => r.Local).ToHashSet();

    public string KeyOf(uint formId) => (int)(formId >> 24) is var i && i < Masters.Count ? $"{Masters[i]}:{formId & 0xFFFFFF:X6}" : $"own:{formId & 0xFFFFFF:X6}";

    public static PuPlugin Read(string path) => Read(File.ReadAllBytes(path), path);

    public static PuPlugin Read(byte[] data, string path)
    {
        var p = new PuPlugin { Path = path, Name = System.IO.Path.GetFileName(path), Bytes = data };
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != EspRecords.Tes4)
            throw new InvalidDataException($"{path} is no plugin (no TES4 header)");
        p.HeaderSize = EspRecords.Size(data.AsSpan(4));
        p.HeaderFlags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8));
        if (24L + p.HeaderSize > data.Length) throw new InvalidDataException($"{path}: the TES4 header runs past the end of the file");
        foreach (var f in PluginUpdate.Fields(data.AsSpan(24, p.HeaderSize), 24))
        {
            if (f.Field.Sig == EspRecords.Sig("HEDR") && f.Field.Data.Length >= 12)
            {
                p.HedrAt = f.Offset;
                p.HedrCount = BinaryPrimitives.ReadUInt32LittleEndian(f.Field.Data.AsSpan(4));
                p.NextId = BinaryPrimitives.ReadUInt32LittleEndian(f.Field.Data.AsSpan(8));
            }
            else if (f.Field.Sig == EspRecords.Sig("MAST")) p.Masters.Add(EspRecords.ZString(f.Field.Data));
        }
        p.Walk(24 + p.HeaderSize, data.Length, 0);
        return p;
    }

    private void Walk(int pos, int end, int depth)
    {
        while (pos + 24 <= end)
        {
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(pos));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(pos + 4));
            if (sig == EspRecords.Grup)
            {
                if (size < 24 || pos + (long)size > end) throw new InvalidDataException($"{Path}: a group at byte {pos} runs past its parent");
                GroupCount++;
                if (depth == 0) TopGroups.Add(BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(pos + 8)));
                Walk(pos + 24, pos + (int)size, depth + 1);
                pos += (int)size;
                continue;
            }
            if (pos + 24L + size > end) throw new InvalidDataException($"{Path}: a record at byte {pos} runs past its group");
            var r = new PuRecord
            {
                Sig = sig, Size = (int)size, Start = pos, Depth = depth,
                Flags = BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(pos + 8)),
                FormId = BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(pos + 12)),
                FormVersion = BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(pos + 20)),
                Version2 = BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(pos + 22)),
            };
            var body = Bytes.AsSpan(pos + 24, (int)size).ToArray();
            if ((r.Flags & EspRecord.FlagCompressed) != 0)
                body = EspRecords.Body(body, true) ?? throw new InvalidDataException($"{Path}: record {r.FormId:X8} does not inflate");
            r.Fields = PluginUpdate.Fields(body, 0).Select(x => x.Field).ToList();
            r.EditorId = r.Fields.FirstOrDefault(f => f.Sig == EspRecords.Sig("EDID")) is { } e ? EspRecords.ZString(e.Data) : null;
            Records.Add(r);
            ByKey[KeyOf(r.FormId)] = r;
            ByFormId[r.FormId] = r;
            pos += 24 + (int)size;
        }
    }
}

/// <summary>One record of the update report. Status: stale (the update changed it and our copy still has the old
/// version: the write takes the new fields), missing (new in the update, not in our copy: the write adds it), conflict
/// (the update changed it and so did our copy: left alone), cut (our copy left it out and the update changed it),
/// removed (the update dropped it, our copy still has it), differs / absent (no old version to tell an update from our
/// own edit). Fields: what changed upstream; Take: what the write takes; Conflicts: fields both changed.</summary>
public sealed class PuRow
{
    public string Status { get; set; } = "";
    public string Sig { get; set; } = "";
    public string Upstream { get; set; } = "";
    public string? Ours { get; set; }
    public string? EditorId { get; set; }
    public List<string> Fields { get; set; } = [];
    public List<string> Take { get; set; } = [];
    public List<string> Conflicts { get; set; } = [];
    public string Why { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] internal PuRecord? New, Old, Mine;
    [System.Text.Json.Serialization.JsonIgnore] internal bool TakeFlags, WholeNew;
}

public sealed class PuReport
{
    public string Ours { get; set; } = "";
    public string New { get; set; } = "";
    public string? Old { get; set; }
    public string? Map { get; set; }
    public int OursRecords { get; set; }
    public int NewRecords { get; set; }
    public int? OldRecords { get; set; }
    public int Current { get; set; }
    public int OurEdits { get; set; }
    public int CutUnchanged { get; set; }
    public List<PuRow> Rows { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    public int Count(string status) => Rows.Count(r => r.Status == status);
}

/// <summary>One record the write puts into the output: its FormID there, the fields, and the diff lines in plain words.</summary>
public sealed class PuWrite
{
    public string Status { get; set; } = "";
    public string Sig { get; set; } = "";
    public string Upstream { get; set; } = "";
    public string FormId { get; set; } = "";
    public string? EditorId { get; set; }
    public List<string> Lines { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore] internal uint Id, Flags;
    [System.Text.Json.Serialization.JsonIgnore] internal ushort FormVersion, Version2;
    [System.Text.Json.Serialization.JsonIgnore] internal List<PuField> Fields = [];
}

public sealed record PuRefusal(string Status, string Sig, string Upstream, string? EditorId, string Why);

/// <summary>What the write would do: mode patch (a new plugin that overrides our copy) or in-place (our copy itself),
/// the records with their diffs, the refused ones with the reason, the FormID map rows it adds (in place), the bytes.</summary>
public sealed class PuPlan
{
    public string Mode { get; set; } = "patch";
    public string Output { get; set; } = "";
    public bool Esl { get; set; }
    public List<string> Masters { get; set; } = [];
    public List<PuWrite> Writes { get; set; } = [];
    public List<PuRefusal> Refused { get; set; } = [];
    public List<string> MapRows { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public byte[] Bytes { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore] internal PuPlugin? OursFile;
}

/// <summary>The plugin-update report and its write half (DESIGN 51 item 4, the Bathtubs case of 19 Dec). When a mod
/// updates and we keep a compacted or edited copy of its plugin, the author's new version (and, best, the old one it
/// replaces) is compared with our copy record by record, through the FormID map our compaction left (CSV
/// old_id,new_id,type,editorid; the author's own ids -> ours). With the old version the compare is three-way: a field the
/// author changed whose value in our copy is still the old one is stale; a field we changed ourselves is our edit and is
/// kept; both changed is a conflict, left alone.
///
/// The write (pure C#, the xfix / UDR writers' record and group encoding) takes the stale fields and the new records.
/// Every FormID in a copied field is moved into our copy's numbering: at the offsets XfixFieldLayout knows for the record
/// type (VMAD by its own reader); for a subrecord it does not know, a field with no 4 bytes that read as a link to a record
/// of the plugin is copied as is (nothing to move: proven), aligned links to the plugin's own records are moved by value
/// (each shown in the diff as "by value"), and anything else refuses the record with the reason. Default output: a new
/// patch plugin that overrides our copy's records at the ids the map gives; in place (the user's consent): our copy
/// rewritten with the same records, new records at its next free ids, the map extended.</summary>
public static class PluginUpdate
{
    private static uint S(string s) => EspRecords.Sig(s);
    private static readonly uint Edid = S("EDID"), Vmad = S("VMAD"), Hedr = S("HEDR"), Xxxx = EspRecords.Xxxx;

    /// <summary>A record body's subrecords (XXXX gives the next one's size), numbered by repeats, with each one's offset
    /// (base + its place in the body).</summary>
    internal static List<(PuField Field, int Offset)> Fields(ReadOnlySpan<byte> body, int baseOffset)
    {
        var list = new List<(PuField, int)>();
        var seen = new Dictionary<uint, int>();
        uint? big = null;
        for (var i = 0; i + 6 <= body.Length;)
        {
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(body[i..]);
            var len = (int)(big ?? BinaryPrimitives.ReadUInt16LittleEndian(body[(i + 4)..]));
            big = null;
            if (i + 6 + len > body.Length) break;
            if (sig == Xxxx && len == 4) { big = BinaryPrimitives.ReadUInt32LittleEndian(body[(i + 6)..]); i += 10; continue; }
            var n = seen[sig] = seen.GetValueOrDefault(sig) + 1;
            var name = EspRecords.SigName(sig);
            list.Add((new PuField(n == 1 ? name : $"{name}#{n}", sig, body.Slice(i + 6, len).ToArray()), baseOffset + i + 6));
            i += 6 + len;
        }
        return list;
    }

    /// <summary>The FormID map: the author's own local id -> ours, and the EditorID each row names. Rows that do not parse
    /// are left out.</summary>
    public static (Dictionary<uint, uint> Ids, Dictionary<uint, string> EditorIds) ReadMap(string csv)
    {
        var ids = new Dictionary<uint, uint>();
        var edids = new Dictionary<uint, string>();
        foreach (var line in File.ReadLines(csv).Skip(1))
        {
            var parts = line.Split(',');
            if (parts.Length < 2 || !uint.TryParse(parts[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var old) ||
                !uint.TryParse(parts[1].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ours)) continue;
            ids[old & 0xFFFFFF] = ours & 0xFFFFFF;
            if (parts.Length >= 4 && parts[3].Trim().Length > 0) edids[old & 0xFFFFFF] = parts[3].Trim();
        }
        return (ids, edids);
    }

    /// <summary>An id space words are moved into: its masters, the index our copy's own records have in it and the index
    /// new records get.</summary>
    internal sealed record Space(List<string> Masters, uint OursIndex, uint NewIndex);

    /// <summary>Moves FormIDs of one plugin version (Src) into a Space: masters by name, the plugin's own records through
    /// the map (Map null: same ids) or the new ids, each checked against our copy's records.</summary>
    internal sealed class Mover(PuPlugin src, Space dst, Dictionary<uint, uint>? map, Dictionary<uint, uint> newIds, HashSet<uint> oursOwn)
    {
        private readonly HashSet<uint> _srcOwn = src.OwnLocals;
        public PuPlugin Src => src;

        /// <summary>The word in the target space; null with the reason when it cannot go there. Link false: the word is
        /// no link to a record (left as it is).</summary>
        public (uint To, string? Why, bool Link) Word(uint w, bool known)
        {
            if (w == 0) return (0, null, false);
            var idx = (int)(w >> 24);
            var local = w & 0xFFFFFF;
            if (idx < src.Masters.Count)
            {
                var name = src.Masters[idx];
                var j = dst.Masters.FindIndex(m => m.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (j < 0) return (w, $"it links to {local:X6} in {name}, a master our copy does not have", true);
                return ((uint)j << 24 | local, null, true);
            }
            if (idx != src.Masters.Count) return (w, null, false);
            if (!_srcOwn.Contains(local))
                return known ? (w, $"it links to {local:X6}, a record {src.Name} does not have", true) : (w, null, false);
            if (newIds.TryGetValue(local, out var n)) return (dst.NewIndex << 24 | n, null, true);
            var ours = map == null ? local : map.TryGetValue(local, out var m) ? m : uint.MaxValue;
            if (ours == uint.MaxValue) return (w, $"it links to {local:X6}, which the FormID map does not give an id in our copy (cut when compacted?)", true);
            if (!oursOwn.Contains(ours)) return (w, $"it links to {local:X6}, ours {ours:X6}, which our copy does not have", true);
            return (dst.OursIndex << 24 | ours, null, true);
        }

        /// <summary>The field's data in the target space. ByValue: links found by value in a subrecord whose layout
        /// Concord does not know. Moved: "old -> new" per link that changed.</summary>
        public (byte[]? Data, string? Why, bool ByValue, List<string> Moved) Field(uint recSig, PuField f)
        {
            var d = f.Data;
            var moved = new List<string>();
            var cands = new List<int>();
            for (var i = 0; i + 4 <= d.Length; i++)
            {
                var w = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(i));
                var (to, why, link) = Word(w, false);
                if (link && (why != null || to != w)) cands.Add(i);
            }
            if (cands.Count == 0) return ((byte[])d.Clone(), null, false, moved);
            var known = f.Sig == Vmad ? XfixFieldLayout.Vmad(d) : XfixFieldLayout.Fids(recSig, f.Sig, d);
            var strict = known != null;
            if (known == null && Extra(recSig, f.Sig, d) is { } extra) (known, strict) = extra;
            var outB = (byte[])d.Clone();
            IEnumerable<int> at;
            var byValue = false;
            if (known != null) at = known;
            else if (cands.All(i => i % 4 == 0)) { at = cands; byValue = true; }
            else
                return (null, $"{f.Name} holds {cands.Count} group(s) of 4 bytes that read as links to records of the plugin at offsets " +
                              "Concord cannot place (its layout is not known)", false, moved);
            foreach (var o in at)
            {
                if (o + 4 > d.Length) return (null, $"{f.Name} is shorter than its layout", false, moved);
                var w = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
                var (to, why, _) = Word(w, strict);
                if (why != null) return (null, $"{f.Name}: {why}", false, moved);
                if (to == w) continue;
                BinaryPrimitives.WriteUInt32LittleEndian(outB.AsSpan(o), to);
                moved.Add($"{w & 0xFFFFFF:X6}->{to & 0xFFFFFF:X6}");
            }
            return (outB, null, byValue, moved);
        }

        /// <summary>FormID places of subrecords XfixFieldLayout does not cover (it knows the xfix ports' record types): the
        /// shapes many record types share (CNTO item + count, LVLO level / item / count, KWDA), a constructible object's
        /// created object and workbench keyword, and a condition row's places that may hold a FormID (the global of the
        /// comparison value, both parameters, the reference): those are slots, moved only where the word is a link
        /// (Strict false). Null: not known.</summary>
        internal static (int[] At, bool Strict)? Extra(uint recSig, uint sub, ReadOnlySpan<byte> d)
        {
            if (sub == Edid || sub == S("COCT") || sub == S("KSIZ") || sub == S("LLCT") || recSig == S("COBJ") && sub == S("NAM1")) return ([], true);
            if (sub == S("CNTO") && d.Length == 8) return ([0], true);
            if (sub == S("LVLO") && d.Length == 12) return ([4], true);
            if (sub == S("KWDA") && d.Length % 4 == 0) return ([.. Enumerable.Range(0, d.Length / 4).Select(i => 4 * i)], true);
            if (recSig == S("COBJ") && (sub == S("CNAM") || sub == S("BNAM")) && d.Length == 4) return ([0], true);
            if (sub == S("CTDA") && d.Length == 32) return ((d[0] & 0x04) != 0 ? [4, 8, 12, 24] : [8, 12, 24], false);
            return null;
        }

        /// <summary>For comparing only: the field moved where it can be, else as it is.</summary>
        public byte[] Loose(uint recSig, PuField f) => Field(recSig, f).Data ?? f.Data;
    }

    /// <summary>Everything Compare read, for Plan.</summary>
    public sealed class Inputs
    {
        public PuPlugin Ours = null!, New = null!;
        public PuPlugin? Old;
        public Dictionary<uint, uint>? Map;
        public string? MapPath;
        public PuReport Report = new();
    }

    private static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    /// <summary>The report: our copy against the update (and the old version, when given), through the map.</summary>
    public static Inputs Compare(string oursPath, string newPath, string? oldPath, string? mapPath)
    {
        var x = new Inputs
        {
            Ours = PuPlugin.Read(oursPath), New = PuPlugin.Read(newPath), Old = oldPath != null ? PuPlugin.Read(oldPath) : null, MapPath = mapPath,
        };
        Dictionary<uint, string>? mapEdids = null;
        if (mapPath != null) (x.Map, mapEdids) = ReadMap(mapPath);
        var r = x.Report = new PuReport
        {
            Ours = oursPath, New = newPath, Old = oldPath, Map = mapPath, OursRecords = x.Ours.Records.Count, NewRecords = x.New.Records.Count,
            OldRecords = x.Old?.Records.Count,
        };
        var oursSpace = new Space(x.Ours.Masters, x.Ours.OwnIndex, x.Ours.OwnIndex);
        var oursOwn = x.Ours.OwnLocals;
        var toOursNew = new Mover(x.New, oursSpace, x.Map, [], oursOwn);
        var toOursOld = x.Old != null ? new Mover(x.Old, oursSpace, x.Map, [], oursOwn) : null;
        foreach (var m in x.New.Masters.Where(m => !x.Ours.Masters.Contains(m, StringComparer.OrdinalIgnoreCase)))
            r.Notes.Add($"the update has the master {m}, our copy does not: a record linking into it cannot be written");
        if (x.Ours.Localized || x.New.Localized) r.Notes.Add("a localized plugin: names are string ids in .STRINGS files, which this compare does not read");
        if (x.Map == null) r.Notes.Add("no FormID map: our copy is taken to keep the author's ids");

        string? OursKey(string key, PuRecord rec)
        {
            if (!key.StartsWith("own:", StringComparison.Ordinal))
                return x.Ours.Masters.Contains(key[..key.LastIndexOf(':')], StringComparer.OrdinalIgnoreCase) ? key : null;
            if (x.Map == null) return key;
            return x.Map.TryGetValue(rec.Local, out var o) ? $"own:{o:X6}" : null;
        }
        PuRecord? Mine(string key, PuRecord rec) => OursKey(key, rec) is { } k ? x.Ours.ByKey.GetValueOrDefault(k) : null;
        string Shown(string? k) => k == null ? "" : k.StartsWith("own:", StringComparison.Ordinal) ? k[4..] : k;

        foreach (var n in x.New.Records)
        {
            var key = x.New.KeyOf(n.FormId);
            var o = x.Old?.ByKey.GetValueOrDefault(key);
            var mine = Mine(key, n);
            if (mapEdids != null && key.StartsWith("own:") && mapEdids.TryGetValue(n.Local, out var me) && n.EditorId != null &&
                !me.Equals(n.EditorId, StringComparison.OrdinalIgnoreCase))
                r.Notes.Add($"the map names {n.Local:X6} '{me}', the update calls it '{n.EditorId}': is the map for this plugin?");
            var row = new PuRow { Sig = n.SigName, Upstream = Shown(key), Ours = mine != null ? Shown(OursKey(key, n)) : null, EditorId = n.EditorId, New = n, Old = o, Mine = mine };
            if (mine == null)
            {
                if (x.Old == null) { row.Status = "absent"; row.Why = "not in our copy (no old version given: new in the update, or cut by us)"; }
                else if (o != null)
                {
                    var changed = Changes(o, n, f => f.Data, f => f.Data);
                    if (changed.Count == 0) { r.CutUnchanged++; continue; }
                    row.Status = "cut"; row.Fields = changed; row.Why = "our copy left it out; the update changed it (not written)";
                }
                else
                {
                    row.Status = "missing"; row.Why = key.StartsWith("own:") ? "new in the update: the write adds it at a new id" : "a new override in the update: the write adds it";
                    if (key.StartsWith("own:") && x.Map != null && x.Map.ContainsKey(n.Local))
                    { row.Status = "conflict"; row.Why = $"new in the update, but the map already gives {n.Local:X6} an id our copy does not have"; }
                    else if (!key.StartsWith("own:") && OursKey(key, n) == null)
                        row.Why = $"a new override of a master our copy does not have ({key[..key.LastIndexOf(':')]})";
                }
                r.Rows.Add(row);
                continue;
            }
            if (x.Old == null)
            {
                var diff = Changes(mine, n, f => f.Data, f => toOursNew.Loose(n.Sig, f));
                if (diff.Count == 0) { r.Current++; continue; }
                row.Status = "differs"; row.Fields = diff; row.Why = "our copy differs from the update (no old version given: an update or our own edit)";
                r.Rows.Add(row);
                continue;
            }
            if (o == null)
            {
                // our copy took it from the update already
                if (Changes(mine, n, f => f.Data, f => toOursNew.Loose(n.Sig, f)).Count == 0) { r.Current++; continue; }
                row.Status = "conflict"; row.Why = "new in the update, but our copy already has a record at that id";
                r.Rows.Add(row);
                continue;
            }
            var up = Changes(o, n, f => f.Data, f => f.Data);
            if (up.Count == 0)
            {
                if (Changes(mine, o, f => f.Data, f => toOursOld!.Loose(o.Sig, f)).Count > 0) r.OurEdits++;
                else r.Current++;
                continue;
            }
            row.Fields = up;
            Merge(row, o, n, mine, toOursOld!, toOursNew);
            r.Rows.Add(row);
        }
        if (x.Old != null)
            foreach (var o in x.Old.Records)
            {
                var key = x.Old.KeyOf(o.FormId);
                if (x.New.ByKey.ContainsKey(key)) continue;
                var mine = Mine(key, o);
                if (mine == null) continue;
                r.Rows.Add(new PuRow
                {
                    Status = "removed", Sig = o.SigName, Upstream = Shown(key), Ours = Shown(OursKey(key, o)), EditorId = o.EditorId, Old = o, Mine = mine,
                    Why = "the update removed it; our copy still has it (not written: remove it by hand if you want it gone)",
                });
            }
        r.Rows = r.Rows.OrderBy(w => Order(w.Status)).ThenBy(w => w.Sig, StringComparer.Ordinal).ThenBy(w => w.Upstream, StringComparer.Ordinal).ToList();
        return x;
    }

    private static int Order(string s) => s switch { "stale" => 0, "missing" => 1, "conflict" => 2, "differs" => 3, "absent" => 4, "cut" => 5, _ => 6 };

    /// <summary>Field by field, in b's order then a's leftovers: "FULL changed", "CTDA#2 added", "KWDA removed", "record
    /// flags". Each side's data through its own function (so both are in one id space).</summary>
    private static List<string> Changes(PuRecord a, PuRecord b, Func<PuField, byte[]> da, Func<PuField, byte[]> db)
    {
        var list = new List<string>();
        if ((a.Flags & ~EspRecord.FlagCompressed) != (b.Flags & ~EspRecord.FlagCompressed)) list.Add("record flags");
        var af = a.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        var bf = b.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        foreach (var f in b.Fields)
            if (!af.TryGetValue(f.Name, out var g)) list.Add(f.Name + " added");
            else if (!Same(da(g), db(f))) list.Add(f.Name + " changed");
        foreach (var f in a.Fields) if (!bf.ContainsKey(f.Name)) list.Add(f.Name + " removed");
        return list;
    }

    /// <summary>The three-way decision of one record the update changed: per changed field, our copy's value against the
    /// old one (take the new) and the new one (done already); anything else is a conflict.</summary>
    private static void Merge(PuRow row, PuRecord o, PuRecord n, PuRecord mine, Mover oldM, Mover newM)
    {
        var of = o.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        var nf = n.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        var mf = mine.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        uint Fl(PuRecord r) => r.Flags & ~EspRecord.FlagCompressed;
        if (Fl(o) != Fl(n))
        {
            if (Fl(mine) == Fl(o)) row.TakeFlags = true;
            else if (Fl(mine) != Fl(n)) row.Conflicts.Add("record flags");
        }
        foreach (var name in nf.Keys.Union(of.Keys))
        {
            var inO = of.TryGetValue(name, out var fo);
            var inN = nf.TryGetValue(name, out var fn);
            var inM = mf.TryGetValue(name, out var fm);
            if (inO && inN && Same(fo!.Data, fn!.Data)) continue;
            var mineIsOld = inO ? inM && Same(fm!.Data, oldM.Loose(o.Sig, fo!)) : !inM;
            var mineIsNew = inN ? inM && Same(fm!.Data, newM.Loose(n.Sig, fn!)) : !inM;
            if (mineIsNew) continue;
            if (mineIsOld) row.Take.Add(name);
            else row.Conflicts.Add(name);
        }
        if (row.Conflicts.Count > 0)
        {
            row.Status = "conflict";
            row.Why = $"the update and our copy both changed {string.Join(", ", row.Conflicts)} (not written)";
            return;
        }
        if (row.Take.Count == 0 && !row.TakeFlags)
        {
            row.Status = "current";
            row.Why = "our copy has the update's values already";
            return;
        }
        var seqO = o.Fields.Select(f => f.Name).ToList();
        var seqN = n.Fields.Select(f => f.Name).ToList();
        var seqM = mine.Fields.Select(f => f.Name).ToList();
        if (!seqM.SequenceEqual(seqO) && !seqO.SequenceEqual(seqN))
        {
            row.Status = "conflict";
            row.Conflicts.Add("field list");
            row.Why = "the update and our copy both changed which fields the record has (not written)";
            return;
        }
        row.Status = "stale";
        row.Why = $"the update changed {string.Join(", ", row.Take.Concat(row.TakeFlags ? ["record flags"] : []))}; our copy still has the old value(s)";
    }

    /// <summary>The write: the stale fields and the missing records, moved into the output's id space and encoded.
    /// mode "patch": a new plugin (outName) mastering our copy; "in-place": our copy rewritten.</summary>
    public static PuPlan Plan(Inputs x, string mode, string outName, bool esl)
    {
        var plan = new PuPlan { Mode = mode, Output = outName, OursFile = x.Ours };
        var ours = x.Ours;
        var inPlace = mode == "in-place";
        if (x.Old == null)
        {
            plan.Notes.Add("no old version given: nothing is written (without it, an update cannot be told from our own edit); give --old");
            return plan;
        }
        if (ours.Localized || x.New.Localized)
        {
            plan.Notes.Add("a localized plugin: its names are string ids into .STRINGS files this writer does not write; nothing is written");
            return plan;
        }
        plan.Masters = inPlace ? [.. ours.Masters] : [.. ours.Masters, ours.Name];
        plan.Esl = inPlace ? ours.Light : esl;
        var space = new Space(plan.Masters, ours.OwnIndex, inPlace ? ours.OwnIndex : ours.OwnIndex + 1);
        var oursOwn = ours.OwnLocals;
        var oursEdids = ours.Records.Where(r => r.EditorId is { Length: > 0 }).GroupBy(r => r.EditorId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        void Refuse(PuRow r, string why) => plan.Refused.Add(new PuRefusal(r.Status, r.Sig, r.Upstream, r.EditorId, why));

        // new records first: their ids, so links between them can move (a refused one drops out and the rest run again)
        var adds = x.Report.Rows.Where(r => r.Status == "missing").ToList();
        foreach (var r in adds.Where(r => r.New!.Depth != 1).ToList())
        {
            Refuse(r, "it sits inside a cell, worldspace or topic group: copy it by hand (houseCARL housecarl_forward from the update, then housecarl_apply)");
            adds.Remove(r);
        }
        foreach (var r in adds.Where(r => r.EditorId is { Length: > 0 } e && oursEdids.ContainsKey(e)).ToList())
        {
            Refuse(r, $"our copy already has the EditorID {r.EditorId} at {oursEdids[r.EditorId!].Local:X6}: is the map out of date?");
            adds.Remove(r);
        }
        var next = inPlace ? Math.Max(Math.Max(ours.NextId, oursOwn.Count > 0 ? oursOwn.Max() + 1 : 0), 0x800) : 0x800u;
        var limit = plan.Esl ? 0xFFFu : 0xFFFFFFu;
        List<(PuRow Row, PuWrite W)> built;
        while (true)
        {
            var newIds = new Dictionary<uint, uint>();
            var id = next;
            foreach (var r in adds.Where(r => r.Upstream.Length == 6)) newIds[r.New!.Local] = id++;
            var mover = new Mover(x.New, space, x.Map, newIds, oursOwn);
            built = [];
            var dropped = false;
            foreach (var r in adds)
            {
                var n = r.New!;
                uint formId;
                if (r.Upstream.Length == 6)
                {
                    var local = newIds[n.Local];
                    if (local > limit)
                    {
                        Refuse(r, $"the next free id {local:X6} is past the ESL range (FFF) of {(inPlace ? "our copy" : "the patch")}");
                        adds.Remove(r); dropped = true; break;
                    }
                    formId = space.NewIndex << 24 | local;
                }
                else
                {
                    var (to, why, _) = mover.Word(n.FormId, true);
                    if (why != null) { Refuse(r, why); adds.Remove(r); dropped = true; break; }
                    formId = to;
                }
                var w = new PuWrite { Status = "missing", Sig = r.Sig, Upstream = r.Upstream, EditorId = r.EditorId, Id = formId,
                    Flags = n.Flags & ~EspRecord.FlagCompressed, FormVersion = n.FormVersion, Version2 = n.Version2 };
                string? bad = null;
                foreach (var f in n.Fields)
                {
                    var (d, why, byValue, moved) = mover.Field(n.Sig, f);
                    if (d == null) { bad = why; break; }
                    w.Fields.Add(f with { Data = d });
                    w.Lines.Add($"{f.Name} = {Value(d)}{(moved.Count > 0 ? $" (links {string.Join(", ", moved)}{(byValue ? ", by value" : "")})" : "")}");
                }
                if (bad != null) { Refuse(r, bad); adds.Remove(r); dropped = true; break; }
                built.Add((r, w));
            }
            if (!dropped) break;
        }
        foreach (var (r, w) in built)
        {
            plan.Writes.Add(w);
            if (inPlace && r.Upstream.Length == 6) plan.MapRows.Add($"{r.New!.Local:X6},{w.Id & 0xFFFFFF:X6},{r.Sig},{r.EditorId}");
        }
        var final = new Dictionary<uint, uint>();
        foreach (var (r, w) in built.Where(b => b.Row.Upstream.Length == 6)) final[r.New!.Local] = w.Id & 0xFFFFFF;
        var m2 = new Mover(x.New, space, x.Map, final, oursOwn);

        foreach (var r in x.Report.Rows.Where(r => r.Status == "stale"))
        {
            var (n, mine) = (r.New!, r.Mine!);
            if (mine.Depth != 1) { Refuse(r, "it sits inside a cell, worldspace or topic group: update it by hand (houseCARL)"); continue; }
            var nf = n.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
            var mf = mine.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
            var seq = mine.Fields.Select(f => f.Name).SequenceEqual(r.Old!.Fields.Select(f => f.Name)) ? n.Fields.Select(f => f.Name).ToList()
                : mine.Fields.Select(f => f.Name).ToList();
            var w = new PuWrite { Status = "stale", Sig = r.Sig, Upstream = r.Upstream, EditorId = r.EditorId ?? mine.EditorId, Id = mine.FormId,
                Flags = (r.TakeFlags ? n.Flags : mine.Flags) & ~EspRecord.FlagCompressed, FormVersion = mine.FormVersion, Version2 = mine.Version2 };
            if (r.TakeFlags) w.Lines.Add($"record flags 0x{mine.Flags & ~EspRecord.FlagCompressed:X} -> 0x{w.Flags:X}");
            string? bad = null;
            var fromNew = 0;
            foreach (var name in seq)
            {
                if (r.Take.Contains(name))
                {
                    if (!nf.TryGetValue(name, out var f)) { w.Lines.Add($"{name} removed (was {Value(mf[name].Data)})"); continue; }
                    var (d, why, byValue, moved) = m2.Field(n.Sig, f);
                    if (d == null) { bad = why; break; }
                    fromNew++;
                    w.Fields.Add(f with { Data = d });
                    w.Lines.Add(mf.TryGetValue(name, out var had) ? $"{name}: {Value(had.Data)} -> {Value(d)}{Links(moved, byValue)}" : $"{name} added: {Value(d)}{Links(moved, byValue)}");
                }
                // a field the update kept and our copy does not have: our copy dropped it on purpose, it stays out
                else if (mf.TryGetValue(name, out var keep)) w.Fields.Add(keep);
            }
            if (bad != null) { Refuse(r, bad); continue; }
            foreach (var name in r.Take.Where(t => !seq.Contains(t) && mf.ContainsKey(t))) w.Lines.Add($"{name} removed (was {Value(mf[name].Data)})");
            if (n.FormVersion != mine.FormVersion && fromNew > 0)
            {
                // the new fields are in the update's layout: only a record that ends up the update's whole is safe in it
                var whole = w.Fields.Count == n.Fields.Count && w.Fields.Zip(n.Fields).All(p => p.First.Name == p.Second.Name &&
                    Same(p.First.Data, m2.Field(n.Sig, p.Second).Data ?? p.Second.Data));
                if (!whole) { Refuse(r, $"form versions differ (our copy {mine.FormVersion}, the update {n.FormVersion}) and the record would mix both"); continue; }
                w.FormVersion = n.FormVersion; w.Version2 = n.Version2;
                w.Lines.Add($"form version {mine.FormVersion} -> {n.FormVersion}");
            }
            plan.Writes.Add(w);
        }
        foreach (var w in plan.Writes) w.FormId = Id(plan.Masters, w.Id, inPlace ? ours.Name : outName);
        plan.Writes = plan.Writes.OrderBy(w => w.Status == "stale" ? 0 : 1).ThenBy(w => w.Sig, StringComparer.Ordinal).ThenBy(w => w.Id).ToList();
        foreach (var r in x.Report.Rows.Where(r => r.Status is "conflict" or "cut" or "removed"))
            Refuse(r, r.Why);
        if (plan.Writes.Count == 0) { plan.Notes.Add("nothing to write"); return plan; }
        plan.Bytes = inPlace ? InPlaceBytes(ours, plan) : PatchBytes(x, plan);
        return plan;
    }

    private static string Links(List<string> moved, bool byValue) =>
        moved.Count == 0 ? "" : $" (links {string.Join(", ", moved)}{(byValue ? ", by value" : "")})";

    /// <summary>"XXXXXX:Plugin.esp" in houseCARL's form.</summary>
    private static string Id(List<string> masters, uint formId, string own) =>
        $"{formId & 0xFFFFFF:X6}:{((int)(formId >> 24) < masters.Count ? masters[(int)(formId >> 24)] : own)}";

    /// <summary>A field's value in a few words: a quoted text, a 4-byte hex word, or its size.</summary>
    public static string Value(byte[] d)
    {
        if (d.Length >= 1 && d[^1] == 0 && d.Length > 1 && d[..^1].All(b => b >= 0x20 && b < 0x7F || b >= 0xA0))
        {
            var t = Encoding.GetEncoding(1252).GetString(d, 0, d.Length - 1);
            return "'" + (t.Length > 60 ? t[..57] + "..." : t) + "'";
        }
        if (d.Length == 4) return BinaryPrimitives.ReadUInt32LittleEndian(d).ToString("X8");
        return $"{d.Length} bytes {Convert.ToHexString(d.AsSpan(0, Math.Min(d.Length, 8)))}{(d.Length > 8 ? ".." : "")}";
    }

    private static byte[] Body(IEnumerable<PuField> fields)
    {
        using var ms = new MemoryStream();
        foreach (var f in fields) UdrPatchWriter.WriteSub(ms, f.Sig, f.Data);
        return ms.ToArray();
    }

    private static byte[] RecordBytes(PuWrite w) =>
        UdrPatchWriter.RecordBytes(EspRecords.Sig(w.Sig), w.Flags, w.Id, Body(w.Fields), w.FormVersion, w.Version2);

    /// <summary>The patch: a TES4 header mastering our copy's masters and our copy, then one top group per record type
    /// (in our copy's group order, then the update's) with the records by FormID.</summary>
    private static byte[] PatchBytes(Inputs x, PuPlan plan)
    {
        var order = x.Ours.TopGroups.Concat(x.New.TopGroups).Distinct().ToList();
        var bySig = plan.Writes.GroupBy(w => EspRecords.Sig(w.Sig)).OrderBy(g => order.IndexOf(g.Key) is var i && i < 0 ? int.MaxValue : i)
            .ThenBy(g => EspRecords.SigName(g.Key), StringComparer.Ordinal).ToList();
        var groups = bySig.Select(g => UdrPatchWriter.GroupBytes(g.Key, 0, g.OrderBy(w => w.Id).SelectMany(RecordBytes).ToArray())).ToList();
        var count = plan.Writes.Count + groups.Count;
        var nextId = plan.Writes.Where(w => w.Id >> 24 == (uint)plan.Masters.Count).Select(w => (w.Id & 0xFFFFFF) + 1).DefaultIfEmpty(0x800u).Max();
        using var hs = new MemoryStream();
        var hedr = new byte[12];
        BinaryPrimitives.WriteSingleLittleEndian(hedr, 1.71f);
        BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(4), (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(8), nextId);
        UdrPatchWriter.WriteSub(hs, Hedr, hedr);
        UdrPatchWriter.WriteSub(hs, S("CNAM"), UdrPatchWriter.ZString(UdrPatchWriter.Author));
        UdrPatchWriter.WriteSub(hs, S("SNAM"), UdrPatchWriter.ZString($"Concord plugin update: {plan.Writes.Count} record(s) of {x.Ours.Name} brought up to " +
                                                                       $"{Path.GetFileName(x.New.Path)}. Load it right after {x.Ours.Name}."));
        foreach (var m in plan.Masters)
        {
            UdrPatchWriter.WriteSub(hs, S("MAST"), UdrPatchWriter.ZString(m));
            UdrPatchWriter.WriteSub(hs, S("DATA"), new byte[8]);
        }
        using var ms = new MemoryStream();
        ms.Write(UdrPatchWriter.RecordBytes(EspRecords.Tes4, plan.Esl ? EspHeader.FlagLight : 0u, 0, hs.ToArray()));
        foreach (var g in groups) ms.Write(g);
        return ms.ToArray();
    }

    /// <summary>Our copy rewritten: every byte as it was except the replaced records (whole, uncompressed), the groups
    /// around them (sizes), new records at the end of their type's top group (a new top group at the end when there is
    /// none) and HEDR's count and next id.</summary>
    private static byte[] InPlaceBytes(PuPlugin ours, PuPlan plan)
    {
        var replace = plan.Writes.Where(w => w.Status == "stale").ToDictionary(w => w.Id);
        var added = plan.Writes.Where(w => w.Status == "missing").GroupBy(w => EspRecords.Sig(w.Sig)).ToDictionary(g => g.Key, g => g.OrderBy(w => w.Id).ToList());
        var b = ours.Bytes;
        byte[] Content(int pos, int end, uint? topLabel)
        {
            using var ms = new MemoryStream();
            while (pos + 24 <= end)
            {
                var sig = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos));
                var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 4));
                if (sig == EspRecords.Grup)
                {
                    var label = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
                    var type = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(pos + 12));
                    var inner = Content(pos + 24, pos + size, null);
                    var g = new byte[24 + inner.Length];
                    b.AsSpan(pos, 24).CopyTo(g);
                    BinaryPrimitives.WriteUInt32LittleEndian(g.AsSpan(4), (uint)g.Length);
                    inner.CopyTo(g, 24);
                    if (topLabel == null && type == 0 && added.Remove(label, out var mine))
                    {
                        g = [.. g, .. mine.SelectMany(RecordBytes)];
                        BinaryPrimitives.WriteUInt32LittleEndian(g.AsSpan(4), (uint)g.Length);
                    }
                    ms.Write(g);
                    pos += size;
                    continue;
                }
                var formId = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12));
                if (replace.TryGetValue(formId, out var w)) ms.Write(RecordBytes(w));
                else ms.Write(b.AsSpan(pos, 24 + size));
                pos += 24 + size;
            }
            return ms.ToArray();
        }
        var body = Content(24 + ours.HeaderSize, b.Length, null);
        var tail = added.OrderBy(a => EspRecords.SigName(a.Key), StringComparer.Ordinal)
            .Select(a => UdrPatchWriter.GroupBytes(a.Key, 0, a.Value.SelectMany(RecordBytes).ToArray())).SelectMany(g => g).ToArray();
        var head = b.AsSpan(0, 24 + ours.HeaderSize).ToArray();
        var all = (byte[])[.. head, .. body, .. tail];
        // HEDR: the count of records and groups as written, the next id past every own record
        var check = PuPlugin.Read(all, ours.Path);
        var own = check.OwnLocals;
        var next = Math.Max(ours.NextId, own.Count > 0 ? own.Max() + 1 : 0);
        if (ours.HedrAt >= 0)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(all.AsSpan(ours.HedrAt + 4), (uint)(check.Records.Count + check.GroupCount));
            BinaryPrimitives.WriteUInt32LittleEndian(all.AsSpan(ours.HedrAt + 8), next);
        }
        return all;
    }

    /// <summary>The read-back: the written bytes read again and held against the plan (masters, HEDR count, every written
    /// record field by field; in place: every other record of our copy unchanged, the ESL flag and the next id).</summary>
    public static (List<string> Problems, List<string> Passed) Verify(byte[] written, PuPlan plan)
    {
        var problems = new List<string>();
        var passed = new List<string>();
        PuPlugin p;
        try { p = PuPlugin.Read(written, plan.Output); }
        catch (InvalidDataException e) { return ([$"it does not read as a plugin: {e.Message}"], passed); }
        if (!p.Masters.SequenceEqual(plan.Masters, StringComparer.OrdinalIgnoreCase))
            problems.Add($"masters {string.Join(", ", p.Masters)}, planned {string.Join(", ", plan.Masters)}");
        else passed.Add($"masters ({p.Masters.Count}) as planned");
        if (p.HedrCount != (uint)(p.Records.Count + p.GroupCount)) problems.Add($"HEDR count {p.HedrCount}, the file holds {p.Records.Count + p.GroupCount}");
        else passed.Add($"HEDR count {p.HedrCount} = records + groups");
        if (p.Light != plan.Esl) problems.Add($"ESL flag {(p.Light ? "set" : "not set")}, planned {(plan.Esl ? "set" : "not set")}");
        var bad = 0;
        foreach (var w in plan.Writes)
        {
            if (!p.ByFormId.TryGetValue(w.Id, out var r)) { problems.Add($"{w.Sig} {w.FormId} is not in the file"); bad++; continue; }
            if (r.SigName != w.Sig || (r.Flags & ~EspRecord.FlagCompressed) != w.Flags || r.Fields.Count != w.Fields.Count ||
                r.Fields.Zip(w.Fields).Any(z => z.First.Name != z.Second.Name || !Same(z.First.Data, z.Second.Data)))
            { problems.Add($"{w.Sig} {w.FormId} does not read back as planned"); bad++; }
        }
        if (bad == 0) passed.Add($"{plan.Writes.Count} written record(s) read back field by field");
        if (plan.Mode == "in-place" && plan.OursFile is { } ours)
        {
            var touched = plan.Writes.Select(w => w.Id).ToHashSet();
            var changed = ours.Records.Where(r => !touched.Contains(r.FormId)).Count(r => !p.ByFormId.TryGetValue(r.FormId, out var q) ||
                q.Sig != r.Sig || (q.Flags & ~EspRecord.FlagCompressed) != (r.Flags & ~EspRecord.FlagCompressed) || q.Fields.Count != r.Fields.Count ||
                q.Fields.Zip(r.Fields).Any(z => z.First.Name != z.Second.Name || !Same(z.First.Data, z.Second.Data)));
            if (changed > 0) problems.Add($"{changed} record(s) the plan does not touch changed");
            else passed.Add($"the other {ours.Records.Count - touched.Count(t => ours.ByFormId.ContainsKey(t))} record(s) unchanged");
            if (p.Records.Count != ours.Records.Count + plan.Writes.Count(w => w.Status == "missing"))
                problems.Add($"{p.Records.Count} records, planned {ours.Records.Count + plan.Writes.Count(w => w.Status == "missing")}");
            var own = p.OwnLocals;
            if (own.Count > 0 && p.NextId <= own.Max()) problems.Add($"HEDR next id {p.NextId:X} is not past the last own record {own.Max():X6}");
        }
        else if (p.Records.Count != plan.Writes.Count) problems.Add($"{p.Records.Count} records in the patch, planned {plan.Writes.Count}");
        return (problems, passed);
    }

    public static string Summary(PuReport r) =>
        $"{Path.GetFileName(r.Ours)} against {Path.GetFileName(r.New)}{(r.Old != null ? $" (old {Path.GetFileName(r.Old)})" : "")}: " +
        (r.Old != null
            ? $"{r.Count("stale")} stale, {r.Count("missing")} missing, {r.Count("conflict")} conflict, {r.Count("cut")} cut and changed, {r.Count("removed")} removed upstream; " +
              $"{r.Current} current, {r.OurEdits} with our own edits only"
            : $"{r.Count("differs")} differ, {r.Count("absent")} not in our copy; {r.Current} the same (no old version: give --old to tell updates from our edits)");

    public static string Render(PuReport r, PuPlan? plan = null)
    {
        var sb = new StringBuilder($"# Plugin update - {Path.GetFileName(r.Ours)}\n\n");
        sb.AppendLine($"Our copy: {r.Ours} ({r.OursRecords:N0} records)  ").AppendLine($"Update: {r.New} ({r.NewRecords:N0})  ");
        if (r.Old != null) sb.AppendLine($"Old version: {r.Old} ({r.OldRecords:N0})  ");
        sb.AppendLine($"FormID map: {r.Map ?? "none (same ids)"}").AppendLine().AppendLine(Summary(r)).AppendLine();
        foreach (var n in r.Notes.Distinct()) sb.AppendLine("- NOTE: " + n);
        sb.AppendLine().AppendLine("| status | type | upstream | ours | EditorID | fields | why |\n|---|---|---|---|---|---|---|");
        foreach (var w in r.Rows)
            sb.AppendLine($"| {w.Status} | {w.Sig} | {w.Upstream} | {w.Ours} | {w.EditorId} | {string.Join(", ", w.Take.Count > 0 ? w.Take : w.Fields)} | {w.Why} |");
        if (plan != null)
        {
            sb.AppendLine().AppendLine($"## The write ({plan.Mode}: {plan.Output})").AppendLine();
            foreach (var l in PlanLines(plan)) sb.AppendLine(l);
        }
        return sb.ToString();
    }

    /// <summary>The diff of the write in plain words: each record, its fields old -> new, the refused ones and why.</summary>
    public static List<string> PlanLines(PuPlan p)
    {
        var l = new List<string>();
        foreach (var w in p.Writes)
        {
            l.Add($"{(w.Status == "stale" ? "UPDATE" : "ADD"),-6} {w.Sig} {w.FormId}{(w.EditorId is { Length: > 0 } e ? " " + e : "")} (upstream {w.Upstream})");
            foreach (var x in w.Lines.Take(w.Status == "stale" ? 20 : 6)) l.Add("         " + x);
            if (w.Lines.Count > (w.Status == "stale" ? 20 : 6)) l.Add($"         ... {w.Lines.Count - (w.Status == "stale" ? 20 : 6)} more field(s)");
        }
        foreach (var g in p.Refused.GroupBy(x => x.Status))
        {
            l.Add($"NOT WRITTEN ({g.Key}): {g.Count()}");
            foreach (var x in g.Take(15)) l.Add($"         {x.Sig} {x.Upstream}{(x.EditorId is { Length: > 0 } e ? " " + e : "")}: {x.Why}");
            if (g.Count() > 15) l.Add($"         ... {g.Count() - 15} more (the report lists every one)");
        }
        foreach (var r in p.MapRows) l.Add("map row added: " + r);
        foreach (var n in p.Notes) l.Add("note: " + n);
        return l;
    }

    public static JsonObject Json(PuReport r, PuPlan? plan) => new()
    {
        ["ours"] = r.Ours, ["new"] = r.New, ["old"] = r.Old, ["map"] = r.Map, ["summary"] = Summary(r),
        ["counts"] = new JsonObject
        {
            ["stale"] = r.Count("stale"), ["missing"] = r.Count("missing"), ["conflict"] = r.Count("conflict"), ["cut"] = r.Count("cut"),
            ["removed"] = r.Count("removed"), ["differs"] = r.Count("differs"), ["absent"] = r.Count("absent"), ["current"] = r.Current, ["ourEdits"] = r.OurEdits,
        },
        ["notes"] = new JsonArray(r.Notes.Distinct().Select(n => (JsonNode)n).ToArray()),
        ["rows"] = System.Text.Json.JsonSerializer.SerializeToNode(r.Rows, Util.Json.Options),
        ["write"] = plan == null ? null : System.Text.Json.JsonSerializer.SerializeToNode(plan, Util.Json.Options),
    };
}
