// What changed this place: one place of the game and every mod that changes it, by kind (land, objects, navmesh, light and
// weather). Asks `place WORDS --json`, or `place --crash|--save --json` for the newest crash log or save; with nothing asked it
// shows the last answer (state\place.json). Nothing here judges a mod: Concord compares the versions, the page arranges them.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, $ } = C.util;
  const FILE = "state\\place.json", ROUTE = "#card/place/", CRASH = "newest crash log", SAVE = "newest save", SHOWN = 15;

  // the words after card/place/: what was asked, and the world for grid numbers
  function asked(parts) {
    const ask = decodeURIComponent(parts[2] || "").trim(), world = decodeURIComponent(parts[3] || "").trim();
    return { ask, world, newest: ask === CRASH || ask === SAVE };
  }
  const argsOf = (q) => ["place", ...(q.ask === CRASH ? ["--crash"] : q.ask === SAVE ? ["--save"] : [q.ask]), ...(q.world && !q.newest ? ["--world", q.world] : []), "--json"];
  const link = (ask, world) => ROUTE + encodeURIComponent(ask) + (world ? "/" + encodeURIComponent(world) : "");

  // an answer without its time: two that say the same are the same
  const words = (r) => JSON.stringify({ ...F.lastJson(r.stdout), made: 0, seconds: 0, read_again: 0 });

  // an answer, or { error }: "found nothing" is a full answer too, whatever the exit code
  async function ask(ctx, q) {
    if (!q.ask) return ctx.adapter.read(FILE).catch(() => null);
    // a kept answer comes at once; the fresh one behind it is drawn when it says something else
    let old = null;
    const at = location.hash, r = await F.cachedCall(ctx.adapter, argsOf(q), (fresh) => { if (location.hash === at && words(fresh) !== old && ctx.rerender) ctx.rerender(); }), d = F.lastJson(r.stdout);
    old = words(r);
    return d && d.say !== undefined ? d : { error: String(r.stderr || r.stdout || "").trim().split(/\r?\n/)[0].replace(/^error: /, "") };
  }

  const RESULT = { used: ["green", "In the game"], lost: ["red", "Lost"], partly: ["amber", "Partly lost"], hides: ["amber", "Hides another mod"], same: ["grey", "Changes nothing"] };
  const nameOf = (r) => r.mod || r.plugin;
  // what a player looks for first: what is lost, then what hides something, then what is used, copies last
  const ORDER = ["lost", "partly", "hides", "used", "same"];
  const sorted = (rows) => rows.map((r, k) => [r, k]).sort((a, b) => ORDER.indexOf(a[0].result) - ORDER.indexOf(b[0].result) || a[1] - b[1]).map((x) => x[0]);

  // ---- when each change came into this list. The words are PlaceDates.cs's; tests/place_dates.json holds both to the same ones
  const MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"], NAMED = 5;
  const BLIND = "This cannot see changed game settings, what happened inside your save, or scripts that name no place.";
  const midnight = (t, days) => new Date(t.getFullYear(), t.getMonth(), t.getDate() + (days || 0));
  function day(t, now) {
    const at = midnight(t).getTime();
    return at === midnight(now).getTime() ? "today" : at === midnight(now, -1).getTime() ? "yesterday" : `${t.getDate()} ${MONTHS[t.getMonth()]}${t.getFullYear() === now.getFullYear() ? "" : " " + t.getFullYear()}`;
  }
  const clock = (t) => `${String(t.getHours()).padStart(2, "0")}:${String(t.getMinutes()).padStart(2, "0")}`;
  const time = (t, now) => `${day(t, now)} ${clock(t)}`;
  const when = (c) => new Date(c.when), low = (c) => new Date(c.after || c.when);
  const DID = { installed: "installed", again: "installed again", replaced: "its plugin was replaced", edited: "its plugin was edited", on: "turned on", added: "added to the list",
    plugin_on: "its plugin was ticked", overwrite: "put in the Overwrite folder" };
  function sayDate(c, now) {
    const did = c.whole && (c.what === "installed" || c.what === "again") ? "came with most of the list" : c.what === "updated" ? `updated from ${c.from} to ${c.to},`
      : c.what === "back" ? `went back from ${c.from} to ${c.to},` : c.what === "moved" ? `moved ${c.beside}` : DID[c.what] || c.what;
    return `${did} ${c.day ? day(low(c), now) : c.after ? `between ${time(low(c), now)} and ${time(when(c), now)}` : time(when(c), now)}`;
  }
  const newest = (rows) => rows.reduce((m, r) => Math.max(m, ...(r.dates || []).map((c) => when(c).getTime())), 0);
  const byDate = (rows) => sorted(rows).map((r, k) => [r, k, newest([r])]).sort((a, b) => b[2] - a[2] || a[1] - b[1]).map((x) => x[0]);
  const mods = (k) => k === 1 ? "1 mod" : `${k} mods`;
  const names = (l) => l.length > NAMED ? `${l.slice(0, NAMED).join(", ")} and ${l.length - NAMED} more` : l.length > 1 ? `${l.slice(0, -1).join(", ")} and ${l[l.length - 1]}` : l[0] || "";

  // the time a choice means and how a sentence names it: "all", "yesterday", "played" or a date
  function fromOf(choice, d, now) {
    if (choice === "yesterday") return { from: midnight(now, -1), name: "yesterday" };
    if (choice === "played" && d.last_played) { const t = new Date(d.last_played.when); return { from: t, name: `you last played (${time(t, now)}, ${d.last_played.what})` }; }
    const m = /^(\d{4})-(\d\d)-(\d\d)$/.exec(choice || "");
    if (m) { const t = new Date(+m[1], +m[2] - 1, +m[3]); return { from: t, name: day(t, now) }; }
    return { from: null, name: "" };
  }
  // a day as a player types it: "24 Dec", "24 Dec 2026", "2026-12-24" or "24.12.2026", as YYYY-MM-DD; "" when it is none of
  // these (11/12 is a day in December for one and in November for another). Without a year it is the last such day
  function dayOf(text, now) {
    const t = String(text || "").trim().toLowerCase(), word = (w) => MONTHS.findIndex((m) => w.length > 2 && w.startsWith(m.toLowerCase())) + 1;
    let m, at;
    if ((m = /^(\d{4})-(\d\d?)-(\d\d?)$/.exec(t))) at = [+m[1], +m[2], +m[3]];
    else if ((m = /^(\d\d?)\.\s*(\d\d?)\.\s*(\d{4})$/.exec(t))) at = [+m[3], +m[2], +m[1]];
    else if ((m = /^(\d\d?)\.?\s+([a-z]+)\.?(?:,?\s+(\d{4}))?$/.exec(t))) at = [+m[3] || 0, word(m[2]), +m[1]];
    else if ((m = /^([a-z]+)\.?\s+(\d\d?)(?:,?\s+(\d{4}))?$/.exec(t))) at = [+m[3] || 0, word(m[1]), +m[2]];
    if (!at) return "";
    if (!at[0]) at[0] = now.getFullYear() - (new Date(now.getFullYear(), at[1] - 1, at[2]) > now ? 1 : 0);
    const d = new Date(at[0], at[1] - 1, at[2]), two = (x) => String(x).padStart(2, "0");
    return d.getFullYear() === at[0] && d.getMonth() === at[1] - 1 && d.getDate() === at[2] ? `${at[0]}-${two(at[1])}-${two(at[2])}` : "";
  }
  function sinceOf(d, choice, now) {
    const { from, name } = fromOf(choice, d, now), found = new Map();
    for (const r of (d.kinds || []).flatMap((k) => k.rows || [])) if (r.result !== "same") {
      const key = nameOf(r).toLowerCase(), m = found.get(key) || { name: nameOf(r), dates: [] };
      m.dates.push(...(r.dates || [])); found.set(key, m);
    }
    const all = [...found.values()].map((m) => ({ ...m, at: newest([m]) })).sort((a, b) => b.at - a.at), unknown = all.filter((m) => !m.dates.length).length;
    const sure = (m) => m.dates.some((c) => !c.whole && low(c) >= from), may = (m) => m.dates.some((c) => when(c) >= from);
    const changed = from ? all.filter(sure).map((m) => m.name) : [], maybe = from ? all.filter((m) => !sure(m) && may(m)).map((m) => m.name) : [];
    const before = all.flatMap((m) => m.dates.filter((c) => !from || when(c) < from).map((c) => ({ name: m.name, c }))).sort((a, b) => when(b.c) - when(a.c))[0];
    const last = before && `${before.name}, ${sayDate(before.c, now)}.`;
    const gone = from ? (d.gone || []).filter((g) => when(g) >= from).map((g) => g.name) : [];
    let say = !all.length ? "No mod changes this place now." : !from ? (last ? `Newest change: ${last}` : "No change here has a known date.")
      : changed.length ? `Since ${name} ${mods(changed.length)} changed this place: ${names(changed)}.${maybe.length ? ` ${maybe.length} more may have: ${names(maybe)}.` : ""}`
      : maybe.length ? `Since ${name} no mod changed this place for sure, but ${maybe.length} may have: ${names(maybe)}.`
      : `No mod ${gone.length ? "that is on now " : ""}changed this place since ${name}. ${last ? `The last change before that: ${last}` : "No change before that has a known date."}`;
    if (unknown) say += ` ${mods(unknown)} here ${unknown === 1 ? "has" : "have"} no known date.`;
    const notes = [];
    if (gone.length) notes.push(`Turned off or removed since then: ${names(gone)}. Nobody can tell from here if ${gone.length === 1 ? "it" : "they"} changed this place.`);
    if (from && d.lists_from && from < new Date(d.lists_from)) notes.push(`Concord knows which mods were on, and their order, only since ${time(new Date(d.lists_from), now)}. A mod turned on, off or moved before that is not seen here.`);
    return { from, say, changed, maybe, no_date: unknown, notes: [...notes, BLIND] };
  }

  let choice = "all";   // what "show changes since" stands on, for every place until the window closes
  function whenHtml(r, s, now) {
    const dates = r.dates || [], more = dates.slice(1);
    if (!dates.length) return `<span class="muted">Date not known${r.no_date ? `<div class="small">${esc(r.no_date)}</div>` : ""}</span>`;
    const unsure = s.from && !dates.some((c) => !c.whole && low(c) >= s.from);
    return `${esc(sayDate(dates[0], now))}${unsure ? `<div class="small muted">may be from before that time</div>` : ""}${more.length ? `<details class="small muted"><summary>Earlier</summary><ul>${more.map((c) => `<li>${esc(sayDate(c, now))}</li>`).join("")}</ul></details>` : ""}`;
  }
  function sinceHtml(d, s) {
    const button = (value, text) => `<button class="btn ghost" data-place-since="${value}" aria-pressed="${choice === value}">${choice === value ? "&#x2713; " : ""}${text}</button>`;
    const date = /^\d/.test(choice) ? day(fromOf(choice, d, new Date()).from, new Date(0)) : "";
    return `<div class="panel" role="status" data-place-dates><h3>${esc(s.say)}</h3>
      <div class="row" data-fs="m-8px-0"><span class="small muted">Show changes since</span>${button("all", "All")}${button("yesterday", "Yesterday")}${d.last_played ? button("played", "I last played") : ""}
        <label for="placesince" class="small muted">${date ? "&#x2713; " : ""}a date</label><input id="placesince" type="text" maxlength="20" size="12" autocomplete="off" value="${esc(date)}" placeholder="24 Dec 2026"></div>
      ${d.last_played ? "" : `<p class="small muted">No save and no game log was found, so Concord cannot say when you last played.</p>`}
      ${[...s.notes, ...(d.date_notes || [])].map((t) => `<p class="small muted">${esc(t)}</p>`).join("")}</div>`;
  }

  const item = (i) => `<li>${esc(i.name)}${i.id ? ` <span class="mono muted">${esc(i.id)}</span>` : ""}: ${esc(i.what)}${i.used ? "" : i.by ? `. Lost, ${esc(i.by)} is used` : ". Lost"}</li>`;
  function row(r, s, now) {
    const items = r.items || [], [kind, word] = RESULT[r.result] || RESULT.same, more = (r.item_count || 0) - items.length;
    return `<tr><td><b>${esc(nameOf(r))}</b>${r.mod ? `<div class="small muted mono">${esc(r.plugin)}</div>` : ""}</td><td>${badge(kind, word)}</td>
      <td>${esc(r.say)}${items.length ? `<details class="small"><summary>Show ${items.length === 1 ? "it" : `${n(items.length)}${more > 0 ? ` of ${n(r.item_count)}` : " changes"}`}</summary>
        <ul>${items.map(item).join("")}</ul>${more > 0 ? `<p class="muted">${n(more)} more are not listed.</p>` : ""}</details>` : ""}</td><td>${whenHtml(r, s, now)}</td></tr>`;
  }
  const table = (rows, s, now) => `<table><thead><tr><th>Mod</th><th>Result</th><th>What it does here</th><th>When it changed</th></tr></thead><tbody>${rows.map((r) => row(r, s, now)).join("")}</tbody></table>`;

  function kindHtml(k, d, s, now) {
    const rows = byDate(k.rows || []), does = rows.filter((r) => r.result !== "same"), real = s.from ? does.filter((r) => newest([r]) >= s.from) : does, hidden = does.length - real.length, copies = rows.filter((r) => r.result === "same");
    const rest = real.slice(SHOWN), tears = k.kind === "land" ? d.tears || [] : [], swaps = k.kind === "land" ? d.swaps || [] : [];
    return `<div class="panel" data-place-kind="${esc(k.kind)}"><h3>${esc(k.title)}</h3><p>${esc(k.say)}</p>
      ${tears.map((t) => `<div class="err" role="note"><b>&#x26A0; ${t.in_game ? "A gap the game has too" : "The ground does not meet"}</b><p>${esc(t.say)}</p></div>`).join("")}
      ${real.length ? table(real.slice(0, SHOWN), s, now) : ""}
      ${hidden ? `<p class="small muted">${n(hidden)} ${real.length ? "more " : ""}${hidden === 1 ? "plugin has" : "plugins have"} no known change since then. Choose All to see ${hidden === 1 ? "it" : "them"}.</p>` : ""}
      ${rest.length ? `<details class="small"><summary>Show ${n(rest.length)} more</summary>${table(rest, s, now)}</details>` : ""}
      ${copies.length ? `<details class="small muted"><summary>${n(copies.length)} ${copies.length === 1 ? "plugin holds a copy and changes" : "plugins hold a copy and change"} nothing here</summary><p>${copies.map((r) => esc(r.plugin)).join(", ")}</p></details>` : ""}
      ${swaps.length ? `<details class="small"><summary>What if a lost shape of the ground was used instead?</summary><ul>${swaps.map((s) => `<li>${esc(s.say)}</li>`).join("")}</ul></details>` : ""}
      ${k.kind === "land" && real.some((r) => r.result === "lost") ? `<p class="small"><a href="#card/landback">Put lost land back</a> looks if this ground can come back.</p>` : ""}</div>`;
  }

  const spot = (p, comma) => p.x == null ? "" : ` ${p.x}${comma}${p.y}`;   // a cell without grid numbers has none
  function placeHtml(d) {
    const now = new Date(), s = sinceOf(d, choice, now), p = d.place, where = [p.world ? p.world + spot(p, ", ") : "Inside", p.location, `cell ${p.id}`].filter(Boolean).join(" · ");
    return `<div class="panel" role="status"><h2>${esc(p.name)}</h2><p class="small muted">${esc(where)}</p><p><b>${esc(d.say)}</b></p>
      ${d.from ? `<p class="small muted">From ${esc(d.from)}</p>` : ""}${(d.notes || []).map((t) => `<p class="small">${esc(t)}</p>`).join("")}</div>
      ${sinceHtml(d, s)}
      ${(d.kinds || []).map((k) => kindHtml(k, d, s, now)).join("")}`;
  }

  function matchesHtml(d) {
    const list = d.matches || [], more = (d.match_count || 0) - list.length;
    return `<div class="panel" role="status"><h3>${esc(d.say)}</h3>${d.from ? `<p class="small muted">From ${esc(d.from)}</p>` : ""}
      ${(d.notes || []).map((t) => `<p class="small">${esc(t)}</p>`).join("")}
      ${list.length ? `<table><thead><tr><th>Place</th><th>Kind</th><th>Where</th></tr></thead><tbody>${list.map((m) => `<tr><td><a href="${esc(link(m.ask))}">${esc(m.name)}</a></td><td>${esc(m.kind)}</td><td>${esc(m.where)}</td></tr>`).join("")}</tbody></table>` : ""}
      ${more > 0 ? `<p class="small muted">${n(more)} more. Type more of the name to find them.</p>` : ""}</div>`;
  }

  const answerHtml = (d) => !d ? "" : d.error !== undefined
    ? `<div class="err" role="alert"><h3>&#x2716; Concord could not look this up</h3><p class="small">${esc(d.error || "It gave no answer.")}</p></div>`
    : `${d.place ? placeHtml(d) : matchesHtml(d)}
      ${(d.not_checked || []).length ? `<div class="panel"><h3>Not checked</h3><ul class="small">${d.not_checked.map((t) => `<li>${esc(t)}</li>`).join("")}</ul></div>` : ""}`;

  // plain text to paste into a post: every kind with the mods that do something
  function copyText(d) {
    if (!d || !d.place) return null;
    // a post is read on another day: full dates there, not "yesterday"
    const now = new Date(), s = sinceOf(d, choice, now), dated = (r) => (r.dates || []).length ? sayDate(r.dates[0], new Date(0)) : "date not known";
    const kind = (k) => ["", `${k.title}: ${k.say}`, ...byDate(k.rows || []).filter((r) => r.result !== "same" && (!s.from || newest([r]) >= s.from)).slice(0, SHOWN).map((r) => `- ${nameOf(r)}: ${r.say} (${dated(r)})`)];
    return [`What changed this place (Concord): ${d.place.name}${d.place.world ? `, ${d.place.world}${spot(d.place, ",")}` : ""}`, d.say, ...(s.from ? [`Only changes since ${sayDate({ what: "", when: s.from }, new Date(0)).trim()}.`] : []),
      ...(d.kinds || []).flatMap(kind), ...((d.tears || []).length ? ["", ...d.tears.map((t) => t.say)] : []),
      ...((d.not_checked || []).length ? ["", "Not checked:", ...d.not_checked.map((t) => "- " + t)] : [])].join("\n");
  }

  // what stands in the fields: what was asked, or the place that the newest crash log or save gave
  function fields(q, d) {
    if (!q.newest) return q;
    const p = d && d.place;
    return p ? p.x == null ? { ask: p.name || "", world: "" } : { ask: `${p.x},${p.y}`, world: p.world || "" } : { ask: (d && d.asked) || "", world: "" };
  }
  const form = (q, at) => `<form class="lookup" data-place-form role="search"><label for="placeq" data-fs="color-var-text-font-weight-600">Place</label>
      <input id="placeq" type="text" maxlength="100" value="${esc(at.ask)}" placeholder="for example 4,-12 (that is Riverwood)">
      <label for="placew" class="small muted">World, for grid numbers</label><input id="placew" type="text" maxlength="100" value="${esc(at.world)}" placeholder="Skyrim">
      <button class="btn">Look up</button></form>
    <div class="row" data-fs="m-8px-0"><span class="small muted">Or take the place from the</span><button class="btn ghost" data-place-newest="${CRASH}">${CRASH}</button><button class="btn ghost" data-place-newest="${SAVE}">${SAVE}</button></div>
    ${cmd(q.ask ? argsOf(q).join(" ").replace(/ --json$/, choice === "all" ? " --json" : ` --since ${choice} --json`) : "place <name or X,Y> --json")}`;

  async function view(ctx, parts) {
    const q = asked(parts), d = await ask(ctx, q);
    return F.detail({ title: "What changed this place", copy: copyText(d),
      what: "<p>Every mod that changes one place: the land, the objects, the navmesh (where people can walk), and the light and weather. Concord reads your plugins; the game stays closed.</p>",
      why: "<p>When two mods change the same thing, the one loaded later is used and the other is lost. Floating trees, holes in the ground and buried houses often come from that.</p>",
      todo: "<p>Type a place, the name of a cell, or its grid numbers. The first look reads all plugins and can take half a minute. Concord changes nothing here. Lost ground can often come back with <a href=\"#card/landback\">Put lost land back</a>. For the rest, look for a patch between the two mods (<a href=\"#full/findpatches\">Find patches</a>), or change their order.</p>",
      body: `${form(q, fields(q, d))}${!q.ask && d ? `<p class="small muted" data-fs="mt-8px">Your last look: ${esc(d.from || d.asked)}. Your list may have changed since.</p>` : ""}${answerHtml(d)}
      <p class="small muted" data-fs="mt-8px">Not looked at: models and textures that one mod replaces for another, objects that scripts or SKSE plugins place while you play, and distant land (LOD). For files, see <a href="#card/conflicts">Which mod wins</a>.</p>` });
  }

  F.pages.push({
    route: /^card\/place(\/|$)/, render: view,
    bind(root, ctx) {
      const go = (to, button) => { if (location.hash === to) { F.forgetCall(); if (ctx && ctx.rerender) { button.disabled = true; button.textContent = "Looking…"; ctx.rerender(); } return; } button.disabled = true; button.textContent = "Looking…"; location.hash = to; };
      const f = $("form[data-place-form]", root);
      if (f) f.addEventListener("submit", (e) => {
        e.preventDefault();
        const v = $("#placeq", root).value.trim(), w = $("#placew", root).value.trim();
        if (!v) return F.toast("&#x2716; Type a place first, for example 4,-12 (that is Riverwood).");
        if ([v, w].some((t) => t.startsWith("--"))) return F.toast("&#x2716; A place cannot start with two dashes.");
        go(link(v, w), $("button", f));
      });
      root.querySelectorAll("[data-place-newest]").forEach((b) => b.addEventListener("click", () => go(link(b.dataset.placeNewest), b)));
      const since = (value) => { choice = value; if (ctx && ctx.rerender) ctx.rerender(); };
      root.querySelectorAll("[data-place-since]").forEach((b) => b.addEventListener("click", () => since(b.dataset.placeSince)));
      const date = $("#placesince", root);
      if (date) date.addEventListener("change", () => {
        const typed = dayOf(date.value, new Date()), f = fromOf(typed, {}, new Date()).from;
        if (!f && date.value.trim()) return F.toast("&#x2716; Type a day like 24 Dec or 24 Dec 2026.");
        if (f && f > new Date()) return F.toast("&#x2716; That day has not come yet.");
        since(f ? typed : "all");
      });
    }
  });
  F.place = { asked, argsOf, sorted, copyText, answerHtml, sayDate, dayOf, sinceOf, since: (value) => { choice = value; } };
})(window.Concord);
