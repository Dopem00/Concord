// Sample data for the fake adapter (made-up mods; real infrastructure names only), from disk only. Shapes: what
// `which --conflicts` writes (conflicts.jsonl rows, conflicts.summary.json) and the rows of `which PATH --out`.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const rows = [
    { path: "meshes/architecture/riverwood/rwtavern01.nif", real: true, unknown: false,
      copies: [{ layer: "Skyrim.esm", loose: false, archive: "Skyrim - Meshes0.bsa" }, { layer: "Riverwood Expanded", loose: true }, { layer: "Better Hearth Lighting", loose: true }] },
    { path: "textures/armor/frost/cuirass_n.dds", real: true, unknown: false,
      copies: [{ layer: "Unofficial Skyrim Special Edition Patch", loose: false, archive: "Unofficial Skyrim Special Edition Patch.bsa" }, { layer: "Frost Armour Pack", loose: true }] },
    { path: "meshes/architecture/riverwood/rwmill01.nif", real: true, unknown: false,
      copies: [{ layer: "Riverwood Expanded", loose: true }, { layer: "Better Hearth Lighting", loose: true }] },
    { path: "textures/landscape/roads/road01.dds", real: true, unknown: false,
      copies: [{ layer: "Riverwood Expanded", loose: true }, { layer: "Northern Roads Overhaul", loose: true }] },
    { path: "scripts/ski_configbase.pex", real: false, unknown: false,
      copies: [{ layer: "SkyUI", loose: false, archive: "SkyUI_SE.bsa", same_as_winner: false }, { layer: "MCM Helper", loose: true }] },
    { path: "interface/translations/frostarmour_english.txt", real: false, unknown: false,
      copies: [{ layer: "Frost Armour Pack", loose: true, same_as_winner: true }, { layer: "Frost Armour Pack - Patch Hub", loose: true }] },
    { path: "meshes/terrain/tamriel/tamriel.4.0.0.btr", real: false, unknown: true,
      copies: [{ layer: "Northern Roads Overhaul", loose: true }, { layer: "Better Hearth Lighting", loose: true }] }
  ];
  S.files["state\\conflicts.jsonl"] = rows.map((r) => JSON.stringify(r)).join("\n") + "\n";
  // which --conflicts' own summary (concord-conflicts-summary/1)
  S.files["state\\conflicts.summary.json"] = { format: "concord-conflicts-summary/1", taken: "2026-12-20T09:21:00", under: null, mod: null, paths: 18422, differ: 2911, identical: 15391, unknown: 120, mods_involved: 64,
    pairs: [{ winner: "Better Hearth Lighting", loser: "Riverwood Expanded", own_archive: false, paths: 214 }, { winner: "Frost Armour Pack", loser: "Unofficial Skyrim Special Edition Patch", own_archive: false, paths: 96 },
      { winner: "Northern Roads Overhaul", loser: "Riverwood Expanded", own_archive: false, paths: 41 }], notes: [], rows_file: "C:\\Users\\you\\Concord\\state\\conflicts.jsonl" };
  S.files["state\\conflicts.md"] = "# Which mod wins\n";

  const WHICH = {
    "scripts/ski_configbase.pex": { path: "scripts/ski_configbase.pex", winner: "MCM Helper", loose: true, archive: null, providers: ["SkyUI [SkyUI_SE.bsa]", "MCM Helper"] },
    "meshes/architecture/riverwood/rwtavern01.nif": { path: "meshes/architecture/riverwood/rwtavern01.nif", winner: "Better Hearth Lighting", loose: true, archive: null,
      providers: ["Skyrim.esm [Skyrim - Meshes0.bsa]", "Riverwood Expanded", "Better Hearth Lighting"] }
  };
  const norm = (p) => p.toLowerCase().replace(/\\/g, "/");
  // `which PATH --json` (W2): the "old" scenario is a Concord without it, so the page falls back to --out
  S.calls.push({ match: (a, f) => a[0] === "which" && a[2] === "--json" && f.scenario !== "old",
    answer: (a) => ({ exit_code: 0, stdout: JSON.stringify(WHICH[norm(a[1])] || { path: norm(a[1]), winner: null, loose: false, archive: null, providers: [] }), stderr: "" }) });
  S.calls.push({ match: (a) => a[0] === "which" && a[2] === "--out",
    answer: (a, f) => { f.files["state\\" + a[3]] = JSON.stringify(WHICH[norm(a[1])] || { path: norm(a[1]), winner: null, loose: false, archive: null, providers: [] }) + "\n"; return { exit_code: 0, stdout: "", stderr: "" }; } });
  S.calls.push({ match: (a) => a[0] === "which" && a[2] === "--json", answer: () => ({ exit_code: 1, stdout: "", stderr: "error: unknown option --json" }) });

  S.scenarios.old = (S.scenarios.old || []).concat((files) => { delete files["state\\conflicts.summary.json"]; });
  S.scenarios.empty = (S.scenarios.empty || []).concat((files) => { delete files["state\\conflicts.summary.json"]; delete files["state\\conflicts.jsonl"]; });
})(window.Concord);
