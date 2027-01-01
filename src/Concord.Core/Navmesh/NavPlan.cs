namespace Concord.Core.Navmesh;

/// <summary>Repair plans (Phase 2). Concord writes the plan; houseCARL or Navmesh Generator does the write, into ONE
/// new patch that loads after every authored navmesh / NAVI provider and before the generated plugins.</summary>
public static class NavPlan
{
    public sealed record NvppRow(string From, string To, string Mode, int Len, int BaseLen, int SharedWithBase, int BaseProblems, List<string> OneWayHops);
    public sealed record HubSwap(string Old, string State, string New, string NewWinner, int Distance);
    public sealed record NvppPlan(string NvppWinner, string LoadAfter, List<(string Hub, uint Ordinal)> Hubs, List<HubSwap> Replaced,
        List<List<string>> Paths, List<NvppRow> Rows, List<string> Unreachable, List<string> Verify, string NverHex);

    /// <summary>Rebuild NAVI preferred pathing for this load order: the same hubs (a dead hub -> the nearest live mesh in
    /// its space), every hub-to-hub path recomputed with Dijkstra over today's graph: portal + NVMI-neighbour edges,
    /// road edges (NVMI preferred merges) at half cost, portal-only edges as a flagged fallback.</summary>
    public static NvppPlan? Nvpp(NavChecker c)
    {
        if (c.Nvpp is not { } s) return null;
        var M = c.Meshes;
        var pos = new Dictionary<int, Vec3>();
        for (var i = 0; i < M.Length; i++)
            if (!c.Retired.ContainsKey(M[i].Key) && c.I.Navm[M[i].Key][^1].Rec.Summary is { } sm) pos[i] = new Vec3(sm.Cx, sm.Cy, sm.ZMed);
        // directed (Grok 20 Dec): i -> j where i has a portal into j; without the link back an NPC cannot step out the same way
        var loose = new Dictionary<int, HashSet<int>>();
        for (var i = 0; i < M.Length; i++)
        {
            if (!pos.ContainsKey(i)) continue;
            foreach (var t in M[i].LinkTo)
                if (t is { } tk && tk != M[i].Key && c.MeshIx.TryGetValue(tk, out var j) && pos.ContainsKey(j) && M[j].Space == M[i].Space)
                {
                    if (!loose.TryGetValue(i, out var a)) loose[i] = a = [];
                    a.Add(j);
                }
        }
        HashSet<FKey> Nb(int i) => c.NvmiOf.TryGetValue(M[i].Key, out var e) ? e.Merged.Concat(e.Preferred).Where(x => x != null).Select(x => x!.Value).ToHashSet() : [];
        var nb = loose.Keys.Concat(loose.Values.SelectMany(x => x)).Distinct().ToDictionary(i => i, Nb);
        var strict = loose.ToDictionary(kv => kv.Key, kv => kv.Value.Where(j => nb[kv.Key].Contains(M[j].Key) || nb[j].Contains(M[kv.Key].Key)).ToHashSet());
        // two-way hops: portals both ways and each side's NVMI lists the other; any other hop costs double and is flagged
        var both = new HashSet<(int, int)>();
        foreach (var (i, js) in loose)
            foreach (var j in js)
                if (loose.GetValueOrDefault(j)?.Contains(i) == true && nb[i].Contains(M[j].Key) && nb[j].Contains(M[i].Key)) both.Add((i, j));
        var road = new HashSet<(int, int)>();
        foreach (var (k, e) in c.NvmiOf)
            if (c.MeshIx.TryGetValue(k, out var i))
                foreach (var p in e.Preferred)
                    if (p is { } pk && c.MeshIx.TryGetValue(pk, out var j)) { road.Add((i, j)); road.Add((j, i)); }

        var hubs = s.Hubs.OrderBy(h => h.Ordinal).ToList();
        var newHubs = new List<(int Mesh, uint Ord)>();
        var swaps = new List<HubSwap>();
        foreach (var (h, o) in hubs)
        {
            if (h is { } hk && c.MeshIx.TryGetValue(hk, out var hi) && pos.ContainsKey(hi)) { newHubs.Add((hi, o)); continue; }
            // the hub's base-game centre: its first version
            var first = h is { } fk && c.I.Navm.TryGetValue(fk, out var st) ? st[0].Rec.Summary : null;
            var space = h is { } sk && c.I.Navm.TryGetValue(sk, out var st2) && c.I.ParseVersion(st2[0]) is { } n0
                ? (n0.World != 0 ? new Space(false, c.I.R[st2[0].P].Key(n0.World)) : (Space?)null) : null;
            if (first == null || space == null) return null;
            var best = pos.Where(kv => M[kv.Key].Space == space && strict.GetValueOrDefault(kv.Key)?.Count > 0)
                .MinBy(kv => Math.Sqrt(Math.Pow(kv.Value.X - first.Cx, 2) + Math.Pow(kv.Value.Y - first.Cy, 2)) + Math.Abs(kv.Value.Z - first.ZMed) * 0.5);
            newHubs.Add((best.Key, o));
            swaps.Add(new HubSwap(c.K(h), c.Retired.TryGetValue(h!.Value, out var rt) ? $"retired by {c.P(rt.By)}" : "gone",
                c.K(M[best.Key].Key), c.P(M[best.Key].P),
                (int)Math.Sqrt(Math.Pow(best.Value.X - first.Cx, 2) + Math.Pow(best.Value.Y - first.Cy, 2))));
        }
        var n = newHubs.Count;
        var paths = new List<List<int>>();
        var rows = new List<NvppRow>();
        var unreachable = new List<string>();
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                int a = newHubs[i].Mesh, b = newHubs[j].Mesh;
                var mode = "strict";
                var p = Dijkstra(strict, pos, road, both, a, b);
                if (p == null) { p = Dijkstra(loose, pos, road, both, a, b); mode = "portal-only"; }
                if (p == null) { unreachable.Add($"{c.K(M[a].Key)} -> {c.K(M[b].Key)}"); p = i == j ? [a] : [a, b]; mode = "UNREACHABLE"; }
                paths.Add(p);
                var k = i * n + j;
                var old = k < s.Paths.Count ? s.Paths[k] : [];
                var oldSet = old.Where(x => x != null).Select(x => x!.Value).ToHashSet();
                rows.Add(new NvppRow(c.K(M[a].Key), c.K(M[b].Key), mode, p.Count, old.Length, p.Count(x => oldSet.Contains(M[x].Key)),
                    k < s.Judged.Count ? s.Judged[k].Problems.Count : 0,
                    mode == "UNREACHABLE" ? [] : p.Zip(p.Skip(1)).Where(h => !both.Contains(h)).Select(h => $"{c.K(M[h.First].Key)} -> {c.K(M[h.Second].Key)}").ToList()));
            }
        var verify = new List<string>();
        foreach (var p in paths)
        {
            foreach (var x in p) if (c.Retired.ContainsKey(M[x].Key)) verify.Add($"dead mesh {c.K(M[x].Key)}");
            for (var q = 0; q + 1 < p.Count; q++)
                if (!c.PortalLinked(M[p[q]].Key, M[p[q + 1]].Key)) verify.Add($"no portal {c.K(M[p[q]].Key)} -> {c.K(M[p[q + 1]].Key)}");
        }
        var nver = c.I.Plugins[s.P].Nver;
        return new NvppPlan(c.P(s.P), c.P(c.I.NvppStack[^1].P), newHubs.Select(h => (c.K(M[h.Mesh].Key), h.Ord)).ToList(), swaps,
            paths.Select(p => p.Select(x => c.K(M[x].Key)).ToList()).ToList(), rows, unreachable, verify,
            nver != null ? Convert.ToHexString(nver) : "0C000000");
    }

    /// <summary>A hop without the link back costs this much more: taken only when no two-way way is near as short.</summary>
    public const double OneWayCost = 2.0;

    /// <summary>The cost of one hop of length dist: a road (an NVMI preferred merge) at half, a hop without the link back
    /// <see cref="OneWayCost"/> times. Shared by this plan and the NAVI patch's reroute (NvppPatch).</summary>
    public static double HopCost(double dist, bool road, bool twoWay) => dist * (road ? 0.5 : 1.0) * (twoWay ? 1.0 : OneWayCost);

    /// <summary>Weighted directed shortest path (Dijkstra) from src to dst; edges(u) gives u's out-edges and their costs
    /// (never negative). Null when dst cannot be reached; [src] when src is dst. One routing helper for the NVPP plan and the
    /// NAVI patch, so both pick the same route over the same weights.</summary>
    public static List<T>? ShortestPath<T>(T src, T dst, Func<T, IEnumerable<(T To, double Cost)>> edges) where T : notnull
    {
        var eq = EqualityComparer<T>.Default;
        if (eq.Equals(src, dst)) return [src];
        var dist = new Dictionary<T, double> { [src] = 0 };
        var prev = new Dictionary<T, T>();
        var pq = new PriorityQueue<T, double>();
        pq.Enqueue(src, 0);
        while (pq.TryDequeue(out var u, out var d))
        {
            if (eq.Equals(u, dst)) break;
            if (d > dist.GetValueOrDefault(u, double.MaxValue)) continue;
            foreach (var (v, w) in edges(u))
            {
                var nd = d + w;
                if (nd < dist.GetValueOrDefault(v, double.MaxValue)) { dist[v] = nd; prev[v] = u; pq.Enqueue(v, nd); }
            }
        }
        if (!dist.ContainsKey(dst)) return null;
        var path = new List<T> { dst };
        while (!eq.Equals(path[^1], src)) path.Add(prev[path[^1]]);
        path.Reverse();
        return path;
    }

    private static List<int>? Dijkstra(Dictionary<int, HashSet<int>> adj, Dictionary<int, Vec3> pos, HashSet<(int, int)> road, HashSet<(int, int)> both,
        int src, int dst) =>
        ShortestPath(src, dst, u =>
        {
            var pu = pos[u];
            return (adj.GetValueOrDefault(u) ?? []).Where(pos.ContainsKey).Select(v =>
            {
                var pv = pos[v];
                return (v, HopCost(Math.Sqrt(Math.Pow(pu.X - pv.X, 2) + Math.Pow(pu.Y - pv.Y, 2) + Math.Pow(pu.Z - pv.Z, 2)), road.Contains((u, v)), both.Contains((u, v))));
            });
        });
}
