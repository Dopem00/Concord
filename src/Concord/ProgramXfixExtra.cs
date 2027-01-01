using System.Globalization;
using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Cli;

public static partial class Program
{
    /// <summary>The xEdit ports that run without the patch / apply machinery of RunXfix: relevel (opt-in only) and udr
    /// (a method, not a static set: static initializers across partial files have no order).</summary>
    internal static bool IsXfixExtra(string port) =>
        port.Equals(RelevelGear.Port, StringComparison.OrdinalIgnoreCase) || port.Equals(UdrCheck.Port, StringComparison.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions XfixJson = new() { WriteIndented = true };

    /// <summary>concord xfix relevel --opt-in-relevel [--dry-run] [--write-plan] [--scale N] [--round-up N] [--enchanted-offset N]
    /// [--no-stats] [--include-use-all] [--include-tiered] [--no-halt] [--halt-on-no-material] [--skip-lists WORDS]
    /// [--boss-words WORDS] [--sublist-depth N] [--ledger FILE] [--plugins A;B;...] [--out DIR] [--json]
    /// | concord xfix relevel --opt-in-relevel ... --out PATCH.esp [--dry-run] [--esl] (XfixPatchWriter: the plan as a new override plugin)
    /// | concord xfix udr [--plan] [--plugins A;B;...] [--out DIR | --out PATCH.esp [--dry-run] [--esl]] [--json]
    /// | concord xfix udr verify --patch PATCH.esp [--json].
    /// Relevel Gear refuses without --opt-in-relevel (it changes game balance and is never run by default). --plugins reads
    /// those plugin files in that order instead of the workspace's profile (no workspace needed; nothing is written unless
    /// --out names a folder). Neither port edits a plugin: relevel writes a preview (and with --write-plan the houseCARL
    /// edit manifest), udr a report and with --plan the override plan; udr --out PATCH.esp writes the override plugin itself
    /// (UdrPatchWriter: a new file only, never an input; --dry-run previews it) and verifies it from disk.</summary>
    private static int RunXfixExtra(List<string> a, Dictionary<string, string> o)
    {
        var port = a.Count > 0 ? a[0].ToLowerInvariant() : "";
        if (port == UdrCheck.Port && a.Count > 1 && a[1].Equals("verify", StringComparison.OrdinalIgnoreCase)) return RunUdrVerify(o);
        if (port == RelevelGear.Port && !o.ContainsKey("opt-in-relevel"))
        {
            Console.Error.WriteLine(RelevelGear.Refusal);
            return 2;
        }
        RelevelSettings? rs = null;
        if (port == RelevelGear.Port)
        {
            rs = new RelevelSettings { DryRun = !o.ContainsKey("write-plan") || o.ContainsKey("dry-run") };
            if (!XfixDouble(o, "scale", v => rs.LevelScale = v, x => x > 0) || !XfixInt(o, "round-up", v => rs.RoundUpTo = v, x => x >= 1) ||
                !XfixInt(o, "enchanted-offset", v => rs.EnchantedOffset = v, x => x >= 0) || !XfixInt(o, "sublist-depth", v => rs.SublistDepth = v, x => x >= 1))
                return Fail("--scale takes a number above 0; --round-up and --sublist-depth a whole number from 1; --enchanted-offset one from 0");
            rs.AdjustItemStats = !o.ContainsKey("no-stats");
            rs.SkipUseAllLists = !o.ContainsKey("include-use-all");
            rs.SkipTieredUniqueLists = !o.ContainsKey("include-tiered");
            rs.HaltOnUnknownMaterial = !o.ContainsKey("no-halt");
            rs.HaltOnNoMaterial = o.ContainsKey("halt-on-no-material");
            if (o.GetValueOrDefault("skip-lists") is { } sk && sk != "true") rs.SkipListWords = sk;
            if (o.GetValueOrDefault("boss-words") is { } bw && bw != "true") rs.BossListWords = bw;
            if (o.GetValueOrDefault("ledger") is { } lf && lf != "true")
            {
                if (!File.Exists(lf)) return Fail($"--ledger: no file {lf}");
                rs.Ledger = RelevelSettings.ReadLedger(lf);
            }
        }

        void Say(string m) => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}");
        XfixLoadOrder lo;
        string where;
        string? dir = o.GetValueOrDefault("out") is { } od && od != "true" ? Path.GetFullPath(od) : null;
        // udr / relevel --out PATCH.esp / .esl: the override plugin itself, not a report folder
        string? patchOut = null;
        if (port is UdrCheck.Port or RelevelGear.Port && dir != null && Path.GetExtension(dir).ToLowerInvariant() is ".esp" or ".esl" or ".esm")
            (patchOut, dir) = (dir, null);
        if (o.GetValueOrDefault("plugins") is { } pl && pl != "true")
        {
            var paths = pl.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Path.GetFullPath).ToList();
            var missing = paths.Where(p => !File.Exists(p)).ToList();
            if (missing.Count > 0) return Fail("--plugins: no file " + string.Join(", ", missing));
            lo = XfixLoadOrder.Build(paths.Select(p => (Path.GetFileName(p), p)));
            where = $"Plugins given with --plugins ({lo.Plugins.Count})";
        }
        else
        {
            var ws = OpenWorkspace(o);
            var inst = new Instance(ws.Config.Instance);
            var profile = ws.OpenProfile(inst);
            var v = VirtualData.Build(profile, new Concord.Core.Util.RunLog { Quiet = true });
            var names = VirtualData.ActivePluginsInOrder(profile, v);
            lo = XfixLoadOrder.Build(names.Select(n => (n, v.Winner(n) is { Loose: true } w ? w.FullPath : "")), VirtualData.TakesLight(profile));
            (lo.Data, lo.Language) = (v, GameLanguage(profile.Path, inst));
            where = $"Profile: {ws.Config.Profile}";
            dir ??= XfixCommon.RunDir(Path.Combine(ws.Root, "xfix"), port);
        }
        Say($"{lo.Plugins.Count:N0} plugins");
        if (dir != null) Directory.CreateDirectory(dir);
        var json = o.ContainsKey("json");

        if (rs != null)
        {
            var m = RelevelGear.Read(lo, Say);
            var r = RelevelGear.Run(m, rs, Say);
            var js = RelevelGear.ToJson(m, r, rs);
            // --out PATCH.esp (given explicitly; without it Relevel Gear stays a preview): Concord writes the plan as a new
            // override plugin and verifies it; --dry-run previews it
            List<string>? written = null;
            var failed = false;
            if (patchOut != null)
            {
                var (pj, lines, _, bad) = WriteXfixPatch(lo, patchOut, o.ContainsKey("dry-run"), () => XfixPatchWriter.Relevel(lo, m, r, XfixEsl(o, patchOut), Say));
                if (pj == null) return Fail(lines[0]);
                js["patchWrite"] = pj;
                (written, failed) = (lines, bad);
            }
            if (dir != null)
            {
                Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "report.md"), RelevelGear.Render(m, r, rs, where));
                Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "relevel-plan.json"), js.ToJsonString(XfixJson));
                XfixCommon.WriteLines(Path.Combine(dir, "Relevel Gear - Log.txt"), RelevelGear.LogLines(m, r, rs));
                if (r.Unknown.Count > 0 || r.NoMaterial.Count > 0)
                    XfixCommon.WriteLines(Path.Combine(dir, "Relevel Gear - Needs Classification.txt"), RelevelGear.NeedsClassification(r));
                if (!rs.DryRun && !r.Halted)
                {
                    var parts = RelevelGear.Ops(m, r);
                    if (parts.Count > 0) js["manifests"] = new System.Text.Json.Nodes.JsonArray(XfixCommon.WriteOps(dir, RelevelGear.PatchBase, parts)
                        .Select(x => (System.Text.Json.Nodes.JsonNode)x.File).ToArray());
                }
            }
            if (json) Console.WriteLine(js.ToJsonString(XfixJson));
            else
            {
                Console.WriteLine(RelevelGear.Summary(r));
                if (written != null) foreach (var l in written) Console.WriteLine(l);
                else Console.WriteLine(rs.DryRun ? "Dry run: a preview only, no plugin was edited." : "Plan only: no plugin was edited; the houseCARL manifest makes a new patch when applied.");
                Console.WriteLine(RelevelGear.Alternative);
                if (dir != null) Console.WriteLine($"-> {Path.Combine(dir, "report.md")}");
            }
            if (failed)
            {
                Console.Error.WriteLine($"error: the patch written to {patchOut} did not verify (problems above); do not load it");
                return 1;
            }
            return r.Halted ? 3 : 0;
        }

        var plan = o.ContainsKey("plan") || patchOut != null;
        var u = UdrCheck.Run(lo, Say);
        var uj = UdrCheck.ToJson(lo, u, plan, patchOut != null ? Path.GetFileName(patchOut) : null);
        if (patchOut != null) return WriteUdrPatch(lo, u, uj, patchOut, o, json, dir);
        if (dir != null)
        {
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "report.md"), UdrCheck.Render(lo, u, where, plan));
            XfixCommon.WriteLines(Path.Combine(dir, "UDR.csv"), UdrCheck.CsvLines(lo, u));
            if (plan) Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "udr-plan.json"), uj.ToJsonString(XfixJson));
        }
        if (json) Console.WriteLine(UdrAnswerKeys(lo, u, uj, dir != null ? Path.Combine(dir, "report.md") : null, plan, false).ToJsonString(XfixJson));
        else
        {
            Console.WriteLine(UdrCheck.Summary(u));
            if (plan)
                foreach (var f in u.Findings.Take(50)) Console.WriteLine(UdrCheck.LogLine(lo, f));
            if (dir != null) Console.WriteLine($"-> {Path.Combine(dir, "report.md")}");
        }
        return 0;
    }

    /// <summary>udr --out PATCH.esp: refuses an unsafe path (an input, a load-order name, an existing file), builds the patch,
    /// writes it unless --dry-run and verifies it from disk. Exit 0, 1 when the written patch does not verify.</summary>
    private static int WriteUdrPatch(XfixLoadOrder lo, UdrReport u, System.Text.Json.Nodes.JsonObject uj, string patchOut, Dictionary<string, string> o,
        bool json, string? dir)
    {
        if (UdrPatchWriter.Refusal(patchOut, lo) is { } why) return Fail(why);
        var dry = o.ContainsKey("dry-run");
        var p = UdrPatchWriter.Build(lo, u, o.ContainsKey("esl") || patchOut.EndsWith(".esl", StringComparison.OrdinalIgnoreCase),
            m => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}"));
        var nothing = p.Refs.Count == 0 || p.Bytes.Length == 0;
        UdrVerifyResult? v = null;
        if (!dry && !nothing)
        {
            UdrPatchWriter.Write(patchOut, p.Bytes);
            v = UdrPatchVerifier.Verify(patchOut);
        }
        var pj = p.Json(lo, patchOut, dry || nothing);
        if (v != null) pj["verify"] = v.Json();
        uj["patchWrite"] = pj;
        if (dir != null)
        {
            Directory.CreateDirectory(dir);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "udr-patch.json"), uj.ToJsonString(XfixJson));
        }
        if (json) Console.WriteLine(UdrAnswerKeys(lo, u, uj, dir != null ? Path.Combine(dir, "udr-patch.json") : null, true, v != null).ToJsonString(XfixJson));
        else
        {
            Console.WriteLine(UdrCheck.Summary(u));
            if (nothing) Console.WriteLine($"Nothing to write: no deleted ref has a version to restore from; {patchOut} was not made.");
            foreach (var l in p.Preview(lo, patchOut, dry || nothing)) Console.WriteLine(l);
            if (v != null) foreach (var l in v.Lines()) Console.WriteLine("  " + l);
        }
        if (v is { Ok: false })
        {
            Console.Error.WriteLine($"error: the patch written to {patchOut} did not verify (problems above); do not load it");
            return 1;
        }
        return 0;
    }

    /// <summary>The keys every xfix --json answer has (XfixJsonAnswer), for the window's xEdit Checks card; udr --out
    /// PATCH.esp sets written when it wrote the plugin (its details stay under patchWrite).</summary>
    private static System.Text.Json.Nodes.JsonObject UdrAnswerKeys(XfixLoadOrder lo, UdrReport u, System.Text.Json.Nodes.JsonObject uj, string? report,
        bool plan, bool written)
    {
        var top = u.Findings.Take(20).Select(f => UdrCheck.LogLine(lo, f).Trim()).ToList();
        uj["title"] = "Deleted references (UDR)";
        uj["findings"] = u.Findings.Count;
        uj["counts"] = new System.Text.Json.Nodes.JsonObject
        {
            ["refsChecked"] = u.Refs, ["navmeshesChecked"] = u.Navmeshes, ["udrs"] = u.Udrs.Count, ["deletedNavmeshes"] = u.DeletedNavmeshes.Count, ["plugins"] = u.Plugins,
        };
        uj["items"] = new System.Text.Json.Nodes.JsonArray(top.Select(s => (System.Text.Json.Nodes.JsonNode?)s).ToArray());
        uj["more"] = Math.Max(0, u.Findings.Count - top.Count);
        uj["report"] = report;
        uj["plan"] = plan;
        uj["written"] = written;
        return uj;
    }

    /// <summary>concord xfix udr verify --patch PATCH.esp [--json]: re-reads a UDR override patch and checks it.</summary>
    private static int RunUdrVerify(Dictionary<string, string> o)
    {
        if (o.GetValueOrDefault("patch") is not { } patch || patch == "true") return Fail("usage: concord xfix udr verify --patch PATCH.esp [--json]");
        if (!File.Exists(patch)) return Fail($"no such file: {patch}");
        var v = UdrPatchVerifier.Verify(Path.GetFullPath(patch));
        if (o.ContainsKey("json")) Console.WriteLine(v.Json().ToJsonString(XfixJson));
        else foreach (var l in v.Lines()) Console.WriteLine(l);
        return v.Ok ? 0 : 1;
    }

    private static bool XfixInt(Dictionary<string, string> o, string name, Action<int> set, Func<int, bool> ok)
    {
        if (!o.TryGetValue(name, out var s)) return true;
        if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) || !ok(v)) return false;
        set(v);
        return true;
    }

    private static bool XfixDouble(Dictionary<string, string> o, string name, Action<double> set, Func<double, bool> ok)
    {
        if (!o.TryGetValue(name, out var s)) return true;
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !ok(v)) return false;
        set(v);
        return true;
    }
}
