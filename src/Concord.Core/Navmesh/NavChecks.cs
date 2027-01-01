using System.Text.Json;

namespace Concord.Core.Navmesh;

public sealed class Finding
{
    public string Id = "";
    public required string Check, Sev, Code, What;
    public double Score;
    public bool Inherited;
    public Dictionary<string, object?> D = [];
    public string? S(string k) => D.GetValueOrDefault(k)?.ToString();
}

public sealed record Family(string Name, string Kind, string RetiredBy, List<string> Findings, List<string> Meshes);

/// <summary>The checks over a merged index (codes are stable: the vanilla baseline nets on them).
/// A integrity, B deleted still referenced, C portals, D unlinked seams, E NVMI, F doors / XNDP, H overlapping meshes
/// with provenance, K islands, P preferred pathing (NVPP), G goals (markers, load doors, furniture, idle markers, goal
/// file), Z vertices outside the z band (PORTS.md P6, the same +-30,000 rule as xfix z-range). Calibrated on the base game: NVMI flag 0x20 + island data is normal; NVMI neighbours = merged + preferred
/// lists; the NVPP check finds 0 broken paths on vanilla.</summary>
public sealed class NavChecker
{
    public static readonly Dictionary<string, int> SevRank = new() { ["crash"] = 0, ["bad"] = 1, ["path"] = 2, ["minor"] = 3, ["info"] = 4 };
    private static readonly Dictionary<string, double> SevScore = new() { ["crash"] = 1000, ["bad"] = 300, ["path"] = 100, ["minor"] = 10, ["info"] = 1 };
    private static readonly string[] SkipFurn = ["perch", "dragon", "hawk", "bird", "fish", "flying", "horse", "mount", "chicken", "dog",
        "skeever", "critter", "mudcrab", "slaughterfish"];
    public const float RetireDrop = 1000f, SunkAbs = -20000f, Bucket = 256f;

    public readonly NavIndex I;
    public readonly List<Finding> F = [];
    public readonly Dictionary<string, object> Stats = [];
    public readonly List<string> Timing = [];
    public Mesh[] Meshes = [];
    public Dictionary<FKey, int> MeshIx = [];
    public HashSet<FKey> Deleted = [];
    public Dictionary<FKey, string> Bad = [];
    public Dictionary<FKey, (int By, List<(int P, string State)> Chain)> Retired = [];
    public Dictionary<FKey, Provenance> BroughtBack = [];
    public Dictionary<FKey, NvmiWin> NvmiOf = [];
    public Dictionary<int, HashSet<int>> PortalTargets = [];   // mesh -> live meshes it has type-0 portals into
    public Dictionary<FKey, List<(int Mesh, int Tri)>> DoorTris = [];
    public Dictionary<(Space, (int, int)), FKey> ExtCell = [];
    public List<Family> Families = [];
    public NvppState? Nvpp;
    public List<Dictionary<string, object?>> GoalVerdicts = [];
    private Dictionary<(Space, int, int), List<(int M, int T)>> _grid = [];
    private Dictionary<(int, int), Finding> _over = [];
    private int[] _off = [];
    private int[] _uf = [];
    private HashSet<int> _worldMain = [];
    private Dictionary<int, int> _compSize = [];
    private Dictionary<Space, Dictionary<int, int>> _spaceComp = [];
    private readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();

    public sealed record Provenance(int RetiredBy, int LastRetired, int? BackBy, int Winner, int Dz, List<(int P, string State)> Chain);
    public sealed record NvmiWin(int P, Nvmi E, FKey?[] Merged, FKey?[] Preferred, FKey?[] Doors, FKey? World);

    public NavChecker(NavIndex i) { I = i; }

    private void Tick(string s) => Timing.Add($"{s} {_sw.Elapsed.TotalSeconds:0.0}s");

    private Finding Add(string check, string sev, string code, string what, params (string K, object? V)[] kv)
    {
        var f = new Finding { Check = check, Sev = sev, Code = code, What = what };
        foreach (var (k, v) in kv) f.D[k] = v;
        F.Add(f);
        return f;
    }

    public string P(int p) => I.Name(p);
    public string K(FKey? k) => I.K(k);

    public string SpaceName(Space? sp, (int X, int Y)? grid = null)
    {
        if (sp is not { } s) return "?";
        if (!s.Interior)
        {
            var w = I.WorldEdid.GetValueOrDefault(s.Key) ?? K(s.Key);
            string? ed = null;
            if (grid is { } g && ExtCell.TryGetValue((s, g), out var ck)) ed = I.Cells[ck].Edid;
            return $"{w}{(grid is { } gg ? $" {gg.X},{gg.Y}" : "")}{(ed != null ? " " + ed : "")}";
        }
        var c = I.Cells.GetValueOrDefault(s.Key);
        return $"{c?.Edid ?? "interior"} [{K(s.Key)}]";
    }

    private List<string> Stack(FKey k) => I.Navm.TryGetValue(k, out var st) ? st.Select(v => P(v.P)).ToList() : [];

    // ============================================================================================================
    public void Run(string? goalsFile = null)
    {
        Prepare();
        ZBand();
        Integrity();
        Links();
        NvmiChecks();
        Doors();
        Seams();
        Overlaps();
        NvppCheck();
        AssignIds();
        GraphAndGoals(goalsFile);
        AssignIds();
        Score();
        Families = MakeFamilies();
        Stats["findings"] = F.Count;
    }

    private void Prepare()
    {
        var meshes = new List<Mesh>();
        foreach (var (k, st) in I.Navm)
        {
            if (st[^1].Deleted) { Deleted.Add(k); continue; }
            var m = I.Live(k, out var err);
            if (m == null) { Bad[k] = err ?? "unreadable"; continue; }
            meshes.Add(m);
        }
        Meshes = meshes.ToArray();
        for (var i = 0; i < Meshes.Length; i++) MeshIx[Meshes[i].Key] = i;
        foreach (var (ck, c) in I.Cells)
            if (c.World is { } w && c.Grid is { } g) ExtCell[(new Space(false, w), g)] = ck;
        Tick($"parsed {Meshes.Length} live winners, {Deleted.Count} deleted, {Bad.Count} unreadable");

        // provenance
        foreach (var (k, st) in I.Navm)
        {
            NavSummary? b = null;
            var chain = new List<(int P, string State, NavSummary? S)>();
            foreach (var v in st)
            {
                var s = v.Rec.Summary;
                if (v.Deleted) { chain.Add((v.P, "deleted", null)); continue; }
                if (s == null) { chain.Add((v.P, "bad", null)); continue; }
                b ??= s;
                var drop = b.ZMed - s.ZMed;
                var sunk = s.ZMax < SunkAbs || s.Tris == 0 ||
                           (drop >= RetireDrop && s.ZMax < b.ZMax - RetireDrop) ||
                           (drop >= 250 && b.PortalEdges > 0 && s.PortalEdges <= b.PortalEdges * 0.5);
                chain.Add((v.P, sunk ? "retired" : "live", s));
            }
            if (chain.Count == 0) continue;
            var plain = chain.Select(c => (c.P, c.State)).ToList();
            if (chain[^1].State == "retired")
                Retired[k] = (chain.First(c => c.State == "retired").P, plain);
            else if (chain[^1].State == "live")
            {
                var ri = Enumerable.Range(0, chain.Count).Where(j => chain[j].State == "retired").ToList();
                if (ri.Count > 0)
                {
                    var last = ri[^1];
                    var back = chain.Skip(last + 1).FirstOrDefault(c => c.State == "live");
                    Retired.Remove(k);
                    BroughtBack[k] = new Provenance(chain[ri[0]].P, chain[last].P, back.S != null ? back.P : null, chain[^1].P,
                        (int)Math.Round(chain[^1].S!.ZMed - chain[last].S!.ZMed), plain);
                }
            }
        }
        Tick($"provenance: {Retired.Count} retired winners, {BroughtBack.Count} brought back");

        BuildGrid();
        Tick("grid built");
    }

    private bool IsRetired(int mi) => Retired.ContainsKey(Meshes[mi].Key);

    /// <summary>Bucket grid of live, not retired triangles per space (giant slivers left out of the lookup).</summary>
    private void BuildGrid()
    {
        _grid.Clear();
        for (var mi = 0; mi < Meshes.Length; mi++)
        {
            var m = Meshes[mi];
            if (Retired.ContainsKey(m.Key)) continue;
            var V = m.N.V;
            for (var ti = 0; ti < m.N.T.Length; ti++)
            {
                var t = m.N.T[ti];
                if (t.A < 0 || t.B < 0 || t.C < 0 || t.A >= V.Length || t.B >= V.Length || t.C >= V.Length) continue;
                Vec3 a = V[t.A], b = V[t.B], c = V[t.C];
                int x0 = (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)) / Bucket), x1 = (int)Math.Floor(Math.Max(a.X, Math.Max(b.X, c.X)) / Bucket);
                int y0 = (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)) / Bucket), y1 = (int)Math.Floor(Math.Max(a.Y, Math.Max(b.Y, c.Y)) / Bucket);
                if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 4096) continue;
                for (var gx = x0; gx <= x1; gx++)
                    for (var gy = y0; gy <= y1; gy++)
                    {
                        var key = (m.Space, gx, gy);
                        if (!_grid.TryGetValue(key, out var l)) _grid[key] = l = [];
                        l.Add((mi, ti));
                    }
            }
        }
    }

    private static (Vec3 A, Vec3 B, Vec3 C) Pts(Mesh m, int ti)
    {
        var t = m.N.T[ti];
        return (m.N.V[t.A], m.N.V[t.B], m.N.V[t.C]);
    }

    private static (Vec3, Vec3) Edge(Mesh m, int ti, int e)
    {
        var t = m.N.T[ti];
        return (m.N.V[t.V(e)], m.N.V[t.V((e + 1) % 3)]);
    }

    // ============================================================================================================
    /// <summary>Z: a winning navmesh with a vertex below -30,000 or above +30,000 (Rob's Bug Fixes z-range rule, the band of
    /// <see cref="Xfix.ZRange.Limit"/>). Every parsed live winner, before the integrity pass drops the ones with index
    /// errors (their vertices still read). A retired mesh (a mod sank it on purpose) is minor; a live one is bad: a stray
    /// vertex that far down or up is a broken edit and costs the engine time. Report only: moving vertices is a re-bake.</summary>
    private void ZBand()
    {
        var lim = Xfix.ZRange.Limit;
        foreach (var m in Meshes)
        {
            var V = m.N.V;
            if (V.Length == 0) continue;
            int below = 0, above = 0;
            float min = float.MaxValue, max = float.MinValue;
            foreach (var v in V)
            {
                if (v.Z < min) min = v.Z;
                if (v.Z > max) max = v.Z;
                if (v.Z < -lim) below++;
                else if (v.Z > lim) above++;
            }
            if (below + above == 0) continue;
            var retired = Retired.ContainsKey(m.Key);
            Add("Z", retired ? "minor" : "bad", "Z.out_of_band",
                $"{below + above} of {V.Length} vertices outside the z band -30,000..+30,000 (z {min:0} to {max:0}" +
                $"{(below > 0 ? $", {below} below" : "")}{(above > 0 ? $", {above} above" : "")}){(retired ? $"; retired by {P(Retired[m.Key].By)}" : "")}",
                ("navm", K(m.Key)), ("winner", P(m.P)), ("space", SpaceName(m.Space, m.Grid)), ("zmin", (double)min), ("zmax", (double)max),
                ("out_of_band", below + above), ("below", below), ("above", above), ("vertices", V.Length), ("retired", retired), ("stack", Stack(m.Key)));
        }
        Tick($"Z {F.Count(f => f.Check == "Z")}");
    }

    // ============================================================================================================
    private void Integrity()
    {
        foreach (var (k, why) in Bad)
            Add("A", "crash", "A.unreadable", why, ("navm", K(k)), ("winner", P(I.Navm[k][^1].P)), ("stack", Stack(k)));
        foreach (var m in Meshes)
        {
            int nv = m.N.V.Length, nt = m.N.T.Length, ne = m.N.Links.Length;
            var errs = new List<string>();
            if (nv < 3 || nt < 1) errs.Add($"fewer than 3 vertices or no triangle (v={nv} t={nt})");
            for (var ti = 0; ti < nt; ti++)
            {
                var t = m.N.T[ti];
                if (Math.Max(t.A, Math.Max(t.B, t.C)) >= nv || Math.Min(t.A, Math.Min(t.B, t.C)) < 0) { errs.Add($"tri {ti} vertex index out of range"); continue; }
                for (var e = 0; e < 3; e++)
                {
                    var n = t.N(e);
                    if (t.Portal(e)) { if (n < 0 || n >= ne) errs.Add($"tri {ti} edge {e} portal index {n} >= {ne} links"); }
                    else if (n >= nt) errs.Add($"tri {ti} edge {e} neighbour {n} >= {nt} tris");
                }
            }
            for (var di = 0; di < m.N.Doors.Length; di++)
                if (m.N.Doors[di].Tri < 0 || m.N.Doors[di].Tri >= nt) errs.Add($"door entry {di} triangle {m.N.Doors[di].Tri} out of range");
            if (errs.Count > 0)
                Add("A", "crash", "A.index", string.Join("; ", errs.Take(6)) + (errs.Count > 6 ? $" (+{errs.Count - 6})" : ""),
                    ("navm", K(m.Key)), ("winner", P(m.P)), ("space", SpaceName(m.Space, m.Grid)), ("stack", Stack(m.Key)));
        }
        // a mesh with index errors is dropped from the geometry checks below
        var broken = F.Where(f => f.Code == "A.index").Select(f => f.S("navm")).ToHashSet();
        if (broken.Count > 0)
        {
            Meshes = Meshes.Where(m => !broken.Contains(K(m.Key))).ToArray();
            MeshIx = Meshes.Select((m, i) => (m.Key, i)).ToDictionary(x => x.Key, x => x.i);
            BuildGrid();
        }
        Tick($"A {F.Count(f => f.Check == "A")}");
    }

    // ============================================================================================================
    private void Links()
    {
        var n0 = F.Count;
        for (var mi = 0; mi < Meshes.Length; mi++)
        {
            var m = Meshes[mi];
            var srcRet = Retired.ContainsKey(m.Key);
            for (var ti = 0; ti < m.N.T.Length; ti++)
            {
                var t = m.N.T[ti];
                for (var e = 0; e < 3; e++)
                {
                    if (!t.Portal(e)) continue;
                    int li = t.N(e);
                    if (li < 0 || li >= m.N.Links.Length) continue;
                    var link = m.N.Links[li];
                    var tk = m.LinkTo[li];
                    (string, object?)[] b = [("navm", K(m.Key)), ("winner", P(m.P)), ("space", SpaceName(m.Space, m.Grid)), ("tri", ti), ("edge", e),
                        ("link", li), ("target", K(tk)), ("ttri", (int)link.Tri), ("typ", (int)link.Type)];
                    if (tk is not { } tkey) { Add("C", "crash", "C.null", "portal to a NULL navmesh", b); continue; }
                    if (Deleted.Contains(tkey)) { Add("B", "crash", "B.portal_into_deleted", "portal into a DELETED navmesh", [.. b, ("target_stack", Stack(tkey))]); continue; }
                    if (!MeshIx.TryGetValue(tkey, out var tmi))
                    {
                        Add("C", "crash", Bad.ContainsKey(tkey) ? "C.unreadable" : "C.missing",
                            Bad.ContainsKey(tkey) ? "portal into an unreadable navmesh" : "portal target navmesh does not exist", b);
                        continue;
                    }
                    var tm = Meshes[tmi];
                    if (link.Tri < 0 || link.Tri >= tm.N.T.Length)
                    {
                        Add("C", "crash", "C.tri_oor", $"portal triangle {link.Tri} out of range ({tm.N.T.Length} tris)", [.. b, ("target_winner", P(tm.P))]);
                        continue;
                    }
                    if (tm.Space != m.Space) { Add("C", "bad", "C.cross_space", $"portal crosses into another space ({SpaceName(tm.Space)})", b); continue; }
                    if (Retired.TryGetValue(tkey, out var rt) && !srcRet)
                    {
                        Add("C", "path", "C.into_retired", $"portal into a navmesh that {P(rt.By)} retired (sunk below ground)", [.. b, ("target_winner", P(tm.P))]);
                        continue;
                    }
                    if (link.Type != 0) continue;
                    if (!PortalTargets.TryGetValue(mi, out var pt)) PortalTargets[mi] = pt = [];
                    pt.Add(tmi);
                    var (a1, b1) = Edge(m, ti, e);
                    var shared = false;
                    for (var f = 0; f < 3 && !shared; f++) { var (c1, d1) = Edge(tm, link.Tri, f); shared = Geom.Colinear(a1, b1, c1, d1) >= 0.5; }
                    if (!shared) { Add("C", "path", "C.no_shared_edge", "portal triangles share no edge (silent wrong link)", [.. b, ("target_winner", P(tm.P))]); continue; }
                    var tt = tm.N.T[link.Tri];
                    var back = false;
                    for (var f = 0; f < 3; f++)
                        if (tt.Portal(f) && tt.N(f) >= 0 && tt.N(f) < tm.LinkTo.Length && tm.LinkTo[tt.N(f)] == m.Key) back = true;
                    if (!back && !srcRet) Add("C", "path", "C.one_way", "one-way portal: the target triangle has no portal back", [.. b, ("target_winner", P(tm.P))]);
                }
            }
        }
        Tick($"B/C portals {F.Count - n0}");
    }

    // ============================================================================================================
    private void NvmiChecks()
    {
        var n0 = F.Count;
        foreach (var k in Meshes.Select(m => m.Key).Concat(Deleted))
        {
            if (!I.NvmiByNav.TryGetValue(k, out var lst)) continue;
            var (p, raw) = lst[^1];
            try
            {
                var e = I.NvmiParsed(p, raw, out var mg, out var pr, out var dr, out var w)!;
                NvmiOf[k] = new NvmiWin(p, e, mg, pr, dr, w);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
                Add("E", "bad", "E.unreadable", "winning NVMI unreadable: " + ex.Message, ("navm", K(k)), ("nvmi_winner", P(p)));
            }
        }
        for (var mi = 0; mi < Meshes.Length; mi++)
        {
            var m = Meshes[mi];
            (string, object?)[] b = [("navm", K(m.Key)), ("winner", P(m.P)), ("space", SpaceName(m.Space, m.Grid))];
            var ret = Retired.ContainsKey(m.Key);
            if (!NvmiOf.TryGetValue(m.Key, out var e))
            {
                if (!ret) Add("E", "crash", "E.no_nvmi", "live navmesh has NO NAVI (NVMI) entry in any plugin", b);
                continue;
            }
            var epl = P(e.P);
            if (!m.Space.Interior && e.World != m.Space.Key) Add("E", "path", "E.ws", $"NVMI ({epl}) names worldspace {K(e.World)}", [.. b, ("nvmi_winner", epl)]);
            if (!ret && m.N.V.Length > 0)
            {
                float minx = m.N.V.Min(v => v.X), maxx = m.N.V.Max(v => v.X), miny = m.N.V.Min(v => v.Y), maxy = m.N.V.Max(v => v.Y);
                float minz = m.N.V.Min(v => v.Z), maxz = m.N.V.Max(v => v.Z);
                var l = e.E.Loc;
                if (!(minz - 300 <= l.Z && l.Z <= maxz + 300) || !(minx - 512 <= l.X && l.X <= maxx + 512 && miny - 512 <= l.Y && l.Y <= maxy + 512))
                    Add("E", "path", "E.loc", $"winning NVMI ({epl}) places the mesh at ({l.X:0}, {l.Y:0}, {l.Z:0}), outside the winning mesh " +
                        $"({P(m.P)}, z {minz:0}..{maxz:0}): the entry describes another version of the mesh",
                        [.. b, ("nvmi_winner", epl), ("nvmi_stack", I.NvmiByNav[m.Key].Select(x => P(x.P)).ToList())]);
            }
            var listed = e.Merged.Concat(e.Preferred).Where(x => x != null).Select(x => x!.Value).ToHashSet();
            var live = PortalTargets.GetValueOrDefault(mi) ?? [];
            var missing = live.Select(t => Meshes[t].Key).Where(x => !listed.Contains(x) && !Retired.ContainsKey(x)).OrderBy(x => x.ToString()).ToList();
            if (missing.Count > 0 && !ret)
                Add("E", "path", "E.nb_missing", $"NVMI neighbour list ({epl}) lacks {missing.Count} mesh(es) this mesh has portals into: " +
                    "long-distance travel cannot plan through those seams", [.. b, ("nvmi_winner", epl), ("missing", missing.Take(12).Select(x => K(x)).ToList())]);
            foreach (var x in e.Merged.Concat(e.Preferred))
            {
                if (x is not { } xk) continue;
                if (Deleted.Contains(xk)) Add("B", "path", "B.nvmi_lists_deleted", $"NVMI ({epl}) lists DELETED navmesh {K(xk)} as a neighbour", [.. b, ("target", K(xk)), ("nvmi_winner", epl)]);
                else if (!MeshIx.ContainsKey(xk) && !Bad.ContainsKey(xk)) Add("E", "bad", "E.nb_nonexistent", $"NVMI ({epl}) lists navmesh {K(xk)} that does not exist", [.. b, ("target", K(xk)), ("nvmi_winner", epl)]);
            }
            var dtd = m.DoorRef.Where(x => x != null).Select(x => x!.Value).ToHashSet();
            var nd = e.Doors.Where(x => x != null).Select(x => x!.Value).ToHashSet();
            foreach (var d in dtd.Except(nd).OrderBy(x => x.ToString()))
                Add("E", "path", "E.door_unlisted", $"door triangle for {K(d)} but the winning NVMI ({epl}) does not list the door", [.. b, ("door", K(d)), ("nvmi_winner", epl)]);
            foreach (var d in nd.Except(dtd).OrderBy(x => x.ToString()))
                Add("E", "minor", "E.door_extra", $"winning NVMI ({epl}) lists door {K(d)} with no door triangle in the navmesh", [.. b, ("door", K(d)), ("nvmi_winner", epl)]);
        }
        foreach (var (k, e) in NvmiOf)
        {
            if (!MeshIx.TryGetValue(k, out var mi) || Retired.ContainsKey(k)) continue;
            foreach (var x in e.Merged)
                if (x is { } xk && MeshIx.ContainsKey(xk) && !Retired.ContainsKey(xk) && NvmiOf.TryGetValue(xk, out var o) && !o.Merged.Contains(k))
                    Add("E", "minor", "E.nb_one_way", $"one-way NVMI neighbour: {K(k)} lists {K(xk)}, not the other way round",
                        ("navm", K(k)), ("target", K(xk)), ("nvmi_winner", P(e.P)), ("target_nvmi_winner", P(o.P)), ("space", SpaceName(Meshes[mi].Space, Meshes[mi].Grid)));
        }
        foreach (var k in Deleted)
            if (NvmiOf.TryGetValue(k, out var e))
                Add("B", "minor", "B.deleted_has_nvmi", $"DELETED navmesh still has a winning NVMI entry ({P(e.P)})", ("navm", K(k)), ("winner", P(I.Navm[k][^1].P)), ("stack", Stack(k)));
        Tick($"E/B nvmi {F.Count - n0}");
    }

    // ============================================================================================================
    private static (int, int) GridOf(Vec3 p) => ((int)Math.Floor(p.X / 4096.0), (int)Math.Floor(p.Y / 4096.0));

    public Space? RefSpace(RefInfo r)
    {
        if (r.Cell is not { } ck || !I.Cells.TryGetValue(ck, out var c)) return null;
        if (c.Interior) return new Space(true, ck);
        if (c.World is { } w) return new Space(false, w);
        return new Space(true, ck);
    }

    private void Doors()
    {
        var n0 = F.Count;
        for (var mi = 0; mi < Meshes.Length; mi++)
            for (var di = 0; di < Meshes[mi].N.Doors.Length; di++)
                if (Meshes[mi].DoorRef[di] is { } d)
                {
                    if (!DoorTris.TryGetValue(d, out var l)) DoorTris[d] = l = [];
                    l.Add((mi, Meshes[mi].N.Doors[di].Tri));
                }
        foreach (var (k, r) in I.Refs)
        {
            if ((r.Flags & Rec.FDeleted) != 0 || r.Base is not { } bk || !I.Bases.TryGetValue(bk, out var bs) || bs.Sig != "DOOR") continue;
            var sp = RefSpace(r);
            (string, object?)[] b = [("door", K(k)), ("winner", P(r.P)), ("space", SpaceName(sp, sp is { Interior: false } ? GridOf(r.Pos) : null)),
                ("base", K(bk)), ("base_edid", bs.Edid), ("pos", new[] { (int)r.Pos.X, (int)r.Pos.Y, (int)r.Pos.Z }), ("disabled", (r.Flags & Rec.FDisabled) != 0)];
            if (r.XndpNav is { } nk)
            {
                if (Deleted.Contains(nk)) Add("F", "crash", "F.xndp_deleted", $"door XNDP points into a DELETED navmesh {K(nk)}", b);
                else if (!MeshIx.TryGetValue(nk, out var nmi)) Add("F", "crash", "F.xndp_missing", $"door XNDP points to navmesh {K(nk)} that does not exist", b);
                else if (r.XndpTri >= Meshes[nmi].N.T.Length) Add("F", "crash", "F.xndp_tri_oor", $"door XNDP triangle {r.XndpTri} out of range in {K(nk)} ({Meshes[nmi].N.T.Length} tris)", b);
                else if (Retired.TryGetValue(nk, out var rt)) Add("F", "path", "F.xndp_retired", $"door XNDP points into {K(nk)}, a navmesh {P(rt.By)} retired", b);
            }
            if (r.XtelDoor is not { } tgt) continue;
            if (!I.Refs.TryGetValue(tgt, out var o)) Add("F", "bad", "F.tel_missing", $"teleport target door {K(tgt)} does not exist", b);
            else if ((o.Flags & Rec.FDeleted) != 0) Add("F", "bad", "F.tel_deleted", $"teleport target door {K(tgt)} is DELETED", b);
            else if (o.XtelDoor != k) Add("F", "bad", "F.tel_not_back", $"teleport target door {K(tgt)} does not lead back (it leads to {(o.XtelDoor is { } od ? K(od) : "nothing")})", b);
            var live = (DoorTris.GetValueOrDefault(k) ?? new List<(int Mesh, int Tri)>()).Where(x => !IsRetired(x.Mesh)).ToList();
            if (live.Count == 0) Add("F", "path", "F.no_door_tri", "load door has no navmesh door triangle: NPCs cannot path through it", b);
            else if (r.XndpNav is null) Add("F", "minor", "F.no_xndp", $"door triangle exists ({K(Meshes[live[0].Mesh].Key)} tri {live[0].Tri}) but the door has no XNDP", b);
            else if (!live.Any(x => Meshes[x.Mesh].Key == r.XndpNav && x.Tri == r.XndpTri))
                Add("F", "minor", "F.xndp_wrong", $"XNDP {K(r.XndpNav)} tri {r.XndpTri} is not the door triangle ({string.Join(", ", live.Select(x => $"{K(Meshes[x.Mesh].Key)} t{x.Tri}"))})", b);
        }
        foreach (var (d, lst) in DoorTris)
        {
            var o = I.Refs.GetValueOrDefault(d);
            foreach (var (mi, tri) in lst)
            {
                var m = Meshes[mi];
                if (o == null) Add("F", "bad", "F.dt_missing_door", $"door triangle names door {K(d)} that does not exist (or is not a door)",
                    ("navm", K(m.Key)), ("winner", P(m.P)), ("tri", (int)tri), ("door", K(d)), ("space", SpaceName(m.Space, m.Grid)));
                else if ((o.Flags & Rec.FDeleted) != 0) Add("F", "bad", "F.dt_deleted_door", $"door triangle names a DELETED door {K(d)}",
                    ("navm", K(m.Key)), ("winner", P(m.P)), ("tri", (int)tri), ("door", K(d)), ("space", SpaceName(m.Space, m.Grid)));
            }
        }
        Tick($"F doors {F.Count - n0}");
    }

    // ============================================================================================================
    private void Seams()
    {
        var free = new Dictionary<(Space, int, int), List<(int M, int T, int E, Vec3 A, Vec3 B)>>();
        for (var mi = 0; mi < Meshes.Length; mi++)
        {
            var m = Meshes[mi];
            if (IsRetired(mi)) continue;
            for (var ti = 0; ti < m.N.T.Length; ti++)
            {
                var t = m.N.T[ti];
                for (var e = 0; e < 3; e++)
                {
                    if (t.N(e) != -1 || t.Portal(e)) continue;
                    var (a, b) = Edge(m, ti, e);
                    var key = (m.Space, (int)Math.Floor((a.X + b.X) / 256), (int)Math.Floor((a.Y + b.Y) / 256));
                    if (!free.TryGetValue(key, out var l)) free[key] = l = [];
                    l.Add((mi, ti, e, a, b));
                }
            }
        }
        var seams = new Dictionary<(int, int), List<(int, int, int, int, int)>>();
        foreach (var ((sp, gx, gy), lst) in free)
        {
            var cand = new List<(int M, int T, int E, Vec3 A, Vec3 B)>();
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    if (free.TryGetValue((sp, gx + dx, gy + dy), out var c)) cand.AddRange(c);
            foreach (var (m1, t1, e1, a, b) in lst)
                foreach (var (m2, t2, e2, c, d) in cand)
                {
                    // each pair once, the lower key first (as the Python reference: which side's edge length is summed)
                    if (m2 == m1 || KeyOrder(Meshes[m2].Key, Meshes[m1].Key) <= 0) continue;
                    if (Geom.Colinear(a, b, c, d, 8) < 0.5 || Geom.Colinear(c, d, a, b, 8) < 0.5) continue;
                    if (Math.Max(Math.Max(Geom.ZGap(a, b, c), Geom.ZGap(a, b, d)), Math.Max(Geom.ZGap(c, d, a), Geom.ZGap(c, d, b))) > 24) continue;
                    var (pa, pb, pc) = Pts(Meshes[m1], t1);
                    var (qa, qb, qc) = Pts(Meshes[m2], t2);
                    var o1 = new[] { pa, pb, pc }.FirstOrDefault(v => v != a && v != b);
                    var o2 = new[] { qa, qb, qc }.FirstOrDefault(v => v != c && v != d);
                    double Side(Vec3 v) => ((double)b.X - a.X) * ((double)v.Y - a.Y) - ((double)b.Y - a.Y) * ((double)v.X - a.X);
                    if (Side(o1) * Side(o2) >= 0) continue;
                    if (!seams.TryGetValue((m1, m2), out var l)) seams[(m1, m2)] = l = [];
                    l.Add((t1, e1, t2, e2, (int)Math.Round(Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)))));
                }
        }
        foreach (var ((m1, m2), l) in seams.OrderBy(kv => kv.Key.Item1).ThenBy(kv => kv.Key.Item2))
        {
            var len = l.Sum(x => x.Item5);
            Add("D", len >= 128 ? "path" : "minor", "D.seam", $"{l.Count} free edges ({len} u) of two meshes meet with no portal",
                ("navm", K(Meshes[m1].Key)), ("winner", P(Meshes[m1].P)), ("target", K(Meshes[m2].Key)), ("target_winner", P(Meshes[m2].P)),
                ("space", SpaceName(Meshes[m1].Space, Meshes[m1].Grid)), ("n", l.Count), ("length", len));
        }
        Tick($"D seams {seams.Count}");
    }

    private static int KeyOrder(FKey x, FKey y) => string.CompareOrdinal(x.Owner, y.Owner) is var c and not 0 ? c : x.Id.CompareTo(y.Id);

    // ============================================================================================================
    private void Overlaps()
    {
        var ov = new Dictionary<(int, int), (double Area, int N, List<int> Tris, int Same)>();
        for (var mi = 0; mi < Meshes.Length; mi++)
        {
            var m = Meshes[mi];
            if (IsRetired(mi)) continue;
            for (var ti = 0; ti < m.N.T.Length; ti++)
            {
                var (a, b, c) = Pts(m, ti);
                var ar = Geom.Area2(a, b, c);
                if (ar < 1) continue;
                float cx = (a.X + b.X + c.X) / 3, cy = (a.Y + b.Y + c.Y) / 3, cz = (a.Z + b.Z + c.Z) / 3;
                if (!_grid.TryGetValue((m.Space, (int)Math.Floor(cx / Bucket), (int)Math.Floor(cy / Bucket)), out var cell)) continue;
                foreach (var (m2, t2) in cell)
                {
                    if (m2 == mi) continue;
                    var (a2, b2, c2) = Pts(Meshes[m2], t2);
                    var w = Geom.Bary(cx, cy, a2, b2, c2);
                    if (w is not { } ww || Math.Min(ww.Item1, Math.Min(ww.Item2, ww.Item3)) < 0.02) continue;
                    var z = ww.Item1 * a2.Z + ww.Item2 * b2.Z + ww.Item3 * c2.Z;
                    if (Math.Abs(z - cz) > 40) continue;
                    var o = ov.GetValueOrDefault((mi, m2), (0, 0, [], 0));
                    o.Area += ar; o.N++;
                    if (o.Tris.Count < 6) o.Tris.Add(ti);
                    if (new HashSet<Vec3> { a, b, c }.SetEquals([a2, b2, c2])) o.Same++;
                    ov[(mi, m2)] = o;
                    break;
                }
            }
        }
        var done = new HashSet<(int, int)>();
        foreach (var ((m1, m2), (ar, n, tris, same)) in ov.OrderByDescending(x => x.Value.Area))
        {
            if (ar < 1500 || done.Contains((m2, m1))) continue;
            done.Add((m1, m2));
            var back = ov.GetValueOrDefault((m2, m1));
            Mesh p = Meshes[m1], q = Meshes[m2];
            var who = BroughtBack.ContainsKey(p.Key) ? p.Key : BroughtBack.ContainsKey(q.Key) ? q.Key : (FKey?)null;
            string cls, why;
            Dictionary<string, object?>? prov = null;
            if (who is { } wk)
            {
                var r = BroughtBack[wk];
                cls = "brought_back";
                why = $"load order brought back a retired mesh: {P(r.RetiredBy)} retired {K(wk)}, {(r.BackBy is { } bb ? P(bb) : "?")} put it back " +
                      $"at ground level (winner {P(r.Winner)}), so it lies on {K(wk == p.Key ? q.Key : p.Key)}";
                prov = new() { ["mesh"] = K(wk), ["retired_by"] = P(r.RetiredBy), ["back_by"] = r.BackBy is { } b2 ? P(b2) : null, ["winner"] = P(r.Winner),
                    ["dz"] = r.Dz, ["chain"] = r.Chain.Select(c => $"{P(c.P)}:{c.State}").ToList() };
            }
            else if (same >= Math.Max(3, n / 2)) { cls = "copied"; why = "the same triangles exist in both meshes (one plugin copied part of the other)"; }
            else { cls = "two_layers"; why = "two winning meshes cover the same ground (no retire in either stack)"; }
            var (a0, _, _) = Pts(p, tris[0]);
            var f = Add("H", "path", "H.overlap", $"{K(p.Key)} overlaps {K(q.Key)}: {ar:0} sq u over {n} tris. {why}",
                ("navm", K(p.Key)), ("winner", P(p.P)), ("target", K(q.Key)), ("target_winner", P(q.P)), ("space", SpaceName(p.Space, p.Grid)),
                ("area", (long)ar), ("ntris", n), ("of_tris", p.N.T.Length), ("back_area", (long)back.Area), ("same_tris", same), ("cls", cls),
                ("sample_tris", tris), ("at", new[] { (int)a0.X, (int)a0.Y, (int)a0.Z }), ("stack", Stack(p.Key)), ("target_stack", Stack(q.Key)),
                ("provenance", prov), ("grid", p.Grid is { } g ? new[] { g.X, g.Y } : null), ("world", p.Space.Interior ? null : K(p.Space.Key)));
            _over[(m1, m2)] = f;
            _over[(m2, m1)] = f;
        }
        Tick($"H overlaps {done.Count}");
    }

    // ============================================================================================================
    public sealed record NvppPath(int I, int J, int Len, List<string> Problems);
    public sealed record NvppState(int P, List<FKey?[]> Paths, List<(FKey? Hub, uint Ordinal)> Hubs, List<NvppPath> Judged);

    public bool PortalLinked(FKey a, FKey b)
    {
        if (!MeshIx.TryGetValue(a, out var ia) || !MeshIx.TryGetValue(b, out var ib)) return false;
        return Meshes[ia].LinkTo.Contains(b) || Meshes[ib].LinkTo.Contains(a);
    }

    public NvppState JudgeNvpp(int p, byte[] raw)
    {
        var e = Navmesh.Nvpp.Parse(raw);
        var R = I.R[p];
        var paths = e.Paths.Select(x => x.Select(f => R[f]).ToArray()).ToList();
        var hubs = e.Index.Select(x => (R[x.Hub], x.Ordinal)).ToList();
        var n = Math.Max(1, hubs.Count);
        var judged = new List<NvppPath>();
        for (var pi = 0; pi < paths.Count; pi++)
        {
            var path = paths[pi];
            var probs = new List<string>();
            foreach (var m in path)
            {
                if (m is not { } mk) { probs.Add("NULL mesh"); continue; }
                if (Deleted.Contains(mk)) probs.Add($"{K(mk)} deleted");
                else if (!MeshIx.ContainsKey(mk)) probs.Add($"{K(mk)} missing");
                else if (Retired.TryGetValue(mk, out var rt)) probs.Add($"{K(mk)} retired by {P(rt.By)}");
            }
            for (var j = 0; j + 1 < path.Length; j++)
                if (path[j] is { } a && path[j + 1] is { } b && a != b && MeshIx.ContainsKey(a) && MeshIx.ContainsKey(b) && !PortalLinked(a, b))
                    probs.Add($"no portal {K(a)} -> {K(b)}");
            judged.Add(new NvppPath(pi / n, pi % n, path.Length, probs));
        }
        return new NvppState(p, paths, hubs, judged);
    }

    private void NvppCheck()
    {
        if (I.NvppStack.Count == 0) return;
        var (wp, raw) = I.NvppStack[^1];
        NvppState s;
        try { s = JudgeNvpp(wp, raw); }
        catch (InvalidDataException e) { Add("P", "bad", "P.unreadable", "winning NVPP unreadable: " + e.Message, ("nvpp_winner", P(wp))); return; }
        Nvpp = s;
        var wname = P(wp);
        var first = Navmesh.Nvpp.Parse(I.NvppStack[0].Raw);
        var firstSet = first.Paths.Select(x => string.Join(",", x.Select(f => I.R[I.NvppStack[0].P][f]))).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var copies = 0;
        foreach (var (p, r) in I.NvppStack)
        {
            try
            {
                var x = Navmesh.Nvpp.Parse(r);
                if (x.Paths.Count == 0) continue;
                var set = x.Paths.Select(pp => string.Join(",", pp.Select(f => I.R[p][f]))).OrderBy(z => z, StringComparer.Ordinal).ToList();
                if (set.SequenceEqual(firstSet)) copies++;
            }
            catch (InvalidDataException) { }
        }
        foreach (var (h, o) in s.Hubs)
        {
            if (h is { } hk && MeshIx.ContainsKey(hk) && !Retired.ContainsKey(hk)) continue;
            var st = h is { } h2 && Retired.TryGetValue(h2, out var rt) ? $"retired by {P(rt.By)}" : h is { } h3 && Deleted.Contains(h3) ? "deleted" : "missing";
            Add("P", "path", "P.hub_dead", $"preferred-pathing HUB {K(h)} is {st}: all {2 * (s.Hubs.Count - 1)} precomputed paths to and from it are dead",
                ("navm", K(h)), ("nvpp_winner", wname));
        }
        var broken = s.Judged.Where(j => j.Problems.Count > 0).ToList();
        foreach (var j in broken)
        {
            FKey? a = j.I < s.Hubs.Count ? s.Hubs[j.I].Hub : null, b = j.J < s.Hubs.Count ? s.Hubs[j.J].Hub : null;
            Add("P", "path", "P.path_broken", $"precomputed preferred path {K(a)} -> {K(b)} ({j.Len} meshes) is broken: {j.Problems.Count} problem(s)",
                ("navm", K(a)), ("target", K(b)), ("nvpp_winner", wname), ("problems", j.Problems.Take(10).ToList()));
        }
        if (broken.Count > 0)
            Add("P", "path", "P.stale", $"the winning NAVI preferred pathing (NVPP, from {wname}) is the base game's data carried unchanged by {copies} plugins; " +
                $"{broken.Count} of {s.Judged.Count} precomputed long-distance paths now run through retired, deleted or unlinked navmeshes",
                ("nvpp_winner", wname), ("copies", copies), ("broken", broken.Count), ("total", s.Judged.Count), ("hubs", s.Hubs.Select(h => K(h.Hub)).ToList()));
        Stats["nvpp_broken"] = broken.Count;
        Stats["nvpp_total"] = s.Judged.Count;
        Tick($"P preferred pathing: {broken.Count} of {s.Judged.Count} broken");
    }

    // ============================================================================================================
    private int Find(int x)
    {
        var r = x;
        while (_uf[r] != r) r = _uf[r];
        while (_uf[x] != r) { var nx = _uf[x]; _uf[x] = r; x = nx; }
        return r;
    }

    private void Union(int a, int b) { var ra = Find(a); var rb = Find(b); if (ra != rb) _uf[ra] = rb; }

    private int Comp(int mi, int ti) => Find(_off[mi] + ti);

    private void GraphAndGoals(string? goalsFile)
    {
        _off = new int[Meshes.Length];
        var n = 0;
        for (var mi = 0; mi < Meshes.Length; mi++) { _off[mi] = n; if (!IsRetired(mi)) n += Meshes[mi].N.T.Length; }
        _uf = new int[n];
        for (var i = 0; i < n; i++) _uf[i] = i;
        for (var mi = 0; mi < Meshes.Length; mi++)
        {
            if (IsRetired(mi)) continue;
            var m = Meshes[mi];
            for (var ti = 0; ti < m.N.T.Length; ti++)
            {
                var t = m.N.T[ti];
                for (var e = 0; e < 3; e++)
                {
                    int v = t.N(e);
                    if (t.Portal(e))
                    {
                        if (v < 0 || v >= m.LinkTo.Length || m.LinkTo[v] is not { } tk || !MeshIx.TryGetValue(tk, out var tmi) || IsRetired(tmi)) continue;
                        var tt = m.N.Links[v].Tri;
                        if (tt >= 0 && tt < Meshes[tmi].N.T.Length) Union(_off[mi] + ti, _off[tmi] + tt);
                    }
                    else if (v >= 0 && v < m.N.T.Length) Union(_off[mi] + ti, _off[mi] + v);
                }
            }
        }
        var doorUnions = 0;
        foreach (var (d, lst) in DoorTris)
        {
            if (!I.Refs.TryGetValue(d, out var r) || r.XtelDoor is not { } tgt || !DoorTris.TryGetValue(tgt, out var other)) continue;
            foreach (var (mi, tri) in lst)
            {
                if (IsRetired(mi) || tri < 0 || tri >= Meshes[mi].N.T.Length) continue;
                foreach (var (mi2, tri2) in other)
                    if (!IsRetired(mi2) && tri2 >= 0 && tri2 < Meshes[mi2].N.T.Length) { Union(_off[mi] + tri, _off[mi2] + tri2); doorUnions++; }
            }
        }
        var meshesIn = new Dictionary<int, HashSet<int>>();
        for (var mi = 0; mi < Meshes.Length; mi++)
        {
            if (IsRetired(mi)) continue;
            var sp = Meshes[mi].Space;
            if (!_spaceComp.TryGetValue(sp, out var sc)) _spaceComp[sp] = sc = [];
            for (var ti = 0; ti < Meshes[mi].N.T.Length; ti++)
            {
                var c = Comp(mi, ti);
                _compSize[c] = _compSize.GetValueOrDefault(c) + 1;
                sc[c] = sc.GetValueOrDefault(c) + 1;
                if (!meshesIn.TryGetValue(c, out var ms)) meshesIn[c] = ms = [];
                ms.Add(mi);
            }
        }
        foreach (var (sp, cnt) in _spaceComp)
            if (!sp.Interior && cnt.Values.Sum() >= 2000) _worldMain.Add(cnt.MaxBy(kv => kv.Value).Key);
        Stats["triangles"] = n;
        Stats["components"] = _compSize.Count;
        Stats["door_unions"] = doorUnions;
        Tick($"graph: {n} tris, {_compSize.Count} components, {doorUnions} door unions");

        var nk0 = F.Count;
        foreach (var (sp, cnt) in _spaceComp)
        {
            var connected = cnt.Keys.Any(_worldMain.Contains);
            if (connected)
                foreach (var (c, m) in cnt.OrderByDescending(kv => kv.Value))
                {
                    if (_worldMain.Contains(c) || m < 50) continue;
                    var ks = meshesIn[c].Select(x => Meshes[x]).OrderBy(x => x.Key.ToString()).ToList();
                    Add("K", "minor", "K.island", $"{m} triangles cut off from the main graph ({ks.Count} meshes)",
                        ("space", SpaceName(sp, ks[0].Grid)), ("tris", m), ("meshes", ks.Take(10).Select(x => K(x.Key)).ToList()),
                        ("winners", ks.Select(x => P(x.P)).Distinct().Take(8).ToList()));
                }
            else if (sp.Interior && cnt.Values.Sum() >= 30)
                Add("K", "info", "K.detached_interior", $"interior navmesh ({cnt.Values.Sum()} tris) is not connected to any worldspace through a door portal",
                    ("space", SpaceName(sp)), ("tris", cnt.Values.Sum()));
        }
        Tick($"K islands {F.Count - nk0}");

        // goals
        var goals = new List<(string Kind, string Name, Vec3 Pos, Space Sp, float Rad, RefInfo? R, FKey? Key)>();
        foreach (var (k, r) in I.Refs)
        {
            if ((r.Flags & Rec.FDeleted) != 0) continue;
            var b = r.Base is { } bk && I.Bases.TryGetValue(bk, out var bb) ? bb : default;
            string kind; float rad;
            if (r.Xmrk) (kind, rad) = ("map marker", 256);
            else if (b.Sig == "DOOR" && r.XtelDoor != null) (kind, rad) = ("load door", 160);
            else if (b.Sig is "FURN" or "IDLM")
            {
                var ed = (b.Edid ?? "").ToLowerInvariant();
                if (SkipFurn.Any(ed.Contains)) continue;
                (kind, rad) = (b.Sig == "FURN" ? "furniture" : "idle marker", 112);
            }
            else continue;
            if (RefSpace(r) is not { } sp) continue;
            goals.Add((kind, K(k), r.Pos, sp, rad, r, k));
        }
        if (goalsFile != null && File.Exists(goalsFile))
            foreach (var g in JsonDocument.Parse(File.ReadAllText(goalsFile)).RootElement.EnumerateArray())
            {
                var name = g.TryGetProperty("name", out var nm) ? nm.GetString() ?? "?" : "?";
                var rad = g.TryGetProperty("rad", out var rd) ? rd.GetSingle() : 160f;
                if (g.TryGetProperty("ref", out var rf) && FKey.Parse(rf.GetString() ?? "") is { } rk)
                {
                    if (!I.Refs.TryGetValue(rk, out var r) || (r.Flags & Rec.FDeleted) != 0)
                    { Add("G", "info", "G.ref_missing", $"goal ref {rf.GetString()} ({name}) not found or deleted in the load order", ("goal", rf.GetString()), ("kind", "goal file")); continue; }
                    if (RefSpace(r) is { } sp) goals.Add(("goal file", name, r.Pos, sp, rad, r, rk));
                    continue;
                }
                Space? s2 = g.TryGetProperty("world", out var w) && FKey.Parse(w.GetString() ?? "") is { } wk ? new Space(false, wk)
                    : g.TryGetProperty("cell", out var c) && FKey.Parse(c.GetString() ?? "") is { } ck ? new Space(true, ck) : null;
                if (s2 is { } sp2) goals.Add(("goal file", name, new Vec3(g.GetProperty("x").GetSingle(), g.GetProperty("y").GetSingle(), g.GetProperty("z").GetSingle()), sp2, rad, null, null));
            }
        var hits = new Dictionary<string, int> { ["off"] = 0, ["doubled"] = 0, ["island"] = 0 };
        var ng0 = F.Count;
        foreach (var (kind, name, pos0, sp, rad, r, gk) in goals)
        {
            var pos = pos0;
            if (kind == "load door")
            {
                var dts = (gk is { } dk ? DoorTris.GetValueOrDefault(dk) ?? new List<(int Mesh, int Tri)>() : new List<(int Mesh, int Tri)>()).Where(x => !IsRetired(x.Mesh) && x.Tri >= 0 && x.Tri < Meshes[x.Mesh].N.T.Length).ToList();
                if (dts.Count == 0) continue;   // check F covers a load door with no door triangle
                var (a, b, c) = Pts(Meshes[dts[0].Mesh], dts[0].Tri);
                pos = new Vec3((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3, (a.Z + b.Z + c.Z) / 3);
            }
            var under = new Dictionary<int, (int T, double Z)>();
            if (_grid.TryGetValue((sp, (int)Math.Floor(pos.X / Bucket), (int)Math.Floor(pos.Y / Bucket)), out var cell))
                foreach (var (m2, t2) in cell)
                {
                    var (a, b, c) = Pts(Meshes[m2], t2);
                    if (Geom.Bary(pos.X, pos.Y, a, b, c) is not { } w || Math.Min(w.Item1, Math.Min(w.Item2, w.Item3)) < -1e-6) continue;
                    var z = w.Item1 * a.Z + w.Item2 * b.Z + w.Item3 * c.Z;
                    if (Math.Abs(z - pos.Z) <= 96 && (!under.TryGetValue(m2, out var u) || Math.Abs(z - pos.Z) < Math.Abs(u.Z - pos.Z))) under[m2] = (t2, z);
                }
            (double D, int M, int T, double Z)? best = null;
            if (under.Count > 0) { var u = under.MinBy(kv => Math.Abs(kv.Value.Z - pos.Z)); best = (0, u.Key, u.Value.T, u.Value.Z); }
            else
            {
                var rr = (int)Math.Ceiling(rad / Bucket);
                int gx0 = (int)Math.Floor(pos.X / Bucket), gy0 = (int)Math.Floor(pos.Y / Bucket);
                for (var gx = gx0 - rr; gx <= gx0 + rr; gx++)
                    for (var gy = gy0 - rr; gy <= gy0 + rr; gy++)
                        if (_grid.TryGetValue((sp, gx, gy), out var c2))
                            foreach (var (m2, t2) in c2)
                            {
                                var (a, b, c) = Pts(Meshes[m2], t2);
                                var (d, z) = Geom.TriQuery(pos.X, pos.Y, a, b, c);
                                if (d <= rad && Math.Abs(z - pos.Z) <= 160 && (best == null || d < best.Value.D)) best = (d, m2, t2, z);
                            }
            }
            if (best == null && kind is "furniture" or "idle marker" && sp.Interior && !AnyNear(sp, pos, 2048))
                continue;   // interior without any navmesh near: reported by the interior checks
            var grid = sp.Interior ? ((int, int)?)null : GridOf(pos);
            (string, object?)[] bs = [("goal", name), ("kind", kind), ("space", SpaceName(sp, grid)), ("pos", new[] { (int)pos.X, (int)pos.Y, (int)pos.Z }),
                ("winner", r != null ? P(r.P) : null), ("disabled", r != null && (r.Flags & Rec.FDisabled) != 0)];
            var important = kind is "map marker" or "load door" or "goal file";
            if (best == null)
            {
                hits["off"]++;
                Add("G", important ? "path" : "minor", "G.off", $"{kind} is off navmesh (nothing within {rad:0} u)", bs);
                if (kind == "goal file") GoalVerdicts.Add(new() { ["goal"] = name, ["verdict"] = "OFF navmesh", ["space"] = SpaceName(sp, grid), ["pos"] = bs[3].Item2, ["meshes"] = "" });
                continue;
            }
            var (_, bm, bt, bz) = best.Value;
            var same = under.Where(kv => Math.Abs(kv.Value.Z - bz) <= 48).Select(kv => kv.Key).ToList();
            if (same.Count >= 2)
            {
                hits["doubled"]++;
                var pairs = same.Skip(1).Select(s => _over.GetValueOrDefault((same[0], s))).Where(f => f != null).ToList();
                Add("G", "path", "G.doubled", $"{kind} stands on DOUBLED ground: {same.Count} winning navmeshes at the same height " +
                    $"({string.Join(", ", same.Select(s => $"{K(Meshes[s].Key)} t{under[s].T}"))})",
                    [.. bs, ("meshes", same.Select(s => K(Meshes[s].Key)).ToList()), ("overlap_ids", pairs.Select(f => f!.Id).Distinct().ToList()),
                     ("provenance", pairs.Select(f => f!.D.GetValueOrDefault("provenance")).FirstOrDefault(x => x != null))]);
            }
            var comp = Comp(bm, bt);
            var island = !_worldMain.Contains(comp) && _spaceComp[sp].Keys.Any(_worldMain.Contains);
            if (island)
            {
                hits["island"]++;
                Add("G", important ? "path" : "minor", "G.island", $"{kind} stands on an island of {_compSize[comp]} triangles, cut off from the main graph",
                    [.. bs, ("navm", K(Meshes[bm].Key)), ("tri", bt)]);
            }
            if (kind == "goal file")
            {
                var v = new List<string>();
                if (same.Count >= 2) v.Add("DOUBLED ground");
                if (island) v.Add($"ISLAND ({_compSize[comp]} tris)");
                var ms = same.Count >= 2 ? same : [bm];
                GoalVerdicts.Add(new()
                {
                    ["goal"] = name, ["verdict"] = v.Count > 0 ? string.Join(" + ", v) : "ok (one mesh, main graph)", ["space"] = SpaceName(sp, grid),
                    ["pos"] = bs[3].Item2,
                    ["meshes"] = string.Join("; ", ms.Select(x => $"{K(Meshes[x].Key)} t{(under.TryGetValue(x, out var u) ? u.T : bt)} ({P(Meshes[x].P)})" +
                                                                  (BroughtBack.ContainsKey(Meshes[x].Key) ? " [brought back]" : ""))),
                });
            }
        }
        Stats["goals"] = goals.Count;
        Stats["goal_hits"] = hits;
        Tick($"G goals {F.Count - ng0} of {goals.Count}");
    }

    /// <summary>Any live triangle of the space in the buckets within r of the point.</summary>
    private bool AnyNear(Space sp, Vec3 pos, float r)
    {
        var rr = (int)Math.Ceiling(r / Bucket);
        int gx0 = (int)Math.Floor(pos.X / Bucket), gy0 = (int)Math.Floor(pos.Y / Bucket);
        for (var gx = gx0 - rr; gx <= gx0 + rr; gx++)
            for (var gy = gy0 - rr; gy <= gy0 + rr; gy++)
                if (_grid.ContainsKey((sp, gx, gy))) return true;
        return false;
    }

    /// <summary>The refs a goals file names ({"ref": "06F9B:Plugin.esp"}): the index keeps them whatever their base.</summary>
    public static HashSet<FKey> GoalRefs(string? goalsFile)
    {
        var keys = new HashSet<FKey>();
        if (goalsFile == null || !File.Exists(goalsFile)) return keys;
        foreach (var g in JsonDocument.Parse(File.ReadAllText(goalsFile)).RootElement.EnumerateArray())
            if (g.TryGetProperty("ref", out var rf) && FKey.Parse(rf.GetString() ?? "") is { } k) keys.Add(k);
        return keys;
    }

    // ============================================================================================================
    private void AssignIds()
    {
        var cnt = new Dictionary<string, int>();
        foreach (var f in F.Where(f => f.Id.Length > 0)) cnt[f.Check] = Math.Max(cnt.GetValueOrDefault(f.Check), int.Parse(f.Id[2..]));
        foreach (var f in F.Where(f => f.Id.Length == 0))
        {
            cnt[f.Check] = cnt.GetValueOrDefault(f.Check) + 1;
            f.Id = $"{f.Check}-{cnt[f.Check]:00000}";
        }
    }

    private void Score()
    {
        var on = new Dictionary<string, List<string>>();
        foreach (var f in F.Where(f => f.Code == "G.doubled"))
            if (f.D.GetValueOrDefault("overlap_ids") is List<string> ids)
                foreach (var id in ids)
                {
                    if (!on.TryGetValue(id, out var l)) on[id] = l = [];
                    l.Add($"{f.S("goal")} ({f.S("kind")})");
                }
        foreach (var f in F)
        {
            if (f.Check == "H") f.D["goals_on_it"] = on.GetValueOrDefault(f.Id) ?? [];
            var s = SevScore[f.Sev];
            if (f.D.GetValueOrDefault("goals_on_it") is List<string> g) s += 50 * g.Count;
            if (f.Check == "H")
            {
                s += Math.Min(200, Convert.ToDouble(f.D["area"]) / 50000);
                if (f.S("cls") == "brought_back") s += 100;
            }
            if (f.Check == "G" && f.S("kind") is "map marker" or "load door" or "goal file") s += 40;
            if (f.Check == "P") s += f.Code is "P.stale" or "P.hub_dead" ? 400 : 200;
            f.Score = Math.Round(s, 1);
        }
    }

    private List<Family> MakeFamilies()
    {
        var fams = new List<Family>();
        var groups = F.Where(f => f.Code == "H.overlap" && f.S("cls") == "brought_back")
            .GroupBy(f => ((Dictionary<string, object?>)f.D["provenance"]!)["retired_by"] + "|" + f.S("world"));
        foreach (var g in groups)
        {
            var left = g.ToList();
            while (left.Count > 0)
            {
                var grp = new List<Finding> { left[^1] };
                left.RemoveAt(left.Count - 1);
                for (var changed = true; changed;)
                {
                    changed = false;
                    foreach (var f in left.ToList())
                        if (f.D["grid"] is int[] fg && grp.Any(x => x.D["grid"] is int[] xg && Math.Abs(fg[0] - xg[0]) <= 2 && Math.Abs(fg[1] - xg[1]) <= 2))
                        { grp.Add(f); left.Remove(f); changed = true; }
                }
                var xs = grp.Select(x => x.D["grid"]).OfType<int[]>().ToList();
                var by = g.Key.Split('|')[0];
                var name = xs.Count > 0 ? $"{by} retire undone ({grp[0].S("space")!.Split(' ')[0]} {xs.Min(x => x[0])}..{xs.Max(x => x[0])}, {xs.Min(x => x[1])}..{xs.Max(x => x[1])})" : by;
                fams.Add(new Family(name, "brought_back", by, grp.Select(x => x.Id).ToList(),
                    grp.Select(x => ((Dictionary<string, object?>)x.D["provenance"]!)["mesh"]!.ToString()!).Distinct().OrderBy(x => x).ToList()));
            }
        }
        return fams;
    }

    // ============================================================================================================
    /// <summary>A finding's stable identity, for netting out what the base game already has.</summary>
    public static string Signature(Finding f)
    {
        var c = f.Code;
        if (c is "D.seam" or "H.overlap")
            return c + "|" + string.Join("|", new[] { f.S("navm"), f.S("target") }.Order(StringComparer.Ordinal));
        if (c == "K.island") return c + "|" + string.Join("|", (f.D.GetValueOrDefault("meshes") as List<string> ?? []).Order(StringComparer.Ordinal).Take(3));
        if (c == "K.detached_interior") return c + "|" + f.S("space");
        if (c is "E.nb_missing" or "E.loc" or "E.no_nvmi" or "A.index" or "A.unreadable") return c + "|" + f.S("navm");
        if (c.StartsWith("G.")) return c + "|" + f.S("goal");
        return string.Join("|", c, f.S("navm"), f.S("target"), f.S("door"), f.S("tri"), f.S("edge"));
    }

    public int MarkInherited(IEnumerable<Finding> baseline)
    {
        var sigs = baseline.Select(Signature).ToHashSet(StringComparer.Ordinal);
        var n = 0;
        foreach (var f in F)
        {
            f.Inherited = sigs.Contains(Signature(f));
            if (f.Inherited) { f.Score = Math.Round(f.Score / 10, 1); n++; }
        }
        Stats["inherited"] = n;
        return n;
    }
}

public static class Geom
{
    // in double, as the Python reference does: world coordinates reach 100,000 u and float products lose the sign
    public static (double, double, double)? Bary(double px, double py, Vec3 a, Vec3 b, Vec3 c)
    {
        double ax = a.X, ay = a.Y, bx = b.X, by = b.Y, cx = c.X, cy = c.Y;
        var d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
        if (Math.Abs(d) < 1e-9) return null;
        var l1 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / d;
        var l2 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / d;
        return (l1, l2, 1 - l1 - l2);
    }

    public static double Area2(Vec3 a, Vec3 b, Vec3 c) => Math.Abs(((double)b.X - a.X) * ((double)c.Y - a.Y) - ((double)c.X - a.X) * ((double)b.Y - a.Y)) / 2;

    public static (double D, double Z) TriQuery(double px, double py, Vec3 a, Vec3 b, Vec3 c)
    {
        if (Bary(px, py, a, b, c) is { } w && Math.Min(w.Item1, Math.Min(w.Item2, w.Item3)) >= -1e-6)
            return (0, w.Item1 * a.Z + w.Item2 * b.Z + w.Item3 * c.Z);
        (double D2, double Z) best = (double.MaxValue, 0);
        foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
        {
            double dx = v.X - u.X, dy = v.Y - u.Y, L = dx * dx + dy * dy;
            var t = L == 0 ? 0 : Math.Clamp(((px - u.X) * dx + (py - u.Y) * dy) / L, 0, 1);
            double qx = u.X + t * dx, qy = u.Y + t * dy, d2 = (px - qx) * (px - qx) + (py - qy) * (py - qy);
            if (d2 < best.D2) best = (d2, u.Z + t * (v.Z - u.Z));
        }
        return (Math.Sqrt(best.D2), best.Z);
    }

    /// <summary>Overlap fraction (of the shorter edge) of a-b lying on the line p-q; 0 when it is off the line.</summary>
    public static double Colinear(Vec3 p, Vec3 q, Vec3 a, Vec3 b, double tol = 12, double ztol = 64)
    {
        double dx = q.X - p.X, dy = q.Y - p.Y, L = Math.Sqrt(dx * dx + dy * dy);
        if (L < 1e-9) L = 1e-9;
        double Perp(Vec3 v) => Math.Abs((v.X - p.X) * dy - (v.Y - p.Y) * dx) / L;
        double Along(Vec3 v) => ((v.X - p.X) * dx + (v.Y - p.Y) * dy) / L;
        if (Perp(a) > tol || Perp(b) > tol) return 0;
        double lo = Math.Min(Along(a), Along(b)), hi = Math.Max(Along(a), Along(b));
        var ov = Math.Max(0, Math.Min(hi, L) - Math.Max(lo, 0));
        if (Math.Abs((a.Z + b.Z) / 2 - (p.Z + q.Z) / 2) > ztol) return 0;
        return ov / Math.Max(1e-9, Math.Min(L, Math.Abs(hi - lo)));
    }

    public static double ZGap(Vec3 p, Vec3 q, Vec3 v)
    {
        double dx = q.X - p.X, dy = q.Y - p.Y, L2 = dx * dx + dy * dy;
        if (L2 < 1e-9) L2 = 1e-9;
        var t = Math.Clamp(((v.X - p.X) * dx + (v.Y - p.Y) * dy) / L2, 0, 1);
        return Math.Abs(p.Z + t * (q.Z - p.Z) - v.Z);
    }
}
