using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.HouseCarl;
using Concord.Core.Map;

namespace Concord.Core.Chronicle;

public sealed record ChronicleRoleRef(string Name, string Source, int QuestId, string? QuestPlugin, string? QuestEditorId, string? Alias);

/// <summary>Where the live value is read, resolved: kind quest | global | faction | storage; Id + Plugin = the form.</summary>
public sealed record ChronicleProgressRef(string Kind, int Id, string? Plugin, string? Of, string? Key);

/// <summary>One catalogue entry checked against the load order. Status: ready | not applicable (the mod's plugin is not
/// loaded) | broken | unreadable.</summary>
public sealed class ChronicleResult
{
    public required ChronicleType Spec { get; init; }
    public required string File { get; init; }
    public required string Source { get; init; }
    public string Status { get; set; } = "ready";
    public string? Mod { get; set; }
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<string> Notes { get; } = [];
    public List<ChronicleRoleRef> Roles { get; } = [];
    public ChronicleProgressRef? Progress { get; set; }
    public (string Op, int Value)? Start { get; set; }
    /// <summary>due id -> the option keys offered (hand-offs not yet tested are left out).</summary>
    public Dictionary<string, List<string>> Offered { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool Ready => Status == "ready";
}

/// <summary>Checks Chronicle catalogue entries (stage S10) against the load order: the mod is loaded, the progress
/// source exists (quest, form, role), stages exist in the quest, roles resolve (alias names through houseCARL), the
/// start condition parses, every nudge option's action is an action SkyrimNet (or Concord's bridges) has, hand-offs into
/// other mods stay off until tested, and the event graph names known types.</summary>
public static class ChronicleCheck
{
    private static readonly Regex Ident = new("^[a-z][a-z0-9_]{0,30}$");
    private static readonly Regex FormToken = new("^form:([0-9A-Fa-f]{1,6}):(.+\\.(?:esp|esm|esl))$", RegexOptions.IgnoreCase);
    private static readonly Regex StartRe = new(@"^\s*(==|!=|>=|<=|>|<)\s*(-?\d+)\s*$");
    private static readonly Dictionary<string, string> Ops = new() { ["=="] = "eq", ["!="] = "ne", [">="] = "ge", ["<="] = "le", [">"] = "gt", ["<"] = "lt" };

    /// <param name="actions">Action name -> who provides it ("bridge:&lt;plugin&gt;" for a Concord bridge, else the layer).</param>
    /// <param name="types">Every catalogue type id (for the event graph).</param>
    /// <summary>The checks that need only the active plugins: the entry's own fields, and "unreadable" / "broken" (no
    /// plugin) / "not applicable", which end the check (done). R2: 'chronicle status' answers from these alone when every
    /// entry ends here.</summary>
    public static (ChronicleResult Result, bool Done) Precheck(ChronicleType spec, string file, string source, IReadOnlySet<string> activePlugins)
    {
        var r = new ChronicleResult { Spec = spec, File = file, Source = source };
        if (spec.Type.StartsWith('!')) { r.Status = "unreadable"; r.Errors.Add(spec.Title); return (r, true); }
        if (!ChronicleSpecs.ValidId(spec.Type)) r.Errors.Add($"type '{spec.Type}': lowercase letters, digits, '.', '_', '-', starting with a letter");
        if (string.IsNullOrWhiteSpace(spec.Title)) r.Errors.Add("no title");
        if (string.IsNullOrWhiteSpace(spec.About)) r.Warnings.Add("no 'about': the characters will not know what this chain is");
        if (string.IsNullOrWhiteSpace(spec.Plugin)) { r.Errors.Add("no plugin"); r.Status = "broken"; return (r, true); }
        if (!activePlugins.Contains(spec.Plugin)) { r.Status = "not applicable"; r.Notes.Add($"{spec.Plugin} is not loaded in this profile"); return (r, true); }
        return (r, false);
    }

    public static ChronicleResult Run(ChronicleType spec, string file, string source, MapContext ctx,
        IReadOnlyDictionary<string, string> actions, IReadOnlySet<string> types, HouseCarlClient? hc)
    {
        var plugins = ctx.Plugins.Where(p => p.Active).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (r, done) = Precheck(spec, file, source, plugins);
        if (done) return r;
        r.Mod = ctx.ModOfPlugin.GetValueOrDefault(spec.Plugin);
        var quests = ctx.Quests.Where(q => q.EditorId != null).GroupBy(q => q.EditorId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // roles
        if (spec.Roles.Count == 0) r.Errors.Add("no roles");
        foreach (var (name, role) in spec.Roles)
        {
            if (!Ident.IsMatch(name)) r.Errors.Add($"role '{name}': lowercase letters, digits, '_'");
            var src = role.Source.Trim();
            if (src is "player" or "bridge") r.Roles.Add(new ChronicleRoleRef(name, src, 0, null, null, null));
            else if (src.StartsWith("alias:", StringComparison.OrdinalIgnoreCase) && src[6..].Split('/') is [var qe, var al] && qe.Length > 0 && al.Length > 0)
            {
                if (!quests.TryGetValue(qe, out var q)) { r.Errors.Add($"role {name}: quest '{qe}' is not in the load order"); continue; }
                var (id, plugin) = Split(q.FormId);
                r.Roles.Add(new ChronicleRoleRef(name, "alias", id, plugin, qe, al));
            }
            else r.Errors.Add($"role {name}: source '{src}' is not player | bridge | alias:<QuestEditorID>/<AliasName>");
        }
        if (r.Roles.Count(x => x.Source == "player") > 1) r.Warnings.Add("more than one role is the player");
        if (spec.Owner != null)
        {
            if (!spec.Roles.TryGetValue(spec.Owner, out var owner)) r.Errors.Add($"owner '{spec.Owner}' is not one of the roles");
            else if (owner.Source == "player") r.Errors.Add($"owner '{spec.Owner}' is the player - the owner is the character whose AI decides");
        }
        if (spec.Status is { Length: > 0 } st && (!Ident.IsMatch(st) || st == "free")) r.Errors.Add($"status '{st}': one lowercase word, not 'free' (free is the absence of a status)");

        // progress
        var p = spec.Progress;
        var kinds = new[] { p.Quest, p.Global, p.Faction, p.Storage }.Count(x => !string.IsNullOrWhiteSpace(x));
        Extract.QuestRecord? quest = null;
        if (kinds != 1) r.Errors.Add("progress needs exactly one of quest, global, faction, storage");
        else if (p.Quest is { Length: > 0 } qn)
        {
            if (!quests.TryGetValue(qn, out quest)) r.Errors.Add($"progress: quest '{qn}' is not in the load order");
            else { var (id, plugin) = Split(quest.FormId); r.Progress = new ChronicleProgressRef("quest", id, plugin, null, null); }
        }
        else if (p.Global is { Length: > 0 } g) r.Progress = Form("global", g, null, null, r, plugins);
        else if (p.Faction is { Length: > 0 } f)
        {
            if (p.Of == null || !spec.Roles.ContainsKey(p.Of)) r.Errors.Add("progress: a faction rank needs 'of' = the role whose rank is read");
            r.Progress = Form("faction", f, p.Of, null, r, plugins);
        }
        else if (p.Storage is { Length: > 0 } key)
        {
            if (p.Of != null && !spec.Roles.ContainsKey(p.Of)) r.Errors.Add($"progress: 'of' role '{p.Of}' does not exist");
            r.Progress = new ChronicleProgressRef("storage", 0, null, p.Of, key);
        }

        // start
        if (spec.Start is { Length: > 0 } s)
        {
            if (s.Trim().Equals("running", StringComparison.OrdinalIgnoreCase))
            {
                if (quest == null) r.Errors.Add("start 'running' needs a quest as progress");
                r.Start = ("running", 0);
            }
            else if (StartRe.Match(s) is { Success: true } m) r.Start = (Ops[m.Groups[1].Value], int.Parse(m.Groups[2].Value));
            else r.Errors.Add($"start '{s}': running | == N | != N | >= N | <= N | > N | < N");
        }
        foreach (var a in spec.StartedBy.Where(a => !actions.ContainsKey(a))) r.Warnings.Add($"started_by: no action '{a}' in this setup");
        if (spec.Start == null && spec.StartedBy.Count == 0) r.Warnings.Add("nothing opens this chain: no start condition and no started_by bridge action");
        if (spec.Start == null && spec.StartedBy.Count > 0) r.Notes.Add("opened by bridges only");
        if (spec.Start != null)
            foreach (var (name, role) in spec.Roles.Where(x => x.Value.Source == "bridge"))
                r.Warnings.Add($"role {name} is filled by the opening bridge, but the clock can open this chain itself - the role stays empty then");

        // stages
        if (spec.Stages.Count == 0) r.Errors.Add("no stages");
        foreach (var g2 in spec.Stages.GroupBy(x => x.Value).Where(g2 => g2.Count() > 1)) r.Errors.Add($"stage {g2.Key} is listed twice");
        foreach (var st2 in spec.Stages)
        {
            if (string.IsNullOrWhiteSpace(st2.Meaning)) r.Errors.Add($"stage {st2.Value}: no meaning");
            if (st2.End is { } e && e is not ("success" or "failure")) r.Errors.Add($"stage {st2.Value}: end '{e}' is not success | failure");
            if (quest != null && quest.Stages.Count > 0 && !quest.Stages.Contains(st2.Value))
                r.Warnings.Add($"stage {st2.Value} is not a stage of {quest.EditorId} ({string.Join(", ", quest.Stages)})");
            if (st2.Advance is { } adv && adv.StartsWith("ai:") && !actions.ContainsKey(adv[3..])) r.Warnings.Add($"stage {st2.Value}: advance '{adv}' names no action in this setup");
        }
        if (quest != null && quest.Stages.Count > 0)
        {
            var missing = quest.Stages.Where(v => spec.Stages.All(x => x.Value != v)).ToList();
            if (missing.Count > 0) r.Notes.Add($"{quest.EditorId} stages without a meaning here (shown as 'stage N'): {string.Join(", ", missing)}");
        }
        if (!spec.Stages.Any(x => x.End != null) && p.Quest == null) r.Warnings.Add("no end stage, and the progress is not a quest (which ends when it stops): instances never close");

        // repeat, presence
        if (spec.Repeat.Mode is not ("once" or "sequence" or "parallel")) r.Errors.Add($"repeat mode '{spec.Repeat.Mode}': once | sequence | parallel");
        if (spec.Repeat.Max < 1) r.Errors.Add("repeat max must be at least 1");
        if (spec.Repeat.CooldownDays < 0) r.Errors.Add("repeat cooldown_days cannot be negative");
        if (spec.LapseHours < 0) r.Errors.Add("lapse_hours cannot be negative");
        foreach (var old in spec.RenamedFrom)
        {
            if (!ChronicleSpecs.ValidId(old)) r.Errors.Add($"renamed_from '{old}' is not a type id");
            else if (types.Contains(old)) r.Errors.Add($"renamed_from '{old}' is still a type in the catalogue - two entries would claim its instances");
        }
        if (spec.StartedBy.Count > 0 && spec.LapseHours == 0)
            r.Warnings.Add("bridges open this chain but lapse_hours is 0: an instance the mod never gets under way stays open");
        if (spec.Presence is not ("together" or "remote")) r.Errors.Add($"presence '{spec.Presence}': together | remote");

        // the clock's questions
        if (spec.Due.Count > 0 && spec.Owner == null) r.Errors.Add("due rules need an owner (the role whose AI decides)");
        var dueIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in spec.Due)
        {
            var at = $"due {d.Id}";
            if (!Ident.IsMatch(d.Id)) r.Errors.Add($"{at}: id is lowercase letters, digits, '_'");
            if (!dueIds.Add(d.Id)) r.Errors.Add($"{at}: two due rules have this id");
            if (spec.Stages.All(x => x.Value != d.Stage)) r.Errors.Add($"{at}: stage {d.Stage} is not one of the stages");
            if (d.Hours <= 0) r.Errors.Add($"{at}: hours must be more than 0");
            if (string.IsNullOrWhiteSpace(d.Question)) r.Errors.Add($"{at}: no question");
            if (d.Options.Count < 2) r.Errors.Add($"{at}: needs at least two options");
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var offered = new List<string>();
            foreach (var o in d.Options)
            {
                if (!Ident.IsMatch(o.Key)) r.Errors.Add($"{at}: option key '{o.Key}' is lowercase letters, digits, '_'");
                if (!keys.Add(o.Key)) r.Errors.Add($"{at}: option '{o.Key}' twice");
                if (string.IsNullOrWhiteSpace(o.Text)) r.Errors.Add($"{at}: option '{o.Key}' has no text");
                if (o.Text.Contains('\n')) r.Errors.Add($"{at}: option '{o.Key}' text must be one line");
                if (o.Action is { Length: > 0 } act)
                {
                    if (!actions.TryGetValue(act, out var by)) r.Errors.Add($"{at}: option '{o.Key}' runs '{act}', which is no action in this setup");
                    else if (by.StartsWith("bridge:") && !by[7..].Equals(spec.Plugin, StringComparison.OrdinalIgnoreCase) && !o.Handoff)
                        r.Warnings.Add($"{at}: option '{o.Key}' runs a bridge into {by[7..]} - a hand-off: mark it handoff: true (offered only once tested)");
                }
                if (o.Handoff && !o.Tested) r.Notes.Add($"{at}: hand-off '{o.Key}' is not offered until it has been tested in game (tested: true)");
                else offered.Add(o.Key);
            }
            if (offered.Count < 2) r.Warnings.Add($"{at}: fewer than two options are offered - the question is not asked");
            r.Offered[d.Id] = offered;
        }
        foreach (var n in spec.Next)
        {
            if (!types.Contains(n.Type)) r.Warnings.Add($"next: type '{n.Type}' is not in the catalogue");
            if (n.Via is { Length: > 0 } v && !actions.ContainsKey(v)) r.Warnings.Add($"next {n.Type}: via '{v}' names no action in this setup");
        }

        if (hc != null) VerifyAliases(r, hc);
        else if (r.Roles.Any(x => x.Source == "alias")) r.Notes.Add("alias names not verified (houseCARL not used)");
        if (r.Errors.Count > 0) r.Status = "broken";
        return r;
    }

    private static ChronicleProgressRef? Form(string kind, string token, string? of, string? key, ChronicleResult r, HashSet<string> plugins)
    {
        var m = FormToken.Match(token.Trim());
        if (!m.Success) { r.Errors.Add($"progress {kind}: '{token}' is not form:XXXXXX:Plugin.esp"); return null; }
        if (!plugins.Contains(m.Groups[2].Value)) r.Errors.Add($"progress {kind}: {m.Groups[2].Value} is not loaded");
        return new ChronicleProgressRef(kind, Convert.ToInt32(m.Groups[1].Value, 16), m.Groups[2].Value, of, key);
    }

    public static (int Id, string Plugin) Split(string formKey)
    {
        var c = formKey.IndexOf(':');
        return (Convert.ToInt32(formKey[..c], 16), formKey[(c + 1)..]);
    }

    private static void VerifyAliases(ChronicleResult r, HouseCarlClient hc)
    {
        var ids = r.Roles.Where(x => x.Source == "alias").Select(x => $"{x.QuestId:X6}:{x.QuestPlugin}").Distinct().ToList();
        if (r.Progress is { Kind: "global" or "faction" } pr) ids.Add($"{pr.Id:X6}:{pr.Plugin}");
        if (ids.Count == 0) return;
        JsonNode? res;
        try
        {
            res = JsonNode.Parse(hc.CallTool("housecarl_records", new JsonObject
            {
                ["formids"] = new JsonArray(ids.Select(x => (JsonNode)x).ToArray()),
                ["project"] = new JsonObject { ["form"] = "fields", ["fields"] = new JsonArray("EditorID", "Aliases[*].Name") },
                ["format"] = "json",
            }));
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            r.Warnings.Add("houseCARL could not verify alias names and forms: " + e.Message);
            return;
        }
        var byId = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var rec in res?["records"]?.AsArray() ?? [])
            if (rec?["formid"]?.GetValue<string>() is { } id) byId[id] = rec;
        foreach (var role in r.Roles.Where(x => x.Source == "alias"))
        {
            if (!byId.TryGetValue($"{role.QuestId:X6}:{role.QuestPlugin}", out var rec)) continue;
            var aliases = (rec["fields"]?.AsArray() ?? []).Where(x => x?["path"]?.GetValue<string>()?.StartsWith("Aliases[") == true && x["value"] != null)
                .Select(x => x!["value"]!.GetValue<string>()).ToList();
            if (!aliases.Contains(role.Alias!, StringComparer.OrdinalIgnoreCase))
                r.Errors.Add($"role {role.Name}: quest {role.QuestEditorId} has no alias '{role.Alias}' (aliases: {string.Join(", ", aliases)})");
        }
        if (r.Progress is { Kind: "global" or "faction" } pf)
        {
            var key = $"{pf.Id:X6}:{pf.Plugin}";
            if (!byId.TryGetValue(key, out var rec) || rec["error"] != null) r.Errors.Add($"progress {pf.Kind}: {key} - {rec?["error"]?.GetValue<string>() ?? "not found"}");
            else if (rec["type"]?.GetValue<string>() is { } type && !type.StartsWith(pf.Kind == "global" ? "Global" : "Faction", StringComparison.OrdinalIgnoreCase))
                r.Errors.Add($"progress {pf.Kind}: {key} ({rec["editorid"]?.GetValue<string>()}) is a {type}");
        }
    }
}
