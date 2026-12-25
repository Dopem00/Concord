Concord Desktop - the optional window for Concord
=================================================

Concord Desktop shows Concord's checks of your Mod Organizer 2 list in a window: crashes, saves, SKSE plugins, the
plugin check and updates, each with what it is, why it matters and what to do. It is optional. Concord itself (the
command line, and your AI app if you use one) works the same without it.

Install
- It is in the Concord download. The download holds one Concord folder: unzip it first, drag that folder wherever you like
  and keep its files together. The app folder in it holds the program's own files. You never need to open it.
  Do not start it from inside the zip: nothing happens then.
- Keep it outside your Mod Organizer 2 folder. Your notes go into a Concord folder there,
  and the two should not be one folder.
- You have an older Concord: close its window and your AI app. In the old Concord folder delete "plugin" and, if it is
  there, "companion" (move files of your own out first). Then open the Concord folder in the new zip and copy everything
  in it into your old folder. Say yes to replacing files. Windows says a file is in use? A check may
  still be ending. Wait a minute and press "Try again". Never press "Skip": old and new files would be mixed.
  0.2.1 and older kept about 240 files at the top of the folder. They are not used any more, and you can delete them: every .dll and .json file at
  the top. Keep the tools folder.
- Start ConcordDesktop.exe. The first start asks how you use Concord, finds your Mod Organizer 2 and its profiles, and
  lists what Concord needs and what each optional tool adds.
- Windows may say that it does not know this program, because it is not signed. If you got it from Concord's Nexus, GitHub
  or Dwemer page, click More info, then Run anyway.

What it needs
- Windows 10 or 11, 64-bit.
- .NET: nothing to install, it is inside the download.
- Microsoft Edge WebView2 Runtime. It comes with Windows 11 and is usually there on Windows 10. If it is missing, the
  window says so with a link.
- concord.exe of the same Concord release, which the download brings. An older one: the window says so and links the page.
Without WebView2 the window does not start, and nothing else is affected: your AI app (Claude Code, Codex) and the
command line use concord.exe, which does not need it.
If double-clicking concord.exe only flashes a black box, files are missing beside it: unzip the whole download again
and keep the folder together.

Helper tools (houseCARL, ReSaver++)
- Download the tool and drop its zip on the window. Concord puts it into its tools folder and starts it once to see
  that it answers. A folder you unpacked already can be dropped too.
- houseCARL: do not run houseCARL-Setup.exe. It is only for AI apps. Drop the zip, Concord does the rest.

A button in Mod Organizer (optional)
- In the setup, or in Settings > Your list, "Add a button" puts Concord into Mod Organizer's Tools menu. It opens this
  window for the list and profile you have open there. The window shows the exact files first, and Remove deletes them.
- Close Mod Organizer and start it again afterwards. It looks for new plugins only when it starts.

What it does and does not do
- Every check is a concord.exe command; the window shows the command when you turn on Settings > Show commands.
- Your game, your saves and Mod Organizer are never changed by a check. A cleaned save copy (ReSaver++) and your
  crash verdicts are written only after you confirm them in a dialog, and only into Concord's own notes folder.
- It can also, each on your click: add Concord to an AI app or remove it, install or remove a helper tool in Concord's
  tools folder, add its button to Mod Organizer's plugins folder or remove it, and save your own notes and choices in
  the workspace.
- It can also repair things in your list, each after a preview and your yes: write a patch into its own new mod folder, or
  turn a mod or plugin on or off or move it. Undo takes it back. For a mod or plugin turned on, off or moved, Undo works
  until you open Mod Organizer again.
- Nexus is asked only when Settings > Internet allows it (Ask me each time is the default). Never also keeps the
  command line and your AI app offline; with Ask or Allow, their checks ask Nexus by themselves
  (no account, no key). Settings > Internet lists every lookup and what it sends.
- Concord downloads something only when you press "Install it for me" (houseCARL) or "Update" (houseCARL or WHAM), from its
  author's GitHub page. About once a day it asks GitHub if a newer one is out. By default it asks you first.
- The window keeps its own settings in %LOCALAPPDATA%\Concord\gui. It never changes which list the command line and
  your AI app use.

Start again, or remove Concord
- Start again with a list: Settings > Concord's data > Start fresh.
- Remove Concord: first press Settings > Concord's data > Remove Concord's data, then delete the Concord folder you
  unzipped. If you only delete the folder, Concord's notes stay in Mod Organizer's folder and in AppData.
  REMOVE.txt has the steps.

Licence: GPL-3.0 (see LICENSE and NOTICE). Other parts and their licences, including the Microsoft Edge WebView2 SDK:
THIRD-PARTY-NOTICES.md.
