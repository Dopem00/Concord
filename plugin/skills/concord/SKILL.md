---
name: concord
description: Check an MO2 Skyrim SE/AE modlist with Concord's code-only analyses - workspace setup, inventory, dependencies and extraction, plugin records, houseCARL's check, MCM menus, SKSE plugin load check, LOOT, Nexus facts and audio files. Use when the user wants their modlist checked or set up in Concord, asks what is broken or missing in it, or asks where a Concord check stands and what to run next. For crashes and logs after playing use concord-diagnose; for "which mod gives this file / what does this script do" use concord-inspect; after mods changed use concord-update.
---

# Concord: check a modlist

## When to use

- The user wants their MO2 modlist checked: missing masters, broken scripts, SKSE plugins that will not load,
  LOOT warnings, retired Nexus files.
- The user asks where a Concord check stands, or what to run next.

Concord reads one MO2 profile at a time. Every `concord_*` MCP tool (or `concord.exe` command) is code: it costs no
tokens and answers with a short summary, plus the report files it wrote in the workspace (`state\*.md`, with the
JSON next to them). Read the files you need; never ask a tool to print bulk data into the chat.

Concord only reads the modlist. It never installs, moves or changes a mod, a plugin, a profile or a save, and
neither do you on its findings without the user's yes.

## MCP tools: ten groups, one `action` each

The MCP server lists ten tools. Each takes `action=` written as the CLI writes the command; `action=help topic=X`
gives that command's whole description and arguments. The old per-command names (`concord_rank`, ...) still answer
when called, with the same arguments; the skills below name them, and either form works.

| Tool | Actions (old tools) |
|---|---|
| concord_workspace | init, status, setup, ignore, profile; jobs / cancel (this server's background jobs) |
| concord_scan | extract, records, hccheck (background jobs by default), menus, inventory, deps, loot, dlls, audio, nexus |
| concord_look | which, dossier, refs, pex, keys, strings, controls, facts, sheet, hotkeys, deadkeys, report, papyrus lint, assets |
| concord_logs | session, crashes, papyrus, saves, cosave, hooks, bisect, ledger, verify |
| concord_skyrimnet | the skyrimnet actions (layers ... audit), budget |
| concord_decisions | ask, settings, decide, rules, live; ask user (asks the user directly) |
| concord_map | map (bare: status, auto ...), library, jobs (job scan), rank |
| concord_ship | deliver, bridge, chronicle, test |
| concord_update | update (bare: status, renames, accept), updates (Nexus plan), redo (hand edits an update undoes) |
| concord_release | release, upstream, deploy (checks only), mo2 (the MO2 change window: begin, check, end, rollback, status) |

An action with a sub-command is written whole, the way the CLI writes it: `action="report configs"`,
`action="redo show"`, `action="mo2 begin"` (not `action=report kind=configs`).

- **Short answers.** Every answer is ~1,500 characters with the file holding all of it; `detail=full` shows up to
  20,000. Read the file the answer names rather than asking for more text.
- **Long runs.** `concord_scan` `action=extract`, `records` and `hccheck` start a background job and answer with its
  id; `concord_workspace action=jobs id=j1 wait=300` waits for it and gives its answer; `action=cancel id=j1` stops it.
  `background=true` sends any action there, `background=false` waits as before.
- **The user's yes.** An install, a live MCM write, a Chronicle compaction put or `update renames apply=true` asks the
  user through the client's own form when it can; otherwise the answer is the question: ask the user, then call again
  with `confirm="the user, in chat"`. Never fill confirm in without their words.
- **Resources.** `concord://mod/{name}` (dossier), `concord://plugin/{name}`, `concord://crash/{n}`,
  `concord://ledger/{yyyy-MM-dd}`, `concord://session/{1|id}` - they read the workspace of the last tool call.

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

## Before you start

- The Concord MCP server must be registered (`claude mcp add concord -- <path>\concord.exe mcp`). If the
  `concord_*` tools are missing, tell the user that command, then ask them to restart Claude Code.
- houseCARL (with its MCP server) is needed for `records`, `hccheck`, `menus` and `nexus`. houseCARL reads only the
  profile MO2 has selected, so the user must select the workspace's profile in MO2 first. Never switch it yourself.
- `concord_status` names the workspace on its first line. Without `workspace=`, every tool uses the workspace of the
  last `init`. If that is not the profile the user means, pass `workspace=` on every call.

## Steps

| # | Tool (MCP) | CLI | What you do | Done when |
|---|---|---|---|---|
| 1 | `concord_init instance="<MO2 instance folder>" [profile="<profile>"]` | `concord init --instance DIR [--profile NAME]` | Once per profile. It ends with the setup check. | it prints `workspace:` |
| 2 | `concord_setup` | `concord setup` | Show `state\setup.md`: what is missing and what each optional tool enables. Suggest; never install. Ask whether some mods should be left out (work in progress): `concord_ignore action=add mods=[...]`. | no `[error]` line, or the user knows each |
| 3 | `concord_extract` | `concord extract` | It runs inventory, the dependency graph, the SKSE plugin check and LOOT too. Read the summary. | `0 failed` |
| 4 | `concord_records` (houseCARL) | `concord records` | Report real problems: missing fragment scripts, scripts nothing attaches that are judged broken. | summary printed |
| 5 | `concord_hccheck` (houseCARL, after 4) | `concord hccheck` | Report the errors in `state\hccheck.md`: dangling references, missing masters, unreadable records. Unbound script properties left open are flags to verify, not errors: give the count. | errors reported |
| 6 | `concord_menus` (houseCARL, after 4) | `concord menus` | Nothing; it feeds questions about a mod's settings (`state\menus.json`). | written |
| 7 | `concord_nexus` (houseCARL; network) | `concord nexus` | Installed files Nexus has retired or withdrawn, and missing requirements. Cached for a day; `refresh=true` asks again. | `state\nexus.md` |
| 8 | Read health | - | `state\health.json`, `state\skse-dlls.md`, `state\loot.md`, `state\nexus.md`. `concord_audio` when sound crashes or goes silent. | reported |

Then report in plain words, errors first, each with the mod it belongs to and what the user can do.

Before step 4 has run, the tools that read no plugin records already work: `dlls`, `papyrus`, `crashes`, `loot`,
`nexus`, `audio`, `cosave`, `strings`, `verify`, `which`, `pex`, `report configs`, `report gameini`, and `menus`
without the parts records adds. The others say records has not run.

## How to report

- "Error" only for what code proved: a missing master, a dangling reference, a DLL SKSE refuses.
- "Lead" for what it could not prove: crash neighbours, an unbound property, a LOOT note that needs a check.
- Never guess what a mod does. Use the reports, `concord_pex`, and houseCARL (`housecarl_records`,
  `housecarl_decompile_script`). Read the mod's page only if the user allows web research. Say which you used.
- MO2 and the game must be closed before anyone changes the modlist or plugins.
- Tell the user what you are doing between long steps (a first `concord_extract` on a big list takes minutes).

## Done when

The user has the error list and the lead list, and knows what to run next (`concord_status` says it).

## If it fails

| Message | What to do |
|---|---|
| `'concord X' has not run in this workspace yet` | Run the step it names, then retry. |
| records / hccheck / menus refuse: another MO2 profile is selected | Ask the user to select the workspace's profile in MO2. |
| houseCARL not found | `concord_setup` says where Concord looked. The user installs houseCARL or sets `CONCORD_HOUSECARL`. |
| `waiting for ... (another concord command writes this workspace)` | Another command is writing the same workspace. Wait. |
| An MCP answer says the text was cut | The whole text is in the file the answer names (`state\mcp-out-<tool>-<time>-<pid>-<n>.txt`). Read only what you need. |
| An MCP call times out (20 min) | Ask the user to run the same command in a terminal with `--workspace "<ws>"`. |
| `... this is a bug in Concord; the full report: ...last-error.txt` | Stop that step. Give the user the file path and the command; it belongs in an issue. |

`concord help CMD` or `concord CMD --help` prints one command's usage and runs nothing. CLI exit codes: 0 = ok; 1 = error; 2 =
the command ran but found something blocking (`setup` blocked, `verify` findings).
