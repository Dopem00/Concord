---
name: concord-diagnose
description: Triage what the last Skyrim session left behind with Concord's code-only tools - SKSE plugins that did not load, Papyrus log errors grouped by script and mod, Crash Logger logs grouped by signature with the DLLs and plugins near each crash, crash verdicts, and a save's SKSE co-save (plugin data, the plugin list then vs now). Use when the user says the game crashed, froze or misbehaved, a mod "does nothing", a save will not load, or they want to know what the logs say.
---

# Concord: diagnose a session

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

- The game crashed, froze, or a mod did not work in the last session.
- A save will not load, or complains about missing content.
- The user asks what the logs say.

All of these read logs and saves only. They may run while the game runs, and they do not need `records`.

## Commands

| What | MCP | CLI | Writes |
|---|---|---|---|
| The game does not start at all | `concord_look action=wontstart` | `concord wontstart` | |
| Something looks or works wrong in the game (purple things, no sound, a menu missing) | `concord_look action=symptom filter="<what the user sees>"` | `concord symptom "WHAT"` | |
| SKSE plugins that did not load, when the game last ran | `concord_logs action=verify [my_games=]` | `concord verify [--my-games DIR]` | `state\verify.md` |
| Will each SKSE plugin load on this game + SKSE | `concord_scan action=dlls` | `concord dlls [--my-games DIR]` | `state\skse-dlls.md` |
| Papyrus log triage | `concord_logs action=papyrus [log=N or a file path]` | `concord papyrus [--log N\|FILE]` | `state\papyrus.md` |
| Crash Logger / Trainwreck logs by signature | `concord_logs action=crashes [since=yyyy-MM-dd] [dir=]` | `concord crashes [--since D] [--dir DIR]` | `state\crashes.md` |
| Store a verdict on a signature | `concord_logs action=crashes verdict=harmless\|understood\|fixed\|open number=N [mod=] [note=]` | `concord crashes verdict N VERDICT [--mod M] [--note T]` | |
| A save's SKSE co-save (read-only) | `concord_logs action=cosave [save=<name or path>]` | `concord cosave [SAVE]` | `state\cosave.md` |
| Sound files the game may not play | `concord_scan action=audio` | `concord audio` | `state\audio.md` |

## Steps

0. The game never opened: `concord_look action=wontstart`. It runs, but something is wrong in it: `concord_look action=symptom`.
1. `concord_logs action=verify`. Did the game run since the last change? Which SKSE plugins did not load, and why?
2. For a crash: `concord_logs action=crashes` (add `since=` to skip old logs), then read `state\crashes.md`.
   - Logs are grouped by signature (exception + the code it crashed in). A repeating signature is the lead.
   - Code puts a crash on a mod only when it happened in that mod's own DLL. DLLs on the probable stack and the
     plugins and objects near the crash are leads, not verdicts. Check them: the mod's page or known issues, and the
     DLL's version for this runtime (`concord_scan action=dlls`).
   - A crash in the game's code, a graphics driver or Windows is not put on a mod. Say so plainly.
   - `XAudio2_7.dll` crashes: run `concord_scan action=audio` for non-PCM WAV files.
3. For errors or a mod that does nothing: `concord_logs action=papyrus`, then read `state\papyrus.md`. Errors are grouped by kind
   (None calls, invalid objects, missing scripts, bind failures, properties left in the save, soft-dependency
   probes), by script, and by the mod whose .pex wins. Soft-dependency probes are usually harmless; say so. `log=1`
   reads the session before the last one.
4. For a save problem: `concord_logs action=cosave save="<save name>"`, then read `state\cosave.md`. It shows which SKSE plugins
   keep data in the save, and the plugins it was saved with against the active plugins now. A plugin missing now is
   the usual cause.
5. Report: what happened, the evidence lines, what is proven and what is a lead, and what the user can try.
6. Store a crash verdict only with the user: `concord_logs action=crashes verdict=... number=N note="why"`. A crash after `fixed`
   reopens that signature.

## Done when

The user knows, for each crash signature or error group, whether it is proven, a lead, or harmless, and what to try
next.

## If it fails

- "No crash logs" or "no Papyrus log": the logs are elsewhere. Pass `dir=` (crashes) or `my_games=` (verify,
  cosave, dlls). Papyrus logging must be on (Skyrim.ini `[Papyrus]` `bEnableLogging=1`).
- `verify` exits with code 2 and a finding. "The last game session was not started from this list" means the logs
  describe another MO2 instance or profile. "The game has not run since ..." means they describe an older session.
  Either way, ask the user to start the game from this profile once, then verify again.
- `cosave`: `no co-save (.skse) in ...`: the save folder has no SKSE co-save. Ask the user to save once with SKSE
  running, or pass `save=` with a full path.
- Unreadable crash logs are counted in the summary. Open one only if the user asks.
- Logs from another MO2 profile are flagged. Do not mix them up with this profile's findings.
