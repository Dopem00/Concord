---
name: concord-mod-research
description: Research one Skyrim SE / AE mod before anyone installs it - the user's own notes and the change ledger first, whether it is already in the list, the full page (files, changelog, posts and bugs tabs), its requirements against the list, the SKSE DLL runtime check, rivals already installed, and the licence / permissions - and give a short verdict with sources. Use when the user pastes a mod link, asks "is this good / will this work / do we have this / is there something better", or before the concord-mod-install skill. Never decides for the user.
---

# Concord: research a mod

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

- The user pastes a Nexus / GitHub / other page, or names a mod, and asks whether it fits their list.
- Before **concord-mod-install**: no install without this verdict and the user's yes.
- A mod's update is out and the user asks whether to take it (read its changelog and bugs the same way).

## Commands

| What | MCP | CLI |
|---|---|---|
| Past changes to this mod (installs, updates, settings) | `concord_logs action="ledger show"` | `concord ledger show` |
| Hand edits recorded for it | `concord_update action="redo show" mods=["<MO2 folder>"]` | `concord redo show "<MO2 folder>"` |
| Is a file of it already in the list, and who wins it | `concord_look action=which paths=["<plugin or DLL name>"]` | `concord which <path>` |
| Who already uses its scripts, events, plugin or keys | `concord_look action=refs name=<name>` | `concord refs <name>` |
| Requirements and masters of what is installed | `concord_scan action=deps` | `concord deps` |
| SKSE plugins: will each load on this game and SKSE | `concord_scan action=dlls` | `concord dlls` |
| Nexus facts of the installed mods (live file, requirements) | `concord_scan action=nexus` | `concord nexus` |
| LOOT's messages (incompatibilities, requirements) | `concord_scan action=loot` | `concord loot` |

Page reads go through houseCARL's keyless Nexus tools (search, mod, files, changelog, requirements, MD5 identify);
the posts and bugs tabs and other sites through the browser.

## Steps

1. **Notes first.** Search the user's own notes and logs for the mod's name, its Nexus id and its MO2 folder name
   (an earlier verdict, a drop, a known bug, a "never again"). Then `ledger show` and `redo show` for it. Quote what
   you find with its date; a dated "no" from the user stands until they say otherwise.
2. **Already installed?** `which` on its plugin / DLL / main script names, and the modlist (mo2-agent `mods`). An
   installed copy turns the question into an update question (versions, changelog since the installed one).
3. **The whole page**, not the summary:
   - description and **requirements** (with versions), the **files** tab (which file is main, optional, old; the
     newest file's date and version), the **changelog**;
   - the **posts** and **bugs** tabs: open bugs, crashes, the author's answers, reports on the user's game version
     (read the newest pages first, then search the tab for "crash", "CTD", the game version, the user's other mods);
   - other sites (GitHub releases / issues, LoversLab, Dwemer Mods) the page points to.
4. **Requirements against the list.** Each requirement: installed (name, version), missing, or optional. A missing
   one is part of the verdict, not a reason to install it unasked.
5. **SKSE DLLs, before recommending.** The game and SKSE versions the list runs (`dlls` shows them for the installed
   plugins). For a candidate DLL: the versions its page / files name, and its version info (houseCARL's SKSE tools)
   once downloaded. An SE-only DLL on AE (or the other way round) is a NO unless a port or Address Library version
   covers it - say which.
6. **Rivals already in the list.** Mods that do the same job: `which` for files both would ship, `refs` for the
   scripts, events and keys both touch, `loot` for listed incompatibilities, and the user's notes. Name each rival
   with what it does that this one does not, and the reverse.
7. **Licence and permissions.** The page's permissions block (quote it, with the date read) and any licence file in
   the archive. A port, a patch or a re-upload of it needs this before any work starts.

## Output (short)

```
<Mod name> <version> - <page link>
Verdict: FITS | FITS WITH CHANGES | NOT NOW | NO   (a suggestion - the user decides)
Why: <2-4 lines: what it adds, the risk, the rival it beats or loses to>
Requirements: <installed / missing, with versions>
SKSE: <runtime line, or "no DLL">
Rivals here: <names + one line each>
Bugs / posts: <the open ones that matter, with links>
Licence: <permissions text, date read>
Sources: <every page read, with tab>
```

## Stop points

- **The user decides.** Never install, download, untick or patch anything from this skill; hand a yes to
  **concord-mod-install**.
- A rival the user already chose stays unless the user says otherwise; list it, do not bury it.

## If it fails

- A page that is hidden, removed or behind a login: say so, with the last date it was seen; do not guess its
  contents.
- No changelog or bugs tab: say "none on the page", do not skip the line.
- `which` / `refs` answer "no inventory": run `concord_scan action=extract` once (it builds the workspace).
