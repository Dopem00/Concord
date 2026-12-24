// LOCAL STAND-IN: replace with web A's on merge (web/js/core/fake-adapter.js). A fake adapter with web A's interface
// (web/js/core/adapter.js lists it) for the full-version pages: a made-up workspace held in memory, read-only commands
// answered from registered handlers, write runs that change the made-up files, and the window's own settings in
// localStorage. Sample data comes from each page folder's sample.js (C.fullSample). Made-up names only.
//
// Scenarios (?scenario=): normal | nohc (houseCARL not installed) | empty (no state files yet) | old (a Concord without
// the summary files the full pages prefer: the pages fall back to the row files) | override (Codex has AGENTS.override.md)
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const clone = (x) => x == null ? x : JSON.parse(JSON.stringify(x));

  class FullFakeAdapter {
    constructor(opts) {
      this.kind = "fake";
      this.scenario = (opts && opts.scenario) || "normal";
      this.files = clone(S.files);
      (S.scenarios[this.scenario] || []).forEach((f) => f(this.files));
      this.handlers = {};
      this.jobList = clone((S.startJobs || {})[this.scenario]) || []; // a scenario may open with a job under way
      this.tokens = new Set();
      this.log = []; // every call / run, for the page tests
    }
    emit(ev, data) { (this.handlers[ev] || []).forEach((h) => h(data)); }
    info() { return Promise.resolve({ host_version: "fake", concord_version: "0.2.0-full-sample", workspace: { root: "C:\\Users\\you\\Games\\Frostfall Odyssey\\Concord\\Main playthrough", instance: "C:\\Users\\you\\Games\\Frostfall Odyssey", profile: "Main playthrough" } }); }
    read(path) {
      const v = this.files[path];
      if (v === undefined) return Promise.resolve(null);
      if (typeof v === "string") { try { return Promise.resolve(JSON.parse(v)); } catch { return Promise.reject({ code: "damaged", message: path + " is not JSON" }); } }
      return Promise.resolve(clone(v));
    }
    readText(path) {
      const v = this.files[path];
      if (v === undefined) return Promise.resolve(null);
      return Promise.resolve(typeof v === "string" ? v : JSON.stringify(v, null, 1));
    }
    list(dir, opts) {
      const pre = dir.replace(/\\+$/, "") + "\\";
      if (opts && opts.folders) {
        const subs = [...new Set(Object.keys(this.files).filter((k) => k.startsWith(pre) && k.slice(pre.length).includes("\\")).map((k) => k.slice(pre.length).split("\\")[0]))];
        return this.list(dir).then((files) => subs.sort().map((name) => ({ name, folder: true })).concat(files));
      }
      return Promise.resolve(Object.keys(this.files).filter((k) => k.startsWith(pre) && !k.slice(pre.length).includes("\\"))
        .map((k) => ({ name: k.slice(pre.length), size: String(this.files[k]).length, modified: "2026-12-20T09:21:00" })));
    }
    call(args, opts) {
      this.log.push({ call: args, opts: opts || {} });
      const h = S.calls.find((x) => x.match(args, this));
      if (!h) return Promise.resolve({ exit_code: 1, stdout: "", stderr: "error: the fake has no answer for: concord " + args.join(" ") });
      return Promise.resolve(h.answer(args, this));
    }
    run(plan, opts) {
      this.log.push({ run: plan, opts: opts || {} });
      const writes = plan.steps.map((s) => S.writes.find((w) => w.match(s.args, this)));
      // the host refuses a write command without the one-time token of a confirm dialog (DESIGN 8)
      // (the shell's startPlan hands it over by step id, as the real host takes it)
      const tokens = opts ? [opts.token, ...Object.values(opts.tokens || {})].filter(Boolean) : [];
      if (writes.some((w) => w && w.write) && !tokens.some((t) => this.tokens.delete(t)))
        return Promise.reject({ code: "no-token", message: "a write command needs the confirm dialog's token" });
      const id = "job-" + (this.jobList.length + 1);
      const job = { id, title: plan.title, state: "running", started: "2026-12-20T09:40:00", steps: plan.steps.map((s) => ({ id: s.id, label: s.label, state: "wait" })), log: [], stdout: [] };
      this.jobList.push(job);
      setTimeout(() => {
        let failed = null;
        plan.steps.forEach((s, k) => {
          if (failed) { job.steps[k].state = "skipped"; return; }
          const w = writes[k];
          const r = w ? w.apply(s.args, this) : { exit_code: 0, stdout: [] };
          job.steps[k].state = r.exit_code === 0 ? "done" : "failed";
          job.steps[k].exit_code = r.exit_code;
          job.stdout.push(...(r.stdout || []));
          if (r.exit_code !== 0) failed = { exit_code: r.exit_code, first_line: (r.stdout || [""])[0], tail: r.stdout || [] };
        });
        job.state = failed ? "failed" : "done";
        job.exit_code = failed ? failed.exit_code : 0;
        if (failed) job.error = failed;
        this.emit("job", { job: clone(job) });
        this.emit("changed", { paths: ["state\\", "ledger\\", "decisions\\"] });
      }, 30);
      return Promise.resolve({ job_id: id });
    }
    jobs() { return Promise.resolve(clone(this.jobList)); }
    stop(job_id) { const j = this.jobList.find((x) => x.id === job_id); if (j) j.state = "stopped"; return Promise.resolve({}); }
    token(action) { const t = "tok-" + Math.random().toString(36).slice(2); this.tokens.add(t); return Promise.resolve({ token: t, action }); }
    openFolder(path) { this.log.push({ openFolder: path }); return Promise.resolve({}); }
    openFile(path) { this.log.push({ openFile: path }); return Promise.resolve({}); }
    openExternal(url) { this.log.push({ openExternal: url }); return Promise.resolve({}); }
    // the file dialog: this.pick[kind] when set (null: closed), else a made-up file of the kind
    pickFile(opts) {
      const kind = (opts && opts.kind) || "";
      this.log.push({ pickFile: kind });
      const d = "C:\\Users\\you\\Downloads\\", sample = { recipe: d + "bandit recipes.json", plugin: d + "Snowy Paths.esp", map: d + "Snowy Paths map.csv", settings: d + "their settings.json" };
      const p = this.pick && kind in this.pick ? this.pick[kind] : sample[kind];
      return Promise.resolve(p ? { path: p } : null);
    }
    copyText(text) { this.log.push({ copyText: text }); this.copied = text; return Promise.resolve({}); }
    settings() {
      const ls = (k, d) => { try { const v = localStorage.getItem("concord.full." + k); return v == null ? d : JSON.parse(v); } catch { return d; } };
      return Promise.resolve({ show_commands: ls("show_commands", false), internet: ls("internet", "ask"), mode: ls("mode", "ai"),
        larger_text: false, reduce_motion: false, check_on_start: true, resaver: null, housecarl: this.scenario === "nohc" ? null : "found" });
    }
    setSetting(key, value) { try { localStorage.setItem("concord.full." + key, JSON.stringify(value)); } catch { /* file:// may refuse */ } return Promise.resolve({}); }
    on(ev, h) { (this.handlers[ev] = this.handlers[ev] || []).push(h); return () => { this.handlers[ev] = this.handlers[ev].filter((x) => x !== h); }; }
  }
  C.FullFakeAdapter = FullFakeAdapter;
})(window.Concord);
