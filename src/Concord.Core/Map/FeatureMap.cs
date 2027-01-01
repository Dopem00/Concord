using System.Text.Json.Serialization;
using Concord.Core.Util;

namespace Concord.Core.Map;

/// <summary>A mod's feature map (stage S3): what it does, for which jobs, how each feature is triggered and switched,
/// and where other mods or the AI can call it. Written by Claude from the dossier, checked and stored by the core,
/// cached per effective fingerprint (catalog\&lt;mod&gt;\&lt;fp&gt;.features.json).</summary>
public sealed class FeatureMap
{
    public string Mod { get; set; } = "";
    public string? Fingerprint { get; set; }
    /// <summary>What the map was built from (FeatureMaps.Basis): when only logs, caches, settings values or regenerated
    /// files change, the fingerprint moves but the basis does not, and the map is carried to the new fingerprint.</summary>
    public string? Basis { get; set; }
    /// <summary>The fingerprint the map was carried from (set when FeatureMaps.Carry moved it, unchanged).</summary>
    public string? CarriedFrom { get; set; }
    /// <summary>Naming-pass maps: the hash of the draft the answer was given for (FeatureDrafts.Hash). While the mod's
    /// draft hashes the same, the map is carried (FeatureDrafts.Carry).</summary>
    public string? DraftHash { get; set; }
    /// <summary>Naming-pass maps: the hash of the draft's groups by id, kind and title only (FeatureDrafts.Shape). Same
    /// shape, other members (a settings file that gained keys): code expands the stored answer again.</summary>
    public string? DraftShape { get; set; }
    /// <summary>Naming-pass maps: the model's answer as given (names, jobs and groups per feature) - what code expands
    /// again when the draft keeps its shape.</summary>
    public System.Text.Json.Nodes.JsonObject? Answer { get; set; }
    /// <summary>Naming-pass maps: the draft's groups as "id|kind|title" - so a renumbered draft (a group gone, the rest
    /// shifted) can be mapped back by kind and title.</summary>
    public List<string>? DraftGroups { get; set; }
    /// <summary>Naming-pass maps: the hash of the mod's own winning scripts when the map was named or last carried
    /// (FeatureDrafts.ScriptsHash). A draft says what a mod's settings and rolls are, not every line of its code.</summary>
    public string? ScriptsHash { get; set; }
    /// <summary>Why the map wants a look although code carried it (its scripts changed, its draft did not); cleared when
    /// the mod is named again.</summary>
    public string? Review { get; set; }
    public string? ConcordVersion { get; set; }
    /// <summary>One paragraph: what the mod is for, in plain words.</summary>
    public string Summary { get; set; } = "";
    /// <summary>content | framework | patch | utility | fix | ai-integration | assets | generated | config</summary>
    public string Role { get; set; } = "";
    public List<Feature> Features { get; set; } = [];
    /// <summary>Where this mod hands the player (or an NPC) to another mod, or receives them.</summary>
    public List<Handoff> Handoffs { get; set; } = [];
    /// <summary>What the dossier could not answer (a decompile, the mod page, an in-game test would).</summary>
    public List<string> Questions { get; set; } = [];
    /// <summary>"auto" for maps the core wrote from the profile; otherwise who wrote it (model / person).</summary>
    public string MappedBy { get; set; } = "";
    /// <summary>FeatureMaps.RefsVersion when its dossier references were last refreshed.</summary>
    public string? RefsChecked { get; set; }
    public string? MappedAt { get; set; }
}

public sealed class Feature
{
    /// <summary>snake_case, unique within the mod; stays stable across re-maps so decisions can refer to it.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>What it does, concretely (numbers when the dossier has them).</summary>
    public string What { get; set; } = "";
    /// <summary>Job ids from rules\jobs.yaml (or workspace additions). "new:&lt;id&gt;" proposes a job the list lacks.</summary>
    public List<string> Jobs { get; set; } = [];
    /// <summary>Who it affects: player | npc | followers | both | world.</summary>
    public string Affects { get; set; } = "";
    public List<Trigger> Triggers { get; set; } = [];
    /// <summary>Settings that switch or tune it.</summary>
    public List<ControlRef> Controls { get; set; } = [];
    /// <summary>Ways to start or advance it from outside (bridges, the AI, other mods).</summary>
    public List<EntryPoint> EntryPoints { get; set; } = [];
    /// <summary>Does the AI (SkyrimNet) already know when this happens / its state? no | partial | yes, with how.</summary>
    public string AiVisible { get; set; } = "";
    /// <summary>mechanic (changes game state) or chatter (only text / voice / comments).</summary>
    public string Kind { get; set; } = "";
    /// <summary>high | medium | low - how sure the map is, from what the dossier shows.</summary>
    public string Confidence { get; set; } = "";
    /// <summary>Dossier lines this feature is based on.</summary>
    public List<string> Evidence { get; set; } = [];
    public string? Notes { get; set; }
}

/// <summary>kind: random | timer | event | dialogue | hotkey | menu | ai | always | scripted.
/// For random triggers, Controls lists the settings that set the chance or switch the roll off - the "no feature left
/// behind" rule needs them: when the roll is switched off, a bridge must offer the feature to the AI.</summary>
public sealed class Trigger
{
    public string Kind { get; set; } = "";
    public string Detail { get; set; } = "";
    public List<ControlRef> Controls { get; set; } = [];
}

/// <summary>A setting. source: mcm (Menu = menu name or script; Option = its label as shown; Page / Section as the
/// dossier shows them "[Page > Section]" - needed when the label repeats in the menu; Section "" = no section, "*" =
/// every page / section with this label) | config (File + Key) |
/// global (Target = EditorID) | skyrimnet (File + Key) | menufile (File + Key: a JsonUtil file a menu writes and reads -
/// Export / Import) | other (Detail).</summary>
public sealed class ControlRef
{
    public string Source { get; set; } = "";
    public string? Menu { get; set; }
    public string? Page { get; set; }
    public string? Section { get; set; }
    public string? Option { get; set; }
    public string? File { get; set; }
    public string? Key { get; set; }
    public string? Target { get; set; }
    public string? Detail { get; set; }
    /// <summary>The dossier line this control was expanded from ("M12"), when the map cited it by id.</summary>
    public string? Ref { get; set; }
    public override string ToString() => Source switch
    {
        "mcm" => $"MCM {Menu}{(Page != null ? " > " + Page : "")}{(Section != null ? " > " + Section : "")}: {Option}",
        "config" or "skyrimnet" or "menufile" => $"{File}: {Key}",
        _ => $"{Source} {Target ?? Detail}",
    };
}

/// <summary>kind: quest_stage (Target = quest EditorID, Value = stage) | mod_event (Target = event name, Value = what
/// the event's arguments mean) | function (Target = Script.Function) | skyrimnet_action (Target = action name) |
/// dialogue (Target = quest / topic) | console (Value = command) | other.</summary>
public sealed class EntryPoint
{
    public string Kind { get; set; } = "";
    public string Target { get; set; } = "";
    public string? Value { get; set; }
    public string? Detail { get; set; }
}

public sealed class Handoff
{
    public string Direction { get; set; } = ""; // to | from
    public string Mod { get; set; } = "";
    public string Via { get; set; } = "";       // e.g. "mod_event SSLV Entry", "quest stage", "function call"
    public string When { get; set; } = "";
}

public sealed record MapCheck(List<string> Errors, List<string> Warnings, List<string> NewJobs);

public static class FeatureMaps
{
    public const string Version = "m2.1";

    public static string FileFor(MapContext ctx, string mod) =>
        Path.Combine(ctx.Ws.CatalogDir, mod, ctx.Inventory.ModsByName[mod].EffectiveFingerprint + ".features.json");

    private static readonly System.Text.RegularExpressions.Regex DossierId = new(@"^\[?([A-Z]\d+)\]?$");

    /// <summary>Reads a map file, expanding its compact references (the write-less form): a control written as a dossier
    /// id ("M12" = that MCM option, "C3" / "X4" = that config key, "R1" = that runtime option) becomes the full setting,
    /// and an evidence entry "M12" becomes that dossier line. An id the dossier does not have, or a control id whose line
    /// names no setting, is an error. Full objects and free-text evidence are kept as written.</summary>
    public static (FeatureMap? Map, List<string> Errors) Parse(MapContext ctx, string json)
    {
        var errors = new List<string>();
        if (System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject root) return (null, ["not a JSON object"]);
        var modName = root["mod"]?.GetValue<string>() ?? "";
        var mod = ctx.Inventory.ModsByName.Keys.FirstOrDefault(k => k.Equals(modName, StringComparison.OrdinalIgnoreCase));
        Dictionary<string, DossierRef>? index = null;
        Dictionary<string, DossierRef> Idx() => index ??= mod != null ? Dossier.Index(ctx, mod) : new(StringComparer.OrdinalIgnoreCase);
        static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

        void Controls(System.Text.Json.Nodes.JsonArray? arr, string where)
        {
            if (arr == null) return;
            for (var i = 0; i < arr.Count; i++)
            {
                var raw = arr[i] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var s) ? s
                    : arr[i] is System.Text.Json.Nodes.JsonObject o && o.Count == 1 && o["ref"] is System.Text.Json.Nodes.JsonValue rv && rv.TryGetValue<string>(out var r) ? r : null;
                if (raw == null) continue;
                var m = DossierId.Match(raw.Trim());
                if (!m.Success) { errors.Add($"{where}: control '{raw}' is neither a dossier id (M12, C3, X4, R1) nor a control object"); continue; }
                var id = m.Groups[1].Value;
                if (!Idx().TryGetValue(id, out var dr)) { errors.Add($"{where}: dossier id '{id}' does not exist (re-read the dossier)"); continue; }
                if (dr.Control is not { } c) { errors.Add($"{where}: '{id}' names no setting ({Cut(dr.Text, 80)}) - cite it as evidence instead"); continue; }
                arr[i] = System.Text.Json.JsonSerializer.SerializeToNode(new ControlRef
                {
                    Source = c.Source, Menu = c.Menu, Page = c.Page, Section = c.Section, Option = c.Option, File = c.File, Key = c.Key,
                    Target = c.Target, Detail = c.Detail, Ref = id,
                }, Json.Options);
            }
        }

        foreach (var f in (root["features"] as System.Text.Json.Nodes.JsonArray ?? []).OfType<System.Text.Json.Nodes.JsonObject>())
        {
            var where = $"feature '{f["id"]?.ToString() ?? "?"}'";
            Controls(f["controls"] as System.Text.Json.Nodes.JsonArray, where);
            foreach (var t in (f["triggers"] as System.Text.Json.Nodes.JsonArray ?? []).OfType<System.Text.Json.Nodes.JsonObject>())
                Controls(t["controls"] as System.Text.Json.Nodes.JsonArray, where + " trigger");
            if (f["evidence"] is System.Text.Json.Nodes.JsonArray ev)
                for (var i = 0; i < ev.Count; i++)
                {
                    if (ev[i] is not System.Text.Json.Nodes.JsonValue v || !v.TryGetValue<string>(out var s)) continue;
                    var m = DossierId.Match(s.Trim());
                    if (!m.Success) continue;
                    if (Idx().TryGetValue(m.Groups[1].Value, out var dr)) ev[i] = $"[{dr.Id}] {Cut(dr.Text, 300)}";
                    else errors.Add($"{where}: evidence id '{m.Groups[1].Value}' does not exist (re-read the dossier)");
                }
        }
        if (errors.Count > 0) return (null, errors); // an unexpanded id would only add a confusing type error
        FeatureMap? map;
        try { map = System.Text.Json.JsonSerializer.Deserialize<FeatureMap>(root, Json.Options); }
        catch (System.Text.Json.JsonException e) { return (null, [.. errors, "not a feature map: " + e.Message]); }
        if (map != null && mod != null) map.Mod = mod;
        return (map, errors);
    }

    /// <summary>The current map of a mod, or the newest map of an older fingerprint (stale), or null. An older map whose
    /// basis is still the mod's basis is current (FeatureMaps.Carry stores it under the new fingerprint).</summary>
    public static (FeatureMap? Map, bool Stale) Load(MapContext ctx, string mod)
    {
        // a mod a stored decision names may be gone from this profile since: no map (FileFor needs its fingerprint)
        if (!ctx.Inventory.ModsByName.ContainsKey(mod)) return (null, false);
        var cur = FileFor(ctx, mod);
        if (File.Exists(cur)) return (Json.Read<FeatureMap>(cur), false);
        var dir = Path.GetDirectoryName(cur)!;
        if (!Directory.Exists(dir)) return (null, false);
        var old = new DirectoryInfo(dir).GetFiles("*.features.json").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
        if (old == null) return (null, false);
        var map = Json.Read<FeatureMap>(old.FullName);
        if (map?.Basis != null && map.Basis == Basis(ctx, mod))
        {
            map.CarriedFrom ??= map.Fingerprint;
            map.Fingerprint = ctx.Inventory.ModsByName[mod].EffectiveFingerprint;
            return (map, false);
        }
        return (map, true);
    }

    /// <summary>What a map of the mod rests on: the inventory's basis fingerprint (ChangeRules) plus the key names of every
    /// config file the catalog read (a new or removed setting counts; its value does not). Null without both.</summary>
    public static string? Basis(MapContext ctx, string mod)
    {
        if (ctx.Inventory.ModsByName.GetValueOrDefault(mod)?.BasisFingerprint is not { } fp) return null;
        if (ctx.Catalogs.GetValueOrDefault(mod) is not { } cat) return null;
        // whether a settings file wins is a question of values too (a preset over it); for a data table it is content
        var keys = cat.Configs.Select(c => $"{c.Path}|{(c.Role == "settings" ? "" : c.Wins)}|{string.Join(",", (c.Keys ?? []).Select(k => k.Key).Order(StringComparer.Ordinal))}")
            .Order(StringComparer.Ordinal);
        return Hashing.Lines(keys.Prepend(fp));
    }

    /// <summary>Stores maps that are current only by their basis under the mod's fingerprint, and records the current basis
    /// on current maps (stored before the basis existed, or before ChangeRules changed). Returns (carried, basis recorded).</summary>
    public static (List<string> Carried, int Recorded) Carry(MapContext ctx)
    {
        var carried = new List<string>();
        var recorded = 0;
        foreach (var mod in ctx.Inventory.ModsByName.Keys)
        {
            var cur = FileFor(ctx, mod);
            if (File.Exists(cur))
            {
                // a current map rests on the current basis by definition (also after ChangeRules changed)
                if (Json.Read<FeatureMap>(cur) is { } m && Basis(ctx, mod) is { } b && m.Basis != b)
                {
                    m.Basis = b;
                    Json.Write(cur, m);
                    recorded++;
                }
                continue;
            }
            var (map, stale) = Load(ctx, mod);
            if (map == null || stale) continue;
            Json.Write(cur, map);
            carried.Add(mod);
        }
        return (carried, recorded);
    }

    /// <summary>The dossier fix the stored references last got (<see cref="RefreshRefs"/>).</summary>
    public const string RefsVersion = "sections-2";

    /// <summary>Fills in the page and section of MCM controls stored by dossier id ("ref") when the dossier now knows them
    /// and the id still names the same menu and label - a label that repeats across sections then resolves to its own
    /// option, not all of them. Once per map and <see cref="RefsVersion"/>. Also turns a proposed job ("new:alternate_start")
    /// into the job once the job list has it. Returns the mods whose maps changed.</summary>
    public static List<string> RefreshRefs(MapContext ctx, IReadOnlyCollection<string> jobIds)
    {
        var changed = new List<string>();
        foreach (var mod in ctx.Inventory.ModsByName.Keys)
        {
            var file = FileFor(ctx, mod);
            if (!File.Exists(file) || Json.Read<FeatureMap>(file) is not { } map || map.MappedBy is "auto" or "code") continue;
            // a proposed job the list has now (accepted, or shipped in a later release)
            var promoted = false;
            foreach (var f in map.Features)
                for (var i = 0; i < f.Jobs.Count; i++)
                    if (f.Jobs[i].StartsWith("new:", StringComparison.Ordinal) && jobIds.Contains(f.Jobs[i][4..]))
                    {
                        f.Jobs[i] = f.Jobs[i][4..];
                        promoted = true;
                    }
            if (promoted && map.Answer != null)
            {
                var text = map.Answer.ToJsonString();
                foreach (var j in jobIds) text = text.Replace($"\"new:{j}\"", $"\"{j}\"");
                map.Answer = System.Text.Json.Nodes.JsonNode.Parse(text) as System.Text.Json.Nodes.JsonObject;
            }
            if (map.RefsChecked == RefsVersion)
            {
                if (promoted) { Json.Write(file, map); changed.Add(mod); }
                continue;
            }
            var controls = map.Features.SelectMany(f => f.Controls.Concat(f.Triggers.SelectMany(t => t.Controls)))
                .Where(c => c.Source == "mcm" && c.Ref != null && (c.Page == null || c.Section == null)).ToList();
            var fixedAny = false;
            if (controls.Count > 0)
            {
                var index = Dossier.Index(ctx, mod);
                static string N(string? s) => (s ?? "").Trim();
                foreach (var c in controls)
                {
                    if (!index.TryGetValue(c.Ref!, out var dr) || dr.Control is not { Source: "mcm" } d) continue;
                    if (!N(d.Menu).Equals(N(c.Menu), StringComparison.OrdinalIgnoreCase) || !N(d.Option).Equals(N(c.Option), StringComparison.OrdinalIgnoreCase)) continue;
                    if (c.Page == null && d.Page != null) { c.Page = d.Page; fixedAny = true; }
                    if (c.Section == null && d.Section != null) { c.Section = d.Section; fixedAny = true; }
                }
            }
            map.RefsChecked = RefsVersion;
            Json.Write(file, map);
            if (fixedAny || promoted) changed.Add(mod);
        }
        return changed;
    }

    /// <summary>Checks a map against everything extracted: every job id, MCM option, config key, quest, mod event and
    /// SkyrimNet action it names must exist. Unknown references are warnings (a decompile or the mod page may know
    /// more than the dossier); structural problems are errors.</summary>
    public static MapCheck Check(MapContext ctx, FeatureMap map, IReadOnlyList<JobRule> jobs)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var newJobs = new List<string>();
        if (!ctx.Inventory.ModsByName.ContainsKey(map.Mod)) { errors.Add($"'{map.Mod}' is not an enabled mod of this profile"); return new(errors, warnings, newJobs); }
        if (string.IsNullOrWhiteSpace(map.Summary)) errors.Add("summary is empty");
        if (string.IsNullOrWhiteSpace(map.Role)) errors.Add("role is empty");
        if (map.Features.Count == 0) errors.Add("no features");
        var jobIds = jobs.Select(j => j.Id).ToHashSet();
        var allOptions = ctx.Catalogs.Values.SelectMany(c => c.McmMenus.SelectMany(m => m.Options.Select(o => (Menu: m, Opt: o)))).ToList();
        var questIds = ctx.Quests.Select(q => q.EditorId).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        // events scripts send or listen to, plus events authors document in shipped sources (a DLL that sends them has
        // no script that does)
        var events = ctx.ScriptSummaries.SelectMany(s => s.Sends.Concat(s.Listens)).Concat(ctx.DocumentedEvents)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var snActions = ctx.Catalogs.Values.SelectMany(c => c.SkyrimNet.Actions.Select(a => a.Name)
                .Concat(c.SkyrimNet.RuntimeRegistrations.Select(r => r.Name))).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var configKeys = ctx.Catalogs.Values.SelectMany(c => c.Configs.SelectMany(f => (f.Keys ?? []).Select(k => (f.Path, k.Key))))
            .ToLookup(x => x.Path, x => x.Key, StringComparer.OrdinalIgnoreCase);

        string? T(string? s) => s is { } x && x.StartsWith('$') ? ctx.Tr(x) : s;
        var snSettings = new Lazy<ILookup<string, string>>(() => Concord.Core.SkyrimNet.SnSettings.Rows(ctx)
            .ToLookup(r => r.File!, r => r.Key!, StringComparer.OrdinalIgnoreCase));

        void CheckControl(string where, ControlRef c)
        {
            switch (c.Source)
            {
                case "mcm":
                {
                    // compared as the dossier shows them: translated, trimmed (some mods pad labels: "Amount    ")
                    // section "" = the options above the first header (no section)
                    bool Same(string? a, string? b) => string.Equals((T(a) ?? "").Trim(), (T(b) ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
                    var hits = allOptions.Where(x => x.Opt.Kind != "header" && Same(x.Opt.Text ?? x.Opt.RawText, c.Option)).ToList();
                    if (c.Menu != null)
                        hits = hits.Where(x => x.Menu.Name.Equals(c.Menu, StringComparison.OrdinalIgnoreCase) || Same(x.Menu.DisplayName, c.Menu) ||
                                               (x.Menu.Script ?? "").Equals(c.Menu, StringComparison.OrdinalIgnoreCase)).ToList();
                    var named = hits;
                    // "*" = every page / section with this label (one control for "Rob Chance" in five item sections)
                    if (c.Page is not (null or "*")) hits = hits.Where(x => Same(x.Opt.Page, c.Page)).ToList();
                    if (c.Section is not (null or "*")) hits = hits.Where(x => Same(x.Opt.Section, c.Section)).ToList();
                    if (named.Count == 0) warnings.Add($"{where}: MCM option '{c.Menu}: {c.Option}' is not in any extracted menu");
                    else if (hits.Count == 0) warnings.Add($"{where}: MCM option '{c}' - no option with that label on that page / section " +
                                                           $"(found on: {string.Join(", ", named.Select(x => $"[{T(x.Opt.Page)} > {T(x.Opt.Section)}]").Distinct())})");
                    // places compared as the hits were found: translated, trimmed, any case (a " " header is no section)
                    else if (c.Page != "*" && c.Section != "*" &&
                             hits.Select(x => ((T(x.Opt.Page) ?? "").Trim().ToLowerInvariant(), (T(x.Opt.Section) ?? "").Trim().ToLowerInvariant())).Distinct().Count() > 1)
                        warnings.Add($"{where}: MCM option '{c}' is ambiguous - the label is on several pages / sections " +
                                     $"({string.Join(", ", hits.Select(x => $"[{T(x.Opt.Page)} > {T(x.Opt.Section)}]").Distinct())}); add page / section");
                    break;
                }
                case "config":
                    var file = c.File?.Replace('\\', '/').ToLowerInvariant() ?? "";
                    if (!configKeys.Contains(file)) warnings.Add($"{where}: config file '{c.File}' was not extracted");
                    else if (c.Key != null && !configKeys[file].Contains(c.Key, StringComparer.OrdinalIgnoreCase))
                        warnings.Add($"{where}: key '{c.Key}' is not in {c.File}");
                    break;
                case "skyrimnet":
                    // SkyrimNet's settings live in its runtime config (and plugin settings), not in the mods' catalogs
                    var snKeys = snSettings.Value;
                    var snFile = (c.File ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant();
                    if (!snFile.StartsWith("skse/")) snFile = Concord.Core.SkyrimNet.SnContent.Root + snFile;
                    if (!snKeys.Contains(snFile)) warnings.Add($"{where}: SkyrimNet settings file '{c.File}' does not exist (e.g. config/Memory.yaml, config/plugins/<Name>/settings.yaml)");
                    // a secret (an API key) is never a settings row: Concord does not read, show or decide it
                    else if (c.Key != null && !snKeys[snFile].Contains(c.Key, StringComparer.OrdinalIgnoreCase) &&
                             !Concord.Core.Extract.ConfigExtractor.IsSecret(c.Key))
                        warnings.Add($"{where}: SkyrimNet setting '{c.Key}' is not in {c.File}");
                    break;
                case "menufile":
                    // a key of a JsonUtil file a menu writes (Export / Import) - it may not be on disk yet
                    var mfile = (c.File ?? "").Replace('\\', '/').ToLowerInvariant();
                    var fileKeys = ctx.Catalogs.Values.SelectMany(cat => cat.McmMenus).SelectMany(m => m.Files ?? [])
                        .Where(x => x.Path.Equals(mfile, StringComparison.OrdinalIgnoreCase)).SelectMany(x => x.Keys).ToList();
                    if (fileKeys.Count == 0) warnings.Add($"{where}: no menu writes the file '{c.File}'");
                    else if (c.Key != null && fileKeys.All(k => !k.Key.Equals(c.Key, StringComparison.OrdinalIgnoreCase)))
                        warnings.Add($"{where}: key '{c.Key}' is not one the menu writes to {c.File}");
                    break;
                case "global":
                case "other":
                    break;
                default:
                    errors.Add($"{where}: control source '{c.Source}' (use mcm | config | menufile | global | skyrimnet | other)");
                    break;
            }
        }

        var ids = new HashSet<string>();
        foreach (var f in map.Features)
        {
            var w = $"feature '{f.Id}'";
            if (string.IsNullOrWhiteSpace(f.Id) || !ids.Add(f.Id)) errors.Add($"{w}: id empty or used twice");
            if (string.IsNullOrWhiteSpace(f.What)) errors.Add($"{w}: 'what' is empty");
            if (f.Kind is not ("mechanic" or "chatter" or "content" or "visual" or "framework")) errors.Add($"{w}: kind '{f.Kind}' (mechanic | chatter | content | visual | framework)");
            if (f.Confidence is not ("high" or "medium" or "low")) errors.Add($"{w}: confidence '{f.Confidence}' (high | medium | low)");
            foreach (var j in f.Jobs)
            {
                if (j.StartsWith("new:")) { newJobs.Add(j[4..]); continue; }
                if (!jobIds.Contains(j)) errors.Add($"{w}: unknown job '{j}' (propose it as 'new:{j}')");
            }
            foreach (var t in f.Triggers)
            {
                if (t.Kind is not ("random" or "timer" or "event" or "dialogue" or "hotkey" or "menu" or "ai" or "always" or "scripted"))
                    errors.Add($"{w}: trigger kind '{t.Kind}'");
                foreach (var c in t.Controls) CheckControl(w + " trigger", c);
            }
            foreach (var c in f.Controls) CheckControl(w, c);
            foreach (var e in f.EntryPoints)
            {
                switch (e.Kind)
                {
                    case "quest_stage" when !questIds.Contains(e.Target):
                        warnings.Add($"{w}: quest '{e.Target}' not found"); break;
                    case "mod_event" when !events.Contains(e.Target):
                        warnings.Add($"{w}: mod event '{e.Target}' is not sent or listened to by any script"); break;
                    case "skyrimnet_action" when !snActions.Contains(e.Target):
                        warnings.Add($"{w}: SkyrimNet action '{e.Target}' not found"); break;
                    case "function" when !e.Target.Contains('.'):
                        errors.Add($"{w}: function entry point '{e.Target}' must be Script.Function"); break;
                    case "function":
                        var script = e.Target[..e.Target.IndexOf('.')];
                        if (!ctx.Scripts.Exists(script)) warnings.Add($"{w}: script '{script}' is not in the load order"); break;
                }
            }
        }
        foreach (var h in map.Handoffs)
            if (!ctx.Inventory.ModsByName.ContainsKey(h.Mod)) warnings.Add($"handoff {h.Direction} '{h.Mod}': not an enabled mod");
        warnings.AddRange(UncitedRolls(ctx, map));
        return new MapCheck(errors, warnings, newJobs.Distinct().ToList());
    }

    /// <summary>Rolls of the mod's stored control table (current fingerprint only) whose chance a setting of the mod sets,
    /// while no random trigger of the map cites any of those settings: a random feature the map leaves out, or one whose
    /// trigger lacks its chance ("no feature left behind" needs it). One warning per set of chance settings.</summary>
    public static List<string> UncitedRolls(MapContext ctx, FeatureMap map)
    {
        if (Json.Read<ControlTable>(ControlTables.FileFor(ctx, map.Mod)) is not { } table ||
            !ctx.Inventory.ModsByName.TryGetValue(map.Mod, out var mod) || table.Fingerprint != mod.EffectiveFingerprint) return [];
        var settings = table.Settings.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        var cited = map.Features.SelectMany(f => f.Triggers).Where(t => t.Kind == "random").SelectMany(t => t.Controls)
            .Select(c => Concord.Core.Decide.JobSwitches.SettingOf(table, c)?.Id).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        // the features that list the setting among their controls already: the fix is their random trigger
        var inControls = map.Features.SelectMany(f => f.Controls.Select(c => (f.Id, Setting: Concord.Core.Decide.JobSwitches.SettingOf(table, c)?.Id)))
            .Where(x => x.Setting != null).ToLookup(x => x.Setting!, x => x.Id, StringComparer.OrdinalIgnoreCase);
        string Fix(List<string> chance) => chance.SelectMany(id => inControls[id]).Distinct().ToList() is { Count: > 0 } fs
            ? $"feature {string.Join(", ", fs.Select(f => $"'{f}'"))} lists it as a control - add it to that feature's random trigger"
            : "add it to the random trigger of the feature the roll decides";
        return table.Rolls
            .Select(r => (Roll: r, Chance: r.Chances.SelectMany(c => c.Settings).Where(settings.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .Where(x => x.Chance.Count > 0 && !x.Chance.Any(cited.Contains))
            .GroupBy(x => string.Join(", ", x.Chance), StringComparer.OrdinalIgnoreCase)
            .Select(g => $"roll {string.Join(", ", g.Select(x => x.Roll.Id).Take(4))}{(g.Count() > 4 ? ", ..." : "")} " +
                         $"({string.Join(", ", g.Select(x => x.Roll.Where).Distinct().Take(2))}): its chance is set by " +
                         $"{string.Join(", ", g.First().Chance.Select(id => $"{id} {settings[id].Control}"))} - no random trigger of the map " +
                         $"cites it; {Fix(g.First().Chance)}")
            .ToList();
    }

    /// <summary>Stores a checked map for the mod's current fingerprint.</summary>
    public static string Save(MapContext ctx, FeatureMap map)
    {
        map.Fingerprint = ctx.Inventory.ModsByName[map.Mod].EffectiveFingerprint;
        map.Basis = Basis(ctx, map.Mod);
        map.ConcordVersion = Version;
        map.MappedAt ??= DateTime.Now.ToString("s");
        var file = FileFor(ctx, map.Mod);
        Json.Write(file, map);
        return file;
    }

    /// <summary>The map of a code-tier mod (MapTiers.CodeKind), written without a model: what it ships and every setting it
    /// has, uninterpreted. A later stage that needs more maps it with Claude like any other mod.</summary>
    public static FeatureMap Code(MapContext ctx, ModProfile p, string kind)
    {
        var cat = ctx.Catalogs.GetValueOrDefault(p.Mod);
        var configs = cat?.Configs.Where(c => c.Wins).ToList() ?? [];
        var controls = configs.SelectMany(c => (c.Keys ?? []).Select(k => new ControlRef { Source = "config", File = c.Path, Key = k.Key })).ToList();
        var note = "Code-mapped (no model): what it ships and its settings are listed, its purpose is not interpreted. " +
                   "Map it with Claude if a later stage needs more.";
        var map = new FeatureMap { Mod = p.Mod, MappedBy = "code", Role = "utility", Summary = $"{kind}: {p.Summary}" };
        string Overrides(string rel)
        {
            var provs = ctx.Data.Files.GetValueOrDefault(rel);
            return provs is { Count: > 1 } && provs[^1].Layer.Equals(p.Mod, StringComparison.OrdinalIgnoreCase)
                ? $" (replaces the copy from {provs[^2].Layer})" : "";
        }
        if (kind.StartsWith("SKSE plugin"))
        {
            var dlls = cat?.SksePlugins.Select(d => d.Path).ToList() ?? [];
            map.Features.Add(new Feature
            {
                Id = "skse_plugin", Name = "SKSE plugin: " + string.Join(", ", dlls.Select(Path.GetFileNameWithoutExtension)),
                What = $"Runtime plugin with no scripts, menu or behaviour records: {string.Join(", ", dlls)}." +
                       (configs.Count > 0 ? $" Settings: {string.Join(", ", configs.Select(c => $"{c.Path}{Overrides(c.Path)} ({c.KeyCount} keys)"))}." : " No settings file."),
                Kind = "mechanic", Affects = "world", Confidence = "medium", AiVisible = "no",
                Triggers = [new Trigger { Kind = "always", Detail = "loaded by SKSE at game start" }],
                Controls = controls, Evidence = [$"profile: {string.Join(", ", p.Kinds)}", .. dlls.Select(d => "dll " + d)], Notes = note,
            });
        }
        else if (kind.StartsWith("settings preset"))
        {
            map.Role = "config";
            map.Features.Add(new Feature
            {
                Id = "settings_preset", Name = "Settings preset",
                What = "Ships settings files only: " + string.Join(", ", configs.Select(c => $"{c.Path}{Overrides(c.Path)} ({c.KeyCount} keys)")) + ".",
                Kind = "mechanic", Affects = "world", Confidence = "medium", AiVisible = "no",
                Triggers = [new Trigger { Kind = "always", Detail = "read by the mod that owns the file" }],
                Controls = controls, Evidence = configs.Select(c => "config " + c.Path).ToList(), Notes = note,
            });
        }
        else
        {
            var i = 0;
            foreach (var d in cat?.Distributors ?? [])
            {
                var lines = new List<string>();
                if (ctx.Data.Winner(d.Path) is { Loose: true } w)
                    try
                    {
                        lines = File.ReadLines(SkyrimNet.SnFiles.Openable(w.FullPath)).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith(';') && !l.StartsWith('#') && !l.StartsWith('['))
                            .Take(8).Select(l => Extract.Secrets.Hide(l)).ToList();
                    }
                    catch (IOException) { }
                map.Features.Add(new Feature
                {
                    Id = $"distribution_{++i}", Name = $"{d.Kind} distribution: {Path.GetFileName(d.Path)}",
                    What = $"{d.Kind} file {d.Path} ({d.Lines} lines{(d.Wins ? "" : ", overridden by another mod")})" +
                           (lines.Count > 0 ? ": " + string.Join(" | ", lines) : "."),
                    // what the lines hand out says which other job it touches: outfits decide NPC looks
                    Jobs = lines.Any(l => l.StartsWith("Outfit", StringComparison.OrdinalIgnoreCase)) ? ["distribution", "npc_appearance"] : ["distribution"],
                    Kind = "content", Affects = "world", Confidence = "medium", AiVisible = "no",
                    Triggers = [new Trigger { Kind = "always", Detail = $"applied by {d.Kind} at game start" }],
                    Controls = [new ControlRef { Source = "other", Detail = $"hide or remove {d.Path} (MO2 data tab)" }],
                    Evidence = [$"distributor {d.Kind} {d.Path} ({d.Lines} lines)"], Notes = note,
                });
            }
        }
        return map;
    }

    /// <summary>The whole map for a mod that needs no Claude: one feature from its profile.</summary>
    public static FeatureMap Auto(ModProfile p)
    {
        var role = p.Kinds.Contains("generated") ? "generated" : p.Kinds.Contains("patch") ? "patch" :
            p.Kinds.Contains("plugin-content") ? "content" : "assets";
        return new FeatureMap
        {
            Mod = p.Mod, Role = role, Summary = $"{p.Why}: {p.Summary}", MappedBy = "auto",
            Features =
            [
                new Feature
                {
                    Id = role, Name = role switch { "generated" => "Generated output", "patch" => "Record patch", "content" => "Content records", _ => "Assets" },
                    What = p.Summary, Kind = role == "patch" ? "content" : "visual", Confidence = "high", Affects = "world",
                    Evidence = [$"profile: {string.Join(", ", p.Kinds)}"],
                },
            ],
        };
    }
}
