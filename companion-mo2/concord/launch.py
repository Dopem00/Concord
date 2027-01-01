# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""Finds and starts ConcordDesktop.exe. No Qt and no mobase here, so the tests run without MO2.

The window is started with a plain CreateProcess, never through MO2's startApplication: only that one puts a program
inside MO2's virtual file system, and Concord reads the real folders. A window that is already open comes to the front
instead of a second one (ConcordDesktop.exe does that itself, Host/OneWindow.cs)."""
from __future__ import annotations

import json
import os
import subprocess
from pathlib import Path

EXE = "ConcordDesktop.exe"
NOTE = "concord_window.json"   # written by "Add a button to Mod Organizer": where that Concord's window is


def usable(path) -> str | None:
    """The path when it is an existing ConcordDesktop.exe with concord.exe beside it, else None."""
    try:
        p = Path(str(path or "").strip().strip('"'))
        if p.name.lower() == EXE.lower() and p.is_file() and (p.parent / "concord.exe").is_file():
            return str(p)
    except (OSError, ValueError):
        pass
    return None


def noted(plugin_dir: Path):
    """The path the installer wrote beside the plugin, or None."""
    try:
        d = json.loads((plugin_dir / NOTE).read_text(encoding="utf-8-sig"))
        return d.get("window") if isinstance(d, dict) else None
    except (OSError, ValueError):
        return None


def find(setting, plugin_dir: Path) -> str | None:
    """The window: the file the user picked before, else the one the installer wrote down; None: ask."""
    return usable(setting) or usable(noted(plugin_dir))


def instance_dir(candidates) -> str | None:
    """The folder that holds this instance's ModOrganizer.ini (MO2's base folder can be set elsewhere), or None."""
    for c in candidates:
        if c and (Path(str(c)) / "ModOrganizer.ini").is_file():
            return str(Path(str(c)))
    return None


def arguments(exe, instance, profile, page=None):
    args = [str(exe)]
    if instance and profile:
        args += ["--instance", str(instance), "--profile", str(profile)]
    return args + (["--page", page] if page else [])


def environment(env, mo2_dir) -> dict:
    """The environment without what MO2 set for itself: its folders on PATH and its Qt and Python settings."""
    home = os.path.normcase(os.path.normpath(str(mo2_dir))) if mo2_dir else None

    def own(folder):
        f = os.path.normcase(os.path.normpath(folder.strip().strip('"')))
        return home is not None and (f == home or f.startswith(home.rstrip("\\/") + os.sep))

    out = {k: v for k, v in env.items() if not k.upper().startswith(("QT_", "QML", "PYTHON"))}
    for k in out:
        if k.upper() == "PATH":
            out[k] = os.pathsep.join(p for p in out[k].split(os.pathsep) if p.strip() and not own(p))
    return out


def start(exe, instance, profile, page=None, mo2_dir=None, popen=subprocess.Popen) -> None:
    flags = getattr(subprocess, "DETACHED_PROCESS", 0) | getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
    popen(arguments(exe, instance, profile, page), cwd=str(Path(exe).parent), env=environment(os.environ, mo2_dir),
          stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, close_fds=True, creationflags=flags)
