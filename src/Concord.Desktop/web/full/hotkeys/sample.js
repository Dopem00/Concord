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
    free_keys: ["F7", "F8", "H", "J", "K", "L", "U", "Y", "Z", "Num 0", "Num 1", "Num 2", "Num 3", "Num 4", "Num 5", "Num 6", "Num 7", "Num 8", "Num 9"].map((k, i) => ({ code: 100 + i, name: k }))
  };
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
})(window.Concord);
