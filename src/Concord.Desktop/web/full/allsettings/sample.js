// Sample data for the fake adapter (made-up mods): state\settings-page.json as `concord settings page` writes it, with one
// setting of every kind and mark, and the answers of `concord settings change/undo/reapply/export/compare`.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const PAGE = "state\\settings-page.json", CMP = "state\\settings-compare.json", MODNAME = "Concord - Settings";
  const mods = [], texts = [], choices = [], more = {}, rows = [];
  const at = (list, v) => { if (v == null) return -1; const k = list.indexOf(v); return k < 0 ? list.push(v) - 1 : k; };
  const places = [
    { mark: "here", route: "own", why: "Rainfall.dll names this file and this setting. It reads the file when the game starts.", press: null },
    { mark: "here", route: "own", why: "MCM Helper reads this file when the game starts.", press: null },
    { mark: "import", route: "own", why: "The menu's own import reads this value from the file.", press: "MCM > Ledger Menu > Files > Load settings" },
    { mark: "helper", route: "none", why: "This menu keeps its value in your save game. A file cannot change it.", press: "MCM > Quiet Camp Followers > Camp" },
    { mark: "file", route: "none", why: "No plugin of the mod names this file and this setting.", press: null },
    { mark: "here", route: "hotkey", why: "This is a key. The Hotkeys page changes it.", press: null },
    { mark: "here", route: "game-ini", why: "The game reads this file when it starts.", press: null },
    { mark: "file", route: "none", why: "It looks like a password or a key. Concord does not show it and does not change it.", press: null }
  ];
  // id, mod, name, where, kind, place, file, key, value, default, from, state, [help, min, max, step, choices]
  const add = (id, mod, label, where, kind, place, file, key, value, def, from, state, m) => {
    if (m) more[rows.length] = [m[0], m[1], m[2], m[3], m[4] ? choices.push(m[4]) - 1 : -1];
    rows.push([id, at(mods, mod), label, at(texts, where), at(texts, kind), place, at(texts, file), key, value, def, at(texts, from), state || 0]);
  };
  const RAIN = "skse/plugins/rainfall.ini", FROST = "mcm/settings/frostarmour.ini", LEDGER = "skse/plugins/storageutildata/ledger.json";
  add("config:" + RAIN + "#Main.fRainAmount", "Rainfall", "fRainAmount", "Main", "value", 0, RAIN, "Main.fRainAmount", "1.5", null, "Rainfall", 0, ["How much rain falls. 1.0 is Skyrim's own."]);
  add("config:" + RAIN + "#Main.bThunder", "Rainfall", "bThunder", "Main", "value", 0, RAIN, "Main.bThunder", "true", null, "Rainfall");
  add("config:" + RAIN + "#Login.sApiKey", "Rainfall", "sApiKey", "Login", "value", 7, RAIN, "Login.sApiKey", null, null, "Rainfall", 1);
  add("config:" + RAIN + "#Main.sNotRead", "Rainfall", "sNotRead", "Main", "value", 4, RAIN, "Main.sNotRead", "abc", null, "Rainfall");
  add("mcmhelper:FrostArmour|bHood:Main", "Frost Armour Pack", "Hood up in the cold", "Controls", "toggle", 1, FROST, "Main.bHood", "1", "0", "MCM Helper", 0, ["The hood goes up when it snows."]);
  add("mcmhelper:FrostArmour|iStyle:Main", "Frost Armour Pack", "Cloak style", "Looks", "enum", 1, FROST, "Main.iStyle", "0", "0", "MCM Helper", 0, [null, null, null, null, ["Short", "Long", "None"]]);
  add("mcmhelper:FrostArmour|fWarmth:Main", "Frost Armour Pack", "Warmth", "Looks", "slider", 1, FROST, "Main.fWarmth", "50", "40", "MCM Helper", 0, ["How warm the armour is.", 0, 100, 5]);
  add("mcmhelper:FrostArmour|iHoodKey:Controls", "Frost Armour Pack", "Toggle hood", "Controls", "keymap", 5, FROST, "Controls.iHoodKey", "49", "49", "MCM Helper");
  add("mcm:Ledger Menu|Town|Curfew hour#0", "Town Ledger", "Curfew hour", "Town", "slider", 2, LEDGER, "curfew", "22", "20", "its export", 4, [null, 0, 24, 1]);
  add('mcm:Ledger Menu|Town|"Closed" sign#0', "Town Ledger", '"Closed" sign', "Town", "toggle", 2, LEDGER, "sign", "1", "1", "its export");
  add("mcm:Quiet Camp Followers|Camp|Campfire size#0", "Quiet Camp Followers", "Campfire size", "Camp", "slider", 3, null, null, null, "3", null, 0, ["Bigger fires warm more people.", 1, 5, 1]);
  add("mcm:Quiet Camp Followers|Camp|Pack up#0", "Quiet Camp Followers", "Pack up", "Camp", "text", 3, null, null, null, null, null, 8);
  add("gameini:Skyrim.ini#Display.fShadowDistance", "Skyrim", "fShadowDistance", "Display", "value", 6, "Skyrim.ini", "Display.fShadowDistance", "3000", null, "your profile");
  const counts = {};
  ["here", "import", "helper", "file"].forEach((m) => { const r = rows.filter((x) => places[x[5]].mark === m); counts[m] = { settings: r.length, mods: new Set(r.map((x) => x[1])).size }; });
  S.files["state\\menus.json"] = {};
  S.files[PAGE] = { schema: 2, taken: "2026-12-22T12:00:00", sheets: "2026-12-22T11:58:00", mods, texts, choices, places, rows, more, counts, kinds: {}, live: null, changes: [], stale: [], mod_on: false, mod_name: MODNAME,
    imports: [
      { mod: "Town Ledger", menu: "Ledger Menu", script: "TL_Menu", format: "json", files: [LEDGER], button: "Files > Load settings", on_load: false, keeps_missing: true, settings: 2, there: true },
      { mod: "Hearth and Home", menu: "Hearth", script: "HH_Menu", format: "fiss", files: ["skse/plugins/fiss/hearth.xml"], button: "Profile > Load", on_load: false, keeps_missing: false, settings: 14, there: false }] };
  S.files["state\\settings-updates.json"] = {
    updates: [{ mod: "Frost Armour Pack", from: "1.2", to: "2.0", when: "2026-12-21T19:00:00", added: ["mcmhelper:FrostArmour|fWarmth:Main"], added_count: 1,
      gone: [{ label: "Hood in snow", key: "Main.bHoodSnow", value: "1", now_id: "mcmhelper:FrostArmour|bHood:Main", now_label: "Hood up in the cold" }, { label: "Old fur look", key: "Main.bOldFur", value: "0", now_id: null, now_label: null }] }],
    left_over: [["Frost Armour Pack", FROST, "Main.bOldFur", "0"]] };

  const J = (o) => ({ exit_code: 0, stdout: JSON.stringify(o), stderr: "" });
  const opt = (a, k) => { const i = a.indexOf(k); return i < 0 ? null : a[i + 1]; };
  const rowOf = (ad, id) => ad.files[PAGE].rows.find((r) => r[0].toLowerCase() === String(id).toLowerCase());
  const previewOf = (a, ad) => {
    const p = ad.files[PAGE], r = rowOf(ad, a[2]), v = opt(a, "--value"), pl = p.places[r[5]], m = p.more[p.rows.indexOf(r)] || [], file = p.texts[r[6]], ini = pl.route === "game-ini";
    return { setting: r[0], mod: p.mods[r[1]], label: r[2], mark: pl.mark, taken: p.taken, file, key: r[7], from: r[8], old_value: r[8], new_value: v, where: ini ? "game-ini" : "own", target_mod: ini ? "your profile's game settings" : MODNAME,
      mod_on: p.mod_on, base: p.mods[r[1]], press: pl.press, sha: "ab12", notes: m[1] != null && (Number(v) < m[1] || Number(v) > m[2]) ? [`The menu goes from ${m[1]} to ${m[2]}. This value is outside.`] : [],
      refusal: r[7] === "Main.fRainAmount" && isNaN(v) ? "This setting is a number. Type a number." : null };
  };
  S.calls.push({ match: (a) => a[0] === "settings" && a[1] === "change" && !a.includes("--apply"), answer: (a, ad) => {
    if (!rowOf(ad, a[2])) return { exit_code: 1, stdout: "", stderr: `error: no setting '${a[2]}' on this list's page` };
    return J({ applied: false, preview: (ad.settingsPreview = previewOf(a, ad)) });
  } });
  const ledgerLine = (ad, id, kind, what) => { ad.files["ledger\\changes.jsonl"] = (ad.files["ledger\\changes.jsonl"] || "") + JSON.stringify({ id, when: "2026-12-22T12:10:00", kind, what, why: null, source: "user", files: [] }) + "\n"; };
  const json = (o) => ({ exit_code: 0, stdout: JSON.stringify(o, null, 2).split("\n") });
  S.writes.push({ write: true, match: (a) => a[0] === "settings" && a[1] === "change" && a.includes("--apply"), apply: (a, ad) => {
    if (ad.scenario === "busy") return { exit_code: 1, stdout: ["error: nothing written: ModOrganizer is running. Close MO2 and the game first."] };
    const v = ad.settingsPreview;
    if (!v || v.setting !== a[2] || v.new_value !== opt(a, "--value")) return { exit_code: 1, stdout: ["error: no preview yet of this change: run it without --apply first and look at it"] };
    const p = ad.files[PAGE], r = rowOf(ad, a[2]), k = String(p.changes.length + 1).padStart(2, "0"), ledger = "a7b2c3d4e5" + k;
    const c = { id: `20261222-1210${k}-ce${k}`, when: "2026-12-22T12:10:00", setting: v.setting, mod: v.mod, label: v.label, mark: v.mark, file: v.file, key: v.key, from: v.from, new_value: v.new_value, where: v.where, press: v.press,
      outcome: null, ledger_id: ledger, can_undo: true, why: "the old value comes back" };
    p.changes.unshift(c);
    r[8] = v.new_value;
    if (v.where === "own" && !p.mod_on) r[11] |= 2;
    ledgerLine(ad, ledger, "setting", `setting ${c.mod}: ${c.label} from ${c.from} to ${c.new_value} (${c.file}, ${c.key})`);
    return json({ applied: true, id: c.id, change: c, mod: MODNAME, mod_on: p.mod_on, read_back: [`${c.key} = ${c.new_value} in ${c.file}`, "every other setting in the file is as it was"] });
  } });
  // "since": SkyrimNet wrote the file after the change, so the undo asks once more and gives a code
  const since = (ad) => ad.scenario === "since";
  S.calls.push({ match: (a) => a[0] === "settings" && a[1] === "undo" && !a.includes("--apply"), answer: (a, ad) => {
    const c = ad.files[PAGE].changes.find((x) => x.id === a[2]);
    return c ? { exit_code: 0, stderr: "", stdout: `Preview: nothing has changed yet. Undo ${c.id}: ${c.mod}: ${c.label} goes back from ${c.new_value} to ${c.from}.\n  afterwards: ${ad.scenario === "lost" ? "the mod is off in MO2" : "the old value counts from the next game start"}${since(ad) ? "\n  LOOK FIRST: settings.yaml has changed since: SkyrimNet, another program or another page of Concord wrote it. Only this one setting goes back. Everything else in the file stays as it is now." : ""}\n  run it: concord settings undo ${c.id} --apply${since(ad) ? " --changed 0a1b2c3d4e5f" : ""}  (MO2 and the game closed)\n` }
      : { exit_code: 1, stdout: "", stderr: `error: no change ${a[2]} in this workspace ('concord settings changes' lists them)` };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "settings" && a[1] === "undo" && a.includes("--apply"), apply: (a, ad) => {
    if (since(ad) && opt(a, "--changed") !== "0a1b2c3d4e5f") return { exit_code: 1, stdout: ["error: nothing undone yet: settings.yaml has changed since"] };
    const c = ad.files[PAGE].changes.find((x) => x.id === a[2]);
    if (!c) return { exit_code: 1, stdout: [`error: no change ${a[2]} in this workspace`] };
    Object.assign(c, { outcome: "undone 2026-12-22T12:20:00", can_undo: false, why: "it was undone already" });
    const r = rowOf(ad, c.setting);
    r[8] = c.from;
    r[11] &= ~2;
    ledgerLine(ad, "a8b2c3d4e5f6", "revert", `undo setting change ${c.id}: ${c.mod}: ${c.label} back from ${c.new_value} to ${c.from}`);
    return { exit_code: 0, stdout: [`Undone ${c.id}: ${c.mod}: ${c.label} is back on ${c.from}.`, "  ledger entry a8b2c3d4e5f6"] };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "settings" && a[1] === "reapply" && a.includes("--apply"), apply: (a, ad) => {
    const p = ad.files[PAGE], done = p.stale.filter((x) => x.can_reapply);
    p.stale = p.stale.filter((x) => !x.can_reapply);
    ledgerLine(ad, "a9b2c3d4e5f6", "setting", `settings put into the new version of ${done.map((x) => x.mod).join(", ")}`);
    return json({ applied: true, files: done.map((x) => x.file), ledger_id: "a9b2c3d4e5f6", stale: p.stale });
  } });
  S.calls.push({ match: (a) => a[0] === "settings" && a[1] === "export", answer: () => J({ file: "C:\\Users\\you\\Documents\\Concord\\Frostfall Odyssey\\state\\my-settings.json", settings: 11, left_out: 1 }) });
  S.calls.push({ match: (a) => a[0] === "settings" && a[1] === "compare", answer: (a, ad) => {
    if (/broken/i.test(opt(a, "--file"))) return { exit_code: 1, stdout: "", stderr: "error: Concord cannot read this file as settings" };
    ad.files[CMP] = { schema: 2, name: "their settings.json", taken: "2026-12-22T12:15:00", what: "export", same: 7, different: [["config:" + RAIN + "#Main.fRainAmount", "1.0"], ["mcmhelper:FrostArmour|iStyle:Main", "1"], ["mcm:Quiet Camp Followers|Camp|Campfire size#0", "5"]],
      only_yours: ["gameini:Skyrim.ini#Display.fShadowDistance"], only_yours_count: 1, only_theirs: [{ mod: "Frost Armour Pack", label: "Hood in snow", value: "1", like_id: "mcmhelper:FrostArmour|bHood:Main", like_label: "Hood up in the cold" }], only_theirs_count: 1,
      mods_only_yours: ["Town Ledger"], mods_only_theirs: ["Snowy Paths"], files: 1, skipped: [] };
    return J({ what: "export", same: 7, different: 3, only_yours: 1, only_theirs: 1, files: 1, skipped: [], file: CMP });
  } });
  S.scenarios.old = (S.scenarios.old || []).concat((files) => { delete files[PAGE]; });
  S.scenarios.empty = (S.scenarios.empty || []).concat((files) => { [PAGE, "state\\settings-updates.json"].forEach((f) => delete files[f]); });
})(window.Concord);
