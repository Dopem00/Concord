// The fake adapter: the sample workspace (data/sample.js) behind the same interface as the bridge, for development,
// page tests and screenshots. Scenarios (?scenario=):
//   normal  the sample list after a full check
//   empty   a new workspace: init ran, no check yet (every card says "not checked yet")
//   error   every card's file is damaged and the last check failed (the error panel per DESIGN 4.7)
//   greyed  tools missing: houseCARL, Crash Logger, ReSaver++, SKSE; Internet = Never with no update answers yet
// ?speed= makes the fake jobs faster (tests) or freezes them (0, screenshots). ?set=key:value,... overrides settings.
// Nothing here touches the disk or the network.
window.Concord = window.Concord || {};
(function (C) {
  const clone = (x) => JSON.parse(JSON.stringify(x));
  // the sample's day with the clock's time, so "Finished today" matches the page's day (main.js app.now)
  const sampleNow = () => C.SAMPLE.NOW.slice(0, 11) + new Date().toTimeString().slice(0, 8);
  const MAIN_FILES = ["state\\crashes.json", "state\\skse-dlls.json", "state\\saves\\list.json", "state\\hccheck.json", "state\\updates-plan.json"];

  function filesFor(scenario) {
    const f = clone(C.SAMPLE.files);
    const setup = f["state\\setup.json"];
    const row = (id) => setup.checks.find((c) => c.id === id);
    if (scenario === "empty") {
      for (const k of Object.keys(f)) if (k.startsWith("state\\") && k !== "state\\setup.json") delete f[k];
    } else if (scenario === "greyed") {
      // the row as Preflight writes it since 0.2.0 (houseCARL recommended, not required): "info" + "not found", not "missing"
      Object.assign(row("housecarl"), { status: "info", detail: "not found", fix: "houseCARL not found. Download houseCARL from its Nexus page (https://www.nexusmods.com/skyrimspecialedition/mods/181738) and drop the zip on Concord's window, or point Concord at it with concord tools set housecarl <path>" });
      Object.assign(row("crash_logger"), { status: "info", detail: "no crash logger found in this profile" });
      setup.taken = "2026-12-20T09:30:00";   // after the sample's log check, which still found one
      Object.assign(row("skse"), { status: "missing", detail: "no skse64_loader.exe in the game folder" });
      delete f["state\\hccheck.json"];
      delete f["state\\crashes.json"];
      delete f["state\\skse-dlls.json"];
      delete f["state\\updates-plan.json"];
    }
    return f;
  }

  class FakeAdapter {
    constructor(opts) {
      this.kind = "fake";
      this.scenario = (opts && opts.scenario) || "normal";
      this.speed = opts && opts.speed != null && !isNaN(opts.speed) ? opts.speed : 1;
      this.files = filesFor(this.scenario);
      this.handlers = {};
      this.jobList = [];
      this.tokens = new Map();
      this.nextJob = 1;
      this.opened = [];          // what openFolder / openFile / openExternal were asked (tests read it)
      this.clipboard = null;
      this.prefs = clone(C.SAMPLE.settings);
      if (this.scenario === "greyed") this.prefs.internet = "never";
      const set = new URLSearchParams(location.search).get("set");
      if (set) for (const kv of set.split(",")) {
        const i = kv.indexOf(":"), k = kv.slice(0, i), v = kv.slice(i + 1);
        this.prefs[k] = v === "1" || v === "true" ? true : v === "0" || v === "false" ? false : v;
      }
      this.seedJobs();
      // web B's commands and host extras (pickFolder, pickTool, clearTool, useWorkspace, openToolsFolder, simulateDrop)
      if (C.SAMPLE_B) C.SAMPLE_B.adapterExtras(this);
    }

    seedJobs() {
      const t = (hm) => C.SAMPLE.NOW.slice(0, 11) + hm + ":00";
      const done = (title, args, at, secs) => ({ id: "j" + this.nextJob++, title, state: "done", started: t(at), ended: t(at), exit_code: 0,
        steps: [{ id: args[0], label: title, args, state: "done", done: 1, total: 1, elapsed_s: secs }], log: [], stdout: [] });
      if (this.scenario === "empty") return;
      this.jobList.push(done("Crashes and known fixes", ["crashes"], "09:13", 6));
      this.jobList.push(done("Updates (asked Nexus)", ["updates", "plan"], "09:30", 48));
      const failed = { id: "j" + this.nextJob++, title: "Newest save", state: "failed", started: t("09:35"), ended: t("09:35"), exit_code: 1,
        steps: [{ id: "saves", label: "Newest save", args: ["saves"], state: "failed", done: 0, total: 1, elapsed_s: 1, exit_code: 1 }],
        log: [], stdout: [], error: { exit_code: 1, first_line: "Save 212 - Aela  Whiterun  04.12.33.ess: ERROR the file is in use by another process (SkyrimSE.exe)", tail: ["concord saves  exit 1"] } };
      this.jobList.push(failed);
      if (this.scenario === "error") {
        this.jobList.push({ id: "j" + this.nextJob++, title: "Plugin check", state: "failed", started: t("09:38"), ended: t("09:38"), exit_code: 1,
          steps: [{ id: "hccheck", label: "Every plugin checked (houseCARL)", args: ["hccheck"], state: "failed", done: 0, total: 1, elapsed_s: 2, exit_code: 1 }],
          log: [], stdout: [], error: { exit_code: 1, first_line: "error: houseCARL reads the profile MO2 has selected ('Testing'), but this workspace is for 'Main playthrough' - select 'Main playthrough' in MO2 and run this again", tail: [] } });
      }
      if (this.scenario === "normal") {
        // a check that is running now (frozen with ?speed=0, for the Running page and the Home toast)
        this.startJob({ title: "Full check", steps: [
          { id: "extract", label: "Reading the list (mods, files, archives)", args: ["extract", "--offline"] },
          { id: "crashes", label: "Crashes and known fixes", args: ["crashes"] },
          { id: "dlls", label: "SKSE plugins for 1.6.1170", args: ["dlls"] },
          { id: "records", label: "Plugin records through houseCARL", args: ["records"] },
          { id: "hccheck", label: "Every plugin checked (houseCARL)", args: ["hccheck"] },
          { id: "saves", label: "Newest save", args: ["saves"] }] }, { offline: true }, { at: 3, of: 1031, done: 660 });
      }
    }

    emit(event, data) { (this.handlers[event] || []).forEach((h) => { try { h(data); } catch (e) { console.error(e); } }); }

    async info() {
      const ws = this.files["workspace.json"];
      return { app: "fake", concord: { version: ws.concord_version, found: true }, capabilities: [], workspace: this.scenario === "fresh" ? null : clone(this.prefs.workspace), settings: clone(this.prefs) };
    }

    async read(path) {
      if (this.scenario === "error" && MAIN_FILES.includes(path))
        return Promise.reject({ code: "damaged", message: `${path} is damaged: '}' is invalid after a value (line 41, byte 2290)` });
      if (/\.\.|^[a-z]:/i.test(path)) return Promise.reject({ code: "outside", message: "only files inside the workspace can be read" });
      const v = this.files[path];
      return v === undefined || typeof v === "string" ? (v === undefined ? null : JSON.parse(v)) : clone(v);
    }

    async readText(path) {
      const v = this.files[path];
      return v === undefined ? null : typeof v === "string" ? v : JSON.stringify(v, null, 2);
    }

    async list(dir, opts) {
      const pre = dir.replace(/\\$/, "") + "\\";
      if (opts && opts.folders) {
        const subs = [...new Set(Object.keys(this.files).filter((k) => k.startsWith(pre) && k.slice(pre.length).includes("\\")).map((k) => k.slice(pre.length).split("\\")[0]))];
        return subs.sort().map((name) => ({ name, folder: true })).concat(await this.list(dir));
      }
      return Object.keys(this.files).filter((k) => k.startsWith(pre) && !k.slice(pre.length).includes("\\"))
        .map((k) => ({ name: k.slice(pre.length), bytes: JSON.stringify(this.files[k]).length, modified: C.SAMPLE.NOW }));
    }

    async call(args) {
      if (C.SAMPLE_B && C.SAMPLE_B.handles(args)) return C.SAMPLE_B.call(args, this);
      const key = args.join(" ");
      if (key === "status --json") {
        const s = clone(C.SAMPLE.calls[key]);
        if (this.scenario === "empty") Object.assign(s, { mods: 0, plugins: 0, paths: 0, archives: 0, steps: [], next: ["inventory", "extract", "crashes", "dlls", "saves", "records", "hccheck", "loot"] });
        return { exit_code: 0, outcome: "ok", stdout: JSON.stringify(s), stderr: "" };
      }
      if (C.SAMPLE.calls[key]) return { exit_code: 0, outcome: "ok", stdout: JSON.stringify(C.SAMPLE.calls[key]), stderr: "" };
      // the logging check's Papyrus step, as LoggingCheck.Guide prints it (Concord writes no INI)
      if (args[0] === "logs" && args[1] === "fix") {
        const on = args[2] === "papyrus-on";
        return { exit_code: 0, outcome: "ok", stderr: "", stdout: [`what to set (Concord changes nothing): concord logs fix ${args[2]}`,
          `  Papyrus logging ${on ? "ON while you hunt a script problem (logging, tracing, line numbers)" : "OFF (logging, tracing, line numbers, profiling)"}`,
          `  with the game closed, open ${C.SAMPLE.ROOT.replace(/\\Concord\\.*$/, "")}\\profiles\\Default\\Skyrim.ini and set these lines (add the ones that are not there):`,
          "      [Papyrus]", `      bEnableLogging=${on ? 1 : 0}`, `      bEnableTrace=${on ? 1 : 0}`, `      bLoadDebugInformation=${on ? 1 : 0}`, "      bEnableProfiling=0",
          "  Mod Organizer's INI Editor (Tools menu) opens the same file for this profile",
          "  Concord does not change your INI files itself; Check again reads them again"].join("\r\n") };
      }
      const line = `error: unknown command '${args[0]}' - 'concord help' lists them`;
      return { exit_code: 1, outcome: "failed", stdout: "", stderr: line, error_line: line, error_key: "unknown-command" };
    }

    // the host's rule (CommandPolicy.NeedsToken), the part the slim pages use: these run only with a confirm token
    static isWrite(args) {
      const bare = args.slice(1).filter((a) => !a.startsWith("--"));
      const subs = { crashes: ["verdict"], saves: ["clean"], ledger: ["record", "import"], ignore: ["add", "remove"] };
      if (args[0] === "updates") return bare[0] !== "plan";
      // as the host's CommandPolicy: connect writes unless it only shows (--dry-run / --print); tools set / forget write
      if (args[0] === "connect") return !args.some((a) => a === "--dry-run" || a === "--print");
      if (args[0] === "tools") return bare.length > 0 && bare[0] !== "list" && bare[0] !== "newer" && !args.includes("--dry-run");
      return (subs[args[0]] || []).some((w) => bare.includes(w));
    }

    async run(plan, opts) {
      const o = opts || {};
      for (const s of plan.steps) {
        if (!FakeAdapter.isWrite(s.args)) continue;
        const t = o.tokens && o.tokens[s.id];
        if (!t || this.tokens.get(t) !== s.args.join("\u0000")) return Promise.reject({ code: "needs-confirm", message: `'concord ${s.args[0]}' changes something; it runs only from its confirm dialog` });
        this.tokens.delete(t);
      }
      return { job_id: this.startJob(plan, { offline: !o.online }).id };
    }

    startJob(plan, opts, frozenAt) {
      const job = { id: "j" + this.nextJob++, title: plan.title, state: "running", started: sampleNow(), offline: !!opts.offline,
        steps: plan.steps.map((s) => ({ id: s.id, label: s.label, args: s.args, state: "wait", done: 0, total: 0, elapsed_s: 0 })), log: [], stdout: [] };
      this.jobList.push(job);
      if (frozenAt) {
        job.steps.forEach((s, i) => {
          if (i < frozenAt.at) Object.assign(s, { state: "done", done: 1, total: 1, elapsed_s: [38, 6, 4][i] || 5 });
          else if (i === frozenAt.at) Object.assign(s, { state: "running", done: frozenAt.done, total: frozenAt.of, elapsed_s: 44 });
        });
        job.log.push("[    1.9s] virtual Data: 412,806 paths", "[    2.6s] fingerprinted 1000/1248 mods", "[   38.1s] extract: 1248 mods, 1240 cached, 8 read again", "[   44.0s] records: 660/1031 plugins");
      }
      this.tick(job);
      return job;
    }

    tick(job) {
      if (this.speed <= 0) return;
      job.timer = setTimeout(() => {
        if (job.state !== "running") return;
        const s = job.steps.find((x) => x.state === "running") || job.steps.find((x) => x.state === "wait");
        if (!s) { this.finish(job, "done"); return; }
        if (s.state === "wait") { s.state = "running"; s.total = s.id === "records" || s.id === "hccheck" ? 1031 : 10; s.done = 0; }
        s.done = Math.min(s.total, s.done + Math.ceil(s.total / 4));
        s.elapsed_s += 1;
        job.log.push(`[${String(job.log.length + 1).padStart(6)}.0s] ${s.id}: ${s.done}/${s.total}`);
        if (s.done >= s.total) {
          s.state = "done";
          if (s.args[0] === "saves" && s.args[1] === "clean") {
            const name = s.args[2];
            const out = `${C.SAMPLE.ROOT}\\staging\\saves-clean\\${String(name).split("_")[0] || name}-20261220-094512\\Cleaned_${name}.ess`;
            job.stdout.push(`cleaned copy: ${out}`, "  before: 41 suspended stacks, 12 active scripts", "  after:  0 suspended stacks, 12 active scripts",
              `  the original ${name}.ess was not changed (sha256 checked); log clean.log`);
          }
          if (s.args[0] === "crashes" && s.args[1] === "verdict") this.applyVerdict(s.args[2], s.args[3]);
          if (s.args[0] === "tools" && /^(install|get|update|back)$/.test(s.args[1] || "") && C.SAMPLE_B) job.stdout.push(C.SAMPLE_B.installed(s.args));
          this.emit("changed", { paths: ["state\\"] });
        }
        this.emit("job", { job: this.view(job) });
        this.tick(job);
      }, 150 / this.speed);
    }

    // what `crashes verdict N v` changes in the notes, so the card shows it after the run
    applyVerdict(num, v) {
      const c = this.files["state\\crashes.json"];
      const g = c && c.groups.find((x) => String(x.number) === String(num));
      if (g) { g.verdict = v === "open" ? undefined : v; g.reopened = false; delete g.came_back_say; }
    }

    finish(job, state) {
      clearTimeout(job.timer);
      job.state = state;
      job.ended = sampleNow();
      job.exit_code = state === "done" ? 0 : state === "stopped" ? 130 : 1;
      if (state === "stopped") job.steps.forEach((s) => { if (s.state === "running") s.state = "stopped"; else if (s.state === "wait") s.state = "skipped"; });
      this.emit("job", { job: this.view(job) });
    }

    view(job) { const { timer, ...rest } = job; return clone(rest); }
    async jobs() { return this.jobList.map((j) => this.view(j)); }
    // the host's runs.current busy line (tests set fake.busyLine)
    async busy() { return this.busyLine || null; }
    async stop(id) { const j = this.jobList.find((x) => x.id === id); if (j && j.state === "running") this.finish(j, "stopped"); return { ok: true }; }
    async token(args) {
      if (!FakeAdapter.isWrite(args)) return Promise.reject({ code: "not-a-write", message: "this command needs no confirm; run it directly" });
      const t = "fake-" + Math.random().toString(36).slice(2);
      this.tokens.set(t, args.join("\u0000"));
      return { token: t, argv: args };
    }
    async openFolder(path) { this.opened.push(["folder", path]); return { ok: true }; }
    async openFile(path) { this.opened.push(["file", path]); return { ok: true }; }
    async openExternal(url) { this.opened.push(["url", url]); return { ok: true }; }
    async copyText(text) { this.clipboard = text; return { ok: true }; }
    async settings() { return clone(this.prefs); }
    async setSetting(key, value) {
      // as the host: one row skipped or brought back
      if (key === "skip") this.prefs.skipped = (this.prefs.skipped || []).filter((x) => x !== value.row).concat(value.on ? value.row : []);
      else this.prefs[key] = value;
      this.emit("settings", { settings: clone(this.prefs) });
      return clone(this.prefs);
    }
    async routeDrop(dropId, target) { return { ignored: target === "none" }; }
    on(event, handler) {
      (this.handlers[event] = this.handlers[event] || []).push(handler);
      return () => { this.handlers[event] = (this.handlers[event] || []).filter((h) => h !== handler); };
    }
  }

  C.FakeAdapter = FakeAdapter;
})(window.Concord);
