// Page tests for "Skyrim won't start" (lane wontstart), called by pages.test.js with its loaded pages and its ok().
"use strict";
module.exports = async (C, ok) => {
  const F = C.full, W = F.wontstart, ad = new C.FullFakeAdapter({ scenario: "normal" });
  const ctxOf = (answers) => { const m = []; return { adapter: ad, modals: m, openModal: async (h) => { m.push(h); return answers.shift() || null; }, closeModal() {} }; };
  const forget = () => Object.assign(W.S, { data: null, changes: [], error: "", at: 0, loading: null, adapter: null, max: 20 });
  const runs = () => ad.log.filter((x) => x.run).length, looks = () => ad.log.filter((x) => x.call && x.call[0] === "wontstart" && x.call[1] === "--json").length;
  forget();
  ok(/Looking for what stops the game/.test(W.view()) && !/No cause found/.test(W.view()), "wontstart: says it looks, not that all is well, before the answer is there");
  await W.load(ad);
  await W.load(ad);
  ok(looks() === 1, "wontstart: a redraw right after does not look again", looks());
  const first = W.answerHtml(), page = W.view();
  ok((page.match(/data-first/g) || []).length === 1 && /Harbour Core\.esm is missing/.test(first) && !/LanternGlow/.test(first), "wontstart: one answer first");
  ok(/Stops the start/.test(first) && /<b>Mod:<\/b> Harbour Boats &lt;b&gt;/.test(first) && !/Boats <b>/.test(first), "wontstart: how bad, and in which mod, as text");
  ok(/class="btn primary" data-ws="fix"/.test(first) && /mods\/9200"/.test(first), "wontstart: the button and the page that has the master");
  ok(page.indexOf("Harbour Core.esm is missing") < page.indexOf("LanternGlow.dll") && page.indexOf("LanternGlow.dll") < page.indexOf("The eight checks"), "wontstart: the answer, the rest, then the checks");
  ok(/Could not check/.test(W.restHtml()) && /May stop it/.test(W.restHtml()), "wontstart: the other two words");
  ok((W.checksHtml().match(/<tr>/g) || []).length === 8 && /What Concord did not check/.test(W.checksHtml()) && /\(not there\)/.test(W.checksHtml()), "wontstart: eight checks, the logs, what was not checked");

  ok(!/\d{4}-\d\d-\d\d \d\d:\d\d/.test(W.checksHtml()) && /Checked (today|\d+ [A-Z][a-z]+)/.test(W.checksHtml()), "wontstart: a time is written as on the other pages", (W.checksHtml().match(/Checked [^<]*/) || [""])[0]);
  ok(/<a href="#home">Home<\/a> &rsaquo; Skyrim won't start/.test(page) || /Home<\/a> &rsaquo; Skyrim won&#39;t start/.test(page), "wontstart: the path has no page the menu does not have", page.slice(0, 200));

  const c0 = ctxOf([null]), r0 = runs();
  await W.fix(c0, 0, 0);
  ok(c0.modals.length === 1 && runs() === r0, "wontstart: Cancel changes nothing");
  ok(/--needs (&quot;|")Harbour Core\.esm(&quot;|") --apply/.test(c0.modals[0]), "wontstart: the command in the dialog quotes a name with a space, so it can be pasted");
  ok(/Harbour Fog - Patch\.esp/.test(c0.modals[0]) && /keep your saves/.test(c0.modals[0]) && /MO2 and the game must be closed/.test(c0.modals[0]), "wontstart: the dialog names every plugin first");
  const c1 = ctxOf(["ok", null]);
  await W.fix(c1, 0, 0);
  const ran = ad.log.filter((x) => x.run).pop().run.steps[0].args.join(" ");
  ok(ran === "wontstart off --needs Harbour Core.esm --apply --sha 3f9a1c5e7b2d4860", "wontstart: the change carries the preview's code", ran);
  ok(/&#x2714; Turn off the 2 plugins/.test(c1.modals[1]) && /href="#history\/entry\/5c7d9e1f2a34"/.test(c1.modals[1]) && /press Undo on the page/.test(c1.modals[1]), "wontstart: the result, its History line, the way back");
  await W.load(ad);
  ok(/LanternGlow\.dll/.test(W.answerHtml()) && /nothing that stops the start for certain/.test(W.answerHtml()), "wontstart: looked at again after the change, the next thing on top");
  ok(/data-ws="undo"/.test(W.recentHtml()), "wontstart: Undo on the page");
  const c2 = ctxOf([null]);
  await W.fix(c2, 0, 0);
  ok(/Turn Warm Lanterns off\?/.test(c2.modals[0]), "wontstart: a mod goes through the Mods on or off dialog");
  let refused = false;
  try { await ad.run({ title: "x", steps: [{ id: "mo2", args: ["wontstart", "off", "--needs", "Harbour Core.esm", "--apply", "--sha", "3f9a1c5e7b2d4860"] }] }, {}); } catch (e) { refused = e.code === "no-token"; }
  ok(refused, "wontstart: a change needs the dialog's token");

  forget();
  await W.load(new C.FullFakeAdapter({ scenario: "nohc" }));
  ok(/No cause found/.test(W.answerHtml()) && /does not know why/.test(W.answerHtml()) && !/data-ws="fix"/.test(W.view()), "wontstart: all checks pass: no guess");
  ok(W.checksHtml().indexOf("The logs to look at") < W.checksHtml().indexOf("The eight checks"), "wontstart: then the logs come first");
  forget();
  await W.load(new C.FullFakeAdapter({ scenario: "empty" }));
  ok(/could not look/.test(W.answerHtml()) && /no modlist\.txt/.test(W.answerHtml()) && !/No cause found/.test(W.view()), "wontstart: a profile that cannot be read is not called fine");
  forget();
};
