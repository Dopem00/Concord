using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>One houseCARL check finding. Family: errors | scripts. Class: dangling, missing_masters, a parse-failure class
/// (errors); unbound_object, unbound_scalar, bound_null (scripts). Settled = why code calls it harmless (the script's own
/// code fills the property); null = a finding to look at.</summary>
public sealed record HcFinding(string Family, string Class, string Plugin, string? FormId, string? EditorId, string? Type,
    string? Target, string? Property, string? Script, string? Detail, string? Settled = null,
    string? RecordWinner = null, string? MeshWinner = null, string? TintWinner = null, string? OwningMod = null, string? Fix = null)
{
    /// <summary>Open = an error, an unbound property code did not settle, a dialogue finding, or a face whose baked files
    /// and record disagree. The scripts family's other classes are advisory: bound_null (an object bound to nothing,
    /// often on purpose), unverifiable (the .pex is not on disk - the unlinked-scripts check owns that), scan_error (the
    /// same unreadable record the errors family names); so are the facegen classes houseCARL calls benign or not a face
    /// bug (FaceAdvisory).</summary>
    public bool Open => Settled == null && (IsError || Class.StartsWith("unbound", StringComparison.Ordinal) ||
                                            Family == "dialogue" || Family == "facegen" && !FaceAdvisory.Contains(Class));
    public bool IsError => Family == "errors";
    /// <summary>The class as the per-plugin counts key it: the dialogue and facegen families' prefixed ("facegen:split_bake"),
    /// so the errors / unbound counts (Counts) keep their meaning. The navmesh list's links have a key of their own.</summary>
    public string CountKey => Family is "dialogue" or "facegen" ? $"{Family}:{Class}" : LinkWinners.IsNavmeshList(this) ? "navmesh" : Class;
    /// <summary>facegen classes that are no dark face: one product's two mods (family_split), a file that keys no NPC
    /// (inert), the Player / CharGen presets the Creation Kit never bakes (never_baked).</summary>
    public static readonly HashSet<string> FaceAdvisory = ["family_split", "inert", "never_baked"];
    /// <summary>The script that declares the property ("declared in sslBaseObject (String)"), else the attached one.</summary>
    public string? Declares => Detail is { } d && d.StartsWith("declared in ", StringComparison.Ordinal)
        ? d[12..].Split(' ')[0] : Script;
}

/// <summary>One plugin's findings: open counts by class, how many code settled, the open findings grouped (one line per
/// target or script property, with its record count, most first), and the findings themselves (capped).</summary>
public sealed record HcPluginRow(string Plugin, string? Mod, Dictionary<string, int> Open, int Settled, int Advisory,
    List<string> Groups, List<HcFinding> Findings);

/// <summary>Taken = when houseCARL ran; Scripts = whether the scripts family ran; Total = houseCARL's own total, Listed =
/// the rows it wrote (Total above Listed = its listing was cut). Unreadable = records houseCARL could not parse, listed in
/// full (the records step only counts them). Faces = whether the facegen family ran; Seeds = the quests the dialogue
/// family validated (0 = it did not run). Elsewhere = the dangling rows the game never meets, or that another row stands
/// for, with the reason as Settled (LinkWinners); null = not looked at (a report of an older Concord).</summary>
public sealed record HcCheckReport(string Taken, string HouseCarl, bool Scripts, int Plugins, int Total, int Listed,
    List<HcPluginRow> Rows, List<HcFinding> Unreadable, List<string> Notes, bool Faces = false, int Seeds = 0,
    List<HcFinding>? Elsewhere = null)
{
    /// <summary>The open findings, the number a headline gives: Total also counts what code settled and the advisory
    /// classes (192,659 against 43,535 open on a real list).</summary>
    public int OpenTotal => Rows.Sum(r => r.Open.Values.Sum());

    /// <summary>The plugins with at least one open finding (Rows also holds plugins with only settled or advisory ones).</summary>
    public int OpenPlugins => Rows.Count(r => r.Open.Count > 0);

    /// <summary>Each open count key of this report in plain words, [one, many] ("facegen:split_bake" -> "face whose head
    /// mesh and skin tint come from different mods"): the four face kinds have four causes and four fixes, so none is
    /// just "dark face". A key without words here keeps its own name.</summary>
    public Dictionary<string, string[]> Words => Rows.SelectMany(r => r.Open.Keys).Distinct()
        .Where(HcCheck.KindWords.ContainsKey).Order(StringComparer.Ordinal).ToDictionary(k => k, k => HcCheck.KindWords[k]);
}

/// <summary>houseCARL's check (housecarl_check) over the mod plugins: the errors family (dangling references, missing
/// masters, records it cannot parse) and the scripts family (Auto properties never bound in the record's VMAD). Code then
/// settles the unbound properties the script's own code assigns (PexScript.Assigned over the extends chain), so what is
/// left is a property nothing fills. Feeds S1 health (dossier), S4 facts and the early report.</summary>
public static partial class HcCheck
{
    public static string FileFor(Work.Workspace ws) => Path.Combine(ws.StateDir, "hccheck.json");

    /// <summary>Plain words per open count key (HcCheckReport.Words), [one, many]. The facegen kinds follow houseCARL's
    /// classes: the head mesh and the skin tint of one NPC from different mods (split_bake), no bake at all for an NPC
    /// that needs one (bake_absent), a bake whose head mesh or tint file is missing (mesh_absent, tint_absent), a bake
    /// made for another version of the NPC record than the one that wins (stale_bake), face files keyed to a plugin this
    /// list does not have (foreign_index).</summary>
    public static readonly Dictionary<string, string[]> KindWords = new(StringComparer.Ordinal)
    {
        ["dangling"] = ["broken reference", "broken references"],
        ["navmesh"] = ["navmesh list with broken links", "navmesh lists with broken links"],
        ["missing_masters"] = ["missing master", "missing masters"],
        // houseCARL's row class is singular (missing_master); missing_masters is its findings= token (21 Dec, a real sweep)
        ["missing_master"] = ["missing master", "missing masters"],
        ["unreadable"] = ["unreadable record", "unreadable records"],
        ["scan_error"] = ["record houseCARL could not read", "records houseCARL could not read"],
        // Concord's own row for a plugin houseCARL refuses whole (Skipped): nothing in it was checked
        [UnreadPlugin] = ["plugin houseCARL cannot read", "plugins houseCARL cannot read"],
        [UnreadFaces] = ["plugin whose faces houseCARL could not check", "plugins whose faces houseCARL could not check"],
        ["unbound_object"] = ["empty script link", "empty script links"],
        ["unbound_scalar"] = ["empty script value", "empty script values"],
        ["facegen:split_bake"] = ["face whose head mesh and skin tint come from different mods", "faces whose head mesh and skin tint come from different mods"],
        ["facegen:bake_absent"] = ["NPC with no baked face", "NPCs with no baked face"],
        ["facegen:mesh_absent"] = ["face missing its head mesh", "faces missing their head mesh"],
        ["facegen:tint_absent"] = ["face missing its skin tint", "faces missing their skin tint"],
        ["facegen:stale_bake"] = ["face baked for an older version of the NPC", "faces baked for an older version of the NPC"],
        ["facegen:foreign_index"] = ["face file for a plugin not in this list", "face files for a plugin not in this list"],
    };

    /// <summary>The class of Skipped's rows for a plugin.</summary>
    public const string UnreadPlugin = "unread_plugin";
    /// <summary>Only the faces of the plugin were not checked; UnreadFamily: a family houseCARL refused for a whole part (a note).</summary>
    public const string UnreadFaces = "unread_faces", UnreadFamily = "unread_family";
    internal const string AskAgain = "\"ask_again\":true";

    /// <summary>A row Concord writes into a sweep for what houseCARL could not check: a plugin, or one record. again: it
    /// failed over it and may not next time, so the answer is not kept for the next run. asked: the families it was asked for.</summary>
    private static string Skipped(string name, string why, bool again, string asked)
    {
        var record = name.Contains(':');
        var row = new JsonObject { ["family"] = "errors", ["class"] = record ? "scan_error" : name.Length == 0 ? UnreadFamily : asked == "facegen" ? UnreadFaces : UnreadPlugin, ["plugin"] = record ? OwnerOf(name) : name };
        if (record) row["formid"] = name;
        row["detail"] = why;
        row["asked"] = asked;
        if (again) row["ask_again"] = true;
        return row.ToJsonString();
    }

    private static string Asked(JsonObject request) => string.Join(",", request["findings"]?.AsArray().Select(f => f?.ToString()) ?? []);

    /// <summary>Open findings kept per plugin in the report (the counts and groups are whole; every finding is in the cached
    /// JSONL, cache\housecarl\hc_check.jsonl).</summary>
    private const int PerPlugin = 10;

    /// <param name="plugins">The plugins to sweep (mod plugins, ignored mods' left out) with their mod.</param>
    /// <param name="loadOrderKey">Extract.LoadOrderKey: the same order and request reuse the last answer. Null asks again.</param>
    /// <param name="carriers">How many records of a plugin carry a script (the records step's attachments); null before records.</param>
    /// <param name="withFaces">The facegen family over the same plugins (dark-face provenance per NPC).</param>
    /// <param name="seeds">The dialogue family's seeds: the mod plugins' quests ('XXXXXX:Plugin.esp'); empty = not run.</param>
    /// <param name="pluginKey">One plugin's own key (PluginKeys: its content, its masters' content and presence, the
    /// houseCARL release); null for a plugin, or no function, = always swept. The errors and scripts families of a plugin
    /// whose key is unchanged since its last sweep are reused (PluginStore).</param>
    /// <param name="inputs">What the facegen and dialogue families read beside the plugins (HcInputs); null = those
    /// families are swept whole every time the load order key changes.</param>
    /// <param name="force">Ask houseCARL again for everything (no reuse), then store the answers for the next run.</param>
    /// <param name="masters">MastersOf: which low ids are the exe's own forms (EngineForm).</param>
    /// <param name="kept">The report of the last run, returned as it is while nothing it is made of changed.</param>
    /// <param name="loadOrder">LoadOrderKey.Lines, what loadOrderKey is made of: kept beside the key to say what is different.</param>
    /// <param name="order">The active plugins in load order with their files (Read).</param>
    public static HcCheckReport Run(IReadOnlyList<(string Plugin, string Mod)> plugins, ScriptStore scripts,
        Func<string, IEnumerable<string>> usersOf, Func<string, string, int>? carriers, string workDir, string? loadOrderKey,
        bool withScripts, RunLog log, bool withFaces = false, IReadOnlyList<string>? seeds = null, Func<string, long>? weight = null,
        Func<string, int>? loadIndex = null, Func<string, string?>? pluginKey = null, HcInputs? inputs = null, bool force = false, KeptReport? kept = null,
        IReadOnlyDictionary<string, List<string>>? masters = null, IReadOnlyList<string>? loadOrder = null,
        IEnumerable<(string Name, string Path)>? order = null)
    {
        Directory.CreateDirectory(workDir);
        (HouseCarlClient.Retried, HouseCarlClient.Waiting) = (log.Warn, log.Info);
        var told = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        HouseCarlClient.LeftOut = (plugin, why) => { if (told.TryAdd(plugin, 0)) log.Warn($"houseCARL cannot read {plugin}, the check goes on without it ({why})"); };
        var list = Path.Combine(workDir, "hc_check_plugins.txt");
        Concord.Core.Util.AtomicFile.WriteAllLines(list, plugins.Select(p => p.Plugin));
        seeds ??= [];
        var families = new List<string> { "errors" };
        if (withScripts) families.Add("scripts");
        if (withFaces) families.Add("facegen");
        if (seeds.Count > 0) families.Add("dialogue");
        var file = Path.Combine(workDir, withScripts && families.Count == 2 ? "hc_check.jsonl" : $"hc_check_{string.Join("_", families)}.jsonl");
        var request = new JsonObject
        {
            ["findings"] = new JsonArray(families.Select(f => (JsonNode)f).ToArray()),
            ["plugins"] = new JsonArray("@" + list),
            ["limit"] = 1_000_000,
        };
        if (seeds.Count > 0)
        {
            var seedFile = Path.Combine(workDir, "hc_check_seeds.txt");
            Concord.Core.Util.AtomicFile.WriteAllLines(seedFile, seeds);
            request["seeds"] = new JsonArray("@" + seedFile);
        }
        // the base game's own unbound properties: a mod record that leaves the same script property unbound follows
        // Bethesda's pattern (weapon racks, traps, havok triggers), not a mistake. Asked beside the main sweep.
        var baseFile = Path.Combine(workDir, "hc_check_base.jsonl");
        // what it answers for: the base game's plugins and their scripts, not the whole load order
        var baseKeys = BaseMasters.Select(m => pluginKey?.Invoke(m)).ToList();
        var baseKey = loadOrderKey == null ? null : baseKeys.Contains(null) ? Hashing.Lines([loadOrderKey, "pex " + inputs?.ScriptAssets])
            : Hashing.Lines(["base", .. baseKeys.OfType<string>()]);
        // --force asks again and still keys the answer, so the next unchanged run reuses it
        if (force && File.Exists(baseFile + ".key")) File.Delete(baseFile + ".key");
        var baseTask = withScripts
            ? Task.Run(() => { using var slot = Slot(); return HouseCarlClient.RecordsToFile(new JsonObject
            {
                ["findings"] = new JsonArray("unbound"),
                ["plugins"] = new JsonArray(BaseMasters.Select(m => (JsonNode)m).ToArray()),
                ["limit"] = 1_000_000,
            }, baseFile, baseKey, PartTimeout(0.1), "housecarl_check",
                "the base game's unbound properties"); })
            : Task.FromResult(false);
        // the whole run's key: the plugins (LoadOrderKey) and every other file a family that runs reads
        var key = loadOrderKey == null ? null : Hashing.Lines([loadOrderKey, .. families, .. plugins.Select(p => p.Plugin), .. seeds,
            "pex " + (withScripts ? inputs?.ScriptAssets ?? "?" : "-"), "faces " + (withFaces ? inputs?.Faces?.Key ?? "?" : "-"),
            "dialogue " + (seeds.Count > 0 ? inputs?.DialogueAssets ?? "?" : "-")]);
        string[] made = [.. (loadOrder ?? []).Select(l => "list\t" + l), .. plugins.Select(p => "check\t" + p.Plugin), "quests\t" + Hashing.Lines(seeds),
            "scripts\t" + (withScripts ? inputs?.ScriptAssets : "-"), .. withFaces && inputs?.Faces is { } fi ? fi.Parts : [],
            "voices\t" + (seeds.Count > 0 ? inputs?.DialogueAssets : "-")];
        var keyFile = file + ".key";
        // --force asks again, and until that is answered no older answer stands
        if (force && File.Exists(keyFile)) File.Delete(keyFile);
        var was = File.Exists(file) ? CheckKey.Read(keyFile) : [];
        var asked = force || !(key != null && was.Length > 0 && was[0].Trim() == key);
        var swept = plugins.Count;
        var parts = "";
        if (asked)
        {
            if (!force)
                log.Info("houseCARL check: " + (was.Length == 0 ? "no finished check to compare with"
                    : was.Length == 1 ? "the last finished check was made by an older Concord"
                    : "different since the last finished check: " + (CheckKey.Different(was[1..], made) is { Length: > 0 } d ? d : "something this cannot name")));
            (swept, parts) = SweepChanged(request, plugins.Select(p => p.Plugin).ToList(), families, file, workDir, weight, loadIndex, pluginKey,
                inputs, loadOrderKey, !force && loadOrderKey != null, log);
            if (key != null && !File.ReadLines(file).Any(l => l.Contains(AskAgain, StringComparison.Ordinal))) CheckKey.Write(keyFile, key, made);
        }
        if (parts.Length > 0) log.Info("houseCARL check: " + parts);
        log.Info(!asked ? "houseCARL check: the load order is unchanged since its last sweep - reused"
            : swept < plugins.Count ? $"houseCARL check: {swept} of {plugins.Count} plugins swept, {plugins.Count - swept} unchanged since their last sweep - reused"
            : $"houseCARL check: {plugins.Count} plugins swept");
        // without it a few more empty script properties are listed: no reason to lose the whole check
        var baseRead = withScripts;
        try { baseTask.GetAwaiter().GetResult(); }
        catch (Exception e) when (e is HouseCarlUnreadException || HouseCarlClient.PartsMayWork(e))
        {
            log.Warn($"houseCARL check: the base game's own empty script properties were not read, so some of them are listed as open ({HouseCarlParts.Said(e)})");
            (baseRead, key) = (false, null);
        }
        // the same answers read by the same code with the same scripts, mods and record counts: the same report
        var reportKey = key == null || withScripts && (baseKey == null || inputs?.ScriptAssets == null) ? null
            : Hashing.Lines([key, baseKey ?? "-", typeof(HcCheck).Module.ModuleVersionId.ToString(), kept?.CarriersKey ?? "", .. plugins.Select(p => $"{p.Plugin}|{p.Mod}")]);
        if (kept != null)
        {
            kept.Parts = ["base\t" + baseKey, "concord\t" + typeof(HcCheck).Module.ModuleVersionId, "carriers\t" + kept.CarriersKey,
                "mods\t" + Hashing.Lines(plugins.Select(p => $"{p.Plugin}|{p.Mod}"))];
            if (!asked && kept.Read(reportKey) is { } same)
            {
                log.Info("houseCARL check, report: reused");
                return same;
            }
            if (!asked) log.Info("houseCARL check, report: made again, " + kept.Why());
            kept.Key = reportKey;
        }
        HashSet<string>? vanilla = null;
        if (baseRead)
            vanilla = Parse(File.ReadLines(baseFile)).Findings.Where(f => f.Class.StartsWith("unbound", StringComparison.Ordinal))
                .Select(VanillaKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var r = Read(File.ReadLines(file), plugins.ToDictionary(p => p.Plugin, p => p.Mod, StringComparer.OrdinalIgnoreCase),
            scripts, usersOf, withScripts, vanilla, carriers, masters, order);
        return r with { Taken = File.GetLastWriteTime(file).ToString("s"), Faces = withFaces, Seeds = seeds.Count };
    }

    /// <summary>The report as the last run wrote it (Files: hccheck.json first, hccheck.md) and the key it was made under, kept in
    /// KeyFile with a hash of each file, so a report somebody changed or deleted is made again. CarriersKey: the identity of
    /// the file the carriers are counted from.</summary>
    public sealed class KeptReport(string keyFile, string carriersKey, params string[] files)
    {
        public string CarriersKey => carriersKey;
        public string? Key { get; set; }
        /// <summary>What Key is made of beside houseCARL's answers (CheckKey's lines).</summary>
        public string[] Parts { get; set; } = [];
        /// <summary>The last report still stands: nothing to write.</summary>
        public bool Same { get; private set; }

        private string Stamp(string key) => Hashing.Lines([key, .. files.Select(f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))))]);

        public HcCheckReport? Read(string? key)
        {
            if (key == null || !File.Exists(keyFile) || !files.All(File.Exists) || CheckKey.Read(keyFile).FirstOrDefault()?.Trim() != Stamp(key)) return null;
            var r = Json.Read<HcCheckReport>(files[0]);
            Same = r != null;
            return r;
        }

        /// <summary>Why the last report does not stand, in a player's words.</summary>
        public string Why() => !files.All(File.Exists) ? "the last one is not there any more"
            : CheckKey.Read(keyFile) is not { Length: > 1 } was ? "the last one was made by an older Concord"
            : CheckKey.Different(was[1..], Parts) is { Length: > 0 } d ? "different since the last one: " + d : "the last one was changed or did not finish";

        /// <summary>After the report's files are there: written with their key, or (Same) only dated now, as every run dates them.</summary>
        public void Done()
        {
            if (Same) foreach (var f in files) File.SetLastWriteTimeUtc(f, DateTime.UtcNow);
            else if (Key != null) CheckKey.Write(keyFile, Stamp(Key), Parts);
            else if (File.Exists(keyFile)) File.Delete(keyFile);
        }
    }

    /// <summary>houseCARL processes a run starts at once, all its sweeps together (Slot; ~2 GB of memory each on a 4,000-mod list), and the contiguous
    /// plugin chunks per process the list is split into. CONCORD_HC_PROCS=n overrides DefaultProcesses. Every sweep's
    /// rows are assembled the same way (Assemble, FaceOrder), so the file and the report are the same whatever n.</summary>
    public static int Processes => int.TryParse(Environment.GetEnvironmentVariable("CONCORD_HC_PROCS"), out var n) && n > 0 ? n : DefaultProcesses;

    /// <summary>Two: a sweep of 3,692 plugins and all faces peaked at 4.9 GB on 2 processes and 7.1 GB on 3 (Concord's own
    /// ~1 GB in both, 23 Dec), and what runs together stays under 6 GB. One when the machine has fewer than two cores per
    /// process or under 2 GB of memory per process beside 4 GB for the rest (beside 2 GB of what is free now, when other
    /// programs took more than that), and on a small PC (SmallPc).</summary>
    public static readonly int DefaultProcesses = Work.SmallPc.This ? 1 : DefaultFor(Environment.ProcessorCount,
        Math.Min(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, (Util.FreeMemory.Now() ?? long.MaxValue / 2) + (2L << 30)));
    public static int DefaultFor(int cores, long memory) =>
        Math.Clamp(Math.Min(cores / 2, (int)Math.Min(2, (memory - (4L << 30)) / (2L << 30))), 1, 2);
    private const int ChunksPerProcess = 4;

    /// <summary>One houseCARL process slot of the run. Processes bounds the processes of one run together, not one sweep:
    /// the reuse path's facegen, dialogue and changed-plugin sweeps and the base game's call run at once (each could
    /// start Processes of its own: up to 9 processes and ~18 GB, 20 Dec), so every process HcCheck starts takes a slot
    /// first and gives it back when it closes. Waits while Processes slots are taken; cancel ends the wait.</summary>
    public static IDisposable Slot(CancellationToken cancel = default)
    {
        lock (SlotLock)
        {
            while (slotsTaken >= Processes)
            {
                cancel.ThrowIfCancellationRequested();
                Monitor.Wait(SlotLock, 250);
            }
            cancel.ThrowIfCancellationRequested();
            slotsTaken++;
            PeakSlots = Math.Max(PeakSlots, slotsTaken);
        }
        return new SlotHold();
    }

    /// <summary>The most slots taken at once since the last reset (tests).</summary>
    public static int PeakSlots { get; set; }
    private static readonly object SlotLock = new();
    private static int slotsTaken;

    private sealed class SlotHold : IDisposable
    {
        private int done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) == 1) return;
            lock (SlotLock)
            {
                slotsTaken--;
                Monitor.PulseAll(SlotLock);
            }
        }
    }

    /// <summary>Rounds of asking parts again when the load order changed while they ran.</summary>
    private const int EpochRounds = 3;
    /// <summary>Fewer plugins than this per chunk: one call (a process start costs more than the sweep).</summary>
    private const int MinChunk = 50;

    /// <summary>The families houseCARL answers per plugin from that plugin and its masters alone, so their rows can be
    /// kept per plugin (facegen depends on every plugin that touches an NPC and on loose files; dialogue runs over seeds).</summary>
    private static readonly string[] PerPluginFamilies = ["errors", "scripts"];

    /// <summary>The errors / scripts rows of every plugin at its last sweep, with the key it had then (PluginKeys). One
    /// store per family set (hc_check_store_errors_scripts.json), shared by runs with and without facegen / dialogue. Order: the
    /// plugins of that run in list order (WithNoteCarriers).</summary>
    public sealed record PluginStore(string Families, Dictionary<string, StoredPlugin> Plugins, List<string>? Order = null);
    public sealed record StoredPlugin(string Key, List<string> Rows);

    /// <summary>Each plugin's own key: the houseCARL release, the plugin's content hash and, for every master it needs
    /// (masters' masters too), its name, content hash or "missing". What a plugin's errors and scripts rows depend on:
    /// a reference resolves only into the plugin or its masters. scriptsOf: the identity of the script files its records
    /// carry (ScriptTokens), when the scripts family runs. null = no key (a plugin that is no loose file): always swept.</summary>
    public static Func<string, string?> PluginKeys(IEnumerable<(string Plugin, IReadOnlyList<string> Masters)> active,
        Func<string, string?> contentHash, string houseCarl, Func<string, string>? scriptsOf = null)
    {
        var masters = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (p, m) in active) masters.TryAdd(p, m);
        var memo = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        return p =>
        {
            if (memo.TryGetValue(p, out var k)) return k;
            if (contentHash(p) is not { } own) return memo[p] = null;
            var lines = new List<string> { "housecarl " + houseCarl, $"plugin {p.ToLowerInvariant()} {own}" };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { p };
            var todo = new Queue<string>(masters.GetValueOrDefault(p) ?? []);
            var closure = new List<string>();
            while (todo.TryDequeue(out var m))
            {
                if (!seen.Add(m)) continue;
                closure.Add(masters.ContainsKey(m) ? $"master {m.ToLowerInvariant()} {contentHash(m) ?? "no file"}" : $"master {m.ToLowerInvariant()} missing");
                foreach (var mm in masters.GetValueOrDefault(m) ?? []) todo.Enqueue(mm);
            }
            lines.AddRange(closure.Order(StringComparer.Ordinal));
            if (scriptsOf != null) lines.Add("scripts " + scriptsOf(p));
            return memo[p] = Hashing.Lines(lines);
        };
    }

    /// <summary>A sweep that asks houseCARL only for what changed, family by family, and joins the stored rest into the
    /// file one whole sweep writes (Assemble; facegen rows in FaceOrder):
    /// errors / scripts: the plugins whose key (pluginKey) changed (PluginStore);
    /// facegen: the NPCs a change can touch, by formids= (FaceStore, PlanFaces), or the whole list in parts of NPCs
    /// (FaceParts);
    /// dialogue: the stored rows while its key (every plugin, the seeds, the voice / script / .seq files) is unchanged,
    /// else the whole call (a seed's conditions and links resolve into any plugin, so no quest is safe to keep alone).
    /// Everything changed (or reuse false = --force): one sweep in parts as before, whose rows then fill every store.
    /// Returns how many plugins were swept for errors / scripts and a line on the other families.</summary>
    private static (int Swept, string Parts) SweepChanged(JsonObject request, List<string> plugins, List<string> families, string file,
        string workDir, Func<string, long>? weight, Func<string, int>? loadIndex, Func<string, string?>? pluginKey, HcInputs? inputs,
        string? loadOrderKey, bool reuse, RunLog log)
    {
        var perPlugin = families.Intersect(PerPluginFamilies).ToList();
        var withFaces = families.Contains("facegen");
        var withDialogue = families.Contains("dialogue");
        // errors / scripts: the plugins whose key changed
        var storeFile = Path.Combine(workDir, $"hc_check_store_{string.Join("_", perPlugin)}.json");
        var store = reuse && pluginKey != null ? ReadStore<PluginStore>(storeFile, log) : null;
        if (store?.Families != string.Join(",", perPlugin)) store = null;
        // without keys a plugin is always swept; its rows are still assembled the same way (an unsaved store)
        var keys = plugins.ToDictionary(p => p, p => pluginKey == null ? "-" : pluginKey(p), StringComparer.OrdinalIgnoreCase);
        var changed = plugins.Where(p => pluginKey == null || keys[p] is not { } k || store?.Plugins.GetValueOrDefault(p.ToLowerInvariant())?.Key != k).ToList();
        if (store != null && perPlugin.Contains("scripts")) changed = WithNoteCarriers(store, plugins, changed, inputs?.ClassesOf);
        // facegen: reuse, the changed NPCs, or the whole list
        var faceFile = Path.Combine(workDir, "hc_check_store_facegen.json");
        var face = withFaces ? PlanFaces(reuse ? ReadStore<FaceStore>(faceFile, log) : null, plugins, inputs?.Faces, log) : null;
        // dialogue: reuse or the whole call
        var dialogueFile = Path.Combine(workDir, "hc_check_store_dialogue.json");
        var seedsFile = request["seeds"]?.AsArray().FirstOrDefault()?.ToString()?.TrimStart('@');
        var dialogueKey = withDialogue && loadOrderKey != null && inputs != null && seedsFile != null
            ? DialogueKey(loadOrderKey, inputs, File.ReadLines(seedsFile)) : null;
        var dialogue = withDialogue && reuse && dialogueKey != null ? ReadStore<WholeStore>(dialogueFile, log) : null;
        if (dialogue?.Key != dialogueKey) dialogue = null;
        var dialogueAsked = withDialogue && dialogue == null;

        // hand back what reading the plugins used: Concord only waits during the sweep, beside the houseCARL processes
        if (changed.Count > 0 || face is { Reuse: null } || dialogueAsked) GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        var fresh = new List<string>(); // the files houseCARL answered this run
        var lines = new List<string>();
        if (changed.Count == plugins.Count && (face == null || face.Ask == null && face.Reuse == null))
        {
            // everything per plugin and facegen over the whole list: one sweep in parts, as before
            var all = families.Where(f => perPlugin.Contains(f) || f == "facegen" || f == "dialogue" && dialogueAsked).ToList();
            var r = (JsonObject)request.DeepClone();
            r["findings"] = new JsonArray(all.Select(f => (JsonNode)f).ToArray());
            if (!dialogueAsked) r.Remove("seeds");
            var whole = file + ".sweep.jsonl";
            // one process: one call for everything, as before
            SweepInParts(r, plugins, all, whole, workDir, weight, loadIndex, log, face == null || Processes == 1 ? null : FaceParts(face.Now, plugins, null, Processes), plugins);
            fresh.Add(whole);
        }
        else
        {
            var tasks = new List<Task>();
            void Ask(string name, List<string> fams, List<string> scope, List<FacePart>? faceParts = null)
            {
                var r = (JsonObject)request.DeepClone();
                r["findings"] = new JsonArray(fams.Select(f => (JsonNode)f).ToArray());
                if (!fams.Contains("dialogue")) r.Remove("seeds");
                if (scope.Count != plugins.Count)
                {
                    var listFile = Path.GetFullPath(Path.Combine(workDir, $"hc_check_{name}.txt")); // houseCARL takes absolute list paths only
                    Concord.Core.Util.AtomicFile.WriteAllLines(listFile, scope);
                    r["plugins"] = new JsonArray("@" + listFile);
                }
                var to = $"{file}.{name}.jsonl";
                var dir = Path.Combine(workDir, name);
                Directory.CreateDirectory(dir);
                fresh.Add(to);
                tasks.Add(Task.Run(() =>
                {
                    SweepInParts(r, scope, fams, to, dir, weight, loadIndex, log, faceParts, face?.Scope ?? plugins, others: true);
                }));
            }
            // the faces and the changed plugins share one list of parts (and its processes)
            var faceParts = face == null || face.Reuse != null ? null : FaceParts(face.Now, plugins, face.Ask, Processes)
                ?? (face.Ask != null ? [new FacePart(face.Ask, FaceCallSeconds)] : null);
            if (faceParts == null && face is { Reuse: null }) Ask("facegen", ["facegen"], plugins);
            if (dialogueAsked) Ask("dialogue", ["dialogue"], plugins); // in seed parts (SweepInParts)
            if (changed.Count > 0 || faceParts != null)
                Ask("changed", [.. changed.Count > 0 ? perPlugin : [], .. faceParts != null ? new[] { "facegen" } : []], changed, faceParts);
            // the first failure itself (it names the part), not an AggregateException
            Task.WhenAll(tasks).GetAwaiter().GetResult();
        }
        foreach (var f in fresh) lines.AddRange(File.ReadLines(f));
        // every part answered from one state of the load order
        var epochs = fresh.Select(Epoch).Where(e => e.Length > 0).Distinct().ToList();
        if (epochs.Count > 1)
            throw new InvalidOperationException("houseCARL check: the load order changed during the sweep (plugins written while it ran) - run it again");
        var manifest = fresh.OrderBy(f => Epoch(f).Length > 0 ? 0 : 1).Select(f => File.ReadLines(f).FirstOrDefault()).FirstOrDefault(l => l != null)
                       ?? (File.Exists(file) ? File.ReadLines(file).FirstOrDefault() : null);
        var rows = lines.Where(l => l.Length > 0 && !l.Contains("\"housecarl_artifact\"", StringComparison.Ordinal))
            .Select(l => (Family: JsonNode.Parse(l)?["family"]?.ToString() ?? "", Line: l)).ToList();
        // what it failed over is said in this answer; its family is asked again next time, the others are kept
        var failed = rows.Where(x => x.Family == "errors" && x.Line.Contains(AskAgain, StringComparison.Ordinal)).Select(x => x.Line).Distinct(StringComparer.Ordinal)
            .Select(l => (Line: l, Row: JsonNode.Parse(l)!)).Select(x => (x.Line, Asked: x.Row["asked"]?.ToString().Split(',') ?? [], Class: x.Row["class"]?.ToString())).ToList();
        bool Failed(string family) => failed.Any(x => x.Asked.Contains(family));
        // a row about a whole family, a face or a quest is not about the plugin's own errors and scripts
        var beside = failed.Where(x => x.Class == UnreadFamily || !x.Asked.Contains("errors")).Select(x => x.Line).ToHashSet(StringComparer.Ordinal);
        if (failed.Any(x => x.Class == UnreadFamily && x.Asked.Intersect(perPlugin).Any())) foreach (var p in changed) keys[p] = "";
        store = Remember(store, rows.Where(x => perPlugin.Contains(x.Family) && !beside.Contains(x.Line)).Select(x => x.Line).Prepend(""), changed, keys, perPlugin);
        // a plugin that left the list takes its 'unverifiable' notes along (WithNoteCarriers has found their next carrier)
        var listed = plugins.Select(p => p.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in store.Plugins.Where(p => !listed.Contains(p.Key) && NotedScripts(p.Value).Any()).Select(p => p.Key).ToList()) store.Plugins.Remove(gone);
        if (pluginKey != null) Concord.Core.Util.Json.Write(storeFile, store with { Order = plugins });
        var note = new List<string>();
        var wholeLines = new List<string> { "" };
        wholeLines.AddRange(beside);
        if (face != null)
        {
            var freshFaces = rows.Where(x => x.Family == "facegen").Select(x => x.Line).ToList();
            var faces = face.Reuse ?? (face.Kept != null ? MergeFaces(face.Kept, freshFaces) : freshFaces);
            faces = FaceOrder(faces, loadIndex);
            wholeLines.AddRange(faces);
            // faces it failed over: the page of dark faces reads this store as the whole answer, so an older one goes too
            if (Failed("facegen")) File.Delete(faceFile);
            else if (face.Now != null) Concord.Core.Util.Json.Write(faceFile, face.Now with { Rows = faces });
            note.Add(face.Reuse != null ? "facegen reused (no NPC's face depends on what changed)"
                : face.Ask != null ? $"facegen asked for the {face.Ask.Count:N0} NPC(s) the changes touch, the rest reused"
                : "facegen over the whole list" + (face.Why != null ? $" ({face.Why})" : ""));
        }
        if (withDialogue)
        {
            var dialogueRows = dialogue?.Rows ?? rows.Where(x => x.Family == "dialogue").Select(x => x.Line).ToList();
            wholeLines.AddRange(dialogueRows);
            if (dialogueKey != null && dialogueAsked && !Failed("dialogue")) Concord.Core.Util.Json.Write(dialogueFile, new WholeStore(dialogueKey, dialogueRows));
            note.Add(dialogueAsked ? "dialogue asked" : "dialogue reused (its key is unchanged)");
        }
        // only now is the last answer replaced: a check that was refused or stopped before this leaves it and its key
        if (File.Exists(file + ".key")) File.Delete(file + ".key");
        Concord.Core.Util.AtomicFile.WriteAllLines(file, Assemble(store, plugins, perPlugin, manifest, wholeLines));
        foreach (var f in fresh) if (File.Exists(f)) File.Delete(f);
        return (changed.Count, string.Join("; ", note));
    }

    private static T? ReadStore<T>(string path, RunLog log) where T : class
    {
        try { return File.Exists(path) ? Json.Read<T>(path) : null; }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            log.Warn($"houseCARL check: its store {Path.GetFileName(path)} is unreadable, asked again ({e.Message})");
            return null;
        }
    }

    /// <summary>The dialogue family's rows at its last call and the key it had then (DialogueKey).</summary>
    public sealed record WholeStore(string Key, List<string> Rows);

    /// <summary>What the dialogue family reads: every plugin's content, the order and the houseCARL release (LoadOrderKey:
    /// a DIAL / INFO / QUST change in any plugin changes it), the voice, script and .seq files (HcInputs.DialogueAssets)
    /// and the seeds.</summary>
    public static string DialogueKey(string loadOrderKey, HcInputs inputs, IEnumerable<string> seeds) =>
        Hashing.Lines([loadOrderKey, "dialogue " + inputs.DialogueAssets, .. seeds]);

    /// <summary>The facegen rows in one order, whatever sweep wrote them: by the load-order place of the record winner,
    /// then of the defining master, then the local id; one row per NPC.</summary>
    public static List<string> FaceOrder(IEnumerable<string> rows, Func<string, int>? loadIndex)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(int Winner, int Master, uint Id, string FormId, string Line)>();
        foreach (var l in rows)
        {
            var n = JsonNode.Parse(l);
            var formId = n?["formid"]?.ToString() ?? "";
            if (!seen.Add(formId)) continue;
            var colon = formId.IndexOf(':');
            var id = colon > 0 && uint.TryParse(formId.AsSpan(0, colon), System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : 0;
            var master = colon > 0 ? formId[(colon + 1)..] : "";
            list.Add((loadIndex?.Invoke(n?["record_winner"]?.ToString() ?? "") ?? 0, loadIndex?.Invoke(master) ?? 0, id, formId, l));
        }
        return list.OrderBy(x => x.Winner).ThenBy(x => x.Master).ThenBy(x => x.Id).ThenBy(x => x.FormId, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Line).ToList();
    }

    /// <summary>What the facegen (Faces; null = not known, the whole list is asked), dialogue and scripts families read
    /// beside the plugins, the last two as one hash each (AssetKey), and the script classes a plugin's records carry
    /// (EspVmad.Classes; null = not known).</summary>
    public sealed record HcInputs(FaceInputs? Faces, string DialogueAssets, string ScriptAssets, Func<string, IReadOnlyList<string>?>? ClassesOf = null);

    /// <summary>What a dialogue seed reads beside records: voice files, result scripts, .seq files.</summary>
    public static readonly string[] DialoguePaths = ["sound/voice/", "scripts/", "seq/"];
    public static readonly string[] ScriptPaths = ["scripts/"];

    /// <summary>One hash over every virtual Data path under the prefixes: the path, the mod that wins it and that winner's
    /// identity (a loose file's size and write time; an archive's path, size and write time). stat false leaves loose files'
    /// size and time out (the dialogue family checks a voice file is there, not what it holds). It cannot see a loose file
    /// rewritten with the same size and write time.</summary>
    public static string AssetKey(Concord.Core.Vfs.VirtualData v, IEnumerable<string> prefixes, bool stat = true)
    {
        var archives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Id(string path, Func<string, string> make)
        {
            lock (archives) if (archives.TryGetValue(path, out var s)) return s;
            var made = make(path);
            lock (archives) archives[path] = made;
            return made;
        }
        static string Stat(string path) => new FileInfo(path) is { Exists: true } fi ? $"{fi.Length} {fi.LastWriteTimeUtc.Ticks}" : "gone";
        var pre = prefixes.ToArray();
        var entries = v.Files.Where(kv => pre.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal)) && kv.Value.Count > 0)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        var lines = new string[entries.Count];
        using var meter = RunLog.Counting(null, $"what the check reads beside the plugins ({string.Join(", ", pre)})", entries.Count, "files");
        Parallel.For(0, entries.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            using var counted = meter.One();
            var (rel, providers) = (entries[i].Key, entries[i].Value);
            var w = providers[^1];
            lines[i] = w.Loose
                ? $"{rel} {w.Layer} {(stat ? Stat(w.FullPath) : "")}"
                : $"{rel} {w.Layer} bsa {CheckKey.PathId(w.FullPath)} {Id(w.FullPath, Stat)}";
        });
        return Hashing.Lines(lines);
    }

    /// <summary>The store with the swept plugins' errors / scripts rows (from a sweep's JSONL) and keys put in; a plugin
    /// with no rows is stored empty, so its next unchanged run reuses "nothing found".</summary>
    public static PluginStore Remember(PluginStore? store, IEnumerable<string> sweep, List<string> swept,
        IReadOnlyDictionary<string, string?> keys, List<string> perPlugin)
    {
        store ??= new PluginStore(string.Join(",", perPlugin), []);
        var rows = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in sweep.Skip(1).Where(l => l.Length > 0))
            if (JsonNode.Parse(line) is JsonObject o && o["family"]?.ToString() is { } f && perPlugin.Contains(f) && o["plugin"]?.ToString() is { } p)
            {
                if (!rows.TryGetValue(p, out var list)) rows[p] = list = [];
                list.Add(line);
            }
        foreach (var p in swept)
            // a plugin it failed over: its row is for this answer, without a key it is asked again
            if (keys.GetValueOrDefault(p) is { } k)
                store.Plugins[p.ToLowerInvariant()] = new StoredPlugin(rows.GetValueOrDefault(p)?.Any(l => l.Contains(AskAgain, StringComparison.Ordinal)) == true ? "" : k, rows.GetValueOrDefault(p) ?? []);
            else store.Plugins.Remove(p.ToLowerInvariant());
        return store;
    }

    /// <summary>One sweep's file from the store: a manifest (the newest sweep's, totals = the rows, "parts" set so Read
    /// settles houseCARL's per-process spellings), the per-plugin families' rows family by family in list order (a repeated
    /// 'unverifiable' script note once, as Join), then the whole-list families' rows.</summary>
    public static List<string> Assemble(PluginStore store, List<string> plugins, List<string> perPlugin, string? manifestLine, List<string>? wholeLines)
    {
        var parsed = plugins.Select(p => (store.Plugins.GetValueOrDefault(p.ToLowerInvariant())?.Rows ?? [])
            .Select(l => (Family: JsonNode.Parse(l)?["family"]?.ToString() ?? "", Line: l)).ToList()).ToList();
        var output = new List<string>();
        var seenUnverifiable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var family in perPlugin)
            foreach (var rows in parsed)
                foreach (var (f, line) in rows)
                {
                    if (f != family) continue;
                    if (family == "scripts" && JsonNode.Parse(line) is { } n && n["class"]?.GetValue<string>() == "unverifiable" &&
                        !seenUnverifiable.Add(n["script"]?.ToString() ?? "")) continue;
                    output.Add(line);
                }
        if (wholeLines != null) output.AddRange(wholeLines.Skip(1).Where(l => l.Length > 0));
        var m = manifestLine != null && JsonNode.Parse(manifestLine) is JsonObject o ? o : new JsonObject { ["housecarl_artifact"] = 1, ["tool"] = "housecarl_check" };
        m["total"] = output.Count;
        m["row_count"] = output.Count;
        m["parts"] = Math.Max(2, m["parts"]?.GetValue<int>() ?? 0);
        m["reused_plugins"] = true;
        return output.Prepend(m.ToJsonString()).ToList();
    }

    /// <summary>The errors and scripts families report per swept plugin, in list order (errors rows, then scripts rows),
    /// so contiguous chunks of the list, swept by a few houseCARL processes at once and joined family by family in
    /// chunk order, give the rows of one whole sweep. facegen reports one row per NPC in the order of the plugin that
    /// wins its record: the chunks' rows are joined with an NPC two chunks name once, in that order. houseCARL writes
    /// one row per script for repeated 'unverifiable' notes; a later chunk's repeat is dropped the same way. dialogue
    /// (seeds) runs as one whole-list call beside them. All parts must answer from one state of the load order (one
    /// epoch); parts of an older epoch are asked again once.
    /// faceParts: the facegen family by NPC (formids= over the plugins faceScope) in place of by plugin.</summary>
    private static void SweepInParts(JsonObject request, List<string> plugins, List<string> families, string file, string workDir,
        Func<string, long>? weight, Func<string, int>? loadIndex, RunLog log, List<FacePart>? faceParts = null, List<string>? faceScope = null, bool others = false)
    {
        faceParts ??= [];
        var perPlugin = families.Where(f => f is "errors" or "scripts" || f == "facegen" && faceParts.Count == 0).ToList();
        var whole = families.Except(perPlugin).Where(f => f != "facegen").ToList();
        var chunks = Chunks(plugins, weight, perPlugin.Count == 0 ? 0 : Math.Max(1, Math.Min(Processes * ChunksPerProcess, plugins.Count / MinChunk)));
        // dialogue answers seed by seed, in seed order, ~4 s a seed on 3,688 plugins (8,224 seeds: ~9 h in one call, 20 Dec):
        // contiguous seed parts on every process, their rows joined in order (JoinSeeds)
        var seeds = whole.Contains("dialogue") ? Seeds(request) : null;
        var seedChunks = seeds == null ? [] : Chunks(seeds, null, Math.Min(Processes * ChunksPerProcess, seeds.Count / MinSeeds));
        if (faceParts.Count == 0 && (chunks.Count <= 1 && whole.Count == 0 || chunks.Count == 0 && whole.Count > 0 && seedChunks.Count <= 1 || Processes == 1))
        {
            // one call, as before
            using var oneBeat = log.Heartbeat(() => $"houseCARL check: still checking {string.Join(" / ", families)} over {plugins.Count} plugins in one call");
            var mixed = whole.Count > 0 && perPlugin.Count > 0;
            try
            {
                Ask([new Part(file, request, Timeout(request, 1), $"the whole list ({plugins.Count} plugins)")], log, others: others);
                return;
            }
            // its two halves are asked differently (plugins and quests): by the parts below, one after the other
            catch (Exception e) when (mixed && HouseCarlClient.PartsMayWork(e))
            {
                log.Warn($"{HouseCarlParts.Said(e)} - asked in smaller parts, to go on without what fails");
            }
        }
        var partsDir = Path.GetFullPath(Path.Combine(workDir, "hc_check_parts")); // houseCARL takes absolute list paths only
        if (Directory.Exists(partsDir)) Directory.Delete(partsDir, true);
        Directory.CreateDirectory(partsDir);
        var jobs = new List<Part>();
        var total = Math.Max(1, plugins.Sum(p => Math.Max(1, weight?.Invoke(p) ?? 1)));
        for (var i = 0; i < chunks.Count; i++)
        {
            var listFile = Path.Combine(partsDir, $"plugins_{i:D3}.txt");
            Concord.Core.Util.AtomicFile.WriteAllLines(listFile, chunks[i]);
            var r = (JsonObject)request.DeepClone();
            r["findings"] = new JsonArray(perPlugin.Select(f => (JsonNode)f).ToArray());
            r["plugins"] = new JsonArray("@" + listFile);
            r.Remove("seeds");
            var share = (double)chunks[i].Sum(p => Math.Max(1, weight?.Invoke(p) ?? 1)) / total;
            jobs.Add(new Part(Path.Combine(partsDir, $"part_{i:D3}.jsonl"), r, PartTimeout(share),
                $"part {i + 1} of {chunks.Count} ({Names(chunks[i])}; the list: {listFile})", chunks[i].Count,
                // beside face parts, whose weight is in seconds, a chunk's is too
                faceParts.Count == 0 ? share : share * PluginSeconds + 2));
        }
        if (faceParts.Count > 0)
        {
            var scopeFile = Path.Combine(partsDir, "face_plugins.txt");
            Concord.Core.Util.AtomicFile.WriteAllLines(scopeFile, faceScope ?? plugins);
            var npcs = faceParts.Sum(p => p.Npcs.Count);
            for (var i = 0; i < faceParts.Count; i++)
            {
                var idFile = Path.Combine(partsDir, $"npcs_{i:D3}.txt");
                Concord.Core.Util.AtomicFile.WriteAllLines(idFile, faceParts[i].Npcs);
                var r = (JsonObject)request.DeepClone();
                r["findings"] = new JsonArray("facegen");
                r["plugins"] = new JsonArray("@" + scopeFile);
                r["formids"] = new JsonArray("@" + idFile);
                r.Remove("seeds");
                // the longest calls start first
                jobs.Insert(i, new Part(Path.Combine(partsDir, $"faces_{i:D3}.jsonl"), r, PartTimeout(faceParts[i].Seconds / 600),
                    $"faces part {i + 1} of {faceParts.Count} ({faceParts[i].Npcs.Count} of {npcs} NPCs; the list: {idFile})", 0, faceParts[i].Seconds, faceParts[i].Npcs.Count));
            }
        }
        string? wholeFile = null;
        var seedParts = new List<string>();
        if (whole.Count > 0)
        {
            var r = (JsonObject)request.DeepClone();
            r["findings"] = new JsonArray(whole.Select(f => (JsonNode)f).ToArray());
            wholeFile = Path.Combine(partsDir, "whole.jsonl");
            if (seedChunks.Count > 1)
                for (var i = 0; i < seedChunks.Count; i++)
                {
                    var seedFile = Path.Combine(partsDir, $"seeds_{i:D3}.txt");
                    Concord.Core.Util.AtomicFile.WriteAllLines(seedFile, seedChunks[i]);
                    var s = (JsonObject)r.DeepClone();
                    s["seeds"] = new JsonArray("@" + seedFile);
                    seedParts.Add(Path.Combine(partsDir, $"whole_{i:D3}.jsonl"));
                    // the longest calls start first
                    jobs.Insert(i, new Part(seedParts[^1], s, Timeout(s, 1), $"{string.Join(" / ", whole)} part {i + 1} of {seedChunks.Count} " +
                        $"(seeds {seedChunks[i][0]} to {seedChunks[i][^1]}; the list: {seedFile})"));
                }
            else jobs.Insert(0, new Part(wholeFile, r, Timeout(r, 1), $"{string.Join(" / ", whole)} over the whole list ({plugins.Count} plugins)"));
        }
        if (seeds != null) log.Info($"houseCARL check: dialogue over {seeds.Count} seeds in {Math.Max(1, seedChunks.Count)} part(s) - about {SecondsPerSeed * seeds.Count / 60 / Math.Min(Processes, Math.Max(1, seedChunks.Count)):0} min");
        // a new user sees this line minutes before the next one (a first sweep of ~3,700 plugins: ~7 min, 20 Dec)
        if (chunks.Count > 0 || faceParts.Count > 0) log.Info($"houseCARL check: sweeping {string.Join(" and ", Swept())} in {jobs.Count} part(s) on {Math.Min(Processes, jobs.Count)} houseCARL process(es) - minutes on a large list");
        IEnumerable<string> Swept()
        {
            if (chunks.Count > 0) yield return $"{plugins.Count} plugins";
            if (faceParts.Count > 0) yield return $"the faces of {faceParts.Sum(p => p.Npcs.Count):N0} NPCs";
        }
        // the count of the whole check (shared with the sweeps that run beside this one), a line about once a second
        using var count = SweepCount.Join(log, jobs);
        Ask(jobs, log, count.Did, count.Began, others);
        // one state of the load order: parts answered from an older epoch than the newest are asked again
        for (var round = 1; ; round++)
        {
            var epochs = jobs.ToDictionary(j => j.File, j => Epoch(j.File));
            // a part whose plugins houseCARL cannot read at all has no epoch
            var newest = jobs.Where(j => epochs[j.File].Length > 0).OrderByDescending(j => File.GetLastWriteTimeUtc(j.File)).Select(j => epochs[j.File]).FirstOrDefault();
            var stale = jobs.Where(j => epochs[j.File].Length > 0 && epochs[j.File] != newest).ToList();
            if (stale.Count == 0) break;
            if (round > EpochRounds)
                throw new InvalidOperationException("houseCARL check: the load order kept changing during the sweep (plugins written while it ran) - run it again");
            log.Warn($"houseCARL check: the load order changed during the sweep - {stale.Count} of {jobs.Count} part(s) asked again");
            count.Add(stale);
            Ask(stale, log, count.Did, count.Began);
        }
        if (seedParts.Count > 0) JoinSeeds(seedParts, chunks.Count == 0 && faceParts.Count == 0 ? file : wholeFile!);
        if (chunks.Count > 0 || faceParts.Count > 0)
            Join(jobs.Where(j => j.File != wholeFile && !seedParts.Contains(j.File)).Select(j => j.File).ToList(), wholeFile, file, loadIndex);
        log.Info($"houseCARL check: {chunks.Count} chunk(s) of the plugin list{(faceParts.Count > 0 ? $" + the faces in {faceParts.Count} part(s)" : "")}{(wholeFile != null ? $" + {string.Join(" / ", whole)} over the whole list" : "")}" +
                 $"{(seedParts.Count > 0 ? $" in {seedParts.Count} seed part(s)" : "")} on {Math.Min(Processes, jobs.Count)} houseCARL process(es)");
        Directory.Delete(partsDir, true);
    }

    /// <summary>The plugin check's count: plugins checked of the plugins asked, over every sweep in parts that runs at once
    /// (facegen, dialogue and the changed plugins run side by side; one count, not three that take turns). houseCARL says
    /// nothing inside a call (housecarl_check 2.2.3 sends no notifications/progress for a progressToken and writes its
    /// to_file at the end, tested 22 Dec), so the count moves when a part ends; between part ends each line gives a
    /// time estimate from the rate of the parts done so far, marked "about". A sweep of whole-list or dialogue seed parts
    /// only counts parts.</summary>
    private sealed class SweepCount : IDisposable
    {
        private static readonly object Gate = new();
        private static SweepCount? _now;
        private readonly RunLog.Meter _meter;
        private long _plugins, _pluginsDone, _parts, _partsDone;
        private int _users;
        // the time estimate: each plugin part's share of the list (by size, how the chunks are cut), when it began and
        // how long the answered ones took
        private readonly Dictionary<Part, long> _began = [];
        private readonly HashSet<Part> _open = [];
        private double _doneWeight, _doneSeconds;

        private SweepCount(RunLog log)
        {
            _meter = log.Part("houseCARL check", 0, "plugins checked").With(Words).Eta(Left);
        }

        public static SweepCount Join(RunLog log, List<Part> parts)
        {
            lock (Gate)
            {
                _now ??= new SweepCount(log);
                _now._users++;
                _now.Add(parts);
                return _now;
            }
        }

        /// <summary>More parts to answer (a sweep that joins, or parts asked again).</summary>
        public void Add(List<Part> parts)
        {
            lock (Gate)
            {
                _plugins += parts.Sum(p => p.Plugins);
                _parts += parts.Count;
                foreach (var p in parts.Where(p => p.Weight > 0)) _open.Add(p);
                Show();
            }
        }

        public void Began(Part p)
        {
            lock (Gate) _began[p] = Environment.TickCount64;
        }

        public void Did(Part p)
        {
            lock (Gate)
            {
                _pluginsDone += p.Plugins;
                _partsDone++;
                if (p.Weight > 0 && _began.TryGetValue(p, out var t0))
                {
                    (_doneWeight, _doneSeconds) = (_doneWeight + p.Weight, _doneSeconds + (Environment.TickCount64 - t0) / 1000.0);
                    _open.Remove(p);
                }
                Show();
            }
        }

        private void Show()
        {
            _meter.Unit = _plugins > 0 ? "plugins checked" : "parts done";
            _meter.SetTotal(_plugins > 0 ? _plugins : _parts);
            _meter.Set(_plugins > 0 ? _pluginsDone : _partsDone);
        }

        /// <summary>Seconds left, about: the open parts' work at the seconds per share the answered parts took, less what
        /// the running ones have done, spread over the processes; below 0 once they run past that. Null until a part is
        /// answered.</summary>
        private double? Left()
        {
            lock (Gate)
            {
                var now = Environment.TickCount64;
                return EstimateLeft(_open.Select(p => (p.Weight, _began.TryGetValue(p, out var t0) ? (now - t0) / 1000.0 : (double?)null)),
                    _doneWeight, _doneSeconds, Processes);
            }
        }

        private string Words()
        {
            long parts, partsDone, longest;
            int open, faces;
            lock (Gate)
            {
                (parts, partsDone, open, faces) = (_parts, _partsDone, _open.Count, _open.Sum(p => p.Faces));
                longest = _open.Max(p => _began.TryGetValue(p, out var t0) ? Environment.TickCount64 - t0 : (long?)null) ?? 0;
            }
            var words = HcCheck.Words(parts, partsDone, open, Left(), longest);
            // the plugins alone would stand still while the faces are checked
            return faces > 0 ? $"{words}, {faces:N0} NPC faces to go" : words;
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (--_users > 0) return;
                _meter.Dispose();
                _now = null;
            }
        }
    }

    /// <summary>The sentence after the plugin check's count: what is left, from the parts answered so far; the parts that
    /// run past that (Left at 0 or below), with how long the longest has worked.</summary>
    internal static string Words(long parts, long partsDone, int open, double? left, long longestMs) => left switch
    {
        null when partsDone == 0 => $"houseCARL answers in {parts} part{(parts == 1 ? "" : "s")}, a minute or more each",
        null => $"{partsDone} of {parts} parts answered",
        // the first parts say little about the rest ("about 1577 min left", then 221; first-user test 23 Dec): no time before a third is in
        > 0 when partsDone * 3 < parts => $"{partsDone} of {parts} parts answered, the time left shows later",
        <= 0 when open == 1 => $"the last part is a big one: working {RunLog.Took(longestMs)}",
        <= 0 => $"the last {open} parts are big ones: working {RunLog.Took(longestMs)}",
        < 90 => $"about {Math.Max(10, Math.Round(left.Value / 10) * 10):0} s left",
        _ => $"about {Math.Round(left.Value / 60):0} min left",
    };

    /// <summary>The plugin check's time left, about (SweepCount): the open parts' shares at the seconds per share the
    /// answered parts took, less what the running ones (RunningFor seconds so far) have done, spread over the processes;
    /// below 0 once the running parts are past that. Null until a part is answered.</summary>
    public static double? EstimateLeft(IEnumerable<(double Weight, double? RunningFor)> open, double doneWeight, double doneSeconds, int processes)
    {
        var parts = open.ToList();
        if (doneWeight <= 0 || parts.Count == 0) return null;
        var perShare = doneSeconds / doneWeight;
        return parts.Sum(p => p.Weight * perShare - (p.RunningFor ?? 0)) / Math.Max(1, Math.Min(processes, parts.Count));
    }

    /// <summary>One call of a sweep in parts: its answer file, request, time allowed (PartTimeout) and the words that name
    /// it when it fails (its plugins and the list file, which a failed sweep leaves in hc_check_parts); Plugins: how many
    /// plugins it sweeps (0 for a whole-list or seed part), for the progress line; Weight: its share of the list by plugin
    /// size (how the chunks are cut), or seconds, for the time estimate; Faces: how many NPCs' faces it checks.</summary>
    private sealed record Part(string File, JsonObject Request, TimeSpan Timeout, string What, int Plugins = 0, double Weight = 0, int Faces = 0);

    /// <summary>The parts on up to Processes houseCARL processes, each holding a Slot shared with the run's other sweeps. A process that dies or stops working is replaced and its part
    /// asked once more (HouseCarlClient.CallFresh); a part that is refused or fails twice is asked in halves (Halves) and what
    /// fails alone is left out and named. A part that times out, or whose halves fail too, stops the other workers at once
    /// (their processes are closed) and the sweep fails with the part named. Nothing is joined from a failed sweep.</summary>
    private static void Ask(List<Part> todo, RunLog log, Action<Part>? done = null, Action<Part>? began = null, bool others = false)
    {
        var queue = new System.Collections.Concurrent.ConcurrentQueue<Part>(todo);
        using var stop = new CancellationTokenSource();
        Exception? failed = null;
        others |= todo.Count > 1;
        var workers = Enumerable.Range(0, Math.Min(Processes, todo.Count)).Select(_ => Task.Run(() =>
        {
            HouseCarlClient? hc = null;
            IDisposable? slot = null;
            try
            {
                // a process slot shared with the run's other sweeps (Slot); a worker that gets one after the queue
                // emptied gives it straight back
                if (!queue.IsEmpty) slot = Slot(stop.Token);
                while (!stop.IsCancellationRequested && queue.TryDequeue(out var job))
                {
                    job.Request["to_file"] = job.File;
                    began?.Invoke(job);
                    try { AddRefused(job, HouseCarlClient.CallFresh(ref hc, "housecarl_check", job.Request, job.Timeout, job.What, stop.Token, goOn: true), log); }
                    catch (HouseCarlUnreadException) { Concord.Core.Util.AtomicFile.WriteAllLines(job.File, [NoRows]); }
                    catch (Exception e) when (HouseCarlClient.PartsMayWork(e) && Names(job.Request) is { Names.Count: > 0 } names && (others || names.Names.Count > 1))
                    {
                        log.Warn($"{HouseCarlParts.Said(e)} - {job.What} is asked in smaller parts, to go on without what fails");
                        Halves(job, names.Key, names.Names, e, ref hc, log, others, stop.Token);
                    }
                    AddUnread(job, hc);
                    // the count moves per part (SweepCount); a stop asked for ends the sweep here (M15)
                    Util.Cancel.Check();
                    done?.Invoke(job);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref failed, e, null);
                stop.Cancel();
            }
            finally
            {
                hc?.Dispose(); // closed before its slot is given back
                slot?.Dispose();
            }
        })).ToArray();
        Task.WaitAll(workers);
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
    }

    private const string NoRows = "{\"housecarl_artifact\":1,\"tool\":\"housecarl_check\",\"total\":0,\"row_count\":0}";

    /// <summary>What a request can be cut by, and its names: the quests of the dialogue family (seeds), the NPCs of a face part
    /// (formids), else its plugins. No names when it asks for quests and plugins at once (SweepInParts takes that apart).</summary>
    private static (string Key, List<string> Names) Names(JsonObject request)
    {
        var dialogue = request["findings"]?.AsArray().Any(f => f?.ToString() == "dialogue") == true;
        if (dialogue && request["findings"]!.AsArray().Count > 1) return ("", []);
        var key = dialogue ? "seeds" : request["formids"] != null ? "formids" : "plugins";
        return (key, HouseCarlClient.Named(new JsonObject { ["plugins"] = request[key]?.DeepClone() }));
    }

    /// <summary>A part that failed, asked in halves of its names (HouseCarlParts); the answers joined are the part's answer, with a
    /// row for each name that failed alone.</summary>
    private static void Halves(Part job, string key, List<string> names, Exception why, ref HouseCarlClient? hc, RunLog log, bool others, CancellationToken cancel)
    {
        var answers = new List<(int At, string File)>();
        var client = hc;
        try
        {
            var alone = HouseCarlParts.Ask(names, why, (at, part) =>
            {
                Util.Cancel.Check();
                var (list, answer) = (Path.GetFullPath($"{job.File}.list.txt"), $"{job.File}.{at}-{part.Count}.jsonl");
                Concord.Core.Util.AtomicFile.WriteAllLines(list, part);
                var r = (JsonObject)job.Request.DeepClone();
                r[key] = new JsonArray("@" + list);
                r["to_file"] = answer;
                var own = new Part(answer, r, job.Timeout, "");
                try { AddRefused(own, HouseCarlClient.CallOnce(ref client, "housecarl_check", r, job.Timeout, cancel, goOn: true), log); }
                catch { File.Delete(answer); throw; }
                finally { File.Delete(list); }
                AddUnread(own, client);
                answers.Add((at, answer));
            }, others);
            // nothing answered at all: before the plugins are blamed, houseCARL has to answer for the game's own file
            if (answers.Count == 0)
            {
                var (r, probe) = ((JsonObject)job.Request.DeepClone(), $"{job.File}.probe.jsonl");
                foreach (var k in new[] { "seeds", "formids" }) r.Remove(k);
                (r["findings"], r["plugins"], r["to_file"]) = (new JsonArray("errors"), new JsonArray("Skyrim.esm"), probe);
                try { HouseCarlClient.CallOnce(ref client, "housecarl_check", r, job.Timeout, cancel, goOn: true); }
                catch (Exception e) when (HouseCarlClient.PartsMayWork(e)) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(why); }
                finally { File.Delete(probe); }
            }
            if (answers.Count == 0) Concord.Core.Util.AtomicFile.WriteAllLines(job.File, [NoRows]);
            else if (key == "seeds") JoinSeeds(answers.OrderBy(a => a.At).Select(a => a.File).ToList(), job.File);
            else Join(answers.OrderBy(a => a.At).Select(a => a.File).ToList(), null, job.File);
            foreach (var (name, reason) in alone.Take(20)) log.Warn($"houseCARL fails over {name}, the check goes on without it ({reason})");
            if (alone.Count > 20) log.Warn($"houseCARL: and {alone.Count - 20} more like that, all in the report");
            AddRows(job.File, alone.Select(a => Skipped(a.Key, a.Value, again: true, Asked(job.Request))));
        }
        finally
        {
            hc = client;
            foreach (var (_, f) in answers) File.Delete(f);
        }
    }

    /// <summary>A row for each plugin of the part houseCARL cannot read, in the family that says what cannot be read.</summary>
    private static void AddUnread(Part job, HouseCarlClient? hc)
    {
        if (hc is not { Unread.Count: > 0 }) return;
        // a part without the errors: another part names the plugin. Only a file in use is said here, or its faces count as checked
        if (job.Request["findings"]?.AsArray().Any(f => f?.ToString() == "errors") != true)
        {
            if (Asked(job.Request) == "facegen")
                AddRows(job.File, HouseCarlClient.Named(job.Request).Where(p => hc.Unread.TryGetValue(p, out var why) && HouseCarlClient.MayPass(why)).Select(p => Skipped(p, hc.Unread[p], again: true, "facegen")));
            return;
        }
        AddRows(job.File, HouseCarlClient.Named(job.Request).Where(hc.Unread.ContainsKey).Select(p => Skipped(p, hc.Unread[p], HouseCarlClient.MayPass(hc.Unread[p]), Asked(job.Request))));
    }

    /// <summary>A row for each family that refused while the others of the call answered: no findings there is not "nothing found".</summary>
    private static void AddRefused(Part job, string answer, RunLog log)
    {
        var refused = HouseCarlClient.NotAnswered(answer);
        foreach (var (family, why) in refused) log.Warn($"houseCARL did not check \"{family}\" for {(job.What.Length > 0 ? job.What : "a part of the list")}, the rest goes on ({why})");
        if (refused.Count > 0) AddRows(job.File, refused.Select(f => Skipped("", $"{f.Family}: {f.Why}", again: true, f.Family)));
    }

    private static void AddRows(string file, IEnumerable<string> more)
    {
        var lines = File.ReadLines(file).Where(l => l.Length > 0).ToList();
        var there = lines.ToHashSet(StringComparer.Ordinal);
        var rows = more.Where(there.Add).ToList();
        if (rows.Count == 0) return;
        var m = JsonNode.Parse(lines[0])!.AsObject();
        foreach (var count in new[] { "total", "row_count" }) m[count] = (m[count]?.GetValue<int>() ?? 0) + rows.Count;
        Concord.Core.Util.AtomicFile.WriteAllLines(file, [m.ToJsonString(), .. lines.Skip(1), .. rows]);
    }

    /// <summary>The time one call may take for a share (0..1, by plugin weight) of the list: 10 minutes plus 50 for the
    /// whole list. 3,688 plugins took 290-370 s on one to three processes (20 Dec), so this is a wall for a call that
    /// keeps working without end; a dead or stuck process is noticed within HouseCarlClient.StallAfter.
    /// CONCORD_HC_PART_MIN=n sets the minutes for the whole list (tests).</summary>
    public static TimeSpan PartTimeout(double share)
    {
        var whole = int.TryParse(Environment.GetEnvironmentVariable("CONCORD_HC_PART_MIN"), out var m) && m > 0 ? m : 60.0;
        return TimeSpan.FromMinutes(whole / 6 + whole * 5 / 6 * Math.Clamp(share, 0, 1));
    }

    /// <summary>errors and scripts over the whole list on one process (23 Dec, 3,692 plugins: 25 s and 52 s).</summary>
    private const double PluginSeconds = 75;
    /// <summary>Measured 20 Dec on 3,688 plugins: 20 seeds 138 s, 200 seeds 849 s (one process).</summary>
    private const double SecondsPerSeed = 4;
    /// <summary>Fewer seeds than this per part: not split (a call's ~60 s start costs more than its share).</summary>
    private const int MinSeeds = 200;

    /// <summary>A call's time: PartTimeout of its share, plus five times the measured time of its dialogue seeds.</summary>
    private static TimeSpan Timeout(JsonObject request, double share) =>
        PartTimeout(share) + TimeSpan.FromSeconds(5 * SecondsPerSeed * (request["findings"]?.AsArray().Any(f => f?.ToString() == "dialogue") == true
            ? Seeds(request)?.Count ?? 0 : 0));

    /// <summary>The seeds a request names in a file (seeds=["@file"]); null for none or inline seeds.</summary>
    private static List<string>? Seeds(JsonObject request) =>
        request["seeds"] is JsonArray { Count: 1 } a && a[0]?.ToString() is { } s && s.StartsWith('@') && File.Exists(s[1..])
            ? File.ReadLines(s[1..]).Where(l => l.Trim().Length > 0).ToList() : null;

    /// <summary>One dialogue answer from its seed parts: houseCARL reports dialogue seed by seed in seed order, so the
    /// parts' rows in part order are the rows of one call; the manifest is the first part's with the counts summed.</summary>
    public static void JoinSeeds(List<string> parts, string file)
    {
        JsonObject? m = null;
        var rows = new List<string>();
        var total = 0;
        var notes = new List<string>();
        foreach (var p in parts)
        {
            var lines = File.ReadLines(p).ToList();
            var pm = JsonNode.Parse(lines[0])!.AsObject();
            m ??= (JsonObject)pm.DeepClone();
            total += pm["total"]?.GetValue<int>() ?? 0;
            notes.AddRange(pm["notes"]?.AsArray().Select(n => n?.ToString()).OfType<string>() ?? []);
            rows.AddRange(lines.Skip(1).Where(l => l.Length > 0));
        }
        m!["total"] = total;
        m["row_count"] = rows.Count;
        m["notes"] = new JsonArray(notes.Distinct().Select(n => (JsonNode)n).ToArray());
        Concord.Core.Util.AtomicFile.WriteAllLines(file, rows.Prepend(m.ToJsonString()));
    }

    /// <summary>A part's first plugins, for a message.</summary>
    private static string Names(List<string> plugins) =>
        string.Join(", ", plugins.Take(3)) + (plugins.Count > 3 ? $" and {plugins.Count - 3} more" : "");

    /// <summary>The list in contiguous chunks of about equal weight (plugin file size: the sweep reads every record).</summary>
    public static List<List<string>> Chunks(List<string> plugins, Func<string, long>? weight, int count)
    {
        if (count <= 0 || plugins.Count == 0) return [];
        var w = plugins.Select(p => Math.Max(1, weight?.Invoke(p) ?? 1)).ToList();
        var total = w.Sum();
        var chunks = new List<List<string>> { new() };
        long acc = 0;
        for (var i = 0; i < plugins.Count; i++)
        {
            if (chunks[^1].Count > 0 && acc >= total * chunks.Count / count && chunks.Count < count) chunks.Add([]);
            chunks[^1].Add(plugins[i]);
            acc += w[i];
        }
        return chunks;
    }

    private static string Epoch(string file)
    {
        using var r = new StreamReader(file);
        return JsonNode.Parse(r.ReadLine() ?? "{}")?["epoch"]?.ToString() ?? "";
    }

    /// <summary>One sweep's file from its parts: a manifest (the first part's, totals summed), then each per-plugin family's
    /// rows chunk by chunk, facegen's by the load-order place of each NPC's record winner (loadIndex), then the
    /// whole-list part's rows.</summary>
    public static void Join(List<string> parts, string? wholePart, string file, Func<string, int>? loadIndex = null)
    {
        var manifests = new List<JsonObject>();
        var rows = new List<List<(string Family, string Line)>>();
        foreach (var p in parts.Append(wholePart).OfType<string>())
        {
            var lines = File.ReadLines(p).ToList();
            manifests.Add(JsonNode.Parse(lines[0])!.AsObject());
            rows.Add(lines.Skip(1).Where(l => l.Length > 0)
                .Select(l => (JsonNode.Parse(l)?["family"]?.GetValue<string>() ?? "", l)).ToList());
        }
        var output = new List<string>();
        var seenUnverifiable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var family in new[] { "errors", "scripts" })
            for (var i = 0; i < parts.Count; i++)
                foreach (var (f, line) in rows[i])
                {
                    if (f != family) continue;
                    if (family == "scripts" && JsonNode.Parse(line) is { } n && n["class"]?.GetValue<string>() == "unverifiable" &&
                        !seenUnverifiable.Add(n["script"]?.ToString() ?? "")) continue;
                    output.Add(line);
                }
        // an NPC several chunks' plugins touch is one row of the whole sweep (and one finding in its total)
        var faces = new List<(int Place, string Line)>();
        var seenFaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dropped = 0;
        for (var i = 0; i < parts.Count; i++)
            foreach (var (f, line) in rows[i])
            {
                if (f != "facegen") continue;
                var n = JsonNode.Parse(line);
                if (!seenFaces.Add(n?["formid"]?.ToString() ?? "")) { dropped++; continue; }
                faces.Add((loadIndex?.Invoke(n?["record_winner"]?.ToString() ?? "") ?? 0, line));
            }
        output.AddRange(faces.OrderBy(x => x.Place).Select(x => x.Line)); // stable: chunk order within one winner
        if (wholePart != null) output.AddRange(rows[^1].Select(r => r.Line));
        var m = (JsonObject)(manifests.FirstOrDefault(x => x["epoch"] != null) ?? manifests[0]).DeepClone();
        m["total"] = manifests.Sum(x => x["total"]?.GetValue<int>() ?? 0) - dropped;
        m["row_count"] = output.Count;
        m["parts"] = manifests.Count;
        m["notes"] = new JsonArray(manifests.SelectMany(x => x["notes"]?.AsArray().Select(n => n?.ToString()) ?? []).OfType<string>()
            .Distinct().Select(n => (JsonNode)n).ToArray());
        Concord.Core.Util.AtomicFile.WriteAllLines(file, output.Prepend(m.ToJsonString()));
    }

    /// <summary>houseCARL's JSONL (line 1 = the manifest): the manifest and every finding.</summary>
    public static (JsonObject? Manifest, List<HcFinding> Findings) Parse(IEnumerable<string> lines)
    {
        JsonObject? manifest = null;
        var findings = new List<HcFinding>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line) || JsonNode.Parse(line) is not JsonObject o) continue;
            if (manifest == null && o.ContainsKey("housecarl_artifact")) { manifest = o; continue; }
            string? S(string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            // a facegen row names no plugin: it is filed under the plugin that wins the NPC's record
            findings.Add(new HcFinding(S("family") ?? "?", S("class") ?? "?", S("plugin") ?? S("record_winner") ?? S("defining_master") ?? "?",
                S("formid"), S("editorid"), S("record_type"), S("target"), S("property"), S("script"), S("detail"), null,
                S("record_winner"), S("mesh_winner"), S("tint_winner"), S("owning_mod"), S("fix")));
        }
        return (manifest, findings);
    }

    /// <summary>A link to a form the game's exe makes itself: Skyrim.esm ids below 0x800 that Skyrim.esm has no record
    /// for. houseCARL reads plugins only, so it calls such a link dangling. Checked on a real list (21 Dec 2026): all 411
    /// "broken references" pointed at 000028:Skyrim.esm, the engine's own texture set (xEdit lists TXST 00000028 among
    /// the exe's hardcoded forms), named by alternate textures (Model.AlternateTextures[].NewTexture) - PGPatcher's
    /// PG_1.esp and others; Skyrim.esm defines no 000028 and nothing overrides it.</summary>
    /// <param name="plugin">The plugin that holds the link. Its file says 00000014 for the player whatever its masters are, and
    /// houseCARL gives the 00 the name of its first master, or its own name when it has none ("000014:iWant Status
    /// Bars.esp": 23 Dec 2026, a real list, nearly all a quest alias on the player). So below 0x800 that owner is the exe
    /// too.</param>
    /// <param name="masters">Each plugin's masters in the file's order (MastersOf); null, or a plugin not in it: only
    /// Skyrim.esm's own ids are known to be the exe's.</param>
    public static bool EngineForm(string? target, string? plugin = null, IReadOnlyDictionary<string, List<string>>? masters = null) =>
        target is { } t && LowId(t) &&
        (OwnerOf(t).Equals("Skyrim.esm", StringComparison.OrdinalIgnoreCase) ||
         plugin != null && masters != null && masters.TryGetValue(plugin, out var m) &&
         OwnerOf(t).Equals(m.Count > 0 ? m[0] : plugin, StringComparison.OrdinalIgnoreCase));

    /// <summary>An id below 0x800, the range the exe keeps for its own forms, whatever plugin it is filed under.</summary>
    public static bool LowId(string formId) =>
        formId.Split(':', 2) is [var id, _] && int.TryParse(id, System.Globalization.NumberStyles.HexNumber, null, out var n) && n < 0x800;

    private static string OwnerOf(string formId) => formId.Split(':', 2)[^1];

    public const string EngineFormWhy = "the game's exe makes this form itself (an id below 0x800 that no plugin holds, e.g. the player 000014 or its texture set 000028): the link is not broken";

    /// <summary>Each plugin's masters, from the extract step's list (state\plugins.json).</summary>
    public static Dictionary<string, List<string>> MastersOf(IEnumerable<Deps.PluginSummary> plugins) =>
        plugins.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Masters, StringComparer.OrdinalIgnoreCase);

    public static Dictionary<string, List<string>> MastersOf(string stateDir) =>
        MastersOf(Json.Read<List<Deps.PluginSummary>>(Path.Combine(stateDir, "plugins.json")) ?? []);

    /// <summary>What houseCARL could not read: record ids, and plugins it could not open at all. A link into them points at
    /// something that may well be there.</summary>
    public static HashSet<string> Unread(IEnumerable<HcFinding> findings) =>
        findings.Where(f => f.IsError && f.Class is not ("dangling" or "missing_masters" or "missing_master" or UnreadFaces)).Select(f => f.FormId ?? f.Plugin)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The one rule for a dangling row that is no broken link, or not for certain: why, or null = broken. The plugin
    /// check's numbers, the broken-link repair, Fix it and the AI tools all count by it.</summary>
    public static string? NotBroken(HcFinding f, IReadOnlyDictionary<string, List<string>>? masters, IReadOnlySet<string> unread) =>
        f.Class != "dangling" ? null
        : EngineForm(f.Target, f.Plugin, masters) ? EngineFormWhy
        : f.Target is { } t && (unread.Contains(t) || unread.Contains(OwnerOf(t)))
            ? "houseCARL could not read the record or plugin it points at, so nobody can say the link is broken" : null;

    /// <summary>A script property as the base game's own unbound set keys it.</summary>
    private static string VanillaKey(HcFinding f) => $"{f.Script}.{f.Property}";

    /// <summary>The five masters the game ships with.</summary>
    public static readonly string[] BaseMasters = ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];

    /// <summary>Reads houseCARL's JSONL and settles what code can. usersOf: the scripts that name a script (extend it, or
    /// use it as a type) - where an outside write of its property can be. vanilla: the script properties the base game's
    /// own records leave unbound (VanillaKey). order: the active plugins in load order with their files, to tell the links
    /// the game never meets (LinkWinners).</summary>
    public static HcCheckReport Read(IEnumerable<string> lines, IReadOnlyDictionary<string, string> modOf, ScriptStore? scripts,
        Func<string, IEnumerable<string>>? usersOf, bool withScripts, IReadOnlySet<string>? vanilla = null,
        Func<string, string, int>? carriers = null, IReadOnlyDictionary<string, List<string>>? masters = null,
        IEnumerable<(string Name, string Path)>? order = null)
    {
        var (manifest, findings) = Parse(lines);
        var refused = findings.Where(f => f.Class == UnreadFamily).Select(f => f.Detail).Distinct().ToList();
        var refusals = findings.RemoveAll(f => f.Class == UnreadFamily);
        // houseCARL names a declaring script in the spelling it met first in its process ("declared in wbptlightswitchscript"
        // or "WBPTLightSwitchScript"), so a sweep in parts (SweepInParts) spells some differently from run to run: there
        // the compiled script's own name is the one spelling. A whole sweep's own spelling is kept.
        if (scripts != null && manifest?["parts"] != null)
            findings = findings.Select(f => f.Detail is { } d && d.StartsWith("declared in ", StringComparison.Ordinal) &&
                                            f.Declares is { } name && scripts.Get(name)?.Name is { Length: > 0 } own &&
                                            own != name && own.Equals(name, StringComparison.OrdinalIgnoreCase)
                ? f with { Detail = "declared in " + own + d[(12 + name.Length)..] } : f).ToList();
        // a property left unbound on every record of the plugin that carries the script is the author's design (an
        // optional feature); one bound on some records and not on others is the slip worth a look
        var unboundOn = findings.Where(f => f.Class.StartsWith("unbound", StringComparison.Ordinal))
            .GroupBy(f => (f.Plugin.ToLowerInvariant(), (f.Script ?? "").ToLowerInvariant(), (f.Property ?? "").ToLowerInvariant()))
            .ToDictionary(g => g.Key, g => g.Select(f => f.FormId).Distinct().Count());
        string? Everywhere(HcFinding f)
        {
            if (carriers == null || f.Script == null) return null;
            var n = carriers(f.Plugin, f.Script);
            return n >= 2 && unboundOn[(f.Plugin.ToLowerInvariant(), f.Script.ToLowerInvariant(), (f.Property ?? "").ToLowerInvariant())] >= n
                ? $"unbound on all {n} records of the plugin that carry the script (the author's design)" : null;
        }
        var settle = new Settler(scripts, usersOf);
        var unread = Unread(findings);
        findings = findings.Select(f => NotBroken(f, masters, unread) is { } fine ? f with { Settled = fine } : f).ToList();
        List<HcFinding>? elsewhere = null;
        if (order != null)
        {
            var why = LinkWinners.Settle(findings.Where(f => f.Open), order);
            findings = findings.Select(f => f.Open && f.Class == "dangling" && why.TryGetValue(LinkWinners.Key(f), out var w) ? f with { Settled = w } : f).ToList();
            elsewhere = findings.Where(f => f.Class == "dangling" && why.ContainsKey(LinkWinners.Key(f))).DistinctBy(LinkWinners.Key).ToList();
        }
        findings = findings.Select(f => f.Family != "scripts" || !f.Class.StartsWith("unbound") ? f
            : vanilla != null && vanilla.Contains(VanillaKey(f)) ? f with { Settled = "the base game leaves it unbound too" }
            : settle.Why(f) is { } why ? f with { Settled = why }
            : Everywhere(f) is { } all ? f with { Settled = all } : f).ToList();
        var notes = refused.Select(f => $"houseCARL did not check this for a part of the list, so nothing found there does not mean it is fine. {f}").ToList();
        var total = manifest?["total"]?.GetValue<int>() - refusals ?? findings.Count;
        if (total > findings.Count) notes.Add($"houseCARL counted {total:N0} findings and listed {findings.Count:N0}");
        var rows = findings.GroupBy(f => f.Plugin, StringComparer.OrdinalIgnoreCase)
            .Select(g => new HcPluginRow(g.Key, modOf.GetValueOrDefault(g.Key),
                g.Where(f => f.Open).GroupBy(f => f.CountKey).ToDictionary(c => c.Key, CountOf),
                g.Count(f => f.Settled != null), g.Count(f => !f.Open && f.Settled == null),
                g.Where(f => f.Open).GroupBy(GroupKey, StringComparer.OrdinalIgnoreCase).OrderByDescending(k => k.Count())
                    .Select(k => LinkWinners.IsNavmeshList(k.First()) ? $"{k.Key}: {k.Select(f => f.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count()} link(s) to things no plugin has"
                        : k.First().Class is UnreadPlugin or UnreadFaces ? $"{k.Key}: {k.First().Detail}"
                        : $"{k.Key}: {k.Count()} record(s), e.g. {string.Join(", ", k.Select(f => f.EditorId ?? f.FormId).Distinct().Take(3))}").Take(30).ToList(),
                g.Where(f => f.Open).OrderBy(f => f.IsError ? 0 : 1).Take(PerPlugin).ToList()))
            .OrderByDescending(r => r.Open.Where(c => IsErrorClass(c.Key)).Sum(c => c.Value)).ThenByDescending(r => r.Open.Values.Sum())
            .ThenBy(r => r.Plugin, StringComparer.OrdinalIgnoreCase).ToList();
        var unreadable = findings.Where(f => f.IsError && f.Class is not ("dangling" or "missing_masters" or "missing_master")).ToList();
        return new HcCheckReport("", manifest?["epoch"]?.GetValue<string>() ?? "", withScripts, modOf.Count, total, findings.Count,
            rows, unreadable, notes, Elsewhere: elsewhere);
    }

    /// <summary>How many faults one plugin's open rows of a kind are: broken links by what is missing (ten chairs that name
    /// one lost object are one fault), the navmesh list as one, everything else a row each.</summary>
    private static int CountOf(IGrouping<string, HcFinding> rows) => rows.Key switch
    {
        "dangling" => rows.Select(f => (f.Target ?? f.FormId)?.ToLowerInvariant()).Distinct().Count(),
        "navmesh" => 1,
        _ => rows.Count(),
    };

    /// <summary>An errors-family count key: not unbound, not a dialogue / facegen key (HcFinding.CountKey).</summary>
    private static bool IsErrorClass(string c) => !c.StartsWith("unbound", StringComparison.Ordinal) && !c.Contains(':');

    /// <summary>An unbound property is filled at runtime when (1) the attached script or a script it extends assigns it
    /// (SkyUI's SKI_ConfigBase fills Pages; a quest script sets its own Actor in OnInit), or (2) another script sets it on
    /// an object of the declaring type (SexLab's registry fills each sslBaseAnimation slot's properties).</summary>
    internal sealed class Settler(ScriptStore? scripts, Func<string, IEnumerable<string>>? usersOf)
    {
        private readonly Dictionary<string, List<Formats.PexScript>> _chains = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string, string), string?> _outside = [];

        public string? Why(HcFinding f) => f.Script == null || f.Property == null ? null : Why(f.Script, f.Declares ?? f.Script, f.Property);

        public string? Why(string script, string declares, string property)
        {
            if (scripts == null) return null;
            if (Chain(script).FirstOrDefault(s => s.Assigned.Contains(property)) is { } own) return $"set in code by {own.Name}";
            return Outside(script, declares, property) is { } other ? $"set in code by {other}" : null;
        }

        /// <summary>The script and the ones it extends, down to the one that declares the setting: another script can reach the setting
        /// through any of these names. Not further: Quest and Actor are named by nearly every script.</summary>
        internal List<string> NamesFor(string script, string declares)
        {
            var names = Chain(script).Select(s => s.Name).ToList();
            var at = names.FindIndex(n => n.Equals(declares, StringComparison.OrdinalIgnoreCase));
            return at < 0 ? [declares] : names[..(at + 1)];
        }

        internal string? Outside(string script, string declares, string property)
        {
            var key = (script.ToLowerInvariant(), property.ToLowerInvariant());
            if (_outside.TryGetValue(key, out var hit)) return hit;
            hit = null;
            foreach (var user in usersOf == null ? [] : NamesFor(script, declares).SelectMany(usersOf))
                if (scripts!.Get(user) is { } s && s.Writes.Any(w => w.Via == "property" && w.Owner != null &&
                        w.Name.Equals(property, StringComparison.OrdinalIgnoreCase) &&
                        (w.OwnerType == null || Chain(w.OwnerType).Any(c => c.Name.Equals(declares, StringComparison.OrdinalIgnoreCase)))))
                { hit = s.Name; break; }
            return _outside[key] = hit;
        }

        internal List<Formats.PexScript> Chain(string script)
        {
            if (_chains.TryGetValue(script, out var c)) return c;
            c = [];
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var name = script; name != null && seen.Add(name) && scripts!.Get(name) is { } s; name = s.Parent) c.Add(s);
            return _chains[script] = c;
        }
    }

    /// <summary>Open finding counts for one mod's plugins: (errors = dangling + missing masters + unreadable, unbound).</summary>
    public static (int Errors, int Unbound) Counts(IEnumerable<HcPluginRow> rows) =>
        rows.Aggregate((0, 0), (a, r) => (a.Item1 + r.Open.Where(c => IsErrorClass(c.Key)).Sum(c => c.Value),
            a.Item2 + r.Open.Where(c => c.Key.StartsWith("unbound", StringComparison.Ordinal)).Sum(c => c.Value)));

    /// <summary>Open finding counts of the two families that need more than plugins: (dialogue, faces).</summary>
    public static (int Dialogue, int Faces) MoreCounts(IEnumerable<HcPluginRow> rows) =>
        rows.Aggregate((0, 0), (a, r) => (a.Item1 + r.Open.Where(c => c.Key.StartsWith("dialogue:", StringComparison.Ordinal)).Sum(c => c.Value),
            a.Item2 + r.Open.Where(c => c.Key.StartsWith("facegen:", StringComparison.Ordinal)).Sum(c => c.Value)));

    /// <summary>What open findings share: an error's class and target, an unbound property's script and declaring script,
    /// a face's class and the two winners of its bake, a dialogue finding's class and record.</summary>
    public static string GroupKey(HcFinding f) => f.Family switch
    {
        "errors" when LinkWinners.IsNavmeshList(f) => "navmesh list",
        "errors" when f.Class == UnreadPlugin => "houseCARL cannot read this plugin, so nothing in it was checked",
        "errors" when f.Class == UnreadFaces => "houseCARL could not check the faces of this plugin",
        "errors" => $"{f.Class}{(f.Target != null ? " -> " + f.Target : "")}{(f.Type != null ? $" ({f.Type})" : "")}",
        "facegen" => $"facegen {f.Class}: mesh {f.MeshWinner ?? "none"} / tint {f.TintWinner ?? "none"}",
        "dialogue" => $"dialogue {f.Class}{(f.Type != null ? $" ({f.Type})" : "")}{(f.Target != null ? " -> " + f.Target : "")}",
        _ => $"{f.Class} {f.Script}.{f.Property}{(f.Declares is { } d && !d.Equals(f.Script, StringComparison.OrdinalIgnoreCase) ? $" (declared in {d})" : "")}",
    };

    public static string Describe(HcFinding f) => f.Class == UnreadPlugin ? $"the whole plugin was not checked ({f.Detail})" :
        f.Class == UnreadFaces ? $"its faces were not checked ({f.Detail})" :
        $"{f.Class}: {f.Type ?? (f.Family == "facegen" ? "NPC" : "record")} {f.EditorId ?? f.FormId}" +
        (f.Property != null ? $" - {f.Script}.{f.Property}" : "") +
        (f.Target != null ? $" -> {f.Target}" : "") +
        (f.Family == "facegen" ? $" (record {f.RecordWinner ?? "?"}, mesh {f.MeshWinner ?? "none"}, tint {f.TintWinner ?? "none"})" : "") +
        (f.Detail != null ? $" ({f.Detail})" : "") +
        (f.Fix != null ? $" - fix: {f.Fix}" : "");

    public static string Render(HcCheckReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# houseCARL check");
        sb.AppendLine();
        sb.AppendLine($"Swept {r.Plugins} mod plugins on {r.Taken} (houseCARL {r.HouseCarl}); families: errors{(r.Scripts ? " + scripts" : "")}" +
                      $"{(r.Faces ? " + facegen" : "")}{(r.Seeds > 0 ? $" + dialogue ({r.Seeds:N0} quests)" : "")}. " +
                      $"{r.Listed:N0} findings{(r.Total > r.Listed ? $" of {r.Total:N0}" : "")}.");
        sb.AppendLine("Errors: dangling references (a link to a record no plugin defines), missing masters, records houseCARL cannot parse. " +
                      "Dangling counts what is missing, once per plugin; navmesh = the plugin's navmesh list, one finding whatever it names.");
        if (r.Scripts)
            sb.AppendLine("Scripts: Auto properties never bound in the record's VMAD. Settled by code = the script (or one it extends) assigns it; " +
                          "bound_null is houseCARL's advisory class. What is left: a property nothing fills - None or 0 at runtime.");
        if (r.Faces)
            sb.AppendLine("Facegen: an NPC whose baked head .nif, face .dds and winning record come from different sources (a dark or grey face); " +
                          "listed under the plugin that wins the record. family_split, inert and never_baked are advisory. Provenance only: " +
                          "a clean NPC is no promise the face renders right.");
        if (r.Seeds > 0)
            sb.AppendLine("Dialogue: each mod quest's topics as the game wires them - quest and branch, link targets, voice files, result scripts, " +
                          "malformed conditions. It cannot tell whether a well-formed condition passes.");
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        sb.AppendLine();
        var all = r.Rows.SelectMany(x => x.Open).GroupBy(c => c.Key).Select(g => $"{g.Sum(c => c.Value):N0} {g.Key}");
        sb.AppendLine($"Open: {string.Join(", ", all.DefaultIfEmpty("none"))}; settled by code {r.Rows.Sum(x => x.Settled):N0}; advisory {r.Rows.Sum(x => x.Advisory):N0}.");
        if (r.Unreadable.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"## Records houseCARL cannot read ({r.Unreadable.Count})");
            foreach (var f in r.Unreadable) sb.AppendLine($"- {f.Plugin}: {Describe(f)}");
        }
        if (r.Elsewhere is { Count: > 0 } gone)
        {
            sb.AppendLine();
            sb.AppendLine($"## Broken links the game does not use ({gone.Count})");
            sb.AppendLine("A later plugin repairs them or deletes their record, or another row already lists them. They are not counted above.");
            foreach (var f in gone) sb.AppendLine($"- {f.Plugin}: {f.Type ?? "record"} {f.EditorId ?? f.FormId} -> {f.Target}: {f.Settled}");
        }
        sb.AppendLine();
        sb.AppendLine("## By plugin (open findings first)");
        foreach (var row in r.Rows.Where(x => x.Open.Count > 0))
        {
            sb.AppendLine($"- {row.Plugin} ({row.Mod ?? "?"}): {string.Join(", ", row.Open.Select(c => $"{c.Value} {c.Key}"))}" +
                          (row.Settled > 0 ? $"; {row.Settled} settled" : ""));
            foreach (var line in row.Groups.Take(8)) sb.AppendLine($"  - {line}");
            if (row.Groups.Count > 8) sb.AppendLine($"  - ... {row.Groups.Count - 8} more (state\\hccheck.json)");
        }
        var clean = r.Rows.Count(x => x.Open.Count == 0);
        if (clean > 0) sb.AppendLine($"- {clean} more plugin(s) with settled or advisory findings only.");
        return sb.ToString();
    }
}
