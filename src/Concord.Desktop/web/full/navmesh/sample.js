// Sample data for the fake adapter (from disk only): state\navmesh\report.json and preflight.json in the CLI's own shapes
// (concord-navmesh-report/1, concord-navmesh-preflight/1) and plan-nvpp.json (`navmesh plan nvpp`), on a made-up list.
// "empty" has none of them (not checked yet); "nohc" stands in for a list whose base game could not be read (nothing
// netted out) and that has no route plan yet.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const W = (p, m) => ({ Plugin: p, Meshes: m });
  S.files["state\\navmesh\\report.json"] = {
    format: "concord-navmesh-report/1", taken: "2026-12-21T16:10:00", plugins: 812, navmeshes: 21480, score: 58, verdict: "needs work",
    parts: [
      { Name: "problems that can crash the game", Count: 3, Lost: 4.6, Max: 35 },
      { Name: "broken links", Count: 22, Lost: 2.9, Max: 15 },
      { Name: "places where people walk oddly or stop", Count: 640, Lost: 8.9, Max: 25 },
      { Name: "long-distance routes through broken ground", Count: 24, Lost: 3.6, Max: 15 }],
    counts: { crash: 3, bad: 22, path: 640, minor: 410, info: 90 }, nvpp_broken: 24, nvpp_total: 100,
    spots: [
      { Place: "Tamriel 4..7, -5..-3", World: "Tamriel", Area: "PlainsFarmstead", Box: [4, 7, -5, -3], Weight: 410, Findings: 38, Worst: "path",
        Problems: [{ Code: "H.overlap", Count: 21, Words: "places where two navmeshes cover the same ground, so people may walk oddly or stop", Sev: "path" },
          { Code: "C.into_retired", Count: 9, Words: "joins into navmeshes a mod sank below the ground", Sev: "path" },
          { Code: "G.doubled", Count: 8, Words: "doors, map markers or travel spots standing on doubled ground", Sev: "path" }],
        Winners: [W("Greener Plains.esp", 31), W("Roadside Inns.esp", 12), W("Skyrim.esm", 7)],
        Rebake: { Cells: 12, Meshes: 54, Replaces: [W("Greener Plains.esp", 31), W("Skyrim.esm", 23)], Doors: 18, NeighbourCells: 14, PreferredPaths: 11,
          WouldBake: 10, LeftOut: 2, LeftOutWhy: ["1 cell: it has a door or gate that opens and closes the ground (an enable/disable portal); the generator never rebuilds those",
            "1 cell: a neighbouring navmesh that stays as it is already has a fault where they meet"], Note: null },
        Ids: ["H-00003", "H-00007", "C-00102", "G-00044"] },
      { Place: "Mill House Cellar [0A1B2C:Hearth Homes.esp]", World: "Mill House Cellar [0A1B2C:Hearth Homes.esp]", Area: null, Box: null, Weight: 200, Findings: 2, Worst: "crash",
        Problems: [{ Code: "E.no_nvmi", Count: 2, Words: "navmeshes missing from the game's navmesh list, which can crash the game", Sev: "crash" }],
        Winners: [W("Hearth Homes.esp", 2)], Rebake: null, Ids: ["E-00012", "E-00013"] }],
    families: ["Greener Plains.esp retire undone (Tamriel 4..7, -5..-3): 21 overlaps"], baseline: true, baseline_note: null };
  S.files["state\\navmesh\\preflight.json"] = {
    format: "concord-navmesh-preflight/1", taken: "2026-12-21T16:12:00", world: "Tamriel", asked: 18, bake: 15, left_out: 3, voxel_height: 4,
    notes: ["not checked here: whether the generator finds walkable ground at each door (that needs its own candidate cache)"],
    cells: [{ x: 4, y: -8, cell: "0096B6:Skyrim.esm", bake: false, why: [{ code: "door_disabled", words: "a door on it is switched off at the start (its building is not built yet), so there is no ground at it", evidence: "door 047BE2:Hearth Homes.esp in cell 4,-8", action: "leave out this cell" }] },
      { x: 4, y: -7, cell: "009697:Skyrim.esm", bake: false, why: [{ code: "traversal", words: "it has a door or gate that opens and closes the ground (an enable/disable portal); the generator never rebuilds those", evidence: "navmesh 10F9A1:Skyrim.esm has an enable/disable portal", action: "leave out" }] },
      { x: 3, y: -8, cell: "0096B7:Skyrim.esm", bake: false, why: [{ code: "neighbour_bad_mesh", words: "a neighbouring navmesh that stays as it is already has a fault where they meet", evidence: "triangle 60 edge 1 adjacency (to 303 not reciprocal)", action: "leave out" }] },
      { x: 3, y: -9, cell: "0096B8:Skyrim.esm", bake: true, why: [] }] };
  // `navmesh plan nvpp` (state\navmesh\plan-nvpp.json, NavPlan.Nvpp's rows in the CLI's own key case)
  S.files["state\\navmesh\\plan-nvpp.json"] = {
    kind: "nvpp_rebuild", record: "NAVI 012FB4:Skyrim.esm (override with NVER + NVPP only; NVMI merge per entry stay untouched)",
    load_after: "Greener Plains.esp", nvpp_winner_now: "Roadside Inns.esp", nver_hex: "0C000000",
    hubs: [["0A0B01:Skyrim.esm", 0], ["0A0B02:Skyrim.esm", 1], ["0B1C03:Greener Plains.esp", 2], ["0A0B04:Skyrim.esm", 3]],
    hub_replacements: [{ Old: "0A0B03:Skyrim.esm", State: "Retired", New: "0B1C03:Greener Plains.esp", NewWinner: "Greener Plains.esp", Distance: 412 }],
    paths: [["0A0B01:Skyrim.esm", "0A0B02:Skyrim.esm"], ["0A0B02:Skyrim.esm", "0B1C03:Greener Plains.esp"], ["0B1C03:Greener Plains.esp", "0A0B04:Skyrim.esm"]],
    rows: [{ From: "0A0B01:Skyrim.esm", To: "0A0B02:Skyrim.esm", Mode: "strict", Len: 40, BaseLen: 38, SharedWithBase: 36, BaseProblems: 0, OneWayHops: [] },
      { From: "0A0B02:Skyrim.esm", To: "0B1C03:Greener Plains.esp", Mode: "portal-only", Len: 22, BaseLen: 20, SharedWithBase: 12, BaseProblems: 1, OneWayHops: ["0B1C07:Greener Plains.esp"] },
      { From: "0B1C03:Greener Plains.esp", To: "0A0B04:Skyrim.esm", Mode: "strict", Len: 31, BaseLen: 0, SharedWithBase: 0, BaseProblems: 0, OneWayHops: [] }],
    unreachable: ["0A0B04:Skyrim.esm -> 0A0B09:Skyrim.esm"], verify_problems: [] };
  S.calls.push({ match: (a) => a[0] === "navmesh", answer: () => ({ exit_code: 0, stderr: "", stdout: "navmesh: sample" }) });
  // the pre-flight and the route plan are checks (no token): the run writes their files as the CLI does
  S.writes.push({ match: (a) => a[0] === "navmesh" && (a[1] === "preflight" || a[1] === "plan" || a[1] === "check"), apply: () => ({ exit_code: 0, stdout: ["navmesh: sample"] }) });
  S.scenarios.empty = (S.scenarios.empty || []).concat((files) => {
    delete files["state\\navmesh\\report.json"]; delete files["state\\navmesh\\preflight.json"]; delete files["state\\navmesh\\plan-nvpp.json"];
  });
  S.scenarios.nohc = (S.scenarios.nohc || []).concat((files) => {
    const r = files["state\\navmesh\\report.json"];
    if (r) { r.baseline = false; r.baseline_note = "no base-game plugin with navmeshes was read in this list (Skyrim.esm missing or unreadable)"; r.nvpp_broken = 0; }
    delete files["state\\navmesh\\plan-nvpp.json"];
  });
})(window.Concord);
