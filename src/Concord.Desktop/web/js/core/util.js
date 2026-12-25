// Concord Desktop web UI: small helpers every page uses. Plain scripts, no build step, no network: the window's CSP is
// default-src 'self', and the same files open from disk with the fake adapter for development and screenshots.
window.Concord = window.Concord || {};
(function (C) {
  const esc = (s) => String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  const n = (x) => Number(x || 0).toLocaleString("en-US");
  // Concord writes local times without a zone ("2026-12-20T08:39:02") and sometimes "2026-12-20 09:12"
  const toDate = (iso) => iso ? new Date(String(iso).replace(" ", "T")) : null;
  const day = (iso) => {
    const d = toDate(iso);
    if (!d || isNaN(d)) return "";
    const now = C.app && C.app.now ? C.app.now() : new Date();
    return d.toLocaleDateString("en-GB", d.getFullYear() === now.getFullYear() ? { day: "numeric", month: "short" } : { day: "numeric", month: "short", year: "numeric" }) + " " + d.toTimeString().slice(0, 5);
  };
  const when = (iso, now) => {
    const d = toDate(iso);
    if (!d || isNaN(d)) return "";
    const t = now || new Date();
    const same = d.toDateString() === t.toDateString();
    return same ? "today " + d.toTimeString().slice(0, 5) : day(iso);
  };
  const plural = (k, one, many) => `${n(k)} ${k === 1 ? one : (many || one + "s")}`;
  const BADGE_ICON = { red: "&#x2716;", amber: "&#x26A0;", green: "&#x2714;", grey: "&#x2022;", gold: "&#x2605;" };
  // status is never colour alone: every badge has a symbol and a word (DESIGN 2.8)
  const badge = (kind, text) => `<span class="badge b-${kind}">${BADGE_ICON[kind] || ""} ${esc(text)}</span>`;
  // the grey command line: hidden unless Settings > Display > Show commands is on (body.cmds-off hides it)
  const cmd = (c) => `<div class="cmd" title="What this runs underneath">concord ${esc(c)}</div>`;
  // links leave through the host's allow-list (DESIGN 8: openExternal); data-ext marks them for the click handler
  const ext = (url, text) => url ? `<a href="${esc(url)}" data-ext="1" rel="noopener">${esc(text)} &#x2197;</a>` : "";
  const $ = (s, root) => (root || document).querySelector(s);
  const $$ = (s, root) => Array.from((root || document).querySelectorAll(s));
  // Windows paths are shown, never built from user text into a command line (the host takes an argument list)
  const joinPath = (...parts) => parts.filter(Boolean).join("\\").replace(/\\{2,}/g, "\\");
  const stamp = (d) => {
    const p = (x) => String(x).padStart(2, "0");
    return `${d.getFullYear()}${p(d.getMonth() + 1)}${p(d.getDate())}-${p(d.getHours())}${p(d.getMinutes())}${p(d.getSeconds())}`;
  };
  const secs = (s) => { if (s == null) return ""; const r = Math.round(s); return r < 60 ? `${r} s` : `${Math.floor(r / 60)} min ${String(r % 60).padStart(2, "0")} s`; };
  const about = (s) => s == null ? "" : s < 60 ? `about ${Math.max(1, Math.round(s))} s` : `about ${Math.round(s / 60)} min`;
  // setup's houseCARL row says houseCARL is not there: "missing" (before 0.2.0) or "info" with "not found" (Preflight since
  // 0.2.0: recommended, not required). The one test for it; Home, the Plugin check, Hotkeys, Patch tracking, Check again,
  // Settings and Get ready all ask this (Grok p369). No row = setup has not run: not known, so not missing.
  // "off" = the person switched it off ("Do not use houseCARL"): not used either, but a choice (C.noHc.isOff)
  const houseCarlGone = (row) => !!row && (row.status === "missing" || row.status === "info" || row.status === "off");
  // Copy for help (0.2.1): the same text as the CLI's HelpText (crashes --share N), for a finding of a card and for a crash
  // report written before 0.2.1 (no "share" in it). No personal paths: a user folder becomes %USERPROFILE%.
  const anonymize = (t) => String(t ?? "").replace(/\b[A-Za-z]:[\\/]+Users[\\/]+(?:[^\\/"'<>|:*?\r\n]+(?=[\\/])|[^\\/\s"'<>|:*?]+)/gi, "%USERPROFILE%");
  const versionLine = (v) => [v.game, v.skse ? "SKSE " + v.skse : "", v.logger, v.concord ? "Concord " + v.concord : ""].filter(Boolean).join(", ");
  // "Skyrim SSE v1.7.104" (a log) and "Skyrim 1.7.104.0" (the DLL check) are the same game
  const gameOf = (t) => ((String(t || "").match(/\d+(?:\.\d+)+/) || [""])[0]).split(".").slice(0, 3).join(".");
  const ymd = (iso) => iso ? String(iso).slice(0, 10) : "?";
  const share = {
    anonymize,
    crash(g, v) {
      if (g.share) return g.share;
      const files = g.files || [];
      const kc = (g.known_causes || [])[0];
      const cause = g.verdict === "understood" && g.mod ? `marked as caused by the mod ${g.mod}` : g.verdict === "harmless" ? "marked harmless"
        : kc ? `${kc.head}: ${kc.title}`
        : g.mod ? `it happened in the mod ${g.mod}'s own SKSE plugin` : g.family_label || "";
      const lines = [`**Skyrim crash: ${g.exception || "a crash"} in ${g.where}**`,
        `- Where: \`${g.location}\`${g.address_id ? ` (Address Library id ${g.address_id})` : ""}`,
        `- Seen: ${files.length === 1 ? `once, ${ymd(g.last)}` : `${files.length} times, ${ymd(g.first)} to ${ymd(g.last)}`}${g.sessions_kept ? `; in ${g.sessions_with} of the last ${g.sessions_kept} game sessions` : ""}`,
        `- Named cause: ${cause || "none named yet (the lines below are what sat near the crash: leads, not a verdict)"}`];
      if (g.reopened) lines.push("- It came back after it was marked fixed.");
      else if (g.came_back_say) lines.push(`- It ${g.came_back_say.replace("your note", "a note")}.`);
      for (const c of g.known_causes || []) lines.push(`- Known cause to check: ${c.mods.map((m) => `${m.name}${m.version ? " " + m.version : ""} (${m.url})`).join(" and ")}. ${c.have}.`);
      for (const f of g.known_fixes || []) lines.push(`- Known fix: ${f.name}${f.url ? ` (${f.url})` : ""}: ${f.installed_in ? "installed" : "not installed"}`);
      if (!(g.known_fixes || []).length) lines.push("- Known fix: none known for this crash");
      if ((g.near || []).length) lines.push(`- Nearest object: ${g.near[0].say}`);
      if ((g.shared || []).length) lines.push(`- The same in all ${files.length} logs: ${g.shared.join("; ")}`);
      if ((g.dlls || []).length) lines.push(`- SKSE plugins near it: ${g.dlls.slice(0, 4).join("; ")}`);
      if ((g.plugins || []).length) lines.push(`- Plugins near it: ${g.plugins.slice(0, 5).join("; ")}`);
      // a log of another game version: today's SKSE did not run then, so it has a line of its own
      const then = gameOf(g.game) && gameOf(v.game) && gameOf(g.game) !== gameOf(v.game);
      const vl = versionLine(Object.assign({}, v, { game: g.game || v.game, logger: g.logger || v.logger }, then ? { skse: "" } : {}));
      if (vl) lines.push(`- Versions: ${vl}`);
      if (then) lines.push(`- Now installed: ${versionLine({ game: v.game, skse: v.skse })} (the crash is from another game version)`);
      if (files.length) lines.push(`- Newest log: ${files[files.length - 1].split(/[\\/]/).pop()} (attach it, or paste it to a paste site)`);
      lines.push("- The cause and fix lines are what the log matches, not a final verdict.", "(Made with Concord: https://www.nexusmods.com/skyrimspecialedition/mods/204041)");
      return anonymize(lines.join("\n"));
    },
    finding(f, v) {
      const lines = [`**Skyrim modlist problem: ${f.title}**`, `- Named cause: ${f.cause || "none named yet"}`, `- Known fix: ${f.fix || "none known yet"}`];
      for (const d of (f.details || []).filter(Boolean).slice(0, 6)) lines.push(`- ${d}`);
      const vl = versionLine(v || {});
      if (vl) lines.push(`- Versions: ${vl}`);
      lines.push("(Made with Concord: https://www.nexusmods.com/skyrimspecialedition/mods/204041)");
      return anonymize(lines.join("\n"));
    },
    // the versions the status knows: game, SKSE (the DLL check), Concord
    versions(ctx) {
      const st = (ctx && ctx.status) || {};
      return { game: st.runtime ? "Skyrim " + st.runtime : "", skse: st.skse || "", concord: st.concord_version || st.concord || "" };
    },
  };

  // ---------- a running step's count and its time estimate ----------
  // The owner's 0.2.0 test (22 Dec): a bar near full said "about 1 s left" for minutes while the step went on with its
  // next part. A count belongs to a part of the step ("fingerprinting mods", "Nexus page facts"): a new part (or a count
  // that goes back) starts the count and the estimate again. The estimate is the part's own rate only, the slower of its
  // rate since the part began and its rate over the last RECENT_S seconds (a part's last items are often its biggest),
  // measured to the count's last move; once the count has stood still longer than that estimate said (+ STALL_SLACK_S),
  // there is no estimate but "taking longer than expected".
  const RECENT_S = 30, STALL_SLACK_S = 3;
  function noteProgress(s, d, now) {
    const part = d.part || "";
    if (s.part !== part || s.part_t0 == null || d.done < (s.done || 0)) {
      // the parts behind it with the step's own seconds in each (the first: before any count), for the total (C.ui.jobPct)
      const el = s.elapsed_s || 0;
      if (s.part !== part || s.part_e0 == null) {
        s.parts = (s.parts || []).concat([[s.part || "", Math.round(10 * (el - (s.part_e0 || 0))) / 10]]).slice(-60);
        s.part_e0 = el;
      }
      Object.assign(s, { part, part_t0: now, part_done0: d.done, moved_t: now, marks: [[now, d.done]], eta_s: null });
    } else if (d.done !== s.done) {
      // the marks of the last RECENT_S seconds and the newest one before them (the recent rate's start)
      const marks = (s.marks || []).concat([[now, d.done]]);
      let from = 0;
      while (from + 1 < marks.length && now - marks[from + 1][0] >= RECENT_S * 1000) from++;
      Object.assign(s, { moved_t: now, marks: marks.slice(from) });
    }
    s.done = d.done;
    s.total = d.total;
    // a part that gives its own estimate with its lines (the plugin check: parts side by side, its count moves in jumps)
    Object.assign(s, { eta_s: d.etaS != null ? d.etaS : null, eta_t: now });
  }
  // { left: seconds } | { stalled: true } | null (no count, too early in the part, or the part's count at its total)
  function partTime(s, now) {
    if (!s || s.state !== "running" || !s.total || s.part_t0 == null || s.done >= s.total) return null;
    if (s.eta_s != null) {
      const left = s.eta_s - Math.max(0, (now - s.eta_t) / 1000);
      return left < -STALL_SLACK_S ? { stalled: true } : { left: Math.max(1, left) };
    }
    const moved = s.done - s.part_done0, took = (s.moved_t - s.part_t0) / 1000;
    if (moved <= 0 || took < 2) return null;
    let rate = moved / took;
    const m = s.marks || [], a = m[0], b = m[m.length - 1];
    if (a && b && (b[0] - a[0]) / 1000 >= 5 && b[1] > a[1]) rate = Math.min(rate, (b[1] - a[1]) / ((b[0] - a[0]) / 1000));
    const est = (s.total - s.done) / rate, since = Math.max(0, (now - s.moved_t) / 1000);
    if (since > est + STALL_SLACK_S) return { stalled: true };
    return { left: Math.max(1, est - since) };
  }
  // a page's listener for job events, from its mount to the off() this gives back. A job can end while the page is still
  // being read (render in main.js keeps the last event of each in ctx.missed): the page hears those right after its mount
  function onJob(ctx, fn) {
    const missed = Object.values(ctx.missed || {});
    let on = true;
    const off = ctx.adapter.on("job", fn);
    if (missed.length) Promise.resolve().then(() => missed.forEach((d) => { if (on) fn(d); }));
    return () => { on = false; off(); };
  }
  C.util = { onJob, esc, n, day, when, toDate, plural, badge, cmd, ext, $, $$, joinPath, stamp, secs, about, houseCarlGone, share, noteProgress, partTime };
  // a check's steps by their name in the window, never by Concord's command
  C.STEP_LABEL = { inventory: "Your mods and files", deps: "Missing masters and LOOT's notes", extract: "Reading the list (mods, files, archives)",
    records: "Plugin records through houseCARL", hccheck: "Every plugin checked (houseCARL)", lost: "Script settings a later plugin has emptied", crashes: "Crashes and known fixes", dlls: "SKSE plugins for your game version",
    saves: "Newest save", cosave: "Its co-save against your profile", loot: "LOOT's notes", menus: "MCM menus", nexus: "Nexus facts on your mods", conflicts: "Which mod wins",
    fixit: "What to install (Fix it)", "health-plan": "Your fix plan" };
  C.stepLabel = (argv) => {
    const a = (argv || []).filter((x) => x !== "--json");
    const id = a[0] === "which" && a[1] === "--conflicts" ? "conflicts" : a[0] === "health" && a[1] === "plan" ? "health-plan" : a[0] === "saves" && a[1] && !a[1].startsWith("--") ? "" : a[0];
    return C.STEP_LABEL[id] || (a[0] === "saves" ? "One save" : "A check");
  };
})(window.Concord);
