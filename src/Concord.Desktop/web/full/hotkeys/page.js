// Hotkeys: the Home card (normal, and greyed when the MCM menus could not be read) and its detail view (DESIGN 4.2,
// 4.3, 10.7). Reads state\hotkeys-summary.json (concord-hotkeys-summary/1: Concord's own clash verdicts and the free keys)
// and falls back to state\hotkeys.json, the binding list `concord hotkeys` writes today; the fallback
// only groups bindings by key and calls each group "maybe", because judging the context is Concord's job, not the page's.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural } = C.util;
  const SUMMARY = "state\\hotkeys-summary.json", LIST = "state\\hotkeys.json";

  // the words for Concord's verdict on two bindings of one key
  const STATE = {
    clash: ["red", "Clash", "Both work at the same moment, so one press does two things (or only one of them)."],
    candidate: ["amber", "Maybe", "Concord could not prove when each key works. Try the key in game."],
    apart: ["grey", "No clash", "They work at different moments (for example one only in a menu)."]
  };
  const CONTEXT = { always: "always", scene: "in a scene", menu: "in a menu", dialogue: "in dialogue", camera: "with the free camera", modifier: "only held with another key" };

  function fromList(list) {
    const byCode = new Map();
    list.forEach((b) => { if (!byCode.has(b.code)) byCode.set(b.code, []); byCode.get(b.code).push(b); });
    const clashes = [...byCode].filter(([, bs]) => new Set(bs.map((b) => b.mod)).size > 1)
      .map(([code, bs]) => ({ code, key_name: bs[0].key_name, state: "candidate", bindings: bs.map((b) => ({ mod: b.mod, label: b.label, where: b.where, user_set: b.user_set })) }));
    return { bindings: list.length, keys: byCode.size, clashes, free: null, sources: null, counted_here: true };
  }

  async function load(a) {
    const [sum, setup] = await Promise.all([a.read(SUMMARY), a.read("state\\setup.json").catch(() => null)]);
    const s = sum ? F.read.hotkeys(sum) : await a.read(LIST).then((list) => list ? fromList(list) : null);
    // the summary does not say which sources it read: the MCM menus need houseCARL, and setup's houseCARL row says
    // whether it is there (not there = only the config files' keys are in)
    const hc = setup && (setup.checks || []).find((c) => c.id === "housecarl");
    if (s && !s.sources && hc) s.sources = { mcm_menus: !C.util.houseCarlGone(hc), config_files: true };
    return s;
  }
  // any key of a mod: Skyrim's own controls alone are nothing to give an all-clear for
  const some = (s) => s.all ? rowsOf(s).some((b) => b.kind !== "game") : s.bindings > 0;
  const NONE = "Concord found no key in your mods' menus or config files.", CALM = "No key Concord could read is used by two mods at the same moment.";
  const real = (s) => s.clashes.filter((c) => c.state !== "apart");
  // `concord hotkeys` reads the settings sheets, which `concord sheet` writes; the first check does not run it, so Check
  // again runs both (no-AI re-test 21 Dec, B1: it failed at once with "no sheets"). A failed run keeps a line here.
  const STEPS = [["sheet"], ["hotkeys"]];
  const notDone = () => (F.steward ? F.steward.refusedNote("Hotkeys") : "");

  F.homeCards.push({
    id: "hotkeys", order: 50,
    async render(ctx) {
      const s = await load(ctx.adapter);
      if (!s) return `<a class="card" href="#card/hotkeys"><div class="head"><span aria-hidden="true">&#x2328;</span><h3>Hotkeys</h3>${badge("grey", "Not checked yet")}</div>
        <div class="big">Concord has not read your hotkeys yet.</div><div class="small muted">Open the card and press Check again to read them.</div><div class="foot"><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("hotkeys")}</a>`;
      const r = real(s), noMcm = s.sources && s.sources.mcm_menus === false;
      const sure = r.filter((c) => c.state === "clash"), left = r.length - sure.length, first = sure[0] || r[0];
      if (noMcm) return `<a class="card gone" href="#card/hotkeys">
        <div class="head"><span aria-hidden="true">&#x2328;</span><h3>Hotkeys</h3>${badge("grey", "Needs houseCARL")}</div>
        <div class="big">Needs houseCARL to read the keys set in your MCM menus.</div>
        <div class="small">Still here without it: keys from config files (${n(s.bindings)} bindings), and ${plural(sure.length, "clash", "clashes")} among them.${left ? ` ${plural(left, "more key", "more keys")} to try in the game.` : ""}</div>
        <div class="foot"><span>houseCARL: Settings &gt; Tools</span><span class="sp"></span><span class="go">Open what works &#x2192;</span></div></a>`;
      return `<a class="card${r.length ? " warn" : some(s) ? " good" : ""}" href="#card/hotkeys">
        <div class="head"><span aria-hidden="true">&#x2328;</span><h3>Hotkeys</h3>${r.length ? badge("amber", sure.length ? plural(sure.length, "clash", "clashes") : "Not sure") : some(s) ? badge("green", "No clashes") : badge("grey", "No hotkeys found")}</div>
        <div class="big">${sure.length ? `${plural(sure.length, "key does two things", "keys do two things")} at once.${left ? ` ${plural(left, "more key", "more keys")} to try in the game.` : ""}` : r.length ? `${plural(r.length, "key is", "keys are")} used by more than one mod. Concord is not sure that they clash.` : some(s) ? CALM : NONE}</div>
        <div class="small muted">${first ? `${esc(first.key_name)}: ${first.bindings.map((b) => esc(b.mod)).join(" and ")}. ` : ""}${n(s.bindings)} bindings on ${n(s.keys)} keys in total.</div>
        <div class="foot"><span>From MCM menus and config files</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("hotkeys")}</a>`;
    }
  });

  // ---------- Change key (lane w022-hotkeychange) ----------
  // Only a key whose file the game provably reads again gets the button (can_change, judged by `concord hotkeys`); any
  // other one says where to change it in the game, with a copy button. The change goes into Concord's own mod.
  const canSet = () => !F.shell || !F.shell.allowed || F.shell.allowed(["hotkeys-set"]);

  // SKSE's key codes: [code, name, the browser's KeyboardEvent.code]. Left and right Shift, Ctrl and Alt are keys of their own
  const KEYS = [[59, "F1", "F1"], [60, "F2", "F2"], [61, "F3", "F3"], [62, "F4", "F4"], [63, "F5", "F5"], [64, "F6", "F6"], [65, "F7", "F7"], [66, "F8", "F8"],
    [67, "F9", "F9"], [68, "F10", "F10"], [87, "F11", "F11"], [88, "F12", "F12"], [2, "1", "Digit1"], [3, "2", "Digit2"], [4, "3", "Digit3"], [5, "4", "Digit4"],
    [6, "5", "Digit5"], [7, "6", "Digit6"], [8, "7", "Digit7"], [9, "8", "Digit8"], [10, "9", "Digit9"], [11, "0", "Digit0"], [12, "-", "Minus"], [13, "=", "Equal"],
    [30, "A", "KeyA"], [48, "B", "KeyB"], [46, "C", "KeyC"], [32, "D", "KeyD"], [18, "E", "KeyE"], [33, "F", "KeyF"], [34, "G", "KeyG"], [35, "H", "KeyH"], [23, "I", "KeyI"],
    [36, "J", "KeyJ"], [37, "K", "KeyK"], [38, "L", "KeyL"], [50, "M", "KeyM"], [49, "N", "KeyN"], [24, "O", "KeyO"], [25, "P", "KeyP"], [16, "Q", "KeyQ"], [19, "R", "KeyR"],
    [31, "S", "KeyS"], [20, "T", "KeyT"], [22, "U", "KeyU"], [47, "V", "KeyV"], [17, "W", "KeyW"], [45, "X", "KeyX"], [21, "Y", "KeyY"], [44, "Z", "KeyZ"],
    [26, "[", "BracketLeft"], [27, "]", "BracketRight"], [39, ";", "Semicolon"], [40, "'", "Quote"], [41, "`", "Backquote"], [43, "\\", "Backslash"], [51, ",", "Comma"],
    [52, ".", "Period"], [53, "/", "Slash"], [57, "Space", "Space"], [28, "Enter", "Enter"], [15, "Tab", ""], [14, "Backspace", "Backspace"], [58, "CapsLock", "CapsLock"],
    [42, "LShift", "ShiftLeft"], [54, "RShift", "ShiftRight"], [29, "LCtrl", "ControlLeft"], [157, "RCtrl", "ControlRight"], [56, "LAlt", "AltLeft"], [184, "RAlt", "AltRight"],
    [210, "Insert", "Insert"], [211, "Delete", "Delete"], [199, "Home", "Home"], [207, "End", "End"], [201, "PageUp", "PageUp"], [209, "PageDown", "PageDown"],
    [200, "Up", "ArrowUp"], [208, "Down", "ArrowDown"], [203, "Left", "ArrowLeft"], [205, "Right", "ArrowRight"], [183, "PrintScreen", "PrintScreen"],
    [70, "ScrollLock", "ScrollLock"], [197, "Pause", "Pause"], [69, "NumLock", "NumLock"], [82, "Num0", "Numpad0"], [79, "Num1", "Numpad1"], [80, "Num2", "Numpad2"],
    [81, "Num3", "Numpad3"], [75, "Num4", "Numpad4"], [76, "Num5", "Numpad5"], [77, "Num6", "Numpad6"], [71, "Num7", "Numpad7"], [72, "Num8", "Numpad8"], [73, "Num9", "Numpad9"],
    [55, "Num*", "NumpadMultiply"], [78, "Num+", "NumpadAdd"], [74, "Num-", "NumpadSubtract"], [83, "Num.", "NumpadDecimal"], [181, "Num/", "NumpadDivide"], [156, "NumEnter", "NumpadEnter"]];
  const MOUSE = [[256, "Mouse Left"], [257, "Mouse Right"], [258, "Mouse Middle"], [259, "Mouse 4"], [260, "Mouse 5"], [261, "Mouse 6"], [262, "Mouse 7"], [263, "Mouse 8"]];
  const WHEEL = [[264, "Wheel Up"], [265, "Wheel Down"]];
  const PAD = [[266, "Pad Up"], [267, "Pad Down"], [268, "Pad Left"], [269, "Pad Right"], [270, "Pad Start"], [271, "Pad Back"], [272, "Pad LStick"], [273, "Pad RStick"],
    [274, "Pad LB"], [275, "Pad RB"], [276, "Pad A"], [277, "Pad B"], [278, "Pad X"], [279, "Pad Y"], [280, "Pad LT"], [281, "Pad RT"]];
  // the browser's mouse button numbers: 0 left, 1 middle, 2 right, 3 back, 4 forward
  const BUTTON = [256, 258, 257, 259, 260];
  const byEvent = new Map(KEYS.filter((k) => k[2]).map((k) => [k[2], k[0]]));
  const nameOf = (code) => (KEYS.concat(MOUSE, WHEEL, PAD).find((k) => k[0] === code) || [0, `key ${code}`])[1];
  const keyOf = (e) => byEvent.get(e.code) || null;

  // the kinds of keys one setting takes
  const takes = (b) => b.codes === "mouse" ? [["Mouse", MOUSE]] : [["Keyboard", KEYS]].concat(b.mouse_and_pad || b.code >= 256 ? [["Mouse", MOUSE.concat(WHEEL)], ["Controller", PAD]] : []);
  // the keys in use, then the ones that are not set or whose number no file says (keys.js)
  const rowsOf = (s) => (s.all || []).concat(s.more || []);
  const usersOf = (s, code, b) => rowsOf(s).filter((x) => x.kind !== "game" && x.setting !== b.setting && (x.pending ? x.pending === nameOf(code) : x.code === code));
  const where = (b) => esc(b.where).replace(/`([^`]+)`/g, '<span class="mono">$1</span>');   // a file stands in backticks
  const nowOn = (b) => b.pending || b.key_name;

  // what a picked key means before any preview: free, used by whom, or the one it is on
  function pickNote(s, b, code) {
    if (!code) return `<span class="muted">No key picked yet.</span>`;
    const name = nameOf(code), users = [...new Set(usersOf(s, code, b).map((x) => `${x.mod} (${x.label})`))], free = (s.free || []).find((k) => k.code === code);
    if (name === nowOn(b)) return `<b class="mono">${esc(name)}</b> is the key it has now.`;
    if (users.length) return `<b class="mono">${esc(name)}</b> ${badge("amber", "In use")} by ${users.slice(0, 4).map(esc).join(", ")}${users.length > 4 ? ` and ${n(users.length - 4)} more` : ""}.`;
    return `<b class="mono">${esc(name)}</b> ${badge("green", "Free")} No mod in your list uses it.${free && free.game ? ` Skyrim uses it for ${esc(free.game)} by default.` : ""}`;
  }

  // the dialog that picks a key: press it, take a free one, or choose it by name. Resolves the code, or null.
  async function pickKey(ctx, s, b) {
    let code = null;
    const kinds = takes(b), allowed = new Set(kinds.flatMap((k) => k[1].map((x) => x[0])));
    const free = (s.free || []).filter((k) => allowed.has(k.code)).sort((x, y) => (x.game ? 1 : 0) - (y.game ? 1 : 0));
    const mouse = allowed.has(256);
    const ok = await ctx.openModal(`<h2 id="modal-title">Change the key for ${esc(b.label)}</h2>
      <p class="small">${esc(b.mod)}. ${b.code || b.pending ? `It is on <b class="mono">${esc(nowOn(b))}</b> now.` : "It has no key now."}</p>
      <button type="button" class="keypress" data-keypress data-autofocus>${b.codes === "mouse" ? "Click here, then press the mouse button you want" : `Press the key you want${mouse ? ", or a mouse button" : ""}`}</button>
      <p class="small" data-picked role="status">${pickNote(s, b, null)}</p>
      ${free.length ? `<h4>Free keys</h4><div class="keychips">${free.slice(0, 40).map((k) => `<button type="button" class="btn ghost" data-key="${k.code}"${k.game ? ` title="Skyrim uses it for ${esc(k.game)} by default"` : ""}>${esc(k.key_name)}${k.game ? "*" : ""}</button>`).join("")}</div>
        ${free.some((k) => k.game) ? `<p class="small muted">* Skyrim itself uses this key by default.</p>` : ""}` : ""}
      <p class="small"><label>Or choose it by name: <select data-keylist><option value="">Pick a key</option>${kinds.map(([t, ks]) => `<optgroup label="${t}">${ks.map((k) => `<option value="${k[0]}">${esc(k[1])}</option>`).join("")}</optgroup>`).join("")}</select></label></p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok" data-next disabled>Show the change</button></div>`, (m) => {
      const area = m.querySelector("[data-keypress]"), note = m.querySelector("[data-picked]"), next = m.querySelector("[data-next]"), list = m.querySelector("[data-keylist]");
      const pick = (c) => {
        if (!allowed.has(c)) { note.innerHTML = `${badge("amber", "Not possible here")} ${b.codes === "mouse" ? "This setting takes a mouse button only." : "This setting takes a key on the keyboard only."}`; return; }
        code = c;
        note.innerHTML = pickNote(s, b, c);
        list.value = String(c);
        next.disabled = nameOf(c) === nowOn(b);
      };
      // Tab and Esc keep their work in the dialog; both are Skyrim's own menu keys anyway
      area.addEventListener("keydown", (e) => {
        if (e.key === "Escape" || e.key === "Tab") return;
        e.preventDefault(); e.stopPropagation();
        const c = keyOf(e);
        if (c) pick(c); else note.innerHTML = `<span class="muted">Skyrim does not know this key. Pick another one.</span>`;
      });
      area.addEventListener("keyup", (e) => { if (e.code === "PrintScreen") pick(183); if (e.key !== "Escape" && e.key !== "Tab") e.preventDefault(); });
      // the first left click only puts the area in focus
      let was = false;
      area.addEventListener("mousedown", (e) => { was = document.activeElement === area; if (e.button !== 0) { e.preventDefault(); area.focus(); if (BUTTON[e.button]) pick(BUTTON[e.button]); } });
      area.addEventListener("click", (e) => { area.focus(); if (e.detail && was && b.codes === "mouse") pick(256); });
      area.addEventListener("mouseup", (e) => { if (e.button > 2) e.preventDefault(); });
      area.addEventListener("contextmenu", (e) => e.preventDefault());
      if (allowed.has(264)) area.addEventListener("wheel", (e) => { if (document.activeElement !== area || !e.deltaY) return; e.preventDefault(); pick(e.deltaY < 0 ? 264 : 265); }, { passive: false });
      m.querySelectorAll("[data-key]").forEach((x) => x.addEventListener("click", () => pick(Number(x.dataset.key))));
      list.addEventListener("change", () => { if (list.value) pick(Number(list.value)); });
      area.focus();
    });
    return ok === "ok" ? code : null;
  }

  // Pick a key, then `hotkeys set SETTING --code N --json` (the preview), then on the user's yes the same line with
  // --apply and the host's token. A key someone took in between is refused by Concord itself. Resolves the ended job, or null.
  async function changeKey(ctx, setting, code) {
    const s = await load(ctx.adapter), b = s && rowsOf(s).find((x) => x.setting === setting);
    if (!b || !b.can_change || !canSet()) return null;
    const to = code || await pickKey(ctx, s, b);
    if (!to) return null;
    const base = ["hotkeys", "set", setting, "--code", String(to)];
    const r = await ctx.adapter.call(base.concat(["--json"])).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const p = (F.lastJson(r.stdout) || {}).preview;
    if (!p) { F.toast(`&#x2716; ${F.lineHtml(F.firstLine(r) || "Concord could not make the preview.")}`); return null; }
    const warn = (p.in_use || []).length || p.game_use;
    const ok = await ctx.openModal(`<h2 id="modal-title">${p.refusal ? `${esc(p.label)} stays on ${esc(p.from_name)}` : `Move ${esc(p.label)} from ${esc(p.from_name)} to ${esc(p.to_name)}?`}</h2>
      ${p.refusal ? `<div class="panel" role="alert">${badge("amber", "Not written")} ${esc(p.refusal)}</div>`
        : `${warn ? `<div class="panel small" role="alert">${(p.in_use || []).length ? `<div>${badge("amber", "In use")} ${esc(p.to_name)} is taken by ${p.in_use.map((x) => `<b>${esc(x)}</b>`).join(", ")}. Both would answer the same press.</div>` : ""}
          ${p.game_use ? `<div>${badge("amber", "Skyrim's own key")} The game uses ${esc(p.to_name)} for ${esc(p.game_use)} by default.</div>` : ""}</div>` : ""}
        <table data-preview><tbody>
          <tr><td>Mod</td><td>${esc(p.mod)}</td></tr>
          <tr><td>File</td><td class="mono">${esc(p.file)}</td></tr>
          <tr><td>Setting</td><td class="mono">${esc(p.key)}</td></tr>
          <tr><td>Old value</td><td><span class="mono">${esc(p.old_value == null ? "not set" : p.old_value)}</span> (${esc(p.from_name)})</td></tr>
          <tr><td>New value</td><td><span class="mono">${esc(p.new_value)}</span> (${esc(p.to_name)})</td></tr></tbody></table>
        <ul class="small">${p.in_overwrite ? `<li>Concord changes this one value in the file itself, in ${esc(p.target_mod)}. It keeps a copy of the file first.</li>
          <li>The new key works from the next game start.</li>` : `<li>Concord writes a copy of this file with only this value changed, into its own mod <b>${esc(p.target_mod)}</b>${p.base && p.base !== p.target_mod ? `. The copy comes from ${esc(p.base)}` : ""}.</li>
          <li>${esc(p.mod)}'s own files stay as they are.</li>
          <li>${p.mod_on ? "The new key works from the next game start." : `${esc(p.target_mod)} is not on in MO2 yet. The new key works after you turn it on.`}</li>`}
          ${(p.notes || []).map((t) => `<li>${esc(t)}</li>`).join("")}</ul>
        <p class="small muted">${closed(p)}</p>`}
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${p.refusal ? "Close" : "Cancel"}</button>${p.refusal ? "" : `<button class="btn primary" data-close="ok">${(p.in_use || []).length ? "Change it anyway" : "Change the key"}</button>`}</div>
      ${cmd(`hotkeys set "${setting}" --code ${to} --json` + (p.refusal ? "" : " · then --apply"))}`);
    if (ok !== "ok" || p.refusal) return null;
    const title = `Change key: ${p.label}`;
    const j = await F.write(ctx, title, base.concat(["--apply", "--json"]), { id: "hotkeys-set", label: `Writing ${p.label} to ${p.to_name}` });
    const w = F.lastJson(j && j.stdout) || {}, c = w.change;
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, title, j, {
      lines: c ? [`${c.mod}: ${c.label} is on ${c.to_name}, was ${c.from_name}.`].concat((w.read_back || []).map((l) => "read back: " + l)) : undefined,
      ledger: c && c.ledger_id,
      next: w.mod_on ? "The new key works from the next game start." : `One step is left. ${F.MO2_SHOW} and turn on <b>${esc(w.mod || p.target_mod)}</b>. The new key works from the next game start after that. Press Check again on this page once the mod is on.`,
      undo: "Keys you changed, on this page: Undo puts the old key back." });
    return j;
  }

  // SkyrimNet's files in MO2's Overwrite folder: MO2 may stay open for them
  const closed = (x) => x.in_overwrite ? "The game must be closed. MO2 may stay open." : "MO2 and the game must be closed.";

  // What an undo's preview says. code = something else wrote the file since: Concord undoes nothing without a yes to that,
  // and the code stands for the file as it is now
  function undoSaid(stdout) {
    const lines = String(stdout || "").split(/\r?\n/).filter((l) => l.trim()), run = lines.find((l) => /^\s+run it:/.test(l)) || "";
    const late = (/^\s+afterwards: (.+)$/.exec(lines.find((l) => /^\s+afterwards: /.test(l)) || "") || [])[1];
    return { said: lines.filter((l) => l !== run).map((l) => l.replace(/^\s*LOOK FIRST:\s*/, "").replace(/^\s+afterwards: /, "Afterwards: ")), after: late ? late[0].toUpperCase() + late.slice(1).replace(/\.?$/, ".") : null, code: (/ --changed ([0-9a-f]{12})(\s|$)/.exec(run) || [])[1] || null };
  }
  const SINCE = `<div class="panel small" role="alert">${badge("amber", "Look first")} The file has changed since. Read the last line below before you say yes.</div>`;

  // Undo one change: its own preview (`hotkeys undo ID`, a read), then --apply with the token
  async function undoKey(ctx, id, label, inOverwrite) {
    const r = await ctx.adapter.call(["hotkeys", "undo", id]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const { said, code, after } = undoSaid(r.stdout), can = r.exit_code === 0;
    const ok = await ctx.openModal(`<h2 id="modal-title">Undo the change of ${esc(label)}?</h2>
      ${can && code ? SINCE : ""}
      ${can ? `<ul class="small">${said.map((l) => `<li>${esc(l)}</li>`).join("")}</ul>` : `<div class="err" role="alert"><p class="small">${F.lineHtml(F.firstLine(r) || "Concord cannot undo this change.")}</p></div>`}
      <p class="small muted">Nothing is deleted. ${closed({ in_overwrite: inOverwrite })}</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>${can ? "Cancel" : "Close"}</button>${can ? `<button class="btn primary" data-close="ok">${code ? "Undo only this one" : "Undo it"}</button>` : ""}</div>
      ${cmd(`hotkeys undo ${id}` + (can ? " · then --apply" + (code ? " --changed " + code : "") : ""))}`);
    if (ok !== "ok" || !can) return null;
    const j = await F.write(ctx, `Undo: ${label}`, ["hotkeys", "undo", id, "--apply"].concat(code ? ["--changed", code] : []), { id: "hotkeys-set" });
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, `Undo: ${label}`, j, { next: after ? esc(after) : "The old key works from the next game start.", undo: "Change the key again on this page." });
    return j;
  }

  // a mod's update shipped a new settings file: Concord's copy is made again from it, with the same keys
  async function bringUp(ctx) {
    const s = await load(ctx.adapter), can = ((s && s.stale) || []).filter((x) => x.can_reapply);
    if (!can.length || !canSet()) return null;
    const ok = await ctx.openModal(`<h2 id="modal-title">Take over the new version?</h2>
      <p>Concord takes each mod's new settings file and puts your keys back in. The old copies go into Concord's backups.</p>
      <ul class="small">${can.map((x) => `<li><b>${esc(x.mod)}</b>: <span class="mono">${esc(x.file)}</span>, with ${(x.keys || []).map(esc).join(", ")}</li>`).join("")}</ul>
      <p class="small muted">MO2 and the game must be closed.</p>
      <div class="row" data-fs="jc-flex-end-mt-12px"><button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="ok">Bring up to date</button></div>
      ${cmd("hotkeys reapply --json · then --apply")}`);
    if (ok !== "ok") return null;
    const j = await F.write(ctx, "Bring your keys up to date", ["hotkeys", "reapply", "--apply", "--json"], { id: "hotkeys-set" });
    const w = F.lastJson(j && j.stdout) || {};
    if (F.ctx && F.ctx.rerender) F.ctx.rerender();
    await F.result(ctx, "Bring your keys up to date", j, { lines: w.files ? w.files.map((f) => "made again from the new version: " + f) : undefined, ledger: w.ledger_id,
      next: "The mod's new settings and your keys work from the next game start.", undo: "The old copies are in Concord's backups, in the folder hotkeys." });
    return j;
  }

  // the changes made so far; asked only while there is one or the hotkey mod is there (reading them starts concord.exe)
  async function changesOf(a, s) {
    if (!canSet() || !s.mod || !s.mod.there && !s.mod.changes) return null;
    const r = await a.call(["hotkeys", "changes", "--json"]).catch(() => null);
    return r && r.exit_code === 0 ? F.lastJson(r.stdout) : null;
  }

  // many buttons with one text: a screen reader hears whose key it is
  const named = (b) => `aria-label="${b.code || b.pending ? "Change key" : "Set a key"}: ${esc(b.mod)}, ${esc(b.label)}${b.code || b.pending ? ` (${esc(nowOn(b))})` : ""}"`;

  // for a row with a verdict: the wait note, then Change key or the text to copy
  function button(b, mod) {
    if (!canSet()) return "";
    const wait = b.pending ? `<div class="small">${badge("amber", "Waiting")} It moves to <b class="mono">${esc(b.pending)}</b> once ${esc(mod || "Concord - Hotkeys")} is on in MO2.</div>` : "";
    return wait + (b.verdict === "here" ? `<button class="btn" data-hk-change="${esc(b.setting)}" ${named(b)}>${b.code || b.pending ? "Change key" : "Set a key"}&hellip;</button>`
      : `<button class="btn ghost" data-act="copy" data-text="${esc(`${b.mod}, ${b.label}: ${b.verdict_do}`)}">&#x2398; Copy</button>`);
  }

  // under a binding: the button, or how to change it in the game
  function act(s, b0) {
    const b = b0.can_change === undefined ? rowsOf(s).find((x) => x.setting && x.setting === b0.setting && x.label === b0.label) : b0;
    if (!b || !canSet()) return "";
    if (b.verdict) return (b.verdict === "here" ? "" : `<div class="small">${badge("grey", b.verdict_name)} ${esc(b.verdict_do)}</div>`) + button(b, (s.mod || {}).name);
    const wait = b.pending ? `<div class="small">${badge("amber", "Waiting")} It moves to <b class="mono">${esc(b.pending)}</b> once ${esc((s.mod || {}).name || "Concord - Hotkeys")} is on in MO2.</div>` : "";
    if (b.can_change && !b.blocked) return `${wait}<button class="btn" data-hk-change="${esc(b.setting)}" ${named(b)}>Change key&hellip;</button>`;
    return `<div class="small">${esc(b.blocked || b.how)}</div><button class="btn ghost" data-act="copy" data-text="${esc(b.blocked || `${b.mod}, ${b.label}: ${b.how}`)}">&#x2398; Copy</button>
      ${b.blocked ? "" : `<details class="small muted"><summary>Why not from here?</summary>${esc(b.why)}</details>`}`;
  }

  function changesPanel(s, ch) {
    const on = ch && ch.changes.filter((x) => !x.outcome) || [];
    const stale = s.stale || [], can = stale.some((x) => x.can_reapply);
    return `${stale.length && canSet() ? `<div class="panel" role="alert" data-part="hk-stale"><h3>${plural(stale.length, "mod", "mods")} changed since you set a key</h3>
        <ul class="small">${stale.map((x) => `<li><b>${esc(x.mod)}</b> (<span class="mono">${esc(x.file)}</span>, ${(x.keys || []).map(esc).join(", ")}): ${esc(x.why)}</li>`).join("")}</ul>
        ${can ? `<button class="btn primary" data-hk-reapply>Bring up to date&hellip;</button>` : ""}</div>` : ""}
      ${on.length ? `<div class="panel" data-part="hk-changes"><h3>Keys you changed</h3>
        ${ch.mod_on || on.every((x) => x.in_overwrite) ? "" : `<p class="small">${badge("amber", "Not on yet")} Turn on <b>${esc(ch.mod)}</b> in MO2. Until then the old keys stay.</p>`}
        <table><tbody>${on.map((x) => `<tr><td>${esc(x.mod)}: ${esc(x.label)}<div class="small muted mono">${esc(x.file)}</div></td><td class="mono">${esc(x.from_name)} &#x2192; ${esc(x.to_name)}</td>
          <td>${x.ledger_id ? `<a class="small" href="#history/entry/${encodeURIComponent(x.ledger_id)}" data-ledger-link="${esc(x.ledger_id)}">In History</a>` : ""}</td>
          <td>${x.can_undo ? `<button class="btn ghost" data-hk-undo="${esc(x.id)}"${x.in_overwrite ? " data-overwrite" : ""} data-label="${esc(x.label)}">Undo&hellip;</button>` : `<span class="small muted">No undo: ${esc(x.why)}</span>`}</td></tr>`).join("")}</tbody></table>${cmd("hotkeys changes · hotkeys undo ID")}</div>` : ""}`;
  }

  // every binding, not only the shared keys
  const allPanel = (s) => !s.all || !s.all.length ? "" : `<details class="item" data-part="hk-all"><summary><span class="t">All ${plural(s.all.length, "key binding")}</span></summary><div class="body"><table>
      <thead><tr><th>Key</th><th>Used by</th>${canSet() ? "<th>Change it</th>" : ""}</tr></thead><tbody>${s.all.map((b) => `<tr><td><b class="mono">${esc(b.key_name)}</b></td>
        <td>${esc(b.mod)}: ${esc(b.label)}<div class="small muted">${where(b)}</div></td>${canSet() ? `<td>${act(s, b)}</td>` : ""}</tr>`).join("")}</tbody></table></div></details>`;

  async function view(ctx) {
    const s = await load(ctx.adapter);
    const what = `<p>Every key binding your MCM menus and config files show, including what the game itself uses.</p>`;
    const why = `<p>Two mods on one key means one of them never gets the press, or both fire at once.</p>`;
    if (!s) return F.detail({ title: "Hotkeys", steps: STEPS, what, why, todo: "<p>Press Check again. Concord reads your mods' settings, then the keys from your MCM menus and config files.</p>",
      body: `<div class="panel"><h3>Not read yet</h3>${notDone()}<p class="muted">Concord has not read your hotkeys for this list yet.</p>${F.steward ? F.steward.runButton("Hotkeys", STEPS, "Read them now", { primary: true }) : ""}</div>` });
    const set = canSet() && !!s.all, ch = await changesOf(ctx.adapter, s);
    const r = real(s), apart = s.clashes.filter((c) => c.state === "apart");
    const whyOf = (c) => c.bindings.map((b) => b.why).filter(Boolean)[0];
    const noMcm = s.sources && s.sources.mcm_menus === false;
    // one line per mod: what it does and the button; where the key is kept, and how it is changed in the game, one click away
    // (bug report of 25 Dec: "i find the hotkey screen layout to confusing to be useful")
    const use = (b) => {
      const a = act(s, b), here = /data-hk-change=/.test(a);
      return `<div class="hk-use"><div>${esc(b.mod)}: ${esc(b.label)}${b.context && b.context !== "always" ? ` <span class="small muted">(${esc(CONTEXT[b.context] || b.context)})</span>` : ""}${b.user_set ? ` ${badge("grey", "set by you")}` : ""}
        <details class="small muted"><summary>${here || !a ? "Where it is set" : "Where to change it"}</summary>${where(b)}${here ? "" : a}</details></div>${here ? `<div>${a}</div>` : ""}</div>`;
    };
    const row = (c) => `<tr><td><b class="mono">${esc(c.key_name)}</b></td><td>${c.bindings.map(use).join("")}${whyOf(c) ? `<div class="small muted">${c.probably ? "Probably no clash: " : ""}${esc(whyOf(c))}</div>` : ""}</td></tr>`;
    const table = (cs) => `<table class="hk-shared"><thead><tr><th>Key</th><th>Used by</th></tr></thead><tbody>${cs.map(row).join("")}</tbody></table>`;
    const sure = r.filter((c) => c.state === "clash"), maybe = r.filter((c) => c.state !== "clash");
    const fold = (part, title, cs, say, open) => !cs.length ? "" : `<details class="item" data-part="${part}"${open ? " open" : ""}><summary><span class="t">${title}</span></summary><div class="body"><p class="small muted">${say}</p>${table(cs)}</div></details>`;
    const copy = `Hotkeys (Concord): ${s.bindings} bindings on ${s.keys} keys.\n` + r.map((c) => `- ${c.key_name}: ${c.bindings.map((b) => b.mod + " (" + b.label + ")").join(" / ")} [${STATE[c.state][1]}]`).join("\n");
    return F.detail({ title: "Hotkeys", steps: STEPS, report: "state\\hotkeys.md", copy, what, why,
      todo: `<p>${!some(s) ? "Nothing to change here. Did you add a mod with a hotkey since? Then press Check again."
        : !r.length ? `No key clashes, so no key has to change.${set ? ` To change one anyway, open the list ${F.hotkeys.has(s) ? "Find a mod or a key" : "of all key bindings"} below.` : ""}`
        : (sure.length ? "" : "Try the keys below in the game first. If one does two things: ") + (set ? "Press Change key next to one of the mods on it and pick a free key. No button there? Open the line below that mod: it says how to change the key."
          : "Change one of the mods in its MCM menu. The free keys below show what is left.")}</p>`,
      body: `${notDone()}${noMcm ? `<div class="panel small" role="status">${F.noHcBadge()} Only the keys from config files are here. The keys set in MCM menus need houseCARL to read the menus. ${F.needsHouseCarl()}</div>` : ""}
      ${changesPanel(s, ch)}
      <div class="panel" data-part="hk-clash"><h3>${sure.length ? plural(sure.length, "key does two things", "keys do two things") : maybe.length ? "No key surely does two things" : some(s) ? "No clashes" : "No hotkeys found"}</h3>
        ${sure.length ? `<p class="small muted">${STATE.clash[2]} ${sure.some((c) => c.bindings.length > 2) ? "Leave one mod on the key and give the others another one." : "Give one of the two mods another key."}</p>${table(sure)}` : maybe.length ? `<p class="muted">Concord is not sure about ${plural(maybe.length, "key", "keys")}: see below.</p>` : `<p class="muted">${some(s) ? CALM : NONE}</p>`}
        ${s.counted_here ? `<p class="small muted" data-fs="mt-8px">This Concord writes no verdicts yet, so every shared key shows as not sure. The full report has Concord's reading of each one.</p>` : ""}</div>
      ${fold("hk-maybe", plural(maybe.length, "key to try in the game", "keys to try in the game"), maybe, "More than one mod uses the key. Concord could not prove that they work at the same moment. Does the key do what you want? Then leave it.", !sure.length && maybe.length < 6)}
      ${F.hotkeys.has(s) ? F.hotkeys.freePanel(s) : ""}
      ${F.hotkeys.has(s) ? F.hotkeys.panel(s) : `${allPanel(s)}
      <div class="panel small">${s.free ? `<b>Free keys:</b> ${s.free.slice(0, 40).map((k) => esc(k.key_name)).join(", ")}${s.free.length > 40 ? " &hellip;" : ""}` : `<span class="muted">The free keys are listed in the full report.</span>`}</div>`}
      ${fold("hk-apart", plural(apart.length, "shared key that is no clash", "shared keys that are no clash"), apart, STATE.apart[2])}` });
  }

  // a disabled button loses the keyboard's place: it comes back here, or to the same button of the page drawn again
  const busy = (fn) => async (b) => { if (b.disabled) return; b.disabled = true; try { await fn(); } finally {
    if (b.isConnected) b.disabled = false;
    const at = document.activeElement, same = b.isConnected ? b : [...document.querySelectorAll("[data-hk-change]")].find((x) => x.dataset.hkChange === b.dataset.hkChange);
    if (same && (!at || at === document.body || at.id === "main")) same.focus({ preventScroll: true });
  } };
  const wireChange = (root, ctx) => root.querySelectorAll("[data-hk-change]").forEach((b) => b.addEventListener("click", () => busy(() => changeKey(ctx, b.dataset.hkChange))(b)));

  // the page is drawn again after each change: what the player opened stays open
  const folds = {};
  const keepFolds = (root) => root.querySelectorAll("details.item[data-part]").forEach((d) => {
    if (folds[d.dataset.part] != null) d.open = folds[d.dataset.part];
    d.querySelector("summary").addEventListener("click", () => { folds[d.dataset.part] = !d.open; });
  });

  F.pages.push({ route: /^card\/hotkeys(\/|$)/, render: view,
    bind(root, ctx) {
      keepFolds(root);
      wireChange(root, ctx);
      F.hotkeys.bindKeys(root, ctx);
      root.querySelectorAll("[data-hk-undo]").forEach((b) => b.addEventListener("click", () => busy(() => undoKey(ctx, b.dataset.hkUndo, b.dataset.label, b.hasAttribute("data-overwrite")))(b)));
      root.querySelectorAll("[data-hk-reapply]").forEach((b) => b.addEventListener("click", () => busy(() => bringUp(ctx))(b)));
    }
  });
  F.hotkeys = { fromList, load, changeKey, undoKey, undoSaid, SINCE, bringUp, KEYS, keyOf, nameOf, where, takes, pickNote, rowsOf, button, wireChange, NAMED: KEYS.concat(MOUSE, WHEEL, PAD) };
})(window.Concord);
