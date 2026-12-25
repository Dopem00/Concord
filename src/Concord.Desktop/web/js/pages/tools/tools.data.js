// Generated from tools.json by gen_tools_json.py (do not edit by hand; edit tools.json's source and re-run).
window.Concord = window.Concord || {};
window.Concord.TOOLS_DATA = {
  "schema": "concord.desktop.tools/1",
  "source": "TOOLS.md, lane concordtools1220, 20 Dec 2026 (use codes: a = Concord starts it, b = reads its files, c = only named for the AI, d = only a setup check); pages and checks for every tool: lane toolscheck020, 22 Dec 2026 (page = the author's own download page, get = the name on its Get link, finder = the name concord tools set takes)",
  "order": [
    "window",
    "later",
    "ai",
    "checked"
  ],
  "badges": {
    "window": {
      "kind": "green",
      "label": "Works in the window",
      "intro": "Concord uses these itself, in this window."
    },
    "later": {
      "kind": "amber",
      "label": "Not in the window",
      "intro": "Concord uses these on the command line. The window has no page for them."
    },
    "ai": {
      "kind": "grey",
      "label": "AI only",
      "intro": "Only an AI app uses these. Concord names them to the AI, or the AI does the judging."
    },
    "checked": {
      "kind": "grey",
      "label": "Only checked",
      "intro": "Concord only checks that it is installed."
    }
  },
  "tools": [
    {
      "id": "housecarl",
      "name": "houseCARL (reading)",
      "where": "window",
      "setup": [
        "housecarl"
      ],
      "goes": "tools:houseCARL",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/181738",
      "get": "houseCARL",
      "finder": "housecarl",
      "what": "Reads every plugin's records and checks them",
      "why": "Concord starts houseCARL itself for the plugin check, your MCM menus and the Nexus facts.",
      "use": "a"
    },
    {
      "id": "housecarl_patches",
      "name": "houseCARL (making patches)",
      "where": "window",
      "setup": [
        "housecarl"
      ],
      "goes": "tools:houseCARL",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/181738",
      "get": "houseCARL",
      "what": "Patch plugins, record fixes, moving things",
      "why": "The Fix it page repairs broken links in your plugins with it, in a new patch. Its other patches are made through an AI app.",
      "use": "a"
    },
    {
      "id": "resaverpp",
      "name": "ReSaver++",
      "where": "window",
      "setup": [
        "resaver"
      ],
      "goes": "tools:ReSaver++",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/196293",
      "finder": "resaver",
      "what": "A save report and a cleaned copy",
      "why": "Concord runs it on a copy of your save. The Saves card.",
      "use": "a"
    },
    {
      "id": "loot",
      "name": "LOOT's list of known problems",
      "where": "window",
      "setup": [
        "loot"
      ],
      "goes": "own",
      "page": "https://loot.github.io/",
      "get": "LOOT",
      "what": "Known problems per plugin",
      "why": "Concord reads the list LOOT downloaded. LOOT never starts.",
      "use": "b"
    },
    {
      "id": "crash_logger",
      "name": "Crash Logger, Trainwreck",
      "where": "window",
      "setup": [
        "crash_logger"
      ],
      "goes": "mo2",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/59818",
      "get": "Crash Logger",
      "what": "Crash reports",
      "why": "Concord groups them and names known fixes first. The Crashes card.",
      "use": "b"
    },
    {
      "id": "freeze_recorders",
      "name": "BlackBox, The Watcher, SkyrimDiag, Lean Crash Helper NG",
      "where": "window",
      "setup": [
        "freeze_recorder"
      ],
      "goes": "mo2",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/201449",
      "get": "BlackBox",
      "what": "Freeze and hang reports",
      "why": "Read when present; shown with the crashes.",
      "use": "b"
    },
    {
      "id": "game_logs",
      "name": "Game logs (Papyrus log, SKSE log)",
      "where": "window",
      "setup": [],
      "goes": "part",
      "what": "Script errors, plugins that did not load",
      "why": "The SKSE plugins card reads SKSE's log. The full list of errors in the Papyrus log comes from the command line (concord papyrus) or from your AI app.",
      "use": "b"
    },
    {
      "id": "papyrus_compiler",
      "name": "Papyrus compiler",
      "where": "later",
      "setup": [
        "papyrus_compiler"
      ],
      "goes": "own",
      "page": "https://store.steampowered.com/app/1946180/",
      "get": "the Creation Kit",
      "what": "Builds script add-ons",
      "why": "Command line today. Choosing which add-ons to build is an AI step.",
      "use": "a"
    },
    {
      "id": "papyrus_pitfalls",
      "name": "Papyrus Pitfalls",
      "where": "later",
      "setup": [
        "pitfalls"
      ],
      "goes": "own",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/204994",
      "finder": "pitfalls",
      "what": "Checks scripts for known mistakes",
      "why": "Command line today (papyrus lint).",
      "use": "a"
    },
    {
      "id": "creation_kit",
      "name": "Creation Kit",
      "where": "checked",
      "setup": [
        "creation_kit"
      ],
      "goes": "own",
      "page": "https://store.steampowered.com/app/1946180/",
      "get": "the Creation Kit",
      "what": "The official editor",
      "why": "Concord only checks it is installed (it brings the compiler). Editor work stays by hand.",
      "use": "d"
    },
    {
      "id": "mcm_memory",
      "name": "MCM Memory, MCM Recorder",
      "where": "window",
      "setup": [
        "mcm_memory",
        "mcm_recorder"
      ],
      "goes": "mo2",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/189722",
      "get": "MCM Memory",
      "what": "Your menu settings, and putting chosen settings back",
      "why": "The All settings page shows the values MCM Memory saw last. The settings it can change, it changes with a preview and an undo.",
      "use": "b"
    },
    {
      "id": "companion",
      "name": "Concord Companion (in-game helper, with MCM Bridge)",
      "where": "later",
      "setup": [
        "live_menus"
      ],
      "goes": "mo2",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/204041",
      "get": "Concord Companion",
      "what": "Reads and sets menu options in the running game",
      "why": "Only for people who already have MCM Bridge: its Nexus page is hidden at the moment and its GitHub page has no download. Works from the command line (concord live); the window has no page of its own for it yet.",
      "use": "a"
    },
    {
      "id": "skyrimnet",
      "name": "SkyrimNet (its files)",
      "where": "window",
      "setup": [
        "skyrimnet"
      ],
      "goes": "mo2",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/198346",
      "what": "Prompts, actions, settings",
      "why": "The All settings page shows its settings and can change them, and the Hotkeys card shows its keys. The check of its prompts and actions runs from the command line. Shown only when SkyrimNet is in the profile.",
      "use": "b"
    },
    {
      "id": "nexus",
      "name": "Nexus (no account, no key)",
      "where": "window",
      "setup": [
        "nexus"
      ],
      "goes": "none",
      "page": "",
      "no_page": "Nexus is a website, nothing to download: Concord asks it with no account and no key (Settings, Internet lists what is sent)",
      "what": "Is your file current, what changed",
      "why": "The Updates card and the daily Nexus facts, behind the Internet switch.",
      "use": "a"
    },
    {
      "id": "git",
      "name": "git",
      "where": "later",
      "setup": [
        "git"
      ],
      "goes": "own",
      "page": "https://git-scm.com/downloads/win",
      "what": "Your name and e-mail for the release check",
      "why": "Part of the mod-author tools; command line only.",
      "use": "a"
    },
    {
      "id": "mo2",
      "name": "Mod Organizer 2",
      "where": "window",
      "setup": [
        "mo2"
      ],
      "goes": "own",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/6194",
      "get": "Mod Organizer 2",
      "what": "Your list, profiles and backups",
      "why": "Concord reads it. The Mods on or off and Fix it pages change your list there, each time with a preview and an undo.",
      "use": "b"
    },
    {
      "id": "mo2_agent_control",
      "name": "MO2 Agent Control",
      "where": "ai",
      "setup": [
        "mo2_agent_control"
      ],
      "goes": "mo2plugin",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/196723",
      "what": "Lets an AI tick and click in MO2",
      "why": "Without AI you simply use MO2 itself.",
      "use": "c"
    },
    {
      "id": "devbench",
      "name": "DevBench",
      "where": "window",
      "setup": [
        "devbench"
      ],
      "goes": "mo2",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/181326",
      "what": "Drives the running game for tests",
      "why": "Concord writes test plans, and the Run a test page runs one with a button. An AI app can run them too.",
      "use": "a"
    },
    {
      "id": "ffmpeg",
      "name": "ffmpeg",
      "where": "ai",
      "setup": [
        "ffmpeg"
      ],
      "goes": "tools:ffmpeg",
      "page": "https://ffmpeg.org/download.html",
      "finder": "ffmpeg",
      "what": "Frames from DevBench videos",
      "why": "Only DevBench tests use it.",
      "use": "d"
    },
    {
      "id": "skylink",
      "name": "SkyLink AI",
      "where": "ai",
      "setup": [
        "skylink"
      ],
      "goes": "mo2",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/175682",
      "what": "Live script stacks and save checks in the running game",
      "why": "Concord only names it to the AI.",
      "use": "c"
    },
    {
      "id": "settle",
      "name": "Concord's settle steps (naming each mod's features, drafting choices)",
      "where": "ai",
      "setup": [],
      "goes": "part",
      "what": "The settle-your-list work",
      "why": "The counting is code; naming and judging needs the AI.",
      "use": ""
    },
    {
      "id": "seven_zip",
      "name": "7-Zip",
      "where": "window",
      "setup": [
        "7z"
      ],
      "goes": "own",
      "page": "https://www.7-zip.org/download.html",
      "finder": "7z",
      "what": "Opens archives (zip, 7z, rar) to read what is inside",
      "why": "Patches you already have reads your downloads and the mods' installers with it, without unpacking or running anything.",
      "use": "a"
    },
    {
      "id": "concord_capture",
      "name": "Concord Capture",
      "where": "window",
      "setup": [
        "concord_capture"
      ],
      "goes": "mo2plugin",
      "page": "https://github.com/Dopem00/Concord/tree/main/companion-mo2",
      "what": "Records each install in Mod Organizer: which archive, its version, its Nexus page, your installer choices",
      "why": "The Installs card shows what it records. It is optional and not in this download. Its source is in Concord's companion-mo2 folder on GitHub (from SkySteward by Piranha91).",
      "use": "b"
    },
    {
      "id": "wham",
      "name": "WHAM nexus-api-tool",
      "where": "later",
      "setup": [
        "wham"
      ],
      "goes": "tools:WHAM nexus-api-tool",
      "page": "https://github.com/cecell/wham-nexus-api-tool/releases",
      "get": "WHAM",
      "finder": "wham",
      "what": "WHAM's own program for the two Nexus lookups Concord now does itself (an exact file name, the mods that need a mod)",
      "why": "Optional: Concord asks Nexus itself (method from WHAM by Cecell; Patch search, Ask Nexus). WHAM's program only compares answers on the command line (--use-wham-exe); like Concord, it never asks Nexus while Internet is Never.",
      "use": "a"
    },
    {
      "id": "ric",
      "name": "Remember Installation Choices (RIC)",
      "where": "later",
      "setup": [
        "ric"
      ],
      "goes": "mo2plugin",
      "page": "https://www.nexusmods.com/skyrimspecialedition/mods/140678",
      "get": "RIC",
      "what": "A Mod Organizer plugin that remembers the options you picked in each mod's installer",
      "why": "Concord can bring its saved choices into the installation history (concord installs import-ric, command line only for now).",
      "use": "b"
    }
  ]
};
