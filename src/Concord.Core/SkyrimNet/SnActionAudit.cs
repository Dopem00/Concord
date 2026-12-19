using System.Text;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Map;
using YamlDotNet.RepresentationModel;

namespace Concord.Core.SkyrimNet;

/// <summary>One action the AI can choose. Source: file (an actions\*.yaml record) | runtime (registered by a script or an
/// SKSE plugin; only SkyrimNet's log knows it). Active = the record's resolved activation; UserEnabled / Cooldown = the
/// user's own per-action settings (config\Actions.yaml).
/// Kind: action (runs Script.Function) | category (a menu node grouping the actions whose customCategory equals its own;
/// it has no execution target).</summary>
public sealed record SnActionInfo(string Name, string Source, string Kind, string? File, string? Layer, string? Category, bool Active,
    bool? UserEnabled, int? Cooldown, string? Quest, string? Script, string? Function, int Priority, List<string> Errors,
    List<string> Warnings, List<string> StaticArgs);

public sealed record SnSameFunction(string Target, List<string> Actions);

public sealed record SnScriptAction(string Name, string Mod, string Script, bool Seen);

public sealed class SnActionReport
{
    public List<SnActionInfo> Actions { get; set; } = [];
    /// <summary>Several actions run one Script.Function (variants with fixed arguments are fine; copies from two plugins are not).</summary>
    public List<SnSameFunction> SameFunction { get; set; } = [];
    public Dictionary<string, int> RuntimeByCategory { get; set; } = new();
    /// <summary>Actions the mods' scripts register at runtime (static SkyrimNetApi.RegisterAction* calls): name, mod,
    /// script, and whether last session's log shows it.</summary>
    public List<SnScriptAction> ScriptActions { get; set; } = [];
    /// <summary>The prompt audit's one-cause verdict on the last session (SnPromptReport.SessionCause), or null.</summary>
    public string? SessionCause { get; set; }
    public string Source { get; set; } = "";
}

/// <summary>Action hygiene (stage S8): every action file is checked against the load order the way SkyrimNet will use
/// it - the quest exists, the script is attached to it, the function exists with one parameter per mapping entry, the
/// eligibility decorators exist, no rule is silently ignored (required: false) - and duplicates are listed.
/// Format: SkyrimNet devkit WORKFLOW_ACTIONS.md.</summary>
public static class SnActionAudit
{
    private static readonly HashSet<string> Operators = ["==", "!=", ">", "<", ">=", "<=", "contains", "not_contains", "is_null",
        "is_not_null", "is_empty", "is_not_empty"];

    /// <param name="prompts">the prompt audit of the same run: its never-registered list and session cause explain an
    /// eligibility decorator the log lacks.</param>
    public static SnActionReport Run(SnState st, SnLog? log, MapContext ctx, IReadOnlySet<string> knownDecorators, SnPromptReport? prompts = null)
    {
        var r = new SnActionReport { SessionCause = prompts?.SessionCause };
        var user = UserConfig(ctx);
        var quests = ctx.Quests.Where(q => q.EditorId != null).GroupBy(q => q.EditorId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var attached = ctx.Attachments.Where(a => a.Type == "Quest" && a.EditorId != null)
            .Select(a => (a.EditorId!.ToLowerInvariant(), a.Script.ToLowerInvariant())).ToHashSet();
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in st.Entries.Where(e => e.Root == "actions"))
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            var map = Read(e.Winner);
            if (map == null)
            {
                r.Actions.Add(new SnActionInfo(Stem(e.Path), "file", "action", e.Display, e.Winner.Layer, null, e.Active, null, null, null, null, null, 0,
                    ["the file is not valid YAML: SkyrimNet skips it"], [], []));
                continue;
            }
            var name = S(map, "name") ?? Stem(e.Path);
            fileNames.Add(name);
            if (e.Note != null) errors.Add(e.Note);
            var quest = S(map, "questEditorId");
            var script = S(map, "scriptName");
            var fn = S(map, "executionFunctionName");
            var category = S(map, "customCategory") ?? S(map, "category");
            var mapping = map.Children.TryGetValue(new YamlScalarNode("parameterMapping"), out var pm) && pm is YamlSequenceNode ps
                ? ps.Children.OfType<YamlMappingNode>().ToList() : [];
            var statics = mapping.Where(m => S(m, "type") == "static").Select(m => S(m, "value") ?? "").ToList();
            if (string.IsNullOrWhiteSpace(S(map, "description"))) warnings.Add("no description: the model cannot tell when to use it");
            // a record with no execution target is a category node (its members carry the same customCategory)
            var isCategory = string.IsNullOrEmpty(quest) && string.IsNullOrEmpty(script) && string.IsNullOrEmpty(fn);
            if (isCategory) { quest = script = fn = null; }
            else if (string.IsNullOrEmpty(quest) || string.IsNullOrEmpty(script) || string.IsNullOrEmpty(fn))
                errors.Add("an action needs questEditorId, scriptName and executionFunctionName (a category has none of them)");
            else
            {
                if (!quests.ContainsKey(quest)) errors.Add($"quest '{quest}' is not in the load order");
                if (!ctx.Scripts.Exists(script)) errors.Add($"script '{script}' is not in the load order");
                else
                {
                    var (f, owner) = FindFunction(ctx, script, fn);
                    if (f == null) errors.Add($"{script} has no function '{fn}' (parents included)");
                    else
                    {
                        if (f.Params.Count != mapping.Count)
                            errors.Add($"{owner}.{fn} takes {f.Params.Count} parameter(s), the mapping gives {mapping.Count}: the call fails");
                        else if (mapping.Count > 0 && S(mapping[0], "type") == "speaker" && f.Params[0].Type.ToLowerInvariant() is not ("actor" or "objectreference" or "form"))
                            warnings.Add($"the speaker is passed as {f.Params[0].Type} ({f.Params[0].Name})");
                        if (!f.Global && quests.ContainsKey(quest) && !attached.Contains((quest.ToLowerInvariant(), script.ToLowerInvariant())) &&
                            !Inherits(ctx, quest, script, attached))
                            errors.Add($"{script} is not attached to quest {quest}: SkyrimNet calls the function on that quest's script");
                    }
                }
            }
            // eligibility: unknown decorators fail the check; required:false rules are ignored entirely
            if (map.Children.TryGetValue(new YamlScalarNode("eligibilityRules"), out var er) && er is YamlSequenceNode rules)
                foreach (var rule in rules.Children.OfType<YamlMappingNode>())
                {
                    if (S(rule, "required") is { } req && req.Equals("false", StringComparison.OrdinalIgnoreCase))
                        warnings.Add("an eligibility rule has required: false - SkyrimNet ignores such rules entirely");
                    if (!rule.Children.TryGetValue(new YamlScalarNode("conditions"), out var cs) || cs is not YamlSequenceNode conds) continue;
                    foreach (var c in conds.Children.OfType<YamlMappingNode>())
                    {
                        var d = S(c, "decoratorName");
                        if (d != null && knownDecorators.Count > 0 && !knownDecorators.Contains(d))
                        {
                            var nr = prompts?.NotRegistered.FirstOrDefault(n => n.Decorator == d);
                            if (nr != null && prompts!.SessionCause != null)
                                warnings.Add($"eligibility decorator '{d}' ({nr.Script}, {nr.Mod}) was not registered last session - that session ended early " +
                                             "(prompts.md: one cause for all), not proof the action is broken");
                            else if (nr != null)
                                errors.Add($"eligibility decorator '{d}' is registered by {nr.Script} ({nr.Mod}) but was not last session: the registering script did not run (prompts.md lists it too)");
                            else errors.Add($"eligibility decorator '{d}' is not registered (last session)");
                        }
                        var op = S(c, "comparisonOperator");
                        if (op != null && !Operators.Contains(op)) errors.Add($"comparison operator '{op}' is not one SkyrimNet knows");
                        if (c.Children.TryGetValue(new YamlScalarNode("arguments"), out var args) && args is YamlSequenceNode al && log != null)
                            foreach (var a in al.Children.OfType<YamlScalarNode>().Select(x => x.Value ?? ""))
                                if (log.MissingForms.TryGetValue(a, out var mf))
                                    warnings.Add($"eligibility names {mf.Kind} '{a}', which SkyrimNet could not find last session (x{mf.Count})");
                    }
                }
            var (ue, cd) = user.GetValueOrDefault(name);
            r.Actions.Add(new SnActionInfo(name, "file", isCategory ? "category" : "action", e.Display, e.Winner.Layer, category, e.Active, ue, cd,
                quest, script, fn, int.TryParse(S(map, "defaultPriority"), out var p) ? p : 5, errors, warnings, statics));
        }

        // actions registered at runtime (scripts' SkyrimNetApi.RegisterAction, SKSE plugins): only the log lists them
        if (log != null)
            foreach (var (name, cat) in log.Actions.Where(kv => !fileNames.Contains(kv.Key)))
            {
                r.RuntimeByCategory[cat] = r.RuntimeByCategory.GetValueOrDefault(cat) + 1;
                var (ue, cd) = user.GetValueOrDefault(name);
                r.Actions.Add(new SnActionInfo(name, "runtime", cat.Contains("SUB_CATEGORY") ? "category" : "action", null, null, cat, true, ue, cd,
                    null, null, null, 0, [], [], []));
            }

        // actions the scripts register themselves: seen in the log or not
        var logged = log?.Actions.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        foreach (var (mod, cat) in ctx.Catalogs.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            foreach (var x in cat.SkyrimNet.RuntimeRegistrations.Where(x => x.Kind.StartsWith("RegisterAction", StringComparison.OrdinalIgnoreCase) && !x.Name.StartsWith('<'))
                         .DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                r.ScriptActions.Add(new SnScriptAction(x.Name, mod, x.Script, logged.Contains(x.Name)));

        // members must point at a category that exists (a file category's customCategory / name, or one registered at
        // runtime); an action in a missing category is never offered
        var categories = r.Actions.Where(a => a.Kind == "category")
            .SelectMany(a => new[] { a.Category, a.Name }).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < r.Actions.Count; i++)
        {
            var a = r.Actions[i];
            if (a.Source != "file") continue;
            if (a.Kind == "action" && a.Category != null && !categories.Contains(a.Category))
                a.Errors.Add($"its category '{a.Category}' does not exist: the action is never offered");
            if (a.Kind == "category" && r.Actions.All(m => m == a || m.Kind != "action" || !string.Equals(m.Category, a.Category, StringComparison.OrdinalIgnoreCase)))
                a.Warnings.Add("no action file is in this category (members may be registered at runtime)");
        }
        r.Source = log != null ? $"{st.Entries.Count(e => e.Root == "actions")} action files; {log.Actions.Count} actions SkyrimNet registered last session ({log.Taken:yyyy-MM-dd HH:mm})"
                               : $"{st.Entries.Count(e => e.Root == "actions")} action files; no SkyrimNet.log - runtime actions unknown";

        foreach (var g in r.Actions.Where(a => a.Function != null).GroupBy(a => $"{a.Script}.{a.Function}".ToLowerInvariant()).Where(g => g.Count() > 1))
            r.SameFunction.Add(new SnSameFunction(g.First().Script + "." + g.First().Function,
                g.Select(a => $"{a.Name} ({a.Layer}{(a.StaticArgs.Count > 0 ? "; fixed: " + string.Join(", ", a.StaticArgs) : "")})").ToList()));
        return r;
    }

    public static string Render(SnActionReport r)
    {
        var sb = new StringBuilder();
        var files = r.Actions.Where(a => a.Source == "file").ToList();
        sb.AppendLine($"# SkyrimNet action audit - {r.Source}").AppendLine();
        sb.AppendLine($"- action files: {files.Count} - {files.Count(a => a.Kind == "action")} actions, {files.Count(a => a.Kind == "category")} categories " +
                      $"({files.Count(a => !a.Active)} switched off in the file or the dashboard, {files.Count(a => a.UserEnabled == false)} switched off in your action settings)");
        foreach (var g in files.GroupBy(a => a.Layer).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  - {g.Key}: {g.Count()}");
        var runtime = r.Actions.Where(a => a.Source == "runtime").ToList();
        sb.AppendLine($"- registered at runtime (in the log, no action file): {runtime.Count}" + (runtime.Count == 0 ? "" :
            $" ({string.Join(", ", r.RuntimeByCategory.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Value} {kv.Key}"))}) - " +
            string.Join(", ", runtime.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Select(a => a.Category == "?" ? a.Name + " (?)" : a.Name))));
        if (r.RuntimeByCategory.ContainsKey("?"))
            sb.AppendLine("  - `?` = SkyrimNet logged no \"Parsed category\" line before registering it: its category is not in the log (not an error)");
        if (r.ScriptActions.Count > 0)
        {
            var unseen = r.ScriptActions.Where(x => !x.Seen).ToList();
            sb.AppendLine($"- registered by the mods' scripts (SkyrimNetApi.RegisterAction): {r.ScriptActions.Count}, {r.ScriptActions.Count - unseen.Count} in last session's log");
            foreach (var g in unseen.GroupBy(x => x.Mod))
                sb.AppendLine($"  - not in the log: {g.Key} ({g.First().Script}): {string.Join(", ", g.Select(x => x.Name).Take(12))}{(g.Count() > 12 ? $" (+{g.Count() - 12})" : "")}" +
                              (r.SessionCause != null ? " - the session ended early (prompts.md)" : " - the registering script did not run last session"));
        }
        if (r.SessionCause != null) sb.AppendLine($"- last session: {r.SessionCause}");
        // only actions the AI can still pick: a switched-off action with a problem is already handled
        var bad = files.Where(a => a.Errors.Count > 0 && a.Active && a.UserEnabled != false).ToList();
        sb.AppendLine().AppendLine($"## Actions that cannot work ({bad.Count})");
        foreach (var a in bad.OrderBy(a => a.Layer).ThenBy(a => a.Name))
            sb.AppendLine($"- **{a.Name}** ({a.Layer}, `{a.File}`): {string.Join("; ", a.Errors)}");
        // one line per distinct warning, with the actions it applies to
        var warn = files.Where(a => a.Errors.Count == 0).SelectMany(a => a.Warnings.Distinct().Select(w => (w, a))).GroupBy(x => x.w).ToList();
        sb.AppendLine().AppendLine($"## Warnings ({warn.Count} kinds, {warn.SelectMany(g => g.Select(x => x.a)).Distinct().Count()} actions)");
        sb.AppendLine("A faction / effect SkyrimNet could not find usually belongs to a mod that is not installed: the check just fails, but it costs a lookup and a log line on every evaluation.");
        foreach (var g in warn.OrderByDescending(g => g.Count()))
            sb.AppendLine($"- {g.Key} - {g.Count()} action(s): {string.Join(", ", g.Select(x => $"{x.a.Name} ({x.a.Layer})").Take(8))}{(g.Count() > 8 ? $" (+{g.Count() - 8})" : "")}");
        // the same function from two plugins = a possible duplicate; within one plugin = variants with fixed arguments
        bool Cross(SnSameFunction s) => s.Actions.Select(x => x[(x.IndexOf('(') + 1)..].Split(';')[0].TrimEnd(')')).Distinct().Count() > 1;
        var cross = r.SameFunction.Where(Cross).ToList();
        sb.AppendLine().AppendLine($"## One function called by actions of different plugins ({cross.Count}) - a duplicate, or one plugin reusing the other's API (check which)");
        foreach (var s in cross) sb.AppendLine($"- `{s.Target}`: {string.Join("; ", s.Actions)}");
        sb.AppendLine().AppendLine($"Variants within one plugin (one function, fixed arguments): {r.SameFunction.Count - cross.Count} functions - by design.");
        var off = r.Actions.Where(a => a.UserEnabled == false || !a.Active).ToList();
        sb.AppendLine().AppendLine($"## Switched off ({off.Count})");
        foreach (var a in off) sb.AppendLine($"- {a.Name} ({a.Layer ?? a.Category}){(a.UserEnabled == false ? " - in your action settings" : " - in the file / by an activation override")}");
        sb.AppendLine().AppendLine("## Action files by category (customCategory)");
        foreach (var g in files.Where(a => a.Kind == "action").GroupBy(a => a.Category ?? "(top level)").OrderByDescending(g => g.Count()))
            sb.AppendLine($"- {g.Key}: {g.Count()} - {string.Join(", ", g.Select(a => a.Name).Take(12))}{(g.Count() > 12 ? " ..." : "")}");
        return sb.ToString();
    }

    private static (PexFunction? F, string Owner) FindFunction(MapContext ctx, string script, string fn)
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

    /// <summary>A script attached to the quest that extends the named script also works (the call resolves on the child).</summary>
    private static bool Inherits(MapContext ctx, string quest, string script, HashSet<(string, string)> attached) =>
        attached.Where(a => a.Item1.Equals(quest, StringComparison.OrdinalIgnoreCase)).Any(a =>
        {
            var seen = 0;
            for (var s = ctx.Scripts.Get(a.Item2)?.Parent; s != null && seen++ < 20; s = ctx.Scripts.Get(s)?.Parent)
                if (s.Equals(script, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        });

    /// <summary>The user's per-action settings: config\Actions.yaml "actions: { Name: { enabled, cooldownSeconds } }".</summary>
    private static Dictionary<string, (bool? Enabled, int? Cooldown)> UserConfig(MapContext ctx)
    {
        var d = new Dictionary<string, (bool?, int?)>(StringComparer.OrdinalIgnoreCase);
        if (ctx.Data.Winner(SnContent.Root + "config/actions.yaml") is not { } w) return d;
        try
        {
            var ys = new YamlStream();
            ys.Load(new StringReader(ExtractContext.ReadText(w)));
            if (ys.Documents[0].RootNode is YamlMappingNode root && root.Children.TryGetValue(new YamlScalarNode("actions"), out var a) && a is YamlMappingNode am)
                foreach (var (k, v) in am.Children)
                    if (k is YamlScalarNode ks && v is YamlMappingNode vm)
                        d[ks.Value ?? ""] = (S(vm, "enabled") is { } en ? en.Equals("true", StringComparison.OrdinalIgnoreCase) : null,
                            int.TryParse(S(vm, "cooldownSeconds"), out var c) ? c : null);
        }
        catch (Exception) { }
        return d;
    }

    private static YamlMappingNode? Read(SnCopy c)
    {
        try
        {
            var ys = new YamlStream();
            ys.Load(new StringReader(ExtractContext.Decode(SnContent.ReadBytes(new Vfs.Provider(c.Mod, c.Archive == null, c.FullPath, c.Archive)))));
            return ys.Documents.Count > 0 ? ys.Documents[0].RootNode as YamlMappingNode : null;
        }
        catch (Exception) { return null; }
    }

    private static string? S(YamlMappingNode m, string key) =>
        m.Children.TryGetValue(new YamlScalarNode(key), out var v) && v is YamlScalarNode s ? s.Value : null;

    private static string Stem(string path) => SnContent.Stem(path);
}
