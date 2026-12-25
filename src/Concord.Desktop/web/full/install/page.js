// Installing a dropped zip (DESIGN 11.4, 11.5; screenshots 24_, 03j_-03l_). Only standalone tools (houseCARL, ReSaver++,
// ffmpeg, Papyrus Pitfalls), only unpacked (never run, except the one test start in "done"), into Concord's tools folder,
// one folder each. The work is `concord tools install` (lane C, concord-tools-install/1); the page draws its states:
//   check   -> `tools install ARCHIVE --name NAME --dry-run --json` (lists and checks the archive, writes nothing): nonet |
//              check | update / needs-update (tools\<Label> exists) | wrong | other | unsafe | busy | unreadable
//   Install -> the confirm dialog's token, then `tools install ARCHIVE --name NAME [--update] --json` as a job: done |
//              rollback | busy | failed (the last stdout line is the answer)
//   Remove  -> `tools remove NAME --json` (Recycle Bin), only for a tool in its own folder in tools\; loose -> the tip
// The fingerprint row follows the Internet switch: Allow compares with Nexus (--fingerprint), Ask offers "Compare with
// Nexus" (only the MD5, through houseCARL), Never says so and offers nothing. The content checks are the gate either way.
// Busy (Grok p324/p332): the CLI checks that the folder can move before anything moves, and a cut-off update is put right
// by the next `tools` listing or install; the dialog says close the program and Try again.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, cmd, ext, $$ } = C.util;
  const ok = (t) => `<li>${badge("green", "OK")} ${t}</li>`, no = (t) => `<li>${badge("red", "Stop")} ${t}</li>`, skip = (t) => `<li>${badge("grey", "Skipped")} ${t}</li>`;
  const PAGES = { houseCARL: "https://www.nexusmods.com/skyrimspecialedition/mods/181738", "ReSaver++": "https://www.nexusmods.com/skyrimspecialedition/mods/196293", ffmpeg: "https://ffmpeg.org/download.html",
    "Papyrus Pitfalls": "https://www.nexusmods.com/skyrimspecialedition/mods/204994" };
  const leaf = (p) => String(p || "").split(/[\\/]/).pop();
  // the page shows the label; the command takes the name
  const NAME = { houseCARL: "housecarl", "ReSaver++": "resaver", ffmpeg: "ffmpeg", "Papyrus Pitfalls": "pitfalls", WHAM: "wham", "7-Zip": "7z" };
  const LABEL = Object.fromEntries(Object.entries(NAME).map(([k, v]) => [v, k]));
  const nameOf = (tool) => NAME[tool] || String(tool || "").toLowerCase();
  const labelOf = (name) => LABEL[name] || name;

  // a standalone tool's drop zone (for web B's rows after the merge): drop the zip (install) or the folder / exe (remember)
  const dropZone = (tool, exe) => `<div class="dropzone slim tooldrop" data-tool="${esc(tool)}" data-drop="tool:${esc(nameOf(tool))}" tabindex="-1"><b>&#x2B07; Drop the ${esc(tool)} zip (or 7z / rar) here.</b> It holds <span class="mono">${esc(exe)}</span>.
      Or unzip it yourself into <span class="mono">tools\\${esc(tool)}</span> in Concord's folder.
      <div class="row" data-fs="mt-6px"><button class="btn ghost" data-open-tools="${esc(tool)}">&#x1F4C2; Open tools folder</button><button class="btn ghost" data-act="check" data-title="Check again" data-args='["setup"]'>&#x21BB; Check again</button></div></div>`;

  // what an archive can do to the PC; anything else Concord does not unpack is only too big, locked or oddly named
  const DANGER = ["zip-slip", "link", "bomb"];
  const known = (tool) => !!NAME[tool];

  // one state -> [title, body, buttons]; v = the --check verdict (NEEDS_FROM_CLI I1), internet = the switch
  function state(v, internet) {
    const fp = v.fingerprint || {};
    const fpRow = fp.state === "match" ? ok(`Its fingerprint matches ${esc(fp.nexus)} on Nexus.`)
      : fp.state === "nomatch" ? `<li>${badge("amber", "No match")} Nexus does not know this file. It may be a repack; the other checks passed.</li>`
      : fp.state === "failed" ? `<li>${badge("grey", "Not compared")} Concord could not ask Nexus this time. The other checks passed.</li>`
      : internet === "never" ? skip(`Not compared with Nexus: your Internet setting is "Never".`)
      : internet === "allow" ? skip(`Not compared with Nexus.`)
      : skip(`Not compared with Nexus: your Internet setting is "Ask me each time". <button class="btn ghost" data-fingerprint>Compare with Nexus</button>`);
    // houseCARL's setup program is not for Concord (LEAD_NOTE_1); the zip holds it, so the dialog says it too
    const hc = v.tool === "houseCARL" && v.mode !== "ai" ? `<p data-part="hc-note"><b>Do not run houseCARL-Setup.exe. It is only for AI apps.</b> Concord does the rest.</p>` : "";
    // the version of the copy that is there; not every program tells one
    const hasNr = (x) => !!x.old && x.old.version !== "the installed copy";
    const S = {
      // Install it for me: what comes, from where, to where, before anything is loaded (tools get --dry-run)
      get: () => [`Install ${esc(v.tool)} ${esc(v.get.version)}?`, `<table class="b-gettable"><tbody><tr><td>What</td><td><b>${esc(v.tool)} ${esc(v.get.version)}</b>, ${esc(v.get.mb)}</td></tr>
          <tr><td>From</td><td class="mono small">${esc(v.get.from)}</td></tr><tr><td>To</td><td class="mono small">${esc(v.get.to)}</td></tr></tbody></table>
        <p>This is the author's own download. Concord checks that it got exactly the file it knows, then unpacks it and starts it once.</p>${v.update ? `<p>The copy you have now goes to the Recycle Bin once the new one works.</p>` : ""}${hc}
        ${internet === "allow" ? "" : `<p class="small muted">Pressing Install uses the internet this one time.</p>`}`,
        `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="install">Install</button>`],
      getting: () => [`Installing ${esc(v.tool)}`, `<div class="bar" data-fs="m-8px-0" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-label="Downloading"><i data-pct="0" data-getbar></i></div><p class="small muted" data-getsay></p>
        <p class="small">Downloading ${esc(v.get.mb)}, checking it, unpacking it. If you stop or the connection breaks, nothing is left behind.</p>`,
        `<button class="btn ghost" id="no" data-close="stop">Stop</button>`],
      // a newer version, and the version before (tools update / back, concord-tools-update/1)
      updating: () => [v.back ? `Going back to ${esc(v.tool)}${v.to ? " " + esc(v.to) : ""}` : `Updating ${esc(v.tool)}${v.to ? " to " + esc(v.to) : ""}`, `<div class="bar" data-fs="m-8px-0" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-label="${v.back ? "Going back" : "Updating"}"><i data-pct="0" data-getbar></i></div><p class="small muted" data-getsay></p>
        <p class="small">${v.back ? "Concord tries the kept copy once" : "Concord downloads the file, checks it and tries it once"} beside the one you use. Only when it starts does it take its place.</p>`,
        `<button class="btn ghost" id="no" data-close="stop">Stop</button>`],
      switched: () => [{ done: `${esc(v.tool)}${v.to ? " " + esc(v.to) : ""} is ready`, none: "Nothing to change", busy: `${esc(v.tool)} is in use`, yours: "Concord does not change this copy",
          rollback: `${esc(v.tool)}${v.to ? " " + esc(v.to) : ""} did not start, so yours stays`, stopped: `Changing ${esc(v.tool)} was stopped` }[v.cli_state] || `${esc(v.tool)} was not changed`,
        `<p data-part="switched" data-state="${esc(v.cli_state)}">${esc(String(v.message || "Concord gave no answer.").replace(/[.\s]+$/, ""))}.</p>${v.notes && v.notes.length ? `<ul class="small">${v.notes.map((n) => `<li>${esc(n)}</li>`).join("")}</ul>` : ""}`,
        `${v.page ? `<a class="btn ghost" href="${esc(v.page)}" data-ext="1">Its page &#x2197;</a>` : ""}${v.cli_state === "busy" ? `<button class="btn ghost" id="no" data-close>Close</button><button class="btn primary" data-close="retry">Try again</button>` : `<button class="btn primary" id="no" data-close>OK</button>`}`],
      asknewer: () => [`Look for newer versions?`, `<p>Concord asks github.com which version of your helper programs is the newest. Sent: only the names of those programs' pages. Nothing is downloaded.</p>`,
        `<button class="btn ghost" id="no" data-close>Not now</button><button class="btn primary" data-close="look">Look now</button>`],
      offline: () => [`Concord may not use the internet`, `<p>Your Internet setting is Never, so Concord did not download ${esc(v.tool)}. Download the zip yourself and drop it on this window, or change the setting.</p>`,
        `<a class="btn ghost" href="#settings" data-close>Settings</a><button class="btn primary" id="no" data-close>OK</button>`],
      // a big zip takes a while to look into
      looking: () => [`Looking into ${esc(leaf(v.file))}&hellip;`, `<p data-part="looking">Concord looks at what is inside. Nothing is unpacked or changed yet.</p>`,
        `<button class="btn ghost" id="no" data-close>Cancel</button>`],
      // a zip dropped without a row that holds none of Concord's programs: one plain sentence
      unknown: () => [`Concord does not use this one`, `<div class="pathbox">${esc(leaf(v.file))}</div><p data-part="unknown-zip">${v.is_mod ? "This is a mod: install it in Mod Organizer." : "There is no program in it that Concord uses. If it is a mod, install it in Mod Organizer."} Nothing was unpacked.</p>`,
        `<button class="btn primary" id="no" data-close>OK</button>`],
      folder: () => [`Copy ${esc(v.tool)} into Concord's tools folder?`, `<div class="pathbox">${esc(v.file)} &middot; ${esc(v.size)}</div>
        <p>Concord copies ${esc(v.files)} files to <span class="mono">${esc(v.dest)}</span> and starts ${esc(v.tool)} once to check it. The folder you dropped stays as it is.</p>${hc}`,
        `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="install">Copy it</button>`],
      check: () => v.format === "folder" ? S.folder() : [`Install ${esc(v.tool)} from this zip?`, `<div class="pathbox">${esc(leaf(v.file))} &middot; ${esc(v.size)}</div>${hc}
        <ul class="checks">${ok(`It is a ${esc(v.format || "zip")} with ${esc(v.files)} files (${esc(v.unpacked)} unpacked). Concord only unpacks it; it runs nothing.`)}
          ${ok(`<span class="mono">${esc(leaf(v.exe))}</span> is inside${/[\\/]/.test(v.exe) ? ` (in <span class="mono">${esc(v.exe.split(/[\\/]/)[0])}\\</span>)` : ""}, so this is ${esc(v.tool)}.`)}
          ${ok(`Every file stays inside <span class="mono">tools\\${esc(v.tool)}</span>. No name in the zip leads anywhere else.`)}${fpRow}</ul>
        <p>It goes into <span class="mono">${esc(v.dest)}</span>.${v.zone === false ? "" : ` The files keep Windows' "downloaded from the internet" mark, as if you had unzipped it yourself.`}</p>
        ${fp.state !== "match" ? `<p class="small muted">The other checks are enough to install. The Nexus comparison only adds "this is the file the author uploaded".</p>` : ""}`,
        `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="install">Install</button>`],
      update: () => [`Update ${esc(v.tool)}${hasNr(v) ? " " + esc(v.old.version) : ""}${v.version ? " to " + esc(v.version) : ""}?`, `<ul class="checks">${ok(`The ${v.format === "folder" ? "folder" : "zip"} is ${esc(v.tool)}${v.version ? " " + esc(v.version) : ""} (the same checks as a new install).`)}${fpRow}</ul>
        <ol class="small" data-fs="m-6px-0-8px-18px"><li>Concord stops the ${esc(v.tool)} it started (if one runs).</li><li>Your ${hasNr(v) ? esc(v.old.version) : "copy"} is moved aside to <span class="mono">${esc(v.old.kept_as)}</span>, not deleted.</li><li>${esc(v.version || "The new one")} moves in, and Concord starts it once to check it answers.</li><li>It works: the old copy goes to the Recycle Bin (a drive without one: it stays beside the new one). It does not: ${esc(v.version || "the new one")} is taken out, ${hasNr(v) ? esc(v.old.version) : "your copy"} is put back, and you are told why.</li></ol>`,
        `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="install">Update</button>`],
      wrong: () => [`This doesn't look like ${esc(v.tool)}`, `<div class="pathbox">${esc(leaf(v.file))}</div>
        <ul class="checks">${no(`There is no <span class="mono">${esc(leaf(v.expect))}</span> in it.`)}</ul>
        <p>It holds ${(v.inside || []).map((x) => `<span class="mono">${esc(x)}</span>`).join(", ")}${v.is_mod ? ": that is a mod for the game. Mods go through Mod Organizer, not into Concord's tools folder" : ""}. Nothing was unpacked.</p>`,
        `${PAGES[v.tool] ? `<a class="btn ghost" href="${esc(PAGES[v.tool])}" data-ext="1">${esc(v.tool)}'s page &#x2197;</a>` : ""}<button class="btn primary" id="no" data-close>OK</button>`],
      other: () => [`This is ${esc(v.other.tool)}, not ${esc(v.tool)}`, `<div class="pathbox">${esc(leaf(v.file))}</div>
        <ul class="checks">${ok(`<span class="mono">${esc(v.other.exe)}</span> is inside, so this is ${esc(v.other.tool)}.`)}</ul>
        <p>You dropped it on the ${esc(v.tool)} row. Install it as ${esc(v.other.tool)} instead, into <span class="mono">tools\\${esc(v.other.tool)}</span>?</p>`,
        `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="install-other">Install as ${esc(v.other.tool)}</button>`],
      unsafe: () => !DANGER.includes(v.reason) ? S.odd() : v.format === "folder" ? [`Concord will not copy this folder`, `<div class="pathbox">${esc(v.file)}</div><ul class="checks">${no(esc(v.why))}</ul>
        <p>Nothing was copied. Drop the zip instead, or drop the folder again and choose "Use it where it is".</p>`, `<button class="btn primary" id="no" data-close>OK</button>`] : [`Concord will not unpack this zip`, `<div class="pathbox">${esc(leaf(v.file))}</div>
        <ul class="checks">${no({ "zip-slip": `One name in it, <span class="mono">${esc(v.offending)}</span>, would land outside ${known(v.tool) ? `<span class="mono">tools\\${esc(v.tool)}</span>` : "the folder it is unpacked into"}.`,
          bomb: `It would unpack to ${esc(v.unpacked)}, far more than its size of ${esc(v.size)} suggests.`, link: `One entry, <span class="mono">${esc(v.offending)}</span>, is a link that points somewhere else.` }[v.reason])}</ul>
        <p>Real tool downloads never do this, so Concord stops before unpacking anything. Get the zip again from the tool's own page.</p>`,
        `<button class="btn primary" id="no" data-close>OK</button>`],
      // too big, locked, a name Windows cannot make: no danger, only nothing Concord unpacks by itself
      odd: () => [`Concord does not ${v.format === "folder" ? "copy this folder" : "unpack this one"} by itself`, `<div class="pathbox">${esc(v.format === "folder" ? v.file : leaf(v.file))}</div>
        <ul class="checks"><li>${badge("amber", "Note")} ${v.reason === "password" ? "It is locked with a password." : v.reason === "big" ? `It is bigger than a helper program: ${esc(v.why)}.` : `<span class="mono">${esc(v.offending)}</span>: ${esc(v.why)}.`}</li></ul>
        <p>${v.format === "folder" ? `Nothing was copied. Drop the folder again and choose "Use it where it is".`
          : `Nothing was unpacked. Get it again from the tool's own page${known(v.tool) ? `, or unzip it yourself into <span class="mono">tools\\${esc(v.tool)}</span> in Concord's folder and press Check again` : ""}.`}</p>`,
        `${PAGES[v.tool] ? `<a class="btn ghost" href="${esc(PAGES[v.tool])}" data-ext="1">${esc(v.tool)}'s page &#x2197;</a>` : ""}<button class="btn primary" id="no" data-close>OK</button>`],
      busy: () => [`${esc(v.tool)} is in use`, `<p>A program is using this ${esc(v.tool)} right now${v.by ? ` (${esc(v.by)})` : ", often an AI app's session that started it"}, so its folder cannot be moved. Nothing was changed. Close that program (or wait until it is done), then press Try again.</p>`,
        `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="retry">Try again</button>`],
      unpack: () => [`Installing ${esc(v.tool)}`, `<div class="bar" data-fs="m-8px-0" role="progressbar" aria-valuenow="${v.pct || 0}" aria-valuemin="0" aria-valuemax="100" aria-label="Unpacking"><i data-pct="${v.pct || 0}" data-getbar></i></div>
        <p class="small muted" data-getsay></p>
        <p class="small">Concord ${v.format === "folder" ? "copies" : "unpacks"}${v.files ? ` ${esc(v.files)} files` : ""} into a temporary folder first; <span class="mono">tools\\${esc(v.tool)}</span> gets it in one step when everything is there and checked, so a stop half-way leaves nothing behind.</p>`,
        `<button class="btn ghost" id="no" data-close="stop">Stop</button>`],
      done: () => [`${esc(v.tool)}${v.version ? " " + esc(v.version) : ""} is installed`, `<ul class="checks">${ok(`In <span class="mono">tools\\${esc(v.tool)}</span>.`)}${ok(`Concord started it once: ${v.profile ? esc(v.profile) : "it answered"}.`)}</ul>
        ${v.old_stays ? `<p>The old copy was not deleted. It is in <span class="mono">${esc(v.old_stays)}</span>; delete it yourself when you no longer want it.</p>` : ""}
        <p>The ${esc(v.tool)} row now says Found.${v.tool === "houseCARL" ? " The plugin check and your MCM menus' hotkeys are on." : ""}</p>`,
        `<button class="btn ghost" data-open-tools="${esc(v.tool)}">&#x1F4C2; Open folder</button><button class="btn primary" id="no" data-close>Done</button>`],
      rollback: () => [`The new ${esc(v.tool)} did not start, so the old one is back`, `<p>The new ${esc(v.tool)}${v.version ? " " + esc(v.version) : ""} stopped with an error when Concord tried it. ${v.old && v.old.version !== "the installed copy" ? `Your ${esc(v.old.version)}` : "Your copy from before"} is back in <span class="mono">tools\\${esc(v.tool)}</span> and works as before${v.cli_state ? "; the new files were taken out again" : `. The ${esc(v.version)} files went to the Recycle Bin`}.</p>
        <details><summary class="small muted" data-fs="cursor-pointer">Technical detail</summary><div class="logtail" data-fs="mt-6px-ws-normal">${esc(v.error)}</div></details>`,
        `<button class="btn ghost" data-act="copy" data-text="${esc(C.util.share.anonymize(v.error))}">Copy details</button><button class="btn primary" id="no" data-close>OK</button>`],
      unreadable: () => [`Concord cannot read this file`, `<div class="pathbox">${esc(leaf(v.file))}</div><p>${esc(v.message || "It is not a zip, 7z or rar that opens, or it is damaged.")} Nothing was unpacked. Download it again from the tool's own page.</p>`,
        `${v.page ? `<a class="btn ghost" href="${esc(v.page)}" data-ext="1">${esc(v.tool)}'s page &#x2197;</a>` : ""}<button class="btn primary" id="no" data-close>OK</button>`],
      failed: () => [`${esc(v.tool)} was not installed`, `<p>${v.first ? `Concord ${v.format === "folder" ? "copied" : "unpacked"} it and started it once to check it, and it did not answer. The new files were taken out again, so nothing is installed.` : esc(v.message || "A step stopped half way.")} ${v.first ? "" : `Concord put the tools folder back as it was${v.old && v.old.version !== "the installed copy" ? `, with your ${esc(v.old.version)}` : ""}.`}</p>
        ${v.first && v.message ? `<p class="small muted">${esc(v.message)}</p>` : ""}
        ${v.notes && v.notes.length ? `<details><summary class="small muted" data-fs="cursor-pointer">Technical detail</summary><div class="logtail" data-fs="mt-6px-ws-normal">${v.notes.map(esc).join("<br>")}</div></details>` : ""}`,
        `<button class="btn ghost" data-act="copy" data-text="${esc(C.util.share.anonymize(v.error || v.message || ""))}">Copy details</button><button class="btn primary" id="no" data-close>OK</button>`],
      stopped: () => [`Installing ${esc(v.tool)} was stopped`, `<p>You stopped it before it finished. Whatever it left half-done (an unfinished unpack, or an update's old copy moved aside) is put right the next time Concord lists its tools, which this page does now. The ${esc(v.tool)} row shows what is installed.</p>`,
        `<button class="btn primary" id="no" data-close>OK</button>`],
      removed: () => [`${esc(v.tool)} is in the Recycle Bin`, `<p>${esc(v.message || "")}</p>`, `<button class="btn primary" id="no" data-close>OK</button>`],
      kept: () => [`${esc(v.tool)} is removed, its files are kept`, `<p>${esc(v.message || "")}</p>`, `<button class="btn primary" id="no" data-close>OK</button>`],
      remove: () => [`Remove ${esc(v.tool)}?`, `<p>The folder <span class="mono">tools\\${esc(v.tool)}</span> goes to the Recycle Bin, so you can still get it back. On a drive without a Recycle Bin the folder stays, under a new name. Concord forgets it; the cards that need it are greyed out and say what still works.</p>
        <p class="small muted">Remove is only offered for tools inside Concord's tools folder. A file you picked somewhere else is only forgotten (Clear), never deleted.</p>`,
        `<button class="btn ghost" id="no" data-close>Cancel</button><button class="btn primary" data-close="remove">Remove</button>`],
      loose: () => [`${esc(v.tool)} is loose in the tools folder`, `<p>Concord found <span class="mono">tools\\${esc(leaf(v.exe))}</span> and uses it. That works. Tip: move it, with the files that came with it, into its own folder <span class="mono">tools\\${esc(v.tool)}</span>, so another tool's files can never overwrite its files.</p>`,
        `<button class="btn ghost" data-open-tools="${esc(v.tool)}">&#x1F4C2; Open tools folder</button><button class="btn primary" id="no" data-close>OK</button>`]
    };
    return (S[v.state] || S.check)();
  }
  const dialogHtml = (v, internet) => { const [t, body, btns] = state(v, internet); return `<h2 id="modal-title">${t}</h2>${body}<div class="row" data-fs="jc-flex-end-mt-12px">${btns}</div>${cmd(v.get ? `tools get ${nameOf(v.tool)} --dry-run --json` : `tools install <archive>${NAME[v.tool] ? ` --name ${nameOf(v.tool)}` : ""} --dry-run --json`)}`; };

  // ---------- the flow ----------
  // the dry run; --fingerprint when the switch says Allow, or when the user pressed Compare with Nexus (that one time)
  async function checkArchive(ctx, tool, archive, extra) {
    const s = await ctx.adapter.settings();
    const fp = s.internet === "allow" || (extra || []).includes("--fingerprint");
    // no name: a zip dropped anywhere; Concord looks which program it is
    const args = ["tools", "install", archive].concat(tool ? ["--name", nameOf(tool)] : [], ["--dry-run", "--json"], fp ? ["--fingerprint"] : []);
    const r = await ctx.adapter.call(args, { online: fp && s.internet !== "never" });
    const j = F.lastJson(r.stdout);
    if (j) {
      const v = Object.assign(F.read.install(j, tool), { mode: s.mode });
      if (!tool && v.state === "wrong") v.state = "unknown";
      if (!v.tool) v.tool = tool || "this file";
      return { v, internet: s.internet };
    }
    return { v: { state: "failed", tool: tool || "This file", file: archive, message: F.firstLine(r) || "Concord gave no answer.", notes: [] }, internet: s.internet };
  }

  // the look into the archive, said in a dialog while it takes. null: the person closed it, dropped another file or went to
  // another page meanwhile, so the answer is not drawn over what they do now
  async function look(ctx, tool, archive, extra) {
    const at = location.hash;
    let over = false, c;
    Promise.resolve(ctx.openModal(dialogHtml({ state: "looking", tool: tool || "this file", file: archive }))).then(() => { over = true; });
    try { c = await checkArchive(ctx, tool, archive, extra); }
    catch (e) { c = { v: { state: "failed", tool: tool || "This file", file: archive, message: (e && e.message) || String(e), notes: [] } }; }
    if (over) return null;
    if (location.hash === at) return c;
    ctx.closeModal();
    F.toast("You left the page, so Concord did not ask. Nothing was changed.");
    return null;
  }

  async function open(ctx, tool, archive) {
    let c = await look(ctx, tool, archive);
    if (!c) return null;
    let { v, internet } = c;
    if (!tool && NAME[v.tool]) tool = v.tool;
    for (;;) {
      const r = await ctx.openModal(dialogHtml(v, internet), (m) => {
        const fpb = m.querySelector("[data-fingerprint]");
        if (fpb) fpb.addEventListener("click", () => ctx.closeModal("fingerprint"));
        bindOpenTools(m, ctx);
      });
      if (r === "install") return install(ctx, tool, archive, v, internet);
      if (r === "install-other") tool = labelOf((v.other && v.other.name) || nameOf(v.other.tool));
      else if (r !== "retry" && r !== "fingerprint") return null;
      c = await look(ctx, tool, archive, r === "fingerprint" ? ["--fingerprint"] : []);
      if (!c) return null;
      ({ v, internet } = c);
    }
  }

  // Stop in the Installing dialog stops the run (review C22), not only the dialog: the host ends the install's process.
  // A cut-off unpack or update is put right by the next `tools` listing (ToolInstall.Recover), which the page's redraw runs.
  function install(ctx, tool, archive, v, internet) {
    return runInstall(ctx, tool, ["tools", "install", archive, "--name", nameOf(tool), "--json"].concat(v.state === "update" ? ["--update"] : []), v, internet,
      { state: "unpack", tool, files: v.files, format: v.format }, { id: "install" });
  }
  // Install it for me: the program's own download from the fixed list in Concord (concord tools get). The page never names
  // an address; the press on Install is the yes for this one download when the Internet setting asks each time
  async function get(ctx, tool) {
    const s = await ctx.adapter.settings();
    const r = await ctx.adapter.call(["tools", "get", nameOf(tool), "--dry-run", "--json"]);
    const j = F.lastJson(r.stdout), g = j && j.get;
    const v = s.internet === "never" ? { state: "offline", tool }
      : g ? { state: "get", tool, mode: s.mode, update: !!j.installed_exists, get: { ...g, mb: `${Math.max(1, Math.round(g.size / 1048576))} MB` } }
      : { state: "failed", tool, message: (j && j.message) || F.firstLine(r) || "Concord gave no answer.", notes: [] };
    const yes = await ctx.openModal(dialogHtml(v, s.internet));
    if (yes !== "install") return null;
    return runInstall(ctx, tool, ["tools", "get", nameOf(tool), "--json"].concat(v.update ? ["--update"] : []), v, s.internet, { ...v, state: "getting" }, { id: "get", online: true });
  }
  // "Unpacking ffmpeg: 43%"; nothing while the size is not known
  const progressWords = (s) => !s || !s.total ? "" : `${s.part || "Working"}: ${Math.max(0, Math.min(100, Math.round(100 * (s.done || 0) / s.total)))}%`;
  // the download's and the unpacking's own count (bytes) moves the bar of the Installing dialog and the line under it
  function getBar(s) {
    const i = document.querySelector("[data-getbar]");
    if (!i || !s || !s.total) return;
    const pct = Math.max(0, Math.min(100, Math.round(100 * (s.done || 0) / s.total)));
    i.style.width = pct + "%";
    i.parentElement.setAttribute("aria-valuenow", pct);
    const say = document.querySelector("[data-getsay]");
    if (say) say.textContent = progressWords(s);
  }
  // Update and Go back (0.2.4): the press is the yes, also for this one download when the setting asks each time
  async function change(ctx, tool, back) {
    const s = await ctx.adapter.settings(), sub = back ? "back" : "update";
    if (!back && s.internet === "never") { await ctx.openModal(dialogHtml({ state: "offline", tool }, s.internet)); return null; }
    const row = (((C.app && C.app.setup) || {}).checks || []).find((r) => r.id === nameOf(tool)), u = (row && row.update) || {};
    const to = back ? u.before : u.newer && u.newer.version;
    for (;;) {
      const r = await runInstall(ctx, tool, ["tools", sub, nameOf(tool), "--json"], {}, s.internet, { state: "updating", tool, back, to },
        { id: sub, online: !back, title: (back ? "Go back: " : "Update ") + tool, read: (j) => readChange(j, tool) });
      if (r !== "retry") return r;
    }
  }
  const readChange = (j, tool) => ({ state: "switched", cli_state: j.state, tool, to: j.version_after || "", message: j.message, notes: j.notes || [], page: j.state === "yours" ? j.page : null });
  // Look for newer versions: Never asks nobody, Ask means one yes, and concord.exe asks at most once a day
  async function lookNewer(ctx) {
    const s = await ctx.adapter.settings();
    if (s.internet === "never") return null;
    if (s.internet === "ask" && await ctx.openModal(dialogHtml({ state: "asknewer" }, s.internet)) !== "look") return null;
    F.toast("Concord asks github.com&hellip;");
    let r = null;
    try { r = await ctx.adapter.call(["tools", "newer", "--json"], { online: true }); } catch (e) { r = { stdout: "", stderr: (e && e.message) || String(e) }; }
    const j = F.lastJson(r.stdout);
    F.toast(esc(j ? String(j.message || "").replace(/[.\s]+$/, "") + "." : F.firstLine(r) || "Concord gave no answer."));
    if (j && C.B.takeNewer) C.B.takeNewer(j);
    if (j && ctx.rerender) ctx.rerender();
    return j;
  }
  async function runInstall(ctx, tool, args, v, internet, busy, opts) {
    let id = null, stopAsked = false;
    const closed = ctx.openModal(dialogHtml(busy, internet), null, true);
    Promise.resolve(closed).then((r) => { if (r === "stop") { stopAsked = true; if (id) ctx.adapter.stop(id); } });
    const started = await F.write(ctx, opts.title || "Install " + tool, args, { ...opts, wait: false });
    if (!started) { ctx.closeModal(); return null; }
    id = started.id;
    if (stopAsked) ctx.adapter.stop(id);
    const off = ctx.adapter.on("job", (d) => { if (d && d.job && d.job.id === id) getBar(d.job.steps[0]); });
    const j = await F.ended(ctx, id);
    off();
    const res = F.lastJson(j.stdout);
    const out = opts.read ? res ? opts.read(res) : { state: "switched", tool, cli_state: j.state === "stopped" ? "stopped" : "failed",
        message: j.state === "stopped" ? "You stopped it before it finished. If your version was already moved aside, Concord puts it back when it looks at your tools again, which it does now" : (j.error && j.error.first_line) || "The change did not finish" }
      : res ? F.read.install(res, tool) : j.state === "stopped" ? { state: "stopped", tool }
      : { state: "failed", tool, message: (j.error && j.error.first_line) || "The install did not finish.", notes: (j.error && j.error.tail) || [] };
    if (out.state === "rollback" && v.old) out.old = v.old;
    ctx.closeModal();
    return ctx.openModal(dialogHtml(Object.assign({ tool }, out), internet), (m) => bindOpenTools(m, ctx), true).then((r) => { again(ctx); return r; });
  }
  // the page the dialog stands on is drawn again: a tool row's own page (toolways.js), else the full page's
  function again(ctx) {
    const f = ctx.rerender || (F.ctx && F.ctx.rerender);
    if (f) f();
  }

  async function remove(ctx, tool) {
    const r = await ctx.openModal(dialogHtml({ state: "remove", tool }, "ask"));
    if (r !== "remove") return;
    const j = await F.write(ctx, "Remove " + tool, ["tools", "remove", nameOf(tool), "--json"], { id: "remove" });
    const res = j && F.lastJson(j.stdout);
    // no Recycle Bin on that drive: the folder stays, so say where until the user closes it
    if (res && res.state === "removed" && res.kept) await ctx.openModal(dialogHtml({ state: "kept", tool, message: res.message }, "ask"), null, true);
    else if (res && res.state === "removed") F.toast(`&#x2714; ${esc(tool)} is in the Recycle Bin.`);
    else if (res && res.state === "busy") F.toast(`&#x2716; ${esc(tool)} is in use: close the program that uses it, then try again.`);
    else if (res) F.toast(esc(res.message || ""));
    again(ctx);
  }

  // Open tools folder: the host opens Concord's tools folder (or the tool's own folder in it) and nowhere else
  async function openTools(ctx, tool) {
    const a = ctx.adapter;
    try {
      if (typeof a.openToolsFolder === "function") { await a.openToolsFolder(nameOf(tool) === "pitfalls" ? null : nameOf(tool)); return; }
      const r = await a.call(["tools", "open", nameOf(tool), "--json"]);
      await a.openFolder(JSON.parse(r.stdout).path);
    } catch { F.toast("Concord could not open the tools folder."); }
  }
  const bindOpenTools = (root, ctx) => $$("[data-open-tools]", root).forEach((b) => b.addEventListener("click", () => openTools(ctx, b.dataset.openTools)));

  // ---------- drops ----------
  // In the window the host takes the drop (route B): the zone under the pointer is a [data-drop="tool:<name>"] element,
  // the host hands the real path back, and the adapter's "drop" event brings it here. From disk (preview) the browser's
  // own drop gives only the file name, which the fake adapter knows from its samples.
  function bindDrops(root, ctx) {
    if (ctx.adapter.kind === "fake") $$(".tooldrop", root).forEach((z) => {
      z.addEventListener("dragover", (e) => { e.preventDefault(); z.classList.add("over"); });
      z.addEventListener("dragleave", () => z.classList.remove("over"));
      z.addEventListener("drop", (e) => { e.preventDefault(); z.classList.remove("over"); const f = e.dataTransfer.files[0]; if (f) open(ctx, z.dataset.tool, f.name); });
    });
    bindOpenTools(root, ctx);
  }
  // the adapter's drop event (bridge-adapter.js): only drops aimed at a tool row are ours. A folder or an exe is not a
  // zip: the CLI says so (unreadable), and Settings > Tools' Pick remembers a folder.
  function onDrop(d) {
    if (!F.ctx || !d || !/^tool:/.test(d.target || "") || !d.path) return;
    open(F.ctx, labelOf(d.target.slice(5)), d.path);
  }
  if (!F._installDropHook) {
    F._installDropHook = true;
    document.addEventListener("concord-drop", (e) => onDrop(e.detail || {}));
  }

  // ---------- #install: every state on one page (24_); #install/<state> opens that dialog (03j_ check, 03k_ wrong, 03l_ update) ----------
  const ORDER = ["check", "nonet", "wrong", "other", "unsafe", "unpack", "done", "update", "rollback", "busy", "remove", "loose"];
  // tools --json (concord-tools/1) -> one row per standalone tool, with its drop zone and what Concord found
  async function toolRows(ctx) {
    const r = await ctx.adapter.call(["tools", "--json"]);
    const j = F.lastJson(r.stdout);
    return j && Array.isArray(j.tools) ? j : null;
  }
  const EXE = { houseCARL: "housecarl-mcp.exe", "ReSaver++": "resaverpp-cli.exe", ffmpeg: "ffmpeg.exe", "Papyrus Pitfalls": "papyrus-pitfalls.exe" };

  async function view(ctx) {
    const sample = (C.fullSample && C.fullSample.installStates) || null;
    const head = `<div class="crumbs"><a href="#home">Home</a> &rsaquo; Installing a tool from a zip</div><h1>Installing a tool from a zip</h1>
      <p class="muted">Drop a tool's zip (or 7z / rar) on its row. Concord checks it, unpacks it into that tool's own folder and tries it once. Only for programs that are not mods; mods go through Mod Organizer.</p>`;
    const list = ctx.adapter.kind === "fake" ? null : await toolRows(ctx).catch(() => null);
    if (list) {
      const row = (t) => {
        const label = t.label || labelOf(t.name);
        const where = t.found ? (t.in_tools === "own-folder" ? badge("green", "Installed here") : t.in_tools === "loose" ? badge("amber", "Loose in the tools folder") : badge("green", "Found")) : badge("grey", "Not found");
        const path = t.found && t.path ? `<div class="small mono muted">${esc(t.path)}</div>` : "";
        const btns = (t.in_tools === "own-folder" ? `<button class="btn ghost" data-remove="${esc(label)}">Remove&hellip;</button>` : "") + (t.in_tools === "loose" ? `<button class="btn ghost" data-loose="${esc(label)}" data-exe="${esc(t.program)}">Why move it?</button>` : "");
        return `<tr><td><b>${esc(label)}</b><div>${where}</div>${path}${t.page ? `<div class="small">${ext(t.page, label + "'s page")}</div>` : ""}<div class="row" data-fs="mt-6px">${btns}</div></td><td>${t.installable === false ? `<span class="small muted">Not installed from a zip.</span>` : dropZone(label, t.program || EXE[label] || "")}</td></tr>`;
      };
      return `${head}<div class="panel"><table><tbody>${list.tools.map(row).join("")}</tbody></table>
        <p class="small muted">Concord's tools folder: <span class="mono">${esc(list.tools_dir)}</span></p></div>${cmd("tools --json")}`;
    }
    // the window: no tools list is an error to say, never the preview's sample panel (review C21 f)
    if (ctx.adapter.kind !== "fake")
      return `${head}<div class="panel" data-part="tools-list-failed"><p>Could not read the tools list. Press Check again.</p>
        <div class="row" data-fs="mt-6px"><button class="btn" data-recheck>&#x21BB; Check again</button></div></div>${cmd("tools --json")}`;
    return `${head}
      <div class="panel"><h3>Try it</h3><p class="small muted">The tools that live in Concord's tools folder. Drop a zip on a row, or use the buttons (sample files).</p>
        <table><tbody>${[["houseCARL", "housecarl-mcp.exe"], ["ReSaver++", "resaverpp-cli.exe"], ["ffmpeg", "ffmpeg.exe"]].map(([t, exe]) => `<tr><td><b>${esc(t)}</b></td><td>${dropZone(t, exe)}</td></tr>`).join("")}</tbody></table>
        <div class="row" data-fs="mt-8px">${Object.keys((C.fullSample && C.fullSample.archives) || {}).map((k) => `<button class="btn ghost" data-sample-drop="${esc(k)}">Drop &ldquo;${esc(leaf(C.fullSample.archives[k].file))}&rdquo; on ${esc(C.fullSample.archives[k].on)}</button>`).join("")}
          <button class="btn ghost" data-remove="houseCARL">Remove houseCARL&hellip;</button></div></div>
      ${sample ? `<h2>Every state the window can show</h2>
      <div class="grid2">${ORDER.filter((k) => sample[k]).map((k) => { const v = sample[k]; const [t, body, btns] = state(v.v, v.internet || "ask"); return `<div class="panel"><div class="small muted mono">${k}</div><h3>${t}</h3>${body}<div class="row" data-fs="jc-flex-end">${btns.replace(/ id="no"/g, "").replace(/ data-close(="[^"]*")?/g, "")}</div></div>`; }).join("")}</div>` : ""}`;
  }

  F.pages.push({
    route: /^install(\/|$)/, render: view,
    bind(root, ctx, parts) {
      bindDrops(root, ctx);
      $$("[data-recheck]", root).forEach((b) => b.addEventListener("click", () => { if (F.ctx && F.ctx.rerender) F.ctx.rerender(); }));
      $$("[data-sample-drop]", root).forEach((b) => b.addEventListener("click", () => { const s = C.fullSample.archives[b.dataset.sampleDrop]; open(ctx, s.on, s.file); }));
      $$("[data-remove]", root).forEach((b) => b.addEventListener("click", () => remove(ctx, b.dataset.remove)));
      $$("[data-loose]", root).forEach((b) => b.addEventListener("click", () => ctx.openModal(dialogHtml({ state: "loose", tool: b.dataset.loose, exe: b.dataset.exe }, "ask"), (m) => bindOpenTools(m, ctx))));
      const st = parts[1] && C.fullSample && C.fullSample.installStates && C.fullSample.installStates[parts[1]];
      if (st) ctx.openModal(dialogHtml(st.v, st.internet || "ask"), (m) => bindOpenTools(m, ctx));
    }
  });
  F.install = { dropZone, state, open, get, install, remove, update: (ctx, tool) => change(ctx, tool), back: (ctx, tool) => change(ctx, tool, true), lookNewer, openTools, bindDrops, onDrop, checkArchive, progressWords, nameOf, labelOf };
})(window.Concord);
