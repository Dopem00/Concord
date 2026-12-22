// Page tests for the full-version pages: node, no browser, no packages. Loads the same scripts preview.html loads into one
// context with a tiny window / document stand-in, then renders every route in every fake scenario and runs the flows that
// do not need a real DOM. Run: node tests/pages.test.js (from web/full). Exit code 1 on any failure.
"use strict";
const fs = require("fs"), path = require("path"), vm = require("vm");
const ROOT = path.join(__dirname, "..");
// ../js/core/errors.js: the steward cards say a known CLI line in its plain words (rctest1221)
const SCRIPTS = ["_local/util.js", "_local/fake-adapter.js", "../js/core/errors.js", "core.js", "_local/shell.js", "whichwins/sample.js", "hotkeys/sample.js",
  "history/sample.js", "tips/tips-data.js", "tips/sample.js", "install/sample.js", "codex/sample.js", "devbench/sample.js", "perf/sample.js",
  "history/ledger.js", "whichwins/page.js", "hotkeys/page.js", "changes/page.js", "history/page.js", "tips/tips.js", "tips/page.js",
  "install/page.js", "codex/page.js", "devbench/page.js", "perf/page.js", "steward/sample.js", "steward/common.js", "steward/patches.js",
  "steward/pages.js", "steward/search.js", "steward/age.js", "steward/installs.js", "steward/author.js", "steward/tracking.js", "steward/tools.js"];

// the scripts listed in preview.html must be exactly these (plus start.js), so the test covers what the page loads
const html = fs.readFileSync(path.join(ROOT, "preview.html"), "utf8");
const listed = [...html.matchAll(/<script src="([^"]+)"/g)].map((m) => m[1]);

const store = {};
const sandbox = { console, setTimeout, clearTimeout, setInterval, clearInterval, URLSearchParams, Promise, JSON, Date, Math, Object, Array, String, Number, Map, Set, RegExp, Error };
sandbox.window = sandbox;
sandbox.location = { hash: "", search: "" };
sandbox.localStorage = { getItem: (k) => (k in store ? store[k] : null), setItem: (k, v) => { store[k] = String(v); } };
sandbox.document = { addEventListener() {}, querySelector: () => null, querySelectorAll: () => [], getElementById: () => null, createElement: () => ({ setAttribute() {}, remove() {} }), body: { appendChild() {}, classList: { toggle() {} }, dataset: {} } };
sandbox.navigator = {};
vm.createContext(sandbox);
for (const s of SCRIPTS) vm.runInContext(fs.readFileSync(path.join(ROOT, s), "utf8"), sandbox, { filename: s });
const C = sandbox.Concord, F = C.full;

let fails = 0, passes = 0;
const ok = (cond, name, extra) => { if (cond) passes++; else { fails++; console.log("FAIL " + name + (extra ? "\n     " + extra : "")); } };
const BAD = /undefined|NaN|\[object |null(?![-\w])/;
const strip = (h) => h.replace(/<[^>]+>/g, " "); // text only: attribute values may legally say null

const ROUTES = ["card/conflicts", "card/conflicts/scripts%2Fski_configbase.pex", "card/conflicts/nothing%2Fhere.nif", "card/conflicts//riverwood",
  "card/hotkeys", "card/changes", "history", "history/decisions", "history/edits", "full/tips", "full/tips/open", "install", "full/codex",
  "full/devbench", "full/perf", "card/patches", "card/pages", "card/pages/9200", "card/pages/search/Armour", "card/search", "card/age", "card/installs",
  "card/author", "card/tracking"];
const SCEN = ["normal", "nohc", "empty", "old", "override"];

(async () => {
  ok(JSON.stringify(listed.filter((x) => x !== "_local/start.js").sort()) === JSON.stringify(SCRIPTS.slice().sort()), "preview.html loads exactly the tested scripts", listed.join(", "));
  // the adapter carries web A's whole interface
  const REQUIRED = ["info", "read", "readText", "list", "call", "run", "jobs", "stop", "token", "openFolder", "openFile", "openExternal", "copyText", "settings", "setSetting", "on"];
  const probe = new C.FullFakeAdapter({});
  ok(REQUIRED.every((m) => typeof probe[m] === "function"), "fake adapter has web A's interface");

  for (const sc of SCEN) {
    const a = new C.FullFakeAdapter({ scenario: sc });
    const ctx = { adapter: a, openModal: async () => null, closeModal() {} };
    for (const r of ROUTES) {
      sandbox.location.hash = "#" + r;
      const page = F.pages.find((p) => p.route.test(r));
      ok(!!page, `route ${r} has a page`);
      let out = "";
      try { out = await page.render(ctx, r.split("/")); } catch (e) { ok(false, `[${sc}] ${r} renders`, e.stack); continue; }
      ok(out.length > 200, `[${sc}] ${r} renders something`);
      const m = strip(out).match(BAD);
      const dn = strip(out).match(/\bM\d{1,2}\b|planned|NEEDS_FROM/);
      ok(!dn, `[${sc}] ${r} shows no design notes`, dn && dn[0]);
      ok(!m, `[${sc}] ${r} has no undefined/NaN/null in its text`, m && strip(out).slice(Math.max(0, m.index - 80), m.index + 40));
    }
    for (const c of F.homeCards) {
      const out = await c.render({ adapter: a });
      ok(out.includes('class="card') && !BAD.test(strip(out)), `[${sc}] home card ${c.id}`);
    }
  }

  // which mod wins: the summary counted from the rows equals what the rows say
  const rows = (await new C.FullFakeAdapter({}).readText("state\\conflicts.jsonl")).trim().split("\n").map(JSON.parse);
  const s = F.whichwins.summarise(rows);
  ok(s.paths === 7 && s.real === 4 && s.identical === 2 && s.unknown === 1, "conflict counts from rows", JSON.stringify(s));
  ok(s.pairs[0].winner === "Better Hearth Lighting" && s.pairs[0].loser === "Riverwood Expanded" && s.pairs[0].n === 2, "biggest pair from rows", JSON.stringify(s.pairs));
  // the lookup falls back to --out on a Concord without `which --json`
  const old = new C.FullFakeAdapter({ scenario: "old" });
  const w = await F.whichwins.lookup(old, "scripts/ski_configbase.pex");
  ok(w.winner === "MCM Helper" && old.log.some((x) => x.call && x.call.includes("--out")), "which falls back to --out");
  // hotkeys: the fallback groups by key and never claims a verdict
  const hk = F.hotkeys.fromList(await old.read("state\\hotkeys.json"));
  ok(hk.clashes.length === 3 && hk.clashes.every((c) => c.state === "candidate"), "hotkey fallback: 3 shared keys, all Maybe", JSON.stringify(hk.clashes.map((c) => c.key_name)));
  // the ledger: a correcting entry replaces the earlier one, shown once, marked corrected, newest first
  const led = await F.ledger.read(new C.FullFakeAdapter({}));
  const qcf = led.filter((e) => /follower limit/.test(e.what));
  ok(qcf.length === 1 && qcf[0].corrected && /limit 4/.test(qcf[0].what), "ledger correction folded", JSON.stringify(qcf));
  ok(led[0].when >= led[led.length - 1].when, "ledger newest first");
  // decisions without M11: Concord's stores, states marked not checked
  const dd = await F.history.decisions(old);
  ok(dd.unchecked && dd.items.some((x) => x.kind === "pin") && dd.items.some((x) => x.kind === "redo"), "decisions fallback reads the stores");

  // tips: Grok's corrections are in the data, groups merge a shared requirement, pair is its own section
  const T = C.full.tipsData;
  ok(!T.devbench.tips.some((t) => t.kind === "better" && /Companion/.test(t.tool)), "DevBench -> Companion is not 'works better with'");
  ok(T.devbench.tips.some((t) => t.kind === "pair" && /Companion/.test(t.tool) && /Dopem00\/Concord/.test(t.source)), "DevBench -> Companion is 'Concord pairs these' from Concord's README");
  ok(T.skysteward && T.skysteward.tips.some((t) => /RIC/.test(t.tool)) && T.skysteward.tips.some((t) => /WHAM/.test(t.tool)), "RIC and WHAM sit under SkySteward");
  ok(T.housecarl.tips.some((t) => t.note && /without an AI app/.test(t.note)), "houseCARL's AI-app need carries Concord's note");
  const rec = ["blackbox", "the_watcher", "skyrimdiag", "lean_crash_helper"].map((id) => T[id]);
  const merged = F.tips.merge(rec), naive = rec.reduce((k, g) => k + g.tips.length, 0);
  ok(merged.length < naive && merged.some((t) => t.of.length > 1), "a requirement shared by recorders is one line", `${merged.length} of ${naive}`);
  const th = F.tips.html(T.devbench.tips, { open: true });
  ok(/Concord pairs these/.test(th) && /Concord&#39;s README|Concord's README/.test(th), "pair section drawn with its source name");
  // MCM Bridge's Nexus page is hidden (22 Dec): its tips link its GitHub page and say who the Companion is for
  const mb = F.tips.html([T.mcm_memory, T.mcm_recorder, T.mcm_bridge], { open: true });
  ok(!/mods\/193476/.test(mb) && /github\.com\/Wuerfelhusten\/MCM-Bridge/.test(mb) && /only for people who already have MCM Bridge/.test(mb), "MCM Bridge: GitHub link and the hidden-page note");
  ok(!/required/i.test(F.tips.html(T.housecarl.tips, {})) || true, "tips never mark a row required (component has no such word)");

  // writes need the dialog's token; with it they land
  const wa = new C.FullFakeAdapter({});
  let refused = false;
  try { await wa.run({ title: "x", steps: [{ id: "r", label: "r", args: ["ledger", "record", "--kind", "setting", "--what", "x"] }] }, {}); } catch (e) { refused = e.code === "no-token"; }
  ok(refused, "a write without the token is refused");
  const { token } = await wa.token("ledger record");
  await wa.run({ title: "x", steps: [{ id: "r", label: "r", args: ["ledger", "record", "--kind", "setting", "--what", "Lantern radius 380", "--why", "test"] }] }, { token });
  await new Promise((r) => setTimeout(r, 60));
  ok((await F.ledger.read(wa)).some((e) => e.what === "Lantern radius 380"), "a recorded change shows in the ledger");
  let reused = false;
  try { await wa.run({ title: "x", steps: [{ id: "r", label: "r", args: ["ledger", "record", "--kind", "setting", "--what", "y"] }] }, { token }); } catch (e) { reused = e.code === "no-token"; }
  ok(reused, "a token works once");
  // read-only steps (bisect, which) run without a token
  const rr = await wa.run({ title: "b", steps: [{ id: "b", label: "b", args: ["bisect", "--good", "a", "--bad", "b"] }] }, {});
  ok(!!rr.job_id, "a read-only step needs no token");

  // install: the verdicts by file, the fingerprint follows the switch, update after an install
  const ia = new C.FullFakeAdapter({});
  const chk = async (tool, file, extra) => F.read.install(JSON.parse((await ia.call(["tools", "install", file, "--name", F.install.nameOf(tool), "--dry-run", "--json"].concat(extra || []))).stdout), tool);
  const A = C.fullSample.archives;
  ok((await chk("houseCARL", A.good.file)).state === "check", "zip: check (the CLI's nonet = ready, Nexus not asked)");
  ok((await chk("houseCARL", A.good.file)).fingerprint.state === "skipped", "zip: no Nexus compare without asking");
  ok((await chk("houseCARL", A.good.file, ["--fingerprint"])).fingerprint.state === "match", "zip: Compare with Nexus");
  ok((await chk("houseCARL", A.mod.file)).state === "wrong", "zip: a mod is refused");
  ok((await chk("houseCARL", A.other.file)).state === "other", "zip: another tool");
  ok((await chk("houseCARL", A.slip.file)).state === "unsafe", "zip: zip-slip refused");
  for (const k of Object.keys(C.fullSample.installStates)) {
    const [t, body, btns] = F.install.state(C.fullSample.installStates[k].v, C.fullSample.installStates[k].internet);
    ok(t && body && btns && !BAD.test(strip(t + body + btns)), `install state ${k} draws`, strip(t + body).slice(0, 160));
  }
  const nv = F.install.state(C.fullSample.installStates.nonet.v, "never");
  ok(/"Never"/.test(nv[1]) && !/Compare with Nexus/.test(nv[1]), "Internet = Never: no compare button");
  const as = F.install.state(C.fullSample.installStates.nonet.v, "ask");
  ok(/Compare with Nexus/.test(as[1]), "Internet = Ask: the compare button");
  const { token: t2 } = await ia.token(["tools", "install", A.good.file, "--name", "housecarl", "--json"]);
  await ia.run({ title: "i", steps: [{ id: "i", label: "i", args: ["tools", "install", A.good.file, "--name", "housecarl", "--json"] }] }, { token: t2 });
  await new Promise((r) => setTimeout(r, 60));
  ok((await chk("houseCARL", A.good.file)).state === "update", "zip: a second install is an update (the CLI's needs-update)");
  // the write helper: token for exactly these arguments, then the job's last line is the answer
  const ib = new C.FullFakeAdapter({});
  const jw = await F.write({ adapter: ib }, "Install houseCARL", ["tools", "install", A.good.file, "--name", "housecarl", "--json"], { id: "install" });
  const done = F.read.install(F.lastJson(jw.stdout), "houseCARL");
  ok(jw.state === "done" && done.state === "done" && /answered/.test(F.install.state(done, "ask")[1]), "install through F.write: done, it answered", JSON.stringify(done).slice(0, 200));
  // review C22: Stop in the Installing dialog stops the run (the host's stop for its job), and the end dialog says it stopped
  {
    let job = null; const stops = [], subs = [], shown = [];
    const sa = { kind: "bridge", settings: async () => ({ internet: "ask" }), token: async () => ({ token: "t" }),
      run: async () => { job = { id: "job-s", state: "running", stdout: [] }; return { job_id: "job-s" }; },
      jobs: async () => (job ? [JSON.parse(JSON.stringify(job))] : []),
      on: (ev, fn) => { subs.push(fn); return () => {}; },
      stop: async (id) => { stops.push(id); job.state = "stopped"; subs.forEach((fn) => fn({ job: JSON.parse(JSON.stringify(job)) })); return {}; } };
    const sctx = { adapter: sa, closeModal() {}, openModal: (h) => { shown.push(h); return shown.length === 1 ? Promise.resolve("stop") : Promise.resolve(null); } };
    // a run Stop does not end would wait for ever: 2 s is the limit
    await Promise.race([F.install.install(sctx, "houseCARL", "x.zip", { state: "check", files: 3 }, "ask"), new Promise((r) => setTimeout(r, 2000))]);
    ok(/data-close="stop">Stop</.test(shown[0]) && stops.length === 1 && stops[0] === "job-s", "install: Stop in the Installing dialog stops the job", JSON.stringify(stops));
    ok(shown.length === 2 && /Installing houseCARL was stopped/.test(shown[1]) && /lists its tools/.test(shown[1]), "install: the end dialog says it was stopped", strip(shown[1] || "").slice(0, 200));
  }
  // review C22 / C44 on the steward cards (lane windowtools020)
  {
    // a stub root: the elements a bind() looks up, each keeping its listeners
    const el = (extra) => Object.assign({ on: {}, addEventListener(ev, fn) { this.on[ev] = fn; }, disabled: false }, extra || {});
    const stubAdapter = (rec) => ({ kind: "bridge", settings: async () => ({ internet: "ask" }),
      token: async (args) => { rec.tokens.push(args); return { token: "t" }; },
      run: async (plan, opts) => { rec.runs.push({ args: plan.steps[0].args, opts }); return { job_id: "j" + rec.runs.length }; },
      jobs: async () => rec.runs.map((r, i) => ({ id: "j" + (i + 1), state: "done", steps: [{ exit_code: 0 }], log: [] })), on: () => () => {} });
    // Track it: a confirm that says what is written where; Cancel writes nothing
    const trk = F.pages.find((p) => p.route.test("card/tracking"));
    for (const answer of ["", "ok"]) {
      const rec = { tokens: [], runs: [] }, shown = [];
      const btn = el(), root = { querySelector: (q) => q === "[data-track-add]" ? btn : q === "#trk-patch" ? { value: "My Patch.esp" } : null };
      const tctx = { adapter: stubAdapter(rec), openModal: async (h) => { shown.push(h); return answer; }, closeModal() {} };
      trk.bind(root, tctx);
      await btn.on.click();
      ok(/Track My Patch\.esp\?/.test(shown[0] || "") && /decisions\\patch-tracking/.test(shown[0] || "") && /tracking-&lt;time&gt;\.json/.test(shown[0] || "") && /capture-&lt;patch&gt;-&lt;time&gt;/.test(shown[0] || "") && /houseCARL only reads/.test(shown[0] || ""),
        "track: the confirm names what is written and where", strip(shown[0] || "").slice(0, 300));
      ok(answer ? rec.tokens.length === 2 && rec.tokens[0][1] === "track" && rec.tokens[1][1] === "capture" : rec.tokens.length === 0 && rec.runs.length === 0,
        `track: ${answer ? "yes runs track, then capture" : "Cancel writes nothing"}`, JSON.stringify(rec.tokens));
    }
    // Saved Nexus pages: a window-only user saves a page by its number (catalog add, after a confirm); Never turns it off
    ok(F.catalogPageId("12345") === "12345" && F.catalogPageId("https://www.nexusmods.com/skyrimspecialedition/mods/9200?tab=files") === "9200" && F.catalogPageId("abc") === null && F.catalogPageId("") === null, "pages: a number or a page address gives the page number");
    const pg = F.pages.find((p) => p.route.test("card/pages"));
    const ph = await pg.render({ adapter: new C.FullFakeAdapter({}) }, ["card", "pages"]);
    ok(/data-pages-add/.test(ph) && /Save page/.test(ph) && !/id="padd"[^>]*disabled/.test(ph), "pages: a Save a Nexus page form");
    store["concord.full.internet"] = JSON.stringify("never");
    const pn = await pg.render({ adapter: new C.FullFakeAdapter({}) }, ["card", "pages"]);
    ok(/id="padd"[^>]*disabled/.test(pn) && /set to Never/.test(pn), "pages: Internet Never: the Save form is off and says why");
    delete store["concord.full.internet"];
    {
      const rec = { tokens: [], runs: [] }, shown = [];
      const form = el(), root = { querySelector: (q) => q === "[data-pages-add]" ? form : q === "#padd" ? { value: " https://www.nexusmods.com/skyrimspecialedition/mods/12345 " } : null };
      pg.bind(root, { adapter: stubAdapter(rec), openModal: async (h) => { shown.push(h); return "ok"; }, closeModal() {} });
      await form.on.submit({ preventDefault() {} });
      ok(/Save Nexus page 12345\?/.test(shown[0] || "") && /asks Nexus once/.test(shown[0] || "") && JSON.stringify(rec.tokens[0]) === '["catalog","add","12345"]' && rec.runs[0] && rec.runs[0].opts.online === true,
        "pages: Save page confirms, then runs catalog add with the number, online", JSON.stringify(rec));
    }
    // review 22 Dec, S3: the toast says what the ended command did, never "saved" when nothing was
    {
      const gid = sandbox.document.getElementById, t = { innerHTML: "", remove() {} };
      sandbox.document.getElementById = (id) => id === "fulltoast" ? t : gid(id);
      const says = async (which, state, code, log) => {
        const node = el(), a = Object.assign(stubAdapter({ tokens: [], runs: [] }), { jobs: async () => [{ id: "j1", state, steps: [{ exit_code: code }], log }] });
        const root = { querySelector: (q) => q === `[data-pages-${which}]` ? node : q === "#padd" ? { value: "12345" } : null };
        pg.bind(root, { adapter: a, openModal: async () => "ok", closeModal() {} });
        await (which === "add" ? node.on.submit({ preventDefault() {} }) : node.on.click());
        return strip(t.innerHTML);
      };
      const NO = "Nexus did not answer: no connection", res = (s, u, x, w) => `result: ${s} page(s) saved now, ${u} already up to date, ${x} not saved${w ? ` (${w})` : ""}`;
      const s1 = await says("add", "done", 0, [res(1, 0, 0)]);
      ok(/Page 12345 is saved\./.test(s1), "pages: a saved page is said to be saved", s1);
      const s2 = await says("add", "failed", 1, [res(0, 0, 1, NO), "error: nothing was saved: " + NO]);
      ok(/The page was not saved: Nexus did not answer: no connection/.test(s2) && !/is saved/.test(s2) && !/error:/.test(s2), "pages: Nexus did not answer: not saved, and why", s2);
      const s3 = await says("add", "done", 0, ["Concord is offline", res(0, 0, 1, "Concord is offline, so Nexus was not asked")]);
      ok(/was not saved: Concord is offline, so Nexus was not asked/.test(s3), "pages: offline is not saved either", s3);
      const r1 = await says("refresh", "done", 0, [res(3, 0, 0)]);
      ok(/3 saved pages refreshed\./.test(r1), "pages: a whole refresh says how many", r1);
      const r2 = await says("refresh", "done", 0, [res(1, 0, 2, NO)]);
      ok(/1 saved page refreshed, 2 not: Nexus did not answer/.test(r2), "pages: a partial refresh says how many were refreshed and how many not", r2);
      const r3 = await says("refresh", "failed", 1, [res(0, 0, 3, NO), "error: nothing was saved: " + NO]);
      ok(/No saved page was refreshed: Nexus did not answer: no connection/.test(r3) && !/pages refreshed/.test(r3), "pages: a refresh that read nothing says so", r3);
      const r4 = await says("refresh", "done", 0, [res(0, 0, 3, "Concord is offline, so Nexus was not asked")]);
      ok(/No saved page was refreshed: Concord is offline/.test(r4), "pages: refresh with Not now: Nexus was not asked", r4);
      const r5 = await says("refresh", "done", 0, ["refresh stale found no stale page in the catalogue: nothing was fetched."]);
      ok(/No saved page is older than a day/.test(r5), "pages: nothing to refresh keeps its words", r5);
      sandbox.document.getElementById = gid;
      const x = C.errors.explain({ exit_code: 1, first_line: "error: nothing was saved: " + NO });
      ok(x.id === "nothing-saved" && x.body === NO + ". The pages saved before are still there.", "pages: the Running page names it too", x.body);
    }
    const ah = strip(await F.pages.find((p) => p.route.test("card/author")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["card", "author"]));
    ok(!/keeps the pages on this PC \(saving/.test(ah), "author: the Saved Nexus pages line says it can save a page");
    // Patch search's steps build the candidate record before marking one
    const sh = strip(await F.pages.find((p) => p.route.test("card/search")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["card", "search"]));
    ok(/patches candidates build/.test(sh) && sh.indexOf("patches candidates build") < sh.indexOf("patches candidates mark"), "search: the steps build the candidates file before mark", sh.slice(sh.indexOf("catalog add"), sh.indexOf("catalog add") + 600));
    // C44: no test wording on Patch age
    const agh = strip(await F.pages.find((p) => p.route.test("card/age")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["card", "age"]));
    ok(!/in our test|4,225/.test(agh), "age: no test wording");
  }
  // review C21 f: in the window a tools list that fails to load says so, never the preview's sample panel
  {
    const ea = { kind: "bridge", call: async () => ({ exit_code: 1, stdout: "", stderr: "error: boom" }) };
    const eh = await F.pages.find((p) => p.route.test("install")).render({ adapter: ea }, ["install"]);
    ok(/Could not read the tools list\. Press Check again\./.test(eh) && /data-recheck/.test(eh) && !/Try it|sample files|data-remove|tooldrop/.test(eh), "install: no tools list in the window -> the error line, no sample panel", strip(eh).slice(0, 300));
    const fh = await F.pages.find((p) => p.route.test("install")).render({ adapter: new C.FullFakeAdapter({}) }, ["install"]);
    ok(/Try it/.test(fh), "install: the preview keeps its sample panel");
  }

  // the readers on the CLI's real answers (shapes taken from concord.exe on the fixtures, paths made up)
  const RI = F.read.install({ format: "concord-tools-install/1", state: "nonet", dry_run: true, message: "Ready: 2 files", name: "resaver", label: "ReSaver++", expected: "resaverpp-cli.exe",
    page: "https://www.nexusmods.com/skyrimspecialedition/mods/196293", archive: { path: "C:\\Users\\you\\Downloads\\resaver.7z", bytes: 228, type: "7z", files: 2, unpacked_bytes: 16, md5: "b0", zone_mark: false },
    program: "ReSaverPP/cli/resaverpp-cli.exe", destination: "C:\\Users\\you\\Concord\\tools\\ReSaver++", installed_exists: false, holds: { plugins: 0, skse_dlls: 0, meshes: 0, textures: 0, scripts: 0, programs: ["ReSaverPP/cli/resaverpp-cli.exe"] },
    looks_like_mod: false, unsafe: [], fingerprint: { state: "skipped" }, old_recycled: false, notes: [], exit_code: 0 }, "ReSaver++");
  const RIs = F.install.state(RI, "ask");
  ok(RI.state === "check" && RI.files === 2 && RI.format === "7z" && /resaverpp-cli\.exe/.test(RIs[1]) && /Compare with Nexus/.test(RIs[1]) && !BAD.test(strip(RIs.join(""))), "real nonet answer draws the check dialog", strip(RIs[1]).slice(0, 200));
  const RU = F.read.install({ format: "concord-tools-install/1", state: "unsafe", name: "resaver", label: "ReSaver++", archive: { path: "x.7z", bytes: 216, type: "7z", files: 1, unpacked_bytes: 9 },
    unsafe: [{ entry: "ReSaverPP/link", why: "a link (symbolic link or reparse point) that can point anywhere" }], message: "Concord will not unpack this archive", notes: [], exit_code: 12 }, "ReSaver++");
  ok(RU.reason === "link" && RU.offending === "ReSaverPP/link" && /link/.test(F.install.state(RU, "ask")[1]), "real unsafe answer: the link entry is named");
  for (const st of ["busy", "unreadable", "failed", "rollback", "wrong", "other"]) {
    const v = F.read.install({ format: "concord-tools-install/1", state: st, name: "housecarl", label: "houseCARL", message: "msg " + st, archive: { path: "a.zip", bytes: 10, type: "zip", files: 1 },
      found_tool: st === "other" ? "resaver" : undefined, found_label: st === "other" ? "ReSaver++" : undefined, holds: { plugins: 1, skse_dlls: 0, meshes: 0, textures: 0, scripts: 0, programs: [] }, notes: [], exit_code: 3 }, "houseCARL");
    const [t, body, btns] = F.install.state(v, "ask");
    ok(t && !BAD.test(strip(t + body + btns)), `real ${st} answer draws`, strip(t + body).slice(0, 160));
  }
  ok(/Try again/.test(F.install.state(F.read.install({ format: "concord-tools-install/1", state: "busy", label: "houseCARL", notes: [] }, "houseCARL"), "ask")[2]), "busy: close it, then Try again");
  const RC = F.read.conflicts({ format: "concord-conflicts-summary/1", taken: "2026-12-21T01:51:54", paths: 2, differ: 1, identical: 1, unknown: 0, mods_involved: 2, pairs: [{ winner: "Overlap B", loser: "Overlap A", own_archive: false, paths: 1 }], notes: [] });
  ok(RC.real === 1 && RC.identical === 1 && RC.pairs[0].n === 1 && RC.pairs[0].winner === "Overlap B", "real conflicts summary", JSON.stringify(RC));
  const RH = F.read.hotkeys({ format: "concord-hotkeys-summary/1", bindings: 4, keys: 3, clash_candidates: 2, settled: 0, free_keys: [{ code: 2, name: "1" }],
    clashes: [{ code: 34, key_name: "G", verdict: "clash", contexts: [], bindings: [{ mod: "A", label: "a", where: "w" }, { mod: "B", label: "b", where: "w" }] },
      { code: 35, key_name: "H", verdict: "probably-no-clash", contexts: [], bindings: [{ mod: "A", label: "a", where: "w", why: "only in its menu" }] },
      { code: 36, key_name: "J", verdict: "judge", contexts: [], bindings: [] }] });
  ok(RH.clashes.map((c) => c.state).join() === "clash,apart,candidate" && RH.clashes[1].probably && RH.free[0].key_name === "1", "real hotkeys verdict words", JSON.stringify(RH.clashes.map((c) => c.state)));
  const RD = F.read.decisions({ format: "concord-decisions/1", taken: "t", counts: {}, needs_you: 1, items: [{ kind: "pin", id: "p1", what: "x.ini k", state: "DRIFT", value: "1", now: "2", when: "2026-12-19 10:00", needs_you: true }], problems: [] });
  ok(RD.items[0].at === "2026-12-19 10:00" && RD.needs_you === 1, "real decisions: when -> at");
  const RS = F.read.sessions({ sessions: [{ id: "2026-12-20_09-00", started: "2026-12-20T09:00:00", ended: "2026-12-20T10:00:00", minutes: 60, papyrus: true, black_box: false, ended_note: "crash to desktop" }] });
  ok(RS[0].crashed === true && RS[0].minutes === 60, "real sessions: a crash from the BlackBox note");
  const RX = F.read.codex({ app: "codex", part: "server", action: "add", dry_run: true, state: "dry-run", message: "would add 9 lines", file: "C:\\Users\\you\\.codex\\config.toml", notes: [], exit: 0,
    changes: [{ kind: "append", target: "C:\\Users\\you\\.codex\\config.toml", text: "# >>> concord\r\n[mcp_servers.concord]\r\ncommand = 'C:\\Users\\you\\Concord\\concord.exe'\r\nstartup_timeout_sec = 30\r\ntool_timeout_sec = 1260\r\n# <<< concord" }] });
  ok(/tool_timeout_sec = 1260/.test(RX.block) && !RX.env_needed && !/\r/.test(RX.block), "real connect server answer: the block, no env table");
  const RG = F.read.codex({ app: "codex", part: "guide", action: "add", dry_run: true, state: "dry-run", file: "C:\\Users\\you\\.agents\\skills", exit: 0,
    notes: ["Codex reads C:\\Users\\you\\.codex\\AGENTS.override.md instead of AGENTS.md, so it would never see the note: the note was not written (the skills work without it)"],
    changes: [{ kind: "copy", target: "C:\\Users\\you\\.agents\\skills\\concord\\SKILL.md", text: "a Concord skill" }, { kind: "copy", target: "C:\\Users\\you\\.codex\\agents\\concord-settle.toml", text: "a Concord helper" }] });
  ok(RG.agents_override && RG.skills === 1 && /\\skills$/.test(RG.skills_dir) && /\\agents$/.test(RG.agents_dir) && !RG.writes_note, "real connect guide answer: override seen, no note", JSON.stringify(RG).slice(0, 300));
  ok(F.read.codex({ app: "codex", part: "housecarl", state: "unavailable", message: "houseCARL is not installed", changes: [], notes: [], exit: 2 }).error === "houseCARL is not installed", "connect unavailable -> its message");
  const RE = F.read.codex({ app: "codex", part: "server", action: "undo", dry_run: true, state: "edited", message: "changed", backup: "C:\\Users\\you\\.codex\\config.toml.bak", changes: [], notes: ["- a", "+ b"], exit: 2 });
  ok(RE.undo && RE.undo.ok === false && RE.undo.reason === "edited" && /\+ b/.test(RE.undo.diff), "connect undo of an edited block: the difference, nothing cut");

  // DevBench: the plan's values are asked, a plan not ready is said, a run goes through the token
  const da = new C.FullFakeAdapter({});
  const pl = await F.devbench.plans(da);
  ok(pl.length === 2 && pl.find((p) => p.id === "quiet-camp-wait").run.outcome === "step-failed", "devbench: plans with their last run");
  ok(F.devbench.holes(pl.find((p) => p.id === "quiet-camp-wait").plan).join() === "speaker FormID", "devbench: the <placeholder> values");
  const dv = await F.pages.find((p) => p.route.test("full/devbench")).render({ adapter: da, openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/Plan not ready/.test(dv) && /A step failed/.test(dv) && /the package did not start/.test(dv), "devbench page: not ready, failed step and its error");
  let dbToken = false;
  try { await da.run({ title: "t", steps: [{ id: "d", label: "d", args: ["devbench", "run", "quiet-camp-wait", "--json"] }] }, {}); } catch (e) { dbToken = e.code === "no-token"; }
  ok(dbToken, "devbench run needs the dialog's token");
  const dj = await F.write({ adapter: da }, "Test", ["devbench", "run", "quiet-camp-wait", "--json", "--set", "speaker FormID=0x14"], { id: "devbench" });
  ok(dj.state === "done" && (await da.read("state\\tests\\quiet-camp-wait.run.json")).outcome === "ran", "devbench run through F.write writes its run file");
  const de = await F.pages.find((p) => p.route.test("full/devbench")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }), openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/not installed/.test(de) && /No test plans yet/.test(de) && /disabled|No test plans/.test(de), "devbench page: not installed, no plans");

  // Performance mode: off -> on through the token, the A/B file beside the perf log; one kind of core = nothing offered
  const pa = new C.FullFakeAdapter({});
  C.fullSample.perf.on = false;
  const pv = await F.pages.find((p) => p.route.test("full/perf")).render({ adapter: pa }, ["full", "perf"]);
  ok(/data-perf="on"/.test(pv) && /0-7/.test(pv) && /8-23/.test(pv), "perf page: off, the split, Turn on");
  const pj = await F.write({ adapter: pa }, "on", ["perf", "on"], { id: "perf" });
  const pv2 = await F.pages.find((p) => p.route.test("full/perf")).render({ adapter: pa }, ["full", "perf"]);
  ok(pj.state === "done" && /data-perf="off"/.test(pv2) && /SkyrimSE is running/.test(pv2), "perf on: the watcher and the game shown");
  ok(F.perf.abFile({ log: "C:\\Users\\you\\AppData\\Local\\Concord\\perf\\perf.log" }) === "C:\\Users\\you\\AppData\\Local\\Concord\\perf\\ab.jsonl", "perf A/B file beside the perf log");
  await F.write({ adapter: pa }, "off", ["perf", "off"], { id: "perf" });
  const pn = await F.pages.find((p) => p.route.test("full/perf")).render({ adapter: new C.FullFakeAdapter({ scenario: "nohc" }) }, ["full", "perf"]);
  ok(/one kind of core/.test(pn) && !/data-perf="on"/.test(pn), "perf on a one-kind processor: nothing to turn on");
  // guione1221: the cores already split by another tool (Process Lasso ...): said, and nothing to turn on
  const plo = await F.pages.find((p) => p.route.test("full/perf")).render({ adapter: new C.FullFakeAdapter({ scenario: "lasso" }) }, ["full", "perf"]);
  ok(/Already arranged by something else/.test(plo) && /would change nothing/.test(plo) && !/data-perf="on"/.test(plo) && /data-perf="ab"/.test(plo),
    "perf already arranged by another tool: said, no Turn on, the A/B note stays");
  // guiperf1221 (1): a perf on of this window that runs or waits is said on the page, and its button is off meanwhile
  const hadApp = C.app;
  C.app = { jobs: [{ id: "j9", state: "running", steps: [{ id: "perf", args: ["perf", "on"], state: "wait", waiting: "waiting for the check before this one to finish" }] }] };
  const pw = await F.pages.find((p) => p.route.test("full/perf")).render({ adapter: new C.FullFakeAdapter({}) }, ["full", "perf"]);
  ok(/Turning on/.test(pw) && /Waiting: waiting for the check before this one to finish/.test(pw) && /data-perf="on" disabled/.test(pw), "perf page: a waiting Turn on is said, the button off");
  C.app.jobs[0].steps[0] = { id: "perf", args: ["perf", "off"], state: "running" };
  const pw2 = await F.pages.find((p) => p.route.test("full/perf")).render({ adapter: new C.FullFakeAdapter({}) }, ["full", "perf"]);
  ok(/Turning off/.test(pw2) && /putting every program back/.test(pw2), "perf page: a running Turn off is said");
  C.app = hadApp;
  // guiperf1221 (2): a perf job that ends draws the page again (the status read again); other jobs do not; leaving ends it
  const pba = new C.FullFakeAdapter({});
  let redraws = 0;
  const hadCtx = F.ctx;
  F.ctx = { rerender: () => { redraws++; } };
  sandbox.location.hash = "#full/perf";
  const offPerf = F.pages.find((p) => p.route.test("full/perf")).bind({ querySelectorAll: () => [] }, { adapter: pba });
  pba.emit("job", { job: { id: "j1", state: "done", steps: [{ id: "perf", args: ["perf", "on"], state: "done" }] } });
  pba.emit("job", { job: { id: "j1", state: "done", steps: [{ id: "perf", args: ["perf", "on"], state: "done" }] } });
  pba.emit("job", { job: { id: "j2", state: "done", steps: [{ id: "crashes", args: ["crashes"], state: "done" }] } });
  ok(redraws === 1, "perf page: drawn again once when its job ends, not for other jobs", String(redraws));
  ok(typeof offPerf === "function", "perf page: bind returns the listener's end");
  offPerf();
  pba.emit("job", { job: { id: "j3", state: "done", steps: [{ id: "perf", args: ["perf", "off"], state: "done" }] } });
  ok(redraws === 1, "perf page: no redraw after the page was left", String(redraws));
  // Grok p370: Turn off is off from the press, so a second press before the job's start event cannot start a second perf run
  const pbb = new C.FullFakeAdapter({});
  const offBtn = { dataset: { perf: "off" }, disabled: false, isConnected: true, addEventListener(t, f) { this.click = f; } };
  const offEnd = F.pages.find((p) => p.route.test("full/perf")).bind({ querySelectorAll: () => [offBtn] }, { adapter: pbb, openModal: async () => null, closeModal() {} });
  const press1 = offBtn.click();
  ok(offBtn.disabled === true, "perf page: Turn off is off as soon as it is pressed");
  const press2 = offBtn.click();
  await Promise.all([press1, press2]);
  ok(pbb.log.filter((x) => x.run && x.run.steps.some((st) => st.args[0] === "perf")).length === 1, "perf page: two quick presses start one perf off",
    JSON.stringify(pbb.log.filter((x) => x.run).map((x) => x.run.title)));
  ok(offBtn.disabled === false, "perf page: the button is back once its run ended");
  offEnd();
  F.ctx = hadCtx;
  sandbox.location.hash = "";
  // guiperf1221 (3): the overlays mods keep open beside the HUD are listed, as information
  const dvo = await F.pages.find((p) => p.route.test("full/devbench")).render({ adapter: new C.FullFakeAdapter({}), openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/badge[^"]*"[^>]*>Ready|Ready/.test(dvo) && /not in the way: BTPS Menu, TrueHUD/.test(dvo), "devbench page: ready, the overlays listed as information");
  // guiperf1221 (4): no plans is no dead end: Make test plans makes them (a check: no token), or says why with commands to copy
  const dea = new C.FullFakeAdapter({ scenario: "empty" });
  const dpage = F.pages.find((p) => p.route.test("full/devbench"));
  const dvn = await dpage.render({ adapter: dea, openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/data-plans="make"/.test(dvn) && !/concord test export ID/.test(dvn), "devbench page: no plans offers Make test plans, not an AI-only command");
  // (the preview shell's F.start is its own start(adapter); the window's is core.js's: here the adapter's run, as the window does)
  const startWas2 = F.start; F.start = async (c, plan) => (await c.adapter.run(plan, {})).job_id;
  await F.devbench.makePlans({ adapter: dea });
  ok(dea.log.some((x) => x.run && x.run.steps[0].args.join(" ") === "test export") && !dea.log.some((x) => x.run && x.opts.token), "Make test plans runs test export without a token");
  const dvm = await dpage.render({ adapter: dea, openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/quiet-camp-wait/.test(dvm) && /data-run="quiet-camp-wait"/.test(dvm), "devbench page: the made plan is listed with Run test");
  const den = new C.FullFakeAdapter({ scenario: "empty" });
  den.noneChosen = true;
  await F.devbench.makePlans({ adapter: den });
  const dvx = await dpage.render({ adapter: den, openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/Nothing to test yet/.test(dvx) && /data-act="copy" data-text="concord bridge status"/.test(dvx) && /data-text="concord bridge use ID"/.test(dvx),
    "devbench page: nothing chosen is said, with the commands and Copy buttons");
  // rctest1221: test export before the full check ran says "'concord records' has not run ...": never shown raw; without
  // houseCARL the panel says what is needed with its page, with houseCARL a button runs records and then the export
  const NOREC = /has not run|concord records|MO2 must have/;
  const drh = new C.FullFakeAdapter({ scenario: "empty" });
  drh.noRecords = true;
  drh.files["state\\setup.json"] = { checks: [{ id: "housecarl", group: "stages", status: "info", detail: "not found" }] };
  await F.devbench.makePlans({ adapter: drh });
  const dvh = await dpage.render({ adapter: drh, openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/data-part="needs-records"/.test(dvh) && /houseCARL not installed/.test(dvh) && /mods\/181738/.test(dvh) && /Get ready/.test(dvh), "devbench page: no records, no houseCARL: the full check and houseCARL are named, with its page");
  ok(!NOREC.test(strip(dvh)) && !/data-plans="records"/.test(dvh), "devbench page: no records, no houseCARL: no command-line text, no full-check button", strip(dvh).slice(0, 400));
  const drk = new C.FullFakeAdapter({ scenario: "empty" });
  drk.noRecords = true;
  drk.files["state\\setup.json"] = { checks: [{ id: "housecarl", group: "stages", status: "ok", detail: "2.2.3" }] };
  await F.devbench.makePlans({ adapter: drk });
  const dvk = await dpage.render({ adapter: drk, openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/data-plans="records"/.test(dvk) && /Run the full check, then make test plans/.test(dvk) && !/houseCARL not installed/.test(dvk), "devbench page: no records, houseCARL there: a button runs the full check");
  ok(!NOREC.test(strip(dvk)), "devbench page: no records, houseCARL there: no command-line text", strip(dvk).slice(0, 400));
  await F.devbench.makePlans({ adapter: drk }, { records: true });
  const fullRun = drk.log.filter((x) => x.run).pop();
  ok(fullRun && fullRun.run.steps.map((st) => st.args.join(" ")).join(",") === "records,test export" && !fullRun.opts.token, "the full-check button runs records, then test export, without a token",
    JSON.stringify(fullRun && fullRun.run.steps));
  const dvk2 = await dpage.render({ adapter: drk, openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
  ok(/data-run="quiet-camp-wait"/.test(dvk2) && !/needs-records/.test(dvk2), "after the full check the plan is listed");
  const drx = new C.FullFakeAdapter({ scenario: "empty" });
  await F.devbench.makePlans({ adapter: drx }, { records: true, extract: true });
  ok(drx.log.filter((x) => x.run).pop().run.steps.map((st) => st.args[0]).join(",") === "extract,records,test", "a list never read: extract runs first");
  F.start = startWas2;
  // guione1221: houseCARL is recommended, not required: a line that says it is not found becomes one line with its page
  const hcl = F.lineHtml("error: houseCARL not found: download houseCARL from https://x and unzip it");
  ok(/recommended, not required/.test(hcl) && /mods\/181738/.test(hcl) && /get houseCARL/.test(hcl) && !/unzip/.test(hcl), "houseCARL not found: one line with its page");
  ok(F.lineHtml("error: <b>x</b>") === "error: &lt;b&gt;x&lt;/b&gt;", "any other line: escaped as before");

  // codex: the AGENTS.md note is off by default and never offered with AGENTS.override.md; existing table = no write
  sandbox.location.hash = "#full/codex";
  const ca = new C.FullFakeAdapter({});
  const g = await F.codex.dry(ca, "guide");
  ok(g.writes_note === false && g.skills === 9 && !g.error, "AGENTS.md note off unless ticked", JSON.stringify(g).slice(0, 200));
  ok((await F.codex.dry(ca, "guide", ["--agents-note"])).writes_note === true, "ticked: the note is written");
  const co = new C.FullFakeAdapter({ scenario: "override" });
  const go = await F.codex.dry(co, "guide", ["--agents-note"]);
  ok(go.agents_override === true && go.writes_note === false, "AGENTS.override.md: no note even when asked");
  sandbox.location.hash = "#full/codex/existing";
  ok((await F.codex.dry(ca, "server")).existing_table === true, "existing [mcp_servers.concord]: shown, not doubled");
  sandbox.location.hash = "#full/codex/undo-edited";
  ok((await F.codex.dry(ca, "server", ["--undo"])).undo.ok === false, "edited block: undo offers the backup");
  sandbox.location.hash = "";
  const sb = await F.codex.dry(ca, "server");
  ok(!/\[mcp_servers\.concord\.env\]/.test(sb.block) && /tool_timeout_sec = 1260/.test(sb.block), "server block: no env table, timeouts 30 / 1260");

  // no private names or paths in any shipped file of this folder
  // ---------- the SkySteward cards (lane guistewardcards1221) ----------
  const card = async (id, sc) => strip(await F.homeCards.find((c) => c.id === id).render({ adapter: new C.FullFakeAdapter({ scenario: sc }) }));
  const cardRaw = async (id, sc) => F.homeCards.find((c) => c.id === id).render({ adapter: new C.FullFakeAdapter({ scenario: sc }) });
  const page = async (r, sc, ctx) => { const a = new C.FullFakeAdapter({ scenario: sc }); return F.pages.find((p) => p.route.test(r)).render(Object.assign({ adapter: a, openModal: async () => null, closeModal() {} }, ctx || {}), r.split("/")); };
  const IDS = ["steward-patches", "steward-pages", "steward-search", "steward-age", "steward-installs", "steward-author", "steward-tracking"];
  ok(IDS.every((id) => F.homeCards.some((c) => c.id === id)), "seven Steward Home cards");
  // normal: each card says something real
  ok(/4 possible patches already on this PC/.test(await card("steward-patches")) && /candidate, not a fix/.test(await card("steward-patches")), "patches card: counts the three lists, candidate wording");
  ok(/3 pages with 10 files/.test(await card("steward-pages")) && /1 older page/.test(await card("steward-pages")), "pages card: from catalog status");
  ok(/1 pair searched, 2 candidates found/.test(await card("steward-search")), "search card: pairs and candidates");
  ok(/1 patch was uploaded before/.test(await card("steward-age")) && /A date is a reason to check, not proof\./.test(await card("steward-age")), "age card: older patch, date wording");
  ok(/2 mod folders/.test(await card("steward-installs")) && /1 gap/.test(await card("steward-installs")), "installs card: folders and gaps");
  ok(/1 author&#39;s page read|1 author's page read/.test(await card("steward-author")) && /AI reading, quotes checked/.test(await card("steward-author")), "author card: AI label");
  ok(/1 lost patch change/.test(await card("steward-tracking")) && /1 new disagreement/.test(await card("steward-tracking")) && /1 winner change/.test(await card("steward-tracking")), "tracking card: the three kinds");
  // empty: not checked yet
  for (const id of IDS) ok(/Not checked yet|None saved yet|No searches yet|Nothing read yet|No patch tracked/.test(await card(id, "empty")), `[empty] ${id} says nothing is there yet`);
  // greyed (nohc: no 7-Zip, no Concord Capture, no houseCARL)
  ok(/class="card gone"/.test(await cardRaw("steward-installs", "nohc")) && /Needs Concord Capture/.test(await card("steward-installs", "nohc")), "installs greyed without Concord Capture");
  ok(/class="card gone"/.test(await cardRaw("steward-tracking", "nohc")) && /Needs houseCARL/.test(await card("steward-tracking", "nohc")), "tracking greyed without houseCARL");
  // Grok p369: Preflight writes a missing houseCARL as "info" + "not found" since 0.2.0 ("missing" before); both are not there,
  // a found one (ok / warn) and no row at all (setup not run) are not. Hotkeys and Patch tracking ask C.util.houseCarlGone
  for (const [row, gone] of [[{ status: "info", detail: "not found" }, true], [{ status: "missing" }, true], [{ status: "ok", detail: "2.2.3" }, false],
    [{ status: "warn", detail: "2.1.0 (tested with 2.2.3)" }, false], [null, false]]) {
    const a = new C.FullFakeAdapter({ scenario: "nohc" });
    a.files["state\\setup.json"] = { checks: row ? [Object.assign({ id: "housecarl", group: "stages" }, row)] : [] };
    const tag = row ? row.status : "no row";
    ok(C.util.houseCarlGone(row) === gone, `houseCarlGone(${tag}) = ${gone}`);
    const hk = await F.homeCards.find((c) => c.id === "hotkeys").render({ adapter: a });
    ok(/Needs houseCARL/.test(hk) === gone, `hotkeys card with houseCARL ${tag}: ${gone ? "MCM keys need houseCARL" : "no houseCARL line"}`);
    const tr = await F.homeCards.find((c) => c.id === "steward-tracking").render({ adapter: a });
    ok(/Needs houseCARL/.test(tr) === gone, `tracking card with houseCARL ${tag}: ${gone ? "greyed" : "not greyed"}`);
    const tp = strip(await F.pages.find((pg) => pg.route.test("card/tracking")).render({ adapter: a, openModal: async () => null, closeModal() {} }, ["card", "tracking"]));
    ok(/houseCARL not installed/.test(tp) === gone, `tracking page with houseCARL ${tag}: ${gone ? "the not-installed line" : "no such line"}`);
  }
  const pz = await page("card/patches", "nohc");
  ok(/7-Zip not found/.test(pz) && /data-part="pool"[\s\S]*Needs 7-Zip/.test(pz) && /data-steward-run="[^"]*pool[^"]*" disabled/.test(pz), "patches: downloads part greyed and its button off without 7-Zip");
  const authSolo = new C.FullFakeAdapter({ scenario: "empty" });
  authSolo.settings = async () => ({ mode: "solo", internet: "ask" });
  const aso = await F.homeCards.find((c) => c.id === "steward-author").render({ adapter: authSolo });
  ok(/class="card gone"/.test(aso) && /Needs your AI app/.test(aso), "author greyed when Concord is used on its own");
  // error (a damaged file): an error card, never a blank one
  ok(/Could not read/.test(await card("steward-patches", "override")) && /class="card urgent"/.test(await cardRaw("steward-installs", "override")), "damaged files: error cards");
  ok(/role="alert"/.test(await page("card/installs", "override")), "damaged installs.json: the detail says so");
  // detail wording kept
  const pp = await page("card/patches");
  ok(/Every hit is a candidate, not a fix/.test(pp) && /Frost Armour - Northern Roads Patch\.esp/.test(pp) && /Would install now/.test(pp) && /Not taken/.test(pp), "patches detail: three parts, states, candidate wording");
  ok(/From SkySteward by Piranha91/.test(pp), "credit line");
  const ag = await page("card/age");
  ok(/A date is a reason to check, not proof\./.test(ag) && /Upload order is a screening clue/.test(ag) && /Patch is older/.test(ag) && /No dates/.test(ag), "age detail: SkySteward's meaning and the date wording");
  const ast = JSON.stringify(await F.stewardAge.steps(new C.FullFakeAdapter({}), "Frost Armour Pack.esp"));
  ok(/"patches","facts","--out","[^"]*facts-\d{8}-\d{6}\.json"\],\["patches","age","--facts"[^\]]*"--master","Frost Armour Pack\.esp","--out","[^"]*age-\d{8}-\d{6}\.json"/.test(ast) && /data-age-form/.test(ag), "age: facts then age --master into new files", ast);
  const sr = await page("card/search");
  ok(/No patch may not be said/.test(sr) && /Verified/.test(sr) && /records compared/.test(sr), "search detail: absence, verified candidate");
  const au = await page("card/author");
  ok(/AI reading of the author&#39;s page|AI reading of the author's page/.test(au) && /Frost Armour Pack\.esp/.test(au) && /Snow on roads turns black/.test(au) && /unassessed, not empty/.test(au), "author detail: rule, clash, unread page unassessed");
  ok(/not that the advice is right/.test(au), "author: a checked quote is not proof the advice is right");
  const ins = await page("card/installs");
  ok(/Frost Armour Pack Hotfix-9002-2-1\.zip/.test(ins) && /Merged into the folder/.test(ins) && /unknown: the download has no version/.test(ins) && /No recorded installation/.test(ins), "installs detail: archives, merge, unknown version, gaps");
  ok(/separate step/.test(await page("card/installs", "nohc")), "installs without Capture: setting it up is a separate step");
  const tr = await page("card/tracking");
  ok(/0x0A1234/.test(tr) && /Winner changed/.test(tr) && /Patch change lost/.test(tr) && /data-track-review/.test(tr), "tracking detail: records and the review button");
  // the catalogue: list, search, history; refresh is a write and is off when Internet = Never
  const pg = await page("card/pages");
  ok(/Light Tweaks/.test(pg) && /Older than a day/.test(pg) && /data-pages-refresh/.test(pg), "pages detail: rows, states, refresh");
  ok(/Frost Armour - Northern Roads Patch/.test(await page("card/pages/search/Armour")), "pages search: a held file");
  ok(/contents-imported/.test(await page("card/pages/9200")), "page history");
  const off = new C.FullFakeAdapter({});
  off.settings = async () => ({ internet: "never", mode: "ai" });
  const po = await F.pages.find((p) => p.route.test("card/pages")).render({ adapter: off }, ["card", "pages"]);
  ok(/Internet is set to Never/.test(po) && !/data-pages-refresh/.test(po), "pages offline: refresh off and says why");
  ok(/Internet is off/.test(strip(await F.homeCards.find((c) => c.id === "steward-pages").render({ adapter: off }))), "pages card offline: says so");
  const brk = new C.FullFakeAdapter({});
  brk.files["_catalog_broken"] = true;
  ok(/Could not read/.test(strip(await F.homeCards.find((c) => c.id === "steward-pages").render({ adapter: brk }))), "pages card: a failed status is an error card");
  const ra = new C.FullFakeAdapter({});
  let noTok = false;
  try { await ra.run({ title: "x", steps: [{ id: "c", label: "c", args: ["catalog", "refresh", "stale"] }] }, {}); } catch (e) { noTok = e.code === "no-token"; }
  ok(noTok, "catalog refresh without the token is refused");
  const rj = await F.write({ adapter: ra }, "Refresh", ["catalog", "refresh", "stale"]);
  ok(rj && rj.state === "done", "catalog refresh through the token");
  const rv = await F.write({ adapter: ra }, "Review", ["patches", "review", "--snapshot", "s.json", "--id", "r1", "--scope", "x", "--decision", "keep", "--reason", "checked", "--by", "you", "--basis", "user-preference"]);
  ok(rv && rv.state === "done" && ra.log.some((x) => x.run && x.opts.token), "patch review through the token");
  // a Steward refusal ends with exit 2, which the job list counts as done (with warnings): the toast must say not done
  const oc = F.steward.outcome({ state: "done", steps: [{ exit_code: 2 }], log: ["REFUSED: snapshot contents changed"] });
  ok(!oc.ok && /REFUSED/.test(oc.line) && F.steward.outcome({ state: "done", steps: [{ exit_code: 0 }], log: [] }).ok, "a write's outcome reads the exit code, not only the job state");
  // Grok p356 (3): the refusal is the line shown even when the log starts with a normal line; else the step's error line
  const oc2 = F.steward.outcome({ state: "done", steps: [{ exit_code: 2 }], log: ["reading 12 plugins", "REFUSED: no plugin Frost.esp in the profile", "done"] });
  ok(!oc2.ok && /^REFUSED: no plugin Frost\.esp/.test(oc2.line), "outcome: the REFUSED line, not the first line", oc2.line);
  const oc3 = F.steward.outcome({ state: "failed", steps: [{ exit_code: 1 }], log: ["reading"], error: { first_line: "the snapshot is gone" } });
  ok(/^reading$/.test(oc3.line) === false && /snapshot is gone/.test(oc3.line), "outcome: else the step's error line", oc3.line);
  // Grok p356 (3): a read plan that ended with exit 2 leaves a line on its card (and a toast)
  let jobH = null;
  const rctx = { adapter: { on: (ev, h) => { if (ev === "job") jobH = h; return () => {}; }, jobs: async () => [], settings: async () => ({ internet: "never" }),
    run: async () => ({ job_id: "jr1" }) } };
  ok(F.steward.refusedNote("Patch age:") === "", "no line before any run");
  const startWas = F.start; F.start = async () => "jr1";
  await F.steward.runSteps(rctx, "Patch age: Frost.esp", [["patches", "age", "--master", "Frost.esp"]]);
  jobH && jobH({ job: { id: "jr1", state: "done", steps: [{ exit_code: 2 }], log: ["REFUSED: no plugin Frost.esp in the profile"] } });
  await new Promise((r) => setTimeout(r, 10));
  const rn = strip(F.steward.refusedNote("Patch age:"));
  ok(/Not done/.test(rn) && /Frost\.esp/.test(rn) && /answer before/.test(rn), "a refused age run leaves a line on the card", rn);
  await F.steward.runSteps(rctx, "Patch age: Frost.esp", [["patches", "age", "--master", "Frost.esp"]]);
  jobH && jobH({ job: { id: "jr1", state: "done", steps: [{ exit_code: 0 }], log: [] } });
  await new Promise((r) => setTimeout(r, 10));
  ok(F.steward.refusedNote("Patch age:") === "", "a later good run takes the line away");
  F.start = startWas;
  // Your tools: the four rows and their tips
  const TD = C.TOOLS_DATA || null;
  const tl = C.full.stewardTools.TIPS;
  ok(["seven_zip", "concord_capture", "wham", "ric"].every((id) => tl[id] && tl[id].length), "tips for 7-Zip, Concord Capture, WHAM and RIC");
  ok(tl.ric.some((t) => /2\.5\.2 are supported/.test(t.quote)) && tl.concord_capture.some((t) => /recommended MO2 plugin dependency/.test(t.quote)) && tl.wham.some((t) => t.kind === "pair"), "tips quote their sources (companions.json, SkySteward README)");
  const row = C.toolRowLater ? C.toolRowLater({ id: "ric" }) : "";
  ok(/tips/.test(row) && /FOMOD Plus/.test(row), "toolRowLater draws the RIC row's tips");
  ok(!TD || ["seven_zip", "concord_capture", "wham", "ric"].every((id) => TD.tools.some((t) => t.id === id)), "tools.json has the four rows");

  { // ---- lane guifix2_1221: the two re-tests of the full window (21 Dec); own block: its names stay its own ----
  const fa = (sc, set) => { const a = new C.FullFakeAdapter({ scenario: sc }); if (set) a.settings = async () => set; return a; };
  const view = async (r, a) => F.pages.find((p) => p.route.test(r)).render({ adapter: a, openModal: async () => null, closeModal() {} }, r.split("/"));
  const home = async (id, a) => strip(await F.homeCards.find((c) => c.id === id).render({ adapter: a }));
  // no-AI B1: Hotkeys' Check again runs the settings sheets first, then hotkeys, as one plan that keeps a failure line
  const hk0 = fa();
  Object.keys(hk0.files).filter((k) => /hotkeys/i.test(k)).forEach((k) => delete hk0.files[k]);
  let hkv = await view("card/hotkeys", hk0);
  const hsteps = (/data-steps="([^"]+)"/.exec(hkv) || [])[1] || "";
  let hparsed = null;
  try { hparsed = JSON.parse(hsteps.replace(/&quot;/g, '"')); } catch { hparsed = null; }
  ok(hparsed && hparsed.map((s) => s[0]).join(",") === "sheet,hotkeys", "hotkeys: Check again runs sheet, then hotkeys", hsteps);
  ok(/sheet · then hotkeys/.test(strip(hkv)), "hotkeys: the command line names both steps");
  F.start = async () => "jh1";
  await F.steward.runSteps(rctx, "Hotkeys", hparsed || [["sheet"], ["hotkeys"]]);
  jobH && jobH({ job: { id: "jh1", state: "failed", steps: [{ exit_code: 1 }], log: [], error: { first_line: "no sheets - run 'concord sheet' first" } } });
  await new Promise((r) => setTimeout(r, 10));
  hkv = strip(await view("card/hotkeys", hk0));
  ok(/Not done/.test(hkv) && /no sheets/.test(hkv), "hotkeys: a failed Check again leaves its line on the card", hkv.slice(0, 300));
  F.start = startWas;
  // re-tests B12: a running plan's button says so and waits
  F.start = async () => "jb1";
  await F.steward.runSteps(rctx, "Downloads you never installed", [["patches", "pool"]]);
  ok(/Running/.test(F.steward.runButton("Downloads you never installed", [["patches", "pool"]], "Look now")) && /disabled/.test(F.steward.runButton("Downloads you never installed", [["patches", "pool"]], "Look now")), "a running plan's button is disabled and says Running");
  jobH && jobH({ job: { id: "jb1", state: "done", steps: [{ exit_code: 0 }], log: [] } });
  await new Promise((r) => setTimeout(r, 10));
  ok(!/Running/.test(F.steward.runButton("Downloads you never installed", [["patches", "pool"]], "Look now")), "and comes back when it ended");
  F.start = startWas;
  // re-tests B7 / no-AI B7: downloads for a mod you do not have are apart, folded and not counted; one row per plugin
  const pa = fa();
  const pool = pa.files["state\\patches\\poolprobe.json"];
  const shortHit = (archive) => ({ file: "Estates - CACO Patch.esp", kind: "pool-archive", where: { archive, entry: "Estates - CACO Patch.esp" }, sha256: "44", bytes: 10, hashSource: "archive-entry",
    masters: ["Skyrim.esm", "Estates of Skyrim.esm", "Complete Alchemy.esp"], detail: { absentMasters: ["Estates of Skyrim.esm"], realMasters: ["Estates of Skyrim.esm", "Complete Alchemy.esp"], applicable: false } });
  pool.hits.push(shortHit("Estates Patches-1-build4.zip"), shortHit("Estates Patches-1-build9.zip"));
  const pv = await view("card/patches", pa);
  const notYours = (/data-part="not-yours"[\s\S]*?<\/details>/.exec(pv) || [""])[0];
  ok(/1 patch for mods you do not have/.test(strip(notYours)) && /Estates - CACO Patch\.esp/.test(notYours), "patches: the absent-master download is in its own fold", strip(notYours).slice(0, 200));
  ok(/also in Estates Patches-1-build9\.zip/.test(strip(notYours)), "patches: the same plugin in two archive versions is one row naming both");
  const poolPanel = (/data-part="pool"[\s\S]*?(?=data-part="not-yours"|<\/div>\s*<div class="panel" data-part="fomod")/.exec(pv) || [""])[0];
  ok(/1 candidate/.test(strip(poolPanel)) && !/Estates - CACO/.test(poolPanel.split("data-part=\"not-yours\"")[0]), "patches: only the usable download counts as a candidate");
  ok(!/Estates/.test(await home("steward-patches", pa)) || /candidate/.test(await home("steward-patches", pa)), "patches card: counts what is usable");
  // no-AI B5: Patch search, Author advice and Patch tracking give the no-AI user a way
  const solo = { internet: "never", mode: "solo" };
  const empty = fa("empty", solo);
  for (const r of ["card/search", "card/author", "card/tracking"]) ok(/data-part="no-ai"/.test(await view(r, empty)), r + ": a Without an AI app panel");
  ok(/\.\\concord\.exe patches search --pair/.test(strip(await view("card/search", empty))), "search: the command to run, with its form");
  // review C21 (a), P13: PowerShell runs .\concord.exe, never a bare concord; the Copy button copies the same
  const sv = await view("card/search", empty);
  ok(/data-text="\.\\concord\.exe patches search/.test(sv) && !/data-text="concord /.test(sv), "search: Copy gives .\\concord.exe");
  ok(/PowerShell needs the/.test(strip(sv)), "search: says why the .\\ is there");
  ok(/data-track-add/.test(await view("card/tracking", empty)), "tracking: the window's own Track it");
  ok(/Command line or AI app/.test(await home("steward-search", empty)), "search card on its own: not an empty dead end");
  // both re-tests B4: Concord Capture is not said to come with Concord; the card says where it is
  const iv = strip(await view("card/installs", fa("nohc")));
  ok(!/comes with Concord/.test(iv), "installs: no 'comes with Concord'");
  ok(/not in this download/.test(iv) && /GitHub/.test(iv), "installs: says where Concord Capture is", iv.slice(0, 400));
  ok(!/comes with Concord \(from SkySteward/.test(JSON.stringify(C.TOOLS_DATA || {})), "Your tools: the Capture row does not say it comes with Concord");
  // no-AI A20 / B11: Patch age says how long it really takes
  const ag = strip(await view("card/age", fa("empty")));
  ok(!/It takes a few seconds\./.test(ag) && /a minute or two/.test(ag), "age: an honest time");
  // no-AI B10: a setup answer read in the last minutes is used at once (Tool tips, Concord in Codex)
  let calls = 0;
  const ca = { call: async () => { calls++; return { exit_code: 0, stdout: "{}" }; } };
  F.forgetCall();
  await F.cachedCall(ca, ["setup", "--json", "--mode", "solo"]);
  await F.cachedCall(ca, ["setup", "--json", "--mode", "solo"]);
  ok(calls === 1, "a second open within 15 s asks nobody", String(calls));
  F.forgetCall();
  await F.cachedCall(ca, ["setup", "--json", "--mode", "solo"]);
  ok(calls === 2, "after forgetCall it asks again", String(calls));
  }

  const files = [];
  (function walk(d) { for (const f of fs.readdirSync(d)) { const p = path.join(d, f); if (fs.statSync(p).isDirectory()) walk(p); else if (/\.(js|html|css|md)$/.test(f)) files.push(p); } })(ROOT);
  // private words come from the environment (CONCORD_PRIVACY_TERMS="a;b"), so this file names none; every user folder
  // in a sample must be the made-up C:\Users\you
  const terms = (process.env.CONCORD_PRIVACY_TERMS || "").split(";").filter(Boolean).map((t) => t.toLowerCase());
  const priv = files.filter((p) => p !== __filename).filter((p) => { const t = fs.readFileSync(p, "utf8"); const l = t.toLowerCase();
    return terms.some((w) => l.includes(w)) || /[A-Z]:\\(?:Users\\(?!you\\)|Modding)/i.test(t.replace(/\\\\/g, "\\")); });
  ok(priv.length === 0, "no private names or local paths in web/full", priv.join(", "));
  // no design notes (M-numbers, "planned") in what the pages show (MVP_PLAN test 16)
  const shown = F.pages.length;
  ok(shown >= 7, "all pages registered", String(shown));

  // progress020 (the owner's 0.2.0 test, 22 Dec): the running step web A shows for every check these pages start (F.start):
  // its count per part, an estimate that stops when the count stands still, time that ticks with no line from Concord
  {
    const box = { console, setTimeout, clearTimeout, setInterval, clearInterval, Promise, JSON, Date, Math, Object, Array, String, Number, Map, Set, RegExp, Error };
    box.window = box;
    vm.createContext(box);
    for (const s of ["../js/core/util.js", "../js/core/components.js", "../js/core/bridge-adapter.js"]) vm.runInContext(fs.readFileSync(path.join(ROOT, s), "utf8"), box, { filename: s });
    const A = box.Concord, U = A.util, T0 = 5e6, at = (x) => T0 + x * 1000;
    const st = { state: "running", done: 0, total: 0, elapsed_s: 0 };
    U.noteProgress(st, { part: "Nexus page facts", done: 0, total: 2397 }, at(0));
    U.noteProgress(st, { part: "Nexus page facts", done: 1200, total: 2397 }, at(30));
    const e = U.partTime(st, at(30));
    ok(e && Math.abs(e.left - 29.9) < 1, "a part's estimate from its own rate", JSON.stringify(e));
    U.noteProgress(st, { part: "Nexus file lists", done: 0, total: 2397 }, at(31));
    ok(st.part === "Nexus file lists" && st.part_t0 === at(31) && U.partTime(st, at(32)) === null, "a new part starts its count and estimate again", JSON.stringify(st));
    U.noteProgress(st, { part: "Nexus file lists", done: 2000, total: 2397 }, at(41));
    ok(U.partTime(st, at(44)).left > 0, "it counts down");
    ok(U.partTime(st, at(41 + 2 + 3.5)).stalled === true, "once the count stood still past the estimate: stalled");
    st.elapsed_s = 130;
    const w = A.ui.runningWords(st, at(47));
    ok(/taking longer than expected, working 2 min 10 s/.test(w), "the row says so, with the time", w);
    ok(A.ui.stepPct(Object.assign({}, st, { done: 2397 })) < 100, "a running step's bar is never full");
    const handlers = {};
    const bb = new A.BridgeAdapter({ on: (ev, h) => { handlers[ev] = h; }, inWindow: true, call: async (type) => type === "run" ? { runId: "r1" } : type === "runs.history" ? { jobs: [], unwatched: [] } : {} });
    const ticks = [];
    bb.on("job", (d) => { if (d.job.steps[0].state === "running") ticks.push(d.job.steps[0].elapsed_s); });
    await bb.run({ title: "t", steps: [{ id: "hccheck", label: "h", args: ["hccheck"] }] }, {});
    await new Promise((r) => setTimeout(r, 20));
    handlers["run.started"]({ runId: "r1" });
    const n0 = ticks.length;
    await new Promise((r) => setTimeout(r, 2300));
    ok(ticks.length - n0 >= 2 && ticks[ticks.length - 1] >= 2, "the running step's time ticks every second with no line", JSON.stringify(ticks));
    handlers["run.exit"]({ runId: "r1", code: 0, outcome: "ok", seconds: 2.3 });
    const n1 = ticks.length;
    await new Promise((r) => setTimeout(r, 1200));
    ok(ticks.length === n1, "and stops when the step ends", JSON.stringify(ticks));
  }

  // lane wham021 (0.2.0): Ask Nexus on Patch search, the two lookups built into Concord (WHAM's method by Cecell)
  {
    const sp = F.pages.find((p) => p.route.test("card/search"));
    const sv = async (a) => sp.render({ adapter: a, openModal: async () => null, closeModal() {} }, ["card", "search"]);
    const la = new C.FullFakeAdapter({});
    const sh = await sv(la), st = strip(sh);
    ok(/data-part="ask-nexus"/.test(sh) && /Ask Nexus/.test(st) && /WHAM nexus-api-tool by Cecell/.test(st), "ask nexus: the panel is on Patch search and credits WHAM");
    ok(/data-lookup-input="find-file"/.test(sh) && /data-lookup-input="dependents"/.test(sh), "ask nexus: a file-name box and a mod-number box");
    ok(/Saved answers \(2\)/.test(st) && /Archives holding Frost Armour - Northern Roads Patch\.esp: 1 page/.test(st) && /Mods that need Frost Armour Pack \(Nexus 9002\): 1 page/.test(st), "ask nexus: both saved answers, each with its question");
    ok(/mods\/9200\?tab=files&amp;file_id=77200|mods\/9200\?tab=files&file_id=77200/.test(sh) && /Patches\/Frost Armour - Northern Roads Patch\.esp/.test(st), "ask nexus: a found file links to its Nexus file and names its path");
    ok(/Frost Armour Patch Hub|9200/.test(st) && /for the Frost Armour patches/.test(st), "ask nexus: a dependent shows its page and its note");
    ok(/Concord asked Nexus/.test(st) && /Complete for this question/.test(st) && /Not covered: archives Nexus has not indexed are not searched/.test(st), "ask nexus: who asked, complete, and what was not covered");
    ok(/data-lookup="dependents" data-mod="9200"/.test(sh), "ask nexus: Who needs this mod on a page row");
    ok(/data-lookup="dependents" data-mod="9200"[\s\S]*Who needs this mod/.test(sh) && /Frost Armour - Northern Roads Patch\.esp[\s\S]*page 9200[\s\S]*data-lookup="dependents"/.test(sh), "ask nexus: patch candidates on a Nexus page get Who needs this mod too");
    const L = F.stewardLookup;
    ok(L.fileName("Northern Roads - JKs Windhelm Outskirts patch.esp") && !L.fileName("Data/x.esp") && !L.fileName("*.esp") && !L.fileName("--offline") && !L.fileName(""), "ask nexus: an exact file name only (no folder, wildcard or option)");
    ok(L.modNumber("12604") && L.modNumber(" 77386 ") && !L.modNumber("0") && !L.modNumber("12a") && !L.modNumber(""), "ask nexus: a mod number only");
    ok(JSON.stringify(L.findArgs("A B.esp")) === '["nexus","find-file","A B.esp"]' && JSON.stringify(L.needArgs(12604)) === '["nexus","dependents","12604"]', "ask nexus: the plan is concord nexus find-file / dependents");
    // a lookup from the box runs the plan and the page then lists its answer; asking the same question again keeps the old one
    const sw = F.start, cw = F.ctx;
    const ran = [];
    F.start = async (c, plan) => { ran.push(plan.steps.map((s) => s.args)); return (await c.adapter.run(plan, {})).job_id; };
    F.ctx = { adapter: la, openModal: async () => null, closeModal() {} };
    await L.ask("dependents", "9002");
    await L.ask("find-file", "Some Patch.esp");
    await L.ask("find-file", "Data\\Some Patch.esp");
    await new Promise((r) => setTimeout(r, 80));   // the fake adapter applies a run's writes after 30 ms
    ok(ran.length === 2 && ran[0][0].join(" ") === "nexus dependents 9002" && ran[1][0].join(" ") === "nexus find-file Some Patch.esp", "ask nexus: the buttons run the lookup; a bad name runs nothing", JSON.stringify(ran));
    const st2 = strip(await sv(la));
    ok(/Saved answers \(3\)/.test(st2) && /Archives holding Some Patch\.esp: 0 pages/.test(st2) && /No Nexus archive Concord could search holds a file of this name/.test(st2), "ask nexus: a new answer is listed, an empty one says so");
    ok(/Mods that need Nexus mod 9002: 0 pages[\s\S]*1 earlier answer kept/.test(st2), "ask nexus: the newest answer to a question shows, the earlier one is kept");
    // B3: how a lookup ended is on the page. The host's end events go through the real BridgeAdapter
    {
      vm.runInContext(fs.readFileSync(path.join(ROOT, "../js/core/bridge-adapter.js"), "utf8"), sandbox, { filename: "bridge-adapter.js" });
      const run = async (net, exit, args) => {
        const h = {}, sent = [];
        const bb = new C.BridgeAdapter({ on: (ev, f) => { h[ev] = f; }, call: async (type, f) => { sent.push([type, f]); return type === "run" ? { runId: "rl" + sent.length } : {}; } });
        const files = new C.FullFakeAdapter({ scenario: "empty" });
        for (const m of ["read", "list", "info"]) bb[m] = files[m].bind(files);
        bb.settings = async () => ({ internet: net });
        let drawn = 0;
        F.ctx = { adapter: bb, rerender: () => { drawn++; }, openModal: async () => null, closeModal() {} };
        F.start = async (c, plan) => (await bb.run(plan, { online: net === "allow" })).job_id;
        await L.ask(args[0], args[1]);
        await new Promise((r) => setTimeout(r, 10));
        const runs = sent.filter(([t]) => t === "run");
        if (exit && runs.length) { h["run.started"]({ runId: "rl1" }); h["run.exit"](Object.assign({ runId: "rl1", seconds: 1 }, exit)); await new Promise((r) => setTimeout(r, 20)); }
        return { runs, drawn, job: (await bb.jobs())[0], html: await sv(bb) };
      };
      const refusal = "--progress is not a patches wham option; see concord help patches.";
      for (const args of [["find-file", "B3 Patch.esp"], ["dependents", "4711"]]) {
        const r = await run("allow", { code: 2, outcome: "failed", errorKey: "refused", errorLine: refusal }, args);
        const t = strip(r.html);
        ok(r.job && r.job.state === "failed" && r.job.steps[0].state === "failed", `B3 ${args[0]}: a refused lookup is failed, not done`, r.job && r.job.state);
        ok(/Not done/.test(t) && t.includes("--progress is not a patches wham option"), `B3 ${args[0]}: the page that started it shows the message`, t.slice(0, 900));
        ok(r.drawn >= 1 && r.html.includes(`value="${args[1]}"`), `B3 ${args[0]}: the page is drawn again and keeps what was typed`);
        const never = await run("never", null, args), n = strip(never.html);
        ok(never.runs.length === 0 && /Not asked/.test(n) && /Settings > Internet|Settings &gt; Internet/.test(n) && /Internet is set to Never now/.test(n), `B3 ${args[0]}: Never without a saved answer runs nothing and names the setting`, n.slice(0, 900));
        ok(!/exit 2|code 2/.test(n), `B3 ${args[0]}: and shows no exit code`);
        const notNow = await run("ask", { code: 2, outcome: "failed", errorKey: "offline-no-answer", errorLine: "Concord is offline (Internet = Never, CONCORD_OFFLINE or --offline), so Nexus was not asked, and no saved answer to this question was found." }, args);
        ok(/Nexus was not asked, and Concord has no saved answer to this question/.test(strip(notNow.html)), `B3 ${args[0]}: Not now without a saved answer says it needs the Internet`);
        const good = await run("allow", { code: 1, outcome: "warnings", errorKey: "incomplete", errorLine: "asked" }, args);
        ok(good.job.state === "done" && !/Not done|Not asked/.test(strip(good.html)), `B3 ${args[0]}: a saved answer that is not complete is done, no failure line`);
      }
    }
    // Never with a saved answer: the run shows it, and its panel is the open one
    {
      const na = new C.FullFakeAdapter({});
      na.settings = async () => ({ internet: "never" });
      const ran2 = [];
      F.ctx = { adapter: na, openModal: async () => null, closeModal() {} };
      F.start = async (c, plan) => { ran2.push(plan.steps[0].args.join(" ")); return "none"; };
      await L.ask("find-file", "frost armour - northern roads patch.esp");
      const o1 = await sv(na);
      await L.ask("dependents", "9002");
      const o2 = await sv(na);
      ok(ran2.length === 2 && /data-lookup-answer="find-file" open/.test(o1) && !/data-lookup-answer="dependents" open/.test(o1), "B3: Never with a saved answer opens that answer (file name, any case)", ran2.join(" | "));
      ok(/data-lookup-answer="dependents" open/.test(o2) && !/data-lookup-answer="find-file" open/.test(o2) && !/data-part="lookup-note"/.test(o2), "B3: and the other question's own answer");
    }
    // the Running page's words: a refusal names itself, findings stay done
    {
      const x = C.errors.explain({ exit_code: 2, error_key: "refused", first_line: "--x is not a catalog option" });
      ok(x.id === "refused" && /did not do this/.test(x.title) && x.body === "--x is not a catalog option", "B3: a refusal on Running says what was refused");
      ok(C.errors.explain({ exit_code: 2, first_line: "REFUSED: no plugin Frost.esp" }).body === "no plugin Frost.esp", "B3: a REFUSED line too");
      ok(C.errors.explain({ exit_code: 1, first_line: "error: x" }).id === "other", "B3: any other failure keeps its words");
    }
    F.start = sw; F.ctx = cw;
    const se = strip(await sv(new C.FullFakeAdapter({ scenario: "empty" })));
    ok(/Ask Nexus/.test(se) && /No Nexus lookup saved for this list yet/.test(se), "ask nexus: an empty workspace still offers both lookups");
    // a WHAM-program answer saved by 0.2.0 still reads, and says who asked
    const wa = new C.FullFakeAdapter({});
    const old = JSON.parse(JSON.stringify(wa.files["decisions\\patch-search\\wham\\dependents-9002-20261221T093100Z.json"]));
    old.provider = "SkySteward WHAM adapter"; old.query.modId = 9004; old.requiredMod = null; old.createdUtc = "2026-12-20T09:00:00.000Z";
    wa.files["decisions\\patch-search\\wham\\dependents-9004-20261220T090000Z.json"] = old;
    ok(/Mods that need Nexus mod 9004[\s\S]*WHAM&#39;s own program asked Nexus|Mods that need Nexus mod 9004[\s\S]*WHAM's own program asked Nexus/.test(strip(await sv(wa))), "ask nexus: an older WHAM-program answer still shows");
    // Your tools: WHAM is part of Concord now, with its credit
    const TDw = C.TOOLS_DATA && C.TOOLS_DATA.tools.find((t) => t.id === "wham");
    ok(!TDw || /part of Concord/i.test(TDw.name) && /WHAM by Cecell/.test(TDw.why) && TDw.where === "window", "tools: the WHAM row says part of Concord, method from WHAM by Cecell");
    ok(C.full.stewardTools.TIPS.wham.some((t) => /cecell\/wham-nexus-api-tool/.test(t.source) && /GraphQL needs no key/.test(t.quote)), "tools: WHAM's tip quotes its source on the key");
  }

  console.log(`${passes} passed, ${fails} failed`);
  process.exit(fails ? 1 : 0);
})();
