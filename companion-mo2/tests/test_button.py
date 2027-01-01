# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""The Concord button for MO2 without MO2: finding and starting the window, the crash line's file check, the one folder."""
from __future__ import annotations

import json
import os
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent / "concord"
sys.path.insert(0, str(HERE.parent))

import concord  # noqa: E402
from concord import crashwatch, launch  # noqa: E402


def concord_folder(base: Path) -> str:
    base.mkdir(parents=True)
    for exe in ("ConcordDesktop.exe", "concord.exe"):
        (base / exe).write_bytes(b"MZ")
    return str(base / "ConcordDesktop.exe")


class Temp(unittest.TestCase):
    def setUp(self):
        t = tempfile.TemporaryDirectory(prefix="concord-button-")
        self.addCleanup(t.cleanup)
        self.dir = Path(t.name)


class Launch(Temp):
    def test_the_picked_file_wins_then_the_installers_note_then_ask(self):
        plugin = self.dir / "plugin"
        plugin.mkdir()
        self.assertIsNone(launch.find("", plugin))
        noted = concord_folder(self.dir / "noted")
        (plugin / launch.NOTE).write_text(json.dumps({"window": noted}), encoding="utf-8")
        self.assertEqual(launch.find("", plugin), noted)
        picked = concord_folder(self.dir / "picked")
        self.assertEqual(launch.find(picked, plugin), picked)
        self.assertEqual(launch.find(str(self.dir / "gone" / "ConcordDesktop.exe"), plugin), noted, "Concord was moved")

    def test_only_concords_own_window_is_started(self):
        exe = Path(concord_folder(self.dir / "c"))
        self.assertIsNone(launch.usable(exe.parent / "concord.exe"))
        (exe.parent / "concord.exe").unlink()
        self.assertIsNone(launch.usable(exe), "no concord.exe beside it")
        for bad in (None, "", 5, "x\0y", str(self.dir)):
            self.assertIsNone(launch.usable(bad))

    def test_a_broken_note_is_no_note(self):
        for text in ("", "[1]", "{", '{"window": 5}'):
            (self.dir / launch.NOTE).write_text(text, encoding="utf-8")
            self.assertIsNone(launch.find("", self.dir))

    def test_the_instance_is_the_folder_with_its_ini(self):
        a, b = self.dir / "a", self.dir / "b"
        a.mkdir()
        b.mkdir()
        (b / "ModOrganizer.ini").write_text("")
        self.assertEqual(launch.instance_dir([None, "", str(a), str(b)]), str(b))
        self.assertIsNone(launch.instance_dir([str(a)]))

    def test_the_start(self):
        exe, calls = concord_folder(self.dir / "My Tools" / "Concord"), []
        launch.start(exe, r"D:\My List", "Default & more", "crashes", popen=lambda args, **k: calls.append((args, k)))
        args, k = calls[0]
        self.assertEqual(args, [exe, "--instance", r"D:\My List", "--profile", "Default & more", "--page", "crashes"])
        self.assertEqual(k["cwd"], str(Path(exe).parent))
        self.assertNotIn("shell", k)
        self.assertEqual(launch.arguments(exe, None, "Default"), [exe], "without an instance Concord opens as it was")

    def test_mo2s_own_environment_is_not_passed_on(self):
        path = os.pathsep.join([r"C:\MO2", r"C:\Windows", r"C:\mo2\dlls", r"C:\MO2Tools", ""])
        env = launch.environment({"Path": path, "QT_PLUGIN_PATH": "x", "PYTHONHOME": "y", "TEMP": "t"}, r"C:\MO2")
        self.assertEqual(env, {"Path": os.pathsep.join([r"C:\Windows", r"C:\MO2Tools"]), "TEMP": "t"})


class Crash(Temp):
    def setUp(self):
        super().setUp()
        self.playing = False
        self.watch = crashwatch.CrashWatch(lambda: self.dir, lambda: self.playing)

    def log(self, name):
        f = self.dir / name
        f.parent.mkdir(exist_ok=True)
        f.write_text("x")
        return str(f)

    def test_only_a_log_of_this_run_is_new(self):
        self.log("crash-2026-01-01-10-00-00.log")
        self.watch.before()
        self.assertEqual(self.watch.after(), [])
        self.watch.before()
        self.log("skse64.log")
        new = [self.log("Crashlogs/2026-01-01-11-00-00.log"), self.log("crash-2026-01-01-11-00-00.log")]
        self.assertEqual(self.watch.after(), sorted(new))
        self.assertEqual(self.watch.after(), [], "said once")

    def test_never_while_the_game_runs(self):
        self.watch.before()
        self.playing = True
        new = self.log("crash-2026-01-01-11-00-00.log")
        self.assertEqual(self.watch.after(), "wait")
        self.watch.before()   # a tool started meanwhile
        self.assertEqual(self.watch.after(), "wait")
        self.playing = False
        self.assertEqual(self.watch.after(), [new])

    def test_no_folder_and_no_start_seen(self):
        self.assertEqual(crashwatch.logs(self.dir / "none"), set())
        self.assertEqual(self.watch.after(), [])

    def test_the_games_names(self):
        self.assertTrue(crashwatch.game_running(["explorer.exe", "SkyrimSE.exe"]))
        self.assertFalse(crashwatch.game_running(["SkyrimSELauncher.exe"]))
        if sys.platform == "win32":
            self.assertIn(Path(sys.executable).name.lower(), {n.lower() for n in crashwatch.process_names()})


class OneFolder(Temp):
    def test_a_part_with_its_own_copy_in_plugins_is_not_loaded_twice(self):
        self.assertEqual(concord.bundled(ROOT), ["concord_capture", "concord_install"])
        here = self.dir / "concord"
        for d in (here / "concord_capture", here / "concord_install", self.dir / "concord_capture"):
            d.mkdir(parents=True)
            (d / "__init__.py").write_text("")
        self.assertEqual(concord.bundled(here), ["concord_install"])
        self.assertEqual(concord.bundled(self.dir / "nothing"), [])


if __name__ == "__main__":
    unittest.main()
