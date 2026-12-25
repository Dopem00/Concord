// Sample data for the fake adapter (from disk only, never in the window): `tools install --dry-run --json` answers and the
// install job's last line in the CLI's own shape, and every state for the #install gallery. Names and versions are made up.
window.Concord = window.Concord || {};
(function (C) {
  const S = (C.fullSample = C.fullSample || { files: {}, calls: [], writes: [], scenarios: {} });
  const ROOT = "C:\\Users\\you\\Tools\\Concord\\tools";
  const DL = "C:\\Users\\you\\Downloads\\";
  const base = { tool: "houseCARL", format: "zip", size: "41.2 MB", files: 212, unpacked: "118 MB", exe: "server\\housecarl-mcp.exe", version: "2.2.3", dest: ROOT + "\\houseCARL" };
  const V = {
    check: Object.assign({}, base, { state: "check", file: DL + "houseCARL 2.2.3-181738-2-2-3-1765200000.zip", fingerprint: { state: "match", nexus: "houseCARL 2.2.3, main file, uploaded 8 Dec 2026" } }),
    nonet: Object.assign({}, base, { state: "check", file: DL + "houseCARL 2.2.3-181738-2-2-3-1765200000.zip", fingerprint: { state: "skipped" } }),
    wrong: { state: "wrong", tool: "houseCARL", file: DL + "Frost Armour Pack 2.2.0.zip", expect: "housecarl-mcp.exe", is_mod: true, inside: ["Frost Armour Pack.esp", "SKSE\\Plugins\\FrostArmourPack.dll", "meshes\\", "textures\\"] },
    other: { state: "other", tool: "houseCARL", file: DL + "ReSaver++ 1.4.1.zip", other: { tool: "ReSaver++", exe: "resaverpp-cli.exe" } },
    unsafe: { state: "unsafe", tool: "houseCARL", file: DL + "houseCARL-repack.zip", reason: "zip-slip", offending: "..\\..\\concord.exe" },
    unpack: { state: "unpack", tool: "houseCARL", files: 212, done: 136, pct: 64 },
    done: { state: "done", tool: "houseCARL", version: "2.2.3", profile: "Main playthrough" },
    update: Object.assign({}, base, { state: "update", file: DL + "houseCARL 2.2.3-181738-2-2-3-1765200000.zip", fingerprint: { state: "match", nexus: "houseCARL 2.2.3, main file, uploaded 8 Dec 2026" }, old: { version: "2.2.2", kept_as: "tools\\houseCARL.old-20261220-094512" } }),
    rollback: { state: "rollback", tool: "houseCARL", version: "2.2.3", old: { version: "2.2.2" }, error: "housecarl-mcp.exe exit 2: You must install or update .NET to run this application. Framework: 'Microsoft.NETCore.App', version '10.0.2' (x64)" },
    busy: { state: "busy", tool: "houseCARL", by: "an AI app's session (housecarl-mcp.exe, started by Codex)" },
    remove: { state: "remove", tool: "houseCARL" },
    loose: { state: "loose", tool: "ReSaver++", exe: "resaverpp-cli.exe" }
  };
  S.installStates = Object.fromEntries(Object.entries(V).map(([k, v]) => [k, { v, internet: k === "nonet" ? "ask" : "allow" }]));
  // the gallery buttons: a file dropped on a row
  S.archives = {
    good: { on: "houseCARL", file: V.check.file },
    mod: { on: "houseCARL", file: V.wrong.file },
    other: { on: "houseCARL", file: V.other.file },
    slip: { on: "houseCARL", file: V.unsafe.file },
    upd: { on: "ffmpeg", file: DL + "ffmpeg-7.1-essentials_build.zip" }
  };
  // the CLI's own answers (concord-tools-install/1, lane C) for the dropped files: the page reads them through F.read.install
  const LABEL = { housecarl: "houseCARL", resaver: "ReSaver++", ffmpeg: "ffmpeg", pitfalls: "Papyrus Pitfalls" };
  const real = (state, name, file, more) => Object.assign({ format: "concord-tools-install/1", state, dry_run: true, message: "", name, label: LABEL[name],
    expected: name === "ffmpeg" ? "ffmpeg.exe" : "housecarl-mcp.exe", page: "https://www.nexusmods.com/skyrimspecialedition/mods/181738",
    archive: { path: file, bytes: 43200000, type: "zip", files: 212, unpacked_bytes: 123700000, md5: "0123456789abcdef0123456789abcdef", zone_mark: true },
    installed_exists: false, holds: { plugins: 0, skse_dlls: 0, meshes: 0, textures: 0, scripts: 0, programs: [] }, looks_like_mod: false, unsafe: [],
    fingerprint: { state: "skipped" }, notes: [], exit_code: 0 }, more || {});
  const verdict = (a, f) => {
    // without --name (a zip dropped anywhere) the answer names what it found
    const file = a[2], name = a.includes("--name") ? a[a.indexOf("--name") + 1] : "housecarl", fp = a.includes("--fingerprint");
    const match = { state: "matched", mod_name: "houseCARL", mod_id: 181738, file: "houseCARL 2.2.3", version: "2.2.3" };
    if (/ffmpeg/i.test(file)) return real(f._installed ? "needs-update" : "check", "ffmpeg", file, { program: "bin/ffmpeg.exe", destination: ROOT + "\\ffmpeg", archive: { path: file, bytes: 96500000, type: "zip", files: 9, unpacked_bytes: 215000000, zone_mark: true }, page: "https://ffmpeg.org/download.html", installed_exists: !!f._installed });
    if (file === V.wrong.file) return real("wrong", name, file, { message: "This is not houseCARL: housecarl-mcp.exe is not in it", looks_like_mod: true, holds: { plugins: 1, skse_dlls: 1, meshes: 40, textures: 61, scripts: 0, programs: [] }, exit_code: 10 });
    if (file === V.other.file) return real("other", name, file, { found_tool: "resaver", found_label: "ReSaver++", found_program: "resaverpp-cli.exe", exit_code: 11 });
    if (file === V.unsafe.file) return real("unsafe", name, file, { unsafe: [{ kind: "escape", entry: "..\\..\\concord.exe", why: "a name that leaves the tool's folder" }], exit_code: 12 });
    if (file === V.check.file) return real(f._installed ? "needs-update" : fp || f._internetAllow ? "check" : "nonet", name, file, { program: "server/housecarl-mcp.exe", destination: ROOT + "\\houseCARL",
      fingerprint: fp || f._internetAllow ? match : { state: "skipped" }, installed_exists: !!f._installed, exit_code: f._installed ? 14 : 0 });
    return real("wrong", name, file, { message: "Not the tool", holds: { plugins: 0, skse_dlls: 0, meshes: 0, textures: 0, scripts: 0, programs: [] }, exit_code: 10 });
  };
  S.calls.push({ match: (a) => a[0] === "tools" && a[1] === "install" && a.includes("--dry-run"), answer: (a, f) => ({ exit_code: verdict(a, f).exit_code, stderr: "", stdout: JSON.stringify(verdict(a, f), null, 2) }) });
  S.writes.push({ write: true, match: (a) => a[0] === "tools" && a[1] === "get",
    apply: (a, f) => { f._installed = true; return { exit_code: 0, stdout: [JSON.stringify(real("done", a[2], DL + "houseCARL-2.2.3.zip", { dry_run: false, installed: true, start: { ok: true, line: "houseCARL 2.2.3 answered" }, program_after: ROOT + "\\houseCARL\\server\\housecarl-mcp.exe" }))] }; } });
  S.calls.push({ match: (a) => a[0] === "tools" && a[1] === "open", answer: (a) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify({ name: a[2], label: LABEL[a[2]], path: ROOT + "\\" + LABEL[a[2]], made: true }) }) });
  S.writes.push({ write: true, match: (a) => a[0] === "tools" && a[1] === "install",
    apply: (a, f) => { f._installed = true; const name = a[a.indexOf("--name") + 1];
      return { exit_code: 0, stdout: [JSON.stringify(real("done", name, a[2], { dry_run: false, installed: true, start: { ok: true, line: "houseCARL 2.2.3 answered" }, program_after: ROOT + "\\houseCARL\\server\\housecarl-mcp.exe" }))] }; } });
  S.writes.push({ write: true, match: (a) => a[0] === "tools" && a[1] === "remove",
    apply: (a, f) => { f._installed = false; return { exit_code: 0, stdout: [JSON.stringify({ state: "removed", message: LABEL[a[2]] + " is in the Recycle Bin", recycled: ROOT + "\\" + LABEL[a[2]], forgot: true })] }; } });
})(window.Concord);
