// A check without houseCARL (0.2.2). houseCARL is a program of its own: it can be missing, switched off, without .NET, or
// stop half way. Two steps are its work (records, hccheck); most others never touch it. When its step fails, the check
// leaves out that step and what is built on it, runs the rest, and says once what was left out and why.
window.Concord = window.Concord || {};
(function (C) {
  const HC = ["records", "hccheck"];
  // the steps that read neither houseCARL nor the plugin records
  const ALONE = ["inventory", "extract", "deps", "crashes", "dlls", "saves", "cosave", "loot", "menus", "nexus", "updates", "lost", "fixit", "health"];
  const first = (s) => (s.args || [])[0];
  const isHc = (s) => HC.includes(first(s));
  const alone = (s) => ALONE.includes(first(s)) || (first(s) === "which" && (s.args || [])[1] === "--conflicts");

  // the failed step is left out instead of failing the check: only houseCARL's own steps, only beside steps that work
  // without it, and never for "another Concord is writing" (nothing is wrong with houseCARL then)
  function leaves(job, step, err) {
    return isHc(step) && err.error_key !== "busy" && err.error_key !== "started-twice" && err.exit_code !== 3 && job.steps.some(alone);
  }
  function leave(job, step, err) {
    step.state = "left";
    job.left = job.left || { steps: [], error: err };
    job.left.steps.push(step.id);
  }
  // a later step of a check that already went on without houseCARL: does it have to be left out too?
  const follows = (job, step) => !!job.left && !alone(step);

  // why, in one line (html); the raw line stays under Technical detail on Running
  function reason(error) {
    const e = error || {}, x = C.errors.explain(e), esc = C.util.esc;
    const net = C.errors.housecarlNet(e.first_line);
    if (x.id === "housecarl-dotnet") return `houseCARL needs .NET ${net}, and this PC does not have it. ${C.util.ext(`https://dotnet.microsoft.com/download/dotnet/${net}.0`, "Get it from Microsoft")} (.NET Runtime, x64), install it, then press the button.`;
    if (x.id === "mo2-profile") {
      const none = (String(e.first_line || "").match(/none selected yet.*select '([^']*)'/) || [])[1];
      if (none) return `Mod Organizer has no profile selected yet. Open it once, select <b>${esc(none)}</b>, close it, then press the button.`;
      const q = String(e.first_line || "").match(/'([^']*)'[^']*'([^']*)'/) || [];
      return q[2] ? `Mod Organizer has the profile <b>${esc(q[1])}</b> selected, and this list is <b>${esc(q[2])}</b>. Select ${esc(q[2])} there, then press the button.` : "Mod Organizer has another profile selected. Select this list's profile there, then press the button.";
    }
    if (x.id === "housecarl-off") return "houseCARL was switched off.";
    if (x.id === "housecarl-missing") return "Concord did not find houseCARL on this PC.";
    if (x.id === "housecarl-other" || x.id === "housecarl-instance") return "houseCARL could not read this list from Mod Organizer.";
    if (x.id === "housecarl-slow") return "houseCARL needed too long for its answer.";
    if (x.id === "housecarl-down") return "houseCARL did not start, or ended early.";
    if (x.id === "housecarl-plugin") return x.title + ". Running has its name and what to do.";
    return "houseCARL stopped with an error; Running has the details.";
  }
  const slow = (job) => C.errors.explain((job.left && job.left.error) || job.error || {}).id === "housecarl-slow";
  const button = (job) => `<button class="btn" data-action="hc-again" data-job="${C.util.esc(job.id)}">${slow(job) ? "Try again with more time" : "Do the plugin check again"}</button>`;
  // the steps the button runs: what was left out, or houseCARL's own steps of a check that failed on them
  const againSteps = (job) => job.steps.filter((s) => s.state === "left" || (!job.left && isHc(s))).map(({ id, label, args }) => ({ id, label, args }));

  // the newest check that had houseCARL's steps, when it did not get through them; null when it did
  function lastLeft(jobs) {
    const ran = (jobs || []).map((j, k) => ({ j, k, hc: (j.steps || []).filter((s) => isHc(s) && ["left", "failed", "done"].includes(s.state)) }))
      .filter((r) => r.hc.length && r.j.state !== "running")
      .sort((p, q) => String(q.j.ended || q.j.started).localeCompare(String(p.j.ended || p.j.started)) || q.k - p.k)[0];
    if (!ran || ran.hc.every((s) => s.state === "done")) return null;
    const error = ran.j.left ? ran.j.left.error : ran.j.error;
    return !error || C.errors.explain(error).id === "busy" ? null : { job: ran.j, error };
  }
  function homeLine(jobs) {
    const l = lastLeft(jobs);
    return !l ? "" : `<div class="panel small row nowrap-row" role="status" data-part="hc-left">${C.util.badge("amber", "Plugin check left out")} <span class="grow1">${reason(l.error)} The other checks work without it.</span>${button(l.job)}${goWithout()}</div>`;
  }

  // houseCARL has no window of its own: Home says that it worked and what it found ("failed to do anything", bug report of
  // 25 Dec). m: the plugin card's model, found: what a player can act on in it (null: houseCARL's check has no result yet)
  function foundLine(m, found, now, jobs) {
    if (!found && (jobs || []).some((j) => j.state === "running" && (j.steps || []).some(isHc))) return "";   // its progress is on the page
    const { esc, n, plural, when, badge } = C.util;
    const line = (b, words, button) => `<div class="panel small row nowrap-row" role="status" data-part="hc-found">${b} <span class="grow1">${words}</span>${button}</div>`;
    if (!found) return line(badge("grey", "Plugin check not run yet"), "houseCARL is on this PC, but it has not looked at your plugins yet. It has no window of its own: Concord starts it and shows here what it found.",
      `<button class="btn" data-action="check" data-card="plugins">Check my plugins now</button>`);
    const see = (t) => `<a class="btn" href="#card/plugins/hc">${t}</a>`, at = when(m.h.taken, now), seen = `houseCARL looked at your ${plural(m.h.plugins, "mod plugin")}${at ? ` (${esc(at)})` : ""}`;
    if (!m.h.plugins) return line(badge("grey", "Plugin check"), "houseCARL found no mod plugin to look at. Is the right list picked, and are its plugins switched on in Mod Organizer?", see("Open the plugin check"));
    // a kind of check that refused: never the green line, the card has what is missing
    if (!found.total && found.partly) return line(badge("amber", "Plugin check not complete"), `${found.masters ? `Your list has ${found.masters}: fix that first. ` : ""}${seen} and found nothing ${found.masters ? "else " : ""}so far, but it did not check everything.`, see("See what is missing"));
    if (!found.total && found.masters) return line(badge("amber", "Plugin check done"), `${seen} and found nothing else for you to fix, but your list has ${found.masters}.`, `<a class="btn" href="#card/plugins/masters">Open the list</a>`);
    if (!found.total) return line(badge("green", "Plugin check done"), `${seen} and found nothing you need to fix.`, see("See the result"));
    if (found.masters) return line(badge("amber", "Plugin check done"), `Your list has ${found.masters}: fix that first. ${seen} and found ${plural(found.total, "problem")} to look at too.`, `<a class="btn" href="#card/plugins/masters">Open the list</a>`);
    return line(badge("amber", "Plugin check done"), `${seen} and found ${plural(found.total, "problem")} to look at, in ${n(found.plugins)} of them.`, see("See what it found"));
  }

  // ---------- "Do not use houseCARL" (concord tools off housecarl): one switch, the same on every page ----------
  const rowOf = (setup) => ((setup && setup.checks) || []).find((c) => c.id === "housecarl");
  const isOff = (setup) => (rowOf(setup) || {}).status === "off";
  // what Home and the checks know of houseCARL (state\setup.json's row), set at once: the next setup writes the file, and
  // until then a read of the old file does not bring the old row back (keep)
  let said = null;
  function know(status, detail) {
    said = { status, detail: detail || "" };
    keep();
  }
  function keep() {
    if (!said) return;
    const s = C.app.setup || (C.app.setup = { checks: [] }), row = rowOf(s) || { id: "housecarl", name: "houseCARL" };
    s.checks = (s.checks || []).filter((c) => c.id !== "housecarl").concat(Object.assign({}, row, said));
  }
  const offBox = (off) => `<label class="small"><input type="checkbox" data-b-tooloff="housecarl"${off ? " checked" : ""}> <b>Do not use houseCARL</b> <span class="muted">Nothing is deleted. The other checks work without it.</span></label>`;
  // to its row in Settings, where "Install it for me", the zip and its Nexus page stand side by side (main.js scrolls there)
  const getIt = () => `<a class="btn" href="#settings/tools">Get houseCARL&hellip;</a>`;
  const goWithout = () => `<button class="btn" data-b-tooloff-go="housecarl">Go on without it</button>`;
  const useAgain = () => `<button class="btn" data-b-tooloff-go="housecarl" data-on="1">Use houseCARL again</button>`;

  let turning = false;
  async function turn(off) {
    if (turning) return;
    turning = true;
    const app = C.app;
    try {
      await app.a.toolOff("housecarl", off);
      C.B.houseCarlSwitched(off);
      if (off) { know("off", OFF_DETAIL); app.setupAgain(); }
      else await app.freshTools();
      const row = off ? null : rowOf(app.setup);
      C.B.toast(off ? "Concord goes on without houseCARL. You can change it in Settings."
        : C.B.notStarting(row) ? "The switch is on again. houseCARL is on this PC, but it does not start."
          : C.util.houseCarlGone(row) ? "The switch is on again. Concord does not find houseCARL on this PC." : "Concord uses houseCARL again.");
    } catch (e) {
      C.B.toast(`Nothing was changed: ${C.util.esc((e && e.message) || e)}`);
    } finally { turning = false; }
    app.render({ keepScroll: true });
  }
  const OFF_DETAIL = "switched off by you; nothing was deleted";
  document.addEventListener("click", (e) => {
    const b = e.target.closest && e.target.closest("[data-b-tooloff-go]");
    if (b) turn(!b.dataset.on);
  });
  document.addEventListener("change", (e) => {
    if (e.target.matches && e.target.matches("input[data-b-tooloff]")) turn(e.target.checked);
  });

  // Home's last line: what the newest check did, what it left out and why
  function endLine(jobs, setup, now) {
    const j = (jobs || []).map((x, k) => ({ x, k })).filter(({ x }) => x.state !== "running" && x.ended && (x.steps || []).some((s) => isHc(s) || alone(s)))
      .sort((p, q) => String(q.x.ended).localeCompare(String(p.x.ended)) || q.k - p.k).map(({ x }) => x)[0];
    if (!j) return "";
    const esc = C.util.esc, label = (s) => esc(s.label || s.id), done = j.steps.filter((s) => s.state === "done").map(label);
    const broke = j.state !== "done" && j.steps.find((s) => s.state === "failed" || s.state === "stopped");
    const gone = C.util.houseCarlGone(rowOf(setup));
    const why = isOff(setup) ? "houseCARL is switched off" : gone ? "houseCARL is not on this PC" : j.left ? "see above" : "";
    // one card's own check never had the plugin check in it: only a check of the list says what it left out
    const left = why && (j.left || /^(full check|check again|first )/i.test(j.title || "")) && !j.steps.some((s) => isHc(s) && s.state === "done");
    return `<p class="small muted" role="status" data-part="last-check">Last check, ${esc(C.util.when(j.ended, now))}: ${esc(j.title)}. ${done.length ? `Done: ${done.join(", ")}.` : "No step was finished."}${
      broke ? ` It ${j.state === "failed" ? "stopped with an error" : "was stopped"} at: ${label(broke)}.` : ""}${left ? ` Left out: the plugin check (${why}).` : ""} <a href="#jobs">Details</a></p>`;
  }

  C.noHc = { isHc, alone, leaves, leave, follows, reason, button, slow, againSteps, lastLeft, homeLine, foundLine, rowOf, isOff, know, keep, offBox, getIt, goWithout, useAgain, endLine };
})(window.Concord);
