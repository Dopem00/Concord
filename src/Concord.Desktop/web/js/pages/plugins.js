// Plugin check card: houseCARL's check state\hccheck.json (concord hccheck), missing masters state\health.json and
// LOOT's notes state\loot.json and IDs too high for a light master state\lightid.json (concord deps, which runs loot and
// lightid too; none needs houseCARL). Without houseCARL the card is greyed and says what still works (DESIGN 10.7): those three.
(function (C) {
  const { esc, badge, n, when, plural, ext } = C.util;
  const ui = C.ui, K = C.cards;
  // LOOT writes its links as [words](address): shown as a link, the rest as plain text
  const noteHtml = (t) => String(t ?? "").split(/(\[[^\]]+\]\(https?:[^)\s]+\))/).map((s) => { const l = /^\[([^\]]+)\]\((https?:[^)\s]+)\)$/.exec(s); return l ? ext(l[2], l[1]) : esc(s).replace(/\*\*(?=\S)([^*]+?)\*\*/g, "<b>$1</b>"); }).join("");
  // houseCARL's open kinds in plain words, [colour, one, many]: the same words as the CLI's HcCheck.KindWords (the report
  // carries them as words{} once the CLI writes it; these are the fallback). The four face kinds have four causes and
  // four fixes, so none of them is just "dark face" (test_noai finding 5)
  const KIND = {
    dangling: ["red", "broken reference", "broken references"],
    navmesh: ["red", "navmesh list with broken links", "navmesh lists with broken links"],
    missing_master: ["red", "missing master", "missing masters"],
    missing_masters: ["red", "missing master", "missing masters"],
    unreadable: ["red", "unreadable record", "unreadable records"],
    scan_error: ["red", "record houseCARL could not read", "records houseCARL could not read"],
    unread_plugin: ["amber", "plugin houseCARL cannot read", "plugins houseCARL cannot read"],
    unread_faces: ["amber", "plugin whose faces houseCARL could not check", "plugins whose faces houseCARL could not check"],
    unbound_object: ["grey", "empty script link", "empty script links"],
    unbound_scalar: ["grey", "empty script value", "empty script values"],
    "facegen:split_bake": ["grey", "face whose head mesh and skin tint come from different mods", "faces whose head mesh and skin tint come from different mods"],
    "facegen:bake_absent": ["grey", "NPC with no baked face", "NPCs with no baked face"],
    "facegen:mesh_absent": ["amber", "face missing its head mesh", "faces missing their head mesh"],
    "facegen:tint_absent": ["amber", "face missing its skin tint", "faces missing their skin tint"],
    "facegen:stale_bake": ["amber", "face baked for an older version of the NPC", "faces baked for an older version of the NPC"],
    "facegen:foreign_index": ["grey", "face file for a plugin not in this list", "face files for a plugin not in this list"],
    face_mismatch: ["amber", "face whose bake and record disagree", "faces whose bake and record disagree"]
  };
  const RED = (k) => (KIND[k] || [])[0] === "red";
  // who a kind is for. A big list has tens of thousands of open findings a player can do nothing with ("42,444 open
  // problems", stranger test 23 Dec): two face kinds matter only when that face looks wrong in the game, empty script
  // properties are for the mod's author. The headline and the first list count the rest; a kind not named here is in it
  const FACES = new Set(["facegen:split_bake", "facegen:bake_absent"]);
  const AUTHORS = new Set(["unbound_object", "unbound_scalar", "facegen:foreign_index"]);
  const ACT = (k) => !FACES.has(k) && !AUTHORS.has(k);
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
  const actSum = (r) => Object.entries(r.open || {}).filter(([k]) => ACT(k)).reduce((a, [, v]) => a + v, 0);
  const redSum = (r) => Object.entries(r.open || {}).filter(([k]) => RED(k)).reduce((a, [, v]) => a + v, 0);
  function openOf(h) {
    const rows = (h.rows || []).filter((r) => openSum(r) > 0)
      .sort((p, q) => (redSum(q) - redSum(p)) || (actSum(q) - actSum(p)) || (openSum(q) - openSum(p)) || String(p.plugin).localeCompare(String(q.plugin)));
    const kinds = {};
    for (const r of rows) for (const [k, v] of Object.entries(r.open || {})) kinds[k] = (kinds[k] || 0) + v;
    const total = h.open_total != null ? h.open_total : Object.values(kinds).reduce((a, v) => a + v, 0);
    const act = rows.filter((r) => actSum(r) > 0), sum = (has) => Object.entries(kinds).filter(([k]) => has(k)).reduce((a, [, v]) => a + v, 0);
    return { rows, kinds, total, act: { rows: act, total: sum(ACT) }, faces: sum((k) => FACES.has(k)), authors: sum((k) => AUTHORS.has(k)), plugins: h.open_plugins != null ? h.open_plugins : rows.length, quiet: (h.rows || []).length - rows.length };
  }
  // a kind of check houseCARL refused while the others answered (HcCheck.UnreadFamily): nothing found there is not "fine"
  const notChecked = (h) => ((h && h.notes) || []).filter((t) => /did not check/.test(t));
  const kindOrder = (kinds) => Object.entries(kinds).sort((p, q) => (RED(q[0]) - RED(p[0])) || (ACT(q[0]) - ACT(p[0])) || (q[1] - p[1]));
  // what the headline leaves out, said once: nothing is hidden, it is only not counted as the player's problem
  const alsoNoted = (o) => {
    const also = [o.faces ? `${plural(o.faces, "face")} to check only if one looks wrong in the game` : "", o.authors ? `${plural(o.authors, "finding")} for the mods' authors (mostly empty script properties)` : ""].filter(Boolean);
    return also.length ? `Also noted: ${also.join(", and ")}.` : "";
  };
  // houseCARL's group lines ("unbound_object zadequipscript.EquipConflictingDevices: 111 record(s), e.g. a, b") in words
  const eg = (x) => x ? `. <span class="muted">For example: ${esc(x)}</span>` : "";
  const recs = (k) => `${n(k)} ${k === 1 ? "record" : "records"}`;
  function groupLine(h, g) {
    let m = String(g).match(/^(\w+) -> (.+?)(?: \((\w+)\))?: (\d+) record\(s\)(?:, e\.g\. (.*))?$/);
    if (m) return `${recs(+m[4])}${m[3] ? ` (${esc(m[3])})` : ""}: ${esc(kindWords(h, m[1], 1)[1].replace(/^1 /, ""))} to <span class="mono">${esc(m[2])}</span>${eg(m[5])}`;
    m = String(g).match(/^houseCARL cannot read this plugin, so nothing in it was checked: ([\s\S]*)$/);
    if (m) return `houseCARL cannot read this plugin, so nothing in it was checked. The game may still read it. Look for a newer version of its mod. <span class="muted">houseCARL says: ${esc(m[1])}</span>`;
    m = String(g).match(/^navmesh list: (\d+) link\(s\)/);
    if (m) return `Its navmesh list (where characters can walk) has ${n(+m[1])} ${+m[1] === 1 ? "link" : "links"} to things no plugin has`;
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

  // IDs too high for a light master: how many are worth acting on, and in how many plugins
  const lightRows = (m) => (m.light && m.light.rows) || [];
  const lightLook = (m) => (m.light && m.light.look) || 0;
  const lightPlugins = (m) => lightRows(m).filter((r) => r.items.some((i) => i.look)).length;
  const lightWords = (m) => `${plural(lightPlugins(m), "plugin has", "plugins have")} IDs too high for a light plugin`;
  // [colour, one, many] per kind, in the order they are shown
  const LIGHT = {
    replaces: ["amber", "real object hit", "real objects hit"],
    own: ["amber", "own record that does not fit", "own records that do not fit"],
    link_wrong: ["amber", "link to the wrong object", "links to the wrong object"],
    doubled: ["amber", "extra copy", "extra copies"],
    nothing: ["grey", "change that does not happen", "changes that do not happen"],
    link_empty: ["grey", "link that finds nothing", "links that find nothing"],
    covered: ["grey", "set right by a later plugin", "set right by a later plugin"]
  };
  const LIGHT_ITEMS = 100;

  // script settings a later plugin has emptied, and the four smaller faults beside it (LostSettings.cs, concord lost)
  const LOST = {
    emptied: ["Settings a later plugin has emptied", "A script gets its settings from the plugins: which person, which item, which marker. Here one plugin fills a setting, a later one leaves it empty, and the script still uses it."],
    oldpatch: ["Patches older than their mod", "A patch holds copies of the mod's records. When the mod is newer, those copies may lack what was added since."],
    samename: ["Two mods with the same script name", "When two mods give two different scripts the same name, only one of them can work."],
    header: ["Plugin version 1.70 with record numbers below 800", "Record numbers below 800 (hexadecimal) are only allowed from plugin version 1.71 on."],
    wrongtype: ["Settings the game refused", "From the script log of the last session: the setting holds something of another type than the script wants."]
  };
  const lostLook = (m) => Object.values((m.lost && m.lost.look) || {}).reduce((a, b) => a + b, 0);
  const lostWords = (m) => {
    const main = ((m.lost && m.lost.look) || {}).emptied || 0, rest = lostLook(m) - main;
    return [main ? `${plural(main, "thing")} whose script settings a later plugin has emptied` : "", rest ? plural(rest, "smaller fault in scripts and patches", "smaller faults in scripts and patches") : ""].filter(Boolean).join(", and ");
  };

  function lostTab(m) {
    const r = m.lost;
    if (!r) return ui.emptyState({ title: "Lost script settings not checked yet", body: "Check now looks for script settings that one plugin fills and a later one leaves empty.", action: { label: "Check now", action: "check", card: "plugins" } });
    const page = (url) => url ? " &middot; " + ext(url, "Mod page") : "";
    const row = (x) => `<details class="item" data-lost="${esc(x.kind)}"><summary><span class="t">${esc(x.what)}</span><span class="small muted">${esc(x.mod)}</span></summary>
        <div class="body"><p class="small mt10">${esc(x.say)}</p><p class="small"><b>What to do:</b> ${esc(x.todo)}</p>
        <p class="small muted">Mod: ${esc(x.mod)}${page(x.url)}${x.other_mod ? `<br>The other mod: ${esc(x.other_mod)}${page(x.other_url)}` : ""}${x.record ? `<br>Record: <span class="mono">${esc(x.record)}</span>${x.script ? `, script ${esc(x.script)}` : ""}` : ""}</p>
        ${(x.more || []).length ? `<ul class="small">${x.more.map((s) => `<li>${esc(s)}</li>`).join("")}</ul>` : ""}</div></details>`;
    // one block per kind, so eighty finds are five lines until one is opened; the main check stands open
    const part = (k) => {
      const look = (r.look || {})[k] || 0, quiet = (r.quiet || {})[k] || 0;
      if (!look) return "";
      const rows = (r.rows || []).filter((x) => x.kind === k && x.look);
      return `<details class="item" data-part="lost-${k}"${k === "emptied" ? " open" : ""}><summary><span class="t">${LOST[k][0]}</span>${badge(k === "emptied" ? "amber" : "grey", n(look))}</summary>
        <div class="body"><p class="small muted mt10">${LOST[k][1]}</p>${rows.map(row).join("")}
        ${look > rows.length ? `<p class="small muted">${n(look - rows.length)} more are counted but not listed.</p>` : ""}${quiet ? `<p class="small muted">${n(quiet)} more are most likely fine. The full report has the first of them.</p>` : ""}</div></details>`;
    };
    const skipped = r.not_checked || [];
    return `${lostLook(m) ? Object.keys(LOST).map(part).join("") : `<div class="panel okbox"><h3>&#x2714; No script setting was emptied by a later plugin</h3></div>`}
      ${skipped.length ? `<details class="small"><summary class="muted pointer">${plural(skipped.length, "thing")} not checked</summary><ul>${skipped.slice(0, LIGHT_ITEMS).map((x) => `<li>${esc(x)}</li>`).join("")}</ul></details>` : ""}
      <p class="small muted">Only the version of a record that the game uses is judged. Concord changes no plugin.</p>`;
  }

  function lightTab(m) {
    const r = m.light;
    if (!r) return ui.emptyState({ title: "IDs in light plugins not checked yet", body: "Check now reads every active plugin for IDs that do not fit a light plugin.", action: { label: "Check now", action: "check", card: "plugins" } });
    const item = (i) => `<li>${i.look ? badge("amber", "Look at this") + " " : ""}<b>${esc(i.what)}</b> <span class="mono small muted">${esc(i.id)}</span><br>${esc(i.say)}</li>`;
    const list = (items) => `<ul class="small">${items.slice(0, LIGHT_ITEMS).map(item).join("")}</ul>${items.length > LIGHT_ITEMS ? `<p class="small muted">${n(items.length - LIGHT_ITEMS)} more in the full report.</p>` : ""}`;
    const row = (x) => {
      const badges = Object.entries(LIGHT).map(([k, w]) => { const v = x.items.filter((i) => i.kind === k).length; return v ? badge(w[0], `${n(v)} ${v === 1 ? w[1] : w[2]}`) : ""; }).join("");
      const look = x.items.filter((i) => i.look), quiet = x.items.filter((i) => !i.look);
      return `<details class="item" data-light="${esc(x.plugin)}"><summary><span class="t">${esc(x.plugin)}</span>${badges}</summary>
        <div class="body"><p class="small muted mt10">Mod: ${esc(x.mod)}${x.url ? " &middot; " + ext(x.url, "Mod page") : ""}</p>
        <p class="small">${esc(x.cause)}</p><p class="small"><b>What to do:</b> ${esc(x.todo)}</p>
        ${look.length ? list(look) : ""}
        ${quiet.length ? `<details class="small"><summary class="muted pointer">${n(quiet.length)} more with nothing to fix by hand</summary>${list(quiet)}</details>` : ""}</div></details>`;
    };
    const skipped = [...(r.missing || []).map((x) => "Missing master, so not checked against it: " + x), ...(r.errors || [])];
    const head = lightRows(m).length
      ? `<p class="small muted" data-part="light-headline">Under a light (ESL) plugin the game keeps only the last three digits of an ID. A patch made before its master was flagged light can use a higher one, and in game that lands on a different object. ${lightLook(m) ? `${lightWords(m)}.` : "Nothing here needs you."}</p><div data-part="light-rows">${lightRows(m).map(row).join("")}</div>`
      : `<div class="panel okbox"><h3>&#x2714; No ID is too high for a light plugin</h3></div>`;
    return `${head}${skipped.length ? `<details class="small"><summary class="muted pointer">${plural(skipped.length, "thing")} not checked</summary><ul>${skipped.map((x) => `<li>${esc(x)}</li>`).join("")}</ul></details>` : ""}
      <p class="small muted">Links are checked in the common record fields and script properties, not in conditions, INI files or Papyrus code. Concord changes no plugin.</p>`;
  }

  async function load(ctx) {
    const files = ["state\\hccheck.json", "state\\health.json", "state\\loot.json", "state\\lightid.json", "state\\lost.json"];
    const read = await Promise.all(files.map((f) => K.readOr(ctx, f)));
    const [hc, health, loot, light, lost] = read;
    const bad = read.findIndex((r) => r.error);
    if (bad >= 0) return K.errorModel(read[bad].error, files[bad]);
    const masters = (health.data && health.data.missing_masters) || [];
    const lootPlugins = (loot.data && loot.data.plugins) || [];
    // a plugin Concord could not read may need a master too: then nobody can say that none is missing
    const unread = ((health.data && health.data.unreadable_files) || []).map((x) => String(x).split(": ")[0]).filter((x) => /\.es[pml]$/i.test(x));
    const base = { masters, unread, loot: loot.data, lootPlugins, health: health.data, light: light.data, lost: lost.data };
    if (K.houseCarlMissing(ctx)) return Object.assign(base, { state: "gone", level: masters.length ? "needs" : unread.length ? "look" : "gone", noHouseCarl: true, off: C.noHc.isOff(ctx.setup), hc: hc.data });
    if (!hc.data && !health.data && !loot.data && !light.data && !lost.data) return Object.assign(base, { state: "empty", level: "empty" });
    const h = hc.data;
    const total = h ? openOf(h).act.total : 0;
    // houseCARL is here but its check has not run (MO2 was not open): not a green "Fine" over "has not run yet" (polish020)
    const level = masters.length ? "needs" : unread.length || total || notChecked(h).length || lightLook(base) || lostLook(base) || lootPlugins.some((p) => p.findings.some((f) => f.kind === "warn" || f.kind === "error")) ? "look" : h ? "ok" : "ref";
    return Object.assign(base, { state: "ok", level, h });
  }

  // loot.json read, but no masterlist on this PC (LOOT never ran): "0 notes" and a green tick would read as LOOT's all-clear (rctest1221)
  const noMasterlist = (m) => !!m.loot && !(m.loot.entries > 0);

  // Concord's line says when the master is here but off: 'A.esp needs B.esm (not active: the mod "B" has it, but that mod is switched off)'
  const masterOff = (x) => /\(not active: .+ has it, but (that mod|the plugin) is switched off\)$/.exec(String(x));
  const unreadWords = (m) => `${plural(m.unread.length, "plugin")} could not be read, so nobody knows which masters ${m.unread.length === 1 ? "it needs" : "they need"}: ${m.unread.slice(0, 3).join(", ")}${m.unread.length > 3 ? ", ..." : ""}.`;
  // the file that is missing, not the plugin that needs it: 'A.esp needs B.esm (not active)' names B.esm
  const masterFiles = (m) => [...new Set(m.masters.map((x) => String(x).replace(/^.+?\.es[pml] needs (.+?\.es[pml]) \(not active.*$/i, "$1").split(": ")[0]))];
  // several plugins can need the same file: the files are counted, so the number and the names in the brackets agree
  const masterLead = (m) => { const p = masterFiles(m); return `${plural(p.length, "missing master")} (${p.slice(0, 2).map(esc).join(", ")}${p.length > 2 ? ` and ${n(p.length - 2)} more` : ""})`; };

  function tile(m) {
    const base = { id: "plugins", icon: "&#x2611;", title: "Plugin check", href: "#card/plugins", level: m.level, cmd: "hccheck · deps" };
    if (m.state === "error") return Object.assign(base, { big: "Concord's plugin check notes could not be read.", small: "Open the card for what happened and Try again." });
    if (m.state === "empty") return Object.assign(base, { big: "Not checked yet.", small: "Check now checks every plugin through houseCARL, and reads LOOT's notes." });
    // a missing master stops the game with or without houseCARL: it leads, and Home counts it (review 22 Dec, S2)
    const bad = m.state === "gone" && m.masters.length;
    if (m.state === "gone") return Object.assign(base, { href: bad ? "#card/plugins/masters" : lostLook(m) ? "#card/plugins/lost" : lightLook(m) ? "#card/plugins/lightid" : "#card/plugins/loot", badgeText: bad ? "" : m.off ? "Switched off" : "Needs houseCARL", go: bad ? "Open the list" : "Open what works",
      big: (bad ? `${masterLead(m)}: the game crashes at the start menu until this is fixed. ` : "") + (m.off ? "You switched houseCARL off, so the full plugin check is left out" : "Needs houseCARL for the full plugin check") + " (broken references, empty script links, faces that turn dark in the game).",
      small: !m.loot && !m.health ? "Still here without it: LOOT's notes and missing masters. Press Check now to read them."
        : `Still here without it: ${noMasterlist(m) ? "LOOT's notes once LOOT has run once (its list of known problems is not on this PC)" : m.loot ? `LOOT's ${plural(m.lootPlugins.length, "note")}` : "LOOT's notes (not read yet)"} and ${m.health ? (m.unread || []).length && !m.masters.length ? "missing masters" : plural(masterFiles(m).length, "missing master") : "missing masters (not read yet)"}.${lostLook(m) ? ` ${lostWords(m)}.` : ""}${lightLook(m) ? ` ${lightWords(m)}.` : ""}`, foot: "houseCARL: Settings &gt; Tools" });
    const h = m.h, o = h && openOf(h);
    const parts = o ? kindOrder(o.kinds).filter(([k]) => ACT(k)).map(([k, v]) => kindWords(h, k, v)[1]) : [];
    return Object.assign(base, {
      badgeText: h || m.level !== "ref" ? "" : "Not all checked yet",
      big: o ? (!o.act.total && m.masters.length ? `${masterLead(m)}: the game crashes at the start menu until this is fixed. The full plugin check found nothing else for you to fix.` : o.act.total ? `${plural(o.act.total, "problem")} to look at in ${n(o.act.rows.length)} of ${n(h.plugins)} plugins${!m.masters.length ? "" : o.kinds.missing_master || o.kinds.missing_masters ? `. Among them: ${masterLead(m)}` : `, and ${masterLead(m)}`}.` : notChecked(h).length ? "Nothing found so far, but houseCARL did not check everything." : `Nothing for you to fix in ${n(h.plugins)} plugins.`)
        : `The full plugin check has not run yet. ${!m.health || (m.unread || []).length && !m.masters.length ? "" : m.masters.length ? `${masterLead(m)}.` : "No master is missing."}`.trim(),
      small: `${(m.unread || []).length ? `${esc(unreadWords(m))} ` : ""}${notChecked(h).length ? "What houseCARL did not check stands on the card's page. " : ""}${lostLook(m) ? `${lostWords(m)}. ` : ""}${lightLook(m) ? `${lightWords(m)}. ` : ""}${parts.length ? esc(parts.slice(0, 4).join(", ")) + (parts.length > 4 ? `, and ${parts.length - 4} more kinds` : "") + ". " : ""}${o && alsoNoted(o) ? alsoNoted(o) + " " : ""}${m.lootPlugins.length ? `LOOT adds ${plural(m.lootPlugins.length, "note")}.` : noMasterlist(m) ? "LOOT's list of known problems is not on this PC yet." : ""}`,
      foot: h ? `Checked through houseCARL ${when(h.taken, C.app.now())}` : ""
    });
  }

  // the houseCARL tab: one closed row per plugin with open problems, worst first (broken references before the rest,
  // then by count); the kinds on top filter the list; 50 plugins a page (test_noai finding 17: 1,011 open boxes made one
  // 285,000-px page). The kind and the page are in the address: #card/plugins/hc/<kind|todo|all>/<page>; "todo" (what a
  // player can act on) is the first view
  function hcList(h, ctx) {
    const o = openOf(h);
    const parts = (ctx && ctx.parts) || [];
    const kind = parts[2] === "all" || o.kinds[parts[2]] ? parts[2] : o.act.total ? "todo" : "all";
    const rows = kind === "all" ? o.rows : kind === "todo" ? o.act.rows : o.rows.filter((r) => (r.open || {})[kind]);
    const pages = Math.max(1, Math.ceil(rows.length / PAGE));
    const at = Math.min(pages, Math.max(1, parseInt(parts[3], 10) || 1));
    const shown = rows.slice((at - 1) * PAGE, at * PAGE);
    const href = (k, p) => `#card/plugins/hc/${encodeURIComponent(k)}/${p}`;
    const kinds = `<div class="pc-kinds" role="group" aria-label="Show one kind" data-part="kinds">
      ${o.act.total ? `<a class="btn ghost${kind === "todo" ? " on" : ""}" href="${href("todo", 1)}"${kind === "todo" ? ' aria-current="true"' : ""}>To look at (${n(o.act.total)} in ${plural(o.act.rows.length, "plugin")})</a>` : ""}
      <a class="btn ghost${kind === "all" ? " on" : ""}" href="${href("all", 1)}"${kind === "all" ? ' aria-current="true"' : ""}>Everything found (${n(o.total)} in ${plural(o.plugins, "plugin")})</a>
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
    // counted as the open ones are: once per plugin and missing thing
    const left = new Set((h.elsewhere || []).map((f) => `${f.plugin}|${f.target}`)).size;
    return `<p class="small muted" data-part="hc-headline">${o.act.total ? `${plural(o.act.total, "problem")} to look at in ${n(o.act.rows.length)} of ${n(h.plugins)} plugins, worst first. Open a plugin for what is wrong.` : `Nothing for you to fix in ${n(h.plugins)} plugins.`} ${alsoNoted(o)}${o.quiet ? ` ${plural(o.quiet, "more plugin has", "more plugins have")} only findings Concord settled or that need nothing from you (in the full report).` : ""}${left ? ` ${plural(left, "broken link is", "broken links are")} not counted: another plugin already repairs or removes them, or they stand on this list a second time (in the full report).` : ""}</p>
      ${kinds}${pager}<div data-part="plugin-rows">${shown.map(row).join("")}</div>${pager}
      ${h.total > h.listed ? `<p class="small muted">houseCARL counted ${n(h.total)} findings and listed ${n(h.listed)}; the full list is in the report.</p>` : ""}`;
  }

  function page(m, ctx, sub) {
    // the lost settings or the light IDs open first when nothing else is there to look at
    const first = m.state === "gone" ? (m.masters.length ? "masters" : lostLook(m) ? "lost" : lightLook(m) ? "lightid" : "loot")
      : (lostLook(m) || lightLook(m)) && !(m.masters || []).length && !(m.h && openOf(m.h).act.total) ? (lostLook(m) ? "lost" : "lightid") : "hc";
    const tab = sub === "loot" || sub === "masters" || sub === "hc" || sub === "lightid" || sub === "lost" ? sub : first;
    const frame = (body, wwd) => ui.detailFrame(Object.assign({ title: "Plugin check", plan: "plugins", report: tab === "lost" ? "state\\lost.md" : tab === "lightid" ? "state\\lightid.md" : "state\\hccheck.md", cmd: "hccheck · deps", body }, wwd || {}));
    if (m.state === "error") return frame(ui.errorPanel(C.errors.explain(m.error), { card: "plugins" }));
    if (m.state === "empty") return frame(ui.emptyState({ title: "Not checked yet", body: "Concord has not checked this list's plugins yet. The full check needs houseCARL (recommended, not required) and Mod Organizer open on this profile; LOOT's notes and missing masters need neither.", action: { label: "Check now", action: "check", card: "plugins" }, cmd: "hccheck · deps" }));
    const h = m.h;
    const tabs = `<div class="tabs" role="tablist">
      <a class="tab${tab === "hc" ? " on" : ""}" role="tab" aria-selected="${tab === "hc"}" href="#card/plugins/hc">houseCARL check${m.off ? " (switched off)" : m.state === "gone" ? " (needs houseCARL)" : h ? ` (${n(openOf(h).act.total)})` : ""}</a>
      <a class="tab${tab === "loot" ? " on" : ""}" role="tab" aria-selected="${tab === "loot"}" href="#card/plugins/loot">LOOT notes${m.loot && !noMasterlist(m) ? ` (${n(m.lootPlugins.length)})` : ""}</a>
      <a class="tab${tab === "masters" ? " on" : ""}" role="tab" aria-selected="${tab === "masters"}" href="#card/plugins/masters">Missing masters${m.masters.length || m.health && !(m.unread || []).length ? ` (${n(m.masters.length)})` : ""}</a>
      <a class="tab${tab === "lightid" ? " on" : ""}" role="tab" aria-selected="${tab === "lightid"}" href="#card/plugins/lightid">IDs in light plugins${m.light ? ` (${n(lightLook(m))})` : ""}</a>
      <a class="tab${tab === "lost" ? " on" : ""}" role="tab" aria-selected="${tab === "lost"}" href="#card/plugins/lost">Lost script settings${m.lost ? ` (${n(lostLook(m))})` : ""}</a></div>`;
    let body;
    if (tab === "loot") {
      body = m.loot ? (m.lootPlugins.length ? `<div class="panel"><p class="small muted">LOOT's list of known problems (its masterlist) of ${esc(m.loot.masterlist_date || "?")}, read without starting LOOT.</p><table><thead><tr><th>Plugin</th><th>LOOT says</th><th>Dirty edits</th></tr></thead><tbody>
        ${m.lootPlugins.map((p) => `<tr><td><b>${esc(p.plugin)}</b><br><span class="small muted">${esc(p.mod)}</span></td><td class="small">${p.findings.map((f) => (f.kind === "warn" || f.kind === "error" ? badge("amber", "Warning") : badge("grey", "Note")) + " " + noteHtml(f.text)).join("<br>")}</td><td class="small">${n(p.itm)} identical to master, ${n(p.udr)} deleted references</td></tr>`).join("")}</tbody></table></div>`
        : noMasterlist(m) ? `<div class="panel">${badge("grey", "LOOT not run yet")} <p>LOOT's list of known problems (its masterlist) is not on this PC, so there are no LOOT notes to show. Run LOOT once (it downloads the list), then press Check again. Concord reads the list; it never starts LOOT.</p></div>`
        : `<div class="panel okbox"><h3>&#x2714; LOOT has nothing to say about your plugins</h3></div>`)
        : ui.emptyState({ title: "LOOT's notes not read yet", body: "Check now reads LOOT's list of known problems (LOOT itself is never started).", action: { label: "Check now", action: "check", card: "plugins" } });
    } else if (tab === "lightid") {
      body = lightTab(m);
    } else if (tab === "lost") {
      body = lostTab(m);
    } else if (tab === "masters") {
      // health.json not written yet (no deps run): not "No missing masters" over a list nothing read (polish020)
      body = !m.health && !m.masters.length ? ui.emptyState({ title: "Missing masters not checked yet", body: "Check now reads every active plugin's masters.", action: { label: "Check now", action: "check", card: "plugins" } })
        : m.masters.length ? m.masters.map((x) => `<div class="err" data-part="master"><h3>&#x2716; ${esc(x)}</h3><p>The game crashes at the start menu when a plugin's master is missing. ${masterOff(x) ? `You already have this one. Turn it on, or turn off the plugin that needs it: <a href="#full/switch">Mods on or off</a>.` : "Install the master, or turn off the plugin that needs it."}</p><p class="small muted">Known fix for this crash at startup: Chicken Soup names the missing master instead of crashing. ${ext("https://www.nexusmods.com/skyrimspecialedition/mods/198862", "Page")}</p></div>`).join("")
        : (m.unread || []).length ? `<div class="panel" data-part="unread-plugins"><p>${badge("amber", "Not all read")} ${esc(unreadWords(m))} Every other plugin's masters are in your list.</p><p class="small">Install the mod again, or turn the plugin off.</p></div>`
        : `<div class="panel okbox"><h3>&#x2714; No missing masters</h3><p>Every active plugin's masters are in your list.</p></div>`;
    } else if (m.state === "gone" && m.off) {
      body = `<div class="panel" data-part="gone"><h3>${badge("grey", "Switched off")} The full plugin check is left out</h3><p>You switched houseCARL off. Broken references, empty script links and faces that turn dark in the game are read through it. LOOT's notes and missing masters work without it: see the other two tabs.</p>
        <div class="row">${C.noHc.useAgain()}<a class="btn ghost" href="#settings">Settings</a></div></div>`;
    } else if (m.state === "gone") {
      body = `<div class="panel" data-part="gone"><h3>${badge("grey", "Needs houseCARL")} The full plugin check needs houseCARL</h3><p>Broken references, empty script links and faces that turn dark in the game are read through houseCARL, which Concord could not find. LOOT's notes and missing masters work without it: see the other two tabs.</p>
        <div class="row">${C.noHc.getIt()}${C.noHc.goWithout()}</div></div>`;
    } else if (!h) {
      body = ui.emptyState({ title: "The full plugin check has not run yet", body: "It looks for broken links, empty script links and faces that turn dark in the game. houseCARL does the reading, so houseCARL has to be set to this Mod Organizer list, and Mod Organizer has to be open on this profile.", action: { label: "Check now", action: "check", card: "plugins" } });
    } else if (!openOf(h).rows.length) {
      const q = openOf(h).quiet;
      body = notChecked(h).length ? "" : `<div class="panel okbox"><h3>&#x2714; houseCARL found nothing open in ${n(h.plugins)} plugins</h3>${q ? `<p class="small muted">${plural(q, "plugin has", "plugins have")} only findings Concord settled or that need nothing from you; they are in the full report.</p>` : ""}</div>`;
    } else {
      body = hcList(h, ctx);
    }
    if (tab === "hc" && m.state !== "gone") body = notChecked(h).map((t) => `<div class="panel" data-part="not-checked"><p>${badge("amber", "Not checked")} ${esc(t)}</p></div>`).join("") + body;
    return frame(tabs + body, {
      what: "<p>Every plugin checked through houseCARL: broken references, missing masters, unreadable records, links in scripts that lead nowhere because they were left empty (unfilled script properties), faces whose bake and record disagree. Plus LOOT's own notes, and IDs too high for a light plugin that others build on (a light master; read by Concord itself).</p>",
      why: "<p>A broken reference can crash the game when its cell loads. A face baked for another version of the person turns dark in the game.</p>",
      todo: "<p>Report a broken reference to the mod's author, or check for a newer version or a patch. For a patch a tool made (a generator's output), run that tool again instead. A missing master always needs fixing before you play. The grey kinds need nothing from you: look at a face only if it is wrong in the game; empty script links are for the mod's author.</p>"
    });
  }

  function text(m) {
    if (m.state === "empty" || m.state === "error") return "Plugin check: not checked yet.";
    const lines = [];
    if (m.h) { const o = openOf(m.h); lines.push(`Plugin check (houseCARL ${m.h.house_carl}): ${o.act.total} problems to look at in ${o.act.rows.length} of ${m.h.plugins} plugins. ${alsoNoted(o)}`.trim()); for (const r of o.act.rows) lines.push(`- ${r.plugin}: ${kindOrder(r.open || {}).filter(([k]) => ACT(k)).map(([k, v]) => kindWords(m.h, k, v)[1]).join(", ")}`); }
    else lines.push("Plugin check: the houseCARL check did not run.");
    for (const x of m.masters) lines.push(`Missing master: ${x}`);
    for (const r of lightRows(m)) for (const i of r.items.filter((i) => i.look)) lines.push(`ID in a light plugin, ${r.plugin}: ${i.what} (${i.id}). ${i.say}`);
    for (const x of ((m.lost && m.lost.rows) || []).filter((x) => x.look)) lines.push(`${LOST[x.kind] ? LOST[x.kind][0] : x.kind}: ${x.what}. ${x.say} What to do: ${x.todo}`);
    for (const p of m.lootPlugins) for (const f of p.findings) lines.push(`LOOT, ${p.plugin}: ${f.text}`);
    return lines.join("\n");
  }

  function plan(ctx) {
    const steps = [];
    if (!K.houseCarlMissing(ctx)) steps.push({ id: "hccheck", label: "Every plugin checked (houseCARL)", args: ["hccheck"] });
    steps.push({ id: "deps", label: "Missing masters, light IDs and LOOT's notes", args: ["deps"] });
    steps.push({ id: "lost", label: "Script settings a later plugin has emptied", args: ["lost"] });
    return { title: "Plugin check", steps };
  }

  // what Home says of houseCARL's check: the same numbers as the card
  const found = (m) => { const o = m.h && openOf(m.h); return o ? { total: o.act.total, plugins: o.act.rows.length, masters: m.masters.length ? masterLead(m) : "", partly: notChecked(m.h).length > 0 } : null; };

  K.register({ id: "plugins", found, title: "Plugin check", icon: "&#x2611;", order: 4, load, tile, page, text, plan, openOf, groupLine, kindWords, noteHtml });
})(window.Concord);
