using System.Collections.Concurrent;

namespace Concord.Core.Navmesh;

/// <summary>Where a navmesh lives: a worldspace (exterior) or an interior cell.</summary>
public readonly record struct Space(bool Interior, FKey Key);

public sealed record NavVersion(int P, uint Flags, FKey? Cell, NavmRec Rec)
{
    public bool Deleted => (Flags & Rec_.Deleted) != 0;
}

internal static class Rec_ { public const uint Deleted = 0x20; }

public sealed class CellInfo
{
    public FKey? World;
    public (int X, int Y)? Grid;
    public string? Edid;
    public bool Interior;
    public List<int> Stack = [];
}

public sealed class RefInfo
{
    public int P;
    public uint Flags;
    public FKey? Base;
    public FKey? Cell;
    public Vec3 Pos;
    public FKey? XtelDoor;
    public Vec3 XtelPos;
    public FKey? XndpNav;
    public int XndpTri;
    public bool Xmrk;
    public string? Edid;
    public List<int> Stack = [];
}

/// <summary>A live winning navmesh, parsed, FormIDs resolved.</summary>
public sealed class Mesh
{
    public required FKey Key;
    public required int P;
    public required Nvnm N;
    public required FKey?[] LinkTo;
    public required FKey?[] DoorRef;
    public required Space Space;
    public (int X, int Y)? Grid;
}

/// <summary>Every plugin's navmesh data merged in load order. Each record keeps its override stack, so a check can say
/// who retired a navmesh (sank it below ground / cut its portals) and who brought it back.</summary>
public sealed class NavIndex
{
    public List<PluginNav> Plugins = [];
    public List<Resolver> R = [];
    public Dictionary<string, int> Pos = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Case = [];
    public Dictionary<FKey, List<NavVersion>> Navm = [];
    public Dictionary<FKey, List<(int P, byte[] Raw)>> NvmiByNav = [];
    public List<(int P, byte[] Raw)> NvppStack = [];
    public Dictionary<FKey, CellInfo> Cells = [];
    public Dictionary<FKey, List<int>> Worlds = [];
    public Dictionary<FKey, string> WorldEdid = [];
    public Dictionary<FKey, (string Sig, string Edid)> Bases = [];
    public Dictionary<FKey, RefInfo> Refs = [];
    public List<string> Errors = [];

    public string Name(int p) => Plugins[p].Name;
    public string K(FKey? k) => k is { } x ? $"{x.Id:X6}:{Case.GetValueOrDefault(x.Owner, x.Owner)}" : "NULL";

    /// <summary>Plugins whose raw refs stay after the merge (the base game's, for the vanilla baseline). Others drop them.</summary>
    public Func<string, bool>? KeepRefs;

    /// <summary>Refs kept whatever their base (a goals file's refs); the others only when they are doors, markers or furniture.</summary>
    public HashSet<FKey> WantRefs = [];

    /// <summary>Reads the plugins (parallel) and merges them in the given order.</summary>
    public static NavIndex Build(IReadOnlyList<(string Name, string Path)> order, Action<string>? log = null, int threads = 0,
        Func<string, bool>? keepRefs = null, HashSet<FKey>? wantRefs = null)
    {
        var read = new PluginNav[order.Count];
        var opts = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(2, Environment.ProcessorCount - 2) };
        var errs = new ConcurrentBag<string>();
        Parallel.For(0, order.Count, opts, i =>
        {
            try { read[i] = PluginNav.Read(order[i].Path, order[i].Name); }
            catch (IOException e) { read[i] = new PluginNav { Name = order[i].Name, Errors = { e.Message } }; errs.Add(order[i].Name); }
        });
        log?.Invoke($"read {order.Count} plugins");
        return Merge(read, keepRefs, wantRefs);
    }

    public static NavIndex Merge(IEnumerable<PluginNav> plugins, Func<string, bool>? keepRefs = null, HashSet<FKey>? wantRefs = null)
    {
        var ix = new NavIndex { KeepRefs = keepRefs, WantRefs = wantRefs ?? [] };
        foreach (var p in plugins) ix.Add(p);
        return ix;
    }

    private void Add(PluginNav pl)
    {
        var i = Plugins.Count;
        Plugins.Add(pl);
        var R = new Resolver(pl.Masters, pl.Name);
        this.R.Add(R);
        Pos[pl.Name] = i;
        Case[pl.Name.ToLowerInvariant()] = pl.Name;
        foreach (var e in pl.Errors.Take(5)) Errors.Add($"{pl.Name}: {e}");
        foreach (var (fid, (sig, edid)) in pl.Bases)
        {
            var k = R.Key(fid);
            Bases[k] = Bases.TryGetValue(k, out var b) ? (b.Sig, edid.Length > 0 ? edid : b.Edid) : (sig, edid);
        }
        var cellKeys = new FKey[pl.Cells.Count];
        for (var c = 0; c < pl.Cells.Count; c++)
        {
            var cr = pl.Cells[c];
            var k = R.Key(cr.Fid);
            cellKeys[c] = k;
            if (!Cells.TryGetValue(k, out var ci)) Cells[k] = ci = new CellInfo { World = cr.World != 0 ? R.Key(cr.World) : null };
            if (!cr.HasRecord) continue;
            if (cr.HasGrid) ci.Grid = (cr.GX, cr.GY);
            if (cr.Edid != null) ci.Edid = cr.Edid;
            ci.Interior = cr.Interior;
            ci.Stack.Add(i);
        }
        foreach (var (w, wed) in pl.Worlds)
        {
            var k = R.Key(w);
            if (!Worlds.TryGetValue(k, out var l)) Worlds[k] = l = [];
            l.Add(i);
            if (wed is { Length: > 0 }) WorldEdid[k] = wed;
        }
        foreach (var n in pl.Navms)
        {
            var k = R.Key(n.Fid);
            if (!Navm.TryGetValue(k, out var l)) Navm[k] = l = [];
            l.Add(new NavVersion(i, n.Flags, n.Cell >= 0 ? cellKeys[n.Cell] : null, n));
        }
        foreach (var raw in pl.Nvmi)
        {
            var k = R.Key(BitConverter.ToUInt32(raw, 0));
            if (!NvmiByNav.TryGetValue(k, out var l)) NvmiByNav[k] = l = [];
            l.Add((i, raw));
        }
        if (pl.Nvpp != null) NvppStack.Add((i, pl.Nvpp));
        foreach (var r in pl.Refs)
        {
            var k = R.Key(r.Fid);
            var bk = R[r.Base];
            var rel = r.HasXtel || r.HasXndp || r.Xmrk ||
                      (bk is { } b && Bases.TryGetValue(b, out var bs) && bs.Sig is "DOOR" or "FURN" or "IDLM");
            if (!Refs.TryGetValue(k, out var ri))
            {
                if (!rel && !WantRefs.Contains(k)) continue;
                Refs[k] = ri = new RefInfo();
            }
            ri.Stack.Add(i);
            ri.P = i; ri.Flags = r.Flags; ri.Base = bk; ri.Cell = r.Cell >= 0 ? cellKeys[r.Cell] : null; ri.Pos = r.Pos;
            ri.XtelDoor = r.HasXtel ? R[r.XtelDoor] : null; ri.XtelPos = r.XtelPos;
            ri.XndpNav = r.HasXndp ? R[r.XndpNav] : null; ri.XndpTri = r.HasXndp ? r.XndpTri : -1;
            ri.Xmrk = r.Xmrk; ri.Edid = r.Edid ?? ri.Edid;
        }
        // the raw refs are not needed once merged (the base game's stay for the vanilla baseline)
        if (KeepRefs?.Invoke(pl.Name) != true) pl.Refs = [];
    }

    // ---------------- winners ----------------

    public Nvnm? ParseVersion(NavVersion v)
    {
        if (v.Deleted || v.Rec.Error != null) return null;
        var d = Rec.Body(v.Rec.Raw, v.Flags);
        foreach (var (s, o, l) in Rec.Subs(d))
            if (s == 0x4D4E564E) return Nvnm.Parse(d.AsSpan(o, l));
        return null;
    }

    public Mesh? Live(FKey k, out string? error)
    {
        error = null;
        var v = Navm[k][^1];
        if (v.Deleted) return null;
        Nvnm? n;
        try { n = ParseVersion(v); }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            error = "NVNM unreadable: " + e.Message;
            return null;
        }
        if (n == null) { error = v.Rec.Error ?? "no NVNM"; return null; }
        var R = this.R[v.P];
        var space = n.World != 0 ? new Space(false, R.Key(n.World)) : new Space(true, R.Key(n.ParentCell));
        return new Mesh
        {
            Key = k, P = v.P, N = n, Space = space, Grid = n.GridXY,
            LinkTo = n.Links.Select(l => R[l.Nav]).ToArray(),
            DoorRef = n.Doors.Select(d => R[d.Door]).ToArray(),
        };
    }

    public Nvmi? NvmiParsed(int p, byte[] raw, out FKey?[] merged, out FKey?[] preferred, out FKey?[] doors, out FKey? world)
    {
        var e = Nvmi.Parse(raw);
        var R = this.R[p];
        merged = e.Merged.Select(f => R[f]).ToArray();
        preferred = e.Preferred.Select(f => R[f]).ToArray();
        doors = e.Doors.Select(d => R[d.Door]).ToArray();
        world = R[e.World];
        return e;
    }
}
