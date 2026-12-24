// Performance mode (lane E: `concord perf`): on a processor with fast and slow cores, while the game runs it gets the
// fast cores and High priority, and the helper programs in Concord's list (launchers, browsers, overlays, AI apps) the
// slow cores; everything is put back when the game exits or the mode is turned off. The page reads
// `perf status --json` (the split, the plan, the watcher, the game, what is changed now) and `perf explain` (the plain
// text), and turns the mode on / off (`perf on [--until-exit] [--elevated]`, `perf off`): those change other programs'
// placement, so each asks first and runs with the dialog's token. A/B: one record line per play session
// (`perf ab --log FILE --arm A|B --note TEXT`), into perf\ab.jsonl beside Concord's perf log. No workspace is needed.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, cmd, day, $, $$ } = C.util;
  // the processors a program may use, as Concord writes them ("0xFFFF0000") -> "cores 16-31"; other words stay as they are
  function coresSaid(m, count) {
    if (!/^0x[0-9a-f]+$/i.test(m || "")) return m || "unknown cores";
    const on = [...BigInt(m).toString(2)].reverse().map((x, i) => x === "1" ? i : -1).filter((i) => i >= 0), runs = [];
    if (!on.length) return "no cores";
    if (count && on.length >= count) return "all cores";
    for (const i of on) { const r = runs[runs.length - 1]; if (r && r[1] === i - 1) r[1] = i; else runs.push([i, i]); }
    return `cores ${runs.map(([x, y]) => x === y ? x : `${x}-${y}`).join(", ")}`;
  }
  F.coresSaid = coresSaid;

  async function status(a) {
    const r = await a.call(["perf", "status", "--json"]);
    return F.lastJson(r.stdout) || { error: F.firstLine(r) || "Concord could not read the processor." };
  }
  async function explain(a) { const r = await a.call(["perf", "explain"]); return r.exit_code === 0 ? r.stdout : ""; }
  const cap = (t) => String(t || "").replace(/^./, (c) => c.toUpperCase());
  const abFile = (s) => s && s.log ? s.log.replace(/[^\\]+$/, "ab.jsonl") : null;

  const STATE = { on: ["green", "On"], off: ["grey", "Off"], leftover: ["amber", "Left over"] };

  // a perf on / off of this window that has not ended (the lead's in-game check 21 Dec: "Turn on" showed no sign while
  // it worked, and the page kept "Off" after it ended): the page says what it is doing, and reads the status again when
  // that job ends (bind)
  const isPerfJob = (j) => (j.steps || []).some((s) => (s.args || [])[0] === "perf" && ["on", "off"].includes((s.args || [])[1]));
  const drawn = new Map();   // job id -> the state the page last drew it in
  const perfJob = () => ((C.app && C.app.jobs) || []).find((j) => j.state === "running" && isPerfJob(j));
  function working(j) {
    if (!j) return "";
    const step = (j.steps || []).find((s) => (s.args || [])[0] === "perf") || {};
    const on = (step.args || [])[1] === "on";
    return `<div class="panel" role="status" data-part="perf-working">${badge("amber", on ? "Turning on" : "Turning off")} ${step.waiting
      ? `Waiting: ${esc(step.waiting)}. It starts by itself when that ends.` : on ? "Concord is starting the watcher. This page shows the new state when it is done." : "Concord is stopping the watcher and putting every program back. This page shows the new state when it is done."}</div>`;
  }

  async function view(ctx) {
    const a = ctx.adapter;
    const [s, text] = await Promise.all([status(a), explain(a)]);
    const job = perfJob();
    if (s.error) return F.detail({ title: "Performance mode", what: "<p>Fast cores for the game, slow cores for the programs beside it.</p>", why: "", todo: "",
      body: `<div class="err" role="alert"><h3>&#x2716; Concord could not read this PC's processor</h3><p class="mono small">${esc(s.error)}</p></div>` });
    const st = STATE[s.state] || ["grey", s.state];
    const watcher = s.watcher ? `on since ${esc(day(s.watcher.since))}${s.watcher.until_exit ? ", ends with the game" : ""}${s.watcher.elevated ? ", also moves programs that run as a service" : ""}` : "";
    // the cores already split by another tool (Process Lasso ...): Performance mode would change nothing, so no Turn on
    const arranged = s.state === "off" && s.arranged;
    const game = s.game ? `${esc(s.game.name)} is running on ${esc(coresSaid(s.game.cores, s.logical_processors))}, priority ${esc(s.game.priority)}` : "The game is not running.";
    const body = !s.active
      ? `<div class="panel" role="status">${badge("grey", "Does nothing here")} ${esc(s.why)}. <span class="muted">${esc(s.cpu)}, ${esc(s.logical_processors)} logical processors.</span></div>`
      : `<div class="summary"><div class="stat"><div class="n">${badge(...st)}</div><div class="l">performance mode</div></div>
          <div class="stat"><div class="n mono">${esc(s.fast)}</div><div class="l">fast cores (for the game)</div></div>
          <div class="stat"><div class="n mono">${esc(s.slow)}</div><div class="l">slow cores (for the helpers)</div></div>
          <div class="stat"><div class="n">${esc(s.helpers)}</div><div class="l">helper programs in the list</div></div></div>
        <div class="panel"><p><b>${esc(s.cpu)}</b>, ${esc(s.logical_processors)} logical processors. ${esc(String(s.why).replace(/: (affinity masks|default CPU sets.*)$/, ""))}.</p>
          <p>${s.state === "on" ? `The watcher is ${watcher}.` : s.state === "leftover" ? `A watcher that was stopped by force left ${s.changed ? `${s.changed.game ? "the game and " : ""}${esc(s.changed.helpers)} helper programs` : "programs"} on their changed cores. Turn it off to put them back.` : "Off: nothing is changed."} ${game}</p>
          ${arranged ? `<div class="panel" role="status">${badge("grey", "Nothing to do now")} ${esc(cap(s.arranged.text))}.</div>` : ""}
          <div class="row">${s.state === "on" || s.state === "leftover" ? `<button class="btn" data-perf="off"${job ? " disabled" : ""}>${s.state === "leftover" ? "Put them back" : "Turn off"}</button>` : arranged ? "" : `<button class="btn primary" data-perf="on"${job ? " disabled" : ""}>Turn on&hellip;</button>`}
            <button class="btn ghost" data-perf="ab">Write down an A/B note&hellip;</button></div>
          <p class="small muted">Watched games: ${esc((s.games || []).join(", "))}. Helper list: <span class="mono">${esc(s.helper_list)}</span>${s.helpers_elevated_only ? ` (${esc(s.helpers_elevated_only)} of them only with the service option)` : ""}.</p></div>`;
    return F.detail({ title: "Performance mode", args: ["perf", "status"],
      what: `<p>While the game runs, it gets the processor's fast cores and a higher priority; the programs beside it (launchers, browsers, overlays, AI apps) get the slow cores. When the game exits, or you turn it off, everything is put back.</p><p class="small muted">Opening this page reads which cores and priority the running game has now (a read only; nothing changes until you press Turn on).</p>`,
      why: `<p>On processors with two kinds of cores, Windows sometimes puts the game on the slow ones. This keeps them apart. It is not a guaranteed gain: try it with an A/B note.</p>`,
      todo: `<p>Turn it on before you start the game, play as usual, and write down an A/B note after a session with it and one without.</p>`,
      body: `${working(job)}${body}${text ? `<details class="item"><summary><span class="t">What it does and does not do</span></summary><div class="body"><div class="small" data-fs="ws-pre-wrap">${esc(text)}</div></div></details>` : ""}${cmd("perf status --json · perf explain")}` });
  }

  async function turnOn(ctx) {
    const o = { until: false, elevated: false };
    const r = await ctx.openModal(`<h2 id="modal-title">Turn on performance mode?</h2>
      <p>Concord starts a small watcher in the background. When the game starts, it moves the game to the fast cores at High priority, and the programs in its helper list to the slow cores. It changes nothing on disk, in the registry or in the game.</p>
      <ul class="small"><li>When the game exits (or you turn it off), every program gets back exactly the cores and priority it had.</li><li>Windows' own programs are never moved.</li></ul>
      <label class="small"><input type="checkbox" data-o="until"> Only for the next game (the watcher ends when the game exits)</label><br>
      <label class="small"><input type="checkbox" data-o="elevated"> Also move helpers that run as a Windows service (Windows asks for admin once)</label>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Turn on</button></div>
      ${cmd("perf on [--until-exit] [--elevated]")}`,
      (m) => $$("input[data-o]", m).forEach((i) => i.addEventListener("change", () => { o[i.dataset.o] = i.checked; })));
    if (r !== "ok") return;
    const args = ["perf", "on"].concat(o.until ? ["--until-exit"] : [], o.elevated ? ["--elevated"] : []);
    const j = await F.write(ctx, "Performance mode on", args, { id: "perf" });
    if (j && j.state === "done") F.toast(`&#x2714; ${esc((j.stdout || []).filter(Boolean).pop() || "Performance mode is on.")}`);
    else if (j) F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || "It did not start.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  async function turnOff(ctx) {
    const j = await F.write(ctx, "Performance mode off", ["perf", "off"], { id: "perf" });
    if (j && j.state === "done") F.toast("&#x2714; Off. Every program has its cores and priority back.");
    else if (j) F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || "The watcher did not stop.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  async function abNote(ctx) {
    const s = await status(ctx.adapter);
    const file = abFile(s);
    const v = { arm: s.state === "on" ? "A" : "B", note: "" };
    const r = await ctx.openModal(`<h2 id="modal-title">Write down an A/B note</h2>
      <p class="small">After a play session, one line: was performance mode on (A) or off (B), what this PC is set to, and your words. Compare a few sessions of each later.</p>
      <label class="small"><input type="radio" name="arm" value="A"${v.arm === "A" ? " checked" : ""}> A: performance mode was on</label><br>
      <label class="small"><input type="radio" name="arm" value="B"${v.arm === "B" ? " checked" : ""}> B: it was off</label>
      <label class="small" for="abn" data-fs="block-mt-8px">How did it play? (optional)</label><input id="abn" type="text" data-fs="width-100" placeholder="for example: smooth in Whiterun, one stutter in Riften">
      <p class="small muted">Into <span class="mono">${esc(file || "Concord's perf folder")}</span>. Nothing is started or changed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Write it down</button></div>
      ${cmd("perf ab --log <file> --arm A|B --note <text>")}`,
      (m) => { $$('input[name="arm"]', m).forEach((i) => i.addEventListener("change", () => { v.arm = i.value; })); $("#abn", m).addEventListener("input", (e) => { v.note = e.target.value.trim(); }); });
    if (r !== "ok" || !file) return;
    const j = await F.write(ctx, "A/B note", ["perf", "ab", "--log", file, "--arm", v.arm].concat(v.note ? ["--note", v.note] : []), { id: "perf" });
    if (j && j.state === "done") F.toast("&#x2714; Written down.");
    else if (j) F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || "Not written.")}`);
  }

  F.pages.push({
    route: /^full\/perf(\/|$)/, render: view,
    bind(root, ctx) {
      // Turn on / Turn off are off from the press until their run ends (Grok p370): a second press before the job's start
      // event reaches the page cannot open a second perf command; Cancel in the dialog gives the button back
      $$("[data-perf]", root).forEach((b) => b.addEventListener("click", async () => {
        if (b.dataset.perf === "ab") return abNote(ctx);
        if (b.disabled) return;
        b.disabled = true;
        try { await ({ on: turnOn, off: turnOff })[b.dataset.perf](ctx); } finally { if (b.isConnected) b.disabled = false; }
      }));
      // a perf job of this window that starts, waits or ends: the page draws again (the status read again), unless a
      // dialog is open (its own end redraws). The returned function ends the listening when the page is left.
      return C.util.onJob(ctx, (d) => {
        const j = d && d.job;
        if (!j || !isPerfJob(j) || !/^#full\/perf/.test(location.hash) || (C.ui && C.ui.modalOpen && C.ui.modalOpen())) return;
        const now = j.state + "|" + ((j.steps || []).map((s) => s.waiting || s.state).join());
        if (drawn.get(j.id) === now) return;
        drawn.set(j.id, now);
        if (C.app && Array.isArray(C.app.jobs)) C.app.jobs = C.app.jobs.filter((x) => x.id !== j.id).concat([j]);
        if (F.ctx && F.ctx.rerender) F.ctx.rerender();
      });
    }
  });
  F.perf = { status, turnOn, turnOff, abNote, abFile, perfJob };
})(window.Concord);
