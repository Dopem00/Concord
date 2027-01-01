# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# mo2plugin/skysteward_capture/bridge.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: loads the engine vendored beside the plugin (engine/skysteward) instead of a SkySteward checkout.
"""Load the capture engine Concord Capture carries in its own folder (engine/skysteward).

SkySteward's companion imported the engine from a SkySteward checkout (its `skysteward_folder` setting, or the
checkout a junction resolves to). Concord vendors a pinned copy of the engine beside the plugin, so there is no
checkout and no setting: the engine is always engine/skysteward next to this file. No machine path is written here.
"""
from __future__ import annotations

import importlib
import sys
from pathlib import Path

ENGINE = Path("skysteward") / "capture.py"


def locate(plugin_file: str) -> Path:
    """The folder that holds the vendored `skysteward` package: <plugin folder>/engine."""
    candidate = Path(plugin_file).resolve().parent / "engine"
    if (candidate / ENGINE).is_file():
        return candidate
    raise LookupError(f"Concord Capture's engine is missing ({candidate / ENGINE} is not there); reinstall the plugin folder")


def load(engine: Path):
    """Import skysteward.capture and skysteward.ricimport from the engine folder, refusing a different copy already
    loaded (SkySteward's own capture companion in the same MO2 would load its checkout under the same name)."""
    root = str(Path(engine).resolve())
    loaded = sys.modules.get("skysteward")
    where = getattr(loaded, "__file__", None) if loaded is not None else None
    if loaded is not None and (where is None or Path(where).resolve().parent.parent != Path(root)):
        raise LookupError("another copy of the SkySteward capture engine is already loaded in MO2 (SkySteward's own "
                          "capture plugin?); enable only one of the two capture plugins and restart MO2")
    if root not in sys.path:
        sys.path.insert(0, root)
    return importlib.import_module("skysteward.capture"), importlib.import_module("skysteward.ricimport")
