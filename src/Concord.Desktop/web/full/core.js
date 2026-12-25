// The full version's shared parts, in the window and in the preview: the detail frame every card uses (DESIGN 4.3:
// Check again, Copy as text, Full report; What this is / Why it matters / What to do), the toast, the generic buttons
// (data-act="check" runs its plan, "report" opens a workspace report, "copy" copies text), the write helper, and the
// readers that turn what Concord writes (the real file and command shapes) into what the pages draw.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, cmd } = C.util;

  // args: the read-only command a "Check again" runs (an array, never a shell string); steps: when it needs more than one
  // (hotkeys needs the settings sheets first), the commands in order, args the last of them. A plan of steps keeps a
  // "Not done" line for the card when it fails (F.steward.refusedNote(title)), not only the Running page's row
  function detail({ title, args, steps, what, why, todo, body, report, copy, crumbs, again }) {
    if (steps && !args) args = steps[steps.length - 1];
    return `<div class="crumbs">${crumbs || `<a href="#home">Home</a>`} &rsaquo; ${esc(title)}</div>
      <div class="row" data-fs="jc-space-between"><h1>${esc(title)}</h1>
        <div class="row">${args ? `<button class="btn" data-act="check" data-title="${esc(title)}" data-args="${esc(JSON.stringify(args))}"${steps ? ` data-steps="${esc(JSON.stringify(steps))}"` : ""}>&#x21BB; ${again || "Check again"}</button>` : ""}
          ${copy != null ? `<button class="btn" data-act="copy" data-text="${esc(C.util.share.anonymize(copy))}">&#x2398; Copy as text</button>` : ""}
          ${report ? `<button class="btn ghost" data-act="report" data-path="${esc(report)}">Full report</button>` : ""}</div></div>
      ${args ? cmd((steps || [args]).map((s) => s.join(" ")).join(" · then ") + (report ? "   → " + report : "")) : ""}
      <div class="wwd"><div><h4>What this is</h4>${what}</div><div><h4>Why it matters</h4>${why}</div><div><h4>What to do</h4>${todo}</div></div>
      ${body}`;
  }

  // a refusal stays until it is closed, or until the next line takes its place: four seconds are too short to read one.
  // waits: the line stays while Concord works out a question (toastEnd when the question opens; a minute at the most)
  function toast(text, waits) {
    let t = document.getElementById("fulltoast");
    if (!t) { t = document.createElement("div"); t.id = "fulltoast"; t.className = "toast"; t.setAttribute("role", "status"); document.body.appendChild(t); }
    const stays = /^&#x2716;/.test(text);
    t.innerHTML = text + (stays ? ` <button class="btn ghost" data-toast-close>Close</button>` : "");
    if (t.setAttribute) t.setAttribute("role", stays ? "alert" : "status");
    t.onclick = (e) => { if (e.target.closest("[data-toast-close]")) t.remove(); };
    clearTimeout(t._h);
    t._waits = !!waits;
    if (!stays) t._h = setTimeout(() => t.remove(), waits ? 60000 : 4000);
  }
  const toastEnd = () => { const t = document.getElementById("fulltoast"); if (t && t._waits) { clearTimeout(t._h); t.remove(); } };

  // what a search finds, the best match first: the name itself, a name that starts with it, a word in the name that does,
  // a name with it inside, then what only matched elsewhere (a mod by its plugin). Among equals the shorter name first
  function bestFirst(items, q, nameOf) {
    const find = String(q || "").trim().toLowerCase();
    if (!find) return items.slice();
    const words = (t) => " " + t.split(/[^\p{L}\p{N}]+/u).filter(Boolean).join(" "), part = words(find);
    const rank = (name) => name === find ? 0 : name.startsWith(find) ? 1 : !name.includes(find) ? 4 : words(name).includes(part) ? 2 : 3;
    return items.map((x) => { const name = String(nameOf(x)).toLowerCase(); return { x, name, k: rank(name) }; })
      .sort((a, b) => a.k - b.k || a.name.length - b.name.length || (a.name < b.name ? -1 : a.name > b.name ? 1 : 0)).map((o) => o.x);
  }

  // names of mods and plugins offered while typing one: <input data-names="mod|plugin"> (or data-names-from: the select
  // that says which). The names are MO2's own lists; without them the box is a plain one
  const NAMES = 12;
  function namesFor(lists, kind, q) {
    const find = String(q || "").trim().toLowerCase(), all = ((lists || {})[kind === "plugin" ? "plugins" : "mods"] || []).map((x) => x.name);
    return bestFirst(all.filter((x) => x.toLowerCase().includes(find)), find, (x) => x).slice(0, NAMES);
  }
  async function offerNames(input) {
    if (!F.ctx || !F.mo2Lists || F.shell && F.shell.allowed && !F.shell.allowed(["mo2-list"])) return;
    const from = input.dataset.namesFrom && document.querySelector(input.dataset.namesFrom);
    const lists = await F.mo2Lists(F.ctx.adapter).catch(() => null);
    if (!lists || !input.isConnected) return;
    let list = document.getElementById("f-names");
    if (!list) { list = document.createElement("datalist"); list.id = "f-names"; document.body.appendChild(list); }
    list.innerHTML = namesFor(lists, from ? from.value : input.dataset.names, input.value).map((x) => `<option value="${esc(x)}"></option>`).join("");
    input.setAttribute("list", "f-names");
  }
  ["focusin", "input"].forEach((ev) => document.addEventListener(ev, (e) => {
    if (e.target && e.target.matches && e.target.matches("input[data-names]")) offerNames(e.target);
  }));

  // a new or changed mod folder: MO2 lists it when it starts, or after F5 when it is open
  const MO2_SHOW = "Start Mod Organizer 2 (if it is already open, press F5 in it)";

  // a plan through the window's own start (C.app.startPlan: the Internet question, the Running page, the toast) when
  // the full pages sit in web A's shell; the bare adapter in the preview. Resolves the job id (null: not started).
  async function start(ctx, plan, opts) {
    if (C.app && C.app.startPlan && C.app.a === ctx.adapter) return C.app.startPlan(plan, opts || {});
    const s = await ctx.adapter.settings();
    const r = await ctx.adapter.run(plan, Object.assign({ online: s.internet === "allow" }, opts || {}));
    return r && r.job_id;
  }

  // one read-only step; the job event refreshes the page. o.id: the step's own id; o.say: another line for the toast
  async function runRead(ctx, title, args, o) {
    const id = await start(ctx, { title, steps: [{ id: (o && o.id) || args[0], label: title, args }] });
    if (id) toast(`&#x23F3; ${esc(title)}: ${esc((o && o.say) || "running. The page fills in when it ends.")}`);
    return id;
  }

  // the job, once it ended (state done | failed | stopped), from the adapter's job events
  function ended(ctx, jobId) {
    return new Promise((resolve) => {
      const check = (j) => { if (j && j.id === jobId && j.state !== "running") { off(); resolve(j); return true; } return false; };
      const off = ctx.adapter.on("job", (d) => check(d && d.job));
      ctx.adapter.jobs().then((list) => check((list || []).find((j) => j.id === jobId)));
    });
  }

  // draws the page again when its job has ended. Only the pages nothing else redraws: main.js does it for the cards, and
  // Fix it, Navmesh and Performance mode listen for their own jobs
  async function redraw(ctx, jobId) {
    const at = location.hash;
    if (!jobId || !/^#(history|install|full\/(maintain|devbench))(\/|$)/.test(at)) return;
    await ended(ctx, jobId);
    if (location.hash === at && F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  // a write: the host's one-time token for exactly these arguments (asked here, right after the confirm dialog said
  // yes), then the plan runs with it. Resolves the ended job, or null when nothing started.
  async function write(ctx, title, args, opts) {
    const o = opts || {};
    let token;
    try { token = (await ctx.adapter.token(args)).token; }
    catch (e) { toast(`&#x2716; ${esc((e && e.message) || "The window refused this change.")}`); return null; }
    const id = await start(ctx, { title, steps: [{ id: o.id || args[0], label: o.label || title, args }] }, { tokens: { [o.id || args[0]]: token }, token, online: o.online });
    if (!id) return null;
    return o.wait === false ? { id } : ended(ctx, id);
  }

  // after a write (lane w021-winwrite): the result dialog. What Concord said it did (its own lines, or o.lines), the ledger
  // entry it wrote as a link into History (#history/entry/<id>; o.ledger, else the "ledger entry ID" line Concord prints),
  // and how to take it back (o.undo, plain words). A failed or refused run says so and that nothing changed. Resolves when
  // the dialog closes. j: the ended job (null: nothing started)
  const LEDGER_LINE = /\bledger(?: entry|:)\s+([0-9a-f]{12})\b/i;
  const ledgerOf = (lines) => { for (const l of lines || []) { const m = LEDGER_LINE.exec(String(l)); if (m) return m[1]; } return null; };
  const plainLines = (lines) => (lines || []).map(String).filter((l) => l.trim() && !/^\s*[{}[\]"]/.test(l) && !/^\[\d\d:\d\d:\d\d\]/.test(l));
  // the ledger id, the backup's path and the command to undo stay in the job's log: the dialog has the link and Undo in words
  const saidLines = (lines) => lines.map((l) => l.replace(/;?[ ]*undo: concord .*$/, "").replace(/;?[ ]*ledger(?: entry|:)[ ]+(?:[0-9a-f]{12}|written)[ ]*$/i, "")
    .replace(/the lists as they were: .+$/, "Concord kept a copy of the lists as they were.").replace(/^Done [(]change [^)]*[)]:$/, "Done:")
    .replace(/^Undone [0-9][^:]*: /, "Undone: ").replace(/ The undo is change .*$/, "")).filter((l) => l.trim());
  // the dialog has only Close: the Undo button stands on the page behind it
  const UNDO_MO2 = "close this message and press Undo on the page, before you open MO2. MO2 then writes its lists again, so after that change it back in MO2 itself.";
  async function result(ctx, title, j, o) {
    if (!j) return null;
    const opt = o || {}, done = j.state === "done";
    const lines = (opt.lines || (done ? saidLines(plainLines(j.stdout)) : plainLines(j.stdout))).slice(-12);
    // ledger: false - the step wrote nothing down (the ESLifier hand-off changes nothing itself)
    const id = done && opt.ledger !== false ? opt.ledger || ledgerOf(j.stdout) : null;
    const why = !done ? (j.error && j.error.first_line) || "The step did not finish." : "";
    const r = await ctx.openModal(`<h2 id="modal-title">${done ? "&#x2714; " : "&#x2716; Not done: "}${esc(title)}</h2>
      ${done ? "" : `<div class="err" role="alert"><p class="small">${lineHtml(why)}</p><p class="small">Concord changed nothing it did not say above; a step it refuses leaves everything as it was.</p></div>`}
      ${lines.length ? `<ul class="small" data-result data-fs="max-height-220px-overflow-auto">${lines.map((l) => `<li>${esc(l.trim())}</li>`).join("")}</ul>` : ""}
      ${done && opt.next ? `<p class="small">${opt.next}</p>` : ""}
      ${done && opt.undo ? `<p class="small" data-result-undo><b>To take it back:</b> ${opt.undo}</p>` : ""}
      <p class="small">${id ? `<a href="#history/entry/${encodeURIComponent(id)}" data-close="history" data-ledger-link="${esc(id)}">Written down in History (entry ${esc(id)})</a>`
        : done && opt.ledger !== false ? `<a href="#history" data-close="history" data-ledger-link="">See it in History</a>` : "Nothing new in History."}</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn primary" data-close>Close</button></div>`, null, true);
    return r;
  }

  // a read-only call whose answer changes rarely (setup --json for Tool tips and Concord in Codex: ~20 s each): the last
  // answer (up to 10 minutes old) at once, a fresh one behind it when it is older than 15 s; then() runs when that one
  // differs. forgetCall() after a change the page made itself (no-AI re-test 21 Dec, B10)
  const callCache = new Map();
  let callAge = 0;   // up by one at each forgetCall: an answer asked for before it is not kept
  // setup --json: exit 2 (something required is missing) is an answer too; and before a window's first one, the answer the
  // last check left in the workspace (up to a day old; anyMode: the caller reads only what no mode changes) stands in
  // while the fresh one is read. Used once per call, never after forgetCall; then() also runs when the fresh check gave no answer
  const savedTried = new Set();   // the calls that had their turn; "all" after forgetCall
  async function savedSetup(a, args, anyMode) {
    const key = JSON.stringify(args);
    if (args[0] !== "setup" || savedTried.has("all") || savedTried.has(key)) return null;
    savedTried.add(key);
    const d = await a.read("state\\checklist.json").catch(() => null);
    return d && d.rows && (anyMode || d.mode === args[args.indexOf("--mode") + 1]) && Date.now() - Date.parse(d.taken) < 86400000 ? d : null;
  }
  const untimed = (d) => JSON.stringify({ ...d, taken: "" });
  async function cachedCall(a, args, then, anyMode) {
    const key = JSON.stringify(args), hit = callCache.get(key), age = callAge;
    const fresh = () => a.call(args).then((r) => { if (age !== callAge) return r; if (r && (r.exit_code === 0 || (args[0] === "setup" && lastJson(r.stdout)))) callCache.set(key, { r, at: Date.now() }); else callCache.delete(key); return r; });
    if (!hit || Date.now() - hit.at > 600000) {
      const d = hit ? null : await savedSetup(a, args, anyMode);
      if (!d) return fresh();
      fresh().then((r) => { if (then && untimed(lastJson(r && r.stdout)) !== untimed(d)) then(r); }).catch(() => { if (then) then(null); });
      return { exit_code: 0, stdout: JSON.stringify(d) };
    }
    if (Date.now() - hit.at > 15000) fresh().then((r) => { if (then && r && r.stdout !== hit.r.stdout) then(r); }).catch(() => null);
    return hit.r;
  }
  const forgetCall = () => { callCache.clear(); savedTried.add("all"); callAge++; };
  // another list was picked: a page that keeps something of the list shown pushes a function here that drops it
  F.forgets = [];
  const forgetList = () => { forgetCall(); F.forgets.forEach((f) => f()); };

  // the last JSON object a step printed on stdout (tools install --json, connect --json, perf status --json)
  function lastJson(lines) {
    const all = Array.isArray(lines) ? lines : String(lines || "").split(/\r?\n/);
    const t = all.join("\n").trim();
    if (t.startsWith("{")) { try { return JSON.parse(t); } catch { /* below */ } }
    for (let i = all.length - 1; i >= 0; i--) { const l = String(all[i]).trim(); if (l.startsWith("{")) { try { return JSON.parse(l); } catch { /* go on */ } } }
    return null;
  }
  // houseCARL is recommended, not required (the user 21 Dec): a part that needs it says so in one line with its page
  // (the main window's errors.js says the same for a failed check)
  const HOUSECARL_PAGE = "https://www.nexusmods.com/skyrimspecialedition/mods/181738";
  const hcOff = () => !!(C.noHc && C.noHc.isOff(C.app && C.app.setup));
  const noHcBadge = () => hcOff() ? C.util.badge("grey", "houseCARL switched off") : C.util.badge("amber", "houseCARL not installed");
  const needsHouseCarl = () => hcOff() ? `This part needs houseCARL, which you switched off. <a href="#settings">Settings</a> has the switch.` : `This part needs houseCARL, which is recommended, not required: ${C.util.ext(HOUSECARL_PAGE, "get houseCARL")}.`;
  // a refusal or error line as HTML: houseCARL not found becomes that line (without its full stop), anything else escaped
  const lineHtml = (line) => /houseCARL( server)? not found/.test(String(line || "")) ? needsHouseCarl().slice(0, -1) : C.util.esc(windowWords(line));
  // the command line's own sentences name commands; in the window they name what to press (review 22 Dec)
  const windowWords = (line) => {
    const s = String(line == null ? "" : line);
    if (/no face check yet/.test(s)) return "No face check yet. Press Check faces: houseCARL looks at every NPC's face";
    if (/no good mark yet|^no anchor: /.test(s)) return "No good point yet. When the game plays well, press Mark current state as good";
    if (/no preview( yet)?: run 'concord /.test(s)) return "No preview yet. Make the preview first, read it, then apply";
    return s.replace(/\s*\('concord [^']*'[^)]*\)/g, "");
  };
  const firstLine = (r) => String((r && (r.error_line || r.stderr || r.stdout)) || "").split(/\r?\n/).find((l) => l.trim()) || "";

  document.addEventListener("click", async (e) => {
    const b = e.target.closest("[data-act]");
    if (!b || !F.ctx) return;
    const a = F.ctx.adapter;
    if (b.dataset.act === "check" && b.dataset.steps && F.steward) { e.preventDefault(); await F.steward.runSteps(F.ctx, b.dataset.title, JSON.parse(b.dataset.steps)); }
    else if (b.dataset.act === "check") { e.preventDefault(); await redraw(F.ctx, await runRead(F.ctx, b.dataset.title, JSON.parse(b.dataset.args))); }
    else if (b.dataset.act === "report") { e.preventDefault(); await a.openFile(b.dataset.path); }
    else if (b.dataset.act === "copy") { e.preventDefault(); await a.copyText(b.dataset.text); toast("&#x2714; Copied as plain text."); }
  });

  // ---------- what Concord writes -> what the pages draw ----------
  // Each reader takes the real shape (the CLI's snake_case JSON, lanes C/D/E) and returns the page's; a value already in
  // the page's shape passes through, so an older sample still draws.
  const R = {};

  // which --conflicts: state\conflicts.summary.json (concord-conflicts-summary/1)
  R.conflicts = (s) => !s ? null : s.real != null ? s : {
    taken: s.taken, paths: s.paths || 0, real: s.differ || 0, identical: s.identical || 0, unknown: s.unknown || 0,
    // counted apart, no conflict: a tool's results over the mods they were made from, a mod's loose files over its own archive
    made: s.made || [], own: (s.own_archive || []).reduce((t, x) => t + x.paths, 0),
    notes: (s.notes || []).filter((t) => !/^archive budget/.test(t)), // the budget has its own line
    // a mod's loose file over its own archive is no mod over another
    pairs: (s.pairs || []).filter((p) => !p.own_archive && p.winner !== p.loser).map((p) => ({ winner: p.winner, loser: p.loser, n: p.paths != null ? p.paths : p.n, own_archive: !!p.own_archive })).slice(0, 10)
  };

  // hotkeys: state\hotkeys-summary.json (concord-hotkeys-summary/1). Concord's verdict words -> the page's three:
  // clash; judge (Concord could not prove the contexts) = Maybe; no-clash / probably-no-clash = No clash.
  const HK = { clash: "clash", judge: "candidate", "no-clash": "apart", "probably-no-clash": "apart" };
  R.hotkeys = (s) => !s ? null : !s.format && s.clashes && (s.clashes[0] || {}).state ? s : {
    taken: s.taken, bindings: s.bindings || 0, keys: s.keys || 0, sources: s.sources || null,
    clashes: (s.clashes || []).map((c) => ({ code: c.code, key_name: c.key_name, state: HK[c.verdict] || "candidate", probably: c.verdict === "probably-no-clash",
      bindings: (c.bindings || []).map((b) => ({ mod: b.mod, label: b.label, where: b.where, setting: b.setting || "", context: b.context || null, proven: !!b.proven, user_set: !!b.user_set, why: b.why || null })) })),
    free: (s.free_keys || s.free || []).map((k) => ({ code: k.code, key_name: k.key_name || k.name, game: k.game || null })),
    // where each key lives and whether Concord can change it (lane w022-hotkeychange); null = an older concord.exe
    all: s.all || null, more: s.more || [], not_known: s.not_known || 0, mod: s.mod || null, stale: s.stale || []
  };

  // decide show --json: state\decisions.json (concord-decisions/1); "when" is the page's "at"
  R.decisions = (d) => !d ? null : { taken: d.taken, needs_you: d.needs_you || 0, problems: d.problems || [], unchecked: !!d.unchecked,
    // a crash verdict's word is its state (harmless | understood | fixed | open)
    items: (d.items || []).map((x) => Object.assign({}, x, { at: x.at || x.when, value: x.value != null ? x.value : x.kind === "crash-verdict" ? x.state : "",
      reopened: x.reopened || (x.kind === "crash-verdict" && x.state === "reopened") })) };

  // tools install ARCHIVE --dry-run --json (concord-tools-install/1) -> the install dialog's verdict. The CLI's states:
  // check | nonet (ready, Nexus not asked) | update | needs-update | wrong | other | unsafe | busy | unreadable | done |
  // rollback | failed
  const MB = (b) => b == null ? "" : b < 1024 * 1024 ? `${Math.max(1, Math.round(b / 1024))} KB` : `${(b / 1048576).toFixed(b < 10 * 1048576 ? 1 : 0)} MB`;
  const UNSAFE = [[/password/i, "password"], [/link|reparse/i, "link"], [/bomb|unpack.*far|times|ratio|entries/i, "bomb"]];
  // the kinds the CLI names since 0.2.3; an older concord.exe gives only its words (UNSAFE)
  const UNSAFE_KIND = { escape: "zip-slip", link: "link", bomb: "bomb", password: "password", twice: "twice", name: "name", big: "big" };
  const TOOL_EXE = { housecarl: "housecarl-mcp.exe", resaver: "resaverpp-cli.exe", ffmpeg: "ffmpeg.exe", pitfalls: "papyrus-pitfalls.exe", wham: "nexus-api-tool.exe" };
  R.install = (r, tool) => {
    if (!r) return null;
    if (r.tool && !r.format) return r; // already the page's shape
    const label = r.label || tool, a = r.archive || {};
    const fp = r.fingerprint || {};
    const v = {
      state: r.state === "nonet" || r.state === "check" ? "check" : r.state === "needs-update" ? "update" : r.state,
      cli_state: r.state, name: r.name, tool: label, file: a.path || "", size: MB(a.bytes), format: a.type, files: a.files,
      unpacked: MB(a.unpacked_bytes), exe: r.program || r.expected || "", expect: r.expected || "", dest: r.destination || "",
      message: r.message || "", notes: r.notes || [], zone: !!a.zone_mark, page: r.page,
      version: r.version || "", is_mod: !!r.looks_like_mod,
      inside: ((r.holds && r.holds.programs) || []).concat(r.holds ? [r.holds.plugins ? `${r.holds.plugins} plugins` : "", r.holds.meshes ? `${r.holds.meshes} meshes` : "", r.holds.textures ? `${r.holds.textures} textures` : ""] : []).filter(Boolean),
      fingerprint: { state: fp.state === "matched" ? "match" : fp.state === "no-match" ? "nomatch" : fp.state || "skipped", nexus: fp.mod_name ? `${fp.mod_name}${fp.version ? " " + fp.version : ""}` : "", offline: fp.state === "offline" },
      other: r.found_label ? { tool: r.found_label, name: r.found_tool, exe: r.found_program || r.program || TOOL_EXE[r.found_tool] || "its program" } : null,
      old: { version: r.old_version || "the installed copy", kept_as: r.old_kept || `tools\\${label}.old-<time>` },
      error: [r.message].concat(r.notes || []).filter(Boolean).join("\n"),
      profile: r.start && r.start.line ? r.start.line : null, start_ok: r.start ? !!r.start.ok : null, exit_code: r.exit_code,
      // an update on a drive with no Recycle Bin: the old folder stays there
      old_stays: r.state === "done" && r.old_kept && !r.old_recycled ? r.old_kept : null
    };
    // a first install whose program did not answer: the CLI takes the new copy out again, and there is no old copy to put
    // back (Grok p332: "nothing is installed"), so it is said as a failed install, not as "the old one is back"
    if (r.state === "rollback" && !r.old_kept && !r.installed_exists) { v.state = "failed"; v.first = true; }
    const u = (r.unsafe || [])[0];
    if (v.state === "unsafe") { v.offending = u ? u.entry : ""; v.reason = u ? (UNSAFE_KIND[u.kind] || (UNSAFE.find(([re]) => re.test(u.why)) || [])[1] || "zip-slip") : "zip-slip"; v.why = u ? u.why : r.message; }
    return v;
  };

  // connect codex --part P [--undo] --dry-run --json (ConnectResult) -> the Codex dialog's fields
  R.codex = (r) => {
    if (!r) return { error: "Concord gave no answer." };
    if (r.block != null || r.existing_table != null) return r; // already the page's shape
    if (["unavailable", "toml-error", "failed"].includes(r.state)) return { error: r.message, state: r.state };
    const ch = r.changes || [];
    const block = ((ch.find((c) => c.kind === "append") || {}).text || "").replace(/\r\n/g, "\n");
    const copies = ch.filter((c) => c.kind === "copy");
    const skills = copies.filter((c) => /\\skills\\/i.test(c.target));
    const helpers = copies.filter((c) => !/\\skills\\/i.test(c.target));
    const dirOf = (p, cut) => { const k = p.toLowerCase().lastIndexOf(cut); return k > 0 ? p.slice(0, k + cut.length - 1) : p; };
    const override = r.state === "override-present" || (r.notes || []).some((n) => /AGENTS\.override\.md/i.test(n));
    const note = ch.find((c) => /AGENTS\.md$/i.test(c.target || ""));
    const d = {
      state: r.state, message: r.message, notes: r.notes || [], file: r.file || "", backup: r.backup || "a copy beside the file, made just before",
      block, env_needed: /\[mcp_servers\.concord\.env\]|\benv\s*=/.test(block),
      existing_table: r.state === "exists-outside", existing_text: r.state === "exists-outside" ? r.message : "",
      skills: skills.length, skills_dir: skills.length ? dirOf(skills[0].target, "\\skills\\") : "", agents_dir: helpers.length ? helpers[0].target.replace(/\\[^\\]+$/, "") : "",
      agents_file: note ? note.target : (r.file ? r.file.replace(/\\[^\\]*$/, "") : "") + "\\AGENTS.md", agents_override: override, writes_note: !!note,
      already: r.state === "already"
    };
    if (r.action === "undo") d.undo = ["edited", "damaged"].includes(r.state)
      ? { ok: false, reason: r.state === "damaged" ? "markers" : "edited", diff: [r.message].concat(r.notes || []).join("\n"), backup: r.backup || "" }
      : { ok: r.state !== "not-added", nothing: r.state === "not-added" };
    return d;
  };

  // setup --json ai_apps' codex row (+ what connect remembers) -> the Codex page's row
  R.codexApp = (row) => !row ? null : Object.assign({}, row, { found_by: Array.isArray(row.found_by) ? row.found_by.join("; ") : row.found_by });

  // session --list --json
  R.sessions = (o) => ((o && o.sessions) || []).map((s) => Object.assign({}, s, { crashed: s.crashed != null ? s.crashed : /crash|ctd|froze|freeze/i.test(s.ended_note || "") }));

  Object.assign(F, { detail, toast, toastEnd, bestFirst, namesFor, MO2_SHOW, start, runRead, redraw, write, ended, result, UNDO_MO2, ledgerOf, lastJson, firstLine, needsHouseCarl, noHcBadge, lineHtml, HOUSECARL_PAGE, read: R, MB, cachedCall, forgetCall, forgetList });
})(window.Concord);
