using System.Text.RegularExpressions;

namespace Concord.Core.Navmesh;

/// <summary>The bake pre-flight (a port of the Python pre-flight that planned the first chunked bakes): for each
/// exterior cell asked to be re-baked, would the navmesh generator (NavmeshGenerator 0.5.0) refuse it or fail the batch on
/// it, and why? Each check mirrors one generator test, from the records alone:
/// traversal (navigation_audit.cpp: an external link of type 3+ = an enable/disable portal, never rebuilt),
/// door_cell_not_baked / door_arrival_outside / door_disabled (plugin_writer.cpp CollectDoorNavigation: a door linked to a
/// replaced navmesh needs a generated triangle in its own cell), neighbour_bad_mesh (navigation_validation.cpp: an authored
/// neighbour that gains portals is re-validated; one-sided adjacency or negative winding fails it), neighbour_double_border
/// (plugin_writer.cpp: a border edge with two portals), door_multi_navm (plugin_writer.cpp: a door on 2+ unreplaced
/// navmeshes that gain a moved door). Earlier bake reports (batch-report.json) add vertical_span, extract_fail and
/// known_fail. The plan is a fixpoint: drop the cell-level bads, then repeat the door and neighbour checks until stable
/// (a dropped cell is an authored neighbour for the rest). Not here (needs the generator's own caches): door_unreachable
/// from cached candidates.</summary>
public sealed class NavPreflight
{
    public sealed record Reason(string Code, string Evidence, string Action);
    public sealed record CellRow((int X, int Y) Grid, string? Cell, bool Bake, List<Reason> Why);
    public sealed record Result(string World, int Asked, List<CellRow> Rows, List<string> Notes)
    {
        public int Bakes => Rows.Count(r => r.Bake);
        public int LeftOut => Rows.Count(r => !r.Bake);
    }

    public const float DoubleZ = 64f, DoubleMin = 128f, ArrivalSlack = 64f, CellSize = 4096f;
    /// <summary>The generator's vertical span limit: 16382 voxels, so 16382 x voxel height / 2 units (voxel 4 = 32764).</summary>
    public static double SpanMax(int voxelHeight) => 16382.0 * voxelHeight / 2;

    private static readonly Plain[] PlainWords =
    [
        new("traversal", "it has a door or gate that opens and closes the ground (an enable/disable portal); the generator never rebuilds those"),
        new("door_cell_not_baked", "a door on its navmesh stands in a cell that is not in this bake"),
        new("door_arrival_outside", "a door's arrival point lies outside its own cell, so the new navmesh has no ground for it"),
        new("door_disabled", "a door on it is switched off at the start (its building is not built yet), so there is no ground at it"),
        new("neighbour_bad_mesh", "a neighbouring navmesh that stays as it is already has a fault where they meet"),
        new("neighbour_double_border", "the neighbouring cell has two navmeshes on the shared border, so the edge would get two joins"),
        new("door_multi_navm", "a door sits on two neighbouring navmeshes at once"),
        new("vertical_span", "the cell is too tall for the generator at this voxel height"),
        new("extract_fail", "the generator could not read one of the models in it"),
        new("known_fail", "it failed in an earlier bake"),
    ];
    private sealed record Plain(string Code, string Words);
    public static string Words(string code) => PlainWords.FirstOrDefault(p => p.Code == code)?.Words ?? code;

    private readonly NavChecker _c;
    private readonly Space _world;
    private readonly Dictionary<(int, int), List<int>> _byGrid = [];   // grid -> mesh indexes in this world
    private readonly Dictionary<FKey, (RefInfo R, (int X, int Y) Grid, Vec3? Arrival)> _doors = [];
    private readonly Dictionary<FKey, HashSet<FKey>> _doorsByNavm = [];
    private readonly Dictionary<int, List<(int Tri, FKey Door)>> _doorTris = [];
    private readonly Dictionary<(int, (char, double)), List<string>> _adj = [];

    public NavPreflight(NavChecker c, FKey world)
    {
        _c = c;
        _world = new Space(false, world);
        for (var i = 0; i < c.Meshes.Length; i++)
            // sunk (retired) meshes too: the generator still meets them as authored neighbours (Riverwood 3,-7 and 4,-7)
            if (c.Meshes[i].Space == _world && c.Meshes[i].Grid is { } g)
            {
                if (!_byGrid.TryGetValue(g, out var l)) _byGrid[g] = l = [];
                l.Add(i);
                for (var d = 0; d < c.Meshes[i].N.Doors.Length; d++)
                    if (c.Meshes[i].DoorRef[d] is { } dk)
                    {
                        if (!_doorTris.TryGetValue(i, out var dl)) _doorTris[i] = dl = [];
                        dl.Add((c.Meshes[i].N.Doors[d].Tri, dk));
                        Add(_doorsByNavm, c.Meshes[i].Key, dk);
                    }
            }
        foreach (var (k, r) in c.I.Refs)
        {
            if (r.Base is not { } b || !c.I.Bases.TryGetValue(b, out var bs) || bs.Sig != "DOOR") continue;
            if (c.RefSpace(r) != _world) continue;
            Vec3? arrival = null;
            if (r.XtelDoor is { } other && c.I.Refs.TryGetValue(other, out var o) && o.XtelDoor == k) arrival = o.XtelPos;
            _doors[k] = (r, GridOf(r.Pos), arrival);
            if (r.XndpNav is { } nav) Add(_doorsByNavm, nav, k);
        }
    }

    private static void Add(Dictionary<FKey, HashSet<FKey>> d, FKey k, FKey v)
    {
        if (!d.TryGetValue(k, out var s)) d[k] = s = [];
        s.Add(v);
    }

    public static (int X, int Y) GridOf(Vec3 p) => ((int)Math.Floor(p.X / CellSize), (int)Math.Floor(p.Y / CellSize));

    /// <summary>The world by EditorID ("Tamriel") or FormKey, else null.</summary>
    public static FKey? FindWorld(NavChecker c, string name)
    {
        foreach (var (k, ed) in c.I.WorldEdid)
            if (ed.Equals(name, StringComparison.OrdinalIgnoreCase)) return k;
        return FKey.Parse(name) is { } fk && c.I.Worlds.Keys.FirstOrDefault(w => w.Id == fk.Id && w.Owner.Equals(fk.Owner, StringComparison.OrdinalIgnoreCase)) is { Owner: not null } hit ? hit : null;
    }

    /// <summary>Cells: "x,y", "x,y;x,y" and ranges "x0..x1,y0..y1" (also joined by ';' or spaces).</summary>
    public static HashSet<(int, int)> ParseCells(string text)
    {
        var set = new HashSet<(int, int)>();
        foreach (Match m in Regex.Matches(text, @"(-?\d+)(?:\.\.(-?\d+))?\s*,\s*(-?\d+)(?:\.\.(-?\d+))?"))
        {
            int x0 = int.Parse(m.Groups[1].Value), x1 = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : x0;
            int y0 = int.Parse(m.Groups[3].Value), y1 = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : y0;
            if (x1 < x0) (x0, x1) = (x1, x0);
            if (y1 < y0) (y0, y1) = (y1, y0);
            if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 40000) throw new InvalidDataException($"'{m.Value}' is more than 40,000 cells");
            for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++) set.Add((x, y));
        }
        return set;
    }

    // ---------------------------------------------------------------- earlier bake reports

    private static readonly Regex CellRx = new(@"""form_id"":\s*""([0-9A-Fa-f]{8})"",\s*""status"":\s*""([a-z_]+)"",\s*""error"":\s*""((?:[^""\\]|\\.)*)", RegexOptions.Compiled);
    private static readonly Regex SpanRx = new(@"vertical span limit: ([0-9.]+) Skyrim units", RegexOptions.Compiled);
    private static readonly Regex NifRx = new(@"unsupported geometry: '([^']+)'", RegexOptions.Compiled);

    /// <summary>Every cell result in every batch-report.json under a folder (read with a regex: a truncated report still
    /// counts): object id (last 6 hex digits) -> (report folder, status, error).</summary>
    public static Dictionary<uint, List<(string Src, string Status, string Error)>> ReadReports(string dir)
    {
        var o = new Dictionary<uint, List<(string, string, string)>>();
        if (!Directory.Exists(dir)) return o;
        foreach (var f in Directory.EnumerateFiles(dir, "batch-report.json", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var src = Path.GetRelativePath(dir, Path.GetDirectoryName(f)!).Replace('\\', '/');
            foreach (Match m in CellRx.Matches(File.ReadAllText(f)))
            {
                var id = Convert.ToUInt32(m.Groups[1].Value, 16) & 0xFFFFFF;
                if (!o.TryGetValue(id, out var l)) o[id] = l = [];
                var err = m.Groups[3].Value;
                l.Add((src, m.Groups[2].Value, err.Length > 300 ? err[..300] : err));
            }
        }
        return o;
    }

    // ---------------------------------------------------------------- the plan

    public Result Run(IEnumerable<(int, int)> want, IEnumerable<(int, int)>? prior = null,
        Dictionary<uint, List<(string Src, string Status, string Error)>>? reports = null, int voxelHeight = 4)
    {
        var W = want.ToHashSet();
        var P = (prior ?? []).ToHashSet();
        var B = new HashSet<(int, int)>(W);
        var why = new Dictionary<(int, int), List<Reason>>();
        var notes = new List<string>();
        void Drop((int, int) g, string code, string ev, string action)
        {
            B.Remove(g);
            if (!why.TryGetValue(g, out var l)) why[g] = l = [];
            if (!l.Any(r => r.Code == code && r.Evidence == ev)) l.Add(new Reason(code, ev, action));
        }
        string K(FKey? k) => _c.K(k);
        var formOf = W.ToDictionary(g => g, g => _c.ExtCell.TryGetValue((_world, g), out var ck) ? ck : (FKey?)null);

        // ---- cell level: traversal links from the data, then the earlier reports
        foreach (var (g, ms) in _byGrid)
            foreach (var mi in ms)
            {
                var m = _c.Meshes[mi];
                for (var li = 0; li < m.N.Links.Length; li++)
                {
                    if (m.N.Links[li].Type < 3) continue;
                    var tg = m.LinkTo[li] is { } tk && _c.MeshIx.TryGetValue(tk, out var ti) ? _c.Meshes[ti].Grid : null;
                    var ev = $"navmesh {K(m.Key)} has an enable/disable portal (link type {m.N.Links[li].Type}) to {K(m.LinkTo[li])}";
                    foreach (var c in new[] { g, tg ?? g })
                        if (W.Contains(c)) Drop(c, "traversal", ev, "leave out: the generator never rebuilds it; out of the list it stays a plain authored neighbour");
                }
            }
        if (reports != null)
        {
            var max = SpanMax(voxelHeight);
            foreach (var g in W)
            {
                if (formOf[g] is not { } ck || !reports.TryGetValue(ck.Id, out var rs)) continue;
                double? span = null;
                string? spanSrc = null;
                foreach (var (src, st, err) in rs)
                {
                    if (SpanRx.Match(err) is { Success: true } sm) { span = double.Parse(sm.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture); spanSrc = src; }
                    if (st == "skipped_extraction_failed" && NifRx.Match(err) is { Success: true } nm)
                        Drop(g, "extract_fail", $"{src}: unsupported model {nm.Groups[1].Value}", "leave out (or give the bake a loadable copy of that model)");
                    else if (st == "skipped_authored_traversal")
                        Drop(g, "traversal", $"seen in {src}", "leave out: the generator never rebuilds it");
                    else if (st.StartsWith("failed", StringComparison.Ordinal) || st == "skipped_generation_failed" && !SpanRx.IsMatch(err))
                        Drop(g, "known_fail", $"{src}: {st} {err}", "leave out until the cause is fixed");
                }
                if (span is { } sv && sv > max)
                    Drop(g, "vertical_span", $"{spanSrc}: {sv:0} units > {max:0} at voxel height {voxelHeight}",
                        $"leave out (voxel height {Math.Ceiling(sv / 16382.0 * 2)} would be needed)");
            }
        }

        // ---- fixpoint over the door and neighbour checks
        for (var changed = true; changed;)
        {
            var before = B.Count;
            foreach (var g in B.Order().ToList())
            {
                if (!B.Contains(g)) continue;
                foreach (var mi in _byGrid.GetValueOrDefault(g) ?? [])
                {
                    var k = _c.Meshes[mi].Key;
                    foreach (var dk in (_doorsByNavm.GetValueOrDefault(k) ?? []).OrderBy(x => x.Id))
                    {
                        if (!_doors.TryGetValue(dk, out var d) || (d.R.Flags & 0x20) != 0) continue;
                        var ed = d.R.Base is { } bb && _c.I.Bases.TryGetValue(bb, out var bs) ? bs.Edid : "";
                        var ev = $"door {K(dk)} ({ed}) in cell {d.Grid.X},{d.Grid.Y} -> navmesh {K(k)}";
                        if (!B.Contains(d.Grid))
                            Drop(g, "door_cell_not_baked", $"{ev}: the door's own cell is not in this bake", $"leave out this cell, or bake {d.Grid.X},{d.Grid.Y} with it");
                        else if (d.Arrival is { } a && OutsideBy(a, d.Grid) > ArrivalSlack)
                            Drop(g, "door_arrival_outside", $"{ev}: its arrival marker is {OutsideBy(a, d.Grid):0} units outside that cell", "leave out this cell");
                        else if ((d.R.Flags & 0x800) != 0)
                            Drop(g, "door_disabled", $"{ev}: initially disabled, so there is no ground at it until it is enabled", "leave out this cell");
                        if (!B.Contains(g)) break;
                    }
                    if (!B.Contains(g)) break;
                }
            }
            foreach (var g in B.Order().ToList())
            {
                if (!B.Contains(g)) continue;
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var n = (g.Item1 + dx, g.Item2 + dy);
                    if (B.Contains(n) || P.Contains(n)) continue;
                    var line = BorderLine(g, n);
                    var meshes = (_byGrid.GetValueOrDefault(n) ?? []).Where(mi => BorderEdges(mi, line).Count > 0).ToList();
                    foreach (var mi in meshes)
                        if (BadAdjacency(mi, line) is { Count: > 0 } bad)
                        {
                            Drop(g, "neighbour_bad_mesh", $"authored neighbour navmesh {K(_c.Meshes[mi].Key)} in {n.Item1},{n.Item2} ({_c.P(_c.Meshes[mi].P)}): {string.Join("; ", bad.Take(3))}",
                                $"leave out this cell until {n.Item1},{n.Item2} is re-baked, or bake {n.Item1},{n.Item2} with it");
                            break;
                        }
                    if (!B.Contains(g)) break;
                    if (meshes.Count > 1 && DoubleBorder(meshes, line) is { } hit)
                    {
                        Drop(g, "neighbour_double_border", $"authored neighbour {n.Item1},{n.Item2} has 2 navmeshes on the shared border: {K(_c.Meshes[hit.A].Key)} and {K(_c.Meshes[hit.B].Key)} overlap over {hit.Lo:0}..{hit.Hi:0}",
                            $"leave out this cell until {n.Item1},{n.Item2} is re-baked, or bake {n.Item1},{n.Item2} with it");
                        break;
                    }
                }
            }
            // an unreplaced navmesh that gains a moved door must not share an unassigned door with another one
            var assigned = _doors.Where(d => (d.Value.R.Flags & 0x20) == 0 && B.Contains(d.Value.Grid)).Select(d => d.Key).ToHashSet();
            var owners = new Dictionary<FKey, HashSet<int>>();
            foreach (var (mi, dts) in _doorTris)
            {
                if (_c.Meshes[mi].Grid is not { } mg || B.Contains(mg) || !dts.Any(t => assigned.Contains(t.Door))) continue;
                foreach (var (_, dk) in dts.Where(t => !assigned.Contains(t.Door)))
                {
                    if (!owners.TryGetValue(dk, out var s)) owners[dk] = s = [];
                    s.Add(mi);
                }
            }
            foreach (var (dk, own) in owners.Where(o => o.Value.Count > 1))
                foreach (var mi in own)
                    foreach (var (_, a) in _doorTris[mi].Where(t => assigned.Contains(t.Door)))
                        Drop(_doors[a].Grid, "door_multi_navm", $"door {K(dk)} sits on {own.Count} neighbour navmeshes ({string.Join(", ", own.Select(x => K(_c.Meshes[x].Key)).Order())}) that gain moved door {K(a)}",
                            "leave out this cell");
            changed = B.Count != before;
        }
        foreach (var (g, l) in why.Where(w => !W.Contains(w.Key)).ToList()) why.Remove(g);
        if (W.Any(g => !_byGrid.ContainsKey(g))) notes.Add($"{W.Count(g => !_byGrid.ContainsKey(g))} of the cells have no navmesh now (the bake would make new ones)");
        if (reports == null) notes.Add("no earlier bake reports given: cells too tall for the generator, unreadable models and earlier failures are not checked (--reports DIR)");
        notes.Add("not checked here: whether the generator finds walkable ground at each door (that needs its own candidate cache)");
        var rows = W.Order().Select(g => new CellRow(g, formOf[g] is { } f ? K(f) : null, B.Contains(g), why.GetValueOrDefault(g) ?? [])).ToList();
        return new Result(_c.I.WorldEdid.GetValueOrDefault(_world.Key) ?? K(_world.Key), W.Count, rows, notes);
    }

    private static double OutsideBy(Vec3 p, (int X, int Y) g)
    {
        double x0 = g.X * (double)CellSize, y0 = g.Y * (double)CellSize;
        var dx = Math.Max(Math.Max(x0 - p.X, 0), p.X - (x0 + CellSize));
        var dy = Math.Max(Math.Max(y0 - p.Y, 0), p.Y - (y0 + CellSize));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>The shared edge of two edge-adjacent cells: ('x' or 'y', world coordinate).</summary>
    private static (char, double) BorderLine((int, int) a, (int, int) b) =>
        a.Item1 != b.Item1 ? ('x', Math.Max(a.Item1, b.Item1) * (double)CellSize) : ('y', Math.Max(a.Item2, b.Item2) * (double)CellSize);

    private static bool OnLine(Vec3 p, (char Ax, double At) line, double tol = 4.0) => Math.Abs((line.Ax == 'x' ? p.X : p.Y) - line.At) <= tol;

    private List<(int Tri, int Edge)> BorderEdges(int mi, (char, double) line)
    {
        var n = _c.Meshes[mi].N;
        var o = new List<(int, int)>();
        for (var ti = 0; ti < n.T.Length; ti++)
            for (var e = 0; e < 3; e++)
            {
                int a = n.T[ti].V(e), b = n.T[ti].V((e + 1) % 3);
                if (a < 0 || b < 0 || a >= n.V.Length || b >= n.V.Length) continue;
                if (OnLine(n.V[a], line) && OnLine(n.V[b], line)) o.Add((ti, e));
            }
        return o;
    }

    /// <summary>Mirror of navigation_validation's decode on an authored neighbour that gains portals (the writer edits it, so
    /// the exemption for unchanged one-sided adjacency does not hold): negative winding, a neighbour out of range, or an
    /// adjacency the other triangle does not return.</summary>
    private List<string> BadAdjacency(int mi, (char, double) line)
    {
        if (_adj.TryGetValue((mi, line), out var hit)) return hit;
        var n = _c.Meshes[mi].N;
        var T = n.T;
        var V = n.V;
        var res = new List<string>();
        for (var ti = 0; ti < T.Length; ti++)
        {
            var t = T[ti];
            if ((t.Flags & 8) != 0) continue;
            if (t.A < 0 || t.B < 0 || t.C < 0 || t.A >= V.Length || t.B >= V.Length || t.C >= V.Length) { res.Add($"triangle {ti} vertex out of range"); continue; }
            Vec3 a = V[t.A], b = V[t.B], c = V[t.C];
            var w = (double)(b.X - a.X) * (c.Y - a.Y) - (double)(b.Y - a.Y) * (c.X - a.X);
            if (w < 0) res.Add($"triangle {ti} winding {w:0.0}");
            for (var e = 0; e < 3; e++)
            {
                var nb = t.N(e);
                if (t.Portal(e) || nb == -1) continue;
                if (nb < 0 || nb >= T.Length || nb == ti) { res.Add($"triangle {ti} edge {e} neighbour {nb} out of range"); continue; }
                var u = T[nb];
                var ok = false;
                for (var s = 0; s < 3 && !ok; s++)
                    ok = !u.Portal(s) && u.N(s) == ti && Near(V, t.V(e), u.V((s + 1) % 3)) && Near(V, t.V((e + 1) % 3), u.V(s));
                if (!ok) res.Add($"triangle {ti} edge {e} adjacency (to {nb} not reciprocal)");
            }
        }
        return _adj[(mi, line)] = res;
    }

    private static bool Near(Vec3[] V, int i, int j)
    {
        if (i < 0 || j < 0 || i >= V.Length || j >= V.Length) return false;
        double dx = V[i].X - V[j].X, dy = V[i].Y - V[j].Y, dz = V[i].Z - V[j].Z;
        return dx * dx + dy * dy + dz * dz < 1e-4;
    }

    private (int A, int B, double Lo, double Hi)? DoubleBorder(List<int> meshes, (char Ax, double At) line)
    {
        List<(double A, double B, double Za, double Zb)> Span(int mi)
        {
            var n = _c.Meshes[mi].N;
            var o = new List<(double, double, double, double)>();
            foreach (var (ti, e) in BorderEdges(mi, line))
            {
                Vec3 p = n.V[n.T[ti].V(e)], q = n.V[n.T[ti].V((e + 1) % 3)];
                double a = line.Ax == 'x' ? p.Y : p.X, b = line.Ax == 'x' ? q.Y : q.X;
                double za = p.Z, zb = q.Z;
                if (a > b) { (a, b) = (b, a); (za, zb) = (zb, za); }
                o.Add((a, b, za, zb));
            }
            return o;
        }
        static double ZAt((double A, double B, double Za, double Zb) iv, double u) => iv.B - iv.A < 1e-3 ? iv.Za : iv.Za + (iv.Zb - iv.Za) * (u - iv.A) / (iv.B - iv.A);
        var sp = meshes.ToDictionary(m => m, Span);
        (int, int, double, double)? hit = null;
        for (var i = 0; i < meshes.Count; i++)
            for (var j = i + 1; j < meshes.Count; j++)
                foreach (var ia in sp[meshes[i]])
                    foreach (var ib in sp[meshes[j]])
                    {
                        double lo = Math.Max(ia.A, ib.A), hi = Math.Min(ia.B, ib.B);
                        if (hi - lo > DoubleMin && Math.Abs(ZAt(ia, (lo + hi) / 2) - ZAt(ib, (lo + hi) / 2)) < DoubleZ) hit = (meshes[i], meshes[j], lo, hi);
                    }
        return hit;
    }
}
