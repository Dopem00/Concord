Concord's tools folder
======================

Unzip each standalone tool into its own folder here (tools\houseCARL\, tools\ReSaver++\, ...), so their files
never overwrite each other. Concord finds each one by its program file, up to three folders down, so a zip
unpacked into its own folder works as it is:

  houseCARL         housecarl-mcp.exe      https://www.nexusmods.com/skyrimspecialedition/mods/181738
  ReSaver++         resaverpp-cli.exe      https://www.nexusmods.com/skyrimspecialedition/mods/196293
  ffmpeg            ffmpeg.exe             https://ffmpeg.org/download.html
  Papyrus Pitfalls  papyrus-pitfalls.exe

Example: tools\houseCARL\housecarl\server\housecarl-mcp.exe

A tool kept somewhere else: concord tools set <name> <path> (the program file or its folder).
A houseCARL folder next to Concord's own folder is found too.
`concord tools` shows where each tool was found; `concord setup` checks them.

Only tools you download and unzip yourself go here. Mods you install through MO2 (DevBench, SkyLink,
Concord Companion, the MCM tools) stay in MO2; Concord finds them through your profile.
AI app users can keep houseCARL installed in their AI app instead; Concord finds it there too.
