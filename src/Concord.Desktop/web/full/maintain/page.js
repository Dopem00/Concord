// Maintenance (lane concord_desktop_wave2_ui): the upkeep jobs on one screen, each with a preview first.
// - Plugin slots (ESLifier by MaskPlague): `eslifier slots` writes state\eslifier-slots.json (full slots of 254, light of
//   4,096, the plugins ESLifier can flag as they are or only by renumbering); `eslifier check` writes
//   state\eslifier-check.json after an ESLifier run; `eslifier find` says where ESLifier is. All reads: ESLifier does the
//   work, Concord never flags a plugin itself. The buttons run them with --json (one object on stdout, the state file's
//   shape) and draw that answer; an empty or non-JSON answer (an older concord.exe) falls back to the state file.
// - Dark faces (FaceGen): `darkface status --json` (from hccheck's face check), `darkface plan --json` the preview (it
//   writes only state\darkface\plan.*); `darkface apply` writes exactly that preview into the override mod and
//   `darkface undo` takes the last apply back: writes (confirm dialog, one-time token).
// - ITM cleaning (override copies): `itm status --json` (state\itm-check.json) lists the cleaned copies with stale or
//   shadowed ones flagged; `itm plan PLUGIN` shows what a clean would remove (a read on a scratch copy); `itm undo
//   PLUGIN` moves a cleaned copy out (a write). `itm apply PLUGIN` (xEdit cleans a copy into its own mod) is the
//   preview's Clean a copy button (a write, lane w021-winwrite).
// - xEdit Checks (lane concord_xfix_ui): `xfix assets | stacked | keywords | gear | zrange | udr --json` report, and with
//   --plan preview the override patch (houseCARL manifests in the list's xfix\ folder; no plugin is written). All reads;
//   the houseCARL `xfix ... --apply` and the CLI's `xfix relevel` stay on the command line (the host refuses them). Shown
//   when the concord.exe names xfix-json.
// - Apply (lane w021-winwrite, when the concord.exe names xfix-write): Write the patch runs `xfix write PORT --json` (the
//   preview, a read), says it in plain words, and on the user's yes `xfix write PORT --apply --json` with the host's token:
//   a new plugin in its own new mod folder, read back, in the ledger. Patches written lists `xfix changes --json`, each
//   with Undo (`xfix undo ID` previews, `--apply` with a token). Relevel Gear only behind its switch (--opt-in-relevel).
//   Every write ends in F.result: Concord's lines, the ledger entry as a link into History, and the undo.
// - ESLifier hand-off: Where is ESLifier? offers Open ESLifier (`eslifier open --launch`, a write with a token).
// - Navmesh patch (lane w021-navstamp): `navmesh status` writes state\navmesh\patch-status.json
//   (concord-navmesh-patch-status/1): each installed generated navmesh patch whose sidecar "<stem>.navstamp.json" holds
//   the per-cell stamps it was baked from, against today's (state\navmesh-cells.json), with the mods that changed the
//   cells. A read; the re-bake is the generator's. Shown when the concord.exe names navmesh-stamps.
// - Recipes and Plugin update: writers.js beside this file (F.writers).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, day, $, $$ } = C.util;
  const SLOTS = "state\\eslifier-slots.json", CHECK = "state\\eslifier-check.json", ITM = "state\\itm-check.json", JOURNAL = "state\\darkface\\journal";
  const ITM_NOTE = "ITMs are often harmless: your choice";

  // ---------- plugin slots ----------
  const PRESSURE = { over: ["red", "Over the limit"], tight: ["amber", "Getting tight"], "no-need": ["green", "Room to spare"] };
  const CHECK_STATE = { missing: ["red", "missing"], loses: ["red", "loses in MO2"], stale: ["amber", "stale"], warn: ["grey", "worth knowing"], ok: ["green", "fine"] };
  const pct = (k, of) => of ? Math.round(100 * k / of) : 0;
  // the last --json answer of slots / check in this window (for its adapter); the page draws it or the state file,
  // whichever is newer
  const fresh = { a: null, slots: null, check: null };
  const eslJson = (out) => { const j = F.lastJson(out); return j && typeof j === "object" && !Array.isArray(j) ? j : null; };
  const newer = (a, b) => !a ? b : !b ? a : String(a.taken || "") >= String(b.taken || "") ? a : b;

  function slotsPanel(s, c) {
    const buttons = `<div class="row" data-fs="mt-10px"><button class="btn" data-esl="slots">&#x21BB; ${s ? "Count again" : "Count the slots"}</button>
      <button class="btn ghost" data-esl="find">Where is ESLifier?</button>
      <button class="btn ghost" data-esl="check">Check ESLifier's output</button></div>
      ${cmd("eslifier slots --json · eslifier find --json · eslifier check --json")}`;
    const head = `<h3>Plugin slots (ESLifier)</h3><p class="small">The game loads at most 254 full plugins and 4,096 light ones. ESLifier (by MaskPlague) can make a plugin light; Concord only counts and picks, and checks ESLifier's output afterwards.</p>`;
    if (!s) return `<div class="panel" data-part="slots">${head}<p>${badge("grey", "Not checked yet")} Concord has not counted the slots of this list.</p>${buttons}</div>`;
    const [tone, word] = PRESSURE[s.pressure] || ["grey", s.pressure || "not judged"];
    const picks = (s.plugins || []).filter((p) => p.pick === "flag-only" || p.pick === "needs-compacting");
    const rows = picks.slice(0, 8).map((p) => `<tr><td class="small">${esc(p.name)}<br><span class="muted">${esc(p.mod)}</span></td>
      <td>${p.pick === "flag-only" ? badge("green", "flag only") : badge("amber", "renumbering")}</td>
      <td class="small">${(p.warnings || []).length ? (p.warnings || []).slice(0, 2).map(esc).join("<br>") : `<span class="muted">${esc(p.why)}</span>`}</td></tr>`).join("");
    const check = !c ? `<p class="small muted">${badge("grey", "Not checked")} ESLifier has not run yet, or Concord has not checked its output.</p>`
      : (() => {
        const bad = (c.rows || []).filter((r) => r.state === "missing" || r.state === "loses" || r.state === "stale");
        return `<p>${bad.length ? badge("red", plural(bad.length, "thing", "things") + " to fix") : badge("green", "Nothing missing")} ESLifier made ${plural((c.flagged || []).length, "plugin")} light and renumbered ${plural((c.compacted || []).length, "plugin")}; ${plural(c.output_files, "file")} in its output${c.output_mod ? ` (MO2 mod ${esc(c.output_mod)}, ${c.output_enabled ? "ticked" : "not ticked"})` : ""}. <span class="small muted">Checked ${esc(day(c.taken))}.</span></p>
          ${(c.rows || []).filter((r) => r.state !== "ok").slice(0, 6).map((r) => `<div class="small">${badge(...(CHECK_STATE[r.state] || ["grey", r.state]))} ${esc(r.line)}</div>`).join("")}`;
      })();
    return `<div class="panel" data-part="slots">${head}
      <p>${badge(tone, word)} <span class="small muted">Profile ${esc(s.profile)}, counted ${esc(day(s.taken))}${s.save ? `; save read: ${esc(s.save)}` : ""}.</span></p>
      <div class="small"><b>Full plugins: ${n(s.full)} / ${n(s.full_limit)}</b> <span class="muted">(${n(s.full_limit - s.full)} free)</span></div>
      <div class="bar" data-fs="m-8px-0" role="progressbar" aria-valuenow="${pct(s.full, s.full_limit)}" aria-valuemin="0" aria-valuemax="100" aria-label="Full plugin slots"><i data-pct="${pct(s.full, s.full_limit)}"></i></div>
      ${s.light_limit === 0 ? "" : `<div class="small"><b>Light plugins: ${n(s.light)} / ${n(s.light_limit)}</b> <span class="muted">(${n(s.light_limit - s.light)} free)</span></div>
      <div class="bar" data-fs="m-8px-0" role="progressbar" aria-valuenow="${pct(s.light, s.light_limit)}" aria-valuemin="0" aria-valuemax="100" aria-label="Light plugin slots"><i data-pct="${pct(s.light, s.light_limit)}"></i></div>`}
      <p>${badge("green", `${n(s.flag_only)} can be flagged as they are`)} ${badge("amber", `${n(s.needs_compacting)} only by renumbering`)} ${s.not_eligible ? badge("grey", `${n(s.not_eligible)} cannot be made light`) : ""} ${s.generators ? badge("grey", `${n(s.generators)} made by a tool`) : ""}</p>
      ${rows ? `<table><thead><tr><th>Plugin</th><th>How</th><th>Worth knowing</th></tr></thead><tbody>${rows}</tbody></table>${picks.length > 8 ? `<p class="small muted">${plural(picks.length - 8, "more plugin")}: the full report has all of them.</p>` : ""}` : ""}
      <p class="small muted">Renumbering changes record numbers: a save that already uses the plugin breaks, so do that before a new playthrough. Flag-only picks keep their numbers.</p>
      ${(s.notes || []).slice(0, 3).map((x) => `<p class="small muted">${esc(x)}</p>`).join("")}
      <h4>After ESLifier ran</h4>${check}
      <div class="row"><button class="btn ghost" data-act="report" data-path="state\\eslifier-slots.md">Full report</button></div>
      ${buttons}</div>`;
  }

  // Count the slots / Check ESLifier's output: a read job with --json; its answer is drawn at once (the state file when
  // the answer is not JSON). Resolves the answer, or null.
  async function eslRun(ctx, which) {
    const title = which === "slots" ? "Count plugin slots" : "Check ESLifier's output";
    const id = await F.runRead(ctx, title, ["eslifier", which, "--json"]);
    if (!id) return null;
    const j = await F.ended(ctx, id);
    const res = eslJson(j && j.stdout);
    if (res) { if (fresh.a !== ctx.adapter) Object.assign(fresh, { a: ctx.adapter, slots: null, check: null }); fresh[which] = res; }
    else if (j && j.state !== "done" && !(which === "check" && j.error && j.error.exit_code === 2)) F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || title + ": the step did not finish.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    return res;
  }

  async function findEslifier(ctx) {
    const r = await ctx.adapter.call(["eslifier", "find", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const f = eslJson(r.stdout);
    // the JSON answer as the plain text's lines; anything else (an older concord.exe) shows the text as it came
    const out = f ? [f.exe ? `ESLifier: ${f.exe}${f.where ? ` (${f.where})` : ""}` : "ESLifier: not found"]
      .concat((f.checks || []).map((c) => `  ${c.ok ? "ok  " : "FIX "} ${c.line}`), (f.notes || []).map((x) => `  note: ${x}`))
      : String(r.stdout || r.stderr || "").split(/\r?\n/).filter(Boolean);
    const found = f ? !!f.found : r.exit_code === 0;
    const answer = await ctx.openModal(`<h2 id="modal-title">${found ? "ESLifier is here" : "ESLifier was not found"}</h2>
      <div class="logtail" data-fs="max-height-220px-overflow-auto">${out.map(esc).join("\n") || "no answer"}</div>
      ${found ? `<p class="small">In ESLifier: scan, tick the plugins Concord listed, press ESL flag (flag only) or Compact + flag (renumbering), install its output as a mod at the bottom of MO2's list, then press Check ESLifier's output here.</p>`
        : `<p class="small">Get ESLifier (by MaskPlague) from Nexus Mods, or tell Concord where it is on the Tools page.</p>`}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn${found ? " ghost" : " primary"}" id="no" data-close>Close</button>${found ? `<button class="btn primary" data-close="open" data-esl-open>Open ESLifier&hellip;</button>` : ""}</div>${cmd("eslifier find --json" + (found ? " · eslifier open --launch" : ""))}`);
    if (answer === "open" && found) await eslOpen(ctx);
  }

  // the hand-off: ESLifier starts from its own folder (outside MO2's virtual folder); Concord changes nothing itself
  async function eslOpen(ctx) {
    const j = await F.write(ctx, "Open ESLifier", ["eslifier", "open", "--launch"], { id: "eslifier-open" });
    await F.result(ctx, "Open ESLifier", j, { ledger: false,
      next: "In ESLifier: scan, tick the plugins Concord listed, flag them, install its output as a mod at the bottom of MO2's list, then press Check ESLifier's output here.",
      undo: "Concord changed nothing itself. ESLifier's output is a mod of its own: untick or remove it in MO2." });
    return j;
  }

  // ---------- dark faces ----------
  const FACE_KIND = { split_bake: "head and skin from two mods", stale_bake: "old face bake", bake_absent: "no face bake", mesh_absent: "head mesh missing",
    tint_absent: "skin tint missing", foreign_index: "files of a missing plugin", one_source: "one source", family_split: "family split", inert: "unused", never_baked: "never baked", texture_pass: "a texture mod reworks it", other_hair: "same face, other hair" };
  const FIX_KIND = { override: ["green", "Concord can fix it"], "forward-or-rebake": ["amber", "forward or re-bake"], rebake: ["amber", "re-bake"], reinstall: ["amber", "reinstall"],
    check: ["grey", "look in the game"], reorder: ["amber", "move a mod in MO2"],
    "plugin-missing": ["grey", "plugin missing"], none: ["grey", "nothing to do"] };

  async function faces(a) {
    const r = await a.call(["darkface", "status", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    return r.exit_code === 0 && F.lastJson(r.stdout) ? { report: F.lastJson(r.stdout) } : { error: F.firstLine(r) || "Concord could not read the face check." };
  }

  // the face report looks through every mod's files (5 s on 4,000 mods), so the page does not wait for it: an answer within
  // 300 ms is drawn at once, else the panel says "Checking" and the page draws again when the answer is there
  let facesLate = null;
  async function facesSoon(a) {
    const late = facesLate;
    facesLate = null;
    if (late && late.a === a) return late.f;
    const p = faces(a);
    const f = await Promise.race([p, new Promise((r) => setTimeout(r, 300, null))]);
    if (f) return f;
    p.then((x) => { if (/^#full\/maintain(\/|$)/.test(location.hash) && F.ctx && F.ctx.adapter === a && F.ctx.rerender) { facesLate = { a, f: x }; F.ctx.rerender(); } });
    return { checking: true };
  }

  // the newest apply that is still in place (its journal says not undone): the undo button shows only then
  async function lastApply(a) {
    const files = ((await a.list(JOURNAL).catch(() => [])) || []).filter((f) => /\.json$/i.test(f.name)).map((f) => f.name).sort();
    for (let i = files.length - 1; i >= 0; i--) {
      const j = await a.read(JOURNAL + "\\" + files[i]).catch(() => null);
      if (j && !j.undone) return j;
    }
    return null;
  }

  function facesPanel(f, applied) {
    const head = `<h3>Dark faces</h3><p class="small">When the head and the skin colour of a character come from two different mods, the face can look dark or grey in the game. Concord can copy the matching pair into one new mod, <b>Concord - FaceGen Fixes</b>; your other mods stay as they are.</p>`;
    const buttons = `<div class="row" data-fs="mt-10px"><button class="btn" data-face="plan">Preview the fix&hellip;</button>${applied ? `<button class="btn ghost" data-face="undo">Undo the last fix&hellip;</button>` : ""}
      <button class="btn ghost" data-act="check" data-title="Check faces" data-args='["hccheck"]'>&#x21BB; Check faces again</button></div>
      ${cmd("darkface status --json · darkface plan --json · then darkface apply / darkface undo")}`;
    if (f.checking) return `<div class="panel" data-part="faces">${head}<p role="status">${badge("grey", "Checking")} Concord is comparing the face files of your mods. This part fills in by itself.</p></div>`;
    if (!f.report) return `<div class="panel" data-part="faces">${head}<p>${badge("grey", "Not checked yet")} ${F.lineHtml(f.error)}</p>
      <div class="row" data-fs="mt-10px"><button class="btn ghost" data-act="check" data-title="Check faces" data-args='["hccheck"]'>&#x21BB; Check faces</button></div>${cmd("hccheck · then darkface status --json")}</div>`;
    const r = f.report, open = (r.cases || []).filter((c) => !c.advisory && c.kind !== "one_source");
    const kinds = {};
    open.forEach((c) => { kinds[c.kind] = (kinds[c.kind] || 0) + 1; });
    const byCopy = open.filter((c) => c.fix_kind === "override").length, look = open.filter((c) => c.fix_kind !== "override" && /^(split|stale)_bake$/.test(c.kind)).length,
      rest = open.length - byCopy - look;
    const rows = open.slice().sort((x, y) => (y.fix_kind === "override") - (x.fix_kind === "override")).slice(0, 8).map((c) => `<tr><td class="small"><b>${esc(c.editor_id || c.form_id)}</b><br><span class="mono muted">${esc(c.form_id)}</span></td>
      <td class="small">${esc(FACE_KIND[c.kind] || c.kind)}<br><span class="muted">${esc(c.diagnosis)}</span></td>
      <td class="small">${badge(...(FIX_KIND[c.fix_kind] || ["grey", c.fix_kind]))}<br>${esc(c.fix)}</td></tr>`).join("");
    return `<div class="panel" data-part="faces">${head}
      <p>${byCopy ? badge("amber", plural(byCopy, "face") + " Concord can fix") : badge("green", open.length ? "Nothing Concord has to fix" : "No dark faces")}
        <span class="small muted">From the face check of ${esc(day(r.taken))}${r.complete ? "" : " (only the first findings per plugin were kept: run the face check again for all)"}.</span></p>
      ${look ? `<p class="small">${plural(look, "character")} may have a dark face that Concord cannot fix by copying. Preview the fix says why, and what you can do.</p>` : ""}
      ${rest ? `<p class="small">${plural(rest, "more character")} ${rest === 1 ? "has" : "have"} no matching face file. That is usual for characters a tool like SynthEBD makes. Look only if one of them has a dark face in the game.</p>` : ""}
      ${rows ? `<details class="item" data-part="authors"><summary><span class="t">Details for mod authors</span></summary><div class="body">` : ""}
      ${Object.keys(kinds).length ? `<p>${Object.keys(kinds).map((k) => badge("grey", `${n(kinds[k])} ${FACE_KIND[k] || k}`)).join(" ")}</p>` : ""}
      ${rows ? `<table><thead><tr><th>NPC</th><th>What is wrong</th><th>The fix</th></tr></thead><tbody>${rows}</tbody></table>${open.length > 8 ? `<p class="small muted">${plural(open.length - 8, "more NPC")}: "Preview the fix" lists the ones Concord can fix.</p>` : ""}</div></details>` : ""}
      ${(r.notes || []).slice(0, 3).map((x) => `<p class="small muted">${esc(x)}</p>`).join("")}
      ${applied ? `<p class="small">${badge("gold", "Fix in place")} ${plural((applied.files || []).length, "face file")} written ${esc(day(applied.stamp ? applied.stamp.replace(/^(\d{4})(\d{2})(\d{2})-(\d{2})(\d{2}).*$/, "$1-$2-$3T$4:$5:00") : ""))}. Undo takes them back.</p>` : ""}
      ${buttons}</div>`;
  }

  async function facePlan(ctx) {
    const r = await ctx.adapter.call(["darkface", "plan", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const p = r.exit_code === 0 ? F.lastJson(r.stdout) : null;
    if (!p) { F.toast(`&#x2716; ${F.lineHtml(F.firstLine(r) || "Concord could not make the preview.")}`); return; }
    const items = p.items || [], write = items.filter((i) => i.action === "add" || i.action === "replace"), blocked = items.filter((i) => i.action === "blocked"), left = p.left || [];
    // one line per character, by the name its mod gave it; the files are for mod authors
    const people = new Map();
    write.forEach((i) => { if (!people.has(i.form_id)) people.set(i.form_id, i); });
    const count = plural(people.size, "character");
    const ok = await ctx.openModal(`<h2 id="modal-title">${write.length ? `Copy the faces of ${count}?` : "Nothing to copy"}</h2>
      ${write.length ? `<p>Did you see a dark face on one of them in the game? If not, press Cancel: these faces are probably fine.</p>
        <p>If you go on, each character below gets the face of the mod named beside it. If another mod gave it a new hair, the old hair comes back.</p>
        <ul class="small fx-list" data-part="faces-list" tabindex="0" aria-label="The characters and the mod their face comes from">${[...people.values()].map((i) => `<li><span><b>${esc(i.editor_id || i.form_id)}</b> <span class="muted">gets the face from ${esc(i.from_mod === "<game Data>" ? "the game itself" : i.from_mod)}</span></span></li>`).join("")}</ul>
        <p class="small muted">These are the names the mod authors gave them, so some look odd.</p>
        <ul><li>The faces go into a new mod, <b>${esc(p.mod_name)}</b>. Your other mods stay as they are.</li>
          <li>${p.mod_enabled ? "That mod is already on in MO2." : "Afterwards open MO2 and turn that mod on in the left list."}</li>
          <li>You can undo it on the Maintenance page.</li></ul>`
        : `<p>${left.length ? "There is no face Concord can fix by copying." : "Every face Concord can fix is fixed already."}</p>`}
      ${left.length ? `<div data-part="faces-left"><p><b>Nothing is copied for ${plural(left.length, "character")}</b></p>
        <ul class="small fx-list" tabindex="0" aria-label="The characters Concord copies nothing for, and what to do">${left.map((x) => `<li><span><b>${esc(x.editor_id || x.form_id)}</b> <span class="muted">${esc(x.say)}</span></span></li>`).join("")}</ul></div>` : ""}
      ${blocked.length ? `<div class="panel" role="alert">${badge("amber", "Left alone")} ${plural([...new Set(blocked.map((i) => i.form_id))].length, "character")}: the folder of the new mod holds a file Concord did not make.</div>` : ""}
      ${write.length || (p.not_by_copy || []).length ? `<details class="small" data-part="authors"><summary>Details for mod authors</summary><ul>${write.slice(0, 10).map((i) => `<li>${esc(i.editor_id || i.form_id)}: <span class="mono">${esc(i.rel)}</span> from ${esc(i.from_mod)}${i.action === "replace" ? " (replaces Concord's earlier copy)" : ""}</li>`).join("")}${write.length > 10 ? `<li class="muted">${plural(write.length - 10, "more file")}</li>` : ""}${(p.not_by_copy || []).slice(0, 6).map((x) => `<li>Not fixed by a copy: ${esc(x)}</li>`).join("")}</ul></details>` : ""}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${write.length ? "Cancel" : "Close"}</button>${write.length ? `<button class="btn primary" data-close="ok">Copy these faces</button>` : ""}</div>
      ${cmd("darkface plan --json · then darkface apply")}`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, "Write the face fix", ["darkface", "apply"], { id: "darkface" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, "Write the face fix", j, { next: "Open MO2 and turn the new mod on in the left list.",
      undo: "Undo the last fix, on this card: Concord takes its face files back out." });
  }

  async function faceUndo(ctx) {
    const ok = await ctx.openModal(`<h2 id="modal-title">Undo the last face fix?</h2>
      <p>Concord takes back the face files its last fix wrote into the override mod, and puts back its own earlier copies where it replaced one. A file someone else changed since is left as it is, and Concord says so.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Undo it</button></div>
      ${cmd("darkface undo")}`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, "Undo the face fix", ["darkface", "undo"], { id: "darkface" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, "Undo the face fix", j, { undo: "Preview the fix again and write it." });
  }

  // ---------- ITM cleaning ----------
  const ITM_FLAG = { STALE: ["red", "stale: hides an update"], "ORIGINAL GONE": ["red", "original gone"], "IN BETWEEN": ["amber", "another copy in between"],
    SHADOWED: ["amber", "loses to another copy"], "NOT ENABLED": ["grey", "not on in MO2"], "COPY CHANGED": ["amber", "changed by another tool"],
    "COPY GONE": ["amber", "copy gone"], "NO MANIFEST": ["amber", "not Concord's record"] };

  function itmPanel(r) {
    const copies = (r && r.copies) || [], stale = copies.filter((c) => (c.flags || []).includes("STALE"));
    const list = copies.map((c) => `<li><b>${esc(c.plugin)}</b> <span class="small muted">in ${esc(c.mod_folder)}</span>
      ${c.ok ? badge("green", "fine") : (c.flags || []).map((f) => badge(...(ITM_FLAG[f] || ["amber", f.toLowerCase()]))).join(" ")}
      ${c.manifest ? `<div class="small muted">Made ${esc(day(c.manifest.made))}: ${plural(c.manifest.removed, "ITM record")} removed, ${plural(c.manifest.undeleted, "deleted reference")} restored.</div>` : ""}
      ${c.ok ? "" : `<ul class="small">${(c.lines || []).slice(0, 3).map((l) => `<li>${esc(l)}</li>`).join("")}</ul>`}
      ${c.manifest ? `<button class="btn ghost" data-itm-undo="${esc(c.plugin)}">Undo&hellip;</button>` : ""}</li>`).join("");
    return `<div class="panel" data-part="itm"><h3>ITM cleaning (override copies)</h3>
      <p class="small">An ITM is a record a plugin copies from its master without changing it. Concord never cleans the plugin itself: xEdit cleans a <b>copy</b>, which goes into its own mod below the original (in MO2 the lower one wins), and undo moves it out again.</p>
      <p>${badge("grey", "Note")} <b>${ITM_NOTE}.</b> <span class="small muted">They mostly undo another mod's change to the same record; leaving them is fine.</span></p>
      ${!r ? `<p>${badge("grey", "Not checked yet")} Concord has not looked for cleaned copies in this list.</p>`
        : copies.length ? `${stale.length ? `<div class="err" role="alert"><h3>&#x26A0; ${plural(stale.length, "cleaned copy is", "cleaned copies are")} stale</h3><p>The original plugin was updated after the copy was made, so the copy still holds the old version and hides the update. Undo it, or clean the new version.</p></div>` : ""}
          <ul>${list}</ul><p class="small muted">Checked ${esc(day(r.taken))}.</p>`
        : `<p>${badge("green", "No cleaned copies")} <span class="small muted">Checked ${esc(day(r.taken))}.</span></p>`}
      <div class="row"><label class="small" for="itm-plugin">Plugin</label><input id="itm-plugin" type="text" data-names="plugin" autocomplete="off" placeholder="for example: Snowy Paths.esp" data-fs="width-220px">
        <button class="btn" data-itm="plan">Preview a clean&hellip;</button>
        <button class="btn ghost" data-act="check" data-title="Check cleaned copies" data-args='["itm","status","--json"]'>&#x21BB; Check the copies</button></div>
      <p class="small muted">The preview runs xEdit on a scratch copy and lists what a clean would remove; nothing in your list changes. After it, Clean a copy asks you first: xEdit cleans a copy into its own new mod, and Undo moves it out again.</p>
      ${cmd("itm status --json · itm plan PLUGIN · then itm apply PLUGIN · itm undo PLUGIN")}</div>`;
  }

  const PLUGIN = /^[^\\/:*?"<>|]+\.(esp|esm|esl)$/i;

  async function itmPlan(ctx, root) {
    const name = ($("#itm-plugin", root) || {}).value ? $("#itm-plugin", root).value.trim() : "";
    if (!PLUGIN.test(name) || name.includes("..")) { F.toast("&#x2716; Name one plugin file, for example Snowy Paths.esp."); return; }
    F.toast(`&#x23F3; Previewing a clean of ${esc(name)}: xEdit takes a minute.`);
    const r = await ctx.adapter.call(["itm", "plan", name]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const out = String(r.stdout || "").split(/\r?\n/).filter((l) => l.trim());
    const can = r.exit_code === 0;
    const answer = await ctx.openModal(`<h2 id="modal-title">What a clean of ${esc(name)} would remove</h2>
      ${can ? `<div class="logtail" data-fs="max-height-220px-overflow-auto">${out.map(esc).join("\n") || "nothing"}</div>`
        : `<div class="err" role="alert"><h3>&#x2716; No preview</h3><p class="small">${F.lineHtml(F.firstLine(r) || "Concord could not make the preview.")}</p></div>`}
      <p class="small">${ITM_NOTE}. Nothing was changed.</p>
      ${can ? `<ul class="small"><li>Clean a copy: xEdit removes exactly these records from a <b>copy</b> of ${esc(name)}, which goes into its own new mod folder, below the original in MO2 (the lower one wins). The original is not touched.</li>
        <li>Concord writes the change down in History; Undo on this card moves the copy's folder into Concord's backups.</li><li>MO2 and the game must be closed.</li></ul>` : ""}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn${can ? " ghost" : " primary"}" id="no" data-close>${can ? "Cancel" : "Close"}</button>${can ? `<button class="btn primary" data-close="ok" data-itm-apply>Clean a copy</button>` : ""}</div>
      ${cmd(`itm plan "${name}"` + (can ? ` · then itm apply "${name}"` : ""))}`);
    if (answer !== "ok" || !can) return null;
    const j = await F.write(ctx, `Clean a copy of ${name}`, ["itm", "apply", name], { id: "itm", label: "Cleaning a copy (xEdit)" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, `Clean a copy of ${name}`, j, { next: `${F.MO2_SHOW}. The cleaned copy's mod must be on and load after the original. Then press Check the copies.`,
      undo: `Undo beside ${esc(name)} on this card: the copy's folder moves into Concord's backups.` });
    return j;
  }

  async function itmUndo(ctx, plugin) {
    const ok = await ctx.openModal(`<h2 id="modal-title">Undo the cleaned copy of ${esc(plugin)}?</h2>
      <p>The cleaned copy's mod folder moves out of MO2's mods into Concord's backups (nothing is deleted). The original plugin was never touched, so the game loads it again. MO2 drops the folder's line on its next refresh.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Undo it</button></div>
      ${cmd(`itm undo "${plugin}"`)}`);
    if (ok !== "ok") return;
    const j = await F.write(ctx, `Undo the cleaned copy of ${plugin}`, ["itm", "undo", plugin], { id: "itm" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, `Undo the cleaned copy of ${plugin}`, j, { next: `${F.MO2_SHOW}: the copy's mod is gone from its list.`, undo: "Preview a clean again and clean a new copy." });
  }

  // ---------- xEdit checks (xfix) ----------
  // the six read-only ports by their short names; counts: the answer's count keys worth a badge, in plain words
  const XFIX = [
    { key: "assets", name: "Missing Assets", what: "meshes, textures and face files a record names but no mod has", patch: false,
      counts: [["broken", "red", "broken: something uses it"], ["unused", "grey", "unused"]] },
    { key: "stacked", name: "Stacked Duplicates", what: "the same object placed twice on the same spot", patch: true,
      counts: [["toDisable", "amber", "to disable"], ["leftAlone", "grey", "left alone"]] },
    { key: "keywords", name: "Invalid Keywords", what: "keyword slots that are blank or name something that is not a keyword", patch: true,
      counts: [["bad", "amber", "bad keyword entries"], ["records", "grey", "records affected"]] },
    { key: "gear", name: "NPC Gear Duplicates", what: "two items for one slot on an NPC or in an outfit", patch: true,
      counts: [["removed", "amber", "duplicates to remove"], ["wornCounts", "grey", "worn counts"], ["ammo", "grey", "ammo stacks"]] },
    { key: "zrange", name: "Z-Range", what: "objects and navmeshes outside the height the game handles (30,000 up or down)", patch: true,
      counts: [["objectsOutside", "amber", "objects outside"], ["navmeshesOutside", "amber", "navmeshes outside"], ["deletedNavmeshes", "grey", "deleted navmeshes win"]] },
    { key: "udr", name: "Deleted Refs (UDR)", what: "deleted placed objects that still win and can crash the game", patch: true,
      counts: [["udrs", "red", "deleted refs"], ["deletedNavmeshes", "grey", "deleted navmeshes (see the Navmesh page)"]] },
  ];
  const XFIX_NOTE = "Here you see what a patch would change. This version of Concord cannot write it from the window";
  // with xfix-write (lane w021-winwrite): the window applies them itself, after the preview and the user's yes
  const XFIX_WRITE_NOTE = "Override patches are previewed here first; Write the patch shows exactly what it writes and asks you before it writes";
  const canX = () => !F.shell || !F.shell.allowed || F.shell.allowed(["xfix-json"]);
  const canXW = () => !F.shell || !F.shell.allowed || F.shell.allowed(["xfix-write"]);
  // this window's answers per check (and the picked check, the relevel switch), kept with their adapter
  const xf = { a: null, pick: "assets", res: {}, relevel: false };
  F.forgets.push(() => { Object.assign(fresh, { a: null, slots: null, check: null }); facesLate = null; xf.a = null; });
  const xstate = (a) => { if (xf.a !== a) Object.assign(xf, { a, pick: "assets", res: {}, relevel: false }); return xf; };
  // the report as a path in the list's folder (xfix\<port>\<stamp>\report.md), for the window's Open
  const xreport = (p) => { const s = String(p || ""), i = s.toLowerCase().lastIndexOf("\\xfix\\"); return i >= 0 ? s.slice(i + 1) : null; };

  function xfixResult(x, r) {
    if (!r) return `<p>${badge("grey", "Not run yet")} <span class="small">Run the check: it reads every active plugin and takes a minute or two on a large list.</span></p>`;
    if (r.text) return `<p>${badge("grey", "Plain answer")} ${esc(r.text)} <span class="small muted">This concord.exe printed no details; update Concord's main files for the full answer.</span></p>`;
    const found = Number(r.findings) || 0;
    const chips = x.counts.filter(([k]) => r.counts && Number(r.counts[k]) > 0).map(([k, tone, word]) => badge(tone, `${n(r.counts[k])} ${word}`)).join(" ");
    const rep = xreport(r.report);
    const plan = !r.plan ? "" : (r.patches || []).length
      ? `<p>${badge("gold", "Patch preview")} ${plural(r.edits || 0, "edit")} for <b>${(r.patches || []).map(esc).join(", ")}</b>: a new plugin in its own new mod folder. Nothing was written; your plugins are as they were.</p>`
      : `<p>${badge("green", "No patch needed")} <span class="small">The preview plans no edit.</span></p>`;
    return `<p>${found ? badge("amber", plural(found, "finding")) : badge("green", "Nothing found")} ${chips}</p>
      <p class="small muted">${esc(r.summary || "")}</p>
      ${(r.items || []).length ? `<ul class="small" data-xfix-items>${r.items.slice(0, 8).map((l) => `<li>${esc(l)}</li>`).join("")}</ul>` : ""}
      ${(r.items || []).length > 8 || r.more ? `<p class="small muted">${plural(Math.max(0, (r.items || []).length - 8) + (Number(r.more) || 0), "more finding")}: the full report has all of them.</p>` : ""}
      ${plan}
      ${rep ? `<div class="row"><button class="btn ghost" data-act="report" data-path="${esc(rep)}">Full report</button></div>` : ""}`;
  }

  // the patches xfix write made (xfix changes --json), each with its undo and its ledger line
  async function xfixChanges(a) {
    if (!canXW()) return null;
    const r = await a.call(["xfix", "changes", "--json"]).catch(() => null);
    return (r && r.exit_code === 0 && (F.lastJson(r.stdout) || {}).changes) || [];
  }

  function xfixWritten(changes) {
    if (!changes || !changes.length) return "";
    return `<h4>Patches written</h4><ul class="small" data-part="xfix-written">${changes.slice(0, 8).map((c) => `<li><b>${esc(c.plugin)}</b> <span class="muted">(${esc(c.title)}: ${plural(c.edits, "edit")} in ${plural(c.records, "record")}; ${esc(c.outcome || "in place")}, ${esc(day(c.when))})</span>
      ${c.ledger_id ? `<a href="#history/entry/${encodeURIComponent(c.ledger_id)}" data-ledger-link="${esc(c.ledger_id)}">In History</a>` : ""}
      ${c.can_undo ? `<button class="btn ghost" data-xfix-undo="${esc(c.id)}" data-plugin="${esc(c.plugin)}">Undo&hellip;</button>` : `<span class="muted">${esc(c.why)}</span>`}</li>`).join("")}</ul>
      ${changes.length > 8 ? `<p class="small muted">${plural(changes.length - 8, "more patch", "more patches")}: concord xfix changes lists all of them.</p>` : ""}`;
  }

  // Relevel Gear: off unless the user switches it on here; only then is its write button live (--opt-in-relevel)
  function relevelPart(st) {
    return `<div data-part="xfix-relevel"><h4>Relevel Gear (opt-in)</h4>
      <p class="small">${badge("amber", "Changes game balance")} Sets the level each weapon and armour piece appears at in leveled lists, and its stats, to UESP's material tiers (method from nicktheduke's Relevel Gear). Most lists never need it; it stays off unless you switch it on.</p>
      <div class="row"><label class="small"><input type="checkbox" data-xfix-relevel${st.relevel ? " checked" : ""}> Yes, I want my gear relevelled (this changes game balance)</label>
        <button class="btn${st.relevel ? "" : " ghost"}" data-xfix-write="relevel"${st.relevel ? "" : ` disabled aria-disabled="true"`}>Write the relevel patch&hellip;</button></div>
      ${cmd("xfix write relevel --opt-in-relevel --json · then --apply")}</div>`;
  }

  function xfixPanel(a, changes) {
    const st = xstate(a), x = XFIX.find((p) => p.key === st.pick) || XFIX[0], r = st.res[x.key];
    const head = `<h3>xEdit Checks (xfix)</h3><p class="small">Six checks from well-known xEdit scripts, rebuilt inside Concord (methods from nicktheduke's Sloppy xEdit Utility Package, used as its page allows, with credit, and from Rob's Bug Fixes). The page credits ElminsterAU and the xEdit team, and UESP for the material tables. The checks read your plugins and change nothing.</p>`;
    if (!canX()) return `<div class="panel" data-part="xfix">${head}<p>${badge("grey", "Not in this version")} The concord.exe beside this window has no xEdit checks for the window yet; update Concord's main files.</p></div>`;
    const picks = XFIX.map((p) => `<button class="btn${p.key === x.key ? "" : " ghost"}" data-xfix-pick="${p.key}" aria-pressed="${p.key === x.key}">${esc(p.name)}${st.res[p.key] && !st.res[p.key].text ? ` (${n(Number(st.res[p.key].findings) || 0)})` : ""}</button>`).join("");
    const w = canXW();
    const apply = !x.patch ? "Missing Assets only reports: there is no patch."
      : w ? `Write the patch makes a new plugin in its own new mod folder (never one of yours), reads it back, and writes the change down in History; it does nothing until you turn it on in MO2, and Undo below moves its folder out again.`
      : x.key === "udr" ? `<p class="small muted">This window shows what would change. It cannot write this patch.</p>${cmd("xfix udr --out PATCH.esp · then xfix udr verify --patch PATCH.esp")}`
      : `<p class="small muted">This window shows what would change. It cannot write this patch.</p>${cmd(`xfix ${x.key} --apply`)}`;
    return `<div class="panel" data-part="xfix">${head}
      <div class="row" role="group" aria-label="Pick a check">${picks}</div>
      <h4>${esc(x.name)}</h4><p class="small">Finds ${esc(x.what)}.</p>
      ${xfixResult(x, r)}
      <div class="row" data-fs="mt-10px"><button class="btn" data-xfix-run="${x.key}">&#x21BB; ${r ? "Run again" : "Run the check"}</button>
        ${x.patch ? `<button class="btn ghost" data-xfix-plan="${x.key}">Preview the patch</button>` : ""}
        ${x.patch && w ? `<button class="btn primary" data-xfix-write="${x.key}">Write the patch&hellip;</button>` : ""}</div>
      <div class="small mt12">${badge("grey", "Preview first")} <b>${w ? XFIX_WRITE_NOTE : XFIX_NOTE}.</b> ${apply}${w ? "" : " Relevel Gear changes the balance of the game."}</div>
      ${cmd(`xfix ${x.key} --json${x.patch ? ` · xfix ${x.key} --plan --json` : ""}${x.patch && w ? ` · xfix write ${x.key} --json, then --apply` : ""}`)}
      ${w ? xfixWritten(changes) + relevelPart(st) : ""}</div>`;
  }

  // Write the patch: the preview (`xfix write PORT --json`, a read job: it reads every plugin), in plain words, then on the
  // user's yes the same line with --apply and the host's token; the result dialog with the read-back, the ledger entry and
  // the undo. Relevel only while its switch is on. Resolves the ended write job, or null.
  async function xfixWrite(ctx, key) {
    const st = xstate(ctx.adapter), x = XFIX.find((p) => p.key === key && p.patch) || (key === "relevel" ? { key, name: "Relevel Gear" } : null);
    if (!x || !canXW()) return null;
    if (key === "relevel" && !st.relevel) { F.toast("&#x2716; Switch Relevel Gear on first: it changes game balance."); return null; }
    const base = ["xfix", "write", key].concat(key === "relevel" ? ["--opt-in-relevel"] : []);
    const id = await F.runRead(ctx, `Preview the patch: ${x.name}`, base.concat(["--json"]));
    if (!id) return null;
    const pj = await F.ended(ctx, id);
    const p = (eslJson(pj && pj.stdout) || {}).preview;
    if (!p) { F.toast(`&#x2716; ${F.lineHtml((pj && pj.error && pj.error.first_line) || "Concord could not make the preview.")}`); return null; }
    const items = p.items || [], shown = Math.min(10, items.length);
    const ok = await ctx.openModal(`<h2 id="modal-title">${p.refusal ? `No ${esc(x.name)} patch to write` : `Write the ${esc(x.name)} patch?`}</h2>
      ${p.refusal ? `<div class="panel" role="alert">${badge("amber", "Not written")} ${esc(p.refusal)}.</div>`
        : `<p>Concord writes <b>one new patch plugin</b>, <b>${esc(p.plugin)}</b>, with ${plural(p.edits, "edit")} in ${plural(p.records, "record")}, into a new mod folder in MO2's mods, exactly as listed here.</p>
        <ul class="small" data-xfix-preview>${items.slice(0, shown).map((l) => `<li>${esc(l)}</li>`).join("")}${p.records > shown ? `<li class="muted">${plural(p.records - shown, "more record")}</li>` : ""}</ul>
        ${p.skipped ? `<p class="small muted">${plural(p.skipped, "record")} the check found ${p.skipped === 1 ? "is" : "are"} left out, each with its reason in the check's report.</p>` : ""}
        ${p.protected ? `<p class="small muted">${plural(p.protected, "object")} left alone: a script, link or quest needs them.</p>` : ""}
        ${(p.masters || []).length ? `<p class="small muted">It needs ${plural(p.masters.length, "master")}: ${p.masters.map(esc).join(", ")}.</p>` : ""}
        ${key === "relevel" ? `<div class="panel" role="alert">${badge("amber", "Changes game balance")} Gear will appear at other levels than your mods set. Undo takes the patch back out.</div>` : ""}
        <ul><li>Your plugins are not changed.</li><li>The new mod is not turned on: turn it on in MO2 to use it (a new mod loads last, after the plugins it fixes).</li>
          <li>Concord reads the patch back from disk, writes the change down in History, and Undo moves the folder into Concord's backups.</li>
          <li>If your list changed since this preview, Concord writes nothing and asks you to look again.</li></ul>
        <p class="small muted">MO2 and the game must be closed.</p>`}
      ${(p.notes || []).slice(0, 3).map((t) => `<p class="small muted">${esc(t)}</p>`).join("")}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${p.refusal ? "Close" : "Cancel"}</button>${p.refusal ? "" : `<button class="btn primary" data-close="ok">Write the patch</button>`}</div>
      ${cmd(base.join(" ") + " --json" + (p.refusal ? "" : " · then --apply"))}`);
    if (ok !== "ok" || p.refusal) return null;
    const j = await F.write(ctx, `Write the ${x.name} patch`, base.concat(["--apply", "--json"]), { id: "xfix-write", label: `Writing ${p.plugin}` });
    const s = (eslJson(j && j.stdout) || {}).session;
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, `Write the ${x.name} patch`, j, {
      lines: s ? [`${s.plugin} in the new mod folder '${String(s.mod_dir || "").split("\\").pop()}': ${plural(s.edits, "edit")} in ${plural(s.records, "record")}.`]
        .concat((s.read_back || []).slice(0, 8).map((l) => "read back: " + l)) : undefined,
      ledger: s && s.ledger_id,
      next: `${F.MO2_SHOW} and turn the new mod on. It loads last, after the plugins it fixes. Then run the check again: it should find nothing left.`,
      undo: "Patches written, on this card: Undo moves its folder into Concord's backups." });
    return j;
  }

  // Undo a patch xfix write made: its own preview (`xfix undo ID`, a read), then --apply with the token
  async function xfixUndo(ctx, id, plugin) {
    const r = await ctx.adapter.call(["xfix", "undo", id]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const said = String(r.stdout || "").split(/\r?\n/).filter((l) => l.trim());
    const can = r.exit_code === 0;
    const ok = await ctx.openModal(`<h2 id="modal-title">Undo ${esc(plugin)}?</h2>
      ${can ? `<ul class="small">${said.map((l) => `<li>${esc(l)}</li>`).join("")}</ul>` : `<div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(r) || "Concord cannot undo this patch.")}</p></div>`}
      <p class="small muted">Nothing is deleted. MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${can ? "Cancel" : "Close"}</button>${can ? `<button class="btn primary" data-close="ok">Undo it</button>` : ""}</div>
      ${cmd(`xfix undo ${id}` + (can ? " · then --apply" : ""))}`);
    if (ok !== "ok" || !can) return null;
    const j = await F.write(ctx, `Undo ${plugin}`, ["xfix", "undo", id, "--apply"], { id: "xfix-write" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, `Undo ${plugin}`, j, { next: `${F.MO2_SHOW}: the patch's mod is gone from its list.`, undo: "To use the patch again, write it again here, or move its folder back from Concord's backups with MO2 closed." });
    return j;
  }

  // Run the check / Preview the patch: a read job with --json; its answer is kept for this window and drawn. Resolves
  // the answer, or null.
  async function xfixRun(ctx, key, plan) {
    const x = XFIX.find((p) => p.key === key);
    if (!x || (plan && !x.patch)) return null;
    const title = `${plan ? "Preview the patch" : "xEdit check"}: ${x.name}`;
    const args = ["xfix", key].concat(plan ? ["--plan", "--json"] : ["--json"]);
    const id = await F.runRead(ctx, title, args);
    if (!id) return null;
    const j = await F.ended(ctx, id);
    const st = xstate(ctx.adapter);
    st.pick = key;
    const res = eslJson(j && j.stdout);
    if (res) st.res[key] = res;
    else if (j && j.state === "done") st.res[key] = { text: String((j.stdout || []).find((l) => String(l).trim()) || "done") };
    else if (j) F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || title + ": the step did not finish.")}`);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    return res;
  }

  // ---------- navmesh patch (out of date?) ----------
  const NAVPATCH = "state\\navmesh\\patch-status.json";
  const canNav = () => !F.shell || !F.shell.allowed || F.shell.allowed(["navmesh-stamps"]);

  function navPatchPanel(p) {
    if (!canNav()) return "";
    const head = `<h3>Navmesh patch</h3><p class="small">A generated navmesh patch is baked from the cells as they were. When a mod changes one of those cells afterwards, the patch is out of date there: doors and other mods point at its triangles, so those cells need a new bake.</p>`;
    const button = `<div class="row" data-fs="mt-10px"><button class="btn" data-navpatch="status">&#x21BB; ${p ? "Check again" : "Check the navmesh patch"}</button></div>${cmd("navmesh status · navmesh cells")}`;
    if (!p) return `<div class="panel" data-part="navpatch">${head}<p>${badge("grey", "Not compared yet")} Concord has not compared your navmesh patch with the list yet.</p>${button}</div>`;
    const list = p.patches || [];
    if (!list.length) return `<div class="panel" data-part="navpatch">${head}<p>${badge("grey", "No patch to compare")} No installed navmesh patch carries its bake's stamps (a <span class="mono">.navstamp.json</span> file next to the plugin). <span class="small muted">Checked ${esc(day(p.taken))}.</span></p>${button}</div>`;
    const rows = list.map((x) => {
      const by = (x.by || []).slice(0, 4).map((b) => `${esc(b.mod)} (${plural(b.cells, "cell")})`).join(", ");
      const word = x.error ? badge("red", "Cannot read its stamps") : x.out_of_date ? badge("amber", `Out of date for ${plural(x.out_of_date, "cell")}`) : badge("green", "Up to date");
      return `<div class="item"><div class="row">${word} <b>${esc(x.plugin)}</b>${x.mod ? ` <span class="small muted">(${esc(x.mod)})</span>` : ""}</div>
        ${x.error ? `<p class="small">${esc(x.error)}</p>` : `<p class="small">${x.out_of_date ? `Your navmesh patch is out of date for ${plural(x.out_of_date, "cell")}${by ? ` (${by} changed them)` : ""}${x.gone ? `; ${plural(x.gone, "cell")} no longer in the list` : ""}.` : `All ${plural(x.cells, "cell")} it was baked from are as they were.`}${x.baked ? ` <span class="muted">Baked ${esc(day(x.baked))}.</span>` : ""}</p>`}</div>`;
    }).join("");
    return `<div class="panel" data-part="navpatch">${head}${rows}<p class="small muted">Checked ${esc(day(p.taken))}. To fix: bake the cells named again with the navmesh generator (it reads <span class="mono">state\\navmesh-cells.json</span>), then install the new patch with its stamps. Nothing here changes your list.</p>${button}</div>`;
  }

  async function navPatchRun(ctx) {
    const id = await F.runRead(ctx, "Check the navmesh patch", ["navmesh", "status"]);
    if (!id) return;
    await F.ended(ctx, id);
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
  }

  // ---------- the page ----------
  async function view(ctx) {
    const a = ctx.adapter;
    const [s0, c0, f, applied, itm, nav, xw, more] = await Promise.all([a.read(SLOTS).catch(() => null), a.read(CHECK).catch(() => null), facesSoon(a), lastApply(a), a.read(ITM).catch(() => null),
      canNav() ? a.read(NAVPATCH).catch(() => null) : null, canX() ? xfixChanges(a) : null, F.writers ? F.writers.load(a) : null]);
    const mine = fresh.a === a ? fresh : {};
    const s = newer(mine.slots, s0), c = newer(mine.check, c0);
    return F.detail({ title: "Maintenance",
      what: `<p>Upkeep jobs: how full your plugin slots are and what ESLifier can do about it, NPCs whose face turns dark in the game, the cleaned (ITM) copies of plugins, six xEdit checks of your plugins, recipe files from your AI app, and a mod update against your own copy of its plugin.</p>`,
      why: `<p>Past 254 full plugins the game does not load them all. A dark face is a face file pair from two mods. A cleaned copy made before an update hides that update.</p>`,
      todo: `<p>Each part shows what it would do first. Writes ask you before they run, and each one can be undone.</p>`,
      body: slotsPanel(s, c) + facesPanel(f, applied) + itmPanel(itm) + xfixPanel(a, xw) + navPatchPanel(nav) + (F.writers ? F.writers.panels(a, more || []) : "") });
  }

  F.pages.push({
    route: /^full\/maintain(\/|$)/, render: view,
    bind(root, ctx) {
      const busy = (fn) => async (b) => { if (b.disabled) return; b.disabled = true; try { await fn(); } finally { if (b.isConnected) b.disabled = false; } };
      $$('[data-esl="find"]', root).forEach((b) => b.addEventListener("click", () => busy(() => findEslifier(ctx))(b)));
      $$('[data-esl="slots"], [data-esl="check"]', root).forEach((b) => b.addEventListener("click", () => busy(() => eslRun(ctx, b.dataset.esl))(b)));
      $$('[data-face="plan"]', root).forEach((b) => b.addEventListener("click", () => busy(() => facePlan(ctx))(b)));
      $$('[data-face="undo"]', root).forEach((b) => b.addEventListener("click", () => faceUndo(ctx)));
      $$('[data-itm="plan"]', root).forEach((b) => b.addEventListener("click", () => busy(() => itmPlan(ctx, root))(b)));
      $$("[data-itm-undo]", root).forEach((b) => b.addEventListener("click", () => itmUndo(ctx, b.dataset.itmUndo)));
      $$("[data-xfix-pick]", root).forEach((b) => b.addEventListener("click", () => { xstate(ctx.adapter).pick = b.dataset.xfixPick; if (F.ctx && F.ctx.rerender) F.ctx.rerender(); }));
      $$("[data-xfix-run]", root).forEach((b) => b.addEventListener("click", () => busy(() => xfixRun(ctx, b.dataset.xfixRun, false))(b)));
      $$("[data-xfix-plan]", root).forEach((b) => b.addEventListener("click", () => busy(() => xfixRun(ctx, b.dataset.xfixPlan, true))(b)));
      $$('[data-navpatch="status"]', root).forEach((b) => b.addEventListener("click", () => busy(() => navPatchRun(ctx))(b)));
      $$("[data-xfix-write]", root).forEach((b) => b.addEventListener("click", () => busy(() => xfixWrite(ctx, b.dataset.xfixWrite))(b)));
      $$("[data-xfix-undo]", root).forEach((b) => b.addEventListener("click", () => busy(() => xfixUndo(ctx, b.dataset.xfixUndo, b.dataset.plugin))(b)));
      if (F.writers) F.writers.bind(root, ctx, busy);
      $$("[data-xfix-relevel]", root).forEach((b) => b.addEventListener("change", () => { xstate(ctx.adapter).relevel = !!b.checked; if (F.ctx && F.ctx.rerender) F.ctx.rerender(); }));
    }
  });
  F.maintain = { view, slotsPanel, facesPanel, itmPanel, faces, lastApply, facePlan, faceUndo, itmPlan, itmUndo, findEslifier, eslRun, eslJson, fresh,
    xfixPanel, xfixRun, xstate, XFIX, XFIX_NOTE, XFIX_WRITE_NOTE, xfixWrite, xfixUndo, xfixChanges, eslOpen, navPatchPanel, navPatchRun };
})(window.Concord);
