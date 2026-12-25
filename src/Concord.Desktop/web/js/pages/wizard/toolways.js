// The three ways to give Concord a helper program (tooldrop_1224; the owner, 24 Dec: "really clearly tell people to just
// drag and drop its helper programs ... or point concord to their installation folders"). Get ready, Settings and Your
// tools draw the same box in the same order:
//   1  Install it for me (only a program on Concord's fixed list, row.get) or, for the others, the program's own page
//   2  Have the zip? Drop it anywhere on this window, or Choose the zip...
//   3  Already installed? Show Concord its folder
// and handle what the window's host says about a drop or a pick (BridgeHost.ToolAnswerAsync):
//   { refused }            why nothing was set, in one sentence
//   { archive, path }      a zip, 7z or rar: the install dialog opens (full/install/page.js)
//   { choose, dropId }     more than one program in that folder: which one?
//   { ask, folder, ... }   a folder outside Concord's tools folder: copy it in, or use it where it is?
//   { exe, tool, label }   set
window.Concord = window.Concord || {};
(function (C) {
  const { $, $$, esc, badge, ext } = C.util;
  const B = C.B;

  // the CLI's names -> what the person reads. zip: Concord can install it from its zip
  const TOOLS = {
    housecarl: { label: "houseCARL", exe: "housecarl-mcp.exe", zip: true, page: B.HOUSECARL_PAGE, what: "Reads the plugins in your list. The plugin check and your MCM menus' hotkeys need it." },
    resaver: { label: "ReSaver++", exe: "resaverpp-cli.exe", zip: true, page: B.RESAVER_PAGE, what: "Looks deeper into your saves and makes cleaned copies of them." },
    ffmpeg: { label: "ffmpeg", exe: "ffmpeg.exe", zip: true, page: "https://ffmpeg.org/download.html", what: "Turns a video into pictures, so your AI app can look at it." },
    pitfalls: { label: "Papyrus Pitfalls", exe: "papyrus-pitfalls.exe", zip: true, page: "https://www.nexusmods.com/skyrimspecialedition/mods/204994", what: "Adds more rules to the script check. For people who write scripts." },
    wham: { label: "WHAM", exe: "nexus-api-tool.exe", zip: true, page: "https://github.com/cecell/wham-nexus-api-tool/releases", what: "Looks up mods on Nexus for your AI app." },
    "7z": { label: "7-Zip", exe: "7z.exe", zip: false, page: "https://www.7-zip.org/", what: "Opens .7z and .rar files." },
  };
  // the page's own ids (tools.json, Settings) -> the CLI's names
  const ALIAS = { resaverpp: "resaver", papyrus_pitfalls: "pitfalls", seven_zip: "7z" };
  const toolId = (id) => ALIAS[id] || id;
  const setName = (id) => id === "resaver" ? "resaverpp" : id;
  const size = (n) => n >= 1048576 ? `${Math.round(n / 1048576)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`;
  const host = (u) => { try { return new URL(u).hostname; } catch { return u; } };

  // houseCARL's own setup program is for AI apps. Said in full-size text, before the three ways (LEAD_NOTE_1)
  const setupNote = (mode) => mode === "ai"
    ? `<div class="b-hcnote" data-part="hc-note"><b>You use an AI app: houseCARL-Setup.exe is your way.</b> It adds houseCARL to your AI app. Then show Concord its folder below. If you want houseCARL for Concord alone, drop the zip here.</div>`
    : `<div class="b-hcnote" data-part="hc-note"><b>Do not run houseCARL-Setup.exe. It is only for AI apps.</b> Drop the zip here, Concord does the rest.<div>No AI needed: Concord starts it itself. You do not need its setup program.</div></div>`;

  // the .NET a program needs (row.runtime, setup --json), a line of its own (LEAD_NOTE_2). own: Concord lends it the .NET
  // it brings; found: Windows has it; missing: where to get it and what to pick there
  function runtimeLine(rt, mode) {
    if (!rt) return "";
    const page = ext(rt.page, "Get .NET from Microsoft").replace("<a ", '<a class="btn" '), pick = `<div class="small">On that page pick <b>${esc(rt.pick)}</b>. Then press Check again.</div>`;
    const body = rt.state === "missing" ? `<b>&#x2716; ${esc(rt.name)}: missing. ${esc(rt.tool)} cannot start without it.</b> ${page}${pick}<div class="small muted">The .NET inside Concord only works for Concord.</div>`
      : rt.state === "own" ? `&#x2714; ${esc(rt.tool)} runs on the .NET that comes with Concord (${esc(rt.version)}). Nothing to install.${mode === "ai" && !rt.system
        ? `<div class="mt6"><b>Your AI app starts ${esc(rt.tool)} without Concord, and then Windows needs .NET.</b> It is missing. ${page}${pick}</div>` : ""}`
      : `&#x2714; ${esc(rt.name)}: found (${esc(rt.version)}).`;
    return `<div class="b-runtime" data-part="runtime" data-state="${esc(rt.state)}">${body}</div>`;
  }

  // the box itself. row: the tool's row of setup --json (get, zip_here), when there is one; opts: { mode, internet, page }
  function box(id, row, opts) {
    const t = TOOLS[id], o = opts || {}, g = row && row.get, page = o.page || t.page, never = o.internet === "never";
    const one = g ? `<b>Let Concord get it</b>
        <button class="btn primary" data-b-get="${id}"${never ? ' disabled aria-disabled="true"' : ""}>Install it for me</button>
        <div class="small muted">${never ? "Off: your Internet setting is Never. Use the zip instead." : `${esc(t.label)} ${esc(g.version)}, ${size(g.size)}, from ${esc(host(g.from))}. You see everything before it starts.`}</div>`
      : `<b>Get it</b>${page ? `<div>${ext(page, "Get " + t.label).replace("<a ", '<a class="btn" ')}</div><div class="small muted">Opens its page in your browser.</div>` : `<div class="small muted">Concord has no download page for it.</div>`}`;
    const two = t.zip ? `<b>Have the zip?</b><div class="dropzone slim b-tooldrop" data-part="tooldrop-hint">&#x2B07; Drop it anywhere on this window</div>
        <button class="btn" data-b-zip="${id}">Choose the zip&hellip;</button>${g && page ? `<div class="small muted">No zip yet? ${ext(page, "Get " + t.label)}</div>` : ""}`
      : `<b>Run its installer</b><div class="small muted" data-part="tooldrop-hint">${esc(t.label)} comes with its own installer. Then press Check again.</div>
        <button class="btn ghost" data-b-recheck>&#x21BB; Check again</button>`;
    return `<div class="b-ways" data-part="ways" data-ways="${id}">
      <div class="b-wayfor">${esc(t.what)}</div>${id === "housecarl" ? setupNote(o.mode) : ""}
      ${row && row.zip_here ? `<div class="b-ziphere" data-part="zip-here"><b>The zip is here, press Install.</b> <span class="mono small">${B.pathBreaks(row.zip_here)}</span> <button class="btn primary" data-b-ziphere="${esc(row.zip_here)}" data-tool-id="${id}">Install</button></div>` : ""}
      <div class="b-waygrid"><div class="b-way" data-way="get">${one}</div><div class="b-way" data-way="zip">${two}</div>
        <div class="b-way" data-way="folder"><b>Already installed? Show Concord its folder</b><div class="small muted">Or drop the folder, or its .exe, on this window.</div>
          <div class="row"><button class="btn" data-b-toolfolder="${id}">Choose the folder&hellip;</button><button class="btn ghost" data-b-settool="${esc(setName(id))}" title="${esc(t.exe)}">Pick the .exe&hellip;</button></div></div></div></div>`;
  }
  // ---------- a newer version, and the version before (0.2.4): row.update of setup --json ----------
  const never = (o) => (o && o.internet) === "never";
  const OFF = "Off: your Internet setting is Never.";
  const off = (o) => never(o) ? ' disabled aria-disabled="true"' : "";
  // the button for a version Concord can put in, else where it is
  const updateBtn = (id, u, o) => u.newer.can ? `<button class="btn primary" data-b-toolupdate="${id}"${off(o)}>Update</button>` : ext(u.newer.page, `${TOOLS[id].label} ${u.newer.version}`).replace("<a ", '<a class="btn" ');
  function newer(id, row, o) {
    const u = row && row.update;
    if (!u) return "";
    const nw = u.newer, last = u.tried ? `Concord tried ${esc(C.util.day(u.tried))} and got no usable answer from GitHub.` : u.looked ? `Concord last looked ${esc(C.util.day(u.looked))}.` : "Concord has not looked yet.";
    const line = !nw ? "" : `<div data-part="tool-newer-is"><b>${esc(u.line)}</b> ${updateBtn(id, u, o)}<div class="small muted">${nw.can
      ? `${never(o) ? OFF + " " : ""}${size(nw.size)}, from ${esc(host(nw.from))}. Concord makes sure the file is exactly the one GitHub lists and tries it once before it takes the place of yours. It may be newer than the version Concord was tested with. Your version is kept and your settings stay. Where the new version replaces a settings file you changed, yours lies beside it.`
      : `${esc(String(nw.why || "").replace(/\.$/, ""))}.`}${u.note ? ` ${esc(u.note)}.` : ""}</div></div>`;
    const back = u.before == null ? "" : `<button class="btn ghost" data-b-toolback="${id}">${u.before_is_newer ? `Use ${esc(u.before || "the newer version")} again` : `Go back to the version before${u.before ? ` (${esc(u.before)})` : ""}`}</button>`;
    return `<div class="b-newer" data-part="tool-newer" data-for="${id}"${nw ? ' data-state="newer"' : ""}>${line}
      <div class="row">${back}<button class="btn ghost" data-b-toollook="${id}"${off(o)}>Look for newer versions</button><span class="small muted">${last}${never(o) ? " " + OFF : ""}</span></div></div>`;
  }
  // Home: one calm line for each program with a newer version
  const LINES = ["housecarl", "wham"];
  function newerLines(setup, internet) {
    const o = { internet }, rows = ((setup && setup.checks) || []).filter((r) => LINES.includes(r.id) && r.status !== "off" && r.status !== "missing" && r.update && r.update.newer);
    return rows.map((r) => `<div class="panel small row nowrap-row" role="status" data-part="tool-newer-line" data-for="${esc(r.id)}">${badge("grey", "Newer version")} <span class="grow1">${esc(r.update.line)}${
      r.update.newer.can ? never(o) ? ` ${OFF}` : " One press updates it. Your version is kept." : ` ${esc(String(r.update.newer.why || "").replace(/\.$/, ""))}.`}</span>${updateBtn(r.id, r.update, o)}</div>`).join("");
  }

  // open while the program is missing, folded behind one line once it is there
  function ways(name, row, opts) {
    const id = toolId(name);
    if (!TOOLS[id]) return "";
    const html = box(id, row, opts);
    return runtimeLine(row && row.runtime, opts && opts.mode) + newer(id, row, opts) + (opts && opts.there ? `<details class="b-fold small" data-part="ways-more"><summary class="muted pointer">Use another copy</summary>${html}</details>` : html) + toolDropMsg(id);
  }

  // ---------- what the host said ----------
  // The row's note stays through the page being drawn again (dropNote, for half a minute).
  let dropNote = null, wired = null;
  function toolDropMsg(where) {
    const html = dropNote && dropNote.where === where && Date.now() < dropNote.until ? dropNote.html : "";
    return `<div data-part="tooldrop-msg" data-for="${esc(where)}" aria-live="polite">${html}</div>`;
  }
  const own = (where) => $(`[data-part="tooldrop-msg"][data-for="${where}"]`);
  const msgBox = (where) => wired && (own(where) || own("any"));
  // said in the row (or on the panel); a page with neither says it in a dialog
  function say(where, html) {
    let b = msgBox(where);
    if (!b) {
      B.modal(`<h2 id="modal-title">What you dropped</h2><div data-part="tooldrop-dialog"></div><div class="row end"><button class="btn primary" data-close>OK</button></div>`);
      b = $('[data-part="tooldrop-dialog"]');
    }
    if (!b) { B.toast(html); return null; }
    b.innerHTML = html;
    if (b.scrollIntoView) b.scrollIntoView({ block: "nearest" });
    return b;
  }
  const clear = (b) => { if (b.closest("#modal")) B.closeModal(); else b.innerHTML = ""; };
  const redraw = () => { B.forgetSetup(); if (wired && wired.onSet) wired.onSet(); else if (C.app && C.app.toolsSet) C.app.toolsSet(); };
  // after an update or a way back: the page with tool rows asks again, and Home's rows are read again behind it (one look for both)
  const redrawAll = () => { answer = null; const row = wired && wired.onSet; redraw(); if (row && C.app && C.app.setupAgain) C.app.setupAgain(); };

  // what `tools newer` answered goes into the rows Home already has; true when something is new there
  let answer = null;
  function takeNewer(j) {
    answer = j;
    const rows = ((C.app && C.app.setup) || {}).checks || [];
    let changed = false;
    for (const t of (j && j.tools) || []) {
      const row = rows.find((r) => r.id === t.name);
      if (!row) continue;
      const was = row.update && row.update.newer ? row.update.newer.version : null, is = t.update && t.update.newer ? t.update.newer.version : null;
      if (was !== is) changed = true;
      row.update = t.update;
    }
    return changed;
  }
  // state\\setup.json was read again (a scan, another page): it may be older than that answer
  function keepNewer() {
    for (const t of (answer && answer.tools) || []) {
      const row = ((C.app.setup || {}).checks || []).find((r) => r.id === t.name);
      if (row && t.update && (!row.update || String(row.update.looked || "") < String(t.update.looked || ""))) row.update = t.update;
    }
  }
  // By itself, once for each start of the window: concord.exe asks GitHub at most once a day, and only when the Internet
  // setting is Allow; otherwise it answers with what it knows. A stopped or an older concord.exe says nothing here
  async function quietLook(a) {
    const app = C.app || {}, rows = (app.setup && app.setup.checks) || [];
    if (!app.info || !app.info.workspace || !rows.some((r) => LINES.includes(r.id) && (r.status === "ok" || r.status === "warn"))) return false;
    if (a.kind === "bridge" && !(app.info.capabilities || []).includes("tools-update")) return false;
    let r;
    try { r = await a.call(["tools", "newer", "--json"], { online: (app.settings || {}).internet === "allow" }); } catch { return false; }
    let j = null;
    try { j = JSON.parse(r.stdout); } catch { return false; }
    return takeNewer(j);
  }
  // the buttons work on every page (Home has the line too), so one listener for the window
  document.addEventListener("click", (e) => {
    const b = e.target.closest && e.target.closest("[data-b-toolupdate],[data-b-toolback],[data-b-toollook]");
    if (!b || b.disabled || !installer()) return;
    const ctx = Object.assign(installCtx(C.app.a), { rerender: redrawAll }), d = b.dataset;
    if (d.bToolupdate) installer().update(ctx, TOOLS[d.bToolupdate].label);
    else if (d.bToolback) installer().back(ctx, TOOLS[d.bToolback].label);
    else installer().lookNewer(ctx);
  });

  // the install dialogs (full/install/page.js) over whatever page is open
  const installer = () => C.full && C.full.install;
  function installCtx(a) {
    const s = (C.full && C.full.shell) || {};
    return { adapter: a, a, openModal: s.openModal, closeModal: s.closeModal, rerender: redraw };
  }
  function installZip(a, id, path) {
    if (!installer()) return B.toast("This window cannot install a zip yet.");
    return installer().open(installCtx(a), id ? TOOLS[id].label : null, path);
  }
  function refused(where, why) {
    if (dropNote && dropNote.where === where) dropNote = null; // an earlier "Set by you" note no longer stands there
    return say(where, `<div class="err small" role="alert" data-state="refused">&#x2716; Not set: ${esc(String(why).replace(/\.$/, ""))}. Nothing was changed.</div>`);
  }
  const words = (e) => (e && e.message) || String(e);
  function handle(a, r, where) {
    if (!r || r.ignored) return;
    if (r.refused) return refused(where, r.refused);
    if (r.archive) return installZip(a, r.tool && TOOLS[toolId(r.tool)] ? toolId(r.tool) : null, r.path);
    // the same drop again, with the person's answer: the host kept its path under dropId
    const answer = (b, sel, target) => {
      if (b) $$(sel, b).forEach((btn) => btn.addEventListener("click", async () => {
        const to = target(btn);
        clear(b);
        try { handle(a, await a.routeDrop(r.dropId, to), where); } catch (e) { refused(where, words(e)); }
      }));
    };
    if (r.choose && r.choose.length)
      return answer(say(where, `<div class="small" data-state="choose">This folder holds more than one tool Concord runs. Which one did you mean?
          <div class="row mt6">${r.choose.map((c) => `<button class="btn ghost" data-b-droptool="${esc(c.tool)}" title="${esc(c.exe)}">${esc(c.label)}</button>`).join("")}</div></div>`), "[data-b-droptool]", (btn) => "settool:" + btn.dataset.bDroptool);
    if (r.ask) {
      const copy = r.can_copy === false ? "" : `<button class="btn${r.recommend ? " primary" : ""}" data-b-copytool>Copy it into Concord's tools folder${r.recommend ? " (recommended)" : ""}</button>`;
      const b = say(where, `<div class="b-ask" data-state="ask"><b>&#x2714; This is ${esc(r.label)}.</b> <span class="small mono">${B.pathBreaks(r.folder)}</span>
          <div class="row mt6">${copy}<button class="btn" data-b-usetool>Use it where it is</button></div>
          ${r.recommend ? `<div class="small muted">It is in a folder that people empty. ${copy ? "Concord's own copy stays." : "Concord cannot copy it from here: move it with its files into a folder of its own that stays, then show Concord that one."}</div>` : ""}</div>`);
      answer(b, "[data-b-usetool]", () => "use:" + r.tool);
      if (b) $$("[data-b-copytool]", b).forEach((btn) => btn.addEventListener("click", () => { clear(b); installZip(a, toolId(r.tool), r.folder); }));
      return;
    }
    if (r.exe) {
      const html = `<div class="small" data-state="set">&#x2714; Set by you: Concord uses <span class="mono">${esc(r.exe)}</span> for ${esc(r.label || r.tool)}.</div>`;
      dropNote = { where: wired && own(r.tool) ? r.tool : where, html, until: Date.now() + 30000 };
      if (msgBox(dropNote.where)) say(dropNote.where, html);
      B.toast(`&#x2714; Concord remembers ${esc(r.exe)}.`);
      redraw();
    }
  }
  function onDrop(a, d) {
    if (!d || !/^settool:/.test(d.target || "")) return;
    const where = d.target.slice(8);
    if (d.error) return refused(where, words(d.error));
    handle(a, d.tool, where);
  }

  // a page with tool rows: its buttons, its drops, and what to draw again (onSet). Returns the cleanup function
  function wireToolDrop(root, a, onSet) {
    const me = { onSet }, click = (attr, f) => $$(`[${attr}]`, root).forEach((b) => b.addEventListener("click", () => f(b)));
    wired = me;
    click("data-b-get", (b) => installer() && installer().get(installCtx(a), TOOLS[b.dataset.bGet].label));
    click("data-b-ziphere", (b) => installZip(a, b.dataset.toolId, b.dataset.bZiphere));
    click("data-b-zip", async (b) => {
      try { const r = await a.pickFile({ kind: "archive" }); if (r && r.path) installZip(a, b.dataset.bZip, r.path); } catch (e) { refused(b.dataset.bZip, words(e)); }
    });
    click("data-b-toolfolder", async (b) => {
      const id = b.dataset.bToolfolder;
      try { handle(a, await a.pickFolder({ target: "settool:" + id }), id); } catch (e) { refused(id, words(e)); }
    });
    if (!a.on) return () => { if (wired === me) wired = null; };
    const offDrag = a.on("drag", (d) => document.body.classList.toggle("b-dragging", !!(d && d.over)));
    const offDrop = a.on("drop", (d) => { document.body.classList.remove("b-dragging"); onDrop(a, d); });
    return () => { offDrag(); offDrop(); document.body.classList.remove("b-dragging"); if (wired === me) wired = null; };
  }
  // every other page (plug.js, once per window): a drop there works too, and is answered in a dialog
  function dropAnywhere(a) {
    let veil = null;
    const show = (on) => {
      if (on && !veil && !wired && !$(".dropveil")) {
        veil = document.createElement("div");
        veil.className = "dropveil";
        veil.setAttribute("aria-hidden", "true");
        veil.dataset.part = "tool-veil";
        veil.innerHTML = `<div><div class="b-icon40">&#x2B07;</div><b>Drop a helper program</b><div class="muted">Its zip, its folder or its .exe. Concord looks at it first.</div></div>`;
        document.body.appendChild(veil);
      }
      if (!on && veil) { veil.remove(); veil = null; }
    };
    a.on("drag", (d) => show(!!(d && d.over)));
    a.on("drop", (d) => { show(false); if (!wired) onDrop(a, d); });
  }

  Object.assign(B, { TOOLS, toolId, ways, newerLines, takeNewer, keepNewer, quietLook, redrawTools: () => { if (wired) redraw(); }, runtimeLine, toolDropMsg, toolRefused: (tool, why) => refused(toolId(tool), why), wireToolDrop, dropAnywhere });
})(window.Concord);
