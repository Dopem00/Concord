using System.Text.Json.Nodes;

namespace Concord.Cli;

/// <summary>MCP tool annotations (protocol 2025-03-26+): hints a client uses to auto-approve safe calls. Concord's meaning:
///   readOnlyHint    the tool writes nothing but Concord's own reports and caches in the workspace (state\, cache\,
///                   runs\) - files the next run makes again; never MO2, the game, a save, staging or your decisions
///   destructiveHint it can write outside the workspace (MO2 profile / mods folder, the running game's MCM, a save copy)
///                   or replace something you made; each such action still has its own backup + confirm gate
///   idempotentHint  the same call twice leaves the same state
///   openWorldHint   it talks to the internet (Nexus, LOOT's masterlist)
/// Hints, not guarantees: the action argument decides what one call does (concord_decide status reads, put writes).</summary>
internal static class McpAnnotations
{
    internal sealed record Hints(bool ReadOnly, bool Destructive, bool Idempotent, bool OpenWorld, string Title);

    private static Hints R(string title, bool openWorld = false) => new(true, false, true, openWorld, title);
    private static Hints W(string title, bool destructive = false, bool idempotent = false, bool openWorld = false) => new(false, destructive, idempotent, openWorld, title);

    internal static readonly Dictionary<string, Hints> ByTool = new(StringComparer.Ordinal)
    {
        // first steps: they write only the workspace's state and caches
        ["concord_init"] = W("Create or reopen a workspace", idempotent: true),
        ["concord_inventory"] = R("Virtual Data folder + fingerprints"),
        ["concord_deps"] = R("Dependency graph + health"),
        ["concord_extract"] = R("Per-mod catalogs", openWorld: true),
        ["concord_records"] = R("Quest / dialogue / script records (houseCARL)"),
        ["concord_status"] = R("Workspace summary"),
        ["concord_which"] = R("Which layer provides a path; conflicts"),
        ["concord_pex"] = R("Read compiled scripts"),
        ["concord_report"] = R("Early / in-game / configs / game INI reports"),
        ["concord_strings"] = R("Strings in a mod's DLLs"),
        ["concord_menus"] = R("Decompile SkyUI menus (houseCARL)"),
        ["concord_sheet"] = R("Settings sheets"),
        ["concord_hotkeys"] = R("Every key binding"),
        ["concord_keys"] = R("Key codes"),
        ["concord_profile"] = R("What each mod is"),
        ["concord_dossier"] = R("Mapping page for a mod"),
        ["concord_controls"] = R("Settings, rolls and actions from code"),
        ["concord_loot"] = R("LOOT masterlist findings", openWorld: true),
        ["concord_lost"] = R("Script settings a later plugin has emptied"),
        ["concord_lightid"] = R("IDs that do not fit a light master"),
        ["concord_hccheck"] = R("houseCARL check over the mod plugins"),
        ["concord_dlls"] = R("SKSE plugin load check"),
        ["concord_symptom"] = R("Likely causes of a symptom"),
        // both write only their own report into the workspace; "wontstart off", which unticks plugins, is no tool
        ["concord_wontstart"] = R("Why Skyrim does not start"),
        ["concord_takeout"] = R("What needs a mod, before it is turned off"),
        // links / undo with apply=true write a mod folder (asked first): not read-only
        ["concord_fixit"] = W("What to fix, with its page; the link patch", destructive: true),
        ["concord_audio"] = R("Sound files the game may not play"),
        ["concord_papyrus"] = R("Papyrus log triage"),
        ["concord_cosave"] = R("Read a save's SKSE co-save"),
        ["concord_nexus"] = R("Nexus facts per mod", openWorld: true),
        // local / pool / fomod read; search, wham, age and tracking (args) write new records of their own, and search and wham
        // may ask Nexus: not read-only, open world (concordquick2_1221). wham = the two Nexus lookups (concord_lookup)
        // refresh / undo with apply=true write the patches Concord made (asked first)
        ["concord_patches"] = W("Patches on this PC; search, age, tracking", destructive: true, openWorld: true),
        // asks Nexus (keyless) and saves a new answer file of its own (decisions\patch-search\wham); offline it only reads.
        // Read-only like concord_nexus, which also asks Nexus and keeps its answers: it changes nothing of the user's, and as a
        // write it would take concord_scan out of the groups Codex runs without asking (setup020's Codex note; rc020b)
        ["concord_lookup"] = R("Nexus lookups: an exact file name, a mod's dependents", openWorld: true),
        ["concord_setup"] = R("Preflight"),
        ["concord_jobs"] = R("Job scan"),
        ["concord_facts"] = R("Ranking facts"),
        ["concord_verify"] = R("Installed packages + last session's logs"),
        ["concord_refs"] = R("Who references a script, event, key, plugin or form"),
        ["concord_deadkeys"] = R("Settings keys nothing reads"),
        // the user's answers and decisions, rules, verdicts: Concord's own files, with backups
        ["concord_ignore"] = W("Workspace ignore list", idempotent: true),
        ["concord_ask"] = W("Questionnaire"),
        ["concord_decide"] = W("Settings decisions"),
        ["concord_rank"] = W("Job rankings"),
        ["concord_map"] = W("Feature maps"),
        ["concord_rules"] = W("Your rule changes", idempotent: true),
        ["concord_test"] = W("DevBench test plan and results"),
        ["concord_crashes"] = W("Crash groups and verdicts"),
        ["concord_skyrimnet"] = W("SkyrimNet audits and world verdicts"),
        ["concord_library"] = W("Reuse maps and decisions across lists"),
        ["concord_update"] = W("Update runs and baseline", openWorld: true),
        ["concord_settings"] = W("Find a setting; stage a change; change one with undo", destructive: true),
        ["concord_ledger"] = W("Change ledger (append-only)"),
        ["concord_bisect"] = R("Changes between a good and a bad session"),
        ["concord_hooks"] = R("Hook map of SKSE DLLs"),
        ["concord_session"] = R("One play session's report"),
        ["concord_logs_where"] = R("Where the log readers look"),
        ["concord_health"] = W("Health check summary", idempotent: true),
        ["concord_logging"] = W("Logging check; its fix writes Concord's own MO2 mod"),
        // saves clean writes a cleaned copy into staging (the save itself is only read): not read-only (Grok p181 4)
        ["concord_saves"] = W("Save health; clean writes a cleaned copy"),
        ["concord_updates"] = R("Nexus update plan", openWorld: true),
        ["concord_release"] = R("Release check: privacy, licences, zip, DLL = source"),
        ["concord_redo"] = W("Hand edits an update undoes: record, check, import, write again", destructive: true),
        ["concord_plugin"] = W("Plugin copy vs its update; the write half", destructive: true),
        ["concord_skyrimnet_budget"] = R("SkyrimNet prompt budget"),
        ["concord_papyrus_lint"] = R("Papyrus lint over the winning scripts"),
        ["concord_assets"] = R("Winning-asset budget"),
        ["concord_eslifier"] = R("Plugin slots, ESLifier picks and its after-check"),
        ["concord_navmesh"] = R("Navmesh bake stamps and patch status"),
        ["concord_clashes"] = R("Who overwrites a mod's records"),
        ["concord_place"] = R("What changed one place, and when"),
        ["concord_clashes_fix"] = W("Put a mod's lost values back in a patch", destructive: true),
        ["concord_deploy"] = R("Deploy list and MO2-write guard checks"),
        ["concord_mo2"] = W("Safe MO2 change window (lock, backup, ledger, rollback)", destructive: true),
        ["concord_upstream"] = W("Upstream findings tracker", openWorld: true),
        // its own per-user folder (%LOCALAPPDATA%\Concord\nexus-catalog), like tools.json: Concord's cache, nothing of yours
        ["concord_catalog"] = W("Nexus page catalogue", openWorld: true),
        // writes only the new evidence folder named by --out; never the catalogue, the instance or the game
        ["concord_author"] = W("Author reading"),
        // show / gaps / choices read the capture folder (gaps and show write only state\installs*.md); join appends to the
        // change ledger, import-ric writes a new record (concordquick2_1221)
        ["concord_installs"] = W("Installation history"),
        // these can write MO2's profile / mods folder or the running game
        ["concord_deliver"] = W("Build and install the delivery", destructive: true),
        // apply / undo write Concord's own recipe mod folder in MO2's mods (plan, list: preview and read)
        ["concord_recipe"] = W("SPID / KID / SkyPatcher recipe files", destructive: true),
        ["concord_bridge"] = W("SkyrimNet bridges", destructive: true),
        ["concord_chronicle"] = W("Chronicle catalogue and save compaction", destructive: true),
        ["concord_live"] = W("MCM menus in the running game", destructive: true),
        // perf on / off change the cores and priority of running programs (put back when the game exits); status reads
        ["concord_perf"] = W("Performance mode: fast cores for the game", destructive: true, idempotent: true),
    };

    /// <summary>The annotations object for tools/list; a tool not in the table gets the cautious answer (may write).</summary>
    internal static JsonObject For(string tool)
    {
        var h = ByTool.GetValueOrDefault(tool) ?? new Hints(false, false, false, false, tool);
        return new JsonObject
        {
            ["title"] = h.Title,
            ["readOnlyHint"] = h.ReadOnly,
            ["destructiveHint"] = h.Destructive,
            ["idempotentHint"] = h.Idempotent,
            ["openWorldHint"] = h.OpenWorld,
        };
    }
}
