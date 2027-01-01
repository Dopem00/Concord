# Performance mode

<!-- The block between the markers is PerfText.Explanation word for word (a test checks it): the window and
     `concord perf explain` show the same text. -->
<!-- explanation -->
```
What it does
  Newer Intel processors (12th generation and later) and some others have two kinds of cores: fast "performance"
  cores and slower "efficiency" cores. Windows decides which program runs where, and sometimes puts part of the
  game on a slow core. While the game runs, performance mode:
  - lets the game run only on the fast cores, at High priority;
  - moves the other programs named in its list (Mod Organizer, Steam, the NVIDIA overlay, Discord, Spotify, game
    launchers, houseCARL and the Claude app) to the slow cores, so they do not take fast cores from the game. Every
    running copy of a listed program is moved, also one you use for other work, and it stays slow until the game
    closes. It looks again every 30 seconds, so programs started later are moved too. Programs not on the list
    (browsers, your own scripts and tools) are left as they are;
  - keeps a small hidden Concord program running in the background meanwhile: it ends when the game closes, or,
    after "perf on", when you turn performance mode off;
  - puts everything back as it was when the game closes, or when you turn it off.

What it does not do
  - It changes no game file, no mod, no Windows setting and nothing in the registry. The changes live only as long
    as those programs run (Concord keeps a small note of what it changed, so it can put it back).
  - It only moves programs named in its list (perf-helpers.json, which you can read and change). Windows' own
    programs are never touched.
  - It needs no administrator rights. Programs that run as a Windows service (one NVIDIA helper, for example) are
    left alone unless you start it with the --elevated option, which asks for administrator rights once.
  - On a processor with one kind of core it does nothing at all, and says so.

Will it make the game faster?
  Maybe, maybe not. It helps most when listed programs are busy while you play (an AI app, a launcher's download).
  On a quiet PC the difference can be nothing, and a game that wants more threads than there are fast cores can
  even run a little worse. It is not a guaranteed gain: try it both ways (concord perf ab helps you note each run)
  and keep it only if your game runs better.

How to undo it
  Turn it off (concord perf off), or simply close the game: everything is put back. If Concord was stopped by
  force, the next perf command puts back what it had changed. Restarting a program, or the PC, also undoes it.
```
<!-- /explanation -->

## Commands

| Command | What it does |
|---|---|
| `concord perf status` | Your processor's fast and slow cores, the plan, the helper list, whether it is on, the game's cores and priority |
| `concord perf on` | Turns it on in the background: it waits for the game and stays on until `perf off` (`--until-exit`: only for the next game) |
| `concord perf off` | Turns it off and puts everything back |
| `concord perf watch` | The same as `on`, in this window (Ctrl+C stops it and puts everything back) |
| `concord perf explain` | The text above |
| `concord perf ab --log FILE` | Notes the state for one run of an A/B test (on = arm A, off = arm B); it launches nothing |

Options: `--elevated` (also moves helpers that run as a Windows service; asks for administrator rights once),
`--game NAME` (another game program), `--every SECONDS` (how often it looks for new helpers, default 30),
`--helpers FILE` (another helper list).

## The helper list

`rules\perf-helpers.json` beside concord.exe names the programs it may move. To change it, copy it to
`%LOCALAPPDATA%\Concord\perf-helpers.json` and edit the copy: the copy is read instead. Windows' own programs are
refused even if listed.

## How it works

Windows describes each logical processor with an "efficiency class" (GetSystemCpuSetInformation); the highest class
is the fast cores. With up to 64 logical processors the game and the helpers get affinity masks (a hard limit). With
more, an affinity mask cannot cover them all, so they get default CPU sets instead (a preference Windows keeps to).

## Where it keeps its notes

`%LOCALAPPDATA%\Concord\perf\`: `state.json` (what is changed right now, written before each change, so a forced stop
can be undone), `watcher.json` (the running watcher), `perf.log`. Nothing else is written.

## Asking the AI

Concord's MCP server has the same commands in `concord_ship` (action "perf status", "perf explain", "perf on",
"perf off", "perf ab", and "perf next game", which is `perf on --until-exit`). Status and explain only read. On, next game and off change running programs, so the AI asks
you first. Concord never launches the game: the AI turns Performance mode on for the next game, then the game is
started the usual way (your MO2 or launcher, or the AI's own MO2 tool if it has one); the watcher applies when
SkyrimSE.exe starts and puts everything back when it exits. On a processor with one kind of core it says so and does
nothing. An A/B record from the AI always goes to `%LOCALAPPDATA%\Concord\perf\ab.jsonl` (the MCP call has no
file argument; `concord perf ab --log FILE` on the command line can name another one). It only adds a line to
Concord's own record, so the AI does not ask first. After "perf next game" the watcher ends by itself when the game
exits, so "perf off" is not needed then.

## Already arranged by another tool

If another tool (Process Lasso, for example) already keeps the game on the fast cores and the helper programs on the
slow ones, Performance mode would change nothing. While the game runs, `concord perf status`, the window and the AI
say so ("already arranged by something else"), and `concord perf on` starts nothing. A watcher that was turned on
before the game started sees the same when the game starts and leaves the game and the helpers alone. Helpers that
run as a Windows service are not looked at for this (they are moved only with `--elevated`). The game's priority is
named when it is not High, and left as it is.
