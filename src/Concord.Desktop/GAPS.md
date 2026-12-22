# What the window host needs from concord.exe (for lane gui-cli)

The host (lane guihost1220) is coded against these contracts. Each is behind `IConcordCli` or a capability name, with a
fake in `tests/Concord.Desktop.Tests` (Fake.cs). Until a gap lands, the host refuses what would break a promise
(`cli-too-old`) and runs everything else.

| # | Contract | M-item | What the host does today without it |
|---|---|---|---|
| G1 | **`concord capabilities --json`** -> `{"capabilities":["init-no-default","offline","progress-jsonl","cancel-file","exit-busy","instances-json","instances-check"]}`, exit 0; one name per addition the build has (names: `Bridge/CommandPolicy.cs`, `Capability`). New, not in DESIGN 6: the window must know what the concord.exe beside it can do without guessing from version numbers (the window and the main files update separately, DESIGN 8 Packaging). | new (S) | treats every addition as missing |
| G2 | **`init --no-default`**: create/open the workspace and run setup, do not write `%LOCALAPPDATA%\Concord\last-workspace.txt`, print "default: unchanged". Host sends `init --workspace R --instance I --profile P --no-default`; `--workspace` before `--instance` is fine for the CLI's option parser. Capability `init-no-default`. | M18 | `init` refused (`cli-too-old`): the wizard cannot make a list yet |
| G3 | **`CONCORD_OFFLINE=1`** honoured at NexusFacts.Collect and NexusLive.Http, and **`--offline` on `extract` and `nexus`**. Capability `offline`. The host sets the variable for every child when offline and adds `--offline` to extract / nexus / updates plan. | M17 | `extract` and `nexus` refused while offline (Internet = Never or Ask without "Allow this time"); `updates plan --offline` works today |
| G4 | **`--progress jsonl`** on extract, records, hccheck, saves, updates, menus, inventory: on stderr one line per step change and every ~1 s, `{"step":"records","done":660,"total":1031,"elapsed_s":44.0}` (`total` and `elapsed_s` optional). Must not be the only output of the step (the human lines stay). Capability `progress-jsonl`. | M3 | reads the RunLog lines `[  44.0s] step: N/M ...` and `fingerprinted N/M mods` (fallback, fragile) |
| G5 | **Cancel file**: between items, a long command checks `<workspace>\gui\cancel` (exists = stop), ends cleanly (lock released, houseCARL / resaverpp-cli disposed), finished steps' files kept, exit code 4 = stopped (suggested; the host counts any end after Stop as "stopped" whatever the code). Concord must not delete the file (the host does). Capability `cancel-file`. | M15 | Stop waits 10 s, then kills the tree (works today, tested) |
| G6 | **Exit codes**: 0 ok, 1 failed, 2 finished with warnings (setup blocked), 3 busy (the workspace lock wait timed out). Capability `exit-busy`. | M16 | exit 1 + "another Concord command has been writing this workspace" = busy |
| G7 | **`instances --check PATH --json`** -> `{"path","verdict","use","game","profiles":[],"used_by":[]}`, exit 0 for every verdict (a verdict is an answer, not an error); verdicts exactly the twelve of DESIGN 4.1 (`FolderVerdict.Verdicts`); `use` = the MO2 folder for a dropped exe/ini or `inside-mo2`; inside-mo2 from the instance's real `*_directory` / `base_directory` (Grok r3); `gameName` through IniFile. Runs without a workspace. Capability `instances-check`. The host re-checks `use` for inside-mo2 and remembers only `ok`; it resolves `.lnk` itself (unresolvable -> `not-a-folder` without calling the CLI). | M21 | pick / drop answer `cli-too-old` |
| G8 | **`instances --json`** (M1 + M20 rows with `found_by[]`, `title`, `check`, `skipped{wabbajack_gone, vortex_seen}`). Not called by the host itself: the page runs it through `run`, which adds no `--workspace` for `instances`. Capability `instances-json`. | M1, M20 | page-side (gui-web) |
| G9 | **`help`, `version`, `instances`, `capabilities` take no `--workspace`** (host adds none to them). `--version` prints `Concord X.Y.Z (...)` on stdout (today's form; the host reads the first word after "Concord"). | - | works today |
| G10 | **No new command may need stdin**: the host never opens stdin (RedirectStandardInput = false). Confirmations are the window's dialog + `--yes` style options in `args`. | - | works today |
| G11 | **Known ends by key + out-of-date cards** (guiintnotes1221, Grok p338): the jsonl end event carries `"error":"no-saves"` when `saves` / `saves list` find no .ess (capability `error-keys`; the host makes it run.exit `errorKey`, the page a done step "No saves yet", no text matching); `status --json` cards gain `stale` + `stale_why` (crashes, skse_dlls, saves, health, hccheck: the profile's modlist.txt / plugins.txt / loadorder.txt, a newer crash log, a newer save than the card file) and the page's `next[]` = missing + stale cards. | - | before: "no save (.ess)" matched by its message; next[] only the missing cards |

## For lane gui-web (not CLI)
- The JSON outputs the cards read (M2, M4, M7-M10, M19, M22, M24, M26 and the rest of DESIGN 6) are read with `read`
  (workspace files) or from `run` stdout; the host adds nothing for them.
- `allowNexusOnce` is the page's job: the Nexus question (DESIGN 4.1 step 4, 8 "Internet switch"), and "Remember:
  always allow" = `settings.set {internet: "allow"}`.
- The selected-profile pre-check: `mo2.selectedProfile` before records / hccheck; Concord's own refusal stays the guard.

## Not built here (later lanes)
- Spike S1 by hand (route B: the form takes drops; B2 = RegisterDragDrop on the WebView2 window only if the form does
  not receive drops over the web view). Needs a person dragging; see READY.txt.
- Tool zip install (M28), Codex / Claude Code connect dialogs (M23): the host runs them as writes through `confirm.request`
  + `run`; no host code beyond that.
- Packaging (publish.ps1 step, the release check on the zip).
