using System.Globalization;
using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Extract;

/// <summary>A quest. Journal = the first journal (log) entry of each stage, by stage value - the author's own words for
/// what the stage means; Aliases = its alias names (Chronicle roles). Both null in records read before 19 Oct 2026
/// ('concord records --force' reads them).</summary>
public sealed record QuestRecord(string FormId, string? EditorId, string? Name, string Plugin, string? Flags, int? Priority,
    List<int> Stages, List<string> Scripts, string? FragmentScript, List<StageFragment> Fragments,
    Dictionary<int, string>? Journal = null, List<string>? Aliases = null);

/// <summary>A quest stage fragment and the calls it makes (read from the fragment script's compiled code).</summary>
public sealed record StageFragment(int Stage, string Function, List<string> Calls);

/// <summary>A dialogue line (INFO) with its fragment calls - the raw material for "the AI advances this mod's stages"
/// bridges: a line that calls SetStage(401) or DebtPay(...) is a progression point.
/// TopicText is the topic's own player-visible text (used when the line has no Prompt of its own). Lines without any
/// script come from the mod plugins only (vanilla's own lines are not read unless they run a script).</summary>
public sealed record DialogueRecord(string FormId, string? EditorId, string Plugin, string? Topic, string? TopicText, string? Quest,
    string? Prompt, string? FirstResponse, int Conditions, string? FragmentScript, List<string> BeginCalls, List<string> EndCalls);

/// <summary>One script attached to one record. How: "script" (the record's own script list), "alias" (a quest alias),
/// "fragment" (the fragment script of a quest, dialogue line, scene, package or perk).</summary>
public sealed record ScriptAttachment(string Script, string FormId, string? EditorId, string Type, string Plugin, string How);

/// <summary>What one plugin contains, by record type: records it DEFINES (new) and records it only OVERRIDES.
/// Mostly overrides and no new records = a patch; new ARMO/WEAP = items; NPC_ = people; CELL/WRLD/REFR = world edits.</summary>
/// <summary>How a records run may reuse earlier reads: the load-order key (LoadOrderKey.Compute) and each plugin's
/// content hash.</summary>
/// Force = ask houseCARL for everything now, but still store the keys so the next run can reuse this read.
public sealed record RecordsReuse(string Key, Func<string, string?> PluginHash, bool Force = false);

/// <summary>One plugin's stored census, valid while the plugin's content hash is the same.</summary>
public sealed record CensusEntry(string Hash, Dictionary<string, int> Defined, Dictionary<string, int> Overrides);

public sealed record PluginCensus(string Plugin, Dictionary<string, int> Defined, Dictionary<string, int> Overrides)
{
    public int DefinedTotal => Defined.Values.Sum();
    public int OverridesTotal => Overrides.Values.Sum();
}

/// <summary>A fragment script that dialogue lines or quest stages name but no layer provides.
/// Unused: why nobody misses it (a line that never plays, a script its author marked for deletion); null = a fault.</summary>
public sealed record MissingFragment(string Script, string Plugin, List<string> Records, List<string> SourceShipped, string? Unused = null)
{
    /// <summary>Whether its author gave the script a name that says it is to be deleted ("DELETE_ME_TIF__05968AB0").</summary>
    public static bool Marked(string script) => script.StartsWith("DELETE_ME", StringComparison.OrdinalIgnoreCase) || script.StartsWith("DELETEME", StringComparison.OrdinalIgnoreCase);

    /// <param name="infos">The dialogue lines that name the script.</param>
    /// <param name="stages">How many quests name it.</param>
    /// <param name="behind">The lines that are never reached, with the line that answers instead (LineOrder).</param>
    public static string? WhyUnused(string script, IReadOnlyList<string> infos, int stages, IReadOnlyDictionary<string, string> behind) =>
        Marked(script) ? "its author marked it for deletion by its name"
        : stages == 0 && infos.Count > 0 && infos.All(behind.ContainsKey)
            ? $"the line never plays: {string.Join(", ", infos.Select(i => behind[i]).Distinct())} stands before it and answers every time this one could"
            : null;
}

public sealed record RecordsResult(List<QuestRecord> Quests, List<DialogueRecord> Dialogue, List<ScriptAttachment> Attachments,
    SortedSet<string> MissingFragmentScripts, List<PluginCensus> Census, List<string> Notes);

/// <summary>Reads quests, dialogue and script attachments through houseCARL (it resolves load-order winners, localized
/// strings and compression), then attaches each fragment's script calls from the compiled scripts.
/// Bulk results go houseCARL -> JSONL file -> here; nothing large passes through a chat.</summary>
public static class RecordsExtractor
{
    /// <summary>Quest alias scripts are read by index up to this many per alias in the bulk read (houseCARL renders one
    /// quantified list per field, so the inner list is read element by element). Quests where an alias reaches the cap
    /// are re-read whole with the rows form, so no script is dropped.</summary>
    private const int AliasScriptsRead = 12;

    /// <summary>What one houseCARL read takes on a 4,000-mod list, and what stays free for Concord and Windows.</summary>
    private const long ReadMemory = 2L << 30, KeepFree = 2L << 30;

    private sealed class Released(SemaphoreSlim turns) : IDisposable
    {
        public void Dispose() => turns.Release();
    }

    /// <param name="ignoredPlugins">Plugins of ignored mods. houseCARL reads the live MO2 order, so their records come back;
    /// rows they win are dropped here (and counted in the log).</param>
    /// <param name="reuse">The load-order key and each plugin's content hash (LoadOrderKey): reads whose inputs did not
    /// change since the last run are reused instead of asked again. Null asks houseCARL for everything.</param>
    /// <param name="allPlugins">Every active plugin: a read of the whole order that fails is asked in parts by them.</param>
    public static RecordsResult Run(VirtualData v, ScriptStore scripts, IReadOnlyList<string> modPlugins,
        IReadOnlySet<string> ignoredPlugins, string workDir, RunLog log, RecordsReuse? reuse = null, IReadOnlyList<string>? allPlugins = null)
    {
        Directory.CreateDirectory(workDir);
        (HouseCarlClient.Retried, HouseCarlClient.Waiting) = (log.Warn, log.Info);
        // the plugins houseCARL cannot read, with its reason: left out of every read (HouseCarlClient.CallTool) and named in the notes
        var unread = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var passing = false;
        void Skip(string plugin, string why)
        {
            if (HouseCarlClient.MayPass(why)) passing = true; // asked again next time
            if (unread.TryAdd(plugin, why)) log.Warn($"houseCARL cannot read {plugin}, the check goes on without it ({why})");
        }
        HouseCarlClient.LeftOut = Skip;
        // the plugins it stopped over: perhaps not next time, so nothing read without them is kept for the next run
        var stopped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // a line at least every RunLog.HeartbeatEvery: what records is doing (the reads below run for minutes)
        var stage = "reading the plugin files";
        using var beat = log.Heartbeat(() => $"still {stage}");
        var questFile = Path.Combine(workDir, "hc_quests.jsonl");
        var infoFile = Path.Combine(workDir, "hc_info.jsonl");
        var infoModFile = Path.Combine(workDir, "hc_info_mods.jsonl");
        var attachFile = Path.Combine(workDir, "hc_attachments.jsonl");
        var aliasFile = Path.Combine(workDir, "hc_alias_scripts.jsonl");
        var keyFile = Path.Combine(workDir, "hc_reads.key");
        var censusFile = Path.Combine(workDir, "hc_census.json");
        var unreadFile = Path.Combine(workDir, "hc_unread.json");
        var pluginList = Path.Combine(workDir, "mod-plugins.txt");
        Concord.Core.Util.AtomicFile.WriteAllLines(pluginList, modPlugins);
        var aliasFields = Enumerable.Range(0, AliasScriptsRead).Select(i => $"VirtualMachineAdapter.Aliases[*].Scripts[{i}].Name");

        // the bulk reads depend on the whole load order: reused while it has the key they were read with
        var bulkReused = reuse is { Force: false } && File.Exists(keyFile) && File.ReadAllText(keyFile).Trim() == reuse.Key &&
                         new[] { questFile, infoFile, infoModFile, attachFile }.All(File.Exists);
        // a plugin's census (its records by type) depends on that plugin's file alone
        var censusCache = new Dictionary<string, CensusEntry>(Json.Read<Dictionary<string, CensusEntry>>(censusFile) ?? [],
            StringComparer.OrdinalIgnoreCase);
        var pluginHash = modPlugins.Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p, p => reuse?.PluginHash(p), StringComparer.OrdinalIgnoreCase);
        var censusTodo = modPlugins.Where(p => reuse is { Force: true } || pluginHash[p] is not { } h || !censusCache.TryGetValue(p, out var e) || e.Hash != h).ToList();
        // the census is read from the plugin files themselves (EspCensus, the same counts houseCARL's aggregate gives,
        // seconds instead of ~10 minutes on a 4,000-mod list); houseCARL counts only a file the walk cannot read
        var native = new System.Collections.Concurrent.ConcurrentDictionary<string, CensusEntry>(StringComparer.OrdinalIgnoreCase);
        var walk = censusTodo.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        using (var meter = walk.Count > 0 ? log.Part("record census from the plugin files", walk.Count, "plugins") : null)
            Parallel.ForEach(walk, plugin =>
            {
                if (v.Winner(plugin) is { Loose: true } w && Formats.EspCensus.Count(w.FullPath) is var (defined, touched))
                    native[plugin] = new CensusEntry(pluginHash[plugin] ?? "", defined, Overrides(defined, touched));
                meter!.Tick();
            });
        foreach (var (plugin, entry) in native) censusCache[plugin] = entry;
        if (native.Count > 0)
            log.Info($"record census of {native.Count} plugin(s) read from the plugin files{(censusTodo.Count < modPlugins.Count ? $", {modPlugins.Count - censusTodo.Count} unchanged ones reused" : "")}");
        censusTodo = censusTodo.Where(p => !native.ContainsKey(p)).ToList();
        var capped = bulkReused ? Capped(attachFile) : [];
        if (bulkReused) log.Info("houseCARL: the load order is unchanged since its last read - quests, dialogue and attachments reused");
        if (bulkReused) foreach (var (plugin, why) in Json.Read<Dictionary<string, string>>(unreadFile) ?? []) Skip(plugin, why);
        if (bulkReused && censusTodo.Count == 0 && native.Count == 0) log.Info("houseCARL: no plugin changed - every plugin's record census reused");
        if (!bulkReused)
        {
            if (File.Exists(keyFile)) File.Delete(keyFile);
            if (File.Exists(aliasFile)) File.Delete(aliasFile);
            // the four bulk reads are independent: each runs on its own houseCARL process at the same time (the longest
            // read, not their sum, sets the time; ~2 GB of memory each on a 4,000-mod list)
            var reads = new List<(string Done, JsonObject Request, TimeSpan Timeout)>
            {
                ("quests read", new JsonObject
                {
                    ["types"] = new JsonArray("QUST"),
                    ["project"] = new JsonObject
                    {
                        ["form"] = "fields",
                        ["fields"] = new JsonArray("EditorID", "Name", "Flags", "Priority", "Stages[*].Index",
                            "VirtualMachineAdapter.Scripts[*].Name", "VirtualMachineAdapter.FileName",
                            "VirtualMachineAdapter.Fragments[*].Stage", "VirtualMachineAdapter.Fragments[*].FragmentName",
                            // the Chronicle's facts: each stage's first journal entry, the alias names
                            "Stages[*].LogEntries[0].Entry", "Aliases[*].Name"),
                    },
                    ["to_file"] = questFile,
                }, TimeSpan.FromMinutes(20)),
                ("dialogue lines with fragments read", new JsonObject
                {
                    ["types"] = new JsonArray("INFO"),
                    ["where"] = new JsonArray("VirtualMachineAdapter exists"),
                    ["project"] = new JsonObject
                    {
                        ["form"] = "fields",
                        // an INFO's topic is its parent DIAL record; the line's own Topic link is normally empty
                        ["fields"] = new JsonArray("EditorID", "*parent.EditorID", "*parent.Quest", "Prompt", "Responses[0].Text",
                            "Conditions[*count]", "VirtualMachineAdapter.ScriptFragments.FileName",
                            "VirtualMachineAdapter.ScriptFragments.OnBegin.FragmentName",
                            "VirtualMachineAdapter.ScriptFragments.OnEnd.FragmentName"),
                    },
                    ["to_file"] = infoFile,
                }, TimeSpan.FromMinutes(40)),
                // every line the mod plugins touch, scripted or not (player choices, NPC barks), with the live winner's values
                ("all dialogue lines of the mod plugins read", new JsonObject
                {
                    ["types"] = new JsonArray("INFO"),
                    ["plugins"] = new JsonObject { ["names"] = new JsonArray("@" + pluginList) },
                    ["fields_source"] = "winner",
                    ["project"] = new JsonObject
                    {
                        ["form"] = "fields",
                        ["fields"] = new JsonArray("EditorID", "*parent.EditorID", "*parent.Name", "*parent.Quest", "Prompt",
                            "Responses[0].Text", "Conditions[*count]"),
                    },
                    ["to_file"] = infoModFile,
                }, TimeSpan.FromMinutes(40)),
            };
            // every scripted record the mod plugins touch (their own records and their overrides of vanilla ones)
            var fields = new JsonArray("EditorID", "VirtualMachineAdapter.Scripts[*].Name", "VirtualMachineAdapter.FileName",
                "VirtualMachineAdapter.ScriptFragments.FileName");
            foreach (var f in aliasFields) fields.Add(f);
            reads.Add(("script attachments read", new JsonObject
            {
                ["plugins"] = new JsonObject { ["names"] = new JsonArray("@" + pluginList) },
                ["where"] = new JsonArray("VirtualMachineAdapter exists"),
                ["project"] = new JsonObject { ["form"] = "fields", ["fields"] = fields },
                ["to_file"] = attachFile,
            }, TimeSpan.FromMinutes(40)));
            var connected = 0;
            stage = "reading quests, dialogue and scripts through houseCARL";
            // the four reads counted as they are written; houseCARL says nothing inside a call (checked 22 Dec), so between
            // them the meter's lines say how long the part has run
            using var meter = log.Part("reading quests, dialogue and scripts through houseCARL", reads.Count, "parts done")
                .With(() => Volatile.Read(ref connected) == 0 ? "houseCARL is starting" : "");
            // side by side only as many as fit into the free memory
            var room = Util.FreeMemory.Readers(reads.Count, ReadMemory, KeepFree, Util.FreeMemory.Now());
            if (room < reads.Count) log.Info($"little memory is free: {room} of the {reads.Count} reads at a time");
            using var turns = new SemaphoreSlim(room);
            var again = new System.Collections.Concurrent.ConcurrentQueue<(int Read, Exception Why)>();
            WaitAllPlain(reads.Select((r, i) => Task.Run(() =>
            {
                turns.Wait();
                using var turn = new Released(turns);
                using var one = HouseCarlClient.Start();
                if (Interlocked.Exchange(ref connected, 1) == 0) log.Info(one.Started);
                try { one.CallTool("housecarl_records", r.Request, r.Timeout, goOn: true); }
                catch (HouseCarlUnreadException) { Empty(r.Request["to_file"]!.GetValue<string>()); }
                catch (Exception e) when (HouseCarlClient.PartsMayWork(e))
                {
                    again.Enqueue((i, e));
                    return;
                }
                Done(r.Done, r.Request, one);
            })).ToArray());
            // one failed read does not cost the others: asked again with nothing beside it, then in smaller parts
            foreach (var (i, why) in again.OrderBy(a => a.Read))
            {
                HouseCarlClient? hc = null;
                try
                {
                    InParts(reads[i].Request, reads[i].Timeout, why, ref hc);
                    Done(reads[i].Done, reads[i].Request, hc);
                }
                finally { hc?.Dispose(); }
            }
            void Done(string done, JsonObject request, HouseCarlClient? one)
            {
                meter.Tick();
                log.Info("houseCARL: " + done);
                // aliases that reached the read cap: re-read those quests whole (rows form lists every script of every alias)
                if (request["to_file"]?.GetValue<string>() != attachFile) return;
                capped = Capped(attachFile);
                if (capped.Count == 0) return;
                using var own = one == null ? HouseCarlClient.Start() : null;
                try
                {
                    (one ?? own)!.CallTool("housecarl_records", new JsonObject
                    {
                        ["formids"] = new JsonArray(capped.Select(x => (JsonNode)x).ToArray()),
                        ["project"] = new JsonObject { ["form"] = "rows", ["fields"] = new JsonArray("VirtualMachineAdapter.Aliases"), ["depth"] = 5 },
                        ["to_file"] = aliasFile,
                    });
                    log.Info($"houseCARL: {capped.Count} quest(s) with {AliasScriptsRead}+ scripts on an alias re-read in full");
                }
                // the first AliasScriptsRead scripts of each alias are there; a note says the rest is not
                catch (Exception e) when (HouseCarlClient.PartsMayWork(e))
                {
                    log.Warn($"houseCARL: the re-read of {capped.Count} quest(s) with many alias scripts failed ({HouseCarlParts.Said(e)})");
                    if (File.Exists(aliasFile)) File.Delete(aliasFile);
                }
            }
        }
        // a failed read: once more whole when its process ended (nothing runs beside it now), then in halves of its plugins.
        // Their answers joined are the whole answer; a plugin that fails alone is left out and named
        void InParts(JsonObject request, TimeSpan timeout, Exception why, ref HouseCarlClient? hc)
        {
            var file = request["to_file"]!.GetValue<string>();
            if (HouseCarlClient.HasDied(why))
            {
                log.Warn($"{HouseCarlParts.Said(why)} - {Path.GetFileName(file)} is asked again");
                try { HouseCarlClient.CallOnce(ref hc, "housecarl_records", request, timeout, goOn: true); return; }
                catch (HouseCarlUnreadException) { Empty(file); return; }
                catch (Exception e) when (HouseCarlClient.PartsMayWork(e)) { why = e; }
            }
            var names = request["plugins"] != null ? modPlugins : allPlugins ?? [];
            log.Warn($"{HouseCarlParts.Said(why)} - {Path.GetFileName(file)} is asked in smaller parts, to go on without what fails");
            var answers = new List<(int At, string File)>();
            var client = hc;
            hc = null;
            try
            {
                var alone = HouseCarlParts.Ask(names, why, (at, part) =>
                {
                    var (list, answer) = ($"{file}.list.txt", $"{file}.{at}-{part.Count}.jsonl");
                    Concord.Core.Util.AtomicFile.WriteAllLines(list, part);
                    var r = (JsonObject)request.DeepClone();
                    r["plugins"] = new JsonObject { ["names"] = new JsonArray("@" + list) };
                    // a read of the whole order gives the winner's values, as the mod plugins' lines ask for
                    if (request["plugins"] == null) r["fields_source"] = "winner";
                    r["to_file"] = answer;
                    try { HouseCarlClient.CallOnce(ref client, "housecarl_records", r, timeout, goOn: true); }
                    catch { File.Delete(answer); throw; }
                    finally { File.Delete(list); }
                    answers.Add((at, answer));
                });
                // without fields_source a record two plugins touch has the values of the one that loads later
                JoinParts(answers.OrderBy(a => a.At).Select(a => a.File).ToList(), file, lastWins: request["plugins"] != null && request["fields_source"] == null);
                foreach (var (plugin, reason) in alone)
                    if (stopped.TryAdd(plugin, reason)) log.Warn($"houseCARL fails over {plugin}, the check goes on without it ({reason})");
            }
            finally
            {
                hc = client;
                foreach (var (_, f) in answers) File.Delete(f);
            }
        }
        // one parallel read's houseCARL refusal (or no houseCARL at all) is an error line, not "a bug in Concord"
        static void WaitAllPlain(Task[] tasks)
        {
            try { Task.WaitAll(tasks); }
            catch (AggregateException e) when (e.Flatten().InnerExceptions.FirstOrDefault(x => x is InvalidOperationException or TimeoutException or FileNotFoundException) is { } first)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
            }
        }
        censusTodo = censusTodo.Where(p => !unread.ContainsKey(p) && !stopped.ContainsKey(p)).ToList();
        HouseCarlClient? counter = null;
        if (censusTodo.Count > 0)
        try
        {
            using var meter = log.Part("counting records through houseCARL", censusTodo.Count, "plugins");
            var died = 0;
            foreach (var plugin in censusTodo)
            {
                stage = "counting records through houseCARL";
                Dictionary<string, int> Count(bool definedIn)
                {
                    var text = HouseCarlClient.CallOnce(ref counter, "housecarl_records", new JsonObject
                    {
                        ["plugins"] = new JsonObject { ["names"] = new JsonArray(plugin), ["defined_in"] = definedIn },
                        ["project"] = new JsonObject { ["form"] = "aggregate", ["group_by"] = "type" },
                        ["format"] = "json",
                    }, TimeSpan.FromMinutes(20), goOn: true);
                    var d = new Dictionary<string, int>(StringComparer.Ordinal);
                    if (JsonNode.Parse(text)?["groups"] is JsonArray groups)
                        foreach (var g in groups)
                            if (g?["key"]?.GetValue<string>() is { } k) d[k] = g["count"]?.GetValue<int>() ?? 0;
                    return d;
                }
                try
                {
                    var defined = Count(true);
                    censusCache[plugin] = new CensusEntry(pluginHash[plugin] ?? "", defined, Overrides(defined, Count(false)));
                }
                catch (HouseCarlUnreadException) { } // Skip has it
                catch (Exception e) when (HouseCarlClient.PartsMayWork(e) && !(HouseCarlClient.HasDied(e) && ++died > 3))
                {
                    if (stopped.TryAdd(plugin, HouseCarlParts.Said(e))) log.Warn($"houseCARL fails over {plugin}, the check goes on without it ({HouseCarlParts.Said(e)})");
                }
                meter.Tick();
            }
            log.Info($"houseCARL: record census of {censusTodo.Count} plugin(s) the file walk could not read: {string.Join(", ", censusTodo.Take(10))}");
        }
        finally { counter?.Dispose(); }
        Json.Write(censusFile, modPlugins.Distinct(StringComparer.OrdinalIgnoreCase).Where(censusCache.ContainsKey)
            .ToDictionary(p => p, p => censusCache[p], StringComparer.OrdinalIgnoreCase));
        var census = modPlugins.Distinct(StringComparer.OrdinalIgnoreCase).Where(censusCache.ContainsKey)
            .Select(p => new PluginCensus(p, censusCache[p].Defined, censusCache[p].Overrides)).ToList();

        stage = "joining houseCARL's answers with the scripts";
        var notes = new List<string>();
        if (!unread.IsEmpty)
            notes.Add($"houseCARL cannot read {unread.Count} plugin(s), so this check knows nothing about their records: {string.Join(", ", unread.Keys.Order(StringComparer.OrdinalIgnoreCase))}");
        if (stopped.Count > 0)
            notes.Add($"houseCARL: incomplete, it failed over {stopped.Count} plugin(s) and this check knows nothing about their records: {string.Join(", ", stopped.Keys.Order(StringComparer.OrdinalIgnoreCase).Take(20))}{(stopped.Count > 20 ? $" and {stopped.Count - 20} more (the log names them)" : "")}");
        foreach (var file in new[] { questFile, infoFile, infoModFile, attachFile })
        {
            var m = Manifest(file);
            if (m?["row_count"]?.ToString() != m?["total"]?.ToString())
                notes.Add($"{Path.GetFileName(file)}: incomplete ({m?["row_count"]} of {m?["total"]} rows)");
            if (m?["notes"] is { } n) notes.Add($"{Path.GetFileName(file)}: {n.ToJsonString()}");
        }

        var quests = new List<QuestRecord>();
        var fragmentMissing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        List<string> Calls(string? script, string? function)
        {
            if (string.IsNullOrEmpty(script) || string.IsNullOrEmpty(function)) return [];
            var s = scripts.Get(script);
            if (s == null) { fragmentMissing.Add(script); return []; }
            return s.Calls.Where(c => c.InFunction.Equals(function, StringComparison.OrdinalIgnoreCase)).Select(Render).ToList();
        }

        var dropped = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var recovered = new List<(string FormId, string? EditorId, string Plugin, List<string> Scripts)>();
        foreach (var row in Kept(questFile, ignoredPlugins, dropped))
        {
            var f = Fields(row);
            var fragScript = f.GetValueOrDefault("VirtualMachineAdapter.FileName");
            var stages = Multi(f, "Stages[", ".Index").Select(ParseInt).Where(x => x.HasValue).Select(x => x!.Value).ToList();
            var fragStages = Multi(f, "VirtualMachineAdapter.Fragments[", ".Stage");
            var fragNames = Multi(f, "VirtualMachineAdapter.Fragments[", ".FragmentName");
            var frags = new List<StageFragment>();
            for (var i = 0; i < Math.Min(fragStages.Count, fragNames.Count); i++)
                frags.Add(new StageFragment(ParseInt(fragStages[i]) ?? -1, fragNames[i], Calls(fragScript, fragNames[i])));
            var (journal, aliases) = QuestFacts(f);
            var questScripts = Multi(f, "VirtualMachineAdapter.Scripts[", ".Name");
            // houseCARL could not parse this VMAD (and leaves the record out of the attachment read): its script names
            // come from the plugin file itself
            if (Unreadable(row, "VirtualMachineAdapter.Scripts[*].Name") && Str(row, "source") is { } src &&
                v.Winner(src)?.FullPath is { } file && Formats.EspVmad.Scripts(file, "QUST", Str(row, "formid") ?? "") is { } own)
            {
                questScripts = own;
                recovered.Add((Str(row, "formid") ?? "", Str(row, "editorid"), Str(row, "winner") ?? "", own));
            }
            quests.Add(new QuestRecord(Str(row, "formid") ?? "", Str(row, "editorid"), f.GetValueOrDefault("Name"),
                Str(row, "winner") ?? "", f.GetValueOrDefault("Flags"), ParseInt(f.GetValueOrDefault("Priority")), stages,
                questScripts, fragScript, frags, journal, aliases));
        }
        if (recovered.Count > 0)
            log.Info($"VMAD houseCARL cannot parse, read from the plugin file: {string.Join("; ", recovered.Select(r => $"{r.EditorId ?? r.FormId} ({r.Plugin}): {string.Join(", ", r.Scripts.DefaultIfEmpty("no scripts"))}"))}");
        var dialogue = new List<DialogueRecord>();
        var topicText = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var modLines = new List<DialogueRecord>();
        foreach (var row in Kept(infoModFile, ignoredPlugins, dropped))
        {
            var f = Fields(row);
            var id = Str(row, "formid") ?? "";
            var topic = topicText[id] = f.GetValueOrDefault("*parent.Name");
            modLines.Add(new DialogueRecord(id, Str(row, "editorid"), Str(row, "winner") ?? "", f.GetValueOrDefault("*parent.EditorID"),
                topic, f.GetValueOrDefault("*parent.Quest"), f.GetValueOrDefault("Prompt"),
                f.GetValueOrDefault("Responses[0].Text"), ParseInt(f.GetValueOrDefault("Conditions[*count]")) ?? 0, null, [], []));
        }
        var scripted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Kept(infoFile, ignoredPlugins, dropped))
        {
            var f = Fields(row);
            var id = Str(row, "formid") ?? "";
            scripted.Add(id);
            var script = f.GetValueOrDefault("VirtualMachineAdapter.ScriptFragments.FileName");
            dialogue.Add(new DialogueRecord(id, Str(row, "editorid"), Str(row, "winner") ?? "",
                f.GetValueOrDefault("*parent.EditorID"), topicText.GetValueOrDefault(id), f.GetValueOrDefault("*parent.Quest"),
                f.GetValueOrDefault("Prompt"), f.GetValueOrDefault("Responses[0].Text"),
                ParseInt(f.GetValueOrDefault("Conditions[*count]")) ?? 0, script,
                Calls(script, f.GetValueOrDefault("VirtualMachineAdapter.ScriptFragments.OnBegin.FragmentName")),
                Calls(script, f.GetValueOrDefault("VirtualMachineAdapter.ScriptFragments.OnEnd.FragmentName"))));
        }
        dialogue.AddRange(modLines.Where(d => !scripted.Contains(d.FormId)));
        var attachments = new List<ScriptAttachment>();
        var fullAliases = File.Exists(aliasFile)
            ? ReadRows(aliasFile).ToDictionary(r => Str(r, "formid") ?? "", Fields)
            : new Dictionary<string, Dictionary<string, string>>();
        if (fullAliases.Count != capped.Count) notes.Add($"alias re-read returned {fullAliases.Count} of {capped.Count} quests");
        foreach (var row in Kept(attachFile, ignoredPlugins, dropped))
        {
            var f = Fields(row);
            if (fullAliases.TryGetValue(Str(row, "formid") ?? "", out var extra))
                foreach (var (k, val) in extra)
                    if (k.StartsWith("VirtualMachineAdapter.Aliases[") && k.EndsWith(".Name") && k.Contains(".Scripts[")) f[k] = val;
            var id = Str(row, "formid") ?? "";
            var edid = Str(row, "editorid");
            var type = Str(row, "type") ?? "";
            var plugin = Str(row, "winner") ?? "";
            var seen = new HashSet<(string, string)>();
            foreach (var (path, value) in f)
            {
                string? how = null;
                if (path.StartsWith("VirtualMachineAdapter.Scripts[") && path.EndsWith(".Name")) how = "script";
                else if (path.StartsWith("VirtualMachineAdapter.Aliases[") && path.EndsWith(".Name") && path.Contains(".Scripts[")) how = "alias";
                else if (path is "VirtualMachineAdapter.FileName" or "VirtualMachineAdapter.ScriptFragments.FileName") how = "fragment";
                if (how == null || string.IsNullOrEmpty(value) || !seen.Add((value.ToLowerInvariant(), how))) continue;
                attachments.Add(new ScriptAttachment(value, id, edid, type, plugin, how));
            }
        }
        // houseCARL's "VirtualMachineAdapter had no value on N records" is settled when the plugin files gave all N
        notes.RemoveAll(n => System.Text.RegularExpressions.Regex.Match(n, @"VirtualMachineAdapter\\u0027 had no value on (\d+) of") is
            { Success: true } m && int.Parse(m.Groups[1].Value) <= recovered.Count && n.Split("\"note:").Length == 2);
        foreach (var (id, edid, plugin, names) in recovered)
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
                attachments.Add(new ScriptAttachment(name, id, edid, "Quest", plugin, "script"));
        Concord.Core.Util.AtomicFile.WriteAllLines(Path.Combine(workDir, "missing-fragment-scripts.txt"), fragmentMissing);
        foreach (var (plugin, n) in dropped) log.Info($"left out {n:N0} record row(s) won by ignored plugin {plugin}");
        foreach (var n in notes) log.Warn(n);
        log.Info($"records: {quests.Count:N0} quests, {dialogue.Count:N0} dialogue lines ({scripted.Count:N0} with fragments), " +
                 $"{attachments.Count:N0} script attachments; {fragmentMissing.Count} fragment scripts not found");
        // a complete fresh read is reusable until the load order changes; an incomplete one is asked again next time
        if (reuse != null && !bulkReused && !passing && !notes.Any(n => n.Contains("incomplete") || n.StartsWith("alias re-read")))
        {
            Json.Write(unreadFile, new Dictionary<string, string>(unread));
            Concord.Core.Util.AtomicFile.WriteAllText(keyFile, reuse.Key);
        }
        return new RecordsResult(quests, dialogue, attachments, fragmentMissing, census, notes);
    }

    /// <summary>A call as readable text: "kmyQuest.StartDefeat()", "SetStage(200)", "Debug.Notification(&lt;msg&gt;)".
    /// Literal arguments are shown as values, variables as &lt;name&gt;; compiler temporaries (::temp) are not named.</summary>
    public static string Render(Formats.PexCall c)
    {
        var on = c.Class != null ? c.Class + "." : c.Target is { } t && !t.StartsWith("::") ? t + "." : "";
        return $"{on}{c.Function}({string.Join(", ", c.Args.Select((_, i) => c.Arg(i)))})";
    }

    /// <summary>Records a plugin touches but does not define, by type, in the touched counts' order.</summary>
    private static Dictionary<string, int> Overrides(Dictionary<string, int> defined, Dictionary<string, int> touched) =>
        touched.Select(kv => (kv.Key, N: kv.Value - defined.GetValueOrDefault(kv.Key)))
            .Where(x => x.N > 0).ToDictionary(x => x.Key, x => x.N, StringComparer.Ordinal);

    /// <summary>An answer file with no rows: every plugin the read named is one houseCARL cannot read.</summary>
    private static void Empty(string file) =>
        Concord.Core.Util.AtomicFile.WriteAllLines(file, ["{\"housecarl_artifact\":1,\"tool\":\"housecarl_records\",\"total\":0,\"row_count\":0}"]);

    /// <summary>One read's file from its parts: a record two parts' plugins touch once (its row is the winner's in both),
    /// the first part's manifest with the counts and the parts' notes.</summary>
    internal static void JoinParts(List<string> parts, string file, bool lastWins = false)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<string>();
        var notes = new JsonArray();
        JsonObject? m = null;
        var missing = 0;
        static int Number(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;
        foreach (var part in parts)
        {
            var pm = Manifest(part) as JsonObject;
            m ??= pm?.DeepClone() as JsonObject;
            if (pm?["notes"] is JsonArray said) foreach (var n in said) notes.Add(n?.DeepClone());
            missing += Math.Max(0, Number(pm, "total") - Number(pm, "row_count"));
            foreach (var line in File.ReadLines(part).Skip(1))
            {
                if (line.Length == 0) continue;
                var id = JsonNode.Parse(line)?["formid"]?.ToString() ?? line;
                if (seen.TryAdd(id, rows.Count)) rows.Add(line);
                else if (lastWins) rows[seen[id]] = line;
            }
        }
        m ??= new JsonObject();
        (m["total"], m["row_count"]) = (rows.Count + missing, rows.Count);
        m.Remove("notes");
        if (notes.Count > 0) m["notes"] = notes;
        Concord.Core.Util.AtomicFile.WriteAllLines(file, rows.Prepend(m.ToJsonString()));
    }

    private static JsonNode? Manifest(string file)
    {
        using var r = new StreamReader(file);
        var first = r.ReadLine();
        return first != null ? JsonNode.Parse(first) : null;
    }

    /// <summary>Quests whose alias scripts reached the per-alias read cap (re-read whole).</summary>
    private static List<string> Capped(string attachFile) =>
        ReadRows(attachFile).Where(r => r["fields"] is JsonArray a && a.Any(x =>
                x?["value"] != null && x["path"]?.GetValue<string>() is { } p && p.StartsWith("VirtualMachineAdapter.Aliases[")
                && p.EndsWith($".Scripts[{AliasScriptsRead - 1}].Name")))
            .Select(r => Str(r, "formid")).OfType<string>().ToList();

    /// <summary>The rows after the manifest line, in file order. Lines are parsed side by side (ordered): houseCARL's
    /// files reach 150 MB on a 4,000-mod list, and parsing them one by one was most of a reused `records` run.</summary>
    private static IEnumerable<JsonNode> ReadRows(string file) =>
        File.ReadLines(file).Skip(1) // manifest
            .AsParallel().AsOrdered().WithMergeOptions(ParallelMergeOptions.NotBuffered)
            .Where(line => line.Length > 0).Select(line => JsonNode.Parse(line)).Where(n => n != null)
            .Select(n => n!);

    /// <summary>Rows not won by an ignored plugin.</summary>
    private static IEnumerable<JsonNode> Kept(string file, IReadOnlySet<string> ignored, Dictionary<string, int> dropped)
    {
        foreach (var r in ReadRows(file))
        {
            if (Str(r, "winner") is { } w && ignored.Contains(w))
            {
                dropped[w] = dropped.GetValueOrDefault(w) + 1;
                continue;
            }
            yield return r;
        }
    }

    private static Dictionary<string, string> Fields(JsonNode row)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        if (row["fields"] is JsonArray arr)
            foreach (var x in arr)
            {
                var p = x?["path"]?.GetValue<string>();
                var v = x?["value"];
                if (p != null && v != null) d[p] = v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : v.ToJsonString();
            }
        return d;
    }

    /// <summary>A quest's journal text by stage value (Stages[i].LogEntries[0].Entry belongs to Stages[i].Index) and its
    /// alias names, from houseCARL's field paths.</summary>
    public static (Dictionary<int, string> Journal, List<string> Aliases) QuestFacts(Dictionary<string, string> f)
    {
        var journal = new Dictionary<int, string>();
        foreach (var (k, entry) in f.Where(kv => kv.Key.StartsWith("Stages[") && kv.Key.EndsWith("].LogEntries[0].Entry") && kv.Value.Length > 0))
            if (ParseInt(f.GetValueOrDefault(k[..(k.IndexOf(']') + 1)] + ".Index")) is { } stageValue) journal[stageValue] = entry;
        return (journal, Multi(f, "Aliases[", ".Name"));
    }

    private static List<string> Multi(Dictionary<string, string> f, string prefix, string suffix) =>
        f.Where(kv => kv.Key.StartsWith(prefix) && kv.Key.EndsWith(suffix))
            .OrderBy(kv => ParseInt(kv.Key[prefix.Length..kv.Key.IndexOf(']', prefix.Length)]) ?? 0)
            .Select(kv => kv.Value).ToList();

    /// <summary>houseCARL's row says it could not read this field ({"path", "note": "(unreadable: ...)"}).</summary>
    private static bool Unreadable(JsonNode row, string path) =>
        row["fields"] is JsonArray arr && arr.Any(x => x?["path"]?.GetValue<string>() == path &&
            x["note"] is JsonValue n && n.TryGetValue<string>(out var s) && s.StartsWith("(unreadable", StringComparison.Ordinal));

    private static string? Str(JsonNode n, string k) => n[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int? ParseInt(string? s) => int.TryParse(s, out var i) ? i : null;
}
