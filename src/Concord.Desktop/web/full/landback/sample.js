// Sample data for the fake adapter (made-up mods), from disk only. Shape: what `land look` keeps in state\land-back.json
// (LandBackModel.cs) and what `land status` answers. The writes play the command on the same data.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const FILE = "state\\land-back.json", ON = "state\\land-back-patch.json", MOD = "Concord - Lost Land Patch";
  const ROADS = "Northern Roads Overhaul", TOWN = "Riverwood Expanded", GRASS = "Greener Fields", OLD = "Old Patch";
  const part = (name, lost, taken_by, now, on_purpose, say) => ({ part: name, lost, taken_by, now, on_purpose, say });
  const option = (id, mod, say, fits) => ({ id, mods: mod ? [mod] : [], say, fits: fits || "yes" });
  const cell = (id, name, x, y, state, say, more) => Object.assign({ id: id + ":Skyrim.esm", name, world: "Skyrim", x, y, state, say, parts: [], options: [], changed: false, print: "p" + id }, more);
  const old = (mod) => [part("ground shape", [mod], OLD, "the game", false, `The ground shape of ${mod} is lost (412 of 1,089 points, up to 1.4 m). ${OLD} loads later with an older copy and changed nothing there itself.`)];
  const clash = (fits) => ({ why: `${GRASS} and ${ROADS} each changed the textures here on purpose, and only one can be used.`,
    parts: [part("ground textures", [ROADS], GRASS, GRASS, true, `The ground textures of ${ROADS} are lost. ${GRASS} loads later and changed them on purpose.`)],
    options: [option("NorthernRoads.esp", ROADS, `Use the textures of ${ROADS}, the rest stays as it is.`, fits), option("keep", null, `Leave the ground as it is now: the textures of ${GRASS}.`)] });
  const LOOK = { when: "2026-12-22T17:40:00", say: "", looked: 11186, back: 0, ask: 0, kept: 0, left: 0, built_on: 3,
    mods: [{ mod: ROADS, lost: 4, back: 1, ask: 3, left: 0, takes: 0 }, { mod: TOWN, lost: 2, back: 1, ask: 0, left: 1, takes: 0 }, { mod: GRASS, lost: 0, back: 0, ask: 0, left: 0, takes: 3 }, { mod: OLD, lost: 0, back: 0, ask: 0, left: 0, takes: 3 }],
    cells: [cell("009732", "Riverwood", 5, -3, "back", `Comes back: the shape of ${TOWN}, the rest stays as it is.`, { parts: old(TOWN) }),
      cell("009733", "cell 4, -3", 4, -3, "back", `Comes back: the shape of ${ROADS}, the rest stays as it is.`, { parts: old(ROADS) }),
      cell("009751", "cell 7, -2", 7, -2, "ask", "Needs your choice.", clash()), cell("009752", "cell 8, -2", 8, -2, "ask", "Needs your choice.", clash("together")),
      cell("009753", "Farm <small>", 9, -2, "ask", "Needs your choice.", clash("no")),
      cell("009760", "cell 5, -4", 5, -4, "left", "Cannot be put back now.", { why: "It would not meet the ground of the next cell: a step of 2.3 m on the north side, at 5, -3.", parts: old(TOWN) })],
    not_checked: ["Broken Bridge.esp: Its file is not there: the mod is off or was removed."],
    patch: { plugin: MOD + ".esp", mod_name: MOD, records: 0, edits: 0, masters: ["Skyrim.esm"], notes: [
      "Put the patch before Synthesis.esp in MO2, then run Synthesis again.", "Turn the patch on in MO2 and keep it after all your other mods' plugins.",
      "The patch holds a copy of the ground. When you update or remove one of the mods it comes from, look for lost land again and make the patch again.",
      "The ground changes its shape. If you use distant land made by xLODGen or DynDOLOD, make it again, or the far view shows the old hills.", "copied as they are (layout not checked): LAND MPCD"] } };
  const parse = (v) => typeof v === "string" ? JSON.parse(v) : v;
  // the counts and the patch, as a new look makes them from the answers
  function count(d) {
    for (const c of d.cells) if (c.pick != null) c.state = c.pick === "keep" ? "kept" : "back"; else if (c.options.length) c.state = "ask";
    [d.back, d.ask, d.kept, d.left] = ["back", "ask", "kept", "left"].map((s) => d.cells.filter((c) => c.state === s).length);
    d.patch.records = d.patch.edits = d.back;
    delete d.patch.refusal;
    d.say = `A mod's ground is lost in ${d.cells.length} cells. ${d.back} come back with the patch, ${d.ask} need your choice, ${d.kept} stay as you chose, ${d.left} are left out.`;
    return d;
  }
  S.files[FILE] = count(LOOK);
  // `nohc`: the patch is in place, off; `empty`: never looked
  S.scenarios["land-copy"] = [(f) => { S.scenarios.nohc.forEach((s) => s(f)); f[FILE].patch.notes.push("Look for lost land again after you change or undo Concord - Record Choices Patch.esp. This patch holds a copy of its cells."); }];
  S.scenarios.nohc = (S.scenarios.nohc || []).concat((f) => { f[ON] = { id: "land-20261222-174500", when: "2026-12-22T17:45:00", plugin: MOD + ".esp", mod: MOD, on: false, missing: [], records: 2 }; Object.assign(f[FILE], { replaces: f[ON].id, done: true }); });
  S.scenarios.empty = (S.scenarios.empty || []).concat((f) => { delete f[FILE]; });

  const opt = (a, o) => { const i = a.indexOf(o); return i < 0 ? null : a[i + 1]; };
  S.calls.push({ match: (a) => a[0] === "land" && a[1] === "status", answer: (a, f) => f.scenario === "old" ? { exit_code: 1, stdout: "", stderr: "error: unknown command 'land'" }
    : { exit_code: 0, stderr: "", stdout: JSON.stringify({ running: f.scenario === "land-running" ? ["Mod Organizer 2"] : [], patch: parse(f.files[ON] || "null") }) } });
  S.writes.push(
    { match: (a) => a[0] === "land" && a[1] === "look" && !a.includes("--yes"), write: false, apply: (a, f) => {
      const d = count(parse(JSON.stringify(f.files[FILE] || S.files[FILE]))), on = parse(f.files[ON] || "null");
      d.done = !!on && on.records === d.back;
      if (on) d.replaces = on.id; else delete d.replaces;
      f.files[FILE] = d;
      return { exit_code: 0, stdout: [d.say] };
    } },
    { match: (a) => a[0] === "land" && a[1] === "pick", write: true, apply: (a, f) => {
      const d = parse(f.files[FILE]), mod = opt(a, "--mod"), ids = String(opt(a, "--cell") || "").split(";").filter(Boolean);
      const done = d.cells.filter((c) => c.options.length && (!ids.length || ids.includes(c.id)));
      if (!done.length) return { exit_code: 1, stdout: ["error: no cell to choose for"] };
      for (const c of done) {
        const o = c.options.find((x) => x.id === mod || x.mods.includes(mod));
        if (a.includes("--clear")) { if (c.pick != null) c.state = "ask"; delete c.pick; } else c.pick = a.includes("--keep") || !o ? "keep" : o.id;
      }
      d.patch.refusal = "your choices changed; look for lost land again to see the new patch";
      f.files[FILE] = d;
      return { exit_code: 0, stdout: [JSON.stringify({ answered: done.length, cells: done.map((c) => ({ id: c.id, pick: c.pick })) })] };
    } },
    { match: (a) => a[0] === "land" && a[1] === "look" && a.includes("--yes"), write: true, apply: (a, f) => {
      if (f.scenario === "land-moved") return { exit_code: 1, stdout: ["error: nothing written: your list or your answers changed since the preview. Look at the new preview and try again"] };
      const d = parse(f.files[FILE]), s = { id: "land-20261222-180000", when: "2026-12-22T18:00:00", plugin: MOD + ".esp", mod: MOD, on: false, records: d.back };
      f.files[ON] = s;
      f.files[FILE] = Object.assign(d, { done: true, replaces: s.id });
      return { exit_code: 0, stdout: [JSON.stringify({ applied: true, id: s.id, notes: d.patch.notes, session: { id: s.id, plugin: s.plugin, records: s.records, edits: s.records,
        mod_dir: "C:\\Users\\you\\Games\\Frostfall Odyssey\\mods\\" + MOD, ledger_id: "5e4d3c2b1a09", read_back: ["as written"] } })] };
    } });
  // before the xEdit Checks' own answers to `xfix undo`
  const ours = (a) => a[0] === "xfix" && a[1] === "undo" && /^land-/.test(a[2]);
  S.calls.unshift({ match: ours, answer: (a) => ({ exit_code: 0, stderr: "", stdout: `Preview: nothing has changed yet. Undo ${a[2]}: move its folder out of MO2's mods into Concord's backups (nothing is deleted).` }) });
  S.writes.unshift({ write: true, match: ours, apply: (a, f) => {
    delete f.files[ON];
    return { exit_code: 0, stdout: [`Undone ${a[2]}: the mod folder is out of MO2's mods, kept in Concord's backups.`, "  ledger entry 0d9c8b7a6f53"] };
  } });
})(window.Concord);
