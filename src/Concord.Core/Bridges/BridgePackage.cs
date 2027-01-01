using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.HouseCarl;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Deliver;
using Concord.Core.Papyrus;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Bridges;

public sealed class BridgeBuild
{
    public List<BridgeResult> Results { get; } = [];
    public List<string> Problems { get; } = [];
    /// <summary>Script -> compiler errors (empty = compiled and verified).</summary>
    public Dictionary<string, List<string>> Compiled { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string Dir { get; set; } = "";
    /// <summary>Pre-Beta 25 files carried into the layer (decisions\skyrimnet\migrate.txt) and where they went.</summary>
    public List<(SnLegacy Legacy, string Target)> Migrated { get; } = [];
    public List<string> Notes { get; } = [];
    /// <summary>Everything chosen was built: no problem, every script compiled and verified, something to install, and no
    /// chosen bridge broken (a bridge whose mod is not in this profile is simply not applicable).</summary>
    public bool Ok => Problems.Count == 0 && Compiled.Values.All(e => e.Count == 0) && (Results.Any(r => r.Ready) || Migrated.Count > 0) &&
                      !Results.Any(r => r.Status is "broken" or "unreadable");
}

/// <summary>Builds the selected bridges into staging\bridges (S9: compile, package as an ESL) and installs them.
/// The package is one MO2 mod: "Concord Bridges.esp" (ESL, made by houseCARL) holding the quest CB_BridgesQuest, which
/// carries every bridge script; the compiled scripts; and the SkyrimNet layer external\concord.bridges with one action
/// file per bridge action. Rebuilding re-creates the quest at the FormID it already has (houseCARL into=), so saves keep
/// their quest.</summary>
public static class BridgePackage
{
    public const string PatchName = "Concord Bridges";
    public static string PluginFile => PatchName + ".esp";
    private const string LayerRel = "SKSE/Plugins/SkyrimNet/external/" + BridgeGen.LayerId;

    public static string StagingDir(Workspace ws) => Path.Combine(ws.StagingDir, "bridges");
    private static string HeadersDir(Workspace ws) => Path.Combine(ws.StagingDir, "bridges-headers");

    public static string Generator =>
        $"Concord {(System.Reflection.Assembly.GetEntryAssembly() ?? typeof(BridgePackage).Assembly).GetName().Version?.ToString(3) ?? "?"}";

    /// <summary>Action names SkyrimNet already has, apart from Concord's own layer and the last build's actions (so a
    /// rebuild never collides with itself).</summary>
    public static HashSet<string> ExistingActions(Workspace ws, SnState st, SnLog? log)
    {
        var ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var built = Path.Combine(StagingDir(ws), LayerRel.Replace('/', Path.DirectorySeparatorChar), "actions");
        if (Directory.Exists(built)) foreach (var f in Directory.EnumerateFiles(built, "*.yaml")) ours.Add(Path.GetFileNameWithoutExtension(f));
        var files = st.Entries.Where(e => e.Root == "actions").ToList();
        foreach (var e in files.Where(e => e.Winner.Layer.Equals(BridgeGen.LayerId, StringComparison.OrdinalIgnoreCase))) ours.Add(SnContent.Stem(e.Path));
        var set = files.Where(e => !e.Winner.Layer.Equals(BridgeGen.LayerId, StringComparison.OrdinalIgnoreCase))
            .Select(e => SnContent.Stem(e.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (log != null) foreach (var a in log.Actions.Keys.Where(a => !ours.Contains(a))) set.Add(a);
        return set;
    }

    public static List<BridgeResult> Check(Workspace ws, MapContext ctx, SnLog? log, HouseCarlClient? hc, bool selectedOnly, SnState? st = null)
    {
        var guards = BridgeGuards.Load(ws);
        st ??= SnContent.Resolve(ctx.Data);
        var existing = ExistingActions(ws, st, log);
        var specs = selectedOnly ? BridgeSpecs.Selected(ws) : BridgeSpecs.All(ws);
        var chronicle = Chronicle.ChronicleSpecs.All(ws).Where(x => !x.Spec.Type.StartsWith('!'))
            .ToDictionary(x => x.Spec.Type, x => x.Spec.Roles.Keys.ToList(), StringComparer.OrdinalIgnoreCase);
        var results = specs.Select(s => BridgeCheck.Run(s.Spec, s.File, s.Source, ctx, guards, log, existing, hc, chronicle)).ToList();
        // two specs must not define the same action
        foreach (var g in results.SelectMany(r => r.Spec.Actions.Select(a => (r, a.Name))).GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            foreach (var (r, _) in g) { r.Errors.Add($"action '{g.Key}' is also defined by {string.Join(", ", g.Where(x => x.r != r).Select(x => x.r.Spec.Id))}"); r.Status = "broken"; }
        // a bridge's texts must not contradict the world rules (SnWorldCheck: code decides what it can, Claude's verdicts the rest)
        var world = SnWorldCheck.ForChecks(ws, st);
        foreach (var r in results.Where(r => r.Status is "ready" or "broken"))
            if (SnWorldCheck.Apply(world, "bridge", r.Spec.Id, r.Source, r.Errors, r.Warnings, r.Notes)) r.Status = "broken";
        return results;
    }

    /// <summary>Checks, generates, compiles and stages every selected bridge and the chosen pre-Beta 25 files. Writes
    /// nothing outside the workspace.</summary>
    public static BridgeBuild Build(Workspace ws, MapContext ctx, Instance inst, SnLog? log, HouseCarlClient? hc, RunLog runLog)
    {
        var b = new BridgeBuild { Dir = StagingDir(ws) };
        var look = LookAt(ws, ctx.Data);
        var st = SnContent.Resolve(ctx.Data);
        b.Results.AddRange(Check(ws, ctx, log, hc, selectedOnly: true, st));
        var ready = b.Results.Where(r => r.Ready).ToList();
        foreach (var d in new[] { b.Dir, HeadersDir(ws) }) if (Directory.Exists(d)) Directory.Delete(d, true);
        var records = Path.Combine(ws.StagingDir, "bridges-plugin.json");
        if (File.Exists(records)) File.Delete(records);
        if (File.Exists(Package.BasisFile(ws.StagingDir))) File.Delete(Package.BasisFile(ws.StagingDir));
        Directory.CreateDirectory(b.Dir);
        if (ready.Count == 0 && BridgeMigrate.Chosen(ws).Count == 0)
        {
            b.Problems.Add("nothing to build: no bridge is ready and no pre-Beta 25 file is chosen for migration");
            WriteReport(b, ws);
            return b;
        }

        if (ready.Count > 0)
        {
            var exe = PapyrusCompiler.CompilerExe(inst);
            var stock = PapyrusCompiler.FindStock(inst, ctx.Data);
            if (exe == null) b.Problems.Add($"PapyrusCompiler.exe not found in {Path.Combine(inst.GamePath, "Papyrus Compiler")} (it ships with the Creation Kit)");
            b.Problems.AddRange(stock.Problems);
            var headers = BridgeGen.Headers(ready, ctx, stock, b.Problems);
            look.Scripts(ctx.Data, headers.Keys, Package.HouseCarlFolder);
            Directory.CreateDirectory(HeadersDir(ws));
            foreach (var (name, text) in headers) Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(HeadersDir(ws), name), text, new UTF8Encoding(false));
            if (b.Problems.Count > 0) { WriteReport(b, ws); return b; }

            var src = Path.Combine(b.Dir, "Source", "Scripts");
            var pexDir = Path.Combine(b.Dir, "Scripts");
            Directory.CreateDirectory(src);
            var imports = new[] { HeadersDir(ws) }.Concat(stock.Dirs).ToList();
            foreach (var r in ready)
            {
                var psc = Path.Combine(src, r.Script + ".psc");
                Concord.Core.Util.AtomicFile.WriteAllText(psc, BridgeGen.Psc(r, Generator), new UTF8Encoding(false));
                var c = PapyrusCompiler.Compile(exe!, psc, pexDir, imports, stock.Flags!);
                var errors = new List<string>(c.Errors);
                if (c.Ok) errors.AddRange(VerifyPex(c.Pex!, r));
                b.Compiled[r.Script] = errors;
                runLog.Info(errors.Count == 0 ? $"compiled {r.Script}" : $"{r.Script}: {string.Join("; ", errors)}");
            }
        }

        // the SkyrimNet layer: one action file per action of every bridge that compiled, plus the migrated files
        var good = ready.Where(r => b.Compiled.GetValueOrDefault(r.Script)?.Count == 0).ToList();
        var layer = Path.Combine(b.Dir, LayerRel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(layer);
        foreach (var r in good)
            foreach (var a in r.Spec.Actions)
            {
                Directory.CreateDirectory(Path.Combine(layer, "actions"));
                Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(layer, "actions", a.Name + ".yaml"), BridgeGen.ActionYaml(r, a, Generator), new UTF8Encoding(false));
            }
        b.Migrated.AddRange(BridgeMigrate.Stage(ws, ctx, st, layer, b.Notes));
        foreach (var (l, _) in b.Migrated) look.Data(ctx.Data, SnContent.Root + l.File, Package.HouseCarlFolder);
        foreach (var (l, target) in b.Migrated)
            if (good.SelectMany(r => r.Spec.Actions).Any(a => target.Equals($"actions/{a.Name}.yaml", StringComparison.OrdinalIgnoreCase)))
                b.Problems.Add($"migrated {BridgeMigrate.Key(l)} lands on {target}, which a bridge action also writes");
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(layer, "manifest.json"),
            BridgeGen.Manifest(good, b.Migrated.Select(m => (m.Legacy.Mod, ctx.PluginsOf(m.Legacy.Mod).FirstOrDefault())).ToList(),
                "houseCARL - " + PatchName, PluginFile, st.BaseVersion ?? "0.25.0", Generator), new UTF8Encoding(false));
        // what houseCARL writes into the plugin at install (the same op shapes as the hand-built bridges in this setup)
        Json.Write(records, PluginRecords(good));
        look.Save(Package.BasisFile(ws.StagingDir));
        WriteReport(b, ws);
        return b;
    }

    /// <summary>What a build reads first: the chosen bridges and the plugins they are for. The scripts they call follow once
    /// they are known.</summary>
    internal static FreshLook LookAt(Workspace ws, Vfs.VirtualData v)
    {
        var look = new FreshLook();
        look.File("the bridges you chose", BridgeSpecs.ChosenFile(ws));
        look.File("the older files you chose", BridgeMigrate.ChosenFile(ws));
        foreach (var (spec, file, _) in BridgeSpecs.Selected(ws))
        {
            look.File("bridge " + spec.Id, file);
            if (!string.IsNullOrEmpty(spec.Plugin)) look.Data(v, spec.Plugin, Package.HouseCarlFolder);
        }
        return look;
    }

    /// <summary>The compiled script really has each Execute function with the signature the action file maps.</summary>
    private static List<string> VerifyPex(string pexPath, BridgeResult r)
    {
        var errs = new List<string>();
        var pex = Pex.Read(pexPath);
        if (!pex.Name.Equals(r.Script, StringComparison.OrdinalIgnoreCase)) errs.Add($"compiled script is named {pex.Name}");
        if (!string.Equals(pex.Parent, "Quest", StringComparison.OrdinalIgnoreCase)) errs.Add($"compiled script extends {pex.Parent}, not Quest");
        foreach (var a in r.Spec.Actions)
        {
            var f = pex.Functions.FirstOrDefault(x => x.Name.Equals(a.Name + "_Execute", StringComparison.OrdinalIgnoreCase) && x.State is null or "");
            if (f == null) { errs.Add($"{a.Name}_Execute missing from the compiled script"); continue; }
            var want = new[] { "Actor" }.Concat(a.Params.Select(p => p.Type.ToLowerInvariant() switch
                { "actor" => "Actor", "int" => "Int", "float" => "Float", "bool" => "Bool", _ => "String" })).ToList();
            if (!f.Params.Select(p => p.Type).SequenceEqual(want, StringComparer.OrdinalIgnoreCase))
                errs.Add($"{a.Name}_Execute takes ({string.Join(", ", f.Params.Select(p => p.Type))}), the action maps ({string.Join(", ", want)})");
        }
        return errs;
    }

    /// <summary>The bridges quest. With no bridge it is kept (scripts removed, the FormID stays) so a save that has it
    /// keeps a valid quest.</summary>
    private static JsonArray PluginRecords(IEnumerable<BridgeResult> good)
    {
        var ops = new JsonArray(
            new JsonObject { ["field_path"] = "Name", ["value"] = PatchName },
            new JsonObject { ["field_path"] = "Flags", ["value"] = "StartGameEnabled" },
            new JsonObject { ["field_path"] = "Priority", ["value"] = "0" });
        var scripts = good.Select(r => (JsonNode)new JsonObject
        {
            ["path"] = "Scripts", ["verb"] = "Add",
            ["compose"] = new JsonObject { ["type"] = "ScriptEntry", ["fields"] = new JsonObject { ["Name"] = r.Script, ["Flags"] = "Local" } },
        }).ToArray();
        if (scripts.Length > 0)
            ops.Add(new JsonObject
            {
                ["field_path"] = "VirtualMachineAdapter",
                ["compose"] = new JsonObject { ["type"] = "QuestAdapter", ["sets"] = new JsonArray(scripts) },
            });
        return [new JsonObject { ["record_type"] = "Quest", ["editorid"] = BridgeGen.QuestEditorId, ["ops"] = ops }];
    }

    private static void WriteReport(BridgeBuild b, Workspace ws)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Bridges - build {DateTime.Now:yyyy-MM-dd HH:mm}").AppendLine();
        sb.AppendLine("Install with 'concord bridge install' (MO2 and the game closed). Every bridge is UNTESTED until it has run once in game: watch the Papyrus log for '[Concord bridge <id>]' lines.").AppendLine();
        foreach (var p in b.Problems) sb.AppendLine($"- PROBLEM: {p}");
        foreach (var r in b.Results)
        {
            var compiled = b.Compiled.TryGetValue(r.Script, out var e) ? (e.Count == 0 ? "compiled and verified" : "COMPILE FAILED: " + string.Join("; ", e)) : "not compiled";
            sb.AppendLine().AppendLine($"## {r.Spec.Id} - {r.Spec.Title} ({r.Source}) - {r.Status}{(r.Ready ? "; " + compiled : "")}");
            sb.AppendLine($"- target: {r.Spec.Plugin}{(r.Mod != null ? $" ({r.Mod})" : "")}; script {r.Script}; why: {r.Spec.Why}");
            foreach (var a in r.Spec.Actions)
                sb.AppendLine($"- action **{a.Name}**: guards {string.Join(", ", (r.Guards.GetValueOrDefault(a.Name) ?? []).Select(g => g.Name))}; " +
                              $"{(r.Eligibility.GetValueOrDefault(a.Name)?.Count ?? 0)} eligibility conditions; {a.Unless.Count} script checks; {a.Do.Count} steps");
            foreach (var x in r.Errors) sb.AppendLine($"- ERROR: {x}");
            foreach (var x in r.Warnings) sb.AppendLine($"- warning: {x}");
            foreach (var x in r.Notes) sb.AppendLine($"- note: {x}");
            if (r.Spec.Test != null) sb.AppendLine($"- test in game: {r.Spec.Test}");
        }
        if (b.Migrated.Count > 0 || b.Notes.Count > 0)
        {
            sb.AppendLine().AppendLine($"## Pre-Beta 25 files carried into the layer ({b.Migrated.Count})");
            sb.AppendLine("Copied byte for byte from the mod (which SkyrimNet no longer reads there). Run 'concord skyrimnet audit' after installing: a migrated action or trigger may name things that are not installed.");
            foreach (var (l, t) in b.Migrated) sb.AppendLine($"- {l.Mod}: {l.File} -> {t}");
            foreach (var n in b.Notes) sb.AppendLine($"- note: {n}");
        }
        Directory.CreateDirectory(ws.StagingDir);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StagingDir, "BRIDGES.md"), sb.ToString());
    }

    // ---------------------------------------------------------------- install

    public static readonly ModPackage Package = new(PatchName, "bridges", "bridges-plugin.json", LayerRel, "CB_",
        "Concord bridges: SkyrimNet actions that call the installed mods' own entry points. Rebuilt by 'concord bridge build'.",
        BridgeGen.QuestEditorId, "concord bridge build");

    /// <summary>Installs the staged bridges (ModPackageInstaller: MO2 and the game closed, backups first).</summary>
    public static List<string> Install(Workspace ws, Profile profile, RunLog log) =>
        ModPackageInstaller.Install(Package, ws.StagingDir, ws.BackupsDir, profile, Generator, log, ws.SeenAsBuilt(profile));

    public static List<string> SelfTest(Workspace ws, RunLog log) => ModPackageInstaller.SelfTest(Package, ws.StagingDir, log);

    /// <summary>The mod folder holding Concord Bridges.esp, if any.</summary>
    public static string? FindPluginMod(Instance inst) => ModPackageInstaller.FindPluginMod(inst, PluginFile);
}
