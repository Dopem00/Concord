# Changelog

## 0.2.0 - 21 Dec 2026

### From SkySteward by Piranha91 (ported with permission; Piranha91 is co-author of these parts, GPL-3.0-only)

- **`concord catalog`**: Nexus pages kept on disk (per user, outside the workspace) with their whole file lists, old
  and removed files too, archive listings and what changed since; `status`, `where`, `page`, `add`, `refresh`,
  `import`, `history`, `search`, `names`. Nexus is asked only on `add` / `refresh`, never while Concord is offline.
- **`concord patches local | pool | fomod`**: the patch you already have: a plugin that masters both mods (active,
  installed but off, in another MO2 list), a never-installed download whose plugin would install now, an installer
  option the FOMOD recommends for your active plugins that you did not take. Candidates, not fixes; what was not
  searched is listed.
- **`concord patches search | candidates`**: a patch for two mods on the held Nexus pages, every call kept, and
  whether "no patch" may be said at all; one candidates record per pair joins those finds with the local ones.
- **`concord patches wham search-files | dependents`**: the Nexus archives holding a plugin of this exact filename and
  the pages that declare they need a mod (the method of WHAM nexus-api-tool by Cecell; see "Nexus lookups built in").
- **`concord patches age`, `patches review prepare | local | housecarl | collect`**: patches uploaded before the
  master upload you have, by the exact Nexus upload that holds each plugin; one pair then compared against the
  earlier master staged outside MO2, by Concord's own reader and field by field by houseCARL. Concord downloads
  nothing: it names the exact file to fetch (SkySteward's key-based download is not ported). `--history` reads
  Concord's own installation ledger.
- **`concord patches facts | track | plan | next | capture | import | compare | review | stash | order`**: patch
  tracking, adapted in SkySteward from the same author's HappyCRappy. What a tracked patch carries and every record it
  shares, kept as an observation; after an update or reorder, a new one compared with the last reviewed one. Only the
  user's review moves the baseline. HappyCRappy snapshots and LoadOrderStash files import as data. Concord's changes: houseCARL
  reads at depth 4, and storage-only header fields (version control, form version, the compression bit) are left out,
  so placed-reference positions are seen and copies that differ only in storage agree (representation
  houseCARL/everything/2; older snapshots stay apart as incomparable).
- **`concord author prepare | facts | verify`**: quote-checked author advice: an AI's reading of a mod page, every
  quote checked word for word against the saved page, order advice and clashes checked against the profile.
- **`concord installs show | gaps | choices | join | import-ric`** and **Concord Capture**, an optional MO2 plugin:
  installation history (each archive's hash, version, Nexus ids, install / merge / replace, FOMOD choices); join puts
  the installs into the change ledger. Remember Installation Choices saves can be imported.
- `concord tools` finds 7-Zip and WHAM. Skills: concord-mod-research gains the patch rows, the author advice section
  and the check for functionality already included in another mod (from SkySteward's mod-vetting skill); concord-update gains
  patch age and tracked patches.
- None of these has an MCP action yet except `patches local | pool | fomod`, `catalog`, `author` and the read-only
  `installs show | gaps | choices` (`concord_logs action=installs`); the rest are command line only until the MCP size
  decision.

### One download, houseCARL recommended, Performance mode for the AI

- **One download.** `Concord-<version>.zip` holds everything: the command line and MCP server (`concord.exe`), the
  Claude Code plugin and skills, the window (`ConcordDesktop.exe` with `README-Desktop.txt`). The optional Concord Companion is its own download
  (`ConcordCompanion-<version>.zip`), never inside it. There is no separate window zip any more. With "Window and AI app (both)", the window's setup ends with "You're set":
  from then on just ask your AI app; the window is there to look at things yourself. The window needs the .NET 10
  Desktop Runtime and WebView2; without them it says what is missing, and the AI side and the command line work.
  Concord Capture is still not in the download.
- **One `Concord` folder in the zip.** Everything sits in a `Concord` folder at the top of the zip: unzip it and
  drag that folder wherever you like. To update from 0.1.x, delete the old `plugin\` folder (and `companion\`) first,
  then copy the new folder's contents into the old one (README, Updating).
- **Double-clicking `concord.exe` opens the window.** It used to print its help into a console that closed at once.
  From a terminal, from an AI app and with any argument it is the command line as before.
- **houseCARL is recommended, not required.** The setup check no longer counts it as required, Get ready lists it
  under Recommended with what it adds and its page, and a part that needs it (the plugin check, MCM hotkeys, patch
  tracking's readings) says so in one line with the link. Without houseCARL, the Nexus facts come from Concord's own
  keyless request to Nexus (only very long file lists wait for houseCARL).
- **Performance mode**: when another tool (Process Lasso, for example) already keeps the game on the fast cores and
  the helpers on the slow ones, status, the window and the AI say it would change nothing, and `perf on` starts
  nothing. The AI can use Performance mode (`concord_ship action="perf ..."`, asking first for on, next game and off).
- `concord init`'s setup check lists each mod folder once (13.5 s -> about 1 s on 4,225 mods) and prints a line per
  step.
- The window puts a check's relative `--out` into the list's `state\` folder for every check.
- Upgrading: a houseCARL entry an earlier Concord added to Claude Code now counts as your own (Concord keeps no record
  of it from before 0.2.0), so Concord does not offer to remove it; `claude mcp remove --scope user housecarl` does.

### The AI app finds the list the window set up

- **The window's setup makes its list the default when this PC has none.** An AI app added after setting up in the
  window (Claude Code, Codex, any app that runs `concord mcp`) answered "no workspace" to every question. The setup
  step now runs `init --default-if-none`: the list becomes the default for the command line and AI apps only when
  there is no usable default (`last-workspace.txt` missing, empty, or naming a folder that is gone or holds no
  `workspace.json`). A default that is still there is never moved, so an AI app already set up keeps its list, and no
  later check or page changes it. `concord capabilities` lists `init-default-if-none`.

### Fixes from a real-use test of the release candidate

- **An old Companion is told where the new one is.** With Companion 0.1.0, Get ready said "this download has no
  ConcordCompanion-0.2.0.zip, so keep it until a release brings one". It now names the download (an asset of the GitHub
  release, the optional file "Concord Companion" on Nexus and Dwemer) and says to install it through Mod Organizer.
- **Settings > Set file...** for houseCARL and ReSaver++ also sets the command line's own tool setting (`concord tools
  set` / `tools forget`), so setup says "Set by you" instead of "Not found"; a folder without `resaverpp-cli.exe` is
  refused with the reason.
- **Links:** the SKSE, ffmpeg and 7-Zip download pages Concord names now open from the window (they were refused).
- **Add to Claude Code:** without Claude Code's `claude` command on the PATH the dialog no longer ends in "Done." with
  nothing added: it shows the line to run in a new terminal, with a Copy button. A connect that ends without its change
  (exit 2) shows as not done. When this MO2 has several lists, or another list is this PC's default, the dialog says
  which list Claude Code uses and how to switch.
- **Plugin check:** without LOOT's masterlist the card and the LOOT tab say to run LOOT once, not a green "nothing to
  say"; houseCARL there but its check not run is no longer a green Fine; missing masters not read yet say "not checked
  yet" with Check now.
- **Home, Get ready and Settings:** when a status or setup read fails, they no longer say "Nothing is checked yet", "No
  AI app found" or "Not found"; a known error is said in plain words, the raw line under Technical detail.
- **Running:** the full-check note no longer says its title twice, and says where to set houseCARL up (Settings > Tools).
- **Installs:** Concord Capture is named as a later, separate download. **First check:** the estimate's badge says "a
  rough guess".
- **README: updating from 0.1.x** deletes the old `plugin\` (and `companion\`) folder first and copies the new files
  in, so the old skills are not left beside the new ones and no `Concord\Concord` folder is made.

### Nexus lookups built in

- **Nexus lookups built in** (the method of WHAM nexus-api-tool by Cecell, no separate download): which Nexus
  archives hold a file with an exact name (a patch inside a collection) and which Nexus pages declare that they need
  a mod. Keyless, a few requests 3 seconds apart, behind the Internet switch (Never: the answer saved before, with its
  date; Ask: the window asks first). `concord nexus find-file NAME`, `concord nexus dependents MODID`; `concord patches
  wham search-files | dependents` now asks Nexus itself (the same saved record, so patch search keeps reading it, and
  older WHAM records still read); `--use-wham-exe` runs WHAM's own program to compare. MCP: `concord_scan
  action="lookup find-file" | "lookup dependents"`. Window: Patch search, Ask Nexus (a file-name box, a mod-number box,
  Who needs this mod on a page row), with each saved answer's links, date and what was not covered; on Your tools,
  WHAM's own program is optional. Nexus's index also matches longer names with the same words; Concord
  keeps the exact name and counts the others.

### The Updates page on a real list

- **Only real updates count as newer.** On a 3,048-mod list the plan said 861 "newer"; 49 of a 50-row sample checked
  against the live Nexus pages were other files of the page (a patch for another mod, a 3BA / BHUNP variant, the main
  file when an optional patch is installed, a same or older version). A newer file now follows an installed file of
  its own line only (main/update, optional, misc); a still-listed file only by the same name with a higher version.
  Other newer files are "check by hand" only when the author files them as UPDATE, or as a main file above the
  installed and the page's version. A mod with no file id is "no file id", not a date guess. On that list: 149 instead
  of 861.
- **MO2's version spelling** (`5.0.0.0b-` for 5.0.0-beta, `f1.03`, `d2026.10.5.0`) is read as MO2 writes it
  (VersionInfo::canonicalString); a beta ranks below its release. Rows gain `have`: the installed version as Nexus
  spells it.
- **The Updates page**: columns no longer wrap letter by letter (tables break inside a word only when it is wider than
  its column; file names, paths and save names still break anywhere in their own cells); the care codes in words
  (Safe to update, Update then redo a setting / a step, Held back, Check by hand, Page gone, Nothing to do); rows that
  need a look first, up to date behind its button, 100 a page; every row in one box, "No file id: Concord can't tell
  which file you have" included; the Nexus link made from the mod id. The download list and Copy as text follow the
  page.

### Fixes from the final review and the last test of the window

- **An AI app can no longer choose which program Concord starts.** `resaver=` and `pitfalls=` are gone from the MCP
  tools, and only a file named `resaverpp-cli.exe` is ever started as ReSaver++. The user sets its place
  (`concord tools set resaver`, or Settings).
- **An AI app can no longer add options to a command.** A text argument that starts with `--` is refused before anything
  runs, and Concord's question to the user can no longer be passed by one.
- **Files that are not Concord's stay as they are.** `concord init` no longer writes over a `README.txt` of another
  program in the folder named as workspace; the release check asked for by an AI app writes only a new `.md` / `.txt`
  file or over an earlier report.
- **Internet = Never** also holds while `settings.json` cannot be read (another program has it open), and a settings
  file that could not be read at start is never written over with the defaults.
- **Update check with the network down**: it stops after the first pages that do not answer and says "not asked". The
  mods were shown as "Page gone" for a day before.
- **Patch search, Ask Nexus**: both buttons failed in the window, because the command refused options the window adds.
  They work now; with Internet = Never they show the saved answer or say that the lookup needs the internet setting. A
  test now runs every command line the window can send against the real `concord.exe`.
- **A refused command shows as failed**, with its message, on the Running page and on the page that started it. It was
  shown as done.
- **Which mod wins, Look up** works. Before, the button never looked the file up, and a click into the text box opened
  a question about Nexus.
- `concord records` without houseCARL says so instead of "this is a bug in Concord"; `concord author verify` takes
  `--workspace`; `concord catalog refresh stale` with nothing stale is a normal answer.
- **The check's percent** follows the time the parts really take. It waited at 22 % and then at 99 % for minutes before.
  The lines under it are shorter, with no raw data in them.
- **A card's first check** says "Checking now" with its percent while it runs, and its button is off.
- Settings, setup and `README-Desktop.txt` list every Nexus lookup and what each one sends.
- MCM Bridge's Nexus page is hidden at the moment: Concord links its GitHub page and says that Concord Companion is only
  for people who already have MCM Bridge.

### Last fixes before the release

- **houseCARL not installed** is noticed everywhere again. Since houseCARL became recommended, not required, setup
  writes a missing houseCARL as an information row, and Home, the Plugin check, Hotkeys, Patch tracking and Check again
  still looked for the old "missing" row: Home had no "houseCARL not installed" line, the Plugin check said Fine, and
  Check again ran the houseCARL check anyway. One test now reads both rows, and the window's texts no longer say the
  Nexus facts go through houseCARL (Concord asks Nexus itself when houseCARL is not there).
- **Performance mode**: on and off still start beside a running check, but now wait for each other, so an off pressed
  while an on is starting can no longer leave the mode on. The buttons are off from the press.
- **Release build**: `publish.ps1 -Package` builds `ConcordCompanion-<version>.zip` when the companion's build root is
  there (as 0.1.x did); `-RequireCompanion` makes a missing build root an error.
- **Run a test in the game**: Make test plans on a list whose full check has not run showed a raw command-line error.
  It now says that test plans need the full check (it reads your plugins through houseCARL). Without houseCARL it says
  so, with the houseCARL page; with houseCARL, one button runs the full check and then makes the plans.
- **Check again on a list never read**: closing the window after Get ready and before the first check, then opening it
  again, started a check that failed at once with a raw command-line error. The window now leaves such a list to your
  first check; Check again reads the list first (and the plugin records before the houseCARL check), and that error,
  wherever it shows, is said in plain words.
- **The release check asked for by an AI app** never answered. It answers in seconds now.
- **Nexus facts while offline**: a page Concord had not looked up yet was listed as "Page not found". It is no longer; the
  line that says how many pages were not looked up stays.
- **Saved Nexus pages**: when Nexus did not answer, Save page and Refresh still said the page was saved. Now they say it
  was not, and why; a refresh that got only some pages says how many it got and how many not.

### Fixes from an in-game check of the window

- **Performance mode** on / off no longer waits behind a running check: it takes no list lock, so it starts at once.
  While it works the page says so, and when it ends the page shows the new state without being opened again.
- **DevBench ready**: DevBench also lists the overlays mods keep open beside the HUD (BTPS Menu, TrueHUD,
  NeedsWidget ...) as menus in the way. Concord now counts only the game's own blocking menus (main menu, loading,
  message boxes, console, inventory, dialogue ...): a loaded, playable game is Ready, and `devbench status` lists the
  overlays as information (`overlays` in `--json`).
- **Run a test without plans**: the page makes them itself (Make test plans: `concord test export`, a check that writes
  only `state\tests`). When nothing is chosen for the list yet, it says so with the two commands to copy
  (`concord bridge status`, `concord bridge use ID`).

### Fixes from the two re-tests of the full Concord Desktop

- **`connect claude-code --part server --replace` works again.** import-ric's `--replace "A;B"` had made `--replace` a
  value option for every command, so the window's Replace... failed with "--replace needs a value". It is a bare switch
  for `connect` again; `connect`'s usage names it.
- **A user's own houseCARL entry is theirs.** Claude Code's `housecarl` server counts as Concord's only when Concord's
  record (connect.json, written when Concord adds it) names the same program; Codex's only inside Concord's marked
  block. Otherwise `connect --part housecarl` answers `exists-outside`, its undo removes nothing, and setup's row says
  "your own entry" with no action (the window offers no Remove).
- **Updates after an offline plan that asked nobody**: never "Up to date" or "Asked Nexus". Mods with no cached page
  are "Not asked" (the version from the mod facts is shown as that), and the time shown is when Nexus was really asked
  (`nexus_taken`), or that it was not.
- **Concord Capture** is not in either zip: the window now says so and where its source is (companion-mo2 on GitHub)
  instead of "it comes with Concord".
- **Hotkeys' Check again** runs `concord sheet` first (hotkeys reads the sheets), and a failure stays on the card.
- **Running** lists a finished check once (this window's job and its kept copy were both listed), the overall bar never
  goes back within a job, and a stopped check's Run the rest goes once the rest ran.
- **No dead ends without an AI app**: Patch search shows the commands (with Copy) and points to Patches you already have;
  Patch tracking has its own Track it; Author advice says what to read instead.
- **Patches you already have**: downloads that need a mod you do not have are folded apart and not counted; the same
  plugin in two archive versions is one row.
- **MCP**: the server's instructions and the routing table name the saved Nexus pages (`concord_update action=catalog`)
  and the install history (`concord_logs action=installs`); `pairs` is passed to `patches local` only.
- Smaller: long commands wrap inside their card; the full window's extra screens fold into "More checks" and "Tools", so
  Settings stays in view; Patch age gives an honest time and one line when no pair has a date; Settings, Your tools, Tool
  tips and Concord in Codex show the last answer at once and read a fresh one behind it; Papyrus Pitfalls says it has no
  public download yet; the known-fix table shows only the fix's text; Run a test and Performance mode say that opening
  them reads the game (read only); the busy line no longer claims the page waits for another Concord; the welcome
  tagline matches the pages (", in plain words").

Version 0.2.0 (Concord.csproj `<Version>`, the one place: the program, its MCP serverInfo, houseCARL's clientInfo, the
companion build and the plugin manifest all follow it; a test checks the manifest and the companion's vcpkg.json).
Concord Desktop carries the same number. The 0.1.2 work below was never released on its own: it ships in 0.2.0.

### What Concord Desktop's cards and Running page read

All additive: every command, option and file stays as it was; the new fields sit beside the old ones.
- **One offline switch for every Nexus call (M17).** `CONCORD_OFFLINE=1` (environment) or `--offline` (`extract`,
  `nexus`; `updates plan` had it) is checked where Concord reaches Nexus: the Nexus facts (`NexusFacts.Collect`: no
  houseCARL is started, the cached answers are used however old, with their date, and the cache file is not rewritten)
  and `NexusLive.Http` (`updates plan`, `upstream check`: no request). `nexus.json` gains `offline` and `not_asked`
  (pages not looked up), `nexus.md` and the summary say so. `updates plan` offline keeps a stale cache with its date
  (before, a cache older than a day was dropped, so offline had nothing), never writes the cache, and
  `updates-plan.json` gains `offline`, `not_asked` and `nexus_taken`. `upstream check` offline reads the last answers
  like `upstream status`.
- **`--progress jsonl` (or `CONCORD_PROGRESS=jsonl`) on every command (M3):** the progress lines go to stderr as JSON,
  `{"step":"extract","line":"...","elapsed_s":4.1}` with `done` and `total` when the line counts ("660/1031"), counted
  lines per houseCARL check part and per save, and `{"event":"start"}` / `{"event":"end","exit":0}` around the command.
- **A cancel file stops a long command (M15):** `<workspace>\gui\cancel`, written after the command started, ends it
  at its next progress line or houseCARL wait: exit code 4, the workspace lock released, houseCARL closed, the files of
  the finished steps kept (they are written atomically). A cancel file older than the process is ignored.
- **Exit code 3 = busy (M16):** a writer that waited the whole lock wait for another one ends with 3 (was 1), with the
  same message. Exit codes: 0 ok, 1 failed, 2 something blocking found, 3 busy, 4 stopped.
- **Temporary files a hard kill left** (`.<name>.<pid>.<guid>.tmp` beside a state file) are cleared by the next writer,
  only those whose process is gone.
- **`status --json` (M2):** workspace, steps and the cards' files with their times, game and SKSE version of the last
  DLL check, the Nexus answers' date and offline state, next step, open MO2 change, lock holder, a pending cancel.
- **`crashes.json`:** each group's `known_fixes` (id, name, url, own, line, source), as `crashes.md` names them (M4).
- **`skse-dlls.json`:** `known_fixes` and `verdicts` (every verdict value with its meaning) (M8).
- **`state\saves\list.json` (M7):** `saves list` and every `saves` report write it: the saves newest first, with each
  one's last verdict and whether that report is of the same file (`report_current`).
- **`updates-plan.json` rows gain `latest`** (the page's version on Nexus) (M10).
- **`saves clean` writes a ledger entry** (new kind `save-clean`: the save, the cleaned copy, the actions, before /
  after counts, the folder) (M19).

### Concord Desktop, later parts: a dropped tool archive, the later cards' data

- **`concord tools install ARCHIVE [--name NAME]`** unpacks a standalone tool's zip, 7z or rar into
  `Concord\tools\<Label>\` (houseCARL, ReSaver++, ffmpeg, Papyrus Pitfalls). It only unpacks: the archive is listed and
  checked first (the tool's program must be inside, every entry stays inside the tool's folder - no absolute path, drive,
  `..`, stream or device name, link entry - no password, no unpack far beyond the archive's size), unpacked into
  `tools\.incoming\` and moved in with one rename. One test start afterwards (the same start Concord does for any check);
  only then is the path remembered. `--dry-run` lists and checks without writing (the window's confirm dialog).
  `--update` replaces an installed copy: the old one is moved aside, and goes to the Recycle Bin only after the new one
  answered; otherwise the new one goes out and the old one comes back. Windows' downloaded-from-the-internet mark on the
  archive is kept on each unpacked file. `--fingerprint` compares the archive's MD5 with Nexus through houseCARL's
  keyless identify (only the hash is sent; skipped with `--offline` or `CONCORD_OFFLINE=1`). With `--workspace`, a
  ledger entry (kind `tool`). Exit codes: 0 ok, 3 busy (the copy is in use), 10 not the tool, 11 another known tool,
  12 unsafe, 13 rolled back, 14 needs `--update`, 15 not a readable archive. 7z / rar through SharpCompress (MIT).
  Link entries are found per format (a RAR5 redirection, a Unix symlink mode or the Windows reparse bit in the
  attributes), since SharpCompress leaves its link field empty. The busy check comes before anything moves (the
  folder is renamed and back: Windows refuses while a program in it runs). An update cut off half way (an
  `<Label>.old-<stamp>` folder with no `<Label>` folder) gets its old copy back at the next install, and the tool's
  leftover `tools\.incoming` folders are removed.
- **A step that fails half way** (a rename, the rollback, the remembered path, a damaged stream, a full disk) no
  longer ends `tools install` with an unhandled error: the new copy is taken out, the old one comes back, and the
  answer is state `failed` (exit 16; a damaged archive is `unreadable`, 15) with a plain message - one JSON object with
  `--json`. The remembered path is written before the old copy goes to the Recycle Bin. A busy check that cannot
  rename the folder back, a new copy that cannot be deleted (`<Label>.failed-*`) and a cut-off update are put right
  by `concord tools` and `concord tools --json` as well as the next install. One install at a time
  (`tools\.install.lock`; a second one answers busy). houseCARL's process is waited for after it is stopped. The
  ledger knows the kind `tool` (`ledger record --kind tool`).
- **`concord tools remove NAME`** sends `tools\<Label>\` to the Recycle Bin and forgets its remembered path; a program
  picked elsewhere is only forgotten, never deleted. **`concord tools open NAME`** makes `tools\<Label>\` and names it.
  **`concord tools --json`**: each tool, where it was found, own folder / loose in `tools\` / elsewhere, the exit codes.
  Every `tools install / open / remove` answer also as one JSON object with `--json`.
- **Which mod wins:** `which --conflicts` also writes `conflicts.summary.json` beside its rows (paths, differ,
  identical, not compared, winner > loser pairs biggest first).
- **Hotkeys:** `hotkeys` also writes `state\hotkeys-summary.json`: each clash candidate with its verdict (clash /
  no-clash / probably-no-clash / judge, the words `hotkeys.md` uses), its bindings and contexts, and the free keys.
- **Decisions:** `decide show --json` writes `state\decisions.json`: every kept decision in one shape (crash verdicts,
  pins with their state now, redo edits with theirs, settings decisions per mod, job decisions, upstream findings, the
  ignore list), with what needs you (a pin that drifted, a hand edit an update undid).

### Performance mode

- **`concord perf status | explain | on | off | watch | ab`.** For a CPU with fast and slow cores (Intel 12th gen and
  later hybrids): while the game runs it gets the fast cores and High priority, and the helper programs in
  `rules\perf-helpers.json` (MO2, Steam, the NVIDIA overlay, Discord, browsers, modding tools, AI apps) go to the slow
  cores, checked every 30 s so later ones are moved too; all of it is put back when the game exits, on `off`, on
  Ctrl+C or a closed window, and by the next perf command after a watcher was killed (`%LOCALAPPDATA%\Concord\perf\
  state.json`, written before each change). `on` starts a hidden watcher (through the shell: no console or pipe shared
  with the caller) and returns; `watch` runs in the window; `--until-exit` ends after one game. Port of our 11 Dec
  corepin.ps1, with the masks built from the detection instead of fixed numbers.
- **Detection:** GetSystemCpuSetInformation's efficiency class per logical processor; the top class is fast. One
  class: "your CPU has one kind of core, this does nothing", and nothing is touched. Masks are unsigned (0xFFFF0000 as
  a signed 32-bit number is negative and Windows refuses it). More than 64 logical processors (several processor
  groups): default CPU sets (SetProcessDefaultCpuSets) instead of affinity masks.
- **What it touches:** only processes named in the list (a user copy in `%LOCALAPPDATA%\Concord\perf-helpers.json`
  wins), never Windows' own (csrss, dwm, svchost, explorer, ... refused even when listed), never Concord itself; a
  helper the user had limited keeps its limit inside the slow cores; a restored process must have the same id AND start
  time (a reused id is left alone). Service-owned helpers (session 0, or `"system": true`) only with `--elevated`, which
  asks for administrator rights once and is marked ELEVATED in every line. No registry, no game file.
- **`perf ab --log FILE [--arm A|B] [--note TEXT]`:** one JSON line per test run (arm, the arm the machine is really
  in, CPU, split, watcher, the game's cores + priority, each running helper's cores, the power plan) for an A/B at the
  next game launch; it launches nothing. `perf explain` / `docs\performance-mode.md`: the plain explanation (what it
  does, what not, no guaranteed gain, how to undo); a test keeps the two word for word the same.

### Tools without Windows settings

- **Concord's own `tools` folder.** Standalone tools are found by their program file in `Concord\tools\`, up to three
  folders down (houseCARL's zip alone is `housecarl\server\housecarl-mcp.exe`, so unzipped into its own folder it is
  three down): `housecarl-mcp.exe`, `resaverpp-cli.exe` (ReSaver++), `ffmpeg.exe`, `papyrus-pitfalls.exe`. The
  release carries the folder with a README. MO2-installed tools (DevBench, SkyLink, Concord Companion, MCM tools) are
  still found through the profile.
- **`concord tools [list] | set NAME PATH | forget NAME`.** `set` remembers a program file (or a folder holding it) in
  `%LOCALAPPDATA%\Concord\tools.json`, beside `last-workspace.txt`; it wins over every other place except `CONCORD_HOUSECARL`. A remembered path
  that is gone is passed over with a note (setup: a warning with the fix). `list` says where each tool was found.
- **houseCARL search order:** `CONCORD_HOUSECARL` (an explicit pin, as before: comparing two releases, the tests' fake
  server; a pin naming no file is still an error), then the remembered path, Concord's tools folder, a `houseCARL`
  folder next to Concord's folder, Claude Code (as before), Codex (`CODEX_HOME` or `%USERPROFILE%\.codex\config.toml`,
  `[mcp_servers.housecarl] command`, read only; then houseCARL's Codex install in `%LOCALAPPDATA%\houseCARL\server`).
  The home folder now comes from `USERPROFILE` first, so a shell or a test can hide the real one.
- ReSaver++: `--resaver`, then the remembered path, the tools folder, then its places as before (`CONCORD_RESAVER`, a
  private pack, an MO2 executable, PATH). ffmpeg: remembered, tools folder, PATH. Papyrus Pitfalls: `--pitfalls`,
  remembered / tools folder (`papyrus-pitfalls.exe`), `CONCORD_PITFALLS`, PATH.
- **houseCARL gets the workspace's MO2 instance.** Concord starts houseCARL with `HouseCarl__Mo2InstanceDir` = the
  workspace's instance in that process's environment only, so a houseCARL never set up by an AI app reads the right
  list with no Windows setting. houseCARL's own `houseCARL.user.json` wins over the variable (checked with 2.2.3), so an
  instance chosen there stays; the binding check still refuses a mismatch, and the binding cache key uses the value
  houseCARL is given.
- **Setup's houseCARL row** says where houseCARL was found and which MO2 instance it reads (its own setting, or the
  workspace's given by Concord), and warns when houseCARL's own setting names another instance than the workspace's
  (records would refuse). "houseCARL not found" (setup and the error) no longer says "install it in Claude Code": it
  names the Nexus page, Concord's tools folder and `concord tools set housecarl <path>` ("AI app users: or add it to
  your AI app").
- Checked on a 4,225-mod list with no Windows settings at all (no `CONCORD_*`, no `HouseCarl__*`, empty home, Claude
  Code and Codex folders, its own LOCALAPPDATA): a fresh houseCARL 2.2.3 unzipped into a scratch `Concord\tools\` was
  found by `setup` ("ok", instance given by Concord) and `records` read the whole list through it (165.7 s); no
  `houseCARL.user.json` was written.

### Docs: Concord without Claude Code

- **README: Claude Code, or any AI app, is optional.** The quickstart's Needs line, the houseCARL requirement and the
  Claude Code requirement now say so; the MCP registration steps (3 and 4) are marked "AI users only".
- **houseCARL without an AI app:** download it from its Nexus page, then either move its `housecarl` folder to
  `%USERPROFILE%\.claude\skills\housecarl` or set `CONCORD_HOUSECARL` to its `server\housecarl-mcp.exe`, and set
  `HouseCarl__Mo2InstanceDir` to the MO2 instance folder (a fresh houseCARL otherwise refuses every call until an AI
  app sets its instance). The README lists which commands need houseCARL and which run without it. (Replaced in the
  same release by the tools folder above: the README now says unzip houseCARL into its own folder in `tools`, no
  Windows settings; `CONCORD_HOUSECARL` stays as a fallback.)
- Checked on a 4,225-mod list with an empty home folder and an empty Claude Code config: `init`, `setup`,
  `inventory` and `deps` started no houseCARL process. `extract` does not need houseCARL, but when it is there extract
  uses it for its Nexus page facts, and it did in this run. `records` ran through `CONCORD_HOUSECARL` (the installed
  houseCARL 2.2.3), and again through a fresh houseCARL 2.2.3 copy with `HouseCarl__Mo2InstanceDir` set; without it
  the fresh copy refused.

### Docs

- README and `tools\README.txt`: unzip each tool into its own folder inside `tools` (`tools\houseCARL\`,
  `tools\ReSaver++\`), so their files never overwrite each other; the test count is 383.

### Concord Desktop's setup steps

- **`init --no-default`.** Makes or opens the workspace and runs `setup`, but leaves `%LOCALAPPDATA%\Concord\last-workspace.txt`
  as it was ("default: unchanged"), so the window never moves the list a command line or AI session uses. `init
  --instance` now gives the folder check's plain words for a folder it cannot use (a mods folder names the instance
  around it; a dropped `ModOrganizer.exe` / `.ini` is its folder).
- **`instances [--json] [--picked "A;B"]`.** The MO2 instances without a drive search: MO2's own list (the global
  instances), MO2's Nexus link setting (`nxmhandler.ini`: a registered `ModOrganizer.exe` with `ModOrganizer.ini`
  beside it is a portable instance; Vortex is only noted) and Wabbajack's record of installs (`saved_settings\install-
  settings-*.json`: the install folder, the list's title; a folder that is gone is counted). One row per folder (case,
  slashes and a trailing slash ignored), each with where it was found and its folder check. `init` without
  `--instance` lists the same rows.
- **`instances --check PATH [--json]`.** The folder check: ok, inside-mo2, other-game, no-profiles, global-exe, vortex,
  game-folder, wabbajack-app, not-a-folder, not-found, unreadable, not-mo2, with the folder to use, the game, the
  profiles, the selected profile and a plain sentence. inside-mo2 uses the instances' real mods / profiles / overwrite /
  downloads folders (they can sit elsewhere) and re-checks the instance around it.
- **`setup --json` / `setup --mode ai|solo [--apps "claude-code;codex"]`.** The Get ready checklist: required rows
  (Windows, .NET 10, MO2 and the profile, the game, SKSE; with an AI app, Concord in that app) and suggested rows (the
  AI app's skills and houseCARL; houseCARL, Address Library, ReSaver++, LOOT, Crash Logger, a freeze recorder, the
  Papyrus compiler, Papyrus Pitfalls, the Creation Kit, MCM Memory, MCM Bridge + Companion; DevBench and ffmpeg with an
  AI app), each with what it adds, what to do, its page and the command that does it. The AI apps found are read
  only (Claude Code, Codex, the Claude desktop app, Cursor, VS Code, Windsurf / Devin: one table of places, newest
  first). Without `--mode`: ai when an app already has Concord, else solo. `state\checklist.json`; plain `setup`
  prints as before.
- **`connect claude-code|codex --part server|plugin|guide|housecarl [--dry-run] [--undo] [--yes]`, `connect <app>
  --print`.** Claude Code through its own `claude mcp` / `claude plugin` commands. Codex: a block between marker lines
  in `config.toml` (backup first, the file must parse before and after, a `[mcp_servers.concord]` Concord did not add is
  left alone); undo removes the block only while it is what Concord wrote, line ends and BOM kept, byte-identical. The
  guide copies Concord's skills to `%USERPROFILE%\.agents\skills` and its helper agents, when the plugin has any, to `CODEX_HOME\agents` as TOML;
  an `AGENTS.md` note only with `--agents-note`, never when `AGENTS.override.md` exists. Other apps: the lines to
  paste, nothing written. Nothing changes without `--yes`.
- **`capabilities [--json]`** for the window. **The plugin marketplace file** (`plugin\.claude-plugin\marketplace.json`,
  in both plugins), so `claude plugin marketplace add <Concord>\plugin` and `claude plugin install concord@concord`
  work; the concord-ask skill's description is quoted (its YAML did not parse).

### Run a test plan without an AI app

- **`concord devbench status [--port N] [--json]`:** whether DevBench is enabled in the profile, its server switched on
  (the winning `config.json`, MO2's overwrite first), the game running, DevBench answering on `127.0.0.1` (ports from
  `config.json`, then the port its last start wrote to `runtime.json`, then 8920), its version, and a save loaded. One
  plain sentence says what is missing. Reads only; exit 0.
- **`concord devbench run ID [--set "NAME=VALUE"]... [--wait S] [--force] [--json] [--progress jsonl]`:** runs a plan
  `test export` wrote (`state\tests\<id>.scenario.json`) through DevBench's REST `scenario` tool, step by step, with a
  line per step and a plain result, then the Papyrus log check (`test check`) as a proposed result. Two placeholders come
  from the game (the speaker: the reference picked in the console; the next game hour); an action's parameters are given
  with `--set` (by placeholder text or parameter name). It refuses, in plain words and before any step, when DevBench is
  not enabled or switched off, the game is not running, nothing answers, no save is loaded, a menu blocks play, a value
  is missing, or the plan is not ready (`--force` runs it anyway). Writes only `state\tests\<id>.run.json`; holds no
  workspace lock. Exit 0 ran, 1 failed / refused / stopped, 3 DevBench busy with another scenario. The result is never
  recorded on its own: `test record` stays the user's call.
- Localhost only: the client talks to `http://127.0.0.1:<port>` without a proxy or an Origin header; no AI is involved.
  DevBench has no documented way to stop a scenario, so a timeout or a stop (the window's `gui\cancel` file) ends
  Concord's waiting and says the run may go on in the game.

### What the full Concord Desktop reads on top of the three parts before

All additive.
- **`perf status --json`:** the processor, the split and the plan, the helper list, `state` off | on | leftover, the
  watcher, the game's cores and priority, what is changed now: one object (the window's Performance mode page).
- **`session --list --json`:** the play sessions newest first (id, start, end, minutes, which logs, the next launch's note
  on how it ended), the ids `bisect --good / --bad` take; no session is an empty list, not an error.
- **`update status` writes `state\update-status.json`** (concord-update-status/1): the baseline's time, the mods new /
  changed / patched by others / removed, the work list and the hand edits' states (also when there is no baseline yet).
  **`update accept --why TEXT`** writes the reason as one ledger line (kind `update`, source `user` unless `--source`).
- **`capabilities`** also names the full screens' parts (tools-install, conflicts-summary, hotkeys-summary,
  decisions-json, devbench, perf, perf-status-json, session-list-json, update-status-json, update-accept-why).
- **`devbench run`**: the Stop is the same cancel file as every other command (`CONCORD_CANCEL_FILE` or
  `<workspace>\gui\cancel`), counted from the process's start, so a Stop pressed during the checks before the run counts
  too; an id with a folder part or `..` is refused.

### Small fixes before release

- **Long runs say how far they are.** `hccheck` prints a line at least every 20 seconds while houseCARL works: parts
  and plugins done so far ("4 of 12 part(s) done (1210 of 3689 plugins) - still working"); a first full check of a
  large list used to print nothing for about 12 minutes. `records` does the same while its reads run ("houseCARL
  reading quests, dialogue and script attachments (2 of 4 reads written)"). Nothing else in either command changed.
- **Setup questions:** `init` and `setup` now say the open setup questions are for setting Concord up with an AI app,
  and that without an AI app you can ignore them (also in `state\setup.md`).
- **Tool hints name the tool's own folder:** "not found" for houseCARL, ReSaver++, ffmpeg and Papyrus Pitfalls says
  "unzip it into its own folder inside Concord's tools folder (...\tools\houseCARL)", and so does `concord tools` when
  the tools folder is not there yet.
- **README: where the Companion is.** `ConcordCompanion-<version>.zip` is its own download on every site: an asset of
  the GitHub release, the optional file "Concord Companion" on Nexus and Dwemer (Nexus allows no archive inside an
  archive, so the Concord zip carries none). The README no longer points to a `companion\README.md` the zip does not have: it is inside the archive.
- 384 automated tests.

### Concord Desktop window polish

- **Every page scrolls.** The setup steps, the start page and the error pages scroll the window (mouse wheel, touchpad,
  PgUp/PgDn, Home/End, arrows, Space, the scrollbar); the step bar stays on top and each step's Back/Next row stays at
  the bottom, so Next is always in view. Before, a step taller than the window was cut off and its Next button out of
  reach. Long names in tables and panels wrap instead of pushing the page sideways; scrollbars are dark.
- **Concord's icon** in the title bar, the taskbar and Alt+Tab (16 to 256 px, `tools/desktop_icon.py`), and a **dark
  title bar**.
- **A start splash:** Concord's mark, "Starting Concord..." and a moving bar; after 10 seconds it says what it is still
  waiting for.
- **Size and place:** the first open fits a 1080p screen and is centred; the window opens again where it was closed (size,
  place, maximised), unless that screen is gone; a smallest size.

## 0.1.1 - 20 Dec 2026

### Community known fixes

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

### Crash and hang recorders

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

### A new user's first run: fixes from a fresh install of the release zip (20 Dec 2026)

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

### One houseCARL process limit per hccheck run (20 Dec 2026)

- The reuse path runs its facegen, dialogue and changed-plugin sweeps at once, and the base game's call beside them.
  Before, each could start `Processes` houseCARL processes of its own (up to 9 and ~18 GB with the default 3). Now
  every process HcCheck starts takes a slot from one pool (`HcCheck.Slot`), so a run's processes together stay within
  `Processes` (DefaultFor: 3 on 16 cores / 64 GB). `CONCORD_HC_PROCS=n` still sets it. A slot goes back only after
  its process has closed. A sweep that fails stops waiting for a slot at once (its cancel token).
- A full sweep (`--force`, or everything changed) already ran as one sweep in parts, so it runs the same as before.
- Tests: 3 new ones in `HangTests` (three sweeps of three workers peak at 3; CONCORD_HC_PROCS=1 runs one at a time;
  a cancelled wait ends at once and a slot goes back once).

### houseCARL calls that hang or die, dialogue in seed parts (20 Dec 2026)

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

### Companion: menu values and their read-back (20 Dec 2026)

- `concord live dump`: a menu option's `value` is now its current index (with `value_text`, the item), not null. The
  index comes only from the menu's dialog, so with `--no-dialogs` `value` stays null and `value_detail` says the dump
  needs dialogs; the dump's totals line counts those menus. `shown` is the text the option shows, from MCM Bridge or,
  when Bridge gives none, the menu script's `_strValueBuf` (SkyUI's `$Category Icon Theme` had none in the 20 Dec test).
- `concord live apply --write`: a menu change is read back by requesting its dialog again and comparing the index, so a
  change that landed says `set` (it said `set_unverified`: the check compared the option's shown text with the item's
  text, and SkyUI shows a short name for a long item, or Bridge gives no text). `before` / `after` are indexes, with
  `after_text`; `set_unverified` keeps a `detail` (no index read back, or another one).
- Companion DLL change: rebuild and reinstall it (`tools\package-companion.ps1`); `live status` asks for it by source hash.

### hccheck reuse for facegen and dialogue (20 Dec 2026)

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

### Review fixes: approvals, jobs, the open points, timing (19 Dec 2026)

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
- Merged two earlier rounds (settings, refs, deadkeys, which --conflicts, SkyrimDiag in session, annotations,
  freshness stamps, update fixes; updates plan, release check, upstream, skyrimnet budget,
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
- **Update fixes**: houseCARL's own instance and profile are checked before any record read
  (records-source.json keeps the instance); a version-only change is listed ("version", no redo work); `update
  accept` builds the sheets first, and a baseline without sheets says so instead of "new settings"; plugins added /
  removed and distributor files changed are listed per mod, and a plugin added or removed asks for `concord records`.

### Ops tools (18 Dec 2026)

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
