// Home: the status lines, four counters and the five slim cards, most urgent first (level, then card order).
// The full version's cards (Which mod wins, Hotkeys, What changed) follow them when web/full is loaded (C.homeExtra).
(function (C) {
  const { esc, badge, n, when, plural } = C.util;
  const ui = C.ui, K = C.cards;

  async function home(ctx) {
    const models = await Promise.all(K.list.map(async (c) => ({ card: c, m: await c.load(ctx) })));
    ctx.models = Object.fromEntries(models.map((x) => [x.card.id, x.m]));
    models.sort((p, q) => (K.RANK[p.m.level] - K.RANK[q.m.level]) || (p.card.order - q.card.order));
    const dl = ctx.models.dlls;
    const st = ctx.status;
    const noHc = K.houseCarlMissing(ctx), hcOff = C.noHc.isOff(ctx.setup);
    const nexus = await K.readOr(ctx, "state\\nexus.json");
    const nx = nexus.data;
    const internet = (ctx.settings && ctx.settings.internet) || "ask";
    const hidden = C.app.nexusLineHidden;
    let nexusLine = "";
    if (nx && nx.no_answer && !hidden && internet !== "never") {
      const at = when(nx.taken, C.app.now());
      nexusLine = `<div class="panel small row nowrap-row" role="status" data-part="nexus-line">${badge("amber", "Nexus did not answer")} <span class="grow1">Your mods' pages were not looked up.${at ? ` What Concord knows about them is from <b>${esc(at)}</b>.` : ""} Are you online? Ask again later.</span><button class="btn" data-action="refresh-nexus">Ask Nexus again</button><button class="btn ghost" data-action="hide-nexus-line">Not now</button></div>`;
    } else if (nx && (!noHc || hcOff) && !hidden && (nx.offline || nx.not_asked)) {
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
    // no result at all: a new list, or no notes: the set-up never ended, or their folder was deleted or renamed (then not even workspace.json is there)
    if (empty && C.app.info.workspace && await ctx.adapter.read("workspace.json").then((x) => !x, () => false)) return `<div class="hello"><div><h1>Your list at a glance</h1></div></div>
      <div class="err" role="alert" data-part="notes-gone"><h3>&#x2716; Concord finds no notes for this list</h3>
        <p>The folder <span class="mono small">${esc((C.app.info.workspace && C.app.info.workspace.root) || "")}</span> has no notes of this list: the set-up did not finish, or the folder was deleted, renamed or is on a drive that is not connected. Your game and your mods are not touched by this.</p>
        <p>Did you move it? Put it back and press Look again. Did the set-up stop, or did you delete it? Pick your list again: Concord makes a new folder and checks once more. Your own notes and the history in the old folder do not come back.</p>
        <div class="row mt8"><a class="btn primary" href="#setup/mo2">Pick my list again</a><button class="btn" data-action="look-again">Look again</button></div></div>`;
    // another version of Concord read the mods: what the next check does about it, and that it can wait
    const again = st && st.reread && !(C.app.jobs || []).some((j) => j.state === "running" && j.steps.some((s) => s.id === "extract"));
    const reread = !again ? "" : `<div class="panel small row nowrap-row" role="status" data-part="reread-line">${badge("amber", "Read by an older Concord")} <span class="grow1">${C.app.rereadStopped && C.app.rereadStopped()
      ? "The new reading of your mods was stopped or did not finish. The next check goes on without it. Concord can go on where it stopped at any time." : `The next check reads ${plural(st.reread.mods, "mod", "mods")} once more, because this version finds and hides more than the one before. That happens once and takes a few minutes on a big list. You can stop it and go on.`}</span><button class="btn" data-action="reread">Read them now</button></div>`;
    const more = C.homeExtra ? await C.homeExtra(ctx) : "";
    const tiles = models.map((x) => ui.cardTile(x.card.tile(x.m, ctx))).join("") + more;
    // a check that went on without houseCARL says so itself (homeLine)
    const plug = models.find((x) => x.card.id === "plugins"), left = noHc ? "" : C.noHc.homeLine(C.app.jobs);
    const found = noHc || empty || left || !plug || plug.m.state !== "ok" ? "" : C.noHc.foundLine(plug.m, plug.card.found(plug.m), C.app.now(), C.app.jobs);
    // the two counters count the cards below, the full pages' too: as many as stand there in red and in yellow
    const cards = (cls) => tiles.split(`class="card ${cls}"`).length - 1, needs = cards("urgent"), look = cards("warn");
    return `
      <div class="hello"><div><h1>Your list at a glance</h1><div class="muted">${empty ? "Nothing is checked yet. Check my list now reads your list; it changes nothing." : "Most urgent first. Open a card to see what it is, why it matters and what to do."}</div></div><span class="sp"></span>${empty ? "" : `<button class="btn" data-action="health-check">&#x2665; Health check</button>`}</div>
      <div class="summary" data-part="counters">
        <div class="stat"><div class="n red">${empty ? "&ndash;" : n(needs)}</div><div class="l">${needs === 1 ? "card needs" : "cards need"} you now</div></div>
        <div class="stat"><div class="n gold">${empty ? "&ndash;" : n(look)}</div><div class="l">${look === 1 ? "card" : "cards"} worth a look</div></div>
        <div class="stat"><div class="n teal">${dl && dl.state === "ok" ? n(dl.fine) : "&ndash;"}</div><div class="l">SKSE plugins fine</div></div>
        <div class="stat"><div class="n">${st && st.mods ? n(st.mods) : "&ndash;"}</div><div class="l">${st && st.paths ? `mods read, ${plural(st.paths, "file")}` : "mods read"}</div></div>
      </div>
      ${noHc && !hcOff ? `<div class="panel small row nowrap-row" role="status" data-part="nohc-line">${badge("amber", "houseCARL not installed")} <span class="grow1">The plugin check is greyed out. Crashes, saves, SKSE plugins and updates work without it. Your MCM menus' hotkeys are off too. Concord asks Nexus itself for the facts on your mods (mods with a very long file list wait for houseCARL).</span>${C.noHc.getIt()}${C.noHc.goWithout()}</div>` : ""}
      ${C.B && C.B.newerLines ? C.B.newerLines(ctx.setup, (ctx.settings || {}).internet) : ""}
      ${left}${found}
      ${C.noHc.endLine(C.app.jobs, ctx.setup, C.app.now())}
      ${((st && st.half_done) || []).map((h) => `<div class="panel small row nowrap-row" role="status" data-part="half-done">${badge("amber", "Half done")} <span class="grow1">${esc(h.text)}${h.next ? ` To put it right, run: <span class="mono">${esc(h.next)}</span>` : ""}</span></div>`).join("")}
      ${reread}${nexusLine}
      ${empty ? `<div class="row mb16"><button class="btn primary" data-action="check-all">&#x21BB; Check my list now</button><span class="muted small">Reads your list, crashes, SKSE plugins, saves and plugins. Nothing in your game or your mods is changed.</span></div>` : ""}
      <div class="cards" data-part="cards">${tiles}</div>`;
  }

  // Health check (0.2.1): one plain summary a user reads in a minute, from the cards' own models (what Home shows), the
  // logging check and the log copies. Each line: how it stands, one sentence, the next step. The CLI's `concord health`
  // says the same from the notes for the command line and AI apps.
  const strip = (h) => String(h || "").replace(/<[^>]*>/g, "").replace(/&amp;/g, "&").replace(/&[a-z#0-9]+;/gi, " ").replace(/\s+/g, " ").trim();
  const HEALTH_WORD = { needs: ["red", "Needs you"], error: ["red", "Could not read"], look: ["amber", "Worth a look"], ok: ["green", "Fine"], ref: ["grey", "Not all checked yet"],
    empty: ["grey", "Not checked yet"], gone: ["grey", "Needs a tool"] };
  async function healthLines(ctx) {
    const models = ctx.models || Object.fromEntries(await Promise.all(K.list.map(async (c) => [c.id, await c.load(ctx)])));
    const lines = K.list.map((c) => {
      const t = c.tile(models[c.id], ctx);
      return { area: c.title, level: models[c.id].level, say: strip(t.big), next: t.fix ? strip(t.fixLabel ? `${t.fixLabel}: ${t.fix}` : t.fix) : "" };
    });
    ((ctx.status && ctx.status.half_done) || []).forEach((h) => lines.push({ area: "Half done", level: "needs", say: h.text, next: h.next || "" }));
    const lg = models.crashes && models.crashes.logging;
    const worst = lg && (lg.findings || []).filter((f) => f.level !== "ok").sort((p, q) => (p.level === "needs" ? 0 : 1) - (q.level === "needs" ? 0 : 1))[0];
    // .NET Script Framework is a crash logger too, but Concord does not read its logs: then no crash here is no good news
    const unread = !worst && lg && (lg.findings || []).find((f) => f.id === "crash-logger" && f.do);
    lines.push(!lg ? { area: "Logging", level: "empty", say: "Not checked yet.", next: "" }
      : unread ? { area: "Logging", level: "look", say: `${unread.title}. ${unread.say}`, next: unread.do }
      : worst ? { area: "Logging", level: worst.level, say: `${worst.title}. ${worst.say}`, next: worst.do || "" }
      : { area: "Logging", level: "ok", say: `A crash logger is in, the logs are where Concord looks, Papyrus logging is ${lg.papyrus_logging ? "on" : "off"}.`, next: "" });
    const c = models.crashes && models.crashes.c;
    if (c && c.kept_folder) lines.push({ area: "Log copies", level: "ok", say: c.kept_sessions ? `Concord keeps the logs of the last ${plural(c.kept_sessions, "game session")}.` : "No game session kept yet: Concord copies the logs after each one.", next: "" });
    return lines.sort((p, q) => K.RANK[p.level] - K.RANK[q.level]);
  }
  function healthHeadline(lines) {
    const needs = lines.filter((l) => l.level === "needs" || l.level === "error").length, look = lines.filter((l) => l.level === "look").length;
    const unknown = lines.filter((l) => ["empty", "ref", "gone"].includes(l.level)).length;
    return (needs ? `${plural(needs, "thing needs", "things need")} you now${look ? `, ${n(look)} worth a look` : ""}.` : look ? `Nothing urgent; ${plural(look, "thing is", "things are")} worth a look.` : unknown ? "Nothing found in what was checked." : "All good.")
      + (unknown ? ` ${plural(unknown, "part is", "parts are")} not checked yet.` : "");
  }
  async function healthModal(ctx) {
    const lines = await healthLines(ctx);
    return `<h2 id="modal-title">Health check</h2><p data-part="health-headline"><b>${esc(healthHeadline(lines))}</b></p>
      <ul class="health" data-part="health-lines">${lines.map((l) => `<li data-area="${esc(l.area)}" data-level="${esc(l.level)}">${badge(...(HEALTH_WORD[l.level] || HEALTH_WORD.ok))} <b>${esc(l.area)}</b>: ${esc(l.say)}${l.next ? `<br><span class="small">Next: ${esc(l.next)}</span>` : ""}</li>`).join("")}</ul>
      <p class="small muted">From what Concord last checked. Check again reads your list and logs again; it changes nothing.</p>
      <div class="row end"><span class="copied small" role="status"></span><button class="btn ghost" data-action="copy-health">&#x2398; Copy as text</button><button class="btn ghost" data-action="check-all">&#x21BB; Check again</button><button class="btn primary" data-safe data-action="close-modal">Close</button></div>
      ${C.util.cmd("health")}`;
  }
  async function healthText(ctx) {
    const lines = await healthLines(ctx);
    return C.util.share.anonymize([`Health check: ${healthHeadline(lines)}`].concat(lines.map((l) => `- ${(HEALTH_WORD[l.level] || HEALTH_WORD.ok)[1]}, ${l.area}: ${l.say}${l.next ? ` Next: ${l.next}` : ""}`)).join("\n"));
  }
  C.health = { lines: healthLines, headline: healthHeadline, modal: healthModal, text: healthText };

  C.routes = C.routes || {};
  C.routes.home = home;
})(window.Concord);
