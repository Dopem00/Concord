# Part of Concord. Copyright (C) 2026 Dopem. Licensed under the GNU General Public License version 3 only (GPL-3.0-only).
"""Says when a run left a new crash log. No Qt and no mobase here, so the tests run without MO2. It lists file names only:
Crash Logger's crash-*.log in the game's SKSE log folder and Trainwreck's logs in its Crashlogs folder (the places
Concord reads, CrashLogs.Files)."""
from __future__ import annotations

import ctypes
import re
import sys
from pathlib import Path

GAMES = ("skyrimse.exe", "skyrimvr.exe")
LOG = re.compile(r"(?:crash-)?\d{4}-\d\d-\d\d-\d\d-\d\d-\d\d\.log", re.I)


def logs(skse_dir) -> set:
    found = set()
    for d in (Path(skse_dir), Path(skse_dir) / "Crashlogs"):
        try:
            found |= {str(f) for f in d.iterdir() if LOG.fullmatch(f.name)}
        except OSError:
            pass   # no such folder yet: no logs
    return found


class CrashWatch:
    """before(): the logs there when a program starts. after(): "wait" while the game still runs, else the new logs."""

    def __init__(self, skse_dir, running):
        self.skse_dir, self.running = skse_dir, running
        self.known = None

    def before(self):
        # a tool started while the game runs keeps the first list, so the game's own crash is still new at the end
        if self.known is None:
            self.known = logs(self.skse_dir())

    def after(self):
        if self.known is None:
            return []
        if self.running():
            return "wait"
        known, self.known = self.known, None
        return sorted(logs(self.skse_dir()) - known)


def game_running(names=None) -> bool:
    return any(n.lower() in GAMES for n in (names if names is not None else process_names()))


def process_names():
    """The names of the running programs (Toolhelp, no other program is started)."""
    if sys.platform != "win32":
        return []
    from ctypes import wintypes

    class Entry(ctypes.Structure):
        _fields_ = [("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD), ("th32ProcessID", wintypes.DWORD),
                    ("th32DefaultHeapID", ctypes.c_size_t), ("th32ModuleID", wintypes.DWORD), ("cntThreads", wintypes.DWORD),
                    ("th32ParentProcessID", wintypes.DWORD), ("pcPriClassBase", wintypes.LONG), ("dwFlags", wintypes.DWORD),
                    ("szExeFile", wintypes.WCHAR * 260)]

    k = ctypes.WinDLL("kernel32", use_last_error=True)
    k.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    k.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
    k.Process32FirstW.argtypes = k.Process32NextW.argtypes = [wintypes.HANDLE, ctypes.POINTER(Entry)]
    k.CloseHandle.argtypes = [wintypes.HANDLE]
    snap = k.CreateToolhelp32Snapshot(2, 0)
    if snap in (None, wintypes.HANDLE(-1).value):
        return []
    names, e = [], Entry()
    e.dwSize = ctypes.sizeof(Entry)
    try:
        ok = k.Process32FirstW(snap, ctypes.byref(e))
        while ok:
            names.append(e.szExeFile)
            ok = k.Process32NextW(snap, ctypes.byref(e))
    finally:
        k.CloseHandle(snap)
    return names
