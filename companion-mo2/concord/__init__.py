# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""Concord's one Mod Organizer 2 plugin folder (MO2 2.5.x). Tools > Concord opens Concord's window for the instance and
profile MO2 shows, and one quiet line in the status bar says when the game left a new crash log. The folder may also hold
Concord Capture (concord_capture) and Concord Install (concord_install); each is loaded only when it is here and is not
installed on its own beside this folder, and one that fails never stops the others."""
from __future__ import annotations

import importlib
import traceback
from pathlib import Path

NAME = "Concord"
VERSION = (0, 1, 0)
PARTS = ("concord_capture", "concord_install")


def bundled(here: Path):
    """The parts to load from this folder: here, and with no copy of their own in MO2's plugins folder."""
    return [p for p in PARTS if (here / p / "__init__.py").is_file() and not (here.parent / p / "__init__.py").is_file()]


def createPlugins():
    from PyQt6.QtCore import qCritical

    def button():
        from .button import make_tool
        return [make_tool(NAME, VERSION)]

    def part(name):
        m = importlib.import_module(f"{__name__}.{name}")
        return m.createPlugins() if hasattr(m, "createPlugins") else [m.createPlugin()]

    plugins = []
    for name, load in [("button", button)] + [(p, lambda p=p: part(p)) for p in bundled(Path(__file__).resolve().parent)]:
        try:
            plugins += load()
        except Exception:
            qCritical(f"[{NAME}] {name} could not be loaded:\n{traceback.format_exc()}")
    return plugins
