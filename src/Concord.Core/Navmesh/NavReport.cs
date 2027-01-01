namespace Concord.Core.Navmesh;

/// <summary>The navmesh check for people (the window's Navmesh page, `navmesh show`): a score out of 100, the worst places in
/// plain words, whose navmesh wins there, and what a re-bake of that place would touch. Built from a finished
/// NavChecker; only the findings that are new against the base game count.
/// Score: 100 minus four capped parts that rise smoothly with the count, so one more problem always costs a little and
/// a long list cannot go below 0: crash-class (up to 35, half spent at ~14), bad (up to 15, half at ~70), path (up to 25,
/// half at ~1,000), the share of broken preferred paths (up to 15), and live navmeshes outside the z band (Z.out_of_band,
/// up to 10, half at ~5; a bucket of their own, not counted as broken links). The base game alone scores 100.</summary>
public static class NavReport
{
    public const string Format = "concord-navmesh-report/1";

    public sealed record Part(string Name, int Count, double Lost, double Max);
    public sealed record Winner(string Plugin, int Meshes);
    public sealed record Problem(string Code, int Count, string Words, string Sev);
    public sealed record Rebake(int Cells, int Meshes, List<Winner> Replaces, int Doors, int NeighbourCells, int PreferredPaths, int WouldBake, int LeftOut,
        List<string> LeftOutWhy, string? Note);
    public sealed record Spot(string Place, string World, string? Area, int[]? Box, double Weight, int Findings, string Worst, List<Problem> Problems,
        List<Winner> Winners, Rebake? Rebake, List<string> Ids);
    public sealed record Report(string format, string taken, int plugins, int navmeshes, int score, string verdict, List<Part> parts,
        Dictionary<string, int> counts, int nvpp_broken, int nvpp_total, List<Spot> spots, List<string> families, bool baseline, string? baseline_note,
        List<ZBand>? z_band = null);
    /// <summary>A navmesh with vertices outside the z band (check Z, PORTS.md P6): FormKey, winning plugin, lowest and highest
    /// vertex z, how many of its vertices are outside, of how many; retired: a plugin sank it on purpose.</summary>
    public sealed record ZBand(string Navmesh, string Plugin, double ZMin, double ZMax, int OutOfBand, int Vertices, bool Retired);

    private static readonly Dictionary<string, (string One, string Many)> Plain = new()
    {
        ["A.index"] = ("navmesh data that cannot be read, which can crash the game", "pieces of navmesh data that cannot be read, which can crash the game"),
        ["A.unreadable"] = ("navmesh that cannot be read, which can crash the game", "navmeshes that cannot be read, which can crash the game"),
        ["B.portal_into_deleted"] = ("join into a deleted navmesh, which can crash the game", "joins into deleted navmeshes, which can crash the game"),
        ["B.nvmi_lists_deleted"] = ("navmesh list entry that still names a deleted navmesh", "navmesh list entries that still name deleted navmeshes"),
        ["B.deleted_has_nvmi"] = ("deleted navmesh still in the game's navmesh list", "deleted navmeshes still in the game's navmesh list"),
        ["C.null"] = ("broken join between navmeshes, which can crash the game", "broken joins between navmeshes, which can crash the game"),
        ["C.tri_oor"] = ("join that points past the end of a navmesh, which can crash the game", "joins that point past the end of a navmesh, which can crash the game"),
        ["C.cross_space"] = ("join into another world or interior", "joins into another world or interior"),
        ["C.into_retired"] = ("join into a navmesh a mod sank below the ground", "joins into navmeshes a mod sank below the ground"),
        ["C.no_shared_edge"] = ("join between navmeshes that no longer meet", "joins between navmeshes that no longer meet"),
        ["C.one_way"] = ("one-way join: people can walk across but not back", "one-way joins: people can walk across but not back"),
        ["D.seam"] = ("place where two navmeshes meet but are not joined, so people stop there", "places where two navmeshes meet but are not joined, so people stop there"),
        ["E.no_nvmi"] = ("navmesh missing from the game's navmesh list, which can crash the game", "navmeshes missing from the game's navmesh list, which can crash the game"),
        ["E.unreadable"] = ("unreadable entry in the game's navmesh list", "unreadable entries in the game's navmesh list"),
        ["E.nb_nonexistent"] = ("navmesh list entry naming a navmesh that does not exist", "navmesh list entries naming navmeshes that do not exist"),
        ["E.loc"] = ("out-of-date position in the game's navmesh list", "out-of-date positions in the game's navmesh list"),
        ["E.ws"] = ("navmesh list entry in the wrong world", "navmesh list entries in the wrong world"),
        ["E.nb_missing"] = ("navmesh list entry that misses a neighbour", "navmesh list entries that miss a neighbour"),
        ["E.nb_one_way"] = ("navmesh list neighbour named on one side only", "navmesh list neighbours named on one side only"),
        ["E.door_unlisted"] = ("door the navmesh list does not know about", "doors the navmesh list does not know about"),
        ["E.door_extra"] = ("navmesh list door that is not there", "navmesh list doors that are not there"),
        ["F.xndp_missing"] = ("door pointing at a navmesh that does not exist, which can crash the game", "doors pointing at navmeshes that do not exist, which can crash the game"),
        ["F.xndp_deleted"] = ("door pointing at a deleted navmesh, which can crash the game", "doors pointing at deleted navmeshes, which can crash the game"),
        ["F.xndp_tri_oor"] = ("door pointing past the end of its navmesh, which can crash the game", "doors pointing past the end of their navmesh, which can crash the game"),
        ["F.xndp_retired"] = ("door standing on a navmesh a mod sank below the ground", "doors standing on navmeshes a mod sank below the ground"),
        ["F.xndp_wrong"] = ("door linked to a different navmesh than the one under it", "doors linked to a different navmesh than the one under them"),
        ["F.no_xndp"] = ("door with no navmesh link", "doors with no navmesh link"),
        ["F.no_door_tri"] = ("door not tied to the walkable ground", "doors not tied to the walkable ground"),
        ["F.dt_missing_door"] = ("navmesh door spot naming a door that does not exist", "navmesh door spots naming doors that do not exist"),
        ["F.dt_deleted_door"] = ("navmesh door spot naming a deleted door", "navmesh door spots naming deleted doors"),
        ["F.tel_missing"] = ("door whose other side does not exist", "doors whose other side does not exist"),
        ["F.tel_deleted"] = ("door whose other side was deleted", "doors whose other side was deleted"),
        ["F.tel_not_back"] = ("door whose other side does not lead back", "doors whose other side does not lead back"),
        ["H.overlap"] = ("place where two navmeshes cover the same ground, so people may walk oddly or stop", "places where two navmeshes cover the same ground, so people may walk oddly or stop"),
        ["K.island"] = ("walkable patch cut off from everything around it", "walkable patches cut off from everything around them"),
        ["K.detached_interior"] = ("interior whose ground is not joined to its doors", "interiors whose ground is not joined to their doors"),
        ["P.stale"] = ("set of long-distance travel routes that is out of date for this list", "sets of long-distance travel routes that are out of date for this list"),
        ["P.hub_dead"] = ("long-distance travel hub on a navmesh that is gone", "long-distance travel hubs on navmeshes that are gone"),
        ["P.path_broken"] = ("long-distance travel route that runs through broken ground", "long-distance travel routes that run through broken ground"),
        ["P.unreadable"] = ("unreadable set of long-distance travel routes", "unreadable sets of long-distance travel routes"),
        ["G.doubled"] = ("door, map marker or travel spot standing on doubled ground", "doors, map markers or travel spots standing on doubled ground"),
        ["Z.out_of_band"] = ("navmesh with vertices outside the z band (-30,000 to +30,000), which costs the engine time", "navmeshes with vertices outside the z band (-30,000 to +30,000), which cost the engine time"),
        ["G.ref_missing"] = ("travel spot from the goals file that is not in the list", "travel spots from the goals file that are not in the list"),
    };

    /// <summary>A finding code in plain words (count 1 = singular).</summary>
    public static string Words(string code, int n) =>
        Plain.TryGetValue(code, out var p) ? (n == 1 ? p.One : p.Many)
        : code.StartsWith("G.", StringComparison.Ordinal) ? (n == 1 ? "door, map marker or travel spot with no good ground under it" : "doors, map markers or travel spots with no good ground under them")
        : code;

    /// <summary>The z band finding's code and its score bucket's name.</summary>
    public const string ZCode = "Z.out_of_band", ZPart = "navmeshes outside the z band (-30,000 to +30,000)";

    private static double Smooth(int n, double max, double half) => max * (1 - Math.Pow(0.5, n / half));

    public static (int Score, List<Part> Parts) Score(NavChecker c)
    {
        var news = c.F.Where(f => !f.Inherited).ToList();
        // a live navmesh outside the z band is "bad" by severity but scores in its own bucket (a retired one is minor)
        int zband = news.Count(f => f.Code == ZCode && f.Sev == "bad");
        int crash = news.Count(f => f.Sev == "crash"), bad = news.Count(f => f.Sev == "bad" && f.Code != ZCode), path = news.Count(f => f.Sev == "path");
        int broken = Convert.ToInt32(c.Stats.GetValueOrDefault("nvpp_broken") ?? 0), total = Convert.ToInt32(c.Stats.GetValueOrDefault("nvpp_total") ?? 0);
        var parts = new List<Part>
        {
            new("problems that can crash the game", crash, Math.Round(Smooth(crash, 35, 14), 1), 35),
            new("broken links", bad, Math.Round(Smooth(bad, 15, 70), 1), 15),
            new("places where people walk oddly or stop", path, Math.Round(Smooth(path, 25, 1000), 1), 25),
            new("long-distance routes through broken ground", broken, total > 0 ? Math.Round(15.0 * broken / total, 1) : 0, 15),
            new(ZPart, zband, Math.Round(Smooth(zband, 10, 5), 1), 10),
        };
        return ((int)Math.Clamp(Math.Round(100 - parts.Sum(p => p.Lost)), 0, 100), parts);
    }

    public static string Verdict(int score) => score switch
    {
        >= 90 => "healthy",
        >= 70 => "a few problems",
        >= 45 => "needs work",
        _ => "many problems",
    };

    /// <summary>The place a finding belongs to: (world or interior name, exterior grid or null).</summary>
    private static (string World, (int X, int Y)? Grid, string Place) PlaceOf(Finding f)
    {
        var sp = f.S("space") ?? "";
        var m = System.Text.RegularExpressions.Regex.Match(sp, @"^(\S+) (-?\d+),(-?\d+)(?: (.*))?$");
        if (m.Success) return (m.Groups[1].Value, (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)), sp);
        return (sp.Length > 0 ? sp : "(the whole list)", null, sp.Length > 0 ? sp : "(the whole list)");
    }

    private static double Weight(Finding f) => f.Sev switch { "crash" => 100, "bad" => 30, "path" => 10, "minor" => 1, _ => 0.2 };

    public static Report Build(NavChecker c, int top = 12, bool baseline = true, string? baselineNote = null)
    {
        var (score, parts) = Score(c);
        var news = c.F.Where(f => !f.Inherited && f.Check != "P").ToList();
        // exterior findings by cell, then cells grown into areas (neighbours within one cell, up to 5 x 5); interiors alone
        var byCell = news.Select(f => (f, p: PlaceOf(f))).GroupBy(x => (x.p.World, x.p.Grid, Interior: x.p.Grid == null ? x.p.Place : null))
            .ToDictionary(g => g.Key, g => g.Select(x => x.f).ToList());
        var used = new HashSet<(string, (int, int)?, string?)>();
        var spots = new List<Spot>();
        foreach (var key in byCell.Keys.OrderByDescending(k => byCell[k].Sum(Weight)).ThenBy(k => k.World, StringComparer.Ordinal).ToList())
        {
            if (used.Contains(key)) continue;
            used.Add(key);
            var members = new List<(string World, (int, int)? Grid, string? Interior)> { key };
            if (key.Grid is { } g0)
            {
                for (var grew = true; grew;)
                {
                    grew = false;
                    foreach (var k in byCell.Keys.Where(k => !used.Contains(k) && k.World == key.World && k.Grid is { } g &&
                                 Math.Abs(g.X - g0.X) <= 2 && Math.Abs(g.Y - g0.Y) <= 2 &&
                                 members.Any(mm => mm.Grid is { } q && Math.Abs(q.Item1 - g.X) <= 1 && Math.Abs(q.Item2 - g.Y) <= 1)).ToList())
                    { members.Add(k); used.Add(k); grew = true; }
                }
            }
            var fs = members.SelectMany(m => byCell[m]).ToList();
            var cells = members.Where(m => m.Grid != null).Select(m => m.Grid!.Value).ToList();
            int[]? box = cells.Count > 0 ? [cells.Min(x => x.Item1), cells.Max(x => x.Item1), cells.Min(x => x.Item2), cells.Max(x => x.Item2)] : null;
            var place = box == null ? key.Interior! : box[0] == box[1] && box[2] == box[3] ? PlaceOf(byCell[key][0]).Place
                : $"{key.World} {box[0]}..{box[1]}, {box[2]}..{box[3]}";
            var named = fs.Select(f => PlaceOf(f).Place).Select(p => System.Text.RegularExpressions.Regex.Match(p, @"^\S+ -?\d+,-?\d+ (.+)$")).Where(m => m.Success)
                .Select(m => m.Groups[1].Value).GroupBy(x => x).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault();
            var problems = fs.GroupBy(f => f.Code).Select(g => new Problem(g.Key, g.Count(), Words(g.Key, g.Count()), g.OrderBy(f => NavChecker.SevRank[f.Sev]).First().Sev))
                .OrderBy(p => NavChecker.SevRank[p.Sev]).ThenByDescending(p => p.Count).ToList();
            var worst = fs.OrderBy(f => NavChecker.SevRank[f.Sev]).ThenByDescending(f => f.Score).First();
            spots.Add(new Spot(place, key.World, named, box, Math.Round(fs.Sum(Weight), 1), fs.Count, worst.Sev, problems,
                WinnersAt(c, fs, key.World, cells), cells.Count > 0 ? RebakeOf(c, key.World, cells) : null,
                fs.OrderByDescending(f => f.Score).Take(30).Select(f => f.Id).ToList()));
        }
        spots = spots.OrderByDescending(s => s.Weight).Take(top).ToList();
        var counts = c.F.Where(f => !f.Inherited).GroupBy(f => f.Sev).ToDictionary(g => g.Key, g => g.Count());
        return new Report(Format, DateTime.Now.ToString("s"), c.I.Plugins.Count, c.Meshes.Length, score, Verdict(score), parts, counts,
            Convert.ToInt32(c.Stats.GetValueOrDefault("nvpp_broken") ?? 0), Convert.ToInt32(c.Stats.GetValueOrDefault("nvpp_total") ?? 0),
            spots, c.Families.Select(f => $"{f.Name}: {f.Findings.Count} overlaps").ToList(), baseline, baselineNote, ZBands(c));
    }

    /// <summary>Every new Z.out_of_band finding as a row, lowest first.</summary>
    public static List<ZBand> ZBands(NavChecker c) => c.F.Where(f => f.Code == "Z.out_of_band" && !f.Inherited)
        .Select(f => new ZBand(f.S("navm") ?? "?", f.S("winner") ?? "?", Convert.ToDouble(f.D["zmin"]), Convert.ToDouble(f.D["zmax"]),
            Convert.ToInt32(f.D["out_of_band"]), Convert.ToInt32(f.D["vertices"]), f.D.GetValueOrDefault("retired") is true))
        .OrderBy(z => z.ZMin).ToList();

    /// <summary>Whose navmesh wins at a place: the winning plugin of every live navmesh in its cells (exteriors) or named by
    /// its findings (interiors), most navmeshes first.</summary>
    private static List<Winner> WinnersAt(NavChecker c, List<Finding> fs, string world, List<(int, int)> cells)
    {
        var keys = new HashSet<int>();
        if (cells.Count > 0)
        {
            var set = cells.ToHashSet();
            for (var i = 0; i < c.Meshes.Length; i++)
                if (c.Meshes[i].Grid is { } g && set.Contains(g) && !c.Meshes[i].Space.Interior && WorldName(c, c.Meshes[i].Space) == world) keys.Add(i);
        }
        var names = keys.Select(i => c.P(c.Meshes[i].P)).ToList();
        if (names.Count == 0) names = fs.SelectMany(f => new[] { f.S("winner"), f.S("target_winner") }).Where(w => w != null).Select(w => w!).ToList();
        return names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Select(g => new Winner(g.Key, g.Count())).OrderByDescending(w => w.Meshes).ThenBy(w => w.Plugin).Take(6).ToList();
    }

    private static string WorldName(NavChecker c, Space s) => c.I.WorldEdid.GetValueOrDefault(s.Key) ?? c.K(s.Key);

    /// <summary>What re-baking these exterior cells would touch: the navmeshes replaced (and whose they are now), the doors
    /// tied to them, the neighbour cells to stitch, the preferred paths through them, and the pre-flight's verdict.</summary>
    public static Rebake? RebakeOf(NavChecker c, string world, List<(int, int)> cells)
    {
        if (NavPreflight.FindWorld(c, world) is not { } wk) return null;
        var set = cells.ToHashSet();
        var sp = new Space(false, wk);
        var meshes = Enumerable.Range(0, c.Meshes.Length).Where(i => c.Meshes[i].Space == sp && c.Meshes[i].Grid is { } g && set.Contains(g)).ToList();
        var keys = meshes.Select(i => c.Meshes[i].Key).ToHashSet();
        var doors = c.I.Refs.Count(r => r.Value.XndpNav is { } x && keys.Contains(x));
        var neighbours = set.SelectMany(g => new[] { (g.Item1 + 1, g.Item2), (g.Item1 - 1, g.Item2), (g.Item1, g.Item2 + 1), (g.Item1, g.Item2 - 1) })
            .Where(n => !set.Contains(n) && c.ExtCell.ContainsKey((sp, n))).Distinct().Count();
        var paths = c.Nvpp?.Paths.Count(p => p.Any(k => k is { } kk && keys.Contains(kk))) ?? 0;
        var pf = new NavPreflight(c, wk).Run(set);
        // per cell left out, its first reason (the one that dropped it)
        var why = pf.Rows.Where(r => !r.Bake && r.Why.Count > 0).GroupBy(r => r.Why[0].Code).OrderByDescending(x => x.Count())
            .Select(x => $"{x.Count()} cell{(x.Count() == 1 ? "" : "s")}: {NavPreflight.Words(x.Key)}").ToList();
        return new Rebake(set.Count, meshes.Count,
            meshes.GroupBy(i => c.P(c.Meshes[i].P), StringComparer.OrdinalIgnoreCase).Select(g => new Winner(g.Key, g.Count())).OrderByDescending(w => w.Meshes).Take(6).ToList(),
            doors, neighbours, paths, pf.Bakes, pf.LeftOut, why, null);
    }

    /// <summary>The report as plain lines (the CLI's `navmesh show`).</summary>
    public static List<string> Lines(Report r)
    {
        var l = new List<string>
        {
            $"Navmesh score: {r.score} / 100 ({r.verdict}). {r.plugins} plugins, {r.navmeshes} navmeshes, checked {r.taken.Replace('T', ' ')}.",
        };
        foreach (var p in r.parts.Where(p => p.Count > 0)) l.Add($"  -{p.Lost:0.#} for {p.Count} {p.Name}");
        if (!r.baseline) l.Add($"  (not compared with the base game: {r.baseline_note ?? "skipped"}; every finding counts as new)");
        if (r.z_band is { Count: > 0 } zb)
        {
            l.Add($"Navmeshes outside the z band (-30,000 to +30,000): {zb.Count} (report only; navmesh list Z lists every one):");
            foreach (var z in zb.Take(5))
                l.Add($"   - {z.Navmesh} ({z.Plugin}): z {z.ZMin:0} to {z.ZMax:0}, {z.OutOfBand} of {z.Vertices} vertices outside{(z.Retired ? ", sunk on purpose by a plugin" : "")}");
        }
        if (r.spots.Count == 0) { l.Add("No problem places beyond what the base game already has."); return l; }
        l.Add("The worst places:");
        var i = 0;
        foreach (var s in r.spots)
        {
            l.Add($"{++i}. {s.Place}{(s.Area != null && !s.Place.Contains(s.Area) ? $" ({s.Area})" : "")}: {s.Findings} problem{(s.Findings == 1 ? "" : "s")}" +
                  $"{(s.Worst == "crash" ? ", some can crash the game" : "")}.");
            foreach (var p in s.Problems.Take(3)) l.Add($"   - {p.Count} {p.Words}");
            if (s.Winners.Count > 0) l.Add($"   Whose navmesh wins here: {string.Join(", ", s.Winners.Take(4).Select(w => $"{w.Plugin} ({w.Meshes})"))}");
            if (s.Rebake is { } b)
                l.Add($"   A re-bake would replace {b.Meshes} navmesh{(b.Meshes == 1 ? "" : "es")} in {b.Cells} cell{(b.Cells == 1 ? "" : "s")}, re-tie {b.Doors} door{(b.Doors == 1 ? "" : "s")}, " +
                      $"stitch {b.NeighbourCells} neighbour cell{(b.NeighbourCells == 1 ? "" : "s")} and touch {b.PreferredPaths} long-distance route{(b.PreferredPaths == 1 ? "" : "s")}; " +
                      $"pre-flight: {b.WouldBake} of {b.Cells} would bake{(b.LeftOut > 0 ? $", {b.LeftOut} kept as they are ({string.Join("; ", b.LeftOutWhy.Take(2))})" : "")}.");
            else l.Add("   A re-bake covers outdoor cells only; this interior would be fixed by hand or by a patch.");
        }
        return l;
    }
}
