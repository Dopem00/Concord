// Sample data for the SkySteward cards (made-up mods and paths), in the real shapes Concord writes: the hit lists of
// `patches local | pool | fomod` (schema 1), `catalog status | search | history --format json`, a patch-candidates record
// and a patch-search record, a patch-age report, `installs show --json` (concord-installs/1), an author-reading report
// (report-<page>.json) and a patch comparison. Shapes copied from the real CLI's answers on the fixtures (lane
// stewardmerge2_1221 and this lane's fixture run), cut down. From disk only (preview and page tests).
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const ROOT = "C:\\Users\\you\\Games\\Frostfall Odyssey";
  const WS = ROOT + "\\Concord\\Main playthrough";
  const hitList = (probe, mode, hits, extra) => Object.assign({ schemaVersion: 1, probe, mode, complete: true, generatedUtc: "2026-12-20T23:56:50Z",
    sourcesSearched: [{ kind: "instance", path: ROOT, name: "Frostfall Odyssey" }], sourcesNotSearched: [], counts: { judged: 6, unjudgeable: 0, hits: hits.length }, hits, unjudgeableItems: [],
    detail: { candidateNote: "A plugin that masters both mods is a candidate, not a verified patch." } }, extra || {});
  S.files["state\\patches\\patchfind.json"] = hitList("patchfind", "pair", [
    { file: "Frost Armour - Northern Roads Patch.esp", kind: "installed", where: { instance: "Frostfall Odyssey", mod: "Frost Armour Patch Hub", path: ROOT + "\\mods\\Frost Armour Patch Hub\\Frost Armour - Northern Roads Patch.esp" },
      sha256: "1adbd489d55ebb87ce4e2ad7b555c40da1d6168e18547f46ef8bb9d4b31aa01", bytes: 150, hashSource: "file", masters: ["Skyrim.esm", "Frost Armour Pack.esp", "Northern Roads Overhaul.esp"], detail: { pair: ["Frost Armour Pack.esp", "Northern Roads Overhaul.esp"], state: "Installed" } },
    { file: "QCF - Lantern Patch.esp", kind: "other-list", where: { instance: "Test list", mod: "QCF Patches", path: "C:\\Users\\you\\Games\\Test list\\mods\\QCF Patches\\QCF - Lantern Patch.esp" },
      sha256: "22", bytes: 120, hashSource: "file", masters: ["Skyrim.esm", "Quiet Camp Followers.esp", "Better Hearth Lighting.esp"], detail: { pair: ["Quiet Camp Followers.esp", "Better Hearth Lighting.esp"], state: "Other list" } }],
    { detail: { candidateNote: "A plugin that masters both mods is a candidate, not a verified patch.", pairsAsked: [["Frost Armour Pack.esp", "Northern Roads Overhaul.esp"], ["Quiet Camp Followers.esp", "Better Hearth Lighting.esp"]] } });
  S.files["state\\patches\\poolprobe.json"] = hitList("poolprobe", "pool", [
    { file: "Pool - Frost Armour Tweaks Patch.esp", kind: "pool-archive", where: { archive: "Frost Armour Tweaks-9101-1-0.zip", entry: "Pool - Frost Armour Tweaks Patch.esp", path: ROOT + "\\downloads\\Frost Armour Tweaks-9101-1-0.zip" },
      sha256: "33", bytes: 150, hashSource: "archive-entry", masters: ["Skyrim.esm", "Frost Armour Pack.esp", "Light Tweaks.esp"], detail: { absentMasters: [], realMasters: ["Frost Armour Pack.esp", "Light Tweaks.esp"], applicable: true } }],
    { detail: { candidateNote: "Every hit would install now (all its masters are active, or one is missing)." } });
  S.files["state\\patches\\fomodprobe.json"] = hitList("fomodprobe", "fomod", [
    { file: "Northern Roads - Frost Armour Patch.esp", kind: "fomod-option", where: { archive: "Northern Roads Overhaul-9004-1-0.zip", entry: "Patches\\Northern Roads - Frost Armour Patch.esp", path: ROOT + "\\downloads\\Northern Roads Overhaul-9004-1-0.zip" },
      sha256: "44", bytes: 151, hashSource: "archive-entry", masters: [], detail: { verdict: "ABSENT", conditions: ["Frost Armour Pack.esp"], activeConditions: ["Frost Armour Pack.esp"], mod: "Northern Roads Overhaul", option: "Frost Armour patch", step: "Patches", group: "Patches", onDiskIn: "", modPlugins: ["Northern Roads Overhaul.esp"], ambiguousEntry: false } }],
    { unjudgeableItems: [{ what: "6 enabled mod(s)", why: "meta.ini names no installationFile" }] });

  // tools --json: 7-Zip found (not found in the nohc scenario)
  S.calls.push({ match: (a) => a[0] === "tools" && a[1] === "--json", answer: (a, f) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ format: "concord-tools/1",
    tools: [{ name: "7z", label: "7-Zip", found: f.scenario !== "nohc", path: f.scenario !== "nohc" ? "C:\\Program Files\\7-Zip\\7z.exe" : null }, { name: "wham", label: "WHAM nexus-api-tool", found: false, path: null }] }) }) });

  // the catalogue (outside the list: through the CLI)
  const pages = [
    { modId: 9002, name: "Frost Armour Pack", state: "fresh", age: "14.7 h", files: 3, lastAttempt: null },
    { modId: 9003, name: "Light Tweaks", state: "stale", age: "3.2 d", files: 1, lastAttempt: null },
    { modId: 9200, name: "Frost Armour Patch Hub", state: "fresh", age: "14.7 h", files: 6, lastAttempt: null }];
  S.calls.push({ match: (a) => a[0] === "catalog" && a[1] === "status", answer: (a, f) => f.files["_catalog_broken"] ? { exit_code: 2, stdout: "", stderr: "error: the catalogue folder is not readable" } : ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ tool: "concord catalog", view: "status",
    dir: "C:\\Users\\you\\AppData\\Local\\Concord\\nexus-catalog", schemaVersion: 1, pages: f.scenario === "empty" ? 0 : 3, files: f.scenario === "empty" ? 0 : 10, pageRows: f.scenario === "empty" ? [] : pages,
    scopeNote: "the pages the catalogue was told to hold; never a view of Nexus as a whole" }) }) });
  S.calls.push({ match: (a) => a[0] === "catalog" && a[1] === "search", answer: () => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ tool: "concord catalog search", total: 1, returned: 1,
    leadSentence: "A match is a lead, not a compatibility verdict: it means a file's name, description or archive contents mention your terms.",
    coverage: { searched: pages.map((p) => ({ modId: p.modId, state: p.state, age: p.age })), notSearched: [], scopeNote: "the pages this catalogue holds; Nexus as a whole was not searched" },
    hits: [{ modId: 9200, pageName: "Frost Armour Patch Hub", file: { fileId: 77200, name: "Frost Armour - Northern Roads Patch", version: "1.2", category: "MAIN", status: "live" }, matches: [{ term: "Armour", field: "name" }] }] }) }) });
  S.calls.push({ match: (a) => a[0] === "catalog" && a[1] === "history", answer: (a) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ tool: "concord catalog", view: "history", modId: Number(a[2]),
    name: (pages.find((p) => String(p.modId) === a[2]) || {}).name || "Page " + a[2], state: "fresh", age: "14.7 h", events: 2,
    history: [{ at: "2026-12-20T10:00:00Z", kind: "imported", fileId: null, detail: "3 file(s) from the first read" }, { at: "2026-12-20T10:00:00Z", kind: "contents-imported", fileId: 77200, detail: "1 archive entries" }],
    scopeNote: "what this catalogue saw at each read; a change between two reads shows at the second, not when the author made it" }) }) });
  S.writes.push({ write: true, match: (a) => a[0] === "catalog" && ["refresh", "add", "page"].includes(a[1]), apply: () => ({ exit_code: 0, stdout: ["result: 1 page(s) saved now, 0 already up to date, 0 not saved"] }) });

  // patch search records
  S.files["decisions\\patch-search\\candidates-20261220-235652.json"] = { schemaVersion: 1, kind: "patch-candidates", createdUtc: "2026-12-20T23:56:52.483Z", pairs: [
    { pair: ["Frost Armour Pack.esp", "Northern Roads Overhaul.esp"], candidateMeaning: "a candidate is a lead: a name match, a master pair or an installer option, not a verified patch",
      searches: [{ kind: "nexus-catalogue", what: "Nexus page catalogue search: 3 page(s) searched; 0 archive lists unread", unreadSources: 0 }, { kind: "local-masters", what: "patch finding hit list (survey): 1 hit(s)", unreadSources: 0 }],
      candidates: [{ file: "Frost Armour - Northern Roads Patch", status: "candidate", foundBy: "nexus-catalogue", where: { pageId: 9200, fileId: 77200 } },
        { file: "Frost Armour - Northern Roads Patch.esp", status: "verified", foundBy: "local-masters", where: { path: ROOT + "\\mods\\Frost Armour Patch Hub" }, verification: { by: "you", what: "records compared in the record viewer", date: "2026-12-20" } }] }] };
  S.files["decisions\\patch-search\\Frost_Armour_Pack+Northern_Roads-20261220-235651\\patch-search.json"] = { schemaVersion: 1, createdUtc: "2026-12-20T23:56:52.266Z", pairs: [
    { pair: ["Frost Armour Pack.esp", "Northern Roads Overhaul.esp"], hits: [{ file: "Frost Armour - Northern Roads Patch", pageId: 9200, fileId: 77200, version: "1.2", status: "live" }],
      searchedPages: [{ pageId: 9002, state: "fresh" }, { pageId: 9004, state: "fresh" }, { pageId: 9200, state: "fresh" }], oldestCheckedAt: "2026-12-20T10:00:00Z", unreadSources: [],
      notCovered: ["page description prose is not searched; read the pages themselves"], result: "1 file(s) name both mods", absence: { claimable: false, why: "candidates were found" } }] };

  // Ask Nexus (0.2.0): two saved lookups (concord nexus find-file / dependents, WHAM's method built into Concord), records
  // as the CLI writes them into decisions\patch-search\wham; a new lookup from the page saves one more
  const lookup = (command, q, cands, extra) => Object.assign({ schemaVersion: 1, provider: "Concord (from WHAM's method)", game: "skyrimspecialedition", createdUtc: "2026-12-21T09:30:00.000Z",
    query: Object.assign({ command }, q), tool: { name: "Concord", version: "0.2.0", method: "WHAM nexus-api-tool's search-files and dependents (by Cecell, GPL-3.0), ported into Concord" },
    calls: [{ request: "sample", endpoint: "https://api.nexusmods.com/v2/graphql", query: "query", variables: {}, startedUtc: "2026-12-21T09:30:00.000Z", completedUtc: "2026-12-21T09:30:01.000Z", status: 200, body: "{}", error: null }],
    candidates: cands, pageIds: [...new Set(cands.map((c) => c.modId))], hitMeaning: "a filename or declared-dependency match is a candidate page to inspect; it does not establish that a patch exists or repairs a conflict",
    coverage: { complete: true, total: cands.length, returned: cands.length, unreadSources: [], skipped: [], notCovered: command === "search-files"
      ? ["archives Nexus has not indexed are not searched", "only an exact filename is searched; other spellings and page prose are not searched", "files hosted outside Nexus are not searched"]
      : ["only dependencies declared on Nexus are enumerated; undeclared dependencies are not found", "files hosted outside Nexus are not searched"] } }, extra || {});
  S.files["decisions\\patch-search\\wham\\search-files-Frost_Armour_-_Northern_Roads_Patch.esp-20261221T093000Z.json"] = lookup("search-files", { name: "Frost Armour - Northern Roads Patch.esp", maxResults: 1000 },
    [{ modId: 9200, sourceUrl: "https://www.nexusmods.com/skyrimspecialedition/mods/9200", basis: "search-files", fileId: 77200, path: "Patches/Frost Armour - Northern Roads Patch.esp" }]);
  S.files["decisions\\patch-search\\wham\\dependents-9002-20261221T093100Z.json"] = lookup("dependents", { modId: 9002, pageSize: 200, maxPages: 5 },
    [{ modId: 9200, sourceUrl: "https://www.nexusmods.com/skyrimspecialedition/mods/9200", basis: "dependents", name: "Frost Armour Patch Hub", notes: "for the Frost Armour patches", requiresModId: 9002 }],
    { createdUtc: "2026-12-21T09:31:00.000Z", requiredMod: { modId: 9002, name: "Frost Armour Pack" } });
  // a mod more pages need than one question reads (SkyUI on the real list: 1,000 rows, then "--max-pages")
  S.files["decisions\\patch-search\\wham\\dependents-9003-20261221T093200Z.json"] = lookup("dependents", { modId: 9003, pageSize: 200, maxPages: 5 },
    [{ modId: 9200, sourceUrl: "https://www.nexusmods.com/skyrimspecialedition/mods/9200", basis: "dependents", name: "Frost Armour Patch Hub", notes: null, requiresModId: 9003 }],
    { createdUtc: "2026-12-21T09:32:00.000Z", requiredMod: { modId: 9003, name: "Snowy Menus" }, coverage: { complete: false, total: 2400, returned: 1000, unreadSources: [{ source: "dependents", why: "the dependency enumeration reached --max-pages; raise that limit and retry" }], skipped: [], notCovered: [] } });
  S.writes.push({ match: (a) => a[0] === "nexus" && ["find-file", "dependents"].includes(a[1]), apply: (a, ad) => {
    const name = "decisions\\patch-search\\wham\\" + (a[1] === "find-file" ? "search-files-" + a[2].replace(/ /g, "_") : "dependents-" + a[2]) + "-20261222T100000Z.json";
    ad.files[name] = a[1] === "find-file" ? lookup("search-files", { name: a[2], maxResults: 1000 }, [], { createdUtc: "2026-12-22T10:00:00.000Z" })
      : lookup("dependents", { modId: Number(a[2]), pageSize: 200, maxPages: a.includes("--max-pages") ? Number(a[a.indexOf("--max-pages") + 1]) : 5 }, [], { createdUtc: "2026-12-22T10:00:00.000Z" });
    return { exit_code: 0, stdout: ["Nexus lookup by Concord: 0 candidate page(s), complete for this query"] };
  } });

  // patch age (state\patches\age\age-<stamp>.json)
  const rel = (fileId, name, version, up, modId) => ({ fileId, name, version, uploadedUtc: up, modId });
  S.files["state\\patches\\age\\age-20261221-010000.json"] = { schemaVersion: 1, kind: "patch-age", createdUtc: "2026-12-21T01:00:00Z", profile: "Main playthrough", history: null,
    coverageGaps: ["Dawnguard.esm has no readable master list. Regenerate the facts from a complete profile."],
    plugins: { "Frost Armour - Northern Roads Patch.esp": { release: rel(77200, "Frost Armour - Northern Roads Patch", "1.2", "2025-03-02T10:00:00Z", 9200) },
      "Northern Roads Overhaul.esp": { release: rel(77004, "Northern Roads Overhaul", "4.0", "2026-11-30T10:00:00Z", 9004) },
      "Frost Armour Pack.esp": { release: rel(77002, "Frost Armour Pack", "2.1", "2025-01-10T10:00:00Z", 9002) },
      "QCF - Lantern Patch.esp": { release: null } },
    comparisons: [
      { patch: "Frost Armour - Northern Roads Patch.esp", master: "Northern Roads Overhaul.esp", chronology: "potentially-outdated", needsReview: true, baseline: { basis: "latest-earlier-same-name", gap: null } },
      { patch: "Frost Armour - Northern Roads Patch.esp", master: "Frost Armour Pack.esp", chronology: "patch-uploaded-later", needsReview: false, baseline: null },
      { patch: "QCF - Lantern Patch.esp", master: "Quiet Camp Followers.esp", chronology: "unknown", needsReview: null, baseline: null }],
    meaning: "Upload order is a screening clue. A collection can carry an unchanged patch. Neither target version nor compatibility is proved by dates or archive membership." };
  S.writes.push({ write: false, match: (a) => a[0] === "patches" && ["local", "pool", "fomod", "facts", "age", "compare"].includes(a[1]), apply: () => ({ exit_code: 0, stdout: [] }) });

  // installs show --json
  S.files["state\\installs.json"] = { format: "concord-installs/1", taken: "2026-12-21T01:00:00", capture_folder: WS + "\\installs", suggested_folder: WS + "\\installs", others: [],
    ledger_file: WS + "\\installs\\ledger\\installations-000002.json", sequence: 2, conflict: null, events: 3,
    folders: [
      { mod: "Frost Armour Pack", last_event: "e3", unrecorded_base: null, complete: true, applied: [
        { id: "e1", operation: "install", date: "2026-12-01", by: "user", archive: "Frost Armour Pack-9002-2-0.zip", version: "2.0", version_source: "MO2 download metadata", nexus_mod: 9002, nexus_file: 77001, choices: "available" },
        { id: "e3", operation: "merge", date: "2026-12-15", by: "user", archive: "Frost Armour Pack Hotfix-9002-2-1.zip", version: "2.1", version_source: "MO2 download metadata", nexus_mod: 9002, nexus_file: 77002, choices: "not-applicable" }] },
      { mod: "Light Tweaks", last_event: "e2", unrecorded_base: null, complete: true, applied: [
        { id: "e2", operation: "install", date: "2026-12-02", by: "user", archive: "Light Tweaks-9003.7z", version: null, version_unknown_reason: "the download has no version", nexus_mod: 9003, nexus_file: null, choices: "missing" }] }],
    pending: [], gaps: { unrecorded: [{ folder: "Quiet Camp Followers", installation_file: "Quiet Camp Followers-9010-3-0.zip", reason: "installed before Concord Capture" }], different_archive: [], missing_folders: [], capture_off: [], capture_started: "2026-12-01T09:00:00+00:00" },
    problems: [] };

  // author reading: decisions\author-reading\9004-2026-12-20\verify\report-9004.json
  S.files["decisions\\author-reading\\9004-2026-12-20\\verify\\report-9004.json"] = { schemaVersion: 1, label: "AI reading of the author's page", targetPageId: 9004, readingStatus: "read", model: "an AI app",
    pages: [{ pageId: 9004, availability: "available", reading: "read", name: "Northern Roads Overhaul", url: "https://www.nexusmods.com/skyrimspecialedition/mods/9004", readDate: "2026-12-20" },
      { pageId: 9002, availability: "available", reading: "not-read", name: "Frost Armour Pack", url: "https://www.nexusmods.com/skyrimspecialedition/mods/9002", readDate: "2026-12-20" }],
    claims: [{ id: "c2", kind: "clash", interpretation: "Lantern lights flicker with Better Hearth Lighting", quotes: [{ passageId: "description-3", quote: "Better Hearth Lighting lanterns may flicker near roads." }],
      quoteVerified: true, resolution: { status: "not-installed", reason: "Better Hearth Lighting.esp is not active in this profile" }, conditionResult: { state: "false", text: "", reason: "not active" } }],
    rules: [{ before: "Frost Armour Pack.esp", after: "Northern Roads Overhaul.esp", hardness: "advice", reason: "Load Northern Roads after Frost Armour so its road meshes win",
      provenance: { source: "https://www.nexusmods.com/skyrimspecialedition/mods/9004", checked: "2026-12-20", note: "AI reading of the author's page: Load Northern Roads Overhaul after Frost Armour Pack." } }],
    clashes: [{ claimId: "c3", pageModId: 9004, symptom: "Snow on roads turns black", interpretation: "Clashes with Light Tweaks' snow shader when both are active", quotes: [{ quote: "With Light Tweaks, snow on the roads can turn black." }], source: "https://www.nexusmods.com/skyrimspecialedition/mods/9004", label: "AI reading of the author's page" }],
    note: null };

  // patch tracking
  S.files["decisions\\patch-tracking\\tracking-20261220-235659.json"] = { schemaVersion: 1, kind: "patch-tracking", profile: "Main playthrough", patches: ["Frost Armour - Northern Roads Patch.esp"], createdUtc: "2026-12-20T23:56:59Z" };
  S.files["decisions\\patch-tracking\\compare-20261221-010500.json"] = { schemaVersion: 1, kind: "patch-comparison", patch: "Frost Armour - Northern Roads Patch.esp", createdUtc: "2026-12-21T01:05:00Z",
    current: { path: WS + "\\decisions\\patch-tracking\\capture-Frost Armour - Northern Roads Patch-20261221-010400\\snapshot.json", sha256: "55" }, review: null, savedUtc: "2026-12-21T01:04:00Z",
    files: [{ plugin: "Northern Roads Overhaul.esp", before: "aa", now: "bb", changed: true }, { plugin: "Frost Armour - Northern Roads Patch.esp", before: "cc", now: "cc", changed: false }],
    records: [
      { formid: "0x0A1234", typeBefore: "ARMO", typeNow: "ARMO", winnerBefore: "Frost Armour - Northern Roads Patch.esp", winnerNow: "Northern Roads Overhaul.esp", changes: ["Northern Roads Overhaul.esp projected fields changed"], gaps: [], outsidePatch: null, patchFields: [{ path: "Keywords" }] },
      { formid: "0x0B0042", typeBefore: "CELL", typeNow: "CELL", winnerBefore: "Northern Roads Overhaul.esp", winnerNow: "Northern Roads Overhaul.esp", changes: ["new disagreement"], gaps: [], outsidePatch: "new disagreement", patchFields: [] }],
    gaps: ["No linked review. A saved observation does not establish what was checked."], unchangedCount: 14,
    scope: "Patch records and shared participant records. Compare like projections only. Missing fields do not establish removal. A matching value does not prove compatibility or intent." };
  S.writes.push({ write: true, match: (a) => a[0] === "patches" && a[1] === "review", apply: () => ({ exit_code: 0, stdout: ["Wrote the review"] }) });

  // scenarios: empty = nothing yet; nohc = no houseCARL, no 7-Zip, Concord Capture not set up; old = an older Concord
  // (no installs.json); override = a damaged file (the error state)
  const STEWARD = (k) => /^state\\patches\\|^decisions\\patch-search\\|^decisions\\author-reading\\|^decisions\\patch-tracking\\|^state\\installs\.json$/.test(k);
  S.scenarios.empty = (S.scenarios.empty || []).concat((files) => { Object.keys(files).filter(STEWARD).forEach((k) => delete files[k]); });
  S.scenarios.nohc = (S.scenarios.nohc || []).concat((files) => {
    delete files["state\\patches\\poolprobe.json"]; delete files["state\\patches\\fomodprobe.json"];
    files["state\\installs.json"] = { format: "concord-installs/1", taken: "2026-12-21T01:00:00", capture_folder: null, suggested_folder: WS + "\\installs", why: "no installation capture for this instance yet" };
    Object.keys(files).filter((k) => /^decisions\\patch-tracking\\/.test(k)).forEach((k) => delete files[k]);
  });
  S.scenarios.old = (S.scenarios.old || []).concat((files) => { delete files["state\\installs.json"]; });
  S.scenarios.override = (S.scenarios.override || []).concat((files) => { files["state\\patches\\patchfind.json"] = "{ cut off by a cra"; files["state\\installs.json"] = "{"; });
})(window.Concord);
