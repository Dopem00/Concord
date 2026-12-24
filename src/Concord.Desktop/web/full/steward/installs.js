// "Installs" (SkySteward's installation history, ported from SkySteward by Piranha91): which archive went into which mod
// folder, its version, its Nexus page and the installer choices, as Concord Capture records them inside Mod Organizer
// while you install. Reads state\installs.json (`installs show --json`, concord-installs/1). Read only: the window does not
// install Concord Capture into Mod Organizer (a separate later step); without it the card says what is missing.
window.Concord = window.Concord || {};
(function (C) {
  const F = (C.full = C.full || { pages: [], homeCards: [], dialogs: {} });
  const { esc, badge, plural, n, ext } = C.util;
  const ST = () => F.steward;
  const FILE = "state\\installs.json";
  const OP = { install: "Installed", merge: "Merged into the folder", replace: "Replaced the folder" };
  const CHOICES = { available: ["green", "Choices recorded"], "not-applicable": ["grey", "No installer"], missing: ["amber", "Choices not recorded"], unknown: ["grey", "Choices unknown"] };

  async function load(a) { const r = await ST().read(a, FILE); return r.error ? { error: r.error } : { d: r.data }; }
  const gapCount = (g) => g ? (g.unrecorded || []).length + (g.different_archive || []).length + (g.missing_folders || []).length : 0;

  F.homeCards.push({
    id: "steward-installs", order: 88,
    async render(ctx) {
      const s = await load(ctx.adapter);
      const base = { href: "card/installs", icon: "&#x1F4E5;", title: "Installs", run: "installs show --json" };
      if (s.error) return ST().failed(base, s.error);
      if (!s.d) return ST().notYet(Object.assign(base, { big: "Concord has not read an installation history yet.", small: "It is recorded by Concord Capture, an optional add-on for Mod Organizer. It is not in this download." }));
      const d = s.d;
      if (!d.capture_folder) return ST().card(Object.assign(base, { kind: "gone", tag: badge("grey", "Needs Concord Capture"), big: "Needs Concord Capture in Mod Organizer to record your installs.", small: "It records which archive went into which folder, its version and your installer choices, while you install.", foot: "Concord Capture: Your tools" }));
      // gaps: null + gaps_error (the gap check failed): not "Up to date" over a check that did not run (polish020)
      const folders = d.folders || [], gaps = gapCount(d.gaps), bad = d.conflict || (d.problems || []).length, noGaps = !d.gaps && !!d.gaps_error;
      return ST().card(Object.assign(base, {
        kind: bad ? "urgent" : gaps || (d.pending || []).length ? "warn" : "good",
        tag: d.conflict ? badge("red", "History in two versions") : (d.problems || []).length ? badge("red", plural(d.problems.length, "problem")) : gaps ? badge("grey", plural(gaps, "folder") + " not recorded") : noGaps ? badge("grey", "Not compared yet") : badge("green", "Up to date"),
        big: `${plural(folders.length, "mod folder")} with a recorded history, ${plural(d.events || 0, "archive")} in all.`,
        small: (d.pending || []).length ? `${plural(d.pending.length, "install")} still waiting for an answer in Mod Organizer.` : gaps ? `${plural(gaps, "folder")} Concord did not see you install. That is normal for mods you had before.` : noGaps ? `Concord could not compare your mod folders with the history: ${esc(d.gaps_error)}` : "Every folder Concord knows has its archives recorded.",
        foot: "Recorded in Mod Organizer",
      }));
    }
  });

  function folder(f) {
    return `<details class="item"><summary><span class="t">${esc(f.mod)}</span> <span class="small muted">${plural((f.applied || []).length, "archive")}</span>${f.complete ? "" : ` ${badge("amber", "First install not recorded")}`}</summary>
      <div class="body"><table><thead><tr><th>Archive</th><th>Version</th><th>What</th><th>Installer</th><th>Date</th></tr></thead><tbody>${(f.applied || []).map((e) => {
        const ch = CHOICES[e.choices] || CHOICES.unknown;
        return `<tr><td><b>${esc(e.archive)}</b>${e.nexus_mod ? `<br>${ST().page(e.nexus_mod, "Nexus " + e.nexus_mod + (e.nexus_file ? ", file " + e.nexus_file : ""))}` : ""}</td>
          <td>${e.version ? esc(e.version) + `<div class="small muted">${esc(e.version_source || "")}</div>` : `<span class="small muted">unknown${e.version_unknown_reason ? ": " + esc(e.version_unknown_reason) : ""}</span>`}</td>
          <td class="small">${esc(OP[e.operation] || e.operation)}</td><td>${badge(ch[0], ch[1])}</td><td class="small">${esc(e.date || "")}</td></tr>`; }).join("")}</tbody></table>
        ${f.unrecorded_base ? `<p class="small muted">What was in this folder before is not recorded: ${esc(f.unrecorded_base)}</p>` : ""}</div></details>`;
  }

  async function view(ctx) {
    const s = await load(ctx.adapter);
    const what = `<p>Which archive went into which mod folder, its version, its Nexus page and your installer choices, as Concord Capture records them while you install in Mod Organizer.</p>`;
    const why = `<p>Mod Organizer keeps one version per folder. This history keeps each archive, so an update knows what you had and which choices to repeat.</p>`;
    const args = ["installs", "show", "--json"];
    if (s.error) return F.detail({ title: "Installs", args, what, why, todo: "<p>Press Check again.</p>", body: ST().errorPanel(s.error) });
    if (!s.d) return F.detail({ title: "Installs", args, what, why, todo: "<p>Put Concord Capture into Mod Organizer, install mods as usual, then press Check again.</p>", body: `<div class="panel"><h3>No history yet</h3><p>Concord Capture, a small add-on for Mod Organizer, writes this history while you install. It is optional, and it is not in Concord's download: <a href="#tools">Your tools</a> says where to get it.</p><p class="muted">With it in place, press Check again to read what it wrote.</p></div>` });
    const d = s.d;
    if (!d.capture_folder) return F.detail({ title: "Installs", args, what, why,
      // Concord Capture is in neither 0.2.0 zip (it has not run in a real Mod Organizer yet): say where it is (re-tests 21 Dec, B4)
      todo: `<p>Concord Capture is a small Mod Organizer plugin. It is optional and not in this download. Its source is in the companion-mo2 folder of ${ext("https://github.com/Dopem00/Concord/tree/main/companion-mo2", "Concord on GitHub")}, with the steps to install it. Give it this folder: <span class="mono">${esc(d.suggested_folder || "")}</span>. From then on every install through Mod Organizer is recorded.</p>`,
      body: `<div class="panel">${badge("grey", "Needs Concord Capture")} <p>No installation history for this list yet. Concord Capture records installs only while it runs, so it knows nothing about the mods you installed before.</p>
        <p class="small muted">Setting it up in Mod Organizer is a separate step; this window does not change Mod Organizer. <a href="#tools">Your tools</a></p></div>${ST().CREDIT}` });
    const g = d.gaps || {};
    const gapRows = [["unrecorded", "Concord did not see the install"], ["different_archive", "Installed from another download since"], ["missing_folders", "Installed once, folder now gone"]]
      .filter(([k]) => (g[k] || []).length).map(([k, label]) => `<tr><td>${esc(label)}</td><td class="small">${g[k].map((r) => esc(r.folder)).join(", ")}</td></tr>`).join("");
    return F.detail({ title: "Installs", args, what, why,
      todo: `<p>Nothing to do for a folder with its archives recorded. A gap is a lead, not an error: installs made while Concord Capture was off can be recorded by hand in Mod Organizer.</p>`,
      copy: `Installs (Concord Capture): ${(d.folders || []).length} folder(s).\n` + (d.folders || []).map((f) => `- ${f.mod}: ${(f.applied || []).map((e) => e.archive + (e.version ? " " + e.version : "")).join(", ")}`).join("\n"),
      body: `${d.conflict ? `<div class="panel" role="alert">${badge("red", "History in two versions")} ${esc(d.conflict)}<p class="small muted">Concord shows nothing as settled until Concord Capture publishes one version again.</p></div>` : ""}
        ${(d.problems || []).length ? `<div class="panel" role="alert">${badge("red", plural(d.problems.length, "problem"))}<ul class="small">${d.problems.map((p) => `<li>${esc(p)}</li>`).join("")}</ul></div>` : ""}
        ${(d.pending || []).length ? `<div class="panel">${badge("amber", plural(d.pending.length, "install") + " waiting")} <span class="small">Answer them in Mod Organizer (Tools, Concord Capture): ${d.pending.map((p) => esc(p.archive)).join(", ")}</span></div>` : ""}
        <div class="panel"><h3>${plural((d.folders || []).length, "mod folder")}</h3>${(d.folders || []).map(folder).join("") || `<p class="muted">No install recorded yet.</p>`}
          <p class="small muted">Capture folder: <span class="mono">${esc(d.capture_folder)}</span>${(d.others || []).length ? `; also bound to this Mod Organizer folder, not read: ${d.others.map((o) => `<span class="mono">${esc(o)}</span>`).join(", ")}` : ""}.</p></div>
        ${gapRows ? `<div class="panel"><h3>Gaps</h3><table><tbody>${gapRows}</tbody></table>${(g.capture_off || []).length ? `<p class="small muted">Concord Capture was off ${plural(g.capture_off.length, "time")}.</p>` : ""}</div>` : d.gaps_error ? `<div class="panel small">${badge("grey", "Not compared yet")} ${esc(d.gaps_error)}</div>` : ""}
        ${ST().CREDIT}` });
  }

  F.pages.push({ route: /^card\/installs(\/|$)/, render: view });
})(window.Concord);
