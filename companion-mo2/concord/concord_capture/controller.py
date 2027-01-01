# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# mo2plugin/skysteward_capture/controller.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: renamed; no Nexus fetch setting; engine loaded from the plugin folder; an unset RIC "enabled" setting is not read as off; the on/off setting is capture_enabled.
"""The companion's state: settings, the capture store, the live session, the worker thread and the UI.

MO2 calls in on its UI thread. Each callback does a few stats, reads at most one small file and appends an fsynced
journal line; the folder snapshot, archive hashing and ledger publication run on worker threads. A failure is logged,
shown in MO2's status bar and the capture window, and never raised into MO2. Nothing here goes online: a Nexus page is
only read from Concord's catalogue folder.
"""
from __future__ import annotations

import threading
import traceback
from pathlib import Path

from PyQt6.QtCore import QCoreApplication, QObject, QSettings, QTimer, pyqtSignal, qCritical, qInfo, qWarning
from PyQt6.QtWidgets import QPushButton

from . import bridge
from .dialogwatch import DialogWatch, watch_status

RIC_PLUGIN = "Remember Installation Choices"
META_KEYS = ("gameName", "modID", "fileID", "version", "newestVersion", "repository")


class Controller(QObject):
    changed = pyqtSignal()

    def __init__(self, name: str, version: str):
        super().__init__()
        self.name, self.version = name, version
        self.organizer = None
        self.main_window = None
        self.capture = self.ric = None
        self.store = self.session = None
        self.error = None
        self.activity = None
        self.snapshot = None
        self.watch = None
        self.window = None
        self.status_button = None
        self.active = None
        self._wake = threading.Event()
        self._worker = None
        self._recover = False
        self.changed.connect(self._refresh_ui)

    # ------------------------------------------------------------ setup
    def log(self, level, text):
        {"info": qInfo, "warn": qWarning, "error": qCritical}[level](f"[{self.name}] {text}")

    def setting(self, key):
        return self.organizer.pluginSetting(self.name, key)

    def attach(self, organizer) -> bool:
        self.organizer = organizer
        organizer.onUserInterfaceInitialized(self.ui_ready)
        organizer.onPluginSettingChanged(self._setting_changed)
        organizer.modList().onModInstalled(self.mod_installed)
        return True

    def ui_ready(self, main_window):
        self.main_window = main_window
        try:
            self.status_button = QPushButton(main_window)
            self.status_button.setObjectName("ConcordCaptureStatus")
            self.status_button.setFlat(True)
            self.status_button.clicked.connect(lambda: self.show_window(main_window))
            main_window.statusBar().addPermanentWidget(self.status_button)
        except Exception as ex:
            self.log("warn", f"the status-bar indicator could not be added ({ex}); use Tools > Concord Capture")
        try:
            self.watch = DialogWatch(self, self._dialog, self._choice, self._watch_failed)
        except Exception as ex:
            self.watch = None
            self.log("error", f"installer dialogs cannot be observed ({ex})")
        self._worker = threading.Thread(target=self._work, name="Concord capture", daemon=True)
        self._worker.start()
        self.configure()
        self._timer = QTimer(self)
        self._timer.setInterval(60_000)  # automatic retries of failed publications, and pickup of answers given elsewhere
        self._timer.timeout.connect(self.wake)
        self._timer.start()

    def _setting_changed(self, plugin, key, old, new):
        if plugin == self.name:
            self.configure()

    def mo2_version(self) -> str:
        try:
            return str(self.organizer.appVersion().displayString(3))
        except Exception:
            return "unknown"

    def instance_dir(self) -> Path:
        configured = str(self.setting("instance_folder") or "").strip()
        for candidate in ([Path(configured)] if configured else []) + [Path(self.organizer.basePath()),
                                                                       Path(QCoreApplication.applicationDirPath())]:
            if (candidate / "ModOrganizer.ini").is_file():
                return candidate.resolve()
        raise LookupError("ModOrganizer.ini was not found in the instance's base folder; set the instance_folder setting")

    def ric_state(self):
        try:
            game = self.organizer.managedGame().gameName()
            ric_dir = self.ric.saves_directory(Path(self.organizer.pluginDataPath()), game, "v4")
        except Exception as ex:
            return None, {"available": False, "reason": f"RIC's save folder could not be worked out ({ex})"}
        if not self.organizer.isPluginEnabled(RIC_PLUGIN):
            return ric_dir, {"available": False, "reason": "the Remember Installation Choices plugin is not installed or not enabled"}
        try:
            # MO2 leaves an "enabled" setting that was never saved unset (PluginSettings::registerPlugin), so None is not "off".
            saved = self.organizer.pluginSetting(RIC_PLUGIN, "enabled")
            if saved is not None and not bool(saved):
                return ric_dir, {"available": False, "reason": "Remember Installation Choices is switched off in its settings"}
        except Exception:
            pass
        return ric_dir, {"available": True, "reason": None, "saves": str(ric_dir)}

    def configure(self):
        """(Re)build the store and session from the settings. A problem leaves capture off with a visible reason."""
        self.error = None
        enabled = bool(self.setting("capture_enabled"))
        try:
            if self.capture is None:
                self.capture, self.ric = bridge.load(bridge.locate(__file__))
            records = str(self.setting("records_folder") or "").strip()
            if not records:
                self.store = self.session = None
                if enabled:
                    self.error = "choose a capture folder before enabling capture"
                self.changed.emit()
                return
            store = self.capture.Store(Path(records))
            if enabled:
                store.bind(self.instance_dir(), Path(self.organizer.modsPath()))
            self.store = store
            if not enabled:
                if self.session is not None:
                    store.append("", "capture-disabled", {"by": "user"})
                self.session = None
                self.wake()
                return
            catalogue = str(self.setting("nexus_catalog_folder") or "").strip()
            if self.session is None:
                ric_dir, ric_status = self.ric_state()
                self.session = self.capture.Session(
                    store, instance=self.instance_dir(), mods_dir=Path(self.organizer.modsPath()), ric_dir=ric_dir,
                    ric_status=ric_status, mo2_version=self.mo2_version(), companion_version=self.version,
                    dialog_watch=self.watch_status(), catalogue_store=Path(catalogue) if catalogue else None)
                store.append("", "capture-enabled", {"mo2Version": self.mo2_version(), "companionVersion": self.version})
                self._recover = True  # on the worker: recovery hashes files
            else:
                self.session.catalogue.update(store=Path(catalogue) if catalogue else None)
            self.wake()
        except Exception as ex:
            self.session = None
            self.error = " ".join(str(ex).split())
            self.log("error", self.error)
            self.changed.emit()

    def watch_status(self) -> dict:
        if self.watch is None:
            return {"status": "unavailable", "reason": "the dialog watch could not start"}
        return watch_status(self.mo2_version())

    # ------------------------------------------------------------ MO2 callbacks
    def _guard(self, what, fn, *args):
        try:
            return fn(*args)
        except Exception as ex:
            self.error = f"{what} could not be recorded ({' '.join(str(ex).split())}); the installation itself was not affected"
            self.log("error", self.error + "\n" + traceback.format_exc())
            self._emit_changed()  # two threads of an installation end here too, and MO2 may be gone by then
            return None

    def installation_start(self, archive: str, reinstallation: bool, current_mod: str | None):
        self._guard("the installation start", self._start, archive, reinstallation, current_mod)

    def _start(self, archive, reinstallation, current_mod):
        session = self.session
        if session is None:
            return
        path = Path(archive)
        if not path.is_absolute():
            path = Path(self.organizer.downloadsPath()) / path
        meta_path = Path(str(path) + ".meta")
        values, game_nexus = None, None
        if meta_path.is_file():
            settings = QSettings(str(meta_path), QSettings.Format.IniFormat)  # MO2's own reader for its .meta files
            values = {k: str(settings.value(k, "") or "") for k in META_KEYS}
            try:
                game = self.organizer.getGame(values["gameName"]) if values["gameName"] else None
                game_nexus = game.gameNexusName() if game is not None else None
            except Exception:
                game_nexus = None
        oid = session.begin(str(path), reinstallation, current_mod, str(meta_path), values, game_nexus)
        self.active = oid
        threading.Thread(target=self._guard, args=("the folder snapshot", session.snapshot_folders, oid), daemon=True).start()
        if self.watch is not None:
            self.watch.start()
        self.changed.emit()

    def archive_tree(self, tree):
        if self.session is None or self.active is None:
            return
        self._guard("the archive's contents", self._tree, tree)

    def _tree(self, tree):
        configs = []
        if tree.find("fomod/ModuleConfig.xml") is not None:
            configs.append("fomod/ModuleConfig.xml")
        count = 0
        for entry in tree:
            count += 1
            if entry.isDir() and entry.find("fomod/ModuleConfig.xml") is not None:
                configs.append(f"{entry.name()}/fomod/ModuleConfig.xml")
        self.session.archive_tree(configs, count)

    def installation_end(self, result, new_mod):
        self._guard("the installation end", self._end, result, new_mod)

    def _end(self, result, new_mod):
        if self.watch is not None:
            self.watch.stop()
        session = self.session
        if session is None:
            return
        result_name = getattr(result, "name", str(result))
        mod = new_mod.name() if new_mod is not None else None
        path = new_mod.absolutePath() if new_mod is not None else None
        file = new_mod.installationFile() if new_mod is not None else None
        oid = session.end(str(result_name), mod, path, file)
        self.active = None
        if oid and result_name == "SUCCESS":
            threading.Thread(target=self._lookup, args=(session, oid), daemon=True).start()
            timeout = int(self.setting("mod_installed_timeout_seconds") or 120)
            QTimer.singleShot(max(timeout, 5) * 1000, lambda: self._guard("the RIC check", session.check_ric, oid, "timeout"))
        self.wake()

    def _lookup(self, session, oid):
        self._guard("the version lookup", session.lookup_version, oid)
        self.wake()

    def mod_installed(self, mod):
        self._guard("the installed mod", self._mod_installed, mod)

    def _mod_installed(self, mod):
        session = self.session
        if session is None:
            return
        oid = session.mod_installed(mod.name())
        if oid:
            # RIC writes its save in its own handler for this same notification; check once every handler has run.
            QTimer.singleShot(0, lambda: self._after_mod_installed(session, oid))

    def _after_mod_installed(self, session, oid):
        self._guard("the RIC check", session.check_ric, oid, "mod-installed")
        self.wake()

    def _dialog(self, object_name, class_name):
        if self.session is not None:
            self._guard("an installer dialog", self.session.dialog, object_name, class_name)

    def _choice(self, action, backup):
        if self.session is not None:
            self._guard("the overwrite choice", self.session.overwrite_choice, action, backup)

    def _watch_failed(self, reason):
        self.log("warn", reason)
        if self.session is not None:
            self._guard("a dialog-watch failure", self.session.watch_failed, reason)

    # ------------------------------------------------------------ worker
    def wake(self):
        self._wake.set()

    def _emit_changed(self) -> bool:
        try:
            self.changed.emit()
            return True
        except RuntimeError:  # MO2 shut down or restarted: the C++ QObject has been deleted
            return False

    def _work(self):
        while True:
            self._wake.wait(timeout=60)
            self._wake.clear()
            store = self.store
            if store is None:
                self.snapshot = None
                if not self._emit_changed():
                    return
                continue
            try:
                session = self.session
                if session is not None and self._recover:
                    self._recover = False
                    self.activity = "finishing captures interrupted by a restart"
                    if not self._emit_changed():
                        return
                    recovered = session.recover()
                    if recovered:
                        self.log("info", f"recovered {len(recovered)} capture(s) after a restart")
                if self.session is not None:
                    self.activity = "recording (hashing archives and publishing the ledger)"
                    if not self._emit_changed():
                        return
                    summary = store.process(lock_timeout=5.0)
                    if summary.get("conflict"):
                        self.error = summary["conflict"]
                    elif summary.get("failed"):
                        self.log("warn", f"{summary['failed']['observation']}: {summary['failed']['error']}")
                self.snapshot = store.status()
            except Exception as ex:
                if type(ex).__name__ != "Busy":
                    self.error = f"recording failed ({' '.join(str(ex).split())}); open the capture window to retry"
                    self.log("error", self.error + "\n" + traceback.format_exc())
            finally:
                self.activity = None
                if not self._emit_changed():
                    return

    # ------------------------------------------------------------ user actions (UI thread)
    def act(self, fn, *args):
        """Run a store action for the window; returns an error sentence or None."""
        try:
            fn(*args)
            self.wake()
            return None
        except Exception as ex:
            return " ".join(str(ex).split())

    def set_enabled(self, on: bool):
        # Not "enabled": MO2 keeps that name for its own per-plugin switch and removes it from the settings at each start.
        self.organizer.setPluginSetting(self.name, "capture_enabled", bool(on))
        self.configure()

    def set_records_folder(self, folder: str):
        self.organizer.setPluginSetting(self.name, "records_folder", folder)
        self.session = None
        self.configure()

    def headline(self) -> str:
        if self.error:
            return "Concord Capture: problem"
        if not bool(self.setting("capture_enabled")):
            return "Concord Capture: off"
        counts = (self.snapshot or {}).get("counts", {})
        if counts.get("failed"):
            return f"Concord Capture: {counts['failed']} failed"
        if counts.get("needs-details") or counts.get("interrupted"):
            return f"Concord Capture: {counts.get('needs-details', 0) + counts.get('interrupted', 0)} need details"
        if self.activity:
            return "Concord Capture: recording…"
        return "Concord Capture: capturing"

    def _refresh_ui(self):
        try:
            if self.status_button is not None:
                self.status_button.setText(self.headline())
                self.status_button.setToolTip(self.error or "Open Concord Capture (installation history)")
            if self.window is not None and self.window.isVisible():
                self.window.refresh()
        except RuntimeError:  # MO2 restarted itself: its window is gone, and the new one has a controller of its own
            self.status_button = self.window = None
            self._timer.stop()

    def show_window(self, parent):
        from .window import CaptureWindow
        if self.window is None:
            self.window = CaptureWindow(self, parent or self.main_window)
        self.window.refresh()
        self.window.show()
        self.window.raise_()
        self.window.activateWindow()
        self.wake()
