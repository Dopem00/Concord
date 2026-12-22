// "Author advice" (SkySteward's author reading, ported from SkySteward by Piranha91): what a mod author's own page says
// about load order, clashes and patches, read by your AI app and then checked by Concord: every quote must stand word for
// word on the saved page, and every name must match a plugin in your profile. Reads the reports `concord author verify`
// writes (report-<page>.json) in decisions\author-reading\<folder>\ (or one folder deeper), the place the research skill
// names. Read only, and labelled as the AI's reading: a checked quote shows the author wrote it, not that the advice is right.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, plural } = C.util;
  const ST = () => F.steward;
  const DIR = "decisions\\author-reading";
  const RES = { resolved: ["green", "Matches your profile"], "not-installed": ["grey", "Not in your profile"], "cannot-be-resolved": ["amber", "Could not match"], unresolved: ["amber", "Left open"] };
  const COND = { true: ["green", "Applies to you"], false: ["grey", "Does not apply"], unknown: ["amber", "Not known"] };

  async function load(a) {
    const out = { reports: [], errors: [] };
    for (const f of await ST().folders(a, DIR)) {
      const here = `${DIR}\\${f}`;
      const found = (await ST().files(a, here, /^report-.*\.json$/i));
      for (const sub of await ST().folders(a, here)) found.push(...await ST().files(a, `${here}\\${sub}`, /^report-.*\.json$/i));
      for (const file of found) {
        const r = await ST().read(a, file);
        if (r.error) out.errors.push(r.error); else if (r.data) out.reports.push(Object.assign({ file }, r.data));
      }
    }
    // the newest report per page (folder names carry the date; files sort by path)
    const by = new Map();
    out.reports.sort((x, y) => x.file.localeCompare(y.file)).forEach((r) => by.set(String(r.targetPageId), r));
    out.reports = [...by.values()];
    return out;
  }
  const pageName = (r) => ((r.pages || []).find((p) => String(p.pageId) === String(r.targetPageId)) || {}).name || "Page " + r.targetPageId;

  F.homeCards.push({
    id: "steward-author", order: 90,
    async render(ctx) {
      const a = ctx.adapter, s = await load(a);
      const base = { href: "card/author", icon: "&#x1F4AC;", title: "Author advice" };
      if (s.errors.length && !s.reports.length) return ST().failed(base, s.errors[0]);
      const set = await a.settings().catch(() => ({}));
      if (!s.reports.length) {
        if (set.mode === "solo") return ST().card(Object.assign(base, { kind: "gone", tag: badge("grey", "Needs your AI app"), big: "Needs your AI app to read the authors' pages.", small: "Concord checks every quote the AI brings back, word for word, but the reading itself is the AI's.", foot: "How you use Concord: Settings" }));
        return ST().notYet(Object.assign(base, { tag: badge("grey", "Nothing read yet"), big: "No author's page has been read for this list yet.", small: "Ask your AI app what a mod's author says about order, clashes or patches. Concord checks each quote." }));
      }
      const rules = s.reports.reduce((k, r) => k + (r.rules || []).length, 0), clashes = s.reports.reduce((k, r) => k + (r.clashes || []).length, 0);
      return ST().card(Object.assign(base, {
        kind: clashes ? "warn" : "", tag: badge("grey", "AI reading, quotes checked"),
        big: `${plural(s.reports.length, "author's page")} read: ${plural(rules, "order tip")}, ${plural(clashes, "clash", "clashes")} that apply to you.`,
        small: "Each quote was checked word for word against the saved page. Advice only: Concord changes no order.",
        foot: "From the authors' own pages",
      }));
    }
  });

  const quotes = (qs) => (qs || []).map((q) => `<blockquote class="small">&ldquo;${esc(q.quote || q.text || "")}&rdquo;</blockquote>`).join("");

  function report(r) {
    const notRead = (r.pages || []).filter((p) => p.reading !== "read");
    const open = (r.claims || []).filter((c) => !c.resolution || c.resolution.status !== "resolved" || (c.conditionResult && c.conditionResult.state === "unknown"));
    return `<div class="panel" data-report><h3>${esc(pageName(r))} ${badge("grey", r.label || "AI reading of the author's page")}</h3>
      <p class="small muted">${r.model ? `Read by ${esc(r.model)}. ` : ""}${esc(r.note || "")}</p>
      ${(r.rules || []).length ? `<h4>Order tips that apply to you</h4><table><thead><tr><th>Load</th><th>Before</th><th>Why, in the author's words</th></tr></thead><tbody>${r.rules.map((x) => `<tr><td><b>${esc(x.before)}</b></td><td><b>${esc(x.after)}</b></td><td class="small">${esc(x.reason || "")}<div class="muted">${esc((x.provenance || {}).note || "")}</div><div class="muted">${ST().page(r.targetPageId, "the author's page")}, read ${esc((x.provenance || {}).checked || "")}</div></td></tr>`).join("")}</tbody></table><p class="small muted">Advice, in relative order only. Concord never applies it to your list.</p>` : ""}
      ${(r.clashes || []).length ? `<h4>Clashes the author names</h4>${r.clashes.map((x) => `<div class="item"><b>${esc(x.symptom)}</b><div class="small">${esc(x.interpretation || "")}</div>${quotes(x.quotes)}</div>`).join("")}` : ""}
      ${!(r.rules || []).length && !(r.clashes || []).length ? `<p class="muted">No order tip or clash from this page applies to your profile.</p>` : ""}
      ${open.length ? `<details class="item"><summary><span class="t">${plural(open.length, "claim")} left open</span></summary><div class="body small">${open.map((c) => {
        const rs = RES[(c.resolution || {}).status] || RES.unresolved, cd = c.conditionResult ? COND[c.conditionResult.state] || COND.unknown : null;
        return `<div class="item"><b>${esc(c.interpretation || c.kind || "")}</b> ${badge(rs[0], rs[1])}${cd ? " " + badge(cd[0], cd[1]) : ""}<div class="muted">${esc((c.resolution || {}).reason || (c.conditionResult || {}).reason || "")}</div>${quotes(c.quotes)}</div>`; }).join("")}</div></details>` : ""}
      ${notRead.length ? `<p class="small">${badge("amber", "Not read")} ${notRead.map((p) => esc(p.name || "page " + p.pageId)).join(", ")}: what these pages say is unassessed, not empty.</p>` : ""}</div>`;
  }

  async function view(ctx) {
    const s = await load(ctx.adapter);
    const what = `<p>What mod authors say on their own pages about load order, clashes and patches. Your AI app reads the page; Concord checks every quote word for word against the saved page and every name against your profile.</p>`;
    const why = `<p>An author's own advice is often the only place a clash or an order need is written down.</p>`;
    const todo = `<p>A checked quote shows the author wrote it, not that the advice is right for you. Concord changes no order: these are tips for you to weigh.</p>`;
    return F.detail({ title: "Author advice", what, why, todo,
      copy: "Author advice (AI reading of the author's page, quotes checked by Concord):\n" + s.reports.map((r) => `- ${pageName(r)}: ${(r.rules || []).map((x) => x.before + " before " + x.after).join("; ") || "no order tip"}`).join("\n"),
      body: `${s.errors.map(ST().errorPanel).join("")}
        ${s.reports.length ? s.reports.map(report).join("") : `<div class="panel"><h3>Nothing read yet</h3><p class="muted">Ask your AI app what a mod's author says about order, clashes or patches. Its reading lands here once Concord has checked the quotes.</p></div>
          ${ST().noAi({ intro: "This card is the one part of Concord that needs an AI app: an AI reads the author's page and Concord checks every quote it brings back. Concord does not guess advice on its own.",
            window: `Without one, read the author's page yourself: <a href="#card/pages">Saved Nexus pages</a> saves a page on this PC by its Nexus number (that asks Nexus once), and <a href="#card/conflicts">Which mod wins</a> and the Plugin check show what each mod changes in your list.` })}`}
        ${ST().CREDIT}` });
  }

  F.pages.push({ route: /^card\/author(\/|$)/, render: view });
})(window.Concord);
