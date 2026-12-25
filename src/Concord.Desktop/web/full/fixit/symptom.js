// "What do you see in the game?" on the Fix it page (0.2.2, lane noattack_1224).
// - `symptom list --json` names what Concord has rules for (rules\symptoms.json); a new one shows here by itself. The search
//   finds each by the words a player types ("not attacking", "circle").
// - `symptom ID --json` looks at the files and answers in the player's order: found, possible (the easiest step first),
//   looked at and fine, cannot be seen from files. A read: it writes no file, so the answer lives only on this page.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural, ext, day, $, $$ } = C.util;
  const SHOWN = 5;
  // what was typed and answered stays while the page draws itself again
  const now = { all: [], q: "", id: "", answer: null, error: "", turn: 0 };
  F.forgets.push(() => Object.assign(now, { q: "", id: "", answer: null, error: "", turn: now.turn + 1 }));

  async function load(a) {
    const r = await F.cachedCall(a, ["symptom", "list", "--json"]).catch(() => null);
    now.all = (r && r.exit_code === 0 && (F.lastJson(r.stdout) || {}).symptoms) || [];
    return now.all;
  }

  // A player's words: every word typed has to be one of the symptom's, whatever its ending ("attacks", "attacking"), with or
  // without the apostrophe ("wont"). Any way to say no is one word, so is any kind of NPC; small words count for nothing. The
  // word still being typed fits by its start. The same rule as Symptoms.Find (Concord.Core), and its lists.
  const SKIP = new Set("a an the my me i im is am are be been was were it its she they them their this that these those there here to of in on at with and or but so just some any all one do does doing did will would when while if then".split(" "));
  const NOT = new Set("not no never none nobody noone cant cannot wont dont doesnt didnt wouldnt isnt arent aint refuse refuses".split(" "));
  const NPC = new Set("npc npcs enemy enemies foe foes bandit bandits guard guards follower followers companion companions people everyone everybody someone anyone".split(" "));
  const wordsOf = (t) => String(t || "").toLowerCase().replace(/['’‘`´]/g, "").split(/[^\p{L}\p{N}]+/u).filter(Boolean);
  const keyOf = (w) => SKIP.has(w) || /^h[ei][sm]?$/.test(w) ? "" : NOT.has(w) ? "not" : NPC.has(w) ? "npc"
    : w.replace(/^(.{3,})(?:ing|ed)$/, "$1").replace(/^(.{2,}[^s])s$/, "$1").replace(/([^aeiou])\1$/, "$1").replace(/^(.{3,})e$/, "$1");
  const find = (all, q) => {
    const said = wordsOf(q), typing = said.length && !/[\s!?.,]$/.test(q) ? said[said.length - 1] : null;
    return all.filter((s) => {
      const known = [s.title, s.describe].concat(s.words || []).flatMap(wordsOf), keys = new Set(known.map(keyOf));
      if (keys.has("not")) known.push(...NOT);
      if (keys.has("npc")) known.push(...NPC);
      return said.every((w) => !keyOf(w) || keys.has(keyOf(w)) || (w === typing && known.some((k) => k.startsWith(w))));
    });
  };

  // the pages a rule is known from: links with the site's name, anything else as it stands
  const SITE = { "www.nexusmods.com": "Nexus", "github.com": "GitHub", "en.uesp.net": "UESP", "geck.uesp.net": "Creation Kit wiki" };
  const sourceHtml = (s) => esc(s).replace(/https:\/\/([\w.-]+)[^\s,)]*/g, (url, host) => ext(url.replace(/&amp;/g, "&"), SITE[host] || host));

  const proofHtml = (e) => `<li><b>${esc(e.mod)}</b>: ${esc(e.proof)}<br><span class="muted">${esc(e.file)}</span></li>`;
  function findingHtml(f) {
    const list = f.evidence || [], rest = f.total - Math.min(list.length, SHOWN);
    return `<li data-part="symptom-finding"><p><b>${esc(f.title)}</b></p><p>${esc(f.say)}</p><ul class="small">${list.slice(0, SHOWN).map(proofHtml).join("")}${rest > 0 ? `<li class="muted">and ${n(rest)} more</li>` : ""}</ul>
      <p><b>What to do:</b> ${esc(f.do)}</p><p class="small muted">Known from: ${sourceHtml(f.source)}</p></li>`;
  }

  function answerHtml(r) {
    const found = r.found || [], possible = r.possible || [], fine = r.fine || [], unseen = r.unseen || [], left = r.unchecked || [];
    return `<h4>${esc(r.title)}</h4><p class="small muted">Looked at ${esc(day(r.taken))}. Concord read files only and changed nothing.</p>
      <section data-part="symptom-found"><p>${found.length ? `${badge("red", "Found")} ${plural(found.length, "fault")} that ${found.length === 1 ? "fits" : "fit"} what you see. Repair ${found.length === 1 ? "it" : "them"} first, then try one fight.`
        : `${badge("grey", "Found nothing")} No file shows a fault that fits.`}</p>${found.length ? `<ol>${found.map(findingHtml).join("")}</ol>` : ""}</section>
      <section data-part="symptom-possible"><p>${possible.length ? `${badge("amber", "Possible")} Not proven. Try one step at a time, the easiest is first, and try one fight after each step.`
        : `${badge("grey", "Possible")} Nothing in your list that is worth a try.`}</p>${possible.length ? `<ol>${possible.map(findingHtml).join("")}</ol>` : ""}</section>
      <details class="item mt12" data-part="symptom-fine"><summary><span class="t">Looked at and fine (${n(fine.length)})</span></summary><div class="body small"><ul>${fine.map((f) => `<li>${esc(f.text)}</li>`).join("")}</ul></div></details>
      <section class="mt12" data-part="symptom-unseen"><p>${badge("grey", "Cannot be seen from files")}</p><ul class="small">${left.map((f) => `<li>${esc(f.text)}</li>`).join("")}${unseen.map((u) => `<li>${esc(u.text)} <b>Try this:</b> ${esc(u.do)}</li>`).join("")}</ul></section>`;
  }

  const hitsHtml = () => {
    const hits = find(now.all, now.q);
    return hits.length ? hits.map((s) => `<div class="row"><button class="btn${now.id === s.id ? "" : " primary"}" data-symptom="${esc(s.id)}">${now.id === s.id && now.answer ? "Look again: " : ""}${esc(s.title)}</button> <span class="small">${esc(s.describe)}</span></div>`).join("")
      : `<p class="small">Concord has no check for this yet.</p>`;
  };
  const resultHtml = () => now.error ? `<p>${badge("red", "Not done")} ${F.lineHtml(now.error)}</p>` : now.answer ? answerHtml(now.answer) : "";

  function panel() {
    if (!now.all.length) return "";
    return `<div class="panel" data-part="symptom"><h3>What do you see in the game?</h3>
      <p class="small">Pick it, and Concord looks for the likely reasons in the files of your list. It needs no AI and changes nothing.</p>
      <div class="row"><label class="small" for="sy-q">Search</label><input id="sy-q" type="search" value="${esc(now.q)}" placeholder="not attacking, circling &hellip;"></div>
      <div id="sy-hits">${hitsHtml()}</div>${cmd("symptom " + (now.id || now.all[0].id))}
      <div id="sy-answer" aria-live="polite">${resultHtml()}</div></div>`;
  }

  async function look(a, id) {
    const turn = ++now.turn;
    const r = await a.call(["symptom", id, "--json"]).catch((e) => ({ exit_code: 1, stderr: (e && e.message) || "" }));
    const got = r.exit_code === 0 ? F.lastJson(r.stdout) : null;
    // another list was picked in the meantime: this answer is not about it
    if (turn !== now.turn) return null;
    Object.assign(now, { id, answer: got, error: got ? "" : F.firstLine(r) || "Concord could not look at your list." });
    return got;
  }

  function bind(root, ctx) {
    const box = $('[data-part="symptom"]', root);
    if (!box) return;
    const put = (id, html) => { const e = $(id, box); if (e) e.innerHTML = html; };
    box.addEventListener("input", (e) => { if (e.target.id === "sy-q") { now.q = e.target.value; put("#sy-hits", hitsHtml()); } });
    box.addEventListener("click", async (e) => {
      const b = e.target.closest("[data-symptom]");
      if (!b || b.disabled) return;
      $$("[data-symptom]", box).forEach((x) => { x.disabled = true; });
      b.innerHTML = "&#x23F3; Looking at your files&hellip;";
      await look(ctx.adapter, b.dataset.symptom);
      // the page may have drawn itself again in the meantime
      const here = box.isConnected ? box : $('[data-part="symptom"]');
      if (!here) return;
      $("#sy-hits", here).innerHTML = hitsHtml();
      $("#sy-answer", here).innerHTML = resultHtml();
    });
  }

  F.symptom = { load, find, panel, look, bind, now };
})(window.Concord);
