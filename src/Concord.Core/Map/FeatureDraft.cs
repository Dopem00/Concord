using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Util;

namespace Concord.Core.Map;

/// <summary>One group of a mod's controls that code puts together: an MCM page / section or a config file section (the
/// author's own grouping), the random rolls behind its settings, or one kind of action (events heard, quest stages,
/// functions other mods call, hotkeys, in-game menus, dialogue, SkyrimNet). Settings / Rolls: control-table ids;
/// Actions: indexes into the table's actions. Lines: the compact text the naming pass reads.</summary>
public sealed record DraftGroup(string Id, string Kind, string Title, List<string> Settings, List<string> Rolls, List<int> Actions, List<string> Lines);

/// <summary>A mod's feature draft (the naming pass, stage S3): its control table cut into groups by code. The AI only
/// names and groups them into features a player would notice and tags their jobs; code turns that answer back into a
/// checked feature map (controls, triggers, entry points and evidence come from the groups, not from the model).</summary>
public sealed class FeatureDraft
{
    public string Mod { get; set; } = "";
    public string? Fingerprint { get; set; }
    public string Tier { get; set; } = "";
    public string TierWhy { get; set; } = "";
    /// <summary>"job (score)" for the jobs whose scan names this mod, best first.</summary>
    public List<string> ScanJobs { get; set; } = [];
    public List<DraftGroup> Groups { get; set; } = [];
    public string States { get; set; } = "";
    public List<string> Notes { get; set; } = [];
}

public static class FeatureDrafts
{
    public const string Version = "d1.0";
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    public static string Dir(MapContext ctx) => Path.Combine(ctx.Ws.StagingDir, "drafts");

    /// <summary>What the naming pass saw of a draft: its groups (ids, titles, settings, rolls, actions, lines), states, scan
    /// jobs and notes - not its fingerprint or tier. The same hash means the same answer applies.</summary>
    public static string Hash(FeatureDraft d) => Hashing.Lines(
        d.Groups.Select(g => $"{g.Id}|{g.Kind}|{g.Title}|{string.Join(",", g.Settings)}|{string.Join(",", g.Rolls)}|" +
                             $"{string.Join(",", g.Actions)}|{string.Join("\n", g.Lines)}")
            .Append("states|" + d.States).Append("scan|" + string.Join(",", d.ScanJobs)).Append("notes|" + string.Join("\n", d.Notes)));

    /// <summary>The draft's groups by id, kind and title: which groups there are, not what each holds.</summary>
    public static string Shape(FeatureDraft d) => Hashing.Lines(d.Groups.Select(g => $"{g.Id}|{g.Kind}|{g.Title}"));

    /// <summary>A naming-pass map is made from its draft alone, so it follows the draft, whatever moved the fingerprint:
    ///   same draft (FeatureDrafts.Hash)    - the map is stored again under the current fingerprint, unchanged;
    ///   same shape (FeatureDrafts.Shape)   - the same groups with other members (a settings file that gained keys): code
    ///                                        expands the stored answer against the new draft, checks and stores it;
    ///   renumbered (DraftGroups)           - no group is new, and the only ones gone are roll groups (their rolls now sit
    ///                                        with the setting that decides them): the answer's group ids are mapped by
    ///                                        kind and title, then expanded as above;
    ///   anything else                      - stale: the groups changed, the model names the mod again.
    /// Current maps are checked too: a change to Concord's drafting rules can change a draft while the mod stays the same
    /// (same shape: expanded again; other groups: reported). A map from before draft hashes uses the draft file staged for
    /// its fingerprint (the one its answer was given for).</summary>
    public static (List<string> Carried, List<string> Expanded, List<string> Kept, List<string> Review) Carry(MapContext ctx, IReadOnlyList<JobRule> jobs)
    {
        var named = ctx.Inventory.ModsByName.Keys
            .Select(m => (Mod: m, L: FeatureMaps.Load(ctx, m)))
            .Where(x => x.L.Map is { } map && map.MappedBy.StartsWith("naming pass") && ctx.Catalogs.ContainsKey(x.Mod) &&
                        (x.L.Stale || map.DraftHash != null))
            .Select(x => (x.Mod, Map: x.L.Map!, x.L.Stale)).ToList();
        var carried = new List<string>();
        var expanded = new List<string>();
        var kept = new List<string>();
        var review = new List<string>();
        if (named.Count == 0) return (carried, expanded, kept, review);
        var tiers = MapTiers.Compute(ctx, jobs);
        var scan = Json.Read<List<JobScanResult>>(Path.Combine(ctx.Ws.StateDir, "jobs-scan.json")) ?? [];
        var aware = Json.Read<List<SkyrimNet.SnAwarenessRow>>(Path.Combine(ctx.Ws.StateDir, "skyrimnet", "awareness.json")) ?? [];
        var links = new Lazy<McmLinks>(() => new McmLinks(ctx));
        var ingame = new Lazy<List<InGameMenu>>(() => InGameMenus.Find(ctx));
        foreach (var (mod, map, stale) in named)
        {
            var (hash, shape) = (map.DraftHash, map.DraftShape);
            if (hash == null && Json.Read<FeatureDraft>(FileFor(ctx, mod)) is { } staged && staged.Fingerprint == map.Fingerprint)
                (hash, shape) = (Hash(staged), Shape(staged));
            if (hash == null) { kept.Add($"{mod}: no draft hash and no staged draft for its fingerprint"); continue; }
            var t = Table(ctx, mod, links, ingame);
            var now = Build(ctx, t, tiers[mod], scan);
            if (!stale && Hash(now) == hash)
            {
                // the draft its answer was given for: record its groups (maps from before DraftGroups)
                // and the scripts it was named on (maps from before ScriptsHash)
                if (map.DraftGroups == null || map.ScriptsHash == null)
                {
                    map.DraftGroups ??= now.Groups.Select(g => $"{g.Id}|{g.Kind}|{g.Title}").ToList();
                    map.ScriptsHash ??= ScriptsHash(ctx, mod);
                    Json.Write(FeatureMaps.FileFor(ctx, mod), map);
                }
                continue;
            }
            if (Hash(now) == hash)
            {
                Json.Write(FileFor(ctx, mod), now);
                map.CarriedFrom = map.Fingerprint;
                map.Fingerprint = ctx.Inventory.ModsByName[mod].EffectiveFingerprint;
                map.Basis = FeatureMaps.Basis(ctx, mod);
                (map.DraftHash, map.DraftShape) = (Hash(now), Shape(now));
                // same settings, rolls and actions - but code a draft does not show may have changed: carried, flagged
                var scripts = ScriptsHash(ctx, mod);
                if (map.ScriptsHash != null && map.ScriptsHash != scripts)
                {
                    map.Review = "its scripts changed while its settings, rolls and actions did not - check that its features still do what the map says";
                    review.Add(mod);
                }
                map.ScriptsHash = scripts;
                Json.Write(FeatureMaps.FileFor(ctx, mod), map);
                carried.Add(mod);
                continue;
            }
            if (map.Answer == null) { kept.Add($"{mod}: the draft changed and the map holds no answer to expand again"); continue; }
            var answer = map.Answer;
            if (Shape(now) != shape && Remap(map, now) is { } remapped) (answer, shape) = (remapped, Shape(now));
            if (Shape(now) != shape)
            {
                kept.Add(stale ? $"{mod}: the draft's groups changed - name it again"
                               : $"{mod}: current, but its draft's groups changed with Concord's drafting rules - name it again");
                continue;
            }
            var (again, errs, _) = Expand(ctx, now, t, answer, aware.FirstOrDefault(r => r.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)));
            var checkErrs = again == null ? [] : FeatureMaps.Check(ctx, again, jobs).Errors;
            if (again == null || errs.Count > 0 || checkErrs.Count > 0)
            {
                kept.Add($"{mod}: the stored answer does not expand against the new draft ({string.Join("; ", errs.Concat(checkErrs).Take(2))})");
                continue;
            }
            Json.Write(FileFor(ctx, mod), now);
            again.MappedBy = map.MappedBy;
            again.MappedAt = map.MappedAt;
            again.CarriedFrom = stale ? map.Fingerprint : map.CarriedFrom;
            again.ScriptsHash = ScriptsHash(ctx, mod);
            again.Review = map.Review;
            FeatureMaps.Save(ctx, again);
            expanded.Add(mod);
        }
        return (carried, expanded, kept, review);
    }

    /// <summary>The mod's own winning compiled scripts, hashed by content: what its features run.</summary>
    public static string ScriptsHash(MapContext ctx, string mod)
    {
        var lines = new List<string>();
        foreach (var (rel, _, wins) in ctx.FilesByMod.GetValueOrDefault(mod) ?? [])
        {
            if (!wins || ModProfiler.Category(rel) != "script") continue;
            var name = rel[8..^4];
            lines.Add(ctx.Scripts.Raw(name) is { } raw ? $"{name}|{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw.Bytes))}" : $"{name}|?");
        }
        lines.Sort(StringComparer.OrdinalIgnoreCase);
        return Hashing.Lines(lines);
    }

    /// <summary>The stored answer with its group ids mapped onto a renumbered draft by kind and title, or null when a group
    /// is new or a group other than a roll group is gone (then the model names the mod again).</summary>
    public static JsonObject? Remap(FeatureMap map, FeatureDraft now)
    {
        if (map.Answer == null || map.DraftGroups is not { Count: > 0 } before) return null;
        var old = before.Select(x => x.Split('|', 3)).Where(p => p.Length == 3).ToDictionary(p => p[0], p => (Kind: p[1], Title: p[2]), Cmp);
        var byKey = now.Groups.ToDictionary(g => (g.Kind, g.Title), g => g.Id);
        var oldGroups = old.Values.ToHashSet();
        if (now.Groups.Any(g => !oldGroups.Contains((g.Kind, g.Title)))) return null;
        if (old.Values.Any(o => !byKey.ContainsKey(o) && o.Kind != "rolls")) return null;
        var answer = (JsonObject)map.Answer.DeepClone();
        foreach (var f in (answer["features"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (f["from"] is not JsonArray from) continue;
            var ids = from.Select(x => x?.ToString() ?? "").Select(id => old.TryGetValue(id, out var o) ? byKey.GetValueOrDefault(o) : id)
                .OfType<string>().Distinct(Cmp).ToList();
            f["from"] = new JsonArray(ids.Select(id => (JsonNode)JsonValue.Create(id)!).ToArray());
        }
        return answer;
    }

    public static string FileFor(MapContext ctx, string mod) => Path.Combine(Dir(ctx), mod + ".draft.json");

    /// <summary>The mod's control table for its current fingerprint: the stored one, else built now.</summary>
    public static ControlTable Table(MapContext ctx, string mod, Lazy<McmLinks> links, Lazy<List<InGameMenu>> ingame)
    {
        var stored = Json.Read<ControlTable>(ControlTables.FileFor(ctx, mod));
        if (stored != null && stored.ConcordVersion == ControlTables.Version &&
            stored.Fingerprint == ctx.Inventory.ModsByName[mod].EffectiveFingerprint) return stored;
        var t = ControlTables.Build(ctx, mod, links.Value, ingame.Value);
        ControlTables.Write(ctx, t);
        return t;
    }

    /// <summary>Control tables for one run: each mod's table read (or built) once, one McmLinks and in-game menu list for
    /// all of them. For several passes over the same mods (decide auto).</summary>
    public sealed class TableCache(MapContext ctx)
    {
        private readonly Lazy<McmLinks> links = new(() => new McmLinks(ctx));
        private readonly Lazy<List<InGameMenu>> ingame = new(() => InGameMenus.Find(ctx));
        private readonly Dictionary<string, ControlTable> tables = new(StringComparer.OrdinalIgnoreCase);

        public ControlTable Get(string mod) => tables.TryGetValue(mod, out var t) ? t : tables[mod] = Table(ctx, mod, links, ingame);
    }

    public static FeatureDraft Build(MapContext ctx, ControlTable t, MapTier tier, IReadOnlyList<JobScanResult> scan)
    {
        var d = new FeatureDraft
        {
            Mod = t.Mod, Fingerprint = t.Fingerprint, Tier = tier.Tier, TierWhy = tier.Why,
            ScanJobs = scan.SelectMany(s => s.Candidates.Where(c => c.Mod.Equals(t.Mod, StringComparison.OrdinalIgnoreCase) && c.Score > 0)
                    .Select(c => (s.Job, c.Score))).OrderByDescending(x => x.Score).ThenBy(x => x.Job, StringComparer.Ordinal).Take(8)
                .Select(x => $"{x.Job} ({x.Score:0})").ToList(),
            Notes = t.Notes,
        };
        string Tr(string? s) => s is { } x && x.StartsWith('$') ? ctx.Tr(x) : s ?? "";
        static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
        var n = 0;
        string NextId() => "G" + ++n;

        // 1. settings, by the author's own grouping: MCM menu > page > section, config file (and its section)
        string GroupOf(SettingControl s)
        {
            var c = s.Control;
            switch (c.Source)
            {
                case "mcm":
                    // a section counts only under a known page: a one-page menu's options stay one group (maps named before
                    // controls carried such sections keep their groups)
                    var section = c.Page != null ? Tr(c.Section) : "";
                    return $"MCM {Tr(c.Menu)}{(c.Page != null ? " > " + Tr(c.Page) : "")}{(section.Length > 0 ? " > " + section : "")}";
                case "config" or "skyrimnet" or "menufile":
                    var key = c.Key ?? "";
                    var cut = key.IndexOfAny(['.', ':', '/', '|']);
                    return $"{(c.Source == "config" ? "config" : c.Source)} {c.File}{(cut > 0 ? " [" + key[..cut] + "]" : "")}";
                default:
                    return c.Source == "global" ? "globals" : c.Source;
            }
        }
        string Label(SettingControl s) => s.Control.Source switch
        {
            "mcm" => Tr(s.Control.Option).Trim(),
            "config" or "skyrimnet" or "menufile" => s.Control.Key is { } k && k.IndexOfAny(['.', ':', '/', '|']) is var i and > 0 ? k[(i + 1)..] : s.Control.Key ?? "",
            _ => s.Control.Target ?? s.Control.Detail ?? "",
        };
        // a folder of many like files (presets, per-race or per-light .ini files) is one group: they are one feature's data
        var crowded = t.Settings.Where(s => s.Control.Source is "config" or "skyrimnet" or "menufile" && s.Control.File != null)
            .GroupBy(s => Path.GetDirectoryName(s.Control.File!.Replace('\\', '/'))?.Replace('\\', '/') ?? "", Cmp)
            .Where(g => g.Key.Length > 0 && g.Select(s => s.Control.File).Distinct(Cmp).Count() > 5)
            .ToDictionary(g => g.Key, g => g.Select(s => s.Control.File).Distinct(Cmp).Count(), Cmp);
        // a file of many sections (one per expression, voice slot or item) is one group too
        var manySections = t.Settings.Where(s => s.Control.Source is "config" or "skyrimnet" or "menufile" && s.Control.File != null)
            .GroupBy(s => s.Control.File!, Cmp).Where(g => g.Select(GroupOf).Distinct().Count() > 20).Select(g => g.Key).ToHashSet(Cmp);
        var settingGroups = new List<(string Title, List<SettingControl> Items)>();
        foreach (var s in t.Settings)
        {
            var dir = s.Control.File is { } file ? Path.GetDirectoryName(file.Replace('\\', '/'))?.Replace('\\', '/') ?? "" : "";
            var g = s.Control.Source is "config" or "skyrimnet" or "menufile" && crowded.TryGetValue(dir, out var files)
                ? $"{s.Control.Source} {dir}/ ({files} files)"
                : s.Control.File != null && manySections.Contains(s.Control.File) ? $"{s.Control.Source} {s.Control.File} (many sections)" : GroupOf(s);
            var at = settingGroups.FindIndex(x => x.Title == g);
            if (at < 0) settingGroups.Add((g, [s]));
            else settingGroups[at].Items.Add(s);
        }

        // 2. rolls by where they are made; a roll joins the setting group holding most of its settings
        var groupOfSetting = new Dictionary<string, int>(Cmp);
        for (var i = 0; i < settingGroups.Count; i++)
            foreach (var s in settingGroups[i].Items) groupOfSetting[s.Id] = i;
        string RollText(RollControl r)
        {
            string Term(RollTerm x) => x.Settings.Count > 0 ? string.Join("/", x.Settings) : Cut(x.Source, 40);
            // a roll compared with many values is a pick ("== 1 .. == 12": one branch per result)
            var chance = r.Chances.Count > 3 && r.Chances.All(c => c.Op == "==") ? $" picks one of {r.Chances.Count} branches"
                : r.Chances.Count > 0 ? " " + string.Join(" & ", r.Chances.Select(c => $"{c.Op} {Term(c)}")) : "";
            var gates = r.Gates.Count > 0 ? $" [if {string.Join(", ", r.Gates.Select(Term).Distinct().Take(4))}]" : "";
            var does = r.Does.Count > 0 ? " -> " + string.Join(", ", r.Does.Distinct().Take(4)) : "";
            return $"{r.Roll}{chance}{gates}{does}";
        }
        var rollsBySetting = new Dictionary<int, List<RollControl>>();
        var looseRolls = new List<RollControl>();
        foreach (var r in t.Rolls)
        {
            var hits = r.Chances.Concat(r.Gates).SelectMany(x => x.Settings).Where(groupOfSetting.ContainsKey).Select(id => groupOfSetting[id]).ToList();
            if (hits.Count == 0) { looseRolls.Add(r); continue; }
            var best = hits.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            (rollsBySetting.TryGetValue(best, out var l) ? l : rollsBySetting[best] = []).Add(r);
        }
        List<string> RollLines(IEnumerable<RollControl> rolls, int max)
        {
            // identical rolls in one place collapse ("x12"); one line per place
            var lines = new List<string>();
            foreach (var g in rolls.GroupBy(r => r.Where).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var kinds = g.GroupBy(RollText).Select(x => (x.Count() > 1 ? $"x{x.Count()} " : "") + $"{x.First().Id} {x.Key}").ToList();
                lines.Add($"  roll {g.Key}: {string.Join("; ", kinds.Take(3))}{(kinds.Count > 3 ? $"; +{kinds.Count - 3} more" : "")}");
            }
            return lines.Count <= max ? lines : [.. lines.Take(max), $"  +{lines.Count - max} more places with rolls"];
        }

        for (var i = 0; i < settingGroups.Count; i++)
        {
            var (title, items) = settingGroups[i];
            var rolls = rollsBySetting.GetValueOrDefault(i) ?? [];
            var decides = items.Where(s => s.Decides.Count > 0).Select(s => s.Id).ToHashSet(Cmp);
            // a label repeated across files or sections is listed once ("Radius x24 C3..")
            var labels = items.GroupBy(s => Cut(Label(s), 48), Cmp)
                .Select(g => g.Count() == 1
                    ? $"{g.First().Id}{(decides.Contains(g.First().Id) ? "*" : "")} {g.Key}"
                    : $"{g.Key} x{g.Count()} ({g.First().Id}..){(g.Any(s => decides.Contains(s.Id)) ? "*" : "")}").ToList();
            const int MaxLabels = 18;
            var head = $"{title} ({items.Count}): {string.Join("; ", labels.Take(MaxLabels))}{(labels.Count > MaxLabels ? $"; +{labels.Count - MaxLabels} more" : "")}";
            d.Groups.Add(new DraftGroup(NextId(), "settings", title, items.Select(s => s.Id).ToList(), rolls.Select(r => r.Id).ToList(), [],
                [head, .. RollLines(rolls, 6)]));
        }
        foreach (var g in looseRolls.GroupBy(r => r.Where.Split('.')[0], Cmp).OrderBy(g => g.Key, StringComparer.Ordinal))
            d.Groups.Add(new DraftGroup(NextId(), "rolls", $"rolls in {g.Key}", [], g.Select(r => r.Id).ToList(), [],
                [$"rolls in {g.Key} ({g.Count()}, no setting behind them):", .. RollLines(g, 6)]));

        // 3. actions, one group per kind (quest stages per quest)
        var actions = t.Actions.Select((a, i) => (a, i)).ToList();
        void ActionGroup(string kind, string title, IEnumerable<(ActionControl a, int i)> items, Func<ActionControl, string> line, int max = 12)
        {
            var l = items.ToList();
            if (l.Count == 0) return;
            var lines = l.Select(x => Cut(line(x.a), 150)).Distinct().ToList();
            d.Groups.Add(new DraftGroup(NextId(), kind, title, [], [], l.Select(x => x.i).ToList(),
                [$"{title} ({l.Count}): {string.Join("; ", lines.Take(max))}{(lines.Count > max ? $"; +{lines.Count - max} more" : "")}"]));
        }
        static string Handler(string? detail) => detail == null ? "" : detail.Split('(')[0];
        ActionGroup("events", "mod events heard", actions.Where(x => x.a.Kind == "listens"),
            a => $"{a.Target}{(a.Value != null ? $" ({a.Value})" : "")} -> {Handler(a.Detail)}");
        ActionGroup("sends", "mod events sent", actions.Where(x => x.a.Kind == "sends"), a => a.Target, 20);
        // quest stages: a group per quest when there are a few; many quests (a patch fixing hundreds, an encounter pack)
        // are one group listing each quest with how many stages run code
        var questStages = actions.Where(x => x.a.Kind == "quest_stage").GroupBy(x => x.a.Target, Cmp).ToList();
        if (questStages.Count <= 8)
            foreach (var q in questStages)
                ActionGroup("quest", $"quest {q.Key} stages", q, a => $"{a.Value}: {Cut(a.Detail ?? "", 70)}", 8);
        else
            d.Groups.Add(new DraftGroup(NextId(), "quest", $"quest stages of {questStages.Count} quests", [], [],
                questStages.SelectMany(q => q.Select(x => x.i)).ToList(),
                [$"quest stages of {questStages.Count} quests (stages with code): " +
                 string.Join(", ", questStages.OrderByDescending(q => q.Count()).ThenBy(q => q.Key, StringComparer.Ordinal).Take(30).Select(q => $"{q.Key} ({q.Count()})")) +
                 (questStages.Count > 30 ? $", +{questStages.Count - 30} more" : "")]));
        ActionGroup("functions", "functions other mods call", actions.Where(x => x.a.Kind == "functions"),
            a => $"{a.Target}{(a.Value != null ? $" (by {a.Value})" : "")}: {Cut(a.Detail ?? "", 110)}", 6);
        ActionGroup("skyrimnet", "SkyrimNet", actions.Where(x => x.a.Kind is "skyrimnet_action" or "skyrimnet_registration"),
            a => $"{(a.Kind == "skyrimnet_action" ? "action" : "registers")} {a.Target}{(a.Detail != null ? ": " + Cut(a.Detail, 60) : "")}", 15);
        ActionGroup("hotkeys", "hotkeys", actions.Where(x => x.a.Kind == "hotkey"), a => $"{a.Target} {a.Value}");
        ActionGroup("menus", "in-game menus / powers", actions.Where(x => x.a.Kind == "in_game_menu"), a => $"{a.Target} ({a.Value}) -> {a.Detail}");
        ActionGroup("dialogue", "dialogue", actions.Where(x => x.a.Kind == "dialogue"), a => $"{a.Ref} {a.Detail}", 6);

        // 4. states: context for the names (factions and globals are often named after the feature), not a group
        d.States = string.Join("; ", t.States.GroupBy(s => s.Kind).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} ({g.Count()}): {string.Join(", ", g.Select(s => s.Name).Distinct().Take(10))}{(g.Count() > 10 ? ", ..." : "")}"));
        return d;
    }

    public static string Render(FeatureDraft d)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"## {d.Mod} [{d.Tier}: {d.TierWhy}]");
        if (d.ScanJobs.Count > 0) sb.AppendLine("scan: " + string.Join(", ", d.ScanJobs));
        foreach (var g in d.Groups)
        {
            sb.AppendLine($"{g.Id} {g.Lines[0]}");
            foreach (var l in g.Lines.Skip(1)) sb.AppendLine(l);
        }
        if (d.States.Length > 0) sb.AppendLine("states: " + d.States);
        return sb.ToString();
    }

    /// <summary>The instructions and job list a batch of drafts starts with (written once per batch).</summary>
    public static string Header(IReadOnlyList<JobRule> jobs) =>
        "# Feature naming pass\n" +
        "For each mod below, group its control groups (G1, G2 ...) into the features a player would notice, and answer ONE JSON " +
        "object per mod, nothing else:\n" +
        "{\"mod\":\"<name>\",\"summary\":\"<one paragraph>\",\"role\":\"content|framework|patch|utility|fix|ai-integration|assets|config\"," +
        "\"features\":[{\"id\":\"snake_case\",\"name\":\"...\",\"what\":\"what it does, concretely\",\"jobs\":[\"job ids below, or new:<id>\"]," +
        "\"affects\":\"player|npc|followers|both|world\",\"kind\":\"mechanic|chatter|content|visual|framework\",\"confidence\":\"high|medium|low\"," +
        "\"from\":[\"G1\",\"G4\",\"M12\"]}],\"questions\":[\"what the groups cannot tell\"]}\n" +
        "`from` takes whole groups and, to split a group, single setting ids (M12, C3). Every group belongs to some feature; " +
        "settings, rolls, events and entry points are filled in from the groups by code. A * marks a setting that decides a roll; " +
        "\"roll\" lines are random chances (Y ids) with what they compare against and call.\n\n" +
        "Jobs: " + string.Join("; ", jobs.Select(j => $"{j.Id}{(j.Exclusive ? "!" : "")}")) + " (! = one owner)\n";

    /// <summary>Turns the naming pass's answer for one mod into a feature map in the compact form (dossier ids for the
    /// settings) and expands and parses it like any other map: controls from the groups' settings, random triggers from
    /// their rolls (with the settings behind each chance), event / hotkey / menu / dialogue triggers and entry points from
    /// their actions, the groups as evidence. Unknown group ids are errors; groups no feature uses are warnings.</summary>
    /// <param name="aware">The mod's row of the SkyrimNet awareness audit (state\skyrimnet\awareness.json), for a feature
    /// the answer gives no ai_visible: what the mod as a whole tells SkyrimNet.</param>
    public static (FeatureMap? Map, List<string> Errors, List<string> Warnings) Expand(MapContext ctx, FeatureDraft d, ControlTable t, JsonObject answer,
        SkyrimNet.SnAwarenessRow? aware = null)
    {
        var modAware = aware == null ? "unknown (run concord skyrimnet audit)"
            : aware.Tells.Count + aware.Acts.Count + aware.Heard.Count + aware.By.Count == 0 ? "no: nothing in the mod tells SkyrimNet anything (mod-level)"
            : "partial (mod-level): " + string.Join("; ", new[]
              {
                  aware.Tells.Count > 0 ? "tells " + string.Join(", ", aware.Tells.Take(3)) : null,
                  aware.Heard.Count > 0 ? "triggers hear " + string.Join(", ", aware.Heard.Take(3)) : null,
                  aware.Acts.Count > 0 ? "AI acts via " + string.Join(", ", aware.Acts.Take(3)) : null,
                  aware.By.Count > 0 ? "targeted by " + string.Join(", ", aware.By.Take(2)) : null,
              }.OfType<string>());
        var errors = new List<string>();
        var warnings = new List<string>();
        var groups = d.Groups.ToDictionary(g => g.Id, Cmp);
        var settingIds = t.Settings.Select(s => s.Id).ToHashSet(Cmp);
        var rolls = t.Rolls.ToDictionary(r => r.Id, Cmp);
        var used = new HashSet<string>(Cmp);
        var features = new JsonArray();
        foreach (var f in (answer["features"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var id = f["id"]?.ToString() ?? "?";
            var from = (f["from"] as JsonArray ?? []).Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList();
            var gs = new List<DraftGroup>();
            var controls = new List<string>();
            foreach (var x in from)
            {
                if (groups.TryGetValue(x, out var g)) { gs.Add(g); used.Add(g.Id); controls.AddRange(g.Settings); }
                else if (settingIds.Contains(x)) controls.Add(x);
                else errors.Add($"feature '{id}': '{x}' is neither a group of the draft nor a setting id");
            }
            var triggers = new JsonArray();
            var entry = new JsonArray();
            foreach (var r in gs.SelectMany(g => g.Rolls).Select(rolls.GetValueOrDefault).OfType<RollControl>().GroupBy(r => r.Where).Take(8))
            {
                var behind = r.SelectMany(x => x.Chances.Concat(x.Gates).SelectMany(c => c.Settings)).Where(settingIds.Contains).Distinct(Cmp).ToList();
                var first = r.First();
                triggers.Add(new JsonObject
                {
                    ["kind"] = "random",
                    ["detail"] = $"{r.Key}: {first.Roll}{(first.Chances.Count > 0 ? " " + string.Join(" & ", first.Chances.Select(c => $"{c.Op} {c.Source}")) : "")}" +
                                 (first.Does.Count > 0 ? " -> " + string.Join(", ", first.Does.Distinct().Take(4)) : "") + (r.Count() > 1 ? $" ({r.Count()} rolls)" : ""),
                    ["controls"] = new JsonArray(behind.Select(b => (JsonNode)JsonValue.Create(b)!).ToArray()),
                });
            }
            foreach (var (a, kind) in gs.SelectMany(g => g.Actions.Select(i => (t.Actions[i], g.Kind))))
                switch (a.Kind)
                {
                    case "listens":
                        entry.Add(new JsonObject { ["kind"] = "mod_event", ["target"] = a.Target, ["value"] = a.Detail });
                        break;
                    case "quest_stage":
                        entry.Add(new JsonObject { ["kind"] = "quest_stage", ["target"] = a.Target, ["value"] = a.Value, ["detail"] = a.Detail });
                        break;
                    case "functions":
                        foreach (var fn in (a.Detail ?? "").Split("; ").Select(x => x.Split('(')[0].Trim()).Where(x => x.Length > 0).Take(6))
                            entry.Add(new JsonObject { ["kind"] = "function", ["target"] = $"{a.Target}.{fn}", ["detail"] = a.Value != null ? "called by " + a.Value : null });
                        break;
                    case "skyrimnet_action":
                        entry.Add(new JsonObject { ["kind"] = "skyrimnet_action", ["target"] = a.Target });
                        break;
                }
            // a feature resting on hundreds of quest stages keeps the first 40 as entry points (the rest stay in the table)
            while (entry.Count > 40) entry.RemoveAt(entry.Count - 1);
            void Trigger(string kind, string groupKind, string what)
            {
                var l = gs.Where(g => g.Kind == groupKind).SelectMany(g => g.Actions.Select(i => t.Actions[i])).ToList();
                if (l.Count > 0)
                    triggers.Add(new JsonObject { ["kind"] = kind, ["detail"] = $"{what}: {string.Join(", ", l.Select(a => a.Target).Distinct().Take(6))}{(l.Count > 6 ? " ..." : "")}" });
            }
            Trigger("event", "events", "mod events");
            Trigger("hotkey", "hotkeys", "hotkeys");
            Trigger("menu", "menus", "in-game menus / powers");
            Trigger("dialogue", "dialogue", "dialogue");
            var sn = gs.Where(g => g.Kind == "skyrimnet").SelectMany(g => g.Actions.Select(i => t.Actions[i])).ToList();
            var evidence = new JsonArray(gs.Select(g => (JsonNode)JsonValue.Create($"draft {g.Id}: {g.Title}")!).ToArray());
            foreach (var r in gs.SelectMany(g => g.Actions.Select(i => t.Actions[i])).Where(a => a.Ref != null).Select(a => a.Ref!).Distinct().Take(4))
                evidence.Add(r);
            features.Add(new JsonObject
            {
                ["id"] = id, ["name"] = f["name"]?.ToString() ?? id, ["what"] = f["what"]?.ToString() ?? "",
                ["jobs"] = f["jobs"]?.DeepClone() ?? new JsonArray(), ["affects"] = f["affects"]?.ToString() ?? "",
                ["kind"] = f["kind"]?.ToString() ?? "", ["confidence"] = f["confidence"]?.ToString() ?? "medium",
                ["triggers"] = triggers,
                ["controls"] = new JsonArray(controls.Distinct(Cmp).Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
                ["entry_points"] = entry,
                ["ai_visible"] = sn.Count > 0 ? $"partial: SkyrimNet {string.Join(", ", sn.Select(a => a.Target).Distinct().Take(4))}" : f["ai_visible"]?.ToString() ?? modAware,
                ["evidence"] = evidence,
                ["notes"] = f["notes"]?.DeepClone(),
            });
        }
        foreach (var g in d.Groups.Where(g => !used.Contains(g.Id)))
            warnings.Add($"{g.Id} ({g.Title}) is in no feature - no feature left behind: add it to one, or to a feature of its own");
        if (errors.Count > 0) return (null, errors, warnings);
        var root = new JsonObject
        {
            ["mod"] = d.Mod, ["summary"] = answer["summary"]?.ToString() ?? "", ["role"] = answer["role"]?.ToString() ?? "",
            ["features"] = features, ["handoffs"] = answer["handoffs"]?.DeepClone() ?? new JsonArray(),
            ["questions"] = answer["questions"]?.DeepClone() ?? new JsonArray(),
            ["mapped_by"] = "naming pass: " + (answer["mapped_by"]?.ToString() ?? "model"),
        };
        var (map, parseErrors) = FeatureMaps.Parse(ctx, root.ToJsonString());
        if (map != null)
        {
            map.DraftHash = Hash(d);
            map.DraftShape = Shape(d);
            map.Answer = (JsonObject)answer.DeepClone();
            map.DraftGroups = d.Groups.Select(g => $"{g.Id}|{g.Kind}|{g.Title}").ToList();
        }
        return (map, [.. errors, .. parseErrors], warnings);
    }
}
