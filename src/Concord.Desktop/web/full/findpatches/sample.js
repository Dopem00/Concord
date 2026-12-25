// Made-up answer of `patches find` for the browser preview (web/full/preview.html): the mods are those of switch/sample.js.
// The file is written when the button is pressed, as the real command does. With Village Clutter Part 1 nothing is found.
window.Concord = window.Concord || {};
(function (C) {
  const S = C.fullSample;
  if (!S) return;
  const FILE = "state\\find-patches.json";
  const page = (mod, file) => `https://www.nexusmods.com/skyrimspecialedition/mods/${mod}?tab=files&file_id=${file}`;
  const answer = (names, runtime) => {
    const two = names.slice(0, 2);
    const f = (o) => Object.assign({ where: "nexus", for: two, game: "unsaid", game_say: "", state: "", state_say: "Not on this PC.", plugins: [], page: page(o.mod_id, o.file_id) }, o);
    const nothing = names.includes("Village Clutter Part 1");
    const found = nothing ? [] : [
      f({ where: "pc", sure: "sure", name: `${two[0]} - ${two[1]} Patch`, version: "1.1", mod_id: 9311, file_id: 811, why: "Its plugin needs the plugins of both mods.",
        state: "off", state_say: "You have it in your list, but it is turned off. Nothing to download." }),
      f({ sure: "sure", name: `${two[0]} Patch Collection <b>AE</b>`, page_name: `${two[0]} Patches`, author: "SampleAuthor", version: "2.4", date: "2026-11-08", size: 312, mod_id: 9312, file_id: 822,
        why: `It holds ${two[0]} - ${two[1]}.esp.`, game: "fits", game_say: "Its author writes 1.6.1170. Your game is 1.6.1170." }),
      f({ sure: "likely", name: "Lights and Villages Patch", page_name: "Lights and Villages", author: "AnotherAuthor", version: "1.0", date: "2025-03-19", size: 2150, mod_id: 9313, file_id: 833,
        why: "Its page needs both mods.", game: "other", game_say: "Its author writes 1.5.97. Your game is 1.6.1170." }),
      f({ sure: "doubtful", name: "Village Overhaul", author: "ThirdAuthor", version: "5.0", date: "2024-08-02", size: 88064, mod_id: 9314, file_id: 844,
        why: "Its page needs both mods.", doubt: "It may be a mod of its own, not a patch." })];
    return { taken: "2026-12-22T09:31:00", runtime, mods: names.map((name, k) => ({ name, mod_id: 9200 + k, on: true, page: page(9200 + k, 1) })), asked: "2026-12-22T09:31:00", nexus: "asked",
      say: nothing ? `No patch found between ${two[0]} and ${two[1]}. The mods may not need one, or its author gave it another name.` : `3 patches found between ${two[0]} and ${two[1]}, and 1 doubtful one.`,
      found, searched: ["Your mods in Mod Organizer, also the ones that are turned off, and your downloads", "Nexus pages with the names of both mods", "Nexus pages that need one of the mods", "The file lists of 14 Nexus pages"],
      not_searched: nothing ? ["Files that are not on Nexus"] : [], hand_over: false };
  };
  S.writes.push({ write: false, match: (a) => a[0] === "patches" && a[1] === "find", apply: (a, ad) => {
    const r = answer(a.slice(2).filter((x) => !x.startsWith("--")), "1.6.1170.0");
    ad.files[FILE] = r;
    return { exit_code: 0, stdout: [r.say] };
  } });
})(window.Concord);
