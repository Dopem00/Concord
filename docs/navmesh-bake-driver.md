# Driving a navmesh bake from Concord (design note, no bake code yet)

Status: design only. What exists today is the read side: `concord navmesh check | show | list | why | diff | plan nvpp`
(the navmesh doctor) and `concord navmesh preflight CELLS` (the bake pre-flight). This note says how a later
`concord navmesh bake` drives a navmesh generator (a fork of Navmesh Generator 0.5.0 that adds the job-file contract
below) without Concord ever generating geometry itself.

## 1. The rule: Concord reads, plans, checks; the generator bakes; the user installs

- Concord never writes NAVM geometry. It hands the generator a job, watches it, checks the result with the doctor,
  and says what is done and what is not.
- Nothing lands in the load order without the user's yes. The baked plugin is staged in Concord's workspace
  (`staging\navmesh\<run>\`), and the user installs it like any mod (or through houseCARL / the MO2 window, where the
  same confirm-and-token rules apply as for every write).
- The bake never runs while the game runs. The driver stops the generator when `SkyrimSE.exe` (or VR) starts and resumes
  from the generator's own checkpoints when it exits. It stops the process rather than suspending it, so no memory is
  held while the user plays.

## 2. The flow

```
navmesh check            -> the score and the worst places (report.json): which cells are worth a bake
navmesh preflight CELLS  -> cells that would fail, and why (preflight.json); fixable inputs listed
navmesh bake CELLS --mode fast|balanced|background [--dial 0..3]
    1. pre-flight again on the current list (a list changed since the last pre-flight = new plan)
    2. job.json for the generator: the cells to bake, the cells kept (left out, with reason), input fixes
    3. run the generator (one process, its own tiles, stop/resume), progress read from its result stream
    4. doctor on (load order + staged plugin): the definition of done (section 4), per tile
    5. a second pass for cells that failed or are "not done": fix the cause, re-bake against baked neighbours
    6. report: done / not done per cell, what the plugin changes, how to install it, how to remove it
```

Each step is resumable from the workspace: a run folder holds job.json, the generator's result.json, the doctor's
findings for the staged plugin and the driver's own `run.json` (step reached, cells done).

## 3. The contract with the generator (fork plan step G16)

- In: `job.json`: game, instance + profile (or the data folder list in load order), world, `cells[]` (FormID + grid),
  `keep[]` (cells left on their current navmesh, stitched to), voxel height, memory budget, worker count, priority,
  checkpoint folder, the output plugin name and its ESL flag, NVPP policy (`omit | empty | file`), secondary-mesh policy
  (`sink | empty`), and a per-cell input fingerprint (records + collision meshes) from Concord's record index.
- Out: `result.json` with exit code, per cell `status` (`ok | skipped_* | failed`) + reason + the generator's evidence,
  the doors it re-pointed, the plugin's path and hash; a progress line stream (JSON Lines) the driver forwards to the
  window's Running page as `progress-jsonl` (the same protocol `concord` already speaks to Concord Desktop).
- Exit codes: 0 done, 2 done with skipped cells, 3 stopped on request (resume possible), anything else failed.
- Stop: a stop file in the checkpoint folder (the same cancel-file convention Concord uses), so a stop is clean and
  every finished tile stays on disk.

## 4. The definition of done (what "baked" means)

A tile, a batch and a whole run are DONE only when the doctor, run on the load order plus the staged plugin, shows:

- every navmesh linked to its neighbours both ways (no C.one_way, C.no_shared_edge or D.seam across a baked border);
- no new island (K) and no new doubled ground (H) in or beside the baked cells;
- every door reachable from both sides (no F.* finding on a door that touches a baked cell);
- every goal reachable (map markers, load doors, a goals file);
- no baked cell left on a navmesh with a known fault.

Until then the run says "not done" with the list of what is missing. Keeping the current navmesh for a cell that
cannot bake is a step on the way, never a finished state.

## 5. What the pre-flight already decides, and what the driver adds

| pre-flight reason | today | the driver (with the fork) |
|---|---|---|
| traversal (enable/disable portal) | kept | bake both enable states, keep the parent-marker link |
| door_cell_not_baked | kept | add the door's cell to the batch |
| door_arrival_outside / door_disabled | kept | a door pad or a re-pointed XNDP to the nearest generated triangle |
| neighbour_bad_mesh | kept | the fork's adjacency repair on the authored neighbour (exported in the patch) |
| neighbour_double_border | kept | de-duplicate portals per border edge in the stitcher |
| vertical_span | kept | the fork's vertical crop / height split, or a higher voxel height for that cell |
| extract_fail | kept | a loadable copy of the model in the bake's own data overlay |
| known_fail | kept | re-run once with the cause logged; then kept and reported |

The driver applies the fixes it can before the bake, so a run never dies half-way on a cell it could have predicted.

## 6. Speed modes (asked up front)

Before a bake the driver reads free memory, logical cores and whether the game runs, asks the generator for its
estimate, and offers: Fast (about 80% of free memory, all cores), Balanced (about half), Background (low priority, a
small budget). Each shows an estimated time; the estimate says "rough" until this PC has one measured run, and the
measured cells per minute are kept per memory budget.

## 7. Incremental runs

The doctor's snapshot (`state\navmesh\index.json.gz`) and the per-cell input fingerprint make the next run cheap: only
cells whose records or collision changed since the last bake, plus their seam neighbours and door partners, are baked
again. `navmesh diff` already names the navmeshes an update changed.

## 8. Not decided here

- The policy dial (0 repair-only .. 3 rebake everything) and its default.
- Whether the generator fork ships beside Concord or is a tool the user installs (Concord's tool rows can carry it).
- The object classifier for generation input (ignore / bounding box / ground / obstacle per placed object).
