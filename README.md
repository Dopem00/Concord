# Concord

![Concord: the AI's map and memory for your Skyrim modlist](docs/images/concord-hero.png)

**The AI's map and memory for your Skyrim modlist.**

**Download:** [Nexus Mods](https://www.nexusmods.com/skyrimspecialedition/mods/204041) · [GitHub releases](https://github.com/Dopem00/Concord/releases)

## At a glance

- **Two ways in:** a complete command-line tool that needs no AI, and an MCP server for Claude Code or any MCP client.
- **65 commands**, 10 grouped MCP tools and 7 Claude Code skills.
- **Known fixes first:** the signatures of 56 fix mods (53 by other authors), so a crash or save problem a fix mod is made for gets that fix named before anything else.
- **Built on a real list:** 4,222 mods and 3,688 plugins. First run: extract about 4.5 minutes, records about 1.5, every plugin checked in 7 to 10; an unchanged list re-checks in about 18 seconds.
- **Tested:** 375 automated tests on every build; the first release was installed fresh and run end to end before upload.
- **Safe:** reads your list in place, changes nothing on its own, sends nothing anywhere. Free and open source (GPL-3.0).

## What it is

Concord gives an AI assistant the one thing it never has on a big modlist: **the whole picture**.

It reads your entire MO2 list first: every mod, plugin, record, script, SKSE DLL, hook, hotkey, config file, crash log, save and SkyrimNet prompt. It keeps a record of what changed and what you decided. And it sends each job to the tool that should do it. When you ask Claude about your list, it checks before it touches anything, instead of guessing.

**Two ways to use it.** By itself: **concord.exe** is a complete command-line tool, and its checks need no AI at all. Or with [Claude Code](https://claude.com/claude-code): the same commands become MCP tools, and seven skills make Claude read before it writes.

**For** modlist builders (Wabbajack list authors included), heavy MO2 tinkerers, mod authors, and anyone who mods with an AI at their side. It works on **the list you already play**: Concord reads it in place and never changes it on its own. We built it on, and use it on, our own list of **4,222 mods and 3,688 plugins**.

- License: GPL-3.0-or-later (`LICENSE`, `NOTICE`). Third-party licenses: `THIRD-PARTY-NOTICES.md`.
- Author: Dopem. Built with AI assistance (Claude Code); every change was built and tested on a real modlist.

## Why we built it

AI help on a big modlist goes wrong when it guesses. It patches a plugin without knowing which mod wins that record. It edits a file inside someone else's mod, and the next update quietly undoes it. It blames the wrong mod for a crash. We learned all of that the hard way, on our own list.

Concord puts things in the right order: **look first, then act, then write it down.**

- **Look first.** One indexed picture of the whole list. On ours: 1,245,145 file paths, 516 archives, 478 SKSE plugins, 10,034 quests and 177,424 dialogue lines.
- **Act with the right tool.** Records and patches go through houseCARL, the running game through DevBench, live script stacks through SkyLink, saves through ReSaver++ on a copy, and MO2 changes through MO2 Agent Control inside Concord's locked, backed-up change window.
- **Write it down.** An append-only ledger of what changed and when, your decisions with their reasons, values a tool keeps rewriting, and the hand edits you record inside other authors' mods, checked again after every update.

## Known fixes first

When Concord finds a problem that a fix mod is made for, it names that fix **before anything else**.

![](docs/images/shot1_crashes.png)

What the 0.1.1 list covers: the signatures of **56 fix mods**, each with its author, its page and where the signature comes from (the fix's own page, its write-up or its ini). An offset given for one game build only matches a crash log from that build.

- [Crash Fix Compendium](https://www.nexusmods.com/skyrimspecialedition/mods/198155) by Yuof: 26 crashes, from its own write-ups.
- [Chicken Soup](https://www.nexusmods.com/skyrimspecialedition/mods/198862) by Asciim0v: 22 crashes, the address per game version from its page and its ini.
- [Havok Solver Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/194392) by Zzyxzz, [Water Collision Crash Fix NG](https://www.nexusmods.com/skyrimspecialedition/mods/190886) by Monitor221hz, [BGSWaterCollision - CrashFix](https://www.nexusmods.com/skyrimspecialedition/mods/181562) by Tesfantom (the two water fixes: use one, not both), [Keyboard Offset Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/187246) by Ormcloakstay, and [Address Library for SKSE Plugins](https://www.nexusmods.com/skyrimspecialedition/mods/32444) by meh321 (named when a plugin needs it and the file for your game build is missing).
- Three by Concord's author, and the answer says so plainly: [Door Path Null Cell Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203747) (crashes at SkyrimSE.exe+01B4D9F with TeleportDoorSearch on the stack), [Papyrus Long String Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203904) (crashes at SkyrimSE.exe+14AA7ED, and saves holding a Papyrus string of 4096+ bytes) and [FaceMorphLock Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203632) (a face-morph freeze writes no crash log, so it is listed but not matched automatically).

Crash triage, the session report, the save report and the SKSE plugin check name a matching fix first. The list is a plain file (rules\knownfixes.json): a mod author can add their own fix's signature in a private rules pack, or send it to us for the shipped list. Beyond that list, Concord passes on LOOT's own masterlist messages (requirements, incompatibilities, dirty edits) and names retired Nexus files and missing requirements.

## Before and after

**"My game keeps crashing."** Before: you read Crash Logger logs line by line. With Concord: **concord crashes** took our 10 real logs and gave back 5 distinct crashes, 2 with a known fix named first, each one pinned to a mod, the game or the GPU driver. In about 10 seconds.

**"Which of my plugins are broken?"** Before: xEdit, one plugin at a time. With Concord: **concord hccheck** ran houseCARL's check over all 3,688 plugins and found 1,481 open errors, 28,639 script properties nothing fills, and 13,416 faces whose bake and record disagree. Rerun after a change, it only sweeps what changed.

![](docs/images/shot3_hccheck.png)

**"Which mod wins this file?"** **concord which** shows the winner and the whole override chain, loose files and archives alike. On our list, MCM Bridge's SKI_ConfigBase beats the one inside SkyUI's archive, exactly as MCM Bridge needs.

![](docs/images/shot2_which_dlls.png)

**"Where is this setting really set?"** **concord settings find** searches one name across the game INIs, mod configs, MCM Helper, SkyUI menus, StorageUtil JSON and the game's GMSTs and globals, and names the value that wins and the file it comes from.

**"Ask in plain words."** In Claude Code: "My game crashed a few times this week, check the logs with Concord." Claude calls Concord's tool, reads the answer, and tells you which fix to install.

![](docs/images/shot4_claude_code.png)

## Everything it does

Every name in bold is a real command in 0.1.1. On the command line it is **concord NAME**; in Claude Code it is part of one of ten grouped MCP tools.

![](docs/images/shot0_features.png)

**See everything**

- **inventory, deps, extract**: the Data folder exactly as MO2 presents it, three fingerprints per mod, masters and script links, and a per-mod catalog of configs, MCM menus, SkyrimNet content, animations, distributor files and DLL headers.
- **records**: quests, dialogue and attachments through houseCARL. **menus**: every SkyUI MCM menu, decompiled.
- **which**: who wins any file, with the whole chain. **which --conflicts**: only the copies that really differ (identical copies are no conflict).
- **settings find**: one setting everywhere it lives, with the winner. **keys**: one config file's keys and comments. **deadkeys**: settings keys nothing reads.
- **refs**: who references a script, mod event, settings key, plugin or form. **pex**: compiled scripts read back. **strings**: the menu labels inside a mod's SKSE DLLs.
- **hotkeys**: every key binding the menus and configs show, the clash candidates and the free keys (on our list: 109 bindings on 79 keys, 16 keys bound by more than one mod).
- **dlls**: will each SKSE plugin load on your game and SKSE build, judged by SKSE's own rules (on ours: 478 plugins, 477 fine). **hooks**: which DLLs patch the same Address Library id.
- **loot**: LOOT's masterlist against your list, without starting LOOT. **nexus**: per mod, whether your installed file is still live or retired, page status, missing requirements.
- **hccheck**: houseCARL's check over every plugin: dangling references, missing masters, unreadable records, unbound script properties, dark faces, and with --dialogue the mod quests' dialogue wiring.
- **assets**: the winning-asset budget (texture formats and sizes, a VRAM estimate, loose versus archived). **audio**: sound files the game may not play. **report**: early problems, in-game menus, config file roles, and the game INIs as the engine resolves them.

**Remember everything**

- **ledger**: an append-only record of every change (deploys, updates, settings, MO2 changes, reverts), with import from your notes, MO2's backups and backup folders.
- **decide** keeps every setting decision with its reason. **pin**: values you decided that the game or a tool keeps rewriting; after each launch, every drift is named.
- **redo**: hand edits inside other authors' mods. After an update each one is reported as still applied, lost, gone or changed.
- **upstream**: the problems you found in other people's mods, tracked until they are fixed. **library**: reuse reviewed maps and decisions on your next list.

**Diagnose**

- **crashes**: Crash Logger and Trainwreck logs grouped by signature, known fixes first, the DLLs and plugins near each, Lean Crash Helper NG's explanation of each crash, and your verdict per signature (a "fixed" crash that comes back is reopened). Hangs, stalls, freezes and slow loading screens from BlackBox, The Watcher and SkyrimDiag too; one event seen by several recorders is one row.
- **session**: one play session's report from the crash, Papyrus, SKSE and SkyrimNet logs, against the previous one. **bisect**: the changes between a good and a bad session, most likely cause first, with halving steps.
- **papyrus**: Papyrus log errors grouped by kind, script and mod. **papyrus lint**: every winning script checked against Papyrus Pitfalls and known slow patterns.
- **saves**: long Papyrus strings, script stacks, StorageUtil growth, and ReSaver++'s report, all on a copy. **saves clean**: a cleaned copy on your yes; the original is never touched. **cosave**: a save's SKSE co-save, read-only.
- **verify**: what is installed against the profile and the last session's logs.

**Change safely**

- **mo2 begin, check, end, rollback**: around any MO2 change: the MO2 lock, a backup of the mod and plugin lists, exactly what changed, a warning when the ticked-plugin count drops, a ledger entry, and a full restore.
- **launch-check**: before you launch: is the game or MO2 running, is the ticked count above your floor, is MO2 locked; and for a save, which plugins it lists that your profile lacks.
- **updates plan**: live Nexus versions, changelogs, the redo steps each update needs, safety tiers and download lists. **update status**: what changed since your last accepted run, and renamed mods.
- **deploy check, deploy guard**: a deploy list's checksums against the live files, and an MO2-write guard. They only check.
- **settings set**: stages a setting change as a patch mod with a before-and-after diff. It never edits a file in place.

**Settle your list** (the full pipeline, with Claude)

- **profile, dossier, controls, jobs, map**: what each mod does, read from its own code (settings, random rolls with their chance, actions, states), grouped into features.
- **rank, facts**: one owner per job: one defeat system, one needs system, one comment engine, chosen on facts. **ask**: only the questions your list actually raises.
- **sheet, decide**: every setting on a sheet with a reason, decided by code where it can and by Claude where it takes judgement. **rules**: your own changes to the rules.
- **deliver**: the result built as MCM Memory and MCM Recorder settings, config patches and game INI patches, installed into a **copy of your profile**. Experimental: built and checked offline, not yet played by anyone but the author.

**SkyrimNet**

- **skyrimnet**: layers, prompts, actions, triggers, awareness, usage, world rules, memory recall, a prompt budget per section, and the checks for SkyrimNet 0.28's turn-taking.
- **bridge, chronicle**: SkyrimNet bridges for your story mods and a Chronicle, generated, compiled and packaged. Experimental, like delivery.

**In the game**

- **live** with the optional Concord Companion: read every MCM menu in the running game, and set toggles, sliders and menus from a file (a dry run unless you say --write).
- **test**: in-game test plans, exported as DevBench scenarios for the DevBench Companion skills.

**For Claude Code**

- Ten grouped MCP tools, each taking action= the way the command line writes it: **concord_workspace**, **concord_scan**, **concord_look**, **concord_logs**, **concord_skyrimnet**, **concord_decisions**, **concord_map**, **concord_ship**, **concord_update**, **concord_release**. Answers are short and name the file that holds all of it; long runs become background jobs; installs and live writes ask you first.
- Seven skills: **concord** (check a list), **concord-diagnose** (logs, crashes, co-saves), **concord-inspect** (one lookup), **concord-update** (what changed), **concord-mod-research**, **concord-mod-install** and **concord-plugin-release**.
- Every skill carries the same "which tool for what" table: records and patches to houseCARL, MO2 writes inside Concord's change window, saves to ReSaver++ on a copy, the running game to DevBench, live stacks to SkyLink, offline analysis to Concord.

## For mod authors

![](docs/images/shot5_authors.png)

- **release check** before you upload: your Windows account name, your real name and e-mail (from git), user folders and local build paths, searched inside your DLL, pdb and zips (ASCII and UTF-16, zips inside zips too); licence files; zip layout; and that the shipped DLL matches the tagged source. *Saves you:* the upload you have to pull down again.
- **release package**: your SKSE plugin's zip (SKSE\Plugins layout with README, LICENSE and notices), a pdb zip and SHA256SUMS, byte-identical for the same input, then the release check over them. *Saves you:* hand-zipping every release.
- **plugin diff**: your old and new plugin compared record by record, field by field; with a FormID map, which records a compacted copy needs and at which IDs. *Saves you:* writing changelogs from memory, and patch authors redoing your update by hand.
- **hooks**: which other DLLs name the same Address Library id as yours (whichever loads second finds changed bytes). *Saves you:* a bug report that turns out to be a hook clash.
- **crashes** and **session** on your users' logs: their crash signatures against your own plugin, and the DLLs loaded near each. Add your fix to the known-fixes list and Concord points every user with that crash to it.
- **papyrus lint**, **pex**, **strings**, **refs**: check your scripts against Papyrus Pitfalls, read compiled scripts back, see your DLL's menu labels, and find who calls your script or mod event.
- **redo** and **upstream**: for authors who patch other mods: which of your edits an update undid, and the bugs you reported in someone else's mod.
- **live dump** (with the Companion): every MCM page and option as the game shows them, for testing your menus.
- **test plan** and **test export**: in-game test plans, exported as DevBench scenarios that the DevBench Companion skills run. *Saves you:* clicking through the same checks after every build.
- **release art**: page pictures in the three sizes the sites use (1920x1080, the Nexus header, the GitHub social preview): plain text cards, or designed cards with a mark drawn by code or your own logo beside the text. *Saves you:* opening an image editor for a first page picture.
- Three skills for Claude Code: **concord-plugin-release** (archives, page pictures, the release check, a publish checklist that stops before every post), **concord-mod-research** (a verdict with sources before any install) and **concord-mod-install** (download, staging, the MO2 change window, redo records).

**Page pictures without an image editor.** Concord makes the plain text page pictures a mod page needs (1920x1080, the Nexus header 1300x372, the GitHub social preview 1280x640) from a title and a few lines, with Windows' own fonts. No image editor needed.

![](docs/images/release-art-example.png)

*Made with concord release art.*
Since 0.1.1 it also draws designed cards: a mark drawn by code with its nodes named (**--mark**, **--node**), or your own logo (**--logo**), beside the text.

![](docs/images/release-art-designed.png)

*Concord's own card, made with concord release art --mark.*

## Built for big lists

Measured on our 4,222-mod list (3,688 plugins), first run: extract about 4.5 minutes, records about 1.5, the plugin check 7 to 10 minutes, menus about 2. After that, an unchanged list re-checks in about 18 seconds, crash triage takes about 10, and lookups like which, pex and strings take seconds. Every code step costs no AI. A full AI pass over a list this size, for mapping, rankings and settings, is estimated at 1.2 to 2.9 million tokens, and Concord shows the estimate before the expensive steps.

## Works with

**Needed**

- [Mod Organizer 2](https://www.nexusmods.com/skyrimspecialedition/mods/6194): Concord reads your MO2 instance and profile.
- [houseCARL](https://www.nexusmods.com/skyrimspecialedition/mods/181738) with its MCP server: plugin records, the plugin check, MCM menu decompiling and Nexus facts. The code-only checks run without it.
- [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64), not included.

**For the AI side**

- [Claude Code](https://claude.com/claude-code) with Concord's plugin (7 skills), or any MCP client.

**Recommended**

- [MO2 Agent Control](https://www.nexusmods.com/skyrimspecialedition/mods/196723): the AI makes MO2 changes through MO2 itself; Concord wraps each one in its change window.
- [DevBench](https://www.nexusmods.com/skyrimspecialedition/mods/181326) and the [DevBench Companion](https://www.nexusmods.com/skyrimspecialedition/mods/203536) skills: the running game (console, Papyrus calls, live references, screenshots, benchmarks); Concord writes the test scenarios.
- [SkyLink AI](https://www.nexusmods.com/skyrimspecialedition/mods/175682): live script stacks and a live save check while the game runs.
- [Crash Logger SSE AE VR](https://www.nexusmods.com/skyrimspecialedition/mods/59818): the crash logs Concord explains ([Trainwreck](https://www.nexusmods.com/skyrimspecialedition/mods/106440) logs too).
- [ReSaver++](https://www.nexusmods.com/skyrimspecialedition/mods/196293): save reports and cleaned copies through Concord.

**Optional, each opens more**

- [SkyrimNet](https://www.nexusmods.com/skyrimspecialedition/mods/198346): Concord audits its layers and prompts, and builds bridges and a Chronicle for it.
- [MCM Memory](https://www.nexusmods.com/skyrimspecialedition/mods/189722) and [MCM Recorder](https://www.nexusmods.com/skyrimspecialedition/mods/61719): your live MCM values in, Concord's settings out.
- [MCM Bridge](https://www.nexusmods.com/skyrimspecialedition/mods/193476) with Concord Companion (the optional file below): live MCM reading and setting.
- [BlackBox](https://www.nexusmods.com/skyrimspecialedition/mods/201449), [The Watcher](https://www.nexusmods.com/skyrimspecialedition/mods/193387) and [Lean Crash Helper NG](https://www.nexusmods.com/skyrimspecialedition/mods/203613): freezes, stalls, slow loading screens and a plain explanation of each crash; Concord reads their reports, one row per event.
- [LOOT](https://loot.github.io/): its masterlist warnings, read without starting LOOT.
- The Papyrus compiler (Creation Kit): compiles the bridges and the Chronicle.
- [claude-skills](https://github.com/alirezarezvani/claude-skills) by alirezarezvani (MIT): we use its session-review skills (agent-run-forensics, memory-review, skill-retro) beside Concord to check what an AI session really did. Not bundled; credited here.

**concord setup** shows what you have and what each piece adds.

## Compatibility

**Compatible with every mod and load order.** Concord runs outside the game and only reads your list: it never edits an existing mod, plugin or save (see Safety), so there is nothing to sort and nothing to patch. The real limits:

- **Windows only** (10 or 11, x64). Release art and the Companion use Windows APIs.
- **Mod Organizer 2 only.** Concord reads MO2's instance, profiles and file overrides; Vortex and other mod managers are not supported.
- **Game versions:** Skyrim Special Edition and Anniversary Edition 1.5.97, 1.6.x and 1.7.x, read by the same rules (each build's Address Library file, SKSE's loading rules, known-fix offsets per build). Built and tested on 1.7.104 with SKSE 2.3.1; the others are less tested. Skyrim VR is not tested.
- **houseCARL** reads only the profile MO2 has selected: select yours before records and menus.
- **SkyrimNet:** the audits, bridges and the Chronicle only matter if you run SkyrimNet; everything else works without it.
- **Concord Companion** (optional): what it needs, and that it does not go together with MCM Unlocked, is under Concord Companion below. It has run on 1.7.104 only.

## Worked on, not thrown together

- Two months of development, since October 2026; the changelog lists every round.
- 375 automated tests run on every build. Before the first release, harnesses drove the MCP server end to end: 60 tools and 52 calls with 0 problems, 261 grouped-tool checks with 0 problems, and every MCP form the skills use, called for real.
- Built against a real 4,222-mod list, not a sample. Its own crash logs, plugins and saves found the bugs that became our three fixes.
- The first release zip was installed fresh, as a new user would, and run end to end before upload.

## 2-minute quickstart

Needs: Windows 10/11 x64, the .NET 10 Runtime (x64), MO2 with SKSE, houseCARL with its MCP server (for records,
menus and `hccheck`; tested with 2.2.3), and Claude Code (or another MCP client).

1. Unzip `Concord-<version>.zip` to a folder of your own, e.g. `C:\Tools\Concord`. It is not an MO2 mod.
2. Check it runs: `C:\Tools\Concord\concord.exe help`
3. Register the MCP server: `claude mcp add concord -- C:\Tools\Concord\concord.exe mcp`
4. Add the Claude Code plugin from `plugin\` (the code-only skills: `concord`, `concord-diagnose`, `concord-inspect`,
   `concord-update` and three mod-work skills; manifest `plugin\.claude-plugin\plugin.json`, name `concord`). The MCP
   server must be registered as `concord`. See Claude Code's own documentation for adding a local plugin.
5. Point it at the profile you play: `concord init --instance "<folder with ModOrganizer.ini>" --profile "<profile>"`
6. `concord setup` lists what is installed and what is missing (`init` runs it once too).
7. `concord extract`; then select the same profile in MO2 and run `concord records` and `concord hccheck` (houseCARL
   reads the profile MO2 has selected).
8. Optional, for live MCM menus: install `companion\ConcordCompanion-<version>.zip` through MO2 where MCM Bridge hosts
   your MCMs (see `companion\README.md`: SKSE, Address Library, MCM Bridge with FLICK or SKSE Menu Framework, MCM
   Helper; never with MCM Unlocked, never on a save made without MCM Bridge), load a save, then `concord live status`.

In Claude Code the same commands are MCP tools (`concord_workspace`, `concord_scan`, `concord_map`, ...), each with
`action=` as the command line writes it. Just ask.

## Requirements

- Windows 10 or 11, x64.
- **.NET 10 Runtime** (x64) - not included; get it from Microsoft: <https://dotnet.microsoft.com/download/dotnet/10.0>
  (".NET Runtime 10.0", x64 installer). Check with `dotnet --list-runtimes`.
- Mod Organizer 2 with Skyrim Special Edition / Anniversary Edition and SKSE (tested: MO2 2.5.2, game 1.7.104,
  SKSE 2.3.1).
- **houseCARL** (tested with 2.2.3; `concord setup` warns on another release) with its MCP server registered in
  Claude Code. Concord reads plugin records, decompiles MCM menus and builds plugins through it. houseCARL reads only
  the profile MO2 has selected, so select your workspace's profile in MO2 before `concord records` and `concord menus`.
  Concord finds `housecarl-mcp.exe` through Claude Code's config (user or project scope, `CLAUDE_CONFIG_DIR` too) or
  its skill / plugin install; if `concord setup` cannot find it, set `CONCORD_HOUSECARL` to the full path of
  `housecarl-mcp.exe`.
- Claude Code, for the AI steps and the plugin's skills.
- Optional (each enables more, `concord setup` lists them): SkyrimNet, the Papyrus compiler and sources, Creation Kit,
  MCM Memory, MCM Recorder, MCM Bridge + Concord Companion, DevBench, LOOT (its masterlist), Crash Logger, ffmpeg.

## Installation

1. Unzip the release (`Concord-<version>.zip`) into a folder of your own, e.g. `C:\Tools\Concord`.
2. Check it runs: `C:\Tools\Concord\concord.exe help`
3. Register the MCP server in Claude Code:
   `claude mcp add concord -- C:\Tools\Concord\concord.exe mcp`
4. Add the Claude Code plugin in `plugin\` (the code-only skills; no agents) - see Claude Code's plugin documentation
   for adding a local plugin, and `plugin\README.md` for what it needs (the MCP server must be named `concord`). After a new `concord.exe`, reconnect the server in Claude Code (`/mcp`).

Other MCP clients (stdio transport): command `C:\Tools\Concord\concord.exe`, argument `mcp`. A typical JSON entry:

    { "mcpServers": { "concord": { "command": "C:\\Tools\\Concord\\concord.exe", "args": ["mcp"] } } }

The server offers ten grouped tools (`concord_workspace`, `concord_scan`, `concord_map`, ...); each takes `action=` the
way the command line writes the command, and `action=help topic=X` explains one.

To build from source instead: `dotnet build Concord.sln -c Release`, then `.\publish.ps1` (PowerShell) writes `dist\`;
`.\publish.ps1 -Package` also writes the release zip to `release\`. Tests: `dotnet run --project tests\Concord.Tests`.

Updating: close Claude Code first (its MCP server runs `concord.exe`), then unzip the new version over the old folder.
Your workspaces stay: they live outside it. Update the Companion through MO2 to the same version.

Uninstalling: `claude mcp remove concord` and remove the plugin in Claude Code; then delete the folder, and remove the
Companion in MO2 like any mod. What Concord wrote outside its folder stays until you delete it: each workspace (by
default in your MO2 instance folder, under `Concord\<profile>`: the index, the ledger and your decisions),
`%LOCALAPPDATA%\Concord` (the last workspace used and the last error), and whatever you had it make on your yes (a
copy of your profile, patch mods, cleaned save copies).

## First run

Every command takes `--workspace DIR`; without it Concord uses the `CONCORD_WORKSPACE` environment variable, else the
workspace of the last `init`, and says which (one default per Windows user; the MCP server keeps the one it started
with). `concord help CMD` or `CMD --help` shows one command's usage.

The MO2 instance folder is the one that holds `ModOrganizer.ini`: a portable MO2's own folder, otherwise
`%LOCALAPPDATA%\ModOrganizer\<game>`. `concord init` without `--instance` lists the instances it finds and their
profiles. `init` also runs `setup`.

| Step | Command | AI |
|---|---|---|
| Workspace for one MO2 profile | `concord init --instance "<MO2 instance folder>" --profile "<profile>"` | - |
| What is installed, what is missing | `concord setup` | - |
| Inventory, dependencies, extraction | `concord extract` (runs inventory and deps too) | - |
| Plugin records, MCM menus (profile selected in MO2) | `concord records`, `concord menus` | - |
| houseCARL's check: broken references, unbound script properties | `concord hccheck` (after records) | - |
| Where you are, what is next | `concord status` | - |
| Job scan, maps code can write | `concord jobs`, `concord map auto` | - |
| Naming pass for the rest | `concord map draft --all`, then Claude answers, `concord map name FILE` | yes |
| Rankings (one owner per job) | `concord rank draft JOB`, Claude scores, `concord rank put FILE` | yes |
| Questions | `concord ask status` (Claude asks only what applies) | yes |
| Settings | `concord sheet`, `concord decide auto`, then Claude decides the rest | yes |
| Delivery into a copy of your profile | `concord deliver build`, then `install --to "Concord <profile>"` | - |
| SkyrimNet, bridges, Chronicle, tests | `concord skyrimnet audit`, `concord bridge ...`, `concord chronicle ...`, `concord test ...` | yes |
| After mods change | `concord update status`, then redo only what it lists; `concord update accept` | some |

Before `records` has run, the code-only analyses already work: `dlls`, `papyrus`, `audio`, `crashes`, `loot`,
`nexus`, `sheet`, `hotkeys`, `report configs | gameini`, `skyrimnet layers | usage | world | prompts | audit`,
`which`, `strings`, `menus`, `cosave`.

Diagnosis after a play session (all code, read-only on logs and saves): `session` (one session's report against the
previous one), `hooks` (which SKSE DLL patches which Address Library id; two on one id), `saves` (long Papyrus
strings, stacks, StorageUtil growth), `ledger` (an append-only record of every change: `record`, `import` from change
notes and MO2's backups, `since`, `between`) and `bisect --good S --bad S` (the changes between two sessions, most
likely cause first, with halving steps).

In Claude Code the same commands are MCP tools (`concord_workspace`, `concord_scan`, `concord_map` ...); the `concord`
skill runs the pipeline in order.

## What it costs

Code steps cost nothing and take seconds (on a 593-mod test list every code command together runs in about 3
minutes). The first run of the long steps on a 4,222-mod list (3,688 plugins): `extract` about 4.5 minutes, `records`
about 1.5, `hccheck` 7 to 10 (later runs reuse what did not change), `menus` about 2; `init` and `setup` about 10
seconds; the lookups (`which`, `pex`, `strings`, `crashes`, `status`) a few seconds or less. The AI steps, measured or estimated on that list: the naming pass about 0.6M tokens; rankings about
0.15-0.35M (code ranks cooperative and one-candidate jobs itself and proposes clear leaders); settings about 0.3-0.5M
(code decides first; Claude reads a compact queue and writes only the exceptions); questions and the SkyrimNet audit
a few hundred thousand; bridges and the Chronicle 0.1-1.1M, by how many story mods the list has (code drafts their
facts). A full first run is roughly 1.2-2.9M tokens and about 4.5-16 hours of Claude's work - 3-8.5 hours of waiting
with parallel workers, which cost 10-20k tokens each on top; Concord shows an estimate
before the expensive steps
(`concord map status --estimate`, `map draft`, `decide queue --all`).

## Safety

- Concord writes into its workspace (`<instance>\Concord\<profile>` by default). Only `deliver install`,
  `bridge install`, `chronicle install`, `chronicle compact put` and `live apply --write` touch MO2 or the game;
  installs refuse while MO2 or the game runs, and back up first.
- Concord works on the list you play and never writes it. When you want its settings applied, `deliver install --to
  NAME` puts them into a **copy of your profile** that it makes for you (mod and plugin lists and INIs copied, no saves;
  it then uses its own INIs) and marks as Concord's, so the profile you play stays exactly as it was until you switch.
  A profile Concord did not make is refused, and files in MO2's overwrite folder - which every profile shares - are
  reported when they beat a delivered file, never moved.
- Saves are only read (`concord cosave`, `concord saves`, `concord saves list`); `concord saves clean SAVE` writes a cleaned
  COPY into the workspace's staging folder on the user's yes - the save in the game's folder is never opened for writing.
- Secrets (API keys, tokens, passwords) in config files are masked when read: Concord never stores, shows or decides them.
- Data from another profile is flagged: plugin records, the SKSE and Papyrus logs and crash logs say which MO2 profile
  they came from when MO2's logs tell; a game session or crash of another MO2 instance is told by its SKSE plugin list
  (mostly DLLs this list does not have).
- Hand-edited lists are read the way MO2 reads them (lines trimmed, a mod listed twice counted once, a file not in
  UTF-8 read as Latin-1), each with a warning.

## Privacy

- Concord runs offline. It sends nothing anywhere. The optional Nexus facts go through houseCARL's keyless lookups;
  the AI steps go through the MCP client you choose, which sees the tool answers you ask for.
- Workspaces hold paths and mod names from your machine. Check what you share before you post a workspace file or a
  report.

## Concord Companion (optional, `companion\` in the release)

`ConcordCompanion-<version>.zip` is an SKSE plugin, installed through MO2 like a mod, that lets Concord read and set
MCM options in the running game through MCM Bridge. It needs SKSE, Address Library, MCM Bridge (1.1.0 or 1.2.0) as the
MCM host with FLICK or SKSE Menu Framework and MCM Helper, and Concord of the same version. Not together with MCM
Unlocked. MCM Bridge replaces SkyUI's menu scripts, so use the Companion where MCM Bridge already hosts your MCMs and
never load a save made without MCM Bridge. Details:
`companion\README.md` (also inside the archive).

## Known limitations

- Tested on two modlists (about 600 and 4,200 mods) on one machine. Game versions, Windows, MO2 and houseCARL: see
  Compatibility.
- Plugin records, MCM menu decompiling and `hccheck` need houseCARL (see Compatibility).
- Delivery (`deliver install`), the generated bridges and the Chronicle have been built and checked offline but not yet
  played in a game by anyone but the author.
- Companion: a full dump of every MCM menu on a large list takes several minutes or more; a write MCM Bridge answers
  "busy" is retried for up to 10 seconds and then reported as not done. Menus MCM Bridge does not host (SKSE Menu
  Framework, PrismaUI, ImGui) are out of its reach; Concord reads those offline. No help texts from the live menus.
- Long answers are cut to about 1,500 characters over MCP and name the file that holds all of it (`detail=full` shows
  more).

## More

- `CHANGELOG.md` - what changed.
- `THIRD-PARTY-NOTICES.md` - the licenses of the libraries the release ships (LZ4, xxHash, Tomlyn, YamlDotNet, and
  the Companion's CommonLibSSE NG, MCM Bridge header, spdlog, fmt, nlohmann-json, DirectXTK, DirectXMath, rapidcsv,
  Xbyak).
- `companion\README.md` - the Concord Companion SKSE plugin (live MCM reading and setting).
