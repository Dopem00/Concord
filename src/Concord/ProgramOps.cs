using Concord.Core.Deliver;
using Concord.Core.Mo2;
using Concord.Core.Papyrus;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>The operations commands of the third new-tool batch (18 Dec): updates plan, release check, upstream,
/// skyrimnet budget, papyrus lint, assets, deploy check / guard. Every one reads only, except the workspace's own state
/// files and the upstream tracker.</summary>
public static partial class Program
{
    private static List<string> SplitList(string? s) =>
        s == null ? [] : s.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    // ---- updates plan ----

    /// <summary>How updates plan and upstream check ask Nexus; a test answers in its place.</summary>
    internal static Func<string, string?> UpdatesHttp { get; set; } = NexusLive.Http;

    /// <summary>Where the plan's sources are, remembered per workspace (decisions\updates-sources.json) once given.</summary>
    private sealed class UpdateSources
    {
        public string? Redo { get; set; }
        public string? Registry { get; set; }
        public string? Held { get; set; }
        public string? HeldPlan { get; set; }
    }

    /// <summary>concord updates plan [--redo-list FILE] [--registry FILE] [--held FILE] [--held-plan FILE] [--refresh | --offline] [--mod M;M]
    /// - every Nexus-linked enabled mod against its live page (keyless v2 GraphQL), changelogs, redo steps, tiers, held
    /// items, download lists. -> state\updates-plan.md / .tsv / .json, state\download-list.json, download-list-held.json</summary>
    private static int RunUpdates(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var sub = a.Count > 0 ? a[0] : "plan";
        if (sub != "plan") return Fail($"unknown: concord updates {sub} (plan)");
        var log = new RunLog { Quiet = true };
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var srcFile = Path.Combine(ws.DecisionsDir, "updates-sources.json");
        var src = Json.Read<UpdateSources>(srcFile) ?? new UpdateSources();
        var changed = false;
        foreach (var (opt, set) in new (string, Action<string>)[] { ("redo-list", v => src.Redo = v), ("registry", v => src.Registry = v), ("held", v => src.Held = v), ("held-plan", v => src.HeldPlan = v) })
            if (o.GetValueOrDefault(opt) is { Length: > 0 } v)
            {
                if (!File.Exists(v)) return Fail($"--{opt}: no file {v}");
                set(Path.GetFullPath(v));
                changed = true;
            }
        if (changed) { Directory.CreateDirectory(ws.DecisionsDir); Json.Write(srcFile, src); }

        var only = SplitList(o.GetValueOrDefault("mod"));
        if (UnknownMods(ws, only) is { } unknown) return unknown;
        var mods = UpdatePlan.Installed(profile.EnabledModsLowToHigh().Where(m => only.Count == 0 || only.Contains(m, StringComparer.OrdinalIgnoreCase)), inst.ModsDir);
        // Nexus's answers are cached a day (cache\updates-nexus.json); --refresh asks again
        var cacheFile = Path.Combine(ws.CacheDir, "updates-nexus.json");
        // --offline or CONCORD_OFFLINE=1 (M17): the cache only, however old and with its date, never the network (a page not
        // cached counts as not fetched); the cache file is left as it is
        var offline = o.ContainsKey("offline") || Concord.Core.Util.Offline.On;
        var saved = Json.Read<UpdatesCache>(cacheFile);
        var cache = o.ContainsKey("refresh") && !offline ? null : saved;
        if (cache != null && !offline && (!DateTime.TryParse(cache.Taken, out var t) || DateTime.Now - t > TimeSpan.FromHours(24))) cache = null;
        cache ??= new UpdatesCache { Taken = offline ? "" : DateTime.Now.ToString("s") };
        var ids = mods.Select(m => m.ModId).Distinct().Where(id => !cache.Pages.ContainsKey(id)).ToList();
        if (offline && ids.Count > 0) Concord.Core.Util.RunLog.Line($"--offline: {ids.Count} page(s) not in the cache are left out");
        bool noAnswer = false, kept = false;   // kept: the older saved answers are shown instead
        if (!offline && ids.Count > 0)
        {
            Concord.Core.Util.RunLog.Line($"Nexus: asking {ids.Count} page(s) (keyless GraphQL, ~{Math.Ceiling(ids.Count / (double)NexusLive.Batch)} batches)");
            // the window: a counted part (RunLog.Meter, about once a second); a terminal: a line per batch, as before
            using var meter = log.Part("Nexus pages", ids.Count, "pages");
            foreach (var (id, p) in NexusLive.Fetch(ids, UpdatesHttp, changelog: false, progress: RunLog.Jsonl ? null : RunLog.Line, counted: meter.Set)) cache.Pages[id] = p;
            // no network or an outage: what has no answer reads "not asked", and answers saved before (however old, with their
            // date) are better than none; nothing of it is saved as an answer (review S5)
            var left = ids.Count(id => !cache.Pages.ContainsKey(id));
            if (left > 0)
            {
                noAnswer = true;
                if (cache.Pages.Count == 0) (cache, kept) = saved is { Pages.Count: > 0 } ? (saved, true) : (new UpdatesCache(), false);
                ids = mods.Select(m => m.ModId).Distinct().Where(id => !cache.Pages.ContainsKey(id)).ToList();
                Concord.Core.Util.RunLog.Line($"Nexus did not answer: {left} page(s) not looked up" + (kept ? $", using the answers of {cache.Taken}" : "") + ". Try again later.");
            }
        }
        var pages = cache.Pages;
        // the changelog text for candidates only (pages with a newer file than the installed one)
        var first = UpdatePlan.Build(mods, pages, [], [], [], _ => false);
        var cand = first.Rows.Where(r => r.Successor != null || r.Verdict is "NEWER-OTHER-FILE").Select(r => r.ModId).Distinct()
            .Where(id => !cache.Changelogs.Contains(id)).ToList();
        if (cand.Count > 0 && !offline && !noAnswer)
        {
            Concord.Core.Util.RunLog.Line($"Nexus: changelogs for {cand.Count} candidate page(s)");
            using var meter = log.Part("Nexus changelogs", cand.Count, "pages");
            foreach (var (id, p) in NexusLive.Fetch(cand, UpdatesHttp, changelog: true, progress: RunLog.Jsonl ? null : RunLog.Line, counted: meter.Set))
            {
                // a candidate has files: an answer without them failed, and is asked again next time (review 22 Dec, C)
                if (p.Missing || p.Files.Count == 0) continue;
                cache.Pages[id] = p;
                cache.Changelogs.Add(id);
            }
        }
        if (!offline && cache.Pages.Count > 0 && !kept)
        {
            Directory.CreateDirectory(ws.CacheDir);
            Json.Write(cacheFile, cache);
        }

        var redo = UpdatePlan.RedoSections(src.Redo);
        // the workspace's redo records (concord redo) count like REDO_AFTER_UPDATE.md sections, with their state now
        var records = RedoNow(ws, inst);
        RedoRecords.MergeInto(redo, records);
        foreach (var (k, v) in UpdatePlan.RedoNames(src.Redo)) redo[k] = v;
        var registry = UpdatePlan.Registry(src.Registry);
        var held = UpdatePlan.HeldList(src.Held).Concat(UpdatePlan.HeldPlan(src.HeldPlan)).ToList();
        bool HasDll(string folder)
        {
            var d = Path.Combine(inst.ModsDir, folder, "SKSE", "Plugins");
            return Directory.Exists(d) && Directory.EnumerateFiles(d, "*.dll").Any();
        }
        static IEnumerable<string> PluginsIn(string dir) => !Directory.Exists(dir) ? [] :
            Directory.EnumerateFiles(dir).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".esp" or ".esm" or ".esl");
        // master -> the active plugins that name it (the winning copies' headers only, read when the first update asks)
        var needs = new Lazy<ILookup<string, string>>(() =>
        {
            var where = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mod in profile.EnabledModsLowToHigh())
                foreach (var f in PluginsIn(Path.Combine(inst.ModsDir, mod))) where[Path.GetFileName(f)] = f;
            return profile.Plugins().Where(p => p.Active && where.ContainsKey(p.Name))
                .SelectMany(p => (Concord.Core.Steward.PatchFind.PatchIndex.TryReadMasters(where[p.Name]) ?? []).Select(m => (Master: m, p.Name)))
                .ToLookup(x => x.Master, x => x.Name, StringComparer.OrdinalIgnoreCase);
        });
        int Dependents(string folder)
        {
            var own = PluginsIn(Path.Combine(inst.ModsDir, folder)).Select(f => Path.GetFileName(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return own.SelectMany(p => needs.Value[p]).Where(p => !own.Contains(p)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        }
        // only a list that uses PGPatcher has an output to make again
        var pgOutput = new Lazy<bool>(() => profile.EnabledModsLowToHigh().Any(m => UpdatePlan.IsPgPatcherOutput(Path.Combine(inst.ModsDir, m))));
        bool FeedsPgPatcher(string folder) => UpdatePlan.HasPbrFiles(Path.Combine(inst.ModsDir, folder)) && pgOutput.Value;
        var isVr = inst.IsVr;
        var r = UpdatePlan.Build(mods, pages, redo, registry, held, HasDll, Dependents, FeedsPgPatcher, vr: isVr, game: Concord.Core.Deps.SkseDlls.Versions(inst).Runtime);
        r.Enabled = profile.EnabledModsLowToHigh().Count;
        if (only.Count > 0) r.Only = only;
        r.NexusTaken = cache.Taken;
        (r.Offline, r.NoAnswer, r.NotAsked) = (offline, noAnswer, offline || noAnswer ? ids.Count : 0);
        r.Sources.Add(offline ? $"Nexus pages: {(cache.Taken.Length > 0 ? cache.Taken : "none cached")} (offline: Nexus not asked{(ids.Count > 0 ? $"; {ids.Count} page(s) not cached are left out" : "")})"
            : noAnswer ? $"Nexus pages: {(cache.Taken.Length > 0 ? cache.Taken : "none")} (Nexus did not answer: {ids.Count} page(s) not looked up)"
            : $"Nexus pages: {cache.Taken} (cached a day; --refresh asks again)");
        r.Sources.Add(src.Redo != null ? $"redo list: {src.Redo}" : "redo list: none (--redo-list FILE: REDO_AFTER_UPDATE.md)");
        r.Sources.Add(records.Count > 0 ? $"redo records: {RedoRecords.FileFor(ws.DecisionsDir)} ({RedoRecords.Summary(records)[6..]})" : "redo records: none ('concord redo add')");
        r.Sources.Add(src.Registry != null ? $"patch registry: {src.Registry} ({registry.Count} rows)" : "patch registry: none (--registry FILE: the patch CSV)");
        r.Sources.Add(src.Held != null || src.HeldPlan != null ? $"held: {src.Held ?? "-"} + plan {src.HeldPlan ?? "-"} ({held.Count} items)" : "held: none (--held FILE, --held-plan HELD_PLAN.md)");
        r.Notes.Add("LoversLab, Patreon, Dwemer and GitHub-only mods have no keyless API: not checked here.");
        var notLinked = r.Enabled - mods.Select(m => m.Folder).Distinct().Count();
        r.Notes.Add($"{notLinked} enabled mod(s) have no Nexus id in meta.ini (local builds, other sites): not checked.");
        Json.Write(Path.Combine(ws.StateDir, "updates-plan.json"), r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "updates-plan.md"), UpdatePlan.Render(r));
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "updates-plan.tsv"), UpdatePlan.Tsv(r));
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "download-list.json"), UpdatePlan.DownloadList(r, held: false).ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "download-list-held.json"), UpdatePlan.DownloadList(r, held: true).ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(UpdatePlan.Summary(r));
        foreach (var x in r.Rows.Where(x => x.Tier is "1" or "2" or "3").OrderBy(x => x.Tier).Take(12))
            Console.WriteLine($"  [{x.Tier}] {x.Folder}: {x.Installed} -> {x.Successor?.Version} ({string.Join("; ", x.Why.Take(2))})");
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "updates-plan.md")}, download-list.json, download-list-held.json");
        return 0;
    }

    // ---- redo records ----

    /// <summary>concord redo add --mod M --file F --change TEXT [--why TEXT] [--how TEXT] [--stock FILE | --stock-sha SHA] [--id ID]
    /// | show [MOD|ID...] | check [MOD|ID...] | list | import FILE | drop ID - the hand edits inside other authors' mods that an
    /// update undoes (decisions\redo.json). check: applied / lost (stock again) / gone / changed -> state\redo-check.md.</summary>
    private static int RunRedo(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        const string usage = "usage: concord redo add --mod M --file F --change TEXT [--set \"KEY=VALUE;...\"] [--why TEXT] [--how TEXT] [--stock FILE | --stock-sha SHA] [--id ID] " +
                             "| show [MOD|ID...] | check [MOD|ID...] | list | import FILE | drop ID | apply [MOD|ID...] [--dry-run|--yes] [--overwrite] [--json] | undo [ID] [--yes]";
        var inst = new Instance(ws.Config.Instance);
        var file = RedoRecords.FileFor(ws.DecisionsDir);
        var data = RedoRecords.Load(file);
        var sub = a.Count > 0 ? a[0] : "list";
        switch (sub)
        {
            case "add":
            {
                if (o.GetValueOrDefault("mod") is not { Length: > 0 } mod || o.GetValueOrDefault("file") is not { Length: > 0 } rel ||
                    o.GetValueOrDefault("change") is not { Length: > 0 } change) return Fail("redo add needs --mod, --file and --change\n" + usage);
                if (!Directory.Exists(Path.Combine(inst.ModsDir, mod))) return Fail($"no mod folder '{mod}' in {inst.ModsDir}");
                // a path under the mod folder is stored relative to it, so the record survives a moved instance
                var full = Path.GetFullPath(Path.IsPathRooted(rel) ? rel : Path.Combine(inst.ModsDir, mod, rel));
                var modRoot = Path.GetFullPath(Path.Combine(inst.ModsDir, mod)) + Path.DirectorySeparatorChar;
                rel = full.StartsWith(modRoot, StringComparison.OrdinalIgnoreCase) ? full[modRoot.Length..].Replace('\\', '/') : full;
                if (!File.Exists(full)) return Fail($"no file {full}");
                if (Concord.Core.SkyrimNet.SnFiles.ClosedFile(full)) return Fail(Concord.Core.SkyrimNet.SnFiles.Closed);
                var id = o.GetValueOrDefault("id") ?? RedoRecords.NextId(data);
                if (data.Edits.Any(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) return Fail($"'{id}' exists: 'redo drop {id}' first, or another --id");
                string? stock = null;
                if (o.GetValueOrDefault("stock") is { Length: > 0 } stockFile)
                {
                    if (!File.Exists(stockFile)) return Fail($"--stock: no file {stockFile}");
                    stock = RedoRecords.Sha256(stockFile);
                }
                else if (o.GetValueOrDefault("stock-sha") is { Length: > 0 } s)
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(s, "^[0-9a-fA-F]{64}$")) return Fail("--stock-sha: 64 hex digits");
                    stock = s.ToLowerInvariant();
                }
                if (new[] { change, o.GetValueOrDefault("why"), o.GetValueOrDefault("how") }.Any(n => n != null && Concord.Core.Extract.Secrets.Hide(n) != n))
                    return Fail("nothing recorded: the note holds something that looks like a password or a key. Write it without the value");
                var e = new RedoEdit
                {
                    Id = id, Mod = mod, File = rel, Change = change, Why = o.GetValueOrDefault("why"),
                    How = o.GetValueOrDefault("how"),
                    Sha256 = RedoRecords.Sha256(full), StockSha256 = stock, Added = DateTime.Now.ToString("yyyy-MM-dd"),
                };
                if (o.GetValueOrDefault("set") is { Length: > 0 } setText)
                {
                    // the values exactly, checked against the edited file now: each key (or GLOB / GMST) must hold its value
                    try { e.Sets = RedoAddSets(full, setText); }
                    catch (Exception x) when (x is InvalidOperationException or IOException or InvalidDataException) { return Fail("--set: " + x.Message); }
                }
                data.Edits.Add(e);
                RedoRecords.Save(file, data);
                Console.WriteLine($"redo: {e.Id} recorded for {mod}: {rel} (sha256 {e.Sha256![..12]}{(stock != null ? $", stock {stock[..12]}" : "; no stock sha256 - --stock FILE tells a lost edit from a new version")})");
                if (stock != null && stock == e.Sha256) Console.WriteLine("  WARNING: the file equals the stock file - is the edit made yet? Record it after the edit.");
                Console.WriteLine($"-> {file}");
                return 0;
            }
            case "drop":
            {
                if (a.Count != 2) return Fail("usage: concord redo drop ID");
                var e = data.Edits.FirstOrDefault(x => x.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase));
                if (e == null) return Fail($"no edit '{a[1]}' ('concord redo list')");
                data.Edits.Remove(e);
                RedoRecords.Save(file, data);
                Console.WriteLine($"redo: {e.Id} ({e.Mod}: {e.File}) dropped");
                return 0;
            }
            case "import":
            {
                if (a.Count != 2 || !File.Exists(a[1])) return Fail("usage: concord redo import FILE (REDO_AFTER_UPDATE.md: '## <MO2 folder>' sections)");
                var (added, skipped) = RedoRecords.Import(data, Path.GetFullPath(a[1]), inst.ModsDir);
                RedoRecords.Save(file, data);
                Console.WriteLine($"redo import: {added.Count} edit(s) added ({added.Count(e => e.File.Length > 0)} with a file hashed as found now); " +
                                  $"{skipped.Count} section(s) name no mod folder here{(skipped.Count > 0 ? ": " + string.Join(", ", skipped.Take(8)) + (skipped.Count > 8 ? ", ..." : "") : "")}");
                foreach (var e in added.Take(20)) Console.WriteLine($"  {e.Id} {e.Mod}: {(e.File.Length > 0 ? e.File : "(no file - 'redo add' records one)")}");
                Console.WriteLine($"-> {file}");
                return 0;
            }
            case "list":
            case "show":
            case "check":
            {
                var states = RedoRecords.CheckAll(data, inst.ModsDir, a.Skip(1).ToList());
                if (a.Count > 1 && states.Count == 0) return Fail($"no edit of {string.Join(", ", a.Skip(1))} ('concord redo list')");
                Console.WriteLine(RedoRecords.Summary(states));
                if (sub == "show") foreach (var s in states) Console.Write(RedoRecords.Show(s));
                else foreach (var s in states.Where(s => sub == "list" || s.State != "applied")) Console.WriteLine("  " + RedoRecords.Line(s) + (sub == "check" ? "  -> " + RedoRecords.What(s) : ""));
                if (sub != "check") return 0;
                var md = Path.Combine(ws.StateDir, "redo-check.md");
                Concord.Core.Util.AtomicFile.WriteAllText(md, RedoRecords.Render(states, file));
                Console.WriteLine($"-> {md}");
                return states.Any(RedoRecords.Owed) ? 1 : 0;
            }
            case "apply":
                return RunRedoApply(ws, inst, file, data, a.Skip(1).ToList(), o);
            case "undo":
                return RunRedoUndo(ws, file, data, a, o);
            default:
                return Fail($"unknown: concord redo {sub}\n{usage}");
        }
    }

    /// <summary>redo add --set: the values against the edited file as it is now (a config key holding the value, or a
    /// plugin's GLOB / GMST of that EditorID holding it).</summary>
    private static List<RedoSet> RedoAddSets(string full, string text)
    {
        var sets = RedoApply.ParseSets(text);
        if (RedoApply.IsPluginFile(full))
        {
            var forms = RedoApply.PluginForms(full);
            foreach (var set in sets)
            {
                if (Concord.Core.Extract.Secrets.WhyNot(set.Key, set.Value) is { } not) throw new InvalidOperationException(not);
                if (!forms.TryGetValue(set.Key, out var f)) throw new InvalidOperationException($"{Path.GetFileName(full)} has no GLOB or GMST '{set.Key}'");
                set.Kind = f.Form.Kind;
                if (!ConfigPatcher.Equivalent(f.Form.Value, RedoApply.AsRead(set.Value)))
                    throw new InvalidOperationException($"{set.Key} is {f.Form.Value} in the file, not {set.Value}: record it after the edit");
            }
            return sets;
        }
        var ext = Path.GetExtension(full).TrimStart('.').ToLowerInvariant();
        var body = Concord.Core.Extract.ExtractContext.ReadText(full);
        var keys = Concord.Core.Extract.ConfigExtractor.Keys(ext, body, lists: false);
        foreach (var set in sets)
        {
            if (set.Kind != "key") throw new InvalidOperationException($"{set.Kind.ToUpperInvariant()} {set.Key}: the file is no plugin");
            var key = RedoApply.ResolveKey(ext, body, set.Key, out var why) ?? throw new InvalidOperationException(why!);
            var now = keys.LastOrDefault(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;
            if (Concord.Core.Extract.Secrets.WhyNot(key, set.Value, now) is { } not) throw new InvalidOperationException(not);
            if (now == null || !ConfigPatcher.Equivalent(now, set.Value))
                throw new InvalidOperationException($"'{key}' is {(now == null ? "not in the file" : $"'{now}'")}, not '{set.Value}': record it after the edit");
            set.Key = key;
        }
        return sets;
    }

    /// <summary>houseCARL's apply for redo apply: (patch name, ops, dry run) -> its reply. Tests put their own here.</summary>
    internal static Func<string, System.Text.Json.Nodes.JsonArray, bool, string> RedoHouseCarl = (patch, ops, dry) =>
    {
        using var hc = Concord.Core.HouseCarl.HouseCarlClient.Start();
        return hc.CallTool("housecarl_apply", new System.Text.Json.Nodes.JsonObject { ["ops"] = ops.DeepClone(), ["patch"] = patch, ["dry_run"] = dry, ["format"] = "json" },
            TimeSpan.FromMinutes(dry ? 10 : 20));
    };

    /// <summary>concord redo apply [MOD|ID...] [--dry-run | --yes] [--overwrite] [--json] [--source S]: the lost edits written
    /// again (RedoApply). Without --yes a preview (state\redo-apply.json + .md, a diff per file); --yes makes the plan again,
    /// checks it equals the preview, and writes it (MO2 and the game closed).</summary>
    private static int RunRedoApply(Workspace ws, Instance inst, string store, RedoFile data, List<string> only, Dictionary<string, string> o)
    {
        var yes = o.ContainsKey("yes");
        if (yes && o.ContainsKey("dry-run")) return Fail("redo apply: --dry-run or --yes, not both");
        var json = o.ContainsKey("json");
        if (only.Count > 0 && RedoRecords.CheckAll(data, inst.ModsDir, only).Count == 0) return Fail($"no edit of {string.Join(", ", only)} ('concord redo list')");
        var running = RunningNow();
        if (yes)
            try { RedoApply.RefuseWhileRunning(running, "written"); }
            catch (InvalidOperationException e) { return Fail(e.Message); }
        // which copy of each file the game reads: MO2's overwrite folder wins over every mod
        Func<string, string?> winnerOf;
        try
        {
            var vdata = VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true });
            winnerOf = rel => vdata.Winner(rel)?.Layer;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return Fail($"redo apply: cannot tell which copy of each file the game reads ({e.Message}); nothing planned");
        }
        var plan = RedoApply.Plan(data, inst.ModsDir, only, winnerOf, o.ContainsKey("overwrite"), DateTime.Now);
        // the GLOB / GMST values: houseCARL's own dry run says whether it takes them
        foreach (var it in plan.Items.Where(i => i.Action == "patch"))
        {
            string? refused;
            try { refused = DryRunRefusal(RedoHouseCarl(RedoApply.PatchName, it.Ops!, true)); }
            catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException or System.ComponentModel.Win32Exception)
            { refused = "houseCARL is not reachable: " + e.Message.Split('\n')[0]; }
            if (refused == null) continue;
            it.Action = "manual";
            it.Why = $"houseCARL's dry run refused it ({refused}): do it by hand";
        }
        var md = Path.Combine(ws.StateDir, "redo-apply.md");
        var planFile = RedoApply.PlanFile(ws.StateDir);
        if (!yes)
        {
            Json.Write(planFile, plan);
            AtomicFile.WriteAllText(md, RedoApply.Render(plan, null));
            if (json) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = false, summary = RedoApply.Summary(plan), plan }, Json.Options)); return 0; }
            Console.WriteLine("Preview: nothing has changed yet.");
            Console.WriteLine("  " + RedoApply.Summary(plan));
            foreach (var it in plan.Items)
            {
                Console.WriteLine($"  {it.Id} {it.Mod}: {it.File} [{it.State}] - {RedoApply.ActionWords(it.Action)}");
                if (it.Winner != null) Console.WriteLine($"    note: the game reads {it.Winner}'s copy of this file");
                if (it.Why != null) Console.WriteLine("    " + it.Why);
                foreach (var l in it.Diff.Take(12)) Console.WriteLine("    " + l);
                if (it.Diff.Count > 12) Console.WriteLine($"    ... {it.Diff.Count - 12} more line(s) in the report");
            }
            if (plan.Writes > 0) Console.WriteLine("  write it: concord redo apply --yes (MO2 and the game closed); undo: concord redo undo ID --yes");
            Console.WriteLine($"-> {md}");
            return 0;
        }
        var saved = File.Exists(planFile) ? Json.Read<RedoPlan>(planFile) : null;
        if (saved == null) return Fail("no preview yet: run concord redo apply (without --yes) first and look at it");
        if (RedoApply.Fingerprint(saved) != RedoApply.Fingerprint(plan))
        {
            Json.Write(planFile, plan);
            AtomicFile.WriteAllText(md, RedoApply.Render(plan, null));
            return Fail($"nothing written: the plan is not the one previewed (a file or a record changed since). The new preview is in {md}; look at it and run --yes again");
        }
        if (plan.Writes == 0) return Fail("nothing to write: " + RedoApply.Summary(plan) + (plan.Items.Any(i => i.Action == "manual") ? $" (the manual steps are in {md})" : ""));
        RedoSession s;
        try
        {
            s = RedoApply.Apply(plan, data, inst.ModsDir, ws.StateDir, Ledger.FileFor(ws.Root), Path.Combine(ws.BackupsDir, "redo"), running,
                (patch, ops) => RedoHouseCarl(patch, ops, false), o.GetValueOrDefault("source") ?? "user", DateTime.Now);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
        RedoRecords.Save(store, data);
        File.Delete(planFile);
        AtomicFile.WriteAllText(md, RedoApply.Render(plan, s));
        var wrote = s.Files.Count + (s.PatchPlugin != null ? 1 : 0);
        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = wrote > 0, id = s.Id, session = s, plan }, Json.Options));
            return s.Failed.Count > 0 ? 1 : 0;
        }
        if (wrote > 0)
            Console.WriteLine($"Done (redo apply {s.Id}): {s.Files.Count} file(s) written and read back" +
                              (s.PatchPlugin != null ? $"; {s.PatchPlugin} in the new mod folder '{Path.GetFileName(s.PatchDir)}' (NOT on in MO2 yet: turn it on there)" : "") + ".");
        foreach (var f in s.Files) Console.WriteLine($"  {f.Id}: {f.Path} (backup {f.Backup}; ledger {f.LedgerId})");
        foreach (var f in s.Failed) Console.WriteLine("  NOT WRITTEN: " + f);
        foreach (var it in plan.Items.Where(i => i.Action == "manual")) Console.WriteLine($"  by hand: {it.Id} {it.Mod}: {it.File} - {it.Why}");
        if (wrote > 0) Console.WriteLine($"  the records' sha256 are updated; undo: concord redo undo {s.Id} --yes");
        Console.WriteLine($"-> {md}");
        return s.Failed.Count > 0 ? 1 : 0;
    }

    /// <summary>concord redo undo [ID] [--yes]: without an id the applies written; with one a preview, --yes puts the
    /// backups back and moves a patch folder into backups\redo (nothing deleted).</summary>
    private static int RunRedoUndo(Workspace ws, string store, RedoFile data, List<string> a, Dictionary<string, string> o)
    {
        var all = RedoApply.Changes(ws.StateDir);
        if (a.Count < 2)
        {
            if (all.Count == 0) { Console.WriteLine("no redo apply written in this workspace"); return 0; }
            foreach (var x in all)
                Console.WriteLine($"  {x.Id}  {x.When}  {x.Files.Count} file(s){(x.PatchPlugin != null ? $" + {x.PatchPlugin}" : "")}  {x.Outcome ?? "in place - undo: concord redo undo " + x.Id + " --yes"}");
            return 0;
        }
        var s = all.FirstOrDefault(x => x.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase));
        if (s == null) return Fail($"no redo apply {a[1]} in this workspace ('concord redo undo' lists them)");
        if (s.Outcome == null && RedoApply.Far(ws.StateDir, s) is { } far) return Fail($"redo apply {s.Id} cannot be undone: {far}");
        if (!o.ContainsKey("yes"))
        {
            Console.WriteLine($"Preview: nothing has changed yet. Undo {s.Id}: " + (s.Outcome != null ? $"not possible - it was {s.Outcome} already." :
                $"{s.Files.Count} file(s) back as the update left them (from the backups)" +
                (s.PatchPlugin != null ? $", the patch folder '{Path.GetFileName(s.PatchDir)}' out of MO2's mods into Concord's backups" : "") + "; the records' sha256 as they were."));
            foreach (var f in s.Files) Console.WriteLine($"  {f.Path}");
            if (s.Outcome == null) Console.WriteLine($"  run it: concord redo undo {s.Id} --yes  (MO2 and the game closed)");
            return s.Outcome == null ? 0 : 2;
        }
        try
        {
            var (_, done, left) = RedoApply.Undo(ws.StateDir, data, Path.Combine(ws.BackupsDir, "redo"), Ledger.FileFor(ws.Root), s.Id, RunningNow(),
                o.GetValueOrDefault("source") ?? "user", DateTime.Now);
            RedoRecords.Save(store, data);
            Console.WriteLine($"Undone {s.Id}: {done.Count} file(s) back.");
            foreach (var l in left) Console.WriteLine("  LEFT: " + l);
            return left.Count > 0 ? 1 : 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    /// <summary>The redo store's edits with their state now (empty without a store): update status and updates plan read it.</summary>
    private static List<RedoState> RedoNow(Workspace ws, Instance inst) =>
        RedoRecords.CheckAll(RedoRecords.Load(RedoRecords.FileFor(ws.DecisionsDir)), inst.ModsDir);

    private static void PrintRedo(List<RedoState> states)
    {
        if (states.Count == 0) return;
        Console.WriteLine(RedoRecords.Summary(states));
        foreach (var s in states.Where(RedoRecords.Owed).Take(20)) Console.WriteLine("  " + RedoRecords.Line(s) + "  -> " + RedoRecords.What(s));
    }

    private sealed class UpdatesCache
    {
        public string Taken { get; set; } = "";
        public Dictionary<string, LivePage> Pages { get; set; } = [];
        public HashSet<string> Changelogs { get; set; } = [];
    }

    // ---- release check ----

    /// <summary>concord release check PATH... [--account NAME] [--name "REAL NAME"] [--email ADDR] [--terms "a;b"]
    /// [--dll SHIPPED --rebuilt REBUILT] [--repo DIR --tag T] [--out FILE] - privacy, licence files, zip layout, shipped DLL =
    /// tagged source; release art / release package (RunReleaseKit). No workspace needed.</summary>
    private static int RunRelease(List<string> a, Dictionary<string, string> o, string[] raw)
    {
        if (a.Count > 0 && a[0] is "art" or "package") return RunReleaseKit(a, o, raw);
        if (a.Count == 0 || a[0] != "check") return Fail("usage: concord release check PATH... [--account NAME] [--name \"REAL NAME\"] [--email ADDR] [--terms \"a;b\"] [--dll SHIPPED --rebuilt REBUILT] [--repo DIR --tag T] [--out FILE]" +
                                                         " | art --title TEXT ... | package --dll FILE ...");
        var paths = a.Skip(1).ToList();
        if (paths.Count == 0 && !o.ContainsKey("dll")) return Fail("release check: name the release files or folders");
        var r = CheckRelease(paths, o);
        if (o.GetValueOrDefault("dll") is { } dll)
        {
            if (o.GetValueOrDefault("rebuilt") is not { } rebuilt) return Fail("--dll needs --rebuilt (the DLL built from the tag)");
            if (!File.Exists(dll) || !File.Exists(rebuilt)) return Fail($"no file: {(!File.Exists(dll) ? dll : rebuilt)}");
            ReleaseCheck.CompareDll(r, dll, rebuilt);
        }
        if (o.GetValueOrDefault("repo") is { } repo)
        {
            if (o.GetValueOrDefault("tag") is not { } tag) return Fail("--repo needs --tag");
            var (commit, differs, problem) = ReleaseCheck.TagState(repo, tag);
            if (problem != null) r.Findings.Add(new ReleaseFinding("error", "tag", repo, problem));
            else
            {
                var c = commit ?? "";
                r.Tag = $"tag {tag} = {c[..Math.Min(12, c.Length)]}, working tree {(differs.Count == 0 ? "equals the tag" : $"differs in {differs.Count} file(s)")}";
                if (differs.Count > 0)
                    r.Findings.Add(new ReleaseFinding("warning", "tag", repo, $"the working tree differs from {tag}: {string.Join(", ", differs.Take(12))}{(differs.Count > 12 ? ", ..." : "")} - build the release from the tag"));
            }
        }
        return PrintRelease(r, o.GetValueOrDefault("out") ?? ReportInWorkspace(o, "release-check.md"));
    }

    /// <summary>A check's report with no --out (review C41): the workspace's state folder when one is there (--workspace,
    /// or CONCORD_WORKSPACE), else null = printed only, nothing written.</summary>
    internal static string? ReportInWorkspace(Dictionary<string, string> o, string name)
    {
        var root = o.GetValueOrDefault("workspace") is { Length: > 0 } w ? w : EnvWorkspace();
        if (root is not { Length: > 0 } || !File.Exists(Path.Combine(root, "workspace.json"))) return null;
        return Path.Combine(Path.GetFullPath(root), "state", name);
    }

    /// <summary>Writes a report (review C2): a file already there that is not an earlier report of the same kind (its first
    /// line differs) is copied to FILE.TIME.bak first, never replaced without one. Returns the backup's path, or null.</summary>
    internal static string? WriteReport(string file, string text)
    {
        string? backup = null;
        if (File.Exists(file))
        {
            string first;
            try { using var rd = new StreamReader(file); first = rd.ReadLine() ?? ""; }
            catch (IOException) { first = ""; }
            var own = new StringReader(text).ReadLine() ?? "";
            // an empty first line counts as someone else's file: only a report's own title line is ours
            if (first.Length == 0 || first != own)
            {
                backup = $"{file}.{DateTime.Now:yyyyMMdd-HHmmss}.bak";
                File.Copy(file, backup, overwrite: true);
            }
        }
        Concord.Core.Util.AtomicFile.WriteAllText(file, text);
        return backup;
    }

    /// <summary>The privacy / licence / layout part of the release check over files and folders: the account, the real
    /// name and e-mail (--name / --email, else git's global identity) as whole words, C:\Users and --terms.</summary>
    private static ReleaseReport CheckRelease(List<string> paths, Dictionary<string, string> o)
    {
        var terms = ReleaseCheck.DefaultTerms(o.GetValueOrDefault("account"));
        terms.AddRange(SplitList(o.GetValueOrDefault("terms")).Where(t => !terms.Contains(t, StringComparer.OrdinalIgnoreCase)));
        var identity = ReleaseCheck.Identity(o.GetValueOrDefault("name"), o.GetValueOrDefault("email"));
        var r = ReleaseCheck.Check(paths, terms, o.GetValueOrDefault("account"), identity);
        // counted, never printed: the report is meant to be shared
        r.Notes.Add(ReleaseCheck.TermsNote(terms.Count, SplitList(o.GetValueOrDefault("terms")).Count()));
        r.Notes.Add($"identity: {identity.Count} name / e-mail value(s) matched as whole words ({(o.ContainsKey("name") || o.ContainsKey("email") ? "given" : "git's global user.name / user.email")})");
        return r;
    }

    internal static int PrintRelease(ReleaseReport r, string? outFile)
    {
        var backup = outFile != null ? WriteReport(outFile, ReleaseCheck.Render(r)) : null;
        if (outFile == null) Console.Write(ReleaseCheck.Render(r));
        Console.WriteLine(ReleaseCheck.Summary(r));
        foreach (var f in r.Findings.Where(f => f.Severity == "error").Take(15)) Console.WriteLine($"  ERROR [{f.Check}] {r.Shown(f.Where)}: {r.Shown(f.What)}");
        foreach (var f in r.Findings.Where(f => f.Severity == "warning").Take(10)) Console.WriteLine($"  WARN  [{f.Check}] {r.Shown(f.Where)}: {r.Shown(f.What)}");
        if (r.PathPrefixes.Count > 0) Console.WriteLine("  path prefixes: " + string.Join(", ", r.PathPrefixes.OrderByDescending(x => x.Value).Take(8).Select(x => $"{x.Key} ({x.Value})")));
        if (backup != null) Console.WriteLine($"  the file that was there is kept: {r.Shown(backup)}");
        Console.WriteLine(outFile != null ? $"-> {r.Shown(outFile)}" : "(no workspace and no --out: the report above was not written to a file)");
        return r.Findings.Any(f => f.Severity == "error") ? 2 : 0;
    }

    /// <summary>concord plugin diff OLD NEW [--map CSV] [--out FILE]: an author's two plugin versions record by record and
    /// field by field; with our compacted copy's FormID map, which records it needs and at which ids (round 8). Reads only;
    /// the report goes to --out or %TEMP%. No workspace needed.</summary>
    private static int RunPlugin(List<string> a, Dictionary<string, string> o)
    {
        if (a.Count > 0 && a[0] is "update" or "write" or "changes" or "undo") return RunPluginUpdate(a, o);
        if (a is not ["diff", var oldPath, var newPath])
            return Fail(PluginUsage);
        foreach (var f in new[] { oldPath, newPath }.Concat(o.GetValueOrDefault("map") is { } m ? [m] : []))
            if (!File.Exists(f)) return Fail($"no such file: {f}");
        var r = Concord.Core.Formats.PluginDiff.Compare(oldPath, newPath, o.GetValueOrDefault("map"));
        var outFile = o.GetValueOrDefault("out") ?? Path.Combine(Path.GetTempPath(), $"concord-plugin-diff-{Path.GetFileNameWithoutExtension(newPath)}.md");
        Concord.Core.Util.AtomicFile.WriteAllText(outFile, Concord.Core.Formats.PluginDiff.Render(r));
        Console.WriteLine(Concord.Core.Formats.PluginDiff.Summary(r));
        foreach (var n in r.Notes) Console.WriteLine("  note: " + n);
        foreach (var c in r.Changes.Take(15))
            Console.WriteLine($"  {c.Kind,-8} {c.Sig} {c.Key} {c.EditorId}{(c.Fields.Count > 0 ? ": " + string.Join(", ", c.Fields.Take(6)) : "")}{(c.Need.Length > 0 ? " - " + c.Need : "")}");
        if (r.Changes.Count > 15) Console.WriteLine($"  ... {r.Changes.Count - 15} more in the report");
        Console.WriteLine($"-> {outFile}");
        return 0;
    }

    /// <summary>concord release art --title TEXT [--subtitle TEXT] [--line TEXT]... [--font NAME] [--out DIR] [--mark [--node NAME]...
    /// | --logo FILE] [--footer TEXT] - page pictures (1920x1080, 1300x372 header, 1280x640 social): plain text cards, or with
    /// --mark / --logo the designed ones (a mark drawn by code or your logo beside the text, navy; --mark adds the mark alone at 512). concord release package --dll FILE [--pdb FILE] --version V
    /// --name NAME [--docs DIR] [--folder NAME] [--out DIR] - the SKSE plugin's zips + SHA256SUMS, then the release check
    /// over them (its report in %TEMP%, never beside them).</summary>
    private static int RunReleaseKit(List<string> a, Dictionary<string, string> o, string[] raw)
    {
        if (a.Count != 1) return Fail($"usage: concord release {a[0]} takes options only (concord help)");
        var outDir = Path.GetFullPath(o.GetValueOrDefault("out") ?? Path.Combine(Environment.CurrentDirectory, a[0] == "art" ? "art" : "release"));
        if (a[0] == "art")
        {
            if (o.GetValueOrDefault("title") is not { Length: > 0 } title)
                return Fail("usage: concord release art --title TEXT [--subtitle TEXT] [--line TEXT]... [--font NAME] [--out DIR] [--mark [--node NAME]... | --logo FILE] [--footer TEXT]");
            // --line and --node may be given several times (ParseOptions keeps the last one)
            List<string> Many(string name)
            {
                var list = new List<string>();
                for (var i = 0; i + 1 < raw.Length; i++)
                    if (raw[i].Equals("--" + name, StringComparison.OrdinalIgnoreCase) && !raw[i + 1].StartsWith("--")) list.Add(raw[++i]);
                return list;
            }
            var lines = Many("line");
            var nodes = Many("node");
            var mark = o.ContainsKey("mark") || nodes.Count > 0;
            var logo = o.GetValueOrDefault("logo");
            if (mark && logo != null) return Fail("release art: --mark (a mark drawn by code) or --logo FILE (your own picture), not both");
            if (nodes.Count > 8) return Fail("release art: at most 8 --node names around the mark");
            var design = mark || logo != null || o.ContainsKey("footer")
                ? new Concord.Core.ReleaseKit.ArtDesign { Mark = mark, Nodes = nodes, Logo = logo, Footer = o.GetValueOrDefault("footer") }
                : null;
            var files = Concord.Core.ReleaseKit.ReleaseArt.Make(title, o.GetValueOrDefault("subtitle"), lines, outDir, o.GetValueOrDefault("font") ?? "Segoe UI", design);
            foreach (var f in files) Console.WriteLine($"  {Path.GetFileName(f.Path)}  {f.Width}x{f.Height}  {new FileInfo(f.Path).Length / 1024} KB  ink {f.Ink:P1}");
            var blank = files.Where(f => f.Ink < 0.001).ToList();
            if (blank.Count > 0) Console.WriteLine($"  WARNING: {blank.Count} picture(s) drew almost nothing - is the font installed?");
            Console.WriteLine($"release art: {files.Count} pictures -> {outDir}");
            return blank.Count > 0 ? 1 : 0;
        }
        if (o.GetValueOrDefault("dll") is not { Length: > 0 } dll || o.GetValueOrDefault("version") is not { Length: > 0 } version ||
            o.GetValueOrDefault("name") is not { Length: > 0 } name)
            return Fail("usage: concord release package --dll FILE [--pdb FILE] --version V --name NAME [--docs DIR] [--folder NAME] [--out DIR]");
        var p = Concord.Core.ReleaseKit.ReleasePackage.Pack(dll, o.GetValueOrDefault("pdb"), name, version, outDir, o.GetValueOrDefault("docs"), o.GetValueOrDefault("folder"));
        Console.WriteLine($"release package: {Path.GetFileName(p.Main)} ({p.Entries.Count} files){(p.Pdb != null ? $", {Path.GetFileName(p.Pdb)}" : "")}, SHA256SUMS -> {outDir}");
        foreach (var e in p.Entries) Console.WriteLine("  " + e);
        foreach (var n in p.Notes) Console.WriteLine("  NOTE " + n);
        foreach (var (f, h) in p.Sha256) Console.WriteLine($"  {h}  {f}");
        // --name is the package's name here, not a real name to look for: the check uses the account and git's identity
        var check = new Dictionary<string, string>(o, StringComparer.OrdinalIgnoreCase);
        check.Remove("name");
        var r = CheckRelease(new[] { p.Main, p.Pdb }.OfType<string>().ToList(), check);
        // the report names local build paths (the account and identity masked): never beside the archives, where it would ship with them
        return PrintRelease(r, Path.Combine(Path.GetTempPath(), $"concord-release-check-{name}-{version}.md"));
    }

    // ---- upstream ----

    /// <summary>concord upstream status | show ID | add ID --mod M --finding F [KEY=VALUE...] | set ID KEY=VALUE... |
    /// import FILE | check [--refresh] [--file F] - findings in other mods. -> decisions\upstream.json, state\upstream.md</summary>
    private static int RunUpstream(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var file = o.GetValueOrDefault("file") ?? Upstream.FileFor(ws.DecisionsDir);
        var data = Upstream.Load(file);
        var sub = a.Count > 0 ? a[0] : "status";
        void Save() { Directory.CreateDirectory(Path.GetDirectoryName(file)!); Json.Write(file, data); }
        UpstreamRow? Row(string id) => data.Rows.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        switch (sub)
        {
            case "import":
            {
                if (a.Count < 2 || !File.Exists(a[1])) return Fail("usage: concord upstream import FILE (a concord-upstream/1 JSON)");
                var from = Json.Read<UpstreamFile>(a[1]) ?? throw new InvalidDataException($"{a[1]} is no upstream file");
                var (added, filled) = Upstream.Import(data, from);
                Save();
                Console.WriteLine($"upstream import: {added} new row(s), {filled} empty field(s) filled; {data.Rows.Count} rows -> {file}");
                return 0;
            }
            case "add":
            {
                if (a.Count < 2) return Fail("usage: concord upstream add ID --mod M --finding F [KEY=VALUE...]");
                if (Row(a[1]) != null) return Fail($"'{a[1]}' exists: use upstream set");
                if (!o.TryGetValue("mod", out var mod) || !o.TryGetValue("finding", out var finding)) return Fail("upstream add needs --mod and --finding");
                var row = new UpstreamRow { Id = a[1], Mod = mod, Finding = finding, FoundOn = DateTime.Now.ToString("yyyy-MM-dd") };
                foreach (var kv in a.Skip(2))
                    if (kv.IndexOf('=') is > 0 and var eq && Upstream.Set(row, kv[..eq], kv[(eq + 1)..]) is { } err) return Fail(err);
                data.Rows.Add(row);
                Save();
                Console.WriteLine($"upstream: {row.Id} added -> {file}");
                return 0;
            }
            case "set":
            {
                if (a.Count < 3) return Fail($"usage: concord upstream set ID KEY=VALUE... (keys: {string.Join(", ", Upstream.Fields)})");
                var row = Row(a[1]);
                if (row == null) return Fail($"no row '{a[1]}' (upstream status lists them)");
                foreach (var kv in a.Skip(2))
                {
                    var eq = kv.IndexOf('=');
                    if (eq <= 0) return Fail($"'{kv}': use KEY=VALUE");
                    if (Upstream.Set(row, kv[..eq], kv[(eq + 1)..]) is { } err) return Fail(err);
                }
                if (row.Package != null && row.PackageSha256 == null && Upstream.Sha256(row.Package) is { } sha) row.PackageSha256 = sha;
                Save();
                Console.WriteLine($"upstream: {row.Id} updated");
                Console.Write(Upstream.Show(row));
                return 0;
            }
            case "show":
            {
                if (a.Count < 2 || Row(a[1]) is not { } row) return Fail("usage: concord upstream show ID");
                Console.Write(Upstream.Show(row));
                foreach (var f in Upstream.Flags(new UpstreamFile { Rows = [row] })) Console.WriteLine($"  OWED {f.Flag}: {f.What}");
                return 0;
            }
            case "status":
            case "check":
            {
                Dictionary<string, LivePage>? pages = null;
                string? note = null;
                // offline (M17): check reads the last answers like status, and the cache stays as it is
                if (sub == "check" && Concord.Core.Util.Offline.On)
                    Console.Error.WriteLine("Nexus not asked (offline): the page versions of the last 'upstream check' are used");
                if (sub == "check" && !Concord.Core.Util.Offline.On)
                {
                    var ids = data.Rows.Where(r => r.NexusId != null && long.TryParse(r.NexusId, out _)).Select(r => r.NexusId!).Distinct().ToList();
                    Console.Error.WriteLine($"Nexus: asking {ids.Count} page(s)");
                    pages = NexusLive.Fetch(ids, UpdatesHttp, changelog: false, progress: Concord.Core.Util.RunLog.Line);
                    var silent = ids.Count - pages.Count;
                    note = $"Checked against Nexus {DateTime.Now:yyyy-MM-dd HH:mm}: {pages.Count(p => !p.Value.Missing)} page(s) read, {pages.Count(p => p.Value.Missing)} gone" +
                           (silent > 0 ? $", {silent} not looked up (Nexus did not answer)." : ".");
                    if (silent > 0) Console.Error.WriteLine($"Nexus did not answer: {silent} page(s) not looked up. Try again later.");
                    // the last answers stay when Nexus gave none this time
                    if (pages.Count > 0 || ids.Count == 0)
                    {
                        Directory.CreateDirectory(ws.CacheDir);
                        Json.Write(Path.Combine(ws.CacheDir, "upstream-nexus.json"), pages);
                    }
                }
                else if (Json.Read<Dictionary<string, LivePage>>(Path.Combine(ws.CacheDir, "upstream-nexus.json")) is { } cached)
                {
                    pages = cached;
                    note = $"Page versions from the last 'upstream check' ({File.GetLastWriteTime(Path.Combine(ws.CacheDir, "upstream-nexus.json")):yyyy-MM-dd HH:mm}).";
                }
                var flags = Upstream.Flags(data, pages);
                Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "upstream.md"), Upstream.Render(data, flags, note));
                Console.WriteLine(Upstream.Summary(data, flags));
                foreach (var f in flags.Take(20)) Console.WriteLine($"  {f.Id} {f.Flag}: {f.What}");
                Console.WriteLine($"-> {Path.Combine(ws.StateDir, "upstream.md")} (tracker: {file})");
                return 0;
            }
            default:
                return Fail($"unknown: concord upstream {sub} (status | show ID | add ID | set ID KEY=VALUE... | import FILE | check)");
        }
    }

    // ---- skyrimnet budget ----

    /// <summary>concord skyrimnet budget [--log FILE] [--level N] [--deco "FILE;FILE"] - rendered prompt sizes per
    /// category / section, template winners, submodule sizes. -> state\skyrimnet\budget.md / .json</summary>
    private static int RunSnBudget(Workspace ws, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var log = o.GetValueOrDefault("log") ?? Concord.Core.SkyrimNet.SnBudget.FindLog([
            Path.Combine(inst.OverwriteDir, "SKSE", "Plugins", "SkyrimNet", "logs"),
            Path.Combine(Concord.Core.SkyrimNet.SnLog.DefaultFolder(inst), "SkyrimNet", "logs"),
        ]);
        if (log == null || !File.Exists(log)) return Fail("no SkyrimNet request log (logs\\*input*.log in overwrite\\SKSE\\Plugins\\SkyrimNet): --log FILE");
        var level = int.TryParse(o.GetValueOrDefault("level"), out var l) && l is >= 1 and <= 4 ? l : 2;
        Concord.Core.SkyrimNet.SnBudgetReport r;
        using (var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), System.Text.Encoding.UTF8))
            r = Concord.Core.SkyrimNet.SnBudget.Read(reader, level, log);
        // the content library from the virtual Data folder (no extract needed)
        var st = Concord.Core.SkyrimNet.SnContent.Resolve(VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true }));
        Concord.Core.SkyrimNet.SnBudget.Library(r, st);
        if (o.GetValueOrDefault("deco") is { } deco) Concord.Core.SkyrimNet.SnBudget.Decorators(r, SplitList(deco));
        var dir = Path.Combine(ws.StateDir, "skyrimnet");
        Directory.CreateDirectory(dir);
        Json.Write(Path.Combine(dir, "budget.json"), r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "budget.md"), Concord.Core.SkyrimNet.SnBudget.Render(r));
        Console.WriteLine(Concord.Core.SkyrimNet.SnBudget.Summary(r));
        foreach (var c in r.Categories.Take(6))
            Console.WriteLine($"  {c.Category} ({c.Kind}): {c.Calls} calls x {c.AvgChars:N0} chars = {c.Share}%; biggest sections: " +
                              string.Join(", ", c.Blocks.Where(b => b.Header != "(preamble)").Take(3).Select(b => $"{b.Header} {b.PerRequest:N0}")));
        Console.WriteLine($"-> {Path.Combine(dir, "budget.md")}");
        return 0;
    }

    // ---- papyrus lint ----

    /// <summary>concord papyrus lint [--mod "A;B"] [--pitfalls DIR] [--no-pitfalls] [--max-string N] - every winning
    /// script: Papyrus Pitfalls checks + speed patterns. -> state\papyrus-lint.md / .json</summary>
    private static int RunPapyrusLint(Workspace ws, Dictionary<string, string> o)
    {
        var only = SplitList(o.GetValueOrDefault("mod"));
        // the game's own scripts are never judged
        if (UnknownMods(ws, only.Where(m => m != VirtualData.OverwriteLayer)) is { } bad) return bad;
        var inst = new Instance(ws.Config.Instance);
        // the winning scripts from the virtual Data folder (no extract needed)
        var v = VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true });
        bool Keep(Provider p) => p.Layer != VirtualData.GameLayer && (only.Count == 0 || only.Contains(p.Layer, StringComparer.OrdinalIgnoreCase));
        var limit = int.TryParse(o.GetValueOrDefault("max-string"), out var ms) && ms > 0 ? ms : PapyrusLint.DefaultLimit;
        var r = new LintReport { Taken = DateTime.Now.ToString("s") };
        var store = new ScriptStore(v);
        var pex = v.Files.Where(kv => kv.Key.StartsWith("scripts/", StringComparison.Ordinal) && kv.Key.EndsWith(".pex", StringComparison.Ordinal) &&
                                      kv.Key.Count(c => c == '/') == 1 && kv.Value.Count > 0 && Keep(kv.Value[^1]))
            .Select(kv => (Name: Path.GetFileNameWithoutExtension(kv.Key), W: kv.Value[^1])).ToList();
        var found = new System.Collections.Concurrent.ConcurrentBag<LintFinding>();
        var unreadable = 0;
        Parallel.ForEach(pex, new ParallelOptions { MaxDegreeOfParallelism = 6 }, x =>
        {
            try
            {
                var raw = store.Raw(x.Name);
                if (raw == null) return;
                Concord.Core.Formats.PexScript? parsed = null;
                try { parsed = Concord.Core.Formats.Pex.Parse(raw.Value.Bytes); }
                catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or EndOfStreamException) { Interlocked.Increment(ref unreadable); }
                foreach (var f in PapyrusLint.CheckPex(x.W.Layer, x.Name, raw.Value.Bytes, parsed, limit)) found.Add(f);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Interlocked.Increment(ref unreadable); }
        });
        r.Pex = pex.Count;
        // sources: scripts/source/*.psc (SSE) and source/scripts/*.psc (the CK's layout)
        var psc = v.Files.Where(kv => (kv.Key.StartsWith("source/scripts/", StringComparison.Ordinal) || kv.Key.StartsWith("scripts/source/", StringComparison.Ordinal)) &&
                                      kv.Key.EndsWith(".psc", StringComparison.Ordinal) && kv.Value.Count > 0 && Keep(kv.Value[^1]))
            .Select(kv => (Name: Path.GetFileNameWithoutExtension(kv.Key), Key: kv.Key, W: kv.Value[^1]))
            // one source per script (a mod may ship it in both places): the copy from the mod that wins the .pex, then the CK's layout
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => v.Winner($"scripts/{x.Name}.pex")?.Layer == x.W.Layer).ThenBy(x => x.Key.StartsWith("source/scripts/") ? 0 : 1).First())
            .Select(x => (x.Name, x.W)).ToList();
        foreach (var x in psc)
        {
            string text;
            try { text = System.Text.Encoding.Latin1.GetString(Concord.Core.SkyrimNet.SnContent.ReadBytes(x.W)); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FileNotFoundException) { unreadable++; continue; }
            foreach (var f in PapyrusLint.CheckPsc(x.W.Layer, x.Name, text, limit)) found.Add(f);
        }
        r.Psc = psc.Count;
        r.Unreadable = unreadable;
        if (!o.ContainsKey("no-pitfalls"))
        {
            if (PapyrusLint.FindPitfalls(o.GetValueOrDefault("pitfalls") ?? Concord.Core.Util.PrivatePack.Setting("pitfalls")) is { } tool)
            {
                r.Pitfalls = tool.Label;
                var loose = psc.Where(x => x.W.Loose).ToList();
                var who = loose.GroupBy(x => x.W.FullPath, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => (g.First().W.Layer, g.First().Name), StringComparer.OrdinalIgnoreCase);
                foreach (var f in PapyrusLint.RunPitfalls(tool, loose.Select(x => x.W.FullPath).ToList(), p => who.TryGetValue(p, out var w) ? w : ("?", Path.GetFileNameWithoutExtension(p)), r.Notes))
                    found.Add(f);
                if (psc.Count > loose.Count) r.Notes.Add($"{psc.Count - loose.Count} source(s) sit in archives: none-array ran on loose sources only");
            }
            else r.Notes.Add("Papyrus Pitfalls not found (--pitfalls DIR, CONCORD_PITFALLS, or papyrus-pitfalls on PATH): none-array left out");
        }
        else r.Notes.Add("--no-pitfalls: none-array left out");
        r.Findings = found.OrderBy(f => f.Mod, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Script, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Where, StringComparer.Ordinal).ToList();
        Json.Write(Path.Combine(ws.StateDir, "papyrus-lint.json"), r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "papyrus-lint.md"), PapyrusLint.Render(r));
        Console.WriteLine(PapyrusLint.Summary(r));
        foreach (var f in r.Findings.Where(f => f.Severity == "error").Take(10)) Console.WriteLine($"  ERROR [{f.Rule}] {f.Mod}: {f.Script} {f.Where}");
        foreach (var n in r.Notes) Console.WriteLine("  NOTE: " + n);
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "papyrus-lint.md")}");
        return 0;
    }

    // ---- assets ----

    /// <summary>concord assets [--mod "A;B"] [--top N] - the winning-asset budget. -> state\assets-budget.md / .json</summary>
    private static int RunAssets(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count > 0 && a[0] != "budget") return Fail($"unknown: concord assets {a[0]} (budget)");
        var only = SplitList(o.GetValueOrDefault("mod"));
        if (UnknownMods(ws, only, layers: true) is { } bad) return bad;
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var top = int.TryParse(o.GetValueOrDefault("top"), out var n) && n > 0 ? n : 50;
        var r = AssetBudget.Build(v, only.Count == 0 ? null : m => only.Contains(m, StringComparer.OrdinalIgnoreCase), top, m => Console.Error.WriteLine(m));
        Json.Write(Path.Combine(ws.StateDir, "assets-budget.json"), r);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "assets-budget.md"), AssetBudget.Render(r));
        Console.WriteLine(AssetBudget.Summary(r));
        foreach (var m in r.Mods.Take(8)) Console.WriteLine($"  {m.Mod}: {m.Textures:N0} textures, ~{m.VramBytes / 1048576.0:N0} MB VRAM, {m.Meshes:N0} meshes");
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "assets-budget.md")}");
        return 0;
    }

    // ---- deploy check / guard ----

    /// <summary>concord deploy check FILE [--root DIR] | deploy guard [--lock FILE] [--backups DIR] [--min-ticked N]
    /// [--max-age HOURS] [--profile-dir DIR] [--mo2-may-run] - both only check.</summary>
    private static int RunDeploy(List<string> a, Dictionary<string, string> o)
    {
        var sub = a.Count > 0 ? a[0] : "";
        switch (sub)
        {
            case "check":
            {
                if (a.Count < 2) return Fail("usage: concord deploy check DEPLOY.md [--root DIR]");
                if (!File.Exists(a[1])) return Fail($"no file {a[1]} - name the deploy list (a DEPLOY.md with the files and their sha256)");
                var r = DeployCheck.Check(a[1], o.GetValueOrDefault("root"));
                var outFile = o.GetValueOrDefault("out") ?? ReportInWorkspace(o, "deploy-check.md");
                var backup = outFile != null ? WriteReport(outFile, DeployCheck.Render(r)) : null;
                if (outFile == null) Console.Write(DeployCheck.Render(r));
                Console.WriteLine(DeployCheck.Summary(r));
                foreach (var i in r.Items.Where(i => i.State is not ("DEPLOYED" or "SAME" or "REMOVED")).Take(30)) Console.WriteLine($"  {i.State,-13} {i.Path}: {i.Why}");
                foreach (var n in r.Notes) Console.WriteLine("  NOTE: " + n);
                if (backup != null) Console.WriteLine($"  the file that was there is kept: {backup}");
                Console.WriteLine(outFile != null ? $"-> {outFile}" : "(no workspace and no --out: the report above was not written to a file)");
                return r.Items.Any(i => i.State is "CHANGED-SINCE" or "MISSING" or "NO-ROOT") ? 2 : 0;
            }
            case "guard":
            {
                // the same lock and floor as 'concord mo2 begin' (--lock / --min-ticked, CONCORD_MO2_LOCK / _FLOOR, the
                // private pack's mo2_lock / mo2_floor), so the two guards give one answer
                string profileDir;
                string? lockFile;
                if (o.GetValueOrDefault("profile-dir") is { } pd)
                {
                    profileDir = pd;
                    lockFile = o.GetValueOrDefault("lock") ?? Environment.GetEnvironmentVariable("CONCORD_MO2_LOCK") ?? PrivatePack.Setting("mo2_lock");
                }
                else
                {
                    var ws = OpenWorkspace(o);
                    profileDir = Mo2ProfileDir(ws, o);
                    lockFile = Mo2LockFile(ws, o);
                }
                var min = int.TryParse(o.GetValueOrDefault("min-ticked") ?? Environment.GetEnvironmentVariable("CONCORD_MO2_FLOOR"), out var m) ? m : PrivatePack.IntSetting("mo2_floor") ?? 0;
                var age = double.TryParse(o.GetValueOrDefault("max-age"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) ? h : 24;
                var r = Mo2WriteGuard.Check(profileDir, lockFile, o.GetValueOrDefault("backups"), min, TimeSpan.FromHours(age),
                    Mo2WriteGuard.Running(), o.ContainsKey("mo2-may-run"));
                Console.Write(Mo2WriteGuard.Render(r).Replace("# MO2 write guard (checks only)\n\n", ""));
                return r.Safe ? 0 : 2;
            }
            default:
                return Fail("usage: concord deploy check DEPLOY.md [--root DIR] | deploy guard [--lock FILE] [--backups DIR] [--min-ticked N] [--max-age HOURS] [--profile-dir DIR] [--mo2-may-run]");
        }
    }
}
