// A list changed while a check runs (the bridge adapter over a made-up host; review seam023_1224): node, no browser, no packages.
// Run: node tests/seam023.test.js (in src/Concord.Desktop/web/full).
"use strict";
const fs = require("fs"), path = require("path"), vm = require("vm");
const core = path.join(__dirname, "..", "..", "js", "core");
global.window = global;
global.Concord = { noHc: { follows: () => false, leaves: () => false, leave() {} }, util: { noteProgress() {} } };
vm.runInThisContext(fs.readFileSync(path.join(core, "bridge-adapter.js"), "utf8"));
const C = global.Concord;
let passed = 0, failed = 0;
const ok = (c, what, got) => { if (c) passed++; else { failed++; console.log("FAIL  " + what + (got === undefined ? "" : "  -> " + got)); } };
const wait = () => new Promise((r) => setTimeout(r, 20));

function host() {
  const h = { on: {}, runs: [], kept: [], list: "C:/A" };
  h.bridge = { on: (e, f) => { h.on[e] = f; }, call: async (t, f) => {
    if (t === "hello") return { settings: { workspace: { root: h.list } } };
    if (t === "workspace.use") { h.list = f.instance; return { workspace: { root: h.list } }; }
    // the host builds the command with the list that is open now
    if (t === "run") { const r = { runId: "r" + (h.runs.length + 1) }; h.runs.push({ args: f.args.join(" "), list: h.list }); return r; }
    if (t === "runs.remember") h.kept.push(f.job.title);
    if (t === "runs.history") return { jobs: [] };
    return {};
  } };
  h.exit = (a, id) => { const d = { runId: id, code: 0, outcome: "ok", seconds: 1 }; if (h.on["run.exit"]) h.on["run.exit"](d); else a.runEvent("run.exit", d); };
  h.ran = () => h.runs.map((r) => r.args + " on " + r.list).join(", ");
  return h;
}
const step = (args) => ({ id: args.split(" ")[0], label: args, args: args.split(" ") });

(async () => {
  let h = host(), a = new C.BridgeAdapter(h.bridge);
  await a.info();
  await a.run({ title: "Check my list", steps: [step("extract"), step("records")] }, {});
  await wait();
  await a.useWorkspace({ instance: "C:/B", profile: "Main" });
  let j = (await a.jobs())[0];
  ok(j.state === "running" && j.elsewhere === true, "the check of the first list still runs, and is told apart", JSON.stringify([j.state, j.elsewhere]));
  h.exit(a, "r1"); await wait();
  ok(h.ran() === "extract on C:/A", "no step of the first list's check runs on the second list", h.ran());
  j = (await a.jobs())[0];
  ok(j.state === "failed" && /Another list was opened/.test(j.error.first_line) && /start the check there/.test(j.error.first_line), "it says why it ended, and what to do", JSON.stringify(j.error));
  ok(h.kept.length === 0, "it is not kept as a check of the second list", h.kept.join());
  await a.run({ title: "Check the second", steps: [step("extract")] }, {}); await wait();
  h.exit(a, "r2"); await wait();
  ok(h.kept.join() === "Check the second" && h.ran() === "extract on C:/A, extract on C:/B", "a check of the open list is kept", h.kept.join() + "; " + h.ran());

  // getting a helper program has nothing to do with a list: it goes on
  h = host(); a = new C.BridgeAdapter(h.bridge);
  await a.info();
  await a.run({ title: "Get houseCARL", steps: [step("tools get housecarl"), step("tools check")] }, {}); await wait();
  ok(!C.checksList((await a.jobs())[0]), "a download is no check of a list");
  await a.useWorkspace({ instance: "C:/B", profile: "Main" });
  h.exit(a, "r1"); await wait(); h.exit(a, "r2"); await wait();
  ok((await a.jobs())[0].state === "done" && h.runs.length === 2 && h.kept.join() === "Get houseCARL", "a download goes on while the list is changed", h.ran());
  ok(C.checksList({ steps: [step("tools check"), step("extract")] }), "a check with a look at the tools first is a check");
  console.log(`${passed} passed, ${failed} failed`);
  process.exit(failed ? 1 : 0);
})();
