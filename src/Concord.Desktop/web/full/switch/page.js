// Mods on or off (0.2.2, lane fix022): MO2's two lists with a Turn on / Turn off button on every row.
// - `mo2 list --json` reads the profile's lists and writes state\mo2-list.json (a big list has thousands of rows, too much
//   for one answer); the page draws at most ROWS of them and searches the rest.
// - Turning a mod with plugins on or off is `mo2 set --mod NAME --on|--off --with-plugins --json` (a preview, a read), then
//   the same with --apply (a write: confirm dialog, one-time token): one change with one undo. The dialog offers "Only the
//   mod" too, which is the plain `mo2 set --mod`. A plugin alone is `mo2 set --plugin`.
// - Recent changes and Undo are the Fix it page's (`mo2 changes`, `mo2 undo ID --apply`).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, $, $$ } = C.util;
  const FILE = "state\\mo2-list.json";
  const ROWS = 100;
  // a list read less than this long ago is not read again when the page redraws (writing the file redraws it)
  const FRESH = 15000;
  const S = { data: null, changes: [], error: "", at: 0, loading: null, adapter: null, tab: "mods", show: "all", find: "", max: ROWS };

  let age = 0;   // up by one when another list is picked: an answer from before it is dropped
  F.forgets.push(() => { age++; Object.assign(S, { data: null, changes: [], error: "", at: 0, loading: null, adapter: null }); });
  async function fetchList(a) {
    const was = age;
    const said = (e) => ({ exit_code: 1, stderr: (e && e.message) || "" });
    const [r, c] = await Promise.all([a.call(["mo2", "list", "--json"]).catch(said), a.call(["mo2", "changes", "--json"]).catch(said)]);
    const data = r.exit_code === 0 ? await a.read(FILE).catch(() => null) : null;
    if (was !== age) return;
    S.data = data;
    S.error = S.data ? "" : F.firstLine(r) || "Concord could not read MO2's lists.";
    S.changes = c.exit_code === 0 ? (F.lastJson(c.stdout) || {}).changes || [] : [];
    S.at = Date.now();
    S.adapter = a;
  }

  function load(a, again) {
    if (S.adapter && S.adapter !== a) S.at = 0;
    if (!again && S.at && Date.now() - S.at < FRESH) return Promise.resolve();
    if (S.loading) return S.loading;
    const p = fetchList(a).finally(() => { if (S.loading === p) S.loading = null; });
    return (S.loading = p);
  }

  // MO2's lists for the name boxes of other pages (core.js offerNames): read once, then again after five minutes
  F.mo2Lists = async (a) => { if (!S.data || S.adapter !== a || Date.now() - S.at > 300000) await load(a); return S.data; };

  // the rows the tab, the filter and the search leave
  function pick(data, tab, show, find) {
    const words = String(find || "").toLowerCase().split(/\s+/).filter(Boolean);
    return ((data && data[tab]) || []).filter((x) => {
      if (show !== "all" && x.on !== (show === "on")) return false;
      const hay = [x.name, x.under, x.mod].concat(x.plugins || []).filter(Boolean).join("\n").toLowerCase();
      return words.every((w) => hay.includes(w));
    });
  }

  function rowHtml(x, tab) {
    const few = (x.plugins || []).slice(0, 3);
    const about = tab === "plugins" ? (x.mod ? "from " + x.mod : "from the game's own folder, or no mod that is on has its file")
      : [x.under ? "under " + x.under : "", few.length ? few.join(", ") + (x.plugins.length > 3 ? ` and ${n(x.plugins.length - 3)} more` : "") : "no plugin"].filter(Boolean).join(" · ");
    const word = x.on ? "off" : "on";
    return `<tr><td>${x.on ? badge("green", "On") : badge("grey", "Off")}</td><td class="sw-name"><b>${esc(x.name)}</b><br><span class="small muted">${esc(about)}</span></td>
      <td class="sw-act"><button class="btn ghost" data-sw="${word}" data-kind="${tab === "plugins" ? "plugin" : "mod"}" data-name="${esc(x.name)}" data-plugins="${(x.plugins || []).length}" aria-label="Turn ${esc(x.name)} ${word}">Turn ${word}&hellip;</button></td></tr>`;
  }

  function listHtml() {
    if (S.error) return `<div class="err" role="alert"><h3>&#x2716; MO2's lists could not be read</h3><p>${F.lineHtml(S.error)}</p></div>`;
    if (!S.data) return `<div class="panel" role="status">Reading your mods and plugins&hellip;</div>`;
    const what = S.tab === "mods" ? "mod" : "plugin";
    const all = S.data[S.tab] || [], rows = pick(S.data, S.tab, S.show, S.find);
    if (!rows.length) return `<div class="panel" role="status">${all.length ? `No ${what} fits your search.` : `This profile has no ${what}s yet.`}</div>`;
    return `<p class="small muted" role="status">${rows.length === all.length ? plural(all.length, what) : `${n(rows.length)} of ${plural(all.length, what)}`}, ${n(rows.filter((x) => x.on).length)} on. ${S.tab === "mods" ? "In the order of MO2's left pane." : "In load order."}</p>
      <table class="sw-table"><tbody>${rows.slice(0, S.max).map((x) => rowHtml(x, S.tab)).join("")}</tbody></table>
      ${rows.length > S.max ? `<div class="row"><button class="btn" data-sw="more">Show ${n(Math.min(ROWS, rows.length - S.max))} more</button><span class="small muted">${n(rows.length - S.max)} not shown. Type part of a name to find one.</span></div>` : ""}`;
  }

  const recentHtml = () => S.changes.length ? `<h3>Recent changes</h3><ul class="small">${S.changes.slice(0, 8).map((c) => `<li>${esc(c.reason)} <span class="muted">(${esc(String(c.started || "").replace("T", " ").slice(0, 16))})</span>
    ${c.can_undo ? `<button class="btn ghost" data-sw="undo" data-id="${esc(c.id)}" data-reason="${esc(c.reason)}">Undo&hellip;</button>` : `<span class="muted">${esc(c.why)}</span>`}</li>`).join("")}</ul>` : "";

  const tabsHtml = () => [["mods", "Mods"], ["plugins", "Plugins"]].map(([k, t]) =>
    `<button class="tab${S.tab === k ? " on" : ""}" role="tab" aria-selected="${S.tab === k}" data-sw="tab" data-tab="${k}">${t}${S.data ? ` (${n((S.data[k] || []).length)})` : ""}</button>`).join("");

  function view() {
    return F.detail({ title: "Mods on or off", crumbs: `<a href="#home">Home</a> &rsaquo; <a href="#full/fixit">Fix it</a>`,
      what: `<p>The mods and plugins of your MO2 profile. You can turn each one on or off here, a mod together with its plugins.</p>`,
      why: `<p>Turning a mod off is a quick way to find out if it causes a problem. But the game does not start when a plugin is on and one it needs is off. Concord looks for that first and tells you.</p>`,
      todo: `<p>Close MO2 and the game. Find the mod and press Turn off. You see what changes before anything is done, and Undo puts it back.</p>`,
      body: `<div class="tabs" role="tablist" data-part="sw-tabs">${tabsHtml()}</div>
      <div class="row"><label class="small" for="sw-find">Find</label><input id="sw-find" type="text" value="${esc(S.find)}" placeholder="part of a name" autocomplete="off" spellcheck="false">
        <label class="small" for="sw-show">Show</label><select id="sw-show">${[["all", "On and off"], ["on", "Only on"], ["off", "Only off"]].map(([k, t]) => `<option value="${k}"${S.show === k ? " selected" : ""}>${t}</option>`).join("")}</select>
        <button class="btn" data-sw-again>&#x21BB; Read again</button></div>
      ${cmd("mo2 list")}
      <div data-part="sw-list">${listHtml()}</div>
      <div data-part="sw-recent">${recentHtml()}</div>` });
  }

  function draw() {
    for (const [part, html] of [["sw-tabs", tabsHtml], ["sw-list", listHtml], ["sw-recent", recentHtml]]) {
      const el = document.querySelector(`[data-part="${part}"]`);
      if (el) el.innerHTML = html();
    }
  }

  async function plan(ctx, args) {
    const r = await ctx.adapter.call(args.concat(["--json"])).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const p = r.exit_code === 0 ? (F.lastJson(r.stdout) || {}).plan : null;
    if (!p) F.toast(`&#x2716; ${esc(F.firstLine(r) || "Concord could not plan this change.")}`);
    return p;
  }

  // the preview in a dialog, then the change. withPlugins: the mod and its plugins in one step
  async function turn(ctx, kind, name, on, withPlugins) {
    const args = ["mo2", "set", "--" + kind, name, on ? "--on" : "--off"].concat(withPlugins ? ["--with-plugins"] : []);
    const word = on ? "on" : "off";
    F.toast("&#x23F3; Looking at what this changes. With many plugins this takes a few seconds. Nothing is changed yet.", true);
    const p = await plan(ctx, args);
    if (!p) return;
    const ok = await ctx.openModal(`<h2 id="modal-title">Turn ${esc(name)} ${word}?</h2>
      <ul>${(p.lines || []).map((l) => `<li>${esc(l)}</li>`).join("")}</ul>
      ${(p.warnings || []).map((w) => `<div class="panel" role="alert">${badge("amber", "Note")} ${esc(w)}</div>`).join("")}
      <p class="small">No mod file is changed or deleted. Concord copies MO2's lists first, writes the change down in History, and can undo it. MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button>${withPlugins ? `<button class="btn" data-close="only">Only the mod&hellip;</button>` : ""}<button class="btn primary" data-close="ok">Turn it ${word}</button></div>
      ${cmd(args.concat(["--apply"]).join(" "))}`);
    if (ok === "only") { await turn(ctx, kind, name, on, false); return; }
    if (ok !== "ok") return;
    const title = `Turn ${name} ${word}`;
    const j = await F.write(ctx, title, args.concat(["--apply"]), { id: "mo2" });
    S.at = 0;
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, title, j, { next: "Want it back? Press Undo now, before you open MO2. Otherwise start MO2: it reads its lists when it starts.",
      undo: "Undo under Recent changes, below the list, works until MO2 is opened. MO2 then writes its lists again, so after that change it back in MO2 itself." });
  }

  async function busy(b, work) {
    if (b.disabled) return;
    b.disabled = true;
    try { await work(); } finally { if (b.isConnected) b.disabled = false; }
  }

  function click(ctx, b) {
    const act = b.dataset.sw;
    if (act === "tab") { S.tab = b.dataset.tab; S.max = ROWS; draw(); return; }
    if (act === "more") { S.max += ROWS; draw(); return; }
    busy(b, async () => {
      if (act !== "undo") { await turn(ctx, b.dataset.kind, b.dataset.name, act === "on", b.dataset.kind === "mod" && b.dataset.plugins !== "0"); return; }
      await F.fixit.undo(ctx, b.dataset.id, b.dataset.reason);
      await load(ctx.adapter, true);
      draw();
    });
  }

  F.pages.push({
    route: /^full\/switch(\/|$)/, render: view,
    bind(root, ctx) {
      const find = $("#sw-find", root), show = $("#sw-show", root), again = $("[data-sw-again]", root);
      find.addEventListener("input", () => { S.find = find.value; S.max = ROWS; draw(); });
      show.addEventListener("change", () => { S.show = show.value; S.max = ROWS; draw(); });
      again.addEventListener("click", () => busy(again, async () => {
        await load(ctx.adapter, true);
        draw();
        if (!S.error) F.toast("&#x2714; Read again.");
      }));
      // the rows are drawn anew while typing: one listener for each part, not one per button
      $$('[data-part^="sw-"]', root).forEach((el) => el.addEventListener("click", (e) => { const b = e.target.closest("[data-sw]"); if (b) click(ctx, b); }));
      load(ctx.adapter).then(draw);
    }
  });
  F.switch = { S, view, load, pick, listHtml, recentHtml, turn };
})(window.Concord);
