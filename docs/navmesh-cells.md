# Navmesh cell stamps (`concord navmesh cells`, `concord navmesh status`)

For the navmesh generator's plan-first pipeline (PLAN_FIRST_DESIGN.md §4): Concord reads the list once, and again only
where something changed, and hands the generator one **stamp per cell**. A cell whose stamp is the same as at the last
bake needs no new plan and no new bake. The same stamps tell Concord when an installed navmesh patch is out of date.

Both commands only read the list. They write `state\navmesh-cells.json`, `state\navmesh\patch-status.json` and the
cache `cache\navcells\`, all inside the workspace.

## `state\navmesh-cells.json` (format `concord-navmesh-cells/1`)

```json
{
  "format": "concord-navmesh-cells/1",
  "taken": "2026-12-22T16:28:49",
  "profile": "My List",
  "plugins_read": 1, "plugins_reused": 3767,
  "models": 23974, "missing_models": 27, "unplaced": 0, "took_ms": 2316,
  "excluded": [{ "plugin": "Generated Navmesh.esp", "sidecar": "C:\\...\\Generated Navmesh.navstamp.json" }],
  "load_order": ["Skyrim.esm", "Update.esm", "..."],
  "archives": ["Skyrim - Meshes0.bsa", "..."],
  "inputs": { "Skyrim.esm": "1c9e0a3d5b7f2e41", "Skyrim - Meshes0.bsa": "77d1e0f2a9c3b5e8" },
  "previous": "2026-12-22T16:28:33",
  "changed": ["x:00003c:skyrim.esm:4,-3"],
  "errors": [],
  "cells": [
    { "key": "i:01605e:skyrim.esm", "interior": true, "cell": "WhiterunBanneredMare",
      "stamp": "e63875fed34a677a", "refs": 2253, "navm": 1,
      "plugins": { "Skyrim.esm": "…", "3DNPC.esp": "…" },
      "files": { "Skyrim - Meshes0.bsa": "…", "loose:Some Mod": "…" } },
    { "key": "x:00003c:skyrim.esm:4,-3", "world": "Tamriel", "x": 4, "y": -3, "cell": "WhiterunExterior01",
      "stamp": "8e41fcda8bf28a85", "refs": 541, "navm": 6, "land": true,
      "plugins": { "…": "…" }, "files": { "…": "…" } }
  ]
}
```

- **key**: `x:<world FormID, 6 hex digits>:<world's plugin, lower case>:<x>,<y>` for an exterior cell,
  `i:<cell FormID>:<cell's plugin>` for an interior. FormIDs are given by their owning plugin's name, never by load-order
  index, so a key stays the same when the load order moves.
- **stamp**: 16 hex digits. It changes when, and only when, something below changes. It is computed from the content
  alone: an override that changes no listed field (ownership, a name, a LOD flag) leaves it unchanged, even though the
  winning plugin changes.
- **plugins**: one hash per plugin that wins a record counted in the cell (the cell, its land, a navmesh, a placed
  reference, or a base record placed there). **files**: one hash per source of a model placed there: an archive by file
  name, or `loose:<MO2 mod>`. These list "who contributed", and `status` uses them to name who changed a cell.
- **refs / navm / land**: placed references (not deleted), live navmeshes, whether the cell has land.
- **inputs**: each plugin's and loaded archive's fingerprint (size + time). Copy it into the sidecar (below), so `status`
  can tell a mod that changed its file from a plugin whose record a later mod took over.
- **changed**: the keys whose stamp differs from the previous `navmesh-cells.json`, including cells that are new or gone.
  It is absent on the first run.
- **excluded**: navmesh patches left out of the stamps (see the sidecar). `--exclude A.esp;B.esp` leaves out more.

### What a stamp covers

For each cell, the winning version of each record (load order, last one wins):

| Record | Fields hashed |
|---|---|
| CELL | header flags; `DATA` (flags), `XCLC` (grid only), `XCLW` (water height), `XCWT` (water) |
| LAND | header flags; `VHGT` (heights), `DATA` |
| NAVM | the whole record as stored (with its header flags) |
| REFR, ACHR | header flags except "is full LOD" (0x10000); `NAME` (base), `DATA` (position, rotation), `XSCL`, `XESP` (enable parent), `XTEL` (door teleport), `XPRM` (primitive), `XMBO` (bound half-extents) |
| base of a placed REFR (STAT, SCOL, MSTT, FURN, DOOR, ACTI, TACT, CONT, TREE, FLOR, LIGH, MISC, WEAP, AMMO, BOOK, ALCH, INGR, KEYM, SLGM, APPA, ARMO) | header flags except "has distant LOD" (0x8000); `OBND`; the model path (`MODL`, `MOD2` for ARMO); for SCOL its `ONAM` / `DATA` parts |
| model file | the winning file in the virtual Data folder. Loose: path, size and time (Concord's fingerprint for a non-key file). In an archive: path, archive name, archive size and time, so repacking an archive marks every cell that uses a model from it |

The compressed flag never counts. A record that is deleted counts as deleted. An exterior REFR / ACHR belongs to the
cell its position is in (persistent references sit in the world's persistent cell in the file). A deleted override with
no position stays in the cell of the last version that had one. A NAVM and a LAND belong to the cell group they are in.

Left out on purpose: the worldspace record, neighbouring cells (the generator combines a cell's stamp with its
neighbours' if it needs to), textures, and anything an NPC_ base holds.

## Incremental reading

`cache\navcells\<plugin>.ncd` holds what one plugin contributes, keyed by the plugin file's path, size and time (the
same fingerprint as `cache\hashes.json` and `cache\bsa-index.bin`). A run reads a plugin again only when that changed.
`--force` reads every plugin again. The cache keeps only the current list's plugins, and a damaged file is read again.

Measured on a real list (3,768 plugins, 516 archives, 4,225 mods; read only, scratch workspace):

| Run | Plugins read | Stamp work | Whole command |
|---|---|---|---|
| first (empty cache) or `--force` | 3,768 | 8.6-12.3 s (reading 6.9-10.9) | 18.3 s |
| nothing changed | 0 | 2.3-2.4 s (cache 0.6-0.8, merge 0.7-0.9, models 0.8-0.9) | 9.4-11.8 s |

About 8.5 s of the whole command is opening the profile and listing the virtual Data folder, which every load-order
command does. The file is 23.5 MB for 78,308 cells. The cache is 111 MB.

## The sidecar of a generated patch (`concord-navstamp/1`)

After a bake, the generator writes `<plugin stem>.navstamp.json` **next to the patch plugin**, in the same mod folder
(`Generated Navmesh.esp` → `Generated Navmesh.navstamp.json`):

```json
{
  "format": "concord-navstamp/1",
  "plugin": "Generated Navmesh.esp",
  "baked": "2026-12-22T17:00:00",
  "inputs": { "Skyrim.esm": "…", "…": "…" },
  "cells": {
    "x:00003c:skyrim.esm:4,-3": { "world": "Tamriel", "x": 4, "y": -3, "stamp": "8e41fcda8bf28a85",
      "plugins": { "…": "…" }, "files": { "…": "…" } }
  }
}
```

- **cells**: for each cell the patch was baked from, its entry from `navmesh-cells.json`, copied as it was when the bake
  read it, without `key` (the key is the property name). Only `stamp` is required. `plugins` and `files` let `status`
  name the mods.
- **inputs**: `navmesh-cells.json`'s `inputs`, copied as it was. This is optional; with it, `status` names only the mods
  whose file changed.

A plugin with a sidecar is **left out of the stamps**: its own navmeshes are the bake's output, not an input. So
read the stamps with the patch disabled or with its sidecar in place, and they come out the same.

## `concord navmesh status`

For each active plugin with a sidecar, it compares the sidecar's stamps with today's and writes
`state\navmesh\patch-status.json` (`concord-navmesh-patch-status/1`):

- **changed**: cells whose stamp differs. **gone**: cells the list no longer has. **out_of_date** = changed + gone.
- **by**: the MO2 mods that changed those cells, most cells first. Who counts as a cause, most certain first: a plugin or
  model source that was added or dropped since the bake; then one whose file fingerprint changed (only when the sidecar
  has `inputs`); else every part that differs.
- **rows**: the first 500 cells, each with its state and mods.

Exit code 1 when a patch is out of date. The health plan (`concord health plan`) turns the note into the fix
`navmesh-patch-stale`: "Your navmesh patch is out of date for N cells (mod X changed 12, ...)". The window's Maintenance
page shows it under "Navmesh patch".

MCP: `concord_scan action="navmesh cells"` (with `force=`) and `action="navmesh status"`.
