// Fix it (ROADMAP section 2, items 2 and 3; lane concordwrite1221). Two parts on one screen:
// - What to install: `fixit --json` (state\fixit.json) turns the SKSE plugin check and the crash check into steps, each a
//   file to get from the page named (SKSE, the right build of a mod whose DLL SKSE will not load, a published fix for a
//   crash). Concord writes no game file for these; the page only opens the link.
// - Change the load order: `mo2 set --mod|--plugin NAME --on|--off|--before X|--after X --json` is a preview (a read);
//   the same with --apply is a write (confirm dialog, one-time token), run in MO2's safe change window with a backup and
//   a ledger entry. `mo2 changes --json` lists the finished changes; `mo2 undo ID --apply` takes one back. MO2 and the
//   game must be closed: Concord refuses and says so otherwise.
// - (lane concordwrite2_1221) A cleaned save copy: a "save" step (ReSaver++ found something to clean in the newest save)
//   runs `saves clean SAVE --yes` after a confirm dialog (a write: token). The save itself is never touched.
// - (lane w021-winwrite) Every write here ends in F.result: what Concord did in its own lines, the ledger entry as a link
//   into History (#history/entry/<id>), and how to take it back.
// - Broken links: `fixit links --json` is the preview (houseCARL reads each record and dry-runs the edits; it writes only
//   state\linkfix.*); `fixit links --apply` writes ONE new patch plugin in a new mod folder (a write: token);
//   `fixit changes --json` lists the patches and `fixit undo ID --apply` moves one out again. A "masters" step (a
//   plugin whose master is missing) offers the plugin off through the same preview as the change form.
// - (lane concord_desktop_wave3_ui) The health fix plan (state\health-plan.json from `health plan --json`): every check's
//   finding as a fix, Critical -> Warning -> Advisory, with its next command and safety tier. The crash loop
//   (`crash loop status --json` / `verify --json`): each tracked crash fix with its "did it come back?" verdict, and a
//   clean run marked with `crash loop checkin` (a write: token). Each shows only when concord.exe names its capability.
// - (lane clear021b) Written for a player: what it is in the game, whether it matters, one button. No command line is
//   shown; record names stand under "Details for mod authors". The page draws itself again when a check or the plan ends.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, ext, day, $, $$ } = C.util;
  const FILE = "state\\fixit.json";
  const KIND = { skse: ["amber", "Update SKSE"], dll: ["red", "Wrong file"], "known-fix": ["amber", "Fix for a crash"], check: ["grey", "Check it"],
    save: ["amber", "Save"], links: ["amber", "Broken links"], masters: ["red", "Missing master"] };
  const LINKS = "state\\linkfix.json";

  // A list and a plan of a Concord before 0.2.4 (no "rules") on 1.5.97 or VR: it judged the SKSE plugins by the rules of
  // newer games (Nexus 25 Dec: three that work). Its "wrong file" steps are left out until the next check.
  const oldJudge = (x) => !!x && !x.rules;
  function counted(r, plan) {
    if (r && r.runtime && !/^1\.[0-5]\./.test(r.runtime)) return [r, plan];
    const wrong = (i) => i.kind === "dll" || i.kind === "skse", never = /SKSE plugin check has not run/.test(((r || {}).missing || []).join(" "));
    // its "fits" counts as little as its "wrong file"; a check that never ran is named as that already
    const bad = oldJudge(r) && !never, judged = (plan && plan.actions || []).some((q) => q.id === "skse-dlls");
    return [bad ? Object.assign({}, r, { older: true, items: (r.items || []).filter((i) => !wrong(i)), missing: (r.missing || []).concat("An older Concord checked your SKSE plugins by the wrong rules for your game. Press Check for problems again.") }) : r,
      oldJudge(plan) && (judged || bad) ? Object.assign({}, plan, { older: true, actions: (plan.actions || []).filter((q) => q.id !== "skse-dlls"),
        sources: (plan.sources || []).map((s) => s.name === "skse-dlls" ? Object.assign({}, s, { state: "stale" }) : s) }) : plan];
  }

  F.homeCards.push({
    id: "fixit", order: 15,
    async render(ctx) {
      const [r, plan] = counted(await ctx.adapter.read(FILE).catch(() => null), await ctx.adapter.read(PLAN).catch(() => null));
      if (!r) return `<a class="card" href="#full/fixit"><div class="head"><span aria-hidden="true">&#x1F527;</span><h3>Fix it</h3>${badge("grey", "Not checked yet")}</div>
        <div class="big">What to install for the problems Concord found.</div><div class="small muted">Reads the SKSE plugin check and the crash check.</div>
        <div class="foot"><span>Fix it</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("fixit")}</a>`;
      const items = r.items || [];
      const stop = items.filter((i) => i.kind === "masters"), rest = items.filter((i) => i.kind !== "masters"), gaps = (r.missing || []).length, none = (r.no_answer || []).length, old = (r.old || []).length;
      // nothing to install, but the fix plan on the page has steps: the card says so instead of a green tick
      const todo = ((plan || {}).actions || []).filter((q) => q.severity !== "Info").length;
      // a missing master stops the game at its start: it comes before a mod to install
      const first = ((plan || {}).actions || []).find((q) => q.id === "fixit-masters");
      if (first || stop.length) return `<a class="card urgent" href="#full/fixit"><div class="head"><span aria-hidden="true">&#x1F527;</span><h3>Fix it</h3>${badge("red", `${n(todo || items.length)} to fix`)}</div>
        <div class="big">${esc(first ? first.title : `The game will not start${stop[0].plugin ? `: ${stop[0].plugin} needs ${stop[0].needs}` : ""}${stop.length > 1 ? ` (and ${plural(stop.length - 1, "more")})` : ""}`)}.</div>
        <div class="small muted">${old ? "Your list has changed since this check. " : ""}${rest.length ? `Then: ${esc(rest[0].do)} ` : ""}${plan ? `Plan made ${esc(day(plan.taken))}` : `Checked ${esc(day(r.taken))}`}.</div>
        <div class="foot"><span>Fix it</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("fixit")}</a>`;
      if (todo && !items.length) return `<a class="card warn" href="#full/fixit"><div class="head"><span aria-hidden="true">&#x1F527;</span><h3>Fix it</h3>${badge("amber", `${n(todo)} to fix`)}</div>
        <div class="big">Your fix plan has ${plural(todo, "thing")} to fix.</div><div class="small muted">Plan made ${esc(day(plan.taken))}.</div>
        <div class="foot"><span>Fix it</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("fixit")}</a>`;
      // "nothing to install" only when every check has run on the list as it is
      if (!items.length && (gaps + none + old || !r.runtime)) return `<a class="card" href="#full/fixit"><div class="head"><span aria-hidden="true">&#x1F527;</span><h3>Fix it</h3>${badge("grey", "Not all checked yet")}</div>
        <div class="big">Nothing found so far.</div><div class="small muted">${gaps ? `${plural(gaps, "check has", "checks have")} not run yet. ` : ""}${none ? `${plural(none, "check")} gave no answer. ` : ""}${old ? "Your list has changed since the last check. " : ""}Checked ${esc(day(r.taken))}.</div>
        <div class="foot"><span>Fix it</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("fixit")}</a>`;
      return `<a class="card ${items.length ? "warn" : "good"}" href="#full/fixit"><div class="head"><span aria-hidden="true">&#x1F527;</span><h3>Fix it</h3>${items.length ? badge("amber", plural(items.length, "step")) : badge("green", "Nothing to install")}</div>
        <div class="big">${items.length ? esc(items[0].do) : "No SKSE plugin is refused and no known fix is missing."}</div>
        <div class="small muted">${items.length > 1 ? `${plural(items.length - 1, "more step")}. ` : ""}Checked ${esc(day(r.taken))}.</div>
        <div class="foot"><span>Fix it</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("fixit")}</a>`;
    }
  });

  // a sentence of the command line's without its commands ("concord" in lower case starts one)
  const plain = (t) => String(t || "").replace(/\s*\([^()]*\bconcord [^()]*\)/g, "").replace(/[^.;:!?]*\bconcord [a-z][^\n]*$/, "").trim().replace(/[;:,]$/, ".");
  const authors = (body) => body ? `<details class="item mt12" data-part="authors"><summary><span class="t">Details for mod authors</span></summary><div class="body small">${body}</div></details>` : "";
  const UNTIL = "Undo works only until you open MO2 again.";
  const names = (c, name) => String(c.reason || "").includes(`"${name}"`);
  // the button for a finding that is cured by switching something off, with the change it made and its Undo right under it
  // here: what it needs is there and only switched off; turning that on comes first then, and this is the other way
  function offButton(kind, name, done, here) {
    const made = (done || []).find((c) => c.can_undo && names(c, name));
    return `<div class="row">${here ? `<a class="btn" href="#full/switch">Go to Mods on or off</a>` : ""}<button class="btn${here ? " ghost" : ""}" data-off="${esc(name)}" data-kind="${kind}">Turn this ${kind} off&hellip;</button></div>${made ? changeLine(made) : ""}`;
  }
  const changeLine = (c) => `<p class="small" data-part="made">${badge("green", "Changed")} ${esc(plain(c.reason))} <span class="muted">${when(c.started)}</span>
      ${c.can_undo ? `<button class="btn ghost" data-undo="${esc(c.id)}" data-reason="${esc(c.reason)}">Undo&hellip;</button> <span class="muted">${UNTIL}</span>` : `<span class="muted">${c.outcome === "undone" ? "Undone." : "Too late to undo here: MO2 has saved its lists since. Change it back in MO2."}</span>`}</p>`;

  function itemHtml(i, files, done) {
    const [tone, word] = KIND[i.kind] || ["grey", i.kind];
    const crash = i.kind === "known-fix" || i.kind === "check";
    const why = i.kind === "masters" ? "The game does not start while a file it needs is missing."
      : i.kind === "save" ? "Mods you removed left things behind in this save. Concord cleans a copy; your save stays as it is."
        : crash && i.crashes ? `The game crashed ${plural(i.crashes, "time")} at the spot this mod repairs.` : plain(i.why);
    return `<div class="item-row" data-part="fix-item"><p>${badge(tone, word)} <b>${esc(plain(i.do))}</b></p>
      <p class="small">${esc(why)}${i.have ? ` You have version ${esc(i.have)}.` : ""}</p>
      ${i.url ? `<p class="small">${ext(i.url, "Open its Nexus page")}</p>` : i.kind === "save" || i.kind === "masters" ? "" : `<p class="small muted">Concord knows no page for it. Look it up by its name.</p>`}${F.fixitFiles.stepHtml(files, i)}${action(i, done)}
      ${crash ? authors(`<p>${esc(plain(i.why))}</p>`) : ""}</div>`;
  }

  // what to do about the masters a plugin misses, as the command line says it ("turn on ...", "install ...")
  const masterDo = (m) => { const t = String(m.get || "Install it"); return esc(t[0].toUpperCase() + t.slice(1)); };

  // the steps Concord does itself: a button that previews first
  function action(i, done) {
    if (i.kind === "save" && i.save) return `<div class="row"><button class="btn" data-clean="${esc(i.save)}">Make a cleaned copy&hellip;</button></div>`;
    if (i.kind === "masters") {
      const plugin = String(i.command || "").match(/--plugin "([^"]+)"/);
      return (/^Turn on /.test(i.do) ? go("#full/switch", "Mods on or off") : "") + (plugin ? offButton("plugin", plugin[1], done) : "");
    }
    if (i.kind === "dll" && i.mod) return `<p class="small muted">No matching file on its page? Turn the mod off until there is one.</p>${offButton("mod", i.mod, done)}`;
    return "";
  }

  async function changes(a) {
    const r = await a.call(["mo2", "changes", "--json"]).catch(() => null);
    return (r && r.exit_code === 0 && (F.lastJson(r.stdout) || {}).changes) || [];
  }

  // every mod and plugin with its tick, for the list to pick from
  async function modList(a) {
    const r = await a.call(["mo2", "list", "--json"]).catch(() => null);
    // a big list has thousands of rows: the command writes them into a file and prints only the counts
    return (r && r.exit_code === 0 && await a.read("state\\mo2-list.json").catch(() => null)) || null;
  }

  async function patches(a) {
    const r = await a.call(["fixit", "changes", "--json"]).catch(() => null);
    return (r && r.exit_code === 0 && (F.lastJson(r.stdout) || {}).changes) || [];
  }

  // the broken-link panel: the last preview's summary, its records, the patches written with their undo
  // told: the missing masters stand in the plan or above already, once is enough
  function linksPanel(p, written, done, told) {
    const recs = (p && p.records) || [];
    const ok = recs.filter((r) => !r.skip), out = recs.filter((r) => r.skip), masters = (!told && p && p.missing_masters) || [];
    // plugins or a whole kind of check houseCARL did not answer for (LinkFix.Findings notes them)
    const unseen = ((p && p.notes) || []).some((t) => /^houseCARL (could not read|did not check)/.test(t));
    const per = {};
    ok.forEach((r) => { per[r.plugin] = (per[r.plugin] || 0) + 1; });
    const mods = Object.keys(per).sort((x, y) => per[y] - per[x]);
    const rows = recs.slice(0, 12).map((r) => `<li><b>${esc(r.type || "record")} ${esc(r.editor_id || r.form_id)}</b> <span class="muted small">in ${esc(r.plugin)}</span>
      ${r.skip ? `<div class="small muted">Left out: ${esc(r.skip)}</div>` : `<ul class="small">${(r.ops || []).slice(0, 4).map((o) => `<li>${esc(o.words)}</li>`).join("")}${(r.ops || []).length > 4 ? `<li class="muted">${plural(r.ops.length - 4, "more edit")}</li>` : ""}</ul>`}
      ${(r.left || []).map((l) => `<div class="small muted">Left as it is: ${esc(l)}</div>`).join("")}</li>`).join("");
    const had = written.slice(0, 6).map((c) => `<li>${esc(c.plugin)} <span class="muted small">(${plural(c.edits, "repair")})</span>
      ${c.ledger_id ? `<a class="small" href="#history/entry/${encodeURIComponent(c.ledger_id)}" data-ledger-link="${esc(c.ledger_id)}">In History</a>` : ""}
      ${c.can_undo ? `<button class="btn ghost" data-undo-links="${esc(c.id)}" data-plugin="${esc(c.plugin)}">Undo&hellip;</button>` : `<span class="small muted">${esc(plain(c.why))}</span>`}</li>`).join("");
    return `<div class="panel" data-part="links" id="links"><h3>Broken links</h3>
      <p class="small">Some mods point to an item, a person or a spell that is in none of your mods. The game finds nothing there. Often you never notice; sometimes a thing is missing, or the game crashes at that spot. Concord can write the repairs into <b>one new small mod</b>. Your own mods stay as they are, and Undo takes the new mod out again.</p>
      ${!p ? `<p class="small muted">No preview yet. The preview changes nothing: it shows what Concord would repair.</p>`
        : `<p>${ok.length ? `${badge("amber", plural(ok.length, "thing") + " to repair")} in ${mods.slice(0, 5).map((x) => `${esc(x)} (${n(per[x])})`).join(", ")}${mods.length > 5 ? ` and ${plural(mods.length - 5, "more mod")}` : ""}.` : unseen ? badge("grey", "Nothing found so far") : badge("green", "Nothing Concord can repair")}
           ${out.length ? ` <span class="small muted">${plural(out.length, "other")} left out: a repair could change how that mod works.</span>` : ""}</p>
           ${unseen ? `<p class="small" data-part="unseen">houseCARL could not look at every plugin, so more links may be broken. <a href="#card/plugins">Open Plugin check</a> to see which.</p>` : ""}
           ${masters.map((m) => `<div class="panel" role="alert">${badge("red", "A needed file is missing")} ${esc(m.plugin)} needs ${esc((m.masters || []).join(", "))}. ${masterDo(m)}, or turn ${esc(m.plugin)} off. ${offButton("plugin", m.plugin, done)}</div>`).join("")}`}
      <div class="row">${ok.length ? `<button class="btn primary" data-links="apply">Write the repair mod&hellip;</button>` : ""}<button class="btn${ok.length ? " ghost" : ""}" data-links="preview">${p ? "Look again" : "See what Concord would repair"}</button></div>
      ${had ? `<h4>Repair mods Concord wrote</h4><ul class="small">${had}</ul>` : ""}
      ${rows ? authors(`<ul>${rows}</ul>${recs.length > 12 ? `<p class="muted">${plural(recs.length - 12, "more record")} in the full report.</p>` : ""}<div class="row"><button class="btn ghost" data-act="report" data-path="state\\linkfix.md">Full report</button></div>`) : ""}</div>`;
  }

  // ---------- the crash loop (lane concord_desktop_wave3_ui): did a tracked crash fix's crash come back? ----------
  // `crash loop status --json` reads decisions\crash-loop.json; "Did it come back?" runs `crash loop verify --json` (it
  // reads the crash logs and MO2's game sessions and writes back only the verdicts); "I played without a crash" runs
  // `crash loop checkin`, "Watch for it" `crash loop track` with a crash of the crash check (writes: the dialog's token).
  const can = (cap) => !F.shell || !F.shell.allowed || F.shell.allowed([cap]);
  const VERDICT = { Resolved: ["green", "It did not come back"], Recurred: ["red", "It came back"],
    PendingVerification: ["amber", "Not known yet"], Superseded: ["grey", "Replaced by a later fix"] };
  const when = (t) => esc(C.util.when(t, C.app && C.app.now ? C.app.now() : new Date()));

  async function crashLoop(a) {
    const r = await a.call(["crash", "loop", "status", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const j = r.exit_code === 0 ? F.lastJson(r.stdout) : null;
    const cr = await a.read("state\\crashes.json").catch(() => null);
    const crashes = ((cr && cr.groups) || []).filter((g) => (g.files || []).length).sort((p, q) => String(q.last).localeCompare(String(p.last)));
    return j ? { fixes: j.fixes || [], checkIns: j.check_ins || [], crashes } : { error: F.firstLine(r) || "Concord could not read the tracked crash fixes." };
  }

  function crashLoopPanel(s) {
    const head = `<h3>Crash fixes: did it come back?</h3><p class="small">You installed something against a crash. Concord watches whether the same crash happens again.</p>`;
    if (s.error) return `<div class="panel" data-part="crash-loop">${head}<p>${badge("grey", "Not read")} ${F.lineHtml(s.error)}</p></div>`;
    const crashes = (s.crashes || []).slice(0, 30);
    const track = crashes.length ? `<div class="panel" data-part="crash-track"><h4>Did you just fix a crash?</h4>
        <div class="row"><label class="small" for="cl-log">The crash</label><select id="cl-log">${crashes.map((g) => `<option value="${esc(g.files[g.files.length - 1])}">${when(g.last)}: ${esc(g.where || g.location)} (crash ${n(g.number)})</option>`).join("")}</select></div>
        <div class="row b-mt4"><label class="small" for="cl-fix">What you did</label><input id="cl-fix" type="text" maxlength="300" size="44" autocomplete="off" placeholder="for example: updated Snowy Paths to 2.1">
          <button class="btn primary" data-crash="track">Watch for it</button></div>
        <p class="small muted">Concord then says after your next sessions whether this crash came back.</p></div>`
      : "";
    // nothing watched and no crash to watch for: the panel stays away
    if (!s.fixes.length) return track ? `<div class="panel" data-part="crash-loop">${head}${track}</div>` : "";
    const live = s.fixes.filter((f) => f.status !== "Superseded"), old = s.fixes.length - live.length;
    const count = (st) => live.filter((f) => f.status === st).length;
    const pending = count("PendingVerification");
    const rows = live.slice().sort((p, q) => String(q.tracked_at).localeCompare(String(p.tracked_at))).map((f) => {
      const back = f.recurrences || [], other = f.other_crashes || [];
      return `<li data-part="crash-fix">${badge(...(VERDICT[f.status] || ["grey", f.status]))} <b>${esc(f.cause)}</b>
        <div class="small">Fix: ${esc(f.fix)} <span class="muted">(since ${when(f.tracked_at)})</span></div>
        <div class="small">${f.status === "Recurred" && back.length ? `It came back ${plural(back.length, "time")}, last: ${when(back[back.length - 1].at)}.`
          : `${plural(f.clean_runs || 0, "game session")} without it since then.`}${other.length ? ` ${plural(other.length, "other crash", "other crashes")} since, at another spot.` : ""}${f.checked_at ? ` <span class="muted">Checked ${when(f.checked_at)}.</span>` : ""}</div></li>`;
    });
    return `<div class="panel" data-part="crash-loop">${head}
      <p>${count("Resolved") ? badge("green", `${count("Resolved")} solved`) : ""} ${count("Recurred") ? badge("red", `${count("Recurred")} came back`) : ""} ${pending ? badge("amber", `${pending} not known yet`) : ""}
          ${s.checkIns.length ? `<span class="small muted">${plural(s.checkIns.length, "game session")} without a crash marked by you.</span>` : ""}</p>
        <ul>${rows.slice(0, 8).join("")}</ul>${rows.length > 8 ? `<details class="item"><summary><span class="t">${plural(rows.length - 8, "older fix", "older fixes")}</span></summary><div class="body"><ul>${rows.slice(8).join("")}</ul></div></details>` : ""}
        ${old ? `<p class="small muted">${plural(old, "older fix", "older fixes")} replaced by a later one for the same crash.</p>` : ""}
      <div class="row">${live.length ? `<button class="btn" data-act="check" data-title="Did the crashes come back?" data-args='["crash","loop","verify","--json"]'>&#x21BB; Did it come back?</button>` : ""}
        ${pending ? `<button class="btn ghost" data-crash="checkin">I played without a crash&hellip;</button>` : ""}</div>
      ${track}${authors(`<ul>${live.map((f) => `<li>${esc(f.fix)}: <span class="mono">${esc(f.signature)}</span>${f.address_id ? ` (Address Library id ${esc(f.address_id)})` : ""}</li>`).join("")}</ul>`)}</div>`;
  }

  async function crashTrack(ctx, root) {
    const sel = root.querySelector("#cl-log"), log = sel.value, fix = root.querySelector("#cl-fix").value.trim();
    if (!fix) { F.toast("&#x2716; Say in a few words what you did about it."); return; }
    if (fix.startsWith("--")) { F.toast("&#x2716; Start with a word, not with --."); return; }
    const args = ["crash", "loop", "track", "--crash-log", log, "--fix", fix];
    const ok = await ctx.openModal(`<h2 id="modal-title">Watch for this crash?</h2>
      <p><b>${esc(sel.options[sel.selectedIndex].text)}</b></p><p>What you did: ${esc(fix)}</p>
      <p class="small muted">Concord writes the crash's fingerprint into its own notes for this list (decisions\\crash-loop.json). Nothing in the game or in MO2 changes.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Watch for it</button></div>
      ${cmd(`crash loop track --crash-log "${log}" --fix "${fix}"`)}`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, "Watch for a crash", args, { id: "crash-loop" });
    if (j && j.state === "done") F.toast("&#x2714; Noted. After your next sessions press Did it come back?");
    else if (j) F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || "Not noted.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  async function crashCheckIn(ctx) {
    const ok = await ctx.openModal(`<h2 id="modal-title">You played without a crash?</h2>
      <p>Say so only after a game session that ended without a crash. It counts for every fix in this list. After a few such sessions Concord calls a fix solved.</p>
      <p class="small muted">Concord only writes this into its own notes. Nothing in the game or in MO2 changes.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Mark it</button></div>`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, "Mark a clean run", ["crash", "loop", "checkin"], { id: "crash-loop" });
    if (j && j.state === "done") F.toast("&#x2714; Marked. Press Did it come back? to count it.");
    else if (j) F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || "Not marked.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  // ---------- the fix plan (lane concord_desktop_wave3_ui): state\health-plan.json, `health plan --json` ----------
  // Every check's finding as one step, worst first. The plan's own titles, commands and steps are the command line's; the
  // window says each in a player's words with a button that does it or opens the page that does it (STEP, by the step's id).
  const PLAN = "state\\health-plan.json";
  const SEVERITY = { Critical: ["red", "Fix this first"], Warning: ["amber", "Worth fixing"], Advisory: ["grey", "When you have time"], Info: ["grey", "Good to know"] };
  const RANK = { Critical: 0, Warning: 1, Advisory: 2, Info: 3 };
  const go = (href, label) => `<div class="row"><a class="btn" href="${href}">${label}</a></div>`;
  const jump = (part, label) => `<div class="row"><button class="btn" data-jump="${part}">${label}</button></div>`;
  const install = () => jump("install", "Show me what to install");
  const STEP = {
    "skse-dlls": { why: "Skyrim skips these mods when it starts, because their file is made for another version of the game.", act: install },
    "crash-fixes": { why: "The game crashed at a spot that a published mod repairs.", act: install },
    "fixit-check": { why: "The game still crashed with this fix installed. A newer version may help.", act: install },
    "crashes-review": { why: "Look at each one and say whether it is solved. Concord tells you when a solved one comes back.", act: () => go("#card/crashes", "Open Crashes") },
    "save-clean": { why: "Mods you removed left things behind in this save. Concord cleans a copy; your save stays as it is.",
      act: (x) => { const m = String(x.apply_command || x.command || "").match(/saves clean "([^"]+)"/); return m ? `<div class="row"><button class="btn" data-clean="${esc(m[1])}">Make a cleaned copy&hellip;</button></div>` : go("#card/saves", "Open Saves"); } },
    "save-check": { act: () => go("#card/saves", "Open Saves") },
    "fixit-links": { title: (x) => { const m = String(x.why || "").match(/found ([\d,.]+) broken links?/); return m ? `${m[1]} broken ${m[1] === "1" ? "link" : "links"} in your mods` : "Broken links in your mods"; },
      why: "Some mods point to an item, a person or a spell that is in none of your mods. Often you never notice. Sometimes a thing is missing, or the game crashes at that spot. This is not urgent. Concord repairs only what is safe to repair and leaves the rest alone. You see first how many it can repair. Afterwards you open MO2 and turn the new mod on in the left list.",
      act: (x, m) => m.links ? jump("links", "Show the repair") : `<div class="row"><button class="btn" data-links="preview">See what Concord would repair</button></div>`,
      undo: "The repairs go into one new mod. An Undo button for it then appears on this page." },
    "fixit-masters": { why: "The game does not start while a file that a plugin needs is missing. Turn on what you have, install what you do not have, or turn the plugin off.",
      act: (x, m) => (x.steps || []).map((t) => String(t).match(/^(.+?\.es[pml](?= needs )|.+?\.es[pml])\b.*?needs (.+?\.es[pml]|.+?)(?: \(not active: (?:the )?(.+?) has it, but (that mod|the plugin) is switched off\).*| \(not active\).*|: install.*|$)/i)).filter(Boolean).slice(0, 10)
        .map((t, k, all) => `<p class="small"><b>${esc(t[1])}</b> needs ${esc(t[2])}.${t[3] ? ` You already have it, in ${esc(/^mod "/.test(t[3]) ? `the ${t[3]}` : t[3])}, but ${esc(t[4])} is switched off. Turn it on.` : " You do not have it."}</p>${all.slice(k + 1).some((o) => o[1] === t[1]) ? "" : offButton("plugin", t[1], m.done, all.some((o) => o[1] === t[1] && o[3]))}${k === all.length - 1 && all.some((o) => !o[3]) ? `<p class="small"><b>Where do you get it?</b> Open the Nexus page of the mod that needs it and look under Requirements: the missing file comes with one of the mods listed there. Install that mod in MO2. If you cannot find it, turn off the plugin that needs it.</p>` : ""}`).join("") },
    "darkface-plan": { why: "Their head comes from one mod and their skin colour from another. Often that is fine: a hair mod changes only the head. Sometimes the face looks dark or grey. Do this only if you saw such a face in the game. Concord then copies a head and a skin colour that belong together into a new mod. The catch: if a hair mod gave this person a new hair, that hair is lost and the old one comes back. You see the names first, then you decide. Afterwards you open MO2 and turn the new mod on in the left list.",
      act: () => `<div class="row"><button class="btn" data-face="plan">Show me these faces&hellip;</button></div>`, undo: "Do you want the old faces back? The Maintenance page has an Undo for it." },
    "itm-stale": { title: (x) => `${(String(x.title || "").match(/^\d+/) || ["Some"])[0]} cleaned plugin copies need a look`, why: "You cleaned these plugins earlier. The mods behind them have changed since, so the cleaned copy may hide an update.", act: () => go("#full/maintain", "Open Maintenance") },
    "eslifier-slots": { why: "Skyrim takes only a limited number of plugins. ESLifier makes room for more.", act: () => go("#full/maintain", "Open Maintenance") },
    "eslifier-check": { title: () => "ESLifier did not finish its work", why: "Some files it should have written are missing. Run ESLifier again.", act: () => go("#full/maintain", "Open Maintenance") },
    "navmesh-doctor": { title: () => "Some paths people walk on are damaged", why: "People in the game may stop, or take strange ways, at these places.", act: () => go("#full/navmesh", "Open Navmesh") },
    "navmesh-lists": { act: () => go("#full/navmesh", "Open Navmesh") },
    "navmesh-patch-stale": { title: () => "Your patch for walking paths is out of date", why: "The mods it was made from have changed since.", act: () => go("#full/maintain", "Open Maintenance") },
  };
  const LOGS = { act: () => go("#card/crashes", "Open Crashes, Your logs") };

  function actionHtml(x, k, m) {
    const w = STEP[x.id] || (/^logs-/.test(x.id || "") && x.id !== "logs-keep" ? LOGS : {});
    const act = w.act ? w.act(x, m || {}) : x.tier === "SafeCopy" ? `<p class="small muted">Concord does this itself when it checks after a game session.</p>` : "";
    return `<li data-part="health-action" data-id="${esc(x.id)}"><p>${badge(...(SEVERITY[x.severity] || ["grey", x.severity]))} <b>${k + 1}. ${esc(w.title ? w.title(x) : plain(x.title))}</b>
      ${x.stale ? ` ${badge("amber", "From an older check: check again first")}` : ""}</p>
      <p class="small">${esc(w.why || plain(x.why))}</p>${act}
      ${x.url ? `<p class="small">${ext(x.url, "Open its page")}</p>` : ""}
      ${w.undo ? `<p class="small muted">${esc(w.undo)}</p>` : ""}</li>`;
  }

  // the plan's own job: args ["health","plan",...]; the button says so while it runs, also after the page is drawn again
  const isPlan = (j) => ((j && j.steps) || []).some((s) => (s.args || [])[0] === "health" && s.args[1] === "plan");
  const PLAN_ARGS = ["health", "plan", "--json"];
  let planError = "";
  const planButton = (label, steps, busy, primary) => busy ? `<button class="btn" disabled>&#x23F3; Making the plan&hellip;</button>`
    : `<button class="btn${primary ? " primary" : ""}" data-plan="${esc(JSON.stringify(steps.concat([PLAN_ARGS])))}">${label}</button>`;
  // a check that never ran or is out of date -> its arguments (the sources name their command); the link preview has its
  // own button, and a check two sources share runs once
  const gapSteps = (gaps) => [...new Set(gaps.map((g) => String(g.command || "")).filter((c) => /^concord( [a-z][a-z0-9-]*)+$/.test(c) && c !== "concord fixit links" && c !== "concord health plan"))].map((c) => c.split(" ").slice(1));
  const GAP = { crashes: "your crash logs", "skse-dlls": "the SKSE mods", saves: "your saves", "plugin-check": "your plugins", masters: "missing files", logging: "whether the game writes crash logs",
    "eslifier-slots": "how close you are to the plugin limit", "eslifier-check": "ESLifier's files", "dark-faces": "the faces", itm: "cleaned plugins", navmesh: "the walking paths" };

  function healthPanel(p, m) {
    const x = m || {}, head = `<h3>Your fix plan</h3><p class="small">Everything the checks found, in one list. The most important comes first. Making the plan changes nothing in your game.</p>`;
    const failed = planError ? `<div class="err" role="alert" data-part="plan-error"><p>The plan was not made: ${F.lineHtml(planError)}</p></div>` : "";
    const wait = x.busy ? `<p class="small" role="status">Concord is making the plan. It appears here when it is ready. You can stay on this page.</p>` : "";
    if (!p) return `<div class="panel" data-part="health-plan">${head}${failed}<p>${badge("grey", "Not made yet")} Press the button: Concord turns what its checks found into a list of steps.</p>${wait}<div class="row">${planButton("Make the plan", [], x.busy, true)}</div></div>`;
    const acts = (p.actions || []).slice().sort((q, r) => (RANK[q.severity] ?? 9) - (RANK[r.severity] ?? 9));
    const main = acts.filter((q) => q.severity !== "Info"), info = acts.filter((q) => q.severity === "Info");
    const gaps = (p.sources || []).filter((s) => s.state === "never" || s.state === "stale" || s.state === "damaged");
    const steps = gapSteps(gaps).concat(p.older ? [["fixit"]] : []), open = [...new Set(gaps.map((g) => GAP[g.name]).filter(Boolean))];
    return `<div class="panel" data-part="health-plan">${head}${failed}
      <p>${main.length ? `<b>${plural(main.length, "thing")} to fix.</b>` : open.length ? badge("grey", "Nothing found so far") : badge("green", "Nothing to fix")} <span class="small muted">Made ${esc(day(p.taken))}.</span></p>
      ${main.length ? `<ul class="plan">${main.slice(0, 12).map((q, k) => actionHtml(q, k, x)).join("")}</ul>${main.length > 12 ? `<p class="small muted">${plural(main.length - 12, "more step")} after these.</p>` : ""}` : ""}
      ${info.length ? `<details class="item"><summary><span class="t">Good to know (${n(info.length)})</span></summary><div class="body"><ul class="small">${info.map((q) => `<li>${esc(plain(q.title))}</li>`).join("")}</ul></div></details>` : ""}
      ${wait}${steps.length && open.length ? `<p class="small" data-part="gaps">${badge("amber", "Not looked at yet")} ${esc(open.join(", "))}.</p>` : ""}
      <div class="row">${steps.length && open.length && !x.busy ? planButton("Check these too, then make the plan again", steps, false) : planButton("Make the plan again", [], x.busy)}</div>
      ${authors(`<p>From: ${(p.sources || []).filter((s) => s.checked).map((s) => `${esc(s.name)} (${esc(s.checked)})`).join(", ") || "no check yet"}.</p>${p.older ? "" : `<div class="row"><button class="btn ghost" data-act="report" data-path="state\\health-plan.md">Full plan as a text file</button></div>`}`)}</div>`;
  }

  // ---------- by hand: pick a mod or plugin from MO2's own lists ----------
  // what is picked stays while the page draws itself again
  const hand = { open: false, kind: "mod", q: "", name: "", move: false, act: "after", q2: "", other: "" };
  const SHOWN = 100;
  const found = (list, q) => { const t = String(q || "").toLowerCase().split(/\s+/).filter(Boolean); return (list || []).filter((x) => { const l = x.name.toLowerCase(); return t.every((w) => l.includes(w)); }); };
  const onOff = (x) => `<span class="small muted">${x.on ? "on" : "off"}</span>`;
  function hitsHtml(list, q, attr, skip, picked) {
    const hits = found(list, q).filter((x) => x.name !== skip);
    if (!hits.length) return `<p class="small muted">Nothing has "${esc(q)}" in its name.</p>`;
    return `<p class="small muted">${q ? `${n(hits.length)} ${hits.length === 1 ? "has" : "have"} "${esc(q)}" in the name.` : `${n(hits.length)} in your list.`}${hits.length > SHOWN ? ` The first ${SHOWN} are shown: type more of the name.` : ""}</p>
      <ul class="fx-list">${hits.slice(0, SHOWN).map((x) => `<li>${onOff(x)} <button class="btn${x.name === picked ? "" : " ghost"}" ${attr}="${esc(x.name)}"${x.name === picked ? ' aria-pressed="true"' : ""}>${esc(x.name)}</button></li>`).join("")}</ul>`;
  }
  const rowsOf = (lists) => ((lists || {})[hand.kind === "plugin" ? "plugins" : "mods"]) || [];
  function chosenHtml(lists) {
    const x = rowsOf(lists).find((r) => r.name === hand.name);
    if (!x) return "";
    return `<div class="panel" data-part="chosen"><p><b>${esc(x.name)}</b> is ${x.on ? "on" : "off"} now.</p>
      ${x.on ? `<p class="small muted">In the middle of a playthrough, turning a mod off can hurt your save. Keep an older save.</p>` : ""}
      <div class="row"><button class="btn" data-fx="${x.on ? "off" : "on"}">Turn it ${x.on ? "off" : "on"}&hellip;</button><button class="btn ghost" data-fx="move">Move it in the load order&hellip;</button></div>
      ${hand.move ? `<div class="row"><label class="small" for="fx-act">Where</label><select id="fx-act"><option value="after"${hand.act === "after" ? " selected" : ""}>Below another one (it wins over that one)</option><option value="before"${hand.act === "before" ? " selected" : ""}>Above another one (that one wins)</option></select>
        <label class="small" for="fx-q2">Which one</label><input id="fx-q2" type="search" value="${esc(hand.q2)}" placeholder="any part of the name"></div>
        <div id="fx-hits2">${hand.other ? `<p class="small"><b>${esc(hand.other)}</b></p>` : hitsHtml(rowsOf(lists), hand.q2, "data-other", hand.name)}</div>
        <div class="row"><button class="btn primary" data-fx="preview"${hand.other ? "" : " disabled"}>See what changes&hellip;</button></div>` : ""}</div>`;
  }
  function handHtml(lists, done) {
    const recent = done.slice(0, 8);
    return `<div class="panel" data-part="mo2-set"><h3>Turn a mod on or off</h3>
      <p class="small">Most people need this only when a step above says so. That step then has its own button.</p>
      <details class="item" data-part="by-hand"${hand.open ? " open" : ""}><summary><span class="t">Do it by hand</span></summary><div class="body">
        ${!lists ? `<p class="small muted">Concord could not read the lists of MO2 just now.</p>` : `<p class="small">Close MO2 and the game first: while one of them is open, Concord changes nothing. Pick a mod, then choose what to do. Concord shows you the change before it makes it.</p>
        <div class="row"><label class="small" for="fx-kind">Look in</label><select id="fx-kind"><option value="mod"${hand.kind === "mod" ? " selected" : ""}>Mods (left side of MO2)</option><option value="plugin"${hand.kind === "plugin" ? " selected" : ""}>Plugins (right side of MO2)</option></select>
          <label class="small" for="fx-q">Search</label><input id="fx-q" type="search" value="${esc(hand.q)}" placeholder="any part of the name"></div>
        <div id="fx-hits">${hitsHtml(rowsOf(lists), hand.q, "data-pick", "", hand.name)}</div><div id="fx-chosen">${chosenHtml(lists)}</div>`}</div></details>
      ${recent.length ? `<div data-part="recent"><h4>Recent changes</h4>${recent.map(changeLine).join("")}</div>` : ""}</div>`;
  }

  let lists = null;
  F.forgets.push(() => { lists = null; planError = ""; Object.assign(hand, { q: "", name: "", q2: "", other: "" }); });
  async function view(ctx) {
    const a = ctx.adapter;
    const [list, done, lp, written, cl, plan, jobs, ml, found] = await Promise.all([a.read(FILE).catch(() => null), changes(a), a.read(LINKS).catch(() => null), patches(a),
      can("crash-loop-json") ? crashLoop(a) : null, can("health-plan-json") ? a.read(PLAN).catch(() => null) : null, Promise.resolve(a.jobs ? a.jobs() : []).catch(() => []), can("mo2-list") ? modList(a) : null,
      can("fixit-files") ? F.fixitFiles.load(a) : null, can("symptom") ? F.symptom.load(a) : null]);
    const [r, hp] = counted(list, plan);
    lists = ml;
    // files found for another game version are no longer the right ones
    const files = found && r && found.runtime === r.runtime ? found : null;
    const m = { done, links: !!lp, busy: (jobs || []).some((j) => !j.elsewhere && j.state === "running" && isPlan(j)) };
    // the link repair has its own panel, and the plan its step; the plan has one for the missing masters too
    const mastersInPlan = !!hp && (hp.actions || []).some((x) => x.id === "fixit-masters");
    const items = ((r && r.items) || []).filter((i) => i.kind !== "links" && !(mastersInPlan && i.kind === "masters"));
    const planLinks = hp && (hp.actions || []).some((x) => x.id === "fixit-links");
    const game = String((r && r.runtime) || "").replace(/\.0$/, "");
    const missing = ((r && r.missing) || []).concat((r && r.no_answer) || []).filter((t) => !/broken-link plan/.test(t)).map(plain).filter(Boolean), old = ((r && r.old) || []).map(plain).filter(Boolean);
    const inst = `<div class="panel" data-part="install"><h3>What to install</h3>${!r
      ? `<p role="status">${badge("grey", "Not checked yet")} Press Check for problems again. Concord looks at your SKSE mods and your crash logs, then says what to install.</p>`
      : `${can("fixit-files") ? F.fixitFiles.panel(files, items) : ""}${items.length ? `<p class="small">Get each file from its page and install it with MO2 as usual. Concord installs nothing by itself.</p>${items.map((i) => itemHtml(i, files, done)).join("")}`
        : !r.runtime && !missing.length ? `<p role="status">${badge("grey", "Nothing found so far")} Concord did not find your game version, so it cannot say which SKSE mods fit.</p>`
        : missing.length + old.length ? `<p role="status">${badge("grey", "Nothing found so far")} Not everything has been looked at yet:</p>`
        : `<p role="status">${badge("green", "Nothing to install")} All your SKSE mods fit your game version${game ? ` (${esc(game)})` : ""}. Every crash fix Concord knows for you is installed.</p>`}
         ${old.map((t) => `<p class="small" data-part="old">${badge("amber", "Older than your list")} ${esc(t)}</p>`).join("")}${missing.map((t) => `<p class="small muted">${esc(t)}</p>`).join("")}`}
      ${r && !r.older ? authors(`<button class="btn ghost" data-act="report" data-path="state\\fixit.md">Full report as a text file</button>`) : ""}</div>`;
    return F.detail({ title: "Fix it", again: "Check for problems again", steps: [["deps"], ["dlls"], ["crashes"], ["fixit"]].concat(can("health-plan-json") ? [PLAN_ARGS] : []),
      what: `<p>What Concord found wrong in your list, and how to put it right.</p>`,
      why: `<p>Some faults you see in the game, like a dark face. Others show up only later, as a crash. Concord looks for both.</p>`,
      todo: `<p>Start with the first step of the plan. Each step has a button. Concord always shows you a change first, and you can undo it.</p>`,
      body: (can("symptom") ? F.symptom.panel() : "") + (can("health-plan-json") ? healthPanel(hp, m) : "") + inst + (cl ? crashLoopPanel(cl) : "")
        + (!lp && !written.length && planLinks ? "" : linksPanel(lp, written, done, mastersInPlan || items.some((i) => i.kind === "masters"))) + handHtml(ml, done) });
  }

  // the part of the page a button or a finished job leads to
  function show(part) {
    const el = document.querySelector(`#content [data-part="${part}"], main [data-part="${part}"]`);
    if (el && el.scrollIntoView) el.scrollIntoView({ block: "start" });
  }
  const again = () => Promise.resolve(F.ctx && F.ctx.rerender ? F.ctx.rerender() : null);

  async function linksPreview(ctx) {
    const r = await ctx.adapter.call(["fixit", "links", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    if (r.exit_code !== 0) F.toast(`&#x2716; ${F.lineHtml(F.firstLine(r) || "Concord could not make the preview.")}`);
    else F.toast("&#x2714; The preview is ready.");
    await again();
    if (r.exit_code === 0) show("links");
  }

  async function linksApply(ctx) {
    const p = await ctx.adapter.read(LINKS).catch(() => null);
    const recs = ((p && p.records) || []).filter((r) => !r.skip);
    if (!recs.length) { F.toast("&#x2716; Nothing to write: make the preview first."); return; }
    const edits = recs.reduce((n, r) => n + (r.ops || []).length, 0);
    const ok = await ctx.openModal(`<h2 id="modal-title">Write the repair mod?</h2>
      <p>Concord writes <b>one new mod</b> with ${plural(edits, "repair")}, as the preview shows.</p>
      <ul><li>Your own mods are not changed.</li><li>The new mod is off at first. Turn it on in MO2 to use it.</li>
        <li>You can undo it on this page: the new mod then moves into Concord's backups.</li>
        <li>If your list changed since the preview, Concord writes nothing and makes a new preview.</li></ul>
      <p class="small muted">MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Write it</button></div>`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, "Write the repair mod", ["fixit", "links", "--apply"], { id: "linkfix" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    // the result (lane w021-winwrite): Concord's own lines (the read-back), the ledger entry, the undo
    await F.result(ctx, "Write the repair mod", j, { next: `${F.MO2_SHOW} and turn the new mod on.`,
      undo: "Press Undo under Broken links, on this page." });
  }

  async function linksUndo(ctx, id, plugin) {
    const ok = await ctx.openModal(`<h2 id="modal-title">Undo the repair mod?</h2>
      <p>The mod with ${esc(plugin)} moves out of MO2 into Concord's backups. Nothing is deleted. MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Undo it</button></div>`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, "Undo the repair mod", ["fixit", "undo", id, "--apply"], { id: "linkfix" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, "Undo the repair mod", j, { next: `${F.MO2_SHOW}.`, undo: "Look at the broken links again and write a new repair mod." });
  }

  async function cleanSave(ctx, save) {
    const ok = await ctx.openModal(`<h2 id="modal-title">Make a cleaned copy of ${esc(save)}?</h2>
      <p>ReSaver++ removes what old mods left behind from a <b>copy</b> of this save.</p>
      <ul><li>Your own save is not touched.</li>
        <li>The copy goes into Concord's notes folder for this list, not into your saves folder. To try it, put it into your saves folder under a new name, load it and look around before you keep playing on it.</li></ul>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Make the copy</button></div>`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, `Cleaned copy of ${save}`, ["saves", "clean", save, "--yes"], { id: "saves-clean", label: "Making the cleaned copy (ReSaver++)" });
    await F.result(ctx, `Cleaned copy of ${save}`, j, { next: "Put the copy into your saves folder under a new name, load it in the game and look around before you keep playing on it.",
      undo: "Nothing to undo: your save was not changed. Delete the copy from Concord's notes folder when you no longer need it." });
  }

  function setArgs(o) {
    const move = o.act === "after" || o.act === "before";
    if (!o.name || move && !o.other) return null;
    return ["mo2", "set", "--" + o.kind, o.name].concat(move ? ["--" + o.act, o.other] : ["--" + o.act]);
  }

  // o: { kind: mod|plugin, name, act: on|off|before|after, other }: the preview, then the change. Resolves true when made
  async function preview(ctx, o) {
    const args = setArgs(o);
    if (!args) { F.toast("&#x2716; Pick a mod or plugin first."); return false; }
    const r = await ctx.adapter.call(args.concat(["--json"])).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const p = r.exit_code === 0 ? (F.lastJson(r.stdout) || {}).plan : null;
    if (!p) { F.toast(`&#x2716; ${esc(plain(F.firstLine(r)) || "Concord could not plan this change.")}`); return false; }
    const ok = await ctx.openModal(`<h2 id="modal-title">Make this change?</h2>
      <ul>${(p.lines || []).map((l) => `<li>${esc(plain(l))}</li>`).join("")}</ul>
      ${(p.warnings || []).map((w) => `<div class="panel" role="alert">${badge("amber", "Note")} ${esc(plain(w))}</div>`).join("")}
      <p class="small">Nothing else changes. MO2 and the game must be closed.</p><p class="small"><b>${UNTIL}</b></p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Make the change</button></div>`);
    if (ok !== "ok") return false;
    const j = await F.write(ctx, "Change your mod list", args.concat(["--apply"]), { id: "mo2" });
    again();
    await F.result(ctx, "Change your mod list", j, { lines: j && j.state === "done" ? (p.lines || []).map(plain) : [], next: "Now start MO2: it reads its lists when it starts.",
      undo: `close this message and press Undo on the page, right under the button. ${UNTIL} After that, change it back in MO2 itself.` });
    return !!(j && j.state === "done");
  }

  async function undo(ctx, id, reason) {
    const ok = await ctx.openModal(`<h2 id="modal-title">Undo this change?</h2>
      <p>${esc(plain(reason))}</p><p class="small">Your mod list goes back to how it was before this change. MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Undo it</button></div>`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, "Undo the change", ["mo2", "undo", id, "--apply"], { id: "mo2" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, "Undo the change", j, { lines: j && j.state === "done" ? [plain(reason) + " Taken back."] : [], undo: "make the same change again." });
  }

  F.pages.push({
    route: /^full\/fixit(\/|$)/, render: view,
    bind(root, ctx) {
      F.fixitFiles.bind(root, ctx);
      F.symptom.bind(root, ctx);
      const once = (b, busy, f) => async () => {
        if (b.disabled) return;
        const label = b.innerHTML;
        b.disabled = true;
        if (busy) b.innerHTML = `&#x23F3; ${busy}`;
        try { await f(); } finally { if (b.isConnected) { b.disabled = false; b.innerHTML = label; } }
      };
      $$("[data-plan]", root).forEach((b) => b.addEventListener("click", once(b, "Making the plan&hellip;", async () => {
        planError = "";
        const id = await F.start(ctx, { title: "Your fix plan", steps: JSON.parse(b.dataset.plan).map((args, i) => ({ id: args[0] + (i ? "-" + i : ""), label: args[0] === "health" ? "Making the plan" : "Checking", args })) });
        if (id) { F.toast("&#x23F3; Concord is making the plan. It appears on this page."); await F.ended(ctx, id); }
      })));
      $$("[data-jump]", root).forEach((b) => b.addEventListener("click", () => show(b.dataset.jump)));
      $$('[data-face="plan"]', root).forEach((b) => b.addEventListener("click", once(b, "Looking at the faces&hellip;", () => F.maintain.facePlan(ctx))));
      $$("[data-off]", root).forEach((b) => b.addEventListener("click", once(b, "", () => preview(ctx, { kind: b.dataset.kind, name: b.dataset.off, act: "off" }))));
      bindHand(root, ctx);
      $$("[data-undo]", root).forEach((b) => b.addEventListener("click", () => undo(ctx, b.dataset.undo, b.dataset.reason)));
      $$("[data-undo-links]", root).forEach((b) => b.addEventListener("click", () => linksUndo(ctx, b.dataset.undoLinks, b.dataset.plugin)));
      $$("[data-clean]", root).forEach((b) => b.addEventListener("click", () => cleanSave(ctx, b.dataset.clean)));
      $$('[data-crash="track"]', root).forEach((b) => b.addEventListener("click", () => crashTrack(ctx, root)));
      $$('[data-crash="checkin"]', root).forEach((b) => b.addEventListener("click", () => crashCheckIn(ctx)));
      $$("[data-links]", root).forEach((b) => b.addEventListener("click", once(b, b.dataset.links === "apply" ? "" : "Looking at the broken links&hellip;", () => b.dataset.links === "apply" ? linksApply(ctx) : linksPreview(ctx))));
      // a check or the plan of this page began or ended: draw the page again (the owner's plan was made and the page kept
      // saying "Not made yet": main.js redraws Home, the cards and Running only). An open dialog is waited for
      return C.util.onJob(ctx, (d) => {
        const j = d && d.job;
        if (!j || !isMine(j) || drawn.get(j.id) === j.state) return;
        drawn.set(j.id, j.state);
        const ended = j.state !== "running";
        if (ended && isPlan(j)) planError = j.state === "done" ? "" : j.state === "stopped" ? "you stopped it." : (j.error && j.error.first_line) || "Concord did not finish it.";
        const draw = async () => {
          if (!/^#full\/fixit/.test(location.hash)) return;
          if (C.ui && C.ui.modalOpen && C.ui.modalOpen()) { setTimeout(draw, 300); return; }
          await again();
          if (ended && isPlan(j)) show("health-plan");
        };
        draw();
      });
    }
  });

  // the reads of this page; its writes draw it again themselves
  const drawn = new Map();
  const isMine = (j) => (j.steps || []).some((s) => { const x = s.args || []; return !x.includes("--apply") && !x.includes("--yes") && x[2] !== "checkin" && (["dlls", "crashes", "fixit", "health", "hccheck"].includes(x[0]) || x[0] === "crash"); });

  function bindHand(root, ctx) {
    const box = $('[data-part="by-hand"]', root);
    if (!box) return;
    box.addEventListener("toggle", () => { hand.open = box.open; });
    const put = (id, html) => { const e = $(id, box); if (e) { e.innerHTML = html; if (C.app && C.app.applyBars) C.app.applyBars(e); } };
    const hits = () => put("#fx-hits", hitsHtml(rowsOf(lists), hand.q, "data-pick", "", hand.name));
    const chosen = () => put("#fx-chosen", chosenHtml(lists));
    box.addEventListener("input", (e) => {
      if (e.target.id === "fx-q") { hand.q = e.target.value; hits(); }
      else if (e.target.id === "fx-q2") { hand.q2 = e.target.value; hand.other = ""; put("#fx-hits2", hitsHtml(rowsOf(lists), hand.q2, "data-other", hand.name)); const b = $('[data-fx="preview"]', box); if (b) b.disabled = true; }
    });
    box.addEventListener("change", (e) => {
      if (e.target.id === "fx-kind") { Object.assign(hand, { kind: e.target.value, name: "", other: "", move: false }); hits(); chosen(); }
      else if (e.target.id === "fx-act") hand.act = e.target.value;
    });
    box.addEventListener("click", async (e) => {
      const b = e.target.closest("button");
      if (!b || b.disabled) return;
      if (b.dataset.pick) { Object.assign(hand, { name: b.dataset.pick, move: false, other: "", q2: "" }); chosen(); $$("[data-pick]", box).forEach((x) => { x.classList.toggle("ghost", x !== b); x.setAttribute("aria-pressed", x === b); }); const c = $('[data-part="chosen"]', box); if (c) c.scrollIntoView({ block: "nearest" }); }
      else if (b.dataset.other) { hand.other = b.dataset.other; chosen(); }
      else if (b.dataset.fx === "move") { hand.move = !hand.move; chosen(); }
      else if (b.dataset.fx) {
        b.disabled = true;
        try { await preview(ctx, { kind: hand.kind, name: hand.name, act: b.dataset.fx === "preview" ? hand.act : b.dataset.fx, other: hand.other }); } finally { if (b.isConnected) b.disabled = false; }
      }
    });
  }
  F.fixit = { view, setArgs, preview, undo, linksPreview, linksApply, linksUndo, cleanSave, crashLoop, crashLoopPanel, crashCheckIn, crashTrack, healthPanel, plain, hand, handHtml, found, modList };
})(window.Concord);
