// Record clashes (#card/recordclashes[/<mod>|<mod>...]): what each picked mod's plugins lost in the load order, who took
// it, and one of three answers: look at this, wanted, harmless; the second tab turns it round. Reads what `concord clashes
// read` left (state\record-clashes.summary.json, one row file per mod; shapes: Core\Clash\ClashModel.cs) and the player's
// answers (decisions\record-clashes.json), and asks `clashes status` / `clashes mods` behind the first drawing. "This is
// fine" and "Ask me later" run `concord clashes decide`, which writes in Concord's workspace only. "Put it back" runs
// `concord clashes fix`: its preview with every old and new value, then --yes with the host's token, which writes one patch
// in its own mod folder; pressed again it takes the answer back (--drop). Undo: `concord xfix undo`. No mod is changed.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, $, plural, when } = C.util;
  const SUMMARY = "state\\record-clashes.summary.json", DECISIONS = "decisions\\record-clashes.json", ROUTE = "#card/recordclashes";
  const FIRST = 10, RECORDS = 5, MANY = 40; // cards at once; records at once in a card; more look cards than this get folded

  const TIERS = { 1: "Can break something", 2: "Changes how the game plays", 3: "Looks and names" };
  const SAID = { fine: "You said: leave it", later: "You said: ask me later" };
  const CREDIT = "Record clashes was inspired by Mutagen Conflict Check by ProxyTwisted. Conflict ideas and the ModGroups file format come from xEdit by ElminsterAU and the xEdit team.";

  // what is open on the page; lives as long as the window, so a redraw (another job ended) changes nothing under the hand
  const ui = { open: {}, more: {}, touched: new Set(), pick: null, search: "", picker: null, focus: null, scroll: 0, busy: false, leaves: 0, away: false, back: null };
  const cache = new Map(); // mod -> { key, rows, error }
  let M = null;            // the page's data, as last read

  // ---------- reading ----------
  const quiet = (p) => p.then((v) => v, () => null);
  const parseRows = (t) => String(t || "").split("\n").filter((l) => l.trim()).map((l) => JSON.parse(l));

  async function rowsOf(a, m) {
    const key = `${m.taken}|${m.key}`, hit = cache.get(m.mod);
    if (hit && hit.key === key) return hit;
    const r = { key, rows: [], error: null };
    try {
      const t = await a.readText("state\\" + String(m.rows || "").replace(/\//g, "\\"));
      if (t == null) r.error = "The file with the single records is missing. Check again to write it.";
      else r.rows = parseRows(t);
    } catch (e) { r.error = `The single records could not be read: ${(e && e.message) || e}`; }
    r.byCard = new Map();
    for (const x of r.rows) { if (!r.byCard.has(x.card)) r.byCard.set(x.card, []); r.byCard.get(x.card).push(x); }
    cache.set(m.mod, r);
    return r;
  }

  // the mods in the address, else the ones read last
  function picked(summary, part) {
    if (part) { try { return decodeURIComponent(part).split("|").filter(Boolean); } catch { return []; } }
    const mods = (summary && summary.mods) || [], last = mods.reduce((t, m) => (m.taken > t ? m.taken : t), "");
    return mods.filter((m) => m.taken === last).map((m) => m.mod);
  }

  const isRead = (j) => (j.steps || []).some((s) => s.id === "clashes");
  // another check that runs: the preview of "Put it back" waits until it ends (one at a time in this window)
  const isAhead = (j) => j.state === "running" && !(j.steps || []).every((s) => s.id === "clashes-fix" || ["perf", "nexus"].includes((s.args || [])[0]));

  // answers on their way to the file: a page drawn again meanwhile reads the file from before them
  const pending = new Set();
  const lay = (answers, sent) => { if (!sent.refused) sent.items.forEach(([id, d]) => { if (d) answers.set(id, d); else answers.delete(id); }); };

  async function load(ctx, part) {
    const a = ctx.adapter, m = { error: null, asked: !!part }, sent = new Set(pending);
    try { m.summary = await a.read(SUMMARY); } catch (e) { m.summary = null; m.error = (e && e.message) || String(e); }
    const [decisions, jobs] = await Promise.all([quiet(a.read(DECISIONS)), quiet(a.jobs())]);
    m.answers = new Map(((decisions && decisions.items) || []).map((d) => [d.id, d]));
    const mine = (jobs || []).filter((j) => !j.elsewhere && isRead(j));
    m.ahead = (jobs || []).find(isAhead) || null;
    m.reading = mine.find((j) => j.state === "running") || null;
    const last = mine[mine.length - 1];
    m.failed = !m.reading && last && last.state === "failed" ? (last.error && last.error.first_line) || "the step did not finish" : null;
    m.names = picked(m.summary, part);
    const mods = (m.summary && m.summary.mods) || [];
    // an answer of an older Concord: its cards tell no story and were judged by other rules, so none of it is shown
    m.old = mods.some((x) => (x.cards || []).some((c) => !c.tale));
    m.mods = m.old ? [] : m.names.map((name) => mods.find((x) => x.mod === name)).filter(Boolean);
    m.unread = m.old ? [] : m.names.filter((name) => !m.mods.some((x) => x.mod === name));
    m.rows = new Map(await Promise.all(m.mods.map(async (x) => [x.mod, await rowsOf(a, x)])));
    pending.forEach((x) => sent.add(x));
    sent.forEach((x) => lay(m.answers, x));
    if (M) { m.status = M.status; m.all = M.all; }
    return m;
  }

  // ---------- the player's answers ----------
  const answerId = (mod, card, row) => `${mod}|${row.id}|${card.plugin}`;
  // { value } while the three values are the ones answered, { changed: true } once one of them moved on
  function answer(mod, card, row) {
    const d = M.answers.get(answerId(mod, card, row));
    return !d ? {} : d.now === row.fingerprint ? { value: d.value } : { changed: true, was: d.value };
  }
  const rowsIn = (mod, card) => (M.rows.get(mod) && M.rows.get(mod).byCard.get(card.id)) || [];
  function cardAnswer(mod, card) {
    const rows = rowsIn(mod, card), said = rows.map((r) => answer(mod, card, r));
    const values = new Set(said.map((s) => s.value || ""));
    return { value: rows.length && values.size === 1 ? [...values][0] : "", some: said.filter((s) => s.value).length, changed: said.filter((s) => s.changed).length };
  }
  // answered "put mine back", whether or not a value moved since: the patch holds it, so it is taken back there first
  const isMine = (mod, card, row) => (M.answers.get(answerId(mod, card, row)) || {}).value === "mine";
  const canAnswer = (card) => card.verdict !== "harmless";

  // ---------- drawing ----------
  const key = (...p) => esc(p.join("¦"));
  const act = (name, data, cls, text, more) => `<button class="btn ${cls}" data-rc="${name}" ${data}${more || ""}>${text}</button>`;
  const value = (v) => v == null || v === "" ? `<span class="muted">nothing</span>` : esc(v);
  const title = (r) => (r.tale && r.tale.what) || r.name || r.editor_id || "No name";
  const list = (word, items) => items && items.length ? `<div class="small muted">${word}: ${esc(items.join(", "))}</div>` : "";
  const names = (l) => l.length > 1 ? `${l.slice(0, -1).join(", ")} and ${l[l.length - 1]}` : l[0] || "";
  const theirs = (card) => card.mod || card.plugin.replace(/\.es[mpl]$/i, "");
  // a closed line that opens; what is inside is drawn only then
  const fold = (id, text, body, cls) => { const open = !!ui.open[id]; return `<div class="rc-fold">${act("toggle", `data-id="${esc(id)}" data-k="${esc(id)}"`, cls || "rc-wide", cls ? `<span aria-hidden="true">${open ? "&#x25BE;" : "&#x25B8;"}</span><span>${text}</span>` : `<span>${text}</span><span class="small" aria-hidden="true">${open ? "Hide" : "Show"}</span>`, ` aria-expanded="${open}"`)}${open ? `<div class="rc-folded">${body()}</div>` : ""}</div>`; };

  // ---------- for mod authors: the ID, every value, every plugin ----------
  const BASE = /^(Skyrim|Update|Dawnguard|HearthFires|Dragonborn)\.esm$/i;
  function origin(r) {
    const p = String(r.id).split(":")[1] || "";
    return BASE.test(p) ? "This thing comes from the base game." : /^cc[a-z]{3}sse/i.test(p) ? "This thing comes from the Creation Club." : p ? `This thing was first made by ${p}.` : "";
  }

  function fieldRows(r, side) {
    const heads = side === "wins" ? ["Before that mod", "The other mod", "In the game now (yours)"] : ["Before your mod", "Your mod", "In the game now"];
    const main = r.fields.filter((f) => f.verdict === r.verdict), other = r.fields.filter((f) => f.verdict !== r.verdict);
    const line = (f) => `<tr><th scope="row">${esc(f.label || f.field)}</th><td data-label="${heads[0]}">${value(f.before)}</td><td data-label="${heads[1]}">${value(f.mine)}${list("added", f.lost_added)}${list("took out", f.lost_removed)}</td>
      <td data-label="${heads[2]}"><b>${value(f.now)}</b>${f.why ? `<div class="small muted">${esc(f.why)}</div>` : ""}</td></tr>`;
    return `<table class="rc-fields"><thead><tr><th scope="col">What</th>${heads.map((h) => `<th scope="col">${h}</th>`).join("")}</tr></thead><tbody>${main.concat(other).map(line).join("")}</tbody></table>`;
  }

  // every plugin with this record, first to last, each with what it did
  function chain(r, side) {
    const last = r.chain.length - 1;
    return `<p class="small muted">Every plugin with this record, first loaded first:</p><ol class="rc-chain" aria-label="Every plugin with this record, first loaded first">${r.chain.map((p, k) => {
      const set = [...new Set(r.fields.filter((f) => f.by === p).map((f) => f.label || f.field))];
      const marks = [k === 0 && BASE.test(p) ? "the base game" : "", p === r.before_from ? "the values before " + (side === "wins" ? "that mod" : "your mod") : "", p === r.mine ? "your mod" : "", p === r.decided_by ? "a patch made for both, it decided" : "", set.length ? `set: ${set.join(", ")}` : "", k === last ? "loaded last, so its record is in the game" : ""].filter(Boolean);
      return `<li${p === r.mine ? ` class="mine"` : k === last ? ` class="last"` : ""}><span class="mono">${esc(p)}</span>${marks.length ? ` <span class="small muted">${esc(marks.join("; "))}</span>` : ""}</li>`;
    }).join("")}</ol>`;
  }

  const DETAILS = "Details for mod authors";
  // a change that is wanted has no buttons of its own; whoever wants it back all the same finds that in here
  function details(mod, card, r) {
    const put = !canAnswer(card) || card.side === "wins" || card.verdict === "look" ? "" : isMine(mod, card, r) ? "" : r.cannot_fix ? `<p class="small muted">${esc(r.cannot_fix)}</p>` : `<div class="row">${putBack(mod, card, r, "rc-s", "")}<span class="small muted">Your mod's version is used again for this one thing.</span></div>`;
    return fold(`details¦${mod}¦${card.id}¦${r.id}`, DETAILS, () => `<section class="rc-record"><div class="row"><code class="small">${esc(r.id)}</code>${r.editor_id ? `<span class="small muted">${esc(r.editor_id)}</span>` : ""}
        <button class="btn ghost rc-s" data-act="copy" data-text="${esc(r.id)}" aria-label="${esc("Copy the ID " + r.id)}">Copy ID</button></div>
      <p class="small muted">${esc(origin(r))} ${esc(card.kind)}, ${esc(card.plugin)}. ${esc(card.why)}</p>
      ${fieldRows(r, card.side)}${chain(r, card.side)}${put}</section>`, "ghost rc-s");
  }

  // ---------- the answers ----------
  // why no patch can be written right now, or ""
  const closeFirst = () => { const r = (M.status && M.status.running) || []; return r.length ? `Close ${names(r)} first, then press &#8220;I closed it&#8221; above.` : ""; };
  const at = (mod, card, row) => `data-mod="${esc(mod)}" data-card="${esc(card.id)}"${row ? ` data-record="${esc(row.id)}"` : ""}`;
  const spoken = (card, row) => row ? `, ${title(row)} ${row.id}` : `, ${card.plugin}, ${card.kind}`;
  const putBack = (mod, card, row, cls, said) => act("answer", at(mod, card, row), cls, "Put it back", ` data-value="mine" data-k="${key(row ? "r" : "c", "mine", mod, card.id, row ? row.id : "")}" aria-pressed="${said === "mine"}" aria-label="${esc("Put it back" + spoken(card, row))}"${closeFirst() || ui.busy || !rowsIn(mod, card).length ? " disabled" : ""}`);

  // what was put back works only once its mod is turned on in MO2: the card says how far it is
  function putState() {
    const st = M.status, p = st && st.patch;
    return !st ? ["green", "Put back"] : !p ? ["amber", "Not in the game: the patch is not there"] : st.waiting + st.extra > 0 ? ["amber", "Put back, but the patch is not up to date"] : p.on ? ["green", "Put back and turned on"] : ["amber", "Put back, not turned on in MO2 yet"];
  }
  function putText(mod) {
    const p = M.status && M.status.patch;
    return M.status && !p ? `You asked for the version of ${esc(mod)}, but your patch is not there right now. Press &#8220;Make the patch&#8221; above.` : `The version of ${esc(mod)} is in your patch.${p && !p.on ? " The game uses it once you turn the patch on." : ""}`;
  }
  const undoBack = (mod, card, row) => act("drop", at(mod, card, row), row ? "rc-s" : "", "Undo", ` data-k="${key(row ? "r" : "c", "drop", mod, card.id, row ? row.id : "")}" aria-label="${esc("Undo" + spoken(card, row))}"${closeFirst() || ui.busy ? " disabled" : ""}`);

  // the answers, for a card or for one thing of it; the advised one has the colour
  function buttons(mod, card, row) {
    const rows = row ? [row] : rowsIn(mod, card), mine = rows.filter((r) => isMine(mod, card, r)), run = closeFirst();
    const note = (t) => t ? `<span class="small muted">${t}</span>` : "";
    if (mine.length && mine.length === rows.length) {
      // one of its values moved on since: a second press asks for the new ones
      const moved = mine.some((r) => !answer(mod, card, r).value);
      return `<div class="row rc-answers">${undoBack(mod, card, row)}${moved ? putBack(mod, card, row, row ? "rc-s" : "", "") : ""}${note(run)}</div>`;
    }
    if (card.verdict !== "look") return "";
    const tale = (row || card).tale || {}, said = row ? answer(mod, card, row).value : cardAnswer(mod, card).value;
    const cls = (v) => (row ? "rc-s " : "") + (said === v ? "rc-on" : !said && (v === "mine" ? tale.advice === "mine" : v === "fine" && tale.advice === "leave") ? "primary" : "");
    const b = (v, text) => act("answer", at(mod, card, row), cls(v), text, ` data-value="${v}" data-k="${key(row ? "r" : "c", v, mod, card.id, row ? row.id : "")}" aria-pressed="${said === v}" aria-label="${esc(text + spoken(card, row))}"`);
    const can = card.side !== "wins" && !(row ? row.cannot_fix : !card.fixable);
    const other = card.side === "wins" && card.mod ? act("other", `data-mod="${esc(theirs(card))}" data-k="${key("other", mod, card.id, row ? row.id : "")}"`, row ? "rc-s" : "", `Show what ${esc(theirs(card))} lost`) : "";
    const find = card.side !== "wins" && tale.advice === "patch" ? `<a class="btn ${row ? "rc-s " : ""}${said ? "" : "primary"}" href="${esc(search(card))}" data-k="${key("find", mod, card.id, row ? row.id : "")}">Look for a patch on Nexus</a>` : "";
    return `<div class="row rc-answers">${can ? putBack(mod, card, row, cls("mine"), said) : ""}${find}${other}${b("fine", "Leave it as it is")}${b("later", "Ask me later")}</div>
      ${can && !row ? `<p class="small muted">${run || "&#8220;Put it back&#8221; shows you first what it does. It writes a small patch of its own. No mod is changed."}</p>` : ""}
      ${can && !row && !run && M.ahead ? `<p class="small" data-part="waits">&#8220;Put it back&#8221; waits for the running check. <a href="#jobs">Stop it here</a>.</p>` : ""}`;
  }
  // the other mod's name without what a search would trip over
  const search = (card) => "https://www.nexusmods.com/games/skyrimspecialedition/search?keyword=" + encodeURIComponent(theirs(card).replace(/\(.*?\)|\b(SSE|AE|SE)\b|\s-\s.*$/g, " ").replace(/\s+/g, " ").trim() + " patch");

  const ADVICE = { leave: "leave it", mine: "put it back", patch: "look for a patch" };
  function story(card, tale) {
    if (!tale) return `<p>${esc(card.why)}</p>`;
    const advice = card.verdict !== "look" ? "" : card.side === "wins" ? `<p class="rc-advice">${esc(tale.advice_why)}</p>` : `<p class="rc-advice"><b>Our advice: ${ADVICE[tale.advice] || "leave it"}.</b> ${esc(tale.advice_why)}</p>`;
    return `<p>${esc(tale.happened)}</p><p><b>What you would notice in the game:</b> ${esc(tale.notice)}</p>${advice || `<p class="small muted">${esc(tale.advice_why)}</p>`}`;
  }

  // one thing of a card with several
  function record(mod, card, r) {
    const said = answer(mod, card, r), mine = isMine(mod, card, r), [cls, text] = mine ? putState() : [];
    return `<section class="rc-record"><div class="row"><h5>${esc(title(r))}</h5>${mine ? badge(cls, text) : ""}
        ${said.changed ? badge("amber", "changed since you decided") : said.value && !mine ? badge("grey", SAID[said.value]) : ""}</div>
      ${story(card, r.tale)}${buttons(mod, card, r)}${details(mod, card, r)}</section>`;
  }

  function records(mod, card, rows) {
    const id = `rows¦${mod}¦${card.id}`, show = Math.min(rows.length, ui.more[id] || RECORDS);
    return rows.slice(0, show).map((r) => record(mod, card, r)).join("")
      + (show < rows.length ? act("more", `data-id="${esc(id)}" data-step="${rows.length - show > 50 ? 50 : rows.length - show}" data-from="${show}" data-k="${esc(id)}"`, "", rows.length - show > 50 ? `Show 50 more of ${n(rows.length)}` : `Show all ${n(rows.length)}`) : "")
      + (rows.length < card.records ? `<p class="small muted">Listed here: ${n(rows.length)} of ${n(card.records)}.</p>` : "");
  }

  // the story of one card. only: the rows to tell about, when it stands under "You put these back"
  function cardHtml(mod, card, only) {
    const all = rowsIn(mod, card), rows = only || all, said = cardAnswer(mod, card), mine = rows.filter((r) => isMine(mod, card, r)), one = rows.length === 1;
    const tale = one ? rows[0].tale || card.tale : card.tale, err = M.rows.get(mod).error, full = mine.length === rows.length && mine.length > 0, [cls, text] = mine.length ? putState() : [];
    const inside = !rows.length ? `<p class="small muted">${err ? esc(err) : "The single things of this card are not in the file."}</p>`
      : one && card.records === 1 || only && one ? details(mod, card, rows[0]) : fold(`card¦${mod}¦${card.id}`, `Show each of the ${n(only ? rows.length : card.records)}`, () => records(mod, card, rows), "ghost rc-s");
    return `<article class="panel rc-card${said.value && !mine.length ? " rc-done" : ""}" aria-label="${esc(`${tale ? tale.what : card.kind}, ${card.plugin}`)}">
      <div class="row"><h4>${esc(tale ? tale.what : `${card.kind}: ${n(card.records)}`)}</h4>
        ${full ? badge(cls, text) : mine.length ? badge(cls, `${n(mine.length)} of ${n(rows.length)}: ${text}`) : said.value ? badge("grey", SAID[said.value]) : said.some ? badge("grey", `${n(said.some)} answered`) : ""}${said.changed ? badge("amber", `${n(said.changed)} changed since you decided`) : ""}</div>
      ${full ? `<p>${putText(mod)}</p>` : story(card, tale)}
      ${only && !one ? `<div class="row rc-answers">${undoBack(mod, card, null)}</div>` : buttons(mod, card, only && one ? rows[0] : null)}${inside}</article>`;
  }

  // cards in the order given, ten at a time, with a heading where the tier changes
  function cardList(mod, id, cards, o) {
    const show = Math.min(cards.length, ui.more[id] || FIRST);
    let tier = 0;
    return cards.slice(0, show).map((c) => {
      const head = o.tiers && c.tier !== tier ? `<h4 class="rc-tier">${TIERS[(tier = c.tier)] || ""}</h4>` : "";
      return head + cardHtml(mod, c);
    }).join("") + (show < cards.length ? act("more", `data-id="${esc(id)}" data-step="${FIRST}" data-from="${show}" data-k="${esc(id)}"`, "", `Show more (${n(cards.length - show)} left)`) : "");
  }

  // which cards stand where. Answered before this visit: under their own line; answered just now: they stay in place
  function sort(mod, side, tile, cards) {
    const all = cards.filter((c) => c.side === side && c.verdict === tile).sort((a, b) => a.tier - b.tier || !!b.fixable - !!a.fixable || b.records - a.records);
    const s = { all, open: [], later: [], done: [], mine: [], small: [], others: [], many: tile === "look" && all.length > MANY };
    for (const c of all) {
      const touched = ui.touched.has(`${mod}¦${c.id}`), rows = rowsIn(mod, c), v = touched ? "" : cardAnswer(mod, c).value;
      if (!touched && rows.length && rows.every((r) => isMine(mod, c, r))) s.mine.push(c);
      else if (v === "later") s.later.push(c); else if (v) s.done.push(c);
      else if (s.many && c.tier !== 1) s.others.push(c); else if (s.many && c.small) s.small.push(c); else s.open.push(c);
    }
    return s;
  }

  const upTo = (list) => { const most = Math.max(...list.map((c) => c.records)); return most === 1 ? "one change each" : `up to ${n(most)} changes each`; };

  function group(mod, side, tile, cards, id) {
    const s = sort(mod, side, tile, cards);
    const kinds = new Map();
    s.small.forEach((c) => { if (!kinds.has(c.kind)) kinds.set(c.kind, []); kinds.get(c.kind).push(c); });
    return `${s.many ? `<p class="small">That is a lot, so the ones that can break something come first. The small ones wait below in closed lines.</p>` : ""}
      ${cardList(mod, id, s.open, { tiers: s.many })}
      ${[...kinds].map(([kind, list]) => fold(`${id}¦small¦${kind}`, `<b>Small ones: ${esc(kind)}</b> ${plural(list.length, "card", "cards")}, ${upTo(list)}`, () => cardList(mod, `${id}¦small¦${kind}`, list, {}))).join("")}
      ${s.others.length ? fold(`${id}¦others`, `<b>Play, looks and names</b> ${plural(s.others.length, "card", "cards")}`, () => cardList(mod, `${id}¦others`, s.others, { tiers: true })) : ""}
      ${s.later.length ? `<h4 class="rc-tier">You asked for these later</h4>${cardList(mod, `${id}¦later`, s.later, {})}` : ""}
      ${s.done.length ? fold(`${id}¦done`, `<b>Already answered</b> ${plural(s.done.length, "card", "cards")}`, () => cardList(mod, `${id}¦done`, s.done, {})) : ""}`;
  }

  // what was put back stands on its own, also when it came from a closed line below
  function putBacks(mod, cards) {
    const out = cards.filter((c) => c.side === "loses" && !(c.verdict === "look" && ui.touched.has(`${mod}¦${c.id}`)))
      .map((c) => ({ c, rows: rowsIn(mod, c).filter((r) => isMine(mod, c, r)) })).filter((x) => x.rows.length && (x.c.verdict !== "look" || x.rows.length === rowsIn(mod, x.c).length));
    return out.length ? `<h3>You put these back</h3>${out.map((x) => cardHtml(mod, x.c, x.rows)).join("")}` : "";
  }

  // "Wanted" is one closed line; inside: what a patch decided, and what two mods both wanted
  function wanted(mod, side, cards, c) {
    const id = `list¦${mod}¦${side}¦wanted`, part = (w) => cards.filter((x) => x.verdict === "wanted" && x.wanted === w);
    const known = part("known"), both = part("both");
    return `${both.length ? `<h4 class="rc-tier">Both mods changed the same thing: ${n(c.wanted_both)}</h4><p class="small muted">Only one can be used, and that is the mod loaded later.</p>${group(mod, side, "wanted", both, `${id}¦both`)}` : ""}
      ${known.length ? `<h4 class="rc-tier">A patch or another mod did it on purpose: ${n(c.wanted_known)}</h4><p class="small muted">Somebody made it to fit your mod. Nothing to do.</p>${group(mod, side, "wanted", known, `${id}¦known`)}` : ""}`;
  }
  const calm = (mod, side, cards, c) => `${c.wanted ? fold(`list¦${mod}¦${side}¦wanted`, side === "wins" ? `<b>${n(c.wanted)} ${c.wanted === 1 ? "is" : "are"} normal.</b> Both mods changed the same thing, or your mod was made to do it.` : `<b>${n(c.wanted)} ${c.look ? "more " : ""}${c.wanted === 1 ? "is" : "are"} normal.</b> Another mod or a patch changed the same thing on purpose. Nothing to do.`, () => wanted(mod, side, cards, c)) : ""}
      ${c.harmless ? fold(`list¦${mod}¦${side}¦harmless`, `<b>${n(c.harmless)} ${side === "wins" || !c.look && !c.wanted ? "" : "more "}${c.harmless === 1 ? "does" : "do"} not matter.</b> You would hardly notice ${c.harmless === 1 ? "it" : "them"} in the game, or not at all.`, () => group(mod, side, "harmless", cards, `list¦${mod}¦${side}¦harmless`)) : ""}`;

  const zero = { look: 0, wanted: 0, harmless: 0, wanted_known: 0, wanted_both: 0 };
  const sum = (c) => c.look + c.wanted + c.harmless;
  // nothing to go through, nothing answered: such a mod is a part of one closed line
  const quietMod = (m) => !(m.loses && m.loses.look) && !putBacks(m.mod, m.cards || []);

  function section(m) {
    const loses = m.loses || zero, wins = m.wins || zero, cards = m.cards || [], of = (side) => cards.filter((x) => x.side === side), name = esc(m.mod);
    const looks = of("loses").filter((x) => x.verdict === "look"), said = looks.reduce((k, x) => k + rowsIn(m.mod, x).filter((r) => M.answers.has(answerId(m.mod, x, r)) && (isMine(m.mod, x, r) || answer(m.mod, x, r).value)).length, 0);
    const first = !m.shared ? `No other mod changes the same things as ${name}. There is nothing to do.`
      : `${name} and other mods change ${n(m.shared)} of the same things. That is normal, and most of them fit together. ${!loses.look ? `None of its changes got lost by accident. <b>There is nothing to do for this mod.</b>`
        : `<b>${loses.look === 1 ? "1 change" : `${n(loses.look)} changes`} of ${name} got lost, probably by accident.</b> ${said >= loses.look ? "You have answered all of them." : `${loses.look === 1 ? "It is" : "They are"} below.${said ? ` You have answered ${n(said)} of them.` : ""}`}`}`;
    return `<section class="rc-mod" aria-label="${name}"><h2>${name}</h2><p class="rc-result">${first}</p>
      ${loses.look ? group(m.mod, "loses", "look", cards, `list¦${m.mod}¦loses¦look`) : ""}
      ${putBacks(m.mod, cards)}
      ${calm(m.mod, "loses", of("loses"), loses)}
      ${sum(wins) ? fold(`wins¦${m.mod}`, `<b>The other way round:</b> ${name} is used instead of another mod ${sum(wins) === 1 ? "once" : `${n(sum(wins))} times`}. ${name} is fine.${wins.look ? ` The other mods may miss ${n(wins.look)} of these. Look at them only if something of another mod is missing in your game.` : ""}`, () =>
        `${wins.look ? `<h4 class="rc-tier">The other mods may miss these: ${n(wins.look)}</h4>${group(m.mod, "wins", "look", cards, `list¦${m.mod}¦wins¦look`)}` : ""}${calm(m.mod, "wins", of("wins"), wins)}`) : ""}</section>`;
  }

  // mods with something to look at first; all the others are one closed line
  function sections() {
    const busy = M.mods.filter((m) => !quietMod(m)), rest = M.mods.filter(quietMod);
    if (M.mods.length === 1) return section(M.mods[0]);
    return busy.map(section).join("") + (rest.length ? fold("quiet", `<b>${busy.length ? `${n(rest.length)} other ${rest.length === 1 ? "mod" : "mods"}` : `All ${n(rest.length)} mods`}: nothing to look at.</b>`, () => rest.map(section).join("")) : "");
  }

  function picker() {
    const all = M.all || M.mods.map((m) => ({ mod: m.mod, plugins: m.plugins })), pick = ui.pick || (ui.pick = new Set(M.names));
    const open = ui.picker == null ? !M.names.length : ui.picker, shown = [...pick].slice(0, open ? undefined : 3);
    return `<section class="panel rc-picker" aria-label="Pick mods"><div class="row"><b>Mods on this page</b>${shown.map((m) => `<span class="chip">${esc(m)} <button class="rc-x" data-rc="unpick" data-mod="${esc(m)}" data-k="${key("x", m)}" aria-label="${esc("Take " + m + " off")}">&#x2715;</button></span>`).join("") || `<span class="muted small">none</span>`}
        ${pick.size > shown.length ? `<span class="small muted">and ${n(pick.size - shown.length)} more</span>` : ""}
        <span class="sp"></span>${act("picker", `data-k="picker"`, "ghost rc-s", open ? "Close the list" : "Pick mods", ` aria-expanded="${open}"`)}${M.mods.length && !open && !(M.status || {}).changed ? act("read", `data-k="again"`, "ghost rc-s", "Check again", M.reading ? " disabled" : "") : ""}</div>
      ${open ? `<label class="small" for="rc-search">Search your active mods with a plugin</label><input type="text" id="rc-search" data-k="search" autocomplete="off" value="${esc(ui.search)}">
        <div id="rc-list">${pickList(all, pick)}</div>` : ""}
      ${same(pick) && !M.unread.length ? "" : `<div class="row rc-go">${act("show", `data-k="show"`, "primary", "Show clashes", pick.size && !M.reading ? "" : " disabled")}<span class="small muted">The first read goes through all your plugins. That takes about 10 to 20 seconds, longer on a slow drive.</span></div>`}</section>`;
  }
  const same = (pick) => pick.size === M.names.length && M.names.every((x) => pick.has(x));
  function pickList(all, pick) {
    const q = ui.search.trim().toLowerCase();
    const hit = F.bestFirst(all.filter((m) => !q || m.mod.toLowerCase().includes(q) || (m.plugins || []).some((p) => p.toLowerCase().includes(q))), q, (m) => m.mod);
    if (!hit.length) return `<p class="small muted">${all.length ? "No active mod of that name." : "The list of mods is being read."}</p>`;
    return `<ul class="rc-list">${hit.slice(0, 50).map((m) => `<li><label><input type="checkbox" data-rc-pick="${esc(m.mod)}" data-k="${key("p", m.mod)}"${pick.has(m.mod) ? " checked" : ""}> ${esc(m.mod)} <span class="small muted">${esc((m.plugins || []).slice(0, 3).join(", "))}${(m.plugins || []).length > 3 ? ` and ${n(m.plugins.length - 3)} more` : ""}</span></label></li>`).join("")}</ul>
      ${hit.length > 50 ? `<p class="small muted">${n(hit.length - 50)} more. Type a part of the name.</p>` : ""}`;
  }

  function banners() {
    const st = M.status || {}, out = [], again = M.names.length ? act("read", `data-k="again"`, "primary", "Check again", M.reading ? " disabled" : "") : "";
    if (M.reading) out.push(`<div class="panel" role="status"><h3>&#x23F3; Reading your plugins</h3><p class="small">${esc(M.reading.title || "")}. The page fills in by itself. You can go on with something else.</p></div>`);
    if (M.failed) out.push(`<div class="err" role="alert"><h3>&#x2716; The last read stopped</h3><p class="small">${F.lineHtml(M.failed)}</p></div>`);
    if (M.error) out.push(`<div class="err" role="alert"><h3>&#x2716; The saved answer could not be read</h3><p class="small">${esc(M.error)}</p>${again}</div>`);
    if (M.old && !M.reading && M.names.length) out.push(`<div class="panel fixfirst" role="status"><h3>Please check your mods once more</h3><p class="small">This page was made clearer. The saved answer is from an older Concord and does not have the new explanations. Concord only reads your plugins. That takes about 10 to 20 seconds, longer on a slow drive.</p>${again}</div>`);
    if (st.changed && !M.reading && M.mods.length) out.push(`<div class="panel fixfirst" role="status"><h3>Your mod list changed since this was read</h3><p class="small">${st.why ? esc(st.why) + ". " : ""}What you see below is the older answer.</p>${again}</div>`);
    if ((st.running || []).length) out.push(`<div class="panel fixfirst" role="status"><h3>${esc(names(st.running))} ${st.running.length > 1 ? "are" : "is"} open</h3><p class="small">You can read this page. &#8220;Put it back&#8221; and &#8220;Undo&#8221; work only while Mod Organizer 2 and the game are closed. Close ${st.running.length > 1 ? "them" : "it"}, then press the button. When you are done here, open Mod Organizer 2 again and turn your patch on.</p>${act("status", `data-k="status"`, "", "I closed it")}</div>`);
    if (!M.summary && !M.error && !M.reading) out.push(`<div class="panel"><h3>Not checked yet</h3><p class="small">Pick a mod below, then press Show clashes. Concord only reads your plugins.</p></div>`);
    else if (!M.names.length && !M.reading) out.push(`<div class="panel"><h3>No mod picked</h3><p class="small">Pick one mod or several below. A mod you just installed, or one that acts up, is a good start.</p></div>`);
    return out.join("");
  }

  const NAME = "Concord - Record Choices Patch";
  // "Put the patch before X in MO2, then run Y again.": one sentence for all of them, the tools made their files from the old version
  const RERUN = /^Put the patch before (.+?) in MO2, then run (.+?) again\./;
  const rerun = (notes) => {
    const all = (notes || []).map((t) => t.match(RERUN)).filter(Boolean), and = (k) => esc(all.map((m) => m[k]).join(" and "));
    return all.length ? { place: `, but above ${and(1)}`, run: `Then run ${and(2)} again, from the list at the top right of Mod Organizer 2. ${all.length > 1 ? "They" : "It"} made a file out of your mods, and that file still has the old version. If you want to put more things back, do that first: running it once at the end is enough. Until then you may still see the old version.`, short: `You will need to run ${and(2)} again afterwards. The next window says how.` } : null;
  };
  // the steps after a write: turn it on, put it in its place, run what was built from the old version
  const turnOn = (mod, plugin, notes) => `<ol class="small rc-steps"><li>${F.MO2_SHOW}.</li><li>In the list of mods on the left, tick <b>${esc(mod || NAME)}</b>. Keep it at the very bottom.</li>
    <li>In the list on the right, on the tab Plugins, check that <b>${esc(plugin || NAME + ".esp")}</b> has a tick too. Its place is at the bottom${(rerun(notes) || {}).place || ", but above DynDOLOD.esp and Occlusion.esp if you have them"}. If it stands somewhere else, drag it there with the mouse.</li>${rerun(notes) ? `<li>${rerun(notes).run}</li>` : ""}</ol>`;

  // the one patch all "Put it back" answers are in. It stays in sight while the page scrolls, so Undo is never far away
  function patchPanel(st) {
    const p = st.patch, waiting = st.waiting || 0, extra = st.extra || 0, differ = waiting + extra > 0;
    if (!p && !waiting) return "";
    const off = closeFirst() || ui.busy ? " disabled" : "", things = (k) => plural(k, "thing", "things"), how = !!ui.open.how;
    const state = !p ? badge("amber", "Not written") : differ ? badge("amber", "Not up to date") : p.on ? badge("green", "Turned on") : badge("amber", "Not turned on in MO2 yet");
    const line = p ? `${things(p.records)} put back.${p.on ? "" : " The game uses it only after you turn it on in Mod Organizer 2."}${waiting ? ` ${n(waiting)} more ${waiting === 1 ? "is" : "are"} not in it yet.` : ""}${extra ? ` It still holds ${things(extra)} you took back.` : ""}`
      : `You asked to put ${things(waiting)} back, but there is no patch right now. The game does not have ${waiting === 1 ? "it" : "them"}.`;
    return `<section class="panel rc-patch${differ ? " fixfirst" : ""}" aria-label="Your patch"><div class="row"><b>Your patch</b>${state}<span class="small">${line}</span><span class="sp"></span>
      ${differ ? act("remake", `data-k="remake"`, "primary rc-s", p ? "Make the patch anew" : "Make the patch", off) : ""}${p && !p.on ? act("toggle", `data-id="how" data-k="how"`, "rc-s", "How to turn it on", ` aria-expanded="${how}"`) : ""}${p ? act("undo", `data-id="${esc(p.id)}" data-plugin="${esc(p.plugin)}" data-k="undo"`, "rc-s", "Undo all&hellip;", p.can_undo ? off : " disabled") : ""}</div>
      ${p && !p.can_undo && p.why ? `<p class="small muted">Undo is not possible: ${esc(p.why)}</p>` : ""}${p && !p.on && how ? turnOn(p.mod, p.plugin, p.notes) : ""}</section>`;
  }

  // the preview: every value the patch puts back, old and new. asked: { mod, ids } of the records just answered; they come first
  function dialog(v, asked, drop) {
    const p = v.patch, mod = asked && asked.mod, ids = new Set((asked && asked.ids) || []);
    const isNew = (r) => !drop && ids.has(r.id) && r.fields.some((f) => f.mod === mod), fresh = v.records.filter(isNew), rest = v.records.filter((r) => !isNew(r));
    const only = drop && !v.replaces && !v.records.length, stop = !!p.refusal && !only && !v.remove;
    const line = (f) => `<tr><th scope="row">${esc(f.label || f.field)}<div class="small muted">from ${esc(f.from || f.mod)}</div></th><td data-label="In the game now">${value(f.old)}</td><td data-label="With the patch"><b>${value(f.new)}</b>${list("puts back", f.added)}${list("takes out", f.removed)}</td></tr>`;
    const rec = (r) => `<section class="rc-record"><div class="row"><h5>${esc(title(r))}</h5><code class="small">${esc(r.id)}</code></div>
      <table class="rc-fields"><thead><tr><th scope="col">What</th><th scope="col">In the game now</th><th scope="col">With the patch</th></tr></thead><tbody>${r.fields.map(line).join("")}</tbody></table>
      <p class="small muted">Everything else stays as in ${esc(r.base)}.</p></section>`;
    // the same in plain words, from the stories on the page
    const tales = new Map((M ? [...M.rows.values()] : []).flatMap((x) => x.rows.map((r) => [r.id, r.tale]))), what = (r) => (tales.get(r.id) || {}).what || title(r);
    const whose = (r) => names([...new Set(r.fields.map((f) => f.mod).filter(Boolean))]) || "your mod";
    const plain = (l) => `<ul>${l.slice(0, 8).map((r) => `<li><b>${esc(what(r))}</b>: the version of ${esc(whose(r))} is used again.${(r.left_out || []).map((t) => `<div class="small">Not put back: ${esc(t)}</div>`).join("")}</li>`).join("")}${l.length > 8 ? `<li>and ${n(l.length - 8)} more</li>` : ""}</ul>`;
    const skip = new Map();
    (v.skipped || []).forEach((s) => { const k = `${s.changed ? 1 : 0}${s.why}`; if (!skip.has(k)) skip.set(k, []); skip.get(k).push(s); });
    const skipped = [...skip.values()].sort((a, b) => !!b[0].changed - !!a[0].changed).map((l) => `<li>${l[0].changed ? badge("amber", "Changed since you decided") + " " : ""}${plural(l.length, "thing", "things")}: ${esc(l[0].why)}<div class="small muted mono">${esc(l.slice(0, 5).map((s) => s.record).join(", "))}${l.length > 5 ? ` and ${n(l.length - 5)} more` : ""}</div></li>`).join("");
    const head = stop ? "Nothing to write" : v.remove ? "Take the patch out?" : only ? "Take the answer back?" : drop ? "Take it back?" : "Put this back?";
    // the writer's own note on bytes it copied is for the command line, not for the player
    const notes = (p.notes || []).filter((t) => !/^copied as they are/.test(t));
    return { ok: !stop, notes, html: `<h2 id="modal-title">${head}</h2>
      ${stop ? `<div class="panel" role="alert">${badge("amber", "Not written")} ${esc(String(p.refusal).replace(/\.$/, ""))}.</div>` : only ? `<p>No patch is in place, so only your answer is taken back.</p>`
        : v.remove ? `<p>No answer is left for the patch, so its mod folder <b>${esc(p.mod_name)}</b> goes into Concord's backups. Nothing is deleted.</p>`
        : `${fresh.length ? plain(fresh) : ""}${rest.length ? `<p>${drop ? "What stays in your patch" : fresh.length ? "Already in your patch" : "In your patch"}: ${plural(rest.length, "thing", "things")}.</p>` : ""}
        <p>Concord ${v.replaces ? "makes its small patch anew" : "writes one small patch"}. It is a mod of its own: <b>${esc(p.mod_name || NAME)}</b>. Your mods are not changed, and you can undo it.</p>
        <details class="rc-more"><summary>${DETAILS}</summary><div class="rc-preview" tabindex="0" role="region" aria-label="Every value that is put back"><p class="small">${esc(p.plugin)}, ${plural(p.edits, "value", "values")} in ${plural(v.records.length, "record", "records")}</p>${fresh.map(rec).join("")}
          ${rest.length ? `<h4>${drop ? "What stays in the patch" : "Already in your choices"}: ${plural(rest.length, "record", "records")}</h4>${rest.map(rec).join("")}` : ""}</div></details>`}
      ${skipped ? `<h4>Not in the patch</h4><ul class="small">${skipped}</ul>` : ""}
      ${notes.filter((t) => !RERUN.test(t)).map((t) => `<p class="small">${esc(t)}</p>`).join("")}${rerun(notes) ? `<p class="small">${rerun(notes).short}</p>` : ""}
      ${stop ? "" : `<p class="small muted">Mod Organizer 2 and the game must be closed. If your mod list changed since this preview, Concord writes nothing and asks you to look again.</p>`}` };
  }

  function notChecked() {
    const s = M.summary || {}, bad = s.not_checked || [], groups = s.mod_group_problems || [];
    return `${bad.length ? `<section class="panel fixfirst"><h3>Not checked: ${plural(bad.length, "plugin", "plugins")}</h3><p class="small">Concord could not read these, so clashes with them are missing above.</p>
        <ul>${bad.map((p) => `<li><b>${esc(p.plugin)}</b>${p.mod ? ` <span class="small muted">from ${esc(p.mod)}</span>` : ""}<div class="small">${p.records ? `${plural(p.records, "record", "records")}: ` : ""}${esc(p.why)}</div></li>`).join("")}</ul></section>` : ""}
      ${groups.length ? `<section class="panel"><h3>ModGroup files with a mistake</h3><p class="small">These lines were left out.</p><ul>${groups.map((g) => `<li class="small">${esc(g)}</li>`).join("")}</ul></section>` : ""}`;
  }

  const CAN = `<p class="small muted rc-can"><b>What Concord can put back:</b> people (also their list of daily routines), things that stand somewhere, items, clothes of people, and what is found in chests. <b>What it cannot:</b> what people do inside a daily routine, quests, scenes, dialogue, scripts, walking paths, settings of a place, magic and perks. For those you need a patch made for both mods. Look for one on Nexus. <b>The ground</b> has its own page: <a href="#card/landback">Put lost land back</a>.</p>`;
  const inner = () => `${patchPanel(M.status || {})}${banners()}${picker()}
      ${M.unread.length && !M.reading ? `<div class="panel"><b>Not read yet:</b> ${esc(M.unread.join(", "))}</div>` : ""}
      ${sections()}${M.mods.length ? CAN : ""}${notChecked()}
      <footer class="small muted rc-end"><p>This page reads your plugins as they lie on the disk. Changes made while the game runs, by SkyPatcher or SPID for example, are not seen here.</p><p>${CREDIT}</p></footer>`;

  async function page(ctx, parts) {
    M = await load(ctx, parts[2]);
    if (ui.pick && ui.shown !== M.names.join("|")) ui.pick = null;
    ui.shown = M.names.join("|");
    return `<div class="crumbs"><a href="#home">Home</a> &rsaquo; Record clashes</div>
      <h1>Record clashes</h1>
      <p class="rc-lead">Every chair, person and sword in the game has its own entry, a &#8220;record&#8221;. When two mods change the same one, for example the same chair in an inn, Skyrim uses only the mod that is loaded later. This page shows what your mod lost that way. Many of these things Concord can put back for you.</p>
      <div id="rc">${inner()}</div>`;
  }

  // ---------- by hand ----------
  function bind(root, ctx) {
    const box = $("#rc", root), main = $("#main");
    if (!box) return null;
    const live = () => box.isConnected;
    const byKey = (k) => [...box.querySelectorAll("[data-k]")].find((e) => e.dataset.k === k);
    const refocus = () => { const e = ui.focus && byKey(ui.focus); if (e && !e.disabled) e.focus({ preventScroll: true }); };
    const draw = () => { if (!live()) return; const el = document.activeElement, pos = el && el.id === "rc-search" ? el.selectionStart : null, had = el && box.contains(el);
      box.innerHTML = inner(); if (had) refocus(); const s = $("#rc-search", box); if (pos != null && s && document.activeElement === s) s.setSelectionRange(pos, pos); };

    box.addEventListener("focusin", (e) => { const k = e.target.closest("[data-k]"); ui.focus = k ? k.dataset.k : null; });
    if (main) { if (ui.scroll) main.scrollTop = ui.scroll; main.addEventListener("scroll", () => { ui.scroll = main.scrollTop; }); }
    if (ui.focus && (!document.activeElement || document.activeElement === document.body || document.activeElement.id === "main" || document.activeElement.classList.contains("content"))) refocus();

    const read = (names) => { ui.picker = false; return F.runRead(ctx, `Record clashes: ${names.join(", ")}`, ["clashes", "read", "--mod", names.join(";")]).then(async (id) => { if (id && live()) { M.reading = { title: `Record clashes: ${names.join(", ")}` }; M.failed = null; draw(); } }); };

    box.addEventListener("input", (e) => { if (e.target.id !== "rc-search") return; ui.search = e.target.value; $("#rc-list", box).innerHTML = pickList(M.all || [], ui.pick); });
    box.addEventListener("keydown", (e) => { if (e.key === "Enter" && e.target.id === "rc-search") { const l = box.querySelectorAll("[data-rc-pick]"); if (l.length === 1) l[0].click(); } });
    box.addEventListener("change", (e) => { const m = e.target.dataset.rcPick; if (m == null) return; if (e.target.checked) ui.pick.add(m); else ui.pick.delete(m); draw(); });
    box.addEventListener("click", (e) => {
      const b = e.target.closest("[data-rc]");
      if (!b || b.disabled) return;
      const d = b.dataset;
      if (d.k) ui.focus = d.k;
      if (d.rc === "toggle") { ui.open[d.id] = b.getAttribute("aria-expanded") !== "true"; draw(); }
      else if (d.rc === "more") { ui.more[d.id] = Number(d.from) + Number(d.step); const all = [...box.querySelectorAll("button")], next = all.indexOf(b); draw(); if (!byKey(d.k)) { const now = [...box.querySelectorAll("button")]; if (now[next]) now[next].focus({ preventScroll: true }); } }
      else if (d.rc === "picker") { ui.picker = b.getAttribute("aria-expanded") !== "true"; draw(); if (ui.picker) $("#rc-search", box).focus(); }
      else if (d.rc === "unpick") { ui.pick.delete(d.mod); draw(); const p = byKey("picker"); if (p) p.focus({ preventScroll: true }); }
      else if (d.rc === "read") read(M.names);
      else if (d.rc === "show") show([...ui.pick]);
      else if (d.rc === "other") show([d.mod]);
      else if (d.rc === "answer" && d.value === "mine") put(d, b.getAttribute("aria-pressed") === "true");
      else if (d.rc === "answer") say(d);
      else if (d.rc === "drop") put(d, true);
      else if (d.rc === "remake") fix([], null, false);
      else if (d.rc === "undo") undo(d.id, d.plugin, true);
      else if (d.rc === "status") status();
    });

    function show(names) {
      const known = new Set(((!M.old && M.summary && M.summary.mods) || []).map((m) => m.mod)), todo = names.some((x) => !known.has(x));
      const to = `${ROUTE}/${encodeURIComponent(names.join("|"))}`;
      ui.picker = false; ui.search = "";
      if (todo) read(names).then(() => { if (location.hash !== to) location.hash = to; });
      else if (location.hash !== to) location.hash = to;
    }

    // an answer shows at once and is written behind it, one after the other; a refused one goes back
    function say(d) {
      const card = M.mods.find((m) => m.mod === d.mod).cards.find((c) => c.id === d.card);
      const rows = rowsIn(d.mod, card).filter((r) => (!d.record || r.id === d.record) && !isMine(d.mod, card, r));
      if (!rows.length) { F.toast("The records of this card are not in the file. Check again first."); return; }
      const clear = (d.record ? answer(d.mod, card, rows[0]).value : cardAnswer(d.mod, card).value) === d.value, before = rows.map((r) => [answerId(d.mod, card, r), M.answers.get(answerId(d.mod, card, r))]);
      const sent = { items: rows.map((r) => { const id = answerId(d.mod, card, r); return [id, clear ? null : { id, value: d.value, now: r.fingerprint, card: card.id }]; }) };
      lay(M.answers, sent);
      pending.add(sent);
      ui.touched.add(`${d.mod}¦${card.id}`);
      draw();
      const args = ["clashes", "decide", clear ? "clear" : d.value, "--mod", d.mod].concat(d.record ? ["--record", d.record, "--card", d.card] : ["--card", d.card]);
      queue = queue.then(() => F.write(ctx, clear ? "Take the answer back" : d.value === "fine" ? "Leave it as it is" : "Ask me later", args, { id: "clashes-decide", label: `Record clashes: ${card.plugin}` })).catch(() => null).then((j) => {
        pending.delete(sent);
        if (j && j.state === "done") return;
        sent.refused = true;
        before.forEach(([id, old]) => { if (old) M.answers.set(id, old); else M.answers.delete(id); });
        F.toast(`&#x2716; Your answer was not saved.${j && j.error && j.error.first_line ? " " + F.lineHtml(j.error.first_line) : ""}`);
        draw();
      });
    }

    // "Put it back", or taking it back
    function put(d, drop) {
      const card = M.mods.find((m) => m.mod === d.mod).cards.find((c) => c.id === d.card), rows = rowsIn(d.mod, card).filter((r) => !d.record || r.id === d.record);
      ui.touched.add(`${d.mod}¦${card.id}`);
      return fix(["--mod", d.mod, "--card", d.card].concat(d.record ? ["--record", d.record] : [], drop ? ["--drop"] : []), { mod: d.mod, ids: rows.map((r) => r.id) }, drop, () => put(d, true));
    }

    // one at a time, after the answers that are still being saved; the page is read again when it ends
    async function alone(work) {
      if (ui.busy) return;
      ui.busy = true; draw();
      let then = null;
      try { await queue; then = await work(); }
      catch (e) { F.toast(`&#x2716; ${esc((e && e.message) || e)}`); }
      finally { ui.busy = false; if (F.ctx && F.ctx.rerender) await F.ctx.rerender(); else draw(); }
      if (typeof then === "function") return then();
    }

    const buttonsOf = (no, yes) => `<div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${no}</button>${yes ? `<button class="btn primary" data-close="ok">${yes}</button>` : ""}</div>`;
    const fix = (what, asked, drop, takeBack) => alone(async () => {
      const args = ["clashes", "fix"].concat(what), name = "Your patch";
      const id = await F.runRead(ctx, `${name}: preview`, args.concat(["--json"]), { id: "clashes-fix", say: "it opens here when it is ready." });
      if (!id) return;
      const p = await F.ended(ctx, id), v = (F.lastJson(p.stdout) || {}).preview;
      if (!v) { F.toast(`&#x2716; ${F.lineHtml((p.error && p.error.first_line) || "Concord could not make the preview.")}`); return; }
      const d = dialog(v, asked, drop);
      // a preview that waited for a check may end while another page is open: it opens when the person comes back
      let ok = null, at;
      do {
        if (ui.away) { F.toast("&#x2714; Your preview is ready. Open Record clashes to read it."); await new Promise((r) => { ui.back = r; }); }
        at = ui.leaves;
        ok = await ctx.openModal(d.html + buttonsOf(d.ok ? "Cancel" : "Close", !d.ok ? "" : drop ? "Take it back" : "Write the patch"));
      } while (ok == null && ui.leaves !== at);
      if (ok !== "ok" || !d.ok) return;
      const j = await F.write(ctx, drop ? "Take it back" : name, args.concat(["--yes", "--json"]), { id: "clashes-fix", label: name });
      const r = (j && F.lastJson(j.stdout)) || {}, s = r.session;
      if (j && j.state === "done" && s && !drop) {
        const on = !!(M.status && M.status.patch && M.status.patch.on);
        // the card behind the window says "Put back" already
        if (F.ctx && F.ctx.rerender) await F.ctx.rerender();
        const said = await ctx.openModal(`<h2 id="modal-title">&#x2714; ${"Your patch is written"}</h2>
          ${on ? `<p>Your patch is turned on already, so the game uses it at the next start.</p>` : `<p><b>Now turn it on.</b> Until then nothing changes in the game.</p>${turnOn(String(s.mod_dir || "").split("\\").pop(), s.plugin, d.notes)}`}
          <details class="rc-more"><summary>${DETAILS}</summary><div class="logtail" data-result>${[`${s.plugin}: ${plural(s.edits, "value", "values")} in ${plural(s.records, "record", "records")}.`].concat((s.read_back || []).slice(0, 8).map((l) => "read back: " + l)).map(esc).join("\n")}</div>
            <p class="small"><a href="#history/entry/${encodeURIComponent(s.ledger_id || "")}" data-close="history" data-ledger-link="${esc(s.ledger_id || "")}">Written down in History</a></p></details>
          <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn" data-close="undo">${asked ? "Undo this" : "Undo"}</button><button class="btn primary" id="no" data-close>Close</button></div>`, null, true);
        if (said === "undo") return () => asked ? takeBack() : undo(s.id, s.plugin);
        return;
      }
      await F.result(ctx, drop ? "Take it back" : "Put it back", j, {
        lines: s ? [`${plural(s.records, "thing", "things")} left in your patch.`]
          : r.removed ? ["Nothing is left to put back, so the patch is out of your mods. Concord keeps a copy in its backups."] : r.applied ? ["The answer is taken back. No patch was in place."] : undefined,
        ledger: s ? s.ledger_id : r.applied && !r.removed ? false : undefined,
        next: s ? `${F.MO2_SHOW} and turn the patch's mod on. Keep it below all other mods, and its plugin last, but before DynDOLOD.esp and Occlusion.esp if you have them.` : r.removed ? `${F.MO2_SHOW}: the patch is gone from its lists.` : "" });
    });

    // all: every write of the patch, else only the last one, and the one before it comes back
    const undo = (id, plugin, all) => alone(async () => {
      const args = ["xfix", "undo", id].concat(all ? ["--all"] : []);
      const r = await ctx.adapter.call(args).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" })), can = r.exit_code === 0;
      const said = String(r.stdout || "").split(/\r?\n/).filter((l) => l.trim() && !/^\s*run it:/.test(l));
      const ok = await ctx.openModal(`<h2 id="modal-title">${all ? "Undo your patch?" : "Undo the last write?"}</h2>
        ${can ? `<ul class="small">${said.map((l) => `<li>${esc(l)}</li>`).join("")}</ul><p class="small">${all ? "This takes back every write of your patch. The game then uses the other mods again, as before. Your answers stay." : "This takes back only what you wrote just now. If you had a patch before that, it comes back."} &#8220;Make the patch&#8221; on this page writes it again.</p>` : `<div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(r) || "Concord cannot undo this patch.")}</p></div>`}
        <p class="small muted">Nothing is deleted. Mod Organizer 2 and the game must be closed.</p>
        ${buttonsOf(can ? "Cancel" : "Close", can ? "Undo it" : "")}`);
      if (ok !== "ok" || !can) return;
      const j = await F.write(ctx, `Undo ${plugin}`, args.concat("--apply"), { id: "clashes-fix" });
      await F.result(ctx, `Undo ${plugin}`, j, { next: `${F.MO2_SHOW}: it shows the mods as they are now.`, undo: "press &#8220;Make the patch&#8221; on this page." });
    });

    // behind the first drawing: is the answer still fresh, what runs, which mods can be picked
    const json = (r) => (r && r.exit_code === 0 ? F.lastJson(r.stdout) : null);
    function status() { return quiet(ctx.adapter.call(["clashes", "status", "--json"])).then((r) => { const s = json(r); if (s && live() && JSON.stringify(s) !== JSON.stringify(M.status)) { M.status = s; draw(); } }); }
    // the patch first: the list of mods is long, and the window runs one command at a time
    status().then(() => live() && quiet(F.cachedCall(ctx.adapter, ["clashes", "mods", "--json"])).then((r) => { const s = json(r); if (s && live() && JSON.stringify(s.mods) !== JSON.stringify(M.all)) { M.all = s.mods; draw(); } }));

    ui.away = false;
    if (ui.back) { const go = ui.back; ui.back = null; go(); }
    const off = C.util.onJob(ctx, (d) => { const j = d && d.job;
      const ahead = !j ? M.ahead : isAhead(j) ? j : M.ahead && M.ahead.id === j.id ? null : M.ahead;
      if ((ahead && ahead.id) !== (M.ahead && M.ahead.id)) { M.ahead = ahead; draw(); }
      if (j && j.state !== "running" && isRead(j) && live() && ctx.rerender) ctx.rerender(); });
    return () => { off(); if (!location.hash.startsWith(ROUTE)) { ui.leaves++; ui.away = true; ui.scroll = 0; ui.focus = null; ui.touched.clear(); ui.pick = null; } };
  }
  let queue = Promise.resolve();

  F.pages.push({ route: /^card\/recordclashes(\/|$)/, render: page, bind });
  F.forgets.push(() => F.recordclashes.forget());

  F.homeCards.push({
    id: "recordclashes", order: 61,
    async render(ctx) {
      const s = await quiet(ctx.adapter.read(SUMMARY)), mods = (s && s.mods) || [];
      const look = mods.reduce((k, m) => k + ((m.loses && m.loses.look) || 0), 0);
      const head = (kind, text) => `<div class="head"><span aria-hidden="true">&#x1F500;</span><h3>Record clashes</h3>${badge(kind, text)}</div>`;
      const foot = (t, go) => `<div class="foot"><span>${t}</span><span class="sp"></span><span class="go">${go} &#x2192;</span></div>`;
      if (!mods.length) return `<a class="card" href="${ROUTE}">${head("grey", "Not checked yet")}<div class="big">Which mod undoes a change of your mod?</div>
        <div class="small muted">Two mods can change the same chair, person or house. Pick a mod and see what it lost that way.</div>${foot("Reads only", "Pick a mod")}</a>`;
      return `<a class="card ${look ? "warn" : "good"}" href="${ROUTE}">${head(look ? "amber" : "green", look ? "Look at this" : "Nothing to do")}<div class="big">${look ? `${plural(look, "change", "changes")} got lost, probably by accident` : `Nothing got lost by accident in ${plural(mods.length, "mod", "mods")}`}</div>
        <div class="small muted">${esc(mods.slice(0, 3).map((m) => m.mod).join(", "))}${mods.length > 3 ? ` and ${n(mods.length - 3)} more` : ""}</div>${foot(esc(when(s.taken)), "Open")}</a>`;
    }
  });

  F.recordclashes = { ui, dialog, forget() { if (M) M.all = M.status = null; ui.pick = null; }, sort: (m, mod, side, tile) => { M = m; return sort(mod, side, tile, m.mods.find((x) => x.mod === mod).cards); }, load, inner: (m) => { M = m; return inner(); }, reset() { cache.clear(); M = null; Object.assign(ui, { open: {}, more: {}, touched: new Set(), pick: null, search: "", picker: null, focus: null, scroll: 0, busy: false }); } };
})(window.Concord);
