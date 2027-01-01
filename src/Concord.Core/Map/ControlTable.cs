using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Util;

namespace Concord.Core.Map;

/// <summary>A mod's controls, read from its code and records by Concord alone (no AI): every setting with the names
/// that carry it in code, its random rolls with the chance and the switches that decide each, the actions the player,
/// other mods or the AI can start, and the states it keeps. state\controls\&lt;mod&gt;.json. The AI pass only names and
/// groups features from it (the golden rule).</summary>
public sealed class ControlTable
{
    public string Mod { get; set; } = "";
    public string? Fingerprint { get; set; }
    public string ConcordVersion { get; set; } = "";
    public List<SettingControl> Settings { get; set; } = [];
    public List<RollControl> Rolls { get; set; } = [];
    public List<ActionControl> Actions { get; set; } = [];
    public List<StateControl> States { get; set; } = [];
    /// <summary>Every if a setting decides (Pex GateUses): the value it must have for the guarded code to run, and whether
    /// that code is chatter only (rule B11 switches chatter off where the mechanics stay).</summary>
    public List<SwitchUse> Switches { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>A setting. Id = its dossier line (M12, C3, X4, R1), so a feature map cites it as it cites the dossier;
/// Names = what carries it in code (the variables its option writes or shows, the globals and properties the MCM script
/// sets from it, its MCM Helper key); Decides = the rolls it is the chance of or a switch for.</summary>
public sealed record SettingControl(string Id, ControlRef Control, string? Kind, string? Default, string? Range,
    List<string> Names, List<string> Decides);

/// <summary>A random roll that decides something. Where = Script.Function; Roll = the call ("RandomInt(0, 100)");
/// Chances = what the result is compared with ("&lt;" against "property Menu.RobChance") and the settings behind it;
/// Gates = the if-conditions around the call that read a value (variables, properties, globals, keys), outer first,
/// with their settings; Does = the functions called where the comparison holds; Plain = that comparison is tested by a
/// plain if, so Does runs only when it holds (Pex PexRoll.Plain); TestGates = the ifs around that test but not around the
/// call, with their rules (the job-switch proof reads them; the naming pass does not).</summary>
public sealed record RollControl(string Id, string Where, string Roll, List<RollTerm> Chances, List<RollTerm> Gates, List<string> Does,
    bool Plain = false, List<RollTerm>? TestGates = null);

/// <summary>Source = where the value comes from (PexSource as text); Settings = the dossier ids behind it, or
/// "MCM &lt;menu&gt;: &lt;option&gt;" for a menu of another mod; empty = a hard-coded value or the mod's own state.</summary>
/// RunsWhen (gates): the value the source must have for the roll to run ("true", "false", "== 1", "> 0"), proven from the
/// compiled code (Pex GateRules); null = not proven.
public sealed record RollTerm(string? Op, string Source, List<string> Settings, string? RunsWhen = null);

/// <summary>Kind: listens (Target = mod event, Detail = handler and its parameters, who sends it) | sends (Target = mod
/// event) | quest_stage (Target = quest, Value = stage, Detail = what its fragment calls) | functions (Target = script,
/// Detail = the functions other mods call, Value = who) | skyrimnet_action | skyrimnet_registration | hotkey (Target =
/// script, Value = keys) | in_game_menu (Target = record, Detail = what it opens / sets) | dialogue (Ref = dossier D line).</summary>
public sealed record ActionControl(string Kind, string Target, string? Value, string? Detail, string? Ref = null);

/// <summary>Kind: global (set by the mod's scripts and by no setting) | quest (Detail = stages) | faction (Detail = what
/// it does with it) | storage_key (StorageUtil / JsonUtil / JContainers key).</summary>
public sealed record StateControl(string Kind, string Name, string? Detail);

/// <summary>One if a setting decides: RunsWhen = the value it needs for the guarded code to run (null = unproven);
/// ChatterOnly = the guarded code only notifies, shows a message, says or plays a sound; Reads = for chatter, the values
/// it reads (PexEffects.Reads, with those of the chatter helpers it calls) - what the message reports, which a HUD widget
/// may show already (rule B11, HudStats).</summary>
public sealed record SwitchUse(string Setting, string? RunsWhen, bool ChatterOnly, string Where, List<string>? Reads = null);

public static class ControlTables
{
    public const string Version = "c1.14";
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> FactionFns = new(Cmp) { "AddToFaction", "RemoveFromFaction", "SetFactionRank", "ModFactionRank" };

    public static string FileFor(MapContext ctx, string mod) => Path.Combine(ctx.Ws.StateDir, "controls", mod + ".json");

    public static ControlTable Build(MapContext ctx, string mod, McmLinks links, List<InGameMenu>? ingame = null)
    {
        var table = new ControlTable
        {
            Mod = mod, Fingerprint = ctx.Inventory.ModsByName[mod].EffectiveFingerprint, ConcordVersion = Version,
        };
        var profile = ModProfiler.Profile(ctx, mod);
        var plugins = profile.Plugins.ToHashSet(Cmp);
        var index = Dossier.Index(ctx, mod);
        var scripts = (ctx.FilesByMod.GetValueOrDefault(mod) ?? [])
            .Where(f => f.Wins && ModProfiler.Category(f.Rel) == "script")
            .Select(f => ctx.Scripts.Get(f.Rel[8..^4])).Where(s => s != null).Select(s => s!)
            .OrderBy(s => s.Name, Cmp).ToList();

        // settings: every dossier line that names one, with what carries it in code
        var names = links.Names(mod, plugins);
        var byOption = new Dictionary<McmOption, string>(ReferenceEqualityComparer.Instance);
        var settings = new Dictionary<string, SettingControl>(Cmp);
        foreach (var r in index.Values.Where(r => r.Control != null).OrderBy(r => r.Id[0]).ThenBy(r => int.Parse(r.Id[1..])))
        {
            var o = r.Item as McmOption;
            if (o != null) byOption[o] = r.Id;
            var carried = new SortedSet<string>(Cmp);
            if (o != null)
            {
                foreach (var x in (o.Writes ?? []).Append(o.Shows ?? ""))
                    if (McmLinks.NameOf(x) is { } n) carried.Add(n);
                foreach (var (n, l) in names)
                    if (l.Any(e => ReferenceEquals(e.Option, o))) carried.Add(n);
            }
            else if (r.Control!.Key is { } key) carried.Add(key);
            // an export-file key: also the value it stores ("(LMAO_Curfew_Controller.CurfewEnabled as int)" -> CurfewEnabled)
            if (r.Item is MenuFileKey mk && McmLinks.NameOf(System.Text.RegularExpressions.Regex.Replace(mk.Value, @"\s+as\s+\w+|[()]", "")) is { } stored)
                carried.Add(stored);
            var range = o is { Min: not null } || o is { Max: not null } ? $"{o.Min}..{o.Max}{(o.Step != null ? " step " + o.Step : "")}" : null;
            settings[r.Id] = new SettingControl(r.Id, r.Control!, o?.Kind, o?.Default, range, carried.ToList(), []);
        }
        table.Settings = settings.Values.ToList();

        // the settings behind a value a script reads: an MCM option (this mod's dossier id, or another mod's menu by
        // label), an MCM Helper key, a config key of this mod
        var configKeys = settings.Values.Where(x => x.Control.Source is "config" or "skyrimnet" && x.Control.Key != null)
            .ToLookup(x => x.Control.Key!.Contains('.') ? x.Control.Key[(x.Control.Key.LastIndexOf('.') + 1)..] : x.Control.Key!, Cmp);
        var menusByScript = ctx.Catalogs.Values.SelectMany(c => c.McmMenus).Where(m => m.Script != null).ToLookup(m => m.Script!, Cmp);
        List<string> SettingsOf(PexSource src, PexScript? script = null, int depth = 0, string? inFunction = null)
        {
            // a parameter: what the mod's callers of this function hand in for it ("MaybeKidnap(Config.KidnapChance)")
            if (src.Kind == "param")
            {
                if (script == null || inFunction == null || depth >= 3) return [];
                var fnName = inFunction.Contains('.') ? inFunction[(inFunction.LastIndexOf('.') + 1)..] : inFunction;
                var index = script.Functions.FirstOrDefault(f => f.Name.Equals(fnName, StringComparison.OrdinalIgnoreCase))?.Params
                    .FindIndex(p => p.Name.Equals(src.Name, StringComparison.OrdinalIgnoreCase)) ?? -1;
                if (index < 0) return [];
                var viaCallers = new List<string>();
                foreach (var caller in scripts)
                    foreach (var arg in caller.ArgSources.Where(x => x.Arg == index && x.Function.Equals(fnName, StringComparison.OrdinalIgnoreCase) &&
                                                                     (x.TargetType ?? "").Equals(script.Name, StringComparison.OrdinalIgnoreCase)))
                        viaCallers.AddRange(SettingsOf(arg.Source, caller, depth + 1, arg.InFunction));
                return viaCallers.Distinct().ToList();
            }
            var name = src.Kind switch
            {
                "variable" or "global" => src.Name,
                "property" => src.Name[(src.Name.LastIndexOf('.') + 1)..],
                "key" => "key:" + src.Name,
                _ => null,
            };
            if (name == null) return [];
            var found = new List<string>();
            foreach (var (menu, o) in names.GetValueOrDefault(name) ?? [])
            {
                if (o == null) continue;
                found.Add(byOption.TryGetValue(o, out var id) ? id : $"MCM {menu.Name}: {o.Text ?? o.Id}");
            }
            if (found.Count == 0 && src.Kind == "key")
            {
                // "iChance:General" is [General] iChance in an MCM Helper settings file; a JsonUtil key is the key itself
                var parts = src.Name.Split(':');
                foreach (var c in configKeys[parts[0]])
                    if (parts.Length == 1 || c.Control.Key!.StartsWith(parts[1] + ".", StringComparison.OrdinalIgnoreCase)) found.Add(c.Id);
            }
            // a property of an MCM script's object (libs.config.BaseChance): that menu's option, else the menu's variable
            if (found.Count == 0 && src.Kind == "property" && src.Type != null && menusByScript[src.Type].FirstOrDefault() is { } owner)
            {
                foreach (var o in links.Of(owner).GetValueOrDefault(name) ?? [])
                    if (o != null) found.Add(byOption.TryGetValue(o, out var id) ? id : $"MCM {owner.Name}: {o.Text ?? o.Id}");
                if (found.Count == 0) found.Add($"MCM {owner.Name} variable {name}");
            }
            // a variable of the script: what it is copied from (EventChance = Config.KidnapChance in another function)
            if (found.Count == 0 && src.Kind == "variable" && script != null && depth < 2)
                foreach (var from in script.VariableSources.GetValueOrDefault(src.Name) ?? [])
                    found.AddRange(SettingsOf(from, script, depth + 1, inFunction));
            return found.Distinct().ToList();
        }

        // rolls that decide something (a roll that only picks an index or an amount has nothing to switch)
        var picks = 0;
        foreach (var s in scripts)
            foreach (var r in s.Rolls)
            {
                if (r.Chances.Count == 0) { picks++; continue; }
                var id = $"Y{table.Rolls.Count + 1}";
                var chances = r.Chances.Select(c => new RollTerm(c.Op, c.Against.ToString(), SettingsOf(c.Against, s, 0, r.InFunction))).ToList();
                var gates = r.Gates.Select((g, k) => (G: g, Rule: r.GateRules is { } gr && k < gr.Count ? gr[k] : null))
                    .Where(x => x.G.Kind is "variable" or "property" or "global" or "key")
                    .Select(x => new RollTerm(null, x.G.ToString(), SettingsOf(x.G, s, 0, r.InFunction), x.Rule)).ToList();
                var testGates = (r.TestGates ?? []).Select((g, k) => (G: g, Rule: r.TestGateRules is { } tr && k < tr.Count ? tr[k] : null))
                    .Where(x => x.G.Kind is "variable" or "property" or "global" or "key")
                    .Select(x => new RollTerm(null, x.G.ToString(), SettingsOf(x.G, s, 0, r.InFunction), x.Rule)).ToList();
                var args = string.Join(", ", r.Args.Select(a => a.IsLiteral ? Convert.ToString(a.Value, System.Globalization.CultureInfo.InvariantCulture) : "<" + a.Value + ">"));
                table.Rolls.Add(new RollControl(id, $"{s.Name}.{(string.IsNullOrEmpty(r.State) ? "" : r.State + ".")}{r.InFunction}",
                    $"{r.Function}({args})", chances, gates, r.Does, r.Plain, testGates.Count > 0 ? testGates : null));
                foreach (var sid in chances.Concat(gates).SelectMany(t => t.Settings).Distinct())
                    if (settings.TryGetValue(sid, out var st) && !st.Decides.Contains(id)) st.Decides.Add(id);
            }
        if (picks > 0) table.Notes.Add($"{picks} roll(s) only pick (an index, an amount, a delay) and decide nothing - not listed");

        // every if a setting decides, and whether what it guards is chatter only (rule B11). A function is chatter when
        // it does nothing but chatter and calls only chatter functions of the mod's scripts (notify(msg) helpers)
        var effects = scripts.SelectMany(s => s.FunctionEffects).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.First().Value);
        var chatterFns = new HashSet<string>();
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (fn, e) in effects)
                if (!chatterFns.Contains(fn) && !e.Other && e.Calls.All(chatterFns.Contains) && (e.Chatter || e.Calls.Count > 0))
                    changed |= chatterFns.Add(fn);
        }
        bool ChatterOnly(PexEffects e) => !e.Other && e.Calls.All(chatterFns.Contains) && (e.Chatter || e.Calls.Count > 0);
        // what chatter reports: its own reads and those of the chatter helpers it calls
        List<string> ChatterReads(PexEffects e)
        {
            var found = new SortedSet<string>(e.Reads ?? [], StringComparer.Ordinal);
            var seen = new HashSet<string>();
            var todo = new Stack<string>(e.Calls);
            while (todo.Count > 0)
            {
                var fn = todo.Pop();
                if (!seen.Add(fn) || !effects.TryGetValue(fn, out var fe)) continue;
                found.UnionWith(fe.Reads ?? []);
                foreach (var c in fe.Calls) todo.Push(c);
            }
            return found.ToList();
        }
        // a menu script reacting to its own options (a message when a toggle is clicked) is the menu, not the feature
        var menuScripts = (ctx.Catalogs.GetValueOrDefault(mod)?.McmMenus ?? []).Select(m => m.Script).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        static bool MenuEvent(string fn) => fn.StartsWith("OnOption", StringComparison.OrdinalIgnoreCase) || fn.StartsWith("OnPage", StringComparison.OrdinalIgnoreCase) ||
                                            fn.StartsWith("OnConfig", StringComparison.OrdinalIgnoreCase) || fn.StartsWith("OnHighlight", StringComparison.OrdinalIgnoreCase) ||
                                            fn.StartsWith("OnSetting", StringComparison.OrdinalIgnoreCase);
        foreach (var s in scripts.Where(s => !menuScripts.Contains(s.Name)))
            foreach (var u in s.GateUses.Where(u => u.Cond.Kind is "variable" or "property" or "global" or "key" && !MenuEvent(u.InFunction)))
                foreach (var sid in SettingsOf(u.Cond, s, 0, u.InFunction))
                {
                    var chatter = ChatterOnly(u.Does);
                    var use = new SwitchUse(sid, u.Rule, chatter, $"{s.Name}.{u.InFunction}", chatter ? ChatterReads(u.Does) : null);
                    if (table.Switches.FirstOrDefault(x => x.Setting == use.Setting && x.RunsWhen == use.RunsWhen && x.ChatterOnly == use.ChatterOnly &&
                                                          x.Where == use.Where) is { } same)
                    {
                        if (use.Reads is { Count: > 0 } more) same.Reads?.AddRange(more.Except(same.Reads));
                    }
                    else table.Switches.Add(use);
                }

        // actions: events it listens to (with the handler's parameters) and sends, its quest stages and what they run,
        // functions other mods call, SkyrimNet actions, hotkeys, in-game menus, dialogue
        var senders = ctx.Edges.Where(e => e.Kind == "modevent" && e.From.Equals(mod, StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.Detail, Cmp).ToDictionary(g => g.Key, g => g.Select(e => e.To).Distinct(Cmp).ToList(), Cmp);
        foreach (var s in scripts)
        {
            foreach (var c in s.Calls.Where(c => c.Function.Equals("RegisterForModEvent", StringComparison.OrdinalIgnoreCase) && c.Args.Count > 0 && c.Args[0].AsString != null))
            {
                var ev = c.Args[0].AsString!;
                var cb = c.Args.Count > 1 ? c.Args[1].AsString : null;
                var handler = cb != null ? s.Functions.FirstOrDefault(f => f.Name.Equals(cb, StringComparison.OrdinalIgnoreCase)) : null;
                var sentBy = senders.Where(kv => kv.Key.Contains(ev, StringComparison.OrdinalIgnoreCase)).SelectMany(kv => kv.Value).Distinct(Cmp).ToList();
                table.Actions.Add(new ActionControl("listens", ev, sentBy.Count > 0 ? "sent by " + string.Join(", ", sentBy) : null,
                    $"{s.Name}.{cb ?? "?"}({(handler != null ? string.Join(", ", handler.Params.Select(p => p.Type + " " + p.Name)) : "?")})"));
            }
            foreach (var ev in s.ModEvents().Sends) table.Actions.Add(new ActionControl("sends", ev, null, s.Name));
        }
        foreach (var q in ctx.Quests.Where(q => plugins.Contains(q.Plugin)))
            foreach (var f in q.Fragments.Where(f => f.Calls.Count > 0).OrderBy(f => f.Stage))
                table.Actions.Add(new ActionControl("quest_stage", q.EditorId ?? q.FormId, f.Stage.ToString(),
                    string.Join(", ", f.Calls.Distinct().Take(8)) + (f.Calls.Distinct().Count() > 8 ? ", ..." : "")));
        var api = ctx.Edges.Where(e => e.Kind == "script" && e.To.Equals(mod, StringComparison.OrdinalIgnoreCase) && e.Detail.Contains(" needs "))
            .GroupBy(e => e.Detail[(e.Detail.LastIndexOf(" needs ", StringComparison.Ordinal) + 7)..], Cmp);
        foreach (var g in api)
        {
            if (ctx.Scripts.Get(g.Key) is not { } ps) continue;
            var fns = ps.Functions.Where(f => !f.Name.StartsWith("On", StringComparison.OrdinalIgnoreCase) && f.State is null or "" &&
                                              f.Name is not ("GetState" or "GotoState") && !f.Name.Contains('.'))
                .DistinctBy(f => f.Name.ToLowerInvariant()).Select(f => $"{f.Name}({string.Join(", ", f.Params.Select(p => p.Type + " " + p.Name))})").ToList();
            if (fns.Count > 0)
                table.Actions.Add(new ActionControl("functions", ps.Name, string.Join(", ", g.Select(e => e.From).Distinct(Cmp)), string.Join("; ", fns)));
        }
        if (ctx.Catalogs.GetValueOrDefault(mod) is { } cat)
        {
            foreach (var a in cat.SkyrimNet.Actions) table.Actions.Add(new ActionControl("skyrimnet_action", a.Name ?? a.File, a.Enabled?.ToString(), a.Description));
            foreach (var r in cat.SkyrimNet.RuntimeRegistrations) table.Actions.Add(new ActionControl("skyrimnet_registration", r.Name, r.Kind, $"script {r.Script}"));
        }
        // a hotkey held in a variable ("<::TweenMenuKey_var>") is often an MCM keymap option's
        foreach (var sig in Dossier.Signals(ctx, mod).Where(x => x.Hotkeys.Count > 0))
            table.Actions.Add(new ActionControl("hotkey", sig.Script, string.Join(", ", sig.Hotkeys.Select(k =>
            {
                var v = k.Trim('<', '>');
                var ids = v.StartsWith("::temp", StringComparison.OrdinalIgnoreCase) || !k.StartsWith('<') ? [] : SettingsOf(new PexSource("variable", Field(v)));
                return ids.Count > 0 ? $"{Field(v)} [{string.Join(", ", ids)}]" : k;
            })), sig.AttachedTo));
        foreach (var m in ingame?.Where(m => m.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)) ?? [])
            table.Actions.Add(new ActionControl("in_game_menu", m.Name ?? m.Record, m.Entry,
                $"{m.Script}: opens {string.Join(", ", m.Opens)}" + (m.Settings ? $"; sets {string.Join(", ", m.Shares!.Take(6))}" : "") +
                (m.Text != null ? $" - \"{m.Text}\"" : "")));
        foreach (var d in index.Values.Where(r => r.Id.StartsWith('D')).OrderBy(r => int.Parse(r.Id[1..])))
            table.Actions.Add(new ActionControl("dialogue", d.Text.StartsWith('[') && d.Text.IndexOf(']') > 1 ? d.Text[1..d.Text.IndexOf(']')] : d.Id, null,
                d.Text.Length > 300 ? d.Text[..300] + "…" : d.Text, d.Id));

        // states: globals its scripts set that no setting carries, its quests, factions it changes, storage keys
        var carriedNames = settings.Values.SelectMany(x => x.Names).ToHashSet(Cmp);
        foreach (var g in scripts.SelectMany(s => s.Writes.Where(w => w.Via == "global").Select(w => (s.Name, w)))
                     .GroupBy(x => x.w.Name, Cmp).Where(g => !carriedNames.Contains(g.Key)).OrderBy(g => g.Key, Cmp))
            table.States.Add(new StateControl("global", g.Key, "set by " + string.Join(", ", g.Select(x => $"{x.Name}.{x.w.InFunction}").Distinct().Take(4)) +
                                                              (g.Count() > 4 ? $" (+{g.Count() - 4})" : "")));
        foreach (var q in ctx.Quests.Where(q => plugins.Contains(q.Plugin)).OrderBy(q => q.EditorId, Cmp))
            table.States.Add(new StateControl("quest", q.EditorId ?? q.FormId, q.Stages.Count > 0 ? "stages " + string.Join(",", q.Stages.Take(40)) : null));
        foreach (var g in scripts.SelectMany(s => s.Calls.Where(c => FactionFns.Contains(c.Function) && c.Args.Count > 0 && c.Args[0].Kind == "id" &&
                                                                       !((string)c.Args[0].Value!).StartsWith("::temp", StringComparison.OrdinalIgnoreCase))
                         .Select(c => (Faction: Field((string)c.Args[0].Value!), c.Function)))
                     .GroupBy(x => x.Faction, Cmp).OrderBy(g => g.Key, Cmp))
            table.States.Add(new StateControl("faction", g.Key, string.Join(", ", g.Select(x => x.Function).Distinct(Cmp))));
        foreach (var sig in Dossier.Signals(ctx, mod))
            foreach (var k in sig.Storage)
                table.States.Add(new StateControl("storage_key", k, sig.Script));
        table.States = table.States.DistinctBy(s => (s.Kind, s.Name.ToLowerInvariant())).ToList();
        return table;
    }

    /// <summary>"::Faction_var" -> Faction.</summary>
    private static string Field(string n) =>
        n.StartsWith("::", StringComparison.Ordinal) && n.EndsWith("_var", StringComparison.OrdinalIgnoreCase) ? n[2..^4] : n;

    /// <summary>R4: the settings by dossier section ("202 MCM, 56 config"), so the count reads apart from the dossier's
    /// menu options and the sheet's rows.</summary>
    public static string SettingKinds(ControlTable t) =>
        string.Join(", ", t.Settings.GroupBy(s => s.Id.Length > 0 ? s.Id[0] : '?').OrderByDescending(g => g.Count())
            .Select(g => $"{g.Count()} " + g.Key switch
            {
                'M' => "MCM", 'C' => "config", 'X' => "in another mod's folder", 'R' => "added to another menu", 'E' => "menu files",
                _ => g.Key.ToString(),
            }));

    public static string Summary(ControlTable t) =>
        $"{t.Mod}: {t.Settings.Count} settings (dossier lines of every kind: {SettingKinds(t)}; {t.Settings.Count(s => s.Names.Count > 0)} with code names, {t.Settings.Count(s => s.Decides.Count > 0)} decide rolls); " +
        $"{t.Rolls.Count} rolls ({t.Rolls.Count(r => r.Chances.Any(c => c.Settings.Count > 0))} chance set by a setting, " +
        $"{t.Rolls.Count(r => r.Gates.Any(g => g.Settings.Count > 0))} switched by one, {t.Rolls.Count(r => r.Chances.All(c => c.Source.All(ch => char.IsDigit(ch) || ch == '.' || ch == '-')))} hard-coded); " +
        $"{t.Actions.Count} actions; {t.States.Count} states";

    public static void Write(MapContext ctx, ControlTable t)
    {
        var file = FileFor(ctx, t.Mod);
        // Built before 'extract' caught up with a new fingerprint: no catalog, so the table is empty; storing it under
        // that fingerprint would hide the real one after the extract.
        if (!ctx.Catalogs.ContainsKey(t.Mod)) { if (File.Exists(file)) File.Delete(file); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Json.Write(file, t);
    }
}
