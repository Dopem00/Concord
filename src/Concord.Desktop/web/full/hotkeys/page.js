// Hotkeys: the Home card (normal, and greyed when the MCM menus could not be read) and its detail view (DESIGN 4.2,
// 4.3, 10.7). Reads state\hotkeys-summary.json (concord-hotkeys-summary/1: Concord's own clash verdicts and the free keys)
// and falls back to state\hotkeys.json, the binding list `concord hotkeys` writes today; the fallback
// only groups bindings by key and calls each group "maybe", because judging the context is Concord's job, not the page's.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, n, badge, cmd, plural } = C.util;
  const SUMMARY = "state\\hotkeys-summary.json", LIST = "state\\hotkeys.json";

  // the words for Concord's verdict on two bindings of one key
  const STATE = {
    clash: ["red", "Clash", "Both work at the same moment, so one press does two things (or only one of them)."],
    candidate: ["amber", "Maybe", "Concord could not prove when each key works. Try the key in game."],
    apart: ["grey", "No clash", "They work at different moments (for example one only in a menu)."]
  };
  const CONTEXT = { always: "always", scene: "in a scene", menu: "in a menu", dialogue: "in dialogue" };

  function fromList(list) {
    const byCode = new Map();
    list.forEach((b) => { if (!byCode.has(b.code)) byCode.set(b.code, []); byCode.get(b.code).push(b); });
    const clashes = [...byCode].filter(([, bs]) => new Set(bs.map((b) => b.mod)).size > 1)
      .map(([code, bs]) => ({ code, key_name: bs[0].key_name, state: "candidate", bindings: bs.map((b) => ({ mod: b.mod, label: b.label, where: b.where, user_set: b.user_set })) }));
    return { bindings: list.length, keys: byCode.size, clashes, free: null, sources: null, counted_here: true };
  }

  async function load(a) {
    const [sum, setup] = await Promise.all([a.read(SUMMARY), a.read("state\\setup.json").catch(() => null)]);
    const s = sum ? F.read.hotkeys(sum) : await a.read(LIST).then((list) => list ? fromList(list) : null);
    // the summary does not say which sources it read: the MCM menus need houseCARL, and setup's houseCARL row says
    // whether it is there (not there = only the config files' keys are in)
    const hc = setup && (setup.checks || []).find((c) => c.id === "housecarl");
    if (s && !s.sources && hc) s.sources = { mcm_menus: !C.util.houseCarlGone(hc), config_files: true };
    return s;
  }
  const real = (s) => s.clashes.filter((c) => c.state !== "apart");
  // `concord hotkeys` reads the settings sheets, which `concord sheet` writes; the first check does not run it, so Check
  // again runs both (no-AI re-test 21 Dec, B1: it failed at once with "no sheets"). A failed run keeps a line here.
  const STEPS = [["sheet"], ["hotkeys"]];
  const notDone = () => (F.steward ? F.steward.refusedNote("Hotkeys") : "");

  F.homeCards.push({
    id: "hotkeys", order: 50,
    async render(ctx) {
      const s = await load(ctx.adapter);
      if (!s) return `<a class="card" href="#card/hotkeys"><div class="head"><span aria-hidden="true">&#x2328;</span><h3>Hotkeys</h3>${badge("grey", "Not checked yet")}</div>
        <div class="big">Concord has not read your hotkeys yet.</div><div class="small muted">Open the card and press Check again to read them.</div><div class="foot"><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("hotkeys")}</a>`;
      const r = real(s), noMcm = s.sources && s.sources.mcm_menus === false;
      if (noMcm) return `<a class="card gone" href="#card/hotkeys">
        <div class="head"><span aria-hidden="true">&#x2328;</span><h3>Hotkeys</h3>${badge("grey", "Needs houseCARL")}</div>
        <div class="big">Needs houseCARL to read the keys set in your MCM menus.</div>
        <div class="small">Still here without it: keys from config files (${n(s.bindings)} bindings), and ${plural(r.length, "clash", "clashes")} among them.</div>
        <div class="foot"><span>houseCARL: Settings &gt; Tools</span><span class="sp"></span><span class="go">Open what works &#x2192;</span></div></a>`;
      const first = r[0];
      return `<a class="card${r.length ? " warn" : " good"}" href="#card/hotkeys">
        <div class="head"><span aria-hidden="true">&#x2328;</span><h3>Hotkeys</h3>${r.length ? badge("amber", plural(r.length, "clash", "clashes")) : badge("green", "No clashes")}</div>
        <div class="big">${r.length ? `${plural(r.length, "key is", "keys are")} used by more than one mod.` : "No key is used by two mods at the same moment."}</div>
        <div class="small muted">${first ? `${esc(first.key_name)}: ${first.bindings.map((b) => esc(b.mod)).join(" and ")}. ` : ""}${n(s.bindings)} bindings on ${n(s.keys)} keys in total.</div>
        <div class="foot"><span>From MCM menus and config files</span><span class="sp"></span><span class="go">Open &#x2192;</span></div>${cmd("hotkeys")}</a>`;
    }
  });

  async function view(ctx) {
    const s = await load(ctx.adapter);
    const what = `<p>Every key binding your MCM menus and config files show, including what the game itself uses.</p>`;
    const why = `<p>Two mods on one key means one of them never gets the press, or both fire at once.</p>`;
    if (!s) return F.detail({ title: "Hotkeys", steps: STEPS, what, why, todo: "<p>Press Check again. Concord reads your mods' settings, then the keys from your MCM menus and config files.</p>",
      body: `<div class="panel"><h3>Not read yet</h3>${notDone()}<p class="muted">Concord has not read your hotkeys for this list yet.</p></div>` });
    const r = real(s), apart = s.clashes.filter((c) => c.state === "apart");
    const whyOf = (c) => c.bindings.map((b) => b.why).filter(Boolean)[0];
    const noMcm = s.sources && s.sources.mcm_menus === false;
    const row = (c) => `<tr><td><b class="mono">${esc(c.key_name)}</b></td><td>${badge(STATE[c.state][0], c.probably ? "Probably no clash" : STATE[c.state][1])}<div class="small muted">${whyOf(c) ? esc(whyOf(c)) : STATE[c.state][2]}</div></td>
      <td>${c.bindings.map((b) => `${esc(b.mod)}: ${esc(b.label)}${b.context ? ` <span class="small muted">(${esc(CONTEXT[b.context] || b.context)}${b.proven ? ", from its script" : ""})</span>` : ""}${b.user_set ? ` ${badge("grey", "set by you")}` : ""}<br><span class="small muted">${esc(b.where)}</span>`).join("<br>")}</td></tr>`;
    const copy = `Hotkeys (Concord): ${s.bindings} bindings on ${s.keys} keys.\n` + r.map((c) => `- ${c.key_name}: ${c.bindings.map((b) => b.mod + " (" + b.label + ")").join(" / ")} [${STATE[c.state][1]}]`).join("\n");
    return F.detail({ title: "Hotkeys", steps: STEPS, report: "state\\hotkeys.md", copy, what, why,
      todo: `<p>Change one of them in its MCM menu. The free keys below show what is left.</p>`,
      body: `${notDone()}${noMcm ? `<div class="panel small" role="status">${badge("amber", "houseCARL not installed")} Only the keys from config files are here. The keys set in MCM menus need houseCARL to read the menus. ${F.needsHouseCarl()}</div>` : ""}
      <div class="panel"><h3>${r.length ? plural(r.length, "key used by two mods", "keys used by two mods") : "No clashes"}</h3>
        ${r.length ? `<table><thead><tr><th>Key</th><th>Concord's verdict</th><th>Used by</th></tr></thead><tbody>${r.map(row).join("")}</tbody></table>` : `<p class="muted">No key is used by two mods at the same moment.</p>`}
        ${s.counted_here ? `<p class="small muted" data-fs="mt-8px">This Concord writes no verdicts yet, so every shared key shows as Maybe. The full report has Concord's reading of each one.</p>` : ""}</div>
      ${apart.length ? `<details class="item"><summary><span class="t">${plural(apart.length, "shared key that is no clash", "shared keys that are no clash")}</span></summary><div class="body"><table><tbody>${apart.map(row).join("")}</tbody></table></div></details>` : ""}
      <div class="panel small">${s.free ? `<b>Free keys:</b> ${s.free.slice(0, 40).map((k) => esc(k.key_name)).join(", ")}${s.free.length > 40 ? " &hellip;" : ""}` : `<span class="muted">The free keys are listed in the full report.</span>`}</div>` });
  }

  F.pages.push({ route: /^card\/hotkeys(\/|$)/, render: view });
  F.hotkeys = { fromList, load };
})(window.Concord);
