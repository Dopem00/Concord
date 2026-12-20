# Changelog

## 0.1.1 - 20 Dec 2026

### Community known fixes (lane knownfixes1220, completed by concordpublish1220)

- **53 community fixes in `rules\knownfixes.json`**, each with its author, Nexus page and the source of its signature:
  Crash Fix Compendium by Yuof (26 crashes, from its own write-ups' Crash Logger lines), Chicken Soup by Asciim0v
  (22 crashes, the address per game version from its page and its own chickensoup.ini), Havok Solver Crash Fix by
  Zzyxzz, Water Collision Crash Fix NG by Monitor221hz, BGSWaterCollision - CrashFix by Tesfantom (the two water fixes
  say "use one, not both"), Keyboard Offset Crash Fix by Ormcloakstay, and Address Library for SKSE Plugins by meh321.
  A fix whose page gives no checkable signature is left out.
- **Offsets of one game build:** a `crash` entry may be `{at, runtime}`; it matches only a crash log written on that build
  (the log's `Skyrim SSE v1.7.104` / `SkyrimSE v1.6.1170` / `Skyrim VR` line), so a 1.6.1170 offset never names a fix for
  another function at the same offset on 1.7.104. `stack` and `stack_all` search the whole log (call stack, registers,
  objects, plugin list), not only the stack: `stack_all` is text that must all be in the log, so Crash Fix Compendium's
  SmoothCam entry (`SmoothCam\.dll`) means "SmoothCam is installed".
- Water Collision Crash Fix NG's two offsets match on 1.6.1170 only: its page gives them for AE and names AE as 1.6.1170
  (SE 1.5.97, VR and 1.7 are supported, with no offsets given).
- Crash Fix Compendium: UnequipWalk's fourth fault site (+015F0D8 in IsWorn) and StaleItemRows' second form (a call into
  freed memory with +015502D next on the stack). Chicken Soup: five more crashes from its chickensoup.ini
  (bOldConsoleCommandCall, bSpellListInSave, bPhysicsBodyWithoutShape, bScriptSaveCount, and bMeshWithoutData, which is
  off by default) and bMissingBaseObject's 1.6.640 address.
- **More answers name known fixes first:** `dlls` (and verify, from the last plugin check) names Address Library when a
  plugin needs it and the database file for the game build is in no enabled mod (`dll` patterns over the check's lines);
  `papyrus` (`papyrus` patterns over the error groups); `loot` passes LOOT's own fix suggestions through (a masterlist
  message or requirement that links a page, "by LOOT's masterlist"); `session` names a crash's fix before anything else
  in session.md and on screen. Same `KNOWN FIX: name by author (page) - what` line everywhere.
- Tests: every new matcher, the three fixes sharing one address told apart by their frames, and signatures from real
  crash logs (a 1.6.1170 NPC-enable crash and a broken xWMA sound name Chicken Soup; a GPU driver crash names nothing).

### Crash logs

- **Trainwreck logs too:** `crashes`, `session` and the preflight read Trainwreck's `<time>.log` in `SKSE\Crashlogs`
  beside Crash Logger's `crash-<time>.log`: its `SkyrimSE v...` line, its frames and the instruction under frame 0, its
  SCRIPT EXTENDER PLUGINS list, and the time from the file name. `crashes --dir` reads a folder and its Crashlogs subfolder.
- **A crash at an address in no module** (a bad code pointer was called) counted as unreadable; it is now placed at the
  first call-stack frame that names a module, and its instruction line says so.
- `session` matched crash families against an empty call stack on current Crash Logger logs (it looked for "PROBABLE
  CALL STACK" only); it reads "CALL STACK (...)" too.

### Crash and hang recorders (lane crashread1220)

- **The recorders at their current versions:** `crashes` and `session` read BlackBox 1.9's session journals
  (`Session_*.log`: stalls, a stall that never resumed as a hang, slow loading screens, VRAM and RAM warnings, a session
  that did not end cleanly, with its last exception) and `LastSession.txt`; The Watcher v17's `events_*.log`,
  `SessionHistory.txt` (CRASHED / FROZE), `LastSession.txt` (with the modules of the access violations it ran through) and
  `status.json` while it reports a stall, plus where each capture happened; and Lean Crash Helper NG's pages
  (`crash-<time>.html` beside Crash Logger's log: its short explanation, what it points to, what changed just before)
  and its hooks list (the DLLs that hook the game functions on the crash path).
- **One event, one row:** the same crash, freeze, stall or loading screen seen by several recorders is one row, the
  richest report first and the others named in `also:`. Crash Logger's and Trainwreck's logs are partners of a
  recorder's crash, never rows of their own (they have their own section).
- `crashes` shows Lean Crash Helper NG's explanation with each crash group (also for a log no group takes); `session`
  shows it under the crash line. `hooks` lists Lean Crash Helper NG's hooks as applied sites.

### Release kit

- **`release art` designed cards:** `--mark` draws a mark by code (a gold ring around a dot, an orbit of nodes labelled
  with `--node`, up to 8) beside the text on a navy gradient and also writes the mark alone at 512x512; `--logo FILE`
  puts your own PNG or JPEG logo there instead; `--footer TEXT` adds a band along the bottom. Without them the cards stay
  plain text on black. Concord's own page pictures can now be drawn by Concord itself.

### Concord Companion

- Built as 0.1.1 (its version follows Concord's). CMakeLists.txt no longer names the author's folders: CommonLibVR comes
  from `-DCOMMONLIB_PATH`, the `COMMONLIB_PATH` or `CONCORD_BUILD_ROOT` environment variable, or a `Build` folder beside
  the repository. Its README says where to use it: where MCM Bridge already hosts your MCMs (it writes MCM options only
  on `concord live apply FILE --write`, after your yes).

## 0.1.0 - 20 Dec 2026

The first version: every stage of the pipeline (S0-S12), a command line and an MCP server for Claude Code, and the
Claude Code plugin. Tested on two modlists (593 and 4,217 mods) on one machine; delivery, the generated bridges and
the Chronicle have been built and checked offline, but not yet played in a game by anyone but the author.

### Stages

- **S0 setup** - workspace per MO2 profile; preflight of the required and optional tools; setup questions.
- **S1 inventory and health** - the virtual Data folder as MO2 presents it, three fingerprints per mod (own,
  effective, basis), changes since the last run; masters, script links, mod events; LOOT's masterlist without starting
  LOOT; SKSE plugins judged by SKSE's own loading rules (SE-era plugins on AE, the 2.3.1 Address Library rule) and
  script natives no loaded DLL provides; Nexus facts through houseCARL's keyless tools.
- **S2 extraction** - per-mod catalogs (config keys, MCM menus, SkyrimNet content, animations, distributor files,
  script events, DLL headers); plugin records through houseCARL; MCM menus decompiled; config file roles, game INIs as
  the engine resolves them, in-game menus.
- **S3 feature maps** - tiers (deep / light / code / auto); dossiers; control tables read from bytecode (settings,
  random rolls with their chance and switches, actions, states); the job scan; maps written by code; the naming pass
  (code cuts groups, Claude names features); map carrying across updates; the map library and the decision library.
- **S4 ranking** - ranking facts and code scores (integration, SkyrimNet, stability, maintenance, performance).
- **S5 questionnaire** - only the questions this list raises.
- **S6 settings** - settings sheets with live and your own values; the hotkey table; decisions by code (your values,
  logging, technical mods, proven job switches, rule B11 chatter, untouched defaults), the rest by Claude.
- **S7 delivery** - MCM Memory, MCM Recorder, config patches and a manual list, built in staging, installed into a new
  profile; Concord Companion for live MCM reading and setting through MCM Bridge.
- **S8 SkyrimNet** - layers, prompts, actions, triggers, awareness, usage, world rules; SkyrimNet 0.28 turn-taking
  (`skyrimnet turns`): settings it no longer reads, prompt overrides that drop the `speech_turn` block or a render of
  the base copy, scripts sending the reserved `_skyrimnet` event-data key, Conversation.yaml values and help; bridges
  warn on more than one reacting `tell` per action.
- **S9 bridges** and **S10 Chronicle** - specs and catalogue checked, generated, compiled and packaged.
- **S11 verify** - packages against the profile, crash triage with verdicts, Papyrus log triage, sound file check,
  DevBench test plans.
- **S12 updates** - what changed since the accepted run, renames, the work list.

### A new user's first run: fixes from a fresh install of the release zip (20 Dec 2026, lane concordnewuser1220)

- `which --under PREFIX` with no match printed nothing (over MCP only "exit code 0"); it now says so, and that `under`
  is a folder (`skse/plugins`) unless it ends with `*` (`skse/plugins/po3*`).
- `hccheck`: a line when the sweep starts (plugins, parts, houseCARL processes), so a first run on a large list no
  longer shows nothing for minutes before the summary.
- `concord` skill: `CMD --help` works (the skill said never to use it); the tool table names `redo` under
  `concord_update` and `mo2` under `concord_release`, and says an action with a sub-command is written whole
  (`action="report configs"`). `concord-inspect`: what `under` takes.
- README: `CONCORD_WORKSPACE`; the first-run times of the long steps on a 4,222-mod list.
- Companion README: the behaviour notes as they stand now (no dated rounds that replace each other); the MCP form of
  `live`; how the build finds `build_plugin.ps1`. `tools\package-companion.ps1` takes `-BuildRoot` (or
  `CONCORD_BUILD_ROOT`, else a `Build` folder beside the repository) instead of a fixed path.

### One houseCARL process limit per hccheck run (20 Dec 2026, lane concordprocs1220)

- The reuse path runs its facegen, dialogue and changed-plugin sweeps at once, and the base game's call beside them.
  Before, each could start `Processes` houseCARL processes of its own (up to 9 and ~18 GB with the default 3). Now
  every process HcCheck starts takes a slot from one pool (`HcCheck.Slot`), so a run's processes together stay within
  `Processes` (DefaultFor: 3 on 16 cores / 64 GB). `CONCORD_HC_PROCS=n` still sets it. A slot goes back only after
  its process has closed. A sweep that fails stops waiting for a slot at once (its cancel token).
- A full sweep (`--force`, or everything changed) already ran as one sweep in parts, so it runs the same as before.
- Tests: 3 new ones in `HangTests` (three sweeps of three workers peak at 3; CONCORD_HC_PROCS=1 runs one at a time;
  a cancelled wait ends at once and a slot goes back once).

### houseCARL calls that hang or die, dialogue in seed parts (20 Dec 2026, lane concordhang1220)

- The cause of the six failed `hccheck --dialogue` runs on a large test profile: houseCARL's dialogue family costs
  ~4 s a seed on 3,688 plugins (20 seeds 138 s, 200 seeds 849 s), so one call over 8,224 seeds runs ~9 hours: past the 30-minute wall,
  or until its process died. The dialogue family had never finished on that list.
- A waiting call watches its houseCARL process: an exit, or no output and under 2 s of CPU time for 5 minutes
  (CONCORD_HC_STALL_S), fails at once instead of waiting out the wall; the message keeps houseCARL's last log lines.
- Such a call is asked once more on a fresh process (`HouseCarlClient.CallFresh`, used by every `RecordsToFile` call
  and every sweep part), then fails naming what was asked: the part, its first plugins or seeds and its list file.
- A sweep part that fails twice stops the other workers at once; the error is the part's own, not an
  AggregateException reported as a bug in Concord.
- Each part's wall follows its size: 10 minutes plus 50 for the whole list by plugin weight (CONCORD_HC_PART_MIN), plus
  20 s a dialogue seed.
- dialogue runs in contiguous seed parts (at least 200 seeds each) on every houseCARL process, joined in seed order
  (`HcCheck.JoinSeeds`); houseCARL reports dialogue seed by seed, so the joined file is one call's. A line up front says
  how long it should take.
- Tests HangTests.cs: a fake houseCARL (the test program with CONCORD_FAKE_HOUSECARL) that hangs, spins, exits or
  hangs once.

### Companion: menu values and their read-back (20 Dec 2026, lane concordmenu1220)

- `concord live dump`: a menu option's `value` is now its current index (with `value_text`, the item), not null. The
  index comes only from the menu's dialog, so with `--no-dialogs` `value` stays null and `value_detail` says the dump
  needs dialogs; the dump's totals line counts those menus. `shown` is the text the option shows, from MCM Bridge or,
  when Bridge gives none, the menu script's `_strValueBuf` (SkyUI's `$Category Icon Theme` had none in the 20 Dec test).
- `concord live apply --write`: a menu change is read back by requesting its dialog again and comparing the index, so a
  change that landed says `set` (it said `set_unverified`: the check compared the option's shown text with the item's
  text, and SkyUI shows a short name for a long item, or Bridge gives no text). `before` / `after` are indexes, with
  `after_text`; `set_unverified` keeps a `detail` (no index read back, or another one).
- Companion DLL change: rebuild and reinstall it (`tools\package-companion.ps1`); `live status` asks for it by source hash.

### hccheck reuse for facegen and dialogue (20 Dec 2026, lane concordfast1220)

- `hccheck --force` keys its answer too: the next run with nothing changed reuses it at once (before, a run after
  `--force` swept again, the base masters' check as well). The whole-run key now also covers the facegen and SkyPatcher
  files, the .pex files (scripts family) and the voice / script / .seq files (dialogue).
- facegen no longer runs over the whole list after a change. Its rows are kept
  (`cache\housecarl\hc_check_store_facegen.json`) with each plugin's content hash and the NPCs it carries (read from the
  plugin's NPC_ group, Formats\EspNpcs.cs). When only plugin contents changed, houseCARL is asked for the NPCs a changed
  plugin carries now or carried before (formids= inside the same plugins= scope) and the other rows are kept. A changed
  order or plugin list, a changed facegen / SkyPatcher file, or a RACE record in a changed plugin: the whole list again.
- dialogue rows are kept with their key (every plugin, the seeds, the voice / script / .seq files) and reused while it
  holds; any plugin change asks again for the whole list (a seed's conditions and links resolve into any plugin).
- A .pex change sweeps every plugin again for errors / scripts (it was not in the per-plugin key).
- Every sweep's file is assembled the same way, facegen rows in one order (record winner's, then defining master's
  load-order place, then local id). Reused, `--force` and parted runs give the same hccheck.json, whatever the
  process count. The "houseCARL counted N and listed M" note is gone: the total is the rows listed.
- Default houseCARL processes 3 (on a large test profile: 290 s against 304 s on 2 and 370 s on 1), fewer with under two cores or
  2 GB of memory per process; `CONCORD_HC_PROCS` still overrides it.

### Pre-release round: hccheck reuses unchanged plugins, Companion notices, launch copy (20 Dec 2026)

- `hccheck`: after a load-order change, a plugin is swept again for errors and scripts only when it or one of its
  masters (masters' masters too) changed; the others' rows are reused from the per-plugin store
  (`cache\housecarl\hc_check_store_errors_scripts.json`) and joined in list order like one whole sweep. facegen and
  dialogue still run over the whole list. `--force` sweeps every plugin and refills the store. Script (.pex) changes
  are not in the key, as for the whole-sweep reuse.
- The Companion archive carries NOTICE and THIRD-PARTY-NOTICES.md beside its README and LICENSE (five entries), so a
  standalone upload has its notices; `companion check` asks for them.
- NOTICE added; THIRD-PARTY-NOTICES.md names the Companion's libraries.
- README: 2-minute quickstart and three examples; privacy, Companion and known-limitations sections; the MCP tool names
  are the grouped ones. The Companion README no longer calls the DLL private.

### Build round 8: one-mod answers in seconds, plugin update report, MO2 and file safety (19 Dec 2026)

- **Speed (acceptance R2)**: `sheet MOD` reads only that mod's catalog and the catalogs that can change its rows (mods
  sharing a file with it, config-only mods whose files name it or its scripts mention, its settings folders, the menu
  of an MCM Helper file it ships), no record files, and skips SkyrimNet's settings when the sheet is not SkyrimNet's;
  the script-mention index is cached (cache\sheet-mentions.json, keyed by every mod's fingerprint and every winning
  script). TrueHUD on a 4,217-mod list: 42.5 s -> 3.9-4.7 s, the same sheet byte for byte. `bridge status` /
  `chronicle status` answer from the active plugins when every entry is not applicable: 28.1 s -> 0.6 s, 17.5 s -> 0.3 s.
- **plugin diff OLD NEW [--map CSV]** (new, read-only): an author's two plugin versions record by record and field by
  field (subrecords); with our compacted copy's FormID map, which records it needs and at which ids.
- **Counts that read apart (R4)**: dossier "menu options, headers and repeats included", controls "settings (dossier
  lines of every kind: N MCM, N config...)", sheet "rows (one per setting to decide...)".
- **cosave (R19)**: an id that is no four letters (0x424510A2) is looked for in the DLLs too; a block nobody claims
  says "unknown owner"; the summary names the largest block and its owner.
- **MO2 change window**: plugins.txt cut short is also an error when it does not end with a line break or ends in a
  cut name; an unknown last name is a warning; a drop of 100 ticked plugins or 10% of begin's count is an error
  (--accept when meant); an end accepted over errors says so in the ledger with the errors.
- **Files**: the conflicts report is written atomically; jsonl reads share the file and retry like JSON reads; a
  NullReferenceException is a bug, no longer "a damaged file".
- `concord_saves` is no longer marked read-only (saves clean writes a cleaned copy). `menus` says that a menu houseCARL
  cannot decompile keeps the options Concord's own compiled-code reading found. The release check's "->" console line
  is masked like the report. Companion README and plugin README name no local paths.

### Build round 7: release check masks its paths, the companion's label lines (19 Dec 2026)

- **release check** masks the checked paths and each finding's place and text too (report and console), so a path under
  the user folder or a zip member named after the account shows `<the account name>`. THIRD-PARTY-NOTICES counts as the
  NOTICE file.
- **companion dump** names each page whose labels were not read from the script (label_read, with the reason) and each
  ok page with real option slots still unlabelled (labels_empty, as the companion counts it).
- The writer note says "a Concord command" (this server's own inline call holds the same lock). ReSaver++ removes its
  save copy also when the run throws.

### Build round 6: review points, configured launch checks, known fixes' pages (19 Dec 2026)

- **release check** never prints what it searched for: the account name, a real name and an e-mail show by their kind
  (`<the account name>`, `<an identity name>`, `<an identity e-mail>`) in findings, contexts (UTF-16 too), paths and
  path prefixes; the terms line gives counts only.
- **MCP workspace guard** sees any writer, not only this server's jobs: another session's server, a CLI run or an inline
  call holds `state\.write.lock`, and its own line names it. `resources/read` goes through the same guard (concord://mod
  and plugin are refused during an extract; crash, ledger and session get the note). The note counts inside the answer's
  size limit.
- **houseCARL binding cache** also changes with the DLLs beside houseCARL's exe, `HouseCarl__Mo2InstanceDir`,
  `HOUSECARL_DATA_DIR` and the settings in that folder.
- **launch-check** runs configured commands (`rules\launch.json`, empty in public Concord; private packs add theirs):
  a non-zero exit fails unless it is a listed skip code.
- **Known fixes:** Papyrus Long String Fix has its page (1.1.0 adds SE 1.5.97 and VR); Door Path Null Cell Fix notes
  1.0.2 works beside Creation Engine Tweaks' door cache; FaceMorphLock Fix is listed (a freeze: no crash signature).
- **Smaller:** ReSaver++'s save copy is removed after its run (its report stays); saved MCP full outputs keep the newest
  40 per folder; `decide status` no longer counts a sheet without settings as fully decided.

### Build round 5: the 0.1.0 acceptance findings, launch check, saves list, pins, known fixes (19 Dec 2026)

- **Privacy (release blocker B1):** no person's name and no local path in the binaries. Ledger sources are
  user | reviewer | lead; a private pack's `user_names` / `reviewer_names` add names. SkyrimDiag's folder, the Papyrus
  Pitfalls folder and the companion DLL come from settings (CONCORD_SKYRIMDIAG, a pack's `skyrimdiag` / `pitfalls` /
  `companion_dll`). Builds are deterministic with source paths mapped (Directory.Build.props: no C:\ build path in a DLL
  or PDB). Private packs also load from %LOCALAPPDATA%\Concord\private; publish leaves rules\private out and adds
  LICENSE + THIRD-PARTY-NOTICES. `release check` on a published folder: 0 errors.
- **hooks** reads logs the running game holds open; a log it still cannot open makes the answer say PARTIAL with its
  name. `--id` / `--dll` views go to their own file (hooks-id30933.md), never over hooks.md; ids that 8+ unrelated DLLs
  name (common startup code) are left out of the weak leads.
- **ledger import:** an apostrophe inside a word is text (kryptopyr's), file names keep `&` (and `&amp;` reads as `&`);
  quotes stay left out on purpose (`".."`, said in the report). `ledger repair --notes FILE [--dry-run]` appends a
  correcting entry for each entry an older import damaged (append-only; `ledger show` shows the corrected text, marked).
- **inventory:** logs, runtime state files (SkySync.json, State.json, prompt_state.json, the SKSE Menu Framework window
  config) and a nested meta.ini change no mod; a progress line per quarter of the list. Mods that hold such files show as
  changed once after this update.
- **deploy guard** uses the same lock and floor as `mo2 begin` (pack / environment) and MO2's AutoModlistBackups, never
  another tool's `*.backup` file.
- **Smaller:** `saves clean` needs one named save (the MCP question names it); repeated INI keys are one list value,
  commented-out lines describe nothing (catalog m1.16: the next extract re-reads configs); a user's config copies
  (`_before_`, `_backup`, ` - copy`, `.json.bak`) hold no live setting or key; MCP "changed since the last answer" on the
  read calls of tools that also write; the workspace lock names who holds it, log readers no longer wait on it; `help
  CMD` by command; unknown actions list the real ones at once; unknown mod names fail fast with near names; helper DLLs
  (msdia140) are not failed plugins; `settings find` without duplicate rows; `refs PLUGIN` searches compiled scripts'
  strings (GetFormFromFile soft dependencies); `ignore list`; `mo2 status` shows the lock's text and what runs, `mo2
  check` gives a dry look outside a window; `live status` answers 0 when the game is closed; `which --under` is a
  folder; houseCARL closing its pipe is no "bug in Concord"; help names CONCORD_WORKSPACE.
- **New:** `launch-check [--save NAME|NUMBER]` (game / MO2, ticked plugins vs the floor, the MO2 lock, stale SEQ files of
  tool outputs, and the plugins a save lists that the profile lacks); `saves list` (the Load menu's view by save number,
  long strings checked for the newest three); `pin add | list | check | drop` (values the game or a tool rewrites);
  session watch lines (`watch` in session.json, shown first); known fixes first (`rules\knownfixes.json`: `crashes`
  names the fix mod a signature is made for before anything else).
- Skills: concord-update-sweep says `redo=` (not `redo_list=`) and that a rollback waits for the user's yes. A test now
  checks every `name=` a skill writes against the tool schemas.

### Build round 4: redo records, the release kit, install / research / plugin-release skills (19 Dec 2026)

- **`concord redo add | list | show | check | import | drop`** (MCP `concord_update action="redo ..."`): the hand edits
  made inside other authors' mods that an update silently undoes - per edit the mod, file, what changed, why, how to
  redo it, the file's sha256 after the edit and the stock file's. `redo check` says per edit: still applied / lost (the
  file equals the stock again) / gone / changed (neither). `redo import` reads the REDO_AFTER_UPDATE.md form.
  `update status` and `updates plan` read the store on their own.
- **`concord release art`** (command line): text-only page pictures - 1920x1080,
  1300x372 header, 1280x640 social - drawn with Windows' own GDI+ and installed fonts; no image library.
- **`concord release package`** (command line): an SKSE plugin's zip (SKSE/Plugins layout with its
  README / LICENSE / NOTICE / THIRD-PARTY-NOTICES), a pdb zip and SHA256SUMS, the same bytes for the same input, then
  the release check over them.
- **The release check finds a real name and an e-mail address** (`--name` / `--email`, else git's global identity) as
  whole words, ASCII and UTF-16, inside zips too; other e-mail addresses are noted.
- **Skills**: concord-mod-research, concord-mod-install, concord-plugin-release (Part 1 and the full plugin); the
  "Which tool for what" table names redo records, and the Part 1 table the MO2 change window.

### Build round 3: safe MO2 changes, changed since the last run, ReSaver++, workflow skills, private rules (19 Dec 2026)

- **Every file Concord writes is written whole or not at all**: a temp file beside the target, flushed, then renamed
  over it (Util/AtomicFile; Json.Write / WriteLines too). A failed write leaves the old file; no temp is left.
- **`concord mo2 begin | check | end | rollback | status`** (MCP `concord_release action="mo2 ..."`): a guard around an
  MO2 write made with mo2-agent / houseCARL / MO2. begin takes the MO2 write lock (absent or "FREE..." = free; --lock,
  CONCORD_MO2_LOCK, else MO2_WRITE.lock in the instance folder), backs up modlist.txt / plugins.txt / loadorder.txt and
  counts the ticked plugins; check names what changed (mods on / off / added / removed / moved, plugins ticked /
  unticked / added / removed / moved), errors on a plugins.txt cut short or under --floor, warns on a drop, refuses while
  the game runs; end writes a ledger entry (kind mo2) and gives the lock back; rollback restores the three files (MO2
  and the game closed; the user's yes over MCP). `deploy guard` reads a "FREE ..." lock file as free.
- **Read answers say what changed since this tool's last answer** to the same call in the same workspace (MCP; timings
  and clock times left out of the compare).
- **ReSaver++ is the save tool beside Concord**: `concord saves` runs its report on a COPY of the save (threads,
  suspended stacks by script, unattached / undefined instances, script-call floods) and gives it with Concord's own
  checks in one answer; `concord saves clean SAVE --yes` (MCP `action="saves clean"`, after the user's yes) writes a
  cleaned COPY into staging\saves-clean and reads it back - the original is never touched. Found through --resaver,
  CONCORD_RESAVER, an MO2 executable or PATH; `setup` and `status` say whether it is there and where to get it.
- **A save with Papyrus strings of 4096+ bytes names the fix mod** "Papyrus Long String Fix" (link to follow at its
  release; one value).
- **Private rules packs**: rules for one user's own mods (own DLL logs, Papyrus timing lines, StorageUtil key families,
  an own lock file) live in rules\private\<pack>\ or CONCORD_PRIVATE_RULES and are laid over the shipped rules when
  present. The shipped rules and the binaries name no private mod; without a pack every check runs generically.
- **`concord test export [ID...]`** (MCP `concord_ship action="test export"`): the in-game test plans as DevBench
  scenarios (state\tests\<id>.scenario.json), naming the DevBench Companion skill that runs them.
- **Workflow skills**: concord-crash-triage, concord-update-sweep, concord-release-checklist, concord-deploy-review,
  concord-test-export. Every Concord skill carries the same "Which tool for what" table (tools\skill_routing.py):
  houseCARL, MO2 writes inside the mo2 window, ReSaver++, DevBench and the DevBench Companion skills (OBS Studio
  recordings), SkyLink. The README lists the tools to run alongside Concord.
- First-run fixes: CONCORD_WORKSPACE picks the default workspace per shell / MCP server and the LOCALAPPDATA variable is
  honoured; `concord --version`; workspace.json names the release; `status` lists hccheck and the baseline; `update
  status` without a baseline says so before extracting; `ignore add` refuses a name the modlist lacks (--force adds it);
  "SkyrimNet not installed"; a meta.ini that links another mod's Nexus page says so. The release folder's Concord
  Companion zip is the reviewed build (source 449301e86fcb).

### Grok's review fixes: approvals, jobs, the open b2 / b3 points, timing (19 Dec 2026)

- **A caller can no longer approve its own write outside the workspace** (deliver / bridge / chronicle install, chronicle
  compact put, live apply write=true, update renames apply=true; old tool names too). A client that can ask the user
  always gets the form; confirm= never skips it. Without one, the refusal prints a one-time token (`ok-` + 10 hex)
  bound to the exact command line and workspace (sha256), valid 10 minutes, used once; any other confirm= value, a
  token for another command or workspace, a used or an expired one gets the question again with a new token. Every yes
  is logged to `<workspace>\ledger\approvals.jsonl` (when, form or token, the command, what it does), and the answer
  says so.
- **Background jobs**: the first answer says the results are NOT ready yet and how to wait (`concord_workspace
  action=jobs id=jN wait=600`). While a job of the same server writes a workspace: a read of a running extract's
  workspace is refused ("job jN (extract) is still writing this workspace; wait for it"); a read beside records /
  hccheck, or of the logs group, answers with a note that the job's results are not in; a write or a second job says it
  waits for the workspace lock (and `jobs` shows "waiting for the workspace lock"). A cancel no longer promises that
  nothing changed: files already replaced stay replaced, one being written may be half-written - run the command again.
- **houseCARL binding fails closed**: a failed or timed-out load_order_status is asked once more, then refused; a status
  naming neither instance nor profile is recorded "not checked", and records-source.json stores the instance as unknown
  (null) with a `binding` field, never the workspace's own instance. A passed check is kept across processes
  (%LOCALAPPDATA%\Concord\housecarl-binding.json, keyed on houseCARL's exe and the *.json beside it, ModOrganizer.ini,
  the instance and profile; 12 hours at most): bridge check 20.4 s -> 9.6 s, chronicle check 20.4 s -> 9.5 s (a 4,200-mod test profile,
  pre-merge build 9.5 s; the smoke's 45.8 s was a failed run of the published build).
- `settings set into=`: a name of only dots or spaces is refused, and the folder must sit directly in
  staging\settings-set. `which --out` (and `which --conflicts --out`) writes only inside the workspace (a relative name
  goes to state\), so the tool's read-only mark holds.
- `updates plan`: rebuild words match every form ("rebuilt", "recompiled", "regenerated", "re-running");
  port / merge / forward / lod / cut / trim / seq count as a rebuild only when the note names no config words; "x = 5"
  is no config sign (INI keys like fFoo= are); a held entry cleared as GO / GO-BUILD wins over pre-release words (they
  become a reason); "broken" holds only as a broken build / release / upload, not "fixed broken X".
- `release check`: every local drive path outside the toolchain is a warning (D:\Mods\..., repo and build folders);
  only a game / Steam / GOG / MO2 install example stays a note. The account name matches only as a whole word.
- `upstream`: decision= takes RELEASE | ASK-FIRST | HOLD-RELEASE | REPORT | NO ACTION | QUESTION only; ASK-FIRST rows
  owe "author-yes-owed" until an answer is stored; HOLD-RELEASE no longer counts as a planned release.
- Resources name the workspace they read ("workspace read: DIR (...)").
- Tests: GrokFixTests.cs, McpGroupsTests.cs and OpsToolsTests.cs (+10, 281); tools/mcp_groups.py checks the token
  refusals, the "not ready" wording and the resource workspace line; tools/mcp_contract.py knows concord_release needs
  no workspace.
- Found by the smoke: houseCARL's "plugins.txt is held open by another process ... Nothing was changed; run this again"
  (MO2 re-sorting) is asked again twice (after 5 s, 15 s), like a plugin changed on disk; a failed parallel record read
  of `records` is an error line, no longer "a bug in Concord" (AggregateException unwrapped).
- tools/mcp_contract.py follows the grouped server (it had not run since): the "before records" check accepts the
  instructions' one sentence for all, the large-output checks ask detail=full, read the file name before
  "; detail=full shows up to 20,000" and leave the freshness stamp out of the answer they compare.

### MCP efficiency round: ten grouped tools, short answers, jobs, resources, asking the user (18 Dec 2026)

- The MCP server lists **10 tools** instead of 58: concord_workspace, _scan, _look, _logs, _skyrimnet, _decisions,
  _map, _ship, _update, _release. Each takes `action=` written as the CLI writes the command ("which", "bridge build",
  "report gameini"); `action=help topic=X` gives the command's old description and every argument. tools/list:
  29,413 characters (~8.2k tokens) against 72,698 (~20.2k) for the same 58 commands listed one by one (before this
  round's merges: 48 tools, 49,692). Every action is checked by its command's own schema and Needs and runs that
  command's Args, so nothing drifts; the old per-command names still answer (hidden), and CONCORD_MCP_TOOLS=legacy
  lists them (the contract and smoke harnesses use it). The CLI is unchanged.
- **Short answers by default**: ~1,500 characters (start + the run log's summary end) and the file with all of it;
  `detail=full` gives up to 20,000 as before. The same for every tool, the old names and job answers.
- **Background jobs**: concord_scan extract / records / hccheck start a job and answer with its id (background=false
  waits as before; background=true sends any action there); concord_workspace action=jobs [id= wait=N] lists them or
  gives one's answer, action=cancel id= stops one (its process tree and workspace lock); a log message
  (notifications/message) says when one ended. A call with a progressToken gets notifications/progress (lines so far,
  the last line, at most one a second).
- **Resources**: concord://mod/{name} (the dossier), plugin/{name} (layer, flags, masters, who needs it, LOOT and
  houseCARL lines), crash/{n} (one signature of crashes.md), ledger/{yyyy-MM-dd}, session/{1|id}.
- **Asking the user (elicitation)**: deliver / bridge / chronicle install, chronicle compact put, live apply write=true
  and update renames apply=true ask the user through the client's form when it supports elicitation; otherwise the
  answer is the question and the call needs confirm="who approved". concord_decisions action="ask user" puts the next
  open questionnaire question to the user (options or their own words, a note) and stores it as theirs.
- Merged lanes concordb2_1218 (settings, refs, deadkeys, which --conflicts, SkyrimDiag in session, annotations,
  freshness stamps, update fixes) and concordb3_1218 (updates plan, release check, upstream, skyrimnet budget,
  papyrus lint, assets, deploy check) into the groups; annotations are combined per group; upstream / deploy actions
  became value lists. The concord skill has the tool map and a routing table (houseCARL / DevBench / SkyLink / Concord).
- Tests: McpGroupsTests.cs (+9); tools/mcp_groups.py (a real server: every action's help, refusals, old forms, short /
  full, a job with wait, cancel and its log message, progress, the five resources, elicitation yes / no / unsupported).
  271 tests.

### Deep speed round (18 Dec 2026)

Measured on a large test profile (4,213 mods, 3,687 swept plugins) while other sessions loaded the machine and edited plugins;
timings interleaved old/new. Same outputs (byte compares).

- `records`: each plugin's record census is read from the plugin file itself (Formats\EspCensus) instead of two
  houseCARL aggregate calls per plugin: a cold census ~525 s -> under 1 s, equal to houseCARL's counts on all 3,687
  plugins (one plugin's late persistent cell is left out the way houseCARL leaves it out). houseCARL counts only a
  file the walk cannot read. The four bulk record reads run on their own houseCARL processes at once.
- `map auto` 27.8 s -> 9.2 s, `map status` 36.2 s -> 8.3 s: the mod profiles look attachments and dependents up by
  plugin / mod instead of scanning 159k attachments per mod (MapTiers 39-110 s -> 2 s).
- `inventory` on a new workspace 114-119 s -> 11-12 s: small key files are hashed from a pooled buffer (a 1 MiB stream
  buffer was allocated and zeroed for each of 243k files). Same hashes.
- houseCARL calls refused because a plugin changed on disk during the call are asked again (up to twice): on a list
  other sessions edit, the whole-list `hccheck` had failed twice that way after 12 and 25 minutes.
- `hccheck`: the base masters' check runs beside the main sweep. `CONCORD_HC_PROCS=4` sweeps in plugin chunks on four
  houseCARL processes (700 plugins: 133-141 s -> 85-95 s): same rows and counts, other example NPCs and script-name
  spelling in the report, so it is off by default.
- Tests 192 (CensusSpeedTests.cs, SweepSpeedTests.cs).

### MCP contract round (18 Dec 2026)

- The MCP server no longer dies on a malformed message: a batch, a bare value, a non-string method, params or
  arguments that are no object, an object as id all get a plain JSON-RPC error (-32600 / -32602), never a .NET text.
- Value lists are enums in the tool schemas and the server refuses any other value at once; integers have minimums; a
  required list must have an item; what one action needs (ask answer -> id + value, decide put -> file, ...) is refused
  at once with the argument named. Before, a wrong action waited for the workspace lock (minutes) and some calls
  "succeeded" doing nothing.
- A second call with an id still running is refused (it replaced the first call's cancel).
- A capped answer keeps its own full-output file (mcp-out-<tool>-<time>-<pid>-<n>.txt, a day kept); two at once no
  longer share mcp-last-<tool>.txt. The cut never splits a surrogate pair. keys' overflow never goes into a workspace.
- The instructions name what runs before records as measured.
- CLI: an unknown action fails at once (no lock wait); a folder option naming no folder, a missing keys file, an empty
  pex list, `ignore add` without mods and `strings --limit 0` are usage errors; .NET's "Could not find ..." becomes "no
  such file or folder: X"; 30 minutes of waiting for the workspace lock end in an error line, not a crash.
- tools/mcp_contract.py: contract tests of every tool against a real server (schemas, errors, before records, large
  outputs, concurrency, cancel, timeout, shutdown, malformed messages). McpContractTests.cs (+5). 214 tests.

### New tools, batch 1: ledger, bisect, hooks, session, saves (18 Dec 2026)

- `concord ledger record | import | show | since | between`: an append-only change ledger in the workspace
  (ledger\changes.jsonl) - deploys, mod updates, settings, MO2 writes and reverts with when, why, whose word, the files'
  old / new sha256 and the backup. `import` reads change notes (only change lines; quoted words and play lines never
  copied), MO2's automatic modlist backups (turned on / off, added, removed, moved) and *.bak copies, and backup folders;
  an import run twice adds nothing.
- `concord bisect --good S --bad S`: the ledger's changes between two sessions ranked against the bad session's symptom
  (crash / hang stacks, DLLs not applied, hook-map clashes, new Papyrus errors), with halving steps and the backups.
- `concord hooks`: the hook map - Address Library ids each SKSE DLL's code names (paired immediates, exact game
  addresses; ported from SKSE Address Tools' idscan) and each DLL's own patch lines since the last launch; two DLLs on
  one id flagged. Reads Address Library formats 1, 2 and 5 (Formats\AddressLibrary.cs).
- `concord session`: one play session's report (BlackBox, Papyrus groups and timings, crash families with their
  verdicts, DLL logs, SkyrimNet), diffed against the previous session with the ledger's changes in between.
- `concord saves`: save health - the .ess parsed whole (long Papyrus strings and their holders, stacks, queued calls),
  StorageUtil by key prefix, OK / RISKY / WILL CRASH; `--compare` shows what grew between two saves.
- `crashes` names each signature's crash family (rules\session.json); `cosave` adds StorageUtil by key prefix.
- MCP: concord_ledger, concord_bisect, concord_hooks, concord_session, concord_saves. Tests: DiagnoseTests.cs (+14).

### New tools, batch 2 (18 Dec 2026)

- **`settings find NAME`** (MCP concord_settings): one name across the game INIs as the engine resolves them, every
  mod's config files (the winning copy read from disk, so MO2's overwrite counts), MCM Helper defaults with the user's
  MCM\Settings file, SkyUI menu options, StorageUtil JSON settings (a JsonUtil type group is not part of the key) and
  the GMST / GLOB records of the active plugins (read straight from the plugins' GMST / GLOB groups, cached per plugin
  in cache\game-forms.json). Each match: the effective value, the file or plugin that wins, every copy.
- **`settings set NAME VALUE`**: stages the change into staging\settings-set\<folder> (an MO2 mod folder with
  meta.ini) through the delivery patcher, with a before/after diff in CHANGES.md. Nothing live is written; profile
  INIs are staged under profile\; GMST / GLOB get a record spec for houseCARL; SkyUI options are refused (save).
- **`refs NAME`** (concord_refs): who references a script, mod event, settings key, plugin or form - extends / uses
  the type / carried by a record / names it (every winning script's string table) / sends / listens / masters /
  distributor lines / config keys and values / MCM options / SkyrimNet actions and prompts.
- **`deadkeys [MOD...]`** (concord_deadkeys): settings keys nothing reads - dead, menu only, built from a prefix,
  read - over the scripts' string tables, the owning mod's DLLs and text files, and the SkyrimNet prompts.
- **`which --conflicts`**: only paths whose copies differ (size first, then SHA-256; loose files through the hash
  cache, archive copies read up to a budget); winner > loser counts; state\conflicts.md + .jsonl.
- **Hang / crash recorders**: `crashes` and `session` read SkyrimDiag's reports, The Watcher's capture folders and
  BlackBox Hang_*.txt copies (`--diag "A;B"`; default: the folders that exist).
- **MCP**: every tool carries annotations (readOnlyHint / destructiveHint / idempotentHint / openWorldHint, title);
  every answer ends with a freshness stamp (workspace, when inventory / deps / extract / records ran, when each file
  the answer names was written).
- **Update fixes** (concordtest1218b #11-#14): houseCARL's own instance and profile are checked before any record read
  (records-source.json keeps the instance); a version-only change is listed ("version", no redo work); `update
  accept` builds the sheets first, and a baseline without sheets says so instead of "new settings"; plugins added /
  removed and distributor files changed are listed per mod, and a plugin added or removed asks for `concord records`.

### Ops tools (18 Dec 2026, lane concordb3_1218, not committed)

- `updates plan`: live Nexus versions (keyless GraphQL), changelog digest, redo steps from REDO_AFTER_UPDATE.md and the
  patch registry, safety tiers with reasons, held items, download lists.
- `release check`: privacy (account, user folders, local paths in DLL / PDB / zips), licence files, zip layout, shipped
  DLL = tagged source (PE compare, git tag state).
- `upstream`: tracker for findings in other authors' mods (still present, permission read, package, draft, sent).
- `skyrimnet budget`: rendered prompt sizes per category and section, template winners, submodule sizes.
- `papyrus lint`: Papyrus Pitfalls checks + speed patterns over every winning script.
- `assets`: winning-asset budget (formats, sizes, VRAM estimate, loose vs BSA, meshes).
- `deploy check` / `deploy guard`: a deploy list's hashes against live files; an MO2-write guard that only checks.
- MCP: concord_updates, concord_release, concord_upstream, concord_skyrimnet_budget, concord_papyrus_lint,
  concord_assets, concord_deploy. 217 tests.

### Backlog round (18 Dec 2026)

- Crash logs: a CrashLogger log whose header is an all-capitals `CALL STACK:` keeps its frames (the generic section
  rule took it first, so the stack came out empty).
- Menus houseCARL cannot decompile (AG_MCM, AcheronMCM, QuickLootIEMCM on the test lists) get their pages from the
  compiled code: OnPageReset's `page == "..."` / `page == Pages[n]` tests, carried into the helper functions it calls.
  Acheron 57 of 57 options and QuickLoot IE 101 of 101 now have a page (0 before). Catalog m1.14: the next extract
  re-reads every mod.
- `concord hccheck` also runs houseCARL's facegen family (dark faces: an NPC whose baked head, face texture and winning
  record come from different sources; `--no-faces` leaves it out) and, with `--dialogue`, the dialogue family seeded
  with every mod quest `records` found. MCP `concord_hccheck no_faces= dialogue=`. Errors / unbound counts unchanged.
- Tests 161.

### Speed on a 4,212-mod list (18 Dec 2026)

Measured on a large MO2 test profile (4,212 mods, 3,766 plugins; one mod's catalog is 643 MB of config keys). Same
outputs.

- `extract`: a cached mod's counts come from cache\extract-counts.json instead of parsing its whole catalog (6 s -> 0.03
  s), and the map carry + SKSE plugin check read catalogs without their config files for mods with no feature map
  (9-11 s -> 4-5 s). Warm extract 27 s -> 16 s.
- `menus`: reads only the catalogs' menus, side by side (8 s -> 1.2 s), and calls houseCARL 2.2.3's decompiler with
  `paths=` (its `pex=` was retired: 43 of 177 menu scripts failed to decompile, now 8, all Mutagen-unreadable ones the
  compiled-code reading covers). Warm menus 51 s -> 13-17 s.
- `records`, `menus`, the library commands: cache\hashes.json (~400k entries, 99 MB) is written only when the run
  hashed a file (~3 s a command). Inventory and extract still save and prune every time.
- Nexus facts: one page Nexus does not know made houseCARL fail the whole batch query, so no Nexus facts were
  refreshed on this list; that answer now takes the split-and-ask-again path (2,376 of 2,393 pages answered).
- `records`: houseCARL's row files (up to 150 MB each) are parsed side by side in file order; a reused records run
  21.5 s -> 13.6-15.4 s, outputs byte-identical.
- Tests 166.

### Fix round 2: settings files, other lists' logs, accuracy (18 Dec 2026)


- MCM Helper: the user's values are read from `MCM\Settings\<modName>.ini` (the MCM\Config folder name), not the
  display name, and from MO2's overwrite folder, where the game writes them in a stock setup (both were missed: `live=`
  showed the default). Deliveries name the right file. Catalog m1.15: the next extract reads the menus again.
- A crash log or Papyrus log of another MO2 instance is told by its SKSE plugin list: such crashes count against no
  mod, and `crashes` / `papyrus` say so (verify did since round 1).
- `dlls` lists every winning SKSE plugin, also one in overwrite or in a mod changed since the last extract (5 DLLs,
  among them SkyrimNet.dll, were missing and caused false "no DLL names this script" leads); an upper-case `.DLL`
  gets its SKSE log line.
- An `.esl` is light and a master whatever its header bits, as the engine reads it. LOOT's `file()` is true for a
  folder (a false "requires New Legion textures" error).
- INI section headers with a trailing comment (`[Display] ; note`) in the game INIs and in ModOrganizer.ini / meta.ini;
  a header with no `]` names no section.
- setup without houseCARL is a "missing" line, not a crash; houseCARL is also found at project scope, under
  `CLAUDE_CONFIG_DIR`, in a `.mcp.json` or as a Claude Code plugin; `CONCORD_HOUSECARL` is named in the error and README.
- `init` says when it moves the default workspace (and from where); the MCP server keeps its own default for its life.
  `init` without `--instance` lists the MO2 instances and profiles it finds.
- A value option without its value (`init --instance`) is a usage error, not the folder "true". `help CMD` and
  `CMD --help` print that command's usage and never run it.
- Commands that need no records name only the step they need ("run 'concord extract'"). A local-INI profile with no
  INIs yet says so. A console window gets UTF-8 too (its code page is restored after the run). `pex` leaves out the
  compiler's empty onBeginState / onEndState; `which` on an absent path says so; setup with an unknown game version
  says so.
- concord.exe rolls forward to a newer .NET major (`RollForward=LatestMajor`); the release zip is rebuilt (net10).
- Tests 195 (FixLaneTests.cs).

### Fix round: the menus crash and odd profile files (18 Dec 2026)


- The rare `AccessViolationException` in a warm `menus` run (inside Regex.Match) is gone: concord.exe now runs without
  background GC. The parser alone survived 61,000 parallel parses; the crash matched a .NET write-barrier race under
  background GC (dotnet/runtime#131476). It is also no slower: menus 12-13 s instead of 14-20 s, map auto the same or
  faster.
- modlist.txt / plugins.txt as a hand edit or a script leaves them: a mod listed twice counts once (inventory crashed),
  a line with no name is skipped (a bare `+` made the whole mods folder one mod), spaces around a line are trimmed,
  plugins.txt lines that name no plugin are skipped, a file not in UTF-8 is read as Latin-1. Each is said as a warning.
- A game folder that does not exist (a removed drive): setup says it (it crashed), and every command that builds the
  virtual Data folder stops with what to fix instead of reporting "master problems".
- An unknown profile names the profiles there. Piped or redirected output is UTF-8 (names with ü or 日本 were `?`).
- setup: houseCARL 2.2.3 is the tested release (it warned on every run); "MO2 running" says whether it is this instance.
- verify: flags a last game session that ran another list (most of its SKSE plugins are not in this one).
- `crashes`: "in a DLL this list does not have" instead of "in not found in Data\SKSE\Plugins". `pex` exits 1 when no
  named script is found. `companion check` outside the repository says it is a developer command.
- Tests 180 (FixLaneTests.cs).

### .NET 10 (2 Nov 2026)

- Concord targets .NET 10 (net10.0) instead of .NET 9, whose support ends on 10 Nov 2026; users install the .NET 10
  runtime. No package changes: K4os.Compression.LZ4.Streams, YamlDotNet and Tomlyn already run on it.

### Records round: the houseCARL check (21 Oct 2026)

- `concord hccheck [--errors-only] [--force]` (MCP `concord_hccheck`): houseCARL's check over the mod plugins -
  dangling references, missing masters, records it cannot read, and script properties never bound. Code settles the
  unbound properties the script fills itself, another script sets, the base game also leaves unbound, or the plugin
  leaves unbound on every record that carries the script; what is left is grouped per plugin as flags to verify.
  Dossiers (health), facts and the early report show it; the smoke run includes it. ~30 s, reused while the load
  order is unchanged.
- `records` reads the script list of a record houseCARL cannot parse straight from the plugin file (2 quests on the
  test list) and no longer warns about it.
- `records --force` keeps its reuse keys, so the next run is quick again.
- Archives: a plugin loads only `<plugin>.bsa` and `<plugin> - Textures.bsa`, as SSE does; other `<plugin> - X.bsa`
  files load only when an INI lists them.
- Tests 158.

### Field report fixes (21 Oct 2026)

From the first hand-checked run on "SkyrimNet Rebuild":
- `concord pex` (and every rendered call) shows a call argument built in a compiler temp as what it was made from, one
  assignment back: `AddItem(<(form)Gold001>, <Count / 2>)`, not `<::temp199>`.
- `concord pex` lists the mod events a script listens for, its handler, and what each sending script hands it:
  SendModEvent's strArg / numArg, or the values a ModEvent.Create sender pushes, named by the handler's parameters. An
  event no script sends by a literal name (a DLL, a computed name) says it cannot be traced.
- awareness.md lists the not-assessed mods by name.
- Nexus update check: a mod under houseCARL's lower-case "current" section no longer takes the OUTDATED verdict of the
  section above it (Embers XD 3.3.0); a cached wrong verdict is corrected from the file's category. A retired file
  that another installed mod needs in exactly this version (its requirement notes or page description name it) is
  "pinned": listed as kept, not as an update (The Dragonborn's Bestiary 1.4.0 under its 1.7.104 DLL patch).
- SkyrimNet layers / audit warn when an enabled plugin's min_skyrimnet_version is newer than the installed SkyrimNet,
  read from SkyrimNet.dll's own version (the base content's manifest lags behind it).
- SkyrimNet prompts: when most script-registered decorators are missing at once and either none came from Papyrus or
  Papyrus.0.log covers under 2 minutes, prompts.md opens with ONE CAUSE FOR ALL (the session ended before the scripts'
  init ran) instead of blaming each mod.
- Action eligibility decorators (e.g. ag_join_status) join the prompts never-registered check; actions.md names the
  registering script and links to prompts.md, and only warns when the session ended early.
- actions.md names the actions registered at runtime, explains `?` (SkyrimNet logged no category line for it), and
  lists the mods' RegisterAction calls that last session's log does not show.
- Triggers on an event type registered with RegisterEventSchema get a warning: SkyrimNet's docs do not say whether
  triggers see schema types (unknown; check with SkyrimNet's MCP validate_custom_trigger or in game).

### SkyrimNet 0.28 rc3: memory recall and audio (20 Oct 2026)

Checked against skyrimnet-beta28-rc3.zip and its devkit (read-only, against rc2; nothing installed):
- `concord skyrimnet recall` (part of `audit`; MCP `action=recall`) -> state\skyrimnet\recall.md / .json: the
  Decision Gate's state and its decisions route (OpenRouter `variants.decisions`), the new Memory.yaml recall
  settings against rc3's dashboard defaults, Record Recall Debug, Stream Audio against the TTS output format, `*` in
  carry-over audio tags (a bare `*`, or `*` on a build before rc3), the gate's log lines (runs, outcomes, time, a
  missing decisions route), and Fateless models (reported only; Concord never switches providers).
- The Decision Gate is the user's taste: a new question `ai.decision_gate`; `decide auto` sets it only from the
  answer, and the decision check refuses any other source. Record Recall Debug is off for play (rule B14).
- Settings rows for the rc3 keys get the dashboard's label, help, default and slider range when the file has none.
- Prompt audit: an override of decisions/memory_recall_gate.prompt that drops the memory question or the support
  questions is a problem (`drops-gate-question`, `drops-gate-support`).
- The SkyrimNet.log reader knows beta28 (the gate lines; every line it reads is still there). Crash reports say when a
  DLL has no .pdb beside it (rc3 ships none): the offsets are per build.

### AI to code: hotkey contexts, world verdicts, dead settings (20 Oct 2026)

Review 3 batch 5, the last one:
- `concord hotkeys` reads each clash candidate's OnKeyDown / OnKeyUp handler in the .pex: a menu test (IsInMenuMode,
  IsMenuOpen), a dialogue test (IsInDialogueWithPlayer, the Dialogue Menu), a SexLab / OStim scene test, a handler that
  lives only in a scene state, or a key registered only when a scene starts settles the key's context. A candidate
  whose contexts all come from the scripts is marked SETTLED (no clash when they differ); the rest stay for Claude.
- `concord skyrimnet worldcheck judge --file F` stores many verdicts at once, one `KEY verdict note` line each (MCP
  `action=worldcheck file=`); one load, one write, a bad line is named and the rest stored.
- `deliver build` takes the SkyrimNet settings 0.28 no longer reads out of SkyrimNet.yaml (one patched copy, a note per
  key), also when nothing else in the file was decided. Removal works on YAML scalars only; a decided value wins.

### Speed: work done once per run (20 Oct 2026)

Review 3 batch 4. Same results, measured on fixtures and synthetic data (real timings wait for the records round):
- `library decisions export | match` read the answers, the questions (every job file), the rule texts and adapters.json
  once per run, not once per mod: 150 synthetic mods, export 8.0 s -> 0.45 s, match 5.3 s -> 0.3 s.
- The world check builds one regex per name, not one per text x rule x name: 534 rules x 300 texts 826 -> 336 ms.
- The virtual Data folder finds each plugin's archives by an index: 1,504 plugins / 1,813 archives 176 -> 2 ms (every
  command builds it). Which archives load is unchanged.
- `decide auto` reads each mod's control table once for its three passes (and builds McmLinks once): 150 mods
  ~105 -> ~40 ms.
- `skyrimnet audit` reads SkyrimNet's settings rows once (was three times); chronicle and bridge checks / builds resolve
  SkyrimNet's content once (the chronicle check did it twice, its build three times).
- MCP server: a call stops after 20 minutes (`CONCORD_MCP_TIMEOUT_MIN` changes it; `concord_live` its wait plus 5
  minutes), and a cancelled call stops too; the child and its children are killed and the answer says so. An answer
  longer than 20,000 characters keeps its start and end; the whole text goes to `state\mcp-last-<tool>.txt`.

### Installer sync and companion source hash (20 Oct 2026)

- `deliver install` into an existing Concord profile now checks that it still matches the profile you play: the same
  enabled mods, the same active plugins, in the same order (Concord's own mods and the mods you ignore left out). Before,
  a mod you added later was missing from the Concord profile: its settings were delivered but never loaded, and
  `deliver verify` still passed. Now the install is refused with the list; `--resync` (MCP `resync=true`) copies your
  profile's lists into the Concord profile again, backed up first, and keeps Concord's own mods. `deliver verify`, and
  `bridge install` / `chronicle install`, report the same differences.
- Backup folders made in the same second no longer collide (`-2`, `-3` ...).
- Concord Companion carries a hash of the source it was built from (status.json and every result: "source"; inside the
  DLL after `ConcordCompanionSource:`). `companion package | check`, `setup` and `live status` compare it with the
  repository's companion source, so a DLL built from older source is caught although the version is the same. Without a
  repository beside concord.exe only the version is compared.

### Decision library and world year fixes (20 Oct 2026)

- The decision library stores only Claude's and your decisions. Rows `decide auto` made are recomputed on the other
  list for free, so "exact" now means Claude's work was reused. Adapters are stored only when Claude judged them.
- A taste decision rests on the answers that bear on its feature: the general taste questions and those about the
  jobs the feature does. Before, it rested on a hash of every "always" answer, including each ranking's own questions,
  so taste rows almost never matched on another list.
- A decision that keeps your own value, reused where you have none, now carries your value from the other list. Before,
  it wrote "keep", which kept this list's value and claimed it was yours.
- One rule for a real job candidate (`JobScan.Real`, score 10 or more) replaces ten copies. Ranking reuse now ignores
  low-score leads: a weak keyword hit no longer refuses reuse or makes the ranking provisional.
- The world check takes the latest year the pack names as the world's year, not the most-mentioned one. A pack that
  tells history no longer makes its own present year an error in bridges and the Chronicle.
- Library format concord-decision-library/2: older entries are skipped with a warning (export again).

### Config files: one INI line parser (20 Oct 2026)

- Extraction, the MCM Helper defaults and the config patcher read INI lines with one parser (Extract\IniLine.cs).
- A section header with a trailing comment (`[Player] ; you`) keeps its section. Before, its keys had no section, so
  one decision patched every key of that name, or the patcher appended a second `[General]`.
- A same-line comment starts at `;` or `#` after a space or tab, outside double quotes: `1.0<TAB>; seconds` reads
  `1.0`, `1 # flag` reads `1`, `"x ; y"` stays whole. A patch keeps the comment and its spacing.
- The patch self-check refuses a key the file holds on more than one line (a repeated section or key).
- Catalog m1.13: the next extract re-reads every mod's configs.

### Concord Companion packaging (20 Oct 2026)

- `tools\package-companion.ps1`: a clean build of ConcordCompanion.dll, then `release\ConcordCompanion-<version>.zip`,
  an MO2 archive whose root is the Data folder: `SKSE/Plugins/ConcordCompanion.dll` and its README and LICENSE in
  `SKSE/Plugins/ConcordCompanion/`.
- `concord companion package [--dll FILE] [--out DIR] | check [ZIP]` (Live\CompanionPackage.cs). The check reads the
  DLL itself:
  - x64, exports SKSEPlugin_Load and SKSEPlugin_Version;
  - the name and version inside SKSEPlugin_Version: ConcordCompanion, Concord's version;
  - no build paths;
  - the archive has exactly the three entries with `/` separators, the README names every requirement (SKSE, Address
    Library, MCM Bridge, MCM Helper, not with MCM Unlocked), the LICENSE is the GPL.
  A DLL of another version is refused.
- One version for both: the companion's CMakeLists.txt reads Concord.csproj's `<Version>` and passes it to the code
  (status.json, the log). `concord setup` reads the installed DLL's version, and `concord live status` the running
  companion's; both warn when it is not Concord's.
- `publish.ps1 -Package` adds the companion archive to Concord's release zip as `companion\` when it is there for that
  version (checked again).
- companion\README.md: requirements, install, build and package.

Tests (CompanionPackageTests.cs): a minimal PE file read back (name, version, exports; another version, a missing
export, a leaked path, not a PE file); the archive's layout, a refused DLL of another version leaving nothing behind, a
bad archive (backslash, extra entry, no LICENSE, requirements not named); the version taken from one place. Smoke and
MCP smoke were skipped (they read the MO2 profile live).

### Decision library (20 Oct 2026)

- `concord library decisions status | export [MOD...] [--to DIR] | match [MOD...] [--apply] [--from DIR]` (MCP
  `concord_library action=decisions-status | decisions-export | decisions-match`): settings decisions, adapters,
  reviewed job rankings and world verdicts of one list, reused on another only where code proves they still fit.
  The library is kept in the MO2 instance (`Concord\library\decisions`), shared by every profile.
- A settings decision is reused only when all of these hold:
  - its option is unchanged: kind, default, range, choices, what its handler writes, and a config key's comment;
  - an MCM option without known writes also needs the same menu script;
  - what it rested on holds here: the same answer, the same role in the job, the same rule text, the same own value,
    or for taste the same general answers;
  - its value still fits;
  - the row is still undecided here (`--apply` never overwrites a decision made here).
- Everything else goes back to `decide auto`, then Claude, with the reason. state\decision-library.md names the answers
  that would let more decisions match.
- A ranking is reused when the job's candidates here are the same mods by content, with the same criteria and the same
  answers, and it passes the ranking check. World verdicts are matched by their key, which is a hash of the text and
  the rule.
- Reused rows carry `library` (where they came from). The concord-decide skill runs the match before the queue.
  Tests 98 (DecisionLibraryTests.cs).

### World rules against bridges and the Chronicle (20 Oct 2026)

- `concord skyrimnet worldcheck` (also inside `skyrimnet world` / `audit`, `bridge check`, `chronicle check`; MCP
  `concord_skyrimnet action=worldcheck`): the world-rules pack's shared prompts are split into rule sentences with
  stable ids, and every text a bridge or Chronicle entry shows SkyrimNet is checked against them. Code decides banned
  terms (the pack's own "never say ..." plus `worldcheck ban TERM`), a year after the pack's own, and modern or game
  words in texts told as what happened. Claude gets only pairs of one text and one rule that share names, rare words
  or a topic (a few per text), and records a verdict per pair (`worldcheck judge KEY fits|bends|contradicts "note"`),
  kept until either text changes. A contradiction breaks the bridge or entry, so it does not build.
- `worldcheck` alone reads only the stored SkyrimNet state and the pack's own files: no profile or Data folder read.

### Archive index cache (19 Oct 2026)

- Every command that builds the virtual Data folder read the index of every loaded BSA again, and each MCP call is its
  own process. The indexes are now kept in `cache\bsa-index.bin` (one binary file, keyed by archive path, size and
  modification time): only an archive that changed is read. Safe to delete; a damaged file is rebuilt.
- The hash cache (`cache\hashes.json`) and the archive index cache drop the entries of files that no longer exist
  when they are saved; before, removed or renamed mods stayed in hashes.json for good.

### Review 2: the AI rules match the code (19 Oct 2026)

- `extract` writes the dependency state too (plugins, scripts, edges, health) and the loaded archives, as `inventory`
  and `deps` do: after mods change, `extract` alone (and `update status`, which runs it) left stale script summaries
  and edges behind, so an update's "dependents" missed new ones. `inventory` / `deps` on their own are not needed.
- A menu value whose choice text starts with a number ("4 hours") is that choice, not index 4 - in decisions, in the
  MCM Memory profile and in the MCM Recorder steps (SettingDecisions.MenuIndex). A plain number is still the index.
- `decide auto`, `decide queue` and `decide status`: job controls resolved through one index of the sheets instead of
  a scan of every row per control (about 25k rows normalised per control before).
- `decide queue --all` batch files carry the answer grammar and the rules line once at the top, not once per mod.
- `rules show jobs` prints one line per job (id, "!" for exclusive, group, name, about: ~2k tokens instead of the
  YAML's ~5k); `--full` (MCP `full=true`) prints the YAML with the match patterns.
- `rank draft` / `rank auto`: a mod the job scan missed whose current map tags the job is a candidate too ("found by
  its map") - Claude no longer looks for them in every map, and `rank auto` no longer calls a mod "the only one" while
  another map tags the job.
- `map status` points at the naming pass; `map status --estimate` shows the naming-pass estimate first. MCP
  `concord_map` takes `redo`, `batch` and `tier`.
- Skills: the concord skill maps with the naming pass by default (dossier mapping with concord-mapper agents only for
  the recheck tier, review maps and questioned maps); the job scan runs before mapping; concord-mapper has the recheck
  tier and no duplicated example; concord-rank says what `rank draft` already collects; the bridge skill records test
  results with `concord_test action=record`; smaller cleanups in the decide and chronicle skills.
- Tests 85.

### Review fixes (19 Oct 2026)

- `controls --all` and `map draft --all` no longer share an unsynchronised MCM-link cache across their parallel workers.
- A menu script whose slider helper calls itself no longer overflows the stack (`menus` / `extract` died without a message).
- `bridge check` ignores TODO in YAML comments: a written draft may keep its notes; a TODO value is still refused.
- `bridge draft` no longer crashes on a job decision naming a mod the profile does not have any more; one draft per
  feature, and the "spec exists" check targets the same plugin the draft does.
- Delivery builds never write outside the delivery folder (a config path with `..` or a drive fails that item).
- `rank propose` accepts `"confidence": null`. Faster library export / match (script index built once per run).
- Menu reading: two patterns held a stray backspace byte where a word boundary was meant (since 17 Oct), so an MCM
  option that stores through StorageUtil / JsonUtil / PapyrusUtil showed no write (taken for a button or left to Claude
  as untraced) and label updates counted as writes. Run `menus` again to pick it up.
- `rank propose` also fills `others` from the maps when Claude chose the owner (no clear leader): Claude no longer
  copies controls by hand.
- `decide auto` writes `decisions\adapters.json` itself: every file a menu exports and reads back only through one of
  its options, with that option as the button (the option whose handler runs the reading function, or the state option
  that reads it); an existing entry is never changed. Claude adds only `completeness`. On the test list's decompiled
  menus: 9 import files, 9 buttons found.
- `map check` warns about a roll in the mod's control table whose chance a setting sets while no random trigger of the
  map cites that setting, and names the feature that lists it as a control: the reviewer no longer checks every random
  trigger's chance by hand. On the test list's 592 stored maps: 34 warnings in 6 maps (25 point at the feature).
- Tests 80.

### Faster, facts only (19 Oct 2026)

- Code fills facts, Claude the judgements: `rank draft` leaves coverage to Claude (scored blind) and `rank propose`
  names a clear leader afterwards; queue items under an answer or a job decision are marked and need their own line.
- `bridge draft [MOD]`: a spec draft per feature a job decision leaves behind - entry points, signatures, quests,
  events and stages from the code; everything judged is TODO, and `bridge check` refuses TODO.
- `records` reads quest journal entries and alias names; `chronicle draft` shows them for each stage and role.
- Batches: `decide queue --all` writes batch files, one answer file answers a batch, `rank draft` takes several jobs.
- Parallel workers for the plugin: concord-decider and concord-drafter (same model by default).
- Tests 72.

### Cheaper AI steps (19 Oct 2026)

- `decide queue MOD | --all`: what is left to decide as numbered items, one line each, grouped by feature - sibling
  files and repeated options merged, the answers and job decisions that bear on the mod at the top. Reading every queue
  of the test list takes about a quarter of the tokens the full sheets took.
- `decide answer FILE`: exceptions-only answers - the items decided plus one "rest" line - expanded by code into one
  decision per setting, checked and stored; stale queues are refused.
- Code leaves buttons, information lines and the keys of menu export files as they are (345 rows on the test list).
- `rank auto`: code stores cooperative jobs and jobs with one candidate (30 of 61 on the test list). `rank draft` adds
  code scores for conflicts and a coverage proxy, and proposes a clear leader with the others' features filled in.
- Tests 68.

### Delivery, HUD, co-save, Chronicle (19 Oct 2026)

- Fixed (safety): `deliver install`, `bridge install` and `chronicle install` wrote into the profile you play and
  moved files out of MO2's overwrite folder, which every profile shares. Now `deliver install --to NAME` makes a new
  profile from the played one and installs only there; the others install only into a profile Concord made; overwrite
  files are reported, never moved.
- Game INI settings are delivered: each INI patched key by key from where the game reads it now, into the new profile.
- MCM options left for the manual list are written as a Concord Companion apply plan (`staging\delivery\
  live-apply.json`); `live apply` finds each menu's MCM Bridge id in the running game.
- Rule B11's other half: a message that reports a value a HUD widget shows (iWant Widgets, iWant Status Bars, SkyUI
  widgets) goes off, proven from both scripts' bytecode (the same getter, property or stored key).
- `concord cosave`: a save's SKSE co-save, read-only - which SKSE plugins keep data in it, the plugin list it was
  saved with against the profile now, the SKSE and game versions.
- Chronicle: second-hand knowledge (the `Concord_ChronicleTell` action; the listener knows what the teller knew, as
  hearsay) and the manual compaction tool (`chronicle compact plan | check | put`: facts kept verbatim and checked,
  originals archived, applied in game only where the entries still match). Compiled; not yet run in game.
- `map links --apply` writes the hand-offs the other side already names.
- DLL strings: log lines and code fragments are no longer taken for menu labels.
- Tests 63: fixture mods in a sandbox instance (sheets, update runs, library matching), the delivery builders, the
  installer's sandbox test, menu placement for live apply, co-save files, Chronicle compaction, HUD reads.

### Hardening (19 Oct 2026)

- Fixed: switches never take the next argument as a value; `map status` takes the workspace lock; a damaged state
  file names itself; MO2 INI values read as Qt writes them; unknown mod names fail with suggestions; missing steps
  name the next one; `live` stops at once when the game is not running; MCP calls checked against each tool's schema.
- Analyses that need no plugin records run before `records`.
- Code decides settings nothing else reaches (default kept): rows left for Claude on the test list 20,250 -> 10,802.
- Data from another profile is flagged: plugin records carry the profile they were read from; the SKSE log, Papyrus
  log and crash logs get the profile of their game session from MO2's logs; a crash from another profile no longer
  counts against a mod.
- MCM controls name their section when the page is unknown: 444 ambiguous map controls -> 23.
- Naming-pass maps carried by code are flagged for review when the mod's scripts changed but its draft did not.
- Rankings leave out scan hits whose map tags no feature with the job, and propose the owner when only one mod is left.
- New job `alternate_start`; proposed jobs (`new:<id>`) in maps become the job once it exists.
- Archived voice files are checked too; Settings Loader files give MCM options their live values; renames are also
  found by Nexus page; hotkey contexts; deferred answers listed where they are needed; status per stage.
- Secrets are also masked by the shape of their value (provider key formats).
- Faster: all commands 238 s -> 185 s on the test list (facts, the DLL native scan, map status, extract).
- `live` stops at once when the game runs but the companion did not start in that session.
- Release: README, LICENSE, THIRD-PARTY-NOTICES, `publish.ps1 -Package` (a zip without the .NET runtime).
- 46 tests.
