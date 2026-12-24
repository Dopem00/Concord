// "Patches you already have" (SkySteward's local patch discovery, ported from SkySteward by Piranha91): patches already on
// this PC for mods you have. Reads the three hit lists `concord patches local | pool | fomod` write (state\patches\
// patchfind.json, poolprobe.json, fomodprobe.json; schema 1, SkySteward's DiscoveryHits shape) and `tools --json` for 7-Zip, which
// the downloads and installer parts need. Read only: Check again runs the reads; nothing is installed or switched on.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, plural, n } = C.util;
  const ST = () => F.steward;
  const FILES = { local: "state\\patches\\patchfind.json", pool: "state\\patches\\poolprobe.json", fomod: "state\\patches\\fomodprobe.json" };
  const PART = {
    local: ["Turned off, or in another list", "plugins that master both mods: installed but switched off, or in another Mod Organizer list on this PC", ["patches", "local"]],
    pool: ["Downloads you never installed", "archives in your downloads folder whose plugins would install now (or need one more master)", ["patches", "pool"]],
    fomod: ["Installer options you skipped", "options a mod's own installer recommends for plugins you have active now, which you did not take", ["patches", "fomod"]],
  };
  // SkySteward's hit kinds and states in plain words
  const KIND = { active: "Active", installed: "Installed but off", "other-list": "In another list", download: "A download", "pool-archive": "Never installed", "fomod-option": "Installer option" };

  async function load(a) {
    const out = { parts: {}, errors: [] };
    for (const k of Object.keys(FILES)) {
      const r = await ST().read(a, FILES[k]);
      if (r.error) out.errors.push(r.error); else if (r.data) out.parts[k] = r.data;
    }
    // 7-Zip: the downloads and installer parts open archives with it
    const t = await a.call(["tools", "--json"]).catch(() => null);
    let tools = null;
    try { tools = t && t.exit_code === 0 ? JSON.parse(t.stdout) : null; } catch { tools = null; }
    const z = tools && (tools.tools || []).find((x) => x.name === "7z");
    out.sevenZip = z ? !!z.found : null; // null: this Concord does not say
    return out;
  }
  // one row per patch plugin and pair: the same plugin in two archive versions (build4, build9) is one row naming both
  function hits(p) {
    const rows = [], seen = new Map();
    for (const h of (p && p.hits) || []) {
      const key = String(h.file || "").toLowerCase() + "|" + pairText(h).toLowerCase() + "|" + short(h);
      const first = seen.get(key);
      if (first) { (first.also = first.also || []).push((h.where || {}).archive || ""); continue; }
      const row = Object.assign({}, h);
      seen.set(key, row);
      rows.push(row);
    }
    return rows;
  }
  // a hit already active in this list is listed, not counted: it is in use, not waiting
  const active = (h) => /^active$/i.test(String((h.detail || {}).state || h.kind));
  // a download whose plugin needs a master this list does not have: a patch for a mod you do not have (Estates of
  // Skyrim patches without Estates of Skyrim), not a patch for your mods. Shown apart, folded, and not counted (re-tests
  // 21 Dec: most of the 40 download "candidates" were these)
  const short = (h) => h.kind === "pool-archive" && !(h.detail || {}).applicable;
  const waiting = (p) => hits(p).filter((h) => !active(h) && !short(h));
  const total = (s) => Object.values(s.parts).reduce((k, p) => k + waiting(p).length, 0);

  F.homeCards.push({
    id: "steward-patches", order: 80,
    async render(ctx) {
      const s = await load(ctx.adapter);
      const base = { href: "card/patches", icon: "&#x1F9E9;", title: "Patches you already have", run: "patches local" };
      if (s.errors.length) return ST().failed(base, s.errors[0]);
      if (!Object.keys(s.parts).length) return ST().notYet(Object.assign(base, { big: "Concord has not looked for patches on this PC yet.", small: "It looks in switched-off mods, your other lists, your downloads and the installers you ran. No internet, no AI." }));
      // a part that could not read every place it meant to (complete: false): "None found" there, not an all-clear (polish020)
      const k = total(s), noZip = s.sevenZip === false, partly = Object.values(s.parts).filter((p) => p.complete === false);
      if (noZip && !s.parts.local) return ST().card(Object.assign(base, { kind: "gone", tag: badge("grey", "Needs 7-Zip"), big: "Needs 7-Zip to look inside your downloads.", small: "Switched-off mods and other lists still work without it.", foot: "7-Zip: Your tools" }));
      return ST().card(Object.assign(base, {
        kind: k ? "warn" : "good", tag: k ? badge("amber", plural(k, "candidate")) : partly.length ? badge("grey", "None found so far") : badge("green", "None found"),
        big: k ? `${plural(k, "possible patch", "possible patches")} already on this PC.` : partly.length ? "No patch for your mods found in the places Concord could read." : "No patch for your mods is waiting on this PC.",
        small: k ? `${esc(waiting(Object.values(s.parts).find((p) => waiting(p).length))[0].file)}${k > 1 ? " and more" : ""}. A candidate, not a fix.` : `Looked in: ${Object.keys(s.parts).map((x) => PART[x][0].toLowerCase()).join("; ")}.${partly.length ? ` Not read: ${esc(((partly[0].sourcesNotSearched || [])[0] || {}).why || "some places")}.` : ""}`,
        foot: noZip ? "Downloads not read: needs 7-Zip" : "On this PC only",
      }));
    }
  });

  function where(h) {
    const w = h.where || {}, d = h.detail || {};
    if (h.kind === "fomod-option") return `${esc(d.mod || "")}: ${esc([d.step, d.group, d.option].filter(Boolean).join(" > "))}<br><span class="small muted">${esc(w.archive || "")}</span>`;
    if (w.archive) return `${esc(w.archive)}${w.entry && w.entry !== h.file ? `<br><span class="small muted">${esc(w.entry)}</span>` : ""}${(h.also || []).filter(Boolean).length ? `<br><span class="small muted">also in ${h.also.filter(Boolean).map(esc).join(", ")}</span>` : ""}`;
    return `${esc(w.mod || "")}${w.instance ? ` <span class="small muted">(list: ${esc(w.instance)})</span>` : ""}`;
  }
  function pairText(h) {
    const d = h.detail || {};
    const pr = d.pair || d.realMasters || d.activeConditions || d.conditions || [];
    return (pr.length ? pr : (h.masters || []).filter((m) => !/^(Skyrim|Update|Dawnguard|HearthFires|Dragonborn)\.esm$/i.test(m))).join(" + ");
  }
  const pair = (h) => esc(pairText(h));
  function state(h) {
    const d = h.detail || {};
    if (h.kind === "pool-archive") return d.applicable ? badge("green", "Would install now") : badge("grey", `Needs ${(d.absentMasters || []).length ? d.absentMasters.join(", ") : "a mod you do not have"}`);
    if (h.kind === "fomod-option") return badge(d.verdict === "ABSENT" ? "amber" : "grey", d.verdict === "ABSENT" ? "Not taken" : d.verdict || "");
    return badge(h.kind === "active" ? "grey" : "amber", KIND[d.state ? String(d.state).toLowerCase().replace(/ /g, "-") : h.kind] || d.state || KIND[h.kind] || h.kind);
  }

  function partPanel(key, p, s) {
    const [title0, what0, args] = PART[key];
    // patch finding has two modes (SkySteward's patchfind): for pairs asked, every place on this PC including switched-off mods;
    // without pairs (the survey Look again runs), only what your other Mod Organizer lists ship that would apply here
    const asked = p && p.mode === "pair" ? ((p.detail || {}).pairsAsked || []).map((x) => x.join(" + ")).join("; ") : "";
    const title = key === "local" && p && p.mode !== "pair" ? "In your other lists" : title0;
    const what = key !== "local" || !p ? what0 : p.mode === "pair"
      ? `patches for both mods you asked about (${asked}): switched off here, or in another Mod Organizer list on this PC`
      : "what your other Mod Organizer lists on this PC ship that would apply to this list (ask your AI app for a pair to also see switched-off mods here)";
    const needsZip = key !== "local" && s.sevenZip === false;
    const btn = ST().runButton(title, [args], p ? "&#x21BB; Look again" : "Look now", { disabled: needsZip });
    if (!p) return `<div class="panel" data-part="${key}"><div class="row" data-fs="jc-space-between"><h3>${esc(title)}</h3>${btn}</div>
      <p class="muted">${esc(what[0].toUpperCase() + what.slice(1))}.</p>
      ${needsZip ? `<p class="small">${badge("grey", "Needs 7-Zip")} Concord opens archives with 7-Zip and never runs anything inside them. <a href="#tools">Your tools</a></p>` : `<p class="small muted">Not looked yet.</p>`}</div>`;
    const all = hits(p), list = all.filter((h) => !short(h)), apart = all.filter(short), w = waiting(p).length, c = p.counts || {};
    const row = (h) => `<tr><td><b>${esc(h.file)}</b></td><td class="small">${pair(h)}</td><td class="small">${where(h)}</td><td>${state(h)}</td></tr>`;
    return `<div class="panel" data-part="${key}"><div class="row" data-fs="jc-space-between"><h3>${esc(title)} ${w ? badge("amber", plural(w, "patch", "patches") + " to look at") : list.length ? badge("grey", "Already active") : badge("green", "None found")}</h3>${btn}</div>
      ${ST().refusedNote(title)}
      <p class="small muted">${esc(what[0].toUpperCase() + what.slice(1))}. ${n(c.judged || 0)} looked at${c.unjudgeable ? `, ${n(c.unjudgeable)} could not be read` : ""}${p.complete === false ? "; <b>not everything was searched</b>" : ""}, ${esc(C.util.when ? C.util.when(p.generatedUtc) : p.generatedUtc)}.</p>
      ${list.length ? `<table><thead><tr><th>Patch</th><th>For</th><th>Where</th><th>State</th></tr></thead><tbody>${list.map(row).join("")}</tbody></table>` : `<p class="muted">${apart.length ? "No patch here for mods you have." : "Nothing found here."}</p>`}
      ${apart.length ? `<details class="item" data-part="not-yours"><summary><span class="t">${plural(apart.length, "patch", "patches")} for mods you do not have</span></summary><div class="body small">
        <p class="muted">These downloads need a plugin that is not in this list, most often the very mod they patch. They are of no use here unless you install that mod.</p>
        <table><thead><tr><th>Patch</th><th>For</th><th>Where</th><th>Needs</th></tr></thead><tbody>${apart.map(row).join("")}</tbody></table></div></details>` : ""}
      ${(p.unjudgeableItems || []).length ? `<details class="item"><summary><span class="t">${plural(p.unjudgeableItems.length, "file Concord could not read", "files Concord could not read")}</span></summary><div class="body small"><ul>${p.unjudgeableItems.map((u) => `<li>${esc(u.what)}: ${esc(u.why)}</li>`).join("")}</ul></div></details>` : ""}
      ${(p.sourcesNotSearched || []).length ? `<p class="small">${badge("amber", "Not searched")} ${p.sourcesNotSearched.map((x) => esc(x.path || x.name || x.why || JSON.stringify(x))).join("; ")}</p>` : ""}</div>`;
  }

  async function view(ctx) {
    const s = await load(ctx.adapter);
    const k = total(s);
    const what = `<p>Patches for mods you have that are already on this PC: switched off in Mod Organizer, in one of your other lists, in your downloads, or an installer option you did not take.</p>`;
    const why = `<p>A patch you already own is the quickest fix for two mods that clash, and you do not need to search Nexus for it.</p>`;
    const todo = `<p>${esc(ST().CANDIDATE)} Concord only lists them; it switches nothing on and installs nothing.</p>`;
    const copy = `Patches already on this PC (Concord): ${k} candidate(s).\n` + Object.entries(s.parts).map(([key, p]) => hits(p).filter((h) => !short(h)).map((h) => `- ${h.file} [${PART[key][0]}]`).join("\n")).filter(Boolean).join("\n");
    return F.detail({ title: "Patches you already have", args: ["patches", "local"], copy, what, why, todo,
      body: `${s.errors.map(ST().errorPanel).join("")}
        ${s.sevenZip === false ? `<div class="panel small" role="status">${badge("grey", "7-Zip not found")} Your downloads and installers are read with 7-Zip. Switched-off mods and other lists work without it. <a href="#tools">Your tools</a></div>` : ""}
        ${Object.keys(PART).map((key) => partPanel(key, s.parts[key], s)).join("")}
        ${ST().CREDIT}` });
  }

  F.pages.push({ route: /^card\/patches(\/|$)/, render: view });
  F.stewardPatches = { load };
})(window.Concord);
