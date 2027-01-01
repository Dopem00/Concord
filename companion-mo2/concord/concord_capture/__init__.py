# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# mo2plugin/skysteward_capture/__init__.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: renamed Concord Capture; the nexus_fetch and skysteward_folder settings removed; the catalogue setting points at Concord's catalogue.
"""Concord Capture: records each archive MO2 installs into a per-archive installation ledger that Concord reads.

A Mod Organizer 2 Python plugin (MO2 2.5.x; mobase and PyQt6 come from MO2). It installs nothing: it registers as the
highest-priority installer only to receive MO2's installation start and end notifications and to look at each archive's
file list, and always declines the archive. It makes no network request. It is SkySteward's capture companion,
vendored with its engine (engine/skysteward); setup: companion-mo2/README.md, format: SkySteward's docs/MO2-CAPTURE.md.
"""
from __future__ import annotations

NAME = "Concord Capture"
VERSION = (0, 1, 0)


def createPlugins():
    import mobase
    from PyQt6.QtGui import QIcon
    from .controller import Controller

    controller = Controller(NAME, ".".join(map(str, VERSION)))

    class CaptureObserver(mobase.IPluginInstallerSimple):
        def __init__(self):
            super().__init__()

        def init(self, organizer):
            return controller.attach(organizer)

        def name(self):
            return NAME

        def author(self):
            return "Concord (from SkySteward by Piranha91)"

        def description(self):
            return ("Records each archive installed through MO2 (its hash, version, Nexus identity, Merge or Replace, and "
                    "RIC's installer choices) into an installation ledger Concord reads. Never installs anything itself "
                    "and never goes online.")

        def version(self):
            return mobase.VersionInfo(*VERSION, mobase.ReleaseType.ALPHA)

        def enabledByDefault(self):
            return True

        def settings(self):
            return [
                mobase.PluginSetting("capture_enabled", "record installations into the capture folder", False),
                mobase.PluginSetting("records_folder", "this instance's capture folder (outside the plugin and the mods folder; suggested: <instance>/Concord/<profile>/installs)", ""),
                mobase.PluginSetting("instance_folder", "the folder holding this instance's ModOrganizer.ini, if not MO2's base folder", ""),
                mobase.PluginSetting("mod_installed_timeout_seconds", "how long to wait for MO2's mod-installed notification before checking RIC", 120),
                mobase.PluginSetting("nexus_catalog_folder", "Concord's Nexus catalogue folder, read only, if not CONCORD_CATALOG_DIR or %LOCALAPPDATA%/Concord/nexus-catalog", ""),
            ]

        def priority(self):
            return 2_000_000_000  # asked first, so every archive's file list is seen; it always declines

        def isManualInstaller(self):
            return False

        def onInstallationStart(self, archive, reinstallation, current_mod):
            controller.installation_start(archive, reinstallation, current_mod.name() if current_mod is not None else None)

        def onInstallationEnd(self, result, new_mod):
            controller.installation_end(result, new_mod)

        def isArchiveSupported(self, tree):
            controller.archive_tree(tree)
            return False

        def install(self, name, tree, version, nexus_id):
            return mobase.InstallResult.NOT_ATTEMPTED

    class CaptureTool(mobase.IPluginTool):
        def __init__(self):
            super().__init__()

        def init(self, organizer):
            return True

        def name(self):
            return NAME + " Window"

        def master(self):
            return NAME

        def author(self):
            return "Concord (from SkySteward by Piranha91)"

        def description(self):
            return "Shows capture status, asks for details that could not be established, and retries failed recordings."

        def version(self):
            return mobase.VersionInfo(*VERSION, mobase.ReleaseType.ALPHA)

        def settings(self):
            return []

        def displayName(self):
            return "Concord Capture"

        def tooltip(self):
            return "Installation capture status and pending details"

        def icon(self):
            return QIcon()

        def display(self):
            controller.show_window(self._parentWidget())

    return [CaptureObserver(), CaptureTool()]
