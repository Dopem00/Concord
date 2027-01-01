using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.HouseCarl;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Map;

/// <summary>One key file of a mod, by content.</summary>
public sealed record LibFile(string Path, long Size, string Hash);

/// <summary>One fact about what surrounds a mod in a list - what the game really runs of it. Key:
///   file:&lt;path&gt;     one of its own key files is replaced by another layer (Hash = that copy's content; for a settings
///                     file only its KEY SET counts - saved values are settings, not behaviour)
///   needs:&lt;script&gt;  a script type its scripts use comes from another mod (Hash = present / missing, or the content
///                     when the provider is a mod this map hands off to)
///   record:&lt;formid&gt;  another plugin wins a record its plugins touch (Hash = winning plugin + its content)
///   plugin:&lt;name&gt; / archive:&lt;name&gt;  one of its plugins is not active, one of its archives is not loaded.
/// Merged = the winner is a merge / generated patch (built from the list, it carries the mod's changes forward).</summary>
public sealed record LibFact(string Key, string Hash, string Winner, string? Detail = null, bool Merged = false);

/// <summary>What one feature rests on: fact keys (file:, record:, needs:, mod:). Whole = no specific anchor was found,
/// so any change to the mod re-checks it.</summary>
public sealed record LibAnchors(List<string> Keys, bool Whole);

/// <summary>How to find a linked mod in another list: its Nexus id, its plugins.</summary>
public sealed record LibModRef(string? NexusId, List<string> Plugins);

/// <summary>A map library entry: a reviewed feature map with everything needed to decide, in another list, whether it
/// still describes what the game runs there.</summary>
public sealed class LibraryEntry
{
    public string Format { get; set; } = MapLibrary.Format;
    public string Mod { get; set; } = "";
    public string? NexusId { get; set; }
    public string? Version { get; set; }
    public string? InstallationFile { get; set; }
    public List<string> Plugins { get; set; } = [];
    /// <summary>Hash of every key file (path, size, content). Textures, meshes and sounds are not part of it: they cannot
    /// change what a feature map says.</summary>
    public string ContentId { get; set; } = "";
    public List<LibFile> Manifest { get; set; } = [];
    public int AssetFiles { get; set; }
    /// <summary>Hash of the environment facts.</summary>
    public string EnvironmentId { get; set; } = "";
    public List<LibFact> Environment { get; set; } = [];
    public Dictionary<string, LibAnchors> Anchors { get; set; } = [];
    /// <summary>The setting lines of the dossier the map was written from (a new version's new settings show against it).</summary>
    public List<string> Settings { get; set; } = [];
    /// <summary>Check warnings the map had where it was written (only new ones count when it is reused).</summary>
    public List<string> CheckWarnings { get; set; } = [];
    public Dictionary<string, LibModRef> Links { get; set; } = [];
    public FeatureMap Map { get; set; } = new();
    public string ExportedAt { get; set; } = "";
    public string ConcordVersion { get; set; } = "";
    public string? CatalogVersion { get; set; }
}

/// <summary>What the library says about one mod of this list.
/// Verdict: exact (same files, same surroundings, the map checks clean - stored as is) | partial (same files, something
/// around it differs - the features that rest on it are re-checked, the rest reused) | variant (another version or other
/// install options of the same mod - features whose files are unchanged are reused, the rest re-checked) | none.</summary>
public sealed record LibraryMatch(string Mod, string Fingerprint, string Verdict, string? Entry, string? From,
    List<string> Reused, Dictionary<string, List<string>> Recheck, List<string> Unattributed, List<string> Merged,
    List<string> Notes);

public static class MapLibrary
{
    /// <summary>/2: no saved values - settings files count by their key set in the manifest, config lines and evidence
    /// carry no values, logs and caches are left out (ChangeRules).</summary>
    public const string Format = "concord-map-library/2";

    private static readonly Regex ConfigValue = new(@"^(?<head>(?:- )?\[?[CX]\d+\]?:?\s.*?) = .*$", RegexOptions.CultureInvariant);

    /// <summary>A dossier line without the value a config file holds ("- [C3] fixes.movementSpeed = True" -> "... movementSpeed"):
    /// the installed file can carry the user's own values (a preset mod, a file the game rewrote).</summary>
    public static string NoValue(string line) => ConfigValue.Match(line) is { Success: true } m ? m.Groups["head"].Value : line;

    /// <summary>The mod's setting lines as an export carries them: config, menu-file and SkyrimNet lines without values
    /// (MCM lines show the mod's own defaults from its scripts and stay).</summary>
    public static List<string> SettingLines(MapContext ctx, string mod) =>
        Dossier.Index(ctx, mod).Values.Where(r => r.Control != null)
            .Select(r => r.Control!.Source is "config" or "menufile" or "skyrimnet" ? Regex.Replace(r.Text, @" = .*$", "") : r.Text).ToList();

    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> ConfigExts = new(Cmp) { ".ini", ".json", ".yaml", ".yml", ".toml" };
    private static readonly Regex Word = new(@"\b[A-Za-z_][A-Za-z0-9_]{3,}\b");
    private static readonly Regex FileToken = new(@"[A-Za-z0-9_\-]+(?:\.[A-Za-z0-9_\-]+)*\.(?:psc|pex|json|ini|ya?ml|toml|dll|txt|xml|prompt|seq|csv|lua|cfg)\b",
        RegexOptions.IgnoreCase);
    private static readonly Regex IdPrefix = new(@"^\[[A-Z]\d+\]\s*");
    private static readonly Regex FeatureWarning = new(@"^feature '([^']+)'");
    /// <summary>Plugins that merge other plugins' records by design (a merge / bashed / smashed patch).</summary>
    private static readonly Regex MergePlugin = new(@"(merge|merged|bashed|smash(ed)?)\b.*patch|patch.*\bmerge|leveled list merge|conflict resolution",
        RegexOptions.IgnoreCase);

    /// <summary>The user's library (shared by every profile of the MO2 instance) and the one shipped with Concord.</summary>
    public static string UserDir(Instance inst) => Path.Combine(inst.Path, "Concord", "library", "maps");

    public static string? ShippedDir()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "library", "maps");
        if (Directory.Exists(beside)) return beside;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "library", "maps")) && File.Exists(Path.Combine(d.FullName, "rules", "jobs.yaml")))
                return Path.Combine(d.FullName, "library", "maps");
        return null;
    }

    public static List<(LibraryEntry Entry, string File)> Load(IEnumerable<string?> dirs, RunLog log)
    {
        var list = new List<(LibraryEntry, string)>();
        foreach (var dir in dirs.OfType<string>().Distinct(Cmp))
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
                try
                {
                    if (Json.Read<LibraryEntry>(f) is { Format: Format } e) list.Add((e, f));
                    else log.Warn($"library: {f} is not a {Format} entry");
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException) { log.Warn($"library: unreadable {f}: {ex.Message}"); }
        }
        return list;
    }

    // ---------------------------------------------------------------- what the mod is, what surrounds it

    /// <summary>The mod's key files by content (loose files as MO2 shows them: hidden ones are left out) and its content id.</summary>
    public static (string Id, List<LibFile> Files, int Assets) Manifest(MapContext ctx, string mod, HashCache cache)
    {
        var dir = ctx.Data.LayerDirs.GetValueOrDefault(mod) ?? Path.Combine(ctx.Profile.Instance.ModsDir, mod);
        var files = new List<LibFile>();
        var assets = 0;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (var full in Directory.EnumerateFiles(dir, "*", opts))
        {
            var rel = Paths.Norm(Path.GetRelativePath(dir, full));
            if (rel == "meta.ini" || rel.EndsWith(".mohidden")) continue;
            if (!Hashing.IsKeyFile(full)) { assets++; continue; }
            // logs, caches, files a patcher regenerates: not the mod; a settings file: its key set, never its values
            var kind = Work.ChangeRules.Kind(rel);
            if (kind is "noise" or "generated") continue;
            if (kind == "settings")
            {
                var keys = ctx.Catalogs.GetValueOrDefault(mod)?.Configs.FirstOrDefault(c => c.Path.Equals(rel, StringComparison.OrdinalIgnoreCase))?.Keys;
                files.Add(new LibFile(rel, 0, "keys:" + Hashing.Lines((keys ?? []).Select(k => k.Key).Order(StringComparer.Ordinal))));
                continue;
            }
            var fi = new FileInfo(full);
            files.Add(new LibFile(rel, fi.Length, cache.Get(full, fi.Length, fi.LastWriteTimeUtc.Ticks)));
        }
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return (Hashing.Lines(files.Select(f => $"{f.Path}|{f.Size}|{f.Hash}")), files, assets);
    }

    /// <summary>Every fact about what surrounds the mod here. linked = mods its map hands off to (their scripts count by
    /// content, other providers only by presence). Records need houseCARL; without it they are left out and the result
    /// says so.</summary>
    public static (List<LibFact> Facts, List<string> Notes) Environment(MapContext ctx, string mod, HashCache cache,
        HouseCarlClient? hc, ISet<string> linked, string workDir)
    {
        var facts = new List<LibFact>();
        var notes = new List<string>();
        var archives = new Dictionary<string, Bsa>(Cmp);
        string Content(Provider p)
        {
            if (p.Loose)
            {
                var fi = new FileInfo(p.FullPath);
                return fi.Exists ? cache.Get(p.FullPath, fi.Length, fi.LastWriteTimeUtc.Ticks) : "missing";
            }
            try
            {
                if (!archives.TryGetValue(p.FullPath, out var bsa)) archives[p.FullPath] = bsa = Bsa.Open(p.FullPath);
                return bsa.Find(p.Archive!) is { } entry ? Convert.ToHexStringLower(SHA256.HashData(bsa.Read(entry)))[..32] : "missing";
            }
            catch (Exception e) when (e is IOException or InvalidDataException) { return "unreadable:" + Path.GetFileName(p.FullPath); }
        }
        string? KeySet(Provider p)
        {
            if (!p.Loose || !ConfigExts.Contains(Path.GetExtension(p.FullPath))) return null;
            try { return "keys:" + Hashing.Lines(ConfigExtractor.Keys(Path.GetExtension(p.FullPath), File.ReadAllText(SkyrimNet.SnFiles.Openable(p.FullPath))).Select(k => k.Key).Order(StringComparer.Ordinal)); }
            catch (IOException) { return null; }
        }

        // 1. its own key files that another layer replaces
        foreach (var (rel, _, wins) in ctx.FilesByMod.GetValueOrDefault(mod) ?? [])
        {
            if (wins || !Hashing.IsKeyFile(rel) || SkyrimNet.SnFiles.IsClosed(rel)) continue;
            var provs = ctx.Data.Files[rel];
            var w = provs[^1];
            if (w.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase)) continue; // its loose copy beats its own archive
            var mine = provs.Last(p => p.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase));
            if (KeySet(w) is { } wk && KeySet(mine) is { } mk)
            {
                if (wk == mk) continue; // same settings, other values: a settings save, not a change of behaviour
                facts.Add(new LibFact("file:" + rel, wk, w.Layer, "settings file with other keys"));
                continue;
            }
            var hw = Content(w);
            if (hw == Content(mine)) continue; // an identical copy
            facts.Add(new LibFact("file:" + rel, hw, w.Layer));
        }

        // 2. script types its scripts use that other mods provide (the game's own scripts are always there)
        var ownScripts = OwnScripts(ctx, mod);
        foreach (var t in ownScripts.Values.SelectMany(s => s.Needs.Append(s.Parent ?? "")).Where(t => t.Length > 0 && !ownScripts.ContainsKey(t))
                     .Distinct(Cmp).Order(Cmp))
        {
            var w = ctx.Data.Winner($"scripts/{t}.pex");
            if (w?.Layer == VirtualData.GameLayer) continue;
            var hash = w == null ? "missing" : linked.Contains(w.Layer) ? Content(w) : "present";
            facts.Add(new LibFact("needs:" + t.ToLowerInvariant(), hash, w?.Layer ?? "-"));
        }

        // 3. its plugins and archives
        var plugins = ctx.Plugins.Where(p => p.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var p in plugins.Where(p => !p.Active)) facts.Add(new LibFact("plugin:" + p.Name.ToLowerInvariant(), "inactive", mod));
        foreach (var a in ctx.Inventory.ModsByName.GetValueOrDefault(mod)?.Archives ?? [])
            if (!ctx.Data.LoadedArchives.Any(l => l.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(l.Path).Equals(a, StringComparison.OrdinalIgnoreCase)))
                facts.Add(new LibFact("archive:" + a.ToLowerInvariant(), "not loaded", mod));

        // 4. records its plugins touch that another plugin wins (houseCARL reads the live load order)
        var active = plugins.Where(p => p.Active).Select(p => p.Name).ToList();
        if (active.Count > 0 && hc == null) notes.Add("record overrides not checked (houseCARL not available)");
        else if (active.Count > 0)
        {
            Directory.CreateDirectory(workDir);
            var file = Path.Combine(workDir, $"lib_records_{Guid.NewGuid():N}.jsonl");
            hc!.CallTool("housecarl_records", new JsonObject
            {
                ["plugins"] = new JsonObject { ["names"] = new JsonArray(active.Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()) },
                ["conflicts_only"] = true,
                ["to_file"] = file,
            }, TimeSpan.FromMinutes(10));
            var own = active.ToHashSet(Cmp);
            var first = true;
            foreach (var line in File.ReadLines(file))
            {
                if (JsonNode.Parse(line) is not JsonObject row) continue;
                if (first)
                {
                    first = false;
                    if (row["row_count"]?.ToString() != row["total"]?.ToString()) notes.Add($"record scan incomplete ({row["row_count"]} of {row["total"]} rows)");
                    continue;
                }
                var winner = row["winner"]?.GetValue<string>() ?? "";
                if (winner.Length == 0 || own.Contains(winner)) continue;
                var merged = IsMerge(ctx, winner);
                var hash = merged ? "merged:" + winner.ToLowerInvariant() : winner.ToLowerInvariant() + "|" + PluginHash(ctx, cache, winner);
                facts.Add(new LibFact("record:" + (row["formid"]?.GetValue<string>() ?? "").ToLowerInvariant(), hash, winner,
                    $"{row["type"]} {row["editorid"]}", merged));
            }
            try { File.Delete(file); } catch (IOException) { }
        }
        return (facts, notes);
    }

    private static string PluginHash(MapContext ctx, HashCache cache, string plugin)
    {
        var w = ctx.Data.Winner(plugin);
        if (w is not { Loose: true }) return "missing";
        var fi = new FileInfo(w.FullPath);
        return cache.Get(w.FullPath, fi.Length, fi.LastWriteTimeUtc.Ticks);
    }

    /// <summary>A merge / bashed / generated patch, or a plugin in overwrite (tool output).</summary>
    private static bool IsMerge(MapContext ctx, string plugin)
    {
        if (MergePlugin.IsMatch(Path.GetFileNameWithoutExtension(plugin))) return true;
        var layer = ctx.ModOfPlugin.GetValueOrDefault(plugin);
        if (layer == null) return false;
        if (layer == VirtualData.OverwriteLayer || MergePlugin.IsMatch(layer)) return true;
        return ModProfiler.Profile(ctx, layer).Kinds.Contains("generated");
    }

    /// <summary>The mod's own scripts (every .pex it ships, winning or not) with what they use.</summary>
    private static Dictionary<string, (List<string> Needs, string? Parent)> OwnScripts(MapContext ctx, string mod)
    {
        var summaries = ctx.SummaryByName;
        var result = new Dictionary<string, (List<string>, string?)>(Cmp);
        foreach (var (rel, _, _) in ctx.FilesByMod.GetValueOrDefault(mod) ?? [])
        {
            if (!rel.StartsWith("scripts/") || !rel.EndsWith(".pex") || rel.Count(c => c == '/') != 1) continue;
            var name = rel[8..^4];
            // the summary describes the WINNING copy; for a replaced script read the mod's own copy
            if (summaries.TryGetValue(name, out var s) && s.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase)) result[name] = (s.Needs, s.Parent);
            else if (ReadOwn(ctx, mod, rel) is { } pex) result[name] = (pex.Needs.ToList(), pex.Parent);
            else result[name] = ([], null);
        }
        return result;
    }

    private static PexScript? ReadOwn(MapContext ctx, string mod, string rel)
    {
        var p = ctx.Data.Files[rel].LastOrDefault(x => x.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase));
        if (p == null) return null;
        try
        {
            if (p.Loose) return Pex.Parse(File.ReadAllBytes(p.FullPath));
            var bsa = Bsa.Open(p.FullPath);
            return bsa.Find(p.Archive!) is { } e ? Pex.Parse(bsa.Read(e)) : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { return null; }
    }

    // ---------------------------------------------------------------- what each feature rests on

    /// <summary>Per feature: the files, records and foreign scripts it rests on - the scripts its text, controls and entry
    /// points name, everything those scripts use inside the mod (transitively), the records they are attached to, the
    /// config files its controls name. Deterministic; a feature with no anchor at all is re-checked on any change.</summary>
    public static Dictionary<string, LibAnchors> Anchors(MapContext ctx, string mod, FeatureMap map)
    {
        var own = OwnScripts(ctx, mod);
        var keyFiles = (ctx.FilesByMod.GetValueOrDefault(mod) ?? []).Select(f => f.Rel).Where(Hashing.IsKeyFile).ToHashSet(Cmp);
        var byBase = keyFiles.GroupBy(f => Path.GetFileName(f), Cmp).ToDictionary(g => g.Key, g => g.ToList(), Cmp);
        var plugins = ctx.Plugins.Where(p => p.Layer.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name).ToHashSet(Cmp);
        bool Mine(string formId) => formId.Split(':') is [_, var p] && plugins.Contains(p);
        var quests = ctx.Quests.Where(q => plugins.Contains(q.Plugin) || Mine(q.FormId)).ToList();
        var attach = ctx.Attachments.Where(a => plugins.Contains(a.Plugin) || Mine(a.FormId)).ToList();
        var recordsOf = new Dictionary<string, HashSet<string>>(Cmp);
        void AddRec(string? script, string formId)
        {
            if (string.IsNullOrEmpty(script)) return;
            if (!recordsOf.TryGetValue(script, out var set)) recordsOf[script] = set = new(Cmp);
            set.Add(formId.ToLowerInvariant());
        }
        foreach (var a in attach) AddRec(a.Script, a.FormId);
        foreach (var q in quests) { foreach (var s in q.Scripts) AddRec(s, q.FormId); AddRec(q.FragmentScript, q.FormId); }
        var byEditor = attach.Where(a => a.EditorId != null).Select(a => (Id: a.EditorId!, a.FormId))
            .Concat(quests.Where(q => q.EditorId != null).Select(q => (Id: q.EditorId!, q.FormId)))
            .GroupBy(x => x.Id, Cmp).ToDictionary(g => g.Key, g => g.Select(x => x.FormId.ToLowerInvariant()).ToHashSet(Cmp), Cmp);
        var questByEditor = quests.Where(q => q.EditorId != null).GroupBy(q => q.EditorId!, Cmp).ToDictionary(g => g.Key, g => g.First(), Cmp);
        var menus = ctx.Catalogs.GetValueOrDefault(mod)?.McmMenus ?? [];
        var summaries = ctx.SummaryByName;
        bool Same(string? a, string? b) => a != null && b != null && string.Equals(ctx.Tr(a).Trim(), ctx.Tr(b).Trim(), StringComparison.OrdinalIgnoreCase);

        var result = new Dictionary<string, LibAnchors>(Cmp);
        foreach (var f in map.Features)
        {
            var controls = f.Controls.Concat(f.Triggers.SelectMany(t => t.Controls)).ToList();
            var text = string.Join("\n", new[] { f.Name, f.What, f.Notes ?? "" }.Concat(f.Evidence).Concat(f.Triggers.Select(t => t.Detail))
                .Concat(f.EntryPoints.SelectMany(e => new[] { e.Target, e.Value ?? "", e.Detail ?? "" }))
                .Concat(controls.SelectMany(c => new[] { c.Menu, c.File, c.Key, c.Target, c.Detail }).OfType<string>()));
            var seeds = new HashSet<string>(Cmp);
            var files = new HashSet<string>(Cmp);
            var recs = new HashSet<string>(Cmp);
            var keys = new HashSet<string>(Cmp);
            foreach (Match m in Word.Matches(text))
            {
                if (own.ContainsKey(m.Value)) seeds.Add(m.Value);
                if (byEditor.TryGetValue(m.Value, out var ids)) recs.UnionWith(ids);
            }
            foreach (Match m in FileToken.Matches(text))
            {
                if (byBase.TryGetValue(m.Value, out var l)) files.UnionWith(l);
                if (own.ContainsKey(Path.GetFileNameWithoutExtension(m.Value))) seeds.Add(Path.GetFileNameWithoutExtension(m.Value));
            }
            foreach (var c in controls)
            {
                if (c.Source == "mcm")
                {
                    var menu = menus.FirstOrDefault(x => Same(x.Name, c.Menu) || Same(x.Script, c.Menu) || Same(x.DisplayName, c.Menu));
                    if (menu?.Script is { } ms && own.ContainsKey(ms)) seeds.Add(ms);
                    if (menu?.Source == "mcmhelper") files.UnionWith(keyFiles.Where(k => k.StartsWith($"mcm/config/{(menu.Folder ?? menu.Name).ToLowerInvariant()}/")));
                    if (menu == null && c.Menu != null &&
                        ctx.Catalogs.FirstOrDefault(kv => kv.Value.McmMenus.Any(x => Same(x.Name, c.Menu) || Same(x.Script, c.Menu) || Same(x.DisplayName, c.Menu))).Key is { } owner)
                        keys.Add("mod:" + owner); // a setting another mod's menu shows for this mod
                }
                else if (c.Source == "config" && c.File != null && keyFiles.Contains(Paths.Norm(c.File))) files.Add(Paths.Norm(c.File));
            }
            foreach (var e in f.EntryPoints)
                switch (e.Kind)
                {
                    case "function" when e.Target.Contains('.'):
                        if (own.ContainsKey(e.Target[..e.Target.IndexOf('.')])) seeds.Add(e.Target[..e.Target.IndexOf('.')]);
                        break;
                    case "quest_stage" when questByEditor.TryGetValue(e.Target, out var q):
                        recs.Add(q.FormId.ToLowerInvariant());
                        foreach (var s in q.Scripts.Append(q.FragmentScript ?? "").Where(own.ContainsKey)) seeds.Add(s);
                        break;
                    case "mod_event":
                        foreach (var s in own.Keys.Where(s => summaries.TryGetValue(s, out var sum) &&
                                                              (sum.Sends.Contains(e.Target, Cmp) || sum.Listens.Contains(e.Target, Cmp))))
                            seeds.Add(s);
                        break;
                }
            // everything the named scripts use inside the mod
            var closure = new HashSet<string>(Cmp);
            var stack = new Stack<string>(seeds);
            while (stack.Count > 0)
            {
                var s = stack.Pop();
                if (!closure.Add(s)) continue;
                var (needs, parent) = own[s];
                foreach (var t in needs.Append(parent ?? ""))
                {
                    if (t.Length == 0) continue;
                    if (own.ContainsKey(t)) stack.Push(t);
                    else if (ctx.Data.Winner($"scripts/{t}.pex")?.Layer != VirtualData.GameLayer) keys.Add("needs:" + t.ToLowerInvariant());
                }
            }
            foreach (var s in closure)
            {
                foreach (var path in new[] { $"scripts/{s}.pex", $"scripts/source/{s}.psc", $"source/scripts/{s}.psc" })
                    if (keyFiles.Contains(path.ToLowerInvariant())) files.Add(path.ToLowerInvariant());
                if (recordsOf.TryGetValue(s, out var r)) recs.UnionWith(r);
            }
            foreach (var h in map.Handoffs) keys.Add("mod:" + h.Mod);
            keys.UnionWith(files.Select(x => "file:" + x));
            keys.UnionWith(recs.Select(x => "record:" + x));
            result[f.Id] = new LibAnchors(keys.Order(StringComparer.Ordinal).ToList(), files.Count == 0 && recs.Count == 0 && seeds.Count == 0);
        }
        return result;
    }

    // ---------------------------------------------------------------- export

    /// <summary>A library entry for a stored map of this list.</summary>
    public static (LibraryEntry Entry, List<string> Notes) Export(MapContext ctx, FeatureMap map, HashCache cache, HouseCarlClient? hc,
        IReadOnlyList<JobRule> jobs, string workDir)
    {
        var mod = map.Mod;
        var rec = ctx.Inventory.ModsByName[mod];
        var (id, files, assets) = Manifest(ctx, mod, cache);
        var linked = Linked(ctx, map);
        var (facts, notes) = Environment(ctx, mod, cache, hc, linked, workDir);
        var copy = Clone(map);
        copy.Fingerprint = null;
        // this list's own: its basis and where the map was carried from; evidence without config values
        copy.Basis = null;
        copy.CarriedFrom = null;
        foreach (var f in copy.Features) f.Evidence = f.Evidence.Select(NoValue).ToList();
        var entry = new LibraryEntry
        {
            Mod = mod, NexusId = rec.NexusId, Version = rec.Version, InstallationFile = rec.InstallationFile, Plugins = rec.Plugins,
            ContentId = id, Manifest = files, AssetFiles = assets, Environment = facts,
            EnvironmentId = Hashing.Lines(facts.Select(f => f.Key + "|" + f.Hash).Order(StringComparer.Ordinal)),
            Anchors = Anchors(ctx, mod, map),
            Settings = SettingLines(ctx, mod),
            CheckWarnings = FeatureMaps.Check(ctx, map, jobs).Warnings.Where(w => FeatureWarning.IsMatch(w)).ToList(),
            Links = linked.Concat(copy.Handoffs.Select(h => h.Mod)).Distinct(Cmp).Where(ctx.Inventory.ModsByName.ContainsKey)
                .ToDictionary(m => m, m => new LibModRef(ctx.Inventory.ModsByName[m].NexusId, ctx.Inventory.ModsByName[m].Plugins), Cmp),
            Map = copy, ExportedAt = DateTime.Now.ToString("s"), ConcordVersion = FeatureMaps.Version,
            CatalogVersion = ctx.Catalogs.GetValueOrDefault(mod)?.ConcordVersion,
        };
        return (entry, notes);
    }

    public static string EntryFile(string dir, LibraryEntry e) =>
        Path.Combine(dir, Slug(e.Mod), $"{e.ContentId[..16]}-{e.EnvironmentId[..8]}.json");

    private static string Slug(string s) => Regex.Replace(s, @"[^A-Za-z0-9 ._()\-]", "_").Trim();

    /// <summary>Mods whose scripts this map's features use by content: the mods it hands off to and the mods whose menus
    /// carry its settings.</summary>
    private static HashSet<string> Linked(MapContext ctx, FeatureMap map)
    {
        var set = map.Handoffs.Select(h => h.Mod).Where(ctx.Inventory.ModsByName.ContainsKey).ToHashSet(Cmp);
        foreach (var c in map.Features.SelectMany(f => f.Controls.Concat(f.Triggers.SelectMany(t => t.Controls))).Where(c => c.Source == "mcm" && c.Menu != null))
            foreach (var (m, cat) in ctx.Catalogs)
                if (!m.Equals(map.Mod, StringComparison.OrdinalIgnoreCase) &&
                    cat.McmMenus.Any(x => x.Name.Equals(c.Menu, StringComparison.OrdinalIgnoreCase) || (x.Script ?? "").Equals(c.Menu, StringComparison.OrdinalIgnoreCase)))
                    set.Add(m);
        return set;
    }

    private static FeatureMap Clone(FeatureMap m) =>
        System.Text.Json.JsonSerializer.Deserialize<FeatureMap>(System.Text.Json.JsonSerializer.Serialize(m, Json.Options), Json.Options)!;

    // ---------------------------------------------------------------- match

    /// <summary>The best library entry for one mod of this list and what it is worth here, with the map adapted to this list
    /// (mod names, dossier ids). Every patch, override and change is accounted for BEFORE anything is reused: the mod's own
    /// files by content, the files other mods replace, the records other plugins win, the scripts it uses from other
    /// mods, its plugins and archives; then the map is checked against this list's extraction.</summary>
    public static (LibraryMatch Match, FeatureMap? Map) Match(MapContext ctx, string mod, List<(LibraryEntry Entry, string File)> library,
        HashCache cache, HouseCarlClient? hc, IReadOnlyList<JobRule> jobs, string workDir)
    {
        var rec = ctx.Inventory.ModsByName[mod];
        var none = new LibraryMatch(mod, rec.EffectiveFingerprint, "none", null, null, [], [], [], [], []);
        var (id, files, _) = Manifest(ctx, mod, cache);
        var same = library.Where(x => x.Entry.ContentId == id).ToList();
        var related = same.Count > 0 ? [] : library.Where(x =>
            x.Entry.NexusId != null && x.Entry.NexusId == rec.NexusId ||
            x.Entry.Plugins.Count > 0 && x.Entry.Plugins.Intersect(rec.Plugins, Cmp).Any() ||
            Overlap(x.Entry.Manifest, files) >= 0.5).ToList();
        if (same.Count == 0 && related.Count == 0) return (none, null);

        var notes = new List<string>();
        // which candidate: same content first; among those the one whose surroundings differ least; for a variant the
        // most files in common, the same version first
        (LibraryEntry Entry, string File) pick;
        List<LibFact> local;
        if (same.Count > 0)
        {
            var linkedAll = same.SelectMany(x => x.Entry.Links.Keys).Select(n => Resolve(ctx, same[0].Entry, n) ?? n).ToHashSet(Cmp);
            (local, var envNotes) = Environment(ctx, mod, cache, hc, linkedAll, workDir);
            notes.AddRange(envNotes);
            var localKeys = local.ToDictionary(f => f.Key, f => f.Hash, Cmp);
            pick = same.OrderBy(x => Diff(x.Entry.Environment, local).Count).ThenByDescending(x => x.Entry.ExportedAt, StringComparer.Ordinal).First();
        }
        else
        {
            pick = related.OrderByDescending(x => x.Entry.Version == rec.Version).ThenByDescending(x => Overlap(x.Entry.Manifest, files))
                .ThenByDescending(x => x.Entry.ExportedAt, StringComparer.Ordinal).First();
            var linked = pick.Entry.Links.Keys.Select(n => Resolve(ctx, pick.Entry, n) ?? n).ToHashSet(Cmp);
            (local, var envNotes) = Environment(ctx, mod, cache, hc, linked, workDir);
            notes.AddRange(envNotes);
        }
        var e = pick.Entry;
        var (map, adaptNotes) = Adapt(ctx, e, mod);
        notes.AddRange(adaptNotes);

        // what differs: the mod's own files (a variant), then its surroundings
        var touched = new Dictionary<string, string>(Cmp); // fact key -> what changed
        var merged = new List<string>();
        if (e.ContentId != id)
        {
            var theirs = e.Manifest.ToDictionary(f => f.Path, f => f.Hash, Cmp);
            var mine = files.ToDictionary(f => f.Path, f => f.Hash, Cmp);
            foreach (var (p, h) in mine)
                if (!theirs.TryGetValue(p, out var th)) touched["file:" + p] = "new file in this version";
                else if (th != h) touched["file:" + p] = "file changed in this version";
            foreach (var p in theirs.Keys.Where(p => !mine.ContainsKey(p))) touched["file:" + p] = "file not in this version";
            notes.Add($"library map is for {(e.Version != rec.Version ? $"version {e.Version ?? "?"} (this list: {rec.Version ?? "?"})" : "other install options")}: " +
                      $"{touched.Count} key file(s) differ, {mine.Count - touched.Count(t => t.Value != "file not in this version")} the same");
            var oldSettings = e.Settings.ToHashSet();
            var newSettings = SettingLines(ctx, mod);
            foreach (var s in newSettings.Where(s => !oldSettings.Contains(s)).Take(40)) touched["setting:" + s] = "setting new or changed in this version";
        }
        foreach (var (key, before, after, merge) in Diff(e.Environment, local))
        {
            if (touched.ContainsKey(key)) continue;
            var what = $"{key}: {Describe(before)} -> {Describe(after)}";
            if (merge) merged.Add(what);
            else touched[key] = what;
        }

        // the features that rest on what differs
        var recheck = new Dictionary<string, List<string>>(Cmp);
        void Flag(string feature, string why)
        {
            if (!recheck.TryGetValue(feature, out var l)) recheck[feature] = l = [];
            if (!l.Contains(why)) l.Add(why);
        }
        var wholeMod = touched.Keys.Where(k => k.StartsWith("plugin:") || k.StartsWith("archive:")).ToList();
        var attributed = new HashSet<string>(Cmp);
        foreach (var f in map.Features)
        {
            var anchors = e.Anchors.GetValueOrDefault(f.Id);
            if (anchors == null || anchors.Whole)
            {
                if (touched.Count > 0) Flag(f.Id, "no specific anchor in the library entry - any change re-checks it");
                continue;
            }
            foreach (var k in anchors.Keys.Where(touched.ContainsKey)) { Flag(f.Id, touched[k]); attributed.Add(k); }
            // a merged record the feature itself rests on is re-checked too: the merge decides which fields survive
            foreach (var m in merged.Where(m => anchors.Keys.Contains(m[..m.IndexOf(": ", StringComparison.Ordinal)], Cmp)))
                Flag(f.Id, "merged by a patch: " + m);
            foreach (var k in wholeMod) { Flag(f.Id, touched[k]); attributed.Add(k); }
        }
        var unattributed = touched.Where(kv => !attributed.Contains(kv.Key) && !kv.Key.StartsWith("mod:")).Select(kv => kv.Value.StartsWith(kv.Key) ? kv.Value : $"{kv.Key}: {kv.Value}").ToList();

        // the adapted map against this list's extraction: new warnings re-check their feature
        var check = FeatureMaps.Check(ctx, map, jobs);
        var known = e.CheckWarnings.ToHashSet();
        foreach (var w in check.Warnings.Where(w => !known.Contains(w)))
            if (FeatureWarning.Match(w) is { Success: true } fm) Flag(fm.Groups[1].Value, "check: " + w);
            else notes.Add("check: " + w);
        foreach (var err in check.Errors) notes.Add("check ERROR: " + err);

        var verdict = e.ContentId != id ? "variant"
            : touched.Count == 0 && recheck.Count == 0 && check.Errors.Count == 0 && !notes.Any(n => n.StartsWith("record overrides not checked") || n.StartsWith("record scan incomplete")) ? "exact"
            : "partial";
        var reused = map.Features.Select(f => f.Id).Where(fid => !recheck.ContainsKey(fid)).ToList();
        return (new LibraryMatch(mod, rec.EffectiveFingerprint, verdict, pick.File, $"{e.Mod} {e.Version} ({e.Map.MappedBy}, exported {e.ExportedAt})",
            reused, recheck, unattributed, merged, notes), map);
    }

    private static string Describe(string? hash) => hash switch
    {
        null => "none",
        "present" or "missing" or "inactive" or "not loaded" => hash,
        _ when hash.StartsWith("keys:") => "settings keys " + hash[5..13],
        _ when hash.StartsWith("merged:") => "merged by " + hash[7..],
        _ when hash.Contains('|') => hash[..hash.IndexOf('|')] + " " + hash[(hash.IndexOf('|') + 1)..][..Math.Min(8, hash.Length - hash.IndexOf('|') - 1)],
        _ => "content " + hash[..Math.Min(8, hash.Length)],
    };

    /// <summary>Facts that differ: (key, library's hash, this list's hash, both sides are merges or absent).</summary>
    private static List<(string Key, string? Before, string? After, bool Merged)> Diff(List<LibFact> before, List<LibFact> after)
    {
        var b = before.GroupBy(f => f.Key, Cmp).ToDictionary(g => g.Key, g => g.First(), Cmp);
        var a = after.GroupBy(f => f.Key, Cmp).ToDictionary(g => g.Key, g => g.First(), Cmp);
        var result = new List<(string, string?, string?, bool)>();
        foreach (var k in b.Keys.Union(a.Keys, Cmp).Order(StringComparer.Ordinal))
        {
            var fb = b.GetValueOrDefault(k);
            var fa = a.GetValueOrDefault(k);
            if (fb != null && fa != null && fb.Hash == fa.Hash) continue;
            result.Add((k, fb?.Hash, fa?.Hash, (fb == null || fb.Merged) && (fa == null || fa.Merged)));
        }
        return result;
    }

    private static double Overlap(List<LibFile> a, List<LibFile> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        var pa = a.Select(f => f.Path).ToHashSet(Cmp);
        return (double)b.Count(f => pa.Contains(f.Path)) / Math.Max(a.Count, b.Count);
    }

    /// <summary>A mod the library entry names, in this list: the same name; else the one mod with its Nexus id; else the
    /// mod the game reads its plugin from (a patch often ships the plugin under the same file name, so the WINNING copy
    /// decides, not the first mod that has the file).</summary>
    private static string? Resolve(MapContext ctx, LibraryEntry e, string name)
    {
        var mods = ctx.Inventory.ModsByName;
        if (mods.ContainsKey(name)) return mods.Keys.First(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (!e.Links.TryGetValue(name, out var r)) return null;
        if (r.NexusId is { Length: > 0 } nid && nid != "0" && mods.Values.Where(m => m.NexusId == nid).ToList() is [var one]) return one.Name;
        foreach (var p in r.Plugins)
            if (ctx.ModOfPlugin.GetValueOrDefault(p) is { } layer && mods.ContainsKey(layer)) return layer;
        return null;
    }

    /// <summary>The library map as this list sees it: this list's mod names, this dossier's ids on controls and evidence.</summary>
    private static (FeatureMap Map, List<string> Notes) Adapt(MapContext ctx, LibraryEntry e, string mod)
    {
        var notes = new List<string>();
        var map = Clone(e.Map);
        map.Mod = mod;
        map.Fingerprint = null;
        map.MappedBy = e.Map.MappedBy.StartsWith("library") ? e.Map.MappedBy : $"library ({e.Map.MappedBy})";
        foreach (var h in map.Handoffs)
        {
            var local = Resolve(ctx, e, h.Mod);
            if (local == null) notes.Add($"hand-off {h.Direction} '{h.Mod}': that mod is not in this list");
            else if (!local.Equals(h.Mod, StringComparison.Ordinal)) { notes.Add($"hand-off mod '{h.Mod}' is '{local}' in this list"); h.Mod = local; }
        }
        var index = Dossier.Index(ctx, mod);
        var controlLines = index.Values.Where(r => r.Control != null).ToList();
        static bool SameControl(ControlRef a, ControlRef b) =>
            a.Source == b.Source && Eq(a.Menu, b.Menu) && Eq(a.Page, b.Page) && Eq(a.Section, b.Section) && Eq(a.Option, b.Option) &&
            Eq(a.File, b.File) && Eq(a.Key, b.Key) && Eq(a.Target, b.Target);
        static bool Eq(string? x, string? y) => string.Equals(x?.Trim() ?? "", y?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);
        foreach (var f in map.Features)
        {
            foreach (var c in f.Controls.Concat(f.Triggers.SelectMany(t => t.Controls)))
                c.Ref = controlLines.FirstOrDefault(r => SameControl(r.Control!, c))?.Id;
            for (var i = 0; i < f.Evidence.Count; i++)
            {
                var text = IdPrefix.Replace(f.Evidence[i], "");
                if (text.Length == f.Evidence[i].Length) continue; // free text: kept as written
                var stem = text.EndsWith('…') ? text[..^1] : text;
                var hit = index.Values.FirstOrDefault(r => r.Text == text || text.EndsWith('…') && r.Text.StartsWith(stem, StringComparison.Ordinal));
                f.Evidence[i] = hit != null ? $"[{hit.Id}] {text}" : text;
            }
        }
        return (map, notes);
    }

    // ---------------------------------------------------------------- the re-check brief

    /// <summary>What a drafter needs to re-check a partial or variant match: which features to re-check and why, what
    /// changed that no feature rests on, and what the merge patches carry.</summary>
    public static string Brief(LibraryMatch m)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# Library re-check: {m.Mod}");
        sb.AppendLine($"verdict: {m.Verdict} | from: {m.From}");
        sb.AppendLine();
        sb.AppendLine("The library map is staged next to this file (<mod>.json, already adapted to this list). Re-check ONLY the features");
        sb.AppendLine("below against this list's dossier and files; keep every other feature as it is (it was reviewed and nothing it");
        sb.AppendLine("rests on differs here). Then write the result to staging\\maps\\<mod>.json and check it; the reviewer stores it.");
        sb.AppendLine();
        sb.AppendLine($"## Re-check ({m.Recheck.Count} of {m.Recheck.Count + m.Reused.Count} features)");
        foreach (var (f, why) in m.Recheck.OrderBy(kv => kv.Key, Cmp))
        {
            sb.AppendLine($"- {f}");
            foreach (var w in why.Take(12)) sb.AppendLine($"  - {w}");
            if (why.Count > 12) sb.AppendLine($"  - ... {why.Count - 12} more");
        }
        sb.AppendLine();
        sb.AppendLine($"## Changes no feature rests on ({m.Unattributed.Count}) - do they add or change behaviour? A new feature goes in.");
        foreach (var u in m.Unattributed.Take(80)) sb.AppendLine($"- {u}");
        if (m.Unattributed.Count > 80) sb.AppendLine($"- ... {m.Unattributed.Count - 80} more");
        if (m.Merged.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"## Records a merge / generated patch wins ({m.Merged.Count}) - built from the list, they carry this mod's changes forward;");
            sb.AppendLine("re-check only if a feature above rests on one.");
            foreach (var x in m.Merged.Take(30)) sb.AppendLine($"- {x}");
            if (m.Merged.Count > 30) sb.AppendLine($"- ... {m.Merged.Count - 30} more");
        }
        if (m.Notes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Notes");
            foreach (var n in m.Notes) sb.AppendLine($"- {n}");
        }
        return sb.ToString();
    }

    public static string Render(List<LibraryMatch> matches, int libraryEntries)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# Map library match");
        sb.AppendLine();
        sb.AppendLine($"Library entries read: {libraryEntries}. Mods checked: {matches.Count}.");
        foreach (var g in matches.GroupBy(m => m.Verdict).OrderBy(g => Array.IndexOf(new[] { "exact", "partial", "variant", "none" }, g.Key)))
            sb.AppendLine($"- {g.Key}: {g.Count()}");
        sb.AppendLine();
        sb.AppendLine("exact = same files, same surroundings, checks clean: stored as is. partial = same files, something around it differs:");
        sb.AppendLine("only the features resting on it are re-checked. variant = another version / other install options: features whose files");
        sb.AppendLine("are unchanged are reused. none = mapped from scratch.");
        foreach (var m in matches.Where(m => m.Verdict != "none").OrderBy(m => m.Verdict).ThenBy(m => m.Mod, Cmp))
        {
            sb.AppendLine();
            sb.AppendLine($"## {m.Mod} - {m.Verdict}");
            sb.AppendLine($"from: {m.From}");
            sb.AppendLine($"reused {m.Reused.Count} feature(s), re-check {m.Recheck.Count}");
            foreach (var (f, why) in m.Recheck.OrderBy(kv => kv.Key, Cmp).Take(25))
                sb.AppendLine($"- re-check {f}: {string.Join("; ", why.Take(3))}{(why.Count > 3 ? $" (+{why.Count - 3})" : "")}");
            if (m.Unattributed.Count > 0) sb.AppendLine($"changes no feature rests on: {m.Unattributed.Count} (e.g. {string.Join("; ", m.Unattributed.Take(3))})");
            if (m.Merged.Count > 0) sb.AppendLine($"records won by merge / generated patches: {m.Merged.Count}");
            foreach (var n in m.Notes.Take(8)) sb.AppendLine($"- {n}");
        }
        return sb.ToString();
    }
}
