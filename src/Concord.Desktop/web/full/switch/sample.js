// Sample data for the fake adapter (from disk only): `mo2 list` with its file, and `mo2 set` on the mods it lists, in the
// CLI's own shapes (lane fix022). Made-up mod names. A change really changes the sample, so the page can be pressed
// through. Loads before fixit/sample.js, whose answer for `mo2 set` takes every other name.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const FILE = "state\\mo2-list.json";
  const mods = [["Old Stone Bridges", true, "Places", []], ["Riverside Village", true, "Places", ["Riverside Village.esp"]],
    ["Harbour Lights", false, "Places", ["Harbour Lights.esm", "Harbour Lights - Fog.esp"]], ["Warm Lanterns", true, "Light", ["Warm Lanterns.esp"]],
    ["Better Candle Smoke <b>", true, "Light", []]];
  for (let k = 1; k <= 130; k++) mods.push([`Village Clutter Part ${k}`, k % 7 !== 0, "Clutter", k % 10 === 0 ? [`Village Clutter ${k}.esp`] : []]);
  const list = {
    taken: "2026-12-22T09:00:00", profile: "Main playthrough", unmanaged: 5,
    mods: mods.map(([name, on, under, plugins]) => ({ name, on, under, plugins })),
    plugins: mods.flatMap(([name, on, , plugins]) => plugins.map((p) => ({ name: p, on, mod: on ? name : null }))),
  };
  S.files[FILE] = list;
  const at = (a, k) => a.includes(k) ? a[a.indexOf(k) + 1] : null;
  const mine = (a) => a[0] === "mo2" && a[1] === "set" && (list.mods.some((m) => m.under && m.name === at(a, "--mod")) || list.plugins.some((p) => p.name === at(a, "--plugin")));
  const plan = (a) => {
    const word = a.includes("--on") ? "on" : "off", kind = a.includes("--mod") ? "mod" : "plugin", name = at(a, "--" + kind);
    const own = kind === "mod" && a.includes("--with-plugins") ? list.mods.find((x) => x.name === name).plugins : [];
    return { kind, name, action: word, own, changes: kind === "plugin" ? ["plugins.txt"] : own.length ? ["modlist.txt", "plugins.txt"] : ["modlist.txt"],
      lines: [own.length ? `Turn the mod "${name}" ${word} together with its plugin${own.length > 1 ? "s" : ""} ${own.map((p) => `"${p}"`).join(", ")} (the tick boxes in MO2's left and right pane).`
        : `Turn the ${kind} "${name}" ${word} (its tick box in MO2's ${kind === "mod" ? "left" : "right"} pane).`],
      warnings: own.length && word === "off" ? ["A save made with this mod on may not work well without it. Keep that save, so you can go back."] : [] };
  };
  S.calls.push({ match: (a) => a[0] === "mo2" && a[1] === "list", answer: (a, ad) => ad.scenario === "empty"
    ? { exit_code: 1, stdout: "", stderr: "error: no modlist.txt in C:\\Users\\you\\Games\\MO2\\profiles\\Default: not an MO2 profile folder" }
    : { exit_code: 0, stderr: "", stdout: JSON.stringify({ profile: list.profile, mods: list.mods.length, plugins: list.plugins.length }) } });
  S.calls.push({ match: (a) => mine(a) && !a.includes("--apply"), answer: (a) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ plan: plan(a) }) }) });
  S.writes.push({ write: true, match: (a) => mine(a) && a.includes("--apply"), apply: (a, ad) => {
    const p = plan(a), now = ad.files[FILE] || list;
    for (const x of now[p.kind + "s"]) if (x.name === p.name) x.on = p.action === "on";
    for (const x of now.plugins) if (p.own.includes(x.name)) x.on = p.action === "on";
    return { exit_code: 0, stdout: ["Done (change 20261222-091500):", "  " + p.lines[0], "  the lists as they were: backups\\mo2\\20261222-091500; ledger entry 4b8e2a6c1d30"] };
  } });
})(window.Concord);
