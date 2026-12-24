using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One object Crash Logger found near a crash, by name (0.2.2): its reference, its base record, its mesh and the
/// cell it stands in, not only its type.</summary>
public sealed class CrashObject
{
    public string Type { get; set; } = "";
    public string? Name { get; set; }
    public string? Mesh { get; set; }
    /// <summary>The placed reference's FormID as the log has it ("FF00116B").</summary>
    public string? Reference { get; set; }
    /// <summary>A reference FFxxxxxx: the game or a mod made it while playing, no plugin has it, and its number is another
    /// one in every session.</summary>
    public bool MadeWhilePlaying { get; set; }
    /// <summary>The plugin that last edited the reference (or the record).</summary>
    public string? Plugin { get; set; }
    /// <summary>The base record: its id in BasePlugin, the plugin it comes from ("00003B").</summary>
    public string? Base { get; set; }
    public string? BasePlugin { get; set; }
    public string? BaseName { get; set; }
    public string? BaseType { get; set; }
    /// <summary>The log gives the reference and the base record in two entries; Concord put them together by plugin, kind,
    /// cell and order (CrashObjectReader.Tie): a good guess, not a fact of the log.</summary>
    public bool Inferred { get; set; }
    public string? Cell { get; set; }
    public string? CellId { get; set; }

    /// <summary>"XMarker 00003B in Skyrim.esm", or null.</summary>
    internal string? BaseSay => Base == null ? null : $"{BaseName ?? BaseType} {Base}{(BasePlugin != null ? $" in {BasePlugin}" : "")}".TrimStart();

    internal string? CellSay => Cell == null && CellId == null ? null : Cell == null ? $"cell {CellId}" : $"{Cell}{(CellId != null ? $" (cell {CellId})" : "")}";

    /// <summary>The object in one line.</summary>
    public string Say
    {
        get
        {
            var parts = new List<string> { (Name ?? BaseName ?? Type) + (Mesh != null ? $" (mesh {Mesh})" : "") };
            if (Reference != null)
                parts.Add($"reference {Reference}" + (MadeWhilePlaying ? " (made while playing, so no plugin has it)" : Plugin != null ? $" (last edited by {Plugin})" : ""));
            if (BaseSay != null) parts.Add($"base record {BaseSay}");
            if (CellSay != null) parts.Add($"in {CellSay}");
            return string.Join(", ", parts);
        }
    }
}

/// <summary>Reads the named objects out of a Crash Logger log, line by line: the table POSSIBLE RELEVANT OBJECTS gives the
/// order and the references; the entries under REGISTERS and STACK give the base record, plugin and cell of each.</summary>
internal sealed partial class CrashObjectReader
{
    private sealed class Entry
    {
        public string Slot = "", Type = "";
        public string? Name, Mesh, Id, Plugin;
        // from the entry's own block
        public string? FormId, Origin, FormType, BaseName, Cell, CellId;
        public bool IsRef => Type is "TESObjectREFR" or "Character" or "Actor" or "Hazard" or "Explosion" || Type.EndsWith("Projectile", StringComparison.Ordinal);
    }

    // records of Skyrim.esm that sit under many mods' markers and carry no name in a log
    private static readonly Dictionary<string, string> WellKnown = new(StringComparer.OrdinalIgnoreCase)
        { ["00000010"] = "MapMarker", ["00000034"] = "XMarkerHeading", ["0000003B"] = "XMarker" };

    // RSP+90: (TESObjectREFR*) [0xFF00116B] ("Skyrim.esm")    RSP+8: (BSFadeNode*) "MarkerX" ("MarkerX.nif")
    [GeneratedRegex(@"^\s+(?<slot>\S+?):\s+\((?<type>[\w:]+)\*?\)(?:\s+""(?<name>[^""]*)"")?(?:\s+\[0x(?<id>[0-9A-Fa-f]{8})\])?(?:\s+\(""(?<file>[^""]+)""\))?")]
    private static partial Regex RowRx();

    // [RSP+8  ] 0x2808E911480      (BSFadeNode*) "MarkerX" ("MarkerX.nif")    RDI 0x27DDF5A7530      (TESObjectREFR*) ...
    [GeneratedRegex(@"^\t(?:\[(?<slot>[^\]\s]+)\s*\]|(?<slot>R\w+))\s+0x[0-9A-Fa-f]+\s+\((?<type>[\w:]+)\*\)")]
    private static partial Regex EntryRx();

    private readonly List<Entry> _rows = [];
    private Entry? _at;
    private bool _block, _cell;
    private int _depth;

    /// <summary>A load of a placed object was waiting in the engine's queue (QueuedReference is among the objects).</summary>
    public bool Queued { get; private set; }

    public void Row(string line)
    {
        if (RowRx().Match(line) is not { Success: true } m) return;
        string? G(string k) => m.Groups[k] is { Success: true, Value.Length: > 0 } g ? g.Value : null;
        var e = new Entry { Slot = m.Groups["slot"].Value, Type = m.Groups["type"].Value, Name = G("name"), Id = G("id")?.ToUpperInvariant() };
        if (e.Type == "QueuedReference") Queued = true;
        var file = G("file");
        if (file != null && file.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) e.Mesh = file; else e.Plugin = file;
        // the player and the cell sit near nearly every crash; a node without a mesh ("shadow scene node") names nothing
        if (e.Type is "PlayerCharacter" or "TESObjectCELL" || e.Mesh == null && e.Id == null) return;
        _rows.Add(e);
    }

    /// <summary>A line of REGISTERS or STACK.</summary>
    public void Detail(string line)
    {
        var tabs = line.Length - line.TrimStart('\t').Length;
        if (tabs == 1)
        {
            // the first entry of a slot has the block; "See RSP+8" has none
            _at = EntryRx().Match(line) is { Success: true } m ? _rows.FirstOrDefault(r => r.Slot == m.Groups["slot"].Value && r.Type == m.Groups["type"].Value) : null;
            (_block, _cell) = (_at is { Mesh: null }, false);
            _depth = _at?.Mesh != null ? 3 : 2;
            return;
        }
        if (_at == null) return;
        var t = line.Trim();
        // a node: the object it belongs to is under its user data; "Checking Owner" is the faction or person that owns it
        if (_at.Mesh != null && tabs == 2)
        {
            (_block, _cell) = (t.StartsWith("Checking User Data:", StringComparison.Ordinal) || t.StartsWith("Checking TESObjectREFR:", StringComparison.Ordinal), false);
            return;
        }
        if (!_block) return;
        if (tabs == _depth) _cell = t.StartsWith("ParentCell:", StringComparison.Ordinal);
        else if (!_cell || tabs != _depth + 1) return;
        if (t.IndexOf(": ", StringComparison.Ordinal) is not (> 0 and var c)) return;
        var (key, value) = (t[..c], t[(c + 2)..].Trim().Trim('"'));
        if (value.Length == 0) return;
        if (_cell && tabs > _depth)
        {
            if (key == "Name" || key == "EditorID" && _at.Cell == null) _at.Cell = value;
            else if (key == "FormID") _at.CellId = Hex(value);
            return;
        }
        switch (key)
        {
            case "File": _at.Origin ??= value; break;
            // the first plugin of the chain is the one the record comes from, the last only edited it
            case "Modified by": _at.Origin = value.Split(" -> ")[0].Trim(); break;
            case "FormID": _at.FormId = Hex(value); break;
            case "FormType": _at.FormType = Regex.Replace(value, @"\s*\(\d+\)$", ""); break;
            case "EditorID": _at.BaseName = value; break;
            case "Name": _at.BaseName ??= value; break;
        }
    }

    private static string? Hex(string v) => v.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && v.Length == 10 ? v[2..].ToUpperInvariant() : null;

    /// <summary>The objects, nearest the crash first.</summary>
    public List<CrashObject> Build()
    {
        // one entry per mesh and per reference: the first is the nearest
        var rows = _rows.Where((r, i) => !_rows.Take(i).Any(q => r.Mesh != null ? r.Mesh.Equals(q.Mesh, StringComparison.OrdinalIgnoreCase) : q.Mesh == null && q.Id == r.Id)).ToList();
        var refs = rows.Where(r => r.Mesh == null && r.IsRef).ToList();
        var tied = Tie(rows.Where(r => r.Mesh != null && Based(r)).ToList(), refs);
        var list = new List<CrashObject>();
        var done = new HashSet<Entry>();
        foreach (var r in rows)
        {
            if (!done.Add(r)) continue;
            // the pair stands where its nearer half does
            var (node, re) = r.Mesh != null ? (r, tied.GetValueOrDefault(r)) : (tied.FirstOrDefault(p => p.Value == r).Key, r);
            if (node != null) done.Add(node);
            if (re != null) done.Add(re);
            var a = re ?? node!;
            var based = node != null && Based(node) ? node : Based(a) ? a : null;
            var o = new CrashObject
            {
                Type = a.Type, Mesh = node?.Mesh, Name = re?.Name ?? node?.Name, Inferred = node != null && re != null,
                Cell = a.Cell ?? node?.Cell, CellId = a.CellId ?? node?.CellId,
            };
            if (re is { IsRef: true })
                (o.Reference, o.MadeWhilePlaying, o.Plugin) = (re.Id, re.Id!.StartsWith("FF", StringComparison.Ordinal), re.Id.StartsWith("FF", StringComparison.Ordinal) ? null : re.Plugin);
            else if (re != null)   // a record itself, not a placed copy of it
                (o.Base, o.BasePlugin, o.BaseType) = (Local(re.Id!), re.Origin ?? re.Plugin, re.FormType ?? re.Type);
            if (based != null && o.Base == null)
                (o.Base, o.BasePlugin, o.BaseName, o.BaseType) = (Local(based.FormId!), based.Origin, WellKnown.GetValueOrDefault(based.FormId!) ?? based.BaseName, based.FormType);
            list.Add(o);
        }
        return list;
    }

    /// <summary>Which mesh belongs to which reference: the ones that fit only each other, and where as many meshes as
    /// references fit alike, in the order they stand near the crash. Anything else stays apart.</summary>
    private static Dictionary<Entry, Entry> Tie(List<Entry> nodes, List<Entry> refs)
    {
        var tied = new Dictionary<Entry, Entry>();
        while (true)
        {
            var open = nodes.Where(n => !tied.ContainsKey(n)).Select(n => (Node: n, Fit: refs.Where(r => !tied.ContainsValue(r) && Fits(n, r)).ToList())).Where(x => x.Fit.Count > 0).ToList();
            var set = open.OrderBy(x => x.Fit.Count).Select(x => (x.Fit, Nodes: open.Where(y => y.Fit.SequenceEqual(x.Fit)).Select(y => y.Node).ToList()))
                .FirstOrDefault(x => x.Nodes.Count == x.Fit.Count);
            if (set.Nodes == null) return tied;
            for (var i = 0; i < set.Nodes.Count; i++) tied[set.Nodes[i]] = set.Fit[i];
        }
    }

    /// <summary>The entry's block names a base record (not a reference or a person placed in the world).</summary>
    private static bool Based(Entry e) => e.FormId != null && e.FormId != e.Id && !e.FormId.StartsWith("FF", StringComparison.Ordinal) && e.FormType is not (null or "Reference" or "Character");

    private static bool Fits(Entry node, Entry r) =>
        node.FormType == r.FormType && node.CellId != null && node.CellId == r.CellId &&
        // a reference made while playing carries its base record's plugin
        (!r.Id!.StartsWith("FF", StringComparison.Ordinal) || r.Plugin == null || node.Origin == null || r.Plugin.Equals(node.Origin, StringComparison.OrdinalIgnoreCase)) &&
        (node.BaseName == null || r.Name == null || node.BaseName == r.Name);

    /// <summary>The id inside its plugin: the load order part of a FormID is another one on every PC.</summary>
    private static string Local(string id) => id.StartsWith("FE", StringComparison.Ordinal) ? id[5..] : id[2..];
}
