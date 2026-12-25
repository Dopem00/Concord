// The bridge adapter: the data adapter interface (adapter.js) on top of the host's protocol (Bridge/Protocol.cs,
// js/bridge.js of the host lane). Thin on purpose: the host checks paths, builds the argument list (--workspace,
// --resaver, --offline), sets the environment and owns the write tokens; this file only turns a plan into one host
// "run" per step and the run.* events into the job the pages draw.
window.Concord = window.Concord || {};
(function (C) {
  const LOG_KEEP = 400, LINE_KEEP = 300;
  // a JSON answer comes on one line, up to several MB (OneLineJson): the log shows its beginning, the answer itself stays whole
  const logLine = (l) => (String(l || "").length > LINE_KEEP ? String(l).slice(0, LINE_KEEP) + " …" : l);
  // the pages' setting names (snake_case, as web B reads them) <-> the host's (WindowSettings, camelCase)
  // does this job read a list? Getting or installing a helper program does not, and may go on while the list is changed
  C.checksList = (job) => (job.steps || []).some((s) => (s.args || [])[0] !== "tools");

  const TO_HOST = { show_commands: "showCommands", light_theme: "lightTheme", larger_text: "largerText", reduce_motion: "reduceMotion", check_on_start: "checkOnStart",
    internet: "internet", mode: "mode", housecarl: "houseCarl", resaver: "reSaver", workspace: "workspace", picked_folders: "pickedFolders",
    ai_apps: "aiApps" };
  const FROM_HOST = Object.fromEntries(Object.entries(TO_HOST).map(([k, v]) => [v, k]));
  function fromHost(h) {
    const s = {};
    for (const [k, v] of Object.entries(h || {})) s[FROM_HOST[k] || k] = v;
    return s;
  }
  // the host adds the list's own --instance / --profile / --no-default or --default-if-none to init (CommandPolicy, M18,
  // Grok p402 (a)) and refuses them from the page: a page that names them (the wizard's init step) has them taken out
  // here; the host's workspace.use set them
  function forHost(args) {
    if (!Array.isArray(args) || args[0] !== "init") return args;
    const out = [];
    for (let i = 0; i < args.length; i++) {
      if (args[i] === "--instance" || args[i] === "--profile") { i++; continue; }
      if (args[i] === "--no-default" || args[i] === "--default-if-none") continue;
      out.push(args[i]);
    }
    return out;
  }
  const okOutcome = (o) => o === "ok" || o === "warnings";
  // connect exits 2 for every end that is not the change asked for (unavailable, exists-outside, edited, damaged,
  // toml-error: Connect.cs), so for it "warnings" is not done; it says why on its last stdout line, "state: message"
  // (p402 Q3: claude gone between the dry run and the run said Done)
  const CONNECT_ENDS = /^(unavailable|exists-outside|edited|damaged|toml-error|failed|needs-yes): (.+)$/;
  function connectEnd(step, d, stdout) {
    if (!step.args || step.args[0] !== "connect" || d.outcome !== "warnings") return null;
    const said = stdout.slice().reverse().map((l) => CONNECT_ENDS.exec(String(l).trim())).find(Boolean);
    return said ? said[2] : d.errorLine || "Concord did not make the change (exit " + d.code + ")";
  }

  class BridgeAdapter {
    constructor(bridge) {
      this.kind = "bridge";
      this.b = bridge;
      this.handlers = {};
      this.jobList = [];
      this.byRun = new Map();      // runId -> { job, step } (a step of a plan) or { call } (a read-only call)
      this.queued = new Set();     // the runIds of questions that wait for their turn
      this.early = new Map();      // events of a runId that came before its reply
      this.nextJob = 1;
      for (const ev of ["run.started", "run.output", "run.progress", "run.waiting", "run.exit"]) this.b.on(ev, (d) => this.runEvent(ev, d));
      this.b.on("files.changed", (d) => this.emit("changed", { paths: (d && d.paths) || [] }));
      this.b.on("settings.changed", (d) => this.emit("settings", { settings: fromHost(d) }));
      this.b.on("jobs.left", (d) => ((d && d.jobs) || []).forEach((k) => this.goOn(k)));
      this.b.on("drag.over", () => this.emit("drag", { over: true }));
      this.b.on("drag.leave", () => this.emit("drag", { over: false }));
      this.b.on("drop", (d) => this.drop(d));
      this.b.on("open", (d) => this.emit("open", d));
    }

    emit(event, data) { (this.handlers[event] || []).forEach((h) => { try { h(data); } catch (e) { console.error(e); } }); }
    on(event, handler) {
      (this.handlers[event] = this.handlers[event] || []).push(handler);
      return () => { this.handlers[event] = (this.handlers[event] || []).filter((h) => h !== handler); };
    }

    // ---- reads ----
    async info() {
      const h = await this.b.call("hello");
      this.hello = h;
      this.nowOn(h.settings && h.settings.workspace);
      if (h.running && h.running.adopted) this.adopt(h.running.adopted);
      (h.jobs || []).forEach((k) => this.goOn(k));
      if (h.settings && h.settings.workspace) await this.loadHistory();
      return { app: h.app, concord: h.concord, capabilities: h.capabilities || [], workspace: (h.settings && h.settings.workspace) || null, settings: fromHost(h.settings), open: h.open || null, known: h.known || null };
    }
    // a job made for the list the window is on now; getting a helper program is for every list
    // (a job that says no list was made before the window knew its own)
    ofThisList(job) { return job.list == null || job.list === (this.listNow || "") || !C.checksList(job); }
    // the list the window is on: a check keeps the one it was started on (jobs(): elsewhere)
    nowOn(w) { this.listNow = String((w && w.root) || "").toLowerCase(); }
    async read(path) {
      try {
        const r = await this.b.call("read", { path });
        return r.kind === "json" ? r.json : r.text;
      } catch (e) {
        if (e && (e.code === "not-found" || e.code === "no-workspace")) return null;
        if (e && e.code === "bad-json") throw { code: "damaged", message: e.message };
        throw e;
      }
    }
    async readText(path) {
      try { const r = await this.b.call("read", { path }); return r.kind === "text" ? r.text : JSON.stringify(r.json, null, 2); }
      catch (e) { if (e && e.code === "not-found") return null; throw e; }
    }
    async list(dir, opts) {
      try { const all = await this.b.call("list", { path: dir }); return opts && opts.folders ? all : all.filter((e) => !e.folder); }
      catch (e) { if (e && (e.code === "not-found" || e.code === "no-workspace")) return []; throw e; }
    }

    // ---- runs ----
    runEvent(ev, d) {
      if (!d || !d.runId) return;
      const owner = this.byRun.get(d.runId);
      if (!owner) { (this.early.get(d.runId) || this.early.set(d.runId, []).get(d.runId)).push([ev, d]); return; }
      if (owner.call) return this.callEvent(owner.call, ev, d);
      const { job, step } = owner;
      // the step's own clock from every line it sends: the host's elapsedS comes only with counted lines, so a step that
      // only writes "still working" lines looked frozen at its last count (test_noai finding 10)
      if (step.t0 && step.state === "running") step.elapsed_s = Math.max(step.elapsed_s || 0, d.elapsedS || 0, (Date.now() - step.t0) / 1000);
      if (ev === "run.output") {
        job.log.push(logLine(d.line));
        if (job.log.length > LOG_KEEP) job.log.splice(0, job.log.length - LOG_KEEP);
        if (String(d.line || "").trim() && !(d.stream === "stdout" && /^(\{|\[[[{"])/.test(d.line))) step.last = String(d.line).slice(0, 200);
        if (d.stream === "stdout") job.stdout.push(d.line);
      } else if (ev === "run.progress") {
        // the count of the step's current part; a new part starts its count and its estimate again (C.util.noteProgress)
        C.util.noteProgress(step, d, Date.now());
        Object.assign(step, { elapsed_s: Math.max(step.elapsed_s || 0, d.elapsedS || 0), waiting: null });
      } else if (ev === "run.waiting") {
        step.waiting = d.line;
        job.log.push(d.line);
      } else if (ev === "run.started") {
        step.state = "running";
        step.waiting = null;
        step.t0 = Date.now() - (d.seconds || 0) * 1000;
        this.ticking(job);
      } else if (ev === "run.exit" && d.errorKey === "again") {
        // the step of the window before ended without a result: driveSteps asks for it once more
        step.state = "wait";
        this.byRun.delete(d.runId);
        if (step.resolve) step.resolve("again");
      } else if (ev === "run.exit") {
        step.elapsed_s = d.seconds;
        step.exit_code = d.code;
        step.state = okOutcome(d.outcome) ? "done" : d.outcome === "stopped" || d.outcome === "killed" ? "stopped" : "failed";
        // a list with no save yet is not a failed check: the Saves card says "No saves yet" (found on the real window's
        // first check, guiint1221); the later steps still run. The CLI names it by key (its jsonl end event, capability
        // error-keys), not by the text of its message (Grok p338 note 2)
        if (step.state === "failed" && d.errorKey === "no-saves") { step.state = "done"; step.note = "No saves yet"; step.where = (/\bin (.+?)\s*$/.exec(d.errorLine || "") || [])[1] || ""; }
        // nor is a list played without SKSE: the Saves button asks for the co-save as its second step
        if (step.state === "failed" && d.errorKey === "no-cosave") { step.state = "done"; step.note = "No co-save"; }
        // `menus` only adds to All settings which menus load their settings from a file. When it cannot run (mostly because MO2
        // has another profile selected), its row says so and the steps after it still run (window test on a real list, 24 Dec)
        if (step.state === "failed" && (step.args || [])[0] === "menus" && d.errorKey !== "busy") {
          step.state = "done";
          step.note = d.errorKey === "profile-not-selected" ? "left out: MO2 has another profile selected" : "left out: the menus could not be read";
        }
        // nor is an update check that Nexus did not answer: the page shows the older answers, the end line says it
        if (step.state === "done" && (step.args || [])[0] === "updates" && job.stdout.some((l) => /; Nexus did not answer: /.test(l))) step.note = "Nexus did not answer";
        // a Nexus lookup whose answer is saved but not complete ends with exit 1: done, the page shows "Incomplete" (B3)
        if (step.state === "done" && d.errorKey === "incomplete") step.incomplete = true;
        const notMade = connectEnd(step, d, job.stdout);
        if (notMade) step.state = "failed";
        // two steps can run at once: the first that failed is the one the page names
        // houseCARL's own step failed: it is left out and the check goes on (0.2.2; core/nohc.js)
        const hcErr = { exit_code: d.code, first_line: d.errorLine || "", error_key: d.errorKey, outcome: d.outcome, tail: d.tail || [] };
        if (step.state === "failed" && C.noHc.leaves(job, step, hcErr)) C.noHc.leave(job, step, hcErr);
        if (step.state === "failed" && !job.error) job.error = { exit_code: d.code, first_line: notMade || d.errorLine || "", error_key: d.errorKey, outcome: d.outcome, tail: d.tail && d.tail.length ? d.tail : job.log.slice(-10) };
        this.byRun.delete(d.runId);
        if (step.resolve) step.resolve(step.state);
      }
      this.emit("job", { job: this.view(job) });
    }

    callEvent(c, ev, d) {
      this.waits(d.runId, ev === "run.waiting" && d.reason === "queued");
      if (ev === "run.output") (d.stream === "stdout" ? c.stdout : c.stderr).push(d.line);
      else if (ev === "run.exit") {
        this.byRun.delete(d.runId);
        c.resolve({ exit_code: d.code, outcome: d.outcome, stdout: c.stdout.join("\n"), stderr: c.stderr.join("\n"), error_line: d.errorLine, error_key: d.errorKey, tail: d.tail || [] });
      }
    }

    // the questions that wait for their turn (the window answers 6 at the same time): the page says how many
    waits(runId, on) {
      if (on === this.queued.has(runId)) return;
      if (on) this.queued.add(runId); else this.queued.delete(runId);
      this.emit("questions", { waiting: this.queued.size });
    }

    own(runId, owner) {
      this.byRun.set(runId, owner);
      for (const [ev, d] of this.early.get(runId) || []) this.runEvent(ev, d);
      this.early.delete(runId);
    }

    // a read-only command that answers on stdout (status --json): not tracked, not queued behind a check
    async call(args, opts) {
      const r = await this.b.call("run", { args: forHost(args), track: false, allowNexusOnce: !!(opts && opts.online) });
      if (r.queued) this.waits(r.runId, true);
      return new Promise((resolve) => this.own(r.runId, { call: { stdout: [], stderr: [], resolve } }));
    }

    async run(plan, opts) {
      const o = opts || {};
      const job = { id: "j" + this.nextJob++, title: plan.title, list: this.listNow, state: "running", started: new Date().toISOString(), offline: !o.online, patient: !!plan.patient,
        steps: plan.steps.map((s) => ({ id: s.id, label: s.label, args: s.args, state: "wait", done: 0, total: 0, elapsed_s: 0 })), log: [], stdout: [] };
      this.jobList.push(job);
      this.emit("job", { job: this.view(job) });
      // the host keeps it until it is over: a new page in the place of this one goes on with it (goOn)
      this.b.call("runs.keep", { key: this.keyOf(job), job: this.view(job), online: !!o.online, tokens: o.tokens || null })
        .then((r) => { if (r && r.kept === false) { job.notKept = true; if (job.state === "running") this.emit("job", { job: this.view(job) }); } }).catch(() => null);
      this.drive(job, plan, o);
      return { job_id: job.id };
    }
    keyOf(job) { return job.key || job.id + "|" + job.started; }

    // a check of the page before this one (the window replaced it because it answered no more): asked for again step by
    // step; the host answers with the runs that are there and starts only what had not started yet. The same for a check
    // whose window was closed: job.resumed then holds the numbers of the steps that were still missing
    goOn(k) {
      if (this.jobList.some((j) => this.keyOf(j) === k.key)) return;
      const job = Object.assign({}, k.job, { key: k.key, log: [], stdout: [], takenOver: true });
      if (this.jobList.some((j) => j.id === job.id)) job.id = "j" + this.nextJob;
      this.nextJob = Math.max(this.nextJob, Number(job.id.slice(1)) + 1);
      if (job.resumed) job.list = this.listNow;
      this.jobList.push(job);
      this.emit("job", { job: this.view(job) });
      this.drive(job, null, { online: k.online, tokens: k.tokens });
    }
    // what that run did before this page was there, put in front of what came since
    before(job, r) {
      if (r.was.end) {
        job.log.push(...(r.was.end.tail || []));
        job.stdout.push(...(r.was.end.tail || []));
        this.early.set(r.runId, [["run.exit", r.was.end]]);
      } else if (r.was.state === "running") {
        this.early.set(r.runId, [["run.started", { runId: r.runId, seconds: r.was.seconds }]].concat(this.early.get(r.runId) || []));
      }
    }

    // the steps in their order; once only the plugin check and quick checks are left, the quick ones run beside it instead
    // of waiting minutes for it (the host puts them one after another on a small PC, and the row says what it waits for)
    async drive(job, plan, o) {
      const plugins = (s) => (s.args || [])[0] === "hccheck";
      const quick = (s) => { const a = s.args || []; return (["crashes", "dlls", "saves", "deps", "loot", "lost"].includes(a[0]) && a.length === 1) || (a[0] === "which" && a[1] === "--conflicts"); };
      // Fix it's answers and its plan read what the other checks wrote: at the end of a check they come last, on their own
      const reads = (s) => { const a = s.args || []; return (a[0] === "fixit" && a.length === 1) || (a[0] === "health" && a[1] === "plan"); };
      let last = job.steps.length;
      while (last && reads(job.steps[last - 1])) last--;
      const checks = job.steps.slice(0, last);
      const from = checks.reduce((n, s, i) => plugins(s) || quick(s) ? n : i + 1, 0);
      await this.driveSteps(job, checks.slice(0, from), o);
      const rest = checks.slice(from);
      await Promise.all([this.driveSteps(job, rest.filter(plugins), o), this.driveSteps(job, rest.filter(quick), o)]);
      await this.driveSteps(job, job.steps.slice(last), o);
      const states = job.steps.map((s) => s.state);
      job.state = states.includes("failed") ? "failed" : states.includes("stopped") || job.stoppedByUser ? "stopped" : "done";
      if (job.ticker) { clearInterval(job.ticker); job.ticker = null; }
      job.ended = new Date().toISOString();
      this.emit("job", { job: this.view(job) });
      this.remember(job);
      this.b.call("runs.keep", { key: this.keyOf(job), over: true }).catch(() => null);
    }

    async driveSteps(job, steps, o) {
      for (const step of steps) {
        if (job.stopping) { step.state = "skipped"; continue; }
        // the host builds a command for the list that is open now: a step of another list's check would read the wrong one
        const otherList = () => {
          if (this.ofThisList(job)) return false;
          step.state = "failed";
          job.error = { exit_code: null, first_line: "Another list was opened while this check was running, so its other steps were not started. Open the first list again and start the check there.", tail: [] };
          job.stopping = true;
          return true;
        };
        if (otherList()) continue;
        if (C.noHc.follows(job, step)) { C.noHc.leave(job, step); continue; }
        const ask = async () => {
          const r = await this.b.call("run", { args: forHost(step.args), track: true, steps: job.steps.map((s) => s.id), allowNexusOnce: !!o.online, patient: !!job.patient,
            token: (o.tokens && o.tokens[step.id]) || null, job: this.keyOf(job), step: job.steps.indexOf(step) });
          if (r.was) this.before(job, r);
          step.runId = r.runId;
          if (r.queued === true) step.waiting = r.waiting || "waiting for the check before this one to finish";
          const done = new Promise((resolve) => { step.resolve = resolve; });
          this.own(r.runId, { job, step });
          // Stop came while the host was still answering
          if (job.stoppedByUser) this.b.call("stop", { runId: r.runId }).catch(() => null);
          return done;
        };
        try {
          let state = await ask();
          if (state === "again" && !job.stoppedByUser) {
            if (otherList()) continue;
            state = await ask();
          }
          if (state === "again") step.state = state = "stopped";
          if (state !== "done" && state !== "left") { job.stopping = true; }
        } catch (e) {
          const hcErr = { exit_code: null, first_line: (e && e.message) || String(e), error_key: e && e.code, tail: [] };
          if (C.noHc.leaves(job, step, hcErr)) { C.noHc.leave(job, step, hcErr); continue; }
          step.state = "failed";
          job.error = job.error || { exit_code: null, first_line: (e && e.message) || String(e), error_key: e && e.code, tail: [] };
          job.stopping = true;
        }
      }
    }

    // ---- the finished checks over a restart (runs.history / runs.remember; test_noai finding 14) ----
    // the host keeps what the page hands it (gui\history.json) and the runs that ended while no window watched; their ids
    // get a prefix, because this window counts its own jobs from j1 again
    async loadHistory() {
      const h = await this.b.call("runs.history").catch(() => null);
      if (!h) { this.past = []; this.stepTimes = {}; return; }
      const kept = (h.jobs || []).filter((j) => j && j.id && j.state && j.state !== "running").map((j) => Object.assign({}, j, { id: "h-" + j.id + "-" + (j.ended || ""), orig: j.id, past: true }));
      // only the step that ran: the steps after it did not (firstday023 F15). The times as the page writes its own, or a
      // later check would not come after it
      const utc = (t) => { const d = new Date(t); return isNaN(d) ? t : d.toISOString(); };
      const unwatched = (h.unwatched || []).map((u) => ({ id: "u-" + u.runId, runId: u.runId, title: "Ended while the window was closed: " + C.stepLabel(u.argv), state: "unwatched", unwatched: true,
        started: utc(u.started), ended: utc(u.ended), steps: [{ id: (u.argv || [])[0] || "check", label: C.stepLabel(u.argv), args: (u.argv || []).slice(0, 1), state: "done", done: 0, total: 0, elapsed_s: 0 }], log: [], stdout: [] }));
      // each step's last times, however old (the total of a running check weighs by them: C.ui.jobPct)
      this.stepTimes = h.times || {};
      this.past = kept.concat(unwatched).sort((p, q) => String(p.ended || p.started).localeCompare(String(q.ended || q.started)));
    }
    // a check of another list is not one of this list's
    remember(job) { if (job.state !== "running" && this.ofThisList(job)) this.b.call("runs.remember", { job: this.view(job) }).catch(() => null); }

    // another Concord writing this list, in the host's words ("busy: concord extract (pid 123, since 03:10:00)"); null
    // when nobody does, or when the holder is one of this window's own runs
    async busy() {
      const cur = await this.b.call("runs.current").catch(() => null);
      const b = cur && cur.busy;
      if (!b || !b.line) return null;
      // two checks can hold it together ("concord hccheck (pid 1, ...) and concord dlls (pid 2, ...)")
      const pids = [...(b.holder || b.line).matchAll(/pid (\d+)/g)].map((m) => m[1]);
      if (pids.length && pids.every((p) => (cur.runs || []).some((r) => String(r.pid) === p))) return null;
      return b.line;
    }

    // a check an earlier window started and that still runs (gui\running.json): shown, Stop reaches it
    adopt(a) {
      const job = { id: "j" + this.nextJob++, title: "A check started before this window opened", list: this.listNow, state: "running", adopted: true, started: a.started,
        steps: (a.steps || []).map((s) => ({ id: s, label: C.stepLabel([s]), args: [s], state: s === a.step ? "running" : "wait", done: 0, total: 0, elapsed_s: 0, runId: a.runId })),
        log: ["This check runs in a Concord that an earlier window started. Its live lines are in its run folder; its results show on the cards when it ends."], stdout: [] };
      if (!job.steps.length) job.steps.push({ id: "check", label: C.stepLabel(a.argv), args: a.argv || [], state: "running", done: 0, total: 0, elapsed_s: 0, runId: a.runId });
      job.runId = a.runId;
      this.jobList.push(job);
      const poll = setInterval(async () => {
        const cur = await this.b.call("runs.current").catch(() => null);
        if (cur && (!cur.adopted || cur.adopted.runId !== a.runId)) {
          clearInterval(poll);
          job.state = "done";
          job.ended = new Date().toISOString();
          job.steps.forEach((s) => { if (s.state !== "done") s.state = "done"; });
          this.emit("job", { job: this.view(job) });
          this.remember(job);
          this.emit("changed", { paths: ["state\\"] });
        }
      }, 5000);
    }

    view(job) { const { stopping, ticker, ...rest } = job; return JSON.parse(JSON.stringify(rest, (k, v) => (k === "resolve" || k === "t0" ? undefined : v))); }
    // a running step's time moves every second, with or without a line from Concord: its elapsed time, its estimate
    // counting down, "taking longer than expected" (the owner's 0.2.0 test: nothing on the window moved for minutes)
    ticking(job) {
      if (job.ticker) return;
      job.ticker = setInterval(() => {
        const steps = job.steps.filter((s) => s.state === "running");
        if (job.state !== "running" || !steps.length) { if (job.state !== "running") { clearInterval(job.ticker); job.ticker = null; } return; }
        for (const step of steps) if (step.t0) step.elapsed_s = Math.max(step.elapsed_s || 0, (Date.now() - step.t0) / 1000);
        this.emit("job", { job: this.view(job) });
      }, 1000);
    }
    // this window's own jobs first (in the order they started), then the kept ones; Running sorts by time itself. A kept
    // job that IS one of this window's (remembered when it ended, read back by a later loadHistory: same id and start, or
    // one of its runs) is left out, so Finished today lists it once (re-tests 21 Dec: every check twice until a restart)
    // elsewhere: this window checked another list then. Running shows it; what a page says about this list leaves it out
    async jobs() {
      const own = new Set(this.jobList.map((j) => j.id + "|" + j.started));
      const runs = new Set(this.jobList.flatMap((j) => [j.runId].concat((j.steps || []).map((s) => s.runId))).filter(Boolean));
      const past = (this.past || []).filter((p) => !(p.orig && own.has(p.orig + "|" + p.started)) && !(p.runId && runs.has(p.runId)));
      return this.jobList.map((j) => Object.assign(this.view(j), { elsewhere: j.list != null && j.list !== (this.listNow || "") })).concat(past.map((j) => JSON.parse(JSON.stringify(j))));
    }

    async stop(jobId) {
      const job = this.jobList.find((j) => j.id === jobId);
      if (!job || job.state !== "running") return { result: "ended" };
      job.stopping = true;
      job.stoppedByUser = true;
      const ids = [...new Set(job.steps.filter((s) => s.runId && (s.state === "running" || s.state === "wait")).map((s) => s.runId))];
      if (!ids.length && job.runId) ids.push(job.runId);
      const results = await Promise.all(ids.map((runId) => this.b.call("stop", { runId })));
      return results[0] || { result: "ended" };
    }

    // a write: the host issues a one-time token for exactly these arguments; the confirm dialog asks for it
    token(args) { return this.b.call("confirm.request", { args: forHost(args) }); }

    openFolder(path) { return this.b.call("openPath", { path }); }
    openFile(path) { return this.b.call("openPath", { path }); }
    openExternal(url) { return this.b.call("openExternal", { url }); }
    async copyText(text) {
      if (navigator.clipboard && navigator.clipboard.writeText) { try { await navigator.clipboard.writeText(text); return { ok: true }; } catch { /* below */ } }
      const t = document.createElement("textarea");
      t.value = text;
      document.body.appendChild(t);
      t.select();
      const ok = document.execCommand("copy");
      t.remove();
      return { ok };
    }
    async settings() { return fromHost(await this.b.call("settings.get")); }
    async setSetting(key, value) {
      return fromHost(await this.b.call("settings.set", { patch: { [TO_HOST[key] || key]: value } }));
    }

    // ---- drops (route B: the window takes the drop and posts where it landed) ----
    // the zone under the pointer decides: a [data-drop] element's value, else setup on the first steps of setup (Find MO2),
    // settings on #settings, else settool:any: a helper program's zip, folder or .exe works on every page (tooldrop_1224). The host runs the folder check (M21); the page gets the verdict. A tool
    // row's zone (data-drop="tool:<name>", the full version's zip install) gets the path back unchecked; a tool row or
    // panel on Settings / Your tools (settool:<name> | settool:any) gets the host's answer as d.tool (tooldrop020).
    async drop(d) {
      const el = document.elementFromPoint(d.x, d.y);
      const zone = el && el.closest("[data-drop]");
      const route = location.hash.replace(/^#/, "");
      const target = zone ? zone.dataset.drop : /^setup(\/(mode|mo2|welcome)?)?$/.test(route) ? "setup" : /^settings(\/|$)/.test(route) ? "settings" : "settool:any";
      try {
        const r = await this.routeDrop(d.dropId, ["setup", "settings", "logs"].includes(target) || /^(set)?tool:/.test(target) ? target : "none");
        if (target === "none" || r.ignored) return;
        // a helper program dropped where the Mod Organizer folder goes: the host saw it and answers as a tool row does
        if (r.target === "settool" && !/^settool:/.test(target)) { this.emit("drop", { target: "settool:any", path: r.path, how: r.how, more: d.more || 0, zone: null, tool: r }); return; }
        this.emit("drop", { target, path: r.path, verdict: r.final || r.verdict, first: r.verdict, remembered: r.remembered, how: r.how, more: d.more || 0, zone: zone ? zone.dataset.drop : null, logs: r.logs, tool: /^settool:/.test(target) ? r : undefined });
      } catch (e) { this.emit("drop", { target, error: e }); }
    }
    routeDrop(dropId, target) { return this.b.call("drop.route", { dropId, target }); }

    // ---- web B's extras (wizard, Settings, Your tools) ----
    async pickFolder(opts) {
      const r = await this.b.call("pickFolder", { target: (opts && opts.target) || "none" });
      return r && r.cancelled ? null : r;
    }
    // the native file picker for a recipe | plugin | map file; { path }, null when closed
    async pickFile(opts) {
      const r = await this.b.call("pickFile", { kind: opts && opts.kind });
      return r && r.cancelled ? null : r;
    }
    async pickTool(tool) {
      const r = await this.b.call("settings.pickTool", { tool: tool === "resaverpp" ? "resaver" : tool });
      if (r && r.cancelled) return null;
      const s = fromHost(r);
      // 7-Zip, WHAM, ffmpeg, Papyrus Pitfalls: the host names the file picked (toolscheck020)
      return { path: r.path || (tool === "housecarl" ? s.housecarl : s.resaver), settings: s };
    }
    async clearTool(tool) { await this.b.call("settings.clearTool", { tool: tool === "resaverpp" ? "resaver" : tool }); return { ok: true }; }
    // "Do not use houseCARL" (0.2.2): off wins over every place where a copy lies; nothing is deleted
    async toolOff(tool, off) { await this.b.call("settings.toolOff", { tool, off: !!off }); return { ok: true }; }
    // the kept checks of the list just picked (hello reads them only when a list was set at start; Grok p357 (2))
    async useWorkspace(w) {
      const r = await this.b.call("workspace.use", { instance: w.instance, profile: w.profile });
      this.nowOn(r.workspace);
      this.emit("workspace", { instance: w.instance, profile: w.profile });
      (r.jobs || []).forEach((k) => this.goOn(k));
      await this.loadHistory();
      return Object.assign({ root: r.workspace && r.workspace.root }, r);
    }
    // Concord's tools folder (beside concord.exe) or one tool's folder in it; the host opens only there (H1)
    openToolsFolder(tool) { return this.b.call("tools.open", tool ? { tool } : {}); }
    // the game logs folder every log reader uses (concord logs where / tools set logs / tools forget logs, the CLI's own
    // setting): Settings > Game logs folder
    logsWhere() { return this.b.call("logs.where"); }
    async pickLogs() { const r = await this.b.call("logs.pick"); return r && r.cancelled ? null : r; }
    resetLogs() { return this.b.call("logs.reset"); }
    // Settings > Concord's data: what goes and what stays, then do it (concord workspace fresh / remove-data); the window
    // closes after a removal
    ownShow(o) { return this.b.call("own.show", o); }
    ownDo(o) { return this.b.call("own.do", o); }
    ownClose() { return this.b.call("own.close"); }
    selectedProfile(instance) { return this.b.call("mo2.selectedProfile", instance ? { instance } : {}); }
  }

  C.BridgeAdapter = BridgeAdapter;
})(window.Concord);
