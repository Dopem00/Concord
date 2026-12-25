// Hotkeys: every key with its verdict, how it can be changed (lane keys022). Reads what `concord hotkeys` writes into
// state\hotkeys-summary.json: "all" (the keys in use) and "more" (keys that are not set, or whose number no file says). The
// search follows Concord.Core.Decide.HotkeyFind, so the page and `concord hotkeys --find` give the same answer.
window.Concord = window.Concord || {};
(function (C) {
  const F = C.full, H = F.hotkeys;
  const { esc, n, badge, plural } = C.util;

  const TONE = { here: "green", helper: "amber", "in-game": "grey", fixed: "grey", unsure: "amber" };
  const ORDER = ["here", "helper", "in-game", "fixed", "unsure"];
  const MEANS = {
    here: "Concord changes the mod's file while the game and MO2 are closed.",
    helper: "The key sits in a menu of the running game. Concord Companion can set it there, or you do it by hand.",
    "in-game": "Skyrim's own controls, or a mod with its own window. You change it there.",
    fixed: "The key is written into the mod. No setting changes it.",
    unsure: "Concord found the key, but not what reads it. Each row says what is missing."
  };
  const PAGE = 40;
  const st = { verdict: "", text: "", max: PAGE };   // kept while the window is open, so a changed key does not reset the search

  let last = null;   // the summary the page on screen shows

  const has = (s) => H.rowsOf(s).some((b) => b.verdict);

  // "F7", "num 8", "left shift", "65": the key's code, or null when the words are no key
  const flat = (t) => t.trim().toLowerCase().replace(/[ _]/g, "");
  const ALIAS = { return: "enter", shift: "lshift", ctrl: "lctrl", alt: "lalt", spacebar: "space", del: "delete", ins: "insert", pgup: "pageup", pgdn: "pagedown", pgdown: "pagedown",
    tilde: "`", "~": "`", backtick: "`", minus: "-", equals: "=", comma: ",", period: ".", slash: "/", backslash: "\\", semicolon: ";", apostrophe: "'", leftmouse: "mouseleft", rightmouse: "mouseright", middlemouse: "mousemiddle" };
  function codeOf(text) {
    let t = flat(text);
    if (!t) return null;
    const named = (x) => (H.NAMED.find((k) => flat(k[1]) === x) || [null])[0];
    if (t === "esc" || t === "escape") return 1;
    if (named(t)) return named(t);
    if (t.startsWith("numpad")) t = "num" + t.slice(6);
    t = t.replace("control", "ctrl");
    const side = t.startsWith("left") ? named("l" + t.slice(4)) : t.startsWith("right") ? named("r" + t.slice(5)) : null;
    return side || named(ALIAS[t] || t) || (/^\d{2,}$/.test(t) ? Number(t) : null);
  }

  function matches(s, verdict, text) {
    const t = (text || "").trim().toLowerCase(), code = codeOf(t);
    return H.rowsOf(s).filter((b) => (!verdict || b.verdict === verdict) && (!t || (code ? b.code === code
      : [b.mod, b.label, b.where, b.setting, b.key_name, b.pending].some((x) => x && String(x).toLowerCase().includes(t)))));
  }

  const keyCell = (b) => b.code ? `<b class="mono">${esc(b.key_name)}</b><div class="small muted">code ${b.code}</div>` : `<span class="muted">${esc(b.key_name)}</span>`;

  // why, what to do, when it counts; then the button, or the text to copy
  const how = (s, b) => `${badge(TONE[b.verdict] || "grey", b.verdict_name)}<div class="small">${esc(b.verdict_why)}</div><div class="small"><b>What to do:</b> ${esc(b.verdict_do)}</div>
      ${b.verdict_when ? `<div class="small muted">When it counts: ${esc(b.verdict_when)}</div>` : ""}
      ${b.see ? `<button type="button" class="btn ghost" data-hk-see="${esc(b.see)}">Show the menu's key</button>` : ""}${H.button(b, (s.mod || {}).name)}`;

  function list(s) {
    const rows = matches(s, st.verdict, st.text), t = st.text.trim(), code = codeOf(t);
    if (!rows.length) {
      const all = st.verdict ? matches(s, "", t) : [], free = code && (s.free || []).find((k) => k.code === code);
      return `<p role="status" data-part="hk-none">${all.length ? `Nothing here with this answer. ${plural(all.length, "key fits", "keys fit")} the search under All.`
        : code ? `<b class="mono">${esc(H.nameOf(code))}</b> (code ${code}): no mod Concord can read uses it.${free && free.game ? ` Skyrim uses it for ${esc(free.game)} by default.` : ""}`
        : t ? `No key fits "${esc(t)}".` : "No key has this answer."}</p>`;
    }
    const left = rows.length - st.max;
    return `<p class="small muted" role="status">${plural(rows.length, "key")}.${st.verdict ? ` ${MEANS[st.verdict]}` : ""}</p>
      <div class="hk-table"><table><thead><tr><th>Key</th><th>Used by</th><th>How to change it</th></tr></thead><tbody>${rows.slice(0, st.max).map((b) => `<tr data-hk-row="${esc(b.setting)}"><td>${keyCell(b)}</td>
        <td>${esc(b.mod)}: ${esc(b.label)}<div class="small muted">${H.where(b)}</div></td><td>${how(s, b)}</td></tr>`).join("")}</tbody></table></div>
      ${left > 0 ? `<button type="button" class="btn" data-hk-more>Show ${n(Math.min(left, PAGE))} more (${n(left)} left)</button>` : ""}`;
  }

  const chips = (s) => [["", "All"]].concat(ORDER.map((v) => [v, (H.rowsOf(s).find((b) => b.verdict === v) || {}).verdict_name])).filter((c) => c[1])
    .map(([v, name]) => `<button type="button" class="btn${st.verdict === v ? "" : " ghost"}" data-hk-verdict="${v}" aria-pressed="${st.verdict === v}">${esc(name)} (${n(matches(s, v, "").length)})</button>`).join("");

  const panel = (s) => (last = s, `<details class="item" data-part="hk-keys"${st.text || st.verdict ? " open" : ""}><summary><span class="t">Find a mod or a key, and change it (${n(H.rowsOf(s).length)})</span></summary><div class="body">
      <p class="small"><label>Find a mod or a key: <input type="text" data-hk-find value="${esc(st.text)}" placeholder="F7, or part of a mod's name" autocomplete="off" spellcheck="false"></label></p>
      <div class="keychips" role="group" aria-label="Show keys by how they can be changed">${chips(s)}</div>
      <div data-hk-list>${list(s)}</div>
      ${s.not_known ? `<p class="small muted">${plural(s.not_known, "key is", "keys are")} on a number that only the save game or a script knows. Concord lists them without a key.</p>` : ""}</div></details>`);

  function bind(root, ctx) {
    const p = root.querySelector('[data-part="hk-keys"]'), s = last;
    if (!p) return;
    const box = p.querySelector("[data-hk-list]"), find = p.querySelector("[data-hk-find]");
    const wire = () => {
      box.querySelectorAll("[data-hk-see]").forEach((b) => b.addEventListener("click", () => { st.verdict = ""; st.text = find.value = b.dataset.hkSee; show(); find.focus(); }));
      box.querySelectorAll("[data-hk-more]").forEach((b) => b.addEventListener("click", () => {
        const at = st.max;
        st.max += PAGE;
        show(true);
        const next = box.querySelectorAll("tbody tr")[at];
        if (next) { next.tabIndex = -1; next.focus(); }
      }));
    };
    function show(keep) {
      if (!keep) st.max = PAGE;
      box.innerHTML = list(s);
      p.querySelectorAll("[data-hk-verdict]").forEach((b) => { const on = b.dataset.hkVerdict === st.verdict; b.classList.toggle("ghost", !on); b.setAttribute("aria-pressed", String(on)); });
      H.wireChange(box, ctx);
      wire();
    }
    find.addEventListener("input", () => { st.text = find.value; show(); });
    p.querySelectorAll("[data-hk-verdict]").forEach((b) => b.addEventListener("click", () => { st.verdict = b.dataset.hkVerdict; show(); }));
    wire();
  }

  // the free keys by name; the ones Skyrim itself uses, and the codes a mod's ini file asks for, one click away
  const chip = (k, more) => `<span class="chip"><b class="mono">${esc(k.key_name)}</b>${more ? ` <span class="muted">${more}</span>` : ""}</span>`;
  const freePanel = (s) => {
    if (!s.free) return "";
    const own = s.free.filter((k) => k.game), free = s.free.filter((k) => !k.game);
    return `<div class="panel small" data-part="hk-free"><h3>${free.length ? plural(free.length, "free key") : "No free key"}</h3>
      ${free.length ? `<div class="keychips">${free.map((k) => chip(k)).join("")}</div>` : `<p class="muted">Every key is in use, by a mod or by Skyrim itself.</p>`}
      ${own.length ? `<p class="mt10">No mod uses these, but Skyrim does:</p><div class="keychips">${own.map((k) => chip(k, esc(k.game))).join("")}</div>` : ""}
      ${s.not_known ? `<p class="muted">Concord cannot read the number of ${plural(s.not_known, "key")}. One of these may be taken, so try it in the game.</p>` : ""}
      ${s.free.length ? `<details class="muted"><summary>The codes of these keys, for a mod's ini file</summary><p>${s.free.map((k) => `<b class="mono">${esc(k.key_name)}</b> <span class="muted">code ${k.code}</span>`).join(", ")}</p></details>` : ""}</div>`;
  };

  Object.assign(H, { has, codeOf, matches, how, panel, freePanel, bindKeys: bind, search: st });
})(window.Concord);
