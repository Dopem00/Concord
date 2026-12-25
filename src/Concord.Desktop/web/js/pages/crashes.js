// Crashes card: state\crashes.json (concord crashes). Known fixes per group (M4), one plain sentence per crash (M6) and
// the freeze recorders (M5) are read when Concord writes them; until then the card says less, never something made up.
(function (C) {
  const { esc, badge, n, day, when, plural, ext, cmd } = C.util;
  const ui = C.ui, K = C.cards;
  const PATH = "state\\crashes.json";
  const CRASH_LOGGER = "https://www.nexusmods.com/skyrimspecialedition/mods/59818";
  // Concord's verdicts (CrashLogs.Verdicts); the window's three buttons map onto them
  const VERDICT_WORD = { fixed: "You marked it fixed", harmless: "Ignored", understood: "Understood", open: "Open" };

  const mb = (b) => b < 1048576 ? `${Math.max(1, Math.round((b || 0) / 1024))} KB` : `${(b / 1048576).toFixed(1).replace(/\.0$/, "")} MB`;
  const whole = (g) => String(g.explain || (g.explained && g.explained[0]) || (g.family_label ? `A crash in: ${g.family_label}.` : "")).replace(/^[^\s:]+\.(?:html|log|txt|md): /, "");
  // the mods that came and went just before it are a second thought of the explainer's: they stand under the details
  const CHANGED = /\s*Changed just before its first crash:\s*/;
  const sentence = (g) => whole(g).split(CHANGED)[0].replace(/ \(null\)/g, "");
  const changed = (g) => whole(g).split(CHANGED)[1] || "";
  const PLACE = { "the game": "Cause not known", "Windows / DirectX / driver": "In Windows or the graphics driver" };
  // a known fix says what goes wrong: a better name for the crash than the spot ("KNOWN FIX: X by Y (url) - what")
  const cause = (g) => { const f = (g.known_fixes || [])[0], m = f && /\) - (.+)$/.exec(f.line || ""); return m ? m[1].split(" (")[0].replace(/[.;:].*$/, "") : ""; };
  // the file it happened in, for a DLL: "SnowyPaths.dll+12" -> "SnowyPaths.dll"
  const dllOf = (g) => (/^([^+]+\.dll)\+/i.exec(g.location || "") || [])[1] || "";
  const spot = (g) => { const w = PLACE[g.where] || g.where, d = dllOf(g); return !d || g.where === "the game" ? w : /^a DLL /.test(w) ? w.replace(/^a DLL /, `${d}, which `) : `${w} (${d})`; };
  const place = (g) => cause(g) ? `Known cause: ${cause(g)}` : spot(g);

  // "SkyrimSE v1.6.1170" or "1.7.104.0" -> the three numbers a player knows
  const version = (t) => (String(t || "").match(/\d+\.\d+\.\d+/) || [""])[0];
  const monthOf = (iso) => { const d = new Date(iso); return isNaN(d) ? "" : d.toLocaleDateString("en-GB", { month: "long", year: "numeric" }); };
  // the game version of a crash that is not the one played now, else ""
  const otherGame = (g, ctx) => { const was = version(g.game), now = version(ctx && ctx.status && ctx.status.runtime); return was && now && was !== now ? { was, now } : null; };
  // "00:15:23" and "00:24:08" -> "15 to 24 minutes"; another shape stays as the log wrote it
  function played(g) {
    const m = [g.shortest_uptime, g.longest_uptime].map((t) => { const p = /^(\d+):(\d{2}):(\d{2})$/.exec(String(t || "")); return p ? +p[1] * 60 + +p[2] : null; });
    if (m.includes(null)) return `${g.shortest_uptime} to ${g.longest_uptime}`;
    const [a, b] = m;
    return !b ? "less than a minute" : a === b ? plural(a, "minute") : `${a} to ${b} minutes`;
  }
  function cameBack(g, ctx) {
    const o = otherGame(g, ctx);
    if (o) return `Not seen since ${monthOf(g.last)}, on game version ${o.was}. You play ${o.now} now.`;
    if (!g.sessions_kept) return "";
    if (g.sessions_with) return `In ${n(g.sessions_with)} of the last ${plural(g.sessions_kept, "game session")}`;
    return `Not since ${day(g.last)}. It did not happen in your last ${g.sessions_kept === 1 ? "game session" : `${n(g.sessions_kept)} game sessions`}.`;
  }
  // "My Profile 2" -> the profile's name; only for a crash that never happened in this profile
  const otherProfile = (g) => g.other_profile_only ? (g.profiles || []).map((p) => String(p).replace(/ \d+$/, "")).filter((p) => p && p !== "?").join(", ") : "";
  const fixesOf = (g) => g.known_fixes || [];
  // a known fix already in the list (the CLI finds it by its DLL or plugin under any folder name: installed_in), and
  // whether this crash happened again after it went in (crashed_since); test_noai finding 3, test_ai finding 3
  const installed = (f) => !!(f && f.installed_in);
  // causes that are known but have no fix mod (0.2.2, rules\knownfixes.json "causes"): the mods to check for, not a verdict
  const causesOf = (g) => g.known_causes || [];
  const cap = (t) => t.charAt(0).toUpperCase() + t.slice(1);
  const missingFix = (g) => fixesOf(g).find((f) => !installed(f));

  // the logging check (0.2.1, concord logs check): state\logging.json, shown on this card's page; null = not checked yet
  const LOGGING = "state\\logging.json";
  async function loadLogging(ctx) { const l = await K.readOr(ctx, LOGGING); return l.error ? null : l.data; }

  async function load(ctx) {
    const m = await loadCrashes(ctx);
    m.logging = await loadLogging(ctx);
    return m;
  }

  async function loadCrashes(ctx) {
    const r = await K.readOr(ctx, PATH);
    if (r.error) return K.errorModel(r.error, PATH);
    const logger = K.tool(ctx, "crash_logger");
    const noLogger = logger && logger.status !== "ok";
    // no answer about the logger yet: no logs is not good news then, it can also mean nothing writes them (first-user test 23 Dec)
    const unsure = !logger;
    if (!r.data) return noLogger ? { state: "gone", level: "gone", noLogger } : { state: "empty", level: "empty" };
    const c = r.data;
    // the newest crash first: last night's, not the one seen most often two years ago. The numbers stay the report's own
    const groups = (c.groups || []).slice().sort((p, q) => String(q.last || "").localeCompare(String(p.last || "")) || p.number - q.number);
    // logs there, none of them readable (a crash at 0x0 has no location): not "No crash logs yet, good news" (polish020)
    if (!groups.length && (c.unparsed || []).length) return { state: "unread", level: "look", c, groups, open: [], withFix: [] };
    if (!groups.length && noLogger) return { state: "gone", level: "gone", noLogger, c };
    const open = groups.filter((g) => g.reopened || (g.counts && !g.verdict));
    // a crash whose fix went in after it needs no more from the player than a tick: "Worth a look", not "Needs you"
    const handled = (g) => !g.reopened && fixesOf(g).some((f) => installed(f) && !f.crashed_since);
    const level = open.some((g) => !handled(g)) ? "needs" : groups.length ? "look" : "ok";
    return { state: "ok", level, c, groups, open, unsure, withFix: groups.filter((g) => fixesOf(g).length) };
  }

  const NEED_LOGGER = "The game writes crash logs only with a crash logger, for example Crash Logger SSE AE VR. Without one a crash leaves no log.";
  function tile(m) {
    const base = { id: "crashes", icon: "&#x26A1;", title: "Crashes", href: "#card/crashes", level: m.level, cmd: "crashes" };
    if (m.state === "error") return Object.assign(base, { big: "Concord's crash notes could not be read.", small: "Open the card for what happened and Try again." });
    if (m.state === "empty") return Object.assign(base, { big: "Not checked yet.", small: "Check now reads the crash logs Crash Logger and Trainwreck wrote.", go: "Open" });
    if (m.state === "gone") return Object.assign(base, { badgeText: "Needs Crash Logger", big: "Needs a crash logger to write crash logs.",
      small: `No crash logs, and no Crash Logger in this profile. Install Crash Logger SSE AE VR through Mod Organizer; the next crash then gets a log.`, foot: "Crash Logger: a mod", go: "Open what works" });
    if (m.state === "unread") return Object.assign(base, { badgeText: "Could not read", big: `${plural(m.c.unparsed.length, "crash log")} Concord could not read.`, small: "Open the card for their names; open them in a text editor to see what crashed.", foot: `Looked in ${esc(m.c.folder || "the SKSE log folder")}` });
    if (!m.groups.length && m.unsure) return Object.assign(base, { level: "empty", badgeText: "No crash logs", big: "No crash logs found.", small: NEED_LOGGER, foot: `Looked in ${esc(m.c.folder || "the SKSE log folder")}` });
    if (!m.groups.length) return Object.assign(base, { badgeText: "No crashes", big: "No crash logs yet. That is good news.", foot: `Looked in ${esc(m.c.folder || "the SKSE log folder")}` });
    // Fix first names a fix that is NOT installed yet; when every fix is in, the tile says so and what is left to do
    const needs = m.withFix.find(missingFix);
    const inFirst = !needs && m.withFix.find((g) => !g.verdict);
    const inFix = inFirst && fixesOf(inFirst)[0];
    const reopened = m.groups.filter((g) => g.reopened);
    const back = m.groups.find((g) => g.came_back_say && g.verdict !== "harmless");
    const caused = !needs && !inFix && m.groups.find((g) => causesOf(g).length);
    const last = m.groups.map((g) => g.last).filter(Boolean).sort().pop();
    return Object.assign(base, {
      big: `${plural(m.groups.length, "different crash", "different crashes")} in ${plural(m.c.logs, "crash log")}. ${m.withFix.length ? `${n(m.withFix.length)} ${m.withFix.length === 1 ? "has" : "have"} a known fix.` : "None has a known fix yet."}`,
      fix: needs ? `install <b>${esc(missingFix(needs).name)}</b>. It is made for crash ${needs.number}, which happened ${plural(needs.files.length, "time")}.`
        : inFix ? `<b>${esc(inFix.name)}</b> is installed${inFix.installed_in !== inFix.name ? ` (mod ${esc(inFix.installed_in)})` : ""}. ${inFix.order_known === false ? `Mark crash ${inFirst.number} fixed when it does not come back.` : inFix.crashed_since ? `Crash ${inFirst.number} happened again after it went in: worth a look.` : `Crash ${inFirst.number} is older than the fix: mark it fixed.`}` : caused ? `crash ${caused.number}: ${esc(causesOf(caused)[0].head.replace("known cause, ", ""))}. ${esc(causesOf(caused)[0].have)}.` : "",
      fixLabel: needs ? "Fix first" : caused ? "Known cause" : "Known fix installed",
      small: reopened.length ? `${reopened.length === 1 ? "One crash" : n(reopened.length) + " crashes"} you marked fixed came back${reopened[0].mod ? ` (${esc(reopened[0].mod)})` : ""}.` : back ? `Crash ${back.number} ${esc(back.came_back_say)}.` : "",
      foot: last ? `Last crash ${when(last, C.app.now())}` : ""
    });
  }

  // your answer so far, and the buttons for the others
  const ANSWER = { fixed: "You said: solved.", harmless: "You said: ignore it.", understood: "You said: understood." };
  const answer = (g) => { const now = g.reopened ? "" : g.verdict || ""; return `<span class="small muted">${ANSWER[now] || "Is this crash solved?"} Concord remembers your answer. Your game does not change:</span>
          ${[["fixed", "&#x2714; I fixed it"], ["harmless", "Ignore it"], ["open", "Not solved yet"]].filter(([v]) => v !== (now || "open")).map(([v, label]) => `<button class="btn" data-action="verdict" data-n="${g.number}" data-v="${v}">${label}</button>`).join("")}`; };
  function verdictBadge(g) {
    if (g.reopened) return badge("red", "Came back after you marked it fixed");
    if (g.came_back_say && g.verdict !== "harmless") return badge("amber", "Came back after your note");
    if (g.verdict) return badge("green", VERDICT_WORD[g.verdict] || g.verdict);
    // counts false = Concord could not put it on a mod, not "seen once" (a 9x crash said Seen once; test_noai finding 15)
    return g.counts ? badge("amber", "Open") : g.files.length === 1 ? badge("grey", "Seen once") : badge("grey", "Cause not known");
  }

  // a known cause: what happens, which of its mods this list has, what to try, and where the finding comes from
  function causeBlock(c) {
    return `<div class="panel mt10" data-part="known-cause"><p>${badge("gold", cap(c.head))} <b>${esc(c.title)}</b></p><p>${esc(c.say)}</p>
      <ul>${c.mods.map((d) => `<li>${ext(d.url, d.name)}${d.version ? ` <span class="small muted">(found with ${esc(d.version)})</span>` : ""}: ${d.in ? `in your list${d.in !== d.name ? ` (mod ${esc(d.in)})` : ""}` : "not in this list"}</li>`).join("")}</ul>
      <p>${esc(c.do)}</p><p class="small muted">Source: ${esc(c.source)}. The same crash can also have another cause.</p></div>`;
  }

  // the object by name (0.2.2): what stood nearest, what every log of this crash has, what is another one each time
  function nearRows(g) {
    const near = g.near || [], list = (a) => a.map((x) => esc(cap(x))).join("<br>");
    return `${near.length ? `<dt>Nearest object</dt><dd data-part="near">${esc(near[0].say)}${near[0].inferred ? `<br><span class="small muted">The log names the reference and the base record apart. Concord put them together by plugin, kind, place and order.</span>` : ""}</dd>` : ""}
        ${near.length > 1 ? `<dt>Also near</dt><dd>${list(near.slice(1).map((o) => o.say))}</dd>` : ""}
        ${(g.shared || []).length ? `<dt>Same in all ${n(g.files.length)} logs</dt><dd data-part="shared">${list(g.shared)}</dd>` : ""}
        ${(g.differs || []).length ? `<dt>Different each time</dt><dd>${list(g.differs)}</dd>` : ""}`;
  }

  // Your logs: what the logging check found, worst first; the Papyrus step opens the file and the lines to set (Concord
  // writes no INI), the rest say what to do by hand
  const FIX_LABEL = { "papyrus-off": "How to turn Papyrus logging off", "papyrus-on": "How to turn it on for a hunt" };
  const LOG_BADGE = { needs: ["red", "Needs you"], look: ["amber", "Worth a look"], ok: ["green", "Fine"] };
  function loggingPanel(l) {
    if (!l) return `<div class="panel" data-part="logging"><h3>Your logs</h3><p class="small muted">Concord has not looked at your log settings yet. Press Check again beside the title of this page: it also looks whether your game writes crash logs.</p>${cmd("logs check")}</div>`;
    const order = { needs: 0, look: 1, ok: 2 };
    const rows = (l.findings || []).slice().sort((p, q) => order[p.level] - order[q.level]).map((f) => `<div class="item-row" data-logging="${esc(f.id)}">
      <p>${badge(...(LOG_BADGE[f.level] || LOG_BADGE.ok))} <b>${esc(f.title)}</b>. ${esc(f.say)}</p>
      ${f.do ? `<p class="small">${esc(f.do)} ${ext(f.link, "Page")}</p>` : ""}
      ${f.fix ? `<div class="row"><button class="btn${f.level === "ok" ? " ghost" : ""}" data-action="logs-fix" data-fix="${esc(f.fix)}">${esc(FIX_LABEL[f.fix] || f.fix)}&hellip;</button>${cmd(`logs fix ${f.fix}`)}</div>` : ""}</div>`).join("");
    return `<div class="panel" data-part="logging"><h3>Your logs</h3><p class="small muted">Where the game writes its logs: <span class="mono">${esc(l.my_games)}</span>. Papyrus logging is ${l.papyrus_logging ? "on" : "off"}.</p>${rows}</div>`;
  }

  function page(m, ctx) {
    const frame = (body, what) => ui.detailFrame(Object.assign({ title: "Crashes", plan: "crashes", report: "state\\crashes.md", cmd: "crashes", body: body + loggingPanel(m.logging) }, what || {}));
    if (m.state === "error") return frame(ui.errorPanel(C.errors.explain(m.error), { card: "crashes" }));
    if (m.state === "empty") return frame(ui.emptyState({ title: "Not checked yet", body: "Concord has not read your crash logs for this list yet. Check now reads them: it takes a few seconds and changes nothing.", action: { label: "Check now", action: "check", card: "crashes" }, cmd: "crashes" }));
    const WWD = {
      what: `<p>Each crash the game wrote down (Crash Logger, Trainwreck), grouped by where it happened.${m.c ? ` ${plural(m.c.logs, "log")} became ${plural((m.groups || []).length, "different crash", "different crashes")}.` : ""}</p>`,
      why: "<p>The same crash comes back until its cause is gone. Most crashes have one cause: a mod, a damaged file, or a known game bug that a fix mod handles.</p>",
      todo: m.state === "ok" && !m.withFix.some((g) => fixesOf(g).some((f) => !installed(f) || f.crashed_since) || !g.verdict)
        ? "<p>Start with the first crash below: it is the newest. A crash from an older game version needs nothing. Is a crash solved? Press I fixed it. If it comes back, Concord tells you.</p>"
        : m.state === "ok" && m.withFix.length && !m.withFix.some(missingFix)
        ? "<p>The known fixes below are already in your list. Mark each crash that is older than its fix as fixed. If it comes back, Concord reopens it and tells you.</p>"
        : "<p>Install the known fixes below first (the ones marked installed are in your list already). Then mark each crash as fixed. If it comes back, Concord reopens it and tells you.</p>"
    };
    if (m.state === "unread") {
      return frame(`<div class="panel" data-part="unread"><h3>${badge("amber", "Could not read")} ${plural(m.c.unparsed.length, "crash log")} Concord could not read</h3><p>The game crashed, but Concord could not tell where from ${m.c.unparsed.length === 1 ? "this log" : "these logs"}. Open ${m.c.unparsed.length === 1 ? "it" : "them"} in a text editor to see what crashed:</p><p class="small mono">${m.c.unparsed.map(esc).join("<br>")}</p></div>`, WWD);
    }
    if (m.state === "gone" || !m.groups.length) {
      return frame(`<div class="panel" data-part="empty"><h3>No crash logs yet</h3><p class="muted">Concord found no crash logs in <span class="mono small">${esc((m.c && m.c.folder) || "My Games\\Skyrim Special Edition\\SKSE")}</span>. ${m.noLogger ? "Crash Logger is not in this profile, so a crash leaves no log. Install it through Mod Organizer, like your other mods." : m.unsure ? NEED_LOGGER : "That is good news."}</p>${ui.logsHint(null)}${ext(CRASH_LOGGER, "Crash Logger SSE AE VR")}</div>`, WWD);
    }
    const fixes = m.groups.flatMap((g) => fixesOf(g).map((fix) => ({ fix, forText: `Crash ${g.number} (${g.files.length}x)`, crash: g.number, verdict: g.verdict })))
      .sort((p, q) => installed(p.fix) - installed(q.fix));
    // every fix is in and every crash it is for is settled: the newest crash comes first, the fixes stand below
    const settled = fixes.length && fixes.every((f) => installed(f.fix) && !f.fix.crashed_since && f.verdict);
    const doubled = m.groups.filter((g) => fixesOf(g).length > 1).map((g) => g.number);
    const fixPanel = ui.knownFixes(fixes, settled ? "These crashes had a cure, and you have it. Nothing to do here." : "Published fix mods made for exactly these crashes.",
        doubled.length ? `Crash ${doubled.join(", ")} matches two fixes made for the same thing. Use one of them, not both.` : "", settled ? "Fixes you already have" : "");
    const body = (settled ? "" : fixPanel)
      + `<h2 class="mt20">All crashes, newest first</h2>`
      + m.groups.map((g, k) => `<details class="item" data-crash="${g.number}"${k === 0 || g.reopened || causesOf(g).length ? " open" : ""}><summary><span class="badge b-grey">${g.number}</span><span class="t">${esc(place(g))}</span>${otherGame(g, ctx) ? badge("grey", "Older game version") : ""}${fixesOf(g).length ? badge("gold", "Known fix") : ""}${causesOf(g).length ? badge("gold", "Known cause to check") : ""}${verdictBadge(g)}<span class="muted small">${g.files.length}x &middot; last ${day(g.last)}</span></summary>
        <div class="body">${sentence(g) ? `<p class="mt10">${esc(sentence(g))}</p>` : ""}
        ${g.came_back_say ? `<p class="mt10" data-part="came-back"><b>${esc(cap(g.came_back_say))}.</b>${g.verdict_note ? ` Your note: ${esc(g.verdict_note)}` : ""}</p>` : ""}
        ${causesOf(g).map(causeBlock).join("")}
        ${otherGame(g, ctx) ? `<p class="mt10">This is an old crash from another game version. ${g.verdict ? "Nothing to do." : "You can ignore it. You need to press nothing."}</p>`
          : !g.verdict && !fixesOf(g).length && !causesOf(g).length && !g.counts ? `<p class="mt10">Concord cannot say which mod did it, and knows no fix for it. ${g.files.length > 1 ? `It happened ${plural(g.files.length, "time")}: press Copy for help and ask on Reddit or Discord.` : "If it happens again, press Copy for help and ask on Reddit or Discord."}</p>` : ""}
        <dl class="kv"><dt>Seen</dt><dd>${g.files.length === 1 ? `once, ${day(g.last)}` : `${plural(g.files.length, "time")}, ${day(g.first)} to ${day(g.last)}`}</dd>
        ${cameBack(g, ctx) ? `<dt>Did it come back</dt><dd data-part="sessions">${esc(cameBack(g, ctx))}</dd>` : ""}
        ${otherProfile(g) ? `<dt>Where you played</dt><dd>With another profile: ${esc(otherProfile(g))}. You have not had it with the profile you have open now.</dd>` : ""}
        ${g.shortest_uptime ? `<dt>Time in game before it</dt><dd>${esc(played(g))}</dd>` : ""}
        ${nearRows(g)}
        </dl><details class="item" data-part="authors"><summary><span class="t">Details for mod authors</span></summary><div class="body"><dl class="kv">
        <dt>Address</dt><dd class="mono">${esc(g.location)}${g.family_label ? ` &middot; ${esc(g.family_label)}` : ""}</dd>
        ${changed(g) ? `<dt>Changed just before</dt><dd>${esc(changed(g))}</dd>` : ""}
        ${(g.dlls || []).length ? `<dt>SKSE plugins near it</dt><dd>${g.dlls.map(esc).join(", ")}</dd>` : ""}
        ${(g.plugins || []).length ? `<dt>Plugins near it</dt><dd>${g.plugins.map(esc).join(", ")}</dd>` : ""}
        <dt>Logs</dt><dd class="small mono">${g.files.map(esc).join("<br>")}</dd></dl></div></details>
        <div class="row mt12">${answer(g)}</div>
          ${cmd(`crashes verdict ${g.number} fixed|harmless|open`)}
        <div class="row mt12" data-part="copy-help"><button class="btn ghost" data-action="copy-help" data-card="crashes" data-key="${g.number}">&#x2398; Copy for help</button><span class="small muted">A ready text for Reddit or Discord: what crashed, what Concord knows about it, your versions. No personal folders.</span><span class="copied small" role="status"></span></div>
          ${cmd(`crashes --share ${g.number}`)}</div></details>`).join("")
      + (settled ? fixPanel : "")
      + (m.c.recorders && m.c.recorders.length ? `<div class="panel"><h3>Freezes and hangs</h3>${m.c.recorders.map((r) => `<p>${badge("amber", r.tool + ": " + r.kind)} ${day(r.at)}: ${esc(r.note)}</p>`).join("")}
        <p class="small muted">From BlackBox, The Watcher and SkyrimDiag when they are installed. One event seen by several recorders is one row.</p></div>` : "")
      + (m.c.kept_folder ? `<div class="panel small row" data-part="log-copies"><span class="grow1">${m.c.kept_sessions
          ? `Concord keeps copies of your game logs, because the game overwrites them. ${plural(m.c.kept_sessions, "game session")} kept so far (${mb(m.c.kept_bytes)}); the oldest go first when it gets too much. You need to do nothing.`
          : "Concord keeps copies of your game logs, because the game overwrites them. None kept yet: the first copy is made when Concord checks after you played."}</span>
          ${m.c.kept_sessions ? `<button class="btn ghost" data-action="open-folder" data-path="logs">Open folder</button>` : ""}</div>` : "")
      + ((m.c.unparsed || []).length ? `<p class="small muted">${plural(m.c.unparsed.length, "log")} could not be read: ${m.c.unparsed.map(esc).join(", ")}</p>` : "");
    return frame(body, WWD);
  }

  function text(m) {
    if (m.state === "unread") return `Crashes: ${m.c.unparsed.length} crash logs Concord could not read: ${m.c.unparsed.join(", ")}`;
    if (m.state === "gone") return "Crashes: no crash logs, and no Crash Logger in this profile.";
    if (m.state === "error") return "Crashes: Concord's crash notes could not be read.";
    if (m.state !== "ok") return "Crashes: not checked yet.";
    const lines = [`Crashes: ${m.groups.length} different crashes in ${m.c.logs} crash logs.`];
    for (const g of m.groups) {
      lines.push(`- Crash ${g.number}: ${g.where} (${g.location}), ${g.files.length}x, last ${day(g.last)}${g.reopened ? ", came back after marked fixed" : g.came_back_say ? `, ${g.came_back_say}` : ""}`);
      if ((g.near || []).length) lines.push(`  Nearest object: ${g.near[0].say}`);
      for (const c of causesOf(g)) lines.push(`  ${cap(c.head)}: ${c.title}. ${c.have}.`);
      for (const f of fixesOf(g)) lines.push(`  Known fix: ${f.name} - ${f.line} (${f.url})`);
    }
    return lines.join("\n");
  }

  // copy for help (0.2.1): the CLI's own text for the crash (crashes.json "share"), else the same text made here
  function helpText(m, key, ctx) {
    const g = m.state === "ok" && m.groups.find((x) => String(x.number) === String(key));
    return g ? C.util.share.crash(g, C.util.share.versions(ctx)) : "";
  }

  const plan = () => ({ title: "Crashes and known fixes", steps: [{ id: "crashes", label: "Crashes and known fixes", args: ["crashes"] },
    { id: "logging", label: "Your logging", args: ["logs", "check"] }] });

  K.register({ id: "crashes", title: "Crashes", icon: "&#x26A1;", order: 1, load, tile, page, text, plan, helpText, FIX_LABEL });
})(window.Concord);
