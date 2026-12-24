// Sample data for the fake adapter (from disk only) for Maintenance (lane concord_desktop_wave2_ui), in the CLI's own
// shapes (snake_case): state\eslifier-slots.json (EslSlotsReport), state\eslifier-check.json (EslCheckReport),
// `darkface status --json` / `darkface plan --json` (DarkFaceReport / FacePlan), state\itm-check.json (itm status --json),
// `eslifier find` and `itm plan PLUGIN` as text, and the writes (darkface apply / undo, itm undo). Made-up mod names. The
// "empty" scenario has nothing checked yet (no face check: darkface status refuses); "nohc" has slots with room to spare,
// no ESLifier run and no cleaned copies.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const P = (name, mod, pick, why, extra) => Object.assign({ name, mod, esm: false, header_version: 1.71, masters: ["Skyrim.esm"], new_records: 12, max_new_id: 3329, new_npcs: 0,
    new_cell: false, new_worldspace: false, new_weather: false, cap: 4096, cap_why: "", pick, why, in_save: false, in_saves: [], dependents: [], dlls: [], warnings: [] }, extra || {});
  S.files["state\\eslifier-slots.json"] = {
    taken: "2026-12-22T09:10:00", profile: "Main playthrough", full: 241, light: 1312, full_limit: 254, light_limit: 4096, free_full: 13, free_light: 2784,
    pressure: "tight", flag_only: 18, needs_compacting: 6, not_eligible: 2, generators: 3, skyrim_net: false, save: "Save 212 - Lydia", saves: ["Save 212 - Lydia", "Save 208 - Riverwood"],
    plugins: [
      P("Lantern Glow Fix.esp", "Lantern Glow Fix", "flag-only", "12 new records, every number at most 0xFFF: the flag alone does it"),
      P("Better Hearth Lighting.esp", "Better Hearth Lighting", "flag-only", "40 new records, every number at most 0xFFF: the flag alone does it"),
      P("Frost Armour Pack.esp", "Frost Armour Pack", "needs-compacting", "212 new records, the highest 0x1A40: ESLifier renumbers them first",
        { in_save: true, in_saves: ["Save 212 - Lydia"], dependents: ["FrostArmourHub.esp"], warnings: ["Save 212 - Lydia uses it: renumbering breaks that save; do it before a new playthrough"] }),
      P("Riverwood Expanded.esp", "Riverwood Expanded", "not-eligible", "5,120 new records: more than the 4,096 a light plugin holds"),
    ],
    missing: [], notes: ["Read 2 saves; a plugin any of them uses is warned about."],
  };
  S.files["state\\eslifier-slots.md"] = "# Plugin slots and ESLifier picks\n";
  S.files["state\\eslifier-check.json"] = {
    taken: "2026-12-22T09:40:00", data_dir: "C:\\Users\\you\\Tools\\ESLifier\\ESLifier_Data", output_dir: "C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\ESLifier Output",
    output_mod: "ESLifier Output", output_enabled: true, flagged: ["Lantern Glow Fix.esp", "Better Hearth Lighting.esp"], compacted: ["Frost Armour Pack.esp"], output_files: 6,
    full_now: 238, light_now: 1315,
    rows: [
      { state: "ok", plugin: "Lantern Glow Fix.esp", line: "Lantern Glow Fix.esp is light in the output and wins" },
      { state: "missing", plugin: "FrostArmourHub.esp", line: "FrostArmourHub.esp lists Frost Armour Pack.esp as a master, but the output has no patched copy of it: run ESLifier's scan again" },
      { state: "warn", plugin: "Frost Armour Pack.esp", line: "Frost Armour Pack.esp's face files were renamed for 3 renumbered NPCs" },
    ],
    log_lines: [], ok: false,
  };

  // dark faces: three open cases (one an override copy fixes), one advisory
  const face = (path, mod) => ({ path, winner_mod: mod, loose: true, archive: null, mods: mod ? [mod] : [], words: mod ? mod + " (loose)" : "none" });
  S.darkface = {
    taken: "2026-12-22T08:55:00", source: "facegen store", complete: true, open: 3, notes: [],
    cases: [
      { form_id: "000801:Snowy Paths.esp", editor_id: "SP_Innkeeper", master: "Snowy Paths.esp", kind: "split_bake", advisory: false, live: false, record_winner: "Snowy Paths.esp",
        record_winner_mod: "Snowy Paths", mesh: face("meshes\\actors\\character\\facegendata\\facegeom\\snowy paths.esp\\00000801.nif", "Snowy Paths"),
        tint: face("textures\\actors\\character\\facegendata\\facetint\\snowy paths.esp\\00000801.dds", "Northern Faces"), winner_mismatch: true, changed: false,
        diagnosis: "the head mesh comes from Snowy Paths, the skin tint from Northern Faces", fix: "Copy Snowy Paths' tint into the override mod so both files come from one bake.",
        fix_kind: "override", copy_from: "Snowy Paths",
        copy: [{ rel: "textures\\actors\\character\\facegendata\\facetint\\snowy paths.esp\\00000801.dds", from_mod: "Snowy Paths", loose: true, source: "C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\Snowy Paths\\textures\\x.dds" }],
        name: "SP_Innkeeper [000801:Snowy Paths.esp]" },
      { form_id: "01328D:Skyrim.esm", editor_id: "Ysolda", master: "Skyrim.esm", kind: "stale_bake", advisory: false, live: false, record_winner: "Riverwood Expanded.esp",
        record_winner_mod: "Riverwood Expanded", mesh: face("meshes\\actors\\character\\facegendata\\facegeom\\skyrim.esm\\0001328d.nif", "Northern Faces"),
        tint: face("textures\\actors\\character\\facegendata\\facetint\\skyrim.esm\\0001328d.dds", "Northern Faces"), winner_mismatch: false, changed: false,
        diagnosis: "Riverwood Expanded.esp wins her record, but her face was baked for Northern Faces' version", fix: "Forward Northern Faces' face fields into Riverwood Expanded.esp, or re-bake her face in the Creation Kit (Ctrl+F4).",
        fix_kind: "forward-or-rebake", name: "Ysolda [01328D:Skyrim.esm]" },
      { form_id: "000883:Frost Armour Pack.esp", editor_id: "FAP_Smith", master: "Frost Armour Pack.esp", kind: "bake_absent", advisory: false, live: false, record_winner: "Frost Armour Pack.esp",
        record_winner_mod: "Frost Armour Pack", mesh: face("meshes\\actors\\character\\facegendata\\facegeom\\frost armour pack.esp\\00000883.nif", null),
        tint: face("textures\\actors\\character\\facegendata\\facetint\\frost armour pack.esp\\00000883.dds", null), winner_mismatch: false, changed: false,
        diagnosis: "no face files at all for this NPC", fix: "Install Frost Armour Pack's FaceGen download if it has one, or re-bake the face in the Creation Kit.",
        fix_kind: "rebake", name: "FAP_Smith [000883:Frost Armour Pack.esp]" },
      { form_id: "000900:Snowy Paths.esp", editor_id: "SP_Child", master: "Snowy Paths.esp", kind: "family_split", advisory: true, live: false, record_winner: "Snowy Paths.esp",
        record_winner_mod: "Snowy Paths", mesh: face("meshes\\x.nif", "Snowy Paths"), tint: face("textures\\x.dds", "Snowy Paths"), winner_mismatch: false, changed: false,
        diagnosis: "worth knowing only", fix: "Nothing to do unless this NPC shows a dark face in the game.", fix_kind: "none", name: "SP_Child [000900:Snowy Paths.esp]" },
    ],
  };
  const MODDIR = "C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\Concord - FaceGen Fixes";
  S.facePlan = {
    mod_name: "Concord - FaceGen Fixes", mod_dir: MODDIR, mod_exists: false, mod_enabled: false,
    items: [{ form_id: "000801:Snowy Paths.esp", editor_id: "SP_Innkeeper", rel: "textures\\actors\\character\\facegendata\\facetint\\snowy paths.esp\\00000801.dds", from_mod: "Snowy Paths",
      loose: true, source: "C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\Snowy Paths\\textures\\x.dds", action: "add" }],
    not_by_copy: ["Ysolda [01328D:Skyrim.esm]: forward Northern Faces' face fields into Riverwood Expanded.esp, or re-bake her face in the Creation Kit.",
      "FAP_Smith [000883:Frost Armour Pack.esp]: install Frost Armour Pack's FaceGen download, or re-bake the face."],
    left: [{ form_id: "01328D:Skyrim.esm", editor_id: "Ysolda", say: "Concord copies nothing: the head that shows now already fits the record in Riverwood Expanded.esp. Look at Ysolda in the game. If the face is fine, there is nothing to do. If it is dark: re-bake it for Riverwood Expanded.esp in the Creation Kit." }],
    key: "a1b2c3", to_write: 1,
  };
  S.calls.push({ match: (a) => a[0] === "darkface" && a[1] === "status", answer: (a, ad) => ad.scenario === "empty"
    ? { exit_code: 1, stdout: "", stderr: "error: no face check yet: run 'concord hccheck' first (it runs houseCARL's face check unless --no-faces or --errors-only)" }
    : { exit_code: 0, stderr: "", stdout: JSON.stringify(S.darkface, null, 2) } });
  S.calls.push({ match: (a) => a[0] === "darkface" && a[1] === "plan", answer: (a, ad) => {
    const p = JSON.parse(JSON.stringify(S.facePlan));
    // after an apply the pair is in place already
    if (Object.keys(ad.files).some((k) => k.startsWith("state\\darkface\\journal\\") && !ad.files[k].undone)) { p.items.forEach((i) => { i.action = "same"; }); p.to_write = 0; p.mod_exists = true; }
    return { exit_code: 0, stderr: "", stdout: JSON.stringify(p, null, 2) };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "darkface" && a[1] === "apply", apply: (a, f) => {
    f.files["state\\darkface\\journal\\20261222-094500-000.json"] = { stamp: "20261222-094500-000", mod_dir: MODDIR, created_dir: true, created_meta: true,
      files: [{ rel: S.facePlan.items[0].rel, hash: "ab12", backup: null, from_mod: "Snowy Paths" }], undone: false };
    return { exit_code: 0, stdout: ["wrote 1 face file(s) into " + MODDIR, "ledger entry 4d2a6b8c0e13; undo: concord darkface undo"] };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "darkface" && a[1] === "undo", apply: (a, f) => {
    Object.keys(f.files).filter((k) => k.startsWith("state\\darkface\\journal\\")).forEach((k) => { f.files[k].undone = true; });
    return { exit_code: 0, stdout: ["took back 1 face file", "undid the apply of 20261222-094500-000", "ledger entry 7e5c3a1f9d24"] };
  } });

  // ITM: one cleaned copy in place, one stale (its original was updated since)
  const M = (plugin, mod, made, removed) => ({ plugin, original_mod: mod, original_path: `C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\${mod}\\${plugin}`, original_sha256: "9f00",
    cleaned_sha256: "1a00", made, tool: "SSEEdit.exe", removed, undeleted: 1, removed_records: [], undeleted_records: [] });
  S.files["state\\itm-check.json"] = {
    taken: "2026-12-22T09:20:00", note: "ITMs are often harmless: your choice",
    copies: [
      { plugin: "Snowy Paths.esp", mod_folder: "Concord - Cleaned Snowy Paths.esp", enabled: true, flags: [], ok: true, state: "ok",
        lines: ["ok: the cleaned Snowy Paths.esp wins, and the original in 'Snowy Paths' is unchanged since 2026-12-20T10:00:00"], manifest: M("Snowy Paths.esp", "Snowy Paths", "2026-12-20T10:00:00", 14) },
      { plugin: "Lantern Patch.esp", mod_folder: "Concord - Cleaned Lantern Patch.esp", enabled: true, flags: ["STALE"], ok: false, state: "STALE",
        lines: ["STALE: the original Lantern Patch.esp in 'Lantern Patch' changed since the cleaned copy was made (2026-12-18T21:00:00) - the cleaned copy still holds the OLD version and hides the update. Run 'concord itm plan Lantern Patch.esp' and apply again, or undo it"],
        manifest: M("Lantern Patch.esp", "Lantern Patch", "2026-12-18T21:00:00", 3) },
    ],
  };
  S.files["state\\itm-check.md"] = "# ITM cleaned copies\n";
  S.calls.push({ match: (a) => a[0] === "itm" && a[1] === "plan", answer: (a) => ({ exit_code: 0, stderr: "",
    stdout: `ITM preview of ${a[2]} (a scratch copy; nothing in the list changes)\n  original: Snowy Paths (C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\Snowy Paths\\${a[2]})\n  14 ITM records would be removed, 1 deleted reference restored (disabled)\n    000D62 LVLI SP_LootSnowberries\n    000D63 LVLI SP_LootFrostMirriam\nITMs are often harmless: your choice.\n` }) });
  S.writes.push({ write: true, match: (a) => a[0] === "itm" && a[1] === "undo", apply: (a, f) => {
    const r = f.files["state\\itm-check.json"];
    if (r) r.copies = r.copies.filter((c) => c.plugin !== a[2]);
    return { exit_code: 0, stdout: [`took the cleaned copy of ${a[2]} away`, "ledger entry 2b4d6f8a0c35"] };
  } });
  // lane w021-winwrite: the clean itself (itm apply PLUGIN, a write) adds the cleaned copy; "nohc" has no xEdit
  S.writes.push({ write: true, match: (a) => a[0] === "itm" && a[1] === "apply", apply: (a, f) => {
    if (f.scenario === "nohc") return { exit_code: 1, stdout: ["error: xEdit (SSEEdit.exe) was not found - give --xedit PATH, set CONCORD_XEDIT, or add SSEEdit to MO2's programs. Nothing was written."] };
    const r = f.files["state\\itm-check.json"] || (f.files["state\\itm-check.json"] = { taken: "2026-12-22T09:20:00", note: "ITMs are often harmless: your choice", copies: [] });
    r.copies = r.copies.filter((c) => c.plugin !== a[2]).concat([{ plugin: a[2], mod_folder: `Concord - Cleaned ${a[2]}`, enabled: false, flags: ["NOT ENABLED"], ok: false, state: "NOT ENABLED",
      lines: [`NOT ENABLED: turn 'Concord - Cleaned ${a[2]}' on in MO2`], manifest: M(a[2], "Snowy Paths", "2026-12-22T12:00:00", 14) }]);
    return { exit_code: 0, stdout: [`14 ITM records removed from a copy of ${a[2]}`, `wrote the cleaned copy into the new mod folder 'Concord - Cleaned ${a[2]}'`, `ledger entry 6c8e0a2b4d46; undo: concord itm undo "${a[2]}"`] };
  } });
  // the ESLifier hand-off: eslifier open --launch starts ESLifier (a write: it starts a program)
  S.writes.push({ write: true, match: (a) => a[0] === "eslifier" && a[1] === "open", apply: () => ({ exit_code: 0,
    stdout: ["ESLifier: C:\\Users\\you\\Tools\\ESLifier\\ESLifier.exe (MO2's programs)", "In ESLifier: 1. Scan. 2. Tick the plugins Concord listed.", "ESLifier started."] }) });
  // eslifier find: the plain text, or with --json one object (EslifierFinder.ToJson's shape). Scenario "oldexe" (a
  // concord.exe before 0.2.1) answers --json with the plain text, so the page shows the text as it came
  const FIND_JSON = { found: true, exe: "C:\\Users\\you\\Tools\\ESLifier\\ESLifier.exe", where: "MO2's programs", data_dir: "C:\\Users\\you\\Tools\\ESLifier\\ESLifier_Data",
    output_dir: "C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\ESLifier Output", output_mod: "ESLifier Output", through_mo2_executable: true,
    checks: [{ ok: true, line: "its output folder is set" }, { ok: false, line: "it scans another MO2 profile: pick the one you use" }], notes: [] };
  const NOT_FOUND = { found: false, exe: null, where: null, data_dir: null, output_dir: null, output_mod: null, through_mo2_executable: false, checks: [], notes: ["tell Concord where it is: concord tools set eslifier <path>"] };
  S.calls.push({ match: (a) => a[0] === "eslifier" && a[1] === "find", answer: (a, ad) => a.includes("--json") && ad.scenario !== "oldexe"
    ? { exit_code: ad.scenario === "empty" ? 2 : 0, stderr: "", stdout: JSON.stringify(ad.scenario === "empty" ? NOT_FOUND : FIND_JSON) + "\n" }
    : ad.scenario === "empty"
    ? { exit_code: 2, stderr: "", stdout: "ESLifier: not found\n  note: tell Concord where it is: concord tools set eslifier <path>" }
    : { exit_code: 0, stderr: "", stdout: "ESLifier: C:\\Users\\you\\Tools\\ESLifier\\ESLifier.exe (MO2's programs)\n  ok   its output folder is set\n  ok   it scans the MO2 profile you use" } });
  // the reads the page's Check buttons run (each writes only its own report). eslifier slots / check --json answer with a
  // report newer than the state file (a count just made: 239 full plugins; the check now finds nothing missing);
  // "oldexe" answers with plain text only
  const SLOTS_NOW = (f) => Object.assign({}, f["state\\eslifier-slots.json"] || {}, { taken: "2026-12-22T11:05:00", full: 239, free_full: 15 });
  const CHECK_NOW = (f) => Object.assign({}, f["state\\eslifier-check.json"] || {}, { taken: "2026-12-22T11:06:00", rows: [{ state: "ok", plugin: "FrostArmourHub.esp", line: "FrostArmourHub.esp: patched copy in the output" }] });
  S.writes.push({ write: false, match: (a) => a[0] === "eslifier" && ["slots", "check"].includes(a[1]), apply: (a, ad) => !a.includes("--json") || ad.scenario === "oldexe"
    ? { exit_code: 0, stdout: [a[1] === "slots" ? "Plugin slots: 239 of 254 full" : "ESLifier output: nothing missing"] }
    : { exit_code: 0, stdout: [JSON.stringify(a[1] === "slots" ? SLOTS_NOW(ad.files) : CHECK_NOW(ad.files))] } });
  S.writes.push({ write: false, match: (a) => (a[0] === "itm" && a[1] === "status") || a[0] === "hccheck", apply: () => ({ exit_code: 0, stdout: [] }) });

  // xEdit Checks (lane concord_xfix_ui): `xfix PORT [--plan] --json` (XfixJsonAnswer's shape; udr adds UdrCheck.ToJson's
  // keys), all reads run as tracked jobs. Scenario "empty" finds nothing anywhere; "oldexe" answers with plain text only
  const XF = "C:\\Users\\you\\Games\\Frostfall Odyssey\\Concord\\Main playthrough\\xfix";
  const XFIX = {
    assets: { port: "missing-assets", title: "Missing Assets", summary: "Missing Assets: 48,210 records, 9,812 meshes; 2 BROKEN, 1 UNUSED",
      counts: { records: 48210, meshes: 9812, broken: 2, unused: 1 }, findings: 3,
      items: ["BROKEN: Mesh meshes\\frost\\helmet01.nif (FAP_Helmet [ARMA] in Frost Armour Pack.esp)",
        "BROKEN: Texture (inside mesh) textures\\snowy\\path_n.dds (SP_Path01 [STAT] in Snowy Paths.esp)",
        "UNUSED: FaceGen face tint textures\\actors\\character\\facegendata\\facetint\\snowy paths.esp\\00000901.dds (SP_Guard [NPC_] in Snowy Paths.esp)"], more: 0 },
    stacked: { port: "stacked-duplicates", title: "Stacked Duplicates", summary: "Stacked Duplicates: 120,400 objects in 3,210 cells; 4 stacks, 1 left alone, 3 to disable",
      counts: { objects: 120400, cells: 3210, stacks: 4, leftAlone: 1, toDisable: 3 }, findings: 4,
      items: ["RiverwoodExterior: Barrel01 000D10 stacked on 000D0F (Riverwood Expanded.esp) -> disable", "RiverwoodExterior: Crate02 000D12 stacked on 000D11 (Riverwood Expanded.esp) -> disable",
        "WhiterunMarket: Basket01 000E01 stacked on 000E00 (Snowy Paths.esp) -> disable", "BleakFallsBarrow01: Urn01 000F01 stacked on 000F00 (Skyrim.esm) -> left alone: a base-game record"], more: 0,
      patch: "Concord - Stacked Duplicates Patch.esp", edits: 3 },
    keywords: { port: "invalid-keywords", title: "Invalid Keywords", summary: "Clean Invalid Keywords: 81,200 entries on 22,400 records; 5 bad on 2 records",
      counts: { entries: 81200, recordsChecked: 22400, bad: 5, records: 2 }, findings: 5,
      items: ["ARMO FAP_Cuirass (Frost Armour Pack.esp): removed keyword #2 00000000 (blank)", "ARMO FAP_Cuirass (Frost Armour Pack.esp): removed keyword #4 0A0123 (not found)",
        "WEAP SP_Axe (Snowy Paths.esp): removed keyword #1 01328D (not a keyword: NPC_)"], more: 2,
      patch: "Concord - Clean Invalid Keywords Patch.esp", edits: 5 },
    gear: { port: "npc-gear-duplicates", title: "NPC Gear Duplicates", summary: "NPC Gear Duplicates: 6,020 NPCs (410 template-skipped), 880 outfits, 1,320 lists; 6 removed, 2 worn counts, 1 ammo stacks in 7 records",
      counts: { npcs: 6020, templateSkipped: 410, outfits: 880, lists: 1320, removed: 6, wornCounts: 2, ammo: 1, records: 7 }, findings: 9,
      items: ["NPC_ SP_Innkeeper (Snowy Paths.esp): remove FAP_Helmet (a second helmet in slot 31)", "OTFT FAP_SmithOutfit (Frost Armour Pack.esp): remove FAP_Boots (two boots)"], more: 7,
      patch: "Concord - NPC Gear Duplicates Patch.esp", edits: 9 },
    zrange: { port: "z-range", title: "Z-Range", summary: "Z-Range: 120,400 objects, 18,200 navmeshes; 1 objects and 0 navmeshes outside +-30,000, 0 deleted navmeshes win",
      counts: { objects: 120400, navmeshes: 18200, objectsOutside: 1, navmeshesOutside: 0, deletedNavmeshes: 0 }, findings: 1,
      items: ["REFR 000A11 in RiverwoodExterior (Riverwood Expanded.esp): z -31,250 -> move to -30,000"], more: 0, patch: "Concord - Z-Range Patch.esp", edits: 1 },
    udr: { port: "udr", title: "Deleted references (UDR)", summary: "2 deleted refs (UDRs) across 1 plugins; 0 deleted NAVMs flagged for Navmesh Doctor",
      counts: { refsChecked: 120400, navmeshesChecked: 18200, udrs: 2, deletedNavmeshes: 0, plugins: 1 }, findings: 2, udrs: 2, deletedNavmeshes: 0,
      items: ["REFR 000B20:Skyrim.esm in WhiterunMarket: deleted by Old Cleaner.esp, restored from Skyrim.esm -> undelete; Initially Disabled; move z to -30000",
        "ACHR 000B21:Skyrim.esm in WhiterunMarket: deleted by Old Cleaner.esp, restored from Skyrim.esm -> undelete; Initially Disabled; move z to -30000"], more: 0,
      patch: "Concord - UDR Override Patch.esp", edits: 2 },
  };
  const xfixAnswer = (a, ad) => {
    const key = a[1], plan = a.includes("--plan"), x = clone(XFIX[key]);
    // nothing found: the finding counts drop to 0, what was read stays
    if (ad.scenario === "empty") {
      Object.assign(x, { findings: 0, items: [], more: 0, edits: 0 });
      ["broken", "unused", "stacks", "leftAlone", "toDisable", "bad", "removed", "wornCounts", "ammo", "objectsOutside", "navmeshesOutside", "deletedNavmeshes", "udrs", "plugins"]
        .forEach((k) => { if (k in x.counts) x.counts[k] = 0; });
      if (key === "keywords" || key === "gear") x.counts.records = 0;
      if (key === "udr") Object.assign(x, { udrs: 0, deletedNavmeshes: 0, summary: "0 deleted refs (UDRs) across 0 plugins; 0 deleted NAVMs flagged for Navmesh Doctor" });
    }
    const out = Object.assign({ credit: key === "zrange" ? "Rule from Rob's Bug Fixes" : "Method from nicktheduke's Sloppy xEdit Utility Package", report: `${XF}\\${x.port}\\20261222-101500\\report.md`,
      plan, edits: plan ? x.edits || 0 : 0, patches: plan && x.patch && (x.edits || 0) > 0 ? [x.patch] : [], originalsEdited: false, written: false }, x);
    if (!plan) out.edits = 0;
    delete out.patch;
    return out;
  };
  function clone(x) { return JSON.parse(JSON.stringify(x)); }
  S.xfix = XFIX;
  S.writes.push({ write: false, match: (a) => a[0] === "xfix" && !["write", "changes", "undo"].includes(a[1]), apply: (a, ad) => {
    if (a.includes("--apply") || a.some((w) => /^relevel$/i.test(w))) return { exit_code: 1, stdout: ["the window does not run this: it stays on the command line"] };
    if (!XFIX[a[1]]) return { exit_code: 1, stdout: [`unknown: concord xfix ${a[1]}`] };
    if (a[1] === "assets" && a.includes("--plan")) return { exit_code: 1, stdout: ["Missing Assets is a report only: it has no patch (drop --plan / --apply)"] };
    if (!a.includes("--json") || ad.scenario === "oldexe") return { exit_code: 0, stdout: [XFIX[a[1]].summary] };
    return { exit_code: 0, stdout: JSON.stringify(xfixAnswer(a, ad), null, 2).split("\n") };
  } });

  // the window's Apply (lane w021-winwrite): `xfix write PORT [--opt-in-relevel] --json` (XfixWritePreview under
  // "preview"), `--apply --json` (XfixWriteSession under "session"; a write), `xfix changes --json`, `xfix undo ID` (the
  // preview's text) and `--apply` (a write). The sessions live in the adapter's files (state\xfix-changes\<id>.json).
  // "normal" has one patch written already; "empty" finds nothing to write; "busy": MO2 runs, so --apply refuses
  const XW = "state\\xfix-changes\\";
  const XFIX_MODS = "C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\";
  const PATCH = { stacked: "Concord - Stacked Duplicates Patch", keywords: "Concord - Clean Invalid Keywords Patch", gear: "Concord - NPC Gear Duplicates Patch",
    zrange: "Concord - Z-Range Patch", udr: "Concord - UDR Override Patch", relevel: "Concord - Relevel Gear Patch" };
  const TITLE = { stacked: "Stacked Duplicates", keywords: "Invalid Keywords", gear: "NPC Gear Duplicates", zrange: "Z-Range", udr: "Deleted Refs (UDR)", relevel: "Relevel Gear" };
  const xwPreview = (key, ad) => {
    const x = XFIX[key] || { findings: 4, items: ["WEAP 000D40:Frost Armour Pack.esp FAP_Axe (from Frost Armour Pack.esp): level 1 -> 6 (Steel); damage 9 -> 8"] };
    const none = ad.scenario === "empty";
    return { port: key, title: TITLE[key], taken: "2026-12-22T12:00:00", plugin: PATCH[key] + ".esp", mod_name: PATCH[key], records: none ? 0 : Math.min(x.findings, 3),
      edits: none ? 0 : x.edits || x.findings, planned_edits: none ? 0 : x.edits || x.findings, skipped: none ? 0 : key === "stacked" ? 1 : 0, protected: key === "stacked" && !none ? 1 : 0,
      bytes: none ? 0 : 4096, sha: none ? "" : "ab12cd34", masters: none ? [] : ["Skyrim.esm", "Riverwood Expanded.esp"], items: none ? [] : x.items.slice(0, 3), notes: [], overwrite: [],
      refusal: none ? "nothing to write: the check found nothing this patch fixes" : null };
  };
  const xwSessions = (f) => Object.keys(f.files).filter((k) => k.startsWith(XW)).sort().reverse().map((k) => f.files[k]);
  S.writes.push({ write: false, match: (a) => a[0] === "xfix" && a[1] === "write" && !a.includes("--apply"), apply: (a, ad) => {
    if (a[2] === "relevel" && !a.includes("--opt-in-relevel")) return { exit_code: 2, stdout: ["Relevel Gear changes game balance: it runs only with --opt-in-relevel"] };
    if (!PATCH[a[2]]) return { exit_code: 1, stdout: ["usage: concord xfix write stacked|keywords|gear|zrange|udr|relevel"] };
    const p = xwPreview(a[2], ad);
    ad.files["state\\xfix-write\\" + a[2] + ".json"] = p;
    return { exit_code: p.refusal ? 2 : 0, stdout: JSON.stringify({ applied: false, preview: p }, null, 2).split("\n") };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "xfix" && a[1] === "write" && a.includes("--apply"), apply: (a, ad) => {
    if (ad.scenario === "busy") return { exit_code: 1, stdout: ["error: nothing written: ModOrganizer is running. Close MO2 and the game first (MO2 does not see a mod folder changed while it runs, and the game holds the files)"] };
    const p = ad.files["state\\xfix-write\\" + a[2] + ".json"];
    if (!p) return { exit_code: 1, stdout: [`error: no preview yet: run concord xfix write ${a[2]} (without --apply) first and look at it`] };
    const n = xwSessions(ad).length + 1, id = `20261222-1210${String(n).padStart(2, "0")}-ab${String(n).padStart(2, "0")}`, ledger = "a1b2c3d4e5" + String(n).padStart(2, "0");
    const sn = { id, when: "2026-12-22T12:10:00", port: a[2], title: p.title, mod_dir: XFIX_MODS + p.mod_name, plugin: p.plugin, sha: "ff00", records: p.records, edits: p.edits,
      masters: p.masters, verified: true, read_back: ["the header and every record read back", "every record is exactly the planned one", "only the planned fields changed"], outcome: null, kept: null, ledger_id: ledger };
    ad.files[XW + id + ".json"] = sn;
    delete ad.files["state\\xfix-write\\" + a[2] + ".json"];
    ad.files["ledger\\changes.jsonl"] = (ad.files["ledger\\changes.jsonl"] || "") + JSON.stringify({ id: ledger, when: "2026-12-22T12:10:00", kind: "patch",
      what: `xEdit check patch ${p.plugin} (${p.title}) in the new mod folder '${p.mod_name}': ${p.edits} edit(s) in ${p.records} record(s), not on in MO2 yet`, why: `Concord's ${p.title} check found records to fix`, source: "user", files: [] }) + "\n";
    return { exit_code: 0, stdout: JSON.stringify({ applied: true, id, session: sn }, null, 2).split("\n") };
  } });
  S.calls.push({ match: (a) => a[0] === "xfix" && a[1] === "changes", answer: (a, ad) => ({ exit_code: 0, stderr: "",
    stdout: JSON.stringify({ changes: xwSessions(ad).map((x) => ({ id: x.id, when: x.when, port: x.port, title: x.title, plugin: x.plugin, mod: x.mod_dir.split("\\").pop(), records: x.records,
      edits: x.edits, verified: x.verified, outcome: x.outcome, ledger_id: x.ledger_id, can_undo: !x.outcome, why: x.outcome ? `it was ${x.outcome} already` : "the patch is as it was written" })) }) }) });
  S.calls.push({ match: (a) => a[0] === "xfix" && a[1] === "undo" && !a.includes("--apply"), answer: (a, ad) => {
    const x = ad.files[XW + a[2] + ".json"];
    return !x ? { exit_code: 1, stdout: "", stderr: `error: no xfix patch ${a[2]} in this workspace ('concord xfix changes' lists them)` }
      : { exit_code: 0, stderr: "", stdout: `Preview: nothing has changed yet. Undo ${x.id}: move its folder out of MO2's mods into Concord's backups (nothing is deleted).\n  run it: concord xfix undo ${x.id} --apply  (MO2 and the game closed)\n` };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "xfix" && a[1] === "undo" && a.includes("--apply"), apply: (a, ad) => {
    const x = ad.files[XW + a[2] + ".json"];
    if (!x || x.outcome) return { exit_code: 1, stdout: [`error: xfix patch ${a[2]} cannot be undone`] };
    Object.assign(x, { outcome: "undone 2026-12-22T12:20:00", kept: "backups\\xfix\\" + x.id });
    return { exit_code: 0, stdout: [`Undone ${x.id}: the mod folder is out of MO2's mods, kept in backups\\xfix\\${x.id}. To use it again, move it back (MO2 closed).`, "  ledger entry 0d9c8b7a6f51"] };
  } });
  S.files[XW + "20261221-180000-cd01.json"] = { id: "20261221-180000-cd01", when: "2026-12-21T18:00:00", port: "zrange", title: "Z-Range", mod_dir: XFIX_MODS + "Concord - Z-Range Patch",
    plugin: "Concord - Z-Range Patch.esp", sha: "ee00", records: 1, edits: 1, masters: ["Skyrim.esm", "Riverwood Expanded.esp"], verified: true, read_back: ["the header and every record read back"],
    outcome: null, kept: null, ledger_id: "f00dfeed0042" };

  // Recipes: `recipe plan --file F --json` (RecipePlan under "plan"; exit 2 when a recipe is refused), `recipe apply --json`
  // (RecipeJournal under "journal"; a write; one preview, one apply), `recipe list --json`, `recipe undo ID [--apply]`.
  // Plugin update: `plugin update | write OURS NEW [--old] [--map] --json` (PluginUpdate.Json), `write --yes --json`
  // (PuSession; a write), `plugin changes --json` (an array, newest first), `plugin undo ID [--dry-run]`.
  // "normal" has one of each written already; "empty" has none and nothing to write; "busy": MO2 runs, so writes refuse
  const RJ = "state\\recipes\\journal\\", RP = "state\\recipes\\plan.json", PC = "state\\plugin-update\\";
  const BUSY = "error: nothing written: ModOrganizer is running. Close MO2 and the game first (MO2 does not see a mod folder changed while it runs, and the game holds the files)";
  const jsonOut = (x, code) => ({ exit_code: code || 0, stdout: JSON.stringify(x, null, 2).split("\n") });
  const told = (ad, e) => { ad.files["ledger\\changes.jsonl"] = (ad.files["ledger\\changes.jsonl"] || "") + JSON.stringify(Object.assign({ when: "2026-12-22T12:30:00", source: "user", files: [] }, e)) + "\n"; };
  const kept = (ad, pre) => Object.keys(ad.files).filter((k) => k.startsWith(pre)).sort().map((k) => ad.files[k]);
  const DISTR = "Concord_Bandit_Camps_DISTR.ini";
  S.writes.push({ write: false, match: (a) => a[0] === "recipe" && a[1] === "plan", apply: (a, ad) => {
    const file = a[a.indexOf("--file") + 1];
    if (/broken/.test(file)) return { exit_code: 1, stdout: ["error: the recipe file is not JSON (line 3)"] };
    const none = ad.scenario === "empty", refused = /refused/.test(file);
    const lines = [{ id: "r1", tool: "spid", line: "Keyword = FAP_Raider||BanditFaction|10", file: DISTR, words: "give the keyword FAP_Raider to every member of BanditFaction from level 10", notes: [], needs: [] }];
    if (refused) lines.push({ id: "r2", tool: "kid", refused: "KID has no filter for a weapon's owner", notes: [], needs: [] });
    const plan = { taken: "2026-12-22T12:28:00", spec: file, mod: "Bandit Camps", mod_dir: XFIX_MODS + "Concord - Recipes", mod_enabled: false, tools: [], lines,
      files: [{ rel: DISTR, tool: "spid", action: none ? "same" : "add", diff: none ? [] : ["+ ; r1: give the keyword FAP_Raider to every member of BanditFaction from level 10", "+ Keyword = FAP_Raider||BanditFaction|10"], ids: ["r1"] }],
      notes: [], key: "k1", refused: refused ? 1 : 0, to_write: none ? 0 : 1 };
    ad.files[RP] = plan;
    return jsonOut({ applied: false, plan }, refused ? 2 : 0);
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "recipe" && a[1] === "apply", apply: (a, ad) => {
    if (ad.scenario === "busy") return { exit_code: 1, stdout: [BUSY] };
    const p = ad.files[RP];
    if (!p) return { exit_code: 1, stdout: ["error: no preview: run 'concord recipe plan --file RECIPES.json' first, read it, then apply"] };
    const id = "20261222-123000-00" + (kept(ad, RJ).length + 1);
    const journal = { id, when: "2026-12-22T12:30:00", mod: p.mod, mod_dir: p.mod_dir, created_dir: true, created_meta: true, files: [{ rel: DISTR, action: "add", hash: "aa11" }], ledger_id: "5ec1be000001" };
    ad.files[RJ + id + ".json"] = journal;
    delete ad.files[RP];
    told(ad, { id: "5ec1be000001", kind: "patch", what: "recipe files for Bandit Camps in 'Concord - Recipes': 1 file(s)", why: "the recipe file asked for it" });
    return jsonOut({ applied: true, id, journal });
  } });
  S.calls.push({ match: (a) => a[0] === "recipe" && a[1] === "list", answer: (a, ad) => ({ exit_code: 0, stderr: "",
    stdout: JSON.stringify({ applies: kept(ad, RJ).map((x) => ({ id: x.id, when: x.when, mod: x.mod, folder: x.mod_dir.split("\\").pop(), files: x.files, outcome: x.outcome, can_undo: !x.outcome, ledger_id: x.ledger_id })) }) }) });
  S.calls.push({ match: (a) => a[0] === "recipe" && a[1] === "undo" && !a.includes("--apply"), answer: (a, ad) => {
    const x = ad.files[RJ + a[2] + ".json"];
    return !x ? { exit_code: 1, stdout: "", stderr: `error: no recipe apply ${a[2]} ('concord recipe list' names them)` }
      : { exit_code: 0, stderr: "", stdout: `Preview: nothing has changed yet. Undo ${x.id} (${x.mod}): remove ${x.files[0].rel}. A file changed since is left as it is.\n  run it: concord recipe undo ${x.id} --apply  (MO2 and the game closed)\n` };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "recipe" && a[1] === "undo" && a.includes("--apply"), apply: (a, ad) => {
    const x = ad.files[RJ + a[2] + ".json"];
    if (ad.scenario === "busy") return { exit_code: 1, stdout: [BUSY.replace("written", "undone")] };
    if (!x || x.outcome) return { exit_code: 1, stdout: [`error: recipe apply ${a[2]} cannot be undone`] };
    x.outcome = "undone 2026-12-22T12:40:00";
    told(ad, { id: "5ec1be00dead", kind: "revert", what: `undo recipe apply ${x.id} (${x.mod})`, why: "undo of a Concord recipe apply" });
    return { exit_code: 0, stdout: [`removed ${x.files[0].rel}`, `undid recipe apply ${x.id}; ledger entry 5ec1be00dead`] };
  } });

  const puAnswer = (a, ad, write) => {
    const old = a.includes("--old") ? a[a.indexOf("--old") + 1] : null, map = a.includes("--map") ? a[a.indexOf("--map") + 1] : null, none = ad.scenario === "empty", stem = a[2].replace(/\.es[pml]$/i, "");
    const row = (status, sig, upstream, ours, editor_id, take, why) => ({ status, sig, upstream, ours, editor_id, fields: take, take, conflicts: [], why });
    const rows = none ? [] : old ? [row("stale", "MESG", "009DF2", "000801", "SP_Confirm", ["DESC"], ""), row("missing", "BOOK", "00A100", null, "SP_TrailNotes", [], "new in the update"),
      row("conflict", "WEAP", "009E00", "000805", "SP_WalkingStaff", ["DATA"], "both changed it")] : [row("differs", "MESG", "009DF2", "000801", "SP_Confirm", ["DESC"], "your copy differs")];
    const has = (s) => rows.filter((r) => r.status === s).length;
    const counts = { current: 41, ourEdits: old ? 2 : 0 };
    ["stale", "missing", "conflict", "cut", "removed", "differs", "absent"].forEach((s) => { counts[s] = has(s); });
    return { ours: XFIX_MODS + stem + "\\" + a[2], new: a[3], old, map, summary: a[2] + " against its update", counts, notes: [], rows,
      write: !write ? null : { mode: "patch", output: stem + " - Concord update.esp", esl: true, masters: none ? [] : ["Skyrim.esm", a[2]],
        writes: none ? [] : [{ status: "stale", sig: "MESG", upstream: "009DF2", form_id: "000801:" + a[2], editor_id: "SP_Confirm", lines: ["DESC: 'Old text' -> 'New text'"] },
          { status: "missing", sig: "BOOK", upstream: "00A100", form_id: "000800:" + stem + " - Concord update.esp", editor_id: "SP_TrailNotes", lines: ["new record, 5 fields"] }],
        refused: none ? [] : [{ status: "conflict", sig: "WEAP", upstream: "009E00", editor_id: "SP_WalkingStaff", why: "the update and your copy both changed DATA: left as in your copy" }], map_rows: [], notes: [] } };
  };
  const isPu = (a, sub) => a[0] === "plugin" && a[1] === sub;
  S.writes.push({ write: false, match: (a) => isPu(a, "update"), apply: (a, ad) => /missing/i.test(a[2]) ? { exit_code: 1, stdout: [`error: ${a[2]} is not a loose plugin file of this profile (MO2 gives the game none): name our copy's plugin file`] } : jsonOut(puAnswer(a, ad, false)) });
  S.writes.push({ write: false, match: (a) => isPu(a, "write") && !a.includes("--yes"), apply: (a, ad) => jsonOut(puAnswer(a, ad, true)) });
  S.writes.push({ write: true, match: (a) => isPu(a, "write") && a.includes("--yes"), apply: (a, ad) => {
    if (ad.scenario === "busy") return { exit_code: 1, stdout: [BUSY] };
    const p = puAnswer(a, ad, true).write, k = kept(ad, PC).length + 1, id = "20261222-12350" + k + "-bc0" + k, mod_dir = XFIX_MODS + "Concord - Plugin update " + a[2];
    const s = { id, when: "2026-12-22T12:35:00", mode: "patch", plugin: a[2], target: XFIX_MODS + a[2], mod: a[2].replace(/\.es[pml]$/i, ""), update: a[3], written: mod_dir + "\\" + p.output, sha: "cc22", mod_dir,
      updated: 1, added: 1, form_ids: [], read_back: ["2 record(s) read back, each as in the preview"], ledger_id: "b1d6e0000001" };
    ad.files[PC + id + ".json"] = s;
    told(ad, { id: s.ledger_id, kind: "patch", what: `plugin update of ${a[2]}: 1 updated, 1 added in ${p.output}`, why: "the mod's update" });
    return jsonOut(s);
  } });
  S.calls.push({ match: (a) => isPu(a, "changes"), answer: (a, ad) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify(kept(ad, PC).reverse(), null, 2) }) });
  S.calls.push({ match: (a) => isPu(a, "undo") && a.includes("--dry-run"), answer: (a, ad) => {
    const x = ad.files[PC + a[2] + ".json"];
    return !x ? { exit_code: 1, stdout: "", stderr: `error: no plugin update ${a[2]} in this workspace ('concord plugin changes' lists them)` }
      : { exit_code: 0, stderr: "", stdout: `Preview: nothing has changed yet. Undo ${x.id}: move the mod folder '${x.mod_dir.split("\\").pop()}' out of MO2's mods into Concord's backups (nothing is deleted).\n  run it: concord plugin undo ${x.id}  (MO2 and the game closed)\n` };
  } });
  S.writes.push({ write: true, match: (a) => isPu(a, "undo") && !a.includes("--dry-run"), apply: (a, ad) => {
    const x = ad.files[PC + a[2] + ".json"];
    if (!x || x.outcome) return { exit_code: 1, stdout: [`error: plugin update ${a[2]} cannot be undone`] };
    x.outcome = "undone 2026-12-22T12:45:00";
    told(ad, { id: "b1d6e000dead", kind: "revert", what: `undo plugin update ${x.id} (${x.plugin})`, why: "undo of a Concord plugin update" });
    return { exit_code: 0, stdout: [`undone ${x.id}: the mod folder is kept in backups\\plugin-update\\${x.id}`, "  MO2 drops the folder's line on its next refresh (F5)", "  ledger entry b1d6e000dead"] };
  } });
  S.files[RJ + "20261220-190000-001.json"] = { id: "20261220-190000-001", when: "2026-12-20T19:00:00", mod: "Frost Armour Pack", mod_dir: XFIX_MODS + "Concord - Recipes", created_dir: true, created_meta: true,
    files: [{ rel: "Concord_Frost_Armour_Pack_KID.ini", action: "add", hash: "bb22" }], ledger_id: "f00dfeed0051" };
  S.files[PC + "20261220-200000-ab10.json"] = { id: "20261220-200000-ab10", when: "2026-12-20T20:00:00", mode: "patch", plugin: "Riverwood Expanded.esp", target: XFIX_MODS + "Riverwood Expanded\\Riverwood Expanded.esp",
    mod: "Riverwood Expanded", written: XFIX_MODS + "Concord - Plugin update Riverwood Expanded.esp\\Riverwood Expanded - Concord update.esp", mod_dir: XFIX_MODS + "Concord - Plugin update Riverwood Expanded.esp",
    updated: 3, added: 0, form_ids: [], read_back: [], ledger_id: "f00dfeed0052" };

  S.scenarios.empty = (S.scenarios.empty || []).concat([(f) => { ["state\\eslifier-slots.json", "state\\eslifier-check.json", "state\\itm-check.json"].forEach((k) => delete f[k]);
    Object.keys(f).filter((k) => [XW, RJ, PC].some((p) => k.startsWith(p))).forEach((k) => delete f[k]); }]);
  S.scenarios.nohc = (S.scenarios.nohc || []).concat([(f) => {
    delete f["state\\eslifier-check.json"];
    Object.assign(f["state\\eslifier-slots.json"], { full: 120, free_full: 134, pressure: "no-need" });
    f["state\\itm-check.json"] = { taken: "2026-12-22T09:20:00", note: "ITMs are often harmless: your choice", copies: [] };
  }]);
})(window.Concord);
