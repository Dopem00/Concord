# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# mo2plugin/skysteward_capture/dialogwatch.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: own-window prefix renamed ConcordCapture.
"""Observe MO2's installer dialogs while an installation runs. This is the only UI observation the companion does.

MO2's plugin API does not say whether the user chose Merge, Replace or Rename, nor which installer dialog was shown.
While an installation is active this watches top-level dialogs, by the object names MO2 2.5.2 gives them, and
connects to the overwrite dialog's buttons. It never changes a widget or clicks anything.

Verified against MO2 2.5.2 (installationmanager.cpp, queryoverwritedialog.ui; installer DLL dialog names). On another
MO2 version the watch reports itself unverified and the capture engine treats its observations as unavailable.
Every failure is reported to the engine for the installation it affects, never swallowed.
"""
from __future__ import annotations

from PyQt6 import sip
from PyQt6.QtCore import QObject, QTimer
from PyQt6.QtWidgets import QApplication, QCheckBox, QDialog, QPushButton

VERIFIED_MO2 = ("2.5",)  # major.minor series whose dialog names and overwrite flow were read in source
OVERWRITE_DIALOG = "QueryOverwriteDialog"
OVERWRITE_BUTTONS = {"mergeBtn": "merge", "replaceBtn": "replace", "renameBtn": "rename", "cancelBtn": "cancel"}
OWN_PREFIX = "ConcordCapture"


def watch_status(mo2_version: str) -> dict:
    series = ".".join(mo2_version.split(".")[:2])
    if series in VERIFIED_MO2:
        return {"status": "active", "verifiedFor": "MO2 2.5.x (read against 2.5.2)", "mo2Version": mo2_version}
    return {"status": "unverified", "verifiedFor": "MO2 2.5.x (read against 2.5.2)", "mo2Version": mo2_version,
            "reason": f"MO2 {mo2_version} is not a version whose installer dialogs were checked"}


class DialogWatch(QObject):
    def __init__(self, parent, on_dialog, on_choice, on_failure):
        super().__init__(parent)
        self.on_dialog, self.on_choice, self.on_failure = on_dialog, on_choice, on_failure
        self.active = False
        self.failed = False
        self._seen = set()
        self._timer = QTimer(self)
        self._timer.setInterval(250)  # focus changes are the main signal; the poll catches a dialog that never took focus
        self._timer.timeout.connect(self.scan)
        app = QApplication.instance()
        if app is None:
            raise RuntimeError("no Qt application is running")
        app.focusWindowChanged.connect(lambda _window: self.scan())

    def start(self):
        self.active, self.failed = True, False
        self._seen.clear()
        self._timer.start()
        self.scan()

    def stop(self):
        if self.active:
            self.scan()
        self.active = False
        self._timer.stop()

    def scan(self):
        if not self.active or self.failed:
            return
        try:
            for widget in QApplication.topLevelWidgets():
                if not isinstance(widget, QDialog) or not widget.isVisible():
                    continue
                key = sip.unwrapinstance(widget)
                if key in self._seen or widget.objectName().startswith(OWN_PREFIX):
                    continue
                self._seen.add(key)
                self.on_dialog(widget.objectName(), widget.metaObject().className())
                if widget.objectName() == OVERWRITE_DIALOG:
                    self._hook_overwrite(widget)
        except Exception as ex:  # a broken watch must be visible, and must not break MO2's installation
            self.failed = True
            self.on_failure(f"the dialog watch stopped: {ex}")

    def _hook_overwrite(self, dialog):
        backup = dialog.findChild(QCheckBox, "backupBox")
        buttons = {name: dialog.findChild(QPushButton, name) for name in OVERWRITE_BUTTONS}
        missing = [name for name, button in buttons.items() if button is None]
        if missing:
            self.on_failure("MO2's overwrite dialog lacks " + ", ".join(missing) + "; the Merge/Replace choice was not observed")
            return
        for name, button in buttons.items():
            action = OVERWRITE_BUTTONS[name]
            button.clicked.connect(lambda _checked=False, a=action: self.on_choice(a, bool(backup is not None and backup.isChecked())))
