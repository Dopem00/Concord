# Concord

![Concord 0.2.0: now a window app, no AI needed](docs/images/concord-020-banner.png)

**The whole picture of your Skyrim modlist, in plain words.**

**Download:** [Nexus Mods](https://www.nexusmods.com/skyrimspecialedition/mods/204041) · [GitHub releases](https://github.com/Dopem00/Concord/releases)

## New in 0.2.0: Concord is now a window app. No AI needed.

**Concord has its own window now, and it works fully without AI.** Set it up, run the checks, read what was found and
what to do about it, all by clicking. No AI app, no account, no command line. If you do use Claude Code or Codex,
Concord still works with them too.

> **Next, in 0.2.1:** Fix it, from the window, with a preview and an undo. [What's next](#whats-next)

Concord is the master tool for your Mod Organizer 2 modlist. It checks your list, fixes what it can and keeps it
organised: with its own checks, and by running or recommending the right other tools. It does not promise to fix
everything. When a fix mod or another tool is the right answer, Concord names it and says why.

**Start with your crashes.** Concord reads every crash log, groups them into separate crashes, and when it knows a fix
mod for one of them, it names that fix first. Then it checks the rest
of your list, most urgent first: plugins, SKSE plugins, saves, conflicts, updates.

![Home: your list at a glance](docs/images/desktop-20-home.png)

## One download

`Concord-<version>.zip` holds everything: the window, the command line and the connection for AI apps. It holds one `Concord`
folder: unzip it and drag that folder wherever you like, e.g. `C:\Tools\Concord`. It is not an MO2 mod: do not install it through MO2.

**Before you start the window:** install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
(x64) if you do not have it. The window also needs [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/),
which is part of Windows 11. If WebView2 is missing, the window tells you; if .NET is missing, Windows itself says so, with a download link.

## Pick how you use it

### A. Window only (no AI needed)

**What it does for you:** a window that checks your list and shows the results as cards, most urgent first. Each card
says what it found, why it matters and what to do. No AI app, no account.

**Install**
1. Install the .NET 10 Desktop Runtime (link above) if you do not have it.
2. Unzip Concord and drag the `Concord` folder inside wherever you like.
3. Start `ConcordDesktop.exe` (double-clicking `concord.exe` opens it too) and pick **Window only**.
4. The setup finds Mod Organizer and asks for your profile. Get ready shows which free tools add more checks, with
   their download pages.

**First use**
1. Run the first check: quick (about 5 minutes) or full (15 to 20 minutes on our list of over 4,200 mods). Stop it any
   time and finish it later.
2. Open a card on Home and do what it says.
3. After you change your list, press **Check again**. It re-checks what is out of date.

![The Crashes card: known fixes first](docs/images/desktop-21-crashes-known-fix.png)

### B. Optional: with your AI app (Claude Code / Codex)

**What it does for you:** your AI app gets the whole picture of your list. Ask in plain words ("my game crashed, check
the logs with Concord") and it reads Concord's answers before it suggests or changes anything, instead of guessing. It
can also do the parts that need judgement, like searching for a patch or reading a mod page for you.

**Install**
1. Unzip Concord and drag the `Concord` folder inside wherever you like. Concord needs the .NET 10 Runtime (the Desktop Runtime above includes it).
2. Start `ConcordDesktop.exe` (double-clicking `concord.exe` opens it too) and pick **Window and AI app (both)**.
3. The setup finds Mod Organizer and asks for your profile. Then it adds Concord to Claude Code with your click, or
   shows the lines to paste for Codex (after setup, Tools > Concord in Codex can add them for you, with a backup). It
   shows the exact change first, and Remove undoes it.
4. Done. The setup ends with "You're set": from now on just ask your AI app. You do not need the window for that, but
   you can open it any time.

![The end of the AI setup: you're set](docs/images/desktop-13-youre-set.png)

**No window wanted?** Do the same from the command line:

    C:\Tools\Concord\concord.exe init --instance "<folder with ModOrganizer.ini>" --profile "<the profile you play>"
    C:\Tools\Concord\concord.exe connect claude-code --yes
    C:\Tools\Concord\concord.exe connect claude-code --part plugin --yes

For Codex: `connect codex --yes` and `connect codex --part guide --yes`. Add `--dry-run` to see the change first, or
`--undo` to take it back. Or ask your AI app to set Concord up from its folder. The details are under
[Installation](#installation) below.

**First use**
1. Open Claude Code or Codex.
2. Ask: "Check my modlist with Concord." The first time, it runs the first check.
3. Then ask anything about your list: a crash, a conflict, which mod wins a file, what changed since yesterday.

### Both at once

You can use both at the same time. The window and your AI app share the same notes and settings: look at a card in
the window and ask your AI about it.

## What it checks and fixes

- **Crashes:** your crash logs grouped into separate crashes, with the known fix named first. Mark one fixed, and
  Concord tells you if it comes back.
- **Plugins:** missing masters and LOOT's notes; with houseCARL, every plugin checked: broken references, dark faces
  and more.
- **SKSE plugins:** will each one load on your game version.
- **Saves:** your newest save, read on a copy. A cleaned copy through ReSaver++ only when you say yes.
- **Conflicts:** which mod wins any file, and which copies really differ.
- **Updates:** newer versions on Nexus, and files their authors removed. The window asks before it looks. You download
  and install them yourself.
- **Hotkeys:** keys bound by more than one mod, and the free ones.
- **Patches:** patches you already have but did not install, and patches older than the mod they patch.
- **Ask Nexus:** which downloads hold a file of a given name, and which mods need a given mod.
- **History:** what changed in your list and when.

![The Updates page: which mods have a newer version on Nexus, and which files are gone](docs/images/desktop-28-updates.png)

**Safe:** a check only reads. Your mods, your saves and Mod Organizer are never changed by a check. Anything that
changes Mod Organizer, the game or other running programs asks first in the window and through an AI app; on the
command line the command itself is your yes. The only thing Concord ever sends is a Nexus lookup (your mods' Nexus
numbers and, for some mods, the numbers of their installed files; or the file name, mod number or checksum you ask
about; no account, no key). The window asks first. Through an AI app or the command line a check makes that lookup by itself, unless Internet is set to Never in the
window's Settings, or you pass `--offline` or set `CONCORD_OFFLINE=1`.

## What's next

In 0.2.0 the window finds what is wrong and tells you what to do. In 0.2.1 it can do the fix for you too, when you say
yes.

### Coming in 0.2.1: Fix it

Most of this is built and in testing now. Every fix works the same way: a preview in plain words first, a fix to a
plugin or a file goes into its own new mod folder or plugin, your original files stay as they are, and Undo takes it
back. Each fix is written down in History.

- **Fix it from the window:** a patch for broken links, and a mod or plugin turned on, off or moved. Each with a preview
  and Undo.
- **xEdit checks that write their own patch:** missing meshes, objects placed twice, broken keywords, two pieces of
  gear in one slot, objects placed far above or below the world. Rebuilt from nicktheduke's Sloppy xEdit Utility Package, as its
  page allows, with credit. No xEdit needed.
- **Dark faces:** which NPC, which mod wins, and a fix you see before it is written.
- **ITM cleaning, on a copy:** the cleaned plugin goes into its own folder and the original is not touched. ITMs are
  often harmless: your choice.
- **Too many plugins:** Concord finds the plugins that can be made light, hands the job to ESLifier by MaskPlague, and
  checks what it wrote.
- **Edits an update undid:** the setting changes you noted for a mod, written again after an update overwrites them.
- **SPID, KID and SkyPatcher lines:** written from a short recipe and checked against each tool's own rules first. A
  line the tool could not read is refused with the reason, instead of doing nothing in game.
- **Install a batch:** mods you already downloaded, installed one after another through MO2's own installer, with a
  check after each and a stop at the first error. Concord never downloads anything.
- **Your own copy of a plugin after its mod updates:** what changed, and a patch with what your copy now needs.

### Also in 0.2.1: when something breaks

- **Health check and fix plan:** one summary you can read in a minute, and every finding as one list of fixes, worst
  first, each with how safe it is and how to undo it.
- **What changed since it last worked:** mods and plugins added, removed or moved since your last session without a
  crash.
- **Cell bisect:** a place that crashes or freezes, narrowed down round by round to the plugin, then to the object,
  with the game running through DevBench.
- **Logging check and log copies:** is your crash logger working, is Papyrus logging left on, and a copy of each
  session's logs before the next game start overwrites them.
- **Copy for help:** one button copies a ready post about a crash for Reddit or Discord.

### In development: navmesh

Navmesh is the ground NPCs walk on. When mods disagree about it, NPCs get stuck, walk into walls or take strange
routes.

- **Navmesh Doctor** (coming in 0.2.1): reads the navmesh of your whole list, gives it a score, names the worst places
  and whose navmesh wins there, and can write a patch that sends the game's long NPC routes around broken ground.
- **A new navmesh generator** (early, not ready to try): a fork of
  [NavmeshGenerator by ultimebobo](https://github.com/ultimebobo/NavmeshGenerator). The idea is to plan first: map all
  the walkable ground of an area, with its doors, stairs and pillars, and decide every triangle and every link before
  anything is baked. The old navmesh's information stays: preferred routes, water, doors, the parts that switch on
  and off. Because the joins between cells are planned together, they match from the start instead of being patched
  afterwards. Concord reads your list and hands the generator what it needs. We are testing it on a few small areas
  around Whiterun first. The goal is the whole game, once those hold. No date yet.

Plans can change order. What actually ships is in the [changelog](https://github.com/Dopem00/Concord/blob/main/CHANGELOG.md).

## houseCARL: strongly suggested

Concord runs without [houseCARL](https://www.nexusmods.com/skyrimspecialedition/mods/181738), but its deepest checks
read your plugins' records through it.

- **Needs houseCARL:** the plugin check (every plugin's records: broken references, dark faces and more), your MCM
  menus' hotkeys, patch tracking, and the record-based checks your AI app can ask for. In the window, 3 of the 18 check
  screens use it for their main part (Plugin check, Hotkeys and Patch tracking); each still shows what it can without
  it.
- **Works without it:** crashes and their known fixes, SKSE plugins, saves, missing masters, LOOT's notes, the hotkeys
  in mods' config files, which mod wins, updates, the daily Nexus facts on your mods (Concord asks Nexus itself),
  patches you already have, and patch age.

To add it, unzip houseCARL into Concord's `tools\houseCARL\` folder. The setup's Get ready step shows where and checks
it.

## Works next to

- [Crash Logger](https://www.nexusmods.com/skyrimspecialedition/mods/59818) (or Trainwreck): Concord reads the crash
  logs they write; the game itself writes none.
- [Phostwood's Crash Log Analyzer](https://phostwood.github.io/crash-analyzer/skyrim.html): a detailed reading of one
  crash log in your browser. Concord does not use it or replace it; together they give a second opinion on the same
  log.
- [LOOT](https://loot.github.io/): Concord shows LOOT's notes for each plugin from LOOT's masterlist. It does not sort
  your load order; run LOOT once so it downloads its masterlist.
- [ReSaver++](https://www.nexusmods.com/skyrimspecialedition/mods/196293) (optional): Concord's own save checks run
  without it. With it, the Saves card adds a Papyrus report and a cleaned copy of a save, made only when you say yes.

**Needs:** Windows 10/11 x64, Mod Organizer 2, Skyrim SE/AE (1.5.97, 1.6, 1.7; tested on 1.7.104). The window needs the
.NET 10 Desktop Runtime and WebView2; the AI side and the command line need only the .NET 10 Runtime. More under
[Requirements](#requirements).

![Your tools: every tool Concord can use, what it does and whether it was found on this PC](docs/images/desktop-33-your-tools.png)

## How it was made

Concord is built with heavy AI help. Anthropic's Claude, through Claude Code, writes and tests the code; a second AI
reviews the changes; a human decides what ships; every release runs on a real list of over 4,200 mods before it goes
out. Using Concord needs no AI: the window and the command line work on their own.

The rest of this page is the full manual.

- License: GPL-3.0 (Concord's own code GPL-3.0-or-later; the parts ported from SkySteward GPL-3.0-only; see `LICENSE`,
  `NOTICE`). Third-party licenses: `THIRD-PARTY-NOTICES.md`.
- Author: Dopem.

## What it is

Concord is the master tool for your Mod Organizer 2 modlist: it reads the whole list first (every mod, plugin, record,
script, SKSE DLL, hook, hotkey, config file, crash log, save and SkyrimNet prompt), checks it, keeps a record of what
changed and what you decided, and sends each job to the tool that should do it: its own checks, or the right other
tool (houseCARL, ReSaver++, LOOT, a known fix mod). It does not promise to fix everything; recommending another tool or
a fix mod is a normal answer.

**Three ways to use it.** In the window: Concord Desktop, no AI needed. On the command line: **concord.exe** is a
complete tool, and its checks need no AI at all. Or, optionally, with [Claude Code](https://claude.com/claude-code) or
Codex: the same commands become MCP tools, and seven skills make the AI read before it writes.

**For** modlist builders (Wabbajack list authors included), heavy MO2 tinkerers, mod authors, and anyone who mods with
or without an AI at their side. It works on **the list you already play**: Concord reads it in place and never changes
it on its own. We built it on, and use it on, our own list of **over 4,200 mods and 3,600 plugins**.

## Why we built it

AI help on a big modlist goes wrong when it guesses. It patches a plugin without knowing which mod wins that record. It edits a file inside someone else's mod, and the next update quietly undoes it. It blames the wrong mod for a crash. We learned all of that the hard way, on our own list.

Concord puts things in the right order: **look first, then act, then write it down.**

- **Look first.** One indexed picture of the whole list. On ours: 1,248,743 file paths, 516 archives, 477 SKSE plugins, 10,034 quests and 177,424 dialogue lines.
- **Act with the right tool.** Records and patches go through houseCARL, the running game through DevBench, live script stacks through SkyLink, saves through ReSaver++ on a copy, and MO2 changes through MO2 Agent Control inside Concord's locked, backed-up change window.
- **Write it down.** An append-only ledger of what changed and when, your decisions with their reasons, values a tool keeps rewriting, and the hand edits you record inside other authors' mods, checked again after every update.

## Known fixes first

When Concord finds a problem that a fix mod is made for, it names that fix **before anything else**.

![concord crashes on 31 crash logs: four known fixes named first with their Nexus links, then the crashes grouped by address](docs/images/shot1_crashes.png)

What the list covers: the signatures of **56 known crashes and problems**, and the 10 fix mods made for them, each with its author, its page and where the signature comes from (the fix's own page, its write-up or its ini). An offset given for one game build only matches a crash log from that build.

- [Crash Fix Compendium](https://www.nexusmods.com/skyrimspecialedition/mods/198155) by Yuof: 26 crashes, from its own write-ups.
- [Chicken Soup](https://www.nexusmods.com/skyrimspecialedition/mods/198862) by Asciim0v: 22 crashes, the address per game version from its page and its ini.
- [Havok Solver Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/194392) by Zzyxzz, [Water Collision Crash Fix NG](https://www.nexusmods.com/skyrimspecialedition/mods/190886) by Monitor221hz, [BGSWaterCollision - CrashFix](https://www.nexusmods.com/skyrimspecialedition/mods/181562) by Tesfantom (the two water fixes: use one, not both), [Keyboard Offset Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/187246) by Ormcloakstay, and [Address Library for SKSE Plugins](https://www.nexusmods.com/skyrimspecialedition/mods/32444) by meh321 (named when a plugin needs it and the file for your game build is missing).
- Three by Concord's author, and the answer says so plainly: [Door Path Null Cell Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203747) (crashes at SkyrimSE.exe+01B4D9F with TeleportDoorSearch on the stack), [Papyrus Long String Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203904) (crashes at SkyrimSE.exe+14AA7ED, and saves holding a Papyrus string of 4096+ bytes) and [FaceMorphLock Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203632) (a face-morph freeze writes no crash log, so it is listed but not matched automatically).

Crash triage, the session report, the save report and the SKSE plugin check name a matching fix first. The list is a plain file (rules\knownfixes.json): a mod author can add their own fix's signature in a private rules pack, or send it to us for the shipped list. Beyond that list, Concord passes on LOOT's own masterlist messages (requirements, incompatibilities, dirty edits) and names retired Nexus files and missing requirements.

## Before and after

**"My game keeps crashing."** Before: you read Crash Logger logs line by line. With Concord: **concord crashes** took our 31 crash logs (2 of them could not be read) and gave back 14 different crashes, 4 with a known fix named first, each one placed in a mod, the game, or Windows and its drivers. It took 9 to 15 seconds.

**"Which of my plugins are broken?"** Before: xEdit, one plugin at a time. With Concord: **concord hccheck** ran houseCARL's check over all 3,688 plugins and found 390 broken references, 28,638 script properties nothing fills, 4,618 faces whose head mesh and skin tint come from different mods, and 8,792 NPCs with no baked face. Rerun after a change, it only sweeps what changed.

![concord hccheck over 3,688 plugins: 390 broken references, 28,638 script properties nothing fills, 4,618 mixed faces, 8,792 NPCs with no baked face](docs/images/shot3_hccheck.png)

**"Which mod wins this file?"** **concord which** shows the winner and the whole override chain, loose files and archives alike. On our list, MCM Bridge's SKI_ConfigBase beats the one inside SkyUI's archive, exactly as MCM Bridge needs.

![concord which shows the mod that wins each of four files and what it overrides; concord dlls checks 477 SKSE plugins](docs/images/shot2_which_dlls.png)

**"Where is this setting really set?"** **concord settings find** searches one name across the game INIs, mod configs, MCM Helper, SkyUI menus, StorageUtil JSON and the game's GMSTs and globals, and names the value that wins and the file it comes from.

**"Ask in plain words."** In Claude Code: "My game crashed a few times this week, check the logs with Concord." Claude calls Concord's tool, reads the answer, and tells you which fix to install.

![Claude Code asks Concord about 31 crash logs and answers: 14 different crashes, 4 of them with a fix you can install](docs/images/shot4_claude_code.png)

## Everything it does

Every name in bold is a real command in 0.2.0. On the command line it is **concord NAME**; in Claude Code it is part of one of ten grouped MCP tools.

![Everything Concord 0.2.0 does, in ten groups](docs/images/shot0_features.png)

**See everything**

- **inventory, deps, extract**: the Data folder exactly as MO2 presents it, three fingerprints per mod, masters and script links, and a per-mod catalog of configs, MCM menus, SkyrimNet content, animations, distributor files and DLL headers.
- **records**: quests, dialogue and attachments through houseCARL. **menus**: every SkyUI MCM menu, decompiled.
- **which**: who wins any file, with the whole chain. **which --conflicts**: only the copies that really differ (identical copies are no conflict).
- **settings find**: one setting everywhere it lives, with the winner. **keys**: one config file's keys and comments. **deadkeys**: settings keys nothing reads.
- **refs**: who references a script, mod event, settings key, plugin or form. **pex**: compiled scripts read back. **strings**: the menu labels inside a mod's SKSE DLLs.
- **hotkeys**: every key binding the menus and configs show, the clash candidates and the free keys (on our list: 108 bindings on 79 keys, 16 keys bound by more than one mod).
- **dlls**: will each SKSE plugin load on your game and SKSE build, judged by SKSE's own rules (on ours: 477 plugins, all fine). **hooks**: which DLLs patch the same Address Library id.
- **patches local, pool, fomod**: the patch you already have. A plugin that masters both mods, active, installed but switched off, or in another MO2 list on your PC; a download you never installed whose plugin would install now; an installer option the FOMOD itself recommends for your active plugins that you did not take. Every hit is a candidate, not a fix, and what was not searched is listed. (from SkySteward by Piranha91)
- **patches search, candidates**: a patch for two mods on the Nexus pages Concord holds (each mod's page and the patch collections you name), with every call and answer kept, every archive listing or page it could not read listed, and whether "no patch" may be said at all. One record per pair joins those finds with the ones already on your PC; each stays a candidate, not a fix, until a named check verifies or rejects it. (from SkySteward by Piranha91)
- **nexus find-file, nexus dependents** (also `patches wham search-files | dependents`): which Nexus archives hold a file with this exact name (a patch buried in a collection), and which Nexus pages declare that they need a mod. Concord asks Nexus itself, keyless, a few requests 3 seconds apart; nothing else to install (the method of WHAM nexus-api-tool by Cecell). In the window: Patch search, Ask Nexus, and "Who needs this mod" on a page row. Each answer is saved in the workspace with its date and Nexus's raw replies; every match is a candidate page to read, not a patch, and what was not covered is listed. Offline (Internet = Never) nothing is asked and the answer saved before is shown with its date. `--use-wham-exe` runs WHAM's own program instead, to compare. (The saved record and its handoff to patch search: from SkySteward by Piranha91)
- **patches age, review**: which of your patches were uploaded before the master upload you have, by the exact Nexus upload that holds each plugin (a file inside a patch collection, not the page's last update); one pair then compared record by record with Concord's own reader and field by field by houseCARL, against the earlier master staged outside MO2. A date is a reason to check, not proof; Concord downloads nothing, it names the exact file to fetch. (from SkySteward by Piranha91)
- **patches track, capture, compare, review, stash, order**: patch tracking. Name the patches you care about; Concord reads, through houseCARL, what each one carries and every record it shares with the plugins it patches, and keeps that as an observation. After an update or a reorder, a new observation is compared with the one you last reviewed: which of the patch's changes the master's update now overrides or undoes, which records newly disagree outside the patch, which winners moved. Only your explicit review moves the baseline. Plugin groups can be saved and checked against a later order (nothing is moved). HappyCRappy's snapshots and LoadOrderStash files can be imported. (from SkySteward by Piranha91)
- **catalog**: Nexus pages kept on disk with their whole file lists (old and removed files too), archive listings and what changed since, searched offline; Nexus is asked only when you add or refresh a page, never while Concord is offline. (from SkySteward by Piranha91)
- **author prepare, verify**: quote-checked author advice. An AI's reading of a mod page, where every quote is checked word for word against the saved page and the order advice and clashes are checked against your profile; pages that were not read are named. (from SkySteward by Piranha91)
- **loot**: LOOT's masterlist against your list, without starting LOOT. **nexus**: per mod, whether your installed file is still live or retired, page status, missing requirements.
- **hccheck**: houseCARL's check over every plugin: dangling references, missing masters, unreadable records, unbound script properties, dark faces, and with --dialogue the mod quests' dialogue wiring.
- **assets**: the winning-asset budget (texture formats and sizes, a VRAM estimate, loose versus archived). **audio**: sound files the game may not play. **report**: early problems, in-game menus, config file roles, and the game INIs as the engine resolves them.

**Remember everything**

- **ledger**: an append-only record of every change (deploys, updates, settings, MO2 changes, reverts), with import from your notes, MO2's backups and backup folders.
- **installs show, gaps, choices, join**: installation history recorded by Concord Capture, an optional MO2 plugin (not in this download yet: it comes later as its own file; its source is in the companion-mo2 folder on GitHub): each archive's hash, version and Nexus ids, install, merge or replace, and the FOMOD choices; gaps names the mod folders the history does not account for, and join puts the installs into the ledger. Capture never goes online. (from SkySteward by Piranha91)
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

![concord release check on the Concord 0.2.0 zips, and concord hooks naming another DLL that patches the same address](docs/images/shot5_authors.png)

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

![A plain text page picture made with concord release art](docs/images/release-art-example.png)

*Made with concord release art.*
Since 0.1.1 it also draws designed cards: a mark drawn by code with its nodes named (**--mark**, **--node**), or your own logo (**--logo**), beside the text.

![Concord's card: its mark with the tools around it](docs/images/release-art-designed.png)

*Concord's own card, made with concord release art --mark.*

## Built for big lists

Measured on our list when it had 4,222 mods (3,688 plugins), first run: extract about 4.5 minutes, records about 1.5, the plugin check 7 to 10 minutes, menus about 2. After that, an unchanged list is read again in under a minute and its plugin check takes 40 to 90 seconds, crash triage takes 9 to 15, and lookups like which, pex and strings take seconds. Every code step costs no AI. A full AI pass over a list this size, for mapping, rankings and settings, is estimated at 1.2 to 2.9 million tokens, and Concord shows the estimate before the expensive steps.

## Works with

**Needed**

- [Mod Organizer 2](https://www.nexusmods.com/skyrimspecialedition/mods/6194): Concord reads your MO2 instance and profile.
- [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64), not included.

**Recommended, not required**

- [houseCARL](https://www.nexusmods.com/skyrimspecialedition/mods/181738) with its MCP server: plugin records, the plugin check, MCM menu decompiling. Crashes, SKSE plugins, saves, logs, which mod wins, updates and the Nexus facts run without it.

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
- [MCM Bridge](https://github.com/Wuerfelhusten/MCM-Bridge) by Wuerfel, with Concord Companion (the optional file below): live MCM reading and setting. Its Nexus page is hidden at the moment (December 2026), so for now this is only for people who already have MCM Bridge.
- [BlackBox](https://www.nexusmods.com/skyrimspecialedition/mods/201449), [The Watcher](https://www.nexusmods.com/skyrimspecialedition/mods/193387) and [Lean Crash Helper NG](https://www.nexusmods.com/skyrimspecialedition/mods/203613): freezes, stalls, slow loading screens and a plain explanation of each crash; Concord reads their reports, one row per event.
- [LOOT](https://loot.github.io/): its masterlist warnings, read without starting LOOT.
- The Papyrus compiler (Creation Kit): compiles the bridges and the Chronicle.
- [claude-skills](https://github.com/alirezarezvani/claude-skills) by alirezarezvani (MIT): we use its session-review skills (agent-run-forensics, memory-review, skill-retro) beside Concord to check what an AI session really did. Not bundled; credited here.
- [SkySteward](https://github.com/Piranha91/SkySteward) by Piranha91 (also the author of SynthEBD): Concord's patch finding (patches you already have, in disabled mods, other lists, downloads and skipped installer options), its patch search records, the WHAM adapter, patch age checks, patch tracking (adapted from HappyCRappy, by the same author), the Nexus page catalogue (`concord catalog`: pages kept on disk with their whole file lists, archive listings and change history, searched offline), installation history (Concord Capture and `concord installs`) and quote-checked author advice (`concord author`: an AI's reading of a mod page, every quote checked word for word against the saved page, order advice and clashes checked against your profile) are ported from SkySteward with permission; Piranha91 is co-author of those parts (GPL-3.0).
- [7-Zip](https://www.7-zip.org/): `concord patches pool` and `fomod` read your downloaded archives with it, and `patches review prepare` takes the earlier master out of its archive. Not bundled (`concord tools set 7z PATH` when it is not in its install folder).
- [WHAM nexus-api-tool](https://github.com/cecell/wham-nexus-api-tool) by Cecell (GPL-3.0): Concord's two Nexus lookups (`concord nexus find-file`, `concord nexus dependents`, the window's Ask Nexus) are ported from its `search-files` and `dependents` (the same keyless GraphQL queries, paging and pace), with credit to Cecell. WHAM's own program is not bundled and not needed; `concord patches wham --use-wham-exe` still runs it, if you installed it, to compare answers.
- [Remember Installation Choices](https://www.nexusmods.com/skyrimspecialedition/mods/140678) by miere: Concord Capture records the FOMOD choices it saves, and `concord installs import-ric` reads its saves. Optional; not bundled.

**concord setup** shows what you have and what each piece adds.

## Compatibility

**Nothing to sort, nothing to patch.** Concord runs outside the game and only reads your list: it never edits an existing mod, plugin or save (see Safety). The real limits:

- **Windows only** (10 or 11, x64). Release art and the Companion use Windows APIs.
- **Mod Organizer 2 only.** Concord reads MO2's instance, profiles and file overrides; Vortex and other mod managers are not supported.
- **Game versions:** Skyrim Special Edition and Anniversary Edition 1.5.97, 1.6.x and 1.7.x, read by the same rules (each build's Address Library file, SKSE's loading rules, known-fix offsets per build). Built and tested on 1.7.104 with SKSE 2.3.1; the others are less tested. Skyrim VR is not tested.
- **houseCARL** reads only the profile MO2 has selected: select yours before records and menus.
- **SkyrimNet:** the audits, bridges and the Chronicle only matter if you run SkyrimNet; everything else works without it.
- **Concord Companion** (optional): what it needs, and that it does not go together with MCM Unlocked, is under Concord Companion below. It has run on 1.7.104 only.

## How it is tested

- Two months of development, since October 2026; the changelog lists every version.
- 934 automated tests on the 0.2.0 build (846 for Concord, 88 for the window), plus the window's page tests and end-to-end runs of the real window. Before the first release, harnesses drove the MCP server end to end: 60 tools and 52 calls with 0 problems, 261 grouped-tool checks with 0 problems, and every MCP form the skills use, called for real.
- Built against our real list of over 4,200 mods, not a sample. Its own crash logs, plugins and saves found the bugs that became our three fixes.
- The first release zip was installed fresh, as a new user would, and run end to end before upload.

## 2-minute quickstart

Needs: Windows 10/11 x64, the .NET 10 Runtime (x64), MO2 with SKSE. houseCARL is recommended, not required (for
records, menus and `hccheck`; tested with 2.2.3). Claude Code, or any other AI app, is optional: without one, skip steps 3 and 4, and
unzip houseCARL (and ReSaver++, if you want save checks), each into its own folder inside Concord's `tools` folder
(step 2b). No Windows settings.

1. Unzip `Concord-<version>.zip` and drag the `Concord` folder inside wherever you like, e.g. `C:\Tools\Concord`. It is not an MO2 mod.
2. Check it runs: `C:\Tools\Concord\concord.exe help`
   - 2b. Without an AI app: download [houseCARL](https://www.nexusmods.com/skyrimspecialedition/mods/181738) and unzip
     it into its own folder inside `C:\Tools\Concord\tools\`, e.g. `tools\houseCARL\`; the same for
     [ReSaver++](https://www.nexusmods.com/skyrimspecialedition/mods/196293) into `tools\ReSaver++\`. One folder per
     tool, so their files never overwrite each other. `concord tools` shows what was found.
3. AI users only: register the MCP server: `claude mcp add concord -- C:\Tools\Concord\concord.exe mcp`
4. AI users only: add the Claude Code plugin from `plugin\` (the code-only skills: `concord`, `concord-diagnose`, `concord-inspect`,
   `concord-update` and three mod-work skills; manifest `plugin\.claude-plugin\plugin.json`, name `concord`). The MCP
   server must be registered as `concord`. See Claude Code's own documentation for adding a local plugin.
5. Point it at the profile you play: `concord init --instance "<folder with ModOrganizer.ini>" --profile "<profile>"`
6. `concord setup` lists what is installed and what is missing (`init` runs it once too).
7. `concord extract`; then select the same profile in MO2 and run `concord records` and `concord hccheck` (houseCARL
   reads the profile MO2 has selected).
8. Optional, for live MCM menus: install the Concord Companion archive through MO2 where MCM Bridge hosts your MCMs.
   It is its own download, `ConcordCompanion-<version>.zip`, on every site: an asset of the GitHub release, the
   optional file "Concord Companion" on Nexus and Dwemer. (See the README.md inside that archive: SKSE, Address
   Library, MCM Bridge with FLICK or SKSE Menu Framework, MCM Helper; never with MCM Unlocked, never on a save made without MCM Bridge), load a save, then `concord live status`.

In Claude Code the same commands are MCP tools (`concord_workspace`, `concord_scan`, `concord_map`, ...), each with
`action=` as the command line writes it. Just ask.

## Requirements

- Windows 10 or 11, x64.
- **.NET 10 Runtime** (x64) - not included; get it from Microsoft: <https://dotnet.microsoft.com/download/dotnet/10.0>
  (".NET Runtime 10.0", x64 installer). Check with `dotnet --list-runtimes`.
- Mod Organizer 2 with Skyrim Special Edition / Anniversary Edition and SKSE (tested: MO2 2.5.2, game 1.7.104,
  SKSE 2.3.1).
- **houseCARL**, recommended, not required (tested with 2.2.3; `concord setup` warns on another release). Concord starts `housecarl-mcp.exe`
  itself and reads plugin records, decompiles MCM menus and builds plugins through it; no AI app sits in between.
  houseCARL reads only the profile MO2 has selected, so select your workspace's profile in MO2 before
  `concord records` and `concord menus`. Concord looks for `housecarl-mcp.exe` in this order: a path you set with
  `concord tools set housecarl <path>`; Concord's own `tools` folder (up to three folders down, so a zip unpacked into
  its own folder works); a `houseCARL` folder next to Concord's folder; Claude Code's config (user or project scope,
  `CLAUDE_CONFIG_DIR` too) or its skill / plugin install; Codex's `config.toml` (`[mcp_servers.housecarl]`, read only)
  or houseCARL's Codex install. `concord setup` and `concord tools` say where it was found. When Concord starts
  houseCARL it gives it the workspace's MO2 instance, so a houseCARL that was never set up by an AI app reads the
  right list; one that has its own MO2 setting keeps it, and `concord setup` warns when that is another instance.
  - **Without Claude Code or any AI app:** download houseCARL from its
    [Nexus page](https://www.nexusmods.com/skyrimspecialedition/mods/181738) and unzip it into its own folder
    inside Concord's `tools` folder: `C:\Tools\Concord\tools\houseCARL\`. That is all: no Windows settings. If you keep it somewhere
    else, tell Concord once: `concord tools set housecarl "D:\Games\houseCARL"` (the folder or `housecarl-mcp.exe`).
    Or let Concord unpack the download for you: `concord tools install "houseCARL-2.2.3.zip"` (zip, 7z or rar; it
    only unpacks, checks that `housecarl-mcp.exe` is inside and that nothing lands outside `tools\houseCARL\`).
  - Fallback only (scripts, or comparing two houseCARL releases): the environment variable `CONCORD_HOUSECARL` (the
    full path of `housecarl-mcp.exe`) still works and, while set, wins over every place above.

  - **Needs houseCARL:** `records`, `menus`, `hccheck` and what is built on records (maps, `deliver build`, bridge
    and Chronicle builds). **Runs without it:** `init`, `setup`, `inventory`, `deps`, `extract`, `nexus`, `dlls`,
    `papyrus`, `crashes`, `loot`, `which`, `strings`, `session`, `saves`, `ledger`, `updates` and the other code-only
    checks. Without houseCARL the Nexus facts come from Concord's own keyless request to Nexus; only pages with very
    long file lists wait for houseCARL to be checked file by file. A part that needs houseCARL says so, with its page.
- The window (`ConcordDesktop.exe`), optional: also needs the **.NET 10 Desktop Runtime** and the **Microsoft Edge
  WebView2 Runtime** (it comes with Windows 11). Without them the window does not start, and says (or Windows says)
  what is missing with a link; your AI app and the command line work without them.
- Claude Code (or another MCP client), optional: only for the AI steps (the "yes" rows under First run) and the
  plugin's skills. Every other command runs from the command line alone.
- Optional (each enables more, `concord setup` lists them): SkyrimNet, the Papyrus compiler and sources, Creation Kit,
  MCM Memory, MCM Recorder, MCM Bridge + Concord Companion, DevBench, LOOT (its masterlist), Crash Logger, ffmpeg.
  Standalone tools among them (ReSaver++ for `concord saves`, ffmpeg, Papyrus Pitfalls) are found the same way as
  houseCARL: unzip each into its own folder inside Concord's `tools` folder (`tools\ReSaver++\`, `tools\ffmpeg\`),
  or `concord tools set <name> <path>`. Mods you install through
  MO2 (DevBench, SkyLink, Concord Companion, the MCM tools) stay in MO2: Concord finds them through your profile.

## Installation

1. Unzip the release (`Concord-<version>.zip`, the one download) and drag the `Concord` folder inside wherever you like, e.g. `C:\Tools\Concord`.
   It holds everything: `concord.exe` (the command line and the MCP server), `plugin\` (the Claude Code plugin and
   skills), `ConcordDesktop.exe` (the optional window, see `README-Desktop.txt`). The optional Concord Companion is a
   separate download (see Concord Companion below).
2. Check it runs: `C:\Tools\Concord\concord.exe help`, or start `ConcordDesktop.exe`: its setup adds Concord to Claude Code
   with one click (other AI apps get the lines to copy); steps 3 and 4 below are the same by hand.
3. AI users only: register the MCP server in Claude Code:
   `claude mcp add concord -- C:\Tools\Concord\concord.exe mcp`
4. AI users only: add the Claude Code plugin in `plugin\` (the code-only skills; no agents) - see Claude Code's
   plugin documentation for adding a local plugin, and `plugin\README.md` for what it needs (the MCP server must be
   named `concord`). After a new `concord.exe`, reconnect the server in Claude Code (`/mcp`).

Other MCP clients (stdio transport): command `C:\Tools\Concord\concord.exe`, argument `mcp`. A typical JSON entry:

    { "mcpServers": { "concord": { "command": "C:\\Tools\\Concord\\concord.exe", "args": ["mcp"] } } }

The server offers ten grouped tools (`concord_workspace`, `concord_scan`, `concord_map`, ...); each takes `action=` the
way the command line writes the command, and `action=help topic=X` explains one.

To build from source instead: `dotnet build Concord.sln -c Release`, then `.\publish.ps1` (PowerShell) writes `dist\`;
`.\publish.ps1 -Package` also writes the one release zip (with the window) to `release\`. Tests: `dotnet run --project tests\Concord.Tests`.

Updating: close the window and your AI app first (its MCP server runs `concord.exe`). In your old Concord folder delete
`plugin\` and, if it is there, `companion\` (0.1.x kept helpers there that 0.2.0 no longer has). Then open the new zip's
`Concord` folder and copy everything in it into your old folder, replacing the files; `concord.exe` must stay where it
was, because your AI app starts it from there.
Your workspaces and the tools you unzipped into `tools\` stay. Update the Companion through MO2 to the same version.

Uninstalling: `concord connect claude-code --undo --yes` and `concord connect claude-code --part plugin --undo --yes`
(and `concord connect codex --undo --yes` if you added Codex), or by hand `claude mcp remove concord` and remove the
plugin in Claude Code; then delete the folder, and remove the
Companion in MO2 like any mod. What Concord wrote outside its folder stays until you delete it: each workspace (by
default in your MO2 instance folder, under `Concord\<profile>`: the index, the ledger and your decisions),
`%LOCALAPPDATA%\Concord` (the last workspace used, the tool paths you set and the last error), and whatever you had
it make on your yes (a copy of your profile, patch mods, cleaned save copies).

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
minutes). The first run of the long steps on our list when it had 4,222 mods (3,688 plugins): `extract` about 4.5 minutes, `records`
about 1.5, `hccheck` 7 to 10 (later runs reuse what did not change), `menus` about 2; `init` and `setup` about 10
seconds; the lookups (`which`, `pex`, `strings`, `status`) a few seconds or less, `crashes` 9 to 15 seconds. The AI steps, measured or estimated on that list: the naming pass about 0.6M tokens; rankings about
0.15-0.35M (code ranks cooperative and one-candidate jobs itself and proposes clear leaders); settings about 0.3-0.5M
(code decides first; Claude reads a compact queue and writes only the exceptions); questions and the SkyrimNet audit
a few hundred thousand; bridges and the Chronicle 0.1-1.1M, by how many story mods the list has (code drafts their
facts). A full first run is roughly 1.2-2.9M tokens and about 4.5-16 hours of Claude's work - 3-8.5 hours of waiting
with parallel workers, which cost 10-20k tokens each on top; Concord shows an estimate
before the expensive steps
(`concord map status --estimate`, `map draft`, `decide queue --all`).

## Safety

- Concord writes into its workspace (`<instance>\Concord\<profile>` by default, so inside your MO2 instance folder).
  These commands touch MO2 or the game: `deliver install`, `bridge install`, `chronicle install` and `chronicle compact
  put` (a profile and mods Concord made), `mo2 begin / end / rollback` (a lock file in the instance; rollback puts the
  played profile's three list files back as `begin` saved them), `live status / dump / apply` (talk to the running
  game through the Companion; only `apply --write` sets options) and `perf on` (process priority while the game runs).
  Installs and rollback refuse while MO2 or the game runs, and back up first.
- Concord works on the list you play and writes it only when you ask for `mo2 rollback`. When you want its settings
  applied, `deliver install --to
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

- Concord's checks run on this PC. The only thing it sends is the Nexus lookups, keyless: your mods' Nexus
  numbers (for a mod with a very long file list, also the numbers of the files you installed), the numbers of saved
  pages and their files, the file name or mod number you ask about, and a tool download's MD5 (Compare with Nexus, when
  you install a tool). No user name, path or profile is sent. The window asks first (Settings > Internet). On the command
  line and through an AI app they run with `extract`, `nexus`, `updates plan`, `upstream check`,
  `patches search` and `catalog add / refresh` unless Internet is Never in the window, or you pass `--offline` or set
  `CONCORD_OFFLINE=1`. They go through houseCARL's keyless lookups (or, without
  houseCARL, Concord's own keyless request to the same Nexus GraphQL address);
  the AI steps go through the MCP client you choose, which sees the tool answers you ask for.
- Workspaces hold paths and mod names from your machine. Check what you share before you post a workspace file or a
  report.

## Concord Companion (optional, a separate download)

Where to get it: `ConcordCompanion-<version>.zip` is its own download on every site, never inside the Concord zip:
an asset of the GitHub release, and the optional file "Concord Companion" on the Files tab on Nexus and Dwemer.

`ConcordCompanion-<version>.zip` is an SKSE plugin, installed through MO2 like a mod, that lets Concord read and set
MCM options in the running game through MCM Bridge. It needs SKSE, Address Library, MCM Bridge (1.1.0 or 1.2.0) as the
MCM host with FLICK or SKSE Menu Framework and MCM Helper, and Concord of the same version. Not together with MCM
Unlocked. MCM Bridge replaces SkyUI's menu scripts, so use the Companion where MCM Bridge already hosts your MCMs and
never load a save made without MCM Bridge. MCM Bridge's Nexus page is hidden at the moment (December 2026): without a
copy you already have, skip the Companion. Details: the README.md inside the Companion archive.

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
- `THIRD-PARTY-NOTICES.md` - the licenses of the libraries the release ships (LZ4, xxHash, Tomlyn, YamlDotNet,
  SharpCompress, the Microsoft Edge WebView2 SDK, and
  the Companion's CommonLibSSE NG, MCM Bridge header, spdlog, fmt, nlohmann-json, DirectXTK, DirectXMath, rapidcsv,
  Xbyak).
- The README.md inside the Concord Companion archive - the SKSE plugin for live MCM reading and setting.
