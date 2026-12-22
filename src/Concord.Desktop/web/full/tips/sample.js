// The fake's `setup --json` answer for the full pages (from disk only): tool_tips per companions id, from the shipped
// tips-data.js with its made-up found states, and the Codex row (codex/sample.js). Web A's / web B's fake answer
// setup --json with the full checklist; this one carries only what the full pages read.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  S.tips = C.full.tipsData;
  S.calls.push({ match: (a) => a[0] === "setup" && a[1] === "--json", answer: (a, f) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify(Object.assign({ tool_tips: S.tips || {} }, S.setupExtra ? S.setupExtra(f) : {})) }) });
})(window.Concord);
