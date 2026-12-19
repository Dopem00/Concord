#!/usr/bin/env bash
# Smoke run: every Concord command that only reads, or writes the workspace's own state - never MO2, the game or a
# profile. Prints only crashes and what changed against the last run (exit code, or more than twice as slow); the full
# table is in obj/smoke/last.tsv. Usage: tools/smoke.sh WORKSPACE
set -u
cd "$(dirname "$0")/.."
W="${1:?usage: tools/smoke.sh WORKSPACE}"
E=src/Concord/bin/Release/net10.0/concord.exe
mkdir -p obj/smoke
[ -f obj/smoke/last.tsv ] && mv obj/smoke/last.tsv obj/smoke/prev.tsv
OUT=obj/smoke/last.tsv
: > "$OUT"
run() {
  local start=$EPOCHREALTIME
  local log; log=$("$E" "$@" --workspace "$W" 2>&1); local rc=$?
  local t; t=$(awk -v a="$start" -v b="$EPOCHREALTIME" 'BEGIN { printf "%.1f", b - a }')
  local last; last=$(printf '%s\n' "$log" | grep -v '^\[' | tail -1 | cut -c1-160)
  # a crash is Program's "this is a bug in Concord" (with the exception before it), .NET's "Unhandled exception." or a
  # Concord stack frame - not a report line that names an exception (Mutagen's messages, unreadable records)
  local err; err=$(printf '%s\n' "$log" | grep -m1 -B2 -E 'this is a bug in Concord|^Unhandled exception|^   at Concord' | head -1 | cut -c1-200)
  printf '%s\t%s\t%s\t%s\t%s\n' "$rc" "$t" "$*" "$last" "$err" >> "$OUT"
}
run setup
run status
run inventory
run deps
run extract
run which scripts/ski_configbase.pex
run which --under skse/plugins/skyrimnet
run pex sslSystemConfig
run ignore
run menus
run records
run hccheck
run profile
run dossier "Bug Fixes SSE"
run controls "Bug Fixes SSE"
run jobs
run map status
run map auto
run map plan
run map links
run map show "Bug Fixes SSE"
run map draft "Bug Fixes SSE"
run facts
run facts "Bug Fixes SSE"
run rank status
run rank draft death_defeat arrest_prison
run bridge draft
run rank show death_defeat
run sheet
run sheet "Bug Fixes SSE"
run ask status
run ask show
run decide status
run decide auto --dry-run
run decide queue --all
run decide queue "SkyUI"
run rank auto --dry-run
run decide show "Bug Fixes SSE"
run hotkeys
run deliver verify
run skyrimnet layers
run skyrimnet prompts
run skyrimnet actions
run skyrimnet triggers
run skyrimnet awareness
run skyrimnet usage
run skyrimnet audit
run skyrimnet world
run bridge status
run bridge check
run chronicle status
run chronicle check
run update status --no-extract
run update renames
run verify
run crashes
run loot
run nexus
run dlls
run papyrus
run audio
run cosave
run saves
run session --list
run session --no-skyrimnet
run hooks
run ledger show
run ledger since 2026-12-18
run bisect --good 2 --bad 1
run chronicle compact plan
run test plan
run rules status
run rules show
run rules check
run strings "SkyrimNet"
run report early
run report ingame
run report configs
run report gameini
run library status
run library match
run library decisions status
run library decisions match
run live status
run nonsense-command
run map
run dossier "No Such Mod"

# Crashes always; against the last run: a changed exit code, a new command, or more than twice as slow (and over 5 s).
# Without a last run: every command that did not exit 0, so the expected refusals can be checked once.
awk -F'\t' -v first="$([ -f obj/smoke/prev.tsv ] && echo 0 || echo 1)" '
  FNR == NR && !first { rc[$3] = $1; t[$3] = $2; next }
  {
    n++
    if ($5 != "") { crashes++; print "CRASH " $3 ": " $5; next }
    if (first) { if ($1 != 0) print "rc=" $1 " " $3 ": " substr($4, 1, 120); next }
    if (!($3 in rc)) { changes++; print "NEW rc=" $1 " " $3 ": " substr($4, 1, 120) }
    else if (rc[$3] != $1) { changes++; print "CHANGED rc " rc[$3] " -> " $1 " " $3 ": " substr($4, 1, 120) }
    else if ($2 > 5 && $2 > 2 * t[$3]) { changes++; print "SLOW " $3 ": " $2 "s (was " t[$3] "s)" }
  }
  END { printf "smoke: %d commands, %d crashes, %s\n", n, crashes, first ? "first run (baseline written)" : changes + 0 " changes against the last run"; exit crashes > 0 }
' $([ -f obj/smoke/prev.tsv ] && echo obj/smoke/prev.tsv) "$OUT"
