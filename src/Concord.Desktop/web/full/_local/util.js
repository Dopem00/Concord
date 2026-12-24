// LOCAL STAND-IN: replace with web A's on merge (web/js/core/util.js). Same names and behaviour as web A's helpers;
// defined only when web A's util has not loaded, so after the merge this file can simply be dropped from the page.
window.Concord = window.Concord || {};
(function (C) {
  if (C.util) return;
  const esc = (s) => String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  const n = (x) => Number(x || 0).toLocaleString("en-US");
  const toDate = (iso) => iso ? new Date(String(iso).replace(" ", "T")) : null;
  const day = (iso) => {
    const d = toDate(iso);
    if (!d || isNaN(d)) return "";
    return d.toLocaleDateString("en-GB", { day: "numeric", month: "short" }) + " " + d.toTimeString().slice(0, 5);
  };
  const when = (iso, now) => {
    const d = toDate(iso);
    if (!d || isNaN(d)) return "";
    const t = now || new Date();
    return d.toDateString() === t.toDateString() ? "today " + d.toTimeString().slice(0, 5) : day(iso);
  };
  const plural = (k, one, many) => `${n(k)} ${k === 1 ? one : (many || one + "s")}`;
  const BADGE_ICON = { red: "&#x2716;", amber: "&#x26A0;", green: "&#x2714;", grey: "&#x2022;", gold: "&#x2605;" };
  const badge = (kind, text) => `<span class="badge b-${kind}">${BADGE_ICON[kind] || ""} ${esc(text)}</span>`;
  const cmd = (c) => `<div class="cmd" title="What this runs underneath">concord ${esc(c)}</div>`;
  const ext = (url, text) => url ? `<a href="${esc(url)}" data-ext="1" rel="noopener">${esc(text)} &#x2197;</a>` : "";
  const $ = (s, root) => (root || document).querySelector(s);
  const $$ = (s, root) => Array.from((root || document).querySelectorAll(s));
  const joinPath = (...parts) => parts.filter(Boolean).join("\\").replace(/\\{2,}/g, "\\");
  const stamp = (d) => {
    const p = (x) => String(x).padStart(2, "0");
    return `${d.getFullYear()}${p(d.getMonth() + 1)}${p(d.getDate())}-${p(d.getHours())}${p(d.getMinutes())}${p(d.getSeconds())}`;
  };
  const secs = (s) => s == null ? "" : s < 60 ? `${Math.round(s)} s` : `${Math.floor(s / 60)} min ${String(Math.round(s % 60)).padStart(2, "0")} s`;
  const about = (s) => s == null ? "" : s < 60 ? `about ${Math.max(1, Math.round(s))} s` : `about ${Math.round(s / 60)} min`;
  // the same test as web A's util.js houseCarlGone (the reason is there)
  const houseCarlGone = (row) => !!row && (row.status === "missing" || row.status === "info" || row.status === "off");
  // and its share.anonymize: no user folder in a copied text
  const anonymize = (t) => String(t ?? "").replace(/\b[A-Za-z]:[\\/]+Users[\\/]+(?:[^\\/"'<>|:*?\r\n]+(?=[\\/])|[^\\/\s"'<>|:*?]+)/gi, "%USERPROFILE%");
  // web A's onJob without its replay: the preview's shell listens on while a page is read
  const onJob = (ctx, fn) => ctx.adapter.on("job", fn);
  C.util = { onJob, esc, n, day, when, toDate, plural, badge, cmd, ext, $, $$, joinPath, stamp, secs, about, houseCarlGone, share: { anonymize } };
})(window.Concord);
