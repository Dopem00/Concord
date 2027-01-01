# Patch search and the patch-candidates record

From SkySteward by Piranha91 (https://github.com/Piranha91/SkySteward, commit c27cf8c4): `skysteward/patchsearch.py`
and the patch-candidates kind of `skysteward/records.py`, ported with permission (GPL-3.0-only; Piranha91 is co-author).
SkySteward took patchsearch from SkyWright by the same author.

Finding a patch for two mods means searching several places, and each place answers a different question. Every find
is a **candidate, not a fix**: a file whose name or archive listing mentions both mods, a plugin that masters both, an
installer option the installer recommends. A candidate becomes verified or rejected only when a named check (its records
read against the conflict, a test in game, the author's page) says so, with its evidence. "No patch exists" is only ever
a statement about the places searched.

| Where | Command | What a find is |
| --- | --- | --- |
| A Nexus page held in Concord's catalogue: a file, or a path inside a file's archive | `concord patches search` | a file naming both mods |
| A Nexus page nobody named: an archive filename or a declared dependency | saved WHAM discovery (`--discovery`) | a page to read; never a candidate by itself |
| This PC: active, switched off, another MO2 list, a download by name | `concord patches local` | a plugin mastering both |
| The download folder, never installed | `concord patches pool` | a plugin that would install now |
| An installer you already ran | `concord patches fomod` | a recommended option you did not take |

## concord patches search

```
concord patches search --pair "Alpha.esp=9101=Alpha|Alfa" --pair "Beta.esp=9102=Beta" [--hub 9200]...
    [--discovery saved-wham.json]... [--known "Alpha.esp,Beta.esp=Alpha - Beta Patch.esp=9200"]
    [--merge earlier/patch-search.json] [--offline] [--max-requests N] [--store DIR] [--out NEW-FOLDER]
```

Each `--pair` is `PLUGIN=NEXUS-MOD-ID=TERMS`, aliases after `|`. Concord ships no alias table: the spellings are yours.
`--hub` names more pages to hold and search (patch collections). Without `--offline` each page is asked for once
through the catalogue (`concord catalog add`), at most `--max-requests` attempts per page; with `--offline`, or when
Concord is offline (`CONCORD_OFFLINE`, the window's Internet switch), nothing is asked and only what the catalogue
already holds is searched. `--discovery` adds the pages a saved WHAM result names; it never starts WHAM.
`--known` runs the same search on the page of a patch you know exists: if the search cannot find that one, its
"none found" proves nothing, and the record says so.

The evidence folder (default: the workspace's `decisions\patch-search\<A>+<B>-<time>\`, never reused) holds
`query-N.json` (the call as a Concord command line, its exit code and answer), `response-N.json` (the answer) and
`patch-search.json`.

### patch-search.json (schema 1, SkySteward's format)

Top level: `pairs[]`, `knownAnswer`, `build`, `provider`, `providerLaunch`, `createdUtc`, and `mergedFrom` when merged.
Each pair: `pair`, `queries[]`, `hits[]` (`file`, `pageId`, `fileId`, `version`, `status`, `category`, `source`,
`contentPaths`), `hitMeaning`, `searchedPages[]` (page, freshness, age), `oldestCheckedAt`, `unreadSources[]` (every
archive listing not read, every page the catalogue does not hold, each answer whose coverage could not be read; always
written, so an empty list really means everything was read), `notCovered[]` (what this search never reads: page prose,
pages outside the catalogue, files hosted elsewhere), `result`, `absence` (`claimable` and `why`), `nexusModIds`, and
`discovery[]` when WHAM results were given.

`absence.claimable` is true only when no hit was found, every searched page and listing was read and every call
answered; even then it is about the searched pages, never about Nexus as a whole. An incomplete WHAM discovery makes
it false.

Differences from SkySteward's record, all because Concord runs the catalogue inside its own process:
- `queries[].tool` keeps SkySteward's values `nexuscatalog catalog` and `nexuscatalog search` (SkyWright's review reel covers a
  pair only by those two names); `queries[].ranAs` is the Concord command line that ran.
- `provider` is "Concord catalogue (ported from SkySteward nexuscatalog)"; `build` names the Concord assemblies that
  answered and their sha256 (SkySteward's: the nexuscatalog program's assemblies).
- `providerLaunch` says `offline` and, new, `offlineReason` (the `--offline` flag or Concord's offline sentence).
- `query-N.json` carries `argv` as the equivalent `concord catalog ...` words; `stderr` holds a refusal's sentence.

## concord patches candidates

```
concord patches candidates build [--search patch-search.json]... [--local HITS.json]... [--pair A.esp B.esp]... [--previous FILE] [--out FILE]
concord patches candidates check FILE...
concord patches candidates new [--out FILE]
concord patches candidates mark FILE --pair A.esp B.esp --file NAME --status verified|rejected|candidate [--found-by KIND]
    --by WHO --what CHECK --evidence PATH|URL... [--date YYYY-MM-DD] [--out FILE]
```

`build` writes one record per pair (SkySteward's `patch-candidates` kind, schema 1). With nothing named it reads every
patch-search record in the workspace's `decisions\patch-search\` (the newest one stands for a pair) and the hit lists
`patches local | pool | fomod` left in `state\patches\`. Per pair:
- `searches[]`: one per place, each with `kind` (`nexus-catalogue`, `local-masters` from patches local,
  `download-archives` from patches pool, `installer-options` from patches fomod, `other` for WHAM), `date`,
  `unreadSources` (a count; a hit list that says it is incomplete without naming what it missed counts one), `what`,
  and `evidence` (the file and its sha256);
- `candidates[]`: every find with `file`, `status` (`candidate` to start), `foundBy`, `where`, and for a local find the
  sha256 of its bytes. A local hit belongs to the pair when its own pair or its header masters name both plugins. A
  WHAM lead is a page to read, not a candidate (SkySteward's rule), so it is a search, not a candidate;
- `absence` when nothing was found: claimable only when every search read every source and the Nexus catalogue search
  itself allowed it. Local places alone never allow "no patch".

`--previous` carries verified and rejected marks from an earlier record forward (same pair, file and place), so a
rebuild never loses a check. `mark` moves one candidate to verified or rejected with the check that decided it (who,
what, when, evidence: a file gets its sha256, a page link the date read), or back to candidate; it writes a new file
and refuses a result that would not hold. `check` reads records and names every problem in one sentence each (exit 2);
it judges shape and honesty, never whether a candidate is good. A record is never overwritten.

Not here: reading a candidate's records against the conflict (houseCARL's record tools do that), searching Nexus as a
whole, and files hosted outside Nexus.

Which pair a local hit belongs to (`candidates build`): a hit whose `detail.pair` names the pair, or whose plugin
masters both; an installer option (`fomod`, no masters) when its own condition names one plugin of the pair and the
condition or the plugins of the mod that holds the installer (`detail.modPlugins`) name the other. A `local` list made
with `--pair` is a search only of the pairs it was asked (`detail.pairsAsked`; an older list: the pairs its hits name),
so a pair it never looked for does not count it as a place read. A list without `--pair` (survey) looks only at the
patches other MO2 lists ship; the pool and fomod lists stand for every pair.
