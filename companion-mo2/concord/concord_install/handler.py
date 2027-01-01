# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""Concord Install's command handler (no mobase, no Qt, so the tests run it with a fake organizer).

MO2 Agent Control hands it `call plugin=ConcordInstall action=... args={...}` on MO2's GUI thread:
  version                      -> {"version": "..."}
  install  archive=PATH name=N -> MO2's own installer (IOrganizer.installMod) on that archive, the new mod named N.
                                  Its dialogs (FOMOD pages, the name, a folder that exists) open as usual; Concord answers
                                  them through the agent's ui_ commands while this call waits. -> {"installed": name or None}

It never downloads, never deletes, and refuses an archive outside MO2's downloads folder or a name of a mod that exists:
the install queue (concord mo2 queue) installs into new folders only.
"""
import os

REGISTRY = "apocrypha_agent_registry"
NAME = "ConcordInstall"


def _inside(path, folder):
    try:
        return os.path.commonpath([os.path.normcase(os.path.abspath(path)), os.path.normcase(os.path.abspath(folder))]) == \
            os.path.normcase(os.path.abspath(folder))
    except ValueError:      # another drive
        return False


def make_handler(org, version):
    """org: install(archive, name) -> the installed mod's name or None; downloads_path(); mods_path(); mod_names()."""

    def handle(action, args):
        args = args or {}
        if action == "version":
            return {"version": version}
        if action != "install":
            raise ValueError("unknown action %r - version, install" % (action,))
        archive, name = args.get("archive"), args.get("name")
        if not isinstance(archive, str) or not archive:
            raise ValueError("install needs archive (a file in MO2's downloads folder)")
        if not isinstance(name, str) or not name.strip():
            raise ValueError("install needs name (the new mod folder)")
        if "://" in archive or archive.lower().startswith("nxm:"):
            raise ValueError("a link, not a file: Concord never downloads")
        if not os.path.isfile(archive):
            raise ValueError("no archive %s" % archive)
        if not _inside(archive, org.downloads_path()):
            raise ValueError("%s is not in MO2's downloads folder %s" % (archive, org.downloads_path()))
        if name in org.mod_names() or os.path.exists(os.path.join(org.mods_path(), name)):
            raise ValueError("a mod named %r exists: new folders only" % name)
        return {"installed": org.install(archive, name)}

    return handle


def register(handler):
    """Puts the handler where MO2 Agent Control finds it (its PROTOCOL.md 5), whichever plugin loads first."""
    import sys
    import types
    reg = sys.modules.get(REGISTRY)
    if reg is None:
        reg = types.ModuleType(REGISTRY)
        reg.handlers = {}
        sys.modules[REGISTRY] = reg
    reg.handlers[NAME] = handler
