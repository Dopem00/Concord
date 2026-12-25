// The full version's pages inside web A's window shell (js/main.js): only in the window's index.html, after main.js. It
// gives main.js's router the full routes (C.full.match), its nav the full entries (C.navExtra) and Home the full cards,
// gives the pages a dialog that answers with the button pressed (ctx.openModal resolves data-close), and hands the
// host's drops on a tool row to the zip install. A later screen shows only when the concord.exe beside the window has
// what it reads (capabilities --json); an older one keeps the slim window as it was.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const ui = C.ui;

  // route prefix -> [nav label, icon, capabilities it needs]
  const SCREENS = [
    ["card/conflicts", "Which mod wins", "&#x21C4;", ["conflicts-summary"]],
    // record clashes (lane w022-clash-page): what a mod lost to plugins loaded later, record by record
    ["card/recordclashes", "Record clashes", "&#x1F500;", ["record-clashes"]],
    ["card/place", "What changed this place", "&#x1F4CD;", ["place"]],
    ["card/landback", "Put lost land back", "&#x26F0;", ["land-back"]],
    ["card/hotkeys", "Hotkeys", "&#x2328;", ["hotkeys-summary"]],
    // every setting of every mod (lane w023-settings)
    ["full/allsettings", "All settings", "&#x2699;", ["settings-page"]],
    ["card/changes", "What changed", "&#x2195;", ["update-status-json"]],
    ["history", "History", "&#x1F4D6;", ["decisions-json"]],
    ["full/devbench", "Run a test", "&#x25B6;", ["devbench"]],
    ["full/perf", "Performance mode", "&#x23E9;", ["perf-status-json"]],
    // Skyrim won't start (lane wontstart): one answer first, eight quick checks
    ["full/wontstart", "Skyrim won't start", "&#x26D4;", ["wontstart"]],
    // Fix it (lane concordwrite1221): what to install, and load order changes with a preview and an undo
    ["full/fixit", "Fix it", "&#x1F527;", ["fixit"]],
    // MO2's mods and plugins, each with an on/off button (lane fix022)
    ["full/switch", "Mods on or off", "&#x2611;", ["mo2-list"]],
    // what a mod leaves in a save, before it is turned off (lane takeout)
    ["full/takeout", "Take a mod out", "&#x1F4E4;", ["takeout"]],
    // Maintenance (lane concord_desktop_wave2_ui): plugin slots (ESLifier), dark faces, ITM cleaned copies
    ["full/maintain", "Maintenance", "&#x1F9F9;", ["eslifier-slots", "darkface", "itm-json"]],
    // the patches Concord wrote, and one refresh for all of them (lane refreshall)
    ["full/patches", "My Concord patches", "&#x1F504;", ["patches-refresh"]],
    // the navmesh doctor, the long-distance routes and the bake pre-flight (lane concordnav1221, onto concord-next by lane
    // concord_desktop_wave3_ui)
    ["full/navmesh", "Navmesh", "&#x1F5FA;", ["navmesh"]],
    // the SkySteward port's cards (lane guistewardcards1221)
    ["full/findpatches", "Find patches", "&#x1F517;", ["find-patches", "mo2-list"]],
    ["card/patches", "Patches you already have", "&#x1F9E9;", ["steward-patches"]],
    ["card/pages", "Saved Nexus pages", "&#x1F4C4;", ["steward-catalog"]],
    ["card/search", "Patch search", "&#x1F50E;", ["steward-search"]],
    ["card/age", "Patch age", "&#x231B;", ["steward-age"]],
    ["card/installs", "Installs", "&#x1F4E5;", ["installs-json"]],
    ["card/author", "Author advice", "&#x1F4AC;", ["steward-author"]],
    ["card/tracking", "Patch tracking", "&#x1F4CC;", ["steward-tracking"]],
  ];
  const TOOLS = [
    ["install", "Install a tool", "&#x1F4E6;", ["tools-install"]],
    ["full/tips", "Tool tips", "&#x1F4A1;", []],
    ["full/codex", "Concord in Codex", "&#x1F4AC;", ["connect"]],
  ];
  const HOME_NEEDS = { conflicts: "conflicts-summary", recordclashes: "record-clashes", place: "place", hotkeys: "hotkeys-summary", changes: "update-status-json",
    "steward-patches": "steward-patches", "steward-pages": "steward-catalog", "steward-search": "steward-search", "steward-age": "steward-age",
    "steward-installs": "installs-json", "steward-author": "steward-author", "steward-tracking": "steward-tracking", fixit: "fixit" };

  function caps() {
    const a = C.app && C.app.a;
    if (!a || a.kind !== "bridge") return null; // the fake (from disk): everything
    return new Set((C.app.info && C.app.info.capabilities) || []);
  }
  const allowed = (need) => { const c = caps(); return !c || need.every((x) => c.has(x)); };

  // ---------- the dialog: resolves with the data-close value of the button pressed (null: Esc, Cancel, closed) ----------
  let pending = null;
  function openModal(html, bind) {
    F.toastEnd();
    if (pending) { const p = pending; pending = null; p(null); }
    return new Promise((resolve) => {
      pending = resolve;
      const done = (v) => { if (pending === resolve) { pending = null; C.app.onModalClosed = null; resolve(v); } };
      ui.openModal(html, (m) => {
        m.querySelectorAll("[data-close]").forEach((b) => b.addEventListener("click", () => { const v = b.dataset.close || null; done(v); ui.closeModal(v); }));
        if (bind) bind(m);
        if (C.app.applyBars) C.app.applyBars(m);
      });
      C.app.onModalClosed = () => done(null);
    });
  }
  function closeModal(v) {
    const p = pending;
    pending = null;
    if (C.app) C.app.onModalClosed = null;
    ui.closeModal(v);
    if (p) p(v === undefined ? null : v);
  }

  // a question belongs to the page it was asked on. Concord looks first at what a change would do, which takes ten seconds
  // on a big list; whoever has gone to another page by then must not meet "Turn this mod off?" there (24 Dec). It is
  // dropped like Cancel. stays: what came out of a change that was made, which is told on any page
  const askOn = (page) => (html, bind, stays) => {
    if (stays || page.route.test(location.hash.replace(/^#/, ""))) return openModal(html, bind);
    F.toast("You left the page, so Concord did not ask. Nothing was changed.");
    return Promise.resolve(null);
  };

  // ---------- routes ----------
  // main.js asks: is "<name>/<parts>" a full page? -> { route (for the nav), render(ctx), mount(root, ctx) }
  F.match = function (name, parts) {
    // main.js decodes each segment; the full pages read them as the hash has them (encoded), as their own router did
    const segs = [name].concat((parts || []).map((s) => encodeURIComponent(s)));
    const h = segs.join("/");
    const page = F.pages.find((p) => p.route.test(h));
    if (!page) return null;
    const screen = SCREENS.concat(TOOLS).find(([r]) => h === r || h.startsWith(r + "/"));
    if (screen && !allowed(screen[3])) return null;
    return {
      route: screen ? screen[0] : h,
      render: (ctx) => { Object.assign(ctx, { openModal: askOn(page), closeModal }); F.ctx = ctx; return page.render(ctx, segs); },
      // a page's bind may return a function that ends what it started (a job listener): run when the page is left
      mount: (root, ctx) => {
        const off = page.bind ? page.bind(root, ctx, segs) : null;
        return () => { if (typeof off === "function") off(); if (pending) closeModal(null); };
      }
    };
  };

  // the nav: the later screens after the five cards, the tool screens in the Tools group
  C.navExtra = () => SCREENS.filter(([, , , need]) => allowed(need)).map(([r, t, ic]) => [r, ic, t]);
  C.navTools = () => TOOLS.filter(([, , , need]) => allowed(need)).map(([r, t, ic]) => [r, ic, t]);

  // Home: the full cards after the slim ones, in their order. The patch and page cards that have nothing to say yet stand in
  // one folded line at the end: a first look at Home meets the cards that found something, not a row of "Not checked yet"
  const LATER = /^steward-/, quiet = (h) => /class="badge b-grey"/.test(h) && !/class="card (urgent|warn|good)/.test(h);
  C.homeExtra = async (ctx) => {
    Object.assign(ctx, { openModal, closeModal });
    const cards = F.homeCards.filter((c) => allowed(HOME_NEEDS[c.id] ? [HOME_NEEDS[c.id]] : [])).sort((p, q) => p.order - q.order);
    const html = await Promise.all(cards.map((c) => c.render(ctx).catch(() => "")));
    const fold = html.filter((h, i) => h && LATER.test(cards[i].id) && quiet(h));
    if (fold.length < 2) return html.filter(Boolean).join("");
    const names = fold.map((h) => (h.match(/<h3>(.*?)<\/h3>/) || ["", ""])[1]).filter(Boolean).join(" &middot; ");
    return html.filter((h) => h && !fold.includes(h)).join("") + `<details class="homemore" data-navgroup="homemore"${C.app && C.app.navOpen && C.app.navOpen.homemore ? " open" : ""}>
      <summary><b>${fold.length} more, for when you need them</b> <span class="small muted">${names}</span></summary><div class="cards">${fold.join("")}</div></details>`;
  };

  // ---------- drops on a tool row (route B: the host gives the page the path it kept) ----------
  function hookDrops() {
    const a = C.app && C.app.a;
    if (!a || F._dropsHooked) return;
    F._dropsHooked = true;
    if (C.B && C.B.dropAnywhere) C.B.dropAnywhere(a); // a helper program dropped on any page (tooldrop_1224)
    a.on("drop", (d) => { if (d && /^tool:/.test(d.target || "") && F.install) F.install.onDrop(d); });
  }
  const t = setInterval(() => { if (C.app && C.app.a) { clearInterval(t); hookDrops(); } }, 200);

  F.shell = { openModal, closeModal, allowed };
})(window.Concord);
