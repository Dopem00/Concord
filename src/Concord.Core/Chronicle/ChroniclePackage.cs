using System.Text;
using Concord.Core.Bridges;
using Concord.Core.Deliver;
using Concord.Core.Formats;
using Concord.Core.HouseCarl;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Papyrus;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Chronicle;

public sealed class ChronicleBuild
{
    public List<ChronicleResult> Results { get; } = [];
    public List<string> Problems { get; } = [];
    public Dictionary<string, List<string>> Compiled { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string Dir { get; set; } = "";
    public bool Ok => Problems.Count == 0 && Compiled.Count > 0 && Compiled.Values.All(e => e.Count == 0) && Results.Any(r => r.Ready) &&
                      !Results.Any(r => r.Status is "broken" or "unreadable");
}

/// <summary>Builds the Chronicle (S10: always generated at the end, from the installed mods, the bridges and the
/// decisions) into staging\chronicle and installs it as one MO2 mod: Concord Chronicle.esp (ESL, houseCARL) with the
/// quest CC_ChronicleQuest and its player alias, the compiled runtime (CC_Chronicle, CC_ChronicleDecorators,
/// CC_ChroniclePlayer - generic templates shipped with Concord), the catalogue JSON, and the SkyrimNet layer
/// external\concord.chronicle.</summary>
public static class ChroniclePackage
{
    public const string PatchName = "Concord Chronicle";
    public static string PluginFile => PatchName + ".esp";
    private const string LayerRel = "SKSE/Plugins/SkyrimNet/external/" + ChronicleGen.LayerId;
    public static readonly string[] Runtime = ["CC_Chronicle", "CC_ChronicleDecorators", "CC_ChroniclePlayer"];
    /// <summary>The non-stock scripts the runtime calls; their winning .pex become headers.</summary>
    private static readonly string[] Apis = ["SkyrimNetApi", "StorageUtil", "JsonUtil", "MiscUtil"];
    /// <summary>Functions the runtime needs from them: checked first, so a missing one is named, not a compiler error.</summary>
    private static readonly (string Script, string Function)[] Needed =
    [
        ("SkyrimNetApi", "RegisterDecorator"), ("SkyrimNetApi", "RegisterPersistentEvent"), ("SkyrimNetApi", "SendCustomDecisionToLLM"),
        ("SkyrimNetApi", "SendCustomPromptToLLM"), ("SkyrimNetApi", "ExecuteAction"), ("SkyrimNetApi", "GetJsonString"),
        ("SkyrimNetApi", "GetSaveUniqueID"), ("StorageUtil", "StringListFind"), ("StorageUtil", "SetFormValue"),
        ("JsonUtil", "PathCount"), ("JsonUtil", "GetPathStringValue"), ("JsonUtil", "GetPathIntValue"), ("JsonUtil", "GetPathFloatValue"),
        ("JsonUtil", "IsGood"), ("JsonUtil", "FindPathStringElement"), ("MiscUtil", "ScanCellNPCs"),
        // compaction and hearsay
        ("StorageUtil", "StringListSet"), ("StorageUtil", "StringListRemoveAt"), ("StorageUtil", "FormListGet"), ("StorageUtil", "FormListClear"),
        ("StorageUtil", "FormListCount"), ("JsonUtil", "JsonExists"), ("JsonUtil", "StringListAdd"), ("JsonUtil", "Save"),
    ];

    public static readonly ModPackage Package = new(PatchName, "chronicle", "chronicle-plugin.json", LayerRel, "CC_",
        "Concord Chronicle: a record of every chained event, what each character knows of it, and the clock that moves it on. Rebuilt by 'concord chronicle build'.",
        ChronicleGen.QuestEditorId, "concord chronicle build");

    public static string StagingDir(Workspace ws) => Path.Combine(ws.StagingDir, "chronicle");
    private static string HeadersDir(Workspace ws) => Path.Combine(ws.StagingDir, "chronicle-headers");

    /// <summary>The runtime templates: templates\chronicle next to concord.exe (in a source checkout, the repo's).</summary>
    public static string TemplatesDir()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "templates", "chronicle");
        if (File.Exists(Path.Combine(beside, "CC_Chronicle.psc"))) return beside;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "templates", "chronicle", "CC_Chronicle.psc"))) return Path.Combine(d.FullName, "templates", "chronicle");
        throw new FileNotFoundException("templates\\chronicle\\CC_Chronicle.psc not found next to concord.exe");
    }

    /// <summary>Every action this setup has, with who provides it: SkyrimNet's action files and runtime actions (last
    /// session's log), Concord's bridges ("bridge:&lt;plugin&gt;") and the Chronicle's own note action. st: the resolved
    /// content, when the caller has it (Resolve hashes every SkyrimNet file).</summary>
    public static Dictionary<string, string> Actions(Workspace ws, MapContext ctx, SnLog? log, SnState? st = null)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in (st ?? SnContent.Resolve(ctx.Data)).Entries.Where(e => e.Root == "actions")) d[SnContent.Stem(e.Path)] = e.Winner.Layer;
        if (log != null) foreach (var a in log.Actions.Keys) d.TryAdd(a, "runtime");
        foreach (var (spec, _, _) in BridgeSpecs.Selected(ws))
            foreach (var a in spec.Actions) d[a.Name] = "bridge:" + spec.Plugin;
        d["Concord_ChronicleNote"] = ChronicleGen.LayerId;
        d["Concord_ChronicleTell"] = ChronicleGen.LayerId;
        return d;
    }

    public static List<ChronicleResult> Check(Workspace ws, MapContext ctx, SnLog? log, HouseCarlClient? hc, bool selectedOnly, SnState? st = null)
    {
        st ??= SnContent.Resolve(ctx.Data);
        var all = ChronicleSpecs.All(ws);
        var types = all.Select(x => x.Spec.Type).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actions = Actions(ws, ctx, log, st);
        var specs = selectedOnly ? ChronicleSpecs.Selected(ws) : all;
        var results = specs.Select(s => ChronicleCheck.Run(s.Spec, s.File, s.Source, ctx, actions, types, hc)).ToList();
        // the entry's meanings must not contradict the world rules (SnWorldCheck)
        var world = SkyrimNet.SnWorldCheck.ForChecks(ws, st);
        foreach (var r in results.Where(r => r.Status is "ready" or "broken"))
            if (SkyrimNet.SnWorldCheck.Apply(world, "chronicle", r.Spec.Type, r.Source, r.Errors, r.Warnings, r.Notes)) r.Status = "broken";
        return results;
    }

    /// <summary>Checks, generates, compiles and stages the Chronicle. Writes nothing outside the workspace.</summary>
    public static ChronicleBuild Build(Workspace ws, MapContext ctx, Instance inst, SnLog? log, HouseCarlClient? hc, RunLog runLog)
    {
        var b = new ChronicleBuild { Dir = StagingDir(ws) };
        var look = LookAt(ws, ctx.Data);
        var st = SnContent.Resolve(ctx.Data);
        b.Results.AddRange(Check(ws, ctx, log, hc, selectedOnly: true, st));
        var ready = b.Results.Where(r => r.Ready).ToList();
        foreach (var d in new[] { b.Dir, HeadersDir(ws) }) if (Directory.Exists(d)) Directory.Delete(d, true);
        var records = Path.Combine(ws.StagingDir, Package.RecordsName);
        if (File.Exists(records)) File.Delete(records);
        if (File.Exists(Package.BasisFile(ws.StagingDir))) File.Delete(Package.BasisFile(ws.StagingDir));
        Directory.CreateDirectory(b.Dir);
        if (ready.Count == 0) { b.Problems.Add("no catalogue entry is ready (concord chronicle status)"); WriteReport(b, ws); return b; }

        var exe = PapyrusCompiler.CompilerExe(inst);
        var stock = PapyrusCompiler.FindStock(inst, ctx.Data);
        if (exe == null) b.Problems.Add($"PapyrusCompiler.exe not found in {Path.Combine(inst.GamePath, "Papyrus Compiler")} (it ships with the Creation Kit)");
        b.Problems.AddRange(stock.Problems);
        foreach (var (script, fn) in Needed)
            if (BridgeCheck.FindFunction(ctx, script, fn).F == null)
                b.Problems.Add($"{script}.{fn} is not in the installed {(script == "SkyrimNetApi" ? "SkyrimNet" : "PapyrusUtil")} - the Chronicle needs it");
        var needs = Apis.ToDictionary(x => x, _ => (HashSet<string>?)null, StringComparer.OrdinalIgnoreCase);
        var headers = PexHeaders.Build(needs, ctx.Scripts, stock, b.Problems);
        look.Scripts(ctx.Data, headers.Keys, Package.HouseCarlFolder);
        Directory.CreateDirectory(HeadersDir(ws));
        foreach (var (name, text) in headers) Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(HeadersDir(ws), name), text, new UTF8Encoding(false));
        if (b.Problems.Count > 0) { WriteReport(b, ws); return b; }

        // the runtime: generic templates, compiled here against what this load order runs
        var src = Path.Combine(b.Dir, "Source", "Scripts");
        var pexDir = Path.Combine(b.Dir, "Scripts");
        Directory.CreateDirectory(src);
        foreach (var s in Runtime) Concord.Core.Util.AtomicFile.Copy(Path.Combine(TemplatesDir(), s + ".psc"), Path.Combine(src, s + ".psc"));
        var imports = new[] { HeadersDir(ws) }.Concat(stock.Dirs).ToList();
        foreach (var s in Runtime)
        {
            var c = PapyrusCompiler.Compile(exe!, Path.Combine(src, s + ".psc"), pexDir, imports, stock.Flags!);
            b.Compiled[s] = c.Ok ? VerifyPex(c.Pex!, s) : c.Errors;
            runLog.Info(b.Compiled[s].Count == 0 ? $"compiled {s}" : $"{s}: {string.Join("; ", b.Compiled[s])}");
        }

        // the catalogue and the SkyrimNet layer
        var generator = BridgePackage.Generator;
        var cat = Path.Combine(b.Dir, ChronicleGen.CatalogueRel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(cat)!);
        Concord.Core.Util.AtomicFile.WriteAllText(cat, ChronicleGen.Catalogue(ready, generator), new UTF8Encoding(false));
        var layer = Path.Combine(b.Dir, LayerRel.Replace('/', Path.DirectorySeparatorChar));
        void Put(string rel, string text)
        {
            var f = Path.Combine(layer, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            Concord.Core.Util.AtomicFile.WriteAllText(f, text, new UTF8Encoding(false));
        }
        Put("prompts/submodules/character_bio/0950_concord_chronicle.prompt", ChronicleGen.BioPrompt(generator));
        Put("prompts/concord/chronicle_nudge.prompt", ChronicleGen.NudgePrompt(generator));
        foreach (var r in ready)
            foreach (var d in r.Spec.Due.Where(d => r.Offered.GetValueOrDefault(d.Id)?.Count >= 2))
                Put($"prompts/decisions/{ChronicleGen.TemplateName(r.Spec, d)}.prompt", ChronicleGen.DecisionTemplate(r, d, generator));
        Put("actions/Concord_ChronicleNote.yaml", ChronicleGen.NoteAction(generator));
        Put("actions/Concord_ChronicleTell.yaml", ChronicleGen.TellAction(generator));
        Put("manifest.json", ChronicleGen.Manifest(ready, PluginFile, st.BaseVersion ?? "0.25.0", generator));
        Json.Write(records, ChronicleGen.PluginRecords());
        look.Save(Package.BasisFile(ws.StagingDir));
        WriteReport(b, ws);
        return b;
    }

    /// <summary>What a build reads first: the chosen entries and the plugins they are for. The scripts it compiles against
    /// follow once they are known.</summary>
    internal static FreshLook LookAt(Workspace ws, Vfs.VirtualData v)
    {
        var look = new FreshLook();
        look.File("the entries you chose", ChronicleSpecs.ChosenFile(ws));
        foreach (var (spec, file, _) in ChronicleSpecs.Selected(ws))
        {
            look.File("entry " + spec.Type, file);
            if (!string.IsNullOrEmpty(spec.Plugin)) look.Data(v, spec.Plugin, Package.HouseCarlFolder);
        }
        return look;
    }

    /// <summary>The compiled runtime has what SkyrimNet and the catalogue call, with the signatures they call it with.</summary>
    private static List<string> VerifyPex(string pexPath, string script)
    {
        var pex = Pex.Read(pexPath);
        var errs = new List<string>();
        if (!pex.Name.Equals(script, StringComparison.OrdinalIgnoreCase)) errs.Add($"compiled script is named {pex.Name}");
        (string Fn, string[] Params, string Ret, bool Global)[] want = script switch
        {
            "CC_Chronicle" =>
            [
                ("Bootstrap", [], "None", false), ("Note_Execute", ["Actor", "String"], "None", false),
                ("OnNudgeDecision", ["String", "String", "Int"], "None", false), ("OnNudgeText", ["String", "Int"], "None", false),
                ("OnChronicleEvent", ["String", "String", "Float", "Form"], "None", false), ("TextFor", ["Actor"], "String", false),
                ("OpenWith", ["Actor"], "String", false), ("Tell_Execute", ["Actor", "String", "String"], "None", false),
                ("KnownAbout", ["Actor", "String"], "String", false), ("ApplyCompactions", [], "None", false),
            ],
            "CC_ChronicleDecorators" =>
            [
                ("Chronicle", ["Actor"], "String", true), ("InChronicle", ["Actor"], "String", true), ("KnowsChronicle", ["Actor"], "String", true),
                ("PlayerFree", ["Actor"], "String", true), ("PlayerStatus", ["Actor"], "String", true),
            ],
            _ => [],
        };
        foreach (var w in want)
        {
            var f = pex.Functions.FirstOrDefault(x => x.Name.Equals(w.Fn, StringComparison.OrdinalIgnoreCase) && x.State is null or "");
            if (f == null) { errs.Add($"{script}.{w.Fn} is missing"); continue; }
            if (!f.Params.Select(p => p.Type).SequenceEqual(w.Params, StringComparer.OrdinalIgnoreCase))
                errs.Add($"{script}.{w.Fn} takes ({string.Join(", ", f.Params.Select(p => p.Type))}), expected ({string.Join(", ", w.Params)})");
            if (!f.Returns.Equals(w.Ret, StringComparison.OrdinalIgnoreCase)) errs.Add($"{script}.{w.Fn} returns {f.Returns}, expected {w.Ret}");
            if (f.Global != w.Global) errs.Add($"{script}.{w.Fn} is {(f.Global ? "" : "not ")}global");
        }
        if (script == "CC_ChroniclePlayer" && !string.Equals(pex.Parent, "ReferenceAlias", StringComparison.OrdinalIgnoreCase))
            errs.Add("CC_ChroniclePlayer does not extend ReferenceAlias");
        return errs;
    }

    private static void WriteReport(ChronicleBuild b, Workspace ws)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Chronicle - build {DateTime.Now:yyyy-MM-dd HH:mm}").AppendLine();
        sb.AppendLine("Install with 'concord chronicle install' (MO2 and the game closed). Untested until it has run in game: the Papyrus log shows '[Concord Chronicle]' lines (ready, opened, closed, asked, decided).").AppendLine();
        foreach (var p in b.Problems) sb.AppendLine($"- PROBLEM: {p}");
        foreach (var (s, e) in b.Compiled) sb.AppendLine($"- {s}: {(e.Count == 0 ? "compiled and verified" : "FAILED: " + string.Join("; ", e))}");
        foreach (var r in b.Results)
        {
            sb.AppendLine().AppendLine($"## {r.Spec.Type} - {r.Spec.Title} ({r.Source}) - {r.Status}");
            sb.AppendLine($"- {r.Spec.Plugin}{(r.Mod != null ? $" ({r.Mod})" : "")}; progress {r.Progress?.Kind} {(r.Spec.Progress.Quest ?? r.Spec.Progress.Global ?? r.Spec.Progress.Faction ?? r.Spec.Progress.Storage)}; " +
                          $"roles {string.Join(", ", r.Roles.Select(x => $"{x.Name} ({x.Source})"))}; owner {r.Spec.Owner ?? "-"}; status {r.Spec.Status ?? "-"}; " +
                          $"start {(r.Start is { } st ? st.Op + " " + st.Value : "by bridges")}; repeat {r.Spec.Repeat.Mode}");
            sb.AppendLine($"- {r.Spec.Stages.Count} stages; {r.Spec.Due.Count} clock rules ({string.Join(", ", r.Offered.Select(kv => $"{kv.Key}: {string.Join("/", kv.Value)}"))})");
            foreach (var x in r.Errors) sb.AppendLine($"- ERROR: {x}");
            foreach (var x in r.Warnings) sb.AppendLine($"- warning: {x}");
            foreach (var x in r.Notes) sb.AppendLine($"- note: {x}");
            if (r.Spec.Test != null) sb.AppendLine($"- test in game: {r.Spec.Test}");
        }
        Directory.CreateDirectory(ws.StagingDir);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StagingDir, "CHRONICLE.md"), sb.ToString());
    }

    public static List<string> Install(Workspace ws, Profile profile, RunLog log) =>
        ModPackageInstaller.Install(Package, ws.StagingDir, ws.BackupsDir, profile, BridgePackage.Generator, log, ws.SeenAsBuilt(profile));

    public static List<string> SelfTest(Workspace ws, RunLog log) => ModPackageInstaller.SelfTest(Package, ws.StagingDir, log);
}
