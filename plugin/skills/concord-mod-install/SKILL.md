---
name: concord-mod-install
description: Install one researched mod into an MO2 profile - download through MO2 (Nexus nxm handoff from a shell that is not sandboxed, other sites through their "download with Mod Manager" buttons), stage a new mod folder with meta.ini, write the FOMOD choices down, tick it inside Concord's MO2 change window, configure only what the list needs (stock file backed up, every hand edit recorded as a redo record), then refresh the workspace. Use when the user says install / add / tick / "go ahead" for a mod the concord-mod-research skill looked at.
---

# Concord: install a mod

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

- The user said yes to a mod after a research verdict (**concord-mod-research**). No verdict yet: research first.
- An update of an installed mod (same steps; the old folder is kept until the new one works, and `redo check` says
  which hand edits the update undid).

## Commands

| What | MCP | CLI |
|---|---|---|
| Open the MO2 change window (lock + backup of the profile's lists) | `concord_release action="mo2 begin" reason="install <mod>"` | `concord mo2 begin --reason "install <mod>"` |
| What the write changed (mods, plugins, ticked count) | `concord_release action="mo2 check"` | `concord mo2 check` |
| Close it (ledger entry, lock back) | `concord_release action="mo2 end"` | `concord mo2 end` |
| Undo the write (MO2 and the game closed, the user's yes) | `concord_release action="mo2 rollback"` | `concord mo2 rollback` |
| Record a hand edit | `concord_update action="redo add" mod= file= change= why= how= stock=` | `concord redo add --mod M --file F --change ... --stock FILE` |
| Are the recorded edits still in place | `concord_update action="redo check"` | `concord redo check` |
| Refresh the workspace | `concord_scan action=extract`, then `action=deps`, `action=dlls` | `concord extract`, `concord deps`, `concord dlls` |

## Steps

1. **The plan, written down:** the page, the exact file (main / optional, version, file id), the requirements
   still missing (each one is its own install, with its own yes), the FOMOD choices you expect.
2. **Download through MO2**, so MO2 records the page, file id and version (its update check needs them):
   - **Nexus:** the file's "Mod Manager Download" link is an `nxm://` link. Hand it to MO2 (`nxmhandler.exe` or
     `ModOrganizer.exe "nxm://..."`) **from a shell that is not sandboxed**. Why: when that call starts MO2, MO2
     inherits the sandboxed parent's restricted rights, and every later game launch from that MO2 fails with
     "Error 5: access is denied" (its virtual file system cannot inject). Best: MO2 already running, so the call only
     passes the link.
   - **Other sites:** their "download with Mod Manager" / MO2 button in the browser. Without one: download into MO2's
     downloads folder and let MO2 read it ("Query info" where the site supports it).
   - Wait until the download is complete (the archive's `.meta` beside it, the size stable).
3. **Stage a new mod folder** (never into an existing mod's folder):
   - MO2's installer, or an extract into a new, empty folder (archives are untrusted: never run anything in them).
   - `meta.ini` with `modid`, `version`, `installationFile`, `url` / `repository` (MO2 writes it on its own install).
   - **FOMOD choices:** write every page and option chosen in the mod's notes (MO2's notes field or the session
     log). They decide which files exist; the next update must repeat them.
4. **Tick it inside the change window:** `mo2 begin` -> the write with mo2-agent (or houseCARL) -> `mo2 check` ->
   `mo2 end`. A new folder loads last; plugins go where LOOT or the user's order puts them. Read `mo2 check` before
   `end`: only the new mod and its plugins may have changed.
5. **Configure on install - only what the list needs** (the user's stated settings, a known conflict, a required
   value):
   - back up the stock file first (a copy outside the mod folder, e.g. the workspace's `backups\`);
   - make the edit;
   - `redo add` with the file, the change, why, how to redo it, and `stock=` the backup. Every hand edit inside
     another author's files gets a record - an update undoes it silently otherwise.
6. **Refresh the workspace:** `extract`, then `deps` (new missing masters or requirements) and `dlls` (each new
   SKSE plugin loads on this game). Report new errors before anything else.
7. **Report:** what was installed (folder, file, version), the FOMOD choices, the ticked plugins, every redo record,
   and the check results.

## Stop points (the user decides)

- **STOP before patching another author's files** beyond configuring what they ship for the user to set (plugins,
   scripts, meshes, a DLL's code): ask, with what and why.
- **STOP before unticking, removing or moving anything else** (another mod, a plugin, a priority above an existing
   mod). `mo2 check` shows any such change: roll it back or ask.
- A requirement that is not installed: its own research + yes.
- MO2 refuses a write while the user is using it: say what you want to change and wait for their yes.

## Done when

The mod is ticked, `mo2 end` wrote the ledger entry, `deps` / `dlls` show no new errors (or they are reported), every
hand edit has a redo record, and the user has the report.

## If it fails

- The game launch fails with "Error 5" after a download: MO2 was started from a sandboxed shell. Close MO2 and start
  it normally; hand nxm links over again from a shell that is not sandboxed.
- `mo2 check` shows a cut-short plugins.txt or a big drop in ticked plugins: do not `end`; `mo2 rollback` with MO2
  and the game closed, after the user's yes.
- The download lands without a page / file id: fill `meta.ini` by hand (`modid`, `version`, `installationFile`) so
  updates are tracked.
