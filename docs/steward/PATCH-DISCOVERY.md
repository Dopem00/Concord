# Patch discovery: patches already on this PC

Ported from [SkySteward](https://github.com/Piranha91/SkySteward) by Piranha91 (docs/PATCH-DISCOVERY.md at commit
c27cf8c4), with permission; Piranha91 is co-author of these parts (GPL-3.0-only, see each file's header). SkySteward took
the three tools from SkyWright by the same author.

Finding a patch for two mods is a search over several places, and each place answers a different question. Every
command here returns **candidates** and says what it searched and what it could not read. None of them establishes
that a candidate repairs a particular conflict. Nothing here uses the network or AI, and nothing is installed or changed.

| Where a patch may be | Command | What a hit means |
| --- | --- | --- |
| Already on this PC as a plugin: active, installed but off, or in another MO2 instance; a download whose name fits | `concord patches local` | A plugin whose header lists both plugins as masters (a download: only its name fits). |
| In the download folder, never installed | `concord patches pool` | A plugin inside an archive no instance installed, whose masters are all active now (or one short). |
| Inside an installer you already ran, as an option you did not take | `concord patches fomod` | An option the installer itself recommends for your active plugins, whose files are not installed. |

Nexus pages (the catalogue), WHAM and author reading come in later Steward lanes.

## Candidate and remedy

- A **candidate** is a lead: a master pair, a name match, an installer's recommendation. Mastering both plugins says
  they needed reconciling about something, not about the conflict in question.
- A **verified remedy** is a candidate a named check has shown to address the conflict: its records read against the
  conflicting records (houseCARL's record tools, `concord plugin diff`), or a runtime test (DevBench). These commands
  never do that check.

## Coverage

"No patch exists" is only ever a statement about what was searched. Each hit list has `sourcesSearched`,
`sourcesNotSearched` (each with `why`) and `complete`; `complete` is false when a search root, an instance or the
download folder could not be read or was not named, when `patches local` had no other MO2 list to read, and when a hit's
bytes could not be read.

## Commands

```
concord patches local [--pair A.esp B.esp]... [--roots "DIR;DIR"] [--downloads DIR | --no-downloads] [--profile P] [--list N] [--out FILE]
concord patches pool  [--roots "DIR;DIR"] [--downloads DIR] [--7z EXE] [--jobs N] [--max N] [--list N] [--out FILE]
concord patches fomod [--mod TEXT] [--downloads DIR] [--7z EXE] [--jobs N] [--list N] [--out FILE]
```

- The target is the workspace's MO2 instance and profile (`--profile` names another profile of it). The workspace's
  ignored mods (`concord ignore`) stay out of the target's active plugins.
- `--roots`: folders swept to depth 3 for OTHER MO2 instances. Default: this Windows user's MO2 instances
  (`%LOCALAPPDATA%\ModOrganizer`). The workspace's instance is always read. A curated list that ships a patch for the
  pair is a second opinion; one that ships both mods without a patch is reported as that.
- `--downloads`: default the instance's download folder. `local` reads only the `.meta` files there (archive names);
  `pool` and `fomod` open archives.
- `local` without `--pair` runs the cross-list survey: plugins active in another list but not here, those that would
  apply now (every master active here) and those one master short. It leaves out tool-generated plugins (DynDOLOD,
  Synthesis and similar output): they describe the list they were generated for and must be regenerated, never
  imported. A plugin that masters only the base game and USSEP is a mod, not a patch, and is left out of "the answer".
- `pool`: every archive in the download folder that no MO2 instance under the roots installed (by meta.ini
  `installationFile`) is listed with 7-Zip, its plugins (at most 60 per archive) extracted into a fresh temp folder,
  their headers read and the folder deleted. An entry named `.esp` that is a folder (FaceGen, voice) is skipped.
- `fomod`: for every enabled mod whose source archive is still in the download folder, the installer's
  `fomod\ModuleConfig.xml` is read and replayed against what is on disk. Before it reports a mod it checks itself: every
  required file of the installer must be found in the folders installed from that archive (the trust test); a mod that
  fails is named and not judged. Tiers: WRONG-VARIANT (an exclusive group where the option taken does not match this
  load order and this one does), ABSENT, INACTIVE (on disk, not switched on), NO-PLUGIN (the option ships no plugin).
- 7-Zip: `--7z EXE`, else the path set with `concord tools set 7z PATH` or Concord's tools folder, else PATH, else
  7-Zip's install folder. Archives are untrusted: they are only listed, read to memory or extracted into a fresh temp
  folder; nothing in them is run.

## The hit list (schema 1)

Each run writes `state\patches\patchfind.json`, `poolprobe.json` or `fomodprobe.json` (or `--out FILE`), the same
shape as SkySteward's, so SkySteward's tools and SkyWright read it as it is: `schemaVersion`, `probe`, `mode`, `complete`,
`generatedUtc`, `sourcesSearched[]`, `sourcesNotSearched[]`, `counts` (`judged`, `unjudgeable`, `hits`), `hits[]`,
`unjudgeableItems[]`, `detail`. A hit has `file`, `kind` (`active`, `installed`, `other-list`, `download-name`,
`pool-archive`, `fomod-option`), `where`, `masters`, `detail`, and `sha256`/`bytes`/`hashSource` of the exact bytes that
would be installed. A hit whose bytes were not read has `sha256: null` and an `unhashedReason`, so a name can never stand
in for a content hash. Hits are written in a fixed ordinal order, whatever the number of jobs.

## Differences from SkySteward

- Concord's own MO2 and plugin header readers (`Mo2/Instance`, `Mo2/Profile`, `Mo2/ModMeta`, `Formats/Esp`) replace
  SkySteward.Mo2, as Concord takes no code derived from houseCARL. Active plugins = plugins.txt's ticked ones plus the
  five base masters and Skyrim.ccc entries present in Data.
- An instance found under two roots is read once; an instance whose mods folder is a relative path or gone is named
  as not searched (by every command, not only `pool`).
- 7-Zip gets its arguments as a list with `--` before the archive, so an archive or entry name cannot change the command;
  the listing is read as UTF-8; the installer XML is read with DTDs ignored.
- `fomod` matches an `installationFile` written as a full path by its file name, like the others.
- One library call per command (`Concord.Core.Steward.PatchFind`) instead of three programs.
- Two fields SkySteward's hit lists do not have, for `patches candidates` (added at the merge of the port lanes): a `fomod` hit's
  `detail.modPlugins` names the plugins at the root of the mod folder that holds the installer, and a `local` list made
  with `--pair` names the pairs it was asked in the list's `detail.pairsAsked`. Readers of SkySteward's schema ignore both.
