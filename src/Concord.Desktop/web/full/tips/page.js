// #full/tips: every tool row with its folded tips, for the review and the page tests (#full/tips/open: all unfolded).
// In the app the same component sits under the rows of web B's checklist, Settings and Your tools pages; this page is
// also the window's own Tool tips page. Tips: `setup --json`'s tool_tips when this Concord has them, else the list shipped
// with the window (tips-data.js), whose Found / Not found the page works out itself: a checklist row for that tool
// (setup --json rows), else a mod with that Nexus id in the list (state\inventory.json), else "Concord does not check
// this". The groups below mirror the checklist's rows (one row for the four freeze recorders, one for the MCM tools).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, cmd } = C.util;
  const GROUPS = [
    ["Mod Organizer 2", ["mo2"]], ["houseCARL", ["housecarl"]], ["ReSaver++", ["resaverpp"]], ["Crash Logger", ["crash_logger"]],
    ["A freeze recorder", ["blackbox", "the_watcher", "skyrimdiag", "lean_crash_helper"]], ["MCM Memory, MCM Recorder, MCM Bridge", ["mcm_memory", "mcm_recorder", "mcm_bridge"]],
    ["DevBench", ["devbench"]], ["Piranha's DevBench Companion", ["devbench_companion"]], ["SkyLink AI", ["skylink"]], ["MO2 Agent Control", ["mo2_agent_control"]], ["SkySteward", ["skysteward"]]];

  // Nexus id -> the checklist row that checks it (tools that are not MO2 mods, or that setup checks better)
  const ROW = { 6194: "mo2", 30379: "skse", 32444: "address_library", 59818: "crash_logger", 181326: "devbench", 189722: "mcm_memory", 181738: "housecarl" };
  const ROW_FOUND = { ok: "ok", warn: "ok", missing: "missing" };

  async function rows(a, mode) {
    const r = await F.cachedCall(a, ["setup", "--json", "--mode", mode], () => { if (/^#full\/tips/.test(location.hash) && F.ctx && F.ctx.rerender) F.ctx.rerender(); });
    let setup = null;
    try { setup = JSON.parse(r.stdout); } catch { setup = null; }
    if (!setup) throw new Error((r.stderr || "").split(/\r?\n/)[0] || "setup --json failed");
    if (setup.tool_tips) return setup.tool_tips;
    const inv = await a.read("state\\inventory.json").catch(() => null);
    const ids = new Set(Object.values((inv && inv.mods_by_name) || {}).map((m) => String(m.nexus_id || "")).filter(Boolean));
    const rowsById = Object.fromEntries((setup.rows || setup.checks || []).map((x) => [x.id, x.status]));
    const found = (t) => {
      const id = (t.tool.match(/\((?:[^)]*?)(?:Nexus )?(\d{4,6})\)/) || [])[1];
      if (!id) return "unchecked";
      const row = ROW[id];
      if (row && rowsById[row]) return ROW_FOUND[rowsById[row]] || "unchecked";
      if (!inv) return "unchecked";
      return ids.has(id) ? "ok" : "missing";
    };
    const out = {};
    for (const [k, v] of Object.entries(F.tipsData || {})) out[k] = Object.assign({}, v, { tips: (v.tips || []).map((t) => Object.assign({}, t, { found: found(t) })) });
    return out;
  }

  async function view(ctx, parts) {
    const s = await ctx.adapter.settings(), tips = await rows(ctx.adapter, s.mode === "solo" ? "solo" : "ai");
    const open = parts[2] === "open";
    return `<div class="crumbs"><a href="#home">Home</a> &rsaquo; Tool tips</div><h1>Tool tips</h1>
      <p class="muted">Under each tool, a folded line says what that tool itself needs and what its author suggests using with it. Each tip quotes the tool's own page, with a link and the page's date. Something a tool needs never becomes something Concord needs.</p>
      <div class="panel small">${badge("grey", s.mode === "solo" ? "You use Concord: Window only" : "You use Concord: Window and AI app (both)")} The tips are the same in both ways of using Concord; Concord's own notes under a tip explain where it differs (for example, houseCARL works in this window without an AI app).</div>
      <div class="panel"><table><thead><tr><th>Tool</th><th>Tips</th></tr></thead><tbody>
        ${GROUPS.map(([name, ids]) => { const g = ids.filter((id) => tips[id]).map((id) => tips[id]); return `<tr><td><b>${esc(name)}</b></td><td>${F.tips.html(g.length > 1 ? g : (g[0] ? g[0].tips : []), { open }) || '<span class="small muted">No tips: its page names nothing it needs.</span>'}</td></tr>`; }).join("")}
      </tbody></table></div>${cmd("setup --json --mode " + (s.mode === "solo" ? "solo" : "ai") + "   (tips[] per row)")}`;
  }

  F.pages.push({ route: /^full\/tips(\/|$)/, render: view });
})(window.Concord);
