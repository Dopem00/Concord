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

    def test_worker_exits_cleanly_when_object_deleted_without_store(self):
        mod = controller()
        wake = mock.Mock()
        changed = mock.Mock()
        changed.emit.side_effect = RuntimeError("wrapped C/C++ object of type Controller has been deleted")
        old = types.SimpleNamespace(
            _wake=wake,
            store=None,
            session=None,
            snapshot="stale",
            activity=None,
            changed=changed,
            _recover=False,
        )
        old._emit_changed = lambda: mod.Controller._emit_changed(old)
        mod.Controller._work(old)
        self.assertIsNone(old.snapshot)
        changed.emit.assert_called_once_with()

    def test_worker_exits_cleanly_when_object_deleted_during_processing(self):
        mod = controller()
        wake = mock.Mock()
        changed = mock.Mock()
        changed.emit.side_effect = RuntimeError("wrapped C/C++ object of type Controller has been deleted")
        store = mock.Mock()
        store.status.return_value = {"counts": {}}
        old = types.SimpleNamespace(
            _wake=wake,
            store=store,
            session=None,
            snapshot=None,
            activity="working",
            error=None,
            changed=changed,
            _recover=False,
            log=mock.Mock(),
        )
        old._emit_changed = lambda: mod.Controller._emit_changed(old)
        mod.Controller._work(old)
        self.assertIsNone(old.activity)
        self.assertEqual(old.snapshot, {"counts": {}})
        changed.emit.assert_called_once_with()

    def test_an_installation_that_fails_after_the_window_is_gone_raises_nothing(self):
        """The snapshot and name-lookup threads of an installation report through _guard."""
        mod = controller()
        for alive in (True, False):
            changed = mock.Mock()
            if not alive:
                changed.emit.side_effect = RuntimeError("wrapped C/C++ object of type Controller has been deleted")
            old = types.SimpleNamespace(changed=changed, error=None, log=mock.Mock())
            old._emit_changed = lambda: mod.Controller._emit_changed(old)
            fails = mock.Mock(side_effect=OSError("the archive is gone"))
            self.assertIsNone(mod.Controller._guard(old, "the file list", fails))
            self.assertIn("the archive is gone", old.error)
            changed.emit.assert_called_once_with()


if __name__ == "__main__":
    unittest.main()
