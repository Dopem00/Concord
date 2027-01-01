using System.Buffers.Binary;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

// "Put it back": the one patch plugin that is built from the player's answers (ClashDecisions, value "mine") each time.
//   ClashMerge     one record: the winner's version with a mod's lost fields put back
//   ClashPatch     all records: plan, preview, bytes, read-back, write, undo

// ---------------------------------------------------------------- the preview

/// <summary>One value the patch changes: what is used now and what will be used.</summary>
public sealed class ClashFixField
{
    public string Field { get; set; } = "";
    public string Label { get; set; } = "";
    public string Old { get; set; } = "";
    public string New { get; set; } = "";
    /// <summary>A list: the entries put back and those taken out again.</summary>
    public List<string>? Added { get; set; }
    public List<string>? Removed { get; set; }
    public string Mod { get; set; } = "";
    public string From { get; set; } = "";
}

/// <summary>One record in the patch.</summary>
public sealed class ClashFixRecord
{
    public string Id { get; set; } = "";
    public string FormId { get; set; } = "";
    public string Type { get; set; } = "";
    public string? EditorId { get; set; }
    public string? Name { get; set; }
    /// <summary>The plugin whose version is copied: everything not in Fields stays as it is there.</summary>
    public string Base { get; set; } = "";
    public List<ClashFixField> Fields { get; set; } = [];
    /// <summary>Lost values that are not put back, with the reason.</summary>
    public List<string> LeftOut { get; set; } = [];
}

/// <summary>A choice the patch does not carry out.</summary>
public sealed class ClashFixSkip
{
    public string Id { get; set; } = "";
    public string Mod { get; set; } = "";
    public string Record { get; set; } = "";
    public string Type { get; set; } = "";
    public string Why { get; set; } = "";
    /// <summary>The values changed since the choice was made: ask again.</summary>
    public bool Changed { get; set; }
}

/// <summary>state\record-clashes.fix.json: what "Put it back" would write.</summary>
public sealed class ClashFixPreview
{
    /// <summary>The counts, names, masters, notes, sha256 and the refusal, as for every patch Concord writes.</summary>
    public XfixWritePreview Patch { get; set; } = new();
    public List<ClashFixRecord> Records { get; set; } = [];
    public List<ClashFixSkip> Skipped { get; set; } = [];
    /// <summary>The patch in place that this one takes the place of (its id in History).</summary>
    public string? Replaces { get; set; }
    /// <summary>No choice is left: the patch in place is only taken out.</summary>
    public bool Remove { get; set; }
}

// ---------------------------------------------------------------- one record

/// <summary>Puts lost fields of a mod back into the winner's version of one record. It works on the bytes of the record itself;
/// ClashFields only says which parts to take.</summary>
internal sealed class ClashMerge
{
    /// <summary>A record that cannot be written, or a field that is left out, with the words for the player.</summary>
    internal sealed class RefusedException(string why) : Exception(why);

    internal sealed class Part
    {
        public required uint Sig;
        public required byte[] Data;
        public required int[] Fids;
        public required ulong[] Keys;

        public Part Copy() => new() { Sig = Sig, Data = [.. Data], Fids = Fids, Keys = [.. Keys] };
    }

    /// <summary>One item of a field (ClashItem) with its own bytes; Item is null for scripts and an empty list.</summary>
    internal sealed class Entry
    {
        public required string Field;
        public required List<Part> Parts;
        public ClashItem? Item;

        public Entry Copy() => new() { Field = Field, Parts = [.. Parts.Select(p => p.Copy())], Item = Item };
    }

    internal enum Kind { Whole, Words, List, State, Count }

    /// <summary>What was done to one field, for the preview and the read-back.</summary>
    internal sealed record Done(string Field, string Label, Kind Kind, ClashVersion From, string Mod)
    {
        public List<int> Words = [];
        public List<ClashItem> Added = [], Removed = [];
        /// <summary>A model's texture list or a counter: it follows another field and gets no line of its own.</summary>
        public bool Follows;
    }

    private const string OldForm = "the two plugins store it in different ways";

    /// <summary>Parts of one thing in several pieces; a mix of two mods' pieces would not fit together.</summary>
    private static readonly Dictionary<string, string> Together = new(StringComparer.Ordinal)
    {
        ["DEST"] = "damage stages", ["DSTD"] = "damage stages", ["DSTF"] = "damage stages", ["DMDL"] = "damage stages", ["DMDS"] = "damage stages",
        ["NPC_:TINI"] = "face tints", ["NPC_:TINC"] = "face tints", ["NPC_:TINV"] = "face tints", ["NPC_:TIAS"] = "face tints",
        ["NPC_:ATKD"] = "attack data", ["NPC_:ATKE"] = "attack data",
        ["XPRD"] = "patrol data", ["XPPA"] = "patrol data", ["PDTO"] = "patrol data", ["REFR:INAM"] = "patrol data", ["ACHR:INAM"] = "patrol data",
        ["XRMR"] = "linked rooms", ["XLRM"] = "linked rooms",
    };

    /// <summary>list -> its counter and the counter's size.</summary>
    private static readonly Dictionary<string, (string Field, int Size)> Counters = new(StringComparer.Ordinal)
    {
        ["KWDA"] = ("KSIZ", 4), ["CNTO"] = ("COCT", 4), ["SPLO"] = ("SPCT", 4), ["PRKR"] = ("PRKZ", 4), ["LVLO"] = ("LLCT", 1),
    };

    private static readonly Dictionary<string, string> ModelData = new(StringComparer.Ordinal)
    {
        ["MODL"] = "MODT", ["MOD2"] = "MO2T", ["MOD3"] = "MO3T", ["MOD4"] = "MO4T", ["MOD5"] = "MO5T",
    };

    private static readonly HashSet<string> FaceFields = ["PNAM", "HCLF", "NAM9", "NAMA", "QNAM", "FTST", "RNAM", "NAM7"];

    private readonly ClashIndex _index;
    private readonly ClashFields _fields;
    private readonly List<Entry> _work;
    private readonly HashSet<string> _claimed = new(StringComparer.Ordinal);

    public ClashVersion Now { get; }
    public EspRecord Record { get; }
    public List<Done> Changes { get; } = [];
    public List<string> LeftOut { get; } = [];
    public HashSet<uint> Touched { get; } = [];
    /// <summary>Fields with a FormID into a plugin that is not loaded: written as "none", as the game reads it.</summary>
    public HashSet<string> Nulled { get; } = new(StringComparer.Ordinal);
    public uint Flags { get; private set; }
    public uint FlagBits { get; private set; }
    public bool ChangesFace { get; private set; }

    public ClashMerge(ClashIndex index, ClashFields fields, ClashLink winner)
    {
        (_index, _fields) = (index, fields);
        Record = index.Read(winner) ?? throw new RefusedException($"{index.Plugins[winner.Plugin].Name} could not be read");
        if (Record.Deleted) throw new RefusedException("the later plugin deletes the record. Concord does not bring deleted records back");
        Now = fields.Read(winner.Plugin, Record.Sig, Record.Flags, Record.Body);
        _work = Cut(Now, Record);
        Flags = Record.Flags & ~(EspRecord.FlagCompressed | EspRecord.FlagDeleted);
        foreach (var e in _work)
            foreach (var p in e.Parts)
            {
                if (index.Plugins[winner.Plugin].Localized && XfixFieldLayout.Lstring(Record.Sig, p.Sig)) Touched.Add(p.Sig);
                for (var i = 0; i < p.Fids.Length; i++)
                    if (p.Keys[i] == XfixLoadOrder.None && Word(p.Data, p.Fids[i]) != 0) Nulled.Add(e.Field);
            }
    }

    private static uint Word(byte[] d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at));
    private static bool IsPacked(string type, string field) => field == "KWDA" || type == "OTFT" && field == "INAM";

    // ---------------------------------------------------------------- cutting

    /// <summary>The record's own bytes, cut at the same places as ClashFields cuts it.</summary>
    private List<Entry> Cut(ClashVersion v, EspRecord record)
    {
        var list = new List<Entry>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        Entry? open = null;
        ClashItem Next(string field)
        {
            var n = seen.GetValueOrDefault(field);
            seen[field] = n + 1;
            return n < v[field].Count ? v[field][n] : throw new RefusedException($"its {ClashFields.Label(v.Type, field)} could not be read in full");
        }
        foreach (var (sig, memory) in record.Subs())
        {
            var field = EspRecords.SigName(sig);
            var d = memory.ToArray();
            var fids = XfixFieldLayout.Fids(record.Sig, sig, d)
                       ?? throw new RefusedException($"Concord does not know every part of it yet ({field} in {_index.Plugins[v.Plugin].Name})");
            var part = new Part { Sig = sig, Data = d, Fids = fids, Keys = [.. fids.Select(o => _index.Resolve(v.Plugin, Word(d, o)))] };
            if (field == "VMAD")
            {
                list.Add(new Entry { Field = field, Parts = [part] });
                open = null;
            }
            else if (ClashFields.IsText(v.Type, field))
            {
                if (_index.Plugins[v.Plugin].Localized && XfixFieldLayout.Lstring(record.Sig, sig))
                    part.Data = TextOf(_index, v.Plugin, d.Length >= 4 ? Word(d, 0) : 0)
                                ?? throw new RefusedException($"a text of {_index.Plugins[v.Plugin].Name} is not in its text files");
                list.Add(new Entry { Field = field, Parts = [part], Item = Next(field) });
                open = null;
            }
            else if (open != null && Joins(open.Field, field)) open.Parts.Add(part);
            else if (IsPacked(v.Type, field))
            {
                if (d.Length == 0) list.Add(new Entry { Field = field, Parts = [part] });
                for (var i = 0; i < fids.Length; i++)
                    list.Add(new Entry
                    {
                        Field = field, Item = Next(field), Parts = [new Part { Sig = sig, Data = d[(4 * i)..(4 * i + 4)], Fids = [0], Keys = [part.Keys[i]] }],
                    });
                open = null;
            }
            else list.Add(open = new Entry { Field = field, Parts = [part], Item = Next(field) });
        }
        return list;
    }

    private static bool Joins(string open, string field) => field switch
    {
        "COED" => open is "LVLO" or "CNTO",
        "EFIT" or "CTDA" => open == "EFID",
        "CIS1" or "CIS2" => open is "EFID" or "CTDA",
        _ => false,
    };

    /// <summary>A localized plugin's text as a plugin that is not localized stores it; null: no text file has it.</summary>
    internal static byte[]? TextOf(ClashIndex index, int plugin, uint id)
    {
        if (index.Text(plugin, id) is not { } text) return null;
        var bytes = UdrPatchWriter.ZString(text);
        return ClashFields.Decode(bytes) == text ? bytes : [.. Encoding.UTF8.GetBytes(text), 0];
    }

    /// <summary>The fields to write: the packed lists put together again.</summary>
    public List<XfixPatchWriter.Field> Fields()
    {
        var fields = new List<XfixPatchWriter.Field>();
        for (var i = 0; i < _work.Count;)
        {
            var end = i + 1;
            if (IsPacked(Now.Type, _work[i].Field))
                while (end < _work.Count && _work[end].Field == _work[i].Field) end++;
            if (end == i + 1)
                foreach (var p in _work[i].Parts) fields.Add(new XfixPatchWriter.Field(p.Sig, p.Data, p.Fids) { Keys = p.Keys });
            else
            {
                var parts = _work[i..end].SelectMany(e => e.Parts).Where(p => p.Data.Length > 0).ToList();
                fields.Add(new XfixPatchWriter.Field(parts[0].Sig, [.. parts.SelectMany(p => p.Data)], [.. parts.Select((_, n) => 4 * n)]) { Keys = [.. parts.Select(p => p.Keys[0])] });
            }
            i = end;
        }
        return fields;
    }

    // ---------------------------------------------------------------- one mod's choice

    /// <summary>Puts the lost fields of one mod back. True when at least one was.</summary>
    /// <param name="row">The record's row as it is judged now (ClashRules.TryOne).</param>
    public bool PutBack(ClashRow row, ClashLink mine, ClashLink? before, string mod)
    {
        var record = _index.Read(mine) ?? throw new RefusedException($"{_index.Plugins[mine.Plugin].Name} could not be read");
        if (record.Deleted) throw new RefusedException("your mod deletes the record. Concord does not write deleted records");
        var b = before is { } link ? _fields.Read(link) ?? throw new RefusedException($"{_index.Plugins[link.Plugin].Name} could not be read") : null;
        var m = _fields.Read(mine.Plugin, record.Sig, record.Flags, record.Body);
        List<Entry>? entries = null;
        var done = false;
        var left = new List<(string Label, string Why)>();
        foreach (var group in row.Fields.Where(f => f.Rule != 1).GroupBy(f => ClashFields.BaseField(f.Field)))
        {
            var field = group.Key;
            if (ClashFields.IsEditorData(row.Type, field)) continue;
            // a field in several word groups is one field here
            var label = group.First().Label;
            try
            {
                if (field == "VMAD") throw new RefusedException("Concord does not merge scripts yet");
                if (Together.TryGetValue(field, out var thing) || Together.TryGetValue(row.Type + ":" + field, out thing))
                    throw new RefusedException($"Concord does not merge {thing} yet");
                if (_claimed.Contains(field)) throw new RefusedException("you chose another mod's value for this one later");
                if (field == ClashFields.StateField)
                {
                    done |= Shown(m, mod, label);
                    continue;
                }
                entries ??= Cut(m, record);
                done |= One(field, label, new Sources(m, b, entries, record.FormVersion, mod));
            }
            catch (RefusedException e) { left.Add((label, e.Message)); }
        }
        LeftOut.AddRange(left.GroupBy(x => x.Why, x => x.Label).Select(g => $"{string.Join(", ", g.Distinct())}: {g.Key}."));
        return done;
    }

    private sealed record Sources(ClashVersion Mine, ClashVersion? Before, List<Entry> Entries, ushort FormVersion, string Mod);

    /// <summary>Shown or hidden: the "initially disabled" mark.</summary>
    private bool Shown(ClashVersion mine, string mod, string label)
    {
        const uint bit = EspRecord.FlagInitiallyDisabled;
        if (((mine.Flags ^ Flags) & bit) == 0) return false;
        Flags = Flags & ~bit | mine.Flags & bit;
        FlagBits |= bit;
        Touched.Add(XfixPatchWriter.FlagsToken);
        _claimed.Add(ClashFields.StateField);
        Changes.Add(new Done(ClashFields.StateField, label, Kind.State, mine, mod));
        return true;
    }

    private bool One(string field, string label, Sources s)
    {
        IReadOnlyList<ClashItem> mine = s.Mine[field], before = s.Before?[field] ?? [], now = Now[field];
        var single = mine.Count <= 1 && before.Count <= 1 && now.Count <= 1;
        var isList = !single || IsPacked(Now.Type, field) || ClashFields.IsEntryList(Now.Type, field) &&
            (mine.Count + before.Count + now.Count < 3 || KeyOf(field, s.Mine.Plugin, mine[0]) != KeyOf(field, Now.Plugin, now[0]));
        var done = new Done(field, label, isList ? Kind.List : Kind.Whole, s.Mine, s.Mod);
        if (isList)
        {
            if (!Merge(done, s)) return false;
        }
        else
        {
            var changed = s.Before == null || before.Count != mine.Count ? [ClashFields.Whole]
                : mine.Count == 0 ? [] : _fields.Diff(s.Mine.Plugin, mine[0], s.Before.Plugin, before[0]);
            var lost = now.Count != mine.Count ? [ClashFields.Whole] : mine.Count == 0 ? [] : _fields.Diff(s.Mine.Plugin, mine[0], Now.Plugin, now[0]);
            if (changed.Count == 0 || lost.Count == 0) return false;
            // values that only mean something together: a place, a door's other side, a box, a body's pose, a colour
            var place = Now.Type is "REFR" or "ACHR" && field is "DATA" or "XTEL" or "XPRM" or "XMBO" or "XRGD" || Now.Type == "NPC_" && field == "QNAM";
            if (changed.Contains(ClashFields.Whole) || lost.Contains(ClashFields.Whole) || place || mine[0].Data.Length <= 4) Replace(field, s);
            else
            {
                done = done with { Kind = Kind.Words };
                done.Words = [.. changed.Intersect(lost)];
                if (done.Words.Count == 0 || !CopyWords(done, s)) return false;
            }
        }
        _claimed.Add(field);
        Changes.Add(done);
        // the texture list of a model file goes with the model
        if (ModelData.TryGetValue(field, out var data) && !(field == "MODL" && Now.Type == "ARMO") && !_fields.SameField(s.Mine, Now, data))
        {
            Replace(data, s);
            _claimed.Add(data);
            Changes.Add(new Done(data, ClashFields.Label(Now.Type, data), Kind.Whole, s.Mine, s.Mod) { Follows = true });
        }
        if (Counters.TryGetValue(field, out var counter)) Count(field, counter.Field, counter.Size, s);
        if (Now.Type == "NPC_" && FaceFields.Contains(field)) ChangesFace = true;
        return true;
    }

    private void Touch(IEnumerable<Part> parts)
    {
        foreach (var p in parts) Touched.Add(p.Sig);
    }

    /// <summary>A copy of an entry of the mod, with every FormID in it known.</summary>
    private static Entry Taken(Entry e)
    {
        foreach (var p in e.Parts)
            for (var i = 0; i < p.Fids.Length; i++)
                if (p.Keys[i] == XfixLoadOrder.None && Word(p.Data, p.Fids[i]) != 0)
                    throw new RefusedException("it points into a plugin that is not in your list");
        return e.Copy();
    }

    // ---------------------------------------------------------------- a value as a whole

    private void Replace(string field, Sources s)
    {
        var mine = s.Entries.Where(e => e.Field == field).Select(Taken).ToList();
        var now = _work.Where(e => e.Field == field).ToList();
        if (mine.Count > 0 && Record.FormVersion != s.FormVersion && now.Count > 0 && now.Sum(Size) != mine.Sum(Size) && now[0].Item?.Text == null &&
            Record.Sig == EspRecords.Sig("WEAP") && field == "CRDT")
            throw new RefusedException(OldForm);
        // BODT and BOD2 are the old and the new form of one field
        if (field is "BODT" or "BOD2" && mine.Count != now.Count) throw new RefusedException(OldForm);
        var at = now.Count > 0 ? _work.IndexOf(now[0]) : PlaceOf(field, s.Entries);
        foreach (var e in now) _work.Remove(e);
        _work.InsertRange(at, mine);
        Touch(now.Concat(mine).SelectMany(e => e.Parts));
    }

    private static int Size(Entry e) => e.Parts.Sum(p => p.Data.Length);

    /// <summary>Where a field goes that the winner does not have: after the field it follows in the mod's own record.</summary>
    private int PlaceOf(string field, List<Entry> like)
    {
        var at = like.FindIndex(e => e.Field == field);
        for (var i = at - 1; i >= 0; i--)
            if (_work.FindLastIndex(e => e.Field == like[i].Field) is >= 0 and var after) return after + 1;
        for (var i = at + 1; i < like.Count && at >= 0; i++)
            if (_work.FindIndex(e => e.Field == like[i].Field) is >= 0 and var next) return next;
        return _work.Count;
    }

    // ---------------------------------------------------------------- a value word by word

    /// <summary>How big the separate values inside a 4-byte word are: 4 for the word itself, 0 for a word of yes/no marks.</summary>
    private static int UnitOf(string type, string field, int offset) => (type, field) switch
    {
        ("NPC_", "ACBS") => offset < 4 ? 0 : 2,
        ("NPC_", "AIDT") => offset < 8 ? 1 : 4,
        ("NPC_", "DNAM") => offset < 36 ? 1 : offset < 44 ? 2 : 4,
        ("BOOK", "DATA") => offset < 4 ? 1 : 4,
        ("ARMO", "BOD2" or "BODT") => offset < 4 ? 0 : 4,
        _ => 4,
    };

    private const byte LevelIsFactor = 0x80;

    /// <summary>An NPC's level is a fixed level or a factor of the player's level, as one of the marks says. The mod changed the
    /// level or that mark, and the version used now has another one: the two go together, or level 14 is read as 0.014.</summary>
    private static bool LevelLost(byte[] mine, byte[] before, byte[] now)
    {
        bool Same(byte[] a, byte[] b) => a[8] == b[8] && a[9] == b[9] && ((a[0] ^ b[0]) & LevelIsFactor) == 0;
        return before.Length >= 10 && !Same(mine, before) && !Same(mine, now);
    }

    /// <summary>Copies what the mod changed. False when the version used now has all of it: a word can differ by a part the mod
    /// did not change.</summary>
    private bool CopyWords(Done done, Sources s)
    {
        var field = done.Field;
        var into = _work.First(e => e.Field == field);
        var from = Taken(s.Entries.First(e => e.Field == field));
        var result = into.Copy();
        var before = s.Before![field][0].Data;
        if (result.Parts.Count != from.Parts.Count || result.Parts.Zip(from.Parts).Any(x => x.First.Sig != x.Second.Sig || x.First.Data.Length != x.Second.Data.Length))
            throw new RefusedException("the two plugins build it from different parts");
        var start = 0;
        for (var n = 0; n < result.Parts.Count; n++)
        {
            Part r = result.Parts[n], m = from.Parts[n];
            var level = Now.Type == "NPC_" && field == "ACBS" && r.Data.Length >= 10 && LevelLost(m.Data, before, r.Data);
            if (level) done.Words = [.. done.Words.Union([0, 8]).Order()];
            var words = done.Words.Where(o => o >= start && o < start + r.Data.Length).Select(o => o - start).ToList();
            foreach (var o in words)
            {
                var unit = m.Fids.Contains(o) || r.Fids.Contains(o) ? 4 : UnitOf(Now.Type, field, o + start);
                for (var i = o; i < o + 4 && i < r.Data.Length; i++)
                {
                    var first = unit == 0 ? i : o + (i - o) / unit * unit;
                    var length = Math.Min(unit, r.Data.Length - first);
                    if (unit == 0)
                    {
                        var changed = m.Data[i] ^ before[start + i];
                        r.Data[i] = (byte)(r.Data[i] & ~changed | m.Data[i] & changed);
                    }
                    else if (unit == 4 || !m.Data.AsSpan(first, length).SequenceEqual(before.AsSpan(start + first, length))) r.Data[i] = m.Data[i];
                }
                if (level && o == 0) r.Data[0] = (byte)(r.Data[0] & ~LevelIsFactor | m.Data[0] & LevelIsFactor);
                if (level && o == 8) m.Data.AsSpan(8, 2).CopyTo(r.Data.AsSpan(8));
                var size = Math.Min(4, r.Data.Length - o);
                if (unit != 4 && r.Data.AsSpan(o, size).SequenceEqual(into.Parts[n].Data.AsSpan(o, size))) done.Words.Remove(o + start);
            }
            words.RemoveAll(o => !done.Words.Contains(o + start));
            if (words.Count > 0)
            {
                // the new bytes decide where the FormIDs are (a book that teaches a skill or a spell)
                var fids = XfixFieldLayout.Fids(Record.Sig, r.Sig, r.Data) ?? throw new RefusedException("the two values do not fit together");
                var keys = new ulong[fids.Length];
                for (var i = 0; i < fids.Length; i++)
                {
                    var source = words.Contains(fids[i]) ? m : r;
                    var k = Array.IndexOf(source.Fids, fids[i]);
                    keys[i] = k >= 0 ? source.Keys[k] : throw new RefusedException("the two values do not fit together");
                }
                if (r.Fids.Any(o => !words.Contains(o) && !fids.Contains(o))) throw new RefusedException("the two values do not fit together");
                (r.Fids, r.Keys) = (fids, keys);
                Touched.Add(r.Sig);
            }
            start += r.Data.Length;
        }
        if (done.Words.Count == 0) return false;
        _work[_work.IndexOf(into)] = result;
        return true;
    }

    // ---------------------------------------------------------------- a list

    /// <summary>What an entry is about: its item, perk, faction, effect or link keyword.</summary>
    private ulong? KeyOf(string field, int plugin, ClashItem item)
    {
        var at = field == "LVLO" ? 4 : 0;
        if (item.Data.Length < at + 4 || field == "XLKR" && item.Data.Length < 8) return null;
        return _index.Resolve(plugin, Word(item.Data, at));
    }

    /// <summary>The list used now, with what the mod added and without what it took out; everything else stays.</summary>
    private bool Merge(Done done, Sources s)
    {
        var field = done.Field;
        IReadOnlyList<ClashItem> mine = s.Mine[field], before = s.Before?[field] ?? [], now = Now[field];
        var beforePlugin = s.Before?.Plugin ?? -1;
        int CountOf(IReadOnlyList<ClashItem> list, int plugin, ClashItem x, int from) => list.Count(i => _fields.Same(from, x, plugin, i));

        var seen = new List<(int Plugin, ClashItem Item)>();
        var remove = new List<ClashItem>();
        var add = new List<ClashItem>();
        foreach (var (plugin, item) in mine.Select(i => (s.Mine.Plugin, i)).Concat(before.Select(i => (beforePlugin, i))))
        {
            if (seen.Any(x => _fields.Same(x.Plugin, x.Item, plugin, item))) continue;
            seen.Add((plugin, item));
            int m = CountOf(mine, s.Mine.Plugin, item, plugin), b = CountOf(before, beforePlugin, item, plugin), n = CountOf(now, Now.Plugin, item, plugin);
            var change = m > b ? Math.Max(0, Math.Min(m, n + m - b) - n) : n > m ? Math.Max(m, n + m - b) - n : 0;
            if (change > 0) add.AddRange(mine.Where(i => _fields.Same(plugin, item, s.Mine.Plugin, i)).TakeLast(change));
            if (change < 0) remove.AddRange(now.Where(i => _fields.Same(plugin, item, Now.Plugin, i)).TakeLast(-change));
        }
        add = [.. mine.Where(i => add.Any(a => ReferenceEquals(a, i)))];

        // both mods changed the same entry (a perk's rank, how many of an item): the mod's one takes its place
        if (field is "PRKR" or "CNTO" or "XLKR" or "LVLO" or "EFID" || field == "SNAM" && Now.Type == "NPC_")
            foreach (var a in add)
            {
                if (KeyOf(field, s.Mine.Plugin, a) is not { } key) continue;
                if (field is "LVLO" or "EFID" && !before.Any(i => KeyOf(field, beforePlugin, i) == key && CountOf(mine, s.Mine.Plugin, i, beforePlugin) == 0)) continue;
                var other = now.FirstOrDefault(i => KeyOf(field, Now.Plugin, i) == key && !remove.Any(r => ReferenceEquals(r, i)) &&
                    CountOf(mine, s.Mine.Plugin, i, Now.Plugin) == 0 && CountOf(before, beforePlugin, i, Now.Plugin) == 0);
                if (other != null) remove.Add(other);
            }
        if (add.Count + remove.Count == 0) return false;
        if (field == "LVLO" && now.Count - remove.Count + add.Count > 255) throw new RefusedException("the list would have more than 255 entries, more than the game reads");

        var own = s.Entries.Where(e => e.Field == field).ToList();
        var taken = add.Select(i => (Mine: own.First(e => ReferenceEquals(e.Item, i)), Copy: (Entry?)null)).Select(x => (x.Mine, Copy: Taken(x.Mine))).ToList();
        var home = _work.FindIndex(e => e.Field == field);
        if (home < 0) home = PlaceOf(field, s.Entries);
        var gone = _work.Where(e => e.Field == field && remove.Any(r => ReferenceEquals(r, e.Item))).ToList();
        foreach (var e in gone) _work.Remove(e);
        foreach (var (entry, copy) in taken) _work.Insert(PlaceIn(field, entry, own, s.Mine.Plugin, home), copy);
        Touch(gone.Concat(taken.Select(t => t.Copy)).SelectMany(e => e.Parts));
        (done.Added, done.Removed) = (add, remove);
        return true;
    }

    /// <summary>The place of an entry put back: by level in a leveled list, else after the entry it followed in the mod's list
    /// (the order counts for AI packages).</summary>
    private int PlaceIn(string field, Entry entry, List<Entry> own, int plugin, int home)
    {
        if (field == "LVLO")
        {
            static ushort Level(Entry e) => BinaryPrimitives.ReadUInt16LittleEndian(e.Parts[0].Data);
            var after = _work.FindLastIndex(e => e.Field == field && Level(e) <= Level(entry));
            return after >= 0 ? after + 1 : home;
        }
        for (var i = own.IndexOf(entry) - 1; i >= 0; i--)
        {
            var at = _work.FindLastIndex(e => e.Field == field && e.Item != null && own[i].Item != null &&
                (ReferenceEquals(e.Item, own[i].Item) || _fields.Same(plugin, own[i].Item!, Now.Plugin, e.Item) && Now[field].Any(n => ReferenceEquals(n, e.Item))));
            if (at >= 0) return at + 1;
        }
        return home;
    }

    /// <summary>The number of entries, which the game reads before the list.</summary>
    private void Count(string list, string field, int size, Sources s)
    {
        var count = _work.Count(e => e.Field == list && e.Item != null);
        var have = _work.FirstOrDefault(e => e.Field == field);
        Touched.Add(EspRecords.Sig(field));
        if (count == 0)
        {
            _work.RemoveAll(e => e.Field == list);
            if (have != null) _work.Remove(have);
        }
        else
        {
            var data = BitConverter.GetBytes((uint)count)[..size];
            if (have != null) have.Parts[0].Data = data;
            else
                _work.Insert(_work.FindIndex(e => e.Field == list), new Entry
                {
                    Field = field, Parts = [new Part { Sig = EspRecords.Sig(field), Data = data, Fids = [], Keys = [] }],
                });
        }
        _claimed.Add(field);
        Changes.Add(new Done(field, field, Kind.Count, s.Mine, s.Mod) { Follows = true, Words = [count] });
    }
}

// ---------------------------------------------------------------- the patch

/// <summary>The patch as it would be written, with all that is needed to check it.</summary>
public sealed class ClashPatchPlan
{
    internal readonly XfixPatchPlan Patch = new() { Port = ClashPatch.Port, Title = ClashPatch.Title, Esl = true };
    internal readonly Dictionary<ulong, ClashMerge> Merges = [];
    public List<ClashFixRecord> Records { get; } = [];
    public List<ClashFixSkip> Skipped { get; } = [];
    public List<string> Notes { get; } = [];
    public byte[] Bytes => Patch.Bytes;
    public IReadOnlyList<string> Masters => Patch.Masters;
    /// <summary>Why nothing can be written, null when it can.</summary>
    public string? Refusal { get; internal set; }
}

/// <summary>Builds "Concord - Record Choices Patch" from the choices: for each record the version of the last normal plugin,
/// with only the chosen mod's lost fields put back. No other plugin is changed. The patch is made anew from all choices each
/// time, so a choice taken back leaves nothing behind.</summary>
public static class ClashPatch
{
    public const string Port = "clashes", Title = "Record choices";
    public static readonly string PatchName = XfixWrite.PatchBase(Port);

    public static string PreviewFile(string stateDir) => Path.Combine(stateDir, "record-clashes.fix.json");

    /// <summary>The ids of the answers a written patch was made from: state\record-clashes.patches\&lt;id&gt;.json.</summary>
    public static string AnswersFile(string stateDir, string id) => Path.Combine(stateDir, "record-clashes.patches", id + ".json");

    /// <summary>What is left to do after a written patch is turned on, a program to run again for example.</summary>
    public static string NotesFile(string stateDir, string id) => Path.Combine(stateDir, "record-clashes.patches", id + ".notes.json");

    /// <summary>Is this Concord's own patch? Leave it out of the list the index is opened with: an answer is judged by what the
    /// other plugins say, and the file must be free to be replaced. The land patch too: it holds copies of what was chosen here.</summary>
    public static bool IsOurs(string plugin) => plugin.StartsWith(PatchName, StringComparison.OrdinalIgnoreCase) || LandBack.IsOurs(plugin);

    /// <summary>The program that makes a generated plugin, to be run again after the patch.</summary>
    internal static string? ToolOf(string plugin) =>
        plugin.StartsWith("xLODGen", StringComparison.OrdinalIgnoreCase) ? "xLODGen" : plugin.ToLowerInvariant() switch
        {
            "requiem for the indifferent.esp" => "the Reqtificator",
            "pgpatcher.esp" or "pg_1.esp" => "PGPatcher",
            "dyndolod.esm" or "dyndolod.esp" or "occlusion.esp" => "DynDOLOD",
            "synthesis.esp" => "Synthesis",
            "tes5lod.esp" => "TES5LODGen",
            _ => null,
        };

    // ---------------------------------------------------------------- building

    public static ClashPatchPlan Build(ClashIndex index, ModGroups groups, ClashDecisions decisions, Action<string>? say = null)
    {
        var plan = new ClashPatchPlan();
        var lo = index.LoadOrder;
        var fields = new ClashFields(index);
        var rules = new ClashRules(index, groups);
        var tools = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var drafts = new List<XfixPatchWriter.Draft>();
        void Skip(Choice c, string why, bool changed = false) => plan.Skipped.Add(new ClashFixSkip
        {
            Id = c.Id, Mod = c.Mod, Record = c.Record, Type = c.Type, Why = why, Changed = changed,
        });
        void Rerun(ClashLink link)
        {
            var name = index.Plugins[link.Plugin].Name;
            if (ToolOf(name) is not { } tool) throw new ClashMerge.RefusedException($"{name} is made by a program Concord does not know");
            if (!tools.TryGetValue(tool, out var made)) tools[tool] = made = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            made.Add(name);
        }

        var wanted = decisions.Items.Where(i => i.Value == ClashDecisions.Mine).Select((i, n) => Choice.Of(i, n)).OfType<Choice>().ToList();
        say?.Invoke($"{wanted.Count:N0} choice(s) to put back");
        foreach (var record in wanted.GroupBy(c => c.Record, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            // the choice made last goes first: where two choices want the same value, it counts
            var asked = record.OrderByDescending(c => c.Order).ToList();
            if (ChainOf(index, record.Key) is not { } chain)
            {
                foreach (var c in asked) Skip(c, "It is not changed by two plugins in your list any more.", true);
                continue;
            }
            var end = chain.Links.Length - 1;
            while (end > 0 && XfixCommon.IsGenerated(index.Plugins[chain.Links[end].Plugin].Name)) end--;
            ClashMerge? merge = null;
            var any = false;
            foreach (var c in asked)
            {
                var at = Array.FindLastIndex(chain.Links, l => index.Plugins[l.Plugin].Mod.Equals(c.Mod, StringComparison.OrdinalIgnoreCase));
                if (at < 0) { Skip(c, $"{c.Mod} does not have this record in your list now.", true); continue; }
                if (!rules.TryOne(chain, at, out var row)) { Skip(c, "One of its plugins could not be read."); continue; }
                if (row == null) { Skip(c, "Your mod's values are already in the game.", true); continue; }
                // not the card: rule 14, left out here, can put a record that lost to two plugins on the other one's card
                if (row.Fingerprint != c.Fingerprint || !row.Fields.Any(f => f.By.Equals(c.Later, StringComparison.OrdinalIgnoreCase)))
                {
                    Skip(c, "Changed since you decided. Look at it again.", true);
                    continue;
                }
                if (ClashReport.CannotFix(row) is { } cannot) { Skip(c, cannot); continue; }
                try
                {
                    merge ??= new ClashMerge(index, fields, chain.Links[end]);
                    for (var i = end + 1; i < chain.Links.Length; i++) Rerun(chain.Links[i]);
                    var from = row.BeforeFrom == null ? (ClashLink?)null
                        : chain.Links.First(l => index.Plugins[l.Plugin].Name.Equals(row.BeforeFrom, StringComparison.OrdinalIgnoreCase));
                    var left = merge.LeftOut.Count;
                    if (merge.PutBack(row, chain.Links[at], from, c.Mod)) any = true;
                    else
                    {
                        Skip(c, merge.LeftOut.Count > left ? string.Join(" ", merge.LeftOut.Skip(left))
                            : "All that your mod changed there is already in the game.");
                        merge.LeftOut.RemoveRange(left, merge.LeftOut.Count - left);
                    }
                }
                catch (ClashMerge.RefusedException e) { Skip(c, Sentence(e.Message)); }
            }
            if (!any) continue;
            try { drafts.Add(DraftOf(index, chain, merge!, Rerun)); }
            catch (ClashMerge.RefusedException e)
            {
                foreach (var c in asked.Where(c => plan.Skipped.All(s => s.Id != c.Id))) Skip(c, Sentence(e.Message));
                continue;
            }
            plan.Merges[chain.Key] = merge!;
        }

        var patch = plan.Patch;
        patch.PlannedEdits = drafts.Sum(d => d.Edits.Count);
        XfixPatchWriter.Finish(lo, patch, drafts, "Put it back", say, (p, id) => ClashMerge.TextOf(index, p, id), skip: XfixCommon.MakesGround);
        foreach (var s in patch.Skipped)
        {
            foreach (var c in wanted.Where(c => c.Record.Equals(index.Id(s.Record), StringComparison.OrdinalIgnoreCase) && plan.Skipped.All(x => x.Id != c.Id))) Skip(c, Sentence(s.Why));
            plan.Merges.Remove(s.Record);
        }
        if (patch.Masters.Count > UdrPatchWriter.MaxMasters)
        {
            plan.Refusal = $"the patch would need {patch.Masters.Count} other plugins, and a plugin can name {UdrPatchWriter.MaxMasters} at most. Take some choices back";
            plan.Merges.Clear();
            return plan;
        }
        if (patch.Bytes.Length == 0)
        {
            plan.Refusal = wanted.Count == 0 ? "you have not chosen anything to put back" : "none of your choices can be written now";
            return plan;
        }

        plan.Notes.AddRange(patch.Notes);
        foreach (var (tool, made) in tools)
            plan.Notes.Add($"Put the patch before {string.Join(", ", made)} in MO2, then run {tool} again. Until then the game does not use these values.");
        if (tools.Count == 0) plan.Notes.Add("Turn the patch on in MO2 and keep it after every plugin named here.");
        if (plan.Merges.Values.Any(m => m.ChangesFace))
            plan.Notes.Add("The patch changes how a person looks. If their face is dark or grey in the game, move the mod whose look you kept further down in MO2's left list, so its face files are used too.");
        var written = new ReadBack(index, patch.Bytes);
        foreach (var r in patch.Records) plan.Records.Add(Describe(index, written, r, plan.Merges[r.Record]));
        if (Check(written, plan) is { Count: > 0 } problems)
            plan.Refusal = "the finished patch does not pass Concord's own check: " + string.Join("; ", problems.Take(3));
        return plan;
    }

    /// <summary>An answer "mine", its id taken apart: "mod|record|later plugin". Order: the later answer has the higher one.</summary>
    private sealed record Choice(string Id, string Mod, string Record, string Later, string Type, string Fingerprint, int Order)
    {
        public static Choice? Of(ClashDecisionItem i, int order) =>
            i.Id.Split('|') is [var mod, var record, var later] ? new Choice(i.Id, mod, record, later, i.Card.Split('|') is [_, _, _, var type] ? type : "", i.Now, order) : null;
    }

    private static string Sentence(string s) => char.ToUpperInvariant(s[0]) + s[1..] + (s.EndsWith('.') ? "" : ".");

    /// <summary>The plugins with a record, without Concord's own patch: a choice is judged by what the other plugins say.</summary>
    internal static ClashChain? ChainOf(ClashIndex index, string id)
    {
        var colon = id.IndexOf(':');
        if (colon < 0 || !uint.TryParse(id.AsSpan(0, colon), System.Globalization.NumberStyles.HexNumber, null, out var number)) return null;
        var maker = index.LoadOrder.IndexOf(id[(colon + 1)..]);
        if (maker < 0 || index.Chains.Find(XfixLoadOrder.Key(maker, number)) is not { } chain) return null;
        var links = chain.Links.Where(l => !IsOurs(index.Plugins[l.Plugin].Name)).ToArray();
        return links.Length > 1 ? chain with { Links = links } : null;
    }

    private static XfixPatchWriter.Draft DraftOf(ClashIndex index, ClashChain chain, ClashMerge merge, Action<ClashLink> rerun)
    {
        var (r, plugin) = (merge.Record, merge.Now.Plugin);
        ulong cell = XfixLoadOrder.None, world = XfixLoadOrder.None;
        var group = 9;
        if (merge.Now.Type is "REFR" or "ACHR")
        {
            if (r.ParentCell == 0) throw new ClashMerge.RefusedException("its cell could not be found");
            cell = index.Resolve(plugin, r.ParentCell);
            if (r.ParentWorld != 0) world = index.Resolve(plugin, r.ParentWorld);
            if (cell == XfixLoadOrder.None || r.ParentWorld != 0 && world == XfixLoadOrder.None) throw new ClashMerge.RefusedException("its cell could not be found");
            group = r.ChildGroup is 8 or 10 ? r.ChildGroup : 9;
            // the patch holds a copy of the cell and its worldspace: a tool that changed them has to come after it
            foreach (var parent in new[] { cell, world })
                if (parent != XfixLoadOrder.None && index.Chains.Find(parent) is { } above && XfixCommon.IsGenerated(index.Plugins[above.Winner.Plugin].Name)) rerun(above.Winner);
        }
        var rec = new XfixPatchWriter.Rec
        {
            Sig = r.Sig, Flags = merge.Flags, FlagBits = merge.FlagBits, Key = chain.Key, Plugin = plugin, FormVersion = r.FormVersion, Version2 = r.Version2,
            Fields = merge.Fields(), Touched = merge.Touched,
        };
        return new XfixPatchWriter.Draft(rec, cell, world, group, merge.Now.EditorId, [.. merge.Changes.Where(c => !c.Follows).Select(c => $"{c.Label} from {index.Plugins[c.From.Plugin].Name}")]);
    }

    private static ClashFixRecord Describe(ClashIndex index, ReadBack written, XfixPatchRecord r, ClashMerge merge)
    {
        var (now, patch) = (merge.Now, written[r.Record]!);
        string Words(ClashVersion v, ClashMerge.Done c) =>
            string.Join(", ", c.Words.Select(o => written.Fields.ShowSpot(v, c.Field, o)).Distinct());
        string Value(ClashVersion v, ClashMerge.Done c) => c.Kind switch
        {
            ClashMerge.Kind.State => ClashFields.ShowState(v.State),
            ClashMerge.Kind.Words => Words(v, c),
            _ => written.Fields.Show(v, c.Field),
        };
        List<string>? Entries(ClashVersion v, string field, List<ClashItem> items) =>
            items.Count == 0 ? null : [.. items.Select(i => written.Fields.Show(v.Plugin, v.Type, field, [i]))];
        return new ClashFixRecord
        {
            Id = index.Id(r.Record), FormId = index.FormId(r.Record), Type = r.Sig, EditorId = r.EditorId.Length > 0 ? r.EditorId : null,
            Name = now.Name.Length > 0 ? now.Name : written.Fields.PlacedName(now), Base = r.Source, LeftOut = [.. merge.LeftOut],
            Fields = [.. merge.Changes.Where(c => !c.Follows).Select(c => new ClashFixField
            {
                Field = c.Field, Label = c.Label, Old = Value(now, c), New = Value(patch, c), Mod = c.Mod, From = index.Plugins[c.From.Plugin].Name,
                Added = Entries(c.From, c.Field, c.Added), Removed = Entries(now, c.Field, c.Removed),
            })],
        };
    }

    // ---------------------------------------------------------------- reading back

    /// <summary>The written patch as one more plugin at the end of the list.</summary>
    private sealed class ReadBack : IClashSource
    {
        private readonly ClashIndex _index;
        private readonly int _at;
        private readonly Dictionary<ulong, ClashVersion> _versions = [];

        public ClashFields Fields { get; }
        public IReadOnlyList<ClashPlugin> Plugins { get; }
        public IReadOnlyCollection<ClashProblem> NotChecked => [];
        public ClashVersion? this[ulong key] => _versions.GetValueOrDefault(key);
        public bool Whole { get; }

        public ReadBack(ClashIndex index, byte[] bytes)
        {
            (_index, _at) = (index, index.Plugins.Count);
            var header = new EspRecord { Body = bytes[24..(24 + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)))] };
            string[] masters = [.. header.Subs().Where(s => s.Item1 == EspRecords.Sig("MAST")).Select(s => EspRecords.PluginName(s.Item2.Span))];
            Plugins = [.. index.Plugins, new ClashPlugin(_at, PatchName + ".esp", PatchName, "", true, false, masters,
                [.. masters.Select(index.LoadOrder.IndexOf)], bytes.Length, "", 0, true)];
            Fields = new ClashFields(this);
            Whole = EspRecords.Walk(bytes, null, r =>
            {
                if (XfixFieldLayout.Supported(r.Sig)) _versions[Resolve(_at, r.FormId)] = Fields.Read(_at, r.Sig, r.Flags, r.Body);
            });
        }

        public string? Name(ulong key) => _index.Name(key);
        public ulong Resolve(int plugin, uint raw)
        {
            if (plugin != _at) return _index.Resolve(plugin, raw);
            var master = (int)(raw >> 24);
            if (raw == 0 || master >= Plugins[_at].MasterIndexes.Length || Plugins[_at].MasterIndexes[master] < 0) return XfixLoadOrder.None;
            return XfixLoadOrder.Key(Plugins[_at].MasterIndexes[master], raw);
        }

        public string Id(ulong key) => _index.Id(key);
        public string FormId(ulong key) => _index.FormId(key);
        public EspRecord? Read(ClashLink link) => _index.Read(link);
        public string? Text(int plugin, uint stringId) => plugin == _at ? null : _index.Text(plugin, stringId);
    }

    /// <summary>Reads a written patch back: its structure and every record against the plugin it was copied from
    /// (XfixPatchVerifier), then every field: the chosen ones hold the mod's values, all others are the winner's.</summary>
    public static (bool Ok, List<string> Lines) Verify(string path, ClashIndex index, ClashPatchPlan plan)
    {
        var r = XfixPatchVerifier.Verify(path, index.LoadOrder, plan.Patch);
        var problems = Check(new ReadBack(index, File.ReadAllBytes(path)), plan);
        var lines = r.Lines();
        lines.Add(problems.Count == 0
            ? $"{plan.Merges.Count:N0} record(s) compared field by field: only the chosen values differ from the version used before"
            : $"{problems.Count:N0} field(s) are not as planned: {string.Join("; ", problems.Take(5))}");
        return (r.Ok && problems.Count == 0, lines);
    }

    private static List<string> Check(ReadBack written, ClashPatchPlan plan)
    {
        var problems = new List<string>();
        if (!written.Whole) problems.Add("the plugin is not complete");
        var f = written.Fields;
        foreach (var (key, merge) in plan.Merges)
        {
            var now = merge.Now;
            if (written[key] is not { } patch) { problems.Add($"{written.Id(key)} is missing"); continue; }
            void Expect(bool ok, string field)
            {
                if (!ok) problems.Add($"{now.Type} {written.Id(key)} {field}");
            }
            var changes = merge.Changes.ToDictionary(c => c.Field, StringComparer.Ordinal);
            var state = changes.TryGetValue(ClashFields.StateField, out var shown) ? shown.From.State : now.State;
            Expect(patch.State == state, ClashFields.StateField);
            Expect(((patch.Flags ^ now.Flags) & ~(ClashVersion.StateMask | EspRecord.FlagCompressed)) == 0, "marks");
            foreach (var field in now.Fields.Keys.Union(patch.Fields.Keys).Union(changes.Keys.Where(c => c != ClashFields.StateField)))
            {
                if (!changes.TryGetValue(field, out var c))
                {
                    Expect(merge.Nulled.Contains(field) ? patch[field].Count == now[field].Count
                        : f.Exact(patch.Plugin, patch[field]) == f.Exact(now.Plugin, now[field]), field);
                    continue;
                }
                var mine = c.From;
                switch (c.Kind)
                {
                    case ClashMerge.Kind.Whole:
                        Expect(f.Exact(patch.Plugin, patch[field]) == f.Exact(mine.Plugin, mine[field]), field);
                        break;
                    case ClashMerge.Kind.Words:
                        var ok = patch[field].Count == 1 && f.Diff(patch.Plugin, patch[field][0], now.Plugin, now[field][0]).All(c.Words.Contains);
                        Expect(ok && c.Words.All(o => IsMixOf(f, patch, mine, now, field, o)), field);
                        break;
                    case ClashMerge.Kind.List:
                        Expect(patch[field].Count == now[field].Count + c.Added.Count - c.Removed.Count &&
                               IsSet(f.Minus(patch.Plugin, patch[field], now.Plugin, now[field]), patch.Plugin, c.Added, mine.Plugin) &&
                               IsSet(f.Minus(now.Plugin, now[field], patch.Plugin, patch[field]), now.Plugin, c.Removed, now.Plugin), field);
                        break;
                    case ClashMerge.Kind.Count:
                        var data = patch[field] is [var one] ? one.Data : [];
                        Expect(c.Words[0] == 0 ? data.Length == 0 : data.Length > 0 && data[0] == (byte)c.Words[0], field);
                        break;
                }
            }
        }
        return problems;

        bool IsSet(List<ClashItem> got, int p, List<ClashItem> want, int q) => got.Count == want.Count && f.Minus(p, got, q, want).Count == 0;
    }

    /// <summary>A chosen word: the mod's FormID, or a number in which every part is the mod's or the winner's, and not the
    /// winner's as a whole.</summary>
    private static bool IsMixOf(ClashFields f, ClashVersion patch, ClashVersion mine, ClashVersion now, string field, int o)
    {
        if (f.SameSpot(patch, mine, field, o)) return true;
        byte[] p = patch[field][0].Data, m = mine[field][0].Data, n = now[field][0].Data;
        if (patch[field][0].IsFid(o) != false || f.SameSpot(patch, now, field, o)) return false;
        for (var i = o; i < o + 4 && i < p.Length; i++)
            if (((p[i] ^ m[i]) & (p[i] ^ n[i])) != 0) return false;
        return true;
    }

    // ---------------------------------------------------------------- preview, write, undo

    /// <summary>The patch in place that Concord wrote and nobody changed since; null when there is none.</summary>
    public static XfixWriteSession? InPlace(string stateDir) =>
        XfixWrite.Changes(stateDir).FirstOrDefault(s => s.Port == Port && XfixWrite.HalfDone(s) == null && XfixWrite.Undoable(s, stateDir).Ok);

    /// <param name="overwrite">Masters whose file is in MO2's overwrite folder.</param>
    public static ClashFixPreview Preview(ClashPatchPlan plan, string modsDir, string stateDir, Func<string, bool> inLoadOrder, IEnumerable<string> overwrite,
        bool allowOverwrite, DateTime now)
    {
        var old = InPlace(stateDir);
        // the patch is made anew under its own name; one that was changed by hand keeps its folder and the new one gets a number
        var name = old != null ? Path.GetFileName(old.ModDir) : XfixWrite.NameFor(modsDir, Port, inLoadOrder);
        var patch = plan.Patch;
        var p = XfixWrite.Preview(Port, name, plan.Bytes, plan.Records.Count, patch.Edits, patch.PlannedEdits, plan.Skipped.Count, 0, patch.Masters,
            plan.Records.Select(Line), plan.Notes, overwrite, allowOverwrite, now);
        p.Title = Title;
        if (plan.Refusal != null) p.Refusal = plan.Refusal;
        if (XfixWrite.Changes(stateDir).FirstOrDefault(s => s.Port == Port && XfixWrite.HalfDone(s) != null) is { } half)
            p.Refusal = $"{XfixWrite.HalfDone(half)}. Take that back first: concord xfix undo {half.Id} --apply";
        if (old == null && name != PatchName) p.Notes.Add($"'{PatchName}' is there already and is not as Concord wrote it. Turn it off, or the two will clash.");
        var preview = new ClashFixPreview { Patch = p, Records = plan.Records, Skipped = plan.Skipped, Replaces = old?.Id };
        if (plan.Bytes.Length == 0 && plan.Patch.Masters.Count <= UdrPatchWriter.MaxMasters && old != null)
        {
            preview.Remove = true;
            p.Refusal = null;
        }
        return preview;
    }

    private static string Line(ClashFixRecord r) =>
        $"{r.Type} {r.FormId}{(r.EditorId != null ? " " + r.EditorId : "")}: " +
        string.Join("; ", r.Fields.Select(f => $"{f.Label} from {f.From}: {Short(f.Old)} -> {Short(f.New)}"));

    private static string Short(string s) => s.Length == 0 ? "(none)" : s.Length > 80 ? s[..77] + "..." : s;

    public static List<string> Lines(ClashFixPreview p)
    {
        var l = new List<string>();
        var w = p.Patch;
        if (p.Remove) l.Add($"No choice is left to write: '{w.ModName}' will be moved out of MO2's mods.");
        else if (w.Refusal != null) l.Add($"Nothing to write: {w.Refusal}.");
        else
        {
            l.Add($"{w.Plugin} in {(p.Replaces != null ? "its mod folder, made anew" : "a new mod folder")} '{w.ModName}': {w.Edits:N0} value(s) in {w.Records:N0} record(s).");
            foreach (var r in p.Records.Take(50))
            {
                l.Add($"  {r.Type} {r.FormId}{(r.EditorId != null ? " " + r.EditorId : "")}, the rest stays as in {r.Base}");
                foreach (var f in r.Fields) l.Add($"    {f.Label}: {Short(f.Old)} -> {Short(f.New)} (from {f.From})");
                foreach (var o in r.LeftOut) l.Add($"    not put back: {o}");
            }
            if (p.Records.Count > 50) l.Add($"  ... {p.Records.Count - 50:N0} more record(s)");
            l.Add($"  it needs {w.Masters.Count} plugin(s): {string.Join(", ", w.Masters)}");
        }
        foreach (var g in p.Skipped.GroupBy(s => s.Why))
            l.Add($"  {g.Count():N0} not written: {g.Key} ({string.Join(", ", g.Take(5).Select(s => $"{s.Type} {s.Record}"))}{(g.Count() > 5 ? ", ..." : "")})");
        foreach (var n in w.Notes) l.Add("  note: " + n);
        l.Add("  Your mods are not touched. MO2 and the game must be closed.");
        return l;
    }

    /// <summary>Writes the previewed patch (XfixWrite.Apply: sha256 check, new mod folder, read-back, ledger, undo). A patch
    /// already in place moves to Concord's backups first and comes back when anything goes wrong, or when this one is undone.
    /// Null: no choice was left, the patch in place was only taken out.</summary>
    public static XfixWriteSession? Apply(ClashFixPreview p, ClashFixPreview previewed, byte[] bytes, string modsDir, string stateDir, string ledgerFile, string keptRoot,
        ISet<string> running, Func<string, (bool Ok, List<string> Lines)> verify, string source, DateTime now)
    {
        XfixWrite.RefuseWhileRunning(running, "written");
        if (p.Patch.Refusal != null) throw new InvalidOperationException("nothing written: " + p.Patch.Refusal);
        if (p.Patch.Sha != previewed.Patch.Sha || p.Remove != previewed.Remove || p.Replaces != previewed.Replaces)
            throw new InvalidOperationException("nothing written: your list or your choices changed since the preview. Look at the new preview first");
        if (p.Remove)
        {
            XfixWrite.Undo(stateDir, keptRoot, ledgerFile, p.Replaces!, running, source, now, bringBack: false);
            return null;
        }
        return XfixWrite.Apply(p.Patch, previewed.Patch.Sha, bytes, modsDir, stateDir, ledgerFile, keptRoot, running, verify, source, now, p.Replaces);
    }
}
