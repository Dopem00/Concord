using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Navmesh;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord navmesh check | list | why | diff | plan - the navmesh doctor (read-only; all code). Reads every active
/// plugin's NAVM / NAVI / door and marker records itself (no houseCARL), checks portals, seams, NVMI, door links,
/// overlapping meshes with who retired / brought them back, islands, the NAVI preferred paths and goals, nets out what
/// the base game already has, and keeps a snapshot so the next run names what a mod update changed.</summary>
public static partial class Program
{
    private static int RunNavmesh(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var sub = a.Count > 0 ? a[0] : "check";
        var dir = NavStore.Dir(ws.StateDir);
        switch (sub)
        {
            case "check": return NavmeshCheck(ws, dir, o);
            case "show": return NavmeshShow(dir, o);
            case "preflight": return NavmeshPreflight(ws, dir, a.Skip(1).ToList(), o);
            case "list": return NavmeshList(dir, a.Skip(1).ToList(), o);
            case "why" when a.Count >= 2: return NavmeshWhy(dir, string.Join(' ', a.Skip(1)));
            case "why": return Fail("navmesh why <cell | navmesh FormKey | x,y>: e.g. 'navmesh why 4,-3' or 'navmesh why 069688:Skyrim.esm'");
            case "diff":
                var d = Path.Combine(dir, "diff.md");
                if (!File.Exists(d)) return Fail("no diff yet: 'navmesh check' twice (the second run compares with the first)");
                Console.Write(File.ReadAllText(d));
                return 0;
            case "plan" when a.Count >= 2 && a[1] == "nvpp": return NavmeshPlanNvpp(ws, dir, o);
            case "cells": return NavmeshCells(ws, o);
            case "status": return NavmeshStatus(ws, o);
            case "plan": return Fail("navmesh plan nvpp: rebuild the NAVI preferred paths for this load order (the only plan family in this build)");
            default: return Fail($"navmesh {sub}: check | show | list | why | diff | preflight | plan nvpp | cells | status | nvpp check|patch|verify");
        }
    }

    private static (NavIndex Index, List<(string Name, string Path)> Order) NavmeshRead(Workspace ws, RunLog log, string? goals = null)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var order = new List<(string, string)>();
        foreach (var p in VirtualData.ActivePluginsInOrder(profile, v))
            if (v.Winner(p) is { } w && File.Exists(w.FullPath)) order.Add((p, w.FullPath));
        return (NavIndex.Build(order, keepRefs: IsBaseGame, wantRefs: NavChecker.GoalRefs(goals)), order);
    }

    private static readonly string[] BaseMasters = ["skyrim.esm", "update.esm", "dawnguard.esm", "hearthfires.esm", "dragonborn.esm", "skyrimvr.esm"];

    /// <summary>The base game: the five masters, the sixth of Skyrim VR and the Creation Club files (they ship with the game).</summary>
    private static bool IsBaseGame(string name) => BaseMasters.Contains(name.ToLowerInvariant()) || name.StartsWith("cc", StringComparison.OrdinalIgnoreCase);

    /// <summary>One full check. The base-game pass only nets out what vanilla already has: when it cannot run (no base-game
    /// plugin readable in this list, e.g. a Stock Game folder MO2 does not show) or fails, the check still finishes, every
    /// finding counts as new, and why is said (baselineNote) instead of the whole command dying in the second pass.</summary>
    private static NavChecker NavmeshRun(Workspace ws, string? goals, bool baseline, out TimeSpan took) =>
        NavmeshRun(ws, goals, baseline, out took, out _);

    private static NavChecker NavmeshRun(Workspace ws, string? goals, bool baseline, out TimeSpan took, out string? baselineNote)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (ix, _) = NavmeshRead(ws, new RunLog { Quiet = true }, goals);
        var c = new NavChecker(ix);
        c.Run(goals);
        baselineNote = baseline ? NavmeshBaseline(c) : "skipped (--no-baseline)";
        took = sw.Elapsed;
        return c;
    }

    /// <summary>The same checks on the base game alone (the five masters + Creation Club files) and the netting; null when
    /// done, else why it was not.</summary>
    internal static string? NavmeshBaseline(NavChecker c)
    {
        var basePlugins = c.I.Plugins.Where(p => IsBaseGame(p.Name)).ToList();
        if (!basePlugins.Any(p => p.Navms.Count > 0))
            return "no base-game plugin with navmeshes was read in this list (Skyrim.esm missing or unreadable)";
        try
        {
            var bx = NavIndex.Merge(basePlugins.Select(p => new PluginNav
            {
                Name = p.Name, Masters = p.Masters, Flags = p.Flags, Cells = p.Cells, Worlds = p.Worlds, Navms = p.Navms, Nvmi = p.Nvmi,
                Nvpp = p.Nvpp, Nver = p.Nver, Bases = p.Bases, Refs = p.Refs,
            }), keepRefs: _ => true);
            var cb = new NavChecker(bx);
            cb.Run();
            c.MarkInherited(cb.F);
            c.Stats["baseline_findings"] = cb.F.Count;
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // a bug in the base-game pass must not cost the user the check itself: say it, keep the trace beside the findings
            c.Stats["baseline_error"] = e.ToString();
            return $"the base-game pass failed ({e.GetType().Name}: {e.Message}); please report it with state\\navmesh\\baseline-error.txt";
        }
    }

    private static int NavmeshCheck(Workspace ws, string dir, Dictionary<string, string> o)
    {
        var c = NavmeshRun(ws, o.GetValueOrDefault("goals"), !o.ContainsKey("no-baseline"), out var took, out var baseNote);
        NavStore.WriteFindings(dir, c);
        if (c.Stats.TryGetValue("baseline_error", out var be)) AtomicFile.WriteAllText(Path.Combine(dir, "baseline-error.txt"), $"{DateTime.Now:s}\n{be}\n");
        var report = NavReport.Build(c, baseline: baseNote == null, baselineNote: baseNote);
        AtomicFile.WriteAllText(Path.Combine(dir, "report.json"), JsonSerializer.Serialize(report, ReportJson));
        var snap = NavStore.Take(c);
        var prev = NavStore.Load(dir);
        NavStore.DiffResult? diff = null;
        if (prev != null)
        {
            diff = NavStore.Diff(prev, snap);
            AtomicFile.WriteAllText(Path.Combine(dir, "diff.md"), string.Join("\n", diff.Lines) + "\n");
        }
        NavStore.Save(dir, snap);
        var lines = new List<string>
        {
            $"navmesh: {c.I.Plugins.Count} plugins, {c.Meshes.Length} live navmeshes ({c.Deleted.Count} deleted, {c.Retired.Count} retired by a plugin, " +
            $"{c.BroughtBack.Count} brought back after a retire), {took.TotalSeconds:0} s",
            $"findings: {c.F.Count} ({c.F.Count(f => !f.Inherited)} new, {c.F.Count(f => f.Inherited)} also in the base game)",
        };
        foreach (var ch in "ABCDEFHKPGZ")
        {
            var fs = c.F.Where(f => f.Check == ch.ToString() && !f.Inherited).ToList();
            if (fs.Count == 0) continue;
            var by = string.Join(", ", fs.GroupBy(f => f.Sev).OrderBy(g => NavChecker.SevRank[g.Key]).Select(g => $"{g.Count()} {g.Key}"));
            lines.Add($"  {ch} {CheckName(ch)}: {by}");
        }
        if (c.I.Errors.Count > 0) lines.Add($"not read in full: {c.I.Errors.Count} place(s) in the plugins, so something there may be missing above; first: {Short(c.I.Errors[0], 150)}");
        if (c.Stats.TryGetValue("nvpp_broken", out var nb)) lines.Add($"preferred paths (NVPP): {nb} of {c.Stats["nvpp_total"]} broken");
        if (c.Families.Count > 0) lines.Add($"repair families: {c.Families.Count} (meshes a plugin retired and a later plugin brought back), " +
                                            $"largest: {c.Families.MaxBy(f => f.Findings.Count)!.Name}");
        lines.Add("top:");
        foreach (var f in c.F.OrderByDescending(f => f.Score).Take(8)) lines.Add($"  {f.Id} [{f.Sev}] {Short(f.S("space"), 40)}: {Short(f.What, 150)}");
        if (diff != null) lines.Add($"since the last scan: {diff.Changed} navmeshes changed, {diff.Added} added, {diff.Removed} gone, " +
                                    $"{diff.MovedLinks + diff.GoneLinks} portals into them now point at a moved / missing triangle (navmesh diff)");
        if (baseNote != null && !o.ContainsKey("no-baseline")) lines.Add($"not compared with the base game: {baseNote}");
        lines.Add($"score: {report.score} / 100 ({report.verdict}); the worst places in plain words: navmesh show");
        lines.Add($"-> {Path.Combine(dir, "findings.tsv")}");
        AtomicFile.WriteAllText(Path.Combine(dir, "summary.md"), string.Join("\n", lines) + "\n\n" + string.Join("\n", c.Timing) + "\n");
        foreach (var l in lines) Console.WriteLine(l);
        return 0;
    }

    private static string CheckName(char c) => c switch
    {
        'A' => "integrity", 'B' => "deleted still referenced", 'C' => "portals", 'D' => "unlinked seams", 'E' => "NVMI", 'F' => "doors / XNDP",
        'H' => "overlapping meshes", 'K' => "islands", 'P' => "preferred paths", 'G' => "goals", 'Z' => "z band (-30,000..+30,000)", _ => "?",
    };

    private static string Short(string? s, int n) => s == null ? "" : s.Length <= n ? s : s[..(n - 3)] + "...";

    private static List<JsonElement> NavmeshRows(string dir)
    {
        var p = Path.Combine(dir, "findings.jsonl");
        if (!File.Exists(p)) throw new InvalidOperationException("no navmesh findings yet: run 'concord navmesh check' first");
        return File.ReadLines(p).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();
    }

    private static string? NStr(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;

    /// <summary>navmesh list [LETTER | CODE...]: a check letter (P) or a finding code or its start (C.one_way, H.); --check is
    /// Concord's global switch, so the letter is positional.</summary>
    private static int NavmeshList(string dir, List<string> filters, Dictionary<string, string> o)
    {
        var rows = NavmeshRows(dir);
        IEnumerable<JsonElement> q = rows;
        foreach (var f in filters)
            q = f.Length == 1 ? q.Where(r => string.Equals(NStr(r, "check"), f, StringComparison.OrdinalIgnoreCase))
                : q.Where(r => NStr(r, "code")?.StartsWith(f, StringComparison.OrdinalIgnoreCase) == true);
        if (o.GetValueOrDefault("code") is { } code) q = q.Where(r => NStr(r, "code")?.StartsWith(code, StringComparison.OrdinalIgnoreCase) == true);
        if (o.GetValueOrDefault("sev") is { } sev) q = q.Where(r => NStr(r, "sev") == sev);
        if (!o.ContainsKey("all")) q = q.Where(r => NStr(r, "inherited") != "True" && NStr(r, "inherited") != "true");
        var list = q.ToList();
        var top = int.TryParse(o.GetValueOrDefault("top"), out var t) ? t : 20;
        Console.WriteLine($"{list.Count} findings{(o.ContainsKey("all") ? "" : " (new only; --all adds the base game's)")}");
        foreach (var r in list.Take(top)) Console.WriteLine($"  {NStr(r, "id")} [{NStr(r, "sev")}] {Short(NStr(r, "space"), 40)}: {Short(NStr(r, "what"), 160)}");
        if (list.Count > top) Console.WriteLine($"  (+{list.Count - top} more: --top N, or {Path.Combine(dir, "findings.tsv")})");
        return 0;
    }

    /// <summary>Everything about one place: a cell ("4,-3", "Tamriel 4,-3", an EditorID), a navmesh ("069688:Skyrim.esm") or a
    /// point ("17322,-11962"): the meshes there with winner, stack and provenance, and the findings that name them.</summary>
    private static int NavmeshWhy(string dir, string target)
    {
        var snap = NavStore.Load(dir) ?? throw new InvalidOperationException("no navmesh index yet: run 'concord navmesh check' first");
        var rows = NavmeshRows(dir);
        var t = target.Trim();
        List<NavStore.MeshSnap> meshes;
        if (FKey.Parse(t) is { } k)
            meshes = snap.Meshes.Where(m => m.K.StartsWith($"{k.Id:X6}:", StringComparison.OrdinalIgnoreCase) && m.K[7..].Equals(k.Owner, StringComparison.OrdinalIgnoreCase)).ToList();
        else if (System.Text.RegularExpressions.Regex.Match(t, @"^(?:(\S+)\s+)?(-?\d+)\s*,\s*(-?\d+)$") is { Success: true } g)
        {
            var x = int.Parse(g.Groups[2].Value);
            var y = int.Parse(g.Groups[3].Value);
            if (Math.Abs(x) > 200 || Math.Abs(y) > 200) { x = (int)Math.Floor(x / 4096.0); y = (int)Math.Floor(y / 4096.0); }
            var world = g.Groups[1].Success ? g.Groups[1].Value + " " : "";
            var cell = $" {x},{y}";
            meshes = snap.Meshes.Where(m => (m.Sp + " ").Contains(cell + " ") && (world.Length == 0 || m.Sp.StartsWith(world, StringComparison.OrdinalIgnoreCase))).ToList();
        }
        else meshes = snap.Meshes.Where(m => m.Sp.Contains(t, StringComparison.OrdinalIgnoreCase)).ToList();
        if (meshes.Count == 0) return Fail($"navmesh why '{target}': no live navmesh there (a cell 'x,y' or 'World x,y', an EditorID, a FormKey or a world point)");
        Console.WriteLine($"{meshes.Count} navmesh(es) in {meshes.Select(m => m.Sp).Distinct().Count()} place(s):");
        foreach (var m in meshes.Take(25))
            Console.WriteLine($"  {m.K} {m.Sp}: winner {m.W}, {m.Nt} tris, {m.Nl} portals; stack {string.Join(" > ", m.St)}{(m.Prov != null ? $"  [{m.Prov}]" : "")}");
        var keys = meshes.Select(m => m.K).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hit = rows.Where(r => keys.Contains(NStr(r, "navm") ?? "") || keys.Contains(NStr(r, "target") ?? "") ||
                                  (r.TryGetProperty("meshes", out var ms) && ms.ValueKind == JsonValueKind.Array && ms.EnumerateArray().Any(x => keys.Contains(x.GetString() ?? ""))))
            .ToList();
        Console.WriteLine($"{hit.Count} findings name them ({hit.Count(r => NStr(r, "inherited") is "False" or "false")} new):");
        foreach (var r in hit.Take(25)) Console.WriteLine($"  {NStr(r, "id")} [{NStr(r, "sev")}]{(NStr(r, "inherited") is "True" or "true" ? " (base game)" : "")} {Short(NStr(r, "what"), 170)}");
        if (hit.Count > 25) Console.WriteLine($"  (+{hit.Count - 25} more in {Path.Combine(dir, "findings.tsv")})");
        return 0;
    }

    private static int NavmeshPlanNvpp(Workspace ws, string dir, Dictionary<string, string> o)
    {
        var c = NavmeshRun(ws, null, baseline: false, out _);
        var plan = NavPlan.Nvpp(c);
        if (plan == null) return Fail("no NAVI preferred pathing (NVPP) in this load order, or a dead hub with no base-game version to place it by");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "plan-nvpp.json");
        var obj = new Dictionary<string, object?>
        {
            ["kind"] = "nvpp_rebuild", ["record"] = "NAVI 012FB4:Skyrim.esm (override with NVER + NVPP only; NVMI merge per entry stay untouched)",
            ["load_after"] = plan.LoadAfter, ["nvpp_winner_now"] = plan.NvppWinner, ["nver_hex"] = plan.NverHex,
            ["hubs"] = plan.Hubs.Select(h => new object[] { h.Hub, h.Ordinal }).ToList(), ["hub_replacements"] = plan.Replaced,
            ["paths"] = plan.Paths, ["rows"] = plan.Rows, ["unreachable"] = plan.Unreachable, ["verify_problems"] = plan.Verify,
        };
        AtomicFile.WriteAllText(file, JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"plan: rebuild the NAVI preferred paths: {plan.Hubs.Count} hubs ({plan.Replaced.Count} replaced), {plan.Paths.Count} paths " +
                          $"({plan.Rows.Count(r => r.Mode == "strict")} on NVMI-consistent edges, {plan.Rows.Count(r => r.Mode == "portal-only")} portal-only, " +
                          $"{plan.Unreachable.Count} unreachable, {plan.Rows.Count(r => r.OneWayHops.Count > 0)} with a one-way hop); " +
                          $"in-memory check: {plan.Verify.Count} problems");
        foreach (var h in plan.Replaced) Console.WriteLine($"  hub {h.Old} ({h.State}) -> {h.New} ({h.NewWinner}), {h.Distance} u away");
        Console.WriteLine($"  one new ESL: a NAVI override with NVER + this NVPP only, loading after {plan.LoadAfter} and before the generated plugins");
        Console.WriteLine("  this plan writes nothing; the NAVI patch writer is 'concord navmesh nvpp patch' (its own merge and repair, verified from disk)");
        Console.WriteLine($"-> {file}");
        return 0;
    }

    private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true, IncludeFields = true };

    /// <summary>navmesh show [--json]: the last check's report (score, the worst places in plain words, whose navmesh wins
    /// there, what a re-bake would touch) without scanning again.</summary>
    private static int NavmeshShow(string dir, Dictionary<string, string> o)
    {
        var p = Path.Combine(dir, "report.json");
        if (!File.Exists(p)) throw new InvalidOperationException("no navmesh check yet: run 'concord navmesh check' first (about half a minute)");
        if (o.ContainsKey("json")) { Console.WriteLine(File.ReadAllText(p)); return 0; }
        var r = JsonSerializer.Deserialize<NavReport.Report>(File.ReadAllText(p), ReportJson)!;
        foreach (var l in NavReport.Lines(r)) Console.WriteLine(l);
        Console.WriteLine($"-> {p}");
        return 0;
    }

    /// <summary>navmesh preflight CELLS [--world W] [--prior CELLS] [--reports DIR] [--voxel N] [--json]: before a bake, which of
    /// these outdoor cells the navmesh generator would refuse or fail on, and why (NavPreflight), from the records alone
    /// plus any earlier bake reports. CELLS: "x,y", "x0..x1,y0..y1", several joined by ';' or spaces, or @file (one per
    /// line; a "FORMID&lt;tab&gt;x&lt;tab&gt;y" line counts too). Writes state\navmesh\preflight.json / preflight.tsv.</summary>
    private static int NavmeshPreflight(Workspace ws, string dir, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("navmesh preflight <cells>: e.g. 'navmesh preflight 2..5,-12..-9' (Riverwood), 'navmesh preflight \"4,-3;5,-3\"' or @cells.txt");
        var text = string.Join(" ", a);
        if (text.StartsWith('@'))
        {
            var f = text[1..];
            if (!File.Exists(f)) return Fail($"no cells file {f}");
            text = string.Join(";", File.ReadLines(f).Select(l => l.Split('\t')).Select(p => p.Length >= 3 ? $"{p[1]},{p[2]}" : p[0]));
        }
        var want = NavPreflight.ParseCells(text);
        if (want.Count == 0) return Fail($"no cells in '{text}': use x,y or x0..x1,y0..y1");
        var prior = o.GetValueOrDefault("prior") is { } pr ? NavPreflight.ParseCells(pr) : [];
        if (o.GetValueOrDefault("reports") is { } rd0 && !Directory.Exists(rd0)) return Fail($"no reports folder {rd0}");
        var reports = o.GetValueOrDefault("reports") is { } rd ? NavPreflight.ReadReports(rd) : null;
        var voxel = int.TryParse(o.GetValueOrDefault("voxel"), out var vh) && vh > 0 ? vh : 4;
        var c = NavmeshRun(ws, null, baseline: false, out var took);
        var worldName = o.GetValueOrDefault("world") ?? "Tamriel";
        if (NavPreflight.FindWorld(c, worldName) is not { } wk)
            return Fail($"no world '{worldName}' with navmeshes in this list (an EditorID such as Tamriel, or a FormKey such as 00003C:Skyrim.esm)");
        var r = new NavPreflight(c, wk).Run(want, prior, reports, voxel);
        Directory.CreateDirectory(dir);
        var json = new Dictionary<string, object?>
        {
            ["format"] = "concord-navmesh-preflight/1", ["taken"] = DateTime.Now.ToString("s"), ["world"] = r.World, ["asked"] = r.Asked,
            ["bake"] = r.Bakes, ["left_out"] = r.LeftOut, ["voxel_height"] = voxel, ["notes"] = r.Notes,
            ["cells"] = r.Rows.Select(x => new Dictionary<string, object?>
            {
                ["x"] = x.Grid.X, ["y"] = x.Grid.Y, ["cell"] = x.Cell, ["bake"] = x.Bake,
                ["why"] = x.Why.Select(w => new Dictionary<string, string> { ["code"] = w.Code, ["words"] = NavPreflight.Words(w.Code), ["evidence"] = w.Evidence, ["action"] = w.Action }).ToList(),
            }).ToList(),
        };
        var js = JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true });
        AtomicFile.WriteAllText(Path.Combine(dir, "preflight.json"), js);
        AtomicFile.WriteAllLines(Path.Combine(dir, "preflight.tsv"), new[] { "cell\tx\ty\taction\treason\tevidence" }.Concat(r.Rows.Select(x =>
            $"{x.Cell}\t{x.Grid.X}\t{x.Grid.Y}\t{(x.Bake ? "bake" : "leave out")}\t{string.Join(", ", x.Why.Select(w => w.Code).Distinct())}\t{string.Join(" | ", x.Why.Select(w => w.Evidence)).Replace('\t', ' ')}")));
        if (o.ContainsKey("json")) { Console.WriteLine(js); return 0; }
        Console.WriteLine($"pre-flight, {r.World}: {r.Bakes} of {r.Asked} cells would bake first time, {r.LeftOut} kept on their current navmesh ({took.TotalSeconds:0} s)");
        foreach (var g in r.Rows.Where(x => !x.Bake && x.Why.Count > 0).Select(x => x.Why[0].Code).GroupBy(x => x).OrderByDescending(x => x.Count()))
            Console.WriteLine($"  {g.Count()} cell(s) {g.Key}: {NavPreflight.Words(g.Key)}");
        foreach (var x in r.Rows.Where(x => !x.Bake).Take(o.ContainsKey("all") ? int.MaxValue : 15))
            Console.WriteLine($"  {x.Grid.X},{x.Grid.Y}{(x.Cell != null ? $" ({x.Cell})" : "")}: {x.Why[0].Code}: {Short(x.Why[0].Evidence, 170)}");
        if (r.LeftOut > 15 && !o.ContainsKey("all")) Console.WriteLine($"  (+{r.LeftOut - 15} more: --all, or preflight.tsv)");
        foreach (var n in r.Notes) Console.WriteLine($"note: {n}");
        Console.WriteLine($"-> {Path.Combine(dir, "preflight.tsv")}");
        return 0;
    }
}
