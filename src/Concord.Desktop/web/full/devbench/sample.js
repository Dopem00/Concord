// Sample data for the fake adapter (from disk only): `devbench status --json` and two exported test plans, one run
// before, in the CLI's own shapes (lane D). Names are made up.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const status = (f) => f.scenario === "empty"
    ? { installed: false, mod: null, config: null, server_on: true, ports: [8920], port_from: "default", game_running: false, game: null, answering: false, port: null, health: null, version: null, player_loaded: null, blocked_by: null, ready: false,
      say: "DevBench is not installed in this list: install it through Mod Organizer to run a test plan from here." }
    : { installed: true, mod: "DevBench", config: null, server_on: true, ports: [8920], port_from: "default", game_running: true, game: "SkyrimSE.exe", answering: true, port: 8920, health: { ok: true }, version: "1.42.0", player_loaded: true, blocked_by: null, overlays: ["BTPS Menu", "TrueHUD"], ready: true,
      say: "Ready: the game is running with a save loaded, and DevBench answers." };
  S.calls.push({ match: (a) => a[0] === "devbench" && a[1] === "status", answer: (a, f) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify(status(f), null, 2) }) });
  const steps = (n) => Array.from({ length: n }, (_, i) => ({ action: i ? "wait" : "console", params: i === 1 ? "{\"ref\":\"<speaker FormID>\"}" : "{}" }));
  S.files["state\\tests\\quiet-camp-wait.scenario.json"] = { id: "quiet-camp-wait", ready: true, status: "READY", steps: steps(4) };
  S.files["state\\tests\\quiet-camp-wait.run.json"] = { id: "quiet-camp-wait", plan: "state\\tests\\quiet-camp-wait.scenario.json", started: "2026-12-20 09:31:02", finished: "2026-12-20 09:31:40", port: 8920, devbench_version: "1.42.0", run_id: "r1",
    outcome: "step-failed", ok: false, steps_run: 3, total: 4, error: "step 3 failed", filled: { "speaker FormID": "0x0001A2B3" },
    steps: [{ index: 0, what: "console: coc QuietCampTest", ok: true, error: null, ms: 2100 }, { index: 1, what: "wait for the follower", ok: true, error: null, ms: 9000 },
      { index: 2, what: "the follower waits", ok: false, error: "the package did not start in 20 s", ms: 20000 }], proposed: "failed", log_lines: ["[QCF] wait package refused: in combat"] };
  S.files["state\\tests\\frost-hood-key.scenario.json"] = { id: "frost-hood-key", ready: false, status: "NOT READY: no expected result for step 2", steps: steps(2) };
  S.writes.push({ write: true, match: (a) => a[0] === "devbench" && a[1] === "run",
    apply: (a, f) => {
      const id = a[2], r = { id, outcome: "ran", ok: true, steps_run: 4, total: 4, error: null, finished: "2026-12-20 09:45:10", steps: [{ index: 0, what: "console: coc QuietCampTest", ok: true, error: null, ms: 1900 }] };
      f.files[`state\\tests\\${id}.run.json`] = r;
      return { exit_code: 0, stdout: [JSON.stringify(r)] };
    } });
  // test export: one plan per chosen bridge (a check: no token); f.noneChosen = nothing chosen for this list
  S.writes.push({ match: (a) => a[0] === "test" && a[1] === "export",
    apply: (a, f) => {
      // f.noRecords = the full check never ran here: the CLI's own line (MapContext.MissingMessage("records"))
      if (f.noRecords) return { exit_code: 1, stdout: ["error: 'concord records' has not run in this workspace yet - run 'concord records' (houseCARL reads the plugins; MO2 must have this workspace's profile selected)"] };
      if (f.noneChosen) return { exit_code: 0, stdout: ["nothing to export: no chosen bridge or Chronicle entry"] };
      f.files["state\\tests\\quiet-camp-wait.scenario.json"] = { id: "quiet-camp-wait", ready: true, status: "READY", steps: steps(4) };
      return { exit_code: 0, stdout: ["bridge quiet-camp-wait (READY) -> state\\tests\\quiet-camp-wait.scenario.json", "run with: concord devbench run ID"] };
    } });
  // records (the full check's houseCARL step): after it, test export finds the records
  S.writes.push({ match: (a) => a[0] === "records" && a.length === 1, apply: (a, f) => { f.noRecords = false; return { exit_code: 0, stdout: ["records: 1031 plugins"] }; } });
  S.scenarios.empty = (S.scenarios.empty || []).concat((files) => { Object.keys(files).filter((k) => k.startsWith("state\\tests\\")).forEach((k) => delete files[k]); });
})(window.Concord);
