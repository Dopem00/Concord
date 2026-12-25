using System.Buffers.Binary;
using Concord.Core.Formats;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>What the record that wins an NPC asks of its head mesh. Parts: the head parts by editor id (the record's own,
/// their extra parts, and the race's for each kind the record leaves out). Either: the race's parts of no kind (the mouth),
/// which a record can bring its own of without saying so. Null Parts = Concord cannot tell, Why says so.</summary>
public sealed record HeadNeed(string? Winner, List<string>? Parts, List<string> Either, string? Why)
{
    /// <summary>The NPC takes its face from another one, its template.</summary>
    public bool Taken { get; init; }

    /// <summary>Whether a head mesh holds every part the record asks for and none it does not.</summary>
    public bool Fits(IReadOnlyCollection<string>? shapes) => Parts != null && shapes != null &&
        !Parts.Except(shapes, StringComparer.OrdinalIgnoreCase).Any() &&
        !shapes.Except(Parts, StringComparer.OrdinalIgnoreCase).Except(Either, StringComparer.OrdinalIgnoreCase).Any();
}

/// <summary>Which head fits which record. The game draws a baked head only when its shapes are the head parts of the NPC
/// record that wins (a shape is named by its part's editor id); any other head gives a dark face. Reads the active plugins'
/// head parts, races and NPCs once, on the first question, and of a head mesh only its header and shape names. 'step' is
/// called before each plugin is read.</summary>
public sealed class FaceHeads(VirtualData v, IReadOnlyList<string> loadOrder, Action? step = null)
{
    private sealed record Part(string Name, uint Kind, bool Model, List<string> Extra);
    private sealed record Place(string File, string Plugin, List<string> Masters, long At);

    private static readonly uint Npc = EspRecords.Sig("NPC_"), Race = EspRecords.Sig("RACE"), Hdpt = EspRecords.Sig("HDPT"),
        Edid = EspRecords.Sig("EDID"), Pnam = EspRecords.Sig("PNAM"), Hnam = EspRecords.Sig("HNAM"), Modl = EspRecords.Sig("MODL"),
        Rnam = EspRecords.Sig("RNAM"), Acbs = EspRecords.Sig("ACBS"), Tplt = EspRecords.Sig("TPLT"), Mast = EspRecords.Sig("MAST"),
        Nam9 = EspRecords.Sig("NAM9"), Nama = EspRecords.Sig("NAMA"), Nam7 = EspRecords.Sig("NAM7"), Qnam = EspRecords.Sig("QNAM"),
        Hclf = EspRecords.Sig("HCLF"), Ftst = EspRecords.Sig("FTST"), Tini = EspRecords.Sig("TINI"), Tinc = EspRecords.Sig("TINC"),
        Tinv = EspRecords.Sig("TINV"), Tias = EspRecords.Sig("TIAS");

    private Dictionary<string, Part>? _parts;
    private readonly Dictionary<string, (List<string> Male, List<string> Female)> _races = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Every plugin's record of an NPC, in load order: the last one wins.</summary>
    private readonly Dictionary<string, List<Place>> _npcs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unread = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bsa> _archives = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The head parts the winning record of an NPC ("01328D:Skyrim.esm") asks for.</summary>
    public HeadNeed Need(string formId)
    {
        _parts ??= Load();
        if (!_npcs.TryGetValue(formId, out var all)) return new HeadNeed(null, null, [], "no active plugin Concord could read has this NPC");
        var at = all[^1];
        if (_unread.Count > 0 && loadOrder.Last(p => _unread.Contains(p) || p.Equals(at.Plugin, StringComparison.OrdinalIgnoreCase)) is var last &&
            _unread.Contains(last)) return new HeadNeed(at.Plugin, null, [], $"{last} loads later and could not be read");
        return NeedOf(at).Need;
    }

    /// <summary>The head parts one plugin's record of an NPC asks for, whether it wins or not; null = it has no record of it.</summary>
    public HeadNeed? NeedIn(string formId, string plugin)
    {
        _parts ??= Load();
        return PlaceIn(formId, plugin) is { } at ? NeedOf(at).Need : null;
    }

    private Place? PlaceIn(string formId, string plugin) =>
        _npcs.GetValueOrDefault(formId)?.LastOrDefault(p => p.Plugin.Equals(plugin, StringComparison.OrdinalIgnoreCase));

    /// <summary>What differs between the faces two plugins give an NPC, in words; empty = one and the same face, null = Concord
    /// cannot tell. Numbers are compared as numbers (-0 is 0), head parts with the race's own filled in: a record that only
    /// writes out what the race gives anyway has the same face.</summary>
    public List<string>? Differs(string formId, string pluginA, string pluginB)
    {
        _parts ??= Load();
        if (PlaceIn(formId, pluginA) is not { } pa || PlaceIn(formId, pluginB) is not { } pb) return null;
        if (NeedOf(pa) is not ({ Parts: not null }, { } keysA, { } a) || NeedOf(pb) is not ({ Parts: not null }, { } keysB, { } b)) return null;
        var unread = false;
        // a field of numbers; one record without it is a difference, one of another length cannot be read
        bool Numbers(uint sig, int count, Func<float, float>? step = null)
        {
            var (x, y) = (a.Sub(sig), b.Sub(sig));
            if ((x ?? y)?.Length is { } l && l != 4 * count || (y ?? x)?.Length is { } m && m != 4 * count) { unread = true; return true; }
            if (x is not { } p || y is not { } q) return x == null && y == null;
            for (var i = 0; i < 4 * count; i += 4)
            {
                var (n, o) = (BinaryPrimitives.ReadSingleLittleEndian(p.Span[i..]), BinaryPrimitives.ReadSingleLittleEndian(q.Span[i..]));
                if (step != null) (n, o) = (step(n), step(o));
                if (!n.Equals(o)) return false;
            }
            return true;
        }
        static List<string> Raw(EspRecord r, uint[] sigs) => r.Subs().Where(s => sigs.Contains(s.Sig)).Select(s => s.Sig + ":" + Convert.ToHexString(s.Data.Span)).ToList();
        bool Bytes(params uint[] sigs) => Raw(a, sigs).SequenceEqual(Raw(b, sigs));
        static string? Form(EspRecord r, Place at, uint sig) => r.Sub(sig) is { Length: 4 } d && U32(d) != 0 ? Key(U32(d), at) : null;
        bool Forms(uint sig) => string.Equals(Form(a, pa, sig), Form(b, pb, sig), StringComparison.OrdinalIgnoreCase);
        List<string> differs = [];
        void Tell(bool same, string words) { if (!same) differs.Add(words); }
        Tell(((U32(a.Sub(Acbs)!.Value) ^ U32(b.Sub(Acbs)!.Value)) & 1) == 0, "sex");
        Tell(Forms(Rnam), "race");
        Tell(keysA.SetEquals(keysB), "head parts");
        Tell(Numbers(Nam9, 19), "face shape sliders");
        Tell(Bytes(Nama), "nose, eye and mouth shapes");
        Tell(Forms(Hclf), "hair colour");
        Tell(Forms(Ftst), "face texture");
        // a colour has 255 steps; tools round it differently in the last bit
        Tell(Numbers(Qnam, 3, n => MathF.Round(n * 255)), "skin colour");
        Tell(Bytes(Tini, Tinc, Tinv, Tias), "tint layers");
        Tell(Numbers(Nam7, 1), "weight");
        return unread ? null : differs;
    }

    /// <summary>What one plugin's record of an NPC asks for, its head parts by form (also those without a mesh), and the record.</summary>
    private (HeadNeed Need, HashSet<string> Keys, EspRecord? Rec) NeedOf(Place at)
    {
        var parts = _parts!;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        (HeadNeed, HashSet<string>, EspRecord?) No(string why) => (new HeadNeed(at.Plugin, null, [], why), seen, null);
        if (RecordAt(at) is not { } r || r.Sub(Acbs) is not { Length: >= 20 } acbs) return No($"the record in {at.Plugin} could not be read");
        if ((BinaryPrimitives.ReadUInt16LittleEndian(acbs.Span[18..]) & 1) != 0 && r.Sub(Tplt) is { Length: 4 } t && U32(t) != 0)
            return (new HeadNeed(at.Plugin, null, [], "the NPC takes its face from another NPC, its template") { Taken = true }, seen, null);
        if (r.Sub(Rnam) is not { Length: 4 } rn || !_races.TryGetValue(Key(U32(rn), at), out var race)) return No("no active plugin has its race");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kinds = new HashSet<uint>();
        string? missing = null;
        void Take(string key, HashSet<string> names)
        {
            if (!seen.Add(key)) return;
            if (!parts.TryGetValue(key, out var p)) { missing ??= key; return; }
            kinds.Add(p.Kind);
            if (p.Model) names.Add(p.Name);
            foreach (var x in p.Extra) Take(x, names);
        }
        foreach (var s in r.Subs().Where(s => s.Sig == Pnam && s.Data.Length == 4)) Take(Key(U32(s.Data), at), names);
        var given = kinds.ToHashSet();
        var either = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in (U32(acbs) & 1) != 0 ? race.Female : race.Male)
            if (!parts.TryGetValue(k, out var p) || p.Kind != 0 && !given.Contains(p.Kind)) Take(k, names);
            else if (p.Kind == 0) Take(k, either);
        return missing != null ? No($"no active plugin has its head part {missing}")
            : (new HeadNeed(at.Plugin, names.Order(StringComparer.OrdinalIgnoreCase).ToList(), either.ToList(), null), seen, r);
    }

    /// <summary>Whether two head meshes have the same face, point for point: the parts of the kind the skin tint is painted on.
    /// Hair, beard and eyes may differ. False also when Concord cannot tell.</summary>
    public bool SameFace(HeadNeed need, FaceCopy a, FaceCopy b)
    {
        _parts ??= Load();
        var face = _parts.Values.Where(p => p.Kind == FaceKind && need.Parts?.Contains(p.Name, StringComparer.OrdinalIgnoreCase) == true)
            .Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (face.Count == 0 || Open(a, NifShapes.Points) is not { } pa || Open(b, NifShapes.Points) is not { } pb) return false;
        return face.All(f => pa.GetValueOrDefault(f) is { } x && pb.GetValueOrDefault(f) is { } y && x.Length == y.Length &&
                             x.Zip(y).All(p => MathF.Abs(p.First - p.Second) < 0.001f));
    }

    /// <summary>The head part kind "Face" (PNAM).</summary>
    private const uint FaceKind = 1;

    /// <summary>The shape names of a head mesh (loose, or an entry of an archive); null when it cannot be read.</summary>
    public List<string>? Shapes(FaceCopy c) => Open(c, NifShapes.Read);

    private T? Open<T>(FaceCopy c, Func<Stream, T?> read) where T : class
    {
        try
        {
            if (c.Loose)
            {
                using var fs = new FileStream(c.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return read(fs);
            }
            if (!_archives.TryGetValue(c.Source, out var bsa)) _archives[c.Source] = bsa = Bsa.Open(c.Source);
            return bsa.Find(c.Entry ?? "") is { } e ? read(new MemoryStream(bsa.Read(e))) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { return null; }
    }

    private Dictionary<string, Part> Load()
    {
        var parts = new Dictionary<string, Part>(StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in loadOrder)
        {
            step?.Invoke();
            if (v.Winner(plugin) is { Loose: true } w && !ReadPlugin(w.FullPath, plugin, parts)) _unread.Add(plugin);
        }
        return _parts = parts;
    }

    /// <summary>One plugin's head parts and races, and where its NPCs are. Every other top group is skipped by its size.</summary>
    private bool ReadPlugin(string file, string plugin, Dictionary<string, Part> parts)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
            var h = new byte[24];
            if (Record(fs, 0, h) is not { } head || head.Sig != EspRecords.Tes4) return false;
            var masters = head.Subs().Where(s => s.Sig == Mast).Select(s => EspRecords.PluginName(s.Data.Span)).ToList();
            var pos = 24L + BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(4));
            while (pos + 24 <= fs.Length)
            {
                fs.Position = pos;
                fs.ReadExactly(h);
                long size = BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(4));
                var label = BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(8));
                if (BinaryPrimitives.ReadUInt32LittleEndian(h) != EspRecords.Grup || size < 24 || pos + size > fs.Length) return false;
                if (label == Npc || label == Race || label == Hdpt)
                {
                    var body = new byte[size - 24];
                    fs.ReadExactly(body);
                    for (var i = 0; i + 24 <= body.Length;)
                    {
                        var len = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(i + 4));
                        if (i + 24L + len > body.Length) return false;
                        var at = new Place(file, plugin, masters, pos + 24 + i);
                        var key = Key(BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(i + 12)), at);
                        if (label == Npc) (_npcs.TryGetValue(key, out var all) ? all : _npcs[key] = []).Add(at);
                        else if (Parse(body.AsSpan(i, 24), body.AsSpan(i + 24, (int)len)) is not { } r) return false;
                        else if (label == Hdpt) parts[key] = AsPart(r, at);
                        else _races[key] = AsRace(r, at);
                        i += 24 + (int)len;
                    }
                }
                pos += size;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    private static Part AsPart(EspRecord r, Place at) => new(r.Text(Edid), r.Sub(Pnam) is { Length: 4 } k ? U32(k) : 0, r.Text(Modl).Length > 0,
        r.Subs().Where(s => s.Sig == Hnam && s.Data.Length == 4).Select(s => Key(U32(s.Data), at)).ToList());

    /// <summary>A race's own head parts: after a NAM0, the MNAM or FNAM says whose the HEAD entries are.</summary>
    private static (List<string> Male, List<string> Female) AsRace(EspRecord r, Place at)
    {
        List<string> male = [], female = [];
        List<string>? now = null;
        var inHead = false;
        foreach (var (sig, data) in r.Subs())
            switch (EspRecords.SigName(sig))
            {
                case "NAM0": (inHead, now) = (true, null); break;
                case "MNAM" when inHead: now = male; break;
                case "FNAM" when inHead: now = female; break;
                case "HEAD" when data.Length == 4: now?.Add(Key(U32(data), at)); break;
            }
        return (male, female);
    }

    private static EspRecord? Parse(ReadOnlySpan<byte> h, ReadOnlySpan<byte> raw)
    {
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(h[8..]);
        return EspRecords.Body(raw, (flags & EspRecord.FlagCompressed) != 0) is { } body
            ? new EspRecord { Sig = BinaryPrimitives.ReadUInt32LittleEndian(h), Flags = flags, Body = body } : null;
    }

    private static EspRecord? Record(FileStream fs, long at, byte[] h)
    {
        fs.Position = at;
        fs.ReadExactly(h);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(4));
        if (at + 24 + size > fs.Length) return null;
        var raw = new byte[size];
        fs.ReadExactly(raw);
        return Parse(h, raw);
    }

    private static EspRecord? RecordAt(Place at)
    {
        try
        {
            using var fs = new FileStream(at.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
            return Record(fs, at.At, new byte[24]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    private static uint U32(ReadOnlyMemory<byte> d) => BinaryPrimitives.ReadUInt32LittleEndian(d.Span);

    private static string Key(uint id, Place at) =>
        $"{id & 0xFFFFFF:X6}:{((int)(id >> 24) is var i && i < at.Masters.Count ? at.Masters[i] : at.Plugin)}";
}
