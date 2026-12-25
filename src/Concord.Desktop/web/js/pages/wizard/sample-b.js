// Fake answers for web B's commands (the wizard, Settings, Your tools), for the fake adapter: `setup --json [--apps |
// --mode ai|solo]` (M22), `instances --json` (M1 + M20), `instances --check <path> --json` (M21), `connect ... --dry-run`
// and `connect <app> --print --json` (M23 slim), plus the adapter extras the host gives (pickFolder, pickTool, clearTool,
// useWorkspace, openToolsFolder). Shapes as NEEDS_FROM_CLI.md (web B section) names them. Made-up names and
// C:\Users\you paths only. Scenarios: normal, noai, missing, vortex, nothing, fresh (and web A's: empty, error, greyed).
window.Concord = window.Concord || {};
(function (C) {
  const clone = (x) => JSON.parse(JSON.stringify(x));
  const CONCORD = "C:\\Users\\you\\Tools\\Concord";
  const GLOBAL = "C:\\Users\\you\\AppData\\Local\\ModOrganizer\\Skyrim Special Edition";

  const APPS = [
    { id: "claude-code", name: "Claude Code", found: true, found_by: "claude on PATH, and its settings file C:\\Users\\you\\.claude.json", concord: false, housecarl: true, plugin: false, one_click: true },
    { id: "codex", name: "Codex", found: true, found_by: "its settings file C:\\Users\\you\\.codex\\config.toml, shared by the Codex command line, its editor add-on and the ChatGPT app", concord: false, housecarl: false, one_click: false },
    { id: "cursor", name: "Cursor", found: true, found_by: "C:\\Users\\you\\.cursor\\mcp.json", concord: false, one_click: false },
    { id: "claude-desktop", name: "Claude desktop app", found: false, looked_in: "C:\\Users\\you\\AppData\\Roaming\\Claude\\claude_desktop_config.json, and the Store build's C:\\Users\\you\\AppData\\Local\\Packages\\Claude_pzs8sxrjxfjjc\\LocalCache\\Roaming\\Claude\\claude_desktop_config.json", one_click: false },
    { id: "vscode", name: "VS Code", found: false, looked_in: "C:\\Users\\you\\.copilot\\mcp-config.json, then C:\\Users\\you\\AppData\\Roaming\\Code\\User\\mcp.json", one_click: false },
    { id: "windsurf", name: "Windsurf / Devin Desktop", found: false, looked_in: "C:\\Users\\you\\AppData\\Roaming\\devin\\mcp_config.json, then C:\\Users\\you\\.codeium\\windsurf\\mcp_config.json", one_click: false },
  ];

  // one row per checklist line; modes: the checklists that show it (setup --mode filters, the window filters again)
  const R = (o) => ({ modes: ["ai", "solo"], need: "suggested", ...o });
  const ROWS = [
    R({ id: "windows", need: "required", kind: "system", name: "Windows 10 or 11, 64-bit", status: "ok", detail: "Windows 11, 64-bit", adds: "Concord runs on it" }),
    R({ id: "dotnet", need: "required", kind: "system", name: ".NET 10 Runtime", status: "ok", detail: "10.0.1", adds: "Concord runs on it", fix: "Install the .NET 10 Runtime (x64) from Microsoft, then press Check again.", link: { url: "https://dotnet.microsoft.com/download/dotnet/10.0", label: "Get .NET 10" } }),
    R({ id: "mo2", need: "required", kind: "system", name: "Mod Organizer 2 and your profile", status: "ok", detail: "Main playthrough, 1,248 mods turned on", adds: "which mods and plugins you play with" }),
    R({ id: "game", need: "required", kind: "system", name: "Skyrim Special Edition / Anniversary Edition", status: "ok", detail: "SkyrimSE.exe 1.6.1170", adds: "every game-version check" }),
    R({ id: "skse", need: "required", kind: "system", name: "SKSE", status: "ok", detail: "skse64_1_6_1170.dll, loader 2.2.6", version: "2.2.6", adds: "the SKSE plugin check",
      fix: "Install the SKSE build for game version 1.6.1170 into the game folder, then press Check again.", link: { url: "https://skse.silverlock.org/", label: "SKSE's page" } }),
    // Window and AI app (both): one set per app (the window shows the apps ticked on the mode step)
    R({ id: "concord_server", app: "claude-code", part: "server", modes: ["ai"], need: "required", name: "Concord in Claude Code", status: "todo", detail: "Not added yet",
      adds: "Claude Code can run Concord's checks and read its notes when you ask it in plain words", fix: "Press Add to Claude Code. You see the exact change first; Remove undoes it.",
      action: { part: "server", label: "Add to Claude Code" } }),
    R({ id: "concord_plugin", app: "claude-code", part: "plugin", modes: ["ai"], name: "Concord's skills and helpers for Claude Code", status: "todo", detail: "Not added",
      adds: "step-by-step guides Claude follows for each kind of check, and three helpers for the long settle work", action: { part: "plugin", label: "Add the plugin" } }),
    R({ id: "housecarl_in_app", app: "claude-code", part: "housecarl", modes: ["ai"], name: "houseCARL in Claude Code", status: "ok", detail: "Already there",
      adds: "Claude can also use houseCARL directly: make patch plugins, fix records, look things up" }),
    R({ id: "concord_server", app: "codex", part: "server", modes: ["ai"], need: "required", name: "Concord in Codex", status: "todo", detail: "Not added yet: lines to copy into Codex's settings file",
      adds: "Codex can run Concord's checks and read its notes when you ask it in plain words", fix: "Press Show the lines, paste them at the end of Codex's config.toml, then press Check again." }),
    R({ id: "concord_server", app: "cursor", part: "server", modes: ["ai"], name: "Concord in Cursor", status: "todo", detail: "Lines to copy: Concord does not change Cursor's settings itself",
      adds: "Cursor can run Concord's checks too" }),
    // both modes, suggested
    R({ id: "address_library", kind: "mod", name: "Address Library for SKSE Plugins", status: "ok", detail: "All in one, turned on in MO2",
      adds: "most SKSE plugins need it; the SKSE plugins card names it first when one of yours does", link: { url: "https://www.nexusmods.com/skyrimspecialedition/mods/32444", label: "Get Address Library" } }),
    R({ id: "housecarl", kind: "standalone", tool: "housecarl", folder: "houseCARL", exe: "housecarl-mcp.exe", name: "houseCARL", status: "ok", where: "folder", version: "2.2.3", recommended: true,
      detail: "2.2.3, in Concord's tools folder: tools\\houseCARL\\server\\housecarl-mcp.exe",
      adds: "the plugin check: your plugins' records read and every plugin checked (broken references, missing masters, faces that turn dark in the game); your MCM menus' hotkeys; Nexus pages with very long file lists checked file by file",
      without: "Recommended, not required. Crashes, saves, SKSE plugins, logs, which mod wins, updates and the daily Nexus facts work; the plugin check and your MCM menus' hotkeys are off",
      link: { url: "https://www.nexusmods.com/skyrimspecialedition/mods/181738", label: "Get houseCARL" } }),
    R({ id: "resaver", kind: "standalone", tool: "resaverpp", folder: "ReSaver++", exe: "resaverpp-cli.exe", name: "ReSaver++", status: "missing", where: "none", detail: "Not found",
      adds: "a deeper report on your saves (on a copy), and cleaned copies", link: { url: "https://www.nexusmods.com/skyrimspecialedition/mods/196293", label: "Get ReSaver++" } }),
    R({ id: "loot", kind: "own", name: "LOOT's list of known problems", status: "ok", detail: "from 17 Dec (LOOT itself is never started)", adds: "LOOT's known problems per plugin: dirty edits, missing requirements, clashes" }),
    R({ id: "mo2_button", part: "button", name: "A Concord button in Mod Organizer", status: "missing", detail: "not added", adds: "Tools > Concord in Mod Organizer opens this window for the list you have open there" }),
    R({ id: "crash_logger", kind: "mod", name: "Crash Logger", status: "ok", detail: "9 crash logs, newest today 08:41", adds: "the Crashes card: what crashed, which mod is near it, the known fix" }),
    R({ id: "freeze_recorders", kind: "mod", name: "A freeze recorder (BlackBox, The Watcher, SkyrimDiag or Lean Crash Helper NG)", status: "missing", detail: "None found",
      adds: "freezes and hangs on the Crashes card, not only crashes", link: { url: "https://www.nexusmods.com/skyrimspecialedition/search/?gsearch=SkyrimDiag", label: "Find them on Nexus" } }),
    R({ id: "papyrus_compiler", kind: "own", name: "Papyrus compiler and script sources", status: "missing", detail: "No Papyrus Compiler folder in the game folder",
      adds: "building script add-ons (bridges, the Chronicle) from the command line; comes with the Creation Kit" }),
    R({ id: "papyrus_pitfalls", kind: "own", name: "Papyrus Pitfalls (script check)", status: "missing", detail: "Not found", adds: "a check of your mods' scripts for known mistakes" }),
    R({ id: "creation_kit", kind: "own", name: "Creation Kit", status: "missing", detail: "Not installed", adds: "only brings the Papyrus compiler; Concord never starts the Creation Kit itself" }),
    R({ id: "mcm_memory", kind: "mod", name: "MCM Memory, MCM Bridge and Concord Companion", status: "ok", detail: "MCM Memory turned on; Companion not turned on",
      adds: "your live menu settings, read while the game runs (Concord Companion is Concord's small in-game helper)" }),
    R({ id: "devbench", kind: "mod", modes: ["ai"], name: "DevBench", status: "ok", detail: "Installed, its server is on", adds: "your AI app can drive the running game for tests (console, screenshots, test runs)" }),
    R({ id: "ffmpeg", kind: "standalone", tool: "ffmpeg", folder: "ffmpeg", exe: "ffmpeg.exe", modes: ["ai"], name: "ffmpeg", status: "missing", where: "none", detail: "Not found",
      adds: "frames from DevBench test videos, for your AI app", link: { url: "https://ffmpeg.org/download.html", label: "Get ffmpeg" } }),
  ];
  const HC_TECH = "[missing] houseCARL: houseCARL not found. Download houseCARL from its Nexus page (https://www.nexusmods.com/skyrimspecialedition/mods/181738) and drop the zip on Concord's window, or point Concord at it with concord tools set housecarl <path>";

  const INSTANCES = [
    { path: GLOBAL, kind: "Global instance", title: "", profiles: ["Main playthrough", "Testing", "Vanilla+"], selected: "Main playthrough", game: "Skyrim Special Edition", found_by: ["global"], check: "ok" },
    { path: "D:\\Games\\Frostfall Odyssey", kind: "Wabbajack list", title: "Frostfall Odyssey", profiles: ["Frostfall Odyssey"], selected: "Frostfall Odyssey", game: "Skyrim Special Edition", found_by: ["wabbajack", "nxmhandler"], check: "ok" },
    { path: "D:\\Modding\\MO2 Portable", kind: "Portable MO2", title: "", profiles: ["Default", "Survival run"], selected: "Default", game: "Skyrim Special Edition", found_by: ["nxmhandler"], check: "ok" },
    { path: "D:\\Games\\Northern Lights Wabbajack", kind: "Wabbajack list", title: "Northern Lights", profiles: [], game: "Skyrim Special Edition", found_by: ["wabbajack"], check: "no-profiles" },
  ];
  // the folder check per path (M21); anything else is not-mo2
  const CHECKS = {
    "C:\\Users\\you\\Desktop\\Fallout MO2": { verdict: "other-game", game: "Fallout 4", profiles: ["Default"] },
    "D:\\Modding\\MO2 Portable\\mods": { verdict: "inside-mo2", use: "D:\\Modding\\MO2 Portable", profiles: ["Default", "Survival run"], selected: "Default" },
    "C:\\Users\\you\\AppData\\Roaming\\Vortex\\skyrimse\\mods": { verdict: "vortex" },
    "C:\\Program Files (x86)\\Steam\\steamapps\\common\\Skyrim Special Edition": { verdict: "game-folder", used_by: [GLOBAL] },
    "C:\\Users\\you\\Mod Organizer 2": { verdict: "global-exe" },
    "C:\\Users\\you\\Wabbajack": { verdict: "wabbajack-app" },
    "C:\\Users\\you\\Downloads": { verdict: "not-mo2" },
    "C:\\Users\\you\\Downloads\\readme.txt": { verdict: "not-a-folder" },
    "D:\\Games\\Old list": { verdict: "not-found" },
  };

  const ok = (o) => ({ exit_code: 0, stdout: JSON.stringify(o), stderr: "" });
  const fail = (line) => ({ exit_code: 1, stdout: "", stderr: "error: " + line });

  // the per-fake state web B's answers change (a connect, a picked tool, the workspace)
  function state(fake) {
    if (!fake._b) {
      const sc = fake.scenario;
      fake._b = { connected: {}, plugin: {}, tool: {}, fresh: sc === "fresh" };
      if (sc === "missing" || sc === "greyed") fake._b.tool.housecarl = "missing";
      // a folder picked earlier that now fails the check (shown greyed with its reason, DESIGN 4.1 Q8)
      if (!(fake.prefs.picked_folders || []).length) fake.prefs.picked_folders = ["C:\\Users\\you\\Desktop\\Fallout MO2"];
    }
    return fake._b;
  }
  // ai_apps[] as AiApps.cs writes it: found_by / looked_in are lists of places; Claude Code and Codex are one-click in the CLI
  function apps(fake) {
    const st = state(fake);
    return APPS.map((x) => ({ ...clone(x), found: fake.scenario === "noai" ? false : x.found, concord: !!st.connected[x.id], plugin: !!st.plugin[x.id],
      one_click: x.id === "claude-code" || x.id === "codex" }))
      .map((x) => x.found ? { ...x, found_by: [x.found_by], looked_in: [] } : { ...x, found_by: [], looked_in: [x.looked_in || x.found_by] });
  }
  // the sample rows in Checklist.cs's shape (ChecklistRow: section, link as text, found_in, action), so the pages' reading
  // of the real JSON is what the tests exercise
  const CLI_ID = { "claude-code|server": "concord_in_claude_code", "claude-code|plugin": "claude_code_plugin", "claude-code|housecarl": "housecarl_in_claude_code",
    "codex|server": "concord_in_codex", "cursor|server": "concord_in_cursor", freeze_recorders: "freeze_recorder", papyrus_pitfalls: "pitfalls" };
  const FOUND_IN = { folder: "Concord's tools folder", picked: "the path you set (concord tools set)" };
  function toCli(r) {
    const id = CLI_ID[r.app ? r.app + "|" + r.part : r.id] || r.id;
    const done = r.status === "ok";
    return { id, need: r.need, section: r.need === "required" ? "required" : r.app ? "ai_app" : "concord", modes: r.modes, name: r.name, status: r.status,
      detail: r.detail, adds: r.adds, app: r.app, fix: done ? null : r.kind === "mod" ? "a mod: install it through Mod Organizer" : r.fix || null,
      link: r.link ? r.link.url : null, without: r.without || null, get: r.get || null, zip_here: r.zip_here || null, runtime: r.runtime || null, update: r.update || null, action: r.tool && !done ? `tools set ${r.tool === "resaverpp" ? "resaver" : r.tool} <path>` : r.app ? `connect ${r.app} --part ${r.part}` : r.id === "mo2_button" ? "connect mo2 --part button" : null,
      found_in: done ? FOUND_IN[r.where] || null : null, part: r.part || null };
  }
  // ToolChecks.cs's rows (group "tools", toolscheck020): git, 7-Zip, WHAM, the MO2 plugins, SkyLink AI
  const MO2_PLUGINS = "C:\\Modding\\MO2\\plugins", NXM = "Mod Organizer found through Mod Organizer's Nexus link setting (nxmhandler.ini)";
  function toolChecks(st) {
    const c = (id, name, status, detail, fix) => ({ id, group: "tools", name, status, detail, enables: "", fix: status === "ok" ? null : fix || null });
    const set = "found in the path you set (concord tools set)";
    return [
      c("git", "git", "warn", "git.exe 2.47.1 at C:\\Program Files\\Git\\cmd\\git.exe, but not on PATH",
        "add its cmd folder to PATH (Git for Windows' installer offers it): the release check runs the git on PATH"),
      st.tool["7z"] ? c("7z", "7-Zip", "ok", `${st.tool["7z"]} (${set})`)
        : c("7z", "7-Zip", "info", "not found (Concord's tools folder, concord tools set 7z, PATH, 7-Zip's install folder)", "install 7-Zip from https://www.7-zip.org/download.html, or concord tools set 7z <path>"),
      st.tool.wham ? c("wham", "WHAM nexus-api-tool", "ok", `${st.tool.wham} (${set})`)
        : c("wham", "WHAM nexus-api-tool", "info", "not found (Concord's tools folder, concord tools set wham, CONCORD_WHAM, PATH)", "download WHAM nexus-api-tool from https://github.com/cecell/wham-nexus-api-tool/releases"),
      c("mo2_agent_control", "MO2 Agent Control", "ok", `${MO2_PLUGINS}\\ApocryphaAgentControl (${NXM})`),
      c("concord_capture", "Concord Capture", "info", `not in Mod Organizer's plugins folder (${MO2_PLUGINS}; ${NXM})`, `put its folder into ${MO2_PLUGINS}, then restart Mod Organizer`),
      c("ric", "Remember Installation Choices", "off", `${MO2_PLUGINS}\\remember_installation_choices, but Mod Organizer has it switched off (Settings > Plugins)`,
        "switch \"Remember Installation Choices\" on in Mod Organizer's Settings > Plugins"),
      c("skylink", "SkyLink AI", "ok", "enabled (SkyLink AI)"),
    ];
  }
  function setup(fake, mode, picked) {
    const st = state(fake), sc = fake.scenario, found = apps(fake).filter((x) => x.found);
    const want = picked && picked.length ? picked : found.filter((x) => x.one_click).map((x) => x.id);
    // one-click apps: only the ones picked; the others found: always a lines-to-copy row (Checklist.cs)
    const appRow = (r) => { const x = found.find((y) => y.id === r.app); return x && (x.one_click ? want.includes(x.id) : true); };
    const rows = clone(ROWS).filter((r) => !mode || r.modes.includes(mode)).filter((r) => !r.app || appRow(r));
    for (const r of rows) {
      if (r.app && r.part === "server" && st.connected[r.app]) Object.assign(r, { status: "ok", detail: "Added" });
      if (r.id === "mo2_button" && st.connected.mo2) Object.assign(r, { status: "ok", detail: `Tools > Concord in Mod Organizer (${MO2_PLUGINS}\\concord)` });
      if (r.app && r.part === "plugin" && st.plugin[r.app]) Object.assign(r, { status: "ok", detail: "Added" });
      if (r.id === "housecarl") {
        // the fixed list's entry (concord tools get), the .NET it needs, and ?zip=here: its zip lies in the tools folder
        const q = new URLSearchParams(location.search);
        r.get = clone(GET.housecarl);
        r.update = updateOf(fake);
        r.runtime = clone(NET[fake.net || q.get("net") || "own"]);
        if (q.get("zip") === "here" || fake.zipHere) r.zip_here = CONCORD + "\\tools\\houseCARL\\houseCARL 181738 2.2.3.zip";
        if (st.hcOff) Object.assign(r, { status: "off", where: "none", detail: "switched off by you; nothing was deleted", version: undefined, fix: null });
        else if (st.tool.housecarl === "missing") Object.assign(r, { status: "missing", where: "none", detail: "Not installed: Concord could not find housecarl-mcp.exe", tech: HC_TECH, version: undefined });
        else if (st.tool.housecarl) Object.assign(r, { status: "ok", where: "picked", detail: "2.2.3, set by you: " + st.tool.housecarl });
      }
      if (r.id === "resaver" && st.tool.resaverpp) Object.assign(r, { status: "ok", where: "picked", detail: "1.4.1, set by you: " + st.tool.resaverpp });
      if (r.id === "skse" && (sc === "missing" || sc === "greyed")) Object.assign(r, { status: "missing", detail: "No SKSE for game version 1.6.1170 in the game folder" });
    }
    const cli = rows.map(toCli), req = cli.filter((r) => r.need === "required");
    const hidden = mode === "solo" ? [["devbench", "DevBench"], ["ffmpeg", "ffmpeg"], ["skylink", "SkyLink AI"], ["mo2_agent_control", "MO2 Agent Control"]].map(([id, name]) => ({ id, name, why: "only an AI app uses it" })) : [];
    // counts and tools_root: asked of the CLI (NEEDS_FROM_CLI B2), not in Checklist.cs yet
    return { profile: "Main playthrough", mode, apps: mode === "ai" ? want : [], required_total: req.length, required_done: req.filter((r) => r.status === "ok" || r.status === "warn").length,
      rows: cli, hidden, ai_apps: apps(fake), concord: { exe: CONCORD + "\\concord.exe", version: "0.1.2" },
      checks: [{ id: "nexus", group: "stages", name: "Nexus facts", status: "ok", detail: "answers from 18 Dec", enables: "page status" }, { id: "skyrimnet", group: "stages", name: "SkyrimNet", status: "info", detail: "not in this profile", enables: "S8" }]
        .concat(toolChecks(st)),
      counts: { mods: 1248, plugins: 1031, nexus_ids: 1102 }, tools_root: CONCORD + "\\tools" };
  }

  const DRY = {
    "claude-code server": [`claude mcp add --scope user concord -- "${CONCORD}\\concord.exe" mcp`],
    "claude-code server undo": ["claude mcp remove --scope user concord"],
    "claude-code plugin": [`claude plugin marketplace add "${CONCORD}\\plugin"`, "claude plugin install concord@concord"],
    "claude-code plugin undo": ["claude plugin uninstall concord", "claude plugin marketplace remove concord"],
  };
  const PRINT = {
    codex: { app: "codex", file: "C:\\Users\\you\\.codex\\config.toml", part: null,
      lines: `[mcp_servers.concord]\ncommand = '${CONCORD}\\concord.exe'\nargs = ["mcp"]\nstartup_timeout_sec = 30\ntool_timeout_sec = 1260\ndefault_tools_approval_mode = "writes"`,
      restart: "then start a new Codex session: /mcp lists concord",
      undo: "delete the lines" },
    cursor: { app: "cursor", file: "C:\\Users\\you\\.cursor\\mcp.json", part: "mcpServers",
      lines: `"concord": {\n  "command": "${CONCORD.replace(/\\/g, "\\\\")}\\\\concord.exe",\n  "args": ["mcp"]\n}`, whole_file: '{ "mcpServers": { ...these lines... } }',
      restart: "Then restart Cursor.", undo: "delete those lines again." },
  };

  const GET = { housecarl: { version: "2.2.3", size: 18475968, from: "https://github.com/Avick3110/houseCARL/releases/download/v2.2.3/houseCARL-2.2.3.zip", to: CONCORD + "\\tools\\houseCARL" } };
  const NET_ROW = { name: ".NET Runtime 10 (x64)", tool: "houseCARL", page: "https://dotnet.microsoft.com/download/dotnet/10.0", pick: ".NET Runtime 10, Installers, x64" };
  const NET = { own: { ...NET_ROW, state: "own", version: "10.0.14", system: "10.0.2" }, alone: { ...NET_ROW, state: "own", version: "10.0.14", system: null },
    found: { ...NET_ROW, state: "found", version: "10.0.2", system: "10.0.2" }, missing: { ...NET_ROW, state: "missing", version: null, system: null } };

  // tools install ARCHIVE [--name N] --dry-run --json for a dropped zip: by its file name; and the last line of the install job
  const install = (state, name, path, more) => ({ format: "concord-tools-install/1", state, dry_run: true, message: "", name, label: { housecarl: "houseCARL", resaver: "ReSaver++" }[name] || null, expected: "housecarl-mcp.exe",
    archive: { path, bytes: 18475968, type: /\.7z$/i.test(path) ? "7z" : /\.zip$/i.test(path) ? "zip" : "folder", files: 304, unpacked_bytes: 44000000, zone_mark: true }, installed_exists: false,
    holds: { plugins: 0, skse_dlls: 0, meshes: 0, textures: 0, scripts: 0, programs: [] }, looks_like_mod: false, unsafe: [], fingerprint: { state: "skipped" }, notes: [], exit_code: 0, ...more });
  function archiveAnswer(args) {
    const path = args[2], name = /resaver/i.test(path) ? "resaver" : "housecarl", named = args.includes("--name") ? args[args.indexOf("--name") + 1] : null;
    if (/housecarl|resaver/i.test(path)) return install("check", name, path, { program: name === "resaver" ? "cli/resaverpp-cli.exe" : "houseCARL/housecarl/server/housecarl-mcp.exe", destination: CONCORD + "\\tools\\" + (name === "resaver" ? "ReSaver++" : "houseCARL") });
    return install("wrong", named, path, { message: "Not a program Concord runs", looks_like_mod: true, holds: { plugins: 1, skse_dlls: 1, meshes: 40, textures: 61, scripts: 0, programs: [] }, exit_code: 10 });
  }
  // tools newer / update / back: ?newer=1 (or fake.newer) = 2.2.4 is out; "yours" = a copy the person put there; "back" = 2.2.2 is kept
  const NEWER = { version: "2.2.4", size: 18500000, from: "https://github.com/Avick3110/houseCARL/releases/download/v2.2.4/houseCARL-2.2.4.zip", page: "https://github.com/Avick3110/houseCARL/releases/tag/v2.2.4", can: true, why: null };
  const updateOf = (fake) => {
    const k = fake.newer || new URLSearchParams(location.search).get("newer"), u = { version: "2.2.3", by_concord: k !== "yours", newer: null, before: null, before_is_newer: false, looked: "2026-12-20T07:30:00", line: null };
    if (k === "1" || k === "yours") Object.assign(u, { line: "houseCARL 2.2.4 is out. You have 2.2.3.", newer: k === "1" ? NEWER : { ...NEWER, can: false, why: "You put this copy there yourself, so Concord does not change it" } });
    if (k === "back") Object.assign(u, { version: "2.2.4", before: "2.2.3" });
    return u;
  };
  const changed = (args) => JSON.stringify({ format: "concord-tools-update/1", state: "done", dry_run: false, name: args[2], label: "houseCARL", notes: [], exit_code: 0,
    ...(args[1] === "back" ? { version_before: "2.2.4", version_after: "2.2.3", message: "houseCARL 2.2.3 is in use. Concord started it: it answered (houseCARL 2.2.3). 2.2.4 is kept, so you can go back" }
      : { version_before: "2.2.3", version_after: "2.2.4", message: "houseCARL 2.2.4 is in use. Concord started it: it answered (houseCARL 2.2.4). 2.2.3 is kept, so you can go back" }) });
  const installed = (args) => args[1] === "update" || args[1] === "back" ? changed(args) : JSON.stringify(install("done", args[1] === "get" ? args[2] : args[args.indexOf("--name") + 1], args[2], { dry_run: false, installed: true, start: { ok: true, line: "houseCARL 2.2.3 answered" },
    program_after: CONCORD + "\\tools\\houseCARL\\server\\housecarl-mcp.exe" }));

  function handles(args) {
    return (args[0] === "tools" && (args[1] === "get" || args[1] === "install" || args[1] === "newer" || args[1] === "--json")) || (args[0] === "setup" && args.includes("--json")) || args[0] === "instances" || args[0] === "connect";
  }
  function call(args, fake) {
    const sc = fake.scenario;
    const opt = (name) => { const i = args.indexOf(name); return i > 0 ? args[i + 1] : null; };
    if (args.join(" ") === "tools --json") return ok({ schema: "concord-tools/1", tools: setup(fake, "solo", []).rows.filter((r) => r.id === "housecarl")
      .map((r) => ({ name: "housecarl", label: "houseCARL", found: r.status === "ok" || r.status === "warn", off: r.status === "off" })) });
    if (args[0] === "tools" && args[1] === "newer") return ok({ format: "concord-tools-newer/1", state: "looked", message: updateOf(fake).line || "Concord looked: nothing newer is out", tools: [{ name: "housecarl", label: "houseCARL", update: updateOf(fake) }] });
    if (args[0] === "tools" && args[1] === "install") return ok(archiveAnswer(args));
    if (args[0] === "tools") return GET[args[2]] ? ok({ format: "concord-tools-install/1", state: "check", dry_run: true, name: args[2], installed_exists: state(fake).tool.housecarl !== "missing", get: GET[args[2]], exit_code: 0 })
      : fail(`tools get: ${args[2]} is not on Concord's list`);
    if (args[0] === "setup") {
      if (args.includes("--apps-only")) return ok({ ai_apps: apps(fake) });
      const d = setup(fake, opt("--mode") || "solo", (opt("--apps") || "").split(";").filter(Boolean));
      // exit 2 while a required row is left (ProgramSetupGui.cs: c.Blocked ? 2 : 0), the JSON printed all the same
      return { ...ok(d), exit_code: d.required_done < d.required_total ? 2 : 0 };
    }
    // FolderVerdict / FoundInstance as InstanceHints.cs and FolderCheck.cs write them
    const verdictOf = (p) => {
      const inst = INSTANCES.find((x) => x.path.toLowerCase() === p.toLowerCase());
      if (inst) return { path: p, verdict: inst.check, use: inst.path, game: inst.game, profiles: inst.profiles, used_by: [], message: "", selected: inst.selected || null, title: inst.title || null };
      return { path: p, verdict: "not-mo2", use: null, game: null, profiles: [], used_by: [], message: "", ...CHECKS[p] };
    };
    if (args[0] === "instances" && args.includes("--check")) return ok(verdictOf(args[args.indexOf("--check") + 1]));
    if (args[0] === "instances") {
      const row = (x) => ({ path: x.path, kind: x.kind, found_by: x.found_by, title: x.title || null, game: x.game, profiles: x.profiles, selected_profile: x.selected || null, check: verdictOf(x.path) });
      const picked = (opt("--picked") || "").split(";").filter(Boolean).map((p) => {
        const v = verdictOf(p);
        return { path: v.use || p, kind: "Picked folder", found_by: ["picked"], title: null, game: v.game, profiles: v.profiles, selected_profile: v.selected || null, check: v };
      });
      if (sc === "vortex") return ok({ instances: picked, skipped: { wabbajack_gone: 0, vortex_seen: true, unreadable: [] }, looked_in: [] });
      if (sc === "nothing") return ok({ instances: picked, skipped: { wabbajack_gone: 0, vortex_seen: false, unreadable: [] }, looked_in: [] });
      return ok({ instances: INSTANCES.map(row).concat(picked), skipped: { wabbajack_gone: 1, vortex_seen: true, unreadable: [] }, looked_in: [] });
    }
    // ConnectResult as Connect.cs writes it
    if (args[0] === "connect") {
      const undo = args.includes("--undo"), part = opt("--part") || "server";
      if (args.includes("--print")) {
        const p = PRINT[args[1]];
        if (!p) return fail(`connect ${args[1]} --print: no lines for this app`);
        const notes = p.whole_file ? [`paste the lines inside "${p.part}": { ... } in ${p.file}; if the file has no "${p.part}" part yet, the whole file is:\n${p.whole_file}`, `then restart ${p.app === "cursor" ? "Cursor" : p.app}; to undo, delete the lines`]
          : [p.restart, "to undo, " + p.undo];
        return ok({ app: args[1], part: "lines", action: "print", dry_run: false, state: "printed", message: "nothing was written", changes: [{ kind: "print", target: p.file, text: p.lines }], file: p.file, notes, exit: 0 });
      }
      const key = `${args[1]} ${part}${undo ? " undo" : ""}`;
      if (args[1] === "mo2" && args.includes("--dry-run")) return ok({ app: "mo2", part, action: undo ? "undo" : "add", dry_run: true, state: "dry-run", message: "", exit: 0, notes: [],
        changes: ["__init__.py", "button.py", "concord.png", "crashwatch.py", "launch.py", "concord_window.json"].map((f) => ({ kind: undo ? "delete" : "copy", target: `${MO2_PLUGINS}\\concord\\${f}`, text: "" })) });
      if (args.includes("--dry-run")) return DRY[key] ? ok({ app: args[1], part, action: undo ? "undo" : "add", dry_run: true, state: "dry-run", message: "", changes: DRY[key].map((t) => ({ kind: "run", target: "claude", text: t })), notes: [], exit: 0 })
        : fail(`connect ${args[1]}: no one-click part '${part}' in this release`);
    }
    return { exit_code: 1, stdout: "", stderr: `unknown command '${args[0]}' - 'concord help' lists them` };
  }

  // the host's extra requests, on a fake adapter instance (NEEDS_FROM_WEB_A.md item 3), and the page tests' drop
  function adapterExtras(fake) {
    if (fake._bExtras) return; // already added
    fake._bExtras = true;
    const st = state(fake), info = fake.info.bind(fake), run = fake.run.bind(fake);
    fake.info = async () => { const i = await info(); return st.fresh ? { ...i, workspace: null } : { ...i, workspace: i.workspace || st.workspace }; };
    fake.pickFolder = async (o) => o && /^settool:/.test(o.target || "") ? (fake.nextToolFolder === null ? null : toolDrop(o.target.slice(8), fake.nextToolFolder || "C:\\Modding\\Tools\\ReSaverPP")) : fake.nextPick !== undefined ? fake.nextPick : "D:\\Games\\Frostfall Odyssey";
    fake.pickTool = async (tool) => {
      // 7-Zip, WHAM, ffmpeg (Your tools' Set file..., toolscheck020)
      const OTHER = { "7z": "C:\\Users\\you\\Tools\\7-Zip\\7z.exe", wham: "C:\\Users\\you\\Tools\\WHAM\\nexus-api-tool.exe", ffmpeg: "C:\\Users\\you\\Tools\\ffmpeg\\bin\\ffmpeg.exe" };
      const path = OTHER[tool] || (tool === "housecarl" ? "C:\\Users\\you\\Downloads\\houseCARL\\server\\housecarl-mcp.exe" : "C:\\Users\\you\\Downloads\\ReSaver++\\resaverpp-cli.exe");
      if (tool === "housecarl") st.hcOff = false;
      st.tool[tool] = path; return { path };
    };
    fake.toolOff = async (tool, off) => { st.hcOff = !!off; return { ok: true }; };
    fake.clearTool = async (tool) => { st.tool[tool] = tool === "housecarl" ? "missing" : null; return { ok: true }; };
    fake.useWorkspace = async ({ instance, profile }) => { st.fresh = false; st.workspace = { instance, profile, root: `${instance}\\Concord\\${profile}` }; fake.emit("workspace", { instance, profile }); return { root: st.workspace.root }; };
    // Settings > Concord's data; ?own=blocked|refused|partly|busy|slow and ?known=1 (an old list at the start)
    const own = new URLSearchParams(location.search), OWN = own.get("own"), W = "D:\\Games\\MO2\\Concord\\Main", PC = "C:\\Users\\you\\AppData\\Local\\Concord";
    const old = { instance: "D:\\Games\\MO2", profile: "Main", at: "2026-12-20T09:30:00" };
    fake.owned = [];
    if (own.has("known")) { const was = fake.info; let told = false; fake.info = async () => { const i = await was(); if (told || !i.workspace) return i; told = true; return { ...i, known: old }; }; }
    fake.ownShow = async (o) => {
      fake.owned.push(["show", o]);
      if (OWN === "busy") throw { code: "busy", message: "a check is still running. Wait until it is done, or stop it, then try again" };
      if (OWN === "refused") return { scope: o.scope, goes: [], stays: [], blockers: [], refused: "Concord does not touch D:\\Games\\MO2\\Concord\\Main: it has no workspace.json, so nothing says that it is Concord's." };
      if (OWN === "slow" && o.scope === "fresh") return { scope: "fresh", profile: "Main", goes: [], stays: [{ path: W + "\\catalog", what: "what Concord read from your list", why: "its path is too long for the Recycle Bin" }], blockers: [] };
      if (OWN === "slow") await new Promise((r) => setTimeout(r, 3500));
      const go = (path, what, mb, files) => ({ path, what, bytes: Math.round(mb * 1048576), files }), stay = (path, what, why) => ({ path, what, why });
      const goes = [go(W + "\\catalog", "what Concord read from your list", 212.4, 38), go(W + "\\cache", "what Concord read from your list", 96, 12), go(W + "\\ledger", "the history of your list", 3.1, 41)];
      const stays = [stay("D:\\Games\\MO2\\mods\\Concord - Cleaned plugins", "a mod Concord made", "it is part of your list"), stay("D:\\Tools\\houseCARL", "houseCARL", "it is another program: remove it yourself if you do not want it")];
      goes.push(go(PC + "\\housecarl-binding.json", "what Concord noted about houseCARL's setup", 0.01, 1));
      if (o.scope === "fresh") stays.push(stay(PC + "\\tools.json", "the places of your tools", "a setting, not about this list")); else goes.push(go(PC + "\\tools.json", "the places of your tools", 0.01, 1));
      if (!o.keepUndo) goes.push(go(W + "\\backups", "copies of files from before a change, for Undo", 14.2, 9)); else stays.unshift(stay(W + "\\backups", "copies of files from before a change, for Undo", "you keep the undo list"));
      if (o.scope === "remove" || o.decisions) goes.push(go(W + "\\decisions", "your own answers and decisions", 0.1, 4)); else stays.unshift(stay(W + "\\decisions", "your own answers and decisions", "they are yours"));
      if (o.scope === "remove") goes.push(go(PC + "\\gui", "this window's settings and history", 0.2, 5), go(PC + "\\WebView2", "this window's browser files", 31.5, 210), go(PC + "\\connect.json", "which AI apps Concord was added to", 0.01, 1));
      return { scope: o.scope, workspace: W, profile: "Main", goes, stays, undoable: 3, keep_undo: o.keepUndo, decisions: o.decisions, bytes: goes.reduce((n, x) => n + x.bytes, 0), token: "T" + fake.owned.length,
        blockers: OWN === "blocked" ? [{ what: "Mod Organizer is open", close: "close it; if you opened Concord from there, open it from its own folder next time" }] : [] };
    };
    fake.ownDo = async (o) => {
      fake.owned.push(["do", o]);
      if (OWN === "partly") return { state: "partly", message: "Most of Concord's data is in the Recycle Bin. 1 thing is still there.", gone: [], left: [{ path: PC + "\\perf", what: "Performance mode's notes", why: "another program has it open" }] };
      if (OWN === "slow") return { state: "done", message: "Concord's data is in the Recycle Bin.", gone: [], left: [{ path: "C:\\Users\\you\\.claude.json", what: "Claude's entry for Concord", why: "it starts another Concord" }] };
      return { state: "done", message: o.scope === "fresh" ? "Concord forgot this list. The old notes are in the Recycle Bin." : "Concord's data is in the Recycle Bin.", gone: [], left: [] };
    };
    fake.ownClose = async () => { fake.owned.push(["close"]); return { closing: true }; };
    fake.openToolsFolder = async (tool) => { const path = CONCORD + "\\tools" + (tool ? "\\" + ({ housecarl: "houseCARL", resaverpp: "ReSaver++" }[tool] || tool) : ""); fake.opened.push(["tools", path]); return { path }; };
    // connect (not --dry-run / --print) is a write in the host's CommandPolicy; until the fake's isWrite knows it,
    // the fake hands out its token here (NEEDS_FROM_WEB_A.md item 10)
    const token = fake.token.bind(fake);
    fake.token = async (args) => args[0] === "connect" && !args.some((x) => x === "--dry-run" || x === "--print")
      ? (() => { const t = "fake-connect-" + Math.random().toString(36).slice(2); fake.tokens.set(t, args.join("\u0000")); return { token: t, argv: args }; })()
      : token(args);
    // a connect job changes what setup --json says once it ran
    fake.run = async (plan, opts) => {
      const r = await run(plan, opts);
      for (const s of plan.steps) if (s.args[0] === "connect") {
        const part = s.args[s.args.indexOf("--part") + 1], on = !s.args.includes("--undo");
        (part === "plugin" ? st.plugin : st.connected)[s.args[1]] = on;
      }
      return r;
    };
    // the game logs folder (logs.where / logs.pick / logs.reset); ?logs=default|detected|setting|old sets the start
    const logsStart = new URLSearchParams(location.search).get("logs") || "detected";
    st.logs = st.logs || { set: logsStart === "setting" ? "E:\\Games\\Logs\\Skyrim Special Edition" : null, old: logsStart === "old", none: logsStart === "default" };
    const DOCS = "C:\\Users\\you\\OneDrive\\Documents\\My Games\\Skyrim Special Edition";
    fake.logsWhere = async () => {
      if (st.logs.old) throw { code: "cli-too-old", message: "this concord.exe cannot change where it looks for the game's logs yet; update Concord's main files" };
      const set = st.logs.set, none = !set && st.logs.none;
      return { my_games: set || (none ? "C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition" : DOCS), source: set ? "setting" : none ? "default" : "detected", setting: set,
        why: set ? "the folder you set (concord tools set logs, or the window's Settings)" : none ? "no edition's folder in My Games, so the Special Edition's usual folder"
          : "the game's logs are here (Skyrim Special Edition: SKSE\\skse64.log, 2026-12-21 08:12)",
        notes: [], readers: [], editions: [], missing: none ? ["no SKSE log (SKSE\\skse64.log): the game has not started through SKSE from here, or it writes to another folder"] : [] };
    };
    fake.pickLogs = async () => {
      if (fake.nextLogsPick === null) return null;
      st.logs.set = fake.nextLogsPick || "D:\\Games\\My Games\\Skyrim Special Edition";
      return { target: "logs", how: "picked", path: st.logs.set, logs: await fake.logsWhere() };
    };
    fake.resetLogs = async () => { st.logs.set = null; return fake.logsWhere(); };
    // a tool dropped on a row or the tools panel (tooldrop020): the host's answer as BridgeHost.SetDroppedToolAsync gives
    // it. The sample knows: resaverpp-cli.exe / ReSaverPP.exe / a ReSaverPP folder, housecarl-mcp.exe, and D:\Tools\Both
    // (both tools: the page asks which); a zip, 7z or rar goes to the install dialog; a folder in Downloads is asked about
    // (copy it, or use it there); anything else is refused
    const KNOWN = { housecarl: ["houseCARL", "housecarl-mcp.exe"], resaver: ["ReSaver++", "resaverpp-cli.exe"] };
    const kept = {};
    const toolDrop = (which, path, use) => {
      const leaf = path.split("\\").pop().toLowerCase(), dir = /\.exe$/i.test(path) ? path.slice(0, path.lastIndexOf("\\")) : path;
      const hits = Object.keys(KNOWN).filter((k) => leaf === KNOWN[k][1] || (k === "resaver" && (leaf === "resaverpp.exe" || leaf === "resaverpp")) || (k === "housecarl" && leaf === "housecarl") || leaf === "both")
        .filter((k) => which === "any" || which === k);
      const reply = { target: "settool", how: "dropped", path, tool: which === "any" ? null : which };
      if (/\.(zip|7z|rar)$/i.test(path)) return Object.assign(reply, { archive: true });
      if (leaf === "housecarl-setup.exe") return Object.assign(reply, { refused: "This is houseCARL's setup program, which is only for AI apps. Drop the zip instead" });
      if (!hits.length) return Object.assign(reply, { refused: which === "any" ? `Concord found no program of a tool it runs in ${path} or in the folders right inside it`
        : `${path.split("\\").pop()} is not ${KNOWN[which][0]}'s ${KNOWN[which][1]}` });
      if (hits.length > 1) { const id = "k" + Math.random().toString(36).slice(2); kept[id] = path; return Object.assign(reply, { dropId: id, choose: hits.map((k) => ({ tool: k, label: KNOWN[k][0], exe: dir + "\\" + KNOWN[k][1] })) }); }
      const k = hits[0], exe = dir + "\\" + KNOWN[k][1];
      if (/\\Downloads\\/i.test(path) && !use) { const id = "k" + Math.random().toString(36).slice(2); kept[id] = path;
        return Object.assign(reply, { tool: k, label: KNOWN[k][0], exe, ask: true, folder: dir, recommend: true, can_copy: true, dropId: id }); }
      st.tool[k === "resaver" ? "resaverpp" : k] = exe;
      return Object.assign(reply, { tool: k, label: KNOWN[k][0], exe });
    };
    const routeDrop = fake.routeDrop.bind(fake);
    fake.routeDrop = async (dropId, target) => kept[dropId] && /^(settool|use):/.test(target) ? toolDrop(target.split(":")[1], kept[dropId], /^use:/.test(target)) : routeDrop(dropId, target);
    fake.simulateDrop = async (target, path) => {
      fake.emit("drag", { over: false });
      if (/^settool:/.test(target)) { fake.emit("drop", { target, path, tool: toolDrop(target.slice(8), path) }); return; }
      if (target === "logs") { st.logs.set = path; fake.emit("drop", { target, path, how: "dropped", logs: await fake.logsWhere() }); return; }
      const r = JSON.parse(call(["instances", "--check", path, "--json"], fake).stdout);
      fake.emit("drop", { target, verdict: r });
    };
  }

  C.SAMPLE_B = { handles, call, installed, adapterExtras, APPS, ROWS, INSTANCES, CHECKS };
})(window.Concord);
