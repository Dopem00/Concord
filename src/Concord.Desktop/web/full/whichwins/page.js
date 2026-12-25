// Which mod wins: the Home card and its detail view (DESIGN 4.2, 4.3, section 5 rows "Which mod wins").
// Reads state\conflicts.summary.json (concord-conflicts-summary/1, written by `which --conflicts` beside its rows) and falls
// back to counting the rows of state\conflicts.jsonl when an older Concord has not written it. The lookup runs `which PATH --json` (W2), or the
// `--out` form that exists today. Nothing here judges a conflict: Concord compares the copies, the page arranges them.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, $ } = C.util;
  const SUMMARY = "state\\conflicts.summary.json", ROWS = "state\\conflicts.jsonl", OUT = "gui\\which.jsonl", OUT_READ = "state\\gui\\which.jsonl"; // --out NAME lands in the state folder

  const lines = (t) => t == null ? null : t.split(/\r?\n/).filter((l) => l.trim()).map((l) => JSON.parse(l));
  // copies are in MO2's order, lowest priority first, so the winner is the last copy
  const winnerOf = (row) => row.copies[row.copies.length - 1];
  // Concord's names for the two places that are no mod (VirtualData.GameLayer, OverwriteLayer), in words
  const named = (t) => String(t || "").replace("<game Data>", "the game's own files").replace("<overwrite>", "MO2's Overwrite");
  const label = (c) => named(c.layer) + (c.loose ? "" : c.archive ? ` [${c.archive}]` : "");

  // the summary object, or the same numbers counted from the rows (older Concord)
  function summarise(rows) {
    const real = rows.filter((r) => r.real && !r.made), pairs = new Map(), made = new Map();
    rows.filter((r) => r.real && r.made).forEach((r) => made.set(winnerOf(r).layer, (made.get(winnerOf(r).layer) || 0) + 1));
    real.forEach((r) => {
      const w = winnerOf(r).layer;
      r.copies.slice(0, -1).forEach((c) => { if (c.layer !== w && !c.same_as_winner) { const k = w + "\u0000" + c.layer; pairs.set(k, (pairs.get(k) || 0) + 1); } });
    });
    return {
      paths: rows.length, real: real.length, unknown: rows.filter((r) => r.unknown).length,
      identical: rows.filter((r) => !r.real && !r.unknown).length, made: [...made].map(([mod, paths]) => ({ mod, paths })).sort((a, b) => b.paths - a.paths), own: 0, counted_here: true,
      pairs: [...pairs].map(([k, v]) => ({ winner: k.split("\u0000")[0], loser: k.split("\u0000")[1], n: v })).sort((a, b) => b.n - a.n).slice(0, 10)
    };
  }

  // the rows are a big file (56 MB on 2,400 mods): read only when the page is asked for them, or when there is no summary
  let open = false;
  async function load(a, withRows) {
    const sum = await a.read(SUMMARY), rows = withRows || !sum ? await a.readText(ROWS).then(lines) : null;
    if (!sum && !rows) return null;
    return { sum: F.read.conflicts(sum) || summarise(rows || []), rows };
  }

  const chain = (list, winIdx) => `<div class="chain">${list.map((x, k) => `${k ? "<i>&#x25B8;</i>" : ""}<span class="${k === winIdx ? "win" : ""}">${esc(x)}</span>`).join("")}</div>`;

  F.homeCards.push({
    id: "conflicts", order: 60,
    async render(ctx) {
      const d = await load(ctx.adapter);
      if (!d) return `<a class="card" href="#card/conflicts"><div class="head"><span aria-hidden="true">&#x21C4;</span><h3>Which mod wins</h3>${badge("grey", "Not checked yet")}</div>
        <div class="big">Concord has not compared your mods' files yet.</div><div class="small muted">The next full check does it, or open the card and press Check again.</div>
        <div class="foot"><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("which --conflicts")}</a>`;
      const s = d.sum, top = s.pairs.find((p) => ![p.winner, p.loser].some((x) => /^</.test(x))) || s.pairs[0];
      return `<a class="card" href="#card/conflicts">
        <div class="head"><span aria-hidden="true">&#x21C4;</span><h3>Which mod wins</h3>${badge("grey", "For reference")}</div>
        <div class="big">${n(s.real)} files where mods really differ.</div>
        <div class="small muted">${n(s.identical)} more are identical copies, so they are no conflict.${top ? ` Biggest: ${esc(named(top.winner))} over ${esc(named(top.loser))} (${n(top.n)} files).` : ""}</div>
        <div class="foot"><span>Loose files and archives</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("which --conflicts")}</a>`;
    }
  });

  // the lookup: `which PATH --json` (W2) when this Concord has it, else the --out file that exists today
  async function lookup(a, path) {
    let r = await a.call(["which", path, "--json"]);
    if (r.exit_code === 0 && r.stdout.trim().startsWith("{")) return JSON.parse(r.stdout);
    r = await a.call(["which", path, "--out", OUT]);
    if (r.exit_code !== 0) return { error: (r.stderr || r.stdout || "").split(/\r?\n/)[0] };
    const rows = lines(await a.readText(OUT_READ)) || [];
    const w = rows.find((x) => x.path.toLowerCase() === path.toLowerCase().replace(/\\/g, "/")) || rows[0] || { path, winner: null, providers: [] };
    // Concord names a file no mod has ABSENT
    return w.winner === "ABSENT" ? Object.assign({}, w, { winner: null }) : w;
  }

  function lookupResult(w) {
    if (!w) return "";
    if (w.error) return `<div class="err" role="alert"><h3>&#x2716; The lookup stopped</h3><p class="mono small">${esc(w.error)}</p></div>`;
    if (!w.winner) return `<div class="panel" role="status"><h3 class="mono">${esc(w.path)}</h3><p>No mod in your list has this file. Check the spelling: a path inside Data, with forward or back slashes, for example <span class="mono">meshes/armor/iron/cuirass.nif</span>.</p></div>`;
    const list = [...w.providers].reverse().map(named);
    return `<div class="panel" role="status"><h3 class="mono">${esc(w.path)}</h3><p><b>Wins: ${esc(named(w.winner))}</b> ${w.loose ? "(a loose file)" : w.archive ? `(in ${esc(w.archive)})` : ""}</p>
      ${chain(list, 0)}<p class="small muted" data-fs="mt-8px">Left wins. ${list.length > 1 ? `${list.length - 1} other ${list.length === 2 ? "copy is" : "copies are"} hidden under it.` : "Only one mod has this file."}</p></div>`;
  }

  async function view(ctx, parts) {
    const a = ctx.adapter, filter = decodeURIComponent(parts[3] || ""), d = await load(a, open || !!filter);
    const q = decodeURIComponent(parts[2] || "");
    const w = q ? await lookup(a, q) : null;
    if (!d) return F.detail({ title: "Which mod wins", args: ["which", "--conflicts"], what: "<p>Where two or more mods ship the same file, the one lower in MO2's left pane wins.</p>",
      why: "<p>When the wrong copy wins, a patch or a fix does nothing.</p>", todo: "<p>Press Check again to compare your mods' files. It takes about a minute on a big list.</p>",
      body: `${lookupForm(q)}${lookupResult(w)}<div class="panel"><h3>Not compared yet</h3><p class="muted">Concord has no comparison for this list yet. The lookup above still works.</p></div>` });
    const s = d.sum, real = (d.rows || []).filter((r) => r.real && !r.made);
    const shown = (filter ? real.filter((r) => r.path.includes(filter.toLowerCase()) || r.copies.some((c) => named(c.layer).toLowerCase().includes(filter.toLowerCase()))) : real).slice(0, 25);
    const copy = `Which mod wins (Concord): ${s.paths} files with 2+ copies, ${s.real} really differ, ${s.identical} identical, ${s.unknown} not compared.\n`
      + s.pairs.slice(0, 5).map((p) => `- ${named(p.winner)} over ${named(p.loser)}: ${p.n} files`).join("\n");
    return F.detail({ title: "Which mod wins", args: ["which", "--conflicts"], report: "state\\conflicts.md", copy,
      what: `<p>Where two or more mods ship the same file, the one lower in MO2's left pane wins. Concord compares the copies, so identical files are not counted as conflicts.</p>`,
      why: `<p>When the wrong copy wins, a patch or a fix does nothing. Most conflicts are on purpose, and that is fine.</p>`,
      todo: `<p>Look up a file to see who wins. If the wrong mod wins, move it in MO2. Concord does not reorder for you.</p>`,
      body: `${lookupForm(q)}${lookupResult(w)}
      <div class="grid2"><div class="panel"><h3>Who overrides whom most</h3>${s.pairs.length ? `<table><thead><tr><th>Wins</th><th>Over</th><th>Files</th></tr></thead><tbody>${s.pairs.map((p) => `<tr><td>${esc(named(p.winner))}</td><td>${esc(named(p.loser))}</td><td>${n(p.n)}</td></tr>`).join("")}</tbody></table>` : `<p class="muted">No mod overrides another with different files.</p>`}</div>
      <div class="panel"><h3>Counts</h3><dl class="kv"><dt>Files with 2+ copies</dt><dd>${n(s.paths)}</dd><dt>Really differ</dt><dd>${n(s.real)}</dd>${(s.made || []).length ? `<dt>Made by a tool</dt><dd>${n(s.made.reduce((t, x) => t + x.paths, 0))} (as intended)</dd>` : ""}${s.own ? `<dt>A mod over its own archive</dt><dd>${n(s.own)} (no conflict)</dd>` : ""}<dt>Identical copies</dt><dd>${n(s.identical)} (no conflict)</dd><dt>Not compared</dt><dd>${n(s.unknown)} (too big for the time budget)</dd></dl>
        ${(s.made || []).length ? `<p class="small muted" data-part="made">${esc(s.made.slice(0, 4).map((x) => x.mod).join(", "))}${s.made.length > 4 ? ` and ${n(s.made.length - 4)} more` : ""}: a tool made these files from your mods, so they are meant to win. Did you switch on, move or update a mod after that? Then run the tool again: Concord cannot always see it.</p>` : ""}
        ${(s.notes || []).map((t) => `<p class="small" data-part="conflict-note">${esc(t)}</p>`).join("")}
        ${s.counted_here ? `<p class="small muted">Counted by this window from the rows file: this Concord writes no summary yet.</p>` : ""}</div></div>
      <div class="panel"><div class="row" data-fs="jc-space-between"><h3>Files where mods differ</h3>
        <form class="row" data-filter role="search"><label class="small muted" for="wwf">Filter by file or mod</label><input id="wwf" type="text" value="${esc(filter)}" data-fs="width-220px"><button class="btn ghost">Filter</button></form></div>
        ${!d.rows ? `<p class="small muted">${n(s.real)} files. The full list can be big, so Concord opens it only when you ask. That can take a few seconds.</p><button class="btn" data-ww-rows>Show the files</button>`
          : shown.length ? shown.map((r) => `<p class="mono small" data-fs="m-10px-0-4px">${esc(r.path)}</p>${chain(r.copies.slice().reverse().map(label), 0)}`).join('<hr data-fs="hr-line">')
          : `<p class="muted">${filter ? "No file or mod matches this filter." : "None."}</p>`}
        ${real.length > shown.length && !filter ? `<p class="small muted">${n(real.length - shown.length)} more in the full report.</p>` : ""}</div>` });
  }

  const lookupForm = (q) => `<form class="lookup" data-which-lookup role="search"><label for="q2" data-fs="color-var-text-font-weight-600">Look up a file</label>
    <input id="q2" type="text" value="${esc(q)}" placeholder="for example scripts/ski_configbase.pex" aria-label="A file path inside Data"><button class="btn">Look up</button></form>${cmd("which <file> --json")}`;

  F.pages.push({
    route: /^card\/conflicts(\/|$)/, render: view,
    bind(root, ctx, parts) {
      const f = $("form[data-which-lookup]", root);
      if (f) f.addEventListener("submit", (e) => { e.preventDefault(); const v = $("#q2", root).value.trim(); if (!v) return F.toast("&#x2716; Type a file path first, for example scripts/ski_configbase.pex."); location.hash = "#card/conflicts/" + encodeURIComponent(v); });
      const all = $("[data-ww-rows]", root);
      if (all) all.addEventListener("click", () => { all.disabled = true; all.textContent = "Reading the list\u2026"; open = true; ctx.rerender(); });
      const g = $("form[data-filter]", root);
      if (g) g.addEventListener("submit", (e) => { e.preventDefault(); open = true; location.hash = `#card/conflicts/${parts[2] || ""}/${encodeURIComponent($("#wwf", root).value.trim())}`; });
      return () => { if (!location.hash.startsWith("#card/conflicts")) open = false; };
    }
  });
  F.whichwins = { summarise, winnerOf, lookup };
})(window.Concord);
