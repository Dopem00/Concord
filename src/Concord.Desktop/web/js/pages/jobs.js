// Running: the running check with per-step bars, its live log and Stop; below it the day's finished, failed and
// stopped checks, each failure in plain words (DESIGN 4.5). A stopped check offers Run the rest.
(function (C) {
  const { esc, badge, day } = C.util;
  const ui = C.ui;

  function finishedRow(j, all) {
    const t = day(j.ended || j.started).split(" ").pop();
    // a run that ended while no window watched: the host knows it ended, not how; its results are on the cards
    if (j.unwatched) return `<tr data-job="${esc(j.id)}"><td>${badge("grey", "Ended")}</td><td>${esc(j.title)}<br><span class="small muted">Its results are on the cards.</span></td><td class="muted small">${t}</td></tr>`;
    if (j.state === "done" && j.left) return `<tr data-job="${esc(j.id)}"><td>${badge("green", "Done")}</td><td>${esc(j.title)}<br><span class="small">Done without the plugin check. ${C.noHc.reason(j.left.error)}</span>
      <details><summary class="small muted pointer">Technical detail</summary><div class="logtail detail mt6">${esc(C.errors.explain(Object.assign({ step: j.left.steps[0] }, j.left.error)).detail)}</div></details></td><td class="small">${C.noHc.button(j)} <button class="btn ghost" data-action="copy-detail">Copy details</button></td></tr>`;
    if (j.state === "done") return `<tr data-job="${esc(j.id)}"><td>${badge("green", "Done")}</td><td>${esc(j.title)}${j.steps.some((s) => (s.args || [])[0] === "hccheck" && s.state === "done") ? ` <a class="small" href="#card/plugins/hc">See what the plugin check found</a>` : ""}</td><td class="muted small">${t}</td></tr>`;
    if (j.state === "stopped") {
      const skipped = j.steps.filter((s) => s.state === "skipped" || s.state === "stopped").length;
      // once "the rest" was started after it, the button would only run it again (no-AI re-test 21 Dec, B14)
      const rest = (all || []).find((x) => x.title === j.title + " (the rest)" && String(x.started || "") >= String(j.ended || ""));
      return `<tr data-job="${esc(j.id)}"><td>${badge("amber", "Stopped by you")}</td><td>${esc(j.title)}<br><span class="small muted">Finished steps keep their results; ${skipped} ${skipped === 1 ? "step" : "steps"} did not run${rest ? `, and the rest ${rest.state === "running" ? "is running now" : "ran afterwards"}` : ""}.</span></td><td class="small">${rest ? "" : `<button class="btn" data-action="run-rest" data-job="${esc(j.id)}">Run the rest</button>`}</td></tr>`;
    }
    const step = j.steps.find((s) => s.state === "failed") || j.steps[0];
    const x = C.errors.explain(Object.assign({ step: (step && step.args || []).join(" ") }, j.error || { exit_code: j.exit_code }));
    // busy is no failure of the check: it waited for another Concord and did not run (Grok p338 note 3); a lookup with the
    // Internet off and no saved answer did not run either
    const mark = x.id === "busy" || x.id === "lookup-offline" ? badge("amber", "Did not run") : badge("red", "Failed");
    return `<tr data-job="${esc(j.id)}"><td>${mark}</td><td>${esc(j.title)}<br><span class="small">${esc(x.title)}. ${x.html ? x.body : esc(x.body)}</span>
      <details><summary class="small muted pointer">Technical detail</summary><div class="logtail detail mt6">${esc(x.detail)}</div></details></td>
      <td class="small"><button class="btn" data-action="rerun" data-job="${esc(j.id)}">Try again</button> <button class="btn ghost" data-action="copy-detail">Copy details</button></td></tr>`;
  }

  async function jobs(ctx) {
    const all = await ctx.a.jobs();
    const running = all.filter((j) => j.state === "running");
    const today = C.app.now().toDateString();
    // newest first, by when each ended (the kept checks of an earlier start come after this window's own in the list)
    const done = all.filter((j) => j.state !== "running" && new Date(j.ended || j.started).toDateString() === today)
      .map((j, k) => [j, k]).sort((p, q) => String(q[0].ended || q[0].started).localeCompare(String(p[0].ended || p[0].started)) || q[1] - p[1]).map(([j]) => j);
    // a check with a step that cannot go on later is not kept (runs.keep)
    const lost = running.some((j) => j.notKept && j.steps.length > 1);
    return `<h1>Running</h1><p class="muted">Long checks run in the background. You can keep using the window, or close it: the step that is running finishes, ${lost ? "but the steps after it do not start. Start the check again for them." : "and the next start of Concord does the steps that are missing."}</p>
      ${running.length ? running.map((j) => ui.progressRows(j, { log: true, logOpen: C.app.logOpen })).join("") : ui.emptyState({ title: "Nothing is running", body: "Check again on Home or on a card starts a check. It shows here with a bar per step." })}
      <div class="panel" data-part="finished"><h3>Finished today</h3>${done.length ? `<table><tbody>${done.map((j) => finishedRow(j, all)).join("")}</tbody></table>` : '<p class="muted small">No check has finished today.</p>'}</div>`;
  }

  C.routes = C.routes || {};
  C.routes.jobs = jobs;
})(window.Concord);
