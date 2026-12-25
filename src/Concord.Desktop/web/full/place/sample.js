// Sample data for the fake adapter (made-up mods), from disk only. Shape: what `place ... --json` prints and keeps in
// state\place.json (PlaceModel.cs).
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const row = (plugin, mod, result, say, items) => ({ plugin, mod, result, say, items: items || [], item_count: (items || []).length });
  const RIVERWOOD = { asked: "Riverwood", say: "6 plugins change this place. 3 lose some or all of it to a plugin loaded later.", matches: [], match_count: 0,
    place: { name: "Riverwood", editor_id: "Riverwood", id: "009732:Skyrim.esm", world: "Skyrim", world_id: "00003C:Skyrim.esm", x: 4, y: -12, location: "Riverwood" },
    kinds: [
      { kind: "land", title: "Land", say: "Northern Roads Overhaul shapes the ground here. Riverwood Expanded had another shape; it is lost.", rows: [
        row("RiverwoodExpanded.esp", "Riverwood Expanded", "lost", "Ground shape: lost, Northern Roads Overhaul is used.", [{ name: "ground shape", what: "changed", used: false, by: "NorthernRoads.esp" }]),
        row("NorthernRoads.esp", "Northern Roads Overhaul", "used", "Its ground is in the game.", [{ name: "ground shape", what: "changed", used: true }]),
        row("HearthLighting.esp", "Better Hearth Lighting", "same", "Holds a copy; changes nothing here.")] },
      { kind: "objects", title: "Objects", say: "3 plugins change objects here. 1 change is lost.", rows: [
        row("NorthernRoads.esp", "Northern Roads Overhaul", "used", "In the game: 1 deleted, 1 added.", [{ name: "TreePineForest04", id: "0B2F11:Skyrim.esm", what: "deleted", used: true }, { name: "RoadSign01", id: "000812:NorthernRoads.esp", what: "added", used: true }]),
        Object.assign(row("RiverwoodExpanded.esp", "Riverwood Expanded", "partly", "In the game: 41 added. Lost: 1 moved; Northern Roads Overhaul is used.", [{ name: "TreePineForest04", id: "0B2F11:Skyrim.esm", what: "moved", used: false, by: "NorthernRoads.esp" },
          { name: "House <small>", id: "000901:RiverwoodExpanded.esp", what: "added", used: true }]), { item_count: 42 }),
        row("OldPatch.esp", "Riverwood Expanded - Old Patch", "hides", "Loads last with older data for 1 object another mod changed.")] },
      { kind: "navmesh", title: "Navmesh", say: "No mod changes the navmesh here.", rows: [] },
      { kind: "light", title: "Light and weather", say: "1 plugin changes the light, the weather or the cell's settings here. Nothing is lost.", rows: [
        row("HearthLighting.esp", "Better Hearth Lighting", "used", "1 change is in the game.", [{ name: "LanternWarm01", id: "000A10:HearthLighting.esp", what: "added", used: true }])] }],
    tears: [{ side: "east", x: 5, y: -12, points: 9, units: 184, in_game: false, here: "NorthernRoads.esp", there: "RiverwoodExpanded.esp",
      say: "The east edge does not meet the next cell (5, -12): up to 2.6 m apart at 9 of 33 points. The ground here is from Northern Roads Overhaul, there from Riverwood Expanded." }],
    swaps: [{ plugin: "RiverwoodExpanded.esp", mod: "Riverwood Expanded", fits: true, new_tears: 0, say: "The shape of Riverwood Expanded would meet all four next cells. Textures, navmesh and the objects on the ground were not compared for this." }],
    notes: [], not_checked: ["Broken Bridge.esp: Its file is not there: the mod is off or was removed."], made: "2026-12-20T09:21:00", seconds: 1.4, read_again: 0 };
  const list = (asked, from, say, matches) => Object.assign({ asked, say, matches, match_count: matches.length, kinds: [], tears: [], swaps: [], notes: [], not_checked: [], made: "2026-12-20T09:21:00", seconds: 0.4, read_again: 0 }, from ? { from } : {});
  const WHITERUN = [{ name: "Whiterun", kind: "location", where: "Skyrim 4, -2", ask: "018A56:Skyrim.esm" }, { name: "Whiterun Stables", kind: "cell", where: "Skyrim 8, -5", ask: "009655:Skyrim.esm" }];
  const ANSWERS = {
    riverwood: RIVERWOOD, "4,-12": RIVERWOOD, whiterun: list("Whiterun", null, "2 places match. Pick one.", WHITERUN),
    "--crash": Object.assign({}, RIVERWOOD, { from: "crash-2026-12-19-22-10-04.log" }),
    "--save": list("Whiterun", "Save 12.ess", "The save says Whiterun. It does not say which cell: pick one.", WHITERUN)
  };

  // when each mod came: at fixed days, so the preview says the same every time
  const DATES = {
    "NorthernRoads.esp": [{ what: "updated", when: "2026-12-19T21:14:00", from: "1.2", to: "1.3" }, { what: "installed", when: "2026-11-02T18:40:00" }],
    "RiverwoodExpanded.esp": [{ what: "moved", when: "2026-12-19T16:02:00", beside: "above NorthernRoads.esp" }, { what: "installed", when: "2026-12-01T20:11:00" }],
    "HearthLighting.esp": [{ what: "on", when: "2026-12-20T09:21:00", after: "2026-12-18T19:00:00" }]
  };
  for (const r of RIVERWOOD.kinds.flatMap((k) => k.rows)) if (DATES[r.plugin]) r.dates = DATES[r.plugin]; else Object.assign(r, { dates: [], no_date: "its folder is not among your mods any more" });
  Object.assign(RIVERWOOD, { last_played: { when: "2026-12-19T22:10:00", what: "your newest save" }, lists_from: "2026-12-01T19:00:00", gone: [], date_notes: [] });

  S.files["state\\place.json"] = RIVERWOOD;
  S.calls.push({ match: (a, f) => a[0] === "place" && f.scenario === "old", answer: () => ({ exit_code: 1, stdout: "", stderr: "error: unknown command 'place'" }) });
  S.calls.push({ match: (a) => a[0] === "place" && a[a.length - 1] === "--json",
    answer: (a, f) => { const d = ANSWERS[a[1].toLowerCase()] || list(a[1], null, `No place is called ${a[1]}.`, []); f.files["state\\place.json"] = d; return { exit_code: 0, stdout: JSON.stringify(d), stderr: "" }; } });
  ["old", "empty"].forEach((s) => { S.scenarios[s] = (S.scenarios[s] || []).concat((files) => { delete files["state\\place.json"]; }); });
})(window.Concord);
