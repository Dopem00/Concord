// Made-up answer of `fixit files` for the browser preview (web/full/preview.html): the steps are those of fixit/sample.js.
// The file is written when the button is pressed, as the real command does.
window.Concord = window.Concord || {};
(function (C) {
  const S = C.fullSample;
  if (!S) return;
  const page = (mod, file) => `https://www.nexusmods.com/skyrimspecialedition/mods/${mod}?tab=files&file_id=${file}`;
  const pick = (mod, id, name, version, date, size, says, category) =>
    ({ file_id: id, name, version, category: category || "MAIN", date, size, says, page: page(mod, id), mo2: page(mod, id) + "&nmm=1" });
  const answer = (items) => {
    const of = (kind) => items.find((i) => i.kind === kind) || {};
    const step = (i, state, say, file, others) => ({ do: i.do, url: i.url, state, say, file: file || null, others: others || [], asked: "2026-12-22T09:30:00" });
    return { taken: "2026-12-22T09:30:00", runtime: "1.6.1170.0", steps: [
      step(of("skse"), "sure", "Its author writes \"1.6.1170\". Your game is 1.6.1170.", pick(30379, 501, "SKSE64 for game version 1.6.1170", "2.2.7", "2026-03-02", 1310, "1.6.1170")),
      step(of("dll"), "choose", "More than one file can be for your game (1.6.1170). Read what each one is:", null, [
        pick(9100, 611, "Snowy Paths <b>AE</b>", "1.3", "2026-05-11", 420, "1.6.1170 and newer"),
        pick(9100, 612, "Snowy Paths with footprints", "1.3", "2026-05-11", 5530, "1.6.1170")]),
      step(of("known-fix"), "likely", "The only main file on the page. It does not say which game version it is for. Your game is 1.6.1170.",
        pick(203747, 733, "Door Path Null Cell Fix", "1.0.1", "2026-06-20", 96, null))] };
  };
  S.writes.push({ write: false, match: (a) => a[0] === "fixit" && a[1] === "files", apply: (a, ad) => {
    const r = ad.files["state\\fixit.json"];
    if (!r) return { exit_code: 1, stdout: ["error: no steps yet: run concord fixit first"] };
    ad.files["state\\fixit-files.json"] = answer((typeof r === "string" ? JSON.parse(r) : r).items);
    return { exit_code: 0, stdout: ["3 step(s) with a page on Nexus"] };
  } });
})(window.Concord);
