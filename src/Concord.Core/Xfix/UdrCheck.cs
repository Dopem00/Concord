using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>One deleted reference whose deleted version wins. Kind: "ref" (a placed object: REFR, ACHR, ACRE, PGRE, PMIS,
/// PHZD, PARW, PBAR, PBEA, PCON, PFLA) or "navmesh" (a deleted NAVM: never planned here, Navmesh Doctor restores it with
/// its pathing data). Source: the last earlier plugin whose version is not deleted (the one the override is restored
/// from), "" when there is none. Plan: the steps of the safe fix, empty when it is left alone (Action says why).</summary>
public sealed record UdrFinding(string Kind, ulong Record, string Sig, string Winner, string Source, ulong Cell, string CellLabel,
    ulong World, string WorldLabel, bool Persistent, uint FlagsFrom, uint FlagsTo, float[]? Position, bool HadEnableParent,
    string Stack, List<string> Plan, string Action);

public sealed record UdrReport(int Refs, int Navmeshes, List<UdrFinding> Findings, List<string> Unreadable)
{
    public List<UdrFinding> Udrs => Findings.Where(f => f.Kind == "ref").ToList();
    public List<UdrFinding> DeletedNavmeshes => Findings.Where(f => f.Kind == "navmesh").ToList();
    public int Plugins => Findings.Where(f => f.Kind == "ref").Select(f => f.Winner).Distinct(StringComparer.OrdinalIgnoreCase).Count();
}

/// <summary>Read side of xEdit's Undelete and Disable References (UDR; the Quick Auto Clean feature, ElminsterAU and the
/// xEdit team): a placed object deleted by a plugin can crash the game when something else still points at it, so xEdit
/// undeletes it, marks it Initially Disabled and sinks it below the world. Concord reads every plugin in load order, finds
/// each reference whose WINNING version is deleted and plans the same fix as an override in a new Concord plugin: restore
/// the record from the last earlier version that is not deleted, set Initially Disabled (0x00000800), clear its Enable
/// Parent (a disabled ref must not be re-enabled by its parent) and move z to -30,000 (x and y kept). The original plugins
/// are never edited; the plan is a preview. Deleted navmeshes are listed apart: setting their vertices to -30,000 breaks
/// the pathing data (NVNM / NVPP), so they go to Navmesh Doctor.</summary>
public static class UdrCheck
{
    public const string Port = "udr", PatchBase = "Concord - UDR Override Patch";
    public const string Credit = "Undelete and Disable References is xEdit's Quick Auto Clean feature (ElminsterAU and the xEdit team); " +
                                 "Concord re-implements the read side and the plan on its own plugin reader.";
    public const float SinkZ = -30000f;

    public static readonly string[] RefSigs = ["REFR", "ACHR", "ACRE", "PGRE", "PMIS", "PHZD", "PARW", "PBAR", "PBEA", "PCON", "PFLA"];
    private static readonly HashSet<uint> RefSet = RefSigs.Select(EspRecords.Sig).ToHashSet();
    private static readonly uint Navm = EspRecords.Sig("NAVM"), Cell = EspRecords.Sig("CELL"), Wrld = EspRecords.Sig("WRLD"),
        Data = EspRecords.Sig("DATA"), Edid = EspRecords.Sig("EDID"), Xclc = EspRecords.Sig("XCLC"), Xesp = EspRecords.Sig("XESP");

    private struct Version
    {
        public int Plugin;
        public uint Sig, Flags;
        public bool Deleted, Xesp, Persistent;
        public float[]? Pos;
        public ulong Cell, World;
    }

    private sealed class Stack
    {
        public Version Last;
        /// <summary>The last version that is not deleted (Plugin -1 = none yet).</summary>
        public Version Live = new() { Plugin = -1 };
        public List<int> Plugins = [];
    }

    public static UdrReport Run(XfixLoadOrder lo, Action<string>? say = null)
    {
        var stacks = new Dictionary<ulong, Stack>();
        var labels = new Dictionary<ulong, (string Edid, int X, int Y, bool Grid)>();
        var unreadable = new List<string>();
        int refs = 0, navs = 0;
        say?.Invoke("reading the placed objects, navmeshes, cells and worldspaces of every plugin");
        lo.Walk(s => RefSet.Contains(s) || s == Navm || s == Cell || s == Wrld, (p, r) =>
        {
            if (XfixCommon.IsPortPatch(lo.Plugins[p].Name)) return;
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            if (r.Sig == Cell || r.Sig == Wrld)
            {
                var edid = r.Text(Edid);
                var old = labels.GetValueOrDefault(key);
                var grid = r.Sub(Xclc) is { Length: >= 8 } g
                    ? (BinaryPrimitives.ReadInt32LittleEndian(g.Span), BinaryPrimitives.ReadInt32LittleEndian(g.Span[4..]), true)
                    : (old.X, old.Y, old.Grid);
                labels[key] = (edid.Length > 0 ? edid : old.Edid ?? "", grid.Item1, grid.Item2, grid.Item3);
                return;
            }
            if (!stacks.TryGetValue(key, out var st))
            {
                stacks[key] = st = new Stack();
                if (r.Sig == Navm) navs++; else refs++;
            }
            var v = new Version
            {
                Plugin = p, Sig = r.Sig, Flags = r.Flags, Deleted = r.Deleted, Xesp = r.Has(Xesp), Persistent = r.ChildGroup == 8,
                Pos = r.Sub(Data) is { Length: >= 24 } d ? Enumerable.Range(0, 6).Select(i => BinaryPrimitives.ReadSingleLittleEndian(d.Span[(4 * i)..])).ToArray() : null,
                Cell = r.ParentCell == 0 ? XfixLoadOrder.None : lo.Resolve(p, r.ParentCell),
                World = r.ParentWorld == 0 ? XfixLoadOrder.None : lo.Resolve(p, r.ParentWorld),
            };
            st.Last = v;
            st.Plugins.Add(p);
            if (!v.Deleted) st.Live = v;
        }, unreadable.Add);

        string Label(ulong k)
        {
            if (k == XfixLoadOrder.None) return "";
            if (!labels.TryGetValue(k, out var x)) return lo.FormKey(k);
            var nm = x.Edid.Length > 0 ? x.Edid : lo.FormKey(k);
            return x.Grid ? $"{nm} ({x.X},{x.Y})" : nm;
        }

        say?.Invoke($"checking {refs:N0} placed objects and {navs:N0} navmeshes for deleted winners");
        var findings = new List<UdrFinding>();
        foreach (var (key, st) in stacks)
        {
            if (!st.Last.Deleted) continue;
            var last = st.Last;
            var winner = lo.Plugins[last.Plugin].Name;
            var live = st.Live.Plugin >= 0 ? st.Live : (Version?)null;
            // a deleted version often carries no body: the cell, world and position come from the version it hides
            var ctx = live ?? last;
            var cell = last.Cell != XfixLoadOrder.None ? last.Cell : ctx.Cell;
            var world = last.World != XfixLoadOrder.None ? last.World : ctx.World;
            var stack = string.Join(">", st.Plugins.Select(i => lo.Plugins[i].Name));
            if (last.Sig == Navm)
            {
                findings.Add(new UdrFinding("navmesh", key, "NAVM", winner, live is { } ln ? lo.Plugins[ln.Plugin].Name : "", cell, Label(cell), world,
                    Label(world), false, last.Flags, last.Flags, null, false, stack, [],
                    "flagged for Navmesh Doctor: a deleted navmesh is restored with its pathing data (NVNM / NVPP), never by moving its vertices to -30000"));
                continue;
            }
            var flagsTo = (last.Flags & ~EspRecord.FlagDeleted) | EspRecord.FlagInitiallyDisabled;
            var plan = new List<string>();
            string action;
            if (XfixCommon.IsGenerated(winner)) action = $"left alone: {winner} is a generator's output (rerun the generator)";
            else if (live is not { } src) action = "report only: no earlier version to restore from (the plugin that made it also deletes it)";
            else
            {
                flagsTo = (src.Flags & ~EspRecord.FlagDeleted) | EspRecord.FlagInitiallyDisabled;
                plan.Add($"undelete: restore the record from {lo.Plugins[src.Plugin].Name} into the override");
                plan.Add("set Initially Disabled (0x00000800)");
                if (src.Xesp) plan.Add("clear Enable Parent (XESP)");
                if (src.Pos != null) plan.Add("move z to -30000 (x and y kept)");
                action = OverrideAction(PatchBase + ".esp");
            }
            findings.Add(new UdrFinding("ref", key, EspRecords.SigName(last.Sig), winner, live is { } l2 ? lo.Plugins[l2.Plugin].Name : "",
                cell, Label(cell), world, Label(world), ctx.Persistent, last.Flags, flagsTo, ctx.Pos, live?.Xesp ?? false, stack, plan, action));
        }
        findings.Sort((a, b) => string.CompareOrdinal(a.Kind, b.Kind) is var k && k != 0 ? k
            : lo.IndexOf(a.Winner).CompareTo(lo.IndexOf(b.Winner)) is var w && w != 0 ? w : a.Record.CompareTo(b.Record));
        return new UdrReport(refs, navs, findings, unreadable);
    }

    /// <summary>The action of a planned ref: an override in the named patch file (a file name, not a path).</summary>
    public static string OverrideAction(string patchFile) => "override in " + patchFile;

    public static string Summary(UdrReport r)
    {
        var udr = r.Udrs;
        var nav = r.DeletedNavmeshes.Count;
        if (udr.Count == 0 && nav == 0) return $"No deleted references win: 0 UDRs among {r.Refs:N0} placed objects and {r.Navmeshes:N0} navmeshes, nothing to fix.";
        return $"{udr.Count:N0} deleted refs (UDRs) across {r.Plugins:N0} plugins; {nav:N0} deleted NAVMs flagged for Navmesh Doctor" +
               $" ({udr.Count(f => f.Plan.Count > 0):N0} planned as overrides, {udr.Count(f => f.Plan.Count == 0):N0} left alone).";
    }

    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    public static string LogLine(XfixLoadOrder lo, UdrFinding f)
    {
        var where = f.CellLabel.Length > 0 ? $" in {f.CellLabel}{(f.WorldLabel.Length > 0 ? " / " + f.WorldLabel : "")}" : "";
        return f.Kind == "navmesh"
            ? $"  NAVM {lo.FormKey(f.Record)}{where}: deleted by {f.Winner}; stack {f.Stack} -> {f.Action}"
            : $"  {f.Sig} {lo.FormKey(f.Record)}{where}: deleted by {f.Winner}{(f.Source.Length > 0 ? $", restored from {f.Source}" : "")} -> " +
              (f.Plan.Count > 0 ? string.Join("; ", f.Plan) : f.Action);
    }

    public static List<string> CsvLines(XfixLoadOrder lo, UdrReport r)
    {
        var lines = new List<string> { "Kind,Type,FormID,Winning plugin,Restored from,Cell,Worldspace,Persistent,Flags from,Flags to,Stack,Action" };
        foreach (var f in r.Findings)
            lines.Add($"{XfixCommon.Csv(f.Kind)},{f.Sig},{lo.FormKey(f.Record)},{XfixCommon.Csv(f.Winner)},{XfixCommon.Csv(f.Source)},{XfixCommon.Csv(f.CellLabel)}," +
                      $"{XfixCommon.Csv(f.WorldLabel)},{(f.Persistent ? 1 : 0)},{f.FlagsFrom:X8},{f.FlagsTo:X8},{XfixCommon.Csv(f.Stack)},{XfixCommon.Csv(f.Plan.Count > 0 ? string.Join("; ", f.Plan) : f.Action)}");
        return lines;
    }

    /// <summary>The override plan as data: per planned ref the record, where it is restored from, the flags before and
    /// after, the position with z -30000 and the steps; deleted navmeshes listed for Navmesh Doctor. originalsEdited is
    /// always false: the plan targets a new Concord plugin. patchFile names that plugin (udr --out PATCH.esp passes its file
    /// name); null keeps the default plan file.</summary>
    public static JsonObject ToJson(XfixLoadOrder lo, UdrReport r, bool plan, string? patchFile = null)
    {
        patchFile ??= PatchBase + ".esp";
        JsonNode Item(UdrFinding f)
        {
            var o = new JsonObject
            {
                ["formId"] = lo.FormKey(f.Record), ["housecarlId"] = lo.HouseCarlId(f.Record), ["sig"] = f.Sig, ["winner"] = f.Winner,
                ["source"] = f.Source, ["cell"] = f.CellLabel, ["worldspace"] = f.WorldLabel, ["persistent"] = f.Persistent,
                ["stack"] = f.Stack, ["action"] = f.Kind == "ref" && f.Plan.Count > 0 ? OverrideAction(patchFile) : f.Action,
            };
            if (f.Kind == "ref" && plan && f.Plan.Count > 0)
            {
                o["flagsFrom"] = f.FlagsFrom.ToString("X8");
                o["flagsTo"] = f.FlagsTo.ToString("X8");
                o["initiallyDisabled"] = (f.FlagsTo & EspRecord.FlagInitiallyDisabled) != 0;
                o["clearEnableParent"] = f.HadEnableParent;
                if (f.Position is { } p)
                {
                    o["positionFrom"] = new JsonArray(p[0], p[1], p[2]);
                    o["positionTo"] = new JsonArray(p[0], p[1], SinkZ);
                }
                o["steps"] = new JsonArray(f.Plan.Select(s => (JsonNode)s).ToArray());
            }
            return o;
        }
        return new JsonObject
        {
            ["port"] = Port,
            ["credit"] = Credit,
            ["summary"] = Summary(r),
            ["refsChecked"] = r.Refs,
            ["navmeshesChecked"] = r.Navmeshes,
            ["udrs"] = r.Udrs.Count,
            ["plugins"] = r.Plugins,
            ["deletedNavmeshes"] = r.DeletedNavmeshes.Count,
            ["originalsEdited"] = false,
            ["patch"] = plan ? patchFile : null,
            ["refs"] = new JsonArray(r.Udrs.Select(Item).ToArray()),
            ["navmeshes"] = new JsonArray(r.DeletedNavmeshes.Select(Item).ToArray()),
            ["unreadable"] = new JsonArray(r.Unreadable.Select(u => (JsonNode)u).ToArray()),
        };
    }

    public static string Render(XfixLoadOrder lo, UdrReport r, string where, bool plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Deleted references (concord xfix {Port})");
        sb.AppendLine();
        sb.AppendLine($"{where}, {lo.Plugins.Count:N0} plugins. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        sb.AppendLine();
        sb.AppendLine($"Credit: {Credit}");
        sb.AppendLine();
        sb.AppendLine(Summary(r));
        sb.AppendLine();
        if (r.Findings.Count > 0)
        {
            sb.AppendLine("A deleted placed object can crash the game when something still points at it. The safe fix (xEdit's UDR) keeps the record " +
                          "but disables it and sinks it out of sight. Concord never edits the plugins themselves: " +
                          (plan ? $"the plan below targets a new override plugin, {PatchBase}.esp (a preview; nothing was written)."
                              : "run again with --plan for the override plan."));
            sb.AppendLine();
            foreach (var (title, list) in new[] { ("Deleted refs by winning plugin", r.Udrs), ("Deleted navmeshes by winning plugin (for Navmesh Doctor)", r.DeletedNavmeshes) })
            {
                if (list.Count == 0) continue;
                sb.AppendLine(title + ":");
                foreach (var g in list.GroupBy(f => f.Winner).OrderByDescending(g => g.Count()).Take(20)) sb.AppendLine($"- {g.Key}: {g.Count():N0}");
                sb.AppendLine();
            }
            sb.AppendLine("Every finding:");
            foreach (var f in r.Findings.Take(300)) sb.AppendLine(LogLine(lo, f));
            if (r.Findings.Count > 300) sb.AppendLine($"... {r.Findings.Count - 300:N0} more in the .csv");
        }
        if (r.Unreadable.Count > 0) sb.AppendLine($"\nCould not read {r.Unreadable.Count} plugin(s): {string.Join(", ", r.Unreadable.Take(10))}");
        return sb.ToString();
    }
}
