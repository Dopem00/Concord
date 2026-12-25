// The page "What changed this place" alone: node, no browser, no packages. Run: node tests/place.test.js (from web/full).
// Exit code 1 on any failure. pages.test.js renders its routes in every scenario; here is what the page says and asks.
"use strict";
const fs = require("fs"), path = require("path"), vm = require("vm");
const ROOT = path.join(__dirname, "..");

const sandbox = { console, setTimeout, clearTimeout, Promise, JSON, Date, Math, Object, Array, String, Number, Map, Set, RegExp, Error, location: { hash: "" }, navigator: {}, localStorage: { getItem: () => null, setItem() {} } };
sandbox.window = sandbox;
sandbox.document = { addEventListener() {}, querySelector: () => null, querySelectorAll: () => [], getElementById: () => null };
vm.createContext(sandbox);
for (const s of ["_local/util.js", "_local/fake-adapter.js", "../js/core/errors.js", "core.js", "place/sample.js", "place/page.js"])
  vm.runInContext(fs.readFileSync(path.join(ROOT, s), "utf8"), sandbox, { filename: s });
const C = sandbox.Concord, F = C.full;

let fails = 0, passes = 0;
const ok = (cond, name, extra) => { if (cond) passes++; else { fails++; console.log("FAIL " + name + (extra === undefined ? "" : "\n     " + String(extra).slice(0, 400))); } };
const has = (html, text, name) => ok(html.includes(text), name, html.slice(0, 400));

(async () => {
  const page = F.pages.find((p) => p.route.test("card/place"));
  const show = async (route, scenario) => { const a = new C.FullFakeAdapter({ scenario: scenario || "normal" }); F.forgetCall(); return { html: await page.render({ adapter: a }, route.split("/")), asked: a.log.filter((x) => x.call).map((x) => x.call.join(" ")) }; };

  let r = await show("card/place/Riverwood");
  ok(r.asked.join() === "place Riverwood --json", "asks for the place", r.asked);
  has(r.html, "Northern Roads Overhaul shapes the ground here. Riverwood Expanded had another shape; it is lost.", "land in words");
  has(r.html, "The ground does not meet", "the tear is marked");
  ok(r.html.indexOf("The ground does not meet") < r.html.indexOf('data-place-kind="objects"'), "the tear stands with the land");
  ok(["land", "objects", "navmesh", "light"].every((k) => r.html.includes(`data-place-kind="${k}"`)), "all four kinds");
  const objects = r.html.slice(r.html.indexOf('data-place-kind="objects"'), r.html.indexOf('data-place-kind="navmesh"'));
  ok(objects.indexOf("NorthernRoads.esp") >= 0 && objects.indexOf("NorthernRoads.esp") < objects.indexOf("RiverwoodExpanded.esp") && objects.indexOf("RiverwoodExpanded.esp") < objects.indexOf("OldPatch.esp"), "the newest change comes first, no date last", objects);
  ok(F.place.sorted([{ result: "used" }, { result: "lost" }])[0].result === "lost", "without dates what is lost comes first");
  has(objects, "Lost, NorthernRoads.esp is used", "who is used instead");
  has(objects, "40 more are not listed.", "items left out are counted");
  has(objects, "House &lt;small&gt;", "names are escaped");
  has(r.html, "1 plugin holds a copy and changes nothing here", "copies are folded");
  has(r.html, "Broken Bridge.esp: Its file is not there: the mod is off or was removed.", "what was not checked");
  has(r.html, "Not looked at: models and textures", "what the page never checks");

  r = await show("card/place/5%2C-3/Solstheim");
  ok(r.asked.join() === "place 5,-3 --world Solstheim --json", "grid numbers with a world", r.asked);
  r = await show("card/place/newest%20crash%20log");
  ok(r.asked.join() === "place --crash --json", "the newest crash log", r.asked);
  has(r.html, "From crash-2026-12-19-22-10-04.log", "which log");
  r = await show("card/place/newest%20save");
  ok(r.asked.join() === "place --save --json", "the newest save", r.asked);
  has(r.html, "It does not say which cell", "a save offers, it does not answer");
  has(r.html, 'href="#card/place/018A56%3ASkyrim.esm"', "a match is a link");

  r = await show("card/place/Whiterun");
  ok((r.html.match(/href="#card\/place\//g) || []).length === 2, "both matches are links");
  r = await show("card/place/Nowhere");
  has(r.html, "No place is called Nowhere.", "nothing found");
  r = await show("card/place/Riverwood", "old");
  has(r.html, "Concord could not look this up", "a refusal is shown");
  has(r.html, "unknown command", "with its words");

  r = await show("card/place");
  ok(r.asked.length === 0, "nothing asked, nothing run", r.asked);
  has(r.html, "Your last look: Riverwood. Your list may have changed since.", "the last answer is named as old");
  r = await show("card/place", "empty");
  ok(!r.html.includes("Your last look") && r.html.includes("data-place-form"), "never asked: only the form");

  // small024: an example that works at once, and the place a crash log gave stands in the fields
  has(r.html, 'placeholder="for example 4,-12 (that is Riverwood)"', "the example is one place, not a name that two have");
  r = await show("card/place/newest%20crash%20log");
  ok(/id="placeq"[^>]* value="4,-12"/.test(r.html) && /id="placew"[^>]* value="Skyrim"/.test(r.html), "the place of the crash log is in the fields", r.html.slice(r.html.indexOf("placeq"), r.html.indexOf("placeq") + 400));
  ok(!/type="date"/.test(r.html), "no field that speaks the language of Windows");
  r = await show("card/place/newest%20save");
  ok(/id="placeq"[^>]* value="Whiterun"/.test(r.html), "a save that names a place without its cell");
  const said0 = (x) => { const d = F.place.dayOf(x, new Date(2026, 11, 25)); return d; };
  for (const [typed, want] of [["24 Dec", "2026-12-24"], ["24 december", "2026-12-24"], ["Dec 24", "2026-12-24"], ["26 Dec", "2025-12-26"], ["1 Dec 2024", "2024-12-01"], ["2026-12-24", "2026-12-24"], ["24.12.2026", "2026-12-24"], ["31 Feb", ""], ["12/11/2026", ""], ["soon", ""], ["", ""]])
    ok(said0(typed) === want, `the day "${typed}"`, said0(typed));

  const text = F.place.copyText(JSON.parse(JSON.stringify(C.fullSample.files["state\\place.json"])));
  has(text, "What changed this place (Concord): Riverwood, Skyrim 4,-12", "copy: the place");
  ok(!text.includes("Holds a copy") && text.includes("The east edge does not meet") && text.includes("Not checked:"), "copy: no copies, the tear, what was not checked", text);

  // the clicks: an empty question is refused, others change the address
  const said = []; F.toast = (t) => said.push(t);
  const field = (value) => ({ value }), on = {}, button = { set textContent(v) { this.text = v; } };
  const q = field(""), w = field(""), formEl = { addEventListener: (e, f) => { on[e] = f; }, querySelector: () => button };
  const newest = { dataset: { placeNewest: "newest save" }, addEventListener: (e, f) => { on.newest = f; } };
  page.bind({ querySelector: (s) => ({ "form[data-place-form]": formEl, "#placeq": q, "#placew": w })[s] || null, querySelectorAll: (s) => s === "[data-place-newest]" ? [newest] : [] });
  on.submit({ preventDefault() {} });
  ok(said.length === 1 && sandbox.location.hash === "", "an empty question goes nowhere", said);
  q.value = "--survey"; on.submit({ preventDefault() {} });
  ok(said.length === 2 && sandbox.location.hash === "", "an option is no place", said);
  q.value = "5,-3"; w.value = "Skyrim"; on.submit({ preventDefault() {} });
  ok(sandbox.location.hash === "#card/place/5%2C-3/Skyrim" && button.disabled, "a question changes the address", sandbox.location.hash);
  on.newest();
  ok(sandbox.location.hash === "#card/place/newest%20save", "the newest save", sandbox.location.hash);

  // review of 24 Dec: an answer never stays old, and a cell without grid numbers has no "undefined" in it
  {
    let made = 0, drawn = 0, now = Date.now();
    const real = sandbox.Date.now;
    const a = { read: async () => null, call: async () => ({ exit_code: 0, stdout: JSON.stringify({ say: "answer " + Math.min(++made, 3), made, matches: [] }) }) };
    const ctx = { adapter: a, rerender: () => { drawn++; } }, later = () => new Promise((r) => setTimeout(r, 5)), segs = ["card", "place", "newest%20save"];
    F.forgetCall(); F.ctx = ctx; sandbox.location.hash = "#card/place/newest%20save";
    sandbox.Date.now = () => now;
    await page.render(ctx, segs);
    now += 60000; await page.render(ctx, segs); await later();
    ok(drawn === 1, "a new answer behind the kept one is drawn", drawn);
    has(await page.render(ctx, segs), "answer 2", "with the new words");
    now += 60000; await page.render(ctx, segs); await later(); drawn = 0;
    now += 60000; await page.render(ctx, segs); await later();
    ok(drawn === 0, "the same answer at another time is not drawn again", drawn);
    const on2 = {}, b2 = { dataset: { placeNewest: "newest save" }, addEventListener: (e, f) => { on2.newest = f; } };
    page.bind({ querySelector: () => null, querySelectorAll: (s) => s === "[data-place-newest]" ? [b2] : [] }, ctx, segs);
    const before = made; on2.newest(); await page.render(ctx, segs);
    ok(drawn === 1 && made === before + 1, "asked for again, it is looked up again", `${drawn} ${made - before}`);
    sandbox.Date.now = real;
    const d = { say: "x", place: { name: "Camp", id: "000900:Camp.esp", world: "Skyrim" }, kinds: [] };
    ok(!/undefined|null/.test(F.place.answerHtml(d) + F.place.copyText(d)), "a cell without grid numbers", F.place.answerHtml(d) + F.place.copyText(d));
  }

  // when each change came: the words are the command's (ListDatesTests.cs reads the same file)
  {
    const cases = JSON.parse(fs.readFileSync(path.join(__dirname, "place_dates.json"), "utf8")), now = new Date(cases.now), same = (a, b) => ok(JSON.stringify(a) === JSON.stringify(b), b, JSON.stringify(a));
    for (const c of cases.says) { same(F.place.sayDate(c.change, now), c.say); same(F.place.sayDate(c.change, new Date(0)), c.full); }
    for (const c of cases.since) { const s = F.place.sinceOf(c, c.asked, now); ["say", "changed", "maybe", "no_date", "notes"].forEach((k) => same(s[k], c[k])); }
  }

  // the filter on the page
  {
    const now = new Date(), at = (days) => { const t = new Date(now); t.setDate(t.getDate() - days); return t.toISOString(); };
    const row = (plugin, dates, more) => Object.assign({ plugin: plugin + ".esp", mod: plugin, result: "used", say: "1 change is in the game.", dates, items: [] }, more);
    const d = { say: "x", place: { name: "Farm", id: "000900:Skyrim.esm", world: "Skyrim" }, last_played: { when: at(3), what: "your newest save" }, gone: [], date_notes: ["Most mod folders were made in one evening."], kinds: [{ kind: "objects", title: "Objects", say: "y", rows: [
      row("Oldest", [{ what: "installed", when: at(40) }]), row("Unknown", [], { result: "lost", no_date: "it is in the game's own folder, not in a mod of Mod Organizer" }), row("Newest", [{ what: "moved", when: at(0), beside: "below Oldest.esp" }, { what: "installed", when: at(50) }]),
      row("Between", [{ what: "on", when: at(0), after: at(9) }])] }] };
    F.place.since("all");
    let html = F.place.answerHtml(d);
    const order = ["Newest", "Oldest", "Unknown"].map((m) => html.indexOf(`<b>${m}`) < 0 ? html.indexOf(`>${m}<`) : html.indexOf(`<b>${m}`));
    ok(order.every((x) => x > 0) && order[0] < order[1] && order[1] < order[2], "newest first, no date last", order);
    has(html, "moved below Oldest.esp today", "what happened and when");
    has(html, "<summary>Earlier</summary>", "and what was before");
    has(html, "Date not known", "no guess"); has(html, "own folder, not in a mod of Mod Organizer", "and why");
    has(html, "Newest change: Newest, moved below Oldest.esp today", "the sentence on top");
    has(html, "This cannot see changed game settings", "what it cannot see"); has(html, "made in one evening", "the reader's own note");
    F.place.since("yesterday"); html = F.place.answerHtml(d);
    has(html, "Since yesterday 1 mod changed this place: Newest. 1 more may have: Between. 1 mod here has no known date.", "since yesterday");
    ok(!html.includes(">Oldest<"), "the older one is hidden"); has(html, "2 more plugins have no known change since then. Choose All to see them.", "but counted"); has(html, "may be from before that time", "an unsure one says so");
    const text = F.place.copyText(d);
    ok(/Since yesterday|Only changes since/.test(text) && text.includes("Newest") && !text.includes("- Oldest") && !/yesterday|today/.test(text), "the text for a post has full dates", text);
    F.place.since("played"); has(F.place.answerHtml(d), "Since you last played (", "since the last game");
    ok(!F.place.answerHtml({ ...d, last_played: null }).includes('data-place-since="played"'), "no button without a save");
    ok(!/undefined|null|NaN|Invalid/.test(F.place.answerHtml({ ...d, last_played: null }) + F.place.answerHtml({ say: "x", place: d.place, kinds: [] })), "an answer of an older Concord");
    const on = {}, input = { value: "", addEventListener: (e, f) => { on.date = f; } }, b = { dataset: { placeSince: "yesterday" }, addEventListener: (e, f) => { on.since = f; } };
    let drawn = 0;
    page.bind({ querySelector: (s) => s === "#placesince" ? input : null, querySelectorAll: (s) => s === "[data-place-since]" ? [b] : [] }, { rerender: () => { drawn++; } }, ["card", "place", "Riverwood"]);
    F.place.since("all"); on.since();
    ok(drawn === 1 && F.place.answerHtml(d).includes("Since yesterday"), "a button filters");
    input.value = "2025-01-31"; on.date();
    ok(drawn === 2 && F.place.answerHtml(d).includes("Since 31 Jan 2025"), "a date filters");
    input.value = "11/12/2026"; let told = ""; const was0 = F.toast; F.toast = (t) => { told = t; }; on.date(); F.toast = was0;
    ok(drawn === 2 && /24 Dec/.test(told), "a day that can be read in two ways is asked again", told);
    input.value = "2999-01-01"; let toast = ""; const was = F.toast; F.toast = (t) => { toast = t; }; on.date(); F.toast = was;
    ok(drawn === 2 && toast.includes("has not come yet"), "a day to come does not", toast);
    r = await show("card/place/Riverwood");
    ok(r.asked.join() === "place Riverwood --json" && r.html.includes("place Riverwood --since 2025-01-31 --json"), "nothing new is asked; the command shown has the date", r.asked);
    F.place.since("all");
  }

  console.log(`${passes} passed, ${fails} failed`);
  process.exit(fails ? 1 : 0);
})();
