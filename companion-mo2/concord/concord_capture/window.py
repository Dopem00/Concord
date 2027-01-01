# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# mo2plugin/skysteward_capture/window.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: renamed; the suggested capture folder is <instance>/Concord/<profile>/installs.
"""The capture window: whether capture is on, what was recorded, what needs the user's answer, and what failed.

It reads the status the worker last computed and writes only through the store's answer, retry and dismiss actions,
which append to the journal; the original observations are never edited.
"""
from __future__ import annotations

import html
import os
from pathlib import Path

from PyQt6.QtCore import Qt, QUrl
from PyQt6.QtGui import QDesktopServices
from PyQt6.QtWidgets import (QAbstractItemView, QDialog, QFileDialog, QGroupBox, QHBoxLayout, QHeaderView, QInputDialog,
                             QLabel, QLineEdit, QMessageBox, QPushButton, QSplitter, QTableWidget, QTableWidgetItem,
                             QTextBrowser, QVBoxLayout, QWidget)

COLUMNS = ("Started", "Archive", "Mod folder", "Status", "Needs")
STATUS_TEXT = {"installing": "installing", "capturing": "waiting for MO2's notification", "needs-details": "needs details",
               "ready": "ready to record", "failed": "failed", "recorded": "recorded", "not-applied": "not applied",
               "dismissed": "dismissed", "interrupted": "interrupted"}
OPERATION_LABELS = {"install": "New folder (install)", "merge": "Merge", "replace": "Replace"}


class CaptureWindow(QDialog):
    def __init__(self, controller, parent):
        super().__init__(parent)
        self.c = controller
        self.setObjectName("ConcordCaptureWindow")
        self.setWindowTitle("Concord Capture: installation history")
        self.resize(1000, 640)
        self.selected = None

        self.header = QLabel()
        self.header.setWordWrap(True)
        self.header.setTextFormat(Qt.TextFormat.RichText)
        self.toggle = QPushButton()
        self.toggle.clicked.connect(self._toggle)
        folder = QPushButton("Capture folder…")
        folder.clicked.connect(self._choose_folder)
        opener = QPushButton("Open capture folder")
        opener.clicked.connect(self._open_folder)
        process = QPushButton("Record now")
        process.clicked.connect(self.c.wake)
        clear = QPushButton("Clear message")
        clear.clicked.connect(self._clear_error)
        buttons = QHBoxLayout()
        for b in (self.toggle, folder, opener, process, clear):
            buttons.addWidget(b)
        buttons.addStretch(1)

        self.table = QTableWidget(0, len(COLUMNS))
        self.table.setHorizontalHeaderLabels(COLUMNS)
        self.table.setSelectionBehavior(QAbstractItemView.SelectionBehavior.SelectRows)
        self.table.setSelectionMode(QAbstractItemView.SelectionMode.SingleSelection)
        self.table.setEditTriggers(QAbstractItemView.EditTrigger.NoEditTriggers)
        self.table.horizontalHeader().setSectionResizeMode(QHeaderView.ResizeMode.ResizeToContents)
        self.table.horizontalHeader().setStretchLastSection(True)
        self.table.itemSelectionChanged.connect(self._selection)

        self.details = QTextBrowser()
        self.actions = QGroupBox("What is needed")
        self.actions_layout = QVBoxLayout(self.actions)
        right = QWidget()
        right_layout = QVBoxLayout(right)
        right_layout.setContentsMargins(0, 0, 0, 0)
        right_layout.addWidget(self.details, 3)
        right_layout.addWidget(self.actions, 2)
        split = QSplitter()
        split.addWidget(self.table)
        split.addWidget(right)
        split.setSizes([560, 440])

        layout = QVBoxLayout(self)
        layout.addWidget(self.header)
        layout.addLayout(buttons)
        layout.addWidget(split, 1)

    # ------------------------------------------------------------ rendering
    def refresh(self):
        c = self.c
        enabled = bool(c.setting("capture_enabled"))
        snapshot = c.snapshot or {}
        lines = [f"<b>{html.escape(c.headline())}</b>"]
        records = str(c.setting("records_folder") or "")
        lines.append("Capture folder: " + (html.escape(records) if records else "<i>not chosen</i>"))
        if c.session is not None:
            ric = c.session.ric_status
            lines.append("Remember Installation Choices: " + ("available" if ric.get("available") else html.escape(ric.get("reason") or "unavailable")))
            watch = c.session.dialog_watch
            lines.append("Installer dialogs: " + ("observed" if watch.get("status") == "active" else html.escape(watch.get("reason") or watch.get("status"))))
        latest = snapshot.get("latestLedger")
        lines.append("Latest ledger: " + (html.escape(latest["path"]) + f" ({latest['eventCount']} events)" if latest else "none yet"))
        if c.activity:
            lines.append(html.escape(c.activity))
        for problem in [c.error, snapshot.get("ledgerConflict")] + list(snapshot.get("journalProblems") or []):
            if problem:
                lines.append(f"<span style='color:#c0392b'>{html.escape(problem)}</span>")
        if enabled:
            lines.append("<small>Disabling capture leaves later installations unrecorded; an installation in progress is marked interrupted.</small>")
        self.header.setText("<br>".join(lines))
        self.toggle.setText("Disable capture" if enabled else "Enable capture")

        # A cancelled installation changed nothing: it stays in the journal, not in this list. A failed one is shown.
        rows = [o for o in reversed(snapshot.get("observations") or []) if o.get("result") != "CANCELED"]
        self.rows = rows
        self.table.blockSignals(True)
        self.table.setRowCount(len(rows))
        for i, o in enumerate(rows):
            needs = ", ".join(q["fact"] for q in o["questions"])
            if o["status"] == "failed":
                needs = "retry"
            elif o["status"] == "interrupted":
                needs = "dismiss"
            elif o["blockedBy"] and o["status"] == "ready":
                needs = "waits for an earlier capture of this folder"
            values = ((o.get("startedAt") or "")[:19].replace("T", " "), Path(o.get("archive") or "?").name, o.get("mod") or "",
                      STATUS_TEXT.get(o["status"], o["status"]), needs)
            for j, v in enumerate(values):
                self.table.setItem(i, j, QTableWidgetItem(v))
            if o["id"] == self.selected:
                self.table.selectRow(i)
        self.table.blockSignals(False)
        self._show_selected()

    def _selection(self):
        rows = self.table.selectionModel().selectedRows()
        self.selected = self.rows[rows[0].row()]["id"] if rows else None
        self._show_selected()

    def _current(self):
        return next((o for o in getattr(self, "rows", []) if o["id"] == self.selected), None)

    def _show_selected(self):
        o = self._current()
        while self.actions_layout.count():
            item = self.actions_layout.takeAt(0)
            if item.widget():
                item.widget().deleteLater()
        if o is None:
            self.details.setHtml("<i>Select an installation.</i>")
            return
        parts = [f"<h3>{html.escape(o.get('mod') or Path(o.get('archive') or '?').name)}</h3>",
                 f"<p>{html.escape(o['id'])} &middot; {html.escape(STATUS_TEXT.get(o['status'], o['status']))}<br>"
                 f"Archive: {html.escape(o.get('archive') or '?')}<br>MO2 result: {html.escape(str(o.get('result')))}</p>"]
        for name, fact in (o.get("facts") or {}).items():
            basis = fact.get("basis") or "not established"
            value = fact.get("value") if name != "choices" else fact.get("status")
            parts.append(f"<p><b>{name}</b>: {html.escape(str(value))} <i>({html.escape(basis)})</i>")
            for e in (fact.get("observed") or fact).get("evidence") or []:
                parts.append(f"<br>&nbsp;&nbsp;{html.escape(e)}")
            parts.append("</p>")
        if o.get("lastError"):
            parts.append(f"<p style='color:#c0392b'>Last error (attempt {o['attemptsSinceRetry']} of {o['autoRetries']} automatic): {html.escape(o['lastError'])}</p>")
        if o.get("blockedBy"):
            parts.append(f"<p>Recorded after {html.escape(o['blockedBy'])}, an earlier installation into this folder (or one whose "
                         "folder MO2 never named), so the folder's history keeps its installation order.</p>")
        for note in o.get("notes") or []:
            parts.append(f"<p><small>{html.escape(note)}</small></p>")
        self.details.setHtml("".join(parts))
        self._actions_for(o)

    def _actions_for(self, o):
        add = self.actions_layout.addWidget
        for q in o.get("questions") or []:
            label = QLabel(f"<b>{q['fact']}</b>: {html.escape(q['why'])}")
            label.setWordWrap(True)
            add(label)
            row = QHBoxLayout()
            box = QWidget()
            box.setLayout(row)
            if q["fact"] == "operation":
                for op in q["options"]:
                    b = QPushButton(OPERATION_LABELS[op])
                    b.clicked.connect(lambda _=False, v=op: self._answer(o, "operation", {"value": v}))
                    row.addWidget(b)
            elif q["fact"] == "version":
                edit = QLineEdit(q.get("suggestion") or "")
                edit.setPlaceholderText("this archive's own version")
                use = QPushButton("Use this version")
                use.clicked.connect(lambda _=False, e=edit: self._answer(o, "version", {
                    "value": e.text().strip(), "source": "Stated by the user in Concord Capture (MO2)"}))
                unknown = QPushButton("Version unknown")
                unknown.clicked.connect(lambda: self._answer(o, "version", {"unknown": "The user did not know this archive's own version."}))
                for w in (edit, use, unknown):
                    row.addWidget(w)
            elif q["fact"] == "choices":
                labels = {"attach": ("Attach RIC capture", {"attach": True}),
                          "unknown": ("Choices unknown", {"unknown": "The user could not confirm which installer choices were made."}),
                          "not-applicable": ("No installer", {"notApplicable": "The user stated this archive has no installer options."})}
                for option in q["options"]:
                    text, answer = labels[option]
                    b = QPushButton(text)
                    b.clicked.connect(lambda _=False, a=answer: self._answer(o, "choices", a))
                    row.addWidget(b)
            row.addStretch(1)
            add(box)
        row = QHBoxLayout()
        box = QWidget()
        box.setLayout(row)
        if o["status"] == "failed":
            retry = QPushButton("Retry")
            retry.clicked.connect(lambda: self._report(self.c.act(self.c.store.retry, o["id"], "mo2-companion")))
            row.addWidget(retry)
        if o["status"] not in ("recorded", "dismissed", "not-applied"):
            dismiss = QPushButton("Do not record…")
            dismiss.clicked.connect(lambda: self._dismiss(o))
            row.addWidget(dismiss)
        row.addStretch(1)
        add(box)
        if not o.get("questions") and o["status"] not in ("failed", "interrupted"):
            add(QLabel("Nothing is needed from you for this installation."))

    # ------------------------------------------------------------ actions
    def _report(self, error):
        if error:
            QMessageBox.warning(self, "Concord Capture", error)
        self.refresh()

    def _answer(self, o, fact, answer):
        if fact == "version" and "value" in answer and not answer["value"]:
            return self._report("Type the archive's version, or choose Version unknown.")
        self._report(self.c.act(self.c.store.answer, o["id"], fact, answer, "mo2-companion"))

    def _dismiss(self, o):
        reason, ok = QInputDialog.getText(self, "Do not record", "Why should this installation stay out of the ledger?")
        if ok and reason.strip():
            self._report(self.c.act(self.c.store.dismiss, o["id"], reason.strip(), "mo2-companion"))

    def _toggle(self):
        enabled = bool(self.c.setting("capture_enabled"))
        if not enabled and not str(self.c.setting("records_folder") or "").strip():
            if not self._choose_folder():
                return
        self.c.set_enabled(not enabled)
        self.refresh()

    def _choose_folder(self) -> bool:
        start = str(self.c.setting("records_folder") or "") or str(self.suggested_folder())
        folder = QFileDialog.getExistingDirectory(self, "Folder for this instance's installation capture", start)
        if not folder:
            return False
        self.c.set_records_folder(folder)
        self.refresh()
        return True

    def suggested_folder(self) -> Path:
        """Concord's default workspace for the profile now active, <instance>/Concord/<profile>, and its installs folder
        (PLAN rule 6: list-specific records live in the workspace). Concord's other workspaces of the same instance find
        the folder by its capture.json. The user picks the folder; nothing is created here."""
        try:
            base = self.c.instance_dir()
        except LookupError:
            base = Path(self.c.organizer.basePath())
        try:
            profile = str(self.c.organizer.profileName() or "").strip()
        except Exception:
            profile = ""
        return base / "Concord" / profile / "installs" if profile else base / "Concord"

    def _open_folder(self):
        folder = str(self.c.setting("records_folder") or "")
        if folder and os.path.isdir(folder):
            QDesktopServices.openUrl(QUrl.fromLocalFile(folder))

    def _clear_error(self):
        self.c.error = None
        self.c.wake()
        self.refresh()
