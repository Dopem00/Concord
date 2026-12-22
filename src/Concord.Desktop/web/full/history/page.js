// History (DESIGN 4.4): three real views behind tabs, as the MVP plan's "Later" column asks.
//   #history            Changes: the ledger, newest first; "+ Write down a change" (ledger record) and "Import from MO2
//                       backups" (ledger import --mo2, a dry run shown first); the decisions as a panel beside it;
//                       "Something broke since last week?" (bisect)
//   #history/decisions  Decisions: crash verdicts, pins (values a tool keeps rewriting, with drift), settings decisions
//   #history/edits      Hand edits in other mods (redo records): still applied / lost / gone / changed
// Decisions and states come from state\decisions.json (M11, NEEDS_FROM_CLI D1); without it the page reads Concord's own
// stores (decisions\crash-verdicts.json, pins.json, redo.json) and says the states are not checked. Every write opens a
// confirm dialog and runs only with its one-time token.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, day } = C.util;

  // ---------- decisions: M11 list, or Concord's stores without their states ----------
  async function decisions(a) {
    const d = await a.read("state\\decisions.json");
    if (d) return F.read.decisions(d);
    const [cv, pins, redo] = await Promise.all([a.read("decisions\\crash-verdicts.json"), a.read("decisions\\pins.json"), a.read("decisions\\redo.json")]);
    if (!cv && !pins && !redo) return null;
    return { unchecked: true, items: [
      ...((cv && cv.verdicts) || []).map((v) => ({ kind: "crash-verdict", id: v.signature, what: v.signature, value: v.verdict, why: v.note, at: v.at, mod: v.mod })),
      ...((pins && pins.pins) || []).map((p) => ({ kind: "pin", id: p.id, what: p.file + (p.key ? " " + p.key : ""), value: p.value, why: p.why, at: p.date })),
      ...((redo && redo.edits) || []).map((r) => ({ kind: "redo", id: r.id, mod: r.mod, file: r.file, what: r.mod + "\\" + r.file, value: r.change, why: r.why, how: r.how, at: r.added }))] };
  }

  const KINDS = { "crash-verdict": "Crash verdicts", pin: "Pinned values", setting: "Settings you decided", job: "Jobs you decided", upstream: "Findings sent upstream", ignore: "Things you told Concord to ignore", redo: "Hand edits in other mods" };
  const SHORT = { "crash-verdict": "crash", pin: "pinned value", setting: "setting", job: "job", upstream: "upstream", ignore: "ignored", redo: "hand edit" };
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

  // ---------- Changes ----------
  async function changesView(ctx) {
    const a = ctx.adapter, [ledger, d, bis] = await Promise.all([F.ledger.read(a), decisions(a), a.read("state\\bisect.json")]);
    return `${head()}${tabs("")}
      <div class="grid2"><div class="panel timeline"><h3>Changes</h3>
        ${ledger && ledger.length ? ledger.map((e) => `<div class="ev"><span class="small muted">${esc(day(e.when))}${e.approx ? " (about)" : ""}</span><span>${badge(...(F.ledger.KIND[e.kind] || ["grey", e.kind]))}</span><span>${esc(e.what)}${e.corrected ? ` ${badge("grey", "corrected")}` : ""}<br><span class="small muted">${e.why ? "Why: " + esc(e.why) : "No reason written down"}${e.backup ? " &middot; backup " + esc(e.backup) : ""} ${whose(e.source) ? " &middot; " + esc(whose(e.source)) : ""}</span></span></div>`).join("")
          : `<p class="muted">Nothing written down yet. Concord adds a line for every change it makes; you can add your own, or bring in MO2's backups.</p>`}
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
        return `<div class="panel"><h3>${KINDS[k]} <span class="small muted">(${n(items.length)})</span></h3><p class="small muted">${{ "crash-verdict": "What you said about each crash. A crash you marked fixed that comes back is shown as came back.", pin: "Values you decided in files that the game or a tool rewrites on its own. Concord checks them after each launch.", setting: "Mod settings you chose, with your reason.", job: "Work you decided on for a mod, with your reason.", upstream: "Problems you or Concord reported to a mod's author.", ignore: "Findings you told Concord not to show again." }[k] || ""}</p>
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
    return `${head()}${tabs("edits")}
      <p class="muted">Changes you made inside other authors' mods: an ini value, a record, a file. An update or a reinstall of that mod quietly puts the original back. Concord remembers each one and checks whether it is still there.</p>
      ${lost.length ? `<div class="err" role="alert"><h3>&#x26A0; ${plural(lost.length, "hand edit is", "hand edits are")} lost</h3><p>An update or a reinstall put the original file back. Each row below says how to do it again.</p></div>` : ""}
      ${items.length ? `<div class="panel"><table><thead><tr><th>Mod and file</th><th>What you changed</th><th>Now</th><th>How to do it again</th></tr></thead><tbody>${items.map((x) => `<tr><td class="small"><b>${esc(x.mod)}</b><br><span class="mono">${esc(x.file || "(no file named)")}</span></td><td class="small">${esc(x.value)}${x.why ? `<br><span class="muted">Why: ${esc(x.why)}</span>` : ""}</td><td>${stateBadge(x)}</td><td class="small">${esc(x.how || "")}</td></tr>`).join("")}</tbody></table>
        <div class="row" data-fs="mt-10px"><button class="btn" data-act="check" data-title="Check hand edits" data-args='["redo","check"]'>&#x21BB; Check them now</button><button class="btn ghost" data-act="report" data-path="state\\redo.md">Full report</button></div></div>`
        : `<div class="panel"><p class="muted">No hand edits written down. When you change a file inside someone else's mod, tell Concord (command line: <span class="mono">concord redo add</span>), and it warns you when an update undoes it.</p></div>`}
      ${cmd("redo check")}`;
  }

  // ---------- dialogs (writes: token first) ----------
  async function record(ctx) {
    const v = { kind: "setting", what: "", why: "" };
    const r = await ctx.openModal(`<h2 id="modal-title">Write down a change</h2>
      <p class="small">One line goes into Concord's notes for this list (its ledger). Nothing else changes. Lines are never edited later; a wrong line is corrected by a new one.</p>
      <label class="small" for="rk">What kind of change</label><select id="rk">${[["deploy", "a new file or mod I put in"], ["update", "a mod update"], ["setting", "a setting I changed"], ["mo2", "a change in Mod Organizer (turned on, off, moved)"], ["revert", "I undid something"]].map(([k, t]) => `<option value="${k}"${k === "setting" ? " selected" : ""}>${t}</option>`).join("")}</select>
      <label class="small" for="rw" data-fs="block-mt-8px">What changed</label><input id="rw" type="text" data-fs="width-100" placeholder="for example: Frost Armour Pack 2.1.0 to 2.2.0">
      <label class="small" for="ry" data-fs="block-mt-8px">Why (optional)</label><input id="ry" type="text" data-fs="width-100" placeholder="for example: crash on equip">
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Write it down</button></div>
      ${cmd('ledger record --kind <kind> --what "<what>" --why "<why>" --source user')}`,
      (m) => { m.querySelector("#rk").addEventListener("change", (e) => { v.kind = e.target.value; }); m.querySelector("#rw").addEventListener("input", (e) => { v.what = e.target.value.trim(); }); m.querySelector("#ry").addEventListener("input", (e) => { v.why = e.target.value.trim(); }); });
    if (r !== "ok" || !v.what) { if (r === "ok") F.toast("Nothing written: say what changed."); return; }
    const args = ["ledger", "record", "--kind", v.kind, "--what", v.what, "--source", "user"].concat(v.why ? ["--why", v.why] : []);
    const j = await F.write(ctx, "Write down a change", args, { id: "record" });
    if (j && j.state === "done") F.toast("&#x2714; Written down.");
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
    await F.runRead(ctx, "Compare two sessions", ["bisect", "--good", v.good, "--bad", v.bad].concat(v.symptom ? ["--symptom", v.symptom] : []));
  }

  F.pages.push({
    route: /^history(\/|$)/,
    render: (ctx, parts) => parts[1] === "decisions" ? decisionsView(ctx) : parts[1] === "edits" ? editsView(ctx) : changesView(ctx),
    bind(root, ctx, parts) {
      const on = (sel, fn) => root.querySelectorAll(sel).forEach((b) => b.addEventListener("click", () => fn(ctx)));
      on("[data-record]", record); on("[data-import]", importMo2); on("[data-bisect]", bisect);
      // review routes: #history/record, #history/import, #history/bisect open their dialog at once
      if (parts[1] === "record") record(ctx); else if (parts[1] === "import") importMo2(ctx); else if (parts[1] === "bisect") bisect(ctx);
    }
  });
  F.history = { decisions, record, importMo2, bisect };
})(window.Concord);
