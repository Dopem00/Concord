// "Patch age" (SkySteward's patch age check, ported from SkySteward by Piranha91): the patches of one mod against that
// mod, by the Nexus upload that holds each plugin. A patch uploaded before the mod it patches may have been made for an
// older version of it. Reads the newest state\patches\age\age-*.json (kind patch-age); the form runs `patches facts`
// (the profile's active plugins and masters) and `patches age --master M` on them (SkySteward's check takes one mod at a time:
// the one you are installing or updating), both into new files there. Offline: the upload dates come from the saved
// Nexus pages. SkySteward's meaning is kept word for word under "Details for mod authors"; the page says it in plain words.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, plural } = C.util;
  const ST = () => F.steward;
  const DIR = "state\\patches\\age";
  const CHRONO = {
    "potentially-outdated": ["amber", "Patch is older", "The patch was uploaded before the mod it patches. It may have been made for an earlier version."],
    "same-upload-time": ["grey", "Same upload", "Both came in the same upload (a collection), so the dates say nothing either way."],
    "patch-uploaded-later": ["green", "Patch is newer", "The patch was uploaded after the mod it patches."],
    unknown: ["grey", "No dates", "Concord has no upload date for one of them (its Nexus page is not saved, or its file is not known)."],
  };

  // the two steps, into new files in DIR (absolute: the CLI resolves a relative path from its own folder)
  async function steps(a, master) {
    const root = await ST().root(a), t = ST().stamp(), dir = root ? root + "\\" + DIR : DIR;
    return [["patches", "facts", "--out", `${dir}\\facts-${t}.json`],
      ["patches", "age", "--facts", `${dir}\\facts-${t}.json`, "--master", master, "--out", `${dir}\\age-${t}.json`]];
  }
  async function load(a) {
    const file = await ST().newest(a, DIR, /^age-.*\.json$/i);
    if (!file) return { none: true };
    const r = await ST().read(a, file);
    return r.error ? { error: r.error } : { file, d: r.data };
  }
  const cmps = (d) => (d && d.comparisons) || [];
  // no plugin in the list is a patch for that mod: the plain answer, not a gap (the second is how notes up to 0.2.1 put it)
  const NOTHING = "None of your plugins is a patch for this mod, so there is nothing to compare.";
  const isNothing = (g) => g === NOTHING || /^No matching declared dependency/.test(g);
  // the other sentences of notes made before 0.2.1's plain words
  const OLD = [[/^(.+) has no readable master list\..*$/, "$1 could not be read, so Concord does not know which mods it needs. Check again; if it stays, install that mod again."],
    [/^No unique source archive can be established\..*$/, "Concord cannot tell which download this plugin came from."],
    [/^The master archive is unresolved\.$/, "Concord does not know which download the main mod came from."],
    [/^No earlier upload in the same file lineage was found on this page\.$/, "The saved Nexus page shows no earlier version of this file."],
    [/^No patch upload time or master filename lineage is available\.$/, "Concord has no upload date for the patch, or no older files of the main mod to compare with."]];
  const plain = (g) => OLD.reduce((t, [re, to]) => t.replace(re, to), String(g || ""));
  const gapsOf = (d) => ((d && d.coverageGaps) || []).filter((g) => !isNothing(g)).map(plain);

  F.homeCards.push({
    id: "steward-age", order: 86,
    async render(ctx) {
      const s = await load(ctx.adapter);
      const base = { href: "card/age", icon: "&#x231B;", title: "Patch age", run: "patches age --master" };
      if (s.error) return ST().failed(base, s.error);
      if (s.none) return ST().notYet(Object.assign(base, { big: "Concord has not compared a mod's patches by upload date yet.", small: `Useful before you update a mod. ${esc(ST().DATE)} No internet: it reads the saved Nexus pages.` }));
      if (!cmps(s.d).length) return ST().card(Object.assign(base, { kind: "good", tag: badge("green", "Nothing to do"), big: `None of your plugins is a patch for ${(s.d.asked && esc(s.d.asked.master || "")) || "the mod you checked"}.`, small: "There was nothing to compare.", foot: "Upload dates from the saved Nexus pages" }));
      const c = cmps(s.d), older = c.filter((x) => x.needsReview), nodate = c.filter((x) => x.chronology === "unknown");
      return ST().card(Object.assign(base, {
        kind: older.length ? "warn" : "good", tag: older.length ? badge("amber", plural(older.length, "patch", "patches") + " to check") : badge("green", "None older"),
        big: older.length ? `${plural(older.length, "patch was", "patches were")} uploaded before the mod ${older.length === 1 ? "it patches" : "they patch"}.` : `No patch is older than the mod it patches (${plural(c.length, "pair")} compared).`,
        small: `${older.length ? esc(older[0].patch) + " against " + esc(older[0].master) + ". " : ""}${nodate.length ? plural(nodate.length, "pair") + " without dates. " : ""}${esc(ST().DATE)}`,
        foot: "Upload dates from the saved Nexus pages",
      }));
    }
  });

  async function view(ctx) {
    const a = ctx.adapter, s = await load(a);
    const what = `<p>A patch is a small extra plugin that makes two mods work together. You pick a mod. Concord finds the patches you have for it and looks which are older than the mod itself.</p>`;
    const why = `<p>When a mod gets an update, an old patch can undo parts of that update. Useful right after you update a mod.</p>`;
    const todo = `${s.d && !cmps(s.d).length ? "<p>Nothing for the last mod you checked. Pick another one below if you like.</p>"
      : `<p>Is a patch older? Open its Nexus page and look if there is a newer one. ${esc(ST().DATE)}</p>`}`;
    const list = await F.fixit.modList(a);
    const asked = (s.d && s.d.asked && s.d.asked.master) || ""; // notes up to 0.2.1 do not say which mod was asked for
    const last = asked || (s.d && cmps(s.d)[0] ? cmps(s.d)[0].master : "");
    const head = `<form class="panel row" data-age-form><label for="agem">Which mod?</label><input id="agem" type="text" list="agelist" autocomplete="off" value="${esc(last)}" placeholder="Type a part of its name" data-fs="width-220px"><datalist id="agelist">${((list && list.plugins) || []).filter((p) => p.on).map((p) => `<option value="${esc(p.name)}"></option>`).join("")}</datalist>
      ${ST().running("Patch age:") ? `<button class="btn" type="submit" disabled>&#x23F3; Checking&hellip;</button>` : `<button class="btn primary" type="submit">Check its patches</button>`}<span class="small muted">Changes nothing and does not go online. A big list takes a minute or two.</span></form>`;
    if (s.error || s.none) return F.detail({ title: "Patch age", what, why, todo, body: head + ST().refusedNote("Patch age:") + (s.error ? ST().errorPanel(s.error) : `<div class="panel"><h3>Not checked yet</h3><p class="muted">Pick a mod above, then press Check its patches.</p></div>`) + ST().CREDIT });
    const d = s.d, c = cmps(d);
    const row = (x) => { const k = CHRONO[x.chronology] || CHRONO.unknown; const p = (d.plugins || {})[x.patch] || {}, m = (d.plugins || {})[x.master] || {};
      const up = (r) => r && r.release ? `${esc(r.release.name || "")} ${esc(r.release.version || "")}<br><span class="small muted">${esc(String(r.release.uploadedUtc || "").slice(0, 10))}</span>` : `<span class="small muted">no upload known</span>`;
      return `<tr><td><b>${esc(x.patch)}</b><br>${up(p)}</td><td><b>${esc(x.master)}</b><br>${up(m)}</td><td>${badge(k[0], k[1])}<div class="small muted">${esc(k[2])}</div>
        ${x.baseline && x.baseline.gap ? `<div class="small muted">${esc(plain(x.baseline.gap))}</div>` : ""}${x.statedTargetDiffers ? `<div class="small">${badge("amber", "Not the version the patch names")}</div>` : ""}</td></tr>`; };
    const order = ["potentially-outdated", "unknown", "same-upload-time", "patch-uploaded-later"];
    const sorted = c.slice().sort((x, y) => order.indexOf(x.chronology) - order.indexOf(y.chronology));
    const gaps = gapsOf(d);
    const gapBox = gaps.length ? `<details class="item"><summary><span class="t">What Concord could not read (${gaps.length})</span></summary><div class="body small"><ul>${gaps.map((g) => `<li>${esc(g)}</li>`).join("")}</ul></div></details>` : "";
    const authors = d.meaning ? `<details class="item" data-part="authors"><summary><span class="t">Details for mod authors</span></summary><div class="body small">${esc(d.meaning)}</div></details>` : "";
    const foot = `${gapBox}${authors}
        <p class="small muted">Profile ${esc(d.profile || "")}${d.history ? ", with the installation history" : ""}; checked ${esc(C.util.when ? C.util.when(d.createdUtc) : d.createdUtc)}.</p>
        ${ST().CREDIT}`;
    if (!c.length) return F.detail({ title: "Patch age", what, why, todo, report: s.file, copy: "Patch age (Concord): " + (asked ? NOTHING.replace("this mod", asked) : NOTHING),
      body: `${head}${ST().refusedNote("Patch age:")}<div class="panel" data-part="nothing" role="status"><h3>${badge("green", "Nothing to do")} Nothing to compare</h3><p>${asked ? NOTHING.replace("this mod", `<b>${esc(asked)}</b>`) : NOTHING.replace("this mod", "the mod you checked last")}</p><p class="muted">That is normal: most mods have no patch.</p>${asked ? "" : `<p class="muted">Which mod that was is not known: an older Concord made this check and did not write the name down. The next check names it.</p>`}</div>${foot}` });
    return F.detail({ title: "Patch age", what, why, todo, report: s.file,
      copy: `Patch age (Concord): ${plural(c.length, "patch", "patches")} compared.\n` + sorted.map((x) => `- ${x.patch} -> ${x.master}: ${(CHRONO[x.chronology] || CHRONO.unknown)[1]}`).join("\n") + `\n${d.meaning || ""}`,
      body: `${head}
        ${ST().refusedNote("Patch age:")}${c.length && c.every((x) => x.chronology === "unknown") ? `<div class="panel small" role="status">${badge("grey", "No dates")} Concord does not know when these mods were uploaded. Save their Nexus pages first, in <a href="#card/pages">Saved Nexus pages</a>, then check again.</div>` : ""}<div class="panel small" role="note">${badge("grey", "What a date means")} A patch older than the mod it patches may be out of date, or it may still fit. ${esc(ST().DATE)}</div>
        <div class="panel"><h3>${plural(c.length, "patch", "patches")} compared</h3>
          <table><thead><tr><th>Patch</th><th>For this mod</th><th>Which is older</th></tr></thead><tbody>${sorted.map(row).join("")}</tbody></table></div>
        ${foot}` });
  }

  function bind(root, ctx) {
    const f = root.querySelector("[data-age-form]");
    if (f) f.addEventListener("submit", async (e) => {
      e.preventDefault();
      const box = root.querySelector("#agem"), typed = box.value.trim(), q = typed.toLowerCase();
      if (!typed) { F.toast("&#x2716; Pick a mod first."); return; }
      // a part of a name is enough when only one plugin has it; a name nobody has would end as "nothing to compare"
      const on = [...root.querySelectorAll("#agelist option")].map((o) => o.value);
      const hits = on.filter((p) => p.toLowerCase() === q).concat(on.filter((p) => p.toLowerCase() !== q && p.toLowerCase().includes(q)));
      if (on.length && !hits.length) { F.toast(`&#x2716; No plugin that is on has "${esc(typed)}" in its name.`); return; }
      if (hits.length > 1 && hits[0].toLowerCase() !== q) { F.toast(`&#x2716; ${hits.length} plugins have "${esc(typed)}" in their name. Pick one from the list.`); return; }
      const m = hits[0] || typed;
      box.value = m;
      await ST().runSteps(ctx, "Patch age: " + m, await steps(ctx.adapter, m));
    });
  }

  F.pages.push({ route: /^card\/age(\/|$)/, render: view, bind });
  F.stewardAge = { steps };
})(window.Concord);
