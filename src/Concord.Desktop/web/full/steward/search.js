// "Patch search" (SkySteward's patch search records, ported from SkySteward by Piranha91): for each pair of mods someone
// searched a patch for, what was searched, what was not, every candidate and who verified or rejected it, and whether
// "there is no patch" may be said. Reads decisions\patch-search\: the newest candidates-*.json (`patches candidates
// build`, kind patch-candidates) and each search folder's patch-search.json (`patches search`). The page searches a
// pair itself (searchForm, pairSearch: catalog add, patches search, patches candidates build) and notes your verdict (markCand).
// 0.2.0: "Ask Nexus" (lane wham021): the two Nexus lookups built into Concord (method from WHAM nexus-api-tool by Cecell):
// which Nexus archives hold a file of an exact name (concord nexus find-file), and which mods declare a requirement on a
// mod (concord nexus dependents), from a box or from a page row. Each answer is a record in decisions\patch-search\wham
// (the same record patch search reads); the page lists them with their links, date and what was not covered. Asking goes
// through the window's Internet question. With Internet = Never the saved answer opens; without one the page says that the
// lookup needs the Internet setting and runs nothing (B3).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, plural, cmd } = C.util;
  const ST = () => F.steward;
  const DIR = "decisions\\patch-search";
  const STATUS = { candidate: ["amber", "Candidate"], verified: ["green", "Verified"], rejected: ["grey", "Rejected"] };
  const FOUND = { "nexus-catalogue": "saved Nexus pages", "local-masters": "a plugin on this PC", "download-archives": "your downloads", "installer-options": "an installer option", wham: "Nexus archive search", manual: "by hand" };
  const LOOKUPS = DIR + "\\wham";
  const NATIVE = "Concord (from WHAM's method)";
  const NEXUS = "https://www.nexusmods.com/skyrimspecialedition/mods/";

  // ---------- Ask Nexus: the two lookups (WHAM's method, built into Concord) ----------
  // every saved answer, newest first; one per question (the newest), with how many earlier answers it has
  async function lookups(a) {
    const out = [], errors = [];
    for (const f of await ST().files(a, LOOKUPS, /\.json$/i)) {
      const r = await ST().read(a, f);
      if (r.error) { errors.push(r.error); continue; }
      const d = r.data;
      if (d && d.query && d.coverage && Array.isArray(d.candidates)) out.push(Object.assign({ file: f }, d));
    }
    const key = (d) => d.query.command === "search-files" ? "f|" + String(d.query.name || "").toLowerCase() : "d|" + d.query.modId;
    out.sort((x, y) => String(y.createdUtc || "").localeCompare(String(x.createdUtc || "")));
    const seen = new Map();
    for (const d of out) { if (seen.has(key(d))) seen.get(key(d)).earlier++; else seen.set(key(d), Object.assign(d, { earlier: 0 })); }
    return { list: [...seen.values()], errors };
  }
  const fileName = (s) => typeof s === "string" && s.trim() === s && s.length > 0 && !/[\\/*?\x00-\x1f]/.test(s) && !s.startsWith("-");
  const modNumber = (s) => /^[1-9]\d{0,9}$/.test(String(s).trim());
  const findArgs = (name) => ["nexus", "find-file", name];
  const MORE = 25; // --max-pages, 200 rows each: up to 5,000 pages, about five minutes at one request per three seconds
  const needArgs = (id, more) => ["nexus", "dependents", String(id), ...(more ? ["--max-pages", String(MORE)] : [])];
  const whoNeeds = (id) => `<button class="btn ghost small" data-lookup="dependents" data-mod="${esc(String(id))}" title="Ask Nexus which mods declare a requirement on this mod">Who needs this mod</button>`;
  const asked = (d) => d.query.command === "search-files" ? `Archives holding ${d.query.name}` : `Mods that need ${d.requiredMod && d.requiredMod.name ? d.requiredMod.name + " (Nexus " + d.query.modId + ")" : "Nexus mod " + d.query.modId}`;
  const day = (iso) => (C.util.when ? C.util.when(iso) : iso);

  function lookupRow(d, c) {
    const page = ST().page(c.modId, c.name || `Nexus page ${c.modId}`);
    if (d.query.command === "search-files")
      return `<tr><td>${page}</td><td class="small">${C.util.ext(`${NEXUS}${c.modId}?tab=files&file_id=${c.fileId}`, `file ${c.fileId}`)}</td><td class="small mono">${esc(c.path || "")}</td><td>${whoNeeds(c.modId)}</td></tr>`;
    return `<tr><td>${page}</td><td class="small">${c.notes ? esc(c.notes) : ""}</td><td>${whoNeeds(c.modId)}</td></tr>`;
  }

  function lookupPanel(d, open) {
    const cov = d.coverage || {}, cs = d.candidates || [], files = d.query.command === "search-files";
    const unread = (cov.unreadSources || []).map((u) => u.why).filter(Boolean);
    const cut = !files && unread.some((w) => /--max-pages/.test(w)), more = cut && (d.query.maxPages || 5) < MORE;
    const who = d.provider === NATIVE ? "Concord asked Nexus" : "WHAM's own program asked Nexus";
    const head = cov.complete ? badge("green", "Everything searched") : badge("amber", "Not everything searched");
    return `<details class="item" data-lookup-answer="${esc(files ? "find-file" : "dependents")}"${open ? " open" : ""}><summary><span class="t">${esc(asked(d))}: ${plural((d.pageIds || []).length, "page")}</span>
        <span class="small muted">${esc(who)} ${esc(day(d.createdUtc))}${d.earlier ? `, ${plural(d.earlier, "earlier answer")} kept` : ""}</span> ${head}</summary><div class="body">
      ${cs.length ? `<table><thead><tr>${files ? "<th>Nexus page</th><th>File</th><th>Inside the archive</th><th></th>" : "<th>Nexus page</th><th>Its note on the requirement</th><th></th>"}</tr></thead>
        <tbody>${cs.slice(0, 200).map((c) => lookupRow(d, c)).join("")}</tbody></table>${cs.length > 200 ? `<p class="small muted">${plural(cs.length - 200, "more row")} in the saved answer.</p>` : ""}`
        : `<p class="muted">${files ? "Concord found no download on Nexus with a file of this name." : "No mod page on Nexus says it needs this mod."}</p>`}
      ${unread.length ? `<p class="small">${badge("amber", "Not read")} ${unread.map((w) => /--max-pages/.test(w) ? `Nexus lists more mods than this question read (${plural((d.query.maxPages || 5) * (d.query.pageSize || 200), "row")} at most)${more ? "" : "; there are more of them on Nexus"}` : esc(w)).join("; ")}.</p>` : ""}
      ${(cov.skipped || []).length ? `<p class="small muted">Left out: ${plural(cov.skipped.length, "page")} of another game.</p>` : ""}
      ${(cov.notCovered || []).length ? `<p class="small muted">Not covered: ${cov.notCovered.map(esc).join("; ")}.</p>` : ""}
      <p class="small muted">${esc(ST().CANDIDATE)}</p>
      <div class="row"><button class="btn ghost small" data-lookup="${files ? "find-file" : "dependents"}" ${files ? `data-name="${esc(d.query.name)}"` : `data-mod="${esc(String(d.query.modId))}"`}>&#x21BB; Ask again</button>
        ${more ? `<button class="btn ghost small" data-lookup="dependents" data-mod="${esc(String(d.query.modId))}" data-more="1" title="About five minutes: Concord asks Nexus once every three seconds">Ask for up to 5,000</button>` : ""}
        <button class="btn ghost small" data-act="report" data-path="${esc(d.file)}">The saved answer</button></div></div></details>`;
  }

  // the question asked last from here: its box keeps the text, its saved answer opens, and a refusal is said in the panel
  let last = null;   // { kind, value, note }
  const same = (d, q) => q.kind === "find-file" ? d.query.command === "search-files" && String(d.query.name || "").toLowerCase() === String(q.value).toLowerCase()
    : d.query.command === "dependents" && String(d.query.modId) === String(q.value).trim();
  const box = (kind) => last && last.kind === kind ? ` value="${esc(String(last.value))}"` : "";

  function askPanel(l) {
    const at = last ? Math.max(0, l.list.findIndex((d) => same(d, last))) : 0;
    const said = last && last.note ? `<p class="small" role="alert" data-part="lookup-note">${badge("amber", "Not asked")} ${last.note}</p>`
      : ST().refusedNote("Nexus:", l.list.length ? "The saved answers below are from before." : "");
    return `<div class="panel" data-part="ask-nexus"><h3>Ask Nexus</h3>
      <p>Two lookups Concord does itself, no extra download (the method of WHAM nexus-api-tool by Cecell). Each answer is kept here with its date.</p>
      <div class="row"><label for="lookup-file">Archives holding a file named exactly</label>
        <input id="lookup-file" type="text" class="mono" size="44" placeholder="Northern Roads - JKs Windhelm Outskirts patch.esp" data-lookup-input="find-file"${box("find-file")}>
        <button class="btn primary" data-lookup="find-file">Find on Nexus</button></div>
      <div class="row b-mt4"><label for="lookup-mod">Mods that need the Nexus mod number</label>
        <input id="lookup-mod" type="text" size="10" inputmode="numeric" placeholder="12604" data-lookup-input="dependents"${box("dependents")}>
        <button class="btn" data-lookup="dependents">Who needs this mod</button></div>
      ${said}
      <p class="small muted">What is sent: only the file name or the mod number you typed, to api.nexusmods.com, without an account or key, a few requests 3 seconds apart. Internet set to Ask: the window asks you first. Never: nothing is asked; the answer saved before opens with its date, and without one the lookup needs the Internet setting.</p>
      ${l.errors.map(ST().errorPanel).join("")}
      ${l.list.length ? `<h4>Saved answers (${l.list.length})</h4>${l.list.map((d, i) => lookupPanel(d, i === at)).join("")}` : `<p class="muted small">No Nexus lookup saved for this list yet.</p>`}
      <p class="small muted">Not everything can be found: a name spelled another way, or a mod whose author did not write down what it needs.</p></div>`;
  }

  const KINDS = ["find-file", "dependents"];
  // the buttons: from the boxes or from a page row; the plan goes through the window's Internet question (F.start)
  async function ask(kind, value, more) {
    const ctx = F.ctx;
    if (!ctx || !KINDS.includes(kind)) return;
    if (kind === "find-file" && !fileName(value)) { F.toast("&#x2716; Type the exact file name: no folder, no * or ?."); return; }
    if (kind !== "find-file" && !modNumber(value)) { F.toast("&#x2716; Type the Nexus mod number (the number in the page's address)."); return; }
    const args = kind === "find-file" ? findArgs(value) : needArgs(String(value).trim(), more);
    const title = kind === "find-file" ? `Nexus: archives holding ${value}` : `Nexus: who needs mod ${String(value).trim()}`;
    last = { kind, value, note: null };
    const again = () => { if (ctx.rerender) ctx.rerender(); };
    // Internet = Never and no saved answer: nothing Concord could run would answer, so nothing runs and the page says why
    const set = await ctx.adapter.settings().catch(() => ({}));
    if (set.internet === "never" && !(await lookups(ctx.adapter)).list.some((d) => same(d, last))) {
      last.note = `${C.errors.explain({ error_key: "offline-no-answer" }).body} Internet is set to Never now.`;
      F.toast(`${esc(title)}: ${last.note}`);
      return again();
    }
    await ST().runSteps(ctx, title, [args], again);
  }
  if (typeof document !== "undefined" && document.addEventListener) {
    document.addEventListener("click", (e) => {
      const b = e.target && e.target.closest ? e.target.closest("[data-lookup]") : null;
      // only the two lookups' own buttons: another page's element with this attribute is not ours (B4: Which mod wins' form)
      if (!b || !KINDS.includes(b.dataset.lookup)) return;
      e.preventDefault();
      const kind = b.dataset.lookup;
      const box = document.querySelector(`[data-lookup-input="${kind}"]`);
      const value = kind === "find-file" ? (b.dataset.name != null ? b.dataset.name : box && box.value.trim()) : (b.dataset.mod != null ? b.dataset.mod : box && box.value.trim());
      ask(kind, value || "", b.dataset.more === "1");
    });
    document.addEventListener("keydown", (e) => {
      const box = e.target && e.target.closest ? e.target.closest("[data-lookup-input]") : null;
      if (!box || e.key !== "Enter" || !KINDS.includes(box.dataset.lookupInput)) return;
      e.preventDefault();
      ask(box.dataset.lookupInput, box.value.trim());
    });
  }
  F.stewardLookup = { lookups, findArgs, needArgs, fileName, modNumber, ask };

  async function load(a) {
    const out = { record: null, searches: [], errors: [] };
    const file = await ST().newest(a, DIR, /^candidates-.*\.json$/i);
    if (file) { const r = await ST().read(a, file); if (r.error) out.errors.push(r.error); else out.record = r.data && Object.assign({ file }, r.data); }
    for (const f of await ST().folders(a, DIR)) {
      if (f.toLowerCase() === "wham") continue;
      const r = await ST().read(a, `${DIR}\\${f}\\patch-search.json`);
      if (r.error) out.errors.push(r.error); else if (r.data) out.searches.push(Object.assign({ folder: f }, r.data));
    }
    return out;
  }
  const pairs = (s) => (s.record && s.record.pairs) || [];
  const searchedPairs = (s) => s.searches.flatMap((x) => (x.pairs || []).map((p) => Object.assign({ folder: x.folder, created: x.createdUtc }, p)));

  F.homeCards.push({
    id: "steward-search", order: 84,
    async render(ctx) {
      const s = await load(ctx.adapter);
      const base = { href: "card/search", icon: "&#x1F50E;", title: "Patch search" };
      if (s.errors.length && !s.record && !s.searches.length) return ST().failed(base, s.errors[0]);
      const ps = pairs(s), sp = searchedPairs(s);
      if (!ps.length && !sp.length) {
        const set = await ctx.adapter.settings().catch(() => ({}));
        if (set.mode === "solo") return ST().notYet(Object.assign(base, { tag: badge("grey", "No searches yet"), big: "No patch search is recorded for this list yet.", small: "Open the card, name two plugins, and Concord searches their Nexus pages for a patch." }));
        return ST().notYet(Object.assign(base, { tag: badge("grey", "No searches yet"), big: "No patch search is recorded for this list yet.", small: "When your AI app looks for a patch of two mods, the search and what it found are kept here." }));
      }
      const cands = ps.flatMap((p) => p.candidates || []);
      const open = cands.filter((c) => c.status === "candidate").length;
      const noPatch = sp.filter((p) => p.absence && p.absence.claimable).length;
      return ST().card(Object.assign(base, {
        kind: open ? "warn" : "good", tag: open ? badge("amber", plural(open, "candidate") + " to check") : badge("green", "Nothing open"),
        big: `${plural(Math.max(ps.length, sp.length), "pair")} searched, ${plural(cands.length, "candidate")} found.`,
        small: noPatch ? `${plural(noPatch, "pair")} where Concord may say there is no patch.` : "For no pair may Concord say there is no patch yet: some sources were not read.",
        foot: "Recorded searches",
      }));
    }
  });

  // a candidate the user looked at: their verdict goes into a new candidates record (patches candidates mark)
  const judge = (c, p) => !p || c.status !== "candidate" ? "" : `<div class="row b-mt4">${[["verified", "It fits"], ["rejected", "Not a patch for these"]].map(([s, t]) =>
    `<button class="btn ghost small" data-cand="${s}" data-file="${esc(c.file)}" data-a="${esc(p.pair[0])}" data-b="${esc(p.pair[1])}" data-page="${esc(String((c.where || {}).pageId || ""))}">${t}</button>`).join("")}</div>`;
  function cand(c, p) {
    const w = c.where || {};
    const at = w.pageId ? ST().page(w.pageId, `page ${w.pageId}${w.fileId ? ", file " + w.fileId : ""}`) + " " + whoNeeds(w.pageId) : esc(w.path || w.archive || w.mod || "");
    return `<tr><td><b>${esc(c.file)}</b></td><td>${badge((STATUS[c.status] || ["grey"])[0], (STATUS[c.status] || [0, c.status])[1])}${c.verification ? `<div class="small muted">${esc([c.verification.by, c.verification.what, c.verification.date].filter(Boolean).join(", "))}</div>` : ""}${judge(c, p)}</td>
      <td class="small">${esc(FOUND[c.foundBy] || c.foundBy || "")}</td><td class="small">${at}</td></tr>`;
  }

  function pairPanel(p, search, recorded) {
    const cs = p.candidates || [];
    const ab = search && search.absence;
    return `<div class="panel" data-pair><h3>${(p.pair || []).map(esc).join(" + ")}</h3>
      ${ab ? `<p>${ab.claimable ? badge("green", "There is no patch") : badge("amber", "There may still be a patch")} <span class="small">${esc(ab.why || "")}</span></p>` : ""}
      ${cs.length ? `<table><thead><tr><th>Candidate</th><th>State</th><th>Found in</th><th>Where</th></tr></thead><tbody>${cs.map((c) => cand(c, recorded && p)).join("")}</tbody></table>
        <p class="small muted">${esc(p.candidateMeaning || F.steward.CANDIDATE)}</p>` : `<p class="muted">No patch found for these two mods yet.</p>`}
      ${(p.searches || []).length ? `<details class="item"><summary><span class="t">What was searched (${(p.searches || []).length})</span></summary><div class="body small"><ul>${p.searches.map((x) => `<li>${esc(x.what || x.kind)}${x.unreadSources ? ` ${badge("amber", plural(x.unreadSources, "source") + " not read")}` : ""}</li>`).join("")}</ul></div></details>` : ""}
      ${search ? `<details class="item"><summary><span class="t">The saved-pages search</span></summary><div class="body small">
        <p>${esc(search.result || "")}. ${plural((search.searchedPages || []).length, "page")} searched${search.oldestCheckedAt ? `, the oldest read ${esc(C.util.when ? C.util.when(search.oldestCheckedAt) : search.oldestCheckedAt)}` : ""}.</p>
        ${(search.unreadSources || []).length ? `<p>${badge("amber", "Not read")} ${search.unreadSources.map((u) => esc(u.what || u.modId || u.source || JSON.stringify(u))).join("; ")}</p>` : ""}
        ${(search.notCovered || []).length ? `<p class="muted">Not covered: ${search.notCovered.map(esc).join("; ")}</p>` : ""}</div></details>` : ""}</div>`;
  }

  // "Search for a patch": the two mods' Nexus pages saved (catalog add), the saved pages searched (patches search), the
  // candidates written down (patches candidates build)
  const mine = {};   // what was typed, kept when the page fills in again
  F.forgets.push(() => { last = null; Object.keys(mine).forEach((k) => delete mine[k]); });
  const pairRow = (k, label, plug, num, name) => `<div class="row b-mt4"><label class="small" for="ps-p${k}">${label}</label>
      <input id="ps-p${k}" data-ps="p${k}" type="text" size="28" data-names="plugin" autocomplete="off" placeholder="${plug}" value="${esc(mine["p" + k] || "")}" aria-label="${label}: its plugin">
      <input data-ps="m${k}" type="text" size="9" autocomplete="off" placeholder="${num}" value="${esc(mine["m" + k] || "")}" aria-label="${label}: its Nexus number or page address">
      <input data-ps="n${k}" type="text" size="24" data-names="mod" autocomplete="off" placeholder="${name}" value="${esc(mine["n" + k] || "")}" aria-label="${label}: its name"></div>`;
  const searchForm = () => `<div class="panel" data-part="patch-search"><h3>Search for a patch</h3>
      <p class="small">Name two mods: a plugin of each, the number in its Nexus page's address, and its name. Concord reads both pages and searches everything it has saved from Nexus for a file that fits both.</p>
      ${pairRow(1, "First mod", "First Mod.esp", "12345", "First Mod")}${pairRow(2, "Second mod", "Second Mod.esp", "67890", "Second Mod")}
      <div class="row b-mt4"><button class="btn primary" data-pair-search>Search</button><span class="small muted">What is sent to Nexus: the two numbers and their files' numbers, no account and no key.</span></div>
      <p class="small muted">For a patch already on this PC (in your other lists, your downloads or an installer option you skipped), open <a href="#card/patches">Patches you already have</a>.</p></div>`;

  async function pairSearch(ctx, root) {
    const v = (k) => root.querySelector(`[data-ps="${k}"]`).value.trim();
    ["p1", "m1", "n1", "p2", "m2", "n2"].forEach((k) => { mine[k] = v(k); });
    const two = [1, 2].map((k) => ({ plugin: v("p" + k), id: F.catalogPageId(v("m" + k)), name: v("n" + k).replace(/["=|]/g, " ").trim() }));
    for (const t of two) {
      if (!/^[^\\/:*?"<>|=]+\.(esp|esm|esl)$/i.test(t.plugin)) { F.toast("&#x2716; Name a plugin of each mod, ending in .esp, .esm or .esl."); return; }
      if (!t.id) { F.toast(`&#x2716; ${esc(t.plugin)}: type its Nexus number (the number after /mods/ in the page's address).`); return; }
      if (!t.name) { F.toast(`&#x2716; ${esc(t.plugin)}: type the mod's name as its page shows it.`); return; }
    }
    const search = ["patches", "search"].concat(two.flatMap((t) => ["--pair", `${t.plugin}=${t.id}=${t.name}`]));
    const off = (await ctx.adapter.settings().catch(() => ({}))).internet === "never";
    const yes = await ctx.openModal(`<h2 id="modal-title">Search for a patch of these two?</h2>
      <p><b>${esc(two[0].name)}</b> and <b>${esc(two[1].name)}</b>. ${off ? "Internet use is set to Never, so Concord only searches the pages it has saved before." : "Concord asks Nexus for the two pages (their numbers and their files' numbers, no account), keeps them on this PC, and searches its saved pages."}</p>
      <p class="small muted">The answer is kept in this list's notes. Nothing in your list changes. ${off ? "" : two.map((t) => cmd("catalog add " + t.id)).join("")}${cmd("patches search --pair ... --pair ...")}${cmd("patches candidates build")}</p>
      <div class="row end"><button class="btn ghost" id="no" data-close="">Cancel</button><button class="btn primary" data-close="ok">Search</button></div>`);
    if (yes !== "ok") return;
    let missed = "";
    for (const [title, args, need] of [["Read the page of " + two[0].name, ["catalog", "add", two[0].id]], ["Read the page of " + two[1].name, ["catalog", "add", two[1].id]],
      ["Search the saved pages", search, true], ["Write down what was found", ["patches", "candidates", "build"], true]]) {
      if (off && args[0] === "catalog") continue;
      const j = await F.write(ctx, title, args, off ? {} : { online: true });
      if (!j) return;
      const o = ST().outcome(j);
      if (o.ok) continue;
      if (need) { F.toast(`&#x2716; ${esc(title)}: ${F.lineHtml(o.line)}`); return; }
      missed = F.lineHtml(o.line);   // the search says itself which page it could not read
    }
    F.toast(missed ? `&#x26A0; Searched, but a page could not be read: ${missed}` : "&#x2714; Searched. What was found is on the card.");
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  async function markCand(ctx, b) {
    const s = await load(ctx.adapter), d = b.dataset, fits = d.cand === "verified";
    if (!s.record) return;
    let what = "";
    const yes = await ctx.openModal(`<h2 id="modal-title">${fits ? "This patch fits?" : "Not a patch for these two?"}</h2>
      <p><b>${esc(d.file)}</b> for ${esc(d.a)} and ${esc(d.b)}.</p>
      <label for="cdw">What you looked at</label><input id="cdw" type="text" maxlength="300" data-fs="width-100" placeholder="for example: its page names both mods and my versions">
      <p class="small muted">Written into this list's notes as a new file. Concord installs nothing.</p>
      <div class="row end"><button class="btn ghost" id="no" data-close="">Cancel</button><button class="btn primary" data-close="ok">Note it</button></div>`, (m) => {
      m.querySelector("#cdw").addEventListener("input", (e) => { what = e.target.value.trim(); });
    });
    if (yes !== "ok") return;
    if (!what || what.startsWith("--")) { F.toast("&#x2716; Say in a few words what you looked at. Nothing was written."); return; }
    const file = (await ST().root(ctx.adapter)) + "\\" + s.record.file;
    const j = await F.write(ctx, "Note a patch candidate", ["patches", "candidates", "mark", file, "--pair", d.a, d.b, "--file", d.file, "--status", d.cand,
      "--by", "you (Concord Desktop)", "--what", what, "--evidence", d.page ? "https://www.nexusmods.com/skyrimspecialedition/mods/" + d.page : file]);
    if (!j) return;
    const o = ST().outcome(j);
    F.toast(o.ok ? "&#x2714; Noted." : "&#x2716; Not noted: " + F.lineHtml(o.line));
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  function bind(root, ctx) {
    root.querySelectorAll("[data-pair-search]").forEach((b) => b.addEventListener("click", async () => {
      b.disabled = true;
      try { await pairSearch(ctx, root); } finally { b.disabled = false; }
    }));
    root.querySelectorAll("[data-cand]").forEach((b) => b.addEventListener("click", () => markCand(ctx, b)));
  }

  async function view(ctx) {
    const s = await load(ctx.adapter);
    const l = await lookups(ctx.adapter);
    // the note about Internet = Never goes once the setting is another one
    if (last && last.note && (await ctx.adapter.settings().catch(() => ({}))).internet !== "never") last.note = null;
    const ps = pairs(s), sp = searchedPairs(s);
    const key = (pr) => (pr || []).slice().sort().join("|").toLowerCase();
    const all = ps.map((p) => ({ p, search: sp.find((x) => key(x.pair) === key(p.pair)) }))
      .concat(sp.filter((x) => !ps.some((p) => key(p.pair) === key(x.pair))).map((x) => ({ p: { pair: x.pair, candidates: (x.hits || []).map((h) => ({ file: h.file, status: "candidate", foundBy: "nexus-catalogue", where: { pageId: h.pageId, fileId: h.fileId } })) }, search: x })));
    const what = `<p>Patches for two mods that clash: what was found, and where Concord looked. With Ask Nexus you can look up a file name, or the mods that need a mod.</p>`;
    const why = `<p>A patch can sit in a place nobody searched. This page says whether every place was looked at.</p>`;
    return F.detail({ title: "Patch search", what, why, report: s.record ? s.record.file : null,
      todo: `<p>${esc(ST().CANDIDATE)} Search a pair below, open the page of what was found, and note whether it fits. Your AI app can do the same.</p>`,
      copy: "Patch search (Concord):\n" + all.map(({ p, search }) => `- ${(p.pair || []).join(" + ")}: ${(p.candidates || []).length} candidate(s)${search && search.absence ? (search.absence.claimable ? ", no patch may be said" : ", no patch may not be said") : ""}`).join("\n"),
      body: `${searchForm()}${askPanel(l)}${s.errors.map(ST().errorPanel).join("")}
        ${all.length ? all.map(({ p, search }) => pairPanel(p, search, ps.includes(p))).join("") : `<div class="panel"><h3>No searches yet</h3><p class="muted">Each search and what it found is kept here.</p></div>`}
        ${ST().CREDIT}` });
  }

  F.pages.push({ route: /^card\/search(\/|$)/, render: view, bind });
})(window.Concord);
