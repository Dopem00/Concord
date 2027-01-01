using Concord.Core.Mo2;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Cli;

public static partial class Program
{
    /// <summary>concord xfix missing-assets | stacked-duplicates | invalid-keywords | npc-gear-duplicates | z-range [--plan] [--apply [--dry-run]]
    /// [--out DIR | --out PATCH.esp [--dry-run] [--esl]] [--plugins A;B;...] [--json] [--no-nif-textures] [--all-winners] - the
    /// xEdit script ports (Duke's Sloppy xEdit Utility Package), read from the plugin files. Default = report:
    /// xfix\&lt;port&gt;\&lt;stamp&gt;\ gets report.md, the CSV in the script's own columns and the script's log lines. --plan (the
    /// ones that fix) adds the houseCARL edit manifest(s) "&lt;Patch&gt;.ops.json"; --apply hands them to houseCARL, which writes a
    /// NEW plugin into a NEW mod folder that does nothing until it is enabled in MO2 (--dry-run: houseCARL checks every edit
    /// and writes nothing). --out PATCH.esp writes the same planned edits with Concord itself (XfixPatchWriter, no houseCARL)
    /// into that NEW file only, never over an input, and verifies it from disk (--dry-run previews it and writes nothing).
    /// --plugins reads those plugin files in that order instead of the workspace's profile (ws null; report files only when
    /// --out names a folder). Missing Assets only reports.</summary>
    private static int RunXfix(Workspace? ws, List<string> a, Dictionary<string, string> o)
    {
        var port = a.Count > 0 ? XfixPortName(a[0]) : "";
        if (!XfixCommon.Ports.ContainsKey(port))
            return Fail("usage: concord xfix missing-assets | stacked-duplicates | invalid-keywords | npc-gear-duplicates | z-range [--plan] [--apply [--dry-run]] [--out DIR | --out PATCH.esp [--dry-run] [--esl]]");
        var apply = o.ContainsKey("apply");
        // --out PATCH.esp / .esl: Concord writes the patch plugin itself, not a report folder
        string? patchOut = o.GetValueOrDefault("out") is { } po && po != "true" && Path.GetExtension(po).ToLowerInvariant() is ".esp" or ".esl" or ".esm"
            ? Path.GetFullPath(po) : null;
        var plan = apply || o.ContainsKey("plan") || patchOut != null;
        if (plan && port == MissingAssets.Port) return Fail("Missing Assets is a report only: it has no patch (drop --plan / --apply / --out PATCH.esp)");
        if (apply && patchOut != null) return Fail("pick one: --apply hands the plan to houseCARL, --out PATCH.esp writes it with Concord itself");
        // --json (Concord Desktop's xEdit Checks card): one object on stdout (XfixJsonAnswer); the plain lines go to stderr
        var json = o.ContainsKey("json");
        var said = json ? Console.Error : Console.Out;
        void Say(string m) => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}");
        XfixLoadOrder lo;
        string where;
        VirtualData? vd = null;
        if (ws == null)
        {
            if (port == MissingAssets.Port) return Fail("Missing Assets reads the game's meshes and textures through MO2: drop --plugins");
            if (apply) return Fail("--apply goes through houseCARL and the workspace's MO2 instance: drop --plugins, or write with --out PATCH.esp");
            if (o.GetValueOrDefault("plugins") is not { } pl || pl == "true") return Fail("--plugins takes the plugin files, in load order (A;B;...)");
            var paths = pl.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Path.GetFullPath).ToList();
            var absent = paths.Where(p => !File.Exists(p)).ToList();
            if (absent.Count > 0) return Fail("--plugins: no file " + string.Join(", ", absent));
            lo = XfixLoadOrder.Build(paths.Select(p => (Path.GetFileName(p), p)));
            where = $"Plugins given with --plugins ({lo.Plugins.Count})";
            Say($"{lo.Plugins.Count:N0} plugins");
        }
        else
        {
            var inst = new Instance(ws.Config.Instance);
            var profile = ws.OpenProfile(inst);
            var v = vd = VirtualData.Build(profile, new Concord.Core.Util.RunLog { Quiet = true });
            var names = VirtualData.ActivePluginsInOrder(profile, v);
            lo = XfixLoadOrder.Build(names.Select(n => (n, v.Winner(n) is { Loose: true } w ? w.FullPath : "")), VirtualData.TakesLight(profile));
            (lo.Data, lo.Language) = (v, GameLanguage(profile.Path, inst));
            where = ws.Config.Profile;
            var missing = names.Count - lo.Plugins.Count;
            Say($"{lo.Plugins.Count:N0} active plugins{(missing > 0 ? $" ({missing} with no readable file left out)" : "")}");
        }
        string? dir = o.GetValueOrDefault("out") is { } outDir && outDir != "true" && patchOut == null ? Path.GetFullPath(outDir)
            : ws != null ? XfixCommon.RunDir(Path.Combine(ws.Root, "xfix"), port) : null;
        if (dir != null) Directory.CreateDirectory(dir);
        // report files go to the run folder; with --plugins and no folder there is none (stdout / --json only)
        void Lines(string file, IEnumerable<string> lines) { if (dir != null) XfixCommon.WriteLines(Path.Combine(dir, file), lines); }
        string report, title, summary;
        Func<XfixPatchPlan>? writer = null;
        System.Text.Json.Nodes.JsonObject counts;
        int findings;
        IEnumerable<string> items;
        List<List<System.Text.Json.Nodes.JsonObject>>? parts = null;
        string patchBase = "";
        switch (port)
        {
            case MissingAssets.Port:
            {
                var r = MissingAssets.Run(lo, vd!, new MissingSettings
                {
                    CheckNifTextures = !o.ContainsKey("no-nif-textures"), SkipOfficialWinners = !o.ContainsKey("all-winners"),
                }, Say);
                Lines("Missing Assets.csv", MissingAssets.CsvLines(lo, r));
                report = MissingAssets.Render(lo, r, where);
                (title, summary, findings) = ("Missing Assets", $"Missing Assets: {r.Records:N0} records, {r.Nifs:N0} meshes; {r.Broken:N0} BROKEN, {r.Findings.Count - r.Broken:N0} UNUSED", r.Findings.Count);
                counts = new() { ["records"] = r.Records, ["meshes"] = r.Nifs, ["broken"] = r.Broken, ["unused"] = r.Findings.Count - r.Broken };
                items = r.Findings.OrderBy(f => f.Category.StartsWith("BROKEN", StringComparison.Ordinal) ? 0 : 1)
                    .Select(f => $"{f.Category}: {f.Kind} {f.Missing} ({(f.EditorId.Length > 0 ? f.EditorId + " " : "")}[{f.Sig}] in {f.Winner})");
                break;
            }
            case StackedDuplicates.Port:
            {
                var r = StackedDuplicates.Run(lo, new StackedSettings(), Say);
                Lines("Stacked Duplicates.csv", StackedDuplicates.CsvLines(lo, r, apply && !o.ContainsKey("dry-run")));
                Lines("Stacked Duplicates.log", r.Pairs.Select(p => StackedDuplicates.LogLine(lo, p, apply && !o.ContainsKey("dry-run"))));
                report = StackedDuplicates.Render(lo, r, where, apply && !o.ContainsKey("dry-run"));
                (title, summary, findings) = ("Stacked Duplicates", $"Stacked Duplicates: {r.Refs:N0} objects in {r.Cells:N0} cells; {r.Pairs.Count:N0} stacks, {r.Left:N0} left alone, {r.ToDisable:N0} to disable", r.Pairs.Count);
                counts = new() { ["objects"] = r.Refs, ["cells"] = r.Cells, ["stacks"] = r.Pairs.Count, ["leftAlone"] = r.Left, ["toDisable"] = r.ToDisable };
                items = r.Pairs.Select(p => StackedDuplicates.LogLine(lo, p, false));
                if (plan) { parts = StackedDuplicates.Ops(lo, r); patchBase = StackedDuplicates.PatchBase; }
                writer = () => XfixPatchWriter.Stacked(lo, r, XfixEsl(o, patchOut), Say);
                break;
            }
            case NpcGearDuplicates.Port:
            {
                var ammo = 20;
                if (o.GetValueOrDefault("ammo-max") is { } am && !int.TryParse(am, out ammo)) return Fail("--ammo-max takes a number (0 leaves ammo counts alone)");
                var r = NpcGearDuplicates.Run(lo, new GearSettings
                {
                    KeepNewestMod = !o.ContainsKey("keep-oldest"), AmmoMaxCount = ammo, OneHandedExclusive = o.ContainsKey("one-handed-exclusive"),
                }, Say);
                Lines("NPC Gear Duplicates.csv", NpcGearDuplicates.CsvLines(lo, r));
                Lines("NPC Gear Duplicates.log", r.Changes.Select(c => NpcGearDuplicates.LogLine(lo, c)));
                report = NpcGearDuplicates.Render(lo, r, where);
                (title, summary, findings) = ("NPC Gear Duplicates", $"NPC Gear Duplicates: {r.Npcs:N0} NPCs ({r.TemplateSkipped:N0} template-skipped), {r.Outfits:N0} outfits, {r.Lists:N0} lists; " +
                                  $"{r.Removed:N0} removed, {r.Counts:N0} worn counts, {r.Ammo:N0} ammo stacks in {r.Records:N0} records", r.Changes.Count);
                counts = new()
                {
                    ["npcs"] = r.Npcs, ["templateSkipped"] = r.TemplateSkipped, ["outfits"] = r.Outfits, ["lists"] = r.Lists, ["removed"] = r.Removed,
                    ["wornCounts"] = r.Counts, ["ammo"] = r.Ammo, ["records"] = r.Records,
                };
                items = r.Changes.Select(c => NpcGearDuplicates.LogLine(lo, c));
                if (plan) { parts = NpcGearDuplicates.Ops(lo, r); patchBase = NpcGearDuplicates.PatchBase; }
                writer = () => XfixPatchWriter.Gear(lo, r, XfixEsl(o, patchOut), Say);
                break;
            }
            case ZRange.Port:
            {
                var r = ZRange.Run(lo, Say);
                Lines("Z-Range.csv", ZRange.CsvLines(lo, r));
                report = ZRange.Render(lo, r, where);
                (title, summary, findings) = ("Z-Range", $"Z-Range: {r.Refs:N0} objects, {r.Navmeshes:N0} navmeshes; {r.Of("ref"):N0} objects and {r.Of("navmesh"):N0} navmeshes outside +-30,000, {r.Of("deleted navmesh"):N0} deleted navmeshes win", r.Findings.Count);
                counts = new()
                {
                    ["objects"] = r.Refs, ["navmeshes"] = r.Navmeshes, ["objectsOutside"] = r.Of("ref"), ["navmeshesOutside"] = r.Of("navmesh"),
                    ["deletedNavmeshes"] = r.Of("deleted navmesh"),
                };
                items = r.Findings.Select(f => ZRange.LogLine(lo, f));
                if (plan)
                {
                    var xy = ZRange.Positions(lo, r);
                    parts = ZRange.Ops(lo, r, k => xy.TryGetValue(k, out var v) ? v : null);
                    patchBase = ZRange.PatchBase;
                }
                writer = () => XfixPatchWriter.ZRangeRefs(lo, r, XfixEsl(o, patchOut), Say);
                break;
            }
            default:
            {
                var r = InvalidKeywords.Run(lo, Say);
                Lines("Clean Invalid Keywords.csv", InvalidKeywords.CsvLines(lo, r));
                Lines("Clean Invalid Keywords.log", r.Findings.Select(f => InvalidKeywords.LogLine(lo, f)));
                report = InvalidKeywords.Render(lo, r, where);
                (title, summary, findings) = ("Invalid Keywords", $"Clean Invalid Keywords: {r.EntriesChecked:N0} entries on {r.RecordsChecked:N0} records; {r.Findings.Count:N0} bad on {r.Records:N0} records", r.Findings.Count);
                counts = new() { ["entries"] = r.EntriesChecked, ["recordsChecked"] = r.RecordsChecked, ["bad"] = r.Findings.Count, ["records"] = r.Records };
                items = r.Findings.Select(f => InvalidKeywords.LogLine(lo, f));
                if (plan) { parts = InvalidKeywords.Ops(lo, r); patchBase = InvalidKeywords.PatchBase; }
                writer = () => XfixPatchWriter.Keywords(lo, r, XfixEsl(o, patchOut), Say);
                break;
            }
        }
        said.WriteLine(summary);
        List<(string Patch, string File)> made = [];
        System.Text.Json.Nodes.JsonObject? patchWrite = null;
        var concordWrote = false;
        var verifyFailed = false;
        if (patchOut != null && writer != null)
        {
            var (pj, lines, wrote, failed) = WriteXfixPatch(lo, patchOut, o.ContainsKey("dry-run"), writer);
            if (pj == null) return Fail(lines[0]);
            (patchWrite, concordWrote, verifyFailed) = (pj, wrote, failed);
            foreach (var l in lines) said.WriteLine(l);
            report += "\n## Patch written by Concord\n\n" + string.Join("\n", lines) + "\n";
            if (dir != null) Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "patch-write.json"), pj.ToJsonString(XfixJson));
        }
        if (parts != null && dir != null)
        {
            var manifests = XfixCommon.WriteOps(dir, patchBase, parts);
            report += $"\n## Patch plan\n\n{parts.Sum(p => p.Count):N0} edit(s) in {manifests.Count} patch(es): " +
                      string.Join(", ", manifests.Select(m => m.Patch + ".esp")) + ". Each goes into its own new mod folder; enabling it is the step, unticking it is the undo.\n";
            made = manifests;
            foreach (var m in manifests) said.WriteLine($"plan: {m.File}");
            if (apply && manifests.Count > 0)
            {
                var dry = o.ContainsKey("dry-run");
                var answers = XfixCommon.Apply(manifests, dry, TimeSpan.FromMinutes(30));
                for (var i = 0; i < answers.Count; i++)
                {
                    Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, manifests[i].Patch + (dry ? ".dry-run.txt" : ".apply.txt")), answers[i]);
                    said.WriteLine($"{(dry ? "dry run" : "written")}: {manifests[i].Patch}: {answers[i].Split('\n')[0]}");
                }
                report += dry ? "\nhouseCARL checked every edit (dry run): nothing was written.\n"
                    : "\nhouseCARL wrote the patch(es) into new mod folders: enable them in MO2 (they load last), untick to undo.\n";
            }
        }
        var reportPath = dir != null ? Path.Combine(dir, "report.md") : null;
        if (reportPath != null)
        {
            Concord.Core.Util.AtomicFile.WriteAllText(reportPath, report);
            said.WriteLine($"-> {reportPath}");
        }
        if (json)
        {
            var answer = XfixJsonAnswer(port, title, summary, counts, findings, items, reportPath ?? "", plan,
                parts?.Sum(p => p.Count) ?? 0, made.Select(m => m.Patch + ".esp"), apply && !o.ContainsKey("dry-run") || concordWrote);
            if (patchWrite != null) answer["patchWrite"] = patchWrite;
            Console.WriteLine(answer.ToJsonString(XfixJson));
        }
        if (verifyFailed)
        {
            Console.Error.WriteLine($"error: the patch written to {patchOut} did not verify (problems above); do not load it");
            return 1;
        }
        return 0;
    }

    private static bool XfixEsl(Dictionary<string, string> o, string? patchOut) =>
        o.ContainsKey("esl") || patchOut != null && patchOut.EndsWith(".esl", StringComparison.OrdinalIgnoreCase);

    /// <summary>--out PATCH.esp for an xEdit port: refuses an unsafe path (an input, a load-order name, an existing file),
    /// builds the patch, writes it unless dryRun and verifies it from disk. Returns the patchWrite JSON (null with the
    /// refusal as the only line), the preview lines, whether a file was written and whether it failed to verify.</summary>
    private static (System.Text.Json.Nodes.JsonObject? Json, List<string> Lines, bool Wrote, bool Failed) WriteXfixPatch(XfixLoadOrder lo, string patchOut,
        bool dry, Func<XfixPatchPlan> build)
    {
        if (UdrPatchWriter.Refusal(patchOut, lo) is { } why) return (null, [why], false, false);
        var p = build();
        XfixPatchVerifyResult? v = null;
        if (!dry && p.Bytes.Length > 0)
        {
            UdrPatchWriter.Write(patchOut, p.Bytes);
            v = XfixPatchVerifier.Verify(patchOut, lo, p);
        }
        var lines = p.Preview(lo, patchOut, dry || p.Bytes.Length == 0);
        var pj = p.Json(lo, patchOut, dry || p.Bytes.Length == 0);
        if (v != null)
        {
            pj["verify"] = v.Json();
            lines.AddRange(v.Lines().Select(l => "  " + l));
        }
        return (pj, lines, v != null, v is { Ok: false });
    }

    /// <summary>The short names Concord Desktop's xEdit Checks card uses (xfix assets | stacked | keywords | gear | zrange);
    /// the long ones stay the CLI's own.</summary>
    internal static string XfixPortName(string word) => word.ToLowerInvariant() switch
    {
        "assets" => MissingAssets.Port,
        "stacked" => StackedDuplicates.Port,
        "keywords" => InvalidKeywords.Port,
        "gear" => NpcGearDuplicates.Port,
        "zrange" => ZRange.Port,
        var w => w,
    };

    /// <summary>xfix PORT --json: one object for the window (capability xfix-json): the port, its plain title, the summary
    /// line, the counts, how many findings, the first 20 as their log lines (more: how many were left out), the report, and
    /// with --plan the patches the plan would make (edits: planned edits). originalsEdited is always false: a plan targets
    /// a new Concord plugin, and only --apply on the command line writes it (written).</summary>
    internal static System.Text.Json.Nodes.JsonObject XfixJsonAnswer(string port, string title, string summary, System.Text.Json.Nodes.JsonObject counts,
        int findings, IEnumerable<string> items, string report, bool plan, int edits, IEnumerable<string> patches, bool written)
    {
        var top = items.Take(20).Select(s => s.Trim()).ToList();
        return new System.Text.Json.Nodes.JsonObject
        {
            ["port"] = port,
            ["title"] = title,
            ["credit"] = XfixCommon.Ports.TryGetValue(port, out var c) ? c.Credit : null,
            ["summary"] = summary,
            ["counts"] = counts,
            ["findings"] = findings,
            ["items"] = new System.Text.Json.Nodes.JsonArray(top.Select(s => (System.Text.Json.Nodes.JsonNode?)s).ToArray()),
            ["more"] = Math.Max(0, findings - top.Count),
            ["report"] = report,
            ["plan"] = plan,
            ["edits"] = edits,
            ["patches"] = new System.Text.Json.Nodes.JsonArray(patches.Select(p => (System.Text.Json.Nodes.JsonNode?)p).ToArray()),
            ["originalsEdited"] = false,
            ["written"] = written,
        };
    }
}
