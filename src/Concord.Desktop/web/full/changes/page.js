// What changed: the Home card and its detail view (DESIGN 4.2 "changes since the accepted baseline", section 5 row
// "What changed / History"). Reads state\update-status.json (concord-update-status/1, written by `update status`) and the
// ledger. "Accept the list as it is" is a write (`update accept`): it opens the confirm dialog first and
// runs only with the dialog's one-time token.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, day, when } = C.util;
  const STATUS = "state\\update-status.json";

  // the baseline's time is "yyyy-MM-dd HH:mm[:ss]", the ledger's "yyyy-MM-ddTHH:mm:ss": one form before they are compared.
  // The line of the accept itself is no change to the list
  const time = (t) => String(t).replace(" ", "T");
  const isAccept = (e) => e.kind === "update" && /^list accepted as it is \(baseline /.test(e.what || "");

  async function load(a) {
    const [st, ledger] = await Promise.all([a.read(STATUS), F.ledger.read(a)]);
    if (!st && !ledger) return null;
    const since = st && st.baseline ? (ledger || []).filter((e) => time(e.when) > time(st.baseline.when) && !isAccept(e)) : (ledger || []);
    return { st, ledger: ledger || [], since };
  }

  F.homeCards.push({
    id: "changes", order: 70,
    async render(ctx) {
      const d = await load(ctx.adapter);
      if (!d) return `<a class="card" href="#card/changes"><div class="head"><span aria-hidden="true">&#x1F4D6;</span><h3>What changed</h3>${badge("grey", "Nothing yet")}</div>
        <div class="big">No changes written down for this list yet.</div><div class="small muted">When the game plays well, open this card and press Accept; Concord then shows every change since.</div>
        <div class="foot"><span>Ledger</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("update status · ledger show")}</a>`;
      const { st, since } = d, last = since[0], lost = st && st.redo ? st.redo.lost : 0;
      return `<a class="card ${lost ? "warn" : "good"}" href="#card/changes">
        <div class="head"><span aria-hidden="true">&#x1F4D6;</span><h3>What changed</h3>${lost ? badge("amber", plural(lost, "edit lost", "edits lost")) : badge("green", "Recorded")}</div>
        <div class="big">${st && st.baseline ? `${plural(since.length, "change")} since you accepted the list on ${esc(day(st.baseline.when).split(" ").slice(0, 2).join(" "))}.` : `${plural(since.length, "change")} written down. You have not accepted the list yet.`}</div>
        <div class="small muted">${last ? `Latest: ${esc(F.ledger.said(last))} ${esc(when(last.when))}.` : ""}${lost ? ` An update undid ${plural(lost, "hand edit")} of yours.` : " Every change has a backup."}</div>
        <div class="foot"><span>Ledger</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("update status · ledger show")}</a>`;
    }
  });

  const list = (title, items, word) => items && items.length ? `<div class="panel"><h3>${esc(title)} <span class="small muted">(${n(items.length)})</span></h3><p class="small muted">${word}</p>
    <ul class="small">${items.slice(0, 30).map((x) => `<li>${esc(x)}</li>`).join("")}</ul>${items.length > 30 ? `<p class="small muted">${n(items.length - 30)} more in the full report.</p>` : ""}</div>` : "";

  async function view(ctx) {
    const d = await load(ctx.adapter);
    const what = `<p>Every change to this list since you last said "this plays well": mods added, removed or updated, and settings you or a tool changed, each with its reason and backup.</p>`;
    const why = `<p>When the game starts to crash, the cause is almost always in this list. Knowing what changed is half of the fix.</p>`;
    const todo = `<p>Something broke? Open History and compare a good and a bad play session. Everything fine? Accept the list as it is, so the next changes start from here.</p>`;
    if (!d) return F.detail({ title: "What changed", args: ["update", "status"], what, why, todo,
      body: `<div class="panel"><h3>Concord has no change of this list in its notes yet</h3><p>That does not mean that nothing changed. Concord writes down what it changes itself. What you change in Mod Organizer it learns from MO2's own backups: <a href="#history">open History</a> and press Import from MO2 backups.</p><p class="muted">Accept the list once it plays well, and this page shows what changed since.</p>${acceptBox(null)}</div>` });
    const { st, since } = d, c = (st && st.changes) || {};
    const copy = `What changed (Concord) since ${st && st.baseline ? st.baseline.when : "the start"}:\n` + since.map((e) => `- ${e.when} ${e.kind}: ${e.what}${e.why ? " (why: " + e.why + ")" : ""}`).join("\n");
    return F.detail({ title: "What changed", args: ["update", "status"], report: "state\\update-status.md", copy, what, why, todo,
      body: `<div class="summary">${[["changes written down", since.length], ["mods new", (c.new || []).length], ["mods updated", (c.changed || []).length], ["mods removed", (c.removed || []).length]].map(([l, v]) => `<div class="stat"><div class="n">${n(v)}</div><div class="l">${l}</div></div>`).join("")}</div>
      ${st && st.redo && st.redo.lost ? `<div class="err" role="alert"><h3>&#x26A0; An update undid ${plural(st.redo.lost, "hand edit")} of yours</h3><p>${st.redo.items.map((r) => `<b>${esc(r.mod)}</b>: ${esc(r.file)} (${esc(r.change)})`).join("<br>")}</p><p class="small"><a href="#history/edits">See your hand edits</a> for how to do each one again.</p></div>` : ""}
      <div class="panel timeline"><h3>Since ${st && st.baseline ? "you accepted the list, " + esc(day(st.baseline.when)) : "the first entry"}</h3>
        ${since.length ? since.map((e) => `<div class="ev"><span class="small muted">${esc(day(e.when))}${e.approx ? " (about)" : ""}</span><span>${badge(...(F.ledger.KIND[e.kind] || ["grey", e.kind]))}</span><span>${esc(F.ledger.said(e))}${e.corrected ? ` ${badge("grey", "corrected")}` : ""}<br><span class="small muted">${e.why ? "Why: " + esc(F.ledger.why(e)) : "No reason written down"}${e.backup ? ` &middot; <span title="${esc(e.backup)}">a copy from before is kept</span>` : ""}</span></span></div>`).join("")
          : `<p class="muted">Nothing changed since then.</p>`}</div>
      ${list("New mods", c.new, "Turned on since the last check.")}${list("Updated mods", c.changed, "Their own files changed.")}
      ${list("Only patched", c.patched_only, "Their own files are the same; only a mod that overrides them changed.")}${list("Removed mods", c.removed, "Turned off or deleted since the last check.")}
      <div class="panel">${acceptBox(st)}</div>` });
  }

  const acceptBox = (st) => `<h3>Accept the list as it is</h3><p class="small">When the game plays well, accept it. Concord writes one line in its notes; your mods and MO2 are not touched. The next changes are counted from then.</p>
    <button class="btn" data-accept>Accept the list&hellip;</button>${st && st.baseline ? ` <span class="small muted">Last accepted ${esc(day(st.baseline.when))}${st.baseline.why ? ": " + esc(st.baseline.why) : ""}.</span>` : ""}${cmd("update accept --why <your words>   (asks first)")}`;

  async function accept(ctx) {
    let text = "";
    const why = await ctx.openModal(`<h2 id="modal-title">Accept the list as it is?</h2>
      <p>Concord writes one line into its notes for this list: "accepted as it is", with today's date and your reason. Nothing else changes: not your mods, not MO2, not the game.</p>
      <label class="small" for="acwhy">Why (optional, helps you later)</label><input id="acwhy" type="text" data-fs="width-100" placeholder="for example: stable for three sessions">
      <p class="small muted">To undo: there is nothing to undo. The line stays in the notes; accept again later and the newer line counts.</p>
      <div class="row" data-fs="jc-flex-end"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Accept</button></div>`,
      (m) => { m.querySelector("#acwhy").addEventListener("input", (e) => { text = e.target.value.trim(); }); });
    if (why !== "ok") return;
    const args = ["update", "accept"].concat(text ? ["--why", text] : []);
    const j = await F.write(ctx, "Accept the list", args, { id: "accept" });
    if (j && j.state === "done") F.toast("&#x2714; Accepted. Changes are counted from now.");
    else if (j) F.toast(`&#x2716; Not accepted: ${C.util.esc((j.error && j.error.first_line) || "the step did not finish")}`);
  }

  F.pages.push({ route: /^card\/changes(\/|$)/, render: view,
    bind(root, ctx, parts) {
      root.querySelectorAll("[data-accept]").forEach((b) => b.addEventListener("click", () => accept(ctx)));
      if (parts[2] === "accept") accept(ctx); // review route: #card/changes/accept opens the dialog
    } });
  F.changes = { load, accept };
})(window.Concord);
