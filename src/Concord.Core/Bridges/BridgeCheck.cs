using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.HouseCarl;
using Concord.Core.Map;
using Concord.Core.SkyrimNet;

namespace Concord.Core.Bridges;

/// <summary>A resolved call target: the function as compiled (parents searched), and how the bridge reaches the instance.
/// On: global | quest | alias. Quest = the quest's FormKey ("XXXXXX:Plugin.esp").</summary>
public sealed record BridgeTarget(string Script, string Owner, PexFunction Function, string On, string? QuestEditorId,
    string? QuestForm, string? Alias);

/// <summary>One spec checked against the load order. Status: ready | not applicable (the target plugin is not loaded) |
/// broken (an error below) | unreadable (the YAML did not parse).</summary>
public sealed class BridgeResult
{
    public required BridgeSpec Spec { get; init; }
    public required string File { get; init; }
    public required string Source { get; init; }
    public string Script => BridgeSpecs.ScriptName(Spec);
    public string Status { get; set; } = "ready";
    public string? Mod { get; set; }
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
    /// <summary>Things worth knowing that are not problems (guards skipped because their plugin is absent...).</summary>
    public List<string> Notes { get; } = [];
    /// <summary>Quest EditorID -> FormKey.</summary>
    public Dictionary<string, string> Quests { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>"script.function.on" (lowercase) -> target.</summary>
    public Dictionary<string, BridgeTarget> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Action name -> its guards.</summary>
    public Dictionary<string, List<BridgeGuardRef>> Guards { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Action name -> the SkyrimNet eligibility conditions it gets (guards first, then its own; conditions
    /// whose plugin is not loaded left out).</summary>
    public Dictionary<string, List<BridgeCondition>> Eligibility { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Form tokens the spec uses ("XXXXXX:Plugin.esp") -> the record type houseCARL reported (null = not checked).</summary>
    public Dictionary<string, string?> Forms { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Form -> the record type the spec expects it to be (Faction, Global...).</summary>
    public Dictionary<string, string> FormKinds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool Ready => Status == "ready";

    public static string Key(CallStep c) => $"{c.Script}.{c.Function}.{c.On}".ToLowerInvariant();
}

/// <summary>Checks bridge specs against the load order (stage S9): the target plugin is loaded, every quest, script,
/// function (exact signature, parents included), alias, form and mod-event listener the spec names exists, the arguments
/// fit the parameters, the guards resolve, eligibility decorators are registered, and no action name collides with an
/// action SkyrimNet already has. Optionally verifies forms and alias names with houseCARL (the live MO2 order).</summary>
public static class BridgeCheck
{
    /// <summary>SkyrimNet 0.28 turn-taking: a react tell (DirectNarration) is a reason to speak that waits for its turn, and
    /// lines that arrive together are merged into one turn - so one action gets one reaction, however many it asks for.</summary>
    public static string? TurnWarning(BridgeAction a) =>
        a.Do.Count(s => s.Tell is { React: true }) is var n and > 1
            ? $"{n} tells with react: true - SkyrimNet 0.28 merges lines that arrive together into one turn, so the speaker reacts once; " +
              "keep one react: true (the line to answer) and make the others react: false (stored facts)"
            : null;

    public static readonly HashSet<string> ParamTypes = new(StringComparer.OrdinalIgnoreCase) { "actor", "string", "int", "float", "bool", "choice" };
    private static readonly HashSet<string> Operators = ["==", "!=", ">", "<", ">=", "<=", "contains", "not_contains", "is_null",
        "is_not_null", "is_empty", "is_not_empty"];
    /// <summary>Names a parameter cannot have: Papyrus keywords, the types it would collide with (silent biter: a type
    /// name used as an identifier reads as "variable X is undefined"), and the bridge's own locals.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "speaker", "player", "akspeaker", "akplayer", "self", "parent", "none", "true", "false", "if", "else", "elseif", "endif",
        "while", "endwhile", "return", "function", "endfunction", "event", "endevent", "property", "endproperty", "auto",
        "autoreadonly", "global", "native", "new", "as", "length", "state", "endstate", "scriptname", "extends", "import",
        "hidden", "conditional", "int", "float", "bool", "string", "var", "form", "actor", "quest", "alias", "faction", "key",
        "objectreference", "referencealias", "globalvariable", "game", "debug", "utility", "math", "cell", "location",
    };
    private static readonly Regex ActionName = new("^[A-Za-z][A-Za-z0-9_]{2,63}$");
    private static readonly Regex Ident = new("^[A-Za-z][A-Za-z0-9_]{0,40}$");
    private static readonly Regex FormToken = new("^form:([0-9A-Fa-f]{1,6}):(.+\\.(?:esp|esm|esl))$", RegexOptions.IgnoreCase);
    private static readonly Regex Placeholder = new("\\{([A-Za-z_][A-Za-z0-9_]*)\\}");

    /// <param name="existingActions">Action names SkyrimNet already has (files and runtime), Concord's own layer excluded.</param>
    /// <param name="hc">houseCARL, to verify forms and alias names; null = those checks are reported as not done.</param>
    /// <param name="chronicleTypes">Chronicle catalogue type id -> its role names (for chronicle steps).</param>
    /// <summary>The checks that need only the active plugins: the spec's own fields, and "unreadable" / "not applicable",
    /// which end the check (done). R2: 'bridge status' answers from these alone when every spec ends here.</summary>
    public static (BridgeResult Result, bool Done) Precheck(BridgeSpec spec, string file, string source, IReadOnlySet<string> activePlugins)
    {
        var r = new BridgeResult { Spec = spec, File = file, Source = source };
        if (spec.Id.StartsWith('!')) { r.Status = "unreadable"; r.Errors.Add(spec.Title); return (r, true); }
        if (!BridgeSpecs.ValidId(spec.Id)) r.Errors.Add($"id '{spec.Id}': lowercase letters, digits, '.', '_', '-', starting with a letter");
        if (string.IsNullOrWhiteSpace(spec.Why)) r.Warnings.Add("no 'why': say which job decision or switched-off feature this bridge serves");
        if (spec.Actions.Count == 0) r.Errors.Add("no actions");
        // a draft from 'bridge draft' leaves what Claude judges as TODO: it is never built that way
        if (File.Exists(file) && BridgeDrafts.HasTodo(File.ReadAllText(file)))
            r.Errors.Add("the spec still has TODO fields - write the title, descriptions, when the AI may use it, the parameters' meaning and the test");
        if (string.IsNullOrWhiteSpace(spec.Plugin)) r.Errors.Add("no target plugin");
        else if (!activePlugins.Contains(spec.Plugin))
        {
            r.Status = "not applicable";
            r.Notes.Add($"{spec.Plugin} is not loaded in this profile");
            return (r, true);
        }
        return (r, false);
    }

    public static BridgeResult Run(BridgeSpec spec, string file, string source, MapContext ctx, BridgeGuardsFile guards,
        SnLog? log, IReadOnlySet<string> existingActions, HouseCarlClient? hc, IReadOnlyDictionary<string, List<string>>? chronicleTypes = null)
    {
        var plugins = ctx.Plugins.Where(p => p.Active).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (r, done) = Precheck(spec, file, source, plugins);
        if (done) return r;
        bool Loaded(string p) => plugins.Contains(p);
        r.Mod = ctx.ModOfPlugin.GetValueOrDefault(spec.Plugin);

        var quests = ctx.Quests.Where(q => q.EditorId != null).GroupBy(q => q.EditorId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        string? Quest(string editorId, string where)
        {
            if (quests.TryGetValue(editorId, out var q)) return r.Quests[editorId] = q.FormId;
            r.Errors.Add($"{where}: quest '{editorId}' is not in the load order");
            return null;
        }

        // the compatibility contract
        foreach (var q in spec.Requires.Quests) Quest(q, "requires");
        foreach (var sig in spec.Requires.Functions) CheckSignature(sig, ctx, r);
        var modScripts = ctx.ScriptSummaries.Where(s => r.Mod != null && s.Layer.Equals(r.Mod, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var ev in spec.Requires.EventsListened)
            if (!modScripts.Any(s => s.Listens.Contains(ev, StringComparer.OrdinalIgnoreCase)))
                r.Errors.Add($"requires: no script of {r.Mod} listens for the mod event '{ev}' (RegisterForModEvent)");
        foreach (var (form, kind) in spec.Requires.Forms) AddForm("form:" + form, "requires", r, Loaded, kind);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in spec.Actions)
        {
            var at = string.IsNullOrEmpty(a.Name) ? "(unnamed action)" : a.Name;
            if (TurnWarning(a) is { } tw) r.Warnings.Add($"{at}: {tw}");
            if (!ActionName.IsMatch(a.Name)) r.Errors.Add($"{at}: action names are 3-64 letters, digits or '_', starting with a letter");
            if (!names.Add(a.Name)) r.Errors.Add($"{at}: two actions have this name");
            if (existingActions.Contains(a.Name)) r.Errors.Add($"{at}: SkyrimNet already has an action of this name - pick another");
            if (string.IsNullOrWhiteSpace(a.Description)) r.Errors.Add($"{at}: no description - the model cannot tell when to use it");
            if (a.Do.Count == 0) r.Errors.Add($"{at}: no steps ('do')");
            if (a.Priority is < 0 or > 10) r.Warnings.Add($"{at}: priority {a.Priority} is outside SkyrimNet's usual 0-10");

            // guards and eligibility
            var skipped = new List<string>();
            r.Guards[a.Name] = BridgeGuards.For(a, guards, Loaded, r.Errors, skipped);
            r.Notes.AddRange(skipped);
            var conditions = r.Guards[a.Name].SelectMany(g => g.Guard.Conditions).Concat(a.Eligibility).ToList();
            foreach (var c in conditions) CheckCondition(c, at, r, log, Loaded);
            r.Eligibility[a.Name] = conditions.Where(c => c.RequiresPlugin == null || Loaded(c.RequiresPlugin)).ToList();

            // parameters
            var pnames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in a.Params)
            {
                if (!Ident.IsMatch(p.Name) || Reserved.Contains(p.Name)) r.Errors.Add($"{at}: parameter name '{p.Name}' is not usable (a Papyrus keyword, type or bridge local)");
                // any script type collides too ("cannot name a variable the same as a known type", e.g. Action)
                else if (ctx.Scripts.Exists(p.Name)) r.Errors.Add($"{at}: parameter name '{p.Name}' is also a script type in this load order - Papyrus refuses it");
                if (!pnames.Add(p.Name)) r.Errors.Add($"{at}: two parameters are called '{p.Name}'");
                if (!ParamTypes.Contains(p.Type)) r.Errors.Add($"{at}: parameter '{p.Name}' has type '{p.Type}' (actor | string | int | float | bool | choice)");
                if (string.IsNullOrWhiteSpace(p.Description)) r.Warnings.Add($"{at}: parameter '{p.Name}' has no description for the model");
                if (p.Type.Equals("choice", StringComparison.OrdinalIgnoreCase))
                {
                    if (p.Options.Count < 2) r.Errors.Add($"{at}: choice '{p.Name}' needs at least two options");
                    var kinds = p.Options.Values.Select(v => ValueKind(v)).Distinct().ToList();
                    if (kinds.Count > 1) r.Errors.Add($"{at}: the options of '{p.Name}' mix value types ({string.Join(", ", kinds)})");
                    foreach (var v in p.Options.Values.Where(v => v.StartsWith("form:", StringComparison.OrdinalIgnoreCase))) AddForm(v, at, r, Loaded, null);
                    foreach (var k in p.Options.Keys.Where(k => k.Contains('"') || k.Contains('\\'))) r.Errors.Add($"{at}: option '{k}' contains a quote or backslash");
                }
                else if (p.Options.Count > 0) r.Warnings.Add($"{at}: options on '{p.Name}' are ignored (only a choice has options)");
                if (p.Optional && p.Type.Equals("choice", StringComparison.OrdinalIgnoreCase) && (p.Default == null || !p.Options.ContainsKey(p.Default)))
                    r.Errors.Add($"{at}: optional choice '{p.Name}' needs a default that is one of its options");
                if (p.Optional && p.Type.Equals("actor", StringComparison.OrdinalIgnoreCase))
                    r.Notes.Add($"{at}: optional actor '{p.Name}' may arrive as None - steps that use it must allow that");
                if (!p.Optional && p.Default != null) r.Warnings.Add($"{at}: '{p.Name}' has a default but is not optional (the default is ignored)");
                if (p.Default != null && p.Type.ToLowerInvariant() is "int" or "float" or "bool" && !Fits(ValueKind(p.Default), p.Type))
                    r.Errors.Add($"{at}: default '{p.Default}' of '{p.Name}' is not a {p.Type}");
            }

            string? Arg(string token, string where) => TokenType(token, a, where, r, Loaded);

            foreach (var u in a.Unless)
            {
                var t = Target(u.Call, at + " unless", ctx, r, quests, Quest, Arg);
                if (t == null) continue;
                var ret = t.Function.Returns.ToLowerInvariant();
                if (ret is not ("bool" or "int" or "string" or "float")) r.Errors.Add($"{at}: unless {t.Owner}.{t.Function.Name} returns {t.Function.Returns}, not a value to compare");
                else if (ValueKind(u.Value) is var vk && !Fits(vk, ret)) r.Errors.Add($"{at}: unless compares {t.Function.Returns} with '{u.Value}' ({vk})");
                if (string.IsNullOrWhiteSpace(u.Why)) r.Warnings.Add($"{at}: an unless check has no 'why'");
            }

            var i = 0;
            foreach (var s in a.Do)
            {
                i++;
                var where = $"{at} step {i}";
                var set = new object?[] { s.Call, s.ModEvent, s.SetStage, s.StartQuest, s.StopQuest, s.SetFactionRank, s.SetGlobal, s.Tell, s.Chronicle }.Count(x => x != null);
                if (set != 1) { r.Errors.Add($"{where}: a step is exactly one of call, mod_event, set_stage, start_quest, stop_quest, set_faction_rank, set_global, tell, chronicle"); continue; }
                if (s.Call != null) Target(s.Call, where, ctx, r, quests, Quest, Arg);
                else if (s.ModEvent is { } me)
                {
                    if (string.IsNullOrWhiteSpace(me.Name)) r.Errors.Add($"{where}: mod_event needs a name");
                    if (Arg(me.Sender, where) is { } st && st != "Actor" && st != "Form") r.Errors.Add($"{where}: the sender must be an actor or a form ({me.Sender} is {st})");
                    if (me.Str != "" && Arg(me.Str, where) is { } ss && !Fits(ss, "string")) r.Errors.Add($"{where}: str '{me.Str}' is {ss}");
                    if (Arg(me.Num, where) is { } ns && !Fits(ns, "float")) r.Errors.Add($"{where}: num '{me.Num}' is {ns}, not a number");
                    var listeners = ctx.ScriptSummaries.Where(x => x.Listens.Contains(me.Name, StringComparer.OrdinalIgnoreCase)).ToList();
                    if (listeners.Count == 0) r.Errors.Add($"{where}: no script in the load order listens for the mod event '{me.Name}'");
                    else if (!listeners.Any(x => x.Layer.Equals(r.Mod, StringComparison.OrdinalIgnoreCase)))
                        r.Warnings.Add($"{where}: '{me.Name}' is heard only by {string.Join(", ", listeners.Select(x => x.Layer).Distinct())}, not by {r.Mod}");
                }
                else if (s.SetStage is { } ss2)
                {
                    if (Quest(ss2.Quest, where) != null && quests[ss2.Quest].Stages.Count > 0 && !quests[ss2.Quest].Stages.Contains(ss2.Stage))
                        r.Warnings.Add($"{where}: quest {ss2.Quest} has no stage {ss2.Stage} (stages: {string.Join(", ", quests[ss2.Quest].Stages)})");
                }
                else if (s.StartQuest is { } sq) Quest(sq, where);
                else if (s.StopQuest is { } tq) Quest(tq, where);
                else if (s.SetFactionRank is { } fr)
                {
                    if (Arg(fr.Actor, where) is { } t && t != "Actor") r.Errors.Add($"{where}: set_faction_rank needs an actor ({fr.Actor} is {t})");
                    if (!fr.Faction.StartsWith("form:", StringComparison.OrdinalIgnoreCase)) r.Errors.Add($"{where}: faction must be form:XXXXXX:Plugin.esp");
                    else AddForm(fr.Faction, where, r, Loaded, "Faction");
                    if (Arg(fr.Rank, where) is { } rk && rk != "Int") r.Errors.Add($"{where}: rank '{fr.Rank}' is {rk}, not Int");
                }
                else if (s.SetGlobal is { } sg)
                {
                    if (!sg.Global.StartsWith("form:", StringComparison.OrdinalIgnoreCase)) r.Errors.Add($"{where}: global must be form:XXXXXX:Plugin.esp");
                    else AddForm(sg.Global, where, r, Loaded, "Global");
                    if (Arg(sg.Value, where) is { } vt && !Fits(vt, "float")) r.Errors.Add($"{where}: value '{sg.Value}' is {vt}, not a number");
                }
                else if (s.Tell is { } tell)
                {
                    if (string.IsNullOrWhiteSpace(tell.Text)) r.Errors.Add($"{where}: tell needs a text");
                    if (tell.Text.IndexOfAny(['"', '\\', '\n', '\r']) >= 0) r.Errors.Add($"{where}: tell text cannot contain quotes, backslashes or line breaks");
                    foreach (Match m in Placeholder.Matches(tell.Text))
                    {
                        var n = m.Groups[1].Value;
                        if (n is not ("speaker" or "player") && !a.Params.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
                            r.Errors.Add($"{where}: tell names {{{n}}}, which is not speaker, player or a parameter");
                    }
                    if (tell.To is { Length: > 0 } to && Arg(to, where) is { } tt && tt != "Actor") r.Errors.Add($"{where}: tell 'to' must be an actor ({to} is {tt})");
                }
                else if (s.Chronicle is { } ch)
                {
                    if (ch.Op is not ("open" or "note")) r.Errors.Add($"{where}: chronicle op '{ch.Op}' is not open | note");
                    if (chronicleTypes == null || !chronicleTypes.TryGetValue(ch.Type, out var roles))
                        r.Errors.Add($"{where}: chronicle type '{ch.Type}' is not in the catalogue (concord chronicle status)");
                    else if (!roles.Contains(ch.Role, StringComparer.OrdinalIgnoreCase))
                        r.Errors.Add($"{where}: chronicle type {ch.Type} has no role '{ch.Role}' (roles: {string.Join(", ", roles)})");
                    if (ch.Op == "note" && string.IsNullOrWhiteSpace(ch.Text)) r.Errors.Add($"{where}: a chronicle note needs a text");
                    if (ch.Text.IndexOfAny(['"', '\\', '\n', '\r', '|']) >= 0) r.Errors.Add($"{where}: chronicle text cannot contain quotes, backslashes, '|' or line breaks");
                    foreach (Match m in Placeholder.Matches(ch.Text))
                        if (m.Groups[1].Value is not ("speaker" or "player") && !a.Params.Any(p => p.Name.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)))
                            r.Errors.Add($"{where}: chronicle text names {{{m.Groups[1].Value}}}, which is not speaker, player or a parameter");
                }
            }
            if (a.EventString != null && a.EventString.Contains("{{") && !a.EventString.Contains("}}")) r.Errors.Add($"{at}: event_string has an unclosed {{{{");
        }

        if (hc != null) VerifyWithHouseCarl(r, hc);
        else if (r.Forms.Count > 0 || r.Targets.Values.Any(t => t.Alias != null))
            r.Notes.Add("forms and alias names not verified (run 'concord bridge check' with houseCARL available)");
        if (r.Errors.Count > 0) r.Status = "broken";
        return r;
    }

    /// <summary>Checks a call / unless target: the script and function exist (parents included), the arguments fit, and
    /// the instance can be reached the way 'on' says.</summary>
    private static BridgeTarget? Target(CallStep c, string where, MapContext ctx, BridgeResult r,
        Dictionary<string, Extract.QuestRecord> quests, Func<string, string, string?> quest, Func<string, string, string?> arg)
    {
        if (string.IsNullOrWhiteSpace(c.Script) || string.IsNullOrWhiteSpace(c.Function)) { r.Errors.Add($"{where}: call needs script and function"); return null; }
        if (!Ident.IsMatch(c.Script) || !Ident.IsMatch(c.Function)) { r.Errors.Add($"{where}: '{c.Script}.{c.Function}' is not a Papyrus name"); return null; }
        if (!ctx.Scripts.Exists(c.Script)) { r.Errors.Add($"{where}: script '{c.Script}' is not in the load order"); return null; }
        var (f, owner) = FindFunction(ctx, c.Script, c.Function);
        if (f == null) { r.Errors.Add($"{where}: {c.Script} has no function '{c.Function}' (parents included)"); return null; }
        if (f.Params.Count != c.Args.Count)
            r.Errors.Add($"{where}: {owner}.{f.Name} takes {f.Params.Count} argument(s) ({string.Join(", ", f.Params.Select(p => p.Type + " " + p.Name))}), the step gives {c.Args.Count} - pass every one (defaults are not read from compiled scripts)");
        else
            for (var k = 0; k < c.Args.Count; k++)
                if (arg(c.Args[k], where) is { } t && !Fits(t, f.Params[k].Type))
                    r.Errors.Add($"{where}: argument {k + 1} '{c.Args[k]}' is {t}; {owner}.{f.Name} wants {f.Params[k].Type} {f.Params[k].Name}");

        string? qEditor = null, qForm = null, alias = null;
        var on = c.On.Trim();
        if (on.Equals("global", StringComparison.OrdinalIgnoreCase))
        {
            if (!f.Global) r.Errors.Add($"{where}: {owner}.{f.Name} is not global - say on: quest:<EditorID> or alias:<Quest>/<Alias>");
        }
        else if (on.StartsWith("quest:", StringComparison.OrdinalIgnoreCase) || on.StartsWith("alias:", StringComparison.OrdinalIgnoreCase))
        {
            var isAlias = on.StartsWith("alias:", StringComparison.OrdinalIgnoreCase);
            var rest = on[6..];
            if (isAlias)
            {
                var slash = rest.IndexOf('/');
                if (slash <= 0 || slash == rest.Length - 1) { r.Errors.Add($"{where}: on: alias:<QuestEditorID>/<AliasName>"); return null; }
                alias = rest[(slash + 1)..];
                rest = rest[..slash];
            }
            qEditor = rest;
            qForm = quest(rest, where);
            if (f.Global) r.Warnings.Add($"{where}: {owner}.{f.Name} is global - 'on' is not needed (it is called as a global)");
            if (qForm != null && !f.Global)
            {
                var how = isAlias ? "alias" : "script";
                var att = ctx.Attachments.Where(x => x.Type == "Quest" && x.How == how && string.Equals(x.EditorId, rest, StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Script).ToList();
                if (!att.Any(s => s.Equals(c.Script, StringComparison.OrdinalIgnoreCase) || Extends(ctx, s, c.Script)))
                    r.Errors.Add($"{where}: {c.Script} is not attached to {(isAlias ? "an alias of " : "")}quest {rest}" +
                                 (att.Count > 0 ? $" (attached: {string.Join(", ", att.Distinct())})" : ""));
            }
        }
        else { r.Errors.Add($"{where}: on '{c.On}': global | quest:<EditorID> | alias:<QuestEditorID>/<AliasName>"); return null; }
        var t2 = new BridgeTarget(c.Script, owner, f, f.Global ? "global" : alias != null ? "alias" : "quest", qEditor, qForm, alias);
        r.Targets[BridgeResult.Key(c)] = t2;
        return t2;
    }

    /// <summary>"Script.Function(Type, Type)" with an optional " -> Ret": the function exists with exactly these types.</summary>
    private static void CheckSignature(string sig, MapContext ctx, BridgeResult r)
    {
        var m = Regex.Match(sig, @"^\s*(\w+)\.(\w+)\s*\(([^)]*)\)\s*(?:->\s*(\S+))?\s*$");
        if (!m.Success) { r.Errors.Add($"requires: '{sig}' is not Script.Function(Type, ...) [-> Ret]"); return; }
        var (script, fn) = (m.Groups[1].Value, m.Groups[2].Value);
        if (!ctx.Scripts.Exists(script)) { r.Errors.Add($"requires: script '{script}' is not in the load order"); return; }
        var (f, owner) = FindFunction(ctx, script, fn);
        if (f == null) { r.Errors.Add($"requires: {script} has no function '{fn}'"); return; }
        var want = m.Groups[3].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var have = f.Params.Select(p => p.Type).ToList();
        if (!want.SequenceEqual(have, StringComparer.OrdinalIgnoreCase))
            r.Errors.Add($"requires: {owner}.{fn} is ({string.Join(", ", have)}), the spec expects ({string.Join(", ", want)}) - the mod changed; re-check the bridge");
        if (m.Groups[4].Success && !m.Groups[4].Value.Equals(f.Returns, StringComparison.OrdinalIgnoreCase) &&
            !(m.Groups[4].Value.Equals("none", StringComparison.OrdinalIgnoreCase) && f.Returns.Equals("None", StringComparison.OrdinalIgnoreCase)))
            r.Errors.Add($"requires: {owner}.{fn} returns {f.Returns}, the spec expects {m.Groups[4].Value}");
    }

    private static void CheckCondition(BridgeCondition c, string at, BridgeResult r, SnLog? log, Func<string, bool> loaded)
    {
        if (c.RequiresPlugin != null && !loaded(c.RequiresPlugin)) { r.Notes.Add($"{at}: condition {c.Decorator} skipped - {c.RequiresPlugin} is not loaded"); return; }
        if (string.IsNullOrWhiteSpace(c.Decorator)) { r.Errors.Add($"{at}: an eligibility condition has no decorator"); return; }
        if (!Operators.Contains(c.Op)) r.Errors.Add($"{at}: comparison operator '{c.Op}' is not one SkyrimNet knows");
        if (log == null) r.Notes.Add($"{at}: decorator '{c.Decorator}' not verified (no SkyrimNet.log)");
        else if (!log.Decorators.ContainsKey(c.Decorator))
        {
            // Concord's own (the Chronicle registers them at every game load)
            if (c.Decorator.StartsWith("concord_", StringComparison.OrdinalIgnoreCase)) r.Notes.Add($"{at}: decorator '{c.Decorator}' is the Chronicle's (registered when it starts)");
            else r.Errors.Add($"{at}: eligibility decorator '{c.Decorator}' is not registered (SkyrimNet.log of the last session)");
        }
        if (c.Args.Count == 0) r.Warnings.Add($"{at}: {c.Decorator} has no arguments (currentActor / player)");
        foreach (var a in c.Args)
            if (log != null && log.MissingForms.TryGetValue(a, out var mf))
                r.Warnings.Add($"{at}: {c.Decorator} names {mf.Kind} '{a}', which SkyrimNet could not find last session");
    }

    private static void AddForm(string token, string where, BridgeResult r, Func<string, bool> loaded, string? kind)
    {
        var m = FormToken.Match(token);
        if (!m.Success) { r.Errors.Add($"{where}: '{token}' is not form:XXXXXX:Plugin.esp"); return; }
        var key = $"{Convert.ToInt32(m.Groups[1].Value, 16):X6}:{m.Groups[2].Value}";
        if (!loaded(m.Groups[2].Value)) r.Errors.Add($"{where}: {key} - {m.Groups[2].Value} is not loaded");
        r.Forms.TryAdd(key, null);
        if (kind != null) r.FormKinds[key] = kind;
    }

    /// <summary>The Papyrus type of an argument token, or null after reporting it.</summary>
    private static string? TokenType(string token, BridgeAction a, string where, BridgeResult r, Func<string, bool> loaded)
    {
        var t = token.Trim();
        if (t.Equals("speaker", StringComparison.OrdinalIgnoreCase) || t.Equals("player", StringComparison.OrdinalIgnoreCase)) return "Actor";
        if (t.StartsWith("form:", StringComparison.OrdinalIgnoreCase)) { AddForm(t, where, r, loaded, null); return "Form"; }
        if ((t.StartsWith('"') && t.EndsWith('"') && t.Length >= 2) || (t.StartsWith('\'') && t.EndsWith('\'') && t.Length >= 2))
        {
            if (t[1..^1].IndexOfAny(['"', '\\', '\n', '\r']) >= 0) { r.Errors.Add($"{where}: string '{t}' cannot contain quotes, backslashes or line breaks"); return null; }
            return "String";
        }
        if (t is "true" or "false" or "True" or "False") return "Bool";
        if (Regex.IsMatch(t, @"^-?\d+$")) return "Int";
        if (Regex.IsMatch(t, @"^-?\d+\.\d+$")) return "Float";
        var p = a.Params.FirstOrDefault(x => x.Name.Equals(t, StringComparison.OrdinalIgnoreCase));
        if (p == null) { r.Errors.Add($"{where}: '{t}' is not speaker, player, a parameter, a number, true/false, a quoted string or form:XXXXXX:Plugin.esp"); return null; }
        return p.Type.ToLowerInvariant() switch
        {
            "actor" => "Actor", "int" => "Int", "float" => "Float", "bool" => "Bool", "string" => "String",
            "choice" => ValueKind(p.Options.Values.FirstOrDefault() ?? "") switch { "Int" => "Int", "Float" => "Float", "Bool" => "Bool", "Form" => "Form", _ => "String" },
            _ => null,
        };
    }

    /// <summary>The type of a literal value (choice option values and unless values: a plain word is a string).</summary>
    public static string ValueKind(string v)
    {
        var t = v.Trim();
        if (t.StartsWith("form:", StringComparison.OrdinalIgnoreCase)) return "Form";
        if (t.Equals("true", StringComparison.OrdinalIgnoreCase) || t.Equals("false", StringComparison.OrdinalIgnoreCase)) return "Bool";
        if (Regex.IsMatch(t, @"^-?\d+$")) return "Int";
        if (Regex.IsMatch(t, @"^-?\d+\.\d+$")) return "Float";
        return "String";
    }

    /// <summary>Can a value of type 'have' be passed where 'want' is declared? Papyrus casts Int to Float, and anything to
    /// String and Bool, implicitly; a form token is cast to the declared object type.</summary>
    public static bool Fits(string have, string want)
    {
        var w = want.ToLowerInvariant();
        return have switch
        {
            "Actor" => w is "actor" or "objectreference" or "form",
            "Int" => w is "int" or "float" or "string" or "bool",
            "Float" => w is "float" or "string" or "bool",
            "Bool" => w is "bool" or "string",
            "String" => w is "string" or "bool",
            "Form" => w is not ("int" or "float" or "bool" or "string") && !w.EndsWith("[]"),
            _ => false,
        };
    }

    public static (PexFunction? F, string Owner) FindFunction(MapContext ctx, string script, string fn)
    {
        var seen = 0;
        for (var s = script; s != null && seen++ < 20;)
        {
            var pex = ctx.Scripts.Get(s);
            if (pex == null) break;
            var f = pex.Functions.FirstOrDefault(x => x.Name.Equals(fn, StringComparison.OrdinalIgnoreCase) && x.State is null or "");
            if (f != null) return (f, pex.Name);
            s = pex.Parent;
        }
        return (null, script);
    }

    /// <summary>Does 'child' extend 'ancestor' (through its compiled parents)?</summary>
    public static bool Extends(MapContext ctx, string child, string ancestor)
    {
        var seen = 0;
        for (var s = ctx.Scripts.Get(child)?.Parent; s != null && seen++ < 20; s = ctx.Scripts.Get(s)?.Parent)
            if (s.Equals(ancestor, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Forms: the record exists in the live order and has the expected type. Aliases: the quest has an alias of
    /// that name (houseCARL reads Aliases[*].Name).</summary>
    private static void VerifyWithHouseCarl(BridgeResult r, HouseCarlClient hc)
    {
        var forms = r.Forms.Keys.ToList();
        var aliasQuests = r.Targets.Values.Where(t => t.Alias != null && t.QuestForm != null).Select(t => t.QuestForm!).Distinct().ToList();
        var ids = forms.Concat(aliasQuests).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
            r.Warnings.Add("houseCARL could not verify forms and alias names: " + e.Message);
            return;
        }
        var byId = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var rec in res?["records"]?.AsArray() ?? [])
            if (rec?["formid"]?.GetValue<string>() is { } id) byId[id] = rec;
        foreach (var f in forms)
        {
            if (!byId.TryGetValue(f, out var rec) || rec["error"] != null) { r.Errors.Add($"form {f}: {rec?["error"]?.GetValue<string>() ?? "not found"}"); continue; }
            var type = rec["type"]?.GetValue<string>();
            r.Forms[f] = type;
            if (r.FormKinds.TryGetValue(f, out var want) && type != null &&
                !type.StartsWith(want, StringComparison.OrdinalIgnoreCase))
                r.Errors.Add($"form {f} ({rec["editorid"]?.GetValue<string>()}) is a {type}, not a {want}");
        }
        foreach (var t in r.Targets.Values.Where(t => t.Alias != null && t.QuestForm != null))
        {
            if (!byId.TryGetValue(t.QuestForm!, out var rec)) continue;
            var aliases = (rec["fields"]?.AsArray() ?? []).Where(x => x?["path"]?.GetValue<string>()?.StartsWith("Aliases[") == true && x["value"] != null)
                .Select(x => x!["value"]!.GetValue<string>()).ToList();
            if (!aliases.Contains(t.Alias!, StringComparer.OrdinalIgnoreCase))
                r.Errors.Add($"quest {t.QuestEditorId} has no alias '{t.Alias}' (aliases: {string.Join(", ", aliases)})");
        }
    }
}
