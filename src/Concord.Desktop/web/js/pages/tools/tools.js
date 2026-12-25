// Your tools (DESIGN 10.5, 11.4): every tool from TOOLS.md with one of four badges, what it does, why, where it goes and
// whether it is on this PC. The list is the window's own presentation file (tools.json, loaded as tools.data.js because
// the window has no fetch); "On this PC" comes from `setup --json --mode` (M22) rows named in each tool's `setup`.
// toolscheck020 (the owner, 22 Dec: "why are these not checked and why isn't there a button to have them checked?"):
// every tool not part of Concord has a check there (git, 7-Zip, WHAM, the MO2 plugins and SkyLink AI too), each row says
// what was found and where, and has its own buttons: Get <tool> (its page in tools.json) when it is not found, Set file...
// for a program Concord finds itself (the Settings rows' button, wired the same way by B.wireRows), Check again.
window.Concord = window.Concord || {};
(function (C) {
  const { esc, badge, cmd, ext } = C.util;
  const B = C.B;

  // the row's state from its setup rows: found | check | off | missing | grey (SkyrimNet not in this profile)
  function state(t, got) {
    if (t.id === "skyrimnet" && got.every((r) => r.status !== "ok")) return "grey";
    // the Nexus facts are read by a check, not installed: "not read yet" is no Not found
    if (t.id === "nexus" && got.every((r) => r.status !== "ok")) return "unread";
    return got.some((r) => r.status === "ok") ? "found" : got.some(B.notStarting) ? "broken" : got.some((r) => r.status === "warn") ? "check" : got.some((r) => r.status === "off") ? "off" : "missing";
  }
  const BADGE = { found: ["green", "Found"], check: ["amber", "Check"], off: ["amber", "Switched off"], missing: ["amber", "Not found"], broken: ["amber", "Does not start"], grey: ["grey", "Not in this profile"], unread: ["grey", "Not read yet"] };
  const toolName = (t) => t.get || t.name;
  // a page as a button (Get <tool>, as Settings' Get houseCARL) or, for a tool that is there, a quieter link
  const getBtn = (t) => ext(t.page, "Get " + toolName(t)).replace("<a ", '<a class="btn" ');
  const pageLink = (t) => `<span class="small">${ext(t.page, "Page")}</span>`;
  const recheck = `<button class="btn ghost" data-b-recheck>&#x21BB; Check again</button>`;

  // "On this PC": the badge, what was found and where, and the row's buttons. why = the reason no row answered, or null
  function here(t, rows, why) {
    if (t.goes === "part") return badge("grey", "Part of Concord");
    if (why) return `<span class="small muted">${why}</span>`;
    const got = t.setup.map((id) => rows.find((r) => r.id === id)).filter(Boolean);
    if (!got.length) return `<span class="small muted">Not checked: this Concord's check gave no answer for it (an older concord.exe? Update Concord's main files).</span>
      <div class="row mt6">${t.page ? getBtn(t) : ""}${recheck}</div>`;
    const s = state(t, got), there = s === "found";
    const said = got.map((r) => `<div class="small muted b-mt4">${got.length > 1 ? `${esc(r.name)}: ` : ""}${B.pathBreaks(r.detail || "")}</div>`).join("");
    // where it was found or looked for: one line stands as it is, a longer one opens on a click (the badge has the answer)
    const long = got.reduce((n, r) => n + (r.detail || "").length, 0) > 70;
    const what = long ? `<details class="b-mt4"><summary class="small muted">${s === "missing" ? "Where Concord looked" : "What Concord read"}</summary>${said}</details>` : said;
    // a Check or Switched off row says what to do (its fix); a missing one has its buttons and the line below
    const fix = got.filter((r) => (r.status === "warn" || r.status === "off") && r.fix).map((r) => `<div class="small b-mt4">${B.ticks(r.fix[0].toUpperCase() + r.fix.slice(1))}${/[.!?]$/.test(r.fix) ? "" : "."}</div>`).join("");
    const how = there || s === "broken" || s === "check" || s === "off" ? "" : t.goes === "mo2" ? `<div class="small b-mt4">A mod: install it through Mod Organizer, like your other mods, then press Check again.</div>`
      : t.goes === "mo2plugin" ? `<div class="small b-mt4">A Mod Organizer plugin: put its folder into Mod Organizer's plugins folder (beside ModOrganizer.exe), restart Mod Organizer, then press Check again.</div>`
      : "";
    const none = !there && !t.page && t.no_page ? `<div class="small muted b-mt4">${esc(t.no_page)}</div>` : "";
    const buttons = there ? (t.page ? pageLink(t) : "")
      : `${t.page && !DROP[t.id] ? getBtn(t) : ""}${recheck}`;
    return `${badge(...BADGE[s])}${what}${fix}${how}${none}${buttons ? `<div class="row mt6">${buttons}</div>` : ""}`;
  }
  function goes(t) {
    const [kind, folder] = t.goes.split(":");
    return kind === "tools" ? `<span class="mono">${B.pathBreaks("tools\\" + folder)}</span>` : kind === "mo2" ? "A mod: install it through Mod Organizer"
      : kind === "mo2plugin" ? "A Mod Organizer plugin: Mod Organizer's plugins folder" : kind === "app" ? "Your AI app" : kind === "part" ? "Comes with Concord" : kind === "own" ? "Its own installer" : "";
  }

  // the standalone tools Concord runs (Your tools' ids -> the CLI's names): their rows take a dropped folder or .exe
  // (tooldrop020)
  const DROP = { housecarl: "housecarl", resaverpp: "resaver", ffmpeg: "ffmpeg", papyrus_pitfalls: "pitfalls", seven_zip: "7z", wham: "wham" };
  // their three ways (toolways.js) stand in a row of their own under the tool, over the whole width
  function waysRow(t, rows, opts) {
    if (!DROP[t.id]) return "";
    const got = t.setup.map((id) => rows.find((r) => r.id === id)).filter(Boolean);
    return `<tr class="b-waysrow" data-ways-row="${esc(t.id)}" data-drop="settool:${DROP[t.id]}"><td colspan="5">${B.ways(DROP[t.id], got.find((r) => r.get || r.zip_here) || got[0], { ...opts, page: t.page, there: got.some((r) => r.status !== "missing") })}</td></tr>`;
  }

  async function render(ctx) {
    B.ctxOf(ctx);
    const a = ctx.adapter, s = await B.settings(a, true), m = s.mode === "ai" ? "ai" : "solo";
    const D = C.TOOLS_DATA, info = await a.info().catch(() => ({}));
    const again = () => { if (location.hash === "#tools") ctx.rerender(); };
    const hit = info.workspace ? B.setupCached(a, m, again) || await B.setupSaved(a, m, again) : null;
    const r = info.workspace ? hit ? hit.r : await B.setup(a, m) : { ok: false };
    // checklist rows first, then the preflight's own checks for tools without a row (status "info" = not there)
    const rows = r.ok ? (r.data.checks || []).concat((r.data.preflight || []).map((x) => ({ ...x, status: x.status === "info" ? "missing" : x.status }))) : [];
    // no row says "not checked" without why (toolscheck020)
    const why = !info.workspace ? "Not checked yet: set up your list first (the box above)." : r.ok ? null : "Not checked: Concord could not run its check (the box above says why).";
    const group = (k) => {
      const list = D.tools.filter((t) => t.where === k);
      return `<div class="panel" data-group="${k}"><h2>${badge(D.badges[k].kind, D.badges[k].label)}</h2><p class="small muted">${esc(D.badges[k].intro)}</p>
        <table><thead><tr><th>Tool</th><th>What it does</th><th>Why it is here</th><th>Goes in</th><th>On this PC</th></tr></thead><tbody>
        ${list.map((t) => `<tr data-tool="${esc(t.id)}"${t.setup.length ? ` data-row="${esc(t.setup[0])}"` : ""}${DROP[t.id] ? ` data-drop="settool:${DROP[t.id]}"` : ""}><td><b>${esc(t.name)}</b></td><td class="small">${esc(t.what)}</td><td class="small">${esc(t.why)}${C.toolRowLater(t)}</td><td class="small b-goes">${goes(t)}</td><td class="b-here" data-here>${here(t, rows, why)}</td></tr>${waysRow(t, rows, { mode: m, internet: s.internet })}`).join("")}</tbody></table></div>`;
    };
    return `<div data-drop="settool:any" data-part="tools-page"><div class="crumbs"><a href="#settings">Settings</a> &rsaquo; Your tools</div><h1>Your tools</h1>
      <p class="muted">Every tool Concord can use, and where it works today. Concord itself never talks to an AI: every check is ordinary code, and the AI app is only another way to ask for it.</p>
      <div class="panel small">${badge("grey", "You use Concord: " + (m === "ai" ? "Window and AI app (both)" : "Window only"))} ${m === "ai" ? "The AI-only tools work through your AI app." : "The AI-only tools are listed so you know what they are; nothing here needs them."} <a href="#settings">Change</a></div>
      <div class="panel small">${badge("grey", "Where tools go")} Programs that are not mods go into Concord's tools folder, one folder each${r.ok && r.data.tools_root ? `: <span class="mono">${esc(r.data.tools_root)}\\houseCARL</span>, <span class="mono">...\\ReSaver++</span>` : ` (<span class="mono">tools\\houseCARL</span>, <span class="mono">tools\\ReSaver++</span>)`}. Tools that are mods go through Mod Organizer as usual. A tool already loose in the tools folder still works; Concord suggests moving it into its own folder. Already have a tool somewhere else? Drop its folder or .exe anywhere on this page, or on its row.
        ${B.toolDropMsg("any")}<div class="row mt6"><button class="btn ghost" data-b-toolsfolder="">&#x1F4C2; Open tools folder</button><button class="btn ghost" data-b-recheck>&#x21BB; Check again</button></div></div>
      ${!info.workspace ? `<div class="panel small">${badge("grey", "Not checked yet")} Set up your list first, and this page says which tools are on this PC. <a href="#setup">Set up Concord</a></div>`
        : r.ok ? "" : B.errorBox("Concord could not check which tools you have", r.error, true)}
      ${D.order.map(group).join("")}
      ${cmd(`setup --json --mode ${m}`)}</div>`;
  }
  function mount(root, ctx) {
    B.ctxOf(ctx);
    B.wireRows(root, ctx.adapter, {}, () => ctx.rerender());
    C.util.$$("[data-b-retry]", root).forEach((b) => b.addEventListener("click", () => ctx.rerender()));
    return B.wireToolDrop(root, ctx.adapter, () => ctx.rerender());
  }

  C.pages = C.pages || {};
  C.pages.tools = { title: "Your tools", render, mount, here, state };
})(window.Concord);
