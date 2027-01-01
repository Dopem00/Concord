#!/usr/bin/env python
# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# scripts/check_mo2_plugin.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: loads concord_capture and its vendored engine; checks the renamed labels and that no fetch setting exists.
"""Load the MO2 companion against an MO2 installation's own mobase and PyQt6, and drive it through synthetic installations.

    py -3.12 companion-mo2/scripts/check_mo2_plugin.py --mo2 <MO2 folder>

Run it with the Python version MO2 embeds (3.12 for MO2 2.5.x). It reads mobase and PyQt6 from the MO2 folder and writes
only to a new temporary folder. It checks what a unit test cannot: that the plugin classes satisfy the real mobase
interfaces, that the real InstallResult enum reads as SUCCESS/CANCELED, that the Qt dialog watch sees a dialog and the
overwrite buttons, that the worker thread publishes, and that the capture window renders.

It does not start MO2. The organizer, mod objects and archive trees are stand-ins; the dialogs are the check's own
widgets, shown off screen, with MO2 2.5.2's object names. A live MO2 installation remains a manual procedure
(docs/MO2-CAPTURE.md, "Live validation").
"""
from __future__ import annotations

import argparse
import atexit
import json
import os
import ctypes  # noqa: F401  before MO2's own libffi is on the DLL path (Python 3.12.10 against its 3.12.3 crashes otherwise)
from pathlib import Path
import shutil
import sys
import tempfile
import time

ROOT = Path(__file__).resolve().parent.parent   # Concord: companion-mo2


def prepare(mo2: Path):
    libs = mo2 / "plugins" / "plugin_python" / "libs"
    if not (libs / "PyQt6").is_dir():
        raise SystemExit(f"FAIL  {libs} has no PyQt6; name the folder that holds ModOrganizer.exe")
    sys.path.insert(0, str(libs))
    sys.path.insert(0, str(ROOT))                                             # concord (with concord_capture inside)
    sys.path.insert(0, str(ROOT / "concord" / "concord_capture" / "engine"))  # its vendored skysteward engine
    for d in (mo2, mo2 / "dlls", mo2 / "plugins" / "plugin_python" / "dlls"):
        if d.is_dir():
            os.add_dll_directory(str(d))
    os.environ.setdefault("QT_PLUGIN_PATH", str(mo2))


def check_button(tool, mobase, work, instance, pump, check):
    """The Concord button and the crash line, with a stand-in MO2; Concord's window is never started."""
    from PyQt6.QtCore import QDir, Qt
    from PyQt6.QtWidgets import QApplication, QMainWindow, QToolButton
    from concord import button as module

    docs, app = work / "docs", work / "Concord"
    for d in (docs / "SKSE", app):
        d.mkdir(parents=True)
    for exe in ("ConcordDesktop.exe", "concord.exe"):
        (app / exe).write_bytes(b"MZ")

    class Game:
        def documentsDirectory(self):
            return QDir(str(docs))

    class Organizer:
        def __init__(self):
            self.values, self.ui, self.about, self.finished = {}, [], [], []

        def pluginSetting(self, plugin, key):
            return self.values.get(key, {s.key: s.default_value for s in tool.settings()}[key])

        def setPluginSetting(self, plugin, key, value):
            self.values[key] = value

        def onUserInterfaceInitialized(self, cb):
            self.ui.append(cb)

        def onAboutToRun(self, cb):
            self.about.append(cb)

        def onFinishedRun(self, cb):
            self.finished.append(cb)

        def basePath(self):
            return str(instance)

        def profileName(self):
            return "Default"

        def managedGame(self):
            return Game()

    o, started, asked, playing = Organizer(), [], [], [False]
    module.launch.start = lambda exe, inst, profile, page=None, mo2_dir=None: started.append((exe, inst, profile, page))
    pick = lambda *a: (asked.append(a) or str(app / "ConcordDesktop.exe"), "")
    module.QFileDialog = type("Dialog", (), {"getOpenFileName": staticmethod(pick)})
    tool.desk.watch.running = lambda: playing[0]
    check(isinstance(tool, mobase.IPluginTool) and tool.displayName() == "Concord" and not tool.icon().isNull(),
          "the button is an MO2 tool with an icon")
    check(all(isinstance(s, mobase.PluginSetting) for s in tool.settings()) and o.pluginSetting("Concord", "crash_line") is True,
          "its settings are mobase settings and the crash line is on by default")
    check(tool.init(o) is True and len(o.about) == len(o.finished) == 1, "init registers the start and the end of a program")
    main_window = QMainWindow()
    for cb in o.ui:
        cb(main_window)

    tool.display()
    tool.display()
    exe = str(app / "ConcordDesktop.exe")
    check(started == [(exe, str(instance), "Default", None)] * 2, f"the button opens the window for this instance and profile (got {started})")
    check(len(asked) == 1 and o.values["window_path"] == exe, "it asks for ConcordDesktop.exe once and remembers it")

    def run(log=None):
        go = [cb("skse64_loader.exe") for cb in o.about]
        if log:
            (docs / "SKSE" / log).write_text("x", encoding="utf-8")
        for cb in o.finished:
            cb("skse64_loader.exe", 0)
        pump(0.1)
        return all(x is True for x in go)

    def buttons():
        return {b.toolTip(): b for b in tool.desk.line.findChildren(QToolButton)}

    check(run() and tool.desk.line is None, "a run without a crash shows nothing")
    playing[0] = True
    run("crash-2026-01-01-10-00-00.log")
    check(tool.desk.line is None and tool.desk.timer.isActive(), "nothing is shown while the game runs")
    playing[0] = False
    focus = QApplication.focusWidget()
    tool.desk.look()
    line = tool.desk.line
    check(line is not None and line.window() is main_window and not line.isWindow() and not tool.desk.timer.isActive(),
          "after the game closed one line is in MO2's status bar, not a window")
    check(QApplication.focusWidget() is focus and all(b.focusPolicy() == Qt.FocusPolicy.NoFocus for b in buttons().values()),
          "the line takes no focus")
    buttons()["Close this line"].click()
    check(tool.desk.line is None, "the line can be closed")
    run("crash-2026-01-01-11-00-00.log")
    buttons()["Open Concord's crash page"].click()
    check(started[-1] == (exe, str(instance), "Default", "crashes") and tool.desk.line is None, "Open goes to Concord's crash page")
    o.values["crash_line"] = False
    run("crash-2026-01-01-12-00-00.log")
    check(tool.desk.line is None, "with the setting off there is no line")


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description="Check the MO2 companion against an MO2 installation's mobase and PyQt6.")
    ap.add_argument("--mo2", type=Path, required=True, help="the folder holding ModOrganizer.exe")
    args = ap.parse_args(argv)
    prepare(args.mo2.resolve())

    import mobase
    from PyQt6.QtCore import QCoreApplication, Qt
    from PyQt6.QtWidgets import QApplication, QCheckBox, QDialog, QMainWindow, QPushButton
    import concord
    from skysteward import records

    failures = []

    def check(ok, label):
        print(("  PASS  " if ok else "  FAIL  ") + label, flush=True)
        if not ok:
            failures.append(label)

    work = Path(tempfile.mkdtemp(prefix="concord-capture-mo2check-"))
    atexit.register(shutil.rmtree, work, ignore_errors=True)
    instance, downloads, plugin_data = work / "instance", work / "downloads", work / "plugins-data"
    mods = instance / "mods"
    for d in (mods, downloads, plugin_data):
        d.mkdir(parents=True)
    (instance / "ModOrganizer.ini").write_text("[General]\n", encoding="utf-8")
    records_dir = work / "capture"

    class Game:
        def gameName(self):
            return "Skyrim Special Edition"

        def gameNexusName(self):
            return "skyrimspecialedition"

    class ModList:
        def __init__(self):
            self.installed = []

        def onModInstalled(self, cb):
            self.installed.append(cb)
            return True

    class Organizer:
        def __init__(self):
            self.values = {}
            self.ric_enabled = None  # MO2 2.5.2 leaves a never-saved "enabled" unset, whatever its default
            self.ui, self.changed = [], []
            self.mods = ModList()

        def pluginSetting(self, plugin, key):
            if plugin == "Remember Installation Choices":
                return self.ric_enabled
            defaults = {s.key: s.default_value for s in observer.settings()}
            return self.values.get(key, defaults.get(key))

        def setPluginSetting(self, plugin, key, value):
            old = self.values.get(key)
            self.values[key] = value
            for cb in self.changed:
                cb(plugin, key, old, value)

        def onUserInterfaceInitialized(self, cb):
            self.ui.append(cb)
            return True

        def onPluginSettingChanged(self, cb):
            self.changed.append(cb)
            return True

        def modList(self):
            return self.mods

        def appVersion(self):
            return mobase.VersionInfo(2, 5, 2)

        def basePath(self):
            return str(instance)

        def modsPath(self):
            return str(mods)

        def downloadsPath(self):
            return str(downloads)

        def pluginDataPath(self):
            return str(plugin_data)

        def managedGame(self):
            return Game()

        def getGame(self, name):
            return Game()

        def isPluginEnabled(self, name):
            return True

    class Mod:
        def __init__(self, name):
            self._name = name

        def name(self):
            return self._name

        def absolutePath(self):
            return str(mods / self._name)

        def installationFile(self):
            return "x"

    class Tree:
        """Stands in for mobase.IFileTree: find() and iteration, as the companion uses them."""
        def __init__(self, fomod):
            self.fomod = fomod

        def find(self, path):
            return object() if self.fomod and path == "fomod/ModuleConfig.xml" else None

        def __iter__(self):
            return iter(())

    app = QApplication.instance() or QApplication(["check"])
    plugins = concord.createPlugins()
    names = [p.name() for p in plugins]
    check(names[0] == "Concord" and "Concord Capture" in names and "Concord Install" in names,
          f"the one folder gives MO2 the button, Concord Capture and Concord Install (got {names})")
    button, observer, tool = plugins[:3]
    check(isinstance(observer, mobase.IPluginInstallerSimple) and isinstance(tool, mobase.IPluginTool),
          "the plugins are a mobase IPluginInstallerSimple and IPluginTool")
    check(all(isinstance(s, mobase.PluginSetting) for s in observer.settings()) and isinstance(observer.version(), mobase.VersionInfo),
          "settings and version are mobase types")
    check(not {"nexus_fetch", "skysteward_folder"} & {s.key for s in observer.settings()},
          "Concord Capture has no Nexus fetch setting and needs no SkySteward checkout")
    check(observer.priority() < 2**31 and observer.isArchiveSupported(Tree(True)) is False,
          "the observer's priority fits MO2's int and it declines every archive")
    check(tool.master() == observer.name(), "the window plugin names the observer as its master")
    check(observer.install(None, None, "", 0) == mobase.InstallResult.NOT_ATTEMPTED, "install() never installs")
    check(mobase.InstallResult.SUCCESS.name == "SUCCESS" and mobase.InstallResult.CANCELED.name == "CANCELED",
          "the real InstallResult names match the engine's vocabulary")

    organizer = Organizer()
    check(observer.init(organizer) is True and len(organizer.mods.installed) == 1, "init registers mod-installed")
    main_window = QMainWindow()
    for cb in organizer.ui:
        cb(main_window)
    organizer.setPluginSetting(observer.name(), "records_folder", str(records_dir))
    ctl = organizer.mods.installed[0].__self__  # the controller behind the registered mod-installed callback
    ctl.set_enabled(True)
    check(ctl.session is not None and ctl.error is None, "capture starts from the settings" + (f" ({ctl.error})" if ctl.error else ""))
    check(ctl.session.dialog_watch.get("status") == "active", "the dialog watch is active for MO2 2.5.2")
    states = {}
    for value in (None, True, False):
        organizer.ric_enabled = value
        states[value] = ctl.ric_state()[1]["available"]
    organizer.ric_enabled = None
    check(states == {None: True, True: True, False: False}, f"RIC counts as off only when its setting was saved as off (got {states})")

    def pump(seconds):
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            app.processEvents()
            time.sleep(0.02)

    def dialog(name, buttons=False):
        d = QDialog()
        d.setObjectName(name)
        d.setAttribute(Qt.WidgetAttribute.WA_DontShowOnScreen)
        if buttons:
            for b in ("mergeBtn", "replaceBtn", "renameBtn", "cancelBtn"):
                button = QPushButton(b, d)
                button.setObjectName(b)
            QCheckBox("backup", d).setObjectName("backupBox")
        d.show()
        pump(0.4)
        return d

    ric_dir = ctl.ric.saves_directory(plugin_data, "Skyrim Special Edition", "v4")
    ric_dir.mkdir(parents=True)

    def install(archive, mod, *, fomod=False, overwrite=None, recreate=False, result=mobase.InstallResult.SUCCESS, ric=None):
        path = downloads / archive
        path.write_bytes(archive.encode() * 100)
        Path(str(path) + ".meta").write_text(f"[General]\ngameName=SkyrimSE\nmodID=9001\nfileID={len(archive)}\nversion=1.{len(archive)}.0.0\nnewestVersion=\nrepository=Nexus\n", encoding="utf-8")
        observer.onInstallationStart(archive, False, None)  # a bare name: MO2 passes downloads-relative names on reinstall
        pump(0.3)
        observer.isArchiveSupported(Tree(fomod))
        shown = []
        if fomod:
            shown.append(dialog("FomodInstallerDialog"))
        if overwrite:
            d = dialog("QueryOverwriteDialog", buttons=True)
            d.findChild(QPushButton, overwrite + "Btn").click()
            shown.append(d)
        for d in shown:
            d.close()
        folder = mods / mod
        if recreate:
            shutil.rmtree(folder)
        folder.mkdir(exist_ok=True)
        (folder / f"{archive}.txt").write_text(archive, encoding="utf-8")
        observer.onInstallationEnd(result, Mod(mod) if result == mobase.InstallResult.SUCCESS else None)
        if result == mobase.InstallResult.SUCCESS:
            if ric is not None:
                time.sleep(0.03)
                (ric_dir / f"{mod}.json").write_text(json.dumps(ric), encoding="utf-8")
            for cb in organizer.mods.installed:
                cb(Mod(mod))
        pump(0.3)

    choices = {"steps": [{"title": "Main", "widgetIndex": 0, "groups": [{"title": "Pick", "widgetIndex": 0,
               "choices": [{"text": "A", "widgetIndex": 0, "isChecked": True}]}]}]}
    install("main.7z", "Example", fomod=True, ric=choices)
    install("hotfix.7z", "Example", overwrite="merge")
    install("cancelled.7z", "Other", result=mobase.InstallResult.CANCELED)
    install("rewrite.7z", "Example", overwrite="replace", recreate=True)

    deadline = time.monotonic() + 60
    while time.monotonic() < deadline and (ctl.snapshot or {}).get("counts", {}).get("recorded", 0) < 3:
        ctl.wake()
        pump(0.5)
    state = ctl.store.ledger_state()
    events = (state["doc"] or {}).get("installations", [])
    check([e["operation"] for e in events] == ["install", "merge", "replace"], "the worker thread published install, merge, replace in order"
          + f" (got {[e['operation'] for e in events]}; {ctl.error})")
    check(bool(events) and not records.check(state["doc"]), "the published ledger passes records.check")
    check(bool(events) and events[0]["choices"].get("association", {}).get("status") == "ric-save-written-during-installation",
          "the FOMOD installation's RIC save was attached as observed")
    check(bool(events) and all(e["capture"]["facts"]["operation"]["basis"] == "observed" for e in events),
          "Merge and Replace were observed through the dialog watch and the folder identity")
    check((ctl.snapshot or {}).get("counts", {}).get("not-applied") == 1, "the cancelled installation is kept out of the ledger")

    from concord import concord_capture
    from concord.concord_capture.window import CaptureWindow
    window = CaptureWindow(ctl, main_window)
    window.setAttribute(Qt.WidgetAttribute.WA_DontShowOnScreen)
    ctl.window = window
    tool.display()
    pump(0.3)
    window.table.selectRow(0)
    pump(0.2)
    check(window.table.rowCount() == 3 and all(window.table.item(i, 3).text() == "recorded" for i in range(3)),
          f"the capture window lists the installations and leaves out the cancelled one (got {window.table.rowCount()} rows)")
    check(ctl.status_button is not None and ctl.status_button.text().startswith("Concord Capture"), "the status-bar indicator shows capture state")
    # MO2 2.5.2 keeps "enabled" for its own per-plugin switch: at the next start it moves a saved one out of the plugin's
    # settings (PluginSettings::registerPlugin), so a plugin that stores its own state there loses it.
    restarted = Organizer()
    restarted.values = {k: v for k, v in organizer.values.items() if k != "enabled"}
    ctl.set_enabled(False)
    check(ctl.session is None and ctl.headline() == "Concord Capture: off", "disabling stops capture")
    check("enabled" not in {s.key for s in observer.settings()} | set(organizer.values), "no setting uses MO2's reserved name \"enabled\"")
    second = concord_capture.createPlugins()[0]
    second.init(restarted)
    for cb in restarted.ui:
        cb(main_window)
    again = restarted.mods.installed[0].__self__
    check(again.session is not None and again.error is None, "capture is still on after an MO2 restart")
    again.set_enabled(False)

    check_button(button, mobase, work, instance, pump, check)

    print("\n" + (f"{len(failures)} FAILED" if failures else "MO2 binding check passed"))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
