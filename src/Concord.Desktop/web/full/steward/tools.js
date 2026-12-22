// The SkySteward tools' rows in "Your tools" (lane guistewardcards1221): 7-Zip, Concord Capture, WHAM and RIC, each with
// its folded tips (F.tips.html). The tips come from lane concordcompanions1220's companions.json (entries
// remember_installation_choices and seven_zip, fetched 20 Dec), WHAM's own usage text (0.2.0: its two lookups are part of
// Concord, the row says so) and Concord's own files (README.md, companion-mo2\README.md), each quoted exactly with its
// source and date. Found / Not found: Concord does not check these four yet, so each says so. Also used for any
// other tool row that has shipped tips (web A's toolRowLater hook).
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const CONCORD = "https://github.com/Dopem00/Concord";
  const SS = "https://github.com/Piranha91/SkySteward";
  const RIC = "https://www.nexusmods.com/skyrimspecialedition/mods/140678";

  const TIPS = {
    seven_zip: [
      { kind: "pair", tool: "Patches you already have", why: "it reads your downloads and the installers with 7-Zip",
        quote: "`concord patches pool` and `fomod` read your downloaded archives with it, and `patches review prepare` takes the earlier master out of its archive.",
        source: CONCORD, date: "2026-12-21", note: "Concord's own pairing. 7-Zip is not bundled; Concord looks in 7-Zip's install folder and on PATH." },
    ],
    concord_capture: [
      { kind: "needs", tool: "Mod Organizer 2 (2.5)", why: "it is a Mod Organizer plugin",
        quote: "Mod Organizer 2 version 2.5 (checked against 2.5.2). MO2 brings its own Python, mobase and PyQt6; nothing else to install.",
        source: CONCORD, date: "2026-12-21", note: "From Concord Capture's own README (the companion-mo2 folder of Concord on GitHub; not in this download)." },
      { kind: "better", tool: "Remember Installation Choices (RIC, Nexus 140678)", why: "your installer choices are recorded too",
        quote: "Remember Installation Choices (RIC) is the recommended MO2 plugin dependency for automatically recording FOMOD installer choices.",
        source: SS, date: "2026-12-20", note: "Checked on SkySteward's README on 20 Dec (the README has no date of its own)." },
    ],
    // 0.2.0 (lane wham021): the two lookups are part of Concord; WHAM's own program is only a command-line comparison now
    wham: [
      { kind: "pair", tool: "WHAM nexus-api-tool by Cecell (the method)", why: "Concord's two Nexus lookups follow its search-files and dependents",
        quote: "GraphQL needs no key.", source: "https://github.com/cecell/wham-nexus-api-tool", date: "2026-12-22",
        note: "From WHAM's usage text (src/main.cpp). Concord does both lookups itself, keyless, since 0.2.0; WHAM's own program is needed only to compare answers on the command line (concord patches wham --use-wham-exe)." },
    ],
    ric: [
      { kind: "needs", tool: "Mod Organizer 2", why: "it is a Mod Organizer plugin", quote: "Mod Organizer 2 – v2.4.4 and v2.5.2 are supported", source: RIC, date: "2025-03-27" },
      { kind: "better", tool: "FOMOD Plus (Nexus site 2088)", why: "the RIC author points to it first",
        quote: "which includes same \"remember choices\" function, but also includes many more improvements to FOMOD installer. Make sure to check that one first.",
        source: RIC, date: "2025-03-27", note: "Concord reads RIC's saved choices (installs import-ric); FOMOD Plus keeps its own, which Concord does not read yet." },
    ],
  };
  F.stewardTools = { TIPS };

  // web A's hook under each tool row (Your tools, Settings, the checklist): the folded tips, when a row has any
  const before = C.toolRowLater;
  C.toolRowLater = (t) => {
    const id = t && t.id;
    const list = TIPS[id];
    if (list && list.length && F.tips) return F.tips.html(list);
    return before ? before(t) : "";
  };
})(window.Concord);
