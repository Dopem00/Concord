using System.Collections.Concurrent;
using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Navmesh;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord navmesh cells | status (lane w021-navstamp): per-cell input stamps for the navmesh generator
/// (state\navmesh-cells.json, docs\navmesh-cells.md), refreshed from Concord's own fingerprints (a plugin is read again only
/// when its size or time changed; models by size + time), and whether an installed generated navmesh patch is out of date
/// (its sidecar "&lt;stem&gt;.navstamp.json" next to it holds the stamps it was baked from). Reads only; writes
/// state\navmesh-cells.json, state\navmesh\patch-status.json and cache\navcells\.</summary>
public static partial class Program
{
    private sealed record NavStampRun(StampResult R, VirtualData V, List<(string Plugin, string Sidecar)> Patches,
        List<string> Order, Func<string, string> ModOf, string? PreviousTaken, List<string>? Changed, Dictionary<string, string> Inputs);

    /// <summary>The stamps now: the plugins in load order (navmesh patches with a sidecar and --exclude left out), each read
    /// from the cache unless it changed, then navmesh-cells.json written with the cells changed since the last one.</summary>
    private static NavStampRun NavStampNow(Workspace ws, Dictionary<string, string> o, RunLog log)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var exclude = new HashSet<string>((o.GetValueOrDefault("exclude") ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);
        var all = new List<(string Name, string Path)>();
        var patches = new List<(string, string)>();
        foreach (var p in VirtualData.ActivePluginsInOrder(profile, v))
        {
            if (v.Winner(p) is not { } w || !File.Exists(w.FullPath)) continue;
            // a generated navmesh patch: its own navmeshes are the output, never an input of the stamps
            if (v.Winner(NavStamp.SidecarFor(p)) is { Loose: true } sc) { patches.Add((p, sc.FullPath)); continue; }
            if (exclude.Contains(p)) continue;
            all.Add((p, w.FullPath));
        }
        var archiveFp = new ConcurrentDictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
        ModelSource Model(string m)
        {
            if (v.Winner(m) is not { } w) return new("missing", H64.Str(m));
            if (w.Loose)
            {
                var fi = new FileInfo(w.FullPath);
                return new("loose:" + w.Layer, H64.Add(H64.Add(H64.Str(m), (ulong)(fi.Exists ? fi.Length : -1)), (ulong)(fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0)));
            }
            var (size, mtime) = archiveFp.GetOrAdd(w.FullPath, f => new FileInfo(f) is { Exists: true } a ? (a.Length, a.LastWriteTimeUtc.Ticks) : (-1, 0));
            var name = Path.GetFileName(w.FullPath);
            return new(name, H64.Add(H64.Add(H64.Add(H64.Str(m), H64.Str(name.ToLowerInvariant())), (ulong)size), (ulong)mtime));
        }
        var cacheDir = NavStamp.CacheDir(ws.CacheDir);
        var r = NavStamp.Build(all, Model, cacheDir, o.ContainsKey("force"), log.Info);
        // the cache keeps only this list's plugins
        if (Directory.Exists(cacheDir))
        {
            var keep = all.Select(x => Path.GetFileName(NavCellDigest.CacheFile(cacheDir, x.Name))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(cacheDir, "*.ncd").Where(f => !keep.Contains(Path.GetFileName(f))).ToList())
                try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        var file = NavStamp.FileFor(ws.StateDir);
        var (before, prevTaken) = NavStamp.ReadStamps(file);
        var changed = prevTaken == null ? null : NavStamp.Changed(before, r);
        var archives = v.LoadedArchives.Select(a => Path.GetFileName(a.Path)).ToList();
        var archiveInputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, ap) in v.LoadedArchives)
            if (new FileInfo(ap) is { Exists: true } fi) archiveInputs[Path.GetFileName(ap)] = NavStamp.Fingerprint(fi.Length, fi.LastWriteTimeUtc.Ticks);
        NavStamp.Write(file, new NavStamp.Header(DateTime.Now.ToString("s"), ws.Config.Profile, all.Select(x => x.Name).ToList(), archives,
            patches, prevTaken, changed, archiveInputs), r);
        var inputs = new Dictionary<string, string>(r.Inputs, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, fp) in archiveInputs) inputs[k] = fp;

        var archiveMod = v.LoadedArchives.GroupBy(a => Path.GetFileName(a.Path), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Layer, StringComparer.OrdinalIgnoreCase);
        string Layer(string l) => l == VirtualData.GameLayer ? "the base game" : l == VirtualData.OverwriteLayer ? "MO2's overwrite folder" : l;
        string ModOf(string who) =>
            who.StartsWith("loose:", StringComparison.Ordinal) ? Layer(who[6..])
            : who == "missing" ? "a model no mod has"
            : archiveMod.TryGetValue(who, out var am) ? Layer(am)
            : v.Winner(who) is { } pw ? Layer(pw.Layer)
            : $"{who} (no longer in the list)";
        return new(r, v, patches, all.Select(x => x.Name).ToList(), ModOf, prevTaken, changed, inputs);
    }

    private static int NavmeshCells(Workspace ws, Dictionary<string, string> o)
    {
        var log = new RunLog { Quiet = o.ContainsKey("json") };
        var run = NavStampNow(ws, o, log);
        var r = run.R;
        var file = NavStamp.FileFor(ws.StateDir);
        var ext = r.Cells.Count(c => !c.Interior);
        var took = (r.ReadTime + r.MergeTime + r.ModelTime).TotalSeconds;
        if (o.ContainsKey("json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                file, cells = r.Cells.Count, exterior = ext, interior = r.Cells.Count - ext, worldspaces = r.Cells.Where(c => !c.Interior).Select(c => c.World).Distinct().Count(),
                plugins = run.Order.Count, plugins_read = r.PluginsRead, plugins_reused = r.PluginsReused, models = r.Models, missing_models = r.MissingModels,
                changed = run.Changed?.Count, previous = run.PreviousTaken, excluded = run.Patches.Select(p => p.Plugin).ToList(),
                took_ms = (long)(took * 1000), errors = r.Errors.Count,
            }, Json.Options));
            return 0;
        }
        Console.WriteLine($"navmesh cells: {r.Cells.Count:N0} cells ({ext:N0} exterior in {r.Cells.Where(c => !c.Interior).Select(c => c.World).Distinct().Count()} worldspaces, " +
                          $"{r.Cells.Count - ext:N0} interior) from {run.Order.Count:N0} plugins ({r.PluginsRead:N0} read, {r.PluginsReused:N0} from the cache) and " +
                          $"{r.Models:N0} models in {took:0.0} s (read {r.ReadTime.TotalSeconds:0.0}, merge {r.MergeTime.TotalSeconds:0.0}, models {r.ModelTime.TotalSeconds:0.0})");
        if (run.Changed != null) Console.WriteLine($"  changed since {run.PreviousTaken}: {run.Changed.Count:N0} cells{(run.Changed.Count > 0 ? ": " + string.Join(", ", run.Changed.Take(6)) + (run.Changed.Count > 6 ? ", ..." : "") : "")}");
        foreach (var (p, sc) in run.Patches) Console.WriteLine($"  left out (a navmesh patch with a sidecar): {p} ({sc})");
        if (r.MissingModels > 0) Console.WriteLine($"  {r.MissingModels:N0} models no layer has (counted as 'missing')");
        if (r.Errors.Count > 0) Console.WriteLine($"  {r.Errors.Count} read problems, first: {r.Errors[0]}");
        Console.WriteLine($"-> {file}");
        return 0;
    }

    private static int NavmeshStatus(Workspace ws, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var log = new RunLog { Quiet = json };
        var run = NavStampNow(ws, o, log);
        var now = run.R.Cells.ToDictionary(c => c.Key, StringComparer.Ordinal);
        var list = run.Patches.Select(p => NavStamp.Compare(p.Plugin, run.V.Winner(p.Plugin)?.Layer, p.Sidecar, now, run.ModOf, run.Inputs)).ToList();
        var outOfDate = list.Sum(s => s.OutOfDate);
        var report = new
        {
            format = NavStamp.StatusFormat, taken = DateTime.Now.ToString("s"), profile = ws.Config.Profile, out_of_date = outOfDate,
            say = list.Select(NavStamp.Say).ToList(),
            patches = list.Select(s => new
            {
                s.Plugin, s.Mod, s.Sidecar, s.Baked, s.Cells, s.Changed, s.Gone, s.OutOfDate, s.Error, s.By,
                Rows = s.Rows.Take(500).ToList(), RowsLeftOut = Math.Max(0, s.Rows.Count - 500),
            }).ToList(),
        };
        var file = NavStamp.StatusFile(ws.StateDir);
        Json.Write(file, report);
        if (json) { Console.WriteLine(JsonSerializer.Serialize(report, Json.Options)); return outOfDate > 0 ? 1 : 0; }
        if (list.Count == 0)
            Console.WriteLine($"no installed navmesh patch carries a sidecar ('<plugin stem>{NavStamp.SidecarSuffix}' next to the plugin): nothing to compare. " +
                              $"The stamps are fresh in {NavStamp.FileFor(ws.StateDir)}.");
        foreach (var s in list)
        {
            Console.WriteLine($"{NavStamp.Say(s)}{(s.Mod != null ? $" [mod {s.Mod}]" : "")}{(s.Baked != null ? $", baked {s.Baked}" : "")}");
            foreach (var b in s.By.Take(10)) Console.WriteLine($"  {b.Cells,6} cells  {b.Mod}");
            foreach (var c in s.Rows.Take(10)) Console.WriteLine($"  {c.Key}: {c.State}{(c.Mods.Count > 0 ? " by " + string.Join(", ", c.Mods) : "")}");
            if (s.Rows.Count > 10) Console.WriteLine($"  ... {s.Rows.Count - 10} more in {file}");
            if (s.OutOfDate > 0) Console.WriteLine($"  re-bake these cells with the generator (it reads {NavStamp.FileFor(ws.StateDir)}), then install the new patch and its sidecar");
        }
        Console.WriteLine($"-> {file}");
        return outOfDate > 0 ? 1 : 0;
    }
}
