// Settings (DESIGN 4.6, 10.6, 11.4; slim list): how you use Concord, your list (+ drop zone), the Internet switch, the
// tools Concord uses (houseCARL, ReSaver++, the tools folder), the game logs folder (logs.where / logs.pick / logs.reset,
// the CLI's own setting: concord tools set logs), Display (Show commands, larger text, reduce motion, check
// again on start). The window's own settings go through adapter.settings / setSetting; the AI apps' real state and the
// tools' places come from `setup --json --mode` (M22), never from the stored mode.
window.Concord = window.Concord || {};
(function (C) {
  const { esc, badge, cmd, ext, $, $$ } = C.util;
  const B = C.B;

  async function render(ctx) {
    B.ctxOf(ctx);
    const a = ctx.adapter, s = await B.settings(a, true), info = await a.info().catch(() => ({}));
    const m = s.mode === "ai" ? "ai" : "solo", ws = info.workspace;
    // the last answer at once when there is one (fresh behind it: the page draws again if it differs), else a new one
    // #settings/list and #settings/tools are this page too; the page stays where it was, and so does the keyboard
    const here = () => /^#settings(\/|$)/.test(location.hash);
    const again = async () => {
      if (!here()) return;
      const m = $("#main"), at = m ? m.scrollTop : 0, on = !!document.activeElement && document.activeElement.matches("[data-b-change]");
      await ctx.rerender();
      if (!here()) return;
      if ($("#main")) $("#main").scrollTop = at;
      if (on && $("[data-b-change]")) $("[data-b-change]").focus({ preventScroll: true });
    };
    const hit = ws ? B.setupCached(a, m, again) || await B.setupSaved(a, m, again) : null;
    const r = ws ? hit ? hit.r : await B.setup(a, m) : { ok: false, error: null };
    const d = r.ok ? r.data : { checks: [], ai_apps: [] };
    const row = (id) => (d.checks || []).find((x) => x.id === id);
    const logs = a.logsWhere ? await a.logsWhere().then((x) => ({ ok: true, data: x }), (e) => ({ ok: false, error: e })) : null;
    ctx.state = { apps: d.ai_apps || [], ws };
    return `<h1>Settings</h1>
      ${r.ok || !ws ? "" : B.errorBox("Concord could not check your tools", r.error, true)}
      <div class="grid2">
      ${modePanel(m, d.ai_apps || [], d.checks || [], !r.ok && ws)}
      ${listPanel(ws, row("game"), row("skse"), row("mo2_button"))}
      ${internetPanel(s.internet || "ask")}
      ${toolsPanel(row("housecarl"), row("resaver"), d.tools_root, !r.ok && ws, m, s.internet, s.housecarl)}
      ${logsPanel(logs)}
      ${displayPanel(s)}
      ${a.ownShow ? C.own.panel(ws) : ""}
      </div>`;
  }

  // ---------- How you use Concord ----------
  // unread: setup --json failed (the error box above says why): "not checked", not "No AI app found" / "Not found" (polish020)
  function modePanel(m, apps, rows, unread) {
    const found = apps.filter((x) => x.found);
    // the checklist row says when the app's "concord" entry starts another Concord (warn, action --replace; test_ai 1)
    const other = (x) => (rows || []).some((r) => r.app === x.id && r.part === "server" && r.status === "warn" && /--replace/.test(r.action || ""));
    const appRow = (x) => {
      if (other(x)) return `<tr><td><b>${esc(x.name)}</b></td><td>${badge("amber", "Another Concord")}</td><td class="nowrap">${B.oneClick(x) ? `<button class="btn" data-b-connect="${esc(x.id)}|server|replace">Replace&hellip;</button>` : ""}</td></tr>`;
      const action = x.concord
        ? B.oneClick(x) ? `<button class="btn ghost" data-b-connect="${esc(x.id)}|server|undo">Remove&hellip;</button>` : `<button class="btn ghost" data-b-copy="${esc(x.id)}">How to remove&hellip;</button>`
        : B.oneClick(x) ? `<button class="btn" data-b-connect="${esc(x.id)}|server">Add&hellip;</button>` : `<button class="btn" data-b-copy="${esc(x.id)}">Show the lines&hellip;</button>`;
      return `<tr><td><b>${esc(x.name)}</b></td><td>${x.concord ? badge("green", "Concord added") : badge("amber", "Concord not added")}</td><td class="nowrap">${action}</td></tr>`;
    };
    const has = found.filter((x) => x.concord);
    return `<div class="panel"><h3>How you use Concord</h3>
      <label class="pick${m === "ai" ? " on" : ""}"><input type="radio" name="mode" value="ai" ${m === "ai" ? "checked" : ""}> <b>Window and AI app (both)</b>: this window, plus Concord inside your AI app</label>
      <label class="pick${m === "solo" ? " on" : ""}"><input type="radio" name="mode" value="solo" ${m === "solo" ? "checked" : ""}> <b>Window only</b>: this window only</label>
      ${m === "ai" && unread ? `<p class="small muted">Concord could not check your AI apps (the box above says why).</p>` : m === "ai" ? (found.length ? `<table><tbody>${found.map(appRow).join("")}</tbody></table>` : `<p class="small muted">No AI app found on this PC. Concord looked for ${apps.map((x) => esc(x.name)).join(", ")}.</p>`)
        : has.length ? `<p class="small muted">Switching to Window only never removes Concord from an AI app by itself. Each app that has Concord keeps it until you press Remove:</p><table><tbody>${has.map(appRow).join("")}</tbody></table>`
        : `<p class="small muted">No AI app has Concord. Switching to "Window and AI app (both)" lets you add it.</p>`}
      <div class="row mt8"><a class="btn ghost" href="#setup/ready">Open the checklist</a><a class="btn ghost" href="#tools">Your tools</a></div></div>`;
  }

  // ---------- Your list ----------
  // "Add a button to Mod Organizer" / Remove: the checklist's row (setup --json mo2_button); no row, no line
  function buttonLine(r) {
    if (!r) return "";
    const act = B.rowActions({ ...r, need: "" }, {});
    const say = r.status === "ok" ? "Tools &gt; Concord in Mod Organizer opens this window. Not there yet? Close Mod Organizer and start it again." : r.status === "warn" ? esc(r.detail) : r.action ? "Open this window from Mod Organizer's Tools menu, for the list you have open there." : esc(r.detail);
    return `<div class="row mt8" data-part="mo2-button"><span class="grow small"><b>Button in Mod Organizer.</b> ${say}</span>${act}</div>`;
  }
  function listPanel(ws, game, skse, button) {
    if (!ws) return `<div class="panel" data-part="list-panel"><h3>Your list</h3><p>No list is set up yet.</p><a class="btn primary" href="#setup/mo2">Set up Concord&hellip;</a></div>`;
    return `<div class="panel" data-part="list-panel"><h3>Your list</h3><dl class="kv"><dt>MO2</dt><dd class="mono small">${esc(ws.instance)}</dd>
      <dt>Profile</dt><dd>${esc(ws.profile)} <a href="#setup/profile" data-b-change>Change&hellip;</a></dd>
      <dt>Concord's notes</dt><dd class="mono small">${esc(ws.root)}</dd>
      ${C.app.info && C.app.info.concord && C.app.info.concord.version ? `<dt>Concord</dt><dd data-part="concord-version">Version ${esc(C.app.info.concord.version)}</dd>` : ""}
      ${game || skse ? `<dt>Game</dt><dd>${esc([game && game.detail, skse && skse.status === "ok" ? "SKSE " + (skse.version || skse.detail) : skse ? "SKSE: " + skse.detail : ""].filter(Boolean).join(", "))}</dd>` : ""}</dl>
      <p class="small muted">Each profile has its own notes. Switching profile never mixes them. This window names its notes folder in every command it runs, so it never changes which list a command line or Claude Code session uses.</p>
      ${buttonLine(button)}
      <div id="b-check"></div>
      <div class="dropzone slim" data-drop="settings"><b>Another Mod Organizer?</b> Drop its folder here, or <button class="btn ghost" data-b-pick>pick it&hellip;</button></div></div>`;
  }

  // ---------- Internet ----------
  function internetPanel(net) {
    const opt = (v, html) => `<label class="pick${net === v ? " on" : ""}"><input type="radio" name="net" value="${v}" ${net === v ? "checked" : ""}> ${html}</label>`;
    return `<div class="panel"><h3>Internet</h3><p class="small">These Concord lookups can ask Nexus, with no account and no key, and send only what each line says:</p>
      <ul class="small b-list"><li><b>Nexus facts</b>, part of every check that reads the list (once a day: page still online, your file removed, requirements missing). Sent: your mods' Nexus numbers and, for a mod with a very long file list, the numbers of the files you installed. Concord asks Nexus itself, or through houseCARL when it is installed.</li>
        <li><b>The update check</b> (newer versions and changelogs), straight to api.nexusmods.com. Sent: your mods' Nexus numbers.</li>
        <li><b>Ask Nexus</b> in Patch search (which downloads hold a file, which mods need a mod). Sent: the file name or mod number you typed.</li>
        <li><b>Find patches</b>, when you search for patches between your mods. Sent: the names and Nexus numbers of the mods you picked.</li>
        <li><b>Find the exact files</b> on Fix it. Sent: the Nexus numbers of the pages named in its steps.</li>
        <li><b>Saved Nexus pages</b>, when you add or refresh one or search for a patch: the search saves the pages it reads. Sent: the pages' numbers and their files' numbers.</li>
        <li><b>Tracked mods</b> (only when you or your AI app ask for it: <code>concord upstream check</code>). Sent: the Nexus numbers of the mods you track.</li>
        <li><b>Compare with Nexus</b>, when you install a tool's download here (through houseCARL; with Allow, for every download you drop). Sent: the download's checksum (MD5).</li>
        <li><b>Install it for me</b>, for houseCARL, only when you press it: Concord downloads the file from its author's page on GitHub. Sent: only the request for that file.</li>
        <li><b>Newer versions of your helper programs</b> (houseCARL and WHAM), at most once a day: Concord looks at their authors' pages on GitHub. An update is downloaded only when you press Update. Sent: only the request for that page or file.</li></ul>
      ${opt("never", "<b>Never</b>: checks use the Nexus answers Concord already has (with their date); nothing asks the internet")}
      ${opt("ask", "<b>Ask me each time</b> before a check in this window would ask Nexus. The command line and your AI app still ask Nexus without this question; Never stops them too")}
      ${opt("allow", "<b>Allow</b> them without asking")}
      <p class="small muted" data-part="net-cli">With "Ask me each time", Find patches on the command line and in your AI app waits for your yes too.</p></div>`;
  }

  // ---------- Tools Concord uses ----------
  function toolsPanel(hc, rs, toolsRoot, unread, mode, net, picked) {
    if (unread) return `<div class="panel"><h3>Tools Concord uses</h3><p class="small muted">Concord could not check its tools (the box above says why). Try again there.</p></div>`;
    const st = B.houseCarlState(hc);
    // a file picked before that is not used (deleted or moved): it can be forgotten, else its path stays for ever
    const lost = st.kind === "missing" && picked;
    const hcText = st.kind === "off" ? `Concord does not use houseCARL: ${hc.detail}.`
      : st.kind === "missing" ? "Concord could not find housecarl-mcp.exe. Without it, the plugin check and your MCM menus' hotkeys are off; everything else works, and Concord asks Nexus itself for the facts on your mods (mods with a very long file list wait for houseCARL)."
      : st.kind === "broken" ? `${hc.detail}. The plugin check and your MCM menus' hotkeys are off until it starts; everything else works. Install it again with one of the ways below`
      : st.kind === "set" ? `${hc.detail}. Concord remembers this file and tells houseCARL to read this list's Mod Organizer (a new houseCARL does not know which one yet).` : hc.detail;
    const hcLoose = hc && hc.where === "loose" ? `<div class="small b-mt4">${badge("grey", "Tip")} Move it, with the files that came with it, into <span class="mono">tools\\houseCARL</span>, so another tool's files can never overwrite it.</div>` : "";
    const rsOk = rs && rs.status === "ok", rsBad = B.notStarting(rs);
    // a drop on a row sets that tool, anywhere else on the panel Concord works out which tool it is (tooldrop020)
    return `<div class="panel" data-drop="settool:any" data-part="tools-panel"><h3>Tools Concord uses</h3>${B.toolDropMsg("any")}<table><tbody>
      <tr data-row="housecarl" data-drop="settool:housecarl"><td class="tname">houseCARL</td><td>${st.badge}</td><td class="small">${B.pathBreaks(hcText)}<br><span class="muted">Adds: the plugin check and your MCM menus' hotkeys.</span>${hcLoose}
        ${st.kind === "set" || st.kind === "broken" && hc.where === "picked" || lost ? `<div class="row mt6"><button class="btn ghost" data-b-cleartool="housecarl">Clear</button></div>` : ""}
        ${lost ? `<p class="small mt6">The file you picked is not there any more: <span class="mono">${B.pathBreaks(picked)}</span>. Press Clear and Concord forgets it.</p>` : ""}
        <p class="mt6">${C.noHc.offBox(st.kind === "off")}</p>
        ${hc && hc.tech && st.kind === "missing" ? `<details class="small"><summary class="muted pointer">Technical detail</summary><div class="logtail b-mt4 b-wrap">${esc(hc.tech)}</div></details>` : ""}
        ${C.toolRowLater(hc || { id: "housecarl" })}</td></tr>
      ${st.kind === "off" ? "" : `<tr class="b-waysrow" data-ways-row="housecarl" data-drop="settool:housecarl"><td colspan="3">${B.ways("housecarl", hc, { mode, internet: net, there: st.kind !== "missing" && st.kind !== "broken" })}</td></tr>`}
      <tr data-row="resaver" data-drop="settool:resaver"><td class="tname">ReSaver++</td><td>${rsOk ? badge("green", rs.where === "picked" ? "Set by you" : "Found") : badge("amber", rsBad ? "Does not start" : "Not found")}</td><td class="small">${rsOk ? B.pathBreaks(rs.detail) + "<br>" : ""}<span class="muted">Adds: a deeper report on your saves and cleaned copies.</span>
        ${rsOk && rs.where === "picked" ? `<div class="row mt6"><button class="btn ghost" data-b-cleartool="resaverpp">Clear</button></div>` : ""}
        ${C.toolRowLater(rs || { id: "resaver" })}</td></tr>
      <tr class="b-waysrow" data-ways-row="resaver" data-drop="settool:resaver"><td colspan="3">${B.ways("resaver", rs, { mode, internet: net, there: !!rsOk })}</td></tr>
      <tr><td class="tname">Tools folder</td><td>${badge("grey", "Concord's")}</td><td class="small">${toolsRoot ? `<span class="mono">${B.pathBreaks(toolsRoot)}</span><br>` : ""}<span class="muted">One folder per tool: <span class="mono">tools\\houseCARL</span>, <span class="mono">tools\\ReSaver++</span>. Where Concord looks for a tool, in order: for houseCARL, the CONCORD_HOUSECARL setting first, if you made one; a file you picked before; its folder in here; a folder of that name next to Concord's folder (for ReSaver++ also ReSaverPP, the name its download unpacks to); your AI app's settings (read only). Or drop a tool's folder or .exe on its row.</span>
        <div class="row mt6"><button class="btn ghost" data-b-toolsfolder="">&#x1F4C2; Open tools folder</button><button class="btn ghost" data-b-recheck>&#x21BB; Check again</button></div></td></tr>
      </tbody></table><p class="small"><a href="#tools">Your tools: every tool and where it works &#x2192;</a></p>${cmd("setup --json")}</div>`;
  }

  // ---------- Game logs folder ----------
  // where every log reader looks (crash logs, SKSE's log, the Papyrus log, SkyrimNet's log, the saves): the folder you set,
  // else the edition whose logs are newest (Special Edition, GOG, Epic, Microsoft Store, VR; OneDrive's Documents too),
  // else the usual folder. A Concord user on Nexus (21 Dec): it had trouble finding the logs, with no way to say where
  const LOGS_WHY = { setting: "You set this folder.", detected: "Concord found the game's newest logs here.", default: "Concord found no game logs yet, so it uses the usual folder." };
  function logsPanel(r) {
    const head = `<div class="panel" data-part="logs-folder"><h3>Game logs folder</h3>`;
    if (!r) return `${head}<p class="small muted">This window cannot show where Concord looks for the game's logs yet.</p></div>`;
    if (!r.ok) {
      const old = r.error && r.error.code === "cli-too-old";
      return `${head}<p class="small">${old ? "This Concord is older than the window: it cannot change where it looks for the game's logs yet. Update Concord's main files (the same Nexus page)." : `Concord could not say where it looks: ${esc((r.error && r.error.message) || String(r.error))}.`}</p></div>`;
    }
    const w = r.data, missing = w.missing || [];
    return `${head}<dl class="kv"><dt>Folder</dt><dd class="mono small" data-part="logs-path">${B.pathBreaks(w.my_games || "")}</dd>
      <dt>Why</dt><dd><span data-part="logs-source" data-source="${esc(w.source || "")}">${esc(LOGS_WHY[w.source] || "")}</span><br><span class="small muted">${esc(w.why || "")}</span></dd></dl>
      ${(w.notes || []).map((n) => `<p class="small">${badge("amber", "Note")} ${esc(n)}</p>`).join("")}
      ${missing.length ? `<ul class="small b-list" data-part="logs-missing">${missing.map((m) => `<li>${esc(m)}</li>`).join("")}</ul>` : ""}
      <div class="row mt6"><button class="btn ghost" data-b-logspick>Browse&hellip;</button>${w.source === "setting" ? `<button class="btn ghost" data-b-logsreset>Reset to detected</button>` : ""}</div>
      <div class="dropzone slim mt6" data-drop="logs"><b>Logs somewhere else?</b> Drop the folder here: the game's folder in My Games, or the SKSE folder in it.</div>
      <p class="small muted mt6">Crash logs, SKSE's log, the Papyrus log, SkyrimNet's log and your saves are read from this folder. The command line and your AI app use the same setting.</p>
      ${cmd("logs where")}</div>`;
  }

  // ---------- Display ----------
  function displayPanel(s) {
    const box = (key, label, on) => `<label><input type="checkbox" data-b-set="${key}" ${on ? "checked" : ""}> ${label}</label>`;
    return `<div class="panel"><h3>Display</h3>
      ${box("show_commands", "Show commands", !!s.show_commands)}
      <p class="small muted b-indent">A grey line under each card names the Concord command it runs, for people who also use the command line.</p>
      ${box("light_theme", "Light colors", !!s.light_theme)}<br>
      ${box("larger_text", "Larger text", !!s.larger_text)}<br>
      ${box("reduce_motion", "Reduce motion", !!s.reduce_motion)}<br>
      ${box("check_on_start", "Check again when the app starts (only steps that are out of date)", s.check_on_start !== false)}
      <p class="small muted b-indent-note">This follows the Internet setting. With "Ask me each time" it never opens a question on start: it uses the Nexus answers it has, and a line on Home offers to refresh them.</p></div>`;
  }
  // the classes the shell reads (body.cmds-off, larger-text, reduce-motion); web A's shell sets them at start too
  function applyDisplay(key, on) {
    if (key === "show_commands") document.body.classList.toggle("cmds-off", !on);
    if (key === "light_theme") document.documentElement.dataset.theme = on ? "light" : "dark";
    if (key === "larger_text") document.body.classList.toggle("larger-text", on);
    if (key === "reduce_motion") document.body.classList.toggle("reduce-motion", on);
  }

  function mount(root, ctx) {
    B.ctxOf(ctx);
    const a = ctx.adapter;
    $$('input[name="mode"]', root).forEach((i) => i.addEventListener("change", async () => { await B.set(a, "mode", i.value); ctx.rerender(); }));
    $$('input[name="net"]', root).forEach((i) => i.addEventListener("change", async () => {
      $$('input[name="net"]', root).forEach((o) => o.closest(".pick").classList.toggle("on", o.checked));
      await B.set(a, "internet", i.value);
    }));
    $$("[data-b-set]", root).forEach((i) => i.addEventListener("change", async () => { await B.set(a, i.dataset.bSet, i.checked); applyDisplay(i.dataset.bSet, i.checked); }));
    $$("[data-b-cleartool]", root).forEach((b) => b.addEventListener("click", () => B.clearTool(a, b.dataset.bCleartool, () => ctx.rerender())));
    $$("[data-b-retry]", root).forEach((b) => b.addEventListener("click", () => ctx.rerender()));
    // the game logs folder: Browse... (the host's folder picker), Reset to detected, and its own drop zone
    const logsDone = (r) => { if (r && r.logs) B.toast(`&#x2714; Concord reads the game's logs from ${esc(r.logs.my_games)} now.`); ctx.rerender(); };
    const logsFailed = (e) => B.toast(`&#x2716; ${esc((e && e.message) || String(e))}. Nothing was changed.`);
    if (a.ownShow) C.own.mount(root, ctx.state.ws);
    $$("[data-b-logspick]", root).forEach((b) => b.addEventListener("click", async () => {
      try { const r = await a.pickLogs(); if (r) logsDone(r); } catch (e) { logsFailed(e); }
    }));
    $$("[data-b-logsreset]", root).forEach((b) => b.addEventListener("click", async () => {
      try { const w = await a.resetLogs(); B.toast(`Concord forgot that folder and looks for the logs itself again: ${esc(w.my_games)}.`); ctx.rerender(); } catch (e) { logsFailed(e); }
    }));
    const offLogsDrop = a.on ? a.on("drop", (d) => {
      if (!d || d.target !== "logs") return;
      if (d.error) return logsFailed(d.error);
      logsDone(d);
    }) : () => {};
    // Change profile: the wizard's profile step for this MO2 (it sets up that profile's own notes)
    $$("[data-b-change]", root).forEach((l) => l.addEventListener("click", () => sessionStorage.setItem("concord.setup", JSON.stringify({ instance: ctx.state.ws.instance, profile: ctx.state.ws.profile }))));
    B.wireRows(root, a, { apps: (ctx.state || {}).apps || [] }, () => ctx.rerender());
    // Another Mod Organizer: the same check as setup's Find MO2; a good folder goes on to the profile step
    const onVerdict = (v) => {
      if (B.isGood(v.verdict)) {
        sessionStorage.setItem("concord.setup", JSON.stringify({ instance: v.use || v.path }));
        location.hash = "#setup/profile";
        return;
      }
      const box = $("#b-check", root); if (box) box.innerHTML = B.verdictBox(v);
    };
    const p = $("[data-b-pick]", root);
    if (p) p.addEventListener("click", async () => {
      const r = await B.pickAndCheck(a);
      if (!r) return;
      if (r.error) { $("#b-check", root).innerHTML = B.errorBox("Concord could not check that folder", r.error); return; }
      onVerdict(r.verdict);
    });
    // the page has several drop zones (your list, a tool's row, the logs folder): no full-window MO2 veil while dragging
    const offDrop = B.wireDrop(a, "settings", onVerdict, { veil: false });
    const offToolDrop = B.wireToolDrop(root, a, () => ctx.rerender());
    return () => { offLogsDrop(); if (offDrop) offDrop(); offToolDrop(); };
  }

  C.pages = C.pages || {};
  C.pages.settings = { title: "Settings", render, mount };
})(window.Concord);
