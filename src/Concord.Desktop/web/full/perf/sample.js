// Sample data for the fake adapter (from disk only): `perf status --json` and `perf explain` in the CLI's own shapes
// (lane E), on a made-up hybrid processor. The "nohc" scenario stands in for a processor with one kind of core.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  S.perf = { on: false };
  const base = { cpu: "Example Hybrid CPU", logical_processors: 24, helper_list: "C:\\Users\\you\\Tools\\Concord\\rules\\perf-helpers.json", helpers: 20, helpers_elevated_only: 1,
    games: ["SkyrimSE", "SkyrimVR"], log: "C:\\Users\\you\\AppData\\Local\\Concord\\perf\\perf.log" };
  const status = (f) => f.scenario === "lasso"
    // another tool already split the cores: the game on the fast ones, the helpers on the slow ones
    ? Object.assign({}, base, { active: true, mode: "affinity", why: "8 fast and 16 slow logical processors: affinity masks", fast: "0-7", slow: "8-23", fast_class: 1,
      state: "off", watcher: null, game: { name: "SkyrimSE", pid: 5151, cores: "0xFF", priority: "High" }, changed: null,
      arranged: { helpers: 3, priority: "High", text: "already arranged by something else (another tool, such as Process Lasso): the game runs only on the fast cores and the 3 helper program(s) running now only on the slow ones, so Performance mode would change nothing" } })
    : f.scenario === "nohc"
    ? Object.assign({}, base, { logical_processors: 16, active: false, mode: "none", why: "your CPU has one kind of core, this does nothing", fast: null, slow: null, fast_class: null, state: "off", watcher: null, game: null, changed: null })
    : Object.assign({}, base, { active: true, mode: "affinity", why: "8 fast and 16 slow logical processors: affinity masks", fast: "0-7", slow: "8-23", fast_class: 1,
      state: S.perf.on ? "on" : "off", watcher: S.perf.on ? { pid: 4242, since: "2026-12-20T09:40:00", elevated: false, until_exit: false } : null,
      game: S.perf.on ? { name: "SkyrimSE", pid: 5151, cores: "0xFF", priority: "High" } : null, changed: S.perf.on ? { game: true, helpers: 3 } : null });
  S.calls.push({ match: (a) => a[0] === "perf" && a[1] === "status", answer: (a, f) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify(status(f)) }) });
  S.calls.push({ match: (a) => a[0] === "perf" && a[1] === "explain", answer: () => ({ exit_code: 0, stderr: "", stdout: "Performance mode moves the game to the fast cores while it runs.\nIt changes nothing on disk.\nIt is not a guaranteed gain." }) });
  S.writes.push({ write: true, match: (a) => a[0] === "perf" && (a[1] === "on" || a[1] === "off" || a[1] === "ab"),
    apply: (a, f) => { if (a[1] !== "ab") S.perf.on = a[1] === "on"; if (a[1] === "ab") f.files["perf-ab"] = (f.files["perf-ab"] || "") + JSON.stringify({ arm: a[a.indexOf("--arm") + 1] }) + "\n";
      return { exit_code: 0, stdout: [a[1] === "on" ? "performance mode on: watcher pid 4242" : a[1] === "off" ? "performance mode off" : "written"] }; } });
})(window.Concord);
