// LOCAL STAND-IN: replace with web A's on merge (web A's app shell, router and dialog). The smallest shell that lets the
// full-version pages run and be tested before gui-slim has its own: a side nav, a hash router, one modal, the click
// rules (data-ext links leave through the adapter's allow-list; data-close closes the dialog) and a minimal Home that
// shows only the full version's cards. Pages register in C.full (see the README in this folder).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, $, $$ } = C.util;

  const NAV = [["home", "&#x2302;", "Home"], ["card/conflicts", "&#x21C4;", "Which mod wins"], ["card/recordclashes", "&#x1F500;", "Record clashes"], ["card/place", "&#x1F5FA;", "What changed this place"], ["card/landback", "&#x26F0;", "Put lost land back"], ["card/hotkeys", "&#x2328;", "Hotkeys"], ["full/allsettings", "&#x2699;", "All settings"],
    ["card/changes", "&#x2195;", "What changed"], ["history", "&#x1F4D6;", "History"], ["full/tips", "&#x1F4A1;", "Tool tips"],
    ["install", "&#x1F4E6;", "Installing a zip"], ["full/codex", "&#x1F4AC;", "Codex"]];

  function frame(route, html, ctx) {
    const on = (r) => route === r || route.startsWith(r + "/");
    return `<div class="app"><nav class="side" aria-label="Main">
        <a class="brand" href="#home"><img src="_local/concord-mark.png" alt=""><b>Concord</b></a>
        ${NAV.map(([r, ic, t]) => `<a class="nav${on(r) ? " on" : ""}" href="#${r}"><span class="ic" aria-hidden="true">${ic}</span>${t}</a>`).join("")}
        <div class="grow"></div>
        <div class="offline"><b>&#x25CF; Full-version pages.</b> Sample data with made-up names (${esc(ctx.adapter.kind)} adapter, scenario ${esc(ctx.adapter.scenario || "")}).</div>
      </nav><main class="main" id="main"><div class="content">${html}</div></main></div>`;
  }

  // the one dialog: html in, focus on #no (or the first button), Esc and data-close shut it; resolves when it closes
  function openModal(html, bind) {
    const scrim = $("#scrim"), m = $("#modal");
    m.innerHTML = html;
    scrim.classList.add("on");
    m.scrollTop = 0; // not where the dialog before it was left
    const first = $("#no", m) || $("button, a, input", m);
    if (first) first.focus({ preventScroll: true });
    return new Promise((resolve) => {
      F._closeModal = (v) => { scrim.classList.remove("on"); m.innerHTML = ""; F._closeModal = null; resolve(v); };
      $$("[data-close]", m).forEach((b) => b.addEventListener("click", () => F._closeModal && F._closeModal(b.dataset.close || null)));
      if (bind) bind(m);
    });
  }
  const closeModal = (v) => F._closeModal && F._closeModal(v);

  async function home(ctx) {
    const cards = F.homeCards.slice().sort((a, b) => a.order - b.order);
    const html = await Promise.all(cards.map((c) => c.render(ctx).catch((e) => `<div class="card"><h3>${esc(c.id)}</h3><p class="small">${esc(e.message || e)}</p></div>`)));
    return `<div class="hello"><div><h1>Your list at a glance</h1><div class="muted">Only the full version's cards are on this page; the slim cards come from web A's Home after the merge.</div></div></div>
      <div class="cards">${html.join("")}</div>`;
  }

  let unbind = null;   // what the last page's bind returned (a job listener's end)
  async function render(ctx, keep) { // keep: a dialog that opened while this drawing was on its way stays
    const h = location.hash.replace(/^#/, "").replace(/~cmds$/, "") || "home";
    const settings = await ctx.adapter.settings();
    document.body.classList.toggle("cmds-off", !(settings.show_commands || location.hash.endsWith("~cmds")));
    const page = F.pages.find((p) => p.route.test(h));
    let html;
    try { html = page ? await page.render(ctx, h.split("/")) : await home(ctx); }
    catch (e) { html = `<div class="err" role="alert"><h3>&#x2716; This page could not be drawn</h3><p class="mono small">${esc(e && (e.message || e.code) || e)}</p></div>`; document.body.dataset.error = String(e && (e.stack || e.message) || e); }
    $("#root").innerHTML = frame(h, html, ctx);
    if (!keep && document.body.dataset.rendered !== h) closeModal();   // like the window: a redraw of the same page keeps its dialog
    if (typeof unbind === "function") unbind();
    unbind = page && page.bind ? await page.bind($("#root"), ctx, h.split("/")) : null;
    F.homeCards.forEach((c) => c.bind && c.bind($("#root"), ctx));
    document.body.dataset.rendered = h;
  }

  function start(adapter) {
    const ctx = { adapter, openModal, closeModal, rerender: () => render(ctx) };
    window.addEventListener("error", (e) => { document.body.dataset.error = String(e.message); });
    window.addEventListener("unhandledrejection", (e) => { document.body.dataset.error = String(e.reason && (e.reason.message || e.reason.code) || e.reason); });
    document.addEventListener("click", (e) => {
      const a = e.target.closest("a[data-ext]");
      if (a) { e.preventDefault(); adapter.openExternal(a.getAttribute("href")); }
    });
    document.addEventListener("keydown", (e) => { if (e.key === "Escape") closeModal(); });
    adapter.on("changed", () => { if (!F._closeModal) render(ctx, true); });
    window.addEventListener("hashchange", () => render(ctx));
    F.ctx = ctx;
    return render(ctx);
  }
  Object.assign(F, { start, openModal, closeModal, render });
})(window.Concord);
