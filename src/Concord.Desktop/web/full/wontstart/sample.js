// Sample data for the fake adapter (from disk only): `wontstart --json` with its file, and `wontstart off`, in the CLI's own
// shapes (lane wontstart). Made-up mod names. Turning the plugins off really takes the finding out of the sample, so the
// page can be pressed through. "empty": the profile cannot be read; "nohc": nothing is found.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const FILE = "state\\wontstart.json", SHA = "3f9a1c5e7b2d4860";
  const names = ["The game's files and version", "SKSE", "Address Library", "Missing or unticked masters", "Too many plugins", "Plugins made for a newer game", "SKSE plugins that failed", "The newest crash log"];
  const docs = "C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition\\";
  const logs = [["SKSE: which SKSE plugins loaded", docs + "SKSE\\skse64.log", true], ["SKSE's start program: whether it found the game", docs + "SKSE\\skse64_loader.log", false]]
    .map(([name, path, there]) => there ? { name, path, there, written: "2026-12-24T08:55:00" } : { name, path, there });
  const report = (findings, answer) => ({
    taken: "2026-12-24T09:00:00", profile: "Main playthrough", game: "1.6.1170.0", skse: "2.2.6", answer,
    stops: findings.filter((f) => f.severity === "stops the start").length, may: findings.filter((f) => f.severity === "may stop it").length,
    unknown: findings.filter((f) => f.severity === "could not check").length, findings,
    checks: names.map((name, k) => {
      const f = findings.filter((x) => x.check === k + 1);
      return { number: k + 1, name, state: !f.length ? "ok" : f.every((x) => x.severity === "could not check") ? "could not check" : "found", what: f.length ? f.map((x) => x.title).join(", ") : "Nothing wrong found." };
    }),
    not_checked: ["What is inside your plugins (records, scripts), your meshes and textures, and the order of your plugins.", "Graphics drivers, ENB, overlays, antivirus and Windows."],
    logs, ms: 3700,
  });
  const missing = { check: 4, kind: "master-missing", severity: "stops the start", title: "Harbour Core.esm is missing",
    what: "Harbour Boats.esp, in the mod \"Harbour Boats <b>\", and 1 other plugin need it. It comes with \"Harbour Core\" on Nexus.", mod: "Harbour Boats <b>",
    do: "Install \"Harbour Core\", or turn off what needs it.", link: "https://www.nexusmods.com/skyrimspecialedition/mods/9200",
    plugins: [{ plugin: "Harbour Boats.esp", mod: "Harbour Boats <b>" }, { plugin: "Harbour Fog.esp", mod: "Harbour Fog" }],
    fixes: [{ label: "Turn off the 2 plugins that need it", command: ["wontstart", "off", "--needs", "Harbour Core.esm"] }] };
  const failed = { check: 7, kind: "dll-failed", severity: "may stop it", title: "SKSE could not load LanternGlow.dll", what: "SKSE's log says: disabled, incompatible with current version of the game.",
    mod: "Warm Lanterns", do: "Look for a version of the mod made for your game.", plugins: [], fixes: [{ label: "Turn off Warm Lanterns", command: ["mo2", "set", "--mod", "Warm Lanterns", "--off", "--with-plugins"] }] };
  const nolog = { check: 8, kind: "crash-unread", severity: "could not check", title: "The newest crash log", what: "It could not be read.", do: "Open it yourself, its place is below.", plugins: [], fixes: [] };
  const NONE = "Concord found nothing that stops the start. If the game still does not open, Concord does not know why: look at the logs.";
  S.files[FILE] = report([missing, failed, nolog], "Harbour Core.esm is missing. This stops the start.");
  S.scenarios.nohc = (S.scenarios.nohc || []).concat([(f) => { f[FILE] = report([], NONE); }]);
  const plan = { kind: "plugins", name: "Harbour Boats.esp", action: "off", changes: ["plugins.txt"],
    lines: ["Untick 3 plugins in MO2's right pane, as one change: \"Harbour Boats.esp\", \"Harbour Fog.esp\", \"Harbour Fog - Patch.esp\".", "2 of them need Harbour Core.esm.",
      "1 of them only because it needs a plugin that is turned off here: \"Harbour Fog - Patch.esp\"."],
    warnings: ["The mods stay on, only their plugins are off. A save made with these plugins may not work well without them, so keep your saves."] };
  const off = (a) => a[0] === "wontstart" && a[1] === "off" && a[3] === "Harbour Core.esm";
  S.calls.push({ match: (a) => a[0] === "wontstart" && a[1] === "--json", answer: (a, ad) => ad.scenario === "empty"
    ? { exit_code: 1, stdout: "", stderr: "error: no modlist.txt in C:\\Users\\you\\Games\\MO2\\profiles\\Default: not an MO2 profile folder" }
    : { exit_code: 0, stderr: "", stdout: JSON.stringify(ad.files[FILE]) } });
  S.calls.push({ match: (a) => off(a) && !a.includes("--apply"), answer: () => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ applied: false, sha: SHA, plan }) }) });
  S.writes.push({ write: true, match: (a) => off(a) && a.includes("--apply") && a[a.indexOf("--sha") + 1] === SHA, apply: (a, ad) => {
    ad.files[FILE] = report([failed, nolog], "SKSE could not load LanternGlow.dll. This may stop it. Concord found nothing that stops the start for certain.");
    return { exit_code: 0, stdout: ["Done (change 20261224-090100):"].concat(plan.lines.map((l) => "  " + l), ["  the lists as they were: backups\\mo2\\20261224-090100; ledger entry 5c7d9e1f2a34"]) };
  } });
})(window.Concord);
