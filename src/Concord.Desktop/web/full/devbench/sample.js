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
  // `bisect cell status --json` (lane concord_desktop_wave3_ui): CellBisect.ToJson in the CLI's snake_case. normal: round 3
  // of a search; "nohc": a finished one that found the plugin; "empty": none (the CLI's own refusal line, exit 1)
  const round = (number, phase, active, disabled, verdict, extra) => Object.assign({ number, phase, repeat: 0, active, disabled, testing: [], other: [], for_masters: [],
    why: "", verdict, recorded: verdict ? "2026-12-21T20:00:00" : undefined }, extra || {});
  const all = ["Riverwood Expanded.esp", "Snowy Paths.esp", "Roadside Inns.esp", "Greener Plains.esp", "Hearth Homes.esp", "Lantern Patch.esp"];
  const bisect = (finished) => ({
    version: 1, target: { name: "Riverwood", worldspace: "Tamriel", x: 5, y: -1, coc: "coc Riverwood", soak_seconds: 60, timeout_seconds: 300 },
    candidates: all, pinned: ["Old Lanterns.esm"], masters: {}, options: { clean_repeats: 1, confirm_final: true, timeout_is_crash: true, skip_baseline: false, skip_floor: false },
    status: finished ? "Isolated" : "InProgress", phase: finished ? "Done" : "Search", created: "2026-12-21T19:30:00", updated: "2026-12-21T20:40:00",
    search: finished ? [] : ["Roadside Inns.esp", "Greener Plains.esp", "Hearth Homes.esp"], kept: [], found: finished ? ["Roadside Inns.esp"] : [],
    eliminated: finished ? ["Riverwood Expanded.esp", "Snowy Paths.esp", "Greener Plains.esp", "Hearth Homes.esp", "Lantern Patch.esp"] : ["Riverwood Expanded.esp", "Snowy Paths.esp", "Lantern Patch.esp"],
    cleared: [], innocent: [], pending: finished ? undefined : round(4, "Search", ["Roadside Inns.esp", "Greener Plains.esp"], ["Riverwood Expanded.esp", "Snowy Paths.esp", "Hearth Homes.esp", "Lantern Patch.esp"], undefined),
    history: [round(1, "Baseline", all, [], "Crash"), round(2, "Floor", [], all, "Clean"), round(3, "Search", all.slice(0, 3), all.slice(3), "Clean", { note: "stayed 2 minutes" })]
      .concat(finished ? [round(4, "Search", ["Roadside Inns.esp"], all.filter((x) => x !== "Roadside Inns.esp"), "Crash"), round(5, "Confirm", ["Roadside Inns.esp"], all.filter((x) => x !== "Roadside Inns.esp"), "Crash")] : []),
    clean_streak: 0, next_repeat: 0, grouped: [], notes: ["Old Lanterns.esm stays on in every round: Lantern Patch.esp needs it"],
    result: finished ? { kind: "single", culprits: ["Roadside Inns.esp"], say: "Roadside Inns.esp crashes Riverwood on its own (confirmed)." } : undefined,
    progress: finished ? "Isolated: Roadside Inns.esp crashes Riverwood on its own (confirmed)." : "round 4: 2 of 6 plugins touching Riverwood (Tamriel 5,-1)",
    rounds_left: finished ? 0 : 3, say: finished ? "Roadside Inns.esp crashes Riverwood on its own (confirmed)." : "round 4: 2 of 6 plugins touching Riverwood (Tamriel 5,-1)" });
  S.writes.push({ write: true, match: (a) => a[0] === "bisect" && a[1] === "cell" && a[2] !== "status", apply: () => ({ exit_code: 0, stdout: ["round recorded"] }) });
  S.writes.push({ write: true, match: (a) => a[0] === "test" && a[1] === "record", apply: (a) => ({ exit_code: 0, stdout: [`${a[2]}: ${a[3]}`] }) });
  S.calls.push({ match: (a) => a[0] === "bisect" && a[1] === "cell" && a[2] === "status", answer: (a, f) => f.scenario === "empty"
    ? { exit_code: 1, stdout: "", stderr: "error: no cell bisect in C:\\Users\\you\\Games\\Frostfall Odyssey\\Concord\\Main playthrough\\state\\bisect\\cell.json: start one with concord bisect cell init --cell ID --candidates P1,P2,..." }
    : { exit_code: 0, stderr: "", stdout: JSON.stringify(bisect(f.scenario === "nohc"), null, 2) } });
  S.scenarios.empty = (S.scenarios.empty || []).concat((files) => { Object.keys(files).filter((k) => k.startsWith("state\\tests\\")).forEach((k) => delete files[k]); });
})(window.Concord);
