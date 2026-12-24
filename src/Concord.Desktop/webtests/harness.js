// Web A's test harness: loaded by web/index.html from disk with the fake adapter when the URL has ?do= or ?test=
// (main.js), never inside the window. ?do=step;step runs after the first page is drawn, for screenshots:
//   click:<css>    type:<css>=<text>    route:<hash>    wait:<ms>    stopall (Stop on every running job)
//   fx:<name>      a state from the real-list tests (FX below: longsave, manyplugins, dllsfine, nexusnever, fixesin, stopping, slowpage,
//                  plan: the updates plan at ?plan=<file URL>)
// When the steps are done: body[data-done="1"].
window.Concord = window.Concord || {};
(function (C) {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  async function waitFor(pred, ms) {
    const end = Date.now() + (ms || 4000);
    while (Date.now() < end) { const v = await pred(); if (v) return v; await sleep(25); }
    return null;
  }
  async function go(route) {
    // Chrome drops address changes after about 200 in a short time, without an error: change it only when it differs, and say so
    if (location.hash !== "#" + route) history.replaceState(null, "", "#" + route);
    if (location.hash !== "#" + route) throw new Error("the browser refused the route " + route);
    await C.app.render();
  }
  // fx:<name> changes the fake's notes to a state from the real-list tests (guifixweb1221 screenshots)
  const FX = {
    longsave(a) {
      const s = "Save81_" + "0123456789ABCDEF".repeat(10) + "_Hero_Riften";
      a.files["state\\saves\\list.json"] = { saves: [{ save: s, written: "2026-12-20T08:39:02", verdict: "OK", report: `state\\saves\\${s}.json` }] };
      a.files[`state\\saves\\${s}.json`] = { save: s + ".ess", written: "2026-12-20T08:39:02", long_strings: [], near_strings: [], suspended_by_script: [{ name: "<no data>", count: 40 }],
        active_by_script: [{ name: "<empty>", count: 121 }], verdict: "OK", verdict_line: "OK: no string at or near the 4096 limit [387 active / 193 suspended stacks, 173 queued calls; StorageUtil 24.5 MB]", fixes: [] };
    },
    manyplugins(a) {
      const rows = [];
      for (let i = 0; i < 140; i++) rows.push({ plugin: `Fixture Plugin ${String(i).padStart(3, "0")}.esp`, mod: "Fixture Mod " + i, settled: 2, advisory: 0,
        open: i % 4 === 0 ? { dangling: 1 + (i % 7) } : i % 4 === 1 ? { unbound_object: 3 + i } : { "facegen:split_bake": 2, "facegen:bake_absent": 1 },
        groups: i % 4 === 0 ? ["dangling -> 0A1B2C:Fixture.esm (STAT): 3 record(s), e.g. FxRefA, FxRefB"] : i % 4 === 1 ? ["unbound_object FxQuestScript.TargetRef: 12 record(s), e.g. FxQuest01"]
          : ["facegen split_bake: mesh Fixture Faces / tint Fixture Tints: 2 record(s), e.g. FxNpc01"], findings: [] });
      rows.unshift({ plugin: "PG_1.esp", mod: "ParallaxGen Output", open: { dangling: 9 }, settled: 0, advisory: 0, groups: ["dangling -> 0A1B2C:Fixture.esm (STAT): 9 record(s), e.g. FxRefP"], findings: [] });
      for (let i = 0; i < 40; i++) rows.push({ plugin: `Quiet ${i}.esp`, mod: "Quiet", open: {}, settled: 25, advisory: 1, groups: [], findings: [] });
      a.files["state\\hccheck.json"] = { taken: "2026-12-20T09:21:44", house_carl: "2.2.3", scripts: true, plugins: 3689, total: 192659, listed: rows.length, rows, unreadable: [], notes: [], faces: true, seeds: 0 };
    },
    dllsfine(a) {
      const d = a.files["state\\skse-dlls.json"];
      d.dlls = d.dlls.filter((x) => x.verdict === "ok" || x.verdict === "helper").map((x) => Object.assign(x, { log: x.log || "loaded correctly" }));
      d.notes = ["natives (leads, before playing): 3 natives bound"];
    },
    nexusnever(a) { a.files["state\\nexus.json"] = { taken: "", linked: 0, mods: [], problems: [], offline: true, not_asked: 2397 }; },
    fixesin(a) {
      const cr = a.files["state\\crashes.json"];
      for (const g of cr.groups) for (const k of g.known_fixes || []) Object.assign(k, { installed_in: k.name, installed_file: "x.dll", installed_at: "2026-12-19T10:00:00", crashed_since: false });
      const g = cr.groups.find((x) => (x.known_fixes || []).length > 1);
      if (g) g.known_fixes[1].crashed_since = true;
    },
    async stopping(a) {
      a.speed = 0;
      const real = a.stop.bind(a);
      a.stop = (id) => new Promise((r) => setTimeout(() => r(real(id)), 60000));
      a.startJob({ title: "Full check", steps: [{ id: "records", label: "Plugin records through houseCARL", args: ["records"] }, { id: "hccheck", label: "Every plugin checked (houseCARL)", args: ["hccheck"] }] }, { offline: true }, { at: 0, done: 0, of: 0 });
    },
    slowpage() { const home = C.routes.home; C.routes.home = async (ctx) => { await sleep(60000); return home(ctx); }; },
    // plan: a real list's state\updates-plan.json, kept outside the repo, named by ?plan=<file URL> (updates020 shots)
    async plan(a) {
      const t = await new Promise((res) => { const x = new XMLHttpRequest(); x.open("GET", q.get("plan")); x.onload = () => res(x.responseText); x.onerror = () => res(null); x.send(); });
      if (t) a.files["state\\updates-plan.json"] = JSON.parse(t); else console.error("harness: no plan at " + q.get("plan"));
    }
  };

  async function steps(list) {
    for (const st of list.filter(Boolean)) {
      const [k, ...rest] = st.split(":"), v = rest.join(":");
      await sleep(60);
      if (k === "click") {
        const el = await waitFor(() => document.querySelector(v), 2000);
        if (el) el.click(); else console.error("harness: nothing matches " + v);
      } else if (k === "route") await go(v);
      else if (k === "wait") await sleep(Number(v));
      else if (k === "type") {   // type:<css>=<text>
        const at = v.lastIndexOf("="), el = await waitFor(() => document.querySelector(v.slice(0, at)), 2000);
        if (el) { el.value = v.slice(at + 1); el.dispatchEvent(new Event("input", { bubbles: true })); } else console.error("harness: nothing matches " + v);
      }
      else if (k === "stopall") { for (const j of await C.app.a.jobs()) if (j.state === "running") await C.app.a.stop(j.id); }
      else if (k === "fx" && FX[v]) { await FX[v](C.app.a); await C.app.render(); }
    }
  }
  const q = new URLSearchParams(location.search);
  C.H = { sleep, waitFor, go, steps };
  C.H.ready = steps((q.get("do") || "").split(";")).then(() => { document.body.dataset.done = "1"; });
})(window.Concord);
