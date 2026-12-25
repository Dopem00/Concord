// DevBench: run a test plan in the running game, no AI app needed (lane D: `concord devbench status | run`). The page
// lists the plans Concord exported (state\tests\<id>.scenario.json, `concord test export ID`) with each one's last run
// (<id>.run.json), and DevBench's state (`devbench status --json`: installed, server on, game running, a save loaded,
// a menu in the way, with one plain sentence). Run test acts in the game the user has open, so it asks first and runs
// only with the dialog's token; the values a plan needs (<placeholder>) are asked in that dialog and passed as --set.
// Stop ends Concord's waiting (the cancel file); DevBench has no scenario stop, so the run may go on in the game. One
// run at a time (Grok p326): Run test is off while one runs. Concord never records a result for you (test record).
// Without plans the page makes them (`test export`); the overlays mods keep open beside the HUD are listed, not blocking.
// The cell bisect (lane concord_desktop_wave3_ui): `bisect cell status --json` (state\bisect\cell.json) shows which
// place crashes, how far the plugin search is, what to switch on and off this round, and which plugins are cleared or
// to blame. Its buttons start one (bisect cell init), note how a round went (record) and stop it (abort): Concord's own
// notes only. The user switches the plugins.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, day, $$ } = C.util;
  const DIR = "state\\tests";
  const can = (cap) => !F.shell || !F.shell.allowed || F.shell.allowed([cap]);

  // ---------- the cell bisect: one place crashes, several plugins touch it ----------
  const BISECT = { Initialized: ["amber", "Just started"], InProgress: ["amber", "In progress"], Isolated: ["red", "Found the plugin"],
    Inconclusive: ["grey", "No single plugin found"], Aborted: ["grey", "Stopped"] };
  const PHASE = { Baseline: "every plugin on, to see the crash happens", Floor: "every plugin off, to see the crash goes", Search: "half of the suspects on",
    Confirm: "only the suspect on, to confirm it", Done: "finished" };
  const VERDICT = { Clean: ["green", "no crash"], Crash: ["red", "crashed"], Timeout: ["amber", "timed out"], Aborted: ["grey", "stopped"] };

  async function cellBisect(a) {
    const r = await a.call(["bisect", "cell", "status", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const j = r.exit_code === 0 ? F.lastJson(r.stdout) : null;
    if (j) return { state: j };
    const line = F.firstLine(r);
    return /no cell bisect/i.test(line) ? { none: true } : { error: line || "Concord could not read the cell bisect." };
  }

  const place = (t) => !t ? "?" : t.name ? t.name + (t.interior ? "" : t.x != null ? ` (${t.worldspace || "Tamriel"} ${t.x},${t.y})` : "")
    : t.interior ? t.interior : `${t.worldspace || "Tamriel"} ${t.x},${t.y}`;
  const names = (xs, max) => (xs || []).slice(0, max).map(esc).join(", ") + ((xs || []).length > max ? ` and ${n(xs.length - max)} more` : "");

  function bisectPanel(b) {
    const head = `<h3>Cell bisect: which plugin crashes this place?</h3><p class="small">When one place crashes the game and several plugins touch it, Concord halves the suspects round by round: you switch the plugins it names on or off, go to the place, and say whether it crashed. Use a save you can lose, and do not save the game during the search.</p>`;
    const start = `<div class="panel" data-part="bisect-start"><h4>Start one</h4>
      <div class="row"><label class="small" for="bis-cell">The place</label><input id="bis-cell" type="text" size="30" autocomplete="off" placeholder="Tamriel:5,-1">
        <span class="small muted">Outdoors: the world and the cell's two numbers. Indoors: the cell's name, for example WhiterunDragonsreach.</span></div>
      <div class="row b-mt4"><label class="small" for="bis-add">Plugins that touch it</label><input id="bis-add" type="text" size="30" data-names="plugin" autocomplete="off" placeholder="type a part of the name"><button class="btn ghost" data-bisect="add">Add</button></div>
      <textarea id="bis-plugins" class="mono small b-mt4" rows="5" data-fs="width-100" spellcheck="false" aria-label="The plugins, one per line" placeholder="one plugin per line, at least two"></textarea>
      <div class="row b-mt4"><button class="btn primary" data-bisect="init">Start</button><span class="small muted">Concord keeps the rounds in its own notes. You switch the plugins yourself, best on a copy of your profile.</span></div></div>`;
    const again = `<div class="row"><button class="btn ghost" data-act="check" data-title="Cell bisect" data-args='["bisect","cell","status","--json"]'>&#x21BB; Read it again</button></div>${cmd("bisect cell status --json")}`;
    if (b.none) return `<div class="panel" data-part="cell-bisect">${head}<p>${badge("grey", "No cell bisect")} None is running for this list.</p>${start}${cmd("bisect cell status --json")}</div>`;
    if (b.error) return `<div class="panel" data-part="cell-bisect">${head}<p>${badge("grey", "Not read")} ${F.lineHtml(b.error)}</p>${start}${again}</div>`;
    const s = b.state, done = (s.history || []).length, left = s.rounds_left || 0, total = done + left, pct = total ? Math.round(100 * done / total) : 100;
    const [t, word] = BISECT[s.status] || ["grey", s.status];
    const p = s.pending, finished = ["Isolated", "Inconclusive", "Aborted"].includes(s.status);
    const culprits = (s.result && s.result.culprits && s.result.culprits.length ? s.result.culprits : s.found) || [];
    const cleared = [...new Set((s.innocent || []).concat(s.eliminated || [], s.cleared || []))];
    const hist = (s.history || []).slice(-6).map((h) => `<tr><td>${n(h.number)}</td><td class="small">${esc(PHASE[h.phase] || h.phase)}</td><td>${n((h.active || []).length)} on</td>
      <td>${h.verdict ? badge(...(VERDICT[h.verdict] || ["grey", h.verdict])) : ""}${h.note ? ` <span class="small muted">${esc(h.note)}</span>` : ""}</td></tr>`).join("");
    return `<div class="panel" data-part="cell-bisect">${head}
      <p>${badge(t, word)} <b>${esc(place(s.target))}</b> <span class="small muted">${plural((s.candidates || []).length, "plugin")} touch it${(s.pinned || []).length ? `; ${n(s.pinned.length)} always on` : ""}. Started ${esc(day(s.created))}.</span></p>
      <div class="small"><b>${finished ? `Finished after ${plural(done, "round")}` : `Round ${n(done + 1)} of about ${n(total)}`}</b></div>
      <div class="bar" data-fs="m-8px-0" role="progressbar" aria-valuenow="${pct}" aria-valuemin="0" aria-valuemax="100" aria-label="Cell bisect rounds"><i data-pct="${pct}"></i></div>
      ${s.say ? `<p class="small">${esc(s.say)}</p>` : ""}
      ${culprits.length ? `<p>${badge("red", culprits.length === 1 ? "To blame" : "To blame together")} <b>${names(culprits, 6)}</b></p>` : ""}
      ${!finished && p ? `<div class="panel small"><b>This round</b> (${esc(PHASE[p.phase] || p.phase)}):
          <div>On: ${(p.active || []).length ? names(p.active, 10) : "none"}</div><div>Off: ${(p.disabled || []).length ? names(p.disabled, 10) : "none"}</div>
          <div class="muted">Then go to the place and stay ${n((s.target || {}).soak_seconds || 60)} seconds.</div></div>` : ""}
      ${(s.search || []).length && !finished ? `<p class="small"><b>Still suspected (${n(s.search.length)}):</b> ${names(s.search, 10)}</p>` : ""}
      ${cleared.length ? `<p class="small"><b>Cleared (${n(cleared.length)}):</b> ${names(cleared, 10)}</p>` : ""}
      ${hist ? `<table class="small"><thead><tr><th>#</th><th>Round</th><th>Plugins</th><th>Result</th></tr></thead><tbody>${hist}</tbody></table>` : ""}
      ${(s.notes || []).slice(0, 3).map((x) => `<p class="small muted">${esc(x)}</p>`).join("")}
      ${finished ? start : `<p class="small">Switch the plugins as listed (on <a href="#full/switch">Mods on or off</a>, or in Mod Organizer with the game closed), play, then say how it went:</p>
        <div class="row"><button class="btn" data-bisect="clean">No crash</button><button class="btn" data-bisect="crash">It crashed</button><button class="btn ghost" data-bisect="timeout">It never got there</button>
          <button class="btn ghost" data-bisect="abort">Stop the search</button></div>`}
      ${again}</div>`;
  }

  async function testVerdict(ctx, id, verdict) {
    const ok = await ctx.openModal(`<h2 id="modal-title">${esc(id)}: ${verdict === "passed" ? "it passed" : "it failed"}?</h2>
      <p>Concord writes your verdict into its own notes for this list. Nothing in the game or in MO2 changes.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Note it</button></div>
      ${cmd(`test record ${id} ${verdict}`)}`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, `Test ${id}: ${verdict}`, ["test", "record", id, verdict], { id: "test" });
    if (!j) return;
    F.toast(j.state === "done" ? "&#x2714; Noted." : `&#x2716; ${F.lineHtml((j.error && j.error.first_line) || "Not noted.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  // the cell bisect's buttons: each one a write into state\bisect\cell.json behind a confirm
  async function bisectStep(ctx, root, what) {
    let args, title, body;
    if (what === "init") {
      const cell = root.querySelector("#bis-cell").value.trim(), list = [...new Set(root.querySelector("#bis-plugins").value.split("\n").map((x) => x.trim()).filter(Boolean))];
      if (!cell) { F.toast("&#x2716; Name the place that crashes."); return; }
      const bad = list.find((x) => !/^[^\\/:;*?"<>|]+\.(esp|esm|esl)$/i.test(x));
      if (bad) { F.toast(`&#x2716; ${esc(bad)} is not a plugin's file name (it ends in .esp, .esm or .esl).`); return; }
      if (list.length < 2) { F.toast("&#x2716; Name at least two plugins, one per line."); return; }
      args = ["bisect", "cell", "init", "--cell", cell, "--candidates", list.join(";")];
      title = "Start the cell bisect";
      body = `<p>${esc(cell)}, ${plural(list.length, "plugin")}. The first round asks for all of them on, to see that it crashes.</p>`;
    } else if (what === "abort") {
      args = ["bisect", "cell", "abort"];
      title = "Stop the search";
      body = `<p>The rounds so far are kept, but the search does not go on. Turn the plugins you switched off back on.</p>`;
    } else {
      const say = { clean: "No crash", crash: "It crashed", timeout: "It never got there" }[what];
      args = ["bisect", "cell", "record", "--verdict", what];
      title = "This round: " + say;
      body = `<p>Say so only when exactly the plugins listed for this round were on. A wrong answer clears the wrong plugin.</p>`;
    }
    const ok = await ctx.openModal(`<h2 id="modal-title">${esc(title)}?</h2>${body}
      <p class="small muted">Concord writes only its own notes (state\\bisect\\cell.json). Nothing in the game or in MO2 changes.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">${what === "init" ? "Start" : what === "abort" ? "Stop it" : "Note it"}</button></div>
      ${cmd(args.map((x) => /^[\p{L}\p{N}._-]+$/u.test(x) ? x : `"${x}"`).join(" "))}`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, title, args, { id: "bisect" });
    if (!j) return;
    if (j.state !== "done") { F.toast(`&#x2716; ${F.lineHtml((j.error && j.error.first_line) || "Not noted.")}`); return; }
    F.toast(what === "abort" ? "&#x2714; Stopped." : "&#x2714; Noted. The card shows the next round.");
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  async function status(a) {
    const r = await a.call(["devbench", "status", "--json"]);
    return F.lastJson(r.stdout) || { ready: false, say: F.firstLine(r) || "Concord could not ask DevBench." };
  }

  // the plans and their last runs
  async function plans(a) {
    const files = await a.list(DIR);
    const ids = files.map((f) => f.name).filter((n) => /\.scenario\.json$/i.test(n)).map((n) => n.replace(/\.scenario\.json$/i, "")).sort();
    return Promise.all(ids.map(async (id) => {
      const [plan, run] = await Promise.all([a.read(`${DIR}\\${id}.scenario.json`).catch(() => null), a.read(`${DIR}\\${id}.run.json`).catch(() => null)]);
      return { id, plan, run };
    }));
  }

  // the <placeholder> values a plan's steps ask for (DevBench.Placeholders' rule: text in angle brackets); the two
  // Concord fills from the game itself are said so
  const AUTO = { "speaker formid": "Concord reads it from the NPC you clicked in the console", "now + 1": "Concord reads the game's clock" };
  function holes(plan) {
    const seen = new Map();
    JSON.stringify((plan && plan.steps) || []).replace(/<([^<>"]{1,60})>/g, (m, k) => { const key = k.trim(); if (!seen.has(key.toLowerCase())) seen.set(key.toLowerCase(), key); return m; });
    return [...seen.values()];
  }

  const OUTCOME = { ran: ["green", "Ran"], "step-failed": ["red", "A step failed"], busy: ["amber", "DevBench was busy"], timeout: ["amber", "Timed out"], stopped: ["grey", "Stopped"], refused: ["amber", "DevBench said no"] };
  const outcome = (r) => r ? badge(...(OUTCOME[r.outcome] || [r.ok ? "green" : "amber", r.outcome || "?"])) : badge("grey", "Not run yet");
  const busyNow = () => ((C.app && C.app.jobs) || []).some((j) => j.state === "running" && (j.steps || []).some((s) => (s.args || [])[0] === "devbench" && (s.args || [])[1] === "run"));

  function runTable(r) {
    if (!r || !(r.steps || []).length) return r && r.error ? `<p class="small">${esc(r.error)}</p>` : "";
    return `<table class="small"><thead><tr><th>#</th><th>Step</th><th>Result</th></tr></thead><tbody>${r.steps.map((s) => `<tr><td>${s.index + 1}</td><td>${esc(s.what)}</td><td>${s.ok ? badge("green", "ok") : badge("red", "failed")}${s.error ? `<div class="muted">${esc(s.error)}</div>` : ""}${s.ms != null ? ` <span class="muted">${(s.ms / 1000).toFixed(1)} s</span>` : ""}</td></tr>`).join("")}</tbody></table>
      ${(r.log_lines || []).length ? `<details class="item"><summary><span class="t">${plural(r.log_lines.length, "line", "lines")} from the game's logs</span></summary><div class="body"><div class="logtail">${r.log_lines.map(esc).join("\n")}</div></div></details>` : ""}`;
  }

  // no plans yet (the lead's in-game check 21 Dec: without an AI app the page was a dead end): the window makes them
  // itself (`test export`: one per bridge or Chronicle entry chosen for this list, into state\tests; it writes only
  // Concord's own analysis, so it is a check), and when there is nothing to make it says why, with the commands to copy
  let made = null;   // the last "Make test plans" answer on this page: { none } | { needs: step } | { error }
  F.forgets.push(() => { made = null; });
  const exporting = () => ((C.app && C.app.jobs) || []).some((j) => j.state === "running" && (j.steps || []).some((s) => (s.args || [])[0] === "test" && (s.args || [])[1] === "export"));
  // test export reads the plugin records, so it needs the full check (houseCARL) first; the CLI says so as
  // "'concord records' has not run in this workspace yet - run ..." (MapContext.MissingMessage), which the page turns
  // into a plain panel instead of showing the command line (rctest1221)
  const NOT_RUN = /'concord (\w+)' has not run in this workspace/;
  const EXPORT = { id: "test", label: "Making test plans for this list", args: ["test", "export"] };
  async function makePlans(ctx, opts) {
    // "Run the full check": the steps the CLI named first (extract when the list was never read), then the export
    const first = opts && opts.records ? (opts.extract ? [{ id: "extract", label: "Reading the list (mods, files, archives)", args: ["extract"] }] : [])
      .concat([{ id: "records", label: "Plugin records through houseCARL", args: ["records"] }]) : [];
    const id = await F.start(ctx, { title: first.length ? "Full check, then test plans" : "Test plans", steps: first.concat([EXPORT]) });
    if (!id) return;
    F.toast(first.length ? "&#x23F3; Running the full check, then making test plans. The page fills in when it ends." : "&#x23F3; Making test plans for this list. The page fills in when it ends.");
    const j = await F.ended(ctx, id);
    const out = (j.stdout || []).join("\n");
    const line = (j.error && j.error.first_line) || "";
    const gap = NOT_RUN.exec(line) || NOT_RUN.exec((j.error && (j.error.tail || []).join("\n")) || "");
    made = j.state === "done" ? { none: /nothing to export/i.test(out) } : gap ? { needs: gap[1] } : { error: line || "Concord could not make the plans." };
    if (j.state === "done" && !made.none) F.toast("&#x2714; Test plans made.");
    if (F.ctx && F.ctx.rerender && /^#full\/devbench/.test(location.hash)) F.ctx.rerender();
  }
  // the panel for { needs }: without houseCARL it says so with its page; with it, a button runs the full check and then
  // the export (the steps are checks: they read the list and write only Concord's own files)
  function needsPanel(step, noHouseCarl) {
    const extract = step !== "records";
    if (noHouseCarl) return `<div class="panel small" role="status" data-part="needs-records"><p>${F.noHcBadge()} <b>Test plans need the full check of your list.</b>
        It reads your plugins through houseCARL, which Concord does not have here. ${F.needsHouseCarl()}</p>
        <p>When houseCARL is set up (Settings &gt; Tools, or the <a href="#setup/ready">Get ready</a> page), come back and press Make test plans.</p></div>`;
    return `<div class="panel small" role="status" data-part="needs-records"><p><b>Test plans need the full check of your list first.</b> It reads your plugins through houseCARL
        (Mod Organizer must have this list's profile selected) and writes only Concord's own files. It takes a few minutes on a large list.</p>
      <div class="row"><button class="btn primary" data-plans="${extract ? "extract" : "records"}">Run the full check, then make test plans</button></div></div>`;
  }
  function noPlans(noHouseCarl) {
    const working = exporting();
    return `<div class="panel" data-part="no-plans"><h3>No test plans yet</h3>
      <p>Concord makes one test plan for each bridge or Chronicle entry chosen for this list. Making them reads your list and writes only Concord's own files; nothing in the game or in Mod Organizer changes.</p>
      <div class="row"><button class="btn primary" data-plans="make"${working ? " disabled" : ""}>${working ? "&#x23F3; Making test plans&hellip;" : "Make test plans"}</button></div>
      ${made && made.needs ? needsPanel(made.needs, noHouseCarl) : ""}
      ${made && made.error ? `<p class="small" role="alert">&#x2716; ${F.lineHtml(made.error)}</p>` : ""}
      ${made && made.none ? `<div class="panel small" role="status"><p><b>Nothing to test yet:</b> no bridge or Chronicle entry is chosen for this list. A test plan checks one of them, so choose one first. Your AI app can do it.</p>${cmd("bridge status · then bridge use ID")}</div>` : ""}
      ${cmd("test export")}</div>`;
  }

  async function view(ctx) {
    const a = ctx.adapter;
    const [st, list, setup, cb] = await Promise.all([status(a), plans(a), a.read("state\\setup.json").catch(() => null), can("bisect-cell-json") ? cellBisect(a) : null]);
    const noHouseCarl = C.util.houseCarlGone(setup && (setup.checks || []).find((c) => c.id === "housecarl"));
    const busy = busyNow();
    // the menus mods keep open beside the HUD (BTPS Menu, TrueHUD ...): said, never in the way
    const overlays = (st.overlays || []).length ? `<div class="small muted">Open beside the game's HUD, not in the way: ${esc(st.overlays.join(", "))}.</div>` : "";
    const stLine = `<div class="panel small row nowrap-row" role="status">${st.ready ? badge("green", "Ready") : badge("amber", "Not ready")} <span class="grow1">${esc(st.say || "")}${st.version ? ` <span class="muted">(DevBench ${esc(st.version)}${st.port ? `, port ${esc(st.port)}` : ""})</span>` : ""}${overlays}</span>
      <button class="btn ghost" data-act="check" data-title="DevBench" data-args='["devbench","status"]'>&#x21BB; Ask again</button></div>`;
    const rows = list.map((p) => {
      const ready = !p.plan || p.plan.ready !== false;
      const r = p.run;
      return `<details class="item"${r ? "" : " open"}><summary><span class="t"><b>${esc((p.plan && (p.plan.title || p.plan.name)) || p.id)}</b> <span class="muted mono small">${esc(p.id)}</span></span>
        <span class="row">${ready ? "" : badge("amber", "Plan not ready")} ${outcome(r)}${r && r.finished ? ` <span class="small muted">${esc(day(r.finished))}</span>` : ""}</span></summary>
        <div class="body">${p.plan && p.plan.status && !ready ? `<p class="small">${esc(p.plan.status)}</p>` : ""}
          <p class="small muted">${plural(((p.plan && p.plan.steps) || []).length, "step")}${r ? ` &middot; last run: ${esc(r.steps_run)} of ${esc(r.total)} steps` : ""}</p>
          ${runTable(r)}
          <div class="row" data-fs="mt-8px"><button class="btn${st.ready ? " primary" : ""}" data-run="${esc(p.id)}"${busy || !st.ready ? " disabled" : ""}>&#x25B6; Run test&hellip;</button>
            ${r ? `<button class="btn ghost" data-act="report" data-path="${esc(`${DIR}\\${p.id}.run.json`)}">Full result</button>` : ""}
            ${busy ? `<span class="small muted">A test is running; one at a time.</span>` : !st.ready ? `<span class="small muted">DevBench is not ready: see the line above.</span>` : ""}</div>
          <p class="small muted">Concord does not write down whether it passed: that is your call.</p>
          <div class="row"><button class="btn" data-verdict="passed" data-id="${esc(p.id)}">It passed</button><button class="btn ghost" data-verdict="failed" data-id="${esc(p.id)}">It failed</button></div></div></details>`;
    }).join("");
    return F.detail({ title: "Run a test in the game", args: ["devbench", "status"],
      what: `<p>Test plans Concord wrote for your list, run step by step in the game you have open, through DevBench. No AI app is needed.</p><p class="small muted">Opening this page asks DevBench whether the game is running (a read only; nothing in the game changes until you press Run test).</p>`,
      why: `<p>A plan checks that a fix or a patch does what it should, the same way every time.</p>`,
      todo: `<p>Start the game through Mod Organizer, load a save you can lose, then press Run test. Watch the game while it runs.</p>`,
      body: `${stLine}${list.length ? `<div class="panel">${rows}</div>` : noPlans(noHouseCarl)}${cb ? bisectPanel(cb) : ""}` });
  }

  async function run(ctx, id) {
    const a = ctx.adapter;
    const [plan, st] = await Promise.all([a.read(`${DIR}\\${id}.scenario.json`).catch(() => null), status(a)]);
    const ask = holes(plan);
    const vals = {};
    const r = await ctx.openModal(`<h2 id="modal-title">Run the test ${esc(id)} in your game?</h2>
      <p>DevBench runs ${plural(((plan && plan.steps) || []).length, "step")} in the game you have open now${st.player_loaded === false ? " (no save is loaded yet: load one first)" : ""}. It can move your character, start a scene or change what the plan says. Use a save you can lose.</p>
      ${ask.length ? `<div class="panel small"><b>Values this plan needs</b>${ask.map((k, i) => `<label class="small" for="dbv${i}" data-fs="block-mt-6px">${esc(k)}${AUTO[k.toLowerCase()] ? ` <span class="muted">(leave empty: ${esc(AUTO[k.toLowerCase()])})</span>` : ""}</label><input id="dbv${i}" data-k="${esc(k)}" type="text" data-fs="width-100">`).join("")}</div>` : ""}
      <ul class="small"><li>Concord waits up to 10 minutes and shows each step as it ends.</li><li>Stop ends Concord's waiting. DevBench may finish the step it is on in the game.</li><li>Concord writes the result to <span class="mono">${esc(DIR)}\\${esc(id)}.run.json</span>. It never marks the test passed or failed for you.</li></ul>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Run test</button></div>
      ${cmd(`devbench run ${id} --json${ask.length ? ' --set "NAME=VALUE"' : ""}`)}`,
      (m) => $$("input[data-k]", m).forEach((i) => i.addEventListener("input", () => { vals[i.dataset.k] = i.value.trim(); })));
    if (r !== "ok") return;
    const sets = Object.entries(vals).filter(([, v]) => v).flatMap(([k, v]) => ["--set", `${k}=${v}`]);
    const j = await F.write(ctx, "Test " + id, ["devbench", "run", id, "--json"].concat(sets), { id: "devbench", label: "Test " + id + " in the game" });
    if (!j) return;
    const res = F.lastJson(j.stdout);
    if (j.state === "done") F.toast(`&#x2714; ${esc(id)}: ${res && res.ok ? "every step ran" : "ran"}. The result is on the page.`);
    else if (j.state === "stopped") F.toast(`&#x25A0; Stopped waiting. The game may still finish the step it was on.`);
    else F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || (res && res.error) || "The test did not run.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  F.pages.push({
    route: /^full\/devbench(\/|$)/, render: view,
    bind(root, ctx) {
      $$("[data-run]", root).forEach((b) => b.addEventListener("click", () => run(ctx, b.dataset.run)));
      $$("[data-verdict]", root).forEach((b) => b.addEventListener("click", () => testVerdict(ctx, b.dataset.id, b.dataset.verdict)));
      $$("[data-bisect]", root).forEach((b) => b.addEventListener("click", () => {
        if (b.dataset.bisect !== "add") return bisectStep(ctx, root, b.dataset.bisect);
        const from = root.querySelector("#bis-add"), to = root.querySelector("#bis-plugins"), name = from.value.trim();
        if (name) { to.value = to.value.replace(/\s*$/, "") + (to.value.trim() ? "\n" : "") + name; from.value = ""; from.focus(); }
      }));
      $$("[data-plans]", root).forEach((b) => b.addEventListener("click", () => {
        const full = b.dataset.plans !== "make";
        $$("[data-plans]", root).forEach((x) => { x.disabled = true; });
        b.innerHTML = full ? "&#x23F3; Running the full check&hellip;" : "&#x23F3; Making test plans&hellip;";
        makePlans(ctx, full ? { records: true, extract: b.dataset.plans === "extract" } : null);
      }));
    }
  });
  F.devbench = { status, plans, holes, run, makePlans, cellBisect, bisectPanel };
})(window.Concord);
