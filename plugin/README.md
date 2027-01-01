# Concord Claude Code plugin

`plugin\` (`.claude-plugin\`, `skills\`) is the `concord` plugin of this release: Concord's code-only analyses (init,
setup, inventory, deps, extract, records, hccheck, menus, status, ignore, which, pex, strings, dlls, papyrus, loot,
nexus, audio, cosave, crashes, verify, report ingame / configs / gameini, update). It has skills only, no agents.

Skills: `concord` (check a list), `concord-diagnose` (logs, crashes, co-saves), `concord-inspect` (one lookup),
`concord-update` (what changed), `concord-mod-research` (a verdict with sources before any install),
`concord-mod-install` (MO2 download, staging, the MO2 change window, redo records) and `concord-plugin-release`
(archives, page pictures, the release check, a publish checklist that stops before every post).

## Requirements

- The Concord MCP server registered under the name `concord`:
  `claude mcp add concord -- <path>\concord.exe mcp`. The skills name `mcp__concord__concord_*` tools, so another
  server name breaks them.
- houseCARL with its MCP server (records, hccheck, menus; nexus works without it).
- After a new `concord.exe` build, reconnect the MCP server (`/mcp`) so the tool list is current.

## Skill layout

Every skill has: when to use, the exact commands (MCP and CLI), the steps, what "done" looks like, and what to do
when it fails.

## Installing from Concord's folder

The folder is a Claude Code marketplace (`.claude-plugin\marketplace.json`):
`claude plugin marketplace add "<Concord>\plugin"`, then `claude plugin install concord@concord`. Or let Concord run both:
`concord connect claude-code --part plugin --yes` (`--undo` uninstalls the plugin, then removes the marketplace).
