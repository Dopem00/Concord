// "Patch age" (SkySteward's patch age check, ported from SkySteward by Piranha91): the patches of one mod against that
// mod, by the Nexus upload that holds each plugin. A patch uploaded before the mod it patches may have been made for an
// older version of it. Reads the newest state\patches\age\age-*.json (kind patch-age); the form runs `patches facts`
// (the profile's active plugins and masters) and `patches age --master M` on them (SkySteward's check takes one mod at a time:
// the one you are installing or updating), both into new files there. Offline: the upload dates come from the saved
// Nexus pages. SkySteward's meaning is kept word for word, and the window adds: a date is a reason to check, not proof.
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

  F.homeCards.push({
    id: "steward-age", order: 86,
    async render(ctx) {
      const s = await load(ctx.adapter);
      const base = { href: "card/age", icon: "&#x231B;", title: "Patch age", run: "patches age --master" };
      if (s.error) return ST().failed(base, s.error);
      if (s.none) return ST().notYet(Object.assign(base, { big: "Concord has not compared a mod's patches by upload date yet.", small: `Useful before you update a mod. ${esc(ST().DATE)} No internet: it reads the saved Nexus pages.` }));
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
    const what = `<p>The patches of one mod against that mod, by the Nexus upload that holds each plugin. Name the mod you are installing or updating.</p>`;
    const why = `<p>A patch uploaded before the mod it patches may have been made for an older version of that mod, and may undo some of its changes.</p>`;
    const todo = `<p>${esc(ST().DATE)} Open the patch's page and its changelog, or ask your AI app to compare the records.</p>`;
    const last = s.d && cmps(s.d)[0] ? cmps(s.d)[0].master : "";
    const head = `<form class="panel row" data-age-form><label for="agem">The mod's plugin</label><input id="agem" type="text" value="${esc(last)}" placeholder="for example Frost Armour Pack.esp" data-fs="width-220px">
      ${ST().running("Patch age:") ? `<button class="btn" type="submit" disabled>&#x23F3; Checking&hellip;</button>` : `<button class="btn primary" type="submit">Check its patches</button>`}<span class="small muted">Reads your profile and the saved Nexus pages; asks nobody. On a list of a few thousand mods it takes a minute or two, because it reads the whole profile first.</span></form>`;
    if (s.error || s.none) return F.detail({ title: "Patch age", what, why, todo, body: head + ST().refusedNote("Patch age:") + (s.error ? ST().errorPanel(s.error) : `<div class="panel"><h3>Not checked yet</h3><p class="muted">Name a mod's plugin above. It takes from a few seconds on a small list to a minute or two on one of a few thousand mods.</p></div>`) + ST().CREDIT });
    const d = s.d, c = cmps(d);
    const row = (x) => { const k = CHRONO[x.chronology] || CHRONO.unknown; const p = (d.plugins || {})[x.patch] || {}, m = (d.plugins || {})[x.master] || {};
      const up = (r) => r && r.release ? `${esc(r.release.name || "")} ${esc(r.release.version || "")}<br><span class="small muted">${esc(String(r.release.uploadedUtc || "").slice(0, 10))}</span>` : `<span class="small muted">no upload known</span>`;
      return `<tr><td><b>${esc(x.patch)}</b><br>${up(p)}</td><td><b>${esc(x.master)}</b><br>${up(m)}</td><td>${badge(k[0], k[1])}<div class="small muted">${esc(k[2])}</div>
        ${x.baseline && x.baseline.gap ? `<div class="small muted">${esc(x.baseline.gap)}</div>` : ""}${x.statedTargetDiffers ? `<div class="small">${badge("amber", "Not the version the patch names")}</div>` : ""}</td></tr>`; };
    const order = ["potentially-outdated", "unknown", "same-upload-time", "patch-uploaded-later"];
    const sorted = c.slice().sort((x, y) => order.indexOf(x.chronology) - order.indexOf(y.chronology));
    return F.detail({ title: "Patch age", what, why, todo, report: s.file,
      copy: `Patch age (Concord): ${c.length} pair(s).\n` + sorted.map((x) => `- ${x.patch} -> ${x.master}: ${(CHRONO[x.chronology] || CHRONO.unknown)[1]}`).join("\n") + `\n${d.meaning || ""}`,
      body: `${head}
        ${ST().refusedNote("Patch age:")}${c.length && c.every((x) => x.chronology === "unknown") ? `<div class="panel small" role="status">${badge("grey", "No dates")} None of the ${plural(c.length, "pair")} has an upload date: Concord has no saved Nexus page for these mods. Save their pages by Nexus number in <a href="#card/pages">Saved Nexus pages</a> (each asks Nexus once); then check again.</div>` : ""}<div class="panel small" role="note">${badge("grey", "What a date means")} ${esc(d.meaning || "")} ${esc(ST().DATE)}</div>
        <div class="panel"><h3>${plural(c.length, "pair")} compared</h3>
          ${c.length ? `<table><thead><tr><th>Patch</th><th>Patches</th><th>Upload order</th></tr></thead><tbody>${sorted.map(row).join("")}</tbody></table>` : `<p class="muted">No patch in your profile names this mod as a master Concord could date.</p>`}</div>
        ${(d.coverageGaps || []).length ? `<details class="item"><summary><span class="t">${plural(d.coverageGaps.length, "gap")} in what Concord could read</span></summary><div class="body small"><ul>${d.coverageGaps.map((g) => `<li>${esc(g)}</li>`).join("")}</ul></div></details>` : ""}
        <p class="small muted">Profile ${esc(d.profile || "")}${d.history ? ", with the installation history" : ""}; checked ${esc(C.util.when ? C.util.when(d.createdUtc) : d.createdUtc)}.</p>
        ${ST().CREDIT}` });
  }

  function bind(root, ctx) {
    const f = root.querySelector("[data-age-form]");
    if (f) f.addEventListener("submit", async (e) => {
      e.preventDefault();
      const m = root.querySelector("#agem").value.trim();
      if (!m) { F.toast("&#x2716; Name the mod's plugin first, for example its .esp or .esm file."); return; }
      await ST().runSteps(ctx, "Patch age: " + m, await steps(ctx.adapter, m));
    });
  }

  F.pages.push({ route: /^card\/age(\/|$)/, render: view, bind });
  F.stewardAge = { steps };
})(window.Concord);
