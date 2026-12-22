Concord Desktop - the optional window for Concord
=================================================

Concord Desktop shows Concord's checks of your Mod Organizer 2 list in a window: crashes, saves, SKSE plugins, the
plugin check and updates, each with what it is, why it matters and what to do. It is optional. Concord itself (the
command line, and your AI app if you use one) works the same without it.

Install
- It is in the Concord download, beside concord.exe. The download holds one Concord folder: drag it wherever you like and keep its files together.
- Start ConcordDesktop.exe. The first start asks how you use Concord, finds your Mod Organizer 2 and its profiles, and
  lists what Concord needs and what each optional tool adds.

What it needs
- Windows 10 or 11, 64-bit.
- .NET 10 Desktop Runtime. Windows says so with a download link if it is missing.
- Microsoft Edge WebView2 Runtime. It comes with Windows 11; the window says so with a link if it is missing.
- concord.exe of the same Concord release in the same folder. An older one: the window says so and links the page.
Without the two runtimes the window does not start, and nothing else is affected: your AI app (Claude Code, Codex)
and the command line use concord.exe, which needs only the .NET 10 Runtime.

What it does and does not do
- Every check is a concord.exe command; the window shows the command when you turn on Settings > Show commands.
- Your game, your saves and Mod Organizer are never changed by a check. A cleaned save copy (ReSaver++) and your
  crash verdicts are written only after you confirm them in a dialog, and only into Concord's own notes folder.
- It can also, each on your click: add Concord to an AI app or remove it, install or remove a helper tool in Concord's
  tools folder, and save your own notes and choices in the workspace.
- Nexus is asked only when Settings > Internet allows it (Ask me each time is the default). Never also keeps the
  command line and your AI app offline; with Ask or Allow, their checks ask Nexus by themselves
  (no account, no key). Settings > Internet lists every lookup and what it sends.
- The window keeps its own settings in %LOCALAPPDATA%\Concord\gui. It never changes which list the command line and
  your AI app use.

Remove
- Delete ConcordDesktop.exe and, if you like, %LOCALAPPDATA%\Concord\gui and %LOCALAPPDATA%\Concord\WebView2.

Licence: GPL-3.0 (see LICENSE and NOTICE). Other parts and their licences, including the Microsoft Edge WebView2 SDK:
THIRD-PARTY-NOTICES.md.
