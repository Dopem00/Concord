// Put lost land back: the ground of a cell comes whole from the mod loaded last. Where that one only carries an old copy, the
// ground of an earlier mod is lost; `land look` finds these cells and what a patch would put back, and keeps it in
// state\land-back.json, which this page draws. Two mods that both changed the ground on purpose: `land pick` keeps the answer,
// asked here once for all cells with the same mods. `land look --yes` writes the patch, `xfix undo` takes it out.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, $ } = C.util;
  const FILE = "state\\land-back.json", TITLE = "Put lost land back", SHOWN = 15, STEP = 40, LONG = 6000;
  const plural = (k, one, many) => `${n(k)} ${k === 1 ? one : many}`, cells = (k) => plural(k, "place", "places");
  const words = (l) => l.length > 1 ? `${l.slice(0, -1).join(", ")} and ${l[l.length - 1]}` : l[0] || "";
  const owner = (m) => m === "the game" ? "the game's own ground" : `the ground of ${m}`;

  let D = null, status = null, error = "", busy = false;
  const ui = { open: new Set(), more: {} };   // what is unfolded, kept while the page is drawn again

  // ---------- the questions, together where the same mods are in it
  const open = (c) => c.state === "ask" || c.pick != null;
  const usedIn = (c) => [...new Set(c.parts.map((p) => p.now))];
  // a mod with two plugins can have two grounds in one place; then its name is no answer and the player chooses place by place
  const twice = (c, mod) => c.options.filter((o) => o.id !== "keep" && o.mods.includes(mod)).length > 1 || c.parts.some((p) => p.now === mod && p.lost.includes(mod));
  const optionOf = (c, mod) => twice(c, mod) ? null : c.options.find((o) => o.id !== "keep" && o.mods.includes(mod));
  // can this mod be the answer in this cell: its ground fits there, or it is the one used now
  const canUse = (c, mod) => { const o = optionOf(c, mod); return o ? o.fits !== "no" : !twice(c, mod) && usedIn(c).includes(mod); };
  function groups(list) {
    const found = new Map();
    for (const c of list.filter(open)) {
      const mods = [...new Set([...c.options.flatMap((o) => o.mods), ...usedIn(c)])].sort((a, b) => a.toLowerCase() < b.toLowerCase() ? -1 : 1), key = mods.join("|");
      if (!found.has(key)) found.set(key, { key, mods, cells: [] });
      found.get(key).cells.push(c);
    }
    return [...found.values()].map((g) => ({ ...g, waiting: g.cells.filter((c) => c.pick == null).length }))
      .sort((a, b) => (b.waiting > 0) - (a.waiting > 0) || b.cells.length - a.cells.length || (a.key < b.key ? -1 : 1));
  }
  // a command has room for so many cells; a big answer goes in several
  function lots(ids) {
    const out = [[]];
    let long = 0;
    for (const id of ids) {
      if (long + id.length + 1 > LONG) { out.push([]); long = 0; }
      out[out.length - 1].push(id);
      long += id.length + 1;
    }
    return out.filter((l) => l.length);
  }

  const placeName = (c) => /^cell /.test(c.name) || !c.name ? `${c.world} ${c.x}, ${c.y}` : `${c.name} (${c.world} ${c.x}, ${c.y})`;
  const placeLink = (c) => `<a href="#card/place/${encodeURIComponent(`${c.x},${c.y}`)}/${encodeURIComponent(c.world)}">${esc(placeName(c))}</a>`;
  const act = (what, attrs, kind, text, more) => `<button class="btn ${kind}" data-lb="${what}" ${attrs}${more || ""}>${text}</button>`;
  const off = () => busy ? " disabled" : "";
  const fold = (id, head, body) => `<details class="small" data-lb-fold="${esc(id)}"${ui.open.has(id) ? " open" : ""}><summary>${head}</summary>${body}</details>`;
  // a long list grows by the button under it
  function some(id, list, draw, tag) {
    const k = ui.more[id] || SHOWN, rows = list.slice(0, k).map(draw).join("");
    return `${tag ? `<${tag}>${rows}</${tag}>` : rows}${list.length > k ? `<div class="row" data-fs="m-8px-0">${act("more", `data-id="${esc(id)}" data-to="${k + STEP}"`, "ghost", `Show ${n(Math.min(STEP, list.length - k))} more of ${n(list.length - k)}`)}</div>` : ""}`;
  }

  function cellHtml(c) {
    const said = c.pick != null && c.options.find((o) => o.id === c.pick);
    return `<div class="panel" data-lb-cell="${esc(c.id)}"><b>${placeLink(c)}</b>${said ? ` ${c.state === "left" ? badge("amber", "Answered, but it cannot be put back now") : badge("green", "Answered")}` : c.changed ? ` ${badge("amber", "Changed since you chose")}` : ""}
      ${c.why ? `<p>${esc(c.why)}</p>` : ""}<ul>${c.parts.map((p) => `<li>${esc(p.say)}</li>`).join("")}</ul>
      ${c.options.map((o) => `<p>${act("one", `data-cell="${esc(c.id)}" data-pick="${esc(o.id)}" aria-pressed="${o.id === c.pick}"`, "ghost", o.id === c.pick ? "&#x2713; Chosen" : "Choose", busy || o.fits === "no" ? " disabled" : "")} ${esc(o.say)}</p>`).join("")}
      ${said ? act("one", `data-cell="${esc(c.id)}" data-pick=""`, "ghost", "Take the answer back", off()) : ""}</div>`;
  }

  function groupHtml(g) {
    const todo = g.cells.filter((c) => c.pick == null), done = g.cells.length - todo.length, now = new Map(), all = todo.length === 1 ? "this place" : `all ${n(todo.length)} places`;
    for (const c of todo) for (const m of usedIn(c)) now.set(m, (now.get(m) || 0) + 1);
    const used = [...now].sort((a, b) => b[1] - a[1]);
    const button = (m) => {
      const can = todo.filter((c) => canUse(c, m)), shut = todo.some((c) => optionOf(c, m) && !canUse(c, m)), two = todo.some((c) => twice(c, m)) ? ` ${esc(m)} has more than one ground${todo.length === 1 ? "" : " in some places"}: choose place by place below.` : "";
      if (!can.length) return shut || two ? `<p>${shut ? `${esc(m)}: its edges would not meet the ground next to it, so it cannot be used here now.` : ""}${two}</p>` : "";
      return `<p>${act("group", `data-group="${esc(g.key)}" data-mod="${esc(m)}"`, "ghost", `Use ${esc(owner(m))}`, off())} in ${can.length === todo.length ? all : `${n(can.length)} of ${cells(todo.length)}`}.${shut ? " In others its edges would not meet the ground next to it." : ""}${two}</p>`;
    };
    return `<div class="panel" data-lb-group="${esc(g.key)}"><div class="row"><b>${esc(words(g.mods))}</b>${todo.length ? badge("amber", cells(todo.length)) : badge("green", `${cells(done)} answered`)}</div>
      ${todo.length ? `<p class="small">Used now: ${esc(words(used.map(([m, k]) => used.length > 1 ? `${owner(m)} (${n(k)})` : owner(m))))}.${done ? ` ${n(done)} more ${done === 1 ? "is" : "are"} answered.` : ""}</p>
        <div class="small">${g.mods.map(button).join("")}<p>${act("group", `data-group="${esc(g.key)}"`, "ghost", "Leave it as it is now", off())} in ${all}.</p></div>` : ""}
      ${done ? `<p class="small">${act("clear", `data-group="${esc(g.key)}"`, "ghost", done === 1 ? "Take the answer back" : `Take ${n(done)} answers back`, off())}</p>` : ""}
      ${fold("g:" + g.key, g.cells.length === 1 ? "Show the place" : `Choose place by place (${n(g.cells.length)})`, some("g:" + g.key, g.cells, cellHtml))}</div>`;
  }

  // ---------- the patch
  const stale = () => !!D && /^your choices changed/.test((D.patch && D.patch.refusal) || "");
  // the patch was written, undone or taken out since the look: what the look says about it no longer holds
  const moved = () => !!D && !!status && (D.replaces || null) !== (status.patch ? status.patch.id : null);
  const RERUN = /^Put the patch before (.+?) in MO2, then run (.+?) again\./;
  // the writer's own note on bytes it copied is for the command line, not for the player
  const notesOf = (l) => (l || []).filter((t) => !/^copied as they are/.test(t));
  function turnOn(mod, plugin, notes) {
    const above = notesOf(notes).map((t) => RERUN.exec(t)).filter(Boolean), runs = [...new Set(above.map((m) => m[2]))];
    return `<ol class="small"><li>${F.MO2_SHOW}.</li><li>In the list of mods on the left, tick <b>${esc(mod)}</b>. Keep it at the very bottom.</li>
      <li>In the list on the right, on the tab Plugins, check that <b>${esc(plugin)}</b> has a tick too. Its place is at the bottom, but above ${above.length ? esc(words(above.map((m) => m[1]))) : "DynDOLOD.esp and Occlusion.esp if you have them"}. If it stands somewhere else, drag it there with the mouse.</li>
      ${runs.length ? `<li>Then run ${esc(words(runs))} again. What ${runs.length === 1 ? "it" : "each of them"} made before still holds the old ground.</li>` : ""}
      ${notesOf(notes).filter((t) => /far view|holds a copy of (the ground|its cells)/.test(t)).map((t) => `<li>${esc(t)}</li>`).join("")}</ol>`;
  }

  // true until somebody has: take it out then
  const WALK = "Concord compared the ground by its numbers. When this Concord was made, nobody had walked over these places in the game yet. After you turn the patch on, visit one or two of them. If something looks wrong, undo the patch here.";

  function patchHtml() {
    const p = status && status.patch, w = D && D.patch, run = (status && status.running) || [], can = w && !w.refusal && !moved() && !D.done && (w.records > 0 || D.remove);
    const wait = busy || run.length ? " disabled" : "";
    const gone = (p && p.missing) || [];
    return `${gone.length ? `<div class="panel fixfirst" role="alert" data-lb-missing><b>${p.on ? "The game will not start like this" : "Do not turn your patch on now"}</b><p class="small">Your patch needs ${esc(words(gone))}. ${gone.length > 1 ? "These plugins are" : "That plugin is"} not active any more. If you removed the mod for good, look again and then write the patch again, or undo it. If not, turn the mod on again in Mod Organizer 2.</p>${act("look", "", "primary", "Look again", off())}</div>` : ""}
      ${p ? `<div class="panel" data-lb-patch><div class="row"><b>Your patch</b>${p.on ? badge("green", "Turned on") : badge("amber", "Not turned on in MO2 yet")}<span class="small">The ground of ${cells(p.records)}.${p.on ? " Did you update or remove a mod? Then look again, and write the patch again if Concord offers it." : " The game uses it only after you turn it on."}</span><span class="sp"></span>${act("undo", `data-id="${esc(p.id)}" data-plugin="${esc(p.plugin)}"`, "ghost", "Undo&hellip;", wait)}</div>
        ${p.on ? notesOf(w && w.notes).filter((t) => /holds a copy of its cells/.test(t)).map((t) => `<p class="small">${esc(t)}</p>`).join("") : ""}
        ${p.on || gone.length ? "" : fold("how", "How to turn it on", turnOn(p.mod, p.plugin, (w && w.notes) || []))}</div>` : ""}
      ${run.length ? `<div class="panel fixfirst" role="status"><b>${esc(words(run))} ${run.length > 1 ? "are" : "is"} open</b><p class="small">You can look and choose. Concord writes the patch, or takes it out, only while Mod Organizer 2 and the game are closed.</p></div>` : ""}
      ${stale() ? `<div class="panel fixfirst" role="status"><b>Your choices are kept</b><p class="small">Choose for more places if you like. Then press &#8220;Look again&#8221;. Concord checks that the edges of the ground still meet, and shows the new patch.</p>${act("look", "", "primary", "Look again", off())}</div>` : ""}
      ${moved() && !stale() ? `<div class="panel fixfirst" role="status"><b>Your patch changed since the last look</b><p class="small">Look again, so that Concord can show what the patch would hold now.</p>${act("look", "", "primary", "Look again", off())}</div>` : ""}
      ${can ? `<div class="panel" data-lb-write><b>${D.remove ? "Your patch would be empty now" : D.replaces ? "The patch can be made again" : "A patch is ready"}</b><p class="small">${D.remove ? `There is no ground to put back now, going by your list and your choices.${D.ask ? " Choose for the places below first, or take" : " You can take"} the patch out of your mods.`
        : `It puts the ground back in ${cells(w.records)}. Your mods are not changed, and you can undo it.${D.ask ? " You can write it now and choose for the other places later." : ""}`}</p>${D.remove ? "" : `<p class="small">${WALK}</p>`}${act("write", "", "primary", D.remove ? "Take the patch out&hellip;" : "Write the patch&hellip;", wait)}</div>`
        : moved() ? "" : D && D.done ? `<p class="small">Your patch holds all this already.</p>` : w && w.refusal && !stale() ? `<p class="small">No patch can be written now: ${esc(String(w.refusal).replace(/\.$/, ""))}.</p>` : ""}`;
  }

  function cellsHtml() {
    const ask = groups(D.cells), back = D.cells.filter((c) => c.state === "back" && c.pick == null), left = D.cells.filter((c) => c.state === "left"), shut = left.filter((c) => c.pick != null && c.pick !== "keep").length, waiting = ask.reduce((k, g) => k + g.waiting, 0);
    const line = (c) => `<li>${placeLink(c)}: ${esc(c.say)}<div class="muted">${c.parts.map((p) => esc(p.say)).join(" ")}</div></li>`, most = ui.more.mods || STEP;
    return `${ask.length ? `<h2>Your choice</h2><p class="small">${waiting ? `In ${cells(waiting)} Concord cannot know which ground you want. The game can use only one. Under &#8220;Choose place by place&#8221; each place says why it is asked. What only one mod changed comes back with each of the answers, except the one that leaves the ground as it is. <b>Not sure? Leave it.</b> A place you do not answer will not be in the patch you write. The game shows the ground there that your mods give it without the patch.` : "You answered all of them."}${shut ? ` In ${cells(shut)} the ground you chose cannot be put back now. Look under &#8220;Left out&#8221;.` : ""}</p>
        ${some("groups", ask, groupHtml)}` : ""}
      ${back.length ? `<div class="panel"><h3>Comes back without a question: ${cells(back.length)}</h3><p class="small">Here the mod loaded last only holds an old copy of the ground. It changed nothing there itself.</p>
        ${fold("back", "Show them", some("back", back, line, "ul"))}</div>` : ""}
      ${left.length ? `<div class="panel"><h3>Left out: ${cells(left.length)}</h3><p class="small">Concord does not put these back.</p>${fold("left", "Show why", some("left", left, (c) => `<li>${placeLink(c)}: ${esc(c.why || c.say)}</li>`, "ul"))}</div>` : ""}
      ${D.mods.length ? `<div class="panel"><h3>The mods in it</h3>${fold("mods", `Show ${plural(D.mods.length, "mod", "mods")}`, `<table><thead><tr><th>Mod</th><th>Its ground is lost</th><th>Comes back</th><th>Needs your choice</th><th>Left out</th><th>It hides another's</th></tr></thead>
        <tbody>${D.mods.slice(0, most).map((m) => `<tr><td>${esc(m.mod)}</td>${[m.lost, m.back, m.ask, m.left, m.takes].map((k) => `<td>${n(k)}</td>`).join("")}</tr>`).join("")}</tbody></table>${D.mods.length > most ? act("more", `data-id="mods" data-to="${D.mods.length}"`, "ghost", "Show all") : ""}`)}</div>` : ""}
      ${D.not_checked.length ? `<div class="panel"><h3>Not checked</h3><p class="small">Concord could not read these plugins, so their ground is missing here.</p><ul class="small">${D.not_checked.map((t) => `<li>${esc(t)}</li>`).join("")}</ul></div>` : ""}`;
  }

  const day = (t) => { const d = new Date(t); return isNaN(d) ? "" : d.toLocaleString("en-GB", { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" }); };
  const inner = () => `${D ? `<div class="panel" role="status"><h3>${esc(D.say)}</h3><p class="small muted">Looked at ${n(D.looked)} places outdoors${D.when ? `, ${esc(day(D.when))}` : ""}. ${stale() ? "Look again for the numbers with your last choices." : "Your list may have changed since."} A place here is one square of the map, 58 m wide.</p>${stale() || moved() ? "" : act("look", "", "ghost", "Look again", off())}</div>`
      : `${error ? `<div class="err" role="alert"><h3>&#x2716; The last look could not be read</h3><p class="small">${esc(error)}</p></div>` : ""}<div class="panel" role="status"><h3>${error ? "Look again" : "Not looked yet"}</h3><p class="small">Concord reads all your plugins. That can take a few minutes with a big list. Nothing is changed.</p>${act("look", "", "primary", "Look for lost land", off())}</div>`}
    ${patchHtml()}${D ? cellsHtml() : ""}
    <p class="small muted" data-fs="mt-8px">Not looked at: places inside houses and caves (they have no ground of this kind), grass, distant land (LOD), and the paths people walk on. Where two places meet, Concord compares the height of the ground, not its colours and textures.</p>`;

  async function load(ctx) {
    error = "";
    let d = null;
    try { d = await ctx.adapter.read(FILE); }   // null: not looked yet
    catch (e) { error = (e && e.message) || "The file could not be read."; }
    D = d && Array.isArray(d.cells) ? { mods: [], not_checked: [], patch: {}, ...d } : null;
  }

  async function page(ctx) {
    await load(ctx);
    return F.detail({ title: TITLE,
      what: "<p>Places where a mod changed the ground (its shape, colour or textures), but you do not see it in the game. Concord can put that ground back with one small patch.</p>",
      why: "<p>The game takes the ground of a place whole, from the mod loaded last. Many mods carry an old copy of the ground that they never changed. That copy hides the work of another mod: a road is gone, a house floats, or the ground has a step.</p>",
      todo: "<p>Look for lost land, choose where Concord asks, then write the patch and turn it on in Mod Organizer 2. To see all mods at one place, open <a href=\"#card/place\">What changed this place</a>.</p>",
      body: `<div id="lb">${inner()}</div>` });
  }

  function bind(root, ctx) {
    const box = $("#lb", root), main = $("#main");
    if (!box) return null;
    const live = () => box.isConnected !== false;
    const draw = () => { if (!live()) return; const at = main && main.scrollTop; box.innerHTML = inner(); if (main) main.scrollTop = at; };
    async function see() {
      const r = await ctx.adapter.call(["land", "status", "--json"]).catch(() => null), s = r && r.exit_code === 0 ? F.lastJson(r.stdout) : null;
      if (s && JSON.stringify(s) !== JSON.stringify(status)) { status = s; draw(); }
    }

    // one at a time; the page reads again what is on the disk when it ends. What the work gives back runs after that
    async function alone(work) {
      if (busy) return;
      busy = true; draw();
      let then = null;
      try { then = await work(); }
      catch (e) { F.toast(`&#x2716; ${esc((e && e.message) || e)}`); }
      finally { busy = false; await load(ctx); await see(); draw(); }
      if (typeof then === "function") await then();
    }
    const buttons = (no, yes) => `<div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${no}</button>${yes ? `<button class="btn primary" data-close="ok">${yes}</button>` : ""}</div>`;
    const failed = (j, text) => F.toast(`&#x2716; ${F.lineHtml((j && j.error && j.error.first_line) || text)}`);

    const look = () => alone(async () => {
      const id = await F.runRead(ctx, TITLE, ["land", "look"], { id: "land-look", say: "Concord reads your plugins. The page fills in when it is done." });
      if (!id) return;
      const j = await F.ended(ctx, id);
      if (j.state !== "done") failed(j, "Concord could not look for lost land.");
    });

    // one answer for many cells; the rest of a big one is not sent when a part is refused
    const pick = (ids, how, label) => alone(async () => {
      for (const lot of lots(ids)) {
        const j = await F.write(ctx, "Lost land: your choice", ["land", "pick", "--cell", lot.join(";"), ...how, "--json"], { id: "land-pick", label });
        if (!j || j.state !== "done") { if (j) failed(j, "Your choice was not saved."); return; }
      }
    });

    const write = () => alone(async () => {
      const p = D.patch, remove = D.remove, title = remove ? "Take the patch out" : "Write the patch", on = !!(status && status.patch && status.patch.on);
      const ok = await ctx.openModal(`<h2 id="modal-title">${title}?</h2>
        ${remove ? `<p>The patch would be empty now, so <b>${esc(p.mod_name)}</b> goes out of your mods, into Concord's backups. Nothing is deleted.</p>`
          : `<p>Concord ${D.replaces ? "makes its patch again" : "writes one small patch"} with the ground of <b>${cells(p.records)}</b>. It is a mod of its own: <b>${esc(p.mod_name)}</b>. Your mods are not changed.${on ? "" : " It stays switched off until you turn it on."}</p>
          <ul class="small">${notesOf(p.notes).map((t) => `<li>${esc(t)}</li>`).join("")}</ul>`}
        <p class="small muted">Mod Organizer 2 and the game must be closed. Concord reads your plugins once more first. If your list changed since the last look, it writes nothing and asks you to look again.</p>
        ${buttons("Cancel", title)}`);
      if (ok !== "ok") return null;
      const j = await F.write(ctx, title, ["land", "look", "--yes", "--json"], { id: "land-look", label: title }), r = (j && F.lastJson(j.stdout)) || {}, s = r.session;
      if (!j) return null;
      if (j.state !== "done" || !s) return () => F.result(ctx, title, j, { lines: r.applied ? ["The patch is out of your mods. Concord keeps a copy in its backups."] : undefined, next: r.applied ? `${F.MO2_SHOW}: the patch is gone from its lists.` : "" });
      return async () => {
        const said = await ctx.openModal(`<h2 id="modal-title">&#x2714; Your patch is written</h2><p>It holds the ground of ${cells(s.records)}. ${WALK}</p>
          ${on ? "<p>It is turned on already, so the game uses it at the next start.</p>" : `<p><b>Now turn it on.</b> Until then nothing changes in the game.</p>${turnOn(String(s.mod_dir || "").split(/[\\/]/).pop(), s.plugin, r.notes)}`}
          <p class="small"><a href="#history/entry/${encodeURIComponent(s.ledger_id || "")}" data-close="history" data-ledger-link="${esc(s.ledger_id || "")}">Written down in History</a></p>
          <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn" data-close="undo">Undo</button><button class="btn primary" id="no" data-close>Close</button></div>`, null, true);
        if (said === "undo") await undo(s.id, s.plugin);
      };
    });

    // every write of the patch: the ground is as it was before the first one
    const undo = (id, plugin) => alone(async () => {
      const args = ["xfix", "undo", id, "--all"], r = await ctx.adapter.call(args).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" })), can = r.exit_code === 0;
      const ok = await ctx.openModal(`<h2 id="modal-title">Undo your patch?</h2>
        ${can ? "<p>The patch goes out of your mods, into Concord's backups. The game then uses the ground as before. Your choices stay, and you can write the patch again on this page.</p>" : `<div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(r) || "Concord cannot undo this patch.")}</p></div>`}
        <p class="small muted">Nothing is deleted. Mod Organizer 2 and the game must be closed.</p>${buttons(can ? "Cancel" : "Close", can ? "Undo it" : "")}`);
      if (ok !== "ok" || !can) return null;
      const j = await F.write(ctx, `Undo ${plugin}`, args.concat("--apply"), { id: "xfix" });
      return () => F.result(ctx, `Undo ${plugin}`, j, { next: `${F.MO2_SHOW}: it shows the mods as they are now.`, undo: "press &#8220;Look again&#8221; on this page, then write the patch." });
    });

    box.addEventListener("toggle", (e) => {
      const id = e.target.dataset && e.target.dataset.lbFold;
      if (id) ui.open[e.target.open ? "add" : "delete"](id);
    }, true);
    box.addEventListener("click", (e) => {
      const b = e.target.closest("[data-lb]");
      if (!b || b.disabled) return;
      const d = b.dataset, g = d.group != null && groups(D.cells).find((x) => x.key === d.group);
      if (d.lb === "more") { ui.more[d.id] = Number(d.to); draw(); }
      else if (d.lb === "look") look();
      else if (d.lb === "write") write();
      else if (d.lb === "undo") undo(d.id, d.plugin);
      else if (d.lb === "clear" && g) pick(g.cells.filter((c) => c.pick != null).map((c) => c.id), ["--clear"], "Take answers back");
      else if (d.lb === "group" && g) {
        const ids = g.cells.filter((c) => c.pick == null && (d.mod == null || canUse(c, d.mod))).map((c) => c.id);
        pick(ids, d.mod == null ? ["--keep"] : ["--mod", d.mod, "--use"], d.mod == null ? "Leave the ground as it is" : `Use ${owner(d.mod)}`);
      } else if (d.lb === "one") {
        const c = D.cells.find((x) => x.id === d.cell), o = c && c.options.find((x) => x.id === d.pick);
        if (c && !d.pick) pick([c.id], ["--clear"], "Take an answer back");
        else if (o) pick([c.id], o.id === "keep" ? ["--keep"] : ["--mod", o.id, "--use"], `Your choice at ${placeName(c)}`);
      }
    });
    see();
    // a look started from somewhere else
    return C.util.onJob(ctx, (d) => { const j = d && d.job; if (!busy && j && j.state !== "running" && live() && (j.steps || []).some((s) => s.id === "land-look")) load(ctx).then(draw); });
  }

  F.pages.push({ route: /^card\/landback(\/|$)/, render: page, bind });
  F.landback = { groups, lots, canUse };
})(window.Concord);
