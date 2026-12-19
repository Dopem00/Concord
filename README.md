# Concord

Concord curates a Mod Organizer 2 modlist for Skyrim Special Edition / Anniversary Edition. It reads every mod the
game loads, maps what each mod does, gives every job one owner (one defeat system, one needs system, one comment
engine), decides each setting with a reason, and builds the result as files you install into a **new** MO2 profile.

Code does all the work it can - inventory, extraction, bytecode reading, checks, scoring, delivery - and costs no AI.
Claude (through Claude Code) only decides what code cannot: naming features, judging competitors, taste settings,
and the questions only you can answer.

- License: GPL-3.0-or-later (`LICENSE`, `NOTICE`). Third-party licenses: `THIRD-PARTY-NOTICES.md`.
- Author: Dopem. Built with AI assistance (Claude Code); every change was built and tested on a real modlist.
- It runs as a command line (`concord.exe`) and as an MCP server, so an AI client such as Claude Code can use it as a
  set of tools.

## 2-minute quickstart

Needs: Windows 10/11 x64, the .NET 10 Runtime (x64), MO2 with SKSE, houseCARL with its MCP server (for records,
menus and `hccheck`; tested with 2.2.3), and Claude Code (or another MCP client).

1. Unzip `Concord-<version>.zip` to a folder of your own, e.g. `C:\Tools\Concord`. It is not an MO2 mod.
2. Check it runs: `C:\Tools\Concord\concord.exe help`
3. Register the MCP server: `claude mcp add concord -- C:\Tools\Concord\concord.exe mcp`
4. Add the Claude Code plugin from `plugin\` (the code-only skills: `concord`, `concord-diagnose`, `concord-inspect`,
   `concord-update` and three mod-work skills; manifest `plugin\.claude-plugin\plugin.json`, name `concord`). The MCP
   server must be registered as `concord`. See Claude Code's own documentation for adding a local plugin.
5. Point it at your profile: `concord init --instance "<folder with ModOrganizer.ini>" --profile "<profile>"`
6. `concord setup` lists what is installed and what is missing (`init` runs it once too).
7. `concord extract`; then select the same profile in MO2 and run `concord records` and `concord hccheck` (houseCARL
   reads the profile MO2 has selected).
8. Optional, for live MCM menus: install `companion\ConcordCompanion-<version>.zip` into a NEW MO2 profile (see
   `companion\README.md`: SKSE, Address Library, MCM Bridge with FLICK or SKSE Menu Framework, MCM Helper; never with
   MCM Unlocked), start a new game, load a save, then `concord live status`.

In Claude Code the same commands are MCP tools (`concord_workspace`, `concord_scan`, `concord_map`, ...), each with
`action=` as the command line writes it. Just ask.

## Three examples

**"Which of my plugins are broken?"**
Before: you open xEdit plugin by plugin and dig through Papyrus logs.
With Concord: *"Run hccheck and tell me what is broken."* `concord hccheck` runs houseCARL's check over the mod
plugins (dangling references, missing masters, records it cannot read, unbound script properties, dark faces), settles
the properties the scripts' own code fills, and writes `state\hccheck.md`. An unchanged load order reuses the last
sweep; after a change only the plugins that changed, or whose masters changed, are swept again for errors and scripts
(`--force` sweeps every plugin).

**"What did this patch actually change?"**
Before: you compare records by hand.
With Concord: `concord plugin diff OLD NEW [--map CSV] [--out FILE]` names the changed, new and removed records field
by field, and with a FormID map (`old_id,new_id,type,editorid`) says which records your copy updates and which still
need a new ID. Read-only. It is a command-line command, not an MCP tool: Claude Code runs it in its shell.

**"Set up my MCMs without clicking through 200 menus."**
Before: hours of clicking MCM pages after every new playthrough.
With Concord: *"Show me every MCM setting, then apply these."* `concord live dump` reads the MCM menus from the
running game through Concord Companion, and `concord live apply FILE --write` sets toggles, sliders and menus in place
(without `--write` it is a dry run). `concord sheet` and `concord decide auto` explain each setting with a reason. A
full dump of a large list takes several minutes or more: run it in the background.

## Requirements

- Windows 10 or 11, x64.
- **.NET 10 Runtime** (x64) - not included; get it from Microsoft: <https://dotnet.microsoft.com/download/dotnet/10.0>
  (".NET Runtime 10.0", x64 installer). Check with `dotnet --list-runtimes`.
- Mod Organizer 2 with Skyrim Special Edition / Anniversary Edition and SKSE (tested: MO2 2.5.2, game 1.7.104,
  SKSE 2.3.1).
- **houseCARL** (tested with 2.2.3; `concord setup` warns on another release) with its MCP server registered in
  Claude Code. Concord reads plugin records, decompiles MCM menus and builds plugins through it. houseCARL reads only
  the profile MO2 has selected, so select your workspace's profile in MO2 before `concord records` and `concord menus`.
  Concord finds `housecarl-mcp.exe` through Claude Code's config (user or project scope, `CLAUDE_CONFIG_DIR` too) or
  its skill / plugin install; if `concord setup` cannot find it, set `CONCORD_HOUSECARL` to the full path of
  `housecarl-mcp.exe`.
- Claude Code, for the AI steps and the plugin's skills.
- Optional (each enables more, `concord setup` lists them): SkyrimNet, the Papyrus compiler and sources, Creation Kit,
  MCM Memory, MCM Recorder, MCM Bridge + Concord Companion, DevBench, LOOT (its masterlist), Crash Logger, ffmpeg.

## Tools to run alongside Concord

Concord reads, reports and stages; these tools do what it does not. Its answers point to them by name.

| Tool | What it does beside Concord |
|---|---|
| houseCARL (MCP server) | record, plugin, asset, NIF, BSA and Papyrus reads and writes; Nexus lookups |
| ReSaver++ (tonycubed2, Nexus 196293; `resaverpp-cli.exe`) | offline save tool: `concord saves` runs its Papyrus report on a COPY of the save (threads, suspended stacks, unattached / undefined instances, floods) beside Concord's own checks; `concord saves clean` makes a cleaned COPY after your yes. Concord finds it through `--resaver`, `CONCORD_RESAVER`, an MO2 executable or PATH; `concord setup` says whether it is there |
| DevBench (SKSE plugin + MCP server) | the running game: console, Papyrus calls, live refs, scenario scripts (`concord test export` writes them) |
| DevBench Companion (Claude skills, Nexus 203536) | devbench-in-game-testing, devbench-screenshots (screenshots; motion recordings through OBS Studio's obs-websocket), skyrim-autopilot (launch / ready / close around a test), skyrim-benchmarking (fixed-view frame-time comparisons) |
| SkyLink AI | the running game's script stacks and a live save check (stack_report, check_save) |
| mo2-agent (MO2 Agent Control) | MO2 writes through MO2 itself - wrap them in `concord mo2 begin` ... `concord mo2 end` |

## Install

1. Unzip the release (`Concord-<version>.zip`) into a folder of your own, e.g. `C:\Tools\Concord`.
2. Check it runs: `C:\Tools\Concord\concord.exe help`
3. Register the MCP server in Claude Code:
   `claude mcp add concord -- C:\Tools\Concord\concord.exe mcp`
4. Add the Claude Code plugin in `plugin\` (the code-only skills; no agents) - see Claude Code's plugin documentation
   for adding a local plugin, and `plugin\README.md` for what it needs (the MCP server must be named `concord`). After a new `concord.exe`, reconnect the server in Claude Code (`/mcp`).

Other MCP clients (stdio transport): command `C:\Tools\Concord\concord.exe`, argument `mcp`. A typical JSON entry:

    { "mcpServers": { "concord": { "command": "C:\\Tools\\Concord\\concord.exe", "args": ["mcp"] } } }

The server offers ten grouped tools (`concord_workspace`, `concord_scan`, `concord_map`, ...); each takes `action=` the
way the command line writes the command, and `action=help topic=X` explains one.

To build from source instead: `dotnet build Concord.sln -c Release`, then `.\publish.ps1` (PowerShell) writes `dist\`;
`.\publish.ps1 -Package` also writes the release zip to `release\`. Tests: `dotnet run --project tests\Concord.Tests`.

## First run

Every command takes `--workspace DIR`; without it Concord uses the `CONCORD_WORKSPACE` environment variable, else the
workspace of the last `init`, and says which (one default per Windows user; the MCP server keeps the one it started
with). `concord help CMD` or `CMD --help` shows one command's usage.

The MO2 instance folder is the one that holds `ModOrganizer.ini`: a portable MO2's own folder, otherwise
`%LOCALAPPDATA%\ModOrganizer\<game>`. `concord init` without `--instance` lists the instances it finds and their
profiles. `init` also runs `setup`.

| Step | Command | AI |
|---|---|---|
| Workspace for one MO2 profile | `concord init --instance "<MO2 instance folder>" --profile "<profile>"` | - |
| What is installed, what is missing | `concord setup` | - |
| Inventory, dependencies, extraction | `concord extract` (runs inventory and deps too) | - |
| Plugin records, MCM menus (profile selected in MO2) | `concord records`, `concord menus` | - |
| houseCARL's check: broken references, unbound script properties | `concord hccheck` (after records) | - |
| Where you are, what is next | `concord status` | - |
| Job scan, maps code can write | `concord jobs`, `concord map auto` | - |
| Naming pass for the rest | `concord map draft --all`, then Claude answers, `concord map name FILE` | yes |
| Rankings (one owner per job) | `concord rank draft JOB`, Claude scores, `concord rank put FILE` | yes |
| Questions | `concord ask status` (Claude asks only what applies) | yes |
| Settings | `concord sheet`, `concord decide auto`, then Claude decides the rest | yes |
| Delivery into a new profile | `concord deliver build`, then `install --to "Concord <profile>"` | - |
| SkyrimNet, bridges, Chronicle, tests | `concord skyrimnet audit`, `concord bridge ...`, `concord chronicle ...`, `concord test ...` | yes |
| After mods change | `concord update status`, then redo only what it lists; `concord update accept` | some |

Before `records` has run, the code-only analyses already work: `dlls`, `papyrus`, `audio`, `crashes`, `loot`,
`nexus`, `sheet`, `hotkeys`, `report configs | gameini`, `skyrimnet layers | usage | world | prompts | audit`,
`which`, `strings`, `menus`, `cosave`.

Diagnosis after a play session (all code, read-only on logs and saves): `session` (one session's report against the
previous one), `hooks` (which SKSE DLL patches which Address Library id; two on one id), `saves` (long Papyrus
strings, stacks, StorageUtil growth), `ledger` (an append-only record of every change: `record`, `import` from change
notes and MO2's backups, `since`, `between`) and `bisect --good S --bad S` (the changes between two sessions, most
likely cause first, with halving steps).

In Claude Code the same commands are MCP tools (`concord_workspace`, `concord_scan`, `concord_map` ...); the `concord`
skill runs the pipeline in order.

## What it costs

Code steps cost nothing and take seconds (on a 593-mod test list every code command together runs in about 3
minutes). The first run of the long steps on a 4,222-mod list (3,688 plugins): `extract` about 4.5 minutes, `records`
about 1.5, `hccheck` about 7 (later runs reuse what did not change), `menus` about 2; `init` and `setup` about 10
seconds; the lookups (`which`, `pex`, `strings`, `crashes`, `status`) a few seconds or less. The AI steps, measured or estimated on that list: the naming pass about 0.6M tokens; rankings about
0.15-0.35M (code ranks cooperative and one-candidate jobs itself and proposes clear leaders); settings about 0.3-0.5M
(code decides first; Claude reads a compact queue and writes only the exceptions); questions and the SkyrimNet audit
a few hundred thousand; bridges and the Chronicle 0.1-1.1M, by how many story mods the list has (code drafts their
facts). A full first run is roughly 1.2-2.9M tokens and about 4.5-16 hours of Claude's work - 3-8.5 hours of waiting
with parallel workers, which cost 10-20k tokens each on top; Concord shows an estimate
before the expensive steps
(`concord map status --estimate`, `map draft`, `decide queue --all`).

## Safety

- Concord writes into its workspace (`<instance>\Concord\<profile>` by default). Only `deliver install`,
  `bridge install`, `chronicle install`, `chronicle compact put` and `live apply --write` touch MO2 or the game;
  installs refuse while MO2 or the game runs, and back up first.
- Installs go into a **new** MO2 profile only: `deliver install --to NAME` makes it from the profile you play (mod and
  plugin lists and INIs copied, no saves; it then uses its own INIs) and marks it as Concord's. The profile you play is
  never written, a profile Concord did not make is refused, and files in MO2's overwrite folder - which every profile
  shares - are reported when they beat a delivered file, never moved.
- Saves are only read (`concord cosave`, `concord saves`, `concord saves list`); `concord saves clean SAVE` writes a cleaned
  COPY into the workspace's staging folder on the user's yes - the save in the game's folder is never opened for writing.
- Secrets (API keys, tokens, passwords) in config files are masked when read: Concord never stores, shows or decides them.
- Data from another profile is flagged: plugin records, the SKSE and Papyrus logs and crash logs say which MO2 profile
  they came from when MO2's logs tell; a game session or crash of another MO2 instance is told by its SKSE plugin list
  (mostly DLLs this list does not have).
- Hand-edited lists are read the way MO2 reads them (lines trimmed, a mod listed twice counted once, a file not in
  UTF-8 read as Latin-1), each with a warning.

## Privacy

- Concord runs offline. It sends nothing anywhere. The optional Nexus facts go through houseCARL's keyless lookups;
  the AI steps go through the MCP client you choose, which sees the tool answers you ask for.
- Workspaces hold paths and mod names from your machine. Check what you share before you post a workspace file or a
  report.

## Concord Companion (optional, `companion\` in the release)

`ConcordCompanion-<version>.zip` is an SKSE plugin, installed through MO2 like a mod, that lets Concord read and set
MCM options in the running game through MCM Bridge. It needs SKSE, Address Library, MCM Bridge (1.1.0 or 1.2.0) as the
MCM host with FLICK or SKSE Menu Framework and MCM Helper, and Concord of the same version. Not together with MCM
Unlocked. Use it in a new profile and a new game: never on a save made without MCM Bridge. Details:
`companion\README.md` (also inside the archive).

## Known limitations

- Tested on two modlists (593 and 4,217 mods) on one machine, Skyrim SE 1.7.104 with SKSE 2.3.1. Other game versions
  are read by the same rules but are less tested.
- Plugin records, MCM menu decompiling and `hccheck` need houseCARL; houseCARL reads only the profile MO2 has selected.
- Delivery (`deliver install`), the generated bridges and the Chronicle have been built and checked offline but not yet
  played in a game by anyone but the author.
- Companion: a full dump of every MCM menu on a large list takes several minutes or more; a write MCM Bridge answers
  "busy" is retried for up to 10 seconds and then reported as not done. Menus MCM Bridge does not host (SKSE Menu
  Framework, PrismaUI, ImGui) are out of its reach; Concord reads those offline. No help texts from the live menus.
- Long answers are cut to about 1,500 characters over MCP and name the file that holds all of it (`detail=full` shows
  more).
- Windows only (release art and the Companion use Windows APIs).

## More

- `CHANGELOG.md` - what changed.
- `THIRD-PARTY-NOTICES.md` - the licenses of the libraries the release ships (LZ4, xxHash, Tomlyn, YamlDotNet, and
  the Companion's CommonLibSSE NG, MCM Bridge header, spdlog, fmt, nlohmann-json, DirectXTK, DirectXMath, rapidcsv,
  Xbyak).
- `companion\README.md` - the Concord Companion SKSE plugin (live MCM reading and setting).
