// The ledger as the pages read it: ledger\changes.jsonl (Concord.Core.Verify.LedgerEntry, snake_case), append-only.
// A correcting entry (corrects = an earlier id) is shown in place of the earlier one, marked corrected, the way
// Concord's own Ledger.Read does; the correcting line itself is not shown twice. Newest first.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const FILE = "ledger\\changes.jsonl";

  function fold(rows) {
    const byId = new Map(rows.map((r) => [r.id, Object.assign({}, r)]));
    const hidden = new Set();
    rows.forEach((r) => {
      const old = r.corrects && byId.get(r.corrects);
      if (!old) return;
      Object.assign(old, { what: r.what, files: r.files, why: r.why, corrected: true });
      hidden.add(r.id);
    });
    return rows.map((r) => byId.get(r.id)).filter((r) => !hidden.has(r.id)).sort((a, b) => String(b.when).localeCompare(String(a.when)));
  }

  async function read(a) {
    const t = await a.readText(FILE);
    if (t == null) return null;
    return fold(t.split(/\r?\n/).filter((l) => l.trim()).map((l) => JSON.parse(l)));
  }

  // kind -> badge colour and the word shown (Ledger.Kinds: deploy | update | setting | mo2 | revert | tool | patch, plus
  // the GUI's own save-clean (M19) and note entries)
  const KIND = { deploy: ["gold", "deploy"], update: ["gold", "update"], setting: ["grey", "setting"], mo2: ["grey", "MO2"], revert: ["amber", "revert"],
    "save-clean": ["green", "cleaned save"], tool: ["grey", "tool"], note: ["grey", "note"], patch: ["gold", "patch"] };
  // an MO2 change in words: its reason, without the prefix and the counts the file keeps beside it
  const said = (e) => String(e.what || "").replace(/^MO2 write: /, "").replace(/ - mods: .* \| plugins: .*$/, "").replace(/^undo [0-9-]+ \((.*)\)$/, "Undone: $1");
  const why = (e) => String(e.why || "").replace(/^concord mo2 [0-9-]+ by .*$/, "asked for through Concord");
  F.ledger = { FILE, fold, read, KIND, said, why };
})(window.Concord);
