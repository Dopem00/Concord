// Web B's kit: what the wizard, Settings and Your tools share. The checklist rows of `concord setup --json --mode`
// (M22), the folder check's words (M21), the Claude Code connect dialog (one click, confirm + undo), the "lines to copy"
// dialog for every other AI app, and the tool rows (houseCARL, ReSaver++). Built on web A's util and adapter; every read
// and action goes through the adapter (NEEDS_FROM_WEB_A.md lists what web B asks of it).
window.Concord = window.Concord || {};
(function (C) {
  const { esc, badge, cmd, $, $$ } = C.util;
  const HOUSECARL_PAGE = "https://www.nexusmods.com/skyrimspecialedition/mods/181738";
  const RESAVER_PAGE = "https://www.nexusmods.com/skyrimspecialedition/mods/196293";
  // Slim release: Claude Code is the only one-click app. Codex and the others get lines to copy (Codex one click later)
  const ONE_CLICK = ["claude-code"];

  // ---------- talking to Concord ----------
  // A read-only command that answers JSON on stdout. Resolves { ok, data } or { ok: false, error } where error is the
  // plain-words shape of DESIGN 4.7 (first line + the last lines, for "Technical detail")
  async function callJson(a, args, opts) {
    let r;
    try { r = await a.call(args, opts); } catch (e) {
      return { ok: false, error: { exit_code: null, first_line: (e && e.message) || String(e), tail: [] } };
    }
    // exit 2 = "finished, with something left" (M16): setup --json says Next is blocked that way and still prints its JSON
    if (r.exit_code === 0 || (r.exit_code === 2 && /^\s*\{/.test(r.stdout || ""))) {
      try { return { ok: true, data: JSON.parse(r.stdout) }; } catch {
        return { ok: false, error: { exit_code: 0, first_line: "Concord answered something that is not JSON", tail: lines(r.stdout).slice(-8) } };
      }
    }
    const err = lines(r.stderr).concat(lines(r.stdout));
    return { ok: false, error: { exit_code: r.exit_code, first_line: (err.find((l) => /^error:/i.test(l)) || err[0] || "no message").replace(/^error:\s*/i, ""), tail: err.slice(-8) } };
  }
  const lines = (t) => String(t || "").split(/\r?\n/).filter((l) => l.trim());
  // an older concord.exe without the command the window needs (M20-M24, M27): say so in plain words
  const unknownCommand = (e) => /unknown command|unrecognized|usage: concord/i.test(e.first_line + " " + e.tail.join(" "));
  function errorBox(title, e, retry) {
    // a line errors.js knows (busy, no list, houseCARL missing, ...) in its plain words; the CLI's own line stays under
    // Technical detail (polish020: Get ready and Settings showed the raw line)
    const known = !unknownCommand(e) && C.errors && C.errors.explain ? C.errors.explain(e) : null;
    const plain = known && known.id !== "other" ? known : null;
    const what = unknownCommand(e) ? "This Concord is older than the window: it does not know this command yet. Update Concord's main files (the same Nexus page), then try again."
      : plain ? (plain.html ? plain.body : esc(plain.body)) : `${esc(e.first_line)}. Nothing was changed.`;
    const tail = (plain && e.first_line ? [e.first_line] : []).concat(e.tail || []);
    return `<div class="err" role="alert"><h3>&#x2716; ${esc(title)}</h3><p>${what}</p>
      ${tail.length || e.exit_code != null ? `<details><summary class="small muted pointer">Technical detail</summary><div class="logtail mt6">${esc((e.exit_code != null ? "exit " + e.exit_code + "\n" : "") + tail.join("\n"))}</div></details>` : ""}
      ${retry ? `<div class="row mt8"><button class="btn" data-b-retry>Try again</button></div>` : ""}</div>`;
  }

  // ---------- Concord's answers in the pages' words (gui-cli-a, merged 21 Dec: Checklist.cs, AiApps.cs, InstanceHints.cs) ----------
  // The pages read one shape; these turn the CLI's JSON into it, so a CLI field rename is fixed here only.
  const joinList = (x) => Array.isArray(x) ? x.join("; ") : x || "";
  // standalone programs: the tools-set name the host takes, the folder in Concord's tools folder, the program file
  const STANDALONE = { housecarl: ["housecarl", "houseCARL", "housecarl-mcp.exe"], resaver: ["resaverpp", "ReSaver++", "resaverpp-cli.exe"],
    ffmpeg: ["ffmpeg", "ffmpeg", "ffmpeg.exe"], pitfalls: ["pitfalls", "Papyrus Pitfalls", "papyrus-pitfalls.exe"] };
  // Concord's texts name commands in backticks (`papyrus lint`): shown as code, never as raw backticks (test_noai 20)
  const ticks = (t) => esc(t).replace(/`([^`]+)`/g, "<code>$1</code>");
  // a Windows path may break after each backslash rather than inside a word (test_ai 8)
  const pathBreaks = (t) => esc(t).replace(/\\/g, "\\<wbr>");
  function normApp(x) {
    return { ...x, found_by: joinList(x.found_by), looked_in: joinList(x.looked_in), concord: !!x.concord, one_click: !!x.one_click };
  }
  function normRow(r) {
    const o = { ...r };
    if (typeof o.link === "string") o.link = { url: o.link, label: o.link_label || (o.need === "required" || o.name.length > 28 ? "Its page" : "Get " + o.name.replace(/^A /, "")) };
    const sa = STANDALONE[o.id];
    if (!o.kind) o.kind = sa ? "standalone" : /^a mod\b/i.test(o.fix || "") ? "mod" : o.app ? "app" : o.need === "required" ? "system" : "own";
    if (sa) { o.tool = o.tool || sa[0]; o.folder = o.folder || sa[1]; o.exe = o.exe || sa[2]; }
    // where a standalone tool was found (ToolFinder's words): "the path you set" = picked by the person
    if (!o.where && o.found_in) o.where = /you set|picked/i.test(o.found_in) ? "picked" : /tools folder/i.test(o.found_in) ? "folder" : "other";
    if (o.status === "off" && o.id !== "housecarl") o.status = "warn";   // houseCARL off = "Do not use houseCARL"
    // slim release: Codex (one click in the CLI) gets lines to copy in the window, so its "Do this" says so
    if (o.app && o.part === "server" && !ONE_CLICK.includes(o.app) && o.status !== "ok")
      o.fix = "Press Show the lines, paste them into the file named there, then press Check again.";
    return o;
  }
  function normSetup(d) {
    const rows = (d.rows || (d.checks || []).filter((x) => x.need)).map(normRow);
    // preflight = the S0 checks (setup.json ids: mcm_recorder, skyrimnet, nexus...) that have no checklist row
    return { ...d, checks: rows, preflight: d.rows ? d.checks || [] : [], ai_apps: (d.ai_apps || []).map(normApp), hidden: (d.hidden || []).map((h) => typeof h === "string" ? h : h.name) };
  }
  const normed = (r, f) => r.ok ? { ok: true, data: f(r.data) } : r;
  const setupArgs = (mode, apps) => ["setup", "--json", "--mode", mode].concat(apps && apps.length ? ["--apps", apps.join(";")] : []);
  let asking = null;   // the setup call under way: a second page that wants the same answer waits for it
  let lastSetup = null, savedTried = false, setupAge = 0;   // setupAge: up by one each time the answers are forgotten
  const untimed = (d) => JSON.stringify({ ...d, taken: "" });
  function setup(a, mode, apps) {
    const args = setupArgs(mode, apps), key = args.join("\u0001"), age = setupAge;
    if (asking && asking.key === key && asking.age === age) return asking.p;
    const mine = { key, age };
    asking = mine;
    mine.p = (async () => {
      try {
        const r = normed(await callJson(a, args), normSetup);
        if (age === setupAge) {
          lastSetup = r.ok ? { key, at: Date.now(), r } : null;
          // Home and the checks read state\setup.json only at start: a fresh answer tells them about houseCARL at once
          const hc = r.ok && C.noHc && C.app && C.noHc.rowOf(r.data);
          if (hc) C.noHc.know(hc.status, hc.detail);
        }
        return r;
      } finally { if (asking === mine) asking = null; }
    })();
    return mine.p;
  }
  // "Do not use houseCARL" was switched: the kept answer shows it at once (off) and is read again behind it
  function houseCarlSwitched(off) {
    const kept = lastSetup;
    forgetSetup();
    if (!off || !kept || !kept.r.ok) return;
    const checks = kept.r.data.checks.map((c) => c.id !== "housecarl" ? c : { ...c, status: "off", where: "none", found_in: null, fix: null, tech: null, detail: "switched off by you; nothing was deleted" });
    lastSetup = { key: kept.key, at: Date.now() - 16000, r: { ok: true, data: { ...kept.r.data, checks } } };
  }
  // the answer read in the last two minutes with the same mode (any apps: the counts and tools do not depend on them),
  // else a fresh one (test_noai finding 9b: Get ready -> First check took 20 s for the same answer)
  async function setupRecent(a, mode, apps) {
    if (lastSetup && Date.now() - lastSetup.at < 120000 && lastSetup.key.split("\u0001")[3] === mode) return lastSetup.r;
    return setup(a, mode, apps);
  }
  const forgetSetup = () => { lastSetup = null; savedTried = true; setupAge++; };
  // Settings and Your tools: the last answer of this mode (up to 10 minutes old) at once, and a fresh one read behind it
  // when it is older than 15 s; then(fresh) runs when that one differs, so the page draws again from it (no-AI re-test
  // 21 Dec, B10: about 18 s on every open). A connect, a tool set or Check again forgets it (forgetSetup).
  function setupCached(a, mode, then) {
    const hit = lastSetup && lastSetup.r.ok && lastSetup.key.split("\u0001")[3] === mode && Date.now() - lastSetup.at < 600000 ? lastSetup : null;
    if (!hit) return null;
    if (Date.now() - hit.at > 15000) {
      const before = untimed(hit.r.data);
      setup(a, mode).then((r) => { if (r.ok && untimed(r.data) !== before && then) then(r); }).catch(() => null);
    }
    return { r: hit.r, age: Math.round((Date.now() - hit.at) / 1000) };
  }
  // the first open of a window has no answer yet: the one the last check of this mode left in the workspace (up to a day
  // old) stands in while a fresh one is read (over 2 s on 4,000 mods). Used once, and never after something changed;
  // then() also runs when the fresh check fails, so its error shows instead of the old answer
  async function setupSaved(a, mode, then) {
    if (lastSetup || savedTried) return null;
    savedTried = true;
    const d = await a.read("state\\checklist.json").catch(() => null);
    if (!d || !d.rows || d.mode !== mode || !(Date.now() - Date.parse(d.taken) < 86400000)) return null;
    const r = { ok: true, data: normSetup(d) }, before = untimed(r.data);
    setup(a, mode).then((x) => { if ((!x.ok || untimed(x.data) !== before) && then) then(x); }).catch(() => { if (then) then(null); });
    return { r, age: Math.round((Date.now() - Date.parse(d.taken)) / 1000) };
  }
  // the mode step runs before any workspace: the AI apps alone (setup without a workspace answers ai_apps only: B1)
  const aiApps = async (a) => normed(await callJson(a, ["setup", "--json", "--apps-only"]), (d) => ({ ai_apps: (d.ai_apps || []).map(normApp) }));
  function normInstance(x) {
    const c = x.check && typeof x.check === "object" ? x.check : null;
    return { ...x, check: c ? c.verdict : x.check, selected: x.selected || x.selected_profile, found_by: x.found_by || ["global"], profiles: x.profiles || [] };
  }
  const instances = async (a, picked) => normed(await callJson(a, ["instances", "--json"].concat(picked && picked.length ? ["--picked", picked.join(";")] : [])),
    (d) => ({ ...d, instances: (d.instances || []).map(normInstance) }));
  const checkFolder = async (a, path) => normed(await callJson(a, ["instances", "--check", path, "--json"]), (v) => ({ ...v, profiles: v.profiles || [], used_by: v.used_by || [] }));

  // ---------- the window's own settings (adapter.settings) ----------
  let cache = null;
  async function settings(a, fresh) { if (!cache || fresh) cache = await a.settings(); return cache; }
  async function set(a, key, value) { await a.setSetting(key, value); if (cache) cache[key] = value; }

  // ---------- dialogs and toasts: web A's when it has them, else a plain one into #scrim/#modal ----------
  function modal(html) {
    if (C.ui && C.ui.openModal && $("#modal")) {
      C.ui.openModal(html);
      const m = $("#modal");
      $$("[data-close]", m).forEach((b) => b.addEventListener("click", closeModal));
      const first = $("[data-autofocus]", m); if (first) first.focus();
      return m;
    }
    let scrim = $("#scrim");
    if (!scrim) {
      scrim = document.createElement("div");
      scrim.id = "scrim"; scrim.className = "scrim"; scrim.setAttribute("role", "dialog"); scrim.setAttribute("aria-modal", "true"); scrim.setAttribute("aria-labelledby", "modal-title");
      scrim.innerHTML = '<div class="modal" id="modal"></div>';
      document.body.appendChild(scrim);
    }
    const m = $("#modal");
    m.innerHTML = html;
    scrim.classList.add("on");
    const first = $("[data-autofocus]", m) || $("[data-close]", m) || $("button", m);
    if (first) first.focus();
    $$("[data-close]", m).forEach((b) => b.addEventListener("click", closeModal));
    return m;
  }
  function closeModal() { if (C.ui && C.ui.closeModal) return C.ui.closeModal(); const s = $("#scrim"); if (s) s.classList.remove("on"); }
  document.addEventListener("keydown", (e) => { if (e.key === "Escape") closeModal(); });
  function toast(text) {
    if (C.ui && C.ui.toast) return C.ui.toast(text);
    let t = $("#b-toast");
    if (!t) { t = document.createElement("div"); t.id = "b-toast"; t.className = "toast cmdtoast"; t.setAttribute("role", "status"); document.body.appendChild(t); }
    t.innerHTML = text;
    clearTimeout(t._h); t._h = setTimeout(() => t.remove(), 4000);
  }

  // ---------- the folder check (M21): one verdict -> the words of DESIGN 4.1 ----------
  const name = (p) => String(p || "").split("\\").filter(Boolean).pop() || p;
  const VERDICT = {
    "ok": ["good", "Mod Organizer found", (c) => `<p><span class="mono small">${esc(c.path)}</span>: ${esc(c.title || name(c.use || c.path))}, ${c.profiles.length} profile${c.profiles.length === 1 ? "" : "s"}. It is in the list now and selected.</p>`],
    "inside-mo2": ["good", "Using the Mod Organizer folder around it", (c) => `<p>You dropped a folder inside Mod Organizer (its <b>${esc(name(c.path))}</b> folder). Concord uses the folder that holds it:</p><div class="pathbox">${esc(c.use)}</div><p class="small muted">Not the one you meant? Drop or pick another folder.</p>`],
    "not-mo2": ["bad", "No Mod Organizer in this folder", () => `<p>There is no <code>ModOrganizer.ini</code> here. Pick the folder that has <b>ModOrganizer.exe</b> in it. For a Wabbajack list, that is the folder you installed the list into.</p>`],
    "global-exe": ["bad", "This Mod Organizer keeps its lists elsewhere", () => `<p>This Mod Organizer keeps its lists in its own instance folders. Those are in the list on the left. If the list is empty, start MO2 once and create an instance.</p>`],
    "vortex": ["bad", "This is a Vortex folder", () => `<p>Concord reads Mod Organizer 2 lists for now, so it cannot use a Vortex setup. If you also have MO2 (for example a Wabbajack list), pick that folder instead.</p>`],
    "game-folder": ["bad", "This is Skyrim's own folder", (c) => `<p>This is the game, not Mod Organizer. Pick the folder that has <b>ModOrganizer.exe</b> in it.</p>${(c.used_by || []).length ? `<p class="small">The MO2 in <span class="mono">${esc(c.used_by[0])}</span> plays this game folder.</p><button class="btn" data-b-use="${esc(c.used_by[0])}">Use that one</button>` : ""}`],
    "other-game": ["bad", "This Mod Organizer is set up for another game", (c) => `<p>This Mod Organizer is set up for ${esc(c.game || "another game")}. Concord reads Skyrim Special Edition and Skyrim VR lists. Pick the Mod Organizer you use for Skyrim.</p>`],
    "no-profiles": ["bad", "This Mod Organizer has no profiles yet", () => `<p>Start it once (for a Wabbajack list: ModOrganizer.exe in the list's folder), let it finish setting up, then pick this folder again.</p>`],
    "wabbajack-app": ["bad", "This is Wabbajack itself, not a list", () => `<p>Pick the folder you installed the list into (Wabbajack calls it the "Installation Location"). The lists Wabbajack knows about are under <b>Also found</b>.</p>`],
    "not-a-folder": ["bad", "That is a file, not a folder", () => `<p>Drop the folder, or ModOrganizer.exe from it.</p>`],
    "not-found": ["bad", "This folder is not there any more", () => `<p>Pick or drop the folder again.</p>`],
    "unreadable": ["bad", "Windows did not let Concord open this folder", () => `<p>Pick another folder, or check that your Windows account can open this one.</p>`],
  };
  const isGood = (v) => v === "ok" || v === "inside-mo2";
  function verdictBox(c, extra) {
    const [kind, title, body] = VERDICT[c.verdict] || VERDICT["not-mo2"];
    const norm = { ...c, profiles: c.profiles || [] };
    return kind === "good" ? `<div class="panel okbox" role="status"><h3>&#x2714; ${title}</h3>${body(norm)}${extra || ""}</div>`
      : `<div class="err" role="alert"><h3>&#x2716; ${title}</h3><p class="small muted">You ${c.how === "picked" ? "picked" : "dropped"}: <span class="mono">${esc(c.path)}</span></p>${body(norm)}${extra || ""}</div>`;
  }
  const dropVeil = () => `<div class="dropveil" aria-hidden="true"><div><div class="b-icon40">&#x2B07;</div><b>Drop your Mod Organizer folder</b><div class="muted">Anywhere on this window. Concord checks it before using it.</div></div></div>`;

  // Drag and drop on setup's Find MO2 step and on Settings > Your list (DESIGN 8, round 5: the host takes the drop,
  // route B, and posts "drag" { over } and "drop" { target, verdict }). The page only cancels the browser's own drop so
  // it never navigates to the file, shows the veil, and hands the verdict to onVerdict. Returns the cleanup function.
  // opts.veil false (Settings, tooldrop020): no full-window "Drop your Mod Organizer folder" veil, which hid the page's
  // other drop zones (a tool's row, the logs folder); the zones are outlined while something is dragged instead
  function wireDrop(a, target, onVerdict, opts) {
    let veil = null;
    const show = (on) => {
      if (opts && opts.veil === false) { document.body.classList.toggle("b-dragging", !!on); return; }
      if (on && !veil) { const d = document.createElement("div"); d.innerHTML = dropVeil(); veil = d.firstElementChild; document.body.appendChild(veil); }
      if (!on && veil) { veil.remove(); veil = null; }
    };
    const over = (e) => { e.preventDefault(); show(true); };
    const leave = (e) => { if (!e.relatedTarget) show(false); };
    const drop = (e) => {
      e.preventDefault(); show(false);
      // route A as the spare: the host reads the File objects' paths when it supports postMessageWithAdditionalObjects
      if (a.dropFiles && e.dataTransfer && e.dataTransfer.files.length) a.dropFiles(target, e.dataTransfer.files);
    };
    const esc_ = (e) => { if (e.key === "Escape") show(false); };
    document.addEventListener("dragover", over); document.addEventListener("dragleave", leave); document.addEventListener("drop", drop); document.addEventListener("keydown", esc_);
    const offDrag = a.on("drag", (d) => show(!!(d && d.over)));
    const offDrop = a.on("drop", (d) => { show(false); if (d && d.verdict && (!d.target || d.target === target)) onVerdict({ path: d.path, ...(typeof d.verdict === "string" ? { verdict: d.verdict, profiles: [] } : d.verdict), how: "dropped" }); });
    return () => {
      show(false);
      document.removeEventListener("dragover", over); document.removeEventListener("dragleave", leave); document.removeEventListener("drop", drop); document.removeEventListener("keydown", esc_);
      offDrag(); offDrop();
    };
  }

  // Pick another folder...: the host's folder picker, then the same check as a drop
  async function pickAndCheck(a) {
    if (!a.pickFolder) return { error: { exit_code: null, first_line: "This window cannot open a folder picker yet", tail: [] } };
    let got;
    try { got = await a.pickFolder({ target: "setup", title: "Pick your Mod Organizer folder (the one with ModOrganizer.exe in it)" }); }
    catch (e) { return { error: { exit_code: null, first_line: (e && e.message) || String(e), tail: [] } }; }
    if (!got) return null;
    // the host runs the folder check on a pick and answers { path, verdict | final }; a bare path is checked here
    if (typeof got === "object") {
      const v = got.final || got.verdict;
      if (v && typeof v === "object") return { verdict: { path: got.path, ...v, how: "picked" } };
      if (typeof v === "string") return { verdict: { path: got.path, verdict: v, profiles: [], how: "picked" } };
      got = got.path;
    }
    const r = await checkFolder(a, got);
    return r.ok ? { verdict: { ...r.data, how: "picked" } } : { error: r.error };
  }

  // ---------- AI apps (setup --json ai_apps[], read only) ----------
  const oneClick = (app) => ONE_CLICK.includes(app.id);
  const appName = (apps, id) => ((apps || []).find((x) => x.id === id) || { name: id }).name;

  // the confirm dialog for Claude Code: the exact change (connect --dry-run prints it), what stays, how to undo; the
  // command runs only with the dialog's one-time token (DESIGN 8, "write token")
  const CONNECT_TEXT = {
    server: { title: "Add Concord to Claude Code?", undoTitle: "Remove Concord from Claude Code?", intro: "Concord runs Claude Code's own command for this:",
      stays: ["It adds one entry named <b>concord</b> to your Claude Code settings, for every folder you work in.", "Nothing else in your Claude Code settings changes. Your other servers stay as they are."],
      undo: "Remove (here or in Settings) runs Claude Code's own remove command for the <b>concord</b> entry.",
      after: "Afterwards: start a new Claude Code session, or type <span class=\"mono\">/mcp</span> in a running one, and Concord is in the list." },
    plugin: { title: "Add Concord's plugin to Claude Code?", undoTitle: "Remove Concord's plugin from Claude Code?", intro: "The plugin brings Concord's skills (step-by-step guides Claude follows for each kind of check) and three helpers for the long settle work. It ships inside Concord's own folder. Concord runs:",
      stays: ["Nothing outside Claude Code's plugin list changes."],
      undo: "Remove uninstalls the plugin, then takes Concord's plugin folder off Claude Code's list.",
      after: "Afterwards: start a new Claude Code session." },
    housecarl: { title: "Add houseCARL to Claude Code?", undoTitle: "Remove houseCARL from Claude Code?", intro: "Concord runs Claude Code's own command for this, with the houseCARL it found:",
      stays: ["It adds one entry named <b>housecarl</b> to your Claude Code settings, so your AI app can read records and plugins through houseCARL too.", "Nothing else in your Claude Code settings changes."],
      undo: "Remove (here or in Settings) runs Claude Code's own remove command for the <b>housecarl</b> entry.",
      after: "Afterwards: start a new Claude Code session, or type <span class=\"mono\">/mcp</span> in a running one." },
    // not an AI app: `connect mo2 --part button` copies files, so the pop-up lists the files themselves (Mo2Button.cs)
    button: { files: true, where: "Mod Organizer", thing: "the Concord button", title: "Add a button to Mod Organizer?", undoTitle: "Remove the button from Mod Organizer?", intro: "Concord copies these files into Mod Organizer's plugins folder:",
      stays: ["It adds <b>Concord</b> to Mod Organizer's Tools menu. The button opens this window for the list and profile you have open there.", "After the game closes with a new crash log, Mod Organizer shows one line you can close. You can switch it off in Mod Organizer: Settings, Plugins, Concord.", "Nothing else in Mod Organizer changes. Your mods, profiles and load order are not touched."],
      undo: "Remove (here or in Settings) takes these files out again.",
      undoIntro: "Concord deletes these files from Mod Organizer's plugins folder:", undoStays: "Only files Concord copied there are deleted. A file you changed stays.",
      after: "<b>Close Mod Organizer and start it again afterwards.</b> It looks for new plugins only when it starts.", undoAfter: "If Mod Organizer is open, the button goes away when you start it again." },
  };
  // which list Claude Code's concord uses (p402 Q2): the PC's default (status --json default_workspace, last-workspace.txt),
  // not the window's. One line, only when it can surprise: another list is the default, or this MO2 has several lists;
  // one list that is the default (or no default yet) says nothing
  const sameDir = (p, q) => String(p || "").replace(/[\\/]+$/, "").toLowerCase() === String(q || "").replace(/[\\/]+$/, "").toLowerCase();
  function listNote(st) {
    if (!st || typeof st !== "object") return "";
    const shown = st.workspace || st.root, def = st.default_workspace && st.default_workspace.workspace ? st.default_workspace : null;
    const lists = Array.isArray(st.lists) ? st.lists.filter(Boolean) : [];
    const other = def && shown && !sameDir(def.workspace, shown);
    if (!other && lists.length < 2) return "";
    const here = st.profile || name(shown);
    const ask = (p) => `To switch, ask Claude Code to use the <b>${esc(p)}</b> list (it runs Concord's init for that profile).`;
    if (other) {
      const theirs = def.profile && def.profile !== here ? def.profile : name(def.workspace);
      return `<p class="small" data-part="list-note">Claude Code uses this PC's default list, <b>${esc(theirs)}</b>, not <b>${esc(here)}</b> shown here. ${ask(here)}</p>`;
    }
    const another = lists.find((p) => p !== here) || lists[0];
    if (!def) return `<p class="small" data-part="list-note">Claude Code has no default list on this PC yet. To give it one, ask Claude Code to use the <b>${esc(here)}</b> list (it runs Concord's init for that profile).</p>`;
    return `<p class="small" data-part="list-note">Claude Code uses this PC's default list, <b>${esc(here)}</b> (the one shown here). ${ask(another)}</p>`;
  }

  // mode: "" (add), "undo" (remove), "replace" (a "concord" entry that starts another Concord: remove it, add this one)
  async function openConnect(a, app, part, undoOrMode, after) {
    const t = CONNECT_TEXT[part];
    const mode = undoOrMode === true ? "undo" : undoOrMode || "", undo = mode === "undo", replace = mode === "replace";
    const args = ["connect", app, "--part", part].concat(undo ? ["--undo"] : replace ? ["--replace"] : []);
    const where = t.where || "Claude Code", thing = t.thing || "Concord";
    const title = replace ? "Replace the concord entry in Claude Code?" : undo ? t.undoTitle : t.title;
    const m = modal(`<h2 id="modal-title">${title}</h2><p class="muted">Reading the exact change&hellip;</p>
      <div class="row end mt12"><button class="btn ghost" data-close>Cancel</button></div>`);
    // `connect ... --dry-run --json`: { state, message, changes: [{ kind: run|append|..., target, text }], notes } (Connect.cs)
    const dry = await callJson(a, args.concat(["--dry-run", "--json"]));
    const ok = dry.ok && dry.data.state !== "unavailable" && dry.data.state !== "failed";
    const err = ok ? null : dry.ok ? { exit_code: dry.data.exit, first_line: dry.data.message, tail: dry.data.notes || [] } : dry.error;
    const shown = ok ? (dry.data.changes || []).map((c) => t.files ? c.target : c.text).join("\n") : "";
    // no `claude` on PATH (rctest1221): the lines to run in a terminal, since the message says to run them
    const byHand = !ok && dry.ok && dry.data.state === "unavailable" && (dry.data.changes || []).some((c) => c.kind === "run")
      ? dry.data.changes.filter((c) => c.kind === "run").map((c) => c.text).join("\n") : "";
    // what a player added to the entry that is replaced (Connect.cs OwnSettings: names only, a value may be a key)
    const names = ((dry.ok && dry.data.own_settings) || []).map((n) => `<b>${esc(n)}</b>`).join(", ");
    const own = !names ? "" : dry.data.own_settings_stay ? `<li data-part="own-settings">You added settings to this entry. They go along: ${names}.</li>`
      : `<li data-part="own-settings">You added settings to this entry, and they are not taken along: ${names}. ${dry.data.own_settings_file
        ? `Concord keeps the old entry in <span class="mono">${esc(dry.data.own_settings_file)}</span>, so you can add them again.` : "Write them down first and add them again afterwards."}</li>`;
    // exists-outside: a "concord" entry that starts ANOTHER Concord; never "done", never removed by Remove; its words, and
    // Replace offered only from the add side
    const outside = ok && dry.data.state === "exists-outside";
    const nothing = ok && (dry.data.state === "already" || dry.data.state === "not-added" || outside || (t.files && dry.data.state === "edited"));
    m.innerHTML = `<h2 id="modal-title">${title}</h2>
      ${outside ? `<p>${esc(dry.data.message)}</p><p class="small">${t.files ? "Concord leaves that folder as it is." : undo ? "Concord leaves that entry alone: it was not added by this Concord." : part === "server" ? "Concord leaves it alone unless you replace it. Replace it only if you no longer use the other Concord." : "It is your own entry: Concord leaves it as it is. If it works for you, there is nothing to do."}</p>`
        : nothing ? `<p>${esc(dry.data.message)}</p>` : ok ? `<p>${undo && t.undoIntro ? t.undoIntro : undo || replace ? "Concord runs Claude Code's own commands for this:" : t.intro}</p><div class="pathbox b-prewrap">${esc(shown)}</div>
      <ul>${undo && t.undoStays ? `<li>${t.undoStays}</li>` + (dry.data.notes || []).map((n) => `<li>${esc(n)}</li>`).join("") : undo ? `<li>Only ${part === "plugin" ? "Concord's plugin" : `the <b>${part === "housecarl" ? "housecarl" : "concord"}</b> entry`} this Concord added is taken out. Nothing else in your Claude Code settings changes.</li>`
        : replace ? "<li>The <b>concord</b> entry that starts the other Concord is removed, then this one is added. Nothing else changes.</li>" + own + "<li><b>To undo:</b> Remove takes this one out; add the other one back in its own way.</li>"
        : t.stays.map((s) => `<li>${s}</li>`).join("") + own + `<li><b>To undo:</b> ${t.undo}</li>`}</ul>
      ${undo ? (t.undoAfter ? `<p class="small">${t.undoAfter}</p>` : "") : `<p class="small">${t.after}</p>`}${undo || part !== "server" ? "" : listNote(C.app && C.app.status)}` : byHand ? `<p>Concord could not find Claude Code's <span class="mono">claude</span> command on this PC, so it cannot run it for you. Nothing was changed. Run ${byHand.includes("\n") ? "these lines" : "this line"} in a new terminal yourself (it is Claude Code's own command), then press Check again:</p><div class="pathbox b-prewrap" data-part="by-hand">${esc(byHand)}</div>${own && `<ul>${own}</ul>`}`
        : errorBox(undo ? "Concord could not prepare the removal" : "Concord could not prepare the change", err)}
      <div class="row end mt12"><span class="copied" aria-live="polite" data-b-copied></span><button class="btn ghost" data-close>Cancel</button>${byHand ? `<button class="btn" data-b-copyhand>Copy</button>` : ""}${outside && !undo && part === "server" ? `<button class="btn" data-b-replace>Replace it&hellip;</button>` : ""}${ok && !nothing ? `<button class="btn primary" data-b-go>${undo ? "Remove it" : replace ? "Replace it" : "Add it"}</button>` : ""}</div>
      ${cmd(args.join(" ") + "   (the dry run above; the button runs it)")}`;
    $$("[data-close]", m).forEach((b) => b.addEventListener("click", closeModal));
    const hand = $("[data-b-copyhand]", m);
    if (hand) hand.addEventListener("click", async () => { await a.copyText(byHand); $("[data-b-copied]", m).textContent = "Copied."; });
    const rep = $("[data-b-replace]", m);
    if (rep) rep.addEventListener("click", () => openConnect(a, app, part, "replace", after));
    const go = $("[data-b-go]", m);
    if (!go) return;
    go.focus();
    go.addEventListener("click", async () => {
      go.disabled = true;
      try {
        // a write: the host runs it only with a one-time token for exactly these arguments
        // without --yes connect only shows the change (Connect.cs "needs-yes"); the token covers exactly these arguments
        const run = args.concat(["--yes"]);
        const { token } = await a.token(run);
        const { job_id } = await a.run({ title: (undo ? `Remove ${thing} from ` : replace ? `Replace ${thing} in ` : `Add ${thing} to `) + where, steps: [{ id: "connect", label: title, args: run }] }, { tokens: { connect: token } });
        closeModal();
        toast(`&#x23F3; ${undo ? "Removing" : replace ? "Replacing" : "Adding"} ${thing} ${undo ? "from" : replace ? "in" : "to"} ${where}. The checklist updates when it is done.`);
        if (after) after(job_id);
      } catch (e) {
        m.innerHTML = errorBox("Concord could not make the change", { exit_code: null, first_line: (e && e.message) || String(e), tail: [] }) + `<div class="row end"><button class="btn" data-close>Close</button></div>`;
        $$("[data-close]", m).forEach((b) => b.addEventListener("click", closeModal));
      }
    });
  }

  // "Lines to copy" for Codex and the other apps (slim release, Q9): `connect <app> --print` prints the entry in that
  // app's own shape and the file it goes into; the window shows and copies it, and writes nothing
  async function openCopy(a, app) {
    const args = ["connect", app.id, "--print"];
    const m = modal(`<h2 id="modal-title">Add Concord to ${esc(app.name)} yourself</h2><p class="muted">Reading the lines&hellip;</p><div class="row end"><button class="btn ghost" data-close>Close</button></div>`);
    const r = await callJson(a, args.concat(["--json"]));
    if (!r.ok) {
      m.innerHTML = `<h2 id="modal-title">Add Concord to ${esc(app.name)} yourself</h2>${errorBox("Concord could not print the lines", r.error)}<div class="row end"><button class="btn" data-close>Close</button></div>`;
      $$("[data-close]", m).forEach((b) => b.addEventListener("click", closeModal));
      return;
    }
    // `connect <app> --print --json` (Connect.cs Print): changes[0] = { kind: print, target: the file, text: the lines },
    // notes = where to paste, the whole file when it has no such part yet, restart + undo
    const ch = (r.data.changes || [])[0] || {};
    const p = { file: r.data.file || ch.target, lines: ch.text || "", notes: r.data.notes || [] };
    m.innerHTML = `<h2 id="modal-title">Add Concord to ${esc(app.name)} yourself</h2>
      <p>Concord does not change ${esc(app.name)}'s settings for you. Copy these lines into:</p>
      <div class="pathbox">${esc(p.file)}</div>
      <div class="pathbox b-pre" id="b-lines">${esc(p.lines)}</div>
      <ul>${p.notes.length ? p.notes.map((x) => `<li class="b-prewrap">${esc(x)}</li>`).join("") : `<li>Then start a new ${esc(app.name)} session. To undo: delete those lines again.</li>`}</ul>
      <div class="row end mt12"><span class="copied" id="b-copied" aria-live="polite"></span><button class="btn ghost" data-close>Close</button><button class="btn primary" data-b-copy data-autofocus>Copy the lines</button></div>
      ${cmd(args.join(" ") + "   (prints the lines; writes nothing)")}`;
    $$("[data-close]", m).forEach((b) => b.addEventListener("click", closeModal));
    const copy = $("[data-b-copy]", m);
    copy.focus();
    copy.addEventListener("click", async () => { await a.copyText(p.lines); $("#b-copied", m).textContent = "Copied. Paste them into the file, then press Check again."; });
  }

  // ---------- checklist rows (setup --json --mode, M22) ----------
  // row: { id, need: required|suggested, modes[], app, status: ok|warn|missing|info|todo, detail, adds, fix, link, without,
  //        action, kind: standalone|mod|mo2plugin|app|system, folder, exe, where, tech }
  const linkOf = (r) => !r.link ? null : typeof r.link === "string" ? { url: r.link, label: r.link_label || "Its page" } : { url: r.link.url || r.link[0], label: r.link.label || r.link[1] };
  function statusBadge(r) {
    if (r.status === "off") return badge("grey", "Switched off");
    if (r.status === "ok") return badge("green", r.app ? "Done" : "Found");
    if (r.status === "warn" && r.app && /replace/.test(r.action || "")) return badge("amber", "Another Concord");
    if (r.status === "warn") return badge("amber", "Check");
    if (r.need === "required") return badge("red", r.status === "todo" ? "To do" : "Missing");
    return badge("amber", r.status === "todo" ? "Not added" : "Not found");
  }
  // Room for later releases (tool tips "Needs / Works better with", M29; a dropped zip installs the tool, M28):
  // they hang under a tool row from here, so the rows themselves do not change shape
  C.toolRowLater = C.toolRowLater || (() => "");

  // what can be left out: never a required row, never one that is there
  const canSkip = (r) => r.status !== "ok" && r.need === "suggested" && r.id !== "housecarl";
  // the actions of one row; ctx = { apps, mode } (apps: ai_apps[] for the app names)
  function rowActions(r, ctx) {
    const done = r.status === "ok", out = [];
    const app = r.app && (ctx.apps || []).find((x) => x.id === r.app);
    if (r.app && app) {
      const part = r.part || (r.action && r.action.part) || "server";
      if (r.status === "warn" && /--replace/.test(r.action || "") && oneClick(app)) {
        out.push(`<button class="btn" data-b-connect="${esc(app.id)}|${esc(part)}|replace">Replace&hellip;</button>`);
      } else if (part === "housecarl" && !done && !r.action) {
        // houseCARL is not on this PC yet: get it first; the Add button comes once Concord finds it
        const l = linkOf(r);
        // the user's own entry starts a file that is gone: getting houseCARL again would not repair it
        if (r.status === "warn") out.push(`<span class="small">${esc(r.fix || "")}</span>`);
        else if (l) out.push(`<a class="btn" href="${esc(l.url)}" data-ext="1" rel="noopener">${esc(l.label)} &#x2197;</a>`);
      } else if (done && !r.action) {
        // the user's own entry (setup --json gives it no action): it works, Concord did not add it, so no Remove (AI re-test B2)
        out.push(`<span class="small muted">Your own entry</span>`);
      } else if (oneClick(app) && CONNECT_TEXT[part]) {
        out.push(done ? `<button class="btn ghost" data-b-connect="${esc(app.id)}|${esc(part)}|undo">Remove</button>`
          : `<button class="btn${r.need === "required" ? " primary" : ""}" data-b-connect="${esc(app.id)}|${esc(part)}">${esc((r.action && r.action.label) || (part === "plugin" ? "Add the plugin" : part === "housecarl" ? "Add houseCARL" : "Add to " + app.name))}&hellip;</button>`);
      } else if (!done && part === "server") {
        out.push(`<button class="btn${r.need === "required" ? " primary" : ""}" data-b-copy="${esc(app.id)}">Show the lines&hellip;</button>`);
      }
    } else if (r.id === "mo2_button") {
      // --undo on a row that is not done: a file was changed since, only Remove helps
      if (r.action) out.push(done || /--undo/.test(r.action) ? `<button class="btn ghost" data-b-connect="mo2|button|undo">Remove&hellip;</button>`
        : `<button class="btn" data-b-connect="mo2|button">${r.status === "warn" ? "Update the button" : "Add a button"}&hellip;</button>`);
    } else if (r.status === "off") {
      out.push(C.noHc.useAgain());
    } else if (!done) {
      // a helper program Concord runs has its three ways in the row below (toolways.js)
      const l = r.kind === "standalone" ? null : linkOf(r);
      if (l) out.push(`<a class="btn" href="${esc(l.url)}" data-ext="1" rel="noopener">${esc(l.label)} &#x2197;</a>`);
      if (r.id === "housecarl") out.push(C.noHc.goWithout());
    }
    // Skip is remembered for this list (Get ready keeps those rows under "Skipped by you"); houseCARL has "Go on without it"
    if (canSkip(r)) out.push(ctx.skipped ? `<button class="btn" data-b-unskip aria-label="Bring it back: ${esc(r.name)}">Bring it back</button>` : `<button class="btn ghost" data-b-skip aria-label="Skip ${esc(r.name)}">Skip</button>`);
    return out.join("");
  }
  // a required row that is only a note: MO2 has another profile selected
  const isNote = (r) => r.id === "mo2" && r.status === "warn";
  function ckRow(r, ctx) {
    const done = r.status === "ok", note = isNote(r);
    const helper = r.kind === "standalone" && r.status !== "off" && r.tool, drop = helper ? ` data-drop="settool:${esc(C.B.toolId(r.tool))}"` : "";
    const place = helper ? `<div class="row b-mt4"><button class="btn ghost" data-b-toolsfolder="${esc(r.tool)}">&#x1F4C2; Open tools folder</button><button class="btn ghost" data-b-recheck>&#x21BB; Check again</button></div>`
      : r.kind === "mod" ? `<div class="small b-mt4">${badge("grey", "A mod")} Install it through Mod Organizer, like your other mods. Concord finds it in your profile.</div>`
      : r.kind === "mo2plugin" ? `<div class="small b-mt4">${badge("grey", "A Mod Organizer plugin")} It comes with its own installer.</div>` : "";
    // what a row still needs stays in sight; where Concord looked, what is lost without it and where it goes open on a click
    // (a list of 16 rows was three screens long, most of it paths)
    const detail = `<span class="small muted">${pathBreaks(r.detail || "")}</span>`;
    const more = done || r.status === "off" ? "" : `
        ${/* a standalone tool's own "Where it goes" box below says what to do with the window's buttons; Concord's fix line
             names command-line steps ("Set folder...", "concord tools set") the window does not have (test_noai 20) */ ""}
        ${r.need !== "required" && r.fix && r.kind !== "mod" && r.kind !== "standalone" && !r.app ? `<div class="small b-mt4">${ticks(r.fix[0].toUpperCase() + r.fix.slice(1))}${/[.!?]$/.test(r.fix) ? "" : "."}</div>` : ""}
        ${r.without ? `<div class="small b-mt4">Without it: ${ticks(r.without)}</div>` : ""}
        ${place}
        ${r.tech ? `<details class="small"><summary class="muted pointer">Technical detail</summary><div class="logtail b-mt4 b-wrap">${esc(r.tech)}</div></details>` : ""}`;
    // a row with nothing else to fold says its reason in sight
    const inSight = done || r.need === "required" || r.status === "warn" || r.status === "off" || !more.trim();
    return `<tr class="${done || note ? "" : r.need === "required" ? "need" : ""}" data-row="${esc(r.id)}"${drop}><td>${statusBadge(r)}</td>
      <td><b>${esc(r.name)}</b>${r.recommended ? ` ${badge("gold", "Recommended")}` : ""}${inSight ? `<br>${detail}` : ""}
        ${!done && r.need === "required" && r.fix ? `<div class="doit${note ? " note" : ""}"><b>${note ? "Note" : r.status === "warn" ? "Your call" : "Do this"}:</b> ${ticks(r.fix)}</div>` : ""}
        ${more.trim() ? `<details class="small" data-part="how"><summary class="muted pointer">${r.status === "warn" || helper ? "More" : "How to get it"}</summary>${inSight ? "" : detail}${more}</details>` : ""}
        ${C.toolRowLater(r)}</td>
      <td class="small">${r.adds ? "Adds: " + ticks(r.adds) : ""}</td>
      <td class="nowrap"><div class="row end">${rowActions(r, ctx)}</div></td></tr>${helper ? `
      <tr class="b-waysrow"${drop}><td colspan="4">${C.B.ways(r.tool, r, { mode: ctx.mode, internet: ctx.internet, page: (linkOf(r) || {}).url, there: r.status !== "missing" })}</td></tr>` : ""}`;
  }
  const ckRows = (rows, ctx) => rows.length ? `<table class="ck"><tbody>${rows.map((r) => ckRow(r, ctx)).join("")}</tbody></table>` : "";
  // the rows that are fine fold into one line with their names
  const ckFold = (label, rows, ctx, part) => rows.length ? `<details class="b-fold" data-part="${part}"><summary class="pointer">${label} <span class="small muted">${rows.map((r) => esc(r.name)).join(" &middot; ")}</span></summary>${ckRows(rows, ctx)}</details>` : "";
  const ckTable = (rows, ctx) => {
    const ok = rows.filter((r) => r.status === "ok");
    return ckRows(rows.filter((r) => r.status !== "ok"), ctx) + ckFold(badge("green", ok.length + " found"), ok, ctx, "found");
  };

  // wires the buttons the rows above draw; onChange() re-reads setup --json (Check again, after a connect)
  function wireRows(root, a, ctx, onChange) {
    $$("[data-b-skip], [data-b-unskip]", root).forEach((b) => b.addEventListener("click", async () => {
      const tr = b.closest("tr"), id = tr.dataset.row, skip = b.hasAttribute("data-b-skip"), name = esc($("b", tr).textContent);
      b.disabled = true;
      try { await a.setSetting("skip", { row: id, on: skip }); }
      catch (e) {
        toast(`&#x2716; ${esc((e && e.message) || String(e))}`);
        // a held file: it counts in this window until it closes, so the page shows it
        if (e && e.code === "settings-held" && ctx.onSkip) return ctx.onSkip(id, skip);
        b.disabled = false;
        return;
      }
      toast(skip ? `${name} is skipped for this list. It stands under <b>Skipped by you</b>.` : `${name} is back in its place.`);
      if (ctx.onSkip) ctx.onSkip(id, skip);
    }));
    $$("[data-b-connect]", root).forEach((b) => b.addEventListener("click", () => {
      const [app, part, mode] = b.dataset.bConnect.split("|");
      openConnect(a, app, part, mode || "", (job) => watchJob(a, job, onChange));
    }));
    $$("[data-b-copy]", root).forEach((b) => b.addEventListener("click", () => openCopy(a, (ctx.apps || []).find((x) => x.id === b.dataset.bCopy) || { id: b.dataset.bCopy, name: b.dataset.bCopy })));
    $$("[data-b-settool]", root).forEach((b) => b.addEventListener("click", () => setTool(a, b.dataset.bSettool, onChange)));
    $$("[data-b-toolsfolder]", root).forEach((b) => b.addEventListener("click", () => openToolsFolder(a, b.dataset.bToolsfolder)));
    $$("[data-b-recheck]", root).forEach((b) => b.addEventListener("click", () => { forgetSetup(); if (onChange) onChange(); }));
  }
  // re-read when a job this page started ends (the connect commands)
  function watchJob(a, jobId, then) {
    let over = false;
    const check = (j) => {
      if (over || !j || j.id !== jobId || j.state === "running") return;
      over = true;
      off();
      forgetSetup();
      // a connect that ended without its change (exit 2: claude gone, another entry) is failed by the adapter (p402 Q3)
      toast(j.state === "done" ? "&#x2714; Done." : `&#x2716; It did not work: ${esc(((j.error && j.error.first_line) || j.state).replace(/`/g, ""))}. Nothing else was changed.`);
      if (then) then(j);
    };
    const off = a.on("job", (d) => check(d && (d.job || d)));
    a.jobs().then((list) => check((list || []).find((j) => j.id === jobId))).catch(() => {}); // it can be over already
  }

  // ---------- standalone tools: Set file... / Clear / Open tools folder (concord tools set, M27) ----------
  async function setTool(a, tool, then) {
    if (!a.pickTool) return toast("This window cannot set a tool's file yet.");
    // a file that is not the tool's program: said on its row, where the button is
    const no = (why) => C.B.toolRefused ? C.B.toolRefused(tool, why) : toast(`&#x2716; Not set: ${esc(why)}. Nothing was changed.`);
    let r;
    try { r = await a.pickTool(tool); } catch (e) { return no((e && e.message) || String(e)); }
    if (r && r.refused) return no(r.refused);
    if (r && r.path) { forgetSetup(); toast(`&#x2714; Concord remembers ${esc(r.path)}.`); if (then) then(); }
  }
  async function clearTool(a, tool, then) {
    if (!a.clearTool) return toast("This window cannot clear a tool's file yet.");
    await a.clearTool(tool);
    forgetSetup();
    toast("Concord forgot that file. Nothing was deleted.");
    if (then) then();
  }
  async function openToolsFolder(a, tool) {
    if (!a.openToolsFolder) return toast("This window cannot open the tools folder yet.");
    try { await a.openToolsFolder(tool || null); } catch (e) {
      toast(e && e.code === "not-supported" ? "This window cannot open the tools folder yet. It is the tools folder inside Concord's own folder."
        : `&#x2716; ${esc((e && e.message) || e)}`);
    }
  }

  // its program is there but gave no answer when Concord started it: not "Not installed", not "Found"
  const notStarting = (row) => !!row && row.status !== "ok" && row.status !== "off" && (/does not start/i.test(row.detail || "") || row.status === "missing" && !!row.found_in);
  // houseCARL's states for Settings and Your tools (DESIGN 10.6, 11.4): Not installed / Does not start / Found / Set by you; and switched off
  function houseCarlState(row) {
    if (row && row.status === "off") return { kind: "off", badge: badge("grey", "Switched off") };
    if (notStarting(row)) return { kind: "broken", badge: badge("amber", "Does not start") };
    if (!row || C.util.houseCarlGone(row)) return { kind: "missing", badge: badge("amber", "Not installed") };
    if (row.where === "picked") return { kind: "set", badge: badge("green", "Set by you") };
    return { kind: "found", badge: row.status === "warn" ? badge("amber", "Check") : badge("green", "Found") };
  }

  // web A's router passes the adapter as ctx.a; web B's pages read ctx.adapter and ctx.parts
  const ctxOf = (ctx) => { ctx.adapter = ctx.adapter || ctx.a; ctx.parts = ctx.parts || []; ctx.rerender = ctx.rerender || (() => window.dispatchEvent(new HashChangeEvent("hashchange"))); return ctx; };

  C.B = {
    ctxOf, HOUSECARL_PAGE, RESAVER_PAGE, ONE_CLICK, callJson, aiApps, normSetup, lines, errorBox, setup, instances, checkFolder, settings, set, modal, closeModal, toast,
    ckFold, VERDICT, isGood, verdictBox, dropVeil, wireDrop, pickAndCheck, oneClick, appName, openConnect, listNote, openCopy, statusBadge, rowActions, isNote, ckRow, ckTable,
    canSkip, wireRows, watchJob, setTool, clearTool, openToolsFolder, houseCarlState, notStarting, name, setupRecent, setupCached, setupSaved, forgetSetup, houseCarlSwitched, ticks, pathBreaks,
  };
})(window.Concord);
