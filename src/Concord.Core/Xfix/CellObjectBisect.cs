using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Util;

namespace Concord.Core.Xfix;

[JsonConverter(typeof(JsonStringEnumConverter<ObjectBisectStatus>))]
public enum ObjectBisectStatus { InProgress, Isolated, Inconclusive, Aborted }

/// <summary>Baseline: every object on (does the problem show?). Search: halving. Done: over.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ObjectBisectPhase>))]
public enum ObjectBisectPhase { Baseline, Search, Done }

/// <summary>One placed object of the cell that the hunt may switch off: its load-order FormID (xEdit's), houseCARL's id
/// (stable when the load order moves), signature, the plugin whose version wins, base object, editor ID, children group
/// (8 persistent, 9 temporary, 10 visible when distant), its own enable parent, and how many refs have it as enable parent.</summary>
public sealed class ObjectBisectRef
{
    public string FormId { get; set; } = "";
    public string Id { get; set; } = "";
    public string Sig { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string? Base { get; set; }
    public string? EditorId { get; set; }
    public int Group { get; set; } = 9;
    public string? EnableParent { get; set; }
    public int Children { get; set; }
    /// <summary>A few of the refs that have this one as enable parent (load-order FormIDs).</summary>
    public List<string> ChildIds { get; set; } = [];
    /// <summary>Its base object is Skyrim.esm's XMarker or XMarkerHeading, the usual enable-parent marker.</summary>
    public bool Marker { get; set; }

    public string Describe() => $"{Sig} {FormId}{(EditorId is { Length: > 0 } e ? $" '{e}'" : "")} ({Plugin}{(Base != null ? $", base {Base}" : "")})";
}

/// <summary>One round: the candidates [Lo, Hi) switched off (none for the baseline) and the answer.</summary>
public sealed class ObjectBisectRound
{
    public int Number { get; set; }
    public ObjectBisectPhase Phase { get; set; }
    public int Lo { get; set; }
    public int Hi { get; set; }
    /// <summary>The suspects when the round was planned (the off half is part of them).</summary>
    public int Suspects { get; set; }
    /// <summary>good: the cell worked this round; bad: the problem showed.</summary>
    public string? Answer { get; set; }
    public string? Answered { get; set; }
    /// <summary>The round plugin written for this round, if any.</summary>
    public string? Plugin { get; set; }

    [JsonIgnore] public int Off => Hi - Lo;
}

public sealed class ObjectBisectPlugin
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
}

public sealed class ObjectBisectResult
{
    /// <summary>isolated | not-reproduced | no-objects | aborted.</summary>
    public string Kind { get; set; } = "";
    public string? Culprit { get; set; }
    public string Say { get; set; } = "";
    public string? EnableParentNote { get; set; }
    /// <summary>On stop: what to undo by hand (Concord installed nothing).</summary>
    public List<string> RollBack { get; set; } = [];
}

/// <summary>The whole object hunt, saved after every step.</summary>
public sealed class ObjectBisectState
{
    public int Version { get; set; } = 1;
    /// <summary>The cell as the user named it, its load-order FormID, houseCARL id, editor ID and worldspace.</summary>
    public string Cell { get; set; } = "";
    public string CellFormId { get; set; } = "";
    public string CellId { get; set; } = "";
    public string? CellEditorId { get; set; }
    public string CellPlugin { get; set; } = "";
    public string? WorldId { get; set; }
    public string? WorldPlugin { get; set; }
    /// <summary>The plugins read at --start, in load order: later steps read the same files.</summary>
    public List<ObjectBisectPlugin> Plugins { get; set; } = [];
    /// <summary>The game does not take light plugins (Skyrim VR without Skyrim VR ESL Support): each one has a full number.</summary>
    public bool NoLight { get; set; }
    /// <summary>The objects that can be switched off, in FormID order (Duke's order).</summary>
    public List<ObjectBisectRef> Candidates { get; set; } = [];
    public int SkippedDeleted { get; set; }
    public int SkippedDisabled { get; set; }
    public int SkippedOtherSigs { get; set; }
    public ObjectBisectStatus Status { get; set; } = ObjectBisectStatus.InProgress;
    public ObjectBisectPhase Phase { get; set; } = ObjectBisectPhase.Baseline;
    /// <summary>The suspects: candidates [Lo, Hi). Each round switches off the first half.</summary>
    public int Lo { get; set; }
    public int Hi { get; set; }
    public ObjectBisectRound? Pending { get; set; }
    public List<ObjectBisectRound> History { get; set; } = [];
    /// <summary>Every round plugin written for this hunt.</summary>
    public List<string> Written { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    public ObjectBisectResult? Result { get; set; }
    public string Created { get; set; } = "";
    public string Updated { get; set; } = "";

    [JsonIgnore] public bool Done => Phase == ObjectBisectPhase.Done;
}

/// <summary>What --start reads from the load order: the cell and its candidates, or why there is none.</summary>
public sealed class ObjectBisectScan
{
    public string? Error;
    public ulong Cell = XfixLoadOrder.None, World = XfixLoadOrder.None;
    public string? CellEditorId;
    public int CellPlugin = -1, WorldPlugin = -1;
    public List<ObjectBisectRef> Candidates = [];
    public int Deleted, Disabled, OtherSigs;
}

/// <summary>The round plugin before it is written: bytes, masters, the refs switched off (their raw FormIDs in the plugin)
/// and problems that stop it being written.</summary>
public sealed class ObjectBisectPluginPlan
{
    public byte[] Bytes = [];
    public List<string> Masters = [];
    public List<uint> Raw = [];
    public List<string> Refs = [];
    public List<string> LeftOut = [];
    public List<string> Notes = [];
    public List<string> Problems = [];
    public int HedrCount;
    public bool Esl;
}

public sealed class ObjectBisectVerify
{
    public List<string> Problems = [], Passed = [];
    public int Records, Groups, Refs;
    public uint? HedrCount;
    public List<string> Masters = [];
    public bool Ok => Problems.Count == 0;

    public JsonObject Json() => new()
    {
        ["ok"] = Ok, ["records"] = Records, ["groups"] = Groups, ["refs"] = Refs, ["hedrCount"] = HedrCount,
        ["masters"] = new JsonArray(Masters.Select(m => (JsonNode)m).ToArray()),
        ["problems"] = new JsonArray(Problems.Select(m => (JsonNode)m).ToArray()),
        ["passed"] = new JsonArray(Passed.Select(m => (JsonNode)m).ToArray()),
    };
}

/// <summary>Duke's Cell Bisect (PORTS P4), object level: one cell freezes or breaks, and the placed objects in it are
/// halved round by round to the one that does it. The candidates are the cell's winning placed refs (REFR, ACHR, PGRE,
/// PMIS, PARW, PBEA, PFLA, PCON, PBAR, PHZD) that are not deleted and not already Initially Disabled, sorted by load-order
/// FormID as Duke sorts them, so both name the same object in the same number of rounds (ceil(log2 n)). Each round's
/// test plugin, "Concord - Cell Bisect.esp", overrides the round's half with Initially Disabled set; it is written only to
/// the path given and REPLACED each round. Concord never installs it and never touches the MO2 profile or plugins.txt:
/// the user enables it, loads the cell and answers good (the cell worked) or bad (the problem showed). The plugin-level
/// bisect (CellBisect, concord bisect cell) is a different tool.</summary>
public static class CellObjectBisect
{
    public const string PluginName = "Concord - Cell Bisect.esp";
    public const string Marker = "Concord cell bisect round plugin";
    public static readonly string[] RefSigs = ["REFR", "ACHR", "PGRE", "PMIS", "PARW", "PBEA", "PFLA", "PCON", "PBAR", "PHZD"];

    private static uint S(string s) => EspRecords.Sig(s);
    private static readonly HashSet<uint> RefSet = RefSigs.Select(EspRecords.Sig).ToHashSet();
    /// <summary>Placed-object signatures that are not Duke's (xEdit lists ACRE among refs): counted, never switched off.</summary>
    private static readonly HashSet<uint> OtherRefs = [S("ACRE")];
    private static readonly uint Edid = S("EDID"), Name = S("NAME"), Xesp = S("XESP"), Data = S("DATA"), Xscl = S("XSCL");
    /// <summary>The ref fields the round's override keeps (as the UDR writer does): a disabled object needs no more, and
    /// without its own enable parent the Initially Disabled flag is what decides.</summary>
    private static readonly HashSet<uint> RefKeep = [Edid, Name, Xscl, Data];

    public static string DefaultFile(string stateDir, string cell) =>
        Path.Combine(stateDir, "bisect", "objects", Regex.Replace(cell.Trim(), @"[^\w\-]+", "_"), "state.json");

    public static ObjectBisectState? Load(string path) => File.Exists(path) ? Json.Read<ObjectBisectState>(path) : null;

    /// <summary>Why the file at path may not be read or written as a hunt's state (it exists and is not one: damaged, or
    /// another file named by --state), or null. Such a file is never overwritten.</summary>
    public static string? NotAHunt(string path)
    {
        if (!File.Exists(path)) return null;
        try { return Load(path) is { CellFormId.Length: > 0, Candidates: not null } ? null : $"{path} is not an object hunt's state file: it is never overwritten"; }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return $"{path} cannot be read as an object hunt's state file ({e.Message.Split(" - ")[0]}): it is never overwritten";
        }
    }

    public static void Save(string path, ObjectBisectState s)
    {
        s.Updated = Now();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Json.Write(path, s);
    }

    private static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>The rounds a hunt over n objects takes after the baseline: ceil(log2 n).</summary>
    public static int ExpectedRounds(int n) => n <= 1 ? 0 : (int)Math.Ceiling(Math.Log2(n));

    /// <summary>A load-order FormID (8 hex digits, xEdit's), houseCARL's 6 hex digits + ":Plugin.esp", or null.</summary>
    public static ulong KeyOf(XfixLoadOrder lo, string id)
    {
        id = id.Trim();
        var hc = Regex.Match(id, @"^(?:0x)?([0-9A-Fa-f]{1,6}):(.+)$");
        if (hc.Success)
        {
            var p = lo.IndexOf(hc.Groups[2].Value.Trim());
            return p < 0 ? XfixLoadOrder.None : XfixLoadOrder.Key(p, uint.Parse(hc.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }
        var m = Regex.Match(id, @"^(?:0x)?([0-9A-Fa-f]{8})$");
        if (!m.Success) return XfixLoadOrder.None;
        var v = uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        foreach (var pl in lo.Plugins)
        {
            if (pl.Light && (v & 0xFFFFF000) == pl.LoadOrderPrefix) return XfixLoadOrder.Key(pl.Index, v & 0xFFF);
            if (!pl.Light && (v & 0xFF000000) == pl.LoadOrderPrefix && v >> 24 != 0xFE) return XfixLoadOrder.Key(pl.Index, v);
        }
        return XfixLoadOrder.None;
    }

    private static uint FormValue(XfixLoadOrder lo, ulong key) => uint.Parse(lo.FormKey(key), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>Finds the cell (a FormID, a houseCARL id, an interior's editor ID, or WORLD:X,Y / X,Y for an exterior) and
    /// its candidates. Two passes over the plugins: the cells and worldspaces, then the placed objects.</summary>
    public static ObjectBisectScan Scan(XfixLoadOrder lo, string cell, Action<string>? say = null)
    {
        var scan = new ObjectBisectScan();
        var wanted = KeyOf(lo, cell);
        var grid = Regex.Match(cell.Trim(), @"^(?:(?<w>[A-Za-z_]\w*)\s*[: ]\s*)?(?<x>-?\d+)\s*[, ]\s*(?<y>-?\d+)$");
        // pass 1: the winning version of every cell and worldspace
        var cells = new Dictionary<ulong, (int P, string Edid, ulong World, (int, int)? Grid, bool Deleted)>();
        var worlds = new Dictionary<ulong, (int P, string Edid)>();
        say?.Invoke($"reading the cells of {lo.Plugins.Count:N0} plugins");
        lo.Walk(s => s == EspRecords.Cell || s == EspRecords.Wrld, (p, r) =>
        {
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None || r.Partial && (cells.ContainsKey(key) || worlds.ContainsKey(key))) return;
            if (r.Sig == EspRecords.Wrld) { worlds[key] = (p, r.Text(Edid)); return; }
            var world = r.ParentWorld == 0 ? XfixLoadOrder.None : lo.Resolve(p, r.ParentWorld);
            cells[key] = (p, r.Text(Edid), world, world == XfixLoadOrder.None ? null : UdrPatchWriter.GridOf(r), r.Deleted);
        });
        ulong target = XfixLoadOrder.None;
        if (wanted != XfixLoadOrder.None && cells.ContainsKey(wanted)) target = wanted;
        else if (grid.Success)
        {
            var w = grid.Groups["w"].Success ? grid.Groups["w"].Value : "Tamriel";
            var xy = (int.Parse(grid.Groups["x"].Value, CultureInfo.InvariantCulture), int.Parse(grid.Groups["y"].Value, CultureInfo.InvariantCulture));
            var hits = cells.Where(c => c.Value.Grid == xy && c.Value.World != XfixLoadOrder.None && worlds.TryGetValue(c.Value.World, out var wr) &&
                                        wr.Edid.Equals(w, StringComparison.OrdinalIgnoreCase)).Select(c => c.Key).ToList();
            if (hits.Count == 1) target = hits[0];
        }
        else
        {
            var hits = cells.Where(c => c.Value.Edid.Equals(cell.Trim(), StringComparison.OrdinalIgnoreCase)).Select(c => c.Key).ToList();
            if (hits.Count > 1) { scan.Error = $"{hits.Count} cells have the editor ID '{cell}': name it by FormID ({string.Join(", ", hits.Select(lo.FormKey))})"; return scan; }
            if (hits.Count == 1) target = hits[0];
        }
        if (target == XfixLoadOrder.None)
        {
            scan.Error = $"no cell '{cell}' in these {lo.Plugins.Count} plugins (a FormID like 0001A26F, an id like 01A26F:Skyrim.esm, an interior's editor ID, or WORLD:X,Y)";
            return scan;
        }
        var ci = cells[target];
        if (ci.Deleted) { scan.Error = $"the cell {lo.FormKey(target)} is deleted in {lo.Plugins[ci.P].Name}, the plugin that wins it"; return scan; }
        scan.Cell = target;
        scan.CellPlugin = ci.P;
        scan.CellEditorId = ci.Edid.Length > 0 ? ci.Edid : null;
        if (ci.World != XfixLoadOrder.None)
        {
            if (!worlds.TryGetValue(ci.World, out var wr)) { scan.Error = $"the worldspace of cell {lo.FormKey(target)} is not in these plugins"; return scan; }
            scan.World = ci.World;
            scan.WorldPlugin = wr.P;
        }

        // pass 2: the winning version of every ref that is (or was) in the cell, and every ref's enable parent
        say?.Invoke($"reading the placed objects of {lo.Plugins.Count:N0} plugins");
        var winners = new Dictionary<ulong, (int P, EspRecord R, ulong Parent)>();
        var parents = new Dictionary<ulong, ulong>();
        lo.Walk(s => RefSet.Contains(s) || OtherRefs.Contains(s), (p, r) =>
        {
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            var parent = r.ParentCell == 0 ? XfixLoadOrder.None : lo.Resolve(p, r.ParentCell);
            if (parent == target || winners.ContainsKey(key)) winners[key] = (p, r, parent);
            if (r.Sub(Xesp) is { Length: >= 4 } x && lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(x.Span)) is var ep && ep != XfixLoadOrder.None)
                parents[key] = ep;
            else parents.Remove(key);
        });
        var children = parents.GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).OrderBy(k => FormValue(lo, k)).ToList());
        var skyrim = lo.IndexOf("Skyrim.esm");
        var markers = skyrim < 0 ? [] : new HashSet<ulong> { XfixLoadOrder.Key(skyrim, 0x3B), XfixLoadOrder.Key(skyrim, 0x34) };
        var list = new List<(uint Order, ObjectBisectRef Ref)>();
        foreach (var (key, (p, r, parent)) in winners)
        {
            if (parent != target) continue;
            if (OtherRefs.Contains(r.Sig)) { scan.OtherSigs++; continue; }
            if (r.Deleted) { scan.Deleted++; continue; }
            if (r.InitiallyDisabled) { scan.Disabled++; continue; }
            var b = r.Sub(Name) is { Length: >= 4 } n ? lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(n.Span)) : XfixLoadOrder.None;
            var kids = children.GetValueOrDefault(key) ?? [];
            list.Add((FormValue(lo, key), new ObjectBisectRef
            {
                FormId = lo.FormKey(key), Id = lo.HouseCarlId(key), Sig = r.Signature, Plugin = lo.Plugins[p].Name,
                Base = b == XfixLoadOrder.None ? null : lo.FormKey(b), EditorId = r.Text(Edid) is { Length: > 0 } e ? e : null,
                Group = r.ChildGroup is 8 or 10 ? r.ChildGroup : 9,
                EnableParent = parents.TryGetValue(key, out var ep) ? lo.FormKey(ep) : null,
                Children = kids.Count, ChildIds = kids.Take(10).Select(lo.FormKey).ToList(), Marker = markers.Contains(b),
            }));
        }
        scan.Candidates = list.OrderBy(x => x.Order).Select(x => x.Ref).ToList();
        return scan;
    }

    /// <summary>A new hunt from a scan: the baseline round (every object on) is pending; no objects: inconclusive at once.</summary>
    public static ObjectBisectState Start(XfixLoadOrder lo, ObjectBisectScan scan, string cell)
    {
        var s = new ObjectBisectState
        {
            Cell = cell, CellFormId = lo.FormKey(scan.Cell), CellId = lo.HouseCarlId(scan.Cell), CellEditorId = scan.CellEditorId,
            CellPlugin = lo.Plugins[scan.CellPlugin].Name,
            WorldId = scan.World == XfixLoadOrder.None ? null : lo.HouseCarlId(scan.World),
            WorldPlugin = scan.WorldPlugin < 0 ? null : lo.Plugins[scan.WorldPlugin].Name,
            Plugins = lo.Plugins.Select(p => new ObjectBisectPlugin { Name = p.Name, Path = p.Path }).ToList(), NoLight = !lo.TakesLight,
            Candidates = scan.Candidates, SkippedDeleted = scan.Deleted, SkippedDisabled = scan.Disabled, SkippedOtherSigs = scan.OtherSigs,
            Lo = 0, Hi = scan.Candidates.Count, Created = Now(),
        };
        if (s.Candidates.Count == 0)
            Finish(s, ObjectBisectStatus.Inconclusive, "no-objects", null,
                $"{CellName(s)} has no placed object that is not deleted or already disabled: there is nothing to switch off.");
        else
            s.Pending = new ObjectBisectRound { Number = 0, Phase = ObjectBisectPhase.Baseline, Lo = 0, Hi = 0, Suspects = s.Candidates.Count };
        return s;
    }

    public static string CellName(ObjectBisectState s) => s.CellEditorId is { Length: > 0 } e ? $"{e} ({s.CellFormId})" : $"cell {s.CellFormId}";

    /// <summary>Records the answer to the pending round and plans the next. good: the cell worked; bad: the problem showed.</summary>
    public static ObjectBisectRound Answer(ObjectBisectState s, bool good)
    {
        if (s.Done || s.Pending is not { } r) throw new InvalidOperationException($"the hunt is over ({s.Status})");
        r.Answer = good ? "good" : "bad";
        r.Answered = Now();
        s.History.Add(r);
        s.Pending = null;
        if (r.Phase == ObjectBisectPhase.Baseline)
        {
            if (good)
            {
                Finish(s, ObjectBisectStatus.Inconclusive, "not-reproduced", null,
                    $"With every object on, {CellName(s)} worked: the problem did not show, so halving cannot find it. Make sure it shows " +
                    "every time (same save, same way in) and start again.");
                return r;
            }
            s.Phase = ObjectBisectPhase.Search;
        }
        else if (good) s.Hi = r.Hi;   // the problem went away with [Lo, Hi) off: it is one of them
        else s.Lo = r.Hi;             // it showed with them off: it is one of the rest
        if (s.Hi - s.Lo <= 1)
        {
            var c = s.Candidates[s.Lo];
            Finish(s, ObjectBisectStatus.Isolated, "isolated", c,
                $"Culprit: {c.Describe()} after {s.History.Count(h => h.Phase == ObjectBisectPhase.Search)} round(s).");
            return r;
        }
        var mid = s.Lo + (s.Hi - s.Lo + 1) / 2;
        s.Pending = new ObjectBisectRound { Number = s.History.Count, Phase = ObjectBisectPhase.Search, Lo = s.Lo, Hi = mid, Suspects = s.Hi - s.Lo };
        return r;
    }

    private static void Finish(ObjectBisectState s, ObjectBisectStatus status, string kind, ObjectBisectRef? culprit, string say)
    {
        s.Status = status;
        s.Phase = ObjectBisectPhase.Done;
        s.Pending = null;
        s.Result = new ObjectBisectResult { Kind = kind, Culprit = culprit?.FormId, Say = say, EnableParentNote = culprit == null ? null : EnableParentNote(culprit) };
    }

    /// <summary>Duke's note when the hunt ends on an enable-parent marker or a ref other refs are enabled through.</summary>
    public static string? EnableParentNote(ObjectBisectRef c)
    {
        if (c.Children == 0 && !c.Marker) return null;
        var kids = c.Children > 0
            ? $"{c.Children} other object(s) have it as enable parent ({string.Join(", ", c.ChildIds)}{(c.Children > c.ChildIds.Count ? ", ..." : "")})"
            : "it looks like an enable-parent marker (its base is an XMarker)";
        return $"Note: {c.FormId} is an enable parent: {kids}. Switching it off switches its children off too, so the trouble may be one " +
               "of those children rather than the marker itself; and a child whose marker stays on can stay visible even when it " +
               "is disabled on its own. Check the children (or hunt again in a copy with the marker's children as the candidates).";
    }

    /// <summary>Ends the hunt early. Concord installed nothing, so the rollback is what the user put in place by hand.</summary>
    public static void Stop(ObjectBisectState s, string? note = null)
    {
        var rb = s.Written.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists)
            .Select(w => $"switch off / remove {Path.GetFileName(w)} from the load order if you enabled it, then delete {w}").ToList();
        rb.Add("nothing else: Concord never changed the MO2 profile, plugins.txt or any input plugin");
        s.Status = ObjectBisectStatus.Aborted;
        s.Phase = ObjectBisectPhase.Done;
        s.Pending = null;
        s.Result = new ObjectBisectResult
        {
            Kind = "aborted", RollBack = rb,
            Say = $"Stopped after {s.History.Count} answer(s) with {s.Hi - s.Lo} of {s.Candidates.Count} objects still suspect." + (note is { Length: > 0 } n ? $" ({n})" : ""),
        };
    }

    /// <summary>"Round 3: 64 of 128 objects off; answer good or bad".</summary>
    public static string Progress(ObjectBisectState s)
    {
        if (s.Pending is not { } r) return s.Result?.Say ?? s.Status.ToString();
        if (r.Phase == ObjectBisectPhase.Baseline)
            return $"Baseline: all {s.Candidates.Count} objects on (no round plugin); load {CellName(s)}: answer bad if the problem shows, good if it does not";
        var left = ExpectedRounds(r.Suspects);
        return $"Round {r.Number}: {r.Off} of {r.Suspects} objects off; answer good or bad (about {left} round(s) left, this one included)";
    }

    public static List<ObjectBisectRef> Disabled(ObjectBisectState s) =>
        s.Pending is { } r ? s.Candidates.GetRange(r.Lo, r.Off) : [];

    public static string Render(ObjectBisectState s)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Object hunt in {CellName(s)}: {s.Candidates.Count} object(s) (left out: {s.SkippedDeleted} deleted, {s.SkippedDisabled} already disabled, " +
                      $"{s.SkippedOtherSigs} of another kind); about {ExpectedRounds(s.Candidates.Count)} round(s) after the baseline");
        foreach (var h in s.History)
            sb.AppendLine(h.Phase == ObjectBisectPhase.Baseline ? $"  baseline: all on -> {h.Answer}" : $"  round {h.Number}: {h.Off} of {h.Suspects} off -> {h.Answer}");
        if (s.Done)
        {
            sb.AppendLine($"{s.Status}: {s.Result?.Say}");
            if (s.Result?.EnableParentNote is { } n) sb.AppendLine(n);
            foreach (var r in s.Result?.RollBack ?? []) sb.AppendLine("  roll back: " + r);
        }
        else
        {
            sb.AppendLine(Progress(s));
            sb.AppendLine("  good = the cell loaded and behaved; bad = it froze, crashed or broke as before");
        }
        return sb.ToString();
    }

    public static JsonObject ToJson(ObjectBisectState s)
    {
        var culprit = s.Result?.Culprit is { } cf ? s.Candidates.FirstOrDefault(c => c.FormId == cf) : null;
        return new JsonObject
        {
            ["cell"] = s.Cell, ["cellFormId"] = s.CellFormId, ["cellId"] = s.CellId, ["cellEditorId"] = s.CellEditorId,
            ["status"] = s.Status.ToString(), ["phase"] = s.Phase.ToString(),
            ["candidates"] = s.Candidates.Count, ["suspects"] = s.Hi - s.Lo,
            ["skipped"] = new JsonObject { ["deleted"] = s.SkippedDeleted, ["disabled"] = s.SkippedDisabled, ["otherSigs"] = s.SkippedOtherSigs },
            ["expectedRounds"] = ExpectedRounds(s.Candidates.Count),
            ["roundsAnswered"] = s.History.Count(h => h.Phase == ObjectBisectPhase.Search),
            ["pending"] = s.Pending is { } r ? new JsonObject
            {
                ["number"] = r.Number, ["phase"] = r.Phase.ToString(), ["off"] = r.Off, ["suspects"] = r.Suspects,
                ["disabled"] = new JsonArray(Disabled(s).Select(c => (JsonNode)c.FormId).ToArray()),
            } : null,
            ["history"] = new JsonArray(s.History.Select(h => (JsonNode)new JsonObject
                { ["number"] = h.Number, ["phase"] = h.Phase.ToString(), ["off"] = h.Off, ["suspects"] = h.Suspects, ["answer"] = h.Answer, ["plugin"] = h.Plugin }).ToArray()),
            ["result"] = s.Result is { } res ? new JsonObject
            {
                ["kind"] = res.Kind, ["culprit"] = res.Culprit, ["say"] = res.Say, ["enableParentNote"] = res.EnableParentNote,
                ["culpritRef"] = culprit == null ? null : new JsonObject
                {
                    ["formId"] = culprit.FormId, ["id"] = culprit.Id, ["sig"] = culprit.Sig, ["plugin"] = culprit.Plugin, ["base"] = culprit.Base,
                    ["editorId"] = culprit.EditorId, ["enableParent"] = culprit.EnableParent, ["children"] = culprit.Children, ["marker"] = culprit.Marker,
                },
                ["rollBack"] = new JsonArray(res.RollBack.Select(x => (JsonNode)x).ToArray()),
            } : null,
            ["say"] = s.Done ? s.Result?.Say : Progress(s),
            ["written"] = new JsonArray(s.Written.Select(w => (JsonNode)w).ToArray()),
            ["notes"] = new JsonArray(s.Notes.Select(n => (JsonNode)n).ToArray()),
        };
    }

    /// <summary>The plugins of the hunt as a load order, the round plugin itself left out.</summary>
    public static XfixLoadOrder Order(ObjectBisectState s) =>
        XfixLoadOrder.Build(s.Plugins.Where(p => !IsRoundPlugin(p.Name)).Select(p => (p.Name, p.Path)), !s.NoLight);

    public static bool IsRoundPlugin(string name) => name.Equals(PluginName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The refusal in plain words, or null when outPath may be written: .esp / .esl, not an input plugin or the
    /// name of one, in an existing folder, and new unless replace is given and the file there is a round plugin of
    /// Concord's own (it is replaced each round; nothing else is ever overwritten).</summary>
    public static string? Refusal(string outPath, XfixLoadOrder lo, bool replace)
    {
        var full = Path.GetFullPath(outPath);
        if (lo.Plugins.Any(p => p.Path.Length > 0 && string.Equals(Path.GetFullPath(p.Path), full, StringComparison.OrdinalIgnoreCase)))
            return $"{outPath} is one of the input plugins: the round plugin is always a file of its own, input plugins are never edited";
        if (Path.GetExtension(outPath).ToLowerInvariant() is not (".esp" or ".esl")) return $"--out must end in .esp or .esl, or be a folder (got '{Path.GetFileName(outPath)}')";
        var name = Path.GetFileName(outPath);
        if (lo.IndexOf(name) >= 0 || lo.Plugins.Any(p => p.MasterNames.Any(m => m.Equals(name, StringComparison.OrdinalIgnoreCase))))
            return $"{name} is the name of a plugin in this load order: pick another name";
        if (Path.GetDirectoryName(full) is { } dir && !Directory.Exists(dir)) return $"no folder {dir}";
        if (File.Exists(full))
        {
            if (!replace) return $"{outPath} already exists: add --replace to swap in this round's plugin (only a round plugin Concord wrote is ever replaced)";
            if (!IsOwnRoundPlugin(full)) return $"{outPath} is not a round plugin Concord wrote: it is never overwritten, pick another path";
        }
        return null;
    }

    /// <summary>The file's TES4 header says it is a Concord round plugin (CNAM Concord, SNAM starting with the marker).</summary>
    public static bool IsOwnRoundPlugin(string path)
    {
        try
        {
            var b = File.ReadAllBytes(path);
            if (b.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(b) != EspRecords.Tes4) return false;
            var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)), (uint)(b.Length - 24));
            var subs = new EspRecord { Sig = EspRecords.Tes4, Body = b.AsSpan(24, size).ToArray() };
            return subs.Text(S("CNAM")) == UdrPatchWriter.Author && subs.Text(S("SNAM")).StartsWith(Marker, StringComparison.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Builds the pending round's plugin: an override of each object switched off this round (EDID, NAME, XSCL and
    /// DATA kept, Initially Disabled set, position unchanged), inside a copy of the cell (and worldspace) as it wins, the
    /// FormIDs moved onto the plugin's own master list (only the plugins named).</summary>
    public static ObjectBisectPluginPlan BuildRoundPlugin(XfixLoadOrder lo, ObjectBisectState s, bool esl = false)
    {
        var plan = new ObjectBisectPluginPlan { Esl = esl };
        if (s.Pending is not { Phase: ObjectBisectPhase.Search } round) { plan.Problems.Add("no round with objects to switch off is pending"); return plan; }
        var cellKey = KeyOf(lo, s.CellId);
        var worldKey = s.WorldId == null ? XfixLoadOrder.None : KeyOf(lo, s.WorldId);
        if (cellKey == XfixLoadOrder.None || (s.WorldId != null && worldKey == XfixLoadOrder.None))
        {
            plan.Problems.Add($"the plugin defining {s.CellId} is no longer in the load order: start the hunt again");
            return plan;
        }
        var off = Disabled(s);
        var want = new Dictionary<ulong, (ObjectBisectRef Ref, int Source)>();
        foreach (var c in off)
        {
            var k = KeyOf(lo, c.Id);
            var p = lo.IndexOf(c.Plugin);
            if (k == XfixLoadOrder.None || p < 0) plan.Problems.Add($"{c.Describe()}: its plugin is no longer in the load order");
            else want[k] = (c, p);
        }
        var cellP = lo.IndexOf(s.CellPlugin);
        var worldP = s.WorldPlugin == null ? -1 : lo.IndexOf(s.WorldPlugin);
        if (cellP < 0 || (s.WorldPlugin != null && worldP < 0)) plan.Problems.Add("the plugin that wins the cell (or its worldspace) is no longer in the load order");
        if (plan.Problems.Count > 0) return plan;

        // read only the plugins that hold the versions needed
        var src = new Dictionary<ulong, EspRecord>();
        EspRecord? cellRec = null, worldRec = null;
        foreach (var p in want.Values.Select(w => w.Source).Append(cellP).Append(worldP).Where(p => p >= 0).Distinct().Order())
        {
            var pi = p;
            if (!EspRecords.Walk(lo.Plugins[p].Path, x => RefSet.Contains(x) || x == EspRecords.Cell || x == EspRecords.Wrld, r =>
                {
                    var key = lo.Resolve(pi, r.FormId);
                    if (r.Sig == EspRecords.Cell) { if (pi == cellP && key == cellKey) cellRec = r; }
                    else if (r.Sig == EspRecords.Wrld) { if (pi == worldP && key == worldKey) worldRec = r; }
                    else if (want.TryGetValue(key, out var w) && w.Source == pi && lo.Resolve(pi, r.ParentCell) == cellKey) src[key] = r;
                }))
                plan.Problems.Add($"{lo.Plugins[p].Name} could not be read to its end");
        }
        foreach (var (k, (c, _)) in want)
            if (!src.ContainsKey(k)) plan.Problems.Add($"{c.Describe()}: not found in {c.Plugin} in this cell any more (the load order changed since --start?)");
            else if (src[k].Deleted || src[k].InitiallyDisabled) plan.Problems.Add($"{c.Describe()}: now deleted or disabled in {c.Plugin} (the load order changed since --start?)");
        if (cellRec == null) plan.Problems.Add($"the cell record {s.CellFormId} was not found in {s.CellPlugin}");
        if (worldKey != XfixLoadOrder.None && worldRec == null) plan.Problems.Add($"the worldspace record was not found in {s.WorldPlugin}");
        if (plan.Problems.Count > 0) return plan;

        // the records, their FormIDs resolved through the plugin each was read from
        var refs = new List<(UdrPatchWriter.Rec Rec, int Group)>();
        var leftOut = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (k, (c, p)) in want.OrderBy(w => FormValue(lo, w.Key)))
        {
            var r = src[k];
            var fields = new List<UdrPatchWriter.Field>();
            foreach (var (sig, d) in r.Subs())
            {
                if (!RefKeep.Contains(sig)) { leftOut.Add(EspRecords.SigName(sig)); continue; }
                fields.Add(new UdrPatchWriter.Field(sig, d.ToArray(), p, sig == Name && d.Length >= 4 ? [0] : []));
            }
            var flags = (r.Flags & ~(EspRecord.FlagDeleted | EspRecord.FlagCompressed)) | EspRecord.FlagInitiallyDisabled;
            refs.Add((new UdrPatchWriter.Rec(r.Sig, flags, k, p, fields, r.FormVersion, r.Version2), c.Group));
            plan.Refs.Add(c.FormId);
        }
        plan.LeftOut = [.. leftOut];
        if (leftOut.Count > 0)
            plan.Notes.Add($"the overrides keep EDID, NAME, XSCL and DATA and leave out {string.Join(", ", leftOut)} (a disabled object needs no more; " +
                           "without its own enable parent the Initially Disabled flag decides)");
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        var cell = UdrPatchWriter.Copy(lo, plan.Notes, cellP, cellRec!, cellKey, UdrPatchWriter.CellFids, UdrPatchWriter.CellPlain, unknown, "cell");
        var world = worldRec == null ? null : UdrPatchWriter.Copy(lo, plan.Notes, worldP, worldRec, worldKey, UdrPatchWriter.WorldFids, UdrPatchWriter.WorldPlain, unknown, "worldspace");
        if (unknown.Count > 0) plan.Notes.Add($"copied as they are (layout not known to hold no FormID): {string.Join(", ", unknown)}");
        var grid = world != null ? UdrPatchWriter.GridOf(cellRec!) : null;

        // masters: every plugin a written FormID names, in load order
        var used = new SortedSet<int>();
        var unresolved = 0;
        var all = refs.Select(x => x.Rec).Append(cell).Concat(world == null ? [] : [world]).ToList();
        foreach (var rec in all)
        {
            used.Add(XfixLoadOrder.PluginOf(rec.Key));
            foreach (var fl in rec.Fields)
                foreach (var o in fl.Fids)
                {
                    var raw = BinaryPrimitives.ReadUInt32LittleEndian(fl.Data.AsSpan(o));
                    if (raw == 0) continue;
                    var k = lo.Resolve(fl.Plugin, raw);
                    if (k == XfixLoadOrder.None) unresolved++; else used.Add(XfixLoadOrder.PluginOf(k));
                }
        }
        if (unresolved > 0) plan.Notes.Add($"{unresolved} FormID(s) point into a plugin that is not loaded: written as 0 (none)");
        plan.Masters = used.Select(i => lo.Plugins[i].Name).ToList();
        if (plan.Masters.Count > UdrPatchWriter.MaxMasters) { plan.Problems.Add($"the plugin would need {plan.Masters.Count} masters (at most {UdrPatchWriter.MaxMasters})"); return plan; }
        var slot = used.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => (uint)x.i);
        uint Raw(ulong k) => slot[XfixLoadOrder.PluginOf(k)] << 24 | XfixLoadOrder.ObjectOf(k);
        plan.Raw = refs.Select(x => Raw(x.Rec.Key)).ToList();

        // encode
        var count = 0;
        byte[] Record(UdrPatchWriter.Rec rec)
        {
            count++;
            using var body = new MemoryStream();
            foreach (var fl in rec.Fields)
            {
                var d = (byte[])fl.Data.Clone();
                foreach (var o in fl.Fids)
                {
                    var raw = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
                    var k = raw == 0 ? XfixLoadOrder.None : lo.Resolve(fl.Plugin, raw);
                    BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(o), k == XfixLoadOrder.None ? 0 : Raw(k));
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
        var cellRaw = Raw(cellKey);
        byte[][] CellWithChildren() =>
        [
            Record(cell),
            Group(cellRaw, 6, refs.GroupBy(x => x.Group).OrderBy(x => x.Key).Select(x => Group(cellRaw, x.Key, x.Select(y => Record(y.Rec)))).ToList()),
        ];
        byte[] top;
        if (world == null)
        {
            var obj = XfixLoadOrder.ObjectOf(cellKey);
            top = Group(EspRecords.Cell, 0, [Group(obj % 10, 2, [Group(obj / 10 % 10, 3, CellWithChildren())])]);
        }
        else
        {
            var wrec = Record(world);
            byte[] inner = grid is { } gd
                ? Group(UdrPatchWriter.GridLabel(gd.X >> 5, gd.Y >> 5), 4, [Group(UdrPatchWriter.GridLabel(gd.X >> 3, gd.Y >> 3), 5, CellWithChildren())])
                : CellWithChildren().SelectMany(x => x).ToArray();
            top = Group(EspRecords.Wrld, 0, [wrec, Group(Raw(worldKey), 1, [inner])]);
        }
        plan.HedrCount = count;
        using var hs = new MemoryStream();
        var hedr = new byte[12];
        BinaryPrimitives.WriteSingleLittleEndian(hedr, 1.71f);
        BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(4), (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(8), 0x800);   // the plugin defines no record of its own
        UdrPatchWriter.WriteSub(hs, S("HEDR"), hedr);
        UdrPatchWriter.WriteSub(hs, S("CNAM"), UdrPatchWriter.ZString(UdrPatchWriter.Author));
        UdrPatchWriter.WriteSub(hs, S("SNAM"), UdrPatchWriter.ZString(
            $"{Marker}: round {round.Number} of the object hunt in {CellName(s)}, {refs.Count} object(s) Initially Disabled. " +
            "A test plugin: never keep it in a real playthrough; remove it when the hunt is over."));
        foreach (var m in plan.Masters)
        {
            UdrPatchWriter.WriteSub(hs, S("MAST"), EspRecords.PluginNameBytes(m));
            UdrPatchWriter.WriteSub(hs, S("DATA"), new byte[8]);
        }
        using var ms = new MemoryStream();
        ms.Write(UdrPatchWriter.RecordBytes(EspRecords.Tes4, esl ? 0x200u : 0u, 0, hs.ToArray()));
        ms.Write(top);
        plan.Bytes = ms.ToArray();
        return plan;
    }

    /// <summary>Writes through a temporary file in the same folder; replaces only when asked (the refusal has checked the
    /// file there is Concord's own round plugin).</summary>
    public static void Write(string outPath, byte[] bytes, bool replace)
    {
        var full = Path.GetFullPath(outPath);
        var tmp = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, full, overwrite: replace);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    /// <summary>Re-reads a round plugin: the TES4 header (HEDR, each master with its DATA, the record count), every group,
    /// record and subrecord size byte for byte to the end of the file, the cell's children inside their cell, overrides
    /// only, and exactly the expected refs (raw FormIDs), each Initially Disabled, not Deleted, with its base object.</summary>
    public static ObjectBisectVerify Verify(byte[] b, IReadOnlyCollection<uint> expected)
    {
        var v = new ObjectBisectVerify();
        if (b.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(b) != EspRecords.Tes4) { v.Problems.Add("no TES4 header: not a Skyrim plugin"); return v; }
        var hsize = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4));
        if (24 + (long)hsize > b.Length) { v.Problems.Add($"the TES4 header says {hsize} bytes, only {b.Length - 24} follow"); return v; }
        var hsubs = Subs(b.AsSpan(24, (int)hsize), out var herr);
        if (herr != null) v.Problems.Add("TES4 header framing: " + herr);
        for (var i = 0; i < hsubs.Count; i++)
        {
            var (sig, d) = hsubs[i];
            if (sig == S("HEDR"))
            {
                if (d.Length != 12) v.Problems.Add($"HEDR is {d.Length} bytes, not 12");
                else v.HedrCount = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4));
            }
            else if (sig == S("MAST"))
            {
                v.Masters.Add(EspRecords.PluginName(d));
                if (i + 1 >= hsubs.Count || hsubs[i + 1].Sig != Data || hsubs[i + 1].Data.Length != 8)
                    v.Problems.Add($"master {EspRecords.PluginName(d)} has no 8-byte DATA after it");
            }
        }
        if (v.HedrCount == null) v.Problems.Add("no HEDR in the TES4 header");
        if (v.Masters.Count == 0) v.Problems.Add("no masters: an override plugin names the plugins it overrides");
        var seen = new List<uint>();
        var before = v.Problems.Count;
        Walk(b, 24 + (int)hsize, b.Length, null, v, seen);
        if (v.Problems.Count == before) v.Passed.Add($"every group, record and subrecord size matches byte for byte ({v.Groups} groups, {v.Records} records)");
        if (v.HedrCount is { } hc)
        {
            if (hc != v.Records + v.Groups) v.Problems.Add($"HEDR counts {hc} records and groups, the file holds {v.Records + v.Groups}");
            else v.Passed.Add($"HEDR record count {hc} matches the file");
        }
        var want = expected.ToHashSet();
        var missing = want.Except(seen).ToList();
        var extra = seen.Except(want).ToList();
        var twice = seen.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (missing.Count > 0) v.Problems.Add($"{missing.Count} object(s) of this round are not in the plugin: {string.Join(", ", missing.Take(10).Select(x => x.ToString("X8")))}");
        if (extra.Count > 0) v.Problems.Add($"{extra.Count} object(s) in the plugin are not in this round: {string.Join(", ", extra.Take(10).Select(x => x.ToString("X8")))}");
        if (twice.Count > 0) v.Problems.Add($"{twice.Count} object(s) are written twice");
        if (missing.Count == 0 && extra.Count == 0 && twice.Count == 0) v.Passed.Add($"exactly the {want.Count} object(s) of this round are in the plugin");
        return v;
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

    private static void Walk(byte[] b, int pos, int end, (int Type, uint Label)? parent, ObjectBisectVerify v, List<uint> seen)
    {
        uint? lastCell = null;
        while (pos < end)
        {
            if (pos + 24 > end) { v.Problems.Add($"{end - pos} stray byte(s) at offset {pos}"); return; }
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 4));
            if (sig == EspRecords.Grup)
            {
                v.Groups++;
                var label = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
                var type = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(pos + 12));
                if (size < 24 || pos + (long)size > end) { v.Problems.Add($"group at offset {pos} (type {type}) says {size} bytes, its parent leaves {end - pos}"); return; }
                if (parent == null && type != 0) v.Problems.Add($"top-level group at offset {pos} has type {type}, not 0");
                if (type == 6 && lastCell != label) v.Problems.Add($"cell children group {label:X8} at offset {pos} does not follow its CELL record");
                if (type is 8 or 9 or 10 && (parent is not { Type: 6 } pp || pp.Label != label))
                    v.Problems.Add($"children group type {type} ({label:X8}) at offset {pos} is not inside its cell's children group");
                Walk(b, pos + 24, pos + (int)size, (type, label), v, seen);
                pos += (int)size;
                lastCell = null;
                continue;
            }
            if (pos + 24L + size > end) { v.Problems.Add($"{EspRecords.SigName(sig)} at offset {pos} says {size} bytes, its group leaves {end - pos - 24}"); return; }
            v.Records++;
            var name = EspRecords.SigName(sig);
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 8));
            var fid = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12));
            if ((fid >> 24) >= v.Masters.Count) v.Problems.Add($"{name} {fid:X8} is a record of the plugin's own: a round plugin only overrides");
            if ((flags & EspRecord.FlagDeleted) != 0) v.Problems.Add($"{name} {fid:X8} is marked Deleted (0x20)");
            var body = EspRecords.Body(b.AsSpan(pos + 24, (int)size), (flags & EspRecord.FlagCompressed) != 0);
            if (body == null) { v.Problems.Add($"{name} {fid:X8}: compressed data does not inflate"); pos += 24 + (int)size; continue; }
            var subs = Subs(body, out var err);
            if (err != null) v.Problems.Add($"{name} {fid:X8} subrecord framing: {err}");
            lastCell = sig == EspRecords.Cell ? fid : null;
            if (RefSet.Contains(sig))
            {
                v.Refs++;
                seen.Add(fid);
                if (parent is not { Type: 8 or 9 or 10 }) v.Problems.Add($"{name} {fid:X8} is not inside a cell's children group");
                if ((flags & EspRecord.FlagInitiallyDisabled) == 0) v.Problems.Add($"{name} {fid:X8} is not Initially Disabled (0x800)");
                if (!subs.Any(x => x.Sig == Name && x.Data.Length == 4)) v.Problems.Add($"{name} {fid:X8} has no base object (NAME)");
            }
            pos += 24 + (int)size;
        }
    }

    /// <summary>The plain words that go with every round plugin: Concord wrote a file, the user installs it.</summary>
    public static string InstallWords(string path) =>
        $"Concord wrote the round plugin to {path} and did NOT install it: put it in a mod of its own in MO2 (replace last round's file), " +
        "enable it, load the cell on a test save (never a real playthrough), then answer --good or --bad. Concord never edits the MO2 " +
        "profile or plugins.txt for this hunt.";
}
