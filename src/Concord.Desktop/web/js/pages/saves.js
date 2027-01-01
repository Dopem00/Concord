// Saves card: the newest save's report state\saves\<save>.json (concord saves), the co-save check state\cosave.json,
// and the save list (M7 state\saves\list.json; until then the window lists state\saves\*.json itself). The cleaned copy
// runs `saves clean SAVE --yes` only with the confirm dialog's token; it is off while ReSaver++ is not found.
(function (C) {
  const { esc, badge, n, day, when, plural, ext, cmd, stamp, joinPath } = C.util;
  const ui = C.ui, K = C.cards;
  const DIR = "state\\saves";
  const RESAVER = "https://www.nexusmods.com/skyrimspecialedition/mods/196293";
  const VERDICT = { "WILL CRASH": ["red", "Will not load", "needs"], RISKY: ["amber", "Close to a limit", "look"], OK: ["green", "OK", "ok"] };

  async function saveList(ctx) {
    const l = await ctx.a.read(DIR + "\\list.json");
    // Concord's rows name the save file (file: "Save 212 - ....ess") and its report (the .md beside the .json the card reads)
    // unread: a newer save that Concord could not read, so the first of the list is not the newest
    if (l) return Object.assign((l.saves || []).map((x) => {
      // the game wrote this save again after its report (an autosave keeps its name): the old verdict is not about this file
      if (x.report_current === false && x.verdict) x = Object.assign({}, x, { verdict: null, verdict_line: "", report: null, stale: true });
      const save = x.save || String(x.file || "").replace(/\.ess$/i, "");
      return Object.assign({}, x, { save, report: x.report || x.verdict ? `${DIR}\\${save}.json` : x.report });
    }), { unread: l.newest_unread || "" });
    const files = (await ctx.a.list(DIR)).filter((f) => /\.json$/i.test(f.name) && !/\.resaver\.json$/i.test(f.name) && f.name !== "list.json");
    const out = [];
    for (const f of files) {
      const r = await ctx.a.read(DIR + "\\" + f.name);
      if (r) out.push({ save: String(r.save || "").replace(/\.ess$/i, ""), written: r.written, verdict: r.verdict, report: DIR + "\\" + f.name });
    }
    return out;
  }

  async function load(ctx) {
    let saves;
    try { saves = await saveList(ctx); } catch (e) { return K.errorModel(Object.assign({ code: "io" }, e), DIR + "\\list.json"); }
    const resaver = K.has(ctx, "resaver") || !!(ctx.settings && ctx.settings.resaver);
    if (!saves.length) {
      // looked and found none is not "not checked yet": the last check of the saves keeps where it looked
      const looked = (await ctx.a.jobs()).filter((j) => j.state !== "running" && !j.elsewhere).flatMap((j) => (j.steps || []).filter((s) => s.id === "saves" && (s.state === "done" || s.state === "failed")).map((s) => ({ s, at: +new Date(j.ended || j.started || 0) })))
        .sort((p, q) => q.at - p.at)[0];
      const none = looked && looked.s.note === "No saves yet" ? { where: looked.s.where || "" } : null;
      return { state: "empty", level: "empty", resaver, none };
    }
    saves.sort((p, q) => String(q.written).localeCompare(String(p.written)));
    const newest = saves[0];
    const r = newest.stale ? { data: null } : await K.readOr(ctx, newest.report || `${DIR}\\${newest.save}.json`);
    if (r.error) return K.errorModel(r.error, newest.report);
    const s = r.data || { save: newest.save, written: newest.written, verdict: newest.verdict, verdict_line: "", fixes: [] };
    // Concord's report names the save with its .ess (the cleaned copy, the report file and the command take it without)
    s.save = String(s.save || newest.save).replace(/\.ess$/i, "");
    const co = await K.readOr(ctx, "state\\cosave.json");
    const v = verdictOf(s);
    return { state: "ok", level: saves.unread ? "look" : v[2], unread: saves.unread || "", s, saves, others: saves.slice(1), cosave: co.data || null, resaver };
  }

  const UNREAD = "Try it in the game. If it does not load, load the one before it.";
  const verdictOf = (s) => VERDICT[s.verdict] || ["grey", s.verdict || "Not checked yet", "ref"];

  // Concord's fix lines read "what - Fix name (url)"
  const parseFix = (line) => { const m = String(line).match(/^(.*?) - (.+?) \((https?:[^)]+)\)\s*$/); return m ? { why: m[1], name: m[2], url: m[3] } : { why: line, name: "", url: "" }; };
  const longest = (s) => [...(s.long_strings || []), ...(s.near_strings || [])].sort((p, q) => q.bytes - p.bytes)[0];
  const top = (list) => (list || []).slice().sort((p, q) => q.count - p.count)[0];
  const shortName = (save) => String(save).split(" - ")[0];
  // for text that leaves this PC: the game puts the character's name and place into the save's name, plain or as code
  // ("Save81_0A1B2C3D_0_41656C61_...")
  const publicName = (save) => shortName(save).split("_")[0];
  const clip = (t, k) => t.length > k ? t.slice(0, k - 1) + "…" : t;
  // Concord's verdict line in words: "OK: no string at or near the 4096 limit [387 active / 193 suspended stacks, ...]"
  // -> the sentence for the person, the bracket for Technical detail (test_noai finding 16). What "the 4096 limit" is, a
  // player cannot know: the good line says what it means instead
  const plainLine = (v) => { const t = String(v || "").replace(/\s*\[[^\]]*\]\s*$/, "").replace(/^(OK|RISKY|WILL CRASH):\s*/i, "").replace(/^no string at or near the 4096 limit/i, "Nothing in it is near the size that stops a save from loading").replace(/\b4096\b/g, "4,096-byte"); return t ? t[0].toUpperCase() + t.slice(1) + (/[.!?]$/.test(t) ? "" : ".") : ""; };
  const techLine = (v) => { const m = String(v || "").match(/\[([^\]]*)\]\s*$/); return m ? m[1] : ""; };
  // a script the save keeps without a name ("<no data>", "<empty>"): said so, never the placeholder itself
  const scriptName = (x) => /^<.*>$/.test(String(x || "").trim()) || !x ? "scripts the save keeps no name for" : `<span class="mono">${esc(x)}</span>`;

  function tile(m) {
    const base = { id: "saves", icon: "&#x1F4BE;", title: "Saves", href: "#card/saves", level: m.level, cmd: "saves" };
    if (m.state === "error") return Object.assign(base, { big: "Concord's save notes could not be read.", small: "Open the card for what happened and Try again." });
    if (m.none) return Object.assign(base, { badgeText: "No save yet", big: "No save found yet.", small: "Play and save once, then check again. Are your saves somewhere else? Open this card." });
    if (m.state === "empty") return Object.assign(base, { big: "No save read yet.", small: "Check now reads this profile's newest save, on a copy. A profile without a save has nothing to read: play, save once, then check again." });
    const s = m.s, v = verdictOf(s);
    const l = longest(s);
    const fix = (s.fixes || []).map(parseFix).find((f) => f.name);
    if (m.unread) return Object.assign(base, { badgeText: "Could not read", big: "Your newest save could not be read.", small: esc(UNREAD), foot: esc(clip(shortName(m.unread.replace(/\.ess$/i, "")), 40)) });
    return Object.assign(base, {
      badgeText: v[1],
      big: s.verdict === "OK" ? "Your newest save looks fine." : s.verdict === "RISKY" ? "Your newest save is close to a limit." : s.verdict === "WILL CRASH" ? "Your newest save will not load as it is." : "Your newest save is not checked yet.",
      small: !s.verdict ? "Press Check again: Concord reads it, on a copy." : l && s.verdict !== "OK" ? `One script string is ${n(l.bytes)} of 4,096 bytes.${l.bytes < 4096 ? " One more step and that save will not load." : ""}` : esc(plainLine(s.verdict_line)),
      fix: fix ? `<b>${esc(fix.name)}</b> is made for this.` : "", fixLabel: "Known fix",
      // a save name without " - " (Save81_0A1B...) can be very long: the tile shows its start, the card the whole name
      foot: `${esc(clip(shortName(s.save), 40))}, ${when(s.written, C.app.now())}`
    });
  }

  function page(m, ctx) {
    const frame = (body, wwd) => ui.detailFrame(Object.assign({ title: "Saves", plan: "saves", report: m.s ? `state\\saves\\${m.s.save}.md` : null, cmd: "saves", body }, wwd || {}));
    if (m.state === "error") return frame(ui.errorPanel(C.errors.explain(m.error), { card: "saves" }));
    if (m.none) return frame(ui.emptyState({ title: "No save found yet", body: `Concord looked and found no save in ${m.none.where ? `<span class="mono">${esc(m.none.where)}</span>` : "this profile's saves folder"}. Play and save once, then check again. Are your saves somewhere else? <a href="#settings" data-part="logs-setting">Set the game logs folder in Settings</a> (Concord looks for the saves in the same My Games folder).`, action: { label: "Check again", action: "check", card: "saves" }, cmd: "saves" }));
    if (m.state === "empty") return frame(ui.emptyState({ title: "Not checked yet", body: "Concord has not read a save of this profile yet. Check now reads the newest one, on a copy, and looks for what stops a save from loading: script text that is too long, stuck scripts, mod data that keeps growing. Your saves are never changed. If this profile has no save, there is nothing to read: play, save once, then check again.", action: { label: "Check now", action: "check", card: "saves" }, cmd: "saves" }));
    const s = m.s, v = verdictOf(s);
    const l = longest(s), susp = top(s.suspended_by_script), act = top(s.active_by_script);
    const fixes = (s.fixes || []).map(parseFix);
    const storageMb = s.storage && s.storage.total_bytes != null ? Math.round(s.storage.total_bytes / 1048576) : null;
    const co = m.cosave;
    const WWD = {
      what: "<p>Your newest saves, read on a copy: long script strings, stuck scripts, StorageUtil growth, and plugins the save needs that your profile lacks.</p>",
      why: "<p>A save can grow until the game cannot load it. Most of these problems only show up when the load fails.</p>",
      todo: "<p>Install the known fix if one is named. A cleaned copy can help with stuck scripts. Your original save is never changed.</p>"
    };
    const cleanBtn = m.resaver
      ? `<button class="btn" data-action="clean" data-save="${esc(s.save)}">Make a cleaned copy&hellip;</button>`
      : `<button class="btn" disabled aria-disabled="true" aria-describedby="rsnote">Make a cleaned copy&hellip;</button>`;
    const tech = techLine(s.verdict_line);
    const body = `${m.unread ? `<div class="panel" data-part="unread-save"><p>${badge("amber", "Could not read")} Your newest save, <b>${esc(m.unread)}</b>, could not be read. ${esc(UNREAD)} Below is the save before it.</p></div>` : ""}<div class="grid2"><div class="panel"><h2>${esc(s.save)}</h2><p>${badge(v[0], v[1])} ${esc(plainLine(s.verdict_line))}</p>
        ${tech ? `<details class="small" data-part="save-tech"><summary class="muted pointer">Technical detail</summary><div class="logtail mt6 b-wrap">${esc(tech)}</div></details>` : ""}
        <dl class="kv"><dt>Written</dt><dd>${day(s.written)}</dd>${s.file_bytes ? `<dt>Size</dt><dd>${(s.file_bytes / 1048576).toFixed(1)} MB</dd>` : ""}
        ${l ? `<dt>Longest string</dt><dd>${n(l.bytes)} of 4,096 bytes${(l.held_by || []).length ? ` (${l.held_by.map(esc).join(", ")})` : ""}</dd>` : ""}
        ${susp ? `<dt>Waiting scripts</dt><dd>${n(susp.count)}, most in ${scriptName(susp.name)}</dd>` : ""}
        ${act ? `<dt>Running scripts</dt><dd>${n(act.count)}, most in ${scriptName(act.name)}</dd>` : ""}
        ${storageMb != null ? `<dt>StorageUtil data</dt><dd>${storageMb} MB</dd>` : ""}
        ${co && co.not_active_now && co.not_active_now.length ? `<dt>Not in your profile now</dt><dd>${co.not_active_now.map(esc).join(", ")}</dd>` : ""}
        ${co && co.new_since_save && co.new_since_save.length ? `<dt>New since this save</dt><dd>${co.new_since_save.map(esc).join(", ")}</dd>` : ""}</dl></div>
        <div class="panel${fixes.some((f) => f.name) ? " fixfirst" : ""}">${fixes.length ? `<h2>&#x2605; Known fix</h2>${fixes.map((f) => `<p>${f.name ? `<b>${esc(f.name)}</b>: ` : ""}${esc(f.why)}.</p>${f.url ? `<p>${ext(f.url, "Nexus page")}</p>` : ""}`).join("")}` : !s.verdict ? `<h2>Not checked yet</h2><p class="muted small">Concord has not read this save since the game wrote it. Press Check again.</p>` : `<h2>No known fix needed</h2><p class="muted small">Nothing in this save is near a limit Concord knows a fix for.</p>`}
        <h3 class="mt16">A cleaned copy</h3><p class="small muted">ReSaver++ removes stuck script data from a <b>copy</b> of this save. Load the copy and check it. Your original stays as it is.</p>
        ${cleanBtn}${cmd(`saves clean "${shortName(s.save)}"  (asks first)`)}
        ${m.resaver ? `<p class="small mt8">${badge("green", "ReSaver++ found")} The copy goes into Concord's notes folder, never into your saves folder.</p>`
          : `<p class="small mt8" id="rsnote">${badge("amber", "ReSaver++ not found")} This needs ReSaver++ (free, ${ext(RESAVER, "Nexus page")}). Press <a href="#settings">Set file&hellip; in Settings</a> and pick resaverpp-cli.exe, then this button works.</p>`}</div></div>
      ${m.others.length ? `<div class="panel"><h3>Older saves</h3><table><tbody>${m.others.map((o) => { const ov = VERDICT[o.verdict] || ["grey", o.verdict || "Not read yet"]; return `<tr><td class="path">${esc(o.save)}</td><td class="small muted">${day(o.written)}</td><td>${badge(ov[0], ov[1])}</td><td><button class="btn ghost" data-action="check-save" data-save="${esc(o.save)}">Check</button></td></tr>`; }).join("")}</tbody></table></div>` : ""}`;
    return frame(body, WWD);
  }

  function text(m) {
    if (m.state !== "ok") return "Saves: not checked yet.";
    const s = m.s;
    return [`Newest save: ${publicName(s.save)} (${day(s.written)}): ${s.verdict ? `${s.verdict} - ${plainLine(s.verdict_line)}` : "not checked yet"}`, ...(s.fixes || []).map((f) => `Known fix: ${f}`)].join("\n");
  }

  const plan = () => ({ title: "Saves", steps: [
    { id: "saves-list", label: "Your saves, newest first", args: ["saves", "list"] },
    { id: "saves", label: "Newest save", args: ["saves"] },
    { id: "cosave", label: "Its co-save against your profile", args: ["cosave"] }] });

  // ---- the cleaned copy: confirm dialog, the run, the result (DESIGN 4.3) ----
  function cleanPlan(save) {
    return { title: `Cleaned copy of ${shortName(save)}`, steps: [
      { id: "saves-clean", label: "Making the cleaned copy (ReSaver++)", args: ["saves", "clean", save, "--yes"] },
      // until M19 (saves clean writes its own ledger entry) the window writes it, so History shows the change
      { id: "ledger", label: "Writing it into History", args: ["ledger", "record", "--kind", "save-clean", "--what", `cleaned copy of ${save}`, "--why", "made in Concord Desktop"] }] };
  }

  function confirmClean(save, ctx) {
    const root = (ctx.info && ctx.info.workspace && ctx.info.workspace.root) || "<Concord's notes folder>";
    const st = stamp(C.app.now());
    const s = ctx.model && ctx.model.s;
    const susp = s && top(s.suspended_by_script);
    ui.openModal(`<h2 id="modal-title">Make a cleaned copy of ${esc(shortName(save))}?</h2>
      <p>ReSaver++ will remove stuck script data from a <b>copy</b>:</p>
      <ul><li>Your original <b>${esc(shortName(save))}</b> in the game's saves folder is not touched. Concord checks its fingerprint before and after.</li>
        <li>The cleaned copy goes into Concord's notes folder for this list, not into your saves folder:
          <div class="pathbox" data-part="clean-path">${esc(joinPath(root, "staging", "saves-clean", `${String(save).split("_")[0] || save}-${st}`, `Cleaned_${save}.ess`))}</div>
          <span class="small muted">The folder name ends in the date and time it is made. With its .skse co-save, a report before and after, and ReSaver++'s log.</span></li>
        ${susp ? `<li>${n(susp.count)} waiting scripts${/^<.*>$/.test(String(susp.name || "").trim()) ? "" : ` of ${esc(susp.name)}`} are removed from the copy.</li>` : ""}</ul>
      <p class="small"><b>To try it:</b> copy <i>Cleaned_&hellip;.ess</i> and its .skse into your saves folder under a new name, load it, and play a few minutes. <b>To undo:</b> delete the copy. Nothing else changed.</p>
      <div class="row end"><button class="btn ghost" data-safe data-action="close-modal">Cancel</button><button class="btn primary" data-action="clean-go" data-save="${esc(save)}">Make the copy</button></div>
      ${cmd(`saves clean "${save}" --yes`)}`);
  }

  // the dialog after the click: progress, then what Concord printed ("cleaned copy: <path>", before / after)
  function cleanResult(job, ctx) {
    const root = (ctx.info && ctx.info.workspace && ctx.info.workspace.root) || "";
    const out = job.stdout || [];
    const pathLine = out.find((l) => /^cleaned copy:/.test(l));
    const path = pathLine ? pathLine.replace(/^cleaned copy:\s*/, "") : null;
    const before = (out.find((l) => /^\s*before:/.test(l)) || "").trim();
    const after = (out.find((l) => /^\s*after:/.test(l)) || "").trim();
    const folder = path ? path.slice(0, path.lastIndexOf("\\")) : null;
    const rel = folder && root && folder.toLowerCase().startsWith(root.toLowerCase() + "\\") ? folder.slice(root.length + 1) : null;
    if (job.state === "running") return `<h2 id="modal-title">Making the cleaned copy&hellip;</h2>${ui.progressRows(job)}<p class="small muted">Your original save is not touched.</p>`;
    if (job.state !== "done" || !path) {
      const step = job.steps.find((x) => x.state === "failed") || job.steps[0];
      return `<h2 id="modal-title">No cleaned copy was made</h2>${ui.errorPanel(C.errors.explain(Object.assign({ state: job.state, step: (step.args || []).join(" ") }, job.error || { exit_code: job.exit_code })), { card: "saves" })}
        <div class="row end"><button class="btn" data-safe data-action="close-modal">Close</button></div>`;
    }
    return `<h2 id="modal-title">The cleaned copy is ready</h2>
      <div class="pathbox" data-part="clean-result">${esc(path)}</div>
      <ul class="checks"><li>${badge("grey", "Before")} ${esc(before.replace(/^before:\s*/, ""))}</li><li>${badge("green", "After")} ${esc(after.replace(/^after:\s*/, ""))}</li>
        <li>${badge("green", "OK")} Your original save was not changed (fingerprint checked).</li></ul>
      <p class="small"><b>To try it:</b> copy <i>${esc(path.slice(path.lastIndexOf("\\") + 1))}</i> and its .skse into your saves folder under a new name, load it, and play a few minutes. <b>To undo:</b> delete the copy. Nothing else changed.</p>
      <div class="row end">${rel ? `<button class="btn" data-action="open-folder" data-path="${esc(rel)}">&#x1F4C2; Open folder</button>` : ""}<button class="btn primary" data-safe data-action="close-modal">Done</button></div>`;
  }

  K.register({ id: "saves", title: "Saves", icon: "&#x1F4BE;", order: 3, load, tile, page, text, plan, cleanPlan, confirmClean, cleanResult, shortName });
})(window.Concord);
