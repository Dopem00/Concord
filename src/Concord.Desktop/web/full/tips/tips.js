// Tool tips (DESIGN 11.6): one folded line under a tool row, "N tips (x needs, y works better with)". Open, it shows
//   Needs             what the tool itself needs (never what Concord needs: a Needs of an optional tool never becomes
//                     Required for Concord)
//   Works better with what the tool's own author suggests
//   Concord pairs these  Concord's own pairing, with Concord's README as the source (Grok's review of the companions
//                     table: never shown as the author's suggestion)
// Each line: the tool, why in plain words, Found / Not found / (Concord does not check this), the exact quote, the
// source page and its date, and Concord's own note under it. The rows come from `setup --json` (tips[], M29).
// Used by web B's checklist, Settings and Your tools rows after the merge: F.tips.html(tipsOrGroups, { open }).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, ext } = C.util;

  const srcName = (u) => /github\.com\/Dopem00\/Concord/.test(u) ? "Concord's README" : u.includes("nexusmods.com") ? "Nexus page" : u.includes("github.com") ? "GitHub page" : "its page";
  const nexusId = (t) => (t.tool.match(/\((?:[^)]*?)(?:Nexus )?(\d{4,6})\)/) || [])[1];
  const dateWords = (iso) => { const d = new Date(iso + "T12:00:00"); return isNaN(d) ? iso : d.toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" }); };

  // groups: [{ name, tips }] (one per tool of a group row, e.g. the four freeze recorders). The same Nexus requirement
  // needed by several tools becomes one line naming every tool (the first quote shown)
  function merge(groups) {
    const list = [];
    groups.forEach((g) => (g.tips || []).forEach((t) => {
      const key = t.kind + "|" + (nexusId(t) || t.tool);
      const same = list.find((x) => x.key === key);
      if (same) same.of.push(g.name); else list.push(Object.assign({}, t, { key, of: [g.name] }));
    }));
    return list;
  }

  const FOUND = { ok: () => badge("green", "Found"), missing: () => badge("amber", "Not found"), unchecked: () => `<span class="small muted">(Concord does not check this)</span>` };
  function line(t, many) {
    return `<li><b>${esc(t.tool)}</b>${many ? ` <span class="muted">for ${esc(t.of.join(", "))}</span>` : ""} ${(FOUND[t.found] || FOUND.unchecked)()}
      ${t.why ? `<div>${esc(t.why[0].toUpperCase() + t.why.slice(1))}.</div>` : ""}
      <div class="muted">&ldquo;${esc(t.quote)}&rdquo; ${ext(t.source, srcName(t.source))}, ${esc(dateWords(t.date))}</div>
      ${t.note ? `<div class="tipnote">${esc(t.note)}</div>` : ""}</li>`;
  }

  // tips: a tips[] array, or groups [{ name, tips }]; opts.open unfolds it (review pages, ?tips=open)
  function html(tipsOrGroups, opts) {
    const groups = Array.isArray(tipsOrGroups) && tipsOrGroups.length && tipsOrGroups[0].tips ? tipsOrGroups : [{ name: "", tips: tipsOrGroups || [] }];
    const list = merge(groups), many = groups.length > 1;
    if (!list.length) return "";
    const nd = list.filter((t) => t.kind === "needs"), bt = list.filter((t) => t.kind === "better"), pr = list.filter((t) => t.kind === "pair");
    const sum = [nd.length ? nd.length + " needs" : "", bt.length ? bt.length + " works better with" : "", pr.length ? pr.length + " Concord pairs" : ""].filter(Boolean).join(", ");
    const open = (opts && opts.open) || /[?&]tips=open/.test(location.search) || /\/open$/.test(location.hash);
    return `<details class="tips"${open ? " open" : ""}><summary>&#x1F4A1; ${list.length} tip${list.length === 1 ? "" : "s"} <span class="muted">(${sum})</span></summary>
      ${nd.length ? `<div class="tiph">Needs <span class="muted">what ${many ? "each tool" : "this tool"} itself needs; Concord does not</span></div><ul>${nd.map((t) => line(t, many)).join("")}</ul>` : ""}
      ${bt.length ? `<div class="tiph">Works better with <span class="muted">what ${many ? "each tool's" : "its"} author suggests</span></div><ul>${bt.map((t) => line(t, many)).join("")}</ul>` : ""}
      ${pr.length ? `<div class="tiph">Concord pairs these <span class="muted">Concord's own suggestion, not the tool author's</span></div><ul>${pr.map((t) => line(t, many)).join("")}</ul>` : ""}</details>`;
  }

  F.tips = { html, merge, srcName };
})(window.Concord);
