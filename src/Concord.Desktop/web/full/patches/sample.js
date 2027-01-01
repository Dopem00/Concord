// My Concord patches: made-up answers for the page seen from disk and for the page tests.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const p = (o) => Object.assign({ enabled: true, action: "none", blocked: null, ask: [], items: [], notes: [] }, o);
  S.files["state\\patch-refresh.json"] = {
    taken: "2026-12-24T10:15:00", profile: "Main playthrough", not_checked: ["Concord - Hotkeys"], notes: [], rebuild: 1, remove: 1, waiting: 3,
    patches: [
      p({ id: "20261221-101500-a1b2", kind: "xfix", mod: "Concord - NPC Gear Duplicates Patch", state: "right", why: "a new one would be the same file" }),
      p({ id: "20261221-102000-b2c3", kind: "xfix", mod: "Concord - Clean Invalid Keywords Patch", state: "source changed", action: "rebuild",
        why: "something it depends on has changed since it was written: a mod, the mod order, another Concord patch or Concord itself", items: ["Snowy Paths.esp: Guard (NPC_), 1 empty keyword out"] }),
      p({ id: "Old Stone Bridges.esp", kind: "itm", mod: "Concord - Cleaned Old Stone Bridges", state: "no longer needed", action: "remove", why: "the plugin has nothing left to clean" }),
      p({ id: "20261221-103000-c3d4", kind: "clash", mod: "Concord - Record Choices Patch", state: "ask again", why: "1 of your \"Put mine back\" answers was given for other values than the mods have now",
        blocked: "answer them again under \"Put mine back\"; that writes the patch anew", ask: ["Snowy Paths, WTHR 0010A7:Skyrim.esm: the value changed"] }),
      p({ id: "20261221-104000-d4e5", kind: "link", mod: "houseCARL - Concord Link Fix", state: "changed by you", why: "Concord Link Fix.esp is not the file Concord wrote. You or another tool changed it, so Concord leaves it alone",
        blocked: "to keep your changes, do nothing. If you want Concord's own patch again, remove this mod in MO2 and make the patch once more on the page where you made it" }),
      p({ id: "20261221-105000-e5f6", kind: "xfix", mod: "Concord - Z Range Patch", state: "loads too early", why: "Old Stone Bridges.esp loads after it and changes the same records",
        blocked: "move it below Old Stone Bridges.esp in MO2" }),
      p({ id: "Concord - FaceGen Fixes", kind: "face", mod: "Concord - FaceGen Fixes", state: "right", why: "the copied files are still those of the mods they came from" }),
      p({ id: "Concord - Recipes", kind: "recipe", mod: "Concord - Recipes", state: "right", why: "a new one would be the same file" }),
      p({ id: "20261221-110000-f6a7", kind: "update", mod: "Concord - Plugin update Snowy Paths.esp", state: "right", why: "a new one would be the same file" })]
  };
  S.patchRefreshes = [{ id: "20261222-200000-f6a7", when: "2026-12-22T20:00:00", outcome: null, mods: ["Concord - NPC Gear Duplicates Patch", "Concord - Z Range Patch"], can_undo: true, why: "the patches are as they were written" }];
  S.calls.push({ match: (a) => a[0] === "patches" && a[1] === "changes", answer: () => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ changes: S.patchRefreshes }) }) });
  S.writes.push({ write: true, match: (a) => a[0] === "patches" && (a[1] === "refresh" || a[1] === "undo") && a.includes("--apply"), apply: (a) => ({ exit_code: 0,
    stdout: a[1] === "refresh" ? ["Done (refresh 20261224-101600-a7b8): 1 patch(es) written again, 1 taken out.", "  Concord - Clean Invalid Keywords Patch: written again",
      "  Concord - Cleaned Old Stone Bridges: taken out, it was not needed any more"] : ["Done: refresh 20261222-200000-f6a7 is undone, the 2 patch(es) from before are back."] }) });
  S.scenarios.empty = (S.scenarios.empty || []).concat([(f) => { delete f["state\\patch-refresh.json"]; }]);
})(window.Concord);
