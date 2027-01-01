# Concord

![Concord 0.2.5: it tells you what it could not check, and hides more passwords from mod settings. A window app, no AI needed](docs/images/concord-banner.png)

**The whole picture of your Skyrim modlist, in plain words.**

**Download:** [Nexus Mods](https://www.nexusmods.com/skyrimspecialedition/mods/204041) · [GitHub releases](https://github.com/Dopem00/Concord/releases)

## New in 0.2.5: repairs

- **Passwords and keys:** some mods keep a password or a key in their settings. Concord now hides many more of them: in the window, on the command line, in reports and in answers to your AI app. It can still miss one, so look through a file before you share it.
- **Did you share a file that Concord 0.2.4 or older wrote?** Those versions hid only some passwords and keys. Look through the file. Is one in it? Then change that password, or make a new key. If you used Concord with an AI app, the app may have read one too. The update does not change old files.
- **Concord tells you what it could not check:** some answers said "ready", "fine", "up to date" or "0" although Concord had not looked or could not read a file. Where we found that, it now says so.
- **Updates:** Concord no longer calls an update safe when its author writes that it is for another game version or needs a new game. It can miss such a note: read the page first.
- **My Concord patches checks more:** this page shows which patches Concord made for you no longer fit after a mod update, and writes them again, with one Undo. New: dark face files Concord copied, recipe lines for SPID, KID and SkyPatcher, and patches for a plugin update.
- **Repaired by Piranha91:** "Patches you already have" said "0" when no other list had been searched. And Concord now finds SKSE in a mod's Root folder (Root Builder).
- **Skyrim VR lists, made by Piranha91:** Concord knows a VR list, finds SKSEVR and reads the VR Address Library, SkyrimVR.ini and the VR logs. Nobody has tried the final version on a real VR list yet.
- **Creations:** the IDs for the console and the number of used plugin slots could be too low. Now the game's own Creations are counted.

**Not tried yet:**

- Skyrim VR: Piranha91 tried their version on a real VR list, reading only. We changed a few things since then and have no VR list, so nobody has tried the final version on one yet. A VR game that really does not start was not tried.
- The new kinds in My Concord patches: tried on made-up lists only. Nobody has looked at a refreshed face in the game yet.
- Passwords: tried with made-up settings files only. We opened no real key files for it.
- Concord Capture: tried with a small test program, not with a real Mod Organizer.

## From 0.2.4: what do you see in the game?

- **What do you see in the game?** On the page Fix it, pick from 29 things or type your own words: purple things, dark faces, no sound, a loading screen that never ends. Concord looks for the cause in your files and gives you a step to try. It says "Found" only when a file shows the fault, else "Possible".
- **Put lost land back:** a later mod brings an old copy of the ground, and another mod's hill, path or grass is gone. Concord finds these places and can put the ground back with a small patch. It stays off until you turn it on, and you can undo it.
- **Lost script settings:** a later mod empties a setting a quest or an object needs. Often no log says so. Concord names both mods and what you can do.
- **My Concord patches:** a mod was updated, and a patch Concord made for you still holds the old values? This page shows it and writes those patches again, with one Undo.
- **Update helper programs with one press:** a newer houseCARL or WHAM is tried once beside yours before it takes over. You can go back to the version before.
- **More crashes with a known fix:** 79 instead of 67. Most crashes still have no ready fix, and Concord says so.
- **Less waiting, fewer false alarms:** from the second time on Concord asks Windows what changed instead of looking through every folder. A check you closed in the middle goes on at the next start. Broken links that another plugin already repairs are not counted any more.
- **Skyrim 1.5.97 and big lists:** Concord now uses the rules of 1.5.97 for SKSE plugins. Not tried in a real 1.5.97 game yet. And one plugin that houseCARL cannot read no longer stops the whole check.
- **Fixes with a preview and an Undo.** Concord can do many of the fixes itself, when you say yes.
  [What it can change for you](#fix-it-what-concord-can-change-for-you)

![What do you see in the game: pick what is wrong, and Concord looks for the cause in your files](docs/images/desktop-44-what-do-you-see.png)
![Put lost land back: the places where a later mod took ground away](docs/images/desktop-45-put-lost-land-back.png)
![My Concord patches: which ones no longer fit your list](docs/images/desktop-46-my-concord-patches.png)

**Did you ever write a navmesh patch with Concord 0.2.3 or older?** The navmesh patch of Concord 0.2.3 or older could list some outdoor ground in the wrong place, so people might not find their way there. Such a patch was only possible on the command line, with concord navmesh nvpp patch. If you have one, turn it off in Mod Organizer. Then run your command again with 0.2.4 or newer, but give the patch a new file name in a new mod folder, and leave the old patch out of the plugin list. Turn the new one on and let it load last. If you never typed that command, you have nothing to do.

From 0.2.3: the pages Skyrim won't start, Take a mod out, What changed this place and Find patches.

![Skyrim won't start: the first thing to fix, and the mod it is in](docs/images/desktop-40-skyrim-wont-start.png)
![Take a mod out: what needs the mod, and what it leaves in your save](docs/images/desktop-41-take-a-mod-out.png)
![What changed this place: the mods that change Riverwood, and what is lost](docs/images/desktop-42-what-changed-this-place.png)
![Find patches: a patch that was on this PC already, turned off](docs/images/desktop-43-find-patches.png)

The list in these pictures is made up.

**Not tried yet, from 0.2.4:**

- Put lost land back: Concord compared the ground by its numbers. Nobody has walked over the places in the game yet.
- The steps that "What do you see in the game?" suggests: we have not tried them in the game.
- The quests behind lost script settings: Concord reads this from the files, we did not play them.
- My Concord patches: tried with the real houseCARL and the real xEdit, but only on a small made-up list.
- The update button: tried with the real houseCARL on an earlier build (from 2.2.2 to 2.2.3 and back), not again on the final one. It was never tried with the real WHAM.
- Skyrim 1.5.97: the new rules for SKSE plugins were checked with made-up files, not in a real 1.5.97 game.
- Still open from 0.2.2 and 0.2.3: nobody has pressed the button in a running Mod Organizer, changed settings were not looked at in the running game, the page "Skyrim won't start" was not tried on a real list that does not open, nobody has played on after Take a mod out, and the new parts of Concord Companion have not run in the game.

**Concord is a window app and works fully without AI.** Set it up, run the checks, read what was found, fix it, all by
clicking. No AI app, no account, no command line. If you do use Claude Code or Codex, Concord still works with them too.

Concord is the master tool for your Mod Organizer 2 modlist. It checks your list, fixes what it can and keeps it
organised: with its own checks, and by running or recommending the right other tools. It does not promise to fix
everything. When a fix mod or another tool is the right answer, Concord names it and says why.

**Start with your crashes.** Concord reads every crash log, groups them into separate crashes, and when it knows a fix
mod for one of them, it names that fix first. Then it checks the rest
of your list, most urgent first: plugins, SKSE plugins, saves, conflicts, updates.

![Home: your list at a glance](docs/images/desktop-20-home.png)

## One download

`Concord-<version>.zip` holds everything: the window, the command line and the connection for AI apps. It holds one `Concord`
folder: unzip it and drag that folder wherever you like, e.g. `C:\Tools\Concord`. It is not an MO2 mod: do not install it through MO2.
Do not start it from inside the zip: nothing happens then. Keep it outside your Mod Organizer 2 folder: your notes go into a `Concord` folder there.

**Nothing to install first.** .NET is inside the download (about 52 MB, 130 MB unpacked). The two programs and the texts are
at the top of the folder. The program's own files are in its `app` folder, which you never need to open. The window also uses Microsoft's
[WebView2](https://developer.microsoft.com/microsoft-edge/webview2/), which is part of Windows 11. On Windows 10 it is
usually there already; if not, the window says so and links the download.

## Pick how you use it

### A. Window only (no AI needed)

**What it does for you:** a window that checks your list and shows the results as cards, most urgent first. Each card
says what it found, why it matters and what to do. No AI app, no account.

**Install**
1. Unzip Concord and drag the `Concord` folder inside wherever you like, outside your MO2 folder. Do not start it from inside the zip: nothing happens then.
2. Start `ConcordDesktop.exe` (double-clicking `concord.exe` opens it too) and pick **Window only**. Windows may say that it does not know this program, because it is not signed. If you got it from Concord's Nexus, GitHub or Dwemer page, click More info, then Run anyway.
3. The setup finds Mod Organizer and asks for your profile. Get ready shows which free tools add more checks, with
   their download pages.

**First use**
1. Run the first check: quick (about 5 minutes) or full (15 to 20 minutes on our list of over 4,200 mods). Stop it any
   time and finish it later.
2. Open a card on Home and do what it says.
3. After you change your list, press **Check again**. It re-checks what is out of date.
4. If you like, add a button to Mod Organizer: Settings > Your list > Add a button. Then close Mod Organizer and start it
   again, because it looks for new plugins only when it starts.

![The Crashes card: known fixes first](docs/images/desktop-21-crashes-known-fix.png)

### B. Optional: with your AI app (Claude Code / Codex)

**What it does for you:** your AI app gets the whole picture of your list. Ask in plain words ("my game crashed, check
the logs with Concord") and it reads Concord's answers before it suggests or changes anything, instead of guessing. It
can also do the parts that need judgement, like searching for a patch or reading a mod page for you.

**Install**
1. Unzip Concord and drag the `Concord` folder inside wherever you like, outside your MO2 folder. Do not start it from inside the zip: nothing happens then.
2. Start `ConcordDesktop.exe` (double-clicking `concord.exe` opens it too) and pick **Window and AI app (both)**.
3. The setup finds Mod Organizer and asks for your profile. Then it adds Concord to Claude Code with your click, or
   shows the lines to paste for Codex (after setup, Tools > Concord in Codex can add them for you, with a backup). It
   shows the exact change first, and Remove undoes it.
4. Done. The setup ends with "You're set": from now on just ask your AI app. You do not need the window for that, but
   you can open it any time.

![The end of the AI setup: you're set](docs/images/desktop-13-youre-set.png)

**No window wanted?** Do the same from the command line:

    C:\Tools\Concord\concord.exe init --instance "<folder with ModOrganizer.ini>" --profile "<the profile you play>"
    C:\Tools\Concord\concord.exe connect claude-code --yes
    C:\Tools\Concord\concord.exe connect claude-code --part plugin --yes

For Codex: `connect codex --yes` and `connect codex --part guide --yes`. Add `--dry-run` to see the change first, or
`--undo` to take it back. Or ask your AI app to set Concord up from its folder. The details are under
[Installation](#installation) below.

**First use**
1. Open Claude Code or Codex.
2. Ask: "Check my modlist with Concord." The first time, it runs the first check.
3. Then ask anything about your list: a crash, a conflict, which mod wins a file, what changed since yesterday.

### Both at once

You can use both at the same time. The window and your AI app share the same notes and settings: look at a card in
the window and ask your AI about it.

## What it checks and fixes

- **Crashes:** your crash logs grouped into separate crashes, with the known fix named first. Each names the
  nearest object and its plugin, when the log has them. Mark one fixed, and Concord tells you if it comes back.
- **Plugins:** missing masters and LOOT's notes; with houseCARL, every plugin checked: broken references, dark faces
  and more.
- **SKSE plugins:** will each one load on your game version.
- **Saves:** your newest save, read on a copy. A cleaned copy through ReSaver++ only when you say yes.
- **Conflicts:** which mod wins any file, and which copies really differ.
- **Updates:** newer versions on Nexus, and files their authors removed. The window asks before it looks. You download
  and install them yourself.
- **Settings:** the settings of your mods on one page, with a search, and where each one can be changed.
- **Hotkeys:** keys bound by more than one mod, the free ones, and how each key can be changed.
- **Patches:** patches you already have but did not install, patches older than the mod they patch, and patches on Nexus
  for the mods you pick.
- **Ask Nexus:** which downloads hold a file of a given name, and which mods need a given mod.
- **History:** what changed in your list and when.

![The Updates page: which mods have a newer version on Nexus, and which files are gone](docs/images/desktop-28-updates.png)

**Safe:** a check only reads. Your mods, your saves and Mod Organizer are never changed by a check. Anything that
changes Mod Organizer, the game or other running programs asks first in the window and through an AI app; on the
command line the command itself is your yes. What Concord sends is a Nexus lookup (your mods' Nexus
numbers and, for some mods, the numbers of their installed files; the names of the mods you pick in Find patches; or the
file name, mod number or checksum you ask about; no account, no key) and, about once a day, a question to GitHub: is there
a newer houseCARL or WHAM? By default the window asks first. Concord downloads something only when you press "Install it for me"
or "Update": houseCARL or WHAM, from its author's GitHub page. Through an AI app or the command line a check makes the Nexus
lookup by itself, unless Internet is set to Never in the window's Settings, or you pass `--offline` or set `CONCORD_OFFLINE=1`.

## Fix it: what Concord can change for you

Every fix works the same way: a preview in plain words first, then your yes. A fix to a plugin goes into its own new mod
folder and your original files stay as they are. Where Concord has to change a file that is already there (Mod
Organizer's lists when you turn a mod on or off, a setting an update undid, a game INI, SkyrimNet's own settings), it
keeps a backup first. Undo takes a fix back, and each one is written down in History.

- **Fix it from the window:** a patch for broken links, and a mod or plugin turned on, off or moved. Each with a preview
  and Undo. For a mod or plugin turned on, off or moved, Undo works until you open Mod Organizer again.
- **Mods on or off:** a mod together with its plugins, as one change.
- **All settings:** change a setting where a file is known to be read. The new value goes into a copy of the file in the mod
  `Concord - Settings`, or into the game's INI with a backup. SkyrimNet's settings are changed in its own files. On our list
  that is about 8,000 of 60,000 settings. For the others Concord names the menu or the file.
- **The exact file:** for SKSE, a plugin that does not fit your game version and a crash with a known fix, Concord finds the
  file on the Nexus page. You download it yourself.
- **xEdit checks that write their own patch:** objects placed twice, broken keywords, two pieces of gear in one slot,
  objects placed far above or below the world. Missing meshes are listed for you, without a patch. Rebuilt from
  nicktheduke's Sloppy xEdit Utility Package, as its page allows, with credit. No xEdit needed.
- **Dark faces:** which NPC, which mod wins, and a fix you see before it is written.
- **ITM cleaning, on a copy:** the cleaned plugin goes into its own folder and the original is not touched. ITMs are
  often harmless: your choice.
- **Too many plugins:** Concord finds the plugins that can be made light, hands the job to ESLifier by MaskPlague, and
  checks what it wrote.
- **Edits an update undid:** the setting changes you noted for a mod, written again after an update overwrites them.
- **SPID, KID and SkyPatcher lines:** written from a short recipe and checked against each tool's own rules first. A
  line the tool could not read is refused with the reason, instead of doing nothing in game.
- **Install a batch:** mods you already downloaded, installed one after another through MO2's own installer, with a
  check after each and a stop at the first error. Concord does not download mods. This is not in the window: it runs on the
  command line or through your AI app. It needs two extra Mod Organizer plugins, MO2 Agent Control and Concord Install.
  Concord Install is not in this download yet: it comes later as its own file. Its source is in the companion-mo2 folder
  on GitHub.
- **Record clashes:** pick a mod and see which of its records another plugin changes, and what your game uses in the
  end. For the clashes you choose, Concord can write a small patch.
- **Change a key:** a new key for a mod's hotkey, where the mod's settings file is known to be read. For the others it
  says how the key can be changed, or that the mod fixes it.
- **Your own copy of a plugin after its mod updates:** what changed, and a patch with what your copy now needs.
- **Put lost land back:** ground that a later mod covered with an old copy, put back in one patch, the mod
  `Concord - Lost Land Patch`. It stays off until you turn it on. Where Concord is not sure it asks you, and where the edges
  would not meet it leaves the place alone.
- **My Concord patches:** which patches Concord made for you no longer fit after a mod update, and one button that writes
  those again, all or none. Some patches need houseCARL for that. Copied dark face
  files, recipe lines and plugin updates are checked too, the lost land patch, setting and hotkey mods not yet.

### When something breaks

- **What do you see in the game?** 29 things to pick from on the page Fix it, or your own words. Concord looks for the cause in
  the files of your list: "Found" when a file shows the fault, else "Possible" with a step to try. It names what no file can show.
- **Lost script settings:** a later mod leaves a script setting empty that an earlier one had filled. Both mods are named.
- **When Skyrim won't start:** the page "Skyrim won't start" has eight quick checks for a game that does not open: the game's files, SKSE, Address Library, missing
  files that a plugin needs, too many plugins, plugins for a newer game version, SKSE plugins that did not load, and the
  newest crash log. It shows the first thing to fix. If a plugin needs a file you don't have, one button turns it off with
  every plugin that needs it.
- **Take a mod out:** which of your other mods use a mod, and what it leaves behind in a save. It also lists what it could
  not check.
- **What changed this place:** the mods that change the ground, the objects, the paths for NPCs and the light and weather of
  one place, whose version is used, what is lost, and when each mod came into your list. It reads plugins: replaced models
  and textures, distant land, and what scripts do while you play are not looked at.
- **Health check and fix plan:** one summary you can read in a minute, and every finding as one list of fixes, worst
  first, each with how safe it is and how to undo it.
- **What changed since it last worked:** mods and plugins added, removed or moved since your last session without a
  crash.
- **Cell bisect:** a place that crashes or freezes, narrowed down round by round to the plugin, then to the object,
  with the game running through DevBench.
- **Logging check and log copies:** is your crash logger working, is Papyrus logging left on, and a copy of each
  session's logs before the next game start overwrites them.
- **Copy for help:** one button copies a ready post about a crash for Reddit or Discord.

### Navmesh Doctor

Navmesh is the ground NPCs walk on. When mods disagree about it, NPCs get stuck, walk into walls or take strange routes.
Navmesh Doctor reads the navmesh of your whole list, gives it a score, names the worst places and whose navmesh wins
there. On the command line, not in the window, it can also write a patch that sends the game's long NPC routes
around broken ground.

Fault in Concord 0.2.3 and older: the patch made by `concord navmesh nvpp patch` can give some outdoor places a wrong entry. If you use
such a patch, turn it off in Mod Organizer and run the command again with this version, under a new file name
in a new mod folder and without the old patch in `--plugins`.
Turn the new one on and let it load last. The window of those versions never made one.
`concord navmesh nvpp verify --patch "C:\...\YOUR.esp" --plugins "C:\...\A.esm,C:\...\B.esp"` tells you if yours has the fault.
It needs the plugins the patch was made from, each with its whole path.

## What's next

- **A first real try of what is new:** the new pages on lists other than ours, the lost land patch in the game, the button in a running Mod Organizer,
  and the new parts of the in-game helper.
- **The navmesh generator** below.

### In development: a navmesh generator

- **A new navmesh generator** (early, not ready to try): a fork of
  [NavmeshGenerator by ultimebobo](https://github.com/ultimebobo/NavmeshGenerator). The idea is to plan first: map all
  the walkable ground of an area, with its doors, stairs and pillars, and decide every triangle and every link before
  anything is baked. The old navmesh's information stays: preferred routes, water, doors, the parts that switch on
  and off. Because the joins between cells are planned together, they match from the start instead of being patched
  afterwards. Concord reads your list and hands the generator what it needs. We are testing it on a few small areas
  around Whiterun first. The goal is the whole game, once those hold. No date yet.

Plans can change order. No dates. What actually ships is in the [changelog](https://github.com/Dopem00/Concord/blob/main/CHANGELOG.md).

## houseCARL: strongly suggested

Concord runs without [houseCARL](https://www.nexusmods.com/skyrimspecialedition/mods/181738), but its deepest checks
read your plugins' records through it.

- **Needs houseCARL:** the plugin check (every plugin's records: broken references, dark faces and more), your MCM
  menus' hotkeys, patch tracking, and the record-based checks your AI app can ask for. In the window, three check
  screens use it for their main part (Plugin check, Hotkeys and Patch tracking); each still shows what it can without
  it.
- **Works without it:** "What do you see in the game?", lost script settings, Put lost land back, the four pages of 0.2.3, crashes and their known fixes, SKSE plugins, saves, missing masters, LOOT's notes, the hotkeys
  in mods' config files, which mod wins, updates, the daily Nexus facts on your mods (Concord asks Nexus itself),
  patches you already have, and patch age.

### houseCARL without an AI

houseCARL is a separate program. It is optional and needs no AI. Concord starts it by itself to check your plugins.

**Do:**

- In Concord, open Settings and press "Install it for me" next to houseCARL. Or download the zip from the [houseCARL page](https://www.nexusmods.com/skyrimspecialedition/mods/181738) and drop it anywhere on the Concord window.
- When Concord says that houseCARL is installed, press "Check again".

**Don't:**

- Don't run `houseCARL-Setup.exe`. It is only for AI apps, and it puts a second copy into your user folder. If you did run it, start it again and pick [4] Uninstall.
- You don't have to install houseCARL as a mod in Mod Organizer. If you already did, Concord finds it there.

**No houseCARL?** Press "Go on without it". The full check then leaves out only what needs houseCARL. Crashes, saves, SKSE plugins, updates and Record clashes work without it.

## Works next to

- [Crash Logger](https://www.nexusmods.com/skyrimspecialedition/mods/59818) (or Trainwreck): Concord reads the crash
  logs they write; the game itself writes none.
- [Phostwood's Crash Log Analyzer](https://phostwood.github.io/crash-analyzer/skyrim.html): a detailed reading of one
  crash log in your browser. Concord does not use it or replace it; together they give a second opinion on the same
  log.
- [LOOT](https://loot.github.io/): Concord shows LOOT's notes for each plugin from LOOT's masterlist. It does not sort
  your load order; run LOOT once so it downloads its masterlist.
- [ReSaver++](https://www.nexusmods.com/skyrimspecialedition/mods/196293) (optional): Concord's own save checks run
  without it. With it, the Saves card adds a Papyrus report and a cleaned copy of a save, made only when you say yes.

**Needs:** Windows 10/11 x64, Mod Organizer 2, Skyrim SE/AE (1.5.97, 1.6, 1.7; tested on 1.7.104; Skyrim VR 1.4.15
is new, see Game versions under [Compatibility](#compatibility)). .NET is inside the download. The window also needs WebView2 (part of Windows 11). More under
[Requirements](#requirements).

![Your tools: every tool Concord can use, what it does and whether it was found on this PC](docs/images/desktop-33-your-tools.png)

## How it was made

Concord is built with heavy AI help. Anthropic's Claude, through Claude Code, writes and tests the code; a second AI
reviews the changes; a human decides what ships; every release runs on a real list of over 4,200 mods before it goes
out. Using Concord needs no AI: the window and the command line work on their own.

The rest of this page is the full manual.

- License: GPL-3.0 (Concord's own code GPL-3.0-or-later; the parts ported from SkySteward GPL-3.0-only; see `LICENSE`,
  `NOTICE`). Third-party licenses: `THIRD-PARTY-NOTICES.md`.
- Author: Dopem.

## What it is

Concord is the master tool for your Mod Organizer 2 modlist: it reads the whole list first (every mod, plugin, record,
script, SKSE DLL, hook, hotkey, config file, crash log, save and SkyrimNet prompt), checks it, keeps a record of what
changed and what you decided, and sends each job to the tool that should do it: its own checks, or the right other
tool (houseCARL, ReSaver++, LOOT, a known fix mod). It does not promise to fix everything; recommending another tool or
a fix mod is a normal answer.

**Three ways to use it.** In the window: Concord Desktop, no AI needed. On the command line: **concord.exe** is a
complete tool, and its checks need no AI at all. Or, optionally, with [Claude Code](https://claude.com/claude-code) or
Codex: the same commands become MCP tools, and seven skills make the AI read before it writes.

**For** modlist builders (Wabbajack list authors included), heavy MO2 tinkerers, mod authors, and anyone who mods with
or without an AI at their side. It works on **the list you already play**: Concord reads it in place and never changes
it on its own. We built it on, and use it on, our own list of **over 4,200 mods and 3,600 plugins**.

## Why we built it

AI help on a big modlist goes wrong when it guesses. It patches a plugin without knowing which mod wins that record. It edits a file inside someone else's mod, and the next update quietly undoes it. It blames the wrong mod for a crash. We learned all of that the hard way, on our own list.

Concord puts things in the right order: **look first, then act, then write it down.**

- **Look first.** One indexed picture of the whole list. On ours: 1,248,743 file paths, 516 archives, about 480 SKSE plugins, 10,034 quests and 177,424 dialogue lines.
- **Act with the right tool.** Records and patches go through houseCARL, the running game through DevBench, live script stacks through SkyLink, saves through ReSaver++ on a copy, and MO2 changes through MO2 Agent Control inside Concord's locked, backed-up change window.
- **Write it down.** An append-only ledger of what changed and when, your decisions with their reasons, values a tool keeps rewriting, and the hand edits you record inside other authors' mods, checked again after every update.

## Known fixes first

When Concord finds a problem that a fix mod is made for, it names that fix **before anything else**.

![concord crashes on 31 crash logs: four known fixes named first with their Nexus links, then the crashes grouped by address](docs/images/shot1_crashes.png)

What the list covers: the signatures of **79 known crashes and problems**, and the 26 fix mods made for them, each with its author, its page and where the signature comes from (the fix's own page, its write-up or its ini). An offset given for one game build only matches a crash log from that build.

- [Crash Fix Compendium](https://www.nexusmods.com/skyrimspecialedition/mods/198155) by Yuof: 26 crashes, from its own write-ups.
- [Chicken Soup](https://www.nexusmods.com/skyrimspecialedition/mods/198862) by Asciim0v: 22 crashes, the address per game version from its page and its ini.
- [Havok Solver Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/194392) by Zzyxzz, [Water Collision Crash Fix NG](https://www.nexusmods.com/skyrimspecialedition/mods/190886) by Monitor221hz, [BGSWaterCollision - CrashFix](https://www.nexusmods.com/skyrimspecialedition/mods/181562) by Tesfantom (the two water fixes: use one, not both), [Keyboard Offset Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/187246) by Ormcloakstay, and [Address Library for SKSE Plugins](https://www.nexusmods.com/skyrimspecialedition/mods/32444) by meh321 (named when a plugin needs it and the file for your game build is missing).
- Since 0.2.4: [SSE Engine Fixes (skse64 plugin)](https://www.nexusmods.com/skyrimspecialedition/mods/17230) by aers, Nukem and Ryan, [Shadow Scene Node Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/193863) by Bottle, [Fix - crash on thunder](https://www.nexusmods.com/skyrimspecialedition/mods/202801) by EvilCreator, [Block Condition Freeze CTD Fix](https://www.nexusmods.com/skyrimspecialedition/mods/193168) by Kenny Leone, [Precision Trail Crash Fix (PrecisionTrailFix)](https://www.nexusmods.com/skyrimspecialedition/mods/204912) by serval, [Quest Journal Overhaul - Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/199346) by zhuabaobao123.
- New in 0.2.2: [Racemenu(SKEE) cosave Load Crash Fix](https://www.nexusmods.com/skyrimspecialedition/mods/173617) by Acro, [Broken Armor and Mesh Crash Fix - NiTriShape Data (SKSE)](https://www.nexusmods.com/skyrimspecialedition/mods/191619) by Nyrquel, [OStim Node Diet](https://www.nexusmods.com/skyrimspecialedition/mods/195354) by htdshadow, [Shape Buffer Release Null Fix 1.6.1170 (AE)](https://www.nexusmods.com/skyrimspecialedition/mods/203192) by kozkdnqkd, [Fix - crush on change equip](https://www.nexusmods.com/skyrimspecialedition/mods/201287) by EvilCreator, [JContainers Save Wipe Fix](https://www.nexusmods.com/skyrimspecialedition/mods/198366) by Yuof, [Biped Root UAF CTD Fix](https://www.nexusmods.com/skyrimspecialedition/mods/204295) by RandyLua, [Keyboard Buffer Crash fix](https://www.nexusmods.com/skyrimspecialedition/mods/203356) by kezc, [Combat Pathing Revolution NG](https://www.nexusmods.com/skyrimspecialedition/mods/196650) by cidalex and [Maximum Carnage Null Guard](https://www.nexusmods.com/skyrimspecialedition/mods/183610) by tonycubed2.
- Three by Concord's author, and the answer says so plainly: [Door Path Null Cell Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203747) (crashes at SkyrimSE.exe+01B4D9F with TeleportDoorSearch on the stack), [Papyrus Long String Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203904) (crashes at SkyrimSE.exe+14AA7ED, and saves holding a Papyrus string of 4096+ bytes) and [FaceMorphLock Fix](https://www.nexusmods.com/skyrimspecialedition/mods/203632) (a face-morph freeze writes no crash log, so it is listed but not matched automatically). All three are also in one file, together with a fix for NPC sizes: [Dopem's Fixes - All in One](https://www.nexusmods.com/skyrimspecialedition/mods/204402). Take that one if you want more than one of them. You do not need both. With it installed, Concord counts the three as installed.

Crash triage, the session report, the save report and the SKSE plugin check name a matching fix first. The list is a plain file (rules\knownfixes.json): a mod author can add their own fix's signature in a private rules pack, or send it to us for the shipped list. Beyond that list, Concord passes on LOOT's own masterlist messages (requirements, incompatibilities, dirty edits) and names retired Nexus files and missing requirements. A second block in that file names causes that have no fix mod yet, as something to check: at the moment one, a marker crash.

## Before and after

**"My game keeps crashing."** Before: you read Crash Logger logs line by line. With Concord: **concord crashes** took our 31 crash logs (2 of them could not be read) and gave back 14 different crashes, 4 with a known fix named first, each one placed in a mod, the game, or Windows and its drivers. It took 9 to 15 seconds.

**"Which of my plugins are broken?"** Before: xEdit, one plugin at a time. With Concord: **concord hccheck** ran houseCARL's check over all 3,688 plugins and found 390 broken references, 28,638 script properties nothing fills, 4,618 faces whose head mesh and skin tint come from different mods, and 8,792 NPCs with no baked face. The window shows first what you can act on: on that list 396 problems in 96 plugins. Rerun after a change, it only sweeps what changed.

![concord hccheck over 3,688 plugins: 390 broken references, 28,638 script properties nothing fills, 4,618 mixed faces, 8,792 NPCs with no baked face](docs/images/shot3_hccheck.png)

**"Which mod wins this file?"** **concord which** shows the winner and the whole override chain, loose files and archives alike. On our list, MCM Bridge's SKI_ConfigBase beats the one inside SkyUI's archive, exactly as MCM Bridge needs.

![concord which shows the mod that wins each of four files and what it overrides; concord dlls checks 477 SKSE plugins](docs/images/shot2_which_dlls.png)

**"Where is this setting really set?"** **concord settings find** searches one name across the game INIs, mod configs, MCM Helper, SkyUI menus, StorageUtil JSON and the game's GMSTs and globals, and names the value that wins and the file it comes from.

**"Ask in plain words."** In Claude Code: "My game crashed a few times this week, check the logs with Concord." Claude calls Concord's tool, reads the answer, and tells you which fix to install.

![Claude Code asks Concord about 31 crash logs and answers: 14 different crashes, 4 of them with a fix you can install](docs/images/shot4_claude_code.png)

## The new commands in 0.2.5

- **My Concord patches**: `concord patches status` and `patches refresh` also cover dark face files, recipe lines and plugin updates.

## The new commands in 0.2.4

- **What do you see in the game?** `concord symptom list` names the 29 things, `concord symptom purple` looks for the cause of one, and your own words work too.
- **Lost script settings**: `concord lost [--json]`: the settings a later plugin emptied, patches older than their mod, and two mods with one script name. It runs on its own, and `concord records` runs it too.
- **Put lost land back**: `concord land` shows the places and what a patch would do. `land pick` answers its questions, then run `concord land` again. `land look --yes` writes what you saw last, with Mod Organizer and the game closed. `land status` says how it stands, and `concord xfix undo ID --apply` takes it out.
- **My Concord patches**: `concord patches status`, `patches refresh [--apply]`, `patches changes`, `patches undo ID [--apply]`.
- **Helper programs**: `concord tools newer` asks GitHub, `tools update housecarl` gets the newer one, `tools back housecarl` goes back to the version before.
- **Read every folder again**: `concord extract --force`, once, if you changed your mods from Linux.

## The new commands in 0.2.3

- **When Skyrim won't start**: `concord wontstart [--json]`: eight quick checks, no scan needed. `wontstart off --plugin NAME | --needs FILE` shows which plugins would go off together; `--apply --sha CODE` (the code from that preview) does it, and `mo2 undo ID --apply` takes it back.
- **Take a mod out**: `concord takeout MOD [--save NAME | --no-save] [--json]`: what needs the mod and what it leaves in a save (the newest one, if you name none). It reads only.
- **What changed this place**: `concord place NAME | X,Y | ID [--world NAME] [--since yesterday|played|DATE] [--json]`, or `place --crash [LOG]` and `place --save [SAVE]`. `place --survey` counts where the ground does not meet the next cell in the whole list.
- **Find patches**: `concord patches find "MOD A" "MOD B" [more] [--online] [--refresh] [--json]`: two to five mods, on this PC first, then on Nexus. It asks you before it asks Nexus; `--online` is that yes. Nexus' answers are kept for a day. It downloads nothing.
- **Your own words**: `concord symptom "won't attack"` finds the same check as `concord symptom npc-no-attack`.
- **Helper programs**: `concord tools` names a zip in the `tools` folder that only needs unpacking.
- **For AI apps**: `concord_look` has `place`, and `patches` in `concord_steward` can `find`. Since 0.2.4 an AI app can ask for "Skyrim won't start" and "Take a mod out" too.

## The new commands in 0.2.2

A command that writes needs your list named: `--workspace "<folder>"`, or `CONCORD_WORKSPACE` once per shell. `concord init` prints the folder. Commands that only read still use the last list.

- **The button**: `concord connect mo2 --part button` shows the files it would put into Mod Organizer's `plugins` folder; `--yes` puts them there and `--undo` takes them out.
- **All settings**: `concord settings page` lists every setting it finds, with where it is kept and how it can be changed. `settings change ID --value V` previews, `--apply` writes. When an AI app asks for a change, Concord's question shows you the old value, the new value and the file. `settings changes | undo ID | reapply` look after the changes, `settings export | compare --file FILE` save and compare.
- **Mods on or off**: `concord mo2 list`, and `mo2 set --mod NAME --on|--off --with-plugins [--apply]`: a mod together with its plugins.
- **What do you see in the game?** `concord symptom npc-no-attack` (or the button "NPCs don't attack" on the page Fix it): the likely reasons in the files of your list: found, possible, fine, and what no file can show. `symptom list` names what Concord has rules for.
- **Start again, or clear Concord's data**: `concord workspace fresh` forgets one list, `concord workspace remove-data` clears Concord's data for all lists on this PC. Both show first what goes and what stays; `--yes` moves it to the Recycle Bin.
- **The exact file**: `concord fixit files [--refresh]`: the file on the Nexus page for each step and your game version. It downloads nothing.
- **Hotkeys**: `concord hotkeys --verdict here|companion|in-game|fixed|unsure`, `--find MOD or KEY`, `--free`.
- **Concord Companion** (new and not tried in the game yet): `concord live keys | key | page | stop | diff`, an undo file for every write, and `--own` to work without MCM Bridge.

## The new commands in 0.2.1

Everything below is on the command line now, needs no AI, and changes nothing until you say so: a fix shows its preview first and writes only with `--apply` (for some commands `--yes`).

- **Fix it**: `concord fixit [--json]` names what to install for the crashes and SKSE plugins that were checked, each with its page; `fixit links` previews repairs of broken references.
- **Record clashes**: `concord clashes --mod NAME`: pick a mod and see which of its records another plugin changes, what your mod loses, and whether that looks wanted, harmless or worth a look. `concord clashes fix --mod NAME --card CARD | --record ID` puts your mod's values back: it shows every old and new value first, and `--yes` writes them into one patch plugin in its own new mod folder. No other plugin is changed. `--drop` takes one choice back, `concord xfix undo ID --apply` takes the patch back. In the window: the page Record clashes. What it cannot do is under Known limitations.
- **Safe MO2 changes**: `concord mo2 set --mod|--plugin NAME --on|--off|--before X|--after X [--apply]`, `mo2 changes`, `mo2 undo ID`: a plain-word preview, then a locked, backed-up, checked change with MO2 and the game closed, kept in the ledger and undoable.
- **ESLifier integration**: `concord eslifier slots | find | open | check [--json]`: plugin slot pressure and the picks ESLifier can flag or renumber, finding ESLifier and checking its settings, and after a run, every dependent patched and the output winning. Flagging stays ESLifier's job.
- **ITM override cleaning**: `concord itm status | plan PLUGIN | apply PLUGIN | check | undo PLUGIN`: a cleaned copy in its own mod; your original is never changed.
- **Dark face diagnosis**: `concord darkface status | explain NPC | plan | apply | undo`: which mod's FaceGen loses to which plugin, and an override mod that pairs them again.
- **Recipe writers**: `concord recipe plan --file RECIPES.json | apply | list | undo`: SPID, KID and SkyPatcher lines from short recipes, each checked against the bundled grammar and the installed DLL's version, written into one Concord file per mod in the mod folder `Concord - Recipes`, previewed first and undoable. In the window: Maintenance > Recipes.
- **Session diff**: `concord ledger since-good [--json]` and `ledger mark-good`: what changed since the game last ran without a crash, by net change.
- **Crash loop**: `concord crash loop status | plan | track | verify | checkin`: crash, named cause, fix plan, and whether the crash came back.
- **Cell bisect**: `concord bisect cell init | next | record | status | abort`: one cell crashes, the plugins touching it are halved round by round with their masters kept on. `--data-dir` reads each plugin's masters from its own header, so `--masters` is optional.
- **Navmesh doctor and NVPP patch**: `concord navmesh check | show | preflight | plan nvpp` and `navmesh nvpp check | patch | verify`: every active plugin's navmesh read by Concord itself, and one NAVI override patch. A patch from 0.2.3 or older must be written again. `navmesh cells | status`: per-cell input stamps for the navmesh generator, and whether an installed navmesh patch is out of date (`docs/navmesh-cells.md`).
- **xEdit ports**: `concord xfix missing-assets | stacked-duplicates | invalid-keywords | npc-gear-duplicates | z-range | udr`, and `xfix relevel --opt-in-relevel`. `xfix write PORT` previews a port's patch; `--apply` writes it into its own new mod folder, read back, in the ledger, with `xfix undo ID` (the window's Write the patch).
- **Health fix planner**: `concord health plan [--json] [--stale-days N]` turns every check's findings into fixes, worst first, with the command, how safe it is and how to undo it; `health fix --id ID [--dry-run]` runs only a fix's read, preview or copy.

The full list is in [CHANGELOG.md](CHANGELOG.md).

## Everything it does

Every name in bold is a real command in 0.2.5. On the command line it is **concord NAME**; in Claude Code it is part of one of eleven grouped MCP tools.

![Everything Concord does, in groups](docs/images/shot0_features.png)

**See everything**

- **inventory, deps, extract**: the Data folder exactly as MO2 presents it, three fingerprints per mod, masters and script links, and a per-mod catalog of configs, MCM menus, SkyrimNet content, animations, distributor files and DLL headers.
- **records**: quests, dialogue and attachments through houseCARL. **menus**: every SkyUI MCM menu, decompiled.
- **which**: who wins any file, with the whole chain. **which --conflicts**: only the copies that really differ (identical copies are no conflict).
- **settings find**: one setting everywhere it lives, with the winner. **keys**: one config file's keys and comments. **deadkeys**: settings keys nothing reads.
- **refs**: who references a script, mod event, settings key, plugin or form. **pex**: compiled scripts read back. **strings**: the menu labels inside a mod's SKSE DLLs.
- **hotkeys**: every key binding the menus and configs show, the clash candidates and the free keys (on our list: 109 bindings on 73 keys, 22 keys bound by more than one mod). `hotkeys set SETTING --key F7` previews a new key; `--apply` writes it into the mod `Concord - Hotkeys`, with `hotkeys changes` and `hotkeys undo ID` (the window's Change key). Only keys whose file is proven to be read are written; the others name the menu, or what is missing.
- **dlls**: will each SKSE plugin load on your game and SKSE build, judged by SKSE's own rules (on ours: 478 plugins, 477 fine). When SKSE's own log says a plugin was loaded, the log wins. **hooks**: which DLLs patch the same Address Library id.
- **patches local, pool, fomod**: the patch you already have. A plugin that masters both mods, active, installed but switched off, or in another MO2 list on your PC; a download you never installed whose plugin would install now; an installer option the FOMOD itself recommends for your active plugins that you did not take. Every hit is a candidate, not a fix, and what was not searched is listed. (from SkySteward by Piranha91)
- **patches find**: patches between two to five mods of your list, on this PC first, then on Nexus, each with the reason and how sure it is.
- **patches search, candidates**: a patch for two mods on the Nexus pages Concord holds (each mod's page and the patch collections you name), with every call and answer kept, every archive listing or page it could not read listed, and whether "no patch" may be said at all. One record per pair joins those finds with the ones already on your PC; each stays a candidate, not a fix, until a named check verifies or rejects it. (from SkySteward by Piranha91)
- **nexus find-file, nexus dependents** (also `patches wham search-files | dependents`): which Nexus archives hold a file with this exact name (a patch buried in a collection), and which Nexus pages declare that they need a mod. Concord asks Nexus itself, keyless, a few requests 3 seconds apart; nothing else to install (the method of WHAM nexus-api-tool by Cecell). In the window: Patch search, Ask Nexus, and "Who needs this mod" on a page row. Each answer is saved in the workspace with its date and Nexus's raw replies; every match is a candidate page to read, not a patch, and what was not covered is listed. Offline (Internet = Never) nothing is asked and the answer saved before is shown with its date. `--use-wham-exe` runs WHAM's own program instead, to compare. (The saved record and its handoff to patch search: from SkySteward by Piranha91)
- **patches age, review**: which of your patches were uploaded before the master upload you have, by the exact Nexus upload that holds each plugin (a file inside a patch collection, not the page's last update); one pair then compared record by record with Concord's own reader and field by field by houseCARL, against the earlier master staged outside MO2. A date is a reason to check, not proof; Concord downloads nothing, it names the exact file to fetch. (from SkySteward by Piranha91)
- **patches track, capture, compare, review, stash, order**: patch tracking. Name the patches you care about; Concord reads, through houseCARL, what each one carries and every record it shares with the plugins it patches, and keeps that as an observation. After an update or a reorder, a new observation is compared with the one you last reviewed: which of the patch's changes the master's update now overrides or undoes, which records newly disagree outside the patch, which winners moved. Only your explicit review moves the baseline. Plugin groups can be saved and checked against a later order (nothing is moved). HappyCRappy's snapshots and LoadOrderStash files can be imported. (from SkySteward by Piranha91)
- **catalog**: Nexus pages kept on disk with their whole file lists (old and removed files too), archive listings and what changed since, searched offline; Nexus is asked only when you add or refresh a page, never while Concord is offline. (from SkySteward by Piranha91)
- **author prepare, verify**: quote-checked author advice. An AI's reading of a mod page, where every quote is checked word for word against the saved page and the order advice and clashes are checked against your profile; pages that were not read are named. (from SkySteward by Piranha91)
- **loot**: LOOT's masterlist against your list, without starting LOOT. **nexus**: per mod, whether your installed file is still live or retired, page status, missing requirements.
- **lightid**: records whose ID does not fit a light (ESL) master, so that in game they change a different object: which plugin, what it lands on, what to do. No houseCARL needed.
- **hccheck**: houseCARL's check over every plugin: dangling references, missing masters, unreadable records, unbound script properties, dark faces, and with --dialogue the mod quests' dialogue wiring.
- **darkface**: each dark face in plain words: which NPC, which plugin wins its record, which mod wins its head mesh and skin tint, and the fix. For the faces a copy fixes, a previewed override mod with apply and undo; no other mod is ever changed.
- **assets**: the winning-asset budget (texture formats and sizes, a VRAM estimate, loose versus archived). **audio**: sound files the game may not play. **report**: early problems, in-game menus, config file roles, and the game INIs as the engine resolves them.

**Remember everything**

- **ledger**: an append-only record of every change (deploys, updates, settings, MO2 changes, reverts), with import from your notes, MO2's backups and backup folders.
- **installs show, gaps, choices, join**: installation history recorded by Concord Capture, an optional MO2 plugin (not in this download yet: it comes later as its own file; its source is in the companion-mo2 folder on GitHub): each archive's hash, version and Nexus ids, install, merge or replace, and the FOMOD choices; gaps names the mod folders the history does not account for, and join puts the installs into the ledger. Capture never goes online. (from SkySteward by Piranha91)
- **decide** keeps every setting decision with its reason. **pin**: values you decided that the game or a tool keeps rewriting; after each launch, every drift is named.
- **redo**: hand edits inside other authors' mods. After an update each one is reported as still applied, lost, gone or changed; **redo apply** writes the lost ones again (config keys in place, GLOB / GMST into a new patch plugin) after a preview with a diff, with a backup, a read-back and an undo.
- **upstream**: the problems you found in other people's mods, tracked until they are fixed. **library**: reuse reviewed maps and decisions on your next list.

**Diagnose**

- **wontstart**: why Skyrim does not start: eight quick checks, the first thing to fix, in which mod.
- **place**: every mod that changes one place, who wins, what is lost, and since when you have it.
- **crashes**: Crash Logger and Trainwreck logs grouped by signature, known fixes first, the DLLs and plugins near each, Lean Crash Helper NG's explanation of each crash, and your verdict per signature (a "fixed" crash that comes back is reopened). Hangs, stalls, freezes and slow loading screens from BlackBox, The Watcher and SkyrimDiag too; one event seen by several recorders is one row.
- **session**: one play session's report from the crash, Papyrus, SKSE and SkyrimNet logs, against the previous one. **bisect**: the changes between a good and a bad session, most likely cause first, with halving steps.
- **papyrus**: Papyrus log errors grouped by kind, script and mod. **papyrus lint**: every winning script checked against Papyrus Pitfalls and known slow patterns.
- **saves**: long Papyrus strings, script stacks, StorageUtil growth, and ReSaver++'s report, all on a copy. **saves clean**: a cleaned copy on your yes; the original is never touched. **cosave**: a save's SKSE co-save, read-only.
- **verify**: what is installed against the profile and the last session's logs.

**Change safely**

- **takeout**: before you turn a mod off: what needs it and what it leaves in a save.
- **mo2 begin, check, end, rollback**: around any MO2 change: the MO2 lock, a backup of the mod and plugin lists, exactly what changed, a warning when the ticked-plugin count drops, a ledger entry, and a full restore.
- **mo2 queue**: install several archives you downloaded in one safe window, each through MO2's own installer with its FOMOD choices, its plugins ticked and a check after each; it stops at the first error, and you take the whole batch back with `concord mo2 rollback` while Mod Organizer is closed (needs MO2 Agent Control and Concord Install in MO2). Concord Install is an optional MO2 plugin (not in this download yet: it comes later as its own file; its source is in the companion-mo2 folder on GitHub).
- **mo2 set, changes, undo**: Concord's own change to the lists: turn a mod or plugin on or off, or move it before or after another one. You see a preview in plain words first (with a note when other plugins need the one you untick). The change runs inside the same safe window, with MO2 and the game closed, and is undone in one step.
- **fixit**: what to install, from the checks that ran. It names SKSE when plugins need a newer one, and the right file of a mod whose DLL SKSE will not load on your game, with the mod's page. It also names each known fix for your crashes that is not installed. Concord changes no game file for these.
- **fixit** also names a cleaned copy of your newest save when ReSaver++ found something to clean (the copy only; your save stays as it is), and a missing master (turn it on if you have it, install it if not, or turn the plugin off).
- **fixit links, changes, undo**: the plugin check's broken links fixed in ONE new patch plugin, written by houseCARL into a new mod folder. You see every edit first (an entry removed, a field cleared, or pointed at a record you name); links in conditions are left to you. Your plugins stay as they are, and undo moves the folder out again.
- **launch-check**: before you launch: is the game or MO2 running, is the ticked count above your floor, is MO2 locked, does a master, SKSE or Address Library miss; and for a save, which plugins it lists that your profile lacks. READY only when Concord could look at all of it: otherwise it says NOT SURE and names what it could not read.
- **updates plan**: live Nexus versions, changelogs, the redo steps each update needs, safety tiers and download lists. **update status**: what changed since your last accepted run, and renamed mods.
- **deploy check, deploy guard**: a deploy list's checksums against the live files, and an MO2-write guard. They only check.
- **settings set**: stages a setting change as a patch mod with a before-and-after diff. It never edits a file in place.

**Settle your list** (the full pipeline, with Claude)

- **profile, dossier, controls, jobs, map**: what each mod does, read from its own code (settings, random rolls with their chance, actions, states), grouped into features.
- **rank, facts**: one owner per job: one defeat system, one needs system, one comment engine, chosen on facts. **ask**: only the questions your list actually raises.
- **sheet, decide**: every setting on a sheet with a reason, decided by code where it can and by Claude where it takes judgement. **rules**: your own changes to the rules.
- **deliver**: the result built as MCM Memory and MCM Recorder settings, config patches and game INI patches, installed into a **copy of your profile**. Experimental: built and checked offline, not yet played by anyone but the author.

**SkyrimNet**

- **skyrimnet**: layers, prompts, actions, triggers, awareness, usage, world rules, memory recall, a prompt budget per section, and the checks for SkyrimNet 0.28's turn-taking.
- **bridge, chronicle**: SkyrimNet bridges for your story mods and a Chronicle, generated, compiled and packaged. Experimental, like delivery.

**In the game**

- **live** with the optional Concord Companion: read every MCM menu in the running game, and set toggles, sliders and menus from a file (a dry run unless you say --write; every write leaves an undo file). **live diff** compares two such readings with the game closed.
- **test**: in-game test plans, exported as DevBench scenarios for the DevBench Companion skills.

**For Claude Code**

- Eleven grouped MCP tools, each taking action= the way the command line writes it: **concord_workspace**, **concord_scan**, **concord_look**, **concord_logs**, **concord_skyrimnet**, **concord_decisions**, **concord_map**, **concord_ship**, **concord_update**, **concord_release**, **concord_steward** (the SkySteward parts: patches you have, saved Nexus pages, author advice, install history). Answers are short and name the file that holds all of it; long runs become background jobs; installs and live writes ask you first.
- Seven skills: **concord** (check a list), **concord-diagnose** (logs, crashes, co-saves), **concord-inspect** (one lookup), **concord-update** (what changed), **concord-mod-research**, **concord-mod-install** and **concord-plugin-release**.
- Every skill carries the same "which tool for what" table: records and patches to houseCARL, MO2 writes inside Concord's change window, saves to ReSaver++ on a copy, the running game to DevBench, live stacks to SkyLink, offline analysis to Concord.

## For mod authors

![concord release check on the Concord zips, and concord hooks naming another DLL that patches the same address](docs/images/shot5_authors.png)

- **release check** before you upload: your Windows account name, your real name and e-mail (from git), user folders and local build paths, searched inside your DLL, pdb and zips (ASCII and UTF-16, zips inside zips too); licence files; zip layout; and that the shipped DLL matches the tagged source. *Saves you:* the upload you have to pull down again.
- **release package**: your SKSE plugin's zip (SKSE\Plugins layout with README, LICENSE and notices), a pdb zip and SHA256SUMS, byte-identical for the same input, then the release check over them. *Saves you:* hand-zipping every release.
- **plugin diff**: your old and new plugin compared record by record, field by field; with a FormID map, which records a compacted copy needs and at which IDs. *Saves you:* writing changelogs from memory, and patch authors redoing your update by hand.
- **plugin update / write**: your compacted or edited copy of a mod's plugin against the mod's update, three-way with the old version; the stale fields and new records written into a new patch plugin (or your copy, on your yes), at the IDs your FormID map gives, with a diff first, a ledger entry and an undo. In the window: Maintenance > Plugin update. *Saves you:* the record-by-record compare and copy a plugin update costs by hand.
- **hooks**: which other DLLs name the same Address Library id as yours (whichever loads second finds changed bytes). *Saves you:* a bug report that turns out to be a hook clash.
- **crashes** and **session** on your users' logs: their crash signatures against your own plugin, and the DLLs loaded near each. Add your fix to the known-fixes list and Concord points every user with that crash to it.
- **papyrus lint**, **pex**, **strings**, **refs**: check your scripts against Papyrus Pitfalls, read compiled scripts back, see your DLL's menu labels, and find who calls your script or mod event.
- **redo** and **upstream**: for authors who patch other mods: which of your edits an update undid, and the bugs you reported in someone else's mod.
- **live dump** (with the Companion): every MCM page and option as the game shows them, for testing your menus.
- **test plan** and **test export**: in-game test plans, exported as DevBench scenarios that the DevBench Companion skills run. *Saves you:* clicking through the same checks after every build.
- **release art**: page pictures in the three sizes the sites use (1920x1080, the Nexus header, the GitHub social preview): plain text cards, or designed cards with a mark drawn by code or your own logo beside the text. *Saves you:* opening an image editor for a first page picture.
- Three skills for Claude Code: **concord-plugin-release** (archives, page pictures, the release check, a publish checklist that stops before every post), **concord-mod-research** (a verdict with sources before any install) and **concord-mod-install** (download, staging, the MO2 change window, redo records).

**Page pictures without an image editor.** Concord makes the plain text page pictures a mod page needs (1920x1080, the Nexus header 1300x372, the GitHub social preview 1280x640) from a title and a few lines, with Windows' own fonts. No image editor needed.

![A plain text page picture made with concord release art](docs/images/release-art-example.png)

*Made with concord release art.*
Since 0.1.1 it also draws designed cards: a mark drawn by code with its nodes named (**--mark**, **--node**), or your own logo (**--logo**), beside the text.

![Concord's card: its mark with the tools around it](docs/images/release-art-designed.png)

*Concord's own card, made with concord release art --mark.*

## Built for big lists

Measured on our list when it had 4,222 mods (3,688 plugins), first run: extract about 4.5 minutes, records about 1.5, the plugin check 7 to 10 minutes, menus about 2. After that, an unchanged list is read again in under a minute and its plugin check takes under 20 seconds, crash triage takes 9 to 15, and lookups like which, pex and strings take seconds. Since 0.2.2 every command we measured on a list of this size stayed under 4 GB of memory (before, the worst took 12 GB); the first plugin check can use almost 6 GB for a short time, together with houseCARL. Every code step costs no AI. A full AI pass over a list this size, for mapping, rankings and settings, is estimated at 1.2 to 2.9 million tokens, and Concord shows the estimate before the expensive steps.

## Works with

**Needed**

- [Mod Organizer 2](https://www.nexusmods.com/skyrimspecialedition/mods/6194): Concord reads your MO2 instance and profile.

**Recommended, not required**

- [houseCARL](https://www.nexusmods.com/skyrimspecialedition/mods/181738) with its MCP server: plugin records, the plugin check, MCM menu decompiling. Crashes, SKSE plugins, saves, logs, which mod wins, updates and the Nexus facts run without it.

**For the AI side**

- [Claude Code](https://claude.com/claude-code) with Concord's plugin (7 skills), or any MCP client.

**Recommended**

- [MO2 Agent Control](https://www.nexusmods.com/skyrimspecialedition/mods/196723): the AI makes MO2 changes through MO2 itself; Concord wraps each one in its change window.
- [DevBench](https://www.nexusmods.com/skyrimspecialedition/mods/181326) and the [DevBench Companion](https://www.nexusmods.com/skyrimspecialedition/mods/203536) skills: the running game (console, Papyrus calls, live references, screenshots, benchmarks); Concord writes the test scenarios.
- [SkyLink AI](https://www.nexusmods.com/skyrimspecialedition/mods/175682): live script stacks and a live save check while the game runs.
- [Crash Logger SSE AE VR](https://www.nexusmods.com/skyrimspecialedition/mods/59818): the crash logs Concord explains ([Trainwreck](https://www.nexusmods.com/skyrimspecialedition/mods/106440) logs too).
- [ReSaver++](https://www.nexusmods.com/skyrimspecialedition/mods/196293): save reports and cleaned copies through Concord.

**Optional, each opens more**

- [SkyrimNet](https://www.nexusmods.com/skyrimspecialedition/mods/198346): Concord audits its layers and prompts, and builds bridges and a Chronicle for it.
- [MCM Memory](https://www.nexusmods.com/skyrimspecialedition/mods/189722) and [MCM Recorder](https://www.nexusmods.com/skyrimspecialedition/mods/61719): your live MCM values in, Concord's settings out.
- [MCM Bridge](https://github.com/Wuerfelhusten/MCM-Bridge) by Wuerfel, with Concord Companion (the optional file below): live MCM reading and setting. Its Nexus page is hidden at the moment (December 2026).
- [BlackBox](https://www.nexusmods.com/skyrimspecialedition/mods/201449), [The Watcher](https://www.nexusmods.com/skyrimspecialedition/mods/193387) and [Lean Crash Helper NG](https://www.nexusmods.com/skyrimspecialedition/mods/203613): freezes, stalls, slow loading screens and a plain explanation of each crash; Concord reads their reports, one row per event.
- [LOOT](https://loot.github.io/): its masterlist warnings, read without starting LOOT.
- The Papyrus compiler (Creation Kit): compiles the bridges and the Chronicle.
- [claude-skills](https://github.com/alirezarezvani/claude-skills) by alirezarezvani (MIT): we use its session-review skills (agent-run-forensics, memory-review, skill-retro) beside Concord to check what an AI session really did. Not bundled; credited here.
- [SkySteward](https://github.com/Piranha91/SkySteward) by Piranha91 (also the author of SynthEBD): Concord's patch finding (patches you already have, in disabled mods, other lists, downloads and skipped installer options), its patch search records, the WHAM adapter, patch age checks, patch tracking (adapted from HappyCRappy, by the same author), the Nexus page catalogue (`concord catalog`: pages kept on disk with their whole file lists, archive listings and change history, searched offline), installation history (Concord Capture and `concord installs`) and quote-checked author advice (`concord author`: an AI's reading of a mod page, every quote checked word for word against the saved page, order advice and clashes checked against your profile) are ported from SkySteward with permission; Piranha91 is co-author of those parts (GPL-3.0).
- [Mutagen Conflict Check](https://www.nexusmods.com/skyrimspecialedition/mods/204453) and [xEdit](https://github.com/TES5Edit/TES5Edit): Record clashes was inspired by Mutagen Conflict Check by ProxyTwisted. Conflict ideas and the ModGroups file format come from xEdit by ElminsterAU and the xEdit team. Not bundled, not needed, no code taken.
- [7-Zip](https://www.7-zip.org/): `concord patches pool` and `fomod` read your downloaded archives with it, and `patches review prepare` takes the earlier master out of its archive. Not bundled (`concord tools set 7z PATH` when it is not in its install folder).
- [WHAM nexus-api-tool](https://github.com/cecell/wham-nexus-api-tool) by Cecell (GPL-3.0): Concord's two Nexus lookups (`concord nexus find-file`, `concord nexus dependents`, the window's Ask Nexus) are ported from its `search-files` and `dependents` (the same keyless GraphQL queries, paging and pace), with credit to Cecell. WHAM's own program is not bundled and not needed; `concord patches wham --use-wham-exe` still runs it, if you installed it, to compare answers.
- [Remember Installation Choices](https://www.nexusmods.com/skyrimspecialedition/mods/140678) by miere: Concord Capture records the FOMOD choices it saves, and `concord installs import-ric` reads its saves. Optional; not bundled.

**concord setup** shows what you have and what each piece adds.

## Compatibility

**Nothing to sort, nothing to patch.** Concord itself is not a mod: it runs outside the game and takes no place in your load order. Checks only read. A fix that changes your list or a mod shows you the change first, asks you, and keeps a backup so you can undo it. The save you play is never changed (see Safety). The real limits:

- **Windows only** (10 or 11, x64). Release art and the Companion use Windows APIs.
- **Mod Organizer 2 only.** Concord reads MO2's instance, profiles and file overrides; Vortex and other mod managers are not supported.
- **Game versions:** Skyrim Special Edition and Anniversary Edition 1.5.97, 1.6.x and 1.7.x, each read by its own rules (its Address Library file, how its SKSE loads plugins, known-fix offsets per build). Built and tested on 1.7.104 with SKSE 2.3.1; the others are less tested. Skyrim VR (1.4.15, SKSEVR) is read since 0.2.5: made by Piranha91. Nobody has tried the final version on a real VR list yet. Light plugins need the mod Skyrim VR ESL Support there, as in the game. SkyrimCustom.ini is not read on VR, and Concord Companion is not for VR.
- **houseCARL** reads only the profile MO2 has selected: select yours before records and menus.
- **SkyrimNet:** the audits, bridges and the Chronicle only matter if you run SkyrimNet; everything else works without it.
- **Concord Companion** (optional): what it needs, and that it does not go together with MCM Unlocked, is under Concord Companion below. It has run on 1.7.104 only, and what is new in 0.2.2 has not run in the game yet.

## How it is tested

- Two months of development, since October 2026; the changelog lists every version.
- 2,887 automated tests on the 0.2.5 build (2,662 for Concord, 225 for the window), plus the window's page tests and end-to-end runs of the real window. Before the first release, harnesses drove the MCP server end to end: 60 tools and 52 calls with 0 problems, 261 grouped-tool checks with 0 problems, and every MCP form the skills use, called for real.
- Built against our real list of over 4,200 mods, not a sample. Its own crash logs, plugins and saves found the bugs that became our three fixes.
- The first release zip was installed fresh, as a new user would, and run end to end before upload.

## 2-minute quickstart

Needs: Windows 10/11 x64, MO2 with SKSE. houseCARL is recommended, not required (for
records, menus and `hccheck`; tested with 2.2.3). Claude Code, or any other AI app, is optional: without one, skip steps 3 and 4, and
drop the houseCARL zip (and ReSaver++, if you want save checks) on Concord's window (step 2b). No Windows settings.

1. Unzip `Concord-<version>.zip` and drag the `Concord` folder inside wherever you like, e.g. `C:\Tools\Concord`. It is not an MO2 mod.
   Do not start it from inside the zip: nothing happens then. Keep it outside your Mod Organizer 2 folder.
2. Check it runs: `C:\Tools\Concord\concord.exe help`
   For the next steps, open the Concord folder in File Explorer, type `cmd` in the address bar and press Enter. In that black
   window you can type the commands as they stand here. (In PowerShell write `.\concord` instead of `concord`.)
   - 2b. Without an AI app: download [houseCARL](https://www.nexusmods.com/skyrimspecialedition/mods/181738) and drop
     the zip on Concord's window (`ConcordDesktop.exe`). Concord puts it into its `tools` folder and starts it once to
     see that it answers. A folder you unpacked already can be dropped too. The same for
     [ReSaver++](https://www.nexusmods.com/skyrimspecialedition/mods/196293). Do not run houseCARL-Setup.exe. It is only for AI apps.
     Without the window: `concord tools install "houseCARL-2.2.3.zip"`. `concord tools` shows what was found.
3. AI users only: register the MCP server: `claude mcp add concord -- C:\Tools\Concord\concord.exe mcp`
4. AI users only: add the Claude Code plugin from `plugin\` (the code-only skills: `concord`, `concord-diagnose`, `concord-inspect`,
   `concord-update` and three mod-work skills; manifest `plugin\.claude-plugin\plugin.json`, name `concord`). The MCP
   server must be registered as `concord`. See Claude Code's own documentation for adding a local plugin.
5. Point it at the profile you play: `concord init --instance "<folder with ModOrganizer.ini>" --profile "<profile>"`
   It prints the workspace folder. Name that folder in the commands below that write: `--workspace "<folder>"` on each,
   or once per shell with `CONCORD_WORKSPACE`.
6. `concord setup` lists what is installed and what is missing (`init` runs it once too).
7. `concord extract`; then select the same profile in MO2 and run `concord records` and `concord hccheck` (houseCARL
   reads the profile MO2 has selected).
8. Optional, for live MCM menus: install the Concord Companion archive through MO2 where MCM Bridge hosts your MCMs.
   Only if you already have MCM Bridge: its Nexus page is hidden at the moment (December 2026).
   It is its own download, `ConcordCompanion-<version>.zip`, on every site: an asset of the GitHub release, the
   optional file "Concord Companion" on Nexus and Dwemer. (See the README.md inside that archive: SKSE, Address
   Library, MCM Bridge with FLICK or SKSE Menu Framework, MCM Helper; never with MCM Unlocked, never on a save made without MCM Bridge), load a save, then `concord live status`.
   Without MCM Bridge: `concord live status --own`, new and not tried in the game yet (same README, "Without MCM Bridge").

In Claude Code the same commands are MCP tools (`concord_workspace`, `concord_scan`, `concord_map`, ...), each with
`action=` as the command line writes it. Just ask.

## Requirements

- Windows 10 or 11, x64.
- .NET: nothing to install, Concord brings its own copy. When Concord starts houseCARL, it lends it the same .NET. (An AI app
  that starts houseCARL itself needs the .NET that houseCARL's own page names.)
- Mod Organizer 2 with Skyrim Special Edition / Anniversary Edition and SKSE (tested: MO2 2.5.2, game 1.7.104,
  SKSE 2.3.1).
- **houseCARL**, recommended, not required (tested with 2.2.3; `concord setup` warns on another release). Concord starts `housecarl-mcp.exe`
  itself and reads plugin records, decompiles MCM menus and builds plugins through it; no AI app sits in between.
  houseCARL reads only the profile MO2 has selected, so select your workspace's profile in MO2 before
  `concord records` and `concord menus`. Concord looks for `housecarl-mcp.exe` in this order: a path you set with
  `concord tools set housecarl <path>`; Concord's own `tools` folder (up to three folders down, so a zip unpacked into
  its own folder works); a `houseCARL` folder next to Concord's folder; Claude Code's config (user or project scope,
  `CLAUDE_CONFIG_DIR` too) or its skill / plugin install; Codex's `config.toml` (`[mcp_servers.housecarl]`, read only)
  or houseCARL's Codex install; last your list's mods folder (houseCARL installed through MO2 like a mod). `concord setup` and `concord tools` say where it was found. When Concord starts
  houseCARL it gives it the workspace's MO2 instance, so a houseCARL that was never set up by an AI app reads the
  right list; one that is set to another Mod Organizer is started with settings of Concord's own, so it reads this list
  too, and your setting stays as it is.
  - **Without Claude Code or any AI app:** download houseCARL from its
    [Nexus page](https://www.nexusmods.com/skyrimspecialedition/mods/181738) and drop the zip on
    Concord's window. That is all: no Windows settings. Do not run houseCARL-Setup.exe. It is only for AI apps.
    If you keep houseCARL somewhere else, drop its folder on the window, or tell Concord once: `concord tools set housecarl "D:\Games\houseCARL"` (the folder or `housecarl-mcp.exe`).
    Or let Concord get it: press "Install it for me" in the window, or type `concord tools get housecarl` (from its
    author's GitHub page; `--dry-run` shows what comes first).
    The same without the window: `concord tools install "houseCARL-2.2.3.zip"` (zip, 7z, rar or an unpacked folder; it
    checks that `housecarl-mcp.exe` is inside and that nothing lands outside `tools\houseCARL\`, then starts it once).
    Unzipping it yourself into `tools\houseCARL\` works too.
  - Fallback only (scripts, or comparing two houseCARL releases): the environment variable `CONCORD_HOUSECARL` (the
    full path of `housecarl-mcp.exe`) still works and, while set, wins over every place above.

  - **Needs houseCARL:** `records`, `menus`, `hccheck` and what is built on records (maps, `deliver build`, bridge
    and Chronicle builds). **Runs without it:** `init`, `setup`, `inventory`, `deps`, `extract`, `nexus`, `dlls`,
    `papyrus`, `crashes`, `loot`, `lightid`, `which`, `strings`, `session`, `saves`, `ledger`, `updates` and the other code-only
    checks. Without houseCARL the Nexus facts come from Concord's own keyless request to Nexus; only pages with very
    long file lists wait for houseCARL to be checked file by file. A part that needs houseCARL says so, with its page.
- The window (`ConcordDesktop.exe`), optional: also needs the **Microsoft Edge WebView2 Runtime** (it comes with
  Windows 11). Without it the window does not start, and says so with a link; your AI app and the command line work
  without it.
- Claude Code (or another MCP client), optional: only for the AI steps (the "yes" rows under First run) and the
  plugin's skills. Every other command runs from the command line alone.
- Optional (each enables more, `concord setup` lists them): SkyrimNet, the Papyrus compiler and sources, Creation Kit,
  MCM Memory, MCM Recorder, MCM Bridge + Concord Companion, DevBench, LOOT (its masterlist), Crash Logger, ffmpeg.
  Standalone tools among them (ReSaver++ for `concord saves`, ffmpeg, Papyrus Pitfalls) are found the same way as
  houseCARL: drop the download on Concord's window, unzip it into its own folder inside Concord's `tools` folder
  (`tools\ReSaver++\`, `tools\ffmpeg\`), or `concord tools set <name> <path>`. Mods you install through
  MO2 (DevBench, SkyLink, Concord Companion, the MCM tools) stay in MO2: Concord finds them through your profile.

## Installation

1. Unzip the release (`Concord-<version>.zip`, the one download) and drag the `Concord` folder inside wherever you like, e.g. `C:\Tools\Concord`.
   Do not start it from inside the zip: nothing happens then. Keep it outside your Mod Organizer 2 folder.
   It holds everything: `concord.exe` (the command line and the MCP server), `plugin\` (the Claude Code plugin and
   skills), `ConcordDesktop.exe` (the optional window, see `README-Desktop.txt`) and the button the window can add to Mod
   Organizer. The two programs are at the top, their own files are in `app`. The optional Concord Companion is a separate download
   (see Concord Companion below).
2. Check it runs: `C:\Tools\Concord\concord.exe help`, or start `ConcordDesktop.exe`: its setup adds Concord to Claude Code
   with one click (other AI apps get the lines to copy); steps 3 and 4 below are the same by hand.
3. AI users only: register the MCP server in Claude Code:
   `claude mcp add concord -- C:\Tools\Concord\concord.exe mcp`
4. AI users only: add the Claude Code plugin in `plugin\` (the code-only skills; no agents) - see Claude Code's
   plugin documentation for adding a local plugin, and `plugin\README.md` for what it needs (the MCP server must be
   named `concord`). After a new `concord.exe`, reconnect the server in Claude Code (`/mcp`).

Other MCP clients (stdio transport): command `C:\Tools\Concord\concord.exe`, argument `mcp`. A typical JSON entry:

    { "mcpServers": { "concord": { "command": "C:\\Tools\\Concord\\concord.exe", "args": ["mcp"] } } }

The server offers eleven grouped tools (`concord_workspace`, `concord_scan`, `concord_map`, ...); each takes `action=` the
way the command line writes the command, and `action=help topic=X` explains one.

To build from source instead: `dotnet build Concord.sln -c Release`, then `.\publish.ps1` (PowerShell) writes `dist\`;
`.\publish.ps1 -Package -Private` also writes a zip of your own (with the window and .NET inside) to `release\`; `dist\` runs on
the .NET 10 of your PC. Tests: `dotnet run --project tests\Concord.Tests`.

Updating: close the window and your AI app first (its MCP server runs `concord.exe`). In your old Concord folder, first
move any files of your own out of `plugin\` and `companion\`. Then delete both folders (`companion\` may not be there). Then
open the new zip's `Concord` folder and copy everything in it into your old folder, replacing the files; `concord.exe` must stay where it was, because your AI app starts it from there. If Windows says that
a file is in use, close the window and your AI app and press "Try again". Never press "Skip": old and new files would be mixed. The program
files are in `app` now: the old .dll and .json files at the top are not used any more, and you can delete them.
Your workspaces and the tools you unzipped into `tools\` stay. Update the Companion through MO2 to the same version. After the
update, run one check. Concord then reads every mod again, so this check takes longer. Concord tells you why in one line. You can
stop it, and Concord goes on later where it stopped. The page All settings stays empty until you press "Read them now" on that
page. The first plugin check after an update can take as long as the very first one. A navmesh patch from Concord 0.2.3 or older must be written
again, and so must something you built for SkyrimNet with an older Concord and did not install yet.

Uninstalling, three steps (also in `REMOVE.txt` in the zip). Want something back that Concord changed? Undo it first.

1. Close Mod Organizer and your AI app. In the window: Settings > Concord's data > **Remove Concord's data**. Or on the
   command line: `concord workspace remove-data` shows what goes and what stays, `--yes` does it. Do this while Concord
   still works: only Concord can take its own lines out of your AI apps again.
2. Delete the Concord folder you unzipped.
3. If you installed Concord Companion, remove it in MO2 like any mod.

Concord does not keep everything in its own folder. Its notes about a list are in your MO2 instance folder, under
`Concord\<profile>` (the index, the history, your decisions, the undo list), and its settings are in
`%LOCALAPPDATA%\Concord`. If you delete only the program, a new Concord finds those notes and goes on with them. Step 1
moves them to the Recycle Bin. It never touches your mods, profiles and saves, and it leaves what you had Concord
make (patch mods, a copy of a profile, cleaned save copies) and lists it. Since 0.2.3 Concord writes down which lists it opened
(`%LOCALAPPDATA%\Concord\lists.txt`), so step 1 also finds a second Mod Organizer. A list you last opened with an older version
may be missing: open it once first.

Already deleted the program? Close Mod Organizer and delete the two folders by hand: the folder `Concord` inside your MO2
instance folder (only that one, not the whole folder), and `%LOCALAPPDATA%\Concord`.

Starting again with one list: Settings > Concord's data > **Start fresh**, or `concord workspace fresh`. Concord forgets
what it knows about that list. Your settings and tool paths stay, and so do your own answers and decisions
(`--decisions` clears them too). The install history of Concord Capture stays as well, because all your profiles share it. While a change can still be undone, both keep the undo list, unless you untick it
(`--drop-undo`).

## First run

Every command takes `--workspace DIR`; without it Concord uses the `CONCORD_WORKSPACE` environment variable. With neither,
a command that only reads uses the workspace of the last `init` and says which, and a command that writes stops and shows
the line to run: it never writes into a workspace you did not name. For the MCP server, `init` or the first call with
`workspace=` names it. `concord help CMD` or `CMD --help` shows one command's usage.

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
| Delivery into a copy of your profile | `concord deliver build`, then `install --to "Concord <profile>"` | - |
| SkyrimNet, bridges, Chronicle, tests | `concord skyrimnet audit`, `concord bridge ...`, `concord chronicle ...`, `concord test ...` | yes |
| After mods change | `concord update status`, then redo only what it lists; `concord update accept` | some |

Before `records` has run, the code-only analyses already work: `dlls`, `papyrus`, `audio`, `crashes`, `loot`,
`nexus`, `sheet`, `hotkeys`, `report configs | gameini`, `skyrimnet layers | usage | world | prompts | audit`,
`which`, `strings`, `cosave`. `menus` works before `records` too, but it needs houseCARL.

Diagnosis after a play session (all code, read-only on logs and saves): `session` (one session's report against the
previous one), `hooks` (which SKSE DLL patches which Address Library id; two on one id), `saves` (long Papyrus
strings, stacks, StorageUtil growth), `ledger` (an append-only record of every change: `record`, `import` from change
notes and MO2's backups, `since`, `between`) and `bisect --good S --bad S` (the changes between two sessions, most
likely cause first, with halving steps).

In Claude Code the same commands are MCP tools (`concord_workspace`, `concord_scan`, `concord_map` ...); the `concord`
skill runs the pipeline in order.

## What it costs

Code steps cost nothing and take seconds (on a 593-mod test list every code command together runs in about 3
minutes). The first run of the long steps on our list when it had 4,222 mods (3,688 plugins): `extract` about 4.5 minutes, `records`
about 1.5, `hccheck` 7 to 10 (later runs reuse what did not change), `menus` about 2; `init` and `setup` about 10
seconds; the lookups (`which`, `pex`, `strings`, `status`) a few seconds or less, `crashes` 9 to 15 seconds. The AI steps, measured or estimated on that list: the naming pass about 0.6M tokens; rankings about
0.15-0.35M (code ranks cooperative and one-candidate jobs itself and proposes clear leaders); settings about 0.3-0.5M
(code decides first; Claude reads a compact queue and writes only the exceptions); questions and the SkyrimNet audit
a few hundred thousand; bridges and the Chronicle 0.1-1.1M, by how many story mods the list has (code drafts their
facts). A full first run is roughly 1.2-2.9M tokens and about 4.5-16 hours of Claude's work - 3-8.5 hours of waiting
with parallel workers, which cost 10-20k tokens each on top; Concord shows an estimate
before the expensive steps
(`concord map status --estimate`, `map draft`, `decide queue --all`).

## Safety

- Checks only read. A fix that changes your list or a mod shows you the change first, asks you, and keeps a backup so
  you can undo it.
- Checks and reports write only into Concord's workspace (`<instance>\Concord\<profile>` by default, so
  inside your MO2 instance folder). These commands
  write to MO2's folders or the game, and only when you say so:
  - your mod and plugin lists: `mo2 set`, `mo2 queue` (it installs archives you downloaded, through MO2's own installer).
  - around an AI session: `mo2 begin / end / rollback` (a lock file in the instance; rollback puts the played profile's
    three list files back as `begin` saved them).
  - a new mod folder of its own, your mods stay as they are: `hotkeys set`, `settings change`, `xfix write`, `darkface apply`, `itm apply`,
    `fixit links`, `plugin write`, `recipe apply`, `clashes fix`, `land look`.
    `patches refresh` writes the patches Concord made again, or takes them out; `patches undo` brings the old ones back.
  - a file that is already there, with a backup: `settings change` for the game's INI files and for SkyrimNet's own settings,
    `redo apply` sets your lost values again in the mod's own settings file, and
    `plugin write --in-place` rewrites your own patch plugin.
  - Mod Organizer's `plugins` folder: `connect mo2 --part button`, Concord's button and nothing else.
  - SkyrimNet's own setting files in MO2's Overwrite folder: `settings change` and `hotkeys set`. Only settings on a fixed
    list, never a file with a password or an API key. The game must be closed. If the file lies in a mod and not in Overwrite,
    Concord writes a copy into its own mod. An undo asks once more when something else wrote the file since.
  - Concord's own parts and settings: `deliver install`, `bridge install`, `chronicle install`, `chronicle compact put`
    and `live apply --write` (`live status / dump` only talk to the running game through the Companion), and `perf on`
    (process priority while the game runs). The installs and rollback refuse while MO2 or the game runs, and back up first.
- When you want Concord's settings applied, `deliver install --to
  NAME` puts them into a **copy of your profile** that it makes for you (mod and plugin lists and INIs copied, no saves;
  it then uses its own INIs) and marks as Concord's, so the profile you play stays exactly as it was until you switch.
  A profile Concord did not make is refused, and files in MO2's overwrite folder - which every profile shares - are
  reported when they beat a delivered file, never moved.
- Saves are only read (`concord cosave`, `concord saves`, `concord saves list`); `concord saves clean SAVE` writes a cleaned
  COPY into the workspace's staging folder on the user's yes - the save in the game's folder is never opened for writing.
- Where Concord shows settings or lines of a file, it puts `<secret>` in place of an API key, a token or a password. It
  goes by the name of the setting and the shape of the value, so **it can miss one**: a password in a setting
  with an ordinary name looks like any other word. Concord does not change such a setting, also not on purpose: use the mod's own
  menu, or the file by hand. It never writes `<secret>` into a file.
- Some files are full copies, with everything that is in them: backups, the changed files it prepares in `staging` or puts
  into its own mod, and the game logs it keeps. Concord reads the files in your mod folders, so keep no copies of files
  with keys there. Look for keys before you post or share anything Concord wrote.
- Concord 0.2.4 and older hid fewer of them. Files they wrote can still hold a password or a key. They are in the folder
  Concord inside your MO2 instance folder. Concord does not change or delete the reports and the history it wrote before; you
  can delete old reports. When Concord shows an old entry again, it hides the passwords it knows. The file itself still has them.
  Did you share a file with a password or a key in it? Then change that password, or make a new key.
- Data from another profile is flagged: plugin records, the SKSE and Papyrus logs and crash logs say which MO2 profile
  they came from when MO2's logs tell; a game session or crash of another MO2 instance is told by its SKSE plugin list
  (mostly DLLs this list does not have).
- Hand-edited lists are read the way MO2 reads them (lines trimmed, a mod listed twice counted once, a file not in
  UTF-8 read as Latin-1), each with a warning.

## Privacy

- Concord's checks run on this PC. Besides one question to GitHub (below) it sends only the Nexus lookups, keyless: your mods' Nexus
  numbers (for a mod with a very long file list, also the numbers of the files you installed), the numbers of saved
  pages and their files, the file name or mod number you ask about, and a tool download's MD5 (Compare with Nexus, when
  you install a tool). Find patches (`patches find`) also sends the names of the mods you picked: the name on Nexus, or the name in
  Mod Organizer for a mod without a Nexus number. The lookups Concord sends itself carry its name and version. Downloads happen only when you ask for them:
  "Install it for me" (`concord tools get housecarl`) and "Update" (`tools update`) get the program from its author's GitHub page. At most
  once a day Concord asks GitHub for the newest version of houseCARL and WHAM (`tools newer`), only when Internet is Allow or you say yes.
  No user name, path or profile is sent. By default the window asks first (Settings > Internet), and
  `patches find` asks on the command line too. On the command
  line and through an AI app they run with `extract`, `nexus`, `updates plan`, `upstream check`,
  `patches search` and `catalog add / refresh` unless Internet is Never in the window, or you pass `--offline` or set
  `CONCORD_OFFLINE=1`. They go through houseCARL's keyless lookups (or, without
  houseCARL, Concord's own keyless request to the same Nexus GraphQL address);
  the AI steps go through the MCP client you choose, which sees the tool answers you ask for.
- The window (Concord Desktop) is drawn by Microsoft Edge WebView2, a part of Windows. Concord turns off its SmartScreen
  checks and its crash uploads. WebView2 can still send Microsoft diagnostic data: some is always sent, the rest follows
  Windows Settings > Privacy & security > Diagnostics & feedback. Microsoft also keeps WebView2 up to date by itself.
- Workspaces hold paths, mod names, your settings and the texts of your menus. Check what you share before you post a workspace file or a
  report.

## Concord Companion (optional, a separate download)

Where to get it: `ConcordCompanion-<version>.zip` is its own download on every site. Since 0.2.4 it is not in Concord's zip any more:
an asset of the GitHub release, and the optional file "Concord Companion" on the Files tab on Nexus and Dwemer.

`ConcordCompanion-<version>.zip` is an SKSE plugin, installed through MO2 like a mod, that lets Concord read and set
MCM options in the running game through MCM Bridge. It needs SKSE, Address Library, MCM Bridge (1.1.0 or 1.2.0) as the
MCM host with FLICK or SKSE Menu Framework and MCM Helper, and Concord of the same version. It is not made for Skyrim VR.
Not together with MCM Unlocked. MCM Bridge replaces SkyUI's menu scripts, so use the Companion where MCM Bridge already hosts your MCMs and
never load a save made without MCM Bridge. MCM Bridge's Nexus page is hidden at the moment (December 2026).

**New in 0.2.2: it can work without MCM Bridge** (`concord live ... --own`), through SkyUI's own menu script. It is off unless
you ask for it. This and everything else that is new in it (undo files, stop, compare, changing a key while the game runs)
has only been tested outside the game: use a test profile, or wait. If you do not need it, leave it out.
 Details: the README.md inside the Companion archive.

## Known limitations

- Tested on two modlists (about 600 and 4,200 mods) on one machine. Game versions, Windows, MO2 and houseCARL: see
  Compatibility.
- Not tried yet: see the lists "Not tried yet" at the top.
- Plugin records, MCM menu decompiling and `hccheck` need houseCARL (see Compatibility).
- Delivery (`deliver install`), the generated bridges and the Chronicle have been built and checked offline but not yet
  played in a game by anyone but the author.
- Companion: a full dump of every MCM menu on a large list takes several minutes or more; a write MCM Bridge answers
  "busy" is retried for up to 10 seconds and then reported as not done. Menus MCM Bridge does not host (SKSE Menu
  Framework, PrismaUI, ImGui) are out of its reach; Concord reads those offline. No help texts from the live menus.
- Find patches can list files that have nothing to do with your mods. It says how sure it is: read the page before you use one.
- What changed this place knows when a mod was turned on or moved only since Concord first looked at your list, or since Mod
  Organizer's oldest backup of it.
- Record clashes reads plugins only. Changes that SkyPatcher or SPID make while the game runs are not seen. "Put mine
  back" writes people and where they stand, placed objects, items (weapons, armor, ammo, books, potions, ingredients,
  scrolls, keys, soul gems and the like), outfits and leveled lists. Other kinds (cells, land, spells, perks, recipes,
  races and more) are only shown. Scripts and face tints cannot be put back, and neither can navmeshes and quests.
  Concord says why next to each one.
- Long answers are cut to about 1,500 characters over MCP and name the file that holds all of it (`detail=full` shows
  more).

## More

- `CHANGELOG.md` - what changed.
- `THIRD-PARTY-NOTICES.md` - the licenses of the libraries the release ships (LZ4, xxHash, Tomlyn, YamlDotNet,
  SharpCompress, the Microsoft Edge WebView2 SDK, and
  the Companion's CommonLibSSE NG, MCM Bridge header, spdlog, fmt, nlohmann-json, DirectXTK, DirectXMath, rapidcsv,
  Xbyak).
- The README.md inside the Concord Companion archive - the SKSE plugin for live MCM reading and setting.
