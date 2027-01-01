// Updates card: state\updates-plan.json (concord updates plan, straight to api.nexusmods.com, behind the Internet
// switch: Never runs it --offline, Ask me each time asks first). The newest version per row is the successor file's, else
// the page's (latest, M10), else state\nexus.json's page_version by mod id.
(function (C) {
  const { esc, badge, n, when, plural, ext } = C.util;
  const ui = C.ui, K = C.cards;
  const PATH = "state\\updates-plan.json";
  // the plan's tier codes (UpdatePlan.Tier, the CLI's updates-plan.md: "1 safe, 2 safe + config redo, 3 update + redo
  // step, H held, Q check by hand, ! page gone"), in words (updates020: the page showed the codes, "• H", "• -")
  const TIER = {
    "1": ["green", "No risk found"], "2": ["amber", "Read the notes, then update"], "3": ["amber", "Update, then redo a step"],
    H: ["grey", "Held back"], Q: ["grey", "Check by hand"], "!": ["red", "Page gone"], "-": ["grey", "Nothing to do"]
  };
  // every row in exactly one group, in the order the page lists them (rows that need you first, up to date last)
  const GROUPS = [
    ["update", "Newer version", "an update to install"], ["held", "Held back", "a pre-release or a hold of yours"],
    ["hand", "Check by hand", "Concord can't tell if it is an update"], ["filegone", "File removed", "the author removed your file"],
    ["pagegone", "Page gone", "the Nexus page is hidden or deleted"], ["noid", "No file id", "Concord can't tell which file you have"],
    ["notasked", "Not asked", "Concord has no answer from Nexus"], ["current", "Up to date", ""]
  ];
  const ORDER = Object.fromEntries(GROUPS.map(([k], i) => [k, i]));
  const TIER_ORDER = { "1": 0, "2": 1, "3": 2 };
  const PAGE = 100;

  function group(r) {
    if (r.verdict === "NOT-FETCHED") return "notasked";
    if (r.tier in TIER_ORDER) return "update";
    if (r.tier === "H") return "held";
    if (r.verdict === "FILE-GONE" || r.verdict === "FILE-REMOVED") return "filegone";
    if (r.tier === "!" || /^PAGE-/.test(r.verdict || "")) return "pagegone";
    if (r.tier === "Q") return "hand";
    if (r.verdict === "NO-FILEID") return "noid";
    return "current";
  }
  // a DLL is made for one version of the game: such an update is counted under "need care", so its badge says it too
  const tierWords = (r) => r.tier === "1" && r.has_dll ? ["amber", "Update, then check its DLL"] : TIER[r.tier] || ["grey", r.tier || "?"];
  // the Nexus page: rows carry the page's name (page), the link is made from the mod id; an older plan's URL is kept
  const pageUrl = (r) => /^https?:\/\//.test(r.page || "") ? r.page : r.mod_id ? `https://www.nexusmods.com/skyrimspecialedition/mods/${encodeURIComponent(r.mod_id)}` : "";
  const sorted = (rows) => rows.map((r) => ({ r, g: group(r) }))
    .sort((a, b) => ORDER[a.g] - ORDER[b.g] || (TIER_ORDER[a.r.tier] ?? 9) - (TIER_ORDER[b.r.tier] ?? 9) || String(a.r.folder).localeCompare(String(b.r.folder)))
    .map((x) => x.r);

  async function load(ctx) {
    const [r, nx] = await Promise.all([K.readOr(ctx, PATH), K.readOr(ctx, "state\\nexus.json")]);
    if (r.error) return K.errorModel(r.error, PATH);
    const internet = (ctx.settings && ctx.settings.internet) || "ask";
    if (!r.data) return internet === "never" ? { state: "gone", level: "gone", internet } : { state: "empty", level: "empty", internet };
    const u = r.data, v = u.verdicts || {};
    const rows = sorted(u.rows || []);
    const counts = Object.fromEntries(GROUPS.map(([k]) => [k, 0]));
    for (const x of rows) counts[group(x)]++;
    const pageVersion = {};
    for (const m of (nx.data && nx.data.mods) || []) if (m.mod_id != null) pageVersion[String(m.mod_id)] = m.page_version;
    const latest = (row) => (row.successor && row.successor.version) || row.latest || pageVersion[String(row.mod_id)] || null;
    const newer = counts.update;
    // care: an update with a step to redo after it (tier 2, 3) or a DLL to check on this runtime
    const care = rows.filter((x) => group(x) === "update" && (x.tier === "2" || x.tier === "3" || x.has_dll)).length;
    const redo = rows.filter((x) => group(x) === "update" && (x.redo || []).length).length;
    // an offline plan (--offline, Internet Never) asks nobody: its pages are the cache's (nexus_taken, maybe none), and the
    // mods with no cached page are NOT-FETCHED. Those are "not known", never "up to date", and the time Nexus was really
    // asked is nexus_taken, not the plan's own taken (AI re-test 21 Dec, B3)
    const notAsked = u.not_asked || v["NOT-FETCHED"] || counts.notasked;
    // no_answer: Nexus was asked and stayed silent (no network, an outage): not_asked mods have no answer either
    const askedAt = u.offline || u.no_answer ? u.nexus_taken || "" : u.taken;
    const look = newer || counts.held || counts.hand || counts.filegone || counts.pagegone || notAsked;
    // --mod: the last check looked at a few mods only and says nothing about the rest of the list
    const only = (u.only || []).length;
    return { state: "ok", level: look ? "look" : u.linked && !only && counts.noid < u.linked ? "ok" : "ref", only, u, v, rows, counts, newer, latest, care, redo, internet, notAsked, askedAt, offline: !!u.offline, noAnswer: !!u.no_answer };
  }

  function onlineNote(m) {
    const silent = m.u && m.noAnswer ? `<b>Nexus did not answer</b> at the last check (${when(m.u.taken, C.app.now())})${m.notAsked ? `, so ${plural(m.notAsked, "mod was", "mods were")} not looked up` : ""}. Check again later. ` : "";
    const asked = !m.u ? "" : m.noAnswer ? silent + (m.askedAt ? `The answers shown are from ${when(m.askedAt, C.app.now())}.` : "") : m.askedAt ? `Last asked ${when(m.askedAt, C.app.now())}.${m.offline ? ` The last check ran offline (${when(m.u.taken, C.app.now())}): it used those answers and asked nobody.` : ""}`
      : `Concord has not asked Nexus yet: the last check ran offline (${when(m.u.taken, C.app.now())}) and had no earlier answers.`;
    if (m.internet === "never") return `${badge("grey", "Nexus not asked")} Internet is set to <b>Never</b> in <a href="#settings">Settings</a>, so this card shows the last answers Concord has and their date. ${asked}`;
    if (m.internet === "allow") return `${badge("grey", "Asks Nexus")} This card asks Nexus directly for version numbers and changelogs (api.nexusmods.com, mod ids only, no account, no key). Internet is set to <b>Allow</b> in <a href="#settings">Settings</a>. ${asked}`;
    return `${badge("grey", "Asks Nexus first")} This card asks Nexus directly for version numbers and changelogs (api.nexusmods.com, mod ids only, no account, no key). Internet is set to "Ask me each time" in <a href="#settings">Settings</a>, so <b>Check again</b> asks you first. ${asked} With "Never", the card shows the last answers it has and their date.`;
  }

  const NO_LINK = ["None of your mods is linked to its Nexus page.", "Concord compares versions through that link. MO2 sets it for a mod you download through it; for another mod, set the mod's Nexus ID in MO2."];
  const noLink = (m) => !m.u.linked && !m.rows.length;

  function tile(m) {
    const base = { id: "updates", icon: "&#x21BB;", title: "Updates", href: "#card/updates", level: m.level, cmd: "updates plan" };
    if (m.state === "error") return Object.assign(base, { big: "Concord's update notes could not be read.", small: "Open the card for what happened and Try again." });
    if (m.state === "empty") return Object.assign(base, { big: "Not checked yet.", small: "Open this card and press Check now: it asks Nexus for newer versions of your mods." });
    if (m.state === "gone") return Object.assign(base, { badgeText: "Internet: Never", big: "The update check asks Nexus, and Internet is set to Never.", small: "Concord has no update answers from before. Allow it once in Settings, or keep it off: every other card works offline.", foot: "Settings &gt; Internet", go: "Open" });
    // no mod knows its Nexus page: nothing was compared, so nothing is "up to date"
    if (noLink(m)) return Object.assign(base, { badgeText: "Nothing to compare", big: NO_LINK[0], small: NO_LINK[1], foot: "" });
    const c = m.counts;
    const all = m.notAsked && m.notAsked >= (m.u.linked || 0);
    const notKnown = m.notAsked && !all ? `${plural(m.notAsked, "mod was", "mods were")} not looked up (Nexus ${m.noAnswer ? "did not answer" : "not asked"}), so ${m.notAsked === 1 ? "its" : "their"} newest version is not known. ` : "";
    const also = [c.held ? `${n(c.held)} held back` : "", c.hand ? `${n(c.hand)} to check by hand` : "",
      c.filegone ? `${plural(c.filegone, "installed file")} removed from Nexus` : "", c.pagegone ? `${plural(c.pagegone, "page")} gone` : ""].filter(Boolean);
    return Object.assign(base, {
      badgeText: m.newer ? `${n(m.newer)} newer` : m.notAsked ? "Not known" : also.length ? "Look" : m.level === "ref" ? "Not all checked yet" : "Up to date",
      big: m.newer ? `${plural(m.newer, "mod has", "mods have")} a newer version.${m.care ? ` ${n(m.care)} ${m.care === 1 ? "needs" : "need"} care: a step to redo after updating, or a DLL to check.` : ""}`
        : all ? (m.noAnswer ? "Not known yet: Nexus did not answer." : "Not known yet: Concord has not asked Nexus about your mods.") : m.notAsked ? "No newer version among the mods Concord has answers for."
        : also.length ? "No update ready to install." : m.only ? `The last check was only for ${plural(m.only, "mod")}: no newer version.`
        : c.noid ? "No newer version among the mods Concord can compare." : "Every linked mod is on its newest version.",
      small: `${notKnown}${c.noid ? `${plural(c.noid, "mod has", "mods have")} no file number in Mod Organizer, so Concord cannot tell which file you have. ` : ""}${also.length ? also.join(", ") + ". " : ""}${m.redo ? `${m.redo === 1 ? "1 update" : n(m.redo) + " updates"} would undo a hand edit of yours.` : ""}${!all ? "" : m.internet === "never" ? "Internet is set to Never in Settings, so the update check does not ask Nexus." : "Open this card and press Check again: it asks Nexus for newer versions of your mods."}`,
      foot: m.askedAt ? `${m.offline || m.noAnswer ? "Nexus answers from" : "Asked Nexus"} ${when(m.askedAt, C.app.now())}${m.offline ? "; not asked this time (offline)" : m.noAnswer ? "; Nexus did not answer this time" : ""}${m.internet === "never" ? " (Internet is Never now)" : ""}`
        : m.noAnswer ? `Nexus did not answer ${when(m.u.taken, C.app.now())}` : `Nexus not asked: the check ran offline${m.internet === "never" ? " (Internet is Never)" : ""}`
    });
  }

  function row(m, r) {
    const t = tierWords(r);
    const latest = m.latest(r);
    const have = r.have || r.installed;
    // a row Nexus was not asked about: the version from Concord's mod facts is shown as that, not as a checked answer
    // your file is gone from the page: "removed" only where nothing newer is there to install
    const gone = r.verdict === "FILE-GONE" || r.verdict === "FILE-REMOVED";
    const newest = r.verdict === "NOT-FETCHED" ? `${badge("grey", m.noAnswer ? "No answer" : "Not asked")}${latest ? `<br><span class="small muted">mod facts say ${esc(latest)}</span>` : ""}`
      : gone && latest && group(r) !== "filegone" ? `${esc(latest)}<br><span class="small muted">your old file is gone from Nexus</span>`
      : gone ? `${badge("grey", "removed")}${latest ? `<br><span class="small muted">page: ${esc(latest)}</span>` : ""}`
      : latest ? esc(latest) : "?";
    const url = pageUrl(r);
    const pageName = r.page && !/^https?:\/\//.test(r.page) && r.page !== r.folder ? `<br><span class="small muted">${esc(r.page)}</span>` : "";
    return `<tr data-mod="${esc(r.folder)}" data-group="${group(r)}"><td class="u-mod"><b>${esc(r.folder)}</b>${pageName}${url ? `<br><span class="small">${ext(url, "Nexus page")}</span>` : ""}</td>
      <td class="u-ver">${esc(have || "?")}${have && r.installed && have !== r.installed ? `<br><span class="small muted" title="meta.ini">MO2: ${esc(r.installed)}</span>` : ""}</td><td class="u-ver">${newest}</td><td class="u-care">${badge(t[0], t[1])}</td>
      <td class="small u-why">${(r.why || []).map(esc).join("<br>")}${r.changelog ? `<br><span class="muted">${esc(r.changelog)}</span>` : ""}${(r.redo || []).map((x) => `<br>${badge("amber", "Your edit")} ${esc(x.text || x.title || x)}`).join("")}</td></tr>`;
  }

  // the rows of one group (or every group but Up to date: "action"; or "all"), 100 a page; the group and the page are in
  // the address: #card/updates/<group>/<page> (3,048 rows made one 300,000-px table, up to date first; updates020)
  function table(m, ctx) {
    const parts = (ctx && ctx.parts) || [];
    const want = parts[1] || "action";
    const g = want === "all" || want === "action" || m.counts[want] != null ? want : "action";
    const rows = g === "all" ? m.rows : g === "action" ? m.rows.filter((r) => group(r) !== "current") : m.rows.filter((r) => group(r) === g);
    const pages = Math.max(1, Math.ceil(rows.length / PAGE));
    const at = Math.min(pages, Math.max(1, parseInt(parts[2], 10) || 1));
    const shown = rows.slice((at - 1) * PAGE, at * PAGE);
    const href = (k, p) => `#card/updates/${k}/${p}`;
    const action = m.rows.length - m.counts.current;
    const chip = (k, label, count) => `<a class="btn ghost${g === k ? " on" : ""}" href="${href(k, 1)}" data-group="${k}"${g === k ? ' aria-current="true"' : ""}>${esc(label)} (${n(count)})</a>`;
    const chips = `<div class="pc-kinds" role="group" aria-label="Show" data-part="groups">${chip("action", "Needs a look", action)}
      ${GROUPS.filter(([k]) => k !== "current" && m.counts[k]).map(([k, l]) => chip(k, l, m.counts[k])).join("")}
      ${chip("current", "Up to date", m.counts.current)}${chip("all", "All", m.rows.length)}</div>`;
    const pager = pages < 2 ? "" : `<div class="pc-pager" data-part="pager">${at > 1 ? `<a class="btn ghost" href="${href(g, at - 1)}">&#x2190; Previous</a>` : ""}
      <span class="small muted">Mods ${n((at - 1) * PAGE + 1)} to ${n((at - 1) * PAGE + shown.length)} of ${n(rows.length)} &middot; page ${at} of ${pages}</span>
      ${at < pages ? `<a class="btn ghost" href="${href(g, at + 1)}">Next &#x2192;</a>` : ""}</div>`;
    const note = g === "action" && !rows.length ? `<p class="small muted" data-part="none">Nothing needs a look: every mod Concord could check is on its newest version.</p>` : "";
    return `${chips}${pager}${note}${shown.length ? `<table class="updates"><thead><tr><th>Mod</th><th>You have</th><th>Newest</th><th>Care</th><th>Why</th></tr></thead><tbody>${shown.map((r) => row(m, r)).join("")}</tbody></table>` : ""}${pager}`;
  }

  function page(m, ctx) {
    const frame = (body, wwd) => ui.detailFrame(Object.assign({ title: "Updates", plan: "updates", report: "state\\updates-plan.md", cmd: "updates plan", body }, wwd || {}));
    const WWD = {
      what: "<p>Your installed mods against their Nexus pages: newer versions, files the author removed, and what each update would undo.</p>",
      why: "<p>An update with a DLL or new plugin can break a running save. An update can also wipe a hand edit you made inside the mod.</p>",
      todo: "<p>Start with the ones where Concord found no risk. This does not say whether an old save survives an update. Read the changelog of the others first. Concord lists the downloads. You install them in MO2 as usual.</p>"
    };
    if (m.state === "error") return frame(ui.errorPanel(C.errors.explain(m.error), { card: "updates" }));
    if (m.state === "empty") return frame(`<div class="panel small" data-part="online">${onlineNote(m)}</div>` + ui.emptyState({ title: "Not checked yet", body: `Concord has not asked Nexus about your mods' versions yet. Check now ${m.internet === "allow" ? "asks Nexus" : "asks you first, then asks Nexus"} for newer versions, with your mods' ids only.`, action: { label: "Check now", action: "check", card: "updates" }, cmd: "updates plan" }), WWD);
    if (m.state === "gone") return frame(`<div class="panel small" data-part="online">${onlineNote(m)}</div>` + ui.emptyState({ title: "No update answers yet", body: "With Internet set to Never, Concord does not ask Nexus, and it has no answers from before. Change it in Settings if you want this card; everything else works offline." }), WWD);
    if (noLink(m)) return frame(ui.emptyState({ title: "Nothing to compare", body: NO_LINK.join(" ") }), WWD);
    // every row is counted in one box; a box opens its rows (Not asked only when there are any)
    const stats = GROUPS.filter(([k]) => k !== "notasked" || m.counts.notasked).map(([k, l, hint]) =>
      `<a class="stat" href="#card/updates/${k}/1" data-stat="${k}"><div class="n">${n(m.counts[k])}</div><div class="l">${esc(l)}</div>${hint ? `<div class="l small muted">${esc(hint)}</div>` : ""}</a>`).join("");
    const body = `<div class="panel small" data-part="online">${onlineNote(m)}</div>
      <div class="summary" data-part="stats">${stats}</div>
      ${m.rows.length ? `<div class="panel" data-part="rows">${table(m, ctx)}</div>` : ""}
      <div class="row"><button class="btn" data-action="copy-downloads">&#x2398; Copy the list of updates</button><span class="muted small">Copies text and downloads nothing: the newer versions, the files to check by hand and the removed ones, each with its Nexus page. You download and install them yourself.</span><span class="copied" aria-live="polite"></span></div>`;
    return frame(body, WWD);
  }

  // what to fetch or look at, in the page's order: newer versions, check by hand, removed files (held ones wait)
  function downloads(m) {
    return (m.rows || []).filter((r) => ["update", "hand", "filegone"].includes(group(r)))
      .map((r) => `${r.folder}\t${r.have || r.installed || "?"} -> ${m.latest(r) || "?"}\t${pageUrl(r)}\t${tierWords(r)[1]}`).join("\n");
  }

  function text(m) {
    if (m.state !== "ok") return "Updates: not checked yet.";
    const c = m.counts;
    const head = `Updates (${m.askedAt ? `Nexus answers of ${m.askedAt}` : m.noAnswer ? "Nexus did not answer" : "Nexus not asked"}${m.offline ? ", offline" : ""}): ` +
      GROUPS.filter(([k]) => k !== "notasked" || c.notasked).map(([k, l]) => `${n(c[k])} ${l.toLowerCase()}`).join(", ") + ".";
    const lines = [];
    for (const [k, l] of GROUPS) {
      if (k === "current" || !c[k]) continue;
      lines.push("", `${l} (${n(c[k])}):`);
      for (const r of m.rows.filter((x) => group(x) === k))
        lines.push(`- ${r.folder}: ${r.have || r.installed || "?"} -> ${m.latest(r) || "?"} (${tierWords(r)[1]})${(r.why || []).length ? " " + r.why.join("; ") : ""}`);
    }
    if (c.current) lines.push("", `Up to date: ${n(c.current)} mods (not listed).`);
    return [head, ...lines].join("\n");
  }

  // the Internet switch decides --offline (app.js gate); the plan names the step only
  const plan = () => ({ title: "Updates", steps: [{ id: "updates", label: "Newer versions on Nexus", args: ["updates", "plan"], nexus: "updates" }] });

  K.register({ id: "updates", title: "Updates", icon: "&#x21BB;", order: 5, load, tile, page, text, plan, downloads, group, TIER, GROUPS });
})(window.Concord);
