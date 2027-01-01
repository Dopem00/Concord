using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Cli;

/// <summary>"concord mcp": Concord as an MCP server on stdio (newline-delimited JSON-RPC 2.0), so Claude Code can call it.
/// Every tool runs the same command the CLI runs, as a child concord process with its printed output captured, so the two
/// never drift apart. Results are short summaries plus file paths in the workspace; Claude reads the files it needs, and
/// bulk data never passes through the chat. Calls run side by side; commands that write the workspace take its lock.</summary>
public static partial class McpServer
{
    private static readonly string[] KnownProtocols = ["2025-06-18", "2025-03-26", "2024-11-05"];

    internal sealed record Tool(string Name, string Description, JsonObject Schema, Func<JsonObject, string[]> Args);

    /// <summary>The input schema. Type: string | boolean | integer | string[]; "a|b|c" is a string with only those values
    /// (enum); "integer&gt;=N" an integer of at least N. A required list needs at least one item.</summary>
    internal static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] props)
    {
        var p = new JsonObject();
        var req = new JsonArray();
        foreach (var (name, type, desc, required) in props)
        {
            p[name] = type switch
            {
                "string[]" => required
                    ? new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["minItems"] = 1, ["description"] = desc }
                    : new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = desc },
                _ when type.Contains('|') => new JsonObject
                {
                    ["type"] = "string", ["enum"] = new JsonArray(type.Split('|').Select(v => (JsonNode)v).ToArray()), ["description"] = desc,
                },
                _ when type.StartsWith("integer>=") => new JsonObject { ["type"] = "integer", ["minimum"] = int.Parse(type[9..]), ["description"] = desc },
                _ => new JsonObject { ["type"] = type, ["description"] = desc },
            };
            if (required) req.Add(name);
        }
        return new JsonObject { ["type"] = "object", ["properties"] = p, ["required"] = req };
    }

    /// <summary>The arguments against the tool's schema: every required one present, each one of its declared type, one
    /// of its values (enum), not under its minimum, a required list not empty. The problem in one line, or null.</summary>
    internal static string? Invalid(JsonObject schema, JsonObject args)
    {
        var props = schema["properties"] as JsonObject ?? [];
        foreach (var r in (schema["required"] as JsonArray ?? []).Select(x => x!.GetValue<string>()))
            if (args[r] is null)
                return $"missing argument '{r}' ({props[r]?["description"]?.GetValue<string>()})";
        foreach (var (name, value) in args)
        {
            if (props[name] is not JsonObject p) return $"unknown argument '{name}' (known: {string.Join(", ", props.Select(x => x.Key))})";
            if (value is null) continue;
            var type = p["type"]!.GetValue<string>();
            var ok = type switch
            {
                "string" => value.GetValueKind() == JsonValueKind.String,
                "boolean" => value.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
                "integer" => value is JsonValue v && v.TryGetValue<int>(out _),
                "array" => value is JsonArray a && a.All(x => x?.GetValueKind() == JsonValueKind.String),
                _ => true,
            };
            if (!ok) return $"argument '{name}' must be {type switch { "array" => "a list of strings", "integer" => "a whole number", _ => "a " + type }}";
            if (p["enum"] is JsonArray values && !values.Any(x => x!.GetValue<string>() == value.GetValue<string>()))
                return $"argument '{name}' must be one of: {string.Join(" | ", values.Select(x => x!.GetValue<string>()))} (not '{value.GetValue<string>()}')";
            if (p["minimum"] is JsonValue min && value.GetValue<int>() < min.GetValue<int>())
                return $"argument '{name}' must be {min.GetValue<int>()} or more (not {value.GetValue<int>()})";
            if (p["minItems"] is not null && value is JsonArray { Count: 0 })
                return $"argument '{name}' needs at least one item";
        }
        return null;
    }

    /// <summary>What one value of an argument needs besides: tool, the argument and its values that need it (null: any
    /// value given), and the arguments needed ("a|b": one of them).</summary>
    internal sealed record Need(string Tool, string When, string[]? Values, string Needs);

    internal static readonly Need[] Needs =
    [
        new("concord_ask", "action", ["answer"], "id"), new("concord_ask", "action", ["answer"], "value"),
        new("concord_decide", "action", ["check", "put", "answer"], "file"), new("concord_decide", "action", ["queue"], "mods|all"),
        new("concord_decide", "action", ["show"], "mods"),
        new("concord_deliver", "action", ["install"], "to"),
        new("concord_rules", "action", ["off", "on"], "file"), new("concord_rules", "action", ["off", "on"], "id"),
        new("concord_test", "action", ["check", "record"], "id"), new("concord_test", "action", ["record"], "result"),
        new("concord_chronicle", "action", ["use", "drop"], "ids"), new("concord_chronicle", "action", ["draft"], "mod"),
        new("concord_chronicle", "step", ["check", "put"], "file"),
        new("concord_bridge", "action", ["use", "drop"], "ids"), new("concord_bridge", "op", null, "ids"),
        new("concord_map", "action", ["check", "put", "expand", "name"], "file"), new("concord_map", "action", ["show"], "mods"),
        new("concord_map", "action", ["draft"], "mods|all"),
        new("concord_rank", "action", ["propose", "check", "put"], "file"), new("concord_rank", "action", ["draft"], "jobs"),
        new("concord_crashes", "verdict", null, "number"),
        new("concord_logging", "action", ["fix"], "fix"),
        new("concord_skyrimnet", "key", null, "verdict"), new("concord_skyrimnet", "verdict", null, "key"),
        new("concord_live", "action", ["apply", "diff"], "file"), new("concord_live", "action", ["diff"], "old"),
        new("concord_ignore", "action", ["add", "remove"], "mods"),
        new("concord_lookup", "action", ["find-file", "dependents"], "target"),
        new("concord_dossier", "quest", null, "dialogue"), new("concord_dossier", "", null, "mods|all"),
        new("concord_controls", "", null, "mods|all"),
        new("concord_which", "", null, "paths|under|conflicts"),
        new("concord_settings", "action", ["set", "change"], "value"), new("concord_settings", "action", ["find", "set", "change", "undo"], "name"),
    ];

    /// <summary>An argument the given ones need and nobody gave (Needs), in one line, or null. A string counts when not
    /// empty, a list when it has items, a switch when true.</summary>
    internal static string? Unmet(Tool tool, JsonObject args)
    {
        static bool Given(JsonNode? n) => n switch
        {
            null => false,
            JsonArray a => a.Count > 0,
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>().Length > 0,
            JsonValue v when v.GetValueKind() == JsonValueKind.False => false,
            _ => true,
        };
        var props = tool.Schema["properties"] as JsonObject ?? [];
        foreach (var n in Needs.Where(n => n.Tool == tool.Name))
        {
            if (n.When.Length > 0 && !Given(args[n.When])) continue;
            var value = n.When.Length > 0 && args[n.When] is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? jv.GetValue<string>() : null;
            if (n.Values != null && (value == null || !n.Values.Contains(value))) continue;
            var any = n.Needs.Split('|');
            if (any.Any(a => Given(args[a]))) continue;
            if (n.Tool == "concord_settings" && value == "undo")
                return "action=undo needs name=, the id of the change. action=\"settings changes\" lists them.";
            var what = n.When.Length == 0 ? "this tool" : value != null ? $"{n.When}={value}" : n.When;
            return any.Length == 1
                ? $"{what} needs argument '{any[0]}' ({props[any[0]]?["description"]?.GetValue<string>()})"
                : $"{what} needs one of: {string.Join(", ", any.Select(a => $"'{a}'"))}";
        }
        return null;
    }

    private static readonly (string, string, string, bool) WorkspaceProp =
        ("workspace", "string", "Workspace folder (a write needs it named once).", false);

    /// <summary>offline=true: the command asks Nexus nowhere (--offline, the CLI's CONCORD_OFFLINE rule, M17), for an AI
    /// that keeps to the user's Internet = Never (AI test 21 Dec, finding 2: no tool had the switch).</summary>
    private static readonly (string, string, string, bool) OfflineProp =
        ("offline", "boolean", "Ask Nexus nowhere: use the cached answers however old (the user's Internet = Never; CONCORD_OFFLINE=1 does the same for every command).", false);

    private static string[] Offline(JsonObject a, string[] args) => a["offline"]?.GetValue<bool>() == true ? [.. args, "--offline"] : args;

    /// <summary>The words of "Put lost land back". --yes only through apply=true; an answer without it is only shown.</summary>
    private static string[] LandWords(string[] head, List<string> w, bool apply)
    {
        var l = head.ToList();
        var pick = w.ElementAtOrDefault(1) == "pick";
        for (var i = 1; i < w.Count; i++)
            if (w[i] is "--mod" or "--cell" && i + 1 < w.Count && !w[i + 1].StartsWith("--")) { l.AddRange([w[i], w[i + 1]]); i++; }
            else if (w[i] is "--use" or "--keep" or "--clear" or "--allow-overwrite" or "--json") l.Add(w[i]);
            else if (w[i] is not ("--yes" or "--dry-run") && !(i == 1 && w[i] is "look" or "pick" or "status"))
                throw new ArgumentException($"land: '{w[i]}' is not known. After land comes look, pick or status, then --mod NAME, --cell ID, --use, --keep, --clear, --allow-overwrite or --json");
        if (pick ? !apply : apply && w.ElementAtOrDefault(1) != "status") l.Add(pick ? "--dry-run" : "--yes");
        return l.ToArray();
    }

    /// <summary>A word that would be left out of a command that writes: refused, because then something else would be written than
    /// what the user was asked about. The words that mean yes are left out as before: only apply=true says that.</summary>
    private static void Unknown(string command, string word, params string[] withValue)
    {
        if (word is "--yes" or "--apply" or "--dry-run") return;
        throw new ArgumentException(withValue.Contains(word) ? $"{command}: {word} needs its value behind it (nothing was run)" : $"{command}: '{word}' is not known (nothing was run)");
    }

    private static string[] With(JsonObject a, params string[] head)
    {
        var list = head.ToList();
        if (a["workspace"]?.GetValue<string>() is { Length: > 0 } ws) list.AddRange(["--workspace", ws]);
        return list.ToArray();
    }

    internal static readonly Tool[] Tools =
    [
        new("concord_init",
            "Create (or reopen) the Concord workspace for one MO2 profile. Run once per profile before anything else. " +
            "The workspace holds caches, the catalog, state files and run logs; it is <instance>\\Concord\\<profile> by default.",
            Schema(("instance", "string", "MO2 instance folder (the one holding ModOrganizer.ini).", true),
                ("profile", "string", "MO2 profile name. Default: the instance's selected profile.", false),
                ("workspace", "string", "Workspace folder, if not the default.", false)),
            a =>
            {
                var l = new List<string> { "init", "--instance", a["instance"]!.GetValue<string>() };
                if (a["profile"]?.GetValue<string>() is { Length: > 0 } p) l.AddRange(["--profile", p]);
                if (a["workspace"]?.GetValue<string>() is { Length: > 0 } w) l.AddRange(["--workspace", w]);
                return l.ToArray();
            }),
        new("concord_inventory",
            "Build the virtual Data folder MO2 presents to the game (mods by priority, archives, overwrite), fingerprint every " +
            "mod, and report what changed since the last run (new / removed / changed / patched-only). First run on a big " +
            "list takes minutes (hashing); later runs use the hash cache. Writes state\\inventory.json.",
            Schema(WorkspaceProp), a => With(a, "inventory")),
        new("concord_deps",
            "Dependency graph and health: plugin masters, script type links, mod events (sent/listened). Reports missing " +
            "masters, scripts naming types nothing provides, orphan events. Writes state\\plugins.json, scripts.jsonl, " +
            "edges.jsonl, health.json.",
            Schema(WorkspaceProp), a => With(a, "deps")),
        new("concord_extract",
            "Per-mod catalog: config files (INI/TOML/JSON/YAML keys), MCM menus (MCM Helper and SkyUI, with options, help " +
            "text, defaults, ranges), SkyrimNet content (packages, actions, prompts, runtime registrations), animations " +
            "(FNIS/OAR), distributor files (SPID/KID/BOS/FLM/SkyPatcher), script events. Only mods whose fingerprint changed " +
            "are re-read unless force=true. Runs the inventory and the dependency graph first and writes their state too " +
            "(concord_inventory and concord_deps on their own are not needed). Writes catalog\\<mod>\\<fingerprint>.json and " +
            "state\\extract-summary.json.",
            Schema(WorkspaceProp, ("force", "boolean", "Re-read every mod even if cached.", false), OfflineProp),
            a => Offline(a, a["force"]?.GetValue<bool>() == true ? With(a, "extract", "--force") : With(a, "extract"))),
        new("concord_records",
            "Through houseCARL: quests (stages, fragments and their calls), scripted dialogue lines and script attachments of " +
            "the mod plugins; judges unlinked scripts (broken / partial / guarded / called-only / inert), lists missing " +
            "fragment scripts. MO2 must have the workspace's profile selected (houseCARL reads only that one). Unchanged " +
            "plugins are reused; force=true reads all. Writes state\\quests.jsonl, dialogue.jsonl, attachments.jsonl, the " +
            "census and which profile they came from.",
            Schema(WorkspaceProp, ("force", "boolean", "Ask houseCARL for every record again.", false)),
            a => a["force"]?.GetValue<bool>() == true ? With(a, "records", "--force") : With(a, "records")),
        new("concord_status",
            "Workspace summary: profile, last runs, when each first step ran and what to run next, one line per later stage " +
            "(maps, rankings, answers, settings, delivery, bridges, Chronicle, update baseline), data caveats.",
            Schema(WorkspaceProp), a => With(a, "status")),
        new("concord_which",
            "Which layer (mod, archive, game Data, overwrite) provides each Data path, winner first - the same answer the " +
            "game gets through MO2. Give paths, or under= a folder prefix.",
            Schema(WorkspaceProp, ("paths", "string[]", "Data-relative paths, e.g. scripts/foo.pex.", false),
                ("under", "string", "Folder prefix, e.g. skse/plugins/skyrimnet.", false),
                ("out", "string", "Write the full answer to this file (inside the workspace; a relative name goes to state\\) instead of printing it.", false),
                ("conflicts", "boolean", "Only paths whose copies DIFFER (SHA-256; identical copies are no conflict), with winner > loser " +
                    "counts; under= / mod= narrow it. Writes state\\conflicts.md + .jsonl.", false),
                ("mod", "string", "With conflicts: only paths this mod provides.", false),
                ("budget", "integer>=1", "MB of archive copies to read. With conflicts, for hashing (default 1024).", false)),
            a =>
            {
                var l = With(a, "which").ToList();
                if (a["conflicts"]?.GetValue<bool>() == true) l.Add("--conflicts");
                if (a["mod"]?.GetValue<string>() is { Length: > 0 } wm) l.AddRange(["--mod", wm]);
                if (a["budget"] is { } wb) l.AddRange(["--budget", wb.GetValue<int>().ToString()]);
                if (a["paths"] is JsonArray ps) l.AddRange(ps.Select(x => x!.GetValue<string>()));
                if (a["under"]?.GetValue<string>() is { Length: > 0 } u) l.AddRange(["--under", u]);
                if (a["out"]?.GetValue<string>() is { Length: > 0 } o) l.AddRange(["--out", o]);
                return l.ToArray();
            }),
        new("concord_place",
            "What changed one place of the game, and when: every mod that changes its land, objects, navmesh, light and weather, who wins, " +
            "what is lost, and when each mod came into this list, was updated, turned on or moved. since= answers \"it was fine yesterday, " +
            "what changed here?\". It cannot see game settings, the save, or scripts that name no place. Read-only for the game, MO2 and the mods.",
            Schema(WorkspaceProp, ("name", "string", "A place's name, X,Y, crash or save (or a cell ID; X,Y are grid numbers of Skyrim, so in another world use a name or an ID; crash or save: where the newest crash log or save was).", true),
                ("since", "string", "yesterday, played or yyyy-MM-dd. Only what changed since then; played is the last game.", false)),
            a =>
            {
                var place = a["name"]!.GetValue<string>();
                var l = (place is "crash" or "save" ? With(a, "place", "--" + place) : With(a, "place", place)).ToList();
                if (a["since"]?.GetValue<string>() is { Length: > 0 } s) l.AddRange(["--since", s]);
                return l.ToArray();
            }),
        new("concord_clashes",
            "Which records of a mod other plugins change too, field by field: what the mod loses (the later plugin's values are " +
            "used) and what it changes of others. Every record is sorted into look (something the mod did is gone and nobody " +
            "seems to have meant it), wanted (a known patch or a tool's output, or both changed it: counted apart) and harmless. " +
            "The answer has the counts and the top cards (plugin, record type, how many, why, first ids); the files it names hold " +
            "every record with its values before, the mod's and now. name= shows one record. Without mods=, the last answer again. " +
            "The first read takes about 20-60 s on a big list, the same mods again a second or two. Plugin records only: SkyPatcher, " +
            "SPID and KID change them in the running game and are not seen. Read-only for the game, MO2 and the mods; answers " +
            "(this is fine, ask me later) are the player's, on the Record clashes page.",
            Schema(WorkspaceProp, ("mods", "string[]", "MO2 mod folder names, one or several.", false),
                ("name", "string", "Record, script, event, key or plugin (clashes: a record's id, editor id or name: 0354EE, 0354EE:Skyrim.esm).", false),
                ("filter", "string", "look|wanted|harmless|wins, TYPE or text (clashes: look is the default; wins: where the mod wins; a record type: NPC_, REFR ...).", false),
                ("limit", "integer>=1", "Most items to list (clashes: default 5 cards, 3 records).", false)),
            a =>
            {
                var l = With(a, "clashes", "read").ToList();
                if (a["mods"] is JsonArray { Count: > 0 } m) l.AddRange(["--mod", string.Join(";", m.Select(x => x!.GetValue<string>()))]);
                if (a["name"]?.GetValue<string>() is { Length: > 0 } n) l.AddRange(["--name", n]);
                if (a["filter"]?.GetValue<string>() is { Length: > 0 } f) l.AddRange(["--filter", f]);
                if (a["limit"] is { } k) l.AddRange(["--limit", k.GetValue<int>().ToString()]);
                return l.ToArray();
            }),
        new("concord_clashes_fix",
            "Put a mod's lost values back (Record clashes): one patch plugin, 'Concord - Record Choices Patch', in a mod folder of its " +
            "own, made anew from every record the player chose. args = the CLI words after 'clashes fix': --mod NAME with --card CARD " +
            "(the card ids are in the clashes answer's file: loses|look|Other.esp|NPC_) or --record 0354EE:Skyrim.esm adds a choice, " +
            "--drop with them takes one back, no words makes the patch anew. Without apply=true this is the preview: every old and new " +
            "value and what is left out and why. apply=true writes exactly the patch shown last, after the user's yes; MO2 and the game " +
            "must be closed. args = changes lists the patches written, undo ID (apply=true) takes the last write back and the one before it returns, undo ID --all takes back every write. Scripts, face tints, " +
            "quests and walking paths are not written. args starting with 'land' put lost LAND back (ground shape, colours, textures) in a " +
            "patch of its own: land shows what is lost, who takes it and what comes back, with apply=true it writes the patch shown last; " +
            "land pick --cell ID;ID with --mod NAME --use, --keep or --clear is the player's answer where two mods changed the same ground on " +
            "purpose (ask the player, never answer for them; apply=true keeps it, then run land again); land status; undo ID as above.",
            Schema(WorkspaceProp, ("args", "string[]", "clashes fix: the CLI words after it", false),
                ("apply", "boolean", "clashes fix: write it", false)),
            a =>
            {
                var w = (a["args"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToList();
                var apply = a["apply"]?.GetValue<bool>() == true;
                if (w is ["changes", ..]) return With(a, "xfix", "changes");
                // the ID must be the one the user is asked about
                if (w is ["undo", var id, ..] && !id.StartsWith('-')) return [.. With(a, "xfix", "undo"), id, .. w.Contains("--all") ? new[] { "--all" } : [], .. apply ? new[] { "--apply" } : []];
                if (w is ["land", ..]) return LandWords(With(a, "land", w.ElementAtOrDefault(1) is "pick" or "status" ? w[1] : "look"), w, apply);
                var l = With(a, "clashes", "fix").ToList();
                // --yes only through apply=true (the user's yes), also not as the "value" of another option
                for (var i = 0; i < w.Count; i++)
                    if (w[i] is "--mod" or "--card" or "--record" && i + 1 < w.Count && !w[i + 1].StartsWith("--")) { l.AddRange([w[i], w[i + 1]]); i++; }
                    else if (w[i] is "--drop" or "--allow-overwrite" or "--json" || !w[i].StartsWith('-')) l.Add(w[i]);
                    // left out without a word, the command would write the patch anew from the old choices, and not what the user was asked about
                    else Unknown("clashes fix", w[i], "--mod", "--card", "--record");
                if (apply) l.Add("--yes");
                return l.ToArray();
            }),
        new("concord_ignore",
            "Show or change the workspace ignore list: mods every analysis treats as disabled although MO2 has them " +
            "enabled (their files, archives and plugins are left out), e.g. a mod still in development.",
            Schema(WorkspaceProp, ("action", "list|add|remove", "'list' (default), 'add' or 'remove'.", false),
                ("mods", "string[]", "MO2 mod folder names, for add/remove.", false)),
            a =>
            {
                var action = a["action"]?.GetValue<string>() ?? "list";
                return action == "list" ? With(a, "ignore")
                    : With(a, ["ignore", action, .. (a["mods"] as JsonArray ?? []).Select(x => x!.GetValue<string>())]);
            }),
        new("concord_pex",
            "Read the winning compiled copy of scripts without a decompiler: parent, properties, functions, and every " +
            "call with its literal arguments (temps shown as what they were made from), writes, rolls, and the mod events " +
            "it listens for with what each sender passes (strArg / numArg or pushed values).",
            Schema(WorkspaceProp, ("scripts", "string[]", "Script names, e.g. PD_DefeatHandler.", true)),
            a => With(a, ["pex", .. (a["scripts"] as JsonArray ?? []).Select(x => x!.GetValue<string>())])),
        new("concord_report",
            "Reports, facts only. kind=early (default): what to act on before mapping - caveats, mapping progress, problems, " +
            "settings files other mods replace, likely job competitors, key clashes -> state\\early-report.md (choices made on " +
            "it are provisional). ingame: books, powers, items, dialogue that open menus or change MCM values. configs: each " +
            "config file's role. gameini: the game INIs as the engine resolves them, values it ignores, mod settings that " +
            "replace game settings.",
            Schema(WorkspaceProp, ("kind", "early|ingame|configs|gameini", "early (default) | ingame | configs | gameini.", false)),
            a => With(a, "report", a["kind"]?.GetValue<string>() is { Length: > 0 } k ? k : "early")),
        new("concord_strings",
            "Strings in a mod's SKSE plugin DLLs: by default only UI-like ones - the labels and tooltips of a menu the DLL " +
            "builds itself (SKSE Menu Framework, PrismaUI, ImGui), which no MCM reading shows. filter narrows them; all=true " +
            "lists every printable string. Use with the dossier's 'SKSE plugins' section to name a DLL menu's settings.",
            Schema(WorkspaceProp, ("mod", "string", "MO2 mod folder name.", true),
                ("filter", "string", "Only strings containing this text.", false),
                ("all", "boolean", "Every printable string, not only UI-like ones.", false),
                ("limit", "integer>=1", "Most strings to list per DLL (default 600).", false)),
            a =>
            {
                var l = With(a, "strings", a["mod"]!.GetValue<string>()).ToList();
                if (a["filter"]?.GetValue<string>() is { Length: > 0 } f) l.AddRange(["--filter", f]);
                if (a["all"]?.GetValue<bool>() == true) l.Add("--all");
                if (a["limit"] is JsonValue lv && lv.TryGetValue<int>(out var n)) l.AddRange(["--limit", n.ToString()]);
                return l.ToArray();
            }),
        new("concord_symptom",
            "Something the player sees in the game (purple things, no sound, NPCs don't attack ...): the likely causes in this " +
            "list's files. Found (the file proves the fault), possible (not proven; easiest step first), looked at and fine, " +
            "cannot be seen from files. Never say 'this is the cause' for a possible one. Skyrim does not start: wontstart. " +
            "A crash: crashes. Every dark face: hccheck. Writes nothing.",
            Schema(WorkspaceProp, ("filter", "string", "The symptom's id or the player's words; none = the list of symptoms.", false)),
            a => a["filter"]?.GetValue<string>() is { Length: > 0 } f ? With(a, "symptom", f) : With(a, "symptom", "list")),
        new("concord_wontstart",
            "Why Skyrim does not open: eight quick checks of the list (missing masters, damaged plugins, SKSE, too many plugins ...), " +
            "the answer first, then the mod and what helps. Needs no extract. Changes nothing in MO2, the game or the mods; writes " +
            "state\\wontstart.md. Its commands are for the player's command line; from here a mod or plugin goes off with mo2 set, " +
            "after the player's yes.",
            Schema(WorkspaceProp), a => With(a, "wontstart")),
        new("concord_takeout",
            "Before a mod is turned off: which plugins and mods need it, and what it leaves in a save (scripts, quests, items). A " +
            "preview: it changes nothing in MO2, the game or the save; writes state\\takeout\\MOD.md. The switch itself: mo2 set " +
            "(first each plugin it names, then the mod; --with-plugins is only on the command line).",
            Schema(WorkspaceProp, ("mod", "string", "The mod's folder name.", true), ("save", "string", "A save's name or path (default: the newest).", false)),
            a => a["save"]?.GetValue<string>() is { Length: > 0 } s ? With(a, "takeout", a["mod"]!.GetValue<string>(), "--save", s) : With(a, "takeout", a["mod"]!.GetValue<string>())),
        new("concord_menus",
            "Decompile every SkyUI MCM script through houseCARL (cached per script version) and read each option's page, " +
            "section, help text, slider default / range and menu choices from the source. Writes state\\menus.json; " +
            "dossiers, the job scan and map checks use it. Run after concord_records (before it, menu names and pages set in " +
            "quest records and runtime options are left out).",
            Schema(WorkspaceProp), a => With(a, "menus")),
        new("concord_sheet",
            "The settings sheet (stage S6 input): every settable option - SkyUI / MCM Helper menu options and the keys of " +
            "settings files - with its id, kind, page / section, range, choices, help, live value and the user's own value " +
            "(from MCM Memory and the user's file layers). mods= prints those sheets; none = rebuild every sheet.",
            Schema(WorkspaceProp, ("mods", "string[]", "Mods to print.", false), ("full", "boolean", "No size cap.", false)),
            a =>
            {
                var l = With(a, ["sheet", .. (a["mods"] as JsonArray ?? []).Select(x => x!.GetValue<string>())]).ToList();
                if (a["full"]?.GetValue<bool>() == true) l.Add("--full");
                return l.ToArray();
            }),
        new("concord_hotkeys",
            "The hotkey table (rule B13): every key bound by MCM keymaps, settings files and SkyrimNet's native hotkeys, " +
            "converted to SKSE input codes (scan codes, mouse 256+, gamepad 266+); clash candidates (one key, two mods) with " +
            "each binding's help text so contexts (always / scene / menu) can be judged; free common keys. Reads the sheets - " +
            "run concord_sheet first. Writes state\\hotkeys.md and state\\hotkeys.json.",
            Schema(WorkspaceProp), a => With(a, "hotkeys")),
        new("concord_keys",
            "A config file's keys exactly as Concord flattens them (INI / TOML / JSON / YAML - the ids config settings use), " +
            "each with its value and the author's comment that documents it. Any file path; read-only.",
            Schema(WorkspaceProp, ("file", "string", "Absolute path of the config file.", true)),
            a => With(a, "keys", a["file"]!.GetValue<string>())),
        new("concord_skyrimnet",
            "The SkyrimNet layer (stage S8). action=layers: the content library resolved as SkyrimNet resolves it (layers in " +
            "priority order, every path's copies, files SkyrimNet no longer loads). prompts | actions | triggers | awareness | usage " +
            "(requests per model / agent from the request logs) | turns (0.28 turn-taking: dead settings, overrides without speech_turn, " +
            "reserved _skyrimnet key, Conversation.yaml) | recall (0.28 rc3: Decision Gate and its decisions route, recall settings, " +
            "Record Recall Debug, Stream Audio, `*` carry-over tags, gate template overrides, Fateless models): one audit; world: the user's world-rules pack (found by name and " +
            "content, or pinned with layer=) and every other prompt on the same topics, to read against it, then the world check; " +
            "worldcheck: the world rules against bridge texts and Chronicle meanings from the stored state (no profile read) - code " +
            "errors / warnings and the text / rule pairs only Claude can judge (world-check.md); with key= verdict= note= it stores " +
            "Claude's verdict on one pair, with file= many (one 'KEY verdict note' line each); ban= / unban= edit the banned terms; audit: all of them + " +
            "state\\skyrimnet\\SUMMARY.md. Live registries (decorators, runtime actions, event types) and " +
            "render evidence come from SkyrimNet.log of the last game session.",
            Schema(WorkspaceProp, ("action", "layers|prompts|turns|recall|world|worldcheck|actions|triggers|awareness|usage|audit", "layers | prompts | turns | recall | world | worldcheck | actions | triggers | awareness | usage | audit", false),
                ("layer", "string", "world: pin this SkyrimNet layer id as the world-rules pack.", false),
                ("key", "string", "worldcheck: the pair's key from world-check.md (with verdict and note).", false),
                ("verdict", "fits|bends|contradicts", "worldcheck: fits | bends | contradicts.", false),
                ("note", "string", "worldcheck: what the text says against the rule (needed for bends / contradicts).", false),
                ("file", "string", "worldcheck: a verdict file, one line per pair: KEY fits|bends|contradicts NOTE.", false),
                ("ban", "string", "worldcheck: a term no bridge or Chronicle text may use (several: separated by ';').", false),
                ("unban", "string", "worldcheck: remove banned terms (';'-separated).", false),
                ("skse_logs", "string", SkseLogsText, false)),
            a =>
            {
                var l = With(a, "skyrimnet", a["action"]?.GetValue<string>() is { Length: > 0 } x ? x : "audit").ToList();
                if (a["file"]?.GetValue<string>() is { Length: > 0 } vf) l.AddRange(["judge", "--file", vf]);
                else if (a["key"]?.GetValue<string>() is { Length: > 0 } key)
                    l.AddRange(["judge", key, a["verdict"]?.GetValue<string>() ?? "", a["note"]?.GetValue<string>() ?? ""]);
                else if (a["ban"]?.GetValue<string>() is { Length: > 0 } ban) l.AddRange(["ban", .. ban.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]);
                else if (a["unban"]?.GetValue<string>() is { Length: > 0 } unban) l.AddRange(["unban", .. unban.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]);
                if (a["layer"]?.GetValue<string>() is { Length: > 0 } layer) l.Add(layer);
                if (a["skse_logs"]?.GetValue<string>() is { Length: > 0 } d) l.AddRange(["--skse-logs", d]);
                return l.ToArray();
            }),
        new("concord_ask",
            "The questionnaire (S0 setup, S5 play style / AI / content): action=status lists the questions that apply to this " +
            "modlist and which are answered; action=answer id= value= [note=] records an answer; action=show lists all answers.",
            Schema(WorkspaceProp, ("action", "status|answer|show", "status | answer | show", true), ("id", "string", "Question id (answer).", false),
                ("value", "string", "An option, or the user's own words (answer).", false), ("note", "string", "Extra detail (answer).", false)),
            a =>
            {
                var l = With(a, "ask", a["action"]!.GetValue<string>()).ToList();
                if (a["id"]?.GetValue<string>() is { Length: > 0 } id) l.Add(id);
                if (a["value"]?.GetValue<string>() is { Length: > 0 } v) l.Add(v);
                if (a["note"]?.GetValue<string>() is { Length: > 0 } n) l.AddRange(["--note", n]);
                return l.ToArray();
            }),
        new("concord_decide",
            "Per-setting decisions (S6), stored at decisions\\settings\\<mod>.json and reconciled with the user's own values " +
            "(their value wins unless the decision is required - then it is flagged). action=auto [mods=] [dry_run=true]: " +
            "the rows code decides itself, only where nothing is decided yet - the user's own values kept (A3), per-mod " +
            "debug / logging switches off (B14, where off is unambiguous), technical mods no job touches kept as they are; " +
            "every reason starts with 'code:'. Run it first; Claude decides the rest: action=queue mods=[...] shows a mod's " +
            "undecided settings as numbered items (sibling files and repeated options merged, grouped by feature, with the answers " +
            "and job decisions that bear on it; items marked [check: ...] need their own line; all=true writes every queue and batch " +
            "files of several mods); action=answer file= stores exceptions-only answers (per mod a 'mod:' block - the items decided, " +
            "one 'rest' line for the others; one file may answer a whole batch; dry_run=true checks only). " +
            "action=status | check file= | put file= | show mods=.",
            Schema(WorkspaceProp, ("action", "auto|queue|answer|status|check|put|show", "auto | queue | answer | status | check | put | show", true),
                ("file", "string", "Decision file (check / put) or answer file (answer).", false),
                ("mods", "string[]", "For show and queue; for auto: only these mods (default all).", false),
                ("all", "boolean", "queue: every mod with undecided settings (counts, and batch files staging\\decide\\batch-NN.md).", false),
                ("batch", "integer>=1", "queue all=true: tokens per batch file (default 25000).", false),
                ("dry_run", "boolean", "auto: count only, write nothing; answer: check only.", false)),
            a =>
            {
                var l = With(a, "decide", a["action"]!.GetValue<string>()).ToList();
                if (a["file"]?.GetValue<string>() is { Length: > 0 } f) l.Add(f);
                if (a["mods"] is JsonArray ms) l.AddRange(ms.Select(x => x!.GetValue<string>()));
                if (a["all"]?.GetValue<bool>() == true) l.Add("--all");
                if (a["batch"] is { } b) l.AddRange(["--batch", b.ToString()]);
                if (a["dry_run"]?.GetValue<bool>() == true) l.Add("--dry-run");
                return l.ToArray();
            }),
        new("concord_deliver",
            "Delivery (S7). action=build: route every decided change (MCM Memory profile, MCM Recorder recording, config " +
            "patches, the game INIs, manual list) and build it in staging with MANUAL.md / FLAGS.md / REPORT.md - nothing " +
            "outside the workspace is touched. action=install to=NAME: make the NEW profile NAME from the workspace's (its " +
            "lists, settings, INIs; no saves) and install there only - never into the played profile; refuses while MO2 or the " +
            "game runs; backs up first; reports files in MO2's overwrite that beat the delivery. Only with the user's yes. An " +
            "existing Concord profile that no longer matches the played one (mods / plugins enabled, their order) is refused " +
            "with the list; resync=true copies the played profile's lists into it again (backed up; Concord's own mods kept). " +
            "action=verify: every delivered file must win in that profile, and it must match the played one. " +
            "action=install-test: the self-test in a sandbox.",
            Schema(WorkspaceProp, ("action", "build|install|verify|install-test", "build | install | verify | install-test", true),
                ("to", "string", "install / verify: the new profile's name, e.g. \"Concord Test\".", false),
                ("resync", "boolean", "install: copy the played profile's mod and plugin lists into the existing Concord profile first.", false)),
            a =>
            {
                var l = With(a, "deliver", a["action"]!.GetValue<string>()).ToList();
                if (a["to"]?.GetValue<string>() is { Length: > 0 } to) l.AddRange(["--to", to]);
                if (a["resync"]?.GetValue<bool>() == true) l.Add("--resync");
                return l.ToArray();
            }),
        new("concord_recipe",
            "Recipe writers (DESIGN 51 writing half, item 2): SPID / KID / SkyPatcher lines from a recipe file " +
            "({\"mod\": \"X\", \"recipes\": [{\"id\": \"r1\", \"what\": \"keyword\", \"form\": \"X.esp|0x800\", \"to\": {\"faction\": \"BanditFaction\", \"level\": \">=10\"}}]}; " +
            "KID: to.items = an item type; SkyPatcher: record=, where={filter keys}, change={operations}). Every line is built and checked against the " +
            "bundled grammars (SPID 7.3.0, KID 4.1.0, SkyPatcher 8.0.1) and the installed DLL's file version; a recipe the grammar cannot express, a token " +
            "it does not have, or a feature newer than the installed DLL is refused with the reason. action=plan file=: the dry run with each file's diff " +
            "(state\\recipes\\plan.md); to=NAME: another mod folder than 'Concord - Recipes'. A file MO2's overwrite folder also holds is refused " +
            "(the CLI's --allow-overwrite writes it anyway). action=apply: writes exactly the preview into one Concord-owned file per mod and tool in " +
            "that mod folder (MO2 and the game closed; backup, read-back, ledger; only with the user's yes). action=list; action=undo [id=]: takes an " +
            "apply back (the last by default; only with the user's yes).",
            Schema(WorkspaceProp, ("action", "plan|apply|list|undo", "plan | apply | list (default) | undo", true),
                ("file", "string", "plan: the recipe file (JSON).", false),
                ("to", "string", "plan: the mod folder (default 'Concord - Recipes').", false),
                ("id", "string", "undo: an apply id (default: the last).", false)),
            a =>
            {
                var action = a["action"]!.GetValue<string>();
                var l = With(a, "recipe", action).ToList();
                if (action == "plan" && a["file"]?.GetValue<string>() is { Length: > 0 } f) l.AddRange(["--file", f]);
                if (action == "plan" && a["to"]?.GetValue<string>() is { Length: > 0 } to) l.AddRange(["--mod-folder", to]);
                // the MCP approval (OutsideWrite) is the user's yes: undo runs, it does not stop at its preview
                if (action == "undo") l.AddRange(a["id"]?.GetValue<string>() is { Length: > 0 } id ? [id, "--apply"] : ["--apply"]);
                return l.ToArray();
            }),
        new("concord_bridge",
            "Bridges (S9): the AI decides, the mod executes. Specs: the shipped library (bridges\\, use / drop ids=) or " +
            "decisions\\bridges\\*.yaml. action: status | check [ids=] (incl. houseCARL: forms, alias names) | draft [mods=] (a spec " +
            "draft per feature a job decision leaves behind - facts only, the rest TODO, into staging\\bridges\\drafts) | build (Papyrus + " +
            "SkyrimNet action files, compiled and verified into staging\\bridges; nothing outside the workspace) | migrate " +
            "[op=use|drop ids=[\"Mod|file\"]] (pre-Beta 25 SkyrimNet files) | install-test (sandbox) | install [to=] (into the " +
            "new profile the delivery made, never the played one; houseCARL extends Concord Bridges.esp, so MO2 must have that " +
            "profile selected; refuses while MO2 or the game runs; backs up first). How: the concord-bridge skill.",
            Schema(WorkspaceProp, ("action", "status|check|use|drop|draft|migrate|build|install-test|install", "status | check | use | drop | draft | migrate | build | install-test | install", true),
                ("ids", "string[]", "Bridge ids (check: limit to these; use / drop: required) or Mod|file keys (migrate).", false),
                ("mods", "string[]", "draft: only these mods (default: every feature left behind).", false),
                ("op", "use|drop", "migrate only: use | drop the ids.", false),
                ("to", "string", "install: the new profile (default: where the delivery went).", false),
                ("skse_logs", "string", SkseLogsText, false)),
            a =>
            {
                var head = new List<string> { "bridge", a["action"]!.GetValue<string>() };
                if (a["op"]?.GetValue<string>() is { Length: > 0 } op) head.Add(op);
                var l = With(a, [.. head, .. (a["ids"] as JsonArray ?? []).Select(x => x!.GetValue<string>()),
                    .. (a["mods"] as JsonArray ?? []).Select(x => x!.GetValue<string>())]).ToList();
                if (a["skse_logs"]?.GetValue<string>() is { Length: > 0 } d) l.AddRange(["--skse-logs", d]);
                if (a["to"]?.GetValue<string>() is { Length: > 0 } to) l.AddRange(["--to", to]);
                return l.ToArray();
            }),
        new("concord_rules",
            "The rules every stage reads (M9): the shipped ones plus this workspace's changes (<workspace>\\rules\\, the user's - " +
            "they win) and Claude's per-modlist additions. action=status: every difference. action=show [file=general|jobs|ranking|" +
            "questions|bridge-guards]: the effective set, changes marked (written to state\\rules\\); file=jobs prints one line per job " +
            "(full=true: the whole YAML with the match patterns). action=check: the changes " +
            "apply cleanly and every untouched rule is as shipped. action=off|on file= id= [why=]: switch one rule off or back on.",
            Schema(WorkspaceProp, ("action", "status|show|check|off|on", "status | show | check | off | on", true),
                ("file", "general|jobs|ranking|questions|bridge-guards", "general | jobs | ranking | questions | bridge-guards", false),
                ("id", "string", "off / on: the rule id (B11, a job / criterion / question id, a guard name).", false),
                ("why", "string", "off: the user's reason.", false),
                ("full", "boolean", "show file=jobs: the whole YAML, match patterns included.", false)),
            a =>
            {
                var l = With(a, "rules", a["action"]!.GetValue<string>()).ToList();
                if (a["full"]?.GetValue<bool>() == true) l.Add("--full");
                var at = 2;
                if (a["file"]?.GetValue<string>() is { Length: > 0 } f) l.Insert(at++, f);
                if (a["id"]?.GetValue<string>() is { Length: > 0 } id) l.Insert(at++, id);
                if (a["why"]?.GetValue<string>() is { Length: > 0 } w) l.AddRange(["--why", w]);
                return l.ToArray();
            }),
        new("concord_verify",
            "Verify (S11): Concord's packages (bridges, Chronicle) vs the profile and the virtual Data folder (enabled, plugin " +
            "active, files winning), and what the last game session's logs say - bridge actions done / blocked and why, Chronicle " +
            "events, Papyrus errors in Concord's scripts, SkyrimNet registering Concord's actions and decorators, SKSE plugins " +
            "that did not load - plus the recorded in-game tests -> state\\verify.md. Reads logs while the game runs.",
            Schema(WorkspaceProp, ("my_games", "string", MyGamesText, false)),
            a =>
            {
                var l = With(a, "verify").ToList();
                if (a["my_games"]?.GetValue<string>() is { Length: > 0 } d) l.AddRange(["--my-games", d]);
                return l.ToArray();
            }),
        new("concord_test",
            "In-game tests (M8, with DevBench). action=plan [ids=]: a step-by-step DevBench test plan per chosen bridge / Chronicle " +
            "entry -> state\\tests\\<id>.md. action=export [ids=]: the same plans as DevBench scenarios (state\\tests\\<id>.scenario.json, " +
            "steps for DevBench's scenario tool with <placeholders> for what only the live game knows); the answer names the DevBench " +
            "Companion skill that runs them (devbench-in-game-testing; screenshots devbench-screenshots, launch skyrim-autopilot). " +
            "action=check id= [since=\"yyyy-MM-dd HH:mm\"]: what the Papyrus log shows for that bridge " +
            "id / Chronicle type (or 'chronicle') since a time, with a proposed result. action=record id= result=passed|failed|" +
            "blocked|partial [note=]: store the result with the log lines as evidence (decisions\\tests).",
            Schema(WorkspaceProp, ("action", "plan|export|check|record", "plan | export | check | record", true), ("ids", "string[]", "plan / export: limit to these ids.", false),
                ("id", "string", "check / record: a bridge id or Chronicle type.", false), ("since", "string", "check: yyyy-MM-dd HH:mm.", false),
                ("result", "passed|failed|blocked|partial", "record: passed | failed | blocked | partial.", false), ("note", "string", "record: what happened.", false)),
            a =>
            {
                var l = With(a, "test", a["action"]!.GetValue<string>()).ToList();
                var at = 2;
                foreach (var x in a["ids"] as JsonArray ?? []) l.Insert(at++, x!.GetValue<string>());
                if (a["id"]?.GetValue<string>() is { Length: > 0 } id) l.Insert(at++, id);
                if (a["result"]?.GetValue<string>() is { Length: > 0 } res) l.Insert(at++, res);
                if (a["since"]?.GetValue<string>() is { Length: > 0 } s) l.AddRange(["--since", s]);
                if (a["note"]?.GetValue<string>() is { Length: > 0 } n) l.AddRange(["--note", n]);
                return l.ToArray();
            }),
        new("concord_update",
            "Update runs (S12). action=status: refresh inventory, extraction and sheets (unless no_extract=true), compare with " +
            "the last accepted run - mods new / changed / patched / removed and what changed inside them, stale maps, jobs to " +
            "re-rank, broken decisions, SkyrimNet / houseCARL updates, bridges and Chronicle against new entry points - the work " +
            "list in pipeline order -> runs\\<time>-update\\UPDATE.md. action=renames: renamed mod folders (same files, or the " +
            "same Nexus page); apply=true moves their maps, decisions and hand-offs (backup first) - before mapping anything " +
            "new. action=accept: the current state becomes the baseline.",
            Schema(WorkspaceProp, ("action", "status|renames|accept", "status | renames | accept", true),
                ("no_extract", "boolean", "status only: compare without refreshing inventory / extraction / sheets.", false),
                ("apply", "boolean", "renames only: carry the work over (default: preview).", false),
                ("skse_logs", "string", SkseLogsText, false)),
            a =>
            {
                var l = With(a, "update", a["action"]!.GetValue<string>()).ToList();
                if (a["no_extract"]?.GetValue<bool>() == true) l.Add("--no-extract");
                if (a["apply"]?.GetValue<bool>() == true) l.Add("--apply");
                if (a["skse_logs"]?.GetValue<string>() is { Length: > 0 } d) l.AddRange(["--skse-logs", d]);
                return l.ToArray();
            }),
        new("concord_chronicle",
            "The Chronicle (S10): every running event chain, what each character knows of it, the clock that moves it on. " +
            "Entries: the shipped library (chronicle\\, use / drop ids=) or decisions\\chronicle\\*.yaml. action: status | check " +
            "[ids=] (incl. houseCARL) | draft mod= (a skeleton from its quests, stages and stage-setting dialogue) | build " +
            "(catalogue, SkyrimNet layer, compiled runtime into staging; nothing outside the workspace) | install-test | install " +
            "[to=] (into the new profile the delivery made, never the played one; MO2 must have it selected; refuses while MO2 " +
            "or the game runs; backs up first) | compact step=plan [save=] [keep=] (older history entries the same people know, " +
            "with the facts each summary must keep) | step=check file= | step=put file= [to=] (applied at that save's next " +
            "load where the entries still match). How: the concord-chronicle skill.",
            Schema(WorkspaceProp, ("action", "status|check|use|drop|draft|build|install-test|install|compact", "status | check | use | drop | draft | build | install-test | install | compact", true),
                ("ids", "string[]", "Catalogue type ids (check: limit; use / drop: required).", false),
                ("mod", "string", "MO2 mod folder name (draft).", false),
                ("to", "string", "install / compact put: the new profile (default: where the delivery went).", false),
                ("step", "plan|check|put", "compact: plan | check | put", false),
                ("file", "string", "compact check / put: the plan file", false),
                ("save", "string", "compact plan: the save id (default: the newest mirror)", false),
                ("keep", "integer>=0", "compact plan: newest entries per chronicle left as they are (default 8)", false),
                ("skse_logs", "string", SkseLogsText, false)),
            a =>
            {
                var l = With(a, ["chronicle", a["action"]!.GetValue<string>()]).ToList();
                var compact = a["action"]!.GetValue<string>() == "compact";
                if (compact)
                {
                    l.Insert(2, a["step"]?.GetValue<string>() ?? "plan");
                    if ((a["file"] ?? a["save"])?.GetValue<string>() is { Length: > 0 } target) l.Insert(3, target);
                    if (a["keep"] is { } keep) l.AddRange(["--keep", keep.ToString()]);
                }
                // compact takes neither: put in front of the step, ids=["put", FILE] was read as the step the user is asked
                // about, and nobody was asked (review S1)
                else
                {
                    if (a["mod"]?.GetValue<string>() is { Length: > 0 } m) l.Insert(2, m);
                    l.InsertRange(2, (a["ids"] as JsonArray ?? []).Select(x => x!.GetValue<string>()));
                }
                if (a["skse_logs"]?.GetValue<string>() is { Length: > 0 } d) l.AddRange(["--skse-logs", d]);
                if (a["to"]?.GetValue<string>() is { Length: > 0 } to) l.AddRange(["--to", to]);
                return l.ToArray();
            }),
        new("concord_profile",
            "What every mod is (assets, patch, scripts, SKSE plugin, settings, SkyrimNet content, generated output...) and " +
            "whether it needs a feature map from Claude or gets an automatic one. Writes state\\profiles.json.",
            Schema(WorkspaceProp), a => With(a, "profile")),
        new("concord_dossier",
            "The page to read before mapping a mod: identity, facts, links, health, every setting, quests with stage " +
            "fragments, attachments, script signals (hotkeys, timers, random rolls, events), and its dialogue summarised " +
            "by quest (functions the lines call, stages they set, values they set; player choices and NPC lines with " +
            "examples). Capped at 40k characters unless full=true. dialogue=true prints every dialogue line word for word " +
            "instead (prompt, response, calls, values set) - pass quest=<editor id> for a big mod. all=true writes every " +
            "mod's dossier to catalog\\<mod>\\<fingerprint>.dossier.md instead of printing.",
            Schema(WorkspaceProp, ("mods", "string[]", "MO2 mod folder names.", false),
                ("full", "boolean", "No size cap.", false), ("all", "boolean", "Write every dossier to the catalog.", false),
                ("dialogue", "boolean", "Every dialogue line of the mods. Instead of the dossier.", false),
                ("quest", "string", "Only this quest's lines. With dialogue=true; the quest's editor id.", false)),
            a =>
            {
                var l = With(a, ["dossier", .. (a["mods"] as JsonArray ?? []).Select(x => x!.GetValue<string>())]).ToList();
                if (a["full"]?.GetValue<bool>() == true) l.Add("--full");
                if (a["all"]?.GetValue<bool>() == true) l.Add("--all");
                if (a["dialogue"]?.GetValue<bool>() == true) l.Add("--dialogue");
                if (a["quest"]?.GetValue<string>() is { Length: > 0 } quest) l.AddRange(["--quest", quest]);
                return l.ToArray();
            }),
        new("concord_controls",
            "A mod's control table, read from its code (no AI): every setting (by dossier id) with the names that carry it " +
            "in code, its random rolls that decide something - the chance each is compared with and the switches around " +
            "it, linked to the settings behind them, and what it does when it hits - the actions (mod events it listens " +
            "to with handler parameters, events it sends, quest stages and what they run, functions other mods call, " +
            "SkyrimNet actions, hotkeys, in-game menus, dialogue) and the states it keeps (globals, quests, factions, " +
            "storage keys). Writes state\\controls\\<mod>.json; all=true for every mod that needs a map.",
            Schema(WorkspaceProp, ("mods", "string[]", "MO2 mod folder names.", false),
                ("all", "boolean", "Every mod that needs a feature map.", false)),
            a =>
            {
                var l = With(a, ["controls", .. (a["mods"] as JsonArray ?? []).Select(x => x!.GetValue<string>())]).ToList();
                if (a["all"]?.GetValue<bool>() == true) l.Add("--all");
                return l.ToArray();
            }),
        new("concord_loot",
            "LOOT's masterlist (LOOT's own downloaded copy; LOOT is never started) against this list, all code: LOOT's " +
            "messages, missing requirements, incompatible files installed, and dirty edits of each plugin's exact version " +
            "(by CRC: ITMs, deleted references, deleted navmeshes), conditions evaluated as LOOT documents them. deps and " +
            "extract run it too; dossiers (health), facts and the early report show it. Writes state\\loot.md.",
            Schema(WorkspaceProp),
            a => With(a, "loot")),
        new("concord_lightid",
            "Records whose ID does not fit a light (ESL) master: the game keeps only the last three hex digits, so an ID above " +
            "FFF lands on another object. Says per plugin what each lands on and what to do. deps and extract run it too. " +
            "Writes state\\lightid.md and .json; changes no plugin.",
            Schema(WorkspaceProp),
            a => With(a, "lightid")),
        new("concord_lost",
            "Script settings a later plugin has emptied while the script still uses them; also patches older than their mod, " +
            "script names two mods use, settings the Papyrus log refused. records runs it too. Writes state\\lost.md.",
            Schema(WorkspaceProp),
            a => With(a, "lost")),
        new("concord_hccheck",
            "houseCARL's check (housecarl_check) over the mod plugins, ignored mods left out: dangling references, missing " +
            "masters, records houseCARL cannot read (errors), and script properties never bound in a record's VMAD. Code " +
            "settles links to the game's own forms (IDs below 0x800 no plugin holds, e.g. the player) and the unbound ones the script fills itself, another script sets, the base game also leaves unbound, or " +
            "the plugin leaves unbound on every record carrying the script; what is left is a flag to verify. ~30 s, " +
            "reused while the load order is unchanged. Dossiers (health), facts and the early report show it. Also dark " +
            "faces (facegen: an NPC whose baked head, face texture and winning record come from different sources), and " +
            "with dialogue=true the dialogue wiring of every mod quest records found. Writes state\\hccheck.md.",
            Schema(WorkspaceProp, ("errors_only", "boolean", "Only the errors family (faster).", false),
                ("no_faces", "boolean", "Leave out the facegen family.", false),
                ("dialogue", "boolean", "Add the dialogue family, seeded with the mod plugins' quests (needs records first).", false),
                ("force", "boolean", "Ask houseCARL again even if the load order is unchanged.", false)),
            a =>
            {
                var l = With(a, "hccheck").ToList();
                if (a["errors_only"]?.GetValue<bool>() == true) l.Add("--errors-only");
                if (a["no_faces"]?.GetValue<bool>() == true) l.Add("--no-faces");
                if (a["dialogue"]?.GetValue<bool>() == true) l.Add("--dialogue");
                if (a["force"]?.GetValue<bool>() == true) l.Add("--force");
                return l.ToArray();
            }),
        new("concord_dlls",
            "S1 runtime check of SKSE plugins, all code: each DLL's declared version data (read from the file: Address " +
            "Library / v5, signatures, runtime list, SKSE minimum, link date) judged by SKSE's own loading rules for this " +
            "game and SKSE version (SE-era plugins on AE, the SKSE 2.3.1 Address Library v5 rule), then compared with " +
            "SKSE's log of the last start. extract runs it too; dossiers (health), facts, the maintenance score and the " +
            "early report show it. Writes state\\skse-dlls.md.",
            Schema(WorkspaceProp),
            a => With(a, "dlls")),
        new("concord_fixit",
            "Fix it, recommend and point (no write): from the SKSE plugin check and the crash check that ran (skse-dlls.json, " +
            "crashes.json), what to install - SKSE when plugins need a newer one, the right file of each mod whose DLL SKSE will " +
            "not load on this game (its page from MO2's meta.ini, the version MO2 recorded), each published fix for a crash or " +
            "finding that is not installed, and an installed fix the game crashed past (update it); a cleaned COPY of the newest save " +
            "when ReSaver++ found something to clean (concord_logs saves clean). Writes state\\fixit.md. action=links: the plugin " +
            "check's broken links as ONE new patch plugin through houseCARL (entries removed, fields cleared, or pointed elsewhere; " +
            "the game's own forms, IDs below 0x800 such as the player 000014, are never broken; a link whose removal is not sure to be right - a condition, " +
            "a quest alias, a recipe, a form list, a cell - is left and named; args: --plugin \"A.esp;B.esp\", --repoint \"OLD=NEW;...\", --max N), a preview in state\\linkfix.md; apply=true writes it into a " +
            "new mod folder (MO2 and the game closed, the plan must equal the preview), reads it back, ledger. Missing masters: a step " +
            "(the plugin off via concord_mo2 set). action=changes: the patches written; action=undo id= apply=true: the folder moves into backups.",
            Schema(WorkspaceProp, ("action", "list|links|changes|undo", "list | links | changes | undo", false),
                ("args", "string[]", "links: --plugin P, --repoint OLD=NEW, --max N. CLI words, e.g. --plugin A.esp;B.esp --repoint OLD=NEW;...", false),
                ("id", "string", "undo: a patch id", false),
                ("apply", "boolean", "links / undo: do it", false)),
            a =>
            {
                var l = With(a, "fixit", a["action"]?.GetValue<string>() ?? "list").ToList();
                if (a["id"]?.GetValue<string>() is { Length: > 0 } id) l.Add(id);
                // only the link options pass through args (the rest of the command line is this tool's own)
                var w = (a["args"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToList();
                for (var i = 0; i < w.Count; i++)
                    if (w[i] is "--plugin" or "--repoint" or "--max" && i + 1 < w.Count && !w[i + 1].StartsWith("--")) { l.AddRange([w[i], w[i + 1]]); i++; }
                    else Unknown("fixit", w[i], "--plugin", "--repoint", "--max");
                if (a["apply"]?.GetValue<bool>() == true) l.Add("--apply");
                return l.ToArray();
            }),
        new("concord_audio",
            "Sound files the game may not play, all code: every WAV / XWM / FUZ the list's mods win, by its header - WAV " +
            "codecs other than PCM (bad: the game reads PCM), malformed files, and odd PCM (not 16-bit, more than two " +
            "channels, unusual rates). Leads for audio crashes (XAudio2_7.dll), not verdicts; dossiers (health) and the " +
            "early report show the bad ones. Writes state\\audio.md.",
            Schema(WorkspaceProp),
            a => With(a, "audio")),
        new("concord_papyrus",
            "Papyrus log triage (S11), all code: every error and warning of the last session's Papyrus log (log=N for " +
            "Papyrus.N.log, or a file path) grouped by kind (None calls, invalid objects, missing scripts, bind failures, " +
            "properties left in the save, soft-dependency probes...), script and message, each script given to the mod " +
            "whose .pex wins, with counts and stacks. Facts, the stability score, dossiers (health) and the early report " +
            "read it. Writes state\\papyrus.md.",
            Schema(WorkspaceProp, ("log", "string", "N (Papyrus.N.log, default 0 = the last session) or a log file path", false)),
            a => With(a, a["log"] is { } l ? ["papyrus", "--log", l.ToString()] : ["papyrus"])),
        new("concord_cosave",
            "A save's SKSE co-save (S11), all code, read-only: which SKSE plugins keep data in it and how much (each id with " +
            "the loaded DLLs whose bytes hold it - a lead), the plugin list it was saved with against the active plugins now, " +
            "and the SKSE / game versions it was saved with, plus StorageUtil (PapyrusUtil) by key family and prefix (what grows). " +
            "Default: the newest save of the profile; concord_saves gives the whole save's health. Writes state\\cosave.md.",
            Schema(WorkspaceProp, ("save", "string", "a save's name or path (default: the newest)", false)),
            a => With(a, a["save"] is { } s ? ["cosave", s.ToString()] : ["cosave"])),
        new("concord_plugin",
            "Our compacted or edited copy of a mod's plugin against the mod's update (DESIGN 51 item 4), all code. args = the CLI " +
            "words after 'plugin': update OURS NEW [--old OLD] [--map CSV] - record by record through the FormID map (CSV " +
            "old_id,new_id,type,editorid), with --old three-way: stale (the update changed it, our copy has the old value), " +
            "missing (new in the update), conflict (both changed), cut, removed; read-only. write OURS NEW --old OLD [--map CSV] " +
            "[--in-place] [--esl] [--allow-overwrite] - the dry run (the diff); apply=true writes: a NEW patch plugin in a new mod " +
            "folder (default) or, with --in-place, our copy itself (backed up first, the map extended); read back, ledger; MO2 and " +
            "the game closed. changes | undo ID (apply=true): the writes, and taking one back. OURS is the plugin's name in the profile.",
            Schema(WorkspaceProp, ("args", "string[]", "plugin: the CLI words after plugin", false),
                ("apply", "boolean", "write / undo: do it", false)),
            a =>
            {
                var w = (a["args"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToList();
                var l = With(a, "plugin").ToList();
                // the command's own words and options; --yes only through apply=true (the user's yes)
                // undo runs only on apply=true; without it the writes are listed (what undo would pick from)
                if (w.Count > 0 && w[0] == "undo" && a["apply"]?.GetValue<bool>() != true) return [.. l, "changes"];
                // the first word decides what the user is asked, so a word that is no action is refused, not left out
                if (w.Count > 0 && w[0] is not ("update" or "write" or "changes" or "undo" or "diff"))
                    throw new ArgumentException($"plugin: args starts with update, write, changes, undo or diff (not '{w[0]}')");
                if (w.Count > 0) l.Add(w[0]);
                for (var i = 1; i < w.Count; i++)
                    if (w[i] is "--old" or "--map" or "--out" && i + 1 < w.Count && !w[i + 1].StartsWith("--")) { l.AddRange([w[i], w[i + 1]]); i++; }
                    else if (w[i] is "--in-place" or "--esl" or "--allow-overwrite" or "--json") l.Add(w[i]);
                    else if (!w[i].StartsWith('-')) l.Add(w[i]);
                    else Unknown("plugin", w[i], "--old", "--map", "--out");
                if (a["apply"]?.GetValue<bool>() == true && w.Count > 0 && w[0] is "write") l.Add("--yes");
                return l.ToArray();
            }),
        new("concord_updates",
            "The update plan, all code (method of the 18 Dec update sweep): every Nexus-linked enabled mod (meta.ini id, version, " +
            "file ids) against its live page through Nexus's keyless v2 GraphQL (no key, no browser; cached a day): installed " +
            "file retired / gone / followed by a newer same-name file, the successor and its changelog text, the redo steps an " +
            "update wipes (REDO_AFTER_UPDATE.md sections by MO2 folder name, patch-registry CSV rows by Nexus id or folder), a " +
            "safety tier with its reasons (1 safe, 2 config redo, 3 redo step, H held, Q by hand, ! page gone), held items from a " +
            "held list / held plan, and the download lists safest first ([modid, fileid, label]). Paths given once are remembered. " +
            "Downloads nothing. Writes state\\updates-plan.md / .tsv, download-list.json, download-list-held.json.",
            Schema(WorkspaceProp, ("redo", "string", "REDO_AFTER_UPDATE.md (sections '## <MO2 folder>').", false),
                ("registry", "string", "The patch registry CSV (patch, for_mods, patch_type, nexus_id, ..., status, notes).", false),
                ("held", "string", "A held list: JSON [{key, reason}] or 'key<TAB>reason' lines (key = Nexus id or folder).", false),
                ("held_plan", "string", "A held plan (HELD_PLAN.md: '## N. Name (Nexus 123): **GO|WAIT|...**').", false),
                ("mods", "string[]", "Only these MO2 folders.", false),
                ("refresh", "boolean", "Ask Nexus again even when its answers are younger than a day.", false), OfflineProp),
            a =>
            {
                var l = With(a, "updates", "plan").ToList();
                foreach (var (k, o) in new[] { ("redo", "--redo-list"), ("registry", "--registry"), ("held", "--held"), ("held_plan", "--held-plan") })
                    if (a[k]?.GetValue<string>() is { Length: > 0 } v) l.AddRange([o, v]);
                if (a["mods"] is JsonArray m && m.Count > 0) l.AddRange(["--mod", string.Join(";", m.Select(x => x!.GetValue<string>()))]);
                if (a["refresh"]?.GetValue<bool>() == true) l.Add("--refresh");
                return Offline(a, l.ToArray());
            }),
        new("concord_catalog",
            "The Nexus page catalogue (from SkySteward by Piranha91), all code, no workspace: pages held in one per-user folder " +
            "with every observation kept (whole file lists, archive listings, page history). args = the words after " +
            "'concord catalog': [] or [status]; [page, ID]; [add, IDS...]; [refresh, stale|all|force, --mods, IDS]; " +
            "[search, 'Name|Alias, Other', --mods, IDS]; [history, ID]; [import, PATH...]; options --max-requests N, --offset N, " +
            "--limit N, --refresh offline|if-stale|force, --format json. Only page, add and refresh ask Nexus (keyless, paced, " +
            "max-requests per call) and never when Concord is offline: held pages are served, a page not held is refused by name.",
            Schema(WorkspaceProp, ("args", "string[]", "The words after 'concord catalog'.", false)),
            a => With(a, ["catalog", .. (a["args"] as JsonArray ?? []).Select(x => x!.GetValue<string>())])),
        // the installation history Concord Capture records (AI re-test 21 Dec, B10: the AI said Concord cannot know how a mod
        // was installed). join and import-ric write only the workspace (the change ledger, append-only; a new installs\ric
        // record, never over one), so they are MCP actions too since concordquick2_1221
        new("concord_installs",
            "Installation history (from SkySteward by Piranha91): what Concord Capture recorded in MO2 per archive " +
            "(hash, version, Nexus ids, install / merge / replace, FOMOD choices with Remember Installation Choices). args = " +
            "the words after 'concord installs': [show] or [show, MOD]: each mod folder's archives in order; [gaps]: folders the " +
            "history does not account for (installed before capture, while it was off, or copied past MO2's installer); " +
            "[choices, MOD]: the installer options picked; options --records DIR (the capture folder; default the workspace's " +
            "installs). [join] (+ --dry-run first): the history into the change ledger (append-only); [import-ric, --ric-dir, " +
            "DIR]: Remember Installation Choices' saves into a new installer-choices record. No history yet: Concord Capture " +
            "is not set up (an optional MO2 plugin).",
            Schema(WorkspaceProp, ("args", "string[]", "The words after 'concord installs': show [MOD] | gaps | choices MOD | join | import-ric.", false)),
            a => With(a, ["installs", .. (a["args"] as JsonArray ?? []).Select(x => x!.GetValue<string>())])),
        new("concord_author",
            "Author reading (from SkySteward by Piranha91), no network: [prepare, --mod, ID, --out, DIR] turns whole held pages " +
            "into numbered passages (+ --facts-from-workspace); you read them and write claims with exact quotes; [verify, --pages, " +
            "F, --claims, F, --facts, F, --out, DIR] refuses any quote not exact at its span and keeps resolved order claims as " +
            "advice. Label: AI reading of the author's page.",
            Schema(WorkspaceProp, ("args", "string[]", "The words after 'concord author'.", false)),
            a => With(a, ["author", .. (a["args"] as JsonArray ?? []).Select(x => x!.GetValue<string>())])),
        new("concord_release",
            "Release check before a mod goes public, read-only, no workspace needed: privacy (the account name, user folders, extra " +
            "terms, and every local drive path, ASCII and UTF-16, in every file, zip member - zips in zips - and member name, so " +
            "DLL / PDB build paths show; licence text saying 'Modding' told apart), LICENSE / NOTICE / third-party notices per " +
            "zip and folder, zip layout (Data-relative, no wrapper or Data\\ folder, no backslashes, duplicates, absolute names), " +
            "and shipped DLL = tagged source: dll + rebuilt compares the two builds byte by byte (SAME-CODE when only the link " +
            "time, debug directory / PDB GUID and MSVC's anonymous-namespace tags differ), repo + tag checks the working tree " +
            "against the tag. The real name and e-mail of git's global identity (CLI --name / --email give others) are matched " +
            "as whole words like the account; any other e-mail address is a note. Exit 2 on an error. Writes the report to out " +
            "(inside the workspace or a checked folder; default state\\release-check.md in the workspace, printed only when there " +
            "is none; a file there that is no earlier report is refused, never replaced). Page pictures and the plugin's archives: CLI 'concord release art | package'.",
            Schema(("paths", "string[]", "Release zips / folders / files to scan.", false),
                ("account", "string", "The account name to look for (default: the Windows user name).", false),
                ("terms", "string", "More terms to look for, ';'-separated (e.g. 'my-project;MyMod').", false),
                ("dll", "string", "The shipped DLL (with rebuilt).", false),
                ("rebuilt", "string", "The DLL built again from the tag.", false),
                ("repo", "string", "The source repository (with tag).", false),
                ("tag", "string", "The release tag.", false),
                ("out", "string", "Where to write the report: inside the workspace or a folder this check reads.", false)),
            a =>
            {
                var l = new List<string> { "release", "check" };
                if (a["paths"] is JsonArray ps) l.AddRange(ps.Select(x => x!.GetValue<string>()));
                foreach (var k in new[] { "account", "terms", "dll", "rebuilt", "repo", "tag", "out" })
                    if (a[k]?.GetValue<string>() is { Length: > 0 } v) l.AddRange(["--" + k, v]);
                return l.ToArray();
            }),
        new("concord_redo",
            "The hand edits made inside other authors' mods that an update or reinstall silently undoes (decisions\\redo.json in " +
            "the workspace): per edit the mod, the file, what was changed (key / value, record, bytes), why, how to redo it, the " +
            "file's sha256 after the edit and the stock file's. action=add (mod= file= change= why= how= stock=; " +
            "record AFTER the edit, stock= a copy of the file as shipped or its sha256) | list | show [mods=] | check [mods=]: per edit still " +
            "applied / lost (the file equals the stock again) / gone / changed (neither: a new version, or edited differently) -> " +
            "state\\redo-check.md, exit 1 when one is owed | import file= (REDO_AFTER_UPDATE.md, '## <MO2 folder>' sections; a " +
            "section's one file in that mod is hashed as found) | drop id=. 'update status' and 'updates plan' read the store on " +
            "their own. action=apply [mods=]: the lost edits written again (KEY = VALUE changes: config keys in place, GLOB / GMST into a " +
            "new patch plugin), a diff per file in state\\redo-apply.md; apply=true writes that preview (backup, read-back, ledger, the " +
            "record's sha256); free text stays a manual step. action=undo id= apply=true takes one back.",
            Schema(WorkspaceProp, ("action", "add|list|show|check|import|drop|apply|undo", "add | list (default) | show | check | import | drop | apply | undo", false),
                ("mod", "string", "add: the MO2 mod folder.", false),
                ("file", "string", "add: the edited file (relative to the mod folder, or a full path); import: the REDO_AFTER_UPDATE.md.", false),
                ("change", "string", "add: what was changed.", false),
                ("why", "string", "add: why.", false),
                ("how", "string", "add: how to redo it after an update.", false),
                ("stock", "string", "add: a copy of the stock file, or its sha256 (tells a lost edit from a new version).", false),
                ("id", "string", "add: an id (default r<N>); drop: the edit; undo: the apply.", false),
                ("mods", "string[]", "show / check / apply: only these mods (or edit ids).", false),
                ("set", "string", "add: the values exactly, KEY=VALUE;GLOB X=5 (what apply writes again).", false),
                ("apply", "boolean", "apply / undo: write it (default: preview)", false)),
            a =>
            {
                var action = a["action"]?.GetValue<string>() is { Length: > 0 } x ? x : "list";
                var l = With(a, "redo", action).ToList();
                if (action == "import" && a["file"]?.GetValue<string>() is { Length: > 0 } f) l.Add(f);
                else if (action is "drop" or "undo" && a["id"]?.GetValue<string>() is { Length: > 0 } d) l.Add(d);
                else if (action == "add")
                    foreach (var (k, o) in new[] { ("mod", "--mod"), ("file", "--file"), ("change", "--change"), ("why", "--why"), ("how", "--how"), ("stock", "--stock"), ("id", "--id"), ("set", "--set") })
                        if (a[k]?.GetValue<string>() is { Length: > 0 } v)
                            l.AddRange([k == "stock" && System.Text.RegularExpressions.Regex.IsMatch(v, "^[0-9a-fA-F]{64}$") ? "--stock-sha" : o, v]);
                if (action is "show" or "check" or "apply" && a["mods"] is JsonArray ms) l.AddRange(ms.Select(v => v!.GetValue<string>()));
                if (a["apply"]?.GetValue<bool>() == true && action is "apply" or "undo") l.Add("--yes");
                else if (action == "apply") l.Add("--dry-run");
                return l.ToArray();
            }),
        new("concord_upstream",
            "The tracker for findings in other authors' mods (decisions\\upstream.json): per finding the mod, Nexus id, what is " +
            "wrong, the version it was found / last checked in and whether it is still there, the permission text with the date " +
            "it was read, the decision (only RELEASE / ASK-FIRST / HOLD-RELEASE / REPORT / NO ACTION / QUESTION; ASK-FIRST = upload " +
            "only after the author's yes), the package with its sha256, the drafted " +
            "message and the sent state (draft | ready | sent | answered | closed | do-not-send). action=status: what each row " +
            "owes, from code (re-check after an author's update, permission unread or older than the page, package changed or " +
            "missing, ready but unsent, no answer after two weeks); check: the same after asking Nexus for each page's current " +
            "version; show id=; add id= mod= finding= [fields]; set id= fields=['sent=sent', 'present=no', ...]; import file=.",
            Schema(WorkspaceProp, ("action", "status|check|show|add|set|import", "status (default) | check | show | add | set | import", false),
                ("id", "string", "The row id (show / add / set).", false),
                ("mod", "string", "add: the mod.", false),
                ("finding", "string", "add: what is wrong.", false),
                ("fields", "string[]", "add / set: KEY=VALUE items (mod, nexus, url, author, finding, found-in, found-on, checked-version, checked-on, present, permission, permission-read, permission-source, decision, package, package-sha256, draft, sent, sent-on, answer, note).", false),
                ("file", "string", "import: a concord-upstream/1 JSON to merge in.", false)),
            a =>
            {
                var action = a["action"]?.GetValue<string>() is { Length: > 0 } x ? x : "status";
                var l = With(a, "upstream", action).ToList();
                if (action == "import" && a["file"]?.GetValue<string>() is { Length: > 0 } f) l.Add(f);
                if (a["id"]?.GetValue<string>() is { Length: > 0 } id) l.Insert(l.IndexOf(action) + 1, id);
                if (a["mod"]?.GetValue<string>() is { Length: > 0 } mod) l.AddRange(["--mod", mod]);
                if (a["finding"]?.GetValue<string>() is { Length: > 0 } fi) l.AddRange(["--finding", fi]);
                if (a["fields"] is JsonArray fs) l.AddRange(fs.Select(v => v!.GetValue<string>()));
                return l.ToArray();
            }),
        new("concord_skyrimnet_budget",
            "Where SkyrimNet's prompt characters go, all code (method of the 18 Dec prompt-budget lane): from the request log " +
            "(logs\\*input*.log; default the newest in overwrite\\SKSE\\Plugins\\SkyrimNet\\logs) calls and characters per request " +
            "category, system / history / final message sizes, and per markdown section of the system and final message its " +
            "renders, size and empty renders, with the winning templates that hold the section's header; from the content " +
            "library, which pack wins each template several packs ship (content-registry order) and characters per submodule. " +
            "Sizes and names only: no prompt text is copied. Writes state\\skyrimnet\\budget.md.",
            Schema(WorkspaceProp, ("log", "string", "A request log file, when not the newest.", false),
                ("level", "integer", "Deepest header level that opens a section (default 2).", false),
                ("deco", "string", "Logs with 'deco draw' lines (decorator sizes and times), ';'-separated.", false)),
            a =>
            {
                var l = With(a, "skyrimnet", "budget").ToList();
                if (a["log"]?.GetValue<string>() is { Length: > 0 } f) l.AddRange(["--log", f]);
                if (a["level"] is JsonValue lv && lv.TryGetValue<int>(out var n)) l.AddRange(["--level", n.ToString()]);
                if (a["deco"]?.GetValue<string>() is { Length: > 0 } d) l.AddRange(["--deco", d]);
                return l.ToArray();
            }),
        new("concord_papyrus_lint",
            "Papyrus code that compiles clean and then fails or costs in the game, over every winning script of the list (or " +
            "mods=): the Papyrus Pitfalls checks - long-string (a .pex string over the byte limit crashed the script loader), " +
            "long-string-src (a .psc literal or {} doc comment over it), none-array (through the Papyrus Pitfalls tool when " +
            "installed) - and speed patterns: repeating RegisterForUpdate, a Wait inside OnUpdate, polls under a second, a While " +
            "loop around a Wait, reference / item scans in loops inside OnUpdate. Writes state\\papyrus-lint.md.",
            Schema(WorkspaceProp, ("mods", "string[]", "Only scripts these MO2 mods win.", false),
                ("no_pitfalls", "boolean", "Leave the none-array check out.", false),
                ("max_string", "integer", "The string byte limit (default 3800).", false)),
            a =>
            {
                var l = With(a, "papyrus", "lint").ToList();
                if (a["mods"] is JsonArray m && m.Count > 0) l.AddRange(["--mod", string.Join(";", m.Select(x => x!.GetValue<string>()))]);
                if (a["no_pitfalls"]?.GetValue<bool>() == true) l.Add("--no-pitfalls");
                if (a["max_string"] is JsonValue ms && ms.TryGetValue<int>(out var n)) l.AddRange(["--max-string", n.ToString()]);
                return l.ToArray();
            }),
        new("concord_assets",
            "The winning-asset budget list-wide, all code: every winning .dds header (loose, or the first bytes from its BSA), " +
            "texture formats and resolutions, an estimated VRAM total if all were loaded (bits per pixel x pixels, +1/3 for " +
            "mips, x6 for cube maps; ranks mods, does not predict a frame), loose against archived files and bytes, meshes per " +
            "mod, the largest textures, and textures worth a look (uncompressed colour maps, no mips, not a power of two, " +
            "formats SSE does not support). Writes state\\assets-budget.md.",
            Schema(WorkspaceProp, ("mods", "string[]", "Only assets these MO2 mods win.", false),
                ("top", "integer", "How many of the largest textures to list (default 50).", false)),
            a =>
            {
                var l = With(a, "assets", "budget").ToList();
                if (a["mods"] is JsonArray m && m.Count > 0) l.AddRange(["--mod", string.Join(";", m.Select(x => x!.GetValue<string>()))]);
                if (a["top"] is JsonValue t && t.TryGetValue<int>(out var n)) l.AddRange(["--top", n.ToString()]);
                return l.ToArray();
            }),
        // lane w021-navstamp: the navmesh generator's per-cell input stamps and the installed patch's out-of-date check
        new("concord_navmesh",
            "Navmesh bake inputs, read only, all code (no houseCARL). action=cells: per exterior cell (worldspace + grid) and " +
            "interior cell a stamp over the winning CELL / LAND / NAVM / placed REFR + ACHR there, their bases' collision fields " +
            "and the winning model files, with each plugin's and archive's part -> state\\navmesh-cells.json (a plugin is read " +
            "again only when its size or time changed; force= reads all). action=status: each installed navmesh patch whose " +
            "sidecar '<stem>.navstamp.json' holds its bake's stamps, against today's: the cells out of date and the mods that " +
            "changed them -> state\\navmesh\\patch-status.json (exit 1 when one is out of date).",
            Schema(WorkspaceProp, ("action", "cells|status", "cells | status", true),
                ("force", "boolean", "cells: read every plugin again.", false)),
            a =>
            {
                var l = With(a, "navmesh", a["action"]!.GetValue<string>()).ToList();
                if (a["force"]?.GetValue<bool>() == true) l.Add("--force");
                return l.ToArray();
            }),
        new("concord_eslifier",
            "ESL flagging through ESLifier (MaskPlague, Nexus 145168), read only, all code; Concord never runs or changes it. " +
            "action=slots: full plugins against 254 and light against 4,096, every full plugin judged by ESLifier's own rules " +
            "(flag-only: numbers stay; needs-compacting: renumbered; not-eligible; generator output never picked) with what ESLifier " +
            "cannot fix: every save that uses it, SkyrimNet's people kept by record number, SKSE DLLs naming it, new worldspaces / " +
            "weathers -> state\\eslifier-slots.md (the plan check reads). action=find: where the user's ESLifier is (tools set, " +
            "Concord's tools folder, the ESLifier MO2 plugin's setting, an MO2 executable) and its settings pre-flight (MO2 mode, " +
            "instance, profile, output on the mods drive). action=check: after the user's run, its output against the plan and MO2: " +
            "every flagged / compacted plugin light in the output, every dependent patched, FaceGen / voice under new numbers, the " +
            "output ticked and winning, stale output plugins, its log's unpatched files -> state\\eslifier-check.md. Opening its window " +
            "is the CLI's 'concord eslifier open --launch', on the user's word.",
            Schema(WorkspaceProp, ("action", "slots|find|check", "slots | find | check", true),
                // its options as CLI words, one argument instead of four: tools/list stays under 33,000 (concord_next_merge)
                ("args", "string[]", "--no-save, --save S, --eslifier D, --output D. slots: --no-save reads no save, --save S the " +
                    "one save to compare with (name or path; default every save in the folder); check: --eslifier D is ESLifier's " +
                    "folder when not the one found, --output D its output folder when not the one its settings name.", false)),
            a =>
            {
                var l = With(a, "eslifier", a["action"]!.GetValue<string>()).ToList();
                // only these options pass through args (open --launch stays the CLI's, on the user's word)
                var w = (a["args"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToList();
                for (var i = 0; i < w.Count; i++)
                    if (w[i] is "--no-save") l.Add(w[i]);
                    else if (w[i] is "--save" or "--eslifier" or "--output" && i + 1 < w.Count) { l.AddRange([w[i], w[i + 1]]); i++; }
                return l.ToArray();
            }),
        new("concord_deploy",
            "Checks only, writes nothing. action=check: a lane's DEPLOY.md / DEPLOY_LIST.txt against the live files - each line " +
            "with a path and sha256 hashes: DEPLOYED (live = new), NOT-YET (live = old), MISSING, CHANGED-SINCE (neither: look " +
            "before deploying), REMOVED; the live root from root= or the list's 'Live mod:' line. action=guard: may an MO2 " +
            "write run now - the write lock free, the game, MO2 and MO2 tools not running (or mo2_may_run), a backup of the " +
            "profile's lists younger than max_age hours, at least min_ticked plugins ticked. Exit 2 when something is off.",
            Schema(WorkspaceProp, ("action", "check|guard", "check | guard", true),
                ("file", "string", "check: the deploy list.", false),
                ("root", "string", "check: the live folder relative paths are under.", false),
                ("lock", "string", "guard: the write lock file (e.g. MO2_WRITE.lock).", false),
                ("backups", "string", "guard: the profile-backups folder (default: MO2's own copies in the profile folder).", false),
                ("min_ticked", "integer", "guard: the fewest ticked plugins plugins.txt may hold.", false),
                ("max_age", "integer", "guard: hours a backup stays fresh (default 24).", false),
                ("profile_dir", "string", "guard: the profile folder, when not the workspace's.", false),
                ("mo2_may_run", "boolean", "guard: the write goes through MO2's own API, so MO2 may run.", false)),
            a =>
            {
                var action = a["action"]!.GetValue<string>();
                var l = new List<string> { "deploy", action };
                if (a["file"]?.GetValue<string>() is { Length: > 0 } f) l.Add(f);
                foreach (var (k, o) in new[] { ("root", "--root"), ("lock", "--lock"), ("backups", "--backups"), ("profile_dir", "--profile-dir"), ("workspace", "--workspace") })
                    if (a[k]?.GetValue<string>() is { Length: > 0 } v) l.AddRange([o, v]);
                if (a["min_ticked"] is JsonValue mt && mt.TryGetValue<int>(out var n)) l.AddRange(["--min-ticked", n.ToString()]);
                if (a["max_age"] is JsonValue ma && ma.TryGetValue<int>(out var h)) l.AddRange(["--max-age", h.ToString()]);
                if (a["mo2_may_run"]?.GetValue<bool>() == true) l.Add("--mo2-may-run");
                return l.ToArray();
            }),
        new("concord_mo2",
            "Safe MO2 changes: a guard AROUND a write you make with mo2-agent / houseCARL / MO2, or Concord's own set / undo below. " +
            "action=begin (reason=, holder=, lock=, floor=): takes the MO2 write lock (absent or " +
            "'FREE...' = free), backs up modlist.txt / " +
            "plugins.txt / loadorder.txt into the workspace, counts the ticked plugins. action=check: what changed since begin - " +
            "mods and plugins on / off / added / removed / moved, the ticked count; an " +
            "error when plugins.txt was cut short or is under the floor, a warning on a drop; refused while the game runs. " +
            "action=end (accept=, source=): checks again, writes a ledger entry (kind mo2, old / new sha256), frees the " +
            "lock. action=rollback: restores the three files (MO2 and the game closed: MO2 rewrites them on exit). " +
            "action=status. Writes state\\mo2-change.md. Concord's own writes (MO2 and the game closed): action=set (mod= or " +
            "plugin=, then on=true|false or before= / after= another one; after = loads after it and wins): a preview, " +
            "with apply=true the change in a window of its own (backup, check, ledger) and its undo id; action=changes: the finished " +
            "changes and whether each can be undone; action=undo id= (apply=true): puts the lists back while nothing else changed them. " +
            "action=queue file= (apply=true, approved=): downloaded archives {items:[{archive, folder, fomod:[{page, select:[..]}], " +
            "plugins:[..]}]} each through MO2's installer, enabled, ticked, checked, in ONE window; the first error stops it " +
            "(rollback / undo move its folders out).",
            Schema(WorkspaceProp, ("action", "begin|check|end|rollback|status|set|undo|changes|queue", "begin | check | end | rollback | status | set | undo | changes | queue", true),
                ("reason", "string", "begin: what the write is for", false),
                ("holder", "string", "begin: who holds the lock (default: a private pack's mo2_holder, else \"user\")", false),
                ("lock", "string", "the MO2 lock file: named MO2_WRITE.lock, or one that reads FREE / HELD by (default: CONCORD_MO2_LOCK, a private pack's mo2_lock, else <instance>\\MO2_WRITE.lock)", false),
                ("floor", "integer", "begin: the fewest ticked plugins plugins.txt may hold after the write", false),
                ("profile_dir", "string", "the profile folder, when not the workspace's", false),
                ("accept", "boolean", "end: end even though check found errors (the write meant it); rollback: put the lists back over what was changed since", false),
                ("source", "string", "end / rollback: whose word - user | reviewer | lead (default lead)", false),
                ("mod", "string", "set: a mod folder name", false),
                ("plugin", "string", "set: a plugin", false),
                ("on", "boolean", "set: on or off", false),
                ("before", "string", "set: load before it", false),
                ("after", "string", "set: load after it", false),
                ("id", "string", "undo: a change id", false),
                ("apply", "boolean", "set / undo / queue: do it", false),
                ("file", "string", "queue: the queue file", false),
                ("approved", "string", "queue: who approved installing while MO2 is in use", false)),
            a =>
            {
                var l = With(a, "mo2", a["action"]!.GetValue<string>()).ToList();
                if (a["id"]?.GetValue<string>() is { Length: > 0 } id) l.Add(id);
                if (a["file"]?.GetValue<string>() is { Length: > 0 } qf) l.Add(qf);
                if (a["approved"]?.GetValue<string>() is { Length: > 0 } ok) l.AddRange(["--confirm", ok]);
                foreach (var (k, o) in new[] { ("mod", "--mod"), ("plugin", "--plugin"), ("before", "--before"), ("after", "--after") })
                    if (a[k]?.GetValue<string>() is { Length: > 0 } v) l.AddRange([o, v]);
                if (a["on"] is JsonValue on && on.TryGetValue<bool>(out var onV)) l.Add(onV ? "--on" : "--off");
                if (a["apply"]?.GetValue<bool>() == true) l.Add("--apply");
                foreach (var (k, o) in new[] { ("reason", "--reason"), ("holder", "--holder"), ("lock", "--lock"), ("profile_dir", "--profile-dir"), ("source", "--source") })
                    if (a[k]?.GetValue<string>() is { Length: > 0 } v) l.AddRange([o, v]);
                if (a["floor"] is JsonValue fl && fl.TryGetValue<int>(out var n)) l.AddRange(["--floor", n.ToString()]);
                if (a["accept"]?.GetValue<bool>() == true) l.Add("--accept");
                if (a["force"]?.GetValue<bool>() == true) l.Add("--force");
                return l.ToArray();
            }),
        new("concord_nexus",
            "Nexus facts, all code, through houseCARL's keyless Nexus tools (no browser, no API key; runs whichever profile " +
            "MO2 has selected): per mod linked in meta.ini, the page's status and last update, the verdict on the exact file " +
            "MO2 recorded (current, retired with the newest same-name file, withdrawn, gone), MO2 file records that name another " +
            "version, and the page's requirements - installed (by id, by name, SKSE, VC++ / .NET runtimes, ENB, MO2 tools), " +
            "missing, off-site, optional or a patch hub's targets. Cached for a day. Writes state\\nexus.md.",
            Schema(WorkspaceProp, ("refresh", "boolean", "Ask Nexus again even when the cached facts are younger than a day.", false), OfflineProp),
            a =>
            {
                var l = With(a, "nexus").ToList();
                if (a["refresh"]?.GetValue<bool>() == true) l.Add("--refresh");
                return Offline(a, l.ToArray());
            }),
        // the two Nexus lookups built into Concord for 0.2.0 (WHAM's method by Cecell, ported: Steward/Wham/NexusLookup.cs),
        // the same command as concord nexus find-file / dependents
        new("concord_lookup",
            "Two Nexus lookups built into Concord (the method of WHAM nexus-api-tool by Cecell; keyless, one request per 3 s). " +
            "action=find-file target=NAME: which indexed Nexus archives hold a file of exactly this name, e.g. a patch in a " +
            "collection; action=dependents target=MODID: which Nexus pages declare a requirement on this mod. Lists each page " +
            "and file with its link and what was not covered; a hit is a candidate page, not a verified patch. Saved in " +
            "decisions\\patch-search\\wham. offline=true (Internet = Never): the newest saved answer, with its date.",
            Schema(WorkspaceProp, ("action", "find-file|dependents", "find-file | dependents", true),
                ("target", "string", "The exact file name, or the Nexus mod id", false),
                OfflineProp),
            a =>
            {
                // one argument for both (find-file: the file name; dependents: the mod id), so the group listing stays under
                // 33,000; target is checked before this runs (Needs); the contract test calls it with the action alone
                var find = a["action"]!.GetValue<string>() == "find-file";
                var l = With(a, "nexus", a["action"]!.GetValue<string>()).ToList();
                var target = a["target"]?.ToString() ?? "";
                if (find) l.AddRange(["--name", target]);
                else l.Add(target);
                return Offline(a, l.ToArray());
            }),
        new("concord_patches",
            "Patches, nothing installed (from SkySteward by Piranha91). Between two or more mods: args=[find, MOD A, MOD B], this " +
            "PC and saved Nexus answers; Nexus itself when Internet is Allow, or with --online after the user's yes. search, wham may " +
            "ask Nexus: ask the user first. The rest: no network. action=local: every " +
            "plugin of the user's MO2 instances indexed by the master pairs it declares; per pair (pairs=): " +
            "active, off, in another list, a fitting download, other lists that ship both mods with or " +
            "without a patch; no pair: what other lists ship that fits here. action=pool: " +
            "never-installed downloads (7-Zip), their plugins that would install now (long: background=true). " +
            "action=fomod: options the FOMOD recommends for your plugins and you did not take. Every hit is a " +
            "candidate, not a fix. Writes state\\patches\\<probe>.json. " +
            "args = the words after 'concord patches ACTION' (its options: --roots, --downloads, --list), or without action " +
            "the rest (concord help patches): [search, ...] / [candidates, ...]: patches in the held Nexus " +
            "pages; [wham, ...]: the two Nexus lookups (concord_lookup); [age, ...] / [review, prepare|local|housecarl|collect]: patch age; " +
            "[facts|track|plan|next|capture|compare|review|import|stash|order, ...]: patch tracking (capture: " +
            "minutes, background=true); [status|refresh|changes] / [undo, ID]: the patches Concord " +
            "wrote. With apply=true, refresh and undo write into the mods folder: show the " +
            "preview, ask the user first. The rest changes no mod. --tool, --7z, --xedit: CLI.",
            Schema(WorkspaceProp, ("action", "local|pool|fomod", "local | pool | fomod (or none, with args)", false),
                ("pairs", "string[]", "local only: A.esp|B.esp (pool and fomod leave it out)", false),
                ("args", "string[]", "The words after 'concord patches' (after the action: its own options).", false),
                ("apply", "boolean", "refresh / undo: do it", false)),
            a =>
            {
                // the parts with many options (search, wham, age, tracking: stewardpatch*1221) as the command line writes them,
                // so each has an MCP way in without a schema of its own under the 33,000 cap (concordquick2_1221); after an
                // action, args are its own command-line options (--roots, --downloads, --list ...)
                var words = (a["args"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToArray();
                if (words.FirstOrDefault(w => w.Equals("--tool", StringComparison.OrdinalIgnoreCase) || w.Split('=')[0].Equals("--xedit", StringComparison.OrdinalIgnoreCase) || w.Equals("--7z", StringComparison.OrdinalIgnoreCase)) is { } exe)
                    throw new ArgumentException($"patches: {exe} names a program to run, which only the command line sets (the configured one is used here)");
                if (a["action"]?.GetValue<string>() is not { } action)
                {
                    if (words.Length == 0)
                        throw new ArgumentException("patches needs args=[find, MOD A, MOD B], or action=\"patches local\" (help topic=patches)");
                    return With(a, ["patches", .. PatchWords(a, words)]);
                }
                var l = With(a, "patches", action).ToList();
                // pairs are local's; pool and fomod take none, so a pair passed along with them is left out instead of
                // failing the call (AI re-test 21 Dec, B8)
                foreach (var p in action == "local" ? a["pairs"]?.AsArray() ?? [] : [])
                {
                    var two = p!.GetValue<string>().Split('|', 2, StringSplitOptions.TrimEntries);
                    l.AddRange(["--pair", two[0], two.Length > 1 ? two[1] : ""]);
                }
                l.AddRange(words);
                return l.ToArray();
            }),
        new("concord_crashes",
            "Crash triage (S11), all code: Crash Logger and Trainwreck logs grouped by signature (exception + where it crashed) - how often, " +
            "when, the MO2 profile of each session, DLLs on the probable stacks with their mods, plugins and objects near the " +
            "crash (leads, not verdicts). Code puts a crash on a mod only when it happened in that mod's own DLL. " +
            "verdict=harmless|understood|fixed|open with number (the N in state\\crashes.md) [mod=, note=] stores a verdict; " +
            "a crash after 'fixed' reopens it. Signatures put on a mod weigh on its stability score. Each signature carries its " +
            "crash family from rules\\session.json (concord_session reports them per play session).",
            Schema(WorkspaceProp, ("since", "string", "Only logs written on or after this date (yyyy-MM-dd).", false),
                ("dir", "string", "Crash log folder, when not the SKSE log folder.", false),
                ("verdict", "harmless|understood|fixed|open", "harmless | understood | fixed | open - stores a verdict on signature 'number'.", false),
                ("number", "string", "The signature's number in crashes.md (or the signature itself).", false),
                ("mod", "string", "With verdict: the mod at fault.", false),
                ("note", "string", "With verdict: why.", false),
                ("share", "string", "Copy for help: a ready text on signature N (the number in crashes.md) for Reddit / Discord, no personal paths.", false),
                ("diag", "string", "Hang / crash recorder folders to read besides Crash Logger (\"A;B\"): SkyrimDiag's output folder " +
                    "(default: CONCORD_SKYRIMDIAG when set, plus SKSE\\TheWatcher and SKSE\\BlackBox) or copies of their reports. " +
                    "Lean Crash Helper NG's pages are read beside the crash logs; one event several recorders saw is one row.", false)),
            a =>
            {
                var l = With(a, "crashes").ToList();
                if (a["share"]?.GetValue<string>() is { Length: > 0 } share) return [.. l, "--share", share];
                if (a["diag"]?.GetValue<string>() is { Length: > 0 } diag) l.AddRange(["--diag", diag]);
                if (a["verdict"]?.GetValue<string>() is { Length: > 0 } verdict)
                {
                    l.AddRange(["verdict", a["number"]?.GetValue<string>() ?? "", verdict]);
                    if (a["mod"]?.GetValue<string>() is { Length: > 0 } m) l.AddRange(["--mod", m]);
                    if (a["note"]?.GetValue<string>() is { Length: > 0 } n) l.AddRange(["--note", n]);
                }
                if (a["since"]?.GetValue<string>() is { Length: > 0 } since) l.AddRange(["--since", since]);
                if (a["dir"]?.GetValue<string>() is { Length: > 0 } dir) l.AddRange(["--dir", dir]);
                return l.ToArray();
            }),
        new("concord_ledger",
            "The change ledger, all code: an append-only JSONL in the workspace (ledger\\changes.jsonl), one entry per deploy, " +
            "mod update, setting change, MO2 write or revert - what, when, why, whose word (user | reviewer | lead), the files with " +
            "old / new sha256, the backup. action=record (kind=, what=, files=, old=, why=, source=, backup=, when=) adds one; " +
            "action=import fills it from change notes (notes=: Markdown logs with '## 18 Dec ~01:35' sections and '- 17:1x' " +
            "bullets; only change lines, quoted words cut), MO2's modlist backups (mo2=true) and backup folders (backups=DIR), " +
            "since= limits it, dry_run=true previews; action=show | since (from=) | between (from=, to=) lists a window " +
            "(times HH:mm / yyyy-MM-dd HH:mm, or a session: 1 = newest, an id 2026-12-18_09-58). Writes state\\ledger.md.",
            Schema(WorkspaceProp, ("action", "record|import|show|since|between", "record | import | show | since | between (default show)", false),
                ("kind", "string", "record: deploy | update | setting | mo2 | revert", false),
                ("what", "string", "record: what changed, one line", false),
                ("files", "string[]", "record: the files changed (their new sha256 is read now)", false),
                ("old", "string[]", "record: each file's old sha256, same order", false),
                ("why", "string", "record: why", false),
                ("source", "string", "record: whose word - user | reviewer | lead (default lead)", false),
                ("backup", "string", "record: the backup's path", false),
                ("when", "string", "record: when (default now)", false),
                ("notes", "string[]", "import: change-note files (Markdown)", false),
                ("mo2", "boolean", "import: the profile's MO2 modlist backups and *.bak copies", false),
                ("backups", "string", "import: a Backups folder (one folder per change)", false),
                ("since", "string", "import: only changes from this time", false),
                ("dry_run", "boolean", "import: preview only (state\\ledger-import.md), nothing appended", false),
                ("from", "string", "since / between: a time or session", false),
                ("to", "string", "between: a time or session", false)),
            a =>
            {
                var action = a["action"]?.GetValue<string>() ?? "show";
                var l = With(a, "ledger", action).ToList();
                void Opt(string name, string? flag = null) { if (a[name]?.GetValue<string>() is { Length: > 0 } v) l.AddRange(["--" + (flag ?? name), v]); }
                void List(string name) { if (a[name] is JsonArray arr && arr.Count > 0) l.AddRange(["--" + name, string.Join(";", arr.Select(x => x!.GetValue<string>()))]); }
                switch (action)
                {
                    case "record":
                        Opt("kind"); Opt("what"); List("files"); List("old"); Opt("why"); Opt("source"); Opt("backup"); Opt("when");
                        break;
                    case "import":
                        List("notes"); Opt("backups"); Opt("since");
                        if (a["mo2"]?.GetValue<bool>() == true) l.Add("--mo2");
                        if (a["dry_run"]?.GetValue<bool>() == true) l.Add("--dry-run");
                        break;
                    case "since":
                        l.Add(a["from"]?.GetValue<string>() ?? "");
                        break;
                    case "between":
                        l.AddRange([a["from"]?.GetValue<string>() ?? "", a["to"]?.GetValue<string>() ?? ""]);
                        break;
                }
                return l.ToArray();
            }),
        new("concord_bisect",
            "Bisect, all code: every ledger change between a good and a bad session (or two times), ranked by how likely it " +
            "touches the bad session's symptom - the same DLL (on its crash / hang stacks, not applied in its log, on a hook-map " +
            "clash: run concord_hooks first), the same script (its new Papyrus errors), a setting file named for such a DLL, " +
            "symptom words - then halving steps with the backups to undo each half. A lead; the tester's result decides. " +
            "Writes state\\bisect.md.",
            Schema(WorkspaceProp, ("good", "string", "the good session (1 = newest, 2, an id 2026-12-18_12-44) or a time", true),
                ("bad", "string", "the bad session or a time", true),
                ("symptom", "string", "words that describe the symptom (DLL names, scripts, a crash address)", false)),
            a =>
            {
                var l = With(a, "bisect", "--good", a["good"]!.GetValue<string>(), "--bad", a["bad"]!.GetValue<string>()).ToList();
                if (a["symptom"]?.GetValue<string>() is { Length: > 0 } s) l.AddRange(["--symptom", s]);
                return l.ToArray();
            }),
        new("concord_hooks",
            "Hook map, all code: for every SKSE plugin the list loads, the Address Library ids its code names (a static scan: " +
            "paired immediates and exact game addresses, SKSE Address Tools' idscan) and the patch lines of its own log since " +
            "the last launch (\"applied: ID 30933 +0x64\", \"not applied (bytes differ)\", \"Hooked X at SkyrimSE+7894D0\"); " +
            "flags two DLLs on one id: conflict (both logs), likely (one log says not applied and the other DLL's code names that " +
            "exact address), weaker leads in the report. id= / dll= filter what is printed. Writes state\\hooks.md, hooks.json.",
            Schema(WorkspaceProp, ("id", "string", "an Address Library id: every DLL on it", false),
                ("dll", "string", "a DLL name (part): its ids and clashes", false),
                ("since", "string", "logs written since this time (default: the last launch)", false)),
            a =>
            {
                var l = With(a, "hooks").ToList();
                foreach (var k in new[] { "id", "dll", "since" })
                    if (a[k]?.GetValue<string>() is { Length: > 0 } v) l.AddRange(["--" + k, v]);
                return l.ToArray();
            }),
        new("concord_logs_where",
            "Where the log readers look, read-only: the game's My Games folder every log reader uses (crashes, dlls, hooks, " +
            "papyrus, session, skyrimnet, live), why (the folder the user set with concord tools set logs, the edition whose " +
            "skse64.log or Papyrus.0.log is newest, or the default), each reader's file found or missing, the editions' folders " +
            "seen and, with a workspace, the profile's saves folder. Use it first when a log reader finds nothing.",
            Schema(WorkspaceProp, ("my_games", "string", "a folder to check instead (as a run's --my-games)", false)),
            a =>
            {
                var l = With(a, "logs", "where", "--json").ToList();
                if (a["my_games"]?.GetValue<string>() is { Length: > 0 } v) l.AddRange(["--my-games", v]);
                return l.ToArray();
            }),
        new("concord_health",
            "The health check (0.2.1): one plain summary a user reads in a minute - crashes, SKSE plugins, the newest save, " +
            "plugins, updates, logging, log copies - each fine / worth a look / needs you / not checked, with the next step; " +
            "from the notes the checks wrote (it keeps the last session's logs and runs the logging check, nothing long). " +
            "Writes state\\health-check.json + .md.",
            Schema(WorkspaceProp, ("my_games", "string", "The game's My Games folder, when not the one Concord finds.", false)),
            a =>
            {
                var l = With(a, "health").ToList();
                if (a["my_games"]?.GetValue<string>() is { Length: > 0 } v) l.AddRange(["--my-games", v]);
                return l.ToArray();
            }),
        new("concord_logging",
            "The logging check (0.2.1), all code: a crash logger installed and loading (Crash Logger / Trainwreck, its log folder " +
            "setting), where the game, SKSE and Papyrus logs go, Papyrus logging on only while hunting a script problem (it costs " +
            "speed), stale or missing logs; each finding says what to do. Writes state\\logging.json. action=fix fix=papyrus-off|" +
            "papyrus-on gives the Skyrim.ini the game reads and the exact lines to set (Concord writes no INI). action=keep copies the last " +
            "game session's crash, SKSE and Papyrus logs into the workspace's logs\\<session> (concord_crashes does it too).",
            Schema(WorkspaceProp, ("action", "check|fix|keep", "check: the logging check; fix: the lines to set; keep: copy the last game session's logs.", true),
                ("fix", "papyrus-off|papyrus-on", "Papyrus logging off, or on for a hunt.", false),
                ("my_games", "string", "The game's My Games folder, when not the one Concord finds.", false)),
            a =>
            {
                var l = Text(a["action"]) == "fix" ? With(a, "logs", "fix", Text(a["fix"]) ?? "").ToList() : With(a, "logs", Text(a["action"]) ?? "check").ToList();
                if (a["my_games"]?.GetValue<string>() is { Length: > 0 } v) l.AddRange(["--my-games", v]);
                return l.ToArray();
            }),
        new("concord_session",
            "Session report, all code, read-only on the logs: one play session from BlackBox (launch, saves, load screens, hangs " +
            "with the mods on the main chain, stalls, first-chance exceptions), the Papyrus log (errors grouped by message + top " +
            "frame, load-time noise apart, the timing lines of rules\\session.json), Crash Logger logs (family + stored verdict, " +
            "REOPENED after 'fixed'), the DLL logs the rules name (applied / NOT APPLIED), other SKSE logs with failure lines, " +
            "SkyrimNet's warnings - and a diff against the previous session with the ledger's changes in between. No in-game " +
            "text is echoed. list=true lists sessions. Writes state\\session.md.",
            Schema(WorkspaceProp, ("list", "boolean", "list the sessions the logs cover", false),
                ("session", "string", "1 = newest (default), 2, or an id like 2026-12-18_09-58", false),
                ("since", "string", "only events from HH:mm[:ss] / yyyy-MM-dd HH:mm", false),
                ("until", "string", "only events up to this time", false),
                ("prev", "string", "the session to diff against (default: the last earlier one that ran 15+ min)", false),
                ("skyrimnet", "boolean", "scan SkyrimNet's log (default true; false saves time on a big log)", false),
                ("diff", "boolean", "diff against the previous session (default true)", false)),
            a =>
            {
                var l = With(a, "session").ToList();
                if (a["list"]?.GetValue<bool>() == true) l.Add("--list");
                foreach (var k in new[] { "session", "since", "until", "prev" })
                    if (a[k]?.GetValue<string>() is { Length: > 0 } v) l.AddRange(["--" + k, v]);
                if (a["skyrimnet"]?.GetValue<bool>() == false) l.Add("--no-skyrimnet");
                if (a["diff"]?.GetValue<bool>() == false) l.Add("--no-diff");
                return l.ToArray();
            }),
        new("concord_saves",
            "Save health, read-only on the save: Concord's own parse of the save (.ess, LZ4 / zlib) - Papyrus strings of 4096+ " +
            "bytes (a crash on load at ID 104661; the answer names the fix mod 'Papyrus Long String Fix') and near the limit, each " +
            "with what holds it (script member, array, stack-frame local), script instances, active / suspended stacks, queued " +
            "calls, deep stacks; the co-save's StorageUtil by key prefix and its plugin blocks - PLUS ReSaver++'s report of a COPY " +
            "(threads, suspended stacks by script, unattached / undefined instances, script-call floods) when resaverpp-cli is " +
            "found (the user sets its place with concord tools set resaver). Verdict OK / RISKY / WILL CRASH; text is never shown. Default: " +
            "the newest save; compare=true with two saves shows what grew. action=clean (one save, after the user's yes): " +
            "ReSaver++ writes a CLEANED COPY into staging\\saves-clean (actions=, default remove-undefined, remove-unattached, " +
            "terminate-undefined, remove-stranded-threads, clear-floods), read back with a new report; the original save is " +
            "never touched. Live stacks while the game runs: SkyLink. Writes state\\saves\\<save>.md.",
            Schema(WorkspaceProp, ("action", "report|clean", "report (default) | clean - a cleaned COPY, needs the user's yes", false),
                ("saves", "string[]", "save names or paths (default: the newest; clean: exactly one)", false),
                ("compare", "boolean", "with two saves: what changed between them (state\\saves\\compare.md)", false),
                ("near", "integer", "strings this long count as near the limit (default 3800)", false),
                ("families", "string", "StorageUtil key prefixes to split out one level deeper, ';'-separated (default: a private rules pack's, else none)", false),
                ("no_resaver", "boolean", "leave ReSaver++'s report out (faster)", false),
                ("actions", "string[]", "clean: remove-undefined | remove-unattached | terminate-undefined | remove-stranded-threads | clear-floods", false)),
            a =>
            {
                var clean = a["action"]?.GetValue<string>() == "clean";
                var l = clean ? With(a, "saves", "clean").ToList() : With(a, "saves").ToList();
                // a save named like one of the command's own words goes with its extension: saves=["clean", ...] must never
                // become 'saves clean', which the user is asked about (review S1)
                if (a["saves"] is JsonArray arr)
                    l.AddRange(arr.Select(x => x!.GetValue<string>()).Select(s => s.Trim().ToLowerInvariant() is "clean" or "list" ? s.Trim() + ".ess" : s));
                if (a["compare"]?.GetValue<bool>() == true) l.Add("--compare");
                if (a["near"] is { } n) l.AddRange(["--near", n.ToString()]);
                if (a["families"]?.GetValue<string>() is { Length: > 0 } f) l.AddRange(["--families", f]);
                if (a["no_resaver"]?.GetValue<bool>() == true) l.Add("--no-resaver");
                if (a["actions"] is JsonArray acts && acts.Count > 0) l.AddRange(["--actions", string.Join(";", acts.Select(x => x!.GetValue<string>()))]);
                // the server asked the user before this runs (OutsideWrite: saves clean)
                if (clean) l.Add("--yes");
                return l.ToArray();
            }),
        new("concord_setup",
            "Stage S0 preflight, all code: the required parts (MO2 profile, game runtime, SKSE, Address Library, houseCARL " +
            "version, free space), what each optional tool or mod enables and whether it is there (SkyrimNet, Papyrus " +
            "compiler + sources, Creation Kit + CK Platform Extended, MCM Memory, MCM Recorder, MCM Bridge + Concord " +
            "Companion, DevBench and its server state, ffmpeg, Crash Logger, LOOT masterlist, Java), what to do about the " +
            "missing ones (suggestions - it installs nothing), and the setup questions still open. Writes state\\setup.md.",
            Schema(WorkspaceProp),
            a => With(a, "setup")),
        new("concord_live",
            "MCM menus of the RUNNING game through Concord Companion + MCM Bridge (both enabled, a save loaded; stops at once " +
            "when the game is not running). Skyrim SE / AE (SkyrimSE.exe, any store); not Skyrim VR. action: status | dump (every option's live value, range, default and items, read " +
            "by driving each menu - sets nothing; mods= limits, dialogs=false skips dialogs) | apply file= (changes: mcm_id, " +
            "page, option {setting_id | state | label, type, index, nth}, value, through each option's own handler; a DRY RUN " +
            "unless write=true - only with the user's yes; leaves <id>.undo.json) | stop (the running job) | diff old= file= (two " +
            "dumps by file or id, no game; writes an apply file with the changes back to old). Results: state\\live\\<id>.json.",
            Schema(WorkspaceProp, ("action", "status|dump|apply|stop|diff", "status | dump | apply | stop | diff", true),
                ("mods", "string[]", "dump: the menus to read (default: all).", false),
                ("dialogs", "boolean", "dump: open dialogs for ranges and items (default true).", false),
                ("file", "string", "apply: JSON array of changes (or an object with \"changes\"). diff: the newer dump.", false),
                ("write", "boolean", "apply: really set the values (default false = dry run).", false),
                ("old", "string", "diff: the older dump.", false),
                ("wait", "integer>=1", "Seconds to wait for the result (default 3600).", false),
                ("skse_logs", "string", SkseLogsText, false)),
            a =>
            {
                var action = a["action"]!.GetValue<string>();
                var l = With(a, ["live", action]).ToList();
                if (action == "dump") l.InsertRange(2, (a["mods"] as JsonArray ?? []).Select(x => x!.GetValue<string>()));
                if (action == "dump" && a["dialogs"]?.GetValue<bool>() == false) l.Add("--no-dialogs");
                if (action == "apply" && a["file"]?.GetValue<string>() is { Length: > 0 } file) l.Insert(2, file);
                if (action == "apply" && a["write"]?.GetValue<bool>() == true) l.Add("--write");
                if (action == "diff" && a["old"]?.GetValue<string>() is { } older && a["file"]?.GetValue<string>() is { } newer)
                    l.AddRange([older, newer]);
                if (a["wait"]?.GetValue<int>() is { } wait) l.AddRange(["--wait", wait.ToString()]);
                if (a["skse_logs"]?.GetValue<string>() is { Length: > 0 } logs) l.AddRange(["--skse-logs", logs]);
                return l.ToArray();
            }),
        new("concord_jobs",
            "Job scan: runs every job's patterns (rules\\jobs.yaml + workspace answers\\jobs-extra.yaml) over MCM options, " +
            "config keys, dialogue, quests, SkyrimNet actions and prompts, scripts and mod names. Candidates only - " +
            "confirm each from feature maps. Writes state\\jobs-scan.json and state\\jobs\\<job>.md.",
            Schema(WorkspaceProp), a => With(a, "jobs")),
        new("concord_map",
            "Feature maps (S3). action: status (tiers and the queue; next=N, estimate=true) | auto (maps code writes: no-behaviour " +
            "and code-tier mods) | plan (drafter batches -> state\\map-plan.json) | links (hand-offs recorded on both sides) | " +
            "check / expand / put file= (validate / show expanded / validate and store) | show mods= | draft mods= or all=true " +
            "(naming pass: groups cut by code -> staging\\drafts\\batch-NN.md, with the token estimate) | name file= (the naming " +
            "answers; check=true validates only). Maps cite dossier ids (controls [\"M12\",\"C3\"], evidence [\"Q4\"]); check and " +
            "put expand them. How to map: the concord skill's Mapping section (naming pass first); dossier mapping: the concord-map skill.",
            Schema(WorkspaceProp, ("action", "status|auto|plan|links|check|expand|put|show|draft|name", "status | auto | plan | links | check | expand | put | show | draft | name", true),
                ("file", "string", "Feature map JSON file (check/put), or the naming pass's answers (name).", false), ("mods", "string[]", "For show and draft.", false),
                ("all", "boolean", "For draft: every deep / light mod without a current map.", false),
                ("check", "boolean", "For name: validate without storing.", false),
                ("redo", "boolean", "For draft: draft the named mods again even when their map is current (a map in state review).", false),
                ("batch", "integer>=1", "For draft: batch size in tokens (default 25000).", false),
                ("tier", "recheck|deep|light|code|auto", "For status: list only this tier's queue (recheck | deep | light | code | auto).", false),
                ("next", "integer>=1", "For status: how many queued mods to list.", false),
                ("estimate", "boolean", "For status: token estimate per budget mode (full / balanced / economy).", false)),
            a =>
            {
                var l = With(a, "map", a["action"]!.GetValue<string>()).ToList();
                if (a["estimate"]?.GetValue<bool>() == true) l.Add("--estimate");
                if (a["all"]?.GetValue<bool>() == true) l.Add("--all");
                if (a["check"]?.GetValue<bool>() == true) l.Add("--check");
                if (a["file"]?.GetValue<string>() is { Length: > 0 } f) l.Add(f);
                if (a["mods"] is JsonArray ms) l.AddRange(ms.Select(x => x!.GetValue<string>()));
                if (a["next"] is JsonValue n) l.AddRange(["--next", n.ToString()]);
                if (a["redo"]?.GetValue<bool>() == true) l.Add("--redo");
                if (a["batch"] is JsonValue b) l.AddRange(["--batch", b.ToString()]);
                if (a["tier"]?.GetValue<string>() is { Length: > 0 } t) l.AddRange(["--tier", t]);
                return l.ToArray();
            }),
        new("concord_library",
            "Map library (M11): reviewed maps reused across modlists by evidence, never by name. action: status | export (this " +
            "list's reviewed maps; mods=, to= folder, default the instance's library) | match (does a library map describe what " +
            "runs HERE - files by content, overriding files and records, scripts used: exact / partial / variant / none -> " +
            "state\\library-match.md; apply=true stores exact ones and stages the rest for a re-check). Needs houseCARL. " +
            "Decision library: decisions-status | decisions-export (this list's settings decisions, adapters, reviewed job " +
            "rankings, world verdicts) | decisions-match (what fits HERE, proven by code: same option, same menu script or known " +
            "writes, same answer / job role / rule / own value -> state\\decision-library.md; apply=true writes them into rows " +
            "undecided here; the rest goes to decide auto, then Claude).",
            Schema(WorkspaceProp, ("action", "status|export|match|decisions-status|decisions-export|decisions-match", "status | export | match | decisions-status | decisions-export | decisions-match", true),
                ("mods", "string[]", "Only these mods.", false),
                ("apply", "boolean", "For match: store exact matches, stage partial / variant ones. For decisions-match: write the reused decisions.", false),
                ("to", "string", "For export: the library folder to write (inside the workspace or the MO2 instance folder).", false),
                ("from", "string", "For match: read only this library folder.", false)),
            a =>
            {
                var action = a["action"]!.GetValue<string>();
                var l = (action.StartsWith("decisions-") ? With(a, "library", "decisions", action[10..]) : With(a, "library", action)).ToList();
                if (a["mods"] is JsonArray ms) l.AddRange(ms.Select(x => x!.GetValue<string>()));
                if (a["apply"]?.GetValue<bool>() == true) l.Add("--apply");
                if (a["to"]?.GetValue<string>() is { Length: > 0 } to) l.AddRange(["--to", to]);
                if (a["from"]?.GetValue<string>() is { Length: > 0 } from) l.AddRange(["--from", from]);
                return l.ToArray();
            }),
        new("concord_facts",
            "Ranking facts per mod: stability (broken scripts, missing fragments), file dates, script load (timers, " +
            "sub-second timers, random rolls), how many mods use it, SkyrimNet content and the SkyrimNet mods that hook it.",
            Schema(WorkspaceProp, ("mods", "string[]", "Mods; none = all mods to state\\facts.json.", false)),
            a => With(a, ["facts", .. (a["mods"] as JsonArray ?? []).Select(x => x!.GetValue<string>())])),
        new("concord_rank",
            "Job rankings and proposed owners (stage S4), stored at decisions\\jobs\\<job>.json. action: status | auto " +
            "[dry_run=true] | draft jobs=[...] | propose file= | check file= | put file= | show jobs=. auto stores what code " +
            "ranks itself: cooperative jobs (every candidate keeps its part; leads for doubles in the summary) and jobs with one " +
            "candidate - never over a stored ranking. draft writes staging\\jobs\\<job>.json per job: every candidate with the " +
            "code's scores (the facts' criteria and conflicts from the control tables - change one only with a reason); Claude " +
            "scores coverage FIRST, then propose totals the scores and, when one leads clearly, names that owner with the " +
            "others' features filled in; Claude confirms or changes, then check -> put.",
            Schema(WorkspaceProp, ("action", "status|auto|draft|propose|check|put|show", "status | auto | draft | propose | check | put | show", true),
                ("file", "string", "Job decision JSON (propose / check / put).", false), ("jobs", "string[]", "For show; for draft: the jobs.", false),
                ("dry_run", "boolean", "auto: list only, store nothing.", false)),
            a =>
            {
                var l = With(a, "rank", a["action"]!.GetValue<string>()).ToList();
                if (a["file"]?.GetValue<string>() is { Length: > 0 } f) l.Add(f);
                if (a["jobs"] is JsonArray js) l.AddRange(js.Select(x => x!.GetValue<string>()));
                if (a["dry_run"]?.GetValue<bool>() == true) l.Add("--dry-run");
                return l.ToArray();
            }),
        new("concord_settings",
            "Find a setting by name everywhere it lives, STAGE a change, or CHANGE one with an undo. action=find (default): name= across the game INIs " +
            "(Skyrim.ini / SkyrimPrefs.ini / SkyrimCustom.ini / plugin INIs / MO2 INI Tweaks, as the engine resolves them), every " +
            "mod's INI / TOML / JSON / YAML (the winning copy read from disk: MO2 overwrite counts), MCM Helper defaults + the user's " +
            "MCM\\Settings file, SkyUI menu options (their value lives in the save), StorageUtil JSON settings, GMST / GLOB records " +
            "of the active plugins (load order). Each: effective value, the file that wins, every copy. Short answer + " +
            "state\\settings\\find-<name>.md. action=set name= value=: one exact setting (narrow with source= / file= / mod=) " +
            "patched into a COPY in staging\\settings-set\\<folder> (a mod folder with meta.ini) + CHANGES.md with the " +
            "before/after diff; nothing live is written. GMST / GLOB: a record spec for houseCARL. action=change name=<setting id " +
            "from state\\settings-page.json> value=: old -> new; apply=true writes it after the user's yes " +
            "(SkyrimNet's own files in MO2's Overwrite too, never one with a password or an API key; a hotkey takes the key's name, value=F7). action=undo name=<change id>; " +
            "changed=<code from the undo's preview> when SkyrimNet wrote the file since.",
            Schema(WorkspaceProp, ("action", "find|set|change|changes|undo", "find (default), set (stage), change, undo, changes (list).", false),
                ("name", "string", "The setting: a key (fJumpHeightMin), Section.Key, [Section] Key, key:Section, an EditorID, or part of one (find).", false),
                ("value", "string", "action=set / change: the new value.", false),
                ("apply", "boolean", "change / undo: write it.", false),
                ("changed", "string", "undo: the code the preview shows when the file was written since. Pass it only after the user said yes to that.", false),
                ("source", "string", "Only these sources (comma-separated): gameini, config, mcmhelper, skyui, storageutil, gmst, glob.", false),
                ("exact", "boolean", "find: whole names only (key or Section.Key), no partial matches.", false),
                ("file", "string", "set: the Data path of the file to change, when several hold the name.", false),
                ("mod", "string", "set: the mod that owns the setting, when several do.", false),
                ("into", "string", "set: the staged folder's name (default 'Concord Settings Patch'; later changes add to it).", false),
                ("all_json", "boolean", "Every StorageUtil JSON. Not only *settings* / *config* files.", false),
                ("my_games", "string", MyGamesText + " Its game INIs are read there.", false)),
            a =>
            {
                var act = a["action"]?.GetValue<string>() ?? "find";
                // before the question to the user and its log: both print the command
                if (Concord.Core.SkyrimNet.SnFiles.LooksSecret(a["value"]?.GetValue<string>())) throw new ArgumentException(Concord.Core.SkyrimNet.SnFiles.SecretWish);
                if (a["value"]?.GetValue<string>() is { Length: > 0 } wish && Concord.Core.Extract.Secrets.WhyNot(a["name"]?.GetValue<string>() ?? "", wish) is { } not) throw new ArgumentException(not);
                if (act == "changes") return With(a, "settings", act);
                // name and value are checked before this runs (Needs); the contract test calls it with the action alone
                var l = With(a, "settings", act, a["name"]?.GetValue<string>() ?? "").ToList();
                if (act is "change" or "undo")
                {
                    if (act == "change") l.AddRange(["--value", a["value"]?.GetValue<string>() ?? ""]);
                    if (act == "undo" && a["changed"]?.GetValue<string>() is { Length: > 0 } seen)
                        l.AddRange(["--changed", Concord.Core.SkyrimNet.SnSince.IsToken(seen) ? seen : throw new ArgumentException("changed= takes the code of the undo's preview (12 signs)")]);
                    if (a["apply"]?.GetValue<bool>() == true) l.Add("--apply");
                    return l.ToArray();
                }
                if (a["value"]?.GetValue<string>() is { } v && act == "set") l.Add(v);
                foreach (var (arg, opt) in new[] { ("source", "--source"), ("file", "--file"), ("mod", "--mod"), ("into", "--into"), ("my_games", "--my-games") })
                    if (a[arg]?.GetValue<string>() is { Length: > 0 } s) l.AddRange([opt, s]);
                if (a["exact"]?.GetValue<bool>() == true) l.Add("--exact");
                if (a["all_json"]?.GetValue<bool>() == true) l.Add("--all-json");
                return l.ToArray();
            }),
        new("concord_refs",
            "Reverse lookup over the dependency graph: who references name= - a script (scripts that extend it or use its type, " +
            "records that carry it, scripts that name it), a mod event (senders, listeners), a settings key (scripts that name it, " +
            "MCM options that write / show it, config, distributor and SkyrimNet files that hold it), a plugin (masters, " +
            "distributor / config lines) or a form (Plugin.esp|0x800, an EditorID). Read-only; short answer + state\\refs\\<name>.md.",
            Schema(WorkspaceProp, ("name", "string", "Script, mod event, settings key, plugin (X.esp) or form (Plugin.esp|0x800 / EditorID).", true),
                ("kind", "script|event|key|plugin|form", "Read the name as this only (default: every kind it fits).", false),
                ("limit_mb", "integer>=1", "MB of text files (configs, distributors, prompts) to read (default 64).", false)),
            a =>
            {
                var l = With(a, "refs", a["name"]!.GetValue<string>()).ToList();
                if (a["kind"]?.GetValue<string>() is { Length: > 0 } k) l.AddRange(["--kind", k]);
                if (a["limit_mb"] is { } mb) l.AddRange(["--limit", mb.GetValue<int>().ToString()]);
                return l.ToArray();
            }),
        new("concord_deadkeys",
            "Settings keys nothing reads (the author's hand method as code): StorageUtil JSON settings keys (and " +
            "INI / TOML keys with configs=true) checked against every winning script's string table, the owning mod's DLLs and " +
            "text files, and the SkyrimNet prompts; keys built from a prefix a script concatenates are 'built', keys only a menu " +
            "names are 'menu'. A lead, not a removal list. Read-only; state\\deadkeys.md.",
            Schema(WorkspaceProp, ("mods", "string[]", "Only keys of these mods (default: every mod).", false),
                ("configs", "boolean", "Also the mods' INI / TOML settings keys.", false),
                ("all_json", "boolean", "Every StorageUtil JSON. Not only *settings* / *config* files.", false)),
            a =>
            {
                var l = With(a, "deadkeys").ToList();
                if (a["mods"] is JsonArray ms) l.AddRange(ms.Select(x => x!.GetValue<string>()));
                if (a["configs"]?.GetValue<bool>() == true) l.Add("--configs");
                if (a["all_json"]?.GetValue<bool>() == true) l.Add("--all-json");
                return l.ToArray();
            }),
        new("concord_perf",
            "Performance mode (concord perf) for a CPU with fast and slow cores (Intel 12th gen and later, some others): while " +
            "the game runs it gets the fast cores and High priority, and the helper programs in rules\\perf-helpers.json go to " +
            "the slow cores; everything is put back when the game exits, on off, and after a forced stop. No workspace, no " +
            "admin. Concord never launches the game: to play in Performance mode, action=\"next game\" (a hidden watcher for " +
            "the next game only, it ends when the game exits) or on (stays on until off), then the user launches the game " +
            "the usual way (MO2, their launcher, or your own MO2 tool) - the watcher applies when SkyrimSE.exe starts. A CPU " +
            "with one kind of core: status says so and on does nothing. action: status (the split, the plan, the helper list, " +
            "watcher on / off, the running game's cores and priority) | explain (the plain text: what it does, what not, no " +
            "guaranteed gain, how to undo) | on | next game | off | ab (one A/B record - arm, game cores, priority, helpers, " +
            "power plan - appended to %LOCALAPPDATA%\\Concord\\perf\\ab.jsonl; launches nothing). on, next game and off " +
            "change running programs: only after the user's yes. In concord_ship: action=\"perf next game\" and so on.",
            Schema(("action", "status|explain|on|next game|off|ab", "status | explain | on | next game | off | ab", true),
                ("game", "string", "perf: the game's program name when not SkyrimSE (e.g. SkyrimVR).", false),
                ("arm", "A|B", "ab: A = Performance mode on, B = off (default: what the machine shows).", false),
                ("note", "string", "ab: a note for this run (route, cell, frame numbers).", false)),
            a =>
            {
                var action = a["action"]!.GetValue<string>();
                var l = new List<string> { "perf", action == "next game" ? "on" : action };
                if (action == "next game") l.Add("--until-exit");
                if (a["game"]?.GetValue<string>() is { Length: > 0 } g) l.AddRange(["--game", g]);
                if (action == "ab")
                {
                    l.AddRange(["--log", Path.Combine(Concord.Core.Perf.PerfStore.Default().Dir, "ab.jsonl")]);
                    if (a["arm"]?.GetValue<string>() is { Length: > 0 } arm) l.AddRange(["--arm", arm]);
                    if (a["note"]?.GetValue<string>() is { Length: > 0 } note) l.AddRange(["--note", note]);
                }
                return l.ToArray();
            }),
    ];

    public static int Run()
    {
        var utf8 = new UTF8Encoding(false);
        var protocol = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
        var input = new StreamReader(Console.OpenStandardInput(), utf8);
        var diagnostics = Console.Error;
        Console.SetOut(TextWriter.Null); // nothing may write to stdout but the protocol
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";
        var build = Build.Take();
        var pending = new List<Task>();
        var slots = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount / 2, 2, 8));
        // calls still running, by request id: a notifications/cancelled kills that call's child
        var running = new System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource>();
        SendToClient = m => Send(protocol, m);
        // ended another way than by the client closing stdin (Ctrl+C, a console close): the jobs' processes go too
        AppDomain.CurrentDomain.ProcessExit += (_, _) => StopJobs(TimeSpan.FromSeconds(5));

        while (input.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            JsonNode? node;
            try { node = JsonNode.Parse(line); }
            catch (JsonException) { Send(protocol, Error(null, -32700, "parse error: not one JSON message per line")); continue; }
            // only a request or notification object goes on; a batch, a bare value or an odd id gets an answer, never a crash
            if (node is not JsonObject msg)
            {
                Send(protocol, Error(null, -32600, "invalid request: send one JSON-RPC message object per line (batches are not supported)"));
                continue;
            }
            if (msg["id"] is { } rawId && rawId.GetValueKind() is not (JsonValueKind.String or JsonValueKind.Number))
            {
                Send(protocol, Error(null, -32600, "invalid request: the id must be a string or a number"));
                continue;
            }
            var id = msg["id"]?.DeepClone();
            var method = Text(msg["method"]);
            var parameters = msg["params"] as JsonObject;
            if (method == "notifications/cancelled" && parameters?["requestId"]?.ToJsonString() is { } cancelled &&
                running.TryGetValue(cancelled, out var cts))
                try { cts.Cancel(); }
                catch (ObjectDisposedException) { } // it finished just now
            if (id == null) continue; // notifications (initialized, cancelled) need no answer
            if (method == null)
            {
                // a client's answer to a server request (elicitation) carries result / error and no method
                if (msg["result"] is null && msg["error"] is null) Send(protocol, Error(id, -32600, "invalid request: the method must be a string"));
                else Answered(msg);
                continue;
            }
            if (msg["params"] is { } rawParams && parameters == null)
            {
                Send(protocol, Error(id, -32602, $"{method}: params must be an object"));
                continue;
            }
            try
            {
                switch (method)
                {
                    case "initialize":
                        var asked = Text(parameters?["protocolVersion"]);
                        CanElicit = parameters?["capabilities"]?["elicitation"] is JsonObject;
                        Send(protocol, Result(id, new JsonObject
                        {
                            ["protocolVersion"] = asked != null && KnownProtocols.Contains(asked) ? asked : KnownProtocols[0],
                            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject(), ["resources"] = new JsonObject(), ["logging"] = new JsonObject() },
                            ["serverInfo"] = new JsonObject { ["name"] = "concord", ["version"] = version },
                            ["instructions"] = "Concord: offline analysis and memory of an MO2 Skyrim SE/AE modlist. Each tool takes " +
                                               "action= as the CLI writes the command (\"which\", \"bridge build\"); action=help topic=X explains one. " +
                                               "Start: concord_workspace action=init once per profile, then concord_scan action=extract and " +
                                               "action=records (background jobs: concord_workspace action=jobs id= wait=). Before records, the " +
                                               "actions that read no plugin records run and say what they leave out; the ones built on records " +
                                               "say records has not run. Answers are short (~1,500 characters) and name the file with all of " +
                                               "it; detail=full shows up to 20,000. Resources: concord://mod/{name}, plugin/{name}, crash/{id}, " +
                                               "ledger/{date}, session/{id}. Record edits: houseCARL; the running game: DevBench; live stacks and " +
                                               "save cleaning: SkyLink. Skyrim does not start: concord_look action=wontstart. Which mod wins a file: concord_look action=which. Saved Nexus pages (what is " +
                                               "kept on this PC, a page's files and history, search them): concord_steward action=catalog. " +
                                               "Install history (which archive went into which folder, its version, FOMOD choices; recorded by " +
                                               "Concord Capture in MO2): concord_steward action=installs. Which Nexus archives hold a file of an " +
                                               "exact name, which Nexus mods require a mod: concord_scan action=\"lookup find-file\" / " +
                                               "\"lookup dependents\" (Concord asks Nexus itself, keyless). Internet off " +
                                               "(the user's Internet = Never): offline=true on extract, nexus, updates and lookup asks Nexus nowhere and " +
                                               "uses the cached answers" + (Concord.Core.Util.Offline.On
                                                   ? "; Concord is offline now (CONCORD_OFFLINE=1, or the window's Internet = Never), so every command is offline already." : "."),
                        }));
                        break;
                    case "ping":
                        Send(protocol, Result(id, new JsonObject()));
                        break;
                    case "tools/list":
                        Send(protocol, Result(id, new JsonObject
                        {
                            ["tools"] = new JsonArray(Listed().Select(t => (JsonNode)new JsonObject
                            {
                                ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema.DeepClone(),
                                ["annotations"] = Grouped.TryGetValue(t.Name, out var grouped) ? GroupAnnotations(grouped.Group) : McpAnnotations.For(t.Name),
                            }).ToArray()),
                        }));
                        break;
                    case "tools/call":
                        var name = Text(parameters?["name"]);
                        if (name == null)
                        {
                            Send(protocol, Error(id, -32602, "tools/call needs params.name, the tool's name (a string)"));
                            break;
                        }
                        if (parameters!["arguments"] is { } rawArgs && rawArgs is not JsonObject)
                        {
                            Send(protocol, Error(id, -32602, $"{name}: arguments must be an object of name: value pairs"));
                            break;
                        }
                        var args = parameters["arguments"] as JsonObject ?? new JsonObject();
                        var (call, problem) = Prepare(name, args);
                        if (call == null) { Send(protocol, Error(id, -32602, problem!)); break; }
                        if (Text(args["workspace"]) is { Length: > 0 } named) { LastWorkspace = named; NamePlace(named); }
                        var cmd = call.Cmd;
                        // a call without a workspace runs on this server's own default, pinned at its first use (or by
                        // an init through this server): an init in another session no longer moves it. A write needs it named once (NoPlace)
                        var noPlace = call.Own == null && cmd is { Length: > 0 } && Array.IndexOf(cmd, "--workspace") < 0 ? NoPlace(cmd) : null;
                        var pinned = false;
                        if (cmd is { Length: > 0 } && cmd[0] != "init" && Array.IndexOf(cmd, "--workspace") < 0 && Pinned() is { } pin)
                        {
                            cmd = [.. cmd, "--workspace", pin];
                            pinned = true;
                        }
                        var progressToken = parameters["_meta"]?["progressToken"]?.DeepClone();
                        // each call runs as its own concord process, side by side with the others (commands that write
                        // the workspace take its lock, so they still run one at a time); the answer goes out when it ends
                        var key = id.ToJsonString();
                        var cancel = new CancellationTokenSource();
                        // an id still running would make two answers with one id, and a cancel would stop the wrong call
                        if (!running.TryAdd(key, cancel))
                        {
                            cancel.Dispose();
                            Send(protocol, Error(id, -32600, $"id {key} belongs to a call still running - use a new id"));
                            break;
                        }
                        pending.Add(Task.Run(async () =>
                        {
                            var slot = false;
                            try
                            {
                                string text;
                                var failed = false;
                                string? approved = null, refused = null;
                                // a report / lock / export path the AI named outside where it belongs (review C2): refused
                                // before any question
                                var pathRefusal = call.Own == null ? PathRefusal(cmd!, WorkspaceOf(cmd!)) : null;
                                if (noPlace != null) { refused = noPlace; failed = true; }
                                else if (pathRefusal != null) { refused = pathRefusal; failed = true; }
                                else if (call.Own == null && call.Outside != null)
                                {
                                    // a yes to this server's own question: the call before looked, and the change is held to what it saw then
                                    List<string> look = [];
                                    var (no, what) = cmd is ["settings", "change", ..] && Held(call.Confirm, cmd, WorkspaceOf(cmd)) ? (null, call.Outside)
                                        : await LookFirst(call.Outside, cmd!, c => RunChild(c, TimeoutFor(call.Tool, c), cancel.Token), look);
                                    if (what != null) (no, what, cmd) = NameThePatches(what, cmd!, WorkspaceOf(cmd!));
                                    if (what == null) (refused, failed) = (no, true);
                                    else (refused, approved) = await Approval(what, call.Confirm, cmd!, WorkspaceOf(cmd!), cancel.Token, look);
                                }
                                // a write that waits on a job writing the same workspace, or a read of its half-done state
                                var (busyRefusal, busyNote) = call.Own == null ? JobConflict(call, cmd!) : (null, null);
                                // the server's own actions (help, jobs, ask user) start no long concord process: no slot
                                if (call.Own != null) (text, failed) = await call.Own(cancel.Token);
                                else if (refused != null) text = refused;
                                else if (busyRefusal != null) { text = busyRefusal; failed = true; }
                                else if (call.Background)
                                {
                                    var job = StartJob(call.Label, call.Tool, cmd!, j => Send(protocol, new JsonObject
                                    {
                                        ["jsonrpc"] = "2.0", ["method"] = "notifications/message",
                                        ["params"] = new JsonObject
                                        {
                                            ["level"] = j.Code is 0 or 2 ? "info" : "warning", ["logger"] = "concord",
                                            ["data"] = JobLine(j) + $" - concord_workspace action=jobs id={j.Id} for the answer",
                                        },
                                    }));
                                    text = StartedText(job, busyNote);
                                    busyNote = null;
                                }
                                else
                                {
                                    await slots.WaitAsync(cancel.Token);
                                    slot = true;
                                    // with a progressToken, at most one progress note a second: lines so far and the last one
                                    var lines = 0;
                                    var lastSent = DateTime.MinValue;
                                    Action<string>? progress = progressToken == null ? null : l =>
                                    {
                                        var count = Interlocked.Increment(ref lines);
                                        if (DateTime.Now - lastSent < TimeSpan.FromSeconds(1) || l.Trim().Length == 0) return;
                                        lastSent = DateTime.Now;
                                        Send(protocol, new JsonObject
                                        {
                                            ["jsonrpc"] = "2.0", ["method"] = "notifications/progress",
                                            ["params"] = new JsonObject
                                            {
                                                ["progressToken"] = progressToken.DeepClone(), ["progress"] = count,
                                                ["message"] = Covered(l) is { Length: > 200 } shown ? shown[..200] : Covered(l),
                                            },
                                        });
                                    };
                                    int code;
                                    (code, text) = await RunChild(cmd!, TimeoutFor(call.Tool, cmd!), cancel.Token, line: progress);
                                    failed = code is not (0 or 2);
                                    text = Covered(Calls(text));
                                    if (cmd![0] == "init" && !failed && InitWorkspace(text) is { } made) lock (PinLock) (_pinned, _placeNamed) = (made, true);
                                    // what differs from this tool's last answer to the same call (read tools; before the cut, so it stays)
                                    if (!failed && SinceLast(call.Tool, cmd, WorkspaceOf(cmd), text) is { } since) text = WithSince(call.Tool, since, text);
                                    // a writer beside this read: said first, and inside the cut, so the answer keeps its size limit
                                    if (busyNote != null) { text = busyNote + "\n\n" + text; busyNote = null; }
                                    // keys reads any file and opens no workspace: its overflow never goes into a workspace
                                    text = Shape(text, call.Tool, call.Tool == "concord_keys" ? null : WorkspaceOf(cmd!), call.Detail);
                                    // when the data behind the answer was made (workspace, first steps, files it names)
                                    if (cmd[0] != "init" && Concord.Core.Util.Freshness.Stamp(WorkspaceOf(cmd), text, pinned) is { } stamp)
                                        text = text.TrimEnd() + "\n\n" + stamp;
                                }
                                // a cancelled call gets no answer (the client gave up on it)
                                if (cancel.IsCancellationRequested) return;
                                if (busyNote != null && refused == null) text = busyNote + "\n\n" + text;
                                if (approved != null && refused == null) text = approved + "\n\n" + text;
                                // the [data] line names the workspace; an answer without it (a refusal, a question) says it here
                                if (pinned && !text.Contains("[data] workspace ")) text = $"workspace: {WorkspaceOf(cmd!)} (this MCP server's default; pass workspace for another)\n{text}";
                                if (build.Stale() is { } note) text = note + "\n\n" + text;
                                Send(protocol, Result(id, new JsonObject
                                {
                                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
                                    ["isError"] = failed,
                                }));
                            }
                            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                            catch (Exception e)
                            {
                                diagnostics.WriteLine(e);
                                Send(protocol, Error(id, -32603, Concord.Core.Extract.Secrets.Hide(e.Message)));
                            }
                            finally
                            {
                                if (slot) slots.Release();
                                running.TryRemove(key, out _);
                                cancel.Dispose();
                            }
                        }));
                        pending.RemoveAll(t => t.IsCompleted);
                        break;
                    case "resources/list":
                        Send(protocol, Result(id, new JsonObject { ["resources"] = new JsonArray() }));
                        break;
                    case "resources/templates/list":
                        Send(protocol, Result(id, new JsonObject
                        {
                            ["resourceTemplates"] = new JsonArray(ResourceTemplates.Select(t => (JsonNode)new JsonObject
                            {
                                ["uriTemplate"] = t.Template, ["name"] = t.Name, ["description"] = t.Description, ["mimeType"] = "text/markdown",
                            }).ToArray()),
                        }));
                        break;
                    case "resources/read":
                        var uri = Text(parameters?["uri"]);
                        if (uri == null) { Send(protocol, Error(id, -32602, "resources/read needs params.uri (a string)")); break; }
                        var readId = id;
                        pending.Add(Task.Run(async () =>
                        {
                            try
                            {
                                var (text, why) = await ReadResource(uri, CancellationToken.None) is var (found, reason) ? (found == null ? null : Covered(found), reason) : default;
                                Send(protocol, text == null ? Error(readId, -32002, why!) : Result(readId, new JsonObject
                                {
                                    ["contents"] = new JsonArray(new JsonObject { ["uri"] = uri, ["mimeType"] = "text/markdown", ["text"] = text }),
                                }));
                            }
                            catch (Exception e)
                            {
                                diagnostics.WriteLine(e);
                                Send(protocol, Error(readId, -32603, Concord.Core.Extract.Secrets.Hide(e.Message)));
                            }
                        }));
                        pending.RemoveAll(t => t.IsCompleted);
                        break;
                    case "logging/setLevel":
                        Send(protocol, Result(id, new JsonObject()));
                        break;
                    default:
                        Send(protocol, Error(id, -32601, $"method not found: {method}"));
                        break;
                }
            }
            catch (Exception e)
            {
                diagnostics.WriteLine(e);
                Send(protocol, Error(id, -32603, Concord.Core.Extract.Secrets.Hide(e.Message)));
            }
        }
        Task.WaitAll(pending.ToArray()); // answer every call still running before the server ends
        // the client is gone: a background job's concord process (and its children) must not outlive the server and keep
        // the workspace lock (review C17)
        StopJobs(TimeSpan.FromSeconds(30));
        return 0;
    }

    /// <summary>The longest a call may run: 20 minutes (CONCORD_MCP_TIMEOUT_MIN changes it); a call with --wait (concord_live)
    /// that wait plus 5 minutes, a live call without one 65 minutes (its default wait is an hour). A cold inventory takes
    /// ~2 min, a houseCARL call at most 10.</summary>
    internal static TimeSpan TimeoutFor(string tool, string[] cmd)
    {
        var w = Array.IndexOf(cmd, "--wait");
        if (w >= 0 && w + 1 < cmd.Length && int.TryParse(cmd[w + 1], out var secs)) return TimeSpan.FromSeconds(secs) + TimeSpan.FromMinutes(5);
        if (tool == "concord_live") return TimeSpan.FromMinutes(65);
        return TimeSpan.FromMinutes(int.TryParse(Environment.GetEnvironmentVariable("CONCORD_MCP_TIMEOUT_MIN"), out var m) && m > 0 ? m : 20);
    }

    /// <summary>The log folder arguments: the folder every log reader finds itself (GameFolders: the setting, else the My Games
    /// folder of the edition - SE, its GOG / Epic / MS copies, VR - whose log is newest), not one fixed path (review C45).</summary>
    private const string MyGamesText = "The game's My Games folder (e.g. Documents\\My Games\\Skyrim Special Edition), when not the " +
                                       "one Concord finds (the edition with the newest log, or 'concord tools set logs DIR').";

    private const string SkseLogsText = "The game's SKSE log folder (My Games\\<edition>\\SKSE), when not the one Concord finds " +
                                        "(the edition with the newest log, or 'concord tools set logs DIR').";

    /// <summary>The most text one answer carries into Claude's context.</summary>
    internal const int MaxText = 20_000;

    private static int _capped;

    /// <summary>A longer answer keeps its start and its last 6,000 characters (the run log's summary lines); the whole text
    /// goes to &lt;workspace&gt;\state\mcp-out-&lt;tool&gt;-&lt;time&gt;-&lt;process&gt;-&lt;n&gt;.txt (else %LOCALAPPDATA%\Concord),
    /// one file per answer so two calls at once never overwrite each other's, and the answer says where. Files older than
    /// a day (and the old one-per-tool mcp-last-&lt;tool&gt;.txt) are removed. The cut never splits a surrogate pair.
    /// max / tail: a shorter answer (the default summary: SummaryText, its last 900 characters).</summary>
    internal static string Cap(string text, string tool, string? workspace, int max = MaxText, int tail = 6_000)
    {
        text = Covered(text); // the file with the whole answer shows no more than the answer
        if (text.Length <= max) return text;
        var state = workspace != null ? Path.Combine(workspace, "state") : null;
        var dir = state != null && Directory.Exists(state) ? state
            : Path.Combine(Concord.Core.Util.UserFolders.LocalAppData(), "Concord");
        var file = Path.Combine(dir, $"mcp-out-{tool}-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}-{Interlocked.Increment(ref _capped)}.txt");
        string where;
        try
        {
            Directory.CreateDirectory(dir);
            Concord.Core.Util.AtomicFile.WriteAllText(file, text, new UTF8Encoding(false));
            where = $"the full output: {file}";
            foreach (var old in OldOutputs(dir))
                try { File.Delete(old); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // in use or protected: next time
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { where = $"the full output could not be saved ({e.Message})"; }
        var head = max - tail;
        if (char.IsHighSurrogate(text[head - 1])) head--;
        if (char.IsLowSurrogate(text[^tail])) tail--;
        var more = max < MaxText ? "; detail=full shows up to 20,000" : "";
        return text[..head] + $"\n\n[... {text.Length - head - tail:N0} characters cut - {where}{more} ...]\n\n" + text[^tail..];
    }

    /// <summary>How many saved full outputs a folder keeps at most, the newest (older than a day go anyway).</summary>
    internal const int KeepOutputs = 40;

    /// <summary>The saved full outputs to remove: older than a day, the old one-per-tool mcp-last-*.txt, and any past the
    /// newest KeepOutputs.</summary>
    internal static List<string> OldOutputs(string dir) =>
        Directory.EnumerateFiles(dir, "mcp-*.txt")
            .Where(f => Path.GetFileName(f).StartsWith("mcp-out-") || Path.GetFileName(f).StartsWith("mcp-last-"))
            .Select(f => (File: f, Time: File.GetLastWriteTime(f)))
            .OrderByDescending(x => x.Time)
            .Where((x, i) => i >= KeepOutputs || x.Time < DateTime.Now.AddDays(-1) || Path.GetFileName(x.File).StartsWith("mcp-last-"))
            .Select(x => x.File).ToList();

    /// <summary>A JSON string's text, or null for anything else (a number, an object, nothing).</summary>
    private static string? Text(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static readonly object PinLock = new();
    private static string? _pinned;
    private static bool _placeNamed;

    /// <summary>The first workspace a call names becomes this server's default, for writing too; later ones are for their
    /// own call.</summary>
    internal static void NamePlace(string workspace)
    {
        lock (PinLock)
            if (!PlaceNamed && File.Exists(Path.Combine(workspace, "workspace.json"))) (_pinned, _placeNamed) = (workspace, true);
    }

    // CONCORD_WORKSPACE in the server's environment names it too
    private static bool PlaceNamed => _placeNamed || Environment.GetEnvironmentVariable("CONCORD_WORKSPACE") is { Length: > 0 };

    /// <summary>The refusal for a call that writes while no call, init or CONCORD_WORKSPACE has named a workspace to this
    /// server: the PC's last one can be another list's. Null when the call may run.</summary>
    internal static string? NoPlace(string[] cmd)
    {
        if (PlaceNamed || !Program.LeavesFiles(cmd) || Pinned() is not { } last) return null;
        return Program.NoPlaceText($"concord {string.Join(" ", cmd.Take(2).Where(c => !c.StartsWith('-')))}", last,
            $"  call this again with workspace=\"{last}\" (once: it is then this server's default). Not sure whose list it is? Ask the user.");
    }

    /// <summary>This server's default workspace: the machine's last init when first asked, then kept for the server's
    /// life (another session's init moves the machine-wide default; an init through this server moves this one).</summary>
    internal static string? Pinned(string? lastFile = null)
    {
        lock (PinLock)
        {
            if (_pinned != null) return _pinned;
            // CONCORD_WORKSPACE in the server's environment pins it for good (one server per workspace)
            if (lastFile == null && Environment.GetEnvironmentVariable("CONCORD_WORKSPACE") is { Length: > 0 } env) return _pinned = env;
            var last = lastFile ?? LastWorkspaceFile();
            try { _pinned = File.Exists(last) ? File.ReadAllText(last).Trim() is { Length: > 0 } t ? t : null : null; }
            catch (IOException) { }
            return _pinned;
        }
    }

    /// <summary>The workspace an init's output names ("workspace: DIR", its first line).</summary>
    internal static string? InitWorkspace(string text) =>
        text.Split('\n').Select(l => l.TrimEnd('\r')).FirstOrDefault(l => l.StartsWith("workspace: ", StringComparison.Ordinal))?[11..].Trim();

    /// <summary>The workspace a command runs on: its --workspace, else the last init's (as the CLI picks it).</summary>
    private static string? WorkspaceOf(string[] cmd)
    {
        // the last one, as the program reads it (review S2)
        var w = Array.LastIndexOf(cmd, "--workspace");
        if (w >= 0 && w + 1 < cmd.Length) return cmd[w + 1];
        if (Environment.GetEnvironmentVariable("CONCORD_WORKSPACE") is { Length: > 0 } env) return env;
        var last = LastWorkspaceFile();
        try { return File.Exists(last) ? File.ReadAllText(last).Trim() : null; }
        catch (IOException) { return null; }
    }

    /// <summary>The machine's last init (the CLI's LastWorkspaceFile: the environment's LOCALAPPDATA first).</summary>
    private static string LastWorkspaceFile() =>
        Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } la ? la : Concord.Core.Util.UserFolders.LocalAppData(),
            "Concord", "last-workspace.txt");

    /// <summary>Runs one command as a child concord process (the exe next to this one - the current build on disk) with
    /// stdout and stderr captured in the order they arrive (the run log goes to stderr). Exit code 2 means "finished,
    /// with warnings" and is not reported as a tool error. Past the timeout, or when the call is cancelled, the child and
    /// its own children are killed (its workspace lock goes with it). exe: another program (tests); line: told every line
    /// as it arrives (progress, background jobs).</summary>
    internal static async Task<(int Code, string Text)> RunChild(string[] args, TimeSpan timeout, CancellationToken cancel, string? exe = null,
        Action<string>? line = null, Action<System.Diagnostics.Process>? started = null)
    {
        exe ??= Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "concord.exe" : "concord");
        if (!File.Exists(exe)) exe = Environment.ProcessPath!;
        var psi = new System.Diagnostics.ProcessStartInfo(exe)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["CONCORD_UTF8"] = "1";
        var sb = new StringBuilder();
        using var p = new System.Diagnostics.Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) { lock (sb) sb.AppendLine(e.Data); line?.Invoke(e.Data); } };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) { lock (sb) sb.AppendLine(e.Data); line?.Invoke(e.Data); } };
        p.Start();
        Concord.Core.Util.ChildInput.Close(p); // never the AI app's pipe
        started?.Invoke(p);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        string? stopped = null;
        try { await p.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            stopped = cancel.IsCancellationRequested ? "cancelled" : $"stopped after {timeout.TotalMinutes:0.#} min (the timeout)";
            try { p.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { } // it ended just now
        }
        p.WaitForExit(); // flushes the asynchronous readers
        var code = stopped != null ? -1 : p.ExitCode;
        string text;
        lock (sb) text = sb.ToString();
        if (stopped != null) text += $"\n(concord {string.Join(" ", args.Take(2))}: {stopped} part-way: what it had written so far stays and may be incomplete - run it again to its end)";
        if (code == 2) text += "\n(finished with warnings - see above)";
        return (code, text.Length > 0 ? text : $"exit code {code}");
    }

    /// <summary>The build this server runs. publish.ps1 updates dist\ while a server runs from it: a locked file is moved
    /// aside and the server keeps it, but an assembly not loaded yet would be read from the NEW file on first use - old
    /// CLI code calling new core code fails with MissingMethodException. So every Concord assembly is loaded at start
    /// (the server then runs one consistent old build), and each tool result says so once the files on disk changed.</summary>
    private sealed class Build
    {
        private readonly (string Path, DateTime Written)[] _files;
        private Build((string, DateTime)[] files) => _files = files;

        public static Build Take()
        {
            Assembly[] own = [Assembly.GetExecutingAssembly(), typeof(Concord.Core.Work.Workspace).Assembly];
            foreach (var reference in own.SelectMany(a => a.GetReferencedAssemblies()))
                try { Assembly.Load(reference); } catch { } // a missing optional dependency fails later, where it is used
            var dir = AppContext.BaseDirectory;
            return new Build(AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && a.Location.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
                .Select(a => (a.Location, File.GetLastWriteTimeUtc(a.Location))).ToArray());
        }

        public string? Stale()
        {
            var changed = _files.Where(f => File.GetLastWriteTimeUtc(f.Path) != f.Written).Select(f => Path.GetFileName(f.Path)).ToList();
            return changed.Count == 0 ? null
                : $"NOTE: Concord was rebuilt after this server started ({string.Join(", ", changed)} changed). Each call runs " +
                  "the new concord.exe, but this server still offers the old build's tools and arguments. Ask the user to " +
                  "reconnect the concord MCP server (/mcp -> concord -> Reconnect) to get the new build's tools.";
        }
    }

    private static JsonObject Result(JsonNode id, JsonNode result) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    private static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    // calls answer from several threads: one message per line, never interleaved
    private static void Send(StreamWriter w, JsonObject msg)
    {
        var line = msg.ToJsonString();
        lock (w) w.WriteLine(line);
    }
}
