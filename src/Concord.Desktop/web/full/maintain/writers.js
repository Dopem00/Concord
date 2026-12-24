// Maintenance, two more parts, each a preview, the user's yes, then the write:
// - Recipes (when the concord.exe names recipes): the user picks a recipe file; `recipe plan --file F --json` builds each
//   line and shows the files' diff (a read: it writes only state\recipes\plan.*); on the user's yes `recipe apply --json`
//   writes exactly that preview into Concord's own mod folder (the CLI refuses when anything changed since). `recipe list
//   --json` lists the applies, each with Undo (`recipe undo ID` previews, `--apply` with a token).
// - Plugin update (when it names plugin-update): our copy of a plugin against the mod's update. `plugin update OURS NEW
//   [--old OLD] [--map CSV] --json` compares; `plugin write ... --json` previews the patch, `--yes` writes it as a new
//   plugin in its own new mod folder. `plugin changes --json` lists the writes, each with Undo (`plugin undo ID --dry-run`
//   previews, `plugin undo ID` with a token). Writing into our copy itself (--in-place) stays on the command line.
// The files come from the window's own file dialog (adapter.pickFile): the host runs no other file.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, day, $, $$ } = C.util;
  const can = (cap) => !F.shell || !F.shell.allowed || F.shell.allowed([cap]);
  const canR = () => can("recipes"), canP = () => can("plugin-update");
  const base = (p) => String(p || "").split(/[\\/]/).pop();
  const redraw = () => { if (F.ctx && F.ctx.rerender) F.ctx.rerender(); };
  const answer = (j) => F.lastJson(j && j.stdout) || {};
  const failure = (j, word) => F.toast(`&#x2716; ${F.lineHtml((j && j.error && j.error.first_line) || word)}`);

  // the picked files and the last comparison, kept with their adapter: another list starts empty
  let states = new WeakMap();
  F.forgets.push(() => { states = new WeakMap(); });
  const state = (a) => { if (!states.has(a)) states.set(a, { recipe: null, ours: "", files: {}, res: null }); return states.get(a); };

  async function pick(ctx, kind) {
    if (!ctx.adapter.pickFile) { F.toast("&#x2716; This window cannot pick a file here."); return null; }
    try { const r = await ctx.adapter.pickFile({ kind }); return (r && r.path) || null; }
    catch (e) { F.toast(`&#x2716; ${esc((e && e.message) || "That file cannot be used.")}`); return null; }
  }

  const historyLink = (id) => id ? `<a href="#history/entry/${encodeURIComponent(id)}" data-ledger-link="${esc(id)}">In History</a>` : "";
  const buttons = (ok, no) => `<div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${no || (ok ? "Cancel" : "Close")}</button>${ok ? `<button class="btn primary" data-close="ok">${ok}</button>` : ""}</div>`;
  const logtail = (lines, attr) => `<div class="logtail" ${attr} data-fs="max-height-220px-overflow-auto">${lines.map((l) => esc(l)).join("\n")}</div>`;

  // Undo, both parts: Concord's own preview (a read), then the same undo with the dialog's token, then the result
  async function undo(ctx, name, preview, args, step, again) {
    const r = await ctx.adapter.call(preview).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const said = String(r.stdout || "").split(/\r?\n/).filter((l) => l.trim() && !/^\s*run it:/.test(l)), ok = r.exit_code === 0;
    const yes = await ctx.openModal(`<h2 id="modal-title">Undo ${esc(name)}?</h2>
      ${ok ? `<ul class="small">${said.map((l) => `<li>${esc(l)}</li>`).join("")}</ul>` : `<div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(r) || "Concord cannot undo this.")}</p></div>`}
      <p class="small muted">MO2 and the game must be closed.</p>
      ${buttons(ok ? "Undo it" : "")}
      ${cmd(preview.join(" ") + (ok ? ` · then ${args.join(" ")}` : ""))}`);
    if (yes !== "ok" || !ok) return null;
    const j = await F.write(ctx, `Undo ${name}`, args, { id: step });
    redraw();
    await F.result(ctx, `Undo ${name}`, j, { next: `${F.MO2_SHOW}: it shows the mods as they are now.`, undo: again });
    return j;
  }

  // ---------- recipes ----------
  const ACTION = { add: ["green", "new file"], replace: ["amber", "changed"], remove: ["amber", "removed"], same: ["grey", "no change"], blocked: ["red", "left alone"] };

  async function recipeApplies(a) {
    if (!canR()) return null;
    const r = await a.call(["recipe", "list", "--json"]).catch(() => null);
    return ((r && r.exit_code === 0 && (F.lastJson(r.stdout) || {}).applies) || []).slice().reverse();
  }

  function recipePanel(a, applies) {
    if (!canR()) return "";
    const st = state(a), list = applies || [];
    const rows = list.slice(0, 8).map((x) => `<li><b>${esc(x.mod)}</b> <span class="muted">(${plural((x.files || []).length, "file")} in ${esc(x.folder)}; ${esc(x.outcome || "in place")}, ${esc(day(x.when))})</span>
      ${historyLink(x.ledger_id)}
      ${x.can_undo ? `<button class="btn ghost" data-recipe-undo="${esc(x.id)}" data-mod="${esc(x.mod)}">Undo&hellip;</button>` : ""}</li>`).join("");
    return `<div class="panel" data-part="recipes"><h3>Recipes</h3>
      <p class="small">A recipe says what you want in one short entry, for example "give this keyword to every bandit from level 10". Your AI app writes the recipe file; Concord turns it into lines for SPID (Spell Perk Item Distributor), KID (Keyword Item Distributor) and SkyPatcher, and checks each line against the version you have installed.</p>
      <p>${st.recipe ? `${badge("gold", "Picked")} <b>${esc(base(st.recipe))}</b>` : `${badge("grey", "No recipe file picked")} <span class="small">Ask your AI app for one, then pick it here.</span>`}</p>
      <div class="row" data-fs="mt-10px"><button class="btn" data-recipe="pick">Pick a recipe file&hellip;</button>
        ${st.recipe ? `<button class="btn ghost" data-recipe="plan">&#x21BB; Preview again</button>` : ""}</div>
      <p class="small">${badge("grey", "Preview first")} <b>Nothing is written until you say yes.</b> The lines go into Concord's own mod folder, never into another mod.</p>
      ${cmd("recipe plan --file FILE --json · recipe apply --json · recipe list --json")}
      ${list.length ? `<h4>Recipes written</h4><ul class="small" data-part="recipes-written">${rows}</ul>${list.length > 8 ? `<p class="small muted">${plural(list.length - 8, "earlier one", "earlier ones")}: concord recipe list names all of them.</p>` : ""}` : ""}</div>`;
  }

  async function recipePick(ctx) {
    if (!canR()) return null;
    const f = await pick(ctx, "recipe");
    if (!f) return null;
    state(ctx.adapter).recipe = f;
    redraw();
    return recipeWrite(ctx);
  }

  // the preview of the picked file, in plain words, then on the user's yes the apply of exactly that preview
  async function recipeWrite(ctx) {
    const file = state(ctx.adapter).recipe;
    if (!file || !canR()) return null;
    const id = await F.runRead(ctx, `Preview the recipes in ${base(file)}`, ["recipe", "plan", "--file", file, "--json"]);
    if (!id) return null;
    const pj = await F.ended(ctx, id);
    const p = answer(pj).plan; // exit 2: some recipes refused, the plan is there all the same
    if (!p) { failure(pj, "Concord could not make the preview."); return null; }
    const lines = p.lines || [], good = lines.filter((l) => !l.refused), bad = lines.filter((l) => l.refused);
    const files = p.files || [], folder = base(p.mod_dir), write = Number(p.to_write) || 0;
    const ok = await ctx.openModal(`<h2 id="modal-title">${write ? `Write the recipes for ${esc(p.mod)}?` : `Nothing to write for ${esc(p.mod)}`}</h2>
      ${write ? `<p>Concord changes <b>${plural(write, "file")}</b> in its own mod folder <b>${esc(folder)}</b>, exactly as shown here.</p>` : `<div class="panel" role="alert">${badge("amber", "Not written")} ${bad.length ? "No recipe left a change to write; the reasons are below." : "Every file is as the recipes want it already."}</div>`}
      ${good.length ? `<h4>${plural(good.length, "recipe")} understood</h4><ul class="small" data-recipe-lines>${good.slice(0, 12).map((l) => `<li>${esc(l.words || l.line || l.id)}${(l.needs || []).length ? ` <span class="muted">(needs ${[].concat(l.needs).map(esc).join(", ")})</span>` : ""}</li>`).join("")}${good.length > 12 ? `<li class="muted">${plural(good.length - 12, "more recipe")}</li>` : ""}</ul>` : ""}
      ${bad.length ? `<div class="err" role="alert" data-recipe-refused><p class="small"><b>${plural(bad.length, "recipe")} refused</b>${write ? "; the others are still written" : ""}:</p><ul class="small">${bad.slice(0, 12).map((l) => `<li><b>${esc(l.id)}</b>: ${esc(l.refused)}</li>`).join("")}${bad.length > 12 ? `<li>${plural(bad.length - 12, "more recipe")}</li>` : ""}</ul></div>` : ""}
      ${files.map((f) => { const [tone, word] = ACTION[f.action] || ["grey", f.action || ""]; return `<p class="small">${badge(tone, word)} <span class="mono">${esc(f.rel)}</span>${f.why ? `: ${esc(f.why)}` : ""}</p>${(f.diff || []).length ? logtail(f.diff, "data-recipe-diff") : ""}`; }).join("")}
      ${(p.notes || []).slice(0, 4).map((t) => `<p class="small muted">${esc(t)}</p>`).join("")}
      ${write ? `<ul><li>Your other mods are not changed.</li><li>Concord backs up what it replaces, reads each file back, writes the change down in History, and Undo takes it out again.</li>
        <li>If the recipe file or your list changed since this preview, Concord writes nothing and asks you to look again.</li></ul>
        <p class="small muted">MO2 and the game must be closed.</p>` : ""}
      ${buttons(write ? "Write the recipes" : "")}
      ${cmd("recipe plan --file FILE --json" + (write ? " · then recipe apply --json" : ""))}`);
    if (ok !== "ok" || !write) return null;
    const title = `Write the recipes for ${p.mod}`;
    const j = await F.write(ctx, title, ["recipe", "apply", "--json"], { id: "recipe-write", label: `Writing the recipes for ${p.mod}` });
    const s = answer(j).journal;
    redraw();
    await F.result(ctx, title, j, {
      lines: s ? (s.files || []).map((f) => `${f.action} ${f.rel}`).concat([`${plural((s.files || []).length, "file")} in the mod folder '${base(s.mod_dir)}', each read back and checked.`]) : undefined,
      ledger: s && s.ledger_id,
      next: p.mod_enabled ? "The lines apply at the next game start." : `${F.MO2_SHOW} and turn the mod ${esc(folder)} on: it is not on yet. The lines apply at the next game start.`,
      undo: "Recipes written, on this card: Undo." });
    return j;
  }

  const recipeUndo = (ctx, id, mod) => !canR() ? Promise.resolve(null)
    : undo(ctx, `the recipes for ${mod}`, ["recipe", "undo", id], ["recipe", "undo", id, "--apply"], "recipe-write", "To use the recipes again, preview the recipe file and write it again.");

  // ---------- plugin update ----------
  const FILES = [
    ["new", "plugin", "The update", "the new version of the plugin, from the mod's new download"],
    ["old", "plugin", "The old version", "the original your copy was made from; without it Concord cannot tell an update from your own edit, and writes nothing"],
    ["map", "map", "The FormID map", "only when your copy was compacted or renumbered: the .csv that names each old and new id"]];
  const STATUS = [["stale", "amber", "out of date in your copy"], ["missing", "amber", "new in the update"], ["conflict", "red", "changed by both of you"], ["cut", "grey", "left out of your copy, changed since"],
    ["removed", "grey", "removed by the author"], ["differs", "amber", "different"], ["absent", "amber", "not in your copy"]];
  const word = (s) => (STATUS.find(([k]) => k === s) || [s, "grey", s]);

  async function pluginChanges(a) {
    if (!canP()) return null;
    const r = await a.call(["plugin", "changes", "--json"]).catch(() => null);
    if (!r || r.exit_code !== 0) return [];
    try { const l = JSON.parse(r.stdout); return Array.isArray(l) ? l : []; } catch { return []; }
  }

  const updateArgs = (st, sub) => ["plugin", sub, st.ours, st.files.new].concat(st.files.old ? ["--old", st.files.old] : [], st.files.map ? ["--map", st.files.map] : []);

  function comparison(r) {
    if (!r) return "";
    const c = r.counts || {}, rows = r.rows || [];
    const chips = STATUS.filter(([k]) => Number(c[k]) > 0).map(([k, tone, w]) => badge(tone, `${n(c[k])} ${w}`)).join(" ");
    return `<div data-part="plugin-compare"><p>${chips || badge("green", "Your copy is up to date")}</p>
      <p class="small muted">${plural(Number(c.current) || 0, "record")} the same${r.old ? `, ${n(Number(c.ourEdits) || 0)} with your own edits only (kept)` : ". Pick the old version to tell updates from your own edits"}.</p>
      ${rows.length ? `<ul class="small" data-plugin-rows>${rows.slice(0, 10).map((x) => { const f = (x.take || []).length ? x.take : x.fields || []; return `<li>${badge(word(x.status)[1], word(x.status)[2])} ${esc(x.editor_id || x.upstream)} <span class="muted">(${esc(x.sig)} ${esc(x.ours || x.upstream)}${f.length ? `: ${f.slice(0, 6).map(esc).join(", ")}` : ""})</span></li>`; }).join("")}${rows.length > 10 ? `<li class="muted">${plural(rows.length - 10, "more record")}</li>` : ""}</ul>` : ""}
      ${(r.notes || []).slice(0, 4).map((t) => `<p class="small muted">${esc(t)}</p>`).join("")}</div>`;
  }

  function pluginPanel(a, changes) {
    if (!canP()) return "";
    const st = state(a), list = changes || [], ready = !!(st.ours && st.files.new);
    const files = FILES.map(([key, , name, what]) => `<div class="row"><button class="btn ghost" data-plugin-pick="${key}">${name}&hellip;</button>
      <span class="small">${st.files[key] ? `<b>${esc(base(st.files[key]))}</b> <button class="btn ghost" data-plugin-clear="${key}" aria-label="Forget ${esc(name)}">&#x2715;</button>` : `<span class="muted">${esc(what)}</span>`}</span></div>`).join("");
    const rows = list.slice(0, 8).map((x) => `<li><b>${esc(x.plugin)}</b> <span class="muted">(${n(Number(x.updated) || 0)} updated, ${n(Number(x.added) || 0)} added; ${x.mode === "patch" ? esc(base(x.written)) : "in your copy itself"}; ${esc(x.outcome || "in place")}, ${esc(day(x.when))})</span>
      ${historyLink(x.ledger_id)}
      ${x.outcome ? "" : `<button class="btn ghost" data-plugin-undo="${esc(x.id)}" data-plugin="${esc(x.plugin)}">Undo&hellip;</button>`}</li>`).join("");
    return `<div class="panel" data-part="plugin-update"><h3>Plugin update</h3>
      <p class="small">When a mod updates and you keep your own compacted or edited copy of its plugin, your copy stays as it was. Concord compares the two record by record and can write what changed into a new patch plugin. Your own edits stay.</p>
      <div class="row"><label class="small" for="pu-ours">Your copy</label><input id="pu-ours" type="text" data-names="plugin" autocomplete="off" placeholder="for example: Snowy Paths.esp" data-fs="width-220px" value="${esc(st.ours)}"></div>
      ${files}
      <div class="row" data-fs="mt-10px"><button class="btn" data-plugin-act="compare">Compare</button>
        ${ready && st.files.old ? `<button class="btn primary" data-plugin-act="write">Write the patch&hellip;</button>` : ""}</div>
      ${comparison(st.res)}
      <p class="small">${badge("grey", "Preview first")} <b>Nothing is written until you say yes.</b> The patch is a new plugin in its own new mod folder; your copy is not changed.</p>
      ${cmd("plugin update OURS NEW --old OLD --map CSV --json · plugin write … --json, then --yes · plugin changes --json")}
      ${list.length ? `<h4>Plugin updates written</h4><ul class="small" data-part="plugin-written">${rows}</ul>${list.length > 8 ? `<p class="small muted">${plural(list.length - 8, "earlier one", "earlier ones")}: concord plugin changes names all of them.</p>` : ""}` : ""}</div>`;
  }

  // a new name or file makes the shown comparison another question's answer
  const setOurs = (st, v) => { const t = String(v || "").trim(); if (t !== st.ours) { st.ours = t; st.res = null; } };

  async function pluginPick(ctx, key) {
    const f = FILES.find(([k]) => k === key);
    if (!f || !canP()) return null;
    const path = await pick(ctx, f[1]);
    if (!path) return null;
    const st = state(ctx.adapter);
    st.files[key] = path;
    st.res = null;
    if (key === "new" && !st.ours) st.ours = base(path); // our copy mostly keeps the plugin's name
    redraw();
    return path;
  }

  const missing = (st, old) => !st.ours ? "Name your copy of the plugin first." : !st.files.new ? "Pick the update's plugin file first." : old && !st.files.old ? "Pick the old version first: without it Concord cannot tell an update from your own edit." : null;

  async function pluginCompare(ctx) {
    if (!canP()) return null;
    const st = state(ctx.adapter), lack = missing(st, false);
    if (lack) { F.toast(`&#x2716; ${lack}`); return null; }
    const id = await F.runRead(ctx, `Compare ${st.ours} with its update`, updateArgs(st, "update").concat(["--json"]));
    if (!id) return null;
    const j = await F.ended(ctx, id), r = answer(j);
    if (!r.counts) { failure(j, "Concord could not compare them."); return null; }
    st.res = r;
    redraw();
    return r;
  }

  async function pluginWrite(ctx) {
    if (!canP()) return null;
    const st = state(ctx.adapter), lack = missing(st, true);
    if (lack) { F.toast(`&#x2716; ${lack}`); return null; }
    // the files of this preview: a pick made while the dialog is open must not change what the yes writes
    const ours = st.ours, args = updateArgs(st, "write");
    const id = await F.runRead(ctx, `Preview the patch for ${ours}`, args.concat(["--json"]));
    if (!id) return null;
    const pj = await F.ended(ctx, id), r = answer(pj), p = r.write;
    if (!p) { failure(pj, "Concord could not make the preview."); return null; }
    const w = p.writes || [], bad = p.refused || [], ups = w.filter((x) => x.status === "stale").length;
    const diff = w.slice(0, 40).flatMap((x) => [`${x.status === "missing" ? "ADD" : "UPDATE"} ${x.sig} ${x.form_id} ${x.editor_id || ""}`.trimEnd()].concat((x.lines || []).map((l) => "  " + l)));
    const ok = await ctx.openModal(`<h2 id="modal-title">${w.length ? `Write the update patch for ${esc(ours)}?` : `No patch to write for ${esc(ours)}`}</h2>
      ${w.length ? `<p>Concord writes <b>one new patch plugin</b>, <b>${esc(p.output)}</b>, into a new mod folder in MO2's mods: ${plural(ups, "record")} updated, ${plural(w.length - ups, "record")} added.</p>
        ${logtail(diff, "data-plugin-preview")}${w.length > 40 ? `<p class="small muted">${plural(w.length - 40, "more record")}, in state\\plugin-update.md.</p>` : ""}`
        : `<div class="panel" role="alert">${badge("amber", "Not written")} The update holds nothing Concord can write into a patch.</div>`}
      ${bad.length ? `<div class="err" role="alert" data-plugin-refused><p class="small"><b>${plural(bad.length, "record")} left out</b>; look at ${bad.length === 1 ? "it" : "them"} yourself:</p><ul class="small">${bad.slice(0, 8).map((x) => `<li>${esc(x.editor_id || x.upstream)} (${esc(x.sig)}): ${esc(x.why)}</li>`).join("")}${bad.length > 8 ? `<li>${plural(bad.length - 8, "more record")}</li>` : ""}</ul></div>` : ""}
      ${(p.notes || []).slice(0, 4).map((t) => `<p class="small muted">${esc(t)}</p>`).join("")}
      ${w.length ? `${(p.masters || []).length ? `<p class="small muted">It needs ${plural(p.masters.length, "master")}: ${p.masters.map(esc).join(", ")}.</p>` : ""}
        <ul><li>Your copy is not changed, and your own edits stay.</li><li>The new mod is not turned on: turn it on in MO2 and keep the patch right after ${esc(ours)}.</li>
          <li>Concord reads the patch back from disk, writes the change down in History, and Undo moves the folder into Concord's backups.</li></ul>
        <p class="small muted">MO2 and the game must be closed.</p>` : ""}
      ${buttons(w.length ? "Write the patch" : "")}
      ${cmd("plugin write OURS NEW --old OLD --map CSV --json" + (w.length ? " · then --yes" : ""))}`);
    if (ok !== "ok" || !w.length) return null;
    const title = `Write the update patch for ${ours}`;
    const j = await F.write(ctx, title, args.concat(["--yes", "--json"]), { id: "plugin-write", label: `Writing ${p.output}` });
    const s = answer(j), done = !!s.written;
    redraw();
    await F.result(ctx, title, j, {
      lines: done ? [`${base(s.written)} in the new mod folder '${base(s.mod_dir)}': ${plural(Number(s.updated) || 0, "record")} updated, ${plural(Number(s.added) || 0, "record")} added.`].concat((s.read_back || []).slice(0, 8).map((l) => "read back: " + l)) : undefined,
      ledger: done && s.ledger_id || undefined,
      next: `${F.MO2_SHOW}, turn the new mod on, and keep the patch right after ${esc(ours)}.`,
      undo: "Plugin updates written, on this card: Undo moves its folder into Concord's backups." });
    return j;
  }

  const pluginUndo = (ctx, id, plugin) => !canP() ? Promise.resolve(null)
    : undo(ctx, `the update of ${plugin}`, ["plugin", "undo", id, "--dry-run"], ["plugin", "undo", id], "plugin-write", "To use the update again, compare and write it again here.");

  // ---------- into the Maintenance page ----------
  const load = (a) => Promise.all([recipeApplies(a), pluginChanges(a)]);
  const panels = (a, got) => recipePanel(a, got[0]) + pluginPanel(a, got[1]);

  function bind(root, ctx, busy) {
    const st = state(ctx.adapter);
    const on = (sel, fn) => $$(sel, root).forEach((b) => b.addEventListener("click", () => busy(() => fn(b))(b)));
    on('[data-recipe="pick"]', () => recipePick(ctx));
    on('[data-recipe="plan"]', () => recipeWrite(ctx));
    on("[data-recipe-undo]", (b) => recipeUndo(ctx, b.dataset.recipeUndo, b.dataset.mod));
    const ours = $("#pu-ours", root);
    if (ours) ours.addEventListener("input", () => setOurs(st, ours.value));
    on("[data-plugin-pick]", (b) => pluginPick(ctx, b.dataset.pluginPick));
    on("[data-plugin-clear]", async (b) => { delete st.files[b.dataset.pluginClear]; st.res = null; redraw(); });
    on('[data-plugin-act="compare"]', () => pluginCompare(ctx));
    on('[data-plugin-act="write"]', () => pluginWrite(ctx));
    on("[data-plugin-undo]", (b) => pluginUndo(ctx, b.dataset.pluginUndo, b.dataset.plugin));
  }

  F.writers = { load, panels, bind, state, setOurs, recipePick, recipeWrite, recipeUndo, pluginPick, pluginCompare, pluginWrite, pluginUndo };
})(window.Concord);
