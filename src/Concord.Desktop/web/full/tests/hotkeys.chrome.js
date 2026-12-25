// The hotkey page in a real browser, as recordclashes.chrome.js: no key, one mod, 300 mods, the keyboard alone, and
// Windows at 150 percent. Run from web/full: node tests/hotkeys.chrome.js [folder for screenshots]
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
    const open = async (scenario, hash) => { await send("Page.navigate", { url: `${PAGE}?scenario=${scenario}&t=${++load}#${hash || "card/hotkeys"}` });
      await until(`location.search.includes("t=${load}") && !!document.body && !!document.body.dataset.rendered`, scenario); await sleep(150); };
    const press = async (key, code, vk, shift) => { const p = { key, code, windowsVirtualKeyCode: vk, modifiers: shift ? 8 : 0 }; await send("Input.dispatchKeyEvent", Object.assign({ type: key === "Tab" ? "rawKeyDown" : "keyDown", text: key === "Enter" ? "\r" : key === " " ? " " : undefined }, p)); await send("Input.dispatchKeyEvent", Object.assign({ type: "keyUp" }, p)); await sleep(20); };
    const tabTo = async (test, name, max) => { for (let k = 0; k < (max || 60); k++) { await press("Tab", "Tab", 9); if (await js(`(() => { const e = document.activeElement; return !!e && !!(${test}); })()`)) return true; } ok(false, "Tab reaches " + name); return false; };
    // the whole page in one picture: the shell scrolls inside, so the window is made as tall as the content
    const shot = async (name, width, from) => { if (!SHOTS) return; fs.mkdirSync(SHOTS, { recursive: true });
      const h = await js("Math.ceil(document.querySelector('.content').scrollHeight + 160)"); await size(width || 1400, Math.min(h, 6000)); await sleep(120);
      const r = await send("Page.captureScreenshot", { format: "png" }); fs.writeFileSync(path.join(SHOTS, name + ".png"), Buffer.from(r.data, "base64")); await size(width || 1400, from || 900); };

    const main = () => js("document.querySelector('#main').innerText"), up = (sel) => js(`(() => { const e = document.querySelector(${JSON.stringify(sel)}); return !!e && e.checkVisibility({ contentVisibilityAuto: true }); })()`);
    await size(1400, 900);

    // ---------- no key, one mod, 300 mods ----------
    await open("hk-none"); let t = await main();
    ok(/No hotkeys found/.test(t) && !/Press Change key|undefined|NaN/.test(t), "no key at all: says so, and asks for nothing", t.slice(0, 500)); await shot("hk-none");
    await open("hk-none", "home"); ok(await js("[...document.querySelectorAll('a.card')].some((c) => /Hotkeys/.test(c.innerText) && /No hotkeys found/.test(c.innerText) && !/No clashes/.test(c.innerText))"), "no key at all: Home's card is no all-clear");
    await open("hk-one"); t = await main();
    ok(/No clashes/.test(t) && !/one of the two mods/.test(t), "one mod: no clash, and nothing about two mods", t.slice(0, 500)); await shot("hk-one");
    await open("hk-many"); t = await main();
    ok(/20 keys do two things/.test(t) && /40 keys to try in the game/.test(t) && /Find a mod or a key, and change it \(300\)/.test(t), "300 mods: counted", t.slice(0, 500));
    ok(!/one of the two mods/.test(t), "five mods on one key: not 'one of the two mods'"); await shot("hk-many");
    ok(await js("(() => { const names = [...document.querySelectorAll('#main [data-hk-change]')].map((b) => b.getAttribute('aria-label') || b.innerText); return new Set(names).size > 250; })()"), "300 mods: every Change key button says whose key it is");

    // ---------- the keyboard alone ----------
    await open("normal"); await js("document.activeElement && document.activeElement.blur()");
    await tabTo("e.matches('[data-part=hk-clash] [data-hk-change]')", "the clash's Change key button", 90);
    await press("Enter", "Enter", 13); await until("!!document.querySelector('#modal [data-keypress]')", "the dialog");
    await press("Escape", "Escape", 27); await until("!document.querySelector('#modal [data-keypress]')", "Escape closes the dialog");
    ok(await js("!!document.activeElement && document.activeElement.matches('[data-hk-change]')"), "the focus is back on the button");
    await tabTo("e.tagName === 'SUMMARY' && !!e.closest('[data-part=hk-keys]')", "the folded list", 90);
    ok(!(await up("[data-hk-find]")), "the list is folded"); await press(" ", "Space", 32); await sleep(80); ok(await up("[data-hk-find]"), "Space opens it");
    await tabTo("e.matches('[data-hk-find]')", "the search", 5);
    await send("Input.insertText", { text: "F6" }); await sleep(80); ok(/Quick equip/.test(await js("document.querySelector('[data-hk-list]').innerText")), "the search answers");
    await js("window.Concord.full.ctx.rerender()"); await sleep(300); ok(await up("[data-hk-find]") && await js("document.querySelector('[data-hk-find]').value === 'F6'"), "drawn again: still open, with the search");

    // ---------- Windows at 150 percent, and a small window at 150 percent ----------
    for (const [w, h] of [[1280, 720], [853, 560]]) for (const sc of ["normal", "hk-many"]) {
      await size(w, h); await open(sc); await js("document.querySelectorAll('#main details').forEach((d) => { d.open = true; })"); await sleep(150);
      const wide = await js("(() => { const m = document.querySelector('#main'), r = m.getBoundingClientRect(); return { page: document.documentElement.scrollWidth - innerWidth, main: m.scrollWidth - m.clientWidth, out: [...m.querySelectorAll('button, p, td, h3, summary')].filter((e) => e.offsetParent && e.getBoundingClientRect().right > r.right + 1).length }; })()");
      ok(wide.page <= 0 && wide.main <= 0 && !wide.out, `${sc} at ${w}: nothing sticks out sideways`, wide);
      if (sc === "normal") await shot("hk-" + w, w, h);
    }
    ok(!errors.length, "no error in Chrome's console", errors.slice(0, 5));
    await send("Browser.close").catch(() => null);
  } catch (e) { ok(false, "the run itself", String(e && e.stack || e)); }
  finally { chrome.kill(); await sleep(500); try { fs.rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { /* Chrome still holds it; Windows clears its temp folder */ } }
  console.log(`${passes} passed, ${fails} failed`);
  process.exit(fails ? 1 : 0);
})();
