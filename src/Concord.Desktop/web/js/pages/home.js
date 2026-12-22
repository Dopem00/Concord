// Home: the status lines, four counters and the five slim cards, most urgent first (level, then card order).
// The full version's cards (Which mod wins, Hotkeys, What changed) follow them when web/full is loaded (C.homeExtra).
(function (C) {
  const { esc, badge, n, when, plural } = C.util;
  const ui = C.ui, K = C.cards;
  const HOUSECARL = "https://www.nexusmods.com/skyrimspecialedition/mods/181738";

  async function home(ctx) {
    const models = await Promise.all(K.list.map(async (c) => ({ card: c, m: await c.load(ctx) })));
    ctx.models = Object.fromEntries(models.map((x) => [x.card.id, x.m]));
    models.sort((p, q) => (K.RANK[p.m.level] - K.RANK[q.m.level]) || (p.card.order - q.card.order));
    const needs = models.filter((x) => x.m.level === "needs" || x.m.level === "error").length;
    const look = models.filter((x) => x.m.level === "look").length;
    const dl = ctx.models.dlls;
    const st = ctx.status;
    const noHc = K.houseCarlMissing(ctx);
    const nexus = await K.readOr(ctx, "state\\nexus.json");
    const nx = nexus.data;
    const internet = (ctx.settings && ctx.settings.internet) || "ask";
    const hidden = C.app.nexusLineHidden;
    let nexusLine = "";
    if (nx && !noHc && !hidden && (nx.offline || nx.not_asked)) {
      // an offline first check has no date at all (taken ""): "never asked yet", not "are from :" (test_noai finding 2)
      const at = when(nx.taken, C.app.now());
      const age = at ? `Nexus facts on your mods' pages are from <b>${esc(at)}</b>` : "Concord has not asked Nexus about your mods yet";
      const missing = !at ? "" : nx.not_asked ? ` ${plural(nx.not_asked, "new mod is", "new mods are")} not looked up yet.` : "";
      // the badge says what happened (Nexus was not asked), not what the button needs (test_noai finding 19)
      nexusLine = internet === "never"
        ? `<div class="panel small row nowrap-row" role="status" data-part="nexus-line">${badge("grey", "Nexus not asked")} <span class="grow1">${age}: Internet is set to Never.${missing}</span><a class="btn ghost" href="#settings">Settings</a></div>`
        : `<div class="panel small row nowrap-row" role="status" data-part="nexus-line">${badge("grey", "Nexus not asked")} <span class="grow1">${age}${at ? ": the last check did not ask Nexus" : ""}.${missing}</span><button class="btn" data-action="refresh-nexus">Ask Nexus now</button><button class="btn ghost" data-action="hide-nexus-line">Not now</button></div>`;
    }
    // status --json failed (st null) while the cards have results: not "Nothing is checked yet" above them (polish020)
    const empty = (!st || !st.steps || !st.steps.length) && models.every((x) => x.m.state === "empty" || x.m.state === "gone");
    const more = C.homeExtra ? await C.homeExtra(ctx) : "";
    return `
      <div class="hello"><div><h1>Your list at a glance</h1><div class="muted">${empty ? "Nothing is checked yet. Check again reads your list; it changes nothing." : "Most urgent first. Open a card to see what it is, why it matters and what to do."}</div></div><span class="sp"></span></div>
      <div class="summary" data-part="counters">
        <div class="stat"><div class="n red">${n(needs)}</div><div class="l">need you now</div></div>
        <div class="stat"><div class="n gold">${n(look)}</div><div class="l">worth a look</div></div>
        <div class="stat"><div class="n teal">${dl && dl.state === "ok" ? n(dl.fine) : "&ndash;"}</div><div class="l">SKSE plugins fine</div></div>
        <div class="stat"><div class="n">${st && st.mods ? n(st.mods) : "&ndash;"}</div><div class="l">${st && st.paths ? `mods read, ${n(st.paths)} files` : "mods read"}</div></div>
      </div>
      ${noHc ? `<div class="panel small row nowrap-row" role="status" data-part="nohc-line">${badge("amber", "houseCARL not installed")} <span class="grow1">The plugin check is greyed out. Crashes, saves, SKSE plugins and updates work without it. Your MCM menus' hotkeys are off too. Concord asks Nexus itself for the facts on your mods (mods with a very long file list wait for houseCARL).</span><a class="btn" href="${HOUSECARL}" data-ext="1">Get houseCARL &#x2197;</a><a class="btn ghost" href="#settings">Add it&hellip;</a></div>` : ""}
      ${nexusLine}
      ${empty ? `<div class="row mb16"><button class="btn primary" data-action="check-all">&#x21BB; Check my list now</button><span class="muted small">Reads your list, crashes, SKSE plugins, saves and plugins. Nothing in your game or your mods is changed.</span></div>` : ""}
      <div class="cards" data-part="cards">${models.map((x) => ui.cardTile(x.card.tile(x.m, ctx))).join("")}${more}</div>
      ${C.homeExtra ? "" : `<p class="muted small mt18">More cards (which mod wins, hotkeys, what changed) come in a later version of the window. The command line and your AI app have them today.</p>`}`;
  }

  C.routes = C.routes || {};
  C.routes.home = home;
})(window.Concord);
