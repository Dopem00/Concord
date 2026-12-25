// Skyrim won't start (lane wontstart): one answer first, then what else was found, the eight checks and the logs.
// - `wontstart --json` looks (a read, a few seconds) and leaves its report in state\wontstart.json; the page draws that file.
// - A button is one of the report's own fixes. `wontstart off --plugin NAME | --needs MASTER --json` is the preview; the same
//   with --apply --sha CODE is the change (a write: confirm dialog, one-time token), all plugins in one step with one undo.
//   `mo2 set` fixes go through the Mods on or off page's dialog (F.switch.turn).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, ext, cmd, plural, $, $$ } = C.util;
  const FILE = "state\\wontstart.json";
  const ROWS = 20, NAMES = 8;
  // a report younger than this is not asked for again when the page redraws (writing the file redraws it)
  const FRESH = 15000;
  const NONE = { data: null, changes: [], error: "", at: 0, loading: null, adapter: null, max: ROWS };
  const S = { ...NONE };

  let age = 0;   // up by one when another list is picked: an answer from before it is dropped
  F.forgets.push(() => { age++; Object.assign(S, NONE); });

  async function fetchReport(a) {
    const was = age;
    const said = (e) => ({ exit_code: 1, stderr: (e && e.message) || "" });
    const r = await a.call(["wontstart", "--json"]).catch(said);
    const data = r.exit_code === 0 ? await a.read(FILE).catch(() => null) : null;
    const c = await a.call(["mo2", "changes", "--json"]).catch(said);
    if (was !== age) return;
    S.data = data;
    S.error = data ? "" : F.firstLine(r) || "Concord could not read your mod list.";
    S.changes = c.exit_code === 0 ? (F.lastJson(c.stdout) || {}).changes || [] : [];
    S.at = Date.now();
    S.adapter = a;
  }

  function load(a, again) {
    if (S.adapter && S.adapter !== a) S.at = 0;
    if (!again && S.at && Date.now() - S.at < FRESH) return Promise.resolve();
    if (S.loading) return S.loading;
    const p = fetchReport(a).finally(() => { if (S.loading === p) S.loading = null; });
    return (S.loading = p);
  }

  const COLOR = { "stops the start": "red", "may stop it": "amber", "could not check": "grey" };
  const word = (s) => badge(COLOR[s] || "grey", s.charAt(0).toUpperCase() + s.slice(1));

  function pluginsHtml(f) {
    const all = f.plugins || [];
    if (all.length < 2) return "";
    return `<p class="small muted">${all.slice(0, NAMES).map((p) => esc(p.plugin) + (p.mod ? ` (${esc(p.mod)})` : "")).join(", ")}${all.length > NAMES ? ` and ${n(all.length - NAMES)} more` : ""}</p>`;
  }

  // one finding, k: its place in the report (a button finds its command there, not in the page)
  function findingHtml(f, k, first) {
    const fixes = (f.fixes || []).map((x, i) => `<button class="btn${first && !i ? " primary" : ""}" data-ws="fix" data-k="${k}" data-i="${i}">${esc(x.label)}&hellip;</button>`).join("");
    return `<div class="panel" data-finding="${esc(f.kind)}"${first ? ` data-first` : ""}>
      ${first ? `<h2>${word(f.severity)} ${esc(f.title)}</h2>` : `<h3>${word(f.severity)} ${esc(f.title)}</h3>`}
      ${f.mod ? `<p><b>Mod:</b> ${esc(f.mod)}</p>` : ""}
      <p>${F.lineHtml(f.what)}</p>${pluginsHtml(f)}
      <p><b>What to do:</b> ${esc(f.do)}</p>
      ${fixes || f.link ? `<div class="row">${fixes}${f.link ? ext(f.link, "Open its page") : ""}</div>` : ""}</div>`;
  }

  // the one answer: the first finding that can stop the start, or that there is none
  function answerHtml() {
    if (S.error) return `<div class="err" role="alert"><h3>&#x2716; Concord could not look</h3><p>${F.lineHtml(S.error)}</p></div>`;
    if (!S.data) return `<div class="panel" role="status">Looking for what stops the game. This takes a few seconds&hellip;</div>`;
    const all = S.data.findings || [], k = all.findIndex((f) => f.severity !== "could not check");
    if (k < 0) return `<div class="panel" role="status" data-first><h2>No cause found</h2><p>${esc(S.data.answer)}</p></div>`;
    return `<div role="status">${findingHtml(all[k], k, true)}</div>
      ${all[k].severity === "may stop it" ? `<p class="small">Concord found nothing that stops the start for certain. This is the first thing to look at.</p>` : ""}`;
  }

  function restHtml() {
    if (!S.data) return "";
    const all = S.data.findings || [], k = all.findIndex((f) => f.severity !== "could not check");
    const rest = all.map((f, i) => [f, i]).filter(([, i]) => i !== k);
    if (!rest.length) return "";
    return `<h3>${k < 0 ? "What Concord could not check" : `${plural(rest.length, "more thing")}, in the order to look at them`}</h3>
      ${rest.slice(0, S.max).map(([f, i]) => findingHtml(f, i, false)).join("")}
      ${rest.length > S.max ? `<div class="row"><button class="btn" data-ws="more">Show ${n(Math.min(ROWS, rest.length - S.max))} more</button></div>` : ""}`;
  }

  const STATE = { ok: ["green", "Fine"], found: ["amber", "See above"], "could not check": ["grey", "Could not check"], "not needed": ["grey", "Not needed"] };
  const when = (t) => String(t || "").replace("T", " ").slice(0, 16);

  function checksHtml() {
    const d = S.data;
    if (!d) return "";
    const logs = d.logs || [], none = !(d.stops + d.may);
    const logsHtml = `<h3>The logs to look at</h3><ul class="small" data-logs>${logs.map((l) => `<li>${esc(l.name)}: <code>${esc(l.path)}</code> ${l.there
      ? `<span class="muted">(${esc(when(l.written))})</span> <button class="btn ghost" data-act="copy" data-text="${esc(l.path)}">Copy path</button>` : `<span class="muted">(not there)</span>`}</li>`).join("")}</ul>`;
    return `${none ? logsHtml : ""}
      <h3>The eight checks</h3>
      <table class="sw-table"><tbody>${(d.checks || []).map((c) => `<tr><td>${badge(...(STATE[c.state] || ["grey", c.state]))}</td><td class="sw-name"><b>${n(c.number)}. ${esc(c.name)}</b><br><span class="small muted">${esc(c.what)}</span></td></tr>`).join("")}</tbody></table>
      ${none ? "" : logsHtml}
      <h3>What Concord did not check</h3><ul class="small">${(d.not_checked || []).map((x) => `<li>${esc(x)}</li>`).join("")}</ul>
      <p class="small muted">Profile ${esc(d.profile)}${d.game ? `, Skyrim ${esc(d.game)}` : ""}${d.skse ? `, SKSE ${esc(d.skse)}` : ""}. Checked ${esc(when(d.taken))}.</p>`;
  }

  function recentHtml() {
    const c = S.changes.find((x) => x.can_undo);
    return c ? `<p class="small">Your last change: ${esc(c.reason)} <button class="btn ghost" data-ws="undo" data-id="${esc(c.id)}" data-reason="${esc(c.reason)}">Undo&hellip;</button></p>` : "";
  }

  const PARTS = [["ws-answer", answerHtml], ["ws-recent", recentHtml], ["ws-rest", restHtml], ["ws-checks", checksHtml]];

  function view() {
    return F.detail({ title: "Skyrim won't start", crumbs: `<a href="#home">Home</a> &rsaquo; <a href="#full/fixit">Fix it</a>`,
      what: `<p>Concord looks at eight things that keep the game from opening, and shows the first one to fix.</p>`,
      why: `<p>The game often closes without a word. One missing file or one plugin can be enough.</p>`,
      todo: `<p>Fix the first thing, start the game, and check again if it still does not open. A button shows you what changes before anything is done.</p>`,
      body: `${PARTS.map(([part, html], i) => `<div data-part="${part}">${html()}</div>${i ? "" : `<div class="row"><button class="btn" data-ws-again>&#x21BB; Check again</button></div>`}`).join("")}
      ${cmd("wontstart")}` });
  }

  function draw() {
    for (const [part, html] of PARTS) {
      const el = document.querySelector(`[data-part="${part}"]`);
      if (el) el.innerHTML = html();
    }
  }

  // plugins off with all that needs them: the preview in a dialog, then the change with the preview's own code
  async function off(ctx, label, args) {
    F.toast("&#x23F3; Looking at what this changes. Nothing is changed yet.");
    const r = await ctx.adapter.call(args.concat(["--json"])).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const j = r.exit_code === 0 ? F.lastJson(r.stdout) || {} : {};
    if (!j.plan || !j.sha) { F.toast(`&#x2716; ${esc(F.firstLine(r) || "Concord could not plan this change.")}`); return; }
    const change = args.concat(["--apply", "--sha", j.sha]);
    const ok = await ctx.openModal(`<h2 id="modal-title">${esc(label)}?</h2>
      <ul class="small" data-fs="max-height-220px-overflow-auto">${(j.plan.lines || []).map((l) => `<li>${esc(l)}</li>`).join("")}</ul>
      ${(j.plan.warnings || []).map((w) => `<div class="panel" role="alert">${badge("amber", "Note")} ${esc(w)}</div>`).join("")}
      <p class="small">No mod file is changed or deleted. Concord copies MO2's lists first, writes the change down in History, and can undo it until MO2 changes its lists. MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Turn off</button></div>
      ${cmd(change.map((x) => /^[\p{L}\p{N}._-]+$/u.test(x) ? x : `"${x}"`).join(" "))}`);
    if (ok !== "ok") return;
    const done = await F.write(ctx, label, change, { id: "mo2" });
    S.at = 0;
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, label, done, { next: "Now start the game from MO2. If it still does not open, come back here: the next thing to look at is then on top.",
      undo: F.UNDO_MO2 });
  }

  async function fix(ctx, k, i) {
    const f = ((S.data && S.data.findings) || [])[k], x = f && (f.fixes || [])[i];
    if (!x) return;
    const c = x.command;
    if (c[0] === "wontstart" && c[1] === "off") await off(ctx, x.label, c);
    else if (c[0] === "mo2" && c[1] === "set") { await F.switch.turn(ctx, c[2].slice(2), c[3], c.includes("--on"), c.includes("--with-plugins")); S.at = 0; }
  }

  async function busy(b, work) {
    if (b.disabled) return;
    b.disabled = true;
    try { await work(); } finally { if (b.isConnected) b.disabled = false; }
  }

  function click(ctx, b) {
    const act = b.dataset.ws;
    if (act === "more") { S.max += ROWS; draw(); return; }
    busy(b, async () => {
      if (act === "undo") { await F.fixit.undo(ctx, b.dataset.id, b.dataset.reason); S.at = 0; }
      else await fix(ctx, +b.dataset.k, +b.dataset.i);
      await load(ctx.adapter);
      draw();
    });
  }

  F.pages.push({
    route: /^full\/wontstart(\/|$)/, render: view,
    bind(root, ctx) {
      const again = $("[data-ws-again]", root);
      again.addEventListener("click", () => busy(again, async () => {
        await load(ctx.adapter, true);
        draw();
        if (!S.error) F.toast("&#x2714; Checked again.");
      }));
      $$('[data-part^="ws-"]', root).forEach((el) => el.addEventListener("click", (e) => { const b = e.target.closest("[data-ws]"); if (b) click(ctx, b); }));
      load(ctx.adapter).then(draw);
    }
  });
  F.wontstart = { S, view, load, answerHtml, restHtml, checksHtml, recentHtml, fix };
})(window.Concord);
