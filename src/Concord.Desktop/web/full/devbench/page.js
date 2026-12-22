// DevBench: run a test plan in the running game, no AI app needed (lane D: `concord devbench status | run`). The page
// lists the plans Concord exported (state\tests\<id>.scenario.json, `concord test export ID`) with each one's last run
// (<id>.run.json), and DevBench's state (`devbench status --json`: installed, server on, game running, a save loaded,
// a menu in the way, with one plain sentence). Run test acts in the game the user has open, so it asks first and runs
// only with the dialog's token; the values a plan needs (<placeholder>) are asked in that dialog and passed as --set.
// Stop ends Concord's waiting (the cancel file); DevBench has no scenario stop, so the run may go on in the game. One
// run at a time (Grok p326): Run test is off while one runs. Concord never records a result for you (test record).
// Without plans the page makes them (`test export`); the overlays mods keep open beside the HUD are listed, not blocking.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, cmd, plural, day, $$ } = C.util;
  const DIR = "state\\tests";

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
    if (noHouseCarl) return `<div class="panel small" role="status" data-part="needs-records"><p>${badge("amber", "houseCARL not installed")} <b>Test plans need the full check of your list.</b>
        It reads your plugins through houseCARL, which is not installed. ${F.needsHouseCarl()}</p>
        <p>When houseCARL is set up (Settings &gt; Tools, or the <a href="#setup/ready">Get ready</a> page), come back and press Make test plans.</p></div>`;
    return `<div class="panel small" role="status" data-part="needs-records"><p><b>Test plans need the full check of your list first.</b> It reads your plugins through houseCARL
        (Mod Organizer must have this list's profile selected) and writes only Concord's own files. It takes a few minutes on a large list.</p>
      <div class="row"><button class="btn primary" data-plans="${extract ? "extract" : "records"}">Run the full check, then make test plans</button></div></div>`;
  }
  const copyRow = (c) => `<div class="row b-mt4"><span class="pathbox mono small" data-fs="ws-pre">concord ${esc(c)}</span>
      <button class="btn ghost" data-act="copy" data-text="${esc("concord " + c)}">&#x2398; Copy</button></div>`;
  function noPlans(noHouseCarl) {
    const working = exporting();
    return `<div class="panel" data-part="no-plans"><h3>No test plans yet</h3>
      <p>Concord makes one test plan for each bridge or Chronicle entry chosen for this list. Making them reads your list and writes only Concord's own files; nothing in the game or in Mod Organizer changes.</p>
      <div class="row"><button class="btn primary" data-plans="make"${working ? " disabled" : ""}>${working ? "&#x23F3; Making test plans&hellip;" : "Make test plans"}</button></div>
      ${made && made.needs ? needsPanel(made.needs, noHouseCarl) : ""}
      ${made && made.error ? `<p class="small" role="alert">&#x2716; ${F.lineHtml(made.error)}</p>` : ""}
      ${made && made.none ? `<div class="panel small" role="status"><p><b>Nothing to test yet:</b> no bridge or Chronicle entry is chosen for this list. A test plan checks one of them, so choose one first. Your AI app can do it, or the command line (a terminal in Concord's folder, the one with concord.exe):</p>
        <ol><li>See the bridges Concord has for your mods:${copyRow("bridge status")}</li><li>Choose one by its id:${copyRow("bridge use ID")}</li><li>Then press Make test plans again.</li></ol></div>` : ""}
      ${cmd("test export")}</div>`;
  }

  async function view(ctx) {
    const a = ctx.adapter;
    const [st, list, setup] = await Promise.all([status(a), plans(a), a.read("state\\setup.json").catch(() => null)]);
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
          <p class="small muted">Concord does not write down whether it passed: that is your call (command line: <span class="mono">concord test record ${esc(p.id)} passed|failed</span>).</p></div></details>`;
    }).join("");
    return F.detail({ title: "Run a test in the game", args: ["devbench", "status"],
      what: `<p>Test plans Concord wrote for your list, run step by step in the game you have open, through DevBench. No AI app is needed.</p><p class="small muted">Opening this page asks DevBench whether the game is running (a read only; nothing in the game changes until you press Run test).</p>`,
      why: `<p>A plan checks that a fix or a patch does what it should, the same way every time.</p>`,
      todo: `<p>Start the game through Mod Organizer, load a save you can lose, then press Run test. Watch the game while it runs.</p>`,
      body: `${stLine}${list.length ? `<div class="panel">${rows}</div>` : noPlans(noHouseCarl)}` });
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
      $$("[data-plans]", root).forEach((b) => b.addEventListener("click", () => {
        const full = b.dataset.plans !== "make";
        $$("[data-plans]", root).forEach((x) => { x.disabled = true; });
        b.innerHTML = full ? "&#x23F3; Running the full check&hellip;" : "&#x23F3; Making test plans&hellip;";
        makePlans(ctx, full ? { records: true, extract: b.dataset.plans === "extract" } : null);
      }));
    }
  });
  F.devbench = { status, plans, holes, run, makePlans };
})(window.Concord);
