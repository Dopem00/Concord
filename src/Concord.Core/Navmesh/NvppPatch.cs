using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace Concord.Core.Navmesh.NaviPatch;

/// <summary>Where a navmesh stands in the plugins read: live (a winning NAVM, not deleted), deleted (the winning NAVM
/// is marked deleted), missing (its own plugin was read and no plugin has a NAVM for it) or unverified (its plugin was not
/// read, so nothing can be said: it is kept as it is).</summary>
public enum NavState { Live, Deleted, Missing, Unverified }

/// <summary>One NAVI / NVPP defect in plain words: a stable code, the plugin it comes from, the navmesh, what is wrong and
/// what the patch does about it.</summary>
public sealed record NaviDefect(string Code, string Plugin, string? Navmesh, string What, string Fix);

/// <summary>The NAVI picture of a load order: the winning NAVM per navmesh, the winning NVMI per navmesh, the NVPP winner,
/// and every defect. Plugins in load order (earliest first); a later plugin wins.</summary>
public sealed class NaviAnalysis
{
    public readonly List<NaviPlugin> Plugins;
    /// <summary>Every plugin name the inputs name (masters, then each input), in load order, first spelling kept.</summary>
    public readonly List<string> Order = [];
    public readonly Dictionary<NaviKey, (int P, NaviNavm M)> NavmWin = [];
    public readonly Dictionary<NaviKey, (int P, NvmiEntry E)> NvmiWin = [];
    public readonly List<NaviDefect> Defects = [];
    public int? NaviWinner, NvppWinner;
    private readonly HashSet<string> _read;

    private NaviAnalysis(List<NaviPlugin> plugins)
    {
        Plugins = plugins;
        _read = plugins.Select(p => p.Name.ToLowerInvariant()).ToHashSet();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plugins)
            foreach (var n in p.Masters.Append(p.Name))
                if (seen.Add(n)) Order.Add(n);
    }

    public string Display(string owner) => Order.FirstOrDefault(o => o.Equals(owner, StringComparison.OrdinalIgnoreCase)) ?? owner;
    public string K(NaviKey? k) => k is { } x ? $"{x.Id:X6}:{Display(x.Owner)}" : "NULL";
    public int Rank(string owner) => Order.FindIndex(o => o.Equals(owner, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : int.MaxValue;

    public NavState State(NaviKey? k)
    {
        if (k is not { } key) return NavState.Missing;
        if (NavmWin.TryGetValue(key, out var w)) return w.M.Deleted ? NavState.Deleted : NavState.Live;
        return _read.Contains(key.Owner) ? NavState.Missing : NavState.Unverified;
    }

    public static bool Dead(NavState s) => s is NavState.Deleted or NavState.Missing;

    private string Why(NaviKey? k) => State(k) switch
    {
        NavState.Deleted => $"deleted by {Plugins[NavmWin[k!.Value].P].Name}",
        NavState.Missing => k == null ? "a NULL FormID" : $"not in {Display(k.Value.Owner)} or any later plugin read",
        _ => "",
    };

    public static NaviAnalysis Run(IEnumerable<NaviPlugin> plugins)
    {
        var a = new NaviAnalysis(plugins.ToList());
        a.Analyse();
        return a;
    }

    private void Add(string code, string plugin, NaviKey? nav, string what, string fix) =>
        Defects.Add(new NaviDefect(code, plugin, nav is { } n ? K(n) : null, what, fix));

    private void Analyse()
    {
        for (var pi = 0; pi < Plugins.Count; pi++)
        {
            var p = Plugins[pi];
            foreach (var e in p.Errors) Add("plugin.unreadable", p.Name, null, e, "the part after the damage is not read");
            foreach (var m in p.Navms) NavmWin[p.R.Key(m.Fid)] = (pi, m);
            if (!p.HasNavi) continue;
            NaviWinner = pi;
            if (p.Nver == null) Add("nver.missing", p.Name, null, "its NAVI record has no NVER (navmesh info version)", $"the patch writes NVER {NaviSig.NverSse}");
            else if (p.Nver != NaviSig.NverSse)
                Add("nver.mismatch", p.Name, null, $"its NAVI says NVER {p.Nver}, Skyrim SE / AE uses {NaviSig.NverSse}", $"the patch writes NVER {NaviSig.NverSse}");
            var inPlugin = new Dictionary<NaviKey, int>();
            foreach (var (_, e, err) in p.Nvmi)
            {
                if (e == null) { Add("nvmi.unreadable", p.Name, null, "an NVMI entry it carries cannot be read: " + err, "left out; an earlier plugin's entry is used if there is one"); continue; }
                var key = p.R.Key(e.Nav);
                inPlugin[key] = inPlugin.GetValueOrDefault(key) + 1;
                NvmiWin[key] = (pi, e);
            }
            foreach (var (key, n) in inPlugin.Where(kv => kv.Value > 1))
                Add("nvmi.duplicate", p.Name, key, $"its NAVI has {n} NVMI entries for navmesh {K(key)}", "one entry kept (the last)");
            if (p.NvppRaw != null)
            {
                if (p.Nvpp != null) NvppWinner = pi;
                else Add("nvpp.unreadable", p.Name, null, "its preferred pathing (NVPP) cannot be read: " + p.NvppError,
                    "left out; an earlier plugin's NVPP is used if there is one");
            }
        }
        if (NaviWinner == null) { Add("navi.none", "", null, "none of these plugins has a NAVI record", "nothing to patch"); return; }

        // NVMI against the winning NAVMs
        foreach (var (key, (pi, e)) in NvmiWin.OrderBy(kv => Rank(kv.Key.Owner)).ThenBy(kv => kv.Key.Id))
        {
            var p = Plugins[pi];
            var st = State(key);
            if (Dead(st))
            {
                Add(st == NavState.Deleted ? "nvmi.stale_deleted" : "nvmi.stale_missing", p.Name, key,
                    $"its NVMI entry is for navmesh {K(key)}, {Why(key)}", "dropped from the patch");
                continue;
            }
            foreach (var (list, label) in new[] { (e.Merged, "merged-to"), (e.Preferred, "preferred-merges") })
                foreach (var f in list)
                    if (p.R[f] is var nk && Dead(State(nk)))
                        Add("nvmi.dangling_neighbour", p.Name, key, $"the NVMI of {K(key)} lists {K(nk)} in its {label} list, {Why(nk)}", "that neighbour dropped from the list");
            if (st == NavState.Live && NavmWin[key] is var (mp, m) && m.Head is { } h && !ParentMatches(p, e, Plugins[mp], h))
                Add("nvmi.parent_mismatch", p.Name, key,
                    $"the NVMI of {K(key)} places it in {Place(p.R, e.World, e.Parent)}, its navmesh ({Plugins[mp].Name}) is in {Place(Plugins[mp].R, h.World, h.CellRef)}",
                    "worldspace and cell taken from the navmesh");
        }
        foreach (var (key, (pi, m)) in NavmWin.OrderBy(kv => Rank(kv.Key.Owner)).ThenBy(kv => kv.Key.Id))
        {
            if (m.Deleted || NvmiWin.ContainsKey(key)) continue;
            Add("nvmi.missing", Plugins[pi].Name, key, $"navmesh {K(key)} wins and no NAVI has an NVMI entry for it",
                m.Head != null ? "an entry rebuilt from the navmesh itself (location, cell, doors)" : $"cannot be rebuilt: its navmesh is unreadable ({m.Error})");
        }

        // NVPP
        if (NvppWinner is not { } wp) return;
        var w = Plugins[wp];
        var nvpp = w.Nvpp!;
        if (!nvpp.IsMatrix)
            Add("nvpp.shape", w.Name, null, $"its NVPP has {nvpp.Paths.Count} paths for {nvpp.Index.Count} hubs (expected {nvpp.Index.Count * nvpp.Index.Count}, ordinals 0..{nvpp.Index.Count - 1})",
                "paths repaired one by one; the shape is kept as it is");
        foreach (var (hub, ord) in nvpp.Index)
            if (w.R[hub] is var hk && Dead(State(hk)))
                Add("nvpp.dangling_hub", w.Name, hk, $"preferred-pathing hub {K(hk)} (ordinal {ord}) is {Why(hk)}",
                    nvpp.IsMatrix ? "the hub and its paths dropped; the other hubs renumbered" : "the hub dropped from the index");
        for (var i = 0; i < nvpp.Paths.Count; i++)
        {
            var dead = nvpp.Paths[i].Select(f => w.R[f]).Where(k => Dead(State(k))).Distinct().ToList();
            if (dead.Count > 0)
                Add("nvpp.dangling_path", w.Name, null,
                    $"preferred path {i} runs through {dead.Count} gone navmesh(es): {string.Join(", ", dead.Take(5).Select(d => $"{K(d)} ({Why(d)})"))}",
                    "rerouted over the live navmeshes' portals (shortest weighted route), else cut to a direct hop");
        }
    }

    private static bool ParentMatches(NaviPlugin np, NvmiEntry e, NaviPlugin mp, NvnmHead h)
    {
        if (np.R[e.World] != mp.R[h.World]) return false;
        return h.World != 0
            ? e.Parent.AsSpan().SequenceEqual(h.CellRef)
            : np.R[BinaryPrimitives.ReadUInt32LittleEndian(e.Parent)] == mp.R[BinaryPrimitives.ReadUInt32LittleEndian(h.CellRef)];
    }

    private string Place(NaviResolver r, uint world, byte[] parent) => world != 0
        ? $"worldspace {K(r[world])} cell {BinaryPrimitives.ReadInt16LittleEndian(parent.AsSpan(2))},{BinaryPrimitives.ReadInt16LittleEndian(parent)}"
        : $"interior cell {K(r[BinaryPrimitives.ReadUInt32LittleEndian(parent)])}";
}

/// <summary>One NVMI entry of the patch, with global keys (re-encoded against the patch's own masters).</summary>
public sealed class NvmiOut
{
    public NaviKey Nav;
    public uint Flags, Pmf, Crc;
    public NaviVec Loc;
    public List<NaviKey> Merged = [], Preferred = [];
    public List<(uint Crc, NaviKey? Door)> Doors = [];
    public byte IslandFlag;
    public byte[] IslandRaw = [];
    public NaviKey? World, ParentCell;
    public byte[] Grid = new byte[4];
    public string Source = "", Action = "kept";

    public IEnumerable<NaviKey> Keys()
    {
        yield return Nav;
        foreach (var k in Merged) yield return k;
        foreach (var k in Preferred) yield return k;
        foreach (var (_, d) in Doors) if (d is { } dk) yield return dk;
        if (World is { } w) yield return w;
        if (ParentCell is { } c) yield return c;
    }
}

/// <summary>What the patch will hold and why: the merged and repaired NAVI, the masters it needs, the counts behind the
/// preview. <see cref="Encode"/> makes the plugin's bytes.</summary>
public sealed class NaviPatchPlan
{
    public required NaviAnalysis A;
    public NaviKey NaviKey;
    public ushort NaviVersion = 44, NaviUnknown;
    public List<NvmiOut> Nvmi = [];
    public List<(NaviKey? Hub, uint Ordinal)> Hubs = [];
    public List<List<NaviKey?>> Paths = [];
    public bool HasNvpp;
    public string? NvppFrom;
    public List<NaviKey?>? Nvsi;
    public List<NaviSub> OtherFields = [];
    public List<string> Masters = [];
    public bool Esl;
    public int NvmiKept, NvmiRepaired, NvmiRebuilt, NvmiPruned, NvmiNotRebuilt;
    public int HubsPruned, PathsKept, PathsRerouted, PathsUnreachable, Unverified;
    public List<string> Notes = [];

    public const string Author = "Concord";

    /// <summary>Every key the patch writes (each owner must be a master).</summary>
    public IEnumerable<NaviKey> Keys()
    {
        yield return NaviKey;
        foreach (var e in Nvmi) foreach (var k in e.Keys()) yield return k;
        foreach (var (h, _) in Hubs) if (h is { } hk) yield return hk;
        foreach (var p in Paths) foreach (var k in p) if (k is { } pk) yield return pk;
        if (Nvsi != null) foreach (var k in Nvsi) if (k is { } sk) yield return sk;
    }

    private uint Enc(NaviKey? k)
    {
        if (k is not { } key) return 0;
        var i = Masters.FindIndex(m => m.Equals(key.Owner, StringComparison.OrdinalIgnoreCase));
        if (i < 0) throw new InvalidOperationException($"{A.K(key)}: its plugin is not a master of the patch");
        return (uint)i << 24 | key.Id;
    }

    public byte[] NaviBody()
    {
        var subs = new List<NaviSub> { new(NaviSig.Nver, BitConverter.GetBytes(NaviSig.NverSse)) };
        foreach (var e in Nvmi)
        {
            var parent = e.World != null ? e.Grid : BitConverter.GetBytes(Enc(e.ParentCell));
            var x = new NvmiEntry
            {
                Nav = Enc(e.Nav), Flags = e.Flags, Loc = e.Loc, Pmf = e.Pmf,
                Merged = e.Merged.Select(k => Enc(k)).ToArray(), Preferred = e.Preferred.Select(k => Enc(k)).ToArray(),
                Doors = e.Doors.Select(d => (d.Crc, Enc(d.Door))).ToArray(),
                IslandFlag = e.IslandFlag, IslandRaw = e.IslandRaw, Crc = e.Crc, World = Enc(e.World), Parent = parent,
            };
            subs.Add(new NaviSub(NaviSig.Nvmi, x.Encode()));
        }
        if (HasNvpp)
        {
            var n = new NvppData { Paths = Paths.Select(p => p.Select(Enc).ToArray()).ToList(), Index = Hubs.Select(h => (Enc(h.Hub), h.Ordinal)).ToList() };
            subs.Add(new NaviSub(NaviSig.Nvpp, n.Encode()));
        }
        if (Nvsi != null)
            subs.Add(new NaviSub(NaviSig.Nvsi, Nvsi.SelectMany(k => BitConverter.GetBytes(Enc(k))).ToArray()));
        subs.AddRange(OtherFields);
        return NaviFraming.Encode(subs);
    }

    /// <summary>The whole plugin: TES4 (HEDR, CNAM, SNAM, MAST / DATA per master), one GRUP NAVI holding the NAVI record.</summary>
    public byte[] Encode()
    {
        var body = NaviBody();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        using var hs = new MemoryStream();
        using (var hw = new BinaryWriter(hs, System.Text.Encoding.Latin1, true))
        {
            var hedr = new byte[12];
            BinaryPrimitives.WriteSingleLittleEndian(hedr, 1.71f);
            BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(4), 2);       // the GRUP and the NAVI record
            BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(8), 0x800);   // next object id: the patch defines none
            NaviFraming.Write(hw, NaviSig.Hedr, hedr);
            NaviFraming.Write(hw, NaviSig.Cnam, NaviFraming.ZString(Author));
            NaviFraming.Write(hw, NaviSig.Snam, NaviFraming.ZString(
                $"Concord NAVI patch: navmesh info and preferred pathing merged and repaired for {A.Plugins.Count} plugin(s). Load it after them."));
            foreach (var m in Masters)
            {
                NaviFraming.Write(hw, NaviSig.Mast, Formats.EspRecords.PluginNameBytes(m));
                NaviFraming.Write(hw, NaviSig.Data, new byte[8]);
            }
        }
        var header = hs.ToArray();
        w.Write(NaviSig.Tes4); w.Write((uint)header.Length); w.Write(Esl ? NaviSig.FLight : 0u); w.Write(0u); w.Write(0u);
        w.Write((ushort)44); w.Write((ushort)0);
        w.Write(header);
        w.Write(NaviSig.Grup); w.Write((uint)(24 + 24 + body.Length)); w.Write(NaviSig.Navi); w.Write(0); w.Write(0u); w.Write(0u);
        w.Write(NaviSig.Navi); w.Write((uint)body.Length); w.Write(0u); w.Write(Enc(NaviKey)); w.Write(0u);
        w.Write(NaviVersion); w.Write(NaviUnknown);
        w.Write(body);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>The preview in plain words.</summary>
    public List<string> Preview(string outPath, bool dryRun, long bytes)
    {
        var l = new List<string>
        {
            $"NAVI patch for {A.Plugins.Count} plugin(s): {string.Join(", ", A.Plugins.Select(p => p.Name))}",
            $"  defects found: {A.Defects.Count}",
        };
        foreach (var g in A.Defects.GroupBy(d => d.Code))
        {
            l.Add($"    {g.Key}: {g.Count()} -> {g.First().Fix}");
            foreach (var d in g.Take(5)) l.Add($"      - {(d.Plugin.Length > 0 ? d.Plugin + ": " : "")}{d.What}");
            if (g.Count() > 5) l.Add($"      ... and {g.Count() - 5} more (--json lists every one)");
        }
        l.Add($"  navmesh info (NVMI): {Nvmi.Count} written - {NvmiKept} kept as they are, {NvmiRepaired} repaired, {NvmiRebuilt} rebuilt from their navmesh; " +
              $"{NvmiPruned} dropped{(NvmiNotRebuilt > 0 ? $", {NvmiNotRebuilt} missing and not rebuildable" : "")}");
        l.Add(HasNvpp
            ? $"  preferred pathing (NVPP, from {NvppFrom}): {Hubs.Count} hubs ({HubsPruned} dropped), {Paths.Count} paths - {PathsKept} kept, {PathsRerouted} rerouted, {PathsUnreachable} cut to a direct hop (no live route found)"
            : "  preferred pathing (NVPP): none of these plugins has one; none written");
        if (Unverified > 0) l.Add($"  {Unverified} navmesh reference(s) belong to plugins not read (pass them in --plugins to check them): kept as they are");
        l.Add($"  masters the patch needs ({Masters.Count}): {string.Join(", ", Masters)}");
        l.Add($"  ESL flag: {(Esl ? "yes (the patch adds no records of its own, so it may be light)" : "no (--esl sets it; the patch is eligible)")}");
        l.Add(dryRun ? $"  dry run: nothing written; {outPath} would be {bytes:N0} bytes" : $"  written: {outPath} ({bytes:N0} bytes)");
        l.Add("  load it after every plugin above (last among the navmesh plugins)");
        foreach (var n in Notes) l.Add("  note: " + n);
        return l;
    }
}

/// <summary>Builds the patch plan from an analysis: winning NVMI kept (dead neighbours dropped, a wrong cell taken from the
/// navmesh), NVMI rebuilt for winning navmeshes without one, stale entries dropped, NVPP with dead hubs dropped and broken
/// paths rerouted over the live navmeshes' portal graph by the Navmesh Doctor's weighted Dijkstra (NavPlan.ShortestPath),
/// cut to a direct hop only when no live route exists.</summary>
public static class NaviPatchBuilder
{
    public static NaviPatchPlan Build(NaviAnalysis a, bool esl)
    {
        if (a.NaviWinner is not { } nw) throw new InvalidOperationException("none of these plugins has a NAVI record: nothing to patch");
        var np = a.Plugins[nw];
        var plan = new NaviPatchPlan { A = a, NaviKey = np.R.Key(np.NaviFid), NaviVersion = np.NaviVersion, NaviUnknown = np.NaviUnknown, Esl = esl };
        if (plan.NaviKey.Id != NaviSig.NaviObjectId)
            plan.Notes.Add($"the NAVI record of {np.Name} is {a.K(plan.NaviKey)}, not Skyrim.esm's 012FB4; the patch overrides that one");
        var unverified = new HashSet<NaviKey>();
        void Seen(NaviKey? k) { if (k is { } x && a.State(x) == NavState.Unverified) unverified.Add(x); }

        // NVMI: the winners
        foreach (var (key, (pi, e)) in a.NvmiWin.OrderBy(kv => a.Rank(kv.Key.Owner)).ThenBy(kv => kv.Key.Id))
        {
            var st = a.State(key);
            if (NaviAnalysis.Dead(st)) { plan.NvmiPruned++; continue; }
            Seen(key);
            var p = a.Plugins[pi];
            var o = new NvmiOut
            {
                Nav = key, Flags = e.Flags, Pmf = e.Pmf, Crc = e.Crc, Loc = e.Loc, IslandFlag = e.IslandFlag, IslandRaw = e.IslandRaw,
                Doors = e.Doors.Select(d => (d.Crc, p.R[d.Door])).ToList(), World = p.R[e.World], Source = p.Name,
            };
            if (e.Exterior) o.Grid = e.Parent.ToArray(); else o.ParentCell = p.R[e.ParentCell];
            var changed = false;
            foreach (var (src, dst) in new[] { (e.Merged, o.Merged), (e.Preferred, o.Preferred) })
                foreach (var f in src)
                {
                    var k = p.R[f];
                    if (NaviAnalysis.Dead(a.State(k))) { changed = true; continue; }
                    Seen(k);
                    dst.Add(k!.Value);
                }
            if (st == NavState.Live && a.NavmWin[key] is var (mp, m) && m.Head is { } h)
            {
                var mr = a.Plugins[mp].R;
                var world = mr[h.World];
                var cell = h.World == 0 ? mr[BinaryPrimitives.ReadUInt32LittleEndian(h.CellRef)] : null;
                var same = o.World == world && (h.World != 0 ? o.Grid.AsSpan().SequenceEqual(h.CellRef) && o.ParentCell == null : o.ParentCell == cell);
                if (!same)
                {
                    o.World = world;
                    if (h.World != 0) { o.Grid = h.CellRef.ToArray(); o.ParentCell = null; }
                    else { o.ParentCell = cell; o.Grid = new byte[4]; }
                    changed = true;
                }
            }
            o.Action = changed ? "repaired" : "kept";
            if (changed) plan.NvmiRepaired++; else plan.NvmiKept++;
            plan.Nvmi.Add(o);
        }
        // NVMI: rebuilt for winning navmeshes that have none
        foreach (var (key, (mp, m)) in a.NavmWin.OrderBy(kv => a.Rank(kv.Key.Owner)).ThenBy(kv => kv.Key.Id))
        {
            if (m.Deleted || a.NvmiWin.ContainsKey(key)) continue;
            if (m.Head is not { } h) { plan.NvmiNotRebuilt++; continue; }
            var r = a.Plugins[mp].R;
            var o = new NvmiOut
            {
                Nav = key, Crc = h.Crc, Loc = h.Centre, World = r[h.World], Source = a.Plugins[mp].Name, Action = "rebuilt",
                Doors = h.Doors.Select(d => (d.Crc, r[d.Door])).ToList(),
            };
            if (h.World != 0) o.Grid = h.CellRef.ToArray(); else o.ParentCell = r[BinaryPrimitives.ReadUInt32LittleEndian(h.CellRef)];
            plan.Nvmi.Add(o);
            plan.NvmiRebuilt++;
        }
        plan.Nvmi = plan.Nvmi.OrderBy(o => a.Rank(o.Nav.Owner)).ThenBy(o => o.Nav.Id).ToList();
        if (plan.NvmiRebuilt > 0)
            plan.Notes.Add($"{plan.NvmiRebuilt} NVMI entr{(plan.NvmiRebuilt == 1 ? "y was" : "ies were")} rebuilt from the navmesh alone (centre, cell, doors; no merge lists " +
                           "or island data): good enough for the game to find the navmesh; a Creation Kit finalize gives the full entry");

        // NVPP
        if (a.NvppWinner is { } wp)
        {
            var w = a.Plugins[wp];
            var nvpp = w.Nvpp!;
            plan.HasNvpp = true;
            plan.NvppFrom = w.Name;
            var graph = Graph(a, plan);
            var hubs = nvpp.Index.Select(x => (Hub: w.R[x.Hub], x.Ordinal)).ToList();
            foreach (var (h, _) in hubs) Seen(h);
            var paths = nvpp.Paths.Select(x => x.Select(f => w.R[f]).ToList()).ToList();
            if (nvpp.IsMatrix)
            {
                var n = hubs.Count;
                var byOrd = hubs.OrderBy(x => x.Ordinal).ToList();
                var keep = byOrd.Select((x, i) => (x.Hub, Old: i)).Where(x => !NaviAnalysis.Dead(a.State(x.Hub))).ToList();
                plan.HubsPruned = n - keep.Count;
                var newOrd = keep.Select((x, i) => (x.Old, New: i)).ToDictionary(x => x.Old, x => (uint)x.New);
                // the index keeps its own order; each surviving hub gets its new ordinal
                plan.Hubs = hubs.Where(x => !NaviAnalysis.Dead(a.State(x.Hub))).Select(x => (x.Hub, newOrd[(int)x.Ordinal])).ToList();
                foreach (var (ha, oa) in keep)
                    foreach (var (hb, ob) in keep)
                        plan.Paths.Add(Repair(a, plan, graph, paths[oa * n + ob], ha, hb, Seen));
            }
            else
            {
                plan.Hubs = hubs.Where(x => !NaviAnalysis.Dead(a.State(x.Hub))).ToList();
                plan.HubsPruned = hubs.Count - plan.Hubs.Count;
                foreach (var p in paths)
                {
                    var live = p.Where(k => !NaviAnalysis.Dead(a.State(k))).ToList();
                    // a path with no live navmesh left has nothing to route between (an empty path stays as it is: kept)
                    plan.Paths.Add(live.Count == 0 && p.Count > 0 ? CountUnreachable(plan, [])
                        : Repair(a, plan, graph, p, live.FirstOrDefault(), live.LastOrDefault(), Seen));
                }
            }
        }

        // NVSI (FormID list) from the NAVI winner, gone navmeshes dropped; any other NAVI field kept as it is
        if (np.Nvsi is { } nvsi)
        {
            plan.Nvsi = nvsi.Select(f => np.R[f]).Where(k => !NaviAnalysis.Dead(a.State(k))).ToList();
            foreach (var k in plan.Nvsi) Seen(k);
        }
        plan.OtherFields = np.OtherNaviFields.ToList();
        if (plan.OtherFields.Count > 0)
            plan.Notes.Add($"NAVI field(s) {string.Join(", ", plan.OtherFields.Select(f => f.Name).Distinct())} of {np.Name} kept byte for byte (not re-mapped to the patch's masters)");

        plan.Unverified = unverified.Count;
        var owners = plan.Keys().Select(k => k.Owner).ToHashSet(StringComparer.OrdinalIgnoreCase);
        plan.Masters = a.Order.Where(owners.Contains).ToList();
        if (plan.NvmiPruned > 0)
            plan.Notes.Add("a dropped NVMI entry is left out of the patch only: the plugin that carries it may still hand it to the game; clean it there (the defects name each)");
        return plan;
    }

    private static List<NaviKey?> CountUnreachable(NaviPatchPlan plan, List<NaviKey?> p) { plan.PathsUnreachable++; return p; }

    private static List<NaviKey?> Repair(NaviAnalysis a, NaviPatchPlan plan, RouteGraph graph, List<NaviKey?> path,
        NaviKey? from, NaviKey? to, Action<NaviKey?> seen)
    {
        if (!path.Any(k => NaviAnalysis.Dead(a.State(k))))
        {
            foreach (var k in path) seen(k);
            plan.PathsKept++;
            return path;
        }
        if (from is not { } f || to is not { } t) return CountUnreachable(plan, []);
        if (f == t) { plan.PathsRerouted++; return [f]; }
        // the Navmesh Doctor's router (NavPlan): weighted Dijkstra over live (or unverified) navmeshes; a direct hop only
        // when no live route exists
        if (NavPlan.ShortestPath(f, t, graph.Edges) is not { } found) return CountUnreachable(plan, [f, t]);
        var route = found.Select(k => (NaviKey?)k).ToList();
        foreach (var k in route) seen(k);
        plan.PathsRerouted++;
        return route;
    }

    /// <summary>The mesh-level route graph of the live (or unverified) navmeshes, gone ones left out: each winning
    /// navmesh's edge links (portals, directed: x links into y) and each written NVMI entry's merged / preferred
    /// neighbours. Every hop is walkable both ways, as before, and weighted as the Navmesh Doctor's NVPP plan weighs it
    /// (<see cref="NavPlan.HopCost"/>): the distance between the navmeshes' centres (vertex centre, else the NVMI
    /// location, else one exterior cell), a road (an NVMI preferred merge) at half, a hop without portals both ways at
    /// <see cref="NavPlan.OneWayCost"/> times; plus one unit per hop, so equal lengths prefer fewer navmeshes.</summary>
    internal sealed class RouteGraph
    {
        public const double UnknownDistance = 4096;
        public readonly Dictionary<NaviKey, HashSet<NaviKey>> Adj = [];
        public readonly HashSet<(NaviKey, NaviKey)> Portal = [], Road = [];
        public readonly Dictionary<NaviKey, NaviVec> Pos = [];

        public double Cost(NaviKey u, NaviKey v)
        {
            var d = Pos.TryGetValue(u, out var pu) && Pos.TryGetValue(v, out var pv)
                ? Math.Sqrt(Math.Pow(pu.X - pv.X, 2) + Math.Pow(pu.Y - pv.Y, 2) + Math.Pow(pu.Z - pv.Z, 2))
                : UnknownDistance;
            return NavPlan.HopCost(d + 1, Road.Contains((u, v)), Portal.Contains((u, v)) && Portal.Contains((v, u)));
        }

        public IEnumerable<(NaviKey, double)> Edges(NaviKey u) => (Adj.GetValueOrDefault(u) ?? []).Select(v => (v, Cost(u, v)));
    }

    internal static RouteGraph Graph(NaviAnalysis a, NaviPatchPlan plan)
    {
        var g = new RouteGraph();
        bool Edge(NaviKey x, NaviKey y)
        {
            if (x == y || NaviAnalysis.Dead(a.State(x)) || NaviAnalysis.Dead(a.State(y))) return false;
            if (!g.Adj.TryGetValue(x, out var sx)) g.Adj[x] = sx = [];
            if (!g.Adj.TryGetValue(y, out var sy)) g.Adj[y] = sy = [];
            sx.Add(y); sy.Add(x);
            return true;
        }
        foreach (var (key, (p, m)) in a.NavmWin)
            if (!m.Deleted && m.Head is { } h)
            {
                g.Pos[key] = h.Centre;
                foreach (var l in h.LinkNavs)
                    if (a.Plugins[p].R[l] is { } t && Edge(key, t)) g.Portal.Add((key, t));
            }
        foreach (var e in plan.Nvmi)
        {
            g.Pos.TryAdd(e.Nav, e.Loc);
            foreach (var nb in e.Merged.Concat(e.Preferred)) Edge(e.Nav, nb);
            foreach (var nb in e.Preferred) { g.Road.Add((e.Nav, nb)); g.Road.Add((nb, e.Nav)); }
        }
        return g;
    }
}

/// <summary>Writes the patch: only to a new file (never over an existing one, never with the name of an input or a
/// master), through a temporary file in the same folder, then verifies it from disk.</summary>
public static class NaviPatchWriter
{
    public static string? Refusal(string outPath, NaviAnalysis a)
    {
        var ext = Path.GetExtension(outPath).ToLowerInvariant();
        if (ext is not (".esp" or ".esl")) return $"--out must end in .esp or .esl (got '{Path.GetFileName(outPath)}')";
        var full = Path.GetFullPath(outPath);
        if (a.Plugins.Any(p => p.Path.Length > 0 && string.Equals(Path.GetFullPath(p.Path), full, StringComparison.OrdinalIgnoreCase)))
            return $"{outPath} is one of the input plugins: the patch is always a new file";
        var name = Path.GetFileName(outPath);
        if (a.Order.Any(o => o.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return $"{name} is the name of a plugin in this load order: pick a new name";
        if (File.Exists(full)) return $"{outPath} already exists: the patch is only written to a new file (pick a new name, or remove the old one yourself)";
        if (Path.GetDirectoryName(full) is { } dir && !Directory.Exists(dir)) return $"no folder {dir}";
        return null;
    }

    public static void Write(string outPath, byte[] bytes)
    {
        var full = Path.GetFullPath(outPath);
        var tmp = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, full, overwrite: false);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}

/// <summary>JSON for the CLI (--json) and any later window page.</summary>
public static class NaviJson
{
    public static JsonArray Defects(NaviAnalysis a) => new(a.Defects.Select(d => (JsonNode)new JsonObject
    {
        ["code"] = d.Code, ["plugin"] = d.Plugin, ["navmesh"] = d.Navmesh, ["what"] = d.What, ["fix"] = d.Fix,
    }).ToArray());

    public static JsonObject Check(NaviAnalysis a) => new()
    {
        ["plugins"] = new JsonArray(a.Plugins.Select(p => (JsonNode)new JsonObject
        {
            ["name"] = p.Name, ["navi"] = p.HasNavi, ["nver"] = p.Nver, ["nvmi"] = p.Nvmi.Count, ["nvpp"] = p.Nvpp != null,
            ["navm"] = p.Navms.Count, ["errors"] = new JsonArray(p.Errors.Select(e => (JsonNode)e!).ToArray()),
        }).ToArray()),
        ["navi_winner"] = a.NaviWinner is { } n ? a.Plugins[n].Name : null,
        ["nvpp_winner"] = a.NvppWinner is { } v ? a.Plugins[v].Name : null,
        ["navmeshes_live"] = a.NavmWin.Count(x => !x.Value.M.Deleted),
        ["navmeshes_deleted"] = a.NavmWin.Count(x => x.Value.M.Deleted),
        ["nvmi_winners"] = a.NvmiWin.Count,
        ["defect_count"] = a.Defects.Count,
        ["defects"] = Defects(a),
    };

    public static JsonObject Plan(NaviPatchPlan p, string outPath, bool dryRun, long bytes) => new()
    {
        ["out"] = outPath, ["dry_run"] = dryRun, ["bytes"] = bytes, ["esl"] = p.Esl,
        ["masters"] = new JsonArray(p.Masters.Select(m => (JsonNode)m!).ToArray()),
        ["navi"] = p.A.K(p.NaviKey),
        ["nvmi"] = new JsonObject
        {
            ["written"] = p.Nvmi.Count, ["kept"] = p.NvmiKept, ["repaired"] = p.NvmiRepaired, ["rebuilt"] = p.NvmiRebuilt,
            ["pruned"] = p.NvmiPruned, ["not_rebuildable"] = p.NvmiNotRebuilt,
        },
        ["nvpp"] = new JsonObject
        {
            ["from"] = p.NvppFrom, ["hubs"] = p.Hubs.Count, ["hubs_pruned"] = p.HubsPruned, ["paths"] = p.Paths.Count,
            ["kept"] = p.PathsKept, ["rerouted"] = p.PathsRerouted, ["unreachable"] = p.PathsUnreachable,
        },
        ["unverified_refs"] = p.Unverified,
        ["notes"] = new JsonArray(p.Notes.Select(n => (JsonNode)n!).ToArray()),
        ["defect_count"] = p.A.Defects.Count,
        ["defects"] = Defects(p.A),
    };
}
