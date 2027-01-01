// History (DESIGN 4.4): three real views behind tabs, as the MVP plan's "Later" column asks.
//   #history            Changes: the ledger, newest first; "+ Write down a change" (ledger record) and "Import from MO2
//                       backups" (ledger import --mo2, a dry run shown first); the decisions as a panel beside it;
//                       "Something broke since last week?" (bisect); "Since it last worked" (ledger since-good --json,
//                       mark the current state as good: ledger mark-good, a write)
//   #history/decisions  Decisions: crash verdicts, pins (values a tool keeps rewriting, with drift), settings decisions
//   #history/edits      Hand edits in other mods (redo records): still applied / lost / gone / changed;
//                       "Redo lost edits" (lane w021-redo): redo apply --dry-run --json is the preview (a diff per file, the
//                       manual steps), redo apply --yes writes exactly it (confirm dialog, one-time token)
// Decisions and states come from state\decisions.json (M11, NEEDS_FROM_CLI D1); without it the page reads Concord's own
// stores (decisions\crash-verdicts.json, pins.json, redo.json) and says the states are not checked. Every write opens a
// confirm dialog and runs only with its one-time token.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, day } = C.util;

  // ---------- decisions: M11 list, or Concord's stores without their states ----------
  const decisions = async (a) => F.ledger.covered(await stored(a));
  async function stored(a) {
    const d = await a.read("state\\decisions.json");
    if (d) return F.read.decisions(d);
    const [cv, pins, redo] = await Promise.all([a.read("decisions\\crash-verdicts.json"), a.read("decisions\\pins.json"), a.read("decisions\\redo.json")]);
    if (!cv && !pins && !redo) return null;
    return { unchecked: true, items: [
      ...((cv && cv.verdicts) || []).map((v) => ({ kind: "crash-verdict", id: v.signature, what: v.signature, value: v.verdict, why: v.note, at: v.at, mod: v.mod })),
      ...((pins && pins.pins) || []).map((p) => ({ kind: "pin", id: p.id, what: p.file + (p.key ? " " + p.key : ""), value: p.value, why: p.why, at: p.date })),
      ...((redo && redo.edits) || []).map((r) => ({ kind: "redo", id: r.id, mod: r.mod, file: r.file, what: r.mod + "\\" + r.file, value: r.change, why: r.why, how: r.how, at: r.added }))] };
  }

  const KINDS = { "crash-verdict": "Crash verdicts", pin: "Pinned values", setting: "Settings you decided", job: "Jobs you decided", upstream: "Findings sent upstream", ignore: "Things you told Concord to ignore", redo: "Hand edits in other mods", "record-conflict": "Record clashes" };
  const SHORT = { "crash-verdict": "crash", pin: "pinned value", setting: "setting", job: "job", upstream: "upstream", ignore: "ignored", redo: "hand edit", "record-conflict": "record clash" };
  // whose word a ledger line is: the user's, an import's, or the named source
  const whose = (src) => src === "user" ? "your word" : /^import/.test(src || "") ? "imported" : src ? "by " + src : "";
  const VERDICT = { fixed: ["green", "fixed"], harmless: ["grey", "harmless"], understood: ["grey", "understood"], open: ["amber", "open"] };
  const PIN = { same: ["green", "still set"], DRIFT: ["red", "changed by something"], drift: ["red", "changed by something"], gone: ["amber", "file or key gone"] };
  const REDO = { applied: ["green", "still applied"], lost: ["red", "lost: an update undid it"], gone: ["amber", "file gone"], changed: ["amber", "changed since"], unhashed: ["grey", "check by hand"] };
  const stateBadge = (it) => {
    if (it.kind === "crash-verdict") return badge(...(it.reopened ? ["red", "came back"] : VERDICT[it.value] || ["grey", it.value]));
    if (!it.state) return badge("grey", "not checked");
    if (it.kind !== "pin" && it.kind !== "redo") return badge(it.needs_you ? "amber" : "grey", it.state);
    return badge(...((it.kind === "pin" ? PIN : REDO)[it.state] || ["grey", it.state]));
  };

  const tabs = (on) => `<div class="tabs" role="tablist">${[["", "Changes"], ["decisions", "Decisions"], ["edits", "Hand edits in other mods"]]
    .map(([k, t]) => `<a class="tab${on === k ? " on" : ""}" role="tab" aria-selected="${on === k}" href="#history${k ? "/" + k : ""}">${t}</a>`).join("")}</div>`;
  const head = () => `<h1>History</h1><p class="muted">Everything that changed in this list, and what you decided, with the reason. Nothing here is ever rewritten. New lines are only added.</p>`;

  function decisionsPanel(d) {
    if (!d) return `<div class="panel"><h3>Decisions</h3><p class="muted">No decisions written down yet. Crash verdicts, pinned values and hand edits show here.</p></div>`;
    const top = d.items.filter((x) => x.kind !== "redo").slice(0, 6);
    return `<div class="panel"><h3>Decisions</h3><table><tbody>${top.map((x) => `<tr><td>${badge("grey", SHORT[x.kind] || x.kind)}</td><td>${esc(x.what)}<br><span class="small muted">${esc(x.value)}${x.why ? " &middot; " + esc(x.why) : ""}</span></td><td>${stateBadge(x)}</td></tr>`).join("")}</tbody></table>
      <p class="small"><a href="#history/decisions">All decisions</a> &middot; <a href="#history/edits">Hand edits</a></p>${cmd("decide show --json")}</div>`;
  }

  // ---------- Since it last worked (ledger since-good --json; lane concord_desktop_wave2_ui) ----------
  // the newer of the last good mark and the last crash-free session, and the net change since: a change undone again is
  // left out. A window whose concord.exe does not name ledger-since-good leaves the card out.
  const canSinceGood = () => !F.shell || !F.shell.allowed || F.shell.allowed(["ledger-since-good"]);

  async function sinceGood(a) {
    const r = await a.call(["ledger", "since-good", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    return r.exit_code === 0 && F.lastJson(r.stdout) ? { report: F.lastJson(r.stdout) } : { error: F.firstLine(r) || "Concord could not read its notes." };
  }

  const LIST_WORD = { added: ["+", "added"], removed: ["-", "removed"], enabled: ["on", "switched on"], disabled: ["off", "switched off"], reordered: ["~", "moved"] };
  function sinceGoodPanel(s) {
    const buttons = `<div class="row" data-fs="mt-10px"><button class="btn" data-since="refresh">&#x21BB; Refresh</button><button class="btn ghost" data-since="mark">Mark current state as good&hellip;</button></div>
      ${cmd("ledger since-good --json · ledger mark-good --note <note>")}`;
    const frame = (body) => `<div class="panel" data-part="since-good"><h3>Since it last worked</h3>${body}${buttons}</div>`;
    if (!s.report) return frame(`<p class="small muted">${badge("grey", "Not read")} ${F.lineHtml(s.error)}</p>`);
    const r = s.report, lists = (r.mods || []).map((x) => Object.assign({ what: "mod" }, x)).concat((r.plugins || []).map((x) => Object.assign({ what: "plugin" }, x)));
    const count = (c) => lists.filter((x) => x.change === c).length;
    const crashes = r.crashes || [], fresh = crashes.filter((c) => c.new);
    const installs = (r.installs || []).concat(r.settings || [], r.reverts || [], r.saves || []);
    const anchor = r.anchor
      ? `<p>${badge("gold", r.anchor.kind === "mark" ? "Marked good" : r.anchor.kind === "session" ? "Last crash-free session" : "Starting point")} ${esc(r.anchor.label)} <span class="small muted">(${esc(day(r.anchor.when))})</span></p>`
      : `<p class="muted">No good point yet: Concord found no crash-free play session and no good mark. When the game plays well, mark it as good.</p>`;
    const tally = [["added", "+", "green"], ["removed", "-", "red"], ["reordered", "~", "grey"], ["enabled", "on", "grey"], ["disabled", "off", "grey"]]
      .filter(([c]) => count(c)).map(([c, , tone]) => badge(tone, `${n(count(c))} ${LIST_WORD[c][1]}`));
    if (installs.length) tally.push(badge("amber", plural(installs.length, "install or setting", "installs and settings")));
    tally.push(crashes.length ? badge(fresh.length ? "red" : "amber", plural(crashes.reduce((k, c) => k + (c.count || 0), 0), "crash", "crashes")) : badge("green", "No crashes"));
    const rows = lists.slice(0, 10).map((x) => `<li><span class="mono small">${esc(LIST_WORD[x.change] ? LIST_WORD[x.change][0] : x.change)}</span> ${esc(x.name)} <span class="small muted">(${esc(x.what)} ${esc(LIST_WORD[x.change] ? LIST_WORD[x.change][1] : x.change)}${x.off ? ", came in switched off" : ""})</span></li>`).join("");
    const inst = installs.slice(0, 6).map((c) => `<li>${badge(...(F.ledger.KIND[c.kind] || ["grey", c.kind]))} ${esc(c.what)}${c.times > 1 ? ` <span class="small muted">(${n(c.times)} times)</span>` : ""}</li>`).join("");
    const cr = crashes.slice(0, 5).map((c) => `<li>${c.new ? badge("red", "new") : badge("grey", `seen ${plural(c.before, "time")} before`)} <span class="mono small">${esc(c.signature)}</span> <span class="small muted">${plural(c.count, "time")}${c.last ? ", last " + esc(day(c.last)) : ""}</span></li>`).join("");
    return frame(`${anchor}<p>${tally.join(" ")}</p>
      ${r.summary ? `<p class="small">${esc(r.summary)}</p>` : ""}
      ${rows ? `<h4>Mods and plugins</h4><ul class="small">${rows}</ul>${lists.length > 10 ? `<p class="small muted">${plural(lists.length - 10, "more change")}: Refresh after you undo some.</p>` : ""}` : r.anchor ? `<p class="small muted">No mod or plugin changed since then.</p>` : ""}
      ${r.list_source === "ledger" ? `<p class="small muted">Read from Concord's notes, not from a copy of MO2's lists: it may miss a change made outside Concord. Marking a good state keeps that copy.</p>` : ""}
      ${inst ? `<h4>Installs and settings</h4><ul class="small">${inst}</ul>` : ""}
      ${cr ? `<h4>Crashes since</h4><ul class="small">${cr}</ul>` : ""}
      ${(r.back_as_before || []).length ? `<p class="small muted">Changed and put back as before (left out): ${esc(r.back_as_before.join(", "))}.</p>` : ""}
      ${(r.notes || []).filter((x) => r.anchor || !/^no anchor: /.test(x)).map((x) => `<p class="small muted">${esc(x)}</p>`).join("")}`);
  }

  async function markGood(ctx) {
    const v = { note: "" };
    const r = await ctx.openModal(`<h2 id="modal-title">Mark the current state as good?</h2>
      <p class="small">Concord writes a good mark into its notes for this list and keeps a copy of MO2's mod and plugin lists beside it. "Since it last worked" then counts from here. Nothing in MO2 or the game changes.</p>
      <label class="small" for="gn">A few words (optional)</label><input id="gn" type="text" data-fs="width-100" maxlength="300" placeholder="for example: before the lighting swap">
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Mark as good</button></div>
      ${cmd('ledger mark-good --note "<note>"')}`,
      (m) => { m.querySelector("#gn").addEventListener("input", (e) => { v.note = e.target.value.replace(/[\r\n]+/g, " ").trim(); }); });
    if (r !== "ok") return;
    const j = await F.write(ctx, "Mark as good", ["ledger", "mark-good"].concat(v.note ? ["--note", v.note] : []), { id: "mark-good" });
    if (j && j.state === "done") F.toast("&#x2714; Marked as good. Changes count from here.");
    else if (j) F.toast(`&#x2716; Not marked: ${esc((j.error && j.error.first_line) || "the step did not finish")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  // ---------- Changes ----------
  // on: a ledger entry id to show marked (#history/entry/<id>: the result dialog of a write links its entry here)
  async function changesView(ctx, on) {
    const a = ctx.adapter, [ledger, d, bis, since] = await Promise.all([F.ledger.read(a), decisions(a), a.read("state\\bisect.json"), canSinceGood() ? sinceGood(a) : null]);
    return `${head()}${tabs("")}
      ${since ? sinceGoodPanel(since) : ""}
      <div class="grid2"><div class="panel timeline"><h3>Changes</h3>
        ${on && !(ledger || []).some((e) => e.id === on) ? `<p class="small" role="status">${badge("grey", "Not found")} No line ${esc(on)} in Concord's notes for this list.</p>` : ""}
        ${ledger && ledger.length ? ledger.map((e) => `<div class="ev${e.id === on ? " on" : ""}" data-ledger-id="${esc(e.id)}"${e.id === on ? ` aria-current="true"` : ""}><span class="small muted">${e.id === on ? `${badge("gold", "This change")} ` : ""}${esc(day(e.when))}${e.approx ? " (about)" : ""}</span><span>${badge(...(F.ledger.KIND[e.kind] || ["grey", e.kind]))}</span><span>${esc(F.ledger.said(e))}${e.corrected ? ` ${badge("grey", "corrected")}` : ""}<br><span class="small muted">${e.why ? "Why: " + esc(F.ledger.why(e)) : "No reason written down"}${e.backup ? ` &middot; <span title="${esc(e.backup)}">a copy from before is kept</span>` : ""} ${whose(e.source) ? " &middot; " + esc(whose(e.source)) : ""}</span></span></div>`).join("")
          : `<p class="muted">Concord has no change of this list in its notes yet. It writes down what it changes itself. What you change in Mod Organizer it learns from MO2's own backups: press Import from MO2 backups. You can also write down a change yourself.</p>`}
        <div class="row" data-fs="mt-10px"><button class="btn" data-record>+ Write down a change</button><button class="btn ghost" data-import>Import from MO2 backups</button></div>${cmd("ledger show")}</div>
      <div>${decisionsPanel(d)}
        <div class="panel"><h3>Something broke since last week?</h3><p class="small muted">Pick a good and a bad play session. Concord lists the changes between them, most likely cause first, and how to undo them half at a time.</p>
          <button class="btn" data-bisect>Compare two sessions&hellip;</button>${cmd("bisect --good <session> --bad <session>")}
          ${bis ? bisectResult(bis) : ""}</div></div></div>`;
  }

  function bisectResult(b) {
    return `<div data-fs="mt-14px"><h4>Last comparison: good ${esc(b.good)}, bad ${esc(b.bad)}</h4>
      ${b.rows.length ? `<table><thead><tr><th>Likely</th><th>Change</th><th>Why Concord thinks so</th></tr></thead><tbody>${b.rows.slice(0, 6).map((r, k) => `<tr><td>${k === 0 ? badge("gold", "first") : esc(r.score.toFixed(1))}</td><td>${esc(r.entry.what)}<br><span class="small muted">${esc(day(r.entry.when))}${r.entry.backup ? " &middot; backup " + esc(r.entry.backup) : ""}</span></td><td class="small">${r.reasons.map(esc).join("<br>") || "in the window between the two sessions"}</td></tr>`).join("")}</tbody></table>`
        : `<p class="muted">${esc(b.notes[0] || "No change between the two sessions.")}</p>`}
      ${b.steps.length ? `<details class="item"><summary><span class="t">How to find it, half at a time (${b.steps.length} steps)</span></summary><div class="body"><ol class="small">${b.steps.map((s) => `<li>${esc(s)}</li>`).join("")}</ol></div></details>` : ""}
      <p class="small muted">Concord ranks the changes; you decide. Nothing is undone for you.</p><button class="btn ghost" data-act="report" data-path="state\\bisect.md">Full report</button></div>`;
  }

  // ---------- Decisions ----------
  async function decisionsView(ctx) {
    const d = await decisions(ctx.adapter);
    const body = !d ? `<div class="panel"><p class="muted">No decisions written down yet.</p></div>`
      : Object.keys(KINDS).filter((k) => k !== "redo").map((k) => {
        const items = d.items.filter((x) => x.kind === k);
        if (!items.length) return "";
        return `<div class="panel"><h3>${KINDS[k]} <span class="small muted">(${n(items.length)})</span></h3><p class="small muted">${{ "crash-verdict": "What you said about each crash. A crash you marked fixed that comes back is shown as came back.", pin: "Values you decided in files that the game or a tool rewrites on its own. Concord checks them after each launch.", setting: "Mod settings you chose, with your reason.", job: "Work you decided on for a mod, with your reason.", upstream: "Problems you or Concord reported to a mod's author.", ignore: "Findings you told Concord not to show again.", "record-conflict": "Your answers on the page Record clashes." }[k] || ""}</p>
          <table><thead><tr><th>What</th><th>Your decision</th><th>Now</th><th>When</th></tr></thead><tbody>${items.map((x) => `<tr><td class="small">${esc(x.what)}${x.mod ? `<br><span class="muted">${esc(x.mod)}</span>` : ""}</td><td class="small">${esc(x.value)}${x.why ? `<br><span class="muted">Why: ${esc(x.why)}</span>` : ""}</td><td>${stateBadge(x)}${x.now && x.state !== "same" ? `<div class="small muted">now: ${esc(x.now)}</div>` : ""}</td><td class="small muted nowrap">${esc(String(x.at || "").slice(0, 10))}</td></tr>`).join("")}</tbody></table></div>`;
      }).join("");
    return `${head()}${tabs("decisions")}
      ${d && d.unchecked ? `<div class="panel small" role="status">${badge("grey", "Not checked")} This Concord lists the decisions but does not say yet whether each pin still holds. <button class="btn ghost" data-act="check" data-title="Check pins" data-args='["pin","check"]'>&#x21BB; Check pins now</button></div>` : ""}
      ${body}${cmd("decide show --json · pin check · crashes verdict")}`;
  }

  // ---------- Hand edits ----------
  async function editsView(ctx) {
    const d = await decisions(ctx.adapter), items = d ? d.items.filter((x) => x.kind === "redo") : [];
    const lost = items.filter((x) => x.state === "lost");
    const owed = items.filter((x) => x.state === "lost" || x.state === "changed");
    return `${head()}${tabs("edits")}
      <p class="muted">Changes you made inside other authors' mods: an ini value, a record, a file. An update or a reinstall of that mod quietly puts the original back. Concord remembers each one and checks whether it is still there.</p>
      ${lost.length ? `<div class="err" role="alert"><h3>&#x26A0; ${plural(lost.length, "hand edit is", "hand edits are")} lost</h3><p>An update or a reinstall put the original file back. Each row below says how to do it again.</p></div>` : ""}
      ${items.length ? `<div class="panel"><table><thead><tr><th>Mod and file</th><th>What you changed</th><th>Now</th><th>How to do it again</th></tr></thead><tbody>${items.map((x) => `<tr><td class="small"><b>${esc(x.mod)}</b><br><span class="mono">${esc(x.file || "(no file named)")}</span></td><td class="small">${esc(x.value)}${x.why ? `<br><span class="muted">Why: ${esc(x.why)}</span>` : ""}</td><td>${stateBadge(x)}</td><td class="small">${esc(x.how || "")}</td></tr>`).join("")}</tbody></table>
        <div class="row" data-fs="mt-10px">${owed.length ? `<button class="btn primary" data-redo>Redo lost edits</button>` : ""}<button class="btn" data-act="check" data-title="Check hand edits" data-args='["redo","check"]'>&#x21BB; Check them now</button><button class="btn ghost" data-act="report" data-path="state\\redo.md">Full report</button></div></div>`
        : `<div class="panel"><p class="muted">No hand edits written down. When you change a file inside someone else's mod, write it down here. Concord then warns you when an update undoes it.</p></div>`}
      <div class="row mb16"><button class="btn" data-hand-edit>+ Write down a hand edit</button></div>
      ${cmd("redo check · redo apply --dry-run · then redo apply --yes")}`;
  }

  // ---------- Redo lost edits: the preview, then the write of exactly it ----------
  const REDO_ACTION = { write: ["gold", "Write again"], patch: ["gold", "New patch plugin"], same: ["green", "In place already"], manual: ["amber", "By hand"] };
  async function redoLost(ctx) {
    const r = await ctx.adapter.call(["redo", "apply", "--dry-run", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const p = r.exit_code === 0 ? F.lastJson(r.stdout) : null;
    if (!p || !p.plan) { F.toast(`&#x2716; ${F.lineHtml(F.firstLine(r) || "Concord could not make the preview.")}`); return; }
    const items = p.plan.items || [], write = items.filter((i) => i.action === "write" || i.action === "patch");
    const ok = await ctx.openModal(`<h2 id="modal-title">${write.length ? "Redo your lost edits?" : "Nothing Concord can write"}</h2>
      ${write.length ? `<p>Concord writes ${plural(write.length, "edit")} again, exactly as shown. Each file is backed up first and read back after; game settings and globals go into one new patch plugin (the mod's own plugin is not touched).</p>`
        : `<p>None of the lost edits is a plain value Concord can set again. Each one says what to do by hand.</p>`}
      ${items.map((i) => `<div class="panel small"><p>${badge(...(REDO_ACTION[i.action] || ["grey", i.action]))} <b>${esc(i.mod)}</b> <span class="mono">${esc(i.file || "(no file named)")}</span></p>
        ${i.winner ? `<p class="muted">The game reads ${esc(i.winner)}'s copy of this file.</p>` : ""}${i.why ? `<p class="muted">${esc(i.why)}</p>` : ""}
        ${(i.diff || []).length ? `<div class="logtail" data-fs="ws-pre">${i.diff.map(esc).join("\n")}</div>` : ""}</div>`).join("")}
      ${write.length ? `<ul class="small"><li>Close Mod Organizer and the game first: Concord refuses while they run.</li><li>A new patch plugin stays off until you turn it on in MO2.</li><li>Undo puts each file back from its backup. If anything changed since this preview, Concord writes nothing and asks for a new one.</li></ul>` : ""}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${write.length ? "Cancel" : "Close"}</button>${write.length ? `<button class="btn primary" data-close="ok">Write them</button>` : ""}</div>
      ${cmd("redo apply --dry-run · then redo apply --yes")}`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, "Redo lost edits", ["redo", "apply", "--yes"], { id: "redo" });
    if (j && j.state === "done") F.toast("&#x2714; Written again and read back. A new patch plugin: turn it on in MO2.");
    else if (j) F.toast(`&#x2716; ${F.lineHtml((j.error && j.error.first_line) || "Nothing written.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  // ---------- dialogs (writes: token first) ----------
  // a hand edit (redo add): the mod's folder and the file as the user names them; "the exact values" lets Redo lost edits
  // write them again by itself
  // v, missing: the question again with what was typed, when a needed box was empty
  async function handEdit(ctx, v, missing) {
    v = v && v.mod != null ? v : { mod: "", file: "", change: "", set: "", why: "" };
    const F_ = [["mod", "The mod", "its name in Mod Organizer"], ["file", "The file you changed", "for example: SKSE/Plugins/SomeMod.ini"], ["change", "What you changed", "for example: turned the camera shake off"],
      ["set", "The exact values (optional)", "for example: fShake=0.0"], ["why", "Why (optional)", "for example: it made me dizzy"]];
    const r = await ctx.openModal(`<h2 id="modal-title">Write down a hand edit</h2>
      <p class="small">One entry goes into Concord's notes for this list. Your mods stay as they are. With the exact values written down, Concord can put them back after an update; you see the change and say yes first.</p>
      ${F_.map(([k, t, ph]) => `<label class="small" for="edit-${k}" data-fs="block-mt-8px">${t}</label><input id="edit-${k}" type="text" data-edit="${k}" data-fs="width-100" placeholder="${ph}" value="${esc(v[k])}">`).join("")}
      ${missing ? `<p class="small" role="alert">${missing}</p>` : ""}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Write it down</button></div>
      ${cmd('redo add --mod "<mod>" --file "<file>" --change "<what>"')}`,
      (m) => m.querySelectorAll("[data-edit]").forEach((i) => i.addEventListener("input", () => { v[i.dataset.edit] = i.value.trim(); })));
    if (r !== "ok") return;
    if (!v.mod || !v.file || !v.change) return handEdit(ctx, v, "Nothing written yet: name the mod, the file and what you changed.");
    const args = ["redo", "add", "--mod", v.mod, "--file", v.file, "--change", v.change].concat(v.set ? ["--set", v.set] : [], v.why ? ["--why", v.why] : []);
    const j = await F.write(ctx, "Write down a hand edit", args, { id: "hand-edit" });
    if (j && j.state === "done") { F.toast("&#x2714; Written down."); if (F.ctx && F.ctx.rerender) F.ctx.rerender(); }
    else if (j) F.toast(`&#x2716; Not written: ${esc((j.error && j.error.first_line) || "the step did not finish")}`);
  }

  async function record(ctx, v, missing) {
    v = v && v.what != null ? v : { kind: "setting", what: "", why: "" };
    const r = await ctx.openModal(`<h2 id="modal-title">Write down a change</h2>
      <p class="small">One line goes into Concord's notes for this list (its ledger). Nothing else changes. Lines are never edited later; a wrong line is corrected by a new one.</p>
      <label class="small" for="rk">What kind of change</label><select id="rk">${[["deploy", "a new file or mod I put in"], ["update", "a mod update"], ["setting", "a setting I changed"], ["mo2", "a change in Mod Organizer (turned on, off, moved)"], ["revert", "I undid something"]].map(([k, t]) => `<option value="${k}"${k === v.kind ? " selected" : ""}>${t}</option>`).join("")}</select>
      <label class="small" for="rw" data-fs="block-mt-8px">What changed</label><input id="rw" type="text" data-fs="width-100" placeholder="for example: Frost Armour Pack 2.1.0 to 2.2.0" value="${esc(v.what)}">
      <label class="small" for="ry" data-fs="block-mt-8px">Why (optional)</label><input id="ry" type="text" data-fs="width-100" placeholder="for example: crash on equip" value="${esc(v.why)}">
      ${missing ? `<p class="small" role="alert">${missing}</p>` : ""}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Write it down</button></div>
      ${cmd('ledger record --kind <kind> --what "<what>" --why "<why>" --source user')}`,
      (m) => { m.querySelector("#rk").addEventListener("change", (e) => { v.kind = e.target.value; }); m.querySelector("#rw").addEventListener("input", (e) => { v.what = e.target.value.trim(); }); m.querySelector("#ry").addEventListener("input", (e) => { v.why = e.target.value.trim(); }); });
    if (r !== "ok") return;
    if (!v.what) return record(ctx, v, "Nothing written yet: say what changed.");
    const args = ["ledger", "record", "--kind", v.kind, "--what", v.what, "--source", "user"].concat(v.why ? ["--why", v.why] : []);
    const j = await F.write(ctx, "Write down a change", args, { id: "record" });
    if (j && j.state === "done") { F.toast("&#x2714; Written down."); if (F.ctx && F.ctx.rerender) F.ctx.rerender(); }
    else if (j) F.toast(`&#x2716; Not written: ${esc((j.error && j.error.first_line) || "the step did not finish")}`);
  }

  async function importMo2(ctx) {
    const dry = await ctx.adapter.call(["ledger", "import", "--mo2", "--dry-run"]);
    const out = (dry.stdout || "").split(/\r?\n/).filter(Boolean);
    const none = /\b0 new of\b/.test(out.join("\n"));
    const ok = dry.exit_code === 0;
    const r = await ctx.openModal(`<h2 id="modal-title">Import changes from MO2's backups?</h2>
      ${ok ? `<p>Mod Organizer keeps a backup of your mod and plugin lists each time they change. Concord can turn those into lines in its notes. This is what it would add:</p>
        <div class="logtail" data-fs="max-height-220px-overflow-auto">${out.map(esc).join("\n") || "nothing new"}</div>
        <p class="small muted">Only Concord's notes change. MO2's backups are only read. Running it twice adds nothing twice.</p>`
        : `<div class="err" role="alert"><h3>&#x2716; Concord could not read MO2's backups</h3><p class="mono small">${esc((dry.stderr || dry.stdout || "").split(/\r?\n/)[0])}</p></div>`}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button>${ok && out.length && !none ? `<button class="btn primary" data-close="ok">Import</button>` : ""}</div>
      ${cmd("ledger import --mo2 --dry-run   (then without --dry-run)")}`);
    if (r !== "ok") return;
    const j = await F.write(ctx, "Import from MO2 backups", ["ledger", "import", "--mo2"], { id: "import" });
    if (j && j.state === "done") F.toast("&#x2714; Imported.");
    else if (j) F.toast(`&#x2716; Not imported: ${esc((j.error && j.error.first_line) || "the step did not finish")}`);
  }

  async function bisect(ctx) {
    const r0 = await ctx.adapter.call(["session", "--list", "--json"]);
    let sessions = [];
    try { sessions = r0.exit_code === 0 ? F.read.sessions(JSON.parse(r0.stdout)) : []; } catch { sessions = []; }
    const v = { good: sessions[1] ? sessions[1].id : "", bad: sessions[0] ? sessions[0].id : "", symptom: "" };
    const opt = (sel) => sessions.map((s) => `<option value="${esc(s.id)}"${s.id === sel ? " selected" : ""}>${esc(day(s.started))}, ${esc(s.minutes)} min${s.crashed ? ", ended in a crash" : s.ended_note ? ", " + esc(s.ended_note) : ""}${s.profile ? " (" + esc(s.profile) + ")" : ""}</option>`).join("");
    const r = await ctx.openModal(`<h2 id="modal-title">Compare two play sessions</h2>
      ${sessions.length >= 2 ? `<p class="small">Pick a session that played well and one that went wrong. Concord lists every change written down between them, most likely cause first.</p>
        <label class="small" for="bg">Good session</label><select id="bg" data-fs="width-100">${opt(v.good)}</select>
        <label class="small" for="bb" data-fs="block-mt-8px">Bad session</label><select id="bb" data-fs="width-100">${opt(v.bad)}</select>
        <label class="small" for="bs" data-fs="block-mt-8px">What went wrong, in a few words (optional)</label><input id="bs" type="text" data-fs="width-100" placeholder="for example: crash when entering Riverwood">
        <p class="small muted">Concord only reads its notes and the game's logs for this. Nothing is changed or undone.</p>`
        : `<p>Concord needs at least two play sessions to compare. It finds them in Mod Organizer's logs; play once more through MO2 and try again.</p>`}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button>${sessions.length >= 2 ? `<button class="btn primary" data-close="ok">Compare</button>` : ""}</div>
      ${cmd("session --list --json · bisect --good <session> --bad <session> [--symptom <words>]")}`,
      (m) => { const g = (id) => m.querySelector(id); if (g("#bg")) { g("#bg").addEventListener("change", (e) => { v.good = e.target.value; }); g("#bb").addEventListener("change", (e) => { v.bad = e.target.value; }); g("#bs").addEventListener("input", (e) => { v.symptom = e.target.value.trim(); }); } });
    if (r !== "ok") return;
    if (v.good === v.bad) { F.toast("Pick two different sessions."); return; }
    await F.redraw(ctx, await F.runRead(ctx, "Compare two sessions", ["bisect", "--good", v.good, "--bad", v.bad].concat(v.symptom ? ["--symptom", v.symptom] : [])));
  }

  F.pages.push({
    route: /^history(\/|$)/,
    render: (ctx, parts) => parts[1] === "decisions" ? decisionsView(ctx) : parts[1] === "edits" ? editsView(ctx)
      : changesView(ctx, parts[1] === "entry" && parts[2] ? decodeURIComponent(parts[2]) : null),
    bind(root, ctx, parts) {
      const on = (sel, fn) => root.querySelectorAll(sel).forEach((b) => b.addEventListener("click", () => fn(ctx)));
      on("[data-record]", record); on("[data-import]", importMo2); on("[data-bisect]", bisect); on("[data-redo]", redoLost); on("[data-hand-edit]", handEdit);
      on('[data-since="mark"]', markGood);
      on('[data-since="refresh"]', () => { if (F.ctx && F.ctx.rerender) F.ctx.rerender(); });
      // review routes: #history/record, #history/import, #history/bisect open their dialog at once
      if (parts[1] === "record") record(ctx); else if (parts[1] === "import") importMo2(ctx); else if (parts[1] === "bisect") bisect(ctx);
      // #history/entry/<id>: the marked line in view
      const mark = root.querySelector && root.querySelector('.ev[aria-current="true"]');
      if (mark && mark.scrollIntoView) mark.scrollIntoView({ block: "center" });
    }
  });
  F.history = { changesView, decisions, record, importMo2, bisect, sinceGood, sinceGoodPanel, markGood, redoLost, handEdit };
})(window.Concord);
