# What changed since I reviewed this patch?

Patch tracking, ported from [SkySteward](https://github.com/Piranha91/SkySteward) by Piranha91 (`docs/PATCH-TRACKING.md`
at commit c27cf8c4, GPL-3.0-only), whose record models were adapted from the same author's
[HappyCRappy](https://github.com/Synthesis-Collective/HappyCRappy). Reused with permission; Piranha91 is co-author of these
parts. The wording of the results is SkySteward's.

A patch was made against one version of the mods it patches. After an update or a reorder, the question is which of
the patch's changes still hold. Concord keeps, per tracked patch, an **observation**: what the patch carries, every
record it shares with the plugins it patches, who wins each one, and the field values of every provider, read through
houseCARL. A later observation is compared with the one somebody **reviewed**. Only an explicit review moves that
baseline; a capture or an import never does. Nothing here enables plugins, changes their order or writes game files.

## A full update

The records go to the workspace's `decisions\patch-tracking\` (or where `--out` says); every file is new, never
overwritten.

```
concord patches track --patch "Door Patch.esp"
concord patches capture --patch "Door Patch.esp" --include Expansion.esp
```

`track` reads the profile (the active plugins in load order, their files' SHA-256, their header masters; the same
document SkySteward calls profile facts) and records which patches this profile tracks. Repeat `--patch`, or take
HappyCRappy's tracked list with `--settings Settings.json`. `capture` then does what SkySteward's assistant did by hand:

1. a plan for the patch (`plan.json`, a new evidence folder);
2. every houseCARL call the plan and the answers so far still need, round by round (the patch's override tree, the
   whole inventory of the patch and of each plugin that shares a record with it, then the missing providers' bodies,
   at most 100 FormIDs per call), each answer saved whole as JSONL;
3. houseCARL's load order status, saved as `status.txt`;
4. the observation, `snapshot.json`, checked against the facts: same instance and profile, same epoch on every answer,
   counts equal, nothing paged, the order of each override tree equal to the profile's.

The answers are read line by line and the observation is written record by record, so a big patch does not need its
records in memory all at once. Measured on a list of 151 mods: a small patch 2 minutes, 0.6 GB in Concord and 1.4 GB
in houseCARL; a patch that shares records with many large mods 11 minutes, 1.7 GB in Concord and 2.1 GB in houseCARL,
and a capture folder of 2 GB; comparing two of those readings took one minute and 1.2 GB. Nearly all of the time is
houseCARL reading. When memory runs out the capture says so and removes its unfinished folder (a folder named with
`--out` stays); run it again when more memory is free.

houseCARL is only read. Before the first call Concord checks that houseCARL reads the instance and profile the facts
describe (its usual binding check). Add any other updated plugin with `--include` on every capture, even one with no
record in common with the patch; this is also how an inherited master joins the outside search. Large masters make
this expensive; `--patch-only` skips the outside inventories. A capture that still owes calls after eight rounds stops,
writes what is owed to `requests.json` and makes no observation.

The step-by-step form stays: `patches plan --track T --patch P --out DIR`, `patches next --plan DIR\plan.json` (prints
the owed calls), `patches capture --plan DIR\plan.json --status STATUS.txt`. Optional on both forms: `--history` (an
installations ledger, schema 2: each plugin's folder with its recorded install events) and `--age` (a patch-age report
for the same facts). Neither proves which archive supplied a surviving file.

### Record an explicit review

Only when someone has checked the named scope. If the patch was edited during that work, capture the finished state
first.

```
concord patches compare --current <capture>\snapshot.json
concord patches review --snapshot <capture>\snapshot.json --id door-1 --by Tester --basis user-preference --scope "Harbour door position and lock" --decision "Keep lock 5" --reason "My preferred lock difficulty"
```

Other bases are `assistant-judgement` and `test-result`. `--evidence FILE` (repeat) links other checks.
`--dismiss 000802:Base.esm` records a decision about one record of this snapshot; it carries through only while that
record's evidence is unchanged and has no coverage notes. For the next review add `--reviews <latest decisions file>`:
the earlier entry is marked superseded in the new file and the old file stays as it was.

### After the update

```
concord patches capture --patch "Door Patch.esp" --include Expansion.esp --previous <first capture>\snapshot.json
concord patches compare --current <new capture>\snapshot.json --reviews <latest decisions file>
```

`--previous` follows records the patch dropped and keeps the earlier participants in the search; it does not choose
the baseline (the review does). Without a review, `--before <snapshot>` compares two observations.

### Reading the report

Per record: the contributors before and now, `winner changed`, `contributor order changed`, contributions added or
removed, deletions, and for each plugin below the patch a four-way field comparison (`patchFields`):

| Field | Expansion before -> after | Patch now | Winning value | What to inspect |
| --- | --- | --- | --- | --- |
| Placement.X | 10 -> 20 | 10 | 10 | `matches earlier value — review`: the patch keeps the old position. Does the door still line up? |
| Lock.Level | 0 -> 0 | 5 | 5 | `independent patch difference`: the patch's own choice, untouched by the update. |
| Placement.X after the patch's own update | 10 -> 20 | 20 | 20 | `forwards current value`. Other fields still need their own checks. |

Outside the patch, a record two participants shared with equal values and now disagree on is a `new disagreement`,
but only when the earlier observation searched the same plugins completely; with less, the report says `present now,
previous state unknown`. A coverage note is never a clearance: a missing value does not prove a removal or an
agreement. World and cell records are listed under `skyWright` for a look at the place itself.

## What Concord changed from SkySteward's version

- **Field projection (houseCARL 2.2.3).** Body reads ask for `project.depth=4`; at houseCARL's default depth a
  placement's position and every list are only a note ("pass project.depth=2 to expand"), so SkySteward's door example could not
  be seen on real records. houseCARL's fixed notes are read: `(absent)`, `(null link)` and list or dict counts are
  values, a struct's own header line is structure, and only a depth cut, a `…` line or another note is an unread
  value (a coverage note, as before). Fields that say how a record was stored, not what it holds (`VersionControl`,
  `Version2`, `FormVersion`, `IsCompressed` and the compression bit of the record flags) are left out: every tool and
  every save changes them, so with them nearly every shared record would read as a disagreement. Observations carry
  representation `houseCARL/everything/2`; SkySteward's `/1` observations still load, and are never compared as equal to it.
- **Profile facts** come from Concord's own MO2 reading: the game's active set as houseCARL counts it (the five base
  masters, Skyrim.ccc entries whose file exists, every checked plugin) in loadorder.txt order. houseCARL counts the base
  masters only when loadorder.txt lists them, as MO2 writes it; a profile whose loadorder.txt does not is refused at the
  status check, never captured against the wrong count.
- **Concord runs the houseCARL calls** (`capture --patch`), so the window can do it without an AI app.
- Not here: SkySteward's `patchreview prepare` (an older release of a master staged outside MO2) belongs to patch age.

## Plugin groups

```
concord patches stash --group Harbour JK.esp "Door Patch.esp"
concord patches stash --file LoadOrderStash.json
concord patches order --stash <groups file> [--rules <author-reading rules>]
```

The current order supplies each group's internal order and its neighbours as anchors; HappyCRappy's LoadOrderStash
keeps its own. `order` checks each saved group against the order now, the header masters and advisory rules: missing
members, split or moved groups, internal order, lost or reversed anchors, overlaps, cycles. `fits` is true only for a
feasible placement of that one group, false for a conflict and null when it cannot be told. No global sort, nothing
moved; MO2's folder priority is separate.

## HappyCRappy snapshots

```
concord patches import --file "Door Patch.yaml" --profile P [--instance DIR]
concord patches compare --before <imported> --current <capture>\snapshot.json
```

HappyCRappy's outer file is JSON even with a .yaml name; type names and YAML tags are never evaluated. The original
time, override order, payloads, serializer and version survive the import; the profile is the caller's. Across
HappyCRappy and houseCARL only identities and relative order are compared.

## Files

| Kind | Contents |
| --- | --- |
| `patch-tracking` | The patches one profile tracks, with the facts they were chosen from. |
| `patch-capture-plan`, `patch-requests` | The first call, and the calls still owed. |
| `patch-snapshot` | Origin, plugins with hashes, inventories, per record (keyed by case-folded FormID) order, bodies, winner, coverage, the saved answers' digests and the gaps. `contentSha256` hashes the sorted compact JSON without itself (the same value SkySteward's Python computes). |
| `decisions` | The decisions record plus `patchReview`: scope, reviewer, time, dismissed IDs, path and SHA-256 of the exact snapshot. |
| `patch-comparison` | Both sources, the review, hashes and install events per plugin, per record changes, field comparisons, winning values, outside disagreements, gaps, counts. |
| `plugin-groups`, `plugin-order-review` | Groups with anchors and sources; then positions, constraints, conflicts and uncertainty. |

Exit 0 can still carry coverage notes; a refused input exits 2 with one sentence. (from SkySteward by Piranha91)
