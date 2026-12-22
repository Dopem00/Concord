// Sample data for the fake adapter (from disk only): Codex in `setup --json` ai_apps and `connect codex` answers in the
// CLI's own shape. Paths are made up (C:\Users\you\...). The review routes pick a variant: #full/codex/guide-override
// (AGENTS.override.md exists), /existing (a [mcp_servers.concord] Concord did not add), /undo-edited (the block was edited).
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const HOME = "C:\\Users\\you\\.codex", CFG = HOME + "\\config.toml";
  const variant = (f, v) => f.scenario === v || location.hash.includes(v);
  S.codex = { concord: false, guide: false, housecarl: false };
  S.setupExtra = (f) => ({ ai_apps: [{ id: "codex", name: "Codex", found: true, one_click: true,
    found_by: [CFG], looked_in: ["PATH (codex)", CFG], config_file: CFG, config_key: "mcp_servers", guide: S.codex.guide }] });
  const block = `# >>> concord (added by Concord Desktop; Remove takes it out again)
[mcp_servers.concord]
command = 'C:\\Users\\you\\Tools\\Concord\\concord.exe'
args = ["mcp"]
startup_timeout_sec = 30
tool_timeout_sec = 1260
default_tools_approval_mode = "writes"
# <<< concord`;
  const hcBlock = `# >>> concord: housecarl (added by Concord Desktop; Remove takes it out again)
[mcp_servers.housecarl]
command = 'C:\\Users\\you\\Tools\\Concord\\tools\\houseCARL\\server\\housecarl-mcp.exe'
startup_timeout_sec = 30
tool_timeout_sec = 600
default_tools_approval_mode = "writes"
# <<< concord: housecarl`;
  // `connect codex --part P [--undo] --dry-run --json` in the CLI's own shape (ConnectResult, lane A)
  const SKILLS = ["concord", "concord-ask", "concord-crash-triage", "concord-decide", "concord-map", "concord-rank", "concord-test", "concord-update", "concord-skyrimnet"];
  S.calls.push({ match: (a) => a[0] === "connect" && a[1] === "codex" && a.includes("--dry-run"), answer: (a, f) => {
    const part = a[a.indexOf("--part") + 1], isUndo = a.includes("--undo");
    const on = S.codex[part === "server" ? "concord" : part];
    const r = { app: "codex", part, action: isUndo ? "undo" : "add", dry_run: true, state: "dry-run", message: "", changes: [], file: CFG, backup: null, notes: [], exit: 0 };
    if (!isUndo && on) Object.assign(r, { state: "already", message: "Concord's lines are there already" });
    else if (isUndo) {
      if (variant(f, "undo-edited")) Object.assign(r, { state: "edited", exit: 2, backup: CFG + ".concord-backup-20261220-094512",
        message: "the lines between Concord's markers changed since Concord wrote them: nothing was cut",
        notes: ["  [mcp_servers.concord]", "- tool_timeout_sec = 1260", "+ tool_timeout_sec = 300", "+ enabled = false"] });
      else Object.assign(r, on ? { message: "would remove the marked block", changes: [{ kind: "remove", target: CFG, text: "" }] } : { state: "not-added", message: "nothing to undo" });
    } else if (part === "server" && variant(f, "existing")) Object.assign(r, { state: "exists-outside", exit: 2,
      message: "[mcp_servers.concord]\ncommand = 'D:\\Tools\\concord\\concord.exe'\nargs = [\"mcp\"]" });
    else if (part === "server") Object.assign(r, { message: "would add 9 lines", changes: [{ kind: "backup", target: CFG + ".concord-backup-20261220-094512", text: "" }, { kind: "append", target: CFG, text: block }], backup: CFG + ".concord-backup-20261220-094512" });
    else if (part === "housecarl") Object.assign(r, { message: "would add the houseCARL block", changes: [{ kind: "append", target: CFG, text: hcBlock }], backup: CFG + ".concord-backup-20261220-094512" });
    else {
      r.file = "C:\\Users\\you\\.agents\\skills";
      r.changes = SKILLS.map((s) => ({ kind: "copy", target: "C:\\Users\\you\\.agents\\skills\\" + s + "\\SKILL.md", text: "a Concord skill" }))
        .concat(["concord-settle", "concord-ranker", "concord-reviewer"].map((h) => ({ kind: "copy", target: HOME + "\\agents\\" + h + ".toml", text: "a Concord helper" })));
      if (variant(f, "override")) r.notes.push("Codex reads " + HOME + "\\AGENTS.override.md instead of AGENTS.md, so it would never see the note: the note was not written (the skills work without it)");
      else if (a.includes("--agents-note")) r.changes.push({ kind: "append", target: HOME + "\\AGENTS.md", text: "# >>> concord" });
    }
    return { exit_code: r.exit, stderr: "", stdout: JSON.stringify(r) };
  } });
  S.writes.push({ write: true, match: (a) => a[0] === "connect" && a[1] === "codex",
    apply: (a) => { const part = a[a.indexOf("--part") + 1], undo = a.includes("--undo"); S.codex[part === "server" ? "concord" : part] = !undo;
      return { exit_code: 0, stdout: [JSON.stringify({ app: "codex", part, action: undo ? "undo" : "add", dry_run: false, state: undo ? "removed" : "added", message: "done", changes: [], notes: [], exit: 0 })] }; } });
})(window.Concord);
