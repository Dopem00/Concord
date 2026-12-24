// Navmesh (lane concordnav1221, brought onto concord-next by lane concord_desktop_wave3_ui: `concord navmesh`): the ground
// people walk on. The page reads state\navmesh\report.json (concord-navmesh-report/1, written by `navmesh check`): the
// score out of 100, the worst places in plain words, whose navmesh wins there and what a re-bake of that place would
// touch; state\navmesh\preflight.json (concord-navmesh-preflight/1, written by `navmesh preflight CELLS`): which outdoor
// cells a navmesh bake would refuse or fail on, and why; and state\navmesh\plan-nvpp.json (written by `navmesh plan nvpp`):
// the long-distance routes (NAVI preferred pathing) rebuilt for this load order, with the hubs that moved and the routes
// no longer reachable. All three commands only read the plugins (no houseCARL, nothing in the game or MO2 changes), so
// they run as checks without a token. Writing the NAVI patch (`navmesh nvpp patch`) stays on the command line. Nothing
// here judges a mod: Concord reads the records, the page arranges them.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, day, $ } = C.util;
  const REPORT = "state\\navmesh\\report.json", PREFLIGHT = "state\\navmesh\\preflight.json", NVPP = "state\\navmesh\\plan-nvpp.json", ROWS = "state\\navmesh\\findings.tsv";

  const tone = (score) => score >= 90 ? "green" : score >= 45 ? "amber" : "red";
  const cap = (t) => String(t || "").replace(/^./, (c) => c.toUpperCase());

  function spot(s, i) {
    const crash = s.Worst === "crash";
    const probs = (s.Problems || []).slice(0, 4).map((p) => `<li>${n(p.Count)} ${esc(p.Words)}</li>`).join("");
    const wins = (s.Winners || []).slice(0, 4).map((w) => `${esc(w.Plugin)} (${n(w.Meshes)})`).join(", ");
    const b = s.Rebake;
    const rebake = !b ? `<p class="small muted">A re-bake covers outdoor cells only. This indoor place would be fixed by hand or by a patch.</p>`
      : `<p class="small"><b>A re-bake here</b> would replace ${plural(b.Meshes, "navmesh", "navmeshes")} in ${plural(b.Cells, "cell")}, re-tie ${plural(b.Doors, "door")},
          stitch ${plural(b.NeighbourCells, "neighbouring cell")} and touch ${plural(b.PreferredPaths, "long-distance route")}.
          ${b.LeftOut ? `The pre-flight says ${n(b.WouldBake)} of ${n(b.Cells)} would bake; ${n(b.LeftOut)} would keep the navmesh they have now:` : `The pre-flight says every cell would bake.`}</p>
         ${b.LeftOut ? `<ul class="small">${(b.LeftOutWhy || []).slice(0, 3).map((w) => `<li>${esc(w)}</li>`).join("")}</ul>` : ""}
         ${b.Replaces && b.Replaces.length ? `<p class="small muted">The navmeshes it would replace come from ${b.Replaces.slice(0, 4).map((w) => `${esc(w.Plugin)} (${n(w.Meshes)})`).join(", ")}.</p>` : ""}`;
    return `<details class="item" data-part="nav-spot"${i === 0 ? " open" : ""}><summary><span class="t">${i + 1}. ${esc(s.Place)}${s.Area && !String(s.Place).includes(s.Area) ? ` <span class="muted">(${esc(s.Area)})</span>` : ""}</span>
        ${crash ? badge("red", "Can crash the game") : badge("amber", plural(s.Findings, "problem"))}</summary>
      <div class="body"><ul class="small">${probs}</ul>
        ${wins ? `<p class="small"><b>Whose navmesh wins here:</b> ${wins}</p>` : ""}
        ${rebake}
        <p class="small muted">Finding numbers for this place: <span class="mono">${esc((s.Ids || []).slice(0, 8).join(", "))}</span>${(s.Ids || []).length > 8 ? " and more" : ""}.</p></div></details>`;
  }

  function preflightBlock(p) {
    const form = `<div class="row"><label class="small" for="navcells">Outdoor cells to check before a bake</label>
        <input id="navcells" type="text" data-fs="width-100" placeholder="for example: 2..5,-12..-9 (Riverwood) or 4,-3;5,-3">
        <button class="btn" data-nav="preflight">Run the pre-flight</button></div>${cmd("navmesh preflight CELLS [--world W] [--reports DIR]")}`;
    if (!p) return `<div class="panel" data-part="nav-preflight"><h3>Before a bake</h3><p class="small">The pre-flight says which cells the navmesh generator would refuse or fail on, and why, so a bake can leave them out up front instead of stopping half-way.</p>${form}</div>`;
    const out = (p.cells || []).filter((c) => !c.bake);
    return `<div class="panel" data-part="nav-preflight"><h3>Before a bake</h3>
      <p>${badge(out.length ? "amber" : "green", out.length ? `${n(out.length)} kept as they are` : "All would bake")} Last pre-flight (${esc(day(p.taken))}, ${esc(p.world)}): <b>${n(p.bake)} of ${n(p.asked)}</b> cells would bake first time.</p>
      ${out.length ? `<ul class="small">${out.slice(0, 12).map((c) => `<li><b>${c.x},${c.y}</b>: ${esc(((c.why || [])[0] || {}).words || "")}. <span class="muted">${esc(((c.why || [])[0] || {}).evidence || "")}</span></li>`).join("")}</ul>${out.length > 12 ? `<p class="small muted">${n(out.length - 12)} more in state\\navmesh\\preflight.tsv.</p>` : ""}` : ""}
      ${(p.notes || []).length ? `<p class="small muted">${p.notes.map(esc).map(cap).join(". ")}.</p>` : ""}
      ${form}</div>`;
  }

  // the long-distance routes (NAVI preferred pathing, NVPP): the share of routes the check found crossing broken ground,
  // and the last route plan (hubs moved off a navmesh that is gone, routes that no longer reach). The plan writes no
  // plugin; the NAVI patch is the command line's (its own merge and repair, verified from disk after writing).
  function nvppStatus(r) {
    if (!r) return ["grey", "Not checked yet"];
    if (!r.nvpp_total) return ["grey", "No long-distance routes"];
    if (!r.nvpp_broken) return ["green", "Every route on sound ground"];
    return [r.nvpp_broken * 4 >= r.nvpp_total ? "red" : "amber", `${n(r.nvpp_broken)} of ${n(r.nvpp_total)} routes cross broken ground`];
  }

  function nvppBlock(r, plan) {
    const [t, word] = nvppStatus(r);
    const moved = (plan && plan.hub_replacements) || [], lost = (plan && plan.unreachable) || [], probs = (plan && plan.verify_problems) || [];
    const rows = (plan && plan.rows) || [], oneWay = rows.filter((x) => (x.OneWayHops || []).length).length, portalOnly = rows.filter((x) => x.Mode === "portal-only").length;
    const planHtml = !plan ? `<p class="small muted">No route plan yet. The plan rebuilds every route between the same hubs on today's ground and lists what changed; it writes no plugin.</p>`
      : `<p>${probs.length ? badge("red", plural(probs.length, "problem") + " in the plan's own check") : badge("green", "The plan checks out")}
          ${lost.length ? badge("amber", plural(lost.length, "route") + " no longer reachable") : ""} ${moved.length ? badge("amber", plural(moved.length, "hub") + " moved") : ""}</p>
        <p class="small">Last route plan: ${plural((plan.hubs || []).length, "hub")}, ${plural((plan.paths || []).length, "route")}${portalOnly ? ` (${n(portalOnly)} only through door-like joins)` : ""}${oneWay ? `; ${plural(oneWay, "route")} with a one-way step` : ""}.
          The routes in force now come from <b>${esc(plan.nvpp_winner_now || "?")}</b>; a patch would load after <b>${esc(plan.load_after || "?")}</b>.</p>
        ${moved.length ? `<ul class="small">${moved.slice(0, 5).map((h) => `<li>A hub on a navmesh that is ${esc(String(h.State || "gone").toLowerCase())} moves to ${esc(h.New)} <span class="muted">(${esc(h.NewWinner)}, ${n(h.Distance)} units away)</span></li>`).join("")}${moved.length > 5 ? `<li class="muted">${plural(moved.length - 5, "more hub")}</li>` : ""}</ul>` : ""}
        ${lost.length ? `<p class="small muted">No longer reachable: ${lost.slice(0, 5).map(esc).join("; ")}${lost.length > 5 ? ` and ${n(lost.length - 5)} more` : ""}.</p>` : ""}
        ${probs.length ? `<ul class="small">${probs.slice(0, 4).map((x) => `<li>${esc(x)}</li>`).join("")}</ul>` : ""}`;
    return `<div class="panel" data-part="nav-nvpp"><h3>Long-distance routes (NVPP)</h3>
      <p class="small">The game keeps a list of preferred routes between far-apart places, so followers and travellers take roads instead of cutting through the wild. A mod that moves or removes navmesh can leave a route pointing at ground that is gone.</p>
      <p>${badge(t, word)}${r && r.nvpp_total ? ` <span class="small muted">From the navmesh check of ${esc(day(r.taken))}.</span>` : ""}</p>
      ${planHtml}
      <div class="row"><button class="btn" data-nav="nvpp">${plan ? "Plan the routes again" : "Plan the routes"}</button></div>
      <p class="small muted">This page only plans: Concord does not write the route patch from here, and nothing in your list changes. Use the plan to see which mod broke a route, then look for a patch between it and the mod the route runs through, or ask on their pages.</p>
      ${cmd("navmesh plan nvpp · navmesh nvpp patch --plugins ... --out PATCH.esp --dry-run")}</div>`;
  }

  async function view(ctx) {
    const a = ctx.adapter;
    const [r, p, plan] = await Promise.all([a.read(REPORT).catch(() => null), a.read(PREFLIGHT).catch(() => null), a.read(NVPP).catch(() => null)]);
    const frame = { title: "Navmesh", args: ["navmesh", "check"],
      what: `<p>The navmesh is the invisible ground the game's people walk on. Mods that add or move buildings change it, and two mods can leave it torn, doubled or pointing at ground that is gone.</p><p class="small muted">Concord reads every plugin's navmesh itself (no houseCARL needed) and leaves out what the base game already has.</p>`,
      why: `<p>Torn or doubled ground makes followers and townspeople stop, turn back or walk into walls. A few faults (a door that points past the end of its navmesh, a navmesh missing from the game's list) can crash the game.</p>`,
      todo: `<p>Look at the worst places first. Each one names whose navmesh wins there, so you know which mods to compare or which patch to look for. Before a navmesh bake, run the pre-flight on the cells you want to bake.</p>` };
    if (!r) return F.detail(Object.assign(frame, {
      body: `<div class="panel" role="status">${badge("grey", "Not checked yet")} Concord has not read your navmeshes yet. Press Check again: it takes about half a minute on a large list.</div>${nvppBlock(r, plan)}${preflightBlock(p)}` }));
    const parts = (r.parts || []).filter((x) => x.Count > 0);
    const body = `<div class="summary"><div class="stat"><div class="n">${badge(tone(r.score), `${r.score} / 100`)}</div><div class="l">navmesh score: ${esc(r.verdict)}</div></div>
        <div class="stat"><div class="n">${n(r.navmeshes)}</div><div class="l">navmeshes in ${n(r.plugins)} plugins</div></div>
        <div class="stat"><div class="n">${n((r.counts || {}).crash || 0)}</div><div class="l">can crash the game</div></div>
        <div class="stat"><div class="n">${r.nvpp_total ? `${n(r.nvpp_broken)} of ${n(r.nvpp_total)}` : "none"}</div><div class="l">long-distance routes through broken ground</div></div></div>
      <div class="panel"><p class="small">Checked ${esc(day(r.taken))}. ${parts.length ? "Where the points went:" : "Nothing beyond what the base game already has."}</p>
        ${parts.length ? `<ul class="small">${parts.map((x) => `<li>${n(x.Lost)} points for ${n(x.Count)} ${esc(x.Name)}</li>`).join("")}</ul>` : ""}
        ${r.baseline ? "" : `<p class="small">${badge("amber", "Not compared with the base game")} ${esc(cap(r.baseline_note || ""))}. Every finding counts as new.</p>`}</div>
      ${(r.spots || []).length ? `<h3>The worst places</h3>${r.spots.map(spot).join("")}` : `<div class="panel">${badge("green", "Nothing to fix")} No problem places beyond what the base game already has.</div>`}
      ${(r.families || []).length ? `<details class="item"><summary><span class="t">Ground one mod sank and a later mod brought back (${n(r.families.length)})</span></summary><div class="body"><ul class="small">${r.families.slice(0, 12).map((f) => `<li>${esc(f)}</li>`).join("")}</ul></div></details>` : ""}
      ${nvppBlock(r, plan)}
      ${preflightBlock(p)}`;
    return F.detail(Object.assign(frame, { report: ROWS, copy: (r.spots || []).map((s, i) => `${i + 1}. ${s.Place}: ${s.Findings} problems`).join("\n"), body }));
  }

  // the cells as the pre-flight takes them: x,y or x0..x1,y0..y1, several joined by ";"
  const CELLS = /^\s*-?\d+\s*(\.\.\s*-?\d+\s*)?,\s*-?\d+\s*(\.\.\s*-?\d+\s*)?(;\s*-?\d+\s*(\.\.\s*-?\d+\s*)?,\s*-?\d+\s*(\.\.\s*-?\d+\s*)?)*;?\s*$/;
  const cellsOk = (s) => CELLS.test(String(s || ""));

  // a navmesh run of this window that ends: the page draws again with the new files
  const isNavJob = (j) => (j.steps || []).some((s) => (s.args || [])[0] === "navmesh");
  const drawn = new Map();

  F.pages.push({
    route: /^full\/navmesh(\/|$)/, render: view,
    bind(root, ctx) {
      const b = $('[data-nav="preflight"]', root);
      if (b) b.addEventListener("click", async () => {
        const cells = (($("#navcells", root) || {}).value || "").trim();
        if (!cellsOk(cells)) { F.toast("&#x2716; Type the cells as x,y or x0..x1,y0..y1 first."); return; }
        b.disabled = true;
        try { await F.runRead(ctx, "Navmesh pre-flight", ["navmesh", "preflight", cells.replace(/\s+/g, "")]); } finally { if (b.isConnected) b.disabled = false; }
      });
      const nb = $('[data-nav="nvpp"]', root);
      if (nb) nb.addEventListener("click", async () => {
        nb.disabled = true;
        try { await F.runRead(ctx, "Plan the long-distance routes", ["navmesh", "plan", "nvpp"]); } finally { if (nb.isConnected) nb.disabled = false; }
      });
      return C.util.onJob(ctx, (d) => {
        const j = d && d.job;
        if (!j || j.state === "running" || !isNavJob(j) || !/^#full\/navmesh/.test(location.hash) || drawn.get(j.id) === j.state) return;
        drawn.set(j.id, j.state);
        if (F.ctx && F.ctx.rerender) F.ctx.rerender();
      });
    }
  });
  F.navmesh = { view, tone, nvppStatus, cellsOk };
})(window.Concord);
