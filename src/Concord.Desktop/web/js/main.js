// Concord Desktop: the shell (sidebar, top bar), the hash router, the one click handler, the Internet question and the
// live updates. Pages: web A's routes (home, jobs, the five cards) and page objects other lanes register in C.pages
// ({ bare, title, render(ctx), mount(root, ctx) -> cleanup }), so a lane adds a page without touching this file. The full
// version's pages come through C.full.match (web/full/plug.js) with their nav entries (C.navExtra, C.navTools).
window.Concord = window.Concord || {};
(function (C) {
  const { esc, badge, when, $, $$ } = C.util;
  const ui = C.ui, K = C.cards;
  C.pages = C.pages || {};
  C.routes = C.routes || {};

  const app = C.app = {
    a: null, info: null, settings: {}, status: null, setup: null,
    nexusLineHidden: false, logOpen: false, ctx: null, cleanup: null, seq: 0, cleanJob: null, stopping: {}, navOpen: {},
    // the fake shows the sample's day whatever the clock says (screenshots, tests)
    now: () => app.a && app.a.kind === "fake" ? new Date(C.SAMPLE.NOW) : new Date()
  };

  // ---------- shell ----------
  // a side-menu group opened or closed by hand stays so while the window is open (toggle does not bubble: capture)
  document.addEventListener("toggle", (e) => { const d = e.target; if (d && d.dataset && d.dataset.navgroup) app.navOpen[d.dataset.navgroup] = d.open; }, true);
  const NAV = [
    ["home", "&#x2302;", "Home"],
    ["card/crashes", "&#x26A1;", "Crashes"],
    ["card/saves", "&#x1F4BE;", "Saves"],
    ["card/dlls", "&#x2699;", "SKSE plugins"],
    ["card/plugins", "&#x2611;", "Plugin check"],
    ["card/updates", "&#x21BB;", "Updates"],
    ["jobs", "&#x23F3;", "Running"]
  ];
  // of the full version's screens (plug.js), the ones shown below without opening a group
  const FRONT = ["full/wontstart", "full/fixit", "full/switch", "card/recordclashes", "full/allsettings"];

  // the checks of the open list: Home, the cards and what is due do not go by one of a list that was open before
  // app.others: what still runs for such a list. The Running number and the notice count it, and the list is not changed under it
  async function jobsHere() {
    const all = await app.a.jobs();
    app.others = all.filter((j) => j.elsewhere && j.state === "running");
    return all.filter((j) => !j.elsewhere);
  }
  function running() { return (app.jobs || []).filter((j) => j.state === "running"); }
  function runningAll() { return running().concat(app.others || []); }

  function topBar() {
    const st = app.status, ws = app.info && app.info.workspace;
    const profile = (st && st.profile) || (ws && ws.profile) || "No list picked";
    const counts = st && st.mods ? ` &middot; ${C.util.n(st.mods)} mods${st.plugins ? ` &middot; ${C.util.n(st.plugins)} plugins` : ""}` : "";
    const last = st && st.steps && st.steps.length ? st.steps.map((s) => s.at).filter(Boolean).sort().pop() : null;
    const facts = [last ? `Checked ${when(last, app.now())}` : "Not checked yet", st && st.runtime ? `Skyrim ${esc(st.runtime)}` : "", st && st.skse ? `SKSE ${esc(st.skse)}` : ""].filter(Boolean).join(" &middot; ");
    const r = runningAll().length;
    return `<div class="top">
      <a class="chip" href="#settings/list" data-action="change-profile" title="Change profile"><span class="dot"></span>${esc(profile)}${counts}</a>
      <span class="muted small" data-part="checked">${facts}</span>
      <span class="sp"></span>
      ${r ? `<a class="btn ghost" href="#jobs" data-part="running-count">&#x23F3; ${r} running</a>` : ""}
      <button class="btn primary" data-action="check-all">&#x21BB; Check again</button>
    </div>`;
  }

  function shell(route, html) {
    const link = ([r, ic, t]) => `<a class="nav${route === r || route.startsWith(r + "/") ? " on" : ""}" href="#${r}"${route === r ? ' aria-current="page"' : ""}><span class="ic" aria-hidden="true">${ic}</span>${t}</a>`;
    const extra = (name, ic, t) => C.pages[name] ? link([name, ic, t]) : "";
    const full = C.navExtra ? C.navExtra() : [], fullTools = C.navTools ? C.navTools() : [];
    // the full version adds 13 screens and 3 tools: folded into two groups (open while one of theirs is shown, or when
    // opened by hand, kept for this window), so Settings stays in view at the first size (no-AI re-test 21 Dec, B13)
    const inside = (list) => list.some(([r]) => route === r || route.startsWith(r + "/"));
    // the pages people look for by name stay in view; the rest folds (0.2.2, stranger test 23 Dec: nobody opened the group)
    const front = FRONT.map((route) => full.find(([r]) => r === route)).filter(Boolean), more = full.filter((x) => !front.includes(x));
    const group = (id, label, list, head, here) => `<details class="navgroup" data-navgroup="${id}"${here || inside(list) || app.navOpen[id] ? " open" : ""}>
        <summary class="navlabel">${label}</summary>${head || ""}${list.map(link).join("")}</details>`;
    const tools = !(C.pages.tools || fullTools.length) ? "" : fullTools.length ? group("tools", "Tools", fullTools, extra("tools", "&#x1F9F0;", "Your tools"), route === "tools")
      : `<div class="navlabel">Tools</div>${extra("tools", "&#x1F9F0;", "Your tools")}`;
    return `<div class="app">
      <nav class="side" aria-label="Main">
        <a class="brand" href="#home"><img src="img/concord-mark.png" alt=""><b>Concord</b></a>
        ${NAV.map(link).join("")}
        ${front.length ? `<div class="navlabel">Your mods</div>${front.map(link).join("")}` : ""}
        ${more.length ? group("more", `More checks (${more.length})`, more) : ""}
        ${tools}
        ${extra("settings", "&#x2630;", "Settings")}
        <div class="grow"></div>
        <div class="offline" data-part="internet-note">${internetNote()}</div>
      </nav>
      <main class="main" id="main">${topBar()}<div class="content" id="content" tabindex="-1">${html}</div></main></div>`;
  }

  // the sidebar's line follows Settings > Internet (review C44: it said "Offline." with Internet = Allow)
  function internetNote() {
    const net = (app.settings && app.settings.internet) || "ask";
    const local = "Concord reads your list on this PC and changes nothing without asking.";
    if (net === "never") return `<b>&#x25CF; Offline.</b> ${local} Internet is off (Settings &gt; Internet): the Nexus lookups use the answers already saved, and nothing looks for newer helper programs.`;
    if (net === "allow") return `<b>&#x25CF; On this PC.</b> ${local} The Nexus lookups and the daily look for newer helper programs use the internet without asking (Settings &gt; Internet lists them).`;
    return `<b>&#x25CF; On this PC.</b> ${local} Only the lookups listed in Settings &gt; Internet use the internet, and in this window only when you allow it.`;
  }

  function applyDisplay() {
    const s = app.settings || {};
    document.body.classList.toggle("cmds-off", !s.show_commands);
    document.documentElement.dataset.theme = s.light_theme ? "light" : "dark";
    document.body.classList.toggle("larger-text", !!s.larger_text);
    document.body.classList.toggle("reduce-motion", !!s.reduce_motion);
  }

  // CSP style-src 'self': widths come from data-pct through the CSSOM
  function applyBars(root) { $$("[data-pct]", root).forEach((el) => { el.style.width = Math.max(0, Math.min(100, Number(el.dataset.pct) || 0)) + "%"; }); }

  // ---------- context ----------
  // status --json as Concord writes it (M2, ProgramGuiRun.StatusJson) in the words the pages read: the step and card
  // times as steps[].at, the game and SKSE of the last DLL check, the Nexus link count, and next[] = the cards' steps
  // whose file is not made yet or is out of date (status decides: cards[].stale, an input changed after the file was
  // written; Grok p338 check 2). null when every card is made and up to date: Check again then runs the whole slim
  // check, and the check on start does not run
  const CARD_STEP = { crashes: "crashes", skse_dlls: "dlls", saves: "saves", health: "deps", hccheck: "hccheck", lost: "lost" };
  function normStatus(raw) {
    if (!raw || typeof raw !== "object") return null;
    if (Array.isArray(raw.next) || raw.root) return raw;   // already the pages' shape (the fake's sample)
    const cards = raw.cards || {};
    const steps = (raw.steps || []).map((s) => ({ step: s.step, at: s.last || null, stale: false }))
      .concat(Object.keys(CARD_STEP).filter((c) => cards[c]).map((c) => ({ step: CARD_STEP[c], at: cards[c].last || null, stale: !!cards[c].stale, why: cards[c].stale_why || null })));
    const due = Object.keys(CARD_STEP).filter((c) => cards[c] && (!cards[c].last || cards[c].stale)).map((c) => CARD_STEP[c]);
    return Object.assign({}, raw, {
      root: raw.workspace, concord_version: raw.concord, mods: raw.inventory && raw.inventory.mods, steps,
      runtime: raw.game && raw.game.runtime, skse: raw.game && raw.game.skse, linked: raw.nexus && raw.nexus.linked,
      next: due.length ? due : null, next_step: raw.next || null,
    });
  }
  async function loadStatus() {
    try {
      const r = await app.a.call(["status", "--json"]);
      app.status = r.exit_code === 0 ? normStatus(JSON.parse(r.stdout)) : null;
    } catch { app.status = null; }
  }
  // after the wizard made the list (init) or Settings changed the profile: read the window's state again (web B item 9)
  async function reloadInfo() {
    app.info = await app.a.info();
    app.settings = app.info.settings || await app.a.settings();
    if (app.info.workspace) await Promise.all([loadStatus(), loadSetup()]);
    else { app.status = null; app.setup = null; }
    return app.info;
  }
  async function loadSetup() {
    try { app.setup = await app.a.read("state\\setup.json"); } catch { app.setup = null; }
    C.noHc.keep();
    if (C.B && C.B.keepNewer) C.B.keepNewer();
  }

  function makeCtx(parts) {
    const ctx = { a: app.a, adapter: app.a, settings: app.settings, setup: app.setup, status: app.status, info: app.info, parts, now: app.now(), state: {} };
    ctx.rerender = () => render({ keepCtx: ctx });
    return ctx;
  }

  // ---------- router ----------
  function parse() {
    const h = location.hash.replace(/^#/, "");
    const segs = h ? h.split("/").map((s) => { try { return decodeURIComponent(s); } catch { return s; } }) : [];
    return { name: segs[0] || "", parts: segs.slice(1) };
  }

  // a page drawn again by itself (a file changed, a slow answer came) keeps what the person typed, and the cursor. all:
  // every box; else only the one being typed in, because after a button of the page its boxes start new
  const BOXES = "input:not([type]),input[type=text],input[type=search],textarea";
  function typed(root, all) {
    const boxes = $$(BOXES, root), at = document.activeElement;
    return { count: boxes.length, list: boxes.map((i, k) => ({ i, k })).filter(({ i }) => i === at || all && i.value !== i.defaultValue)
      .map(({ i, k }) => ({ k, id: i.id, value: i.value, was: i.defaultValue, cursor: i === at ? [i.selectionStart, i.selectionEnd] : null })) };
  }
  function typedBack(root, t) {
    const boxes = $$(BOXES, root);
    for (const x of t.list) {
      const i = x.id ? boxes.find((b) => b.id === x.id) : boxes.length === t.count ? boxes[x.k] : null;
      if (!i) continue;
      if (i.value === x.was) i.value = x.value;   // another value: the page itself keeps what was typed
      if (x.cursor && document.activeElement !== i) { i.focus({ preventScroll: true }); i.setSelectionRange(...x.cursor); }
    }
  }

  async function render(opts) {
    const o = opts || {};
    const seq = ++app.seq;
    app.late = false;
    let { name, parts } = parse();
    const ws = app.info && app.info.workspace;
    if (!name) { location.replace("#" + (ws || !C.pages.setup ? "home" : "setup")); return; }
    if (!ws && name !== "setup" && C.pages.setup) { location.replace("#setup"); return; }
    if (app.cleanup) { try { app.cleanup(); } catch (e) { console.error(e); } app.cleanup = null; }
    const ctx = o.keepCtx || makeCtx(parts);
    ctx.missed = ctx.missed || {};   // nobody listens for this page until it is mounted: onJob keeps what ends meanwhile
    if (o.keepCtx) Object.assign(ctx, { settings: app.settings, setup: app.setup, status: app.status, info: app.info, parts, now: app.now() });
    app.ctx = ctx;
    const page = C.pages[name];
    const root = $("#root");
    let html, route = name, bare = false, full = null;
    // a page that takes longer than a moment (Settings and Your tools ask concord.exe, which waits while another Concord
    // writes this list) says so at once instead of leaving the last page on screen (test_noai finding 9)
    const slow = o.keepScroll ? null : setTimeout(() => { if (seq === app.seq) showLoading(name, page, seq, name === "card" ? "card/" + parts[0] : name); }, 250);
    try {
      if (page) { html = await page.render(ctx); bare = !!page.bare; route = name; }
      else if (name === "card" && K.byId[parts[0]]) {
        const card = K.byId[parts[0]];
        ctx.card = card;
        ctx.model = await card.load(ctx);
        html = card.page(ctx.model, ctx, parts[1]);
        route = "card/" + card.id;
      } else if (C.full && C.full.match && (full = C.full.match(name, parts))) {
        html = await full.render(ctx);
        route = full.route;
      } else if (C.routes[name]) html = await C.routes[name](ctx);
      else { location.replace("#home"); return; }
    } catch (e) {
      console.error(e);
      html = ui.errorPanel(C.errors.explain({ first_line: (e && e.message) || String(e), exit_code: null }), {});
    }
    clearTimeout(slow);
    stopLoading();
    if (seq !== app.seq) return;   // a newer route was asked while this one loaded
    const keep = $("#main") ? $("#main").scrollTop : 0;
    const held = o.keepScroll || o.keepCtx ? typed(root, !!o.keepScroll) : null;
    root.innerHTML = bare ? `<div class="bare-page">${html}</div>` : shell(route, html);
    applyBars(root);
    applyDisplay();
    drawToast();
    if (o.keepScroll && $("#main")) $("#main").scrollTop = keep;
    if (page && page.mount) { try { app.cleanup = page.mount(bare ? root.firstElementChild : $("#content"), ctx) || null; } catch (e) { console.error(e); } }
    if (full && full.mount) { try { app.cleanup = full.mount($("#content"), ctx) || null; } catch (e) { console.error(e); } }
    if (held) typedBack(root, held);
    ctx.missed = null;
    $$("details", root).forEach((d) => { if (d.querySelector(".livelog")) d.addEventListener("toggle", () => { app.logOpen = d.open; }); });
    const lg = $(".livelog", root); if (lg) lg.scrollTop = lg.scrollHeight;
    if (!o.keepScroll && !o.keepCtx) {
      const place = name === "settings" && { tools: "tools-panel", list: "list-panel" }[parts[0]];
      const c = $("#content"), at = place && $(`[data-part="${place}"]`), change = parts[0] === "list" && at && $("[data-b-change]", at);
      if (c) c.focus({ preventScroll: true });
      if (at) at.scrollIntoView({ block: "start" });
      if (change) change.focus({ preventScroll: true });
    }
  }

  // ---------- the page that is still loading ----------
  // what each slow page waits for, in the person's words; the seconds count up so the window never looks stuck, and
  // after 10 s it says the likely reason (another Concord holding this list: setup --json waits for its lock)
  const LOADING = { settings: "Checking your tools and AI apps", tools: "Checking which tools are on this PC", setup: "Asking Concord",
    home: "Reading Concord's notes on your list", card: "Reading Concord's notes for this card", jobs: "Reading the running checks" };
  let loadTick = null;
  function loadingHtml(what, s) {
    return `<div class="panel loading-panel" role="status" aria-live="polite" data-part="loading"><span class="spin" aria-hidden="true"></span>
      <div><b>${esc(what)}&hellip;</b> <span class="muted small" data-part="loading-secs">${s ? `${s} s` : ""}</span>
      <div class="small muted" data-part="loading-why">${s >= 10 ? "Still working. If another Concord check is running on this list (in this window, the command line or your AI app), this page waits until it has finished writing." : ""}</div></div></div>`;
  }
  function showLoading(name, page, seq, route) {
    const root = $("#root");
    const what = LOADING[name] || (page && page.loading) || "Loading";
    const bare = !!(page && page.bare);
    // the sidebar and top bar stay (or come, after the wizard); only the page part shows the wait. A bare page, the
    // wizard, gets it alone
    if (bare) root.innerHTML = `<div class="bare-page"><div class="wizard">${loadingHtml(what, 0)}</div></div>`;
    else if ($("#content")) $("#content").innerHTML = loadingHtml(what, 0);
    else root.innerHTML = shell(route, loadingHtml(what, 0));
    const t0 = Date.now();
    stopLoading();
    let asked = 0;
    const tick = async () => {
      if (seq !== app.seq) return stopLoading();
      const s = Math.round((Date.now() - t0) / 1000);
      const sec = $('[data-part="loading-secs"]'), why = $('[data-part="loading-why"]');
      if (!sec) return stopLoading();
      sec.textContent = `${s} s`;
      // who holds the list, in the host's words (runs.current busy), asked every few seconds while the page waits
      // asked at once when the panel shows (a short wait behind another Concord names it), then every 3 s; a holder that
      // has finished takes its line with it (Grok p357 (1))
      if (why && app.a.busy && Date.now() - asked > 3000) {
        asked = Date.now();
        const line = await app.a.busy().catch(() => null);
        if (seq !== app.seq || !$('[data-part="loading-why"]')) return;
        // the page's own reads (setup, the cards' files) do not wait for that writer (setup runs beside it since 21 Dec):
        // it is named as what slows the PC down, not as a lock this page waits for (AI re-test 21 Dec, B7)
        if (line) { why.textContent = `Another Concord is working on this list at the same time (${line.replace(/^busy:\s*/, "")}), so this can take longer.`; why.dataset.busy = "1"; return; }
        if (why.dataset.busy) { why.textContent = ""; delete why.dataset.busy; }
      }
      if (why && s >= 10 && !why.textContent) why.textContent = "Still working. Concord is reading your list for this page; on a big list that takes a while.";
    };
    loadTick = setInterval(tick, 1000);
    tick();
  }
  function stopLoading() { if (loadTick) { clearInterval(loadTick); loadTick = null; } }

  // ---------- the open card's own check, while it runs ----------
  // its Check buttons are off and a line says how far it is. Before, a card never checked went on saying "Not checked yet
  // ... Check now" while its check ran (real window, 22 Dec)
  const keptHtml = new WeakMap();
  // the card's last check could not even start for want of .NET: said here too, not only on Running
  function drawCannotRun(content, ids, busy) {
    const old = $('[data-part="last-failed"]', content);
    if (old) old.remove();
    const ran = (app.jobs || []).map((j, k) => ({ j, k, s: j.steps.find((s) => ids.includes(s.id) && ["failed", "left", "done"].includes(s.state)) })).filter((r) => r.s)
      .sort((p, q) => String(q.j.ended || q.j.started).localeCompare(String(p.j.ended || p.j.started)) || q.k - p.k)[0];
    const error = ran && (ran.s.state === "left" && ran.j.left ? ran.j.left.error : ran.j.error);
    if (busy || !ran || ran.s.state === "done" || !error) return;
    const x = C.errors.explain(error);
    if (x.id !== "housecarl-dotnet") return;
    const head = $(".row.spread", content) || $("h1", content);
    if (head) head.insertAdjacentHTML("afterend", `<div class="panel" role="status" data-part="last-failed"><h3>${esc(x.title)}</h3><p>${x.body}</p></div>`);
  }
  function drawChecking() {
    const p = parse(), card = p.name === "card" ? K.byId[p.parts[0]] : null, content = $("#content");
    if (!card || !card.plan || !content) return;
    const ids = card.plan(app.ctx || makeCtx([])).steps.map((s) => s.id);
    const job = running().find((j) => j.steps.some((s) => ids.includes(s.id) && (s.state === "running" || s.state === "wait")));
    $$('[data-action="check"]', content).filter((b) => b.dataset.card === card.id).forEach((b) => { b.disabled = !!job; b.setAttribute("aria-disabled", String(!!job)); });
    const line = $('.panel[data-part="checking-now"]', content), empty = $('[data-part="empty"]', content);
    drawCannotRun(content, ids, !!job);
    if (!job) {
      if (line) line.remove();
      if (empty && keptHtml.has(empty)) { empty.innerHTML = keptHtml.get(empty); keptHtml.delete(empty); }
      return;
    }
    const words = `Checking now${job.adopted ? "" : `, ${ui.jobPct(job)}%`}`;
    const more = `${job.steps.length > 1 ? `Part of the running check: ${esc(job.title)}. ` : ""}This page shows the answers when it is done. <a href="#jobs">See Running</a>`;
    if (empty) {
      if (!keptHtml.has(empty)) keptHtml.set(empty, empty.innerHTML);
      empty.innerHTML = `<h3 data-part="checking-now">${words}</h3><p class="muted">${more}</p>`;
      return;
    }
    const html = `<b>${words}.</b> ${more}`;
    if (line) { line.innerHTML = html; return; }
    const head = $(".row.spread", content);
    if (head) head.insertAdjacentHTML("afterend", `<div class="panel small" role="status" data-part="checking-now">${html}</div>`);
  }

  // ---------- the running toast (every page but Running) ----------
  // a check the person started says its end in the same box, on whatever page they are: before, the box only went away,
  // and a check that failed or found nothing to read looked as if the button did nothing (24 Dec). app.tell: the ids of
  // those checks; a change and the full pages have an answer of their own
  app.tell = app.tell || new Set();
  function noteEnd(job) {
    if (!job || job.state === "running" || !app.tell.delete(job.id)) return;
    const noted = (t) => job.steps.some((s) => s.note === t);
    const x = job.state === "failed" ? C.errors.explain(job.error || {}) : null;
    app.ended = { title: job.title, state: job.state, left: !!job.left,
      say: x ? x.title : job.left ? "The plugin check was left out. Running says why." : noted("No saves yet") ? "No save found yet" : noted("Nexus did not answer") ? "Nexus did not answer. Try again later" : "", at: 0 };
  }
  // a check whose window was closed goes on in this one (bridge-adapter.js goOn): what it still does, once
  function sayResumed() {
    for (const j of (app.jobs || []).filter((x) => x.resumed && !app.resumedSaid.has(x.id))) {
      app.resumedSaid.add(j.id);
      if (j.state === "running") app.tell.add(j.id);
      C.B.toast(ui.resumedLine(j));
    }
  }
  app.resumedSaid = app.resumedSaid || new Set();
  function endedHtml() {
    const e = app.ended;
    if (!e) return "";
    const bad = e.state === "failed";
    return `<div data-part="check-ended"${bad ? ' role="alert"' : ""}><p>${bad ? "&#x2716;" : e.state === "stopped" ? "&#x25A0;" : "&#x2714;"} <b>${esc(e.title)}: ${bad ? "did not finish" : e.state === "stopped" ? "stopped" : "finished"}.</b>${e.say ? ` ${esc(e.say.replace(/\.$/, ""))}.` : ""}</p>
      <div class="row">${bad || e.left ? `<a href="#jobs">${bad ? "What happened" : "What was left out"}</a>` : "<span></span>"}<button class="btn ghost" data-action="ended-close">Close</button></div></div>`;
  }
  function drawToast() {
    drawChecking();
    let t = $("#runtoast");
    const r = runningAll()[0];
    const p = parse();
    // the Running page and the wizard's Checking page show the same bars themselves (test_noai finding 22)
    const onJobs = p.name === "jobs" || (p.name === "setup" && p.parts[0] === "checking");
    if (onJobs) app.ended = null;
    if ((!r && !app.ended && !app.looks && !app.questions) || (onJobs && !(app.looks && !r)) || ui.modalOpen()) { if (t) t.remove(); return; }
    if (!t) { t = document.createElement("div"); t.id = "runtoast"; t.className = "toast"; t.setAttribute("role", "status"); document.body.appendChild(t); }
    // a good end goes by itself, one that did not finish stays until it is read
    const e = app.ended;
    if (e && !e.at) { e.at = Date.now(); if (e.state === "done" && !e.left) setTimeout(() => { if (app.ended === e) { app.ended = null; drawToast(); } }, 8000); }
    if (!r) { t.innerHTML = endedHtml() + (app.looks ? `<p data-part="looks-first">&#x23F3; The check is about to start: Concord looks at your tools first.</p>` : app.questions ? `<p data-part="questions-wait">&#x23F3; Concord is still reading. ${app.questions === 1 ? "1 question waits for its turn" : app.questions + " questions wait for their turn"}.</p>` : ""); return; }
    const pct = ui.jobPct(r);
    const steps = r.steps.filter((s) => s.state === "running" || (s.state === "wait" && s.waiting));
    t.innerHTML = `${endedHtml()}<div class="row"><b>&#x23F3; ${esc(r.title)}</b>${r.elsewhere ? ` <span class="muted">(another list)</span>` : ""}<span class="muted">${ui.jobPctText(r)}</span></div><div class="bar inline"><i data-pct="${pct}"></i></div>
      <div class="row"><span class="muted">${app.stopping[r.id] ? "Stopping&hellip; the current item finishes first" : steps.length ? steps.map((s) => s.waiting ? `${esc(s.label)}: ${esc(ui.waitWords(s))}` : `${esc(s.label)}, ${esc(ui.runningWords(s))}`).join("<br>") : "starting"}</span><a href="#jobs">Details</a></div>`;
    applyBars(t);
  }

  // ---------- the Internet question (DESIGN 4.1, 8) ----------
  const hasStep = (plan, pred) => plan.steps.some((s) => pred(s.args));
  const isUpdates = (a) => a[0] === "updates" && a[1] === "plan";
  // the two Nexus lookups (0.2.0, WHAM's method built into Concord): nexus find-file NAME | nexus dependents MODID
  const isLookup = (a) => a[0] === "nexus" && ["find-file", "dependents"].includes(a[1]);
  const isFacts = (a) => a[0] === "extract" && !a.includes("--offline") || a[0] === "nexus" && !isLookup(a);
  // the Nexus page catalogue's refresh / add (the Saved Nexus pages card): they ask Nexus for the pages it holds
  const isCatalog = (a) => a[0] === "catalog" && ["refresh", "add", "page"].includes(a[1]);

  async function factsStale() {
    try {
      const nx = await app.a.read("state\\nexus.json");
      if (!nx || !nx.taken) return { stale: true, nx };
      return { stale: (app.now() - C.util.toDate(nx.taken)) > 24 * 3600 * 1000, nx };
    } catch { return { stale: true, nx: null }; }
  }

  // the exact file of each Fix it step (0.2.2): asks for the pages named in the steps
  const isFixFiles = (a) => a[0] === "fixit" && a[1] === "files";
  // Find patches (0.2.3): patches between the picked mods
  const isFindPatches = (a) => a[0] === "patches" && a[1] === "find";
  // Install it for me (0.2.2): its own dialog asked and named the download, so its answer has to reach the run
  const isToolGet = (a) => a[0] === "tools" && (a[1] === "get" || a[1] === "update");

  // resolves { online } or null (closed without an answer: nothing runs)
  async function gate(plan, opts) {
    const o = opts || {};
    const internet = app.settings.internet || "ask";
    const updates = hasStep(plan, isUpdates), facts = hasStep(plan, isFacts), catalog = hasStep(plan, isCatalog), lookup = hasStep(plan, isLookup), files = hasStep(plan, isFixFiles), patches = hasStep(plan, isFindPatches), get = hasStep(plan, isToolGet);
    if (!updates && !facts && !catalog && !lookup && !files && !patches && !get) return { online: false };
    // Never wins over a yes from a dialog that was still open when the setting changed: nothing is downloaded
    if (get && internet === "never") return { online: false };
    if (o.online != null) return { online: o.online };
    if (internet === "never") return { online: false };
    if (internet === "allow") return { online: true };
    if (o.fromStart) return { online: false };
    if (get) return { online: false };
    if (catalog) return askNexus("catalog");
    if (lookup) return askNexus("lookup");
    if (files) return askNexus("files");
    if (patches) return askNexus("patches");
    if (!updates) { const f = await factsStale(); if (!f.stale) return { online: false }; return askNexus("facts", f.nx); }
    return askNexus("updates");
  }

  function askNexus(kind, nx) {
    const linked = (app.status && app.status.linked) || (nx && nx.linked);
    const body = kind === "lookup"
      ? `<h2 id="modal-title">Ask Nexus?</h2>
        <p>This lookup asks Nexus which archives hold a file of this exact name, or which mods need this mod. Concord does it itself (the method of WHAM nexus-api-tool by Cecell).</p>
        <ul><li>What is sent: only the file name or the mod number you typed. No account, no key, nothing about your PC or your list.</li>
          <li>How: straight to api.nexusmods.com, a few requests 3 seconds apart.</li>
          <li>If you say Not now, nothing is asked: Concord shows the answer it saved before, with its date, when it has one.</li></ul>`
      : kind === "files"
      ? `<h2 id="modal-title">Ask Nexus for the files?</h2>
        <p>Concord reads the file lists of the pages in your steps and picks the file for your game version. It downloads nothing.</p>
        <ul><li>What is sent: the Nexus numbers of those pages. Concord sends only the numbers named here. No account, no personal Nexus key, nothing about your PC and nothing else about your list.</li>
          <li>How: straight to api.nexusmods.com, up to 15 pages in one request. The answers are kept for a day.</li>
          <li>If you say Not now, nothing is asked: Concord uses the file lists it saved before, with their date, when it has them.</li></ul>`
      : kind === "patches"
      ? `<h2 id="modal-title">Ask Nexus for patches?</h2>
        <p>Concord looks on Nexus for files that make the mods you picked work together. It downloads nothing.</p>
        <ul><li>What is sent: the names and Nexus numbers of the mods you picked. No account, no key, nothing about your PC or the rest of your list.</li>
          <li>How: straight to api.nexusmods.com, about a dozen requests (24 at most, more only when Nexus does not answer one), 3 seconds apart. The answers are kept for a day: for the same mods Concord asks nothing again in that time, unless you press Look again.</li>
          <li>If you say Not now, nothing is asked: Concord looks on this PC and uses the answers it saved before, when it has them.</li></ul>`
      : kind === "catalog"
      ? `<h2 id="modal-title">Ask Nexus for the saved pages?</h2>
        <p>Refreshing the saved Nexus pages asks Nexus again for the pages Concord already holds, so their files and dates are current.</p>
        <ul><li>What is sent: the Nexus numbers of the saved pages and of their files. Concord sends only the numbers named here. No account, no personal Nexus key, nothing about your PC and nothing else about your list.</li>
          <li>How: straight to api.nexusmods.com, a few pages at a time, at a slow pace.</li>
          <li>If you say Not now, nothing is asked: the card keeps the pages it has, with their date.</li></ul>`
      : kind === "updates"
      ? `<h2 id="modal-title">Ask Nexus for newer versions?</h2>
        <p>The update check asks Nexus directly which of your mods have a newer version, and reads the changelogs.</p>
        <ul><li>What is sent: the Nexus mod ids from your mods' meta.ini${linked ? ` (${C.util.n(linked)} mods)` : ""}. Concord sends only the numbers named here. No account, no personal Nexus key, nothing about your PC and nothing else about your list.</li>
          <li>How: straight to api.nexusmods.com, at a slow pace.</li>
          <li>If you say Not now, the card shows the answers Concord already has, with their date.</li></ul>`
      : `<h2 id="modal-title">Look up your mods on Nexus?</h2>
        <p>Reading your list also checks your mods' Nexus pages: is the page still online, was your file removed, is a requirement missing. Concord has no answers from the last day, so this check would ask Nexus.</p>
        <ul><li>What is sent: the Nexus mod ids from your mods' meta.ini${linked ? ` (${C.util.n(linked)} mods)` : ""} and, for a mod with a very long file list, the numbers of the files you installed. Concord sends only the numbers named here. No account, no personal Nexus key, nothing about your PC and nothing else about your list.</li>
          <li>How: Concord asks Nexus's public lookup itself (through houseCARL when it is installed), at a slow pace. The answers are kept for a day.</li>
          <li>If you say Not now, the check runs offline and uses the answers it has. The Nexus lines on the cards say so.</li></ul>`;
    return new Promise((resolve) => {
      app.onModalClosed = () => { app.onModalClosed = null; resolve(null); };
      ui.openModal(`${body}
        <div class="row end"><button class="btn ghost" data-safe data-answer="offline">${kind === "lookup" ? "Not now: show the saved answer" : "Not now: check offline"}</button><button class="btn primary" data-answer="allow">Allow this time</button></div>
        <label class="small muted"><input type="checkbox" id="remember-allow"> Remember: always allow (Settings &gt; Internet)</label>`, (m) => {
        $$("[data-answer]", m).forEach((b) => b.addEventListener("click", async () => {
          const allow = b.dataset.answer === "allow";
          if (allow && $("#remember-allow", m).checked) { await app.a.setSetting("internet", "allow"); app.settings = await app.a.settings(); }
          app.onModalClosed = null;
          ui.closeModal();
          resolve({ online: allow });
        }));
      });
    });
  }

  async function startPlan(plan, opts) {
    // an empty plan never starts in silence (review C4): the check on start stays quiet, a click hears why
    if (!plan || !plan.steps.length) { if (!(opts && opts.fromStart)) showNothingToRun(plan); return null; }
    const g = await gate(plan, opts);
    // a press never ends in silence: the question was closed without an answer
    if (!g) { if (!(opts && opts.fromStart)) C.B.toast("Nothing was started: the Internet question was closed without an answer."); return null; }
    try {
      const r = await app.a.run(plan, { online: g.online, tokens: (opts && opts.tokens) || null });
      app.jobs = await jobsHere();
      if (opts && opts.tell) { app.ended = null; app.tell.add(r.job_id); noteEnd(app.jobs.find((j) => j.id === r.job_id)); }
      drawToast();
      refreshTop();
      return r.job_id;
    } catch (e) {
      showProblem(C.errors.explain({ first_line: e.message, code: e.code }));
      return null;
    }
  }

  function showNothingToRun(plan) {
    const why = plan && plan.why ? ` ${plan.why}` : "";
    ui.openModal(`<h2 id="modal-title">Everything is up to date</h2><p data-part="nothing-to-run">There is nothing for this check to run.${esc(why)}</p>
      <div class="row end"><button class="btn" data-safe data-action="close-modal">Close</button></div>`);
  }

  // the host could not read gui\settings.json and started with the defaults (review C11): said once, at start
  function showSettingsNote() {
    const note = app.a && app.a.hello && app.a.hello.settingsNote;
    if (!note || app.settingsNoteShown || ui.modalOpen()) return false;
    app.settingsNoteShown = true;
    ui.openModal(`<h2 id="modal-title">Default settings for now</h2><p data-part="settings-note">${esc(note)}</p>
      <div class="row end"><button class="btn" data-safe data-action="close-modal">Close</button></div>`);
    return true;
  }

  function showProblem(x) {
    ui.openModal(`${ui.errorPanel(x, {})}<div class="row end"><button class="btn" data-safe data-action="close-modal">Close</button></div>`);
  }

  // the steps status says are out of date (M2 status --json next[]); without status: the five cards' own steps
  const STEP_LABEL = C.STEP_LABEL;
  const STEP_ARGS = { "health-plan": ["health", "plan", "--json"], conflicts: ["which", "--conflicts"] };
  // the step status names as never run (next_step, MapContext.MissingStep) goes first (rctest1221: on a list set up but
  // never read, the cards' steps failed with "'concord inventory' has not run"): extract for a list never read (it runs
  // inventory and deps too), records before the houseCARL check
  const unread = () => app.status && !app.status.reread && ["inventory", "deps", "extract"].includes(app.status.next_step);
  // another version of Concord read the mods (status reread, after an update): the next check reads them once more, before
  // its own steps. On a big list that takes minutes, so it can be stopped: the check after that goes on without it, and a
  // later one takes it up where it stopped. The same when it failed: it must not stand in the way of every other check
  const REREAD = "Reading your mods once more (only once after an update, you can stop it)";
  const reread = () => !!(app.status && app.status.reread);
  function rereadStopped() {
    const last = (app.jobs || []).filter((j) => j.state !== "running").map((j, k) => ({ j, k, at: String(j.ended || j.started || "") })).sort((p, q) => q.at.localeCompare(p.at) || q.k - p.k)[0];
    return !!last && (last.j.steps || []).some((s) => s.id === "extract" && (s.state === "stopped" || s.state === "failed"));
  }
  // status next[] less the houseCARL check when houseCARL is missing (review C4: its card has never run, so it was
  // always "due", yet no plan runs it; Check again and the check on start then had nothing to do). null when nothing
  // else is due: Check again runs the whole slim check, the check on start does not run
  function dueNext() {
    const next = app.status && Array.isArray(app.status.next) ? app.status.next : null;
    if (!next) return null;
    const noHc = K.houseCarlMissing({ setup: app.setup });
    const due = next.filter((s) => !(noHc && s === "hccheck"));
    return due.length ? due : null;
  }
  // houseCARL may have been installed, deleted or switched since the last setup, also outside this window: one quick
  // look (concord tools --json) before a check starts. When it differs, Home knows it at once and setup is read again
  // behind it.
  let looking = null;
  function freshTools() { return looking || (looking = lookAtTools().catch(() => null).finally(() => { looking = null; })); }
  // what the look said when setup, read again after it, still said something else: one more setup would say the same, and
  // First check asks at each drawing
  let setupDiffers = "";
  const setupSays = (row) => !row ? "" : row.status === "off" ? "off" : C.util.houseCarlGone(row) ? "missing" : "ok";
  async function lookAtTools() {
    if (!app.info.workspace || !C.B) return;
    const r = await C.B.callJson(app.a, ["tools", "--json"]);
    const t = r.ok && (r.data.tools || []).find((x) => x.name === "housecarl");
    if (!t) return;
    const row = C.noHc.rowOf(app.setup), was = setupSays(row);
    // found, but its start failed: setup calls that missing too
    const is = t.off ? "off" : t.found && t.started !== false ? "ok" : "missing";
    if (was === is) { setupDiffers = ""; return; }
    C.noHc.know(is, is === "off" ? "switched off by you; nothing was deleted" : is === "missing" ? (t.found ? `found in ${t.path}, but it does not start${t.start_line ? `: ${t.start_line}` : ""}` : "Concord could not find housecarl-mcp.exe") : t.path);
    if (setupDiffers === is) return;
    C.B.forgetSetup();
    setupAgain(is);
  }
  // a tool was set or installed on a page that is closed by now (Next was pressed while it still ran): one more look
  // after the one under way, which may have read the old state (firstday023 F22)
  function toolsSet() { setupDiffers = ""; return Promise.resolve(looking).then(freshTools).then(drawTools); }
  // the two pages that say which tools are there, when nobody is in a dialog
  function drawTools() {
    const p = parse();
    if ((p.name === "home" || p.name === "setup" && p.parts[0] === "first") && !ui.modalOpen()) return render({ keepScroll: true });
  }
  // setup once more, behind the page: it writes state\setup.json, which the next start reads
  function setupAgain(looked) {
    if (!app.info.workspace) return;
    C.B.setup(app.a, app.settings && app.settings.mode === "ai" ? "ai" : "solo").then(async (s) => {
      if (!s.ok) return;
      await loadSetup();
      if (typeof looked === "string") setupDiffers = setupSays(C.noHc.rowOf(app.setup)) === looked ? "" : looked;
      drawTools();
    }).catch(() => null);
  }
  // a check, put together after that look; a second press while the first is still looking starts nothing twice
  let looksFirst = false;
  async function checkAfterLook(make, opts) {
    if (looksFirst) { C.B.toast("One moment: Concord is about to start."); return null; }
    looksFirst = true;
    // that look takes a moment on a slow disk: past half a second the window says what it waits for
    const say = setTimeout(() => { app.looks = true; drawToast(); }, 500);
    let plan;
    try { await freshTools(); plan = make(); } finally { looksFirst = false; clearTimeout(say); if (app.looks) { app.looks = false; drawToast(); } }
    return startPlan(plan, opts);
  }

  // the last look for a save found none: Saves stays due until the first save is there
  function noSaveYet() {
    const last = (app.jobs || []).filter((j) => j.state !== "running").flatMap((j) => (j.steps || []).filter((s) => s.id === "saves" && (s.state === "done" || s.state === "failed")).map((s) => ({ s, at: String(j.ended || j.started || "") })))
      .sort((p, q) => q.at.localeCompare(p.at))[0];
    return !!last && last.s.note === "No saves yet";
  }

  // opts.start: the check on start, which only does what is due. A press on Check again with nothing due but the first
  // save checks the whole list: looking into the empty saves folder alone read as a button that does nothing
  function fullPlan(opts) {
    let next = dueNext();
    if (next && !(opts && opts.start) && next.every((s) => s === "saves") && noSaveYet()) next = null;
    const noHc = K.houseCarlMissing({ setup: app.setup });
    // a check that went on without houseCARL's steps: they are due again, also when they never worked before
    const left = noHc ? null : C.noHc.lastLeft(app.jobs);
    let names = (next && next.length ? next : next ? [] : ["crashes", "dlls", "saves", "deps"].concat(noHc ? [] : ["hccheck"], "lost")).filter((s) => !(noHc && s === "hccheck"));
    const missing = app.status && (reread() ? app.status.reread.then : app.status.next_step);
    const again = reread() && !rereadStopped();
    if (left && !names.includes("hccheck")) names = names.concat("hccheck");
    if (names.includes("hccheck") && (unread() || missing === "records" || (left && left.job.steps.some((s) => (s.args || [])[0] === "records" && s.state !== "done"))) && !names.includes("records")) names = names.flatMap((s) => s === "hccheck" ? ["records", s] : [s]);
    if ((unread() || again) && !names.includes("extract")) names = ["extract"].concat(names);
    // records makes the emptied script settings too
    if (names.includes("records")) names = names.filter((s) => s !== "lost");
    // two cards say "the next full check does it" while they are empty (firstday023 F20). An older concord.exe says
    // nothing of the first one
    const never = (card) => { const c = app.status && app.status.cards && app.status.cards[card]; return !!c && !c.last; };
    if (!(opts && opts.start && !names.length)) {
      if (never("loot") && !["loot", "deps", "extract"].some((s) => names.includes(s))) names = names.concat("loot");
      if (never("conflicts") && !names.includes("conflicts")) names = names.concat("conflicts");
    }
    // Fix it reads the crash check, the SKSE check and the masters: with them it is filled too, instead of "Not made yet" after a full check
    if (["crashes", "dlls", "deps", "extract", "lost"].some((s) => names.includes(s))) names = names.filter((s) => s !== "fixit").concat("fixit", "health-plan");
    return { title: next && next.length ? "Check again" : "Full check", steps: names.map((s) => ({ id: s, label: again && s === "extract" ? REREAD : STEP_LABEL[s] || s, args: STEP_ARGS[s] || [s] })) };
  }

  // ---------- writes: the confirm dialog gets the host's one-time token for exactly these arguments ----------
  async function tokensFor(plan) {
    const tokens = {};
    for (const s of plan.steps) tokens[s.id] = (await app.a.token(s.args)).token;
    return tokens;
  }

  const VERDICT_TEXT = { fixed: ["Mark crash {n} as fixed?", "If it comes back, Concord reopens it and tells you."], harmless: ["Ignore crash {n}?", "It stays in the list as ignored and no longer counts on Home."],
    open: ["Mark crash {n} as still open?", "It counts on Home again."] };
  function confirmVerdict(num, v) {
    const [title, what] = VERDICT_TEXT[v] || VERDICT_TEXT.open;
    ui.openModal(`<h2 id="modal-title">${esc(title.replace("{n}", num))}</h2><p>${esc(what)} This is kept in Concord's notes for this list. Your game, Mod Organizer and your mods are not touched. You can change it again at any time.</p>
      <div class="row end"><button class="btn ghost" data-safe data-action="close-modal">Cancel</button><button class="btn primary" data-action="verdict-go" data-n="${esc(num)}" data-v="${esc(v)}">Yes</button></div>
      ${C.util.cmd(`crashes verdict ${num} ${v}`)}`);
  }

  function markStopping(root) {
    $$('[data-action="stop"]', root).forEach((x) => { if (app.stopping[x.dataset.job]) { x.disabled = true; x.setAttribute("aria-disabled", "true"); x.innerHTML = "&#x23F3; Stopping&hellip;"; } });
  }

  // ---------- clicks ----------
  async function copyNear(btn, text) {
    const done = await Promise.resolve(app.a.copyText(text)).then((r) => !r || r.ok !== false, () => false);
    const note = btn.closest(".row") && btn.closest(".row").querySelector(".copied");
    if (note) { note.textContent = done ? "Copied." : "Not copied. Another program holds the clipboard; try again."; setTimeout(() => { note.textContent = ""; }, 2500); }
  }

  const ACTIONS = {
    "check": (b) => {
      const c = K.byId[b.dataset.card], more = b.dataset.patient ? { patient: true } : {};
      return checkAfterLook(() => { const p = c ? c.plan(Object.assign({}, app.ctx || makeCtx([]), { setup: app.setup })) : fullPlan(); return p && Object.assign({}, p, more); }, { tell: true });
    },
    "check-all": () => { if (ui.modalOpen()) ui.closeModal(); return checkAfterLook(() => fullPlan(), { tell: true }); },
    "ended-close": () => { app.ended = null; drawToast(); },
    "copy-card": (b) => { const c = K.byId[b.dataset.card]; return c && app.ctx && app.ctx.model ? copyNear(b, c.text(app.ctx.model, app.ctx)) : null; },
    "copy-downloads": (b) => copyNear(b, K.byId.updates.downloads(app.ctx.model)),
    // copy for help (0.2.1): a crash's or a finding's ready text for Reddit / Discord, from the card that shows it
    "copy-help": (b) => { const c = K.byId[b.dataset.card]; return c && c.helpText && app.ctx && app.ctx.model ? copyNear(b, c.helpText(app.ctx.model, b.dataset.key, app.ctx)) : null; },
    "copy-detail": (b) => { const box = b.closest(".err, tr, .modal"); const d = box && box.querySelector(".detail"); return app.a.copyText(C.util.share.anonymize(d ? d.textContent : "")); },
    "report": (b) => app.a.openFile(b.dataset.path).catch((e) => showProblem(C.errors.explain({ first_line: e.message }))),
    "open-folder": (b) => app.a.openFolder(b.dataset.path).catch((e) => showProblem(C.errors.explain({ first_line: e.message }))),
    // Stop answers at once (test_noai finding 13: the CLI ends after its current item, ~11 s): the button turns into
    // "Stopping..." and stays so through the re-renders until the job ends
    "stop": (b) => {
      const id = b.dataset.job;
      app.stopping[id] = Date.now();
      markStopping(b.closest('[data-part="progress"]') || document);
      drawToast();
      return Promise.resolve(app.a.stop(id)).catch((e) => { delete app.stopping[id]; showProblem(C.errors.explain({ first_line: e.message, code: e.code })); render({ keepScroll: true, keepCtx: app.ctx }); });
    },
    "run-rest": async (b) => {
      const j = (await app.a.jobs()).find((x) => x.id === b.dataset.job);
      // the reading after an update, stopped: the rest goes on without it
      const skip = (s) => s.state === "done" || reread() && j.steps.length > 1 && s.id === "extract" && s.state === "stopped";
      if (j) return startPlan({ title: j.title + " (the rest)", steps: j.steps.filter((s) => !skip(s)).map(({ id, label, args }) => ({ id, label, args })) }, { tell: true });
    },
    "rerun": async (b) => {
      const j = (await app.a.jobs()).find((x) => x.id === b.dataset.job);
      if (j) return startPlan({ title: j.title, steps: j.steps.map(({ id, label, args }) => ({ id, label, args })) }, { tell: true });
    },
    // the plugin check a check went on without (core/nohc.js)
    "hc-again": async (b) => {
      const j = (await app.a.jobs()).find((x) => x.id === b.dataset.job);
      await freshTools();
      if (K.houseCarlMissing({ setup: app.setup })) {
        const off = C.noHc.isOff(app.setup);
        ui.openModal(`<h2 id="modal-title">The plugin check cannot run</h2><p data-part="hc-gone">${off ? "houseCARL is switched off (Do not use houseCARL)." : "Concord does not find houseCARL on this PC any more."} The other checks work without it. Settings &gt; Tools Concord uses is the place to change that.</p>
          <div class="row end"><button class="btn ghost" data-safe data-action="close-modal">Close</button><a class="btn primary" href="#settings/tools">Settings</a></div>`);
        return null;
      }
      return startPlan({ title: "Plugin check", steps: j ? C.noHc.againSteps(j) : [], patient: !!j && C.noHc.slow(j) }, { tell: true });
    },
    "check-save": (b) => startPlan({ title: "Save " + K.byId.saves.shortName(b.dataset.save), steps: [{ id: "saves", label: "That save", args: ["saves", b.dataset.save] }] }, { tell: true }),
    "verdict": (b) => confirmVerdict(b.dataset.n, b.dataset.v),
    "verdict-go": async (b) => {
      const plan = { title: `Crash ${b.dataset.n}: your verdict`, steps: [{ id: "verdict", label: "Writing your verdict into Concord's notes", args: ["crashes", "verdict", b.dataset.n, b.dataset.v] }] };
      try { const tokens = await tokensFor(plan); ui.closeModal(); await startPlan(plan, { tokens }); }
      catch (e) { showProblem(C.errors.explain({ first_line: e.message, code: e.code })); }
    },
    // the health check (0.2.1): one summary from what Concord last checked; Copy as text for a post or a note
    "health-check": async () => ui.openModal(await C.health.modal(app.ctx || makeCtx([]))),
    "copy-health": async (b) => copyNear(b, await C.health.text(app.ctx || makeCtx([]))),
    // the logging check's Papyrus step (0.2.1): the CLI's guide (logs fix X: the Skyrim.ini the game reads and the lines to
    // set); Concord writes no INI (MO2 does not apply a mod's INI Tweaks, Grok p384), so the box offers Copy the lines
    "logs-fix": async (b) => {
      const fix = b.dataset.fix, label = K.byId.crashes.FIX_LABEL[fix] || fix;
      const r = await app.a.call(["logs", "fix", fix]);
      if (r.exit_code !== 0) return showProblem(C.errors.explain({ exit_code: r.exit_code, first_line: r.error_line || r.stderr || "" }));
      const out = String(r.stdout || "").split(/\r?\n/);
      const lines = out.filter((x) => /^\s{2}\S/.test(x)).map((x) => x.trim());
      app.fixLines = out.filter((x) => /^\s{6}\S/.test(x)).map((x) => x.trim()).join("\r\n");
      ui.openModal(`<h2 id="modal-title">${esc(label)}</h2><ul data-part="fix-preview">${lines.map((x) => `<li>${esc(x)}</li>`).join("")}</ul>
        <pre class="mono" data-part="fix-lines">${esc(app.fixLines)}</pre>
        <div class="row end"><span class="copied small muted" aria-live="polite"></span><button class="btn" data-action="copy-fix-lines">Copy the lines</button><button class="btn primary" data-safe data-action="close-modal">Close</button></div>
        ${C.util.cmd(`logs fix ${fix}`)}`);
    },
    "copy-fix-lines": (b) => copyNear(b, app.fixLines || ""),
    "clean": (b) => K.byId.saves.confirmClean(b.dataset.save, app.ctx),
    "clean-go": async (b) => {
      const plan = K.byId.saves.cleanPlan(b.dataset.save);
      try {
        const tokens = await tokensFor(plan);
        app.cleanJob = null;
        const id = await startPlan(plan, { tokens });
        if (!id) return;
        app.cleanJob = id;
        const j = (await app.a.jobs()).find((x) => x.id === id);
        ui.openModal(K.byId.saves.cleanResult(j, app.ctx));
        applyBars($("#modal"));
      } catch (e) { showProblem(C.errors.explain({ first_line: e.message, code: e.code })); }
    },
    "close-modal": () => { ui.closeModal(); drawToast(); },
    "reread": () => startPlan({ title: "Reading your mods once more", steps: [{ id: "extract", label: REREAD, args: ["extract"] }] }, { tell: true }),
    "refresh-nexus": () => startPlan({ title: "Nexus facts", steps: [{ id: "nexus", label: STEP_LABEL.nexus, args: ["nexus"] }] }, { online: true, tell: true }),
    "look-again": async () => { await reloadInfo(); return render(); },
    "hide-nexus-line": () => { app.nexusLineHidden = true; return render({ keepScroll: true }); },
    // the chip with the profile: Settings, at Your list; pressed there again, it goes there again
    "change-profile": () => { if (location.hash === "#settings/list") return render(); location.hash = "#settings/list"; }
  };

  document.addEventListener("click", (e) => {
    const link = e.target.closest("a[data-ext]");
    if (link) { e.preventDefault(); app.a.openExternal(link.getAttribute("href")).catch((err) => showProblem(C.errors.explain({ first_line: err.message }))); return; }
    const b = e.target.closest("[data-action]");
    if (!b || b.disabled) return;
    const f = ACTIONS[b.dataset.action];
    if (!f) return;
    e.preventDefault();
    Promise.resolve(f(b)).catch((err) => console.error(err));
  });
  document.addEventListener("keydown", (e) => { if (e.key === "Escape" && ui.modalOpen()) { ui.closeModal(); drawToast(); } });
  window.addEventListener("hashchange", () => render());

  // ---------- live updates ----------
  let changedTimer = null, jobTimer = null;
  const jobEnds = [];
  function refreshTop() { const top = $(".top"); if (top) { top.outerHTML = topBar(); } }
  // a page that was due while a dialog was open is drawn when the dialog is closed
  app.drawLate = (ms) => setTimeout(() => { if (app.late && !ui.modalOpen()) render({ keepScroll: true }); }, ms);
  function onChanged() {
    clearTimeout(changedTimer);
    changedTimer = setTimeout(async () => {
      await Promise.all([loadStatus(), loadSetup()]);
      const name = parse().name;
      const due = name === "home" || name === "card" || name === "jobs";
      if (due && !ui.modalOpen()) render({ keepScroll: true });
      else { if (due) app.late = true; refreshTop(); }
    }, 400);
  }
  async function onJob(d) {
    if (d && d.job && app.ctx && app.ctx.missed) app.ctx.missed[d.job.id] = d;
    // a check or a change that ended may change what setup --json says: the kept answers of Settings, Your tools, Tool
    // tips and Concord in Codex are read again on their next open
    if (d && d.job && d.job.state !== "running") { if (C.B && C.B.forgetSetup) C.B.forgetSetup(); if (C.full && C.full.forgetCall) C.full.forgetCall(); }
    if (d && d.job) { noteEnd(d.job); if (d.job.state !== "running" && d.job.steps.some((s) => s.note)) onChanged(); }   // "No saves yet" writes no file the page would hear about
    app.jobs = await jobsHere();
    sayResumed();   // also a check of a list that was opened later
    if (d && d.job && d.job.state !== "running" && (d.job.steps || []).some((s) => (s.args || [])[0] === "tools")) freshTools().then(() => { if (parse().name === "home") onChanged(); });
    for (const id of Object.keys(app.stopping)) if (!app.jobs.some((j) => j.id === id && j.state === "running")) delete app.stopping[id];
    if (app.cleanJob && d.job.id === app.cleanJob && ui.modalOpen()) {
      $("#modal").innerHTML = K.byId.saves.cleanResult(d.job, app.ctx);
      applyBars($("#modal"));
      if (d.job.state !== "running") app.cleanJob = null;
    }
    // every end of this wait counts: a check's end comes a few ms after its last step's
    if (d && d.job && d.job.state !== "running") jobEnds.push(d.job);
    if (jobTimer) return;
    jobTimer = setTimeout(() => {
      jobTimer = null;
      const ends = jobEnds.splice(0);
      const name = parse().name;
      // Home's last line says what the check did, also when no result changed (a check that failed or was stopped)
      // the page that started this check is gone (the window replaced it), so nobody else draws its result on a page of the full version
      const due = name === "jobs" || (name === "home" && ends.length && $('[data-part="cards"]')) || (["full", "install", "history"].includes(name) && ends.some((j) => j.takenOver));
      if (due && !ui.modalOpen()) render({ keepScroll: true, keepCtx: name === "jobs" ? app.ctx : null });
      else { if (due) app.late = true; drawToast(); refreshTop(); }
    }, 250);
  }

  // ---------- start ----------
  // the start splash (index.html) says what it waits for once start-up takes longer than 10 s, instead of looking stuck
  function splashWait(what) {
    app.waiting = what;
    if (app.splashTick) return;
    const t0 = Date.now();
    app.splashTick = setInterval(() => {
      const p = $("#splash-wait");
      if (!p) { clearInterval(app.splashTick); return; }
      if (Date.now() - t0 >= 10000) p.textContent = `Still starting: waiting for ${app.waiting}.`;
    }, 500);
  }

  // ---- Mod Organizer's Concord button (or a second start of the window) asks for a list and maybe a page ----
  // o = { instance, profile, ready (Concord has notes for it), same (this window's list already), route }
  async function openAsked(o) {
    if (!o) return;
    const go = (h) => { if (location.hash === "#" + h) return render(); location.hash = "#" + h; };
    if (!o.instance || o.same) { if (o.route && app.info.workspace) { ui.closeModal(); await go(o.route); } return; }
    // a check belongs to the list it was started on: never change the list under it
    const still = (await app.a.jobs()).filter((j) => j.state === "running" && C.checksList(j));
    if (still.length) {
      const which = still.some((j) => !j.elsewhere) ? (app.info.workspace && app.info.workspace.profile) || "your list" : "another list";
      ui.openModal(`<h2 id="modal-title">Concord is still checking</h2><p data-part="open-later">Concord is still checking ${esc(which)}. When it is done, press the button in Mod Organizer again for ${esc(o.profile)}.</p>
        <div class="row end"><button class="btn" data-safe data-action="close-modal">Close</button></div>`);
      return;
    }
    ui.closeModal();
    if (!o.ready) {
      sessionStorage.setItem("concord.setup", JSON.stringify({ instance: o.instance, profile: o.profile }));
      await go(app.settings && app.settings.mode ? "setup/profile" : "setup");
      return;
    }
    let known = null;
    try {
      known = (await app.a.useWorkspace({ instance: o.instance, profile: o.profile }) || {}).known;
      await reloadInfo();
    } catch (e) {
      ui.openModal(`<h2 id="modal-title">Concord could not open ${esc(o.profile || "that list")}</h2><div data-part="open-failed">${ui.errorPanel(C.errors.explain({ first_line: (e && e.message) || String(e) }), {})}</div>
        <div class="row end"><button class="btn" data-safe data-action="close-modal">Close</button></div>`);
      return;
    }
    await go(o.route || "home");
    await C.own.knownAtStart(known);
  }

  async function boot() {
    const root = $("#root");
    let asked = null, up = false;
    try {
      app.a = C.adapter.pick();
      // another list: what the pages kept of the one before goes
      app.a.on("workspace", () => { if (C.B && C.B.forgetSetup) C.B.forgetSetup(); if (C.full && C.full.forgetList) C.full.forgetList(); });
      app.a.on("open", (o) => { if (up) openAsked(o); else asked = o; });
      splashWait("the concord.exe in this folder to answer (the window asks what it can do)");
      app.info = await app.a.info();
      app.settings = app.info.settings || await app.a.settings();
    } catch (e) {
      root.innerHTML = `<div class="content">${ui.errorPanel(C.errors.explain({ first_line: (e && e.message) || String(e) }), {})}</div>`;
      return;
    }
    // the concord.exe beside the window must have what the window reads (capabilities --json; the window and the main
    // files update separately, DESIGN 8 Packaging): an older one gets one plain page instead of half-working cards
    const NEEDS = ["init-no-default", "status-json", "progress-jsonl", "offline", "instances-check", "setup-json"];
    const lacks = app.a.kind === "bridge" ? NEEDS.filter((c) => !(app.info.capabilities || []).includes(c)) : [];
    if (app.a.kind === "bridge" && (!app.info.concord || !app.info.concord.found || lacks.length)) {
      const v = app.info.concord && app.info.concord.version;
      root.innerHTML = `<div class="content">${ui.errorPanel({ id: "older-concord", title: "Concord's main files are too old for this window",
        body: `This window runs the concord.exe in its own folder${v ? `, which is Concord ${v}` : ""}. It needs the main files of the same Concord release as the window. Download Concord from its Nexus page and unzip it over this folder (your lists and notes stay).`,
        detail: `concord.exe: ${(app.info.concord && app.info.concord.exe) || "?"}; missing: ${lacks.join(", ") || "concord.exe"}`, actions: [] }, {})}
        <div class="row"><a class="btn primary" href="https://www.nexusmods.com/skyrimspecialedition/mods/204041" data-ext="1">Concord on Nexus &#x2197;</a></div></div>`;
      document.body.dataset.ready = "1";
      return;
    }
    document.body.dataset.adapter = app.a.kind;
    app.a.on("changed", onChanged);
    app.a.on("job", onJob);
    // questions to Concord that wait for more than a moment: said, so that a page that stays empty has its reason
    let asking = 0, sayAsking = 0;
    app.a.on("questions", (d) => {
      asking = d.waiting;
      const show = () => { sayAsking = 0; if (app.questions !== asking) { app.questions = asking; drawToast(); } };
      if (app.questions) show();
      else if (asking && !sayAsking) sayAsking = setTimeout(show, 1500);
    });
    app.a.on("settings", async (d) => { app.settings = (d && d.settings) || await app.a.settings(); applyDisplay(); });
    applyDisplay();
    splashWait("Concord's notes on your list (concord status and setup)");
    if (app.info.workspace) await Promise.all([loadStatus(), loadSetup()]);
    splashWait("the list of running checks");
    app.jobs = await jobsHere();
    splashWait("the first page (it asks concord.exe what it found)");
    await render();
    up = true;
    const known = app.info.known;
    await openAsked(asked || app.info.open);
    const asks = known ? C.own.knownAtStart(known) : null;
    sayResumed();
    showSettingsNote();
    // the last setup did not find houseCARL: it may be there by now, so Home does not go on saying it is missing
    if (app.info.workspace && C.util.houseCarlGone(C.noHc.rowOf(app.setup)) && !C.noHc.isOff(app.setup)) freshTools();
    // check again on start: never asks, runs offline, leaves the Nexus offer on Home (DESIGN 4.6); a list never read waits
    // for the person's first check (several minutes; rctest1221)
    // and for the answer to "Concord already knows this list"
    const checkOnStart = async () => {
      if (!(app.info.workspace && app.settings.check_on_start && !runningAll().length && app.status && dueNext() && !unread())) return;
      await freshTools();
      if (dueNext()) startPlan(fullPlan({ start: true }), { fromStart: true });
    };
    if (asks) asks.then(checkOnStart); else await checkOnStart();
    // newer versions of the helper programs, behind the page
    if (C.B && C.B.quietLook) C.B.quietLook(app.a).then((news) => { if (!news || ui.modalOpen()) return; if (parse().name === "home") render({ keepScroll: true }); else C.B.redrawTools(); });
    document.body.dataset.ready = "1";
    // page tests and screenshots (from disk, fake adapter only): src/Concord.Desktop/webtests/, not part of the exe
    const q = new URLSearchParams(location.search);
    if (app.a.kind === "fake" && (q.has("do") || q.has("test"))) {
      for (const f of ["harness.js"].concat(q.has("test") ? ["tests.js"] : [])) {
        const s = document.createElement("script");
        s.src = "../webtests/" + f;
        document.body.appendChild(s);
        await new Promise((r) => { s.onload = r; s.onerror = r; });
      }
    }
  }

  app.render = render;
  app.reloadInfo = reloadInfo;
  app.normStatus = normStatus;
  // web B sets [data-pct] widths itself until this is there (its item 8)
  app.applyBars = applyBars;
  app.startPlan = startPlan;
  app.freshTools = freshTools;
  app.setupAgain = setupAgain;
  app.toolsSet = toolsSet;
  app.gate = gate;
  app.fullPlan = fullPlan;
  app.dueNext = dueNext;
  app.rereadStopped = rereadStopped;
  app.showSettingsNote = showSettingsNote;
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", boot); else boot();
})(window.Concord);
