using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>One finding. Kind: "ref" (a placed object, REFR / ACHR, whose position z is outside the band), "navmesh" (a
/// navmesh with a vertex outside it; ZMin / ZMax over all its vertices) or "deleted navmesh" (the winner is a deleted
/// navmesh from a non-official plugin). Action: "set z to -30000" (goes into the patch), or "report only: ..." / "left alone:
/// ..." with the reason.</summary>
public sealed record ZFinding(string Kind, ulong Record, string Sig, string Winner, ulong Cell, string CellLabel, float ZMin, float ZMax,
    int Vertices, bool Disabled, bool Deleted, string Stack, string Action);

public sealed record ZReport(int Refs, int Navmeshes, List<ZFinding> Findings, List<string> Unreadable)
{
    public int Of(string kind) => Findings.Count(f => f.Kind == kind);
}

/// <summary>Port of the z-range rule from Rob's Bug Fixes - Our xEdit Scripts (robertgk2017, research with Kojak): placed
/// objects and navmesh vertices below -30,000 (or above +30,000) cost the engine time; Rob's scripts list them and set
/// the z of such objects to exactly -30,000. Read from the plugin files (EspRecords): every winning REFR / ACHR position
/// and every winning NAVM's vertices. The patch (refs below the band only) moves each to -30,000 in an override; navmeshes
/// are reported only, because a vertex edit has to keep the navmesh's pathing data consistent (Navmesh Doctor's writer
/// does that). Refs above +30,000 are reported only (high peaks and LOD objects sit there on purpose).</summary>
public static class ZRange
{
    public const string Port = "z-range", PatchBase = "Concord - Z-Range Patch";
    public const float Limit = 30000f;

    private static readonly uint Refr = EspRecords.Sig("REFR"), Achr = EspRecords.Sig("ACHR"), Navm = EspRecords.Sig("NAVM"),
        Cell = EspRecords.Sig("CELL"), Data = EspRecords.Sig("DATA"), Nvnm = EspRecords.Sig("NVNM"), Edid = EspRecords.Sig("EDID"),
        Xclc = EspRecords.Sig("XCLC");

    /// <summary>Lowest and highest vertex z of a navmesh's NVNM data and the vertex count (header: version, crc, world,
    /// cell-or-grid, then the vertex count and the vertices as three floats); null when the data is cut short.</summary>
    public static (float Min, float Max, int Count)? VertexRange(ReadOnlySpan<byte> nvnm)
    {
        if (nvnm.Length < 20) return null;
        var n = BinaryPrimitives.ReadUInt32LittleEndian(nvnm[16..]);
        if (n == 0) return (0, 0, 0);
        if (20L + 12L * n > nvnm.Length) return null;
        float min = float.MaxValue, max = float.MinValue;
        for (var i = 0; i < n; i++)
        {
            var z = BinaryPrimitives.ReadSingleLittleEndian(nvnm[(20 + 12 * i + 8)..]);
            if (z < min) min = z;
            if (z > max) max = z;
        }
        return (min, max, (int)n);
    }

    public static ZReport Run(XfixLoadOrder lo, Action<string>? say = null)
    {
        // only the numbers are kept: a full list has millions of refs and navmesh bodies are large
        var refs = new Dictionary<ulong, (int Plugin, uint Sig, uint Flags, float Z, ulong Cell)>();
        var navs = new Dictionary<ulong, List<(int Plugin, bool Deleted, (float Min, float Max, int Count)? Range, ulong Cell)>>();
        var cells = new Dictionary<ulong, (string Edid, int X, int Y, bool Grid)>();
        var unreadable = new List<string>();
        say?.Invoke("reading the placed objects, navmeshes and cells of every plugin");
        lo.Walk(s => s == Refr || s == Achr || s == Navm || s == Cell, (p, r) =>
        {
            if (XfixCommon.IsPortPatch(lo.Plugins[p].Name)) return;
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            if (r.Sig == Cell)
            {
                var edid = r.Text(Edid);
                var old = cells.GetValueOrDefault(key);
                var grid = r.Sub(Xclc) is { Length: >= 8 } g
                    ? (BinaryPrimitives.ReadInt32LittleEndian(g.Span), BinaryPrimitives.ReadInt32LittleEndian(g.Span[4..]), true)
                    : (old.X, old.Y, old.Grid);
                cells[key] = (edid.Length > 0 ? edid : old.Edid ?? "", grid.Item1, grid.Item2, grid.Item3);
                return;
            }
            var cell = r.ParentCell == 0 ? XfixLoadOrder.None : lo.Resolve(p, r.ParentCell);
            if (r.Sig == Navm)
            {
                if (!navs.TryGetValue(key, out var st)) navs[key] = st = [];
                st.Add((p, r.Deleted, r.Deleted ? null : r.Sub(Nvnm) is { } nv ? VertexRange(nv.Span) : null, cell));
            }
            else if (r.Sub(Data) is { Length: >= 12 } d) refs[key] = (p, r.Sig, r.Flags, BinaryPrimitives.ReadSingleLittleEndian(d.Span[8..]), cell);
            else refs.Remove(key);
        }, unreadable.Add);

        string CellLabel(ulong c)
        {
            if (c == XfixLoadOrder.None || !cells.TryGetValue(c, out var x)) return "?";
            var nm = x.Edid.Length > 0 ? x.Edid : lo.FormKey(c);
            return x.Grid ? $"{nm} ({x.X},{x.Y})" : nm;
        }

        var findings = new List<ZFinding>();
        say?.Invoke($"checking {refs.Count:N0} placed objects and {navs.Count:N0} navmeshes");
        foreach (var (key, (p, sig, flags, z, cell)) in refs)
        {
            bool deleted = (flags & EspRecord.FlagDeleted) != 0, disabled = (flags & EspRecord.FlagInitiallyDisabled) != 0;
            if (z is >= -Limit and <= Limit || float.IsNaN(z)) continue;
            var winner = lo.Plugins[p].Name;
            string action;
            if (z > Limit) action = "report only: above the band (high peaks and LOD objects sit there on purpose)";
            else if (deleted) action = "report only: the winner is deleted";
            else if (XfixCommon.IsGenerated(winner)) action = $"left alone: {winner} is a generator's output (rerun the generator)";
            else action = "set z to -30000";
            findings.Add(new ZFinding("ref", key, EspRecords.SigName(sig), winner, cell, CellLabel(cell), z, z, 0, disabled, deleted, "", action));
        }
        foreach (var (key, st) in navs)
        {
            var (p, deletedNav, range, cell) = st[^1];
            var winner = lo.Plugins[p].Name;
            var stack = string.Join(">", st.Select(v => lo.Plugins[v.Plugin].Name));
            if (deletedNav)
            {
                if (!XfixLoadOrder.IsOfficial(winner))
                    findings.Add(new ZFinding("deleted navmesh", key, "NAVM", winner, cell, CellLabel(cell), 0, 0, 0, false, true, stack,
                        "report only: a deleted navmesh the game may still look for (restore it from the plugin before, or undelete in Navmesh Doctor)"));
                continue;
            }
            if (range is not { } vr || vr.Count == 0) continue;
            if (vr.Min >= -Limit && vr.Max <= Limit) continue;
            findings.Add(new ZFinding("navmesh", key, "NAVM", winner, cell, CellLabel(cell), vr.Min, vr.Max, vr.Count, false, false, stack,
                "report only: navmesh vertices are moved with Navmesh Doctor's writer (keeps the pathing data consistent)"));
        }
        findings.Sort((a, b) => string.CompareOrdinal(a.Kind, b.Kind) is var k && k != 0 ? k : a.ZMin.CompareTo(b.ZMin));
        return new ZReport(refs.Count, navs.Count, findings, unreadable);
    }

    private static string F(float v) => v.ToString("0", CultureInfo.InvariantCulture);

    public static string LogLine(XfixLoadOrder lo, ZFinding f) => f.Kind switch
    {
        "ref" => $"  {f.Sig} {lo.FormKey(f.Record)} in {f.CellLabel} ({f.Winner}): z {F(f.ZMin)}{(f.Disabled ? ", initially disabled" : "")}{(f.Deleted ? ", deleted" : "")} -> {f.Action}",
        "navmesh" => $"  NAVM {lo.FormKey(f.Record)} in {f.CellLabel} ({f.Winner}): z {F(f.ZMin)} to {F(f.ZMax)}, {f.Vertices} vertices; stack {f.Stack}",
        _ => $"  NAVM {lo.FormKey(f.Record)} in {f.CellLabel}: deleted by {f.Winner}; stack {f.Stack}",
    };

    public static List<string> CsvLines(XfixLoadOrder lo, ZReport r)
    {
        var lines = new List<string> { "Kind,Type,FormID,Winning plugin,Cell,Z min,Z max,Vertices,Initially disabled,Deleted,Stack,Action" };
        foreach (var f in r.Findings)
            lines.Add($"{XfixCommon.Csv(f.Kind)},{f.Sig},{lo.FormKey(f.Record)},{XfixCommon.Csv(f.Winner)},{XfixCommon.Csv(f.CellLabel)}," +
                      $"{F(f.ZMin)},{F(f.ZMax)},{f.Vertices},{(f.Disabled ? 1 : 0)},{(f.Deleted ? 1 : 0)},{XfixCommon.Csv(f.Stack)},{XfixCommon.Csv(f.Action)}");
        return lines;
    }

    /// <summary>houseCARL edits: Placement.Position of each ref below the band, x and y kept, z -30000 (Rob's script 3),
    /// split into parts of at most 250 masters. A ref already at -30000 gets no edit (it would not move), and neither does
    /// one whose x and y could not be read again (the edit would move it to 0,0).</summary>
    public static List<List<JsonObject>> Ops(XfixLoadOrder lo, ZReport r, Func<ulong, (float X, float Y)?> xy)
    {
        var edits = r.Findings.Where(f => f.Kind == "ref" && f.Action == "set z to -30000" && f.ZMin != -Limit)
            .Select(f => (f, Xy: xy(f.Record))).Where(x => x.Xy != null).Select(x =>
        {
            var (f, p) = (x.f, x.Xy!.Value);
            var w = lo.Plugins[lo.IndexOf(f.Winner)];
            var op = new JsonObject
            {
                ["formid"] = lo.HouseCarlId(f.Record), ["field_path"] = "Placement.Position", ["op"] = "Set",
                ["value"] = string.Create(CultureInfo.InvariantCulture, $"{p.X:R},{p.Y:R},-30000"),
            };
            return (op, (IReadOnlyCollection<string>)w.MasterNames.Append(w.Name).ToList());
        });
        return XfixCommon.SplitByMasters(edits);
    }

    /// <summary>x and y of each winning ref, read again from its winner (only for the refs the plan moves).</summary>
    public static Dictionary<ulong, (float X, float Y)> Positions(XfixLoadOrder lo, ZReport r)
    {
        var want = r.Findings.Where(f => f.Kind == "ref" && f.Action == "set z to -30000").GroupBy(f => f.Winner)
            .ToDictionary(g => g.Key, g => g.Select(f => f.Record).ToHashSet(), StringComparer.OrdinalIgnoreCase);
        var res = new Dictionary<ulong, (float, float)>();
        foreach (var (plugin, keys) in want)
        {
            var p = lo.IndexOf(plugin);
            EspRecords.Walk(lo.Plugins[p].Path, s => s == Refr || s == Achr, rec =>
            {
                var k = lo.Resolve(p, rec.FormId);
                if (keys.Contains(k) && rec.Sub(Data) is { Length: >= 12 } d)
                    res[k] = (BinaryPrimitives.ReadSingleLittleEndian(d.Span), BinaryPrimitives.ReadSingleLittleEndian(d.Span[4..]));
            });
        }
        return res;
    }

    public static string Render(XfixLoadOrder lo, ZReport r, string profile)
    {
        var sb = new StringBuilder(XfixCommon.Header(Port, "Z-Range", profile, lo.Plugins.Count));
        sb.AppendLine($"Checked {r.Refs:N0} placed objects and {r.Navmeshes:N0} navmeshes (winning versions) against the band -30,000 to +30,000.");
        sb.AppendLine();
        var refs = r.Findings.Where(f => f.Kind == "ref").ToList();
        var navs = r.Findings.Where(f => f.Kind == "navmesh").ToList();
        var dels = r.Findings.Where(f => f.Kind == "deleted navmesh").ToList();
        if (r.Findings.Count == 0) { sb.AppendLine("Nothing outside the band, so nothing needs fixing."); }
        else
        {
            sb.AppendLine($"Placed objects outside the band: {refs.Count:N0} ({refs.Count(f => f.ZMin < -Limit):N0} below, {refs.Count(f => f.ZMin > Limit):N0} above; " +
                          $"{refs.Count(f => !f.Disabled):N0} enabled, {refs.Count(f => f.Disabled):N0} initially disabled).");
            sb.AppendLine($"Navmeshes with a vertex outside the band: {navs.Count:N0} ({navs.Count(f => f.ZMin < -Limit):N0} reach below, {navs.Count(f => f.ZMin >= -Limit):N0} only above).");
            sb.AppendLine($"Deleted navmeshes that still win (non-official plugins): {dels.Count:N0}.");
            sb.AppendLine($"The patch would move {refs.Count(f => f.Action == "set z to -30000"):N0} object(s) to z -30,000. Navmeshes are reported only.");
            sb.AppendLine();
            foreach (var (title, list) in new[] { ("Placed objects", refs), ("Navmeshes", navs), ("Deleted navmeshes", dels) })
            {
                if (list.Count == 0) continue;
                sb.AppendLine($"{title} by winning plugin:");
                foreach (var g in list.GroupBy(f => f.Winner).OrderByDescending(g => g.Count()).Take(15)) sb.AppendLine($"- {g.Key}: {g.Count():N0}");
                sb.AppendLine();
            }
            sb.AppendLine("Every finding, lowest first:");
            foreach (var f in r.Findings.Take(300)) sb.AppendLine(LogLine(lo, f));
            if (r.Findings.Count > 300) sb.AppendLine($"... {r.Findings.Count - 300:N0} more in the .csv");
        }
        if (r.Unreadable.Count > 0) sb.AppendLine($"\nCould not read {r.Unreadable.Count} plugin(s): {string.Join(", ", r.Unreadable.Take(10))}");
        return sb.ToString();
    }
}
