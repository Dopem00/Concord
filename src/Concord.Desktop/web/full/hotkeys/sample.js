// Sample data for the fake adapter (made-up mods). state\hotkeys.json is the Binding list `concord hotkeys` writes today
// (Concord.Core.Decide.Hotkeys.Binding, snake_case); state\hotkeys-summary.json is its summary (lane C). From disk only.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const B = (code, key_name, mod, label, where, extra) => Object.assign({ code, key_name, mod, setting: "", label, where, system: "DX", original_code: null, user_set: false, help: null, family: null }, extra || {});
  S.files["state\\hotkeys.json"] = [
    B(34, "G", "Quiet Camp Followers", "Command menu", "MCM: Quiet Camp Followers > Keys"),
    B(34, "G", "Northern Roads Overhaul", "Show map", "NRO.ini [Keys] iShowMap", { user_set: true }),
    B(49, "N", "Frost Armour Pack", "Toggle hood", "MCM: Frost Armour > Controls"),
    B(49, "N", "Skyrim", "Auto-move", "the game's own key"),
    B(48, "B", "Quiet Camp Followers", "Wait here", "MCM: Quiet Camp Followers > Keys"),
    B(48, "B", "Better Hearth Lighting", "Lantern brightness (menu only)", "MCM: Better Hearth Lighting > Lantern"),
    B(64, "F6", "Frost Armour Pack", "Quick equip", "MCM: Frost Armour > Controls")
  ];
  // `hotkeys`' own summary (concord-hotkeys-summary/1): Concord's verdict per shared key, and the free keys
  S.files["state\\hotkeys-summary.json"] = {
    format: "concord-hotkeys-summary/1", bindings: 96, keys: 71, clash_candidates: 3, settled: 0,
    clashes: [
      { code: 34, key_name: "G", settled: false, verdict: "clash", contexts: ["always"], bindings: [
        { mod: "Quiet Camp Followers", label: "Command menu", where: "MCM: Quiet Camp Followers > Keys", setting: "iCommandKey", user_set: false, context: "always", proven: true, why: null, help: null, stored: "MCM" },
        { mod: "Northern Roads Overhaul", label: "Show map", where: "NRO.ini [Keys] iShowMap", setting: "iShowMap", user_set: true, context: "always", proven: false, why: null, help: null, stored: "ini" }] },
      { code: 49, key_name: "N", settled: false, verdict: "judge", contexts: ["always"], bindings: [
        { mod: "Frost Armour Pack", label: "Toggle hood", where: "MCM: Frost Armour > Controls", setting: "iHoodKey", user_set: false, context: null, proven: false, why: null, help: null, stored: "MCM" },
        { mod: "Skyrim", label: "Auto-move", where: "the game's own key", setting: "", user_set: false, context: "always", proven: true, why: null, help: null, stored: "game" }] },
      { code: 48, key_name: "B", settled: false, verdict: "no-clash", contexts: ["always", "menu"], bindings: [
        { mod: "Quiet Camp Followers", label: "Wait here", where: "MCM: Quiet Camp Followers > Keys", setting: "iWaitKey", user_set: false, context: "always", proven: true, why: null, help: null, stored: "MCM" },
        { mod: "Better Hearth Lighting", label: "Lantern brightness", where: "MCM: Better Hearth Lighting > Lantern", setting: "iLanternKey", user_set: false, context: "menu", proven: true, why: "only while its menu is open", help: null, stored: "MCM" }] }
    ],
    free_keys: []
  };
  // where each key lives (lane w022-hotkeychange): the four proven kinds, a menu whose value sits in the save, a file
  // nothing proves, one with a copy in MO2's Overwrite
  const A = (code, key_name, mod, label, where, setting, kind, extra) => Object.assign({ mod, label, where, setting, code, key_name, kind, file: null, key: null, can_change: true,
    why: "The mod reads this file when the game starts.", how: "Change it in the game: " + where.replace("MCM: ", "MCM > "), blocked: null, pending: null, codes: "dx", mouse_and_pad: false }, extra || {});
  Object.assign(S.files["state\\hotkeys-summary.json"], {
    all: [
      A(34, "G", "Quiet Camp Followers", "Command menu", "MCM: Quiet Camp Followers > Keys", "iCommandKey", "save", { can_change: false, mouse_and_pad: true, why: "This menu keeps its value in your save game. A file cannot change it." }),
      A(34, "G", "Northern Roads Overhaul", "Show map", "NRO.ini [Keys] iShowMap", "config:skse/plugins/nro.ini#Keys.iShowMap", "skse-config", { file: "skse/plugins/nro.ini", key: "Keys.iShowMap", why: "NRO.dll reads this file when the game starts." }),
      A(49, "N", "Frost Armour Pack", "Toggle hood", "MCM: Frost Armour > Controls", "mcmhelper:FrostArmour|iHoodKey:Controls", "mcm-helper-ini", { file: "mcm/settings/frostarmour.ini", key: "Controls.iHoodKey", mouse_and_pad: true, why: "The script FAP_Main reads this setting again at every load and registers the key." }),
      A(64, "F6", "Frost Armour Pack", "Quick equip", "MCM: Frost Armour > Controls", "mcmhelper:FrostArmour|iEquipKey:Controls", "unproven", { can_change: false, why: "The file is known, but nothing proves the mod reads the key again after you load a save." }),
      A(48, "B", "Quiet Camp Followers", "Wait here", "MCM: Quiet Camp Followers > Keys", "iWaitKey", "save", { can_change: false, mouse_and_pad: true, why: "This menu keeps its value in your save game. A file cannot change it." }),
      A(48, "B", "Better Hearth Lighting", "Lantern brightness", "MCM: Better Hearth Lighting > Lantern", "mcmhelper:HearthLighting|iLanternKey:Main", "mcm-helper-ini", { file: "mcm/settings/hearthlighting.ini", key: "Main.iLanternKey",
        blocked: "MO2's Overwrite folder has its own copy of mcm/settings/hearthlighting.ini. It wins over every mod, so a change would do nothing. In MO2, right-click Overwrite and choose Create Mod, then try again." }),
      A(257, "Mouse Right", "Riverwood Expanded", "Look closer", "RiverwoodView.ini [Main] iZoomButton", "config:skse/plugins/riverwoodview.ini#Main.iZoomButton", "skse-config", { file: "skse/plugins/riverwoodview.ini", key: "Main.iZoomButton", codes: "mouse" })
    ],
    mod: { name: "Concord - Hotkeys", there: false, on: false }, stale: []
  });
  // each key's verdict (lane keys022), and the keys that are not set or whose number no file says
  {
    const s = S.files["state\\hotkeys-summary.json"], NAME = { here: "Change here", helper: "Requires Concord Companion", "in-game": "Change in the game", fixed: "Fixed by the mod", unsure: "Not sure" };
    const V = (b, verdict, why, what, when, see) => Object.assign(b, { verdict, verdict_name: NAME[verdict], verdict_why: why, verdict_do: what, verdict_when: when, see: see || null });
    const HERE = "Pick a new key in Concord while the game and MO2 are closed.", START = "From the next game start. No new game needed.", ONCE = "At once, in the running game. Save the game afterwards to keep it. No new game needed.";
    const byHand = (b) => `Concord Companion can set it while the game runs. By hand: Esc > Mod Configuration > ${b.where.replace("MCM: ", "")} > ${b.label}.`;
    s.all.forEach((b) => b.blocked ? V(b, "helper", "MO2's Overwrite folder has its own copy of the file, and it wins over every mod.", byHand(b) + " Or, with the game closed, right-click Overwrite in MO2 and choose Create Mod. After that Concord can change it here.", ONCE)
      : b.can_change ? V(b, "here", b.why, HERE, START)
      : b.kind === "save" ? V(b, "helper", "The menu keeps this key in your save game, so no file can change it.", byHand(b), ONCE) : V(b, "helper", b.why, byHand(b), ONCE));
    s.more = [
      V(A(null, "no key", "Winter Camps", "Light a fire", "MCM: Winter Camps > Keys", "mcmhelper:WinterCamps|FireKey", "mcm-helper-keybinds", { file: "mcm/settings/keybinds.json", key: "keybinds:WinterCamps|FireKey", mouse_and_pad: true }),
        "here", "MCM Helper registers every key in keybinds.json again at each load.", HERE, START),
      V(A(null, "not known", "Frost Armour Pack", "Swap cloak", "MCM: Frost Armour > Controls", "mcm:FrostArmour|Controls|Swap cloak#0", "save", { can_change: false, mouse_and_pad: true }),
        "helper", "The menu keeps this key in your save game, so no file can change it.", "Concord Companion can set it while the game runs. By hand: Esc > Mod Configuration > Frost Armour > Controls > Swap cloak.", ONCE),
      V(A(18, "E", "Skyrim", "Activate", "Skyrim's Controls page", "game:Activate#18", "game", { can_change: false, codes: "menu" }),
        "in-game", "This is one of Skyrim's own controls.", "In the game: Esc > System > Controls > Activate.", "At once. No new game needed."),
      V(A(276, "Pad A", "Old Fishing Rods", "FishingScript.OnInit", "script FishingScript", "script:FishingScript#276", "script", { can_change: false }),
        "fixed", "The number of this key is written into the mod's script FishingScript. No setting changes it.", "Use a patch that changes the script, use another mod, or ask the mod's author for a setting. Until then keep other mods off this key.", "Only after the mod's script is replaced."),
      V(A(64, "F6", "Frost Armour Pack", "int.equipkey", "frost.json", "config:skse/plugins/frost.json#int.equipkey", "unproven", { can_change: false }),
        "unsure", "This is a file the mod saves and loads. Concord did not find what takes the key from it.", "Look in the mod's menu in the game first.", "Not known.", "mcmhelper:FrostArmour|iEquipKey:Controls")
    ];
    s.not_known = 1;
  }
  const SUM = "state\\hotkeys-summary.json", rows = (s) => s.all.concat(s.more || []), HK = "state\\hotkey-changes\\";
  Object.assign(S.files[SUM].clashes[0].bindings[1], { setting: "config:skse/plugins/nro.ini#Keys.iShowMap" });
  Object.assign(S.files[SUM].clashes[1].bindings[0], { setting: "mcmhelper:FrostArmour|iHoodKey:Controls" });
  Object.assign(S.files[SUM].clashes[2].bindings[1], { setting: "mcmhelper:HearthLighting|iLanternKey:Main" });
  const FREE = [[65, "F7"], [66, "F8", null], [35, "H"], [36, "J", "the journal"], [37, "K"], [38, "L"], [22, "U"], [21, "Y"], [44, "Z", "shouts and powers"], [82, "Num0"], [79, "Num1"], [80, "Num2"], [81, "Num3"], [75, "Num4"], [76, "Num5"], [77, "Num6"], [71, "Num7"], [72, "Num8"], [73, "Num9"]];
  S.files[SUM].free_keys = FREE.map(([code, name, game]) => ({ code, name, game: game || null }));

  // `hotkeys set SETTING --code N --json` (HotkeyPreview under "preview"), --apply (HotkeyChange under "change"; a write),
  // changes, undo, reapply. "busy": MO2 runs; "taken": another mod took the key after the preview
  const opt = (a, k) => { const i = a.indexOf(k); return i > 0 ? a[i + 1] : null; };
  const J = (o) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify(o, null, 2) });
  const sessions = (ad) => Object.keys(ad.files).filter((k) => k.startsWith(HK)).sort().reverse().map((k) => ad.files[k]);
  const hkPreview = (a, ad) => {
    const s = ad.files[SUM], b = rows(s).find((x) => x.setting === a[2]), to = Number(opt(a, "--code")), name = C.full.hotkeys.nameOf(to);
    const users = rows(s).filter((x) => x !== b && (x.pending ? x.pending === name : x.code === to)).map((x) => `${x.mod}: ${x.label}`);
    const value = (c) => String(b.codes === "mouse" ? c - 256 : c);
    return { setting: b.setting, mod: b.mod, label: b.label, where: b.where, taken: "2026-12-22T12:00:00", file: b.file, key: b.key, old_value: value(b.code), new_value: value(to), from: b.code,
      from_name: b.pending || b.key_name, to, to_name: name, target_mod: "Concord - Hotkeys", mod_on: s.mod.on, base: b.mod, in_use: users, game_use: to === 63 ? "quicksave" : null, notes: [], sha: "ab12",
      refusal: to === 1 ? "Esc belongs to Skyrim's own menus. Pick another key." : null };
  };
  const ledgerLine = (ad, id, kind, what) => { ad.files["ledger\\changes.jsonl"] = (ad.files["ledger\\changes.jsonl"] || "") + JSON.stringify({ id, when: "2026-12-22T12:10:00", kind, what, why: null, source: "user", files: [] }) + "\n"; };
  S.calls.push({ match: (a) => a[0] === "hotkeys" && a[1] === "set" && !a.includes("--apply"), answer: (a, ad) => {
    if (!rows(ad.files[SUM]).some((x) => x.setting === a[2])) return { exit_code: 1, stdout: "", stderr: `error: no key setting '${a[2]}' in this list` };
    const p = hkPreview(a, ad);
    ad.files["state\\hotkey-set\\sample.json"] = p;
    return J({ applied: false, preview: p });
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "hotkeys" && a[1] === "set" && a.includes("--apply"), apply: (a, ad) => {
    if (ad.scenario === "busy") return { exit_code: 1, stdout: ["error: nothing written: ModOrganizer is running. Close MO2 and the game first."] };
    if (ad.scenario === "taken") return { exit_code: 1, stdout: ["error: nothing written: F7 got taken since the preview by Riverwood Expanded: Look around. Look at the new preview and apply again"] };
    const p = ad.files["state\\hotkey-set\\sample.json"];
    if (!p || p.setting !== a[2] || String(p.to) !== opt(a, "--code")) return { exit_code: 1, stdout: ["error: no preview yet of this key: run it without --apply first and look at it"] };
    const k = String(sessions(ad).length + 1).padStart(2, "0"), id = `20261222-1210${k}-cd${k}`, ledger = "b1b2c3d4e5" + k;
    const c = { id, when: "2026-12-22T12:10:00", setting: p.setting, mod: p.mod, label: p.label, file: p.file, key: p.key, old_value: p.old_value, new_value: p.new_value, from: p.from, from_name: p.from_name,
      to: p.to, to_name: p.to_name, outcome: null, kept: null, ledger_id: ledger };
    ad.files[HK + id + ".json"] = c;
    delete ad.files["state\\hotkey-set\\sample.json"];
    const s = ad.files[SUM], b = rows(s).find((x) => x.setting === p.setting);
    s.mod.there = true;
    if (s.mod.on) Object.assign(b, { code: p.to, key_name: p.to_name }); else b.pending = p.to_name;
    ledgerLine(ad, ledger, "setting", `hotkey ${c.mod}: ${c.label} from ${c.from_name} to ${c.to_name} (${c.file}, ${c.key}: ${c.old_value} -> ${c.new_value}) in the mod 'Concord - Hotkeys'`);
    return { exit_code: 0, stdout: JSON.stringify({ applied: true, id, change: c, mod: s.mod.name, mod_on: s.mod.on,
      read_back: [`${c.key} = ${c.new_value} in C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\Concord - Hotkeys\\${c.file.replace(/\//g, "\\")}`, "every other setting in the file is as it was"] }, null, 2).split("\n") };
  } });
  S.calls.push({ match: (a) => a[0] === "hotkeys" && a[1] === "changes", answer: (a, ad) => J({ mod: ad.files[SUM].mod.name, mod_on: ad.files[SUM].mod.on, stale: ad.files[SUM].stale,
    changes: sessions(ad).map((c) => Object.assign({}, c, { can_undo: !c.outcome, why: c.outcome ? `it was ${c.outcome} already` : "the old key comes back" })) }) });
  // "since": SkyrimNet wrote the file after the change, so the undo asks once more and gives a code
  const since = (ad) => ad.scenario === "since";
  S.calls.push({ match: (a) => a[0] === "hotkeys" && a[1] === "undo" && !a.includes("--apply"), answer: (a, ad) => {
    const c = ad.files[HK + a[2] + ".json"];
    if (!c) return { exit_code: 1, stdout: "", stderr: `error: no hotkey change ${a[2]} in this workspace ('concord hotkeys changes' lists them)` };
    return { exit_code: 0, stderr: "", stdout: `Preview: nothing has changed yet. Undo ${c.id}: ${c.mod}: ${c.label} goes back from ${c.to_name} to ${c.from_name}.\n  afterwards: ${ad.scenario === "lost" ? "the mod is off in MO2" : "the old key works from the next game start"}${since(ad) ? "\n  LOOK FIRST: settings.yaml has changed since: SkyrimNet, another program or another page of Concord wrote it. Only this one key goes back. Everything else in the file stays as it is now." : ""}\n  run it: concord hotkeys undo ${c.id} --apply${since(ad) ? " --changed 0a1b2c3d4e5f" : ""}  (MO2 and the game closed)\n` };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "hotkeys" && a[1] === "undo" && a.includes("--apply"), apply: (a, ad) => {
    if (since(ad) && opt(a, "--changed") !== "0a1b2c3d4e5f") return { exit_code: 1, stdout: ["error: nothing undone yet: settings.yaml has changed since"] };
    const c = ad.files[HK + a[2] + ".json"], s = ad.files[SUM], b = c && rows(s).find((x) => x.setting === c.setting);
    if (!c) return { exit_code: 1, stdout: [`error: no hotkey change ${a[2]} in this workspace`] };
    c.outcome = "undone 2026-12-22T12:20:00";
    Object.assign(b, { code: c.from, key_name: c.from_name, pending: null });
    s.mod.there = sessions(ad).some((x) => !x.outcome);
    ledgerLine(ad, "c1b2c3d4e5f6", "revert", `undo hotkey change ${c.id}: ${c.mod}: ${c.label} back from ${c.to_name} to ${c.from_name}`);
    return { exit_code: 0, stdout: [`Undone ${c.id}: ${c.mod}: ${c.label} is back on ${c.from_name}. What was there is kept in backups\\hotkeys\\${c.id}.`, "  ledger entry c1b2c3d4e5f6"] };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "hotkeys" && a[1] === "reapply" && a.includes("--apply"), apply: (a, ad) => {
    const s = ad.files[SUM], done = s.stale.filter((x) => x.can_reapply);
    s.stale = s.stale.filter((x) => !x.can_reapply);
    ledgerLine(ad, "d1b2c3d4e5f6", "setting", `hotkey changes put into the new version of ${done.map((x) => x.mod).join(", ")}`);
    return { exit_code: 0, stdout: JSON.stringify({ applied: true, files: done.map((x) => x.file), ledger_id: "d1b2c3d4e5f6", stale: s.stale }).split("\n") };
  } });
  S.files["state\\hotkeys.md"] = "# Hotkeys\n";
  // no houseCARL: only the config-file keys (12 bindings), one clash among them
  S.scenarios.nohc = (S.scenarios.nohc || []).concat((files) => {
    Object.assign(files["state\\hotkeys-summary.json"], { bindings: 12, keys: 11 });
    // the row as Preflight writes it since 0.2.0 (recommended, not required): "info" + "not found"
    files["state\\setup.json"] = { checks: [{ id: "housecarl", group: "stages", status: "info", detail: "not found" }] };
    files["state\\hotkeys-summary.json"].clashes = [files["state\\hotkeys-summary.json"].clashes[1]];
  });
  S.scenarios.old = (S.scenarios.old || []).concat((files) => { delete files["state\\hotkeys-summary.json"]; });
  S.scenarios.empty = (S.scenarios.empty || []).concat((files) => { delete files["state\\hotkeys-summary.json"]; delete files["state\\hotkeys.json"]; });
  // no key at all, one mod, and a big list (300 mods, 60 shared keys): hotkeys.chrome.js
  const only = (files, all, clashes) => Object.assign(files[SUM], { bindings: all.length, keys: new Set(all.map((b) => b.code)).size, all, more: [], clashes, not_known: 0 });
  S.scenarios["hk-none"] = (S.scenarios["hk-none"] || []).concat((files) => only(files, [], []));
  S.scenarios["hk-one"] = (S.scenarios["hk-one"] || []).concat((files) => only(files, [files[SUM].all[1]], []));
  S.scenarios["hk-many"] = (S.scenarios["hk-many"] || []).concat((files) => {
    const from = files[SUM].all, all = [...Array(300).keys()].map((k) => Object.assign({}, from[k % 2 ? 1 : 2], { code: 2 + k % 60, key_name: C.full.hotkeys.nameOf(2 + k % 60), mod: `Mod ${k} with a rather long name`, setting: `config:skse/plugins/mod${k}.ini#Keys.iKey` }));
    only(files, all, [...Array(60).keys()].map((k) => ({ code: 2 + k, key_name: all[k].key_name, settled: false, verdict: k % 3 ? "judge" : "clash", contexts: ["always"],
      bindings: all.filter((b) => b.code === 2 + k).map((b) => ({ mod: b.mod, label: b.label, where: b.where, setting: b.setting, user_set: false, context: "always", proven: true, why: null, help: null, stored: "ini" })) })));
  });
})(window.Concord);
