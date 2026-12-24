// Record clashes in a real browser: Google Chrome through its own debugging port, no packages (node 22 or later has
// WebSocket). Every state of the page, the clicks, the keyboard alone, and phone width. Run from web/full:
//   node tests/recordclashes.chrome.js [folder for screenshots]
// CONCORD_CHROME names another chrome.exe. Exit code 1 on any failure.
"use strict";
const fs = require("fs"), os = require("os"), path = require("path"), { spawn } = require("child_process"), { pathToFileURL } = require("url");
const PAGE = pathToFileURL(path.join(__dirname, "..", "preview.html")).href, SHOTS = process.argv[2];
const CHROME = process.env.CONCORD_CHROME || path.join(process.env.ProgramFiles || "C:\\Program Files", "Google", "Chrome", "Application", "chrome.exe");
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

let passes = 0, fails = 0;
const ok = (cond, name, extra) => { if (cond) passes++; else { fails++; console.log("FAIL " + name + (extra === undefined ? "" : "\n     " + JSON.stringify(extra))); } };

(async () => {
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), "concord-chrome-"));
  const chrome = spawn(CHROME, ["--headless=new", "--remote-debugging-port=0", "--no-first-run", "--no-default-browser-check", "--disable-extensions", "--hide-scrollbars", `--user-data-dir=${profile}`, "about:blank"], { stdio: "ignore" });
  try {
    const portFile = path.join(profile, "DevToolsActivePort");
    for (let k = 0; k < 100 && !(fs.existsSync(portFile) && fs.readFileSync(portFile, "utf8").includes("\n")); k++) await sleep(100);
    const port = fs.readFileSync(portFile, "utf8").split("\n")[0].trim();
    const target = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find((t) => t.type === "page");
    const ws = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((r, x) => { ws.onopen = r; ws.onerror = x; });
    let id = 0; const wait = new Map(), errors = [];
    ws.onmessage = (e) => { const m = JSON.parse(e.data);
      if (m.id) { const [r, x] = wait.get(m.id); wait.delete(m.id); if (m.error) x(new Error(m.error.message)); else r(m.result); }
      else if (m.method === "Runtime.exceptionThrown") errors.push(m.params.exceptionDetails.exception ? m.params.exceptionDetails.exception.description : m.params.exceptionDetails.text);
      else if (m.method === "Log.entryAdded" && m.params.entry.level === "error") errors.push(m.params.entry.text); };
    const send = (method, params) => new Promise((r, x) => { wait.set(++id, [r, x]); ws.send(JSON.stringify({ id, method, params: params || {} })); });
    for (const d of ["Page", "Runtime", "Log"]) await send(d + ".enable");

    const js = async (expression) => { const r = await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception.description); return r.result.value; };
    const until = async (expression, name) => { for (let k = 0; k < 60; k++) { if (await js(expression)) return true; await sleep(50); } ok(false, "waited for " + name); return false; };
    const size = (width, height) => send("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 1, mobile: false });
    let load = 0;
    const open = async (scenario, hash) => { await send("Page.navigate", { url: `${PAGE}?scenario=${scenario}&t=${++load}#${hash || "card/recordclashes"}` });
      await until(`location.search.includes("t=${load}") && !!document.body && !!document.body.dataset.rendered`, scenario); await sleep(150); };
    const text = () => js("document.querySelector('#rc').innerText");
    const click = (selector) => js(`(() => { const e = document.querySelector(${JSON.stringify(selector)}); if (!e) return false; e.click(); return true; })()`).then((r) => { ok(r, "there is a " + selector); return sleep(60); });
    const press = async (key, code, vk, shift) => { const p = { key, code, windowsVirtualKeyCode: vk, modifiers: shift ? 8 : 0 }; await send("Input.dispatchKeyEvent", Object.assign({ type: key === "Tab" ? "rawKeyDown" : "keyDown", text: key === "Enter" ? "\r" : key === " " ? " " : undefined }, p)); await send("Input.dispatchKeyEvent", Object.assign({ type: "keyUp" }, p)); await sleep(20); };
    const tabTo = async (test, name, max) => { for (let k = 0; k < (max || 60); k++) { await press("Tab", "Tab", 9); if (await js(`(() => { const e = document.activeElement; return !!e && !!(${test}); })()`)) return true; } ok(false, "Tab reaches " + name); return false; };
    // the whole page in one picture: the shell scrolls inside, so the window is made as tall as the content
    const shot = async (name, width, from) => { if (!SHOTS) return; fs.mkdirSync(SHOTS, { recursive: true });
      const h = await js("Math.ceil(document.querySelector('.content').scrollHeight + 160)"); await size(width || 1400, Math.min(h, 6000)); await sleep(120);
      const r = await send("Page.captureScreenshot", { format: "png" }); fs.writeFileSync(path.join(SHOTS, name + ".png"), Buffer.from(r.data, "base64")); await size(width || 1400, from || 900); };
    const BAD = /undefined|NaN|\[object |\bnull\b/, WORDS = /\boverrid|\bITM\b|subrecord|conflict loser|three-way/i;
    const clean = async (name) => { const t = await text(); ok(!BAD.test(t), name + ": no broken text", (t.match(BAD) || [])[0]); ok(!WORDS.test(t), name + ": plain words only", (t.match(WORDS) || [])[0]);
      ok(await js("!document.querySelector('#rc [style]')"), name + ": no inline style"); ok(!(await js("document.body.dataset.error || ''")), name + ": no script error");
      ok(await js("[...document.querySelectorAll('#rc button, #rc input')].every((b) => (b.getAttribute('aria-label') || b.innerText || (b.labels && b.labels[0] && b.labels[0].innerText) || '').trim())"), name + ": every control has a name"); return t; };

    await size(1400, 900);
    // ---------- the states ----------
    const states = [["normal", /Northern Roads/, "01-two-mods"], ["empty", /Not checked yet/, "02-not-checked-yet"], ["rc-none", /No mod picked/, "03-no-mod-picked"], ["rc-reading", /Reading your plugins/, "04-reading"],
      ["rc-noclash", /All 2 mods: nothing to look at/, "05-no-clashes"], ["rc-unreadable", /Not checked: 2 plugins[\s\S]*Broken Bridge\.esp/, "06-plugin-unreadable"], ["rc-changed", /Your mod list changed since this was read/, "07-list-changed"],
      ["rc-running", /Mod Organizer 2 is open/, "08-mod-organizer-running"], ["rc-big", /Small ones: /, "09-big-mod"], ["rc-quiet", /2 other mods: nothing to look at/, "09b-quiet-mods"], ["rc-decided", /changed since you decided[\s\S]*You asked for these later[\s\S]*Already answered/, "10-answered-before"]];
    for (const [sc, want, name] of states) {
      await open(sc); await sleep(100);
      const t = await clean(sc);
      ok(want.test(t), `${sc}: says so`, t.slice(0, 600));
      ok(/SkyPatcher or SPID/.test(t) && /Mutagen Conflict Check by ProxyTwisted/.test(t) && /ElminsterAU/.test(t), sc + ": the note on the running game and the credit line");
      ok(!/concord(\.exe)? clashes|command line/i.test(await js("document.querySelector('.content').innerText")), sc + ": no command to type");
      await shot(name);
    }
    for (const sc of ["nohc", "old", "override"]) { await open(sc); await clean(sc); }

    // ---------- the big mod: what the first view holds ----------
    await open("rc-big");
    const first = await js("({ cards: document.querySelectorAll('.rc-card').length, folds: document.querySelectorAll('.rc-fold').length })");
    ok(first.cards + first.folds <= 40, "big mod: the first view holds 40 lines at most", first);
    ok(await js("[...document.querySelectorAll('.rc-card details, .rc-card .rc-folded')].length === 0"), "big mod: nothing inside a card is open at first");
    console.log(`big mod, first view: ${first.cards} cards and ${first.folds} folded lines`);
    await js("[...document.querySelectorAll('.rc-fold > button')].find((b) => !b.closest('.rc-card') && /Small ones/.test(b.innerText)).click(), 1"); await sleep(80); ok((await js("document.querySelectorAll('.rc-folded .rc-card').length")) === 10, "big mod: a folded line opens to ten cards");

    // ---------- clicks ----------
    await open("rc-changed"); await click("[data-k=again]"); await until("!/Your mod list changed/.test(document.querySelector('#rc').innerText)", "Read again to clear the banner");
    await open("normal", "card/recordclashes/AI%20Overhaul%20SSE");
    let t = await text();
    ok(/change 1,522 of the same things/.test(t) && /3 changes of AI Overhaul SSE got lost, probably by accident/.test(t) && /596 more are normal/.test(t) && /13 more do not matter/.test(t), "AI Overhaul: the result in words", t.slice(0, 700));
    ok(!/Northern Roads/.test(t), "one mod in the address, one on the page");
    ok(!/\b[0-9A-F]{6}:|\.es[mpl]\b|REFR|NPC_/.test(await js("[...document.querySelectorAll('.rc-card')].map((c) => c.innerText).join(' ')")), "no ID, file name or record type on a closed card");
    ok(await js("[...document.querySelectorAll('.rc-card')].every((c) => c.querySelectorAll('.btn.primary').length === 1)"), "each open card has one coloured button, the advised one");
    // Details for mod authors: the ID, every value, every plugin
    await click(".rc-card .rc-fold > button"); t = await js("document.querySelector('.rc-card .rc-record').innerText");
    ok(/This thing comes from the base game/.test(t) && /Skyrim\.esm[\s\S]*the base game[\s\S]*AI Overhaul\.esp[\s\S]*your mod/.test(t) && /set: /.test(t), "the details: where it comes from, the chain, who set what", t);
    await shot("11-details");
    const line = (re) => js(`(() => { const b = [...document.querySelectorAll(".rc-fold > button")].find((x) => !x.closest(".rc-card") && ${re}.test(x.innerText)); if (!b) return false; b.click(); return true; })()`).then((r) => { ok(r, "there is a line " + re); return sleep(80); });
    const answers = () => js("document.querySelectorAll('[data-rc=answer]').length"), asked = await answers();
    await line("/are normal/"); t = await clean("normal ones"); ok(/Both mods changed the same thing/.test(t) && /did it on purpose/.test(t) && (await answers()) === asked, "the normal ones show their two parts and ask nothing"); await shot("12-normal-ones");
    await line("/do not matter/"); await clean("harmless ones"); ok((await answers()) === asked, "the harmless ones ask nothing"); await shot("13-harmless");
    await line("/The other way round/"); t = await clean("wins"); ok(/The other mods may miss these: 19/.test(t) && await js("!!document.querySelector('.rc-card [data-rc=other]')"), "the other way round: what the other mods may miss, and the way there"); await shot("14-the-other-way-round");

    // a value without a space (raw bytes, a long editor id) breaks inside its column, on a wide window and a phone
    for (const w of [1400, 390]) { await size(w, 900); await open("normal", "card/recordclashes/AI%20Overhaul%20SSE"); await click(".rc-card .rc-fold > button");
      const over = await js("(() => { const e = document.querySelector('.content'), b = document.querySelector('.rc-record .rc-fields td b') || document.querySelector('.rc-record .rc-fields td'); b.textContent = '0000803F47'.repeat(40); document.querySelector('.rc-card h4').textContent = 'DLC2EnchArmorStalhrim'.repeat(9); return e.scrollWidth - e.clientWidth; })()");
      ok(over <= 0, `${w} wide: a long value does not push the page sideways`, over); }
    await size(1400, 900); await open("normal", "card/recordclashes/AI%20Overhaul%20SSE");

    // an answer for a card, and one for a single thing of a card; both come back after a fresh drawing; the second press takes it back
    const CARD = ".rc-card > .rc-answers ", nth = (k, v) => js(`(() => { const b = document.querySelectorAll(".rc-card")[${k}].querySelector(":scope > .rc-answers [data-value=${v}]"); if (!b) return false; b.click(); return true; })()`).then((r) => { ok(r, `card ${k + 1} has ${v}`); return sleep(150); });
    await nth(0, "fine");
    ok(await js(`document.querySelector("${CARD}[data-value=fine]").getAttribute("aria-pressed") === "true"`) && /You said: leave it/.test(await text()), "a card: Leave it as it is");
    ok(/You have answered 1 of them/.test(await text()), "the result line counts it");
    await nth(1, "later");
    const saved = await js("window.Concord.full.ctx.adapter.read('decisions\\\\record-clashes.json')");
    ok(saved && saved.items.length >= 2 && saved.items.every((x) => /^AI Overhaul SSE\|[0-9A-F]{6}:.+\|.+\.es[mpl]$/.test(x.id) && x.now), "answers are stored per record with the three values' print", saved);
    ok(await js("document.querySelectorAll('.rc-done').length === 2"), "the answered cards stay in their place, dimmed"); await shot("15-just-answered");
    await nth(1, "later");
    ok((await js("window.Concord.full.ctx.adapter.read('decisions\\\\record-clashes.json')")).items.length === 1, "the same button takes the answer back");
    ok(await js(`(async () => { const b = () => document.querySelector(".rc-card > .rc-answers [data-value=later]"), on = () => b().getAttribute("aria-pressed"), a = window.Concord.full.ctx.adapter, read = a.read, old = await a.read("decisions\\record-clashes.json");
      b().click(); a.read = (f) => /record-clashes.json$/.test(f) ? Promise.resolve(old) : read.call(a, f);
      try { await window.Concord.full.ctx.rerender(); return on() === "true"; } finally { a.read = read; } })()`), "an answer on its way stays when the page is drawn again"); await sleep(900);
    await nth(0, "later"); await sleep(900); ok(await js(`document.querySelector("${CARD}[data-value=later]").getAttribute("aria-pressed") === "false"`), "and one press takes it back");
    // a refused write puts the button back
    await js("window.Concord.full.ctx.adapter.token = () => Promise.reject({ message: 'no' }), 1");
    await nth(1, "fine");
    ok(await js("document.querySelectorAll('.rc-done').length === 0") && /not saved/.test(await js("(document.querySelector('.toast') || {}).innerText || ''")), "a refused answer goes back and says so");

    // ---------- Put it back ----------
    const DEC = "window.Concord.full.ctx.adapter.read('decisions\\\\record-clashes.json').then((d) => ((d && d.items) || []).filter((x) => x.value === 'mine').length)";
    const RUNS = "window.Concord.full.ctx.adapter.log.filter((x) => x.run).map((x) => x.run.steps[0].args.join(' '))";
    const modal = () => js("document.querySelector('#scrim').classList.contains('on') ? document.querySelector('#modal').innerText : ''");
    const dialog = (re, name) => until(`document.querySelector('#scrim').classList.contains('on') && ${re}.test(document.querySelector('#modal').innerText)`, name);
    const shut = async () => { await click("#modal button[data-close]:not([data-close=undo])"); await sleep(150); };
    const MINE = ".rc-card > .rc-answers [data-value=mine]:not([disabled])", ASK = "/Put this back\\?/", WRITTEN = "/✔ Your patch is written/", patchLine = (re, name) => until(`${re}.test((document.querySelector('.rc-patch') || {}).innerText || '')`, name);
    await open("normal", "card/recordclashes/AI%20Overhaul%20SSE");
    await click(MINE); await dialog(ASK, "the preview"); t = await modal();
    ok(/is used again/.test(t) && /Your mods are not changed, and you can undo it/.test(t) && !BAD.test(t) && !WORDS.test(t) && !/\b[0-9A-F]{6}:/.test(t), "the preview says in plain words what it does", t.slice(0, 500)); ok(!/layout not known/.test(t), "the preview leaves out the writer's own note");
    ok(await js("document.activeElement.id === 'no'"), "the preview opens on Cancel");
    ok(!(await js(RUNS)).some((x) => /--yes/.test(x)) && (await js(DEC)) === 0, "a preview writes nothing"); await shot("40-preview");
    await click("#modal summary"); t = await modal(); ok(/In the game now/i.test(t) && /With the patch/i.test(t), "its details show every old and new value"); await shot("40b-preview-details");
    await shut(); ok((await js(DEC)) === 0 && await js("!document.querySelector('.rc-patch')"), "Cancel leaves everything as it was");
    await click(MINE); await dialog(ASK, "the preview again"); await click("#modal [data-close=ok]"); await dialog(WRITTEN, "the result"); t = await modal();
    ok(/Now turn it on/.test(t) && /nothing changes in the game/.test(t) && /press F5/.test(t) && await js("!!document.querySelector('#modal [data-close=undo]') && !!document.querySelector('#modal [data-ledger-link=\"5a4b3c2d1e0f\"]')"), "the result says how to turn it on, has its own Undo, and the History entry", t); await shot("41-written");
    ok(await js("!!document.querySelector('.rc-patch')"), "the page behind the window has the patch already");
    await shut(); await patchLine("/Not turned on in MO2 yet/i", "the patch's own line"); t = await clean("after a write");
    ok((await js(DEC)) === 1 && /Put back, not turned on in MO2 yet/i.test(t), "the card says how far it is");
    ok(await js("(() => { const c = [...document.querySelectorAll('.rc-card')].find((x) => x.querySelector('[data-rc=drop]')); return !!c && !c.querySelector('[data-value=fine]') && !c.querySelector('[data-value=later]'); })()"), "the card that was put back has Undo and no other answer"); await shot("42-patch-in-place");
    // the box with Undo is in sight from anywhere on the page
    await line("/are normal/"); await js("document.querySelector('#main').scrollTop = 1e6, 1"); await sleep(120);
    ok(await js("(() => { const b = document.querySelector('[data-rc=undo]').getBoundingClientRect(), e = document.elementFromPoint(b.left + b.width / 2, b.top + b.height / 2); return document.querySelector('#main').scrollTop > 200 && b.top >= 0 && b.bottom <= innerHeight && !!e && !!e.closest('[data-rc=undo]'); })()"), "scrolled to the end, the patch box and its Undo are still there"); await js("document.querySelector('#main').scrollTop = 0, 1"); await line("/are normal/");
    await click("[data-k=how]"); ok(/tick Concord - Record Choices Patch/.test(await js("document.querySelector('.rc-patch').innerText")), "How to turn it on opens the steps"); await click("[data-k=how]");
    // a second one: the new thing first, the earlier one counted
    await click(MINE); await dialog("/Already in your patch: 1 thing/", "the second preview"); await shot("43-second-preview"); await click("#modal [data-close=ok]"); await dialog(WRITTEN, "the second result"); await shut();
    ok((await js(DEC)) === 2, "two answers in one patch");
    // Undo on a card, then Undo in the window after a write
    await click(".rc-card [data-rc=drop]"); await dialog("/Take it back\\?/", "Undo on a card"); await shot("44-take-one-back"); await click("#modal [data-close=ok]"); await dialog("/✔ Take it back/", "it is taken back"); await shut();
    ok((await js(DEC)) === 1 && (await js(RUNS)).some((x) => /--drop --yes/.test(x)), "one answer left");
    await click(MINE); await dialog(ASK, "one more"); await click("#modal [data-close=ok]"); await dialog(WRITTEN, "written once more"); await click("#modal [data-close=undo]"); await dialog("/Take it back\\?/", "Undo this, in the window after a write"); await click("#modal [data-close=ok]"); await dialog("/✔ Take it back/", "undone from there"); await shut();
    ok((await js(DEC)) === 1, "Undo this took only the last one back");
    // undo the patch: the answers stay and can be written again
    await click("[data-rc=undo]"); await dialog("/^Undo your patch/", "the undo preview"); t = await modal(); ok(!/run it:|--apply/.test(t), "the undo preview shows no command to type"); ok(!/comes back/.test(t) && /every/.test(t), "Undo all says it takes every write back", t); await shot("45-undo"); await click("#modal [data-close=ok]"); await dialog("/✔ Undo/", "undone"); await shut();
    ok((await js(RUNS)).some((x) => /^xfix undo \S+ --all --apply$/.test(x)), "Undo all undoes all of them", (await js(RUNS)).slice(-2));
    await patchLine("/there is no patch right now/", "the line after an undo"); await clean("after undo"); await shot("46-after-undo");
    await click("[data-rc=remake]"); await dialog(ASK, "making it again"); await click("#modal [data-close=ok]"); await dialog(WRITTEN, "made again"); await shut();
    // the last one taken back takes the patch out
    await click(".rc-card [data-rc=drop]"); await dialog("/Take the patch out/", "the last one"); await click("#modal [data-close=ok]"); await dialog("/✔ Take it back/", "the patch is out"); await shut();
    ok((await js(DEC)) === 0 && await js("!document.querySelector('.rc-patch')"), "nothing left");

    // a patch in place, one record of it changed since
    await open("rc-patch"); await patchLine("/Not up to date/i", "the patch that is behind"); t = await clean("rc-patch");
    ok(/1 more is not in it yet/.test(t) && /changed since you decided/.test(t) && await js("!!document.querySelector('[data-rc=drop]')"), "the page says what differs, and a changed one can be taken out", t.slice(0, 900)); await shot("48-patch-behind");
    await click("[data-rc=remake]"); await dialog("/Changed since you decided/i", "the preview names it"); await shot("49-changed-since"); await shut();

    // Mod Organizer runs: off, with the reason, and "Check again" looks again
    await open("rc-running"); await until("/Mod Organizer 2 is open/.test(document.querySelector('#rc').innerText)", "Mod Organizer 2 runs");
    ok(await js("![...document.querySelectorAll('[data-value=mine]')].some((b) => !b.disabled)") && /Close Mod Organizer 2 first/.test(await text()), "Put it back is off while Mod Organizer 2 runs, and says why");
    await js("window.Concord.full.ctx.adapter.scenario = 'normal', 1"); await click("[data-rc=status]"); await until("!/Mod Organizer 2 is open/.test(document.querySelector('#rc').innerText)", "I closed it"); ok(await js("[...document.querySelectorAll('[data-value=mine]')].some((b) => !b.disabled)"), "closed: Put it back works again");
    // the list moved between the preview and the yes
    await open("rc-moved"); await click(".rc-card > .rc-answers [data-value=mine]:not([disabled])"); await dialog(ASK, "a preview that gets old"); await click("#modal [data-close=ok]"); await dialog("/Not done/", "the refusal"); ok(/changed since the preview/.test(await js("document.querySelector('#modal').textContent")) && (await js(DEC)) === 0, "a list that moved: nothing written, and it says so"); await shot("50-list-moved"); await shut();
    ok(await js("[...document.querySelectorAll('[data-value=mine]')].some((b) => !b.disabled)"), "and the buttons work again");
    // the host refuses the token: nothing is written
    await open("normal", "card/recordclashes/AI%20Overhaul%20SSE"); await js("window.Concord.full.ctx.adapter.token = () => Promise.reject({ message: 'no' }), 1");
    await click(".rc-card > .rc-answers [data-value=mine]:not([disabled])"); await dialog(ASK, "a preview without a token"); await click("#modal [data-close=ok]"); await sleep(200); ok((await js(DEC)) === 0 && !(await js(RUNS)).some((x) => /--yes/.test(x)), "no token, no write");
    // Windows set to light: the window keeps its one dark look, and every word stays readable
    await send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: "light" }] }); await open("rc-patch"); await clean("Windows set to light"); await shot("51-windows-light"); await send("Emulation.setEmulatedMedia", { features: [] });

    // ---------- keyboard alone ----------
    await open("rc-none");
    await tabTo("e.id === 'rc-search'", "the search box");
    for (const c of "thauma") await send("Input.dispatchKeyEvent", { type: "char", text: c });
    await sleep(60); ok((await js("document.querySelectorAll('[data-rc-pick]').length")) === 1, "typing narrows the list"); await shot("16-pick-mods");
    await tabTo("e.dataset.rcPick === 'Thaumaturgy'", "the mod's tick box", 4); await press(" ", "Space", 32);
    ok(await js("document.activeElement.dataset.rcPick === 'Thaumaturgy' && document.activeElement.checked"), "Space ticks it and the focus stays");
    await tabTo("e.dataset.rc === 'show'", "Show clashes", 5); await press("Enter", "Enter", 13); await until("/569 changes of Thaumaturgy got lost/.test(document.querySelector('#rc').innerText)", "the picked mod to be read");
    await tabTo("e.dataset.rc === 'toggle' && /Details for mod authors|Show each/.test(e.innerText)", "a card's closed line"); await press("Enter", "Enter", 13);
    ok(await js("document.activeElement.dataset.rc === 'toggle' && document.activeElement.getAttribute('aria-expanded') === 'true'"), "Enter opens a line and the focus stays on it"); await press("Enter", "Enter", 13);
    await tabTo("e.dataset.rc === 'answer' && e.dataset.value === 'fine'", "Leave it as it is"); await press("Enter", "Enter", 13); await sleep(200);
    ok(await js("document.activeElement.dataset.rc === 'answer' && document.activeElement.getAttribute('aria-pressed') === 'true'"), "an answer by keyboard keeps the focus on its button", await js("document.activeElement.outerHTML.slice(0, 200)"));

    // the page stays where it was scrolled to when the answer is saved
    await open("normal"); await js("document.querySelector('#main').scrollTop = 900, 1"); await sleep(60); const y = await js("document.querySelector('#main').scrollTop");
    await js("(() => { const b = [...document.querySelectorAll('.rc-card > .rc-answers [data-value=fine]')].find((x) => x.getBoundingClientRect().top > 100); b.focus({ preventScroll: true }); b.click(); })(), 1"); await sleep(250);
    ok(Math.abs((await js("document.querySelector('#main').scrollTop")) - y) < 5, "the page does not jump when an answer is saved", [y, await js("document.querySelector('#main').scrollTop")]);

    // ---------- phone width ----------
    await size(390, 844);
    for (const [sc, name] of [["normal", "20-phone"], ["rc-none", "21-phone-pick"], ["rc-big", "22-phone-big-mod"], ["rc-unreadable", "23-phone-unreadable"]]) {
      await open(sc); await clean(sc + " at 390");
      const wide = await js("(() => { const m = document.querySelector('#main'); return { page: document.documentElement.scrollWidth, main: m.scrollWidth - m.clientWidth, out: [...document.querySelectorAll('#rc *')].filter((e) => e.offsetParent && !e.closest('thead') && e.getBoundingClientRect().right > 391).slice(0, 5).map((e) => e.className || e.tagName) }; })()");
      ok(wide.page <= 390 && wide.main <= 0 && !wide.out.length, sc + " at 390: nothing sticks out sideways", wide);
      ok(await js("[...document.querySelectorAll('#rc button')].filter((b) => b.offsetParent && !b.classList.contains('rc-x')).every((b) => b.getBoundingClientRect().height >= 30)"), sc + " at 390: buttons are big enough to tap");
      await shot(name, 390, 844);
    }

    await open("rc-patch"); await until("/Not up to date/i.test(document.querySelector('#rc').innerText)", "the patch line on a phone"); await shot("24-phone-patch", 390, 844); await click("[data-rc=remake]"); await dialog(ASK, "the preview on a phone");
    { const m = await js("(() => { const m = document.querySelector('#modal'), p = m.querySelector('.rc-preview'), r = m.getBoundingClientRect(); return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, side: p.scrollWidth - p.clientWidth }; })()"); ok(m.left >= 0 && m.right <= 391 && m.side <= 0, "the preview fits a phone's width", m); ok(await js("(() => { const b = document.querySelector('#modal [data-close=ok]'); b.scrollIntoView(); const r = b.getBoundingClientRect(); return r.top >= 0 && r.bottom <= 845; })()"), "its Write button can be reached on a phone"); await shot("25-phone-preview", 390, 844); await shut(); }

    // Home's card
    await size(1400, 900); await open("normal", "home"); ok(await js("[...document.querySelectorAll('a.card')].some((c) => /Record clashes/.test(c.innerText) && /126 changes got lost, probably by accident/.test(c.innerText))"), "Home's card counts both mods"); await shot("30-home-card");
    ok(!errors.length, "no error in Chrome's console", errors.slice(0, 5));
    await send("Browser.close").catch(() => null);
  } catch (e) { ok(false, "the run itself", String(e && e.stack || e)); }
  finally { chrome.kill(); await sleep(500); try { fs.rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { /* Chrome still holds it; Windows clears its temp folder */ } }
  console.log(`${passes} passed, ${fails} failed`);
  process.exit(fails ? 1 : 0);
})();
