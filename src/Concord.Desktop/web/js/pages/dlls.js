// SKSE plugins card: state\skse-dlls.json (concord dlls). Concord's verdicts: ok | refused | helper | unknown, plus
// what SKSE's own log said (log). A plugin that needs Address Library comes first, with Address Library as its fix
// (round 5, Q10). The DLL known fixes per row (known_fixes) and the reason code (reason) are M8.
(function (C) {
  const { esc, badge, n, plural, ext } = C.util;
  const ui = C.ui, K = C.cards;
  const PATH = "state\\skse-dlls.json";
  const ADDRESS_LIBRARY = { name: "Address Library for SKSE Plugins", url: "https://www.nexusmods.com/skyrimspecialedition/mods/32444", line: "install the 'All in one (all game versions)' file" };

  const needsAL = (d) => d.reason === "needs-address-library" || (d.verdict === "refused" && /address library/i.test(d.why || ""));
  // SKSE's log disagrees with the rules: the log wins for "did it load"
  const logRefused = (d) => d.log && !/^loaded correctly/.test(d.log) && d.verdict !== "helper";
  const isProblem = (d) => d.wins && (d.verdict === "refused" || d.verdict === "unknown" || logRefused(d));
  const fixOf = (d) => (d.known_fixes && d.known_fixes[0]) || (needsAL(d) ? ADDRESS_LIBRARY : null);

  async function load(ctx) {
    const r = await K.readOr(ctx, PATH);
    if (r.error) return K.errorModel(r.error, PATH);
    const skse = K.tool(ctx, "skse");
    if (skse && skse.status === "missing") return { state: "gone", level: "gone", skse, d: r.data };
    if (!r.data) return { state: "empty", level: "empty" };
    const d = r.data;
    const bad = d.dlls.filter(isProblem).sort((p, q) => needsAL(q) - needsAL(p));
    const fine = d.ok_count != null ? d.ok_count : d.dlls.filter((x) => x.wins && !isProblem(x)).length;
    const level = bad.some((x) => x.verdict === "refused" || logRefused(x)) ? "needs" : bad.length ? "look" : "ok";
    return { state: "ok", level, d, bad, fine };
  }

  function tile(m) {
    const base = { id: "dlls", icon: "&#x2699;", title: "SKSE plugins", href: "#card/dlls", level: m.level, cmd: "dlls" };
    if (m.state === "error") return Object.assign(base, { big: "Concord's SKSE plugin notes could not be read.", small: "Open the card for what happened and Try again." });
    if (m.state === "empty") return Object.assign(base, { big: "Not checked yet.", small: "Check now judges every SKSE plugin against your game version." });
    if (m.state === "gone") return Object.assign(base, { badgeText: "Needs SKSE", big: "SKSE is not installed for this game, so no SKSE plugin loads.", small: "Install SKSE64 for your game version first. Then Check again says which plugins will work.", foot: "SKSE: skse.silverlock.org", go: "Open" });
    const first = m.bad.find((x) => fixOf(x));
    if (!m.bad.length && !m.fine) return Object.assign(base, { badgeText: "None here", big: `No SKSE plugins in this list (game ${esc(m.d.runtime || "?")}).`, foot: `SKSE ${esc(m.d.skse || "?")}` });
    if (!m.bad.length) return Object.assign(base, { badgeText: "All fine", big: `All ${n(m.fine)} SKSE plugins load on your game (${esc(m.d.runtime || "?")}).`, foot: `SKSE ${esc(m.d.skse || "?")}` });
    // a plugin Concord cannot judge ("Not sure") is not one that will not work: said apart (found on the real window, guiint1221)
    const sure = m.bad.filter((x) => x.verdict === "refused" || logRefused(x)).length, unsure = m.bad.length - sure;
    const total = n(m.bad.length + m.fine), game = esc(m.d.runtime || "?");
    return Object.assign(base, {
      big: sure ? `${n(sure)} of ${total} SKSE plugins will not work on your game (${game}).${unsure ? ` ${n(unsure)} more Concord cannot judge from the file.` : ""}`
        : `Concord cannot judge ${n(unsure)} of ${total} SKSE plugins from the file. SKSE's log says after the next start of the game (${game}).`,
      fix: first ? `install <b>${esc(fixOf(first).name)}</b>${needsAL(first) ? " (All in one)" : ""}. ${esc(first.mod)} needs it.` : "",
      foot: `SKSE ${esc(m.d.skse || "?")}`
    });
  }

  function verdictBadge(d) {
    if (needsAL(d)) return badge("red", "Needs Address Library");
    if (d.verdict === "refused") return badge("red", logRefused(d) ? "SKSE skipped it" : "Will not load");
    if (logRefused(d)) return badge("amber", "SKSE skipped it");
    if (d.verdict === "unknown") return badge("amber", "Not sure");
    return badge("green", "Loads");
  }

  function page(m) {
    const frame = (body, wwd) => ui.detailFrame(Object.assign({ title: "SKSE plugins", plan: "dlls", report: "state\\skse-dlls.md", cmd: "dlls", body }, wwd || {}));
    if (m.state === "error") return frame(ui.errorPanel(C.errors.explain(m.error), { card: "dlls" }));
    if (m.state === "empty") return frame(ui.emptyState({ title: "Not checked yet", body: "Concord has not judged this list's SKSE plugins yet. Check now reads each plugin's version data and SKSE's log of your last start.", action: { label: "Check now", action: "check", card: "dlls" }, cmd: "dlls" }));
    if (m.state === "gone") return frame(ui.emptyState({ title: "SKSE is not installed", body: `Concord did not find SKSE (the Skyrim Script Extender) for your game. Without it no SKSE plugin loads, so there is nothing to judge yet. Install SKSE64 for your game version, then press Check again.${m.skse.detail ? `<br><span class="small muted">What Concord looked for: ${esc(m.skse.detail)}</span>` : ""}` }));
    const d = m.d;
    const WWD = {
      what: `<p>Every SKSE plugin (.dll) in your list, judged by SKSE's own rules against your game (${esc(d.runtime || "?")}) and SKSE (${esc(d.skse || "?")}).</p>`,
      why: "<p>A plugin built for another game version is skipped, or it writes to the wrong place in memory and crashes the game.</p>",
      // when all is fine there is nothing below to act on (test_noai finding 18)
      todo: m.bad.length ? `<p>Install a missing requirement or get the right version for each plugin below. The other ${plural(m.fine, "plugin loads", "plugins load")} fine.</p>`
        : "<p>Nothing. Every SKSE plugin in your list loads on your game. Check again after you add or update an SKSE mod, or after a game update.</p>"
    };
    const fixes = m.bad.filter(fixOf).map((x) => ({ fix: fixOf(x), forText: x.mod }));
    const rows = m.bad.map((x) => {
      const f = fixOf(x);
      return `<tr data-dll="${esc(x.file)}"><td><b>${esc(x.mod)}</b></td><td class="mono">${esc(x.file)}</td><td>${verdictBadge(x)}</td><td class="small">${esc(x.why)}${x.log ? `<br><span class="muted">SKSE's log: ${esc(x.log)}</span>` : ""}</td>
        <td class="small">${f ? `&#x2605; Install <b>${esc(f.name)}</b>: ${esc(f.line)}. ${ext(f.url, "Page")}` : x.verdict === "unknown" ? "Concord cannot tell from the file. Start the game once; SKSE's log then says." : "Get the version for your game from the mod's page, or disable the mod."}
        <div class="row"><button class="btn ghost small" data-action="copy-help" data-card="dlls" data-key="${esc(x.file)}">&#x2398; Copy for help</button><span class="copied small" role="status"></span></div></td></tr>`;
    }).join("");
    // no SKSE log where the check looked (log_file null, log_looked: where): say so, with the setting
    const noLog = !d.log_file && d.log_looked ? `<div class="panel" data-part="no-skse-log"><p class="small">SKSE's log of your last start was not found, so the table judges each plugin from its file only.</p>${ui.logsHint(d.log_looked)}</div>` : "";
    const body = noLog + (fixes.length ? ui.knownFixes(fixes) : "")
      + (m.bad.length ? `<div class="panel"><table><thead><tr><th>Mod</th><th>File</th><th>Verdict</th><th>Why</th><th>What to do</th></tr></thead><tbody>${rows}</tbody></table></div>`
        : !m.fine ? `<div class="panel" data-part="no-dlls"><h3>No SKSE plugins in this list</h3><p>None of your active mods has one. There is nothing to check.</p></div>`
        : `<div class="panel okbox" data-part="all-fine"><h3>&#x2714; All SKSE plugins load</h3><p>${n(m.fine)} plugins load on ${esc(d.runtime || "your game")} with SKSE ${esc(d.skse || "")}.</p></div>`)
      + `<details class="item"><summary><span class="t">${plural(m.fine, "plugin")} that load fine</span></summary><div class="body"><p class="small muted mt10">The full table is in the report: mod, file, the game version each one was built for, and how Concord knows (version data or the SKSE log).</p></div></details>`
      // Concord's own notes are for the command line and AI apps: behind Technical detail, not on the page (finding 18)
      + ((d.notes || []).length ? `<details class="small" data-part="dll-notes"><summary class="muted pointer">Technical detail</summary><div class="logtail mt6 b-wrap">${d.notes.map(esc).join("\n")}</div></details>` : "");
    return frame(body, WWD);
  }

  function text(m) {
    if (m.state !== "ok") return "SKSE plugins: not checked yet.";
    const lines = [`SKSE plugins on game ${m.d.runtime}, SKSE ${m.d.skse}: ${m.bad.length} will not work, ${m.fine} fine.`];
    for (const x of m.bad) lines.push(`- ${x.mod} (${x.file}): ${x.verdict}, ${x.why}${fixOf(x) ? ` - fix: ${fixOf(x).name} (${fixOf(x).url})` : ""}`);
    return lines.join("\n");
  }

  // copy for help (0.2.1): one SKSE plugin that will not load, as a ready text for Reddit or Discord
  function helpText(m, key, ctx) {
    const x = m.state === "ok" && m.bad.find((d) => d.file === key);
    if (!x) return "";
    const f = fixOf(x);
    return C.util.share.finding({
      title: `the SKSE plugin ${x.file} (mod ${x.mod}) ${x.verdict === "unknown" ? "may not load" : "does not load"}`,
      cause: x.why, fix: f ? `${f.name}${f.url ? ` (${f.url})` : ""}: ${f.line}` : "",
      details: [x.log ? `SKSE's log: ${x.log}` : ""],
    }, Object.assign(C.util.share.versions(ctx), { game: m.d.runtime ? "Skyrim " + m.d.runtime : "", skse: m.d.skse || "" }));
  }

  const plan = () => ({ title: "SKSE plugins", steps: [{ id: "dlls", label: "SKSE plugins for your game version", args: ["dlls"] }] });

  K.register({ id: "dlls", title: "SKSE plugins", icon: "&#x2699;", order: 2, load, tile, page, text, plan, helpText });
})(window.Concord);
