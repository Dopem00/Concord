// The data adapter: the ONE door between the pages and the host. Every read of the workspace and every action (run a
// command, stop it, open a folder, a confirmed write) goes through it, so the pages never know whether they run in the
// window (bridge adapter: the host's protocol, Bridge/Protocol.cs + js/bridge.js) or from disk (fake adapter: sample
// data, for development, page tests and screenshots).
//
// Interface (every method returns a Promise unless noted):
//   kind                     "bridge" | "fake"  (property)
//   info()                   { app, concord: { version, found }, capabilities: [...], workspace: { instance, profile,
//                            root } | null, settings }
//   read(path)               parsed JSON of a workspace file (path relative to the workspace root, "state\\crashes.json");
//                            a text file's text; null when it does not exist; rejects { code: "damaged" | ..., message }
//   readText(path)           the file as text (reports, .jsonl); null when missing
//   list(dir)                [{ name, bytes, modified }] of the files in a workspace folder; [] when missing
//   list(dir, { folders })   the same with the folders too ({ name, folder: true }, folders first; the SkySteward cards)
//   call(args, opts)         a READ-ONLY concord command, waited for: { exit_code, outcome, stdout, stderr, error_line,
//                            error_key }. For the commands that answer on stdout (status --json, setup --json)
//   run(plan, opts)          a plan { title, steps: [{ id, label, args }] }: one concord.exe per step, in order; a step
//                            that fails or is stopped ends the plan (the rest: "skipped"); a failed houseCARL
//                            step only leaves out itself and what is built on it ("left", job.left = { steps, error }). opts: { online: the user said
//                            Allow this time to the Nexus question, tokens: { <step id>: write token } }. -> { job_id }
//   jobs()                   the jobs of this window (running and finished), shape below
//   stop(job_id)             Stop: the host asks the step to end, then ends its process tree (DESIGN 8)
//   token(args)              a one-time write token for exactly these arguments: { token }. A write (saves clean,
//                            crashes verdict, ledger record) runs only with it, so only from its confirm dialog
//   openFolder(path), openFile(path)   Explorer / the report's program, workspace paths only (the host checks)
//   openExternal(url)        the default browser, allow-listed hosts only (the host checks)
//   copyText(text)           the clipboard
//   settings()               the window's settings (host names): { mode, internet: never|ask|allow, houseCarl, reSaver,
//                            showCommands, lightTheme, largerText, reduceMotion, checkOnStart, workspace, pickedFolders,
//                            skipped: the row ids of Get ready skipped for the list the window shows, written one by one: setSetting("skip", { row, on }) }
//   setSetting(key, value)
//   routeDrop(dropId, target)  answers the host's "drop" event (lane web B's drop zones; "none" elsewhere)
//   on(event, handler)       "changed" { paths }, "job" { job }, "settings" { settings }, "workspace" { instance, profile } (another list picked), "drag.over", "drag.leave",
//                            "drop" (the host's events as they are). Returns an unsubscribe function (not a Promise)
//
// A job: { id, title, state: running|done|failed|stopped, started, ended, offline, steps: [{ id, label, args, state:
//   wait|running|done|failed|stopped|skipped, done, total, elapsed_s, waiting, exit_code }], log: [lines], stdout: [lines],
//   error: { exit_code, first_line, error_key, tail } }
window.Concord = window.Concord || {};
(function (C) {
  const REQUIRED = ["info", "read", "readText", "list", "call", "run", "jobs", "stop", "token", "openFolder", "openFile",
    "openExternal", "copyText", "settings", "setSetting", "routeDrop", "on"];

  // an adapter must carry the whole interface, so a missing method fails at start, not on a click
  function check(a) {
    const missing = REQUIRED.filter((m) => typeof a[m] !== "function");
    if (missing.length) throw new Error("adapter " + (a.kind || "?") + " lacks: " + missing.join(", "));
    return a;
  }

  // JSON Lines (ledger\changes.jsonl, state\conflicts.jsonl): one object per line, blank lines skipped
  async function readLines(a, path) {
    const t = await a.readText(path);
    if (t == null) return null;
    return t.split(/\r?\n/).filter((l) => l.trim()).map((l) => JSON.parse(l));
  }

  // inside the window: the bridge; ?adapter=fake forces the fake there too (development). From disk: the fake.
  function pick() {
    const q = new URLSearchParams(location.search);
    const host = C.hostBridge;
    if (q.get("adapter") !== "fake" && host && host.inWindow && C.BridgeAdapter) return check(new C.BridgeAdapter(host));
    if (!C.FakeAdapter) throw new Error("no adapter: this is not the window and the fake adapter is not loaded");
    return check(new C.FakeAdapter({ scenario: q.get("scenario") || "normal", speed: q.has("speed") ? Number(q.get("speed")) : 1 }));
  }

  C.adapter = { REQUIRED, check, readLines, pick };
})(window.Concord);
