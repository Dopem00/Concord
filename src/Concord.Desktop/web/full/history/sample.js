// Sample data for the fake adapter (made-up mods): the ledger (LedgerEntry, snake_case), state\update-status.json
// (NEEDS_FROM_CLI C1), state\decisions.json (D1), Concord's own decision stores (fallback), state\bisect.json
// (BisectReport) and `session --list --json` (B1). Write commands change the made-up files, so the pages refresh.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const E = (id, when, kind, what, why, backup, extra) => Object.assign({ id, when, approx: false, kind, what, files: [], why, source: "user", backup, ref: null, recorded: when }, extra || {});
  const ledger = [
    E("a91c", "2026-12-18T21:40:00", "mo2", "accepted the list as it is", "stable for 3 sessions", null, { source: "user" }),
    E("b27d", "2026-12-19T18:00:00", "mo2", "turned on 3 mods, 2 plugins (ticked 1029 -> 1031)", "new armour set", "backups\\20261219-1800", { source: "lead" }),
    E("c4e0", "2026-12-19T22:10:00", "setting", "Northern Roads Overhaul: bShowMarkers = 0", "map clutter", "backups\\20261219-2210"),
    E("d802", "2026-12-20T09:05:00", "update", "Frost Armour Pack 2.0.4 -> 2.1.0", "crash on equip", "backups\\20261220-0905"),
    E("e113", "2026-12-20T09:12:00", "setting", "Quiet Camp Followers: follower limit 6", "more followers", null),
    E("f5a2", "2026-12-20T09:14:00", "setting", "Quiet Camp Followers: follower limit 4", "more makes camps lag", null, { corrects: "e113" })
  ];
  S.files["ledger\\changes.jsonl"] = ledger.map((e) => JSON.stringify(e)).join("\n") + "\n";
  S.files["state\\update-status.json"] = {
    taken: "2026-12-20T09:21:00", baseline: { id: "a91c", when: "2026-12-18T21:40:00", why: "stable for 3 sessions", run: "20261218-2140" },
    run: { id: "20261220-0921", taken: "2026-12-20T09:21:00" },
    changes: { new: ["Frost Armour Pack - Patch Hub", "Better Hearth Lighting", "Lantern Glow Fix"], removed: ["Old Map Markers"], changed: ["Frost Armour Pack", "Northern Roads Overhaul"], patched_only: ["Riverwood Expanded"] },
    redo: { applied: 1, lost: 1, items: [{ id: "r2", mod: "Northern Roads Overhaul", file: "NRO.ini", change: "bShowMarkers=0", state: "lost" }] }
  };
  S.files["state\\update-status.md"] = "# What changed\n";
  const items = [
    { kind: "crash-verdict", id: "FrostArmourPack.dll+0003A2C", what: "FrostArmourPack.dll+0003A2C", value: "fixed", reopened: true, why: "updated the mod", at: "2026-12-18T20:02:00", mod: "Frost Armour Pack" },
    { kind: "crash-verdict", id: "SkyrimSE.exe+0C1F2A0", what: "SkyrimSE.exe+0C1F2A0 (BSResourceNiBinaryStream)", value: "harmless", why: "once, on quit", at: "2026-12-16T22:40:00" },
    { kind: "pin", id: "p1", what: "SkyrimPrefs.ini [Display] iSize W", value: "2560", why: "a launcher keeps resetting it", at: "2026-12-15", state: "DRIFT", now: "1920" },
    { kind: "pin", id: "p2", what: "Better Hearth Lighting\\Presets\\Settings.json lanternRadius", value: "420", why: "softer lanterns", at: "2026-12-19", state: "same", now: "420" },
    { kind: "setting", id: "s1", what: "Quiet Camp Followers: follower limit", value: "4", why: "more makes camps lag", at: "2026-12-20" },
    { kind: "redo", id: "r1", mod: "Riverwood Expanded", file: "RWE.ini", what: "Riverwood Expanded\\RWE.ini", value: "bExtraGuards=0", why: "guards blocked the bridge", how: "Set bExtraGuards=0 in [General] again", at: "2026-12-12", state: "applied" },
    { kind: "redo", id: "r2", mod: "Northern Roads Overhaul", file: "NRO.ini", what: "Northern Roads Overhaul\\NRO.ini", value: "bShowMarkers=0", why: "map clutter", how: "Set bShowMarkers=0 in [Map] again", at: "2026-12-19", state: "lost" }
  ];
  S.files["state\\decisions.json"] = { taken: "2026-12-20T09:21:00", items };
  // Concord's own stores (what exists today; the fallback when state\decisions.json is missing)
  S.files["decisions\\crash-verdicts.json"] = { verdicts: [{ signature: "FrostArmourPack.dll+0003A2C", address_id: null, exception: "EXCEPTION_ACCESS_VIOLATION", verdict: "fixed", mod: "Frost Armour Pack", note: "updated the mod", at: "2026-12-18T20:02:00" }] };
  S.files["decisions\\pins.json"] = { format: "concord-pins/1", pins: [{ id: "p1", file: "SkyrimPrefs.ini", key: "Display.iSize W", value: "2560", why: "a launcher keeps resetting it", date: "2026-12-15" }] };
  S.files["decisions\\redo.json"] = { format: "concord-redo/1", edits: [{ id: "r2", mod: "Northern Roads Overhaul", file: "NRO.ini", change: "bShowMarkers=0", why: "map clutter", how: "Set bShowMarkers=0 in [Map] again", added: "2026-12-19", source: "add" }] };
  S.files["state\\bisect.json"] = {
    good: "s-1219-1900", bad: "s-1220-0830", from: "2026-12-19T19:00:00", to: "2026-12-20T08:30:00", symptom: ["FrostArmourPack.dll", "crash on equip"],
    rows: [
      { entry: ledger[3], score: 9.5, reasons: ["FrostArmourPack.dll is on the bad session's crash stack", "the change names the same mod"] },
      { entry: ledger[2], score: 1.0, reasons: [] },
      { entry: ledger[5], score: 0.5, reasons: [] }],
    steps: ["Undo the top suspect alone: put back backups\\20261220-0905 (Frost Armour Pack 2.0.4), play to the same point.", "Still broken: undo the other two changes, then play again."],
    notes: [] };
  S.files["state\\bisect.md"] = "# Bisect\n";

  S.calls.push({ match: (a) => a[0] === "session" && a[1] === "--list", answer: () => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ sessions: [
    { id: "s-1220-0830", started: "2026-12-20T08:30:00", minutes: 11, crashed: true, profile: "Main playthrough" },
    { id: "s-1219-1900", started: "2026-12-19T19:00:00", minutes: 96, crashed: false, profile: "Main playthrough" },
    { id: "s-1218-2000", started: "2026-12-18T20:00:00", minutes: 54, crashed: false, profile: "Main playthrough" }] }) }) });
  S.calls.push({ match: (a) => a[0] === "ledger" && a[1] === "import" && a.includes("--dry-run"), answer: () => ({ exit_code: 0, stderr: "",
    stdout: "would add 2 entries from MO2's backups:\n  2026-12-17 22:31  mo2  turned on 1 mod (Lantern Glow Fix)\n  2026-12-17 22:35  mo2  moved Better Hearth Lighting below Riverwood Expanded\n(dry run: nothing written)" }) });

  const addLine = (f, e) => { f.files["ledger\\changes.jsonl"] += JSON.stringify(e) + "\n"; };
  const opt = (a, k) => { const i = a.indexOf(k); return i >= 0 ? a[i + 1] : null; };
  S.writes.push({ write: true, match: (a) => a[0] === "ledger" && a[1] === "record",
    apply: (a, f) => { addLine(f, E("u" + Date.now().toString(36), "2026-12-20T09:45:00", opt(a, "--kind"), opt(a, "--what"), opt(a, "--why"), null)); return { exit_code: 0, stdout: ["recorded"] }; } });
  S.writes.push({ write: true, match: (a) => a[0] === "ledger" && a[1] === "import",
    apply: (a, f) => { addLine(f, E("i1", "2026-12-17T22:31:00", "mo2", "turned on 1 mod (Lantern Glow Fix)", null, null, { source: "import: mo2" })); return { exit_code: 0, stdout: ["imported 2"] }; } });
  S.writes.push({ write: true, match: (a) => a[0] === "update" && a[1] === "accept",
    apply: (a, f) => { const e = E("acc" + Date.now().toString(36), "2026-12-20T09:46:00", "mo2", "accepted the list as it is", opt(a, "--why"), null); addLine(f, e);
      f.files["state\\update-status.json"].baseline = { id: e.id, when: e.when, why: e.why }; return { exit_code: 0, stdout: ["accepted"] }; } });
  // redo apply (lane w021-redo): the preview (--dry-run --json, RedoPlan in snake_case) and the write of exactly it
  S.calls.push({ match: (a) => a[0] === "redo" && a[1] === "apply" && !a.includes("--yes"), answer: () => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ applied: false,
    summary: "redo apply: 1 file(s) to write, 0 record(s) into a new patch plugin, 0 by hand; 1 still applied", plan: { taken: "2026-12-20T09:40:00", applied: 1, notes: [], items: [
      { id: "r2", mod: "Northern Roads Overhaul", file: "NRO.ini", path: "C:\\Games\\MO2\\mods\\Northern Roads Overhaul\\NRO.ini", state: "lost", action: "write",
        sets: [{ kind: "key", key: "Map.bShowMarkers", value: "0" }], diff: ["  [Map]", "- bShowMarkers=1", "+ bShowMarkers=0"] }] } }) }) });
  S.writes.push({ write: true, match: (a) => a[0] === "redo" && a[1] === "apply" && a.includes("--yes"),
    apply: (a, f) => { (f.files["state\\decisions.json"].items || []).forEach((x) => { if (x.kind === "redo" && x.state === "lost") x.state = "applied"; });
      return { exit_code: 0, stdout: ["Done (redo apply 20261220-094100-ab12): 1 file(s) written and read back."] }; } });
  // read-only steps the pages run (bisect writes only its own report)
  S.writes.push({ write: false, match: (a) => ["bisect", "redo", "pin", "which", "hotkeys", "update"].includes(a[0]), apply: () => ({ exit_code: 0, stdout: [] }) });

  // `ledger since-good --json` (SinceGoodReport, snake_case; lane concord_desktop_wave2_ui): from the last crash-free
  // session, or from the newest good mark once `ledger mark-good` wrote one (ledger\good.jsonl); nothing written down yet:
  // no anchor
  S.sinceGood = {
    anchor: { kind: "session", id: "2026-12-19_19-00", when: "2026-12-19T20:36:00", label: "last crash-free run, session 2026-12-19_19-00" },
    now: "2026-12-20T09:30:00", list_source: "lists", baseline: ["modlist.txt", "plugins.txt", "loadorder.txt"],
    mods: [{ name: "Frost Armour Pack - Patch Hub", change: "added", off: false }, { name: "Old Map Markers", change: "removed" }, { name: "Better Hearth Lighting", change: "reordered" }],
    plugins: [{ name: "FrostArmourHub.esp", change: "added", off: false }, { name: "OldMapMarkers.esp", change: "removed" }],
    installs: [{ kind: "update", what: "Frost Armour Pack 2.0.4 -> 2.1.0", files: ["FrostArmourPack.dll"], times: 1, first: "2026-12-20T09:05:00", last: "2026-12-20T09:05:00", entries: ["d802"] }],
    settings: [{ kind: "setting", what: "Quiet Camp Followers: follower limit 4", files: [], times: 2, first: "2026-12-20T09:12:00", last: "2026-12-20T09:14:00", entries: ["e113", "f5a2"] }],
    reverts: [], saves: [], back_as_before: ["NRO.ini (changed 2 times)"],
    crashes: [{ signature: "EXCEPTION_ACCESS_VIOLATION at FrostArmourPack.dll+0003A2C", count: 2, before: 0, new: true, first: "2026-12-20T08:41:00", last: "2026-12-20T08:52:00", files: [] }],
    entries: 4, notes: [], summary: "Since the last crash-free run: 2 mods and 2 plugins added or removed, 1 moved, 1 update, 1 setting; 2 crashes, 1 kind never seen before."
  };
  S.calls.push({ match: (a) => a[0] === "ledger" && a[1] === "since-good", answer: (a, ad) => {
    const marks = (ad.files["ledger\\good.jsonl"] || "").split("\n").filter(Boolean).map((l) => JSON.parse(l));
    const r = JSON.parse(JSON.stringify(S.sinceGood));
    if (marks.length) {
      const m = marks[marks.length - 1];
      Object.assign(r, { anchor: { kind: "mark", id: m.id, when: m.when, label: "marked good" + (m.note ? ": " + m.note : "") }, mods: [], plugins: [], installs: [], settings: [], crashes: [],
        back_as_before: [], entries: 0, summary: "Nothing changed since the good mark." });
    } else if (!ad.files["ledger\\changes.jsonl"]) {
      Object.assign(r, { anchor: undefined, list_source: "none", baseline: [], mods: [], plugins: [], installs: [], settings: [], crashes: [], back_as_before: [], entries: 0,
        summary: "", notes: ["no anchor: no good mark and no game session that ended without a crash ('concord ledger mark-good' marks now as good; --since TIME|SESSION|ENTRY picks one)"] });
    }
    return { exit_code: 0, stderr: "", stdout: JSON.stringify(r, null, 2) };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "ledger" && a[1] === "mark-good",
    apply: (a, f) => { f.files["ledger\\good.jsonl"] = (f.files["ledger\\good.jsonl"] || "") + JSON.stringify({ id: "g" + Date.now().toString(36), when: "2026-12-20T09:50:00", note: opt(a, "--note"), source: "user" }) + "\n";
      return { exit_code: 0, stdout: ["marked good"] }; } });

  S.scenarios.old = (S.scenarios.old || []).concat((files) => { delete files["state\\decisions.json"]; });
  S.scenarios.empty = (S.scenarios.empty || []).concat((files) => {
    ["ledger\\changes.jsonl", "state\\update-status.json", "state\\decisions.json", "decisions\\crash-verdicts.json", "decisions\\pins.json", "decisions\\redo.json", "state\\bisect.json"].forEach((k) => delete files[k]);
  });
})(window.Concord);
