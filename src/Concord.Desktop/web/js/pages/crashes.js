// Crashes card: state\crashes.json (concord crashes). Known fixes per group (M4), one plain sentence per crash (M6) and
// the freeze recorders (M5) are read when Concord writes them; until then the card says less, never something made up.
(function (C) {
  const { esc, badge, n, day, when, plural, ext, cmd } = C.util;
  const ui = C.ui, K = C.cards;
  const PATH = "state\\crashes.json";
  const CRASH_LOGGER = "https://www.nexusmods.com/skyrimspecialedition/mods/59818";
  // Concord's verdicts (CrashLogs.Verdicts); the window's three buttons map onto them
  const VERDICT_WORD = { fixed: "You marked it fixed", harmless: "Ignored", understood: "Understood", open: "Open" };

  const sentence = (g) => g.explain || (g.explained && g.explained[0]) || (g.family_label ? `A crash in: ${g.family_label}.` : "");
  const fixesOf = (g) => g.known_fixes || [];
  // a known fix already in the list (the CLI finds it by its DLL or plugin under any folder name: installed_in), and
  // whether this crash happened again after it went in (crashed_since); test_noai finding 3, test_ai finding 3
  const installed = (f) => !!(f && f.installed_in);
  const missingFix = (g) => fixesOf(g).find((f) => !installed(f));

  async function load(ctx) {
    const r = await K.readOr(ctx, PATH);
    if (r.error) return K.errorModel(r.error, PATH);
    const logger = K.tool(ctx, "crash_logger");
    const noLogger = logger && logger.status !== "ok";
    if (!r.data) return noLogger ? { state: "gone", level: "gone", noLogger } : { state: "empty", level: "empty" };
    const c = r.data;
    const groups = c.groups || [];
    // logs there, none of them readable (a crash at 0x0 has no location): not "No crash logs yet, good news" (polish020)
    if (!groups.length && (c.unparsed || []).length) return { state: "unread", level: "look", c, groups, open: [], withFix: [] };
    if (!groups.length && noLogger) return { state: "gone", level: "gone", noLogger, c };
    const open = groups.filter((g) => g.reopened || (g.counts && !g.verdict));
    const level = open.length ? "needs" : groups.length ? "look" : "ok";
    return { state: "ok", level, c, groups, open, withFix: groups.filter((g) => fixesOf(g).length) };
  }

  function tile(m) {
    const base = { id: "crashes", icon: "&#x26A1;", title: "Crashes", href: "#card/crashes", level: m.level, cmd: "crashes" };
    if (m.state === "error") return Object.assign(base, { big: "Concord's crash notes could not be read.", small: "Open the card for what happened and Try again." });
    if (m.state === "empty") return Object.assign(base, { big: "Not checked yet.", small: "Check again reads the crash logs Crash Logger and Trainwreck wrote.", go: "Open" });
    if (m.state === "gone") return Object.assign(base, { badgeText: "Needs Crash Logger", big: "Needs a crash logger to write crash logs.",
      small: `No crash logs, and no Crash Logger in this profile. Install Crash Logger SSE AE VR through Mod Organizer; the next crash then gets a log.`, foot: "Crash Logger: a mod", go: "Open what works" });
    if (m.state === "unread") return Object.assign(base, { badgeText: "Could not read", big: `${plural(m.c.unparsed.length, "crash log")} Concord could not read.`, small: "Open the card for their names; open them in a text editor to see what crashed.", foot: `Looked in ${esc(m.c.folder || "the SKSE log folder")}` });
    if (!m.groups.length) return Object.assign(base, { badgeText: "No crashes", big: "No crash logs yet. That is good news.", foot: `Looked in ${esc(m.c.folder || "the SKSE log folder")}` });
    // Fix first names a fix that is NOT installed yet; when every fix is in, the tile says so and what is left to do
    const needs = m.withFix.find(missingFix);
    const inFirst = !needs && m.withFix.find((g) => !g.verdict);
    const inFix = inFirst && fixesOf(inFirst)[0];
    const reopened = m.groups.filter((g) => g.reopened);
    const last = m.groups.map((g) => g.last).filter(Boolean).sort().pop();
    return Object.assign(base, {
      big: `${plural(m.groups.length, "different crash", "different crashes")} in ${plural(m.c.logs, "crash log")}. ${m.withFix.length ? `${n(m.withFix.length)} ${m.withFix.length === 1 ? "has" : "have"} a known fix.` : "None has a known fix yet."}`,
      fix: needs ? `install <b>${esc(missingFix(needs).name)}</b>. It is made for crash ${needs.number}, which happened ${plural(needs.files.length, "time")}.`
        : inFix ? `<b>${esc(inFix.name)}</b> is installed${inFix.installed_in !== inFix.name ? ` (mod ${esc(inFix.installed_in)})` : ""}. ${inFix.order_known === false ? `Mark crash ${inFirst.number} fixed when it does not come back.` : inFix.crashed_since ? `Crash ${inFirst.number} happened again after it went in: worth a look.` : `Crash ${inFirst.number} is older than the fix: mark it fixed.`}` : "",
      fixLabel: needs ? "Fix first" : "Known fix installed",
      small: reopened.length ? `${reopened.length === 1 ? "One crash" : n(reopened.length) + " crashes"} you marked fixed came back${reopened[0].mod ? ` (${esc(reopened[0].mod)})` : ""}.` : "",
      foot: last ? `Last crash ${when(last, C.app.now())}` : ""
    });
  }

  function verdictBadge(g) {
    if (g.reopened) return badge("red", "Came back after you marked it fixed");
    if (g.verdict) return badge("green", VERDICT_WORD[g.verdict] || g.verdict);
    // counts false = Concord could not put it on a mod, not "seen once" (a 9x crash said Seen once; test_noai finding 15)
    return g.counts ? badge("amber", "Open") : g.files.length === 1 ? badge("grey", "Seen once") : badge("grey", "Not tied to a mod");
  }

  function page(m, ctx) {
    const frame = (body, what) => ui.detailFrame(Object.assign({ title: "Crashes", plan: "crashes", report: "state\\crashes.md", cmd: "crashes", body }, what || {}));
    if (m.state === "error") return frame(ui.errorPanel(C.errors.explain(m.error), { card: "crashes" }));
    if (m.state === "empty") return frame(ui.emptyState({ title: "Not checked yet", body: "Concord has not read your crash logs for this list yet. Check again reads them: it takes a few seconds and changes nothing.", action: { label: "Check now", action: "check", card: "crashes" }, cmd: "crashes" }));
    const WWD = {
      what: `<p>Each crash the game wrote down (Crash Logger, Trainwreck), grouped by where it happened.${m.c ? ` ${plural(m.c.logs, "log")} became ${plural((m.groups || []).length, "different crash", "different crashes")}.` : ""}</p>`,
      why: "<p>The same crash comes back until its cause is gone. Most crashes have one cause: a mod, a damaged file, or a known game bug that a fix mod handles.</p>",
      todo: m.state === "ok" && m.withFix.length && !m.withFix.some(missingFix)
        ? "<p>The known fixes below are already in your list. Mark each crash that is older than its fix as fixed. If it comes back, Concord reopens it and tells you.</p>"
        : "<p>Install the known fixes below first (the ones marked installed are in your list already). Then mark each crash as fixed. If it comes back, Concord reopens it and tells you.</p>"
    };
    if (m.state === "unread") {
      return frame(`<div class="panel" data-part="unread"><h3>${badge("amber", "Could not read")} ${plural(m.c.unparsed.length, "crash log")} Concord could not read</h3><p>The game crashed, but Concord could not tell where from ${m.c.unparsed.length === 1 ? "this log" : "these logs"}. Open ${m.c.unparsed.length === 1 ? "it" : "them"} in a text editor to see what crashed:</p><p class="small mono">${m.c.unparsed.map(esc).join("<br>")}</p></div>`, WWD);
    }
    if (m.state === "gone" || !m.groups.length) {
      return frame(`<div class="panel" data-part="empty"><h3>No crash logs yet</h3><p class="muted">Concord found no crash logs in <span class="mono small">${esc((m.c && m.c.folder) || "My Games\\Skyrim Special Edition\\SKSE")}</span>. ${m.noLogger ? "Crash Logger is not in this profile, so a crash leaves no log. Install it through Mod Organizer, like your other mods." : "That is good news."}</p>${ui.logsHint(null)}${ext(CRASH_LOGGER, "Crash Logger SSE AE VR")}</div>`, WWD);
    }
    const fixes = m.groups.flatMap((g) => fixesOf(g).map((fix) => ({ fix, forText: `Crash ${g.number} (${g.files.length}x)`, crash: g.number, verdict: g.verdict })));
    const doubled = m.groups.filter((g) => fixesOf(g).length > 1).map((g) => g.number);
    const body = ui.knownFixes(fixes, "Published fix mods made for exactly these crashes. Each line says where the match comes from.",
        doubled.length ? `Crash ${doubled.join(", ")} matches two fixes made for the same thing. Use one of them, not both.` : "")
      + `<h2 class="mt20">All crashes</h2>`
      + m.groups.map((g, k) => `<details class="item" data-crash="${g.number}"${k === 0 || g.reopened ? " open" : ""}><summary><span class="badge b-grey">${g.number}</span><span class="t">${esc(g.where)}</span>${fixesOf(g).length ? badge("gold", "Known fix") : ""}${verdictBadge(g)}<span class="muted small">${g.files.length}x &middot; last ${day(g.last)}</span></summary>
        <div class="body">${sentence(g) ? `<p class="mt10">${esc(sentence(g))}</p>` : ""}
        <dl class="kv"><dt>Where</dt><dd class="mono">${esc(g.location)}${g.family_label ? ` &middot; ${esc(g.family_label)}` : ""}</dd>
        <dt>Seen</dt><dd>${plural(g.files.length, "time")}, ${day(g.first)} to ${day(g.last)}</dd>
        ${g.shortest_uptime ? `<dt>Time in game before it</dt><dd>${esc(g.shortest_uptime)} to ${esc(g.longest_uptime)}</dd>` : ""}
        ${(g.dlls || []).length ? `<dt>SKSE plugins near it</dt><dd>${g.dlls.map(esc).join(", ")}</dd>` : ""}
        ${(g.plugins || []).length ? `<dt>Plugins near it</dt><dd>${g.plugins.map(esc).join(", ")}</dd>` : ""}
        <dt>Logs</dt><dd class="small mono">${g.files.map(esc).join("<br>")}</dd></dl>
        <div class="row mt12"><span class="small muted">Your verdict (kept in Concord's notes, not in your game):</span>
          <button class="btn" data-action="verdict" data-n="${g.number}" data-v="fixed">&#x2714; I fixed it</button><button class="btn" data-action="verdict" data-n="${g.number}" data-v="harmless">Ignore</button><button class="btn ghost" data-action="verdict" data-n="${g.number}" data-v="open">Still open</button></div>
          ${cmd(`crashes verdict ${g.number} fixed|harmless|open`)}</div></details>`).join("")
      + (m.c.recorders && m.c.recorders.length ? `<div class="panel"><h3>Freezes and hangs</h3>${m.c.recorders.map((r) => `<p>${badge("amber", r.tool + ": " + r.kind)} ${day(r.at)}: ${esc(r.note)}</p>`).join("")}
        <p class="small muted">From BlackBox, The Watcher and SkyrimDiag when they are installed. One event seen by several recorders is one row.</p></div>` : "")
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
      lines.push(`- Crash ${g.number}: ${g.where} (${g.location}), ${g.files.length}x, last ${day(g.last)}${g.reopened ? ", came back after marked fixed" : ""}`);
      for (const f of fixesOf(g)) lines.push(`  Known fix: ${f.name} - ${f.line} (${f.url})`);
    }
    return lines.join("\n");
  }

  const plan = () => ({ title: "Crashes and known fixes", steps: [{ id: "crashes", label: "Crashes and known fixes", args: ["crashes"] }] });

  K.register({ id: "crashes", title: "Crashes", icon: "&#x26A1;", order: 1, load, tile, page, text, plan });
})(window.Concord);
