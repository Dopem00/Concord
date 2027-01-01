#!/usr/bin/env python
# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# skysteward/modnames.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: trimmed to the offline reads capture uses (meta.ini, stored catalogue page); fetch_pages, the name resolver and the CLI not taken; catalogue_dir is Concord's.
# SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
"""The parts of SkySteward's mod-names module that the capture engine reads: a mod folder's meta.ini [General] keys
and a stored Nexus catalogue page.

Trimmed for Concord Capture: the catalogue is only read from disk. SkySteward's `fetch_pages` (one
`nexuscatalog catalog add=<id>` subprocess per page, a Nexus request outside Concord's Internet switch), the
profile-facts name resolver and its command line are not vendored, so this module imports no subprocess and no
toolpaths. A page the catalogue lacks is read by Concord itself (its catalogue, behind the Internet switch).

Taken from SkyWright's integration/housecarl/modnames.py, which read evaluation plans and asked the houseCARL fork's
server; see THIRD-PARTY-NOTICES.md. Reading an evaluation plan's plugins is SkyWright's adapter, not this module's.
"""
from __future__ import annotations

import hashlib
import json
import os
from pathlib import Path


def meta_ini_general(path: Path) -> dict | None:
    """A mod folder's meta.ini [General] keys (lower-cased) and raw values, or None when it cannot be read. A value
    QSettings quoted is unquoted; other escapes are left as written."""
    try:
        text = Path(path).read_text(encoding="utf-8", errors="replace")
    except OSError:
        return None
    section, values = None, {}
    for line in text.splitlines():
        s = line.strip()
        if s.startswith("["):
            section = s.lower()
        elif section == "[general]" and "=" in s:
            key, v = s.split("=", 1)
            v = v.strip()
            if len(v) >= 2 and v[0] == v[-1] == '"':
                v = v[1:-1].replace('\\"', '"').replace("\\\\", "\\")
            values.setdefault(key.strip().lower(), v)
    return values


def meta_ini_mod_id(path: Path):
    """The Nexus mod id in a mod folder's meta.ini ([General] modid=N), or None when there is none."""
    v = (meta_ini_general(path) or {}).get("modid", "")
    return int(v) if v.isdigit() and int(v) > 0 else None


def catalogue_dir() -> Path:
    """Concord's Nexus catalogue store (one per user, PLAN rule 6): CONCORD_CATALOG_DIR, else
    %LOCALAPPDATA%/Concord/nexus-catalog. Read only here: Concord Capture never fills the catalogue itself."""
    if os.environ.get("CONCORD_CATALOG_DIR", "").strip():
        return Path(os.environ["CONCORD_CATALOG_DIR"].strip())
    base = os.environ.get("LOCALAPPDATA", "").strip() or str(Path.home() / "AppData" / "Local")
    return Path(base) / "Concord" / "nexus-catalog"


def _sha(p: Path) -> str:
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def page_snapshot(store: Path, nexus_id) -> tuple[dict | None, dict | None]:
    """A stored page's snapshot (docs/NEXUS-CATALOG.md section 2) and where it was read, or (None, None)."""
    snap = store / "pages" / str(nexus_id) / "snapshot.json"
    try:
        doc = json.loads(snap.read_text(encoding="utf-8")) if snap.is_file() else None
    except (OSError, ValueError):
        doc = None
    if not isinstance(doc, dict):
        return None, None
    return doc, {"path": str(snap), "sha256": _sha(snap), "readDate": doc.get("readDate"),
                 "checkedAt": doc.get("checkedAt"), "sourceUrl": doc.get("sourceUrl")}


def page_name(store: Path, nexus_id) -> tuple[str | None, dict | None]:
    doc, ref = page_snapshot(store, nexus_id)
    if doc is not None and str(doc.get("name") or "").strip():
        return str(doc["name"]).strip(), ref
    return None, None
