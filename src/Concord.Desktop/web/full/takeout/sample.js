// Sample data for the fake adapter (from disk only): `takeout MOD --json` with its file, in the CLI's own shapes (lane
// takeout). Made-up names, on the mods of switch/sample.js (loads after it): another plugin needs Riverside Village, Warm
// Lanterns leaves things, every other mod leaves nothing.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const SAVES = "state\\saves\\list.json";
  const LINE = { nothing: "Nothing found in the save.", leaves: "Leaves these things behind.", "do-not": "Do not just turn it off: the game's start or other mods use it. The reasons are below.",
    none: "No save was read, so there is no answer about a save. What the list shows is below." };
  const save = (o) => Object.assign({ file: "Save 212 - Lydia.ess", written: "2026-12-21T20:15:00", opened: true, complete: true, plugins: [], made_without: "unknown", scripts: [],
    scripts_only_listed: [], quests: [], items: [], changed: [], mentioned: 0, others_scripts: [], storage_values: 0, storage_bytes: 0, blocks: [], found: false }, o);
  const report = (mod, answer, o) => Object.assign({ mod, taken: "2026-12-22T09:00:00", enabled: true, answer, answer_line: LINE[answer], blockers: [], plugins: [], needs: [], leans: [],
    patches_by_name: [], replaced: [], gone: [{ name: "textures", count: 14, examples: ["textures/lights/lantern01.dds"] }], lines: [], lines_total: 0, save: save({}), not_read: [],
    not_checked: ["Changes the mod made to things of the game itself."] }, o);
  const own = (name) => ({ plugins: [{ name, active: true, leaves: true }] });

  function answer(mod) {
    if (mod === "Riverside Village") return report(mod, "do-not", Object.assign(own("Riverside Village.esp"), {
      blockers: ["The game does not start while a plugin's master is missing, and Village Clutter 10.esp needs Riverside Village.esp. Switch that plugin off too."],
      needs: [{ plugin: "Village Clutter 10.esp", mod: "Village Clutter Part 10", needs: ["Riverside Village.esp"], kind: "plugin" }],
      save: save({ plugins: ["Riverside Village.esp"], made_without: "no", found: true, quests: [{ kind: "quests", count: 1, names: ["The Lost Ferry"] }] }) }));
    if (mod === "Warm Lanterns") return report(mod, "leaves", Object.assign(own("Warm Lanterns.esp"), {
      lines: [{ file: "Lantern Oil_DISTR.ini", mod: "Village Clutter Part 1", line: 4, text: "Item = 0x801~Warm Lanterns.esp|NONE", names: "Warm Lanterns.esp" }], lines_total: 1,
      save: save({ plugins: ["Warm Lanterns.esp"], made_without: "no", found: true, mentioned: 3,
        scripts: [{ name: "WL_LanternScript", used: 12, running: 1, waiting: 2, paused: 0 }], items: [{ kind: "lights and torches", count: 2, names: ["Blue Lantern", "Old Lantern"] }] }) }));
    return report(mod, "nothing", {});
  }

  S.files[SAVES] = S.files[SAVES] || { saves: [{ file: "Save 212 - Lydia.ess", number: 212, character: "Lydia", level: 31, location: "Whiterun" },
    { file: "Save 211 - Lydia.ess", number: 211, character: "Lydia", level: 31, location: "Riverwood" }] };
  S.calls.push({ match: (a) => a[0] === "saves" && a[1] === "list", answer: (a, ad) => ad.scenario === "empty"
    ? { exit_code: 1, stdout: "", stderr: "error: no save (.ess) in C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition\\Saves" }
    : { exit_code: 0, stderr: "", stdout: "2 save(s), newest first" } });
  // a read that runs as a job: no token
  S.writes.push({ match: (a) => a[0] === "takeout", apply: (a, ad) => {
    const m = ((ad.files["state\\mo2-list.json"] || {}).mods || []).find((x) => x.name === a[1]);
    if (!m) return { exit_code: 1, stdout: [`error: no mod '${a[1]}' in this profile`] };
    const r = answer(m.name), file = `state\\takeout\\${m.name.replace(/[<>]/g, "_")}.json`;
    r.enabled = m.on;
    if (!m.on && r.plugins.length) Object.assign(r.save, { plugins: [], made_without: "yes" });
    if (a.includes("--no-save")) { r.answer = r.answer === "do-not" ? r.answer : "none"; r.answer_line = LINE[r.answer]; delete r.save; }
    ad.files[file] = r;
    return { exit_code: 0, stdout: [JSON.stringify({ mod: r.mod, enabled: r.enabled, answer: r.answer, answer_line: r.answer_line, blockers: r.blockers, not_read: 0, can_clean: true,
      file: "C:\\Users\\you\\Games\\Concord\\" + file })] };
  } });
})(window.Concord);
