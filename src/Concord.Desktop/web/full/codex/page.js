// Codex one-click connect (DESIGN 10.4, 11.3; screenshots 03e_, 03g_, 03h_). Three parts, each with confirm and undo:
//   server     a marked block [mcp_servers.concord] at the end of config.toml (backup first; timeouts 30 / 1260; the env
//              table only when `setup --json` says Concord would not find houseCARL otherwise)
//   guide      Concord's skills + the three helpers; the AGENTS.md note is OPTIONAL and OFF unless ticked; when
//              CODEX_HOME\AGENTS.override.md exists the box is disabled with the plain reason, and AGENTS.override.md is
//              never written, changed or deleted
//   housecarl  a second marked block [mcp_servers.housecarl]
// Every dialog shows `concord connect codex --part X --dry-run --json` (lane A's ConnectResult): the exact change; the click
// runs the same command with --yes instead of --dry-run, with the dialog's one-time token. Undo by hash: an edited block,
// or damaged or doubled markers, gets the difference and the backup's place, never a blind cut (Concord does not put a
// backup back for you: the file is yours to open); a [mcp_servers.concord] table Concord did not add gets no write at all.
// Routes: #full/codex, and for the review #full/codex/<server|guide|guide-override|housecarl|existing|undo-edited>.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, cmd, $$ } = C.util;

  // the Codex row of setup --json (found, found_by, config_file, guide) plus, per part, whether Concord's lines are there
  // now: a dry run that answers "already" (server, housecarl) or the row's guide flag
  async function codexState(a) {
    const r = await F.cachedCall(a, ["setup", "--json", "--mode", "ai"], () => { if (/^#full\/codex/.test(location.hash) && F.ctx && F.ctx.rerender) F.ctx.rerender(); }, true);
    let row = null;
    try { row = (JSON.parse(r.stdout).ai_apps || []).find((x) => x.id === "codex") || null; } catch { row = null; }
    if (!row) return null;
    const c = F.read.codexApp(row);
    if (c.found && c.concord == null) {
      const [srv, hc, guide] = await Promise.all([dry(a, "server"), dry(a, "housecarl"), dry(a, "guide", ["--agents-note"])]);
      c.concord = !!srv.already;
      c.housecarl = !!hc.already;
      // the user's own [mcp_servers.housecarl] (not Concord's marked block): it works, Concord neither claims nor removes it
      c.housecarl_own = !!hc.existing_table;
      c.housecarl_missing = !!hc.error;
      c.guide = c.guide != null ? !!c.guide : !!guide.already;
      c.agents_override = c.agents_override != null ? c.agents_override : !!guide.agents_override;
    }
    return c;
  }
  async function dry(a, part, extra) {
    const r = await a.call(["connect", "codex", "--part", part, "--dry-run", "--json"].concat(extra || []));
    const j = F.lastJson(r.stdout);
    if (!j) return { error: F.firstLine(r) || "Concord gave no answer." };
    return F.read.codex(j);
  }

  // ---------- dialog bodies ----------
  const after = `<p class="small">Afterwards: start a new Codex session. <span class="mono">/mcp</span> lists concord.</p>`;
  function serverBody(d) {
    if (d.existing_table) return [`Concord is already in Codex's settings`, `<p>Your <span class="mono">config.toml</span> already has a <span class="mono">[mcp_servers.concord]</span> part that Concord did not add (you or <span class="mono">codex mcp add</span> did). Two would break the file, so Concord adds nothing.</p>
      <div class="pathbox" data-fs="ws-pre">${esc(d.existing_text)}</div><p class="small">It stays as it is. If it works for you, there is nothing to do.</p>`, `<button class="btn primary" id="no" data-close>Leave it as it is</button>`];
    return [`Add Concord to Codex?`, `<p>Codex keeps its connections in one settings file, shared by the Codex command line, its editor add-on and the ChatGPT app. Concord adds these lines at the end, between two marker lines:</p>
      <div class="pathbox" data-fs="ws-pre">${esc(d.file)}\n\n${esc(d.block)}</div>
      <ul><li>First a copy of the file is kept: <span class="mono small">${esc(d.backup)}</span>. Nothing above the marker lines changes.</li>
        <li>Why these lines: Codex's default wait is too short for some checks, so Concord asks for more. Read-only checks run straight away; anything that writes asks you in Codex first.${d.env_needed ? " One more line tells Concord where houseCARL is, because it would not find it on its own on this PC." : " Concord finds houseCARL by itself (its tools folder, or Codex's own houseCARL entry), so no extra setting is needed."}</li>
        <li><b>To undo:</b> Remove takes out exactly the lines between the markers, with the line breaks it added, so the file is as it was. If you changed those lines yourself, Concord shows you the difference and offers the backup instead.</li></ul>${after}`,
      `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Add it</button>`];
  }
  function guideBody(d, note) {
    const box = d.agents_override
      ? `<label class="muted"><input type="checkbox" disabled> Also add a short note to Codex's AGENTS.md</label>
         <p data-fs="m-6px-0-0">${badge("grey", "Skipped")} You have an <span class="mono">AGENTS.override.md</span>, so Codex reads that file instead of AGENTS.md and would never see the note. Concord does not touch AGENTS.override.md. The skills above work without the note.</p>`
      : `<label><input type="checkbox" data-note${note ? " checked" : ""}> Also add a short note to Codex's AGENTS.md <span class="muted">(optional, off unless you tick it)</span></label>
         <p class="muted" data-fs="m-6px-0-0-22px">Under 2 KB at the end of <span class="mono">${esc(d.agents_file)}</span>, between marker lines that say Concord added it: which tool to use for what, and "read with Concord before any change". Your own text stays as it is. Concord never touches AGENTS.override.md.</p>`;
    return [`Add Concord's skills to Codex?`, `<ul><li>Concord's skills (step-by-step guides for each kind of check) are copied to <span class="mono small">${esc(d.skills_dir)}\\concord-*</span> (${esc(d.skills)} skills), and its three helpers for the long settle work to <span class="mono small">${esc(d.agents_dir)}\\concord-*.toml</span>.</li>
        <li>One line in the skills tells Codex to start long live checks in the background and look back every few minutes, so no single call outlasts Codex's wait.</li></ul>
      <div class="panel small" data-fs="m-8px-0">${box}</div>
      <ul><li><b>To undo:</b> Remove deletes only the files it copied, and the marked note if you ticked it.</li></ul>`,
      `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Add</button>`];
  }
  const housecarlBody = (d) => d.existing_table ? [`houseCARL is already in Codex's settings`, `<p>Your <span class="mono">config.toml</span> already has a <span class="mono">[mcp_servers.housecarl]</span> part that Concord did not add (you or <span class="mono">codex mcp add</span> did). Two would break the file, so Concord adds nothing.</p>
      <div class="pathbox" data-fs="ws-pre">${esc(d.existing_text)}</div><p class="small">It stays as it is, and Remove never takes it out. If it works for you, there is nothing to do.</p>`, `<button class="btn primary" id="no" data-close>Leave it as it is</button>`]
    : [`Add houseCARL to Codex?`, `<p>Adds a second marked block to <span class="mono small">${esc(d.file)}</span>, so Codex can use houseCARL directly (patch plugins, record fixes, lookups):</p>
      <div class="pathbox" data-fs="ws-pre">${esc(d.block)}</div>
      <ul><li>A backup first, as for Concord's block. <b>To undo:</b> Remove takes the block out.</li><li class="small muted">houseCARL brings many tools, so each Codex session starts a little slower with it.</li></ul>`,
    `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Add</button>`];
  const undoBody = (d, part) => d.undo && d.undo.ok === false
    ? [`Concord's lines in config.toml were changed`, `<p>The lines between Concord's markers are not the ones Concord wrote${d.undo.reason === "markers" ? " (a marker line is missing or doubled)" : ""}, so Concord will not cut them out blindly. This is the difference:</p>
        <div class="logtail" data-fs="ws-pre">${esc(d.undo.diff)}</div>
        ${d.undo.backup ? `<p>Concord kept a copy of the file from before it added its lines: <span class="mono small">${esc(d.undo.backup)}</span>. You can put it back yourself (anything you changed after that is lost then), or take Concord's lines out of the file by hand.</p>` : `<p>Take Concord's lines out of the file by hand, or leave them.</p>`}`,
      `<button class="btn primary" id="no" data-close>OK</button>`]
    : [`Remove ${part === "guide" ? "Concord's skills" : part === "housecarl" ? "houseCARL" : "Concord"} from Codex?`, `<p>${part === "guide" ? `Deletes only the files Concord copied${d.writes_note ? ", and the marked note in AGENTS.md" : ""}.` : `Takes out exactly the lines between Concord's markers, with the line breaks it added. The rest of <span class="mono small">${esc(d.file)}</span> stays as it is.`}</p>`,
      `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Remove</button>`];

  // ---------- the flow ----------
  async function add(ctx, part) {
    let note = false;
    for (;;) {
      const d = await dry(ctx.adapter, part, part === "guide" && note ? ["--agents-note"] : []);
      if (d.error) { await ctx.openModal(`<h2 id="modal-title">Concord could not prepare this</h2><div class="err" role="alert"><p class="mono small">${esc(d.error)}</p></div><div class="row" data-fs="jc-flex-end"><button class="btn primary" id="no" data-close>OK</button></div>`); return; }
      const [t, body, btns] = part === "server" ? serverBody(d) : part === "guide" ? guideBody(d, note) : housecarlBody(d);
      const r = await ctx.openModal(`<h2 id="modal-title">${t}</h2>${body}<div class="row" data-fs="jc-flex-end-mt-12px">${btns}</div>${cmd(`connect codex --part ${part}${note ? " --agents-note" : ""}   (dry run first; --undo removes it)`)}`,
        (m) => { const c = m.querySelector("[data-note]"); if (c) c.addEventListener("change", () => { note = c.checked; ctx.closeModal("again"); }); });
      if (r === "again") continue;
      if (r !== "ok") return;
      const args = ["connect", "codex", "--part", part, "--yes", "--json"].concat(part === "guide" && note && !d.agents_override ? ["--agents-note"] : []);
      const j = await F.write(ctx, "Add to Codex", args, { id: "connect" });
      const res = j && F.lastJson(j.stdout);
      F.forgetCall();
      if (res && (res.state === "added" || res.state === "already")) F.toast("&#x2714; Added. Start a new Codex session to use it.");
      else if (j) F.toast(`&#x2716; Not added: ${esc((res && res.message) || (j.error && j.error.first_line) || "the step did not finish")}`);
      if (F.ctx && F.ctx.rerender) F.ctx.rerender();
      return;
    }
  }
  async function undo(ctx, part) {
    const d = await dry(ctx.adapter, part, ["--undo"]);
    if (d.error) { await ctx.openModal(`<h2 id="modal-title">Concord could not prepare this</h2><div class="err" role="alert"><p class="mono small">${esc(d.error)}</p></div><div class="row" data-fs="jc-flex-end"><button class="btn primary" id="no" data-close>OK</button></div>`); return; }
    const [t, body, btns] = undoBody(d, part);
    const r = await ctx.openModal(`<h2 id="modal-title">${t}</h2>${body}<div class="row" data-fs="jc-flex-end-mt-12px">${btns}</div>${cmd(`connect codex --part ${part} --undo`)}`);
    if (r !== "ok") return;
    const j = await F.write(ctx, "Remove from Codex", ["connect", "codex", "--part", part, "--undo", "--yes", "--json"], { id: "undo" });
    const res = j && F.lastJson(j.stdout);
    F.forgetCall();
    if (res && (res.state === "removed" || res.state === "not-added")) F.toast("&#x2714; Removed.");
    else if (j) F.toast(`&#x2716; Not removed: ${esc((res && res.message) || (j.error && j.error.first_line) || "the step did not finish")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  async function view(ctx) {
    const c = await codexState(ctx.adapter);
    if (!c || !c.found) return `<div class="crumbs"><a href="#home">Home</a> &rsaquo; Concord in Codex</div><h1>Concord in Codex</h1><div class="panel"><p>Codex was not found on this PC. Concord looked in: <span class="mono small">${esc(c && c.looked_in ? c.looked_in.join("; ") : "CODEX_HOME\\config.toml, %USERPROFILE%\\.codex\\config.toml")}</span>.</p><p class="small muted">Install Codex (or the ChatGPT app), then open this page again.</p></div>`;
    const row = (part, name, adds, on, label) => `<tr><td>${on ? badge("green", "Added") : badge("amber", "Not added")}</td><td><b>${name}</b><br><span class="small muted">${adds}</span></td>
      <td class="nowrap"><div class="row" data-fs="jc-flex-end">${on ? `<button class="btn ghost" data-undo="${part}">Remove</button>` : `<button class="btn${part === "server" ? " primary" : ""}" data-add="${part}">${label}&hellip;</button>`}</div></td></tr>`;
    return `<div class="crumbs"><a href="#home">Home</a> &rsaquo; Concord in Codex</div><h1>Concord in Codex</h1>
      <p class="muted">Found by: <span class="mono small">${esc(c.found_by)}</span>. Concord changes Codex's files only with your click, shows the exact change first, and Remove undoes it.</p>
      <div class="panel"><table class="ck"><tbody>
        ${row("server", "Concord in Codex", "Codex can run Concord's checks and read its notes when you ask it in plain words", c.concord, "Add to Codex")}
        ${row("guide", "Concord's skills and helpers for Codex", "step-by-step guides Codex follows for each kind of check, and three helpers for the long settle work (a short AGENTS.md note is optional, off unless you tick it)", c.guide, "Add the skills")}
        ${c.housecarl_own ? `<tr><td>${badge("green", "Yours")}</td><td><b>houseCARL in Codex</b><br><span class="small muted">Your own houseCARL entry is in Codex's settings. Concord did not add it, so it leaves it as it is and offers no Remove.</span></td><td></td></tr>` : c.housecarl_missing && !c.housecarl ? `<tr><td>${badge("grey", "Needs houseCARL")}</td><td><b>houseCARL in Codex</b><br><span class="small muted">Install houseCARL first (Settings &gt; Tools), then add it here.</span></td><td></td></tr>` : row("housecarl", "houseCARL in Codex", "Codex can also use houseCARL directly: make patch plugins, fix records, look things up", c.housecarl, "Add houseCARL to Codex")}
      </tbody></table></div>
      ${c.agents_override ? `<div class="panel small">${badge("grey", "AGENTS.override.md")} You have an AGENTS.override.md in Codex's folder. Codex reads it instead of AGENTS.md, so Concord offers no AGENTS.md note. The skills work without it.</div>` : ""}
      ${cmd("setup --json --mode ai   (ai_apps: codex) · connect codex --part server|guide|housecarl [--dry-run] [--undo]")}`;
  }

  F.pages.push({
    route: /^full\/codex(\/|$)/, render: view,
    bind(root, ctx, parts) {
      $$("[data-add]", root).forEach((b) => b.addEventListener("click", () => add(ctx, b.dataset.add)));
      $$("[data-undo]", root).forEach((b) => b.addEventListener("click", () => undo(ctx, b.dataset.undo)));
      const p = parts[2];
      if (p === "server" || p === "guide" || p === "housecarl" || p === "guide-override" || p === "existing") add(ctx, p === "guide-override" ? "guide" : p === "existing" ? "server" : p);
      if (p === "undo-edited") undo(ctx, "server");
    }
  });
  F.codex = { add, undo, dry };
})(window.Concord);
