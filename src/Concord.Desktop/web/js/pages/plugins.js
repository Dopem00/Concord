// Plugin check card: houseCARL's check state\hccheck.json (concord hccheck), missing masters state\health.json and
// LOOT's notes state\loot.json (concord deps, which runs loot too; neither needs houseCARL). Without houseCARL the card is
// greyed and says what still works (DESIGN 10.7): LOOT's notes and the missing masters.
(function (C) {
  const { esc, badge, n, when, plural, ext } = C.util;
  const ui = C.ui, K = C.cards;
  const HOUSECARL = "https://www.nexusmods.com/skyrimspecialedition/mods/181738";
  // houseCARL's open kinds in plain words, [colour, one, many]: the same words as the CLI's HcCheck.KindWords (the report
  // carries them as words{} once the CLI writes it; these are the fallback). The four face kinds have four causes and
  // four fixes, so none of them is just "dark face" (test_noai finding 5)
  const KIND = {
    dangling: ["red", "broken reference", "broken references"],
    missing_master: ["red", "missing master", "missing masters"],
    missing_masters: ["red", "missing master", "missing masters"],
    unreadable: ["red", "unreadable record", "unreadable records"],
    unbound_object: ["amber", "unfilled script property", "unfilled script properties"],
    unbound_scalar: ["amber", "unfilled script setting", "unfilled script settings"],
    "facegen:split_bake": ["amber", "face whose head mesh and skin tint come from different mods", "faces whose head mesh and skin tint come from different mods"],
    "facegen:bake_absent": ["amber", "NPC with no baked face", "NPCs with no baked face"],
    "facegen:mesh_absent": ["amber", "face missing its head mesh", "faces missing their head mesh"],
    "facegen:tint_absent": ["amber", "face missing its skin tint", "faces missing their skin tint"],
    "facegen:stale_bake": ["amber", "face baked for an older version of the NPC", "faces baked for an older version of the NPC"],
    "facegen:foreign_index": ["amber", "face file for a plugin not in this list", "face files for a plugin not in this list"],
    face_mismatch: ["amber", "face whose bake and record disagree", "faces whose bake and record disagree"]
  };
  const RED = (k) => (KIND[k] || [])[0] === "red";
  // [colour, "N words"] for one kind; words{} from the report wins over the list above
  const kindWords = (h, k, v) => {
    const w = (h && h.words && h.words[k]) || (KIND[k] && KIND[k].slice(1));
    const colour = KIND[k] ? KIND[k][0] : "grey";
    if (w) return [colour, `${n(v)} ${v === 1 ? w[0] : w[1] || w[0]}`];
    return [colour, `${n(v)} ${k.replace(/^\w+:/, "").replace(/_/g, " ")}`];
  };
  const kindName = (h, k) => kindWords(h, k, 2)[1].replace(/^2 /, "");
  // the open part of the report: only open findings count in the headline, and a plugin with nothing open (only what
  // code settled, or advisory notes) is no problem row (test_noai finding 4: 192,659 counted against 43,535 open)
  const openSum = (r) => Object.values(r.open || {}).reduce((a, v) => a + v, 0);
  const redSum = (r) => Object.entries(r.open || {}).filter(([k]) => RED(k)).reduce((a, [, v]) => a + v, 0);
  function openOf(h) {
    const rows = (h.rows || []).filter((r) => openSum(r) > 0)
      .sort((p, q) => (redSum(q) - redSum(p)) || (openSum(q) - openSum(p)) || String(p.plugin).localeCompare(String(q.plugin)));
    const kinds = {};
    for (const r of rows) for (const [k, v] of Object.entries(r.open || {})) kinds[k] = (kinds[k] || 0) + v;
    const total = h.open_total != null ? h.open_total : Object.values(kinds).reduce((a, v) => a + v, 0);
    return { rows, kinds, total, plugins: h.open_plugins != null ? h.open_plugins : rows.length, quiet: (h.rows || []).length - rows.length };
  }
  const kindOrder = (kinds) => Object.entries(kinds).sort((p, q) => (RED(q[0]) - RED(p[0])) || (q[1] - p[1]));
  // houseCARL's group lines ("unbound_object zadequipscript.EquipConflictingDevices: 111 record(s), e.g. a, b") in words
  const eg = (x) => x ? `. <span class="muted">For example: ${esc(x)}</span>` : "";
  const recs = (k) => `${n(k)} ${k === 1 ? "record" : "records"}`;
  function groupLine(h, g) {
    let m = String(g).match(/^(\w+) -> (.+?)(?: \((\w+)\))?: (\d+) record\(s\)(?:, e\.g\. (.*))?$/);
    if (m) return `${recs(+m[4])}${m[3] ? ` (${esc(m[3])})` : ""}: ${esc(kindWords(h, m[1], 1)[1].replace(/^1 /, ""))} to <span class="mono">${esc(m[2])}</span>${eg(m[5])}`;
    m = String(g).match(/^facegen (\w+): mesh (.+?) \/ tint (.+?): (\d+) record\(s\)(?:, e\.g\. (.*))?$/);
    if (m) return `${esc(kindWords(h, "facegen:" + m[1], +m[4])[1])}: head mesh from ${esc(m[2] === "none" ? "no mod" : m[2])}, skin tint from ${esc(m[3] === "none" ? "no mod" : m[3])}${eg(m[5])}`;
    m = String(g).match(/^(unbound_\w+) (\S+?)\.(\S+)(?: \(declared in (\S+)\))?: (\d+) record\(s\)(?:, e\.g\. (.*))?$/);
    if (m) return `${recs(+m[5])}: the script ${m[1] === "unbound_scalar" ? "setting" : "property"} <b>${esc(m[3])}</b> of <span class="mono">${esc(m[2])}</span>${m[4] ? ` (declared in <span class="mono">${esc(m[4])}</span>)` : ""} is never filled${eg(m[6])}`;
    return esc(String(g).replace(/record\(s\)/g, "records").replace(/\b(unbound_object|unbound_scalar|dangling)\b/g, (k) => kindName(h, k)));
  }
  const PAGE = 50;
  // plugins a tool makes (patchers, LOD and occlusion generators): fixed by running that tool again, never by its author
  // DynDOLOD, Occlusion and Synthesis as prefixes too ("DynDOLOD - Something.esp", a named Synthesis group; Grok p357 (6))
  const GENERATED = /^(PG_\d+|PGPatcher|DynDOLOD.*|Occlusion.*|Synthesis.*|Requiem for the Indifferent|TexGen.*|xLODGen.*|Bashed Patch.*|Smashed Patch.*|ParallaxGen.*)\.es[pml]$/i;

  async function load(ctx) {
    const [hc, health, loot] = await Promise.all([K.readOr(ctx, "state\\hccheck.json"), K.readOr(ctx, "state\\health.json"), K.readOr(ctx, "state\\loot.json")]);
    const err = hc.error || health.error || loot.error;
    if (err) return K.errorModel(err, hc.error ? "state\\hccheck.json" : health.error ? "state\\health.json" : "state\\loot.json");
    const masters = (health.data && health.data.missing_masters) || [];
    const lootPlugins = (loot.data && loot.data.plugins) || [];
    const base = { masters, loot: loot.data, lootPlugins, health: health.data };
    if (K.houseCarlMissing(ctx)) return Object.assign(base, { state: "gone", level: "gone", noHouseCarl: true, hc: hc.data });
    if (!hc.data && !health.data && !loot.data) return Object.assign(base, { state: "empty", level: "empty" });
    const h = hc.data;
    const total = h ? openOf(h).total : 0;
    // houseCARL is here but its check has not run (MO2 was not open): not a green "Fine" over "has not run yet" (polish020)
    const level = masters.length ? "needs" : !h || total || lootPlugins.some((p) => p.findings.some((f) => f.kind === "warn" || f.kind === "error")) ? "look" : "ok";
    return Object.assign(base, { state: "ok", level, h });
  }

  // loot.json read, but no masterlist on this PC (LOOT never ran): "0 notes" and a green tick would read as LOOT's all-clear (rctest1221)
  const noMasterlist = (m) => !!m.loot && !(m.loot.entries > 0);

  function tile(m) {
    const base = { id: "plugins", icon: "&#x2611;", title: "Plugin check", href: "#card/plugins", level: m.level, cmd: "hccheck · deps" };
    if (m.state === "error") return Object.assign(base, { big: "Concord's plugin check notes could not be read.", small: "Open the card for what happened and Try again." });
    if (m.state === "empty") return Object.assign(base, { big: "Not checked yet.", small: "Check again checks every plugin through houseCARL, and reads LOOT's notes." });
    if (m.state === "gone") return Object.assign(base, { href: "#card/plugins/loot", badgeText: "Needs houseCARL", go: "Open what works",
      big: "Needs houseCARL for the full plugin check (broken references, unfilled script properties, dark faces).",
      small: !m.loot && !m.health ? "Still here without it: LOOT's notes and missing masters. Press Check again to read them."
        : `Still here without it: ${noMasterlist(m) ? "LOOT's notes once LOOT has run once (its masterlist is not on this PC)" : m.loot ? `LOOT's ${plural(m.lootPlugins.length, "note")}` : "LOOT's notes (not read yet)"} and ${m.health ? plural(m.masters.length, "missing master") : "missing masters (not read yet)"}.`, foot: "houseCARL: Settings &gt; Tools" });
    const h = m.h, o = h && openOf(h);
    const parts = o ? kindOrder(o.kinds).map(([k, v]) => kindWords(h, k, v)[1]) : [];
    return Object.assign(base, {
      big: o ? (o.total ? `${plural(o.total, "open problem")} in ${n(o.plugins)} of ${n(h.plugins)} plugins` : `houseCARL found nothing open in ${n(h.plugins)} plugins`) + `${m.masters.length ? `, and ${plural(m.masters.length, "missing master")}` : ""}.`
        : `${plural(m.masters.length, "missing master")}. The houseCARL check has not run yet.`,
      small: `${parts.length ? esc(parts.slice(0, 4).join(", ")) + (parts.length > 4 ? `, and ${parts.length - 4} more kinds` : "") + ". " : ""}${m.lootPlugins.length ? `LOOT adds ${plural(m.lootPlugins.length, "note")}.` : noMasterlist(m) ? "LOOT's masterlist is not on this PC yet." : ""}`,
      foot: h ? `Checked through houseCARL ${when(h.taken, C.app.now())}` : ""
    });
  }

  // the houseCARL tab: one closed row per plugin with open problems, worst first (broken references before the rest,
  // then by count); the kinds on top filter the list; 50 plugins a page (test_noai finding 17: 1,011 open boxes made one
  // 285,000-px page). The kind and the page are in the address: #card/plugins/hc/<kind|all>/<page>
  function hcList(h, ctx) {
    const o = openOf(h);
    const parts = (ctx && ctx.parts) || [];
    const kind = parts[2] && parts[2] !== "all" && o.kinds[parts[2]] ? parts[2] : "all";
    const rows = kind === "all" ? o.rows : o.rows.filter((r) => (r.open || {})[kind]);
    const pages = Math.max(1, Math.ceil(rows.length / PAGE));
    const at = Math.min(pages, Math.max(1, parseInt(parts[3], 10) || 1));
    const shown = rows.slice((at - 1) * PAGE, at * PAGE);
    const href = (k, p) => `#card/plugins/hc/${encodeURIComponent(k)}/${p}`;
    const kinds = `<div class="pc-kinds" role="group" aria-label="Show one kind" data-part="kinds">
      <a class="btn ghost${kind === "all" ? " on" : ""}" href="${href("all", 1)}"${kind === "all" ? ' aria-current="true"' : ""}>All kinds (${n(o.total)} in ${plural(o.plugins, "plugin")})</a>
      ${kindOrder(o.kinds).map(([k, v]) => { const w = kindWords(h, k, v); return `<a class="btn ghost${kind === k ? " on" : ""}" href="${href(k, 1)}" data-kind="${esc(k)}"${kind === k ? ' aria-current="true"' : ""}>${badge(w[0], w[1])}</a>`; }).join("")}</div>`;
    const pager = pages < 2 ? "" : `<div class="pc-pager" data-part="pager">${at > 1 ? `<a class="btn ghost" href="${href(kind, at - 1)}">&#x2190; Previous</a>` : ""}
      <span class="small muted">Plugins ${n((at - 1) * PAGE + 1)} to ${n((at - 1) * PAGE + shown.length)} of ${n(rows.length)} &middot; page ${at} of ${pages}</span>
      ${at < pages ? `<a class="btn ghost" href="${href(kind, at + 1)}">Next &#x2192;</a>` : ""}</div>`;
    const row = (r) => `<details class="item" data-plugin="${esc(r.plugin)}"><summary><span class="t">${esc(r.plugin)}</span>${kindOrder(r.open || {}).map(([k, v]) => { const w = kindWords(h, k, v); return badge(w[0], w[1]); }).join("")}</summary>
        <div class="body"><p class="small muted mt10">Mod: ${esc(r.mod || "?")}</p>
        ${(r.groups || []).length ? `<ul class="small">${r.groups.map((g) => `<li>${groupLine(h, g)}</li>`).join("")}</ul>` : ""}
        ${(r.findings || []).length ? `<details class="small"><summary class="muted pointer">The records (technical)</summary><table><tbody>${r.findings.map((f) => `<tr><td class="mono small">${esc(f.type || "")} ${esc(f.editor_id || f.form_id || "")}</td><td class="small">${esc(f.target || f.detail || f.property || "")}</td></tr>`).join("")}</tbody></table></details>` : ""}
        ${GENERATED.test(r.plugin) ? `<p class="small" data-part="generated">${badge("grey", "Made by a tool")} A patcher or generator wrote this plugin. Run that tool again after your list changed; do not report it to a mod author or edit it by hand.</p>`
          : `<p class="small muted">To fix a record, use houseCARL or xEdit. Concord tells you where; it does not edit plugins.</p>`}</div></details>`;
    return `<p class="small muted" data-part="hc-headline">${plural(o.total, "open problem")} in ${n(o.plugins)} of ${n(h.plugins)} plugins, worst first. Open a plugin for what is wrong.${o.quiet ? ` ${plural(o.quiet, "more plugin has", "more plugins have")} only findings Concord settled or that need nothing from you (in the full report).` : ""}</p>
      ${kinds}${pager}<div data-part="plugin-rows">${shown.map(row).join("")}</div>${pager}
      ${h.total > h.listed ? `<p class="small muted">houseCARL counted ${n(h.total)} findings and listed ${n(h.listed)}; the full list is in the report.</p>` : ""}`;
  }

  function page(m, ctx, sub) {
    const tab = sub === "loot" || sub === "masters" || sub === "hc" ? sub : m.state === "gone" ? "loot" : "hc";
    const frame = (body, wwd) => ui.detailFrame(Object.assign({ title: "Plugin check", plan: "plugins", report: "state\\hccheck.md", cmd: "hccheck · deps", body }, wwd || {}));
    if (m.state === "error") return frame(ui.errorPanel(C.errors.explain(m.error), { card: "plugins" }));
    if (m.state === "empty") return frame(ui.emptyState({ title: "Not checked yet", body: "Concord has not checked this list's plugins yet. The full check needs houseCARL (recommended, not required) and Mod Organizer open on this profile; LOOT's notes and missing masters need neither.", action: { label: "Check now", action: "check", card: "plugins" }, cmd: "hccheck · deps" }));
    const h = m.h;
    const tabs = `<div class="tabs" role="tablist">
      <a class="tab${tab === "hc" ? " on" : ""}" role="tab" aria-selected="${tab === "hc"}" href="#card/plugins/hc">houseCARL check${m.state === "gone" ? " (needs houseCARL)" : h ? ` (${n(openOf(h).total)})` : ""}</a>
      <a class="tab${tab === "loot" ? " on" : ""}" role="tab" aria-selected="${tab === "loot"}" href="#card/plugins/loot">LOOT notes (${n(m.lootPlugins.length)})</a>
      <a class="tab${tab === "masters" ? " on" : ""}" role="tab" aria-selected="${tab === "masters"}" href="#card/plugins/masters">Missing masters (${n(m.masters.length)})</a></div>`;
    let body;
    if (tab === "loot") {
      body = m.loot ? (m.lootPlugins.length ? `<div class="panel"><p class="small muted">LOOT's masterlist of ${esc(m.loot.masterlist_date || "?")}, read without starting LOOT.</p><table><thead><tr><th>Plugin</th><th>LOOT says</th><th>Dirty edits</th></tr></thead><tbody>
        ${m.lootPlugins.map((p) => `<tr><td><b>${esc(p.plugin)}</b><br><span class="small muted">${esc(p.mod)}</span></td><td class="small">${p.findings.map((f) => (f.kind === "warn" || f.kind === "error" ? badge("amber", "Warning") : badge("grey", "Note")) + " " + esc(f.text)).join("<br>")}</td><td class="small">${n(p.itm)} identical to master, ${n(p.udr)} deleted references</td></tr>`).join("")}</tbody></table></div>`
        : noMasterlist(m) ? `<div class="panel">${badge("grey", "LOOT not run yet")} <p>LOOT's masterlist is not on this PC, so there are no LOOT notes to show. Run LOOT once (it downloads its masterlist), then press Check again. Concord reads the masterlist; it never starts LOOT.</p></div>`
        : `<div class="panel okbox"><h3>&#x2714; LOOT has nothing to say about your plugins</h3></div>`)
        : ui.emptyState({ title: "LOOT's notes not read yet", body: "Check again reads LOOT's masterlist (LOOT itself is never started).", action: { label: "Check now", action: "check", card: "plugins" } });
    } else if (tab === "masters") {
      // health.json not written yet (no deps run): not "No missing masters" over a list nothing read (polish020)
      body = !m.health && !m.masters.length ? ui.emptyState({ title: "Missing masters not checked yet", body: "Check again reads every active plugin's masters.", action: { label: "Check now", action: "check", card: "plugins" } })
        : m.masters.length ? m.masters.map((x) => `<div class="err" data-part="master"><h3>&#x2716; ${esc(x)}</h3><p>The game crashes at the start menu when a plugin's master is missing. Install the master, or disable the plugin that needs it.</p><p class="small muted">Known fix for this crash at startup: Chicken Soup names the missing master instead of crashing. ${ext("https://www.nexusmods.com/skyrimspecialedition/mods/198862", "Page")}</p></div>`).join("")
        : `<div class="panel okbox"><h3>&#x2714; No missing masters</h3><p>Every active plugin's masters are in your list.</p></div>`;
    } else if (m.state === "gone") {
      body = `<div class="panel" data-part="gone"><h3>${badge("grey", "Needs houseCARL")} The full plugin check needs houseCARL</h3><p>Broken references, unfilled script properties and dark faces are read through houseCARL, which Concord could not find. LOOT's notes and missing masters work without it: see the other two tabs.</p>
        <div class="row">${ext(HOUSECARL, "Get houseCARL")}<a class="btn ghost" href="#settings">Add it&hellip;</a></div></div>`;
    } else if (!h) {
      body = ui.emptyState({ title: "The houseCARL check has not run yet", body: "It needs Mod Organizer open on this profile.", action: { label: "Check now", action: "check", card: "plugins" } });
    } else if (!openOf(h).rows.length) {
      const q = openOf(h).quiet;
      body = `<div class="panel okbox"><h3>&#x2714; houseCARL found nothing open in ${n(h.plugins)} plugins</h3>${q ? `<p class="small muted">${plural(q, "plugin has", "plugins have")} only findings Concord settled or that need nothing from you; they are in the full report.</p>` : ""}</div>`;
    } else {
      body = hcList(h, ctx);
    }
    return frame(tabs + body, {
      what: "<p>Every plugin checked through houseCARL: broken references, missing masters, unreadable records, script properties nothing fills, faces whose bake and record disagree. Plus LOOT's own notes.</p>",
      why: "<p>A broken reference can crash the game when its cell loads. An unfilled property makes a mod's script fail quietly. Dark faces look wrong in game.</p>",
      todo: "<p>Report a broken reference to the mod's author, or check for a newer version or a patch. For a patch a tool made (a generator's output), run that tool again instead. A missing master always needs fixing before you play.</p>"
    });
  }

  function text(m) {
    if (m.state === "empty" || m.state === "error") return "Plugin check: not checked yet.";
    const lines = [];
    if (m.h) { const o = openOf(m.h); lines.push(`Plugin check (houseCARL ${m.h.house_carl}): ${o.total} open problems in ${o.plugins} of ${m.h.plugins} plugins.`); for (const r of o.rows) lines.push(`- ${r.plugin}: ${kindOrder(r.open || {}).map(([k, v]) => kindWords(m.h, k, v)[1]).join(", ")}`); }
    else lines.push("Plugin check: the houseCARL check did not run.");
    for (const x of m.masters) lines.push(`Missing master: ${x}`);
    for (const p of m.lootPlugins) for (const f of p.findings) lines.push(`LOOT, ${p.plugin}: ${f.text}`);
    return lines.join("\n");
  }

  function plan(ctx) {
    const steps = [];
    if (!K.houseCarlMissing(ctx)) steps.push({ id: "hccheck", label: "Every plugin checked (houseCARL)", args: ["hccheck"] });
    steps.push({ id: "deps", label: "Missing masters and LOOT's notes", args: ["deps"] });
    return { title: "Plugin check", steps };
  }

  K.register({ id: "plugins", title: "Plugin check", icon: "&#x2611;", order: 4, load, tile, page, text, plan, openOf, groupLine, kindWords });
})(window.Concord);
