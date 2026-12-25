using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Cli;

/// <summary>The MCP tools a client sees: a few grouped tools, each with an `action` written as the CLI writes the command
/// ("which", "bridge build", "report gameini"). Every action is one of the per-command tools (Tools, still callable by
/// their old names): its arguments are checked against that tool's own schema and Needs, and its CLI arguments come from
/// that tool's Args, so the grouped tools, the old ones and the CLI never drift apart. A group's listing carries one short
/// line per command; action=help topic=X gives the old long description and every argument.</summary>
public static partial class McpServer
{
    /// <summary>One grouped tool: its name, what it is for, and the commands (old tool names without "concord_") it holds.</summary>
    internal sealed record Group(string Name, string Purpose, string[] Commands);

    internal static readonly Group[] Groups =
    [
        new("concord_workspace", "The workspace and this server's background jobs.",
            ["init", "status", "setup", "ignore", "profile", "health"]),
        new("concord_scan", "Read the profile into the workspace. extract, records and hccheck run as a background job unless " +
                            "background=false.",
            ["extract", "records", "hccheck", "menus", "inventory", "deps", "loot", "dlls", "audio", "nexus", "lookup", "eslifier", "navmesh", "lightid", "lost"]),
        new("concord_look", "Look things up in the workspace data.",
            ["which", "clashes", "place", "dossier", "refs", "pex", "keys", "strings", "controls", "facts", "sheet", "hotkeys", "deadkeys", "report",
             "papyrus_lint", "assets", "symptom", "wontstart", "takeout"]),
        new("concord_logs", "The last game sessions: logs, crashes, saves, hooks, the change ledger.",
            ["session", "crashes", "papyrus", "saves", "cosave", "hooks", "bisect", "ledger", "verify", "logs_where", "logging", "fixit"]),
        new("concord_skyrimnet", "The SkyrimNet layer (S8).", ["skyrimnet", "skyrimnet_budget"]),
        // the purposes of decisions and release are their titles: the action lines say the rest (concord_next_merge)
        new("concord_decisions", "The user's decisions.",
            ["ask", "settings", "decide", "rules", "live"]),
        new("concord_map", "Feature maps, the map and decision library, the job scan and rankings.",
            ["map", "library", "jobs", "rank"]),
        new("concord_ship", "Delivery, bridges, the Chronicle, in-game tests and Performance mode.",
            ["deliver", "bridge", "chronicle", "test", "perf", "recipe"]),
        new("concord_update", "Update runs (S12), the Nexus update plan, hand edits to redo.", ["update", "updates", "redo", "plugin", "clashes_fix"]),
        new("concord_release", "Mods on, off, moved; release checks.",
            ["release", "upstream", "deploy", "mo2"]),
        // the SkySteward port (0.2.1): its actions in a group of their own instead of spread over scan, logs, map, update
        // the purpose is the title alone: the action list says the rest (room under the cap for patches args, concordquick2_1221)
        new("concord_steward", "SkySteward's parts by Piranha91.",
            ["patches", "catalog", "author", "installs"]),
    ];

    /// <summary>One line per command in a group's listing: what it does in a few words (the long text: action=help).</summary>
    private static readonly Dictionary<string, string> Lines = new()
    {
        ["init"] = "make or reopen the workspace of one MO2 profile (instance=, profile=)",
        ["status"] = "what is done, what to run next",
        ["health"] = "one summary of all checks",
        ["setup"] = "required and optional tools",
        ["ignore"] = "mods every analysis leaves out (mods=)",
        ["profile"] = "what each mod is, if it needs a map",
        ["extract"] = "inventory + deps + per-mod catalog (force=)",
        ["records"] = "quests, dialogue, attachments through houseCARL (force=)",
        ["hccheck"] = "needs houseCARL: dark faces, broken links, missing masters, unbound properties",
        ["menus"] = "decompiled SkyUI MCM menus",
        ["inventory"] = "virtual Data folder and what changed",
        ["deps"] = "dependency graph and health",
        ["loot"] = "LOOT messages, dirty edits",
        ["lightid"] = "IDs too high for a light master",
        ["lost"] = "emptied script settings",
        ["dlls"] = "SKSE plugin runtime check",
        ["symptom"] = "causes of what the player sees: purple things, no sound (filter=)",
        ["wontstart"] = "why the game does not open",
        ["takeout"] = "what needs a mod, what it leaves in a save (mod=)",
        ["audio"] = "sound files the game may not play",
        ["nexus"] = "Nexus page facts per mod (refresh=)",
        ["patches"] = "local: yours; or args=[...]: find MOD MOD, search, wham, age, track, status",
        ["lookup"] = "Nexus: who has a file, who needs a mod",
        ["eslifier"] = "plugin slots, ESL picks; ESLifier's output",
        ["navmesh"] = "stamps for the navmesh generator; is its patch out of date",
        ["which"] = "which layer wins Data paths (paths= or under=)",
        ["clashes"] = "who overwrites a mod's records (mods=)",
        ["place"] = "what changed a place, when (name=)",
        ["dossier"] = "what to read before mapping a mod (mods=, dialogue=, quest=)",
        ["pex"] = "read compiled scripts (scripts=)",
        ["keys"] = "a config file's keys and comments (file=)",
        ["strings"] = "UI strings in a mod's SKSE DLLs (mod=)",
        ["controls"] = "a mod's control table (mods= or all=)",
        ["facts"] = "ranking facts per mod (mods=)",
        ["sheet"] = "the settings sheet (mods=)",
        ["hotkeys"] = "hotkey table and clashes",
        ["report"] = "early, in-game, config, game-INI",
        ["session"] = "one play session from all its logs (session=, list=)",
        ["crashes"] = "Crash Logger / Trainwreck triage; verdict= number= stores a verdict",
        ["papyrus"] = "Papyrus log triage (log=)",
        ["saves"] = "save health: long strings, stacks, StorageUtil (saves=, compare=)",
        ["cosave"] = "a save's SKSE co-save (save=)",
        ["hooks"] = "Address Library hook map and clashes (id=, dll=)",
        ["bisect"] = "what changed between a good and a bad session (good=, bad=)",
        ["ledger"] = "the change ledger",
        ["installs"] = "needs Concord Capture",
        ["verify"] = "Concord's packages against the profile and the last logs",
        ["fixit"] = "what to fix",
        ["logs_where"] = "log folders used and why (my_games=)",
        ["logging"] = "crash logger, log folders, Papyrus logging (fix=: the lines to set)",
        ["skyrimnet"] = "",
        ["ask"] = "the questionnaire",
        ["settings"] = "find; change, undo by id (name=, value=); set",
        ["refs"] = "who references a script, event, key, plugin or form (name=)",
        ["deadkeys"] = "settings keys nothing reads",
        ["papyrus_lint"] = "Papyrus Pitfalls + speed patterns",
        ["assets"] = "texture formats, sizes, VRAM, loose vs BSA",
        ["skyrimnet_budget"] = "where the prompt characters go, per submodule",
        ["updates"] = "Nexus update plan: tiers, redo steps, held list, download lists",
        ["release"] = "privacy, licences, zip layout, shipped DLL = tagged source",
        ["redo"] = "hand edits an update undoes",
        ["plugin"] = "plugin copy vs its update; write",
        ["clashes_fix"] = "put a mod's lost values or land back",
        ["catalog"] = "saved Nexus pages: status, search, page, history (args=[...])",
        ["upstream"] = "findings in other authors' mods: permission, package, message, sent state",
        ["deploy"] = "a deploy list's sha256 against live; MO2-write guard",
        ["mo2"] = "MO2 write: lock, backup, what changed, rollback; set: on, off, moved; undo; queue: install mods",
        ["decide"] = "per-setting decisions (S6)",
        ["rules"] = "the rules every stage reads",
        ["live"] = "MCM menus of the RUNNING game",
        ["map"] = "feature maps (S3)",
        ["library"] = "maps + decisions across modlists",
        ["jobs"] = "scan for every job's patterns",
        ["rank"] = "job rankings and owners (S4)",
        ["author"] = "quote-checked author reading",
        ["deliver"] = "build / install / verify the delivery (S7)",
        ["bridge"] = "bridges (S9)",
        ["chronicle"] = "the Chronicle (S10)",
        ["test"] = "in-game test plans, DevBench export, checks, results",
        ["update"] = "",
        ["perf"] = "fast cores for the game; next game / on, then the user launches it",
        ["recipe"] = "SPID/KID/SkyPatcher lines (file=)",
    };

    /// <summary>Arguments every group has that no command has: how much of the answer, background, the user's yes, help.</summary>
    private static readonly (string, string, string, bool)[] GroupProps =
    [
        ("detail", "summary|full", "summary (default) ~1,500; full 20,000", false),
        ("background", "boolean", "Run as a job (see jobs)", false),
        ("confirm", "string", "The token a refusal printed, after the user's yes", false),
        ("topic", "string", "help: an action", false),
    ];

    /// <summary>The groups with a write outside the workspace (OutsideWrite): only they list confirm.</summary>
    private static readonly string[] Confirming = ["concord_decisions", "concord_ship", "concord_update", "concord_release", "concord_logs"];

    /// <summary>Short descriptions for arguments several commands of a group share; each command's own text: action=help.</summary>
    private static readonly Dictionary<string, string> Shared = new()
    {
        ["workspace"] = "Default: this server's.",
        ["mods"] = "MO2 mod folder names.",
        ["mod"] = "One MO2 mod folder name.",
        ["filter"] = "Words to look for.",
        ["file"] = "A file.",
        ["ids"] = "Ids (bridges, Chronicle types, tests).",
        ["id"] = "One id.",
        ["to"] = "A profile or folder to write to (ledger between: a time).",
        ["all"] = "Every mod or item instead of named ones.",
        ["full"] = "No size cap.",
        ["force"] = "Read everything again.",
        ["apply"] = "Write the result (default: preview).",
        ["dry_run"] = "Check or count only, write nothing.",
        ["note"] = "A note to store with it.",
        ["skse_logs"] = "SKSE log folder, when not the default.",
        ["since"] = "Only from this time on.",
        ["batch"] = "Tokens per batch file.",
        ["dialogue"] = "dossier: every dialogue line; hccheck: the dialogue family.",
        ["verdict"] = "crashes: harmless|understood|fixed|open; worldcheck: fits|bends|contradicts.",
        ["wait"] = "Seconds to wait.",
        ["kind"] = "ledger record: deploy|update|setting|mo2|revert|save-clean|tool|patch.",
        ["save"] = "A save's name or path.",
        ["log"] = "papyrus: N or a log file.",
        ["args"] = "The words after the command on the command line.",
        ["offline"] = "Ask Nexus nowhere: use the cached answers.",
    };

    /// <summary>One action of a group: the command's tool and the value its sub-argument (action / kind) gets, if any.</summary>
    internal sealed record GroupAction(string Name, string Command, Tool Tool, string? SubArg, string? SubValue);

    /// <summary>How an action names a command whose tool name is not the CLI's (skyrimnet_budget = skyrimnet budget).</summary>
    private static readonly Dictionary<string, string> Display = new() { ["skyrimnet_budget"] = "budget", ["papyrus_lint"] = "papyrus lint", ["clashes_fix"] = "clashes fix" };

    private static string Shown(string command) => Display.GetValueOrDefault(command, command);

    /// <summary>The sub-argument of a command that picks what it does (report: kind; the others: action), when it has values.</summary>
    private static string? SubArgOf(Tool t)
    {
        var sub = t.Name == "concord_report" ? "kind" : "action";
        return t.Schema["properties"]![sub]?["enum"] is JsonArray ? sub : null;
    }

    /// <summary>The actions of a group: "cmd" for a command without sub-actions, "cmd sub" for each sub-action; a group of
    /// one command lists the sub-actions alone. The server's own actions: help everywhere, jobs / cancel in
    /// concord_workspace, "ask user" in concord_decisions.</summary>
    internal static List<GroupAction> ActionsOf(Group g)
    {
        var list = new List<GroupAction>();
        foreach (var c in g.Commands)
        {
            var tool = Tools.First(t => t.Name == "concord_" + c);
            var sub = SubArgOf(tool);
            if (sub == null) { list.Add(new(Shown(c), c, tool, null, null)); continue; }
            // a command whose sub-action is optional and that takes args also runs bare: "patches" + args (its other parts)
            if (tool.Schema["properties"]!["args"] != null && (tool.Schema["required"] as JsonArray ?? []).All(r => r!.GetValue<string>() != sub))
                list.Add(new(Shown(c), c, tool, null, null));
            // the command a group is named after lists its sub-actions alone (concord_map action=status)
            foreach (var v in tool.Schema["properties"]![sub]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()))
                list.Add(new(c == g.Name[8..] ? v : $"{Shown(c)} {v}", c, tool, sub, v));
        }
        return list;
    }

    internal static string[] OwnActions(string group) => group switch
    {
        "concord_workspace" => ["help", "jobs", "cancel"],
        "concord_decisions" => ["help", "ask user"],
        _ => ["help"],
    };

    private static Dictionary<string, (Group Group, List<GroupAction> Actions, Tool Listed)>? _grouped;

    /// <summary>Every group with its actions and its listed tool (name, description, schema), built once.</summary>
    internal static Dictionary<string, (Group Group, List<GroupAction> Actions, Tool Listed)> Grouped
    {
        get
        {
            if (_grouped != null) return _grouped;
            var d = new Dictionary<string, (Group, List<GroupAction>, Tool)>();
            foreach (var g in Groups)
            {
                var actions = ActionsOf(g);
                d[g.Name] = (g, actions, new Tool(g.Name, GroupDescription(g, actions), GroupSchema(g, actions), _ => []));
            }
            return _grouped = d;
        }
    }

    /// <summary>The tools tools/list shows: the groups, or (CONCORD_MCP_TOOLS=legacy) the per-command tools as before.</summary>
    internal static IEnumerable<Tool> Listed() =>
        Environment.GetEnvironmentVariable("CONCORD_MCP_TOOLS") == "legacy" ? Tools : Grouped.Values.Select(x => x.Listed);

    /// <summary>A group's annotations: read-only / idempotent when every command is, destructive / open-world when any is.</summary>
    internal static JsonObject GroupAnnotations(Group g)
    {
        var all = g.Commands.Select(c => McpAnnotations.For("concord_" + c)).ToList();
        bool Every(string k) => all.All(a => a[k]!.GetValue<bool>());
        bool Any(string k) => all.Any(a => a[k]!.GetValue<bool>());
        return new JsonObject
        {
            ["title"] = g.Purpose.Split('.')[0], ["readOnlyHint"] = Every("readOnlyHint"), ["destructiveHint"] = Any("destructiveHint"),
            ["idempotentHint"] = Every("idempotentHint"), ["openWorldHint"] = Any("openWorldHint"),
        };
    }

    private static string GroupDescription(Group g, List<GroupAction> actions)
    {
        var sb = new StringBuilder(g.Purpose).Append(" action=");
        var parts = new List<string>();
        foreach (var c in g.Commands)
        {
            var subs = actions.Where(a => a.Command == c && a.SubValue != null).Select(a => a.SubValue!).ToList();
            var line = Lines[c].Length > 0 ? ": " + Lines[c] : "";
            if (c == g.Name[8..] && subs.Count > 0) parts.Add(string.Join("|", subs) + line);
            // another command's sub-actions are in the action enum already ("ledger show"): its name alone here keeps
            // tools/list under 33,000 (concord_next_merge)
            else parts.Add(Shown(c) + line);
        }
        sb.Append(string.Join("; ", parts)).Append('.');
        if (g.Name == "concord_workspace") sb.Append(" jobs [id=, wait=]: background jobs and their answers; cancel id=.");
        if (g.Name == "concord_decisions") sb.Append(" ask user [id=]: put the next open question (or id=) to the user directly.");
        sb.Append(" help topic=ACTION: details.");
        return sb.ToString();
    }

    /// <summary>The union of the commands' arguments. An argument two commands declare differently (another type or other
    /// values) is listed without them; the command's own schema still checks it.</summary>
    private static JsonObject GroupSchema(Group g, List<GroupAction> actions)
    {
        var names = actions.Select(a => a.Name).Concat(OwnActions(g.Name)).ToList();
        var props = new JsonObject
        {
            ["action"] = new JsonObject
            {
                ["type"] = "string", ["enum"] = new JsonArray(names.Select(n => (JsonNode)n).ToArray()),
            },
        };
        var users = new Dictionary<string, List<string>>();
        foreach (var c in g.Commands)
        {
            var t = Tools.First(x => x.Name == "concord_" + c);
            var sub = SubArgOf(t);
            foreach (var (name, p) in t.Schema["properties"]!.AsObject())
            {
                if (name == sub) continue;
                (users.TryGetValue(name, out var u) ? u : users[name] = []).Add(c);
                if (props[name] is not JsonObject had) { props[name] = p!.DeepClone(); continue; }
                if (had["type"]?.ToJsonString() != p!["type"]?.ToJsonString()) had.Remove("type");
                if (had["enum"]?.ToJsonString() != p["enum"]?.ToJsonString()) had.Remove("enum");
                if (had["items"]?.ToJsonString() != p["items"]?.ToJsonString()) had.Remove("items");
                had.Remove("minimum");
                had.Remove("minItems");
            }
        }
        foreach (var (name, cmds) in users)
        {
            var p = props[name]!.AsObject();
            if (Shared.TryGetValue(name, out var shared) && (cmds.Count > 1 || name == "workspace")) p["description"] = shared;
            else
            {
                var brief = Brief(p["description"]!.GetValue<string>());
                // an argument of the command the group is named after stands without its name, as its actions do
                p["description"] = g.Commands.Length > 1 && !(cmds.Count == 1 && cmds[0] == g.Name[8..]) && !brief.StartsWith(cmds[0] + ":") ? string.Join("/", cmds.Distinct()) + ": " + brief : brief;
            }
        }
        foreach (var (name, p) in Schema(GroupProps)["properties"]!.AsObject())
            if (name != "confirm" || Confirming.Contains(g.Name)) props[name] = p!.DeepClone();
        if (g.Name == "concord_workspace")
        {
            props["id"] = new JsonObject { ["type"] = "string", ["description"] = "jobs / cancel: the job id." };
            props["wait"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["description"] = "jobs id=: wait up to this many seconds for it (max 600)." };
        }
        if (g.Name == "concord_decisions" && props["id"] is JsonObject idProp)
            idProp["description"] = idProp["description"]!.GetValue<string>() + " (ask user: the question.)";
        return new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = new JsonArray("action") };
    }

    /// <summary>An argument's description cut to its first clause (before " (", " - ", "; " or ". ") and at most ~60
    /// characters at a word (50); the whole text is in action=help.</summary>
    internal static string Brief(string text)
    {
        var cut = text.Length;
        foreach (var mark in new[] { " (", " - ", "; ", ". " })
            if (text.IndexOf(mark, StringComparison.Ordinal) is > 12 and var at && at < cut) cut = at;
        text = text[..cut].TrimEnd('.', ' ');
        if (text.Length > 50) text = text[..text.LastIndexOf(' ', 50)] + " ...";
        return text;
    }

    /// <summary>A group call's action resolved: the command's tool and the arguments for its own schema; or the problem.
    /// Also taken: a command's bare name when its sub-action is optional (ignore, report, ledger), and "cmd sub" in a
    /// group of one command (the old form concord_update action=status works too). The group-only arguments are left out.</summary>
    internal static (GroupAction? Action, JsonObject Args, string? Problem) Resolve(string group, JsonObject args)
    {
        var (g, actions, _) = Grouped[group];
        var name = Text(args["action"]) ?? "";
        // the old form of a tool this group is named after: concord_map action=status = "map status"
        var named = g.Name[8..];
        if (g.Commands.Contains(CliForms.GetValueOrDefault(name) ?? "")) name = CliForms[name];
        var action = actions.FirstOrDefault(a => a.Name == name)
                     ?? actions.FirstOrDefault(a => a.SubValue != null && $"{Shown(a.Command)} {a.SubValue}" == name)
                     ?? actions.FirstOrDefault(a => a.Command == named && a.SubValue == name);
        if (action == null && g.Commands.Contains(name) && Tools.First(t => t.Name == "concord_" + name) is var bare &&
            (bare.Schema["required"] as JsonArray ?? []).All(r => r!.GetValue<string>() != SubArgOf(bare)))
            action = new(name, name, bare, null, null);
        if (action == null)
            return (null, args, $"action '{name}' is not one of {group}'s{Elsewhere(group, name) ?? $" ({string.Join(", ", actions.Select(a => a.Name).Concat(OwnActions(group)))})"}");
        var own = new JsonObject();
        var props = action.Tool.Schema["properties"]!.AsObject();
        foreach (var (k, v) in args)
        {
            if (k is "action" or "detail" or "background" or "confirm" or "topic") continue;
            if (!props.ContainsKey(k) || k == action.SubArg)
                return (action, own, $"'{k}' is not an argument of action={name} (its arguments: " +
                                     $"{string.Join(", ", props.Select(p => p.Key).Where(p => p != action.SubArg))})");
            own[k] = v?.DeepClone();
        }
        if (action.SubArg != null) own[action.SubArg] = action.SubValue;
        return (action, own, Invalid(action.Tool.Schema, own) ?? Unmet(action.Tool, own));
    }

    /// <summary>Commands whose second word the tool fixes: the CLI's form ("updates plan") is taken as their action too.</summary>
    private static readonly Dictionary<string, string> CliForms = new(StringComparer.Ordinal)
    {
        ["updates plan"] = "updates", ["release check"] = "release", ["clashes read"] = "clashes", ["assets budget"] = "assets",
        ["skyrimnet budget"] = "skyrimnet_budget", ["logs where"] = "logs_where",
    };

    /// <summary>Where an action this group does not have is: another tool's (it moved, or was looked for in the wrong one), or an
    /// action with command-line words behind it ("symptom npc-no-attack"). The call is named, never made: the two tools' hints differ.
    /// Null when no tool knows it.</summary>
    private static string? Elsewhere(string group, string name)
    {
        static string Call(string tool, string action) => $"{tool} action={(action.Contains(' ') ? $"\"{action}\"" : action)}";
        // the second word of this tool's own actions ("check"): those, not another tool's action of that name
        if (Grouped[group].Actions.Where(a => a.Name.EndsWith(" " + name, StringComparison.Ordinal)).Select(a => $"\"{a.Name}\"").ToList() is { Count: > 0 } mine)
            return ": here it is action=" + string.Join(" or ", mine);
        foreach (var (tool, (g, actions, _)) in Grouped)
            if (tool != group && name != "help" && (actions.Any(a => a.Name == name) || g.Commands.Contains(name) || OwnActions(tool).Contains(name)))
                return ": call " + Call(tool, name);
        foreach (var (tool, (_, actions, _)) in Grouped.OrderBy(x => x.Key != group))
            if (actions.Where(a => name.StartsWith(a.Name + " ", StringComparison.Ordinal)).MaxBy(a => a.Name.Length) is { } a)
                return $": call {Call(tool, a.Name)} (arguments: {string.Join(", ", a.Tool.Schema["properties"]!.AsObject().Select(p => p.Key).Where(p => p != a.SubArg))})";
        return null;
    }

    /// <summary>What the server's own actions do (they run no CLI command).</summary>
    private static readonly Dictionary<string, string> OwnHelp = new()
    {
        ["help"] = "help [topic=ACTION]: without topic, this tool's actions; with one, the command's whole description, every " +
                   "argument (type, values, required) and what each action needs besides.",
        ["jobs"] = "jobs [id=] [wait=N] [detail=]: this server's background jobs (started by background=true, or by extract / " +
                   "records / hccheck in concord_scan) - running ones with seconds, lines and the last line; with id= that job, and " +
                   "when it has ended its answer (short unless detail=full); wait=N waits up to N seconds (at most 600) for it. " +
                   "Jobs live as long as the server: one still running when the server ends (the AI app closed) is stopped part-way, " +
                   "its process and children killed, and must be run again. The newest 50 ended ones are kept. A job's end is also " +
                   "sent as a log message.",
        ["cancel"] = "cancel id=: stops a running background job (its concord process and children; the workspace lock goes with them). The Concord window's Stop " +
                     "stops only the window's own runs, never these.",
        ["ask user"] = "ask user [id=]: the next open questionnaire question (or id=) put to the user through the client's own form " +
                       "(elicitation): one of the options or their own words, and a note; the answer is stored as the user's " +
                       "(concord ask answer). A client that cannot ask gets the question back to relay, then action=\"ask answer\".",
    };

    /// <summary>action=help: the long description and every argument of the commands topic names (all of the group's
    /// when none: one line each).</summary>
    internal static string Help(string group, string? topic)
    {
        var (g, actions, listed) = Grouped[group];
        if (topic is not { Length: > 0 })
            return listed.Description + "\n\nhelp topic=<one of: " + string.Join(", ", g.Commands) + "> gives a command's whole text.";
        if (OwnHelp.TryGetValue(topic, out var own) && OwnActions(group).Contains(topic)) return $"== {topic} (this server's own)\n{own}";
        var command = g.Commands.FirstOrDefault(c => c == topic || Shown(c) == topic || topic.StartsWith(Shown(c) + " ")) ??
                      actions.FirstOrDefault(a => a.Name == topic)?.Command;
        if (command == null) return $"no action '{topic}' in {group} (commands: {string.Join(", ", g.Commands)})";
        var t = Tools.First(x => x.Name == "concord_" + command);
        // the texts write a command's own form (action=begin); this tool takes it with the command's name (action="mo2 begin")
        var subs = actions.Where(a => a.Command == command && a.SubValue != null).Select(a => a.SubValue!).OrderByDescending(v => v.Length).ToList();
        var any = "(?:" + string.Join("|", subs.Select(Regex.Escape)) + ")";
        string Own(string s) => subs.Count == 0 || command == g.Name[8..] ? s
            : Regex.Replace(s, $"(?<!concord_[a-z_]+ )action=(\"?)({any}(?: ?[|/] ?{any}(?![\\w-]))*)\\1(?![\\w-])",
                m => "action=" + Regex.Replace(m.Groups[2].Value, any, v => $"\"{Shown(command)} {v.Value}\""));
        var sb = new StringBuilder($"== {command} (also callable as {t.Name})\n{Own(t.Description)}\narguments:\n");
        var req = (t.Schema["required"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToHashSet();
        foreach (var (k, p) in t.Schema["properties"]!.AsObject())
        {
            var type = p!["enum"] is JsonArray e ? string.Join("|", e.Select(x => x!.GetValue<string>()))
                : p["type"]?.GetValue<string>() == "array" ? "list of strings" : p["type"]?.GetValue<string>();
            var how = k == SubArgOf(t) ? " - in this tool: action=\"" + (command == g.Name[8..] ? "" : Shown(command) + " ") + "<value>\"" : "";
            sb.Append($"  {k} ({type}{(req.Contains(k) ? ", required" : "")}): {Own(p["description"]!.GetValue<string>())}{how}\n");
        }
        foreach (var n in Needs.Where(n => n.Tool == t.Name))
            sb.Append($"  needs: {(n.When.Length == 0 ? "always" : Own(n.When + (n.Values != null ? "=" + string.Join("|", n.Values) : "")))} -> {n.Needs.Replace("|", " or ")}\n");
        return sb.ToString().TrimEnd();
    }
}
