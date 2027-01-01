---
name: concord-inspect
description: Answer one question about a modlist with Concord's code-only lookups - which mod (or archive, or overwrite) gives the game a file, what a compiled Papyrus script does (its calls, rolls, events), the labels of a menu an SKSE DLL draws itself, a mod's MCM options with help and ranges, which config files are settings, the game INIs as the engine resolves them, and in-game items that open menus. Also changes which mods Concord leaves out. Use when the user asks "which mod wins this file", "what does this script do", "where is this setting", "why is my INI value ignored", or wants a mod left out of the checks.
---

# Concord: look something up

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

One concrete question about the list, answered by code. No pipeline run is needed beyond the step a lookup names.

## Commands

| Question | MCP | CLI |
|---|---|---|
| Which layer gives the game a file (winner last) | `concord_look action=which paths=["scripts/foo.pex"]` or `under="skse/plugins"` `[out=<file>]` | `concord which PATH...` / `concord which --under PREFIX [--out FILE]` |
| What a compiled script does | `concord_look action=pex scripts=["ScriptName"]` | `concord pex SCRIPT... [--calls REGEX]` |
| Labels of a DLL's own menu | `concord_look action=strings mod="<MO2 mod>" [filter=] [all=true] [limit=]` | `concord strings MOD [--filter T] [--all] [--limit N]` |
| MCM options: pages, help, ranges | `concord_scan action=menus` (houseCARL), then read `state\menus.json` | `concord menus` |
| Which config files are settings | `concord_look action="report configs"` | `concord report configs` |
| Game INIs as the engine resolves them | `concord_look action="report gameini"` | `concord report gameini` |
| Books, powers, items, dialogue that open menus | `concord_look action="report ingame"` (after records) | `concord report ingame` |
| Leave mods out / take them back | `concord_workspace action="ignore add\|remove" mods=[...]`, `action="ignore list"` lists | `concord ignore [add\|remove MOD...]` |

Paths for `which` are Data-relative (`meshes/...`, `scripts/x.pex`). `under` names a folder (`skse/plugins`); end it
with `*` for a name prefix (`skse/plugins/po3*`). `pex` reads the winning compiled copy: parent,
properties, functions, every call with its literal arguments, random rolls, and the mod events it listens for with
what each sender passes. `--calls REGEX` (CLI only) narrows to matching calls.

## Steps

1. Pick the row that answers the question and run it.
2. Read the answer, or the file it names. Quote only the lines that answer the question.
3. Say what the answer rests on: "the winning copy is from mod X (loose file beats the BSA)", "line N of the script
   calls Y".

## Done when

The user has the answer with its evidence.

## If it fails

- `which` says `WINS: ABSENT`: the file is in no enabled mod, archive or the game's Data folder. Check the spelling
  and the ignore list (`concord_workspace action="ignore list"`).
- `pex` answers `<Script>: not found`: give the script name without `.pex`. `concord_look action=which under="scripts"` lists
  what exists.
- `strings` answers `no mod folder '<name>'`: use the exact MO2 mod folder name.
- `report ingame` or `menus` say records has not run: run `concord_scan action=records` first (houseCARL; MO2 must have the
  workspace's profile selected).
- `strings` lists nothing: the mod ships no SKSE plugin DLL.
- After `concord_workspace action="ignore add"` or `"ignore remove"` changes the list, re-run `concord_scan action=extract`, so every report leaves those mods out.
