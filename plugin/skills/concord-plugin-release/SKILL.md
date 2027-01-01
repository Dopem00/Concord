---
name: concord-plugin-release
description: Release an SKSE plugin or a port as its author - a fresh repository with a public identity set repo-local only, LICENSE / NOTICE / THIRD-PARTY-NOTICES, the release archives and page pictures made by Concord, the release check (account, real name, e-mail and local paths in DLL / PDB / zips, licences, layout, shipped DLL = tagged source), the page texts and a publish checklist that stops before anything is posted. Use when the user wants to publish a DLL they built or ported (Nexus, GitHub, another site).
---

# Concord: release an SKSE plugin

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

- A DLL the user built or ported is ready to go public.
- A new version of a released plugin (same steps; a new tag).

## Commands

| What | MCP | CLI |
|---|---|---|
| Release archives + SHA256SUMS, then the check over them | (CLI only) | `concord release package --dll F --pdb F --version V --name N --docs DIR` |
| Page pictures 1920x1080, 1300x372 header, 1280x640 social | (CLI only) | `concord release art --title T --subtitle S --line L [--mark --node N... \| --logo FILE] [--footer F]` |
| The full release check | `concord_release action=release paths=[...] dll= rebuilt= repo= tag=` | `concord release check PATH... --dll F --rebuilt F --repo DIR --tag T` |
| Other authors' code: permission, decision, sent state | `concord_release action="upstream status"` | `concord upstream status` |

## Steps

1. **A fresh public repository**, never the private working one (its history holds private names and paths):
   - `git init` in a new folder; copy only the source that ships.
   - The public identity **repo-local only**: `git config user.name "<public name>"` and
     `git config user.email "<id>+<name>@users.noreply.github.com"` inside that repo. Never `--global` (the global
     identity stays the private one, and the release check looks for it).
   - `git log --format="%an <%ae>"` shows only the public identity.
2. **Licence files** in the repo and beside the DLL:
   - `LICENSE`: the licence the plugin is under (linking CommonLibSSE NG means GPL-3.0-or-later for the DLL);
   - `NOTICE`: who made what - for a port, the original mod, its author, link and licence first, then the port;
   - `THIRD-PARTY-NOTICES`: every library compiled in (CommonLibSSE NG, spdlog, fmt, xbyak, ... with their licence
     texts; vcpkg's `share/<pkg>/copyright` files have them);
   - a port of someone else's code: their licence file kept (e.g. `ORIGINAL-LICENSE.txt`) and their permission read
     and dated (`upstream`).
3. **Build from the tag**, Release, with no private paths: the PDB named without a full path (`/PDBALTPATH:%_PDB%`),
   no absolute paths in logs or asserts. Tag the commit the build comes from.
4. **Archives:** `release package` with the DLL, the PDB, the version, the archive name and a docs folder holding
   README, LICENSE, NOTICE, THIRD-PARTY-NOTICES. It writes `<name>-<version>.zip` (SKSE/Plugins layout),
   `<name>-<version>-pdb.zip`, `SHA256SUMS`, and runs the release check over the zips (its report in %TEMP%: it names your account and paths, so it never
   sits beside the archives).
5. **Pictures:** `release art` with the mod's name, a subtitle (what it is, which game versions) and one or two lines
   (requirements, "port of X by Y"). Plain text cards by default; `--logo FILE` puts your own logo beside the text on the
   designed navy cards, `--mark` draws a mark by code instead (`--node NAME`, up to 8, labels its orbit; it also writes
   the mark alone at 512x512), `--footer` adds a bottom band. Look at the files before using them.
6. **The full check:** `release` over the zips and the repo folder, with `dll=` + `rebuilt=` (a second build from the
   tag: SAME-CODE expected) and `repo=` + `tag=` (the working tree equals the tag). It looks for the account name, the
   real name and e-mail (git's global identity unless the CLI's `--name` / `--email` give others), `C:\Users` and every local path,
   ASCII and UTF-16, in every file, zip member and member name. Fix every ERROR; explain or fix every WARNING; run it
   again.
7. **Page texts:** what it does, requirements with versions, install / uninstall, what was tested and on which game
   version (only what was really tested), credits (the original author first for a port), permissions, changelog.

## Publish checklist - STOP before every post

- [ ] release check: no ERROR; the report and the file list shown to the user
- [ ] the user approved the release (version, texts, pictures, files)
- [ ] **STOP** - GitHub: push the public repo and the tag, the release with the two zips and SHA256SUMS - only on the
      user's yes for this post
- [ ] **STOP** - Nexus / other sites: each upload on its own yes (a post is public at once and may be cached)
- [ ] a message to another author: drafted in `upstream`, sent only on the user's yes, then marked sent
- [ ] the published files' sha256 = SHA256SUMS (download them back)

## Stop points (the user decides)

- Everything that leaves the machine: pushes, releases, uploads, messages, page edits.
- A port or a re-upload of someone else's work without a clear permission: ASK-FIRST, nothing ships before the
  author's yes.

## If it fails

- `release package` NOTE "no LICENSE": the docs folder lacks it; the check calls that an error for a DLL.
- The check finds the account or the real name inside the DLL or PDB: build paths or an `__FILE__` macro; rebuild
  from a folder outside the user profile with the PDB path trimmed.
- `release art` warns that a picture drew almost nothing: the font is not installed; pass an installed family name.
