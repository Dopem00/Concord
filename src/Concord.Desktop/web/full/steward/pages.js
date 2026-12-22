// "Saved Nexus pages" (SkySteward's Nexus page catalogue, ported from SkySteward by Piranha91): the pages Concord holds on
// this PC, how old each is, a search over them, and each page's history. The catalogue is one folder per Windows user,
// outside the list (`catalog where`), so the page reads it through the CLI: `catalog status | search | history --format
// json` ask nobody. Refresh (`catalog refresh stale`) asks Nexus: a write through the confirm dialog's token, and the
// window's Internet switch decides (Never: the button is off and says why).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, plural, n, cmd } = C.util;
  const ST = () => F.steward;
  const STATE = { fresh: ["green", "Fresh"], stale: ["amber", "Older than a day"], expired: ["amber", "Old"], failed: ["red", "Last refresh failed"], missing: ["grey", "Not held"], negative: ["grey", "Nexus had no page"] };
  const stateBadge = (s) => badge((STATE[s] || ["grey"])[0], (STATE[s] || [0, s || "unknown"])[1]);

  async function json(a, args) {
    const r = await a.call(args).catch((e) => ({ exit_code: -1, stderr: (e && e.message) || String(e) }));
    if (r.exit_code !== 0) return { error: F.firstLine(r) || `concord ${args.join(" ")} failed` };
    try { return { data: JSON.parse(r.stdout) }; } catch { return { error: "Concord's answer was not readable" }; }
  }
  const status = (a) => json(a, ["catalog", "status", "--format", "json"]);
  // "12345" or a page address (https://www.nexusmods.com/skyrimspecialedition/mods/12345?tab=files) -> "12345"; else null
  const pageId = (t) => { const s = String(t || "").trim(), m = /\/mods\/(\d+)/.exec(s); return m ? m[1] : /^\d{1,9}$/.test(s) ? s : null; };
  async function internetOff(a) { const s = await a.settings().catch(() => ({})); return s.internet === "never"; }

  F.homeCards.push({
    id: "steward-pages", order: 82,
    async render(ctx) {
      const base = { href: "card/pages", icon: "&#x1F4C4;", title: "Saved Nexus pages", run: "catalog status" };
      const r = await status(ctx.adapter);
      if (r.error) return ST().failed(base, r.error);
      const d = r.data, rows = d.pageRows || [];
      if (!d.pages) return ST().notYet(Object.assign(base, { tag: badge("grey", "None saved yet"), big: "No Nexus pages are saved on this PC yet.", small: "Save one on this card's page by its Nexus number, or let your AI app or the patch search save the pages they read." }));
      const old = rows.filter((p) => p.state !== "fresh");
      const off = await internetOff(ctx.adapter);
      return ST().card(Object.assign(base, {
        kind: old.length ? "warn" : "good", tag: old.length ? badge("amber", plural(old.length, "older page")) : badge("green", "All fresh"),
        big: `${plural(d.pages, "page")} with ${plural(d.files || 0, "file")} saved on this PC.`,
        small: old.length ? `${esc(old[0].name || "Page " + old[0].modId)} was read ${esc(old[0].age || "a while")} ago.` : "Every saved page was read in the last day.",
        foot: off ? "Internet is off: no refresh" : "Read offline; refresh asks Nexus",
      }));
    }
  });

  function rowHtml(p) {
    return `<tr><td><a href="#card/pages/${esc(p.modId)}">${esc(p.name || "(no name)")}</a></td><td class="mono small">${esc(p.modId)}</td><td>${stateBadge(p.state)}</td>
      <td class="small">${esc(p.age || "")}</td><td class="small">${n(p.files || 0)}</td><td class="small muted">${p.lastAttempt ? esc(p.lastAttempt.outcome || p.lastAttempt.state || JSON.stringify(p.lastAttempt)) : ""}</td></tr>`;
  }

  async function list(ctx, parts) {
    const a = ctx.adapter;
    const q = parts[2] === "search" && parts[3] ? decodeURIComponent(parts[3]) : "";
    const [r, off] = await Promise.all([status(a), internetOff(a)]);
    const what = `<p>Nexus pages Concord saved on this PC: each page's files, file lists and dates, as Concord read them. Searching them asks nobody.</p>`;
    const why = `<p>Research and the patch search read these pages again without asking Nexus each time. A page's age says how old the answer is.</p>`;
    if (r.error) return F.detail({ title: "Saved Nexus pages", args: ["catalog", "status", "--format", "json"], what, why, todo: "<p>Press Check again.</p>", body: ST().errorPanel(r.error) });
    const d = r.data, rows = d.pageRows || [];
    const refresh = off
      ? `<button class="btn" disabled>Refresh older pages</button><span class="small muted" role="status">Internet is set to Never in Settings, so Concord asks Nexus nothing. <a href="#settings">Settings</a></span>`
      : `<button class="btn" data-pages-refresh${rows.some((p) => p.state !== "fresh") ? "" : " disabled"}>Refresh older pages</button><span class="small muted">Asks Nexus again for the pages older than a day, a few at a time.</span>`;
    // a window-only user saves a page here (review C22: the cards that send people here were a dead end without an AI app)
    const add = `<form class="panel row" data-pages-add><label for="padd">Save a Nexus page</label><input id="padd" type="text" placeholder="its number, or the page's address" data-fs="width-220px"${off ? " disabled" : ""}>
        <button class="btn" type="submit"${off ? " disabled" : ""}>Save page</button><span class="small muted">${off ? `Internet is set to Never in Settings, so Concord asks Nexus nothing. <a href="#settings">Settings</a>` : "Asks Nexus once for that page's files and dates."}</span></form>`;
    let found = "";
    if (q) {
      const s = await json(a, ["catalog", "search", q, "--format", "json"]);
      found = s.error ? ST().errorPanel(s.error) : `<div class="panel" data-search-result><h3>${plural(s.data.total || 0, "match", "matches")} for &ldquo;${esc(q)}&rdquo;</h3>
        <p class="small muted">${esc(s.data.leadSentence || "A match is a lead, not a compatibility verdict.")}</p>
        ${(s.data.hits || []).length ? `<table><thead><tr><th>File</th><th>Page</th><th>Matched in</th></tr></thead><tbody>${s.data.hits.map((h) => `<tr><td><b>${esc((h.file || {}).name || "")}</b> <span class="small muted">${esc((h.file || {}).version || "")}</span></td><td>${ST().page(h.modId, h.pageName || "page " + h.modId)}</td><td class="small">${esc([...new Set((h.matches || []).map((m) => m.field))].join(", "))}</td></tr>`).join("")}</tbody></table>` : `<p class="muted">No saved page names a file like this.</p>`}
        ${((s.data.coverage || {}).notSearched || []).length ? `<p class="small">${badge("amber", "Not searched")} ${s.data.coverage.notSearched.map((x) => esc(x.modId || x)).join(", ")}</p>` : ""}
        <p class="small muted">${esc((s.data.coverage || {}).scopeNote || "")}</p></div>`;
    }
    return F.detail({ title: "Saved Nexus pages", args: ["catalog", "status", "--format", "json"], what, why,
      todo: `<p>Search them below. To read newer answers, refresh the older pages; Concord never refreshes on its own.</p>`,
      copy: `Saved Nexus pages (Concord): ${d.pages} page(s), ${d.files || 0} file(s).\n` + rows.map((p) => `- ${p.name} (${p.modId}): ${p.state}, ${p.age}`).join("\n"),
      body: `<div class="panel"><div class="row">${refresh}</div><p class="small muted mt6">Folder: <span class="mono">${esc(d.dir || "")}</span></p></div>
        ${add}
        <form class="panel row" data-pages-search><label for="pq">Search the saved pages</label><input id="pq" type="text" value="${esc(q)}" placeholder="a mod or file name" data-fs="width-220px"><button class="btn" type="submit">Search</button></form>
        ${found}
        <div class="panel"><h3>${plural(d.pages || 0, "saved page")}</h3>
          ${rows.length ? `<table><thead><tr><th>Page</th><th>Nexus id</th><th>State</th><th>Read</th><th>Files</th><th>Last try</th></tr></thead><tbody>${rows.map(rowHtml).join("")}</tbody></table>` : `<p class="muted">No pages saved yet. Save one above by its Nexus number, or let your AI app or the patch search save the pages they read.</p>`}
          <p class="small muted">${esc(d.scopeNote || "")}</p></div>${ST().CREDIT}` });
  }

  async function history(ctx, parts) {
    const id = parts[2];
    const r = await json(ctx.adapter, ["catalog", "history", id, "--format", "json"]);
    const crumbs = `<a href="#home">Home</a> &rsaquo; <a href="#card/pages">Saved Nexus pages</a>`;
    const what = `<p>Every time Concord read this page: what it saw then, and what changed since the read before.</p>`;
    const why = `<p>A change shows at the read that saw it, not when the author made it.</p>`;
    if (r.error) return F.detail({ crumbs, title: "Page " + id, args: ["catalog", "history", id, "--format", "json"], what, why, todo: "<p>Press Check again.</p>", body: ST().errorPanel(r.error) });
    const d = r.data;
    return F.detail({ crumbs, title: d.name || "Page " + id, args: ["catalog", "history", id, "--format", "json"], what, why,
      todo: `<p>Open the page on Nexus to read it whole: ${ST().page(d.modId, "Nexus page " + d.modId)}.</p>`,
      body: `<div class="panel">${stateBadge(d.state)} <span class="small muted">read ${esc(d.age || "")} ago, ${plural(d.events || 0, "read")}</span></div>
        <div class="panel"><table><thead><tr><th>When</th><th>What</th><th>File</th><th>Detail</th></tr></thead><tbody>${(d.history || []).map((h) => `<tr><td class="small">${esc(C.util.when ? C.util.when(h.at) : h.at)}</td><td>${esc(h.kind)}</td><td class="mono small">${esc(h.fileId || "")}</td><td class="small">${esc(h.detail || "")}</td></tr>`).join("")}</tbody></table>
        <p class="small muted">${esc(d.scopeNote || "")}</p></div>` });
  }

  // what an ended catalog add / refresh came to: the counts and the reason in the last line it prints (RefreshTally.Line).
  // null: an older Concord, or nothing had to be asked
  function result(j) {
    const m = (j.log || []).map((l) => /^result: (\d+) page\(s\) saved now, (\d+) already up to date, (\d+) not saved(?: \((.*)\))?$/.exec(String(l).trim())).filter(Boolean).pop();
    return m && { saved: Number(m[1]), left: Number(m[3]), why: m[4] || "" };
  }
  // the command's failure line without its own opening words: the toast says those itself
  const reason = (line) => F.lineHtml(String(line || "").replace(/^error:\s*/i, "").replace(/^nothing was saved:\s*/i, ""));

  function bind(root, ctx) {
    const f = root.querySelector("[data-pages-search]");
    if (f) f.addEventListener("submit", (e) => { e.preventDefault(); const q = root.querySelector("#pq").value.trim(); location.hash = q ? "#card/pages/search/" + encodeURIComponent(q) : "#card/pages"; });
    const fa = root.querySelector("[data-pages-add]");
    if (fa) fa.addEventListener("submit", async (e) => {
      e.preventDefault();
      const id = pageId(root.querySelector("#padd").value);
      if (!id) { F.toast("&#x2716; Type the page's Nexus number (the number after /mods/ in its address)."); return; }
      const yes = await ctx.openModal(`<h2 id="modal-title">Save Nexus page ${esc(id)}?</h2>
        <p>Concord asks Nexus once for page ${esc(id)}: its files, file lists and dates. What is sent: that number and its files' numbers (no account, no key). Concord keeps the answer in its saved pages folder on this PC.</p>
        <p class="small muted">Nothing in your list changes. ${cmd("catalog add " + id)}</p>
        <div class="row end"><button class="btn ghost" id="no" data-close="">Cancel</button><button class="btn primary" data-close="ok">Save page</button></div>`);
      if (yes !== "ok") return;
      const j = await F.write(ctx, "Save Nexus page " + id, ["catalog", "add", id], { online: true });
      if (!j) return;
      const o = ST().outcome(j), did = result(j);
      F.toast(o.ok && !(did && did.left) ? `&#x2714; Page ${esc(id)} is saved.` : "&#x2716; The page was not saved: " + reason(o.ok ? did.why : o.line));
    });
    const b = root.querySelector("[data-pages-refresh]");
    if (b) b.addEventListener("click", async () => {
      const yes = await ctx.openModal(`<h2 id="modal-title">Refresh the older saved pages?</h2>
        <p>Concord asks Nexus again for each saved page older than a day, a few at a time, and keeps what it read before beside the new answer.</p>
        <p class="small muted">Nothing in your list changes. ${cmd("catalog refresh stale")}</p>
        <div class="row end"><button class="btn ghost" id="no" data-close="">Cancel</button><button class="btn primary" data-close="ok">Refresh</button></div>`);
      if (yes !== "ok") return;
      const j = await F.write(ctx, "Refresh saved Nexus pages", ["catalog", "refresh", "stale"]);
      if (!j) return;
      const o = ST().outcome(j), did = result(j);
      const none = (j.log || []).some((l) => /found no stale page/.test(String(l)));
      if (!o.ok) F.toast((/nothing was saved:/.test(o.line) ? "&#x2716; No saved page was refreshed: " : "&#x2716; The refresh did not finish: ") + reason(o.line));
      else if (none) F.toast("&#x2714; No saved page is older than a day, so Nexus was not asked.");
      else if (did && did.left) F.toast(did.saved ? `&#x26A0; ${plural(did.saved, "saved page")} refreshed, ${did.left} not: ${reason(did.why)}` : "&#x2716; No saved page was refreshed: " + reason(did.why));
      else F.toast(did && did.saved ? `&#x2714; ${plural(did.saved, "saved page")} refreshed.` : "&#x2714; Saved pages refreshed.");
    });
  }

  F.catalogPageId = pageId;
  F.pages.push({ route: /^card\/pages\/search\//, render: list, bind });
  F.pages.push({ route: /^card\/pages\/\d+$/, render: history });
  F.pages.push({ route: /^card\/pages\/?$/, render: list, bind });
})(window.Concord);
