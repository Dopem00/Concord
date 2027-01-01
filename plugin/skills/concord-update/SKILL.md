---
name: concord-update
description: Find exactly what changed in a modlist since the last accepted Concord run - mods new, changed, patched, renamed or removed and what changed inside them (configs, menus, scripts, mod events, animations, distributor files, SkyrimNet content), the mods that depend on them, SkyrimNet and houseCARL updates, newer files on Nexus - then re-check only that and accept the new baseline. Use after the user installed, updated, renamed or removed mods, after a SkyrimNet or houseCARL update, or when they ask "what changed" / "is my list still OK".
---

# Concord: what changed

<!-- tools-routing:begin (made by tools/skill_routing.py - edit the table there, not here) -->
## Which tool for what

| The job | Tool |
|---|---|
| Change a record, make or patch a plugin, place an asset, Papyrus compile, BSA, NIF, Nexus lookups | houseCARL |
| An MO2 write (mods / plugins on, off, moved) | mo2-agent or houseCARL, inside Concord's window: `concord_release action="mo2 begin"` (lock + backup), the write, `"mo2 check"`, `"mo2 end"` (ledger + lock back); `"mo2 rollback"` with MO2 closed |
| A hand edit inside another author's mod (an update undoes it) | `concord_update action="redo add"`; after an update `"redo check"` |
| Any save question: will it load, script bloat, suspended stacks, unattached / undefined instances, floods | ReSaver++ on a COPY, through `concord_logs action="saves report"` (its report and Concord's own checks in one answer); a cleaned copy: `action="saves clean"` after the user's yes - the original is never touched |
| The running game: console, Papyrus calls, live refs, scenario scripts | DevBench - skill devbench-in-game-testing |
| In-game screenshots; motion recordings (OBS Studio through obs-websocket) | skill devbench-screenshots |
| Launching, readiness and closing the game around a test | skill skyrim-autopilot |
| Fixed-view benchmarks: frame time, a mod or setting A/B | skill skyrim-benchmarking |
| Live call stacks of a hang; a live save check (stack_report, check_save) | SkyLink |
| Offline analysis of the list and its logs | Concord |

The DevBench Companion skills (devbench-*, skyrim-*) may carry a "Local overrides for this machine" section: it wins over the rest of that skill - read it first. Concord reads, reports and stages; a fix goes through the tool in this table.
<!-- tools-routing:end -->

## When to use

- The user installed, updated, renamed or removed mods.
- SkyrimNet or houseCARL was updated.
- The user asks what changed since the last check.

The **baseline** is the last accepted state: every mod's fingerprint and catalog, the dependency edges, SkyrimNet's
build and content, and houseCARL's tool API.

## Commands

| What | MCP | CLI |
|---|---|---|
| Compare with the baseline | `concord_update action=status [no_extract=true]` | `concord update status [--no-extract]` |
| Renamed mod folders: preview / carry over | `concord_update action=renames [apply=true]` | `concord update renames [--apply]` |
| Make the current state the baseline | `concord_update action=accept` | `concord update accept` |

## Steps

`status` needs `concord_scan action=records` to have run once in the workspace (houseCARL; MO2 must have the workspace's profile
selected). Otherwise it stops with "'concord records' has not run".

1. `concord_update action=status`. It refreshes inventory and extraction first (`no_extract=true` skips that).
   Then read `runs\<time>-update\UPDATE.md`. "No baseline yet" means this is the first check: run the checks
   (**concord** skill), then `accept`.
2. **Renamed folders first.** A mod renamed in MO2 (same files, or the same Nexus page) is listed under "Renamed",
   not as removed + new. `action=renames` previews; `apply=true` carries the workspace's files over (backup first).
3. Re-check only what the report lists, in its order:
   - plugins changed: `concord_scan action=records`, then `concord_scan action=hccheck`, and report new errors;
   - SKSE plugins changed: `concord_scan action=dlls`;
   - menus changed: `concord_scan action=menus`;
   - mods depending on a changed one: check them for new missing masters or broken script links;
   - SkyrimNet updated: the overrides of its own files it lists, because the new base may have changed under them;
   - houseCARL updated: re-run `concord_scan action=records` before trusting the houseCARL steps;
   - newer files on Nexus: tell the user; never download.
4. Report what changed and what is new or fixed since the last check.
5. When the user is satisfied: `concord_update action=accept`. The previous baseline is kept as
   `baseline-previous`.

## Done when

`concord_update action=status` run again lists nothing to look at, and `accept` printed the new baseline.

## If it fails

- A rename shows as removed + new: run `action=renames` first. A rename that also changed files is not found; say so.
- Lines that need plugin records are missing: `concord_scan action=records` must run after the change (MO2 needs the workspace's
  profile selected).
- Never `accept` with findings the user has not seen: the baseline is what the next check compares against.
