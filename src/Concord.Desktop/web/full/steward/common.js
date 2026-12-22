// The SkySteward cards' shared parts (lane guistewardcards1221; the features are ported from SkySteward by Piranha91):
// the Home card frame with its four states (not checked yet, greyed, error, normal), the newest file of a workspace
// folder, a safe read that turns a damaged file into an error line, the run of a read-only plan, and the two sentences
// every card keeps word for word from SkySteward's tools: a hit is a candidate, not a fix; a date is a reason to check, not proof.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, cmd } = C.util;

  const CANDIDATE = "Every hit is a candidate, not a fix: read its page or its records before you install anything.";
  const DATE = "A date is a reason to check, not proof.";
  const CREDIT = `<p class="small muted">From SkySteward by Piranha91, ported into Concord with permission.</p>`;

  // a read that never throws: { data } or { error: one plain line } (a damaged file, a refused path)
  async function read(a, path) {
    try { return { data: await a.read(path) }; }
    catch (e) { return { error: `${path} could not be read (${(e && (e.message || e.code)) || "unknown reason"})` }; }
  }

  // the newest file in a folder whose name matches re (the CLI's names carry a sortable time stamp), or null
  async function newest(a, dir, re) {
    const list = await a.list(dir).catch(() => []);
    const names = list.map((e) => e.name).filter((n) => re.test(n)).sort();
    return names.length ? dir + "\\" + names[names.length - 1] : null;
  }
  async function folders(a, dir) {
    const list = await a.list(dir, { folders: true }).catch(() => []);
    return list.filter((e) => e.folder).map((e) => e.name).sort();
  }
  async function files(a, dir, re) {
    const list = await a.list(dir).catch(() => []);
    return list.map((e) => e.name).filter((n) => re.test(n)).sort().map((n) => dir + "\\" + n);
  }

  // yyyyMMdd-HHmmss, the CLI's own stamp form (new output files never overwrite)
  function stamp(d) {
    const t = d || new Date(), p = (x) => String(x).padStart(2, "0");
    return `${t.getFullYear()}${p(t.getMonth() + 1)}${p(t.getDate())}-${p(t.getHours())}${p(t.getMinutes())}${p(t.getSeconds())}`;
  }
  async function root(a) { const i = await a.info().catch(() => ({})); return (i.workspace && i.workspace.root) || ""; }

  // the Home card: kind = "" | "warn" | "good" | "gone" (greyed) | "urgent" (an error)
  function card({ href, icon, title, kind, tag, big, small, foot, run }) {
    return `<a class="card${kind ? " " + kind : ""}" href="#${href}">
      <div class="head"><span aria-hidden="true">${icon}</span><h3>${esc(title)}</h3>${tag || ""}</div>
      <div class="big">${big}</div>${small ? `<div class="small${kind === "gone" ? "" : " muted"}">${small}</div>` : ""}
      <div class="foot"><span>${foot || ""}</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${run ? cmd(run) : ""}</a>`;
  }
  const notYet = (o) => card(Object.assign({ tag: badge("grey", "Not checked yet") }, o));
  // a CLI line the error map knows (an older concord.exe, a step that needs the list read first) in its plain words,
  // anything else as it is (rctest1221: a card said "error: unknown command 'catalog' - 'concord help' lists them")
  const plain = (line) => {
    const x = C.errors.explain({ first_line: line });
    return x.id === "other" ? esc(line) : `${esc(x.title)}. ${x.html ? x.body : esc(x.body)}`;
  };
  const failed = (o, line) => card(Object.assign({ kind: "urgent", tag: badge("red", "Could not read"), big: "Concord could not read what it saved for this card.", small: plain(line) }, o));

  // a panel for an error inside a detail view
  const errorPanel = (line) => `<div class="panel" role="alert">${badge("red", "Could not read")} ${plain(line)}<p class="small muted">Press Check again; if it stays, the file may have been cut off by a crash. Concord writes a new one each time.</p></div>`;

  // a read-only plan of one or more steps (the page fills in when it ends). A step that did not do its work (a refused
  // patches age: a plugin not in the profile, an --out of the same second) leaves the page showing the file before; the
  // plan's end is read here, a toast says so at once and the card keeps a line (Grok p356 (3))
  const refused = new Map();   // title -> { html, at }
  // the plans running now, by title: their buttons say so and wait (re-tests 21 Dec, B12: Look now did not change for 20 s)
  const busy = new Set();
  const running = (prefix) => [...busy].some((t) => t.startsWith(prefix));
  // after(o): called once the plan's end is noted here (search.js draws its page again then)
  async function runSteps(ctx, title, steps, after) {
    const id = await F.start(ctx, { title, steps: steps.map((args, i) => ({ id: args[0] + (i ? "-" + i : ""), label: title, args })) });
    if (id) {
      F.toast(`&#x23F3; ${esc(title)}: running. The page fills in when it ends.`);
      busy.add(title);
      document.querySelectorAll("[data-steward-run]").forEach((b) => { if (b.dataset.title === title) { b.disabled = true; b.innerHTML = "&#x23F3; Running&hellip;"; } });
      if (F.ended) F.ended(ctx, id).then((j) => {
        busy.delete(title);
        const o = outcome(j);
        if (o.ok) refused.delete(title);
        else {
          refused.set(title, { html: o.offline || F.lineHtml(o.line), at: Date.now() });
          F.toast(o.offline ? `${esc(title)}: ${o.offline}` : `&#x2716; ${esc(title)}: Concord did not finish it (${F.lineHtml(o.line)}). The page still shows the answer before.`);
        }
        if (after) after(o);
      });
    }
    return id;
  }
  // the card's line for the last plan whose title starts with prefix, when it did not finish; "" otherwise. rest: what
  // the page shows instead (search.js: no saved answer yet)
  function refusedNote(prefix, rest) {
    let last = null;
    for (const [t, r] of refused) if (t.startsWith(prefix) && (!last || r.at > last.r.at)) last = { t, r };
    return last ? `<p class="small" role="alert" data-part="refused">${badge("red", "Not done")} The last run (${esc(last.t)}) did not finish: ${last.r.html.replace(/\.$/, "")}. ${rest == null ? "What shows here is the answer before it." : rest}</p>` : "";
  }
  // buttons data-steward-run='[[args],[args]]' run their steps
  document.addEventListener("click", async (e) => {
    const b = e.target.closest("[data-steward-run]");
    if (!b || !F.ctx || b.disabled) return;
    e.preventDefault();
    await runSteps(F.ctx, b.dataset.title || "Check", JSON.parse(b.dataset.stewardRun));
  });
  const runButton = (title, steps, label, opts) => busy.has(title)
    ? `<button class="btn" data-title="${esc(title)}" data-steward-run="${esc(JSON.stringify(steps))}" disabled>&#x23F3; Running&hellip;</button>`
    : `<button class="btn${opts && opts.primary ? " primary" : ""}" data-title="${esc(title)}" data-steward-run="${esc(JSON.stringify(steps))}"${opts && opts.disabled ? " disabled" : ""}>${label}</button>`;

  // the way without an AI app, for a card whose work an AI app usually starts (no-AI re-test 21 Dec, B5: Patch search,
  // Author advice and Patch tracking only said "ask your AI app"): what the window does instead, then the command-line
  // steps, each with a Copy button (the window's generic data-act="copy"). steps: [{ say, cmd }] (cmd without "concord ")
  function noAi({ intro, window: w, steps }) {
    const rows = (steps || []).map((s) => `<li><span>${s.say}</span>${s.cmd ? `<div class="row b-mt4"><span class="pathbox mono small" data-fs="ws-pre">.\\concord.exe ${esc(s.cmd)}</span>
      <button class="btn ghost" data-act="copy" data-text="${esc(".\\concord.exe " + s.cmd)}">&#x2398; Copy</button></div>` : ""}</li>`).join("");
    return `<div class="panel" data-part="no-ai"><h3>Without an AI app</h3>${intro ? `<p>${intro}</p>` : ""}${w ? `<p>${w}</p>` : ""}
      ${rows ? `<p class="small">On the command line: open a terminal (PowerShell) in Concord's folder, the one with concord.exe, and run (PowerShell needs the <span class="mono">.\\</span> in front):</p><ol class="small">${rows}</ol>
      <p class="small muted">The card fills in from what these commands save. They read your list and write only Concord's own notes.</p>` : ""}</div>`;
  }

  // a Nexus page link from a mod id
  const page = (id, text) => id ? C.util.ext(`https://www.nexusmods.com/skyrimspecialedition/mods/${id}`, text || `Nexus page ${id}`) : "";
  const short = (p) => String(p || "").split("\\").pop();

  // a write's ended job: ok only when every step ended with exit 0 (the Steward commands refuse with exit 2, which the
  // window's job list counts as "done with warnings"); line = the refusal itself: the last REFUSED or error: line, else
  // the step's error line, else the first thing the command said (a log that starts with a normal line; Grok p356 (3))
  function outcome(j) {
    if (!j) return { ok: false, line: "it did not start" };
    const bad = (j.steps || []).find((s) => s.exit_code != null && s.exit_code !== 0 && !s.incomplete);
    const log = (j.log || []).map((l) => String(l).trim()).filter(Boolean);
    const refusal = log.filter((l) => /^(REFUSED\b|error:)/i.test(l)).pop();
    const line = (refusal || (j.error && j.error.first_line) || log[0] || "").trim();
    // a Nexus lookup with the Internet off and no saved answer: the error map's plain words for it (B3)
    const x = bad && C.errors.explain(Object.assign({ first_line: line }, j.error && { error_key: j.error.error_key }));
    return { ok: j.state === "done" && !bad, line: line || j.state, offline: x && x.id === "lookup-offline" ? x.body : null };
  }

  F.steward = { noAi, running, outcome, refusedNote, CANDIDATE, DATE, CREDIT, read, newest, folders, files, stamp, root, card, notYet, failed, errorPanel, runSteps, runButton, page, short };
})(window.Concord);
