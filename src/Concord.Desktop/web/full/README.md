# web/full: the full version's pages (branch gui-full)

The later screens of Concord Desktop (DESIGN rounds 1-5, MVP_PLAN "Later"), built beside the slim release and wired to
nothing the slim release needs. Each screen lives in its own folder:

| Folder | Screens | Routes |
|---|---|---|
| `whichwins/` | Which mod wins: Home card + detail (lookup, override chain, pairs, counts, filterable list) | `#card/conflicts[/<file>[/<filter>]]` |
| `hotkeys/` | Hotkeys: Home card (normal, greyed without houseCARL) + detail (Concord's verdict per shared key, free keys) | `#card/hotkeys` |
| `allsettings/` | All settings: every setting of every mod, searchable; where it lives, how it can be changed; change, undo, compare | `#full/allsettings` |
| `changes/` | What changed: Home card + detail (changes since the accepted list, lost hand edits, Accept the list) | `#card/changes[/accept]` |
| `history/` | History: Changes (ledger, write down a change, import from MO2 backups), Decisions, Hand edits; bisect | `#history`, `#history/decisions`, `#history/edits`, `#history/record`, `#history/import`, `#history/bisect` |
| `tips/` | Tool tips (Needs / Works better with / Concord pairs these), folded under a tool row; review page | `#full/tips[/open]` |
| `install/` | Installing a dropped zip: drop zone, every state (check, nonet, wrong, other, unsafe, unpack, done, update, rollback, busy, remove, loose) | `#install[/<state>]` |
| `maintain/` | Maintenance: plugin slots (ESLifier slots / find / check), dark faces (darkface status / plan, apply / undo behind a confirm), ITM cleaned copies (itm status --json, itm plan, itm undo behind a confirm), xEdit Checks (xfix assets / stacked / keywords / gear / zrange / udr [--plan] --json; --apply and relevel stay on the command line), Recipes (recipe plan / apply / list / undo) and Plugin update (plugin update / write / changes / undo; in place stays on the command line), each behind a preview and a confirm | `#full/maintain` |
| `wontstart/` | Skyrim won't start: the first thing that stops the game, in which mod, with a button where Concord can help; then the rest, the eight checks and the logs | `#full/wontstart` |
| `takeout/` | Take a mod out: what needs the mod, and what it leaves in a save (takeout MOD --json); the last answer first | `#full/takeout` |
| `place/` | What changed this place: every mod that changes one place of the game, who wins and what is lost (place NAME --json) | `#card/place` |
| `recordclashes/` | Record clashes: what a mod lost to plugins loaded later, record by record, and what it took; the player's answers (own preview scenarios `rc-*`, listed in sample.js) | `#card/recordclashes` |
| `navmesh/` | Navmesh: the score, the worst places (whose navmesh wins, what a re-bake touches), long-distance routes (NVPP: navmesh plan nvpp), the bake pre-flight; all reads | `#full/navmesh` |
| `fixit/` | Fix it: what to install, the health fix plan (health plan --json), crash fixes: did it come back? (crash loop status / verify --json, checkin behind a confirm), broken links, load order changes | `#full/fixit` |
| `findpatches/` | Find patches between two or more picked mods, on this PC first, then on Nexus (patches find; the Internet question first). Links to the file's page only | `#full/findpatches` |
| `devbench/` | Run a test: DevBench's state, the test plans and their runs, the cell bisect's status (bisect cell status --json) | `#full/devbench` |
| `codex/` | Codex one click: server block, skills (+ optional AGENTS.md note, off by default; skipped with AGENTS.override.md), houseCARL block; undo by hash | `#full/codex[/server|guide|guide-override|housecarl|existing|undo-edited]` |

`preview.html` opens every page with the fake adapter and sample data (made-up names): `preview.html?scenario=normal|nohc|empty|old|override`.
`tests/pages.test.js` (node, no packages) renders every route in every scenario and runs the flows.

## How a page plugs in

Each `page.js` registers on `window.Concord.full`:
- `F.pages.push({ route: /regex/, render(ctx, parts) -> Promise<html>, bind?(root, ctx, parts) })`
- `F.homeCards.push({ id, order, render(ctx) -> Promise<html> })`

`ctx = { adapter, openModal(html, bind) -> Promise<closeValue>, closeModal(value) }`. The adapter is web A's interface
(web/js/core/adapter.js on gui-slim): every read, command, write token and link goes through it. Writes always ask for a
token from a confirm dialog first.

Shared parts other pages can reuse: `F.tips.html(tips | groups, { open })`, `F.install.dropZone(tool, exe)` +
`F.install.bindDrops(root, ctx)`, `F.codex.add(ctx, part)` / `F.codex.undo(ctx, part)`, `F.ledger.read(adapter)`.

## On merge with gui-slim

`_local/` holds minimal stand-ins, each marked "replace with web A's on merge": `util.js` (skipped when web A's util is
loaded), `fake-adapter.js`, `components.js` (detail frame, toast, generic buttons), `shell.js` (nav, router, modal, a Home
with only these cards), `start.js`, `concord.css` (a copy of the design's CSS). After the merge:
1. Load the page scripts from web A's index after its core; drop `_local/`.
2. Router: web A's router dispatches `F.pages` routes and appends `F.homeCards` to its Home (by `order`).
3. Modal: map `ctx.openModal` / `ctx.closeModal` to web A's dialog.
4. Sample data: move the `*/sample.js` files into web A's fake adapter data (same shapes).
5. Drops: the host's drop event on a tool row (route B) dispatches `concord-drop` with `{ target: "tool:<name>", path }`.
6. CSP: the pages use `style="..."` attributes like the mockup, so the host's CSP needs `style-src 'self' 'unsafe-inline'` (or the attributes move to classes).
7. Packaging: the host embeds `web\**\*` (Concord.Desktop.csproj). Before a release build, leave `web\full\tests\`, `preview.html` and `_local\` out of the embedded resources (an `EmbeddedResource Remove`; the host lane owns that file).

## In the window (full integration, 21 Dec)

The merge is done (lane guifullint1221): `web/index.html` loads `core.js`, the page scripts, `tips/tips-data.js` and
`plug.js` after web A's `main.js`; `_local/`, `tests/`, `preview.html` and every `sample.js` stay out of the exe
(`WebDevOnly` in Concord.Desktop.csproj) and serve only the preview and the page tests.
- `plug.js`: main.js's router asks `C.full.match(name, parts)`; the nav takes `C.navExtra()` / `C.navTools()`; Home appends
  `C.homeExtra(ctx)`; `ctx.openModal(html, bind)` resolves with the `data-close` value of the button pressed. A screen shows
  only when `concord capabilities` names what it reads (an older concord.exe keeps the slim window).
- `core.js` (was `_local/components.js`): `F.detail`, `F.toast`, `F.runRead`, `F.write(ctx, title, args)` (the host's token
  for exactly these arguments, then the plan through `C.app.startPlan`, resolved with the ended job), `F.lastJson`, and the
  readers `F.read.*` that turn the CLI's real shapes (lanes A, C, D, E) into the pages' (conflicts, hotkeys, decisions,
  install, codex, sessions).
- New screens: `devbench/` (Run a test: `devbench status --json`, `devbench run ID --json [--set]`), `perf/` (Performance
  mode: `perf status --json`, `perf explain`, `perf on|off`, `perf ab`).
- The window's CSP has no `'unsafe-inline'` for styles: the layout bits the mockup set inline are `data-fs="..."` rules in
  `full.css`; bar widths use web A's `data-pct`.
- Drops: a tool row's zone is `data-drop="tool:<name>"`; the host hands the dropped path back unchecked
  (`drop.route`), and `install/page.js` runs `tools install ARCHIVE --name NAME --dry-run --json` on it.

## The SkySteward cards (lane guistewardcards1221, 21 Dec)

`steward/` holds seven Home cards with detail views for the SkySteward port (from SkySteward by Piranha91): Patches you
already have (`#card/patches`), Saved Nexus pages (`#card/pages`, `/search/<q>`, `/<id>`), Patch search (`#card/search`),
Patch age (`#card/age`), Installs (`#card/installs`), Author advice (`#card/author`), Patch tracking (`#card/tracking`),
plus `steward/tools.js` (the 7-Zip, Concord Capture, WHAM and RIC rows' tips through web A's `C.toolRowLater`).
`common.js` has the card frame with its four states (not checked yet, greyed, error, normal), the newest-file and
folder reads (`adapter.list(dir, { folders: true })`), `runSteps` for read plans and `outcome(job)` for writes (a
Steward refusal ends with exit 2, which the job list counts as done). Reads: the hit lists in `state\patches\`,
`catalog ... --format json` through the CLI (the catalogue is outside the list), `decisions\patch-search\`,
`state\patches\age\`, `state\installs.json` (`installs show --json`), `decisions\author-reading\**\report-*.json`,
`decisions\patch-tracking\`. Writes (token + confirm): `catalog refresh stale` (asked behind the Internet switch: main.js
gate kind "catalog") and `patches review`. Each card shows only when `capabilities` names it (`steward-*`, `installs-json`).
