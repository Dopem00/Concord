// The exact file of a Fix it step (0.2.2, lane fix022).
// - "Find the exact files" runs `fixit files`: Concord reads the file list of each page named in the steps (the Internet
//   question first) and writes state\fixit-files.json: which file fits the game version, and in whose words.
// - Every link opens in the user's browser. Concord downloads nothing: "Get it with MO2" is Nexus' own page with its
//   download button; the browser hands the file to MO2 when MO2 is set up for Nexus links.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, cmd, plural, ext, day, $$ } = C.util;
  const FILE = "state\\fixit-files.json";
  const STATE = { sure: ["green", "The file"], likely: ["amber", "Likely the file"], same: ["grey", "You have it"], choose: ["amber", "You choose"],
    none: ["grey", "No file"], "not-asked": ["grey", "Not asked"], "no-page": ["grey", "Not on Nexus"] };
  const PLACE = { OPTIONAL: "optional file", UPDATE: "update file", MISCELLANEOUS: "miscellaneous file", OLD_VERSION: "old file", ARCHIVED: "archived file" };

  const load = (a) => a.read(FILE).catch(() => null);
  const wants = (i) => ["skse", "dll", "known-fix", "check"].includes(i.kind) && /nexusmods\.com\/skyrimspecialedition\/mods\/\d+/.test(i.url || "");
  const size = (kb) => kb >= 1024 ? `${(kb / 1024).toFixed(1)} MB` : `${kb} KB`;

  // SKSE goes into the game folder, not into MO2: no MO2 link for it
  function fileHtml(f, kind) {
    const about = [f.version ? `version ${f.version}` : "", f.date, f.size ? size(f.size) : "", PLACE[f.category] || "main file"].filter(Boolean).join(", ");
    return `<p><b>${esc(f.name)}</b> <span class="muted">(${esc(about)})</span>${f.says ? `<br><span class="muted">Its author writes: ${esc(f.says)}</span>` : ""}
      <br>${ext(f.page, "Open this file on Nexus")}${kind === "skse" ? "" : ` &nbsp; ${ext(f.mo2, "Get it with MO2")}`}</p>`;
  }

  // under a step: its file, or the files to choose from
  function stepHtml(r, i) {
    const s = r ? (r.steps || []).find((x) => x.do === i.do && (x.url || "") === (i.url || "")) : null;
    if (!s) return "";
    const [tone, word] = STATE[s.state] || ["grey", s.state];
    return `<div class="small" data-part="fix-file"><p>${badge(tone, word)} ${esc(s.say)}${s.asked ? ` <span class="muted">Asked Nexus ${esc(day(s.asked))}.</span>` : ""}</p>
      ${(s.file ? [s.file] : s.others || []).map((f) => fileHtml(f, i.kind)).join("")}</div>`;
  }

  // above the steps: the button, and what the two links do
  function panel(r, items) {
    const pages = new Set((items || []).filter(wants).map((i) => i.url));
    if (!pages.size) return "";
    const asked = r && (r.steps || []).some((x) => x.state !== "not-asked");
    return `<div class="panel" data-part="fix-files"><p>${asked ? "Concord looked at the Nexus pages. What it found is under each step." : r ? "Nexus gave no answer about these pages yet." : `A Nexus page often has several files. Concord can look at ${plural(pages.size, "page")} and name the file for your game version.`} Concord downloads nothing.</p>
      ${asked ? `<ul class="small"><li><b>Open this file on Nexus</b> shows the file on its page in your browser.</li>
        <li><b>Get it with MO2</b> opens the same file with Nexus' download button for mod managers. Press it there, and MO2 downloads the file. MO2 must be set up to handle Nexus links.</li></ul>` : ""}
      <div class="row"><button class="btn${r ? "" : " primary"}" data-find-files="${r ? "again" : "first"}">${r ? "Ask Nexus again" : "Find the exact files"}</button></div>
      ${cmd("fixit files")}</div>`;
  }

  async function find(ctx, again) {
    const args = ["fixit", "files"].concat(again ? ["--refresh"] : []);
    const id = await F.start(ctx, { title: "Find the exact files", steps: [{ id: "fixit-files", label: "Reading the file lists on Nexus", args }] });
    if (!id) return;
    F.toast("&#x23F3; Looking for the files. The page fills in when it ends.");
    const j = await F.ended(ctx, id);
    if (j.state === "failed") F.toast(`&#x2716; ${esc((j.error && j.error.first_line) || "Concord could not look for the files.")}`);
    // the window draws only Home and the cards anew when a file changes
    if (j.state === "done" && ctx.rerender && F.fixitFiles.here()) await ctx.rerender();
  }

  function bind(root, ctx) {
    $$("[data-find-files]", root).forEach((b) => b.addEventListener("click", async () => {
      if (b.disabled) return;
      b.disabled = true;
      try { await find(ctx, b.dataset.findFiles === "again"); } finally { if (b.isConnected) b.disabled = false; }
    }));
  }

  // still on the page (a look at the Internet can take a while), and no dialog open
  const here = () => /^#full\/fixit/.test(location.hash) && !document.querySelector("#scrim.on");

  F.fixitFiles = { here, load, stepHtml, panel, find, bind };
})(window.Concord);
