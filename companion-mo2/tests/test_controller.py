# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""Capture's controller without MO2 and without Qt: what it does when MO2 has thrown its window away."""
from __future__ import annotations

import sys
import types
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))


def controller():
    """The module with an empty class for every name it takes from PyQt6."""
    qt = {"PyQt6": types.ModuleType("PyQt6")}
    for name in ("sip", "QtCore", "QtWidgets"):
        m = qt[f"PyQt6.{name}"] = types.ModuleType(f"PyQt6.{name}")
        m.__getattr__ = lambda what: type(what, (), {"__init__": lambda self, *a: None})
        setattr(qt["PyQt6"], name, m)
    with mock.patch.dict(sys.modules, qt):
        from concord.concord_capture import controller as module
        return module


class Gone:
    """A button whose Qt side MO2 deleted when it restarted itself."""
    def setText(self, text):
        raise RuntimeError("wrapped C/C++ object of type QPushButton has been deleted")


class AfterARestart(unittest.TestCase):
    def test_a_button_that_is_gone_ends_the_timer_and_no_error_comes_each_minute(self):
        timer = mock.Mock()
        old = types.SimpleNamespace(status_button=Gone(), window=mock.Mock(), error=None, headline=lambda: "Concord Capture: off", _timer=timer)
        refresh = controller().Controller._refresh_ui
        refresh(old)
        timer.stop.assert_called_once_with()
        self.assertIsNone(old.status_button)
        self.assertIsNone(old.window)
        refresh(old)


if __name__ == "__main__":
    unittest.main()
