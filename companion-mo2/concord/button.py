# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""The button in MO2's Tools menu and the crash line in its status bar. MO2 calls in on its UI thread; a failure is logged
and never raised into MO2. Nothing here writes to the instance or goes online."""
from __future__ import annotations

from pathlib import Path

import mobase
from PyQt6.QtCore import QCoreApplication, QObject, Qt, QTimer, qWarning
from PyQt6.QtGui import QIcon
from PyQt6.QtWidgets import QFileDialog, QFrame, QHBoxLayout, QLabel, QMessageBox, QToolButton

from . import launch
from .crashwatch import CrashWatch, game_running

HERE = Path(__file__).resolve().parent
LINE = "New crash log. Open it in Concord?"


class Desk(QObject):
    """What the button and the crash line do, apart from mobase's plugin class."""

    def __init__(self, name):
        super().__init__()
        self.name = name
        self.organizer = self.main_window = self.line = None
        self.watch = CrashWatch(self.skse_dir, game_running)
        self.timer = QTimer(self)
        self.timer.setInterval(5000)
        self.timer.timeout.connect(self.look)

    def attach(self, organizer) -> bool:
        self.organizer = organizer
        organizer.onUserInterfaceInitialized(self._ui)
        organizer.onAboutToRun(self.about_to_run)
        organizer.onFinishedRun(self.finished_run)
        return True

    def _ui(self, main_window):
        self.main_window = main_window

    def warn(self, text):
        qWarning(f"[{self.name}] {text}")

    # ---- the window ----

    def instance(self):
        return launch.instance_dir([self.organizer.basePath(), QCoreApplication.instance().property("dataPath"),
                                    QCoreApplication.applicationDirPath()])

    def open(self, parent=None, page=None):
        parent = parent or self.main_window
        exe = launch.find(self.organizer.pluginSetting(self.name, "window_path"), HERE)
        if exe is None:
            exe = self.ask(parent)
            if exe is None:
                return
            self.organizer.setPluginSetting(self.name, "window_path", exe)
        try:
            launch.start(exe, self.instance(), self.organizer.profileName(), page, QCoreApplication.applicationDirPath())
        except OSError as ex:
            self.warn(f"{exe} did not start: {ex}")
            QMessageBox.warning(parent, "Concord", f"Concord's window did not start:\n{ex}")

    def ask(self, parent):
        """The one question: where Concord is. None: cancelled, or not Concord's window."""
        picked, _ = QFileDialog.getOpenFileName(parent, "Where is Concord? Pick ConcordDesktop.exe in Concord's folder", "",
                                                f"Concord's window ({launch.EXE})")
        if not picked:
            return None
        exe = launch.usable(picked)
        if exe is None:
            QMessageBox.information(parent, "Concord", "That is not Concord's window. Pick ConcordDesktop.exe in the folder "
                                    "you unzipped Concord into; concord.exe is in the same folder.")
        return exe

    # ---- the crash line ----

    def skse_dir(self):
        return Path(self.organizer.managedGame().documentsDirectory().absolutePath()) / "SKSE"

    def about_to_run(self, *_):
        try:
            if self.organizer.pluginSetting(self.name, "crash_line"):
                self.hide_line()
                self.watch.before()
        except Exception as ex:
            self.warn(f"the crash logs could not be listed ({ex})")
        return True   # never stops a program from starting

    def finished_run(self, *_):
        self.look()

    def look(self):
        """After a program ended: nothing while the game still runs (looked at again every 5 s), then one line at most."""
        try:
            new = self.watch.after()
            if new == "wait":
                self.timer.start()
                return
            self.timer.stop()
            if new and self.organizer.pluginSetting(self.name, "crash_line"):
                self.show_line()
        except Exception as ex:
            self.timer.stop()
            self.warn(f"the crash logs could not be listed ({ex})")

    def show_line(self):
        """A strip in MO2's status bar: it takes no focus, opens no window and stays until it is closed or used."""
        self.hide_line()
        if self.main_window is None:
            return
        self.line = QFrame()
        self.line.setObjectName("ConcordCrashLine")
        row = QHBoxLayout(self.line)
        row.setContentsMargins(6, 0, 2, 0)
        row.addWidget(QLabel(LINE))
        for text, tip, do in (("Open", "Open Concord's crash page", self.open_crash), ("×", "Close this line", self.hide_line)):
            b = QToolButton()
            b.setText(text)
            b.setToolTip(tip)
            b.setAutoRaise(True)
            b.setFocusPolicy(Qt.FocusPolicy.NoFocus)
            b.clicked.connect(lambda _=False, do=do: do())
            row.addWidget(b)
        self.main_window.statusBar().addPermanentWidget(self.line)
        self.line.show()

    def hide_line(self):
        if self.line is not None:
            self.line.hide()
            self.line.deleteLater()
            self.line = None

    def open_crash(self):
        self.hide_line()
        self.open(page="crashes")


def make_tool(name, version):
    desk = Desk(name)

    class ConcordTool(mobase.IPluginTool):
        def __init__(self):
            super().__init__()
            self.desk = desk

        def init(self, organizer):
            return desk.attach(organizer)

        def name(self):
            return name

        def author(self):
            return "Dopem"

        def description(self):
            return ("Opens Concord's window for the instance and profile you have open. After the game closes with a new crash "
                    "log it can show one line in the status bar. Changes nothing in your setup and never goes online.")

        def version(self):
            return mobase.VersionInfo(*version, mobase.ReleaseType.BETA)

        def enabledByDefault(self):
            return True

        def settings(self):
            return [
                mobase.PluginSetting("window_path", "where ConcordDesktop.exe is (empty: Concord asks once)", ""),
                mobase.PluginSetting("crash_line", "after the game closes with a new crash log, show one line in the status bar", True),
            ]

        def displayName(self):
            return "Concord"

        def tooltip(self):
            return "Open Concord for this instance and profile"

        def icon(self):
            return QIcon(str(HERE / "concord.png"))

        def display(self):
            desk.open(self._parentWidget())

    return ConcordTool()
