// Concord's data (0.2.2): Settings > Start fresh (forget this list) and Remove Concord's data (all lists on this PC), and the
// one question at the first start with a list Concord already knows. concord.exe says what goes and what stays (own.show);
// own.do does only what that answer showed. Everything goes to the Recycle Bin.
window.Concord = window.Concord || {};
(function (C) {
  const { esc, $, $$ } = C.util;
  const B = C.B;
  const TITLE = { fresh: "Start fresh", remove: "Remove Concord's data" };
  const MONTHS = "January February March April May June July August September October November December".split(" ");
  const size = (b) => b < 1048576 ? `${Math.ceil(b / 1024)} KB` : b < 1073741824 ? `${+(b / 1048576).toFixed(1)} MB` : `${+(b / 1073741824).toFixed(1)} GB`;
  const day = (at) => { const m = /^(\d{4})-(\d\d)-(\d\d)/.exec(at || ""); return m ? `${+m[3]} ${MONTHS[m[2] - 1]} ${m[1]}` : "some time ago"; };
  const close = `<button class="btn ghost" data-safe data-action="close-modal">Close</button>`;
  const said = (e) => ((e && e.message) || String(e)).replace(/^./, (c) => c.toUpperCase());

  function panel(ws) {
    return `<div class="panel" data-part="own-data"><h3>Concord's data</h3>
      <p class="small">Concord keeps its notes in Mod Organizer's folder and in your AppData folder, not in its own folder. So it still knows your list after you install it again. Here you can clear them.</p>
      ${ws ? `<div class="row mt8"><span class="grow small"><b>Start fresh.</b> Concord forgets what it knows about ${esc(ws.profile)} and sets the list up again. Your settings and tools stay.</span><button class="btn ghost" data-own="fresh">Start fresh&hellip;</button></div>` : ""}
      <div class="row mt8"><span class="grow small"><b>Remove Concord's data.</b> For all your lists on this PC. Do this before you delete Concord.</span><button class="btn ghost" data-own="remove">Remove Concord's data&hellip;</button></div>
      <p class="small muted mt8">Both show you first what goes and what stays. Your mods, profiles and saves are never touched.</p></div>`;
  }

  // ---------- the preview ----------
  const rows = (list, last) => `<table class="own"><tbody>${list.map((x) => `<tr><td>${esc(x.what)}<br><span class="mono small muted">${B.pathBreaks(x.path)}</span></td><td class="small">${last(x)}</td></tr>`).join("")}</tbody></table>`;

  function preview(scope, p, ticks) {
    const goes = p.goes || [], stays = p.stays || [], blockers = p.blockers || [];
    if (p.refused || !goes.length) return `<h2 id="modal-title">${TITLE[scope]}</h2><p data-part="own-refused">${esc(p.refused || (stays.length ? "Nothing here can be cleared." : "Concord keeps nothing here that it could clear."))}</p>${stays.length ? `<h3>Stays</h3><div class="own-scroll" data-part="own-stays">${rows(stays, (x) => esc(x.why))}</div>` : ""}<div class="row end">${close}</div>`;
    const tick = (key, label, note) => `<label class="own-tick"><input type="checkbox" data-own-tick="${key}" ${ticks[key] ? "checked" : ""}> <b>${label}</b><br><span class="small muted">${note}</span></label>`;
    return `<h2 id="modal-title">${TITLE[scope]}${scope === "fresh" ? `: ${esc(p.profile || "this list")}` : ""}</h2>
      ${blockers.length ? `<div class="doit" data-part="own-blockers"><b>Not yet.</b><ul>${blockers.map((b) => `<li>${esc(b.what)}: ${esc(b.close)}.</li>`).join("")}</ul></div>` : ""}
      <h3>Goes to the Recycle Bin (${size(p.bytes || 0)})</h3><div class="own-scroll" data-part="own-goes">${rows(goes, (x) => x.files ? size(x.bytes) : "")}</div>
      ${p.undoable ? tick("keepUndo", "Keep the undo list", `${p.undoable === 1 ? "1 change" : `${p.undoable} changes`} you made with Concord can still be undone. Without this list Concord cannot undo ${p.undoable === 1 ? "it" : "them"} any more.`) : ""}
      ${scope === "fresh" ? tick("decisions", "Forget my own answers too", "The answers, decisions and rules you gave Concord for this list. They stay unless you tick this.") : ""}
      <details${stays.length < 4 ? " open" : ""} data-part="own-stays"><summary class="pointer"><b>Stays${stays.length ? ` (${stays.length})` : ""}</b></summary>
        <p class="small">Your mods, profiles and saves${scope === "fresh" ? ", and the settings of this window" : ", and everything Concord built in Mod Organizer"}.</p>${stays.length ? `<div class="own-scroll">${rows(stays, (x) => esc(x.why))}</div>` : ""}</details>
      ${scope === "remove" ? `<p class="small">Then this window closes. The last step is yours: delete Concord's own folder.</p>` : ""}
      <div class="row end"><button class="btn" data-safe data-action="close-modal">Cancel</button>${blockers.length ? `<button class="btn" data-own-again>Look again</button>` : `<button class="btn ${scope === "fresh" ? "primary" : "danger"}" data-own-go>${TITLE[scope]}</button>`}</div>`;
  }

  // The dialog from its first look to its end. Answers true when the data went, false when nothing was changed.
  function open(scope) {
    const a = C.app.a, ticks = { keepUndo: true, decisions: false };
    return new Promise((resolve) => {
      let shown = true, working = false;
      const shut = () => { C.app.onModalClosed = null; shown = false; if (!working) resolve(false); };
      const show = (html, bind) => { shown = true; C.app.onModalClosed = shut; C.ui.openModal(html, bind); };
      const failed = (e) => show(`<h2 id="modal-title">${TITLE[scope]}</h2><p data-part="own-failed">${esc(said(e))}</p><div class="row end">${close}<button class="btn" data-own-again>Try again</button></div>`,
        (m) => $("[data-own-again]", m).addEventListener("click", look));

      async function look() {
        show(`<h2 id="modal-title">${TITLE[scope]}</h2><p role="status" data-part="own-wait"><span class="spin" aria-hidden="true"></span> Looking at what Concord keeps&hellip;</p><div class="row end"><button class="btn" data-safe data-action="close-modal">Cancel</button></div>`);
        // a command that is just ending is waited for (up to 10 seconds): say why it takes longer
        const wait = $('[data-part="own-wait"]'), late = setTimeout(() => { wait.lastChild.textContent = " One moment, Concord is finishing something\u2026"; }, 2000);
        try {
          const p = await a.ownShow({ scope, ...ticks });
          if (shown) show(preview(scope, p, ticks), (m) => bind(m, p));
        } catch (e) { if (shown) failed(e); }
        finally { clearTimeout(late); }
      }
      function bind(m, p) {
        $$("[data-own-tick]", m).forEach((i) => i.addEventListener("change", () => { ticks[i.dataset.ownTick] = i.checked; look(); }));
        const again = $("[data-own-again]", m), go = $("[data-own-go]", m);
        if (again) again.addEventListener("click", look);
        if (go) go.addEventListener("click", () => work(p));
      }
      async function work(p) {
        working = true;
        show(`<h2 id="modal-title">${TITLE[scope]}</h2><p role="status" data-part="own-work"><span class="spin" aria-hidden="true"></span> Moving Concord's data to the Recycle Bin&hellip;</p>`);
        let r;
        try { r = await a.ownDo({ scope, ...ticks, token: p.token }); }
        catch (e) { working = false; failed(e); return; }
        working = false;
        // what came out is told on any page
        if (r.state !== "done" && r.state !== "partly") {
          show(`<h2 id="modal-title">Nothing was removed</h2><p data-part="own-result">${esc(r.message)}</p>${left(r)}<div class="row end">${close}<button class="btn" data-own-again>Look again</button></div>`,
            (m) => $("[data-own-again]", m).addEventListener("click", look));
          return;
        }
        if (scope === "remove") { gone(r); resolve(true); return; }
        show(`<h2 id="modal-title">${r.state === "done" ? "Concord forgot this list" : "Not all of it could go"}</h2><p data-part="own-result">${esc(r.message)}</p>${left(r)}<div class="row end"><button class="btn primary" data-safe data-action="close-modal">OK</button></div>`);
        C.app.onModalClosed = null;
        resolve(true);
      }
      look();
    });
  }
  const left = (r) => (r.left || []).length ? `<h3>Still there</h3><div class="own-scroll" data-part="own-left">${rows(r.left, (x) => esc(x.why))}</div>` : "";

  // After Remove the window has nothing to show any more: it closes itself, or waits when something is left to read about.
  function gone(r) {
    const a = C.app.a;
    const alone = r.state === "done" && !(r.left || []).length;
    let n = 10, timer = 0;
    const end = () => { clearInterval(timer); C.app.onModalClosed = null; a.ownClose(); };
    C.app.onModalClosed = end;
    C.ui.openModal(`<h2 id="modal-title">${r.state === "done" ? "Concord's data is removed" : "Not all of it could go"}</h2><p data-part="own-result">${esc(r.message)}</p>${left(r)}
      <p class="small">Last step: delete Concord's own folder.${alone ? ` <span class="muted" data-part="own-count">This window closes in ${n} seconds.</span>` : ""}</p>
      <div class="row end"><button class="btn primary" data-safe data-own-close>Close Concord</button></div>`, (m) => $("[data-own-close]", m).addEventListener("click", end));
    if (alone) timer = setInterval(() => {
      const p = $('[data-part="own-count"]');
      if (--n <= 0) end(); else if (p) p.textContent = `This window closes in ${n} second${n === 1 ? "" : "s"}.`;
    }, 1000);
  }

  // ---------- after Start fresh: the list is set up again, as the setup page does ----------
  async function setUp(w) {
    const a = C.app.a;
    a.emit("workspace", { instance: w.instance, profile: w.profile });
    try {
      const { job_id } = await a.run({ title: "Set up Concord for " + w.profile, steps: [{ id: "init", label: "Concord's notes for this profile", args: ["init", "--instance", w.instance, "--profile", w.profile, "--no-default"] }] }, {});
      B.watchJob(a, job_id, () => C.app.reloadInfo().then(() => { if (location.hash === "#home") C.app.render(); else location.hash = "#home"; }));
    } catch (e) { C.ui.toast(`&#x2716; ${esc(said(e))}.`); }
  }
  async function fresh(w) { if (await open("fresh")) await setUp(w); }

  function mount(root, ws) {
    $$("[data-own]", root).forEach((b) => b.addEventListener("click", () => b.dataset.own === "fresh" ? fresh(ws) : open("remove")));
  }

  // ---------- "Concord already knows this list" ----------
  // k = { instance, profile, at }. Answers once the person chose; true: the list was forgotten and waits for its setup.
  function known(k) {
    return new Promise((resolve) => {
      C.app.onModalClosed = () => { C.app.onModalClosed = null; resolve(false); };
      C.ui.openModal(`<h2 id="modal-title">Concord already knows this list</h2><p data-part="own-known">Concord last looked at <b>${esc(k.profile)}</b> on ${esc(day(k.at))}. Keep what it knows, or start fresh?</p>
        <p class="small muted">Its notes were still in Mod Organizer's folder. You can also start fresh later, in Settings.</p>
        <div class="row end"><button class="btn" data-own-fresh>Start fresh&hellip;</button><button class="btn primary" data-safe data-action="close-modal">Keep it</button></div>`,
      (m) => $("[data-own-fresh]", m).addEventListener("click", () => resolve(open("fresh"))));
    });
  }
  // at the start of the window, or when Mod Organizer's button opened the list
  async function knownAtStart(k) { if (k && await known(k)) await setUp(k); }

  C.own = { panel, mount, known, knownAtStart };
})(window.Concord);
