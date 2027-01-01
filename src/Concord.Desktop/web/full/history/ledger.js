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

  // 0.2.4 and older wrote the old and the new value of a changed password into the line. The file is never rewritten, so the
  // two values are left out here, as Concord's own Ledger.Read does. Only its own sentences are looked at:
  // "setting MOD: LABEL from A to B (FILE, KEY) in ..." and "undo setting change ID: MOD: LABEL back from B to A"
  const SET = /^(setting (.+?) from )(.+?)( to )(.*)( \(.+, ([^,]+)\) in .*)$/s, UNDONE = /^(undo setting change \S+: (.+?) back from )(.*?)( to )(.*?)((?:; the mod '.*)?)$/s;
  // "LobbyPassCode" is one, "BypassCode" and "compass" are not: asked with "_" between the words, as MORE below
  const PASS = /password|pwd|kennwort/i, PASSW = /(?<!(^|_)(by|com|tres|over|under|sur|encom)_?)pass_?(w_?(or)?[dt]|phrase|code|key)?_?s?_?\d*$/, SHAPE = /(^|[^a-z0-9])(sk|pk|ghp|gho|xox[a-z]|AIza)[-_a-z0-9]{12,}/i;
  const NAME = /secret|credential|webhook|(api|auth|licen[cs]e|private|client|access|service|provider|ai|labs)_?keys?_?\d*$|(^|[._a-z])tokens?_?\d*$/i;
  const PLAIN = /^(not set|true|false|on|off|yes|no|-?\d)$/i, NUMBER = /^-?\d+([.,]\d+)?$/;
  // the rest of Concord's own rule (Secrets.cs), asked with "_" between the words of a name: "Main.sDbPw" is "main_s_db_pw"
  const words = (x) => x.replace(/([a-z0-9])([A-Z])/g, "$1_$2").replace(/([A-Z])([A-Z][a-z])/g, "$1_$2").toLowerCase().replace(/[^\p{L}\p{N}]+/gu, "_");
  const MORE = /(^|_)(pw|psw|mdp|pin|creds?|o_?auth)\d*$|mot_?de_?passe|contrase(n|ñ|ny)a|парол|密码|密碼|密钥|パスワード|비밀번호|(^|[^a-z])s?(senha|has[lł]o|[sş]ifre|parola(?!_?chiave))|(^|_)s?clave\d*$/;
  const TALK = /(tts|stt|llm|open_?router|deep_?gram|deep_?seek|gemini|google|anthropic|claude|azure|groq|mistral|cartesia|nexus(_?mods)?|hugging_?face|cohere|replicate|inworld|play_?ht|fish_?audio)_?keys?_?\d*$/;
  // one pass of a shader, and no password
  const RENDER = /(^|_)(shaders?|blur|bloom|render(er|ing)?|shadows?|depth|technique|ssao|ssr|taa|dof|lens|sharpen(ing)?|denoise|tone_?map(ping)?|composite|post_?process(ing)?)_(.*_)?pass(es)?_?\d*$/;
  // but "[Shadow Realm] pass=hunter2" is one: letters with a digit or a sign between them
  const CHOSEN = /^(?=.*\p{L})(?=.*[\d\-!@])/u;
  const named = (x, v) => { const w = words(x); return PASS.test(x) || (!RENDER.test(w) || CHOSEN.test(v)) && PASSW.test(w) || MORE.test(w) || !NUMBER.test(v) && (NAME.test(x) || TALK.test(w) && v.length > 9); };
  const hidden = (names, v) => !PLAIN.test(v) && (SHAPE.test(v) || names.some((x) => named(x, v)));
  function told(what) {
    const r = /^(redo \S+: .+? - )(.+)( again \(an update had undone it\))$/.exec(what);
    if (r) return r[1] + r[2].split(/, (?=[^,=]+ = )/).map((s) => { const at = s.indexOf(" = "); return at > 0 && hidden([s.slice(0, at)], s.slice(at + 3)) ? s.slice(0, at) + " = <secret>" : s; }).join(", ") + r[3];
    const m = SET.exec(what) || UNDONE.exec(what);
    if (!m) return what;
    const names = [m[2].slice(m[2].lastIndexOf(": ") + 1).trim(), (m[7] || "").trim()];
    if (!hidden(names, m[3]) && !hidden(names, m[5])) return what;
    const cover = (v) => v === "not set" ? v : "<secret>";
    return m[1] + cover(m[3]) + m[4] + cover(m[5]) + m[6];
  }

  // a hand edit as it was typed ("sUserPass=x", "[Main] sUserPass = x")
  const line = (t) => t == null ? t : String(t).replace(/([^\s,;=:]+)(\s*[=:]\s*)("[^"]*"|[^\s,;]+)/g, (x, k, e, v) => hidden([k], v.replace(/^"|"$/g, "")) ? k + e + "<secret>" : x);

  // the stored decisions, a pin or a hand edit of an older Concord on what counts as a password now
  function covered(d) {
    for (const x of (d && d.items) || []) {
      if (x.kind === "pin") {
        const key = String(x.what || "").split(" ").filter((w) => !/[\\/]|\.(ini|json|toml|ya?ml|txt|cfg)$/i.test(w));
        for (const f of ["value", "now"]) if (x[f] && hidden(key, String(x[f]))) x[f] = "<secret>";
      }
      if (x.kind === "redo" || x.kind === "pin") for (const f of x.kind === "pin" ? ["why"] : ["what", "value", "how", "why"]) x[f] = line(x[f]);
    }
    return d;
  }

  async function read(a) {
    const t = await a.readText(FILE);
    if (t == null) return null;
    return fold(t.split(/\r?\n/).filter((l) => l.trim()).map((l) => JSON.parse(l)).map((r) => Object.assign(r, { what: told(String(r.what || "")) })));
  }

  // kind -> badge colour and the word shown (Ledger.Kinds: deploy | update | setting | mo2 | revert | tool | patch, plus
  // the GUI's own save-clean (M19) and note entries)
  const KIND = { deploy: ["gold", "deploy"], update: ["gold", "update"], setting: ["grey", "setting"], mo2: ["grey", "MO2"], revert: ["amber", "revert"],
    "save-clean": ["green", "cleaned save"], tool: ["grey", "tool"], note: ["grey", "note"], patch: ["gold", "patch"] };
  // an MO2 change in words: its reason, without the prefix and the counts the file keeps beside it
  const said = (e) => String(e.what || "").replace(/^MO2 write: /, "").replace(/ - mods: .* \| plugins: .*$/, "").replace(/^undo [0-9-]+ \((.*)\)$/, "Undone: $1");
  const why = (e) => String(e.why || "").replace(/^concord mo2 [0-9-]+ by .*$/, "asked for through Concord");
  F.ledger = { FILE, fold, read, told, covered, KIND, said, why };
})(window.Concord);
