// All settings (0.2.2, lane w023-settings): every setting of every mod on one searchable page. Reads
// state\settings-page.json (`concord settings page`: rows as arrays, repeated texts in tables), state\settings-updates.json
// (what an update took away or renamed) and state\settings-compare.json (`concord settings compare --file`). Which settings
// can be changed here is Concord's verdict, never the page's; a change is previewed, goes into Concord's own mod and has an undo.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural } = C.util;
  const TITLE = "All settings", PAGE = "state\\settings-page.json", UPDATES = "state\\settings-updates.json", COMPARE = "state\\settings-compare.json";
  // the list first: a mod's update brings new files, and the sheets read what the list knows
  // menus: the import buttons, names, help and ranges of the old menus stand in their scripts, which houseCARL reads. No page
  // ran it, so a player never saw "Import in the game" (24 Dec: 0 of about 2,880 settings on a big list). A step that fails
  // ends the check: without houseCARL it is left out
  const hcRow = (ctx) => ((ctx.setup && ctx.setup.checks) || []).find((c) => c.id === "housecarl");
  const hcReady = (ctx) => /^(ok|warn)$/.test((hcRow(ctx) || {}).status || "");   // there, and not switched off
  // measured on a list of 3,700 plugins: 170 s the first time, 25 s after it
  const SLOW = "Reading the menus takes about 3 minutes the first time on a big list, and much less after that.";
  const stepsFor = (ctx) => [["extract", "--offline"]].concat(hcReady(ctx) ? [["menus"]] : [], [["sheet"], ["settings", "page"]]);
  const MORE = 200, MORE_DIFF = 100;
  // the row's places (SettingsPage.Columns) and its state, added up
  const ID = 0, MOD = 1, LABEL = 2, WHERE = 3, KIND = 4, PLACE = 5, FILE = 6, KEY = 7, VALUE = 8, DEFAULT = 9, FROM = 10, STATE = 11;
  const SECRET = 1, WAITS = 2, SCALE = 4, LINE = 8;

  // Concord's marks: [colour, name, what it means]
  const MARKS = {
    here: ["green", "Change here", "Concord changes it while the game is closed. The change goes into a mod of its own. SkyrimNet's settings are changed in its own files in MO2's Overwrite folder. You can undo both."],
    import: ["gold", "Import in the game", "Concord changes the settings file this mod's own menu can load. You then press the menu's import button once in the game."],
    helper: ["amber", "Requires Concord Companion", "The value is kept in your save, so only the running game can change it: in the mod's menu, or with Concord Companion."],
    file: ["grey", "In a file, not proven", "The value is in a file, but Concord found no proof that the game reads it there again. The page shows it and does not change it."],
    // keys only, as the Hotkeys page names them (HotkeyVerdict)
    "in-game": ["grey", "Change in the game", "A key you change in a menu of the running game."],
    fixed: ["grey", "Fixed by the mod", "A key the mod's script fixes. No setting changes it."],
    unsure: ["amber", "Not sure", "A key, but Concord did not find what takes it."]
  };
  const LOOK = [["all", "everything"], ["mod", "mod names"], ["name", "setting names"], ["value", "values"]];
  // what the reader picked stays while the page is drawn again (after a change, or a check)
  const UI = { q: "", look: "all", mark: "", mod: -1, modName: null, changed: false, lines: false, show: MORE, diff: MORE_DIFF, typing: false };

  // ---------- the data ----------
  let cache = null, age = 0;   // age: up by one at each forget; what was read before it is not kept
  let older = false;           // the page's file is there, but an older Concord made it
  let marks = 0;               // up by one when something in the state folder changed: the files' stamps are looked at before the next use
  const forget = () => { cache = null; age++; };
  F.forgets.push(() => { forget(); Object.assign(UI, { mod: -1, modName: null }); });
  // the page's files are 13 MB on a big list: another file of the folder does not make them read again
  const stampOf = (files) => files.filter((f) => /^(settings-(page|updates|compare)|menus)\.json$/i.test(f.name)).map((f) => [low(f.name), f.bytes, f.modified].join("|")).sort().join("\n");
  async function load(a) {
    if (cache && cache.a === a && cache.marks === marks) return cache.d;
    const was = age, seen = marks;
    // the stamps before the files: a file written in between is read once more, never missed
    const there = a.list ? await a.list("state").catch(() => []) : [], stamp = stampOf(there);
    if (cache && cache.a === a && was === age && stamp && stamp === cache.stamp) { cache.marks = seen; return cache.d; }
    const [page, updates, compare] = await Promise.all([a.read(PAGE), a.read(UPDATES).catch(() => null), a.read(COMPARE).catch(() => null)]);
    // made by an older Concord: it can show passwords this one covers, so the page asks to read the settings again
    const old = (x) => !!x && !(x.schema >= 2);
    const d = page && Array.isArray(page.rows) && !old(page) ? prepare(page, updates, old(compare) ? null : compare) : null;
    older = old(page);
    // `concord menus` writes this file; without it the page finds no menu that loads its settings from a file
    if (d) d.noMenus = there.length > 0 && !there.some((f) => low(f.name) === "menus.json");
    if (was !== age) return d;
    cache = d ? { a, d, stamp, marks: seen } : null;
    // "only this mod" stays on its mod: a new check can give the mods other numbers
    if (d && UI.modName != null) { UI.mod = d.page.mods.indexOf(UI.modName); if (UI.mod < 0) UI.modName = null; }
    return d;
  }
  const low = (s) => String(s == null ? "" : s).toLowerCase();
  function prepare(page, updates, compare) {
    const d = { page, updates, compare, rows: page.rows, at: new Map(page.rows.map((r, i) => [low(r[ID]), i])) };
    d.text = (k) => k >= 0 ? page.texts[k] : "";
    d.place = (r) => page.places[r[PLACE]] || { mark: "file", route: "none", why: "" };
    d.more = (i) => page.more[i] || [];
    d.choices = (i) => { const c = d.more(i)[4]; return c >= 0 && c != null ? page.choices[c] : null; };
    // lower case texts for the search, once per file: mod, name, value, everything
    d.words = page.rows.map((r, i) => {
      const mod = low(page.mods[r[MOD]]), name = low(r[LABEL]) + "\n" + low(r[KEY]), value = low(r[VALUE]) + "\n" + low(shown(d, i, r[VALUE]));
      return { mod, label: low(r[LABEL]), name, value, all: [mod, name, value, low(d.text(r[WHERE])), low(d.text(r[FILE]))].join("\n") };
    });
    return d;
  }

  // a value as the menu shows it: On and Off, a choice by its name
  const ON = /^(1|1\.0+|true|on|yes)$/i, OFF = /^(0|0\.0+|false|off|no)$/i;
  function shown(d, i, v) {
    if (v == null) return "";
    const kind = d.text(d.rows[i][KIND]), ch = d.choices(i);
    if (kind === "toggle") return ON.test(v) ? "On" : OFF.test(v) ? "Off" : String(v);
    if (ch && /^\d+$/.test(v) && ch[Number(v)] != null) return ch[Number(v)];
    return String(v);
  }
  const same = (a, b) => low(a).trim() === low(b).trim() || a !== "" && b !== "" && isFinite(a) && isFinite(b) && Number(a) === Number(b) || ON.test(a) && ON.test(b) || OFF.test(a) && OFF.test(b);
  const differs = (r) => r[VALUE] != null && r[DEFAULT] != null && !same(r[VALUE], r[DEFAULT]);

  // the numbers of the rows that fit, the ones whose mod or name has the words first
  function find(d, ui) {
    const words = low(ui.q).split(/\s+/).filter(Boolean), first = [], rest = [];
    for (let i = 0; i < d.rows.length; i++) {
      const r = d.rows[i];
      if (ui.mod >= 0 && r[MOD] !== ui.mod || ui.mark && d.place(r).mark !== ui.mark || ui.changed && !differs(r) || !ui.lines && r[STATE] & LINE) continue;
      const w = d.words[i], t = w[ui.look] === undefined ? w.all : w[ui.look];
      if (!words.every((x) => t.includes(x))) continue;
      (words.length && ui.look === "all" && !words.every((x) => w.label.includes(x) || w.mod.includes(x)) ? rest : first).push(i);
    }
    return first.concat(rest);
  }

  // ---------- one row ----------
  const canSet = () => !F.shell || !F.shell.allowed || F.shell.allowed(["settings-page"]);
  const markBadge = (m) => badge((MARKS[m] || MARKS.file)[0], (MARKS[m] || MARKS.file)[1]);
  const changeable = (d, r) => canSet() && !(r[STATE] & SECRET) && ["here", "import"].includes(d.place(r).mark) && d.place(r).route !== "hotkey" && d.text(r[KIND]) !== "keymap" && r[KEY] != null;

  // a key: the Hotkeys page's own dialogs change it
  const keyable = (d, r) => canSet() && (!F.shell || !F.shell.allowed || F.shell.allowed(["hotkeys-set"])) && !!(F.hotkeys && F.hotkeys.changeKey) && !(r[STATE] & SECRET) && d.place(r).mark === "here" && d.place(r).route === "hotkey";
  const SNKEYS = /^config:(skse\/plugins\/skyrimnet\/config\/hotkey\.yaml#)/;   // the Hotkeys page has its own name for these
  async function askKey(ctx, id) {
    const s = await F.hotkeys.load(ctx.adapter), b = s && F.hotkeys.rowsOf(s).find((x) => [low(id), low(id).replace(SNKEYS, "skyrimnet:$1")].includes(low(x.setting)));
    if (!b || !b.can_change) { F.toast("The Hotkeys page does not know this key yet. Open the Hotkeys page and press Check again there."); return null; }
    const j = await F.hotkeys.changeKey(ctx, b.setting);
    if (j) again();
    return j;
  }

  function valueCell(d, i) {
    const r = d.rows[i], v = r[VALUE];
    if (r[STATE] & SECRET) return `<span class="muted">Hidden: it looks like a password or a key</span>`;
    if (v == null) return `<span class="muted">${r[STATE] & LINE ? "A button or a line of text" : d.place(r).mark === "helper" ? "Only the game knows it" : "Not set"}</span>`;
    const s = shown(d, i, v);
    return `${s === "" ? `<span class="muted">empty</span>` : `<b class="as-v">${esc(s)}</b>`}${s !== v && s !== "" && !/^(on|off)$/i.test(s) ? ` <span class="small muted">(${esc(v)})</span>` : ""}
      ${r[STATE] & WAITS ? `<div class="small">${badge("amber", "Waiting")} It counts once ${esc(d.page.mod_name)} is on in MO2.</div>` : ""}
      ${r[STATE] & SCALE ? `<div class="small muted">The file may count on another scale than the menu.</div>` : ""}
      ${r[FROM] >= 0 ? `<div class="small muted">from ${esc(d.text(r[FROM]))}</div>` : ""}`;
  }
  function howCell(d, i) {
    const r = d.rows[i], p = d.place(r), key = p.route === "hotkey" || d.text(r[KIND]) === "keymap" && p.mark !== "helper";
    return `${markBadge(p.mark)}
      ${changeable(d, r) ? `<div class="mt8"><button class="btn" data-as-change="${esc(r[ID])}">Change&hellip;</button></div>` : keyable(d, r) ? `<div class="mt8"><button class="btn" data-as-key="${esc(r[ID])}">Change key&hellip;</button></div>` : key ? `<div class="small mt8"><a href="#card/hotkeys">${p.mark === "here" ? "Change it on" : "See this key on"} the Hotkeys page</a></div>` : ""}
      ${p.press ? `<div class="small mt8">In the game: ${esc(p.press)}</div>` : ""}
      <details class="small muted"><summary>Why?</summary>${esc(p.why)}</details>`;
  }
  const livesIn = (d, r) => r[FILE] >= 0 ? `<span class="mono">${esc(d.text(r[FILE]))}</span>${r[KEY] != null ? ` &middot; <span class="mono">${esc(r[KEY])}</span>` : ""}` : "In your save game";
  function rowHtml(d, i) {
    const r = d.rows[i], help = d.more(i)[0], def = r[DEFAULT];
    return `<tr data-as-row="${i}"><td><b>${esc(r[LABEL])}</b>${r[WHERE] >= 0 ? `<div class="small muted">${esc(d.text(r[WHERE]))}</div>` : ""}${help ? `<div class="small">${esc(help)}</div>` : ""}<div class="small muted as-file">${livesIn(d, r)}</div></td>
      <td>${valueCell(d, i)}</td><td>${def != null ? `<span class="small as-only">Default: </span>${esc(shown(d, i, def)) || `<span class="muted">empty</span>`}` : `<span class="small muted">Default not known</span>`}</td><td>${howCell(d, i)}</td></tr>`;
  }
  function listHtml(d) {
    const hits = find(d, UI), part = hits.slice(0, UI.show);
    let mod = -1;
    const rows = part.map((i) => {
      const m = d.rows[i][MOD], head = m === mod ? "" : `<tr class="as-mod"><th colspan="4" scope="colgroup">${esc(d.page.mods[m])}${UI.mod < 0 ? ` <button class="btn ghost" data-as-mod="${m}">Only this mod</button>` : ""}</th></tr>`;
      mod = m;
      return head + rowHtml(d, i);
    }).join("");
    const mods = new Set(hits.map((i) => d.rows[i][MOD])).size;
    return `<p class="small" role="status" data-as-count>${hits.length ? `<b>${plural(hits.length, "setting", "settings")}</b> of ${plural(mods, "mod", "mods")}${hits.length > part.length ? `, the first ${n(part.length)} shown` : ""}` : "No setting fits. Try fewer words, or another mark."}</p>
      ${part.length ? `<table class="as-list as-four"><thead><tr><th>Setting</th><th>Value</th><th>Default</th><th>How to change it</th></tr></thead><tbody>${rows}</tbody></table>` : ""}
      ${hits.length > part.length ? `<div class="mt8"><button class="btn" data-as-more>Show ${n(Math.min(MORE, hits.length - part.length))} more</button></div>` : ""}`;
  }

  // ---------- change ----------
  // step 1: the new value, in the setting's own terms. Resolves the text, or null.
  async function pickValue(ctx, d, i, wish) {
    const r = d.rows[i], v = r[VALUE], ch = d.choices(i), [help, min, max, step] = d.more(i), kind = d.text(r[KIND]), def = r[DEFAULT];
    // not set yet: its default says how it is written, and is where the question starts
    const like = v == null ? def : v, start = wish == null ? like : wish;
    const bool = like != null && (ON.test(like) || OFF.test(like)) && (kind === "toggle" || /^(true|false)$/i.test(like));
    // on and off are written the way the file has them
    const pair = !bool ? null : /^(true|false)$/i.test(like) ? ["true", "false"] : /^(on|off)$/i.test(like) ? ["on", "off"] : /^(yes|no)$/i.test(like) ? ["yes", "no"] : /\./.test(like) ? ["1.0", "0.0"] : ["1", "0"];
    // MCM Helper keeps these two kinds of list by number
    const numbered = like == null ? /^(enum|stepper)$/.test(kind) : /^\d+$/.test(like);
    const opts = pair ? [[pair[0], "On"], [pair[1], "Off"]] : ch ? ch.map((c, k) => [numbered ? String(k) : c, c]) : null;
    // a value that is none of the choices stays in view: the first choice would look like the one set now
    if (opts && start != null && !opts.some(([val]) => same(val, start))) opts.unshift([start, String(start) || "(empty)"]);
    const field = opts ? `<select id="as-value" data-fs="width-100">${opts.map(([val, name]) => `<option value="${esc(val)}"${start != null && same(val, start) ? " selected" : ""}>${esc(name)}</option>`).join("")}</select>`
      : `<input type="text" id="as-value" data-fs="width-100" autocomplete="off" spellcheck="false" maxlength="300" value="${esc(start == null ? "" : start)}">`;
    let picked = null;
    const said = await ctx.openModal(`<h2 id="modal-title">Change ${esc(r[LABEL])}</h2>
      <p><b>${esc(d.page.mods[r[MOD]])}</b>${help ? `: ${esc(help).replace(/\n/g, "<br>")}` : ""}</p>
      <p><label for="as-value">New value</label></p>${field}
      <p class="small muted">Now: ${v == null ? "not set" : esc(shown(d, i, v)) || "empty"}${def != null ? ` &middot; default: ${esc(shown(d, i, def)) || "empty"} <button class="btn ghost" id="as-default" type="button">Use the default</button>` : ""}${min != null && max != null ? `<br>The menu goes from ${esc(min)} to ${esc(max)}${step ? `, in steps of ${esc(step)}` : ""}.` : ""}</p>
      ${r[STATE] & SCALE ? `<p class="small">${badge("amber", "Other scale")} The file can keep this number on another scale than the menu shows, for example 0.5 for 50. Go by the value it has now.</p>` : ""}
      <p class="small" role="alert" id="as-bad"></p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" id="as-next">Show what changes</button></div>`, (m) => {
      const f = m.querySelector("#as-value"), next = m.querySelector("#as-next"), bad = m.querySelector("#as-bad");
      const def1 = m.querySelector("#as-default");
      if (def1) def1.addEventListener("click", () => { const o = opts && opts.find(([val]) => same(val, def)); f.value = opts ? (o ? o[0] : f.value) : def; f.focus(); });
      const go = () => {
        const t = f.value.trim();
        const why = !t ? "Type a value first." : t.startsWith("--") ? "A value cannot start with two dashes." : t.endsWith("…") ? "This text is cut off here. Open the file to change it." : "";
        if (why) { bad.textContent = why; f.focus(); return; }
        picked = t;
        const c = m.querySelector("#no");
        c.dataset.close = "ok";
        c.click();
      };
      next.addEventListener("click", go);
      f.addEventListener("keydown", (e) => { if (e.key === "Enter") { e.preventDefault(); go(); } });
      f.focus();
    });
    return said === "ok" ? picked : null;
  }

  async function ask(ctx, id, wish) {
    const d = await load(ctx.adapter), i = d ? d.at.get(low(id)) : undefined;
    if (i === undefined || !changeable(d, d.rows[i])) return null;
    const value = await pickValue(ctx, d, i, wish);
    return value == null ? null : change(ctx, id, value);
  }
  // step 2: what Concord would write (a read); step 3: the write, with the window's token
  async function change(ctx, id, value) {
    const d = await load(ctx.adapter), i = d ? d.at.get(low(id)) : undefined, r = i === undefined ? null : d.rows[i];
    if (!r || !changeable(d, r)) return null;
    const base = ["settings", "change", r[ID], "--value", value];
    F.toast("&#x23F3; Concord looks at the file. On a big list this takes a few seconds. Nothing is changed yet.", true);
    const said = await ctx.adapter.call(base.concat("--json")).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const p = (F.lastJson(said.stdout) || {}).preview;
    if (!p) {
      await ctx.openModal(`<h2 id="modal-title">Not possible: ${esc(r[LABEL])}</h2><div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(said) || "Concord gave no preview.")}</p></div>
        <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn primary" data-close>Close</button></div>`);
      return null;
    }
    const own = p.where === "own", from = p.from == null ? "not set" : shown(d, i, p.from) || "empty", to = shown(d, i, p.new_value) || "empty";
    const goes = own ? `Into the mod <b>${esc(p.target_mod)}</b>. ${esc(p.base || p.mod)} itself stays as it is.` : `Into the file itself, in ${esc(p.target_mod)}. Concord keeps a copy of it first.`;
    const ok = await ctx.openModal(`<h2 id="modal-title">${p.refusal ? "Not possible" : "Change it like this?"}</h2>
      ${p.refusal ? `<div class="err" role="alert"><p class="small">${esc(p.refusal)}</p></div>` : `<table data-preview><tbody>
        <tr><th scope="row">Setting</th><td>${esc(p.mod)}: ${esc(p.label)}</td></tr>
        <tr><th scope="row">Value</th><td>${esc(from)} &#x2192; <b>${esc(to)}</b></td></tr>
        <tr><th scope="row">In the file</th><td><span class="mono">${esc(p.file)}</span><div class="small mono">${esc(p.key)}: ${esc(p.old_value == null ? "(not there)" : p.old_value)} &#x2192; ${esc(p.new_value)}</div></td></tr>
        <tr><th scope="row">Where it goes</th><td>${goes}</td></tr>
        ${p.press ? `<tr><th scope="row">Then, in the game</th><td>${esc(p.press)}</td></tr>` : ""}</tbody></table>
        ${(p.notes || []).length ? `<ul class="small">${p.notes.map((x) => `<li>${esc(x)}</li>`).join("")}</ul>` : ""}
        <p class="small muted">${closed(p)} You can undo it on this page.</p>`}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${p.refusal ? "Close" : "Cancel"}</button>${p.refusal ? "" : `<button class="btn primary" data-close="ok">Change it</button>`}</div>
      ${cmd(`settings change "${r[ID]}" --value "${value}"` + (p.refusal ? "" : " · then --apply"))}`);
    if (ok !== "ok" || p.refusal) return null;
    const title = `Change ${p.label}`;
    const j = await F.write(ctx, title, base.concat(["--apply", "--json"]), { id: "settings-page", label: `Writing ${p.label}` });
    const w = F.lastJson(j && j.stdout) || {}, c = w.change;
    again();
    const then = c && c.press ? `Then load your save and press <b>${esc(c.press)}</b> in the mod's menu.` : "The new value counts from the next game start.";
    await F.result(ctx, title, j, {
      lines: c ? [`${c.mod}: ${c.label} is ${to}, was ${from}.`].concat((w.read_back || []).map((l) => "read back: " + l)) : undefined,
      ledger: c && c.ledger_id,
      next: own && !w.mod_on ? `One step is left. ${F.MO2_SHOW} and turn on <b>${esc(w.mod || p.target_mod)}</b>. ${then}` : then,
      undo: "Settings you changed, on this page: Undo puts the old value back." + (c && c.press ? " After that, press the import button once more." : "") });
    return j;
  }
  // SkyrimNet's files in MO2's Overwrite folder: MO2 may stay open for them
  const closed = (x) => x && x.where === "overwrite" && /^skse\/plugins\/skyrimnet\//i.test(x.file) ? "The game must be closed. MO2 may stay open." : "MO2 and the game must be closed.";
  function again() { forget(); if (F.ctx && F.ctx.rerender) F.ctx.rerender(); }

  async function undo(ctx, id, label) {
    const r = await ctx.adapter.call(["settings", "undo", id]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const { said, code, after } = F.hotkeys.undoSaid(r.stdout), can = r.exit_code === 0;
    const c = (((await load(ctx.adapter)) || { page: {} }).page.changes || []).find((x) => x.id === id);
    const ok = await ctx.openModal(`<h2 id="modal-title">Undo the change of ${esc(label)}?</h2>
      ${can && code ? F.hotkeys.SINCE : ""}
      ${can ? `<ul class="small">${said.map((l) => `<li>${esc(l)}</li>`).join("")}</ul>` : `<div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(r) || "Concord cannot undo this change.")}</p></div>`}
      <p class="small muted">Nothing is deleted. ${closed(c)}</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${can ? "Cancel" : "Close"}</button>${can ? `<button class="btn primary" data-close="ok">${code ? "Undo only this one" : "Undo it"}</button>` : ""}</div>
      ${cmd(`settings undo ${id}` + (can ? " · then --apply" + (code ? " --changed " + code : "") : ""))}`);
    if (ok !== "ok" || !can) return null;
    const j = await F.write(ctx, `Undo: ${label}`, ["settings", "undo", id, "--apply"].concat(code ? ["--changed", code] : []), { id: "settings-page" });
    again();
    await F.result(ctx, `Undo: ${label}`, j, { next: `${c && c.press ? `Press <b>${esc(c.press)}</b> in the game, so the mod takes the old value back.` : after ? esc(after) : "The old value counts from the next game start."}`, undo: "Change the setting again on this page." });
    return j;
  }

  // a mod's update shipped a new settings file: Concord's copy is made again from it, with the same changes
  async function bringUp(ctx) {
    const d = await load(ctx.adapter), can = ((d && d.page.stale) || []).filter((x) => x.can_reapply);
    if (!can.length || !canSet()) return null;
    const ok = await ctx.openModal(`<h2 id="modal-title">Take over the new version?</h2>
      <p>Concord takes each mod's new settings file and puts your changes back in. The old copies go into Concord's backups.</p>
      <ul class="small">${can.map((x) => `<li><b>${esc(x.mod)}</b>: <span class="mono">${esc(x.file)}</span>, with ${(x.keys || []).map(esc).join(", ")}</li>`).join("")}</ul>
      <p class="small muted">MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Bring up to date</button></div>
      ${cmd("settings reapply --json · then --apply")}`);
    if (ok !== "ok") return null;
    const title = "Bring your settings up to date";
    const j = await F.write(ctx, title, ["settings", "reapply", "--apply", "--json"], { id: "settings-page" });
    const w = F.lastJson(j && j.stdout) || {};
    again();
    await F.result(ctx, title, j, { lines: w.files ? w.files.map((f) => "made again from the new version: " + f) : undefined, ledger: w.ledger_id,
      next: "The mod's new settings and your changes count from the next game start. Press <b>Check again</b> to see which settings the new version added or took away.", undo: "The old copies are in Concord's backups, in the folder settings." });
    return j;
  }

  // ---------- your settings as a file, and someone else's ----------
  async function save(ctx) {
    const r = await ctx.adapter.call(["settings", "export", "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" })), w = r.exit_code === 0 && F.lastJson(r.stdout);
    await ctx.openModal(`<h2 id="modal-title">${w ? "&#x2714; Your settings are in one file" : "&#x2716; Not saved"}</h2>
      ${w ? `<p class="mono">${esc(w.file)}</p><p>${plural(w.settings, "setting", "settings")}. Someone else with Concord can compare their list with it. The file stays on this PC until you send it to someone.</p>
        <p class="small muted">${w.left_out ? `${plural(w.left_out, "setting was", "settings were")} left out: what Concord took for a password or a key, very long texts, and values that name a folder on this PC or an e-mail address.` : "Concord found nothing to leave out."} It can miss a password: look through the file before you share it.</p>`
        : `<div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(r) || "Concord could not write the file.")}</p></div>`}
      <div class="row" data-fs="jc-flex-end-mt-12px">${w ? `<button class="btn" data-act="copy" data-text="${esc(w.file)}">&#x2398; Copy the path</button>` : ""}<button class="btn primary" data-close>Close</button></div>${cmd("settings export")}`);
  }
  async function compare(ctx) {
    const p = await ctx.adapter.pickFile({ kind: "settings" }).catch((e) => { F.toast(`&#x2716; ${esc((e && e.message) || "This file cannot be used.")}`); return null; });
    if (!p || !p.path) return null;
    F.toast("&#x23F3; Comparing&hellip;");
    const r = await ctx.adapter.call(["settings", "compare", "--file", p.path, "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    if (r.exit_code !== 0) {
      await ctx.openModal(`<h2 id="modal-title">Concord cannot compare this file</h2><div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(r) || "Concord could not read it.")}</p></div>
        <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn primary" data-close>Close</button></div>`, null, true);
      return null;
    }
    UI.diff = MORE_DIFF;
    again();
    return F.lastJson(r.stdout);
  }

  function comparePanel(d) {
    const c = d.compare, diff = c ? (c.different || []).map(([id, theirs]) => [d.at.get(low(id)), theirs]).filter(([i]) => i !== undefined) : [];
    const list = (title, count, html) => count ? `<details class="small"><summary>${title}</summary>${html}</details>` : "";
    const li = (xs) => `<ul class="small">${xs.slice(0, 200).join("")}</ul>`, capped = (all) => all > 200 ? `<p class="small muted">The first 200 of ${n(all)}. All of them are in the full report.</p>` : "";
    return `<div class="panel" data-part="as-compare"><h3>Compare with someone else's settings</h3>
      <p class="small">Pick a settings file: one that Concord saved for another person, for example the author of your list, or a mod's own ini, json, toml or yaml file. Nothing is changed by comparing.</p>
      <div class="row"><button class="btn" data-as-compare>Compare with a file&hellip;</button><button class="btn" data-as-export>Save my settings as a file</button></div>
      ${!c ? "" : `<h4 class="mt8">${esc(c.name)}</h4>
        <p class="small" data-as-result>${n(c.same)} the same, <b>${n(diff.length)} different</b>, ${n(c.only_yours_count)} only in yours, ${n(c.only_theirs_count)} only in theirs. Compared ${esc(String(c.taken || "").replace("T", " "))}.</p>
        ${diff.length ? `<table class="as-list as-four" data-as-diff><thead><tr><th>Setting</th><th>Yours</th><th>Theirs</th><th>How to change it</th></tr></thead><tbody>${diff.slice(0, UI.diff).map(([i, theirs]) => {
          const r = d.rows[i];
          return `<tr><td><b>${esc(r[LABEL])}</b><div class="small muted">${esc(d.page.mods[r[MOD]])}${r[WHERE] >= 0 ? ` &middot; ${esc(d.text(r[WHERE]))}` : ""}</div></td><td><span class="small as-only">Yours: </span>${valueCell(d, i)}</td><td><span class="small as-only">Theirs: </span><b class="as-v">${esc(shown(d, i, theirs)) || "empty"}</b></td>
            <td>${markBadge(d.place(r).mark)}${changeable(d, r) ? `<div class="mt8"><button class="btn" data-as-change="${esc(r[ID])}" data-wish="${esc(theirs)}">Use theirs&hellip;</button></div>` : d.place(r).press ? `<div class="small mt8">In the game: ${esc(d.place(r).press)}</div>` : ""}</td></tr>`; }).join("")}</tbody></table>
          ${diff.length > UI.diff ? `<div class="mt8"><button class="btn" data-as-more-diff>Show ${n(Math.min(MORE_DIFF, diff.length - UI.diff))} more</button></div>` : ""}` : `<p class="small muted">No value is different.</p>`}
        ${list(`Only in theirs (${n(c.only_theirs_count)})`, c.only_theirs_count, li((c.only_theirs || []).map((x) => `<li>${esc(x.mod)}: ${esc(x.label)} = ${esc(x.value)}${x.like_label ? ` <span class="muted">(looks like your ${esc(x.like_label)})</span>` : ""}</li>`)) + capped(c.only_theirs_count))}
        ${list(`Only in yours (${n(c.only_yours_count)})`, c.only_yours_count, li((c.only_yours || []).map((id) => d.at.get(low(id))).filter((i) => i !== undefined).map((i) => `<li>${esc(d.page.mods[d.rows[i][MOD]])}: ${esc(d.rows[i][LABEL])}</li>`)) + capped(c.only_yours_count))}
        ${list(`Mods only one of you has (${n((c.mods_only_yours || []).length + (c.mods_only_theirs || []).length)})`, (c.mods_only_yours || []).length + (c.mods_only_theirs || []).length,
          li((c.mods_only_theirs || []).map((m) => `<li>${esc(m)} <span class="muted">(theirs)</span></li>`).concat((c.mods_only_yours || []).map((m) => `<li>${esc(m)} <span class="muted">(yours)</span></li>`))))}
        ${list(`Files not compared (${n((c.skipped || []).length)})`, (c.skipped || []).length, li((c.skipped || []).map((x) => `<li>${esc(x)}</li>`)))}`}
      ${cmd("settings export · settings compare --file FILE")}</div>`;
  }

  // ---------- the changes made here, the updates, the menus that import ----------
  function changesPanel(d) {
    const p = d.page, on = (p.changes || []).filter((x) => !x.outcome), stale = p.stale || [], can = stale.some((x) => x.can_reapply);
    const waits = on.some((x) => x.where === "own" && !x.is_key) && !p.mod_on;
    return `${stale.length && canSet() ? `<div class="panel" role="alert" data-part="as-stale"><h3>${plural(stale.length, "mod", "mods")} changed since you set a value</h3>
        <ul class="small">${stale.map((x) => `<li><b>${esc(x.mod)}</b> (<span class="mono">${esc(x.file)}</span>, ${(x.keys || []).map(esc).join(", ")}): ${esc(x.why)}</li>`).join("")}</ul>
        ${can ? `<button class="btn primary" data-as-reapply>Bring up to date&hellip;</button>` : ""}</div>` : ""}
      ${on.length ? `<div class="panel" data-part="as-changes"><h3>Settings you changed</h3>
        ${waits ? `<p class="small">${badge("amber", "Not on yet")} Turn on <b>${esc(p.mod_name)}</b> in MO2. Until then the old values count.</p>` : ""}
        <table class="as-list"><tbody>${on.map((x) => { const i = d.at.get(low(x.setting)), v = (t) => x.is_key ? String(t) : t == null ? "not set" : (i === undefined ? String(t) : shown(d, i, t)) || "empty"; return `<tr><td>${esc(x.mod)}: ${esc(x.label)}<div class="small muted mono as-file">${esc(x.file)}</div></td><td>${esc(v(x.from))} &#x2192; <b>${esc(v(x.new_value))}</b>${x.press ? `<div class="small">In the game: ${esc(x.press)}</div>` : ""}${x.mod_off && !x.overridden ? `<div class="small">${badge("amber", "Not on yet")} Turn on <b>Concord - Hotkeys</b> in MO2. Until then the old key counts.</div>` : ""}${x.overridden ? `<div class="small">${badge("amber", "Does not count")} ${esc(x.overridden)}</div>` : ""}</td>
          <td>${x.ledger_id ? `<a class="small" href="#history/entry/${encodeURIComponent(x.ledger_id)}" data-ledger-link="${esc(x.ledger_id)}">In History</a>` : ""}</td>
          <td>${x.can_undo ? `<button class="btn ghost" data-as-undo="${esc(x.id)}" data-label="${esc(x.label)}">Undo&hellip;</button>` : `<span class="small muted">No undo: ${esc(x.why)}</span>`}</td></tr>`; }).join("")}</tbody></table>${cmd("settings changes · settings undo ID")}</div>` : ""}`;
  }
  function updatesPanel(d) {
    const u = d.updates || {}, ups = u.updates || [], left = u.left_over || [];
    if (!ups.length && !left.length) return "";
    const news = (x) => { const names = (x.added || []).map((id) => d.at.get(low(id))).filter((i) => i !== undefined).map((i) => esc(d.rows[i][LABEL])); return x.added_count ? `<details class="small"><summary>${plural(x.added_count, "new setting", "new settings")}</summary>${names.slice(0, 60).join(", ")}${x.added_count > Math.min(60, names.length) ? " and more" : ""}</details>` : ""; };
    return `<details class="item" data-part="as-updates"${ups.length ? " open" : ""}><summary><span class="t">After an update: settings that are gone or have a new name</span></summary><div class="body">
      ${ups.map((x) => `<h4>${esc(x.mod)} <span class="small muted">${esc(x.from || "?")} &#x2192; ${esc(x.to || "?")}, seen ${esc(String(x.when || "").slice(0, 10))}</span></h4>
        ${(x.gone || []).length ? `<ul class="small">${x.gone.slice(0, 100).map((g) => `<li><b>${esc(g.label)}</b> ${g.now_label ? `looks renamed to <b>${esc(g.now_label)}</b>` : "is gone"}${g.value != null ? `; it was ${esc(g.value)}` : ""}</li>`).join("")}</ul>` : `<p class="small muted">No setting is gone.</p>`}${news(x)}`).join("")}
      ${left.length ? `<h4>Values left over in your files</h4><p class="small">The mod no longer has these settings, or Concord does not know them. They do no harm.</p><ul class="small">${left.slice(0, 100).map(([mod, file, key, value]) => `<li>${esc(mod)}: <span class="mono">${esc(key)}</span> = ${esc(value)} <span class="muted mono as-file">${esc(file)}</span></li>`).join("")}</ul>${left.length > 100 ? `<p class="small muted">The first 100 of ${n(left.length)}.</p>` : ""}` : ""}</div></details>`;
  }
  function importsPanel(d) {
    const im = d.page.imports || [];
    if (!im.length) return "";
    return `<details class="item" data-part="as-imports"><summary><span class="t">${plural(im.length, "menu loads its settings", "menus load their settings")} from a file</span></summary><div class="body">
      <p class="small">For these mods Concord can write the file. The mod takes it over when you press its button in the game.</p>
      <table class="as-list"><thead><tr><th>Mod</th><th>Settings</th><th>What to press</th><th>The file</th></tr></thead><tbody>${im.map((x) => `<tr><td><b>${esc(x.mod)}</b></td><td>${n(x.settings)}<span class="small as-only"> settings</span></td>
        <td>${x.on_load ? "Nothing: the mod reads it at every load" : esc(x.button || "Its import button")}</td><td><div class="mono small as-file">${(x.files || []).map(esc).join("<br>")}</div>${x.there ? badge("green", "There") : `<div class="small">${badge("grey", "Not there yet")} ${x.keeps_missing ? "Concord can make it." : "Press the menu's export button in the game once."}</div>`}</td></tr>`).join("")}</tbody></table></div></details>`;
  }

  // ---------- the page ----------
  async function view(ctx) {
    const d = await load(ctx.adapter);
    const what = "<p>Every setting Concord found in your mods: from their menus, their files and the game's own INI files.</p>";
    const why = "<p>One place to look a value up, and to see where it is kept and what can change it.</p>";
    const notDone = F.steward ? F.steward.refusedNote(TITLE) : "";
    const steps = stepsFor(ctx);
    if (!d) return F.detail({ title: TITLE, steps, what, why, todo: "<p>Press Check again. Concord reads every mod's settings, which takes a few minutes on a big list.</p>",
      body: `<div class="panel" data-part="as-empty"><h3>${older ? "Read them once more" : "Not read yet"}</h3>${notDone}<p class="muted">${older ? "An older Concord read these settings. This version reads them in a better way: it also hides more passwords and keys. Your changes are kept." : "Concord has not read your mods' settings for this page yet."}${hcReady(ctx) ? ` ${SLOW}` : ""}</p>${F.steward ? F.steward.runButton(TITLE, steps, "Read them now", { primary: true }) : ""}</div>` });
    const count = (m) => ((d.page.counts || {})[m] || {}).settings || 0;
    const chip = (m, name) => `<button class="chip as-chip" data-as-mark="${m}" aria-pressed="${UI.mark === m}">${name} <span class="muted">${n(m ? count(m) : d.rows.length)}</span></button>`;
    if (UI.mod >= d.page.mods.length) UI.mod = -1;
    return F.detail({ title: TITLE, steps, what, why,
      todo: "<p>Search for a mod, a setting or a value. The mark next to each setting says how it can be changed.</p>",
      body: `${notDone}${C.util.houseCarlGone(hcRow(ctx)) ? `<div class="panel small" role="status" data-part="as-nohc">${F.noHcBadge()} Without it Concord does not see which menus can load their settings from a file. Some settings then say "Requires Concord Companion", although there is an easier way. ${F.needsHouseCarl()}</div>` : d.noMenus && hcReady(ctx) ? `<div class="panel small" role="status" data-part="as-nomenus">${badge("amber", "Menus not read")} Concord does not know yet which menus can load their settings from a file. Some settings then say "Requires Concord Companion", although there is an easier way. Press Check again to read them. ${SLOW} Your profile must be selected in Mod Organizer for that.</div>` : ""}${changesPanel(d)}
      <div class="panel" data-part="as-search"><div class="row as-search"><label for="as-q">Search</label><input type="text" id="as-q" autocomplete="off" spellcheck="false" placeholder="A mod, a setting or a value" value="${esc(UI.q)}">
          <label for="as-look">in</label><select id="as-look">${LOOK.map(([v, t]) => `<option value="${v}"${UI.look === v ? " selected" : ""}>${t}</option>`).join("")}</select></div>
        <div class="row mt8" role="group" aria-label="How a setting can be changed">${chip("", "All")}${Object.keys(MARKS).map((m) => chip(m, MARKS[m][1])).join("")}</div>
        <div class="row mt8"><label><input type="checkbox" id="as-changed"${UI.changed ? " checked" : ""}> Only values that differ from the default</label><label><input type="checkbox" id="as-lines"${UI.lines ? " checked" : ""}> Also buttons and lines of text</label>
          <span data-as-only-mod>${onlyMod(d)}</span></div>
        <details class="small mt8"><summary>What the marks mean</summary><ul>${Object.values(MARKS).map(([c, name, t]) => `<li>${badge(c, name)} ${t}</li>`).join("")}</ul></details>
        <div data-as-list class="mt8">${listHtml(d)}</div>
        <p class="small muted">Read ${esc(String(d.page.taken || "").replace("T", " "))}. ${d.page.live ? `Values from the running game: ${esc(String(d.page.live).replace("T", " "))}.` : "Values kept in your save are the last ones Concord could find in a file, if any."}</p></div>
      ${comparePanel(d)}${updatesPanel(d)}${importsPanel(d)}` });
  }
  const onlyMod = (d) => UI.mod < 0 ? "" : `<button class="chip as-chip" data-as-all-mods aria-pressed="true">Only ${esc(d.page.mods[UI.mod])} <span aria-hidden="true">&#x2716;</span><span class="as-sr"> Show all mods</span></button>`;

  const heard = new WeakSet();
  function listen(ctx) {
    const a = ctx.adapter;
    if (heard.has(a) || !a.on) return;
    heard.add(a);
    a.on("changed", (e) => {
      const paths = (e && e.paths) || [];
      if (paths.some((x) => /settings-(page|updates|compare)/i.test(x))) forget();
      else if (paths.some((x) => /^state\\?$|menus\.json$|^\*$/i.test(x))) marks++;
    });
    // the check of this page ended: draw it with what it found
    a.on("job", (e) => { const j = e && e.job; if (j && j.state !== "running" && j.title === TITLE && /^#?full\/allsettings/.test(location.hash)) setTimeout(again, 300); });
  }

  F.pages.push({ route: /^full\/allsettings(\/|$)/, render: view,
    bind(root, ctx) {
      listen(ctx);
      const $ = (s) => root.querySelector(s), list = $("[data-as-list]");
      const busy = (b, fn) => { if (b.disabled) return; b.disabled = true; Promise.resolve(fn()).finally(() => { if (!b.isConnected) return; b.disabled = false; if (document.activeElement === document.body) b.focus({ preventScroll: true }); }); };
      const draw = async () => { const d = await load(ctx.adapter); if (!d || !list || !list.isConnected) return; list.innerHTML = listHtml(d); $("[data-as-only-mod]").innerHTML = onlyMod(d);
        root.querySelectorAll("[data-as-mark]").forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.asMark === UI.mark))); };
      const set = (o) => { Object.assign(UI, { show: MORE }, o); return draw(); };
      const q = $("#as-q");
      if (q) {
        let t = null;
        q.addEventListener("input", () => { clearTimeout(t); t = setTimeout(() => set({ q: q.value }), 150); });
        q.addEventListener("focus", () => { UI.typing = true; });
        q.addEventListener("blur", () => { if (q.isConnected) UI.typing = false; });
        if (UI.typing) { q.focus({ preventScroll: true }); q.setSelectionRange(q.value.length, q.value.length); }
        $("#as-look").addEventListener("change", (e) => set({ look: e.target.value }));
        $("#as-changed").addEventListener("change", (e) => set({ changed: e.target.checked }));
        $("#as-lines").addEventListener("change", (e) => set({ lines: e.target.checked }));
      }
      const acts = { asMark: (b) => set({ mark: b.dataset.asMark }), asMod: async (b) => { const d = await load(ctx.adapter), k = Number(b.dataset.asMod); return set({ mod: k, modName: d ? d.page.mods[k] : null }); }, asAllMods: () => set({ mod: -1, modName: null }), asMore: () => set({ show: UI.show + MORE }),
        asMoreDiff: () => { UI.diff += MORE_DIFF; ctx.rerender(); }, asChange: (b) => ask(ctx, b.dataset.asChange, b.dataset.wish), asKey: (b) => askKey(ctx, b.dataset.asKey), asUndo: (b) => undo(ctx, b.dataset.asUndo, b.dataset.label),
        asReapply: () => bringUp(ctx), asExport: () => save(ctx), asCompare: () => compare(ctx) };
      const click = (e) => {
        const b = e.target.closest("button"), k = b && Object.keys(acts).find((x) => x in b.dataset);
        if (k) busy(b, () => acts[k](b));
      };
      root.addEventListener("click", click);
      return () => root.removeEventListener("click", click);
    }
  });
  F.allsettings = { UI, load, forget, prepare, find, shown, differs, ask, askKey, change, undo, bringUp, save, compare };
})(window.Concord);
