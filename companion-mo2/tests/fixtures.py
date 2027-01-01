# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# tests/python/fixtures.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: none.
"""Synthetic fixtures shared by the Python suites: plugin headers, Nexus page and archive-listing envelopes.

Nothing here is a real mod, page or file; every name is made up for the test that uses it.
"""
from __future__ import annotations

import json
import struct
import subprocess
from pathlib import Path


def plugin(masters: list[str], tag: str = "") -> bytes:
    """A minimal TES4 header (HEDR, CNAM, MAST/DATA per master): enough to read the masters from."""
    def sub(t: bytes, data: bytes) -> bytes:
        return t + struct.pack("<H", len(data)) + data
    body = sub(b"HEDR", struct.pack("<fiI", 1.71, 0, 0x800)) + sub(b"CNAM", (tag or "fixture").encode() + b"\0")
    for m in masters:
        body += sub(b"MAST", m.encode() + b"\0") + sub(b"DATA", struct.pack("<Q", 0))
    return b"TES4" + struct.pack("<IIIHHHH", len(body), 0, 0, 0, 0, 44, 0) + body


def page_envelope(mod_id: int, name: str, files: list[dict], read_at: str = "2026-03-05T10:00:00Z",
                  description: str = "") -> dict:
    """A page archive as the catalogue imports it: the GraphQL data element under its read time."""
    rows = [{"fileId": f["fileId"], "name": f["name"], "version": f.get("version", "1.0"),
             "category": f.get("category", "MAIN"), "date": f.get("date", 1_700_000_000),
             "description": f.get("description", ""), "changelogText": [], "sizeInBytes": "1000", "primary": 0,
             "uid": f"uid-{f['fileId']}"} for f in files]
    return {"readAt": read_at, "readDate": read_at[:10], "modId": mod_id, "source": "synthetic test fixture",
            "data": {"mod": {"modId": mod_id, "name": name, "version": "1.0", "summary": "", "description": description,
                             "author": "someone", "category": "Patches", "endorsements": 0, "downloads": 0,
                             "updatedAt": "2026-01-01T00:00:00Z", "createdAt": "2026-01-01T00:00:00Z",
                             "adultContent": False, "status": "published", "directDownloadEnabled": True, "tags": [],
                             "modRequirements": {"nexusRequirements": {"nodes": []}}},
                     "modFiles": rows}}


def contents_envelope(mod_id: int, file_id: int, paths: list[str], read_at: str = "2026-03-05T10:00:00Z") -> dict:
    """One file's whole archive listing as the catalogue imports it."""
    nodes = [{"id": f"id-{file_id}-{i}", "gameId": 1704, "modId": mod_id, "fileId": file_id, "filePath": p,
              "filePathParts": p.split("/"), "fileName": p.split("/")[-1], "fileExtension": Path(p).suffix,
              "fileSize": "100"} for i, p in enumerate(paths)]
    return {"readAt": read_at, "readDate": read_at[:10], "modId": mod_id, "fileId": file_id,
            "source": "synthetic test fixture",
            "data": {"modFileContents": {"totalCount": len(nodes), "nodesCount": len(nodes), "nodes": nodes}}}


def write_json(path: Path, doc) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(doc, ensure_ascii=False), encoding="utf-8")
    return path


def run(argv, **kw):
    return subprocess.run([str(a) for a in argv], capture_output=True, text=True, encoding="utf-8", errors="replace",
                          timeout=kw.pop("timeout", 120), **kw)


def mo2_instance(root: Path, name: str, profile: str, mods: list, active: set, selected: bool = True) -> Path:
    """An MO2 instance folder: mods is [(folder, {filename: bytes}, meta.ini text or None)] in modlist priority."""
    inst = root / name
    (inst / "profiles" / profile).mkdir(parents=True)
    if selected:
        (inst / "ModOrganizer.ini").write_text(f"[General]\nselected_profile=@ByteArray({profile})\n", encoding="utf-8")
    order = []
    for folder, files, meta in mods:
        d = inst / "mods" / folder
        d.mkdir(parents=True)
        for fname, data in files.items():
            (d / fname).write_bytes(data)
            if fname not in order and fname.lower().endswith((".esp", ".esm", ".esl")):
                order.append(fname)
        if meta is not None:
            (d / "meta.ini").write_text(meta, encoding="utf-8")
    p = inst / "profiles" / profile
    (p / "plugins.txt").write_text("".join(("*" if n in active else "") + n + "\n" for n in order), encoding="utf-8")
    (p / "loadorder.txt").write_text("".join(n + "\n" for n in order), encoding="utf-8")
    (p / "modlist.txt").write_text("".join("+" + m[0] + "\n" for m in mods), encoding="utf-8")
    return inst
