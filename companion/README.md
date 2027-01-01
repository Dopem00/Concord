# Concord Companion

An SKSE plugin that reads and sets MCM options in the running game, on request from Concord. It is a thin client of
**MCM Bridge**'s host API (`MCMBridge_GetHost`): Bridge hosts every SkyUI / MCM Helper menu natively and already handles
sessions, confirmation boxes, timeouts and pausing the game while it writes; the companion only drives it.

New in 0.2.2, and **not tried in the game yet**: with `--own` the companion works without MCM Bridge. See "Without MCM
Bridge" below.

- Needs: MCM Bridge (as THE MCM host - it replaces SkyUI's SKI_ConfigBase / SKI_ConfigManager and conflicts with MCM
  Unlocked), FLICK or SKSE Menu Framework, MCM Helper, SKSE, Address Library. A save must be loaded.
- Use it where MCM Bridge already hosts your MCMs. Reading sets no option, but it opens and closes every menu as you
  would by hand, so each mod's own open/close code runs. It writes MCM options only on
  `concord live apply FILE --write`; the command line does not ask again.
- GPL-3.0-or-later, like Concord (CommonLib and MCM Bridge's header are GPL-3.0). It is published with Concord: the
  source is `companion\` in the Concord repository, and the archive carries LICENSE, NOTICE and THIRD-PARTY-NOTICES.

## Requirements

- SKSE for the game's runtime, and Address Library for SKSE Plugins (the DLL is Address Library based and structure
  independent, made to load on SE 1.5.97, AE 1.6.x and 1.7.x). It has run in game on 1.7.104 only. Not for VR: MCM Bridge
  does not support it.
- MCM Bridge as THE MCM host (1.1.0 or 1.2.0), with FLICK or SKSE Menu Framework and MCM Helper.
- Not together with MCM Unlocked (it replaces the same SkyUI scripts as MCM Bridge). Never on a save made without MCM
  Bridge: if your list does not run MCM Bridge yet, bring it in with a new game.
- Concord of the same version: the companion carries Concord's version (`concord setup` and `concord live status` warn
  when they differ).

## Install (MO2)

Install `ConcordCompanion-<version>.zip` like any mod archive, in a profile where MCM Bridge hosts the MCMs (Concord
applies its changes there, with the user, on "apply"). The archive's root is the Data folder:

```
SKSE/Plugins/ConcordCompanion.dll
SKSE/Plugins/ConcordCompanion/README.md     (this file)
SKSE/Plugins/ConcordCompanion/LICENSE
SKSE/Plugins/ConcordCompanion/NOTICE
SKSE/Plugins/ConcordCompanion/THIRD-PARTY-NOTICES.md
```

The companion writes only into `Documents\My Games\Skyrim Special Edition\SKSE\ConcordCompanion` (below), never into
the Data folder.

## Uninstall

Uninstall: remove the mod in MO2. Nothing is stored in saves. You may delete
`Documents\My Games\<your Skyrim folder>\SKSE\ConcordCompanion`.

## Use

- `concord live status`: is the companion there, and which menus MCM Bridge hosts. `concord live dump [MENU...]`: every
  option of those menus (it opens and closes each menu, see above). `concord live apply FILE`: a dry run that says what
  it would set; `--write` sets it.
- `--write` is refused when the companion's version is not Concord's, when MCM Bridge is not a version the companion
  was tested on (1.1.0, 1.2.0), and, per option, when the option's id no longer matches and only its label and
  position found it (a mod update may have moved it). `--force` writes anyway.
- A write that timed out is reported `timed_out`: it may still land, so check the option in game.
- Undo: every `--write` prints an undo line. Its file, `<workspace>\state\live\<id>.undo.json`, holds the old value of
  each option it set; `concord live apply <that file> --write` puts them back. It is also written when the game closed
  in the middle. A key that was not bound before has to be removed by hand.
- `concord live stop`: ends a running dump or apply. It stops between two options, closes the menu and keeps what it has
  so far. A menu that does not answer can hold it for 15 seconds or more.
- `concord live diff OLD NEW [--out FILE]`: compares two dumps and lists every setting that changed, was added or is
  gone; changed text lines (clocks, "selected actor") stand apart. The game can be closed. Use it to see what a mod
  update did to your settings. OLD and NEW can come from two saves.
  It also writes a file with the changes that bring NEW back to OLD's values (`<workspace>\state\live\`, or
  `--out FILE`). Read that file before you use it and delete what is no setting: some mods have sliders that act at
  once, like a faction rank or a cheat. Then try it with `concord live apply FILE`, without `--write`.
- Loading a save, starting a new game or a long loading screen: a job that runs then stops with an error, and nothing more
  is set. Run it again once you are back in the game.
- `concord live keys`: every key in the mod menus of your last dump, and who else uses it. The game can be closed.
- `concord live key SETTING --key NAME`: shows the key of now, the new key and who else uses the new one. Nothing is
  changed. The same line with `--write` changes it, reads it back and prints an undo line. `--write` works only after
  that preview, and only while everything is still as the preview showed it. SETTING is an id from `concord live keys`,
  or words like `"Mod name / Open menu"`. `--none` removes a key where the menu allows it.
- `concord live page [DUMP] [--out FILE]`: one page with every mod setting of a dump and a search box, for your browser.
  The game can be closed. It shows the settings as they were when the dump was made.

## Without MCM Bridge (`--own`)

Put `--own` behind a `concord live` command, or set the environment variable `CONCORD_LIVE_HOST=own`. The companion then
calls the functions of SkyUI's own menu script, the ones the MCM window calls when you click.

- Nobody has tried this in the game yet. Use a test profile and a new game. Do not load a save made with MCM Bridge
  without it.
- Needs: SkyUI, SKSE, Address Library, and MCM Helper for the menus made with it. No MCM Bridge.
- When MCM Bridge is loaded, `--own` is refused. Leave it out then.
- It cannot read the choices of a menu option, only which one is set. To change one, Concord takes the list from an
  earlier dump made with MCM Bridge. Without such a list the change is refused.
- The game is not paused while it works. Stand somewhere safe, keep the menus closed, and do not save until it is done.

## For developers

- Built against the MCM Bridge 1.1.0 header (`include/MCMBridge/API/MCMBridgeHost.h`, unchanged from upstream). 1.2.0
  still exports `MCMBridge_GetHost`; its source is not published, so the first in-game `status` / single-menu `dump`
  is also the ABI check.
- Labels and states: Bridge's `acquire_data` leaves every option's label empty (1.1.0 publishes `rawLabel`, which only
  its localizer fills; 1.2.0 behaves the same in game) and most states too. The companion reads them from the open
  menu's own script, SKI_ConfigBase's `_textBuf` / `_stateOptionMap` (raw `$KEY` labels as the script passed them),
  when the script's `_currentPage` is the host's current page; what the host gives wins. Unit tests:
  `tests\run-option-reader-test.cmd`.
- Why a label is empty, per page: every dumped page with controls carries `label_read`: `ok` (with `labels_filled`),
  `no_script` (the menu's script buffers could not be read) or `other_page` (the script's page is another one), the
  last two with `label_detail`; and `labels_empty`, the controls still without a label after the read
  (`ReadScriptInto`, `src/OptionReader.h`).
- Which option a change means: `setting_id`, `state` or `label` (a `label` with the dump's `index` needs the same label
  at that index). An index alone names a slot, not an option, so a change with none of the three is `bad_request`
  ("dump the menu again ... make the change from the new dump").
- Page check: before matching, apply refuses a change when the host's current page is not the change's page (names
  compared exactly; the title page `""` must also have index -1), even after SetPage returned OK (the mod redirected):
  status `wrong_page`, the detail names both pages (`WrongPage`, `src/OptionReader.h`).

### Build and package

```
.\tools\package-companion.ps1 [-BuildRoot <build root>] [-NoBuild]
```

`<build root>` holds `build_plugin.ps1`, your own CMake + vcpkg driver (VS 2022, Ninja; not part of this repository):
`-BuildRoot`, else `CONCORD_BUILD_ROOT`, else a `Build` folder beside the repository. It takes `-Name`, `-Source` and
`-Triplet` and leaves the DLL in `<build root>\out\<Name>\build` with `configure.log` and `build.log` beside it; any
CMake build of `companion\CMakeLists.txt` with the `x64-windows-static` triplet gives the same DLL.

From a clean build (it removes `<build root>\out\ConcordCompanion\build`; vcpkg's packages stay in their binary
cache), ~3 min: `<build root>\build_plugin.ps1 -Name ConcordCompanion -Source <Concord repo>\companion -Triplet
x64-windows-static`, then `concord companion package`, which writes `release\ConcordCompanion-<version>.zip` and checks
it: exactly the five entries above with `/` separators; the DLL is x64, exports SKSEPlugin_Load and SKSEPlugin_Version,
calls itself ConcordCompanion and carries Concord's version (read back from SKSEPlugin_Version); no build paths in it;
the README names every requirement. A DLL of another version is refused. `-NoBuild` packages the DLL that is there;
`concord companion check [ZIP]` checks an archive again. `.\publish.ps1 -Package` checks it once more
and leaves it in `release\`: it is a download of its own and never goes into Concord's zip.

- Version: one number for both, Concord's `<Version>` in `src\Concord\Concord.csproj`. CMakeLists.txt reads it and
  passes it to the code as `CONCORD_COMPANION_VERSION` (`kVersion`: status.json, the log); `vcpkg.json` repeats it
  (a test keeps them equal).
- Source hash: the version stays the same between releases, so the DLL also carries a hash of the files it is built
  from (CMakeLists.txt, PCH.h, vcpkg.json, `src`, `include`; not this README) as `CONCORD_COMPANION_SOURCE` (`kSource`:
  status.json and every result, "source"). `concord companion package | check`, `concord setup` and `concord live
  status` compare it with the repository's companion source and ask for a rebuild when it differs.
- CommonLib comes from `<CommonLib path>` (cache variable `COMMONLIB_PATH`; vcpkg from `<your vcpkg>`); the build logs
  are in `<build root>\out\ConcordCompanion`.

### Protocol (files)

Folder: the SKSE log folder + `ConcordCompanion`, i.e. `Documents\My Games\Skyrim Special Edition\SKSE\ConcordCompanion`.

| File | Who writes it | What |
|---|---|---|
| `status.json` | companion | `{companion, source, hosts, bridge_loaded, bridge_version, state: idle / running <id>[: dump 34/234 <menu>], updated}` - at the main menu, around every job and at each menu |
| `request.json` | Concord (temp file + rename) | one request; the companion checks for it once a second |
| `requests\<id>.json` | companion | the request, moved here BEFORE it runs (a crash never runs it twice) |
| `results\<id>.json` | companion (temp file + rename) | the result |
| `results\<id>.partial.json` | companion | a running job's result so far: a dump every 15 s (`menus_selected`: how many it will read), a real apply after each option it touched. Removed once the result is there; one that is left is from a job the game closed on |
| `stop` | Concord | the id of the job to end; another job's id stops nothing. Removed when the job ends |
| `..\ConcordCompanion.log` | companion | what it did, failures with the host's result names |

Concord: `concord live status | dump [MENU...] [--no-dialogs] | apply FILE [--write [--force]] | stop` (MCP `concord_decisions action="live status"`, `"live dump"`, `"live apply"`, `"live stop"`) writes the
request, waits, and keeps the result in the workspace's `state\live\<id>.json`. `concord live key` sends an `apply` of one
change. A kept dump of named menus carries `asked` (the names), so that it is not taken for a whole one.

#### Requests

```json
{ "id": "optional", "action": "status" }
{ "action": "dump", "mods": ["mcm id, name or script", "..."], "dialogs": true, "timeout_ms": 15000 }
{ "action": "apply", "dry_run": true, "timeout_ms": 15000, "changes": [
    { "mcm_id": "Mod.esp::Menu", "page": "General",
      "option": { "setting_id": "", "state": "", "label": "Enable", "type": "toggle", "index": 12, "nth": 0 },
      "value": true } ] }
```

- `dump` without `mods`: every menu Bridge hosts. `dialogs: false` skips opening the dialogs (no ranges / items).
- `apply`: **`dry_run` defaults to true** - a real apply must say `"dry_run": false`. `value`: toggle true/false;
  slider a number (must be inside the dialog's range); menu an item's text or index; color `0xRRGGBB` or an integer;
  input text; keymap a key code 0 to 281 (unbinding stays manual). A value outside its range is `out_of_range` or
  `bad_value`, never cut to fit. `allow_fallback` (default true; Concord sends false on
  `--write` without `--force`): false refuses a change whose `setting_id` / `state` matched no single control.
- Option identity, most stable first: `setting_id` (MCM Helper / explicit id), `state` (state options), then `label`
  with the dump's `index`, or the `nth` control with that label and type. A change that names a `setting_id` or
  `state` which matches no single control, found by its label instead, carries `fallback` (why) in its result. Labels are raw (`$KEY` translation keys as
  the script passes them) - take them from a dump.

- `"host": "own"` (any action): work without MCM Bridge. Missing or `"bridge"`: through it. `status.json` lists what this
  companion knows in `hosts`; an older companion has no such list and would ignore the field, so Concord asks first.
  Menu ids of this way are `own:<plugin>|<form id>|<script>` and mean nothing to MCM Bridge.
- `choices` (in a change of a `menu` option, own way only): the item texts from an earlier dump. A list that does not fit
  what the menu shows now is `bad_value`.
- A keymap takes `-1` (no key) only where the option carries `can_unmap`.

#### Results

- Every result carries `host`.
- Own way: a dump's `menu` has `index`, `default` and `items_unknown: true`, no `items`. An `apply` that used the request's
  list says `choices_from: "request"`.
- Keymap options: `can_unmap: true` where the mod lets a key be removed. In an `apply`, `game_uses` names the game's own
  controls on the new key (missing when there are none, null when the game did not answer).

- `status`: `mods[]` - `mcm_id, name, script, owner_plugin, quest, page_scoped_state`.
- `dump`: `mods[]` with `status` (ok / partial / failed), `errors`, `pages[]` (`name, index`; `""` / -1 is the title
  page) with `options[]`: `index, type (text toggle slider menu color keymap input), label, state, setting_id, value,
  disabled, hidden`, and from the dialog `slider {start, default, min, max, step}`, `menu {index, default, items}`,
  `color {start, default}`, `input {start}`; `dialog_error` when a dialog did not open. `unknown_mods`: names Bridge
  does not host.
  A menu's `value` is its current index (what `apply` takes back) and `value_text` that item's text; the index comes
  only from the menu's dialog (the mod's OnOptionMenuOpen sets it), so with `dialogs: false` `value` is null and
  `value_detail` says so. `shown`: the text the option shows next to its label (Bridge's value, else the script's
  `_strValueBuf`), which need not be any item's text.
- `apply`: `summary` (count per status) and `changes[]`: `change` (the request's), `matched_by, index, type, before,
  after, status, detail`. Statuses: `set` (re-read and verified), `set_unverified`, `unchanged`, `would_set` (dry run),
  `not_found`, `disabled`, `skipped_text`, `out_of_range`, `bad_value`, `declined` (the mod asked to confirm
  and the option reads as before; a mod that had set it before its message gives `set` or `set_unverified`),
  `failed`, `page_not_found`, `unknown_mod`, `not_run`, `bad_request`.
  Also `wrong_page`: the host's current page is not the change's page (the mod redirected); nothing changed.
  `fallback_refused`: the change's id matched no single control and the request said `allow_fallback: false`; nothing
  changed. `timed_out`: the setter timed out; it may still land, so the option must be checked in game.
  A menu change reads its index back as the dump does, its dialog requested again: `before` / `after` are indexes
  (`after_text` the item), `set` when the index read back is the one asked for; `set_unverified` (with `detail`) only
  when the dialog gives no index or another one.
- `stopped`: the job ended on request, with how far it got; an apply's other changes are `not_run`.
- `error` on any result: the job could not run or stopped (Bridge not loaded / not ready, the game did not answer
  within 60 s - "timed out", not "load a save first" -, the host busy for 60 s, another save loaded while it ran). Every result
  also carries `companion`, `source` and `bridge_version` (MCMBridge.dll's file version, `unknown` without one).

### How it drives a menu

Every host call runs on the game's task queue (the API requires it); the worker thread waits for each completion.

- Dump, per menu: `OpenConfig` (the mod's OnConfigOpen) -> `SetPage("", -1)` and `SetPage(name, i)` for every page
  (OnPageReset) -> read the page's controls -> per slider / menu / color / input `Request*DialogData` (OnOption*Open:
  range, default, items; nothing is set) -> `CloseConfig` (OnConfigClose - many mods apply settings there, exactly as
  when the player closes the menu). The context is opened without `restore` (the game is not paused).
- Apply, per menu and page: `OpenConfig`, then for every change `SetPage` (a change may rebuild the page), find the
  control, then toggle `SelectOption`; slider `RequestSliderDialogData` + `SetSliderValue`; menu
  `RequestMenuDialogData` + `SetMenuIndex`; color / input likewise; keymap `RemapKey(index, code, "", "")` (Concord
  checks key clashes before it asks). Re-read and verify. `CloseConfig` at the end. With `restore` (Bridge pauses the
  game while it writes) unless it is a dry run.
- One call at a time: the next one is sent after the last one answered or timed out, so the companion never piles up
  Papyrus stacks. A call the game did not take in time (a loading screen) is withdrawn and never runs later. A call the
  host answers with BUSY never ran: it is sent again for up to 10 s.
- Never: a text option is never pressed (it is a button or a cycler); every confirmation box is declined; nothing runs
  without a request file.
- A call that times out or returns invalid data makes Bridge quarantine that menu for the session; the companion then
  ends the context (Bridge closes the menu) and begins a new one for the next menu.

### Limits

- No help texts (Bridge's data view has none) and no option -> script variable link (no probe mode): Concord's offline
  menu reading covers both.
- No globals / quest stages: DevBench reads those.
- Menus Bridge does not host (DLL menus: SKSE Menu Framework, PrismaUI, ImGui) are outside it; Concord reads those offline.

### First in-game test (in a test profile: MCM Bridge on, MCM Unlocked off, companion enabled)

1. Main menu: `status.json` appears with `bridge_loaded: true`; `ConcordCompanion.log` says the host API was found.
2. Load a test save. `concord live status`: the menus Bridge hosts.
3. `concord live dump "<one small menu>"`, compare with the MCM in game; then a dump of every menu (time it).
4. `concord live apply FILE` (dry run) for 3-4 options of one menu (toggle, slider, menu); then `--write`, check in the
   MCM, then apply the `before` values back.
