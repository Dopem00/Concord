// The setup wizard (DESIGN 4.1, 10.1, 11): Welcome -> How you use it -> Find MO2 -> Pick the profile -> Get ready ->
// First check -> Checking (handed to web A's Running page). Routes: #setup, #setup/mode, #setup/mo2, #setup/profile,
// #setup/ready, #setup/first, #setup/checking/<job>. The picks travel in sessionStorage until the workspace exists;
// the mode and the AI apps picked are the window's own settings (M24).
window.Concord = window.Concord || {};
(function (C) {
  const { esc, n, badge, cmd, ext, $, $$ } = C.util;
  const B = C.B;
  const STEPS = [["welcome", "Welcome"], ["mode", "How you use it"], ["mo2", "Find MO2"], ["profile", "Pick the profile"], ["ready", "Get ready"], ["first", "First check"], ["checking", "Checking"]];
  const KEY = "concord.setup";
  const pick = () => { try { return JSON.parse(sessionStorage.getItem(KEY)) || {}; } catch { return {}; } };
  const keep = (o) => sessionStorage.setItem(KEY, JSON.stringify({ ...pick(), ...o }));

  // the way out of the wizard when a list is set up and it was opened from another page (Settings' Change..., Open the
  // checklist, another MO2; Run a test's Get ready): the page it came from, kept while the steps change (review C22). This
  // file loads before main.js, so its hashchange runs before the router draws the step.
  const FROM = "concord.setup.from";
  const route = (url) => String(url || "").split("#")[1] || "";
  window.addEventListener("hashchange", (e) => {
    if (!e.newURL || !/^setup(\/|$)/.test(route(e.newURL))) return;
    const old = route(e.oldURL);
    if (old && !/^setup(\/|$)/.test(old)) sessionStorage.setItem(FROM, old);
  });
  function leave() {
    const from = sessionStorage.getItem(FROM);
    if (!from || !(C.app && C.app.info && C.app.info.workspace)) return "";
    const settings = /^settings(\/|$)/.test(from);
    return `<div class="row" data-part="wiz-return"><a class="btn ghost" href="#${esc(from)}" data-wiz-leave>&#x2190; ${settings ? "Back to Settings" : "Back to where you were"}</a></div>`;
  }
  document.addEventListener("click", (e) => { if (e.target.closest && e.target.closest("[data-wiz-leave]")) sessionStorage.removeItem(FROM); });

  // nav = the step's Back/Next row: frame() draws it last and marks it .wiz-nav, so the sticky bottom bar never depends on
  // which .row happens to come last in the step (Grok p346 check 2)
  function frame(step, body, nav) {
    const at = STEPS.findIndex(([id]) => id === step);
    return `<div class="wizard">${leave()}
      <div class="steps" aria-label="Setup steps">${STEPS.map(([, t], k) => `<div class="${k < at ? "done" : k === at ? "on" : ""}"${k === at ? ' aria-current="step"' : ""}>${k + 1}. ${t}</div>`).join("")}</div>
      ${body}${nav != null ? `<div class="row wiz-nav" data-part="wiz-nav">${nav}</div>` : ""}</div>`;
  }
  const back = (to) => `<a class="btn ghost" href="#setup/${to}">&#x2190; Back</a>`;

  // ---------- 1. Welcome ----------
  function welcome() {
    return frame("welcome", `
      <div class="hero"><img src="img/concord-mark.png" alt="Concord logo"><div><h1>Concord</h1><div class="tag">The whole picture of your Skyrim modlist, in plain words</div></div></div>
      <p class="b-lead">Concord reads your whole MO2 list: every mod, plugin, SKSE plugin, crash log and save. Then it tells you in plain words what is wrong, which mod is behind it and what to do about it. If a fix mod exists for a crash you have, it names that fix first.</p>
      <div class="grid2 b-promises">
        <div class="panel"><h3>&#x2714; Safe by default</h3><p class="muted">Checks only read. A fix that changes your list or a mod shows you the change first, asks you, and keeps a backup so you can undo it.</p></div>
        <div class="panel"><h3>&#x2714; The checks run on your PC</h3><p class="muted">Everything runs on this PC. Nothing is uploaded. Only the lookups for newer versions and mod facts use the internet, with no account and no key, and this window asks you first. An AI app or the command line asks Nexus by itself, unless you choose Never in Settings &gt; Internet.</p></div>
      </div>
      <p class="muted small b-mt22 b-mb12">Prefer the command line? The same checks run as <code>concord.exe</code> commands. Using an AI app such as Claude Code or Codex? The next step can add Concord to it too. This window runs the same commands either way.</p>`,
      `<a class="btn primary" href="#setup/mode">Set up Concord &#x2192;</a>`);
  }

  // ---------- 2. How will you use Concord? (M24; ai_apps[] of setup --json, read only, only pre-selects) ----------
  async function modeStep(ctx) {
    const a = ctx.adapter, s = await B.settings(a, true);
    const r = await B.aiApps(a);
    if (!r.ok) return frame("mode", `<h1>How will you use Concord?</h1>${B.errorBox("Concord could not look for AI apps", r.error, true)}
      <p class="muted">You can still go on: pick <b>Window only</b> below, or try again.</p>${choices(s.mode || "solo", [], "solo")}`,
      `${back("welcome")}<a class="btn primary" href="#setup/mo2" data-b-next>Next &#x2192;</a>`);
    const apps = r.data.ai_apps || [], found = apps.filter((x) => x.found), pre = found.length ? "ai" : "solo";
    const sel = s.mode || pre, picked = s.ai_apps && s.ai_apps.length ? s.ai_apps : found.map((x) => x.id);
    ctx.state = { apps, sel, pre };
    return frame("mode", `<h1>How will you use Concord?</h1>
      <p class="muted">Both ways use the same checks and the same notes. You can change this later in Settings.</p>
      ${choices(sel, found, pre)}
      <div class="panel"><h3>AI apps on this PC</h3>
        ${found.length ? `<p class="small muted">Concord only looked where each app keeps its settings and its program. It changes nothing until you click a button on the next pages.</p>
        <table><tbody>${apps.map((x) => `<tr><td class="tname"><b>${esc(x.name)}</b></td><td>${x.found ? badge("green", "Found") : badge("grey", "Not found")}</td>
          <td class="small">${!x.found ? "" : B.oneClick(x) ? "Concord can add itself to it for you, with your click, and remove itself again."
            : x.id === "codex" ? "Concord shows you the lines to add. After setup, Tools &gt; Concord in Codex can add them for you, with your click."
            : "Concord shows you the lines to add in its settings. It does not change this app's settings for you."}
          ${x.found ? `<details class="small"><summary class="muted pointer">Where Concord found it</summary><div class="muted mono b-mono12">${B.pathBreaks(x.found_by)}</div></details>`
            : `<details class="small"><summary class="muted pointer">Where Concord looked</summary><div class="muted mono b-mono12">${B.pathBreaks(x.looked_in || x.found_by || "")}</div></details>`}</td></tr>`).join("")}</tbody></table>
        <fieldset class="appset" ${sel === "ai" ? "" : "disabled hidden"}><legend class="small">Window and AI app: add Concord to</legend>
          ${found.map((x) => `<label><input type="checkbox" name="app" value="${esc(x.id)}" ${picked.includes(x.id) ? "checked" : ""}> ${esc(x.name)}${B.oneClick(x) ? "" : ' <span class="muted">(you paste the lines yourself)</span>'}</label>`).join(" ")}</fieldset>`
        : `<p>No AI app found. Concord looked for ${apps.map((x) => esc(x.name)).join(", ").replace(/, ([^,]*)$/, " and $1")}, each in its own settings file. That is fine: everything in this window works on its own.</p>
        <p class="small muted">Install an AI app later? Settings &gt; How you use Concord adds it then.</p>`}</div>
      <div class="panel small" data-part="both"${sel === "ai" ? "" : " hidden"}>${badge("grey", "Both at once")} This window works exactly as in "Window only". Your AI app runs the same checks and shares Concord's notes with it. Only one of them writes at a time, so they never mix up.</div>
      ${cmd("setup --json --apps-only")}`,
      `${back("welcome")}<a class="btn primary" href="#setup/mo2" data-b-next>Next &#x2192;</a>`);
  }
  function choices(sel, found, pre) {
    return `<div class="choices" role="radiogroup" aria-label="How you use Concord">
      <label class="choice${sel === "ai" ? " on" : ""}"><input type="radio" name="mode" value="ai" ${sel === "ai" ? "checked" : ""}>
        <span class="ic" aria-hidden="true">&#x1F4AC;</span><b>Window and AI app (both)</b>
        <span>This window with every check, plus Concord inside your AI app: ask it in plain words and it runs the checks for you.</span>
        ${pre === "ai" ? `<span class="badge b-gold">&#x2605; Suggested: Concord found ${found.map((x) => esc(x.name)).join(", ")}</span>` : ""}</label>
      <label class="choice${sel === "solo" ? " on" : ""}"><input type="radio" name="mode" value="solo" ${sel === "solo" ? "checked" : ""}>
        <span class="ic" aria-hidden="true">&#x1F5D4;</span><b>Window only</b>
        <span>No AI app, no account. Every check in this window works.</span>
        ${pre === "solo" ? `<span class="badge b-gold">&#x2605; Suggested: no AI app found on this PC</span>` : `<span class="small muted">You can pick this even with an AI app installed.</span>`}</label>
    </div>`;
  }
  function mountMode(root, ctx) {
    const a = ctx.adapter;
    $$('input[name="mode"]', root).forEach((i) => i.addEventListener("change", async () => {
      $$('input[name="mode"]', root).forEach((o) => o.closest(".choice").classList.toggle("on", o.checked));
      const fs = $(".appset", root); if (fs) { fs.disabled = i.value !== "ai"; fs.hidden = i.value !== "ai"; }
      const both = $('[data-part="both"]', root); if (both) both.hidden = i.value !== "ai";
      await B.set(a, "mode", i.value);
    }));
    const next = $("[data-b-next]", root);
    if (next) next.addEventListener("click", async () => {
      // the pick is the person's: stored even when it is the suggested one, so Settings shows it
      const m = ($('input[name="mode"]:checked', root) || {}).value || (ctx.state && ctx.state.pre) || "solo";
      await B.set(a, "mode", m);
      await B.set(a, "ai_apps", $$('input[name="app"]:checked', root).map((x) => x.value));
    });
  }

  // ---------- 3. Find MO2 (M1 + M20 instances --json, M21 the folder check, drop + Pick, Vortex only) ----------
  const FOUND_BY = { global: "MO2's own list of instances", nxmhandler: "MO2's Nexus link setting", wabbajack: "Wabbajack's list of installs", picked: "you picked it before", dropped: "you dropped it just now", around: "Concord's own folder, which lies in it" };
  const PROBLEM = { "no-profiles": "No profiles yet: start this MO2 once, then it can be picked.",
    "other-game": (x) => `Set up for ${x.game || "another game"}. Concord reads Skyrim Special Edition and Skyrim VR lists.`,
    "not-found": "Its folder is not there any more." };
  const norm = (p) => String(p || "").replace(/[\\/]+$/, "").toLowerCase();
  async function mo2Step(ctx) {
    const a = ctx.adapter, s = await B.settings(a, true);
    const r = await B.instances(a, s.picked_folders);
    if (!r.ok) return frame("mo2", `<h1>Where is your Mod Organizer?</h1>${B.errorBox("Concord could not list your Mod Organizer setups", r.error, true)}
      <div class="split"><div></div><div>${dropPanel()}</div></div>`, back("mode"));
    const rows = (r.data.instances || []).map((x) => ({ ...x, found_by: x.found_by || ["global"] }));
    // folders picked or dropped before (the window's own settings), merged by full path with Concord's rows
    for (const p of s.picked_folders || []) {
      const hit = rows.find((x) => norm(x.path) === norm(p));
      if (hit) { if (!hit.found_by.includes("picked")) hit.found_by.push("picked"); continue; }
      const c = await B.checkFolder(a, p);
      if (c.ok) rows.push({ path: c.data.use || p, kind: "Picked folder", title: c.data.title, profiles: c.data.profiles || [], game: c.data.game, selected: c.data.selected, found_by: ["picked"], check: c.data.verdict });
    }
    const st = pick();
    if (ctx.dropped) {
      const d = ctx.dropped, hit = rows.find((x) => norm(x.path) === norm(d.use || d.path));
      if (hit) hit.found_by.push("dropped"); else rows.push({ path: d.use || d.path, kind: "Your folder", title: d.title, profiles: d.profiles || [], game: d.game, selected: d.selected, found_by: ["dropped"], check: "ok" });
      st.instance = d.use || d.path; keep({ instance: st.instance });
    }
    const usable = (x) => !x.check || B.isGood(x.check);
    const here = rows.filter((x) => x.found_by.includes("global")), also = rows.filter((x) => !x.found_by.includes("global"));
    const skipped = r.data.skipped || {};
    ctx.state = { rows };
    // nothing Concord can use (no MO2 found, only greyed rows): the plain panel instead of the list (DESIGN 4.1 Vortex only)
    if (!rows.some(usable)) return frame("mo2", vortexOnly(!!skipped.vortex_seen), back("mode"));
    const chosen = rows.find((x) => norm(x.path) === norm(st.instance) && usable(x)) || rows.find(usable);
    if (chosen) keep({ instance: chosen.path });
    const gone = skipped.wabbajack_gone || 0;
    return frame("mo2", `
      <h1>Where is your Mod Organizer?</h1>
      <p class="muted">Pick the Mod Organizer 2 you play with. Not in the list? Drop its folder on this window, or pick it.</p>
      <div class="split">
        <div>
          <h3>Found on this PC</h3>
          ${here.length ? here.map((x) => instRow(x, x === chosen)).join("") : `<p class="small muted">None in MO2's own list of instances.</p>`}
          <h3 class="mt18">Also found</h3>
          <p class="small muted b-mb10">Wabbajack lists and portable MO2 setups that Mod Organizer or Wabbajack wrote down on this PC, and folders you picked before. Concord read those notes only; it does not search your drives.</p>
          ${also.length ? also.map((x) => instRow(x, x === chosen)).join("") : `<p class="small muted">Nothing else.</p>`}
          ${gone ? `<p class="small muted">${gone} more Wabbajack list${gone === 1 ? " is" : "s are"} not shown: ${gone === 1 ? "its folder is" : "their folders are"} not there any more.</p>` : ""}
        </div>
        <div><div id="b-check">${ctx.dropped ? B.verdictBox(ctx.dropped) : ""}</div>${dropPanel()}</div>
      </div>
      ${cmd("instances --json")}`,
      `${back("mode")}${chosen ? `<a class="btn primary" href="#setup/profile">Next &#x2192;</a>` : `<button class="btn primary" disabled aria-disabled="true">Next &#x2192;</button><span class="small muted">Pick, or drop, a Mod Organizer first.</span>`}`);
  }
  function instRow(x, on) {
    const bad = x.check && !B.isGood(x.check), name = x.title || B.name(x.path);
    const prof = x.profiles.length ? `${x.profiles.length} profile${x.profiles.length > 1 ? "s" : ""}: ${x.profiles.map(esc).join(", ")}` : "no profiles";
    const why = bad ? (typeof PROBLEM[x.check] === "function" ? PROBLEM[x.check](x) : PROBLEM[x.check] || "Concord cannot use this folder.") : "";
    return `<label class="pick${on ? " on" : ""}${bad ? " off" : ""}"><input type="radio" name="inst" value="${esc(x.path)}" ${on ? "checked" : ""} ${bad ? "disabled" : ""}><b>${esc(name)}</b>${x.kind === "portable" ? " &middot; portable" : x.game && x.game !== name ? ` &middot; ${esc(x.game)}` : ""}<br><span class="mono muted small">${esc(x.path)}</span><br>
      ${bad ? `<span class="small">${badge("amber", "Can't use yet")} ${esc(why)}</span>` : `<span class="small muted">${prof}</span>`}<br>
      <span class="small muted">Found in: ${esc(x.found_by.map((f) => FOUND_BY[f] || f).join(" and "))}</span></label>`;
  }
  function dropPanel() {
    return `<div class="panel"><h3>&#x1F4C2; Using a Wabbajack list or a portable MO2?</h3>
      <p class="small">Drop its folder here, or pick it: the folder with <b>ModOrganizer.exe</b> in it (for a Wabbajack list, the folder you installed it into). You can also drop ModOrganizer.exe or ModOrganizer.ini.</p>
      <div class="row b-mb12"><button class="btn primary" data-b-pick>&#x1F4C2; Pick another folder&hellip;</button></div>
      <div class="dropzone" data-drop="setup"><div class="b-icon26" aria-hidden="true">&#x2B07;</div><b>or drop the folder here</b><div class="small muted">Concord checks it at once and tells you what it found</div></div>
      <p class="small muted mt8">Folders you pick or drop are remembered and show in the list next time.</p></div>`;
  }
  function vortexOnly(vortex) {
    return `<h1>Where is your Mod Organizer?</h1>
      <div class="split"><div>
        <div class="panel"><h2>${vortex ? "Concord found Vortex, not Mod Organizer 2" : "Concord found no Mod Organizer 2"}</h2>
          <p>${vortex ? "Concord works with Mod Organizer 2 only. It needs MO2's profiles to know which mods and plugins you have turned on, and it does not read Vortex setups." : "Concord works with Mod Organizer 2 only. It needs MO2's profiles to know which mods and plugins you have turned on."}</p>
          <p class="small">What works without MO2: nothing in this window. On the command line, two checks need no mod manager: <b>release check</b> (a mod's zip before you upload it) and <b>plugin diff</b> (two versions of one plugin).</p>
          <p class="small muted">Concord looked in MO2's own folder and its Nexus link setting, and in Wabbajack's list of installs.${vortex ? " Only Vortex was there." : " Nothing was there."}</p>
          <div class="row">${ext("https://www.nexusmods.com/skyrimspecialedition/mods/6194", "What is Mod Organizer 2?")}</div></div>
      </div><div><div id="b-check"></div>${dropPanel()}</div></div>`;
  }
  function mountMo2(root, ctx) {
    const a = ctx.adapter;
    $$('input[name="inst"]', root).forEach((i) => i.addEventListener("change", () => {
      $$('input[name="inst"]', root).forEach((o) => o.closest(".pick").classList.toggle("on", o.checked));
      keep({ instance: i.value, profile: null });
    }));
    // a good verdict selects that folder (the host has remembered it); a bad one shows its words above the panel
    const onVerdict = (v) => {
      if (B.isGood(v.verdict)) { ctx.dropped = v; ctx.rerender(); return; }
      const box = $("#b-check", root); box.innerHTML = B.verdictBox(v); wireUse(box);
    };
    const wireUse = (box) => $$("[data-b-use]", box).forEach((b) => b.addEventListener("click", () => { keep({ instance: b.dataset.bUse, profile: null }); ctx.dropped = null; ctx.rerender(); }));
    wireUse(root);
    const p = $("[data-b-pick]", root);
    if (p) p.addEventListener("click", async () => {
      const r = await B.pickAndCheck(a);
      if (!r) return;
      if (r.error) { $("#b-check", root).innerHTML = B.errorBox("Concord could not check that folder", r.error); return; }
      onVerdict(r.verdict);
    });
    return B.wireDrop(a, "setup", onVerdict);
  }

  // ---------- 4. Pick the profile ----------
  async function profileStep(ctx) {
    const a = ctx.adapter, st = pick();
    if (!st.instance) return frame("profile", `<h1>Which profile do you play?</h1><p>Pick your Mod Organizer first.</p>`, back("mo2"));
    const r = await B.checkFolder(a, st.instance);
    if (!r.ok) return frame("profile", `<h1>Which profile do you play?</h1>${B.errorBox("Concord could not read this Mod Organizer's profiles", r.error, true)}`, back("mo2"));
    const profiles = r.data.profiles || [], now = r.data.selected;
    const sel = profiles.includes(st.profile) ? st.profile : profiles.includes(now) ? now : profiles[0];
    keep({ profile: sel });
    return frame("profile", `
      <h1>Which profile do you play?</h1>
      <p class="muted small mono">${esc(st.instance)}</p>
      ${profiles.map((p) => `<label class="pick${p === sel ? " on" : ""}"><input type="radio" name="prof" value="${esc(p)}" ${p === sel ? "checked" : ""}><b>${esc(p)}</b>${p === now ? ' <span class="badge b-grey">selected in MO2 now</span>' : ""}</label>`).join("")}
      <p class="small muted">Each profile gets its own notes folder, so profiles never mix. Next, Concord looks at what you have for this profile and what is still missing.</p>
      <div id="b-init"></div>
      ${cmd(`init --instance "${st.instance}" --profile "${sel}" --workspace "…\\Concord\\${sel}" --no-default`)}`,
      `${back("mo2")}<button class="btn primary" data-b-init>Next &#x2192;</button>`);
  }
  function mountProfile(root, ctx) {
    const a = ctx.adapter;
    $$('input[name="prof"]', root).forEach((i) => i.addEventListener("change", () => {
      $$('input[name="prof"]', root).forEach((o) => o.closest(".pick").classList.toggle("on", o.checked));
      keep({ profile: i.value });
    }));
    const go = $("[data-b-init]", root);
    if (!go) return;
    // Concord's notes folder for this profile: init --no-default (M18) leaves the CLI's default workspace alone; the host
    // names the folder (<instance>\Concord\<profile>) and adds --workspace to this and every later command
    go.addEventListener("click", async () => {
      const st = pick(), box = $("#b-init", root);
      go.disabled = true;
      // a check belongs to the list it was started on: never change the list under it
      const at = C.app && C.app.info && C.app.info.workspace, one = (x) => String(x || "").replace(/[\\/]+/g, "/").replace(/\/$/, "").toLowerCase();
      if (at && !(one(at.instance) === one(st.instance) && one(at.profile) === one(st.profile)) && (await a.jobs()).some((j) => j.state === "running" && C.checksList(j))) {
        go.disabled = false;
        box.innerHTML = `<div class="panel small" role="alert" data-part="still-checking"><b>Concord is still checking ${esc(at.profile)}.</b> Wait until it is done, or stop it on the page <a href="#jobs">Running</a>. Then press Next again.</div>`;
        return;
      }
      const t0 = Date.now();
      let last = "", stop = () => {};
      const draw = () => {
        const secs = Math.round((Date.now() - t0) / 1000);
        box.innerHTML = `<div class="panel small loading-panel" role="status" data-part="init-wait"><span class="spin" aria-hidden="true"></span><div><b>Setting up Concord's notes for ${esc(st.profile)}&hellip;</b> <span class="muted">${secs} s</span>
          <div class="muted">Concord reads your profile's mod list, plugins and game folder once. On a big list this takes up to a minute.</div>
          ${last ? `<div class="muted mono b-mono12" data-part="init-last">${esc(last)}</div>` : ""}</div></div>`;
      };
      draw();
      const tick = setInterval(draw, 1000);
      const done = () => { clearInterval(tick); stop(); };
      try {
        if (!a.useWorkspace) throw new Error("This window cannot open a workspace yet");
        const used = await a.useWorkspace({ instance: st.instance, profile: st.profile });
        if (used && used.known) await C.own.known(used.known);
        const { job_id } = await a.run({ title: "Set up Concord for " + st.profile, steps: [{ id: "init", label: "Concord's notes for this profile", args: ["init", "--instance", st.instance, "--profile", st.profile, "--no-default"] }] }, {});
        stop = a.on("job", (d) => { const j = d && (d.job || d); if (j && j.id === job_id) { const l = (j.log || []).filter((x) => String(x).trim()).pop(); if (l && l !== last) { last = String(l); draw(); } } });
        B.watchJob(a, job_id, (j) => {
          done();
          if (j.state === "done") { reloadInfo(a).then(() => { location.hash = "#setup/ready"; }); return; }
          go.disabled = false;
          box.innerHTML = B.errorBox("Concord could not set up its notes for this profile", j.error || { exit_code: j.exit_code, first_line: j.state, tail: [] });
        });
      } catch (e) {
        done();
        go.disabled = false;
        box.innerHTML = B.errorBox("Concord could not set up its notes for this profile", { exit_code: null, first_line: (e && e.message) || String(e), tail: [] });
      }
    });
  }

  // the shell keeps the workspace it read at start; after init it must read it again (NEEDS_FROM_WEB_A.md item 9)
  async function reloadInfo(a) {
    if (C.app && C.app.reloadInfo) return C.app.reloadInfo();
    if (C.app) C.app.info = await a.info();
  }

  // ---------- 5. Get ready: the checklist per mode (setup --json --mode, M22) ----------
  async function readyStep(ctx) {
    const a = ctx.adapter, s = await B.settings(a, true), m = s.mode === "ai" ? "ai" : "solo";
    // the apps ticked on the mode step (setup --apps: which app rows the checklist builds); none ticked = the CLI's default
    // Skip draws the page again from the same answer: nothing on this PC changed
    const kept = (ctx.state || {}).keep;
    if (kept) ctx.state.keep = null;
    const r = kept || await B.setup(a, m, m === "ai" ? s.ai_apps : null);
    if (!r.ok) return frame("ready", `<h1>Get ready</h1>${B.errorBox("Concord could not check what you have", r.error, true)}`, back("profile"));
    const d = r.data, apps = d.ai_apps || [], picked = m === "ai" ? (s.ai_apps && s.ai_apps.length ? s.ai_apps : apps.filter((x) => x.found).map((x) => x.id)) : [];
    // no app ticked yet (or none kept) = every app found: the checklist never hides an app the person did not untick
    const every = (d.checks || []).filter((x) => (!x.modes || x.modes.includes(m)) && (!x.app || picked.includes(x.app)));
    // read after the check: a row may have been skipped while it ran
    const skips = (await B.settings(a, true)).skipped || [];
    // one that is there by now is no longer kept as skipped: taken away again, it is missing again
    if (!kept) for (const x of every) if (x.status === "ok" && skips.includes(x.id)) a.setSetting("skip", { row: x.id, on: false }).catch(() => {});
    // the rows skipped for this list stand in a line of their own at the end; one that is there by now is a found row again
    const skipped = every.filter((x) => B.canSkip(x) && skips.includes(x.id)), rows = every.filter((x) => !skipped.includes(x));
    // recommended rows (houseCARL: recommended, not required; the user 21 Dec) get their own panel above the suggested ones
    const req = rows.filter((x) => x.need === "required"), rec = rows.filter((x) => x.need !== "required" && x.recommended && !x.app),
      sug = rows.filter((x) => x.need !== "required" && !rec.includes(x));
    // for people who write mods, or with no download of their own: folded, a first-time user needs none of them
    const RARE = ["papyrus_compiler", "pitfalls", "creation_kit", "mcm_memory", "live_menus"], rare = sug.filter((x) => RARE.includes(x.id) && x.status === "missing");
    // two rows never lock the way on (first-user test 23 Dec): MO2 with another profile selected (Concord reads the list
    // all the same), and SKSE, which some mods put into the game folder only when the game starts
    const left = req.filter((x) => x.status !== "ok" && !B.isNote(x)), noSkse = left.length === 1 && left[0].id === "skse";
    const app = (l) => l.filter((x) => x.app), base = (l) => l.filter((x) => !x.app && !rare.includes(x));
    const tctx = { apps, mode: m, internet: s.internet };
    ctx.state = { apps, answer: r };
    const mods = (d.hidden || []).length ? `<p class="small muted mt8">Not shown: ${d.hidden.map(esc).join(", ")}. You do not need them to start. <a href="#tools">Your tools</a> lists every tool.</p>` : "";
    return frame("ready", `<div data-drop="settool:any" data-part="ready-page"><h1>Get ready</h1>
      <p class="muted">${m === "ai" ? "Window and AI app (both)" : "Window only"} &middot; <a href="#setup/mode">change</a>. This is what Concord found for the profile <b>${esc(d.profile || pick().profile || "")}</b>. Only the required part must be there. Everything below it adds something, and you can get it later.</p>
      <div class="panel"><h2>Required <span class="small muted">(${req.length - left.length} of ${req.length} done)</span></h2>
        ${B.ckTable(base(req), tctx)}
        ${app(req).length ? `<h3 class="b-mt14">For your AI app</h3><p class="small muted" data-part="app-note">The AI apps you ticked on the first page. Don't want Concord in one of them? <a href="#setup/mode">Untick it there</a>, or pick Window only.</p>${B.ckTable(app(req), tctx)}` : ""}</div>
      ${rec.length ? `<div class="panel" data-part="recommended"><h2>Recommended <span class="small muted">(not required)</span></h2>
        <p class="small muted">Concord runs without ${rec.length === 1 ? "it" : "them"}, but ${rec.length === 1 ? "it adds" : "they add"} checks the rest cannot do.</p>${B.ckTable(rec, tctx)}</div>` : ""}
      <div class="panel"><h2>Suggested</h2>
        <p class="small muted" data-part="skip-note">You can go on without any of these. Concord remembers what you skip, for this list only.</p>
        ${app(sug).length ? `<h3>For your AI app</h3>${B.ckTable(app(sug), tctx)}<h3 class="b-mt14">For Concord</h3>` : ""}
        ${B.ckTable(base(sug), tctx)}${B.ckFold("Mostly for people who make mods:", rare, tctx, "rare")}${B.ckFold(badge("grey", "Skipped by you"), skipped, { ...tctx, skipped: true }, "skipped")}${mods}</div>
      ${B.toolDropMsg("any")}${cmd(`setup --json --mode ${m}`)}</div>`,
      `${back("profile")}
        ${noSkse ? `<a class="btn primary" href="#setup/first" data-part="go-anyway" aria-describedby="leftnote">Go on anyway &#x2192;</a><span class="small" id="leftnote">${badge("amber", "SKSE not found")} Does a mod put SKSE into the game folder when the game starts? Then all is well. If not, install SKSE first: mods that need it will not work. <button class="btn ghost" data-b-recheck>&#x21BB; Check again</button></span>`
          : left.length ? `<button class="btn primary" disabled aria-disabled="true" aria-describedby="leftnote">Next &#x2192;</button><span class="small" id="leftnote">${badge("red", left.length + " required left")} Next unlocks when ${left.length === 1 ? "it is" : "they are"} done. <button class="btn ghost" data-b-recheck>&#x21BB; Check again</button></span>`
          : `<a class="btn primary" href="#setup/first">Next &#x2192;</a><button class="btn ghost" data-b-recheck>&#x21BB; Check again</button>`}`);
  }
  function mountReady(root, ctx) {
    const seq = C.app && C.app.seq;
    // every row has a "How to get it" line of its own
    const foldAt = (x) => ((x.closest("tr[data-row]") || { dataset: {} }).dataset.row || "") + "|" + x.dataset.part;
    const onSkip = async (id, skip) => {
      // another page by now, or a new check that draws this one itself
      if (C.app && C.app.seq !== seq) return;
      const main = $("#main") || document.scrollingElement, at = main.scrollTop, list = () => $$("[data-b-skip]", $("#root"));
      const nr = list().findIndex((b) => b.closest("tr").dataset.row === id), open = $$("#root details[open][data-part]").map(foldAt);
      ctx.state.keep = ctx.state.answer;
      await ctx.rerender();
      for (const x of $$("#root details[data-part]")) if (open.includes(foldAt(x))) x.open = true;
      // the page stays where it was; the keyboard goes on at the next row to skip, or at the row that came back
      const to = skip ? list().slice(nr).find((b) => !b.closest("details:not([open])")) || $('[data-part="skipped"] > summary') : $(`tr[data-row="${id}"] [data-b-skip]`);
      const now = $("#main") || document.scrollingElement;
      if (now) now.scrollTop = at;
      const box = to && to.closest("details:not([open])");
      if (box && to.tagName !== "SUMMARY") box.open = true;
      if (to) to.focus({ preventScroll: true });
    };
    B.wireRows(root, ctx.adapter, { apps: (ctx.state || {}).apps || [], onSkip }, () => ctx.rerender());
    return B.wireToolDrop(root, ctx.adapter, () => ctx.rerender());
  }

  // ---------- 6. First check ----------
  // Rough first-run estimates from Concord's measured numbers (DESIGN 7): 4,222 mods / 3,688 plugins took about 4.5 min
  // to read, 1.5 for records, 7-10 for the plugin check. Labelled "rough" until this PC has its own run.
  // Fix it reads what the checks wrote: filled by the first check too, or "Start with Fix it" opens on an empty page
  const FIX = [["fixit", "What to install (Fix it)", ["fixit"]], ["health-plan", "Your fix plan", ["health", "plan", "--json"]]];
  const PLAN = {
    quick: [["extract", "Reading the list (mods, files, archives)", ["extract"]], ["crashes", "Crashes and known fixes", ["crashes"]], ["dlls", "SKSE plugins for your game version", ["dlls"]],
      ["saves", "Newest save", ["saves"]], ["loot", "LOOT's notes", ["loot"]], ["conflicts", "Which mod wins", ["which", "--conflicts"]], ...FIX],
    full: [["extract", "Reading the list (mods, files, archives)", ["extract"]], ["records", "Plugin records through houseCARL", ["records"]], ["hccheck", "Every plugin checked (houseCARL)", ["hccheck"]],
      ["crashes", "Crashes and known fixes", ["crashes"]], ["dlls", "SKSE plugins for your game version", ["dlls"]], ["saves", "Newest save", ["saves"]],
      ["loot", "LOOT's notes", ["loot"]], ["conflicts", "Which mod wins", ["which", "--conflicts"]], ...FIX],
  };
  function estimate(counts, depth) {
    if (!counts || !counts.mods) return depth === "quick" ? "about 1 minute" : "several minutes the first time";
    const read = 4.5 * counts.mods / 4222, plug = (1.5 + 8.5) * (counts.plugins || 0) / 3688;
    const min = depth === "quick" ? read + 0.5 : read + plug + 0.5;
    return min < 1.5 ? "about 1 minute" : `about ${Math.round(min)} minutes the first time`;
  }
  async function firstStep(ctx) {
    const a = ctx.adapter, s = await B.settings(a, true), m = s.mode === "ai" ? "ai" : "solo";
    const r = await B.setupRecent(a, m);
    const d = r.ok ? r.data : {}, counts = d.counts, hc = (d.checks || []).find((x) => x.id === "housecarl");
    const noHc = !hc || hc.status !== "ok", off = !!hc && hc.status === "off";
    // another profile selected in MO2: the plugin check would refuse, so the quick look is the one ticked first
    const other = (d.checks || []).some((x) => x.id === "mo2" && x.status === "warn");
    const depth = noHc ? "quick" : pick().depth || (other ? "quick" : "full");
    const had = await a.read("state\\crashes.json").catch(() => null);   // an earlier check of this list, also one of an older Concord
    ctx.state = { counts, noHc, off };
    if (counts && C.app) C.app.listCounts = counts;   // the size a first check's total goes by (C.ui.jobPct)
    const net = { never: "Internet: Never", ask: "Internet: Ask me each time", allow: "Internet: Allow" }[s.internet || "ask"];
    return frame("first", `
      <h1>First check</h1>
      <p class="muted">${counts ? `Your list: <b>${n(counts.mods)}</b> mods, <b>${n(counts.plugins)}</b> plugins. ` : ""}Pick how deep the first look goes. You can run the rest later.</p>
      <label class="pick${depth === "quick" ? " on" : ""}"><input type="radio" name="depth" value="quick" ${depth === "quick" ? "checked" : ""}><b>Quick look</b> <span class="badge b-grey">${estimate(counts, "quick")}</span><br><span class="muted small">Crashes and known fixes, your newest save, SKSE plugins for your game version, LOOT's notes, which mod wins.</span></label>
      ${off ? `<p class="small" data-part="first-off">${badge("grey", "Switched off")} The plugin check is left out: you switched houseCARL off. <a href="#setup/ready">Change</a></p>` : `<label class="pick${depth === "full" ? " on" : ""}${noHc ? " off" : ""}"><input type="radio" name="depth" value="full" ${depth === "full" ? "checked" : ""} ${noHc ? "disabled" : ""}><b>Full check</b> <span class="badge b-gold">recommended</span> <span class="badge b-grey">${estimate(counts, "full")}</span>${counts ? ' <span class="badge b-grey">a rough guess</span>' : ""}<br><span class="muted small">Everything above, plus every plugin checked through houseCARL (broken references, missing masters, faces that turn dark in the game). After this, a re-check of an unchanged list takes about 20 seconds.</span>
        ${noHc ? `<br><span class="small">${badge("amber", "Needs houseCARL")} ${hc && hc.status !== "missing" ? `houseCARL is on this PC but not ready for this list. The <a href="#setup/ready">Get ready</a> page says why.` : `houseCARL is recommended, not required: ${ext("https://www.nexusmods.com/skyrimspecialedition/mods/181738", "get houseCARL")} and set it up on the <a href="#setup/ready">Get ready</a> page.`} You can start with the quick look, which runs without it.</span>` : ""}</label>`}
      ${noHc ? "" : `<div class="panel small"><b>Before the full check:</b> ${other ? `select <b>${esc(d.profile || pick().profile || "this profile")}</b> in MO2. Another profile is selected there right now, and houseCARL reads the selected one. The quick look works either way.` : `leave <b>${esc(d.profile || pick().profile || "this profile")}</b> selected in MO2 (houseCARL reads the selected profile). MO2 itself may be closed.`} Concord checks this before the plugin step and, if it changed, leaves that step out and says so. The game can stay closed or open.</div>`}
      <div class="panel small">${badge("grey", net)} Reading the list also looks up your mods' Nexus pages once a day (still online, removed files, missing requirements). ${(s.internet || "ask") === "ask" ? "On a first check that would ask Nexus, so the window asks you before it starts." : s.internet === "never" ? "With Never, the check runs offline and the Nexus lines say so." : "With Allow, the check asks Nexus without a question."} <a href="#settings">Change in Settings</a>.</div>
      ${had ? `<div class="panel small" data-part="had-results">Concord has results for this list from an earlier check. <b>Go to Home</b> shows them. A new check brings them up to date.</div>` : ""}
      <div id="b-start"></div>
      ${cmd(PLAN[depth].map(([, , args]) => args.join(" ")).join(", ") + "   (each with --workspace)")}`,
      `${back("ready")}<button class="btn primary" data-b-start>Start the check &#x2192;</button>${had ? `<a class="btn" href="#home">Go to Home</a>` : ""}`);
  }
  function mountFirst(root, ctx) {
    const a = ctx.adapter;
    // "Needs houseCARL" from the last setup: it may be there by now; the page is drawn again when it is
    if (ctx.state && ctx.state.noHc && !ctx.state.off && C.app && C.app.freshTools) C.app.freshTools();
    $$('input[name="depth"]', root).forEach((i) => i.addEventListener("change", () => {
      $$('input[name="depth"]', root).forEach((o) => o.closest(".pick").classList.toggle("on", o.checked));
      keep({ depth: i.value });
    }));
    $("[data-b-start]", root).addEventListener("click", async () => {
      const depth = ($('input[name="depth"]:checked', root) || {}).value || "quick";
      const s = await B.settings(a, true), net = s.internet || "ask";
      const start = async (offline) => {
        try {
          const steps = PLAN[depth].map(([id, label, args]) => ({ id, label, args }));
          // online only when the person allowed Nexus (Allow, or "Allow this time"); otherwise the host keeps it offline
          const { job_id } = await a.run({ title: depth === "full" ? "First full check" : "First quick look", steps }, { online: !offline });
          location.hash = "#setup/checking/" + encodeURIComponent(job_id);
        } catch (e) {
          $("#b-start", root).innerHTML = B.errorBox("The check did not start", { exit_code: null, first_line: (e && e.message) || String(e), tail: [] });
        }
      };
      if (net === "never") return start(true);
      if (net === "allow") return start(false);
      // Ask me each time: ask only when the Nexus answers are missing or older than a day; with fresh answers the check
      // still runs offline, so new mods are not looked up behind the person's back (DESIGN 8, "Internet switch")
      const cache = await a.read("cache\\nexus.json").catch(() => null);
      const taken = cache && C.util.toDate(cache.taken || cache.Taken);
      if (taken && Date.now() - taken.getTime() < 864e5) return start(true);
      askNexus(a, ctx.state && ctx.state.counts, start);
    });
  }
  // the time the Nexus lookup adds to the check: measured 21 Dec on 2,397 mods (extract 348 s asking Nexus against 286 s
  // offline, about 40 mods a second), so "about N minutes" from the mod count; rough, and said so
  function nexusTime(ids) {
    if (!ids) return "it adds about a minute for a list of a few thousand mods (rough).";
    const s = ids / 40;
    return `it adds about ${s < 90 ? "a minute" : Math.round(s / 60) + " minutes"} for your ${n(ids)} mods (rough; Nexus sets the pace).`;
  }
  // Internet = "Ask me each time": the question before a check that would refresh the Nexus facts (DESIGN 4.1 step 4)
  function askNexus(a, counts, start) {
    const m = B.modal(`<h2 id="modal-title">Look up your mods on Nexus?</h2>
      <p>Reading your list also checks your mods' Nexus pages: is the page still online, was your file removed, is a requirement missing. Concord has no answers from the last day, so this check would ask Nexus.</p>
      <ul><li>What is sent: the Nexus mod ids from your mods' meta.ini${counts && counts.nexus_ids ? ` (${n(counts.nexus_ids)} mods)` : ""} and, for a mod with a very long file list, the numbers of the files you installed. Concord sends only the numbers named here. No account, no personal Nexus key, nothing about your PC and nothing else about your list.</li>
        <li>How: Concord asks Nexus's public lookup itself (through houseCARL when it is installed), at a slow pace. The answers are kept for a day.</li>
        <li>How long: ${nexusTime(counts && counts.nexus_ids)}</li>
        <li>If you say Not now, the check runs offline and uses the answers it has (none yet on a first check). The Nexus lines on the cards say so.</li></ul>
      <div class="row end"><button class="btn ghost" data-b-no data-autofocus>Not now: check offline</button><button class="btn primary" data-b-yes>Allow this time</button></div>
      <label class="small muted"><input type="checkbox" id="b-always"> Remember: always allow (Settings &gt; Internet)</label>
      ${cmd("extract   (Allow)   ·   extract with CONCORD_OFFLINE=1   (Not now)")}`);
    $("[data-b-no]", m).focus();
    $("[data-b-no]", m).addEventListener("click", () => { B.closeModal(); start(true); });
    $("[data-b-yes]", m).addEventListener("click", async () => {
      if ($("#b-always", m).checked) await B.set(a, "internet", "allow");
      B.closeModal(); start(false);
    });
  }

  // ---------- 7. Checking: the job's steps, then web A's Running page and Home ----------
  async function checkingStep(ctx) {
    const id = decodeURIComponent(ctx.parts[1] || "");
    const jobs = await ctx.adapter.jobs().catch(() => []);
    const job = jobs.find((j) => j.id === id) || jobs.find((j) => j.state === "running")
      || jobs.filter((j) => j.orig === id).pop(); // over before this page was there: the kept one
    ctx.state = { id: job ? job.id : id };
    const s = await B.settings(ctx.adapter, true).catch(() => ({}));
    return frame("checking", `<div id="b-head">${headOf(job)}</div>
      ${s.mode === "ai" ? aiSet(s.ai_apps) : ""}
      <div id="b-job">${jobBlock(job)}</div>`,
      `<a class="btn primary" href="#home">Go to Home &#x2192;</a><a class="btn ghost" href="#jobs">See every step (Running)</a><span class="muted small" data-part="checking-note">${noteOf(job)}</span>`);
  }
  // "Window and AI app (both)" ends here with what comes next (the user 21 Dec, the one download): the AI app is the way in from
  // now on, and the window is for looking at things yourself
  const APP_NAMES = { "claude-code": "Claude Code", codex: "Codex" };
  function aiSet(apps) {
    const names = (apps || []).map((x) => APP_NAMES[x] || x);
    const ask = names.length ? names.join(" or ") : "your AI app";
    return `<div class="panel" role="status" data-part="ai-set"><h2>${badge("green", "Set")} You're set</h2>
      <p>From now on, just ask ${esc(ask)} in plain words: it runs Concord's checks for you and explains what it finds. You don't need this window for that.</p>
      <p class="small muted">Open the window any time to see things yourself: crashes, saves, your plugins, updates.</p></div>`;
  }
  // the heading says where the check is; once it has ended, one line says how it went (done, stopped, failed)
  function headOf(job) {
    if (!job || job.state === "running") return `<h1>Checking your list&hellip;</h1>`;
    const k = (st) => job.steps.filter((x) => x.state === st).length;
    const took = job.started && job.ended ? C.util.secs((C.util.toDate(job.ended) - C.util.toDate(job.started)) / 1000) : "";
    const line = job.state === "done" && job.left ? `${badge("green", "Done")} Done without the plugin check${took ? `, in ${took}` : ""}. ${C.noHc.reason(job.left.error)}</p><p>${C.noHc.button(job)}`
      : job.state === "done" ? `${badge("green", "Done")} All ${n(job.steps.length)} steps finished${took ? ` in ${took}` : ""}. Home shows what Concord found.`
      : job.state === "stopped" ? `${badge("amber", "Stopped by you")} ${n(k("done"))} of ${n(job.steps.length)} steps finished and keep their results. Run the rest from the Running page.`
      : `${badge("red", "Not all of it worked")} ${n(k("done"))} of ${n(job.steps.length)} steps finished; ${n(k("failed"))} failed. The Running page says what happened and offers Try again.`;
    return `<h1>${job.state === "done" ? "Your list is checked" : job.state === "stopped" ? "The check was stopped" : "The check has ended"}</h1><p data-part="checking-result" role="status">${line}</p>`;
  }
  const noteOf = (job) => !job || job.state === "running" ? "Results fill in as each step ends. You can close this window: the step that is running finishes, and the next start of Concord does the steps that are missing." : "";
  // web A's progress rows (the same component as Running); bar widths go through the CSSOM (CSP: no style attributes)
  function jobBlock(job) {
    if (!job) return `<div class="panel muted">The check is starting&hellip;</div>`;
    return C.ui.progressRows(job, { log: true });
  }
  const bars = (root) => $$("[data-pct]", root).forEach((el) => { el.style.width = Math.max(0, Math.min(100, Number(el.dataset.pct) || 0)) + "%"; });
  function mountChecking(root, ctx) {
    bars(root);
    return C.util.onJob(ctx, (d) => {
      const j = d && (d.job || d);
      if (!j || (ctx.state && ctx.state.id && j.id !== ctx.state.id)) return;
      const box = $("#b-job", root); if (box) { box.innerHTML = jobBlock(j); bars(box); }
      const head = $("#b-head", root); if (head && j.state !== "running") head.innerHTML = headOf(j);
      const note = $('[data-part="checking-note"]', root); if (note) note.textContent = noteOf(j);
    });
  }

  // ---------- the page ----------
  const VIEWS = {
    welcome: [welcome, null], mode: [modeStep, mountMode], mo2: [mo2Step, mountMo2], profile: [profileStep, mountProfile],
    ready: [readyStep, mountReady], first: [firstStep, mountFirst], checking: [checkingStep, mountChecking],
  };
  C.pages = C.pages || {};
  C.pages.setup = {
    bare: true, // no sidebar: the wizard fills the window
    title: "Set up Concord",
    async render(ctx) { B.ctxOf(ctx); const [view] = VIEWS[ctx.parts[0]] || VIEWS.welcome; return view(ctx); },
    mount(root, ctx) {
      B.ctxOf(ctx);
      const [, mount] = VIEWS[ctx.parts[0]] || VIEWS.welcome;
      $$("[data-b-retry]", root).forEach((b) => b.addEventListener("click", () => ctx.rerender()));
      return mount ? mount(root, ctx) : null;
    },
  };
  C.pages.setup.frame = frame; // Settings > Change profile reuses the step frame names
})(window.Concord);
