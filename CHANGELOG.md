# Changelog

## 0.2.5 - January 2027

This version brings repairs. The most important one is about passwords that mods keep in their settings. Please read that part if you shared a file that Concord wrote, or if you use Concord with an AI app.

### Passwords and keys

**Is this about you?** Yes, if you shared a file that Concord 0.2.4 or older wrote, or if you used it with an AI app. If not, you only need the update.

- **What was wrong.** Some mods keep a password or a key in their settings. (A key is a long code for an online service, for example for voices.) Concord 0.2.4 and older hid only some of them. The others could be in its reports, its history, the file from "Save my settings as a file" and its answers to an AI app. Concord itself does not send your settings anywhere.
- **Did you share such a file?** Look through it. Is a password or a key in it? Then change that password, or make a new key. Deleting the file is not enough.
- **Did you use Concord with an AI app?** The app may have read a password or a key too. If you want to be sure, change it.
- **What is better now.** Concord hides many more of them: in the window, on the command line, in reports and in answers to your AI app. It also knows words for a password in other languages, and the form of many keys. You see `<secret>` or the word "Hidden" in their place. Most hotkeys stay visible. Sometimes Concord hides a hotkey or another normal setting by mistake. Then change it in the mod's own menu. If you compare your settings with somebody else's file, Concord leaves their passwords out too. It can still miss one: a password in a setting with an ordinary name looks like any other word. So look through a file before you share it.
- **After the update, run one check.** Concord then reads every mod again, so this check takes longer. Concord tells you why in one line. You can stop it, and Concord goes on later where it stopped. The page All settings stays empty until you press "Read them now" on that page.
- **Your old files stay as they are.** They are in the folder Concord inside your MO2 instance folder. When Concord shows an old entry from there, for example on the page History, it hides the passwords it knows. The file itself still has them. Your own notes stay as you typed them. "Start fresh" in Settings moves the old reports of the open profile into the Recycle Bin. Concord's copies of your game logs and its list of past checks go with them. You see first what goes and what stays. Do you have more than one profile? Do it for each one. Backups, the history for Undo and your own answers can stay, so look there too.
- **Concord does not change a hidden setting.** Change it in the mod's own menu or in its file. If an AI app tries it, Concord refuses before it asks you. In rare cases 0.2.4 and older wrote `<secret>` into a mod's settings file in place of the password. Does a mod no longer accept your password? Open its settings file. If you find `<secret>` there, type your password in its place. Did you change a password with Concord 0.2.4? You can still undo that, but not in SkyrimNet's own files: use SkyrimNet's dashboard there.
- **Full copies hold everything.** Backups, kept game logs and settings files in Concord's own mods are exact copies. Do not share them without a look.
- **For SkyrimNet users.** Concord does not open SkyrimNet's files with keys any more. In 0.2.4 and older, a report made on the command line or for an AI app could hold such a key. Did you share one of these reports? Then make a new key. If you only use the window, this is not about you.

### What was repaired

- **Concord tells you what it could not check.** Some answers said "ready", "fine", "up to date" or "0" although Concord had not looked or could not read a file. Where we found that, it now says so.
- **Saves, Updates, Plugin check and the health check** say "fine" only about things Concord has read. Before, a newer save that Concord could not read was passed over.
- **SKSE plugins.** When Concord cannot find your game version, it no longer says that all SKSE plugins fit.
- **Crash fixes.** When Concord finds no folder for crash logs, it no longer says that a crash fix has worked.
- **"Patches you already have", found and repaired by Piranha91.** With only one Mod Organizer list on the PC the answer was "0", as if other lists had been searched. Now Concord says that it searched no other list, and how to name one.
- **IDs and plugin slots with Creations.** The game loads its own Creations right after its five master files. Concord did not always count them there, so the IDs for the console and the number of used slots could be too low. Now it counts them.
- **SKSE in a mod's Root folder (Root Builder), by Piranha91.** Concord finds it now. Before, it did not know the SKSE version of such a list.
- **Skyrim Special Edition and Skyrim VR on one PC, by Piranha91.** Concord reads the logs of the game your list is for, not simply the newest ones.
- **Settings of SKSE plugins.** On a long list, many of them were missing on the page All settings. Now Concord reads them all.
- **The switch for the Creations platform (`bEnablePlatform`)** is on the page All settings now, and you can change it there. Before, Concord left it out together with the account numbers beside it.
- **Updates.** Concord does not call an update safe any more when its author writes that the file is for another version of the game, or that you need a new game. On the page Updates it then no longer says "No risk found", and you see what the author wrote. Concord can miss such a note, so read the page before you install an update. Concord keeps what Nexus said for up to a day, so right after the update an old answer can still be there.
- **A file the author replaced.** Sometimes an author puts a changed file with the same name and the same number in the place of the old one. Before, Concord said "Nothing to do". Now the page Updates lists this mod under "Check by hand", with the date and the reason. It can still miss one. Concord can't see what changed in the file, so look at the mod page.
- **Stop.** It now also works while houseCARL keeps answering, and while Concord waits for Mod Organizer. Before, you had to wait until that was over.
- **Closing the window** the moment a check starts no longer makes the next start run the same step twice.
- **Undo.** When you undo a setting or a hotkey, Concord checks its saved copy first. It does not put a damaged copy back. It sets only the old value again, if it knows it.
- **Textures.** The report now names damaged texture files. Before, Concord counted them with a wrong size.
- **No Mod Organizer found?** The setup now says in its first sentence that Concord works with Mod Organizer 2 only.

### For the command line and AI apps

- **`launch-check`** said READY while a master (a plugin that another plugin needs) was missing or SKSE did not fit. Now it says so, and it says NOT SURE when it could not look.
- **`which`, `assets`, `papyrus lint` and `updates plan`** say when a mod name does not exist or a mod is switched off. Before, the answer was "0".
- **`saves --compare`** says which save is missing or cannot be read.
- **`init`** works again on the list you used last. Before, Concord refused it.
- **An AI app** can no longer choose any folder on your PC for the saved Nexus pages and the crash history. They stay in Concord's own folders.
- **A setting changed through an AI app.** Concord's question now shows the old value, the new value and the file, and it warns you when a hotkey is in use already.
- **A repair through an AI app** is refused before Concord asks you when the app uses a word Concord does not know. Before, some repairs left that word out, so after your yes Concord could write something else than the AI app had asked for.
- **`logs keep`** names the logs it copies in which it sees a password or a key. It does not name logs that another check has kept already.
- **Concord's own error report** leaves out the value you typed for a setting.
- **Concord Capture (only in the source on GitHub), repaired by Piranha91.** When Mod Organizer closed, it could leave an error in Mod Organizer's log.

### What is new

- **My Concord patches checks three more kinds.** This page shows which patches Concord made for you no longer fit. It now also checks dark face files Concord copied, recipe lines for SPID, KID and SkyPatcher, and patches for a plugin update. When a mod update makes one of them out of date, Refresh writes it again. When it is not needed any more, Refresh takes it out. It does all of them or none, and one Undo brings everything back. A file you edited stays as it is. Where Concord cannot know, it says "not checked" and changes nothing. That can be so for patches made before 0.2.5.
- **An AI app can refresh and undo these patches too.** Concord asks you first, each time. Before a refresh it names the patches.
- **Skyrim VR lists, made by Piranha91. Thank you!** Concord knows a Skyrim VR list when it sees one. It finds SKSEVR and reads the VR Address Library, SkyrimVR.ini and the logs in the folder "Skyrim VR" in My Games. "Skyrim won't start" runs its eight checks on a VR list too. Concord knows the VR versions of some common mods, such as SkyUI VR, and counts them as there when another mod asks for the normal one. It warns you before an SKSE plugin update that does not mention VR. Light plugins need the mod Skyrim VR ESL Support there. Without it, Concord counts each of them as a full plugin and says so. Concord does not read SkyrimCustom.ini on VR, and says so when you have one. Concord Companion, which changes mod settings in the running game, is not made for VR.
- **For SkyrimNet users:** you can now change SkyrimNet's hotkeys on the page All settings too. Before, that page sent you to the page Hotkeys. If something else changed the file after you did, Undo tells you and asks once more.

### Not tried yet

- Skyrim VR: Piranha91 tried their version on a real VR list, reading only. We changed a few things since then and have no VR list, so nobody has tried the final version on one yet. A VR game that really does not start was not tried.
- The new kinds in My Concord patches: tried on made-up lists only. Nobody has looked at a refreshed face in the game yet.
- Passwords: tried with made-up settings files only. We opened no real key files for it.
- Concord Capture: tried with a small test program, not with a real Mod Organizer.
- Still open from 0.2.4 and older: the points under "Not tried yet" of 0.2.4 in the changelog.

## 0.2.4 - December 2026

### What is new

- **What do you see in the game?** Pick what is wrong from 29 things on the page Fix it, or type it in your own words: purple things, red marks, dark faces, invisible armour, no sound, a mod menu that is missing, a loading screen that never ends and more. Concord looks for the cause in your files. It says "Found" only when a file itself shows the fault. Everything else is called "Possible" and comes with a step to try. It also names what no file can show. A look can take a few minutes on a big list and stops after 5.
- **Lost script settings.** Two mods change the same quest, line or object, and the later one leaves a script setting empty that the earlier one had filled. The quest can then stop, or a reward never comes, and often no log says why. Concord finds these places, names both mods and says what you can do. When it cannot know whether the author meant it, it says so.
- **Four smaller checks beside it.** Patches older than the mod they copy from. Two mods that use one script name for different scripts. Plugins that need a newer game version than they say. Settings the game refused in your last session, read from its own script log (Papyrus log).
- **Put lost land back.** Two mods change the ground at the same place, and the one that loads last brings an old copy: the hill, the path or the grass of the other mod is gone. Concord finds these places and can put the lost ground back with one small patch. The patch is a mod of its own. It stays off until you turn it on, and you can undo it. When Concord is not sure, it asks you, or it leaves the place alone and says so. Nobody has walked over these places in the game yet, so look at two or three yourself.
- **My Concord patches.** A patch holds a copy of what a mod said on the day it was made. After an update of that mod it can bring old values back. This page shows which of the patches Concord made for you no longer fit. One button writes those again, all of them or none, and one Undo takes that back. A patch you edited yourself is left alone. The page covers the xEdit fixes, "Put mine back", link repairs and cleaned plugins. It does not check your lost land patch, dark face, recipe, plugin update, setting and hotkey mods yet.
- **Update helper programs with one press.** When a newer houseCARL or WHAM is out, one line says so, and "Update" gets it. The new one is started once beside yours before it takes over. If it does not start, yours stays. "Go back to the version before" puts the old one back. This is only for programs Concord installed; a copy you put somewhere yourself is never changed. If an older Concord installed yours, drop the new zip on the window once. After that, the button works. An update may be newer than the version Concord was tested with.
- **Close the window during a check.** The next start goes on with what was missing. If your list changed or the check is older than 12 hours, it starts from the first step again.

### What is better

- **Faster from the second time on.** Commands that look at all your mod files remember the list and ask Windows what changed since. The first one after a restart of the PC still looks through every folder. This works on normal drives inside the PC (NTFS), not on USB drives and not when Concord is started from Mod Organizer.
- **More crashes with a known fix.** 79 signatures from 26 fix mods (before: 67 from 20). New are SSE Engine Fixes, Shadow Scene Node Crash Fix, Fix - crash on thunder, Block Condition Freeze CTD Fix, Precision Trail Crash Fix and Quest Journal Overhaul - Crash Fix. Keyboard Buffer Crash fix is now also named on Skyrim 1.6.1179 and 1.7.104. Most crashes still have no ready fix.
- **After a crash, the next step first.** One sentence at the top of the page Crashes says what to do now: install the fix, look at the mod the log names, or get a crash logger. When Concord knows no fix, it says so. Without a crash log, the page leads you to "Skyrim won't start" and Fix it.
- **What your crashes have in common.** When the same SKSE plugin stands near several of your crashes, the page Crashes names its mod (up to three), in how many crash logs it stands, and what to try first. This is a lead, no proof: some mods stand in many logs only because they work all the time.
- **Crash logs without a name for the error are read.** Before, Concord counted such a log as one it could not read. Now it shows where the game crashed.
- **Old crashes stand apart.** Crashes from another game version have a group of their own, below the others.
- **Fewer false alarms about broken links.** A link that another plugin already repairs is not counted any more, and the same missing thing counts once. The Plugin check page says how many it left out, and why.
- **Fewer false file conflicts.** A mod over its own archive, and files a tool made from your mods, are no longer counted. Files Concord did not compare are called "not compared", not "different".
- **Fewer false alarms elsewhere.** This is about keys that are only held together with another key, LOOT's note about two plugins when only one of them is ticked, DLLs that another DLL loads by itself, and dialogue nobody can reach.
- **A calmer page for hotkeys.** First come the keys that surely do two things, one line for each mod, with the button to change the key. Then the free keys. The keys Concord is not sure about and the long list are folded.
- **Home says what houseCARL found.** houseCARL has no window of its own, so it was hard to see that it did anything. Home and the end of the full check now say at how many mod plugins it looked and what it found, or that it has not looked yet.
- **Dark faces.** The repair never puts back hair that a hair mod chose.
- **A slow houseCARL.** Concord says so now, and a button gives it more time. If it stays silent, Concord says after a minute that it still waits.
- **houseCARL is found in more places.** Also when you installed it through Mod Organizer like a mod. The first check and Home notice at once when it was installed.
- **An install does not give up at once.** When a virus scanner holds a file for a moment, Concord waits a few seconds and goes on.
- **Closed the window and opened it again at once?** Now and then it came up empty with a message about WebView2. Concord now tries again for about ten seconds.
- **Portable Mod Organizer.** Concord inside its folder finds that Mod Organizer by itself.
- **Take a mod out.** It shows quests and items by the name you know from the game.
- **What changed this place.** It also names a mod that deletes the ground, finds places with accents (Cafe finds Café), and says when a mod could not be read.
- **Start fresh keeps the dates of your mods.** "Since when?" still knows them.
- **Unread folders are named.** When Windows does not let Concord read a folder of a mod, Concord says so. Before, those files were missing without a word.
- **Nexus did not answer at all?** Home says so, and the next check asks again.
- **A new Concord over the old one.** Your AI apps are told where it is, and Concord says so when houseCARL was in the old folder and is gone with it. What you added to the entry in Claude Code by hand is kept.
- **Shorter answers for your AI app.** The result stands in the first lines. "Skyrim won't start" and "Take a mod out" can be asked by an AI app too.
- **Concord Companion.** It is a download of its own on every site. It is no longer inside Concord's zip. Most people do not need it.
- **For SkyrimNet users: nothing is installed from old knowledge.** deliver install, bridge install and chronicle install stop when a file they were built from has changed. Something you built with an older Concord must be built once more before you can install it.

### What was repaired

- The navmesh patch of Concord 0.2.3 or older could list some outdoor ground in the wrong place, so people might not find their way there. Such a patch was only possible on the command line, with concord navmesh nvpp patch. If you have one, turn it off in Mod Organizer. Then run your command again with 0.2.4, but give the patch a new file name in a new mod folder, and leave the old patch out of the plugin list. Turn the new one on and let it load last. If you never typed that command, you have nothing to do.
- SKSE plugins on Skyrim 1.5.97 and VR: Concord used the rules of newer game versions there. It could say "Will not load" about a plugin that works, or "fits" about one it had not really checked. Now it uses the rules of your game version. (Skyrim VR itself is still not tested.)
- The old answers about SKSE plugins on 1.5.97 and VR are not shown any more after the update. Concord asks you to press Check again.
- SKSE plugins on every game version: when SKSE's own log says that a plugin was loaded, Concord believes it. Before, it could say "Will not load" about one that works. What Concord cannot know is called "Not sure".
- One plugin that houseCARL could not read stopped the check of the whole list. Now Concord leaves that plugin out, checks all the others, and names the plugin with houseCARL's reason. It never says "nothing found" about a plugin it did not check.
- When houseCARL stops with an error, Technical detail now shows all of its words, not only the first line.
- Cleaning a plugin with xEdit: each time xEdit opened with "A message from the developer", and the cleaning waited for your click. It does not wait any more.
- .NET Script Framework (Skyrim 1.5.97) and a crash logger in Mod Organizer's Overwrite folder now count as a crash logger.
- The number of missing masters on Home did not always fit the names behind it.
- Home and Updates could show different numbers of updates.
- A full disk in the middle of a change: Concord now says whether your lists were changed and how to go on.
- After Concord was closed in the first moment of a change, the next change was refused.
- After Concord had to open a stuck page again, the page did not show the result of the check until you left it.
- A check that ended while a question was open on the screen: the page now shows the result when you close the question.
- The Concord button in Mod Organizer could be called old when it was not.
- A list could be missing in Remove Concord's data when two commands ran at once on a busy PC.
- The window read too many things at the same time on slow disks.
- Set up Concord: "Skip" is remembered now, for each list on its own, and "Bring it back" undoes it.
- Updates: "Copy the download list" is now called "Copy the list of updates", because it copies text and downloads nothing.
- Settings: "Ask me each time" now says what it does not cover. On the command line and through your AI app a check still asks Nexus without this question. "Never" stops that too.
- When you deleted one of Concord's help texts for Codex, it came back. Now it stays deleted.
- A setting you changed in the file yourself could be written back to its old value by the settings set command.
- Repairing links leaves a link alone when what it points to is back.
- Two commands at once: a command with an option before its second word did not wait for another Concord that was writing.
- Concord Capture (only in the source on GitHub) wrote an error into Mod Organizer's log each minute after Mod Organizer restarted itself.

### Not tried yet

- Put lost land back: Concord compared the ground by its numbers. Nobody has walked over the places in the game yet.
- The steps that "What do you see in the game?" suggests: we have not tried them in the game.
- The quests behind lost script settings: Concord reads this from the files, we did not play them.
- My Concord patches: tried with the real houseCARL and the real xEdit, but only on a small made-up list.
- The update button: tried with the real houseCARL on an earlier build (from 2.2.2 to 2.2.3 and back), not again on the final one. It was never tried with the real WHAM.
- Skyrim 1.5.97: the new rules for SKSE plugins were checked with made-up files, not in a real 1.5.97 game.
- Still open from 0.2.2 and 0.2.3: nobody has pressed the button in a running Mod Organizer, changed settings were not looked at in the running game, the page "Skyrim won't start" was not tried on a real list that does not open, nobody has played on after Take a mod out, and the new parts of Concord Companion have not run in the game.

## 0.2.3 - December 2026

**In short.** Four new pages: one that finds out why Skyrim won't start, Take a mod out, What changed this place, and Find
patches. The window helps itself when its page stops answering, and adding a helper program is clearer.

New:

- **Find out why Skyrim won't start** (the page "Skyrim won't start"). It checks eight things in a few seconds and shows what to fix first: what it is, which mod it is in when Concord can tell, and what to do. If it finds nothing, it says that it does not know the cause and names the logs to look at.
- **Turn off what stops the game, in one step.** A plugin needs a file you don't have? On that page one button turns the plugin off, together with every plugin that needs it. You see the list first. Undo brings them back, until you open Mod Organizer again.
- **Take a mod out.** Look before you turn a mod off. Pick the mod and a save, and Concord shows which of your other mods use it and what it leaves behind in that save: scripts, quests, items. It also says what it could not check. Looking changes nothing.
- **What changed this place.** Type a place, for example Riverwood. You see which mods change the ground, the objects, the paths for NPCs and the light and weather there, which one the game uses and what is lost. It can also take the place from your newest crash log, when the log names one.
- **Since when?** The same page says when each of these mods was installed, updated, turned on or moved, newest first. You can show only what came since yesterday, since you last played or since a date. Where Concord does not know the date, it says so. It knows more the longer you use it.
- **Find patches.** Pick two to five of your mods. Concord looks for files that make them work together: first on your PC, where one may lie turned off, then on Nexus. Each file says why it is listed and how sure that is. Concord downloads nothing here: you get the file on its own page.
- **No houseCARL needed** for these four pages, and no AI.

Better:

- **Fix it understands your own words.** Type "won't attack" or "npcs dont attack" in the search, and it finds the check "NPCs don't attack".
- **A file you already have is turned on, not installed again.** A plugin needs a file that is only switched off? Concord now says so in more places, also when the file lies in the game folder or in Overwrite. Every missing file gets its own step.
- **Adding a helper program is clearer.** Drop its zip on the window, and Concord says at once that it is looking into it. You see how far the unpacking is, and you can stop it.
- **A mod dropped by mistake is called a mod.** Before, Concord could call a big one dangerous. Now it says that it belongs in Mod Organizer.
- **"Does not start" instead of "Not installed"**, when a helper program such as houseCARL is on your PC but does not run.
- **Get houseCARL** on Home opens its row in Settings now. There Concord can install it for you, or you take the zip. Before, the button only opened the Nexus page.
- **The window helps itself.** If its page stops answering, Concord wakes it after about 15 seconds. If that does not help, it opens the page again at the same place. A running check goes on. What you typed and did not save is gone then.
- **Fewer false alarms about dark faces.** When the face files you have already fit the character, Concord says to look at the character in the game first. Before, it told you to patch the face.
- **The plugin check starts from nothing less often.** After a check that was refused, for example because another profile was open in Mod Organizer, Concord checked every plugin again. Now it goes on with what it knows. The first plugin check after this update can still take as long as the very first one.
- **Crashes name the file.** When a crash happened in a program file (DLL) that none of your mods has, the page names that file.
- **Remove Concord's data finds more:** also the lists of a second Mod Organizer, and the settings folder Concord made for houseCARL. It names what stays, such as an AI app's entry that starts another Concord folder. A list you last opened with 0.2.2 or older may be missing: open it once first.
- **Start fresh works with longer folder names.** If one is too long, Concord says so before you click.
- **All settings** says that reading the menus takes about 3 minutes the first time on a big list. The help texts of your mods have real line breaks. Coming back to the page is quicker, because the big file is read again only when it changed.
- **Notices on small screens** can be read again. On a laptop with 1366x768 and large text they had one or two words per line.
- **Check again** says that it looks at your tools first when that takes a moment.
- **Papyrus Pitfalls** (it checks scripts, for mod authors) has its Nexus page now: the row in Your tools links to it, and you can drop its zip on the window.
- **Nexus sees who asks.** The lookups Concord sends itself now carry its name and version, as Nexus asks of programs. Still no account and no key.

Repaired:

- Wrong advice for one crash (SkyrimSE.exe+9DCF89). Concord told you to turn off Dynamic Candles NG or Dynamic Footprints. You don't have to. Now it says when we saw this crash: only after entering the game from the main menu with the console command coc, never with a loaded save.
- A plugin with Turkish, Cyrillic, Polish or Japanese letters in its name could be called missing although you have it. Concord now reads these names the way your Windows does. Tested with made-up lists.
- Turning off a mod with many plugins (10 or more, on a very big list 100 or more) was taken back as if it were a mistake. Now Concord does what you saw and confirmed. The new button "Turn off the plugins that need it" works with that many too.
- Without houseCARL, Fix it could say "nothing to do" although the game could not start. Now it names the missing file first.
- When you turned a mod on, its new plugins went to the end of the load order, even behind a plugin that needs them. Now they go in front of it.
- When an AI app turns a mod off for you, the question now says so if the game would not start without that mod.
- Get ready: after you dropped a houseCARL folder, the two buttons to choose from were hidden behind the row with Next.
- When you opened another list while a check was running, the rest of that check could read the wrong list. Now Concord asks you to wait, or to stop the check first.
- "Another Concord command is running" could stop Start fresh and Remove Concord's data right after you opened Settings. Concord now waits up to 10 seconds for a command that is about to end. If one goes on, it says which one.
- After you changed the list, Home and Saves could show an answer of the list before.
- With Internet set to Never, a question to Nexus that was being repeated could still go out up to three more times. Now it stops.
- The list of finished checks could lose its older entries when another program had the file open for a moment.
- A big folder dropped on the window, or a big file being read, could make the window stand still for a while.
- "Pick the .exe": when the file is not the right program, the reason now stands in the row of that program.
- Two Concord programs that saved the place of a helper program at the same moment could lose one of the two.
- Remove Concord's data says "in the Recycle Bin" only when something really went there.
- The dark face part of Maintenance sent its answer to the window in single lines, 256,645 of them on our list. Now it comes in one piece.
- When the PC was busy, the same progress line could come 60 times at once. Now it comes once.

For people who use Concord Capture:

- **Three fixes for Concord Capture, all by A Piranha (Piranha91). Thank you!** Capture stays on when you restart Mod Organizer. Files that Wabbajack downloaded are known as Nexus files. Installations you cancelled are left out of its window.
- If you use Capture already, click **Enable capture** once more after updating it. Capture is not in the download: it is only in the source on GitHub, in the folder companion-mo2.

Not tried yet:

- The page "Skyrim won't start" on a real list that does not open. We tested it with faults we put into made-up lists; on a copy of our own list, which does start, it found nothing wrong.
- Taking a mod out this way and playing on. The page "Take a mod out" was tried on eight mods of a copy of our list.
- Going to the places in the game. The page "What changed this place" named the same winners as houseCARL at ten places.
- The page "Find patches" with more than a few real pairs of mods. Some finds may have nothing to do with your mods. Read the page before you use a file.
- Dark faces: nobody has looked in the game yet at the four characters on our list for which the advice changed.
- Still open from 0.2.2: nobody has pressed the button in a running Mod Organizer, changed settings were not looked at in the running game, and the new parts of Concord Companion have not run in the game.

## 0.2.2 - December 2026

**In short.** Concord now opens from Mod Organizer, shows all your mod settings on one page and can change many of them. The
second check of a list is shorter, and big lists need far less memory. The long version is below.

What is new:

- **A Concord button in Mod Organizer.** Tools > Concord opens the window for the list you have open there. You add it with one click in Concord, and Remove takes it out again.
- **houseCARL without an AI, and nothing else to install.** houseCARL is the separate program that checks your plugins. Press "Install it for me", or drop its zip anywhere on the Concord window. It runs on the .NET that Concord brings.
- **The check goes on without houseCARL.** A full check leaves out only what needs it. If you don't want houseCARL, say so once and Concord stops asking.
- **All settings on one page.** Every setting Concord finds in your mods' menus, files and the game's INI files, with a search. It shows each value and says where it can be changed. Many can be changed right there, with a preview and Undo.
- **SkyrimNet's settings.** Concord can change switches, numbers, choices and keys in SkyrimNet's own files. Files with a password or a key in them stay closed.
- **Mods on or off.** Turn a mod off together with its plugins. Concord tells you first when another plugin needs it.
- **"NPCs don't attack": where to look.** If enemies draw their weapons but never strike, open Fix it and press "NPCs don't attack". Concord looks in your files for the likely reasons and gives a step to try for each. It cannot find every reason.
- **Start fresh, and Remove Concord's data.** Two new buttons in Settings. Concord forgets one list, or clears its data for all your lists on this PC. You see first what goes and what stays, and it goes to the Recycle Bin. Your mods, profiles and saves are not touched.
- **The second check is shorter.** The plugin check asks again only about what your change can touch. On a list with 3,700 plugins, a check after turning one plugin off took under 3 minutes instead of over 4, and under 20 seconds when nothing had changed. The first check still takes minutes.
- **Much less memory.** On a list with 3,700 plugins, every command we measured stayed under 4 GB. Before, the worst one took 12 GB. The first plugin check can use almost 6 GB for a short time, together with houseCARL.
- **More crashes with a known fix.** 67 crash signatures from 20 fix mods. Before, it was 56 from 10.
- **Crashes name the object.** The nearest object, its cell and the plugin it comes from, when the log has them. You also see what is the same in every log of that crash.
- **A crash that comes back** after your note says so, and how often.
- **The exact file to download.** For SKSE, a wrong plugin version or a known crash fix, Fix it finds the file for your game version on Nexus. You download it yourself.
- **Every hotkey says how it can be changed:** here, in the game, or not at all. You can search for a key.
- **A light window.** Settings > Display. Dark stays the default.
- **An easier start.** Get ready shows what needs you first. Empty pages say what they are for and what to press. When a check ends, a line says how it ended.
- **A line after a crash.** With the button added, Mod Organizer tells you about a new crash log. You can switch it off.
- **A tidy folder.** The two programs and the texts are at the top, the program's own files are in one app folder.
- **Compare settings.** Save your settings as one file, or compare them with someone else's. Comparing changes nothing.
- **After an update:** which options of a mod are gone, new or probably renamed.
- **Write down a hand edit in the window.** Concord then warns you when an update undoes it.
- **Concord Companion: undo, stop and compare.** Changing menus in the running game now leaves an undo file. You can stop a running job and compare two readings. Not tried in the game yet.
- **Concord Companion without MCM Bridge.** It can read and change mod menus through SkyUI alone, only when you ask for it (`--own`). Not tried in the game yet, so use a test profile.

Not tried yet:

- The button in Mod Organizer passed our tests with Mod Organizer's own files, but nobody has pressed it in a running Mod Organizer yet. Remove in Concord takes it out again.
- Changed settings are read back from the file. We have not yet looked in the running game whether a mod follows every one of them.
- Everything new in Concord Companion has only been tested outside the game. If you do not need it, leave it out.

What was fixed:

- On a big list a page could stay at "Loading" for ever, until Concord was closed and started again.
- A change that was cut off by a crash or a power cut can be undone. Concord finds it and says so.
- Changing a key never undoes an earlier one any more. That could happen when Concord's record of the earlier change was damaged.
- The page keeps what you type. Before, it could draw itself again and empty the box.
- Track a patch: "I checked it" now shows on the page and on Home at once.
- Track a patch no longer stops now and then because a file looked a few milliseconds too old.
- Record clashes shows hours, places, names and conditions in words. Before, many values were bytes.
- Record clashes: a second patch after an undo keeps its name, and it writes only what you saw in the preview.
- The plugin check counts only what you can act on. "42,444 open problems" on one list is now "396 problems to look at".
- Updates pick the right file more often, and "safe" is stricter. A mod that many others build on is not called safe any more.
- Missing requirements: fewer false ones, each with the mods that need it.
- Concord never writes into a mod list you did not name.
- Undo of a change in Mod Organizer's lists asks first when the lists were changed after it.
- An error message stays until you close it. Before, it was gone after 4 seconds.
- Search finds the mod itself before the patches made for it.
- A mod folder that is in use for a moment no longer stops a change. Concord tries again.
- A full check no longer stops when houseCARL is missing or cannot start.
- A plugin needs a master that is in a switched-off mod? Concord says to turn that mod on, not to install it again.
- Updates no longer says "Up to date" when it could not compare anything.
- A Nexus page that answered with an error is no longer called "not found".
- Light plugins: the advice looks at your game version, and a broken plugin no longer stops the check.
- LOOT's notes show their links as links.
- Big lists: Maintenance, Tips and Settings open faster.
- Copy for help says where the text comes from.
- One damaged file in your decision library no longer hides the others.

### The long version of 0.2.2

- **A Concord button in Mod Organizer.** Tools > Concord opens Concord's window for the list and profile you have open. If
  the window is open already, it comes to the front instead of starting twice. Add it in the setup or in Settings > Your
  list: Concord shows the exact files first, and Remove takes them out again. Close Mod Organizer and start it again
  afterwards, because it looks for new plugins only when it starts. On the command line: `concord connect mo2 --part button`.
- **houseCARL without an AI, and without a .NET to install.** houseCARL is the separate program that checks your plugins.
  When Concord starts it, it now runs on the .NET that Concord brings, so there is nothing else to install. Concord says
  "Found" only after houseCARL has started once on your PC. `houseCARL-Setup.exe` is only for AI apps, and the window says so.
- **The same ways to add a helper program everywhere.** Get ready, Settings and Your tools show the same choices for houseCARL
  and ReSaver++. **Install it for me** gets houseCARL from its author's page on GitHub: you see first what comes, from where
  and where it goes, and Concord checks the file before it unpacks it. Or drop the zip you downloaded, a folder or the
  program itself anywhere on the window, on any page: Concord looks what it is and asks once. A folder made by Windows'
  "Extract All" is found too, up to six folders deep. On the command line: `concord tools get housecarl`.
- **The checks go on without houseCARL.** When houseCARL is missing or does not start, a full check leaves out only the
  plugin check, says why and does the rest. Before, the check stopped there. "Go on without it" and the switch "Do not use
  houseCARL" in Settings keep Concord from asking again. "Check again" sees when houseCARL was added or taken away.
- **houseCARL set to another Mod Organizer** no longer stops the plugin check: Concord tells its own copy to read your list and
  leaves houseCARL's settings as they are.
- **A tidy download folder.** The two programs and the texts are at the top, the program's own files are in one `app` folder.
  Before, about 240 files lay side by side. If you had 0.2.1 or older, unzip over the old folder. README-Desktop.txt says which old
  files you can delete.
- **An easier first visit.** The Get ready page shows what needs you first and folds the rest. Pages that have nothing yet
  say what they are for and what to press. Home puts the cards with nothing to say in one folded line. The result of a
  change is told in words, without paths and command lines.
- **"NPCs don't attack": where to look.** If enemies draw their weapons but never strike, open Fix it and press "NPCs don't
  attack". Concord looks in the files of your list for the likely reasons: animation files that lost their attacks, mods that
  make enemies wait, plugins that take attacks away. It says what it found, what is only possible, what is fine, and what
  no file can show, each with a step to try. It cannot find every reason. On the command line: `concord symptom npc-no-attack`.
- **Start fresh, and Remove Concord's data.** Two new buttons in Settings. Concord keeps its notes in Mod Organizer's
  folder and in AppData, so it still knew your list after you deleted it and installed it again. Start fresh makes it
  forget one list. Remove clears Concord's data for all your lists on this PC. Both show first what goes and what stays,
  and use the Recycle Bin. Your mods, profiles and saves are not touched. houseCARL is another program and stays. If
  Concord finds old notes at its first start, it asks whether to keep them. On the command line: `concord workspace fresh`
  and `concord workspace remove-data`. REMOVE.txt in the zip has the steps.
- **A check tells you how it ended.** When a check ends, a line at the bottom of the window says so: finished, stopped, or
  not finished and why. Before, a check that found nothing or failed could end without a word. The first check also fills
  the Fix it page. When there is no save yet, Saves says so and shows the folder it looked in.
  Check again on Home now also checks a list that has no save yet. Before, it could look for a save and stop there.
- **A missing master you already have.** When a plugin needs a master that sits in a switched-off mod, Concord tells you to
  turn it on, no longer to install it. Home names the missing master, and Fix it puts them before a mod to install.
- **Updates no longer says "Up to date" when it could not compare anything**, because none of your mods is linked to its Nexus page.
- **A shorter second check.** The plugin check keeps its answers. After a change it asks again only for what the change
  can touch. On a list with 3,700 plugins, a check after turning one plugin off took under 3 minutes instead of over 4, and
  under 20 seconds when nothing had changed. The first check of a list still takes minutes. The quick checks
  (crash logs, SKSE plugins, saves, dependencies) now run beside the plugin check. On a PC with 16 GB of memory or 4 cores,
  the checks run one after another. A check that has to wait says what it waits for.
- **Much less memory.** On a list with 3,700 plugins every command we measured stayed under 4 GB. Before, the
  worst one took 12 GB. The first plugin check can use almost 6 GB for a short time, together with
  houseCARL, which does the reading.
- **Large lists: pages show sooner.** On a made-up list with 4,000 mods and 3,700 plugins, Maintenance took 4.5 seconds to
  show and now takes about one. The dark face part fills in when it is ready. Tips, Your tools and Settings show the last
  check at once and draw again when the new one is done. Get ready checks
  your mods faster, Mods on or off comes up faster, and Run a test in the game no longer waits for a closed game.
- **A change that was cut off can be undone.** If Concord or the PC stops in the middle of a change, Concord knows it, says
  so and Undo works. A Mod Organizer folder you copied to another place keeps its own undo records.
- **Undoing a change in Mod Organizer's lists asks first** when the lists were changed after it.
- **Missing requirements:** a note on a Nexus page leaves a requirement out only when all of the note is about another game.
  What was left out is listed.
- **Light plugins:** the advice looks at your game version and the plugin's header, and a broken plugin no longer stops the
  check.
- **Light colors.** Settings > Display has a switch for a light window. Dark stays the default.
- **Write down a hand edit in the window.** You changed a file inside someone else's mod: write it down under History, and
  Concord warns you when an update undoes it. Before, this needed the command line.
- **One line after a crash.** With the button added, Mod Organizer shows "New crash log. Open it in Concord?" in its status
  bar when the game has closed with a new crash log. You can close it, or switch it off in Mod Organizer's plugin settings.
- **Record clashes in words.** The cards showed many values as the bytes in the plugin ("Hours 4278255615", "Conditions
  20000000000040403100..."). They now read as hours, places, names, conditions and settings. What Concord cannot read, it
  says so. The clashes that can break something and that Concord can put back come first.
- **Search finds the mod itself first.** "AI Over" now lists AI Overhaul SSE before the patches made for it. The boxes
  for a mod or plugin name offer the names of your list while you type.
- **After a change in Mod Organizer's lists**, the page goes back to the change and its Undo, the result is a plain list,
  and an error stays on the screen until you close it (it was gone after 4 seconds). Every page says the same about Mod
  Organizer: start it, or press F5 if it is open.
- **Plugin check counts what you can act on.** "42,444 open problems" on a large list is now "396 problems to look at in 96
  plugins". Empty script properties and faces that only matter when one looks wrong in the game are still listed, in grey.
- **Crashes: the newest first**, not the one that happened most often. A crash older than its installed fix is "worth a
  look", no longer "Needs you". "Copy for help" keeps the versions in an old crash log apart from what is installed now.
- **Concord never writes into a list you did not name.** `concord updates` typed without a workspace wrote its plan into
  the last workspace used on the PC, which can be another list's. Now every command that writes stops, says which
  workspace was used last and shows the line to run. Commands that only read still use the last one. For the MCP server,
  `init` or the first call with `workspace=` names the workspace.
- **Updates: the plan picks the right file more often.** `concord updates` and `concord nexus` now use the same rules. They
  keep the variant you installed (1k or 2k, add-on or main file), compare version numbers when MO2 has no file id, and
  do not offer the version you already have.
- **Updates: "safe" is stricter.** A mod that ten or more active plugins of other mods build on, a mod with a row in your
  redo list and a mod you put on hold are no longer in the safe group.
  Nor is a mod with PBR files if your list uses PGPatcher: PGPatcher has to run again after such an update.
- **Updates: a shorter "by hand" list.** Other files of the same page are left out, and a file counts as gone only when its
  version is no longer offered. Words such as "beta" or "new game" in a changelog are read in their sentence, so "no new
  game needed" no longer holds an update back.
- **Missing requirements: fewer false ones.** `concord nexus` leaves out optional ones and those only a patch needs, counts
  a mod that takes another's place (Open Shaders for Community Shaders), and names each missing mod once with the mods
  that need it.
- **Help reads the same words everywhere.** `concord help topic=updates` works like `concord help updates`.
- **The new pages are in the menu.** Fix it, Mods on or off, Record clashes and All settings stand under
  "Your mods" and are no longer folded away.
- **A question stays on its page.** Concord looks first at what a change would do, which takes some seconds on a big list. When
  you open another page meanwhile, the question no longer comes up there: a line says that nothing was changed.
- **Which mod wins** no longer lists a mod that wins over its own archive, and calls the game's folder and MO2's Overwrite
  by their names.
- **Room on the screen.** The box of a running check sits in the menu and covers no card any more. The Updates table and the
  rows of the plugin check fit a small window, and a wide screen shows up to four cards side by side.
- **Fewer commands to type.** These had only a command line, now they have buttons: watching whether a crash you fixed
  comes back (Fix it), the search for the plugin that crashes one place (Run a test), your verdict on a test, reading a
  tracked patch again after an update, and searching the Nexus pages of two mods for a patch.
- **Plainer words in five places.** No internet now says "No connection to Nexus" and what to do. Home says when Concord's
  notes folder is gone and how to go on. What changed and History say what Concord cannot see by itself, and where to get
  it (MO2's own backups). Settings shows Concord's version. The setup no longer says "Offline" above the internet lookups.
- **houseCARL without .NET says so.** If the .NET runtime houseCARL needs is not on the PC, the plugin check now says what to
  install and where to get it, on the page too. Before, it said only that houseCARL had stopped.
- **Record clashes, a second patch after an undo.** Concord no longer steps aside to "Patch 2" because of a line that an undo
  left in the plugin list, and it calls its patch "in the game" only when the file is there and its mod is on.
- **Record clashes, writing.** `clashes fix --yes` writes only what you saw in the preview. Typing it a second time after a
  refusal wrote the new version unseen.
- **Record clashes, the player.** In a mod that does not have Skyrim.esm as its first master, the player and other records
  built into the game are still taken for what they are, so the patch gets the right masters.
- **A mod folder that is in use for a moment** no longer stops a change: Concord tries again for up to a second.
- **LOOT's notes show their links** as links, and bold words without the asterisks.
- **Track a patch, "I checked it".** The page and the Home card say that you checked the patch. Before, they said "not checked
  yet" until the next comparison.
- **A damaged file in your decision library** no longer stops the others from being read.
- **A page that draws itself again keeps what you typed.** A file that changed in the background could empty the box you were
  typing in, for example when you named a patch to track.
- **A second change never undoes the first one.** Concord writes your changes of settings and keys into a copy of the mod's
  file. When its record of an earlier change was damaged, or was made before the Mod Organizer folder moved, the next
  change left that one out without a word. Now the file is kept as it is and only the new value goes in.
- **A change you had to repeat is no longer called half done.** Concord was stopped before it wrote anything and you made
  the change again: Concord took the new, good patch for the stopped one and offered to undo it.
- **A settings file that cannot be read back** after it was written goes back to what it was. Before, it stayed changed
  and only its record was taken away.
- **A "still working" line no longer comes after the step it belongs to.** It could, for a moment, on a busy PC.
- **`concord live page --out` and `live diff --out`** no longer write over a file that Concord did not make.
- **Two known fixes on every game version.** Concord knew the crashes of Papyrus Long String Fix and Door Path Null Cell
  Fix only at their addresses on game 1.7.104. It now reads the Address Library id in the crash log, so it can name them
  on 1.6, 1.7, 1.5.97 and VR. For logs without ids it also has the addresses it knows for the common versions.
- **Copy for help says where it came from.** The last line is "Made with Concord" with the Nexus page, once.
- **Crashes name the object, not only its type.** A crash now shows the nearest object with its reference, base record,
  mesh and cell ("MarkerX, reference FF00116B, base record XMarker 00003B in Skyrim.esm, in The Bannered Mare"), and
  what is the same in every log of that crash and what is different each time. A log gives the reference and the base
  record apart; where Concord had to put them together itself, the page says so.
- **"Came back after your note".** A crash with a note that happens again says so, with the time since the note and how
  often. Before, only a crash marked fixed did. A crash marked harmless keeps its "Ignored" badge.
- **Known causes without a fix mod.** Next to the known fixes, Concord can now name a cause to check. The first one: a
  crash at SkyrimSE.exe+9DCF89 on game 1.7.104 with MarkerX.nif near it, seen with Dynamic Candles NG 1.3 and Dynamic
  Footprints 3.0 together. It reads "known cause, check if you have both mods", shows which of the two is in your
  list, what to try and where the finding comes from. The list is `rules\knownfixes.json`, block `causes`.
- **More crashes with a known fix.** `rules\knownfixes.json` now has 67 signatures from 20 fix mods (before: 56 from 10).
  New are crashes while a save loads (RaceMenu) or is written (JContainers), a mesh without geometry data, changing
  equipment in the inventory, Alt-Tabbing back into the game, a plugin's hook that is not finished on the first loading
  screen, and crashes with very many OStim animations, Maximum Carnage or Combat Pathing Revolution. The Crash Fix
  Compendium entries now know their addresses on every game version its page lists: 1.5.97, 1.6.640, 1.6.1170, 1.6.1179,
  1.7.104 and VR. Each entry names its source; a crash that only looks similar gets no fix named.

- **A Nexus page that answered with an error no longer reads as "page not found".** `concord nexus` put every page of
  such an answer on the not-found list and kept that for a day. Those pages are now "not answered by Nexus", have their
  own section in `state/nexus.md`, and the next check asks for them again. Only a page Nexus says it does not have
  counts as not found. The same for a file list that did not come.

- **Mods on or off** (the window, a new page): the mods and plugins of your MO2 profile with a search and a Turn on /
  Turn off button on each. A mod goes on or off together with its plugins as one change; the preview names the plugins
  that need it and would keep the game from starting. MO2's lists are copied first, the change has a History line, and
  Undo puts them back. Recent changes and History now name the mod (they showed ".." for it). Command line: `concord mo2 list`, `concord mo2 set --mod NAME --on|--off --with-plugins`.

- **The exact file for a Fix it step** (Fix it, Find the exact files; `concord fixit files [--refresh]`): for SKSE, a
  plugin that does not fit your game version and a crash with a known fix, Concord reads the file list of the Nexus
  page and names the file for your game version, in its author's own words. When the page does not say, it shows the
  files and you choose. Two links on each file: open it on Nexus, or open it with Nexus' button for MO2. Concord
  downloads nothing. The window asks before it goes online; the answers are kept for a day.

- **Every key says how it can be changed** (Hotkeys page, `concord hotkeys`): each key has one of five answers, with the
  reason, the steps and when the change counts. *Change here* (Concord writes the mod's file while the game and MO2 are
  closed), *Requires Concord Companion* (the key sits in an MCM menu of the running game; the steps by hand are there too),
  *Change in the game* (Skyrim's Controls page, or a mod with its own window), *Fixed by the mod* (no setting changes it,
  and what is left to do) and *Not sure* (what Concord could not find out). Keys that are not set, keys written into a
  script and Skyrim's own controls are listed as well.
- **Find a key:** the page has a button for each answer, a search by mod or key ("F7", "num 8", "left shift", a key code)
  and the free keys with their codes. The same on the command line: `concord hotkeys --verdict
  here|companion|in-game|fixed|unsure`, `--find MOD or KEY`, `--free`, each with `--json`.
- **More keys can be changed with the game closed:** keys in a YAML, INI or JSON file a mod's DLL keeps in its own folder;
  a mod with a defaults file and a file for your own values (only yours is written); settings files a script loads and
  another script uses; JsonUtil files a script reads again at each load; MCM Helper keys that have no key yet, also when
  keybinds.json does not exist. A key that is not set can be set when the file shows which kind of key number it wants.
- **A file in MO2's Overwrite** wins over every mod, so Concord does not write such a key. It says so, and names both ways
  out: change it in the running game, or make a mod of the Overwrite files first (right-click Overwrite, Create Mod).
- **Fixed:** `hotkeys set ... --apply` with a `--source` that History does not accept wrote the file and then failed
  without a History line. It is refused before any file is touched.

- **Mod menus without MCM Bridge** (Concord Companion, `concord live ... --own`; off unless you ask for it). The companion
  can read and set mod menus through SkyUI's own menu script. It cannot read the choices of a menu option; to change one,
  Concord uses the list from an earlier dump. **Not tried in the game yet**: use a test profile.
- **Change a hotkey while the game runs**: `concord live keys` lists the keys of your mod menus and who shares them.
  `concord live key SETTING --key NAME` shows the old key, the new key and who else uses it; with `--write` it changes the
  key, reads it back and leaves an undo file. Not tried in the game yet.
- **All mod settings on one page**: `concord live page` makes a page with a search box from your last dump. The game can be
  closed.
- **Live MCM menus: undo, stop and compare** (Concord Companion). `concord live apply FILE --write` now leaves an undo
  file with the old value of every option it set, also when the game closed in the middle. `concord live stop` ends a
  running dump or apply and keeps what it has so far. `concord live diff OLD NEW [--out FILE]` compares two dumps with
  the game closed: what a mod update or another save changed in your MCM settings, and a file that sets the old values
  again. MCP: `concord_decisions action="live stop" | "live diff"`.
- **Concord Companion, safer around loading**: a job stops when another save is loaded while it runs; a write that waited
  behind a loading screen is withdrawn and no longer lands later; colors, keys and menu choices outside their range are
  refused instead of cut to fit; the log also opens when the Documents folder's name has letters outside the system's
  code page. None of this has run in the game yet.

- **All settings, one page** (`concord settings page`; the window: All settings): every setting of every mod, from its
  menu, its files and the game's INI files. Search by mod, setting or value. Each setting shows its value, the default
  where it is known, where it is kept, and how it can be changed: **Change here** (Concord writes the file), **Import in
  the game** (Concord writes the file the mod's own menu imports, and names the button to press), **Requires Concord
  Companion** (the value is in the save), or **In a file, not proven** (nothing shows that the game reads a change there).
  "Why?" gives the reason. Concord hides the passwords and keys it knows by their name or shape, and does not change them.
  It can miss one.
- **Change a setting** (`concord settings change ID --value V [--apply]`, `changes`, `undo`, `reapply`): a preview
  first, then a copy in the mod Concord - Settings, or the game INI itself with a backup. MO2 and the game must be
  closed. Every change has a History line and an undo. When a mod's update brings a new file, Concord says so and makes
  its copy again from the new one.
- **SkyrimNet's settings, in its own files.** SkyrimNet keeps its settings in MO2's Overwrite folder. Concord can now
  change its switches, numbers, choices and keys there, and those of its plugins: under All settings, under Hotkeys, with
  `concord settings change` and `concord hotkeys set`, or through your AI. You see the old and the new value first. Concord
  keeps a copy of the file, changes the one value and leaves the rest as it is. Undo puts the file back as it was,
  or only the old value when the file has changed since. The game must be closed, Mod Organizer may stay open. Concord
  changes only settings on a fixed list. It does not write into a file with a password or a key, shows no value or
  comment of it and makes no copy of it.
- **Compare settings** (`concord settings export`, `compare --file FILE`): save your settings as one file, or compare
  yours with someone else's or with a mod's own settings file. Comparing changes nothing.
- **After an update**: which options of a mod are gone, new or probably renamed, and saved values for options the mod no
  longer has. This starts with the second time the page is read.
- **Fixed:** on a big list a page could stay at "Loading" for ever, until Concord was closed and started again. It happened
  when a check wrote more than 10,000 lines while the window was busy.

## 0.2.1 - 22 Dec 2026

**In short.** In 0.2.0 Concord told you what to do. Now it can do many of those fixes for you. You see each change
first, you say yes, and Undo takes it back. The long version for each part is below.

What is new:

- **Nothing to install first.** .NET is inside the download now. That makes the zip bigger: about 50 MB.
- **Fix it, from the window.** Repair broken links, turn a mod or plugin on or off, move it, or write a small patch.
  Patches go into a new mod folder of their own. Your mods stay as they are.
- **Record clashes.** Pick a mod and see which of its changes another mod overwrites. Put back the ones you want.
- **Dark faces.** Which NPC, which two mods disagree, and a fix you see before it is written.
- **Navmesh Doctor.** A score for the ground NPCs walk on, the worst places, and which mod wins there.
- **Too many plugins.** Which plugins could be made light. ESLifier does the job, Concord checks the result.
- **Wrong links to light plugins.** Old patches that now change the wrong object are found and named.
- **Since it last worked.** What changed in your list since your last session without a crash.
- **Health check and fix plan.** One short summary, and one list of fixes with the worst first.
- **Cell bisect.** One place always crashes? Concord narrows it down to the plugin, then to the object.
- **Lost edits.** An update overwrote your settings? Concord writes them again from its notes.
- **Install a batch.** Mods you already downloaded, one after another, through MO2's own installer.
- **Change a key.** A new hotkey for a mod, where its settings file is known to be read.
- **Ask Nexus.** Which downloads hold a file, and which mods need a mod. No extra program needed.
- **Copy for help.** One button makes a ready text about a crash for Reddit or Discord.
- **Logging check and log copies.** Is your crash logger working? Concord also keeps the logs of past sessions.

What was fixed:

- What changed: after "Accept the list", only what comes later counts. Before, everything of the same day was counted again.
- Track a patch saves its first reading again. Before, Concord refused its own folder when it lies inside Mod Organizer 2, which is the normal place.
- Track a patch also works for big patches. Before, it could use more than 4 GB of memory and never end. A big patch still takes over 10 minutes, and Concord says so first.
- Track a patch no longer stops now and then with "already exists".
- Run a test, History and Install a tool show the result of a check without a reload, also when the check ends at once.
- Undo now moves the whole folder or nothing, and says which file is open.
- A missing master counts on Home as something that needs you.
- With two windows open, the second no longer puts old settings back.
- Internet set to Never also stops a Nexus check that is already running.
- A tool update on a drive without a Recycle Bin keeps the old folder. Before, it was deleted for good.
- A damaged settings or tools file is kept and reported. Before, your tool paths could be lost.
- A damaged list of your mods' archives (a file Concord keeps for speed) is made again by itself. Before, some checks stopped until you deleted it.
- A save that lies in the folder where Concord makes its own copies is never removed. Before, the save check could delete it.
- When one of Concord's own files is damaged, Concord no longer tells you to delete it. An undo may still need it.
- You picked another mod list in the open window? The pages no longer show answers from the list before.
- An AI app cannot make Concord write over a file outside its own folder, and every change to your mods, your lists or the running game needs your yes.
- If concord.exe cannot start because one of its files is missing or damaged, the window says what to do.
- Setup goes on when Mod Organizer 2 has another profile selected. Only the full check needs the profile you picked.
- Setup goes on when SKSE is not in the game folder. Some mods put it there only when the game starts, so Concord asks and lets you decide.
- "Put it back" says when it waits for a running check. If you leave the page, the preview is still there when you come back.
- Which mod wins opens faster on big lists: the long file list is read only when you ask for it.
- No crash logs is good news only when Concord knows you have a crash logger.
- Undo of a patch also unticks its plugin, so Home does not say that a file is missing.
- A change to MO2's lists says that Undo works until MO2 is opened. MO2 then writes its lists again.
- The plugin check shows the time left only once it can tell.
- You copied your whole MO2 folder? Undo in the copy no longer changes the first one. Concord says so and writes nothing.
- "Safe to update" no longer lists an update whose changelog names game versions. Concord asks you to check that it fits yours.
- When Nexus has an error, Concord no longer says that the mod's page is gone.
- The health check says "up to date" and "All good" only for what it really checked.
- Text copied for help, crash details and error files no longer show your Windows name, also when it has a space in it. Your own note on a crash stays out.
- Copy as text on Saves leaves out your character's name.
- "Copied." is shown only when the text was really copied.
- Plugin names with accents or other local letters are read as MO2 writes them.
- When xEdit stops without a result, Concord says so. Before, it looked as if there was nothing to clean.
- Cleaned plugin copies: the advice now says to keep them below the other mods in MO2. The lower mod wins.
- Ignoring "Armor #2" no longer ignores "Armor" instead.
- A requirement with a note like "Version 5.2 or newer" no longer counts as optional.
- A damaged or cut-off save no longer stops the check before you play.
- `mo2 rollback` tells you when your list was changed since the backup. It goes on only with `--force`.
- `pex --calls` with a bad search pattern says what is wrong. Before, it crashed.
- The setup's first check offers Go to Home when there are results from an earlier check.
- Record clashes says in plain words what was lost, what you would notice in the game and what to do. Normal overlaps are one closed line.
- Record clashes asks you to check your mods once more after this update. It does not show an old answer.
- Fix it shows the plan as soon as it is made. Before, the page did not notice that it was finished.
- Home: the Fix it card counts the open steps of your plan. Before, it could show a green tick beside them.
- Turning a mod off by hand: you pick it from a list and can type any part of its name.
- Dark faces: mods that only bring better skin textures are no longer counted. Big lists showed thousands of false alarms.
- Crashes: the newest comes first, and crashes from an older game version are marked.
- Patch age says so when none of your plugins is a patch for the mod. Before, it said "1 gap".
- A question or preview that is taller than the window can be scrolled. Before, its buttons could lie below the edge on a small screen.

### Everything, in detail

- **IDs too high for a light master** (`concord lightid [--json]`; `deps` and `extract` run it too): under a light
  (ESL) plugin the game keeps only the last three digits of an ID, so a patch made before its master was flagged
  light can change a different object in game. Concord reads the active plugins itself (no houseCARL) and names each
  record: what it lands on (a real object, an extra copy, nothing), whether a later plugin sets it right, and what to
  do. Links in the common record fields and script properties are checked too; conditions, INI files and Papyrus code
  are not. The window: Plugin check > Light IDs, and the health check's Plugins line. MCP: `concord_scan
  action="lightid"`. Nothing is changed.
- **Record clashes** (`concord clashes`): pick a mod and see which of its records another plugin changes and what your
  mod loses by it. Each one is marked: worth a look, looks wanted, or harmless. You can answer "Put it back", "Leave it as
  it is" or "Ask me later", for one record or a whole group. If a plugin changes after your answer, Concord tells you.
  "Put it back" (`concord clashes fix`) first shows every old and new value. `--yes` then writes one patch plugin,
  `Concord - Record Choices Patch.esp`, in its own new mod folder, with MO2 and the game closed; it is read back and
  noted in the ledger. No other plugin is changed. `--drop` takes one choice back; `concord xfix undo ID --apply` takes
  the patch back (your answers stay). The window: the page Record clashes. MCP: `concord_look action=clashes` reads,
  `concord_update action="clashes fix"` previews, and writes only with apply=true and your yes.
  What it can put back: people and where they stand, placed objects, items, outfits and leveled lists. What it cannot
  do: it reads plugins only, so changes SkyPatcher or SPID make while the game runs are not seen. Scripts, face tints,
  navmeshes and quests cannot be put back, and other kinds (cells, land, spells, perks, recipes, races and more) not yet;
  those are shown with the reason.
  Record clashes was inspired by Mutagen Conflict Check by ProxyTwisted. Conflict ideas and the ModGroups file format
  come from xEdit by ElminsterAU and the xEdit team.
- **Nexus lookups built in** (the method of WHAM nexus-api-tool by Cecell, no separate download): which Nexus
  archives hold a file with an exact name (a patch inside a collection) and which Nexus pages declare that they need
  a mod. Keyless, a few requests 3 seconds apart, behind the Internet switch (Never: the answer saved before, with its
  date; Ask: the window asks first). `concord nexus find-file NAME`, `concord nexus dependents MODID`; `concord patches
  wham search-files | dependents` now asks Nexus itself (the same saved record, so patch search keeps reading it, and
  older WHAM records still read); `--use-wham-exe` runs WHAM's own program to compare. MCP: `concord_scan
  action="lookup find-file" | "lookup dependents"`. Window: Patch search, Ask Nexus (a file-name box, a mod-number box,
  Who needs this mod on a page row), with each saved answer's links, date and what was not covered; on Your tools,
  WHAM is now "Nexus lookups (part of Concord)". Nexus's index also matches longer names with the same words; Concord
  keeps the exact name and counts the others.
- **Redo lost edits** (`concord redo apply`): the hand edits an update undid, written again from their redo records.
  A config key (INI, TOML, JSON, YAML) is set again in the mod's own file; a game setting or global (GMST / GLOB)
  goes into one new patch plugin through houseCARL, never into the mod's plugin. First a preview with a diff per
  file (`--dry-run`), then `--yes` writes exactly that preview: a backup, the write, a read-back, a ledger entry, and
  the record's sha256 updated. A change written as free text stays a step you do by hand, listed with the others.
  `redo add --set "KEY=VALUE"` records an edit exactly; `redo undo ID --yes` takes an apply back. The window:
  History > Hand edits > Redo lost edits. MCP: `concord_update action=redo apply` (apply=true writes).
- **Recipe writers**: `concord recipe plan --file RECIPES.json` turns short
  recipes (`{"id": "r1", "what": "keyword", "form": "X.esp|0x800", "to": {"faction": "BanditFaction", "level": ">=10"}}`)
  into SPID, KID and SkyPatcher lines. Every line is checked against the grammar the houseCARL skills carry (SPID
  7.3.0, KID 4.1.0, SkyPatcher 8.0.1) and against the version of the installed DLL (its file version, not SPID's
  SKSE manifest); a recipe the grammar cannot express, a key it does not have, or a feature newer than your DLL is
  refused with the reason. The preview shows each file's diff; `recipe apply` writes it into one Concord file per mod
  (`Concord_<mod>_DISTR.ini`, `Concord_<mod>_KID.ini`, `SKSE\Plugins\SkyPatcher\<type>\Concord\Concord_<mod>.ini`)
  in the mod folder `Concord - Recipes`, each line under a comment with its recipe id, with MO2 and the game closed,
  a backup, a read-back and a ledger entry; `recipe undo` takes it back. `concord_ship action="recipe plan"`. The
  window: Maintenance > Recipes (pick a recipe file, read the preview, write it, undo it).

- **Plugin update**: when a mod updates and you keep a compacted or edited copy of its plugin,
  `concord plugin update OURS NEW --old OLD --map CSV` compares the update with your copy record by record through
  the FormID map your compaction left: stale (the author changed it, your copy still has the old value), missing (new
  in the update), conflict (you both changed it), cut, removed. `concord plugin write` writes the stale fields and the
  new records, every FormID moved into your copy's numbering: a dry run with the diff first; `--yes` writes a new patch
  plugin in a new mod folder, `--in-place --yes` your copy itself (backed up, the map extended). Read back, ledger,
  `concord plugin undo ID` (`--dry-run` shows what it would do); refused while MO2 or the game runs.
  `concord_update action=plugin`. The window: Maintenance > Plugin update (pick the update, the old version and the
  map, compare, write the patch plugin, undo it; writing into your copy itself stays on the command line).
- **Batch install queue**: `concord mo2 queue FILE [--apply]` (`concord_release action="mo2 queue"`) installs a list
  of archives you already downloaded (archive, new folder name, FOMOD choices page by page, plugins to tick) in one
  MO2 change window: each through MO2's own installer, then the mod turned on and its plugins ticked, with a check
  after each. The lock and the ticked-plugin floor are checked once for the batch. The first error stops it, and
  `concord mo2 rollback` (MO2 closed) puts the lists back and moves the new folders into the backup; `mo2 undo ID`
  does the same for a finished batch. Concord never downloads. Needs MO2 running with MO2 Agent Control and the new
  Concord Install MO2 plugin (`companion-mo2\concord_install`).
- **Apply from the window** (Maintenance, Fix it): the xEdit Checks patches (Stacked Duplicates, Invalid Keywords,
  NPC Gear Duplicates, Z-Range, Deleted Refs) have a Write the patch button: a preview in plain words, then your
  yes, then one new plugin in its own new mod folder, read back from disk, written down in History, with Undo
  beside it under Patches written. Relevel Gear only behind its own switch (it changes game balance). The ITM
  preview offers Clean a copy, and Where is ESLifier? offers Open ESLifier. Every write (these, recipes, plugin updates, the dark face fix,
  the link patch, the load order change, the cleaned save) ends in one result dialog: what Concord did, how to
  take it back, and a link to its line in History. `concord xfix write PORT [--opt-in-relevel] [--apply] [--json]`,
  `concord xfix changes`, `concord xfix undo ID [--apply]`. The dark face fix and ITM clean / undo now refuse while
  MO2 or the game runs, and write a History line too.
- **Change a key** (Hotkeys page): each key setting whose file is proven to be read by its mod has a Change key button.
  Press the new key or pick a free one; a key in use names the mod that has it. A preview shows the file, the old and
  the new value; on your yes Concord writes a copy of that file, with this one value changed, into its own mod
  `Concord - Hotkeys`, reads it back, and lists the change with Undo. Covers MCM Helper settings, SKSE plugin configs
  whose DLL names the file and the key, and SkyrimNet's keys (Windows key codes). A key kept in the save says "change
  it in the game" with its MCM menu and page. When MO2's Overwrite holds the same file, Concord says so and writes
  nothing. After a mod update the copy is shown as stale, with a button to put your keys into the new file. Refused
  while MO2 or the game runs. `concord hotkeys set SETTING --key NAME | --code N [--apply]`, `hotkeys changes`,
  `hotkeys undo ID [--apply]`, `hotkeys reapply [--apply]` (command line and window only). Keys in files that use
  Windows key codes are now shown under their right name.
- **Copy for help**: on each crash and each SKSE plugin that will not load, one button copies a ready text for a
  Reddit or Discord post: what crashed, the named cause, the known fix and whether it is installed, the versions,
  the newest log's name. A user folder becomes `%USERPROFILE%`. Also `concord crashes --share N` and
  `concord_logs action=crashes share=N`.
- **Logging check**: a crash logger installed and loading (Crash Logger or Trainwreck), where the game, SKSE and
  Papyrus logs really go, Papyrus logging on only while hunting a script problem, missing or old logs. Papyrus
  logging is read from the INI files the game really loads. To turn it off or on, Concord shows the Skyrim.ini the
  game reads and the exact lines to set, with Copy the lines; it does not change your INI files (Mod Organizer
  does not apply a mod's INI Tweaks to the game, so an INI tweak mod would do nothing). `concord logs check`,
  `concord logs fix papyrus-off|papyrus-on`, the Crashes page's Your logs.
- **Log copies**: Concord keeps each game session's crash logs, skse64.log with the SKSE plugins' logs and the
  Papyrus logs in the workspace's `logs\<session>`; the last 30 sessions or 200 MB
  (`concord tools set log-copies-sessions N` / `log-copies-mb N`). Crashes uses them to say whether a crash came
  back and in how many sessions it happened. `concord logs keep`. Concord copies when it checks (Check again,
  `concord crashes`, the health check): if you play twice before that, only the last session's logs are still
  there to copy, because the game overwrites them at each start.
- **Health check**: one plain summary a user reads in a minute (crashes, SKSE plugins, the newest save,
  plugins, updates, logging, log copies), worst first, each with its next step and when that part was checked. Home's Health check button (Copy
  as text), `concord health`, `concord_workspace action=health`.
- **Health fix plan**: `concord health plan [--json]` turns every check's findings into one list of
  fixes, worst first (critical, warning, advisory, info): a published fix for your crashes, SKSE plugins built for
  another game version, a missing master, broken links, dark faces, an ITM-cleaned copy gone stale, plugin slots
  over the limit (ESLifier), no crash logger, Papyrus logging left on, a game session's logs not copied yet, a save
  that needs a cleaned copy. Each fix says why in plain words, the exact command, how safe it is (read only, a copy
  into the workspace, preview first, or a download / tool outside Concord) and how to undo it; a check never run
  or older than a week is named with its command. `concord health fix --id ID [--dry-run]` runs only a fix's read,
  preview or copy (for example the log copy, or the dark-face and broken-link previews) and refuses every write
  (`--apply`, `--yes`) with the exact apply command for you to run after reading the preview. state\health-plan.md.
- **MCP**: the SkySteward parts have a group of their own, `concord_steward` (`patches local|pool|fomod`,
  `catalog`, `author`, `installs`); they left concord_scan, concord_map, concord_update and concord_logs. The old
  per-command names (`concord_patches`, `concord_catalog`, ...) still work. tools/list is back under 33,000
  characters (shorter texts every group repeated). `detail` says again that summary (~1,500 characters) is the
  default.
- **MCP, every SkySteward part**: `concord_steward action=patches` with `args` (the words after `concord patches`)
  runs patch search and candidates, WHAM, patch age and patch tracking, which were command line only; `installs`
  takes `join` and `import-ric` too (they write only the workspace). The program a part runs (`--tool`, `--7z`) is
  still the command line's choice. tools/list stays under 33,000 characters.
- **Start-up problems in plain words**: when concord.exe cannot start .NET (missing, too old or damaged), the window
  says so in one line with Microsoft's download page instead of a bare exit code; when Windows or an antivirus does
  not let concord.exe start, or it is gone, the window says that and what to do.
- **Game INIs**: MO2's initweaks.ini (the profile's INI Tweaks) is no longer read as a layer the game applies; when
  it sets something, the report says those settings are not in effect.
- **`concord fixit [--json]`** (Fix it, recommend and point): from the SKSE plugin check and the crash check that ran,
  what to install, each with its page: SKSE when plugins need a newer one; the file of a mod whose DLL SKSE will not
  load on this game (an SE-only build, the wrong game version, a build for the old Address Library), with the mod's
  page from MO2's meta.ini and the version MO2 recorded; each published fix for a crash or finding that is not
  installed; an installed fix the game crashed past (update it). No game file is written. A DLL that SKSE's own log says
  loaded correctly asks for nothing (the log wins over the static rules). -> state\fixit.md / .json.
- **`concord mo2 set --mod|--plugin NAME --on|--off|--before X|--after X [--apply]`**, **`mo2 changes`**,
  **`mo2 undo ID [--apply]`**: Concord's own change to modlist.txt / plugins.txt / loadorder.txt. A preview in plain
  words (with a note when ticked plugins need the one unticked, or a master is missing); with --apply the change runs
  in the safe change window (lock, backup, check, ledger) with MO2 and the game closed, and a check error puts the
  lists back at once. Every line not changed stays byte for byte. Undo works while the lists still hold what the
  change wrote, and is a change of its own (in the ledger, undoable). A finished window now keeps its lists' sha256.
- MCP: concord_release action="mo2 set" / "mo2 undo" (apply=true asks the user first) / "mo2 changes"; concord_logs
  action=fixit. The window: a Fix it screen and Home card (the steps with their pages; the load order form with a
  preview, the confirm dialog and Undo).
- **Fix it, the cleaned save copy**: when ReSaver++ read the newest save (concord saves) and found
  script instances whose script is gone, unattached ones or calls queued in floods, Fix it lists a step to make a
  cleaned COPY of that save (the existing `saves clean SAVE --yes`; the save itself is never touched). The window's Fix
  it screen has the button, with the same confirm dialog.
- **`concord fixit links [--plugin "A.esp;B.esp"] [--repoint "OLD=NEW;..."] [--max N] [--apply]`**, **`fixit changes`**,
  **`fixit undo ID [--apply]`**: the plugin check's broken links (a link to a record no plugin
  defines) as ONE override patch. Every finding of houseCARL's own check file is read (not only the 10 per plugin
  hccheck.json keeps); houseCARL reads each record as the game uses it (its winner) and Concord finds the field holding
  the link: a list entry is removed, an entry of a list of structures is removed whole, a single link is cleared, or
  each is pointed at the record --repoint names. A link in a condition row is left to the user (removing a condition
  changes when something applies). houseCARL dry-runs every record; a record it refuses, one the game takes from
  another plugin without the link, and every record of a plugin whose master is missing are left out, each with its
  reason. --apply (MO2 and the game closed; the plan must equal the preview) has houseCARL write the patch into a NEW
  mod folder, reads it back with houseCARL's check, writes a ledger entry (new kind: patch). The mod stays off until
  the user turns it on in MO2. Undo moves the folder into backups\linkfix (turned off first through mo2 set when it is
  on). A missing master is a step, not a patch: install it, or the plugin off through mo2 set. -> state\linkfix.md
- Plugin check: houseCARL names a missing master's row class missing_master (singular; missing_masters is only its
  findings= token), so Concord listed missing masters as records houseCARL cannot read. Both spellings now count as a
  missing master.
- MCP: concord_logs action="fixit links" / "fixit changes" / "fixit undo" (apply=true asks the user first).
- Review fixes: `mo2 set --apply` keeps the sha256 of each list the plan read and refuses (the window
  rolled back, nothing written) when a list changed between the plan and the apply. `mo2 undo --apply` checks the
  same again inside its own window (by the window's backup), so a list changed just before the undo is kept and
  the undo refused. A second link fix while an earlier
  one is still in MO2's mods gets its own folder and plugin name ("Concord Link Fix 2", ...). A link fix counts only
  when houseCARL's check of the written patch finds 0 broken links; otherwise (or when the check cannot run) the folder
  moves straight back out into backups\linkfix and the command fails, saying what the read-back said. The concord_mo2
  description no longer says Concord writes no list itself.
- **`concord eslifier slots | find | open | check`** (MCP: `concord_scan action="eslifier slots|find|check"`): plugin
  slots (full against 254, light against 4,096) and every full plugin judged by ESLifier's own rules (flag only,
  needs renumbering, cannot), with what ESLifier cannot fix: every save using it, SkyrimNet's people kept by
  record number, SKSE DLLs naming it, new worldspaces and weathers. `find` locates your own ESLifier (MaskPlague,
  Nexus 145168) and checks its settings; `open --launch` starts it; `check` reads its output after a run and says
  which dependents, FaceGen or voice files are missing and whether the output mod wins in MO2. Concord never ships,
  ports or changes ESLifier.
- **`concord ledger since-good [--since REF] [--json]`**: what changed since it last worked. The anchor
  is the newer of the last good mark and the end of the last game session that did not crash (no crash log inside it,
  and BlackBox did not say it ended uncleanly). `--since` can name a mark id, `good`, a ledger entry id, a session or a
  time instead. Mods and plugins are added, removed, enabled / disabled or reordered by net change. That change comes
  from the lists at the anchor (a mark's copy, or the backup the first MO2 write after it took) compared with the
  profile now; without those lists, from the ledger's MO2 entries folded per name, so something switched on and off
  again cancels out. Also listed: installs / updates / deploys / tools, settings, reverts and cleaned saves, one row
  per file, with a file changed and changed back left out. Crashes since then are grouped by signature as new or
  recurring. Prints one plain-word line ("Since ... (last crash-free run, session ...): +2 plugins, ...") and the
  details, or the whole report as JSON. It only reads, so it takes no workspace lock.
- **`concord ledger mark-good [--note TEXT]`**: marks now as known good. The mark goes into `ledger\good.jsonl`
  (append-only, apart from the change ledger, so bisect never sees it) with a copy of the profile's modlist.txt /
  plugins.txt / loadorder.txt in `ledger\good\<id>`. It takes the workspace lock.
- **`concord itm status | plan PLUGIN | apply PLUGIN | check | undo PLUGIN`**: ITM cleaning as an
  override copy. xEdit's Quick Auto Clean runs only on a scratch copy (its own Data folder, plugin list and log); the
  original's SHA-256 is taken before and after, and a change refuses the write. `plan` shows the records it would
  remove or undelete before anything is written, with the original's SHA-256, the other copies of the plugin, and
  "ITMs are often harmless: your choice". `apply` writes the cleaned copy (same file name) and a manifest
  (`concord-itm.json`: original path and SHA-256, cleaned SHA-256, time, records) into a new mod folder
  `Concord - Cleaned <plugin>`; MO2's lists are never written. `check` says when the original changed (STALE) or is
  gone, when another mod's copy wins above the cleaned one (SHADOWED), when another mod's copy came to sit between the
  original and the cleaned one (IN BETWEEN: the cleaned copy hides it), and when the folder is not enabled;
  -> `state\itm-check.md`, exit 2 when something needs a look. `undo` moves the folder into `backups\itm`. xEdit is
  found through `--xedit`, `CONCORD_XEDIT`, an `xedit` entry in tools.json, MO2's own program list, or Concord's
  tools folder. `apply` / `undo` take the workspace lock; `status` / `plan` / `check` do not.
- **MCP, all of 0.2.1 under 33,000**: with Fix it, Concord's own MO2 changes and ESLifier in, tools/list was 34,254
  characters; now 32,825. A group's description names each command without its sub-actions (the action enum already
  lists them, e.g. "ledger show"), `concord_scan action="eslifier ..."` takes its options as `args`
  (`--no-save`, `--save S`, `--eslifier D`, `--output D`) instead of four arguments, and a few texts every group
  repeats are shorter. A core test now checks the 33,000 too.
- **.NET inside the one download**: `publish.ps1 -Package` publishes concord.exe and ConcordDesktop.exe
  `--self-contained true -r win-x64` into one `Concord\` folder, so the .NET files are there once (about 50 MB zipped,
  130 MB unpacked). Concord uses only this copy: a missing, older or newer .NET on the PC does not matter. .NET's own
  licence and notices are in `licenses\dotnet\`. `-NoRuntime` writes the small package that needs the .NET 10 Desktop
  Runtime (`release\small\Concord-<version>.zip`); it is not a second download. `-Runtime` takes win-x86 and win-arm64
  too, not tried. dist\ stays the build that runs on the PC's own .NET. `-DryRun` prints the dotnet publish command
  lines and the zip path and builds, copies and removes nothing. Tests: PublishScriptTests (2).

### Small fixes carried over from the 0.2.0 reviews

- **Who needs this mod**: when Nexus lists more mods than one question reads (1,000), Patch search says so in plain
  words and offers "Ask for up to 5,000", which takes about five minutes.
- **Patch search** is no longer wider than the window when it shows a long command.
- **Settings**: a choice put back to its default while the settings file could not be read is kept, and a damaged file
  that another program holds is reported in words.
- **AI apps (MCP)**: `concord catalog names --out` and `concord author ... --out` write inside the workspace only. The
  command line still takes any folder.
- **Updates**: Concord no longer waits after the last failed try to reach a page.

### Dark faces

- **`concord darkface status | explain NPC | plan | apply | undo`**: hccheck's face findings worked out against the list
  as it is now. Per NPC: editor id, form id and defining master; the plugin that wins its record and the MO2 mod that
  ships that plugin; the mod that wins its FaceGeom head mesh and its FaceTint (loose, or which archive in which mod);
  whether the record winner's own face files lose to another mod's (the plugin-vs-asset mismatch); whether the winners
  moved since hccheck ran. Each kind (split bake, stale bake, no bake, missing mesh, missing tint, face files for a
  plugin not loaded; benign ones with `--all`) gets its own diagnosis and fix in plain words: the pair a copy fixes
  (the record winner's own pair first, else the highest mod with both), whether moving mods in MO2 can do the same (not
  when the pair is inside an archive), forward the face or re-bake in the Creation Kit, reinstall the mod with the half
  that is there. `explain` takes a form id, `Plugin.esp|01328D`, a bare hex id or an editor id; an NPC hccheck listed
  nothing for gets Concord's own look (record winner from the plugins, the two files' winners). `--json` on status,
  explain and plan.
- **The override mod** (`Concord - FaceGen Fixes`, or `--mod NAME`): `plan` previews which pairs go in
  (state\darkface\plan.md / .json) and writes nothing else; `apply` writes exactly that preview (refused without one,
  or when a source or the folder changed since), copying both halves of each pair from one mod (loose files, or read
  out of the archive), each file read back; another mod's files are only ever read. A file in the override folder
  Concord did not write blocks its pair and is left alone; Concord's own earlier copy is backed up before it is
  replaced. Every apply is journalled (state\darkface\journal); `undo` takes the last one back and leaves any file
  changed since. Never into a mod folder Concord did not make. MO2's modlist is not edited: enable the new mod.
- status, explain and plan run without the workspace lock; apply and undo take it. Command line only (no MCP action:
  tools/list is unchanged). Tests: DarkFaceTests (9).

### In the window: since it last worked, plugin slots, dark faces, ITM copies

- **History, Since it last worked**: a card above the changes: where Concord counts from (the last crash-free play
  session, or your newest good mark), then the net change since: mods and plugins added, removed, moved, switched on
  or off; installs and settings; crashes since, a kind never seen before marked new; files put back as before left
  out. Refresh reads it again (`ledger since-good --json`); **Mark current state as good** asks first, then runs
  `ledger mark-good [--note]` with the confirm dialog's one-time token.
- **Maintenance** (a new screen, shown when concord.exe names `eslifier-slots`, `darkface` and `itm-json`):
  - Plugin slots (ESLifier): full slots of 254 and light ones of 4,096 with bars, how tight it is, how many plugins
    ESLifier can flag as they are and how many only by renumbering (with the save warning), and the after-check of
    ESLifier's output (`eslifier slots`, `eslifier find`, `eslifier check`; all reads, ESLifier does the work).
  - Dark faces (FaceGen): NPCs by kind, the first findings with the fix in words, Preview the fix (`darkface plan
    --json`) and, from that preview, Write the fix (`darkface apply`); Undo the last fix (`darkface undo`). Both writes
    ask first and need the token.
  - ITM cleaning (override copies): the cleaned copies with stale, shadowed or not-enabled ones flagged, "ITMs are
    often harmless: your choice", Preview a clean of a named plugin (`itm plan PLUGIN`, a scratch copy) and Undo
    (`itm undo PLUGIN`, asks first, token). The clean itself (`itm apply`) stays on the command line.
- **`concord itm status|check --json`**: the cleaned copies as JSON on stdout, and kept in `state\itm-check.json`.
  `concord capabilities` names `ledger-since-good`, `eslifier-slots`, `darkface` and `itm-json`.
- **The window's command rules**: `ledger mark-good` is now a write (it needed no token before); `eslifier slots |
  find | check`, `itm status | check | plan` and `darkface status | explain | plan` run without one; `darkface apply
  | undo` and `itm undo` only with the token. These commands run only in the shapes the cards send: another
  subcommand (`itm apply`, `eslifier open`), an option the window has no use for, or a path (`--dir`, `--my-games`,
  `--eslifier`, `--output`, `--xedit`, a plugin or mod name with a folder in it) is refused before anything starts.

### In the window: navmesh, crash fixes, the health fix plan, the cell bisect

- **Navmesh** (a new screen, shown when concord.exe names `navmesh`; the page brought onto this
  version): the navmesh score out of 100 in a word, the worst places with whose navmesh wins there and what a
  re-bake would touch, and the bake pre-flight (`navmesh check`, `navmesh preflight CELLS`). New beside them:
  **Long-distance routes (NVPP)**: how many of the game's preferred routes cross broken ground, and the last route
  plan (`navmesh plan nvpp`: hubs moved off ground that is gone, routes no longer reachable, the plan's own check).
  All reads. Writing the NAVI patch (`navmesh nvpp patch`) stays on the command line.
- **Fix it, Crash fixes: did it come back?** (shown when concord.exe names `crash-loop-json`): each tracked crash fix
  with its verdict in words (resolved, came back, not known yet), clean runs since, when it came back, other crashes
  apart. **Did it come back?** runs `crash loop verify --json`; **I played without a crash** asks first, then runs
  `crash loop checkin` with the token. Tracking a fix (`crash loop track`) stays on the command line.
- **Fix it, Health fix plan** (shown when concord.exe names `health-plan-json`): `state\health-plan.json` as a list,
  Critical, then Warning, then Advisory, each with its next step as a plain command, the apply you run after the
  preview, its safety (only reads, copies into Concord's folder, preview first, outside Concord), its undo, and the
  checks to run first. **Make the plan again** runs `health plan --json`.
- **Run a test, Cell bisect** (shown when concord.exe names `bisect-cell-json`): the place that crashes, the round
  out of about how many, the plugins on and off this round, the ones still suspected, the ones cleared, and the
  plugin to blame once found (`bisect cell status --json`). Each round's switching and verdict stay on the command line.
- **The window's command rules**: `ledger repair` is now a write (it appends correcting entries; it needed no token
  before), `ledger repair --dry-run` stays a read; `concord ledger repair` also takes the workspace lock now unless
  `--dry-run`. `navmesh check | show | list | why | diff | preflight | plan nvpp` and `navmesh nvpp check | verify`
  are reads, any other navmesh action counts as a write, and `navmesh nvpp patch` is refused. `crash loop status |
  plan | verify`, `health plan` and `bisect cell status` (each with `--json`) are reads and run only in those shapes
  (`--sessions N` on verify): `--store`, `--dir`, `--state`, `--my-games` or a crash log path are refused. `crash loop
  checkin` needs the token; `crash loop track` and `bisect cell init | next | record | abort` are refused (they were
  checks before: they write the bisect's state file, or a file anywhere through `--state` / `--emit-devbench`).
  `concord capabilities` names `navmesh`, `crash-loop-json`, `health-plan-json` and `bisect-cell-json`.

### From nicktheduke's Sloppy xEdit Utility Package (methods rebuilt; used as its page allows, with credit)

- **`concord xfix missing-assets`**: records whose winner points at a mesh that does not exist, meshes that point at
  missing textures (texture sets and effect shaders read from the NIF), texture sets with missing textures, NPCs with
  a FaceGen race and no head mesh or face tint; each row BROKEN (something points at the record) or UNUSED. Report only.
- **`concord xfix stacked-duplicates`**: objects two mods placed at the same spot; keeps the later copy unless only the
  other one is load-bearing, leaves enable-parent pairs and two load-bearing copies alone and says who points at a
  copy. `--plan` writes the houseCARL edits that set Initially Disabled on the losing copies; `--apply` hands them to
  houseCARL (a new plugin in a new mod folder; `--dry-run` checks and writes nothing).
- **`concord xfix invalid-keywords`**: blank, missing and wrong-type keyword entries on the winning weapons, armor,
  ammo, misc items, potions, ingredients, books, scrolls, keys, soul gems, apparatus and NPCs; `--plan` / `--apply`
  remove them in an override, as Duke's script does.
- All three read the plugin files themselves (no xEdit, no houseCARL for the read), write Duke's CSV columns and log
  lines next to report.md, and leave a generator's output (DynDOLOD, Occlusion, Synthesis...) unpatched.
- **`concord xfix npc-gear-duplicates`**: two things in one equipment slot (two cuirasses, two bows, two hoods) in the
  winning NPC inventories, default outfits and the "Use All" leveled lists NPCs draw from, death items included; keeps
  the entry the latest-loaded mod added unless the other covers more slots (no gear is lost), sets worn counts to 1 and
  ammo stacks to 20; one-handers, work tools, template-inventory NPCs and the player are left alone, as Duke's script
  does. `--plan` / `--apply` write the removals and counts through houseCARL.
- **Checked against Duke's own runs** (a real list, logs of 17 Nov): three fixes. A FormID whose master index is past the
  plugin's own slot now names the plugin itself, as the game and xEdit read it (it was dropped, so an outfit lost an
  item). In a pick-one leveled list, a misc item or potion now counts as filling no slot (it was skipped, so a list
  of rings and trophies looked like it always gave a ring). A landscape's height data no longer counts as pointing at
  a placed object (it turned round which stacked copy was kept).

### From Rob's Bug Fixes - Our xEdit Scripts by robertgk2017, research with Kojak (the rule, no code)

- **`concord xfix z-range`**: placed objects and navmesh vertices outside z -30,000 to +30,000, and deleted navmeshes
  that still win. `--plan` / `--apply` move placed objects below the band to z -30,000 (Rob's script 3); objects above
  the band and navmeshes are reported only (navmesh vertices go through Navmesh Doctor's writer).

### Crash loop

- **`concord crash loop status | plan | track | verify | checkin`**: crash -> named cause -> fix plan ->
  "did it come back". `plan` reads a crash log (default: the newest in the SKSE log folder, `--dir`) into a signature
  (exception + module + offset without leading zeros, plus the Address Library id for the game, so a moved offset on
  another game build is still the same crash) and names the cause: a known fix made for it (rules\knownfixes.json;
  installed already: check that it loads), a mod's own DLL (update or disable it in an `mo2 begin` / `end` window), the
  game's code with plugins near the crash, or a manual review; each plan has its steps, what changes and how to undo it.
  Concord changes nothing itself. `track` records the fix the user applied (from `--crash-log`, or `--signature` and
  `--cause`) in the workspace's decisions\crash-loop.json (`--store FILE` for another); a newer fix for the same crash
  supersedes an open one. `verify` reads the crash logs written since each fix: the same signature again is Recurred
  (exit 2), N clean runs (`--sessions N`, default 1: crash-free game launches of the profile in MO2's usvfs logs, or a
  `checkin` after a clean session) is Resolved, else PendingVerification. A crash with another signature is named beside
  the fix and never counted against it; the fix's own crash log, or a copy of it, is not a new crash. Plain lines
  ("Fix for X — did it come back? No (2 clean runs since fix)") or `--json`.
- Crash logs: the Address Library id ("-> 13663+0x1F") on the crash's frame is read wherever Crash Logger writes it on
  the line, also after the instruction and its "| Symbol" (it was read only right after module+offset, so those crashes
  had no id and a moved offset on another game build was not matched to the same crash). Tests: CrashLogFrameTests (2).

### Cell bisect

- **`concord bisect cell init | next | record | status | abort`**: one cell crashes and several plugins touch it.
  Binary-searches the candidates round by round with the pinned plugins always on and every master an active plugin needs
  kept on (an uneven split says why), until one culprit, a conflict (plugins that crash only together: neither half alone),
  or a group the masters tie together is left. An all-on round first (not reproduced: stop) and an all-off round (crashes
  anyway: the cause is outside the candidates); a final rerun of the culprit set catches a flaky crash, and
  `--clean-repeats N` asks a clean result N times. `next --emit-devbench FILE` writes the round as a DevBench scenario
  (go to the cell with coc / cow, wait the soak, ask the game). State in `bisect\cell.json` in the workspace's state
  folder or `--state FILE`; `--json` everywhere. Core: `CellBisect` with an injectable `ICellBisectRunner`, so a person
  stepping through and an automated runner share one state machine. It never starts the game or changes the MO2 profile.

### Navmesh: per-cell stamps for the generator, and an out-of-date patch

- **`concord navmesh cells [--force] [--exclude A.esp;B.esp] [--json]`**: one stamp for every exterior cell
  (worldspace + grid) and interior cell, written to `state\navmesh-cells.json`. It covers the winning CELL, LAND and
  NAVM, the placed REFR / ACHR, their bases' collision fields and the winning model files. Each cell also lists which
  plugins and archives contributed. A plugin is read again only when its size or time changed (`cache\navcells\`): on a
  3,768-plugin list the stamps take 2.3 s when nothing changed (9 to 12 s on the first run). The file names the cells changed
  since the last run. Format: `docs\navmesh-cells.md`.
- **`concord navmesh status [--json]`**: a generated navmesh patch carries a sidecar `<stem>.navstamp.json` next to it
  with the stamps it was baked from. Status compares those with today's stamps, names the cells out of date and the mods
  that changed them, and writes `state\navmesh\patch-status.json`. It exits 1 when a patch is out of date. The health plan's fix
  `navmesh-patch-stale` and the Maintenance page's "Navmesh patch" part say "your navmesh patch is out of date for N
  cells (mod X changed them)". MCP: `concord_scan action="navmesh cells" | "navmesh status"`. Capability
  `navmesh-stamps`.

### Navmesh Doctor: the NAVI / NVPP patch

- **`concord navmesh nvpp check --plugins "A.esm,B.esp,..." [--json]`**: the NAVI record (NVER, NVMI navmesh info,
  NVPP preferred pathing) across the plugins named, in load order, read straight from the files (no houseCARL, no
  workspace). Finds a winning navmesh with no NVMI, NVMI for a deleted or missing navmesh, duplicate NVMI in one
  plugin, an NVMI placing its navmesh in another worldspace / cell than the navmesh says, merged / preferred
  neighbours that are gone, NVPP hubs and paths through gone navmeshes, and an NVER other than 12. A navmesh whose
  plugin was not named is "unverified" and kept, never called stale. Exit 0 clean, 2 defects found.
- **`concord navmesh nvpp patch --plugins ... --out PATCH.esp [--dry-run] [--esl] [--json]`**: one new override
  plugin: TES4 with only the masters its FormIDs need, GRUP NAVI with the NAVI record (NVER 12, every winning NVMI
  once, gone neighbours dropped, a wrong cell taken from the navmesh, NVMI rebuilt for a navmesh that has none, NVPP
  with dead hubs dropped and renumbered and broken paths rerouted over the live navmeshes' portal graph). A preview
  in plain words first; `--dry-run` writes nothing; never written over an existing file, an input or a load-order
  plugin's name; verified from disk after writing. `--esl` (or an .esl name) sets the light flag: the patch adds no
  records of its own.
- **`concord navmesh nvpp verify --patch PATCH.esp [--plugins ...] [--json]`**: the round trip: TES4 and its HEDR
  record count, every group and record size, subrecord framing byte for byte (XXXX for fields over 64 KB), NVER, every
  NVMI and the NVPP re-encoding to the same bytes, no duplicate NVMI, no FormID into the patch itself; with
  `--plugins`, no reference to a deleted or missing navmesh and every winning navmesh accounted for. Exit 0 / 1.
- Core: `Concord.Core.Navmesh.NaviPatch` (NaviBinary, NaviModel, NaviPlugin, NvppPatch, NaviVerifier), its own
  namespace beside the navmesh doctor's types; the NVMI / NVPP layouts are the doctor's (concord-nav NavData).
- Tests: 13 in NvppPatchTests on synthetic SE plugins written byte by byte.

### From Duke's Relevel Gear (material tables from UESP)

- **`concord xfix relevel --opt-in-relevel`** (opt-in only): Duke's Relevel Gear 1.0 on Concord's plugin reader. Sets the
  level of each weapon and armor entry in the winning leveled lists to its material's UESP tier (Iron / Hide 1,
  Steel 10, Dwarven 25, Elven 30, Glass 60, Ebony 65, Daedric / Dragonscale 75...), sub-list entries to the lowest level
  inside (8 lists deep), and optionally weight, value, damage and armor rating to the UESP values. Duke's options:
  `--scale`, `--round-up`, `--enchanted-offset`, `--no-stats`, `--include-use-all`, `--include-tiered`, `--skip-lists`,
  `--boss-words`, `--sublist-depth`, `--ledger`, `--no-halt` / `--halt-on-no-material`. Unknown materials stop the run
  with a "Needs Classification" list. A preview by default; `--write-plan` adds the houseCARL manifest for a new patch.
  It changes game balance, so without `--opt-in-relevel` it refuses and says why. Sloppy xEdit Loot Patcher does the
  same job another way: use one, not both.

### Undelete and Disable References (xEdit's Quick Auto Clean feature, read side)

- **`concord xfix udr`**: deleted placed objects (REFR, ACHR, PGRE, PMIS, PHZD, PARW, PBAR, PBEA, PCON, PFLA) whose deleted
  version wins, with the plugin, cell and worldspace: "N deleted refs (UDRs) across M plugins; K deleted NAVMs flagged
  for Navmesh Doctor". `--plan` adds the safe override plan (restore from the last version that is not deleted, set
  Initially Disabled, clear the Enable Parent, z to -30,000) for a new Concord plugin; no plugin is edited. Deleted
  navmeshes are listed apart for Navmesh Doctor. Both ports take `--plugins A;B` (no workspace needed) and `--json`.
- **`concord xfix udr --plugins A,B,... --out PATCH.esp [--dry-run] [--esl] [--json]`**: writes the UDR override
  plugin itself, in pure C# (no houseCARL, no xEdit): each planned ref restored from its last version that is not
  deleted, Deleted (0x20) cleared, Initially Disabled (0x800) set, its base object (NAME) and scale kept, z moved to
  -30,000 with x, y and rotation kept. The rest of the ref (Enable Parent, links, scripts) is left out, and the
  preview lists what was left out per ref. Each parent cell (and worldspace) is copied unchanged from its winning
  version, with its FormIDs moved onto the patch's own master list, in the proper CELL / WRLD block groups. Deleted
  navmeshes are never written; they stay with Navmesh Doctor. The patch has only overrides, so it can take the ESL
  flag (`--esl`, or an `.esl` name). Like the NAVI patch, it is written only to a new file: never over an input, a
  load-order name or an existing file. `--dry-run` writes nothing and lists the records and masters it would
  write. After writing, the patch is read back from disk and checked.
- **`concord xfix udr verify --patch PATCH.esp [--json]`**: the round trip on its own. It checks the TES4 header (HEDR
  record count, each master with its DATA) and every group, record and subrecord size, byte for byte, plus the group
  nesting. It also checks that no record is marked Deleted, that there is no NAVM and no record of the patch's own,
  and that every ref is Initially Disabled with its NAME and z at -30,000. Exit 1 when it does not verify.

### The xEdit ports write their own patches

- **`concord xfix stacked | keywords | gear | zrange [--plugins A;B] --out PATCH.esp [--dry-run] [--esl] [--json]`** and
  **`concord xfix relevel --opt-in-relevel ... --out PATCH.esp`**: Stacked Duplicates, Clean Invalid Keywords, NPC Gear
  Duplicates, Z-Range and Relevel Gear now write their planned edits as a new override plugin, in pure C#, with no
  houseCARL and no xEdit. Before this they could only write a houseCARL manifest (`--plan`) or hand it to houseCARL
  (`--apply`). The edits are exactly the ones in the port's manifest, applied to a full copy of each record's winning
  version: every field is kept, and its FormIDs are moved onto the patch's own master list. Placed objects go inside a
  copy of their parent cell (and worldspace), as in the UDR patch.
- A record is left out, with the reason in the preview, when Concord cannot copy it safely: it has a field whose layout
  Concord does not know (it may hold FormIDs), its names are string ids of a localized plugin, or the edit no longer fits
  the winner. Such records stay with `--apply`.
- **Stacked Duplicates** keeps its rule in the written patch: a ref that a script, link or quest needs is never disabled.
  The preview lists the refs left alone for that reason, with each reason. The writer also checks each copy once more
  (Editor ID, scripts, map marker, teleport, linked refs, location ref type, activate parents, navmesh door link, enable
  parent).
- **Relevel Gear** still refuses without `--opt-in-relevel`, and without an explicit `--out PATCH.esp` it stays a preview.
- **Same safety as the UDR patch**: the preview comes first, in plain words. The output goes only to a new file: never
  over an input, a load-order name or an existing file. `--dry-run` writes nothing. `--esl` (or an `.esl` name) sets
  the light flag. `--apply` and `--out PATCH.esp` cannot be combined.
- **Checked after writing**: the patch is read back from disk. The header, the masters and every size are checked byte
  for byte, and each record must be exactly the planned one, with none more and none missing. Compared with the
  winning version on disk, only the fields the planned edits touch may differ. Exit 1 when it does not verify.
- **The window's card**: the `--json` keys of the xEdit Checks card are unchanged. A Concord-written patch adds
  `patchWrite` (preview, records, skipped, protected, masters, verify), and `written` is true once the file is written.
  The four ports also take `--plugins` (no workspace; report files only when `--out` names a folder).
- Tests: XfixApplyWriterTests (12) cover the following, on synthetic plugins:
  - For each port: plan, write, verify, and with the patch loaded nothing is left to fix.
  - Dry runs, refusals of an input or an existing file, and the verifier catching corruption and unplanned edits.
  - Relevel without its opt-in, and protected refs in Stacked Duplicates.

### Navmesh doctor and bake pre-flight (command line)

- **`concord navmesh check`**: the navmesh doctor (every active plugin's navmesh read by Concord itself, no houseCARL):
  portals, unlinked seams, the game's navmesh list, door links, overlapping navmeshes with who sank them and who brought
  them back, islands, the long-distance routes and travel spots; the base game's own findings are left out. A score out
  of 100, and when the base game cannot be read the check still finishes and says so.
- **`concord navmesh show [--json]`**: the last check in plain words: the worst places, whose navmesh wins there and
  what a re-bake of that place would touch. Also `navmesh list | why PLACE | diff | plan nvpp`.
- **`concord navmesh preflight CELLS`**: before a navmesh bake, which outdoor cells the generator would refuse or fail
  on, and why (enable/disable portals, doors, broken or doubled neighbour borders, earlier bake reports with
  `--reports`), so the bake can leave them out up front.
- Command line only for now: no MCP action (tools/list stays at 32,825 characters) and no Desktop page yet.
- Design note for driving a bake from Concord later: `docs/navmesh-bake-driver.md`.
- One `concord navmesh` command: the doctor, `preflight` and `plan nvpp` sit beside `navmesh nvpp check | patch | verify`
  (the NAVI / NVPP patch, no workspace needed); `concord help navmesh` lists both.
- **`concord eslifier slots | find | check --json`**: each answers with one JSON object on stdout (snake_case, the same
  shape as its state file; `find` gives `found`, `exe`, `data_dir`, `output_dir`, `output_mod` and the settings checks
  as `{ok, line}`); notes stay on stderr. The state files are written as before, the exit codes are the same (`find`
  2 when ESLifier is not found, `check` 2 when something is missing) and the plain output did not change.
- **`concord health plan | fix --stale-days N`**: a check's note older than N days is named stale (default 7). N is a
  whole number of 1 or more; anything else fails with the option and the value named, and no plan is written.
- **`concord bisect cell init --data-dir DIR[;DIR2]`**: each candidate's and pinned plugin's masters are read from its
  own TES4 header (MAST), the file looked up in the folders in order, so `--masters` is optional. Only masters in the
  list are kept. A plugin not found or with an unreadable header is named in the notes. `--masters` still works on its
  own, and with `--data-dir` it adds to what the headers say (a header's master cannot be dropped by hand).
- **README**: a short "New in 0.2.1" overview of the new command-line parts.

### Navmesh Doctor: the z band and a weighted NVPP reroute

- **Z check in `concord navmesh check`**: every winning navmesh with a vertex below -30,000 or above +30,000 (Rob's z-range
  rule, the band `concord xfix z-range` uses; exactly -30,000 is inside) is a `Z.out_of_band` finding with its FormID,
  winning plugin, lowest and highest z, and how many of its vertices are outside. A live navmesh is "bad", one a plugin
  sank on purpose (retired) is "minor"; base-game ones are netted out like every other check. `navmesh show` lists them
  (report.json `z_band`), `navmesh list Z` lists every one. Report only: moving vertices is a re-bake.
- **Health fix plan**: once `navmesh check` has run, its new z-band and NVPP findings (dead hubs, broken or out-of-date
  routes) become one read-only fix, `navmesh-doctor` (a warning; advisory when only sunk-on-purpose navmeshes are out of
  band), pointing at `concord navmesh show`, `navmesh list Z | P` and `concord navmesh nvpp check / patch --dry-run`. A
  workspace that never ran the doctor gets no new gap.
- **`navmesh nvpp patch` reroutes by weight**: a broken preferred path is now rerouted with the doctor's own weighted
  Dijkstra (`NavPlan.ShortestPath` and `NavPlan.HopCost`, shared by `navmesh plan nvpp`) instead of the fewest-hops
  search: distance between navmesh centres, NVMI preferred merges at half cost, hops without portals both ways at double
  cost. It still cuts a path to a direct hop only when no live route exists; the preview's rerouted / direct-hop counts
  and the verify round trip are unchanged.
- Tests: 4 in NavmeshTests (z band in / out, sunk vs raised, inherited, scan state to the health plan), 1 in
  HealthFixesTests, 2 in NvppPatchTests (weighted route beats the fewest hops; direct-hop fallback).

### Wave 5 merge follow-ups (concord_next_merge4)

- **Maintenance, Plugin slots card**: Count the slots, Check ESLifier's output and Where is ESLifier? run
  `eslifier slots | check | find --json` and draw the JSON on stdout (the newer of it and the state file); when stdout is
  empty or not JSON (a concord.exe before 0.2.1) the card reads state\eslifier-slots.json / eslifier-check.json and find
  shows its plain text, as before.
- **Navmesh score**: live navmeshes outside the z band (`Z.out_of_band`) have a bucket of their own, "navmeshes outside the
  z band (-30,000 to +30,000)" (up to 10 points, half at ~5), instead of counting as broken links. The five buckets add up
  to 100; a navmesh a mod sank on purpose still costs nothing.
- **The window's command rules**: `bisect --good A --bad B --symptom cell` compares two sessions (a read) and is no longer
  refused as `bisect cell`: like the command line, the window takes a cell bisect only from the first word after bisect,
  and the value of --good / --bad / --symptom is never a subcommand. `bisect cell ...` keeps its strict rules, now in any
  case (`bisect CELL init` needs a token and is refused, as `bisect cell init` is).
- Tests: 15 in pages.test.js (the --json card and its fallbacks), 1 in NavmeshTests (the z bucket), 1 in PolicyTests
  (--symptom cell).

### In the window: xEdit Checks (xfix) on Maintenance

- **Maintenance, xEdit Checks (xfix) card** (shown when concord.exe names `xfix-json`): a picker for the six read-only
  checks, Missing Assets, Stacked Duplicates, Invalid Keywords, NPC Gear Duplicates, Z-Range and Deleted Refs (UDR). Run
  the check runs `xfix KEY --json` as a tracked read and draws the finding count, the counts in plain words, the first
  findings and a Full report button; Preview the patch (all but Missing Assets) runs `xfix KEY --plan --json` and names the
  patch plugin the plan would make, with nothing written. The card says that override patches are previewed first and
  applied on the command line (`concord xfix KEY --apply`), and that Relevel Gear is opt-in on the command line only.
- **The window's command rules**: `xfix assets | stacked | keywords | gear | zrange | udr [--plan] [--json]` are reads, word
  for word (Missing Assets takes no --plan). `xfix ... --apply` (any case, anywhere) and `xfix relevel` /
  `--opt-in-relevel` are refused: they stay on the command line. Everything else of xfix (the long names, --out, --plugins,
  --dry-run, tuning options, a second word) is refused too.
- **CLI**: `xfix assets | stacked | keywords | gear | zrange` are short names for missing-assets, stacked-duplicates,
  invalid-keywords, npc-gear-duplicates and z-range. With `--json` those five print one object on stdout (port, title,
  summary, counts, findings, the first 20 items, more, report, plan, edits, patches, originalsEdited, written) and their
  plain lines on stderr; `xfix udr --json` adds the same keys to its own. New capability `xfix-json`. The MCP tools are
  unchanged.
- Tests: 112 in pages.test.js (the card, each check, each preview, nothing found, an older concord.exe, the capability),
  3 in PolicyTests (reads, apply / relevel refused, other shapes refused), 1 in XfixTests (short names and --json), 5
  assertions in XfixExtraTests (udr's window keys).
- **Merged with the UDR writer** (concord-next): the card's Deleted Refs (UDR) note now says the override patch is
  previewed here (the plan / dry run) and written on the command line with `concord xfix udr --out <patch.esp>`, checked
  with `concord xfix udr verify --patch <patch.esp>`; the window still only runs `xfix udr [--plan] --json`.
  `xfix udr --out PATCH.esp --json` carries the same window keys (written is true once the plugin is on disk; its
  verify is under patchWrite), next to its patchWrite object. `xfix udr --out DIR` still writes the report folder.

### Object-level Cell Bisect

- **`concord bisect objects CELL --start | --good | --bad | --stop | --status`**: Duke's Cell Bisect. One cell freezes
  or breaks: its placed objects are halved round by round to the one that does it. The candidates are the cell's
  winning placed refs (REFR, ACHR, PGRE, PMIS, PARW, PBEA, PFLA, PCON, PBAR, PHZD) that are not deleted and not
  already Initially Disabled, sorted by load-order FormID as Duke sorts them, so both name the same object in the same
  number of rounds (ceil(log2 n): 10-14 for 1,000-16,000 objects). CELL is a FormID (`0001A26F`), an id
  (`01A26F:Skyrim.esm`), an interior's editor ID or `WORLD:X,Y`. A baseline round first (every object on): if the
  problem does not show, the hunt stops as inconclusive. Each step says it in plain words ("Round 3: 64 of 128
  objects off; answer good or bad"); `--json` for the window and scripts. `--stop` ends the hunt and lists what to
  roll back by hand. When the hunt ends on an enable-parent marker (or a ref other refs are enabled through), Duke's
  note says the trouble may be one of its children. State: `--state FILE`, default
  `state\bisect\objects\<cell>\state.json` in the workspace; a `--state` file that is not a hunt is never overwritten.
- **The round plugin**: `--out FILE.esp|DIR [--replace] [--esl]` writes `Concord - Cell Bisect.esp` for the pending
  round: an override of each object switched off (EDID, NAME, XSCL and DATA kept, Initially Disabled set, position
  unchanged; its own enable parent left out so the flag decides) inside a copy of the winning cell (and worldspace),
  with only the masters it names and an exact HEDR count, verified in memory and again from disk (every size byte for
  byte, exactly this round's objects, each flagged). It is never an input plugin, never a plugin's name; an existing
  file is replaced only with `--replace` and only when it is a round plugin Concord wrote. Concord never installs it
  and never touches the MO2 profile or plugins.txt: the output says so. `concord bisect cell` (the plugin-level
  bisect) is unchanged.
- **The window refuses it**: every `bisect objects` line (any case, also after a leading option) needs the command line,
  `--status` included, since each step saves its state file again and `--out` writes a plugin anywhere. `bisect --good A
  --bad B` and `bisect cell status` run as before (Desktop PolicyTests.ObjectBisectIsRefusedInEveryShape).

### Override writers keep each record's form version

- **Checked with Mutagen**: every plugin the pure-C# writers make (`xfix udr`, `udr --esl`, `stacked`, `keywords`,
  `gear`, `zrange`, `relevel --opt-in-relevel` and the `bisect objects` round plugin) was read back with Mutagen, a
  separate Skyrim SE parser, and compared field by field with its source records. Every field, FormID, flag, master
  list, HEDR count and group nesting matched, except one thing: each copied record was stamped form version 44.
- **Fixed**: a copied record (and its parent cell or worldspace) now keeps its source's form version and the 16 bits
  after it. An Oldrim-era record (43 or lower) keeps saying which layout its data is in; the game and Mutagen read
  some fields (BOD2 for one) by it. The TES4 header Concord writes stays 44. New tests WriterFormVersionTests.

### Safer writing, from the last review before 0.2.1

- **Settings files keep their letters.** Redo lost edits, the delivery, a plugin update and `settings set` write a file
  back in the encoding it had. A file in an old code page is left alone when the new value has letters Concord cannot
  place in it, with a message.
- **A write that stops half way is taken back, or can be undone.** This covers redo, plugin update, recipes, dark faces,
  cleaned copies, `bridge install`, `chronicle install`, `--resync` and a new profile. An undo that meets a file in use
  says so and can be run again.
- **Cleaned copies**: `itm apply` refuses a copy that was edited after the preview was made.
- **Recipes**: two mods whose names give the same file name get a file each.
- **Hotkeys**: a written key that another mod's file wins over is named in the list, with that mod.
- **xEdit script patches** (`xfix write`): they are light plugins now, so they take no full plugin slot. Rooms and worlds
  with translated names keep their name. A record that the active patch of another script changes is left out and named,
  so the second patch does not take back the first.
- **Turning on a full plugin** says when it takes the last of the 254 slots, or one too many.
- **`patch-test --out`** refuses to write over the file it reads.

### Small fixes left over from the 0.2.0 review

- **Tool folders on a drive without a Recycle Bin**: `tools install --update` and `tools remove` keep the old folder
  beside the new one as `<name>.kept-<time>` and say so. Before, Windows deleted it for good while Concord said it was in
  the Recycle Bin.
- **A damaged `tools.json`** is moved to `tools.json.broken` and Concord says so. Before, the next write replaced it and
  every remembered tool path was lost.
- **`chronicle compact put` and the mirror search** find the Chronicle in the folder the installer made
  (`houseCARL - Concord Chronicle`), not only in `Concord Chronicle`.
- **Codex files not saved as UTF-8** (AGENTS.md, config.toml) are left alone, with a message that says how to save them.
- **`mo2 rollback` run twice** after one that stopped half way keeps your own lists from before the first try.
- **`mo2 lock=`** takes only a lock file Concord knows, so an AI app cannot name another program's lock.
- **The delivery mod `Concord - <profile>`** has a marker in its meta.ini. Concord refuses to replace a mod of that name
  it did not make. The new one is built beside the old one and then swapped in, so a copy that stops half way leaves the
  old one whole.
- **Internet set to Never during a Nexus run** stops the questions still to come. Answers that came are kept. A page not
  asked, in any offline run, is no longer listed as "page not found".
- **WebView2** (it draws the window): its SmartScreen checks and crash uploads are off. README, Privacy, says what it
  can still send to Microsoft.
- **A shortcut another program holds open**, dropped on the window, gives a normal message instead of an error.

### Fixes from the last review before 0.2.1

- **Undo is whole or not at all.** Undo of a patch, a link fix, hotkeys, a cleaned copy or a batch install moves the
  complete folder, also to another drive, or leaves it where it is and says which file is open. You can run it again. The
  mod is turned off only after the move.
- **Batch install** (`mo2 queue`): after a stop in the middle, rollback also knows the folder MO2 was still installing.
  It stops before the next archive when the game starts, and the preview refuses an archive outside MO2's downloads.
- **AI apps**: `out` stays inside Concord's folder and never replaces a file. A writing command needs your yes in any
  spelling, capitals too.
- **Two windows**: the second one no longer puts back what the first one saved, such as Internet set to Never.
- **A missing master** counts on Home as something that needs you, with or without houseCARL.
- **MO2's lists** keep every byte except the mark that changes: names in another code page, and a missing last line break.
- **The write lock** goes to one program only, and a lock left behind says how to free it.
- **Clearer words**: a file that cannot be written is named, History names the mod you turned on or off, and the window
  no longer shows command lines where a button does the job. A damaged `hotkey-files.json` no longer stops the hotkeys.
- **README and the Welcome page** now say exactly what Concord writes, and when.

## 0.2.0 - 21 Dec 2026

### From SkySteward by Piranha91 (ported with permission; Piranha91 is co-author of these parts, GPL-3.0-only)

- **`concord catalog`**: Nexus pages kept on disk (per user, outside the workspace) with their whole file lists, old
  and removed files too, archive listings and what changed since; `status`, `where`, `page`, `add`, `refresh`,
  `import`, `history`, `search`, `names`. Nexus is asked only on `add` / `refresh`, never while Concord is offline.
- **`concord patches local | pool | fomod`**: the patch you already have: a plugin that masters both mods (active,
  installed but off, in another MO2 list), a never-installed download whose plugin would install now, an installer
  option the FOMOD recommends for your active plugins that you did not take. Candidates, not fixes; what was not
  searched is listed.
- **`concord patches search | candidates`**: a patch for two mods on the held Nexus pages, every call kept, and
  whether "no patch" may be said at all; one candidates record per pair joins those finds with the local ones.
- **`concord patches wham search-files | dependents`**: the Nexus archives holding a plugin of this exact filename and
  the pages that declare they need a mod (the method of WHAM nexus-api-tool by Cecell; see "Nexus lookups built in").
- **`concord patches age`, `patches review prepare | local | housecarl | collect`**: patches uploaded before the
  master upload you have, by the exact Nexus upload that holds each plugin; one pair then compared against the
  earlier master staged outside MO2, by Concord's own reader and field by field by houseCARL. Concord downloads
  nothing: it names the exact file to fetch (SkySteward's key-based download is not ported). `--history` reads
  Concord's own installation ledger.
- **`concord patches facts | track | plan | next | capture | import | compare | review | stash | order`**: patch
  tracking, adapted in SkySteward from the same author's HappyCRappy. What a tracked patch carries and every record it
  shares, kept as an observation; after an update or reorder, a new one compared with the last reviewed one. Only the
  user's review moves the baseline. HappyCRappy snapshots and LoadOrderStash files import as data. Concord's changes: houseCARL
  reads at depth 4, and storage-only header fields (version control, form version, the compression bit) are left out,
  so placed-reference positions are seen and copies that differ only in storage agree (representation
  houseCARL/everything/2; older snapshots stay apart as incomparable).
- **`concord author prepare | facts | verify`**: quote-checked author advice: an AI's reading of a mod page, every
  quote checked word for word against the saved page, order advice and clashes checked against the profile.
- **`concord installs show | gaps | choices | join | import-ric`** and **Concord Capture**, an optional MO2 plugin:
  installation history (each archive's hash, version, Nexus ids, install / merge / replace, FOMOD choices); join puts
  the installs into the change ledger. Remember Installation Choices saves can be imported.
- `concord tools` finds 7-Zip and WHAM. Skills: concord-mod-research gains the patch rows, the author advice section
  and the check for functionality already included in another mod (from SkySteward's mod-vetting skill); concord-update gains
  patch age and tracked patches.
- None of these has an MCP action yet except `patches local | pool | fomod`, `catalog`, `author` and the read-only
  `installs show | gaps | choices` (`concord_logs action=installs`); the rest are command line only until the MCP size
  decision.

### One download, houseCARL recommended, Performance mode for the AI

- **One download.** `Concord-<version>.zip` holds everything: the command line and MCP server (`concord.exe`), the
  Claude Code plugin and skills, the window (`ConcordDesktop.exe` with `README-Desktop.txt`). The optional Concord Companion is its own download
  (`ConcordCompanion-<version>.zip`), never inside it. There is no separate window zip any more. With "Window and AI app (both)", the window's setup ends with "You're set":
  from then on just ask your AI app; the window is there to look at things yourself. The window needs the .NET 10
  Desktop Runtime and WebView2; without them it says what is missing, and the AI side and the command line work.
  Concord Capture is still not in the download.
- **One `Concord` folder in the zip.** Everything sits in a `Concord` folder at the top of the zip: unzip it and
  drag that folder wherever you like. To update from 0.1.x, delete the old `plugin\` folder (and `companion\`) first,
  then copy the new folder's contents into the old one (README, Updating).
- **Double-clicking `concord.exe` opens the window.** It used to print its help into a console that closed at once.
  From a terminal, from an AI app and with any argument it is the command line as before.
- **houseCARL is recommended, not required.** The setup check no longer counts it as required, Get ready lists it
  under Recommended with what it adds and its page, and a part that needs it (the plugin check, MCM hotkeys, patch
  tracking's readings) says so in one line with the link. Without houseCARL, the Nexus facts come from Concord's own
  keyless request to Nexus (only very long file lists wait for houseCARL).
- **Performance mode**: when another tool (Process Lasso, for example) already keeps the game on the fast cores and
  the helpers on the slow ones, status, the window and the AI say it would change nothing, and `perf on` starts
  nothing. The AI can use Performance mode (`concord_ship action="perf ..."`, asking first for on, next game and off).
- `concord init`'s setup check lists each mod folder once (13.5 s -> about 1 s on 4,225 mods) and prints a line per
  step.
- The window puts a check's relative `--out` into the list's `state\` folder for every check.
- Upgrading: a houseCARL entry an earlier Concord added to Claude Code now counts as your own (Concord keeps no record
  of it from before 0.2.0), so Concord does not offer to remove it; `claude mcp remove --scope user housecarl` does.

### Cards that no longer say "fine" over a check that did not run

- **Add to Claude Code** names which list Claude Code's Concord will use when that can surprise: this PC's default list
  is another one, or this Mod Organizer has several lists (`status --json` gains `default_workspace` and `lists`).
- **A connect that ends without its change** (exit 2: `claude` gone between the dry run and the run, another entry
  there, a settings file edited or damaged) is said as "It did not work" with Concord's reason, never "Done."
- **Errors on Get ready and Settings** that Concord knows (busy, no list, houseCARL missing ...) are said in plain words;
  the command line's own line stays under Technical detail. When Settings could not check the AI apps or the tools, it
  says so instead of "No AI app found" or "Not found".
- **Cards over results that are missing**: Home no longer says "Nothing is checked yet" above cards that have results;
  the Plugin check is not a green Fine while houseCARL's check has not run, and its Missing masters tab says "not
  checked yet" until they are read; Crashes with only logs Concord could not read says "Could not read" and names them
  (not "No crash logs yet"); Patches you already have says "None found so far" when a place could not be read; Installs
  says "Gaps not checked" when the gap check failed, not "Up to date".

### Settings and links

- **Settings > Set file... / Clear** for houseCARL and ReSaver++ also run `concord tools set` / `tools forget`, so the
  command line and AI apps use the same file (`tools.json`) and the setup row says "Set by you" instead of "Not found". A
  folder without resaverpp-cli.exe is refused with the command line's words.
- **The SKSE, ffmpeg and 7-Zip links open**: skse.silverlock.org, ffmpeg.org and www.7-zip.org, the download pages
  Concord itself names, were refused by the window's link list.

### A real-use test of the release candidate

- **Add to Claude Code without the `claude` command** says so instead of "Done.": with Claude Code's settings found but
  `claude` not on PATH, the dry run now answers "unavailable", and the dialog shows the line to run in a new terminal
  with a Copy button (no Add it button). The first check's estimate says "a rough guess".
- **The companion note finds the zip in `companion\`**: Get ready said the download had no ConcordCompanion-0.2.0.zip;
  it now looks in `companion\` first, then beside concord.exe, and names where it is.
- **Plugin check without LOOT's masterlist** says LOOT's notes come once LOOT has run once, instead of "LOOT's 0 notes"
  and a green "LOOT has nothing to say". The Installs card says Concord Capture comes later as its own download.
- **Running's records step** no longer says its title twice; it says what the full check needs and where to set
  houseCARL up (Settings > Tools).
- **A new user's read of the setup and Home**: Get ready says the required AI-app rows are the apps ticked on the first
  page and that Skip only marks a row; "Go to Home" and "See every step (Running)"; the Hotkeys and What changed cards say
  what to press; the SkySteward cards say a known command-line error (an older concord.exe, a step that needs the list
  read first) in plain words.

### The AI app finds the list the window set up

- **The window's setup makes its list the default when this PC has none.** An AI app added after setting up in the
  window (Claude Code, Codex, any app that runs `concord mcp`) answered "no workspace" to every question. The setup
  step now runs `init --default-if-none`: the list becomes the default for the command line and AI apps only when
  there is no usable default (`last-workspace.txt` missing, empty, or naming a folder that is gone or holds no
  `workspace.json`). A default that is still there is never moved, so an AI app already set up keeps its list, and no
  later check or page changes it. `concord capabilities` lists `init-default-if-none`.

### Fixes from a real-use test of the release candidate

- **An old Companion is told where the new one is.** With Companion 0.1.0, Get ready said "this download has no
  ConcordCompanion-0.2.0.zip, so keep it until a release brings one". It now names the download (an asset of the GitHub
  release, the optional file "Concord Companion" on Nexus and Dwemer) and says to install it through Mod Organizer.
- **Settings > Set file...** for houseCARL and ReSaver++ also sets the command line's own tool setting (`concord tools
  set` / `tools forget`), so setup says "Set by you" instead of "Not found"; a folder without `resaverpp-cli.exe` is
  refused with the reason.
- **Links:** the SKSE, ffmpeg and 7-Zip download pages Concord names now open from the window (they were refused).
- **Add to Claude Code:** without Claude Code's `claude` command on the PATH the dialog no longer ends in "Done." with
  nothing added: it shows the line to run in a new terminal, with a Copy button. A connect that ends without its change
  (exit 2) shows as not done. When this MO2 has several lists, or another list is this PC's default, the dialog says
  which list Claude Code uses and how to switch.
- **Plugin check:** without LOOT's masterlist the card and the LOOT tab say to run LOOT once, not a green "nothing to
  say"; houseCARL there but its check not run is no longer a green Fine; missing masters not read yet say "not checked
  yet" with Check now.
- **Home, Get ready and Settings:** when a status or setup read fails, they no longer say "Nothing is checked yet", "No
  AI app found" or "Not found"; a known error is said in plain words, the raw line under Technical detail.
- **Running:** the full-check note no longer says its title twice, and says where to set houseCARL up (Settings > Tools).
- **Installs:** Concord Capture is named as a later, separate download. **First check:** the estimate's badge says "a
  rough guess".
- **README: updating from 0.1.x** deletes the old `plugin\` (and `companion\`) folder first and copies the new files
  in, so the old skills are not left beside the new ones and no `Concord\Concord` folder is made.

### Nexus lookups built in

- **Nexus lookups built in** (the method of WHAM nexus-api-tool by Cecell, no separate download): which Nexus
  archives hold a file with an exact name (a patch inside a collection) and which Nexus pages declare that they need
  a mod. Keyless, a few requests 3 seconds apart, behind the Internet switch (Never: the answer saved before, with its
  date; Ask: the window asks first). `concord nexus find-file NAME`, `concord nexus dependents MODID`; `concord patches
  wham search-files | dependents` now asks Nexus itself (the same saved record, so patch search keeps reading it, and
  older WHAM records still read); `--use-wham-exe` runs WHAM's own program to compare. MCP: `concord_scan
  action="lookup find-file" | "lookup dependents"`. Window: Patch search, Ask Nexus (a file-name box, a mod-number box,
  Who needs this mod on a page row), with each saved answer's links, date and what was not covered; on Your tools,
  WHAM's own program is optional. Nexus's index also matches longer names with the same words; Concord
  keeps the exact name and counts the others.

### The Updates page on a real list

- **Only real updates count as newer.** On a 3,048-mod list the plan said 861 "newer"; 49 of a 50-row sample checked
  against the live Nexus pages were other files of the page (a patch for another mod, a 3BA / BHUNP variant, the main
  file when an optional patch is installed, a same or older version). A newer file now follows an installed file of
  its own line only (main/update, optional, misc); a still-listed file only by the same name with a higher version.
  Other newer files are "check by hand" only when the author files them as UPDATE, or as a main file above the
  installed and the page's version. A mod with no file id is "no file id", not a date guess. On that list: 149 instead
  of 861.
- **MO2's version spelling** (`5.0.0.0b-` for 5.0.0-beta, `f1.03`, `d2026.10.5.0`) is read as MO2 writes it
  (VersionInfo::canonicalString); a beta ranks below its release. Rows gain `have`: the installed version as Nexus
  spells it.
- **The Updates page**: columns no longer wrap letter by letter (tables break inside a word only when it is wider than
  its column; file names, paths and save names still break anywhere in their own cells); the care codes in words
  (Safe to update, Update then redo a setting / a step, Held back, Check by hand, Page gone, Nothing to do); rows that
  need a look first, up to date behind its button, 100 a page; every row in one box, "No file id: Concord can't tell
  which file you have" included; the Nexus link made from the mod id. The download list and Copy as text follow the
  page.

### Fixes from the final review and the last test of the window

- **An AI app can no longer choose which program Concord starts.** `resaver=` and `pitfalls=` are gone from the MCP
  tools, and only a file named `resaverpp-cli.exe` is ever started as ReSaver++. The user sets its place
  (`concord tools set resaver`, or Settings).
- **An AI app can no longer add options to a command.** A text argument that starts with `--` is refused before anything
  runs, and Concord's question to the user can no longer be passed by one.
- **Files that are not Concord's stay as they are.** `concord init` no longer writes over a `README.txt` of another
  program in the folder named as workspace; the release check asked for by an AI app writes only a new `.md` / `.txt`
  file or over an earlier report.
- **Internet = Never** also holds while `settings.json` cannot be read (another program has it open), and a settings
  file that could not be read at start is never written over with the defaults.
- **Update check with the network down**: it stops after the first pages that do not answer and says "not asked". The
  mods were shown as "Page gone" for a day before.
- **Patch search, Ask Nexus**: both buttons failed in the window, because the command refused options the window adds.
  They work now; with Internet = Never they show the saved answer or say that the lookup needs the internet setting. A
  test now runs every command line the window can send against the real `concord.exe`.
- **A refused command shows as failed**, with its message, on the Running page and on the page that started it. It was
  shown as done.
- **Which mod wins, Look up** works. Before, the button never looked the file up, and a click into the text box opened
  a question about Nexus.
- `concord records` without houseCARL says so instead of "this is a bug in Concord"; `concord author verify` takes
  `--workspace`; `concord catalog refresh stale` with nothing stale is a normal answer.
- **The check's percent** follows the time the parts really take. It waited at 22 % and then at 99 % for minutes before.
  The lines under it are shorter, with no raw data in them.
- **A card's first check** says "Checking now" with its percent while it runs, and its button is off.
- Settings, setup and `README-Desktop.txt` list every Nexus lookup and what each one sends.
- MCM Bridge's Nexus page is hidden at the moment: Concord links its GitHub page and says that Concord Companion is only
  for people who already have MCM Bridge.

### Last fixes before the release

- **houseCARL not installed** is noticed everywhere again. Since houseCARL became recommended, not required, setup
  writes a missing houseCARL as an information row, and Home, the Plugin check, Hotkeys, Patch tracking and Check again
  still looked for the old "missing" row: Home had no "houseCARL not installed" line, the Plugin check said Fine, and
  Check again ran the houseCARL check anyway. One test now reads both rows, and the window's texts no longer say the
  Nexus facts go through houseCARL (Concord asks Nexus itself when houseCARL is not there).
- **Performance mode**: on and off still start beside a running check, but now wait for each other, so an off pressed
  while an on is starting can no longer leave the mode on. The buttons are off from the press.
- **Release build**: `publish.ps1 -Package` builds `ConcordCompanion-<version>.zip` when the companion's build root is
  there (as 0.1.x did); `-RequireCompanion` makes a missing build root an error.
- **Run a test in the game**: Make test plans on a list whose full check has not run showed a raw command-line error.
  It now says that test plans need the full check (it reads your plugins through houseCARL). Without houseCARL it says
  so, with the houseCARL page; with houseCARL, one button runs the full check and then makes the plans.
- **Check again on a list never read**: closing the window after Get ready and before the first check, then opening it
  again, started a check that failed at once with a raw command-line error. The window now leaves such a list to your
  first check; Check again reads the list first (and the plugin records before the houseCARL check), and that error,
  wherever it shows, is said in plain words.
- **The release check asked for by an AI app** never answered. It answers in seconds now.
- **Nexus facts while offline**: a page Concord had not looked up yet was listed as "Page not found". It is no longer; the
  line that says how many pages were not looked up stays.
- **Saved Nexus pages**: when Nexus did not answer, Save page and Refresh still said the page was saved. Now they say it
  was not, and why; a refresh that got only some pages says how many it got and how many not.

### Fixes from an in-game check of the window

- **Performance mode** on / off no longer waits behind a running check: it takes no list lock, so it starts at once.
  While it works the page says so, and when it ends the page shows the new state without being opened again.
- **DevBench ready**: DevBench also lists the overlays mods keep open beside the HUD (BTPS Menu, TrueHUD,
  NeedsWidget ...) as menus in the way. Concord now counts only the game's own blocking menus (main menu, loading,
  message boxes, console, inventory, dialogue ...): a loaded, playable game is Ready, and `devbench status` lists the
  overlays as information (`overlays` in `--json`).
- **Run a test without plans**: the page makes them itself (Make test plans: `concord test export`, a check that writes
  only `state\tests`). When nothing is chosen for the list yet, it says so with the two commands to copy
  (`concord bridge status`, `concord bridge use ID`).

### Fixes from the two re-tests of the full Concord Desktop

- **`connect claude-code --part server --replace` works again.** import-ric's `--replace "A;B"` had made `--replace` a
  value option for every command, so the window's Replace... failed with "--replace needs a value". It is a bare switch
  for `connect` again; `connect`'s usage names it.
- **A user's own houseCARL entry is theirs.** Claude Code's `housecarl` server counts as Concord's only when Concord's
  record (connect.json, written when Concord adds it) names the same program; Codex's only inside Concord's marked
  block. Otherwise `connect --part housecarl` answers `exists-outside`, its undo removes nothing, and setup's row says
  "your own entry" with no action (the window offers no Remove).
- **Updates after an offline plan that asked nobody**: never "Up to date" or "Asked Nexus". Mods with no cached page
  are "Not asked" (the version from the mod facts is shown as that), and the time shown is when Nexus was really asked
  (`nexus_taken`), or that it was not.
- **Concord Capture** is not in either zip: the window now says so and where its source is (companion-mo2 on GitHub)
  instead of "it comes with Concord".
- **Hotkeys' Check again** runs `concord sheet` first (hotkeys reads the sheets), and a failure stays on the card.
- **Running** lists a finished check once (this window's job and its kept copy were both listed), the overall bar never
  goes back within a job, and a stopped check's Run the rest goes once the rest ran.
- **No dead ends without an AI app**: Patch search shows the commands (with Copy) and points to Patches you already have;
  Patch tracking has its own Track it; Author advice says what to read instead.
- **Patches you already have**: downloads that need a mod you do not have are folded apart and not counted; the same
  plugin in two archive versions is one row.
- **MCP**: the server's instructions and the routing table name the saved Nexus pages (`concord_update action=catalog`)
  and the install history (`concord_logs action=installs`); `pairs` is passed to `patches local` only.
- Smaller: long commands wrap inside their card; the full window's extra screens fold into "More checks" and "Tools", so
  Settings stays in view; Patch age gives an honest time and one line when no pair has a date; Settings, Your tools, Tool
  tips and Concord in Codex show the last answer at once and read a fresh one behind it; Papyrus Pitfalls says it has no
  public download yet; the known-fix table shows only the fix's text; Run a test and Performance mode say that opening
  them reads the game (read only); the busy line no longer claims the page waits for another Concord; the welcome
  tagline matches the pages (", in plain words").

Version 0.2.0 (Concord.csproj `<Version>`, the one place: the program, its MCP serverInfo, houseCARL's clientInfo, the
companion build and the plugin manifest all follow it; a test checks the manifest and the companion's vcpkg.json).
Concord Desktop carries the same number. The 0.1.2 work below was never released on its own: it ships in 0.2.0.

### What Concord Desktop's cards and Running page read

All additive: every command, option and file stays as it was; the new fields sit beside the old ones.
- **One offline switch for every Nexus call (M17).** `CONCORD_OFFLINE=1` (environment) or `--offline` (`extract`,
  `nexus`; `updates plan` had it) is checked where Concord reaches Nexus: the Nexus facts (`NexusFacts.Collect`: no
  houseCARL is started, the cached answers are used however old, with their date, and the cache file is not rewritten)
  and `NexusLive.Http` (`updates plan`, `upstream check`: no request). `nexus.json` gains `offline` and `not_asked`
  (pages not looked up), `nexus.md` and the summary say so. `updates plan` offline keeps a stale cache with its date
  (before, a cache older than a day was dropped, so offline had nothing), never writes the cache, and
  `updates-plan.json` gains `offline`, `not_asked` and `nexus_taken`. `upstream check` offline reads the last answers
  like `upstream status`.
- **`--progress jsonl` (or `CONCORD_PROGRESS=jsonl`) on every command (M3):** the progress lines go to stderr as JSON,
  `{"step":"extract","line":"...","elapsed_s":4.1}` with `done` and `total` when the line counts ("660/1031"), counted
  lines per houseCARL check part and per save, and `{"event":"start"}` / `{"event":"end","exit":0}` around the command.
- **A cancel file stops a long command (M15):** `<workspace>\gui\cancel`, written after the command started, ends it
  at its next progress line or houseCARL wait: exit code 4, the workspace lock released, houseCARL closed, the files of
  the finished steps kept (they are written atomically). A cancel file older than the process is ignored.
- **Exit code 3 = busy (M16):** a writer that waited the whole lock wait for another one ends with 3 (was 1), with the
  same message. Exit codes: 0 ok, 1 failed, 2 something blocking found, 3 busy, 4 stopped.
- **Temporary files a hard kill left** (`.<name>.<pid>.<guid>.tmp` beside a state file) are cleared by the next writer,
  only those whose process is gone.
- **`status --json` (M2):** workspace, steps and the cards' files with their times, game and SKSE version of the last
  DLL check, the Nexus answers' date and offline state, next step, open MO2 change, lock holder, a pending cancel.
- **`crashes.json`:** each group's `known_fixes` (id, name, url, own, line, source), as `crashes.md` names them (M4).
- **`skse-dlls.json`:** `known_fixes` and `verdicts` (every verdict value with its meaning) (M8).
- **`state\saves\list.json` (M7):** `saves list` and every `saves` report write it: the saves newest first, with each
  one's last verdict and whether that report is of the same file (`report_current`).
- **`updates-plan.json` rows gain `latest`** (the page's version on Nexus) (M10).
- **`saves clean` writes a ledger entry** (new kind `save-clean`: the save, the cleaned copy, the actions, before /
  after counts, the folder) (M19).

### Concord Desktop, later parts: a dropped tool archive, the later cards' data

- **`concord tools install ARCHIVE [--name NAME]`** unpacks a standalone tool's zip, 7z or rar into
  `Concord\tools\<Label>\` (houseCARL, ReSaver++, ffmpeg, Papyrus Pitfalls). It only unpacks: the archive is listed and
  checked first (the tool's program must be inside, every entry stays inside the tool's folder - no absolute path, drive,
  `..`, stream or device name, link entry - no password, no unpack far beyond the archive's size), unpacked into
  `tools\.incoming\` and moved in with one rename. One test start afterwards (the same start Concord does for any check);
  only then is the path remembered. `--dry-run` lists and checks without writing (the window's confirm dialog).
  `--update` replaces an installed copy: the old one is moved aside, and goes to the Recycle Bin only after the new one
  answered; otherwise the new one goes out and the old one comes back. Windows' downloaded-from-the-internet mark on the
  archive is kept on each unpacked file. `--fingerprint` compares the archive's MD5 with Nexus through houseCARL's
  keyless identify (only the hash is sent; skipped with `--offline` or `CONCORD_OFFLINE=1`). With `--workspace`, a
  ledger entry (kind `tool`). Exit codes: 0 ok, 3 busy (the copy is in use), 10 not the tool, 11 another known tool,
  12 unsafe, 13 rolled back, 14 needs `--update`, 15 not a readable archive. 7z / rar through SharpCompress (MIT).
  Link entries are found per format (a RAR5 redirection, a Unix symlink mode or the Windows reparse bit in the
  attributes), since SharpCompress leaves its link field empty. The busy check comes before anything moves (the
  folder is renamed and back: Windows refuses while a program in it runs). An update cut off half way (an
  `<Label>.old-<stamp>` folder with no `<Label>` folder) gets its old copy back at the next install, and the tool's
  leftover `tools\.incoming` folders are removed.
- **A step that fails half way** (a rename, the rollback, the remembered path, a damaged stream, a full disk) no
  longer ends `tools install` with an unhandled error: the new copy is taken out, the old one comes back, and the
  answer is state `failed` (exit 16; a damaged archive is `unreadable`, 15) with a plain message - one JSON object with
  `--json`. The remembered path is written before the old copy goes to the Recycle Bin. A busy check that cannot
  rename the folder back, a new copy that cannot be deleted (`<Label>.failed-*`) and a cut-off update are put right
  by `concord tools` and `concord tools --json` as well as the next install. One install at a time
  (`tools\.install.lock`; a second one answers busy). houseCARL's process is waited for after it is stopped. The
  ledger knows the kind `tool` (`ledger record --kind tool`).
- **`concord tools remove NAME`** sends `tools\<Label>\` to the Recycle Bin and forgets its remembered path; a program
  picked elsewhere is only forgotten, never deleted. **`concord tools open NAME`** makes `tools\<Label>\` and names it.
  **`concord tools --json`**: each tool, where it was found, own folder / loose in `tools\` / elsewhere, the exit codes.
  Every `tools install / open / remove` answer also as one JSON object with `--json`.
- **Which mod wins:** `which --conflicts` also writes `conflicts.summary.json` beside its rows (paths, differ,
  identical, not compared, winner > loser pairs biggest first).
- **Hotkeys:** `hotkeys` also writes `state\hotkeys-summary.json`: each clash candidate with its verdict (clash /
  no-clash / probably-no-clash / judge, the words `hotkeys.md` uses), its bindings and contexts, and the free keys.
- **Decisions:** `decide show --json` writes `state\decisions.json`: every kept decision in one shape (crash verdicts,
  pins with their state now, redo edits with theirs, settings decisions per mod, job decisions, upstream findings, the
  ignore list), with what needs you (a pin that drifted, a hand edit an update undid).

### Performance mode

- **`concord perf status | explain | on | off | watch | ab`.** For a CPU with fast and slow cores (Intel 12th gen and
  later hybrids): while the game runs it gets the fast cores and High priority, and the helper programs in
  `rules\perf-helpers.json` (MO2, Steam, the NVIDIA overlay, Discord, browsers, modding tools, AI apps) go to the slow
  cores, checked every 30 s so later ones are moved too; all of it is put back when the game exits, on `off`, on
  Ctrl+C or a closed window, and by the next perf command after a watcher was killed (`%LOCALAPPDATA%\Concord\perf\
  state.json`, written before each change). `on` starts a hidden watcher (through the shell: no console or pipe shared
  with the caller) and returns; `watch` runs in the window; `--until-exit` ends after one game. Port of our 11 Dec
  corepin.ps1, with the masks built from the detection instead of fixed numbers.
- **Detection:** GetSystemCpuSetInformation's efficiency class per logical processor; the top class is fast. One
  class: "your CPU has one kind of core, this does nothing", and nothing is touched. Masks are unsigned (0xFFFF0000 as
  a signed 32-bit number is negative and Windows refuses it). More than 64 logical processors (several processor
  groups): default CPU sets (SetProcessDefaultCpuSets) instead of affinity masks.
- **What it touches:** only processes named in the list (a user copy in `%LOCALAPPDATA%\Concord\perf-helpers.json`
  wins), never Windows' own (csrss, dwm, svchost, explorer, ... refused even when listed), never Concord itself; a
  helper the user had limited keeps its limit inside the slow cores; a restored process must have the same id AND start
  time (a reused id is left alone). Service-owned helpers (session 0, or `"system": true`) only with `--elevated`, which
  asks for administrator rights once and is marked ELEVATED in every line. No registry, no game file.
- **`perf ab --log FILE [--arm A|B] [--note TEXT]`:** one JSON line per test run (arm, the arm the machine is really
  in, CPU, split, watcher, the game's cores + priority, each running helper's cores, the power plan) for an A/B at the
  next game launch; it launches nothing. `perf explain` / `docs\performance-mode.md`: the plain explanation (what it
  does, what not, no guaranteed gain, how to undo); a test keeps the two word for word the same.

### Tools without Windows settings

- **Concord's own `tools` folder.** Standalone tools are found by their program file in `Concord\tools\`, up to three
  folders down (houseCARL's zip alone is `housecarl\server\housecarl-mcp.exe`, so unzipped into its own folder it is
  three down): `housecarl-mcp.exe`, `resaverpp-cli.exe` (ReSaver++), `ffmpeg.exe`, `papyrus-pitfalls.exe`. The
  release carries the folder with a README. MO2-installed tools (DevBench, SkyLink, Concord Companion, MCM tools) are
  still found through the profile.
- **`concord tools [list] | set NAME PATH | forget NAME`.** `set` remembers a program file (or a folder holding it) in
  `%LOCALAPPDATA%\Concord\tools.json`, beside `last-workspace.txt`; it wins over every other place except `CONCORD_HOUSECARL`. A remembered path
  that is gone is passed over with a note (setup: a warning with the fix). `list` says where each tool was found.
- **houseCARL search order:** `CONCORD_HOUSECARL` (an explicit pin, as before: comparing two releases, the tests' fake
  server; a pin naming no file is still an error), then the remembered path, Concord's tools folder, a `houseCARL`
  folder next to Concord's folder, Claude Code (as before), Codex (`CODEX_HOME` or `%USERPROFILE%\.codex\config.toml`,
  `[mcp_servers.housecarl] command`, read only; then houseCARL's Codex install in `%LOCALAPPDATA%\houseCARL\server`).
  The home folder now comes from `USERPROFILE` first, so a shell or a test can hide the real one.
- ReSaver++: `--resaver`, then the remembered path, the tools folder, then its places as before (`CONCORD_RESAVER`, a
  private pack, an MO2 executable, PATH). ffmpeg: remembered, tools folder, PATH. Papyrus Pitfalls: `--pitfalls`,
  remembered / tools folder (`papyrus-pitfalls.exe`), `CONCORD_PITFALLS`, PATH.
- **houseCARL gets the workspace's MO2 instance.** Concord starts houseCARL with `HouseCarl__Mo2InstanceDir` = the
  workspace's instance in that process's environment only, so a houseCARL never set up by an AI app reads the right
  list with no Windows setting. houseCARL's own `houseCARL.user.json` wins over the variable (checked with 2.2.3), so an
  instance chosen there stays; the binding check still refuses a mismatch, and the binding cache key uses the value
  houseCARL is given.
- **Setup's houseCARL row** says where houseCARL was found and which MO2 instance it reads (its own setting, or the
  workspace's given by Concord), and warns when houseCARL's own setting names another instance than the workspace's
  (records would refuse). "houseCARL not found" (setup and the error) no longer says "install it in Claude Code": it
  names the Nexus page, Concord's tools folder and `concord tools set housecarl <path>` ("AI app users: or add it to
  your AI app").
- Checked on a 4,225-mod list with no Windows settings at all (no `CONCORD_*`, no `HouseCarl__*`, empty home, Claude
  Code and Codex folders, its own LOCALAPPDATA): a fresh houseCARL 2.2.3 unzipped into a scratch `Concord\tools\` was
  found by `setup` ("ok", instance given by Concord) and `records` read the whole list through it (165.7 s); no
  `houseCARL.user.json` was written.

### Docs: Concord without Claude Code

- **README: Claude Code, or any AI app, is optional.** The quickstart's Needs line, the houseCARL requirement and the
  Claude Code requirement now say so; the MCP registration steps (3 and 4) are marked "AI users only".
- **houseCARL without an AI app:** download it from its Nexus page, then either move its `housecarl` folder to
  `%USERPROFILE%\.claude\skills\housecarl` or set `CONCORD_HOUSECARL` to its `server\housecarl-mcp.exe`, and set
  `HouseCarl__Mo2InstanceDir` to the MO2 instance folder (a fresh houseCARL otherwise refuses every call until an AI
  app sets its instance). The README lists which commands need houseCARL and which run without it. (Replaced in the
  same release by the tools folder above: the README now says unzip houseCARL into its own folder in `tools`, no
  Windows settings; `CONCORD_HOUSECARL` stays as a fallback.)
- Checked on a 4,225-mod list with an empty home folder and an empty Claude Code config: `init`, `setup`,
  `inventory` and `deps` started no houseCARL process. `extract` does not need houseCARL, but when it is there extract
  uses it for its Nexus page facts, and it did in this run. `records` ran through `CONCORD_HOUSECARL` (the installed
  houseCARL 2.2.3), and again through a fresh houseCARL 2.2.3 copy with `HouseCarl__Mo2InstanceDir` set; without it
  the fresh copy refused.

### Docs

- README and `tools\README.txt`: unzip each tool into its own folder inside `tools` (`tools\houseCARL\`,
  `tools\ReSaver++\`), so their files never overwrite each other; the test count is 383.

### Concord Desktop's setup steps

- **`init --no-default`.** Makes or opens the workspace and runs `setup`, but leaves `%LOCALAPPDATA%\Concord\last-workspace.txt`
  as it was ("default: unchanged"), so the window never moves the list a command line or AI session uses. `init
  --instance` now gives the folder check's plain words for a folder it cannot use (a mods folder names the instance
  around it; a dropped `ModOrganizer.exe` / `.ini` is its folder).
- **`instances [--json] [--picked "A;B"]`.** The MO2 instances without a drive search: MO2's own list (the global
  instances), MO2's Nexus link setting (`nxmhandler.ini`: a registered `ModOrganizer.exe` with `ModOrganizer.ini`
  beside it is a portable instance; Vortex is only noted) and Wabbajack's record of installs (`saved_settings\install-
  settings-*.json`: the install folder, the list's title; a folder that is gone is counted). One row per folder (case,
  slashes and a trailing slash ignored), each with where it was found and its folder check. `init` without
  `--instance` lists the same rows.
- **`instances --check PATH [--json]`.** The folder check: ok, inside-mo2, other-game, no-profiles, global-exe, vortex,
  game-folder, wabbajack-app, not-a-folder, not-found, unreadable, not-mo2, with the folder to use, the game, the
  profiles, the selected profile and a plain sentence. inside-mo2 uses the instances' real mods / profiles / overwrite /
  downloads folders (they can sit elsewhere) and re-checks the instance around it.
- **`setup --json` / `setup --mode ai|solo [--apps "claude-code;codex"]`.** The Get ready checklist: required rows
  (Windows, .NET 10, MO2 and the profile, the game, SKSE; with an AI app, Concord in that app) and suggested rows (the
  AI app's skills and houseCARL; houseCARL, Address Library, ReSaver++, LOOT, Crash Logger, a freeze recorder, the
  Papyrus compiler, Papyrus Pitfalls, the Creation Kit, MCM Memory, MCM Bridge + Companion; DevBench and ffmpeg with an
  AI app), each with what it adds, what to do, its page and the command that does it. The AI apps found are read
  only (Claude Code, Codex, the Claude desktop app, Cursor, VS Code, Windsurf / Devin: one table of places, newest
  first). Without `--mode`: ai when an app already has Concord, else solo. `state\checklist.json`; plain `setup`
  prints as before.
- **`connect claude-code|codex --part server|plugin|guide|housecarl [--dry-run] [--undo] [--yes]`, `connect <app>
  --print`.** Claude Code through its own `claude mcp` / `claude plugin` commands. Codex: a block between marker lines
  in `config.toml` (backup first, the file must parse before and after, a `[mcp_servers.concord]` Concord did not add is
  left alone); undo removes the block only while it is what Concord wrote, line ends and BOM kept, byte-identical. The
  guide copies Concord's skills to `%USERPROFILE%\.agents\skills` and its helper agents, when the plugin has any, to `CODEX_HOME\agents` as TOML;
  an `AGENTS.md` note only with `--agents-note`, never when `AGENTS.override.md` exists. Other apps: the lines to
  paste, nothing written. Nothing changes without `--yes`.
- **`capabilities [--json]`** for the window. **The plugin marketplace file** (`plugin\.claude-plugin\marketplace.json`,
  in both plugins), so `claude plugin marketplace add <Concord>\plugin` and `claude plugin install concord@concord`
  work; the concord-ask skill's description is quoted (its YAML did not parse).

### Run a test plan without an AI app

- **`concord devbench status [--port N] [--json]`:** whether DevBench is enabled in the profile, its server switched on
  (the winning `config.json`, MO2's overwrite first), the game running, DevBench answering on `127.0.0.1` (ports from
  `config.json`, then the port its last start wrote to `runtime.json`, then 8920), its version, and a save loaded. One
  plain sentence says what is missing. Reads only; exit 0.
- **`concord devbench run ID [--set "NAME=VALUE"]... [--wait S] [--force] [--json] [--progress jsonl]`:** runs a plan
  `test export` wrote (`state\tests\<id>.scenario.json`) through DevBench's REST `scenario` tool, step by step, with a
  line per step and a plain result, then the Papyrus log check (`test check`) as a proposed result. Two placeholders come
  from the game (the speaker: the reference picked in the console; the next game hour); an action's parameters are given
  with `--set` (by placeholder text or parameter name). It refuses, in plain words and before any step, when DevBench is
  not enabled or switched off, the game is not running, nothing answers, no save is loaded, a menu blocks play, a value
  is missing, or the plan is not ready (`--force` runs it anyway). Writes only `state\tests\<id>.run.json`; holds no
  workspace lock. Exit 0 ran, 1 failed / refused / stopped, 3 DevBench busy with another scenario. The result is never
  recorded on its own: `test record` stays the user's call.
- Localhost only: the client talks to `http://127.0.0.1:<port>` without a proxy or an Origin header; no AI is involved.
  DevBench has no documented way to stop a scenario, so a timeout or a stop (the window's `gui\cancel` file) ends
  Concord's waiting and says the run may go on in the game.

### What the full Concord Desktop reads on top of the three parts before

All additive.
- **`perf status --json`:** the processor, the split and the plan, the helper list, `state` off | on | leftover, the
  watcher, the game's cores and priority, what is changed now: one object (the window's Performance mode page).
- **`session --list --json`:** the play sessions newest first (id, start, end, minutes, which logs, the next launch's note
  on how it ended), the ids `bisect --good / --bad` take; no session is an empty list, not an error.
- **`update status` writes `state\update-status.json`** (concord-update-status/1): the baseline's time, the mods new /
  changed / patched by others / removed, the work list and the hand edits' states (also when there is no baseline yet).
  **`update accept --why TEXT`** writes the reason as one ledger line (kind `update`, source `user` unless `--source`).
- **`capabilities`** also names the full screens' parts (tools-install, conflicts-summary, hotkeys-summary,
  decisions-json, devbench, perf, perf-status-json, session-list-json, update-status-json, update-accept-why).
- **`devbench run`**: the Stop is the same cancel file as every other command (`CONCORD_CANCEL_FILE` or
  `<workspace>\gui\cancel`), counted from the process's start, so a Stop pressed during the checks before the run counts
  too; an id with a folder part or `..` is refused.

### Small fixes before release

- **Long runs say how far they are.** `hccheck` prints a line at least every 20 seconds while houseCARL works: parts
  and plugins done so far ("4 of 12 part(s) done (1210 of 3689 plugins) - still working"); a first full check of a
  large list used to print nothing for about 12 minutes. `records` does the same while its reads run ("houseCARL
  reading quests, dialogue and script attachments (2 of 4 reads written)"). Nothing else in either command changed.
- **Setup questions:** `init` and `setup` now say the open setup questions are for setting Concord up with an AI app,
  and that without an AI app you can ignore them (also in `state\setup.md`).
- **Tool hints name the tool's own folder:** "not found" for houseCARL, ReSaver++, ffmpeg and Papyrus Pitfalls says
  "unzip it into its own folder inside Concord's tools folder (...\tools\houseCARL)", and so does `concord tools` when
  the tools folder is not there yet.
- **README: where the Companion is.** `ConcordCompanion-<version>.zip` is its own download on every site: an asset of
  the GitHub release, the optional file "Concord Companion" on Nexus and Dwemer (Nexus allows no archive inside an
  archive, so the Concord zip carries none). The README no longer points to a `companion\README.md` the zip does not have: it is inside the archive.
- 384 automated tests.

### Concord Desktop window polish

- **Every page scrolls.** The setup steps, the start page and the error pages scroll the window (mouse wheel, touchpad,
  PgUp/PgDn, Home/End, arrows, Space, the scrollbar); the step bar stays on top and each step's Back/Next row stays at
  the bottom, so Next is always in view. Before, a step taller than the window was cut off and its Next button out of
  reach. Long names in tables and panels wrap instead of pushing the page sideways; scrollbars are dark.
- **Concord's icon** in the title bar, the taskbar and Alt+Tab (16 to 256 px, `tools/desktop_icon.py`), and a **dark
  title bar**.
- **A start splash:** Concord's mark, "Starting Concord..." and a moving bar; after 10 seconds it says what it is still
  waiting for.
- **Size and place:** the first open fits a 1080p screen and is centred; the window opens again where it was closed (size,
  place, maximised), unless that screen is gone; a smallest size.

## 0.1.1 - 20 Dec 2026

### Community known fixes

- **53 community fixes in `rules\knownfixes.json`**, each with its author, Nexus page and the source of its signature:
  Crash Fix Compendium by Yuof (26 crashes, from its own write-ups' Crash Logger lines), Chicken Soup by Asciim0v
  (22 crashes, the address per game version from its page and its own chickensoup.ini), Havok Solver Crash Fix by
  Zzyxzz, Water Collision Crash Fix NG by Monitor221hz, BGSWaterCollision - CrashFix by Tesfantom (the two water fixes
  say "use one, not both"), Keyboard Offset Crash Fix by Ormcloakstay, and Address Library for SKSE Plugins by meh321.
  A fix whose page gives no checkable signature is left out.
- **Offsets of one game build:** a `crash` entry may be `{at, runtime}`; it matches only a crash log written on that build
  (the log's `Skyrim SSE v1.7.104` / `SkyrimSE v1.6.1170` / `Skyrim VR` line), so a 1.6.1170 offset never names a fix for
  another function at the same offset on 1.7.104. `stack` and `stack_all` search the whole log (call stack, registers,
  objects, plugin list), not only the stack: `stack_all` is text that must all be in the log, so Crash Fix Compendium's
  SmoothCam entry (`SmoothCam\.dll`) means "SmoothCam is installed".
- Water Collision Crash Fix NG's two offsets match on 1.6.1170 only: its page gives them for AE and names AE as 1.6.1170
  (SE 1.5.97, VR and 1.7 are supported, with no offsets given).
- Crash Fix Compendium: UnequipWalk's fourth fault site (+015F0D8 in IsWorn) and StaleItemRows' second form (a call into
  freed memory with +015502D next on the stack). Chicken Soup: five more crashes from its chickensoup.ini
  (bOldConsoleCommandCall, bSpellListInSave, bPhysicsBodyWithoutShape, bScriptSaveCount, and bMeshWithoutData, which is
  off by default) and bMissingBaseObject's 1.6.640 address.
- **More answers name known fixes first:** `dlls` (and verify, from the last plugin check) names Address Library when a
  plugin needs it and the database file for the game build is in no enabled mod (`dll` patterns over the check's lines);
  `papyrus` (`papyrus` patterns over the error groups); `loot` passes LOOT's own fix suggestions through (a masterlist
  message or requirement that links a page, "by LOOT's masterlist"); `session` names a crash's fix before anything else
  in session.md and on screen. Same `KNOWN FIX: name by author (page) - what` line everywhere.
- Tests: every new matcher, the three fixes sharing one address told apart by their frames, and signatures from real
  crash logs (a 1.6.1170 NPC-enable crash and a broken xWMA sound name Chicken Soup; a GPU driver crash names nothing).

### Crash logs

- **Trainwreck logs too:** `crashes`, `session` and the preflight read Trainwreck's `<time>.log` in `SKSE\Crashlogs`
  beside Crash Logger's `crash-<time>.log`: its `SkyrimSE v...` line, its frames and the instruction under frame 0, its
  SCRIPT EXTENDER PLUGINS list, and the time from the file name. `crashes --dir` reads a folder and its Crashlogs subfolder.
- **A crash at an address in no module** (a bad code pointer was called) counted as unreadable; it is now placed at the
  first call-stack frame that names a module, and its instruction line says so.
- `session` matched crash families against an empty call stack on current Crash Logger logs (it looked for "PROBABLE
  CALL STACK" only); it reads "CALL STACK (...)" too.

### Crash and hang recorders

- **The recorders at their current versions:** `crashes` and `session` read BlackBox 1.9's session journals
  (`Session_*.log`: stalls, a stall that never resumed as a hang, slow loading screens, VRAM and RAM warnings, a session
  that did not end cleanly, with its last exception) and `LastSession.txt`; The Watcher v17's `events_*.log`,
  `SessionHistory.txt` (CRASHED / FROZE), `LastSession.txt` (with the modules of the access violations it ran through) and
  `status.json` while it reports a stall, plus where each capture happened; and Lean Crash Helper NG's pages
  (`crash-<time>.html` beside Crash Logger's log: its short explanation, what it points to, what changed just before)
  and its hooks list (the DLLs that hook the game functions on the crash path).
- **One event, one row:** the same crash, freeze, stall or loading screen seen by several recorders is one row, the
  richest report first and the others named in `also:`. Crash Logger's and Trainwreck's logs are partners of a
  recorder's crash, never rows of their own (they have their own section).
- `crashes` shows Lean Crash Helper NG's explanation with each crash group (also for a log no group takes); `session`
  shows it under the crash line. `hooks` lists Lean Crash Helper NG's hooks as applied sites.

### Release kit

- **`release art` designed cards:** `--mark` draws a mark by code (a gold ring around a dot, an orbit of nodes labelled
  with `--node`, up to 8) beside the text on a navy gradient and also writes the mark alone at 512x512; `--logo FILE`
  puts your own PNG or JPEG logo there instead; `--footer TEXT` adds a band along the bottom. Without them the cards stay
  plain text on black. Concord's own page pictures can now be drawn by Concord itself.

### Concord Companion

- Built as 0.1.1 (its version follows Concord's). CMakeLists.txt no longer names the author's folders: CommonLibVR comes
  from `-DCOMMONLIB_PATH`, the `COMMONLIB_PATH` or `CONCORD_BUILD_ROOT` environment variable, or a `Build` folder beside
  the repository. Its README says where to use it: where MCM Bridge already hosts your MCMs (it writes MCM options only
  on `concord live apply FILE --write`, after your yes).

## 0.1.0 - 20 Dec 2026

The first version: every stage of the pipeline (S0-S12), a command line and an MCP server for Claude Code, and the
Claude Code plugin. Tested on two modlists (593 and 4,217 mods) on one machine; delivery, the generated bridges and
the Chronicle have been built and checked offline, but not yet played in a game by anyone but the author.

### Stages

- **S0 setup** - workspace per MO2 profile; preflight of the required and optional tools; setup questions.
- **S1 inventory and health** - the virtual Data folder as MO2 presents it, three fingerprints per mod (own,
  effective, basis), changes since the last run; masters, script links, mod events; LOOT's masterlist without starting
  LOOT; SKSE plugins judged by SKSE's own loading rules (SE-era plugins on AE, the 2.3.1 Address Library rule) and
  script natives no loaded DLL provides; Nexus facts through houseCARL's keyless tools.
- **S2 extraction** - per-mod catalogs (config keys, MCM menus, SkyrimNet content, animations, distributor files,
  script events, DLL headers); plugin records through houseCARL; MCM menus decompiled; config file roles, game INIs as
  the engine resolves them, in-game menus.
- **S3 feature maps** - tiers (deep / light / code / auto); dossiers; control tables read from bytecode (settings,
  random rolls with their chance and switches, actions, states); the job scan; maps written by code; the naming pass
  (code cuts groups, Claude names features); map carrying across updates; the map library and the decision library.
- **S4 ranking** - ranking facts and code scores (integration, SkyrimNet, stability, maintenance, performance).
- **S5 questionnaire** - only the questions this list raises.
- **S6 settings** - settings sheets with live and your own values; the hotkey table; decisions by code (your values,
  logging, technical mods, proven job switches, rule B11 chatter, untouched defaults), the rest by Claude.
- **S7 delivery** - MCM Memory, MCM Recorder, config patches and a manual list, built in staging, installed into a new
  profile; Concord Companion for live MCM reading and setting through MCM Bridge.
- **S8 SkyrimNet** - layers, prompts, actions, triggers, awareness, usage, world rules; SkyrimNet 0.28 turn-taking
  (`skyrimnet turns`): settings it no longer reads, prompt overrides that drop the `speech_turn` block or a render of
  the base copy, scripts sending the reserved `_skyrimnet` event-data key, Conversation.yaml values and help; bridges
  warn on more than one reacting `tell` per action.
- **S9 bridges** and **S10 Chronicle** - specs and catalogue checked, generated, compiled and packaged.
- **S11 verify** - packages against the profile, crash triage with verdicts, Papyrus log triage, sound file check,
  DevBench test plans.
- **S12 updates** - what changed since the accepted run, renames, the work list.

### A new user's first run: fixes from a fresh install of the release zip (20 Dec 2026)

- `which --under PREFIX` with no match printed nothing (over MCP only "exit code 0"); it now says so, and that `under`
  is a folder (`skse/plugins`) unless it ends with `*` (`skse/plugins/po3*`).
- `hccheck`: a line when the sweep starts (plugins, parts, houseCARL processes), so a first run on a large list no
  longer shows nothing for minutes before the summary.
- `concord` skill: `CMD --help` works (the skill said never to use it); the tool table names `redo` under
  `concord_update` and `mo2` under `concord_release`, and says an action with a sub-command is written whole
  (`action="report configs"`). `concord-inspect`: what `under` takes.
- README: `CONCORD_WORKSPACE`; the first-run times of the long steps on a 4,222-mod list.
- Companion README: the behaviour notes as they stand now (no dated rounds that replace each other); the MCP form of
  `live`; how the build finds `build_plugin.ps1`. `tools\package-companion.ps1` takes `-BuildRoot` (or
  `CONCORD_BUILD_ROOT`, else a `Build` folder beside the repository) instead of a fixed path.

### One houseCARL process limit per hccheck run (20 Dec 2026)

- The reuse path runs its facegen, dialogue and changed-plugin sweeps at once, and the base game's call beside them.
  Before, each could start `Processes` houseCARL processes of its own (up to 9 and ~18 GB with the default 3). Now
  every process HcCheck starts takes a slot from one pool (`HcCheck.Slot`), so a run's processes together stay within
  `Processes` (DefaultFor: 3 on 16 cores / 64 GB). `CONCORD_HC_PROCS=n` still sets it. A slot goes back only after
  its process has closed. A sweep that fails stops waiting for a slot at once (its cancel token).
- A full sweep (`--force`, or everything changed) already ran as one sweep in parts, so it runs the same as before.
- Tests: 3 new ones in `HangTests` (three sweeps of three workers peak at 3; CONCORD_HC_PROCS=1 runs one at a time;
  a cancelled wait ends at once and a slot goes back once).

### houseCARL calls that hang or die, dialogue in seed parts (20 Dec 2026)

- The cause of the six failed `hccheck --dialogue` runs on a large test profile: houseCARL's dialogue family costs
  ~4 s a seed on 3,688 plugins (20 seeds 138 s, 200 seeds 849 s), so one call over 8,224 seeds runs ~9 hours: past the 30-minute wall,
  or until its process died. The dialogue family had never finished on that list.
- A waiting call watches its houseCARL process: an exit, or no output and under 2 s of CPU time for 5 minutes
  (CONCORD_HC_STALL_S), fails at once instead of waiting out the wall; the message keeps houseCARL's last log lines.
- Such a call is asked once more on a fresh process (`HouseCarlClient.CallFresh`, used by every `RecordsToFile` call
  and every sweep part), then fails naming what was asked: the part, its first plugins or seeds and its list file.
- A sweep part that fails twice stops the other workers at once; the error is the part's own, not an
  AggregateException reported as a bug in Concord.
- Each part's wall follows its size: 10 minutes plus 50 for the whole list by plugin weight (CONCORD_HC_PART_MIN), plus
  20 s a dialogue seed.
- dialogue runs in contiguous seed parts (at least 200 seeds each) on every houseCARL process, joined in seed order
  (`HcCheck.JoinSeeds`); houseCARL reports dialogue seed by seed, so the joined file is one call's. A line up front says
  how long it should take.
- Tests HangTests.cs: a fake houseCARL (the test program with CONCORD_FAKE_HOUSECARL) that hangs, spins, exits or
  hangs once.

### Companion: menu values and their read-back (20 Dec 2026)

- `concord live dump`: a menu option's `value` is now its current index (with `value_text`, the item), not null. The
  index comes only from the menu's dialog, so with `--no-dialogs` `value` stays null and `value_detail` says the dump
  needs dialogs; the dump's totals line counts those menus. `shown` is the text the option shows, from MCM Bridge or,
  when Bridge gives none, the menu script's `_strValueBuf` (SkyUI's `$Category Icon Theme` had none in the 20 Dec test).
- `concord live apply --write`: a menu change is read back by requesting its dialog again and comparing the index, so a
  change that landed says `set` (it said `set_unverified`: the check compared the option's shown text with the item's
  text, and SkyUI shows a short name for a long item, or Bridge gives no text). `before` / `after` are indexes, with
  `after_text`; `set_unverified` keeps a `detail` (no index read back, or another one).
- Companion DLL change: rebuild and reinstall it (`tools\package-companion.ps1`); `live status` asks for it by source hash.

### hccheck reuse for facegen and dialogue (20 Dec 2026)

- `hccheck --force` keys its answer too: the next run with nothing changed reuses it at once (before, a run after
  `--force` swept again, the base masters' check as well). The whole-run key now also covers the facegen and SkyPatcher
  files, the .pex files (scripts family) and the voice / script / .seq files (dialogue).
- facegen no longer runs over the whole list after a change. Its rows are kept
  (`cache\housecarl\hc_check_store_facegen.json`) with each plugin's content hash and the NPCs it carries (read from the
  plugin's NPC_ group, Formats\EspNpcs.cs). When only plugin contents changed, houseCARL is asked for the NPCs a changed
  plugin carries now or carried before (formids= inside the same plugins= scope) and the other rows are kept. A changed
  order or plugin list, a changed facegen / SkyPatcher file, or a RACE record in a changed plugin: the whole list again.
- dialogue rows are kept with their key (every plugin, the seeds, the voice / script / .seq files) and reused while it
  holds; any plugin change asks again for the whole list (a seed's conditions and links resolve into any plugin).
- A .pex change sweeps every plugin again for errors / scripts (it was not in the per-plugin key).
- Every sweep's file is assembled the same way, facegen rows in one order (record winner's, then defining master's
  load-order place, then local id). Reused, `--force` and parted runs give the same hccheck.json, whatever the
  process count. The "houseCARL counted N and listed M" note is gone: the total is the rows listed.
- Default houseCARL processes 3 (on a large test profile: 290 s against 304 s on 2 and 370 s on 1), fewer with under two cores or
  2 GB of memory per process; `CONCORD_HC_PROCS` still overrides it.

### Pre-release round: hccheck reuses unchanged plugins, Companion notices, launch copy (20 Dec 2026)

- `hccheck`: after a load-order change, a plugin is swept again for errors and scripts only when it or one of its
  masters (masters' masters too) changed; the others' rows are reused from the per-plugin store
  (`cache\housecarl\hc_check_store_errors_scripts.json`) and joined in list order like one whole sweep. facegen and
  dialogue still run over the whole list. `--force` sweeps every plugin and refills the store. Script (.pex) changes
  are not in the key, as for the whole-sweep reuse.
- The Companion archive carries NOTICE and THIRD-PARTY-NOTICES.md beside its README and LICENSE (five entries), so a
  standalone upload has its notices; `companion check` asks for them.
- NOTICE added; THIRD-PARTY-NOTICES.md names the Companion's libraries.
- README: 2-minute quickstart and three examples; privacy, Companion and known-limitations sections; the MCP tool names
  are the grouped ones. The Companion README no longer calls the DLL private.

### Build round 8: one-mod answers in seconds, plugin update report, MO2 and file safety (19 Dec 2026)

- **Speed (acceptance R2)**: `sheet MOD` reads only that mod's catalog and the catalogs that can change its rows (mods
  sharing a file with it, config-only mods whose files name it or its scripts mention, its settings folders, the menu
  of an MCM Helper file it ships), no record files, and skips SkyrimNet's settings when the sheet is not SkyrimNet's;
  the script-mention index is cached (cache\sheet-mentions.json, keyed by every mod's fingerprint and every winning
  script). TrueHUD on a 4,217-mod list: 42.5 s -> 3.9-4.7 s, the same sheet byte for byte. `bridge status` /
  `chronicle status` answer from the active plugins when every entry is not applicable: 28.1 s -> 0.6 s, 17.5 s -> 0.3 s.
- **plugin diff OLD NEW [--map CSV]** (new, read-only): an author's two plugin versions record by record and field by
  field (subrecords); with our compacted copy's FormID map, which records it needs and at which ids.
- **Counts that read apart (R4)**: dossier "menu options, headers and repeats included", controls "settings (dossier
  lines of every kind: N MCM, N config...)", sheet "rows (one per setting to decide...)".
- **cosave (R19)**: an id that is no four letters (0x424510A2) is looked for in the DLLs too; a block nobody claims
  says "unknown owner"; the summary names the largest block and its owner.
- **MO2 change window**: plugins.txt cut short is also an error when it does not end with a line break or ends in a
  cut name; an unknown last name is a warning; a drop of 100 ticked plugins or 10% of begin's count is an error
  (--accept when meant); an end accepted over errors says so in the ledger with the errors.
- **Files**: the conflicts report is written atomically; jsonl reads share the file and retry like JSON reads; a
  NullReferenceException is a bug, no longer "a damaged file".
- `concord_saves` is no longer marked read-only (saves clean writes a cleaned copy). `menus` says that a menu houseCARL
  cannot decompile keeps the options Concord's own compiled-code reading found. The release check's "->" console line
  is masked like the report. Companion README and plugin README name no local paths.

### Build round 7: release check masks its paths, the companion's label lines (19 Dec 2026)

- **release check** masks the checked paths and each finding's place and text too (report and console), so a path under
  the user folder or a zip member named after the account shows `<the account name>`. THIRD-PARTY-NOTICES counts as the
  NOTICE file.
- **companion dump** names each page whose labels were not read from the script (label_read, with the reason) and each
  ok page with real option slots still unlabelled (labels_empty, as the companion counts it).
- The writer note says "a Concord command" (this server's own inline call holds the same lock). ReSaver++ removes its
  save copy also when the run throws.

### Build round 6: review points, configured launch checks, known fixes' pages (19 Dec 2026)

- **release check** never prints what it searched for: the account name, a real name and an e-mail show by their kind
  (`<the account name>`, `<an identity name>`, `<an identity e-mail>`) in findings, contexts (UTF-16 too), paths and
  path prefixes; the terms line gives counts only.
- **MCP workspace guard** sees any writer, not only this server's jobs: another session's server, a CLI run or an inline
  call holds `state\.write.lock`, and its own line names it. `resources/read` goes through the same guard (concord://mod
  and plugin are refused during an extract; crash, ledger and session get the note). The note counts inside the answer's
  size limit.
- **houseCARL binding cache** also changes with the DLLs beside houseCARL's exe, `HouseCarl__Mo2InstanceDir`,
  `HOUSECARL_DATA_DIR` and the settings in that folder.
- **launch-check** runs configured commands (`rules\launch.json`, empty in public Concord; private packs add theirs):
  a non-zero exit fails unless it is a listed skip code.
- **Known fixes:** Papyrus Long String Fix has its page (1.1.0 adds SE 1.5.97 and VR); Door Path Null Cell Fix notes
  1.0.2 works beside Creation Engine Tweaks' door cache; FaceMorphLock Fix is listed (a freeze: no crash signature).
- **Smaller:** ReSaver++'s save copy is removed after its run (its report stays); saved MCP full outputs keep the newest
  40 per folder; `decide status` no longer counts a sheet without settings as fully decided.

### Build round 5: the 0.1.0 acceptance findings, launch check, saves list, pins, known fixes (19 Dec 2026)

- **Privacy (release blocker B1):** no person's name and no local path in the binaries. Ledger sources are
  user | reviewer | lead; a private pack's `user_names` / `reviewer_names` add names. SkyrimDiag's folder, the Papyrus
  Pitfalls folder and the companion DLL come from settings (CONCORD_SKYRIMDIAG, a pack's `skyrimdiag` / `pitfalls` /
  `companion_dll`). Builds are deterministic with source paths mapped (Directory.Build.props: no C:\ build path in a DLL
  or PDB). Private packs also load from %LOCALAPPDATA%\Concord\private; publish leaves rules\private out and adds
  LICENSE + THIRD-PARTY-NOTICES. `release check` on a published folder: 0 errors.
- **hooks** reads logs the running game holds open; a log it still cannot open makes the answer say PARTIAL with its
  name. `--id` / `--dll` views go to their own file (hooks-id30933.md), never over hooks.md; ids that 8+ unrelated DLLs
  name (common startup code) are left out of the weak leads.
- **ledger import:** an apostrophe inside a word is text (kryptopyr's), file names keep `&` (and `&amp;` reads as `&`);
  quotes stay left out on purpose (`".."`, said in the report). `ledger repair --notes FILE [--dry-run]` appends a
  correcting entry for each entry an older import damaged (append-only; `ledger show` shows the corrected text, marked).
- **inventory:** logs, runtime state files (SkySync.json, State.json, prompt_state.json, the SKSE Menu Framework window
  config) and a nested meta.ini change no mod; a progress line per quarter of the list. Mods that hold such files show as
  changed once after this update.
- **deploy guard** uses the same lock and floor as `mo2 begin` (pack / environment) and MO2's AutoModlistBackups, never
  another tool's `*.backup` file.
- **Smaller:** `saves clean` needs one named save (the MCP question names it); repeated INI keys are one list value,
  commented-out lines describe nothing (catalog m1.16: the next extract re-reads configs); a user's config copies
  (`_before_`, `_backup`, ` - copy`, `.json.bak`) hold no live setting or key; MCP "changed since the last answer" on the
  read calls of tools that also write; the workspace lock names who holds it, log readers no longer wait on it; `help
  CMD` by command; unknown actions list the real ones at once; unknown mod names fail fast with near names; helper DLLs
  (msdia140) are not failed plugins; `settings find` without duplicate rows; `refs PLUGIN` searches compiled scripts'
  strings (GetFormFromFile soft dependencies); `ignore list`; `mo2 status` shows the lock's text and what runs, `mo2
  check` gives a dry look outside a window; `live status` answers 0 when the game is closed; `which --under` is a
  folder; houseCARL closing its pipe is no "bug in Concord"; help names CONCORD_WORKSPACE.
- **New:** `launch-check [--save NAME|NUMBER]` (game / MO2, ticked plugins vs the floor, the MO2 lock, stale SEQ files of
  tool outputs, and the plugins a save lists that the profile lacks); `saves list` (the Load menu's view by save number,
  long strings checked for the newest three); `pin add | list | check | drop` (values the game or a tool rewrites);
  session watch lines (`watch` in session.json, shown first); known fixes first (`rules\knownfixes.json`: `crashes`
  names the fix mod a signature is made for before anything else).
- Skills: concord-update-sweep says `redo=` (not `redo_list=`) and that a rollback waits for the user's yes. A test now
  checks every `name=` a skill writes against the tool schemas.

### Build round 4: redo records, the release kit, install / research / plugin-release skills (19 Dec 2026)

- **`concord redo add | list | show | check | import | drop`** (MCP `concord_update action="redo ..."`): the hand edits
  made inside other authors' mods that an update silently undoes - per edit the mod, file, what changed, why, how to
  redo it, the file's sha256 after the edit and the stock file's. `redo check` says per edit: still applied / lost (the
  file equals the stock again) / gone / changed (neither). `redo import` reads the REDO_AFTER_UPDATE.md form.
  `update status` and `updates plan` read the store on their own.
- **`concord release art`** (command line): text-only page pictures - 1920x1080,
  1300x372 header, 1280x640 social - drawn with Windows' own GDI+ and installed fonts; no image library.
- **`concord release package`** (command line): an SKSE plugin's zip (SKSE/Plugins layout with its
  README / LICENSE / NOTICE / THIRD-PARTY-NOTICES), a pdb zip and SHA256SUMS, the same bytes for the same input, then
  the release check over them.
- **The release check finds a real name and an e-mail address** (`--name` / `--email`, else git's global identity) as
  whole words, ASCII and UTF-16, inside zips too; other e-mail addresses are noted.
- **Skills**: concord-mod-research, concord-mod-install, concord-plugin-release (Part 1 and the full plugin); the
  "Which tool for what" table names redo records, and the Part 1 table the MO2 change window.

### Build round 3: safe MO2 changes, changed since the last run, ReSaver++, workflow skills, private rules (19 Dec 2026)

- **Every file Concord writes is written whole or not at all**: a temp file beside the target, flushed, then renamed
  over it (Util/AtomicFile; Json.Write / WriteLines too). A failed write leaves the old file; no temp is left.
- **`concord mo2 begin | check | end | rollback | status`** (MCP `concord_release action="mo2 ..."`): a guard around an
  MO2 write made with mo2-agent / houseCARL / MO2. begin takes the MO2 write lock (absent or "FREE..." = free; --lock,
  CONCORD_MO2_LOCK, else MO2_WRITE.lock in the instance folder), backs up modlist.txt / plugins.txt / loadorder.txt and
  counts the ticked plugins; check names what changed (mods on / off / added / removed / moved, plugins ticked /
  unticked / added / removed / moved), errors on a plugins.txt cut short or under --floor, warns on a drop, refuses while
  the game runs; end writes a ledger entry (kind mo2) and gives the lock back; rollback restores the three files (MO2
  and the game closed; the user's yes over MCP). `deploy guard` reads a "FREE ..." lock file as free.
- **Read answers say what changed since this tool's last answer** to the same call in the same workspace (MCP; timings
  and clock times left out of the compare).
- **ReSaver++ is the save tool beside Concord**: `concord saves` runs its report on a COPY of the save (threads,
  suspended stacks by script, unattached / undefined instances, script-call floods) and gives it with Concord's own
  checks in one answer; `concord saves clean SAVE --yes` (MCP `action="saves clean"`, after the user's yes) writes a
  cleaned COPY into staging\saves-clean and reads it back - the original is never touched. Found through --resaver,
  CONCORD_RESAVER, an MO2 executable or PATH; `setup` and `status` say whether it is there and where to get it.
- **A save with Papyrus strings of 4096+ bytes names the fix mod** "Papyrus Long String Fix" (link to follow at its
  release; one value).
- **Private rules packs**: rules for one user's own mods (own DLL logs, Papyrus timing lines, StorageUtil key families,
  an own lock file) live in rules\private\<pack>\ or CONCORD_PRIVATE_RULES and are laid over the shipped rules when
  present. The shipped rules and the binaries name no private mod; without a pack every check runs generically.
- **`concord test export [ID...]`** (MCP `concord_ship action="test export"`): the in-game test plans as DevBench
  scenarios (state\tests\<id>.scenario.json), naming the DevBench Companion skill that runs them.
- **Workflow skills**: concord-crash-triage, concord-update-sweep, concord-release-checklist, concord-deploy-review,
  concord-test-export. Every Concord skill carries the same "Which tool for what" table (tools\skill_routing.py):
  houseCARL, MO2 writes inside the mo2 window, ReSaver++, DevBench and the DevBench Companion skills (OBS Studio
  recordings), SkyLink. The README lists the tools to run alongside Concord.
- First-run fixes: CONCORD_WORKSPACE picks the default workspace per shell / MCP server and the LOCALAPPDATA variable is
  honoured; `concord --version`; workspace.json names the release; `status` lists hccheck and the baseline; `update
  status` without a baseline says so before extracting; `ignore add` refuses a name the modlist lacks (--force adds it);
  "SkyrimNet not installed"; a meta.ini that links another mod's Nexus page says so. The release folder's Concord
  Companion zip is the reviewed build (source 449301e86fcb).

### Review fixes: approvals, jobs, the open points, timing (19 Dec 2026)

- **A caller can no longer approve its own write outside the workspace** (deliver / bridge / chronicle install, chronicle
  compact put, live apply write=true, update renames apply=true; old tool names too). A client that can ask the user
  always gets the form; confirm= never skips it. Without one, the refusal prints a one-time token (`ok-` + 10 hex)
  bound to the exact command line and workspace (sha256), valid 10 minutes, used once; any other confirm= value, a
  token for another command or workspace, a used or an expired one gets the question again with a new token. Every yes
  is logged to `<workspace>\ledger\approvals.jsonl` (when, form or token, the command, what it does), and the answer
  says so.
- **Background jobs**: the first answer says the results are NOT ready yet and how to wait (`concord_workspace
  action=jobs id=jN wait=600`). While a job of the same server writes a workspace: a read of a running extract's
  workspace is refused ("job jN (extract) is still writing this workspace; wait for it"); a read beside records /
  hccheck, or of the logs group, answers with a note that the job's results are not in; a write or a second job says it
  waits for the workspace lock (and `jobs` shows "waiting for the workspace lock"). A cancel no longer promises that
  nothing changed: files already replaced stay replaced, one being written may be half-written - run the command again.
- **houseCARL binding fails closed**: a failed or timed-out load_order_status is asked once more, then refused; a status
  naming neither instance nor profile is recorded "not checked", and records-source.json stores the instance as unknown
  (null) with a `binding` field, never the workspace's own instance. A passed check is kept across processes
  (%LOCALAPPDATA%\Concord\housecarl-binding.json, keyed on houseCARL's exe and the *.json beside it, ModOrganizer.ini,
  the instance and profile; 12 hours at most): bridge check 20.4 s -> 9.6 s, chronicle check 20.4 s -> 9.5 s (a 4,200-mod test profile,
  pre-merge build 9.5 s; the smoke's 45.8 s was a failed run of the published build).
- `settings set into=`: a name of only dots or spaces is refused, and the folder must sit directly in
  staging\settings-set. `which --out` (and `which --conflicts --out`) writes only inside the workspace (a relative name
  goes to state\), so the tool's read-only mark holds.
- `updates plan`: rebuild words match every form ("rebuilt", "recompiled", "regenerated", "re-running");
  port / merge / forward / lod / cut / trim / seq count as a rebuild only when the note names no config words; "x = 5"
  is no config sign (INI keys like fFoo= are); a held entry cleared as GO / GO-BUILD wins over pre-release words (they
  become a reason); "broken" holds only as a broken build / release / upload, not "fixed broken X".
- `release check`: every local drive path outside the toolchain is a warning (D:\Mods\..., repo and build folders);
  only a game / Steam / GOG / MO2 install example stays a note. The account name matches only as a whole word.
- `upstream`: decision= takes RELEASE | ASK-FIRST | HOLD-RELEASE | REPORT | NO ACTION | QUESTION only; ASK-FIRST rows
  owe "author-yes-owed" until an answer is stored; HOLD-RELEASE no longer counts as a planned release.
- Resources name the workspace they read ("workspace read: DIR (...)").
- Tests: GrokFixTests.cs, McpGroupsTests.cs and OpsToolsTests.cs (+10, 281); tools/mcp_groups.py checks the token
  refusals, the "not ready" wording and the resource workspace line; tools/mcp_contract.py knows concord_release needs
  no workspace.
- Found by the smoke: houseCARL's "plugins.txt is held open by another process ... Nothing was changed; run this again"
  (MO2 re-sorting) is asked again twice (after 5 s, 15 s), like a plugin changed on disk; a failed parallel record read
  of `records` is an error line, no longer "a bug in Concord" (AggregateException unwrapped).
- tools/mcp_contract.py follows the grouped server (it had not run since): the "before records" check accepts the
  instructions' one sentence for all, the large-output checks ask detail=full, read the file name before
  "; detail=full shows up to 20,000" and leave the freshness stamp out of the answer they compare.

### MCP efficiency round: ten grouped tools, short answers, jobs, resources, asking the user (18 Dec 2026)

- The MCP server lists **10 tools** instead of 58: concord_workspace, _scan, _look, _logs, _skyrimnet, _decisions,
  _map, _ship, _update, _release. Each takes `action=` written as the CLI writes the command ("which", "bridge build",
  "report gameini"); `action=help topic=X` gives the command's old description and every argument. tools/list:
  29,413 characters (~8.2k tokens) against 72,698 (~20.2k) for the same 58 commands listed one by one (before this
  round's merges: 48 tools, 49,692). Every action is checked by its command's own schema and Needs and runs that
  command's Args, so nothing drifts; the old per-command names still answer (hidden), and CONCORD_MCP_TOOLS=legacy
  lists them (the contract and smoke harnesses use it). The CLI is unchanged.
- **Short answers by default**: ~1,500 characters (start + the run log's summary end) and the file with all of it;
  `detail=full` gives up to 20,000 as before. The same for every tool, the old names and job answers.
- **Background jobs**: concord_scan extract / records / hccheck start a job and answer with its id (background=false
  waits as before; background=true sends any action there); concord_workspace action=jobs [id= wait=N] lists them or
  gives one's answer, action=cancel id= stops one (its process tree and workspace lock); a log message
  (notifications/message) says when one ended. A call with a progressToken gets notifications/progress (lines so far,
  the last line, at most one a second).
- **Resources**: concord://mod/{name} (the dossier), plugin/{name} (layer, flags, masters, who needs it, LOOT and
  houseCARL lines), crash/{n} (one signature of crashes.md), ledger/{yyyy-MM-dd}, session/{1|id}.
- **Asking the user (elicitation)**: deliver / bridge / chronicle install, chronicle compact put, live apply write=true
  and update renames apply=true ask the user through the client's form when it supports elicitation; otherwise the
  answer is the question and the call needs confirm="who approved". concord_decisions action="ask user" puts the next
  open questionnaire question to the user (options or their own words, a note) and stores it as theirs.
- Merged two earlier rounds (settings, refs, deadkeys, which --conflicts, SkyrimDiag in session, annotations,
  freshness stamps, update fixes; updates plan, release check, upstream, skyrimnet budget,
  papyrus lint, assets, deploy check) into the groups; annotations are combined per group; upstream / deploy actions
  became value lists. The concord skill has the tool map and a routing table (houseCARL / DevBench / SkyLink / Concord).
- Tests: McpGroupsTests.cs (+9); tools/mcp_groups.py (a real server: every action's help, refusals, old forms, short /
  full, a job with wait, cancel and its log message, progress, the five resources, elicitation yes / no / unsupported).
  271 tests.

### Deep speed round (18 Dec 2026)

Measured on a large test profile (4,213 mods, 3,687 swept plugins) while other sessions loaded the machine and edited plugins;
timings interleaved old/new. Same outputs (byte compares).

- `records`: each plugin's record census is read from the plugin file itself (Formats\EspCensus) instead of two
  houseCARL aggregate calls per plugin: a cold census ~525 s -> under 1 s, equal to houseCARL's counts on all 3,687
  plugins (one plugin's late persistent cell is left out the way houseCARL leaves it out). houseCARL counts only a
  file the walk cannot read. The four bulk record reads run on their own houseCARL processes at once.
- `map auto` 27.8 s -> 9.2 s, `map status` 36.2 s -> 8.3 s: the mod profiles look attachments and dependents up by
  plugin / mod instead of scanning 159k attachments per mod (MapTiers 39-110 s -> 2 s).
- `inventory` on a new workspace 114-119 s -> 11-12 s: small key files are hashed from a pooled buffer (a 1 MiB stream
  buffer was allocated and zeroed for each of 243k files). Same hashes.
- houseCARL calls refused because a plugin changed on disk during the call are asked again (up to twice): on a list
  other sessions edit, the whole-list `hccheck` had failed twice that way after 12 and 25 minutes.
- `hccheck`: the base masters' check runs beside the main sweep. `CONCORD_HC_PROCS=4` sweeps in plugin chunks on four
  houseCARL processes (700 plugins: 133-141 s -> 85-95 s): same rows and counts, other example NPCs and script-name
  spelling in the report, so it is off by default.
- Tests 192 (CensusSpeedTests.cs, SweepSpeedTests.cs).

### MCP contract round (18 Dec 2026)

- The MCP server no longer dies on a malformed message: a batch, a bare value, a non-string method, params or
  arguments that are no object, an object as id all get a plain JSON-RPC error (-32600 / -32602), never a .NET text.
- Value lists are enums in the tool schemas and the server refuses any other value at once; integers have minimums; a
  required list must have an item; what one action needs (ask answer -> id + value, decide put -> file, ...) is refused
  at once with the argument named. Before, a wrong action waited for the workspace lock (minutes) and some calls
  "succeeded" doing nothing.
- A second call with an id still running is refused (it replaced the first call's cancel).
- A capped answer keeps its own full-output file (mcp-out-<tool>-<time>-<pid>-<n>.txt, a day kept); two at once no
  longer share mcp-last-<tool>.txt. The cut never splits a surrogate pair. keys' overflow never goes into a workspace.
- The instructions name what runs before records as measured.
- CLI: an unknown action fails at once (no lock wait); a folder option naming no folder, a missing keys file, an empty
  pex list, `ignore add` without mods and `strings --limit 0` are usage errors; .NET's "Could not find ..." becomes "no
  such file or folder: X"; 30 minutes of waiting for the workspace lock end in an error line, not a crash.
- tools/mcp_contract.py: contract tests of every tool against a real server (schemas, errors, before records, large
  outputs, concurrency, cancel, timeout, shutdown, malformed messages). McpContractTests.cs (+5). 214 tests.

### New tools, batch 1: ledger, bisect, hooks, session, saves (18 Dec 2026)

- `concord ledger record | import | show | since | between`: an append-only change ledger in the workspace
  (ledger\changes.jsonl) - deploys, mod updates, settings, MO2 writes and reverts with when, why, whose word, the files'
  old / new sha256 and the backup. `import` reads change notes (only change lines; quoted words and play lines never
  copied), MO2's automatic modlist backups (turned on / off, added, removed, moved) and *.bak copies, and backup folders;
  an import run twice adds nothing.
- `concord bisect --good S --bad S`: the ledger's changes between two sessions ranked against the bad session's symptom
  (crash / hang stacks, DLLs not applied, hook-map clashes, new Papyrus errors), with halving steps and the backups.
- `concord hooks`: the hook map - Address Library ids each SKSE DLL's code names (paired immediates, exact game
  addresses; ported from SKSE Address Tools' idscan) and each DLL's own patch lines since the last launch; two DLLs on
  one id flagged. Reads Address Library formats 1, 2 and 5 (Formats\AddressLibrary.cs).
- `concord session`: one play session's report (BlackBox, Papyrus groups and timings, crash families with their
  verdicts, DLL logs, SkyrimNet), diffed against the previous session with the ledger's changes in between.
- `concord saves`: save health - the .ess parsed whole (long Papyrus strings and their holders, stacks, queued calls),
  StorageUtil by key prefix, OK / RISKY / WILL CRASH; `--compare` shows what grew between two saves.
- `crashes` names each signature's crash family (rules\session.json); `cosave` adds StorageUtil by key prefix.
- MCP: concord_ledger, concord_bisect, concord_hooks, concord_session, concord_saves. Tests: DiagnoseTests.cs (+14).

### New tools, batch 2 (18 Dec 2026)

- **`settings find NAME`** (MCP concord_settings): one name across the game INIs as the engine resolves them, every
  mod's config files (the winning copy read from disk, so MO2's overwrite counts), MCM Helper defaults with the user's
  MCM\Settings file, SkyUI menu options, StorageUtil JSON settings (a JsonUtil type group is not part of the key) and
  the GMST / GLOB records of the active plugins (read straight from the plugins' GMST / GLOB groups, cached per plugin
  in cache\game-forms.json). Each match: the effective value, the file or plugin that wins, every copy.
- **`settings set NAME VALUE`**: stages the change into staging\settings-set\<folder> (an MO2 mod folder with
  meta.ini) through the delivery patcher, with a before/after diff in CHANGES.md. Nothing live is written; profile
  INIs are staged under profile\; GMST / GLOB get a record spec for houseCARL; SkyUI options are refused (save).
- **`refs NAME`** (concord_refs): who references a script, mod event, settings key, plugin or form - extends / uses
  the type / carried by a record / names it (every winning script's string table) / sends / listens / masters /
  distributor lines / config keys and values / MCM options / SkyrimNet actions and prompts.
- **`deadkeys [MOD...]`** (concord_deadkeys): settings keys nothing reads - dead, menu only, built from a prefix,
  read - over the scripts' string tables, the owning mod's DLLs and text files, and the SkyrimNet prompts.
- **`which --conflicts`**: only paths whose copies differ (size first, then SHA-256; loose files through the hash
  cache, archive copies read up to a budget); winner > loser counts; state\conflicts.md + .jsonl.
- **Hang / crash recorders**: `crashes` and `session` read SkyrimDiag's reports, The Watcher's capture folders and
  BlackBox Hang_*.txt copies (`--diag "A;B"`; default: the folders that exist).
- **MCP**: every tool carries annotations (readOnlyHint / destructiveHint / idempotentHint / openWorldHint, title);
  every answer ends with a freshness stamp (workspace, when inventory / deps / extract / records ran, when each file
  the answer names was written).
- **Update fixes**: houseCARL's own instance and profile are checked before any record read
  (records-source.json keeps the instance); a version-only change is listed ("version", no redo work); `update
  accept` builds the sheets first, and a baseline without sheets says so instead of "new settings"; plugins added /
  removed and distributor files changed are listed per mod, and a plugin added or removed asks for `concord records`.

### Ops tools (18 Dec 2026)

- `updates plan`: live Nexus versions (keyless GraphQL), changelog digest, redo steps from REDO_AFTER_UPDATE.md and the
  patch registry, safety tiers with reasons, held items, download lists.
- `release check`: privacy (account, user folders, local paths in DLL / PDB / zips), licence files, zip layout, shipped
  DLL = tagged source (PE compare, git tag state).
- `upstream`: tracker for findings in other authors' mods (still present, permission read, package, draft, sent).
- `skyrimnet budget`: rendered prompt sizes per category and section, template winners, submodule sizes.
- `papyrus lint`: Papyrus Pitfalls checks + speed patterns over every winning script.
- `assets`: winning-asset budget (formats, sizes, VRAM estimate, loose vs BSA, meshes).
- `deploy check` / `deploy guard`: a deploy list's hashes against live files; an MO2-write guard that only checks.
- MCP: concord_updates, concord_release, concord_upstream, concord_skyrimnet_budget, concord_papyrus_lint,
  concord_assets, concord_deploy. 217 tests.

### Backlog round (18 Dec 2026)

- Crash logs: a CrashLogger log whose header is an all-capitals `CALL STACK:` keeps its frames (the generic section
  rule took it first, so the stack came out empty).
- Menus houseCARL cannot decompile (AG_MCM, AcheronMCM, QuickLootIEMCM on the test lists) get their pages from the
  compiled code: OnPageReset's `page == "..."` / `page == Pages[n]` tests, carried into the helper functions it calls.
  Acheron 57 of 57 options and QuickLoot IE 101 of 101 now have a page (0 before). Catalog m1.14: the next extract
  re-reads every mod.
- `concord hccheck` also runs houseCARL's facegen family (dark faces: an NPC whose baked head, face texture and winning
  record come from different sources; `--no-faces` leaves it out) and, with `--dialogue`, the dialogue family seeded
  with every mod quest `records` found. MCP `concord_hccheck no_faces= dialogue=`. Errors / unbound counts unchanged.
- Tests 161.

### Speed on a 4,212-mod list (18 Dec 2026)

Measured on a large MO2 test profile (4,212 mods, 3,766 plugins; one mod's catalog is 643 MB of config keys). Same
outputs.

- `extract`: a cached mod's counts come from cache\extract-counts.json instead of parsing its whole catalog (6 s -> 0.03
  s), and the map carry + SKSE plugin check read catalogs without their config files for mods with no feature map
  (9-11 s -> 4-5 s). Warm extract 27 s -> 16 s.
- `menus`: reads only the catalogs' menus, side by side (8 s -> 1.2 s), and calls houseCARL 2.2.3's decompiler with
  `paths=` (its `pex=` was retired: 43 of 177 menu scripts failed to decompile, now 8, all Mutagen-unreadable ones the
  compiled-code reading covers). Warm menus 51 s -> 13-17 s.
- `records`, `menus`, the library commands: cache\hashes.json (~400k entries, 99 MB) is written only when the run
  hashed a file (~3 s a command). Inventory and extract still save and prune every time.
- Nexus facts: one page Nexus does not know made houseCARL fail the whole batch query, so no Nexus facts were
  refreshed on this list; that answer now takes the split-and-ask-again path (2,376 of 2,393 pages answered).
- `records`: houseCARL's row files (up to 150 MB each) are parsed side by side in file order; a reused records run
  21.5 s -> 13.6-15.4 s, outputs byte-identical.
- Tests 166.

### Fix round 2: settings files, other lists' logs, accuracy (18 Dec 2026)


- MCM Helper: the user's values are read from `MCM\Settings\<modName>.ini` (the MCM\Config folder name), not the
  display name, and from MO2's overwrite folder, where the game writes them in a stock setup (both were missed: `live=`
  showed the default). Deliveries name the right file. Catalog m1.15: the next extract reads the menus again.
- A crash log or Papyrus log of another MO2 instance is told by its SKSE plugin list: such crashes count against no
  mod, and `crashes` / `papyrus` say so (verify did since round 1).
- `dlls` lists every winning SKSE plugin, also one in overwrite or in a mod changed since the last extract (5 DLLs,
  among them SkyrimNet.dll, were missing and caused false "no DLL names this script" leads); an upper-case `.DLL`
  gets its SKSE log line.
- An `.esl` is light and a master whatever its header bits, as the engine reads it. LOOT's `file()` is true for a
  folder (a false "requires New Legion textures" error).
- INI section headers with a trailing comment (`[Display] ; note`) in the game INIs and in ModOrganizer.ini / meta.ini;
  a header with no `]` names no section.
- setup without houseCARL is a "missing" line, not a crash; houseCARL is also found at project scope, under
  `CLAUDE_CONFIG_DIR`, in a `.mcp.json` or as a Claude Code plugin; `CONCORD_HOUSECARL` is named in the error and README.
- `init` says when it moves the default workspace (and from where); the MCP server keeps its own default for its life.
  `init` without `--instance` lists the MO2 instances and profiles it finds.
- A value option without its value (`init --instance`) is a usage error, not the folder "true". `help CMD` and
  `CMD --help` print that command's usage and never run it.
- Commands that need no records name only the step they need ("run 'concord extract'"). A local-INI profile with no
  INIs yet says so. A console window gets UTF-8 too (its code page is restored after the run). `pex` leaves out the
  compiler's empty onBeginState / onEndState; `which` on an absent path says so; setup with an unknown game version
  says so.
- concord.exe rolls forward to a newer .NET major (`RollForward=LatestMajor`); the release zip is rebuilt (net10).
- Tests 195 (FixLaneTests.cs).

### Fix round: the menus crash and odd profile files (18 Dec 2026)


- The rare `AccessViolationException` in a warm `menus` run (inside Regex.Match) is gone: concord.exe now runs without
  background GC. The parser alone survived 61,000 parallel parses; the crash matched a .NET write-barrier race under
  background GC (dotnet/runtime#131476). It is also no slower: menus 12-13 s instead of 14-20 s, map auto the same or
  faster.
- modlist.txt / plugins.txt as a hand edit or a script leaves them: a mod listed twice counts once (inventory crashed),
  a line with no name is skipped (a bare `+` made the whole mods folder one mod), spaces around a line are trimmed,
  plugins.txt lines that name no plugin are skipped, a file not in UTF-8 is read as Latin-1. Each is said as a warning.
- A game folder that does not exist (a removed drive): setup says it (it crashed), and every command that builds the
  virtual Data folder stops with what to fix instead of reporting "master problems".
- An unknown profile names the profiles there. Piped or redirected output is UTF-8 (names with ü or 日本 were `?`).
- setup: houseCARL 2.2.3 is the tested release (it warned on every run); "MO2 running" says whether it is this instance.
- verify: flags a last game session that ran another list (most of its SKSE plugins are not in this one).
- `crashes`: "in a DLL this list does not have" instead of "in not found in Data\SKSE\Plugins". `pex` exits 1 when no
  named script is found. `companion check` outside the repository says it is a developer command.
- Tests 180 (FixLaneTests.cs).

### .NET 10 (2 Nov 2026)

- Concord targets .NET 10 (net10.0) instead of .NET 9, whose support ends on 10 Nov 2026; users install the .NET 10
  runtime. No package changes: K4os.Compression.LZ4.Streams, YamlDotNet and Tomlyn already run on it.

### Records round: the houseCARL check (21 Oct 2026)

- `concord hccheck [--errors-only] [--force]` (MCP `concord_hccheck`): houseCARL's check over the mod plugins -
  dangling references, missing masters, records it cannot read, and script properties never bound. Code settles the
  unbound properties the script fills itself, another script sets, the base game also leaves unbound, or the plugin
  leaves unbound on every record that carries the script; what is left is grouped per plugin as flags to verify.
  Dossiers (health), facts and the early report show it; the smoke run includes it. ~30 s, reused while the load
  order is unchanged.
- `records` reads the script list of a record houseCARL cannot parse straight from the plugin file (2 quests on the
  test list) and no longer warns about it.
- `records --force` keeps its reuse keys, so the next run is quick again.
- Archives: a plugin loads only `<plugin>.bsa` and `<plugin> - Textures.bsa`, as SSE does; other `<plugin> - X.bsa`
  files load only when an INI lists them.
- Tests 158.

### Field report fixes (21 Oct 2026)

From the first hand-checked run on "SkyrimNet Rebuild":
- `concord pex` (and every rendered call) shows a call argument built in a compiler temp as what it was made from, one
  assignment back: `AddItem(<(form)Gold001>, <Count / 2>)`, not `<::temp199>`.
- `concord pex` lists the mod events a script listens for, its handler, and what each sending script hands it:
  SendModEvent's strArg / numArg, or the values a ModEvent.Create sender pushes, named by the handler's parameters. An
  event no script sends by a literal name (a DLL, a computed name) says it cannot be traced.
- awareness.md lists the not-assessed mods by name.
- Nexus update check: a mod under houseCARL's lower-case "current" section no longer takes the OUTDATED verdict of the
  section above it (Embers XD 3.3.0); a cached wrong verdict is corrected from the file's category. A retired file
  that another installed mod needs in exactly this version (its requirement notes or page description name it) is
  "pinned": listed as kept, not as an update (The Dragonborn's Bestiary 1.4.0 under its 1.7.104 DLL patch).
- SkyrimNet layers / audit warn when an enabled plugin's min_skyrimnet_version is newer than the installed SkyrimNet,
  read from SkyrimNet.dll's own version (the base content's manifest lags behind it).
- SkyrimNet prompts: when most script-registered decorators are missing at once and either none came from Papyrus or
  Papyrus.0.log covers under 2 minutes, prompts.md opens with ONE CAUSE FOR ALL (the session ended before the scripts'
  init ran) instead of blaming each mod.
- Action eligibility decorators (e.g. ag_join_status) join the prompts never-registered check; actions.md names the
  registering script and links to prompts.md, and only warns when the session ended early.
- actions.md names the actions registered at runtime, explains `?` (SkyrimNet logged no category line for it), and
  lists the mods' RegisterAction calls that last session's log does not show.
- Triggers on an event type registered with RegisterEventSchema get a warning: SkyrimNet's docs do not say whether
  triggers see schema types (unknown; check with SkyrimNet's MCP validate_custom_trigger or in game).

### SkyrimNet 0.28 rc3: memory recall and audio (20 Oct 2026)

Checked against skyrimnet-beta28-rc3.zip and its devkit (read-only, against rc2; nothing installed):
- `concord skyrimnet recall` (part of `audit`; MCP `action=recall`) -> state\skyrimnet\recall.md / .json: the
  Decision Gate's state and its decisions route (OpenRouter `variants.decisions`), the new Memory.yaml recall
  settings against rc3's dashboard defaults, Record Recall Debug, Stream Audio against the TTS output format, `*` in
  carry-over audio tags (a bare `*`, or `*` on a build before rc3), the gate's log lines (runs, outcomes, time, a
  missing decisions route), and Fateless models (reported only; Concord never switches providers).
- The Decision Gate is the user's taste: a new question `ai.decision_gate`; `decide auto` sets it only from the
  answer, and the decision check refuses any other source. Record Recall Debug is off for play (rule B14).
- Settings rows for the rc3 keys get the dashboard's label, help, default and slider range when the file has none.
- Prompt audit: an override of decisions/memory_recall_gate.prompt that drops the memory question or the support
  questions is a problem (`drops-gate-question`, `drops-gate-support`).
- The SkyrimNet.log reader knows beta28 (the gate lines; every line it reads is still there). Crash reports say when a
  DLL has no .pdb beside it (rc3 ships none): the offsets are per build.

### AI to code: hotkey contexts, world verdicts, dead settings (20 Oct 2026)

Review 3 batch 5, the last one:
- `concord hotkeys` reads each clash candidate's OnKeyDown / OnKeyUp handler in the .pex: a menu test (IsInMenuMode,
  IsMenuOpen), a dialogue test (IsInDialogueWithPlayer, the Dialogue Menu), a SexLab / OStim scene test, a handler that
  lives only in a scene state, or a key registered only when a scene starts settles the key's context. A candidate
  whose contexts all come from the scripts is marked SETTLED (no clash when they differ); the rest stay for Claude.
- `concord skyrimnet worldcheck judge --file F` stores many verdicts at once, one `KEY verdict note` line each (MCP
  `action=worldcheck file=`); one load, one write, a bad line is named and the rest stored.
- `deliver build` takes the SkyrimNet settings 0.28 no longer reads out of SkyrimNet.yaml (one patched copy, a note per
  key), also when nothing else in the file was decided. Removal works on YAML scalars only; a decided value wins.

### Speed: work done once per run (20 Oct 2026)

Review 3 batch 4. Same results, measured on fixtures and synthetic data (real timings wait for the records round):
- `library decisions export | match` read the answers, the questions (every job file), the rule texts and adapters.json
  once per run, not once per mod: 150 synthetic mods, export 8.0 s -> 0.45 s, match 5.3 s -> 0.3 s.
- The world check builds one regex per name, not one per text x rule x name: 534 rules x 300 texts 826 -> 336 ms.
- The virtual Data folder finds each plugin's archives by an index: 1,504 plugins / 1,813 archives 176 -> 2 ms (every
  command builds it). Which archives load is unchanged.
- `decide auto` reads each mod's control table once for its three passes (and builds McmLinks once): 150 mods
  ~105 -> ~40 ms.
- `skyrimnet audit` reads SkyrimNet's settings rows once (was three times); chronicle and bridge checks / builds resolve
  SkyrimNet's content once (the chronicle check did it twice, its build three times).
- MCP server: a call stops after 20 minutes (`CONCORD_MCP_TIMEOUT_MIN` changes it; `concord_live` its wait plus 5
  minutes), and a cancelled call stops too; the child and its children are killed and the answer says so. An answer
  longer than 20,000 characters keeps its start and end; the whole text goes to `state\mcp-last-<tool>.txt`.

### Installer sync and companion source hash (20 Oct 2026)

- `deliver install` into an existing Concord profile now checks that it still matches the profile you play: the same
  enabled mods, the same active plugins, in the same order (Concord's own mods and the mods you ignore left out). Before,
  a mod you added later was missing from the Concord profile: its settings were delivered but never loaded, and
  `deliver verify` still passed. Now the install is refused with the list; `--resync` (MCP `resync=true`) copies your
  profile's lists into the Concord profile again, backed up first, and keeps Concord's own mods. `deliver verify`, and
  `bridge install` / `chronicle install`, report the same differences.
- Backup folders made in the same second no longer collide (`-2`, `-3` ...).
- Concord Companion carries a hash of the source it was built from (status.json and every result: "source"; inside the
  DLL after `ConcordCompanionSource:`). `companion package | check`, `setup` and `live status` compare it with the
  repository's companion source, so a DLL built from older source is caught although the version is the same. Without a
  repository beside concord.exe only the version is compared.

### Decision library and world year fixes (20 Oct 2026)

- The decision library stores only Claude's and your decisions. Rows `decide auto` made are recomputed on the other
  list for free, so "exact" now means Claude's work was reused. Adapters are stored only when Claude judged them.
- A taste decision rests on the answers that bear on its feature: the general taste questions and those about the
  jobs the feature does. Before, it rested on a hash of every "always" answer, including each ranking's own questions,
  so taste rows almost never matched on another list.
- A decision that keeps your own value, reused where you have none, now carries your value from the other list. Before,
  it wrote "keep", which kept this list's value and claimed it was yours.
- One rule for a real job candidate (`JobScan.Real`, score 10 or more) replaces ten copies. Ranking reuse now ignores
  low-score leads: a weak keyword hit no longer refuses reuse or makes the ranking provisional.
- The world check takes the latest year the pack names as the world's year, not the most-mentioned one. A pack that
  tells history no longer makes its own present year an error in bridges and the Chronicle.
- Library format concord-decision-library/2: older entries are skipped with a warning (export again).

### Config files: one INI line parser (20 Oct 2026)

- Extraction, the MCM Helper defaults and the config patcher read INI lines with one parser (Extract\IniLine.cs).
- A section header with a trailing comment (`[Player] ; you`) keeps its section. Before, its keys had no section, so
  one decision patched every key of that name, or the patcher appended a second `[General]`.
- A same-line comment starts at `;` or `#` after a space or tab, outside double quotes: `1.0<TAB>; seconds` reads
  `1.0`, `1 # flag` reads `1`, `"x ; y"` stays whole. A patch keeps the comment and its spacing.
- The patch self-check refuses a key the file holds on more than one line (a repeated section or key).
- Catalog m1.13: the next extract re-reads every mod's configs.

### Concord Companion packaging (20 Oct 2026)

- `tools\package-companion.ps1`: a clean build of ConcordCompanion.dll, then `release\ConcordCompanion-<version>.zip`,
  an MO2 archive whose root is the Data folder: `SKSE/Plugins/ConcordCompanion.dll` and its README and LICENSE in
  `SKSE/Plugins/ConcordCompanion/`.
- `concord companion package [--dll FILE] [--out DIR] | check [ZIP]` (Live\CompanionPackage.cs). The check reads the
  DLL itself:
  - x64, exports SKSEPlugin_Load and SKSEPlugin_Version;
  - the name and version inside SKSEPlugin_Version: ConcordCompanion, Concord's version;
  - no build paths;
  - the archive has exactly the three entries with `/` separators, the README names every requirement (SKSE, Address
    Library, MCM Bridge, MCM Helper, not with MCM Unlocked), the LICENSE is the GPL.
  A DLL of another version is refused.
- One version for both: the companion's CMakeLists.txt reads Concord.csproj's `<Version>` and passes it to the code
  (status.json, the log). `concord setup` reads the installed DLL's version, and `concord live status` the running
  companion's; both warn when it is not Concord's.
- `publish.ps1 -Package` adds the companion archive to Concord's release zip as `companion\` when it is there for that
  version (checked again).
- companion\README.md: requirements, install, build and package.

Tests (CompanionPackageTests.cs): a minimal PE file read back (name, version, exports; another version, a missing
export, a leaked path, not a PE file); the archive's layout, a refused DLL of another version leaving nothing behind, a
bad archive (backslash, extra entry, no LICENSE, requirements not named); the version taken from one place. Smoke and
MCP smoke were skipped (they read the MO2 profile live).

### Decision library (20 Oct 2026)

- `concord library decisions status | export [MOD...] [--to DIR] | match [MOD...] [--apply] [--from DIR]` (MCP
  `concord_library action=decisions-status | decisions-export | decisions-match`): settings decisions, adapters,
  reviewed job rankings and world verdicts of one list, reused on another only where code proves they still fit.
  The library is kept in the MO2 instance (`Concord\library\decisions`), shared by every profile.
- A settings decision is reused only when all of these hold:
  - its option is unchanged: kind, default, range, choices, what its handler writes, and a config key's comment;
  - an MCM option without known writes also needs the same menu script;
  - what it rested on holds here: the same answer, the same role in the job, the same rule text, the same own value,
    or for taste the same general answers;
  - its value still fits;
  - the row is still undecided here (`--apply` never overwrites a decision made here).
- Everything else goes back to `decide auto`, then Claude, with the reason. state\decision-library.md names the answers
  that would let more decisions match.
- A ranking is reused when the job's candidates here are the same mods by content, with the same criteria and the same
  answers, and it passes the ranking check. World verdicts are matched by their key, which is a hash of the text and
  the rule.
- Reused rows carry `library` (where they came from). The concord-decide skill runs the match before the queue.
  Tests 98 (DecisionLibraryTests.cs).

### World rules against bridges and the Chronicle (20 Oct 2026)

- `concord skyrimnet worldcheck` (also inside `skyrimnet world` / `audit`, `bridge check`, `chronicle check`; MCP
  `concord_skyrimnet action=worldcheck`): the world-rules pack's shared prompts are split into rule sentences with
  stable ids, and every text a bridge or Chronicle entry shows SkyrimNet is checked against them. Code decides banned
  terms (the pack's own "never say ..." plus `worldcheck ban TERM`), a year after the pack's own, and modern or game
  words in texts told as what happened. Claude gets only pairs of one text and one rule that share names, rare words
  or a topic (a few per text), and records a verdict per pair (`worldcheck judge KEY fits|bends|contradicts "note"`),
  kept until either text changes. A contradiction breaks the bridge or entry, so it does not build.
- `worldcheck` alone reads only the stored SkyrimNet state and the pack's own files: no profile or Data folder read.

### Archive index cache (19 Oct 2026)

- Every command that builds the virtual Data folder read the index of every loaded BSA again, and each MCP call is its
  own process. The indexes are now kept in `cache\bsa-index.bin` (one binary file, keyed by archive path, size and
  modification time): only an archive that changed is read. Safe to delete; a damaged file is rebuilt.
- The hash cache (`cache\hashes.json`) and the archive index cache drop the entries of files that no longer exist
  when they are saved; before, removed or renamed mods stayed in hashes.json for good.

### Review 2: the AI rules match the code (19 Oct 2026)

- `extract` writes the dependency state too (plugins, scripts, edges, health) and the loaded archives, as `inventory`
  and `deps` do: after mods change, `extract` alone (and `update status`, which runs it) left stale script summaries
  and edges behind, so an update's "dependents" missed new ones. `inventory` / `deps` on their own are not needed.
- A menu value whose choice text starts with a number ("4 hours") is that choice, not index 4 - in decisions, in the
  MCM Memory profile and in the MCM Recorder steps (SettingDecisions.MenuIndex). A plain number is still the index.
- `decide auto`, `decide queue` and `decide status`: job controls resolved through one index of the sheets instead of
  a scan of every row per control (about 25k rows normalised per control before).
- `decide queue --all` batch files carry the answer grammar and the rules line once at the top, not once per mod.
- `rules show jobs` prints one line per job (id, "!" for exclusive, group, name, about: ~2k tokens instead of the
  YAML's ~5k); `--full` (MCP `full=true`) prints the YAML with the match patterns.
- `rank draft` / `rank auto`: a mod the job scan missed whose current map tags the job is a candidate too ("found by
  its map") - Claude no longer looks for them in every map, and `rank auto` no longer calls a mod "the only one" while
  another map tags the job.
- `map status` points at the naming pass; `map status --estimate` shows the naming-pass estimate first. MCP
  `concord_map` takes `redo`, `batch` and `tier`.
- Skills: the concord skill maps with the naming pass by default (dossier mapping with concord-mapper agents only for
  the recheck tier, review maps and questioned maps); the job scan runs before mapping; concord-mapper has the recheck
  tier and no duplicated example; concord-rank says what `rank draft` already collects; the bridge skill records test
  results with `concord_test action=record`; smaller cleanups in the decide and chronicle skills.
- Tests 85.

### Review fixes (19 Oct 2026)

- `controls --all` and `map draft --all` no longer share an unsynchronised MCM-link cache across their parallel workers.
- A menu script whose slider helper calls itself no longer overflows the stack (`menus` / `extract` died without a message).
- `bridge check` ignores TODO in YAML comments: a written draft may keep its notes; a TODO value is still refused.
- `bridge draft` no longer crashes on a job decision naming a mod the profile does not have any more; one draft per
  feature, and the "spec exists" check targets the same plugin the draft does.
- Delivery builds never write outside the delivery folder (a config path with `..` or a drive fails that item).
- `rank propose` accepts `"confidence": null`. Faster library export / match (script index built once per run).
- Menu reading: two patterns held a stray backspace byte where a word boundary was meant (since 17 Oct), so an MCM
  option that stores through StorageUtil / JsonUtil / PapyrusUtil showed no write (taken for a button or left to Claude
  as untraced) and label updates counted as writes. Run `menus` again to pick it up.
- `rank propose` also fills `others` from the maps when Claude chose the owner (no clear leader): Claude no longer
  copies controls by hand.
- `decide auto` writes `decisions\adapters.json` itself: every file a menu exports and reads back only through one of
  its options, with that option as the button (the option whose handler runs the reading function, or the state option
  that reads it); an existing entry is never changed. Claude adds only `completeness`. On the test list's decompiled
  menus: 9 import files, 9 buttons found.
- `map check` warns about a roll in the mod's control table whose chance a setting sets while no random trigger of the
  map cites that setting, and names the feature that lists it as a control: the reviewer no longer checks every random
  trigger's chance by hand. On the test list's 592 stored maps: 34 warnings in 6 maps (25 point at the feature).
- Tests 80.

### Faster, facts only (19 Oct 2026)

- Code fills facts, Claude the judgements: `rank draft` leaves coverage to Claude (scored blind) and `rank propose`
  names a clear leader afterwards; queue items under an answer or a job decision are marked and need their own line.
- `bridge draft [MOD]`: a spec draft per feature a job decision leaves behind - entry points, signatures, quests,
  events and stages from the code; everything judged is TODO, and `bridge check` refuses TODO.
- `records` reads quest journal entries and alias names; `chronicle draft` shows them for each stage and role.
- Batches: `decide queue --all` writes batch files, one answer file answers a batch, `rank draft` takes several jobs.
- Parallel workers for the plugin: concord-decider and concord-drafter (same model by default).
- Tests 72.

### Cheaper AI steps (19 Oct 2026)

- `decide queue MOD | --all`: what is left to decide as numbered items, one line each, grouped by feature - sibling
  files and repeated options merged, the answers and job decisions that bear on the mod at the top. Reading every queue
  of the test list takes about a quarter of the tokens the full sheets took.
- `decide answer FILE`: exceptions-only answers - the items decided plus one "rest" line - expanded by code into one
  decision per setting, checked and stored; stale queues are refused.
- Code leaves buttons, information lines and the keys of menu export files as they are (345 rows on the test list).
- `rank auto`: code stores cooperative jobs and jobs with one candidate (30 of 61 on the test list). `rank draft` adds
  code scores for conflicts and a coverage proxy, and proposes a clear leader with the others' features filled in.
- Tests 68.

### Delivery, HUD, co-save, Chronicle (19 Oct 2026)

- Fixed (safety): `deliver install`, `bridge install` and `chronicle install` wrote into the profile you play and
  moved files out of MO2's overwrite folder, which every profile shares. Now `deliver install --to NAME` makes a new
  profile from the played one and installs only there; the others install only into a profile Concord made; overwrite
  files are reported, never moved.
- Game INI settings are delivered: each INI patched key by key from where the game reads it now, into the new profile.
- MCM options left for the manual list are written as a Concord Companion apply plan (`staging\delivery\
  live-apply.json`); `live apply` finds each menu's MCM Bridge id in the running game.
- Rule B11's other half: a message that reports a value a HUD widget shows (iWant Widgets, iWant Status Bars, SkyUI
  widgets) goes off, proven from both scripts' bytecode (the same getter, property or stored key).
- `concord cosave`: a save's SKSE co-save, read-only - which SKSE plugins keep data in it, the plugin list it was
  saved with against the profile now, the SKSE and game versions.
- Chronicle: second-hand knowledge (the `Concord_ChronicleTell` action; the listener knows what the teller knew, as
  hearsay) and the manual compaction tool (`chronicle compact plan | check | put`: facts kept verbatim and checked,
  originals archived, applied in game only where the entries still match). Compiled; not yet run in game.
- `map links --apply` writes the hand-offs the other side already names.
- DLL strings: log lines and code fragments are no longer taken for menu labels.
- Tests 63: fixture mods in a sandbox instance (sheets, update runs, library matching), the delivery builders, the
  installer's sandbox test, menu placement for live apply, co-save files, Chronicle compaction, HUD reads.

### Hardening (19 Oct 2026)

- Fixed: switches never take the next argument as a value; `map status` takes the workspace lock; a damaged state
  file names itself; MO2 INI values read as Qt writes them; unknown mod names fail with suggestions; missing steps
  name the next one; `live` stops at once when the game is not running; MCP calls checked against each tool's schema.
- Analyses that need no plugin records run before `records`.
- Code decides settings nothing else reaches (default kept): rows left for Claude on the test list 20,250 -> 10,802.
- Data from another profile is flagged: plugin records carry the profile they were read from; the SKSE log, Papyrus
  log and crash logs get the profile of their game session from MO2's logs; a crash from another profile no longer
  counts against a mod.
- MCM controls name their section when the page is unknown: 444 ambiguous map controls -> 23.
- Naming-pass maps carried by code are flagged for review when the mod's scripts changed but its draft did not.
- Rankings leave out scan hits whose map tags no feature with the job, and propose the owner when only one mod is left.
- New job `alternate_start`; proposed jobs (`new:<id>`) in maps become the job once it exists.
- Archived voice files are checked too; Settings Loader files give MCM options their live values; renames are also
  found by Nexus page; hotkey contexts; deferred answers listed where they are needed; status per stage.
- Secrets are also masked by the shape of their value (provider key formats), when the whole value is the key.
- Faster: all commands 238 s -> 185 s on the test list (facts, the DLL native scan, map status, extract).
- `live` stops at once when the game runs but the companion did not start in that session.
- Release: README, LICENSE, THIRD-PARTY-NOTICES, `publish.ps1 -Package` (a zip without the .NET runtime).
- 46 tests.
