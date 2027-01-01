using System.Diagnostics;
using System.Text.Json;

namespace Concord.Core.Navmesh;

/// <summary>Where a model file comes from and its fingerprint: Source is the archive's file name or "loose:&lt;MO2 mod&gt;"
/// ("missing" when no layer has it); Fingerprint covers the path, the size and the time (Concord's fingerprint for a
/// non-key file).</summary>
public readonly record struct ModelSource(string Source, ulong Fingerprint);

/// <summary>One cell's input stamp: what the navmesh generator would read for it. Parts: one hash per contributor (a plugin
/// by name; a model source by archive file name or "loose:&lt;mod&gt;"); Stamp: the hash over the cell's content (every item,
/// whoever wins it), so an override that changes no navmesh field leaves it as it was.</summary>
public sealed class CellStamp
{
    public string Key = "";
    public bool Interior;
    public string? World, Cell;
    public int X, Y;
    public string Stamp = "";
    public int Refs, Navm;
    public bool Land;
    public SortedDictionary<string, string> Plugins = new(StringComparer.Ordinal);
    public SortedDictionary<string, string> Files = new(StringComparer.Ordinal);
}

public sealed class StampResult
{
    public List<CellStamp> Cells = [];
    public int PluginsRead, PluginsReused, Unplaced, Models, MissingModels;
    /// <summary>Each plugin's fingerprint (size + time) as read: what 'status' compares to name who changed a cell.</summary>
    public SortedDictionary<string, string> Inputs = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Errors = [];
    public TimeSpan ReadTime, MergeTime, ModelTime;
}

/// <summary>Per-cell navmesh input stamps (lane w021-navstamp; PLAN_FIRST_DESIGN.md §4, the Fable opinion's point 11): for
/// every exterior cell (worldspace + grid) and interior cell, a hash over what can change navmesh there, so the generator
/// re-plans only the cells whose stamp moved, and Concord can say when an installed navmesh patch is out of date.
/// What a stamp covers, per cell, from the winning record of each FormID:
/// - the CELL (DATA flags, XCLC grid, XCLW water height, XCWT water), LAND (VHGT heights, DATA), every NAVM (as stored);
/// - every placed REFR / ACHR there (an exterior one by its position): base, position / rotation, scale, enable parent,
///   door teleport, primitive and bound half-extents, header flags (initially disabled, deleted, navmesh flags);
/// - each base they place (STAT, DOOR, FURN, ...): model path, OBND, header flags, a static collection's parts;
/// - each base's winning model file: archive (its size + time) or the loose file's size + time.
/// Format: docs\navmesh-cells.md.</summary>
public static class NavStamp
{
    public const string Format = "concord-navmesh-cells/1";
    public const string SidecarFormat = "concord-navstamp/1";
    public const string StatusFormat = "concord-navmesh-patch-status/1";

    /// <summary>The sidecar a generated navmesh patch carries next to it: "&lt;plugin stem&gt;.navstamp.json".</summary>
    public const string SidecarSuffix = ".navstamp.json";

    public static string FileFor(string stateDir) => Path.Combine(stateDir, "navmesh-cells.json");
    public static string StatusFile(string stateDir) => Path.Combine(stateDir, "navmesh", "patch-status.json");
    public static string CacheDir(string cacheDir) => Path.Combine(cacheDir, "navcells");
    public static string SidecarFor(string plugin) => Path.GetFileNameWithoutExtension(plugin) + SidecarSuffix;

    /// <summary>A file's fingerprint as the stamps file lists it under "inputs": size and modification time.</summary>
    public static string Fingerprint(long size, long mtimeUtcTicks) => H64.Hex(H64.Add(H64.Mix((ulong)size), (ulong)mtimeUtcTicks));

    private sealed class Bucket
    {
        public bool Interior;
        public ulong World;
        public int Gx, Gy;
        public string? Edid;
        public Dictionary<int, ulong> Parts = [];
        public List<ulong> Bases = [];
        public int Refs, Navm;
        public bool Land;
    }

    private struct Win
    {
        public int P, I;
        public bool Grid;
        public int Gx, Gy;
        public ulong World;
    }

    /// <summary>Reads (or takes from the cache) every plugin in order and builds the stamps. order: the active plugins in
    /// load order with their files, the navmesh patches already left out. model: where a model path's winning file is.</summary>
    public static StampResult Build(IReadOnlyList<(string Name, string Path)> order, Func<string, ModelSource> model, string? cacheDir,
        bool force = false, Action<string>? log = null)
    {
        var res = new StampResult();
        var sw = Stopwatch.StartNew();
        var digests = new NavCellDigest[order.Count];
        var fps = new string[order.Count];
        int read = 0, reused = 0;
        Parallel.For(0, order.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, i =>
        {
            var (name, path) = order[i];
            var fi = new FileInfo(path);
            long size = fi.Exists ? fi.Length : -1, mtime = fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0;
            fps[i] = Fingerprint(size, mtime);
            var file = cacheDir == null ? null : NavCellDigest.CacheFile(cacheDir, name);
            if (!force && file != null && NavCellDigest.Load(file, path, size, mtime) is { } hit)
            {
                hit.Name = name;
                digests[i] = hit;
                Interlocked.Increment(ref reused);
                return;
            }
            NavCellDigest d;
            try { d = NavCellDigest.Read(path, name); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                d = new NavCellDigest { Name = name, Errors = { $"unreadable: {e.Message}" } };
            }
            Interlocked.Increment(ref read);
            if (file != null && fi.Exists)
                try { d.Save(file, path, size, mtime); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the next run reads it again */ }
            digests[i] = d;
        });
        for (var i = 0; i < order.Count; i++) res.Inputs[order[i].Name] = fps[i];
        res.PluginsRead = read;
        res.PluginsReused = reused;
        foreach (var d in digests)
            foreach (var e in d.Errors.Take(5)) res.Errors.Add($"{d.Name}: {e}");
        res.ReadTime = sw.Elapsed;
        log?.Invoke($"navmesh cells: {order.Count} plugins ({read} read, {reused} from the cache) in {sw.Elapsed.TotalSeconds:0.0} s");

        // ---- owners: a FormID's owning plugin by name (stable across load-order moves), then the winners in load order
        sw.Restart();
        var owners = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var ownerNames = new List<string>();
        int Owner(string n)
        {
            if (owners.TryGetValue(n, out var o)) return o;
            owners[n] = ownerNames.Count;
            ownerNames.Add(n.ToLowerInvariant());
            return ownerNames.Count - 1;
        }
        foreach (var (n, _) in order) Owner(n);
        var maps = new int[digests.Length][];
        for (var p = 0; p < digests.Length; p++)
            maps[p] = [.. digests[p].Masters.Select(Owner), Owner(order[p].Name)];
        ulong Key(int p, uint fid)
        {
            if (fid == 0) return 0;
            var m = maps[p];
            var hi = (int)(fid >> 24);
            return ((ulong)(uint)m[Math.Min(hi, m.Length - 1)] << 32) | (fid & 0xFFFFFF);
        }
        var ownerHash = ownerNames.Select(H64.Str).ToArray();
        ulong Stable(ulong key) => H64.Add(ownerHash[(int)(key >> 32)], key & 0xFFFFFF);

        var worlds = new Dictionary<ulong, string?>();
        var cells = new Dictionary<ulong, (int P, int I)>();
        var refs = new Dictionary<ulong, Win>();
        var bases = new Dictionary<ulong, (int P, int I)>();
        for (var p = 0; p < digests.Length; p++)
        {
            var items = digests[p].Items;
            for (var i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var k = Key(p, it.Fid);
                switch (it.Kind)
                {
                    case NavCellDigest.KWrld: worlds[k] = it.Text ?? (worlds.TryGetValue(k, out var e) ? e : null); break;
                    case NavCellDigest.KCell: cells[k] = (p, i); break;
                    case NavCellDigest.KBase: bases[k] = (p, i); break;
                    default:
                        var w = new Win { P = p, I = i, Grid = it.Gridded, Gx = it.Gx, Gy = it.Gy, World = Key(p, it.World) };
                        // a reference whose winner has no position (a deleted override) stays where the last version put it
                        if (!w.Grid && refs.TryGetValue(k, out var prev) && prev.Grid) { w.Grid = true; w.Gx = prev.Gx; w.Gy = prev.Gy; w.World = prev.World; }
                        refs[k] = w;
                        break;
                }
            }
        }

        // ---- buckets: interiors by their CELL, exteriors by (world, grid)
        var interiors = new Dictionary<ulong, Bucket>();
        var exteriors = new Dictionary<(ulong, int, int), Bucket>();
        var cellBucket = new Dictionary<ulong, Bucket?>();
        Bucket Ext(ulong world, int gx, int gy)
        {
            if (!exteriors.TryGetValue((world, gx, gy), out var b)) exteriors[(world, gx, gy)] = b = new Bucket { World = world, Gx = gx, Gy = gy };
            return b;
        }
        // a part is the sum of its items' mixed hashes: the same items in any order give the same part
        void PutRaw(Bucket b, int who, ulong id, ulong hash) =>
            b.Parts[who] = unchecked(b.Parts.GetValueOrDefault(who) + H64.Mix(H64.Add(id, hash)));
        void Put(Bucket b, int who, byte kind, ulong key, ulong hash) => PutRaw(b, who, unchecked(Stable(key) + kind), hash);

        foreach (var (k, (p, i)) in cells)
        {
            var it = digests[p].Items[i];
            Bucket? b = null;
            if (it.IsInterior || it.World == 0)
            {
                interiors[k] = b = new Bucket { Interior = true, Edid = it.Text };
            }
            else if (it.Gridded)
            {
                b = Ext(Key(p, it.World), it.Gx, it.Gy);
                b.Edid ??= it.Text;
            }
            cellBucket[k] = b; // null: a worldspace's persistent cell (its references go by position)
            if (b != null) Put(b, p, it.Kind, k, it.Hash);
        }
        foreach (var (k, w) in refs)
        {
            var it = digests[w.P].Items[w.I];
            Bucket? b;
            if (it.Kind is NavCellDigest.KRefr or NavCellDigest.KAchr && w.Grid && w.World != 0) b = Ext(w.World, w.Gx, w.Gy);
            else b = cellBucket.GetValueOrDefault(Key(w.P, it.Cell));
            if (b == null) { res.Unplaced++; continue; }
            Put(b, w.P, it.Kind, k, it.Hash);
            switch (it.Kind)
            {
                case NavCellDigest.KNavm: if (!it.Deleted) b.Navm++; break;
                case NavCellDigest.KLand: b.Land |= !it.Deleted; break;
                default:
                    if (it.Deleted) break;
                    b.Refs++;
                    if (it.Base != 0) b.Bases.Add(Key(w.P, it.Base));
                    break;
            }
        }
        res.MergeTime = sw.Elapsed;

        // ---- models: each distinct model path once (loose files are looked at on disk, in parallel)
        sw.Restart();
        var all = interiors.Values.Concat(exteriors.Values).ToList();
        var modelPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in all)
            foreach (var bk in b.Bases)
                if (bases.TryGetValue(bk, out var bw) && digests[bw.P].Items[bw.I].Text is { } m) modelPaths.Add(m);
        var paths = modelPaths.ToArray();
        var found = new ModelSource[paths.Length];
        Parallel.For(0, paths.Length, i => found[i] = model(paths[i]));
        var sources = new Dictionary<string, int>(StringComparer.Ordinal);
        var models = new Dictionary<string, (int Who, ulong Fp)>(paths.Length, StringComparer.Ordinal);
        for (var i = 0; i < paths.Length; i++)
        {
            if (!sources.TryGetValue(found[i].Source, out var s)) sources[found[i].Source] = s = digests.Length + sources.Count;
            models[paths[i]] = (s, found[i].Fingerprint);
            if (found[i].Source == "missing") res.MissingModels++;
        }
        res.Models = paths.Length;
        var whoName = order.Select(o => o.Name).Concat(sources.OrderBy(x => x.Value).Select(x => x.Key)).ToArray();

        foreach (var b in all)
        {
            if (b.Bases.Count == 0) continue;
            b.Bases.Sort();
            ulong last = 0;
            foreach (var bk in b.Bases)
            {
                if (bk == last) continue;
                last = bk;
                if (!bases.TryGetValue(bk, out var bw)) continue; // an actor's NPC_, a base type no navmesh stands on
                var it = digests[bw.P].Items[bw.I];
                Put(b, bw.P, NavCellDigest.KBase, bk, it.Hash);
                if (it.Text is { } m && models.TryGetValue(m, out var mi)) PutRaw(b, mi.Who, H64.Str(m), mi.Fp);
            }
        }
        res.ModelTime = sw.Elapsed;

        // ---- the stamps
        string WorldName(ulong w) => worlds.GetValueOrDefault(w) ?? $"{w & 0xFFFFFF:X6}:{ownerNames[(int)(w >> 32)]}";
        string FKeyText(ulong k) => $"{k & 0xFFFFFF:x6}:{ownerNames[(int)(k >> 32)]}";
        CellStamp Stamp(Bucket b, string key)
        {
            var c = new CellStamp { Key = key, Interior = b.Interior, Cell = b.Edid, Refs = b.Refs, Navm = b.Navm, Land = b.Land, X = b.Gx, Y = b.Gy };
            if (!b.Interior) c.World = WorldName(b.World);
            // the stamp is the content alone (every item's hash, whoever wins it): an override that changes no navmesh field
            // moves a part from one plugin to another and leaves the stamp as it was
            var total = 0UL;
            foreach (var (who, part) in b.Parts)
            {
                total = unchecked(total + part);
                (who < digests.Length ? c.Plugins : c.Files)[whoName[who]] = H64.Hex(part);
            }
            c.Stamp = H64.Hex(H64.Add(0x6E61766D73746D70UL, total));
            return c;
        }
        foreach (var (k, b) in interiors) res.Cells.Add(Stamp(b, "i:" + FKeyText(k)));
        foreach (var ((w, gx, gy), b) in exteriors) res.Cells.Add(Stamp(b, $"x:{FKeyText(w)}:{gx},{gy}"));
        res.Cells.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        return res;
    }

    // ---------------------------------------------------------------- the file

    /// <summary>The stamps of the last navmesh-cells.json (key -> stamp) and when it was taken; empty when there is none.</summary>
    public static (Dictionary<string, string> Stamps, string? Taken) ReadStamps(string file)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(file)) return (d, null);
        try
        {
            using var fs = File.OpenRead(file);
            using var doc = JsonDocument.Parse(fs);
            var r = doc.RootElement;
            if (!r.TryGetProperty("format", out var f) || f.GetString() != Format) return (d, null);
            foreach (var c in r.GetProperty("cells").EnumerateArray())
                d[c.GetProperty("key").GetString()!] = c.GetProperty("stamp").GetString()!;
            return (d, r.TryGetProperty("taken", out var t) ? t.GetString() : null);
        }
        catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException)
        {
            return (new(StringComparer.Ordinal), null);
        }
    }

    public sealed record Header(string Taken, string? Profile, IReadOnlyList<string> LoadOrder, IReadOnlyList<string> Archives,
        IReadOnlyList<(string Plugin, string Sidecar)> Excluded, string? PreviousTaken, IReadOnlyList<string>? Changed,
        IReadOnlyDictionary<string, string>? ArchiveInputs = null);

    /// <summary>Writes navmesh-cells.json (streamed: a large list has tens of thousands of cells).</summary>
    public static void Write(string file, Header h, StampResult r)
    {
        Util.AtomicFile.Write(file, s =>
        {
            using var w = new Utf8JsonWriter(s, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            w.WriteStartObject();
            w.WriteString("format", Format);
            w.WriteString("taken", h.Taken);
            if (h.Profile != null) w.WriteString("profile", h.Profile);
            w.WriteNumber("plugins_read", r.PluginsRead);
            w.WriteNumber("plugins_reused", r.PluginsReused);
            w.WriteNumber("models", r.Models);
            w.WriteNumber("missing_models", r.MissingModels);
            w.WriteNumber("unplaced", r.Unplaced);
            w.WriteNumber("took_ms", (long)(r.ReadTime + r.MergeTime + r.ModelTime).TotalMilliseconds);
            w.WriteStartArray("excluded");
            foreach (var (p, sc) in h.Excluded) { w.WriteStartObject(); w.WriteString("plugin", p); w.WriteString("sidecar", sc); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteStartArray("load_order");
            foreach (var p in h.LoadOrder) w.WriteStringValue(p);
            w.WriteEndArray();
            w.WriteStartArray("archives");
            foreach (var a in h.Archives) w.WriteStringValue(a);
            w.WriteEndArray();
            WriteInputs(w, r.Inputs, h.ArchiveInputs);
            if (h.PreviousTaken != null) w.WriteString("previous", h.PreviousTaken);
            if (h.Changed != null)
            {
                w.WriteStartArray("changed");
                foreach (var k in h.Changed) w.WriteStringValue(k);
                w.WriteEndArray();
            }
            w.WriteStartArray("errors");
            foreach (var e in r.Errors.Take(200)) w.WriteStringValue(e);
            w.WriteEndArray();
            w.WriteStartArray("cells");
            foreach (var c in r.Cells) WriteCell(w, c);
            w.WriteEndArray();
            w.WriteEndObject();
        });
    }

    /// <summary>"inputs": every plugin's and loaded archive's fingerprint (size + time), by name.</summary>
    private static void WriteInputs(Utf8JsonWriter w, IReadOnlyDictionary<string, string> plugins, IReadOnlyDictionary<string, string>? archives)
    {
        w.WriteStartObject("inputs");
        foreach (var (k, v) in plugins) w.WriteString(k, v);
        foreach (var (k, v) in archives ?? new Dictionary<string, string>()) w.WriteString(k, v);
        w.WriteEndObject();
    }

    public static void WriteCell(Utf8JsonWriter w, CellStamp c, bool withKey = true)
    {
        w.WriteStartObject();
        if (withKey) w.WriteString("key", c.Key);
        if (c.Interior) w.WriteBoolean("interior", true);
        else
        {
            w.WriteString("world", c.World);
            w.WriteNumber("x", c.X);
            w.WriteNumber("y", c.Y);
        }
        if (c.Cell != null) w.WriteString("cell", c.Cell);
        w.WriteString("stamp", c.Stamp);
        w.WriteNumber("refs", c.Refs);
        w.WriteNumber("navm", c.Navm);
        if (c.Land) w.WriteBoolean("land", true);
        w.WriteStartObject("plugins");
        foreach (var (k, v) in c.Plugins) w.WriteString(k, v);
        w.WriteEndObject();
        w.WriteStartObject("files");
        foreach (var (k, v) in c.Files) w.WriteString(k, v);
        w.WriteEndObject();
        w.WriteEndObject();
    }

    /// <summary>The keys whose stamp differs from the last file's, plus the cells new or gone since.</summary>
    public static List<string> Changed(IReadOnlyDictionary<string, string> before, StampResult now)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var c in now.Cells)
        {
            seen.Add(c.Key);
            if (!before.TryGetValue(c.Key, out var s) || s != c.Stamp) list.Add(c.Key);
        }
        list.AddRange(before.Keys.Where(k => !seen.Contains(k)));
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    // ---------------------------------------------------------------- an installed patch's sidecar

    public sealed record ByMod(string Mod, int Cells);
    public sealed record CellChange(string Key, string State, List<string> Mods);

    /// <summary>One installed navmesh patch against today's stamps. Changed: cells whose stamp moved; Gone: cells the list no
    /// longer has; By: the mods whose part of those cells changed (added, removed or different), most cells first.</summary>
    public sealed record PatchStatus(string Plugin, string? Mod, string Sidecar, string? Baked, int Cells, int Changed, int Gone,
        List<ByMod> By, List<CellChange> Rows, string? Error)
    {
        public int OutOfDate => Changed + Gone;
    }

    /// <summary>Compares a sidecar (concord-navstamp/1: the cells the patch was baked from, each with the stamp and parts it
    /// had in navmesh-cells.json then) with today's stamps. modOf: a contributor (plugin, archive, "loose:&lt;mod&gt;") -> its
    /// MO2 mod, for the plain answer.</summary>
    /// inputsNow: today's plugin and archive fingerprints ("inputs"); with the sidecar's own "inputs" they tell a mod that
    /// changed its file from one whose part only moved because another plugin took a record over.
    public static PatchStatus Compare(string plugin, string? mod, string sidecarPath, IReadOnlyDictionary<string, CellStamp> now,
        Func<string, string> modOf, IReadOnlyDictionary<string, string>? inputsNow = null)
    {
        JsonDocument doc;
        try
        {
            using var fs = File.OpenRead(sidecarPath);
            doc = JsonDocument.Parse(fs);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new(plugin, mod, sidecarPath, null, 0, 0, 0, [], [], $"the sidecar could not be read: {e.Message}");
        }
        using (doc)
        {
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("format", out var f) || f.GetString() != SidecarFormat)
                return new(plugin, mod, sidecarPath, null, 0, 0, 0, [], [], $"not a {SidecarFormat} sidecar");
            var baked = r.TryGetProperty("baked", out var bk) ? bk.ToString() : null;
            if (!r.TryGetProperty("cells", out var cells) || cells.ValueKind != JsonValueKind.Object)
                return new(plugin, mod, sidecarPath, baked, 0, 0, 0, [], [], "the sidecar has no cells");
            // the inputs whose file changed since the bake (only when the sidecar recorded them)
            HashSet<string>? edited = null;
            if (inputsNow != null && r.TryGetProperty("inputs", out var ins) && ins.ValueKind == JsonValueKind.Object)
            {
                edited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var x in ins.EnumerateObject())
                    if (!inputsNow.TryGetValue(x.Name, out var fp) || fp != x.Value.GetString()) edited.Add(x.Name);
            }
            int total = 0, changed = 0, gone = 0;
            var rows = new List<CellChange>();
            var by = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cells.EnumerateObject())
            {
                total++;
                var stamp = c.Value.TryGetProperty("stamp", out var st) ? st.GetString() : null;
                if (!now.TryGetValue(c.Name, out var cur))
                {
                    gone++;
                    rows.Add(new(c.Name, "gone", []));
                    continue;
                }
                if (stamp == cur.Stamp) continue;
                changed++;
                // who changed it, most certain first: a contributor added or dropped since the bake; else one whose file
                // changed; else every part that differs (a part also moves when a later plugin takes a record over)
                var (added, fileChanged, differs) = (new List<string>(), new List<string>(), new List<string>());
                foreach (var part in new[] { "plugins", "files" })
                {
                    var then = new Dictionary<string, string?>(StringComparer.Ordinal);
                    if (c.Value.TryGetProperty(part, out var ps) && ps.ValueKind == JsonValueKind.Object)
                        foreach (var x in ps.EnumerateObject()) then[x.Name] = x.Value.GetString();
                    var today = part == "plugins" ? cur.Plugins : cur.Files;
                    foreach (var (who, h) in today)
                        if (!then.TryGetValue(who, out var old)) added.Add(who);
                        else if (old != h) (edited?.Contains(who) == true ? fileChanged : differs).Add(who);
                    foreach (var who in then.Keys)
                        if (!today.ContainsKey(who)) added.Add(who);
                }
                var causes = added.Count + fileChanged.Count > 0 ? added.Concat(fileChanged) : differs;
                var mods = new SortedSet<string>(causes.Select(modOf), StringComparer.OrdinalIgnoreCase);
                if (mods.Count == 0) mods.Add("unknown (the sidecar has no parts)");
                foreach (var m in mods) by[m] = by.GetValueOrDefault(m) + 1;
                rows.Add(new(c.Name, "changed", [.. mods]));
            }
            var byList = by.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(x => new ByMod(x.Key, x.Value)).ToList();
            return new(plugin, mod, sidecarPath, baked, total, changed, gone, byList, rows, null);
        }
    }

    /// <summary>The words the health plan and the window use: "your navmesh patch X is out of date for N cells (mod A changed
    /// 12, mod B 3)".</summary>
    public static string Say(PatchStatus s)
    {
        if (s.Error != null) return $"navmesh patch {s.Plugin}: {s.Error}";
        if (s.OutOfDate == 0) return $"navmesh patch {s.Plugin} is up to date ({s.Cells} cells)";
        var who = s.By.Take(3).Select((b, i) => i == 0 ? $"{b.Mod} changed {b.Cells}" : $"{b.Mod} {b.Cells}").ToList();
        if (s.By.Count > 3) who.Add($"{s.By.Count - 3} more mods");
        var gone = s.Gone > 0 ? $"; {s.Gone} {(s.Gone == 1 ? "cell is" : "cells are")} gone from the list" : "";
        return $"your navmesh patch {s.Plugin} is out of date for {s.OutOfDate} {(s.OutOfDate == 1 ? "cell" : "cells")}" +
               (who.Count > 0 ? $" ({string.Join(", ", who)})" : "") + gone;
    }

    /// <summary>A sidecar for the given cells, as the generator writes it after a bake (also what the tests and the
    /// round-trip use): each cell's entry copied from navmesh-cells.json.</summary>
    public static void WriteSidecar(string file, string plugin, string baked, IEnumerable<CellStamp> cells,
        IReadOnlyDictionary<string, string>? inputs = null)
    {
        Util.AtomicFile.Write(file, s =>
        {
            using var w = new Utf8JsonWriter(s, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            w.WriteString("format", SidecarFormat);
            w.WriteString("plugin", plugin);
            w.WriteString("baked", baked);
            if (inputs != null) WriteInputs(w, inputs, null);
            w.WriteStartObject("cells");
            foreach (var c in cells)
            {
                w.WritePropertyName(c.Key);
                WriteCell(w, c, withKey: false);
            }
            w.WriteEndObject();
            w.WriteEndObject();
        });
    }
}
