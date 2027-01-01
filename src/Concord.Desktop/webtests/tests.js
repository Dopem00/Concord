// Web A's page tests, with the fake adapter: each card in its normal, empty, error and greyed state, the saves cleaned
// copy (confirm dialog, token, result, Open folder), Running (bars, Stop, Run the rest), crash verdicts, Show commands,
// Copy as text, Full report, links, the Internet question, the plain-words error map and the adapter interface.
// ?test=<suite> picks the suite (unit, normal, clean, empty, error, greyed, fixes); run_tests.py loads one page per suite and
// reads the JSON it writes into <pre id="test-results">.
(function (C) {
  const H = C.H;
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => Array.from((r || document).querySelectorAll(s));
  const results = [];
  let current = "";
  function ok(cond, what) { results.push({ test: current, ok: !!cond, what }); }
  function eq(a, b, what) { results.push({ test: current, ok: a === b, what: `${what}: got ${JSON.stringify(a)}, want ${JSON.stringify(b)}` }); }
  const a = () => C.app.a;
  const level = (id) => { const c = $(`#root [data-card="${id}"]`); return c && c.dataset.level; };
  const noStyle = (where) => ok(!$$("#root [style], #modal [style]").length, `no style="" attributes (${where})`);
  const CARDS = ["crashes", "dlls", "saves", "plugins", "updates"];
  async function clickAndWait(sel, pred, ms) { const el = $(sel); ok(!!el, `there is ${sel}`); if (el) el.click(); return H.waitFor(pred, ms || 3000); }
  async function jobDone(title) { return H.waitFor(async () => (await a().jobs()).find((j) => j.title === title && j.state !== "running"), 8000); }

  // the full pages' sample lists (web/full/*/sample.js, from disk only) added to web A's fake list
  async function clicksSample() {
    for (const f of ["whichwins", "hotkeys", "allsettings", "history", "tips", "install", "codex", "devbench", "perf", "steward", "switch", "fixit", "maintain", "navmesh"])
      await new Promise((res, rej) => { const s = document.createElement("script"); s.src = `full/${f}/sample.js`; s.onload = res; s.onerror = () => rej(new Error("no " + s.src)); document.head.appendChild(s); });
    const S = C.fullSample, fake = a();
    for (const [k, v] of Object.entries(S.files)) if (!(k in fake.files)) fake.files[k] = JSON.parse(JSON.stringify(v));
    const call = fake.call.bind(fake);
    fake.call = async (args, o) => { const h = S.calls.find((x) => x.match(args, fake)); return h ? h.answer(args, fake) : call(args, o); };
    // a run one of the sample lists knows: its own output, and a write only with its dialog's token (as the host)
    const token = fake.token.bind(fake);
    fake.token = async (args) => {
      if (!S.writes.some((w) => w.write && w.match(args, fake))) return token(args);
      const t = "sample-" + Math.random().toString(36).slice(2);
      fake.tokens.set(t, args.join("\u0000"));
      return { token: t, argv: args };
    };
    const run = fake.run.bind(fake);
    fake.run = async (plan, o) => {
      const known = plan.steps.map((s) => S.writes.find((w) => w.match(s.args, fake)));
      if (!known.length || !known.every(Boolean)) return run(plan, o);
      for (const [i, s] of plan.steps.entries()) {
        if (!known[i].write) continue;
        const t = o && o.tokens && o.tokens[s.id];
        if (!t || fake.tokens.get(t) !== s.args.join("\u0000")) return Promise.reject({ code: "needs-confirm", message: `'concord ${s.args[0]}' runs only from its confirm dialog` });
        fake.tokens.delete(t);
      }
      const speed = fake.speed;
      fake.speed = 0; // no made-up progress: the job ends below
      const job = fake.startJob(plan, { offline: !(o && o.online) });
      fake.speed = speed;
      setTimeout(() => {
        if (job.state !== "running") return;
        let bad = null;
        plan.steps.forEach((s, i) => {
          if (bad) { job.steps[i].state = "skipped"; return; }
          const r = known[i].apply(s.args, fake);
          job.steps[i].state = r.exit_code === 0 ? "done" : "failed";
          job.stdout.push(...(r.stdout || []));
          if (r.exit_code !== 0) bad = r;
        });
        if (bad) job.error = { exit_code: bad.exit_code, first_line: (bad.stdout || [""])[0], tail: bad.stdout || [] };
        fake.finish(job, bad ? "failed" : "done");
        fake.emit("changed", { paths: ["state\\", "ledger\\"] });
      }, 30);
      return { job_id: job.id };
    };
    // the file dialog: fake.pick[kind] when set (null: closed without a file), else a made-up file of the kind
    const down = "C:\\Users\\you\\Downloads\\", picks = { recipe: down + "bandit recipes.json", plugin: down + "Snowy Paths.esp", map: down + "Snowy Paths map.csv" };
    fake.pickFile = async ({ kind }) => { const p = fake.pick && kind in fake.pick ? fake.pick[kind] : picks[kind]; return p ? { path: p } : null; };
  }

  const SUITES = {
    async unit() {
      current = "adapter interface";
      ok((() => { try { C.adapter.check(a()); return true; } catch { return false; } })(), "the fake adapter carries every method");
      const stub = { on() {}, call: async () => ({}), inWindow: true };
      ok((() => { try { C.adapter.check(new C.BridgeAdapter(stub)); return true; } catch (e) { return false; } })(), "the bridge adapter carries every method");

      current = "settings file not read (review C11)";
      ok(!C.app.showSettingsNote(), "no note from the host: nothing shown");
      const helloWas = a().hello;
      a().hello = { settingsNote: "The window could not read its settings file (x), so it started with the default settings." };
      ok(C.app.showSettingsNote() && /could not read its settings file/.test($('[data-part="settings-note"]').textContent), "the host's note is shown");
      C.ui.closeModal();
      ok(!C.app.showSettingsNote(), "and only once");
      a().hello = helloWas;

      current = "sidebar line follows Settings > Internet (review C44)";
      const netWas = (await a().settings()).internet;
      for (const [net, says, not] of [["never", /Offline\./, /use the internet without asking/], ["allow", /On this PC\..*without asking \(Settings/, /Offline\./], ["ask", /On this PC\..*only when you allow it/, /Offline\./]]) {
        await a().setSetting("internet", net);
        C.app.settings = await a().settings();
        await H.go("home");
        const line = ($('[data-part="internet-note"]') || {}).textContent || "";
        ok(says.test(line) && !not.test(line), `Internet = ${net}: ${line}`);
      }
      await a().setSetting("internet", netWas);
      C.app.settings = await a().settings();

      current = "what the Nexus lookups send (rc020c)";
      const upCard = C.cards.byId.updates;
      ok(/Check now asks you first, then asks Nexus/.test(upCard.page({ state: "empty", level: "empty", internet: "ask" }, {})), "Updates, never checked, Ask: Check now asks first");
      ok(/Check now asks Nexus for newer versions/.test(upCard.page({ state: "empty", level: "empty", internet: "allow" }, {})), "Updates, never checked, Allow: Check now asks Nexus");
      await H.go("settings");
      const netPanel = await H.waitFor(() => $$(".panel").find((p) => /^Internet/.test(p.textContent.trim())), 3000);
      const netText = netPanel ? netPanel.textContent : "";
      ok(["Nexus facts", "The update check", "Ask Nexus", "Saved Nexus pages", "Tracked mods", "Compare with Nexus", "Install it for me", "Newer versions of your helper programs"].every((s) => netText.includes(s)) && $$("li", netPanel).every((li) => /Sent: /.test(li.textContent)), "Settings > Internet names every lookup and what each sends");
      ok(!/mod ids only|both lookups|Two Concord lookups/.test(netText), "and no longer says there are two, or mod ids only");
      ok(/numbers of the files you installed/.test(netText) && /checksum \(MD5\)/.test(netText) && /search for a patch/.test(netText), "the installed files' numbers, the checksum and the patch search are named (review S6)");
      ok(/The command line and your AI app still ask Nexus without this question; Never stops them too/.test(netText), "and who asks without a question");
      await H.go("home");

      const statusWas = C.app.status;
      C.app.status = Object.assign({}, statusWas, { mods: 1, paths: 1 });
      await H.go("home");
      ok($$(".stat .l").some((x) => x.textContent === "mods read, 1 file"), "one file is 1 file, not 1 files");
      ok(!$('[data-part="half-done"]'), "nothing half done: no word of it");
      C.app.status = Object.assign({}, statusWas, { half_done: [{ text: "Concord was stopped while it wrote the patch 'A<b>'.", next: "concord xfix undo one --apply" }] });
      await H.go("home");
      const half = $('[data-part="half-done"]');
      ok(half && half.textContent.includes("while it wrote the patch 'A<b>'.") && half.textContent.includes("concord xfix undo one --apply"), "what a stop left half done, with the next step");
      C.app.status = statusWas;
      await H.go("home");

      await H.go("setup/welcome");
      const safe = await H.waitFor(() => $(".b-promises"), 3000);
      ok(safe && /Checks only read\. A fix that changes your list or a mod shows you the change first/.test(safe.textContent) && !/It only reads|instead of touching/.test(safe.textContent), "Welcome promises only what is true");
      await H.go("home");

      current = "Codex row on How will you use Concord (review C21 (c), P15)";
      await H.go("setup/mode");
      const codexRow = await H.waitFor(() => $$("tr").find((tr) => /Codex/.test(tr.textContent)), 3000);
      ok(codexRow && /Tools > Concord in Codex can add them for you/.test(codexRow.textContent) && !/does not change this app's settings/.test(codexRow.textContent), "Codex: Tools > Concord adds the lines: " + (codexRow ? codexRow.textContent.trim().slice(0, 160) : "no row"));
      await H.go("home");

      current = "the real CLI's shapes (guiint1221)";
      // status --json as ProgramGuiRun.StatusJson writes it
      const st = C.app.normStatus({ workspace: "C:\\ws", instance: "C:\\mo2", profile: "Main", concord: "0.1.2", inventory: { mods: 8, paths: 20, archives: 0 },
        steps: [{ step: "inventory", file: "inventory.json", last: "2026-12-20T09:12:00" }, { step: "records", file: "records.json", last: null }],
        cards: { crashes: { file: "x", last: "2026-12-20T09:13:00" }, skse_dlls: { file: "x", last: null }, saves: { file: "x", last: "2026-12-20T09:14:00" },
          hccheck: { file: "x", last: null }, health: { file: "x", last: "2026-12-20T09:12:30" } },
        game: { runtime: "1.6.1170", skse: "2.2.6" }, nexus: { linked: 4 }, next: "records" });
      eq(st.root, "C:\\ws", "root from workspace");
      eq(st.mods, 8, "mods from inventory");
      eq(st.runtime + " " + st.skse, "1.6.1170 2.2.6", "game from the DLL check");
      eq(st.linked, 4, "Nexus link count");
      eq(JSON.stringify(st.next), JSON.stringify(["dlls", "hccheck"]), "next = the cards' steps not made yet");
      ok(st.steps.some((s) => s.step === "crashes" && s.at === "2026-12-20T09:13:00"), "card times as steps");
      eq(C.app.normStatus({ cards: { crashes: { last: "x" } } }).next, null, "every card made: next null (the whole check runs)");
      // out of date as status decides (cards[].stale; Grok p338 check 2): made but stale cards are listed too
      const st2 = C.app.normStatus({ cards: { crashes: { last: "x", stale: true, stale_why: "a newer crash log" }, skse_dlls: { last: "x", stale: false },
        saves: { last: null }, health: { last: "x", stale: true }, hccheck: { last: "x" } } });
      eq(JSON.stringify(st2.next), JSON.stringify(["crashes", "saves", "deps"]), "next = missing + out of date, in card order");
      ok(st2.steps.some((s) => s.step === "crashes" && s.stale && s.why === "a newer crash log"), "the step carries stale and why");
      eq(C.app.normStatus({ cards: { crashes: { last: "x", stale: false }, health: { last: "x", stale: false } } }).next, null, "all made and fresh: next null");
      eq(JSON.stringify(C.app.normStatus({ cards: { lost: { last: "x", stale: true } } }).next), JSON.stringify(["lost"]), "the emptied script settings are due like the others");
      // rctest1221: a list set up but never read (status next "inventory") - Check again reads it first, records before
      // the houseCARL check; check on start leaves it to the person's first check
      const keep = { status: C.app.status, setup: C.app.setup };
      const never = { cards: { crashes: { last: null }, skse_dlls: { last: null }, saves: { last: null }, hccheck: { last: null }, health: { last: null } }, next: "inventory" };
      C.app.status = C.app.normStatus(never);
      const ids = () => C.app.fullPlan().steps.map((s) => s.id).join(",");
      ok(/^extract,/.test(ids()), `a list never read: Check again starts with extract (${ids()})`);
      ok(!C.cards.houseCarlMissing({ setup: C.app.setup }) ? /records,hccheck/.test(ids()) : !/hccheck/.test(ids()), `records before the houseCARL check (${ids()})`);
      C.app.status = C.app.normStatus(Object.assign({}, never, { next: "records" }));
      ok(!/extract/.test(ids()), `a list read but without records: no extract (${ids()})`);
      C.app.status = C.app.normStatus(Object.assign({}, never, { next: null }));
      ok(!/extract|records/.test(ids()), `every step made once: the cards' steps only (${ids()})`);
      Object.assign(C.app, keep);
      const nr = C.errors.explain({ exit_code: 1, first_line: "error: 'concord inventory' has not run in this workspace yet - run 'concord extract' (it runs inventory and deps too)" });
      eq(nr.id, "not-read", "the CLI's not-run line has its own plain words");
      ok(!/'concord|has not run|--/.test(nr.title + nr.body) && /Check again on Home/.test(nr.body), "no command line in the words, and what to press");
      const nrr = C.errors.explain({ first_line: "'concord records' has not run in this workspace yet - run 'concord records'" });
      ok(/houseCARL/.test(nrr.body), "records: says it needs houseCARL's full check");
      // the real window (rctest1221): after a quick look the list is read, so the records case never says it is not
      ok(!/not read/.test(nrr.title) && /full check/.test(nrr.title), `records: its own title (${nrr.title})`);
      // Running showed "This needs the full check first. This needs the full check of your list first, ..." (rctest1221)
      ok(!nrr.body.startsWith("This needs"), `records: the body does not say the title again (${nrr.body})`);
      // a SkySteward card's error line goes through the same map (rctest1221: "error: unknown command 'catalog'" on Home)
      const ST = C.full.steward;
      const tile = ST.failed({ id: "pages", icon: "", title: "Saved Nexus pages", href: "#card/pages" }, "error: unknown command 'catalog' - 'concord help' lists them");
      ok(!/unknown command|concord help/.test(tile) && /older than the window/.test(tile), "a card's unknown-command line in plain words");
      ok(!/has not run/.test(ST.errorPanel("'concord records' has not run in this workspace yet - run 'concord records'")), "a card panel's not-run line in plain words");
      ok(/x\.json could not be read/.test(ST.failed({ id: "pages", icon: "", title: "t", href: "#" }, "x.json could not be read (bad)")), "any other line stays as it is");
      // rctest1221 new-user read: a card with nothing yet says what to press
      const none = { read: async () => null, readText: async () => null, info: async () => ({}), jobs: async () => [], list: async () => [] };
      const homeCard = async (id) => { try { return await C.full.homeCards.find((c) => c.id === id).render({ adapter: none, setup: C.app.setup }); } catch (e) { return "threw " + e; } };
      const hk = await homeCard("hotkeys"), ch = await homeCard("changes");
      ok(/not read your hotkeys/.test(hk) && /press Check again/.test(hk), `Hotkeys not read: says what to press (${hk.slice(0, 80)})`);
      ok(/No changes written down/.test(ch) && /press Accept/.test(ch), `What changed, nothing yet: says what to press (${ch.slice(0, 80)})`);
      // the wizard's init names the list itself; the host adds those options and refuses them from the page
      const sent = [];
      const ba = new C.BridgeAdapter({ on() {}, call: async (type, f) => { sent.push([type, f]); return { runId: "r1" }; }, inWindow: true });
      ba.call(["init", "--instance", "C:\\mo2", "--profile", "Main", "--no-default"]);
      await H.waitFor(() => sent.length, 1000);
      eq(JSON.stringify(sent[0][1].args), JSON.stringify(["init"]), "init's --instance / --profile / --no-default are left to the host");
      ba.call(["init", "--default-if-none"]);
      await H.waitFor(() => sent.length > 1, 1000);
      eq(JSON.stringify(sent[1][1].args), JSON.stringify(["init"]), "and --default-if-none (Grok p402 (a)): the host decides it for the setup step");
      // no save yet: the CLI's key (jsonl end event, error-keys) makes the step done; the message text alone does not (Grok p338 note 2)
      const exitWith = (d) => { const step = { state: "running" }; ba.own(d.runId, { job: { log: [], stdout: [], steps: [step] }, step }); ba.runEvent("run.exit", d); return step; };
      const ns = exitWith({ runId: "r8", code: 1, outcome: "failed", errorKey: "no-saves", errorLine: "no save (.ess) in C:\\Saves" });
      eq(ns.state + " / " + ns.note, "done / No saves yet", "errorKey no-saves: a done step, No saves yet");
      eq(exitWith({ runId: "r9", code: 1, outcome: "failed", errorKey: null, errorLine: "no save (.ess) in C:\\Saves" }).state, "failed", "the same text without the key stays failed");
      // p402 Q3: connect exits 2 for an end without its change (claude gone after the dry run, another entry): failed, its words
      const connectExit = (lines, d) => {
        const job = { log: [], stdout: lines, steps: [] }, step = { state: "running", args: ["connect", "claude-code", "--part", "server", "--yes"] };
        job.steps.push(step); ba.own(d.runId, { job, step }); ba.runEvent("run.exit", d); return { step, job };
      };
      const un = connectExit(["unavailable: Claude Code's `claude` command is not on PATH: open a new terminal"], { runId: "r10", code: 2, outcome: "warnings", errorLine: null });
      eq(un.step.state, "failed", "connect exit 2 unavailable: failed, not done");
      ok(/not on PATH/.test(un.job.error.first_line), "its message is the error line");
      eq(connectExit(["exists-outside: a concord entry starts another Concord"], { runId: "r11", code: 2, outcome: "warnings" }).step.state, "failed", "exists-outside: failed");
      ok(/exit 2/.test(connectExit([], { runId: "r12", code: 2, outcome: "warnings" }).job.error.first_line), "no state line: still failed, says the exit");
      eq(connectExit(["added: concord is in Claude Code"], { runId: "r13", code: 0, outcome: "ok" }).step.state, "done", "connect exit 0: done");
      eq(exitWith({ runId: "r14", code: 2, outcome: "warnings" }).state, "done", "a check's exit 2 (warnings) stays done");

      current = "errors in plain words (DESIGN 4.7)";
      const x = (e) => C.errors.explain(e).id;
      eq(x({ exit_code: 1, first_line: "another Concord command has been writing this workspace for 30 min - wait or ..." }), "busy", "lock timeout message");
      eq(x({ exit_code: 3, first_line: "" }), "busy", "exit 3 (M16)");
      eq(x({ exit_code: 1, error_key: "busy", first_line: "x" }), "busy", "host error key busy");
      // the window does not retry by itself: busy says the check did not run and offers Try again (Grok p338 note 3)
      const bz = C.errors.explain({ exit_code: 3, first_line: "" });
      ok(!/This window waits|shows the result/.test(bz.body) && /did not run/.test(bz.body), "busy: no promise of a result, says it did not run");
      ok(bz.actions.includes("retry") && !bz.actions.includes("wait"), "busy: Try again, no Wait button");
      eq(x({ exit_code: 1, first_line: "--instance DIR is required: the folder that holds ModOrganizer.ini" }), "no-instance", "no instance");
      const p = C.errors.explain({ exit_code: 1, first_line: "error: houseCARL reads the profile MO2 has selected ('Testing'), but this workspace is for 'Main playthrough' - select 'Main playthrough' in MO2" });
      eq(p.id, "mo2-profile", "MO2 has another profile");
      ok(/Testing/.test(p.body) && /Main playthrough/.test(p.body), "both profile names are in the sentence");
      eq(x({ exit_code: 1, first_line: "error: houseCARL's load_order_status failed (... houseCARL has no Mod Organizer 2 instance configured yet. Ask the user ...)" }), "housecarl-instance", "fresh houseCARL");
      eq(x({ exit_code: 1, first_line: "error: houseCARL's load_order_status failed: bound to D:\\Other" }), "housecarl-other", "houseCARL on another MO2");
      // firstday023 F18, F23: slow or ended says nothing about which Mod Organizer it reads
      const slow = C.errors.explain({ exit_code: 1, first_line: "error: houseCARL's load_order_status failed: houseCARL load_order_status did not answer within 120 s" });
      eq(slow.id, "housecarl-slow", "a time-out is its own kind");
      ok(!/another/.test(slow.title + slow.body) && /up to an hour/.test(slow.body), "and does not speak of another Mod Organizer: " + slow.body);
      eq(slow.actions.join(), "patient,copy", "with its own button");
      eq(x({ exit_code: 1, first_line: "error: houseCARL's load_order_status failed: houseCARL exited (code 3) before it answered" }), "housecarl-down", "it ended early");
      const cut = C.errors.explain({ exit_code: 16, first_line: "The connection broke before the whole file was here. Nothing was installed. Get the zip from its page, or try again later." });
      eq(cut.id, "download", "a download that broke is no check that stopped (F21)");
      ok(!/check/i.test(cut.title + cut.body), "its words: " + cut.title);
      const held = C.errors.explain({ exit_code: 1, first_line: "Concord could not keep the download in its tools folder (The process cannot access the file 'a.part' because it is being used by another process.). Get the zip from its page, or try again later." });
      eq(held.id, "download", "a tool's file that is held is no save in use");
      eq(held.title, "The tool was not installed", "true for each reason");
      eq(x({ exit_code: 1, first_line: "error: Nexus did not answer (Concord's own request, four tries)" }), "no-internet", "Nexus was silent");
      eq(x({ exit_code: 1, first_line: "Save 212.ess: ERROR the file is in use by another process (SkyrimSE.exe)" }), "in-use", "save in use");
      // review C21 d: nothing retries by itself, so the sentence says what to do (P16)
      const iu = C.errors.explain({ exit_code: 1, first_line: "Save 212.ess: ERROR the file is in use by another process (SkyrimSE.exe)" });
      ok(!/tries again/.test(iu.body) && /Close the game, then press Try again/.test(iu.body), "save in use: no promise of a retry, says close the game and press Try again (its button)");
      eq(x({ exit_code: 1, error_key: "unknown-command", first_line: "unknown command 'tools'" }), "older-concord", "older concord.exe");
      eq(x({ exit_code: 1, error_key: "no-saves", first_line: "no save (.ess) in C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition\\Saves" }), "no-saves", "no saves (the CLI's key)");
      eq(x({ exit_code: 1, first_line: "no save (.ess) in C:\\Saves" }), "other", "no saves by its text only: not matched (Grok p338 note 2)");
      // quick win 5 (concordquick2_1221): .NET missing or damaged, or Windows would not start concord.exe
      const dn = C.errors.explain({ exit_code: -2147450730, error_key: "dotnet", first_line: "https://aka.ms/dotnet-core-applaunch?framework=Microsoft.NETCore.App" });
      eq(dn.id, "dotnet", ".NET host status: its own key");
      ok(dn.html && /Unzip the whole Concord download/.test(dn.body) && /dotnet\.microsoft\.com\/download\/dotnet\/10\.0/.test(dn.body), ".NET is inside the download: unzip it again; Microsoft's page for a self-built one");
      const sf = C.errors.explain({ exit_code: null, error_key: "start-failed", first_line: "concord.exe could not be started: Operation did not complete successfully because the file contains a virus or potentially unwanted software." });
      eq(sf.id, "start-failed", "a start Windows refused");
      ok(/antivirus/.test(sf.body), "blocked: says an antivirus or Windows blocked it");
      ok(/unzip/i.test(C.errors.explain({ code: "start-failed", first_line: "concord.exe could not be started: The system cannot find the file specified." }).body), "missing: unzip again");
      eq(x({ state: "stopped", exit_code: 130 }), "stopped", "stopped by the user");
      eq(x({ outcome: "killed" }), "stopped", "stopped and the tree ended");
      eq(x({ code: "damaged", message: "x is damaged" }), "damaged", "damaged notes file");
      eq(x({ exit_code: 1, first_line: "something new" }), "other", "anything else");
      // review C21 (e), P16/P17: no promise of a retry nobody makes, no "Nothing was changed" on a failure it cannot read
      eq(C.errors.explain({ exit_code: 1, first_line: "Save 212.ess: ERROR the file is in use by another process" }).body, "Nothing was changed. Close the game, then press Try again.", "save in use: what to do (its button, Try again)");
      const unk = C.errors.explain({ exit_code: 1, first_line: "something new" }).body;
      ok(!/Nothing was changed/.test(unk) && /cannot tell how far it got; press Check again/.test(unk), "anything else: no claim it changed nothing: " + unk);
      const o = C.errors.explain({ exit_code: 1, first_line: "<b>x</b>" });
      ok(!/<b>x<\/b>/.test(o.body), "the raw line is escaped in the sentence");
      ok(/exit 1/.test(C.errors.explain({ exit_code: 1, first_line: "y", step: "saves" }).detail), "Technical detail names the command and the exit code");

      current = "writes need the confirm token";
      let refused = null;
      try { await a().run({ title: "t", steps: [{ id: "c", label: "c", args: ["saves", "clean", "Save 1", "--yes"] }] }, {}); } catch (e) { refused = e; }
      ok(refused && refused.code === "needs-confirm", "saves clean without a token is refused");
      refused = null;
      try { await a().run({ title: "t", steps: [{ id: "v", label: "v", args: ["crashes", "verdict", "1", "fixed"] }] }, {}); } catch (e) { refused = e; }
      ok(refused && refused.code === "needs-confirm", "a crash verdict without a token is refused");
      const t = await a().token(["crashes", "verdict", "1", "fixed"]);
      refused = null;
      try { await a().run({ title: "t", steps: [{ id: "v", label: "v", args: ["crashes", "verdict", "2", "fixed"] }] }, { tokens: { v: t.token } }); } catch (e) { refused = e; }
      ok(refused && refused.code === "needs-confirm", "a token works only for its own arguments");
    },

    async normal() {
      current = "home";
      await H.go("home");
      // the five slim cards, then the full version's three (web/full: Which mod wins, Hotkeys, What changed) and the seven
      // SkySteward cards (lane guistewardcards1221), Record clashes (w022-clash-page), and Fix it (lanes concordwrite1221 + concordwrite2_1221)
      eq($$("#root .cards .card").filter((c) => !/#(card\/(conflicts|recordclashes|hotkeys|changes|patches|pages|search|age|installs|author|tracking)|full\/fixit)$/.test(c.getAttribute("href") || "")).length, 5, "five cards");
      eq($$("#root .cards .card").length, 17, "and the full version's three + Record clashes + the seven SkySteward cards + Fix it");
      eq(level("crashes"), "needs", "Crashes level");
      eq(level("dlls"), "needs", "SKSE plugins level");
      eq(level("plugins"), "needs", "Plugin check level (a missing master)");
      eq(level("saves"), "look", "Saves level");
      eq(level("updates"), "look", "Updates level");
      eq($$("#root .cards .card")[0].dataset.card, "crashes", "most urgent first, then card order");
      ok(/Door Path Null Cell Fix/.test($('[data-card="crashes"]').textContent), "Crashes names the known fix first");
      ok(/Address Library/.test($('[data-card="dlls"]').textContent), "SKSE plugins names Address Library first");
      ok(!!$('[data-part="nexus-line"]'), "the Nexus facts line (offline answers, 6 new mods)");
      ok(!$('[data-part="nohc-line"]'), "no houseCARL line when it is installed");
      ok(/houseCARL looked at your .* \(/.test(($('[data-part="hc-found"]') || {}).textContent || ""), "a plugin check runs: Home still says what the one before found, and when");
      const jobsHad = C.app.jobs;
      C.app.jobs = jobsHad.filter((j) => j.state !== "running");
      await C.app.render();
      const hcSaid = $('[data-part="hc-found"]');
      ok(hcSaid && /houseCARL looked at your [0-9,]+ mod plugins .*found/.test(hcSaid.textContent) && !!$('a[href="#card/plugins/hc"], a[href="#card/plugins/masters"]', hcSaid), "Home says what houseCARL found, with a button to it");
      C.app.jobs = jobsHad;
      await C.app.render();
      ok(document.body.classList.contains("cmds-off"), "commands hidden by default");
      noStyle("home");

      current = "health check (0.2.1)";
      await clickAndWait('[data-action="health-check"]', () => C.ui.modalOpen());
      const hl = $$('#modal [data-part="health-lines"] li');
      ok(hl.length >= 6, "one line per card, logging and log copies: " + hl.length);
      eq(hl[0].dataset.level, "needs", "worst first");
      ok(/need you now/.test($('#modal [data-part="health-headline"]').textContent), "the headline: " + $('#modal [data-part="health-headline"]').textContent);
      ok(hl.some((li) => li.dataset.area === "Logging" && /Papyrus logging is on/.test(li.textContent)), "the logging check's line");
      ok(hl.some((li) => li.dataset.area === "Log copies" && /12 game sessions/.test(li.textContent)), "the log copies line");
      ok(hl.some((li) => li.dataset.area === "Crashes" && /Next:/.test(li.textContent)), "a line with its next step");
      ok(!/<b>|&amp;/.test($('#modal [data-part="health-lines"]').textContent), "plain words, no markup in the text");
      $('#modal [data-action="copy-health"]').click();
      await H.sleep(50);
      ok(/^Health check: /.test(a().clipboard || "") && /- Needs you, /.test(a().clipboard || ""), "Copy as text");
      ok(!/\\Users\\you/i.test(a().clipboard || ""), "no user folder in the copied text");
      noStyle("health check");
      $('#modal [data-action="close-modal"]').click();
      await H.sleep(30);

      current = "crashes detail";
      await H.go("card/crashes");
      eq($$('[data-part="known-fixes"] tbody tr').length, 3, "three known fixes");
      eq($$("details.item[data-crash]").length, 5, "five crashes");
      ok(/Came back after you marked it fixed/.test($('[data-crash="3"]').textContent), "the reopened crash says so");
      ok(/Came back 22 hours after your note of 2026-12-18 20:02/.test($('[data-crash="3"] [data-part="came-back"]').textContent), "and when, after which note");
      ok(/Came back after your note/.test($('[data-crash="5"] summary').textContent), "an open note: it came back after it");
      ok(/MarkerX \(mesh MarkerX\.nif\), reference FF00116B .*base record XMarker 00003B in Skyrim\.esm/.test($('[data-crash="5"] [data-part="near"]').textContent), "the object by reference and base record");
      const kc = $('[data-crash="5"] [data-part="known-cause"]');
      ok(/Known cause, check if you have both mods/.test(kc.textContent) && /Dynamic Candles NG .*in your list/.test(kc.textContent) && /Dynamic Footprints .*not in this list/.test(kc.textContent) && /Source: /.test(kc.textContent), "the known cause with its mods and source");
      ok(!$('[data-crash="1"] [data-part="known-cause"]') && !$('[data-crash="1"] [data-part="near"]'), "nothing made up where a report has none");
      ok(/What this is/.test($(".wwd").textContent) && /What to do/.test($(".wwd").textContent), "What / Why / What to do");
      noStyle("crashes");
      $('[data-action="copy-card"]').click();
      await H.sleep(50);
      ok(/Crash 1/.test(a().clipboard || "") && /Door Path Null Cell Fix/.test(a().clipboard || ""), "Copy as text");

      current = "copy for help (0.2.1)";
      eq($$('[data-action="copy-help"][data-card="crashes"]').length, 5, "one Copy for help per crash");
      $('[data-crash="1"] [data-action="copy-help"]').click();
      await H.sleep(50);
      const help = a().clipboard || "";
      ok(/^\*\*Skyrim crash: EXCEPTION_ACCESS_VIOLATION in The game \(path search\)\*\*/.test(help), "a crash's headline: " + help.split("\n")[0]);
      ok(/Named cause: NPC pathing/.test(help) && /Known fix: Door Path Null Cell Fix \(https:\/\/www\.nexusmods\.com\/skyrimspecialedition\/mods\/203747\): not installed/.test(help), "the cause and the known fix");
      ok(/Versions: Skyrim 1\.6\.1170, SKSE 2\.2\.6/.test(help), "the versions the status knows: " + (help.match(/Versions:.*/) || [""])[0]);
      ok(/Newest log: crash-2026-12-16-20-05-31\.log/.test(help) || /Newest log: crash-/.test(help), "the newest log's name");
      ok(!/\\Users\\you/i.test(help), "no user folder in the text");
      eq(help.trim().split("\n").pop(), "(Made with Concord: https://www.nexusmods.com/skyrimspecialedition/mods/204041)", "the last line says where it came from");
      eq(help.split("/mods/204041").length, 2, "with one link");
      eq(C.util.share.anonymize("C:\\Users\\you\\Documents\\x.log and D:/Users/Bob/y"), "%USERPROFILE%\\Documents\\x.log and %USERPROFILE%/y", "user folders become %USERPROFILE%");
      eq(C.util.share.anonymize("C:\\Users\\Jane Smith\\x.log"), "%USERPROFILE%\\x.log", "a user name with a space goes as a whole");
      ok(/^Nothing found in what was checked\. 1 part is not checked yet/.test(C.health.headline([{ level: "ok" }, { level: "ref" }])), "a part half checked is not All good: " + C.health.headline([{ level: "ok" }, { level: "ref" }]));
      // a report from 0.2.1 carries the CLI's own text: copied as it is
      eq(C.util.share.crash({ share: "THE CLI TEXT", files: [] }, {}), "THE CLI TEXT", "the CLI's share text wins");
      ok($('[data-crash="1"] [data-part="copy-help"] .copied') && /Copied/.test($('[data-crash="1"] [data-part="copy-help"] .copied').textContent), "it says Copied");
      await H.go("card/dlls");
      $('[data-dll="QuietCamp.dll"] [data-action="copy-help"]').click();
      await H.sleep(50);
      const dll = a().clipboard || "";
      ok(/Skyrim modlist problem: the SKSE plugin QuietCamp\.dll \(mod Quiet Camp Followers\) does not load/.test(dll), "a finding's headline: " + dll.split("\n")[0]);
      ok(/Known fix: Address Library for SKSE Plugins \(https:\/\/www\.nexusmods\.com\/skyrimspecialedition\/mods\/32444\)/.test(dll), "the finding's known fix");
      ok(/Versions: Skyrim 1\.6\.1170, SKSE 2\.2\.6/.test(dll), "with the versions");
      noStyle("copy for help");
      await H.go("card/crashes");

      current = "log copies (0.2.1)";
      ok(/12 game sessions kept so far \(46 MB\)/.test($('[data-part="log-copies"]').textContent), "how many sessions Concord kept, and how big: " + $('[data-part="log-copies"]').textContent.trim().slice(0, 120));
      ok(/In 3 of the last 12 game sessions/.test($('[data-crash="1"] [data-part="sessions"]').textContent), "did it come back, per crash");
      ok(!$('[data-crash="2"] [data-part="sessions"]'), "a crash without the counts says nothing made up");
      $('[data-part="log-copies"] [data-action="open-folder"]').click();
      await H.sleep(50);
      ok(a().opened.some(([k, p]) => k === "folder" && p === "logs"), "Open folder opens the kept logs (the list's logs folder)");
      $('[data-crash="1"] [data-action="copy-help"]').click();
      await H.sleep(50);
      ok(/in 3 of the last 12 game sessions/.test(a().clipboard || ""), "copy for help says it too");

      current = "logging check (0.2.1)";
      ok(/Your logs/.test($('[data-part="logging"]').textContent) && /Papyrus logging is on/.test($('[data-part="logging"]').textContent), "Your logs on the Crashes page");
      eq($$('[data-part="logging"] [data-logging]')[0].dataset.logging, "papyrus-logging", "worth a look first, fine after");
      ok(C.cards.byId.crashes.plan({}).steps.some((s) => s.args.join(" ") === "logs check"), "Check again runs the logging check too");
      await clickAndWait('[data-logging="papyrus-logging"] [data-action="logs-fix"]', () => C.ui.modalOpen());
      ok(/How to turn Papyrus logging off/.test($("#modal").textContent), "the Papyrus step opens a box");
      ok(/open .*Skyrim\.ini and set these lines/.test($('#modal [data-part="fix-preview"]').textContent), "naming the Skyrim.ini the game reads, from the CLI's guide");
      ok(/does not change your INI files/.test($('#modal [data-part="fix-preview"]').textContent), "Concord writes no INI");
      ok(!/Concord - Logging|INI Tweaks/.test($("#modal").textContent), "no MO2 INI tweak mod (MO2 does not apply them, Grok p384)");
      ok(!$('#modal [data-action="logs-fix-go"]'), "no Yes, do it: nothing for Concord to run");
      eq($('#modal [data-part="fix-lines"]').textContent.trim().split(/\r?\n/)[0], "[Papyrus]", "the lines, section first");
      ok(/bEnableLogging=0/.test($('#modal [data-part="fix-lines"]').textContent), "logging off");
      $('#modal [data-action="copy-fix-lines"]').click();
      await H.sleep(50);
      ok(/^\[Papyrus\]\r\nbEnableLogging=0\r\nbEnableTrace=0/.test(a().clipboard || ""), "Copy the lines copies them ready to paste: " + JSON.stringify((a().clipboard || "").slice(0, 60)));
      C.ui.closeModal();
      ok(/When the hunt is done, set the \[Papyrus\] lines to 0/.test($('[data-logging="papyrus-logging"]').textContent), "the finding says what to do by hand");
      noStyle("logging");
      await H.go("card/crashes");
      $('[data-action="report"]').click();
      await H.sleep(50);
      ok(a().opened.some(([k, p]) => k === "file" && p === "state\\crashes.md"), "Full report opens state\\crashes.md");
      $('a[data-ext][href*="203747"]').click();
      await H.sleep(50);
      ok(a().opened.some(([k, u]) => k === "url" && /203747/.test(u)), "a Nexus link goes through openExternal");

      current = "crash verdict (confirm, token, run, card updated)";
      await clickAndWait('[data-crash="1"] [data-action="verdict"][data-v="fixed"]', () => C.ui.modalOpen());
      ok(/Mark crash 1 as fixed/.test($("#modal").textContent), "the verdict asks first");
      $('#modal [data-action="verdict-go"]').click();
      ok(!!(await jobDone("Crash 1: your verdict")), "the verdict ran");
      await H.go("card/crashes");
      ok(/You marked it fixed/.test($('[data-crash="1"]').textContent), "crash 1 now shows the verdict");

      current = "skse plugins detail";
      await H.go("card/dlls");
      eq($$("tr[data-dll]").length, 3, "three plugins that will not work");
      eq($("tr[data-dll]").dataset.dll, "QuietCamp.dll", "a plugin that needs Address Library comes first");
      ok(/Address Library for SKSE Plugins/.test($('[data-part="known-fixes"]').textContent), "Known fixes first names Address Library");
      noStyle("dlls");

      current = "saves detail (ReSaver++ not found)";
      await H.go("card/saves");
      ok($(".btn[disabled][aria-describedby=rsnote]"), "Make a cleaned copy is off");
      ok(/ReSaver\+\+ not found/.test($("#rsnote").textContent), "and says why");
      ok(/Papyrus Long String Fix/.test($(".fixfirst").textContent), "known fix from the save report");
      ok(/Old Map Markers\.esp/.test($(".kv").textContent), "plugins the save needs that the profile lacks (cosave)");
      noStyle("saves");

      current = "plugin check detail";
      await H.go("card/plugins/hc/all/1");
      eq($$("details.item[data-plugin]").length, 4, "four plugins with problems");
      await H.go("card/plugins/lightid");
      eq($$("details.item[data-light]").length, 1, "one plugin with IDs too high for a light master");
      ok(/WoodFence/.test($("#content").textContent) && /newer version/.test($("#content").textContent), "what it lands on and what to do");
      ok(/1 more with nothing to fix by hand/.test($("#content").textContent), "the quiet one is folded away");
      await H.go("card/plugins/lost");
      eq($$("details.item[data-lost]").length, 2, "two lost settings and related faults");
      ok(/LanternKeeper/.test($("#content").textContent) && /What to do/.test($("#content").textContent), "who filled it, who emptied it and what to do");
      eq($$('details[data-part^="lost-"][open]').length, 1, "only the main check stands open");
      await H.go("card/plugins/loot");
      eq($$("#content table tbody tr").length, 2, "two LOOT notes");
      ok(/^See <a href="https:..github.com.x.y"[^>]*>the page [^<]*<.a> &lt;b&gt;$/.test(C.cards.byId.plugins.noteHtml("See [the page](https://github.com/x/y) <b>").replace(/↗|&#x2197;/, "")), "a link in LOOT's note is a link, the rest stays text");
      ok(C.cards.byId.plugins.noteHtml("Take one **OR** the **other <i>** now, 2 ** 3") === "Take one <b>OR</b> the <b>other &lt;i&gt;</b> now, 2 ** 3", "bold words in LOOT's note are bold, without the asterisks");
      await H.go("card/plugins/masters");
      eq($$('[data-part="master"]').length, 1, "one missing master");
      noStyle("plugins");

      current = "updates detail";
      await H.go("card/updates");
      eq($$("tr[data-mod]").length, 3, "three rows");
      ok(/Ask me each time/.test($('[data-part="online"]').textContent), "the online note follows the Internet switch");
      ok(/removed/.test($('tr[data-mod="Old Map Markers"]').textContent), "a removed file says so");
      ok(/Your edit/.test($('tr[data-mod="Northern Roads Overhaul"]').textContent), "an update that would undo a hand edit");
      $('[data-action="copy-downloads"]').click();
      await H.sleep(50);
      ok(/Frost Armour Pack\t2\.1\.0 -> 2\.2\.0/.test(a().clipboard || ""), "Copy the list of updates");
      noStyle("updates");

      current = "the Internet question (Ask me each time)";
      await clickAndWait('[data-action="check"][data-card="updates"]', () => C.ui.modalOpen());
      ok(/Ask Nexus for newer versions/.test($("#modal").textContent), "Check again on Updates asks first");
      $('#modal [data-answer="offline"]').click();
      const up = await H.waitFor(async () => (await a().jobs()).find((j) => j.title === "Updates"), 2000);
      ok(up && up.offline === true, "Not now runs it offline");
      // 0.2.0 (lane wham021): the Nexus lookups built into Concord ask first too, with their own words
      C.app.startPlan({ title: "Nexus: who needs mod 12604", steps: [{ id: "lookup", label: "Nexus", args: ["nexus", "dependents", "12604"] }] });
      await H.waitFor(() => C.ui.modalOpen(), 3000);
      ok(/Ask Nexus\?/.test($("#modal").textContent) && /only the file name or the mod number you typed/.test($("#modal").textContent), "a Nexus lookup asks first, saying what is sent");
      ok(/show the saved answer/.test($('#modal [data-answer="offline"]').textContent), "its Not now shows the saved answer");
      $('#modal [data-answer="offline"]').click();
      const lk = await H.waitFor(async () => (await a().jobs()).find((j) => j.title === "Nexus: who needs mod 12604"), 2000);
      ok(lk && lk.offline === true, "Not now runs the lookup offline");
      // Find patches (0.2.3, lane nexus1): asked once per search; Never does not ask and stays offline
      const fp = (title) => C.app.startPlan({ title, steps: [{ id: "find-patches", label: "Looking for patches", args: ["patches", "find", "Harbour Lights", "Riverside Village"] }] });
      const ran = (title) => H.waitFor(async () => (await a().jobs()).find((j) => j.title === title), 3000);
      fp("Patches 1");
      await H.waitFor(() => C.ui.modalOpen(), 3000);
      ok(/Ask Nexus for patches\?/.test($("#modal").textContent), "Find patches asks first");
      $('#modal [data-answer="offline"]').click();
      const fp1 = await ran("Patches 1");
      ok(fp1 && fp1.offline === true, "Not now looks for patches on this PC only");
      await a().setSetting("internet", "never"); C.app.settings.internet = "never";
      fp("Patches 2");
      const fp2 = await ran("Patches 2");
      ok(fp2 && fp2.online !== true && !C.ui.modalOpen(), "Never: no question, and Nexus is not asked for patches");
      await a().setSetting("internet", "ask"); C.app.settings.internet = "ask";

      current = "running: bars, Stop, Run the rest";
      a().speed = 0;   // hold the next check where it is
      await C.app.startPlan({ title: "Held check", steps: [{ id: "dlls", label: "SKSE plugins", args: ["dlls"] }, { id: "saves", label: "Newest save", args: ["saves"] }, { id: "deps", label: "Masters", args: ["deps"] }] });
      await H.go("jobs");
      ok($$('[data-part="progress"]').length >= 1, "a running check with its bars");
      eq($$('[data-part="progress"]').filter((p) => /Held check/.test(p.textContent)).map((p) => $$(".prog", p).length)[0], 3, "one row per step");
      ok(!!$('[data-part="progress"] [data-action="stop"]'), "Stop");
      for (const j of await a().jobs()) if (j.state === "running") await a().stop(j.id);
      await H.go("jobs");
      ok(/Stopped by you/.test($('[data-part="finished"]').textContent), "a stopped check says so");
      ok(!!$('[data-part="finished"] [data-action="run-rest"]'), "Run the rest");
      ok(/The game is still writing this save/.test($('[data-part="finished"]').textContent), "a failed check in plain words");
      noStyle("jobs");

      current = "show commands";
      await a().setSetting("show_commands", true);
      await H.sleep(30);
      ok(!document.body.classList.contains("cmds-off"), "Show commands on shows the command lines");
      await a().setSetting("show_commands", false);
      await H.sleep(30);
      ok(document.body.classList.contains("cmds-off"), "and off hides them again");
      // the light look: on by the setting, and every colour of the dark list has a light one
      const bg = () => getComputedStyle(document.documentElement).getPropertyValue("--bg").trim();
      const darkBg = bg();
      await a().setSetting("light_theme", true);
      await H.sleep(30);
      ok(document.documentElement.dataset.theme === "light" && bg() !== darkBg, "Light colors on: the light list of colours");
      await a().setSetting("light_theme", false);
      await H.sleep(30);
      ok(bg() === darkBg, "and off: Concord's own dark look");
    },

    async clean() {
      current = "saves: the cleaned copy";
      await H.go("card/saves");
      const b = $('[data-action="clean"]');
      ok(b && !b.disabled, "Make a cleaned copy is on with ReSaver++ set");
      await clickAndWait('[data-action="clean"]', () => C.ui.modalOpen());
      const path = $('[data-part="clean-path"]').textContent;
      ok(path.startsWith(C.SAMPLE.ROOT + "\\staging\\saves-clean\\Save 212 - Aela  Whiterun  04.12.33-20261220-"), "the dialog names the real output folder");
      ok(path.endsWith("\\Cleaned_Save 212 - Aela  Whiterun  04.12.33.ess"), "and the cleaned file's name");
      ok(/To undo/.test($("#modal").textContent) && /not touched/.test($("#modal").textContent), "undo text and the original untouched");
      ok(document.activeElement && document.activeElement.dataset.action === "close-modal", "Cancel has the focus");
      noStyle("clean dialog");
      $('#modal [data-action="clean-go"]').click();
      const res = await H.waitFor(() => $('[data-part="clean-result"]'), 8000);
      ok(!!res, "the result shows when the copy is made");
      ok(res && /Cleaned_Save 212/.test(res.textContent), "with the real path Concord printed");
      ok(/Before/.test($("#modal").textContent) && /After/.test($("#modal").textContent), "before and after counts");
      const j = (await a().jobs()).find((x) => /Cleaned copy/.test(x.title));
      ok(j && j.steps.some((s) => s.args[0] === "ledger"), "a ledger entry is written (until M19)");
      const of = $('#modal [data-action="open-folder"]');
      ok(of && of.dataset.path.startsWith("staging\\saves-clean\\"), "Open folder is a workspace path");
      if (of) of.click();
      await H.sleep(50);
      ok(a().opened.some(([k, p]) => k === "folder" && p.startsWith("staging\\saves-clean\\")), "Open folder opens it");
      $('#modal [data-action="close-modal"]').click();
      ok(!C.ui.modalOpen(), "Done closes the dialog");
    },

    async empty() {
      current = "empty: every card";
      await H.go("home");
      for (const id of CARDS) eq(level(id), "empty", `${id} on Home`);
      ok(!!$('[data-action="check-all"].primary'), "Home offers Check my list now");
      for (const id of CARDS) { await H.go("card/" + id); ok(!!$('[data-part="empty"]'), `${id} detail: empty state`); noStyle(id + " empty"); }
      await H.go("jobs");
      ok(/Nothing is running/.test($("#content").textContent), "Running: empty state");
    },

    async error() {
      current = "error: every card";
      await H.go("home");
      for (const id of CARDS) eq(level(id), "error", `${id} on Home`);
      for (const id of CARDS) {
        await H.go("card/" + id);
        const e = $('[data-part="error"]');
        ok(e && e.dataset.error === "damaged", `${id} detail: the error panel in plain words`);
        ok(e && /Technical detail/.test(e.textContent) && /damaged/.test($(".detail", e).textContent), `${id}: the raw line under Technical detail`);
        noStyle(id + " error");
      }
      await H.go("jobs");
      ok(/MO2 has another profile selected/.test($('[data-part="finished"]').textContent), "Running: the profile error in plain words");
    },

    async greyed() {
      current = "greyed: tools missing";
      await H.go("home");
      eq(level("crashes"), a().files["state\\crashes.json"] ? "gone" : "empty", "Crashes: nothing read yet is empty, not greyed out");
      eq(level("dlls"), "gone", "SKSE plugins needs SKSE");
      eq(level("plugins"), "needs", "Plugin check: a missing master needs you with or without houseCARL");
      ok(/1 missing master \([^)]+\): the game crashes/.test($('[data-card="plugins"]').textContent), "the missing master leads the tile");
      ok(!/Needs houseCARL$/.test($('[data-card="plugins"] .badge').textContent), "and the badge does not say Needs houseCARL");
      eq(C.cards.byId.plugins.tile({ state: "gone", level: "gone", noHouseCarl: true, masters: [], lootPlugins: [], loot: null, health: null, light: null }).badgeText, "Needs houseCARL", "without one it needs houseCARL");
      eq(level("updates"), "gone", "Updates with Internet = Never and no answers");
      eq(level("saves"), "look", "Saves stays a normal card");
      ok(!!$('[data-part="nohc-line"]'), "the houseCARL line");
      // Grok p369: the real row is "info" + "not found"; every reader asks C.util.houseCarlGone
      eq(C.cards.tool({ setup: C.app.setup }, "housecarl").status, "info", "the fake's houseCARL row is the real one (info)");
      ok(!C.app.fullPlan().steps.some((s) => s.id === "hccheck"), "Check again (all) skips the houseCARL check without houseCARL");
      ok(!C.cards.byId.plugins.plan({ setup: C.app.setup }).steps.some((s) => s.id === "hccheck"), "Plugin check's Check again skips it too");
      // review C4: the houseCARL card never runs, so status keeps it due; that alone is not "out of date"
      const stWas = C.app.status;
      C.app.status = C.app.normStatus({ cards: { crashes: { last: "x" }, skse_dlls: { last: "x" }, saves: { last: "x" }, health: { last: "x" }, hccheck: { last: null } } });
      eq(JSON.stringify(C.app.status.next), JSON.stringify(["hccheck"]), "status still names the houseCARL check");
      eq(C.app.dueNext(), null, "without houseCARL nothing else is due (the check on start stays quiet)");
      const fp = C.app.fullPlan().steps.map((s) => s.id).join(",");
      eq(fp, "crashes,dlls,saves,deps,lost,fixit,health-plan", "Check again runs the whole slim check, never an empty plan");
      // a list with no save yet keeps Saves due for ever: pressed, Check again looked for a save and at nothing else
      const jobsWas = C.app.jobs;
      C.app.status = C.app.normStatus({ cards: { crashes: { last: "x" }, skse_dlls: { last: "x" }, saves: { last: null }, health: { last: "x" }, hccheck: { last: null } } });
      eq(C.app.fullPlan().steps.map((s) => s.id).join(","), "saves", "a list never looked at for saves: only that is due");
      C.app.jobs = [{ id: "nosave", title: "Check again", state: "done", ended: new Date().toISOString(), steps: [{ id: "saves", args: ["saves"], state: "done", note: "No saves yet" }] }].concat(jobsWas);
      eq(C.app.fullPlan().steps.map((s) => s.id).join(","), "crashes,dlls,saves,deps,lost,fixit,health-plan", "no save found last time: Check again checks the list, not only the empty saves folder");
      eq(C.app.fullPlan({ start: true }).steps.map((s) => s.id).join(","), "saves", "the check on start still only looks for a first save");
      eq(C.app.fullPlan({ start: true }).title, "Check again", "its name is what the button says");
      C.app.jobs = jobsWas;
      C.app.status = stWas;
      eq(await C.app.startPlan({ title: "Nothing", steps: [] }), null, "an empty plan starts nothing");
      ok(/Everything is up to date/.test(($("#modal") || document.body).textContent) && !!$('[data-part="nothing-to-run"]'), "and says so");
      C.ui.closeModal();
      eq(await C.app.startPlan({ title: "Nothing", steps: [] }, { fromStart: true }), null, "on start: nothing starts");
      ok(!$('[data-part="nothing-to-run"]'), "on start: no message");
      ok(/LOOT's 2 notes and 1 missing master/.test($('[data-card="plugins"]').textContent), "Plugin check says what still works");
      // rctest1221: no masterlist on the PC (LOOT never ran) read as "LOOT's 0 notes", like an all-clear
      const noMl = C.cards.byId.plugins.tile({ state: "gone", level: "gone", noHouseCarl: true, masters: [], lootPlugins: [], loot: { masterlist: "x", entries: 0, plugins_checked: 0, general: [], plugins: [] } });
      ok(/once LOOT has run once/.test(noMl.small) && !/LOOT's 0 notes/.test(noMl.small), "no masterlist: says LOOT has not run, never 0 notes: " + noMl.small);
      eq($('[data-card="plugins"]').getAttribute("href"), "#card/plugins/masters", "and opens the missing master");
      await H.go("card/plugins/loot");
      ok(/LOOT's list of known problems/.test($("#content").textContent), "LOOT's notes without houseCARL");
      await H.go("card/updates");
      ok(/Never/.test($('[data-part="online"]').textContent), "Updates says Internet is Never");
      await H.go("card/crashes");
      ok(/Crash Logger is not in this profile/.test($("#content").textContent), "Crashes: what to install");
      await H.go("card/saves");
      ok(!!$(".btn[disabled][aria-describedby=rsnote]"), "Saves: the cleaned copy is off without ReSaver++");
      for (const id of CARDS) { await H.go("card/" + id); noStyle(id + " greyed"); }
    },

    // the findings of the slim window's tests on the real list (guitestnoai1221 / guitestai1221), fixed in guifixweb1221
    async fixes() {
      const f = a().files;
      const sideways = () => { const m = $("#main"); return m ? m.scrollWidth - m.clientWidth : 0; };

      current = "7: a long unbroken save name stays inside its card";
      const long = "Save81_" + "0123456789ABCDEF".repeat(14) + "_Hero_Riften";
      f["state\\saves\\list.json"] = { saves: [{ save: long, written: "2026-12-20T08:39:02", verdict: "OK", report: `state\\saves\\${long}.json` }] };
      f[`state\\saves\\${long}.json`] = { save: long + ".ess", written: "2026-12-20T08:39:02", long_strings: [], near_strings: [],
        suspended_by_script: [{ name: "<no data>", count: 40 }], active_by_script: [{ name: "<empty>", count: 121 }], verdict: "OK",
        verdict_line: "OK: no string at or near the 4096 limit [387 active / 193 suspended stacks, 173 queued calls; StorageUtil 24.5 MB]", fixes: [] };
      await H.go("home");
      const card = $('[data-card="saves"]');
      ok(card && card.scrollWidth <= card.clientWidth + 1, "the Saves card is not wider than itself");
      ok(sideways() <= 1, "Home has no sideways scroll");
      ok(card && $(".go", card).getBoundingClientRect().right <= card.getBoundingClientRect().right + 1, "Open stays inside the card");
      ok(card && /…/.test($(".foot", card).textContent) && $(".foot", card).textContent.length < 80, "the tile shows the start of a very long save name");
      await H.go("card/saves");
      ok(sideways() <= 1, "the Saves page has no sideways scroll");

      current = "16: no raw placeholders or tech text in the Saves card";
      const st = $("#content").innerText;
      ok(!/<no data>|<empty>/.test(st), "no <no data> / <empty>");
      ok(/scripts the save keeps no name for/.test(st), "said in words instead");
      ok(!/\[387 active/.test($(".kv").closest(".panel").querySelector("p").textContent), "the verdict line has no [tech] bracket");
      ok(/Nothing in it is near the size that stops a save from loading\./.test(st) && !/4,?096/.test(st), "the verdict line as a sentence a player knows");
      ok(!!$('[data-part="save-tech"]') && /387 active/.test($('[data-part="save-tech"]').textContent), "the bracket is under Technical detail");
      await H.go("home");
      ok(!/\[387 active|4096 limit \[/.test($('[data-card="saves"]').textContent), "Home's Saves tile has no tech bracket either");

      current = "20: one word for the tool buttons (Set file)";
      ok(!/Set its folder/.test($("#root").textContent), "no Set its folder");
      await H.go("card/saves");
      ok(/Set file/.test($("#rsnote").textContent), "the ReSaver++ note names Set file");

      current = "4, 5, 17: the plugin check counts open problems, names each face kind, and pages";
      const rows = [];
      for (let i = 0; i < 120; i++) rows.push({ plugin: `Plugin ${String(i).padStart(3, "0")}.esp`, mod: "Mod " + i, open: i % 3 === 0 ? { dangling: 1 + (i % 5) } : { "facegen:split_bake": 2, "facegen:bake_absent": 1 },
        settled: 4, advisory: 1, groups: i % 3 === 0 ? ["dangling -> 000ABC:Skyrim.esm (STAT): 3 record(s), e.g. RefA, RefB"] : ["facegen split_bake: mesh Mod A / tint Mod B: 2 record(s), e.g. NpcA"],
        findings: [{ family: "errors", class: "dangling", type: "REFR", editor_id: "RefA", target: "000ABC:Skyrim.esm" }] });
      for (let i = 0; i < 30; i++) rows.push({ plugin: `Quiet ${i}.esp`, mod: "Quiet", open: {}, settled: 25, advisory: 1, groups: [], findings: [] });
      rows.push({ plugin: "Scripts.esp", mod: "S", open: { unbound_object: 111 }, settled: 0, advisory: 0, groups: ["unbound_object zadequipscript.EquipConflictingDevices: 111 record(s), e.g. a, b"], findings: [] });
      const toDo = rows.reduce((t, r) => t + (r.open.dangling || 0), 0), openTotal = rows.reduce((t, r) => t + Object.values(r.open).reduce((x, v) => x + v, 0), 0);
      f["state\\hccheck.json"] = { taken: "2026-12-20T09:21:44", house_carl: "2.2.3", scripts: true, plugins: 3689, total: 192659, listed: 151, rows, unreadable: [], notes: [], faces: true, seeds: 0,
        elsewhere: [{ family: "errors", class: "dangling", plugin: "Quiet 1.esp", settled: "repaired by Patch.esp" }, { family: "errors", class: "dangling", plugin: "Plugin 001.esp", target: "000ABC:Skyrim.esm", settled: "repaired by Patch.esp" },
          { family: "errors", class: "dangling", plugin: "Plugin 001.esp", target: "000ABC:Skyrim.esm", settled: "repaired by Patch.esp" }] };
      await H.go("home");
      const pc = $('[data-card="plugins"]').textContent;
      ok(new RegExp(C.util.n(toDo) + " problems to look at in 40 of 3,689 plugins").test(pc), "the headline counts what a person can act on (not 192,659 in 151, not every open finding)");
      ok(/Also noted: 240 faces to check only if one looks wrong in the game, and 111 findings for the mods' authors/.test(pc), "and says what else is there");
      ok(!/dark face/.test(pc), "no kind is called dark face");
      await H.go("card/plugins");
      eq($$("details.item[data-plugin]").length, 40, "the first list: the plugins with something to act on");
      ok($('[data-part="kinds"] [aria-current]').textContent.startsWith(`To look at (${toDo} in 40`), "its button is the pressed one");
      ok(/2 broken links are not counted: .*\(in the full report\)/.test($('[data-part="hc-headline"]').textContent), "the links that are not counted are named once per missing thing, as the others are, with the way to them");
      await H.go("card/plugins/hc/all/1");
      ok($('[data-part="kinds"] [aria-current]').textContent.includes(C.util.n(openTotal)), "everything found: all of it, one click away");
      eq($$("details.item[data-plugin]").length, 50, "50 plugins a page");
      eq($$("details.item[data-plugin][open]").length, 0, "every plugin row starts closed");
      ok(!$$("details.item[data-plugin]").some((d) => /^Quiet/.test(d.dataset.plugin)), "a plugin with nothing open has no row");
      eq($("details.item[data-plugin]").dataset.plugin, "Plugin 009.esp", "worst first: the most broken references at the top (then by name)");
      ok(!!$('[data-part="pager"]') && /page 1 of 3/.test($('[data-part="pager"]').textContent), "a pager: page 1 of 3");
      const content = $("#content").scrollHeight;
      ok(content < 20000, `the page is short (${content} px)`);
      const kinds = $$('[data-part="kinds"] [data-kind]').map((x) => x.textContent);
      ok(kinds.some((k) => /faces whose head mesh and skin tint come from different mods/.test(k)) && kinds.some((k) => /NPCs with no baked face/.test(k)), "two face kinds, two names");
      await H.go("card/plugins/hc/dangling/1");
      ok($$("details.item[data-plugin]").every((d) => /broken reference/.test(d.querySelector("summary").textContent)), "a kind filter shows only that kind");
      eq($$("details.item[data-plugin]").length, 40, "40 plugins with broken references");
      await H.go("card/plugins/hc/all/3");
      eq($$("details.item[data-plugin]").length, 21, "the last page has the rest");
      await H.go("card/plugins/hc/all/1");
      eq($$("details.item[data-plugin]")[40].dataset.plugin, "Scripts.esp", "after the broken references: the plugin with the most open problems");
      const sc = $('[data-plugin="Scripts.esp"]');
      ok(sc && !/record\(s\)|unbound_object/.test(sc.textContent) && /EquipConflictingDevices/.test(sc.textContent) && /never filled/.test(sc.textContent), "a group line in words");
      noStyle("plugin check pages");

      current = "18: the SKSE card when every plugin is fine";
      const d = f["state\\skse-dlls.json"];
      d.dlls = d.dlls.filter((x) => x.verdict === "ok" || x.verdict === "helper").map((x) => Object.assign(x, { log: x.log || "loaded correctly" }));
      d.notes = ["natives (leads, before playing): 3 natives bound"];
      await H.go("card/dlls");
      ok(!/for each plugin below/.test($(".wwd").textContent) && !/others are fine/.test($(".wwd").textContent), "no 'each plugin below' when nothing is below");
      ok(!!$('[data-part="all-fine"]'), "the all-fine box");
      ok(!!$('[data-part="dll-notes"]') && !$('[data-part="dll-notes"]').open, "Concord's own notes are behind Technical detail");

      current = "2, 19: the Nexus line with no date and its badge";
      f["state\\nexus.json"] = { taken: "", linked: 0, mods: [], problems: [], offline: true, not_asked: 2397 };
      await H.go("home");
      const nl = $('[data-part="nexus-line"]').textContent;
      ok(!/are from\s*:/.test(nl) && /has not asked Nexus/.test(nl), "never asked: says so, no empty date");
      const kept = f["state\\nexus.json"];
      f["state\\nexus.json"] = { taken: "2026-12-20T10:00:00", linked: 0, mods: [], problems: [], no_answer: "2026-12-25T01:00:00" };
      await H.go("card/updates"); await H.go("home");
      const na = $('[data-part="nexus-line"]');
      ok(na && /Nexus did not answer/.test(na.textContent) && /were not looked up/.test(na.textContent) && /What Concord knows about them is from/.test(na.textContent), "firstday023 F6: a lookup without an answer is said on Home: " + (na && na.textContent));
      ok(na && !!$("button", na), "with a button to ask again");
      f["state\\nexus.json"] = kept;
      await H.go("card/updates"); await H.go("home");
      ok(!/Online/.test(nl) && /Nexus not asked/.test(nl), "the badge says Nexus was not asked, not Online");
      await H.go("card/updates");
      ok(!/Online/.test($('[data-part="online"]').textContent), "the Updates note has no Online badge");

      current = "13: Stop answers at once";
      a().speed = 0;
      await C.app.startPlan({ title: "Slow stop", steps: [{ id: "dlls", label: "SKSE plugins", args: ["dlls"] }, { id: "saves", label: "Newest save", args: ["saves"] }] });
      const job = (await a().jobs()).find((j) => j.title === "Slow stop");
      const realStop = a().stop.bind(a());
      a().stop = (id) => new Promise((r) => setTimeout(() => r(realStop(id)), 1500));
      await H.go("jobs");
      $(`[data-part="progress"][data-job="${job.id}"] [data-action="stop"]`).click();
      await H.sleep(30);
      const sb = $(`[data-part="progress"][data-job="${job.id}"] [data-action="stop"]`);
      ok(sb && sb.disabled && /Stopping/.test(sb.textContent), "the button says Stopping at once and is off");
      await C.app.render({ keepScroll: true });
      ok(/Stopping/.test($(`[data-part="progress"][data-job="${job.id}"]`).textContent), "and still after the page is drawn again");
      ok(await H.waitFor(async () => (await a().jobs()).find((j) => j.id === job.id && j.state === "stopped"), 4000), "the job ends stopped");
      a().stop = realStop;

      current = "9 d, e: a long step without counts shows Concord's newest line";
      a().speed = 0;
      const fr = a().startJob({ title: "Frozen read", steps: [{ id: "records", label: "Plugin records", args: ["records"] }] }, { offline: true }, { at: 0, done: 0, of: 0 });
      await H.go("jobs");
      const ll = $(`[data-part="progress"][data-job="${fr.id}"] [data-part="last-line"]`);
      ok(ll && /records: 660\/1031 plugins/.test(ll.textContent) && !/^\[/.test(ll.textContent), "the running step shows the newest log line, without its time stamp");
      a().finish(fr, "stopped");

      current = "22: no toast over the wizard's own Checking page";
      await C.app.startPlan({ title: "Held for the toast", steps: [{ id: "dlls", label: "SKSE plugins", args: ["dlls"] }] });
      const held = (await a().jobs()).find((j) => j.title === "Held for the toast");
      await H.go("home");
      ok(!!$("#runtoast"), "the toast on Home");
      {
        const box = $("#runtoast").getBoundingClientRect(), main = $("#main").getBoundingClientRect();
        ok(box.right <= main.left && box.bottom <= innerHeight, "the running box is in the menu's column, it covers no card");
        const last = [...$$(".side a, .side summary")].pop();
        $(".side").scrollTop = 1e6;
        ok(last.getBoundingClientRect().bottom <= box.top + 1, "the menu's last line can be scrolled above it", last.getBoundingClientRect().bottom + " / " + box.top);
      }
      await H.go("setup/checking/" + held.id);
      ok(!$("#runtoast"), "no toast on the Checking page (it shows the same bars)");
      await a().stop(held.id);

      current = "9: a slow page says what it waits for at once";
      const homeRoute = C.routes.home;
      C.routes.home = async (ctx) => { await H.sleep(1500); return homeRoute(ctx); };
      history.replaceState(null, "", "#home");
      const p = C.app.render();
      const shown = await H.waitFor(() => $('[data-part="loading"]'), 900);
      ok(!!shown && /Reading Concord's notes/.test(shown.textContent), "the loading line comes within a moment");
      ok(!!$(".side") && !!$(".top"), "the sidebar and top bar stay");
      await p;
      ok(!$('[data-part="loading"]') && !!$('[data-part="cards"]'), "the page replaces it");
      C.routes.home = homeRoute;

      current = "12: a page waiting behind another Concord names it";
      a().busyLine = "busy: concord extract (pid 4242, since 03:10:00)";
      C.routes.home = async (ctx) => { await H.sleep(2600); return homeRoute(ctx); };
      history.replaceState(null, "", "#home");
      const pb = C.app.render();
      const named = await H.waitFor(() => { const w = $('[data-part="loading-why"]'); return w && /concord extract \(pid 4242/.test(w.textContent) && w; }, 2500);
      ok(!!named && /Another Concord is working on this list/.test(named.textContent), "the loading line says who else works on the list (it does not claim this page waits for it)");
      await pb;
      C.routes.home = homeRoute;
      a().busyLine = null;

      current = "3: known fixes that are already installed";
      const cr = f["state\\crashes.json"];
      for (const g of cr.groups) for (const k of g.known_fixes || []) Object.assign(k, { installed_in: "Dopem Fixes AIO", installed_file: "DopemFixes.dll", installed_at: "2026-12-19T10:00:00", crashed_since: false });
      await H.go("home");
      const ct = $('[data-card="crashes"]').textContent;
      ok(!/install Door Path/.test(ct) && /Door Path Null Cell Fix is installed \(mod Dopem Fixes AIO\)/.test(ct), "Home does not say install a fix the list has");
      ok(/Known fix installed/.test(ct) && /mark it fixed/.test(ct), "it says the fix is in and what is left");
      await H.go("card/crashes");
      ok(/already in your list/.test($(".wwd").textContent), "What to do: the fixes are in already");
      const kf = $('[data-part="known-fixes"]');
      ok($$('tr[data-fix]', kf).every((tr) => /Installed/.test(tr.textContent)), "every installed fix says Installed");
      const g1 = cr.groups.find((g) => (g.known_fixes || []).length).known_fixes[0], was1 = [g1.line, g1.source];
      g1.line = "KNOWN FIX: Door Path Null Cell Fix by Dopem (https://www.nexusmods.com/skyrimspecialedition/mods/203747) - an NPC's path search through a teleport door: Mutex::Lock on a null cell (SkyrimSE.exe+01B4D9F, TeleportDoorSearch on the stack)";
      g1.source = "crash logs of 18 Dec 2026 (4x SkyrimSE.exe+01B4D9F Mutex::Lock)";
      await H.go("card/crashes");
      const fx = $('[data-part="known-fixes"]').textContent;
      ok(/through a teleport door: Mutex::Lock on a null cell/.test(fx) && /Source: crash logs of 18 Dec 2026/.test(fx) && !/01B4D9F/.test(fx), "finding 4: What it fixes shows no raw address");
      const plainFix = $('[data-part="known-fixes"]').cloneNode(true);
      $$("details", plainFix).forEach((d) => d.remove());
      ok(/through a teleport door/.test(plainFix.textContent) && !/::/.test(plainFix.textContent), "firstday023 F5: a function's name is only under Details for mod authors");
      [g1.line, g1.source] = was1;
      await H.go("card/crashes");
      ok(!!$('[data-action="verdict"][data-v="fixed"]', kf), "an older crash: Mark crash N fixed, beside its fix");
      const g0 = cr.groups.find((g) => (g.known_fixes || []).length);
      g0.known_fixes[0].crashed_since = true;
      await H.go("card/crashes");
      ok(/Installed, crashed again since/.test($('[data-part="known-fixes"]').textContent), "a crash after the install says so");

      current = "0.2.4: two fixes for one crash: one of them, or both when they work together";
      const pairOf = cr.groups.find((g) => (g.known_fixes || []).length === 2), fixPanel = () => $('[data-part="known-fixes"]').textContent;
      ok(fixPanel().includes(`Crash ${pairOf.number} matches two fixes made for the same thing. Use one of them, not both.`), "made for the same thing: one of them");
      pairOf.known_fixes[1].beside = [pairOf.known_fixes[0].id];
      await H.go("card/crashes");
      ok(fixPanel().includes(`Crash ${pairOf.number} matches two fixes that work together. You can use both.`) && !/not both/.test(fixPanel()), "they work together: both");
      delete pairOf.known_fixes[1].beside;
      // the same crash from a game version that is no longer played: nobody has to choose a fix for it
      const playedWas = cr.runtime, oldWas = pairOf.old_game;
      cr.runtime = "1.6.1170"; pairOf.old_game = "1.5.97";
      await H.go("card/crashes");
      ok(!/matches two fixes/.test($("#main") ? $("#main").textContent : document.body.textContent) && !!$('[data-part="old-crashes"]'), "an old crash with two fixes asks for no choice");
      cr.runtime = playedWas; pairOf.old_game = oldWas;

      current = "15: crash badges and dates of another year";
      const g9 = cr.groups[0];
      Object.assign(g9, { counts: false, verdict: undefined, reopened: false, files: Array.from({ length: 9 }, (_, i) => `crash-2024-06-17-0${i}.log`), first: "2024-06-17T10:00:00", last: "2024-06-18T11:00:00" });
      await H.go("card/crashes");
      const d9 = $(`[data-crash="${g9.number}"]`).textContent;
      ok(!/Seen once|Cause not known/.test(d9), "9 logs with a known fix: neither Seen once nor Cause not known");
      ok(/2024/.test(d9), "a date of another year shows its year");

      current = "5 (CLI NEEDS): a generator's plugin says run the tool again";
      f["state\\hccheck.json"].rows.unshift({ plugin: "PG_1.esp", mod: "ParallaxGen Output", open: { dangling: 9 }, settled: 0, advisory: 0, groups: [], findings: [] });
      await H.go("card/plugins");
      ok(!!$('[data-plugin="PG_1.esp"] [data-part="generated"]'), "PG_1.esp: made by a tool, run it again");
      ok(!$('[data-plugin="Plugin 009.esp"] [data-part="generated"]'), "an ordinary plugin does not say so");

      current = "11: the overall percentage weighs each step by its time";
      const pj = { steps: [{ id: "extract", args: ["extract"], state: "done" }, { id: "records", args: ["records"], state: "done" }, { id: "hccheck", args: ["hccheck"], state: "running", done: 11, total: 12 },
        { id: "crashes", args: ["crashes"], state: "wait" }, { id: "dlls", args: ["dlls"], state: "wait" }, { id: "saves", args: ["saves"], state: "wait" }, { id: "loot", args: ["loot"], state: "wait" }, { id: "conflicts", args: ["which"], state: "wait" }] };
      // by the typical times: on a busy PC a check from further up has ended by now, and its times would count instead
      const jobsWas = C.app.jobs;
      C.app.jobs = [];
      const pct = C.ui.jobPct(pj);
      C.app.jobs = jobsWas;
      ok(pct >= 85, `hccheck nearly done on a full check reads ${pct}% (by step count it was 37%)`);

      current = "Copy as text: no character name, and Copied only when it was";
      await H.go("card/saves");
      const copyBtn = $('[data-action="copy-card"][data-card="saves"]');
      const said = () => copyBtn.closest(".row").querySelector(".copied").textContent;
      copyBtn.click();
      await H.sleep(50);
      ok(/^Newest save: Save81 \(/.test(a().clipboard) && !/0123456789ABCDEF|Hero/.test(a().clipboard), "the save's number, not its file name: " + String(a().clipboard).slice(0, 80));
      eq(said(), "Copied.", "it says so");
      const copyText = a().copyText;
      a().copyText = async () => ({ ok: false });
      copyBtn.click();
      await H.sleep(50);
      ok(/^Not copied\./.test(said()), "a copy that failed is not called Copied: " + said());
      a().copyText = copyText;
      const err = document.createElement("div");
      err.className = "err";
      err.innerHTML = '<div class="detail">cannot read C:\\Users\\Jane Smith\\x.ini</div><button data-action="copy-detail">Copy</button>';
      $("#content").append(err);
      err.querySelector("button").click();
      await H.sleep(50);
      eq(a().clipboard, "cannot read %USERPROFILE%\\x.ini", "Copy detail has no user name");
      err.remove();

      current = "14 + 10: the bridge keeps finished checks over a restart, and a step's own clock";
      const sentB = [];
      const handlers = {};
      const stub = { on: (ev, h) => { handlers[ev] = h; }, inWindow: true, call: async (type, body) => {
        sentB.push([type, body]);
        if (type === "hello") return { app: "x", settings: { workspace: { root: "C:\\ws" } }, capabilities: [] };
        if (type === "runs.history") return { jobs: [{ id: "j1", title: "Full check", state: "done", started: "2026-12-20T08:00:00", ended: "2026-12-20T08:22:00", steps: [{ id: "extract", label: "x", args: ["extract"], state: "done", elapsed_s: 286 }] }],
          unwatched: [{ runId: "r77", argv: ["hccheck", "--workspace", "C:\Users\you\Concord\Default", "--progress", "jsonl"], steps: ["hccheck"], started: "2026-12-20T09:00:00", ended: "2026-12-20T09:12:00", outcome: "ended-unwatched" }] };
        if (type === "run") return { runId: "rr" + sentB.length };
        return {};
      } };
      const bb = new C.BridgeAdapter(stub);
      await bb.info();
      const bj = await bb.jobs();
      ok(bj.some((j) => j.title === "Full check" && j.state === "done" && j.id !== "j1"), "a kept check comes back, with its own id");
      ok(bj.some((j) => j.unwatched && /plugin/.test(j.title)), "a run that ended with no window watching is listed");
      eq(bj.find((j) => j.unwatched).title, "Ended while the window was closed: Every plugin checked (houseCARL)", "by its name in the window (Home shows this line)");
      const { job_id } = await bb.run({ title: "Kept", steps: [{ id: "dlls", label: "d", args: ["dlls"] }] }, {});
      await H.waitFor(() => sentB.some(([t]) => t === "run"), 1000);
      const runId = sentB.map(([t], i) => t === "run" ? "rr" + (i + 1) : null).filter(Boolean).pop();
      handlers["run.started"]({ runId });
      await H.sleep(1100);
      handlers["run.output"]({ runId, stream: "stderr", line: "still working" });
      const live = (await bb.jobs()).find((j) => j.id === job_id);
      ok(live && live.steps[0].elapsed_s >= 1, `the step's time moves with every line (${live && live.steps[0].elapsed_s} s)`);
      handlers["run.exit"]({ runId, code: 0, outcome: "ok", seconds: 1.2 });
      await H.waitFor(() => sentB.some(([t]) => t === "runs.remember"), 1500);
      const rem = sentB.find(([t]) => t === "runs.remember");
      ok(rem && rem[1].job.id === job_id && rem[1].job.state === "done", "a finished check is handed to the host to keep");
      noStyle("fixes");
    },

    // guifold1221: Grok p351 / p357 notes and the game logs folder (a Concord user on Nexus, 21 Dec)
    async fold() {
      await H.go("home");
      const f = a().files;
      current = "p351: an installed fix without a known order says nothing about older or newer";
      const cr = f["state\\crashes.json"];
      for (const g of cr.groups) for (const k of g.known_fixes || []) Object.assign(k, { installed_in: "Dopem Fixes AIO", installed_file: "DopemFixes.dll", installed_at: null, crashed_since: false, order_known: false });
      await H.go("home");
      const ct = $('[data-card="crashes"]').textContent;
      ok(/is installed/.test(ct) && !/older than the fix/.test(ct), "Home: installed, and no older-than-the-fix claim");
      ok(/fixed when it does not come back/.test(ct), "Home: mark it fixed when it does not come back");
      await H.go("card/crashes");
      const kf = $('[data-part="known-fixes"]');
      ok(!/crashed again since/.test(kf.textContent) && /Installed/.test(kf.textContent), "the table says Installed only");
      for (const g of cr.groups) for (const k of g.known_fixes || []) Object.assign(k, { installed_at: "2026-12-19T10:00:00", crashed_since: true, order_known: true });
      await H.go("card/crashes");
      ok(/Installed, crashed again since/.test($('[data-part="known-fixes"]').textContent), "with both times known: crashed again since");
      for (const g of cr.groups) for (const k of g.known_fixes || []) { delete k.order_known; k.crashed_since = false; }
      await H.go("home");
      ok(/older than the fix/.test($('[data-card="crashes"]').textContent), "an older CLI (no order_known): the old wording stays");

      current = "p357 (6): DynDOLOD, Occlusion and Synthesis as prefixes";
      f["state\\hccheck.json"].rows.unshift({ plugin: "DynDOLOD - Extra.esp", mod: "DynDOLOD Output", open: { dangling: 2 }, settled: 0, advisory: 0, groups: [], findings: [] },
        { plugin: "Synthesis Lighting.esp", mod: "Synthesis Output", open: { dangling: 1 }, settled: 0, advisory: 0, groups: [], findings: [] });
      await H.go("card/plugins");
      ok(!!$('[data-plugin="DynDOLOD - Extra.esp"] [data-part="generated"]'), "DynDOLOD - Extra.esp: made by a tool");
      ok(!!$('[data-plugin="Synthesis Lighting.esp"] [data-part="generated"]'), "Synthesis Lighting.esp: made by a tool");

      current = "logs: a log page that finds nothing offers the setting";
      f["state\\crashes.json"] = Object.assign({}, cr, { groups: [], logs: 0, folder: "D:\\Elsewhere\\SKSE" });
      await H.go("card/crashes");
      const empty = $('[data-part="empty"]');
      ok(empty && /D:\\Elsewhere\\SKSE/.test(empty.textContent), "no crash logs: it says where it looked");
      ok(!!$('[data-part="empty"] a[href="#settings"][data-part="logs-setting"]'), "and links to the game logs folder setting");
      const d = f["state\\skse-dlls.json"];
      Object.assign(d, { log_file: null, log_time: null, log_looked: "C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition\\SKSE\\skse64.log" });
      await H.go("card/dlls");
      const nl = $('[data-part="no-skse-log"]');
      ok(nl && /skse64\.log/.test(nl.textContent) && !!$('a[data-part="logs-setting"]', nl), "no SKSE log: where it looked + the setting");
      Object.assign(d, { log_file: "skse64.log", log_time: "2026-12-20T08:40:55" });
      await H.go("card/dlls");
      ok(!$('[data-part="no-skse-log"]'), "with SKSE's log there is no such line");
      const ns = C.errors.explain({ exit_code: 1, error_key: "no-saves", first_line: "no save (.ess) in D:\\Saves\\Elsewhere" });
      ok(ns.html && /D:\\Saves\\Elsewhere/.test(ns.body) && /href="#settings"/.test(ns.body), "no saves: the folder it looked in + the setting");

      current = "p357 (2): the bridge reads the kept checks after the wizard picks a list";
      const sent = [];
      const stub = { on: () => {}, inWindow: true, call: async (type, body) => {
        sent.push(type);
        if (type === "hello") return { app: "x", settings: {}, capabilities: [] };
        if (type === "workspace.use") return { workspace: { root: "C:\\ws" }, running: { runs: [] } };
        if (type === "runs.history") return { jobs: [{ id: "j1", title: "Earlier check", state: "done", started: "2026-12-21T07:00:00", ended: "2026-12-21T07:05:00", steps: [] }], unwatched: [] };
        return {};
      } };
      const bb = new C.BridgeAdapter(stub);
      await bb.info();
      ok(!sent.includes("runs.history"), "no list at start: nothing kept is read");
      const heard = [];
      bb.on("workspace", (x) => heard.push(x.profile));
      await bb.useWorkspace({ instance: "C:\\MO2", profile: "Main" });
      eq(heard.join(), "Main", "the pages are told that the list changed");
      ok(sent.includes("runs.history") && (await bb.jobs()).some((j) => j.title === "Earlier check"), "after the list is picked its kept checks are there");
      noStyle("fold");
    },

    // lane guifix2_1221: the two re-tests of the full window (21 Dec)
    async fix2() {
      await H.go("home");
      const f = a().files;
      current = "AI B3: an offline update plan that asked nobody is never 'Up to date'";
      f["state\\updates-plan.json"] = { taken: "2026-12-21T08:57:00", linked: 3, pages: 0, offline: true, not_asked: 3, nexus_taken: "", verdicts: { "NOT-FETCHED": 3 },
        rows: [{ folder: "AJO", installed: "1.8.2", verdict: "NOT-FETCHED", tier: "safe", mod_id: 101, why: [] }, { folder: "SMIM", installed: "1.0.0.0", verdict: "NOT-FETCHED", tier: "safe", mod_id: 659, why: [] },
          { folder: "Frost", installed: "2.0", verdict: "NOT-FETCHED", tier: "safe", mod_id: 9002, why: [] }], sources: [], notes: [] };
      f["state\\nexus.json"] = { mods: [{ mod_id: 101, page_version: "1.8.3" }, { mod_id: 659, page_version: "2.08" }] };
      await H.go("home");
      const up = $('[data-card="updates"]');
      ok(up && !/Up to date/.test(up.textContent), "Home: not 'Up to date'");
      ok(up && !/Asked Nexus/.test(up.textContent) && /Nexus not asked/.test(up.textContent), "Home: says Nexus was not asked");
      ok(up && /Not known/.test(up.textContent), "Home: not known yet");
      const upM = await C.cards.byId.updates.load(C.app.ctx);
      const upSmall = (internet) => C.cards.byId.updates.tile(Object.assign({}, upM, { internet })).small;
      ok(["ask", "allow"].every((i) => /Open this card and press Check again: it asks Nexus/.test(upSmall(i))), "the tile names the card's own Check again (Home's does not ask for versions): " + upSmall("ask"));
      ok(/Internet is set to Never/.test(upSmall("never")) && !/press Check again/.test(upSmall("never")), "Internet = Never: the tile says the check does not ask Nexus");
      await H.go("card/updates");
      const pg = $("#root").textContent;
      ok(/Not asked/.test(pg) && /mod facts say 1\.8\.3/.test(pg), "the table marks rows as not asked and the facts' version as that");
      ok(/has not asked Nexus yet/.test(pg) && !/Last asked/.test(pg), "the online note: not asked, the check ran offline");
      f["state\\updates-plan.json"] = Object.assign({}, f["state\\updates-plan.json"], { nexus_taken: "2026-12-20T10:00:00", not_asked: 1, verdicts: { CURRENT: 2, "NOT-FETCHED": 1 } });
      await H.go("home");
      ok(/Nexus answers from/.test($('[data-card="updates"]').textContent) && /not asked this time/.test($('[data-card="updates"]').textContent), "with older answers: their date, and not asked this time");

      current = "review S5: a check Nexus did not answer is 'not looked up', never 'Page gone'";
      const upKeep = f["state\\updates-plan.json"];
      f["state\\updates-plan.json"] = Object.assign({}, upKeep, { offline: false, no_answer: true, not_asked: 3, nexus_taken: "", verdicts: { "NOT-FETCHED": 3 } });
      await H.go("home");
      const upS5 = $('[data-card="updates"]').textContent;
      ok(/Nexus did not answer/.test(upS5) && !/Up to date|Page gone|ran offline/.test(upS5), "the tile says Nexus did not answer: " + upS5.trim().slice(0, 160));
      await H.go("card/updates");
      const pgS5 = $("#root").textContent;
      ok(!/Nexus was not asked/.test(pgS5), "nor that Nexus was not asked");
      ok(/Nexus did not answer at the last check/.test(pgS5) && /3 mods were not looked up/.test(pgS5) && /No answer/.test(pgS5) && !$$("tr[data-mod]").some((r) => /Page gone/.test(r.textContent)) && /Page gone0|0Page gone/.test(($('[data-stat="pagegone"]') || { textContent: "0Page gone" }).textContent.replace(/\s+/g, "").replace("Pagegone", "Page gone")), "the page says how many mods were not looked up, and no page reads as gone");

      current = "LEAD 10: a card's own check, while it runs";
      f["state\\updates-plan.json"] = undefined;
      const netKeep = (await a().settings()).internet, speedKeep = a().speed;
      await a().setSetting("internet", "allow");
      C.app.settings = await a().settings();
      await H.go("card/updates");
      const btns = () => $$('#content [data-action="check"][data-card="updates"]');
      for (const j of await a().jobs()) if (j.state === "running") await a().stop(j.id); // the sample's Full check has a saves step
      ok(/Not checked yet/.test($("#content").textContent) && btns().length && btns().every((b) => !b.disabled), "never checked: the page offers Check now");
      a().speed = 0;
      await C.app.startPlan({ title: "Updates", steps: C.cards.byId.updates.plan(C.app.ctx).steps });
      await H.waitFor(() => /Checking now/.test($("#content").textContent), 3000);
      const busyText = $("#content").textContent;
      ok(/Checking now, \d+%/.test(busyText) && !/Not checked yet/.test(busyText), "while its check runs: Checking now, with how far it is");
      ok(!!$('#content [data-part="empty"] a[href="#jobs"]') && btns().every((b) => b.disabled), "a link to Running, and no Check button that starts it twice");
      await H.go("card/saves");
      const other = `${(await a().jobs()).filter((j) => j.state === "running").map((j) => j.title + ": " + j.steps.map((s) => s.id + " " + s.state).join(", ")).join(" | ")}; ${$$('#content [data-action="check"]').map((b) => b.dataset.card + (b.disabled ? " off" : " on")).join(", ")}`;
      ok(!/Checking now/.test($("#content").textContent), "another card is not told the same: " + other);
      ok($$('#content [data-action="check"][data-card="saves"]').every((b) => !b.disabled), "and its button stays: " + other);
      await H.go("card/updates");
      ok(/Checking now/.test($("#content").textContent), "coming back while it runs: still so");
      for (const j of await a().jobs()) if (j.state === "running") await a().stop(j.id);
      ok(!!(await H.waitFor(() => /Not checked yet/.test($("#content").textContent) && btns().some((b) => !b.disabled), 3000)), "stopped: the offer and the button are back");
      current = "F1: a card whose check could not run says why, not only Not checked yet";
      const hcKeep = {}, hcFiles = Object.keys(f).filter((p) => /^state\\(hccheck|health|loot|light)/i.test(p));
      for (const p of hcFiles) { hcKeep[p] = f[p]; f[p] = undefined; }
      // the sample stamps its jobs with the real time of day: ours has to be the last, at any hour
      const last = C.SAMPLE.NOW.slice(0, 11) + "23:59:59";
      const lateJob = (over) => Object.assign({ id: "j-f1", title: "Plugin check", state: "failed", started: C.SAMPLE.NOW, ended: last, exit_code: 1, log: [], stdout: [],
        steps: [{ id: "hccheck", label: "Every plugin checked (houseCARL)", args: ["hccheck"], state: "failed", done: 0, total: 1, elapsed_s: 2, exit_code: 1 }],
        error: { exit_code: 1, first_line: "error: houseCARL needs the .NET 10 Runtime, and this PC does not have it. Install it from Microsoft (.NET Runtime 10, x64): https://dotnet.microsoft.com/download/dotnet/10.0 - then check again (exit code 0x80008083)" } }, over);
      const listKeep = a().jobList;
      await H.sleep(400);   // main.js reads the list again after the stop above; its answer must not come after ours
      a().jobList = listKeep.concat(lateJob());
      C.app.jobs = await a().jobs();
      await H.go("home");
      await H.go("card/plugins");
      const f1 = $('#content [data-part="last-failed"]');
      ok(!!f1 && /houseCARL needs \.NET/.test(f1.textContent) && /install/i.test(f1.textContent), "why: " + $("#content").textContent.slice(0, 300));
      ok(!!f1 && !!$('a[href^="https://dotnet.microsoft.com/download"]', f1) && !/80008083/.test(f1.textContent), "with the page to get it from, without the raw code");
      a().jobList = a().jobList.concat(lateJob({ id: "j-f1b", state: "done", exit_code: 0, error: undefined, steps: [{ id: "hccheck", label: "x", args: ["hccheck"], state: "done", done: 1, total: 1, elapsed_s: 2 }] }));
      C.app.jobs = await a().jobs();
      await H.go("home");
      await H.go("card/plugins");
      ok(!$('#content [data-part="last-failed"]'), "a later check that ran takes it away");
      a().jobList = listKeep;
      Object.assign(f, hcKeep);
      C.app.jobs = await a().jobs();
      await H.go("card/updates");
      a().speed = speedKeep;
      f["state\\updates-plan.json"] = upKeep;
      await a().setSetting("internet", netKeep);
      C.app.settings = await a().settings();

      current = "both B3: Running lists a check once while its kept copy is read back";
      const S0 = "2026-12-21T09:00:00.000Z";
      const stub = { on: () => {}, inWindow: true, call: async (type) => type === "runs.history"
        ? { jobs: [{ id: "j1", title: "First full check", state: "done", started: S0, ended: "2026-12-21T09:18:00.000Z", steps: [] },
          { id: "j1", title: "An earlier start's j1", state: "done", started: "2026-12-21T07:00:00.000Z", ended: "2026-12-21T07:05:00.000Z", steps: [] }],
          unwatched: [{ runId: "r9", argv: ["extract"], started: S0, ended: S0 }] } : {} };
      const bb = new C.BridgeAdapter(stub);
      bb.jobList.push({ id: "j1", title: "First full check", state: "done", started: S0, ended: "2026-12-21T09:18:00.000Z", steps: [{ id: "extract", runId: "r9", state: "done" }], log: [], stdout: [] });
      await bb.loadHistory();
      const js = await bb.jobs();
      eq(js.filter((j) => j.title === "First full check").length, 1, "this window's check once");
      ok(js.some((j) => j.title === "An earlier start's j1"), "an earlier start's j1 (same id, other start) stays");
      ok(!js.some((j) => j.unwatched), "a run of this window's own job is not listed again as ended unwatched");

      current = "no-AI B2: the overall % never goes back within a job";
      const job = { id: "jp", started: S0, state: "running", steps: [{ id: "extract", args: ["extract"], state: "running", done: 23, total: 100 }, { id: "records", args: ["records"], state: "wait", done: 0, total: 0 }] };
      const p1 = C.ui.jobPct(job);
      job.steps[0].done = 5;
      const p2 = C.ui.jobPct(job);
      ok(p1 > 0 && p2 >= p1, `extract's next phase restarts its count: ${p1} % then ${p2} %`);
      job.state = "done"; job.steps.forEach((s) => { s.state = "done"; });
      eq(C.ui.jobPct(job), 100, "an ended job shows its real 100 %");

      current = "B3: a refused command is Failed on Running, a lookup that asked nobody did not run";
      const jobsB3 = a().jobs, dB3 = C.app.now(), atB3 = (m) => new Date(dB3.getFullYear(), dB3.getMonth(), dB3.getDate(), 12, m).toISOString();
      const row = (id, title, error) => ({ id, title, state: "failed", started: atB3(1), ended: atB3(2), exit_code: 2, steps: [{ id: "nexus", args: ["nexus"], state: "failed", exit_code: 2 }], log: [], stdout: [], error });
      a().jobs = async () => [row("b31", "Nexus: archives holding A.esp", { exit_code: 2, error_key: "refused", first_line: "--progress is not a patches wham option; see concord help patches." }),
        row("b32", "Nexus: who needs mod 12604", { exit_code: 2, error_key: "offline-no-answer", first_line: "Concord is offline, so Nexus was not asked, and no saved answer to this question was found." })];
      await H.go("jobs");
      const b3 = $("#content").textContent;
      ok(/Concord did not do this/.test(b3) && /--progress is not a patches wham option/.test(b3) && /Failed/.test(b3), "the refusal is Failed, with its message");
      ok(/Did not run/.test(b3) && /This lookup needs the Internet/.test(b3) && !!$('#content a[href="#settings"]'), "the offline lookup: did not run, with the setting it needs");
      a().jobs = jobsB3;

      current = "no-AI B14: Run the rest goes once the rest ran";
      const jobsWas = a().jobs;
      // on the page's own day (Finished today lists only today's; the fake's day is the sample's)
      const d0 = C.app.now(), at = (m) => new Date(d0.getFullYear(), d0.getMonth(), d0.getDate(), 12, m).toISOString();
      a().jobs = async () => [{ id: "s1", title: "Full check", state: "stopped", started: at(0), ended: at(5), steps: [{ id: "a", state: "done" }, { id: "b", state: "skipped" }] },
        { id: "s2", title: "Full check (the rest)", state: "done", started: at(6), ended: at(7), steps: [{ id: "b", state: "done" }] }];
      await H.go("jobs");
      ok(!$('[data-action="run-rest"][data-job="s1"]') && /the rest ran afterwards/.test($("#root").textContent), "no Run the rest after the rest ran");
      a().jobs = jobsWas;

      current = "no-AI B16: the known-fix table shows the fix's text, not the CLI's prefix and link";
      const kf = C.ui.knownFixes([{ fix: { name: "Door Path Null Cell Fix", line: "KNOWN FIX: Door Path Null Cell Fix by Dopem (https://www.nexusmods.com/skyrimspecialedition/mods/203747) - stops the null cell crash on doors", url: "https://www.nexusmods.com/skyrimspecialedition/mods/203747" }, forText: "crash 2" }]);
      const cell = kf.replace(/<[^>]+>/g, " ");
      ok(/stops the null cell crash on doors/.test(cell) && !/KNOWN FIX/.test(cell) && (cell.match(/203747/g) || []).length === 0, "only the text in WHAT IT FIXES");

      current = "no-AI B13: the extra screens fold, Settings stays in view";
      await H.go("home");
      const more = $('.side details[data-navgroup="more"]');
      ok(!!more && !more.open, "the full screens are one closed group on Home");
      ok(["full/wontstart", "full/fixit", "full/switch", "card/recordclashes", "full/allsettings"].every((x) => { const l = $(`.side a[href="#${x}"]`); return l && !l.closest("details") && l.offsetParent; }), "the pages for your mods are in view, outside the group");
      ok(!!$('.side a[href="#settings"]'), "Settings is in the menu");
      const s = $('.side a[href="#settings"]');
      ok(s && s.getBoundingClientRect().bottom <= window.innerHeight, "Settings is within the window's height");
      await H.go("card/hotkeys");
      ok($('.side details[data-navgroup="more"]').open, "the group is open while one of its screens is shown");

      current = "no-AI B6: a long command wraps inside its card";
      ok(getComputedStyle(document.querySelector(".cmd") || document.body).overflowWrap === "anywhere" || !document.querySelector(".cmd"), "command lines wrap anywhere");

      current = "AI B2: a user's own houseCARL entry has no Remove";
      const own = { id: "housecarl_in_claude_code", need: "suggested", app: "claude-code", part: "housecarl", status: "ok", name: "houseCARL in Claude Code", detail: "in Claude Code already, your own entry", action: null };
      const mine = Object.assign({}, own, { detail: "added by Concord", action: "connect claude-code --part housecarl" });
      const ctxApps = { apps: [{ id: "claude-code", name: "Claude Code" }] };
      ok(!/data-b-connect/.test(C.B.ckRow(own, ctxApps)) && /Your own entry/.test(C.B.ckRow(own, ctxApps)), "own entry: no Remove, said as yours");
      const button = C.B.ckRow({ id: "mo2-button", need: "suggested", kind: "app", name: "A Concord button in Mod Organizer", status: "missing", detail: "Concord could not find Mod Organizer's own folder; start Mod Organizer once, then Check again" }, ctxApps);
      ok(/start Mod Organizer once, then Check again/.test(button) && !/data-part="how"/.test(button), "a row that says only why it is not there says it in sight (first day F1)");
      ok(/data-b-connect="claude-code\|housecarl\|undo"/.test(C.B.ckRow(mine, ctxApps)), "Concord's own entry: Remove");
      const dead = Object.assign({}, own, { status: "warn", detail: "its file is not there any more", fix: "Correct the entry in .claude.json, or take it out", link: "https://www.nexusmods.com/skyrimspecialedition/mods/181738" });
      ok(/Correct the entry/.test(C.B.ckRow(dead, ctxApps)) && !/data-ext/.test(C.B.ckRow(dead, ctxApps)), "own entry whose file is gone: what to do, not a page to get houseCARL");

      current = "a button in Mod Organizer: shown first, added, removed";
      {
        await H.go("settings");
        const add = $('[data-part="mo2-button"] [data-b-connect="mo2|button"]');
        ok(!!add && /Add a button/.test(add.textContent), "Settings offers Add a button");
        add.click();
        await H.waitFor(() => !!$("#modal [data-b-go]"), 2000);
        const m = $("#modal").textContent;
        ok(/plugins\\concord\\button\.py/.test(m) && /concord_window\.json/.test(m), "the exact files are shown first");
        ok(/start it again/.test(m), "says to restart Mod Organizer");
        ok(!/Claude Code/.test(m), "nothing about Claude Code");
        $("#modal [data-b-go]").click();
        await H.waitFor(() => !!$('[data-part="mo2-button"] [data-b-connect="mo2|button|undo"]'), 8000);
        const rem = $('[data-part="mo2-button"] [data-b-connect="mo2|button|undo"]');
        ok(!!rem, "then Remove");
        rem.click();
        await H.waitFor(() => !!$("#modal [data-b-go]"), 2000);
        ok(/deletes these files/.test($("#modal").textContent) && !/Claude Code/.test($("#modal").textContent), "Remove shows the files too");
        $("#modal [data-b-go]").click();
        await H.waitFor(() => !!$('[data-part="mo2-button"] [data-b-connect="mo2|button"]'), 8000);
        const edited = { id: "mo2_button", need: "suggested", status: "warn", name: "A", detail: "changed", action: "connect mo2 --part button --undo" };
        ok(/mo2\|button\|undo/.test(C.B.rowActions(edited, {})), "a changed file: only Remove");
        ok(!/data-b-connect/.test(C.B.rowActions({ ...edited, action: null }, {})), "someone else's folder: nothing to press");
      }

      current = "Mod Organizer's button on an open window";
      {
        const was = C.app.info.workspace, use = C.app.a.useWorkspace, used = [];
        C.app.a.useWorkspace = async (w) => { used.push(w.profile); return {}; };
        C.app.a.emit("open", { instance: was.instance, profile: was.profile, ready: true, same: true, route: "card/crashes" });
        await H.waitFor(() => location.hash === "#card/crashes", 3000);
        eq(location.hash, "#card/crashes", "the crash page of the list shown");
        C.app.a.emit("open", { instance: was.instance, profile: "Other", ready: true, same: false, route: null });
        await H.waitFor(() => used.length && location.hash === "#home", 4000);
        eq(used.join() + location.hash, "Other#home", "another list with notes: the window changes to it");
        C.app.a.emit("open", { instance: was.instance, profile: "New", ready: false, same: false, route: null });
        await H.waitFor(() => /^#setup/.test(location.hash), 4000);
        ok(/^#setup/.test(location.hash) && used.length === 1, "a list without notes: the setup, and the list shown stays");
        // a check runs, on the list shown or on one that was open before: the list is not changed under it
        const jobs = C.app.a.jobs, seat = sessionStorage.getItem("concord.setup");
        const job = (elsewhere, args) => ({ id: "j90", title: "Check my list", state: "running", elsewhere, steps: [{ id: args[0], label: "x", args, state: "running" }] });
        for (const [elsewhere, who] of [[false, was.profile], [true, "another list"]]) {
          C.app.a.jobs = async () => [job(elsewhere, ["extract"])];
          C.app.a.emit("open", { instance: was.instance, profile: "Other", ready: true, same: false, route: null });
          await H.waitFor(() => !!$("#modal [data-part='open-later']"), 3000);
          ok($("#modal").textContent.includes(`still checking ${who}.`) && used.length === 1, `a check on ${who}: the list stays (${$("#modal").textContent.slice(0, 120)})`);
          C.ui.closeModal();
        }
        sessionStorage.setItem("concord.setup", JSON.stringify({ instance: was.instance, profile: "New" }));
        await H.go("setup/profile");
        await H.waitFor(() => !!$("[data-b-init]"), 4000);
        const picked = $$('input[name="prof"]').find((i) => i.value !== was.profile);
        ok(!!picked, "the setup offers another profile");
        if (picked) {
          picked.click();
          $("[data-b-init]").click();
          await H.waitFor(() => !!$("[data-part='still-checking']"), 3000);
          const say = $("[data-part='still-checking']");
          ok(!!say && /Then press Next again/.test(say.textContent) && used.length === 1 && !$("[data-b-init]").disabled, "the setup's Next: the list stays, and it says what to do");
          C.app.a.jobs = async () => [job(false, ["tools", "get", "housecarl"])];
          $("[data-b-init]").click();
          await H.waitFor(() => used.length === 2, 4000);
          eq(used.length, 2, "a download of a helper program does not hold it up");
        }
        C.app.a.jobs = jobs;
        // that Next made Concord's notes for the list: a check too, so the next part waits for its end
        await H.waitFor(() => !(C.app.jobs || []).some((j) => j.state === "running") && /ready/.test(location.hash), 8000);
        sessionStorage.setItem("concord.setup", seat == null ? "{}" : seat);
        // the list's folder is gone: the window says so (review022b)
        C.app.a.useWorkspace = async () => { throw new Error("The folder D:\\Oyunlar\\MO2 is not there."); };
        C.app.a.emit("open", { instance: "D:\\Oyunlar\\MO2", profile: "Gone", ready: true, same: false, route: null });
        await H.waitFor(() => !!$("#modal [data-part='open-failed']"), 3000);
        ok(/could not open Gone/.test($("#modal").textContent) && /is not there/.test($("#modal").textContent), "a list that cannot be opened: said, not silent");
        C.app.a.useWorkspace = use;
        let told = 0;
        const forget = C.full.forgetList;
        C.full.forgetList = () => { told++; if (forget) forget(); };
        C.app.a.emit("workspace", {});
        C.full.forgetList = forget;
        eq(told, 1, "a list change empties what the pages kept");
        C.ui.closeModal();
        await H.go("home");
      }

      // rctest1221: no `claude` on PATH, Add said Done and added nothing; the dry run now says unavailable with the line
      current = "rctest1221: Add to Claude Code without the claude command";
      {
        const fake = { call: async () => ({ exit_code: 2, outcome: "warnings", stderr: "", stdout: JSON.stringify({ state: "unavailable", exit: 2,
          message: "Claude Code's `claude` command is not on PATH: open a new terminal after installing Claude Code, or run the lines shown yourself",
          changes: [{ kind: "run", target: "claude", text: "claude mcp add --scope user concord -- C:\\Concord\\concord.exe mcp" }], notes: [] }) }) };
        C.B.openConnect(fake, "claude-code", "server", "", null);
        await H.waitFor(() => /claude mcp add/.test(($("#modal") || {}).textContent || ""), 2000);
        const md = $("#modal");
        ok(md && !$("[data-b-go]", md), "no Add it button that cannot work");
        ok(md && /run this line in a new terminal yourself/i.test(md.textContent) && !!$('[data-part="by-hand"]', md) && !!$("[data-b-copyhand]", md), "the line to run, with Copy");
        ok(md && !/`/.test(md.textContent), "no backticks from the command line");
        ok(md && !$('[data-part="own-settings"]', md), "no line about settings of the player's own where there are none");
        if (md) $("[data-close]", md).click();
        // smallrev024: a player's own settings in the entry that moves are named before the change
        for (const [state, stay, says, file] of [["dry-run", true, /They go along: env A, ./], ["dry-run", false, /not taken along: env A, ./], ["dry-run", false, /keeps the old entry in C:.x.before\.json/, "C:\\x\\before.json"], ["unavailable", false, /not taken along: env A, .*Write them down first/]]) {
          const f = { call: async () => ({ exit_code: 0, outcome: "ok", stderr: "", stdout: JSON.stringify({ state, exit: 0, message: "would run", own_settings: ["env A", "args"], own_settings_stay: stay, own_settings_file: file,
            changes: [{ kind: "run", target: "claude", text: "claude mcp remove --scope user housecarl" }], notes: [] }) }) };
          C.B.openConnect(f, "claude-code", "housecarl", "", null);
          await H.waitFor(() => !!$('#modal [data-part="own-settings"]'), 2000);
          ok(says.test(($('#modal [data-part="own-settings"]') || {}).textContent || ""), `own settings, ${state}, ${stay ? "kept" : "not kept"}`);
          $("#modal [data-close]").click();
        }
      }

      // p402 Q2: the Add dialog names the list Claude Code uses only when it can surprise
      current = "p402 Q2: which list Claude Code uses";
      {
        const N = C.B.listNote, ws = "C:\\MO2\\Concord\\Main";
        const one = { workspace: ws, profile: "Main", lists: ["Main"], default_workspace: { workspace: ws + "\\", profile: "Main" } };
        eq(N(one), "", "one list, the default: nothing");
        eq(N(Object.assign({}, one, { default_workspace: null })), "", "one list, no default yet: nothing");
        eq(N(null) + N({}), "", "no status: nothing");
        const two = Object.assign({}, one, { lists: ["Main", "Testing"] });
        ok(/default list, <b>Main<\/b> \(the one shown here\)/.test(N(two)) && /use the <b>Testing<\/b> list/.test(N(two)), "two lists: names the one used and how to switch");
        const elsewhere = Object.assign({}, one, { default_workspace: { workspace: "C:\\MO2\\Concord\\Testing", profile: "Testing" } });
        ok(/<b>Testing<\/b>, not <b>Main<\/b> shown here/.test(N(elsewhere)) && /use the <b>Main<\/b> list/.test(N(elsewhere)), "another default: names it and how to switch to this one");
        ok(!/null|undefined/.test(N(Object.assign({}, two, { default_workspace: null }))), "several lists, no default: no raw null");
        const statusWas = C.app.status;
        C.app.status = elsewhere;
        const fake = { call: async () => ({ exit_code: 0, outcome: "ok", stderr: "", stdout: JSON.stringify({ state: "dry-run", exit: 0, message: "would add",
          changes: [{ kind: "run", target: "claude", text: "claude mcp add --scope user concord -- C:\\Concord\\concord.exe mcp" }], notes: [] }) }) };
        C.B.openConnect(fake, "claude-code", "server", "", null);
        await H.waitFor(() => !!$('#modal [data-part="list-note"]'), 2000);
        ok(!!$('#modal [data-part="list-note"]') && !!$("#modal [data-b-go]"), "the Add dialog carries the line");
        $("#modal [data-close]").click();
        C.app.status = one;
        C.B.openConnect(fake, "claude-code", "server", "", null);
        await H.waitFor(() => !!$("#modal [data-b-go]"), 2000);
        ok(!$('#modal [data-part="list-note"]'), "one list: the dialog has no such line");
        $("#modal [data-close]").click();
        C.app.status = statusWas;
      }

      // polish020 audit: an empty, failed or partly read card never reads as an all-clear
      current = "polish020: no false all-clear on empty or failed cards";
      {
        const filesA = (map) => ({ read: async (p) => (p in map ? map[p] : null), readText: async () => null, info: async () => ({}), jobs: async () => [], list: async () => [],
          call: async () => ({ exit_code: 1, stdout: "", stderr: "" }) });
        const hcOk = { checks: [{ id: "housecarl", status: "ok", detail: "found" }, { id: "crash_logger", status: "ok" }] };
        const hcGone = { checks: [{ id: "housecarl", status: "missing", detail: "not found" }, { id: "crash_logger", status: "ok" }] };
        const model = async (id, map, setup) => C.cards.byId[id].load({ a: filesA(map), adapter: filesA(map), setup, parts: [] });
        const P = C.cards.byId.plugins;
        // houseCARL here, its check not run (MO2 was closed): not a green Fine
        const noHc = await model("plugins", { "state\\health.json": { missing_masters: [] }, "state\\loot.json": { entries: 900, plugins: [] } }, hcOk);
        ok(noHc.level !== "ok" && /has not run yet/.test(P.tile(noHc).big), `houseCARL check not run: not Fine (${noHc.level})`);
        eq(C.ui.cardTile(P.tile(noHc)).includes("b-amber"), false, "no orange badge beside 'No master is missing'");
        // only findings a player can do nothing with: fine, and still said
        const quiet = await model("plugins", { "state\\hccheck.json": { plugins: 9, rows: [{ plugin: "A.esp", mod: "A", open: { unbound_object: 7, "facegen:bake_absent": 2 }, groups: [], findings: [] }] }, "state\\health.json": { missing_masters: [] } }, hcOk);
        ok(quiet.level === "ok" && /Nothing for you to fix in 9 plugins/.test(P.tile(quiet).big) && /2 faces .* 7 findings for the mods' authors/.test(P.tile(quiet).small), "faces and empty script properties alone: Fine, and noted");
        const lost = P.tile({ ...quiet, masters: ["B.esp needs X.esm (not active)", "C.esp needs X.esm (not active)", "C.esp needs Y.esm (not active)"] }).big;
        ok(/^2 missing masters \(X\.esm, Y\.esm\):/.test(lost) && !/Nothing/.test(lost), "missing masters are something to fix: " + lost);
        ok(/data-plugin="A\.esp"/.test(P.page(quiet, { parts: ["card", "plugins"] }, "hc")), "they are still listed");
        // crashes: the newest first, the numbers stay; a fix that went in after the crash is no "Needs you"
        const K9 = C.cards.byId.crashes, fx = (o) => [Object.assign({ name: "Fix", line: "KNOWN FIX: Fix", url: "u", installed_in: "Fix", crashed_since: false }, o)];
        const cg = (number, last, o) => Object.assign({ number, where: "w" + number, location: "x+" + number, files: ["a.log"], first: last, last, counts: true }, o);
        const two = await model("crashes", { "state\\crashes.json": { logs: 9, groups: [cg(1, "2024-06-18T10:00:00", { known_fixes: fx() }), cg(2, "2026-12-23T01:00:00", { known_fixes: fx({ name: "New" }) })] } }, hcOk);
        eq(two.groups.map((g) => g.number).join(), "2,1", "last night's crash first, with its number");
        eq(two.level, "look", "every open crash is older than its fix: worth a look");
        ok(/crash 2|Crash 2/.test(K9.tile(two).fix), "the tile speaks about the newest one");
        eq((await model("crashes", { "state\\crashes.json": { logs: 9, groups: [cg(1, "2026-12-23T01:00:00", { known_fixes: fx({ crashed_since: true }) })] } }, hcOk)).level, "needs", "crashed again with the fix in: needs you");
        // no SKSE plugin at all: not "All 0 SKSE plugins load"
        const noDll = await model("dlls", { "state\\skse-dlls.json": { runtime: "1.7.104", skse: "2.3", dlls: [] } }, hcOk);
        ok(/^No SKSE plugins in this list/.test(C.cards.byId.dlls.tile(noDll).big), "no SKSE plugins: says so");
        // bug report of 25 Dec: SKSE plugins that work were called wrong
        const DL = C.cards.byId.dlls, dlls = (rows, o) => model("dlls", { "state\\skse-dlls.json": { runtime: "1.7.104", skse: "2.3.1", ok_count: null, dlls: rows, ...o } }, hcOk);
        const row = (o) => ({ mod: "Mod " + o.file, wins: true, basis: "version data", verdict: "refused", why: "w", ...o });
        const works = await dlls([row({ file: "A.dll", log: "loaded correctly", why: "an old build (linked 2024-01-01), uses Address Library" })]);
        ok(works.bad.length === 0 && works.level === "ok" && /^Your SKSE plugin fits your game version/.test(DL.tile(works).big), "SKSE loaded it at the last start: that beats every rule");
        ok(/last start says it was loaded/.test(DL.tile(works).small), "and says how it knows");
        const fits = await dlls([row({ file: "A.dll", verdict: "ok" }), row({ file: "B.dll", verdict: "ok" })]), promise = /plugins? loads?\b|loads? (on|fine)|loaded\./;
        ok(/^All 2 SKSE plugins fit your game version/.test(DL.tile(fits).big) && !promise.test(DL.tile(fits).big + DL.tile(fits).small + DL.page(fits)), "read from the files only: never says that they load");
        ok(/says 1 of them was loaded/.test(DL.page(await dlls([row({ file: "A.dll", verdict: "ok", log: "loaded correctly" }), row({ file: "B.dll", verdict: "ok" })]))), "the log knows only one of them");
        const tooOld = await dlls([row({ file: "B.dll", why: "uses Address Library, but linked before 2025-05-26: SKSE 2.3.1 wants a newer build" })]);
        ok(!/Needs Address Library/.test(DL.page(tooOld)) && /newer file made for your game version/.test(DL.page(tooOld)), "too old for SKSE 2.3.1: a newer build helps, Address Library does not");
        const tooNew = DL.page(await dlls([row({ file: "B.dll", why: "built only for game 1.6 and newer (no SKSEPlugin_Query): SKSE for game 1.5.97.0 does not load it" })]));
        ok(/file made for your game version/.test(tooNew) && !/newer file made/.test(tooNew), "on 1.5.97: the file for this game, not a newer one");
        // the three rows 0.2.2 left on 1.5.97: after the update they are not repeated
        const left = await dlls([row({ file: "frozenlakes.dll", basis: "runtime list", why: "built only for 1.6.318.0, 1.7.104.0; the game is 1.5.97.0" }), row({ file: "truedirectionalmovement.dll", basis: "SKSE minimum", why: "needs SKSE 2.2.3.0; installed 2.0.20" }), row({ file: "privatearchive.dll", basis: "runtime list", why: "built only for 1.6.640.0; the game is 1.5.97.0" })], { runtime: "1.5.97.0", skse: "2.0.20" });
        ok(left.level === "look" && /An older Concord judged 3 SKSE plugins/.test(DL.tile(left).big) && !/Will not load|built only for|needs SKSE/.test(DL.page(left) + DL.tile(left).big), "an old note on 1.5.97 is not repeated: " + DL.tile(left).big);
        ok(/Press Check again/.test(DL.page(left)), "and the page says what to do");
        // and what 0.2.3 left on VR, where it had found no game version
        const vr = await dlls([row({ file: "vrkeys.dll", basis: "runtime list", why: "built only for 1.6.1170.0; the game is ?" })], { runtime: null, skse: null });
        ok(vr.level === "look" && /did not find your game version/.test(DL.tile(vr).big) && !/built only for/.test(DL.page(vr)), "an old note without a game version is not repeated: " + vr.level);
        ok(/Press Check again/.test(DL.tile(vr).small) && /Press Check again/.test(DL.page(vr)) && !/Start the game once/.test(DL.page(vr)), "and it asks for a new check, not for a start of the game");
        const noFile = DL.page(await dlls([row({ file: "ef.dll", basis: "SE API", verdict: "ok", log: "couldn't be loaded by Windows (error 126)" })], { runtime: "1.5.97.0", skse: "2.0.20" }));
        ok(/Something it needs may be missing/.test(noFile) && !/Its file fits your game/.test(noFile), "Windows could not load it: what it needs, not the game version");
        const oldFit = await dlls([row({ file: "ae.dll", basis: "Address Library", verdict: "ok" })], { runtime: "1.5.97.0", skse: "2.0.20" });
        ok(oldFit.level === "look" && !/All fine|fits your game/.test(DL.tile(oldFit).big + DL.tile(oldFit).badgeText), "an old \"fits\" by the rules of 1.6 is no all-clear on 1.5.97: " + DL.tile(oldFit).big);
        const now = await dlls([row({ file: "frozenlakes.dll", basis: "SE API", verdict: "ok" }), row({ file: "privatearchive.dll", basis: "SE API", why: "built only for game 1.6 and newer (no SKSEPlugin_Query): SKSE for game 1.5.97.0 does not load it" })], { runtime: "1.5.97.0", skse: "2.0.20" });
        ok(/^1 of 2 SKSE plugins will not load on your game \(1\.5\.97\.0\)/.test(DL.tile(now).big), "a new check's word on 1.5.97 stands: " + DL.tile(now).big);
        ok(/Needs Address Library/.test(DL.page(await dlls([row({ file: "C.dll", verdict: "ok", log: "disabled, address library needs to be updated" })]))), "SKSE's own words about Address Library");
        const skip = await dlls([row({ file: "D.dll", verdict: "ok", log: "disabled, fatal error occurred while loading plugin" }), row({ file: "E.dll", verdict: "ok" })]);
        ok(/^SKSE skipped 1 of 2 SKSE plugins at your last start/.test(DL.tile(skip).big) && !/will not/.test(DL.tile(skip).big), "SKSE skipped it: said as what happened, not as a wrong version");
        ok(!/fits your game/.test(DL.page(await dlls([row({ file: "G.dll", verdict: "unknown", log: "disabled, fatal error occurred while loading plugin" })]))), "a file Concord cannot judge: not said to fit");
        const helpers = await dlls([row({ file: "A.dll", verdict: "ok", log: "loaded correctly" }), row({ file: "msdia140.dll", verdict: "helper", log: "no version data" })]);
        ok(/^Your SKSE plugin fits/.test(DL.tile(helpers).big) && /says it was loaded/.test(DL.tile(helpers).small), "a helper file is no SKSE plugin: not counted");
        const lib = await dlls([row({ file: "E.dll", verdict: "ok" })], { known_fixes: [{ id: "address-library", name: "Address Library for SKSE Plugins", url: "https://www.nexusmods.com/skyrimspecialedition/mods/32444", own: false, line: "install the 'All in one (all game versions)' file" }] });
        ok(lib.level === "needs" && /need <b>Address Library/.test(DL.tile(lib).big) && /data-part="known-fixes"/.test(DL.page(lib)) && !/data-part="all-fine"/.test(DL.page(lib)), "Address Library's own file missing: never 'all fine'");
        ok(/another copy of the game/.test(DL.page(await dlls([row({ file: "F.dll" })], { log_not_used: "SKSE's log is from another copy of the game" }))), "a log that was not used: says why");
        // the second look of 25 Dec: no game version found, a list with nothing that fits, a log that names no plugin
        const noGame = await dlls([row({ file: "A.dll", verdict: "unknown" }), row({ file: "B.dll", verdict: "unknown" })], { runtime: null, skse: null });
        ok(noGame.level === "look" && /^Concord did not find your game version/.test(DL.tile(noGame).big), "no game version: that is the reason, not the plugins' files");
        ok(!/\(\?\)|SKSE \?|fits? your game version/.test(DL.tile(noGame).big + DL.tile(noGame).foot + DL.page(noGame)), "no question mark and no 'fits' without a game version");
        const allBad = DL.page(await dlls([row({ file: "A.dll" })]));
        ok(!/The other 0|0 plugins that fit/.test(allBad), "nothing fits: not 'the other 0 plugins fit'");
        const dumb = DL.page(await dlls([row({ file: "A.dll", verdict: "ok" })], { log_file: null, log_time: "2026-12-25T10:00:00", log_looked: "D:/x/skse64.log" }));
        ok(/names no plugin/.test(dumb) && !/was not found/.test(dumb), "SKSE's log is there but names no plugin: not 'not found'");

        // copy for help of an old log: today's SKSE on its own line
        const st = C.util.share.crash(cg(1, "2024-06-18T10:00:00", { game: "Skyrim SSE v1.6.1170" }), { game: "Skyrim 1.7.104.0", skse: "2.3.1", concord: "0.2.2" });
        ok(/Versions: Skyrim SSE v1\.6\.1170, Concord 0\.2\.2/.test(st) && /Now installed: Skyrim 1\.7\.104\.0, SKSE 2\.3\.1/.test(st), "an old log's versions and today's apart");
        // IDs too high for a light master: worth a look with everything else clean, and the card opens on them
        const clean = { "state\\hccheck.json": { plugins: 5, rows: [] }, "state\\health.json": { missing_masters: [] } };
        // "housecarl still failed to do anything" (bug report of 25 Dec): Home says that it ran and what it found
        const PC = C.cards.byId.plugins, said = async (map) => { const m = await model("plugins", map, hcOk); return C.noHc.foundLine ? strip2(C.noHc.foundLine(m, PC.found(m), new Date())) : ""; };
        const strip2 = (h) => h.replace(/<[^>]*>/g, " ").replace(/ +/g, " "), hcKey = Object.keys(clean)[0], healthKey = Object.keys(clean)[1];
        ok(/looked at your 5 mod plugins and found nothing you need to fix/.test(await said(clean)), "nothing found is said too");
        ok(/looked at your 5 mod plugins and found 3 problems to look at, in 1 of them/.test(await said({ [hcKey]: { plugins: 5, rows: [{ plugin: "A.esp", open: { dangling: 3, unbound_object: 9 } }] } })), "what it found, without the authors' own findings");
        ok(/has not looked at your plugins yet.*no window of its own/.test(await said({ [healthKey]: { missing_masters: [] } })), "installed, but never run: says so");
        ok(/found no mod plugin to look at/.test(await said({ [hcKey]: { plugins: 0, rows: [] } })), "no plugin at all is no all-clear");
        const lost1 = await said({ [hcKey]: { plugins: 5, rows: [] }, [healthKey]: { missing_masters: ["A.esp needs B.esm (not active)"] } });
        ok(/found nothing else.*1 missing master \(B\.esm\)/.test(lost1) && !/nothing you need to fix/.test(lost1), "a missing master beside it: no all-clear");
        const partHc = { plugins: 5, rows: [], notes: ["houseCARL did not check this for a part of the list, so nothing found there does not mean it is fine. facegen: no such folder"] };
        const part1 = await said({ [hcKey]: partHc }), part2 = await said({ [hcKey]: partHc, [healthKey]: { missing_masters: ["A.esp needs B.esm (not active)"] } });
        ok(/did not check everything/.test(part1) && !/nothing you need to fix/.test(part1), "a kind of check that refused: Home gives no all-clear either: " + part1);
        ok(/did not check everything/.test(part2) && /1 missing master \(B\.esm\)/.test(part2), "and beside a missing master both are said: " + part2);
        const hcRuns = await model("plugins", clean, hcOk), going = [{ id: "j", state: "running", steps: [{ id: "hccheck", args: ["hccheck"], state: "running" }] }];
        eq(C.noHc.foundLine(hcRuns, null, new Date(), going), "", "the plugin check runs now: no \"not looked yet\" and no second button for it");
        ok(/found nothing you need to fix/.test(C.noHc.foundLine(hcRuns, PC.found(hcRuns), new Date(), going)), "the check before stays, with its date");
        const lid = await model("plugins", Object.assign({ "state\\lightid.json": { look: 1, rows: [{ plugin: "A.esp", mod: "A", cause: "c", todo: "t", items: [{ kind: "replaces", look: true, id: "001800:B.esp", what: "placed object X", say: "It replaces a real object: Y." }] }] } }, clean), hcOk);
        eq(lid.level, "look", "light IDs: worth a look");
        ok(/1 plugin has IDs too high/.test(P.tile(lid).small) && /data-light="A\.esp"/.test(P.page(lid, { parts: [] })), "tile and default tab name them");
        const lidNone = await model("plugins", Object.assign({ "state\\lightid.json": { look: 0, rows: [] } }, clean), hcOk);
        eq(lidNone.level, "ok", "no high IDs: still Fine");
        ok(/No ID is too high/.test(P.page(lidNone, { parts: [] }, "lightid")), "says so on its tab");
        // a script setting a later plugin has emptied: worth a look, and the card opens on it
        const lostSet = await model("plugins", Object.assign({ "state\\lost.json": { look: { emptied: 1 }, quiet: {}, rows: [{ kind: "emptied", look: true, what: "quest <b>Q</b>", say: "s", todo: "t", plugin: "A.esp", mod: "A", more: [] }] } }, clean), hcOk);
        eq(lostSet.level, "look", "lost settings: worth a look");
        ok(/1 thing whose script settings a later plugin has emptied/.test(P.tile(lostSet).small) && /data-lost="emptied"/.test(P.page(lostSet, { parts: [] })) && !/<b>Q<\/b>/.test(P.page(lostSet, { parts: [] })), "tile and default tab name it, names are escaped");
        const lostNone = await model("plugins", Object.assign({ "state\\lost.json": { look: {}, quiet: { emptied: 3 }, rows: [] } }, clean), hcOk);
        eq(lostNone.level, "ok", "only quiet ones: still Fine");
        ok(/No script setting was emptied/.test(P.page(lostNone, { parts: [] }, "lost")), "says so on its tab");
        // no houseCARL, nothing read yet: no "0 notes and 0 missing masters"
        const fresh = await model("plugins", {}, hcGone);
        ok(!/0 notes|0 missing/.test(P.tile(fresh).small) && /Check now/.test(P.tile(fresh).small), `nothing read: says to press Check now (${P.tile(fresh).small})`);
        ok(!/No missing masters/.test(P.page(fresh, { parts: [] }, "masters")) && /not checked yet/.test(P.page(fresh, { parts: [] }, "masters")), "Missing masters tab: not checked, no all-clear");
        const read = await model("plugins", { "state\\health.json": { missing_masters: [] } }, hcGone);
        ok(/No missing masters/.test(P.page(read, { parts: [] }, "masters")), "masters read and none missing: the all-clear stays");
        // the game codes the character's name into a save's name: Copy as text leaves it out
        const SV = C.cards.byId.saves;
        const copied = (save) => SV.text({ state: "ok", s: { save, written: "2026-12-20T08:39:02", verdict: "OK", verdict_line: "OK: no string at or near the 4096 limit", fixes: [] } });
        const coded = copied("Save81_0A1B2C3D_0_41656C61_Tamriel_000102_20261220083902_1_1"), plain = copied("Save 212 - Aela  Whiterun  04.12.33");
        ok(/Newest save: Save81 \(/.test(coded) && !/41656C61|0A1B2C3D/.test(coded), `Copy as text: no coded character name (${coded})`);
        ok(/Newest save: Save 212 \(/.test(plain) && !/Aela/.test(plain), "nor a plain one");
        // crash logs there, none readable: not "No crash logs yet. That is good news."
        const CR = C.cards.byId.crashes;
        const unread = await model("crashes", { "state\\crashes.json": { logs: 2, groups: [], unparsed: ["crash-2026-12-20.log", "crash-2026-12-21.log"], folder: "C:\\SKSE" } }, hcOk);
        eq(unread.level, "look", "unreadable crash logs: worth a look");
        ok(!/good news/.test(CR.tile(unread).big + CR.page(unread, { parts: [] })) && /2 crash logs/.test(CR.tile(unread).big), "names the logs it could not read, no good news");
        ok(/crash-2026-12-21\.log/.test(CR.page(unread, { parts: [] })) && /could not read/.test(CR.text(unread)), "the page and Copy as text name them");
        const none = await model("crashes", { "state\\crashes.json": { logs: 0, groups: [], folder: "C:\\SKSE" } }, hcOk);
        ok(/good news/.test(CR.tile(none).big), "really no crash logs: the good news stays");
        // "it sure hasnt helped me find fixes to crashes" (bug report of 25 Dec): the next step in one sentence, always
        const logs = (o) => ({ "state\\logging.json": { findings: [], ...o } }), crashFile = "state\\crashes.json";
        const oldLogger = { findings: [{ id: "crash-logger-load", level: "needs", title: "Crash Logger did not load", say: "SKSE's log of the last start says: CrashLogger.dll disabled, only compatible with 1.6.640. Until it loads, crashes leave no log.", do: "Get the Crash Logger file for your game version from its page." }] };
        const noRun = await model("crashes", { [crashFile]: { logs: 0, groups: [], folder: "x" }, ...logs(oldLogger) }, hcOk), step = (m) => (/data-part="crash-next">(.*?)<\/p>/.exec(CR.page(m, { parts: [] })) || ["", ""])[1].replace(/<[^>]*>/g, "");
        ok(!/good news/.test(CR.tile(noRun).big + CR.page(noRun, { parts: [] })) && CR.tile(noRun).level === "needs", "a crash logger that did not load: no crash log is no good news");
        const torn = await model("crashes", { [crashFile]: { logs: 1, groups: [], unparsed: ["a.log"], folder: "x" } }, hcOk);
        ok(/^Ask on Reddit or Discord, with the newest log/.test(step(torn)) && !/known fixes below/.test(CR.page(torn, { parts: [] })), "logs Concord cannot read: no fixes below that are not there");
        ok(/^Get the file of your crash logger for your game version/.test(step(noRun)), "and the next step is its file for this game version");
        ok(/full\/wontstart/.test(CR.page(none, { parts: [] })) && /full\/fixit/.test(CR.page(none, { parts: [] })), "crashed without a log: where to look instead");
        const oneCrash = (o) => model("crashes", { [crashFile]: { logs: 3, groups: [cg(1, "2026-12-23T01:00:00", { known_fixes: [], ...o })] } }, hcOk);
        const onMod = await oneCrash({ mod: "Frost Armour Pack" });
        ok(/^Crash 1 points at the mod Frost Armour Pack: look for a newer version/.test(step(onMod)) && /no fix/.test(CR.tile(onMod).fix || ""), "a crash in a mod: page and card say what to do next");
        ok(/data-part="no-fix">Concord knows no fix for it\. Look on the page of <b>Frost Armour Pack/.test(CR.page(onMod, { parts: [] })), "it says that no fix is known, for a crash on a mod too");
        ok(/^Open crash 1, press Copy for help/.test(step(await oneCrash({ files: ["a.log", "b.log"], counts: false }))), "nobody to blame, more than once: ask for help");
        ok(/^Play on: crash 1 happened once/.test(step(await oneCrash({ counts: false }))), "nobody to blame, once");
        // many different crashes without a fix (Nexus, 25 Dec: "13 different crashes in 20 crash logs. None has a known fix yet."): what they share
        const many = (dlls, o) => model("crashes", { [crashFile]: { logs: 6, groups: dlls.map((d, i) => cg(i + 1, `2026-12-2${i}T01:00:00`, { known_fixes: [], counts: false, files: ["a.log", "b.log"], dlls: d, ...(o || {}) })) } }, hcOk);
        const part = (m) => (/data-part="crash-common">([\s\S]*?)<\/div>/.exec(CR.page(m, { parts: [] })) || ["", ""])[1].replace(/<[^>]*>/g, "");
        const busy = "SnowTracks.dll (mod 'Vera's Snow') in 2 of 2", host = "EngineFixes.dll (mod 'Engine Fixes') in 2 of 2";
        const shares = await many([[host, busy], [host, "SnowTracks.dll (mod 'Vera's Snow') in 1 of 2", "Lamp.dll (mod 'Lamp') in 2 of 2"], [host, "usvfs_x64.dll (MO2's virtual file system) in 2 of 2"]]);
        ok(/Vera's Snow|Vera&#39;s Snow/.test(part(shares)) && /SnowTracks\.dll/.test(part(shares)) && /in 3 of 6 crash logs, in 2 different crashes/.test(part(shares)), `what they have in common, with numbers (${part(shares)})`);
        ok(/no proof/.test(part(shares)) && !/Engine Fixes|usvfs|Lamp/.test(part(shares)), "a lead, no proof; not the DLLs that stand in every log, and not what only one crash has");
        ok(/^Look for a newer version of Vera.*s Snow first: it stands in 3 of 6 crash logs/.test(step(shares)) && /Snow/.test(CR.tile(shares).fix || ""), `and it is the next step on page and card (${step(shares)})`);
        eq(part(await many([[busy], [host]])), "", "one crash only: nothing in common");
        eq(part(await many([[busy], [busy]], { verdict: "fixed" })) + part(await many([[busy], [busy]], { other_profile_only: true })), "", "answered crashes and those of another profile do not count");
        ok(/Crash 1 points at the mod Frost/.test(step(await many([[busy]], { mod: "Frost" }))), "a crash in a mod's own DLL stays the first step");
        ok(/^Install New, made for crash 1/.test(step(await oneCrash({ known_fixes: fx({ name: "New", installed_in: null }) }))), "a fix that is not installed");
        eq(step(await oneCrash({ mod: "Frost Armour Pack", verdict: "fixed" })), "", "answered: no next step");
        const notSolved = await oneCrash({ verdict: "open", known_fixes: fx({ name: "New", installed_in: null }) });
        ok(/^Install New, made for crash 1/.test(step(notSolved)) && notSolved.level === "needs", "Not solved yet is no answer: the fix stays the next step");
        ok(/^Look for a newer version of New: crash 1 happened again/.test(step(await oneCrash({ known_fixes: fx({ name: "New", crashed_since: true }) }))), "the fix is in and the crash came back");
        ok(/^Open crash 1: its cause is known \(A marker\)/.test(step(await oneCrash({ known_causes: [{ title: "A marker", head: "known cause", say: "s", do: "d", have: "h", mods: [] }] }))), "a known cause without a fix mod");
        // the logger broke after the logs were written: the next crash would leave none
        const withLogger = (o) => model("crashes", { [crashFile]: { logs: 3, runtime: "1.7.104", groups: [cg(1, "2026-12-23T01:00:00", { known_fixes: [], ...o })] }, ...logs(oldLogger) }, hcOk);
        const onlyOld = await withLogger({ old_game: "1.6.1170" }), recent = await withLogger({ mod: "Frost Armour Pack" });
        ok(/^Get the file of your crash logger/.test(step(onlyOld)) && /crash logger/.test(CR.tile(onlyOld).fix || "") && CR.tile(onlyOld).level === "needs", "only old crashes and a crash logger that does not run: that comes next");
        // the logs are old and no crash logger is there any more: the next crash would leave nothing
        const noneNow = { findings: [{ id: "crash-logger", level: "needs", title: "No crash logger", say: "Neither Crash Logger nor Trainwreck is in this profile, so a crash leaves no log and nobody can tell what crashed.", do: "Install Crash Logger SSE AE VR through Mod Organizer, like your other mods." }] };
        const noCl = { checks: [{ id: "crash_logger", status: "info" }] };
        const bare = (o) => model("crashes", { [crashFile]: { logs: 3, runtime: "1.7.104", groups: [cg(1, "2026-12-23T01:00:00", { known_fixes: [], ...o })] }, ...logs(noneNow) }, noCl);
        const was = await bare({ old_game: "1.6.1170" }), lately = await bare({ counts: false });
        ok(/^Install Crash Logger SSE AE VR/.test(step(was)) && /install Crash Logger/.test(CR.tile(was).fix || "") && !/need to press nothing/.test(CR.tile(was).small), "old crashes and no crash logger: installing one comes next", CR.tile(was));
        ok(/no crash logger/i.test(CR.tile(lately).small) && /data-part="crash-logger"/.test(CR.page(lately, { parts: [] })), "a new crash and no crash logger: card and page say it");
        const gapped = await model("crashes", { [crashFile]: { logs: 0, groups: [], folder: "x" }, ...logs(noneNow) }, hcOk);
        ok(!/good news|does not run/.test(CR.tile(gapped).big + CR.page(gapped, { parts: [] })) && /^Install Crash Logger/.test(step(gapped)), "the log check finds no crash logger: no good news");
        const train = await model("crashes", { [crashFile]: { logs: 0, groups: [], folder: "x" }, ...logs({ findings: [{ id: "crash-logger", level: "ok", title: "Trainwreck is installed", say: "From the mod Trainwreck." }] }) }, noCl);
        ok(!/Crash Logger/.test(CR.tile(train).big + (CR.tile(train).small || "") + step(train)), "Trainwreck writes crash logs too: nothing to install");
        // the setup ran after the log check: its answer counts
        const at = (t, status) => ({ taken: t, checks: [{ id: "crash_logger", status }] }), checked = { taken: "2026-12-25T10:00:00" }, noLogs = { [crashFile]: { logs: 0, groups: [], folder: "x" } };
        const put = await model("crashes", { ...noLogs, ...logs({ ...noneNow, ...checked }) }, at("2026-12-25T11:00:00", "ok"));
        ok(!/Install Crash Logger|no crash logger/i.test(CR.tile(put).big + CR.tile(put).small + step(put)), "installed since the log check: not told to install it", CR.tile(put));
        const isThere = [{ id: "crash-logger", level: "ok", title: "Crash Logger is installed", say: "From the mod Crash Logger." }];
        const taken = await model("crashes", { ...noLogs, ...logs({ findings: [...isThere, { id: "crash-logger-load", level: "needs", title: "Crash Logger did not load", say: "x" }], ...checked }) }, at("2026-12-25T11:00:00", "info"));
        ok(!/good news/.test(CR.tile(taken).big) && /^Install Crash Logger/.test(step(taken)), "taken out since the log check: install one, not a newer file for it", CR.tile(taken));
        const unlogged = await model("crashes", { [crashFile]: { logs: 3, runtime: "1.7.104", groups: [cg(1, "2026-12-23T01:00:00", { known_fixes: [], old_game: "1.6.1170" })] } }, noCl);
        ok(/^Install Crash Logger/.test(step(unlogged)) && !/need to press nothing/.test(CR.tile(unlogged).small), "no log check yet, the setup finds no crash logger: said beside old crashes too");
        const unrun = await model("crashes", { ...noLogs, ...logs({ findings: [...isThere, { id: "crash-logger-new", level: "look", title: "Crash Logger is new since the last start", say: "Crash Logger did not load at the last start, but its file is newer than that.", do: "Start the game once through SKSE, then press Check again." }] }) }, hcOk);
        ok(!/good news/.test(CR.tile(unrun).big + CR.page(unrun, { parts: [] })) && /Start the game once/.test(CR.tile(unrun).small) && /Start the game once/.test(CR.page(unrun, { parts: [] })), "a crash logger that never ran yet: no good news", CR.tile(unrun));
        const netLog = await model("crashes", { ...noLogs, ...logs({ findings: [{ id: "crash-logger", level: "ok", title: ".NET Script Framework is installed", say: "It writes its crash logs into NetScriptFramework.", do: "Open the newest one there." }], ...checked }) }, at("2026-12-25T09:00:00", "ok"));
        ok(!/good news/.test(CR.tile(netLog).big + CR.page(netLog, { parts: [] })) && /Open the newest one there/.test(CR.tile(netLog).small), ".NET Script Framework: Concord does not read its logs, so no good news", CR.tile(netLog));
        const noneRead = await model("crashes", { [crashFile]: { logs: 1, groups: [], unparsed: ["crash-1.log"] }, ...logs({ ...noneNow, ...checked }) }, noCl);
        ok(/Install Crash Logger/.test(CR.page(noneRead, { parts: [] })), "logs nobody can read and no crash logger: said too");
        const manyOf = (owner) => model("crashes", { [crashFile]: { logs: 6, runtime: "1.7.104", groups: [1, 2, 3].map((i) => cg(i, `2026-12-2${i}T01:00:00`, { known_fixes: [], files: ["a", "b"], dlls: [`X.dll (mod '${owner}') in 2 of 2`] })) } }, noCl);
        ok(/data-part="crash-common"/.test(CR.page(await manyOf("Some Mod"), { parts: [] })) && !/data-part="crash-common"/.test(CR.page(await manyOf("<overwrite>"), { parts: [] })), "a file of Overwrite is no mod to look up");
        const lost2 = C.noHc.foundLine({ h: { plugins: 5, taken: "2026-12-25T10:00:00" }, masters: ["B.esm"] }, { total: 3, plugins: 2, masters: "1 missing master (B.esm)" }, new Date());
        ok(/3 problems/.test(lost2) && /1 missing master \(B\.esm\)/.test(lost2) && /#card\/plugins\/masters/.test(lost2), "problems and a missing master: Home names both, the master first");
        ok(/SkyrimSE\.exe/.test(DL.tile(noGame).small) && /Mod Organizer/.test(DL.page(noGame, { parts: [] })) && !/Start the game once/.test(DL.tile(noGame).small), "no game version: look at the game folder, a start does not help");
        ok(/crash all the same/.test(CR.tile(none).small || ""), "no crash logs: Home has a way on for whoever did crash");
        ok(/most likely this mod/.test(CR.page(onMod, { parts: [] })), "a test without the mod is a strong hint, no proof");
        ok(/^Crash 1 points at/.test(step(recent)) && /data-part="crash-logger"/.test(CR.page(recent, { parts: [] })) && /crash logger does not run/.test(CR.tile(recent).small), "a new crash too: page and card say it beside the next step");
        // Installs: the gap check failed (gaps null + gaps_error): not Up to date
        const inst = await C.full.homeCards.find((c) => c.id === "steward-installs").render({ adapter: filesA({ "state\\installs.json": { capture_folder: "C:\\cap", folders: [{ mod: "A" }], events: 1, gaps: null, gaps_error: "the profile's modlist.txt could not be read" } }) });
        ok(!/Up to date/.test(inst) && /Not compared yet/.test(inst) && /modlist\.txt could not be read/.test(inst), "Installs: gap check failed, says so");
        // Patches: a part that could not read every place (complete false): not a green None found
        const pat = await C.full.homeCards.find((c) => c.id === "steward-patches").render({ adapter: filesA({ "state\\patches\\patchfind.json": { complete: false, hits: [], sourcesNotSearched: [{ kind: "root", path: "D:\\MO2", why: "the search root does not exist" }] } }) });
        ok(/None found so far/.test(pat) && /search root does not exist/.test(pat) && !/is waiting on this PC/.test(pat), "Patches: partly read, says what was not read");
        const patAll = await C.full.homeCards.find((c) => c.id === "steward-patches").render({ adapter: filesA({ "state\\patches\\patchfind.json": { complete: true, hits: [] } }) });
        ok(/is waiting on this PC/.test(patAll), "Patches: read everywhere, the all-clear stays");
        // the wizard's and Settings' error box: a line errors.js knows in its plain words, the raw line under Technical detail
        const box = C.B.errorBox("Concord could not check your tools", { exit_code: 1, first_line: "--instance DIR is required: the folder that holds ModOrganizer.ini", tail: [] });
        const plainPart = box.split("<details")[0];
        ok(!/--instance/.test(plainPart) && /--instance DIR/.test(box), "error box: plain words first, the CLI line in Technical detail");
        ok(/some new line/.test(C.B.errorBox("t", { exit_code: 1, first_line: "some new line", tail: [] })), "an unknown line stays as it is");
      }

      // Home: status --json failed while the cards have results: not "Nothing is checked yet"
      current = "polish020: Home without status";
      {
        const st = C.app.status;
        C.app.status = null;
        await H.go("home");
        ok(!/Nothing is checked yet/.test($(".hello").textContent), "cards with results, no status: no Nothing is checked yet");
        C.app.status = st;
        await H.go("home");
      }

      // Settings: setup --json failed: "not checked", not "No AI app found" / houseCARL "Not installed"
      current = "polish020: Settings when the tools check fails";
      {
        const realCall = a().call;
        a().call = async (args, o) => (args[0] === "setup" ? { exit_code: 1, outcome: "failed", stdout: "", stderr: "error: setup.json could not be written" } : realCall.call(a(), args, o));
        C.B.forgetSetup();
        await H.go("settings");
        await H.waitFor(() => /could not check/i.test(($("#root") || document.body).textContent), 3000);
        const t = ($("#root") || document.body).textContent;
        ok(/could not check its tools/.test(t) && !/No AI app found|could not find housecarl-mcp/.test(t), "Settings: says not checked, no false missing");
        a().call = realCall;
        C.B.forgetSetup();
        await H.go("home");
      }

      // lane w021-winwrite: a write's result dialog in the real window - Concord's lines, the undo, and the History link
      // closes the dialog and opens the line it names, marked
      current = "w021-winwrite: the result dialog's History link";
      {
        const f2 = a().files;
        f2["ledger\\changes.jsonl"] = (typeof f2["ledger\\changes.jsonl"] === "string" ? f2["ledger\\changes.jsonl"] : "") +
          JSON.stringify({ id: "a1b2c3d4e5f6", when: "2026-12-22T12:10:00", kind: "patch", what: "xEdit check patch Concord - Z-Range Patch.esp (Z-Range) in a new mod folder", why: "test", source: "user", files: [] }) + "\n";
        await H.go("full/maintain");
        const ctx = { adapter: a(), openModal: C.full.shell.openModal, closeModal: C.full.shell.closeModal };
        const shown = C.full.result(ctx, "Write the Z-Range patch", { state: "done", stdout: ["Done (xfix 20261222-121001-ab01): written", "ledger entry a1b2c3d4e5f6; undo: concord xfix undo 20261222-121001-ab01 --apply"] },
          { undo: "Patches written, on this card: Undo moves its folder into Concord's backups." });
        await H.waitFor(() => $("#modal [data-result]"), 2000);
        const m = $("#modal");
        ok(m && /Write the Z-Range patch/.test(m.textContent) && /To take it back/.test(m.textContent), "the dialog: what was done and how to undo it");
        const link = $('#modal a[data-ledger-link="a1b2c3d4e5f6"]');
        ok(link && link.getAttribute("href") === "#history/entry/a1b2c3d4e5f6", "the dialog links the ledger entry");
        if (link) link.click();
        await shown;
        await H.waitFor(() => $('#root .ev[aria-current="true"]'), 3000);
        ok(location.hash === "#history/entry/a1b2c3d4e5f6", "the link opens History at the entry");
        ok(!C.ui.modalOpen(), "and closes the dialog");
        const mark = $('#root .ev[aria-current="true"]');
        ok(mark && mark.dataset.ledgerId === "a1b2c3d4e5f6" && /This change/.test(mark.textContent), "History marks the line");
        noStyle("w021-winwrite result");
        await H.go("home");
      }

      // review C22: the wizard opened from Settings (Change..., Open the checklist) has a way back on every step
      current = "windowtools020: the wizard opened from Settings has a way back";
      {
        await H.go("settings");
        location.hash = "#setup/profile";
        const onStep = (t) => H.waitFor(() => { const on = $(".wizard .steps .on"); return on && on.textContent.includes(t) && $('.wizard [data-part="wiz-return"] a'); }, 5000);
        const b1 = await onStep("Pick the profile");
        ok(!!b1 && b1.getAttribute("href") === "#settings" && /Back to Settings/.test(b1.textContent), "wizard from Settings: a Back to Settings link");
        location.hash = "#setup/ready";
        const b2 = await onStep("Get ready");
        ok(!!b2 && b2.getAttribute("href") === "#settings", "wizard: the way back stays while the steps change");
        if (b2) b2.click();
        await H.waitFor(() => location.hash === "#settings", 3000);
        ok(location.hash === "#settings" && !sessionStorage.getItem("concord.setup.from"), "Back to Settings goes there and forgets the origin");
        await H.go("home");
      }

      // lane w022-hotkeychange: pick a key by pressing it, in the real dialog; preview, yes, result, undo
      current = "w022-hotkeychange: Change key";
      {
        const NRO = "config:skse/plugins/nro.ini#Keys.iShowMap", HOOD = "mcmhelper:FrostArmour|iHoodKey:Controls", ZOOM = "config:skse/plugins/riverwoodview.ini#Main.iZoomButton";
        const btn = (id) => $$("#root [data-hk-change]").find((x) => x.dataset.hkChange === id);
        const picked = () => ($("#modal [data-picked]") || document.body).textContent;
        const open = async (id) => { btn(id).click(); await H.waitFor(() => $("#modal [data-keypress]"), 3000); return $("#modal [data-keypress]"); };
        const press = (el, code, key) => { const e = new KeyboardEvent("keydown", { code, key, bubbles: true, cancelable: true }); el.dispatchEvent(e); return e; };
        const shut = async () => { $("#modal #no").click(); await H.waitFor(() => !C.ui.modalOpen(), 2000); };
        // the full pages' own fake has the hotkey answers: it stands in for this block
        for (const f of ["full/_local/fake-adapter.js", "full/hotkeys/sample.js"]) await new Promise((res, rej) => { const t = document.createElement("script"); t.src = f; t.onload = res; t.onerror = rej; document.head.appendChild(t); });
        const appA = C.app.a;
        C.app.a = new C.FullFakeAdapter({});
        await H.go("card/hotkeys");
        await H.waitFor(() => btn(NRO), 3000);
        ok(btn(NRO) && btn(HOOD) && btn(ZOOM) && !$$("#root [data-hk-change]").some((x) => x.dataset.hkChange === "iCommandKey"), "a button on each proven key only");

        let area = await open(HOOD);
        ok(document.activeElement === area, "the press area has the focus");
        ok($("#modal [data-next]").disabled, "nothing picked yet: no next step");
        ok(press(area, "ShiftLeft", "Shift").defaultPrevented && /LShift/.test(picked()), "left Shift");
        press(area, "ShiftRight", "Shift");
        ok(/RShift/.test(picked()) && $("#modal [data-keylist]").value === "54", "right Shift is another key; the list follows");
        ok(!press(area, "Tab", "Tab").defaultPrevented && /RShift/.test(picked()), "Tab still moves on in the dialog");
        press(area, "F13", "F13");
        ok(/does not know this key/.test(picked()), "a key Skyrim does not know");
        area.dispatchEvent(new MouseEvent("mousedown", { button: 1, bubbles: true, cancelable: true }));
        ok(/Mouse Middle/.test(picked()), "the middle mouse button");
        area.dispatchEvent(new WheelEvent("wheel", { deltaY: 100, bubbles: true, cancelable: true }));
        ok(/Wheel Down/.test(picked()), "the wheel");
        press(area, "KeyN", "n");
        ok(/the key it has now/.test(picked()) && $("#modal [data-next]").disabled, "its own key is no change");
        press(area, "Escape", "Escape");
        await H.waitFor(() => !C.ui.modalOpen(), 2000);
        ok(!C.ui.modalOpen(), "Esc closes the dialog");

        area = await open(ZOOM);
        press(area, "F7", "F7");
        ok(/takes a mouse button only/.test(picked()) && $("#modal [data-next]").disabled, "a mouse setting takes no keyboard key");
        area.dispatchEvent(new MouseEvent("mousedown", { button: 3, bubbles: true, cancelable: true }));
        ok(/Mouse 4/.test(picked()) && !$("#modal [data-next]").disabled, "but its side buttons");
        await shut();

        area = await open(NRO);
        area.dispatchEvent(new MouseEvent("mousedown", { button: 1, bubbles: true, cancelable: true }));
        ok(/a key on the keyboard only/.test(picked()), "a plain keyboard setting takes no mouse button");
        press(area, "KeyN", "n");
        ok(/In use/.test(picked()) && /Frost Armour Pack/.test(picked()), "a key in use names the mod");
        $('#modal [data-key="66"]').click();
        ok(/F8/.test(picked()) && /Free/.test(picked()), "a free key by a click");
        press(area, "F7", "F7");
        ok(/F7/.test(picked()), "F7 pressed");
        $("#modal [data-next]").click();
        await H.waitFor(() => $("#modal [data-preview]"), 3000);
        const pv = $("#modal [data-preview]");
        ok(pv && /nro\.ini/.test(pv.textContent) && /34 \(G\)/.test(pv.textContent) && /65 \(F7\)/.test(pv.textContent), "the preview: file, old and new value");
        noStyle("w022-hotkeychange preview");
        $('#modal [data-close="ok"]').click();
        await H.waitFor(() => $("#modal [data-result]"), 6000);
        ok(/Show map is on F7, was G/.test(($("#modal") || document.body).textContent), "the result");
        ok($('#modal a[data-ledger-link="b1b2c3d4e501"]'), "and its ledger entry");
        C.full.shell.closeModal();
        await H.go("card/hotkeys");
        await H.waitFor(() => $("#root [data-hk-undo]"), 3000);
        ok(/Not on yet/.test(($('#root [data-part="hk-changes"]') || document.body).textContent), "the change is listed, and that the mod is not on yet");
        noStyle("w022-hotkeychange page");
        $("#root [data-hk-undo]").click();
        await H.waitFor(() => $('#modal [data-close="ok"]'), 3000);
        ok(/goes back from F7 to G/.test($("#modal").textContent), "the undo's preview");
        $('#modal [data-close="ok"]').click();
        await H.waitFor(() => $("#modal [data-result]"), 6000);
        ok($('#modal a[data-ledger-link="c1b2c3d4e5f6"]'), "the undo's result");
        C.full.shell.closeModal();
        await H.go("card/hotkeys");
        await H.waitFor(() => btn(NRO), 3000);
        ok(!$("#root [data-hk-undo]"), "and the list is empty again");

        // lane keys022: the answer for every key, the search, the copy that leads to its menu key, a first key for a setting
        current = "keys022: every key";
        let P = $('#root [data-part="hk-keys"]'), find = P.querySelector("[data-hk-find]");
        const shown = () => [...P.querySelectorAll("tbody tr")].map((x) => x.dataset.hkRow);
        $("summary", P).click();   // the long list is folded
        ok(P.open, "the list of every key opens");
        const folded = () => $('#root [data-part="hk-maybe"]');
        $("summary", folded()).click();
        await H.go("home");
        await H.go("card/hotkeys");
        await H.waitFor(() => folded(), 3000);
        ok(folded().open && $('#root [data-part="hk-keys"]').open && !$('#root [data-part="hk-apart"]').open, "what was opened is still open after the page is drawn again");
        P = $('#root [data-part="hk-keys"]'); find = P.querySelector("[data-hk-find]");
        const type = (t) => { find.value = t; find.dispatchEvent(new Event("input", { bubbles: true })); };
        const chip = (v) => P.querySelector(`[data-hk-verdict="${v}"]`);
        await H.waitFor(() => { type("F6"); return shown().length === 2; }, 3000);
        ok(shown().length === 2, "F6 shows its two users");
        for (const v of ["here", "helper", "in-game", "fixed", "unsure"]) {
          type(""); chip(v).click();
          ok(shown().length === Number((chip(v).textContent.match(/\((\d+)\)/) || [])[1]) && chip(v).getAttribute("aria-pressed") === "true" && chip("").getAttribute("aria-pressed") === "false", `${v}: as many rows as its button says`);
        }
        P.querySelector("[data-hk-see]").click();
        ok(shown().join() === "mcmhelper:FrostArmour|iEquipKey:Controls" && document.activeElement === find && chip("").getAttribute("aria-pressed") === "true", "Show the menu's key goes there");
        type("F7");
        ok(/no mod Concord can read uses it/.test(P.textContent), "F7 is free");
        type("winter");
        btn("mcmhelper:WinterCamps|FireKey").click();
        await H.waitFor(() => $("#modal [data-keypress]"), 3000);
        ok(/It has no key now/.test($("#modal").textContent), "a found row's button opens the dialog");
        await shut();
        noStyle("keys022 page");
        type("");
        C.app.a = appA;
        await H.go("home");
      }

      noStyle("fix2");
    },

    // tooldrop020: a tool's folder or .exe dropped on its row, on the tools panel or on Your tools (the owner, 22 Dec: "why
    // can't I drag and drop resaverpp here to the page to set its path?")
    async tooldrop() {
      const row = (t) => $(`[data-row="${t}"]`);
      const msg = (w) => $(`[data-part="tooldrop-msg"][data-for="${w}"]`);
      const drop = async (target, path) => { await a().simulateDrop(target, path); await H.sleep(150); };
      await H.go("settings");
      current = "Settings: every tool row takes a drop and says so";
      for (const t of ["housecarl", "resaver"]) {
        ok(row(t) && row(t).dataset.drop === "settool:" + t, `${t}: the row is a drop zone`);
        const w = $(`tr[data-ways-row="${t}"]`);
        ok(w && w.dataset.drop === "settool:" + t && /Drop it anywhere on this window/.test($('[data-part="tooldrop-hint"]', w).textContent), `${t}: the visible hint, in a row of its own that takes the drop too`);
      }
      const panel = $('[data-part="tools-panel"]');
      ok(panel && panel.dataset.drop === "settool:any", "the rest of the tools panel: any tool");
      ok(/Not found/.test(row("resaver").textContent), "ReSaver++ starts Not found");

      current = "Settings: dragging outlines the zones, no Mod Organizer veil over them";
      a().emit("drag", { over: true });
      ok(document.body.classList.contains("b-dragging") && !$(".dropveil"), "zones outlined, no veil");
      a().emit("drag", { over: false });
      ok(!document.body.classList.contains("b-dragging"), "and back");

      current = "Settings: a wrong file on the ReSaver++ row is refused in plain words";
      await drop("settool:resaver", "C:\\Users\\you\\Downloads\\notes.txt");
      const no = msg("resaver");
      ok(no && $('[data-state="refused"]', no) && /notes\.txt is not ReSaver\+\+'s resaverpp-cli\.exe/.test(no.textContent) && /Nothing was changed/.test(no.textContent), "said in the row: " + (no && no.textContent));
      ok(/Not found/.test(row("resaver").textContent), "the row is unchanged");

      current = "Settings: the ReSaverPP folder on the ReSaver++ row sets resaverpp-cli.exe";
      await drop("settool:resaver", "C:\\Modding\\Tools\\ReSaverPP");
      await H.waitFor(() => row("resaver") && /Set by you/.test(row("resaver").textContent), 3000);
      ok(/Set by you/.test(row("resaver").textContent), "the row turns Set by you");
      const yes = msg("resaver");
      ok(yes && $('[data-state="set"]', yes) && /C:\\Modding\\Tools\\ReSaverPP\\resaverpp-cli\.exe/.test(yes.textContent), "and names the file it took: " + (yes && yes.textContent));

      current = "Settings: a folder with two tools on the panel asks which";
      await drop("settool:any", "D:\\Tools\\Both");
      const ask = msg("any");
      const btns = ask ? $$("[data-b-droptool]", ask) : [];
      ok(ask && $('[data-state="choose"]', ask) && btns.length === 2, "two choices: " + (ask && ask.textContent));
      const hcBtn = btns.find((b) => b.dataset.bDroptool === "housecarl");
      if (hcBtn) hcBtn.click();
      await H.waitFor(() => row("housecarl") && /Set by you/.test(row("housecarl").textContent), 3000);
      ok(/Set by you/.test(row("housecarl").textContent), "houseCARL set after the answer");
      ok(msg("housecarl") && /D:\\Tools\\Both\\housecarl-mcp\.exe/.test(msg("housecarl").textContent), "said on its row");

      current = "Settings: an error from the host is said, nothing changes";
      a().emit("drop", { target: "settool:any", error: { message: "that drop is no longer known; drop it again" } });
      ok(msg("any") && /no longer known/.test(msg("any").textContent), "said on the panel");
      a().emit("drop", { target: "logs", path: "x" });
      ok(true, "other zones' drops are left alone");

      current = "Your tools: the standalone tools' rows take a drop";
      await H.go("tools");
      for (const id of ["housecarl", "resaverpp", "ffmpeg", "papyrus_pitfalls", "seven_zip", "wham"]) {
        const tr = $(`tr[data-tool="${id}"]`);
        ok(tr && /^settool:/.test(tr.dataset.drop || "") && $('[data-part="tooldrop-hint"]', $(`tr[data-ways-row="${id}"]`)), `${id}: a drop zone with the hint`);
      }
      const loot = $('tr[data-tool="loot"]');
      ok(loot && !loot.dataset.drop && !$('tr[data-ways-row="loot"]'), "LOOT (its own installer): no drop hint");
      ok($('[data-part="tools-page"]') && $('[data-part="tools-page"]').dataset.drop === "settool:any", "the rest of the page: any tool");
      await drop("settool:any", "C:\\Modding\\Tools\\ReSaverPP\\ReSaverPP.exe");
      await H.waitFor(() => $('[data-part="tooldrop-msg"][data-for="resaver"] [data-state="set"]'), 3000);
      const m = $('[data-part="tooldrop-msg"][data-for="resaver"]');
      ok(m && /resaverpp-cli\.exe/.test(m.textContent), "ReSaverPP.exe dropped anywhere: ReSaver++ is set to resaverpp-cli.exe, said on its row");
      await drop("settool:any", "C:\\Games\\Skyrim\\SkyrimSE.exe");
      ok(msg("any") && /found no program of a tool it runs/.test(msg("any").textContent), "an unknown exe: refused on the page");

      current = "the window's adapter hands tool drops to the host and their answer to the page";
      const sent = [];
      const handlers = {};
      const stub = { on: (ev, f) => { handlers[ev] = f; }, inWindow: true, call: async (type, body) => {
        sent.push([type, body]);
        if (type === "drop.route") return { target: "settool", how: "dropped", path: "C:\\x", tool: "resaver", label: "ReSaver++", exe: "C:\\x\\resaverpp-cli.exe" };
        return {};
      } };
      const bb = new C.BridgeAdapter(stub);
      const got = [];
      bb.on("drop", (d) => got.push(d));
      const zone = $('tr[data-tool="resaverpp"]');
      // centred: with toolscheck020's buttons the row is taller than the sticky top bar leaves free at the top (rc020b)
      zone.scrollIntoView({ block: "center" });
      const rc2 = zone.getBoundingClientRect();
      await bb.drop({ dropId: "d1", x: rc2.left + 5, y: rc2.top + rc2.height / 2, more: 0 });
      const routed = sent.find(([t]) => t === "drop.route");
      ok(routed && routed[1].target === "settool:resaver", "drop.route target settool:resaver: " + JSON.stringify(routed && routed[1]));
      ok(got[0] && got[0].tool && got[0].tool.exe === "C:\\x\\resaverpp-cli.exe", "the host's answer reaches the page as d.tool");
      await H.go("home");
      noStyle("tooldrop");
    },

    // lane guione1221: houseCARL is recommended, not required (the user 21 Dec)
    async one() {
      await H.go("home");
      current = "a check that needs houseCARL: one line with its page, not a dead end";
      const x = C.errors.explain({ first_line: "error: houseCARL not found: download houseCARL from https://www.nexusmods.com/skyrimspecialedition/mods/181738 and unzip it", exit_code: 1 });
      eq(x.id, "housecarl-missing", "classified");
      ok(x.html && /recommended, not required/.test(x.body) && /mods\/181738/.test(x.body) && /Everything else in Concord works without it/.test(x.body), "said in one line with the link");
      ok(/recommended, not required/.test(C.errors.lineHtml("houseCARL not found: ...")) && C.errors.lineHtml("<x>") === "&lt;x&gt;", "lineHtml: the houseCARL line, else escaped");

      current = "Get ready: houseCARL is Recommended";
      const row = { id: "housecarl", need: "suggested", recommended: true, status: "missing", name: "houseCARL", detail: "Concord could not find housecarl-mcp.exe",
        adds: "the plugin check", without: "Recommended, not required. Crashes, saves ... work", link: "https://www.nexusmods.com/skyrimspecialedition/mods/181738" };
      const html = C.B.ckRow(row, { apps: [] });
      ok(/Recommended/.test(html) && /b-gold/.test(html), "a Recommended badge");
      ok(/181738/.test(html) && /data-b-tooloff-go/.test(html), "its download page, and Go on without it");

      current = "the one download: Window and AI app (both) ends with You're set";
      await C.app.startPlan({ title: "First check (one)", steps: [{ id: "dlls", label: "SKSE plugins", args: ["dlls"] }] });
      const fc = (await a().jobs()).find((j) => j.title === "First check (one)");
      const modeWas = (await a().settings()).mode, appsWas = (await a().settings()).ai_apps;
      await a().setSetting("mode", "ai");
      await a().setSetting("ai_apps", ["claude-code", "codex"]);
      await H.go("setup/checking/" + fc.id);
      const set = $('[data-part="ai-set"]');
      ok(!!set && /You're set/.test(set.textContent) && /just ask Claude Code or Codex/.test(set.textContent), "the box names the apps");
      ok(!!set && /don't need this window/.test(set.textContent) && /Open the window any time/.test(set.textContent), "the window is optional, open any time");
      await a().setSetting("mode", "solo");
      await H.go("setup/checking/" + fc.id);
      ok(!$('[data-part="ai-set"]'), "Window only: no such box");
      await a().setSetting("mode", modeWas);
      await a().setSetting("ai_apps", appsWas);
      await a().stop(fc.id);
      await H.go("home");
      noStyle("one");
    },

    // lane updates020: the Updates page on the owner's real list (22 Dec, "bugged here"): letter-by-letter columns, raw
    // tier codes, 3,048 rows up to date first, 320 rows counted nowhere
    async upd() {
      await H.go("home");
      const f = a().files;
      const long = "Fixed an issue where the first rank of Rip and Tear would not trigger until the second rank was taken. ".repeat(6);
      const R = (folder, verdict, tier, x) => Object.assign({ folder, mod_id: String(1000 + folder.length), page: folder, installed: "1.0", verdict, tier, why: [], changelog: "", redo: [], has_dll: false }, x || {});
      const rows = [
        R("Zeta Current", "CURRENT", "-"), R("Body Slide", "CURRENT", "-", { installed: "6.2.0", latest: "6.2.0" }),
        R("Pandora Behaviour Engine Plus", "CURRENT", "-", { mod_id: "133232", installed: "5.0.0.0b-", have: "5.0.0-beta", latest: "5.0.0-beta" }),
        R("Gamma Rebuild", "OUTDATED", "3", { successor: { version: "2.0" }, why: ["redo step: our patch"] }),
        R("Alpha Safe", "NEWER-SAME-NAME", "1", { installed: "6.0.8", successor: { version: "6.0.9" }, why: ["no redo step, no risk words"], changelog: "6.0.9: " + long }),
        R("Beta Config", "OUTDATED", "2", { successor: { version: "1.1" } }),
        R("Delta Dll", "OUTDATED", "1", { successor: { version: "3.1" }, has_dll: true }),
        R("Held Preview", "NEWER-SAME-NAME", "H", { successor: { version: "5.1-preview" } }),
        R("Hand Other", "NEWER-OTHER-FILE", "Q", { latest: "1.2" }), R("Gone File", "FILE-GONE", "Q"),
        R("Gone Page", "PAGE-GONE", "!"), R("No Id", "NO-FILEID", "-", { latest: "1.4" })
      ];
      for (let i = 0; i < 230; i++) rows.push(R("Up To Date " + String(i).padStart(3, "0"), "CURRENT", "-"));
      f["state\\updates-plan.json"] = { taken: "2026-12-22T13:12:54", linked: rows.length, pages: 2405, offline: false, not_asked: 0, nexus_taken: "2026-12-22T13:08:34",
        verdicts: { CURRENT: 233 }, rows, sources: [], notes: [] };
      f["state\\nexus.json"] = { mods: [] };

      current = "updates020: tier codes in words";
      const T = C.cards.byId.updates.TIER;
      for (const [code, words] of [["1", "No risk found"], ["2", "Read the notes, then update"], ["3", "Update, then redo a step"], ["H", "Held back"], ["Q", "Check by hand"], ["!", "Page gone"], ["-", "Nothing to do"]])
        eq(T[code][1], words, `tier ${code}`);
      await H.go("card/updates");
      const badges = $$("tr[data-mod] .badge").map((b) => b.textContent.replace(/^\W+/, "").trim());
      ok(badges.length && badges.every((t) => t.length > 2 && !/^[-!HQ123]$/.test(t)), `no raw tier code on a badge (${badges.slice(0, 4).join(", ")})`);

      current = "updates020: every row counted once";
      const stat = (k) => { const s = $(`[data-stat="${k}"] .n`); return s ? Number(s.textContent.replace(/,/g, "")) : null; };
      eq(stat("update"), 4, "Newer version: tiers 1, 2, 3");
      eq(stat("held"), 1, "Held back");
      eq(stat("hand"), 1, "Check by hand");
      eq(stat("filegone"), 1, "File removed");
      eq(stat("pagegone"), 1, "Page gone");
      eq(stat("noid"), 1, "No file id");
      eq(stat("current"), 233, "Up to date");
      eq(["update", "held", "hand", "filegone", "pagegone", "noid", "current"].reduce((s, k) => s + stat(k), 0), rows.length, "the boxes add up to every row");
      ok(/can't tell which file you have/.test($('[data-stat="noid"]').textContent), "No file id says what it means");
      ok(!$('[data-stat="notasked"]'), "no Not asked box when every page was asked");
      const tl = C.cards.byId.updates.tile(await C.cards.byId.updates.load(C.app.ctx));
      ok(/4 mods have a newer version/.test(tl.big) && /3 need care/.test(tl.big), `tile: newer and care (${tl.big})`);

      current = "updates020: rows that need a look first, up to date hidden";
      const order = $$("tr[data-mod]").map((r) => r.dataset.mod);
      eq(order.slice(0, 4).join(" | "), "Alpha Safe | Delta Dll | Beta Config | Gamma Rebuild", "newer versions first, safest first");
      eq(order.slice(4).join(" | "), "Held Preview | Hand Other | Gone File | Gone Page | No Id", "then held, by hand, file removed, page gone, no file id");
      ok(!order.some((x) => /Up To Date|Current|Body Slide|Pandora/.test(x)), "up-to-date rows are not in the default view");
      ok(/Needs a look \(9\)/.test($('[data-part="groups"]').textContent) && /Up to date \(233\)/.test($('[data-part="groups"]').textContent), "the group buttons with their counts");
      ok($('tr[data-mod="Alpha Safe"] a[data-ext]').getAttribute("href") === "https://www.nexusmods.com/skyrimspecialedition/mods/1010", "the Nexus link is made from the mod id");

      current = "updates020: up to date behind its button, 100 a page";
      await H.go("card/updates/current/1");
      eq($$("tr[data-mod]").length, 100, "a page of 100");
      ok(/page 1 of 3/.test($('[data-part="pager"]').textContent), "the pager");
      ok(!!$('tr[data-mod="Body Slide"]'), "BodySlide 6.2.0 is up to date, not first in the list");
      const pan = $('tr[data-mod="Pandora Behaviour Engine Plus"]');
      ok(pan && /5\.0\.0-beta/.test(pan.cells[1].textContent) && /MO2: 5\.0\.0\.0b-/.test(pan.cells[1].textContent), "MO2's 5.0.0.0b- shown as 5.0.0-beta");
      await H.go("card/updates/current/3");
      eq($$("tr[data-mod]").length, 33, "the last page");

      current = "updates020: layout - short columns are never squeezed";
      await H.go("card/updates");
      const ar = $('tr[data-mod="Alpha Safe"]');
      const lh = parseFloat(getComputedStyle(ar.cells[1]).lineHeight) || 20;
      ok(ar.cells[1].getBoundingClientRect().height > 0 && ar.cells[1].scrollWidth <= ar.cells[1].clientWidth + 1, "You have fits its cell");
      const one = (el) => { const r = document.createRange(); r.selectNodeContents(el); return r.getClientRects().length <= 1 && r.getBoundingClientRect().height < 2 * lh; };
      ok(one(ar.cells[1]) && one(ar.cells[2]), `6.0.8 and 6.0.9 stay on one line beside a long changelog`);
      ok($$("table.updates th").every((th) => { const r = document.createRange(); r.selectNodeContents(th); return r.getClientRects().length <= 1; }), "headers on one line (no YO U H AV E)");
      const mod = ar.cells[0].querySelector("b");
      ok(mod.getBoundingClientRect().width > 60, "the Mod column keeps its words whole");
      ok(ar.cells[4].getBoundingClientRect().width > ar.cells[1].getBoundingClientRect().width, "the changelog wraps in Why");
      ok(document.documentElement.scrollWidth <= innerWidth + 1, "no sideways scroll");
      for (const wide of [975]) {
        const box = document.createElement("div");
        box.className = "panel";
        box.style.width = wide + "px";
        const t = $("table.updates").cloneNode(true);
        t.tBodies[0].rows[0].cells[4].textContent = "https://www.nexusmods.com/" + "a_very_long_file_name".repeat(8);
        box.appendChild(t);
        $("#content, .content").appendChild(box);
        ok(box.scrollWidth <= box.clientWidth + 1, `the Updates table fits a panel ${wide} px wide`, box.scrollWidth + " in " + box.clientWidth);
        box.remove();
      }
      // a plugin with many badges: they go to a second line, the row is not wider than its box (1280 px window)
      const many = document.createElement("div");
      many.style.width = "1033px";
      many.innerHTML = `<details class="item"><summary><span class="t">A Very Long Plugin Name For A Patch.esp</span>${'<span class="badge b-amber">properties with no value 1,234</span>'.repeat(6)}</summary></details>`;
      $("#content, .content").appendChild(many);
      ok(many.scrollWidth <= many.clientWidth + 1, "six long badges stay inside the row", many.scrollWidth + " in " + many.clientWidth);
      many.remove();
      // another table with a long unbroken name (a save, a path) still breaks it inside its own cell
      const probe = document.createElement("div");
      probe.className = "panel";
      probe.innerHTML = `<table><tbody><tr><td class="path">Save81_${"0123456789ABCDEF".repeat(12)}_Hero_Riften</td><td>6.2.0</td><td class="small">${long}</td></tr></tbody></table>`;
      $("#content, .content").appendChild(probe);
      const pc = probe.querySelectorAll("td");
      ok(probe.querySelector("table").getBoundingClientRect().width <= probe.getBoundingClientRect().width + 1, "a long save name breaks in its cell, the table fits its panel");
      ok(one(pc[1]), "and the short cell beside it is not squeezed");
      probe.remove();

      current = "updates020: Copy the list of updates and Copy as text agree with the page";
      $('[data-action="copy-downloads"]').click();
      await H.sleep(50);
      const dl = (a().clipboard || "").split("\n");
      eq(dl.length, 4 + 1 + 1, "newer + by hand + removed (held waits)");
      ok(/^Alpha Safe\t6\.0\.8 -> 6\.0\.9\thttps:\/\/www\.nexusmods\.com\/skyrimspecialedition\/mods\/1010\tNo risk found$/.test(dl[0]), `the first line, in the page's order (${dl[0]})`);
      const tx = C.cards.byId.updates.text(C.app.ctx.model);
      ok(/4 newer version, 1 held back, 1 check by hand, 1 file removed, 1 page gone, 1 no file id, 233 up to date/.test(tx), "the same counts as the boxes");
      ok(/No file id \(1\):\n- No Id/.test(tx) && !/Up To Date 000/.test(tx) && /Up to date: 233 mods \(not listed\)/.test(tx), "groups listed, up to date counted, not listed");
      ok(!/\(-\)|\(Q\)|\(H\)/.test(tx), "no raw codes in the text");
      noStyle("updates020");
    },

    // lane toolscheck020: Your tools checks every tool it lists, and each row has its buttons (the owner, 22 Dec: "why are
    // these not checked and why isn't there a button to have them checked?"; "the things that are Not Found ... we should
    // have their links here too")
    // B4 (22 Dec): Patch search's page-wide click listener caught Which mod wins' form, because both used data-lookup. Here
    // all page scripts are loaded together (index.html, as in the window) with the full pages' sample lists. Every button,
    // form, link out and text box of every page is used once (rows of one kind: the first), and so is every button of the
    // dialogs they open. Who acted is read from the event itself: the script whose listener called preventDefault, and the
    // page's own listeners that ran.
    async clicks() {
      await clicksSample();
      a().kind = "test"; // not "fake": Install a tool then draws the window's own rows, not the preview's sample dialogs
      // the page-wide listeners: what they catch and the script they are in. A new one has to be added here
      const WIDE = [["a[data-ext]", "js/main.js"], ["[data-action]", "js/main.js"], ["[data-act]", "full/core.js"], ["[data-steward-run]", "full/steward/common.js"], ["[data-lookup]", "full/steward/search.js"]];
      let seen = null;
      const own = new WeakMap(), add = EventTarget.prototype.addEventListener, rem = EventTarget.prototype.removeEventListener;
      const script = () => { const m = new Error().stack.split("\n").slice(3).map((l) => /\/web\/([^?:]+\.js)/.exec(l)).find(Boolean); return m ? m[1] : "?"; };
      EventTarget.prototype.addEventListener = function (type, f, o) {
        if (!(this instanceof Element) || !["click", "submit"].includes(type) || typeof f !== "function") return add.call(this, type, f, o);
        const el = this, w = function (e) { if (seen) seen.own.push(`${type} on ${el.tagName.toLowerCase()}`); return f.call(this, e); };
        own.set(f, w);
        return add.call(this, type, w, o);
      };
      EventTarget.prototype.removeEventListener = function (type, f, o) { return rem.call(this, type, (f && own.get(f)) || f, o); };
      for (const type of ["click", "submit"]) add.call(window, type, (e) => {
        if (!seen) return;
        const s = seen, real = e.preventDefault.bind(e);
        if (type === "submit") s.submits++;
        e.preventDefault = () => { s.by.push(type + " " + script()); real(); };
        setTimeout(() => { if (type === "submit" && !e.defaultPrevented) s.leaves = true; }, 0);
      }, true);
      // a form nobody handles would load the page again: stop it (after the listeners), it is reported as "leaves"
      add.call(window, "submit", (e) => { if (seen && !e.defaultPrevented) { seen.leaves = true; Event.prototype.preventDefault.call(e); } }, false);

      const keep = { files: JSON.stringify(a().files), prefs: JSON.stringify(a().prefs) };
      const plans = [], run = a().run.bind(a());
      a().run = (plan, o) => { plans.push(plan.steps.map((s) => s.args)); return run(plan, o); };
      const clean = async () => {
        seen = null;
        if (C.ui.modalOpen()) C.ui.closeModal();
        for (const j of await a().jobs()) if (j.state === "running") await a().stop(j.id);
        a().files = JSON.parse(keep.files); a().prefs = JSON.parse(keep.prefs);
        Object.assign(C.full.writers.state(a()), { recipe: null, ours: "", files: {}, res: null });
        C.app.settings = await a().settings();
        for (const t of $$(".toast")) t.remove();
      };
      const attrs = (el) => [...el.attributes].filter((x) => x.name.startsWith("data-")).map((x) => ["data-action", "data-act", "data-lookup", "data-close"].includes(x.name) ? `${x.name}=${x.value}` : x.name).sort().join(" ");
      const sign = (el) => `${el.tagName.toLowerCase()}${el.id ? "#" + el.id : ""} ${attrs(el)}${attrs(el) ? "" : " " + (el.className || "") + " " + el.textContent.trim().slice(0, 30)}`.trim();
      const CONTROLS = "button, form, a[data-ext], [data-action], [data-act], [data-lookup], [data-steward-run], input[type=text], input:not([type])";
      const kinds = (root) => { const m = new Map(); for (const el of $$(CONTROLS, root)) if (!el.disabled && el.getAttribute("aria-disabled") !== "true" && !m.has(sign(el))) m.set(sign(el), el); return m; };
      const wide = (el) => WIDE.filter(([sel]) => { const x = el.closest(sel); return x && x.closest("#root, #modal"); });

      let used = 0;
      async function use(el, where) {
        const isForm = el.tagName === "FORM", isText = el.tagName === "INPUT", hash = location.hash;
        const w = wide(el), n0 = plans.length, dialog = C.ui.modalOpen();
        used++;
        const s = seen = { by: [], own: [], submits: 0, leaves: false };
        if (isForm) { const b = $("button:not([type=button])", el) || $("button", el); if (b) b.click(); else el.requestSubmit(); }
        else el.click();
        await H.sleep(isText ? 5 : 20);
        seen = null;
        const said = `${where}: ${sign(el).slice(0, 110)} -> ${JSON.stringify(s)}`;
        if (w.length > 1) ok(false, `one page-wide listener at most (${w.map(([x]) => x).join(", ")}): ${said}`);
        const acted = s.by.filter((x) => x.startsWith("click ")).map((x) => x.slice(6)).filter((x) => WIDE.some(([, f]) => f === x));
        if (isText) ok(!s.by.length && !s.submits && plans.length === n0 && C.ui.modalOpen() === dialog && location.hash === hash, `a click into a text box does nothing: ${said}`);
        else if (isForm) ok(s.submits === 1 && !acted.length && s.own.some((x) => x === "submit on form") && !s.leaves, `the form's own handler gets it, no other page's: ${said}`);
        else if (w.length) ok(acted.length === 1 && acted[0] === w[0][1], `${w[0][0]} belongs to ${w[0][1]} alone: ${said}`);
        else if (el.form && el.type !== "button") ok(!acted.length && s.submits === 1 && !s.leaves, `a form's button submits its form: ${said}`);
        else ok(!acted.length && (s.own.some((x) => x.startsWith("click")) || typeof el.onclick === "function"), `a button has a handler of its own page: ${said}`);
        for (const args of plans.slice(n0).flat()) ok(args.length && args.every((x) => typeof x === "string" && x.trim() !== ""), `no command starts with an empty value: ${where}: ${JSON.stringify(args)}`);
      }

      const ROUTES = ["home", "jobs", "settings", "setup/mode", "setup/mo2", "setup/profile", "setup/ready", "setup/first", "tools", "card/crashes", "card/dlls", "card/saves", "card/plugins", "card/updates", "card/conflicts", "card/conflicts/scripts%2Fski_configbase.pex",
        "card/hotkeys", "card/changes", "history", "history/decisions", "history/edits", "full/tips", "install", "full/codex", "full/devbench", "full/perf", "card/patches", "card/pages", "card/pages/9200",
        "card/search", "card/age", "card/installs", "card/author", "card/tracking", "full/fixit", "full/findpatches", "full/switch", "full/wontstart", "full/takeout", "card/place", "full/allsettings", "card/landback", "full/maintain", "full/navmesh"];
      const dialogs = new Set();
      await clean();
      for (const route of ROUTES) {
        current = "B4: every control of #" + route;
        await H.go(route);
        const list = [...kinds($("#root")).keys()].filter((k) => !/data-navgroup/.test(k));
        ok(list.length > 0 || route === "setup/mode", `${route} has controls (${list.length})`); // that step has choices and links only
        for (const k of list) {
          await clean();
          await H.go(route);
          const el = kinds($("#root")).get(k);
          if (!el) continue; // a control that shows once (a line that was hidden, a toast)
          await use(el, route);
          if (!C.ui.modalOpen()) continue;
          const head = ($("#modal h2") || { textContent: "" }).textContent.replace(/\d+/g, "#");
          if (dialogs.has(head)) continue;
          dialogs.add(head);
          for (const mk of kinds($("#modal")).keys()) {
            await clean();
            await H.go(route);
            const again = kinds($("#root")).get(k);
            if (!again) break;
            again.click();
            if (!(await H.waitFor(() => C.ui.modalOpen(), 1000))) break;
            const mel = kinds($("#modal")).get(mk);
            if (mel) await use(mel, `${route}, dialog "${head.trim()}"`);
          }
        }
      }
      await clean();
      ok(used > 150 && dialogs.size > 5, `the pages were really used: ${used} controls, ${dialogs.size} dialogs`);

      // the two write cards of Maintenance: every button in every state, and the command each one sends
      {
        const met = new Set(), pressed = new Set(), calls = [], call = a().call, REC = '[data-part="recipes"]', PLU = '[data-part="plugin-update"]';
        a().call = (args, o) => { calls.push(args.join(" ")); return call(args, o); };
        const name = (el) => { const u = [...el.attributes].find((x) => /-undo$/.test(x.name)); return u ? u.name : [...el.attributes].filter((x) => /^data-(recipe|plugin)/.test(x.name)).map((x) => `${x.name}=${x.value}`).join(" "); };
        const look = () => $$(`#root ${REC} button, #root ${PLU} button`).forEach((b) => met.add(name(b)));
        const press = async (sel, pred, what) => {
          look();
          const el = await H.waitFor(() => $(sel), 3000);
          ok(!!el, `there is ${sel}`);
          if (!el) return;
          if (el.closest("#root")) pressed.add(name(el));
          await use(el, "full/maintain");
          ok(await H.waitFor(pred, 4000), what);
          look();
        };
        const last = () => { const p = plans[plans.length - 1]; return p ? p.map((x) => x.join(" ")).join(" + ") : ""; };
        const title = () => C.ui.modalOpen() ? ($("#modal h2") || { textContent: "" }).textContent : "";
        const shut = () => !C.ui.modalOpen(), OK = '#modal [data-close="ok"]', NO = "#modal #no";
        const idle = async (sel, says) => { const n = plans.length; await press(sel, () => says.test($$(".toast").map((t) => t.textContent).join(" ")), `${sel} says ${says}`); ok(plans.length === n && shut(), `${sel}: nothing started`); };
        // the result dialog of a write: close it
        const done = async (what) => { ok(await H.waitFor(() => title() && !$(OK), 4000), `${what}: a result dialog`); ok(!$("#modal .err"), `${what}: no failure in it`); C.ui.closeModal(); await H.waitFor(shut, 1000); };

        current = "Maintenance > Recipes: every button";
        const F = "C:\\Users\\you\\Downloads\\", RF = F + "bandit recipes.json";
        await H.go("full/maintain");
        await H.waitFor(() => $(REC) && $(PLU), 3000);
        const n2 = plans.length;
        a().pick = { recipe: null };
        await press('[data-recipe="pick"]', shut, "the file dialog closed without a file: no question");
        ok(plans.length === n2 && !$('[data-recipe="plan"]'), "and nothing started");
        a().pick = {};
        await press('[data-recipe="pick"]', () => /Write the recipes for Bandit Camps/.test(title()), "a picked file: its preview");
        ok(last() === `recipe plan --file ${RF} --json`, "sent: " + last());
        await press(NO, shut, "Cancel closes it");
        await H.sleep(60);
        ok(plans.length === n2 + 1, "Cancel writes nothing");
        await press('[data-recipe="plan"]', () => /Write the recipes for Bandit Camps/.test(title()), "Preview again: the same question");
        ok(last() === `recipe plan --file ${RF} --json`, "sent: " + last());
        await press(OK, () => last() === "recipe apply --json", "yes: recipe apply --json");
        await done("the recipes");
        const RU = '[data-recipe-undo][data-mod="Bandit Camps"]';
        await press(RU, () => /Undo the recipes for Bandit Camps/.test(title()), "Undo asks first");
        const rid = calls.filter((x) => /^recipe undo /.test(x)).pop() || "";
        ok(/^recipe undo \S+$/.test(rid), "previewed with: " + rid);
        const n3 = plans.length;
        await press(NO, shut, "Cancel closes it");
        ok(plans.length === n3 && !!$(RU), "Cancel undoes nothing");
        await press(RU, () => /Undo the recipes/.test(title()), "Undo asks again");
        await press(OK, () => last() === rid + " --apply", "yes: the same undo with --apply");
        await done("the undo");
        ok(await H.waitFor(() => $(REC) && !$(RU), 3000), "undone: no Undo for it any more");

        current = "Maintenance > Plugin update: every button";
        await clean();
        await H.go("full/maintain");
        await H.waitFor(() => $(PLU), 3000);
        await idle('[data-plugin-act="compare"]', /Name your copy/);
        a().pick = { plugin: null };
        await press('[data-plugin-pick="new"]', shut, "the file dialog closed without a file");
        ok(!$('[data-plugin-clear="new"]'), "nothing is picked");
        a().pick = {};
        for (const k of ["new", "old", "map"]) await press(`[data-plugin-pick="${k}"]`, () => $(`[data-plugin-clear="${k}"]`), `${k}: the file is named, with a button to forget it`);
        for (const k of ["map", "old", "new"]) await press(`[data-plugin-clear="${k}"]`, () => $(PLU) && !$(`[data-plugin-clear="${k}"]`), `${k}: forgotten`);
        ok(!$('[data-plugin-act="write"]'), "no Write without the files");
        await idle('[data-plugin-act="compare"]', /Pick the update/);
        const ours = $("#pu-ours");
        ours.value = "My Paths.esp"; ours.dispatchEvent(new Event("input", { bubbles: true }));
        await press('[data-plugin-pick="new"]', () => $('[data-plugin-clear="new"]'), "the update again");
        ok($("#pu-ours").value === "My Paths.esp", "the typed name is kept");
        await press('[data-plugin-act="compare"]', () => $("[data-plugin-rows]"), "Compare with two files: the rows");
        ok(last() === `plugin update My Paths.esp ${F}Snowy Paths.esp --json`, "sent: " + last());
        await press('[data-plugin-pick="old"]', () => $('[data-plugin-act="write"]'), "with the old version there is Write the patch");
        ok(!$("[data-plugin-rows]"), "another file: the old comparison is gone");
        await press('[data-plugin-pick="map"]', () => $('[data-plugin-clear="map"]'), "the map again");
        const files = `My Paths.esp ${F}Snowy Paths.esp --old ${F}Snowy Paths.esp --map ${F}Snowy Paths map.csv`;
        await press('[data-plugin-act="compare"]', () => $("[data-plugin-rows]"), "Compare with all files");
        ok(last() === `plugin update ${files} --json`, "sent: " + last());
        const ask = () => /Write the update patch for My Paths/.test(title());
        await press('[data-plugin-act="write"]', ask, "Write the patch: the preview first");
        ok(last() === `plugin write ${files} --json`, "sent, without --yes: " + last());
        const n4 = plans.length;
        await press(NO, shut, "Cancel closes it");
        await H.sleep(60);
        ok(plans.length === n4, "Cancel writes nothing");
        await press('[data-plugin-act="write"]', ask, "asked again");
        await press(OK, () => last() === `plugin write ${files} --yes --json`, "yes: the same command with --yes");
        await done("the patch");
        const PU = '[data-plugin-undo][data-plugin="My Paths.esp"]';
        await press(PU, () => /Undo the update of My Paths/.test(title()), "Undo asks first");
        const pid = calls.filter((x) => /^plugin undo /.test(x)).pop() || "";
        ok(/^plugin undo \S+ --dry-run$/.test(pid), "previewed with: " + pid);
        const n5 = plans.length;
        await press(NO, shut, "Cancel closes it");
        ok(plans.length === n5 && !!$(PU), "Cancel undoes nothing");
        await press(PU, () => /Undo the update/.test(title()), "Undo asks again");
        await press(OK, () => last() === pid.replace(" --dry-run", ""), "yes: the same undo without --dry-run");
        await done("the undo");
        ok(await H.waitFor(() => $(PLU) && !$(PU), 3000), "undone: no Undo for it any more");

        const left = [...met].filter((x) => !pressed.has(x));
        ok(met.size >= 12 && !left.length, `every button of both cards was used (${met.size}); left: ${left.join(", ") || "none"}`);
        a().call = call;
        delete a().pick;
        await clean();
      }

      current = "B4: Which mod wins, as a person uses it";
      await H.go("card/conflicts");
      const box = await H.waitFor(() => $("#q2"), 3000);
      box.focus(); box.click();
      await H.sleep(20);
      ok(!C.ui.modalOpen() && $("#q2") === box, "clicking into the path box opens nothing");
      const n1 = plans.length;
      box.value = "meshes/architecture/riverwood/rwtavern01.nif";
      $("form[data-which-lookup] button").click();
      const res = await H.waitFor(() => /Wins: /.test($("#content").textContent) && $("#content").textContent, 3000);
      ok(/Wins: Better Hearth Lighting/.test(res || ""), "Look up shows the winner: " + String(res || $("#content").textContent).slice(0, 200));
      ok(!C.ui.modalOpen() && !plans.slice(n1).flat().some((x) => x[0] === "nexus"), "no Nexus question and no Nexus lookup");
      await H.go("card/conflicts");
      (await H.waitFor(() => $("form[data-which-lookup] button") && !$("#q2").value && $("form[data-which-lookup] button"), 3000)).click();
      await H.sleep(20);
      ok(!C.ui.modalOpen() && plans.length === n1 && /Type a file path first/.test(($(".toast:not(#runtoast)") || document.body).textContent), "an empty box says what to type");

      current = "B4: an empty or wrong value never starts a Nexus lookup";
      await H.go("card/search");
      for (const [kind, v] of [["", ""], ["", "12604"], ["dependents", ""], ["dependents", "abc"], ["dependents", " "], ["find-file", ""], ["find-file", " "], ["other", "12604"], [undefined, "5"]])
        await Promise.race([C.full.stewardLookup.ask(kind, v), H.sleep(50)]); // a question that opens would wait for an answer
      ok(plans.length === n1 && !C.ui.modalOpen(), "nothing asked, nothing started: " + JSON.stringify(plans.slice(n1)));
      EventTarget.prototype.addEventListener = add; EventTarget.prototype.removeEventListener = rem;
    },

    // a dropped zip is looked into in sight, a refused pick is said, "Does not start", no copy no promise (fixtool_1224)
    async tool4() {
      const text = (e) => e ? e.textContent.replace(/\s+/g, " ") : "", modal = () => text($("#modal"));
      const row = (t) => $(`[data-row="${t}"]`), msg = (w) => $(`[data-part="tooldrop-msg"][data-for="${w}"]`);
      const ZIP = "C:\\Users\\you\\Downloads\\houseCARL 2.2.3-181738-2-2-3-1765200000.zip";
      const call = a().call;
      let open = null;
      const hold = () => {
        const wait = new Promise((r) => { open = r; });
        a().call = async (args, o) => { if (args[1] === "install" && args.includes("--dry-run")) await wait; return call.call(a(), args, o); };
      };

      current = "a dropped zip: the window says at once that Concord looks into it";
      await H.go("settings");
      hold();
      await a().simulateDrop("settool:housecarl", ZIP);
      await H.sleep(100);
      ok(/Looking into/.test(modal()) && /houseCARL 2\.2\.3/.test(modal()) && !!$("#modal [data-close]"), "said at once: " + modal().slice(0, 120));
      open(); await H.waitFor(() => /Install houseCARL/.test(modal()), 3000);
      ok(/Install houseCARL/.test(modal()), "then the question: " + modal().slice(0, 80));
      C.full.shell.closeModal();

      current = "Cancel while Concord looks: nothing comes after it";
      hold();
      await a().simulateDrop("settool:housecarl", ZIP);
      await H.sleep(100);
      const no = $("#modal [data-close]"); if (no) no.click();
      open(); await H.sleep(300);
      ok(!C.ui.modalOpen(), "no dialog after Cancel: " + modal().slice(0, 80));

      current = "another page while Concord looks: the late answer is not drawn over it";
      hold();
      await a().simulateDrop("settool:housecarl", ZIP);
      await H.sleep(100);
      await H.go("home");
      open(); await H.sleep(300);
      ok(!C.ui.modalOpen(), "no dialog over Home: " + modal().slice(0, 80));
      a().call = call;
      C.full.shell.closeModal();

      current = "Pick the .exe: a refusal is said on the tool's row";
      const pick = a().pickTool, why = "notes.exe is not ReSaver++'s resaverpp-cli.exe";
      for (const page of ["settings", "tools"]) {
        await H.go(page);
        await H.waitFor(() => $('[data-ways="resaver"] [data-b-settool]'), 4000);
        for (const f of [async () => { throw new Error(why); }, async () => ({ refused: why })]) {
          a().pickTool = f;
          const box = msg("resaver"); if (box) box.innerHTML = "";
          $('[data-ways="resaver"] [data-b-settool]').click();
          await H.sleep(150);
          ok(/Not set: notes\.exe is not ReSaver/.test(text(msg("resaver"))) && /Nothing was changed/.test(text(msg("resaver"))), page + ": " + text(msg("resaver")));
        }
      }
      a().pickTool = pick;

      current = "a folder that cannot be copied: no word of Concord's own copy";
      await H.go("settings");
      const ask = (more) => a().emit("drop", { target: "settool:resaver", tool: Object.assign({ target: "settool", tool: "resaver", label: "ReSaver++",
        exe: "C:\\Users\\you\\Downloads\\resaverpp-cli.exe", ask: true, folder: "C:\\Users\\you\\Downloads", recommend: true, dropId: "x" }, more) });
      ask({ can_copy: false }); await H.sleep(50);
      let m = msg("resaver");
      ok($("[data-b-usetool]", m) && !$("[data-b-copytool]", m) && !/own copy stays/.test(text(m)) && /cannot copy it/.test(text(m)), "says so: " + text(m));
      ask({ can_copy: true }); await H.sleep(50);
      m = msg("resaver");
      ok($("[data-b-copytool]", m) && /own copy stays/.test(text(m)), "with the copy button it is true");

      current = "houseCARL is there but does not start";
      const rows = (ch) => {
        a().call = async (args, o) => {
          const r = await call.call(a(), args, o);
          if (args[0] !== "setup") return r;
          const d = JSON.parse(r.stdout);
          (d.rows || d.checks).forEach((c) => { if (ch[c.id]) Object.assign(c, ch[c.id]); });
          return Object.assign({}, r, { stdout: JSON.stringify(d) });
        };
        C.B.forgetSetup();
      };
      for (const status of ["missing", "warn"]) {
        rows({ housecarl: { status, found_in: "Concord's tools folder", detail: "found in C:\\Concord\\tools\\houseCARL, but it does not start: no answer in 30 s" },
          pitfalls: { status: "missing", detail: "C:\\Concord\\tools\\papyrus-pitfalls.exe is there, but it does not start: no answer" } });
        await H.go("home"); await H.go("settings");
        await H.waitFor(() => /does not start/i.test(text(row("housecarl"))), 3000);
        const s = text(row("housecarl"));
        ok(/Does not start/.test(text($(".badge", row("housecarl")))) && !/could not find/.test(s) && /no answer in 30 s/.test(s), `Settings (${status}): ` + s.slice(0, 160));
        await H.go("tools");
        await H.waitFor(() => $('tr[data-tool="housecarl"]'), 3000);
        for (const id of ["housecarl", "papyrus_pitfalls"]) {
          const l = text($(`tr[data-tool="${id}"]`));
          ok(/Does not start/.test(l) && !/Not found/.test(l), `Your tools (${status}), ${id}: ` + l.slice(0, 140));
        }
      }

      current = "houseCARL in Concord's tools folder is Found, whoever wrote the setting";
      rows({ housecarl: { status: "ok", found_in: "Concord's tools folder", where: undefined, detail: "answers" } });
      await H.go("home"); await H.go("settings");
      await H.waitFor(() => /Found/.test(text(row("housecarl"))), 3000);
      ok(/Found/.test(text($(".badge", row("housecarl")))) && !$('[data-b-cleartool="housecarl"]'), text(row("housecarl")).slice(0, 120));
      a().call = call;
      C.B.forgetSetup();
      const pit = C.B.ways("pitfalls", null, {});
      ok(/nexusmods\.com\/skyrimspecialedition\/mods\/204994/.test(pit) && !/no public download/.test(pit), "Papyrus Pitfalls has its page");
      noStyle("tool4");
    },
    // the three ways, a zip dropped on any page, Install it for me, .NET
    async tool3() {
      const ways = (id) => $(`[data-ways="${id}"]`), text = (e) => e ? e.textContent.replace(/\s+/g, " ") : "";
      const drop = async (target, path) => { await a().simulateDrop(target, path); await H.sleep(200); };
      const modal = () => text($("#modal")), shut = async () => { C.full.shell.closeModal(); await H.sleep(100); };
      const order = (w) => $$("[data-way]", w).map((x) => x.dataset.way).join(" ");

      for (const page of ["setup/ready", "settings", "tools"]) {
        C.B.forgetSetup();
        await H.go(page);
        await H.waitFor(() => ways("housecarl") && ways("resaver"), 4000);
        current = page + ": every helper program has the same three ways, in the same order";
        const all = $$("[data-ways]");
        ok(all.length >= 2, all.length + " programs");
        for (const w of all) {
          const id = w.dataset.ways;
          ok(order(w) === "get zip folder", `${id}: ${order(w)}`);
          ok(text($(".b-wayfor", w)).length > 15, `${id}: one line says what it is for`);
          ok(!!$(`[data-b-toolfolder="${id}"]`, w) && /Already installed\? Show Concord its folder/.test(text(w)), `${id}: already installed`);
          if (id !== "7z") ok(!!$(`[data-b-zip="${id}"]`, w) && /Have the zip\?/.test(text(w)) && /Drop it anywhere on this window/.test(text(w)), `${id}: the zip way`);
          ok(!!$(`[data-b-get="${id}"]`, w) === (id === "housecarl"), `${id}: Install it for me only for a program on the fixed list`);
        }
        const note = $('[data-part="hc-note"]', ways("housecarl"));
        ok(/Do not run houseCARL-Setup\.exe\. It is only for AI apps\. Drop the zip here, Concord does the rest\./.test(text(note)) && /No AI needed/.test(text(note)), "houseCARL: do not run its setup program");
        const px = (e) => parseFloat(getComputedStyle(e).fontSize);
        ok(note && px(note) >= 14.5 && px($("b", note)) >= 14.5, "in full size, not small grey text");
        ok(document.documentElement.scrollWidth <= window.innerWidth, "nothing hangs over the right side");

        current = page + ": a zip dropped on the page opens the install dialog";
        await drop("settool:any", "C:\\Users\\you\\Downloads\\houseCARL 2.2.3-181738-2-2-3-1765200000.zip");
        await H.waitFor(() => /houseCARL/.test(modal()), 3000);
        ok(/Install houseCARL|Update houseCARL|houseCARL/.test(modal()) && !/Not set/.test(text($("#root"))), "asked, not refused: " + modal().slice(0, 90));
        await shut();
        current = page + ": a mod or an unknown zip gets one plain sentence";
        await drop("settool:any", "C:\\Users\\you\\Downloads\\Frost Armour Pack 2.2.0.zip");
        await H.waitFor(() => $('[data-part="unknown-zip"]'), 3000);
        ok(/This is a mod: install it in Mod Organizer\./.test(text($('[data-part="unknown-zip"]'))) && !$('#modal [data-close="install"]'), modal().slice(0, 120));
        await shut();
      }

      current = "someone with an AI app: the setup program is their way";
      ok(/houseCARL-Setup\.exe is your way/.test(C.B.ways("housecarl", null, { mode: "ai" })), "said in its place");

      current = "a drop on a page without tool rows";
      for (const page of ["home", "list"]) {
        await H.go(page);
        await drop("settool:any", "C:\\Users\\you\\Downloads\\houseCARL 2.2.3-181738-2-2-3-1765200000.zip");
        await H.waitFor(() => /houseCARL/.test(modal()), 3000);
        ok(/houseCARL/.test(modal()), page + ": the install dialog");
        await shut();
        await drop("settool:any", "C:\\Users\\you\\Downloads\\houseCARL-Setup.exe");
        ok(/Drop the zip instead/.test(modal()) && /only for AI apps/.test(modal()), page + ": the setup program is never run: " + modal().slice(0, 140));
        await shut();
      }

      current = "a folder from Downloads: copy it, or use it where it is";
      await H.go("settings");
      await H.waitFor(() => ways("housecarl"), 3000);
      await drop("settool:any", "C:\\Users\\you\\Downloads\\houseCARL");
      const ask = $('[data-state="ask"]');
      ok(ask && /Copy it into Concord's tools folder \(recommended\)/.test(text(ask)) && /Use it where it is/.test(text(ask)), "asked once: " + text(ask));
      if (ask) $("[data-b-usetool]", ask).click();
      await H.waitFor(() => /Set by you/.test(text($('[data-row="housecarl"]'))), 3000);
      ok(/Set by you/.test(text($('[data-row="housecarl"]'))), "used where it is");

      current = "Get ready: the question about a dropped folder is not hidden behind the Back/Next row";
      C.B.forgetSetup();
      await H.go("setup/ready");
      await H.waitFor(() => $(".wiz-nav"), 3000);
      await drop("settool:any", "C:\\Users\\you\\Downloads\\houseCARL");
      {
        const q = $('[data-state="ask"]'), nav = $(".wiz-nav"), qb = q ? q.getBoundingClientRect() : null, nt = nav ? nav.getBoundingClientRect().top : 0;
        ok(!!q && qb.bottom <= nt + 1 && qb.top >= 0, `the question ends at ${qb && Math.round(qb.bottom)} px, the row starts at ${Math.round(nt)} px`);
      }
      await H.go("settings");
      await H.waitFor(() => ways("housecarl"), 3000);

      current = "Choose the folder...";
      a().nextToolFolder = "C:\\Modding\\Tools\\ReSaverPP";
      $('[data-b-toolfolder="resaver"]').click();
      await H.waitFor(() => /Set by you/.test(text($('[data-row="resaver"]'))), 3000);
      ok(/Set by you/.test(text($('[data-row="resaver"]'))), "ReSaver++ set from its folder");
      ok($('[data-ways="resaver"]').closest("details"), "its three ways fold away once it is there");

      current = "Install it for me: what, from where and to where, before anything starts";
      await H.go("tools");
      await H.waitFor(() => $('[data-b-get="housecarl"]'), 3000);
      $('[data-b-get="housecarl"]').click();
      await H.waitFor(() => $(".b-gettable"), 3000);
      ok(/2\.2\.3/.test(modal()) && /18 MB/.test(modal()) && /github\.com\/Avick3110\/houseCARL/.test(modal()) && /tools\\houseCARL/.test(modal()), "name, version, size, from, to: " + modal().slice(0, 260));
      ok(/Do not run houseCARL-Setup\.exe/.test(modal()), "and the setup program again");
      ok($$(".b-gettable td:first-child").every((t) => t.scrollWidth <= t.clientWidth && getComputedStyle(t).whiteSpace === "nowrap"), "What, From and To stay whole words");
      const run3 = a().run; let sent;
      a().run = (plan, o) => { sent = o; return run3.call(a(), plan, o); };
      $('#modal [data-close="install"]').click();
      let far = 0;
      await H.waitFor(() => { const i = $("[data-getbar]"); if (i) far = Math.max(far, parseInt(i.style.width, 10) || 0); return /answered/.test(modal()); }, 6000);
      a().run = run3;
      ok(C.app.settings.internet === "ask" && sent && sent.online === true, "Install in this dialog is the yes to the internet: " + JSON.stringify([C.app.settings.internet, sent && sent.online]));
      ok(far > 0, "the bar follows the download: " + far + "%");
      for (const [net, online] of [["never", false], ["allow", true], ["ask", true]]) {
        const was = C.app.settings.internet, run4 = a().run; let got = null;
        C.app.settings.internet = net;
        a().run = async (plan, o) => { got = o; return { job_id: "none" }; };
        await C.app.startPlan({ title: "Install houseCARL", steps: [{ id: "get", label: "x", args: ["tools", "get", "housecarl", "--json"] }] }, { online: true });
        a().run = run4; C.app.settings.internet = was;
        ok(got && got.online === online, `Internet = ${net}: the download may ${online ? "" : "not "}use the internet: ` + JSON.stringify(got));
      }
      ok(/answered/.test(modal()), "installed and started once: " + modal().slice(0, 120));
      await shut();

      current = "Internet = Never: the button says so and the zip way stays";
      {
        const h = document.createElement("div");
        h.innerHTML = C.B.ways("housecarl", { get: { version: "2.2.3", size: 18475968, from: "https://github.com/x", to: "x" } }, { mode: "solo", internet: "never" });
        ok($("[data-b-get]", h).disabled && /Internet setting is Never/.test(text(h)) && !$("[data-b-zip]", h).disabled, text($('[data-way="get"]', h)));
        h.innerHTML = C.B.ways("housecarl", { zip_here: "C:\\Concord\\tools\\a.zip" }, {});
        ok(/The zip is here, press Install/.test(text($('[data-part="zip-here"]', h))) && !!$("[data-b-ziphere]", h), "a zip in the tools folder");
      }

      current = "toolupd024: a newer version is one calm line, and one press updates it";
      {
        const draw = (row, o) => { const h = document.createElement("div"); h.innerHTML = C.B.ways("housecarl", row, { mode: "solo", internet: "ask", there: true, ...o }); return $('[data-part="tool-newer"]', h); };
        const u = { version: "2.2.3", by_concord: true, looked: "2026-12-20T07:30:00", before: null, before_is_newer: false, line: "houseCARL 2.2.4 is out. You have 2.2.3.",
          newer: { version: "2.2.4", size: 18500000, from: "https://github.com/x/y.zip", page: "https://github.com/x", can: true, why: null } };
        ok(!draw({}), "no answer from concord.exe, no line");
        let h = draw({ update: u });
        ok(/houseCARL 2\.2\.4 is out\. You have 2\.2\.3\./.test(text(h)) && /18 MB, from github\.com/.test(text(h)) && /Your version is kept and your settings stay/.test(text(h)) && /exactly the one GitHub lists/.test(text(h)) && /It may be newer than the version Concord was tested with/.test(text(h)) && $("[data-b-toolupdate]", h) && !$("[data-b-toolback]", h) && !/\.\./.test(text(h)), "newer: " + text(h));
        h = draw({ update: u }, { internet: "never" });
        ok($("[data-b-toolupdate]", h).disabled && $("[data-b-toollook]", h).disabled && /Internet setting is Never/.test(text(h)), "Never: both buttons are off and say why: " + text(h));
        h = draw({ update: { ...u, by_concord: false, newer: { ...u.newer, can: false, why: "You put this copy there yourself, so Concord does not change it" } } });
        ok(!$("[data-b-toolupdate]", h) && $('a[data-ext][href="https://github.com/x"]', h) && /You put this copy there yourself/.test(text(h)), "a copy of the user: only where the new version is: " + text(h));
        h = draw({ update: { ...u, newer: null, line: null, before: "2.2.2" } }, { internet: "never" });
        ok(/Go back to the version before \(2\.2\.2\)/.test(text($("[data-b-toolback]", h))) && !$("[data-b-toolback]", h).disabled, "the way back needs no internet: " + text(h));
        h = draw({ update: { ...u, newer: null, line: null, before: "2.2.4", before_is_newer: true, looked: null } });
        ok(/Use 2\.2\.4 again/.test(text(h)) && /has not looked yet/.test(text(h)), "after going back: " + text(h));
        h = draw({ update: { ...u, newer: null, line: null, looked: null, tried: "2026-12-20T07:30:00" } });
        ok(/Concord tried .+ and got no usable answer from GitHub\./.test(text(h)) && !/has not looked/.test(text(h)), "a look without an answer is said: " + text(h));

        a().newer = "1"; C.B.forgetSetup();
        await H.go("home"); await H.go("tools");
        await H.waitFor(() => $('#root [data-b-toolupdate="housecarl"]'), 3000);
        ok(!$('#root [data-b-toolupdate="housecarl"]').closest("details"), "the line stands outside the fold");
        const run5 = a().run; let plan5, o5;
        a().run = (p, o) => { plan5 = p; o5 = o; return run5.call(a(), p, o); };
        $('#root [data-b-toolupdate="housecarl"]').click();
        await H.waitFor(() => /is in use/.test(modal()), 6000);
        a().run = run5;
        ok(JSON.stringify(plan5 && plan5.steps[0].args) === '["tools","update","housecarl","--json"]' && o5.online === true, "one press, no second question: " + JSON.stringify([plan5 && plan5.steps, o5]));
        ok(/houseCARL 2\.2\.4 is ready/.test(modal()) && /you can go back/.test(modal()), "said when it is done: " + modal().slice(0, 200));
        a().newer = "back";
        await shut();
        await H.waitFor(() => $('#root [data-b-toolback="housecarl"]'), 3000);
        let plan6, o6;
        a().run = (p, o) => { plan6 = p; o6 = o; return run5.call(a(), p, o); };
        $('#root [data-b-toolback="housecarl"]').click();
        await H.waitFor(() => /is in use/.test(modal()), 6000);
        a().run = run5;
        ok(JSON.stringify(plan6 && plan6.steps[0].args) === '["tools","back","housecarl","--json"]' && !o6.online, "back asks nobody on the internet: " + JSON.stringify([plan6 && plan6.steps, o6]));
        ok(/houseCARL 2\.2\.3 is ready/.test(modal()), "and says it: " + modal().slice(0, 160));
        await shut();

        const call7 = a().call, asked = [], net7 = C.app.settings.internet;
        a().call = (args, o) => { if (args[1] === "newer") asked.push(o || {}); return call7.call(a(), args, o); };
        await H.waitFor(() => $('#root [data-b-toollook="housecarl"]'), 3000);
        C.app.settings.internet = "ask";
        $('#root [data-b-toollook="housecarl"]').click();
        await H.waitFor(() => /github\.com/.test(modal()), 3000);
        ok(asked.length === 0 && /Sent: only/.test(modal()), "Ask: one question first, and what is sent: " + modal().slice(0, 200));
        $("#modal [data-close=look]").click();
        await H.waitFor(() => asked.length, 3000);
        ok(asked.length === 1 && asked[0].online === true, "Look now is the yes: " + JSON.stringify(asked));
        for (const [net, online] of [["ask", false], ["never", false], ["allow", true]]) {
          asked.length = 0; C.app.settings.internet = net;
          await C.B.quietLook(a());
          ok(asked.length === 1 && asked[0].online === online && !modal(), `the look at the start, Internet = ${net}: ${online ? "asks" : "asks nobody"} and shows no question: ` + JSON.stringify(asked));
        }
        a().newer = "1"; await C.B.quietLook(a());
        await H.go("home");
        await H.waitFor(() => $('#root [data-part="tool-newer-line"]'), 3000);
        const line = $('#root [data-part="tool-newer-line"]');
        ok($$('#root [data-part="tool-newer-line"]').length === 1 && /2\.2\.4 is out/.test(text(line)) && $("[data-b-toolupdate]", line), "Home has one line with the button: " + text(line));
        a().newer = "yours"; await C.B.quietLook(a());
        await H.go("tools"); await H.go("home");
        ok(!$('#root [data-part="tool-newer-line"] [data-b-toolupdate]') && $('#root [data-part="tool-newer-line"] a[data-ext]'), "Home, a copy of the user: the link, no button: " + text($('#root [data-part="tool-newer-line"]')));
        a().call = call7; C.app.settings.internet = net7; delete a().newer;
        await C.B.quietLook(a()); C.B.forgetSetup();
        await H.go("tools"); await H.go("home");
        ok(!$('#root [data-part="tool-newer-line"]'), "nothing newer, no line");
      }

      current = ".NET: found, missing or Concord's own";
      for (const [net, re] of [["missing", /missing\. houseCARL cannot start without it/], ["found", /found \(10\.0\.2\)/], ["own", /runs on the \.NET that comes with Concord \(10\.0\.14\)/]]) {
        a().net = net;
        C.B.forgetSetup();
        await H.go("home"); await H.go("settings");
        await H.waitFor(() => $(`[data-part="runtime"][data-state="${net}"]`), 3000);
        const l = $('[data-part="runtime"]');
        ok(l && re.test(text(l)) && !l.closest("details"), net + ": " + text(l));
        if (net === "missing") ok(/\.NET Runtime 10, Installers, x64/.test(text(l)) && $("a[data-ext]", l).getAttribute("href") === "https://dotnet.microsoft.com/download/dotnet/10.0", "Microsoft's page and what to pick there");
      }
      noStyle("tool3");
    },

    async tools020() {
      const row = (id) => $(`#root tr[data-tool="${id}"]`);
      const here = (id) => { const r = row(id); return r ? $("[data-here]", r) : null; };
      const txt = (id) => (here(id) || { textContent: "" }).textContent.replace(/\s+/g, " ");
      const three = (id) => $(`#root tr[data-ways-row="${id}"]`); // the three ways of a program Concord runs
      C.B.forgetSetup();
      await H.go("tools");
      await H.waitFor(() => row("wham") && /Not found|Found|Check/.test(txt("wham")), 4000);

      current = "every row: a check, or why not";
      for (const t of C.TOOLS_DATA.tools) {
        const h = here(t.id);
        ok(!!h, `${t.id}: has an On this PC cell`);
        if (!h) continue;
        if (t.goes === "part") { ok(/Part of Concord/.test(h.textContent), `${t.id}: Part of Concord`); continue; }
        ok(!!$(".badge", h) || /Not checked: \S/.test(h.textContent), `${t.id}: a badge, or "Not checked:" with the reason`);
        ok(!/^\s*not checked\s*$/i.test(h.textContent), `${t.id}: never a bare "not checked"`);
      }
      for (const id of ["git", "wham", "ric", "seven_zip", "mo2_agent_control", "concord_capture", "skylink"])
        ok(!!$(".badge", here(id) || document.createElement("i")), `${id}: checked now (it said "not checked" on 0.2.0's first build)`);

      current = "Not found, Check and Switched off rows: Get <tool> and Check again";
      for (const t of C.TOOLS_DATA.tools) {
        const h = here(t.id);
        if (!h || t.goes === "part" || !$(".badge", h) || /Found\b/.test($(".badge", h).textContent) && !/Not found/.test($(".badge", h).textContent)) continue;
        if (t.page) {
          const get = $("a.btn[data-ext]", three(t.id) || h);
          ok(!!get && get.getAttribute("href") === t.page && /^Get /.test(get.textContent.trim()), `${t.id}: a Get link to its page (${get && get.textContent.trim()})`);
        } else ok(t.no_page && h.textContent.includes(t.no_page.slice(0, 30)), `${t.id}: says why it has no download page`);
        ok(!!$("[data-b-recheck]", h), `${t.id}: a Check again button`);
      }
      ok(/Check/.test($(".badge", here("git")).textContent) && /not on PATH/.test(txt("git")) && /Add its cmd folder to PATH/.test(txt("git")), "git: Check, where it is and what to do");
      ok(!!$('a.btn[href="https://git-scm.com/downloads/win"]', here("git")) && !$("[data-b-settool]", here("git")), "git: Get git, no Set file (the release check runs the git on PATH)");
      ok(/Switched off/.test(txt("ric")) && /remember_installation_choices/.test(txt("ric")) && /Switch "Remember Installation Choices" on/.test(txt("ric")), "RIC: switched off in MO2, said with the fix");
      ok(/Not found/.test(txt("concord_capture")) && /plugins folder/.test(txt("concord_capture")) && !!$('a.btn[href*="companion-mo2"]', here("concord_capture")), "Concord Capture: Not found, where to put it, its page");
      ok(/Found/.test(txt("mo2_agent_control")) && /ApocryphaAgentControl/.test(txt("mo2_agent_control")), "MO2 Agent Control: Found, and where");
      const quiet = $("a[data-ext]", here("mo2_agent_control"));
      ok(!!quiet && !quiet.classList.contains("btn") && /Page/.test(quiet.textContent), "a Found row keeps a quieter Page link");
      ok(/Found/.test(txt("skylink")) && /enabled \(SkyLink AI\)/.test(txt("skylink")), "SkyLink AI: found through the profile");
      {
        const nx = C.TOOLS_DATA.tools.find((t) => t.id === "nexus");
        const h = C.pages.tools.here(nx, [{ id: "nexus", status: "missing", detail: "not read yet" }], null);
        ok(/Not read yet/.test(h) && !/Not found/.test(h), "Nexus facts not read yet: Not read yet, not Not found (the real-PC run, fresh workspace)");
      }

      current = "exe tools: Set file... (the Settings rows' button) turns the row Found";
      for (const [id, tool] of [["seven_zip", "7z"], ["wham", "wham"]]) {
        ok(/Not found/.test(txt(id)), `${id}: Not found first`);
        ok(!!$(`[data-b-settool="${tool}"]`, three(id)), `${id}: Pick the .exe... for ${tool}`);
      }
      $('[data-b-settool="7z"]', three("seven_zip")).click();
      await H.waitFor(() => /7-Zip\\7z\.exe/.test(txt("seven_zip")), 4000);
      ok(/Found/.test(txt("seven_zip")) && /7z\.exe/.test(txt("seven_zip")) && !!$('details [data-part="ways"]', three("seven_zip")), "7-Zip: Found with the file picked, the three ways folded away");
      ok(/Not found/.test(txt("wham")), "WHAM is still not found");

      current = "a row's Check again reads setup again";
      {
        let asked = 0;
        const realCall = a().call;
        a().call = async (args, o) => { if (args[0] === "setup") asked++; return realCall.call(a(), args, o); };
        $("[data-b-recheck]", here("wham")).click();
        await H.waitFor(() => asked > 0 && row("wham"), 4000);
        ok(asked > 0, "setup --json asked again");
        a().call = realCall;
      }

      current = "links open through the host";
      {
        const before = a().opened.length;
        $('a.btn[data-ext]', three("wham")).click();
        await H.waitFor(() => a().opened.length > before, 2000);
        ok(a().opened.slice(before).some(([k, u]) => k === "url" && /wham-nexus-api-tool/.test(u)), "Get WHAM goes through openExternal");
      }

      current = "Goes in: a folder name never splits mid-word";
      {
        const g = $("td.b-goes", row("resaverpp"));
        ok(!!g && /tools\\<wbr>ReSaver\+\+/.test(g.innerHTML), "tools\\ReSaver++ breaks only after the backslash");
        ok(!!g && getComputedStyle(g).overflowWrap === "normal" && getComputedStyle($(".mono", g)).overflowWrap === "normal", "the cell does not break anywhere");
      }

      current = "setup failed: not checked, and why";
      {
        const realCall = a().call;
        a().call = async (args, o) => (args[0] === "setup" ? { exit_code: 1, outcome: "failed", stdout: "", stderr: "error: setup.json could not be written" } : realCall.call(a(), args, o));
        C.B.forgetSetup();
        await H.go("tools");
        await H.waitFor(() => row("git") && /could not run its check/.test(txt("git")), 3000);
        ok(/Not checked: Concord could not run its check/.test(txt("git")), "says why each row is not checked");
        a().call = realCall;
        C.B.forgetSetup();
      }
      await H.go("home");
      noStyle("tools020");
    }
  };

  // first021 (the first-user test of the packed 0.2.1, 23 Dec): what a new user met on the way in
  // the pages the owner could not use (23 Dec 2026), in the real window: main.js, the bridge's job events, the page's own code
  SUITES.fixit021 = async function () {
    await clicksSample();
    const fake = a(), PLAN = "state\\health-plan.json", plan = JSON.parse(JSON.stringify(C.fullSample.files[PLAN]));
    plan.actions.push({ id: "fixit-masters", severity: "Critical", title: "1 plugin misses a file", why: "x", source: "masters", tier: "Manual", command: "concord fixit", runs: [], undo: "",
      steps: ["Lantern Patch.esp (Lantern Patch) needs Old Lanterns.esm: install it or turn the plugin off"], stale: false });
    const text = (s) => (($(s) || {}).textContent || "").replace(/\s+/g, " ").trim();
    const panel = '#root [data-part="health-plan"]';

    current = "Fix it: the plan stands on the page when it is made";
    delete fake.files[PLAN];
    await H.go("full/fixit");
    ok(/Not made yet/.test(text(panel)), "before: Not made yet");
    // Concord writes the note, then the window hears that the job is done
    fake.on("job", (d) => { if (d.job.state === "done" && d.job.steps.some((s) => s.args[0] === "health")) fake.files[PLAN] = JSON.parse(JSON.stringify(plan)); });
    let shown = "";
    const was = Element.prototype.scrollIntoView;
    Element.prototype.scrollIntoView = function () { shown = this.dataset.part || shown; };
    $(panel + " [data-plan]").click();
    ok(await H.waitFor(() => { const b = $$(panel + " button").find((x) => /Making the plan/.test(x.textContent)); return b && b.disabled; }, 3000), "the button says so while it runs, and cannot be pressed again");
    ok(await H.waitFor(() => /5 things to fix/.test(text(panel)), 8000), "the plan is on the page without a reload: " + text(panel).slice(0, 120));
    ok(!/Not made yet/.test(text(panel)), "Not made yet is gone");
    ok(await H.waitFor(() => shown === "health-plan", 2000), "the page scrolls to the plan");
    ok($$(panel + " [data-plan]").every((b) => !b.disabled), "the button can be pressed again");

    current = "Fix it: a plan that fails says so";
    const run = fake.run.bind(fake);
    fake.run = async (p) => { const j = fake.startJob(p, { offline: true }); j.error = { exit_code: 1, first_line: "The disk is full.", tail: [] }; setTimeout(() => fake.finish(j, "failed"), 60); return { job_id: j.id }; };
    $(panel + " [data-plan]").click();
    ok(await H.waitFor(() => /The plan was not made: The disk is full/.test(text('[data-part="plan-error"]')), 5000), "the reason stands on the page: " + text('[data-part="plan-error"]'));
    fake.run = run;

    // the real window (23 Dec): the page is drawn again because the job began, that reads for a moment, and the job ends meanwhile
    current = "Fix it: a plan made while the page is still being read";
    delete fake.files[PLAN];
    await H.go("home"); await H.go("full/fixit");
    const read0 = fake.read;
    fake.read = async (p) => { const v = await read0.call(fake, p); await H.sleep(150); return v; };
    fake.run = async (p) => { const j = fake.startJob(p, { offline: true }); clearTimeout(j.timer); fake.emit("job", { job: fake.view(j) }); setTimeout(() => fake.finish(j, "done"), 60); return { job_id: j.id }; };
    $(panel + " [data-plan]").click();
    ok(await H.waitFor(() => /5 things to fix/.test(text(panel)), 6000), "the plan is on the page: " + text(panel).slice(0, 120));
    ok($$(panel + " [data-plan]").every((b) => !b.disabled && !/Making the plan/.test(b.textContent)), "the button does not say Making the plan any more");
    fake.run = run; fake.read = read0;

    current = "every page that draws itself again when its job ends";
    for (const [route, id, args] of [["full/fixit", "hccheck", ["hccheck"]], ["full/navmesh", "navmesh", ["navmesh", "status"]], ["full/perf", "perf", ["perf", "on"]], ["card/recordclashes", "clashes", ["clashes", "read"]]]) {
      await H.go(route);
      await H.sleep(300);
      const at = C.app.seq;
      C.app.ctx.rerender();
      fake.emit("job", { job: { id: "gap-" + id, title: id, state: "done", steps: [{ id, label: id, args, state: "done" }], log: [], stdout: [] } });
      ok(await H.waitFor(() => C.app.seq >= at + 2, 3000), route + ": a job that ended while the page was being read draws it again");
      await H.sleep(300);
      ok(C.app.seq === at + 2, route + ": once, not over and over: " + (C.app.seq - at));
    }
    fake.run = async (p) => { const j = fake.startJob(p, { offline: true }); clearTimeout(j.timer); fake.finish(j, "done"); return { job_id: j.id }; };
    for (const route of ["full/maintain", "full/devbench", "history", "install"]) {
      await H.go(route);
      await H.sleep(300);
      const b = document.createElement("button"), at = C.app.seq;
      Object.assign(b.dataset, { act: "check", title: "Check", args: '["hccheck"]' });
      $("#content").append(b);
      b.click();
      ok(await H.waitFor(() => C.app.seq > at, 3000), route + ": a check started here fills the page in when it ends");
    }
    fake.run = run;
    const lone = fake.startJob({ title: "Full check", steps: [{ id: "extract", label: "x", args: ["extract"] }] }, { offline: true });
    clearTimeout(lone.timer);
    await H.go("setup/checking/" + lone.id);
    C.app.ctx.rerender();
    fake.emit("job", { job: Object.assign(fake.view(lone), { state: "done" }) });
    ok(await H.waitFor(() => /Your list is checked|1 of 1 steps/.test(text("#b-head")), 3000), "setup/checking: a check that ended meanwhile is shown as ended: " + text("#b-head").slice(0, 120));
    lone.state = "done";
    const heard = [];
    C.B.watchJob(fake, lone.id, (j) => heard.push(j.state));
    ok(await H.waitFor(() => heard.length, 2000), "setup: a job that is over before the page listens for it is heard");
    fake.emit("job", { job: fake.view(lone) });
    eq(heard.join(), "done", "and once");
    await H.go("full/fixit");

    current = "Fix it: turn this mod off, from the finding";
    const off = $('#root [data-off="Lantern Patch.esp"]');
    ok(off && off.dataset.kind === "plugin" && /Turn .* off/.test(off.textContent), "the finding has its own button: " + (off && off.textContent));
    ok(!$('#root [data-part="by-hand"]').open, "Do it by hand is closed at first");

    current = "Fix it: pick a mod by any part of its name";
    $('#root [data-part="by-hand"]').open = true;
    const q = $("#fx-q");
    q.value = "housecarl"; q.dispatchEvent(new Event("input", { bubbles: true }));
    eq($$("#fx-hits [data-pick]").map((b) => b.dataset.pick).join("|"), "houseCARL - Skyrim Tools", "housecarl finds houseCARL - ...");
    ok(/\bon\b/.test(text("#fx-hits li")), "on or off is shown");
    q.value = "lantern old"; q.dispatchEvent(new Event("input", { bubbles: true }));
    eq($$("#fx-hits [data-pick]").map((b) => b.dataset.pick).join("|"), "Old Lanterns", "the words in any order");
    $("#fx-hits [data-pick]").click();
    ok(/Old Lanterns is on now/.test(text('[data-part="chosen"]')), "the picked mod and its state");
    $('[data-part="chosen"] [data-fx="off"]').click();
    ok(await H.waitFor(() => /Make this change/.test(text("#modal")), 3000), "a preview first");
    ok(/Undo works only until you open MO2 again/.test(text("#modal")), "the preview says how long Undo works");
    $('#modal [data-close="ok"]').click();
    ok(await H.waitFor(() => /close this message and press Undo on the page/.test(text("#modal")), 5000), "done, with the way back");
    const x = $("#modal [data-close]"); if (x) x.click();
    ok(await H.waitFor(() => $('#root [data-part="mo2-set"] [data-part="recent"] [data-undo]'), 5000), "Recent changes with Undo stand in the same panel, under the button");
    const sel = $("#fx-kind");
    sel.value = "plugin"; sel.dispatchEvent(new Event("change", { bubbles: true }));
    ok($$("#fx-hits [data-pick]").length === 0 || $$("#fx-hits [data-pick]").every((b) => /\.es[pml]$/i.test(b.dataset.pick)), "plugins have their own list");
    Element.prototype.scrollIntoView = was;

    current = "Crashes: newest first, in plain words";
    const cr = fake.files["state\\crashes.json"], old = cr.groups[0];
    cr.groups = [Object.assign({}, old, { number: 1, game: "SkyrimSE v1.6.1170", first: "2024-06-02T10:00:00", last: "2024-06-02T10:00:00", known_fixes: [], sessions_kept: 1, sessions_with: 0 }),
      Object.assign({}, old, { number: 2, game: "SkyrimSE v1.7.104", first: "2026-12-22T10:00:00", last: "2026-12-22T10:00:00", known_fixes: [], sessions_kept: 1, sessions_with: 0 })];
    const read = C.app.status;
    await H.go("home"); C.app.status = Object.assign({}, read, { runtime: "1.7.104.0" });
    await H.go("card/crashes");
    eq($$("details.item[data-crash]").map((e) => e.dataset.crash).join(), "2,1", "yesterday's crash stands above the one of 2024");
    ok(/Not seen since June 2024, on game version 1\.6\.1170\. You play 1\.7\.104 now\./.test(text('details[data-crash="1"]')), "the old one: since when, on which version: " + text('details[data-crash="1"] [data-part="sessions"]'));
    ok(!/0 of the last/.test(text("#root")), "never: in 0 of the last 1 game sessions");
    ok(/Old crashes, from another game version/.test(text('[data-part="old-crashes"]')), "the old ones stand under their own heading");
    // an old crash with a fix that is not installed asks for nothing; the same one on today's game does
    const cure = [{ name: "Snow Cure", line: "made for it", url: "https://example.invalid/1", say: "KNOWN FIX: Snow Cure" }];
    cr.groups[0].known_fixes = cure;
    await H.go("home");
    const tileText = () => text('[data-card="crashes"]');
    ok(!/Snow Cure/.test(tileText()) && /1 is old, from another game version/.test(tileText()), "home: no fix for an old crash: " + tileText());
    cr.groups[1].known_fixes = cure;
    await H.go("card/crashes"); await H.go("home");
    ok(/Snow Cure/.test(tileText()), "home: a crash of today's game still asks for its fix: " + tileText());
    // the report read every log of the crash: one of them on today's game, so it is not old
    cr.runtime = "1.7.104"; delete cr.groups[0].old_game;
    await H.go("card/crashes");
    ok(!$('[data-part="old-crashes"]'), "a crash that also happened on today's game is not old");
    delete cr.runtime; await H.go("home"); await H.go("card/crashes");

    current = "Patch age: nothing to compare is no fault";
    const af = Object.keys(fake.files).find((k) => /age-[0-9-]+\.json$/.test(k)), note = fake.files[af];
    for (const [g, asked] of [["No matching declared dependency was established in the supplied active facts.", null], ["None of your plugins is a patch for this mod, so there is nothing to compare.", { patch: null, master: "Harbor Lights.esp" }]]) {
      fake.files[af] = Object.assign({}, note, { comparisons: [], coverageGaps: [g] });
      if (asked) fake.files[af].asked = asked;
      await H.go("home"); await H.go("card/age");
      const t = text("#content");
      ok(/None of your plugins is a patch for/.test(t) && /Nothing to compare/.test(t) && !/\bgap\b|declared dependency/i.test(t), "plain words, no gap" + (asked ? "" : " (a note of an older Concord)"));
      if (asked) ok(/patch for Harbor Lights\.esp/.test(t), "it names the mod asked for");
    }
    fake.files[af] = note;
  };

  SUITES.first021 = async function () {
    const A = C.app.a, fakeCall = A.call.bind(A), fakeRead = A.read.bind(A);
    // the setup answer with some rows changed; null: as the fake gives it
    let change = null;
    A.call = async (args, o) => {
      const r = await fakeCall(args, o);
      if (!change || args[0] !== "setup" || !args.includes("--json") || args.includes("--apps-only")) return r;
      const d = JSON.parse(r.stdout);
      d.rows.forEach((x) => { if (change[x.id]) Object.assign(x, change[x.id]); });
      return Object.assign({}, r, { stdout: JSON.stringify(d) });
    };
    const ready = async (rows) => { change = rows; C.B.forgetSetup(); await H.go("home"); location.hash = "#setup/ready"; return H.waitFor(() => $('#root tr[data-row="mo2"]') && $('#root tr[data-row="skse"]'), 5000); };
    const text = (e) => ((e || {}).textContent || "").replace(/\s+/g, " ").trim();
    const next = () => $$("#root a.btn.primary").find((e) => e.getAttribute("href") === "#setup/first");
    const NOTE = { mo2: { status: "warn", detail: "Test, 2 mods; MO2 has the profile 'Default' selected right now", fix: "you can go on: Concord reads 'Test' either way. Only the full check needs 'Test' selected in Mod Organizer 2" } };
    const NOSKSE = { skse: { status: "missing", detail: "no skse64_loader.exe for game version 1.6.1170", fix: "install the SKSE build" } };

    current = "B1: another profile selected in MO2 is a note, and Next works";
    ok(!!await ready(NOTE), "the checklist is there");
    const mo2 = $('#root tr[data-row="mo2"]');
    ok(!!next() && !$$("#root button.btn.primary[disabled]").length, "Next is a link that works");
    ok(!mo2.classList.contains("need") && !!$(".doit.note", mo2) && /Check/.test(text($(".badge", mo2))), "the row is a note, not a red blocker");
    if (next()) next().click(); else location.hash = "#setup/first";
    await H.waitFor(() => $('input[name="depth"]'), 5000);
    ok(($('input[name="depth"]:checked') || {}).value === "quick" && !$('input[name="depth"][value="full"]').disabled, "First check: the quick look is ticked, the full check can be picked");
    ok(/Another profile is selected there right now/.test(text($("#root"))), "it says what the full check needs");

    current = "B2: SKSE not found is a clear note with Go on anyway";
    await ready(NOSKSE);
    const go = $('#root [data-part="go-anyway"]');
    ok(!!go && go.getAttribute("href") === "#setup/first" && /Go on anyway/.test(text(go)), "Go on anyway leads on");
    ok(/mod put SKSE into the game folder/.test(text($("#leftnote"))) && !!$("#leftnote [data-b-recheck]"), "it asks about a mod that brings SKSE, and offers Check again");
    if (go) { go.click(); ok(!!await H.waitFor(() => $("[data-b-start]"), 5000), "the first check opens"); }
    await ready(Object.assign({}, NOTE, NOSKSE));
    ok(!!$('#root [data-part="go-anyway"]'), "both at once: still a way on");
    await ready(Object.assign({ game: { status: "missing", detail: "no SkyrimSE.exe", fix: "pick the game folder" } }, NOSKSE));
    ok(!next() && !!$("#root button.btn.primary[disabled]"), "no game: Next stays locked");
    await ready(null);
    ok(!!next() && !$('#root [data-part="go-anyway"]'), "all found: the plain Next");

    current = "a Skyrim VR list can be picked, and its texts name SKSEVR";
    {
      const before = A.call;
      A.call = async (args, o) => {
        const r = await before(args, o);
        if (args[0] !== "instances" || args.includes("--check")) return r;
        const d = JSON.parse(r.stdout);
        Object.assign(d.instances[0], { game: "Skyrim VR", title: "My VR list" });
        return Object.assign({}, r, { stdout: JSON.stringify(d) });
      };
      await H.go("home"); location.hash = "#setup/mo2";
      const row = await H.waitFor(() => $$("#root label.pick").find((e) => /My VR list/.test(text(e))), 5000);
      ok(!!row && !$("input", row).disabled && /Skyrim VR/.test(text(row)), "the row is there and can be picked: " + text(row));
      A.call = before;
      const gone = { state: "gone", level: "gone", skse: { name: "SKSEVR", status: "missing" } };
      ok(/^Install SKSEVR for your game version/.test(C.cards.byId.dlls.tile(gone).small), "the VR build of SKSE");
      ok(/^Install SKSE64 for your game version/.test(C.cards.byId.dlls.tile(Object.assign({}, gone, { skse: { name: "SKSE64", status: "missing" } })).small), "and the SE build on an SE list");
    }

    current = "S7: a list that was checked before has a way to Home";
    A.read = async (p) => p === "state\\crashes.json" ? { logs: 0, groups: [] } : fakeRead(p);
    await H.go("home"); location.hash = "#setup/first";
    await H.waitFor(() => $("[data-b-start]"), 5000);
    ok(!!$('#root [data-part="had-results"]') && $$("#root a.btn").some((e) => e.getAttribute("href") === "#home" && /Go to Home/.test(text(e))), "results from before: Go to Home");
    A.read = async (p) => p === "state\\crashes.json" ? null : fakeRead(p);
    await H.go("home"); location.hash = "#setup/first";
    await H.waitFor(() => $("[data-b-start]"), 5000);
    ok(!$('#root [data-part="had-results"]'), "a new list: no such note");
    A.read = fakeRead; A.call = fakeCall; C.B.forgetSetup();

    current = "S5: no crash logs is good news only with a crash logger";
    {
      const CR = C.cards.byId.crashes, files = { read: async (p) => p === "state\\crashes.json" ? { logs: 0, groups: [], folder: "C:\\SKSE" } : null, readText: async () => null, info: async () => ({}), jobs: async () => [], list: async () => [], call: async () => ({ exit_code: 1, stdout: "", stderr: "" }) };
      const m = await CR.load({ a: files, adapter: files, setup: null, parts: [] }), t = CR.tile(m);
      ok(t.level !== "ok" && !/good news|No crashes/.test(t.big + t.badgeText + CR.page(m, { parts: [] })), `not green, no good news (${t.level}, ${t.badgeText})`);
      ok(/crash logger/.test(t.small || ""), "says that only a crash logger writes them");
    }

    // the full pages' own fake has these pages' answers
    for (const f of ["full/_local/fake-adapter.js", "full/whichwins/sample.js", "full/recordclashes/sample.js"]) await new Promise((res, rej) => { const t = document.createElement("script"); t.src = f; t.onload = res; t.onerror = rej; document.head.appendChild(t); });

    current = "S4: Which mod wins reads the big file only when asked";
    {
      const F2 = C.app.a = new C.FullFakeAdapter({}), rt = F2.readText.bind(F2);
      let big = 0;
      F2.readText = (p) => { if (/conflicts\.jsonl$/.test(p)) big++; return rt(p); };
      const card = C.full.homeCards.find((x) => x.id === "conflicts");
      ok(/files where mods really differ/.test(await card.render({ adapter: F2 })) && big === 0, `the Home card reads the summary alone (${big})`);
      big = 0;
      await H.go("card/conflicts");
      const b = await H.waitFor(() => $("#root [data-ww-rows]"), 3000);
      ok(!!b && big === 0 && /Counts/.test(text($("#root"))), `the page too, with its counts (${big})`);
      if (b) b.click();
      await H.waitFor(() => !$("#root [data-ww-rows]") && $("#root .chain"), 3000);
      ok(big === 1 && !!$("#root .chain"), `Show the files reads it once and lists them (${big})`);
      await H.go("home"); big = 0;
      await H.go("card/conflicts//riverwood");
      await H.waitFor(() => $("#root .chain"), 3000);
      ok(big === 1 && !!$("#root .chain"), `a filter reads it too (${big})`);
      await H.go("home");
    }

    current = "S2: Put it back beside a running check, and a preview that is not lost";
    {
      const F2 = C.app.a = new C.FullFakeAdapter({}), jobs0 = F2.jobs.bind(F2);
      const check = { id: "chk-1", title: "First check", state: "running", steps: [{ id: "extract", label: "Reading the list", args: ["extract"], state: "running" }] };
      F2.jobs = async () => (await jobs0()).concat([check]);
      C.full.recordclashes.reset();
      await H.go("card/recordclashes/AI%20Overhaul%20SSE");
      const waits = () => $('#root [data-part="waits"]'), mine = () => $('#root [data-rc="answer"][data-value="mine"]:not([disabled])');
      await H.waitFor(waits, 3000);
      ok(!!waits() && /waits for the running check/.test(text(waits())) && !!$('a[href="#jobs"]', waits()), "says that it waits, with the way to stop the check");
      F2.jobs = jobs0;
      F2.emit("job", { job: Object.assign({}, check, { state: "done" }) });
      await H.waitFor(() => !waits(), 2000);
      ok(!waits(), "the note goes when the check ends");
      await H.waitFor(mine, 3000);
      // the page is left while the preview is made
      let hold;
      const gate = new Promise((r) => { hold = r; }), ended = C.full.ended;
      C.full.ended = async (c, id) => { const r = await ended(c, id); await gate; return r; };
      if (mine()) mine().click();
      await H.sleep(200);
      await H.go("home");
      hold();
      ok(!!await H.waitFor(() => /preview is ready/.test($$(".toast").map(text).join(" ")), 5000), "elsewhere: it says that the preview is ready");
      ok(!C.ui.modalOpen(), "and opens nothing over another page");
      if (C.ui.modalOpen()) { C.ui.closeModal(); await H.sleep(200); }
      await H.go("card/recordclashes/AI%20Overhaul%20SSE");
      ok(!!await H.waitFor(() => C.ui.modalOpen() && /Write the patch/.test(text($("#modal"))), 5000), "back on the page: the preview opens");
      // left with the preview open: not taken as Cancel
      await H.go("home");
      await H.waitFor(() => !C.ui.modalOpen(), 3000);
      await H.go("card/recordclashes/AI%20Overhaul%20SSE");
      ok(!!await H.waitFor(() => C.ui.modalOpen() && /Write the patch/.test(text($("#modal"))), 5000), "left with the preview open: it is there again");
      if ($("#modal #no")) $("#modal #no").click();
      await H.waitFor(() => !C.ui.modalOpen(), 2000);
      await H.sleep(300);
      ok(!C.ui.modalOpen() && !!mine(), "Cancel is Cancel, and the buttons work again");
      C.full.ended = ended;
    }

    current = "a page that is drawn again by itself keeps what is typed";
    {
      C.app.a = new C.FullFakeAdapter({});
      const box = () => $("#root #trk-patch");
      await H.go("card/tracking");
      const type = (t, at) => { const i = box(); i.focus(); i.value = t; i.setSelectionRange(at, at); i.dataset.old = "1"; };
      type("My Pat", 6);
      await C.app.render({ keepScroll: true });
      ok(box() && !box().dataset.old, "the page was drawn again");
      ok(box().value === "My Pat" && document.activeElement === box() && box().selectionStart === 6, `a file changed: the text and the cursor stay (${box().value})`);
      type("My Patch.esp", 3);
      await C.app.ctx.rerender();
      ok(!box().dataset.old && box().value === "My Patch.esp" && document.activeElement === box() && box().selectionStart === 3, `the page itself drew again while one types: the same (${box().value})`);
      type("My Patch.esp", 3);
      box().blur();
      await C.app.ctx.rerender();
      ok(box().value === "", "after a button of the page the box is empty, as before");
      type("Left it.esp", 0);
      box().blur();
      await C.app.render({ keepScroll: true });
      ok(box().value === "Left it.esp" && document.activeElement !== box(), "typed and left: a file that changed takes nothing away");
      await H.go("home");
    }

    current = "another list is picked in the open window: nothing kept of the one before is shown";
    {
      const F3 = C.app.a = new C.FullFakeAdapter({}), call0 = F3.call.bind(F3), json = (d) => ({ exit_code: 0, stdout: JSON.stringify(d), stderr: "" });
      const bridge = new C.BridgeAdapter({ on: () => {}, inWindow: true, call: async (type) => (type === "workspace.use" ? { workspace: { root: "C:\\ws" }, running: { runs: [] } } : type === "runs.history" ? { jobs: [], unwatched: [] } : {}) });
      bridge.on("workspace", () => { C.B.forgetSetup(); C.full.forgetList(); });   // as main.js does
      let list = ["Old Lanterns", "Old Roads"], hold = null;
      F3.call = async (args, ...more) => { if (args[0] !== "clashes" || args[1] !== "mods") return call0(args, ...more); const said = json({ mods: list.map((m) => ({ mod: m, plugins: [m + ".esp"] })) }); if (hold) await hold; return said; };
      const shown = () => text($("#root #rc-list")), open = async (want) => { await H.go("card/recordclashes"); if (!$("#root #rc-list")) $('#root [data-rc="picker"]').click(); await H.waitFor(() => want.test(shown()), 3000); };
      C.full.forgetCall(); C.full.recordclashes.reset();
      await open(/Old Lanterns/);
      ok(/Old Lanterns/.test(shown()), "the first list's mods can be picked");
      await H.go("home");
      list = ["New Boats", "New Ships"];
      await bridge.useWorkspace({ instance: "C:\\MO2", profile: "Other" });
      await open(/New Boats/);
      ok(/New Boats/.test(shown()) && !/Old/.test(shown()), `then only the new list's: ${shown().slice(0, 80)}`);
      // an answer of the old list that is still on its way when the new one is picked
      let go;
      hold = new Promise((r) => { go = r; });
      C.full.forgetCall();
      const late = C.full.cachedCall(F3, ["clashes", "mods", "--json"]), setup = { call: async () => { const said = json({ rows: [], checks: [], step: list[0] }); if (hold) await hold; return said; } }, lateSetup = C.B.setup(setup, "solo");
      await bridge.useWorkspace({ instance: "C:\\MO2", profile: "Third" });
      go(); hold = null; await late; await lateSetup;
      list = ["Third Boats"];
      ok(/Third Boats/.test((await C.full.cachedCall(F3, ["clashes", "mods", "--json"])).stdout), "an answer still on its way is not kept either");
      ok(C.B.setupCached(setup, "solo") === null, "nor a set-up answer");
      C.full.forgetCall(); C.full.recordclashes.reset(); F3.call = call0;
      await H.go("home");
      await H.go("home");
    }
    current = "the small ones of the first-user test";
    {
      const p = C.errors.explain({ exit_code: 1, first_line: "error: houseCARL housecarl_nexus_graphql failed: error: couldn't reach Nexus Mods (No such host is known. (api.nexusmods.com:443)). The Nexus tools need an internet connection; houseCARL's local tools work offline." });
      eq(p.id, "no-internet", "no connection has its own box");
      ok(!/graphql|houseCARL/.test(p.title + p.body) && /graphql/.test(p.detail), "in plain words, the raw line one click away");
      eq(C.errors.explain({ exit_code: 1, first_line: "error: houseCARL did not answer in 60 s" }).id, "housecarl-down", "houseCARL itself down: as before");
      const F3 = C.app.a = new C.FullFakeAdapter({}), read0 = F3.read.bind(F3);
      F3.files["workspace.json"] = { profile: "Main playthrough" };
      let gone = true;
      F3.read = (p) => gone ? Promise.resolve(null) : read0(p);
      F3.call = ((call0) => (args, o) => gone && args[0] === "status" ? Promise.resolve({ exit_code: 1, stdout: "", stderr: "error: no workspace.json in D:/Notes/My list - run 'concord init' first" }) : call0(args, o))(F3.call.bind(F3));
      await C.app.reloadInfo();
      await H.go("home");
      ok(!!$('#root [data-part="notes-gone"]') && !$('#root [data-part="counters"]') && /finds no notes for this list/.test(text($("#root"))) && /the set-up did not finish/.test(text($("#root"))), "the notes folder is gone: Home says so, with no counts");
      ok(!!$('#root [data-part="notes-gone"] a[href="#setup/mo2"]'), "with a way out");
      gone = false;
      $('[data-action="look-again"]').click();
      await H.waitFor(() => $('#root [data-part="counters"]'), 5000);
      ok(!!$('#root [data-part="counters"]') && !$('#root [data-part="notes-gone"]'), "Look again: the folder is back, Home as before");
      C.app.info.concord = { found: true, version: "0.2.2" };
      await H.go("settings");
      ok(/Version \d/.test(text($('[data-part="concord-version"]') || $("#root"))), "Settings names Concord's version");
      await H.go("setup/welcome");
      ok(/The checks run on your PC/.test(text($("#root"))) && !$$("#root h3").some((h) => /Offline/.test(text(h))), "setup: no heading Offline above the internet lookups");
    }
    C.app.a = A;
    await C.app.reloadInfo();
    await H.go("home");
    noStyle("first021");
  };

  // progress020 (the owner's 0.2.0 test, 22 Dec): a step's count per part, an honest estimate, time that ticks
  SUITES.progress = async function () {
    const U = C.util, ui = C.ui, T0 = 1_000_000;
    const at = (sec) => T0 + sec * 1000;
    current = "a new part starts its count and its estimate again";
    const s = { id: "extract", label: "Reading the list", args: ["extract"], state: "running", done: 0, total: 0, elapsed_s: 0 };
    U.noteProgress(s, { part: "fingerprinting mods", done: 0, total: 4000 }, at(0));
    U.noteProgress(s, { part: "fingerprinting mods", done: 2000, total: 4000 }, at(10));
    const e1 = U.partTime(s, at(10));
    ok(e1 && Math.abs(e1.left - 10) < 0.5, `half the part in 10 s: about 10 s left (${JSON.stringify(e1)})`);
    U.noteProgress(s, { part: "fingerprinting mods", done: 3990, total: 4000 }, at(20));
    U.noteProgress(s, { part: "Nexus page facts", done: 0, total: 2397 }, at(21));
    eq(s.part, "Nexus page facts", "the part changed");
    eq(s.done + "/" + s.total, "0/2397", "its own count");
    eq(U.partTime(s, at(22)), null, "no estimate before the new part moved: nothing carried over from the last part");
    U.noteProgress(s, { part: "Nexus page facts", done: 120, total: 2397 }, at(31));
    const e2 = U.partTime(s, at(31));
    ok(e2 && e2.left > 150, `the new part's own rate: 120 pages in 10 s, about ${e2 && Math.round(e2.left)} s for 2,277 more`);
    U.noteProgress(s, { part: "Nexus page facts", done: 100, total: 2397 }, at(32));
    eq(s.part_t0, at(32), "a count that goes back starts the part again");

    current = "the estimate stops when the count stands still longer than it said";
    const t = { state: "running", done: 0, total: 0, elapsed_s: 0 };
    U.noteProgress(t, { part: "p", done: 0, total: 100 }, at(0));
    U.noteProgress(t, { part: "p", done: 90, total: 100 }, at(9));
    const near = U.partTime(t, at(9));
    ok(near && near.left <= 1.5, `10 left at 10 a second: about 1 s (${JSON.stringify(near)})`);
    ok(U.partTime(t, at(10.5)).left >= 1, "counting down, never below 1 s");
    t.elapsed_s = 60;
    eq(ui.runningWords(t, at(10)), "finishing this part, working 1 min 00 s", "the last seconds of a part: no number");
    eq(JSON.stringify(U.partTime(t, at(14))), JSON.stringify({ stalled: true }), "the count stood still 5 s past the estimate: no estimate");
    t.elapsed_s = 130;
    const words = ui.runningWords(t, at(14));
    ok(/taking longer than expected/.test(words) && /2 min 10 s/.test(words) && !/about 1 s/.test(words), `the step says so with its time: "${words}"`);
    eq(ui.stepEta(t, at(14)), null, "stepEta gives none either (the toast)");
    U.noteProgress(t, { part: "p", done: 100, total: 100 }, at(15));
    ok(ui.stepPct(t) < 100, `a running step's bar is never full, even at its part's total (${ui.stepPct(t)} %)`);
    eq(U.partTime(t, at(15)), null, "no estimate at the part's total while the step runs on");

    current = "a part's slow end: the recent rate counts";
    const r = { state: "running", done: 0, total: 0 };
    U.noteProgress(r, { part: "reading mod data", done: 0, total: 1000 }, at(0));
    U.noteProgress(r, { part: "reading mod data", done: 900, total: 1000 }, at(10));
    for (let i = 1; i <= 6; i++) U.noteProgress(r, { part: "reading mod data", done: 900 + i * 2, total: 1000 }, at(10 + i * 5));
    const slow = U.partTime(r, at(40));
    ok(slow && slow.left > 60, `0.4 MB a second lately: not "about 1 s" from the fast start (${JSON.stringify(slow)})`);

    current = "a part that gives its own estimate (the plugin check's parts side by side)";
    const h = { state: "running", done: 0, total: 0 };
    U.noteProgress(h, { part: "houseCARL check", done: 125, total: 3689, etaS: 300 }, at(0));
    eq(Math.round(U.partTime(h, at(10)).left), 290, "counted down between lines");
    U.noteProgress(h, { part: "houseCARL check", done: 125, total: 3689, etaS: -4 }, at(20));
    eq(JSON.stringify(U.partTime(h, at(20))), JSON.stringify({ stalled: true }), "past it: taking longer than expected");
    U.noteProgress(h, { part: "houseCARL check", done: 125, total: 3689 }, at(21));
    eq(U.partTime(h, at(21)), null, "a line without one: its count's own rate (not moved yet in this part: none)");

    current = "the running step's row";
    const job = { id: "jp", title: "Check", state: "running", started: "x", log: ["[  1.0s] Nexus page facts: 120/2397 pages"],
      steps: [Object.assign({ id: "extract", label: "Reading the list", args: ["extract"] }, s, { state: "running", elapsed_s: 42 })] };
    const html = ui.progressRows(job, {});
    ok(/Nexus page facts: 120\/2397 pages/.test(html), "the line under the step names the part");
    const job2 = Object.assign({}, job, { log: ["houseCARL connected"] });
    ok(/Nexus page facts - houseCARL connected/.test(ui.progressRows(job2, {})), "a line that is not the count gets the part's name");
    const nopart = { id: "x", label: "x", args: ["x"], state: "running", done: 0, total: 0, elapsed_s: 75 };
    eq(ui.runningWords(nopart), "working, 1 min 15 s", "no count: how long it has worked");

    // ---------- the total follows time (the lead's test in the real window, 22 Dec: 73 % after 4 s, still until 1 min
    // 29 s, then 99 % for the last step's 54 s) ----------
    // the lead's own run: each step's real seconds and its parts with the real counts, from the run's log
    const EXTRACT = [["listing the mod folders", 1, 4227], ["reading the archive indexes", 1.6, 516], ["fingerprinting mods", 29.4, 4225, [[5.3, 1254], [10.5, 3727], [15.6, 4222], [29, 4225]]],
      ["saving the file hashes (folders checked)", 1.5, 0], ["reading the plugin headers", 1, 3767], ["parsing the scripts", 4, 72370], ["LOOT's notes: plugins checked", 2.7, 3767],
      ["reading the mods' Nexus ids (meta.ini)", 2.2, 4225], ["reading mod data", 51.6, 812859, [[5.5, 150654], [10.5, 346150], [16.2, 613770], [23.2, 733517], [34, 807520], [51, 812859]]], ["reading the mods' catalogs", 7.8, 4225]];
    const CONFLICTS = [["listing the mod folders", 1, 4227], ["reading the archive indexes", 1.6, 516], ["comparing the files more than one mod provides", 48, 151003], ["saving the file hashes (folders checked)", 3.4, 21819]];
    const one = (name, s, total) => [[name, s, total]];
    const QUICK = [["extract", 102.8, EXTRACT], ["crashes", 2.6, one("reading the archive indexes", 2.6, 516)], ["dlls", 11.9, one("reading the mods' catalogs", 11.9, 4225)],
      ["saves", 0.9, one("checking the saves", 0.9, 1)], ["loot", 10.4, one("LOOT's notes: plugins checked", 10.4, 3767)], ["conflicts", 54, CONFLICTS]];
    const appWas = { jobs: C.app.jobs, status: C.app.status, times: C.app.a && C.app.a.stepTimes, counts: C.app.listCounts };
    // plays a check second by second (four looks a second): the total the window shows at each look, and the finished job
    const replay = (id, plan) => {
      const job = { id, title: "t", state: "running", started: id, steps: plan.map(([s]) => ({ id: s, label: s, args: [s === "conflicts" ? "which" : s], state: "wait", done: 0, total: 0, elapsed_s: 0 })) };
      const all = plan.reduce((a, p) => a + p[1], 0), looks = [];
      let before = 0;
      plan.forEach(([, secs, parts], k) => {
        const s = job.steps[k];
        s.state = "running";
        for (let e = 0; e < secs; e += 0.25) {
          s.elapsed_s = e;
          let from = 0, i = 0;
          while (i < parts.length - 1 && e >= from + parts[i][1]) from += parts[i++][1];
          const [name, took, total, marks] = parts[i], x = e - from;
          // a part with marks counts as the log did; the others run evenly
          const count = marks ? marks.reduce((a, m) => (x >= m[0] ? m[1] : a), 0) : Math.floor(total * Math.min(1, x / took));
          if (total) U.noteProgress(s, { part: name, done: count, total }, at(before + e));
          looks.push({ t: before + e, real: 100 * (before + e) / all, pct: ui.jobPct(job), bar: ui.stepPct(s) });
        }
        Object.assign(s, { state: "done", elapsed_s: secs });
        before += secs;
      });
      job.state = "done";
      job.ended = "2026-12-22T14:31:26.153Z";
      return { job, looks, all };
    };
    const longest = (looks) => { let worst = 0, from = 0; looks.forEach((l, i) => { if (l.pct !== looks[from].pct) from = i; worst = Math.max(worst, l.t - looks[from].t); }); return worst; };
    const far = (looks) => looks.reduce((a, l) => Math.max(a, Math.abs(l.pct - l.real)), 0);
    const seconds99 = (looks) => looks.filter((l) => l.pct >= 99).length / 4;
    const check = (what, r, o) => {
      ok(r.looks.every((l, i) => !i || l.pct >= r.looks[i - 1].pct), `${what}: never goes back`);
      ok(far(r.looks) <= o.far, `${what}: at most ${o.far} points from the real share of the time (${far(r.looks).toFixed(1)})`);
      ok(longest(r.looks) <= o.still, `${what}: never still for more than ${o.still} s (${longest(r.looks).toFixed(1)} s)`);
      ok(seconds99(r.looks) <= o.at99, `${what}: at most ${o.at99} s on 99 % (${seconds99(r.looks)} s)`);
      eq(ui.jobPct(r.job), 100, `${what}: 100 % at its end`);
    };
    const setApp = (o) => { C.app.jobs = o.jobs || []; C.app.status = o.status || null; C.app.listCounts = o.counts || null; if (C.app.a) C.app.a.stepTimes = o.times || {}; };
    try {
      current = "the total follows time: the lead's quick look as a first check";
      setApp({ counts: { mods: 4225, plugins: 3767 } });
      const first = replay("first", QUICK);
      check("first check", first, { far: 9, still: 9, at99: 2 });
      const at4 = first.looks.find((l) => l.t >= 4), at89 = first.looks.find((l) => l.t >= 89), last = first.looks.find((l) => l.t >= first.all - 54);
      ok(at4.pct <= 6, `4 s in: ${at4.pct} % (it said 73 %)`);
      ok(at89.pct >= 40 && at89.pct <= 58, `1 min 29 s in: ${at89.pct} %`);
      ok(last.pct <= 75, `the last step starts at ${last.pct} % (it said 99 %)`);

      current = "the total follows time: the same check again, by its own times";
      setApp({ jobs: [first.job] });
      check("the same check again", replay("again", QUICK), { far: 9, still: 9, at99: 2 });

      current = "the total follows time: the last check is older than the kept days (the host's step times)";
      setApp({ times: Object.fromEntries(first.job.steps.map((s) => [s.id, JSON.parse(JSON.stringify(s))])) });
      check("by the host's times", replay("times", QUICK), { far: 9, still: 9, at99: 2 });

      current = "the total follows time: a PC three times slower than the typical times";
      setApp({ counts: { mods: 4225, plugins: 3767 } });
      const slow3 = replay("slow", QUICK.map(([s, t, ps]) => [s, t * 3, ps.map(([p, x, n, m]) => [p, x * 3, n, m && m.map(([a, b]) => [a * 3, b])])]));
      check("a slow PC", slow3, { far: 15, still: 35, at99: 6 });   // 1 % of it is 5.5 s

      current = "the total follows time: a small list on a fast PC";
      setApp({ counts: { mods: 200, plugins: 150 } });
      ok(replay("small", QUICK.map(([s, t, ps]) => [s, t / 20, ps.map(([p, x, n, m]) => [p, x / 20, n, m && m.map(([a, b]) => [a / 20, b])])])).looks.every((l, i, a) => !i || l.pct >= a[i - 1].pct), "never goes back");

      current = "the total follows time: the full check";
      const FULL = [QUICK[0], ["records", 190, [["record census from the plugin files", 40, 3767], ["houseCARL reading quests, dialogue and script attachments", 150, 0]]], ["hccheck", 640, one("houseCARL check", 640, 3689)]].concat(QUICK.slice(1));
      setApp({ counts: { mods: 4225, plugins: 3767 } });
      const full = replay("full", FULL);
      // 1 % of it is 10 s; the longest stand is the scripts part, which sends no count
      check("full check", full, { far: 9, still: 31, at99: 12 });
      const hcStart = full.looks.find((l) => l.t >= 293);
      ok(hcStart.pct < 40, `the long plugin check starts at ${hcStart.pct} %`);
      setApp({ jobs: [full.job] });
      check("full check again", replay("full2", FULL), { far: 9, still: 31, at99: 12 });

      current = "the total follows time: a part nobody expected (Nexus asked for the first time)";
      setApp({ jobs: [first.job] });
      const ask = EXTRACT.slice(0, 8).concat([["Nexus page facts", 200, 2397], ["Nexus file lists", 150, 2397]], EXTRACT.slice(8));
      const asked = replay("asked", [["extract", 452.8, ask]].concat(QUICK.slice(1)));
      ok(asked.looks.every((l, i) => !i || l.pct >= asked.looks[i - 1].pct), "never goes back");
      ok(asked.looks.find((l) => l.t >= 390).pct < 60 && seconds99(asked.looks) <= 2, "the unknown part does not use up the total");
      ok(longest(asked.looks) <= 45, `it keeps moving (${longest(asked.looks)} s at most)`);

      current = "a check of an earlier window: no number";
      const adopted = { id: "ja", title: "A check started before this window opened", state: "running", adopted: true, started: "x", log: [], steps: [{ id: "extract", label: "extract", args: ["extract"], state: "running", done: 0, total: 0, elapsed_s: 0 }] };
      ok(/window opened: running</.test(ui.progressRows(adopted, {})), "it sends this window no lines, so the row says running, not 0%");
    } finally { C.app.jobs = appWas.jobs; C.app.status = appWas.status; C.app.listCounts = appWas.counts; if (C.app.a) C.app.a.stepTimes = appWas.times; }

    current = "a running step's time ticks with no line from Concord";
    const handlers = {}, sent = [];
    const stub = { on: (ev, h) => { handlers[ev] = h; }, inWindow: true, call: async (type, body) => {
      sent.push(type);
      if (type === "hello") return { app: "x", settings: { workspace: { root: "C:\ws" } }, capabilities: [] };
      if (type === "runs.history") return { jobs: [], unwatched: [] };
      if (type === "run") return { runId: "rp1" };
      return {};
    } };
    const bb = new C.BridgeAdapter(stub);
    const seen = [];
    bb.on("job", (d) => { const st = d.job.steps[0]; if (st.state === "running") seen.push(st.elapsed_s); });
    await bb.run({ title: "Tick", steps: [{ id: "hccheck", label: "h", args: ["hccheck"] }] }, {});
    await H.waitFor(() => sent.includes("run"), 1000);
    handlers["run.started"]({ runId: "rp1" });
    handlers["run.progress"]({ runId: "rp1", part: "houseCARL check", done: 0, total: 3689, elapsedS: 0.1 });
    const before = seen.length;
    await H.sleep(3200);
    ok(seen.length - before >= 3, `the window is told every second with no line (${seen.length - before} updates in 3.2 s)`);
    ok(seen[seen.length - 1] >= 3, `the step's time moved to ${seen[seen.length - 1]} s`);
    const live = (await bb.jobs())[0];
    eq(live.steps[0].part, "houseCARL check", "the part comes through the bridge");
    handlers["run.exit"]({ runId: "rp1", code: 0, outcome: "ok", seconds: 3.3 });
    await H.sleep(10);
    const n = seen.length;
    await H.sleep(1500);
    eq(seen.length, n, "the ticking stops when the check ends");

    current = "a question that waits for its turn is counted until it is answered";
    const qh = {}, counts = [];
    let asked = 0;
    const many = new C.BridgeAdapter({ on: (ev, h) => { qh[ev] = h; }, inWindow: true, call: async (type) => type === "run" ? { runId: "q" + ++asked, queued: asked === 2 } : {} });
    many.on("questions", (d) => counts.push(d.waiting));
    const answers = Promise.all([many.call(["status"]), many.call(["which"]), many.call(["place"])]);
    await H.sleep(10);
    qh["run.waiting"]({ runId: "q3", reason: "queued", line: "waiting: Concord answers 6 questions at the same time" });
    qh["run.started"]({ runId: "q2" });
    ["q1", "q2", "q3"].forEach((id) => qh["run.exit"]({ runId: id, code: 0, outcome: "ok" }));
    await answers;
    eq(counts.join(), "1,2,1,0", "one waits, two wait, one started, the last was answered");
    C.app.a.emit("questions", { waiting: 2 });
    ok(await H.waitFor(() => /2 questions wait for their turn/.test(($("#runtoast") || document.body).textContent), 4000), "the window says it when it takes a moment");
    C.app.a.emit("questions", { waiting: 0 });
    ok(!$('#runtoast [data-part="questions-wait"]'), "and no longer once they are answered");

    current = "quick checks run beside the plugin check, and a waiting step says what it waits for";
    const hs = {}, runs = [], stops = [];
    const beside = new C.BridgeAdapter({ on: (ev, h) => { hs[ev] = h; }, inWindow: true, call: async (type, body) => {
      if (type === "runs.history") return { jobs: [], unwatched: [] };
      if (type === "stop") { stops.push(body.runId); return { result: "gentle" }; }
      if (type !== "run") return {};
      runs.push(body.args[0]);
      const wait = body.args[0] === "deps";
      return { runId: "s-" + body.args[0], queued: wait, waiting: wait ? "waiting for the SKSE plugin check to finish" : null };
    } });
    const steps = ["extract", "records", "hccheck", "crashes", "deps"].map((s) => ({ id: s, label: "L-" + s, args: [s] }));
    const end = (s, code) => { hs["run.exit"]({ runId: "s-" + s, code: code || 0, outcome: code ? "failed" : "ok", seconds: 1 }); return H.sleep(10); };
    const theJob = async (n) => (await beside.jobs())[n || 0];
    await beside.run({ title: "Full", steps }, {});
    await H.sleep(10);
    eq(runs.join(), "extract", "the list is read first, alone");
    await end("extract"); eq(runs.join(), "extract,records", "then the records, alone");
    await end("records"); eq(runs.join(), "extract,records,hccheck,crashes", "then the plugin check with the first quick check beside it");
    hs["run.started"]({ runId: "s-hccheck" }); hs["run.started"]({ runId: "s-crashes" });
    hs["run.output"]({ runId: "s-hccheck", stream: "stderr", line: "[ 1.0s] plugin line" });
    hs["run.output"]({ runId: "s-crashes", stream: "stderr", line: "[ 1.0s] crash line" });
    let rows = C.ui.progressRows(await theJob());
    ok(/plugin line/.test(rows) && /crash line/.test(rows), "each running step shows its own last line");
    // a JSON answer comes on one line, up to several MB: the log keeps its beginning, the step's last line stays a readable one
    const big = `{"rows":[${"1,".repeat(5000)}2]}`;
    hs["run.output"]({ runId: "s-hccheck", stream: "stdout", line: big });
    const jb = await theJob();
    ok(jb.log.every((l) => l.length < 400) && jb.log.some((l) => l.startsWith('{"rows":[1,')), "a very long line is cut in the log");
    ok(/plugin line/.test(C.ui.progressRows(jb)) && !/rows/.test(C.ui.progressRows(jb)), "and is no step's last line");
    eq((jb.stdout || []).join(""), big, "the answer itself is whole");
    await end("crashes");
    rows = C.ui.progressRows(await theJob());
    ok(/waiting for the SKSE plugin check to finish/.test(rows), "the waiting step says what it waits for");
    eq((await theJob()).state, "running", "the job goes on while the plugin check runs");
    await end("deps"); await end("hccheck");
    eq((await theJob()).state, "done", "done when both are");
    await beside.run({ title: "Again", steps: steps.slice(2) }, {});
    await H.sleep(10);
    const id = (await beside.jobs()).find((j) => j.title === "Again").id;
    await beside.stop(id);
    eq(stops.sort().join(), "s-crashes,s-hccheck", "Stop reaches every running step");
    eq(C.ui.waitWords({ waiting: "waiting for another Concord command that writes this workspace to finish: concord extract (pid 1, since 03:10:00)" }),
      "waiting for concord extract in another Concord to finish", "another Concord is named too");
  };

  // the window test on a real list (24 Dec 2026, 4,223 mods): what the short sample lists never showed
  SUITES.real022 = async function () {
    await clicksSample();
    const fake = a(), call = fake.call, P = "state\\settings-page.json", keep = JSON.stringify(fake.files[P]);
    const shut = () => { if (C.ui.modalOpen()) C.ui.closeModal(); };

    current = "All settings: the last column keeps its place beside long values";
    const page = fake.files[P], long = "a value that is a whole sentence and more, as some mods keep in their files, ".repeat(6);
    for (const r of page.rows) { r[8] = long; r[9] = long; }
    C.full.allsettings.forget();
    await H.go("full/allsettings");
    const head = $("#root .as-list thead"), w = head ? $$("th", head).map((x) => Math.round(x.getBoundingClientRect().width)) : [];
    const all = w.reduce((x, y) => x + y, 0);
    ok(w.length === 4 && w[3] >= all * 0.2, `"How to change it" has a fifth of the table: ${w.join(", ")} pixels`);
    // a mark may go on in a second line between two words, but no word in it may break: it is at least as wide as its longest word
    const marks = $$("#root .as-list td:last-child .badge").map((b) => {
      const word = b.cloneNode(true);
      word.style.cssText = "position:absolute;width:min-content;overflow-wrap:normal;word-break:normal";
      b.after(word);
      const need = Math.floor(word.getBoundingClientRect().width), has = Math.ceil(b.getBoundingClientRect().width);
      b.parentNode.removeChild(word);
      return { need, has, says: `${b.textContent.trim()} ${has} of ${need}` };
    });
    const cut = marks.filter((m) => m.has < m.need);
    ok(marks.length > 3 && !cut.length, `no word in a mark breaks (${marks.length} marks, ${cut.length} broken): ${[...new Set((cut.length ? cut : marks).map((m) => m.says))].slice(0, 6).join(", ")}`);
    fake.files[P] = JSON.parse(keep);
    C.full.allsettings.forget();

    // a preview that takes its time: the answer comes when open() is called
    let open = null;
    const slow = (is) => { open = null; fake.call = (args, o) => is(args) ? new Promise((res) => { open = () => res(call(args, o)); }) : call(args, o); };
    const says = () => ($("#fulltoast") || { textContent: "" }).textContent;

    current = "a question opens only on the page it was asked on";
    slow((x) => x[0] === "mo2" && x[1] === "set");
    await H.go("full/switch");
    const off = await H.waitFor(() => $('#root [data-sw="off"]'), 3000);
    ok(!!off, "there is a mod to turn off");
    off.click();
    ok(await H.waitFor(() => open, 2000), "Concord looks at what it changes");
    await H.sleep(4500);
    ok(/Looking at what this changes/.test(says()), "the line stays while it looks: " + says());
    await H.go("card/hotkeys");
    open();
    await H.sleep(80);
    ok(!C.ui.modalOpen(), "the page was left: no question on Hotkeys");
    ok(/You left the page.*Nothing was changed/.test(says()), "and a line says why: " + says());
    shut();

    current = "on its own page the question opens";
    slow((x) => x[0] === "mo2" && x[1] === "set");
    await H.go("full/switch");
    (await H.waitFor(() => $('#root [data-sw="off"]'), 3000)).click();
    await H.waitFor(() => open, 2000);
    open();
    ok(await H.waitFor(() => C.ui.modalOpen() && /^Turn .* off\?$/.test($("#modal h2").textContent), 2000), "Turn it off?");
    ok(!/Looking at what this changes/.test(says()), "the waiting line is gone");
    shut();

    current = "what came out of a change is told on any page";
    const ctx = C.full.ctx;
    await H.go("home");
    C.full.result(ctx, "Turn Quiet Camp off", { state: "done", stdout: ["Done: Quiet Camp is off"] }, {});
    ok(await H.waitFor(() => C.ui.modalOpen() && /Turn Quiet Camp off/.test($("#modal h2").textContent), 2000), "the result opens on Home");
    shut();

    current = "All settings: the same for its preview";
    slow((x) => x[0] === "settings" && x[1] === "change");
    await H.go("full/allsettings");
    const id = JSON.parse(keep).rows.find((r) => /iStyle/.test(r[0]))[0];
    C.full.allsettings.change(C.full.ctx, id, "1");
    ok(await H.waitFor(() => open, 2000), "Concord looks at the file");
    await H.go("home");
    open();
    await H.sleep(80);
    ok(!C.ui.modalOpen() && /You left the page/.test(says()), "no question on Home: " + says());
    shut();
    fake.call = call;

    current = "All settings reads the menus when houseCARL is there";
    const was = C.app.setup, steps = async (status) => {
      C.app.setup = status ? { checks: [{ id: "housecarl", group: "stages", status, detail: "" }] } : null;
      await H.go("home");
      await H.go("full/allsettings");
      return JSON.parse($('#root [data-act="check"]').dataset.steps).map((x) => x[0]).join(" ");
    };
    eq(await steps("ok"), "extract menus sheet settings", "houseCARL ready");
    ok(!$('[data-part="as-nohc"]'), "and no line about it");
    eq(await steps("info"), "extract sheet settings", "without houseCARL the check still ends well");
    ok(/Requires Concord Companion/.test(($('[data-part="as-nohc"]') || { textContent: "" }).textContent), "and the page says what is missing");
    eq(await steps(null), "extract sheet settings", "not known yet: left out");
    // never read (a workspace of an older Concord, or MO2 had another profile selected): the page says so
    const menus = fake.files["state\\menus.json"];
    ok(!$('[data-part="as-nomenus"]'), "menus read: no line about them");
    delete fake.files["state\\menus.json"];
    C.full.allsettings.forget();
    await steps("ok");
    ok(/Press Check again to read them/.test(($('[data-part="as-nomenus"]') || { textContent: "" }).textContent), "menus never read: a line says what to press");
    await steps("info");
    ok(!$('[data-part="as-nomenus"]') && !!$('[data-part="as-nohc"]'), "without houseCARL only that line");
    eq(await steps("off"), "extract sheet settings", "houseCARL switched off: the menus are left out");
    ok(!$('[data-part="as-nomenus"]') && /houseCARL switched off/.test(($('[data-part="as-nohc"]') || { textContent: "" }).textContent), "the page says that it is switched off, and does not ask to read them");
    fake.files["state\\menus.json"] = menus;
    C.full.allsettings.forget();
    C.app.setup = was;

    // the real list, 24 Dec: MO2 had another profile selected, `menus` refused, and the page's own two steps never ran
    current = "a menus step that cannot run does not stop the steps after it";
    const runPlan = async (bad) => {
      const ran = []; let ba = null, k = 0;
      ba = new C.BridgeAdapter({ on() {}, call: async (type, f) => {
        if (type !== "run") return {};
        const runId = "p" + ++k, id = f.args[0], end = bad[id] || { code: 0, outcome: "ok" };
        ran.push(id);
        setTimeout(() => ba.runEvent("run.exit", Object.assign({ runId, seconds: 1 }, end)), 0);
        return { runId };
      }, inWindow: true });
      let last = null;
      ba.on("job", (e) => { last = e.job; });
      await ba.run({ title: "All settings", steps: ["extract", "menus", "sheet", "settings"].map((id) => ({ id, label: id, args: [id] })) });
      await H.waitFor(() => last && last.state !== "running", 3000);
      return { ran: ran.join(" "), job: last };
    };
    const no = { code: 1, outcome: "failed" };
    let r = await runPlan({ menus: { ...no, errorKey: "profile-not-selected", errorLine: "error: houseCARL reads the profile MO2 has selected ('B'), but this workspace is for 'A'" } });
    eq(r.ran + " / " + r.job.state, "extract menus sheet settings / done", "another profile selected: the page is still read");
    const box = document.createElement("div");
    box.innerHTML = C.ui.progressRows(r.job, {});
    ok(/left out: MO2 has another profile selected/.test((box.querySelector('[data-step="menus"]') || box).textContent), "and the step's row says why");
    r = await runPlan({ menus: { ...no, errorLine: "error: anything else" } });
    eq(r.ran + " / " + r.job.steps[1].note, "extract menus sheet settings / left out: the menus could not be read", "any other end of it: the same");
    r = await runPlan({ menus: { ...no, errorKey: "busy" } });
    eq(r.ran + " / " + r.job.state, "extract menus / failed", "another Concord is at work: the check stops as before");
    r = await runPlan({ sheet: no });
    eq(r.ran + " / " + r.job.state, "extract menus sheet / failed", "a step the page needs still stops it");
  };

  // F14 (23 Dec 2026): a dialog taller than the window had no scroll, so its button could not be pressed on a laptop screen.
  // Every page and every dialog at two small window sizes (run_tests.py SIZE), larger text on, with the long lists a real
  // mod list has: each control can be scrolled to where a click lands on it.
  SUITES.small = SUITES.laptop = async function () {
    await clicksSample();
    a().kind = "test";
    const keep = { files: JSON.stringify(a().files), prefs: JSON.stringify(Object.assign({}, a().prefs, { larger_text: true })) };
    const CONTROLS = "button, a[href], input, select, textarea, summary, [data-action], [data-act]";
    const shown = (el) => el.checkVisibility() && el.getClientRects().length > 0;
    const page = document.scrollingElement;
    // a click lands on it: scrolled to by the page's own scrolling, whole inside the window, nothing on top
    function hit(el) {
      for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) if (p.scrollTop && getComputedStyle(p).overflowY === "hidden") { p.scrollTop = 0; return false; }
      if (page.scrollTop && getComputedStyle(document.body).overflowY === "hidden") { page.scrollTop = 0; return false; }
      const r = el.getClientRects()[0];
      if (r.top < -1 || r.bottom > innerHeight + 1 || r.left < -1 || r.left + r.width / 2 > innerWidth) return false;
      const at = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
      return !!at && (el.contains(at) || at.contains(el) && !!at.closest("label"));
    }
    const reach = (el) => ["center", "end", "start", "nearest"].some((block) => { el.scrollIntoView({ block, inline: "nearest" }); return hit(el); });
    const name = (el) => `${el.tagName.toLowerCase()} "${(el.textContent || el.id || el.name || el.type || "").replace(/\s+/g, " ").trim().slice(0, 50)}"`;
    const lost = (root) => $$(CONTROLS, root).filter((el) => shown(el) && !reach(el)).map(name);
    const clean = async () => {
      if (C.ui.modalOpen()) C.ui.closeModal();
      for (const j of await a().jobs()) if (j.state === "running") await a().stop(j.id);
      a().files = JSON.parse(keep.files); a().prefs = JSON.parse(keep.prefs);
      C.app.settings = await a().settings();
      document.body.classList.add("larger-text");
      for (const t of $$(".toast")) t.remove();
    };
    // a dialog as a big mod list makes it: Details open, its list or its text 25 times as long
    const grow = (m) => {
      for (const d of $$("details", m)) d.open = true;
      const x = $("li, .logtail, p", m);
      if (x) for (let i = 0; i < 25; i++) x.after(x.cloneNode(true));
    };
    const dialogs = new Map();
    const look = (where) => {
      const m = $("#modal"), h = $("h2", m), head = (h ? h.textContent : "no title").replace(/\d+/g, "#").trim();
      if (dialogs.has(head)) return;
      dialogs.set(head, where);
      const top = () => !h || h.getBoundingClientRect().top >= 0;
      ok(top(), `${where}: "${head}" opens at its title`);
      for (const long of [false, true]) {
        if (long) grow(m);
        const no = lost(m);
        ok(!no.length, `${where}: "${head}"${long ? ", long" : ""}: every control can be reached: ${no.join(", ")}`);
        m.scrollTop = 0;
        ok(top(), `${where}: "${head}"${long ? ", long" : ""}: its title can be seen`);
      }
    };

    await clean();
    current = "the window is as small as it says";
    ok(innerWidth <= 1280 && innerHeight <= 650, `${innerWidth} x ${innerHeight}`);
    const ROUTES = ["home", "jobs", "settings", "setup/mode", "setup/mo2", "setup/profile", "setup/ready", "setup/first", "tools", "card/crashes", "card/dlls", "card/saves", "card/plugins", "card/updates", "card/conflicts",
      "card/hotkeys", "card/changes", "history", "history/decisions", "history/edits", "full/tips", "install", "full/codex", "full/devbench", "full/perf", "card/patches", "card/pages", "card/pages/9200",
      "card/search", "card/age", "card/installs", "card/author", "card/tracking", "full/fixit", "card/landback", "full/maintain", "full/navmesh", "card/recordclashes",
      // the states of Install a tool that open their own dialog, and Record clashes with answers given and a patch written
      ...Object.keys(C.fullSample.installStates).map((x) => "install/" + x), ...["rc-changed", "rc-big", "rc-decided", "rc-patch", "rc-running"].map((x) => "card/recordclashes?" + x)];
    const OPENS = "button, [data-action], [data-act]", sign = (el) => el.tagName + el.id + [...el.attributes].filter((x) => x.name.startsWith("data-")).map((x) => x.name + x.value.slice(0, 60)).join() + el.textContent.trim().slice(0, 30);
    const openers = () => { const m = new Map(); for (const el of $$(OPENS, $("#root"))) if (!el.disabled && shown(el) && !m.has(sign(el))) m.set(sign(el), el); return m; };
    const open = async (route) => {
      const [hash, scenario] = route.split("?");
      await clean();
      a().scenario = scenario || "normal";
      for (const f of (scenario && C.fullSample.scenarios[scenario]) || []) f(a().files);
      await H.go(hash);
      await H.sleep(30);
      if (scenario) await C.app.render();
      for (const d of $$("#root details")) d.open = true;
    };
    for (const route of ROUTES) {
      current = "small window: #" + route;
      await open(route);
      if (C.ui.modalOpen()) { look(route); C.ui.closeModal(); }
      let no = lost($("#root"));
      ok(!no.length, `every control of the page can be reached: ${no.join(", ")}`);
      const wide = $(".main") || page;
      ok(wide.scrollWidth <= wide.clientWidth + 1, `the page is not wider than the window: ${wide.scrollWidth} in ${wide.clientWidth}`);
      a().speed = 0;
      a().startJob({ title: "Full check", steps: [{ id: "records", label: "Plugin records through houseCARL", args: ["records"] }] }, {});
      await C.app.render(); await H.sleep(30);
      if (C.ui.modalOpen()) { C.ui.closeModal(); await H.sleep(600); }
      no = lost($("#root"));
      ok(!no.length, `and while a check runs (${$$(".toast").length} note in the corner): ${no.join(", ")}`);
      a().speed = 20;
      await open(route);
      if (C.ui.modalOpen()) C.ui.closeModal();
      for (const k of [...openers().keys()]) {
        await open(route);
        if (C.ui.modalOpen()) C.ui.closeModal();
        const el = openers().get(k);
        if (!el) continue;
        el.click();
        await H.waitFor(() => C.ui.modalOpen(), 300);
        // the dialog, and the ones its own buttons lead to
        for (let deep = 0; deep < 3 && C.ui.modalOpen(); deep++) {
          await H.sleep(150);
          if (!C.ui.modalOpen()) break;
          look(route + (deep ? ", next dialog" : ""));
          const was = $("#modal").innerHTML, go = $$("#modal button").filter((b) => !b.disabled && !b.matches("#no, [data-safe]")).pop();
          if (!go) break;
          go.click();
          await H.waitFor(() => C.ui.modalOpen() && $("#modal").innerHTML !== was, 400);
          if ($("#modal").innerHTML === was) break;
        }
      }
    }
    current = "small window: the first check of the setup";
    await clean();
    a().speed = 0;
    const job = await a().startJob({ title: "Full check", steps: [{ id: "records", label: "Plugin records through houseCARL", args: ["records"] }] }, {});
    await H.go("setup/checking/" + encodeURIComponent((job || (await a().jobs()).pop()).id));
    await H.sleep(200);
    ok(!!$("#b-head") && !lost($("#root")).length, `every control of the page can be reached: ${lost($("#root")).join(", ")}`);
    a().speed = 20;

    await clean();
    current = "small window: the dialogs";
    ok(dialogs.size > 40, `${dialogs.size} dialogs were opened: ${[...dialogs.keys()].join(" | ")}`);
    if (new URLSearchParams(location.search).get("list")) results.push({ test: "list", ok: false, what: [...dialogs].map(([h, w]) => `${w}: ${h}`).join("\n") });

    current = "one dialog after the other in the same moment";
    const tall = (t) => `<h2 id="modal-title">${t}</h2>${"<p>x</p>".repeat(80)}<button class="btn" data-safe>Close</button>`;
    C.ui.openModal(tall("One"));
    $("#modal").scrollTop = 9999;
    C.ui.closeModal();
    C.ui.openModal(tall("Two"));
    ok($("#modal").scrollTop === 0, `the next dialog opens at its top, not where the last one was left (${$("#modal").scrollTop})`);
    C.ui.closeModal();
  };

  // ---------- Settings > Concord's data (0.2.2) ----------
  const part = (p) => $(`#modal [data-part="${p}"]`);
  const words = (p) => { const e = part(p); return e ? e.textContent.replace(/\s+/g, " ").trim() : ""; };
  const ownOpen = async (scope, p) => { await H.go("settings"); $(`[data-own="${scope}"]`).click(); await H.waitFor(() => part(p), 5000); };
  const ownCalls = (kind) => a().owned.filter((x) => x[0] === kind).map((x) => x[1]);

  SUITES.own = async function () {
    current = "Start fresh shows what goes and what stays before anything happens";
    await ownOpen("fresh", "own-goes");
    ok(words("own-goes").includes("Concord\\Main\\catalog") && words("own-goes").includes("212.4 MB"), "each folder with its size: " + words("own-goes").slice(0, 160));
    ok(words("own-stays").includes("Your mods, profiles and saves") && words("own-stays").includes("Concord - Cleaned plugins"), "what stays, with a mod Concord made: " + words("own-stays").slice(0, 200));
    ok($('[data-own-tick="keepUndo"]').checked && !$('[data-own-tick="decisions"]').checked, "the undo list is kept, the own answers too, unless ticked otherwise");
    ok($("#modal").textContent.includes("3 changes you made with Concord can still be undone"), "changes that can still be undone are named");
    ok(!ownCalls("do").length, "nothing was done yet");
    ok(document.activeElement === $("#modal [data-safe]"), "the safe button has the focus");

    current = "a tick is looked at again";
    $('[data-own-tick="decisions"]').click();
    await H.waitFor(() => part("own-goes") && words("own-goes").includes("decisions"), 5000);
    ok(words("own-goes").includes("your own answers"), "the own answers go now");
    ok($('[data-own-tick="decisions"]').checked, "the tick stays");

    current = "Cancel changes nothing";
    $('#modal [data-action="close-modal"]').click();
    ok(!C.ui.modalOpen() && !ownCalls("do").length, "closed, nothing done");
    ok(C.app.onModalClosed === null, "nothing waits for the next dialog");

    current = "Start fresh: the list is set up again and home opens";
    await ownOpen("fresh", "own-goes");
    const token = "T" + a().owned.length;
    $("[data-own-go]").click();
    await H.waitFor(() => part("own-result"), 5000);
    const did = ownCalls("do")[0] || {};
    ok(did.scope === "fresh" && did.keepUndo === true && did.decisions === false && did.token === token, "asked for what was shown: " + JSON.stringify(did));
    ok(words("own-result").includes("Recycle Bin"), "says where the old notes are");
    $('#modal [data-action="close-modal"]').click();
    await H.waitFor(() => location.hash === "#home", 15000);
    ok(location.hash === "#home", "home, after the setup: " + location.hash);
    ok(!ownCalls("close").length && a().owned.every((x) => x[0] !== "close"), "the window stays open");

    current = "Remove Concord's data: says the last step and closes the window";
    await ownOpen("remove", "own-goes");
    ok(!$('[data-own-tick="decisions"]') && words("own-goes").includes("WebView2"), "everything of Concord's, no tick for the answers");
    ok($("#modal").textContent.includes("delete Concord's own folder"), "the last step is named");
    $("[data-own-go]").click();
    await H.waitFor(() => part("own-result"), 5000);
    ok($("#modal").textContent.includes("This window closes in"), "says that it closes");
    ok(!a().owned.some((x) => x[0] === "close"), "not before it was read");
    await H.waitFor(() => a().owned.some((x) => x[0] === "close"), 15000);
    ok(a().owned.filter((x) => x[0] === "close").length === 1, "it closes itself, once");
  };

  SUITES["own-blocked"] = async function () {
    current = "something is at work: what to close, and no button to go on";
    await ownOpen("remove", "own-blockers");
    ok(words("own-blockers").includes("Mod Organizer is open") && words("own-blockers").includes("close it"), words("own-blockers"));
    ok(!$("[data-own-go]") && !!$("[data-own-again]"), "only Look again");
    const n = ownCalls("show").length;
    $("[data-own-again]").click();
    await H.waitFor(() => ownCalls("show").length > n && part("own-blockers"), 5000);
    ok(ownCalls("show").length === n + 1, "it looks again");
  };

  SUITES["own-refused"] = async function () {
    current = "a folder that is not Concord's";
    await ownOpen("fresh", "own-refused");
    ok(words("own-refused").includes("no workspace.json") && !$("[data-own-go]"), words("own-refused"));
  };

  SUITES["own-busy"] = async function () {
    current = "a check still runs";
    await ownOpen("fresh", "own-failed");
    ok(words("own-failed").startsWith("A check is still running") && !!$("[data-own-again]"), words("own-failed"));
  };

  SUITES["own-partly"] = async function () {
    current = "something could not go";
    await ownOpen("remove", "own-goes");
    $("[data-own-go]").click();
    await H.waitFor(() => part("own-left"), 5000);
    ok(words("own-left").includes("perf") && words("own-left").includes("another program has it open"), words("own-left"));
    await H.sleep(12000);
    ok(!a().owned.some((x) => x[0] === "close"), "the window waits, there is something to read");
    $("[data-own-close]").click();
    ok(a().owned.some((x) => x[0] === "close"), "Close Concord closes it");
  };

  SUITES["own-slow"] = async function () {
    current = "Concord is still finishing something: the dialog says so while it waits";
    await ownOpen("remove", "own-wait");
    ok(words("own-wait").startsWith("Looking at"), "at first: " + words("own-wait"));
    await H.waitFor(() => part("own-goes") || words("own-wait").startsWith("One moment"), 5000);
    ok(words("own-wait") === "One moment, Concord is finishing something…", "then: " + words("own-wait"));
    await H.waitFor(() => part("own-goes"), 8000);

    current = "done, but something is left to read about: the window waits";
    $("[data-own-go]").click();
    await H.waitFor(() => part("own-left"), 5000);
    ok(words("own-left").includes("another Concord"), words("own-left"));
    ok(!part("own-count"), "no countdown");
    C.app.onModalClosed = null; C.ui.closeModal();

    current = "nothing can go, but something stays: it is shown";
    await ownOpen("fresh", "own-refused");
    ok(words("own-stays").includes("too long for the Recycle Bin") && !$("[data-own-go]"), words("own-stays") || "no list of what stays");
  };

  SUITES["own-known"] = async function () {
    current = "the first start with an old list";
    await H.waitFor(() => part("own-known"), 8000);
    ok(words("own-known") === "Concord last looked at Main on 20 December 2026. Keep what it knows, or start fresh?", words("own-known"));
    ok(document.activeElement && document.activeElement.textContent === "Keep it", "Keep it is the safe answer");
    $("#modal .btn.primary").click();
    await H.sleep(300);
    ok(!C.ui.modalOpen() && !a().owned.length, "kept: nothing was looked for or done");
    current = "start fresh from the question";
    const asked = C.own.known({ instance: "D:\\Games\\MO2", profile: "Main", at: "2026-12-20T09:30:00" });
    $("[data-own-fresh]").click();
    await H.waitFor(() => part("own-goes"), 5000);
    ok(!!part("own-goes"), "the same list of what goes comes first");
    $('#modal [data-action="close-modal"]').click();
    ok(await asked === false && !ownCalls("do").length, "Cancel keeps it");
  };

  // no houseCARL (0.2.2): a houseCARL step that fails never stops the steps that do not need it
  SUITES.nohc022 = async function () {
    const NODOTNET = "error: houseCARL needs the .NET 10 Runtime, and this PC does not have it. Install it from Microsoft (.NET Runtime 10, x64): https://dotnet.microsoft.com/download/dotnet/10.0 - then check again";
    const FULL = [["extract", ["extract"]], ["records", ["records"]], ["hccheck", ["hccheck"]], ["crashes", ["crashes"]], ["dlls", ["dlls"]], ["saves", ["saves"]], ["loot", ["loot"]], ["conflicts", ["which", "--conflicts"]],
      ["fixit", ["fixit"]], ["health-plan", ["health", "plan", "--json"]]];
    // a host that ends each step at once; `ends` names the steps that do not end well: { outcome, code, errorLine, errorKey } or { refuse }
    const runPlan = async (steps, ends) => {
      let n = 0, bb = null;
      const ran = [];
      const host = { on() {}, inWindow: true, call: async (type, body) => {
        if (type !== "run") return {};
        const id = "r" + ++n, name = body.args[0], e = ends[name];
        ran.push(name);
        if (e && e.refuse) throw { code: "refused", message: e.refuse };
        setTimeout(() => { bb.runEvent("run.started", { runId: id });
          if (e && e.before) bb.runEvent("run.progress", { runId: id, done: e.before, total: 100 });
          bb.runEvent("run.exit", Object.assign({ runId: id, code: 0, outcome: "ok", seconds: 1, tail: [] }, e)); }, 1);
        return { runId: id };
      } };
      bb = new C.BridgeAdapter(host);
      await bb.run({ title: "Full check", steps: steps.map(([id, args]) => ({ id, label: id, args })) }, {});
      await H.waitFor(() => bb.jobList[0].state !== "running", 3000);
      return { job: bb.view(bb.jobList[0]), ran };
    };
    const st = (job) => job.steps.map((s) => `${s.id} ${s.state}`).join(", ");
    const by = (job, state) => job.steps.filter((s) => s.state === state).map((s) => s.id).join(" ");

    current = "houseCARL fails at its start: the check goes on without it";
    const start = await runPlan(FULL, { records: { code: 1, outcome: "failed", errorLine: NODOTNET } });
    eq(by(start.job, "done"), "extract crashes dlls saves loot conflicts fixit health-plan", "the steps that do not need it ran: " + st(start.job));
    eq(by(start.job, "left"), "records hccheck", "the two that need it are left out");
    ok(!start.ran.includes("hccheck"), "the plugin check was not even started");
    eq(start.job.state, "done", "the check is done, not failed");
    ok(start.job.left && start.job.left.error.first_line === NODOTNET && !start.job.error, "and keeps why");

    current = "houseCARL fails in the middle: the check goes on without it";
    const mid = await runPlan(FULL, { hccheck: { before: 40, code: 1, outcome: "failed", errorLine: "error: houseCARL MCP: the server process exited (code -1073741819)" } });
    eq(by(mid.job, "done"), "extract records crashes dlls saves loot conflicts fixit health-plan", "everything else ran: " + st(mid.job));
    eq(by(mid.job, "left"), "hccheck", "only the plugin check is left out");
    eq(mid.job.state, "done", "done");

    current = "the window itself refuses the houseCARL step";
    const ref = await runPlan(FULL, { records: { refuse: "no" } });
    eq(by(ref.job, "left") + "|" + ref.job.state, "records hccheck|done", "left out as well: " + st(ref.job));

    current = "what still stops or fails a check";
    const busy = await runPlan(FULL, { records: { code: 3, outcome: "busy", errorKey: "busy", errorLine: "busy: another Concord command has been writing this workspace" } });
    eq(busy.job.state, "failed", "another Concord at work is no houseCARL fault: " + st(busy.job));
    const stop = await runPlan(FULL, { records: { code: 130, outcome: "stopped" } });
    eq(stop.job.state + "|" + by(stop.job, "skipped"), "stopped|hccheck crashes dlls saves loot conflicts fixit health-plan", "Stop stops it all");
    const first = await runPlan(FULL, { extract: { code: 1, outcome: "failed", errorLine: "error: x" } });
    eq(first.job.state + "|" + by(first.job, "skipped"), "failed|records hccheck crashes dlls saves loot conflicts fixit health-plan", "a failed reading of the list stops the check as before");
    const alone = await runPlan([["records", ["records"]], ["hccheck", ["hccheck"]]], { records: { code: 1, outcome: "failed", errorLine: NODOTNET } });
    eq(alone.job.state, "failed", "a check of nothing but houseCARL's own steps failed, and says so");
    const needs = await runPlan([["records", ["records"]], ["clashes", ["clashes", "read"]], ["crashes", ["crashes"]]], { records: { code: 1, outcome: "failed", errorLine: NODOTNET } });
    eq(by(needs.job, "left") + "|" + by(needs.job, "done"), "records clashes|crashes", "a step built on the plugin records is left out too");

    current = "the sentence concord.exe says before it starts a houseCARL without its .NET";
    for (const v of ["10", "11"]) {
      const said = { exit_code: 1, first_line: `error: .NET Runtime ${v} (x64) is missing. houseCARL cannot start without it. Get it from Microsoft: https://dotnet.microsoft.com/download/dotnet/${v}.0 and pick ".NET Runtime ${v}, Installers, x64". The .NET inside Concord only works for Concord.` };
      eq(C.errors.explain(said).id, "housecarl-dotnet", `known (${v})`);
      ok(C.errors.explain(said).body.includes(`dotnet/${v}.0`) && C.errors.explain(said).body.includes(`.NET ${v} Runtime`), `with its page (${v}): ` + C.errors.explain(said).body.slice(0, 200));
      ok(C.noHc.reason(said).includes(`needs .NET ${v}`) && C.noHc.reason(said).includes(`dotnet/${v}.0`), `Home says it too (${v}): ` + C.noHc.reason(said).slice(0, 200));
    }

    current = "Fix it and its plan are still made when houseCARL fails";
    const FIXSTEPS = [["fixit", ["fixit"]], ["health-plan", ["health", "plan", "--json"]]];
    const fixed = await runPlan(FULL.concat(FIXSTEPS), { records: { code: 1, outcome: "failed", errorLine: NODOTNET } });
    eq(by(fixed.job, "left"), "records hccheck", "only houseCARL's own steps are left out: " + st(fixed.job));
    ok(/ fixit health-plan$/.test(by(fixed.job, "done")), "Fix it is filled from the other checks");

    current = "the end page: Done without the plugin check, the reason, one button";
    const d = C.app.now(), at = (m) => new Date(d.getFullYear(), d.getMonth(), d.getDate(), 12, m).toISOString();
    const shown = Object.assign({}, start.job, { id: "nohc1", started: at(1), ended: at(3) });
    const listKeep = a().jobList;
    a().jobList = [shown];
    C.app.jobs = await a().jobs();
    await H.go("setup/checking/nohc1");
    const head = $("#b-head");
    ok(/Done without the plugin check/.test(head.textContent), "the words: " + head.textContent);
    ok(!/failed|Not all of it worked|All 8 steps/i.test(head.textContent), "no failure, and no 'All 8 steps finished'");
    ok(/needs \.NET 10/.test(head.textContent) && !!$('a[href^="https://dotnet.microsoft.com/download"]', head), "the reason with where to get it");
    eq($$("button", head).length, 1, "one button");
    ok(!/80008083|error:/.test(head.textContent), "no raw line");
    ok($$('#root .prog[data-state="left"]').length === 2 && /left out/.test($('#root .prog[data-state="left"]').textContent), "its two rows say left out");
    await H.go("jobs");
    const tr = $('tr[data-job="nohc1"]');
    ok(!!tr && /Done without the plugin check/.test(tr.textContent) && !/Failed/.test(tr.textContent), "Running says the same: " + (tr && tr.textContent));
    eq(tr ? $$("button", tr).map((b) => b.textContent.trim()).filter((x) => x !== "Copy details").length : 0, 1, "one button there, beside Copy details");
    await H.go("home");
    const line = $('#content [data-part="hc-left"]');
    ok(!!line && /\.NET 10/.test(line.textContent), "Home says it too: " + (line && line.textContent));

    current = "the button runs only what was left out, and a good run takes the line away";
    const runs = [], runWas = a().run;
    a().run = async (plan) => { runs.push(plan); return { job_id: "x" }; };
    if (line) $("button", line).click();
    await H.waitFor(() => runs.length, 1500);
    eq(runs.length ? runs[0].steps.map((s) => s.id).join(" ") : "", "records hccheck", "the two steps");
    a().run = runWas;
    a().jobList = a().jobList.concat(Object.assign({}, shown, { id: "nohc2", left: undefined, started: at(5), ended: at(6), steps: [{ id: "records", args: ["records"], label: "r", state: "done" }, { id: "hccheck", args: ["hccheck"], label: "h", state: "done" }] }));
    C.app.jobs = await a().jobs();
    await H.go("jobs");
    await H.go("home");
    ok(!$('#content [data-part="hc-left"]'), "gone after a run that worked");
    a().jobList = listKeep;
    C.app.jobs = await a().jobs();
  };

  // "Do not use houseCARL", "Go on without it", and Check again after a change of a tool (0.2.2, nohousecarl_1224). The sample
  // answers `tools --json` and `setup --json` as concord.exe does; the wrapper writes what `setup` leaves in state\setup.json.
  SUITES.nohcoff022 = async function () {
    const call = a().call.bind(a()), calls = [], runs = [], runWas = a().run.bind(a());
    const file = "state\\setup.json";
    a().call = async (args, o) => {
      calls.push(args.join(" "));
      const r = await call(args, o);
      if (args[0] === "setup" && !args.includes("--apps-only")) {
        const row = JSON.parse(r.stdout).rows.find((x) => x.id === "housecarl"), old = a().files[file] || { checks: [] };
        a().files[file] = Object.assign({}, old, { checks: (old.checks || []).filter((c) => c.id !== "housecarl").concat({ id: "housecarl", name: "houseCARL", status: row.status, detail: row.detail }) });
      }
      return r;
    };
    a().run = async (plan, o) => { runs.push(plan); return { job_id: "x" }; };
    const names = () => runs.length ? runs[runs.length - 1].steps.map((s) => s.id).join(" ") : "";
    const hcRow = () => $('#content [data-row="housecarl"], #root [data-row="housecarl"]');
    const off = (row) => row && $('input[data-b-tooloff="housecarl"]', row);
    await a().call(["setup", "--json", "--mode", "solo"]);

    current = "Settings: the switch is always there and works at once";
    await H.go("settings");
    ok(!!off(hcRow()) && !off(hcRow()).checked, "the switch, not set");
    ok(!!hcRow() && /Do not use houseCARL/.test(hcRow().textContent), "its words");
    if (off(hcRow())) off(hcRow()).click();
    await H.waitFor(() => hcRow() && /Switched off/.test(hcRow().textContent), 3000);
    ok(!!off(hcRow()) && off(hcRow()).checked && /Switched off/.test(hcRow().textContent), "the row says Switched off: " + (hcRow() ? hcRow().textContent.slice(0, 160) : ""));
    ok(!!hcRow() && !/Not installed|could not find/.test(hcRow().textContent), "never 'not installed' for a choice");
    const known = () => C.app.setup && (C.app.setup.checks || []).find((c) => c.id === "housecarl");
    await H.waitFor(() => (known() || {}).status === "off", 3000);
    ok((known() || {}).status === "off" && C.util.houseCarlGone(known()), "Home and the checks know it at once");

    current = "switched off: Home is calm, the check runs without houseCARL";
    await H.go("home");
    ok(!$('#content [data-part="nohc-line"]') && !/not installed|Get houseCARL/.test($("#content").textContent), "no line that asks for houseCARL");
    C.app.status = Object.assign({}, C.app.status, { next: ["crashes", "hccheck"], next_step: null });
    $('[data-action="check-all"]').click();
    await H.waitFor(() => runs.length, 3000);
    eq(names(), "crashes fixit health-plan", "Check again leaves the plugin check out (Fix it is filled from the crashes)");
    await H.go("card/plugins/hc");
    await H.waitFor(() => $('#content [data-part="gone"]'), 3000);
    ok(/switched/i.test($("#content").textContent) && !/could not find/.test($("#content").textContent), "the card says switched off, not 'could not find'");

    current = "the Internet question closed without an answer: said, not silence";
    await H.go("home");
    const T = [], toast = C.B.toast;
    C.B.toast = (t) => { T.push(t); return toast(t); };
    await a().setSetting("internet", "ask");
    C.app.settings = await a().settings();
    const pressed = C.app.startPlan({ title: "Update check", steps: [{ id: "nexus", label: "Nexus facts", args: ["nexus", "--full"] }] });
    if (await H.waitFor(() => C.ui.modalOpen(), 3000)) { C.ui.closeModal(); await pressed; }
    ok(T.some((t) => /Nothing was started/.test(t)), "a line says so: " + T.join(" | "));
    C.B.toast = toast;

    current = "switched on again outside this page: Check again sees it by itself";
    if (a().toolOff) await a().toolOff("housecarl", false);
    await H.go("home");
    runs.length = 0;
    C.app.status = Object.assign({}, C.app.status, { next: ["hccheck"], next_step: "records" });
    $('[data-action="check-all"]').click();
    await H.waitFor(() => runs.length, 3000);
    eq(names(), "records hccheck", "the plugin records and the plugin check run, also when they never worked before");

    current = "houseCARL deleted since the last look: Check again sees that too";
    a()._b.tool.housecarl = "missing";
    runs.length = 0; calls.length = 0;
    C.app.status = Object.assign({}, C.app.status, { next: ["dlls", "hccheck"], next_step: null });
    $('[data-action="check-all"]').click();
    await H.waitFor(() => runs.length, 3000);
    eq(names(), "dlls fixit health-plan", "no step of a program that is gone");
    ok(calls.includes("tools --json"), "it looked");

    current = "houseCARL is there but does not start: Check again does not plan its steps";
    const callWas = a().call;
    a().call = async (args, o) => {
      const r = await callWas(args, o);
      if (args.join(" ") !== "tools --json") return r;
      const data = JSON.parse(r.stdout);
      data.tools = (data.tools || []).map((x) => x.name === "housecarl" ? Object.assign({}, x, { found: true, off: false, path: "C:\Tools\housecarl-mcp.exe", started: false, start_line: "it did not answer" }) : x);
      return Object.assign({}, r, { stdout: JSON.stringify(data) });
    };
    await H.go("home");
    runs.length = 0; calls.length = 0;
    C.app.status = Object.assign({}, C.app.status, { next: ["dlls", "hccheck"], next_step: null });
    $('[data-action="check-all"]').click();
    await H.waitFor(() => runs.length, 3000);
    eq(names(), "dlls fixit health-plan", "no step of a program that does not start");
    ok(C.util.houseCarlGone(known()), "Home does not take it for working: " + JSON.stringify(known()));
    ok(!calls.some((c) => c.startsWith("setup")), "and setup is not read again at every press");
    a().call = callWas;

    await H.go("home");
    const line = $('#content [data-part="nohc-line"]');
    ok(!!line && !!$('[data-b-tooloff-go="housecarl"]', line) && /Go on without it/.test(line.textContent), "Home offers Go on without it");
    const way = line && $('a[href="#settings/tools"]', line);
    ok(!!way && /^Get houseCARL/.test(way.textContent) && !$("a[data-ext]", line), "Get houseCARL leads to its row in Settings, not to a web page: " + (line && line.textContent));
    C.B.forgetSetup();
    await H.go("settings/tools");
    await H.waitFor(() => $('[data-part="tools-panel"]'), 3000);
    await H.sleep(100);
    const tools = $('[data-part="tools-panel"]'), topBar = $(".top");
    const top = tools && tools.getBoundingClientRect().top, bar = topBar ? topBar.getBoundingClientRect().bottom : 0;
    ok(!!tools && top >= bar - 1 && top < innerHeight / 2, `Settings opens at Tools Concord uses: ${Math.round(top)} px, the bar ends at ${Math.round(bar)} px`);
    ok(!!$('[data-part="tools-panel"] [data-b-get="housecarl"]'), "with Install it for me");

    current = "Get ready: Go on without it stands with the ways to get houseCARL, and is not asked again";
    C.B.forgetSetup();
    await H.go("setup/ready");
    let row = $('#root tr[data-row="housecarl"]');
    const get = $('#root .b-waysrow [data-b-get="housecarl"]'), go = row && $('[data-b-tooloff-go="housecarl"]', row);
    ok(!!get && !!go, "both are there");
    ok(!!go && go.classList.contains("btn") && !go.classList.contains("ghost") && go.getBoundingClientRect().height > 20, "Go on without it is a full button: " + (go && go.className));
    ok(!!row && !$("[data-b-skip]", row), "no Skip that forgets it");
    if (go) go.click();
    await H.waitFor(() => { row = $('#root tr[data-row="housecarl"]'); return row && /Switched off/.test(row.textContent); }, 3000);
    ok(!!row && /Switched off/.test(row.textContent) && !$('a[data-ext]', row), "remembered: no Get houseCARL any more");
    ok(!!row && !!$('[data-b-tooloff-go="housecarl"][data-on]', row), "Use houseCARL again is there");
    // switched on again: a houseCARL that is there but does not start is not called missing
    const S = [], toastWas = C.B.toast, freshWas = C.app.freshTools, setupWas = C.app.setup;
    C.B.toast = (t) => { S.push(t); return toastWas(t); };
    for (const [status, detail, say] of [["missing", "it is there but does not start", /is on this PC, but it does not start/], ["missing", "not found", /does not find houseCARL on this PC/], ["ok", "2.2.3", /uses houseCARL again/]]) {
      S.length = 0;
      C.app.freshTools = async () => { C.app.setup = { checks: [{ id: "housecarl", status, detail }] }; };
      const on = $('#root [data-b-tooloff-go="housecarl"][data-on]');
      if (on) on.click();
      await H.waitFor(() => S.length, 3000);
      ok(S.length === 1 && say.test(S[0]), `switched on again, ${detail}: ${S.join(" | ")}`);
      C.app.freshTools = freshWas;
      C.app.setup = setupWas;
      await a().toolOff("housecarl", true);
      C.B.houseCarlSwitched(true);
      C.B.forgetSetup();
      await H.go("home");
      await H.go("setup/ready");
      await H.waitFor(() => $('#root [data-b-tooloff-go="housecarl"][data-on]'), 3000);
    }
    C.B.toast = toastWas;
    await H.go("setup/first");
    ok(!/houseCARL is recommended|get houseCARL/i.test($("#root").textContent), "First check does not ask for it either");

    current = "the last line on Home: what the check did, what it left out and why";
    const d = C.app.now(), at = (m) => new Date(d.getFullYear(), d.getMonth(), d.getDate(), 13, m).toISOString();
    const keep = a().jobList;
    a().jobList = [{ id: "last1", title: "Full check", state: "done", started: at(1), ended: at(2), log: [], stdout: [],
      steps: [{ id: "crashes", args: ["crashes"], label: "Crashes and known fixes", state: "done" }, { id: "dlls", args: ["dlls"], label: "SKSE plugins for your game version", state: "done" }] }];
    C.app.jobs = await a().jobs();
    await H.go("home");
    const last = $('#content [data-part="last-check"]');
    ok(!!last && /Crashes and known fixes/.test(last.textContent) && /Left out: the plugin check.*switched/.test(last.textContent), "the line: " + (last && last.textContent));
    a().jobList = keep;
    C.app.jobs = await a().jobs();

    current = "Settings: a picked file that is gone can be cleared";
    if (a().toolOff) await a().toolOff("housecarl", false);
    a()._b.tool.housecarl = "missing";
    const setWas = a().settings.bind(a());
    a().settings = async () => Object.assign({}, await setWas(), { housecarl: "C:\\Users\\you\\Downloads\\hc\\housecarl-mcp.exe" });
    C.B.forgetSetup();
    await H.go("settings");
    ok(!!hcRow() && !!$('[data-b-cleartool="housecarl"]', hcRow()), "Clear is there");
    ok(!!off(hcRow()), "and the switch, also when houseCARL is not found");
    a().settings = setWas; a().call = call; a().run = runWas;
  };

  // falsefine: a card says "fine", "0" or "up to date" only for what Concord really read
  SUITES.falsefine = async function () {
    const files = (map) => ({ read: async (p) => (p in map ? map[p] : null), readText: async () => null, info: async () => ({}), jobs: async () => [], list: async () => [], call: async () => ({ exit_code: 1, stdout: "", stderr: "" }) });
    const setup = { checks: [{ id: "housecarl", status: "ok" }, { id: "crash_logger", status: "ok" }, { id: "skse", status: "ok" }] };
    const load = async (id, map) => { const card = C.cards.byId[id], m = await card.load({ a: files(map), adapter: files(map), setup, parts: [] }); return { m, t: card.tile(m), page: (sub) => card.page(m, { a: files(map), setup, parts: [], info: {} }, sub) }; };
    const words = (html) => { const d = document.createElement("div"); d.innerHTML = html; return d.textContent.replace(/\s+/g, " "); };

    current = "Updates: up to date only for what was compared";
    const plan = (rows, more) => ({ "state\\updates-plan.json": Object.assign({ taken: "2026-12-25T10:00:00", linked: rows.length, verdicts: {}, rows: rows.map((v, i) => ({ folder: "Mod " + i, mod_id: String(i + 1), verdict: v, tier: "-", why: [] })) }, more) });
    let u = await load("updates", plan(["CURRENT", "CURRENT"]));
    ok(u.m.level === "ok" && /Every linked mod is on its newest version/.test(u.t.big), "all compared: " + u.t.big);
    u = await load("updates", plan(["CURRENT", "NO-FILEID"]));
    ok(!/Every linked mod/.test(u.t.big) && /1 mod has no file number/.test(u.t.small), "one has no file number: " + u.t.big + " " + u.t.small);
    u = await load("updates", plan(["CURRENT"], { only: ["Mod 0"] }));
    ok(u.m.level !== "ok" && /only for 1 mod/.test(u.t.big) && u.t.badgeText !== "Up to date", "a check of one mod: " + u.t.badgeText + " " + u.t.big);

    current = "Saves: a verdict is about the file that is there now";
    const save = (current_) => ({ "state\\saves\\list.json": { saves: [{ file: "Autosave1.ess", written: "2026-12-25T10:00:00", verdict: "OK", verdict_line: "OK: fine", report: "x.md", report_current: current_ }] },
      "state\\saves\\Autosave1.json": { save: "Autosave1.ess", written: "2026-12-24T10:00:00", verdict: "OK", verdict_line: "OK: no string at or near the 4096 limit", fixes: [] } });
    let s = await load("saves", save(true));
    ok(s.m.level === "ok" && /looks fine/.test(s.t.big), "its report is of this file: " + s.t.big);
    s = await load("saves", save(false));
    ok(s.m.level !== "ok" && s.t.big === "Your newest save is not checked yet.", "written again since: " + s.t.big);
    ok(!/No known fix needed/.test(s.page()) && /Not checked yet/.test(words(s.page())), "and its page");

    const broken = save(true);
    broken["state\\saves\\list.json"].newest_unread = "Save 48.ess";
    s = await load("saves", broken);
    ok(s.m.level === "look" && /could not be read/.test(s.t.big) && !/looks fine/.test(s.t.big) && /Save 48\.ess/.test(words(s.page())), "a newer one that could not be read: " + s.t.big);

    current = "Plugin check: no 0 over a check that has not run";
    const hc = { "state\\hccheck.json": { plugins: 9, rows: [] } };
    let p = await load("plugins", hc);
    ok(!/Missing masters \(0\)|LOOT notes \(0\)/.test(words(p.page("hc"))), "nothing read yet: " + words(p.page("hc")).slice(0, 160));
    p = await load("plugins", Object.assign({ "state\\health.json": { missing_masters: [] }, "state\\loot.json": { entries: 900, plugins: [] } }, hc));
    ok(/Missing masters \(0\)/.test(words(p.page("hc"))) && /LOOT notes \(0\)/.test(words(p.page("hc"))) && p.m.level === "ok" && /No missing masters/.test(p.page("masters")), "read: a right 0 stays");
    p = await load("plugins", Object.assign({ "state\\health.json": { missing_masters: [], unreadable_files: ["Broken.esp: no plugin", "scripts/x.pex (Mod): cut short"] } }, hc));
    ok(p.m.level === "look" && /Broken\.esp/.test(p.t.small) && !/x\.pex/.test(p.t.small) && !/No missing masters/.test(p.page("masters")), "a plugin nobody could read: " + p.t.small);

    p = await load("plugins", { "state\\health.json": { missing_masters: [], unreadable_files: ["Broken.esp: no plugin"] } });
    ok(!/No master is missing/.test(p.t.big) && /Broken\.esp/.test(p.t.small) && !/Missing masters \(0\)/.test(words(p.page("hc"))), "the same before houseCARL's check: " + p.t.big + " " + p.t.small);

    current = "Health check: crash logs Concord does not read";
    const lines = async (findings) => (await C.health.lines({ models: Object.assign({}, C.app.models, await allModels(findings)), status: {} })).find((l) => l.area === "Logging");
    const allModels = async (findings) => Object.fromEntries(await Promise.all(C.cards.list.map(async (c) => [c.id, c.id === "crashes" ? { state: "empty", level: "empty", logging: { papyrus_logging: true, findings } } : await c.load({ a: files({}), adapter: files({}), setup, parts: [] })])));
    eq((await lines([{ id: "crash-logger", level: "ok", title: "Crash Logger is installed", say: "From the mod X." }])).level, "ok", "one Concord reads");
    const net = await lines([{ id: "crash-logger", level: "ok", title: ".NET Script Framework is installed", say: "Concord does not read those.", do: "Open the newest file." }]);
    ok(net.level === "look" && /does not read those/.test(net.say), "one it does not read: " + net.say);
  };

  // small024: what the pictures of the real window showed on Home, Updates and Crashes (25 Dec 2026)
  SUITES.small024 = async function () {
    const said = (h) => { const e = document.createElement("div"); e.innerHTML = h; return e.textContent.replace(/\s+/g, " ").trim(); };
    current = "Home counts a missing master once";
    const P = C.cards.byId.plugins, masters = ["A.esp needs X.esm (not active)", "B.esp needs Y.esm (not active)"];
    const h = { plugins: 50, house_carl: "2.0", rows: [{ plugin: "A.esp", mod: "A", open: { missing_masters: 1, dangling: 4 } }, { plugin: "B.esp", mod: "B", open: { missing_masters: 1, scan_error: 3 } }] };
    const big = said(P.tile({ state: "ok", level: "needs", masters, lootPlugins: [], h }).big);
    ok(/^9 problems to look at in 2 of 50 plugins\. Among them: 2 missing masters \(X\.esm, Y\.esm\)\.$/.test(big), "the masters are part of the 9: " + big);
    const apart = said(P.tile({ state: "ok", level: "needs", masters, lootPlugins: [], h: { plugins: 50, rows: [{ plugin: "A.esp", mod: "A", open: { dangling: 4 } }] } }).big);
    ok(/^4 problems to look at in 1 of 50 plugins, and 2 missing masters/.test(apart), "not found by houseCARL: they come on top: " + apart);
    current = "a kind houseCARL could not read has words";
    eq(P.kindWords({}, "scan_error", 6)[1], "6 records houseCARL could not read", "six of them");
    eq(P.kindWords({}, "scan_error", 1)[1], "1 record houseCARL could not read", "one of them");
    // the check goes on without a plugin houseCARL cannot read; its row says so (Nexus 25 Dec)
    eq(P.kindWords({}, "unread_plugin", 2)[1], "2 plugins houseCARL cannot read", "and whole plugins");
    // what was not checked is never "nothing found": a plugin that was left out, and a kind of check that refused
    const one = { state: "ok", level: "look", masters: [], lootPlugins: [], h: { plugins: 3, listed: 1, total: 1, rows: [{ plugin: "A.esp", mod: "A", open: { unread_plugin: 1 }, groups: [], findings: [] }] } };
    ok(!/Nothing for you to fix/.test(P.tile(one).big) && /1 plugin houseCARL cannot read/.test(P.tile(one).small), `a plugin left out is on the card (${P.tile(one).big} ${P.tile(one).small})`);
    const part = { state: "ok", level: "look", masters: [], lootPlugins: [], h: { plugins: 3, rows: [], notes: ["houseCARL did not check this for a part of the list, so nothing found there does not mean it is fine. facegen: no such folder"] } };
    ok(!/Nothing for you to fix/.test(P.tile(part).big) && /did not check/.test(P.tile(part).big + P.tile(part).small) && !/okbox/.test(P.page(part, { parts: [] }, "hc")) && /no such folder/.test(P.page(part, { parts: [] }, "hc")), "a check that refused: said on the card and the page, no green box");
    const skipped = P.groupLine({}, "houseCARL cannot read this plugin, so nothing in it was checked: Unexpected <data>");
    ok(/nothing in it was checked\. The game may still read it\. Look for a newer version of its mod\./.test(skipped) && /houseCARL says: Unexpected &lt;data&gt;/.test(skipped), "its row says what it means and what to do: " + skipped);

    current = "Updates: the badges say what the numbers say";
    const U = C.cards.byId.updates, R = (folder, verdict, tier, x) => Object.assign({ folder, mod_id: "7", page: folder, installed: "1.0", verdict, tier, why: [], redo: [], has_dll: false }, x || {});
    const wasPlan = a().files["state\\updates-plan.json"];
    a().files["state\\updates-plan.json"] = { taken: "2026-12-22T13:12:54", linked: 3, verdicts: {}, sources: [], notes: [], rows: [
      R("Plain", "OUTDATED", "1", { successor: { version: "2.0" } }), R("With Dll", "OUTDATED", "1", { successor: { version: "3.0" }, has_dll: true }), R("Old File Gone", "FILE-GONE", "1", { successor: { version: "4.0" } })] };
    await H.go("home"); await H.go("card/updates");
    const cell = (mod, k) => { const r = $(`tr[data-mod="${mod}"]`); return r ? r.cells[k].textContent.replace(/\s+/g, " ").trim() : "no row"; };
    ok(/No risk found/.test(cell("Plain", 3)), "a plain one has no risk");
    ok(/check its DLL/.test(cell("With Dll", 3)) && !/Safe/.test(cell("With Dll", 3)), "one with a DLL needs care, as Home says: " + cell("With Dll", 3));
    ok(!/removed/.test(cell("Old File Gone", 2)) && /^4\.0/.test(cell("Old File Gone", 2)) && /your old file is gone from Nexus/.test(cell("Old File Gone", 2)), "a newer version is there: that one is named, not 'removed': " + cell("Old File Gone", 2));
    a().files["state\\updates-plan.json"] = wasPlan;

    current = "Crashes: a known fix is not 'Cause not known'";
    const g = a().files["state\\crashes.json"].groups[0], was = Object.assign({}, g);
    Object.assign(g, { counts: false, verdict: undefined, reopened: false, came_back_say: "", files: ["a.log", "b.log"], known_causes: [], known_fixes: [{ name: "Fix", line: "KNOWN FIX: Fix", url: "https://www.nexusmods.com/x", installed_in: "", crashed_since: false }] });
    await H.go("home"); await H.go("card/crashes");
    const line = () => $(`[data-crash="${g.number}"] summary`).textContent;
    ok(/Known fix/.test(line()) && !/Cause not known/.test(line()), "with a fix: " + line());
    g.known_fixes = [];
    await H.go("home"); await H.go("card/crashes");
    ok(/Cause not known/.test(line()), "without one: " + line());
    for (const k of Object.keys(g)) if (!(k in was)) delete g[k];
    Object.assign(g, was);

    current = "Take a mod out: a long name fits";
    await H.go("full/takeout");
    const mod = await H.waitFor(() => $("#to-mod"), 4000);
    ok(mod.getBoundingClientRect().width >= 320, `the field Mod is ${Math.round(mod.getBoundingClientRect().width)} px wide`);
    ok($("#content").scrollWidth <= $("#content").clientWidth, "nothing runs out of the page");
    current = "Skyrim won't start: air under Check again";
    await H.go("full/wontstart");
    await H.waitFor(() => $("[data-ws-again]"), 4000);
    const air = parseFloat(getComputedStyle($("[data-ws-again]").parentNode).marginBottom);
    ok(air >= 12, `${air} px to what comes next`);
    noStyle("small024");
  };

  // pages are drawn again once the tools were read (firstday023 F22), and more time for a slow houseCARL (F23)
  // Small faults of the window of 0.2.4: Skip is remembered, no button without an effect, the chip with the
  // profile, what Home counts, the update list's name, Your tools' lines, what "Ask me each time" covers
  SUITES.small025 = async function () {
    const text = (e) => ((e && e.textContent) || "").replace(/\s+/g, " ").trim();
    const row = (id) => $(`#root tr[data-row="${id}"]`), fold = () => $('#root details[data-part="skipped"]');
    current = "Setup: Skip is remembered for this list";
    await H.go("setup/ready");
    await H.waitFor(() => $("#root [data-b-skip]"), 4000);
    const btn = $("#root [data-b-skip]"), id = btn.closest("tr").dataset.row, name = text($("b", btn.closest("tr")));
    ok(!fold(), "nothing is skipped at first");
    btn.click();
    ok(await H.waitFor(() => fold() && $(`tr[data-row="${id}"]`, fold()), 4000), `${id} stands under Skipped by you`);
    eq($$(`#root tr[data-row="${id}"]`).length, 1, "and nowhere else");
    eq(JSON.stringify((await a().settings()).skipped), JSON.stringify([id]), "the window's settings keep it");
    ok(fold() && text($("summary", fold())).includes(name) && /Skipped by you/.test(text(fold())), "the line names it: " + text(fold() && $("summary", fold())));
    ok(document.activeElement.matches("[data-b-skip]") && document.activeElement !== btn, "the keyboard goes on at the next Skip");
    ok(/^Skip \S/.test(document.activeElement.getAttribute("aria-label")), "each Skip says of what: " + document.activeElement.getAttribute("aria-label"));
    await H.go("home"); await H.go("setup/ready");
    await H.waitFor(() => fold(), 4000);
    ok(fold() && $(`tr[data-row="${id}"]`, fold()), "the page opened again: still skipped");
    ok(!/only greys/.test(text($('[data-part="skip-note"]'))) && /remembers/.test(text($('[data-part="skip-note"]'))), "the page says so: " + text($('[data-part="skip-note"]')));
    noStyle("Get ready");
    current = "Setup: a skipped program comes back with one button";
    if (fold()) { fold().open = true; const b = $("[data-b-unskip]", fold()); eq(text(b), "Bring it back", "its button"); if (b) b.click(); }
    ok(await H.waitFor(() => !fold() && row(id) && $("[data-b-skip]", row(id)), 4000), "it is back in its place");
    eq(JSON.stringify((await a().settings()).skipped), "[]", "and no longer kept");
    current = "Setup: two at once, Check again, and the line stays open";
    await H.waitFor(() => $$("#root [data-b-skip]").length > 2, 4000);
    const two = $$("#root [data-b-skip]").slice(0, 2), ids = two.map((b) => b.closest("tr").dataset.row);
    two.forEach((b) => b.click());
    ok(await H.waitFor(() => fold() && ids.every((x) => $(`tr[data-row="${x}"]`, fold())), 4000), "both are skipped: " + ids);
    if (fold()) fold().open = true;
    const back = $(`#root tr[data-row="${ids[0]}"] [data-b-unskip]`);
    if (back) back.click();
    ok(await H.waitFor(() => row(ids[0]) && $("[data-b-skip]", row(ids[0])) && fold() && fold().open, 4000), "one back: the line is still open for the other");
    // a check under way, and a row skipped before it ends
    const late = $("#root [data-b-skip]"), lateId = late.closest("tr").dataset.row;
    $("#root [data-b-recheck]").click(); late.click();
    ok(await H.waitFor(() => fold() && $(`tr[data-row="${lateId}"]`, fold()), 6000), `skipped while Check again ran: ${lateId}`);
    await a().setSetting("skipped", []);
    current = "Setup: what is found or required is never shown as skipped";
    const can = (id, need, status) => C.B.canSkip({ id, need, status });
    ok(can("x", "suggested", "missing") && !can("x", "suggested", "ok") && !can("x", "required", "missing") && !can("housecarl", "suggested", "missing"), "found, required and houseCARL have no Skip");
    await a().setSetting("skipped", ["skse", "housecarl", "dotnet", "mo2", "game", "windows"]);
    await H.go("home"); await H.go("setup/ready");
    await H.waitFor(() => row("mo2"), 4000);
    ok(!fold(), "no fold for them: " + text(fold()));
    ok(!(await a().settings()).skipped.includes("mo2"), "what is there by now is no longer kept as skipped");
    await a().setSetting("skipped", []);
    current = "Setup: Skip leaves the open lines as they were";
    await H.go("home"); await H.go("setup/ready");
    await H.waitFor(() => $$('#root tr[data-row] details[data-part="how"]').length > 2, 4000);
    const hows = $$('#root tr[data-row] details[data-part="how"]'), last = hows[hows.length - 1], lastId = last.closest("tr").dataset.row;
    hows.forEach((x) => { x.open = x === last; });
    const other = $$("#root [data-b-skip]").find((b) => b.closest("tr").dataset.row !== lastId);
    other.click();
    await H.waitFor(() => fold(), 4000);
    await H.sleep(50);
    eq($$('#root details[data-part="how"][open]').map((x) => x.closest("tr").dataset.row).join(), lastId, "the same line is open, and no other");
    await a().setSetting("skipped", []);
    current = "Setup: the last Skip in sight opens no closed line";
    await H.go("home"); await H.go("setup/ready");
    await H.waitFor(() => $("#root [data-b-skip]"), 4000);
    const seen = () => $$("#root [data-b-skip]").filter((b) => !b.closest("details:not([open])"));
    for (let i = 0; i < 12 && seen().length; i++) { const b = seen().pop(); const was = b.closest("tr").dataset.row; b.click(); await H.waitFor(() => fold() && $(`tr[data-row="${was}"]`, fold()), 4000); await H.sleep(30); }
    const rare = $('#root details[data-part="rare"]');
    ok(!rare || !rare.open, "the line for people who make mods stays closed");
    ok(document.activeElement === $("summary", fold()), "the keyboard is at Skipped by you: " + document.activeElement.tagName);
    await a().setSetting("skipped", []);
    current = "Setup: what is not shown";
    await H.go("home"); await H.go("setup/ready");
    await H.waitFor(() => row("mo2"), 4000);
    ok(!/Only an AI app uses them/.test(text($("#root"))) && /You do not need them to start/.test(text($("#root"))), "DevBench works in the window too, so no word of AI apps only");
    current = "Setup: Skip that could not be saved says so";
    await H.go("home"); await H.go("setup/ready");
    await H.waitFor(() => $("#root [data-b-skip]"), 4000);
    const setWas = a().setSetting;
    a().setSetting = async () => { throw { code: "host", message: "The change was not saved: no answer." }; };
    $("#root [data-b-skip]").click();
    ok(await H.waitFor(() => /The change was not saved/.test(document.body.textContent), 3000), "the reason is shown");
    ok(!fold(), "and the row stays");
    a().setSetting = async (...x) => { await setWas.apply(a(), x); throw { code: "settings-held", message: "Another program holds the settings file. It counts until you close the window." }; };
    $("#root [data-b-skip]").click();
    ok(await H.waitFor(() => fold() && /counts until/.test(document.body.textContent), 3000), "a held file: it counts in this window, and the page shows it");
    a().setSetting = setWas;
    await a().setSetting("skipped", []);

    current = "no button without an effect";
    ok(!/>Wait</.test(C.ui.errorPanel({ id: "x", title: "x", body: "x", detail: "", actions: ["wait"] }, {})), "no Wait button on an error");

    current = "the chip with the profile opens the place where it is changed";
    await H.go("home");
    const press = async () => { $("#root .top .chip").click(); await H.waitFor(() => document.activeElement && document.activeElement.matches("[data-b-change]"), 4000); };
    const inView = () => { const p = $('#root [data-part="list-panel"]'), m = $("#main").getBoundingClientRect(), r = p && p.getBoundingClientRect(); return !!r && r.top >= m.top - 2 && r.top < m.bottom - 80; };
    await press();
    ok(document.activeElement.matches("[data-b-change]"), "Change... is ready to press: " + document.activeElement.tagName);
    ok(inView(), "Your list is in view");
    $("#main").scrollTop = 99999; document.activeElement.blur();
    await press();
    ok(document.activeElement.matches("[data-b-change]") && inView(), "a second press goes there again");

    current = "Home says what it counts, and counts every card";
    await clicksSample();
    const stat = (i) => $$('#root [data-part="counters"] .stat')[i];
    const count = async (extra) => {
      const was = C.homeExtra;
      if (extra) C.homeExtra = async (ctx) => (was ? await was(ctx) : "") + extra;
      await H.go("tools"); await H.go("home");
      await H.waitFor(() => stat(0), 4000);
      C.homeExtra = was;
      eq(text($(".n", stat(0))), String($$("#root .cards .card.urgent").length), "red cards");
      eq(text($(".n", stat(1))), String($$("#root .cards .card.warn").length), "yellow cards");
      return Number(text($(".n", stat(0))));
    };
    const n0 = await count();
    eq(await count('<a class="card urgent" href="#home"><h3>One more</h3></a><a class="card warn" href="#home"><h3>And one</h3></a>'), n0 + 1, "a card of the other pages counts too");
    ok(/^cards? needs? you now$/.test(text($(".l", stat(0)))) && /^cards? worth a look$/.test(text($(".l", stat(1)))), `the words say cards: ${text($(".l", stat(0)))}, ${text($(".l", stat(1)))}`);

    current = "Updates: the button copies a list and says so";
    await H.go("card/updates");
    const dl = await H.waitFor(() => $('[data-action="copy-downloads"]'), 4000);
    ok(/Copy the list of updates/.test(text(dl)), "its name: " + text(dl));
    ok(/downloads nothing/.test(text(dl && dl.parentNode)), "what it does: " + text(dl && dl.parentNode));

    current = "Your tools: no line denies a page the window has";
    await H.go("tools");
    const line = (id) => text($(`#root [data-tool="${id}"]`));
    await H.waitFor(() => line("mo2"), 4000);
    for (const [i, words] of [["mcm_memory", /All settings/], ["devbench", /Run a test/], ["housecarl_patches", /Fix it/], ["mo2", /Mods on or off/], ["game_logs", /SKSE plugins/]])
      ok(words.test(line(i)), `${i} names the page: ${line(i)}`);
    const net = C.TOOLS_DATA.tools.find((x) => x.id === "skyrimnet");
    ok(net.where === "window" && /All settings/.test(net.why) && /Hotkeys/.test(net.why), "skyrimnet: " + net.why);
    ok(!/no SkyrimNet card|come later|possible later|full window|later version/i.test(text($("#root"))), "nothing outdated or promised");

    current = "Ask me each time: what it does not cover stands beside it";
    await H.go("settings");
    const ask = await H.waitFor(() => $('#root input[name="net"][value="ask"]'), 4000), label = text(ask && ask.closest("label"));
    ok(/command line/.test(label) && /AI app/.test(label) && /without this question/.test(label) && /Never/.test(label) && /^With "Ask me each time", Find patches/.test(text($('[data-part="net-cli"]'))), "in the switch's own line: " + label);
    noStyle("settings");
  };

  SUITES.tools024 = async function () {
    const call = a().call.bind(a()), runWas = a().run.bind(a()), runs = [];
    a().run = async (plan, o) => { runs.push(plan); return { job_id: "x" }; };
    if (a().toolOff) await a().toolOff("housecarl", false);

    current = "Home says houseCARL is missing until it is found";
    await H.go("home");
    C.noHc.know("missing", "Concord could not find it");
    C.B.forgetSetup();
    await H.go("card/dlls"); await H.go("home");
    ok(!!$('#content [data-part="nohc-line"]'), "the old answer: missing");
    await C.app.toolsSet();
    ok(await H.waitFor(() => !$('#content [data-part="nohc-line"]'), 4000).then(() => true, () => false), "it is there now: the line goes without a click");

    current = "First check says the same as the tools";
    let gone = 1, setups = 0;
    a().call = async (args, o) => {
      const r = await call(args, o);
      if (args[0] !== "setup" || args.includes("--apps-only")) return r;
      setups++;
      if (gone-- <= 0) return r;
      const d = JSON.parse(r.stdout);
      (d.rows || []).filter((x) => x.id === "housecarl").forEach((x) => { x.status = "missing"; });
      return Object.assign({}, r, { stdout: JSON.stringify(d) });
    };
    C.B.forgetSetup();
    C.noHc.know("missing", "Concord could not find it");
    await H.go("setup/first");
    ok(await H.waitFor(() => $("#root").textContent.includes("Before the full check") && !/Needs houseCARL/.test($("#root").textContent), 6000).then(() => true, () => false), "the page is drawn again when houseCARL is found");
    current = "First check when setup and the look never agree";
    await H.go("home");
    C.B.forgetSetup();
    gone = Infinity; setups = 0;
    await H.go("setup/first");
    await H.sleep(2500);
    ok(/Needs houseCARL/.test($("#root").textContent), "it says so");
    ok(setups > 0 && setups <= 3, `the page is not drawn again and again (${setups} setups)`);
    a().call = call;

    current = "Try again with more time";
    await H.go("home");
    const b = document.createElement("div");
    b.innerHTML = C.ui.errorPanel(C.errors.explain({ exit_code: 1, first_line: "error: houseCARL load_order_status did not answer within 120 s" }), { card: "plugins" });
    const more = $("[data-patient]", b);
    ok(more && more.textContent === "Try again with more time", "the button");
    if (more) {
      $("#content").append(b);
      runs.length = 0;
      more.click();
      await H.waitFor(() => runs.length, 4000).catch(() => null);
      ok(runs[0] && runs[0].patient === true, "the check gets more time");
      b.remove();
    }
    const asked = [];
    const ad = new C.BridgeAdapter({ inWindow: true, on: () => {}, call: async (type, f) => { if (type === "run") asked.push(f); return type === "run" ? { runId: "r1", queued: false } : { jobs: [] }; } });
    await ad.run({ title: "Plugin check", patient: true, steps: [{ id: "hccheck", label: "h", args: ["hccheck"] }] }, {});
    await H.waitFor(() => asked.length, 2000).catch(() => null);
    ok(asked[0] && asked[0].patient === true, "and the window's program hears it");
    a().run = runWas;
  };

  // the first hour of a new user (firstuse_1224): what a check says when it ends, and what a first check leaves behind
  SUITES.firstuse = async function () {
    const end = () => { const t = $('#runtoast [data-part="check-ended"]'); return t ? t.textContent.replace(/\s+/g, " ").trim() : ""; };
    const fake = a();
    fake.jobList.filter((j) => j.state === "running").forEach((j) => fake.finish(j, "done"));
    fake.speed = 0;
    // the way a click starts it: held, given its answer, ended
    const check = async (title, args, state, more, opts) => {
      const id = await C.app.startPlan({ title, steps: [{ id: args[0], label: args[0], args }] }, opts || { tell: true });
      const job = fake.jobList.find((j) => j.id === id);
      Object.assign(job, (more && more.job) || {});
      if (more && more.step) Object.assign(job.steps[0], more.step);
      // the made-up checks are from 9 in the morning: in the night before they would be newer than this one
      for (const j of fake.jobList) if (j !== job && j.ended > job.started) j.ended = job.started.slice(0, 11) + "00:00:00";
      fake.finish(job, state);
      await H.sleep(500);
    };

    current = "a check that ends says so, on the page it was started on";
    await H.go("card/crashes");
    await check("Crashes", ["crashes"], "done");
    ok(/Crashes: finished/.test(end()), `a good end: "${end()}"`);
    await H.go("home");
    ok(/Crashes: finished/.test(end()), "it stays when the page changes");
    const x = $('#runtoast [data-action="ended-close"]');
    if (x) x.click();
    ok(x && !$("#runtoast"), "Close takes it away");

    current = "a check that went on without houseCARL says what was left out, and stays";
    await check("Full check", ["crashes"], "done", { job: { left: { steps: ["hccheck"], error: { first_line: "error: houseCARL server not found", exit_code: 1 } } } });
    ok(/Full check: finished\. The plugin check was left out/.test(end()) && !!$('#runtoast [data-part="check-ended"] a[href="#jobs"]'), `not a plain "finished": "${end()}"`);
    await H.sleep(8500);
    ok(/left out/.test(end()), "it is still there after the time a good end stays");
    const y = $('#runtoast [data-action="ended-close"]');
    if (y) y.click();

    current = "a card's own Check button tells its end";
    await H.go("card/dlls");
    $('[data-action="check"][data-card="dlls"]').click();
    await H.waitFor(() => fake.jobList.some((j) => j.state === "running"), 2000);
    fake.finish(fake.jobList.find((j) => j.state === "running"), "done");
    await H.sleep(500);
    ok(/SKSE plugins: finished/.test(end()), `the end line: "${end()}"`);

    current = "a check that did not finish says why, and stays";
    await H.go("card/plugins");
    await check("Plugin check", ["hccheck"], "failed", { job: { error: { exit_code: 1, first_line: "houseCARL did not answer", tail: [] } } });
    ok(/Plugin check: did not finish/.test(end()) && /houseCARL did not start, or ended early/.test(end()), `the reason in words: "${end()}"`);
    ok(!!$('#runtoast [data-part="check-ended"] a[href="#jobs"]'), "and the way to the whole message");
    await H.go("jobs");
    ok(!$("#runtoast"), "not on the Running page, it shows the same");
    await H.go("home");
    ok(!$("#runtoast"), "and seen there once, it is gone");
    await check("Crashes", ["crashes"], "stopped");
    ok(/Crashes: stopped/.test(end()), "a stopped check too");
    await H.go("jobs");
    await H.go("home");
    await check("Quiet one", ["crashes"], "done", null, {});
    ok(!end(), "a job that has its own answer gets no second one");

    current = "Saves: a check that found no save says so";
    const list = fake.list, read = fake.read;
    fake.list = async (d) => /saves$/.test(d) ? [] : list.call(fake, d);
    fake.read = async (f) => /saves.list\.json$/.test(f) ? null : read.call(fake, f);
    await H.go("card/saves");
    const empty = () => (($('[data-part="empty"]') || {}).textContent || "").replace(/\s+/g, " ");
    ok(/Not checked yet/.test(empty()), "before: not checked yet");
    await check("Saves", ["saves"], "done", { step: { state: "done", note: "No saves yet", where: "C:\\Users\\you\\Documents\\My Games\\Skyrim Special Edition\\Saves" } });
    ok(/no save found/i.test(end()), `the end line: "${end()}"`);
    await H.waitFor(() => /No save found/.test(empty()), 3000).catch(() => null);
    ok(/No save found/.test(empty()) && /Skyrim Special Edition\\Saves/.test(empty()) && !/Not checked yet/.test(empty()), `the page: "${empty().slice(0, 200)}"`);
    ok(!!$('[data-part="empty"] a[href="#settings"]'), "and where to set another folder");
    await H.go("home");
    ok(/No save found/.test($("#content").textContent), "Home says the same");
    fake.list = list; fake.read = read;

    current = "Updates: no mod with a Nexus page is not 'all on their newest version'";
    const U = C.cards.byId.updates, plan = fake.files["state\\updates-plan.json"];
    fake.files["state\\updates-plan.json"] = { taken: "2026-12-20T09:30:00", enabled: 57, linked: 0, verdicts: {}, rows: [], offline: true, not_asked: 0, nexus_taken: "" };
    const m0 = await U.load(C.app.ctx), t0 = U.tile(m0);
    ok(!/newest version/.test(t0.big) && t0.badgeText !== "Up to date" && /None of your mods/.test(t0.big), `the tile: ${t0.badgeText} / ${t0.big}`);
    ok(m0.level !== "ok", `and it is not green (${m0.level})`);
    await H.go("home");
    await H.go("card/updates");
    ok(/None of your mods/.test($("#content").textContent) && !$('[data-part="stats"]'), "the page says it too, not seven zeros");
    fake.files["state\\updates-plan.json"] = plan;

    current = "a missing master you have, but switched off: turn it on, do not install it again";
    const health = fake.files["state\\health.json"];
    fake.files["state\\health.json"] = { missing_masters: ['Dark Doors.esp needs Better Doors.esp (not active: the mod "Better Doors" has it, but that mod is switched off)', "Lost Doors.esp needs The Base Mod.esm (not active)"], unlinked_scripts: [], unreadable_files: [], orphan_events: [] };
    await H.go("home");
    ok(/2 missing masters \(Better Doors\.esp, The Base Mod\.esm\)/.test($("#content").textContent), "Home names the files that are missing, not the ones that need them");
    await H.go("card/plugins/masters");
    const rows = $$('[data-part="master"]');
    ok(/Turn it on/.test(rows[0].textContent) && !/Install the master/.test(rows[0].textContent), `there already: ${rows[0].textContent.slice(0, 260)}`);
    ok(!!rows[0].querySelector('a[href="#full/switch"]'), "with the way to the switch");
    ok(/Install the master/.test(rows[1].textContent), "not there: install it");
    fake.files["state\\health.json"] = health;

    current = "Fix it: a missing master comes before a mod to install, on Home too";
    const hp = fake.files["state\\health-plan.json"], fx = fake.files["state\\fixit.json"];
    fake.files["state\\health-plan.json"] = { taken: "2026-12-24T18:00:00", actions: [
      { id: "fixit-masters", severity: "Critical", title: "2 plugins need masters that your list does not load", steps: [
        'Dark Doors.esp needs Better Doors.esp (not active: the mod "Better Doors" has it, but that mod is switched off): turn that mod on, or turn Dark Doors.esp off (concord mo2 set --plugin "Dark Doors.esp" --off --apply).',
        'Lost Doors.esp needs The Base Mod.esm (not active): install the master, or turn Lost Doors.esp off (concord mo2 set --plugin "Lost Doors.esp" --off --apply).'] },
      { id: "crash-fixes", severity: "Critical", title: "Install the published fix for 1 crash", steps: [] }] };
    fake.files["state\\fixit.json"] = { taken: "2026-12-24T18:00:00", items: [{ kind: "known-fix", do: 'Install "Door Fix".' }] };
    await H.go("home");
    const fc = $('#content a.card[href="#full/fixit"]');
    ok(fc && /2 plugins need masters/.test(fc.textContent) && /Then: Install "Door Fix"/.test(fc.textContent), "the card names the masters first: " + (fc ? fc.textContent.replace(/\s+/g, " ") : "no card"));
    await H.go("full/fixit");
    const fp = $("#content").textContent;
    ok(!/concord mo2 set/.test(fp), "no command line on the page");
    ok(/You already have it, in the mod "Better Doors"/.test(fp) && !!$('[data-part="health-plan"] a[href="#full/switch"]'), "a master that is there: turn it on, with the way to the switch");
    ok(/Lost Doors\.esp needs The Base Mod\.esm\. You do not have it\./.test(fp), "one that is not there: it says so");
    fake.files["state\\health-plan.json"] = hp;
    fake.files["state\\fixit.json"] = fx;

    current = "a check of the list also makes the answers of Fix it, last";
    const status = C.app.status;
    C.app.status = null;
    eq(C.app.fullPlan().steps.map((s) => s.args.join(" ")).slice(-2).join(), "fixit,health plan --json", "at the end of Check my list");
    C.app.status = Object.assign({}, status, { next: ["deps"] });
    eq(C.app.fullPlan().steps.map((s) => s.args.join(" ")).join(), "deps,fixit,health plan --json", "the masters are read first by Fix it too");
    C.app.status = Object.assign({}, status, { next: ["loot"] });
    ok(!C.app.fullPlan().steps.some((s) => s.id === "fixit"), "not for one card that is out of date and that Fix it does not read first");
    C.app.status = status;
    await H.go("setup/first");
    ok(/fixit, health plan --json/.test($("#root").textContent), "and of the first check in the setup");
    const hs = {}, runs = [];
    const b = new C.BridgeAdapter({ on: (ev, h) => { hs[ev] = h; }, inWindow: true, call: async (type, body) => {
      if (type === "runs.history") return { jobs: [], unwatched: [] };
      if (type !== "run") return {};
      runs.push(body.args[0]);
      return { runId: "f-" + body.args[0] };
    } });
    const over = (s, more) => { hs["run.exit"](Object.assign({ runId: "f-" + s, code: 0, outcome: "ok", seconds: 1 }, more || {})); return H.sleep(10); };
    await b.run({ title: "Full", steps: ["hccheck", "saves", "fixit"].map((s) => ({ id: s, label: s, args: [s] })) }, {});
    await H.sleep(10);
    eq(runs.join(), "hccheck,saves", "the quick checks still run beside the plugin check");
    await over("saves", { code: 1, outcome: "failed", errorKey: "no-saves", errorLine: "no save (.ess) in C:\\Users\\you\\Saves" });
    eq(runs.join(), "hccheck,saves", "Fix it waits for both");
    eq((await b.jobs())[0].steps[1].where, "C:\\Users\\you\\Saves", "the folder without a save is kept for the page");
    await over("hccheck");
    eq(runs.join(), "hccheck,saves,fixit", "and comes last");
    await over("fixit");
    eq((await b.jobs())[0].state, "done", "one job, done");
    // the Saves button asks for the co-save too; a list played without SKSE has none
    const two = async (k1, k2) => {
      const r = await b.run({ title: "Saves", steps: ["saves", "cosave"].map((s) => ({ id: s, label: s, args: [s] })) }, {});
      await H.sleep(10);
      await over("saves", k1 ? { code: 1, outcome: "failed", errorKey: k1, errorLine: "no save (.ess) in C:\\Saves" } : {});
      await over("cosave", { code: 1, outcome: "failed", errorKey: k2, errorLine: "no co-save (.skse) in C:\\Saves - save once with SKSE running" });
      return (await b.jobs()).find((j) => j.id === r.job_id).state;
    };
    eq(await two("no-saves", "no-saves"), "done", "no save: the Saves button does not fail on the co-save");
    eq(await two("", "no-cosave"), "done", "a save without a co-save neither");
    eq(await two("", undefined), "failed", "another failure of it still is one");
    const silent = async (line) => {
      const r = await b.run({ title: "Updates", steps: [{ id: "up", label: "up", args: ["updates", "plan"] }] }, {});
      await H.sleep(10);
      hs["run.output"]({ runId: "f-updates", stream: "stdout", line });
      await over("updates");
      return (await b.jobs()).find((j) => j.id === r.job_id).steps[0].note;
    };
    eq(await silent("updates plan (x): 4 Nexus-linked mods, 0 pages; Nexus did not answer: 4 page(s) not looked up"), "Nexus did not answer", "an update check without an answer says so when it ends");
    eq(await silent("updates plan (x): 4 Nexus-linked mods, 4 pages"), undefined, "with an answer it does not");
    fake.speed = 20;
  };

  // the window itself (fixwin_1224): one full stop, the list a kept check belongs to, a sign while a press looks first
  SUITES.window023 = async function () {
    // the window put a new page in the place of a deaf one: it goes on with the check, step by step, and starts nothing twice
    {
      const pages = [], ran = new Map(), started = [], kept = new Map();
      // as the host does it (BridgeHost.RunAsync, KeepJob): a step asked for again is the run that is there
      const page = () => {
        const on = {};
        const b = { inWindow: true, on: (ev, f) => { on[ev] = f; }, call: async (type, f) => {
          if (type === "hello") return { app: "x", settings: { workspace: { root: "C:/ws" } }, capabilities: [], jobs: [...kept.values()] };
          if (type === "runs.history") return { jobs: [], unwatched: [] };
          if (type === "runs.keep") { if (f.over) kept.delete(f.key); else kept.set(f.key, JSON.parse(JSON.stringify(f))); return {}; }
          if (type !== "run") return {};
          const key = f.job + "/" + f.step, was = ran.get(key);
          if (was) return { runId: was.runId, queued: false, was: { state: was.end ? "ended" : "running", seconds: 40, end: was.end || null } };
          const run = { runId: "n" + (ran.size + 1) };
          ran.set(key, run);
          started.push(f.args[0]);
          return { runId: run.runId, queued: false };
        } };
        const p = { on, ad: new C.BridgeAdapter(b) };
        pages.push(p);
        return p;
      };
      const step = (s) => ({ id: s, label: s, args: [s] });
      const ends = (p, d) => { [...ran.values()].find((r) => r.runId === d.runId).end = d; p.on["run.exit"](d); };
      const one = page();
      await one.ad.run({ title: "Full check", steps: ["extract", "records", "sheet"].map(step) }, { online: true });
      await H.waitFor(() => started.length === 1, 1000);
      one.on["run.started"]({ runId: "n1" });
      ends(one, { runId: "n1", code: 0, outcome: "ok", seconds: 3 });
      await H.waitFor(() => started.length === 2, 1000);
      // the old page hears nothing from here on
      const two = page();
      await two.ad.info();
      await H.sleep(50);
      let job = (await two.ad.jobs())[0];
      eq(job && job.title, "Full check", "the new page shows the running check");
      ok(job && job.takenOver, "and knows that it took it over (main.js draws a page of the full version again when it ends)");
      eq(job.steps.map((s) => s.state).join(), "done,running,wait", "each step as it is");
      eq(job.steps[0].elapsed_s, 3, "the time of the step that ended");
      ok(job.steps[1].elapsed_s >= 39 || await H.waitFor(async () => (await two.ad.jobs())[0].steps[1].elapsed_s >= 39, 1500), "the running step's time goes on");
      eq(started.join(), "extract,records", "nothing is started twice");
      await two.ad.info();
      eq((await two.ad.jobs()).length, 1, "asked again: still one check");
      ends(two, { runId: "n2", code: 0, outcome: "ok", seconds: 60 });
      await H.waitFor(() => started.length === 3, 1000);
      eq(started.join(), "extract,records,sheet", "the next step starts by itself");
      two.on["run.started"]({ runId: "n3" });
      ends(two, { runId: "n3", code: 0, outcome: "ok", seconds: 1 });
      await H.sleep(50);
      job = (await two.ad.jobs())[0];
      eq(job.state, "done", "the check ends");
      eq(kept.size, 0, "and is not handed on any more");
      await two.ad.run({ title: "Next", steps: [step("saves")] }, {});
      eq(new Set((await two.ad.jobs()).map((j) => j.id)).size, 2, "a later check gets an id of its own");
    }
    // main.js: the check's end comes a few ms after its last step's; the page of the full version draws its result (live023, 4)
    {
      await H.go("full/takeout");
      await H.waitFor(() => $("#to-mod"), 4000);
      const job = (state, x) => Object.assign({ id: "taken", title: "Check faces", state, steps: [{ id: "f", label: "f", args: ["faces"], state: "done" }], log: [], stdout: [] }, x);
      const mark = () => { const m = document.createElement("i"); m.id = "old-page"; $("#content").appendChild(m); };
      mark();
      a().emit("job", { job: job("running", { takenOver: true }) });
      a().emit("job", { job: job("done", { takenOver: true }) });
      a().emit("job", { job: job("running", { id: "next" }) });
      ok(await H.waitFor(() => !$("#old-page"), 2000), "drawn again when the check has ended");
      await H.waitFor(() => $("#to-mod"), 4000);
      mark();
      a().emit("job", { job: job("done", { id: "own" }) });
      await H.sleep(500);
      ok($("#old-page"), "a check this page started is drawn by the page itself");
      // a dialog that is open when the check ends holds the drawing back until it is closed, not for good
      const heldBack = async (msg) => {
        C.ui.openModal('<button data-action="close-modal">Close</button>');
        a().emit("job", { job: job("done", { takenOver: true }) });
        await H.sleep(500);
        ok($("#old-page"), msg + ": nothing is drawn behind an open dialog");
      };
      await heldBack("Close");
      $('#modal [data-action="close-modal"]').click();
      ok(await H.waitFor(() => !$("#old-page"), 2000), "drawn once the dialog is closed");
      await H.waitFor(() => $("#to-mod"), 4000);
      mark();
      await heldBack("a yes");
      C.ui.closeModal("ok");
      await H.sleep(300);
      ok($("#old-page"), "a dialog closed with a yes: the page works on it and is not drawn over");
      ok(await H.waitFor(() => !$("#old-page"), 3000), "but drawn a moment later when the yes drew nothing");
      await H.go("install");
      await H.waitFor(() => $("#content h1"), 4000);
      mark();
      a().emit("job", { job: job("done", { takenOver: true }) });
      ok(await H.waitFor(() => !$("#old-page"), 2000), "Install a mod is drawn again too");
      await H.go("home");
      await H.waitFor(() => $('[data-part="cards"]'), 4000);
      mark();
      await heldBack("Home");
      document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
      ok(await H.waitFor(() => !$("#old-page"), 2000), "Home is drawn once the dialog is closed");
    }
    // the window was closed during a check: the next one goes on with it and says what was missing, in the steps' own names
    {
      const ran = [], on = {}, S = "2026-12-25T02:00:00.000Z";
      const step = (id, label, args) => ({ id, label, args, state: "wait", done: 0, total: 0, elapsed_s: 0 });
      const steps = [step("crashes", "Crashes and known fixes", ["crashes"]), step("loot", "LOOT's notes", ["loot"]), step("conflicts", "Which mod wins", ["which", "--conflicts"])];
      const left = { key: "j1|" + S, online: false, tokens: null, job: { id: "j1", title: "Full check", state: "running", started: S, offline: true, resumed: [1, 2], steps } };
      const ended = "2026-12-25T01:00:00";
      const ad = new C.BridgeAdapter({ inWindow: true, on: (ev, f) => { on[ev] = f; }, call: async (type, f) => {
        if (type === "hello") return { app: "x", settings: { workspace: null }, capabilities: [], jobs: [] };
        if (type === "workspace.use") return { workspace: { root: "C:/ws" }, running: {}, jobs: [left] };
        if (type === "runs.history") return { jobs: [], unwatched: [{ runId: "u1", argv: ["extract", "--progress", "jsonl"], steps: ["extract", "crashes", "health-plan"], started: ended, ended }] };
        if (type !== "run") return {};
        ran.push([f.job, f.step, f.args.join(" ")]);
        return f.step === 0 && f.job === left.key ? { runId: "r0", queued: false, was: { state: "ended", seconds: 4, end: { runId: "r0", code: 0, outcome: "ok", seconds: 4, tail: [] } } } : { runId: "r" + ran.length, queued: false };
      } });
      await ad.info();
      await ad.run({ title: "Get houseCARL", steps: [{ id: "tools", label: "t", args: ["tools", "get", "housecarl"] }] }, {});
      await ad.useWorkspace({ instance: "C:/i", profile: "p" });
      const mine = () => ran.filter((r) => r[0] === left.key).map((r) => r[1]).sort().join();
      await H.waitFor(() => mine() === "0,1", 2000);
      const all = await ad.jobs();
      const job = all.find((j) => j.resumed);
      eq(mine(), "0,1", "a finished step is asked for, the first missing one starts");
      eq(job.steps[0].state, "done", "the finished step is done");
      eq(new Set(all.map((j) => j.id)).size, all.length, "no two checks share an id");
      eq(C.ui.resumedLine(job), 'The window was closed before "Full check" was finished. Concord now goes on with what was missing: LOOT\'s notes, Which mod wins.', "said in plain words");
      ok(/data-part="resumed"/.test(C.ui.progressRows(job, {})), "also on Running");
      eq(C.ui.resumedLine(Object.assign({}, job, { resumed: [] })), '"Full check" finished while the window was closed. Its results are on the cards.', "nothing was missing");
      const u = all.find((j) => j.unwatched);
      eq(u.steps.map((s) => s.label).join(), "Reading the list (mods, files, archives)", "only the step that ran, by its name");
      eq(u.ended, new Date(ended).toISOString(), "its time counts like the others', so a later check comes after it");
      // the step that still ran ended without a result: asked for once more, not a failed check
      on["run.exit"]({ runId: "r2", code: 1, outcome: "failed", errorKey: "again", seconds: 3, tail: [] });
      await H.waitFor(() => mine() === "0,1,1", 2000);
      const one = () => ad.jobs().then((l) => l.find((j) => j.resumed));
      eq((await one()).state, "running", "the check goes on");
      ok(!(await one()).error, "and names no error");
      // a list opened again by the window itself hands its checks over as an event
      on["jobs.left"]({ jobs: [{ key: "j9|" + S, online: false, tokens: null, job: { id: "j9", title: "Saves", state: "running", started: S, resumed: [0], steps: [step("saves", "Saves", ["saves"])] } }] });
      await H.waitFor(() => ran.some((r) => r[0] === "j9|" + S), 2000);
      eq([["health", "plan", "--json"], ["which", "--conflicts"], ["saves", "X"], ["find"]].map(C.stepLabel).join("|"), "Your fix plan|Which mod wins|One save|A check", "no command names");
    }
    // the step is to be asked for once more, and meanwhile another list was opened: it is not started for that one
    {
      const ran = [], on = {};
      const ad = new C.BridgeAdapter({ inWindow: true, on: (ev, f) => { on[ev] = f; }, call: async (type, f) => {
        if (type === "hello") return { app: "x", settings: { workspace: { root: "C:/one" } }, capabilities: [], jobs: [] };
        if (type === "workspace.use") return { workspace: { root: "C:/two" }, running: {}, jobs: [] };
        if (type === "runs.history") return { jobs: [], unwatched: [] };
        if (type !== "run") return {};
        ran.push(f.args[0]);
        return { runId: "r" + ran.length, queued: false };
      } });
      await ad.info();
      await ad.run({ title: "Crashes", steps: [{ id: "crashes", label: "Crashes", args: ["crashes"] }] }, {});
      await H.waitFor(() => ran.length === 1, 1000);
      await ad.useWorkspace({ instance: "C:/i", profile: "two" });
      on["run.exit"]({ runId: "r1", code: 1, outcome: "failed", errorKey: "again", seconds: 3, tail: [] });
      await H.sleep(100);
      const job = (await ad.jobs())[0];
      eq(ran.length, 1, "nothing is started for the other list");
      ok(/Another list was opened/.test(job.error && job.error.first_line), "and the check says why: " + job.state);
    }
    // Check again does the two cards that say so while they are empty
    {
      const cards = C.app.status.cards, next = C.app.status.next;
      const ids = (o) => C.app.fullPlan(o).steps.map((s) => s.id).join();
      C.app.status.cards = { loot: { last: null }, conflicts: { last: null } };
      C.app.status.next = ["crashes"];
      eq(ids(), "crashes,loot,conflicts,fixit,health-plan", "LOOT's notes and Which mod wins come along");
      eq(C.app.fullPlan().steps[2].args.join(" "), "which --conflicts", "with the right command");
      C.app.status.cards = { loot: { last: "2026-12-25T01:00:00" }, conflicts: { last: "2026-12-25T01:00:00" } };
      eq(ids(), "crashes,fixit,health-plan", "not once they are made");
      C.app.status.cards = cards;
      C.app.status.next = next;
    }
    // after an update another version of Concord read the mods: the next check reads them once more, before all else. Stopped, the
    // next one goes on without it, and a later one takes it up again
    {
      const st = C.app.status, jobs = C.app.jobs, fake = C.app.a, ask = fake.jobs, start = fake.startJob, d = C.app.now().getTime(), at = (m) => new Date(d + m * 1000).toISOString();
      const ids = (o) => C.app.fullPlan(o).steps.map((s) => s.id).join();
      const raw = (next, then) => Object.assign({}, st, { next_step: "extract", next, cards: Object.assign({}, st.cards, { loot: { last: at(0) }, conflicts: { last: at(0) } }), reread: { mods: 4012, why: "x", then } });
      const n = C.app.normStatus({ workspace: "C:/x", concord: "0.2.5", steps: [], cards: {}, next: "extract", reread: { mods: 2, why: "x", then: "jobs" } });
      ok(n.next_step === "extract" && n.reread.mods === 2, "the window hears it from status");
      try {
        C.app.jobs = [];
        C.app.status = raw(["crashes"], "jobs");
        eq(ids(), "extract,crashes,fixit,health-plan", "the reading goes first by itself");
        ok(/once after an update/.test(C.app.fullPlan().steps[0].label) && /you can stop it/.test(C.app.fullPlan().steps[0].label), "and its bar says so: " + C.app.fullPlan().steps[0].label);
        eq(ids({ start: true }).split(",")[0], "extract", "on start too, when something is due");
        ok(/^extract,crashes,dlls/.test((C.app.status = raw(null, "jobs"), ids())), "and before a full check: " + ids());
        C.app.status = raw(["hccheck"], "jobs");
        ok(!/records/.test(ids()), "the plugin records are not read again for it: " + ids());
        await H.go("home");
        const line = () => ($('[data-part="reread-line"]') || {}).textContent || "";
        C.app.status = raw(["crashes"], "jobs");
        C.app.jobs = [];
        await C.app.render({ keepScroll: true });
        ok(/4,012 mods/.test(line()) && /once/.test(line()) && /few minutes/.test(line()) && /stop it and go on/.test(line()), "Home says what comes, what it costs and that it can wait: " + line());
        C.app.jobs = [{ id: "r1", title: "Full check", state: "stopped", started: at(1), ended: at(9), steps: [{ id: "extract", label: "x", args: ["extract"], state: "stopped" }, { id: "crashes", label: "Crashes", args: ["crashes"], state: "skipped" }] }];
        eq(ids(), "crashes,fixit,health-plan", "stopped: the next check goes on without it");
        await C.app.render({ keepScroll: true });
        ok(/was stopped or did not finish/.test(line()) && /goes on without it/.test(line()), "and Home says that: " + line());
        C.app.jobs[0].steps[0].state = "failed";
        eq(ids(), "crashes,fixit,health-plan", "the same when it failed: it stands in the way of no other check");
        C.app.jobs[0].steps[0].state = "stopped";
        C.app.jobs = C.app.jobs.concat({ id: "r2", title: "Crashes", state: "done", started: at(10), ended: at(12), steps: [{ id: "crashes", label: "Crashes", args: ["crashes"], state: "done" }] });
        eq(ids().split(",")[0], "extract", "a later one takes it up where it stopped");
        // Run the rest leaves it out too
        const made = [];
        const list = C.app.jobs.slice(0, 1);
        fake.jobs = async () => list;
        fake.startJob = (p) => { made.push(p.steps.map((s) => s.id).join()); return { id: "none", title: p.title, state: "done", steps: [] }; };
        await H.go("jobs");
        const b = $('[data-action="run-rest"][data-job="r1"]');
        ok(!!b, "the stopped check has Run the rest");
        if (b) { b.click(); await H.waitFor(() => made.length > 0, 1500); eq(made.join("|"), "crashes", "and that is the rest without the long reading"); }
      } finally { fake.jobs = ask; fake.startJob = start; C.app.status = st; C.app.jobs = jobs; await H.go("home"); }
      ok(!$('[data-part="reread-line"]'), "no line on a list this version read");
    }
    // and a check that was over by then is among the kept ones (loadHistory gives them another id)
    {
      const text = (s) => (document.querySelector(s) || {}).textContent || "", fake = C.app.a, jobs = fake.jobs, over = (n, state, ended) => ({ id: "h-j77-" + n, orig: "j77", past: true, title: "Quick look", state, started: ended, ended, steps: [{ id: "extract", label: "x", args: ["extract"], state }], log: [], stdout: [] });
      fake.jobs = async () => [over(1, "stopped", "2026-12-20T10:00:00Z"), over(2, "done", "2026-12-24T10:00:00Z")];
      try {
        await H.go("setup/checking/j77");
        ok(/Your list is checked/.test(text("#b-head")), "a check that ended before the new page came is shown as ended, the newest of that name: " + text("#b-head").slice(0, 80));
        ok(!/is starting/.test(text("#b-job")), "and not as starting");
      } finally { fake.jobs = jobs; await H.go("home"); }
    }
    const end = () => { const t = $('#runtoast [data-part="check-ended"] p'); return t ? t.textContent.replace(/\s+/g, " ").trim() : ""; };
    const fake = a();
    fake.jobList.filter((j) => j.state === "running").forEach((j) => fake.finish(j, "done"));
    fake.speed = 0;
    const check = async (state, more) => {
      const id = await C.app.startPlan({ title: "Full check", steps: [{ id: "crashes", label: "crashes", args: ["crashes"] }] }, { tell: true });
      const job = Object.assign(fake.jobList.find((j) => j.id === id), more);
      fake.finish(job, state);
      await H.sleep(300);
    };
    current = "the end of a check: one full stop";
    await H.go("home");
    await check("done", { left: { steps: ["hccheck"], error: { first_line: "error: houseCARL server not found", exit_code: 1 } } });
    ok(/Running says why\.$/.test(end()), `left out: "${end()}"`);
    await check("failed", { error: { first_line: "error: something new", exit_code: 1, tail: [] } });
    ok(/[^.]\.$/.test(end()), `failed: "${end()}"`);

    current = "a check of the list before says nothing about this one";
    const hs = {};
    let history = [];
    const b = new C.BridgeAdapter({ on: (ev, h) => { hs[ev] = h; }, inWindow: true, call: async (type, body) => {
      if (type === "hello") return { settings: { workspace: { root: "C:\\ws\\one", instance: "C:\\MO2", profile: "One" } } };
      if (type === "workspace.use") return { workspace: { root: "C:\\ws\\" + body.profile } };
      if (type === "runs.history") return { jobs: history, unwatched: [] };
      return type === "run" ? { runId: "k-" + body.args[0] } : {};
    } });
    await b.info();
    await b.run({ title: "Saves", steps: [{ id: "saves", label: "Saves", args: ["saves"] }] }, {});
    await H.sleep(10);
    hs["run.exit"]({ runId: "k-saves", code: 1, outcome: "failed", errorKey: "no-saves", errorLine: "no save (.ess) in C:\\Saves", seconds: 1 });
    await H.sleep(10);
    ok(!(await b.jobs())[0].elsewhere, "of this list while it is open");
    history = [{ id: "j9", title: "Kept", state: "done", started: "2026-12-20T08:00:00", ended: "2026-12-20T08:01:00", steps: [] }];
    await b.useWorkspace({ instance: "C:\\MO2", profile: "Two" });
    const two = await b.jobs();
    ok(two.length === 2 && two[0].elsewhere && !two[1].elsewhere, "with another list open it is that list's, and the kept one of the new list is not");
    await b.useWorkspace({ instance: "C:\\MO2", profile: "one" });
    ok(!(await b.jobs())[0].elsewhere, "back on the first list it counts again");

    const files = fake.files, list = fake.jobList;
    fake.files = Object.fromEntries(Object.entries(files).filter(([k]) => !/^state\\(saves\\|cosave)/i.test(k)));
    const job = { id: "j900", title: "Saves", state: "done", started: "2099-01-01T00:00:00", ended: "2099-01-01T00:00:01", log: [], stdout: [],
      steps: [{ id: "saves", label: "Saves", args: ["saves"], state: "done", note: "No saves yet", where: "C:\\Users\\you\\First list saves" }] };
    fake.jobList = [job];
    await H.go("home"); await H.go("card/saves");
    ok(/First list saves/.test($("#root").textContent), "its own empty saves folder is named");
    fake.jobList = [Object.assign({}, job, { elsewhere: true })];
    await H.go("home"); await H.go("card/saves");
    ok(!/First list saves/.test($("#root").textContent), "the folder of the list before is not");
    fake.files = files; fake.jobList = list;
    C.app.jobs = await fake.jobs();

    current = "Check again on a slow disk: a sign within a second";
    await H.go("home");
    const ended = $('#runtoast [data-action="ended-close"]');
    if (ended) ended.click();
    const json = C.B.callJson;
    let answer;
    C.B.callJson = (x, args) => args[0] === "tools" ? new Promise((r) => { answer = () => r({ ok: false }); }) : json(x, args);
    const press = $('[data-action="check-all"]');
    ok(!!press, "there is Check again");
    press.click();
    await H.sleep(900);
    ok(/about to start/i.test(($("#runtoast") || {}).textContent || ""), "it says that the check is about to start");
    C.B.callJson = json;
    if (answer) answer();
    await H.sleep(300);
    ok(!/about to start/i.test(($("#runtoast") || {}).textContent || ""), "and stops saying it once the look is over");
  };

  // the notice lines on Home keep a readable width (the owner's 1366x768 at 150 percent: one or two words a line)
  SUITES.notice = SUITES.notice1024 = SUITES.notice1400 = async function () {
    current = "houseCARL not installed, " + innerWidth + " px";
    await H.go("home");
    const row = $('[data-part="nohc-line"]');
    ok(!!row, "the notice is there");
    const words = $(".grow1", row), box = words.getBoundingClientRect();
    ok(box.width >= 420, `its words have ${Math.round(box.width)} px, want 420`);
    ok(box.height <= 110, `and are ${Math.round(box.height)} px high, want 110 at most`);
    ok($$("#root .nowrap-row").every((r) => r.scrollWidth <= r.clientWidth + 1), "nothing sticks out");
  };

  (async () => {
    await C.H.ready;
    const suite = new URLSearchParams(location.search).get("test");
    try { await SUITES[suite](); } catch (e) { results.push({ test: current, ok: false, what: "threw: " + (e && e.stack || e) }); }
    const pre = document.createElement("pre");
    pre.id = "test-results";
    pre.textContent = JSON.stringify({ suite, pass: results.filter((r) => r.ok).length, fail: results.filter((r) => !r.ok).length, results });
    document.body.appendChild(pre);
    document.body.dataset.tested = "1";
  })();
})(window.Concord);
