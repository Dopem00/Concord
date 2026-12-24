// "Patch tracking" (SkySteward's patch tracking, adapted there from the same author's HappyCRappy; ported from SkySteward by Piranha91):
// what an update or a new order did to the patches you track: patch changes that no longer win, new disagreements outside
// the patch, records whose winner changed. Reads decisions\patch-tracking\: the newest tracking-*.json (the patches you
// track), compare-*.json (kind patch-comparison) and decisions-*.json (your reviews). Capturing a patch's records needs
// houseCARL. The one write is your review (MAP 1.8: the review is the user's, a button with a confirm): `patches review`
// through the confirm dialog's token, into a new decisions file; it is the only step that moves the baseline.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, plural, cmd } = C.util;
  const ST = () => F.steward;
  const DIR = "decisions\\patch-tracking";

  async function load(a) {
    const out = { errors: [] };
    for (const [k, re] of [["tracking", /^tracking-.*\.json$/i], ["compare", /^compare-.*\.json$/i], ["reviews", /^decisions-.*\.json$/i]]) {
      const file = await ST().newest(a, DIR, re);
      if (!file) continue;
      const r = await ST().read(a, file);
      // the comparison of a big patch can be hundreds of MB; the window does not read files that big
      if (r.code === "too-big" && k === "compare") out.big = { file, mb: (/ is (\d+) MB/.exec(r.error) || [])[1] };
      else if (r.error) out.errors.push(r.error); else if (r.data) out[k] = Object.assign({ file }, r.data);
    }
    // a first reading that was refused or stopped leaves a tracking record without a snapshot
    out.reading = false;
    if (out.tracking) for (const f of (await ST().folders(a, DIR)).filter((n) => /^capture-/i.test(n)))
      if ((await ST().files(a, `${DIR}\\${f}`, /^snapshot\.json$/i)).length) { out.reading = true; break; }
    const setup = await a.read("state\\setup.json").catch(() => null);
    const hc = setup && (setup.checks || []).find((c) => c.id === "housecarl");
    out.noHouseCarl = C.util.houseCarlGone(hc);
    return out;
  }
  const NO_READING = "The first reading is not saved yet, so there is nothing to compare with. Type the patch's name below and press Track it.";
  const lost = (r) => (r.changes || []).some((c) => /changed|deleted/.test(c)) && (r.patchFields || []).length > 0;
  const winner = (r) => r.winnerBefore && r.winnerNow && r.winnerBefore !== r.winnerNow;
  const outside = (r) => r.outsidePatch === "new disagreement";
  function counts(c) {
    const recs = (c && c.records) || [];
    return { all: recs.length, lost: recs.filter(lost).length, winner: recs.filter(winner).length, outside: recs.filter(outside).length, gaps: ((c && c.gaps) || []).length };
  }

  // when "I checked it" was pressed after the comparison shown was made (the names carry the time, in UTC), else ""
  function checkedSince(s) {
    const at = (r) => (/-(\d{8}-\d{6}(?:-\d{3})?)\.json$/i.exec((r && r.file) || "") || [])[1] || "", t = at(s.reviews);
    if (!s.compare || !(t > at(s.compare)) || !(s.reviews.decisions || []).some((d) => d.patchReview && String(d.patchReview.patch).toLowerCase() === String(s.compare.patch).toLowerCase())) return "";
    return t.replace(/^(\d{4})(\d\d)(\d\d)-(\d\d)(\d\d)(\d\d).*/, "$1-$2-$3T$4:$5:$6Z");
  }
  const NEXT = "The next comparison shows only what is new since then.";

  F.homeCards.push({
    id: "steward-tracking", order: 92,
    async render(ctx) {
      const s = await load(ctx.adapter);
      const base = { href: "card/tracking", icon: "&#x1F4CC;", title: "Patch tracking" };
      if (s.big) return ST().card(Object.assign(base, { kind: "warn", tag: badge("amber", "Too big to show"), big: "The last comparison is saved, but it is too big to show here.", small: "Open the card to see where it is and what you can do." }));
      if (s.errors.length && !s.tracking && !s.compare) return ST().failed(base, s.errors[0]);
      if (!s.tracking && !s.compare) {
        if (s.noHouseCarl) return ST().card(Object.assign(base, { kind: "gone", tag: badge("grey", "Needs houseCARL"), big: "Needs houseCARL to read what a patch changes.", small: "Patch tracking keeps what a patch changes and tells you when an update undoes it.", foot: "houseCARL: Settings &gt; Tools" }));
        return ST().notYet(Object.assign(base, { tag: badge("grey", "No patch tracked"), big: "No patch is tracked for this list yet.", small: "Open the card and name a patch you care about (or ask your AI app). After each update, this card says what changed for it." }));
      }
      const k = counts(s.compare), tracked = ((s.tracking && s.tracking.patches) || []).length;
      if (!s.compare) return ST().card(Object.assign(base, { tag: badge("grey", "Not compared yet"), big: `${plural(tracked, "patch", "patches")} tracked, not compared yet.`, small: !s.reading ? "The first reading is not saved yet. Open the card and press Track it." : "After the next update, Concord compares what the patch does now with what it did before.", foot: "Tracked patches" }));
      if (checkedSince(s)) return ST().card(Object.assign(base, { kind: "good", tag: badge("green", "Checked"), big: `${esc(s.compare.patch || "A patch")}: you checked it.`, small: NEXT }));
      const issues = k.all, other = k.all - k.lost - k.outside - k.winner;
      return ST().card(Object.assign(base, {
        kind: issues ? "warn" : "good", tag: issues ? badge("amber", plural(issues, "thing") + " to look at") : badge("green", "Nothing changed"),
        big: issues ? `${esc(s.compare.patch || "A patch")}: ${[k.lost ? plural(k.lost, "lost patch change") : "", k.outside ? plural(k.outside, "new clash", "new clashes") : "", k.winner ? plural(k.winner, "place") + " where another mod wins now" : "", other > 0 ? plural(other, "other change") : ""].filter(Boolean).join(", ")}.` : `${esc(s.compare.patch || "The patch")} still does what it did when you last checked it.`,
        small: `${plural(tracked || 1, "patch", "patches")} tracked. ${s.compare.review ? "Compared with the last time you checked it." : "You have not checked it yet."}`,
        foot: "Since you last checked it",
      }));
    }
  });

  function rec(r) {
    const tags = [lost(r) ? badge("amber", "Patch change lost") : "", outside(r) ? badge("amber", "New clash") : "", winner(r) ? badge("amber", "Another mod wins now") : "",
      !lost(r) && !outside(r) && !winner(r) && (r.changes || []).length ? badge("amber", "Changed") : "", (r.gaps || []).length ? badge("grey", "Not fully known") : ""].filter(Boolean).join(" ");
    return `<tr><td class="mono recid">${esc(r.formid)}</td><td class="small">${esc(r.typeNow || r.typeBefore || "")}</td><td>${tags}<div class="small muted">${(r.changes || []).map(esc).join("; ")}</div>${(r.gaps || []).length ? `<div class="small muted">${r.gaps.map(esc).join("; ")}</div>` : ""}</td>
      <td class="small">${winner(r) ? `${esc(r.winnerBefore)} &#x2192; <b>${esc(r.winnerNow)}</b>` : esc(r.winnerNow || r.winnerBefore || "")}</td></tr>`;
  }

  async function view(ctx) {
    const s = await load(ctx.adapter);
    const what = `<p>For each patch you track: what it changes, and whether an update or a new order took any of that away.</p>`;
    const why = `<p>When a mod updates, its patch can stop working without a word, or a new mod can undo it. This page tells you.</p>`;
    const todo = `<p>Is something listed below? Look on the patch's Nexus page for a newer version. All fine? Press I checked it: next time Concord shows only what is new since then.</p>`;
    const c = s.compare, k = counts(c);
    const head = s.noHouseCarl ? `<div class="panel small" role="status">${F.noHcBadge()} Without it Concord cannot look at the patch again; what you see here was saved earlier. ${F.needsHouseCarl()}</div>` : "";
    if (s.big) return F.detail({ title: "Patch tracking", what, why, todo: `<p>Ask your AI app: "Compare my tracked patch again with Concord." It answers with the numbers.</p>`,
      body: `${head}${s.errors.map(ST().errorPanel).join("")}<div class="panel" role="status"><h3>The last comparison is too big to show here</h3>
        <p>${s.big.mb ? `It is ${esc(s.big.mb)} MB. ` : ""}Concord's window does not open files that big. Nothing is lost: the whole result is saved as <span class="mono">${esc(s.big.file)}</span> in Concord's workspace for this profile.</p></div>
        ${trackForm(s)}${ST().CREDIT}` });
    if (!c) return F.detail({ title: "Patch tracking", what, why, todo,
      body: `${head}${s.errors.map(ST().errorPanel).join("")}<div class="panel"><h3>${s.tracking ? plural((s.tracking.patches || []).length, "patch", "patches") + " tracked" : "No patch tracked yet"}</h3>
        ${s.tracking ? `<p>${(s.tracking.patches || []).map(esc).join(", ")}</p><p class="muted">${s.reading ? "Nothing to compare yet. After the next update of a mod it patches, press Read again and compare." : NO_READING}</p>` : `<p class="muted">Name a patch below, or ask your AI app to track one.</p>`}</div>
        ${againPanel(s)}${trackForm(s)}${ST().CREDIT}` });
    const recs = c.records || [];
    const files = (c.files || []).filter((f) => f.changed);
    return F.detail({ title: "Patch tracking", what, why, todo, report: c.file,
      copy: `Patch tracking (Concord): ${c.patch}: ${k.lost} lost patch change(s), ${k.outside} new disagreement(s), ${k.winner} winner change(s).\n` + recs.map((r) => `- ${r.formid} ${r.typeNow || ""}: ${(r.changes || []).join("; ")}`).join("\n"),
      body: `${head}${s.errors.map(ST().errorPanel).join("")}
        <div class="panel"><div class="row" data-fs="jc-space-between"><h3>${esc(c.patch || "")}</h3><button class="btn primary" data-track-review>I checked it</button></div>
          <p class="small muted">${c.review ? `Compared with your review of ${esc(C.util.when ? C.util.when(c.review.date || c.review.recordedUtc || c.priorSavedUtc) : "")}.` : checkedSince(s) ? "" : "You have not checked this patch yet, so everything counts as new."}${checkedSince(s) ? ` You checked this patch: ${esc(C.util.when ? C.util.when(checkedSince(s)) : checkedSince(s))}. ${NEXT}` : ""} Last looked at: ${esc(C.util.when ? C.util.when(c.savedUtc) : c.savedUtc || "")}.</p>
          ${recs.length ? `<table><thead><tr><th>ID</th><th>Kind</th><th>What changed</th><th>Which mod wins</th></tr></thead><tbody>${recs.map(rec).join("")}</tbody></table>` : `<p class="muted">Nothing changed for this patch.</p>`}
          <p class="small muted">${plural(c.unchangedCount || 0, "thing")} the patch changes stayed the same. ${esc(c.scope || "")}</p></div>
        ${againPanel(s)}
        ${files.length ? `<div class="panel small"><b>Files that changed:</b> ${files.map((f) => esc(f.plugin)).join(", ")}</div>` : ""}
        ${(c.gaps || []).length ? `<details class="item"><summary><span class="t">What Concord could not read (${c.gaps.length})</span></summary><div class="body small"><ul>${c.gaps.map((g) => `<li>${esc(g)}</li>`).join("")}</ul></div></details>` : ""}
        ${ST().CREDIT}` });
  }

  // the no-AI way in (no-AI re-test 21 Dec, B5): name the patch plugin; the window runs `patches track` and then the first
  // saved reading (`patches capture`, houseCARL, read only). After an update, Read again and compare saves a new reading
  // and compares it with the one before (`patches compare --current`).
  const trackForm = (s) => `<div class="panel" data-part="track-form"><h3>Track a patch</h3>
      <p class="small">The plugin file of a patch you care about, as it is in your list (for example <span class="mono">My Patch.esp</span>). Concord saves what it changes now${s.noHouseCarl ? "; the reading needs houseCARL, which Concord does not have here" : ", through houseCARL (read only, a few minutes on a big patch)"}.</p>
      <div class="row"><input id="trk-patch" type="text" data-names="plugin" autocomplete="off" data-fs="width-100" placeholder="My Patch.esp" aria-label="Patch plugin file"><button class="btn primary" data-track-add>Track it</button></div></div>`;
  const againPanel = (s) => {
    const ps = (s.tracking && s.tracking.patches) || [];
    return ps.length ? `<div class="panel" data-part="track-again"><h3>After an update or a new order</h3>
      <p class="small">Concord reads the patch again through houseCARL and says what changed since the last time.</p>
      ${ps.map((p) => `<div class="row b-mt4"><button class="btn" data-track-again="${esc(p)}"${s.noHouseCarl ? " disabled" : ""}>&#x21BB; Read again and compare</button><span class="mono small">${esc(p)}</span></div>`).join("")}</div>` : "";
  };

  async function readAgain(ctx, patch) {
    const yes = await ctx.openModal(`<h2 id="modal-title">Read ${esc(patch)} again?</h2>
      <p>houseCARL reads the patch's records from your list (a few minutes on a big patch), then Concord compares them with the reading before. Both are new files in this list's notes (<span class="mono">${esc(DIR)}</span>).</p>
      <p class="small muted">Nothing in your list, your mods or Mod Organizer changes. ${cmd(`patches capture --patch "${patch}"`)}${cmd("patches compare --current SNAPSHOT")}</p>
      <div class="row end"><button class="btn ghost" id="no" data-close="">Cancel</button><button class="btn primary" data-close="ok">Read again</button></div>`);
    if (yes !== "ok") return;
    const before = new Set(await ST().folders(ctx.adapter, DIR));
    const j = await F.write(ctx, "New reading of " + patch, ["patches", "capture", "--patch", patch]);
    if (!j) return;
    const o = ST().outcome(j);
    const made = o.ok && (await ST().folders(ctx.adapter, DIR)).filter((f) => /^capture-/i.test(f) && !before.has(f)).pop();
    if (!made) { F.toast("&#x2716; The reading did not finish: " + (o.ok ? "no new reading was found." : F.lineHtml(o.line))); return; }
    await ST().runSteps(ctx, "Compare " + patch, [["patches", "compare", "--current", `${await ST().root(ctx.adapter)}\\${DIR}\\${made}\\snapshot.json`]], () => { if (F.ctx && F.ctx.rerender) F.ctx.rerender(); });
  }

  function bind(root, ctx) {
    const add = root.querySelector("[data-track-add]");
    if (add) add.addEventListener("click", async () => {
      const patch = (root.querySelector("#trk-patch").value || "").trim();
      if (!/\.(esp|esm|esl)$/i.test(patch)) { F.toast("&#x2716; Name the patch's plugin file, ending in .esp, .esm or .esl."); return; }
      // review C22: say what is written where before the two writes run
      const yes = await ctx.openModal(`<h2 id="modal-title">Track ${esc(patch)}?</h2>
        <p>Concord writes two new things into this list's notes, in the folder <span class="mono">${esc(DIR)}</span> of Concord's workspace for this profile:</p>
        <ul><li>a tracking record for ${esc(patch)} (<span class="mono">tracking-&lt;time&gt;.json</span>);</li>
          <li>a first reading of the patch's records, which houseCARL reads from your list (a <span class="mono">capture-&lt;patch&gt;-&lt;time&gt;</span> folder).</li></ul>
        <p>The first reading takes a few minutes. For a patch that touches many large mods it can take over 10 minutes, about 4 GB of memory and 2 GB on your drive.</p>
        <p class="small muted">Nothing in your list, your mods or Mod Organizer changes; houseCARL only reads. Earlier files are never overwritten. ${cmd(`patches track --patch "${patch}"`)}${cmd(`patches capture --patch "${patch}"`)}</p>
        <div class="row end"><button class="btn ghost" id="no" data-close="">Cancel</button><button class="btn primary" data-close="ok">Track it</button></div>`);
      if (yes !== "ok") return;
      add.disabled = true;
      try {
        const t = await F.write(ctx, "Track a patch: " + patch, ["patches", "track", "--patch", patch]);
        const o = t && ST().outcome(t);
        if (!o || !o.ok) { if (t) F.toast("&#x2716; Not tracked: " + F.lineHtml(o.line)); return; }
        F.toast("&#x2714; Tracked. Concord now saves what " + esc(patch) + " changes (houseCARL); the card fills in when it is done.");
        const c = await F.write(ctx, "First reading of " + patch, ["patches", "capture", "--patch", patch]);
        const oc = c && ST().outcome(c);
        if (c && !oc.ok) F.toast("&#x2716; The reading did not finish: " + F.lineHtml(oc.line));
      } finally { add.disabled = false; if (F.ctx && F.ctx.rerender) F.ctx.rerender(); }
    });
    if (root.querySelectorAll) root.querySelectorAll("[data-track-again]").forEach((x) => x.addEventListener("click", async () => {
      x.disabled = true;
      try { await readAgain(ctx, x.dataset.trackAgain); } finally { x.disabled = false; }
    }));
    const b = root.querySelector("[data-track-review]");
    if (!b) return;
    b.addEventListener("click", async () => {
      const s = await load(ctx.adapter), c = s.compare;
      const snap = c && c.current && (c.current.path || c.current);
      if (!snap || typeof snap !== "string") { F.toast("&#x2716; This comparison does not name its saved reading, so a review cannot be tied to it."); return; }
      let decision = "", reason = "";
      const yes = await ctx.openModal(`<h2 id="modal-title">Record your review of ${esc(c.patch || "this patch")}</h2>
        <p>Your review becomes the starting point of the next comparison. It is written as a new file; nothing in your list changes.</p>
        <label for="trd">What you decided</label><input id="trd" type="text" data-fs="width-100" placeholder="for example: keep the patch as it is">
        <label for="trr">Why</label><input id="trr" type="text" data-fs="width-100" placeholder="for example: checked the two records in the record viewer">
        <div class="row end"><button class="btn ghost" id="no" data-close="">Cancel</button><button class="btn primary" data-close="ok">Record review</button></div>`, (m) => {
        m.querySelector("#trd").addEventListener("input", (e) => { decision = e.target.value.trim(); });
        m.querySelector("#trr").addEventListener("input", (e) => { reason = e.target.value.trim(); });
      });
      if (yes !== "ok") return;
      if (!decision || !reason) { F.toast("&#x2716; A review needs what you decided and why. Nothing was written."); return; }
      const args = ["patches", "review", "--snapshot", snap, "--id", "review-" + ST().stamp(), "--scope", `the records of ${c.patch || "the patch"} in this comparison`,
        "--decision", decision, "--reason", reason, "--by", "you (Concord Desktop)", "--basis", "user-preference"].concat(s.reviews ? ["--reviews", (await ST().root(ctx.adapter)) + "\\" + s.reviews.file] : []);
      const j = await F.write(ctx, "Record your patch review", args);
      if (!j) return;
      const o = ST().outcome(j);
      F.toast(o.ok ? "&#x2714; Review recorded. The next comparison starts from it." : "&#x2716; The review was not recorded: " + F.lineHtml(o.line));
    });
  }

  F.pages.push({ route: /^card\/tracking(\/|$)/, render: view, bind });
  F.stewardTracking = { load, counts, readAgain, reviewCmd: () => cmd("patches review") };
})(window.Concord);
