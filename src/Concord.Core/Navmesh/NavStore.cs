using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Util;

namespace Concord.Core.Navmesh;

/// <summary>The navmesh state of a workspace (state\navmesh\): findings, a snapshot of every winning navmesh (winner,
/// stack, a hash of its geometry, provenance) and of every live portal (source triangle -> target triangle + where
/// that target triangle stood), so the next scan can say "this update changed navmesh X, and these links into it now
/// point at triangles that moved or no longer exist".</summary>
public static class NavStore
{
    public static string Dir(string stateDir) => Path.Combine(stateDir, "navmesh");

    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = false };

    public static Dictionary<string, object?> Row(Finding f)
    {
        var r = new Dictionary<string, object?> { ["id"] = f.Id, ["check"] = f.Check, ["sev"] = f.Sev, ["code"] = f.Code, ["score"] = f.Score,
            ["inherited"] = f.Inherited, ["what"] = f.What };
        foreach (var (k, v) in f.D) r[k] = v;
        return r;
    }

    public static void WriteFindings(string dir, NavChecker c)
    {
        Directory.CreateDirectory(dir);
        var rows = c.F.OrderByDescending(f => f.Score).ThenBy(f => NavChecker.SevRank[f.Sev]).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();
        AtomicFile.Write(Path.Combine(dir, "findings.jsonl"), s =>
        {
            using var w = new StreamWriter(s, new UTF8Encoding(false), 1 << 16, leaveOpen: true);
            foreach (var f in rows) w.WriteLine(JsonSerializer.Serialize(Row(f), Opt));
        });
        string[] cols = ["id", "check", "sev", "score", "inherited", "space", "what", "navm", "winner", "target", "target_winner", "door", "goal", "kind", "cls"];
        AtomicFile.Write(Path.Combine(dir, "findings.tsv"), s =>
        {
            using var w = new StreamWriter(s, new UTF8Encoding(false), 1 << 16, leaveOpen: true);
            w.WriteLine(string.Join('\t', cols));
            foreach (var f in rows)
            {
                var r = Row(f);
                w.WriteLine(string.Join('\t', cols.Select(k => (r.GetValueOrDefault(k)?.ToString() ?? "").Replace('\t', ' ').Replace('\n', ' '))));
            }
        });
        AtomicFile.WriteAllText(Path.Combine(dir, "families.json"), JsonSerializer.Serialize(c.Families, new JsonSerializerOptions { WriteIndented = true }));
        if (c.GoalVerdicts.Count > 0)
            AtomicFile.WriteAllLines(Path.Combine(dir, "goals.tsv"),
                new[] { "goal\tverdict\tspace\tpos\tmeshes" }.Concat(c.GoalVerdicts.Select(g =>
                    $"{g["goal"]}\t{g["verdict"]}\t{g["space"]}\t[{string.Join(", ", (int[])g["pos"]!)}]\t{g["meshes"]}")));
    }

    // ------------------------------------------------------------------ snapshot + diff

    public sealed record MeshSnap(string K, string W, List<string> St, string H, int Nt, int Nl, string Sp, string? Prov);
    public sealed record LinkSnap(string A, int T, string X, int U, int Cx, int Cy, int Cz);
    public sealed record Snapshot(string When, List<string> Plugins, List<MeshSnap> Meshes, List<LinkSnap> Links, Dictionary<string, string> Nvmi, string? Nvpp);

    public static Snapshot Take(NavChecker c)
    {
        var I = c.I;
        var meshes = new List<MeshSnap>();
        foreach (var m in c.Meshes)
        {
            var v = I.Navm[m.Key][^1];
            var prov = c.BroughtBack.TryGetValue(m.Key, out var b) ? $"retired by {c.P(b.RetiredBy)}, back by {(b.BackBy is { } x ? c.P(x) : "?")}"
                : c.Retired.TryGetValue(m.Key, out var r) ? $"retired by {c.P(r.By)}" : null;
            meshes.Add(new MeshSnap(c.K(m.Key), c.P(m.P), I.Navm[m.Key].Select(x => c.P(x.P)).ToList(), $"{v.Rec.Summary?.Hash ?? 0:X16}",
                m.N.T.Length, m.N.Links.Length, c.SpaceName(m.Space, m.Grid), prov));
        }
        var links = new List<LinkSnap>();
        foreach (var m in c.Meshes)
            for (var ti = 0; ti < m.N.T.Length; ti++)
                for (var e = 0; e < 3; e++)
                {
                    var t = m.N.T[ti];
                    if (!t.Portal(e) || t.N(e) < 0 || t.N(e) >= m.LinkTo.Length || m.LinkTo[t.N(e)] is not { } tk) continue;
                    if (!c.MeshIx.TryGetValue(tk, out var tmi)) continue;
                    var u = m.N.Links[t.N(e)].Tri;
                    var tm = c.Meshes[tmi];
                    if (u < 0 || u >= tm.N.T.Length) continue;
                    var tt = tm.N.T[u];
                    if (tt.A < 0 || tt.B < 0 || tt.C < 0 || Math.Max(tt.A, Math.Max(tt.B, tt.C)) >= tm.N.V.Length) continue;
                    Vec3 a = tm.N.V[tt.A], bb = tm.N.V[tt.B], cc = tm.N.V[tt.C];
                    links.Add(new LinkSnap(c.K(m.Key), ti, c.K(tk), u, (int)((a.X + bb.X + cc.X) / 3), (int)((a.Y + bb.Y + cc.Y) / 3), (int)((a.Z + bb.Z + cc.Z) / 3)));
                }
        var nvmi = c.NvmiOf.ToDictionary(kv => c.K(kv.Key), kv => c.P(kv.Value.P));
        return new Snapshot(DateTime.Now.ToString("yyyy-MM-dd HH:mm"), I.Plugins.Select(p => p.Name).ToList(), meshes, links, nvmi,
            I.NvppStack.Count > 0 ? c.P(I.NvppStack[^1].P) : null);
    }

    public static void Save(string dir, Snapshot s)
    {
        Directory.CreateDirectory(dir);
        AtomicFile.Write(Path.Combine(dir, "index.json.gz"), fs =>
        {
            using var gz = new GZipStream(fs, CompressionLevel.Fastest, leaveOpen: true);
            JsonSerializer.Serialize(gz, s, Opt);
        });
    }

    public static Snapshot? Load(string dir)
    {
        var p = Path.Combine(dir, "index.json.gz");
        if (!File.Exists(p)) return null;
        try
        {
            using var fs = File.OpenRead(p);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            return JsonSerializer.Deserialize<Snapshot>(gz, Opt);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or IOException) { return null; }
    }

    public sealed record DiffResult(List<string> Lines, int Changed, int Added, int Removed, int MovedLinks, int GoneLinks);

    /// <summary>What changed since the last scan: navmeshes added / removed / with a new winner or new geometry, and
    /// every portal into a changed navmesh whose target triangle moved (> 16 u) or no longer exists.</summary>
    public static DiffResult Diff(Snapshot prev, Snapshot now)
    {
        var lines = new List<string>();
        var pm = prev.Meshes.ToDictionary(m => m.K);
        var nm = now.Meshes.ToDictionary(m => m.K);
        var added = nm.Keys.Where(k => !pm.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        var removed = pm.Keys.Where(k => !nm.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        var changed = nm.Values.Where(m => pm.TryGetValue(m.K, out var o) && (o.H != m.H || o.W != m.W)).ToList();
        var addedPlugins = now.Plugins.Except(prev.Plugins, StringComparer.OrdinalIgnoreCase).ToList();
        var removedPlugins = prev.Plugins.Except(now.Plugins, StringComparer.OrdinalIgnoreCase).ToList();
        lines.Add($"since {prev.When}: {changed.Count} navmeshes changed, {added.Count} added, {removed.Count} gone; plugins +{addedPlugins.Count} -{removedPlugins.Count}");
        foreach (var p in addedPlugins.Take(10)) lines.Add($"  + plugin {p}");
        foreach (var p in removedPlugins.Take(10)) lines.Add($"  - plugin {p}");
        var prevTarget = new Dictionary<(string, int), (int, int, int)>();
        foreach (var l in prev.Links) prevTarget[(l.X, l.U)] = (l.Cx, l.Cy, l.Cz);
        var changedSet = changed.Select(m => m.K).ToHashSet();
        var moved = new List<string>();
        var gone = new List<string>();
        foreach (var l in now.Links.Where(l => changedSet.Contains(l.X)))
        {
            if (!prevTarget.TryGetValue((l.X, l.U), out var c0)) continue;
            var d = Math.Sqrt(Math.Pow(l.Cx - c0.Item1, 2) + Math.Pow(l.Cy - c0.Item2, 2) + Math.Pow(l.Cz - c0.Item3, 2));
            if (d > 16) moved.Add($"  {l.A} t{l.T} -> {l.X} t{l.U}: that triangle moved {d:0} u (it was at {c0.Item1},{c0.Item2},{c0.Item3})");
        }
        // portals recorded last time into a changed mesh whose triangle is now past its end
        foreach (var l in prev.Links.Where(l => changedSet.Contains(l.X)))
            if (nm.TryGetValue(l.X, out var x) && l.U >= x.Nt)
                gone.Add($"  {l.A} t{l.T} -> {l.X} t{l.U}: {l.X} now has {x.Nt} triangles (winner {x.W})");
        foreach (var m in changed.Take(40))
        {
            var o = pm[m.K];
            lines.Add($"changed {m.K} ({m.Sp}): winner {o.W} -> {m.W}, tris {o.Nt} -> {m.Nt}, links {o.Nl} -> {m.Nl}{(m.Prov != null ? $"; {m.Prov}" : "")}");
        }
        if (changed.Count > 40) lines.Add($"  (+{changed.Count - 40} more changed)");
        if (moved.Count > 0) { lines.Add($"{moved.Count} portals into changed meshes now point at a triangle that moved:"); lines.AddRange(moved.Take(30)); }
        if (gone.Count > 0) { lines.Add($"{gone.Count} portals recorded last time point past the end of a changed mesh:"); lines.AddRange(gone.Take(30)); }
        foreach (var k in added.Take(20)) lines.Add($"added {k} ({nm[k].Sp}, {nm[k].W})");
        foreach (var k in removed.Take(20)) lines.Add($"gone {k} ({pm[k].Sp}, was {pm[k].W})");
        if (prev.Nvpp != now.Nvpp) lines.Add($"preferred pathing (NVPP) winner: {prev.Nvpp} -> {now.Nvpp}");
        var nvmiChanged = now.Nvmi.Count(kv => prev.Nvmi.TryGetValue(kv.Key, out var o) && o != kv.Value);
        if (nvmiChanged > 0) lines.Add($"{nvmiChanged} NVMI entries have a new winning plugin");
        return new DiffResult(lines, changed.Count, added.Count, removed.Count, moved.Count, gone.Count);
    }
}
