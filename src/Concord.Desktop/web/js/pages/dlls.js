// SKSE plugins card: state\skse-dlls.json (concord dlls). Concord's verdicts: ok | refused | helper | unknown, plus
// what SKSE's own log said (log): "loaded correctly" there beats every rule. The report's own known fixes (known_fixes: Address
// Library's database for this game is missing) come first (round 5, Q10). A plugin that is too old for the game's SKSE needs a
// newer build of its own; Address Library does not help it (bug report of 25 Dec). Known fixes per row and the reason code are M8.
(function (C) {
  const { esc, badge, n, plural, ext } = C.util;
  const ui = C.ui, K = C.cards;
  const PATH = "state\\skse-dlls.json";
  const ADDRESS_LIBRARY = { name: "Address Library for SKSE Plugins", url: "https://www.nexusmods.com/skyrimspecialedition/mods/32444", line: "install the 'All in one (all game versions)' file" };

  const needsAL = (d) => d.reason === "needs-address-library" || /^disabled, address library needs to be updated/.test(d.log || "");
  // "loaded" is said only from SKSE's log of the last start; what the files say is "fits your game version"
  const loaded = (d) => /^loaded correctly/.test(d.log || "");
  const logRefused = (d) => d.log && !loaded(d) && d.verdict !== "helper";
  const isProblem = (d) => d.wins && !loaded(d) && (d.verdict === "refused" || d.verdict === "unknown" || logRefused(d));
  // files beside the plugins (msdia140.dll, a preloader's own) are no SKSE plugins: not counted
  const isFine = (d) => d.wins && !isProblem(d) && (d.verdict !== "helper" || loaded(d));
  const fixOf = (d) => (d.known_fixes && d.known_fixes[0]) || (needsAL(d) ? ADDRESS_LIBRARY : null);

  async function load(ctx) {
    const r = await K.readOr(ctx, PATH);
    if (r.error) return K.errorModel(r.error, PATH);
    const skse = K.tool(ctx, "skse");
    if (skse && skse.status === "missing") return { state: "gone", level: "gone", skse, d: r.data };
    if (!r.data) return { state: "empty", level: "empty" };
    // a note of a Concord before 0.2.4 on 1.5.97 or VR: refused by the rules of 1.6, which SKSE for those games does not
    // have (Nexus 25 Dec: three that work). It says nothing until the next check (SkseDllReport.OldJudged)
    const before16 = !r.data.runtime || /^1\.[0-5]\./.test(r.data.runtime), wrongRules = (x) => before16 && (x.verdict === "refused" || x.verdict === "ok") && !loaded(x) && /^(runtime list|SKSE minimum|Address Library( v5)?|signatures)$/.test(x.basis || "");
    const d = Object.assign({}, r.data, { dlls: r.data.dlls.map((x) => wrongRules(x) ? Object.assign({}, x, { verdict: "unknown", why: r.data.runtime ? OLD_RULES : OLD_BLIND }) : x) });
    const bad = d.dlls.filter(isProblem).sort((p, q) => needsAL(q) - needsAL(p));
    const fine = d.ok_count != null ? d.ok_count : d.dlls.filter(isFine).length;
    const level = (d.known_fixes || []).length || bad.some((x) => x.verdict === "refused" || logRefused(x)) ? "needs" : bad.length ? "look" : "ok";
    return { state: "ok", level, d, bad, fine, loaded: d.dlls.filter((x) => x.wins && loaded(x)).length };
  }

  const OLD_RULES = "an older Concord judged it by the rules of newer games", OLD_BLIND = "an older Concord judged it without knowing your game version";
  const oldRules = (m) => m.bad.filter((x) => x.why === OLD_RULES).length;

  // what the last start proves about the plugins that fit
  const proof = (m) => m.loaded ? `SKSE's log of your last start says ${m.loaded >= m.fine ? (m.fine === 1 ? "it was loaded" : "all of them were loaded") : `${n(m.loaded)} of them ${m.loaded === 1 ? "was" : "were"} loaded`}.` : "";

  // no SkyrimSE.exe or SkyrimVR.exe where Mod Organizer says the game is, and no log of SKSE that names it: nothing can be judged
  const NO_GAME = "Concord did not find your game version, so it cannot say which SKSE plugins fit.";
  const GAME_FOLDER = "There is no SkyrimSE.exe (Skyrim VR: SkyrimVR.exe) in the game folder Concord looked in. Check in Mod Organizer's settings that the game folder is the right one, then press Check again.";
  const versions = (d) => `${d.runtime ? ` (${esc(d.runtime)})` : ""}`;
  // the setup check's own name for it: SKSE64, or SKSEVR on a Skyrim VR list
  const skseName = (m) => esc((m.skse && m.skse.name) || "SKSE64");
  const skseFoot = (d) => d.skse ? `SKSE ${esc(d.skse)}` : "";

  function tile(m) {
    const base = { id: "dlls", icon: "&#x2699;", title: "SKSE plugins", href: "#card/dlls", level: m.level, cmd: "dlls" };
    if (m.state === "error") return Object.assign(base, { big: "Concord's SKSE plugin notes could not be read.", small: "Open the card for what happened and Try again." });
    if (m.state === "empty") return Object.assign(base, { big: "Not checked yet.", small: "Check now judges every SKSE plugin against your game version." });
    if (m.state === "gone") return Object.assign(base, { badgeText: "Needs SKSE", big: "SKSE is not installed for this game, so no SKSE plugin loads.", small: `Install ${skseName(m)} for your game version first. Then Check again says which plugins will work.`, foot: "SKSE: skse.silverlock.org", go: "Open" });
    const first = m.bad.find((x) => fixOf(x)), lib = (m.d.known_fixes || [])[0];
    if (!m.bad.length && !m.fine) return Object.assign(base, { badgeText: "None here", big: `No SKSE plugins in this list${m.d.runtime ? ` (game ${esc(m.d.runtime)})` : ""}.`, foot: skseFoot(m.d) });
    if (!m.d.runtime) return Object.assign(base, { big: NO_GAME, small: m.bad.some((x) => x.why === OLD_BLIND) ? "Press Check again. An older Concord made this check." : GAME_FOLDER, foot: skseFoot(m.d) });
    if (!m.bad.length && lib) return Object.assign(base, { big: `Your SKSE plugins need <b>${esc(lib.name)}</b> for your game (${esc(m.d.runtime || "?")}).`, small: "Its file for this game version is in none of your mods.", foot: skseFoot(m.d) });
    if (!m.bad.length) return Object.assign(base, { badgeText: "All fine", big: `${m.fine === 1 ? "Your SKSE plugin fits" : `All ${n(m.fine)} SKSE plugins fit`} your game version (${esc(m.d.runtime || "?")}).`, small: proof(m), foot: skseFoot(m.d) });
    // a plugin Concord cannot judge ("Not sure") is not one that will not work: said apart (found on the real window, guiint1221)
    if (oldRules(m)) return Object.assign(base, { big: `An older Concord judged ${plural(oldRules(m), "SKSE plugin")} by the rules of newer games. That does not count for your game (${esc(m.d.runtime)}).`, small: "Press Check again.", foot: skseFoot(m.d) });
    const sure = m.bad.filter((x) => x.verdict === "refused").length, skipped = m.bad.filter((x) => x.verdict !== "refused" && logRefused(x)).length, unsure = m.bad.length - sure - skipped;
    const notSure = unsure ? ` ${n(unsure)} more Concord cannot judge from the file.` : "";
    const total = n(m.bad.length + m.fine), game = esc(m.d.runtime || "?");
    return Object.assign(base, {
      big: sure ? `${n(sure)} of ${total} SKSE plugins will not load on your game (${game}).${skipped ? ` SKSE skipped ${n(skipped)} more at your last start.` : ""}${notSure}`
        : skipped ? `SKSE skipped ${n(skipped)} of ${total} SKSE plugins at your last start (${game}).${notSure}`
        : `Concord cannot judge ${n(unsure)} of ${total} SKSE plugins from the file. SKSE's log says after the next start of the game (${game}).`,
      fix: !first && lib ? `install <b>${esc(lib.name)}</b>. Its file for your game version is missing.` : first ? `install <b>${esc(fixOf(first).name)}</b>${needsAL(first) ? " (All in one)" : ""}. ${esc(first.mod)} needs it.` : "",
      foot: skseFoot(m.d)
    });
  }

  // what to do about one plugin without a known fix
  function advice(d) {
    if (d.why === OLD_BLIND) return "Press Check again.";
    if (d.why === OLD_RULES) return "Press Check again. Concord then judges it by the rules of your game.";
    if (d.verdict === "refused" && /^built only for game 1\.6 and newer/.test(d.why || "")) return "This file is only for newer versions of the game. Look on the mod's page for the file made for your game version. If there is none, turn the mod off.";
    if (d.verdict === "refused" || /recompiled|incompatible with current|only compatible with|must be updated/.test(d.log || ""))
      return "Look on the mod's page for a newer file made for your game version. If there is none, turn the mod off.";
    if (/^couldn't be loaded by Windows/.test(d.log || "")) return "Windows could not load this file. Something it needs may be missing. The mod's page says what it needs, for example the Visual C++ runtime.";
    if (logRefused(d)) return `${d.verdict === "ok" ? "Its file fits your game, but SKSE" : "SKSE"} did not take it. The mod's page or the mod's own log (in the folder of SKSE's log) may say what it needs.`;
    return "Concord cannot tell from the file. Start the game once, then check again: SKSE's log says it.";
  }

  function verdictBadge(d) {
    if (needsAL(d)) return badge("red", "Needs Address Library");
    if (d.verdict === "refused") return badge("red", logRefused(d) ? "SKSE skipped it" : "Will not load");
    if (logRefused(d)) return badge("amber", "SKSE skipped it");
    if (d.verdict === "unknown") return badge("amber", "Not sure");
    return badge("green", loaded(d) ? "Loaded" : "Fits your game");
  }

  function page(m) {
    const frame = (body, wwd) => ui.detailFrame(Object.assign({ title: "SKSE plugins", plan: "dlls", report: "state\\skse-dlls.md", cmd: "dlls", body }, wwd || {}));
    if (m.state === "error") return frame(ui.errorPanel(C.errors.explain(m.error), { card: "dlls" }));
    if (m.state === "empty") return frame(ui.emptyState({ title: "Not checked yet", body: "Concord has not judged this list's SKSE plugins yet. Check now reads each plugin's version data and SKSE's log of your last start.", action: { label: "Check now", action: "check", card: "dlls" }, cmd: "dlls" }));
    if (m.state === "gone") return frame(ui.emptyState({ title: "SKSE is not installed", body: `Concord did not find SKSE (the Skyrim Script Extender) for your game. Without it no SKSE plugin loads, so there is nothing to judge yet. Install ${skseName(m)} for your game version, then press Check again.${m.skse.detail ? `<br><span class="small muted">What Concord looked for: ${esc(m.skse.detail)}</span>` : ""}` }));
    const d = m.d;
    const WWD = {
      what: `<p>Every SKSE plugin (.dll) in your list, judged by SKSE's own rules against your game${versions(d)} and SKSE${d.skse ? ` (${esc(d.skse)})` : ""}.</p>`,
      why: "<p>A plugin built for another game version is skipped, or it writes to the wrong place in memory and crashes the game.</p>",
      // when all is fine there is nothing below to act on (test_noai finding 18)
      todo: !d.runtime && m.bad.length ? `<p>${NO_GAME} ${GAME_FOLDER}</p>`
        : m.bad.length ? `<p>The last column says what to do for each plugin below.${m.fine ? ` The other ${plural(m.fine, "plugin fits", "plugins fit")} your game version.` : ""}</p>`
        : (d.known_fixes || []).length ? "<p>Install what is named below. The plugins themselves fit your game.</p>"
        : "<p>Nothing. Every SKSE plugin in your list fits your game version. Check again after you add or update an SKSE mod, or after a game update.</p>"
    };
    const fixes = (d.known_fixes || []).map((f) => ({ fix: f, forText: "your SKSE plugins" })).concat(m.bad.filter(fixOf).map((x) => ({ fix: fixOf(x), forText: x.mod })));
    const rows = m.bad.map((x) => {
      const f = fixOf(x);
      return `<tr data-dll="${esc(x.file)}"><td><b>${esc(x.mod)}</b></td><td class="mono">${esc(x.file)}</td><td>${verdictBadge(x)}</td><td class="small">${esc(x.why)}${x.log ? `<br><span class="muted">SKSE's log: ${esc(x.log)}</span>` : ""}</td>
        <td class="small">${f ? `&#x2605; Install <b>${esc(f.name)}</b>: ${esc(f.line)}. ${ext(f.url, "Page")}` : advice(x)}
        <div class="row"><button class="btn ghost small" data-action="copy-help" data-card="dlls" data-key="${esc(x.file)}">&#x2398; Copy for help</button><span class="copied small" role="status"></span></div></td></tr>`;
    }).join("");
    // no SKSE log where the check looked (log_file null, log_looked: where): say so, with the setting
    const noLog = d.log_not_used ? `<div class="panel" data-part="skse-log-not-used"><p class="small">${esc(d.log_not_used)}. The table judges each plugin from its file only. Start this list's game once, then check again.</p></div>`
      : !d.log_file && d.log_time ? `<div class="panel" data-part="skse-log-empty"><p class="small">SKSE's log is there, but it names no plugin, so the table judges each plugin from its file only. Start the game once with SKSE, then check again.</p></div>`
      : !d.log_file && d.log_looked ? `<div class="panel" data-part="no-skse-log"><p class="small">SKSE's log of your last start was not found, so the table judges each plugin from its file only.</p>${ui.logsHint(d.log_looked)}</div>` : "";
    const body = noLog + (fixes.length ? ui.knownFixes(fixes) : "")
      + (m.bad.length ? `<div class="panel"><table><thead><tr><th>Mod</th><th>File</th><th>Verdict</th><th>Why</th><th>What to do</th></tr></thead><tbody>${rows}</tbody></table></div>`
        : !m.fine ? `<div class="panel" data-part="no-dlls"><h3>No SKSE plugins in this list</h3><p>None of your active mods has one. There is nothing to check.</p></div>`
        : (d.known_fixes || []).length ? ""
        : `<div class="panel okbox" data-part="all-fine"><h3>&#x2714; All SKSE plugins fit your game version</h3><p>${plural(m.fine, "plugin fits", "plugins fit")} ${esc(d.runtime || "your game")}${d.skse ? ` with SKSE ${esc(d.skse)}` : ""}. ${proof(m)}</p></div>`)
      + (!m.fine ? "" : `<details class="item"><summary><span class="t">${plural(m.fine, "plugin")} that ${m.fine === 1 ? "fits" : "fit"} your game version</span></summary><div class="body"><p class="small muted mt10">The full table is in the report: mod, file, the game version each one was built for, and how Concord knows (version data or the SKSE log).</p></div></details>`)
      // Concord's own notes are for the command line and AI apps: behind Technical detail, not on the page (finding 18)
      + ((d.notes || []).length ? `<details class="small" data-part="dll-notes"><summary class="muted pointer">Technical detail</summary><div class="logtail mt6 b-wrap">${d.notes.map(esc).join("\n")}</div></details>` : "");
    return frame(body, WWD);
  }

  function text(m) {
    if (m.state !== "ok") return "SKSE plugins: not checked yet.";
    const lines = [`SKSE plugins on game ${m.d.runtime || "?"}, SKSE ${m.d.skse || "?"}: ${m.bad.length} to look at, ${m.fine} ${m.fine === 1 ? "fits" : "fit"} the game version.`];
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
