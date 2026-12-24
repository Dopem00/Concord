// Sample data for the fake adapter (from disk only): state\record-clashes.summary.json (concord-record-clashes/1), the
// row files state\record-clashes\<mod>.jsonl and decisions\record-clashes.json in the shapes of Core\Clash\ClashModel.cs.
// The rows are real ones, read from a big list by the design's prototype (22 Dec 2026). A card holds a few of its rows
// here, and Northern Roads lists 31 of its 35 cards, so its count is the sum of those (123, not 129). "Old Town Fixes" is
// made up: a mod about as big as the unofficial patch (285 cards; that one has 296), cards and records per kind close to the measured ones.
// Own scenarios: rc-none (nothing picked), rc-reading, rc-noclash, rc-unreadable, rc-changed, rc-running, rc-big,
// rc-decided, rc-moved, rc-patch, rc-quiet, rc-old. "empty" has no state file (not checked yet).
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const SUMMARY = "state\\record-clashes.summary.json", DECISIONS = "decisions\\record-clashes.json", TAKEN = "2026-12-22T17:40:00";

  // type: [words, tier, can "Put it back" write it]
  const KIND = {
    REFR: ["Placed objects", 1, true], ACHR: ["Placed people", 1, true], NAVM: ["Walking paths", 1], LAND: ["Ground", 2], PACK: ["Daily routines", 1],
    NPC_: ["People", 2, true], QUST: ["Quests", 1], CELL: ["Places", 2], INFO: ["Dialogue lines", 1], DIAL: ["Dialogue topics", 1],
    ARMO: ["Armor", 2, true], WEAP: ["Weapons", 2, true], LVLI: ["Item lists", 2, true], MGEF: ["Magic effects", 2], CONT: ["Containers", 2], SNDR: ["Sounds", 3],
    RACE: ["Races", 2], ARMA: ["Armor looks", 3], WRLD: ["Worlds", 3], SPEL: ["Spells", 2], OTFT: ["Outfits", 2, true], SCEN: ["Scenes", 1], SMQN: ["Story events", 1]
  };
  const cannotDo = (what) => `Concord cannot put back ${what}. Look for a patch made for both mods.`;
  const CANNOT = { PACK: cannotDo("daily routines of people"), NAVM: cannotDo("walking paths"), LAND: cannotDo("the ground"), QUST: cannotDo("quests"), INFO: cannotDo("dialogue"), DIAL: cannotDo("dialogue"), SCEN: cannotDo("scenes"),
    MGEF: cannotDo("magic and perks"), SPEL: cannotDo("magic and perks"), CELL: cannotDo("settings of a place"), script: cannotDo("settings of a script") };
  // the words of the stories (Core\Clash\ClashStory.cs): what it is, what the mod had changed, what one would notice
  const DONT_KNOW = "Concord cannot say what this does in the game.";
  const STORY = {
    REFR: ["A thing that stands somewhere", "whether it is there", "It is there again."], ACHR: ["A person who stands somewhere", "whether this person is there", "This person is there again."],
    NAVM: ["Where people can walk", "the walking paths", "People may walk around things, or get stuck."], LAND: ["A piece of land", "the ground", "The ground may have another shape or color there."],
    PACK: ["A daily routine", "this routine", "Somebody may do something else at some time of the day, or do it in another place."], NPC_: ["A person", "this person", DONT_KNOW],
    QUST: ["A quest", "the steps of the quest", DONT_KNOW], INFO: ["Something a person says", "when it can be said", DONT_KNOW], ARMO: ["A piece of armor", "what it does", "The piece has the old values."], WEAP: ["A weapon", "its name", "Another name is shown."]
  };
  const LABEL = { flags: "Shown in the game", XESP: "Shown together with", DATA: "Position", NVNM: "Path data", VHGT: "Ground height", VTXT: "Ground texture blend", ATXT: "Ground textures", XOWN: "Owner" };
  const OFF = [["flags", "ul", "yes", "switched off", "yes"], ["XESP", "ul", "nothing", "hidden for good", "nothing"]];
  const HOW = { u: "undone", r: "replaced", p: "part", x: "removed" }, VERDICT = { h: "harmless", w: "wanted", l: "look" };
  const WHY = { u: [9, "Your change is gone"], r: [12, "Both changed a part that must fit together"], p: [10, "Entries your mod added are gone"], x: [9, "Your change is gone"] };
  const KNOWN = [4, "This patch knows your mod"], BOTH = [13, "Both mods changed it"], EDITOR = [2, "Only data the editor saves by itself"];

  const print = (s) => { let h = 5381; for (const c of s) h = (h * 33 + c.charCodeAt(0)) >>> 0; return h.toString(16).padStart(8, "0"); };

  // one field: [key or label, how + verdict, before, mine, now, the plugin that set it now?]
  function field(f, plugin, known) {
    const [key, code, before, mine, now, by] = f, verdict = VERDICT[code[1]];
    const [rule, why] = verdict === "look" ? WHY[code[0]] : verdict === "harmless" ? EDITOR : known ? KNOWN : BOTH;
    return Object.assign({ field: key, label: LABEL[key] || key, group: "", how: HOW[code[0]], verdict }, verdict === "wanted" ? { wanted: known ? "known" : "both" } : {},
      { rule, why, by: by || plugin, before, mine, now });
  }

  // the story of a card (r: of one of its things). what: { what, had, notice } where the usual words would be wrong
  function tale(c, name, count, r, own) {
    const [thing, part, notice] = STORY[c.type] || [`One of the ${KIND[c.type][0].toLowerCase()}`, "this", DONT_KNOW], t = own || c.tale || {}, other = c.plugin.replace(/\.es[mpl]$/i, ""), had = t.had || part;
    const [first, second] = c.side === "wins" ? [other, name] : [name, other], what = t.what || r && r[3] || thing;
    const said = (happened, n2, advice, advice_why) => ({ what: count > 1 && !(c.tale || {}).what ? `${what} (${count} of these)` : what, happened, notice: n2, advice, advice_why });
    if (c.verdict === "harmless") return said(t.happened || "Only notes of the tool that mods are made with are different.", t.notice || "Nothing.", "leave", "There is nothing to do.");
    if (c.wanted === "known") return said(`${other} is a patch made for ${name}. It decided what the game uses.`, t.notice || notice, "leave", "A patch already took care of this. There is nothing to do.");
    if (c.wanted === "both") return said(c.type === "PACK" ? `${first} and ${second} both changed this routine. The one of ${second} is used, because it is loaded later.` : `${first} and ${second} both changed ${had}. The version of ${second} is used, because it is loaded later.`,
      t.notice || notice, "leave", "Two mods wanted something different here, and only one can be used. That is normal.");
    const happened = `${first} had changed ${had}. ${second} changed other things here and still has the old version of this one.`;
    if (c.side === "wins") return said(happened, t.notice || notice, "patch", `${name} is loaded later and wins here. Do you miss something from ${other}? Then pick ${other} at the top of this page.`);
    return c.cannot || !KIND[c.type][2] ? said(happened, t.notice || notice, "patch", `${(c.cannot || CANNOT[c.type] || cannotDo("this")).replace(/ Look for.*/, "")} Look on the Nexus pages of the two mods for a patch for both. If there is none and nothing bothers you in the game, leave it.`)
      : said(happened, t.notice || notice, "mine", `${second} probably did not undo this on purpose. Only this one thing is put back.`);
  }

  // as ClashReport does it: with over 40 cards the small ones wait behind one line per kind, and small grows until 40 places are left
  function markSmall(look) {
    if (look.length <= 40) return;
    const first = look.filter((c) => c.tier === 1), later = first.length < look.length ? 1 : 0;
    for (const size of [...new Set(first.map((c) => c.records))].sort((a, b) => a - b)) {
      first.forEach((c) => { c.small = c.records <= size; });
      if (first.filter((c) => !c.small).length + new Set(first.filter((c) => c.small).map((c) => c.kind)).size + later <= 40) return;
    }
  }

  // c: { side, verdict, wanted, plugin, type, records, why, tale?, tier?, cannot?, rows: [[id, chain, fields (0 = the usual "switched off" pair), name?, editor_id?, tale?], …] }
  function mod(name, plugin, shared, loses, wins, cards) {
    const m = { mod: name, plugins: [plugin], shared, loses, wins, cards: [], rows: `record-clashes/${name}.jsonl`, key: "sample", taken: TAKEN }, rows = [];
    for (const c of cards) {
      const [kind, tier, fix] = KIND[c.type], side = c.side || "loses", id = `${side}|${c.verdict}|${c.plugin}|${c.type}`;
      const cannot = c.cannot || (fix ? undefined : CANNOT[c.type] || cannotDo("this"));
      const own = c.rows || [];
      m.cards.push(Object.assign({ id, side, verdict: c.verdict }, c.wanted ? { wanted: c.wanted } : {}, { plugin: c.plugin, mod: c.plugin.replace(/\.es[mpl]$/i, ""), type: c.type, kind, records: c.records || own.length,
        why: c.why, tale: tale(c, name, c.records || own.length), tier: c.tier || tier, small: false, fixable: cannot ? 0 : c.records || own.length }, cannot ? { cannot_fix: cannot } : {}, { examples: own.slice(0, 5).map((r) => r[0]) }));
      for (const line of own) {
        const [rid, chain, fields, title, edid, story] = line;
        const known = c.wanted === "known", list = fields.flatMap((f) => f === 0 ? OFF : [f]).map((f) => field(f, side === "wins" ? plugin : c.plugin, known));
        // one verdict for the whole thing where nothing asks for a look: too small to notice, or a routine both mods changed
        if (c.verdict === "harmless") list.forEach((f) => { f.verdict = "harmless"; f.rule = 15; delete f.wanted; });
        if (c.verdict === "wanted" && c.type === "PACK") list.forEach((f) => { if (f.verdict === "look") Object.assign(f, { verdict: "wanted", wanted: "both", rule: 8, why: BOTH[1] }); });
        const at = chain.indexOf(plugin);
        rows.push(Object.assign({ id: rid, form_id: "00" + rid.slice(0, 6), type: c.type }, edid ? { editor_id: edid } : {}, title ? { name: title } : {}, { side, verdict: c.verdict }, c.wanted ? { wanted: c.wanted } : {},
          { card: id, mine: plugin }, side === "wins" ? { other_mod: c.plugin.replace(/\.es[mpl]$/i, "") } : {}, { winner: chain[chain.length - 1] }, at > 0 ? { before_from: chain[at - 1] } : {},
          { chain, fields: list, fingerprint: print(JSON.stringify(list.map((f) => [f.before, f.mine, f.now]))) }, cannot ? { cannot_fix: cannot } : {}, { tale: tale(c, name, 1, line, story) }));
      }
    }
    for (const side of ["loses", "wins"]) markSmall(m.cards.filter((c) => c.side === side && c.verdict === "look"));
    m.cards.sort((a, b) => a.side.localeCompare(b.side) || a.tier - b.tier || b.records - a.records);
    if (loses.look == null) { const l = m.cards.filter((c) => c.side === "loses" && c.verdict === "look"); loses.look = l.reduce((k, c) => k + c.records, 0); loses.look_cards = l.length; }
    return { summary: m, rows };
  }
  const counts = (look, look_cards, known, both, harmless) => ({ look, wanted: known + both, wanted_known: known, wanted_both: both, harmless, look_cards });
  const look = (list, why) => list.map(([plugin, type, records, rows]) => ({ verdict: "look", plugin, type, records, why: typeof why === "function" ? why(plugin, type) : why[type], rows }));

  // ---------- real rows, as the prototype read them ----------
  const ROADS_LOOK = [
    ["ETaC - Morthal.esp", "REFR", 18, [
      ["077E56:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "ETaC - Morthal.esp"], [["flags", "uw", "yes", "switched off", "yes"], ["XESP", "rl", "nothing", "hidden for good", "another object (87022A:ETaC - Morthal.esp)"], ["DATA", "rw", "-39,453, 68,718, -13,810", "-39,453, 68,718, -30,000", "-39,430, 68,718, -13,818"]]],
      ["077E6C:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "ETaC - Morthal.esp"], [0, ["DATA", "rw", "-39,444, 67,157, -13,840", "-39,444, 67,157, -30,000", "-39,444, 67,157, -13,843"]]],
      ["077E6D:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "ETaC - Morthal.esp"], [0, ["DATA", "rw", "-39,308, 67,237, -13,817", "-39,308, 67,237, -30,000", "-39,308, 67,237, -13,827"]]]]],
    ["oakwood.esp", "REFR", 10, [
      ["054C2C:Skyrim.esm", ["Skyrim.esm", "Lux Via.esp", "Northern Roads.esp", "Lux Via - plugin.esp", "Northern Roads - Lux Via patch.esp", "oakwood.esp", "Lux Via - Oakwood (Arthmoor).esp"], [0, ["DATA", "rw", "5,117, -62,934, 3,085", "5,117, -62,934, -30,000", "5,117, -62,934, 3,085", "Lux Via - Oakwood (Arthmoor).esp"]]],
      ["05C459:Skyrim.esm", ["Skyrim.esm", "unofficial skyrim special edition patch.esp", "Northern Roads.esp", "oakwood.esp"], [0, ["DATA", "rw", "-16,460, -65,027, 619", "-16,460, -65,027, -30,000", "-16,537, -65,060, 625"]]],
      ["05CA8B:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "oakwood.esp", "Oakwood Guard Overhaul.esp"], [0, ["DATA", "rw", "-15,055, -65,065, 592", "-15,055, -65,065, -30,000", "-14,161, -64,953, 622", "Oakwood Guard Overhaul.esp"]]]]],
    ["The Great City of Dawnstar.esp", "REFR", 7, [
      ["093271:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Dawnstar.esp"], [0, ["DATA", "rw", "27,098, 103,051, -13,347", "27,098, 103,051, -30,000", "27,112, 103,059, -13,348"]]],
      ["093276:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Dawnstar.esp"], [0, ["DATA", "rw", "26,890, 102,719, -13,302", "26,890, 102,719, -30,000", "26,890, 102,719, -13,310"]]],
      ["093277:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Dawnstar.esp"], [0, ["DATA", "rw", "26,991, 102,849, -13,305", "26,991, 102,849, -30,000", "26,991, 102,849, -13,318"]]]]],
    ["The Great City of Dragon Bridge.esp", "REFR", 7, [
      ["0AC06E:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Dragon Bridge.esp"], [0, ["DATA", "rw", "-100,739, 82,147, -12,377", "-100,739, 82,147, -30,000", "-100,683, 82,093, -12,378"]]],
      ["0AC072:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Dragon Bridge.esp"], [0, ["DATA", "rw", "-99,174, 83,322, -11,961", "-99,174, 83,322, -30,000", "-99,263, 83,357, -11,965"]]],
      ["0AC075:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Dragon Bridge.esp"], [0, ["DATA", "ul", "-99,489, 82,808, -12,071", "-99,489, 82,808, -30,000", "-99,487, 82,808, -12,071"]]]]],
    ["Hold Border Guards Anniversary.esp", "NAVM", 6, [
      ["0EA38C:Skyrim.esm", ["Skyrim.esm", "Lux Via.esp", "Northern Roads.esp", "Lux Via - plugin.esp", "Northern Roads - Lux Via patch.esp", "Hold Border Guards Anniversary.esp"], [["NVNM", "rl", "7,950 bytes", "7,966 bytes", "7,142 bytes"]]],
      ["0F0B91:Skyrim.esm", ["Skyrim.esm", "Lux Via.esp", "Northern Roads.esp", "Lux Via - plugin.esp", "Northern Roads - Lux Via patch.esp", "Hold Border Guards Anniversary.esp"], [["NVNM", "rl", "24,084 bytes", "24,016 bytes", "24,104 bytes"]]],
      ["0FA257:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Hold Border Guards Anniversary.esp"], [["NVNM", "rl", "2,442 bytes", "2,442 bytes", "2,412 bytes"]]]]],
    ["The Great City of Falkreath.esp", "REFR", 5, [
      ["099BB9:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Falkreath.esp"], [0, ["DATA", "rw", "-34,071, -89,086, -3,064", "-34,071, -89,086, -30,000", "-35,486, -89,992, -3,030"]]],
      ["099BBA:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Falkreath.esp"], [0, ["DATA", "rw", "-33,836, -88,987, -3,080", "-33,836, -88,987, -30,000", "-35,307, -89,809, -3,046"]]],
      ["099BBB:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Falkreath.esp"], [0, ["DATA", "rw", "-33,502, -89,473, -3,098", "-33,502, -89,473, -30,000", "-35,087, -90,383, -3,000"]]]]],
    ["MMX452 Cliffside Inn.esp", "NAVM", 4, [
      ["100A21:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Northern Roads - Lux Via patch.esp", "MMX452 Cliffside Inn.esp"], [["NVNM", "rl", "7,218 bytes", "7,040 bytes", "7,218 bytes"]]],
      ["1020B1:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Northern Roads - Lux Via patch.esp", "MMX452 Cliffside Inn.esp"], [["NVNM", "rl", "19,586 bytes", "20,470 bytes", "20,058 bytes"]]],
      ["1020B4:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Northern Roads - Lux Via patch.esp", "MMX452 Cliffside Inn.esp"], [["NVNM", "rl", "10,466 bytes", "10,456 bytes", "10,466 bytes"]]]]],
    ["WhiterunValley3.esp", "REFR", 3, [
      ["018134:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "WhiterunValley3.esp"], [0, ["DATA", "rw", "28,845, -29,579, -900", "28,845, -29,579, -30,000", "28,845, -29,579, -900"]]],
      ["03AB97:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "WhiterunValley3.esp"], [0, ["DATA", "rw", "34,600, -10,823, -4,484", "34,600, -10,823, -30,000", "34,733, -10,659, -4,499"]]],
      ["03F628:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "WhiterunValley3.esp"], [0, ["DATA", "rw", "-78,891, 2,752, -4,730", "-78,891, 2,752, -30,000", "-78,890, 2,753, -4,730"]]]]],
    ["WhiterunClippingPatch.esp", "REFR", 3, [
      ["0424E3:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "WhiterunClippingPatch.esp"], [0, ["DATA", "rw", "15,936, -6,976, -4,460", "15,936, -6,976, -30,000", "15,936, -6,976, -4,461"]]],
      ["069816:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "WhiterunClippingPatch.esp"], [0, ["DATA", "rw", "17,029, -4,255, -3,966", "17,029, -4,255, -30,000", "17,020, -4,319, -3,969"]]],
      ["06981F:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "WhiterunClippingPatch.esp"], [0, ["DATA", "rw", "17,626, -4,434, -3,883", "17,626, -4,434, -30,000", "17,652, -4,473, -3,893"]]]]],
    ["Riften Expansion - CRF Patch.esp", "REFR", 3, [
      ["0AE640:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Riften Expansion - CRF Patch.esp"], [0, ["DATA", "rw", "179,017, -99,597, 10,743", "179,017, -99,597, -30,000", "179,269, -99,791, 10,748"]]],
      ["0E7D30:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Riften Expansion - CRF Patch.esp"], [0, ["DATA", "rw", "176,377, -101,087, 11,201", "176,377, -101,087, -30,000", "177,560, -101,526, 11,239"]]],
      ["0E7D32:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Riften Expansion - CRF Patch.esp"], [0, ["DATA", "rw", "175,830, -100,608, 11,196", "175,830, -100,608, -30,000", "177,454, -101,426, 11,215"]]]]],
    ["Hvislharan.esp", "REFR", 3, [
      ["0F157D:Skyrim.esm", ["Skyrim.esm", "unofficial skyrim special edition patch.esp", "Northern Roads.esp", "Settlements Expanded SE.esp", "Hvislharan.esp"], [0, ["DATA", "rw", "126,498, 78,929, -8,294", "126,498, 78,929, -30,000", "126,251, 78,784, -8,200"]]],
      ["0F1591:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Hvislharan.esp"], [0, ["DATA", "rw", "127,808, 77,244, -8,172", "127,808, 77,244, -30,000", "127,998, 77,227, -8,170"]]],
      ["0F15AE:Skyrim.esm", ["Skyrim.esm", "unofficial skyrim special edition patch.esp", "Northern Roads.esp", "Hvislharan.esp"], [0, ["DATA", "rw", "127,832, 76,637, -8,085", "127,832, 76,637, -30,000", "127,899, 76,615, -8,091"]]]]],
    ["DBSS_CRF_Patch_4.esp", "NAVM", 2, [
      ["015EBF:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "DBSS - Northern Roads patch.esp", "DBSS_CRF_Patch_4.esp"], [["NVNM", "rl", "1,472 bytes", "130 bytes", "1,514 bytes"]]],
      ["0E8928:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "cutting room floor.esp", "Northern Roads - CRF patch.esp", "DBSS_CRF_Patch_4.esp"], [["NVNM", "rl", "11,724 bytes", "11,724 bytes", "14,754 bytes"]]]]],
    ["The Great City of Solitude.esp", "REFR", 2, [
      ["031384:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Solitude.esp"], [0, ["DATA", "rw", "-56,041, 106,665, -13,723", "-56,041, 106,665, -30,000", "-55,958, 106,582, -13,723"]]],
      ["06885D:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "The Great City of Solitude.esp", "TGCoS Grand Solitude Patch.esp"], [0, ["DATA", "rw", "-71,310, 101,438, -10,133", "-71,310, 101,438, -30,000", "-71,207, 101,530, -10,093", "TGCoS Grand Solitude Patch.esp"]]]]],
    ["Oakwood Guard Overhaul.esp", "REFR", 2, [
      ["05C523:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Oakwood Guard Overhaul.esp"], [0, ["DATA", "rw", "-12,501, -64,312, 666", "-12,501, -64,312, -30,000", "-12,293, -64,141, 659"]]],
      ["05C525:Skyrim.esm", ["Skyrim.esm", "unofficial skyrim special edition patch.esp", "Northern Roads.esp", "Oakwood Guard Overhaul.esp"], [0, ["DATA", "rw", "-12,306, -64,293, 701", "-12,306, -64,293, -30,000", "-12,306, -64,293, 709"]]]]],
    ["Seasonal Landscapes - Unfrozen.esp", "REFR", 2, [
      ["0B8410:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Seasonal Landscapes - Unfrozen.esp"], [0, ["DATA", "rw", "135,102, 17,203, -12,568", "135,102, 17,203, -30,000", "135,102, 17,203, -12,603"]]],
      ["0B8411:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Seasonal Landscapes - Unfrozen.esp"], [0, ["DATA", "rw", "134,990, 17,200, -12,597", "134,990, 17,200, -30,000", "134,990, 17,200, -12,624"]]]]],
    ["Lux Via - Granite Hill patch.esp", "REFR", 2, [
      ["0EE284:Skyrim.esm", ["Skyrim.esm", "Lux Via.esp", "Northern Roads.esp", "Lux Via - plugin.esp", "Northern Roads - Lux Via patch.esp", "Lux Via - Granite Hill patch.esp", "Lux Via - Oakwood (Arthmoor).esp"], [0, ["DATA", "rw", "-49,420, -34,936, -3,712", "-49,420, -34,936, -30,000", "-49,421, -34,938, -3,645", "Lux Via - Oakwood (Arthmoor).esp"]]],
      ["0EE285:Skyrim.esm", ["Skyrim.esm", "Lux Via.esp", "Northern Roads.esp", "Lux Via - plugin.esp", "Northern Roads - Lux Via patch.esp", "Lux Via - Granite Hill patch.esp", "Lux Via - Oakwood (Arthmoor).esp"], [0, ["DATA", "rw", "-49,420, -34,936, -3,743", "-49,420, -34,936, -30,000", "-49,420, -34,936, -3,703", "Lux Via - Oakwood (Arthmoor).esp"]]]]],
    ["Rorikstead Guard Overhaul and Border Post.esp", "REFR", 1, [
      ["03F9BB:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Rorikstead Guard Overhaul and Border Post.esp"], [0, ["DATA", "rw", "-87,147, 11,553, -4,293", "-87,147, 11,553, -30,000", "-87,147, 11,553, -4,276"]]]]],
    ["Bandit Paradise.esp", "REFR", 1, [
      ["04248C:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Bandit Paradise.esp"], [0, ["DATA", "ul", "17,213, -10,941, -4,737", "17,213, -10,941, -30,000", "17,213, -10,941, -4,737"]]]]],
    ["DealingwithDaedra.esp", "REFR", 1, [
      ["04593B:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "DealingwithDaedra.esp"], [0, ["DATA", "rw", "-34,930, -32,036, -4,968", "-34,930, -32,036, -30,000", "-34,930, -32,036, -4,968"]]]]],
    ["COTN Morthal - Expanded Towns and Cities - Morthal Patch.esp", "REFR", 1, [
      ["077E84:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "COTN - Morthal.esp", "ETaC - Morthal.esp", "Northern Roads - COTN Morthal Patch.esp", "COTN Morthal - Expanded Towns and Cities - Morthal Patch.esp"], [0, ["DATA", "rw", "-38,326, 63,527, -13,920", "-38,326, 63,527, -30,000", "-38,283, 63,606, -13,920"]]]]],
    ["Hold Border Guards Anniversary.esp", "REFR", 1, [
      ["08CD5B:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Hold Border Guards Anniversary.esp"], [0, ["DATA", "rw", "903, 84,469, -11,232", "903, 84,469, -30,000", "919, 84,407, -11,232"]]]]],
    ["KvHarborside [PATCH - SSkwy.TGCoS].esp", "REFR", 1, [
      ["0E9CB7:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "JK's Solitude Outskirts.esp", "KvHarborside [PATCH - SSkwy.TGCoS].esp"], [0, ["DATA", "rw", "-63,360, 101,040, -13,186", "-63,360, 101,040, -30,000", "-63,377, 101,060, -13,186"]]]]],
    ["Lux Orbis - Markarth Entrance and Farm overhaul patch.esp", "REFR", 1, [
      ["0EDCFE:Skyrim.esm", ["Skyrim.esm", "Lux Via - Markarth Entrance and Farm Overhaul.esp", "Lux Via.esp", "Northern Roads.esp", "Lux Via - plugin.esp", "JKs GGs Markarth Outskirts.esp", "JKs GGs Markarth Outskirts - Lux Via patch.esp", "Northern Roads - Markarth Outskirts patch.esp", "Northern Roads - JK's + GG's Markarth Outskirts patch.esp", "Lux Orbis - Markarth Entrance and Farm overhaul patch.esp"], [0, ["DATA", "rw", "-160,725, 3,215, -5,201", "-160,725, 3,215, -30,000", "-160,725, 3,215, -5,213"]]]]],
    ["mihailhandicappedcitizens.esp", "REFR", 1, [
      ["0F164B:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "mihailhandicappedcitizens.esp"], [0, ["DATA", "ul", "110,664, 99,697, -9,035", "110,664, 99,697, -30,000", "110,664, 99,697, -9,035"]]]]],
    ["Dlizzio's Mesh Fixes.esp", "REFR", 1, [
      ["02C62F:Dragonborn.esm", ["Dragonborn.esm", "Northern Roads.esp", "Dlizzio's Mesh Fixes.esp"], [["XESP", "uw", "nothing", "hidden for good", "nothing"], ["DATA", "ul", "33,541, 27,273, 508", "33,541, 27,273, -30,000", "33,541, 27,273, 508"]]]]],
    ["FS_BlackreachGrass.esp", "LAND", 25, [
      ["01F002:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "FS_BlackreachGrass.esp"], [["VHGT", "ul", "the old height", "changed by your mod", "the old height"]]],
      ["01F007:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "FS_BlackreachGrass.esp"], [["VHGT", "ul", "the old height", "changed by your mod", "the old height"]]],
      ["01F008:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "FS_BlackreachGrass.esp"], [["VHGT", "ul", "the old height", "changed by your mod", "the old height"]]]]],
    ["Complementary Grass Fixes.esp", "LAND", 6, [
      ["00810A:Skyrim.esm", ["Skyrim.esm", "Update.esm", "Northern Roads.esp", "Complementary Grass Fixes.esp"], [["VTXT", "ul", "the old blend", "changed by your mod", "the old blend"]]],
      ["00A497:Skyrim.esm", ["Skyrim.esm", "Update.esm", "Northern Roads.esp", "Complementary Grass Fixes.esp"], [["VTXT", "ul", "the old blend", "changed by your mod", "the old blend"]]],
      ["00A525:Skyrim.esm", ["Skyrim.esm", "Update.esm", "Northern Roads.esp", "Complementary Grass Fixes.esp"], [["VTXT", "ul", "the old blend", "changed by your mod", "the old blend"]]]]],
    ["Seasonal Landscapes - Unfrozen.esp", "LAND", 1, [
      ["007EC0:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Seasonal Landscapes - Unfrozen.esp"], [["VHGT", "ul", "the old height", "changed by your mod", "the old height"]]]]],
    ["WhiterunValley3.esp", "LAND", 1, [
      ["00A61E:Skyrim.esm", ["Skyrim.esm", "Update.esm", "Northern Roads.esp", "WhiterunValley3.esp"], [["VTXT", "ul", "the old blend", "changed by your mod", "the old blend"]]]]],
    ["RoriksteadBasaltCliffs.esp", "LAND", 1, [
      ["00A9B7:Skyrim.esm", ["Skyrim.esm", "Update.esm", "Northern Roads.esp", "WhiterunValley3.esp", "Landscape Fixes For Grass Mods.esp", "Complementary Grass Fixes.esp", "Northern Roads - Landscape Fixes for Grass Mods patch.esp", "RoriksteadBasaltCliffs.esp"], [["VTXT", "ul", "the old blend", "changed by your mod", "the old blend"]]]]],
    ["Complementary Grass Fixes - CRF Patch.esp", "LAND", 1, [
      ["00AA6F:Skyrim.esm", ["Skyrim.esm", "Northern Roads.esp", "Northern Roads - Lux Via patch.esp", "Landscape Fixes For Grass Mods.esp", "Complementary Grass Fixes.esp", "Northern Roads - Landscape Fixes for Grass Mods patch.esp", "Northern Roads - Lux Via - LFFGM patch.esp", "Complementary Grass Fixes - CRF Patch.esp"], [["ATXT", "ul", "the old textures", "1 added", "the old textures"]]]]],
  ];
  const ROADS_WANTED = [
    ["Northern Roads - Lux Via patch.esp", "REFR", 419, [
      ["01EDD2:Skyrim.esm", ["Skyrim.esm", "Lux Via.esp", "Northern Roads.esp", "Northern Roads - Lux Via patch.esp"], [["flags", "uw", "yes", "switched off", "yes"], ["XESP", "uw", "nothing", "hidden for good", "nothing"], ["DATA", "uw", "-148,376, 10,816, -6,887", "-148,376, 10,816, -30,000", "-148,376, 10,816, -6,887"]]],
      ["0300EB:Skyrim.esm", ["Skyrim.esm", "Natural Waterfalls.esp", "Northern Roads.esp", "Northern Roads - Lux Via patch.esp"], [["DATA", "uw", "106,166, -60,447, 9,709", "105,901, -60,379, 9,709", "106,166, -60,447, 9,709"]]]]],
  ];
  const AI_REFR = [
    ["ETaC - Riverwood.esp", "REFR", 2, [
      ["0A93B4:Skyrim.esm", ["Skyrim.esm", "AI Overhaul.esp", "ETaC - Riverwood.esp"], [0, ["DATA", "rw", "23,731, -42,691, 285", "23,731, -42,691, -30,000", "23,731, -42,691, 271"]]],
      ["0A93B5:Skyrim.esm", ["Skyrim.esm", "AI Overhaul.esp", "ETaC - Riverwood.esp"], [0, ["DATA", "rw", "19,746, -46,292, 174", "19,746, -46,292, -30,000", "19,746, -46,292, 160"]]]]],
    ["OwnCivilWar.esp", "REFR", 1, []],
    ["1B04ExtraNPCs.esp", "REFR", 1, [
      ["09C9DD:Skyrim.esm", ["Skyrim.esm", "unofficial skyrim special edition patch.esp", "Ultimate Markarth Expanded.esp", "3DNPC.esp", "AI Overhaul.esp", "3DNPC - AI Overhaul patch.esp", "1B04ExtraNPCs.esp"], [0, ["DATA", "uh", "-175,154, 5,608, -2,796", "-175,163, 5,610, -2,796", "-175,154, 5,608, -2,796"]]]]],
    ["Ivy Riverwood Overhaul - ETAC Riverwood Patch.esp", "REFR", 1, [
      ["0AAA10:Skyrim.esm", ["Skyrim.esm", "AI Overhaul.esp", "Ivy Riverwood Overhaul - ETAC Riverwood Patch.esp"], [["XOWN", "ul", "none", "01347C:Skyrim.esm", "none"], ["DATA", "rw", "20,343, -42,093, -234", "20,344, -42,104, -247", "20,268, -42,202, -244"]]]]],
  ];
  const AI_WANTED = [
    ["COTN Falkreath - AI Overhaul patch.esp", "REFR", 69, [
      ["0CF01A:Skyrim.esm", ["Skyrim.esm", "COTN - Falkreath.esp", "AI Overhaul.esp", "COTN Falkreath - AI Overhaul patch.esp"], [["DATA", "rw", "-31,277, -88,372, -3,025", "-31,258, -88,369, -3,025", "-31,022, -88,555, -3,088"]]],
      ["07274C:AI Overhaul.esp", ["AI Overhaul.esp", "COTN Falkreath - AI Overhaul patch.esp"], [["flags", "rw", "yes", "yes", "switched off"]]],
      ["072755:AI Overhaul.esp", ["AI Overhaul.esp", "COTN Falkreath - AI Overhaul patch.esp"], [["flags", "rw", "yes", "yes", "switched off"]]],
      ["07275E:AI Overhaul.esp", ["AI Overhaul.esp", "COTN Falkreath - AI Overhaul patch.esp"], [["flags", "rw", "yes", "yes", "switched off"]]]]],
  ];

  const G = "Skyrim.esm", AI = "AI Overhaul.esp", MIM = "More idle markers.esp", U = "unofficial skyrim special edition patch.esp";
  const AI_CARDS = [
    { verdict: "wanted", wanted: "both", plugin: "DragonbridgeSouthSide.esp", type: "PACK", why: "Both mods changed this routine. The later one is used.", rows: [
      ["02EBF9:Skyrim.esm", [G, AI, "DragonbridgeSouthSide.esp"], [["Greets the player", "ul", "yes", "no", "yes"]], "", "DragonBridgeFamily2Eat18x4"]] },
    { verdict: "look", plugin: "TSOS Refined USSEP patch.esp", type: "NPC_", why: "Entries your mod added are gone, and some it took out are back.", tale: { what: "Hern in Half-Moon Mill", had: "which daily routines this person follows", notice: "Hern may be in other places at some times of the day." }, rows: [
      ["01367B:Skyrim.esm", [G, "Dawnguard.esm", U, AI, "TSOSRefined.esp", "TSOS Refined USSEP patch.esp", "Synthesis.esp"], [["AI schedules", "pl", "8", "2 added, 2 taken out", "the 2 are missing"]], "Hern", "Hern"]] },
    ...AI_REFR.filter((c) => c[0] !== "OwnCivilWar.esp").map(([plugin, type, records, rows]) => /^Ivy/.test(plugin)
      ? { verdict: "look", plugin, type, records, why: "Your mod gave this object an owner. The later plugin does not carry it.", tale: { what: "A spot near Riverwood where people fetch water with a bucket", had: "who may use it", notice: "Somebody else may use it. Nothing breaks." }, rows }
      : { verdict: "harmless", plugin, type, records, why: "Your mod switched this leaning spot off. This plugin puts it back.", tale: { what: "A spot where people lean on a railing", happened: `AI Overhaul SSE had hidden it. ${plugin.replace(/\.es[mpl]$/i, "")} shows it again.`, notice: "Now and then somebody leans on the railing there again." }, rows }),
    { verdict: "look", plugin: "OwnCivilWar.esp", type: "REFR", cannot: CANNOT.script, why: "Your mod filled in a script setting on this trigger. The later plugin leaves it out.", tale: { what: "An invisible trigger", had: "the settings of its script", notice: DONT_KNOW }, rows: [
      ["0805F1:Skyrim.esm", [G, AI, "OwnCivilWar.esp"], [["Script setting myQuest", "pl", "old value", "set by your mod", "your value missing"]]]] },
    ...AI_WANTED.map(([plugin, type, records, rows]) => ({ verdict: "wanted", wanted: "known", plugin, type, records, why: "This patch was made for your mod. It knows your version and changes it on purpose.", rows })),
    { verdict: "wanted", wanted: "known", plugin: "TSOSRefined.esp", type: "NPC_", records: 82, why: "This plugin dropped your change, but Synthesis put it back. Your version is in the game for these fields.", rows: [
      ["01327D:Skyrim.esm", [G, U, AI, "TSOSRefined.esp", "TSOS Refined USSEP patch.esp", "Synthesis.esp"], [["AI schedules", "uw", "3", "your schedule added", "your schedule is there again", "Synthesis.esp"]], "Geimund", "Geimund"]] },
    { verdict: "wanted", wanted: "known", plugin: "Synthesis.esp", type: "NPC_", records: 76, why: "A patcher rebuilt these records from your version.", rows: [] },
    { verdict: "wanted", wanted: "both", plugin: MIM, type: "PACK", records: 10, why: "Both mods changed these routines. The later one is used.", rows: [
      ["0354EE:Skyrim.esm", [G, AI, MIM], [["Start and length", "ul", "any hour, all day", "07:00, for 1,200 minutes", "any hour, all day"]], "", "MarkarthInnkeeper0x24Package"],
      ["044355:Skyrim.esm", [G, AI, MIM], [["Extra condition", "ul", "none", "1 added", "none"], ["Extra place", "ul", "none", "within 1,500 units of where they stand", "none"]], "", "RiftenInnkeeperPackage0x0"],
      ["046767:Skyrim.esm", [G, AI, MIM], [["Idle animations", "ul", "none", "4", "none"]], "", "MS03PreLouisLetrushBeePackage"],
      ["0AF0F0:Skyrim.esm", [G, AI, MIM], [["Idle animations", "ul", "none", "3", "none"]], "", "MG01FaraldaWaitOutsideCollege"],
      ["0B9987:Skyrim.esm", [G, AI, MIM], [["Idle animations", "ul", "none", "2", "none"]], "", "HirelingMarcurioSandbox"],
      ["0B998B:Skyrim.esm", [G, "cutting room floor.esp", AI, MIM], [["Idle animations", "ul", "none", "3", "none"]], "", "HirelingJanessaSandbox"],
      ["0656E4:Skyrim.esm", [G, AI, MIM], [["Distance from the place", "rw", "500", "256", "0"]], "", "HirelingErikRoriksteadInn"]] },
    { verdict: "wanted", wanted: "both", plugin: MIM, type: "REFR", records: 2, why: "Both mods gave these objects an owner. The later one is used.", rows: [
      ["046BA4:Skyrim.esm", [G, AI, MIM], [["XOWN", "rw", "none", "013365:Skyrim.esm", "05091B:Skyrim.esm"]]]] },
    { verdict: "harmless", plugin: "Dousing Off - Lux Orbis Patch.esp", type: "CELL", records: 2, why: "Only map height data the editor saves by itself. You will not see it in the game.", rows: [] },
    { verdict: "harmless", plugin: MIM, type: "PACK", records: 2, why: "Only a counter written by the editor.", rows: [] },
    { side: "wins", verdict: "look", plugin: "WhiterunValley3.esp", type: "PACK", records: 1, why: "The other mod gave this schedule one day of the week. Your mod has the game's own version.", rows: [
      ["02C91C:Skyrim.esm", [G, "WhiterunValley3.esp", AI], [["Start", "ul", "09:00", "09:00, on one day of the week only", "09:00"]], "", "WhiterunAhlamTemplePackage9x12"]] },
    { side: "wins", verdict: "look", plugin: "Ultimate Markarth Expanded.esp", type: "PACK", records: 1, why: "The other mod moved these hours. Your mod has the game's own version.", rows: [
      ["0354F0:Skyrim.esm", [G, "Ultimate Markarth Expanded.esp", AI], [["Start and length", "ul", "09:00, for 660 minutes", "14:00, for 300 minutes", "09:00, for 660 minutes"]], "", "MarkarthHrokiSandboxMarket9x11Package"]] },
    { side: "wins", verdict: "look", plugin: U, type: "QUST", records: 1, why: "Your mod does not carry script links the unofficial patch added to this quest.", rows: [
      ["0368D8:Skyrim.esm", [G, U, AI], [["Script links", "pl", "as in the game", "links added", "added links missing"]], "Riften Dialogue", "DialogueRiften"]] },
    { side: "wins", verdict: "look", plugin: "Ultimate Markarth.esp", type: "NPC_", records: 1, why: "The other mod added a group to this person. Your mod does not carry it.", rows: [
      ["0133B4:Skyrim.esm", [G, "Ultimate Markarth.esp", AI, "Synthesis.esp"], [["Groups", "ul", "6", "1 added", "6, the added one missing"]], "Rhiada", "Rhiada"]] },
    { side: "wins", verdict: "look", plugin: U, type: "NPC_", records: 1, why: "The unofficial patch added a schedule to this person. Your mod does not carry it.", rows: [
      ["013654:Skyrim.esm", [G, U, AI, "Synthesis.esp"], [["AI schedules", "pl", "3", "1 added", "3, the added one missing"]], "Narri", "Narri"]] }
  ];

  const ROAD_WHY = { REFR: "Your mod removed old road pieces. This plugin puts them back.", NAVM: "Both mods redrew where people can walk. Only the later map is used, so people may walk badly on your new road.",
    LAND: "Puts the ground from before your mod back." };
  const ROAD_CARDS = [
    ...look(ROADS_LOOK, ROAD_WHY),
    ...ROADS_WANTED.map(([plugin, type, records, rows]) => ({ verdict: "wanted", wanted: "known", plugin, type, records, why: "This patch was made for your mod.", rows })),
    { verdict: "wanted", wanted: "known", plugin: "Northern Roads - Landscape Fixes for Grass Mods patch.esp", type: "LAND", records: 286, why: "This patch was made for your mod.", rows: [] },
    { verdict: "wanted", wanted: "known", plugin: "Groundskeeper.esp", type: "LAND", records: 210, why: "This plugin lists your mod as a master, so it was built on your version.", rows: [] },
    { verdict: "wanted", wanted: "both", plugin: "WhiterunValley3.esp", type: "REFR", records: 48, why: "Both mods changed these on purpose. The later one is used.", rows: [
      ["03AAE5:Skyrim.esm", [G, "Northern Roads.esp", "WhiterunValley3.esp"], [["flags", "xw", "yes", "yes", "switched off"]]]] },
    { verdict: "wanted", wanted: "both", plugin: "Seasonal Landscapes - Unfrozen.esp", type: "LAND", records: 38, why: "Both mods painted this ground. The later one is used.", rows: [
      ["004DAE:Skyrim.esm", [G, "Northern Roads.esp", "Seasonal Landscapes - Unfrozen.esp"], [["VTXT", "pw", "the old blend", "changed by your mod", "changed by the later mod"]]]] },
    { verdict: "harmless", plugin: "Northern Roads - Markarth Outskirts patch.esp", type: "REFR", records: 21, why: "Only data the editor saves by itself.", rows: [] }
  ];

  const OCW = "OwnCivilWar.esp", script = (label) => [[`Script setting ${label}`, "ul", "not set", "set", "not set"]];
  const OCW_CARDS = [
    { verdict: "look", plugin: "Favor Quests Seperated - USSEP Patch.esp", type: "QUST", why: "Does not carry the objective, the stage and the script links your mod added to this quest.", rows: [
      ["087C21:Skyrim.esm", [G, U, OCW, "Civil War Defense for OCW.esp", "Favor Quests Seperated - USSEP Patch.esp"], [["Objectives", "pl", "5", "your objective added", "5, yours missing"], ["Script links", "pl", "as in the game", "2 added", "yours missing"]], "The Battle for <Alias=Fort>", "CWFortSiegeCapital"]] },
    { verdict: "look", plugin: "Khajiit Has Tents.esp", type: "REFR", cannot: CANNOT.script, why: "Script settings your mod added to this trigger are missing.", rows: [["0918C9:Skyrim.esm", [G, OCW, "Khajiit Has Tents.esp"], script("disableWhenDone")]] },
    { verdict: "look", plugin: "JK's Markarth Outskirts.esp", type: "REFR", cannot: CANNOT.script, why: "Script settings your mod added to this trigger are missing.", rows: [["09B96A:Skyrim.esm", [G, OCW, "JK's Markarth Outskirts.esp"], script("disableWhenDone"), "", "CWSiegeAttackTrigger6Markarth"]] },
    { verdict: "look", plugin: "Socalista Solitude.esp", type: "REFR", cannot: CANNOT.script, why: "A script setting your mod added to this trigger is missing.", rows: [["0FF151:Skyrim.esm", [G, OCW, "Socalista Solitude.esp"], script("prereqStageOPT")]] },
    { verdict: "look", plugin: "NW_Sons_of_Skyrim.esp", type: "NPC_", why: "Your mod gave this soldier a name. The later plugin leaves it empty.", rows: [
      ["063F3A:Skyrim.esm", [G, OCW, "Civil War Defense for OCW.esp", "NW_Sons_of_Skyrim.esp"], [["Name", "ul", "none", "Markarth Auxiliary Soldier", "none"]], "Markarth Auxiliary Soldier", "CWSiegeMarkarthImperialSoldier"]] },
    { verdict: "wanted", wanted: "known", plugin: "Civil War Defense for OCW.esp", type: "INFO", records: 111, why: "This plugin was built on your mod and changes these lines on purpose.", rows: [] },
    { verdict: "wanted", wanted: "known", plugin: "Civil War Defense for OCW.esp", type: "SMQN", records: 21, why: "This plugin was built on your mod.", rows: [] },
    { verdict: "harmless", plugin: "Civil War Defense for OCW.esp", type: "DIAL", records: 8, why: "Only a counter written by the editor.", rows: [] },
    { side: "wins", verdict: "look", plugin: AI, type: "REFR", cannot: CANNOT.script, why: "Your mod does not carry a script setting the other mod filled in.", rows: [["0805F1:Skyrim.esm", [G, AI, OCW], [["Script setting myQuest", "pl", "old value", "set by the other mod", "that value missing"]]]] }
  ];

  const TH = "Thaumaturgy.esp", ZP = "Zuber's Patch.esp";
  const THAUM_CARDS = [
    { verdict: "look", plugin: ZP, type: "ARMO", records: 128, why: "Gives these pieces the enchantment they had before your mod.", rows: [
      ["0290AE:Dragonborn.esm", ["Dragonborn.esm", TH, ZP], [["Enchantment", "ul", "0AD460:Skyrim.esm", "07A10D:Skyrim.esm", "0AD460:Skyrim.esm"]], "Stalhrim Light Armor of Major Mending"]] },
    { verdict: "look", plugin: "cutting room floor.esp", type: "ARMO", records: 2, why: "Puts the old price back.", rows: [
      ["0290FF:Dragonborn.esm", ["Dragonborn.esm", TH, "cutting room floor.esp"], [["Value", "ul", "450", "465", "450"]], "Stalhrim Light Helmet of Waterbreathing"],
      ["029251:Dragonborn.esm", ["Dragonborn.esm", TH, "cutting room floor.esp"], [["Value", "ul", "1,050", "1,135", "1,050"]], "Stalhrim Heavy Helmet of Waterbreathing"]] },
    { verdict: "look", plugin: ZP, type: "WEAP", records: 439, tier: 3, why: "Gives these weapons their old names back. Only the name differs.", rows: [
      ["0C3DE4:Skyrim.esm", [G, TH, ZP], [["Name", "ul", "Reverent Imperial Sword", "Hallowed Imperial Sword", "Reverent Imperial Sword"]], "Hallowed Imperial Sword"]] },
    { verdict: "wanted", wanted: "both", plugin: ZP, type: "ARMO", records: 200, why: "Both mods renamed these on purpose. The later one is used.", rows: [
      ["029094:Dragonborn.esm", ["Dragonborn.esm", TH, ZP], [["Name", "rw", "Stalhrim Boots of Brawn", "Stalhrim Light Boots of Major Strength", "Stalhrim Light Boots of Brawn"]], "Stalhrim Light Boots of Major Strength"]] },
    { verdict: "wanted", wanted: "both", plugin: "PrvtI_HeavyArmory.esp", type: "WEAP", records: 24, why: "Both mods changed these on purpose. The later one is used.", rows: [
      ["0ABB0D:Skyrim.esm", [G, TH, "PrvtI_HeavyArmory.esp"], [["Name", "rw", "Imperial Bow of Dismay", "Imperial Bow of Fear", "Iron Bow of Dismay"]], "Imperial Bow of Fear"]] },
    { verdict: "wanted", wanted: "known", plugin: "PG_1.esp", type: "ARMO", records: 33, why: "A patcher rebuilt these records from your version.", rows: [] },
    { verdict: "harmless", plugin: ZP, type: "WEAP", records: 202, why: "Only data the editor saves by itself.", rows: [] },
    { verdict: "harmless", plugin: "Thaumaturgy - Constellations Firmament merge.esp", type: "LVLI", records: 102, why: "Only data the editor saves by itself.", rows: [] }
  ];

  // made up, for size only: cards per kind and records per card as measured on the unofficial patch
  function big() {
    const PLUGIN = "Old Town Fixes.esp", cards = [];
    const per = { REFR: [[69, 27, 15, 12, 11, 9, 8, 8, 7, 7, 6, 6, 5, 5, 5, 4, 4, 4, 4, 3, 3, 3, 3, 3, 3, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2], 38], NAVM: [[18, 12, 10, 8, 7, 6, 5, 5, 4, 4, 4, 3, 3, 3, 3, 3, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2], 32],
      INFO: [[21, 15, 15, 13, 10, 8, 6, 5, 4, 3, 3, 2, 2, 2], 15], QUST: [[7, 6, 4, 3, 3, 2, 2, 2, 2, 2], 25], ACHR: [[6, 4, 3, 2, 2, 2, 2], 16], PACK: [[3, 2], 2], DIAL: [[2], 3], SCEN: [[], 1], SMQN: [[], 1],
      MGEF: [[9, 5, 2], 4], CONT: [[4, 2], 4], RACE: [[3, 2], 4], NPC_: [[4, 2], 4], SPEL: [[2], 2], CELL: [[3, 2], 2], ARMO: [[2], 2], WEAP: [[], 2], OTFT: [[4], 0], ARMA: [[3], 3], WRLD: [[2], 4] };
    let k = 0;
    for (const [type, [many, single]] of Object.entries(per))
      for (const records of many.concat(Array(single).fill(1))) {
        const plugin = `Town Pack ${String(++k).padStart(3, "0")}.esp`, id = (0x20000 + k * 97).toString(16).toUpperCase().padStart(6, "0") + ":Skyrim.esm";
        const f = type === "REFR" || type === "ACHR" ? [0] : type === "NAVM" ? [["NVNM", "rl", "2,442 bytes", "2,460 bytes", "2,412 bytes"]] : [["Conditions", "ul", "2", "1 added", "2"]];
        cards.push({ verdict: "look", plugin, type, records, why: type === "NAVM" ? ROAD_WHY.NAVM : "Loaded later and still has the version from before your mod.", rows: [[id, [G, PLUGIN, plugin], f]] });
      }
    return mod("Old Town Fixes", PLUGIN, 56425, { look: null, wanted: 8384, wanted_known: 7100, wanted_both: 1284, harmless: 1953, look_cards: 0 }, counts(0, 0, 310, 95, 40), cards);
  }

  const POOL = {
    "AI Overhaul SSE": () => mod("AI Overhaul SSE", AI, 1522, counts(3, 3, 568, 28, 13), counts(19, 13, 11, 13, 1), AI_CARDS),
    "Northern Roads": () => mod("Northern Roads", "Northern Roads.esp", 13012, { look: null, wanted: 2370, wanted_known: 2099, wanted_both: 271, harmless: 62, look_cards: 0 }, counts(8, 0, 1210, 109, 218), ROAD_CARDS),
    "Open Civil War SSE": () => mod("Open Civil War SSE", OCW, 451, counts(5, 5, 211, 3, 10), counts(1, 1, 0, 0, 0), OCW_CARDS),
    "Thaumaturgy": () => mod("Thaumaturgy", TH, 6220, counts(569, 3, 44, 235, 324), counts(29, 0, 60, 73, 216), THAUM_CARDS),
    "ISC - Cleaned ESP": () => mod("ISC - Cleaned ESP", "Immersive Sounds - Compendium.esp", 1320, counts(0, 0, 14, 32, 0), counts(0, 0, 70, 22, 0), [
      { verdict: "wanted", wanted: "both", plugin: "Natural Waterfalls - Sounds.esp", type: "SNDR", records: 32, why: "Both mods changed these sounds. The later one is used.", rows: [] }]),
    "Lanterns of the Reach": () => mod("Lanterns of the Reach", "Reach Lanterns.esp", 0, counts(0, 0, 0, 0, 0), counts(0, 0, 0, 0, 0), []),
    "Old Town Fixes": big
  };
  const PLUGINS = { "AI Overhaul SSE": [AI], "Cutting Room Floor": ["cutting room floor.esp"], "ISC - Cleaned ESP": ["Immersive Sounds - Compendium.esp"], "Lanterns of the Reach": ["Reach Lanterns.esp"],
    "Lux Via": ["Lux Via.esp", "Lux Via - plugin.esp"], "Northern Roads": ["Northern Roads.esp"], "Old Town Fixes": ["Old Town Fixes.esp"], "Open Civil War SSE": [OCW], "Thaumaturgy": [TH] };

  const parse = (v) => typeof v === "string" ? JSON.parse(v) : v;
  // what `clashes read --mod` leaves behind: these mods in the summary, a row file each
  function put(files, names) {
    const s = parse(files[SUMMARY]) || { format: "concord-record-clashes/1", taken: TAKEN, profile: "Main playthrough", rule_version: 1, plugins: 3767, records: 3276534, different: 2823172, shared: 309962, shared_by_three: 54352,
      list_key: "sample-list", mods: [], not_checked: [], mod_group_problems: [] };
    for (const name of names) {
      if (!POOL[name]) return name;
      const r = POOL[name]();
      s.mods = s.mods.filter((m) => m.mod !== name).concat(r.summary);
      files["state\\" + r.summary.rows.replace(/\//g, "\\")] = r.rows.map((x) => JSON.stringify(x)).join("\n") + "\n";
    }
    files[SUMMARY] = s;
    return null;
  }
  const only = (...names) => (files) => { delete files[SUMMARY]; put(files, names); };
  put(S.files, ["AI Overhaul SSE", "Northern Roads"]);

  const drop = (files) => Object.keys(files).filter((k) => /record-clashes/.test(k)).forEach((k) => delete files[k]);
  S.scenarios.empty = (S.scenarios.empty || []).concat(drop);
  S.scenarios["rc-none"] = [(f) => { f[SUMMARY].mods = []; }];
  S.scenarios["rc-reading"] = [drop];
  S.scenarios["rc-noclash"] = [only("Lanterns of the Reach", "ISC - Cleaned ESP")];
  S.scenarios["rc-quiet"] = [only("AI Overhaul SSE", "Lanterns of the Reach", "ISC - Cleaned ESP")];
  S.scenarios["rc-unreadable"] = [only("AI Overhaul SSE"), (f) => {
    f[SUMMARY].not_checked = [{ plugin: "Broken Bridge.esp", mod: "Broken Bridge", why: "the file ends in the middle of a record" }, { plugin: "Winter Fields.esp", mod: "Winter Fields", why: "the packed data of these records cannot be opened", records: 3 }];
    f[SUMMARY].mod_group_problems = ["Winter Fields.modgroups, line 4: \"%Winter Fields.esp\" starts with a mark Concord does not know"];
  }];
  S.scenarios["rc-changed"] = [only("AI Overhaul SSE")];
  S.scenarios["rc-old"] = [only("AI Overhaul SSE"), (f) => { f[SUMMARY].mods = f[SUMMARY].mods.map((m) => ({ ...m, cards: m.cards.map(({ tale, ...c }) => c) })); }];
  S.scenarios["rc-running"] = [only("AI Overhaul SSE")];
  S.scenarios["rc-big"] = [only("Old Town Fixes")];
  S.scenarios["rc-decided"] = [only("AI Overhaul SSE"), (f) => {
    decide(f, "AI Overhaul SSE", (r) => r.id.startsWith("0AAA10"), "fine");
    decide(f, "AI Overhaul SSE", (r) => r.id.startsWith("0805F1") && r.side === "loses", "later");
    decide(f, "AI Overhaul SSE", (r) => r.id.startsWith("01367B"), "fine", "an older fingerprint");
  }];
  S.scenarios["rc-moved"] = [only("AI Overhaul SSE")];
  // a patch in place, one of its records changed since, one answer not in it yet
  S.scenarios["rc-patch"] = [only("Northern Roads"), (f) => {
    const can = String(f["state\\record-clashes\\Northern Roads.jsonl"]).split("\n").filter(Boolean).map((l) => JSON.parse(l)).filter((r) => !r.cannot_fix && r.card.startsWith("loses|look") && f[SUMMARY].mods[0].cards.find((c) => c.id === r.card).fixable);
    can.slice(0, 3).forEach((r, k) => decide(f, "Northern Roads", (x) => x === r || x.id === r.id && x.card === r.card, "mine", k === 1 ? "an older fingerprint" : null));
    f[PATCH] = { id: "rc-20261221-090000", when: "2026-12-21T09:00:00", plugin: NAME + ".esp", records: 2, edits: 3, answers: mineOf(f).slice(0, 2).map((d) => d.id) };
  }];
  S.startJobs = Object.assign(S.startJobs || {}, { "rc-reading": [{ id: "job-1", title: "Record clashes: AI Overhaul SSE", state: "running", started: "2026-12-22T17:39:50", steps: [{ id: "clashes", label: "Record clashes: AI Overhaul SSE", state: "running" }], log: [], stdout: [] }] });

  // decisions\record-clashes.json (concord-record-clash-decisions/1): one line per record
  function decide(files, name, pick, value, print) {
    const d = parse(files[DECISIONS]) || { format: "concord-record-clash-decisions/1", items: [] };
    const rows = String(files[`state\\record-clashes\\${name}.jsonl`] || "").split("\n").filter(Boolean).map((l) => JSON.parse(l)).filter(pick);
    for (const r of rows) {
      const id = `${name}|${r.id}|${later(r)}`;
      d.items = d.items.filter((x) => x.id !== id);
      if (value !== "clear") d.items.push({ id, value, now: print || r.fingerprint, when: "2026-12-22T17:50:00", card: r.card });
    }
    files[DECISIONS] = d;
    return rows.length;
  }
  const later = (r) => r.card.split("|")[2];

  // `clashes fix` (ProgramClashFix.cs): the preview under "preview" (ClashFixPreview), with --yes the session. The patch in
  // place is kept in state\\rc-patch.json with the ids it was made from
  const PATCH = "state\\rc-patch.json", NAME = "Concord - Record Choices Patch";
  const mineOf = (files) => ((parse(files[DECISIONS] || "null") || { items: [] }).items).filter((d) => d.value === "mine");
  function patchState(files) {
    const p = parse(files[PATCH] || "null"), mine = mineOf(files).map((d) => d.id);
    return { patch: p ? { id: p.id, when: p.when, plugin: p.plugin, mod: NAME, on: false, records: p.records, edits: p.edits, can_undo: true, why: "", notes: p.notes || [] } : null,
      waiting: mine.filter((i) => !p || !p.answers.includes(i)).length, extra: p ? p.answers.filter((i) => !mine.includes(i)).length : 0 };
  }
  function fixPreview(files, a) {
    const only = Object.assign({}, files, { [DECISIONS]: JSON.stringify(parse(files[DECISIONS] || "null") || { items: [] }) }), mod = opt(a, "--mod"), card = opt(a, "--card"), rec = opt(a, "--record");
    const drop = a.includes("--drop"), k = mod ? decide(only, mod, (r) => (!card || r.card === card) && (!rec || r.id === rec), drop ? "clear" : "mine") : 1;
    if (!k) return null;
    const records = new Map(), skipped = [], ids = [];
    for (const d of mineOf(only)) {
      const [m, id] = d.id.split("|"), r = String(files[`state\\record-clashes\\${m}.jsonl`] || "").split("\n").filter(Boolean).map((l) => JSON.parse(l)).find((x) => x.id === id);
      const skip = (why, changed) => skipped.push({ id: d.id, mod: m, record: id, type: r ? r.type : "", why, changed: !!changed });
      if (!r) { skip("It is not changed by two plugins in your list any more.", true); continue; }
      if (d.now !== r.fingerprint) { skip("Changed since you decided. Look at it again.", true); continue; }
      if (r.cannot_fix) { skip(r.cannot_fix); continue; }
      if (!records.has(id)) records.set(id, { id, form_id: "0x" + id.slice(0, 6), type: r.type, editor_id: r.editor_id, name: r.name, base: r.chain[r.chain.length - 1], fields: [], left_out: [] });
      records.get(id).fields.push(...r.fields.filter((x) => x.verdict !== "harmless").map((x) => ({ field: x.field, label: x.label, old: x.now, new: x.mine, added: x.lost_added, removed: x.lost_removed, mod: m, from: r.mine })));
      ids.push(d.id);
    }
    const list = [...records.values()], old = parse(files[PATCH] || "null"), remove = !list.length && !!old;
    return { files: only, ids, preview: { patch: { refusal: list.length || remove ? null : "None of your answers can be written right now.", mod_name: NAME, plugin: NAME + ".esp", records: list.length, edits: list.reduce((n, r) => n + r.fields.length, 0),
      notes: list.some((r) => r.type === "NPC_") ? ["Put the patch before Synthesis.esp in MO2, then run Synthesis again. Until then the game does not use these values.", "copied as they are (layout not known to hold no FormID): WRLD.ONAM"] : ["copied as they are (layout not known to hold no FormID): WRLD.ONAM"], masters: [] }, records: list, skipped, replaces: old && old.id, remove } };
  }

  const opt = (args, o) => { const i = args.indexOf(o); return i < 0 ? null : args[i + 1]; };
  S.calls.push(
    { match: (a) => a[0] === "clashes" && a[1] === "mods", answer: () => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ mods: Object.entries(PLUGINS).map(([m, plugins]) => ({ mod: m, plugins })) }) }) },
    { match: (a) => a[0] === "clashes" && a[1] === "status", answer: (a, f) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ ready: !!f.files[SUMMARY], changed: f.scenario === "rc-changed",
      why: f.scenario === "rc-changed" ? "2 plugins are new and 1 moved" : "", running: f.scenario === "rc-running" ? ["Mod Organizer 2"] : [], ...patchState(f.files) }) }) });
  S.writes.push(
    { match: (a) => a[0] === "clashes" && a[1] === "read", write: false, apply: (a, f) => {
      const whole = opt(a, "--mod"), missing = put(f.files, POOL[whole] ? [whole] : String(whole).split(";"));
      if (f.scenario === "rc-changed") f.scenario = "normal";
      return missing ? { exit_code: 1, stdout: [`error: no active plugin belongs to "${missing}"`] } : { exit_code: 0, stdout: ["ok"] };
    } },
    { match: (a) => a[0] === "clashes" && a[1] === "decide", write: true, apply: (a, f) => {
      const card = opt(a, "--card"), rec = opt(a, "--record"), k = decide(f.files, opt(a, "--mod"), (r) => (!card || r.card === card) && (!rec || r.id === rec), a[2]);
      return k ? { exit_code: 0, stdout: [`${k} records: ${a[2]}`] } : { exit_code: 1, stdout: ["error: no such record"] };
    } },
    { match: (a) => a[0] === "clashes" && a[1] === "fix" && !a.includes("--yes"), write: false, apply: (a, f) => {
      const p = fixPreview(f.files, a);
      return !p ? { exit_code: 1, stdout: ["error: no such card or record in the last read"] } : { exit_code: p.preview.patch.refusal ? 2 : 0, stdout: JSON.stringify({ applied: false, preview: p.preview }, null, 2).split("\n") };
    } },
    { match: (a) => a[0] === "clashes" && a[1] === "fix" && a.includes("--yes"), write: true, apply: (a, f) => {
      if (f.scenario === "rc-moved") return { exit_code: 1, stdout: ["error: nothing written: your list or your answers changed since the preview. Look at the new preview and try again"] };
      const p = fixPreview(f.files, a), v = p.preview, left = new Set(v.skipped.map((s) => s.id));
      const d = parse(p.files[DECISIONS]);
      f.files[DECISIONS] = { format: d.format, items: d.items.filter((x) => !left.has(x.id) || mineOf(f.files).some((y) => y.id === x.id)) };
      delete f.files[PATCH];
      if (!v.records.length) return { exit_code: 0, stdout: [JSON.stringify({ applied: true, id: null, session: null, removed: v.replaces, skipped: v.skipped, notes: [] })] };
      const s = { id: "rc-20261222-180000", when: "2026-12-22T18:00:00", plugin: v.patch.plugin, records: v.patch.records, edits: v.patch.edits, answers: p.ids, notes: v.patch.notes };
      f.files[PATCH] = s;
      return { exit_code: 0, stdout: [JSON.stringify({ applied: true, id: s.id, removed: null, skipped: v.skipped, notes: v.patch.notes, session: { id: s.id, plugin: s.plugin, mod_dir: "C:\\Users\\you\\MO2\\mods\\" + NAME, records: s.records, edits: s.edits, ledger_id: "5a4b3c2d1e0f",
        read_back: v.records.slice(0, 6).map((r) => `${r.type} ${r.form_id}: ${r.fields.length} as written`) } })] };
    } });
  // before the xEdit Checks' own answers to `xfix undo`
  S.calls.unshift({ match: (a) => a[0] === "xfix" && a[1] === "undo" && /^rc-/.test(a[2]), answer: (a) => ({ exit_code: 0, stderr: "",
    stdout: `Preview: nothing has changed yet. Undo ${a[2]}: move its folder out of MO2's mods into Concord's backups (nothing is deleted).\n  run it: concord xfix undo ${a[2]} --apply  (MO2 and the game closed)\n` }) });
  S.writes.unshift({ write: true, match: (a) => a[0] === "xfix" && a[1] === "undo" && /^rc-/.test(a[2]), apply: (a, f) => {
    delete f.files[PATCH];
    return { exit_code: 0, stdout: [`Undone ${a[2]}: the mod folder is out of MO2's mods, kept in Concord's backups.`, "  ledger entry 0d9c8b7a6f52"] };
  } });
})(window.Concord);
