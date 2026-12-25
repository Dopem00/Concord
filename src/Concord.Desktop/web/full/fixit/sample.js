// Sample data for the fake adapter (from disk only): state\fixit.json, `mo2 set ... --json` (the preview) and
// `mo2 changes --json` in the CLI's own shapes (lane concordwrite1221). Made-up mod names. The "empty" scenario has no
// fixit.json yet; "nohc" one with nothing to install. Lane concordwrite2_1221: a save step, a broken-link step and a
// missing master in fixit.json, state\linkfix.json (the preview), `fixit changes --json`, and the writes (saves clean,
// fixit links --apply, fixit undo --apply).
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  S.files["state\\fixit.json"] = {
    taken: "2026-12-21T21:10:00", runtime: "1.6.1170.0", skse: "2.2.6",
    items: [
      { kind: "masters", do: "Install Old Lanterns.esm (needed by Lantern Patch.esp), or turn Lantern Patch.esp off.", mod: "Lantern Patch", plugin: "Lantern Patch.esp", needs: "Old Lanterns.esm",
        why: "Lantern Patch.esp names a master your list does not load; the game does not start with it. Turning it off can be undone until you open MO2 again: concord mo2 set --plugin \"Lantern Patch.esp\" --off",
        command: "concord mo2 set --plugin \"Lantern Patch.esp\" --off", crashes: 0 },
      { kind: "skse", do: "Update SKSE to 2.2.7 or newer (you have 2.2.6).", url: "https://www.nexusmods.com/skyrimspecialedition/mods/30379",
        why: "SKSE will not load 1 plugin that needs a newer SKSE: Lanterns.dll.", have: "2.2.6", crashes: 0 },
      { kind: "dll", do: "Install the file of \"Snowy Paths\" made for your game version 1.6.1170.0: SnowyPaths.dll is built only for 1.6.640.",
        url: "https://www.nexusmods.com/skyrimspecialedition/mods/9100", why: "built only for 1.6.640; the game is 1.6.1170.0", mod: "Snowy Paths", file: "SKSE/Plugins/SnowyPaths.dll", have: "1.2", crashes: 0 },
      { kind: "known-fix", do: "Install \"Door Path Null Cell Fix\".", url: "https://www.nexusmods.com/skyrimspecialedition/mods/203747",
        why: "3 crashes at SkyrimSE.exe+01B4D9F. Door Path Null Cell Fix by Concord's author - an NPC's path search through a teleport door whose other side has no loaded cell", crashes: 3 },
      { kind: "save", do: "Make a cleaned copy of the save \"Save 212 - Lydia\" with ReSaver++ (your save stays as it is; you load-test the copy).",
        why: "ReSaver++ read it on 2026-12-21T20:40:00: 312 script instances whose script is gone, 41 unattached. A few of these are often harmless; many slow the game's scripts or come from a removed mod.",
        file: "Save 212 - Lydia.ess", command: "concord saves clean \"Save 212 - Lydia\" --yes", save: "Save 212 - Lydia", crashes: 0 },
      { kind: "links", do: "Fix 2 records with broken links in one new patch plugin (preview first; the original plugins stay as they are).",
        why: "The plugin check found 3 links into records no plugin defines; 3 edits remove or repoint them.", command: "concord fixit links", crashes: 0 },
    ],
    missing: [],
  };
  S.files["state\\linkfix.json"] = {
    taken: "2026-12-21T21:20:00", checked: "2026-12-21T09:12:00", repoint: {}, notes: [],
    records: [
      { form_id: "000D62:Snowy Paths.esp", plugin: "Snowy Paths.esp", mod: "Snowy Paths", type: "LeveledItem", editor_id: "SP_LootSnowberries", winner: "Snowy Paths.esp",
        targets: ["000123:Old Lanterns.esm"], left: [], skip: null,
        ops: [{ path: "Entries[3].Data.Reference", target: "000123:Old Lanterns.esm", verb: "Remove", field_path: "Entries", key: "3", value: null,
          words: "Entries entry 3: remove the whole entry (its Data.Reference names 000123:Old Lanterns.esm, which no plugin defines)" }] },
      { form_id: "000801:Snowy Paths.esp", plugin: "Snowy Paths.esp", mod: "Snowy Paths", type: "Npc", editor_id: "SP_Innkeeper", winner: "Snowy Paths.esp",
        targets: ["00081F:Old Lanterns.esm", "000883:Old Lanterns.esm"], left: [], skip: null,
        ops: [{ path: "DefaultOutfit", target: "00081F:Old Lanterns.esm", verb: "Remove", field_path: "DefaultOutfit", key: null, value: null,
          words: "DefaultOutfit: clear it (it names 00081F:Old Lanterns.esm, which no plugin defines)" },
          { path: "ActorEffect[5]", target: "000883:Old Lanterns.esm", verb: "Remove", field_path: "ActorEffect", key: "5", value: null,
            words: "ActorEffect entry 5: remove it (it names 000883:Old Lanterns.esm, which no plugin defines)" }] },
      { form_id: "0251EA:Snowy Paths.esp", plugin: "Snowy Paths.esp", mod: "Snowy Paths", type: "DialogResponses", editor_id: null, winner: "Snowy Paths.esp",
        targets: ["0251E8:Snowy Paths.esp"], ops: [], skip: "its only broken links are in conditions (see below)",
        left: ["Conditions[0].Data.Reference: a condition names 0251E8:Snowy Paths.esp; removing the condition would change when this applies - point it at a record (repoint) or fix it by hand"] },
    ],
    missing_masters: [{ plugin: "Lantern Patch.esp", mod: "Lantern Patch", masters: ["Old Lanterns.esm"], off: "concord mo2 set --plugin \"Lantern Patch.esp\" --off", get: "install Old Lanterns.esm" }],
  };
  S.linkfixes = [{ id: "20261221-212500-a1b2", when: "2026-12-21T21:25:00", plugin: "Concord Link Fix.esp", mod: "houseCARL - Concord Link Fix", records: 2, edits: 3, outcome: null,
    ledger_id: "c0ffee12ab34", can_undo: true, why: "the patch is as it was written" }];
  S.calls.push({ match: (a) => a[0] === "fixit" && a[1] === "changes", answer: () => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ changes: S.linkfixes }) }) });
  S.calls.push({ match: (a) => a[0] === "fixit" && a[1] === "links" && !a.includes("--apply"), answer: (a, ad) => ({ exit_code: 0, stderr: "",
    stdout: JSON.stringify({ applied: false, plan: ad.files["state\\linkfix.json"] }) }) });
  S.writes.push({ write: true, match: (a) => a[0] === "fixit" && (a[1] === "links" || a[1] === "undo") && a.includes("--apply"),
    // the lines the CLI prints, with the ledger entry the result dialog links (lane w021-winwrite)
    apply: (a) => ({ exit_code: 0, stdout: a[1] === "links"
      ? ["Done (link fix 20261221-213000-c3d4): Concord Link Fix.esp in the new mod folder 'houseCARL - Concord Link Fix', 3 edit(s) in 2 record(s).",
        "  houseCARL's check of the patch: 0 broken link(s) in it", "  ledger entry 5f1c2a9e7b30; undo: concord fixit undo 20261221-213000-c3d4 --apply"]
      : ["Undone 20261221-212500-a1b2: the mod folder is out of MO2's mods."] }) });
  S.writes.push({ write: true, match: (a) => a[0] === "saves" && a[1] === "clean", apply: () => ({ exit_code: 0,
    stdout: ["cleaned copy: Cleaned_Save 212 - Lydia.ess", "  ledger: 3b7e9d1c5a20 (kind save-clean) in ledger\\changes.jsonl"] }) });
  S.scenarios.empty = (S.scenarios.empty || []).concat([(f) => { delete f["state\\fixit.json"]; delete f["state\\linkfix.json"]; }]);
  S.scenarios.nohc = (S.scenarios.nohc || []).concat([(f) => { f["state\\fixit.json"] = { taken: "2026-12-21T21:10:00", runtime: "1.6.1170.0", skse: "2.2.7", items: [], missing: [] }; }]);
  S.mo2changes = [{ id: "20261221-205000", started: "2026-12-21T20:50:00", reason: "Turn the mod \"Snowy Paths\" off (its tick box in MO2's left pane).", holder: "you",
    outcome: "ended", backup_dir: "C:\\Users\\you\\Games\\Frostfall Odyssey\\Concord\\Main playthrough\\backups\\mo2\\20261221-205000", can_undo: true, why: "the lists still hold what it wrote" }];
  S.calls.push({ match: (a) => a[0] === "mo2" && a[1] === "changes", answer: () => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ changes: S.mo2changes }) }) });
  // the mods this page names, in the list switch/sample.js made (its file is what `mo2 list --json` writes)
  const l = S.files["state\\mo2-list.json"];
  for (const [name, on] of [["Snowy Paths", false], ["houseCARL - Skyrim Tools", true], ["Old Lanterns", true], ["Lantern Patch", true]]) l.mods.push({ name, on, under: null, plugins: [] });
  S.calls.push({ match: (a) => a[0] === "mo2" && a[1] === "set" && !a.includes("--apply"), answer: (a) => {
    const kind = a[2].slice(2), name = a[3];
    return { exit_code: 0, stderr: "", stdout: JSON.stringify({ applied: false, plan: { kind, name, action: a[4].slice(2), lines: [`Turn the ${kind} "${name}" off.`], warnings: [], changes: [kind === "mod" ? "modlist.txt" : "plugins.txt"] } }) };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "mo2" && (a[1] === "set" || a[1] === "undo") && a.includes("--apply"),
    apply: (a) => ({ exit_code: 0, stdout: a[1] === "set" ? ["Done (change 20261221-211500):", "  Turn the mod \"Snowy Paths\" off.", "  the lists as they were: backups\\mo2\\20261221-211500; ledger entry 8a2d4c6e0f11"]
      : ["Undone.", "  ledger: 9e1f3a5c7b20 (kind mo2) in ledger\\changes.jsonl"] }) });

  // lane concord_desktop_wave3_ui: `crash loop status --json` (the store decisions\crash-loop.json: TrackedCrashFix in the
  // CLI's snake_case), `crash loop checkin` (a write), and state\health-plan.json (HealthActionPlan, as `health plan --json`
  // prints it). "empty": no tracked fix and no plan yet.
  const hit = (log, at, sig) => ({ log: "C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition\\SKSE\\" + log, at, signature: sig });
  S.crashLoop = {
    store: "C:\\Users\\you\\Games\\Frostfall Odyssey\\Concord\\Main playthrough\\decisions\\crash-loop.json",
    fixes: [
      { id: "cf-20261219-01", signature: "EXCEPTION_ACCESS_VIOLATION@SkyrimSE.exe+01B4D9F", exception: "EXCEPTION_ACCESS_VIOLATION", module: "SkyrimSE.exe", offset: "01B4D9F",
        cause: "an NPC's path search through a door whose other side has no loaded cell", cause_id: "door-path-null-cell", fix: "Installed Door Path Null Cell Fix",
        tracked_at: "2026-12-19T20:10:00", status: "Resolved", checked_at: "2026-12-21T21:00:00", recurrences: [], clean_runs: 3, other_crashes: [],
        summary: "Fix for an NPC's path search — did it come back? No (3 clean runs since fix)" },
      { id: "cf-20261220-01", signature: "EXCEPTION_ACCESS_VIOLATION@SnowyPaths.dll+0003A10", exception: "EXCEPTION_ACCESS_VIOLATION", module: "SnowyPaths.dll", offset: "0003A10",
        cause: "SnowyPaths.dll built for another game version", fix: "Updated Snowy Paths to 1.3", tracked_at: "2026-12-20T18:30:00", status: "Recurred", checked_at: "2026-12-21T21:00:00",
        recurrences: [hit("crash-2026-12-21-20-41-07.log", "2026-12-21T20:41:07", "EXCEPTION_ACCESS_VIOLATION@SnowyPaths.dll+0003A10")], clean_runs: 0,
        other_crashes: [hit("crash-2026-12-21-19-02-55.log", "2026-12-21T19:02:55", "EXCEPTION_STACK_OVERFLOW@SkyrimSE.exe+0C1E2A0")],
        summary: "Fix for SnowyPaths.dll — did it come back? Yes — recurred 1x" },
      { id: "cf-20261221-01", signature: "EXCEPTION_ACCESS_VIOLATION@LanternsOfSkyrim.dll+0012F00", exception: "EXCEPTION_ACCESS_VIOLATION", module: "LanternsOfSkyrim.dll", offset: "0012F00",
        address_id: "11045", cause: "a lantern light placed on a deleted reference", fix: "Turned Lantern Patch.esp off", tracked_at: "2026-12-21T21:30:00", status: "PendingVerification",
        recurrences: [], clean_runs: 1, other_crashes: [], summary: "Fix for a lantern light — did it come back? Not known yet (1 of 2 clean runs since fix)" },
      { id: "cf-20261218-01", signature: "EXCEPTION_ACCESS_VIOLATION@SkyrimSE.exe+01B4D9F", exception: "EXCEPTION_ACCESS_VIOLATION", module: "SkyrimSE.exe", offset: "01B4D9F",
        cause: "an NPC's path search through a door whose other side has no loaded cell", fix: "Moved Riverwood Expanded below Snowy Paths", tracked_at: "2026-12-18T12:00:00",
        status: "Superseded", superseded_by: "cf-20261219-01", recurrences: [], clean_runs: 0, other_crashes: [], summary: "replaced" },
    ],
    check_ins: [{ at: "2026-12-21T22:40:00", note: "an hour in Whiterun" }],
  };
  S.calls.push({ match: (a) => a[0] === "crash" && a[1] === "loop" && a[2] === "status", answer: (a, ad) => ad.scenario === "empty"
    ? { exit_code: 0, stderr: "", stdout: JSON.stringify({ store: S.crashLoop.store, fixes: [], check_ins: [] }) }
    : { exit_code: 0, stderr: "", stdout: JSON.stringify(S.crashLoop, null, 2) } });
  S.writes.push({ write: true, match: (a) => a[0] === "crash" && a[1] === "loop" && a[2] === "track",
    apply: (a) => ({ exit_code: 0, stdout: ["tracked cf-20261222-01: fix: " + a[a.indexOf("--fix") + 1]] }) });
  S.writes.push({ write: true, match: (a) => a[0] === "crash" && a[1] === "loop" && a[2] === "checkin",
    apply: () => ({ exit_code: 0, stdout: ["clean run recorded at 2026-12-22 09:10:00: it counts for every fix tracked before it"] }) });
  S.writes.push({ match: (a) => a[0] === "crash" && a[1] === "loop" && a[2] === "verify", apply: () => ({ exit_code: 0, stdout: [JSON.stringify({ fixes: S.crashLoop.fixes })] }) });
  S.files["state\\health-plan.json"] = {
    taken: "2026-12-22T08:50:00", summary: "1 critical, 2 warnings, 1 advisory: 3 Concord can preview now, 1 needs a download.",
    critical: 1, warnings: 2, advisory: 1, info: 1, can_preview: 3, external: 1,
    actions: [
      { id: "logs-keep", severity: "Advisory", title: "Keep a copy of the game's logs before they roll over", why: "the logging check found 4 logs that the next start overwrites",
        source: "logs", tier: "SafeCopy", auto_run: true, command: "concord logs keep", runs: [["logs", "keep"]], undo: "delete the copies under Concord's logs folder", steps: [], stale: false },
      { id: "fixit-links", severity: "Warning", title: "Fix 3 broken links in one new patch plugin", why: "the plugin check found 3 links into records no plugin defines",
        source: "plugin-check", tier: "PreviewRequired", auto_run: false, command: "concord fixit links", runs: [["fixit", "links"]], apply_command: "concord fixit links --apply",
        undo: "concord fixit undo ID --apply moves the patch folder out again", steps: ["Look at the preview", "Apply it with MO2 and the game closed"], stale: false },
      { id: "dll-snowy-paths", severity: "Critical", title: "Install the file of Snowy Paths made for your game version", why: "SKSE will not load SnowyPaths.dll: built only for 1.6.640",
        source: "skse-dlls", tier: "ExternalTool", auto_run: false, runs: [], undo: "reinstall the older file", url: "https://www.nexusmods.com/skyrimspecialedition/mods/9100",
        steps: ["Open its page", "Download the file for 1.6.1170", "Install it with MO2"], stale: false },
      { id: "darkface-plan", severity: "Warning", title: "Preview the face fix for 3 NPCs with dark faces", why: "head mesh and skin tint come from two mods",
        source: "plugin-check", tier: "PreviewRequired", auto_run: false, command: "concord darkface plan", runs: [["darkface", "plan"]], apply_command: "concord darkface apply",
        undo: "concord darkface undo", steps: [], stale: true, checked: "2026-12-10T09:00:00" },
      { id: "esl-room", severity: "Info", title: "Plugin slots: 13 full slots free", why: "241 of 254 full plugins", source: "eslifier", tier: "ReadOnly", auto_run: true,
        command: "concord eslifier slots", runs: [["eslifier", "slots"]], undo: "", steps: [], stale: false },
    ],
    sources: [
      { name: "skse-dlls", state: "fresh", file: "state\\skse-dlls.json", checked: "2026-12-21T21:00:00", command: "concord dlls", say: "the SKSE plugin check" },
      { name: "saves", state: "never", file: "state\\saves\\list.json", command: "concord saves", say: "the save check has not run" },
    ],
  };
  S.scenarios.empty = (S.scenarios.empty || []).concat([(f) => { delete f["state\\health-plan.json"]; }]);
})(window.Concord);
