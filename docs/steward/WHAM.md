<!-- Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
docs/WHAM.md at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
Talks to WHAM nexus-api-tool by Cecell (https://github.com/cecell/wham-nexus-api-tool, GPL-3.0) through its
command line only; no WHAM code is included.
Changes from the original: Concord's command names, tool places, Internet switch and folders. -->

# Nexus lookups (`concord nexus find-file | dependents`, `concord patches wham`)

Two questions, the method of [WHAM nexus-api-tool](https://github.com/cecell/wham-nexus-api-tool) by Cecell:

- `search-files` (`concord nexus find-file NAME`): which indexed Nexus archives contain this exact filename?
- `dependents` (`concord nexus dependents MODID`): which pages declare a dependency on this mod?

Both give **candidate pages to inspect**, not verified patches.

## Since 0.2.0: Concord asks Nexus itself

Concord runs WHAM's two queries itself (src/Concord.Core/Steward/Wham/NexusLookup.cs, ported from WHAM's
src/main.cpp at 68459fb5, GPL-3.0): `modFileContents` with WHAM's `fileNameWildcard` filter over mod ids 1-999999
(split in halves above 10,000 results, pages of 80), and `legacyModsByDomain { modRequirements { modsRequiringThisMod } }`
50 at a time. Both go to Nexus's keyless GraphQL endpoint (`https://api.nexusmods.com/v2/graphql`, no API key, no
account), one request per 3 seconds (WHAM's pace), with the catalogue's retry rules (three attempts; 429, timeouts,
5xx and unreadable answers again after 2 s, 8 s or Nexus's Retry-After up to 60 s).

- Nexus's wildcard filter also matches longer names that contain the same words ("... + CEO Windhelm patch.esp" for
  "... patch.esp"). Concord keeps the exact name and counts the others in `coverage.otherNames`; they do not make
  the answer incomplete.
- The record is the one described below (schema 1) with `provider` "Concord (from WHAM's method)", `tool` naming
  Concord, its version and WHAM's method, and `calls` holding each GraphQL request (its variables) and Nexus's raw
  reply (`status`, `body`, `error`) instead of a WHAM process's streams. Records WHAM's program made still read.
- The Internet switch: offline (`CONCORD_OFFLINE`, `--offline`, the window's Internet = Never or "Not now") nothing is
  asked; the newest saved answer to the same question (the same file name in any case, or the same mod id) is shown
  with its date (exit 0, or 1 when that answer was incomplete); with none, the command refuses (exit 2).
- `--use-wham-exe` runs WHAM's own program as before (the rest of this page), for a comparison. `--tool`, `--state`
  and `--timeout` belong to it. The window never runs it.
- MCP: `concord_scan action="lookup find-file" target=NAME` / `action="lookup dependents" target=MODID`
  (per-command name `concord_lookup`), or `concord_steward action=patches args=[wham, ...]`.

## WHAM's own program (`--use-wham-exe`)

WHAM owns the Nexus queries, their paging inside one call and its request pacing. Concord owns the saved evidence
record and its handoff to patch search.

## Setup

Install WHAM yourself from its releases (0.5.2 or newer; `nexus-api-tool.exe`, one file). Concord looks for it in this
order: `--tool PATH`, the `CONCORD_WHAM` variable, the path set with `concord tools set wham PATH`, Concord's tools
folder (the program up to three folders down), then `PATH`. A `--tool` or `CONCORD_WHAM` that names nothing is refused,
never replaced by another copy; a remembered path that is gone is noted and the search goes on. Only
`nexus-api-tool.exe` itself is taken, never a `.bat` or `.cmd` wrapper.

Both commands use Nexus's keyless GraphQL API. Concord runs WHAM without `NEXUS_API_KEY`, without `NEXUS_GAME_ID`
and without WHAM's test replay variable, and always passes `--game skyrimspecialedition`. It offers no download,
upload or page-edit command.

**Offline.** While Concord is offline (`CONCORD_OFFLINE=1` or `--offline`), WHAM is not started at all: the command is
refused before anything runs or is written. If the switch is turned on during a long `dependents` run, the next call
is not started and the record says why. `concord patches wham read FILE` works offline.

## Commands

```
concord patches wham search-files --name "Alpha - Beta Patch.esp" [--max-results 1000]
concord patches wham dependents 9101 [--page-size 200] [--max-pages 5]
concord patches wham read FILE
    [--out FILE] [--tool EXE] [--timeout 600] [--state DIR] [--format text|json] [--offline] [--workspace DIR]
```

`--name` is a complete filename, without a folder or wildcards (WHAM matches it case-insensitively). `search-files`
returns at most `--max-results` files (1-10000). `dependents` follows `next_offset`, asking `--page-size` rows (1-200)
per call for at most `--max-pages` calls (1-100). These are result and page limits, not request budgets: one WHAM
call can make several requests. Every call, the version check too, has a timeout (seconds, 1-3600); a call past it is
stopped together with what it started, and its output so far is kept. A failed call is never retried automatically.

The record is a **new file**, never written over one: `--out FILE`, else
`<workspace>\decisions\patch-search\wham\<command>-<name or id>-<UTC time>.json`. WHAM's usage log and pacing state are
kept in one per-user folder, `%LOCALAPPDATA%\Concord\wham-state` (`--state DIR` to change it), so pacing holds across
runs and workspaces; never in the folder beside WHAM's program.

Exit codes: `0` the enumeration finished with consistent coverage (within the limits below); `1` saved, but incomplete
(the record keeps every accepted page and the reasons); `2` refused: bad arguments, no WHAM, offline, an existing
`--out`; nothing was started or written.

An empty finished search has `total: 0` and `complete: true`. An unanswered one has `total: null`, `complete: false`
and a reason; it must never be read as an empty search.

## Discovery record, schema 1 (unchanged from SkySteward)

| Field | Meaning |
| --- | --- |
| `schemaVersion`, `provider`, `game`, `createdUtc` | 1, `WHAM nexus-api-tool`, `skyrimspecialedition`, start of the observation in UTC. |
| `query` | `command` plus `name`/`maxResults`, or `modId`/`pageSize`/`maxPages`. |
| `tool` | Program path, its SHA-256, and the verified version (null when verification failed). |
| `calls[]` | Each argv, start/end UTC, exit code (null: could not start or timed out), raw stdout and stderr; the `--version` call too. |
| `candidates[]` | `modId`, `sourceUrl`, `basis`; archive matches add `fileId`/`path`, dependents add `name`/`notes`/`requiresModId`. |
| `pageIds[]` | The distinct Skyrim SE candidate mod ids, in discovery order. |
| `hitMeaning` | A match is a candidate page; it establishes neither that a patch exists nor that it fits. |
| `coverage.complete` | This query's enumeration finished consistently; never "all of Nexus", never proof that no patch exists. |
| `coverage.total`, `returned` | Last valid reported total (null before a valid reply); accepted raw rows, skipped ones included. |
| `coverage.unreadSources[]` | Each failed, short, truncated or inconsistent answer, an exhausted page limit, or the Internet switch, with `source` and `why`. |
| `coverage.notCovered[]` | Permanent limits: unindexed archives, other spellings and page text, undeclared dependencies, files hosted off Nexus. |
| `coverage.skipped[]` | Dependents of another game, with their ids and the reason. |
| `coverage.modRange` | The mod id range WHAM reports for a filename search. |

A malformed row or inconsistent paging invalidates that page (its raw reply stays in `calls`); earlier accepted pages
survive. A changed total or a repeated row makes coverage incomplete. A rate limit (WHAM exit 3) keeps WHAM's raw
`retry_after` and stops. Unknown reply fields are tolerated; missing required fields, wrong identities or
non-progressing offsets never become an empty answer. The same files are readable by SkySteward's patch search
(`--discovery`) and by Concord's (lane 3, `patches search`).

## Provenance and tests

The command-line and JSON contract was read from WHAM v0.5.2, revision `903e0dad0054c86197e9cd8eef0bf4bf1397b5a4`
(`README.md`, `src/main.cpp`); its GraphQL calls send no API key (`graphql()` in main.cpp). Versions above 0.5.2
are accepted on the strength of the required fields, without a claim that they were tested.
`tests/Concord.Tests/StewardWhamTests.cs` carries SkySteward's 15 tests (synthetic v0.5.2 replies, the shell-free
process runner) and Concord's own (offline, the switch mid-run, tool places, folders). No test calls Nexus or needs
WHAM. Live WHAM against Nexus has not been tested.
