using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>Duke's settings for Stacked Duplicates, with the script's defaults.</summary>
public sealed record StackedSettings
{
    public int PosTolerance { get; init; } = 1;
    public int RotTolerance { get; init; } = 1;
    public int ScaleTolerance { get; init; } = 1;
    public bool MatchByModel { get; init; } = true;
    public bool IncludeActors { get; init; }
    public string SkipPlugins { get; init; } = "dyndolod.esm;dyndolod.esp;occlusion.esp;tes5lod.esp";
    public string SkipPluginPrefixes { get; init; } = "dyndolod;xlodgen;stacked duplicates patch;concord - stacked duplicates patch";
    public string SkipBaseWords { get; init; } = "marker;xmarker;collisionbox;fxemptyobject";
    public bool SkipSinglePluginCells { get; init; } = true;
}

/// <summary>One stack pair: the cell, the placed object's base EditorID, the kept copy and the other copy (by their
/// defining plugins, as Duke prints them) and what happens to the copy: "disable" (into the patch), "report only" is
/// never stored (the plan says whether it is written), or "left alone: ..." with the reason.</summary>
public sealed record StackPair(ulong Cell, string CellLabel, string Object, ulong Kept, ulong Copy, string CopyWinner, string Action,
    uint CopyFlags = 0);

public sealed record StackedReport(int Refs, int Cells, int CellsSkipped, List<StackPair> Pairs, List<string> Unreadable)
{
    public int Left => Pairs.Count(p => p.Action.StartsWith("left alone", StringComparison.Ordinal));
    public int ToDisable => Pairs.Count(p => p.Action == "disable");
}

/// <summary>Port of Duke's Stacked Duplicates (Sloppy xEdit Utility Package): objects two or more mods placed at the same
/// spot (same base, or the same mesh for statics, movable statics, trees and static collections; position within 1 unit,
/// rotation within 1 degree, scale within 1 percent) in cells more than one plugin touches. The copy from the plugin loaded
/// later is kept (two copies from one plugin keep the lower FormID), unless only the other one is load-bearing (Editor ID,
/// scripts, map marker, teleport door, linked refs, location ref type, activate parents, navmesh door link, or anything
/// pointing at it). A pair with an enable parent on either side, or two load-bearing copies, is left alone. The fix sets
/// Initially Disabled on an override of each losing copy (never the -30,000 move). Read from the plugin files; the patch is
/// written by houseCARL from the manifest this builds.</summary>
public static class StackedDuplicates
{
    public const string Port = "stacked-duplicates", PatchBase = "Concord - Stacked Duplicates Patch";

    private static readonly uint Refr = EspRecords.Sig("REFR"), Achr = EspRecords.Sig("ACHR"), CellSig = EspRecords.Cell,
        Name = EspRecords.Sig("NAME"), Data = EspRecords.Sig("DATA"), Xscl = EspRecords.Sig("XSCL"), Edid = EspRecords.Sig("EDID"),
        Modl = EspRecords.Sig("MODL"), Vmad = EspRecords.Sig("VMAD"), Xmrk = EspRecords.Sig("XMRK"), Xtel = EspRecords.Sig("XTEL"),
        Xlkr = EspRecords.Sig("XLKR"), Xlrt = EspRecords.Sig("XLRT"), Xapd = EspRecords.Sig("XAPD"), Xndp = EspRecords.Sig("XNDP"),
        Xesp = EspRecords.Sig("XESP");

    private const int FEdid = 1, FVmad = 2, FXmrk = 4, FXtel = 8, FXlkr = 16, FXlrt = 32, FXapd = 64, FXndp = 128, FXesp = 256;

    /// <summary>One version of a placed object as one plugin has it.</summary>
    private sealed class RefV
    {
        public int Plugin;
        public ulong Base;
        public float X, Y, Z, RX, RY, RZ;
        public bool HasPos;
        public float Scale = 1;
        public uint RecFlags;
        public int Subs;
        public bool Deleted => (RecFlags & EspRecord.FlagDeleted) != 0;
        public bool Disabled => (RecFlags & EspRecord.FlagInitiallyDisabled) != 0;
    }

    private sealed record BaseInfo(uint Sig, string EditorId, string Model);

    public static StackedReport Run(XfixLoadOrder lo, StackedSettings? settings = null, Action<string>? say = null)
    {
        var s = settings ?? new StackedSettings();
        var skipNames = Split(s.SkipPlugins);
        var skipPrefixes = Split(s.SkipPluginPrefixes);
        var skipWords = Split(s.SkipBaseWords);
        bool SkipFile(int p)
        {
            var nm = lo.Plugins[p].Name.ToLowerInvariant();
            return skipNames.Contains(nm) || XfixCommon.IsPortPatch(lo.Plugins[p].Name) || skipPrefixes.Any(x => nm.StartsWith(x, StringComparison.Ordinal));
        }

        // every version of every placed object, every cell's versions, and each plugin's objects per cell, in file order
        var refs = new Dictionary<ulong, List<RefV>>();
        var cellVersions = new Dictionary<ulong, List<int>>();
        var cellOrder = new List<ulong>();
        var cellEdid = new Dictionary<ulong, string>();
        var groups = new Dictionary<(int, ulong), List<ulong>>();
        var unreadable = new List<string>();
        say?.Invoke("reading the cells and placed objects of every plugin");
        lo.Walk(sig => sig == Refr || sig == CellSig || s.IncludeActors && sig == Achr, (p, r) =>
        {
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            if (r.Sig == CellSig)
            {
                if (!cellVersions.TryGetValue(key, out var cv)) { cellVersions[key] = cv = []; cellOrder.Add(key); }
                if (cv.Count == 0 || cv[^1] != p) cv.Add(p);
                if (r.Text(Edid) is { Length: > 0 } ce) cellEdid[key] = ce;
                return;
            }
            var cell = lo.Resolve(p, r.ParentCell);
            if (cell == XfixLoadOrder.None) return;
            var v = new RefV { Plugin = p, RecFlags = r.Flags };
            foreach (var (sig, d) in r.Subs())
            {
                var sp = d.Span;
                if (sig == Name && sp.Length >= 4) v.Base = lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(sp));
                else if (sig == Data && sp.Length >= 24)
                {
                    v.HasPos = true;
                    v.X = BinaryPrimitives.ReadSingleLittleEndian(sp); v.Y = BinaryPrimitives.ReadSingleLittleEndian(sp[4..]);
                    v.Z = BinaryPrimitives.ReadSingleLittleEndian(sp[8..]); v.RX = BinaryPrimitives.ReadSingleLittleEndian(sp[12..]);
                    v.RY = BinaryPrimitives.ReadSingleLittleEndian(sp[16..]); v.RZ = BinaryPrimitives.ReadSingleLittleEndian(sp[20..]);
                }
                else if (sig == Xscl && sp.Length >= 4) v.Scale = BinaryPrimitives.ReadSingleLittleEndian(sp);
                else if (sig == Edid) v.Subs |= FEdid;
                else if (sig == Vmad) v.Subs |= FVmad;
                else if (sig == Xmrk) v.Subs |= FXmrk;
                else if (sig == Xtel) v.Subs |= FXtel;
                else if (sig == Xlkr) v.Subs |= FXlkr;
                else if (sig == Xlrt) v.Subs |= FXlrt;
                else if (sig == Xapd) v.Subs |= FXapd;
                else if (sig == Xndp) v.Subs |= FXndp;
                else if (sig == Xesp) v.Subs |= FXesp;
            }
            if (!refs.TryGetValue(key, out var list)) refs[key] = list = [];
            list.Add(v);
            if (!groups.TryGetValue((p, cell), out var g)) groups[(p, cell)] = g = [];
            g.Add(key);
        }, unreadable.Add);

        RefV Winner(ulong k) => refs[k][^1];
        RefV? MasterV(ulong k) => refs[k].FirstOrDefault(v => v.Plugin == XfixLoadOrder.PluginOf(k));
        string PosKey(RefV v) => !v.HasPos ? "" :
            $"{Bucket(v.X, s.PosTolerance)},{Bucket(v.Y, s.PosTolerance)},{Bucket(v.Z, s.PosTolerance)}";

        // the candidates of each cell, grouped by spot (SD_Cell, fast path)
        var stacks = new List<(ulong Cell, List<ulong> Cand)>();
        int nRefs = 0, nCells = 0, nSkipped = 0;
        foreach (var cell in cellOrder)
        {
            var versions = cellVersions[cell];
            var owner = XfixLoadOrder.PluginOf(cell);
            if (versions.Count == 0 || versions[0] != owner) continue; // defined by a plugin that is not loaded
            if (s.SkipSinglePluginCells && versions.Count == 1) { nSkipped++; continue; }
            var cand = new List<(string Pk, ulong Ref)>();
            var posFilter = new HashSet<string>();
            var seen = new HashSet<ulong>();
            var maybe = new List<(string Pk, ulong Ref)>();
            void TryCand(ulong m, RefV w, string pk)
            {
                if (SkipFile(XfixLoadOrder.PluginOf(m))) return;
                if (w.Deleted || w.Disabled) return;
                nRefs++;
                cand.Add((pk, m));
            }
            if (s.SkipSinglePluginCells)
            {
                foreach (var p in versions.Skip(1))
                {
                    if (SkipFile(p) || !groups.TryGetValue((p, cell), out var g)) continue;
                    foreach (var m in g)
                    {
                        if (!seen.Add(m)) continue;
                        var w = Winner(m);
                        var pk = PosKey(w);
                        if (pk.Length == 0) continue;
                        if (XfixLoadOrder.PluginOf(m) == owner && MasterV(m) is { } mv && PosKey(mv) == pk)
                        {
                            maybe.Add((pk, m));
                            continue;
                        }
                        posFilter.Add(pk);
                        TryCand(m, w, pk);
                    }
                }
                if (posFilter.Count == 0) { nSkipped++; continue; }
                foreach (var (pk, m) in maybe) if (posFilter.Contains(pk)) TryCand(m, Winner(m), pk);
                if (groups.TryGetValue((owner, cell), out var own))
                    foreach (var m in own)
                    {
                        if (seen.Contains(m)) continue;
                        var w = Winner(m);
                        var pk = PosKey(w);
                        if (pk.Length == 0 || !posFilter.Contains(pk)) continue;
                        TryCand(m, w, pk);
                    }
            }
            else
            {
                foreach (var p in versions)
                {
                    if (!groups.TryGetValue((p, cell), out var g)) continue;
                    foreach (var m in g)
                    {
                        if (!seen.Add(m) || SkipFile(XfixLoadOrder.PluginOf(m))) continue;
                        var w = Winner(m);
                        if (w.Deleted || w.Disabled) continue;
                        var pk = PosKey(w);
                        if (pk.Length == 0) continue;
                        nRefs++;
                        cand.Add((pk, m));
                    }
                }
            }
            nCells++;
            // a sorted list with duplicates accepted: Delphi inserts an equal key before the ones already there, so within
            // one spot the order is the reverse of arrival
            var bySpot = cand.Select((c, i) => (c.Pk, c.Ref, i)).OrderBy(c => c.Pk, StringComparer.Ordinal).ThenByDescending(c => c.i)
                .GroupBy(c => c.Pk).Where(g => g.Count() > 1).SelectMany(g => g.Select(c => c.Ref)).ToList();
            if (bySpot.Count > 0) stacks.Add((cell, bySpot));
        }

        // the base records of every candidate (winning version): type, Editor ID, mesh
        var needBase = stacks.SelectMany(x => x.Cand).Select(m => Winner(m).Base).Where(b => b != XfixLoadOrder.None).ToHashSet();
        var bases = new Dictionary<ulong, BaseInfo>();
        say?.Invoke($"reading {needBase.Count:N0} base objects");
        lo.Walk(sig => sig != Refr && sig != Achr && sig != CellSig && sig != EspRecords.Wrld, (p, r) =>
        {
            var k = lo.Resolve(p, r.FormId);
            if (k == XfixLoadOrder.None || !needBase.Contains(k)) return;
            bases[k] = new BaseInfo(r.Sig, r.Text(Edid), r.Text(Modl));
        });
        string What(RefV w)
        {
            if (w.Base == XfixLoadOrder.None || !bases.TryGetValue(w.Base, out var b)) return "";
            if (HasWord(b.EditorId, skipWords)) return "";
            var sig = EspRecords.SigName(b.Sig);
            if (s.MatchByModel && sig is "STAT" or "MSTT" or "TREE" or "SCOL")
            {
                var mdl = b.Model.Trim().ToLowerInvariant().Replace('/', '\\');
                if (mdl.StartsWith("meshes\\", StringComparison.Ordinal)) mdl = mdl[7..];
                if (mdl.Length > 0) return "M:" + mdl;
            }
            return "B:" + lo.FormKey(w.Base);
        }
        string FullKey(RefV w)
        {
            var what = What(w);
            if (what.Length == 0 || !w.HasPos) return "";
            return $"{what}|{Bucket(w.X, s.PosTolerance)},{Bucket(w.Y, s.PosTolerance)},{Bucket(w.Z, s.PosTolerance)}|" +
                   $"{RotBucket(w.RX, s.RotTolerance)},{RotBucket(w.RY, s.RotTolerance)},{RotBucket(w.RZ, s.RotTolerance)}|" +
                   $"{Bucket(w.Scale * 100, s.ScaleTolerance)}";
        }

        // who points at a stacked object (only asked for objects in a real stack with no other load-bearing part)
        var inStack = new List<ulong>();
        foreach (var (_, cand) in stacks)
        {
            var keys = cand.Select(m => (m, k: FullKey(Winner(m)))).Where(x => x.k.Length > 0).GroupBy(x => x.k).Where(g => g.Count() > 1);
            foreach (var g in keys) inStack.AddRange(g.Select(x => x.m));
        }
        var askRefs = inStack.Where(m => SpecialOwn(Winner(m)) == "").ToHashSet();
        say?.Invoke($"checking what points at {askRefs.Count:N0} stacked objects");
        var referenced = RefScan.Referenced(lo, askRefs);
        string Special(ulong m)
        {
            var own = SpecialOwn(Winner(m));
            return own.Length > 0 ? own : referenced.TryGetValue(m, out var by) ? $"other records point at it: {by}" : "";
        }

        var pairs = new List<StackPair>();
        foreach (var (cell, cand) in stacks)
        {
            var label = $"{cellEdid.GetValueOrDefault(cell, "")} [CELL:{lo.FormKey(cell)}]".TrimStart();
            var kept = new Dictionary<string, ulong>(StringComparer.Ordinal);
            foreach (var m in cand)
            {
                var key = FullKey(Winner(m));
                if (key.Length == 0) continue;
                if (!kept.TryGetValue(key, out var keep)) { kept[key] = m; continue; }
                // SD_Pair
                var dup = m;
                int Order(ulong r) => XfixLoadOrder.PluginOf(r);
                if (Order(dup) > Order(keep) || Order(dup) == Order(keep) && string.CompareOrdinal(lo.FormKey(dup), lo.FormKey(keep)) < 0)
                    (keep, dup) = (dup, keep);
                var sKeep = Special(keep);
                var sDup = Special(dup);
                if (sDup.Length > 0 && sKeep.Length == 0) { (keep, dup) = (dup, keep); sDup = ""; }
                kept[key] = keep;
                var dupW = Winner(dup);
                var obj = dupW.Base != XfixLoadOrder.None && bases.TryGetValue(dupW.Base, out var bi) ? bi.EditorId : "";
                string action;
                if ((Winner(keep).Subs & FXesp) != 0 || (dupW.Subs & FXesp) != 0) action = "left alone: has an enable parent (often a deliberate swap)";
                else if (sDup.Length > 0) action = $"left alone: both copies matter ({sDup})";
                else if (XfixCommon.IsGenerated(lo.Plugins[dupW.Plugin].Name)) action = $"left alone: {lo.Plugins[dupW.Plugin].Name} is a generator's output (rerun the generator)";
                else action = "disable";
                pairs.Add(new StackPair(cell, label, obj, keep, dup, lo.Plugins[dupW.Plugin].Name, action, dupW.RecFlags));
            }
        }
        return new StackedReport(nRefs, nCells, nSkipped, pairs, unreadable);
    }

    private static string SpecialOwn(RefV w) =>
        (w.Subs & FEdid) != 0 ? "has an Editor ID" : (w.Subs & FVmad) != 0 ? "has scripts" : (w.Subs & FXmrk) != 0 ? "is a map marker"
        : (w.Subs & FXtel) != 0 ? "is a door teleport" : (w.Subs & FXlkr) != 0 ? "has linked refs"
        : (w.Subs & FXlrt) != 0 ? "has a location ref type" : (w.Subs & FXapd) != 0 ? "has activate parents"
        : (w.Subs & FXndp) != 0 ? "has a navmesh door link" : "";

    /// <summary>Delphi's Round (to even) of v / tol.</summary>
    public static int Bucket(double v, int tol) => (int)Math.Round(v / Math.Max(1, tol), MidpointRounding.ToEven);

    /// <summary>Radians as stored -> degrees with Duke's constant (a value past 2 pi is taken as degrees already), folded
    /// into 0..359.</summary>
    public static int RotBucket(double v, int tol)
    {
        var deg = Math.Abs(v) <= 6.2832 ? v * 180 / 3.14159265 : v;
        tol = Math.Max(1, tol);
        var n = 360 / tol;
        var r = (int)Math.Round(deg / tol, MidpointRounding.ToEven) % n;
        return r < 0 ? r + n : r;
    }

    private static HashSet<string> Split(string csv) =>
        csv.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => x.ToLowerInvariant()).ToHashSet();

    private static bool HasWord(string s, HashSet<string> words)
    {
        var l = s.ToLowerInvariant();
        return words.Any(w => l.Contains(w, StringComparison.Ordinal));
    }

    private static string ActionText(string action, bool writes) => action == "disable" ? writes ? "disabled" : "report only" : action;

    public static List<string> CsvLines(XfixLoadOrder lo, StackedReport r, bool writes)
    {
        var lines = new List<string> { "Cell,Object,Kept plugin,Kept FormID,Copy plugin,Copy FormID,Action" };
        foreach (var p in r.Pairs)
            lines.Add($"{XfixCommon.Csv(p.CellLabel)},{XfixCommon.Csv(p.Object)},{XfixCommon.Csv(lo.NameOf(p.Kept))},{lo.FormKey(p.Kept)}," +
                      $"{XfixCommon.Csv(lo.NameOf(p.Copy))},{lo.FormKey(p.Copy)},{XfixCommon.Csv(ActionText(p.Action, writes))}");
        return lines;
    }

    public static string LogLine(XfixLoadOrder lo, StackPair p, bool writes) =>
        $"  {p.CellLabel}: {p.Object} kept {lo.NameOf(p.Kept)} {lo.FormKey(p.Kept)}, copy {lo.NameOf(p.Copy)} {lo.FormKey(p.Copy)} -> {ActionText(p.Action, writes)}";

    /// <summary>houseCARL edits: the Initially Disabled flag (0x800) on an override of each losing copy's winner, split
    /// into parts of at most 250 masters. houseCARL sets the record header flags only as a whole (MajorRecordFlagsRaw, a
    /// signed 32-bit number), so the value is the winner's own flags with that bit added.</summary>
    public static List<List<JsonObject>> Ops(XfixLoadOrder lo, StackedReport r)
    {
        var edits = r.Pairs.Where(p => p.Action == "disable").DistinctBy(p => p.Copy).Select(p =>
        {
            var w = lo.Plugins[lo.IndexOf(p.CopyWinner)];
            var op = new JsonObject
            {
                ["formid"] = lo.HouseCarlId(p.Copy), ["field_path"] = "MajorRecordFlagsRaw", ["op"] = "Set",
                ["value"] = ((int)(p.CopyFlags | EspRecord.FlagInitiallyDisabled)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            return (op, (IReadOnlyCollection<string>)w.MasterNames.Append(w.Name).ToList());
        });
        return XfixCommon.SplitByMasters(edits);
    }

    public static string Render(XfixLoadOrder lo, StackedReport r, string profile, bool writes)
    {
        var sb = new StringBuilder(XfixCommon.Header(Port, "Stacked Duplicates", profile, lo.Plugins.Count));
        sb.AppendLine($"Checked {r.Refs:N0} placed objects in {r.Cells:N0} cells.");
        if (r.CellsSkipped > 0) sb.AppendLine($"{r.CellsSkipped:N0} cells only one plugin touches were skipped (SKIP_SINGLE_PLUGIN_CELLS).");
        sb.AppendLine();
        if (r.Pairs.Count == 0) sb.AppendLine("No stacked duplicates found.");
        else
        {
            sb.AppendLine($"Found {r.Pairs.Count:N0} stacked duplicate(s). {r.Left:N0} left alone on purpose (enable parents, scripts, links).");
            sb.AppendLine(writes ? $"{r.ToDisable:N0} losing copies are disabled in the patch." : $"{r.ToDisable:N0} losing copies would be disabled by the patch (report only: nothing was changed).");
            sb.AppendLine();
            sb.AppendLine("Why copies were left alone:");
            foreach (var g in r.Pairs.Where(p => p.Action != "disable").GroupBy(p => p.Action).OrderByDescending(g => g.Count()))
                sb.AppendLine($"- {g.Key}: {g.Count():N0}");
            sb.AppendLine();
            sb.AppendLine("Plugins with the most stacked copies (the copy's plugin):");
            foreach (var g in r.Pairs.GroupBy(p => lo.NameOf(p.Copy)).OrderByDescending(g => g.Count()).Take(15))
                sb.AppendLine($"- {g.Key}: {g.Count():N0}");
            sb.AppendLine();
            foreach (var p in r.Pairs.Take(200)) sb.AppendLine(LogLine(lo, p, writes));
            if (r.Pairs.Count > 200) sb.AppendLine($"... {r.Pairs.Count - 200:N0} more in the .csv");
        }
        if (r.Unreadable.Count > 0) sb.AppendLine($"\nCould not read {r.Unreadable.Count} plugin(s): {string.Join(", ", r.Unreadable.Take(10))}");
        return sb.ToString();
    }
}
