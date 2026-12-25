// The page "Put lost land back" alone: node, no browser, no packages. Run: node tests/landback.test.js (from web/full).
// Exit code 1 on any failure. pages.test.js renders it in every scenario; here is what it says, asks and writes.
"use strict";
const fs = require("fs"), path = require("path"), vm = require("vm");
const ROOT = path.join(__dirname, "..");

const sandbox = { console, setTimeout, clearTimeout, Promise, JSON, Date, Math, Object, Array, String, Number, Map, Set, RegExp, Error, location: { hash: "" }, navigator: {}, localStorage: { getItem: () => null, setItem() {} } };
sandbox.window = sandbox;
sandbox.document = { addEventListener() {}, querySelector: () => null, querySelectorAll: () => [], getElementById: () => null };
vm.createContext(sandbox);
for (const s of ["_local/util.js", "_local/fake-adapter.js", "../js/core/errors.js", "core.js", "landback/sample.js", "landback/page.js"])
  vm.runInContext(fs.readFileSync(path.join(ROOT, s), "utf8"), sandbox, { filename: s });
const C = sandbox.Concord, F = C.full;

let fails = 0, passes = 0;
const ok = (cond, name, extra) => { if (cond) passes++; else { fails++; console.log("FAIL " + name + (extra === undefined ? "" : "\n     " + String(extra).slice(0, 500))); } };
const has = (html, text, name) => ok(html.includes(text), name, html.slice(0, 500));
const wait = (ms) => new Promise((r) => setTimeout(r, ms));

(async () => {
  const page = F.pages.find((p) => p.route.test("card/landback"));
  // the page with its clicks: what is drawn, what is asked, what the dialogs say; `yes` answers them in turn
  async function open(scenario, patch) {
    const adapter = new C.FullFakeAdapter({ scenario: scenario || "normal" }), on = {}, box = { innerHTML: "", isConnected: true, addEventListener: (e, f) => { on[e] = f; } };
    const o = { adapter, box, asked: [], yes: [], said: [], html: "" }, ctx = { adapter, openModal: async (h) => { o.asked.push(h); return o.yes.shift() || null; }, closeModal() {} };
    if (patch) { const f = "state\\land-back-patch.json", was = adapter.files[f]; adapter.files[f] = JSON.stringify({ ...(typeof was === "string" ? JSON.parse(was) : was), ...patch }); }
    F.toast = (t) => o.said.push(t);
    F.ctx = ctx;
    o.html = await page.render(ctx, ["card", "landback"]);
    box.innerHTML = o.html.slice(o.html.indexOf('<div id="lb">'));
    o.off = page.bind({ querySelector: (s) => s === "#lb" ? box : null, querySelectorAll: () => [] }, ctx);
    o.click = async (data) => { on.click({ target: { closest: () => ({ dataset: data, disabled: false }) } }); await wait(140); };
    o.runs = () => adapter.log.filter((l) => l.run).map((l) => l.run.steps[0].args.join(" "));
    o.file = () => { const f = adapter.files["state\\land-back.json"]; return typeof f === "string" ? JSON.parse(f) : f; };
    await wait(20);
    return o;
  }

  // what it says
  let o = await open();
  has(o.box.innerHTML, "Comes back without a question: 2 places", "what comes back");
  has(o.box.innerHTML, "In 3 places Concord cannot know which ground you want", "how many ask");
  ok((o.box.innerHTML.match(/data-lb-group=/g) || []).length === 1, "the same mods are asked about once");
  has(o.box.innerHTML, "Use the ground of Northern Roads Overhaul</button> in 2 of 3 places. In others its edges would not meet the ground next to it.", "a place where it does not fit is not offered");
  has(o.box.innerHTML, "Use the ground of Greener Fields</button> in all 3 places.", "the ground used now can be chosen too");
  has(o.box.innerHTML, "a step of 2.3 m on the north side", "why a place is left out");
  has(o.box.innerHTML, "Farm &lt;small&gt;", "names are escaped");
  has(o.box.innerHTML, "Broken Bridge.esp: Its file is not there", "what was not checked");
  has(o.box.innerHTML, "A patch is ready", "the patch");
  has(o.box.innerHTML, "Not sure? Leave it.</b> A place you do not answer will not be in the patch you write. The game shows the ground there that your mods give it without the patch.", "an answer for who does not know");
  has(o.box.innerHTML, "When this Concord was made, nobody had walked over these places in the game yet.", "what is not proven, before the write");
  ok(!o.box.innerHTML.includes("layout not checked"), "the writer's own note is not for the player");
  ok(o.runs().length === 0, "opening the page runs nothing", o.runs());

  // one answer for all places of the group where it fits
  const key = F.landback.groups(o.file().cells)[0].key;
  await o.click({ lb: "group", group: key, mod: "Northern Roads Overhaul" });
  ok(o.runs()[0] === "land pick --cell 009751:Skyrim.esm;009752:Skyrim.esm --mod Northern Roads Overhaul --use --json", "the command of a big answer", o.runs());
  has(o.box.innerHTML, "Your choices are kept", "after an answer: look again");
  has(o.box.innerHTML, "Look again for the numbers with your last choices.", "the numbers above are not the last ones");
  ok(!o.box.innerHTML.includes("data-lb-write"), "no patch from an old look");
  has(o.box.innerHTML, "Take 2 answers back", "answers can go back");
  await o.click({ lb: "one", cell: "009753:Skyrim.esm", pick: "keep" });
  ok(o.runs()[1] === "land pick --cell 009753:Skyrim.esm --keep --json", "leave one as it is", o.runs());
  has(o.box.innerHTML, "You answered all of them.", "nothing is left to ask");
  await o.click({ lb: "one", cell: "009753:Skyrim.esm", pick: "" });
  ok(o.runs()[2] === "land pick --cell 009753:Skyrim.esm --clear --json", "one answer back", o.runs());
  await o.click({ lb: "look" });
  ok(o.runs()[3] === "land look", "look again", o.runs());
  has(o.box.innerHTML, "It puts the ground back in 4 places.", "the new patch has the answers in it");

  // write: a dialog first, then the steps to turn it on, then the undo
  await o.click({ lb: "write" });
  ok(o.runs().length === 4 && o.asked.length === 1, "no to the dialog writes nothing", o.runs());
  has(o.asked[0], "the ground of <b>4 places</b>", "the dialog counts");
  ok(!o.asked[0].includes("layout not checked"), "the dialog has only notes for the player");
  o.yes = ["ok", null];
  await o.click({ lb: "write" });
  ok(o.runs()[4] === "land look --yes --json", "the write", o.runs());
  has(o.asked[2], "Your patch is written", "what was done");
  has(o.asked[2], "nobody had walked over these places", "what is not proven, after it");
  has(o.asked[2], "tick <b>Concord - Lost Land Patch</b>", "how to turn it on");
  has(o.asked[2], "above Synthesis.esp", "where it belongs");
  has(o.asked[2], "Then run Synthesis again.", "what must run after it");
  has(o.box.innerHTML, "Not turned on in MO2 yet", "the patch in place");
  has(o.box.innerHTML, "Your patch holds all this already.", "nothing more to write");
  o.yes = ["ok"];
  await o.click({ lb: "undo", id: "land-20261222-180000", plugin: "Concord - Lost Land Patch.esp" });
  ok(o.runs()[5] === "xfix undo land-20261222-180000 --all --apply", "the undo", o.runs());
  ok(!o.box.innerHTML.includes("data-lb-patch"), "the patch is gone");
  has(o.box.innerHTML, "Your patch changed since the last look", "after an undo the old look says nothing about the patch");
  ok(!o.box.innerHTML.includes("data-lb-write") && !o.box.innerHTML.includes("holds all this already"), "and nothing is written from it");
  await o.click({ lb: "look" });
  has(o.box.innerHTML, "A patch is ready", "a new look offers it again");

  // one place: the plugin is named, not the mod
  await o.click({ lb: "one", cell: "009751:Skyrim.esm", pick: "NorthernRoads.esp" });
  ok(o.runs().pop() === "land pick --cell 009751:Skyrim.esm --mod NorthernRoads.esp --use --json", "one place by its plugin", o.runs());
  ok(o.file().cells.find((c) => c.id === "009751:Skyrim.esm").pick === "NorthernRoads.esp", "and it is kept");

  // two grounds of one mod in one place; an answer that cannot be put back
  o = await open();
  const two = o.file(), at = (id) => two.cells.find((c) => c.id === id + ":Skyrim.esm");
  at("009751").options.unshift({ id: "RoadsExtra.esp", mods: ["Northern Roads Overhaul"], say: "Use the extra.", fits: "yes" });
  Object.assign(at("009752"), { state: "left", pick: "NorthernRoads.esp", why: "It would not meet the next cell." });
  o.adapter.files["state\\land-back.json"] = two;
  o.html = await page.render({ adapter: o.adapter }, ["card", "landback"]);
  has(o.html, "Northern Roads Overhaul has more than one ground in some places: choose place by place below.", "a mod with two grounds is not one answer");
  ok(!F.landback.canUse(at("009751"), "Northern Roads Overhaul"), "and its button leaves the place out");
  has(o.html, "Answered, but it cannot be put back now", "an answer that does not fit says so");

  // never looked, a patch there already, MO2 open, a list that changed, an old Concord, a damaged file
  o = await open("empty");
  has(o.box.innerHTML, "Not looked yet", "never looked");
  await o.click({ lb: "look" });
  has(o.box.innerHTML, "Comes back without a question", "the first look fills the page");
  o = await open("nohc");
  has(o.box.innerHTML, "How to turn it on", "a patch in place says how to use it");
  ok(!o.box.innerHTML.includes("data-lb-missing"), "all its mods are there");
  o = await open("nohc", { on: true, missing: ["Roads <old>.esp"] });
  has(o.box.innerHTML, "The game will not start like this", "a mod the patch needs is gone");
  has(o.box.innerHTML, "Your patch needs Roads &lt;old&gt;.esp. That plugin is not active any more.", "which one");
  has(o.box.innerHTML, "Did you update or remove a mod?", "when to look again");
  ok(!o.box.innerHTML.includes("holds a copy of its cells"), "nothing of another patch in it");
  o = await open("land-copy", { on: true });
  has(o.box.innerHTML, "Look for lost land again after you change or undo Concord - Record Choices Patch.esp. This patch holds a copy of its cells.", "still said when the patch is on");
  o = await open("nohc", { on: false, missing: ["A.esp", "B.esp"] });
  has(o.box.innerHTML, "Do not turn your patch on now", "nor is it to be turned on");
  ok(!o.box.innerHTML.includes("How to turn it on"), "so it does not say how");
  o = await open("land-running");
  has(o.box.innerHTML, "Mod Organizer 2 is open", "MO2 is open");
  ok(/data-lb="write"[^>]* disabled/.test(o.box.innerHTML), "and nothing can be written");
  o = await open("land-moved"); o.yes = ["ok"];
  await o.click({ lb: "write" });
  has(o.asked[1] || "", "Not done", "a list that changed is not written over");
  o = await open("old");
  has(o.box.innerHTML, "A patch is ready", "without a status the page still shows the look");
  o = new C.FullFakeAdapter({}); o.files["state\\land-back.json"] = "{ half";
  const html = await page.render({ adapter: o }, ["card", "landback"]);
  has(html, "The last look could not be read", "a damaged file says so");
  has(html, "Look for lost land", "and offers a new look");

  // many cells: the command line has an end
  const ids = Array.from({ length: 1000 }, (x, i) => String(i).padStart(6, "0") + ":Some Long Plugin Name.esp"), lots = F.landback.lots(ids);
  ok(lots.length > 1 && lots.every((l) => l.join(";").length <= 6000) && lots.flat().length === 1000, "a big answer goes in parts", lots.length);
  ok(F.landback.lots([]).length === 0, "nothing to answer, nothing to run");

  console.log(`${passes} passed, ${fails} failed`);
  process.exit(fails ? 1 : 0);
})();
