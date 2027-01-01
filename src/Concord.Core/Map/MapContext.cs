using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Map;

/// <summary>Which MO2 profile 'concord records' read the plugins of (state\records-source.json).</summary>
/// <summary>Instance: the MO2 instance houseCARL read them from (its own load_order_status), when it said; null = unknown,
/// never the workspace's own assumed. Binding: what the check proved (HouseCarlClient.Binding).</summary>
public sealed record RecordsSource(string Profile, string At, int Plugins, string? Instance = null, string? Binding = null);

/// <summary>Everything the earlier stages wrote, loaded once, indexed by mod. Feature mapping, the job scan, dossiers and
/// ranking facts all read from here. Needs: inventory + extract (catalogs), deps, records - or, for the analyses that
/// read no plugin records, everything but records (<see cref="HasRecords"/> false).</summary>
public sealed class MapContext
{
    public required Workspace Ws { get; init; }
    public required Profile Profile { get; init; }
    public required VirtualData Data { get; init; }
    public required ScriptStore Scripts { get; init; }
    public required InventorySnapshot Inventory { get; init; }
    public required Dictionary<string, ModCatalog> Catalogs { get; init; }
    public required List<PluginSummary> Plugins { get; init; }
    public required List<ScriptSummary> ScriptSummaries { get; init; }
    public required List<DepEdge> Edges { get; init; }

    /// <summary>False when 'concord records' has not run: the context was loaded for an analysis that reads no plugin
    /// records, and reading any of them (quests, dialogue, attachments, census, unlinked scripts, missing fragments)
    /// throws instead of answering from empty lists as if the list had none.</summary>
    public bool HasRecords { get; init; } = true;

    private T Recorded<T>(T value) => HasRecords ? value : throw new InvalidOperationException(NoRecords);
    private readonly Dictionary<string, PluginCensus> _census = [];
    private readonly List<QuestRecord> _quests = [];
    private readonly List<DialogueRecord> _dialogue = [];
    private readonly List<ScriptAttachment> _attachments = [];
    private readonly List<UnlinkedScript> _unlinked = [];
    private readonly List<MissingFragment> _missingFragments = [];
    public required Dictionary<string, PluginCensus> Census { get => Recorded(_census); init => _census = value; }
    public required List<QuestRecord> Quests { get => Recorded(_quests); init => _quests = value; }
    public required List<DialogueRecord> Dialogue { get => Recorded(_dialogue); init => _dialogue = value; }
    public required List<ScriptAttachment> Attachments { get => Recorded(_attachments); init => _attachments = value; }
    public required List<UnlinkedScript> Unlinked { get => Recorded(_unlinked); init => _unlinked = value; }
    public required List<MissingFragment> MissingFragments { get => Recorded(_missingFragments); init => _missingFragments = value; }
    /// <summary>Mod -> its own files as the game sees them: (path, loose?, wins?). Archive contents included.</summary>
    public required Dictionary<string, List<(string Rel, bool Loose, bool Wins)>> FilesByMod { get; init; }
    /// <summary>Menu options frameworks build at runtime from mods' records (already added to the menus in Catalogs).</summary>
    public List<RuntimeOption> RuntimeMenuOptions { get; init; } = [];
    /// <summary>LOOT's masterlist against this list (state\loot.json, written by deps / extract / loot); null before.</summary>
    public LootReport? Loot { get; init; }

    /// <summary>Nexus facts per linked mod (state\nexus.json, written by extract / nexus); null before.</summary>
    public Deps.NexusReport? Nexus { get; init; }
    /// <summary>The S1 runtime check of SKSE plugins (state\skse-dlls.json, written by extract / dlls); null before.</summary>
    public Deps.SkseDllReport? Dlls { get; init; }
    public IEnumerable<Deps.SkseDllRow> DllsFor(string mod) =>
        (Dlls?.Dlls ?? []).Where(d => d.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase) && d.Wins);
    /// <summary>Sound files the game may not play (state\audio.json, written by 'concord audio'); null before.</summary>
    public Verify.AudioReport? Audio { get; init; }
    /// <summary>houseCARL's check over the mod plugins (state\hccheck.json, written by 'concord hccheck'); null before.</summary>
    public Verify.HcCheckReport? HcCheck { get; init; }
    /// <summary>The houseCARL check rows of one mod's plugins that still have open findings.</summary>
    public IEnumerable<Verify.HcPluginRow> HcCheckFor(string mod) =>
        (HcCheck?.Rows ?? []).Where(r => r.Open.Count > 0 && string.Equals(r.Mod, mod, StringComparison.OrdinalIgnoreCase));
    /// <summary>Crash Logger triage (state\crashes.json, written by 'concord crashes'), with the stored verdicts; null before.</summary>
    public Verify.CrashReport? Crashes { get; init; }
    public IEnumerable<Verify.CrashGroup> CrashesFor(string mod) =>
        (Crashes?.Groups ?? []).Where(g => g.Counts && g.Mod != null && g.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase));
    /// <summary>Papyrus log triage of the last session (state\papyrus.json, written by 'concord papyrus'); null before.</summary>
    public Verify.PapyrusReport? Papyrus { get; init; }
    public IEnumerable<Verify.PapyrusGroup> PapyrusFor(string mod) =>
        (Papyrus?.Groups ?? []).Where(g => g.Mod != null && g.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase));
    public Deps.NexusMod? NexusFor(string mod) =>
        Nexus?.Mods.FirstOrDefault(m => m.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase));

    /// <summary>LOOT's findings for one mod's plugins, "clean" verdicts left out.</summary>
    public IEnumerable<(string Plugin, LootFinding Finding)> LootFor(string mod) =>
        (Loot?.Plugins ?? []).Where(p => p.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase))
        .SelectMany(p => p.Findings.Where(f => f.Kind != "clean").Select(f => (p.Plugin, f)));
    /// <summary>Mod events named in shipped Papyrus sources (documented by the author, e.g. events a DLL sends).</summary>
    public HashSet<string> DocumentedEvents => _documented ??= Catalogs.Values.SelectMany(c => c.ScriptDocs.SelectMany(d => d.Events))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _documented;

    /// <summary>The winning scripts' summaries by name, built once: the library, the auto decisions and the HUD stats look
    /// scripts up per mod.</summary>
    public Dictionary<string, ScriptSummary> SummaryByName => _summaryByName ??= ScriptSummaries
        .GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ScriptSummary>? _summaryByName;

    /// <summary>ModProfiler.Profile's results: a profile reads only this context.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<string, ModProfile> Profiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Script attachments per plugin, and the mods that depend on each mod (edges by target, sources distinct):
    /// built once for ModProfiler, which asked both lists once per mod (4,200 mods x 159k attachments was most of
    /// `map auto` / `map status` on a 4,213-mod list).</summary>
    internal Dictionary<string, int> AttachmentsByPlugin => _attachmentsByPlugin ??= Attachments
        .GroupBy(a => a.Plugin, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int>? _attachmentsByPlugin;
    internal Dictionary<string, int> DependentsByMod => _dependentsByMod ??= Edges
        .GroupBy(e => e.To, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.Select(e => e.From).Distinct(StringComparer.OrdinalIgnoreCase).Count(), StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int>? _dependentsByMod;

    /// <summary>Each script attached to a record, with the first record ("QUST MyQuest +2" when there are more). Built
    /// once: every mod's script signals read it.</summary>
    public Dictionary<string, string> AttachedLabels => _attachedLabels ??= Attachments.GroupBy(a => a.Script, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => $"{g.First().Type} {g.First().EditorId ?? g.First().FormId}" + (g.Count() > 1 ? $" +{g.Count() - 1}" : ""),
            StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string>? _attachedLabels;

    /// <summary>Scripts attached as fragments, whatever their name.</summary>
    public HashSet<string> FragmentScripts => _fragmentScripts ??= Attachments.Where(a => a.How == "fragment").Select(a => a.Script)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _fragmentScripts;

    public Dictionary<string, string> ModOfPlugin { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, string>? _translations;

    /// <summary>"$KEY" -> English text (Interface\Translations), loaded on first use.</summary>
    public string Tr(string s) =>
        s.StartsWith('$') ? ExtractContext.Translate(_translations ??= ExtractContext.LoadTranslations(Data), s) : s;

    public IEnumerable<string> PluginsOf(string mod) =>
        Plugins.Where(p => p.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name);

    /// <summary>The steps every analysis reads, in the order they run, with the file each one leaves in state\.</summary>
    public static readonly (string Step, string File)[] Steps =
        [("inventory", "inventory.json"), ("deps", "scripts.jsonl"), ("extract", "extract-summary.json"), ("records", "plugin-census.json")];

    /// <summary>The first of <see cref="Steps"/> not run yet in this workspace, or null when all have run.</summary>
    public static string? MissingStep(string stateDir) =>
        Steps.FirstOrDefault(s => !File.Exists(Path.Combine(stateDir, s.File))).Step;

    /// <summary>Has 'concord records' run in this workspace (the last of <see cref="Steps"/>)?</summary>
    public static string RecordsSourceFile(string stateDir) => Path.Combine(stateDir, "records-source.json");

    /// <summary>Why the plugin records may describe another load order, or null: they name another profile, or (read
    /// before records named theirs) nothing says which profile MO2 had selected when houseCARL read them.</summary>
    public static string? RecordsProblem(string stateDir, string profile)
    {
        if (Json.Read<RecordsSource>(RecordsSourceFile(stateDir)) is not { } src)
            return "the plugin records do not say which MO2 profile they were read from (read before 19 Oct 2026) - if MO2 had " +
                   "another profile selected then, they describe that load order: run 'concord records --force' with this profile selected";
        return src.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase) ? null
            : $"the plugin records were read from the MO2 profile '{src.Profile}', not '{profile}' - run 'concord records --force' with this profile selected";
    }

    public static bool HasRecordsIn(string stateDir) => File.Exists(Path.Combine(stateDir, Steps[^1].File));

    /// <summary>What a command that needs the plugin records says before 'concord records' has run.</summary>
    public static string NoRecords => MissingMessage("records");

    /// <summary>What to do when <paramref name="step"/> (from <see cref="MissingStep"/>) has not run: it and the steps after it.</summary>
    public static string MissingMessage(string step) =>
        $"'concord {step}' has not run in this workspace yet - run " +
        string.Join(", then ", Steps.SkipWhile(s => s.Step != step).Select(s => $"'concord {s.Step}'")) +
        (step == "records" ? " (houseCARL reads the plugins; MO2 must have this workspace's profile selected)" : "");

    /// <summary>The same for a command that needs no plugin records: only the step it needs (extract runs inventory and
    /// deps itself), so nobody without houseCARL reads 'records' as required.</summary>
    public static string MissingMessage(string step, bool needsRecords) => needsRecords || step == "records" ? MissingMessage(step)
        : $"'concord {step}' has not run in this workspace yet - run 'concord extract' (it runs inventory and deps too)";

    private static readonly string[] WithoutConfigs = typeof(ModCatalog).GetProperties()
        .Select(p => p.Name).Where(n => n != nameof(ModCatalog.Configs)).ToArray();

    private static bool IsConfigFile(string rel) => Path.GetExtension(rel) is ".ini" or ".json" or ".toml" or ".yaml" or ".yml";

    /// <summary>R2: the catalogs a sheet of <paramref name="mods"/> reads to come out as in a full run: the mods; every
    /// mod sharing a file with them (another copy is a live value); every mod with settings files and nothing that reads
    /// them - no plugin, script or DLL (the sheet gives its files to the mod that names or mentions them); every mod with
    /// a settings file in a folder where they have one (a folder of 8+ is a registry, counted across mods); and the menu
    /// mod of an MCM Helper settings file they ship (mcm/settings/X.ini -> mcm/config/X/).</summary>
    public static HashSet<string> NarrowTo(VirtualData v, IEnumerable<string> mods)
    {
        var named = new HashSet<string>(mods, StringComparer.OrdinalIgnoreCase);
        var want = new HashSet<string>(named, StringComparer.OrdinalIgnoreCase);
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var helperMenus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var configs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, provs) in v.Files)
        {
            var config = IsConfigFile(rel);
            var reader = ModProfiler.Category(rel) is "plugin" or "script" or "dll";
            foreach (var p in provs)
            {
                if (reader) reads.Add(p.Layer);
                if (config) configs.Add(p.Layer);
            }
            if (!provs.Any(p => named.Contains(p.Layer))) continue;
            if (provs.Count > 1) foreach (var p in provs) want.Add(p.Layer);
            if (config) dirs.Add(Path.GetDirectoryName(rel) ?? "");
            if (rel.StartsWith("mcm/settings/", StringComparison.OrdinalIgnoreCase) && rel.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                helperMenus.Add("mcm/config/" + Path.GetFileNameWithoutExtension(rel) + "/");
        }
        // a mod that reads nothing gives a settings file to the mod whose scripts mention it or whose names its folders /
        // file name start (Sheets.Build Owner): kept when that can be one of the named mods
        var names = new List<string>();
        var mentioned = new HashSet<string>(StringComparer.Ordinal);
        var scripts = new ScriptStore(v);
        foreach (var (rel, provs) in v.Files)
        {
            var cat = ModProfiler.Category(rel);
            if (!named.Contains(provs[^1].Layer) || cat is not ("plugin" or "script" or "dll")) continue;
            names.Add(Plain(Path.GetFileNameWithoutExtension(rel)));
            if (cat == "script" && scripts.Get(rel[8..^4]) is { } pex)
                foreach (var str in pex.Strings)
                    if (str.Length <= 160 && (str.Contains('/') || str.Contains('\\') || IsConfigFile(str.ToLowerInvariant())))
                        mentioned.Add(Path.GetFileNameWithoutExtension(str.TrimEnd('/', '\\').Replace('\\', '/')).Trim().ToLowerInvariant());
        }
        names.RemoveAll(n => n.Length == 0);
        bool NamesNamed(string token)
        {
            token = Plain(token);
            return token.Length >= 3 && names.Any(n => n.StartsWith(token, StringComparison.Ordinal) || n.Length >= 5 && token.StartsWith(n, StringComparison.Ordinal));
        }
        foreach (var (rel, provs) in v.Files)
        {
            if (!IsConfigFile(rel)) continue;
            var inDir = dirs.Contains(Path.GetDirectoryName(rel) ?? "") || helperMenus.Any(h => rel.StartsWith(h, StringComparison.OrdinalIgnoreCase));
            var free = provs.Where(p => !reads.Contains(p.Layer)).ToList();
            if (!inDir && free.Count == 0) continue;
            var segs = rel.Split('/');
            var mine = mentioned.Contains(Path.GetFileNameWithoutExtension(rel).ToLowerInvariant()) || NamesNamed(Path.GetFileNameWithoutExtension(rel)) ||
                       segs[..^1].Any(s => !GenericFolders.Contains(s) && NamesNamed(s));
            foreach (var p in inDir ? provs : mine ? free : []) want.Add(p.Layer);
        }
        return want;
    }

    /// <summary>Folder names that say nothing about an owner (Sheets.Build's list).</summary>
    private static readonly HashSet<string> GenericFolders = new(StringComparer.OrdinalIgnoreCase)
        { "skse", "plugins", "interface", "data", "mcm", "settings", "config", "configs", "storageutildata", "jcuser", "profiles", "user" };

    private static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>The context of the workspace. <paramref name="needsRecords"/> false: a command that reads no plugin records
    /// runs once inventory, deps and extract have; without records the context has <see cref="HasRecords"/> false.
    /// <paramref name="lightCatalogs"/>: catalogs of mods without a feature map come without their Configs (extract's
    /// map carry and SKSE plugin check need none). <paramref name="onlyMods"/> (R2, a one-mod sheet): only the catalogs of
    /// those mods and of every mod that provides one of their files are read, and none of the record files (quests,
    /// dialogue, attachments, scripts, edges) - the rest of the context is the same.</summary>
    public static MapContext Load(Workspace ws, Instance inst, RunLog log, bool needsRecords = true, bool lightCatalogs = false,
        IReadOnlyCollection<string>? onlyMods = null)
    {
        var profile = ws.OpenProfile(inst);
        var st = ws.StateDir;
        if (MissingStep(st) is { } step && (needsRecords || step != "records"))
            throw new InvalidOperationException(MissingMessage(step, needsRecords));
        var hasRecords = HasRecordsIn(st);
        if (hasRecords && RecordsProblem(st, ws.Config.Profile) is { } problem) log.Warn(problem);
        if (Extractor.ReadByAnother(ws) is > 0 and var another) log.Info($"another version of Concord read {another:N0} of these mods: run 'concord extract' once");
        var inv = Json.Read<InventorySnapshot>(Path.Combine(st, "inventory.json"))!;
        // independent reads, side by side: the virtual Data folder, the catalogs, the big record files
        var vTask = Task.Run(() => VirtualData.Build(profile, new RunLog { Quiet = true }));
        var narrow = onlyMods is { Count: > 0 };
        var scriptsTask = Task.Run(() => narrow ? [] : Json.ReadLines<ScriptSummary>(Path.Combine(st, "scripts.jsonl")));
        var edgesTask = Task.Run(() => narrow ? [] : Json.ReadLines<DepEdge>(Path.Combine(st, "edges.jsonl")));
        // without the census (written by records after the record files) the files of an unfinished run are not read
        List<T> Records<T>(string file) => hasRecords && !narrow ? Json.ReadLines<T>(Path.Combine(st, file)) : [];
        var questsTask = Task.Run(() => Records<QuestRecord>("quests.jsonl"));
        var dialogueTask = Task.Run(() => Records<DialogueRecord>("dialogue.jsonl"));
        var attachmentsTask = Task.Run(() => Records<ScriptAttachment>("attachments.jsonl"));

        var recs = inv.ModsByName.Values.ToList();
        if (narrow)
        {
            var vd = vTask.GetAwaiter().GetResult();
            var keep = NarrowTo(vd, onlyMods!);
            recs = recs.Where(r => keep.Contains(r.Name)).ToList();
        }
        var read = new ModCatalog?[recs.Count];
        using (var meter = log.Part("reading the mods' catalogs", recs.Count, "mods"))
        Parallel.For(0, recs.Count, i =>
        {
            using var counted = meter.One();
            var file = Path.Combine(ws.CatalogDir, recs[i].Name, recs[i].EffectiveFingerprint + ".json");
            // lightCatalogs: a mod with no feature map (current or older) is read without its config files, which only
            // map work reads (FeatureMap.Basis); one mod's configs can be 600 MB
            read[i] = lightCatalogs && Directory.Exists(Path.GetDirectoryName(file)) && !Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.features.json").Any()
                ? ModCatalog.Stored(file, WithoutConfigs) : ModCatalog.Stored(file);
        });
        // added in inventory order (priority), as before: later stages walk the catalogs in this order
        var catalogs = new Dictionary<string, ModCatalog>(StringComparer.OrdinalIgnoreCase);
        var missingCatalog = new List<string>();
        for (var i = 0; i < recs.Count; i++)
            if (read[i] is { } c) catalogs[recs[i].Name] = c; else missingCatalog.Add(recs[i].Name);
        // GetResult, not .Result: a stop with what to fix (no game folder) arrives as itself, not an AggregateException the
        // CLI would call a bug
        var v = vTask.GetAwaiter().GetResult();
        // menus read from decompiled source (concord menus) replace the compiled-code reading of the same scripts
        if (Json.Read<List<DecompiledMenu>>(Path.Combine(st, "menus.json")) is { } menus)
            MenuDecompiler.Apply(catalogs, menus);
        else log.Info("no state\\menus.json - SkyUI menus without pages (run 'concord menus')");
        if (Json.Read<List<MenuIdentity>>(Path.Combine(st, "menu-identities.json")) is { } ids)
            MenuDecompiler.ApplyIdentities(catalogs, ids, s => s);
        else if (hasRecords && File.Exists(Path.Combine(st, "menus.json")))
            log.Warn("'concord menus' ran before 'concord records': menu names and pages set in quest records are missing - run 'concord menus' again");
        // options frameworks build at runtime from other mods' records (concord menus, rules\runtime-menus.yaml)
        var runtime = Json.Read<List<RuntimeOption>>(Path.Combine(st, "runtime-options.json")) ?? [];
        RuntimeOptions.Apply(catalogs, runtime);
        // settings menus a DLL draws as a web view (concord menus)
        WebViewMenus.Apply(catalogs, Json.Read<List<ViewMenu>>(Path.Combine(st, "webview-menus.json")) ?? []);
        // what each config file is: settings, data, translation, tool state... (only settings are listed as settings)
        ConfigRoles.Apply(catalogs);
        if (missingCatalog.Count > 0)
            log.Warn($"{missingCatalog.Count} mod(s) have no catalog for their current fingerprint - run 'concord extract' " +
                     $"(e.g. {string.Join(", ", missingCatalog.Take(3))})");

        var files = new Dictionary<string, List<(string, bool, bool)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, provs) in v.Files)
            for (var i = 0; i < provs.Count; i++)
            {
                var p = provs[i];
                if (!files.TryGetValue(p.Layer, out var l)) files[p.Layer] = l = [];
                l.Add((rel, p.Loose, i == provs.Count - 1));
            }

        var ctx = new MapContext
        {
            Ws = ws, Profile = profile, Data = v, Scripts = new ScriptStore(v), Inventory = inv, Catalogs = catalogs,
            Plugins = Json.Read<List<PluginSummary>>(Path.Combine(st, "plugins.json")) ?? [],
            HasRecords = hasRecords,
            Census = (hasRecords ? Json.Read<List<PluginCensus>>(Path.Combine(st, "plugin-census.json")) ?? [] : [])
                .ToDictionary(c => c.Plugin, StringComparer.OrdinalIgnoreCase),
            ScriptSummaries = scriptsTask.Result,
            Edges = edgesTask.Result,
            Quests = questsTask.Result,
            Dialogue = dialogueTask.Result,
            Attachments = attachmentsTask.Result,
            Unlinked = (hasRecords ? Json.Read<List<UnlinkedScript>>(Path.Combine(st, "unlinked-scripts.json")) : null) ?? [],
            MissingFragments = (hasRecords ? Json.Read<List<MissingFragment>>(Path.Combine(st, "missing-fragment-scripts.json")) : null) ?? [],
            FilesByMod = files,
            RuntimeMenuOptions = runtime,
            Loot = Json.Read<LootReport>(Path.Combine(st, "loot.json")),
            Nexus = Deps.NexusFacts.Read(st),
            Dlls = Json.Read<Deps.SkseDllReport>(Path.Combine(st, "skse-dlls.json")),
            Papyrus = Json.Read<Verify.PapyrusReport>(Path.Combine(st, "papyrus.json")),
            Crashes = Json.Read<Verify.CrashReport>(Path.Combine(st, "crashes.json")),
            HcCheck = Json.Read<Verify.HcCheckReport>(Path.Combine(st, "hccheck.json")),
            Audio = Json.Read<Verify.AudioReport>(Path.Combine(st, "audio.json")),
        };
        ctx.ModOfPlugin = ctx.Plugins.ToDictionary(p => p.Name, p => p.Layer, StringComparer.OrdinalIgnoreCase);
        log.Info($"map context: {inv.ModsByName.Count} mods, {catalogs.Count} catalogs, " + (hasRecords
            ? $"{ctx.Quests.Count:N0} quests, {ctx.Dialogue.Count:N0} scripted lines, {ctx.Attachments.Count:N0} attachments"
            : "no plugin records ('concord records' has not run)"));
        return ctx;
    }
}
