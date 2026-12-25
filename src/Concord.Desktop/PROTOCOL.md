# Concord Desktop: page <-> host protocol (version 1)

The page (embedded web UI, `https://app.concord.local/`) and the host (`ConcordDesktop.exe`) talk only through
`window.chrome.webview.postMessage` and `CoreWebView2.PostWebMessageAsJson`. No network port, no host objects.
`web/js/bridge.js` is the page side: `call(type, fields)` returns a Promise of the reply's `data` (rejected with
`{code, message}`), `on(event, fn)` subscribes. Code: `Bridge/Protocol.cs` (the lists), `Bridge/BridgeHost.cs` (the
answers).

## Envelopes

| Direction | Shape |
|---|---|
| page -> host request | `{"v":1, "id":"p7", "type":"run", ...fields}` |
| host -> page reply | `{"v":1, "re":"p7", "ok":true, "data":{...}}` or `{"v":1, "re":"p7", "ok":false, "error":{"code":"...","message":"..."}}` |
| host -> page event | `{"v":1, "event":"run.progress", "data":{...}}` |

Messages from any origin but `https://app.concord.local/` are dropped. A wrong `v` gets `bad-version`; bad JSON or a
missing id/type `bad-message`; an unknown type `unknown-type`. `code` is stable (the page maps it to plain words,
DESIGN 4.7); `message` is the technical detail.

## Requests

| type | fields | data | notes |
|---|---|---|---|
| `hello` | - | `protocol, app, concord{exe, found, version}, capabilities[], settings, settingsNote?, running, open?` (settingsNote: why the window started with the default settings; open: what the window was started to show, as the event `open`, told once) | first call of the page |
| `settings.get` | - | settings | |
| `settings.set` | `patch{mode?, internet?, showCommands?, lightTheme?, largerText?, reduceMotion?, checkOnStart?, aiApps?, skip?}` | settings | `skip`: `{row, on}`, one Get ready row skipped or brought back for the list the window shows (no list yet: `bad-field`); the answer has `skipped`, the row ids. Other keys: `bad-field` (tool paths and the list have their own requests) |
| `settings.pickTool` | `tool: housecarl\|resaver` | settings, or `{cancelled}` | native picker; houseCARL must be `housecarl-mcp.exe` |
| `settings.clearTool` | `tool` | settings | |
| `workspace.use` | `instance, profile` | `{workspace{instance,profile,root}, running}` | root = `<instance>\Concord\<profile>` (Concord's default place, passed as `--workspace` on every command) |
| `run` | `args[]`, `token?`, `track?`, `steps?[]`, `allowNexusOnce?`, `job?`, `step?`, `patient?` | `{runId, argv, online, queued, waiting, was?}` | `waiting`: the line that says what it waits for, null when it starts at once; `patient` = "Try again with more time": houseCARL may take up to an hour for an answer; then events `run.*`; see Runs |
| `run.preview` | `args[]`, `allowNexusOnce?` | `{exe, argv, env, online, needsToken}` | the exact command line (Show commands, dialogs); runs nothing |
| `stop` | `runId` | `{runId, result: gentle\|killed\|ended}` | cancel file, 10 s, then the whole tree |
| `runs.current` | - | `{runs[], adopted}` | `adopted`: a check an earlier window started that still runs (gui\running.json, gui\running-plugins.json), the plugin check first when two do |
| `runs.history` | - | `{jobs[], unwatched[], times{}}` | the last two days: `jobs` = what the page kept with `runs.remember` (gui\history.json), `unwatched` = runs that ended while no window watched (gui\finished\, outcome `ended-unwatched`); `times` = each step's last seconds and parts, whatever its age (the total of a running check) |
| `runs.remember` | `job{id, state, ...}` | `{kept}` | the page keeps a finished job (not `running`, at most 64 KB; the same id replaces the older copy; the last 100) so Running shows it after a restart |
| `runs.keep` | `key`, `job{}`, `online?`, `tokens?`; or `key`, `over: true` | `{}` | a check the page starts, kept in memory until it is over; see "A new page" below |
| `confirm.request` | `args[]` | `{token, argv, expiresInSec}` | only for writes (`not-a-write` otherwise); the dialog shows `argv`, the click sends `run` with `token` |
| `read` | `path` (workspace-relative) | `{path, kind: json\|text, json\|text, modified, bytes}` | refused: outside / `..` / absolute / UNC / `:` / devices / `*.tmp` / through a junction |
| `list` | `path?` | `[{name, folder, bytes, modified}]` | temporary files left out |
| `openExternal` | `url` | `{opened}` | https only, hosts: www.nexusmods.com, nexusmods.com, github.com, loot.github.io, dotnet.microsoft.com |
| `openPath` | `path` (workspace-relative) | `{opened}` | a folder in Explorer, or a report (.md .txt .log .json .jsonl .csv) in its program; nothing else |
| `pickFolder` | `target: setup\|settings` | folder result, or `{cancelled}` | native folder picker, then the folder check |
| `pickFile` | `kind: recipe\|plugin\|map` | `{path}`, or `{cancelled}` | native file picker (.json / .esp .esm .esl / .csv; `wrong-file` otherwise). `recipe` and `plugin` lines run only with files picked here |
| `drop.route` | `dropId, target: setup\|settings\|none` | folder result, or `{ignored}` | the page says which drop zone was under the pointer |
| `mo2.selectedProfile` | `instance?` | `{instance, profile, workspaceProfile, matches}` | read by Concord.Core.dll's `Instance` beside concord.exe (the pre-check before records / hccheck) |
| `logs.where` | - | `concord logs where --json` (+ `--workspace` when a list is set): `{my_games, source: setting\|detected\|default, why, setting, notes[], readers[], editions[], missing[], saves?}` | where every log reader looks (capability `logs-folder`; older CLI: `cli-too-old`) |
| `logs.pick` | - | `{target: logs, how, path, logs}`, or `{cancelled}` | native folder picker, then `concord tools set logs DIR`; `logs` = the new `logs.where` answer |
| `logs.reset` | - | the `logs.where` answer | `concord tools forget logs`: back to the folder Concord finds itself |
| `own.show` | `scope: fresh\|remove, keepUndo?, decisions?` | `concord workspace fresh\|remove-data --json`: `{scope, goes[], stays[], blockers[], undoable, keep_undo, refused?, bytes, token}` | what Settings > Concord's data would remove, and what stays; nothing changes (capability `workspace-fresh`; older CLI: `cli-too-old`). `keepUndo` is true when left out |
| `own.do` | the same and `token` (of the `own.show` answer) | `{state: done\|partly\|refused\|failed, message, gone[], left[]}` | to the Recycle Bin, only what that answer showed. `busy` while a check runs or waits. After `remove` ended done or partly every message but `own.close` is refused (`removed`): the window writes nothing back |
| `own.close` | - | `{closing}` | only after `remove`: the window closes, and concord then removes the window's own files |

`hello` and `workspace.use` also answer `known: {instance, profile, at}`, once: the first list of a window without settings
is one Concord has already looked at (`at` = when). The page asks "Keep it, or start fresh?".

A new page: when the page hears nothing any more the window puts a new one in its place (Host/PageGuard.cs). `hello` then
answers `jobs: [{key, job, online, tokens}]`, the checks of the page before that are not over. The new page asks for their
steps again with `run` and the same `job` (the key) and `step` (its number); a step that was started before is not started
again: the answer names the run that is there and `was: {state: queued|running|ended, seconds, end?}`, `end` = the fields of `run.exit`.

A closed window: a check whose every step only reads the list is also kept in `gui\left-checks.json` (Bridge/LeftChecks.cs)
until it is over. The next start hands it over the same way, in `hello` or in `workspace.use` (`jobs`), under a new key, with
`job.resumed` = the numbers of the steps that were still missing. A step is done when the window saw it end well, or when its
own result files are newer than its start; one that still runs is waited for. When that one ends without a
result, its `run.exit` has the `errorKey` `again`, and the page asks for the step once more. A step that was started twice
without a result ends as failed and waits for the person. When modlist.txt or plugins.txt changed since, or the check is
older than 12 hours, every step is missing. The check of another window that is still open is not handed over; a stopped one
is gone. The check asks Nexus nothing unless Settings > Internet allows it. `runs.keep` answers `kept`: whether the check
would go on. The event `jobs.left` (`jobs`) hands checks over when the list was opened again without a question of the page.

`drop.route` also takes `target: logs` (Settings' Game logs folder zone): the dropped folder, or a log file's folder, is set
with `concord tools set logs` and the answer is `{target: logs, how: dropped, path, logs}`.

`drop.route` also takes `target: settool:<tool>` (a tool's row on Settings or Your tools; housecarl, resaver, ffmpeg,
pitfalls, 7z, wham) and `settool:any` (the rest of the tools panel / page). The host works out which tool's program the
dropped exe, folder (and the folders right inside it) or shortcut is (`ToolDrop`) and sets it with `concord tools set
TOOL EXE`, as Set file... does. The answer is `{target: settool, how: dropped, path, tool, label, exe}` when it was set,
`{..., refused}` (plain words, nothing changed) when not, and `{..., choose[{tool, label, exe}], dropId}` when the folder
holds several tools: nothing is set, and the page answers `drop.route` with that new `dropId` and `settool:<tool>`.

Folder result: `{target, how: picked|dropped, path, verdict{path, verdict, use, game, profiles[], usedBy[]}, final?, remembered?}`.
`verdict` is the M21 answer for the path; for `inside-mo2` the host checks `use` again and `final` is that answer.
`remembered` is set only when the folder to use is `ok` (then it is in `settings.pickedFolders`).

## Events

| event | data |
|---|---|
| `run.started` | `runId, pid, argv` |
| `run.output` | `runId, stream: stdout\|stderr, line` (M3 JSON progress lines are not repeated here) |
| `run.progress` | `runId, step, done, total?, elapsedS?` (M3 JSON lines; until M3, the run log's `[  44.0s] step: N/M` lines) |
| `run.waiting` | `runId, reason: queued\|workspace-lock, line` |
| `run.exit` | `runId, code, outcome: ok\|warnings\|failed\|busy\|stopped\|killed, errorKey?, errorLine?, seconds` |
| `files.changed` | `paths[]` workspace-relative under state\ runs\ ledger\ decisions\ gui\ (+ workspace.json); `["*"]` = reload everything |
| `settings.changed` | settings |
| `drag.over` | `count` (no names or paths: the page shows the veil) |
| `drag.leave` | - |
| `drop` | `dropId, count, more, shortcut, x, y` (page pixels; answer with `drop.route`) |
| `open` | `instance, profile, ready, same, route`: a second start of the window (Mod Organizer's Concord button) asked for this list and page. `ready`: Concord has notes for it; `same`: the window shows it already; null: not named |

`ConcordDesktop.exe [--instance FOLDER --profile NAME] [--page home\|crashes]` (`Bridge/OpenRequest.cs`). There is one window
per Concord folder and Windows user: a second start sends its request to the first over a named pipe only that user can
open, brings it to the front and ends (`Host/OneWindow.cs`). A list needs a folder with ModOrganizer.ini; an argument the
window cannot use is ignored.

`errorKey` (from the `error:` line): `busy`, `no-instance`, `profile-not-selected`, `housecarl-other-instance`,
`housecarl-missing`, `no-workspace`, `profile-gone`, `unknown-command` (`Bridge/Progress.cs`, `Outcome.Known`);
`dotnet` from the exit code alone (a .NET host status 0x80008081-0x800080FF: concord.exe could not start .NET,
`Outcome.HostFailure`). A run that cannot start at all rejects with code `start-failed` (the Windows reason in the message).
A key the CLI names itself wins over the text: the jsonl end event's `"error"` (capability `error-keys`), today
`no-saves` (`saves` / `saves list` found no .ess: the page counts it as a done step, "No saves yet"), `refused` (the
command did not do what it was given: exit 2, outcome `failed`), `offline-no-answer` (`nexus find-file` / `dependents`
offline with no saved answer: exit 2, outcome `failed`) and `incomplete` (their answer is saved but not complete: exit 1,
outcome `warnings`). Every other exit 2 is `warnings`, unless stderr has an `error: ` or `REFUSED: ` line (a CLI run
without `--progress jsonl` sends no end event).

## Runs

- The page sends the command only (`["crashes"]`, `["saves","clean","Save 12"]`). The host adds: `--workspace <root>`
  to every workspace command; `--instance --profile --no-default` to `init` (refused as `cli-too-old` without M18);
  `--resaver` to `saves` when set; `--offline` to `updates plan` when offline, and to `extract` / `nexus` (refused as
  `cli-too-old` without M17); `--progress jsonl` to long steps when the CLI has M3. The page may not pass
  `--workspace --instance --profile --no-default --resaver --progress` (`refused`); `mcp` is never run.
- Environment per child: `CONCORD_UTF8=1`; `CONCORD_WORKSPACE` removed; `CONCORD_OFFLINE=1` when offline, removed
  when online; `CONCORD_HOUSECARL` when set; `HouseCarl__Mo2InstanceDir` = the list's instance when the window's own
  is unset or empty.
- Online = Internet `allow`, or `ask` and the page sends `allowNexusOnce: true` (the user's "Allow this time"). `never`
  is never online.
- A write is every command not known to be a check (`Bridge/CommandPolicy.cs`): `saves clean`, `crashes verdict`,
  `ledger record|import`, `ignore add|remove`, `connect` without `--dry-run|--print`, `tools set|install|remove`,
  `updates` other than `plan`, and anything unknown. It runs only with a token from `confirm.request` for exactly
  those arguments, once, within 10 minutes.
- `track: true` (and every write) runs one at a time (`run.waiting` reason `queued`, the line names the run it waits for:
  "waiting for the plugin check to finish"), but `crashes`, `saves`, `dlls`, `deps`, `loot` and `which --conflicts` run beside
  `hccheck` (CommandPolicy.RunsBesidePluginCheck). On a PC with 4 cores or 16 GB, or less, nothing runs beside it. The
  plugin check is written to `<workspace>\gui\running-plugins.json`, every other tracked run to
  `<workspace>\gui\running.json` (pid, start ticks, argv, steps, step now). At the end it moves to
  `gui\finished\<stamp>-<pid>.json` with the outcome; a window that starts later adopts a live one (same pid and start
  time) or moves a dead one there. A command that takes no workspace (`perf ...`) takes no list lock: it is tracked
  but not in the list queue, and starts at once beside a running check (guiperf1221). `perf on` / `perf off` wait in a
  queue of their own, so two of them never run at once (`run.waiting` says so; guifinal1221, Grok p370).
- Stop: `<workspace>\gui\cancel` (M15), wait 10 s, then `Kill(entireProcessTree)`; the cancel file is removed after
  either. Closing the window never stops a run.
