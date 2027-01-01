# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""Concord Install: hands an archive the user downloaded to MO2's own installer when Concord's install queue asks
(concord mo2 queue), through MO2 Agent Control's `call`. A Mod Organizer 2 Python plugin (MO2 2.5.x). It adds no window,
makes no network request and does nothing until asked; handler.py says what it accepts."""
from __future__ import annotations

VERSION = (0, 1, 0)


def createPlugin():
    import mobase
    from .handler import make_handler, register

    class Organizer:
        """The handler's view of MO2: installMod runs MO2's whole installer chain (FOMOD, quick, manual) and its dialogs."""

        def __init__(self, organizer):
            self.o = organizer

        def install(self, archive, name):
            mod = self.o.installMod(archive, name)
            return mod.name() if mod is not None else None

        def downloads_path(self):
            return self.o.downloadsPath()

        def mods_path(self):
            return self.o.modsPath()

        def mod_names(self):
            return set(self.o.modList().allMods())

    class ConcordInstall(mobase.IPlugin):
        def init(self, organizer):
            register(make_handler(Organizer(organizer), ".".join(map(str, VERSION))))
            return True

        def name(self):
            return "Concord Install"

        def author(self):
            return "Concord"

        def description(self):
            return ("Lets Concord's install queue hand an archive you downloaded to MO2's own installer, through MO2 Agent "
                    "Control. Does nothing until asked; never downloads.")

        def version(self):
            return mobase.VersionInfo(*VERSION, mobase.ReleaseType.ALPHA)

        def settings(self):
            return []

    return ConcordInstall()
