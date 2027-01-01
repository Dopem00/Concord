// My Concord patches (lane refreshall): which of the patches Concord wrote still fit the list, and one button that writes
// the others again.
// - `patches refresh` is the preview: every patch is worked out again without itself and compared with the file that is there
//   (state\patch-refresh.json); MO2's mods stay as they are. A cleaned copy whose plugin changed is cleaned again on a copy.
// - `patches refresh --apply` writes exactly that preview, all patches or none (a write: token).
// - `patches changes --json` lists the refreshes; `patches undo ID --apply` takes one back whole (a write: token).
// - Other people's patches are the Patch tracking card's (docs/steward/PATCH-TRACKING.md).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, plural, day, $$ } = C.util;
  const FILE = "state\\patch-refresh.json";
  const PREVIEW = ["patches", "refresh"], WITH_XEDIT = PREVIEW.concat("--run-xedit");
  const STATE = { right: ["green", "Still right"], "source changed": ["amber", "Out of date"], "no longer needed": ["amber", "Not needed any more"],
    "changed by you": ["grey", "Not as Concord wrote it"], "loads too early": ["amber", "Loads too early"], "ask again": ["amber", "Needs your answer"], "not checked": ["grey", "Not checked"] };
  // these kinds are more than a plugin in a folder of its own: the row says what it is
  const KIND = { face: "Dark faces", recipe: "Recipe lines", update: "Plugin update" };
  const ORDER = ["ask again", "source changed", "no longer needed", "loads too early", "changed by you", "not checked", "right"];
  const patches = (c) => `${c} patch${c === 1 ? "" : "es"}`;
  // a command in a sentence is for the command line; the sentence itself names what to press
  const words = (t) => String(t || "").replace(/ \('concord [^']*'\)/g, "");
  const list = (items) => items && items.length ? `<ul class="small">${items.map((t) => `<li>${esc(words(t))}</li>`).join("")}</ul>` : "";
  const upper = (s) => { const t = words(s); return t ? t[0].toUpperCase() + t.slice(1) + (/[.!?]$/.test(t) ? "" : ".") : ""; };
  let error = "";

  function row(p, stopped) {
    const [color, label] = STATE[p.state] || ["grey", p.state];
    const next = stopped ? "" : p.action === "rebuild" ? "Refresh writes it again." : p.action === "remove" ? "Refresh takes it out." : "";
    return `<li class="item" data-patch="${esc(p.mod)}"><div class="row"><b>${esc(p.mod)}</b>${KIND[p.kind] ? badge("grey", KIND[p.kind]) : ""}${badge(color, label)}${p.enabled ? "" : badge("grey", "Off in MO2")}</div>
      <p class="small">${esc(upper(p.why))} ${next}</p>${p.blocked ? `<p class="small"><b>What to do:</b> ${esc(upper(p.blocked))}</p>` : ""}${list((p.ask || []).map(upper))}${list((p.notes || []).map(upper))}
      ${p.state === "ask again" && p.kind === "clash" ? `<p class="small"><a href="#card/recordclashes">Open Record clashes</a></p>` : p.kind === "land" ? `<p class="small"><a href="#card/landback">Open Put lost land back</a></p>` : ""}
      ${p.items && p.items.length ? `<details><summary class="small">What the new one changes</summary>${list(p.items)}</details>` : ""}</li>`;
  }

  function checked(r, stopped) {
    const rows = (r.patches || []).slice().sort((a, b) => ORDER.indexOf(a.state) - ORDER.indexOf(b.state));
    const again = rows.filter((p) => p.action === "rebuild").length, out = rows.filter((p) => p.action === "remove").length;
    const mine = rows.filter((p) => p.state === "changed by you").length, land = rows.filter((p) => p.kind === "land" && !p.blocked && p.state === "not checked").length;
    const waiting = rows.filter((p) => p.action === "none" && p.state !== "right").length - mine - land;
    const todo = [again ? `${patches(again)} to write again` : "", out ? `${patches(out)} to take out` : ""].filter(Boolean).join(", ");
    const others = [...new Set(rows.filter((p) => p.action !== "none").flatMap((p) => p.other_profiles || []))];
    // right for this profile only: the other one may have other mods
    const alsoIn = [...new Set(rows.filter((p) => p.state === "right").flatMap((p) => p.other_profiles || []))];
    const half = rows.some((p) => p.plugin_only);
    const look = [waiting ? `${waiting === 1 ? "One patch needs" : `${waiting} patches need`} a look from you.` : "",
      mine ? `${mine === 1 ? "One patch is" : `${mine} patches are`} not as Concord wrote ${mine === 1 ? "it" : "them"}.` : ""].filter(Boolean).join(" ");
    const head = !rows.length ? `<p role="status">Concord found no patch of its own here that it can check.</p>`
      : todo ? `<div class="row"><b>${todo}.</b>${stopped ? "" : `<button class="btn primary" data-refresh="${again + out}" data-profiles="${esc(JSON.stringify(others))}" data-key="${esc(r.key || "")}">Refresh</button>`}</div>${look ? `<p class="small">${look} Refresh leaves ${waiting + mine === 1 ? "it" : "them"} alone.</p>` : ""}`
      : look ? `<p role="status">Nothing to refresh. ${look}</p>`
      : half || land || (r.not_checked || []).length + (r.notes || []).length ? `<p role="status">${rows.length === land ? "" : rows.length - land === 1 ? "The patch Concord checked still fits your list." : `The ${patches(rows.length - land)} Concord checked still fit your list.`} Not everything was checked: see below.</p>`
      : `<p role="status">${badge("green", "All right")} All your Concord patches still fit your list.</p>`;
    return `<div class="card" data-part="patches">${head}<p class="small muted">Checked ${esc(day(r.taken))}, profile ${esc(r.profile)}. ${stopped ? "This is the result from before the refresh stopped. Check again after the undo." : "If you changed mods since then, check again."}${alsoIn.length
      ? ` ${alsoIn.length === 1 ? "Another profile uses" : "Other profiles use"} some of these patches too: ${esc(alsoIn.join(", "))}. To check there, change the profile in Settings.` : ""}</p>
      ${half ? `<div class="row"><button class="btn" data-check-xedit>Check cleaned plugins with xEdit too</button><span class="small muted">This can take some minutes for each one.</span></div>` : ""}
      ${rows.length ? `<ul class="patchlist">${rows.map((p) => row(p, stopped)).join("")}</ul>` : ""}${list((r.notes || []).map(upper))}
      <p class="small muted">${(r.not_checked || []).length ? `<b>Not checked:</b> ${esc(r.not_checked.join(", "))}. ` : ""}This page checks xEdit fixes, your "Put mine back" answers from Record clashes, repairs of broken links, cleaned plugins,
        copied dark face files, recipe lines and plugin update patches.
        It does not check Concord's lost land, plugins Concord updated in their place, its setting or hotkey mods, or patches by other people.</p></div>`;
  }

  const past = (changes) => !changes.length ? "" : `<div class="card" data-part="refreshes"><h3>Earlier refreshes</h3><ul class="patchlist">${changes.map((c) =>
    `<li class="item"><div class="row"><span>${esc(day(c.when))}: ${esc((c.mods || []).join(", ") || "no patch")}</span>${c.can_undo
      ? `<button class="btn" data-undo-refresh="${esc(c.id)}" data-count="${(c.mods || []).length}">Undo</button>` : ""}</div>
      ${c.can_undo && (c.half_done || !c.why) ? "" : `<p class="small muted">${esc(upper((c.outcome || c.why).replace(/\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d/, (t) => day(t))))}</p>`}</li>`).join("")}</ul></div>`;

  // a refresh Concord was stopped in: until its undo, some patches may be missing
  const half = (changes) => changes.filter((c) => c.half_done).map((c) => `<div class="err" role="alert" data-part="half"><p class="small">${esc(upper(c.half_done))}</p>${c.can_undo
    ? `${c.why ? `<p class="small">${esc(upper(c.why))}</p>` : ""}<button class="btn primary" data-undo-refresh="${esc(c.id)}" data-count="${(c.mods || []).length}" data-stopped>Undo</button>`
    : `<p class="small">${esc(upper(c.why))}</p><button class="btn" data-look-again>Look again</button>`}</div>`).join("");

  async function view(ctx) {
    const r = await ctx.adapter.read(FILE).catch(() => null);
    const c = await ctx.adapter.call(["patches", "changes", "--json"]).catch(() => null);
    let changes = [], lost = !c || c.exit_code !== 0;
    try { if (!lost) changes = JSON.parse(c.stdout).changes || []; } catch { lost = true; }
    const stopped = changes.some((x) => x.half_done), undo = changes.some((x) => x.half_done && x.can_undo);
    return F.detail({ title: "My Concord patches",
      what: `<p>The patches Concord wrote for you, and whether each one still fits your list.</p>`,
      why: `<p>A patch holds a copy of some values from your mods. When a mod is updated, an old patch can put the old values back over the new ones.</p>`,
      todo: `<p>Check your patches after you update or move mods. Refresh writes the ones that are out of date again, all of them or none. You can undo it.</p>`,
      body: `${half(changes)}<div class="row"><button class="btn${r ? "" : " primary"}" data-check-patches${stopped ? " disabled" : ""}>${r ? "Check my patches again" : "Check my patches"}</button>
        <span class="small muted">${stopped ? (undo ? "First press Undo above." : "First do what it says above, then press Look again.") : "This changes nothing in your mods. If a cleaned plugin was updated, xEdit cleans a copy, which can take some minutes."}</span></div>
        ${error ? `<div class="err" role="alert"><p class="small">${F.lineHtml(error)}</p></div>` : ""}
        ${r ? checked(r, stopped) : `<div class="card" data-part="patches"><p role="status">${changes.length ? "Not checked since the last refresh or undo." : "Not checked yet."}</p></div>`}
        ${lost ? `<p class="small muted">Concord could not read the list of earlier refreshes.</p>` : past(changes.filter((c) => !c.half_done))}` });
  }

  const redraw = () => /^#full\/patches/.test(location.hash) && F.ctx && F.ctx.rerender ? F.ctx.rerender() : null;

  async function check(ctx, args = PREVIEW) {
    error = "";
    const id = await F.runRead(ctx, "Check my Concord patches", args, { say: "looking at each one. The page fills in when it ends." });
    if (!id) return;
    const j = await F.ended(ctx, id);
    if (j.state !== "done") error = j.state === "stopped" ? "You stopped the check." : (j.error && j.error.first_line) || "Concord did not finish the check.";
    await redraw();
  }

  async function refresh(ctx, count, others = [], key = "") {
    const ok = await ctx.openModal(`<h2 id="modal-title">Refresh ${patches(count)}?</h2>
      <p>Concord writes these patches again from your mods as they are now, and takes out the ones you do not need any more.</p>
      ${others.length ? `<p><b>This changes your other ${others.length === 1 ? "profile" : "profiles"} too:</b> ${esc(others.join(", "))}. MO2 keeps one copy of a patch for all profiles. Afterwards, change the profile in Settings and check your patches there.</p>` : ""}
      <ul><li>Your own mods are not changed, and neither is a patch you edited.</li><li>The old patches go into Concord's backups.</li>
        <li>If one of them fails, Concord puts the others back. If it cannot, it tells you what to do.</li><li>If your list changed since the check, Concord writes nothing and checks again.</li></ul>
      <p class="small muted">MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Refresh</button></div>`);
    if (ok !== "ok") return;
    error = "";
    const j = await F.write(ctx, "Refresh my Concord patches", PREVIEW.concat("--apply", key ? ["--shown", key] : []), { id: "patches" });
    await redraw();
    await F.result(ctx, "Refresh my Concord patches", j, { next: `${F.MO2_SHOW}.`, undo: "Press Undo under Earlier refreshes, on this page." });
  }

  async function undo(ctx, id, count, stopped) {
    const ok = await ctx.openModal(`<h2 id="modal-title">Undo this refresh?</h2>
      <p>${stopped ? "Concord puts back the old patches it can. A new one it had begun goes into Concord's backups. One you changed or made again since stays as it is, and Concord tells you which." : `${count === 1 ? "The patch goes" : `The ${count} patches go`} back to the way ${count === 1 ? "it was" : "they were"} before the refresh. If you changed one since, Concord stops and changes nothing.`}</p>
      <p class="small muted">MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Undo it</button></div>`);
    if (ok !== "ok") return;
    error = "";
    const j = await F.write(ctx, "Undo the refresh", ["patches", "undo", id, "--apply"], { id: "patches" });
    await redraw();
    await F.result(ctx, "Undo the refresh", j, { next: `${F.MO2_SHOW}. Then check your patches again.`, undo: "Check your patches and refresh them again." });
  }

  F.pages.push({
    route: /^full\/patches(\/|$)/, render: view,
    bind(root, ctx) {
      const once = (b, f) => async () => { if (b.disabled) return; b.disabled = true; try { await f(); } finally { if (b.isConnected) b.disabled = false; } };
      $$("[data-check-patches]", root).forEach((b) => b.addEventListener("click", once(b, () => check(ctx))));
      $$("[data-refresh]", root).forEach((b) => b.addEventListener("click", once(b, () => refresh(ctx, +b.dataset.refresh, JSON.parse(b.dataset.profiles || "[]"), b.dataset.key))));
      $$("[data-look-again]", root).forEach((b) => b.addEventListener("click", once(b, redraw)));
      $$("[data-check-xedit]", root).forEach((b) => b.addEventListener("click", once(b, () => check(ctx, WITH_XEDIT))));
      $$("[data-undo-refresh]", root).forEach((b) => b.addEventListener("click", once(b, () => undo(ctx, b.dataset.undoRefresh, +b.dataset.count, "stopped" in b.dataset))));
    }
  });
  F.myPatches = { check, refresh, undo };
})(window.Concord);
