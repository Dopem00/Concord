// Find patches (0.2.3, lane nexus1): the user picks two or more mods of the list and Concord looks for patches between them.
// - `patches find MOD MOD ...` looks on this PC first, then on Nexus (the Internet question comes first) and writes
//   state\find-patches.json. Its order is kept: what needs no download comes first, doubtful finds last and folded.
// - The names are MO2's own list (F.mo2Lists), so what is picked is always a mod of this list.
// - A file's link opens its page in the user's browser. Concord downloads, installs and turns on nothing here.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, cmd, plural, ext, day, $, $$ } = C.util;
  const FILE = "state\\find-patches.json";
  const MAX = 5, SHOWN = 8;
  const SURE = { sure: ["green", "Sure"], likely: ["amber", "Likely"], doubtful: ["grey", "Doubtful"] };
  const HAVE = { on: ["green", "Installed and on"], off: ["amber", "Installed, turned off"], newer: ["amber", "You have an older file"], other: ["amber", "You have another file of this page"] };
  const GAME = { fits: ["green", "For your game version"], other: ["red", "For another game version"] };
  // picked: null = nothing picked yet, so the last answer's mods are shown
  const S = { picked: null, find: "", busy: false, error: "" };
  let age = 0;   // up by one when another list is picked: an answer from before it is dropped
  F.forgets.push(() => { age++; Object.assign(S, { picked: null, find: "", busy: false, error: "" }); });

  const load = (a) => a.read(FILE).catch(() => null);
  const size = (kb) => kb >= 1024 ? `${(kb / 1024).toFixed(1)} MB` : `${kb} KB`;
  // a file has a day only, no hour
  const fileDay = (d) => new Date(`${d}T12:00:00`).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
  const same = (a, b) => a.length === b.length && a.every((x) => b.includes(x));
  const and = (names) => names.length < 2 ? names.join("") : `${names.slice(0, -1).join(", ")} and ${names[names.length - 1]}`;

  function chipsHtml(picked) {
    return picked.length ? `<div class="row fp-gap" data-part="fp-picked">${picked.map((x) => `<span class="chip">${esc(x)} <button class="btn ghost fp-x" data-fp-drop="${esc(x)}" aria-label="Take ${esc(x)} out">&#x2715;</button></span>`).join("")}</div>` : "";
  }

  // what the search box finds, without the mods that are picked already
  function hitsHtml(lists, find, picked) {
    const q = String(find || "").trim().toLowerCase();
    if (!q) return "";
    if (!lists) return `<p class="small">Concord could not read your mods. Open Mods on or off to see why.</p>`;
    if (picked.length >= MAX) return `<p class="small">${MAX} mods are the most for one search. Take one out first.</p>`;
    const hits = F.bestFirst(lists.mods.filter((x) => x.name.toLowerCase().includes(q) && !picked.includes(x.name)), q, (x) => x.name);
    if (!hits.length) return `<p class="small muted">No other mod of your list has this in its name.</p>`;
    return `<ul class="fx-list">${hits.slice(0, SHOWN).map((x) => `<li>${x.on ? badge("green", "On") : badge("grey", "Off")} <button class="btn ghost" data-fp-add="${esc(x.name)}">${esc(x.name)}</button></li>`).join("")}</ul>
      ${hits.length > SHOWN ? `<p class="small muted">${plural(hits.length - SHOWN, "more mod")}. Type more of the name.</p>` : ""}`;
  }

  function pickHtml(lists, picked, r) {
    const answered = r && same(picked, r.mods.map((m) => m.name));
    return `<div class="panel" data-part="fp-pick"><label for="fp-find"><b>Which mods should work together?</b></label>
      <div class="row fp-gap"><input id="fp-find" type="search" size="34" autocomplete="off" value="${esc(S.find)}" placeholder="type a part of a mod's name"></div>
      <div data-part="fp-hits" aria-live="polite">${hitsHtml(lists, S.find, picked)}</div>
      ${chipsHtml(picked)}
      <div class="row fp-gap"><button class="btn primary" data-fp-go="${answered ? "again" : "first"}"${picked.length < 2 || S.busy ? " disabled" : ""}>${S.busy ? "Looking for patches..." : answered ? "Look again" : "Find patches"}</button>
        <span class="small muted">${S.busy ? "If Concord asks Nexus, this takes about a minute, because it asks slowly. The page fills in when it ends." : picked.length < 2 ? `Pick ${picked.length ? "one more mod" : "two or more mods"}.` : ""}</span></div>
      ${S.error ? `<p class="small" role="alert">&#x2716; ${esc(S.error)}</p>` : ""}
      ${picked.length > 1 ? cmd("patches find " + picked.map((x) => `"${x}"`).join(" ")) : ""}</div>`;
  }

  function foundHtml(f) {
    const [tone, word] = SURE[f.sure] || ["grey", f.sure];
    const have = HAVE[f.state] || (f.where === "download" ? ["amber", "Downloaded, not installed"] : null), game = GAME[f.game];
    const about = [f.version ? `version ${f.version}` : "", f.date ? fileDay(f.date) : "", f.author ? `by ${f.author}` : "", f.size ? size(f.size) : ""].filter(Boolean).join(", ");
    return `<div class="panel" data-part="fp-found" data-sure="${esc(f.sure)}"><h3>${esc(f.name)}</h3>
      <p>${badge(tone, word)} ${have ? badge(have[0], have[1]) : ""} ${game ? badge(game[0], game[1]) : ""}</p>
      <p class="small muted">${esc(about)}${f.page_name && f.page_name !== f.name ? `${about ? ". " : ""}On the page ${esc(f.page_name)}` : ""}</p>
      <p><b>For:</b> ${esc(and(f.for || []))}<br><b>Why it is here:</b> ${esc(f.why)}${f.doubt ? `<br><b>Doubt:</b> ${esc(f.doubt)}` : ""}</p>
      <p class="small">${esc([f.state_say, f.game_say].filter(Boolean).join(" "))}</p>
      <div class="row">${f.state === "off" ? `<a class="btn" href="#full/switch">Go to Mods on or off</a>` : ""}${f.page ? ext(f.page, "Open the file's page") : ""}</div></div>`;
  }

  // why Nexus has no part in this answer, and what to do about it
  function nexusHtml(r, internet) {
    if (r.nexus === "silent") return `<p>&#x26A0; Nexus did not answer. ${r.asked ? "These are the answers Concord saved before. " : ""}Try again later.</p>`;
    if (r.nexus !== "no" && r.nexus !== "ask") return "";
    const saved = r.asked ? "Concord used the answers it saved before." : "Concord looked on this PC only.";
    return internet === "never" ? `<p>Nexus was not asked, because Internet is set to Never. ${saved} <a href="#settings">Open Settings</a></p>`
      : `<p>Nexus was not asked this time. ${saved} To ask Nexus, search again and say yes.</p>`;
  }

  function resultHtml(r, picked, internet) {
    if (!r) return "";
    const mods = r.mods.map((m) => m.name), good = r.found.filter((f) => f.sure !== "doubtful"), rest = r.found.filter((f) => f.sure === "doubtful");
    const lines = (list) => `<ul class="small">${list.map((x) => `<li>${esc(x)}</li>`).join("")}</ul>`;
    return `<div data-part="fp-result"><h2>${esc(r.say)}</h2>
      ${same(picked, mods) ? "" : `<p>This is the last answer, for ${esc(and(mods))}. Press "Find patches" for the mods you picked now.</p>`}
      <p class="small muted">Looked on this PC ${esc(day(r.taken))}.${r.asked ? ` Nexus answers from ${esc(day(r.asked))}.` : ""}</p>
      ${nexusHtml(r, internet)}
      ${good.map(foundHtml).join("")}
      ${rest.length ? `<details class="item" data-part="fp-doubtful"${good.length ? "" : " open"}><summary><span class="t">${plural(rest.length, "doubtful find")}</span></summary>
        <div class="body"><p>These may have nothing to do with your mods. Read the page before you use one.</p>${rest.map(foundHtml).join("")}</div></details>` : ""}
      <details class="item" data-part="fp-searched"${r.found.length ? "" : " open"}><summary><span class="t">What was searched</span></summary>
        <div class="body">${lines(r.searched || [])}${(r.not_searched || []).length ? `<p><b>Not searched</b></p>${lines(r.not_searched)}` : ""}</div></details></div>`;
  }

  const pickedOf = (r) => S.picked || (r ? r.mods.map((m) => m.name) : []);

  async function render(ctx) {
    const a = ctx.adapter;
    const [r, lists, set] = await Promise.all([load(a), F.mo2Lists(a).catch(() => null), a.settings().catch(() => ({}))]);
    const picked = pickedOf(r);
    return F.detail({ title: "Find patches",
      what: "<p>A patch is a small file that makes two mods work together. Pick two or more mods, and Concord looks for patches between them: on this PC first, then on Nexus.</p>",
      why: "<p>Two mods that change the same thing can undo each other. A patch often exists already, sometimes on your own PC, turned off.</p>",
      todo: "<p>Pick the mods and press Find patches. Read why a file is listed, then get it on its page. Concord downloads nothing and turns nothing on.</p>",
      body: pickHtml(lists, picked, r) + resultHtml(r, picked, (set || {}).internet) });
  }

  // still on the page (asking Nexus takes a while), and no dialog open
  const here = () => /^#full\/findpatches/.test(location.hash) && !document.querySelector("#scrim.on");

  async function go(ctx, picked, again) {
    if (S.busy || picked.length < 2) return;
    const was = age, draw = async () => { if (ctx.rerender && F.findPatches.here()) await ctx.rerender(); };
    S.busy = true;
    S.error = "";
    try {
      const args = ["patches", "find"].concat(picked, again ? ["--refresh"] : []);
      const id = await F.start(ctx, { title: "Find patches", steps: [{ id: "find-patches", label: "Looking for patches between your mods", args }] });
      if (!id) return;
      S.picked = picked;
      await draw();
      const j = await F.ended(ctx, id);
      if (was !== age) return;
      if (j.state !== "done") S.error = j.state === "stopped" ? "The search was stopped." : (j.error && j.error.first_line) || "Concord could not look for patches.";
    } finally {
      if (was === age) { S.busy = false; await draw(); }
    }
  }

  function bind(root, ctx) {
    const box = $("#fp-find", root), hits = $('[data-part="fp-hits"]', root);
    if (!box) return;
    const now = async () => pickedOf(await load(ctx.adapter));
    const put = async (list) => {
      Object.assign(S, { picked: list, find: "", error: "" });
      await ctx.rerender();
      const b = document.getElementById("fp-find");
      if (b) b.focus();
    };
    box.addEventListener("input", async () => {
      S.find = box.value;
      const [lists, picked] = await Promise.all([F.mo2Lists(ctx.adapter).catch(() => null), now()]);
      if (hits.isConnected && S.find === box.value) hits.innerHTML = hitsHtml(lists, S.find, picked);
    });
    // Enter takes the first mod of the list
    box.addEventListener("keydown", (e) => { const b = e.key === "Enter" && $("[data-fp-add]", hits); if (b) { e.preventDefault(); b.click(); } });
    hits.addEventListener("click", async (e) => { const b = e.target.closest("[data-fp-add]"); if (b) await put((await now()).concat(b.dataset.fpAdd)); });
    $$("[data-fp-drop]", root).forEach((b) => b.addEventListener("click", async () => put((await now()).filter((x) => x !== b.dataset.fpDrop))));
    $$("[data-fp-go]", root).forEach((b) => b.addEventListener("click", async () => {
      if (b.disabled) return;
      b.disabled = true;
      try { await go(ctx, await now(), b.dataset.fpGo === "again"); } finally { if (b.isConnected) b.disabled = false; }
    }));
  }

  F.findPatches = { here, go, hitsHtml, resultHtml, state: S };
  F.pages.push({ route: /^full\/findpatches/, render, bind });
})(window.Concord);
