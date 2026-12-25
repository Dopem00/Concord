// Sample workspace for the fake adapter: every file shaped exactly as Concord writes it (Json.Options: snake_case, nulls
// left out), checked against the Concord source at a3155d5. Fields Concord does not write yet carry the name DESIGN
// section 5/6 gives them and are listed in NEEDS_FROM_CLI.md (marked "M-item" here).
// Mod names with problems are made up (a public screenshot must not blame real mods); known fixes are real entries.
// Paths use C:\Users\you only.
window.Concord = window.Concord || {};
(function (C) {
  const ROOT = "C:\\Users\\you\\AppData\\Local\\ModOrganizer\\Skyrim Special Edition\\Concord\\Main playthrough";
  const INSTANCE = "C:\\Users\\you\\AppData\\Local\\ModOrganizer\\Skyrim Special Edition";
  // the sample's "now": screenshots and tests show the same day whatever the clock says
  const NOW = "2026-12-20T09:40:00";

  const files = {
    // Workspace.cs WorkspaceConfig
    "workspace.json": { instance: INSTANCE, profile: "Main playthrough", created: "2026-12-12T18:04:11", concord_version: "0.1.1" },

    // Preflight.cs SetupReport (concord setup / init)
    "state\\setup.json": {
      taken: "2026-12-20T09:11:40", profile: "Main playthrough",
      checks: [
        { id: "mo2", group: "required", name: "Mod Organizer 2 instance + profile", status: "ok", detail: "2.5.2, profile Main playthrough", enables: "everything" },
        { id: "game", group: "required", name: "Skyrim SE / AE", status: "ok", detail: "1.6.1170", enables: "everything" },
        { id: "skse", group: "required", name: "SKSE64", status: "ok", detail: "2.2.6", enables: "SKSE plugin checks" },
        { id: "address_library", group: "required", name: "Address Library for SKSE Plugins", status: "ok", detail: "All in one", enables: "SKSE plugins" },
        { id: "housecarl", group: "required", name: "houseCARL", status: "ok", detail: "2.2.3, in Concord's tools folder", enables: "plugin check, records, MCM menus, Nexus facts" },
        { id: "resaver", group: "testing", name: "ReSaver++ (offline save tool)", status: "info", detail: "not found", enables: "cleaned copies of a save", fix: "Settings > Tools > ReSaver++" },
        { id: "crash_logger", group: "testing", name: "Crash Logger", status: "ok", detail: "logs in My Games\\Skyrim Special Edition\\SKSE", enables: "crash triage" },
        { id: "loot", group: "stages", name: "LOOT masterlist", status: "ok", detail: "masterlist of 2026-12-17", enables: "LOOT's notes without starting LOOT" },
        { id: "nexus", group: "stages", name: "Nexus facts", status: "ok", detail: "answers from 18 Dec", enables: "page status, removed files, requirements" }
      ],
      open_questions: []
    },

    // CrashLogs.cs CrashReport (concord crashes). known_fixes (M4), explain (M6) and recorders (M5) are M-items.
    "state\\crashes.json": {
      folder: "C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition\\SKSE",
      logs: 12, parsed: 12, unparsed: [], unparsed_explained: [],
      // log copies (0.2.1): the game sessions Concord kept the logs of
      kept_folder: ROOT + "\\logs", kept_sessions: 12, kept_bytes: 48234496,
      groups: [
        { number: 1, signature: "EXCEPTION_ACCESS_VIOLATION@SkyrimSE.exe+01B4D9F", exception: "EXCEPTION_ACCESS_VIOLATION",
          location: "SkyrimSE.exe+01B4D9F", where: "The game (path search)",
          files: ["crash-2026-12-19-21-04-55.log", "crash-2026-12-18-22-40-12.log", "crash-2026-12-16-20-05-31.log"],
          first: "2026-12-16T20:05:31", last: "2026-12-19T21:04:55", shortest_uptime: "00:18:02", longest_uptime: "01:42:10",
          dlls: [], plugins: ["Riverwood Expanded.esp", "Northern Roads Overhaul.esp"], object_types: ["TESObjectREFR", "TESObjectCELL"],
          reopened: false, counts: true, profiles: ["Main playthrough"], family: "pathing", family_label: "NPC pathing", explained: [],
          sessions_with: 3, sessions_kept: 12,
          known_fixes: [{ id: "door-path-null-cell", name: "Door Path Null Cell Fix", url: "https://www.nexusmods.com/skyrimspecialedition/mods/203747", own: true,
            line: "an NPC's path search through a teleport door whose other side has no loaded cell", source: "the fix's own page" }],
          explain: "An NPC tried to plan a walk through a door into a place the game had not loaded. The game reads an empty cell and stops." },
        { number: 2, signature: "EXCEPTION_ACCESS_VIOLATION@XAudio2_7.dll+0025181", exception: "EXCEPTION_ACCESS_VIOLATION",
          location: "XAudio2_7.dll+0025181", where: "Windows sound (XAudio2)",
          files: ["crash-2026-12-17-19-12-03.log", "crash-2026-12-14-23-58-40.log"],
          first: "2026-12-14T23:58:40", last: "2026-12-17T19:12:03", shortest_uptime: "00:51:17", longest_uptime: "02:03:44",
          dlls: [], plugins: ["Better Hearth Lighting.esp"], object_types: ["BSXAudio2GameSound"],
          reopened: false, counts: true, profiles: ["Main playthrough"], family: "sound", family_label: "Sound", explained: [],
          known_fixes: [
            { id: "cfc-audio-format", name: "Crash Fix Compendium", url: "https://www.nexusmods.com/skyrimspecialedition/mods/198155", own: false,
              line: "a sound file whose header or encoding XAudio2 cannot play crashes the audio thread", source: "its own write-ups" },
            { id: "cs-sound-header", name: "Chicken Soup", url: "https://www.nexusmods.com/skyrimspecialedition/mods/198862", own: false,
              line: "a sound file whose header says 0 channels or a block size of 0", source: "its page and its ini" }],
          explain: "A sound file in one of your mods is damaged or in a format the game cannot play. When it plays, the sound thread crashes." },
        { number: 3, signature: "EXCEPTION_ACCESS_VIOLATION@FrostArmourPack.dll+0003A2C", exception: "EXCEPTION_ACCESS_VIOLATION",
          location: "FrostArmourPack.dll+0003A2C", where: "An SKSE plugin: FrostArmourPack.dll (Frost Armour Pack)",
          files: ["crash-2026-12-20-08-41-19.log", "crash-2026-12-19-23-15-02.log", "crash-2026-12-19-18-02-56.log"],
          first: "2026-12-19T18:02:56", last: "2026-12-20T08:41:19", shortest_uptime: "00:00:41", longest_uptime: "00:03:12",
          dlls: ["FrostArmourPack.dll"], plugins: ["Frost Armour Pack.esp"], object_types: ["TESObjectARMO"],
          reopened: true, counts: true, profiles: ["Main playthrough"], family: "skse", family_label: "SKSE plugin", explained: [],
          verdict_at: "2026-12-18T20:02:00", after_note: 3, came_back_at: "2026-12-19T18:02:56",
          came_back_say: "came back 22 hours after your note of 2026-12-18 20:02; 3 crashes since",
          verdict: "fixed", verdict_note: "updated the mod", mod: "Frost Armour Pack", known_fixes: [],
          explain: "The crash happens inside this mod's own DLL, within the first minutes of play. You marked it fixed on 18 Dec, and it came back three times since." },
        { number: 4, signature: "EXCEPTION_ACCESS_VIOLATION@SkyrimSE.exe+0D2B1F0", exception: "EXCEPTION_ACCESS_VIOLATION",
          location: "SkyrimSE.exe+0D2B1F0", where: "The game (rendering)", files: ["crash-2026-12-12-17-30-08.log"],
          first: "2026-12-12T17:30:08", last: "2026-12-12T17:30:08", shortest_uptime: "01:10:55", longest_uptime: "01:10:55",
          dlls: ["d3d11.dll"], plugins: [], object_types: ["BSTriShape"],
          reopened: false, counts: false, profiles: ["Main playthrough"], family: "gpu", family_label: "GPU / driver",
          explained: ["Seen once, a week ago, in the graphics driver. One crash like this is usually not worth chasing. Watch whether it comes back."],
          known_fixes: [] },
        // the object by name and a known cause without a fix mod (0.2.2: near, shared, differs, known_causes)
        { number: 5, signature: "EXCEPTION_ACCESS_VIOLATION@SkyrimSE.exe+09DCF89", exception: "EXCEPTION_ACCESS_VIOLATION",
          location: "SkyrimSE.exe+09DCF89", where: "The game",
          files: ["crash-2026-12-10-19-40-49.log", "crash-2026-12-10-20-29-21.log", "crash-2026-12-11-18-48-17.log"],
          first: "2026-12-10T19:40:49", last: "2026-12-11T18:48:17", shortest_uptime: "00:14:20", longest_uptime: "00:24:08",
          dlls: [], plugins: ["Skyrim.esm"], object_types: ["TESObjectREFR", "BSFadeNode"],
          reopened: false, counts: false, profiles: ["Main playthrough"], explained: [], known_fixes: [],
          verdict: "open", verdict_note: "looking into it", verdict_at: "2026-12-10T20:04:00", after_note: 2, came_back_at: "2026-12-10T20:29:21",
          came_back_say: "came back 25 min after your note of 2026-12-10 20:04; 2 crashes since",
          near: [{ type: "TESObjectREFR", name: "MarkerX", mesh: "MarkerX.nif", reference: "FF00116B", made_while_playing: true, base: "00003B", base_plugin: "Skyrim.esm",
            base_name: "XMarker", inferred: true, cell: "The Bannered Mare", cell_id: "0001605E",
            say: "MarkerX (mesh MarkerX.nif), reference FF00116B (made while playing, so no plugin has it), base record XMarker 00003B in Skyrim.esm, in The Bannered Mare (cell 0001605E)" }],
          shared: ["mesh MarkerX.nif", "base record XMarker 00003B in Skyrim.esm", "The Bannered Mare (cell 0001605E)"],
          differs: ["the reference number (FF00119C, FF001178, FF00116B): made while playing, so it is a new number each time"],
          known_causes: [{ id: "marker-holder-count", title: "A marker whose holder count ran over", head: "known cause, check if you have both mods",
            say: "The game counts how many of its parts hold an object, and that count only goes up to 1023. If the game is entered with the console command coc from the main menu, Dynamic Candles NG 1.3 leaves one holder behind each time a marker moves, and Dynamic Footprints moves one marker at every step. After about a thousand steps the count runs over, and the game crashes on that marker.",
            do: "Did you start with coc from the main menu? Then load a save or start a new game instead. You do not need to turn off either mod. If it happened in normal play, please send the crash log to the author of Dynamic Candles NG: we have not seen that yet.",
            have: "Dynamic Candles NG: in your list; Dynamic Footprints: not in this list", source: "four crash logs of one list and a measurement in the running game",
            mods: [{ name: "Dynamic Candles NG", version: "1.3", url: "https://www.nexusmods.com/skyrimspecialedition/mods/197182", in: "Dynamic Candles NG" },
              { name: "Dynamic Footprints", version: "3.0", url: "https://www.nexusmods.com/skyrimspecialedition/mods/175254" }] }] }
      ],
      recorders: [{ tool: "BlackBox", kind: "freeze", at: "2026-12-19T22:02:10", note: "the game stopped responding for 41 s on a loading screen" }]
    },

    // SkseDlls.cs SkseDllReport (concord dlls). Verdict: ok | refused | helper | unknown. known_fixes per row is M8.
    "state\\skse-dlls.json": {
      taken: "2026-12-20T09:13:02", runtime: "1.6.1170", skse: "2.2.6", log_file: "skse64.log", log_time: "2026-12-20T08:40:55",
      dlls: [
        { mod: "Frost Armour Pack", file: "FrostArmourPack.dll", wins: true, api: "SKSEPlugin_Version", name: "FrostArmourPack", version: "2.1.0",
          linked: "2024-03-02", basis: "version data", verdict: "refused",
          why: "built for game 1.6.640 only; your game is 1.6.1170. SKSE refuses it, or it loads and writes to the wrong addresses.",
          log: "disabled, incompatible with current runtime version" },
        { mod: "Quiet Camp Followers", file: "QuietCamp.dll", wins: true, api: "SKSEPlugin_Version", name: "QuietCamp", version: "1.4.0",
          linked: "2025-08-11", basis: "version data", verdict: "refused", reason: "needs-address-library",
          why: "uses Address Library, and the database file for 1.6.1170 is missing",
          known_fixes: [{ id: "address-library", name: "Address Library for SKSE Plugins", url: "https://www.nexusmods.com/skyrimspecialedition/mods/32444", own: false,
            line: "install the 'All in one (all game versions)' file" }] },
        { mod: "Old Map Markers", file: "OldMapMarkers.dll", wins: true, api: "SKSEPlugin_Query", linked: "2021-01-14", basis: "SKSE log",
          verdict: "refused", why: "an SE-only (1.5.97) plugin; SKSE for AE does not load SKSEPlugin_Query plugins",
          log: "disabled, fatal error occurred while loading plugin" },
        { mod: "Lantern Helpers", file: "LanternUtil.dll", wins: true, api: "", linked: "2025-02-02", basis: "no SKSE exports", verdict: "helper",
          why: "not a plugin: a library some plugin uses" },
        { mod: "SkyUI", file: "SkyUI_HotFix.dll", wins: true, api: "SKSEPlugin_Version", name: "SkyUIHotFix", version: "1.0.2", linked: "2025-06-03",
          basis: "version data", verdict: "ok", why: "Address Library plugin; the database for 1.6.1170 is there", log: "loaded correctly" }
      ],
      ok_count: 211, // M8: the count of plugins that load fine (the sample lists only five rows)
      notes: ["214 SKSE plugins in this profile, 211 load on 1.6.1170 with SKSE 2.2.6."]
    },

    // M7: the save list with verdicts (today saves\list.md). Each save's own report follows (SaveHealth.cs).
    "state\\saves\\list.json": {
      taken: "2026-12-20T09:14:10",
      saves: [
        { save: "Save 212 - Aela  Whiterun  04.12.33", written: "2026-12-20T08:39:02", verdict: "RISKY", report: "state\\saves\\Save 212 - Aela  Whiterun  04.12.33.json" },
        { save: "Save 211 - Aela  Whiterun  03.50.10", written: "2026-12-19T23:12:40", verdict: "OK", report: "state\\saves\\Save 211 - Aela  Whiterun  03.50.10.json" },
        { save: "Save 210 - Aela  Riverwood  22.14.48", written: "2026-12-19T21:02:11", verdict: "OK" }
      ]
    },
    "state\\saves\\Save 212 - Aela  Whiterun  04.12.33.json": {
      save: "Save 212 - Aela  Whiterun  04.12.33", path: "C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition\\Saves\\Save 212 - Aela  Whiterun  04.12.33.ess",
      written: "2026-12-20T08:39:02", file_bytes: 31876096, form_version: 12, compression: 2, body_bytes: 30100000, papyrus_bytes: 9400000,
      change_forms: 48210, string_bytes: 1200000, counts: {}, string_ref_bytes: 4, array_elements: 81234, active_resynced: 0, tail_bytes: 0,
      long_strings: [], near_strings: [{ index: 1822, bytes: 3941, held_by: ["QCF_FollowerQuest"] }],
      instances_by_script: [], active_by_script: [{ name: "NRO_SignpostScript", count: 12 }], frames_by_function: [], queued_by_script: [],
      suspended_by_script: [{ name: "QCF_FollowerQuest", count: 41 }], deep_stacks: [], co_save_bytes: 812000, co_save_blocks: [],
      storage: { families: [], prefixes: [], chunk_bytes: { STRV: 18874368 }, biggest: [], errors: [], total_bytes: 18874368 },
      verdict: "RISKY", verdict_line: "one Papyrus string is 3,941 bytes long; at 4,096 the save will not load",
      fixes: ["Near the limit: one more step and the save will not load - Papyrus Long String Fix (https://www.nexusmods.com/skyrimspecialedition/mods/203904)"],
      seconds: 2.4
    },
    "state\\saves\\Save 211 - Aela  Whiterun  03.50.10.json": {
      save: "Save 211 - Aela  Whiterun  03.50.10", written: "2026-12-19T23:12:40", file_bytes: 31700000, long_strings: [], near_strings: [],
      suspended_by_script: [], active_by_script: [], verdict: "OK", verdict_line: "nothing near a limit", fixes: []
    },
    // CoSave.cs CoSaveReport
    "state\\cosave.json": {
      file: "Save 212 - Aela  Whiterun  04.12.33.skse", size: 812000, written: "2026-12-20T08:39:02", format_version: 4, skse_version: "2.2.6",
      runtime_version: "1.6.1170", plugins: [], saved_plugins: [], not_active_now: ["Old Map Markers.esp"], new_since_save: ["Frost Armour Pack.esp"], notes: []
    },

    // HcCheck.cs HcCheckReport (concord hccheck, through houseCARL): open is a class -> count map
    "state\\hccheck.json": {
      taken: "2026-12-20T09:21:44", house_carl: "2.2.3", scripts: true, plugins: 1031, total: 61, listed: 4,
      rows: [
        { plugin: "Riverwood Expanded.esp", mod: "Riverwood Expanded", open: { dangling: 3, unbound_object: 1 }, settled: 0, advisory: 2,
          groups: ["3x a door's link to a cell no plugin has", "1x QuestAlias property nothing fills"],
          findings: [{ family: "errors", class: "dangling", plugin: "Riverwood Expanded.esp", form_id: "0x0012F3A1", editor_id: "RWExpTavernDoor01", type: "REFR", target: "a door's link to a cell no plugin has" }] },
        { plugin: "Northern Roads Overhaul.esp", mod: "Northern Roads Overhaul", open: { dangling: 1 }, settled: 0, advisory: 0,
          groups: ["1x a base object from a plugin that is not loaded"],
          findings: [{ family: "errors", class: "dangling", plugin: "Northern Roads Overhaul.esp", editor_id: "NRO_SignpostRef12", type: "REFR", target: "a base object from a plugin that is not loaded" }] },
        { plugin: "Quiet Camp Followers.esp", mod: "Quiet Camp Followers", open: { unbound_object: 6 }, settled: 0, advisory: 0,
          groups: ["6x script properties nothing fills"],
          findings: [{ family: "scripts", class: "unbound_object", plugin: "Quiet Camp Followers.esp", editor_id: "QCF_FollowerQuest", type: "QUST", target: "6 script properties nothing fills" }] },
        { plugin: "Hearthfire Hands.esp", mod: "Hearthfire Hands", open: { face_mismatch: 2 }, settled: 0, advisory: 0,
          groups: ["2x the baked face and the record disagree"],
          findings: [{ family: "facegen", class: "face_mismatch", plugin: "Hearthfire Hands.esp", editor_id: "HHSteward", type: "NPC_", target: "the baked face and the record disagree (dark face in game)" }] }
      ],
      unreadable: [], notes: [], faces: true, seeds: 0
    },
    // LightId.cs LightIdReport (concord lightid): empty values are left out
    "state\\lightid.json": {
      format: "concord-lightid 1", taken: "2026-12-20T09:12:30", plugins: 1031, walked: 640, records: 3, on_real_object: 1, links: 0, look: 2, seconds: 0.8,
      rows: [
        { plugin: "Old Lanterns Patch.esp", mod: "Old Lanterns Patch", url: "https://www.nexusmods.com/skyrimspecialedition/mods/900004",
          cause: "Likely made for an older copy of Lanterns.esp, before it was flagged light.",
          todo: "Look for a newer version of this plugin. If there is none, report it to its author, or make a small repair patch in xEdit.",
          items: [
            { kind: "replaces", look: true, master: "Lanterns.esp", id: "012801:Lanterns.esp", game_id: "801", what: "placed object LanternPost in RiverwoodExterior", say: "It replaces a real object: placed object WoodFence in RiverwoodExterior." },
            { kind: "doubled", look: true, master: "Lanterns.esp", id: "012950:Lanterns.esp", game_id: "950", what: "placed object LanternHanging", say: "ID 950 is free in Lanterns.esp, so the game adds an extra copy. The object the patch meant to change stays as it was." },
            { kind: "nothing", look: false, master: "Lanterns.esp", id: "012960:Lanterns.esp", game_id: "960", what: "item list LanternParts", say: "ID 960 is free in Lanterns.esp. The change the patch meant does not happen." }
          ] }
      ],
      missing: [], errors: []
    },
    // LostSettings.cs LostReport (concord lost)
    "state\\lost.json": {
      format: "concord-lost 1", taken: "2026-12-20T09:14:10", plugins: 1031, records: 9120, seconds: 6.2,
      look: { emptied: 1, oldpatch: 1 }, quiet: { emptied: 1 },
      rows: [
        { kind: "emptied", look: true, what: "quest LanternQuest: the setting Keeper", say: "Lanterns.esp fills it with the person LanternKeeper. Old Lanterns Patch.esp loads later and leaves it empty. The script still uses it, so that part of the quest does nothing.", todo: "Look for a newer version of Old Lanterns Patch. If there is none, tell its author.", plugin: "Old Lanterns Patch.esp", mod: "Old Lanterns Patch", url: "https://www.nexusmods.com/skyrimspecialedition/mods/900004", other: "Lanterns.esp", other_mod: "Lanterns", record: "000D62:Lanterns.esp", script: "LanternQuestScript", more: [], meant: "unknown" },
        { kind: "oldpatch", look: true, what: "Old Lanterns Patch.esp is older than Lanterns.esp", say: "Lanterns.esp is newer and has details that the patch's copies lack.", todo: "Look for a version of the patch made for the Lanterns you have.", plugin: "Old Lanterns Patch.esp", mod: "Old Lanterns Patch", other: "Lanterns.esp", other_mod: "Lanterns", more: ["placed object LanternPost"] }
      ],
      not_checked: []
    },
    // DependencyGraph.cs Health (concord deps)
    "state\\health.json": { missing_masters: ["Old Map Markers - Patch.esp needs OldMapMarkers.esm (not active)"], unlinked_scripts: [], unreadable_files: [], orphan_events: [] },
    // Loot.cs LootReport (concord loot)
    "state\\loot.json": {
      masterlist: "skyrimse", masterlist_date: "2026-12-17", entries: 4210, plugins_checked: 1031, general: [],
      plugins: [
        { plugin: "Better Hearth Lighting.esp", mod: "Better Hearth Lighting", active: true, urls: [], itm: 14, udr: 0, nav: 0,
          findings: [{ kind: "say", text: "Requires the 'Interiors' patch if you also use Riverwood Expanded.", checked: true }] },
        { plugin: "Northern Roads Overhaul.esp", mod: "Northern Roads Overhaul", active: true, urls: [], itm: 0, udr: 2, nav: 0,
          findings: [{ kind: "warn", text: "Contains 2 deleted references. Clean with SSEEdit.", checked: true }] }
      ]
    },

    // UpdatePlan.cs UpdatePlanReport (concord updates plan; straight to api.nexusmods.com). rows[].latest is M10.
    "state\\updates-plan.json": {
      taken: "2026-12-20T09:30:12", enabled: 1248, linked: 1102, pages: 1067,
      verdicts: { CURRENT: 1012, OUTDATED: 2, "FILE-GONE": 1, "NO-FILEID": 146 },
      rows: [
        { folder: "Frost Armour Pack", mod_id: "900001", page: "Frost Armour Pack", installed: "2.1.0.0", have: "2.1.0", installed_files: ["Frost Armour Pack 2.1.0 [OLD_VERSION] #1"],
          latest: "2.2.0", successor: { file_id: 2, name: "Frost Armour Pack", version: "2.2.0", category: "MAIN", date: 1797000000 }, verdict: "OUTDATED", tier: "1", why: ["no redo step, no risk words", "SKSE DLL in the folder: check the new DLL loads on this runtime"],
          changelog: "2.2.0: Fixed a crash on equip for 1.6.1170. Rebuilt for the latest SKSE.", changelog_flags: ["dll"], has_dll: true, redo: [], newer_side_files: [] },
        { folder: "Northern Roads Overhaul", mod_id: "900002", page: "Northern Roads Overhaul", installed: "5.0.3", installed_files: ["Northern Roads Overhaul 5.0.3 [OLD_VERSION] #3"],
          latest: "5.1.0", successor: { file_id: 4, name: "Northern Roads Overhaul", version: "5.1.0", category: "MAIN", date: 1797000000 }, verdict: "OUTDATED", tier: "2", why: ["config redo: NRO.ini bShowMarkers=0"],
          changelog: "5.1.0: Cleaned 2 deleted references. New signpost textures.", changelog_flags: [], has_dll: false,
          redo: [{ source: "decisions\\redo.json", title: "NRO.ini bShowMarkers=0", text: "your hand edit of Northern Roads Overhaul\\NRO.ini (bShowMarkers=0) is lost by this update; redo it after", kind: "ini" }],
          newer_side_files: [] },
        { folder: "Old Map Markers", mod_id: "900003", page: "Old Map Markers", installed: "1.0", installed_files: [],
          verdict: "FILE-GONE", tier: "Q", why: ["installed file retired or gone and no successor by name: check by hand"], changelog: "", changelog_flags: [], has_dll: true, redo: [], newer_side_files: [] }
      ],
      sources: ["api.nexusmods.com"], notes: []
    },
    // NexusFacts (concord nexus / extract). offline and not_asked are M17.
    "state\\nexus.json": { taken: "2026-12-18T21:02:00", linked: 1102, mods: [], problems: [], offline: true, not_asked: 6 },

    // the reports the Full report buttons open
    "state\\crashes.md": "# Crashes\n(sample report)\n",
    // LoggingCheck.cs LoggingReport (concord logs check, 0.2.1)
    "state\\logging.json": {
      taken: "2026-12-20T09:13:05", my_games: "C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition", why: "the game's logs are here",
      papyrus_logging: true, ini_file: "C:\\Modding\\MO2\\profiles\\Default\\Skyrim.ini", papyrus_from: {}, level: "look",
      findings: [
        { id: "crash-logger", level: "ok", title: "Crash Logger is installed", say: "From the mod Crash Logger SSE AE VR." },
        { id: "skse-log", level: "ok", title: "SKSE's log is there", say: "Last written 2026-12-20 08:40." },
        { id: "papyrus-logging", level: "look", title: "Papyrus logging is on", say: "Papyrus logging writes every script error to a file while you play. That costs some speed and is only worth it while you hunt a script problem. bEnableTrace is on too, which cost more.", fix: "papyrus-off", do: "When the hunt is done, set the [Papyrus] lines to 0 in C:\\Modding\\MO2\\profiles\\Default\\Skyrim.ini with the game closed." }
      ]
    },
    "state\\skse-dlls.md": "# SKSE plugins\n(sample report)\n",
    "state\\hccheck.md": "# Plugin check\n(sample report)\n",
    "state\\lightid.md": "# IDs that do not fit a light plugin\n(sample report)\n",
    "state\\updates-plan.md": "# Updates\n(sample report)\n"
  };

  // what the read-only commands print on stdout (M2 status --json; the names are this lane's proposal, NEEDS_FROM_CLI)
  const calls = {
    "status --json": {
      profile: "Main playthrough", instance: INSTANCE, root: ROOT, concord_version: "0.1.1",
      mods: 1248, plugins: 1031, paths: 412806, archives: 188, runtime: "1.6.1170", skse: "2.2.6",
      steps: [
        { step: "inventory", at: "2026-12-20T09:12:00", stale: false }, { step: "deps", at: "2026-12-20T09:12:30", stale: false },
        { step: "extract", at: "2026-12-20T09:14:00", stale: false }, { step: "records", at: "2026-12-20T09:15:00", stale: false },
        { step: "hccheck", at: "2026-12-20T09:21:00", stale: false }, { step: "crashes", at: "2026-12-20T09:13:00", stale: true },
        { step: "saves", at: "2026-12-20T09:14:10", stale: true }
      ],
      next: ["crashes", "saves"], mo2_change: null, records_problem: null
    }
  };

  const settings = { show_commands: false, internet: "ask", mode: "solo", larger_text: false, reduce_motion: false, check_on_start: false, resaver: null, housecarl: null, workspace: { instance: INSTANCE, profile: "Main playthrough", root: ROOT }, picked_folders: [], ai_apps: [] };

  C.SAMPLE = { ROOT, INSTANCE, NOW, files, calls, settings };
})(window.Concord);
