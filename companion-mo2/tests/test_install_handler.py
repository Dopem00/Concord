# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""Concord Install's handler with a fake organizer: what it hands MO2's installer, what it refuses, and its registration
where MO2 Agent Control looks. No MO2 is involved."""
import os
from pathlib import Path
import sys
import tempfile
import unittest

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "concord" / "concord_install"))
import handler as H     # noqa: E402


class FakeOrg:
    def __init__(self, root):
        self.downloads = os.path.join(root, "downloads")
        self.mods = os.path.join(root, "mods")
        os.makedirs(self.downloads)
        os.makedirs(os.path.join(self.mods, "Old Mod"))
        self.calls = []

    def install(self, archive, name):
        self.calls.append((archive, name))
        return name

    def downloads_path(self):
        return self.downloads

    def mods_path(self):
        return self.mods

    def mod_names(self):
        return {"Old Mod"}


class HandlerTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.org = FakeOrg(self.tmp.name)
        self.archive = os.path.join(self.org.downloads, "A-1-0.7z")
        Path(self.archive).write_bytes(b"7z")
        self.h = H.make_handler(self.org, "0.1.0")

    def tearDown(self):
        self.tmp.cleanup()

    def test_install_hands_the_archive_to_mo2(self):
        self.assertEqual({"installed": "New A"}, self.h("install", {"archive": self.archive, "name": "New A"}))
        self.assertEqual([(self.archive, "New A")], self.org.calls)

    def test_refusals_install_nothing(self):
        outside = os.path.join(self.tmp.name, "elsewhere.7z")
        Path(outside).write_bytes(b"7z")
        for args, why in [({"archive": "https://example.invalid/a.7z", "name": "X"}, "never downloads"),
                          ({"archive": "nxm://skyrimspecialedition/mods/1/files/2", "name": "X"}, "never downloads"),
                          ({"archive": outside, "name": "X"}, "downloads folder"),
                          ({"archive": os.path.join(self.org.downloads, "gone.7z"), "name": "X"}, "no archive"),
                          ({"archive": self.archive, "name": "Old Mod"}, "exists"),
                          ({"archive": self.archive, "name": " "}, "needs name")]:
            with self.assertRaises(ValueError) as e:
                self.h("install", args)
            self.assertIn(why, str(e.exception))
        self.assertEqual([], self.org.calls)
        with self.assertRaises(ValueError):
            self.h("uninstall", {})

    def test_registers_where_the_agent_looks(self):
        sys.modules.pop(H.REGISTRY, None)
        H.register(self.h)
        self.assertIs(self.h, sys.modules[H.REGISTRY].handlers["ConcordInstall"])
        self.assertEqual({"version": "0.1.0"}, sys.modules[H.REGISTRY].handlers["ConcordInstall"]("version", {}))
        sys.modules.pop(H.REGISTRY, None)


if __name__ == "__main__":
    unittest.main()
