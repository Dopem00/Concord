// Take a mod out (lane takeout): what needs a mod and what it leaves in a save, before it is turned off.
// - `takeout MOD --json [--save FILE | --no-save]` is a read. It takes a minute or more on a big list, so it runs as a job;
//   the whole report is state\takeout\MOD.json, and the page draws that file.
// - Turning the mod off is the Mods on or off page's dialog (F.switch.turn), and its Undo is that page's too.
// - A save made without the mod gets the cleaned COPY of `saves clean` (a write: confirm dialog). The save stays as it is.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, $, $$ } = C.util;
  const SAVES = "state\\saves\\list.json";
  const NO_SAVE = "-";
  const ROWS = 12;
  const EMPTY = { mod: "", save: "", saves: null, savesError: "", unread: [], data: null, canClean: false, error: "", looking: "" };
  const S = Object.assign({ open: {} }, EMPTY);

  let age = 0;   // up by one when another list is picked: an answer from before it is dropped
  F.forgets.push(() => { age++; Object.assign(S, EMPTY, { open: {} }); });

  async function loadSaves(ctx, again) {
    const was = age;
    if (again) {
      const r = await ctx.adapter.call(["saves", "list"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
      if (was !== age) return;
      S.savesError = r.exit_code === 0 ? "" : F.firstLine(r) || "Concord could not list your saves.";
    }
    const d = await ctx.adapter.read(SAVES).catch(() => null);
    if (was !== age) return;
    S.saves = (d && d.saves) || [];
    S.unread = ((d && d.problems) || []).map((p) => (/^(.+?\.ess): /i.exec(p) || [, String(p)])[1]);
  }

  const args = () => ["takeout", S.mod, "--json"].concat(S.save === NO_SAVE ? ["--no-save"] : S.save ? ["--save", S.save] : []);

  async function look(ctx) {
    S.mod = S.mod.trim();
    if (!S.mod) { F.toast("&#x2716; Type the name of a mod first."); return; }
    const was = age, mod = S.mod;
    Object.assign(S, { data: null, error: "", looking: mod, open: {} });
    draw();
    const id = await F.runRead(ctx, `Take out: ${mod}`, args(), { id: "takeout", say: "nothing is changed. The answer opens here in a minute or two." });
    const j = id ? await F.ended(ctx, id) : null;
    if (was !== age) return;
    const said = j && j.state === "done" ? F.lastJson(j.stdout) : null;
    if (said) {
      const d = await ctx.adapter.read("state\\takeout\\" + String(said.file).split(/[\\/]/).pop()).catch(() => null);
      if (was !== age) return;
      S.data = d;
      S.canClean = !!said.can_clean;
    }
    S.looking = "";
    // no job at all: the window has said why itself
    if (!S.data && id) S.error = (j && j.error && j.error.first_line) || "Concord could not finish this look.";
    draw();
  }

  // a list with its first rows, and a button for the others
  function some(key, rows) {
    const max = S.open[key] ? rows.length : ROWS;
    return `<ul class="small">${rows.slice(0, max).map((x) => `<li>${x}</li>`).join("")}</ul>` +
      (rows.length > max ? `<button class="btn ghost" data-to="open" data-key="${key}">Show ${n(rows.length - max)} more</button>` : "");
  }
  // total = when a row stands for several things
  const part = (key, head, about, rows, total) => rows.length ? `<h3>${head} (${n(total || rows.length)})</h3>${about ? `<p class="small muted">${about}</p>` : ""}${some(key, rows)}` : "";
  const sum = (list) => list.reduce((k, x) => k + x.count, 0);
  const names = (count, list) => esc(list.join(", ")) + (count > list.length ? ", &hellip;" : "");
  const others = (list) => esc(list[0]) + (list.length > 1 ? ` and ${n(list.length - 1)} more` : "");

  function calls(x) {
    const l = [[x.running, "running"], [x.waiting, "waiting"], [x.paused, "paused"]].filter(([c]) => c > 0).map(([c, w]) => `${n(c)} ${w}`);
    return l.length ? ` ${badge("amber", "In the middle of a call")} ${l.join(", ")}` : "";
  }

  function madeHtml(s) {
    if (s.plugins.length) return `Made while ${esc(s.plugins.join(", "))} ${s.plugins.length > 1 ? "were" : "was"} on. If you load it without the mod, the game says that content is missing and asks you to go on.`;
    return s.made_without === "yes" ? "Made without this mod's plugins." : "The save does not tell if this mod was on.";
  }

  function saveHtml(s) {
    if (!s) return "";
    const head = `<h2>In the save: ${esc(s.file)}</h2>`;
    if (!s.opened) return `${head}<div class="panel" role="status">This save could not be read. See above what is missing.</div>`;
    const things = (l) => l.map((x) => `${esc(x.kind)} (${n(x.count)}): ${names(x.count, x.names)}`);
    const more = [];
    if (s.mentioned) more.push(`${plural(s.mentioned, "more record")} of the mod ${s.mentioned === 1 ? "is" : "are"} mentioned in the save.`);
    if (s.others_scripts.length) more.push(`Scripts of the game or of other mods sit on things of this mod: ${names(s.others_scripts.length, s.others_scripts.slice(0, 5).map((x) => `${x.name} (${x.count})`))}.`);
    if (s.storage_values) more.push(`${plural(s.storage_values, "stored value")} on things of this mod.`);
    for (const b of s.blocks) more.push(`The SKSE file beside the save has a block that looks like ${esc(b.file)}'s (${n(b.bytes)} bytes)${b.also_in.length ? `. ${others(b.also_in)} may own it too` : ""}.`);
    const nothing = s.complete ? "Nothing of this mod was found in it." : "Nothing of this mod was found in the part that could be read.";
    return `${head}<p class="small">${madeHtml(s)}</p>${s.found ? "" : `<div class="panel" role="status">${nothing}</div>`}` +
      part("scripts", "Its scripts", "", s.scripts.map((x) => `<b>${esc(x.name)}</b> on ${plural(x.used, "thing")}${calls(x)}`)) +
      part("listed", "Scripts the save only lists", "Nothing in the save uses them.", s.scripts_only_listed.map(esc)) +
      part("quests", "Its quests", "", s.quests.map((x) => names(x.count, x.names)), sum(s.quests)) +
      part("items", "Its items the save knows", "They may lie in your bags, in a chest or in a shop. Concord does not tell which.", things(s.items), sum(s.items)) +
      part("changed", "Other things the save keeps a change of", "", things(s.changed), sum(s.changed)) +
      part("more", "More", "", more);
  }

  function listSideHtml(d) {
    const files = (l) => l.map((x) => `<b>${esc(x.name)}</b>: ${plural(x.count, "file")} (for example ${esc(x.examples[0])})`);
    const kind = { "made by a tool": ". A tool made it: make it again after the change", patch: ". A patch" };
    const html = part("needs", "Plugins that need it", "The game does not start while one of these is on and the mod is off.",
        d.needs.map((x) => `<b>${esc(x.plugin)}</b> from ${esc(x.mod)}, needs ${esc(x.needs.join(", "))}${kind[x.kind] || ""}`)) +
      part("leans", "Mods that use its scripts or program files", "Some mods can do without. Concord cannot tell which.",
        d.leans.map((x) => `<b>${esc(x.mod)}</b>: ${esc(x.what)} (${names(x.count, x.examples)})`)) +
      part("patches", "Patches for it, going by their names", "", d.patches_by_name.map(esc)) +
      part("lines", "Lines in other mods' settings files that name it", `For SPID, KID, Base Object Swapper, FormList Manipulator and SkyPatcher.${d.lines_total > d.lines.length ? ` The first ${n(d.lines.length)} are listed.` : ""}`,
        d.lines.map((x) => `${esc(x.file)}, line ${n(x.line)} (${esc(x.mod)}): ${esc(x.names)}`), d.lines_total) +
      part("replaced", "Files that then come from another mod", "", files(d.replaced), sum(d.replaced)) +
      part("gone", "Files nobody else has", "", files(d.gone), sum(d.gone));
    return `<h2>In your list</h2>${html || `<div class="panel" role="status">Concord found no other mod that needs it, names it or has a file of the same name.${d.not_read.length ? " What it could not read is listed above." : ""}</div>`}`;
  }

  // the copy only helps once the save was made without the mod: ReSaver++ removes what has lost its mod
  function cleanHtml(d) {
    const s = d.save;
    if (!s || !s.opened || !s.found) return "";
    if (s.made_without === "yes" && d.enabled)
      return `<p class="small">This save was made without the mod's plugins, but the mod is on now. What is left can be removed from a copy once the mod is off: turn it off, then press Look again.</p>`;
    if (s.made_without !== "yes" && (s.made_without === "no" || d.enabled))
      return `<p class="small">What is left can be removed from a copy later. Turn the mod off, load your game, save under a new name, and look at that new save here.</p>`;
    const say = !S.canClean ? "This needs ReSaver++, which Concord did not find." : s.made_without === "yes" ? "Your own save is not touched." : "Only useful when this save was made after the mod was turned off.";
    return `<div class="row"><button class="btn" data-to="clean"${S.canClean ? "" : " disabled"}>Make a cleaned copy of this save&hellip;</button><span class="small muted">${say}</span></div>`;
  }

  const ANSWER = { nothing: ["green", "Nothing found"], leaves: ["amber", "Leaves things"], "do-not": ["red", "In use"] };

  function reportHtml() {
    if (S.looking) return `<div class="panel" role="status">Looking at ${esc(S.looking)}&hellip; This can take a minute or two on a big list. Nothing is changed.</div>`;
    if (S.error) return `<div class="err" role="alert"><h3>&#x2716; No answer</h3><p>${F.lineHtml(S.error)}</p></div>`;
    const d = S.data;
    if (!d) return "";
    const now = ((F.switch.S.data || {}).mods || []).find((x) => x.name === d.mod);
    const stale = now && now.on !== d.enabled;
    const [colour, word] = ANSWER[d.answer] || ["grey", "No answer"];
    const anyway = d.answer === "do-not";
    return `<div class="panel" role="status" data-answer="${esc(d.answer)}"><h2>${esc(d.mod)}</h2><p>${badge(colour, word)} <b>${esc(d.answer_line)}</b></p>
        ${d.blockers.length ? `<ul>${d.blockers.map((b) => `<li>${esc(b)}</li>`).join("")}</ul>` : ""}
        ${d.enabled ? "" : `<p class="small">The mod was off already at this look. This shows what is left of it.</p>`}
        ${stale ? `<p class="small">The mod was turned ${now.on ? "on" : "off"} since this look. Press Look again.</p>` : ""}
        ${d.enabled && !stale ? `<div class="row"><button class="btn${anyway ? " ghost" : ""}" data-to="off">Turn it off${anyway ? " anyway" : ""}&hellip;</button><span class="small muted">You see what changes first. You can undo it until Mod Organizer changes its lists.</span></div>` : ""}
        ${cleanHtml(d)}</div>
      ${part("unread", "Could not be read", "Something of the mod may be in here.", d.not_read.map(esc))}
      ${listSideHtml(d)}
      ${saveHtml(d.save)}
      ${part("unchecked", "What Concord did not check", "", d.not_checked.map(esc))}`;
  }

  function savesHtml() {
    const rows = S.saves || [];
    const o = (v, t) => `<option value="${esc(v)}"${S.save === v ? " selected" : ""}>${esc(t)}</option>`;
    const gone = S.save && S.save !== NO_SAVE && !rows.some((x) => x.file === S.save) ? o(S.save, S.save) : "";
    return o("", "Your newest save") + rows.map((x) => o(x.file, [x.character, x.location, x.file].filter(Boolean).join(", "))).join("") + gone + o(NO_SAVE, "No save, only the list");
  }

  const noteHtml = () => S.savesError ? `<div class="err" role="alert"><p class="small">${F.lineHtml(S.savesError)}</p></div>`
    : (S.unread || []).length ? `<p class="small" data-part="unread">Concord could not read ${plural(S.unread.length, "save")}: ${esc(S.unread.slice(0, 3).join(", "))}${S.unread.length > 3 ? ` and ${n(S.unread.length - 3)} more` : ""}.</p>` : "";
  const cmdHtml = () => cmd(`takeout "${S.mod || "NAME"}"${S.save === NO_SAVE ? " --no-save" : S.save ? ` --save "${S.save}"` : ""}`);

  function view() {
    return F.detail({ title: "Take a mod out",
      what: `<p>A look ahead: what in your list needs a mod, and what the mod leaves behind in a save.</p>`,
      why: `<p>A save remembers scripts, quests and items of the mods it was made with. Some mods leave nothing. Others leave a lot, or the game does not start without them.</p>`,
      todo: `<p>Type a mod's name, choose a save and press Look. Looking changes nothing. Then decide if you turn the mod off. Keep the save you have now, so you can go back.</p>`,
      body: `<div class="row"><label class="small" for="to-mod">Mod</label><input id="to-mod" type="text" data-names="mod" value="${esc(S.mod)}" placeholder="its name in MO2" autocomplete="off" spellcheck="false">
        <label class="small" for="to-save">Save</label><select id="to-save" data-part="to-saves">${savesHtml()}</select>
        <button class="btn ghost" data-to-saves>&#x21BB; Read my saves</button>
        <button class="btn primary" data-to-look${S.looking ? " disabled" : ""}>Look</button></div>
      <div data-part="to-note">${noteHtml()}</div>
      <div data-part="to-cmd">${cmdHtml()}</div>
      <div data-part="to-report" data-fs="mt-14px">${reportHtml()}</div>
      <div data-part="to-recent">${F.switch.recentHtml()}</div>` });
  }

  function draw() {
    for (const [name, html] of [["to-saves", savesHtml], ["to-note", noteHtml], ["to-cmd", cmdHtml], ["to-report", reportHtml], ["to-recent", F.switch.recentHtml]]) {
      const el = document.querySelector(`[data-part="${name}"]`);
      if (el) el.innerHTML = html();
    }
    const b = document.querySelector("[data-to-look]");
    if (b) b.disabled = !!S.looking;
  }

  async function clean(ctx) {
    const save = S.data.save.file.replace(/\.ess$/i, "");
    const ok = await ctx.openModal(`<h2 id="modal-title">Make a cleaned copy of ${esc(save)}?</h2>
      <p>ReSaver++ removes what old mods left behind from a <b>copy</b> of this save. That is every mod that is gone, not only ${esc(S.data.mod)}.</p>
      <ul><li>Your own save is not touched.</li>
        <li>The copy goes into Concord's notes folder for this list, not into your saves folder. To try it, put it into your saves folder under a new name, load it and look around before you keep playing on it.</li></ul>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" data-close>Cancel</button><button class="btn primary" data-close="ok">Make the copy</button></div>`);
    if (ok !== "ok") return;
    const title = `Cleaned copy of ${save}`;
    const j = await F.write(ctx, title, ["saves", "clean", save, "--yes"], { id: "saves-clean", label: "Making the cleaned copy (ReSaver++)" });
    await F.result(ctx, title, j, { next: "Put the copy into your saves folder under a new name, load it in the game and look around before you keep playing on it.",
      undo: "Nothing to undo: your save was not changed. Delete the copy from Concord's notes folder when you no longer need it." });
  }

  async function busy(b, work) {
    if (b.disabled) return;
    b.disabled = true;
    try { await work(); } finally { if (b.isConnected) b.disabled = false; }
  }

  async function act(ctx, b) {
    const what = b.dataset.to;
    if (what === "open") { S.open[b.dataset.key] = true; draw(); return; }
    if (what === "clean") { await clean(ctx); return; }
    if (what === "off") await F.switch.turn(ctx, "mod", S.data.mod, false, S.data.plugins.length > 0);
    else await F.fixit.undo(ctx, b.dataset.id, b.dataset.reason);
    await F.switch.load(ctx.adapter, true);
    draw();
  }

  F.pages.push({
    route: /^full\/takeout(\/|$)/, render: view,
    bind(root, ctx) {
      const mod = $("#to-mod", root), save = $("#to-save", root), again = $("[data-to-saves]", root);
      const typed = () => { const el = $('[data-part="to-cmd"]', root); if (el) el.innerHTML = cmdHtml(); };
      mod.addEventListener("input", () => { S.mod = mod.value; typed(); });
      mod.addEventListener("keydown", (e) => { if (e.key === "Enter" && !S.looking) look(ctx); });
      save.addEventListener("change", () => { S.save = save.value; typed(); });
      $("[data-to-look]", root).addEventListener("click", () => { if (!S.looking) look(ctx); });
      again.addEventListener("click", () => busy(again, async () => { await loadSaves(ctx, true); draw(); }));
      // both parts are drawn anew: one listener for each, not one per button. The undo buttons are the switch page's
      $$('[data-part="to-report"], [data-part="to-recent"]', root).forEach((el) => el.addEventListener("click", (e) => {
        const b = e.target.closest('[data-to], [data-sw="undo"]');
        if (b) busy(b, () => act(ctx, b));
      }));
      Promise.all([F.switch.load(ctx.adapter), S.saves ? null : loadSaves(ctx)]).then(draw);
    }
  });
  F.takeout = { S, view, look, loadSaves, reportHtml, savesHtml, act };
})(window.Concord);
