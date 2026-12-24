# Concord Capture (optional MO2 plugin)

Concord Capture is a Mod Organizer 2 plugin that keeps a history of what you install. Every time you install an
archive through MO2's normal window, it writes down:

- which archive it was (its file name and a fingerprint of its bytes),
- the archive's own version and its Nexus mod and file numbers,
- whether it went into a new folder, or you chose **Merge** or **Replace**,
- the FOMOD installer options you picked (with Remember Installation Choices installed).

It never installs anything itself, needs no AI, and **never goes online**. When it cannot tell something (a version
MO2 did not record, say), it asks you in its own window instead of guessing. Concord reads the history with
`concord installs show`, `gaps`, `choices MOD` and `join`.

It is SkySteward's capture companion by Piranha91, carried inside Concord with permission (see Credits).

## What you need

- Mod Organizer 2 version 2.5 (checked against 2.5.2). MO2 brings its own Python, mobase and PyQt6; nothing else to
  install.
- Optional: [Remember Installation Choices](https://www.nexusmods.com/skyrimspecialedition/mods/140678) by miere,
  so the FOMOD options are recorded too.

## Install

1. Copy the `concord_capture` folder into MO2's `plugins` folder (the folder beside `ModOrganizer.exe`), so you have
   `<MO2 folder>\plugins\concord_capture\__init__.py`.
2. Start MO2. Open **Tools > Concord Capture** (or click "Concord Capture" in the status bar) and choose
   **Enable capture**. Pick the folder it suggests: `<instance>\Concord\<profile>\installs`, inside Concord's
   workspace for your profile. Any folder outside the plugin and the mods folder works; then pass it to Concord with
   `--records`.
3. Install mods as usual. The status bar shows `capturing`, `recording…`, `N need details`, `N failed` or `problem`.
   Answer open questions in the Concord Capture window. Installations you cancel are not listed there.

Only installs made while the plugin runs are recorded. `concord installs gaps` lists folders the history does not
account for (installed earlier, while capture was off, or by a tool that copies files past MO2's installer).

## Settings (MO2 > Settings > Plugins > Concord Capture)

| Setting | Meaning |
| --- | --- |
| `capture_enabled` | Capture on or off for this instance. Off until you enable it. |
| `records_folder` | This instance's capture folder. |
| `instance_folder` | The folder holding `ModOrganizer.ini`, when MO2 cannot tell (rare). |
| `mod_installed_timeout_seconds` | How long to wait for MO2's "mod installed" notice before checking RIC (default 120). |
| `nexus_catalog_folder` | Concord's Nexus catalogue folder, read only (default `%LOCALAPPDATA%\Concord\nexus-catalog`, or `CONCORD_CATALOG_DIR`). |

There is no network setting: the plugin only reads Nexus pages that Concord's catalogue already holds on disk.
Concord's own catalogue fetches pages only when Concord's Internet switch is on.

## Files it writes (the capture folder)

`capture.json` (binds the folder to one MO2 instance), `journal.jsonl` (every observation, appended), `evidence\`
(copies of RIC saves), `ledger\installations-NNNNNN.json` (every published history, never overwritten) and
`ledger\LATEST.json` (which one is current). The format is SkySteward's (docs/MO2-CAPTURE.md and
docs/INSTALLATION-HISTORY.md in its repository); SkySteward's `records.py` reads these files as they are.

## Checks

- `py -3.12 -m unittest discover -s companion-mo2/tests -p "test_*.py"`: the engine's 113 tests (no MO2 needed).
- `py -3.12 companion-mo2/scripts/check_mo2_plugin.py --mo2 "<MO2 folder>"`: loads the plugin against that MO2's own
  mobase and PyQt6 and drives synthetic installs; it does not start MO2 and writes only to a temporary folder.
- Inside MO2, in a test instance (never your real one): the "Live validation" steps of SkySteward's
  docs/MO2-CAPTURE.md, with "SkySteward Capture" read as "Concord Capture".

## Concord Install (a second, separate plugin)

`concord_install` lets `concord mo2 queue` hand an archive you already downloaded to MO2's own installer, through
the MO2 Agent Control plugin's `call` (it registers as `ConcordInstall`). It has no window and no
settings, never goes online, and does nothing until the queue asks. It accepts only an archive inside MO2's downloads
folder and a mod name that does not exist yet. Install: copy the `concord_install` folder into MO2's `plugins` folder
beside MO2 Agent Control and restart MO2. Its tests: `python -m unittest discover -s companion-mo2/tests -p
"test_install_handler.py"` (no MO2 needed).

## Credits

Concord Capture is SkySteward's MO2 capture companion and engine by A Piranha (Piranha91),
https://github.com/Piranha91/SkySteward (commit c27cf8c4), ported with permission; Piranha91 is its co-author. These
files are GPL-3.0-only (each says so at its top); VENDORED.txt lists every original file and every change. The RIC
save format is read from Remember Installation Choices by miere; no RIC code is included. MO2, mobase and PyQt6 are
supplied by Mod Organizer 2 and are not bundled.
