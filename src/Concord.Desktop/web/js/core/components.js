// Shared pieces: the card tile, the detail frame (What / Why / What to do), Known fixes first, empty states, the error
// panel, progress rows, the dialog. Each returns HTML; buttons carry data-action, and app.js handles every click in one
// place (so a page never talks to the adapter from inline handlers: the CSP allows no inline script).
window.Concord = window.Concord || {};
(function (C) {
  const { esc, badge, cmd, ext, n, day, secs, about } = C.util;

  const LEVEL = {
    needs: { cls: "urgent", badge: "red", word: "Needs you" },
    look: { cls: "warn", badge: "amber", word: "Worth a look" },
    ref: { cls: "", badge: "grey", word: "For reference" },
    ok: { cls: "good", badge: "green", word: "Fine" },
    gone: { cls: "gone", badge: "grey", word: "" },
    empty: { cls: "gone", badge: "grey", word: "Not checked yet" },
    error: { cls: "urgent", badge: "red", word: "Could not read" }
  };

  // t: { id, icon, title, level, badgeText, big, small, fix, foot, href, cmd }
  function cardTile(t) {
    const L = LEVEL[t.level] || LEVEL.ref;
    return `<a class="card ${L.cls}" href="${esc(t.href)}" data-card="${esc(t.id)}" data-level="${esc(t.level)}">
      <div class="head"><span aria-hidden="true">${t.icon}</span><h3>${esc(t.title)}</h3>${badge(L.badge, t.badgeText || L.word)}</div>
      <div class="big">${t.big || ""}</div>
      ${t.fix ? `<div class="fix"><b>&#x2605; ${esc(t.fixLabel || "Fix first")}:</b> ${t.fix}</div>` : ""}
      ${t.small ? `<div class="small${t.level === "gone" ? "" : " muted"}">${t.small}</div>` : ""}
      <div class="foot"><span>${t.foot || ""}</span><span class="sp"></span><span class="go">${esc(t.go || "Open")} &#x2192;</span></div>
      ${t.cmd ? cmd(t.cmd) : ""}</a>`;
  }

  // d: { title, plan (card id for Check again), report (workspace path), cmd, what, why, todo, body }
  function detailFrame(d) {
    return `<div class="crumbs"><a href="#home">Home</a> &rsaquo; ${esc(d.title)}</div>
      <div class="row spread"><h1>${esc(d.title)}</h1>
        <div class="row">
          <button class="btn" data-action="check" data-card="${esc(d.plan)}">&#x21BB; Check again</button>
          <button class="btn" data-action="copy-card" data-card="${esc(d.plan)}">&#x2398; Copy as text</button>
          ${d.report ? `<button class="btn ghost" data-action="report" data-path="${esc(d.report)}">Full report</button>` : ""}
          <span class="copied" aria-live="polite"></span></div></div>
      ${d.cmd ? cmd(d.cmd + (d.report ? "   → " + d.report : "")) : ""}
      ${d.what != null ? `<div class="wwd"><div><h4>What this is</h4>${d.what}</div><div><h4>Why it matters</h4>${d.why}</div><div><h4>What to do</h4>${d.todo}</div></div>` : ""}
      ${d.body || ""}`;
  }

  // fixes: [{ fix: { name, url, own, line, source, installed_in, crashed_since, order_known }, forText, crash, verdict }]; a fix
  // already in the list says so (and offers to mark an older crash fixed) instead of reading as one to install. order_known
  // false (no install time or no crash time; Grok p351): "Installed" only, nothing about older or newer
  // the CLI's line repeats the fix's name, author and link before its text ("KNOWN FIX: X by Y (https://...) - text"); the
  // table has them in its own columns, so only the text is shown (no-AI re-test 21 Dec, B16)
  // a bracket with a raw address ("(SkyrimSE.exe+01B4D9F, ...)") says nothing to a player: the crash's own row has it
  const noAddress = (s) => String(s || "").replace(/\s*\([^()]*\b[\w-]+\.(?:exe|dll)\+[0-9A-F]{4,}[^()]*\)/gi, "");
  const fixText = (fix) => noAddress( String(fix.line || "").replace(/^\s*(?:KNOWN|INSTALLED) FIX:\s*/i, "").replace(/^.*?\(https?:\/\/[^)]*\)\s*-\s*/i, "").replace(/\s*\(https?:\/\/[^)]*\)/g, ""));
  // the part with a function's name ("...: Mutex::Lock on a null cell") is for mod authors: it goes under Details
  // (firstday023 F5). A line that is nothing else stays whole
  function fixParts(fix) {
    const all = fixText(fix), plain = all.replace(/\s*\([^()]*\w::\w[^()]*\)/g, "").replace(/\s*[:;,]\s+[^:;,]*\w::\w.*$/, "").trim();
    return plain && plain !== all.trim() && !/\w::\w/.test(plain) ? { plain, code: all } : { plain: all, code: "" };
  }
  function knownFixes(fixes, intro, after, title) {
    if (!fixes.length) return "";
    return `<div class="panel fixfirst" data-part="known-fixes"><h2>&#x2605; ${title || "Known fixes first"}</h2>
      <p class="muted small">${intro || "Published fix mods made for exactly these problems. Each line says where the match comes from."}</p>
      <table><thead><tr><th>Fix</th><th>For</th><th>What it fixes</th><th></th></tr></thead><tbody>
      ${fixes.map(({ fix, forText, crash, verdict }) => `<tr data-fix="${esc(fix.name)}"><td><b>${esc(fix.name)}</b>${fix.own ? ' <span class="badge b-grey">by Concord\'s author</span>' : ""}
        ${fix.installed_in ? `<br>${fix.crashed_since && fix.order_known !== false ? badge("amber", "Installed, crashed again since") : badge("green", "Installed")} ${fix.installed_in !== fix.name ? `<span class="small muted">mod ${esc(fix.installed_in)}</span>` : ""}` : ""}</td><td>${esc(forText)}</td>
        <td class="small">${esc(fixParts(fix).plain)}${fix.source || fixParts(fix).code ? `<details class="small muted"><summary class="pointer">Details for mod authors</summary>${fixParts(fix).code ? `${esc(fixParts(fix).code)}${fix.source ? "<br>" : ""}` : ""}${fix.source ? `Source: ${esc(noAddress(fix.source))}` : ""}</details>` : ""}</td>
        <td>${fix.installed_in && !fix.crashed_since && crash != null && !verdict ? `<button class="btn" data-action="verdict" data-n="${esc(crash)}" data-v="fixed">Mark crash ${esc(crash)} fixed</button>` : ext(fix.url, fix.url && fix.url.includes("nexusmods.com") ? "Nexus page" : "Page")}</td></tr>`).join("")}
      </tbody></table>${after ? `<p class="small muted mt8">${after}</p>` : ""}</div>`;
  }

  // e: { title, body (html), action: { label, action, card } }
  function emptyState(e) {
    return `<div class="empty" data-part="empty"><h3>${esc(e.title)}</h3><p class="muted">${e.body}</p>
      ${e.action ? `<div class="row"><button class="btn primary" data-action="${esc(e.action.action)}" data-card="${esc(e.action.card || "")}">${esc(e.action.label)}</button></div>` : ""}
      ${e.cmd ? cmd(e.cmd) : ""}</div>`;
  }

  const ACTION_BUTTONS = {
    retry: (card) => `<button class="btn" data-action="check" data-card="${esc(card || "")}">Try again</button>`,
    patient: (card) => `<button class="btn" data-action="check" data-card="${esc(card || "")}" data-patient="1">Try again with more time</button>`,
    copy: () => `<button class="btn ghost" data-action="copy-detail">Copy details</button>`,
    settings: () => `<a class="btn" href="#settings">Open Settings</a>`,
    "run-rest": (card, job) => job ? `<button class="btn" data-action="run-rest" data-job="${esc(job)}">Run the rest</button>` : ""
  };

  // x: errors.explain(...) result; opts: { card, job }
  function errorPanel(x, opts) {
    const o = opts || {};
    return `<div class="err" role="alert" data-part="error" data-error="${esc(x.id)}"><h3>&#x2716; ${esc(x.title)}</h3><p>${x.html ? x.body : esc(x.body)}</p>
      <details><summary class="small muted pointer">Technical detail</summary><div class="logtail detail mt6">${esc(x.detail)}</div></details>
      <div class="row mt10">${x.actions.map((a) => (ACTION_BUTTONS[a] || (() => ""))(o.card, o.job)).join("")}</div></div>`;
  }

  const STEP_ICON = { done: "&#x2714;", running: "&#x25B6;", wait: "&#x25CB;", failed: "&#x2716;", stopped: "&#x25A0;", skipped: "&#x2013;", left: "&#x2013;" };
  const STEP_WORD = { done: "done", running: "running", wait: "waiting", failed: "failed", stopped: "stopped by you", skipped: "did not run", left: "left out" };

  // ---------- how far a check is: by time, not by count ----------
  // The lead's test on the owner's list (22 Dec): 73 % after 4 s, then nothing for 85 s, then 99 % for the last step's
  // 54 s. A step has many parts and its count belongs to one of them, so a small first part at its total read as the
  // whole step. A step now weighs its time in the last finished check that ran it (this window's jobs, the kept history,
  // or the times the host keeps past it), else a typical time for the list's size, and moves through it part by part.
  // seconds measured on that list (4,225 mods, 3,767 plugins) and what they grow with; records and hccheck: a big list's
  // typical time. parts: the step's parts in their order with their seconds, as Concord's lines name them
  const REF = { mods: 4225, plugins: 3767 };
  const TYPICAL = {
    extract: { s: 103, by: "mods", parts: [["listing the mod folders", 1], ["reading the archive indexes", 1.6], ["fingerprinting mods", 29.4], ["saving the file hashes (folders checked)", 1.5],
      ["reading the plugin headers", 1], ["parsing the scripts", 4], ["LOOT's notes: plugins checked", 2.7], ["reading the mods' Nexus ids (meta.ini)", 2.2], ["reading mod data", 52], ["reading the mods' catalogs", 7.6]] },
    records: { s: 200, by: "plugins" }, hccheck: { s: 700, by: "plugins", parts: [["", 30], ["houseCARL check", 670]] },
    crashes: { s: 3 }, dlls: { s: 12, by: "mods" }, saves: { s: 1 }, loot: { s: 10, by: "plugins" },
    conflicts: { s: 54, by: "mods", parts: [["listing the mod folders", 1], ["reading the archive indexes", 1.6], ["comparing the files more than one mod provides", 48], ["saving the file hashes (folders checked)", 3.4]] },
    nexus: { s: 120, by: "mods" }
  };
  // the list's size as the window knows it (status, or the wizard's own reading before a first check); null: not known
  function listSize(k) {
    const app = C.app || {};
    return Number((app.status && app.status[k]) || (app.listCounts && app.listCounts[k])) || null;
  }
  // a finished step's own parts: [[name, seconds]], a name once; null when it kept none (a check of an older window)
  function partsOf(s) {
    if (!s.parts || s.part_e0 == null) return null;
    const by = new Map();
    for (const [name, took] of s.parts.concat([[s.part, s.elapsed_s - s.part_e0]])) by.set(name, (by.get(name) || 0) + Math.max(0, took));
    return Array.from(by);
  }
  // what a step takes: { s: seconds, parts: [[name, seconds]] | null }; null when nothing is known of it
  function expected(s) {
    const past = ((C.app && C.app.jobs) || []).filter((j) => j.state === "done").sort((p, q) => String(p.ended || "").localeCompare(String(q.ended || "")))
      .map((j) => j.steps.find((x) => x.id === s.id && x.state === "done" && x.elapsed_s > 0)).filter(Boolean).pop()
      || (C.app && C.app.a && C.app.a.stepTimes && C.app.a.stepTimes[s.id]);
    const typical = TYPICAL[s.id] || TYPICAL[(s.args || [])[0]];
    if (past && past.elapsed_s > 0) return { s: Math.max(0.5, past.elapsed_s), parts: partsOf(past) || (typical && typical.parts) || null };
    if (!typical) return null;
    const size = typical.by && listSize(typical.by);
    return { s: Math.max(1, typical.s * (size ? size / REF[typical.by] : 1)), parts: typical.parts || null };
  }
  // the share of a time that has gone by when `s` seconds were expected: even up to 90 %, then ever slower, never all
  const gone = (t, s) => { const r = t / s; return r <= 0.9 ? r : 1 - 0.09 / r; };
  // how far a running step is, 0..1 and never 1. Each part takes its share of what is left, so a part that did not run
  // is skipped and one nobody expected (a first Nexus question) moves it on slowly instead of using up the step.
  function stepShare(s, exp) {
    const el = s.elapsed_s || 0;
    // no part and no time (nothing but a count): the count
    if (!s.part && !el) return s.total ? Math.min(0.99, s.done / s.total) : 0;
    if (!exp) {
      const byTime = el / (el + 60);
      return s.total ? (byTime + Math.min(1, s.done / s.total)) / 2 * 0.99 : byTime;
    }
    if (!exp.parts) return gone(el, exp.s);
    const all = exp.parts.reduce((a, p) => a + p[1], 0) || 1, seen = new Set();
    // tookAll / wantAll: this run's pace against the expected one, by the parts behind it (a slow PC, a cold disk)
    const known = Math.max(5, exp.s / 10);
    let pos = 0, next = 0, tookAll = known, wantAll = known;
    const take = (name, took, inside) => {
      const i = seen.has(name) ? -1 : exp.parts.findIndex((p, k) => k >= next && p[0] === name);
      seen.add(name);
      if (i < 0) { pos += (1 - pos) * 0.5 * took / (took + 120); return; }
      const want = exp.s * exp.parts[i][1] / all;
      const rest = exp.parts.slice(i).reduce((a, p) => a + p[1], 0) || 1;
      pos += (1 - pos) * Math.min(0.98, exp.parts[i][1] / rest) * (inside ? inside(Math.max(0.5, want * tookAll / wantAll)) : 1);
      if (!inside && name) { tookAll += took; wantAll += want; }
      next = i + 1;
    };
    for (const [name, took] of s.parts || []) take(name, took);
    const t = Math.max(0, el - (s.part_e0 || 0));
    // the part Concord works on: half its count, half its time (a part's last items are often its biggest)
    take(s.part || "", t, (want) => {
      const byTime = s.eta_s > 0 ? t / (t + s.eta_s) : gone(t, want);
      return s.total ? (byTime + Math.min(1, s.done / s.total)) / 2 : byTime;
    });
    return Math.min(0.99, pos);
  }
  // a step's own bar: how far the whole step is, not its part (the words beside it have the part's count); never full
  // while it runs
  function stepPct(s) { return s.state === "done" || s.state === "left" ? 100 : s.state === "running" ? Math.min(99, Math.floor(100 * stepShare(s, expected(s)))) : s.total ? Math.min(100, Math.round(100 * s.done / s.total)) : 0; }
  // the overall % of a running job never goes back (no-AI re-test 21 Dec: 23 % -> 5 % -> 23 % on the first check), nor
  // does a step's: the highest shown so far stays until the job ends.
  const highest = new Map();
  function pcts(job) {
    const key = job.id + "|" + (job.started || ""), was = highest.get(key) || { all: 0, steps: [] };
    // a step nothing is known of weighs a small step's time
    const w = job.steps.map((s) => (expected(s) || { s: 15 }).s), sum = w.reduce((a, x) => a + x, 0) || 1;
    const share = job.steps.map((s) => s.state === "running" ? stepShare(s, expected(s)) : stepPct(s) / 100);
    const all = 100 * share.reduce((a, x, i) => a + x * w[i], 0) / sum, steps = job.steps.map(stepPct);
    if (job.state !== "running") { highest.delete(key); return { all: Math.round(all), steps }; }
    const now = { all: Math.min(99, Math.max(Math.floor(all), was.all)), steps: steps.map((p, i) => job.steps[i].state === "running" ? Math.max(p, was.steps[i] || 0) : p) };
    highest.set(key, now);
    return now;
  }
  function jobPct(job) { return job.steps.length ? pcts(job).all : 0; }
  // the total beside a running job's name; a check an earlier window started sends this one no lines: no number for it
  const jobPctText = (job) => job.adopted ? "running" : `${jobPct(job)}%`;
  // remaining time of the running step's current part, from that part's own rate (C.util.partTime); null when there is
  // none to give, or once the count has stood still for longer than the estimate said
  function stepEta(s, now) {
    const t = C.util.partTime(s, now == null ? Date.now() : now);
    return t && t.left != null ? t.left : null;
  }
  // the words on the right of a running step: the part's estimate, else its count and how long it has worked (ticking
  // every second, bridge-adapter), else how long it has worked
  function runningWords(s, now) {
    const t = C.util.partTime(s, now == null ? Date.now() : now);
    const el = s.elapsed_s >= 1 ? secs(s.elapsed_s) : "";
    if (t && t.stalled) return `taking longer than expected${el ? `, working ${el}` : ""}`;
    // the last seconds of a part give no number: a part's last item is often its slowest (no "about 1 s" that stays)
    if (t && t.left != null) return t.left < 5 ? `finishing ${s.part ? "this part" : "up"}${el ? `, working ${el}` : ""}` : `${about(t.left)} left${s.part ? " in this part" : ""}`;
    // a count still at 0 says nothing beside the time ("0 of 4, working 30 s")
    if (s.total && (s.done || !el)) return `${n(s.done)} of ${n(s.total)}${el ? `, working ${el}` : ""}`;
    return el ? `working, ${el}` : "started";
  }

  // Concord's newest log line without its time stamp ("[  108.8s] fingerprinted 4100/4225 mods" -> "fingerprinted ...")
  // the step's own line where the page keeps it: two steps of a job can run at once
  const lastLine = (job, s) => String((s && s.last) || (job.log || []).filter((l) => String(l).trim()).slice(-1)[0] || "").replace(/^\[\s*[\d.]+s\]\s*/, "").slice(0, 160);

  // what a waiting step waits for: the host's words for a run of this window ("waiting for the plugin check to finish"), the
  // command for another Concord ("... to finish: concord extract (pid 1, since 03:10:00)")
  function waitWords(s) {
    const other = /^waiting for another .* to finish(?:: (.+?)(?: \(pid .*)?)?$/.exec(s.waiting || "");
    return !other ? s.waiting : other[1] ? `waiting for ${other[1]} in another Concord to finish` : "waiting for another Concord to finish";
  }

  // a check whose window was closed before its end: which steps this window still does
  function resumedLine(job) {
    const left = (job.resumed || []).map((i) => job.steps[i] && job.steps[i].label).filter(Boolean);
    return left.length ? `The window was closed before "${job.title}" was finished. Concord now goes on with what was missing: ${left.join(", ")}.`
      : `"${job.title}" finished while the window was closed. Its results are on the cards.`;
  }
  function progressRows(job, opts) {
    const o = opts || {};
    const p = pcts(job), pct = job.steps.length ? p.all : 0;
    return `<div class="panel" data-part="progress" data-job="${esc(job.id)}">
      <div class="row spread"><b>${esc(job.title)}: ${job.state === "running" ? jobPctText(job) : STEP_WORD[job.state] || esc(job.state)}</b>
        ${job.offline ? '<span class="muted small">Nexus not asked for this check</span>' : ""}</div>
      ${job.resumed && job.state === "running" ? `<p class="small muted" data-part="resumed">${esc(resumedLine(job))}</p>` : ""}
      <div class="bar overall" role="progressbar" aria-valuenow="${pct}" aria-valuemin="0" aria-valuemax="100" aria-label="Overall progress"><i data-pct="${pct}"></i></div>
      ${job.steps.map((s, i) => {
        // a step waiting for another Concord (the workspace lock, or the window's queue) says so in its row
        const right = s.state === "done" ? (s.note ? esc(s.note) : `done in ${secs(s.elapsed_s)}`) : s.waiting && (s.state === "running" || s.state === "wait") ? esc(waitWords(s))
          : s.state === "running" ? runningWords(s) : STEP_WORD[s.state];
        // the running step shows Concord's newest line under its label, so a long step without counts (records, the
        // last parts of the plugin check) still shows that it works (test_noai finding 9 d, e)
        const line = s.state === "running" && !s.waiting ? lastLine(job, s) : "";
        // the line names the part the count belongs to
        const last = line && s.part && !line.startsWith(s.part) ? `${s.part} - ${line}` : line;
        return `<div class="prog" data-step="${esc(s.id)}" data-state="${esc(s.state)}"><span aria-hidden="true" class="state-${esc(s.state)}">${STEP_ICON[s.state] || ""}</span><span>${esc(s.label)} ${cmd((s.args || []).join(" "))}${last ? `<span class="small muted mono lastline" data-part="last-line">${esc(last)}</span>` : ""}</span>
          <span><span class="bar" role="progressbar" aria-valuenow="${p.steps[i]}" aria-valuemin="0" aria-valuemax="100" aria-label="${esc(s.label)}"><i data-pct="${p.steps[i]}"></i></span></span><span class="small muted">${right}</span></div>`;
      }).join("")}
      ${o.log ? `<details class="mt12"${o.logOpen ? " open" : ""}><summary class="small muted pointer">Show the live log</summary><div class="logtail livelog mt8">${esc((job.log || []).slice(-200).join("\n")) || "No lines yet."}</div></details>` : ""}
      ${job.state !== "running" ? "" : C.app && C.app.stopping && C.app.stopping[job.id]
        ? `<div class="row mt12" data-part="stopping"><button class="btn danger" data-action="stop" data-job="${esc(job.id)}" disabled aria-disabled="true">&#x23F3; Stopping&hellip;</button><span class="muted small" role="status">Concord stops after the item it is on; that can take a few seconds. Finished steps keep their results.</span></div>`
        : `<div class="row mt12"><button class="btn danger" data-action="stop" data-job="${esc(job.id)}">&#x25A0; Stop</button><span class="muted small">Stops this window's run after the current item (a run an AI app or a terminal started on this list goes on). Finished steps keep their results.</span></div>`}
    </div>`;
  }

  // the dialog: anything that changes something asks first. Esc and Cancel close it; focus goes to the safe button.
  function openModal(html, onOpen) {
    const scrim = document.getElementById("scrim"), modal = document.getElementById("modal");
    modal.innerHTML = html;
    scrim.classList.add("on");
    modal.scrollTop = 0; // not where the dialog before it was left
    const safe = modal.querySelector("[data-autofocus]") || modal.querySelector("[data-safe]") || modal.querySelector("button");
    if (safe) safe.focus({ preventScroll: true });
    if (onOpen) onOpen(modal);
  }
  // answer: what the dialog was closed with; with one, the page works on it and most often draws itself
  function closeModal(answer) {
    const scrim = document.getElementById("scrim");
    scrim.classList.remove("on");
    document.getElementById("modal").innerHTML = "";
    if (C.app && C.app.onModalClosed) C.app.onModalClosed();
    if (C.app && C.app.drawLate) C.app.drawLate(answer ? 1500 : 0);
  }
  const modalOpen = () => document.getElementById("scrim").classList.contains("on");

  // a log page that found nothing: where it looked, and the setting that changes it (Settings > Game logs folder; a
  // Concord user on Nexus, 21 Dec: it had trouble finding the logs, with no way to say where they are)
  function logsHint(looked) {
    return `<p class="small" data-part="logs-hint">${looked ? `Concord looked in <span class="mono">${C.util.esc(looked)}</span>. ` : ""}Are the game's logs somewhere else?
      <a href="#settings" data-part="logs-setting">Set the game logs folder in Settings</a>.</p>`;
  }

  C.ui = { LEVEL, cardTile, detailFrame, knownFixes, emptyState, errorPanel, progressRows, resumedLine, jobPct, jobPctText, stepEta, stepPct, runningWords, waitWords, openModal, closeModal, modalOpen, STEP_WORD, logsHint };
})(window.Concord);
