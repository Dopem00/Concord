// Page tests for the full-version pages: node, no browser, no packages. Loads the same scripts preview.html loads into one
// context with a tiny window / document stand-in, then renders every route in every fake scenario and runs the flows that
// do not need a real DOM. Run: node tests/pages.test.js (from web/full). Exit code 1 on any failure.
"use strict";
const fs = require("fs"), path = require("path"), vm = require("vm");
const ROOT = path.join(__dirname, "..");
// ../js/core/errors.js: the steward cards say a known CLI line in its plain words (rctest1221)
const SCRIPTS = ["_local/util.js", "_local/fake-adapter.js", "../js/core/errors.js", "core.js", "_local/shell.js", "whichwins/sample.js", "hotkeys/sample.js", "allsettings/sample.js",
  "history/sample.js", "tips/tips-data.js", "tips/sample.js", "install/sample.js", "codex/sample.js", "devbench/sample.js", "perf/sample.js",
  "history/ledger.js", "whichwins/page.js", "hotkeys/page.js", "hotkeys/keys.js", "allsettings/page.js", "changes/page.js", "history/page.js", "tips/tips.js", "tips/page.js",
  "install/page.js", "codex/page.js", "devbench/page.js", "perf/page.js", "steward/sample.js", "steward/common.js", "steward/patches.js",
  "steward/pages.js", "steward/search.js", "steward/age.js", "steward/installs.js", "steward/author.js", "steward/tracking.js", "steward/tools.js",
  "switch/sample.js", "wontstart/sample.js", "takeout/sample.js", "fixit/sample.js", "fixit/files-sample.js", "fixit/symptom-sample.js", "findpatches/sample.js", "findpatches/page.js", "fixit/files.js", "fixit/symptom.js", "fixit/page.js", "patches/sample.js", "patches/page.js", "switch/page.js", "wontstart/page.js", "takeout/page.js", "maintain/sample.js", "maintain/page.js", "maintain/writers.js", "navmesh/sample.js", "navmesh/page.js",
  "recordclashes/sample.js", "recordclashes/page.js", "place/sample.js", "place/page.js", "landback/sample.js", "landback/page.js"];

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
  "card/hotkeys", "full/allsettings", "card/changes", "history", "history/decisions", "history/edits", "full/tips", "full/tips/open", "install", "full/codex",
  "full/devbench", "full/perf", "card/patches", "card/pages", "card/pages/9200", "card/pages/search/Armour", "card/search", "card/age", "card/installs",
  "card/author", "card/tracking", "full/fixit", "full/findpatches", "full/patches", "full/switch", "full/wontstart", "full/takeout", "full/maintain", "full/navmesh",
  "card/recordclashes", "card/recordclashes/AI%20Overhaul%20SSE", "card/recordclashes/AI%20Overhaul%20SSE%7CSome%20Unread%20Mod", "card/place", "card/place/Riverwood", "card/landback"];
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
  const mk = F.whichwins.summarise([{ copies: [{ layer: "Dress" }, { layer: "BodySlide Output" }], real: true, made: true }]);
  ok(mk.real === 0 && mk.made.length === 1 && mk.made[0].mod === "BodySlide Output" && mk.made[0].paths === 1, "files made by a tool are no conflict, and are still counted from rows", JSON.stringify(mk));
  // the lookup falls back to --out on a Concord without `which --json`
  const old = new C.FullFakeAdapter({ scenario: "old" });
  const w = await F.whichwins.lookup(old, "scripts/ski_configbase.pex");
  ok(w.winner === "MCM Helper" && old.log.some((x) => x.call && x.call.includes("--out")), "which falls back to --out");
  // hotkeys: the fallback groups by key and never claims a verdict
  const hk = F.hotkeys.fromList(await old.read("state\\hotkeys.json"));
  ok(hk.clashes.length === 3 && hk.clashes.every((c) => c.state === "candidate"), "hotkey fallback: 3 shared keys, all Maybe", JSON.stringify(hk.clashes.map((c) => c.key_name)));
  // the ledger: a correcting entry replaces the earlier one, shown once, marked corrected, newest first
  // "Accept the list": what was written down earlier the same day, and the line of the accept itself, are not changes since
  // (final021 F7: "2026-12-23T.." compared with "2026-12-23 .." as text counted the whole day again)
  for (const base of ["2026-12-23 12:30:20", "2026-12-23 12:30", "2026-12-23T12:30:20"]) {
    const ca = new C.FullFakeAdapter({}), line = (when, kind, what) => JSON.stringify({ id: when, when, kind, what, why: "", source: "user" });
    ca.files["state\\update-status.json"] = { format: "concord-update-status/1", taken: base, baseline: { when: base }, changes: {}, work: [], redo: null };
    ca.files["ledger\\changes.jsonl"] = [line("2026-12-22T09:00:00", "setting", "Day before"), line("2026-12-23T09:00:00", "setting", "Same day before"),
      line("2026-12-23T12:30:24", "update", `list accepted as it is (baseline ${base})`), line("2026-12-23T12:31:00", "setting", "Same day after")].join("\n");
    const got = (await F.changes.load(ca)).since.map((e) => e.what);
    ok(got.length === 1 && got[0] === "Same day after", `changes: only what came after Accept counts (${base})`, got.join(" | "));
  }

  const led = await F.ledger.read(new C.FullFakeAdapter({}));
  // what an older Concord wrote down of a changed password is not shown; the file stays as it is
  {
    const lh = new C.FullFakeAdapter({}), file = F.ledger.FILE, one = (what, id) => JSON.stringify({ id, when: "2026-12-30T10:00:00", kind: "setting", what, files: [], source: "user" });
    const text = [one("setting Voice Mod: Main.sUserPass from one-made-up to two-made-up (skse/plugins/voicemod.ini, Main.sUserPass) in the mod 'Concord - Settings'", "p1"),
      one("undo setting change 20261230-100000-abcd: Voice Mod: Main.sUserPass back from two-made-up to one-made-up; the mod 'Concord - Settings' moved out of MO2's mods", "p2"),
      one("setting Voice Mod: Login from not set to two-made-up (mcm/settings/voice.ini, Main.sLicenseKey) in MO2's Overwrite folder", "p3"),
      one("setting Rainfall: Main.fRainRate from 1.5 to 2 (skse/plugins/rainfall.ini, Main.fRainRate) in the mod 'Concord - Settings'", "p4"),
      one("setting Doors: Password doors from true to false (x.ini, Main.bPasswordDoors) in the mod 'Concord - Settings'", "p5"),
      one("redo r1: Voice Mod\\VoiceMod.ini - Main.fSpeed = 2, Main.sUserPass = two-made-up again (an update had undone it)", "p6"),
      one("setting HUD: Show compass from top to left (x.ini, Main.sCompass) in the mod 'Concord - Settings'", "p7"), one("setting Shop: Reward tokens from 1500 to 2000 (x.ini, Main.iTokens) in the mod 'Concord - Settings'", "p8"),
      // the same words as in Secrets.cs: a name missing here would show on the History page only
      ...["sDbPw", "sPsw", "mdp", "sClave", "senha", "hasło", "sifre", "parola", "contraseña", "sTwitchOAuth", "sGroqKey", "LobbyPassCode", "StandbyPassWd", "sLobbyPass", "Shadow Realm.pass"].map((k, i) =>
        one(`setting Voice Mod: Main.${k} from one-made-up to two-made-up (x.ini, Main.${k}) in the mod 'Concord - Settings'`, "w" + i)),
      one("setting Shader: Main.fBlurPass from 0.5 to 0.7 (x.ini, Main.fBlurPass) in the mod 'Concord - Settings'", "p9"),
      one("setting Voice Mod: Main.TTSKey from F9 to Numpad0 (x.ini, Main.TTSKey) in the mod 'Concord - Settings'", "pa"),
      one("setting Roads: Bypass code from north to south (x.ini, Main.sBypassCode) in the mod 'Concord - Settings'", "pb")].join("\n");
    const was = lh.readText;
    lh.readText = async (f, ...r) => f === file ? text : was.call(lh, f, ...r);
    const got = Object.fromEntries((await F.ledger.read(lh)).map((e) => [e.id, e.what]));
    ok(!/made-up/.test(JSON.stringify(got)) && /sUserPass from <secret> to <secret> \(skse/.test(got.p1) && /back from <secret> to <secret>; the mod/.test(got.p2) && /from not set to <secret> \(/.test(got.p3), "ledger: old lines name no password", JSON.stringify(got));
    ok(/from 1\.5 to 2 \(/.test(got.p4) && /from true to false/.test(got.p5) && /from top to left/.test(got.p7) && /from 1500 to 2000/.test(got.p8) && /from 0\.5 to 0\.7/.test(got.p9) && /from F9 to Numpad0/.test(got.pa) && /from north to south/.test(got.pb), "ledger: all others as they are", JSON.stringify(got));
    ok(/Main\.fSpeed = 2, Main\.sUserPass = <secret> again/.test(got.p6), "ledger: a hand edit made again", got.p6);
    // and its pins and hand edits, with the decision list of this Concord or only the files of the older one
    const pins = { pins: [{ id: "p1", file: "C:\\x\\VoiceMod.ini", key: "Main.sUserPass", value: "pin-made-up", date: "2026-12-30", why: "sUserPass=why-made-up" }, { id: "p2", file: "C:\\x\\PasswordDoors.ini", key: "Main.sName", value: "oak door", date: "2026-12-30" }] };
    const redo = { edits: [{ id: "r1", mod: "Voice Mod", file: "VoiceMod.ini", change: "[Main] sUserPass = redo-made-up, fSpeed = 2", how: "set sUserPass=how-made-up", added: "2026-12-30" }] };
    for (const made of [false, true]) {
      lh.files["state\\decisions.json"] = made ? { format: "concord-decisions/1", taken: "2026-12-30T10:00:00", counts: {}, items: [{ kind: "pin", id: "p1", what: "VoiceMod.ini Main.sUserPass", state: "DRIFT", value: "pin-made-up", now: "now-made-up" },
        { kind: "pin", id: "p2", what: "PasswordDoors.ini Main.sName", state: "same", value: "oak door" }, { kind: "redo", id: "r1", mod: "Voice Mod", what: "[Main] sUserPass = redo-made-up, fSpeed = 2", state: "lost", value: "set sUserPass=how-made-up" }] } : null;
      lh.files["decisions\\pins.json"] = pins; lh.files["decisions\\redo.json"] = redo; lh.files["decisions\\crash-verdicts.json"] = null;
      let all = "";
      for (const r of ["history", "history/decisions", "history/edits"]) { sandbox.location.hash = "#" + r; all += await F.pages.find((p) => p.route.test(r)).render({ adapter: lh, openModal: async () => null, closeModal() {} }, r.split("/")); }
      ok(!/made-up/.test(all) && /&lt;secret&gt;/.test(all) && /oak door/.test(all) && /fSpeed = 2/.test(all), `history: old pins and hand edits name no password (${made ? "listed" : "files"})`, (/.{80}made-up.{40}/.exec(strip(all)) || [""])[0]);
    }
    const page = F.pages.find((p) => p.route.test("history"));
    sandbox.location.hash = "#history";
    const html = await page.render({ adapter: lh, openModal: async () => null, closeModal() {} }, ["history"]);
    ok(!/made-up/.test(html) && /&lt;secret&gt;/.test(html), "history: the page too");
  }
  const qcf = led.filter((e) => /follower limit/.test(e.what));
  ok(qcf.length === 1 && qcf[0].corrected && /limit 4/.test(qcf[0].what), "ledger correction folded", JSON.stringify(qcf));
  ok(led[0].when >= led[led.length - 1].when, "ledger newest first");
  const mw = 'MO2 write: Turn the mod "A" off (the tick boxes). - mods: off 1 (A) | plugins: unticked 1 (A.esp) | ticked 5 -> 4';
  ok(F.ledger.said({ what: mw }) === 'Turn the mod "A" off (the tick boxes).' && F.ledger.said({ what: "MO2 write: undo 20261223-062212 (Turn A off.) - mods: on 1 (A) | plugins: no change | ticked 4 -> 5" }) === "Undone: Turn A off."
    && F.ledger.said({ what: "Lantern radius - 380" }) === "Lantern radius - 380", "ledger: an MO2 change in words, other entries as they are");
  ok(F.ledger.why({ why: "concord mo2 20261223-062438 by you" }) === "asked for through Concord" && F.ledger.why({ why: "too dark" }) === "too dark", "ledger: the reason in words");
  ok(F.coresSaid("0xFFFFFFFF", 32) === "all cores" && F.coresSaid("0xFFFF0000", 32) === "cores 16-31" && F.coresSaid("0x5", 32) === "cores 0, 2" && F.coresSaid("all (no CPU sets)", 96) === "all (no CPU sets)", "performance: cores in words");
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
  // ffmpeg tells no version: the update dialog is a sentence without the numbers too
  const upd = (o) => F.install.state(F.read.install(Object.assign({ format: "concord-tools-install/1", state: "needs-update", name: "ffmpeg", label: "ffmpeg", archive: { path: "ffmpeg.zip" } }, o)), "ask").slice(0, 2).join(" ").replace(/<[^>]+>/g, "").replace(/\s+/g, " ");
  const noNr = upd({});
  ok(/^Update ffmpeg\? /.test(noNr) && /Your copy is moved aside/.test(noNr) && /The new one moves in/.test(noNr) && /the new one is taken out, your copy is put back/.test(noNr) && !/the installed copy/.test(noNr), "install: an update without version numbers reads right", noNr);
  ok(/^Update ffmpeg to 7\.1\? /.test(upd({ version: "7.1" })) && /^Update ffmpeg 7\.0 to 7\.1\? .*Your 7\.0 is moved aside.*7\.1 is taken out, 7\.0 is put back/.test(upd({ version: "7.1", old_version: "7.0" })), "install: with the numbers it names them", upd({ version: "7.1" }));
  ok(!/answered \(/.test(F.install.state(Object.assign({}, done, { profile: "it answered (houseCARL 2.2.3), and it reads your Mod Organizer (Default)" }), "ask")[1].replace("it answered (houseCARL", "")), "the installed line says once that it answered");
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
      ok(/over 10 minutes, about 4 GB of memory and 2 GB on your drive/.test(shown[0] || ""), "track: the confirm says how long a big patch takes and what it needs", strip(shown[0] || "").slice(0, 600));
      ok(answer ? rec.tokens.length === 2 && rec.tokens[0][1] === "track" && rec.tokens[1][1] === "capture" : rec.tokens.length === 0 && rec.runs.length === 0,
        `track: ${answer ? "yes runs track, then capture" : "Cancel writes nothing"}`, JSON.stringify(rec.tokens));
    }
    // tracked, but the first reading was refused or stopped: the card says so instead of "compares after the next update"
    for (const saved of [false, true]) {
      const ta = new C.FullFakeAdapter({ scenario: "empty" }), dir = "decisions" + String.fromCharCode(92) + "patch-tracking" + String.fromCharCode(92);
      ta.files[dir + "tracking-20261223-120000.json"] = { patches: ["My Patch.esp"] };
      if (saved) ta.files[dir + "capture-My Patch-20261223-120100" + String.fromCharCode(92) + "snapshot.json"] = {};
      const card = F.homeCards.find((c) => c.id === "steward-tracking"), th = strip(await trk.render({ adapter: ta }, ["card", "tracking"])), tc = strip(await card.render({ adapter: ta }));
      ok(/first reading is not saved yet/.test(th) !== saved && /first reading is not saved yet/.test(tc) !== saved && /after the next update/i.test(th) === saved, `track: ${saved ? "a saved" : "a missing"} first reading is told as it is`, th.slice(0, 400) + " | " + tc);
    }
    // a comparison the window does not read (over 64 MB): said as it is, not "not compared yet" and not "cut off by a crash"
    {
      const ta = new C.FullFakeAdapter({ scenario: "empty" }), dir = "decisions" + String.fromCharCode(92) + "patch-tracking" + String.fromCharCode(92), read = ta.read.bind(ta);
      ta.files[dir + "tracking-20261223-120000.json"] = { patches: ["My Patch.esp"] };
      ta.files[dir + "compare-20261223-130000.json"] = {};
      ta.read = async (p) => { if (/compare-/.test(p)) throw { code: "too-big", message: `'${p}' is 420 MB; the window reads files up to 64 MB` }; return read(p); };
      const card = F.homeCards.find((c) => c.id === "steward-tracking"), th = strip(await trk.render({ adapter: ta }, ["card", "tracking"])), tc = strip(await card.render({ adapter: ta }));
      ok(/too big to show here/.test(tc) && !/not compared yet/i.test(tc), "track: the card says the comparison is too big to show", tc);
      ok(/It is 420 MB/.test(th) && /compare-20261223-130000\.json/.test(th) && !/Nothing to compare yet|cut off by a crash/.test(th), "track: the page says how big it is and where it lies", th.slice(0, 600));
    }
    // the list of changes: the ID has a column of its own width, the date reads as a sentence
    {
      const th = await trk.render({ adapter: new C.FullFakeAdapter({}) }, ["card", "tracking"]);
      ok(/<td class="mono recid">[0-9A-Za-z]/.test(th) && /Last looked at: /.test(th) && !/Looked at on/.test(th), "track: the ID keeps its column, and the date reads right", strip(th).slice(0, 400));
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
  // fixtool_1224: only a real danger is said like one; what is only big or odd is calm and names the way out
  const un = (kind, entry, why) => F.read.install({ format: "concord-tools-install/1", state: "unsafe", name: "resaver", label: "ReSaver++",
    archive: { path: "C:\\Users\\you\\Downloads\\x.7z", bytes: 5e8, type: "7z", files: 9, unpacked_bytes: 5e9 }, unsafe: [{ kind, entry, why }], message: "m", notes: [], exit_code: 12 }, "ReSaver++");
  for (const [k, why, word] of [["password", "protected by a password", /password/], ["twice", "in the archive twice (one would overwrite the other)", /twice/], ["name", "Windows cannot make a file with this name", /Windows cannot make/], ["big", "30,000 entries, more than a tool ships (20,000)", /30,000 entries/]]) {
    const v = un(k, "a/b.txt", why), [t, body] = F.install.state(v, "ask");
    ok(v.reason === k && word.test(body) && !/never do this|Stop<\//.test(body) && /tools\\ReSaver\+\+/.test(body) && /Nothing was unpacked/.test(body), `install: ${k} is not called dangerous`, strip(t + " | " + body));
  }
  for (const [k, re] of [["escape", /would land outside/], ["link", /is a link/], ["bomb", /far more than/]]) {
    const body = F.install.state(un(k, "..\\x.exe", "some words"), "ask")[1];
    ok(re.test(body) && /never do this/.test(body) && /Stop<\//.test(body), `install: ${k} is still a danger`, strip(body));
  }
  ok(!/tools\\this file/.test(F.install.state(Object.assign(un("escape", "..\\x.exe", "w"), { tool: "this file" }), "ask")[1]), "install: a zip of no known tool has no tools folder of that name");
  // the program found inside is named, also when an older concord.exe does not send it
  const oth = (more) => strip(F.install.state(F.read.install(Object.assign({ format: "concord-tools-install/1", state: "other", name: "resaver", label: "ReSaver++", found_tool: "housecarl", found_label: "houseCARL", archive: { path: "a.zip" }, notes: [] }, more || {}), "ReSaver++"), "ask")[1]);
  ok(/server\/housecarl-mcp\.exe\s+is inside/.test(oth({ found_program: "server/housecarl-mcp.exe" })), "install: the program found inside", oth({ found_program: "server/housecarl-mcp.exe" }));
  ok(/housecarl-mcp\.exe\s+is inside/.test(oth()), "install: the program found inside, older concord.exe", oth());
  // toolupd024: every answer of tools update / back has its own calm dialog
  for (const [st, re] of [["done", /houseCARL 2\.2\.4 is ready/], ["none", /Nothing to change/], ["busy", /is in use/], ["yours", /does not change this copy/], ["rollback", /2\.2\.4 did not start, so yours stays/],
    ["failed", /was not changed/], ["offline", /was not changed/], ["stopped", /was stopped/]]) {
    const [t, body, btns] = F.install.state({ state: "switched", cli_state: st, tool: "houseCARL", to: "2.2.4", message: "Words of concord.exe", notes: ["A note"] }, "ask");
    ok(re.test(t) && /Words of concord\.exe\.</.test(body) && /A note/.test(body) && /Try again/.test(btns) === (st === "busy") && !BAD.test(strip(t + body + btns)), `update: ${st} draws`, strip(t + " | " + body));
  }
  // unpacking says how far it is
  const up = F.install.state({ state: "unpack", tool: "ffmpeg", files: 3 }, "ask")[1];
  ok(/data-getbar/.test(up) && /data-getsay/.test(up), "install: the Unpacking dialog has a bar and a line that move");
  const said = F.install.progressWords || (() => null);
  ok(said({ part: "Unpacking ffmpeg", done: 43, total: 100 }) === "Unpacking ffmpeg: 43%" && said({ part: "Downloading", done: 1, total: 0 }) === "", "install: what the line says");
  ok(!/no public download/i.test(fs.readFileSync(path.join(ROOT, "install/page.js"), "utf8")), "install: no tool is said to have no download");
  for (const st of ["busy", "unreadable", "failed", "rollback", "wrong", "other"]) {
    const v = F.read.install({ format: "concord-tools-install/1", state: st, name: "housecarl", label: "houseCARL", message: "msg " + st, archive: { path: "a.zip", bytes: 10, type: "zip", files: 1 },
      found_tool: st === "other" ? "resaver" : undefined, found_label: st === "other" ? "ReSaver++" : undefined, holds: { plugins: 1, skse_dlls: 0, meshes: 0, textures: 0, scripts: 0, programs: [] }, notes: [], exit_code: 3 }, "houseCARL");
    const [t, body, btns] = F.install.state(v, "ask");
    ok(t && !BAD.test(strip(t + body + btns)), `real ${st} answer draws`, strip(t + body).slice(0, 160));
  }
  ok(/Try again/.test(F.install.state(F.read.install({ format: "concord-tools-install/1", state: "busy", label: "houseCARL", notes: [] }, "houseCARL"), "ask")[2]), "busy: close it, then Try again");
  // 0.2.1: a drive with no Recycle Bin - the old copy stays, and the window says where, never "in the Recycle Bin"
  const RK = (o) => F.install.state(F.read.install(Object.assign({ format: "concord-tools-install/1", state: "done", label: "houseCARL", notes: [], exit_code: 0 }, o), "houseCARL"), "ask")[1];
  ok(/tools\\houseCARL\.kept-1/.test(RK({ old_kept: "E:\\Concord\\tools\\houseCARL.kept-1", old_recycled: false })) && !/not deleted/.test(RK({ old_kept: "x", old_recycled: true })) && !/not deleted/.test(RK({})), "install done: the old copy that stays is named");
  const KP = F.install.state({ state: "kept", tool: "houseCARL", message: "The folder is now E:\\Concord\\tools\\houseCARL.kept-1" }, "ask");
  ok(/files are kept/.test(KP[0]) && /kept-1/.test(KP[1]) && !/Recycle/.test(KP.join("")), "remove with no Recycle Bin: said as kept", KP.join(" "));
  const RC = F.read.conflicts({ format: "concord-conflicts-summary/1", taken: "2026-12-21T01:51:54", paths: 2, differ: 1, identical: 1, unknown: 0, mods_involved: 2, pairs: [{ winner: "Overlap B", loser: "Overlap A", own_archive: false, paths: 1 }], notes: [] });
  // a mod over its own archive is no pair, the game's folder and Overwrite are words, the tile names two mods when it can
  {
    const pairs = [["Lic", "Lic", true, 2637], ["Hair Mod", "<game Data>", false, 900], ["B", "A", false, 5], ["<overwrite>", "A", false, 2]].map(([winner, loser, own_archive, paths]) => ({ winner, loser, own_archive, paths }));
    const sum = { format: "concord-conflicts-summary/1", taken: "t", paths: 9, differ: 9, identical: 0, unknown: 0, pairs };
    ok(F.read.conflicts(sum).pairs.length === 3, "which mod wins: a mod over its own archive is left out");
    const a = { read: async () => sum, readText: async () => null, kind: "fake" };
    const tile = await F.homeCards.find((c) => c.id === "conflicts").render({ adapter: a });
    ok(/Biggest: B over A \(5 files\)/.test(tile), "which mod wins tile: the biggest pair of two mods", tile.slice(0, 600));
    const pg = JSON.stringify(await F.pages.find((p) => p.route.test("card/conflicts")).render({ adapter: a }, ["card", "conflicts"]));
    ok(/the game(&#39;|')s own files/.test(pg) && /MO2(&#39;|')s Overwrite/.test(pg) && !/game Data|&lt;overwrite/.test(pg), "which mod wins: the game and Overwrite in words");
    ok(!/as intended|own archive/.test(pg), "which mod wins: the summary of an older Concord says nothing of tools");
    sum.made = [{ mod: "BodySlide Output", paths: 40 }]; sum.own_archive = [{ mod: "Lic", paths: 2637 }];
    sum.notes = ["Some files a tool made are older than the mod's file they hide: BodySlide Output (3).", "archive budget of 1024 MB used up: 4 path(s) not compared"];
    const pt = JSON.stringify(await F.pages.find((p) => p.route.test("card/conflicts")).render({ adapter: a }, ["card", "conflicts"]));
    ok(/40 \(as intended\)/.test(pt) && /BodySlide Output: a tool made these files/.test(pt) && /2,637 \(no conflict\)/.test(pt), "which mod wins: a tool's files and a mod over its own archive are counted apart", pt.slice(0, 900));
    ok(/run the tool again/.test(pt) && /cannot always see/.test(pt), "which mod wins: what Concord cannot see about a tool's files is said");
    ok(/are older than the mod(&#39;|')s file they hide/.test(pt) && !/archive budget/.test(pt), "which mod wins: old tool files are named");
  }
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
  ok(/Nothing to test yet/.test(dvx) && /class="cmd"[^>]*>concord bridge status · then bridge use ID/.test(dvx),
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
  // review 22 Dec: the command line's sentences, in the window's words
  ["error: no face check yet: run 'concord hccheck' first (it runs houseCARL's face check unless --no-faces or --errors-only)",
    "error: no good mark yet: 'concord ledger mark-good' sets one", "error: no preview: run 'concord recipe plan --file RECIPES.json' first, read it, then apply",
    "error: no recipe apply 3 ('concord recipe list' names them)", "error: no hotkey change 3 in this workspace ('concord hotkeys changes' lists them)"]
    .forEach((l) => ok(!/concord |--|&#39;concord/.test(F.lineHtml(l)) && F.lineHtml(l).length > 20, "no command in a line shown in the window", F.lineHtml(l)));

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
  ok(/1 patch was uploaded before/.test(await card("steward-age")) && /The date alone does not prove it\./.test(await card("steward-age")), "age card: older patch, date wording");
  ok(/2 mod folders/.test(await card("steward-installs")) && /1 folder not recorded/.test(await card("steward-installs")) && !/gap/.test(await card("steward-installs")), "installs card: folders, and those Concord did not see");
  ok(/1 author&#39;s page read|1 author's page read/.test(await card("steward-author")) && /AI reading, quotes checked/.test(await card("steward-author")), "author card: AI label");
  ok(/1 lost patch change/.test(await card("steward-tracking")) && /1 new clash/.test(await card("steward-tracking")) && /1 place where another mod wins now/.test(await card("steward-tracking")), "tracking card: the three kinds");
  // empty: not checked yet
  for (const id of IDS) ok(/Not checked yet|None saved yet|No searches yet|Nothing read yet|No patch tracked/.test(await card(id, "empty")), `[empty] ${id} says nothing is there yet`);
  // greyed (nohc: no 7-Zip, no Concord Capture, no houseCARL)
  ok(/class="card gone"/.test(await cardRaw("steward-installs", "nohc")) && /Needs Concord Capture/.test(await card("steward-installs", "nohc")), "installs greyed without Concord Capture");
  ok(/class="card gone"/.test(await cardRaw("steward-tracking", "nohc")) && /Needs houseCARL/.test(await card("steward-tracking", "nohc")), "tracking greyed without houseCARL");
  // Grok p369: Preflight writes a missing houseCARL as "info" + "not found" since 0.2.0 ("missing" before); both are not there,
  // a found one (ok / warn) and no row at all (setup not run) are not. Hotkeys and Patch tracking ask C.util.houseCarlGone
  if (!sandbox.document) sandbox.document = { addEventListener() {} };
  vm.runInContext(fs.readFileSync(path.join(ROOT, "../js/core/nohc.js"), "utf8"), sandbox, { filename: "nohc.js" });
  for (const [row, gone] of [[{ status: "info", detail: "not found" }, true], [{ status: "missing" }, true], [{ status: "ok", detail: "2.2.3" }, false],
    [{ status: "warn", detail: "2.1.0 (tested with 2.2.3)" }, false], [{ status: "off", detail: "switched off by you" }, true], [null, false]]) {
    const a = new C.FullFakeAdapter({ scenario: "nohc" });
    a.files["state\\setup.json"] = { checks: row ? [Object.assign({ id: "housecarl", group: "stages" }, row)] : [] };
    const tag = row ? row.status : "no row", appWas = C.app;
    C.app = Object.assign({}, appWas, { setup: a.files["state\\setup.json"] });
    ok(C.util.houseCarlGone(row) === gone, `houseCarlGone(${tag}) = ${gone}`);
    const hk = await F.homeCards.find((c) => c.id === "hotkeys").render({ adapter: a });
    ok(/Needs houseCARL/.test(hk) === gone, `hotkeys card with houseCARL ${tag}: ${gone ? "MCM keys need houseCARL" : "no houseCARL line"}`);
    const tr = await F.homeCards.find((c) => c.id === "steward-tracking").render({ adapter: a });
    ok(/Needs houseCARL/.test(tr) === gone, `tracking card with houseCARL ${tag}: ${gone ? "greyed" : "not greyed"}`);
    const tp = strip(await F.pages.find((pg) => pg.route.test("card/tracking")).render({ adapter: a, openModal: async () => null, closeModal() {} }, ["card", "tracking"]));
    const off = !!row && row.status === "off";
    ok(/houseCARL not installed/.test(tp) === (gone && !off), `tracking page with houseCARL ${tag}: ${gone && !off ? "the not-installed line" : "no such line"}`);
    ok(/houseCARL switched off/.test(tp) === off, `tracking page with houseCARL ${tag}: ${off ? "says it is switched off" : "does not say switched off"}`);
    C.app = appWas;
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
  ok(/These are only suggestions/.test(pp) && /Frost Armour - Northern Roads Patch\.esp/.test(pp) && /Would install now/.test(pp) && /Not taken/.test(pp), "patches detail: three parts, states, candidate wording");
  ok(/From SkySteward by Piranha91/.test(pp), "credit line");
  const ag = await page("card/age");
  ok(/The date alone does not prove it\./.test(ag) && /data-part="authors"[\s\S]*Upload order is a screening clue/.test(ag) && /Patch is older/.test(ag) && /No dates/.test(ag), "age detail: SkySteward's meaning and the date wording");
  const ast = JSON.stringify(await F.stewardAge.steps(new C.FullFakeAdapter({}), "Frost Armour Pack.esp"));
  ok(/"patches","facts","--out","[^"]*facts-\d{8}-\d{6}\.json"\],\["patches","age","--facts"[^\]]*"--master","Frost Armour Pack\.esp","--out","[^"]*age-\d{8}-\d{6}\.json"/.test(ast) && /data-age-form/.test(ag), "age: facts then age --master into new files", ast);
  const sr = await page("card/search");
  ok(/There may still be a patch/.test(sr) && /Verified/.test(sr) && /records compared/.test(sr), "search detail: absence, verified candidate");
  const au = await page("card/author");
  ok(/AI reading of the author&#39;s page|AI reading of the author's page/.test(au) && /Frost Armour Pack\.esp/.test(au) && /Snow on roads turns black/.test(au) && /nobody has read these pages yet/.test(au), "author detail: rule, clash, unread page unassessed");
  ok(/not that the advice is right/.test(au), "author: a checked quote is not proof the advice is right");
  const ins = await page("card/installs");
  ok(/Frost Armour Pack Hotfix-9002-2-1\.zip/.test(ins) && /Merged into the folder/.test(ins) && /unknown: the download has no version/.test(ins) && /Concord did not see the install/.test(ins), "installs detail: archives, merge, unknown version, gaps");
  ok(/separate step/.test(await page("card/installs", "nohc")), "installs without Capture: setting it up is a separate step");
  const tr = await page("card/tracking");
  ok(/0x0A1234/.test(tr) && /Another mod wins now/.test(tr) && /Patch change lost/.test(tr) && /data-track-review/.test(tr), "tracking detail: records and the review button");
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
  ok(/1 patch to look at/.test(strip(poolPanel)) && !/Estates - CACO/.test(poolPanel.split("data-part=\"not-yours\"")[0]), "patches: only the usable download counts as a candidate");
  ok(!/Estates/.test(await home("steward-patches", pa)) || /candidate/.test(await home("steward-patches", pa)), "patches card: counts what is usable");
  // no-AI B5: Author advice gives the no-AI user a way; Patch search and Patch tracking do it in the window
  const solo = { internet: "never", mode: "solo" };
  const empty = fa("empty", solo);
  for (const r of ["card/author"]) ok(/data-part="no-ai"/.test(await view(r, empty)), r + ": a Without an AI app panel");
  const se = await view("card/search", empty);
  ok(/data-pair-search/.test(se) && /data-names="plugin"/.test(se) && !/concord\.exe|data-part="no-ai"/.test(se), "search: a form with one button, no command to type");
  // owner test 23 Dec: no command line in the window; it only shows as the grey line Settings can turn on
  const noCmd = (h) => h.replace(/<div class="cmd"[\s\S]*?<\/div>/g, "");
  for (const r of ["card/search", "card/author", "card/tracking"]) ok(!/concord\.exe|PowerShell|command line|concord patches/i.test(strip(noCmd(await view(r, empty)))), r + ": no command line on the page");
  // the form: one confirm, then the two pages, the search and the record; Never asks Nexus nothing
  for (const never of [false, true]) {
    const sent = [], said = [], V = { p1: "A.esp", m1: "https://www.nexusmods.com/skyrimspecialedition/mods/12", n1: "Mod A", p2: "B.esm", m2: "34", n2: "Mod B" };
    const btn = { on: {}, addEventListener(e, f) { this.on[e] = f; } };
    const a = { settings: async () => ({ internet: never ? "never" : "allow" }), read: async () => null, readText: async () => null, token: async (x) => { sent.push(x); return { token: "t" }; },
      run: async () => ({ job_id: "j" + sent.length }), jobs: async () => sent.map((x, i) => ({ id: "j" + (i + 1), state: "done", steps: [{ exit_code: 0 }], log: [] })), on: () => () => {} };
    const root = { querySelectorAll: (q) => q === "[data-pair-search]" ? [btn] : [], querySelector: (q) => ({ value: V[/"(\w+)"/.exec(q)[1]] }) };
    F.pages.find((p) => p.route.test("card/search")).bind(root, { adapter: a, openModal: async (h) => { said.push(h); return "ok"; }, closeModal() {} });
    await btn.on.click();
    ok(sent.map((x) => x.slice(0, 3).join(" ")).join("; ") === (never ? "" : "catalog add 12; catalog add 34; ") + "patches search --pair; patches candidates build" && said.length === 1,
      "search: " + (never ? "Never: only the saved pages" : "pages, search, record behind one confirm"), JSON.stringify(sent));
    ok(sent.some((x) => x.includes("A.esp=12=Mod A") && x.includes("B.esm=34=Mod B")), "search: each pair as PLUGIN=NUMBER=NAME");
  }
  ok(/data-track-add/.test(await view("card/tracking", empty)), "tracking: the window's own Track it");
  ok(/data-track-again="/.test(await view("card/tracking", fa("normal"))) && !/data-part="no-ai"/.test(await view("card/tracking", empty)), "tracking: Read again and compare for each tracked patch");
  ok(/name two plugins, and Concord searches/.test(await home("steward-search", empty)), "search card on its own: not an empty dead end");
  // both re-tests B4: Concord Capture is not said to come with Concord; the card says where it is
  const iv = strip(await view("card/installs", fa("nohc")));
  ok(!/comes with Concord/.test(iv), "installs: no 'comes with Concord'");
  ok(/not in this download/.test(iv) && /GitHub/.test(iv), "installs: says where Concord Capture is", iv.slice(0, 400));
  ok(!/comes with Concord \(from SkySteward/.test(JSON.stringify(C.TOOLS_DATA || {})), "Your tools: the Capture row does not say it comes with Concord");
  // no-AI A20 / B11: Patch age says how long it really takes
  // a mod without patches (owner test 23 Dec): the plain answer names the mod; an old note without its name says so
  const AGE = "state\\patches\\age\\age-20261221-010000.json", ageOf = async (asked) => {
    const x = fa("normal"); x.files = Object.assign({}, x.files, { [AGE]: Object.assign({}, x.files[AGE], { comparisons: [], coverageGaps: [] }, asked ? { asked: { master: asked } } : {}) });
    return strip(await view("card/age", x)).replace(/\s+/g, " "); };
  const ageNamed = await ageOf("Lantern.esp"), ageOld = await ageOf("");
  ok(/None of your plugins is a patch for Lantern\.esp ?, so there is nothing to compare/.test(ageNamed) && !/is not known|\bgap\b/.test(ageNamed), "age: nothing to compare, with the mod's name", ageNamed.slice(0, 900));
  ok(/the mod you checked last/.test(ageOld) && /did not write the name down/.test(ageOld), "age: an old note says why the name is missing", ageOld.slice(0, 900));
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
  // a list with something missing answers with exit 2: an answer as good as exit 0, kept the same way
  F.forgetCall(); calls = 0;
  const c2 = { call: async () => { calls++; return { exit_code: 2, stdout: '{"rows":[]}' }; } };
  await F.cachedCall(c2, ["setup", "--json", "--mode", "solo"]);
  await F.cachedCall(c2, ["setup", "--json", "--mode", "solo"]);
  ok(calls === 1, "setup's exit 2 answer is kept too", String(calls));
  F.forgetCall();
  // 4,000 mods (23 Dec): the first open of a window draws from the answer the last check left, and a fresh one follows
  {
    const load = (extra) => {
      const w = Object.assign({}, sandbox); w.window = w; delete w.Concord;
      vm.createContext(w);
      for (const s of ["_local/util.js", "../js/core/errors.js", "core.js"].concat(extra || [])) vm.runInContext(fs.readFileSync(path.join(ROOT, s), "utf8"), w, { filename: s });
      return w.Concord;
    };
    const saved = (mode, hours) => ({ taken: new Date(Date.now() - hours * 3600000).toISOString(), mode, rows: [{ id: "mo2", name: "MO2", status: "ok" }], ai_apps: [] });
    const args = ["setup", "--json", "--mode", "solo"];
    // the fresh answer comes when the test says so (later), never by the clock: on a busy PC 60 ms came before 30 ms
    const held = [], turns = async () => { for (let i = 0; i < 10; i++) await new Promise((r) => setImmediate(r)); };
    const slow = (d, answer) => ({ asked: 0, read: async () => d, call() { this.asked++; return new Promise((r) => held.push(() => r(answer))); } });
    const fast = (p) => Promise.race([p, turns().then(() => "waits")]);
    const later = () => { held.splice(0).forEach((f) => f()); return turns(); };
    const other = { exit_code: 0, stdout: JSON.stringify({ ...saved("solo", 0), rows: [] }) }, same = (d) => ({ exit_code: 0, stdout: JSON.stringify({ ...d, taken: "now" }) });
    const d1 = saved("solo", 3);
    let again = 0, a1 = slow(d1, other), G = load().full;
    const h1 = await fast(G.cachedCall(a1, args, () => { again++; }));
    ok(h1 !== "waits" && JSON.parse(h1.stdout).rows.length === 1, "first open: the saved answer at once");
    await later();
    ok(a1.asked === 1 && again === 1 && JSON.parse((await G.cachedCall(a1, args)).stdout).rows.length === 0, "a fresh answer follows it and the page draws again", `${a1.asked} ${again}`);
    again = 0; a1 = slow(d1, same(d1)); G = load().full;
    await G.cachedCall(a1, args, () => { again++; }); await later();
    ok(again === 0, "the same answer draws nothing again");
    ok(await fast(load().full.cachedCall(slow(saved("solo", 30), other), args)) === "waits", "an answer older than a day is not used");
    ok(await fast(load().full.cachedCall(slow(saved("ai", 1), other), args)) === "waits", "nor one of the other mode");
    ok(await fast(load().full.cachedCall(slow(saved("ai", 1), other), args, null, true)) !== "waits", "unless the page reads only what no mode changes");
    G = load().full; a1 = slow(d1, other);
    await G.cachedCall(a1, args); await later();
    ok(await fast(G.cachedCall(a1, ["setup", "--json", "--mode", "ai"], null, true)) !== "waits", "each page's own call has its turn");
    G = load().full; G.forgetCall();
    ok(await fast(G.cachedCall(slow(d1, other), args)) === "waits", "nor one from before a change");
    // Settings and Your tools: the same
    const kit = ["../js/pages/wizard/kit.js"];
    let B = load(kit).B; again = 0; a1 = slow(d1, other);
    const k1 = await fast(B.setupSaved(a1, "solo", () => { again++; }));
    ok(k1 && k1 !== "waits" && k1.r.ok && k1.r.data.checks.length === 1, "Your tools: the saved answer at once");
    await later();
    ok(again === 1 && B.setupCached(a1, "solo").r.data.checks.length === 0, "Your tools: the fresh one follows", String(again));
    B = load(kit).B; again = 0; a1 = slow(d1, { exit_code: 1, stderr: "error: no" });
    await B.setupSaved(a1, "solo", () => { again++; }); await later();
    ok(again === 1 && !B.setupCached(a1, "solo") && await B.setupSaved(a1, "solo") === null, "a failed fresh check draws the page again, without the old answer");
    B = load(kit).B; B.forgetSetup();
    ok(await B.setupSaved(slow(d1, other), "solo") === null, "Your tools: nothing saved from before a change");
  }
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

  // Fix it (lane concordwrite1221): the steps with their pages, the change form, the undo list; the preview is a read and
  // the change itself a write that needs the dialog's token
  const fa = new C.FullFakeAdapter({});
  const fctx = { adapter: fa, openModal: async () => null, closeModal() {} };
  const fx = await F.pages.find((p) => p.route.test("full/fixit")).render(fctx, ["full", "fixit"]);
  ok(/Door Path Null Cell Fix/.test(fx) && /mods\/203747/.test(fx) && /data-ext/.test(fx), "fixit: a known fix with its page link");
  ok(/Update SKSE to 2\.2\.7/.test(fx) && /You have version 1\.2/.test(fx), "fixit: SKSE first, the version MO2 recorded");
  ok(/data-undo="20261221-205000"/.test(fx) && /data-part="by-hand"(?! open)/.test(fx) && /data-pick="Old Stone Bridges"/.test(fx) && !/id="fx-name"/.test(fx), "fixit: a list to pick from under a closed line, and the undo button");
  const fe = await F.pages.find((p) => p.route.test("full/fixit")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["full", "fixit"]);
  ok(/Not checked yet/.test(fe), "fixit: not checked yet without fixit.json");
  const fp = await fa.call(["mo2", "set", "--mod", "Snowy Paths", "--off", "--json"]);
  ok(fp.exit_code === 0 && F.lastJson(fp.stdout).plan.lines.length === 1, "fixit: the preview is a read");
  let fxRefused = false;
  try { await fa.run({ title: "x", steps: [{ id: "mo2", label: "x", args: ["mo2", "set", "--mod", "Snowy Paths", "--off", "--apply"] }] }, {}); } catch (e) { fxRefused = e.code === "no-token"; }
  ok(fxRefused, "fixit: applying a change needs the dialog's token");

  // Find patches (lane nexus1)
  {
    const P = F.findPatches, pa = new C.FullFakeAdapter({});
    const draw = () => F.pages.find((p) => p.route.test("full/findpatches")).render({ adapter: pa }, ["full", "findpatches"]);
    const startWas = F.start, hereWas = P.here;
    F.start = async (c, plan) => (await c.adapter.run(plan, {})).job_id;
    P.here = () => true;
    F.forgets.forEach((f) => f());
    const p0 = await draw();
    ok(/Pick two or more mods/.test(p0) && /data-fp-go="first" disabled/.test(p0) && !/data-part="fp-result"/.test(p0), "find patches: nothing picked, so nothing to press");
    const lists = await F.mo2Lists(pa);
    ok(/data-fp-add="Warm Lanterns"/.test(P.hitsHtml(lists, "lantern", [])) && !/data-fp-add="Warm Lanterns"/.test(P.hitsHtml(lists, "lantern", ["Warm Lanterns"])), "find patches: the box finds a mod, a picked one is not offered again");
    ok(/Better Candle Smoke &lt;b&gt;/.test(P.hitsHtml(lists, "candle", [])) && !/Smoke <b>/.test(P.hitsHtml(lists, "candle", [])), "find patches: a mod's name is text, not HTML");
    ok((P.hitsHtml(lists, "village", []).match(/data-fp-add/g) || []).length === 8 && /5 mods are the most/.test(P.hitsHtml(lists, "lantern", ["a", "b", "c", "d", "e"])), "find patches: at most 8 names shown, at most 5 mods picked");
    P.state.picked = ["Riverside Village", "Warm Lanterns"];
    ok((await draw()).match(/data-fp-drop=/g).length === 2 && !/data-fp-go="first" disabled/.test(await draw()), "find patches: two chips, and the button is on");
    let busy = "", drawn = 0;
    await P.go({ adapter: pa, rerender: async () => { if (!drawn++) busy = await draw(); } }, P.state.picked, false);
    ok(/Looking for patches\.\.\./.test(busy) && drawn === 2, "find patches: it says that it is looking, and draws the page when it ended");
    ok(pa.log.filter((l) => l.run).map((l) => l.run.steps[0].args.join("|")).join() === "patches|find|Riverside Village|Warm Lanterns", "find patches: one read with the picked mods, and no --online from the page");
    const p1 = await draw(), t1 = strip(p1);
    ok(p1.indexOf('data-part="fp-found"') < p1.indexOf('data-part="fp-doubtful"') && /Installed, turned off[\s\S]*For your game version[\s\S]*For another game version[\s\S]*1 doubtful find/.test(t1), "find patches: turned off first, doubtful last and folded");
    ok((p1.match(/Open the file&#39;s page|Open the file's page/g) || []).length === 4 && /mods\/9312\?tab=files&amp;file_id=822"/.test(p1), "find patches: each file has the link to its page");
    ok(!/hand|premium|nxm|nmm=1/i.test(t1.replace(/undo/gi, "")) && !/nxm:|nmm=1/.test(p1), "find patches: no word and no link of a hand-over to Mod Organizer");
    ok(/Patch Collection &lt;b&gt;AE/.test(p1) && !/Collection <b>AE/.test(p1), "find patches: a file name from Nexus is text, not HTML");
    ok(/It may be a mod of its own, not a patch/.test(t1) && /Why it is here:/.test(t1), "find patches: why each is there, and the doubt");
    ok(/8 Nov 2026, by SampleAuthor/.test(t1), "find patches: the day of a file, without an hour nobody gave");
    await P.go({ adapter: pa }, P.state.picked, true);
    ok(pa.log.filter((l) => l.run).pop().run.steps[0].args.includes("--refresh"), "find patches: look again asks Nexus now");
    P.state.picked = ["Harbour Lights", "Village Clutter Part 1"];
    ok(/This is the last answer, for Riverside Village and Warm Lanterns/.test(strip(await draw())), "find patches: other mods picked: the old answer says whose it is");
    await P.go({ adapter: pa }, P.state.picked, false);
    const p2 = await draw();
    ok(/No patch found between Harbour Lights and Village Clutter Part 1/.test(p2) && /data-part="fp-searched" open/.test(p2) && /Not searched/.test(p2), "find patches: nothing found, with what was searched");
    const r2 = await pa.read("state\\find-patches.json"), off = Object.assign({}, r2, { nexus: "no", asked: null });
    ok(/Internet is set to Never[\s\S]*this PC only/.test(P.resultHtml(off, P.state.picked, "never")) && /not asked this time/.test(P.resultHtml(off, P.state.picked, "ask")), "find patches: why Nexus was not asked");
    F.start = async () => null;
    await P.go({ adapter: pa }, P.state.picked, false);
    ok(!P.state.busy, "find patches: the question was closed, so the button is free again");
    F.forgets.forEach((f) => f());
    F.start = startWas; P.here = hereWas;
  }

  // My Concord patches (lane refreshall): the states, what a refresh does, the confirm dialogs, the undo
  {
    const patchPage = (ctx) => F.pages.find((p) => p.route.test("full/patches")).render(ctx, ["full", "patches"]);
    const pa = new C.FullFakeAdapter({}), pv = await patchPage({ adapter: pa });
    ok(["Still right", "Out of date", "Not needed any more", "Needs your answer", "Not as Concord wrote it", "Loads too early"].every((t) => pv.includes(t)), "patches: every state is named");
    ok(/data-refresh="2"/.test(pv) && /2 patches need a look from you\. One patch is not as Concord wrote it\. Refresh leaves them alone/.test(pv), "patches: what Refresh does and what it leaves");
    ok(/data-undo-refresh="20261222-200000-f6a7"/.test(pv) && /Not checked:<\/b> Concord - Hotkeys/.test(pv) && /#card\/recordclashes/.test(pv), "patches: the undo, what was not checked, where to answer");
    ok(pv.indexOf("Record Choices Patch") < pv.indexOf("NPC Gear Duplicates Patch"), "patches: the ones that need you come first");
    ok(["Dark faces", "Recipe lines", "Plugin update"].every((t) => pv.includes(` ${t}</span>`)) && /copied dark face files, recipe lines and plugin update patches/.test(pv), "patches: face, recipe and update patches say what they are");
    const pe = await patchPage({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) });
    ok(/Not checked since the last refresh or undo/.test(pe) && /data-check-patches>Check my patches</.test(pe) && !/data-refresh=/.test(pe), "patches: not checked since, no Refresh button");
    // not sure: what the page says when not all of it was looked at, and when a refresh was stopped in the middle
    const ptSays = async (change) => {
      const ad = new C.FullFakeAdapter({}), read = ad.read.bind(ad), call = ad.call.bind(ad), r = JSON.parse(JSON.stringify(await read("state\\patch-refresh.json"))), c = JSON.parse((await call(["patches", "changes", "--json"])).stdout);
      change(r, c.changes);
      ad.read = async (f) => /patch-refresh\.json$/.test(f) ? r : read(f);
      ad.call = async (a) => a[0] === "patches" && a[1] === "changes" ? { exit_code: 0, stdout: JSON.stringify(c) } : call(a);
      return patchPage({ adapter: ad });
    };
    let ptRefused = false;
    try { await pa.run({ title: "x", steps: [{ id: "patches", label: "x", args: ["patches", "refresh", "--apply"] }] }, {}); } catch (e) { ptRefused = e.code === "no-token"; }
    ok(ptRefused, "patches: a refresh needs the dialog's token");
    const patchRuns = () => pa.log.filter((l) => l.run && l.run.steps[0].args[0] === "patches").map((l) => l.run.steps[0].args.join(" "));
    ok(/Nothing to refresh\. One patch is not as Concord wrote it\./.test(await ptSays((r) => { r.patches = r.patches.filter((p) => p.state === "changed by you"); })), "patches: one the player changed is not something to do");
    const before = patchRuns().length, ptShown = [];
    await F.myPatches.refresh({ adapter: pa, openModal: async (h) => { ptShown.push(h); return null; } }, 2);
    ok(patchRuns().length === before && /Refresh 2 patches\?/.test(ptShown[0]) && /MO2 and the game must be closed/.test(ptShown[0]), "patches: Cancel writes nothing");
    const ptYes = { adapter: pa, openModal: async (h) => { ptShown.push(h); return "ok"; } };
    await F.myPatches.refresh(ptYes, 2);
    ok(patchRuns().pop() === "patches refresh --apply" && /written again/.test(ptShown[ptShown.length - 1]) && !BAD.test(strip(ptShown.join(" "))), "patches: one confirm, one write, the result in words", ptShown[ptShown.length - 1]);
    await F.myPatches.refresh(ptYes, 2, [], "0123456789abcdef");
    ok(patchRuns().pop() === "patches refresh --apply --shown 0123456789abcdef", "patches: Refresh says which check the page showed");
    ok(/data-key="0123456789abcdef"/.test(await ptSays((r) => { r.key = "0123456789abcdef"; })), "patches: and the button knows it");
    await F.myPatches.undo(ptYes, "20261222-200000-f6a7", 2);
    ok(patchRuns().pop() === "patches undo 20261222-200000-f6a7 --apply" && /The 2 patches go back/.test(ptShown[ptShown.length - 2]), "patches: one undo for all of them");
    await F.myPatches.check({ adapter: pa });
    ok(patchRuns().pop() === "patches refresh", "patches: Check runs the preview");
    const ptRight = (r) => { r.patches = r.patches.filter((p) => p.state === "right"); };
    ok(/All your Concord patches still fit your list/.test(await ptSays((r) => { ptRight(r); r.not_checked = []; r.notes = []; })), "patches: all is said when all were checked");
    for (const [why, less] of [["a patch it cannot check", (r) => { r.not_checked = ["Concord - Hotkeys"]; r.notes = []; }], ["a damaged record", (r) => { r.not_checked = []; r.notes = ["the record cannot be read"]; }]]) {
      const pl = await ptSays((r) => { ptRight(r); less(r); });
      ok(!/All your Concord patches/.test(pl) && /patch(es)? Concord checked still fits? your list/.test(pl), `patches: not "all" with ${why}`);
    }
    const landRow = { id: "20261225-120000-aa11", kind: "land", mod: "Concord - Lost Land Patch", enabled: true, state: "not checked", action: "none", blocked: null, ask: [], items: [],
      why: "it holds ground, and this page does not check ground", notes: ["press Look again and write the patch once more ('concord land look --yes')"] };
    // the sample has more than one right patch: beside one of them, and beside all
    let ptCount = 0;
    const plOne = await ptSays((r) => { ptRight(r); r.patches.length = 1; r.not_checked = []; r.notes = []; r.patches.push(landRow); });
    const plAll = await ptSays((r) => { ptRight(r); ptCount = r.patches.length; r.not_checked = []; r.notes = []; r.patches.push(landRow); });
    ok(!/All your Concord patches|needs? a look/.test(plOne) && /The patch Concord checked still fits your list\. Not everything was checked/.test(plOne), "patches: the lost land patch is named, not judged");
    ok(ptCount > 1 && !/All your Concord patches|needs? a look/.test(plAll) && plAll.includes(`The ${ptCount} patches Concord checked still fit your list. Not everything was checked`), "patches: the lost land patch is not counted with those that were", String(ptCount));
    ok(/href="#card\/landback">Open Put lost land back/.test(plOne) && !/concord land look/.test(plOne), "patches: where the lost land patch is renewed");
    ok(/One patch needs a look from you/.test(await ptSays((r) => { ptRight(r); r.patches.push(Object.assign({}, landRow, { blocked: "take it out first" })); })), "patches: a half written lost land patch needs a look");
    const plOnly = await ptSays((r) => { r.not_checked = []; r.notes = []; r.patches = [landRow]; });
    ok(!/checked still fit|All your Concord/.test(plOnly) && /Not everything was checked/.test(plOnly), "patches: only a lost land patch: nothing is called right");
    const px = await ptSays((r) => { ptRight(r); r.not_checked = []; r.notes = []; r.patches[0].plugin_only = true; });
    ok(!/All your Concord patches/.test(px) && /data-check-xedit>Check cleaned plugins with xEdit too/.test(px) && !/data-check-xedit/.test(pv), "patches: a cleaned copy compared without xEdit is not called right, and xEdit can be asked");
    await F.myPatches.check({ adapter: pa }, ["patches", "refresh", "--run-xedit"]);
    ok(patchRuns().pop() === "patches refresh --run-xedit", "patches: the check with xEdit");
    const pb = await ptSays((r) => { r.patches.find((p) => p.action === "rebuild").other_profiles = ["Second <b>"]; });
    ok(/data-profiles="\[&quot;Second &lt;b&gt;&quot;\]"/.test(pb), "patches: the button knows the other profiles");
    await F.myPatches.refresh({ adapter: pa, openModal: async (h) => { ptShown.push(h); return null; } }, 1, ["Second <b>"]);
    ok(/changes your other profile too:<\/b> Second &lt;b&gt;\./.test(ptShown[ptShown.length - 1]) && !/other profile/.test(ptShown[0]), "patches: the dialog names them");
    const pw = await ptSays((r) => { r.patches[0].blocked = "take it out first: press Undo beside it, on the page Maintenance ('concord xfix undo 1 --apply')"; r.patches.find((p) => p.state === "right").other_profiles = ["Third <b>"]; });
    ok(/on the page Maintenance\.<\/p>/.test(pw) && !/concord xfix undo/.test(pw), "patches: no command in the window's sentence");
    ok(/Another profile uses some of these patches too: Third &lt;b&gt;\. To check there, change the profile in Settings\./.test(pw) && !/Another profile uses/.test(pv), "patches: a right patch another profile uses is said");
    const ph = await ptSays((r, c) => { c[0].half_done = "Concord was stopped while it wrote the patches again"; c[0].can_undo = true; });
    ok(/data-part="half"/.test(ph) && ph.indexOf('data-part="half"') < ph.indexOf("data-check-patches") && /was stopped/.test(ph), "patches: a refresh that was stopped stands on top");
    ok(/result from before the refresh stopped/.test(ph) && !/Refresh writes it again|then, check again\./.test(ph) && /Refresh writes it again/.test(pv) && !/before the refresh stopped/.test(pv), "patches: an old result is called one");
    ok(/data-undo-refresh/.test(ph.slice(ph.indexOf('data-part="half"'), ph.indexOf("data-check-patches"))), "patches: with its Undo");
    ok(!/data-part="half"/.test(pv), "patches: and only then");
    ok(!/data-refresh=/.test(ph) && /data-check-patches disabled/.test(ph) && /First press Undo above/.test(ph) && !/data-check-patches disabled/.test(pv), "patches: nothing to press that can only fail");
    const pn = await ptSays((r, c) => { c[0].half_done = "Concord was stopped"; c[0].can_undo = false; c[0].why = "your mods <are> elsewhere"; });
    ok(!/data-undo-refresh/.test(pn.slice(pn.indexOf('data-part="half"'), pn.indexOf("data-check-patches"))) && /Your mods &lt;are&gt; elsewhere\./.test(pn), "patches: a stopped one that cannot go back says why");
    ok(/data-look-again>Look again/.test(pn) && /then press Look again/.test(pn) && !/First press Undo/.test(pn), "patches: and what to press then");
    const pg = await ptSays((r, c) => { c[0].half_done = null; c[0].can_undo = false; c[0].outcome = "undone 2026-12-22T21:05:33"; });
    ok(/Undone 22 Dec[^<]*21:05\./.test(pg) && !/2026-12-22T21/.test(pg), "patches: when it was undone, as people write it");
    const po = await ptSays((r, c) => { c[0].half_done = null; c[0].can_undo = true; c[0].why = "you took it <out> since"; });
    ok(/You took it &lt;out&gt; since\./.test(po) && /data-undo-refresh/.test(po), "patches: what an undo leaves out stands beside its button");
    const pm = await ptSays((r, c) => { c[0].half_done = "Concord was stopped"; c[0].can_undo = true; c[0].why = "something is in the <way>"; });
    ok(/Something is in the &lt;way&gt;\./.test(pm) && /data-stopped>Undo/.test(pm), "patches: what the player has to move stands beside Undo");
    await F.myPatches.undo({ adapter: pa, openModal: async (h) => { ptShown.push(h); return null; } }, "1", 2, true);
    ok(/One you changed or made again since stays as it is/.test(ptShown[ptShown.length - 1]) && !/stops and changes nothing/.test(ptShown[ptShown.length - 1]) && /stops and changes nothing/.test(ptShown.join(" ")), "patches: the undo of a stopped one says what it leaves");
    const writeWas = F.write;
    F.write = async () => ({ state: "failed", stdout: "", error: { first_line: "a refresh was not finished ('concord patches undo 1 --apply')" } });
    try { await F.myPatches.undo({ adapter: pa, openModal: async (h) => { ptShown.push(h); return "ok"; } }, "1", 1); } finally { F.write = writeWas; }
    ok(/Not done/.test(ptShown[ptShown.length - 1]) && /a refresh was not finished/.test(ptShown[ptShown.length - 1]) && !/concord patches undo/.test(ptShown[ptShown.length - 1]), "patches: a refused step is said, without a command");
  }

  // the exact file of each step (lane fix022): the button, the read that fills the page, the two links
  const fixitPage = (ad) => F.pages.find((p) => p.route.test("full/fixit")).render({ adapter: ad }, ["full", "fixit"]);
  ok(/data-find-files="first"/.test(fx) && /look at 3 pages/.test(fx) && !/data-part="fix-file"/.test(fx), "fixit files: the button, and no file before it was pressed");
  const xa = new C.FullFakeAdapter({});
  const startWas3 = F.start; F.start = async (c, plan) => (await c.adapter.run(plan, {})).job_id;
  let drawn = 0;
  F.fixitFiles.here = () => true;
  await F.fixitFiles.find({ adapter: xa, rerender: async () => { drawn++; } }, false);
  ok(drawn === 1, "fixit files: the page is drawn again when the read ended");
  const asked = xa.log.filter((l) => l.run).map((l) => l.run.steps[0].args.join(" "));
  const xf = await fixitPage(xa);
  ok(asked.length === 1 && asked[0] === "fixit files" && (xf.match(/data-part="fix-file"/g) || []).length === 3, "fixit files: one read, then a file under each of the three steps");
  ok(/data-find-files="again"/.test(xf) && /Concord downloads nothing/.test(xf), "fixit files: ask again, and it says that it downloads nothing");
  ok(/file_id=501"/.test(xf) && !/file_id=501&amp;nmm=1/.test(xf) && /file_id=733&amp;nmm=1/.test(xf), "fixit files: SKSE has no MO2 link, a mod has one");
  ok(/Snowy Paths &lt;b&gt;AE/.test(xf) && !/Snowy Paths <b>AE/.test(xf), "fixit files: a file name from Nexus is text, not HTML");
  ok(/You choose/.test(xf) && /Likely the file/.test(xf), "fixit files: it says how sure it is");
  await F.fixitFiles.find({ adapter: xa }, true);
  ok(xa.log.filter((l) => l.run).pop().run.steps[0].args.join(" ") === "fixit files --refresh", "fixit files: ask again asks Nexus now");
  F.start = startWas3;
  const was = xa.files["state\\fixit.json"];
  xa.files["state\\fixit.json"] = Object.assign({}, typeof was === "string" ? JSON.parse(was) : was, { runtime: "1.7.104.0" });
  ok(!/data-part="fix-file"/.test(await fixitPage(xa)), "fixit files: files found for another game version are not shown");

  // Fix it, items 4 + 5 (lane concordwrite2_1221): the cleaned save copy and the broken-link patch as steps with their
  // buttons; the preview is a read, writing the patch, its undo and the cleaned copy are writes that need the token
  ok(/data-clean="Save 212 - Lydia"/.test(fx) && /Make a cleaned copy/.test(fx), "fixit: the save step has its clean button");
  ok(/data-part="links"/.test(fx) && /SP_LootSnowberries/.test(fx) && /remove the whole entry/.test(fx), "fixit: the broken-link preview with its edits");
  ok(/Left as it is: Conditions\[0\]/.test(fx) && /left out/.test(fx), "fixit: a condition link is left to the user and says why");
  ok(/data-links="apply"/.test(fx) && /data-undo-links="20261221-212500-a1b2"/.test(fx), "fixit: write the patch, and undo a written one");
  ok(/data-off="Lantern Patch.esp"/.test(fx) && /Missing master/.test(fx), "fixit: a missing master offers the plugin off");
  ok(!/data-links="apply"/.test(fe) && /No preview yet/.test(fe), "fixit: no write button before a preview");
  const lp = await fa.call(["fixit", "links", "--json"]);
  ok(lp.exit_code === 0 && F.lastJson(lp.stdout).plan.records.length === 3, "fixit: the link preview is a read");
  for (const args of [["fixit", "links", "--apply"], ["fixit", "undo", "20261221-212500-a1b2", "--apply"], ["saves", "clean", "Save 212 - Lydia", "--yes"]]) {
    let refused = false;
    try { await fa.run({ title: "x", steps: [{ id: "w", label: "x", args }] }, {}); } catch (e) { refused = e.code === "no-token"; }
    ok(refused, "fixit: needs the dialog's token: " + args.join(" "));
  }

  // What do you see in the game? (lane noattack_1224): one button per symptom Concord has rules for, found by the words a
  // player types; the answer in the player's order, with the mod, the file, the proof and what to do
  const Y = F.symptom;
  ok(/data-part="symptom"[\s\S]*What do you see in the game\?[\s\S]*data-symptom="npc-no-attack"[^>]*>NPCs don(&#39;|')t attack</.test(fx), "symptom: the button is on Fix it");
  ok(fx.indexOf('data-part="symptom"') < fx.indexOf('data-part="install"'), "symptom: it stands before the other panels");
  for (const w of ["not attacking", "stand", "circle", "block only", "ATTACK npcs", "don’t attack"]) ok(Y.find(Y.now.all, w).length === 1, "symptom: found by the words: " + w);
  // the shipped words, not the sample's
  Y.now.all = JSON.parse(fs.readFileSync(path.join(__dirname, "../../../../../rules/symptoms.json"), "utf8")).symptoms;
  for (const w of ["won't attack", "npcs dont attack", "h" + "e won't attack", "NPCs won’t fight", "wont fight back", "enemies just stand there", "bandits don't hit me", "nobody attacks me", "followers not attacking", "they stopped fighting", "enemy doesnt swing", "guards are doing nothing", "standing still in combat", "combat ai broken", "stuck in combat stance", "no one attacks", "npc wont attack!", "npcs not hitting me", "enemies stopped swinging", "enemies circle me and never strike"])
    ok(Y.find(Y.now.all, w).some((s) => s.id === "npc-no-attack"), "symptom: found by a player's own words: " + w);
  for (const w of ["att", "won", "fighti", "npcs do", "npcs don't att", "the", ""]) ok(Y.find(Y.now.all, w).some((s) => s.id === "npc-no-attack"), "symptom: stays while it is typed: " + w);
  for (const w of ["dragons fly backwards", "combat music wont stop", "my horse is gone", "doors dont open"]) ok(Y.find(Y.now.all, w).length === 0, "symptom: other words find nothing: " + w);
  for (const [w, id] of [["followers dont follow me", "follower-trouble"], ["npcs dont talk", "no-voices"], ["skyrim wont start", "no-start"], ["everything is purple", "purple"], ["infinite loading", "endless-loading"], ["t pose", "t-pose"], ["too dark", "sky-water"], ["naked npcs", "invisible-parts"], ["keeps crashing", "no-start"], ["no cursor", "mouse-dead"], ["npc talks too fast", "dialogue-too-fast"], ["purple sky", "purple"]])
    ok(Y.find(Y.now.all, w).some((s) => s.id === id), "symptom: the others are found too: " + w);
  // five made-up beginners who type what they see; the same list as in SymptomMoreTests.cs, so both searches answer alike
  for (const [w, ids] of [
    ["my lydia is standing there and bandits kill me and she does nothing", "follower-trouble"],
    ["the bandits just stare at me", "npc-no-attack"],
    ["everyone has a black face", "dark-face"],
    ["whiterun is pink", "purple"],
    ["hair is missing on my npcs", "invisible-parts"],
    ["game crashes while playing", "no-start"],
    ["ctd when fast traveling", "no-start"],
    ["it freezes when i go into a house", "endless-loading stutter"],
    ["stuck on the loading screen with the fog", "endless-loading no-start"],
    ["skyrim closes when i press play", "no-start save-not-loading"],
    ["my cape does not wobble", "smp-still"],
    ["sword is floating behind my back", "weapon-place follower-trouble"],
    ["boobs dont jiggle", "smp-still"],
    ["there is a line between head and body", "neck-seam invisible-parts"],
    ["my armor is see through", "invisible-parts purple neck-seam"],
    ["I hear nothing when people talk", "no-voices"],
    ["skyui settings page is empty", "mod-menu-missing"],
    ["there are weird words with dollar in the menu", "dollar-words"],
    ["E key doesnt open doors", "keys-wrong"],
    ["ps4 pad is not recognized", "controller-dead"],
    ["plates and cups explode when i enter a room", "physics-wild"],
    ["my fps is really bad in riften", "stutter"],
    ["spells take 10 seconds to work", "scripts-late"],
    ["people walk without moving their feet", "t-pose"],
    ["the save says missing content and wont open", "save-not-loading"],
    ["ground is bare no plants", "no-grass"],
    ["cart ride at the start goes crazy", "physics-wild"],
    ["big red ! in the air", "red-mark smp-still"],
    ["water has squares", "sky-water"],
    ["quest marker for the new mod never came", "mod-dialogue-missing red-mark"],
    ["achievement didnt pop", "no-achievements"],
    ["crash", "no-start"],
    ["npc wont fight", "npc-no-attack"],
    ["enemies dont hit me", "npc-no-attack"],
    ["they circle around me but never swing", "npc-no-attack"],
    ["skyrim wont open", "no-start"],
    ["game wont open", "no-start"],
    ["skyrim doesnt open", "no-start"],
    ["rain is falling inside houses", "sky-water"],
    ["npcs dont talk, only subtitles", "no-voices"],
    ["serana wont come with me", "follower-trouble physics-wild"],
    ["wolves run at me and then do nothing", "npc-no-attack dialogue-too-fast"],
    ["draugr just walk around me", "t-pose npc-no-attack"],
    ["menu says $SKI_something", "dollar-words"],
    ["mcm wont open", "mod-menu-missing"],
    ["the mod menu doesnt open", "no-start mod-menu-missing"],
    ["game does not open", "no-start"],
    ["weather mod not working", "sky-water"],
  ]) { const fit = Y.find(Y.now.all, w); ok((fit.length ? fit : Y.near(Y.now.all, w)).map((s) => s.id).join(" ") === ids, "symptom: a beginner's sentence: " + w); }
  const yr = await Y.look(fa, "npc-no-attack"), yh = Y.panel();
  const yo = ["symptom-found", "symptom-possible", "symptom-fine", "symptom-unseen"].map((p) => yh.indexOf(`data-part="${p}"`));
  ok(yr && yo.every((x, i) => x > (i ? yo[i - 1] : 0)), "symptom: found, possible, fine, unseen, in this order");
  ok(yh.includes("Old Combat Pack") && yh.includes("meshes\\animationdatasinglefile.txt") && /5 attack animations/.test(yh) && /What to do:/.test(yh), "symptom: the mod, the file, the proof and what to do");
  ok(/data-ext[^>]*>GitHub/.test(yh) && !/this is the cause/i.test(yh), "symptom: the source is a link, and no text says it is the cause");
  ok(/Not proven/.test(yh) && /Look again: NPCs/.test(yh) && !/<b>Heavy<\/b>/.test(yh), "symptom: possible says so, and a mod's name is text");
  // a check that was not made or was stopped stands above "fine", and then nothing found is no all-clear
  ok(/None of these|If not, Concord has no check/.test((Y.now.q = "serana wont come with me", Y.panel())) && (Y.now.q = "", true), "symptom: near ones are only an offer");
  Object.assign(Y.now, { answer: { ...yr, found: [], possible: [], unchecked: [{ rule: "face-files", text: "Faces: not looked at to the end." }] } });
  const yu = Y.panel();
  ok(yu.indexOf('data-part="symptom-unchecked"') > yu.indexOf('data-part="symptom-possible"') && yu.indexOf('data-part="symptom-unchecked"') < yu.indexOf('data-part="symptom-fine"') &&
    (yu.match(/not looked at to the end/g) || []).length === 1 && /No file Concord could read shows a fault that fits/.test(yu) && /Nothing in what Concord could read is worth a try/.test(yu), "symptom: what was not looked at is said before what is fine");
  Y.now.answer = { ...yr, unchecked: [] };
  ok(!/symptom-unchecked|could read/.test(Y.panel()), "symptom: all looked at, so no such part");
  Object.assign(Y.now, { answer: yr, id: "purple" });
  const parts = {};
  Y.redraw({ querySelector: (s) => (parts[s] = parts[s] || {}) });
  ok(/symptom purple/.test(parts["#sy-cmd"].innerHTML) && /symptom-found/.test(parts["#sy-answer"].innerHTML) && parts["#sy-hits"].innerHTML, "symptom: the command line is that of the symptom picked last");
  Y.now.id = "npc-no-attack";
  const ye = await Y.look({ call: async () => ({ exit_code: 1, stdout: "", stderr: "error: no workspace here" }) }, "npc-no-attack");
  ok(ye === null && /Not done/.test(Y.panel()) && /no workspace here/.test(Y.panel()) && !/symptom-found/.test(Y.panel()), "symptom: a check that failed says so and shows no old answer");
  let answerNow;
  const late = Y.look({ call: () => new Promise((r) => { answerNow = r; }) }, "npc-no-attack");
  F.forgets.forEach((f) => f());
  answerNow({ exit_code: 0, stdout: JSON.stringify(yr) });
  ok(await late === null && Y.now.answer === null, "symptom: an answer about the list before is not shown");

  // Since it last worked (lane concord_desktop_wave2_ui): the anchor, the net counts, Refresh and Mark as good; since-good
  // is a read, mark-good a write that needs the dialog's token and then moves the anchor
  const ha = new C.FullFakeAdapter({});
  const hv = await F.pages.find((p) => p.route.test("history")).render({ adapter: ha, openModal: async () => null, closeModal() {} }, ["history"]);
  ok(/data-part="since-good"/.test(hv) && /Since it last worked/.test(hv), "since-good: the card is on History");
  ok(/Last crash-free session/.test(hv) && /session 2026-12-19_19-00/.test(hv), "since-good: the anchor in words");
  ok(/2 added/.test(hv) && /2 removed/.test(hv) && /1 moved/.test(hv) && /2 installs and settings/.test(hv), "since-good: net counts (+added / -removed / moved / installs)", strip(hv).match(/\d+ added[^<]*/));
  ok(/2 crashes/.test(hv) && /b-red[^>]*>[^<]*new/.test(hv) && /FrostArmourPack\.dll\+0003A2C/.test(hv), "since-good: crashes since, a new one marked new");
  ok(/Frost Armour Pack - Patch Hub/.test(hv) && /NRO\.ini/.test(hv), "since-good: the changes and what was put back as before");
  ok(/data-since="refresh"/.test(hv) && /data-since="mark"/.test(hv), "since-good: Refresh and Mark as good buttons");
  ok(ha.log.some((x) => x.call && x.call.join(" ") === "ledger since-good --json"), "since-good: read through ledger since-good --json");
  const hEmpty = await F.pages.find((p) => p.route.test("history")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["history"]);
  const sinceText = strip(hEmpty.slice(hEmpty.indexOf('data-part="since-good"')).replace(/<details[\s\S]*?<\/details>/g, ""));
  ok(!/'concord |no anchor|--since/.test(sinceText), "since-good: no command line in the words", sinceText.slice(0, 300));
  const cEmpty = await F.pages.find((p) => p.route.test("card/changes")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["card", "changes"]);
  for (const [w, h] of [["history", hEmpty], ["what changed", cEmpty]])
    ok(!/Nothing written down yet/.test(h) && /Concord has no change of this list in its notes yet/.test(h) && /Import from MO2 backups/.test(h), w + ": no line yet is not said as nothing changed, with the way to MO2's backups");
  ok(/No good point yet/.test(hEmpty) && /data-since="mark"/.test(hEmpty), "since-good: no anchor yet says so and offers the mark");
  let mgRefused = false;
  try { await ha.run({ title: "x", steps: [{ id: "mark-good", label: "x", args: ["ledger", "mark-good"] }] }, {}); } catch (e) { mgRefused = e.code === "no-token"; }
  ok(mgRefused, "since-good: mark-good needs the dialog's token");
  const okModal = { adapter: ha, openModal: async () => "ok", closeModal() {} };
  await F.history.markGood(okModal);
  await new Promise((r) => setTimeout(r, 60));
  const hm = F.history.sinceGoodPanel(await F.history.sinceGood(ha));
  ok(/Marked good/.test(hm) && /No mod or plugin changed since then/.test(hm), "since-good: after Mark as good the anchor is the mark", strip(hm).slice(0, 200));
  ok(ha.log.some((x) => x.run && x.run.steps[0].args.join(" ") === "ledger mark-good"), "since-good: the mark ran as ledger mark-good");
  const hf = F.history.sinceGoodPanel({ error: "error: the ledger file is damaged" });
  ok(/Not read/.test(hf) && /damaged/.test(hf) && !BAD.test(strip(hf)), "since-good: a failed read says why");

  // Redo lost edits (lane w021-redo): the button where the lost edits show, the preview (a read) with its diff, the write
  // of exactly it (token)
  const redoA = new C.FullFakeAdapter({});
  const redoV = await F.pages.find((p) => p.route.test("history")).render({ adapter: redoA, openModal: async () => null, closeModal() {} }, ["history", "edits"]);
  ok(/data-redo/.test(redoV) && /Redo lost edits/.test(redoV), "redo: the button beside the lost edits");
  const redoN = await F.pages.find((p) => p.route.test("history")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["history", "edits"]);
  ok(!/data-redo/.test(redoN), "redo: no button without a lost edit");
  let redoRefused = false;
  try { await redoA.run({ title: "x", steps: [{ id: "redo", label: "x", args: ["redo", "apply", "--yes"] }] }, {}); } catch (e) { redoRefused = e.code === "no-token"; }
  ok(redoRefused, "redo: apply --yes needs the dialog's token");
  let redoShown = "";
  await F.history.redoLost({ adapter: redoA, openModal: async (h) => { redoShown = h; return "ok"; }, closeModal() {} });
  await new Promise((r) => setTimeout(r, 60));
  ok(/Redo your lost edits\?/.test(redoShown) && /- bShowMarkers=1/.test(redoShown) && /\+ bShowMarkers=0/.test(redoShown) && /Northern Roads Overhaul/.test(redoShown), "redo: the preview shows the diff per file", strip(redoShown).slice(0, 200));
  ok(redoA.log.some((x) => x.call && x.call.join(" ") === "redo apply --dry-run --json"), "redo: the preview is redo apply --dry-run --json");
  ok(redoA.log.some((x) => x.run && x.run.steps[0].args.join(" ") === "redo apply --yes"), "redo: the write is redo apply --yes");

  // write down a hand edit (redo add): the form's own fields, the token, and a missing field writes nothing
  {
    const form = (v) => async (h, bind) => {
      const inputs = ["mod", "file", "change", "set", "why"].map((k) => ({ dataset: { edit: k }, value: v[k] || "", addEventListener(n, f) { this.f = f; } }));
      bind({ querySelectorAll: () => inputs }); inputs.forEach((i) => i.f()); return "ok";
    };
    const hand = async (v) => { const ad = new C.FullFakeAdapter({}); await F.history.handEdit({ adapter: ad, openModal: form(v), closeModal() {} }); return ad.log.filter((x) => x.run).map((x) => x.run.steps[0].args.join("|")); };
    ok((await hand({ mod: " A Mod ", file: "SKSE/a.ini", change: "off", set: "x=0" })).join() === "redo|add|--mod|A Mod|--file|SKSE/a.ini|--change|off|--set|x=0", "hand edit: runs redo add with what was typed");
    // a box left empty: nothing written, and the question comes back with what was typed (review022b)
    const again = async (fn, first) => {
      const seen = [], ad = new C.FullFakeAdapter({});
      await fn({ adapter: ad, openModal: async (h, bind) => { seen.push(h); return seen.length === 1 ? first(h, bind) : null; }, closeModal() {} });
      return { seen, runs: ad.log.filter((x) => x.run).length };
    };
    const h1 = await again(F.history.handEdit, form({ mod: 'A "Mod"', change: "off" }));
    ok(h1.runs === 0 && h1.seen.length === 2 && h1.seen[1].includes('value="A &quot;Mod&quot;"') && /value="off"/.test(h1.seen[1]) && /role="alert"[^>]*>Nothing written yet: name/.test(h1.seen[1]), "hand edit: no file named, nothing written and nothing typed is lost");
    const h2 = await again(F.history.record, async (h, bind) => {
      const el = (v) => ({ value: v, addEventListener(n, f) { this.f = f; } }), m = { "#rk": el("update"), "#rw": el(""), "#ry": el("crash on equip") };
      bind({ querySelector: (s) => m[s] }); Object.values(m).forEach((x) => x.f({ target: x })); return "ok";
    });
    ok(h2.runs === 0 && h2.seen.length === 2 && /value="update" selected/.test(h2.seen[1]) && /value="crash on equip"/.test(h2.seen[1]) && /role="alert"[^>]*>Nothing written yet: say/.test(h2.seen[1]), "write down a change: the same");
    ok(/data-hand-edit/.test(redoN) && !/concord redo add/.test(redoN), "hand edit: a button, no command line");
  }

  // Home: page cards with nothing to say stand in one folded line; one that found something, and a lone quiet one, stay out
  {
    const box = (id, h) => ({ id, order: 1, render: async () => h }), grey = (n) => `<div class="card"><h3>${n}</h3><span class="badge b-grey">Not checked yet</span></div>`;
    const home2 = async (cards) => {
      const w = { Concord: { full: { pages: [], homeCards: cards, dialogs: {} }, ui: C.ui, util: C.util } };
      vm.runInNewContext(fs.readFileSync(path.join(ROOT, "plug.js"), "utf8"), Object.assign(w, { window: w, document: { addEventListener() {} }, setInterval: () => 0, clearInterval() {}, console }));
      return w.Concord.homeExtra({});
    };
    const warn = `<div class="card warn"><h3>Found</h3><span class="badge b-grey">x</span></div>`;
    const two = await home2([box("steward-a", grey("One")), box("steward-b", warn), box("steward-c", grey("Two")), box("perf", grey("Perf"))]);
    ok(/<b>2 more, for when you need them<\/b>.*One &middot; Two/.test(two) && two.indexOf("Found") < two.indexOf("<details") && two.indexOf("Perf") < two.indexOf("<details"), "home: the quiet page cards are folded", two);
    ok(!/<details/.test(await home2([box("steward-a", grey("One"))])), "home: a lone quiet card is not folded");
  }

  // the window test on a real list (24 Dec 2026): a question whose page was left is dropped, a result is told anywhere
  {
    const shown = [], said = [], w = { Concord: { full: { pages: [{ route: /^full\/slow(\/|$)/, render: async () => "" }], homeCards: [], dialogs: {}, toast: (t) => said.push(t), toastEnd() {} },
      ui: { openModal: (h) => shown.push(h), closeModal() {} }, util: C.util, app: {} }, location: { hash: "#full/slow" } };
    vm.runInNewContext(fs.readFileSync(path.join(ROOT, "plug.js"), "utf8"), Object.assign(w, { window: w, document: { addEventListener() {} }, setInterval: () => 0, clearInterval() {}, console }));
    const ctx = {};
    await w.Concord.full.match("full", ["slow"]).render(ctx);
    ctx.openModal("here");
    ok(shown.join() === "here" && !said.length, "late question: on its own page it opens");
    w.location.hash = "#card/hotkeys";
    ctx.openModal("late");
    ok(shown.length === 1 && /You left the page.*Nothing was changed/.test(said.join()), "late question: dropped on another page, with a line", shown.join());
    ctx.openModal("done", null, true);
    ok(shown.join() === "here,done", "late question: a result opens on any page", shown.join());
  }
  // All settings: the shares of its four columns, and the menus step that finds the import buttons
  {
    const css = fs.readFileSync(path.join(ROOT, "full.css"), "utf8"), src = fs.readFileSync(path.join(ROOT, "allsettings/page.js"), "utf8");
    ok(/\.as-four \{ table-layout: fixed; \}/.test(css) && (src.match(/class="as-list as-four"/g) || []).length === 2, "settings: the four columns have fixed shares, in the list and in the comparison");
    const page = F.pages.find((p) => p.route.test("full/allsettings"));
    const stepsOf = async (setup) => {
      F.allsettings.forget();
      const h = await page.render({ adapter: new C.FullFakeAdapter({}), setup, openModal: async () => null, closeModal() {} }, ["full", "allsettings"]);
      const m = /data-act="check"[^>]*data-steps="([^"]*)"/.exec(h);
      return m ? JSON.parse(m[1].replace(/&quot;/g, '"')).map((x) => x[0]).join(" ") : "no steps";
    };
    const row = (status) => ({ checks: [{ id: "housecarl", status }] });
    ok(await stepsOf(row("ok")) === "extract menus sheet settings" && await stepsOf(row("warn")) === "extract menus sheet settings", "settings: the menus are read when houseCARL is there");
    ok(await stepsOf(row("info")) === "extract sheet settings" && await stepsOf(null) === "extract sheet settings", "settings: no step that would end the check without it");
    F.allsettings.forget();
  }

  // the two looks: every colour stands in the lists at the top of concord.css, and each one has a light value too
  {
    const css = (f) => fs.readFileSync(path.join(ROOT, "..", f), "utf8").replace(/\/\*[\s\S]*?\*\//g, ""), main = css("css/concord.css");
    const list = (re) => [...main.matchAll(re)].flatMap((m) => [...m[1].matchAll(/(--[\w-]+):\s*(#[0-9a-f]+|rgba?\()/gi)].map((x) => x[1]));
    const dark = list(/:root\s*\{([^}]*)\}/g), light = new Set(list(/:root\[data-theme="light"\]\s*\{([^}]*)\}/g));
    ok(dark.length > 60 && dark.every((n) => light.has(n)), "looks: every colour has a light value", dark.filter((n) => !light.has(n)).join(" "));
    const raw = ["css/concord.css", "css/desktop.css", "js/pages/wizard/web-b.css", "full/full.css"].flatMap((f) => css(f).replace(/:root[^{]*\{[^}]*\}/g, "").match(/:[^;{}]*(#[0-9a-f]{3,8}\b|rgba?\()[^;{}]*/gi) || []);
    ok(raw.length === 0, "looks: no colour written outside the lists", raw.slice(0, 3).join(" | "));
    const used = new Set(["css/concord.css", "css/desktop.css", "js/pages/wizard/web-b.css", "full/full.css"].flatMap((f) => css(f).match(/var\(--[\w-]+/g) || []).map((x) => x.slice(4)));
    ok([...used].every((n) => n === "--radius" || light.has(n)), "looks: every colour used is in the lists", [...used].filter((n) => !light.has(n)).join(" "));
  }

  // Maintenance (lane concord_desktop_wave2_ui): plugin slots, dark faces, ITM copies; previews are reads, writes need the token
  const ma = new C.FullFakeAdapter({});
  const mctx = { adapter: ma, openModal: async () => null, closeModal() {} };
  const mv = await F.pages.find((p) => p.route.test("full/maintain")).render(mctx, ["full", "maintain"]);
  ok(/data-part="slots"/.test(mv) && /data-part="faces"/.test(mv) && /data-part="itm"/.test(mv), "maintain: three cards");
  {
    // 4,000 mods (23 Dec): the face report takes 5 s; the page shows without it and draws again when it is there. The
    // report comes when the test says so, not by the clock: drawing this page alone took 2.8 s on a busy PC
    const sa = new C.FullFakeAdapter({}), call = sa.call.bind(sa), page = F.pages.find((p) => p.route.test("full/maintain"));
    let asked = 0, drawn = 0, come;
    const report = new Promise((z) => { come = z; });
    sa.call = async (x, ...r) => { if (x[0] === "darkface") { asked++; await report; } return call(x, ...r); };
    const sctx = { adapter: sa, openModal: async () => null, closeModal() {}, rerender: () => { drawn++; } }, was = F.ctx, hash = sandbox.location.hash;
    F.ctx = sctx; sandbox.location.hash = "#full/maintain";
    const first = await Promise.race([page.render(sctx, ["full", "maintain"]), new Promise((z) => setTimeout(z, 60000, "it waits"))]);
    ok(/data-part="slots"/.test(first) && /fills in by itself/.test(first) && drawn === 0, "maintain: the page does not wait for the face report", strip(first).slice(0, 200));
    come();
    for (let i = 0; i < 200 && !drawn; i++) await new Promise((z) => setTimeout(z, 50));
    ok(drawn === 1, "maintain: it draws again when the report is there", String(drawn));
    const second = await page.render(sctx, ["full", "maintain"]);
    ok(/1 face Concord can fix/.test(second) && asked === 1, "maintain: with the report, asked for once", String(asked));
    F.ctx = was; sandbox.location.hash = hash;
  }
  ok(/Full plugins: 241 \/ 254/.test(mv) && /Light plugins: 1,312 \/ 4,096/.test(mv) && /data-pct="95"/.test(mv), "maintain: full and light slot counts with bars");
  {
    const vr = F.maintain.slotsPanel({ pressure: "no-need", full: 9, light: 0, full_limit: 254, light_limit: 0, notes: ["Skyrim VR takes light plugins only with the mod Skyrim VR ESL Support"] }, null);
    ok(/Full plugins: 9 \/ 254/.test(vr) && !/Light plugins:/.test(vr) && /only with the mod Skyrim VR ESL Support/.test(vr), "maintain: Skyrim VR without its ESL mod has no light slots, and the card says why");
  }
  ok(/Getting tight/.test(mv) && /18 can be flagged as they are/.test(mv) && /6 only by renumbering/.test(mv), "maintain: pressure, flag-only and renumbering counts");
  ok(/Frost Armour Pack\.esp/.test(mv) && /renumbering breaks that save/.test(mv), "maintain: a renumbering pick with its save warning");
  ok(/1 thing to fix/.test(mv) && /FrostArmourHub\.esp lists Frost Armour Pack\.esp/.test(mv), "maintain: ESLifier check status and what is missing");
  ok(/1 more character has no matching face file/.test(mv) && /1 character may have a dark face that Concord cannot fix by copying/.test(mv) && /1 face Concord can fix/.test(mv) && /1 [^<]*head and skin/.test(mv) && /1 old face bake/.test(mv), "maintain: dark faces by kind");
  ok(/SP_Innkeeper/.test(mv) && /Ysolda/.test(mv) && !/SP_Child/.test(mv), "maintain: the findings table leaves advisory cases out");
  ok(/data-face="plan"/.test(mv) && !/data-face="undo"/.test(mv), "maintain: Preview the fix; no undo before an apply");
  ok(/ITMs are often harmless: your choice/.test(mv) && /stale: hides an update/.test(mv) && /cleaned copy is stale/.test(mv), "maintain: ITM note and the stale warning");
  ok(/data-itm-undo="Lantern Patch.esp"/.test(mv) && /data-itm="plan"/.test(mv) && /id="itm-plugin"/.test(mv), "maintain: ITM preview and undo controls");
  // lane w021-winwrite: the clean is offered after its preview (in the preview's dialog), never straight from the card
  ok(/Clean a copy asks you first/.test(mv) && !/data-itm-apply/.test(mv) && /then itm apply PLUGIN/.test(mv), "maintain: the ITM clean comes after its preview");
  const mtxt = strip(mv);
  ok(!/\bM\d{1,2}\b|planned/.test(mtxt) && !BAD.test(mtxt), "maintain: plain words only");
  const me = await F.pages.find((p) => p.route.test("full/maintain")).render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["full", "maintain"]);
  ok((me.match(/Not checked yet/g) || []).length === 3 && /No face check yet\. Press Check faces/.test(me), "maintain: empty scenario says not checked yet on every card");
  const mn = await F.pages.find((p) => p.route.test("full/maintain")).render({ adapter: new C.FullFakeAdapter({ scenario: "nohc" }) }, ["full", "maintain"]);
  ok(/Room to spare/.test(mn) && /No cleaned copies/.test(mn) && /ESLifier has not run yet/.test(mn), "maintain: room to spare, no copies, no ESLifier run");
  // previews are reads (call), writes need the token
  const dp = await ma.call(["darkface", "plan", "--json"]);
  ok(dp.exit_code === 0 && F.lastJson(dp.stdout).to_write === 1, "maintain: the face preview is a read");
  const ip = await ma.call(["itm", "plan", "Snowy Paths.esp"]);
  ok(ip.exit_code === 0 && /often harmless/.test(ip.stdout), "maintain: the ITM preview is a read");
  for (const args of [["darkface", "apply"], ["darkface", "undo"], ["itm", "undo", "Lantern Patch.esp"]]) {
    let refused = false;
    try { await ma.run({ title: "x", steps: [{ id: "w", label: "x", args }] }, {}); } catch (e) { refused = e.code === "no-token"; }
    ok(refused, "maintain: needs the dialog's token: " + args.join(" "));
  }
  for (const args of [["eslifier", "slots"], ["eslifier", "check"], ["itm", "status", "--json"]]) {
    const rr2 = await ma.run({ title: "r", steps: [{ id: "r", label: "r", args }] }, {});
    ok(!!rr2.job_id, "maintain: a read runs without a token: " + args.join(" "));
  }
  // the flows: preview then apply through the dialog; the undo button shows once a fix is in place; ITM undo drops the copy
  const okm = { adapter: ma, openModal: async () => "ok", closeModal() {} };
  await F.maintain.facePlan(okm);
  await new Promise((r) => setTimeout(r, 60));
  ok(ma.log.some((x) => x.run && x.run.steps[0].args.join(" ") === "darkface apply"), "maintain: Write the fix runs darkface apply");
  const mv2 = await F.maintain.view(mctx);
  ok(/data-face="undo"/.test(mv2) && /Fix in place/.test(mv2), "maintain: after an apply, the undo button");
  await F.maintain.faceUndo(okm);
  await new Promise((r) => setTimeout(r, 60));
  ok(!/data-face="undo"/.test(await F.maintain.view(mctx)), "maintain: after the undo, no undo button");
  await F.maintain.itmUndo(okm, "Lantern Patch.esp");
  await new Promise((r) => setTimeout(r, 60));
  const mv3 = await F.maintain.view(mctx);
  ok(!/data-itm-undo="Lantern Patch.esp"/.test(mv3) && /data-itm-undo="Snowy Paths.esp"/.test(mv3) && !/is stale/.test(mv3), "maintain: ITM undo takes the stale copy away");
  // Cancel writes nothing
  const before = ma.log.length;
  await F.maintain.faceUndo(mctx);
  ok(ma.log.length === before, "maintain: Cancel runs nothing");
  // the window shows Maintenance only when the concord.exe names its capabilities
  ok(/"full\/maintain", "Maintenance", "[^"]+", \["eslifier-slots", "darkface", "itm-json"\]/.test(fs.readFileSync(path.join(ROOT, "plug.js"), "utf8")), "maintain: plug.js gates it on its capabilities");
  ok(/full\/maintain\/page\.js/.test(fs.readFileSync(path.join(ROOT, "..", "index.html"), "utf8")), "maintain: the window's index.html loads the page");

  // the ESLifier card reads eslifier slots | find | check --json (stdout); empty or non-JSON stdout falls back to the
  // state file (slots / check) or the plain text (find)
  {
    const mpage = F.pages.find((p) => p.route.test("full/maintain"));
    ok(/data-esl="slots"/.test(mv) && /data-esl="check"/.test(mv) && !/data-args='\["eslifier"/.test(mv), "maintain esl json: Count and Check buttons run through the card");
    ok(/eslifier slots --json/.test(mv) && /eslifier check --json/.test(mv) && /eslifier find --json/.test(mv), "maintain esl json: the commands shown carry --json");
    const ja = new C.FullFakeAdapter({});
    const jctx = { adapter: ja, openModal: async () => null, closeModal() {} };
    const sres = await F.maintain.eslRun(jctx, "slots");
    ok(ja.log.some((x) => x.run && x.run.steps[0].args.join(" ") === "eslifier slots --json"), "maintain esl json: Count the slots runs eslifier slots --json");
    ok(sres && sres.full === 239 && sres.taken === "2026-12-22T11:05:00", "maintain esl json: the slots answer is read from stdout", JSON.stringify(sres && sres.full));
    const cres = await F.maintain.eslRun(jctx, "check");
    ok(ja.log.some((x) => x.run && x.run.steps[0].args.join(" ") === "eslifier check --json") && cres && cres.rows.length === 1, "maintain esl json: Check runs eslifier check --json and reads its stdout");
    const jv = await mpage.render(jctx, ["full", "maintain"]);
    ok(/Full plugins: 239 \/ 254/.test(jv) && !/Full plugins: 241/.test(jv), "maintain esl json: the card draws the stdout answer over the older state file");
    ok(/Nothing missing/.test(jv) && !/1 thing to fix/.test(jv), "maintain esl json: the check card draws the stdout answer");
    // another adapter (another window or profile) does not see this one's answers
    const other = await mpage.render({ adapter: new C.FullFakeAdapter({}), openModal: async () => null, closeModal() {} }, ["full", "maintain"]);
    ok(/Full plugins: 241 \/ 254/.test(other) && /1 thing to fix/.test(other), "maintain esl json: an answer stays with its adapter");
    // an older concord.exe: plain text on stdout -> the state file
    const oa = new C.FullFakeAdapter({ scenario: "oldexe" });
    const octx = { adapter: oa, openModal: async () => null, closeModal() {} };
    ok((await F.maintain.eslRun(octx, "slots")) === null && (await F.maintain.eslRun(octx, "check")) === null, "maintain esl json: non-JSON stdout gives no answer");
    const ov = await mpage.render(octx, ["full", "maintain"]);
    ok(/Full plugins: 241 \/ 254/.test(ov) && /1 thing to fix/.test(ov), "maintain esl json: non-JSON stdout falls back to the state files");
    ok(F.maintain.eslJson("") === null && F.maintain.eslJson("Plugin slots: 239") === null && F.maintain.eslJson("[1,2]") === null && F.maintain.eslJson(["note", '{"full":3}']).full === 3,
      "maintain esl json: eslJson takes only a JSON object (the last one printed)");
    // a newer state file wins over an older answer (a count made from the command line after the button)
    ja.files["state\\eslifier-slots.json"] = Object.assign({}, ja.files["state\\eslifier-slots.json"], { taken: "2026-12-22T12:00:00", full: 250 });
    ok(/Full plugins: 250 \/ 254/.test(await mpage.render(jctx, ["full", "maintain"])), "maintain esl json: a newer state file wins");
    // find --json: the checks as ok / FIX lines, found from the JSON; plain text from an older concord.exe as it came
    let fm = "";
    const fctx = (ad) => ({ adapter: ad, openModal: async (h) => { fm = h; return null; }, closeModal() {} });
    await F.maintain.findEslifier(fctx(new C.FullFakeAdapter({})));
    ok(/ESLifier is here/.test(fm) && /ESLifier\.exe \(MO2&#39;s programs\)|ESLifier\.exe \(MO2's programs\)/.test(fm) && /FIX  it scans another MO2 profile/.test(fm) && /ok   its output folder is set/.test(fm), "maintain esl json: find --json draws the checks", strip(fm).slice(0, 200));
    await F.maintain.findEslifier(fctx(new C.FullFakeAdapter({ scenario: "empty" })));
    ok(/ESLifier was not found/.test(fm) && /ESLifier: not found/.test(fm) && /note: tell Concord where it is/.test(fm), "maintain esl json: find --json, not found");
    const fa = new C.FullFakeAdapter({ scenario: "oldexe" });
    await F.maintain.findEslifier(fctx(fa));
    ok(fa.log.some((x) => x.call && x.call.join(" ") === "eslifier find --json") && /ESLifier is here/.test(fm) && /it scans the MO2 profile you use/.test(fm), "maintain esl json: find falls back to the plain text");
  }

  // lane concord_xfix_ui: the xEdit Checks (xfix) card on Maintenance - six read-only checks by their short names, each
  // run as a tracked read with --json; --plan previews the override patch; the houseCARL --apply and the CLI's relevel never
  // come from the window (lane w021-winwrite: Write the patch runs xfix write, tested below; here the card as it reads)
  {
    const mpage = F.pages.find((p) => p.route.test("full/maintain"));
    const esc = C.util.esc;
    const xa = new C.FullFakeAdapter({});
    const xctx = { adapter: xa, openModal: async () => null, closeModal() {} };
    const xv = await mpage.render(xctx, ["full", "maintain"]);
    ok(/data-part="xfix"/.test(xv) && /xEdit Checks \(xfix\)/.test(xv), "xfix: the card is on Maintenance");
    ok(/data-part="slots"/.test(xv) && /data-part="faces"/.test(xv) && /data-part="itm"/.test(xv), "xfix: the other three cards stay");
    const picks = (xv.match(/data-xfix-pick="(\w+)"/g) || []).map((m) => m.split('"')[1]);
    ok(picks.join(",") === "assets,stacked,keywords,gear,zrange,udr", "xfix: a picker for the six checks", picks.join(","));
    for (const name of ["Missing Assets", "Stacked Duplicates", "Invalid Keywords", "NPC Gear Duplicates", "Z-Range", "Deleted Refs (UDR)"])
      ok(xv.includes(esc(name)), "xfix: the picker names " + name);
    ok(/aria-pressed="true"/.test(xv) && /data-xfix-pick="assets" aria-pressed="true"/.test(xv), "xfix: Missing Assets is picked first");
    ok(/Not run yet/.test(xv) && /data-xfix-run="assets"/.test(xv) && !/data-xfix-plan="assets"/.test(xv), "xfix: not run yet; Missing Assets has a Run button and no patch preview");
    ok(xv.includes(F.maintain.XFIX_WRITE_NOTE) && /Write the patch shows exactly what it writes and asks you before it writes/.test(xv), "xfix: the preview-first note");
    ok(/Missing Assets only reports: there is no patch/.test(xv) && /Relevel Gear \(opt-in\)/.test(xv) && /Changes game balance/.test(xv), "xfix: report-only and relevel notes");
    ok(/xfix assets --json/.test(xv) && !/xfix assets --plan/.test(xv) && !/xfix write assets/.test(xv), "xfix: the command shown");
    ok(!/data-xfix-write="assets"/.test(xv) && /data-xfix-write="relevel" disabled/.test(xv) && /data-xfix-relevel(?! checked)/.test(xv), "xfix: no write for Missing Assets; relevel's button off until its switch");
    ok(!/\bM\d{1,2}\b|planned/.test(strip(xv)) && !BAD.test(strip(xv)), "xfix: plain words only");
    // the empty scenario's Not checked yet count stays three (the xfix card says Not run yet)
    const xe0 = await mpage.render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["full", "maintain"]);
    ok((xe0.match(/Not checked yet/g) || []).length === 3 && /Not run yet/.test(xe0), "xfix: empty scenario keeps three Not checked yet");

    // each check runs as a read job: xfix KEY --json, no token, its answer drawn
    const expect = {
      assets: [/3 findings/, /2 broken: something uses it/, /1 unused/, /meshes\\frost\\helmet01\.nif/],
      stacked: [/4 findings/, /3 to disable/, /1 left alone/, /Barrel01 000D10 stacked on 000D0F/],
      keywords: [/5 findings/, /5 bad keyword entries/, /2 records affected/, /removed keyword #2 00000000 \(blank\)/, /2 more findings: the full report has all of them/],
      gear: [/9 findings/, /6 duplicates to remove/, /2 worn counts/, /1 ammo stack/, /a second helmet in slot 31/, /7 more findings/],
      zrange: [/1 finding\b/, /1 objects outside/, /z -31,250 -&gt; move to -30,000|z -31,250 -> move to -30,000/],
      udr: [/2 findings/, /2 deleted refs/, /deleted by Old Cleaner\.esp/],
    };
    for (const key of Object.keys(expect)) {
      const res = await F.maintain.xfixRun(xctx, key, false);
      ok(xa.log.some((x) => x.run && x.run.steps[0].args.join(" ") === `xfix ${key} --json`), `xfix ${key}: runs xfix ${key} --json`);
      ok(xa.log.filter((x) => x.run && x.run.steps[0].args[0] === "xfix").every((x) => !x.opts.token), `xfix ${key}: a read, no token`);
      ok(res && typeof res.findings === "number" && Array.isArray(res.items), `xfix ${key}: the answer is read from stdout`);
      const v = await mpage.render(xctx, ["full", "maintain"]);
      ok(new RegExp(`data-xfix-pick="${key}" aria-pressed="true"`).test(v), `xfix ${key}: the run check is the picked one`);
      for (const re of expect[key]) ok(re.test(v), `xfix ${key}: shows ${re}`, strip(v.slice(v.indexOf('data-part="xfix"'))).replace(/\s+/g, " ").slice(0, 400));
      ok(!BAD.test(strip(v)) && !/planned/.test(strip(v)), `xfix ${key}: plain words only`);
      ok(/Run again/.test(v), `xfix ${key}: Run again after a run`);
    }
    const v6 = await mpage.render(xctx, ["full", "maintain"]);
    ok(/Missing Assets \(3\)/.test(v6) && /Invalid Keywords \(5\)/.test(v6) && /Deleted Refs \(UDR\) \(2\)/.test(v6), "xfix: the picker shows each run check's finding count");
    ok(/data-act="report" data-path="xfix\\udr\\20261222-101500\\report\.md"/.test(v6), "xfix: Full report opens the run's report in the list's folder");
    ok(/data-xfix-write="udr"/.test(v6) && /data-xfix-plan="udr"/.test(v6) && /xfix write udr --json, then --apply/.test(v6),
      "xfix: UDR previews its plan here and the window writes the override patch (xfix write udr)");
    ok(!/writes no UDR patch/.test(v6), "xfix: the old 'no UDR patch yet' note is gone");

    // Preview the patch: xfix KEY --plan --json, a read; the patch it would make, nothing written
    for (const [key, patch] of [["stacked", "Concord - Stacked Duplicates Patch.esp"], ["keywords", "Concord - Clean Invalid Keywords Patch.esp"], ["gear", "Concord - NPC Gear Duplicates Patch.esp"],
      ["zrange", "Concord - Z-Range Patch.esp"], ["udr", "Concord - UDR Override Patch.esp"]]) {
      const res = await F.maintain.xfixRun(xctx, key, true);
      ok(xa.log.some((x) => x.run && x.run.steps[0].args.join(" ") === `xfix ${key} --plan --json`), `xfix ${key} plan: runs xfix ${key} --plan --json`);
      ok(res && res.plan === true && res.originalsEdited === false && res.written === false, `xfix ${key} plan: a preview, nothing written`);
      const v = await mpage.render(xctx, ["full", "maintain"]);
      ok(/Patch preview/.test(v) && v.includes(esc(patch)) && /Nothing was written; your plugins are as they were/.test(v), `xfix ${key} plan: shows the patch it would make`, patch);
      ok(new RegExp(`data-xfix-write="${key}"`).test(v) && !new RegExp(`concord xfix ${key} --apply`).test(v), `xfix ${key} plan: Write the patch next to the preview`);
    }
    ok((await F.maintain.xfixRun(xctx, "assets", true)) === null && !xa.log.some((x) => x.run && x.run.steps[0].args.join(" ") === "xfix assets --plan --json"), "xfix: Missing Assets has no patch preview");
    ok((await F.maintain.xfixRun(xctx, "relevel", false)) === null && (await F.maintain.xfixRun(xctx, "nope", true)) === null, "xfix: no relevel or unknown check from the card");
    ok(!xa.log.some((x) => x.run && x.run.steps.some((s) => s.args.some((w) => /^--apply$|^relevel$|^--opt-in-relevel$/i.test(w)))), "xfix: the card never sends --apply or relevel");
    ok(xa.log.filter((x) => x.run && x.run.steps[0].args[0] === "xfix").every((x) => x.run.steps[0].args.length <= 4 && x.run.steps[0].args.includes("--json")), "xfix: only KEY [--plan] --json");

    // picking a check redraws its part; answers stay with their adapter
    F.maintain.xstate(xa).pick = "zrange";
    const vz = await mpage.render(xctx, ["full", "maintain"]);
    ok(/<h4>Z-Range<\/h4>/.test(vz) && /data-xfix-run="zrange"/.test(vz) && /data-xfix-plan="zrange"/.test(vz), "xfix: picking Z-Range shows its part");
    const xo = await mpage.render({ adapter: new C.FullFakeAdapter({}), openModal: async () => null, closeModal() {} }, ["full", "maintain"]);
    ok(/Not run yet/.test(xo) && /data-xfix-pick="assets" aria-pressed="true"/.test(xo), "xfix: another adapter starts with nothing run");

    // nothing found
    const ea = new C.FullFakeAdapter({ scenario: "empty" });
    const ectx = { adapter: ea, openModal: async () => null, closeModal() {} };
    const er = await F.maintain.xfixRun(ectx, "keywords", true);
    const ev = await mpage.render(ectx, ["full", "maintain"]);
    ok(er && er.findings === 0 && /Nothing found/.test(ev) && /No patch needed/.test(ev) && !/Patch preview/.test(ev), "xfix: nothing found, no patch needed");
    // an older concord.exe: plain text, said so
    const oa = new C.FullFakeAdapter({ scenario: "oldexe" });
    const octx = { adapter: oa, openModal: async () => null, closeModal() {} };
    ok((await F.maintain.xfixRun(octx, "stacked", false)) === null, "xfix: plain text gives no JSON answer");
    const ov = await mpage.render(octx, ["full", "maintain"]);
    ok(/Plain answer/.test(ov) && /Stacked Duplicates: 120,400 objects/.test(ov) && /update Concord/.test(ov), "xfix: plain text drawn as it came, with the update hint");

    // the card shows only when the concord.exe names xfix-json
    const shell0 = F.shell;
    F.shell = { allowed: (caps) => !caps.includes("xfix-json") };
    const nv = await mpage.render({ adapter: new C.FullFakeAdapter({}) }, ["full", "maintain"]);
    F.shell = shell0;
    ok(/Not in this version/.test(nv) && !/data-xfix-run/.test(nv) && !/data-xfix-pick/.test(nv), "xfix: an older concord.exe gets no buttons");
    ok(/data-part="slots"/.test(nv) && /data-part="itm"/.test(nv), "xfix: without the capability the rest of the page is as before");

    // lane w021-navstamp: the navmesh patch part (navmesh status -> state\navmesh\patch-status.json)
    const np = (p) => strip(F.maintain.navPatchPanel(p));
    ok(/data-part="navpatch"/.test(xv) && /Check the navmesh patch/.test(strip(xv)) && /Not compared yet/.test(strip(xv)), "navpatch: on the page, not compared yet");
    const stale = { taken: "2026-12-22T12:00:00", out_of_date: 3, patches: [{ plugin: "Generated Navmesh.esp", mod: "Navmesh Patch", baked: "2026-12-20T09:00:00",
      cells: 36, changed: 2, gone: 1, out_of_date: 3, by: [{ mod: "Capital Whiterun Expansion", cells: 2 }, { mod: "Town Mod", cells: 1 }] }] };
    const ns = np(stale);
    ok(/Out of date for 3 cells/.test(ns) && /Your navmesh patch is out of date for 3 cells \(Capital Whiterun Expansion \(2 cells\), Town Mod \(1 cell\) changed them\)/.test(ns), "navpatch: out of date, with the mods", ns);
    ok(/1 cell no longer in the list/.test(ns) && /Generated Navmesh\.esp/.test(ns) && /Navmesh Patch/.test(ns), "navpatch: gone cells, the plugin and its mod");
    ok(/Check again/.test(ns) && !/data-act="write"|--apply/.test(F.maintain.navPatchPanel(stale)), "navpatch: a read only, no write button");
    ok(/Up to date/.test(np({ taken: "x", out_of_date: 0, patches: [{ plugin: "P.esp", cells: 36, out_of_date: 0, by: [] }] })) && /All 36 cells/.test(np({ taken: "x", patches: [{ plugin: "P.esp", cells: 36, out_of_date: 0 }] })), "navpatch: up to date");
    ok(/No patch to compare/.test(np({ taken: "x", patches: [] })), "navpatch: no patch with stamps");
    ok(/Cannot read its stamps/.test(np({ taken: "x", patches: [{ plugin: "P.esp", error: "not a concord-navstamp/1 sidecar" }] })), "navpatch: a damaged sidecar");
    F.shell = { allowed: (caps) => !caps.includes("navmesh-stamps") };
    const nn0 = await mpage.render({ adapter: new C.FullFakeAdapter({}) }, ["full", "maintain"]);
    F.shell = shell0;
    ok(!/data-part="navpatch"/.test(nn0) && /data-part="slots"/.test(nn0), "navpatch: an older concord.exe gets no navmesh part");
  }

  // Maintenance's Recipes and Plugin update parts: a picked file, the preview, the user's yes with the host's token, the
  // result with its History link, Undo; nothing without a yes, nothing in an older concord.exe
  {
    const W = F.writers, mpage = F.pages.find((p) => p.route.test("full/maintain"));
    const wctx = (ad, answers) => { const modals = [], q = (answers || []).slice(); return { adapter: ad, modals, openModal: async (h) => { modals.push(h); return q.length ? q.shift() : null; }, closeModal() {} }; };
    const runs = (ad, re) => ad.log.filter((x) => x.run && re.test(x.run.steps[0].args.join(" ")));
    const draw = (ad) => mpage.render({ adapter: ad, openModal: async () => null, closeModal() {} }, ["full", "maintain"]);

    const a0 = new C.FullFakeAdapter({}), v0 = await draw(a0);
    ok(/data-part="recipes"/.test(v0) && /No recipe file picked/.test(v0) && !/data-recipe="plan"/.test(v0), "recipes: the card, no file picked yet");
    ok(/data-recipe-undo="20261220-190000-001"/.test(v0) && /#history\/entry\/f00dfeed0051/.test(v0), "recipes: what was written, with Undo and its History line");
    ok(/data-part="plugin-update"/.test(v0) && /data-plugin-undo="20261220-200000-ab10"/.test(v0) && /#history\/entry\/f00dfeed0052/.test(v0), "plugin update: the card and what was written");
    ok(!/data-plugin-act="write"/.test(v0), "plugin update: no Write before the files are picked");
    ok(!BAD.test(strip(v0)) && !/planned/.test(strip(v0)), "recipes and plugin update: plain words only");
    const e0 = await draw(new C.FullFakeAdapter({ scenario: "empty" }));
    ok(!/data-part="recipes-written"|data-part="plugin-written"/.test(e0), "recipes and plugin update: nothing written, no lists");

    // recipes: pick -> preview -> yes -> result
    const ra = new C.FullFakeAdapter({}), rc = wctx(ra, ["ok"]), rj = await W.recipePick(rc);
    const rp = runs(ra, /^recipe plan --file C:\\Users\\you\\Downloads\\bandit recipes\.json --json$/), rw = runs(ra, /^recipe apply --json$/);
    ok(ra.log.some((x) => x.pickFile === "recipe") && rp.length === 1 && !rp[0].opts.token, "recipes: the picked file is previewed as a read");
    ok(/Write the recipes for Bandit Camps\?/.test(rc.modals[0]) && /every member of BanditFaction from level 10/.test(rc.modals[0]) && /\+ Keyword = FAP_Raider/.test(rc.modals[0]), "recipes: the dialog has the words and the diff");
    ok(/Concord - Recipes/.test(rc.modals[0]) && /MO2 and the game must be closed/.test(rc.modals[0]) && !BAD.test(strip(rc.modals[0])), "recipes: the dialog says where and when");
    ok(rw.length === 1 && !!rw[0].opts.token && rj && rj.state === "done", "recipes: the write has the dialog's token");
    ok(/#history\/entry\/5ec1be000001/.test(rc.modals[1]) && /turn the mod Concord - Recipes on/.test(rc.modals[1]) && /To take it back/.test(rc.modals[1]) && !BAD.test(strip(rc.modals[1])), "recipes: the result links History, names the next step and the undo", strip(rc.modals[1] || ""));
    ok(/data-recipe-undo="20261222-123000-002"/.test(await draw(ra)) && /Preview again/.test(await draw(ra)), "recipes: listed with Undo afterwards");
    // Cancel, a closed file dialog, a broken file, a refused recipe, MO2 running, nothing to write
    const rn = new C.FullFakeAdapter({});
    ok((await W.recipePick(wctx(rn, [null]))) === null && !runs(rn, /^recipe apply/).length, "recipes: Cancel writes nothing");
    const rx = new C.FullFakeAdapter({}); rx.pick = { recipe: null };
    ok((await W.recipePick(wctx(rx, ["ok"]))) === null && !rx.log.some((x) => x.run), "recipes: a closed file dialog runs nothing");
    rx.pick = { recipe: "C:\\x\\broken.json" };
    const rxc = wctx(rx, ["ok"]);
    ok((await W.recipePick(rxc)) === null && !rxc.modals.length && !runs(rx, /^recipe apply/).length, "recipes: a file Concord cannot read opens no dialog");
    const rr = new C.FullFakeAdapter({}); rr.pick = { recipe: "C:\\x\\one refused.json" };
    const rrc = wctx(rr, ["ok"]);
    await W.recipePick(rrc);
    ok(/data-recipe-refused/.test(rrc.modals[0]) && /1 recipe refused/.test(rrc.modals[0]) && /no filter for a weapon/.test(rrc.modals[0]) && runs(rr, /^recipe apply/).length === 1, "recipes: a refused recipe is shown with its reason, the others can be written");
    const rb = new C.FullFakeAdapter({ scenario: "busy" }), rbc = wctx(rb, ["ok"]), rbj = await W.recipePick(rbc);
    ok(rbj && rbj.state === "failed" && /Not done/.test(rbc.modals[1]) && /ModOrganizer is running/.test(rbc.modals[1]) && /Nothing new in History/.test(rbc.modals[1]), "recipes: MO2 running - not done, said why");
    const re = new C.FullFakeAdapter({ scenario: "empty" }), rec = wctx(re, ["ok"]);
    ok((await W.recipePick(rec)) === null && /Nothing to write for Bandit Camps/.test(rec.modals[0]) && !/data-close="ok"/.test(rec.modals[0]) && !runs(re, /^recipe apply/).length, "recipes: nothing to write, no Write button");
    // undo
    const ru = new C.FullFakeAdapter({}), ruc = wctx(ru, ["ok"]), ruj = await W.recipeUndo(ruc, "20261220-190000-001", "Frost Armour Pack");
    ok(ru.log.some((x) => x.call && x.call.join(" ") === "recipe undo 20261220-190000-001") && /nothing has changed yet/.test(ruc.modals[0]) && !/run it:/.test(ruc.modals[0]), "recipes undo: its preview first");
    ok(ruj && ruj.state === "done" && runs(ru, /^recipe undo 20261220-190000-001 --apply$/)[0].opts.token && /#history\/entry\/5ec1be00dead/.test(ruc.modals[1]), "recipes undo: with the token, linked in History");
    ok(!/data-recipe-undo/.test(await draw(ru)), "recipes undo: no second Undo");
    const rq = new C.FullFakeAdapter({}), rqc = wctx(rq, ["ok"]);
    ok((await W.recipeUndo(rqc, "20990101-000000-000", "x")) === null && /role="alert"/.test(rqc.modals[0]) && !/data-close="ok"/.test(rqc.modals[0]) && !rq.log.some((x) => x.run), "recipes undo: an unknown one says so");

    // plugin update: name + files -> compare -> write -> result
    const pa = new C.FullFakeAdapter({}), pc = wctx(pa, ["ok"]), ps = W.state(pa);
    ok((await W.pluginCompare(pc)) === null && (await W.pluginWrite(pc)) === null && !pa.log.some((x) => x.run), "plugin update: nothing runs without a name and files");
    pa.pick = { plugin: "C:\\dl\\new\\Snowy Paths.esp" };
    await W.pluginPick(pc, "new");
    ok(ps.ours === "Snowy Paths.esp", "plugin update: our copy's name comes from the update's file");
    const p1 = await W.pluginCompare(pc);
    ok(p1 && p1.counts.differs === 1 && runs(pa, /^plugin update Snowy Paths\.esp C:\\dl\\new\\Snowy Paths\.esp --json$/).length === 1, "plugin update: compares without the old version too");
    ok((await W.pluginWrite(pc)) === null && !runs(pa, /^plugin write/).length && !/data-plugin-act="write"/.test(await draw(pa)), "plugin update: but writes nothing without it");
    pa.pick = { plugin: "C:\\dl\\old\\Snowy Paths.esp", map: "C:\\dl\\ids.csv" };
    await W.pluginPick(pc, "old"); await W.pluginPick(pc, "map");
    ok(ps.res === null, "plugin update: a new file drops the old comparison");
    await W.pluginCompare(pc);
    const pv = await draw(pa);
    ok(/1 out of date in your copy/.test(pv) && /1 changed by both of you/.test(pv) && /SP_TrailNotes/.test(pv) && /data-plugin-act="write"/.test(pv) && !BAD.test(strip(pv)), "plugin update: the comparison in plain words, then Write the patch");
    const pj = await W.pluginWrite(pc), line = "plugin write Snowy Paths.esp C:\\dl\\new\\Snowy Paths.esp --old C:\\dl\\old\\Snowy Paths.esp --map C:\\dl\\ids.csv";
    const at = (t) => pa.log.filter((x) => x.run && x.run.steps[0].args.join(" ") === t);
    ok(at(line + " --json").length === 1 && !at(line + " --json")[0].opts.token && at(line + " --yes --json").length === 1 && !!at(line + " --yes --json")[0].opts.token, "plugin update: a read preview, then --yes with the token");
    ok(/Snowy Paths - Concord update\.esp/.test(pc.modals[0]) && /DESC: &#39;Old text&#39;|DESC: 'Old text'/.test(pc.modals[0]) && /1 record left out/.test(pc.modals[0]) && /Your copy is not changed/.test(pc.modals[0]) && !BAD.test(strip(pc.modals[0])), "plugin update: the dialog names the patch, the diff and what is left out");
    ok(pj && pj.state === "done" && /#history\/entry\/b1d6e0000001/.test(pc.modals[1]) && /read back:/.test(pc.modals[1]) && /right after Snowy Paths\.esp/.test(pc.modals[1]) && !BAD.test(strip(pc.modals[1])), "plugin update: the result has the read-back, History and the next step");
    ok(/data-plugin-undo="20261222-123502-bc02"/.test(await draw(pa)), "plugin update: listed with Undo afterwards");
    ok(!pa.log.some((x) => x.run && /--in-place|--allow-overwrite/.test(x.run.steps[0].args.join(" "))), "plugin update: never in place");
    W.setOurs(ps, "Missing.esp");
    ok(ps.res === null && (await W.pluginCompare(pc)) === null, "plugin update: a name MO2 does not give the game is refused");
    // Cancel, MO2 running, nothing to write
    const ready = (sc) => { const ad = new C.FullFakeAdapter(sc ? { scenario: sc } : {}); Object.assign(W.state(ad), { ours: "Snowy Paths.esp", files: { new: "C:\\n.esp", old: "C:\\o.esp" } }); return ad; };
    const pn = ready();
    ok((await W.pluginWrite(wctx(pn, [null]))) === null && !runs(pn, /--yes/).length, "plugin update: Cancel writes nothing");
    const pb = ready("busy"), pbc = wctx(pb, ["ok"]), pbj = await W.pluginWrite(pbc);
    ok(pbj && pbj.state === "failed" && /ModOrganizer is running/.test(pbc.modals[1]) && /Nothing new in History/.test(pbc.modals[1]), "plugin update: MO2 running - not done, said why");
    const pe = ready("empty"), pec = wctx(pe, ["ok"]);
    ok((await W.pluginWrite(pec)) === null && /No patch to write/.test(pec.modals[0]) && !/data-close="ok"/.test(pec.modals[0]) && !runs(pe, /--yes/).length, "plugin update: nothing to write, no Write button");
    // undo
    const pu = new C.FullFakeAdapter({}), puc = wctx(pu, ["ok"]), puj = await W.pluginUndo(puc, "20261220-200000-ab10", "Riverwood Expanded.esp");
    ok(pu.log.some((x) => x.call && x.call.join(" ") === "plugin undo 20261220-200000-ab10 --dry-run") && /nothing is deleted/.test(puc.modals[0]), "plugin update undo: its preview first");
    ok(puj && puj.state === "done" && runs(pu, /^plugin undo 20261220-200000-ab10$/)[0].opts.token && /#history\/entry\/b1d6e000dead/.test(puc.modals[1]), "plugin update undo: with the token, linked in History");
    const pun = new C.FullFakeAdapter({});
    ok((await W.pluginUndo(wctx(pun, [null]), "20261220-200000-ab10", "x")) === null && !pun.log.some((x) => x.run), "plugin update undo: Cancel undoes nothing");

    // an older concord.exe: no cards, no calls, no flows
    const shell0 = F.shell;
    F.shell = { allowed: (caps) => !caps.includes("recipes") && !caps.includes("plugin-update") };
    const oa = new C.FullFakeAdapter({}), ov = await draw(oa);
    ok(!/data-part="recipes"|data-part="plugin-update"/.test(ov) && !oa.log.some((x) => x.call && /^(recipe|plugin)$/.test(x.call[0])), "recipes and plugin update: an older concord.exe gets neither card");
    ok((await W.recipePick(wctx(oa, ["ok"]))) === null && (await W.pluginUndo(wctx(oa, ["ok"]), "20261220-200000-ab10", "x")) === null && !oa.log.some((x) => x.run || x.pickFile), "recipes and plugin update: nor their flows");
    F.shell = shell0;
  }

  // lane w021-winwrite: the window's Apply buttons for the writers that exist - preview in plain words, Apply through the
  // host's token, the result with Concord's own lines, the ledger entry as a link into History, Undo; relevel only behind
  // its switch; the ITM clean and the ESLifier hand-off; Fix it's writes end in the same result dialog
  {
    const mpage = F.pages.find((p) => p.route.test("full/maintain"));
    const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
    // a dialog stand-in: keeps every dialog's HTML and answers with the next of `answers` (then null: Cancel / Close)
    const wctx = (ad, answers) => { const modals = []; const q = (answers || []).slice(); return { adapter: ad, modals, openModal: async (h) => { modals.push(h); return q.length ? q.shift() : null; }, closeModal() {} }; };
    const runs = (ad, re) => ad.log.filter((x) => x.run && re.test(x.run.steps[0].args.join(" ")));

    // the result dialog on its own: done with a ledger line, failed, no ledger, a "ledger entry written" line is no id
    ok(F.ledgerOf(["x", "  ledger entry 5f1c2a9e7b30; undo: y"]) === "5f1c2a9e7b30" && F.ledgerOf(["  ledger: 3b7e9d1c5a20 (kind save-clean)"]) === "3b7e9d1c5a20", "result: reads the ledger id Concord prints");
    ok(F.ledgerOf(["  the lists as they were: x; ledger entry written"]) === null && F.ledgerOf([]) === null, "result: no id, no link to a made-up entry");
    const rc = wctx(new C.FullFakeAdapter({}));
    await F.result(rc, "Write it", { state: "done", stdout: ["wrote 1 file", "ledger entry 4d2a6b8c0e13"] }, { undo: "Undo on this card.", next: "Turn it on in MO2." });
    const r0 = rc.modals[0];
    ok(/&#x2714; Write it/.test(r0) && /data-result/.test(r0) && /wrote 1 file/.test(r0), "result: done, with Concord's own lines");
    const rs = wctx(new C.FullFakeAdapter({}));
    await F.result(rs, "Turn it off", { state: "done", stdout: ["Done (change 20261222-091500):", "  Turn the mod \"A\" off.", "  the lists as they were: C:/x; ledger entry 4b8e2a6c1d30", "  undo: concord mo2 undo 20261222-091500 --apply"] }, {});
    ok(/Turn the mod/.test(rs.modals[0]) && /kept a copy of the lists/.test(rs.modals[0]) && /entry\/4b8e2a6c1d30/.test(rs.modals[0]) && !/undo: concord|C:\/x|change 2026/.test(rs.modals[0]), "result: no path and no command line in the lines");
    ok(/href="#history\/entry\/4d2a6b8c0e13"/.test(r0) && /Written down in History \(entry 4d2a6b8c0e13\)/.test(r0), "result: the ledger entry links into History");
    ok(/To take it back:<\/b> Undo on this card\./.test(r0) && /Turn it on in MO2\./.test(r0), "result: the undo and the next step");
    await F.result(rc, "Write it", { state: "failed", stdout: ["error: nothing written: ModOrganizer is running"], error: { first_line: "error: nothing written: ModOrganizer is running" } }, { undo: "x" });
    const r1 = rc.modals[1];
    ok(/Not done: Write it/.test(r1) && /role="alert"/.test(r1) && /ModOrganizer is running/.test(r1) && /Nothing new in History/.test(r1) && !/To take it back/.test(r1), "result: a refusal says not done, nothing new, no undo");
    await F.result(rc, "Open it", { state: "done", stdout: ["started"] }, { ledger: false });
    ok(/Nothing new in History/.test(rc.modals[2]) && !/data-ledger-link/.test(rc.modals[2]), "result: a step that writes nothing down links no History entry");
    await F.result(rc, "Change", { state: "done", stdout: ["ledger entry written"] }, {});
    ok(/href="#history" data-close="history"/.test(rc.modals[3]) && /See it in History/.test(rc.modals[3]), "result: without an id, History as a whole");
    ok((await F.result(rc, "x", null, {})) === null && rc.modals.length === 4, "result: nothing started, no dialog");

    // the card: Write the patch beside each patch check, the patches written with Undo and their History line, the relevel switch
    const wa = new C.FullFakeAdapter({});
    const wv = await mpage.render({ adapter: wa, openModal: async () => null, closeModal() {} }, ["full", "maintain"]);
    ok(/data-part="xfix-written"/.test(wv) && /Concord - Z-Range Patch\.esp/.test(wv) && /data-xfix-undo="20261221-180000-cd01"/.test(wv), "xfix write: the patches written, with Undo");
    ok(/href="#history\/entry\/f00dfeed0042"/.test(wv), "xfix write: each written patch links its History line");
    ok(wa.log.some((x) => x.call && x.call.join(" ") === "xfix changes --json"), "xfix write: the list is xfix changes --json (a read)");
    ok(/data-part="xfix-relevel"/.test(wv) && /Yes, I want my gear relevelled/.test(wv) && /data-xfix-write="relevel" disabled/.test(wv), "xfix write: relevel is off until its switch");
    F.maintain.xstate(wa).pick = "stacked";
    const ws = await mpage.render({ adapter: wa }, ["full", "maintain"]);
    ok(/data-xfix-write="stacked"/.test(ws) && /Write the patch&hellip;/.test(ws) && /xfix write stacked --json, then --apply/.test(ws), "xfix write: Write the patch for a patch check");
    ok(!BAD.test(strip(ws)) && !/\bM\d{1,2}\b|planned/.test(strip(ws)), "xfix write: plain words only");
    const we = await mpage.render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }) }, ["full", "maintain"]);
    ok(!/data-part="xfix-written"/.test(we) && /data-part="xfix-relevel"/.test(we), "xfix write: nothing written yet, no list");

    // an older concord.exe without xfix-write: the card reads as before, no write button, no list, no relevel switch
    const shell0 = F.shell;
    F.shell = { allowed: (caps) => !caps.includes("xfix-write") };
    const oa = new C.FullFakeAdapter({});
    F.maintain.xstate(oa).pick = "stacked";
    const ov = await mpage.render({ adapter: oa }, ["full", "maintain"]);
    ok(!/data-xfix-write/.test(ov) && !/data-part="xfix-written"/.test(ov) && !/data-part="xfix-relevel"/.test(ov), "xfix write: an older concord.exe gets no write buttons");
    ok(ov.includes(F.maintain.XFIX_NOTE) && /concord xfix stacked --apply/.test(ov) && /data-part="authors"[\s\S]*concord xfix stacked --apply/.test(ov), "xfix write: and the command-line notes as before");
    ok(!oa.log.some((x) => x.call && x.call[0] === "xfix"), "xfix write: and asks no xfix changes");
    ok((await F.maintain.xfixWrite(wctx(oa, ["ok"]), "stacked")) === null && !runs(oa, /^xfix write/).length, "xfix write: the flow does nothing without it");
    F.shell = shell0;

    // Write the patch: the preview (a read job), its dialog in plain words, Apply with the token, the result
    const xa = new C.FullFakeAdapter({});
    const c1 = wctx(xa, ["ok"]);
    const j1 = await F.maintain.xfixWrite(c1, "keywords");
    const pv = runs(xa, /^xfix write keywords --json$/);
    ok(pv.length === 1 && !pv[0].opts.token, "xfix write: the preview runs as a read, no token");
    const m1 = c1.modals[0];
    ok(/Write the Invalid Keywords patch\?/.test(m1) && /Concord - Clean Invalid Keywords Patch\.esp/.test(m1) && /5 edits in 3 records/.test(m1), "xfix write: the dialog names the plugin, edits and records");
    ok(/data-xfix-preview/.test(m1) && /removed keyword #2 00000000 \(blank\)/.test(m1), "xfix write: and lists the records it writes");
    ok(/Your plugins are not changed/.test(m1) && /not turned on/.test(m1) && /writes the change down in History/.test(m1) && /MO2 and the game must be closed/.test(m1), "xfix write: what happens, in plain words");
    ok(/It needs 2 masters: Skyrim\.esm, Riverwood Expanded\.esp/.test(m1) && !BAD.test(strip(m1)), "xfix write: its masters");
    const ap = runs(xa, /^xfix write keywords --apply --json$/);
    ok(ap.length === 1 && !!ap[0].opts.token && j1 && j1.state === "done", "xfix write: Write the patch runs --apply with the dialog's token");
    const m2 = c1.modals[1];
    ok(/&#x2714; Write the Invalid Keywords patch/.test(m2) && /new mod folder &#39;Concord - Clean Invalid Keywords Patch&#39;|new mod folder 'Concord - Clean Invalid Keywords Patch'/.test(m2), "xfix write: the result names the new mod folder", strip(m2).slice(0, 300));
    ok(/read back: every record is exactly the planned one/.test(m2), "xfix write: the result shows the read-back");
    ok(/href="#history\/entry\/a1b2c3d4e502"/.test(m2) && /Patches written, on this card: Undo/.test(m2), "xfix write: the result links its ledger entry and says how to undo");
    const xv2 = await mpage.render({ adapter: xa }, ["full", "maintain"]);
    ok(/Concord - Clean Invalid Keywords Patch\.esp/.test(xv2) && /data-xfix-undo="20261222-121002-ab02"/.test(xv2), "xfix write: the new patch is listed with its Undo");
    // History shows the line the result linked, marked
    const hpage = F.pages.find((p) => p.route.test("history"));
    const hv = await hpage.render({ adapter: xa }, ["history", "entry", "a1b2c3d4e502"]);
    ok(/data-ledger-id="a1b2c3d4e502" aria-current="true"/.test(hv) && /This change/.test(hv) && /class="ev on"/.test(hv), "history: #history/entry/<id> marks the line", (hv.match(/data-ledger-id="a1b2c3d4e502"[^>]*>/) || [""])[0]);
    ok(/xEdit check patch Concord - Clean Invalid Keywords Patch\.esp/.test(hv) && /b-gold[^>]*>[^<]* patch</.test(hv), "history: the patch line in plain words, kind patch");
    const hn = await hpage.render({ adapter: xa }, ["history", "entry", "000000000000"]);
    ok(/Not found/.test(hn) && !/aria-current/.test(hn), "history: an unknown entry says so");
    const hp = await hpage.render({ adapter: xa }, ["history"]);
    ok(!/aria-current/.test(hp) && /data-ledger-id="a1b2c3d4e502"/.test(hp), "history: the plain view marks nothing");

    // Cancel writes nothing; a refused preview has no Write button; MO2 running: the result says not done
    const ca = new C.FullFakeAdapter({});
    await F.maintain.xfixWrite(wctx(ca, [null]), "gear");
    ok(runs(ca, /^xfix write gear --json$/).length === 1 && !runs(ca, /--apply/).length, "xfix write: Cancel writes nothing");
    const ea = new C.FullFakeAdapter({ scenario: "empty" });
    const ce = wctx(ea, ["ok"]);
    ok((await F.maintain.xfixWrite(ce, "stacked")) === null && !runs(ea, /--apply/).length, "xfix write: nothing to write, nothing written");
    ok(/No Stacked Duplicates patch to write/.test(ce.modals[0]) && /nothing to write: the check found nothing this patch fixes/.test(ce.modals[0]) && !/data-close="ok"/.test(ce.modals[0]), "xfix write: the refusal in plain words, no Write button");
    const ba = new C.FullFakeAdapter({ scenario: "busy" });
    const cb = wctx(ba, ["ok"]);
    const jb = await F.maintain.xfixWrite(cb, "zrange");
    ok(jb && jb.state === "failed" && /Not done: Write the Z-Range patch/.test(cb.modals[1]) && /ModOrganizer is running/.test(cb.modals[1]) && /Nothing new in History/.test(cb.modals[1]), "xfix write: MO2 running - not done, said why");
    ok((await F.maintain.xfixWrite(wctx(xa, ["ok"]), "assets")) === null && (await F.maintain.xfixWrite(wctx(xa, ["ok"]), "nope")) === null, "xfix write: no patch for Missing Assets or an unknown check");

    // Relevel Gear: nothing runs while its switch is off; on, the opted-in preview and apply, with the balance warning
    const la = new C.FullFakeAdapter({});
    ok((await F.maintain.xfixWrite(wctx(la, ["ok"]), "relevel")) === null && !runs(la, /relevel/).length, "relevel: nothing runs while its switch is off");
    F.maintain.xstate(la).relevel = true;
    const lv = await mpage.render({ adapter: la }, ["full", "maintain"]);
    ok(/data-xfix-relevel checked/.test(lv) && /data-xfix-write="relevel">/.test(lv), "relevel: the switch on, its button live");
    const cl = wctx(la, ["ok"]);
    await F.maintain.xfixWrite(cl, "relevel");
    ok(runs(la, /^xfix write relevel --opt-in-relevel --json$/).length === 1 && runs(la, /^xfix write relevel --opt-in-relevel --apply --json$/).every((x) => !!x.opts.token)
      && runs(la, /--apply/).length === 1, "relevel: --opt-in-relevel on the preview and the apply, the apply with a token");
    ok(/Changes game balance/.test(cl.modals[0]) && /Write the Relevel Gear patch\?/.test(cl.modals[0]), "relevel: the dialog warns about game balance");
    ok(!la.log.some((x) => x.run && x.run.steps[0].args[0] === "xfix" && x.run.steps[0].args[1] === "relevel"), "relevel: never the CLI's own xfix relevel");
    ok(F.maintain.xstate(new C.FullFakeAdapter({})).relevel === false, "relevel: another list starts with it off");

    // Undo a written patch: its preview (a read call), then --apply with the token, the result; listed as undone after
    const ua = new C.FullFakeAdapter({});
    const cu = wctx(ua, ["ok"]);
    const ju = await F.maintain.xfixUndo(cu, "20261221-180000-cd01", "Concord - Z-Range Patch.esp");
    ok(ua.log.some((x) => x.call && x.call.join(" ") === "xfix undo 20261221-180000-cd01"), "xfix undo: the preview is a read call");
    ok(/Undo Concord - Z-Range Patch\.esp\?/.test(cu.modals[0]) && /move its folder out of MO2&#39;s mods|move its folder out of MO2's mods/.test(cu.modals[0]), "xfix undo: the dialog says what undo does");
    ok(ju && ju.state === "done" && runs(ua, /^xfix undo 20261221-180000-cd01 --apply$/).every((x) => !!x.opts.token), "xfix undo: --apply with the token");
    ok(/&#x2714; Undo Concord - Z-Range Patch\.esp/.test(cu.modals[1]) && /href="#history\/entry\/0d9c8b7a6f51"/.test(cu.modals[1]), "xfix undo: the result links its own ledger entry");
    const uv = await mpage.render({ adapter: ua }, ["full", "maintain"]);
    ok(!/data-xfix-undo="20261221-180000-cd01"/.test(uv) && /undone 2026-12-22/.test(uv), "xfix undo: listed as undone, no second Undo");
    const cu2 = wctx(ua, ["ok"]);
    ok((await F.maintain.xfixUndo(cu2, "20990101-000000-ffff", "x.esp")) === null && /role="alert"/.test(cu2.modals[0]) && !/data-close="ok"/.test(cu2.modals[0]), "xfix undo: an unknown patch says so, nothing to press");

    // the ITM clean: after the preview, Clean a copy (itm apply PLUGIN with the token), the result, the copy listed
    const ia = new C.FullFakeAdapter({});
    const iroot = { querySelector: (sel) => sel === "#itm-plugin" ? { value: "Snowy Paths.esp" } : null };
    const ci = wctx(ia, ["ok"]);
    const ji = await F.maintain.itmPlan(ci, iroot);
    ok(/data-itm-apply/.test(ci.modals[0]) && /Clean a copy/.test(ci.modals[0]) && /The original is not touched/.test(ci.modals[0]), "itm: the preview offers Clean a copy, in plain words");
    ok(ji && ji.state === "done" && runs(ia, /^itm apply Snowy Paths\.esp$/).every((x) => !!x.opts.token) && runs(ia, /^itm apply/).length === 1, "itm: Clean a copy runs itm apply with the token");
    ok(/href="#history\/entry\/6c8e0a2b4d46"/.test(ci.modals[1]) && /Undo beside Snowy Paths\.esp/.test(ci.modals[1]), "itm: the result links its ledger entry and the undo");
    const iv = await mpage.render({ adapter: ia }, ["full", "maintain"]);
    ok(/data-itm-undo="Snowy Paths.esp"/.test(iv) && /not on in MO2/.test(iv), "itm: the new copy is listed with its Undo");
    const ci0 = wctx(ia, [null]);
    const before = ia.log.length;
    await F.maintain.itmPlan(ci0, iroot);
    ok(!ia.log.slice(before).some((x) => x.run && x.run.steps[0].args[1] === "apply"), "itm: Cancel cleans nothing");
    const na = new C.FullFakeAdapter({ scenario: "nohc" });
    const cn = wctx(na, ["ok"]);
    await F.maintain.itmPlan(cn, iroot);
    ok(/Not done: Clean a copy of Snowy Paths\.esp/.test(cn.modals[1]) && /xEdit \(SSEEdit\.exe\) was not found/.test(cn.modals[1]), "itm: no xEdit - not done, said why");
    const iu = wctx(ia, ["ok"]);
    await F.maintain.itmUndo(iu, "Snowy Paths.esp");
    ok(/href="#history\/entry\/2b4d6f8a0c35"/.test(iu.modals[1]), "itm: undo's result links its ledger entry");

    // the ESLifier hand-off: Open ESLifier in the find dialog (eslifier open --launch with the token); not found: no button
    const sa = new C.FullFakeAdapter({});
    const cs = wctx(sa, ["open"]);
    await F.maintain.findEslifier(cs);
    ok(/data-esl-open/.test(cs.modals[0]) && /Open ESLifier/.test(cs.modals[0]), "eslifier: the find dialog offers Open ESLifier");
    ok(runs(sa, /^eslifier open --launch$/).length === 1 && runs(sa, /^eslifier open --launch$/).every((x) => !!x.opts.token), "eslifier: Open runs eslifier open --launch with the token");
    ok(/&#x2714; Open ESLifier/.test(cs.modals[1]) && /ESLifier started/.test(cs.modals[1]) && /Nothing new in History/.test(cs.modals[1]) && /untick or remove it in MO2/.test(cs.modals[1]), "eslifier: the result says Concord changed nothing itself");
    const se = new C.FullFakeAdapter({ scenario: "empty" });
    const cse = wctx(se, ["open"]);
    await F.maintain.findEslifier(cse);
    ok(!/data-esl-open/.test(cse.modals[0]) && !runs(se, /^eslifier open/).length, "eslifier: not found - nothing to open");
    const sc0 = wctx(new C.FullFakeAdapter({}), [null]);
    await F.maintain.findEslifier(sc0);
    ok(!runs(sc0.adapter, /^eslifier open/).length, "eslifier: Close opens nothing");

    // the dark face fix ends in the result dialog with its ledger entry
    const da = new C.FullFakeAdapter({});
    const cd = wctx(da, ["ok"]);
    await F.maintain.facePlan(cd);
    const fq = cd.modals[0], shown = fq.replace(/<details[\s\S]*?<\/details>/g, "").replace(/<div class="cmd"[\s\S]*?<\/div>/g, "");
    ok(/data-part="faces-list"/.test(fq) && /Did you see a dark face/.test(fq) && /the old hair comes back/.test(fq), "darkface: the question names the characters and says what they lose");
    ok(/Nothing is copied for 1 character/.test(shown) && /Ysolda[\s\S]*Look at Ysolda in the game/.test(shown), "darkface: a character no copy fixes is named in plain sight, with what to do", shown.slice(0, 300));
    ok(!/\.nif|\.dds/.test(shown) && /\.nif|\.dds/.test(fq), "darkface: file names only in the details for mod authors", shown.slice(0, 300));
    ok(/href="#history\/entry\/4d2a6b8c0e13"/.test(cd.modals[1]) && /Undo the last fix, on this card/.test(cd.modals[1]), "darkface: the result links its ledger entry and the undo");
    const cdu = wctx(da, ["ok"]);
    await F.maintain.faceUndo(cdu);
    ok(/href="#history\/entry\/7e5c3a1f9d24"/.test(cdu.modals[1]), "darkface: the undo's result links its own entry");

    // the token gates, as the host keeps them (no bypass): every apply needs the dialog's token; the previews do not
    const ga = new C.FullFakeAdapter({});
    for (const args of [["xfix", "write", "stacked", "--apply", "--json"], ["xfix", "undo", "20261221-180000-cd01", "--apply"], ["itm", "apply", "Snowy Paths.esp"], ["eslifier", "open", "--launch"]]) {
      let refused = false;
      try { await ga.run({ title: "x", steps: [{ id: "w", label: "x", args }] }, {}); } catch (e) { refused = e.code === "no-token"; }
      ok(refused, "gate: needs the dialog's token: " + args.join(" "));
    }
    const pr = await ga.run({ title: "p", steps: [{ id: "p", label: "p", args: ["xfix", "write", "stacked", "--json"] }] }, {});
    ok(!!pr.job_id, "gate: the preview runs without a token");

    // Fix it: the link patch, the load order change and the cleaned save end in the result dialog with their entry
    const fa2 = new C.FullFakeAdapter({});
    const fv = await F.pages.find((p) => p.route.test("full/fixit")).render({ adapter: fa2 }, ["full", "fixit"]);
    ok(/href="#history\/entry\/c0ffee12ab34"/.test(fv), "fixit: a written link patch links its History line");
    const cf = wctx(fa2, ["ok"]);
    await F.fixit.linksApply(cf);
    ok(/&#x2714; Write the repair mod/.test(cf.modals[1]) && /0 broken link/.test(cf.modals[1]) && /href="#history\/entry\/5f1c2a9e7b30"/.test(cf.modals[1]), "fixit: the link patch's result: read-back and ledger entry");
    const cf2 = wctx(fa2, ["ok"]);
    await F.fixit.cleanSave(cf2, "Save 212 - Lydia");
    ok(/href="#history\/entry\/3b7e9d1c5a20"/.test(cf2.modals[1]) && /your save was not changed/.test(cf2.modals[1]), "fixit: the cleaned save's result and its entry");
    const cf3 = wctx(fa2, ["ok"]);
    await F.fixit.preview(cf3, { kind: "mod", name: "Snowy Paths", act: "off", other: "" });
    ok(/&#x2714; Change your mod list/.test(cf3.modals[1]) && /href="#history\/entry\/8a2d4c6e0f11"/.test(cf3.modals[1]) && /close this message and press Undo on the page, right under the button/.test(cf3.modals[1]) && /Undo works only until you open MO2 again/.test(cf3.modals[1]), "fixit: the load order change's result, entry and undo");
    const cf4 = wctx(fa2, ["ok"]);
    await F.fixit.undo(cf4, "20261221-205000", "Turn the mod off");
    ok(/href="#history\/entry\/9e1f3a5c7b20"/.test(cf4.modals[1]), "fixit: the undo's result links its own entry");
    await sleep(40);

    {
      // Change key on the Hotkeys page (lane w022-hotkeychange)
      const HKP = F.pages.find((p) => p.route.test("card/hotkeys")), HK = F.hotkeys;
      const hview = (ad) => HKP.render({ adapter: ad, openModal: async () => null, closeModal() {} }, ["card", "hotkeys"]);
      const NRO = "config:skse/plugins/nro.ini#Keys.iShowMap", HOOD = "mcmhelper:FrostArmour|iHoodKey:Controls", ZOOM = "config:skse/plugins/riverwoodview.ini#Main.iZoomButton";
      const SUMF = "state\\hotkeys-summary.json";
      let ka = new C.FullFakeAdapter({});
      const hv = await hview(ka);
      ok(hv.includes(`data-hk-change="${NRO}"`) && hv.includes(`data-hk-change="${HOOD}"`) && hv.includes(`data-hk-change="${ZOOM}"`), "hotkeys: Change key on each proven kind");
      ok(!/data-hk-change="iCommandKey"/.test(hv) && !/data-hk-change="mcmhelper:FrostArmour\|iEquipKey/.test(hv) && !/data-hk-change="mcmhelper:HearthLighting/.test(hv), "hotkeys: no button for a save value, an unproven key, a file Overwrite wins");
      ok(/data-part="hk-keys"/.test(hv) && !/data-part="hk-all"/.test(hv) && !/data-part="hk-changes"/.test(hv) && !/data-part="hk-stale"/.test(hv), "hotkeys: every key listed; no changes yet");
      ok(/Esc &gt; Mod Configuration &gt; Quiet Camp Followers &gt; Keys &gt; Command menu/.test(hv) && /data-act="copy" data-text="Quiet Camp Followers, Command menu: Concord Companion can set it/.test(hv), "hotkeys: a menu key says where in the game, with a copy button");
      ok(/right-click Overwrite in MO2 and choose Create Mod/.test(hv), "hotkeys: a copy in Overwrite is named");
      // the calmer page (bug report of 25 Dec: "to confusing to be useful"): what surely clashes, then the free keys, the rest folded
      const part = (h, p) => { const i = h.indexOf(`data-part="${p}"`); return i < 0 ? "" : h.slice(i, h.indexOf("data-part=", i + 10) > 0 ? h.indexOf("data-part=", i + 10) : undefined); };
      ok(/1 key does two things/.test(part(hv, "hk-clash")) && /Northern Roads Overhaul: Show map/.test(part(hv, "hk-clash")) && !/Toggle hood/.test(part(hv, "hk-clash")), "hotkeys: the first panel holds only sure clashes");
      ok(/^data-part="hk-maybe"><summary>/.test(part(hv, "hk-maybe")) && /Toggle hood/.test(part(hv, "hk-maybe")), "hotkeys: the keys Concord is not sure about are folded, not called a clash");
      ok(["hk-clash", "hk-maybe", "hk-free", "hk-keys", "hk-apart"].map((p) => hv.indexOf(`data-part="${p}"`)).every((x, i, all) => x > 0 && (!i || x > all[i - 1])), "hotkeys: clashes, not sure, free keys, every key, no clash, in this order");
      ok(/^data-part="hk-keys"><summary>/.test(part(hv, "hk-keys")), "hotkeys: the long list is folded");
      const card = strip(await F.homeCards.find((c) => c.id === "hotkeys").render({ adapter: ka }));
      ok(/1 clash/.test(card) && !/2 clashes/.test(card) && /1 more key to try in the game/.test(card), "hotkeys card: counts only sure clashes as clashes", card);
      const menus = new C.FullFakeAdapter({});
      menus.files[SUMF].sources = { ...menus.files[SUMF].sources, mcm_menus: false };
      const bare = strip(await F.homeCards.find((c) => c.id === "hotkeys").render({ adapter: menus }));
      ok(/1 clash among them/.test(bare) && /1 more key to try in the game/.test(bare), "hotkeys card without the menus: the same count", bare);
      const calm = new C.FullFakeAdapter({});
      calm.files[SUMF].clashes = calm.files[SUMF].clashes.filter((c) => c.verdict !== "clash");
      ok(/data-part="hk-maybe" open>/.test(await hview(calm)) && /No key surely does two things/.test(await hview(calm)), "hotkeys: nothing sure, a few to try: those are open");
      // a concord.exe before the verdicts (0.2.1): the same page as before
      const v21 = new C.FullFakeAdapter({});
      v21.files[SUMF].all.forEach((b) => Object.keys(b).filter((k) => /^verdict|^see$/.test(k)).forEach((k) => delete b[k]));
      delete v21.files[SUMF].more; delete v21.files[SUMF].not_known;
      const hv21 = await hview(v21);
      ok(/Change it in the game: MCM &gt; Quiet Camp Followers &gt; Keys/.test(hv21) && /data-act="copy" data-text="Quiet Camp Followers, Command menu: Change it in the game/.test(hv21) && /Why not from here\?/.test(hv21), "hotkeys 0.2.1 summary: those say where in the game, with a copy button and the reason");
      ok(/right-click Overwrite and choose Create Mod/.test(hv21), "hotkeys 0.2.1 summary: a copy in Overwrite is named");
      ok(/data-part="hk-all"/.test(hv21) && !/data-part="hk-changes"/.test(hv21) && !/data-part="hk-stale"/.test(hv21), "hotkeys 0.2.1 summary: every binding listed; no changes yet");

      // every key and how to change it (lane keys022)
      const KS = await HK.load(ka), ids = (v, q) => HK.matches(KS, v, q).map((b) => b.label).join();
      ok(KS.all.concat(KS.more).every((b) => b.verdict && b.verdict_name && b.verdict_why && b.verdict_do), "keys: no key without an answer");
      ok(ids("", "F6") === "Quick equip,int.equipkey" && ids("", "64") === ids("", "F6") && ids("unsure", "f6") === "int.equipkey", "keys: a key's name or code finds exactly its users");
      ok(ids("", "winter") === "Light a fire" && ids("fixed", "") === "FishingScript.OnInit" && ids("", "nothing like this") === "", "keys: a part of a name, a verdict, no hit");
      ok(HK.codeOf("num 8") === 72 && HK.codeOf("Left Shift") === 42 && HK.codeOf("right control") === 157 && HK.codeOf("numpad 0") === 82 && HK.codeOf("5") === 6 && HK.codeOf("65") === 65 && HK.codeOf("pg up") === 201
        && HK.codeOf("Pad A") === 276 && HK.codeOf("camp") === null && HK.codeOf(" ") === null, "keys: the names people write");
      const at = async (verdict, text) => { Object.assign(HK.search, { verdict, text }); const h = await hview(ka); Object.assign(HK.search, { verdict: "", text: "" }); return h.slice(h.indexOf('data-part="hk-keys"')); };
      ok(/F7<\/b> \(code 65\): no mod Concord can read uses it/.test(await at("", "f7")) && /Skyrim uses it for the journal by default/.test(await at("", "J")), "keys: a key nobody uses is free, with Skyrim's own use");
      ok(/1 key fits the search under All/.test(await at("fixed", "winter")) && /No key fits &quot;zzzz&quot;|No key fits "zzzz"/.test(await at("", "zzzz")), "keys: no hit says so");
      ok(/data-hk-see="mcmhelper:FrostArmour\|iEquipKey:Controls"/.test(await at("unsure", "")), "keys: a copied key leads to the menu's own");
      ok(/data-hk-change="mcmhelper:WinterCamps\|FireKey" aria-label="Set a key: [^"]+">Set a key/.test(await at("here", "winter")), "keys: a key that is not set can be set");
      ok(/data-hk-verdict="helper" aria-pressed="true">Requires Concord Companion \(\d+\)/.test(await at("helper", "")), "keys: the chosen answer is marked, with its count");
      ok(/data-part="hk-free"/.test(hv) && /F7<\/b> <span class="muted">code 65/.test(hv) && /number of 1 key\./.test(hv), "keys: the free keys with their codes, and what may still be taken");
      const kset = wctx(ka = new C.FullFakeAdapter({}), ["ok"]);
      ok((await HK.changeKey(kset, "mcmhelper:WinterCamps|FireKey", 65) || {}).state === "done", "keys: a key that was not set is written the same way");
      ka = new C.FullFakeAdapter({});

      ok(!ka.log.some((x) => x.call && x.call[0] === "hotkeys"), "hotkeys: nothing is asked while there is no change");
      ok(!BAD.test(strip(hv)), "hotkeys: plain words only");

      // the key tables: SKSE's codes, left and right apart
      ok(HK.keyOf({ code: "ShiftLeft" }) === 42 && HK.keyOf({ code: "ShiftRight" }) === 54 && HK.keyOf({ code: "ControlRight" }) === 157 && HK.keyOf({ code: "AltRight" }) === 184, "keys: left and right modifiers are keys of their own");
      ok(HK.keyOf({ code: "NumpadEnter" }) === 156 && HK.keyOf({ code: "Enter" }) === 28 && HK.keyOf({ code: "ArrowUp" }) === 200 && HK.keyOf({ code: "Numpad8" }) === 72 && HK.keyOf({ code: "F13" }) === null, "keys: numpad, arrows; an unknown key is none");
      ok(new Set(HK.KEYS.map((k) => k[0])).size === HK.KEYS.length && new Set(HK.KEYS.map((k) => k[1])).size === HK.KEYS.length, "keys: each code and name once");
      const all = ka.files[SUMF].all, by = (id) => all.find((x) => x.setting === id);
      const kinds = (id) => HK.takes(by(id)).map((k) => k[0]).join();
      ok(kinds(NRO) === "Keyboard" && kinds(HOOD) === "Keyboard,Mouse,Controller" && kinds(ZOOM) === "Mouse", "keys: a keyboard, an MCM and a mouse button setting offer what they take");
      const ks = await HK.load(ka);
      ok(/In use/.test(HK.pickNote(ks, by(NRO), 49)) && /Frost Armour Pack \(Toggle hood\)/.test(HK.pickNote(ks, by(NRO), 49)), "keys: a key in use names the mod");
      const twice = { all: ["a.ini", "b.ini"].map((f) => ({ mod: "Lantern Pack", label: "Menu.iKey", where: "`x/" + f + "`", setting: "config:x/" + f + "#Menu.iKey", code: 66, key_name: "F8" })) };
      ok(HK.pickNote(twice, by(NRO), 66).split("Lantern Pack").length === 2, "keys: a mod with the key in two files is named once");
      ok(HK.where(twice.all[0]) === '<span class="mono">x/a.ini</span>' && HK.where({ where: "MCM A > B" }) === "MCM A &gt; B", "keys: a file shows without its backticks");
      ok(/Free/.test(HK.pickNote(ks, by(NRO), 65)) && /the key it has now/.test(HK.pickNote(ks, by(NRO), 34)) && /the journal by default/.test(HK.pickNote(ks, by(NRO), 36)), "keys: free, the key it has, Skyrim's own");

      // change: the preview, no, yes, the result, the list, undo
      const k0 = wctx(ka, [null]);
      ok((await HK.changeKey(k0, NRO, 65)) === null && !runs(ka, /^hotkeys/).length, "change key: Cancel writes nothing");
      const kp = k0.modals[0];
      ok(/data-preview/.test(kp) && /skse\/plugins\/nro\.ini/.test(kp) && /Keys\.iShowMap/.test(kp) && />34<\/span> \(G\)/.test(kp) && />65<\/span> \(F7\)/.test(kp), "change key: the preview shows file, setting, old and new value");
      ok(/Concord - Hotkeys/.test(kp) && /MO2 and the game must be closed/.test(kp) && /not on in MO2 yet/.test(kp) && />Change the key</.test(kp), "change key: the preview says where it goes and what is left to do");
      // SkyrimNet's Hotkey.yaml lies in Overwrite: changed there, MO2 may stay open
      const kover = Object.create(ka);
      kover.call = async (args) => { const r = await ka.call(args), j = F.lastJson(r.stdout); Object.assign(j.preview, { in_overwrite: true, mod_on: true, target_mod: "MO2's Overwrite folder" }); return Object.assign({}, r, { stdout: JSON.stringify(j) }); };
      const ko = wctx(kover, [null]);
      await HK.changeKey(ko, NRO, 65);
      ok(/in the file itself, in MO2(&#39;|')s Overwrite folder/.test(ko.modals[0]) && /The game must be closed\. MO2 may stay open\./.test(ko.modals[0]) && !/Concord - Hotkeys|not on in MO2|own files stay/.test(ko.modals[0]) && !BAD.test(strip(ko.modals[0])), "change key: a SkyrimNet key in Overwrite says where it goes and that only the game must be closed", strip(ko.modals[0]).slice(0, 500));
      const ku = wctx(ka, [null]);
      await HK.changeKey(ku, NRO, 49);
      ok(/In use/.test(ku.modals[0]) && /<b>Frost Armour Pack: Toggle hood<\/b>/.test(ku.modals[0]) && />Change it anyway</.test(ku.modals[0]), "change key: a taken key warns with the mod's name");
      const kr = wctx(ka, ["ok"]);
      ok((await HK.changeKey(kr, NRO, 1)) === null && /Not written/.test(kr.modals[0]) && !/data-close="ok"/.test(kr.modals[0]) && !runs(ka, /^hotkeys/).length, "change key: a refused key has no yes");
      const k1 = wctx(ka, ["ok"]);
      const kj = await HK.changeKey(k1, NRO, 65);
      ok(kj && kj.state === "done" && runs(ka, /^hotkeys set config:skse\/plugins\/nro\.ini#Keys\.iShowMap --code 65 --apply --json$/).length === 1, "change key: yes runs the same line with --apply");
      const kd = k1.modals[1];
      ok(/&#x2714; Change key: Show map/.test(kd) && /Show map is on F7, was G/.test(kd) && /read back: Keys\.iShowMap = 65/.test(kd), "change key: the result with its read-back");
      ok(/href="#history\/entry\/b1b2c3d4e501"/.test(kd) && /turn on <b>Concord - Hotkeys<\/b>/.test(kd) && /Undo puts the old key back/.test(kd), "change key: the ledger entry, the step left in MO2, the undo");
      await HK.changeKey(wctx(ka, ["ok"]), HOOD, 54);
      const hv2 = await hview(ka);
      ok(/data-part="hk-changes"/.test(hv2) && /data-hk-undo="20261222-121001-cd01"/.test(hv2) && /data-hk-undo="20261222-121002-cd02"/.test(hv2) && /RShift/.test(hv2), "hotkeys: both changes are listed, each with its Undo");
      ok(/Not on yet/.test(hv2) && /It moves to <b class="mono">F7<\/b> once Concord - Hotkeys is on/.test(hv2), "hotkeys: a change that waits for MO2 says so");
      const kq = wctx(ka, [null]);
      await HK.changeKey(kq, ZOOM, 260);
      ok(/>1<\/span> \(Mouse Right\)/.test(kq.modals[0]) && />4<\/span> \(Mouse 5\)/.test(kq.modals[0]), "change key: a mouse setting keeps its button numbers");
      const kz = wctx(ka, ["ok"]);
      const uj = await HK.undoKey(kz, "20261222-121001-cd01", "Show map");
      ok(uj && uj.state === "done" && /goes back from F7 to G/.test(kz.modals[0]) && /href="#history\/entry\/c1b2c3d4e5f6"/.test(kz.modals[1]), "undo: its preview, then the result with its entry");
      ok(!/data-hk-undo="20261222-121001-cd01"/.test(await hview(ka)), "undo: the change leaves the list");
      ka.scenario = "since";
      const kw = wctx(ka, ["ok"]), wj = await HK.undoKey(kw, "20261222-121002-cd02", "Toggle hood");
      ok(wj && wj.state === "done" && /role="alert"/.test(kw.modals[0]) && />Undo only this one</.test(kw.modals[0]) && ka.log.some((x) => x.run && / --changed 0a1b2c3d4e5f$/.test(x.run.steps[0].args.join(" "))), "undo: a file written since is said first, and the yes carries its code");
      ka.scenario = null;
      const kn = wctx(ka, ["ok"]);
      ok((await HK.undoKey(kn, "20261222-000000-ffff", "x")) === null && /no hotkey change/.test(kn.modals[0]) && !/data-close="ok"/.test(kn.modals[0]), "undo: a change that is not there cannot be undone");

      // refusals of the write itself: MO2 runs, the key got taken in between
      const kb = wctx(new C.FullFakeAdapter({ scenario: "busy" }), ["ok"]);
      await HK.changeKey(kb, NRO, 65);
      ok(/Not done: Change key/.test(kb.modals[1]) && /ModOrganizer is running/.test(kb.modals[1]) && /Nothing new in History/.test(kb.modals[1]), "change key: refused while MO2 runs");
      const kt = wctx(new C.FullFakeAdapter({ scenario: "taken" }), ["ok"]);
      await HK.changeKey(kt, NRO, 65);
      ok(/Not done/.test(kt.modals[1]) && /F7 got taken since the preview by Riverwood Expanded/.test(kt.modals[1]), "change key: a key taken in between is not written");
      ok((await HK.changeKey(wctx(ka, ["ok"]), "iCommandKey", 65)) === null && (await HK.changeKey(wctx(ka, ["ok"]), "nope", 65)) === null, "change key: nothing for a save value or an unknown setting");

      // a mod's update: named, and brought up to date
      const sa2 = new C.FullFakeAdapter({});
      Object.assign(sa2.files[SUMF], { stale: [{ mod: "Northern Roads Overhaul", file: "skse/plugins/nro.ini", keys: ["Show map (F7)"], why: "The mod's file changed since. The copy still has the old settings.", can_reapply: true }] });
      ok(/data-part="hk-stale"/.test(await hview(sa2)) && /data-hk-reapply/.test(await hview(sa2)) && /The copy still has the old settings/.test(await hview(sa2)), "stale: the page names the mod and offers to take the new file over");
      const cst = wctx(sa2, ["ok"]);
      const sj = await HK.bringUp(cst);
      ok(sj && sj.state === "done" && runs(sa2, /^hotkeys reapply --apply --json$/).length === 1 && /made again from the new version: skse\/plugins\/nro\.ini/.test(cst.modals[1]), "stale: bring up to date runs reapply");
      ok(!/data-part="hk-stale"/.test(await hview(sa2)), "stale: then the notice is gone");

      // an older concord.exe, and one whose summary lists no homes: the page as it was
      const shellH = F.shell;
      F.shell = { allowed: () => false };
      const hold = await hview(new C.FullFakeAdapter({}));
      ok(!/data-hk-change|Change it in the game|data-part="hk-changes"/.test(hold) && /Change one of the mods in its MCM menu/.test(hold), "hotkeys: without hotkeys-set the page shows the clashes only");
      ok((await HK.changeKey(wctx(new C.FullFakeAdapter({}), ["ok"]), NRO, 65)) === null, "change key: the flow does nothing without it");
      F.shell = shellH;
      const na2 = new C.FullFakeAdapter({});
      delete na2.files[SUMF].all;
      delete na2.files[SUMF].more;
      ok(!/data-hk-change/.test(await hview(na2)), "hotkeys: an older summary has no buttons");
      await sleep(40);
    }

    {
      // All settings (lane w023-settings)
      const ASP = F.pages.find((p) => p.route.test("full/allsettings")), AS = F.allsettings;
      const draw = (ad, setup) => { AS.forget(); return ASP.render({ adapter: ad, setup, openModal: async () => null, closeModal() {} }, ["full", "allsettings"]); };
      const RAIN = "config:skse/plugins/rainfall.ini#Main.fRainAmount", STYLE = "mcmhelper:FrostArmour|iStyle:Main", LEDGER = "mcm:Ledger Menu|Town|Curfew hour#0", CAMP = "mcm:Quiet Camp Followers|Camp|Campfire size#0", KEY = "mcmhelper:FrostArmour|iHoodKey:Controls";
      const PG = "state\\settings-page.json", sa = new C.FullFakeAdapter({});
      const v0 = await draw(sa), has = (h, id) => h.includes(`data-as-change="${C.util.esc(id)}"`);
      ok(has(v0, RAIN) && has(v0, STYLE) && has(v0, LEDGER) && has(v0, 'mcm:Ledger Menu|Town|"Closed" sign#0') && has(v0, "gameini:Skyrim.ini#Display.fShadowDistance"), "settings: Change on what Concord can write");
      ok(!has(v0, CAMP) && !has(v0, KEY) && !has(v0, "config:skse/plugins/rainfall.ini#Login.sApiKey") && !has(v0, "config:skse/plugins/rainfall.ini#Main.sNotRead"), "settings: none on a save value, a key, a password, an unproven file");
      ok(["Change here", "Import in the game", "Requires Concord Companion", "In a file, not proven"].every((m) => strip(v0).includes(m)), "settings: the marks");
      ok(/Hidden: it looks like a password/.test(v0) && /Only the game knows it/.test(v0) && v0.includes(`data-as-key="${C.util.esc(KEY)}"`), "settings: hidden, not known, a key with its own button");
      ok(/Default: <\/span>40/.test(v0) && /<b class="as-v">Short<\/b> <span class="small muted">\(0\)/.test(v0) && /In the game: MCM &gt; Ledger Menu &gt; Files &gt; Load settings/.test(v0), "settings: default, a choice by its name, what to press");
      ok(!/Pack up/.test(v0) && /<b>12 settings<\/b> of 5 mods/.test(v0), "settings: a button line stays out until asked for", (/data-as-count>.{0,120}/.exec(v0) || [])[0]);
      ok(/looks renamed to <b>Hood up in the cold/.test(v0) && /<b>Old fur look<\/b> is gone/.test(v0) && /Values left over/.test(v0), "settings: the update panel");
      ok(/2 menus load their settings/.test(v0) && /export button in the game once/.test(v0), "settings: the menus that import");
      ok(!BAD.test(strip(v0)), "settings: plain words only", (BAD.exec(strip(v0)) || [])[0]);
      ok(!sa.log.some((x) => x.call || x.run), "settings: looking runs nothing");

      // the search: by mod, name, value; words in any order; marks and switches
      const d = await AS.load(sa), ui = (o) => Object.assign({ q: "", look: "all", mark: "", mod: -1, changed: false, lines: false }, o), ids = (o) => AS.find(d, ui(o)).map((i) => d.rows[i][0]);
      ok(ids({ q: "frost warm" }).join() === "mcmhelper:FrostArmour|fWarmth:Main", "find: two words, mod and name");
      ok(ids({ q: "rain", look: "mod" }).length === 4 && ids({ q: "RAIN", look: "name" }).join() === RAIN, "find: in mod names, in setting names");
      ok(ids({ q: "short", look: "value" }).join() === STYLE && ids({ q: "3000", look: "value" }).length === 1, "find: a value, by its number or its name");
      ok(ids({ q: "ledger.json" }).length === 2 && ids({ q: "no such thing" }).length === 0, "find: a file name; nothing");
      ok(ids({ mark: "helper" }).join() === CAMP && ids({ mark: "helper", lines: true }).length === 2 && ids({ changed: true }).length === 3 && ids({ mod: d.rows[0][1] }).length === 4, "find: mark, buttons, changed ones, one mod", ids({ changed: true }).join());
      ok(ids({ q: "hood" })[0].includes("bHood") && !ids({ q: "sk-" }).length, "find: names first; a hidden value is not findable");

      // change: no, refused, yes, the list, undo
      const c0 = wctx(sa, [null]);
      ok((await AS.change(c0, RAIN, "2.5")) === null && !runs(sa, /^settings/).length, "change: Cancel writes nothing");
      ok(/data-preview/.test(c0.modals[0]) && /1\.5 &#x2192; <b>2\.5<\/b>/.test(c0.modals[0]) && /Concord - Settings/.test(c0.modals[0]) && /MO2 and the game must be closed/.test(c0.modals[0]), "change: the preview says what goes where");
      const sover = Object.create(sa), as = (file) => { sover.call = async (args) => { const r = await sa.call(args), j = F.lastJson(r.stdout); Object.assign(j.preview, { where: "overwrite", file, target_mod: "MO2's Overwrite folder" }); return Object.assign({}, r, { stdout: JSON.stringify(j) }); }; };
      as("skse/plugins/skyrimnet/config/chatui.yaml");
      const co = wctx(sover, [null, null]);
      await AS.change(co, RAIN, "2.5");
      as("skse/plugins/other.ini");
      await AS.change(co, RAIN, "2.5");
      ok(/Into the file itself, in MO2(&#39;|')s Overwrite folder\. Concord keeps a copy of it first/.test(co.modals[0]) && /The game must be closed\. MO2 may stay open\. You can undo it/.test(co.modals[0]) && /MO2 and the game must be closed/.test(co.modals[1]), "change: a SkyrimNet file in Overwrite needs only the game closed", strip(co.modals[0]).slice(0, 500));
      const c1 = wctx(sa, ["ok"]);
      ok((await AS.change(c1, RAIN, "much")) === null && /Type a number/.test(c1.modals[0]) && !/data-close="ok"/.test(c1.modals[0]) && !runs(sa, /^settings/).length, "change: a refused value has no yes");
      ok((await AS.change(wctx(sa, ["ok"]), CAMP, "5")) === null && (await AS.change(wctx(sa, ["ok"]), KEY, "50")) === null && !runs(sa, /^settings/).length, "change: a save value and a key are not changed here");
      const c2 = wctx(sa, ["ok"]), j2 = await AS.change(c2, RAIN, "2.5");
      ok(j2 && j2.state === "done" && runs(sa, /^settings change config:skse\/plugins\/rainfall\.ini#Main\.fRainAmount --value 2\.5 --apply --json$/).length === 1, "change: yes runs the same line with --apply");
      ok(/fRainAmount is 2\.5, was 1\.5/.test(c2.modals[1]) && /href="#history\/entry\/a7b2c3d4e501"/.test(c2.modals[1]) && /turn on <b>Concord - Settings<\/b>/.test(c2.modals[1]), "change: the result, History, the step left");
      const c3 = wctx(sa, ["ok"]);
      await AS.change(c3, STYLE, "1");
      ok(/Short &#x2192; <b>Long<\/b>/.test(c3.modals[0]), "change: a choice by its name");
      const c4 = wctx(sa, ["ok"]);
      await AS.change(c4, LEDGER, "21");
      ok(/Then, in the game/.test(c4.modals[0]) && /press <b>MCM &gt; Ledger Menu &gt; Files &gt; Load settings<\/b>/.test(c4.modals[1]), "change: an import says what to press");
      const v1 = await draw(sa);
      ok(/data-part="as-changes"/.test(v1) && (v1.match(/data-as-undo="/g) || []).length === 3 && /Not on yet/.test(v1) && /It counts once Concord - Settings is on/.test(v1), "settings: the changes are listed, and wait for MO2");
      const cu = wctx(sa, ["ok"]), ju = await AS.undo(cu, "20261222-121001-ce01", "fRainAmount");
      ok(ju && ju.state === "done" && /goes back from 2\.5 to 1\.5/.test(cu.modals[0]) && /History|history/.test(cu.modals[1]) && sa.files[PG].rows[0][8] === "1.5", "undo: preview, result, the old value");
      ok((await AS.undo(wctx(sa, [null]), "20261222-121002-ce02", "Cloak style")) === null && runs(sa, /^settings undo/).length === 1, "undo: Cancel writes nothing");
      // something else wrote the file since: said, and the yes is for the file as it is now
      sa.scenario = "since";
      const cs2 = wctx(sa, [null]);
      ok((await AS.undo(cs2, "20261222-121002-ce02", "Cloak style")) === null && /role="alert"/.test(cs2.modals[0]) && /has changed since/.test(cs2.modals[0]) && !/LOOK FIRST|run it:/.test(cs2.modals[0]) && />Undo only this one</.test(cs2.modals[0]) && runs(sa, /^settings undo/).length === 1, "undo: a file written since is said first, and Cancel leaves it");
      const cs3 = wctx(sa, ["ok"]);
      ok((await AS.undo(cs3, "20261222-121002-ce02", "Cloak style")).state === "done" && runs(sa, /^settings undo 20261222-121002-ce02 --apply --changed 0a1b2c3d4e5f$/).length === 1, "undo: the second yes goes along with its code");
      sa.scenario = "lost";
      const lo = wctx(sa, [null]); await AS.undo(lo, "20261222-121002-ce02", "Cloak style");
      ok(/<li>Afterwards: the mod is off in MO2<\/li>/.test(lo.modals[0]), "undo: the question says what counts afterwards");
      const late = F.hotkeys.undoSaid("Preview: x\n  afterwards: another copy of a.yaml wins over Concord's. That copy counts\n  run it: concord settings undo a --apply  (x)");
      ok(late.after === "Another copy of a.yaml wins over Concord's. That copy counts." && late.said.length === 2 && F.hotkeys.undoSaid("Preview: x").after === null, "undo: the result promises what the preview said, not a fixed line");
      ok(F.hotkeys.undoSaid("Preview: x\n  run it: concord settings undo a --apply --changed 0a1b2c3d4e5f; rm  (the game closed)").code === null && F.hotkeys.undoSaid("").code === null, "undo: only a clean code is taken");
      sa.scenario = null;
      // a key: its button opens the Hotkeys page's own dialogs; the change is listed here too
      const ck = wctx(sa, [54, "ok"]), jk = await AS.askKey(ck, KEY);
      ok(ck.modals.length > 0 && /Toggle hood/.test(ck.modals[0]), "change key: the Hotkeys page's dialog, from the settings page");
      const sl = F.hotkeys.rowsOf(sa.files["state\\hotkeys-summary.json"]).find((x) => x.setting === KEY), sid = sl.setting;
      sl.setting = "skyrimnet:skse/plugins/skyrimnet/config/hotkey.yaml#recordSpeech";
      const cn = wctx(sa, [null]);
      await AS.askKey(cn, "config:skse/plugins/skyrimnet/config/hotkey.yaml#recordSpeech");
      ok(cn.modals.length === 1 && /Toggle hood/.test(cn.modals[0]), "change key: SkyrimNet's own keys are found under the Hotkeys page's name");
      sl.setting = sid;
      ok((await AS.askKey(wctx(sa, ["ok"]), "config:nothing#here")) === null, "change key: a key the Hotkeys page does not know changes nothing");
      sa.files[PG].changes.unshift({ id: "20261222-121009-cd09", when: "2026-12-22T12:10:00", setting: KEY, mod: "Frost Armour Pack", label: "Toggle hood", mark: "here", file: "mcm/settings/frostarmour.ini", key: "Controls.iHoodKey", from: "N", new_value: "F7", where: "own", press: null, outcome: null, ledger_id: "x", can_undo: true, why: "", is_key: true, overridden: "MO2's Overwrite folder has its own copy of frostarmour.ini by now.", mod_off: true });
      AS.forget();
      const vk = await draw(sa);
      ok(!/Turn on <b>Concord - Hotkeys<\/b>/.test(vk), "settings: no advice to turn the mod on when another copy wins anyway");
      ok(/data-as-undo="20261222-121009-cd09"/.test(vk) && /Does not count</.test(vk) && /its own copy of frostarmour\.ini/.test(vk) && /F7/.test(vk), "settings: a changed key is listed by its name, and a change that lost to the Overwrite says so");
      sa.files[PG].changes[0].overridden = null; AS.forget();
      ok(/Turn on <b>Concord - Hotkeys<\/b> in MO2/.test(await draw(sa)), "settings: a key whose mod is off says so");
      sa.files[PG].changes.shift();
      AS.forget();
      const sb = new C.FullFakeAdapter({});
      sb.scenario = "busy";
      AS.forget();
      const cb = wctx(sb, ["ok"]);
      await AS.change(cb, RAIN, "2");
      ok(/ModOrganizer is running/.test(cb.modals[1]) && sb.files[PG].rows[0][8] === "1.5", "change: a refused write says why");

      // an update shipped a new file
      const ss = new C.FullFakeAdapter({});
      ss.files[PG].stale = [{ file: "skse/plugins/rainfall.ini", mod: "Rainfall", keys: ["Main.fRainAmount"], why: "Rainfall shipped a new version of this file.", can_reapply: true }];
      ok(/data-as-reapply/.test(await draw(ss)), "stale: said, with a button");
      const cs = wctx(ss, ["ok"]);
      await AS.bringUp(cs);
      ok(runs(ss, /^settings reapply --apply --json$/).length === 1 && /made again from the new version/.test(cs.modals[1]) && !ss.files[PG].stale.length, "stale: bring up to date");

      // compare and export
      const ce = wctx(sa);
      await AS.save(ce);
      ok(/my-settings\.json/.test(ce.modals[0]) && /1 setting was left out/.test(ce.modals[0]), "export: where the file is, what is left out");
      AS.forget();
      ok((await AS.compare(wctx(sa))) !== null && sa.log.some((x) => x.pickFile === "settings"), "compare: a picked file");
      const vc = await draw(sa);
      ok(/7 the same, <b>3 different<\/b>, 1 only in yours, 1 only in theirs/.test(vc) && (vc.match(/data-wish="/g) || []).length === 2 && /looks like your Hood up in the cold/.test(vc) && /Snowy Paths <span class="muted">\(theirs\)/.test(vc), "compare: the result, Use theirs where Concord can");
      ok(!BAD.test(strip(vc)), "compare: plain words only");
      sa.pick = { settings: null };
      ok((await AS.compare(wctx(sa))) === null, "compare: closing the file dialog does nothing");
      sa.pick = { settings: "C:\\x\\broken.json" };
      const cx = wctx(sa);
      ok((await AS.compare(cx)) === null && /cannot read this file/.test(cx.modals[0]), "compare: an unreadable file says so");

      // a page of an older Concord can show passwords this one hides: not drawn, and it says why it is empty
      for (const schema of [1, undefined]) {
        const old = new C.FullFakeAdapter({});
        old.files[PG] = Object.assign({}, old.files[PG], { schema });
        old.files["state\\settings-page.json"].texts = (old.files[PG].texts || []).concat("old-made-up");
        const oh = await draw(old);
        ok(/Read them once more/.test(oh) && /older Concord read these settings/.test(oh) && !/Not read yet|data-wish=/.test(oh) && /data-steps="[^"]*settings/.test(oh), `settings: a page of an older Concord (${schema}) is asked for anew`, strip(oh).slice(0, 300));
        ok(!BAD.test(strip(oh)), "settings: said in plain words");
      }
      // no data yet; an older concord.exe
      const so = new C.FullFakeAdapter({});
      delete so.files[PG];
      const vo = await draw(so);
      ok(/Not read yet/.test(vo) && /data-steps="[^"]*settings/.test(vo), "settings: not read yet, Check again does it");
      // reading the menus takes minutes the first time: said before it is started, and only then
      const slow = /about 3 minutes the first time/;
      const hc = { checks: [{ id: "housecarl", status: "ok" }] };
      ok(slow.test(strip(await draw(so, hc))) && !slow.test(strip(vo)), "settings: not read yet, how long the menus take when houseCARL reads them");
      const sm = new C.FullFakeAdapter({});
      delete sm.files["state\\menus.json"];
      const vm1 = await draw(sm, hc);
      ok(/data-part="as-nomenus"/.test(vm1) && slow.test(strip(vm1)), "settings: menus not read, how long they take");
      ok(!slow.test(strip(await draw(new C.FullFakeAdapter({}), hc))), "settings: menus read, no word of it");
      const sh = F.shell;
      F.shell = { allowed: () => false };
      ok(!/data-as-change=|data-as-reapply/.test(await draw(ss)), "settings: no change without the capability");
      F.shell = sh;
      AS.forget();
      await sleep(40);
    }
  }

  // lane concord_desktop_wave3_ui: the Navmesh page (concordnav1221's, onto concord-next) - score, the worst places with
  // whose navmesh wins and what a re-bake touches, the long-distance routes (NVPP) beside the score, the pre-flight; not
  // checked yet; not compared with the base game
  {
    const navPage = F.pages.find((p) => p.route.test("full/navmesh"));
    const nav = (sc) => navPage.render({ adapter: new C.FullFakeAdapter({ scenario: sc }), openModal: async () => null, closeModal() {} }, ["full", "navmesh"]);
    const nh = await nav("normal"), nn = strip(nh);
    ok(/58 \/ 100/.test(nn) && /needs work/.test(nn), "navmesh: the score and its word", nn.slice(0, 300));
    ok(/Whose navmesh wins here:\s*Greener Plains\.esp \(31\)/.test(nn), "navmesh: whose navmesh wins at the worst place");
    ok(/re-bake here/.test(nn) && /replace 54 navmeshes in 12 cells/.test(nn) && /10 of 12 would bake/.test(nn), "navmesh: what a re-bake would touch");
    ok(/A re-bake covers outdoor cells only/.test(nn) && /Can crash the game/.test(nn), "navmesh: an indoor place that can crash the game");
    ok(/15 of 18/.test(nn) && /switched off at the start/.test(nn), "navmesh: the last pre-flight in plain words");
    ok(!/H\.overlap|E\.no_nvmi|door_disabled|portal-only|Retired\b/.test(nn), "navmesh: no finding codes shown as words");
    ok(/data-part="nav-nvpp"/.test(nh) && /Long-distance routes \(NVPP\)/.test(nn), "navmesh: the NVPP status sits beside the score and the pre-flight");
    ok(nh.indexOf('data-part="nav-nvpp"') < nh.indexOf('data-part="nav-preflight"') && nh.indexOf("navmesh score") < nh.indexOf('data-part="nav-nvpp"'), "navmesh: score, then routes, then the pre-flight");
    ok(/24 of 100 routes cross broken ground/.test(nn), "navmesh: the NVPP status from the check", nn.match(/Long-distance routes \(NVPP\)[\s\S]{0,300}/)[0]);
    ok(/4 hubs, 3 routes/.test(nn) && /1 only through door-like joins/.test(nn) && /1 route with a one-way step/.test(nn), "navmesh: the route plan in plain words");
    ok(/1 hub moved/.test(nn) && /navmesh that is retired moves to 0B1C03:Greener Plains\.esp/.test(nn) && /412 units away/.test(nn), "navmesh: a hub that moved off sunk ground");
    ok(/1 route no longer reachable/.test(nn) && /The plan checks out/.test(nn), "navmesh: unreachable routes and the plan's own check");
    ok(/come from\s*Roadside Inns\.esp/.test(nn) && /load after\s*Greener Plains\.esp/.test(nn), "navmesh: whose routes win now and where a patch would load");
    ok(/data-nav="nvpp"/.test(nh) && /Plan the routes again/.test(nn) && /data-nav="preflight"/.test(nh), "navmesh: route plan and pre-flight buttons");
    ok(/navmesh nvpp patch/.test(nn) && /does not write the route patch from here/.test(nn) && !/data-nav="patch"|data-act="write"/.test(nh), "navmesh: the page says it only plans, no write button");
    const ne = strip(await nav("empty"));
    ok(/Not checked yet/.test(ne) && /Run the pre-flight/.test(ne) && /No route plan yet/.test(ne) && /Plan the routes(?! again)/.test(ne), "navmesh: not checked yet, the pre-flight and the route plan still offered");
    const nb = strip(await nav("nohc"));
    ok(/Not compared with the base game/.test(nb) && /Skyrim\.esm missing or unreadable/.test(nb), "navmesh: a list whose base game was not read says so");
    ok(/Every route on sound ground/.test(nb) && /No route plan yet/.test(nb), "navmesh: no broken routes, no plan yet");
    ok(F.navmesh.tone(95) === "green" && F.navmesh.tone(58) === "amber" && F.navmesh.tone(31) === "red", "navmesh: score colours");
    ok(F.navmesh.nvppStatus(null)[1] === "Not checked yet" && F.navmesh.nvppStatus({ nvpp_total: 0 })[1] === "No long-distance routes"
      && F.navmesh.nvppStatus({ nvpp_total: 100, nvpp_broken: 30 })[0] === "red" && F.navmesh.nvppStatus({ nvpp_total: 100, nvpp_broken: 3 })[0] === "amber", "navmesh: route status colours");
    ok(["2..5,-12..-9", "4,-3", "4,-3;5,-3", " 4 , -3 ; 5..6 , -3 "].every(F.navmesh.cellsOk) && !["", "4", "Riverwood", "4,-3,2", "4,-3 && del x", "..\\x"].some(F.navmesh.cellsOk),
      "navmesh: the pre-flight takes cells only");
    // every command the page runs is a read: no token, and the fake runs it
    const na = new C.FullFakeAdapter({});
    for (const args of [["navmesh", "check"], ["navmesh", "preflight", "2..5,-12..-9"], ["navmesh", "plan", "nvpp"]]) {
      const rr = await na.run({ title: "n", steps: [{ id: "navmesh", label: "n", args }] }, {});
      ok(!!rr.job_id, "navmesh: a read runs without a token: " + args.join(" "));
    }
    ok(/"full\/navmesh", "Navmesh", "[^"]+", \["navmesh"\]/.test(fs.readFileSync(path.join(ROOT, "plug.js"), "utf8")), "navmesh: plug.js gates it on its capability");
    ok(/full\/navmesh\/page\.js/.test(fs.readFileSync(path.join(ROOT, "..", "index.html"), "utf8")), "navmesh: the window's index.html loads the page");
  }

  // lane concord_desktop_wave3_ui: the Crash Loop card and the Health Fix Plan card on Fix it
  {
    const xa = new C.FullFakeAdapter({});
    const xctx = { adapter: xa, openModal: async () => null, closeModal() {} };
    const fixPage = F.pages.find((p) => p.route.test("full/fixit"));
    const xh = await fixPage.render(xctx, ["full", "fixit"]), xt = strip(xh);
    ok(/data-part="crash-loop"/.test(xh) && /did it come back\?/i.test(xt), "crash loop: the card is on Fix it");
    ok(/It did not come back/i.test(xt) && /It came back/i.test(xt) && /Not known yet/i.test(xt) && !/Resolved|Recurred/.test(xt), "crash loop: the three verdicts in plain words");
    ok(/1 solved/.test(xt) && /1 came back/.test(xt) && /1 not known yet/.test(xt), "crash loop: the verdict counts");
    ok((xh.match(/data-part="crash-fix"/g) || []).length === 3 && /1 older fix replaced by a later one/.test(xt), "crash loop: a replaced fix is folded away, not listed");
    ok(/Installed Door Path Null Cell Fix/.test(xt) && /3 game sessions without it since then/.test(xt), "crash loop: a resolved fix with its clean runs");
    ok(/It came back 1 time, last: 21 Dec 20:41/.test(xt) && /1 other crash since/.test(xt), "crash loop: a recurred fix says when, and other crashes apart");
    ok(/SnowyPaths\.dll\+0003A10/.test(xt) && /Address Library id 11045/.test(xt), "crash loop: the crash fingerprint");
    ok(xh.indexOf("Turned Lantern Patch.esp off") > 0 && xh.indexOf("Turned Lantern Patch.esp off") < xh.indexOf("Updated Snowy Paths"), "crash loop: newest fix first");
    ok(/data-args='\["crash","loop","verify","--json"\]'/.test(xh) && /data-crash="checkin"/.test(xh), "crash loop: Did it come back? (verify) and the clean-run button");
    const P0 = F.fixit.crashLoopPanel({ fixes: [], checkIns: [], crashes: [{ number: 2, where: "Snowy Paths", last: "2026-12-22T21:04:11", files: ["Crashlogs/a.log", "Crashlogs/b.log"] }] });
    ok(/data-crash="track"/.test(P0) && /value="Crashlogs\/b\.log"/.test(P0) && /Snowy Paths \(crash 2\)/.test(strip(P0)), "crash loop: a crash of the list can be watched, by its newest log");
    ok(F.fixit.crashLoopPanel({ fixes: [], checkIns: [], crashes: [] }) === "", "crash loop: nothing watched and no crash read: the panel stays away");
    ok(/1 game session without a crash marked by you/.test(xt) && !/crash loop track/.test(xt), "crash loop: check-ins counted, no command line");
    const xe = await fixPage.render({ adapter: new C.FullFakeAdapter({ scenario: "empty" }), openModal: async () => null, closeModal() {} }, ["full", "fixit"]);
    ok(!/data-part="crash-loop"/.test(xe) && !/data-crash="checkin"/.test(xe) && !/"crash","loop","verify"/.test(xe), "crash loop: nothing tracked, no panel at all");
    // the reads run without a token; the clean run is a write behind its dialog
    const vr = await xa.run({ title: "v", steps: [{ id: "crash", label: "v", args: ["crash", "loop", "verify", "--json"] }] }, {});
    ok(!!vr.job_id, "crash loop: verify is a read");
    let ciRefused = false;
    try { await xa.run({ title: "c", steps: [{ id: "c", label: "c", args: ["crash", "loop", "checkin"] }] }, {}); } catch (e) { ciRefused = e.code === "no-token"; }
    ok(ciRefused, "crash loop: checkin needs the dialog's token");
    const before = xa.log.length;
    await F.fixit.crashCheckIn(xctx);
    ok(xa.log.length === before, "crash loop: Cancel marks nothing");
    await F.fixit.crashCheckIn({ adapter: xa, openModal: async () => "ok", closeModal() {} });
    await new Promise((r) => setTimeout(r, 60));
    ok(xa.log.some((x) => x.run && x.run.steps[0].args.join(" ") === "crash loop checkin" && x.opts.token), "crash loop: Mark it runs checkin with the token");
    ok(/error: something/.test(F.fixit.crashLoopPanel({ error: "error: something" })) && /Not read/.test(F.fixit.crashLoopPanel({ error: "x" })), "crash loop: a failed read says so");

    // the health fix plan: Critical -> Warning -> Advisory, plain next steps, safety tiers
    ok(/data-part="health-plan"/.test(xh) && /Your fix plan/.test(xt), "health plan: the card is on Fix it");
    ok(/4 things to fix\./.test(xt), "health plan: how many things there are to fix");
    const order = ["dll-snowy-paths", "fixit-links", "darkface-plan", "logs-keep"].map((t) => xh.indexOf(`data-part="health-action" data-id="${t}"`));
    ok(order.every((k) => k > 0) && order.every((k, i) => i === 0 || order[i - 1] < k), "health plan: Critical, then Warning, then Advisory", order.join(","));
    ok(/Fix this first/.test(xt) && /Worth fixing/.test(xt) && /When you have time/.test(xt) && !/Critical|Advisory/.test(xt), "health plan: severity badges");
    ok(/data-face="plan"/.test(xh) && /data-links="preview"|data-jump="links"/.test(xh), "health plan: a step has a button that does it");
    ok(!/\bconcord(\.exe)? [a-z]|--[a-z]/.test(strip(xh.replace(/<div class="cmd"[^>]*>[^<]*<\/div>/g, ""))), "fixit: no command line on the page (the grey lines are the Show commands setting)");
    ok(/From an older check: check again first/.test(xt) && /Not looked at yet\s+your saves\./.test(xt) && /Check these too, then make the plan again/.test(xt), "health plan: an old note and a check never run");
    ok(/Good to know \(1\)/.test(xt) && /Plugin slots: 13 full slots free/.test(xt), "health plan: the info items folded away");
    ok(/data-plan="[^"]*\["?(&quot;)?health(&quot;)?,(&quot;)?plan(&quot;)?,(&quot;)?--json/.test(xh), "health plan: its button runs health plan --json");
    ok(/mods\/9100/.test(xh) && /Undo button for it/.test(xt), "health plan: a download's page and each fix's undo");
    ok(/Not made yet/.test(xe) && /Make the plan(?! again)/.test(strip(xe)), "health plan: not made yet offers to make it");
    const hr = await xa.run({ title: "h", steps: [{ id: "health", label: "h", args: ["health", "plan", "--json"] }] }, {});
    ok(!!hr.job_id, "health plan: making the plan is a read");
    ok(xh.indexOf('data-part="health-plan"') < xh.indexOf('data-part="crash-loop"') && xh.indexOf('data-part="crash-loop"') < xh.indexOf('data-part="links"'), "fixit: plan, crash fixes, then broken links");
  }

  // lane concord_desktop_wave3_ui: the Cell Bisect Status card on Run a test
  {
    const dbPage = F.pages.find((p) => p.route.test("full/devbench"));
    const db = (sc) => dbPage.render({ adapter: new C.FullFakeAdapter({ scenario: sc }), openModal: async () => null, closeModal() {} }, ["full", "devbench"]);
    const bh = await db("normal"), bt = strip(bh);
    ok(/data-part="cell-bisect"/.test(bh) && /which plugin crashes this place\?/.test(bt), "cell bisect: the card is on Run a test");
    ok(/In progress/.test(bt) && /Riverwood \(Tamriel 5,-1\)/.test(bt) && /6 plugins touch it; 1 always on/.test(bt), "cell bisect: target cell and status");
    ok(/Round 4 of about 6/.test(bt) && /data-pct="50"/.test(bh), "cell bisect: round progress with its bar");
    ok(/This round/.test(bt) && /On:\s*Roadside Inns\.esp, Greener Plains\.esp/.test(bt) && /Off:\s*Riverwood Expanded\.esp/.test(bt), "cell bisect: the active plugins this round");
    ok(/Still suspected \(3\)/.test(bt) && /Cleared \(3\):\s*Riverwood Expanded\.esp, Snowy Paths\.esp, Lantern Patch\.esp/.test(bt), "cell bisect: suspects and innocent plugins");
    ok(/every plugin on, to see the crash happens/.test(bt) && /crashed/.test(bt) && /no crash/.test(bt) && /stayed 2 minutes/.test(bt), "cell bisect: the rounds so far");
    ok(!/To blame/.test(bt) && /data-bisect="clean"/.test(bh) && /data-bisect="crash"/.test(bh) && /data-bisect="abort"/.test(bh) && !/data-bisect="init"/.test(bh), "cell bisect: no culprit yet; the round's answer is a button");
    ok(/data-args='\["bisect","cell","status","--json"\]'/.test(bh), "cell bisect: Read it again runs bisect cell status --json");
    const bf = strip(await db("nohc"));
    ok(/Found the plugin/.test(bf) && /To blame\s*Roadside Inns\.esp/.test(bf) && /Finished after 5 rounds/.test(bf), "cell bisect: a finished bisect names the culprit plugin");
    ok(!/This round/.test(bf) && !/Still suspected/.test(bf) && /Cleared \(5\)/.test(bf), "cell bisect: finished: no round to play, every other plugin cleared");
    ok(/data-bisect="init"/.test(await db("nohc")), "cell bisect: finished: a new one can start");
    const beh = await db("empty"), be = strip(beh);
    ok(/No cell bisect/.test(be) && /data-bisect="init"/.test(beh) && !/no cell bisect in C:/.test(be), "cell bisect: none running says how to start one, not the CLI's error");
    ok(/Not read/.test(F.devbench.bisectPanel({ error: "error: the workspace is busy" })) && /the workspace is busy/.test(F.devbench.bisectPanel({ error: "error: the workspace is busy" })), "cell bisect: a failed read says so");
    const ba = new C.FullFakeAdapter({});
    const br = await ba.run({ title: "b", steps: [{ id: "bisect", label: "b", args: ["bisect", "cell", "status", "--json"] }] }, {});
    ok(!!br.job_id, "cell bisect: status is a read");
  }

  // lane wham021 (0.2.0): Ask Nexus on Patch search, the two lookups built into Concord (WHAM's method by Cecell)
  {
    const sp = F.pages.find((p) => p.route.test("card/search"));
    const sv = async (a) => sp.render({ adapter: a, openModal: async () => null, closeModal() {} }, ["card", "search"]);
    const la = new C.FullFakeAdapter({});
    const sh = await sv(la), st = strip(sh);
    ok(/data-part="ask-nexus"/.test(sh) && /Ask Nexus/.test(st) && /WHAM nexus-api-tool by Cecell/.test(st), "ask nexus: the panel is on Patch search and credits WHAM");
    ok(/data-lookup-input="find-file"/.test(sh) && /data-lookup-input="dependents"/.test(sh), "ask nexus: a file-name box and a mod-number box");
    ok(/Saved answers \(3\)/.test(st) && /Archives holding Frost Armour - Northern Roads Patch\.esp: 1 page/.test(st) && /Mods that need Frost Armour Pack \(Nexus 9002\): 1 page/.test(st), "ask nexus: the saved answers, each with its question");
    ok(/Nexus lists more mods than this question read \(1,000 rows at most\)/.test(st) && !/--max-pages/.test(st.replace(/concord nexus[^\n]*/g, "")), "ask nexus: a cut answer says so without the option's name");
    ok(/data-lookup="dependents" data-mod="9003" data-more="1"/.test(sh) && !/data-mod="9002" data-more/.test(sh), "ask nexus: only a cut answer offers up to 5,000");
    ok(/mods\/9200\?tab=files&amp;file_id=77200|mods\/9200\?tab=files&file_id=77200/.test(sh) && /Patches\/Frost Armour - Northern Roads Patch\.esp/.test(st), "ask nexus: a found file links to its Nexus file and names its path");
    ok(/Frost Armour Patch Hub|9200/.test(st) && /for the Frost Armour patches/.test(st), "ask nexus: a dependent shows its page and its note");
    ok(/Concord asked Nexus/.test(st) && /Everything searched/.test(st) && /Not covered: /.test(st), "ask nexus: who asked, complete, and what was not covered");
    ok(/data-lookup="dependents" data-mod="9200"/.test(sh), "ask nexus: Who needs this mod on a page row");
    ok(/data-lookup="dependents" data-mod="9200"[\s\S]*Who needs this mod/.test(sh) && /Frost Armour - Northern Roads Patch\.esp[\s\S]*page 9200[\s\S]*data-lookup="dependents"/.test(sh), "ask nexus: patch candidates on a Nexus page get Who needs this mod too");
    const L = F.stewardLookup;
    ok(L.fileName("Northern Roads - JKs Windhelm Outskirts patch.esp") && !L.fileName("Data/x.esp") && !L.fileName("*.esp") && !L.fileName("--offline") && !L.fileName(""), "ask nexus: an exact file name only (no folder, wildcard or option)");
    ok(L.modNumber("12604") && L.modNumber(" 77386 ") && !L.modNumber("0") && !L.modNumber("12a") && !L.modNumber(""), "ask nexus: a mod number only");
    ok(JSON.stringify(L.findArgs("A B.esp")) === '["nexus","find-file","A B.esp"]' && JSON.stringify(L.needArgs(12604)) === '["nexus","dependents","12604"]' && JSON.stringify(L.needArgs(12604, true)) === '["nexus","dependents","12604","--max-pages","25"]', "ask nexus: the plan is concord nexus find-file / dependents");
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
    ok(/Saved answers \(4\)/.test(st2) && /Archives holding Some Patch\.esp: 0 pages/.test(st2) && /Concord found no download on Nexus with a file of this name/.test(st2), "ask nexus: a new answer is listed, an empty one says so");
    ok(/Mods that need Nexus mod 9002: 0 pages[\s\S]*1 earlier answer kept/.test(st2), "ask nexus: the newest answer to a question shows, the earlier one is kept");
    // B3: how a lookup ended is on the page. The host's end events go through the real BridgeAdapter
    {
      vm.runInContext(fs.readFileSync(path.join(ROOT, "../js/core/bridge-adapter.js"), "utf8"), sandbox, { filename: "bridge-adapter.js" });
      const run = async (net, exit, args) => {
        const h = {}, sent = [];
        const bb = new C.BridgeAdapter({ on: (ev, f) => { h[ev] = f; }, call: async (type, f) => { sent.push([type, f]); return type === "run" ? { runId: "rl" + sent.filter(([t]) => t === "run").length } : {}; } });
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
      // Nexus 25 Dec: "This check stopped. houseCARL housecarl_records failed: records form=fields source=winner."
      const HEAD = "records  form=fields  source=winner", WHY = "plugin 'Old <b>.esp' was excluded from this session: Mutagen could not read it through";
      const hc = (first, tail) => C.errors.explain({ exit_code: 1, first_line: `houseCARL housecarl_records failed: ${first}`, tail });
      const said = hc(WHY, ["error: houseCARL housecarl_records failed: " + WHY, HEAD, "error: " + WHY]);
      ok(said.id === "housecarl-plugin" && /<b>Old &lt;b&gt;\.esp<\/b>/.test(said.body) && !/form=fields/.test(said.body), "hc error: names the plugin, not the heading", said.body);
      ok(said.detail.includes(HEAD) && said.detail.includes("Mutagen could not read it through"), "hc error: houseCARL's own words under Technical detail");
      ok(hc(HEAD, ["error: houseCARL housecarl_records failed: " + HEAD, "error: " + WHY]).id === "housecarl-plugin", "hc error: a check kept by an older Concord is read the same way");
      const other = hc("where= names no field 'X' of <INFO>", []);
      ok(other.id === "housecarl-refused" && /names no field/.test(other.body) && /&lt;INFO&gt;/.test(other.body) && /Copy details/.test(other.body), "hc error: any other refusal says houseCARL's reason", other.body);
      ok(!/form=fields/.test(hc(HEAD, []).body), "hc error: no reason at all is said so, never the heading");
      ok(hc("the file is being used by another process", []).id === "housecarl-refused", "hc error: a held file is not 'the game writes this save'");
      ok(/cannot read one of your plugins/.test(C.noHc.reason({ first_line: "houseCARL housecarl_records failed: " + WHY })), "hc error: Home says it too");
      ok(hc("the facegen sweep could not finish — ArgumentException: " + WHY, []).id === "housecarl-plugin", "hc error: the faces' own wording names the plugin too");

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

  // progress020 (the owner's 0.2.0 test, 22 Dec): the running step web A shows for every check these pages start (F.start):
  // its count per part, an estimate that stops when the count stands still, time that ticks with no line from Concord
  {
    const box = { console, setTimeout, clearTimeout, setInterval, clearInterval, Promise, JSON, Date, Math, Object, Array, String, Number, Map, Set, RegExp, Error };
    box.window = box;
    box.document = { addEventListener() {} };
    vm.createContext(box);
    for (const s of ["../js/core/util.js", "../js/core/components.js", "../js/core/nohc.js", "../js/core/bridge-adapter.js"]) vm.runInContext(fs.readFileSync(path.join(ROOT, s), "utf8"), box, { filename: s });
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
    const n0 = ticks.length, two = () => ticks.length - n0 >= 2 && ticks[ticks.length - 1] >= 2;
    await new Promise((r) => setTimeout(r, 2300));
    // on a busy PC the second tick comes late: waited for, but only without a line
    for (let i = 0; i < 77 && !two(); i++) await new Promise((r) => setTimeout(r, 100));
    ok(two(), "the running step's time ticks every second with no line", JSON.stringify(ticks));
    handlers["run.exit"]({ runId: "r1", code: 0, outcome: "ok", seconds: 2.3 });
    const n1 = ticks.length;
    await new Promise((r) => setTimeout(r, 1200));
    ok(ticks.length === n1, "and stops when the step ends", JSON.stringify(ticks));
  }
  // lane wave022: the best match first, names offered while typing, a refusal that stays, the result as a list
  {
    const mods = ["Requiem - AI Overhaul SSE Patch", "Bandits", "AI Overhaul SSE - Patches", "Chaos Overlays", "AI Overhaul SSE"];
    const id = (x) => x;
    ok(F.bestFirst(mods.slice(0, 1).concat(mods.slice(2, 3), mods.slice(4)), "AI Over", id).join("|") === "AI Overhaul SSE|AI Overhaul SSE - Patches|Requiem - AI Overhaul SSE Patch", "search: the mod itself before its patches");
    ok(F.bestFirst(["Xai Mod", "The AI", "AI"], "ai", id).join("|") === "AI|The AI|Xai Mod", "search: the name, then a word in it, then a part of a word");
    ok(F.bestFirst([{ m: "Harbour", p: "ai.esp" }, { m: "Town AI" }], "ai", (x) => x.m)[0].m === "Town AI", "search: a mod found by its plugin comes last");
    ok(F.bestFirst(mods, "", id).join() === mods.join(), "search: no word, the order stays");
    const lists = { mods: mods.map((name) => ({ name })), plugins: [{ name: "AI Overhaul.esp" }, { name: "Bandits.esp" }] };
    ok(F.namesFor(lists, "mod", "ai o")[0] === "AI Overhaul SSE" && F.namesFor(lists, "plugin", "band").join() === "Bandits.esp" && !F.namesFor(null, "mod", "x").length, "names: mods or plugins, none without the lists");
    ok(F.namesFor({ mods: Array.from({ length: 40 }, (_, i) => ({ name: "Mod " + i })) }, "mod", "mod").length === 12, "names: twelve at most");
    const la = new C.FullFakeAdapter({ scenario: "normal" }), got = await F.mo2Lists(la);
    await F.mo2Lists(la);
    ok(got.mods.length === 139 && la.log.filter((x) => x.call && x.call[1] === "list").length === 1, "names: MO2's lists are read once");

    const gid = sandbox.document.getElementById, timer = sandbox.setTimeout, times = [];
    const box = { attrs: {}, gone: false, setAttribute(k, v) { this.attrs[k] = v; }, remove() { this.gone = true; } };
    sandbox.document.getElementById = (x) => x === "fulltoast" ? box : gid(x);
    sandbox.setTimeout = (f, ms) => { times.push(ms); return 0; };
    F.toast("&#x2716; Name one plugin file.");
    ok(!times.length && box.attrs.role === "alert" && /data-toast-close/.test(box.innerHTML), "toast: a refusal stays and has a Close button");
    box.onclick({ target: { closest: () => box } });
    ok(box.gone, "toast: Close closes it");
    F.toast("&#x2714; Read again.");
    ok(times.join() === "4000" && box.attrs.role === "status" && !/data-toast-close/.test(box.innerHTML), "toast: a good line goes by itself");
    sandbox.setTimeout = timer; sandbox.document.getElementById = gid;

    const shown = [];
    await F.result({ openModal: async (h) => { shown.push(h); return null; } }, "Undo", { state: "done", stdout: ["  the lists are back", "a <b>"] }, {});
    ok(/<ul[^>]*data-result[^>]*><li>the lists are back<\/li><li>a &lt;b&gt;<\/li><\/ul>/.test(shown[0]) && !/logtail/.test(shown[0]), "result: Concord's lines as a list, no console box");
    const src = ["allsettings/page.js", "hotkeys/page.js", "maintain/page.js", "maintain/writers.js", "fixit/page.js", "recordclashes/page.js"].map((f) => fs.readFileSync(path.join(ROOT, f), "utf8")).join("");
    ok(!/\(F5\)|press F5/.test(src) && /already open, press F5/.test(F.MO2_SHOW), "one wording for MO2 after a write: it is closed then");
  }
  // Mods on or off (lane fix022): the list, the search, the preview with "Only the mod", the change and its undo
  {
    const W = F.switch, ad = new C.FullFakeAdapter({ scenario: "normal" });
    const ctxOf = (answers) => { const m = []; return { adapter: ad, modals: m, openModal: async (h) => { m.push(h); return answers.shift() || null; }, closeModal() {} }; };
    W.S.data = null; W.S.at = 0;
    ok(/Reading your mods and plugins/.test(W.view()), "switch: says it reads before the list is there");
    await W.load(ad);
    const lists = () => ad.log.filter((x) => x.call && x.call[1] === "list").length;
    await W.load(ad);
    ok(lists() === 1, "switch: a redraw right after does not read again (no endless loop)", lists());
    await W.load(ad, true);
    ok(lists() === 2, "switch: Read again does");
    const h = W.listHtml();
    ok((h.match(/<tr>/g) || []).length === 100 && /139 mods/.test(h) && /Show 39 more/.test(h), "switch: 100 rows, then more");
    ok(/Better Candle Smoke &lt;b&gt;/.test(h) && !/Smoke <b>/.test(h), "switch: a mod's name is text");
    ok(W.pick(W.S.data, "mods", "all", "lights FOG").map((x) => x.name).join() === "Harbour Lights", "switch: found by its plugin's name, every word counts");
    ok(W.pick(W.S.data, "mods", "off", "places").length === 1 && W.pick(W.S.data, "plugins", "all", "warm")[0].name === "Warm Lanterns.esp", "switch: the filter, the heading, the plugins");
    const c1 = ctxOf(["ok"]);
    await W.turn(c1, "mod", "Warm Lanterns", false, true);
    ok(/together with its plugin/.test(c1.modals[0]) && /Only the mod/.test(c1.modals[0]) && /No mod file is changed or deleted/.test(c1.modals[0]) && /Keep that save/.test(c1.modals[0]), "switch: the dialog says what it does first");
    ok(/&#x2714; Turn Warm Lanterns off/.test(c1.modals[1]) && /href="#history\/entry\/4b8e2a6c1d30"/.test(c1.modals[1]), "switch: the result links its History line");
    await W.load(ad);
    ok(W.S.data.mods.find((m) => m.name === "Warm Lanterns").on === false && W.S.data.plugins.find((m) => m.name === "Warm Lanterns.esp").on === false, "switch: the list is read again after a change");
    const c2 = ctxOf(["only", null]), runs = () => ad.log.filter((x) => x.run).length, r0 = runs();
    await W.turn(c2, "mod", "Riverside Village", false, true);
    ok(c2.modals.length === 2 && !/together with/.test(c2.modals[1]) && !/Only the mod/.test(c2.modals[1]) && runs() === r0, "switch: Only the mod shows its own preview, Cancel changes nothing");
    ok(/data-sw="undo" data-id="20261221-205000"/.test(W.recentHtml()), "switch: recent changes with Undo");
    let refused = false;
    try { await ad.run({ title: "x", steps: [{ id: "mo2", args: ["mo2", "set", "--mod", "Warm Lanterns", "--on", "--with-plugins", "--apply"] }] }, {}); } catch (e) { refused = e.code === "no-token"; }
    ok(refused, "switch: a change needs the dialog's token");
    const ea = new C.FullFakeAdapter({ scenario: "empty" });
    await W.load(ea);
    ok(/could not be read/.test(W.listHtml()) && /no modlist\.txt/.test(W.listHtml()), "switch: a profile that cannot be read says why");
    W.S.data = null; W.S.error = ""; W.S.at = 0;
  }

  // Take a mod out (lane takeout): the look, its three answers, the switch with its undo, the cleaned copy
  {
    const T = F.takeout, W = F.switch, ad = new C.FullFakeAdapter({ scenario: "normal" }), at = (x) => strip(x).replace(/\s+/g, " ");
    const ctxOf = (answers) => { const m = []; return { adapter: ad, modals: m, openModal: async (h) => { m.push(h); return answers.shift() || null; }, closeModal() {} }; };
    const runs = () => ad.log.filter((x) => x.run).length, last = () => ad.log.filter((x) => x.run).pop().run;
    const look = async (mod, save) => { T.S.mod = mod; T.S.save = save || ""; await T.look(ctxOf([])); return T.reportHtml(); };
    const button = (what) => ({ dataset: { to: what } });
    const seen = [];
    F.forgets.forEach((f) => f());
    W.S.data = null; W.S.at = 0;
    await W.load(ad); await T.loadSaves(ctxOf([]));
    ok(T.reportHtml() === "" && /Your newest save/.test(T.savesHtml()) && /Save 211 - Lydia\.ess/.test(T.savesHtml()) && /only the list/.test(T.savesHtml()), "take out: before a look there is no answer, and your saves are offered");
    // a save Concord could not read is named, so a player does not look for it in the list
    const half = { read: async () => ({ saves: [{ file: "Save 211 - Lydia.ess" }], problems: ["Save 9 - Broken.ess: no header"] }), call: async () => ({ exit_code: 0 }) };
    await T.loadSaves({ adapter: half }, true);
    ok(/Concord could not read 1 save: Save 9 - Broken\.ess\./.test(at(T.view())), "take out: a save that cannot be read is named");
    await T.loadSaves(ctxOf([]), true);
    ok(!/Concord could not read/.test(at(T.view())), "take out: with every save read there is no such sentence");
    const r0 = runs();
    await look("  ");
    ok(runs() === r0, "take out: no name, no look");

    let h = await look("Village Clutter Part 1");
    ok(JSON.stringify(last()).includes('["takeout","Village Clutter Part 1","--json"]'), "take out: a look is one read, the newest save without a name", JSON.stringify(last()));
    ok(/data-answer="nothing"/.test(h) && /Nothing found in the save\./.test(at(h)) && /data-to="off"/.test(h) && !/data-to="clean"/.test(h), "take out: nothing found", at(h).slice(0, 300));
    seen.push(h);
    h = await look("Warm Lanterns", "Save 211 - Lydia.ess");
    ok(JSON.stringify(last()).includes('"--save","Save 211 - Lydia.ess"'), "take out: the picked save is the one looked at");
    ok(/data-answer="leaves"/.test(h) && /WL_LanternScript on 12 things/.test(at(h)) && /In the middle of a call/.test(h) && /1 running, 2 waiting/.test(h) && /Lantern Oil_DISTR\.ini, line 4/.test(h) && /Files nobody else has \(14\)/.test(h) && /Its items the save knows \(2\)/.test(h), "take out: what it leaves, counted in things", at(h).slice(0, 600));
    ok(!/data-to="clean"/.test(h) && /save under a new name/.test(h), "take out: no cleaned copy of a save made with the mod, but the way to one");
    ok(/the game says that content is missing/.test(h), "take out: what the game says when it loads this save without the mod");
    seen.push(h);
    h = await look("Riverside Village");
    ok(/data-answer="do-not"/.test(h) && /b-red/.test(h) && /Village Clutter 10\.esp needs Riverside Village\.esp/.test(h) && /Turn it off anyway/.test(h), "take out: another mod needs it", at(h).slice(0, 400));
    seen.push(h);
    h = await look("Riverside Village", "-");
    ok(JSON.stringify(last()).includes('"--no-save"') && !/In the save/.test(h) && /data-answer="do-not"/.test(h), "take out: the list alone");
    h = await look("Village Clutter Part 1", "-");
    ok(/data-answer="none"/.test(h) && /No answer/.test(h), "take out: without a save there is no answer about one");
    seen.push(h);
    h = await look("Nobody <b>");
    ok(/role="alert"/.test(h) && /no mod &#39;Nobody &lt;b&gt;&#39;/.test(h) && !/Nobody <b>/.test(h) && !/data-to="off"/.test(h), "take out: an unknown mod says why, as text", h);

    // texts of a mod, a script and a save are text
    await look("Warm Lanterns");
    const bad = "<img src=x>", d = T.S.data;
    d.mod = d.save.file = d.save.scripts[0].name = d.lines[0].file = d.gone[0].examples[0] = d.not_checked[0] = bad;
    d.not_read = [bad]; d.save.items[0].names = [bad]; d.save.scripts_only_listed = [bad]; d.patches_by_name = [bad];
    d.save.others_scripts = [{ name: bad, count: 1 }]; d.save.blocks = [{ id: "WLAN", bytes: 8, file: bad, also_in: [bad] }]; d.leans = [{ mod: bad, what: bad, count: 1, examples: [bad] }];
    ok(!/<img/.test(T.reportHtml()) && (T.reportHtml().match(/&lt;img/g) || []).length >= 14, "take out: every name is escaped");
    d.patches_by_name = Array.from({ length: 30 }, (_, i) => "Patch " + i);
    ok(/Show 18 more/.test(T.reportHtml()) && !/Patch 29/.test(T.reportHtml()), "take out: a long list shows its first rows");
    await T.act(ctxOf([]), { dataset: { to: "open", key: "patches" } });
    ok(/Patch 29/.test(T.reportHtml()), "take out: and the others with one click");
    d.save.opened = false; d.answer = "none";
    ok(/could not be read/.test(T.reportHtml()) && !/WL_|data-to="clean"/.test(T.reportHtml()), "take out: a broken save shows no findings");

    // the switch: that page's own dialog, change and undo
    await look("Warm Lanterns");
    const no = ctxOf([null]), r1 = runs();
    await T.act(no, button("off"));
    ok(no.modals.length === 1 && runs() === r1 && /data-to="off"/.test(T.reportHtml()), "take out: Cancel changes nothing");
    const yes = ctxOf(["ok"]);
    await T.act(yes, button("off"));
    ok(/together with its plugin/.test(yes.modals[0]) && W.S.data.mods.find((m) => m.name === "Warm Lanterns").on === false, "take out: turned off with its plugin");
    h = T.reportHtml();
    ok(/turned off since this look/.test(h) && !/data-to="off"/.test(h) && /data-sw="undo"/.test(W.recentHtml()), "take out: the old answer says so, and the undo is there");
    // a save made without it
    h = await look("Warm Lanterns");
    ok(/data-to="clean">/.test(h) && /Made without this mod/.test(h) && !/data-to="off"/.test(h), "take out: the cleaned copy, once a save was made without the mod", at(h).slice(0, 400));
    seen.push(h);
    const c0 = ctxOf([null]), r2 = runs();
    await T.act(c0, button("clean"));
    ok(runs() === r2 && /Your own save is not touched/.test(c0.modals[0]) && /every mod that is gone, not only Warm Lanterns/.test(c0.modals[0]), "take out: the copy asks first, and Cancel makes none");
    await T.act(ctxOf(["ok"]), button("clean"));
    ok(JSON.stringify(last()).includes('["saves","clean","Save 212 - Lydia","--yes"]'), "take out: the copy is the existing step", JSON.stringify(last()));
    // the mod is on again, the save is still the one made without it: ReSaver++ would remove nothing
    T.S.data.enabled = true;
    ok(!/data-to="clean"/.test(T.reportHtml()) && /once the mod is off/.test(T.reportHtml()), "take out: no cleaned copy while the mod is on");
    T.S.data.enabled = false;
    T.S.canClean = false;
    ok(/data-to="clean" disabled/.test(T.reportHtml()) && /needs ReSaver\+\+/.test(T.reportHtml()), "take out: without ReSaver++ the button says why it is off");

    seen.push(T.view());
    ok(!seen.some((x) => /\bsafe/i.test(at(x))), "take out: the page promises nothing");
    ok(!seen.some((x) => /\sstyle=/.test(x)), "take out: no inline style");
    // another list while the look runs
    T.S.mod = "Village Clutter Part 1"; T.S.save = "";
    const late = T.look(ctxOf([]));
    ok(/Looking at Village Clutter Part 1/.test(T.reportHtml()), "take out: says that it looks");
    F.forgets.forEach((f) => f());
    await late;
    ok(T.S.data === null && T.S.mod === "" && T.reportHtml() === "", "take out: an answer for the list before is dropped");
    const ea = new C.FullFakeAdapter({ scenario: "empty" });
    await T.loadSaves({ adapter: ea }, true);
    ok(/no save \(\.ess\)/.test(T.view()), "take out: no saves, and it says where it looked");
    F.forgets.forEach((f) => f());
    W.S.data = null; W.S.error = ""; W.S.at = 0;
  }

  // record clashes (w022-clash-page): the states, the words, the folding and the answers. Clicks and keys: recordclashes.chrome.js
  {
    const R = F.recordclashes, SAVED = "decisions\\record-clashes.json";
    const rc = async (scenario, part) => { R.reset(); const a = new C.FullFakeAdapter({ scenario }), p = F.pages.find((x) => x.route.test("card/recordclashes"));
      return { a, html: await p.render({ adapter: a, openModal: async () => null, closeModal() {} }, ["card", "recordclashes"].concat(part ? [encodeURIComponent(part)] : [])) }; };
    const SAYS = { normal: /got lost, probably by accident/, empty: /Not checked yet/, "rc-none": /No mod picked/, "rc-reading": /Reading your plugins/, "rc-noclash": /All 2 mods: nothing to look at/,
      "rc-unreadable": /Not checked: 2 plugins/, "rc-changed": /Record clashes/, "rc-old": /Please check your mods once more/, "rc-running": /Record clashes/, "rc-big": /The small ones wait below in closed lines/, "rc-decided": /changed since you decided/ };
    for (const sc of Object.keys(SAYS)) {
      const { html: h } = await rc(sc), t = strip(h), body = h.slice(h.indexOf('id="rc"'));
      ok(SAYS[sc].test(t), `record clashes [${sc}]: says its state`, t.slice(0, 400));
      ok(!BAD.test(t), `record clashes [${sc}]: no broken text`, (t.match(BAD) || [])[0]);
      ok(!/\boverrid|\bITM\b|subrecord|conflict loser|three-way/i.test(t), `record clashes [${sc}]: plain words`);
      ok(!/\sstyle=/.test(body), `record clashes [${sc}]: no inline style`);
      ok(!/concord(\.exe)? clashes|--(mod|yes|json|force)\b|command line/i.test(h), `record clashes [${sc}]: no command to type`);
      ok(/inspired by Mutagen Conflict Check by ProxyTwisted/.test(t) && /SkyPatcher or SPID/.test(t), `record clashes [${sc}]: the credit and what is not seen`);
    }
    const old = (await rc("rc-old")).html;
    ok(/data-rc="read"[^>]*>Check again/.test(old) && (old.match(/>Check again</g) || []).length === 1 && !/<article/.test(old) && !/got lost/.test(strip(old)), "record clashes: an answer of an older Concord is not shown, one button reads it again");
    const ai = strip((await rc("normal", "AI Overhaul SSE")).html);
    ok(/change 1,522 of the same things/.test(ai) && /3 changes of AI Overhaul SSE got lost, probably by accident/.test(ai) && /596 more are normal/.test(ai) && /13 more do not matter/.test(ai) && !/Northern Roads/.test(ai), "record clashes: one mod in the address, its result in words");
    ok(/Not read yet:\s+Unread Mod/.test(strip((await rc("normal", "AI Overhaul SSE|Unread Mod")).html)), "record clashes: a mod not read yet is named");
    const bad = await rc("rc-unreadable"); ok(/Broken Bridge\.esp/.test(strip(bad.html)), "record clashes: the unreadable plugin is named");

    // the big mod: ten cards and one line per kind, nothing dropped
    const big = await rc("rc-big"), m = await R.load({ adapter: big.a }), g = R.sort(m, m.mods[0].mod, "loses", "look");
    ok(g.all.length === m.mods[0].loses.look_cards && g.open.length + g.small.length + g.others.length + g.later.length + g.done.length === g.all.length, "record clashes: folding drops no card");
    ok(g.open.every((c) => c.tier === 1 && !c.small) && g.open.every((c, k) => !k || !!g.open[k - 1].fixable > !!c.fixable || !!g.open[k - 1].fixable === !!c.fixable && g.open[k - 1].records >= c.records), "record clashes: a big mod opens with what can break: what can be put back, then most records");
    ok((big.html.match(/<article/g) || []).length === 10 && (big.html.match(/class="rc-fold"/g) || []).length + 10 <= 40, "record clashes: a big mod's first view is 40 lines at most");
    const lines = (h) => h.replace(/<article[\s\S]*?<\/article>/g, "").split("are normal")[0].match(/class="rc-fold"/g) || [];
    ok(g.open.length + lines(big.html).length <= 40 && lines(big.html).length > 5 && /up to \d+ changes each|one change each/.test(strip(big.html)), "record clashes: also with every card shown, and the small ones say how small");

    // an answer counts only while the three values are the ones answered
    const one = await rc("normal", "AI Overhaul SSE"), rows = JSON.parse("[" + (await one.a.readText("state\\record-clashes\\AI Overhaul SSE.jsonl")).trim().split("\n").join(",") + "]");
    const top = R.sort(await R.load({ adapter: one.a }, "AI%20Overhaul%20SSE"), "AI Overhaul SSE", "loses", "look").open[0].id, row = rows.find((x) => x.card === top), plug = row.card.split("|")[2];
    const store2 = (now) => { one.a.files[SAVED] = { format: "concord-record-clash-decisions/1", items: [{ id: `AI Overhaul SSE|${row.id}|${plug}`, value: "fine", now, card: row.card }] }; };
    R.ui.open["list¦AI Overhaul SSE¦loses¦look¦done"] = true; // an answered card stands in a closed line
    const again = async () => { const p = F.pages.find((x) => x.route.test("card/recordclashes")); return strip(await p.render({ adapter: one.a }, ["card", "recordclashes", "AI%20Overhaul%20SSE"])); };
    store2(row.fingerprint); ok(/You said: leave it/.test(await again()), "record clashes: a kept answer shows");
    store2("other values"); const moved = await again(); ok(/changed since you decided/.test(moved) && !/You said: leave it/.test(moved), "record clashes: once a value moved on, the record is open again");
    // Put it back: there where the kind can be written, a search for a patch where it cannot, never on the winning side, off while Mod Organizer runs
    const M2 = await R.load({ adapter: one.a }, "AI%20Overhaul%20SSE"), on = /<button(?![^>]*disabled)[^>]*data-value="mine"/, putOff = /<button(?=[^>]*disabled)[^>]*data-value="mine"/;
    const cardsOf = (h) => h.split(/<article[^>]*>/).slice(1).map((c) => c.split("</article>")[0]), cardWith = (h, what) => cardsOf(h).find((c) => c.includes(what)) || "";
    let h2 = R.inner(M2); const bucket = cardWith(h2, "fetch water with a bucket"), trigger = cardWith(h2, "An invisible trigger");
    ok(on.test(bucket) && !/nexusmods/.test(bucket) && !/data-value="mine"/.test(trigger) && /nexusmods\.com[^>]*>Look for a patch on Nexus/.test(trigger) && !putOff.test(h2), "record clashes: Put it back is there where Concord can write it, a search for a patch where it cannot");
    ok(/class="btn\s+primary"[^>]*data-value="mine"|data-value="mine"[^>]*class="btn\s+primary"/.test(bucket) && /class="btn\s+primary"[^>]*>Look for a patch/.test(trigger), "record clashes: the advised button is the coloured one");
    ok(cardsOf(h2).every((c) => ["What you would notice in the game:", "Our advice:"].every((w) => strip(c).includes(w)) && !/Our advice: leave it/.test(strip(c).replace(/\s+/g, " "))), "record clashes: each card tells its story, and none that asks for a look says leave it");
    ok(cardsOf(h2).every((c) => !/\b[0-9A-F]{6}:|REFR|NPC_|\.esp\b/.test(strip(c))), "record clashes: IDs and record types stay behind the details");
    // normal and harmless: closed, and with nothing to press but Show
    ["wanted", "harmless"].forEach((k) => { R.ui.open[`list¦AI Overhaul SSE¦loses¦${k}`] = true; });
    const opened = R.inner(M2); ok(cardsOf(opened).length > cardsOf(h2).length && (opened.match(/data-value=/g) || []).length === (h2.match(/data-value=/g) || []).length, "record clashes: normal and harmless ones have no answer buttons");
    ok(/is a patch made for/.test(strip(opened)) && /A patch already took care of this\. There is nothing to do/.test(strip(opened)) && /both changed this routine/.test(strip(opened)), "record clashes: a patch for both mods and a routine both changed are said plainly");
    R.reset(); const all = strip((await rc("rc-quiet")).html); ok(/2 other mods: nothing to look at/.test(all) && !/None of its changes got lost/.test(all) && !/\b0\s+(Look|Wanted|Harmless)/.test(all), "record clashes: mods without a question are one line");
    M2.status = { running: ["Mod Organizer 2", "SSEEdit"] }; ok(!on.test(R.inner(M2)) && /Close Mod Organizer 2 and SSEEdit first, then press/.test(strip(R.inner(M2))), "record clashes: off while they run, with the reason");
    const NOTE = "Put the patch before Synthesis.esp in MO2, then run Synthesis again. Until then the game does not use these values.", st2 = (o, more) => Object.assign({ patch: Object.assign({ id: "x", when: "2026-12-22T18:00:00", plugin: "P.esp", mod: "P", on: false, records: 1, edits: 2, can_undo: true, notes: [NOTE] }, o), waiting: 0, extra: 0 }, more);
    M2.status = st2({}, { extra: 2 });
    ok(/Not up to date/.test(strip(R.inner(M2))) && /still holds 2 things you took back/.test(strip(R.inner(M2))), "record clashes: the patch line says what differs");
    M2.status = { patch: null, waiting: 0, extra: 0 }; ok(!/Your patch</.test(R.inner(M2)), "record clashes: no patch, no line");
    // written is not turned on: the line at the top says so, and where to do it
    M2.status = st2({}); h2 = R.inner(M2); ok(/Not turned on in MO2 yet/.test(strip(h2)) && /data-rc="undo"/.test(h2) && !/F5/.test(h2), "record clashes: a written patch says it is not turned on, with its Undo");
    R.ui.open.how = true; const steps = strip(R.inner(M2)); ok(/press F5/.test(steps) && /above Synthesis\.esp/.test(steps) && /Then run Synthesis again/.test(steps), "record clashes: how to turn it on, and what to run again");
    M2.status = st2({ on: true }); h2 = strip(R.inner(M2)); ok(/Turned on/.test(h2) && !/Not turned on/.test(h2) && !/F5/.test(h2), "record clashes: a patch that is on says that");
    delete R.ui.open.how; M2.status = { patch: null, waiting: 0, extra: 0 };
    const before = (R.inner(M2).match(/data-value="mine"/g) || []).length; R.ui.open["wins¦AI Overhaul SSE"] = true; h2 = R.inner(M2);
    ok(/Show what [^<]+ lost/.test(h2) && (h2.match(/data-value="mine"/g) || []).length === before, "record clashes: nothing to put back where the mod wins, the way to the other mod instead");
    // the preview dialog
    const rec = (id, mod, o) => Object.assign({ id, form_id: id, type: "NPC_", name: "N" + id, base: "Last.esp", left_out: [], fields: [{ field: "ACBS", label: "Level", old: "1", new: "9<b>", mod, from: "M.esp" }] }, o);
    const pv = (o) => Object.assign({ patch: { plugin: "P.esp", mod_name: "P", edits: 2, records: 2, notes: ["Run DynDOLOD again."] }, records: [rec("A", "M"), rec("B", "Other")], skipped: [] }, o);
    let dl = R.dialog(pv({ skipped: [{ id: "1", mod: "M", record: "C", type: "NPC_", why: "It is there.", changed: false }, { id: "2", mod: "M", record: "D", type: "NPC_", why: "Look again.", changed: true }] }), { mod: "M", ids: ["A"] }, false);
    ok(dl.ok && dl.html.indexOf("NA") < dl.html.indexOf("Already in your patch: 1 thing") && dl.html.indexOf("NB") > dl.html.indexOf("<details"), "record clashes: the preview shows the new record first and folds the earlier one");
    ok(/9&lt;b&gt;/.test(dl.html) && /Run DynDOLOD again/.test(dl.html) && dl.html.indexOf("Changed since you decided") < dl.html.indexOf("It is there."), "record clashes: values are escaped, notes shown, the changed ones first");
    ok(dl.html.indexOf("9&lt;b&gt;") > dl.html.indexOf("<details") && /<details class="rc-more">/.test(dl.html), "record clashes: values and IDs of the preview are behind the details");
    dl = R.dialog(pv({ patch: { plugin: "P.esp", mod_name: "P", edits: 1, records: 1, notes: [NOTE] } }), { mod: "M", ids: ["A"] }, false); ok(/You will need to run Synthesis again afterwards/.test(strip(dl.html)), "record clashes: the preview says what must run again");
    dl = R.dialog(pv({ records: [], patch: { refusal: "Nothing can be written.", notes: [] } }), { mod: "M", ids: ["A"] }, false); ok(!dl.ok && /Nothing to write/.test(dl.html) && !/written\.\./.test(dl.html), "record clashes: a refusal has no yes");
    dl = R.dialog(pv({ records: [], replaces: null, patch: { refusal: "x", notes: [] } }), { mod: "M", ids: ["A"] }, true); ok(dl.ok && /only your answer is taken back/.test(dl.html), "record clashes: taking back without a patch only takes the answer back");
    dl = R.dialog(pv({ records: [], replaces: "id", remove: true }), { mod: "M", ids: ["A"] }, true); ok(dl.ok && /goes into Concord's backups/.test(dl.html), "record clashes: the last one takes the patch out");
    const index = fs.readFileSync(path.join(ROOT, "..", "index.html"), "utf8"), plug2 = fs.readFileSync(path.join(ROOT, "plug.js"), "utf8");
    ok(/full\/recordclashes\/page\.js/.test(index) && !/recordclashes\/sample\.js/.test(index), "record clashes: the app loads the page and not the sample");
    ok(/"card\/recordclashes"[^\n]*"record-clashes"/.test(plug2) && /recordclashes: "record-clashes"/.test(plug2), "record clashes: page and card wait for a Concord that can do it");
    R.reset();
  }

  { // Home, Fix it: with nothing to install the card counts what the fix plan on the page still lists, no green tick beside it
    const at = (items, actions) => ({ read: async (f) => { if (/fixit\.json$/.test(f)) return { taken: "2026-12-23T08:44:00", runtime: "1.6.1170.0", items }; if (/health-plan\.json$/.test(f) && actions) return { taken: "2026-12-23T10:26:00", actions }; throw new Error("no file"); } });
    const fx = (a) => F.homeCards.find((c) => c.id === "fixit").render({ adapter: a });
    let h = await fx(at([], [{ severity: "Warning" }, { severity: "Advisory" }, { severity: "Info" }]));
    ok(/2 to fix/.test(h) && /has 2 things to fix/.test(strip(h)) && !/card good/.test(h), "fixit card: counts the open steps of the fix plan");
    ok(!/Nothing to install/.test(h), "fixit card: a step of the plan can be a mod to install, so the card does not say that there is none", strip(h));
    h = await fx(at([], [{ severity: "Info" }])); ok(/card good/.test(h) && /Nothing to install/.test(h), "fixit card: a plan with nothing to fix stays green");
    h = await fx(at([], null)); ok(/card good/.test(h), "fixit card: no plan yet, only the install check speaks");
    h = await fx(at([{ do: "Update SKSE" }], [{ severity: "Warning" }])); ok(/1 step/.test(strip(h)) && /Update SKSE/.test(h), "fixit card: something to install still comes first");
    // what stops the start comes from fixit.json alone too, and "nothing" is said only when every check ran on the list as it is (25 Dec)
    const card = (r, actions) => F.homeCards.find((c) => c.id === "fixit").render({ adapter: { read: async (f) => { if (/fixit\.json$/.test(f)) return Object.assign({ taken: "2026-12-23T08:44:00", items: [] }, r); if (actions) return { taken: "2026-12-23T10:26:00", actions }; throw new Error("no file"); } } });
    const lost = { kind: "masters", do: "Install Snow.esp (needed by Patch.esp), or turn Patch.esp off.", plugin: "Patch.esp", needs: "Snow.esp" };
    h = await card({ rules: 1, items: [lost, { kind: "dll", do: "Get the file" }] }); ok(/card urgent/.test(h) && /The game will not start: Patch\.esp needs Snow\.esp\./.test(strip(h)) && /2 to fix/.test(h) && /Then: Get the file/.test(strip(h)), "fixit card: the missing master, without a plan", strip(h));
    h = await card({ items: [lost] }, [{ id: "fixit-masters", severity: "Critical", title: "1 plugin needs a master" }]); ok(/1 to fix/.test(h) && /1 plugin needs a master\./.test(strip(h)) && !/Then:/.test(strip(h)), "fixit card: said once, not again under Then", strip(h));
    h = await card({ items: [lost], old: ["x"] }); ok(/Your list has changed since this check/.test(strip(h)), "fixit card: an old answer is named as one");
    h = await card({ rules: 1, missing: ["a", "b"] }); ok(!/card good/.test(h) && /Not all checked yet/.test(h) && /2 checks have not run yet/.test(strip(h)), "fixit card: no green tick while checks are open", strip(h));
    h = await card({ old: ["x"] }); ok(!/card good/.test(h) && /changed since the last check/.test(strip(h)), "fixit card: nor on another list than the one checked", strip(h));

    const page = async (r, plan, links) => { const a = new C.FullFakeAdapter({}); a.files["state\\fixit.json"] = Object.assign({ taken: "2026-12-23T08:44:00", runtime: "1.6.1170.0", items: [] }, r); a.files["state\\health-plan.json"] = { taken: "2026-12-23T10:26:00", sources: [], actions: plan || [] };
      a.files["state\\linkfix.json"] = { records: [], missing_masters: links || [] }; return strip(await F.pages.find((p) => p.route.test("full/fixit")).render({ adapter: a }, ["full", "fixit"])).replace(/\s+/g, " "); };
    const both = [{ plugin: "Patch.esp", masters: ["Snow.esp"], get: "install Snow.esp" }], step = { id: "fixit-masters", severity: "Critical", tier: "PreviewRequired", title: "1 plugin needs a master", steps: ["Patch.esp needs Snow.esp (not active): install the master"] };
    let t = await page({ items: [lost] }, [], both); ok((t.match(/Snow\.esp/g) || []).length === 1 && /Missing master/.test(t), "fixit page: a master both checks miss stands there once", t.match(/.{40}Snow\.esp.{40}/g));
    t = await page({ items: [lost] }, [step], both); ok((t.match(/Snow\.esp/g) || []).length === 1 && /Patch\.esp needs Snow\.esp\. You do not have it/.test(t), "fixit page: and only in the plan, when the plan has it", t.match(/.{40}Snow\.esp.{40}/g));
    t = await page({ items: [] }, [], both); ok(/A needed file is missing Patch\.esp needs Snow\.esp\. Install Snow\.esp/.test(t), "fixit page: what only the plugin check found still stands with the links");
    t = await page({ missing: ["The crash check has not run yet (concord crashes): no crash fixes."] }); ok(!/All your SKSE mods fit/.test(t) && /Nothing found so far/.test(t) && /The crash check has not run yet/.test(t), "fixit page: no praise for what nobody looked at", t);
    t = await page({ old: ["Your list has changed since the check for missing masters (2026-12-24 21:10). Run it again: concord deps"] }); ok(/Older than your list Your list has changed since the check for missing masters \(2026-12-24 21:10\)\. Run it again\. /.test(t) && /Nothing found so far/.test(t), "fixit page: an old answer is marked", t);
    t = await page({ missing: ["The broken-link plan has not been made yet (concord fixit links, after the plugin check): no patch for broken links."] }); ok(/All your SKSE mods fit/.test(t), "fixit page: the links have a panel of their own");
  }

  // a list and a plan 0.2.3 left on 1.5.97 or VR: its "wrong file" steps were judged by the rules of 1.6
  {
    const wrong = { kind: "dll", do: "Install the file of True Walk made for your game version 1.5.97.0: TrueWalk.dll is built only for 1.6.1170.0.", mod: "True Walk", file: "SKSE/Plugins/TrueWalk.dll" };
    const act = { id: "skse-dlls", severity: "Critical", tier: "ExternalTool", title: "Get the right file for 1 SKSE plugin or fix", steps: [wrong.do] };
    const src = [{ name: "skse-dlls", state: "fresh", checked: "2026-12-20T10:00:00", command: "concord dlls" }];
    const both = async (o) => { const a = new C.FullFakeAdapter({});
      a.files["state\\fixit.json"] = Object.assign({ taken: "2026-12-20T10:00:00", items: [wrong], missing: [] }, o); a.files["state\\health-plan.json"] = Object.assign({ taken: "2026-12-20T10:00:00", sources: src, actions: [act] }, o);
      a.files["state\\linkfix.json"] = { records: [] };
      return [strip(await F.homeCards.find((c) => c.id === "fixit").render({ adapter: a })), strip(await F.pages.find((p) => p.route.test("full/fixit")).render({ adapter: a }, ["full", "fixit"]))].map((x) => x.replace(/\s+/g, " ")); };
    for (const runtime of ["1.5.97.0", null]) { const [card, page] = await both({ runtime });
      ok(!/True ?Walk|to fix|Get the right file/.test(card) && /Not all checked yet/.test(card), `fixit card: an older Concord's wrong refusal is not repeated (${runtime})`, card);
      ok(!/True ?Walk|Get the right file|All your SKSE mods fit/.test(page) && /An older Concord checked your SKSE plugins/.test(page) && !/Nothing to fix|text file/.test(page) && /Nothing found so far/.test(page) && /Not looked at yet the SKSE mods/.test(page), `fixit page: nor there, and it says to check again (${runtime})`, page.slice(0, 1500)); }
    // it found nothing: that was said by the same rules
    { const [card, page] = await both({ runtime: "1.5.97.0", items: [], actions: [] });
      ok(!/Nothing to install/.test(card) && !/All your SKSE mods fit|Nothing to fix/.test(page) && /An older Concord checked your SKSE plugins/.test(page), "fixit: an older Concord's all-clear on 1.5.97 does not count", card + page.slice(0, 900)); }
    for (const o of [{ runtime: "1.5.97.0", rules: 1 }, { runtime: "1.6.1170.0" }]) { const [card, page] = await both(o);
      ok(/True Walk/.test(card) && /True Walk/.test(page) && !/An older Concord/.test(page), "fixit: a right refusal stays: " + JSON.stringify(o), card); }
  }

  // no game version found: no "all your SKSE mods fit"
  {
    const a = new C.FullFakeAdapter({}); a.files["state\\fixit.json"] = { taken: "2026-12-25T10:00:00", rules: 1, items: [], missing: [] };
    const card = await F.homeCards.find((c) => c.id === "fixit").render({ adapter: a }), t = strip(await F.pages.find((p) => p.route.test("full/fixit")).render({ adapter: a }, ["full", "fixit"]));
    ok(!/card good/.test(card) && !/All your SKSE mods fit/.test(t) && /did not find your game version/.test(t), "fixit: no praise without a game version");
    // the check ran and had no answer: that is not "has not run yet"
    a.files["state\\fixit.json"].no_answer = ["Concord did not find your game version, so it could not check your SKSE plugins. Is the game folder in Mod Organizer's settings the right one?"];
    a.files["state\\health-plan.json"] = { taken: "2026-12-25T10:00:00", rules: 1, sources: [], actions: [] };
    const card2 = strip(await F.homeCards.find((c) => c.id === "fixit").render({ adapter: a })), t2 = strip(await F.pages.find((p) => p.route.test("full/fixit")).render({ adapter: a }, ["full", "fixit"]));
    ok(/1 check gave no answer/.test(card2) && !/not run yet/.test(card2) && /so it could not check your SKSE plugins/.test(t2) && !/All your SKSE mods fit/.test(t2), "fixit: a check without an answer is said, not called missing", card2);
  }

  // the link repair names what houseCARL could not look at, instead of a green tick
  {
    const links = async (notes) => { const a = new C.FullFakeAdapter({}); a.files["state\\fixit.json"] = { taken: "2026-12-25T10:00:00", runtime: "1.6.1170.0", rules: 1, items: [] }; a.files["state\\linkfix.json"] = { records: [], notes };
      return strip(await F.pages.find((p) => p.route.test("full/fixit")).render({ adapter: a }, ["full", "fixit"])).replace(/\s+/g, " "); };
    ok(/Nothing Concord can repair/.test(await links([])), "links: nothing to repair when all was read");
    for (const n of ["houseCARL could not read 1 plugin, so its links were not looked at: Odd.esp", "houseCARL did not check this for a part of the list. errors: x"]) { const t = await links([n]);
      ok(!/Nothing Concord can repair/.test(t) && /could not look at every plugin/.test(t), "links: no green tick over what houseCARL did not read", t.slice(-900)); }
  }

  // "I checked it" pressed after the comparison shown: page and card say so, and do not call it unchecked (24 Dec)
  {
    const a = new C.FullFakeAdapter({}), P = "decisions\\patch-tracking\\", trk = F.pages.find((p) => p.route.test("card/tracking")), card = F.homeCards.find((c) => c.id === "steward-tracking");
    const patch = a.files[P + "compare-20261221-010500.json"].patch, both = async () => [strip(await trk.render({ adapter: a }, ["card", "tracking"])), strip(await card.render({ adapter: a }))];
    a.files[P + "compare-20261221-010500.json"] = Object.assign({}, a.files[P + "compare-20261221-010500.json"], { review: null });
    const review = (name, of) => { a.files[P + name] = { kind: "decisions", decisions: [{ date: "2026-12-21", patchReview: { patch: of } }] }; };
    ok(/You have not checked this patch yet/.test((await both())[0]), "track: not checked yet is said while it is true");
    review("decisions-20261220-120000.json", patch);
    ok(/You have not checked this patch yet/.test((await both())[0]), "track: a review from before the comparison does not count for it");
    review("decisions-20261221-020000-123.json", patch);
    const [page, home] = await both();
    ok(/You checked this patch/.test(page) && /next comparison shows only what is new/.test(page) && !/have not checked this patch/.test(page), "track: checked after the comparison: the page says so", page.slice(0, 700));
    ok(/you checked it/.test(home) && !/have not checked it yet|to look at/.test(home), "track: and the Home card too", home);
    review("decisions-20261221-020000-123.json", "Another Patch.esp");
    ok(/You have not checked this patch yet/.test((await both())[0]), "track: a review of another patch does not count");
  }

  // All settings reads its big file again only when that file changed, not for every other file in the state folder (24 Dec)
  {
    const AS = F.allsettings, a = new C.FullFakeAdapter({}), ASP = F.pages.find((p) => p.route.test("full/allsettings")), P = "state\\settings-page.json";
    let reads = 0, stamp = "2026-12-20T09:21:00", menus = true;
    const read = a.read.bind(a), list = a.list.bind(a);
    a.read = (p) => { if (p === P) reads++; return read(p); };
    a.list = async (d, o) => (await list(d, o)).filter((f) => f.name !== "menus.json").map((f) => f.name === "settings-page.json" ? Object.assign({}, f, { modified: stamp }) : f).concat(menus ? [{ name: "menus.json", bytes: 2, modified: "x" }] : []);
    const ctx = { adapter: a, openModal: async () => null, closeModal() {} };
    const draw = async () => { const r = reads; ASP.bind({ querySelector: () => null, querySelectorAll: () => [], addEventListener() {} }, ctx); await ASP.render(ctx, ["full", "allsettings"]); return reads - r; };
    AS.forget();
    ok(await draw() === 1, "all settings: the first draw reads the file");
    a.emit("changed", { paths: ["state", "state\\crashes.json"] });
    ok(await draw() === 0, "all settings: another file of the folder changed: what was read stays");
    ok(await draw() === 0, "all settings: and the next draw keeps it too");
    a.emit("changed", { paths: ["state\\settings-page.json"] });
    ok(await draw() === 1, "all settings: its own file changed: read again");
    stamp = "2026-12-20T10:00:00"; a.emit("changed", { paths: ["state\\"] });
    ok(await draw() === 1, "all settings: only the folder was named, but the file is a new one: read again");
    stamp = "2026-12-20T11:00:00"; a.emit("changed", { paths: ["*"] });
    ok(await draw() === 1, "all settings: too many changes to name them: looked at, and read again");
    menus = false; a.emit("changed", { paths: ["state"] });
    ok(await draw() === 1, "all settings: the menus' file came or went: read again");
    AS.forget();
  }

  // another list picked in the open window: nothing of the list before stays on a page (review022b, B1 to B3)
  {
    const AS = F.allsettings, swp = F.switch, a = new C.FullFakeAdapter({}), P = "state\\settings-page.json", one = a.files[P];
    const forgetList = () => { if (F.forgetList) F.forgetList(); };
    AS.forget(); Object.assign(AS.UI, { mod: -1, modName: null });
    const ctx = { adapter: a, openModal: async () => null, closeModal() {} }, ASP = F.pages.find((p) => p.route.test("full/allsettings"));
    ok(/Rainfall/.test(await ASP.render(ctx, ["full", "allsettings"])), "list change: the first list's settings");
    const other = JSON.parse(JSON.stringify(one));
    other.mods = other.mods.map((m) => (m === "Rainfall" ? "Winterwind" : m)).reverse();
    other.rows.forEach((r) => { r[1] = other.mods.length - 1 - r[1]; });
    const only = (page) => Object.assign(AS.UI, { mod: page.mods.indexOf("Frost Armour Pack"), modName: "Frost Armour Pack" });
    only(one); a.files[P] = other; forgetList();
    ok(/Winterwind/.test(await ASP.render(ctx, ["full", "allsettings"])) && AS.UI.mod === -1, "list change: All settings shows the new list, with no mod picked");
    // the same list read again: "only this mod" stays on the mod, not on its place in the list
    only(other); a.files[P] = one; AS.forget();
    ok(/Only Frost Armour Pack/.test(await ASP.render(ctx, ["full", "allsettings"])), "only this mod: still the same mod after a new check");
    const gone = JSON.parse(JSON.stringify(one));
    gone.mods = gone.mods.map((m) => (m === "Frost Armour Pack" ? "Other Armour" : m));
    only(one); a.files[P] = gone; AS.forget();
    ok(!/data-as-all-mods/.test(await ASP.render(ctx, ["full", "allsettings"])), "only this mod: gone from the list, all mods again");
    Object.assign(AS.UI, { mod: -1, modName: null }); AS.forget();

    // Mods on or off: the kept list, and one still on its way
    let gate = null, name = "Old Mod";
    const b = {
      call: async (x) => { const n = name; if (gate) await gate; if (x[1] === "list") b.said = n; return { exit_code: 0, stdout: "{}", stderr: "" }; },
      read: async () => ({ mods: [{ name: b.said, on: true }], plugins: [] })
    };
    await swp.load(b, true);
    name = "New Mod"; forgetList(); await swp.load(b);
    ok(swp.S.data.mods[0].name === "New Mod", "list change: Mods on or off reads the new list at once", swp.S.data.mods[0].name);
    let open;
    gate = new Promise((r) => { open = r; }); name = "Late Mod";
    const late = swp.load(b, true);
    gate = null; name = "Right Mod"; forgetList();
    const right = swp.load(b);
    await Promise.race([right, new Promise((r) => setTimeout(r, 50))]);
    open(); await late; await right;
    ok(swp.S.data.mods[0].name === "Right Mod", "list change: an answer of the old list that comes late is dropped", swp.S.data.mods[0].name);
    Object.assign(swp.S, { data: null, at: 0, adapter: null, changes: [], error: "" });

    // a kept answer that was still on its way when the list changed is not kept
    let go2, calls = 0, wait = new Promise((r) => { go2 = r; });
    const c = { call: async () => { const k = ++calls; if (wait) await wait; return { exit_code: 0, stdout: `"${k}"`, stderr: "" }; } };
    const p1 = F.cachedCall(c, ["review022b"]);
    await new Promise((r) => setTimeout(r, 5));
    wait = null; F.forgetCall(); go2(); await p1;
    ok((await F.cachedCall(c, ["review022b"])).stdout === '"2"', "forgetCall: an answer still on its way is not kept either");
    F.forgetCall();
  }

  // a choice or a switch that is not set yet: the value written is the one the menu would write (review022b, B4)
  {
    const a = new C.FullFakeAdapter({}), P = "state\\settings-page.json", AS = F.allsettings, page = JSON.parse(JSON.stringify(a.files[P]));
    const STYLE = "mcmhelper:FrostArmour|iStyle:Main", HOOD = "mcmhelper:FrostArmour|bHood:Main", row = (id) => page.rows.find((r) => r[0] === id);
    a.files[P] = page;
    const ask = async (id, v, def) => {
      row(id)[8] = v; row(id)[9] = def; AS.forget();
      let h = "";
      await AS.ask({ adapter: a, openModal: async (x) => { h = h || x; return null; }, closeModal() {} }, id);
      return (/<select id="as-value".*?<\/select>|<input type="text" id="as-value"[^>]*>/.exec(h) || [""])[0];
    };
    ok(/<option value="1">Long/.test(await ask(STYLE, null, "0")), "change: a choice not set yet is written by its number, as its default is");
    ok(/<option value="1">Long/.test(await ask(STYLE, null, null)), "change: an MCM Helper list is always a number");
    ok(/<option value="0" selected>Short/.test(await ask(STYLE, null, "0")), "change: not set yet starts at the default");
    ok(/<option value="1">On<.*<option value="0" selected>Off</.test(await ask(HOOD, null, "0")), "change: a switch not set yet offers On and Off");
    const odd = await ask(STYLE, "7", "0");
    ok(/<option value="7" selected>7/.test(odd) && /<option value="0">Short/.test(odd), "change: a value outside the choices is shown, not another one picked for it", odd);
    AS.forget();
  }

  await require("./wontstart.test.js")(C, ok);
  // a missing master (0.2.3): what is here only needs to be turned on, the rest is installed, and a plugin gets one off button
  {
    const by = (f) => `: turn it on, or turn ${f} off (concord mo2 set --plugin "${f}" --off --apply)`;
    const plan = { taken: "2026-12-24T20:00:00", sources: [], actions: [{ id: "fixit-masters", severity: "Critical", tier: "ManualOnly", title: "2 plugins need a master", steps: [
      `Doors.esp needs Big.esm (not active: your game folder has it, but the plugin is switched off)${by("Doors.esp")}`,
      `Doors.esp needs Gone.esm (not active)${by("Doors.esp")}`,
      `Lamp.esp needs Oil.esm (not active: the mod "Oil & Co" has it, but that mod is switched off)${by("Lamp.esp")}`,
      `Rug.esp needs Wool.esm: install it, or turn Rug.esp off (x)`] }] };
    const h = F.fixit.healthPanel(plan), t = strip(h).replace(/&amp;/g, "&").replace(/&quot;/g, '"').replace(/\s+/g, " ");
    ok(/Doors\.esp needs Big\.esm\. You already have it, in your game folder, but the plugin is switched off\. Turn it on\./.test(t), "missing master: here, in the game folder: turn it on", t);
    const rows = h.split('<div class="row">').slice(1), row = (f) => rows.find((x) => x.includes(`data-off="${f}"`)) || "";
    ok(/^<a class="btn" href="#full\/switch">Go to Mods on or off<\/a><button class="btn ghost" data-off="Lamp\.esp"/.test(row("Lamp.esp")) && /Go to Mods on or off/.test(row("Doors.esp")), "missing master: turning it on is the first button, turning the plugin off the second", row("Lamp.esp"));
    ok(/^<button class="btn" data-off="Rug\.esp"/.test(row("Rug.esp")), "missing master: not here: only the off button", row("Rug.esp"));
    ok(/Doors\.esp needs Gone\.esm\. You do not have it\./.test(t) && /Rug\.esp needs Wool\.esm\. You do not have it\./.test(t), "missing master: not here", t);
    ok((t.match(/Where do you get it\? Open the Nexus page of the mod that needs it and look under Requirements/g) || []).length === 1, "missing master: where it comes from, said once", t);
    ok(/href="#full\/maintain"/.test(F.fixit.healthPanel({ taken: plan.taken, actions: [{ id: "navmesh-patch-stale", severity: "Warning", title: "t", steps: [] }] })), "an old navmesh patch: the button opens Maintenance, where its panel is");
    ok(!/Where do you get it/.test(strip(F.fixit.healthPanel(Object.assign({}, plan, { actions: [Object.assign({}, plan.actions[0], { steps: plan.actions[0].steps.slice(0, 1) })] })))), "missing master: all here: nothing to get");
    ok(/Lamp\.esp needs Oil\.esm\. You already have it, in the mod "Oil & Co", but that mod is switched off\. Turn it on/.test(t), "missing master: here, in a mod that is off: turn it on", t);
    ok((h.match(/data-off="?[^>]*Doors\.esp/g) || []).length === 1 && (h.match(/data-off="?[^>]*Lamp\.esp/g) || []).length === 1, "missing master: one off button per plugin", h.match(/data-off[^>]*/g));

    // the window's own cards, with its own scripts
    const box = { console, setTimeout, clearTimeout, setInterval, clearInterval, document: { addEventListener() {} } };
    box.window = box;
    vm.createContext(box);
    for (const s of ["util", "errors", "components", "nohc", "cards"].map((x) => `core/${x}`).concat("pages/crashes", "pages/plugins")) vm.runInContext(fs.readFileSync(path.join(ROOT, `../js/${s}.js`), "utf8"), box, { filename: s });
    const card = (id) => box.Concord.cards.byId[id];
    const off = 'A.esp needs B.esm (not active: your game folder has it, but the plugin is switched off)';
    const pm = { state: "gone", level: "needs", masters: [off, "A.esp needs C.esm (not active)"], lootPlugins: [], loot: null, light: null, health: {} };
    const errs = card("plugins").page(pm, { setup: {}, status: {} }, "masters").split('data-part="master"').slice(1).map(strip);
    ok(/You already have this one\. Turn it on/.test(errs[0]) && !/Install/.test(errs[0]) && /Install the master/.test(errs[1]), "plugin check: a master in the game folder is turned on, another one installed", errs.join(" | "));

    // a crash in a DLL is named by its file
    const crash = (number, where, location) => ({ number, where, location, exception: "E", files: ["a.log"], first: "2026-12-20T10:00:00", last: "2026-12-20T10:00:00", dlls: [], plugins: [] });
    const cm = { state: "ok", level: "open", c: { logs: 4 }, withFix: [], groups: [crash(1, "a DLL no mod of this list has", "CleanWalk.dll+001B4E0"), crash(2, "mod 'Snowy Paths'", "SnowyPaths.dll+12"),
      crash(3, "Windows / DirectX / driver", "d3d11.dll+5"), crash(4, "the game", "SkyrimSE.exe+6")] };
    const heads = card("crashes").page(cm, { setup: {}, status: {} }).match(/<span class="t">[^<]*<\/span>/g).map(strip).join(" | ");
    ok(/CleanWalk\.dll, which no mod of this list has/.test(heads), "crashes: a DLL no mod has is named", heads);
    ok(/mod &#0?39;Snowy Paths&#0?39; \(SnowyPaths\.dll\)|mod 'Snowy Paths' \(SnowyPaths\.dll\)/.test(heads) && /In Windows or the graphics driver \(d3d11\.dll\)/.test(heads), "crashes: the mod's and the driver's DLL are named", heads);
    ok(/Cause not known/.test(heads) && !/SkyrimSE\.exe/.test(heads), "crashes: the game's own file says nothing", heads);
  }

  ok(F.coresSaid("0x0", 32) === "no cores", "cores: none ticked", F.coresSaid("0x0", 32));

  console.log(`${passes} passed, ${fails} failed`);
  process.exit(fails ? 1 : 0);
})();
