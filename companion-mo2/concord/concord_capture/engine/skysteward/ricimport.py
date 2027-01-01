#!/usr/bin/env python
# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# skysteward/ricimport.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: none.
# Reads the save format of Remember Installation Choices by miere
# (https://www.nexusmods.com/skyrimspecialedition/mods/140678); no RIC code is included.
"""Import Remember Installation Choices saves into an instance's installer-choices record.

    python skysteward/ricimport.py --instance DIR --mods-dir DIR --ric-dir DIR --out NEW.json
        [--layout v4|v3] [--merge OLD.json] [--replace MOD]...

RIC owns capture. This reader implements the JSON shape written by RIC 1.2.4's FomodSave.toDict;
v4 uses the mod folder name as the filename, v3 replaces non-ASCII filename characters with '_'.
Format source: https://www.nexusmods.com/skyrimspecialedition/mods/140678 (miere).
No RIC code is bundled. No MO2 settings reader is duplicated: the caller names the mods folder
and one game's RIC saves directory explicitly. Their association with the instance is caller-supplied.
RIC supplies no archive, version or installation identifier, so current-installation matches stay unverified.
"""
from __future__ import annotations

import argparse
import copy
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import tempfile

if str(Path(__file__).resolve().parent.parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from skysteward import records


class Refusal(ValueError):
    pass


def require(ok, message):
    if not ok:
        raise Refusal(message)


def digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def utc(timestamp: float) -> str:
    return dt.datetime.fromtimestamp(timestamp, dt.timezone.utc).isoformat()


def unique_object(pairs):
    obj = {}
    for key, value in pairs:
        require(key not in obj, f"JSON repeats the key {key!r}")
        obj[key] = value
    return obj


def json_bytes(data: bytes, path: Path):
    try:
        return json.loads(data.decode("utf-8-sig"), object_pairs_hook=unique_object)
    except (ValueError, UnicodeError) as ex:
        raise Refusal(f"{path.name} is not usable JSON ({ex})") from ex


def read_file(path: Path, observed: dict) -> tuple[bytes, dict]:
    before = path.stat()
    data = path.read_bytes()
    after = path.stat()
    require((before.st_size, before.st_mtime_ns) == (after.st_size, after.st_mtime_ns),
            f"{path.name} changed while it was read")
    evidence = {"path": str(path), "sha256": digest(data), "modifiedAt": utc(after.st_mtime)}
    observed[path] = (evidence["sha256"], after.st_mtime_ns)
    return data, evidence


def choices(doc) -> tuple[list, list]:
    """Read every captured choice, retaining labels and position even when labels repeat."""
    require(isinstance(doc, dict) and isinstance(doc.get("steps"), list), "the RIC save needs a steps list")
    selected, unselected = [], []
    for si, step in enumerate(doc["steps"]):
        require(isinstance(step, dict) and isinstance(step.get("title"), str)
                and isinstance(step.get("groups"), list), f"RIC step {si} needs title and groups")
        for gi, group in enumerate(step["groups"]):
            require(isinstance(group, dict) and isinstance(group.get("title"), str)
                    and isinstance(group.get("choices"), list), f"RIC group {si}/{gi} needs title and choices")
            for ci, choice in enumerate(group["choices"]):
                require(isinstance(choice, dict) and records.text(choice.get("text"))
                        and type(choice.get("isChecked")) is bool,
                        f"RIC choice {si}/{gi}/{ci} needs text and a boolean isChecked")
                indices = [x.get("widgetIndex", -1) for x in (step, group, choice)]
                require(all(type(x) is int and x >= -1 for x in indices),
                        f"RIC choice {si}/{gi}/{ci} has an invalid widgetIndex")
                row = {"step": step["title"], "group": group["title"], "option": choice["text"],
                       "ricPosition": [si, gi, ci], "ricWidgetIndices": indices}
                (selected if choice["isChecked"] else unselected).append(row)
    require(selected or unselected, "the RIC save contains no captured choices")
    return selected, unselected


def directory_names(path: Path, directories: bool) -> list[str]:
    entries = (p for p in path.iterdir() if p.is_dir()) if directories else (
        p for p in path.iterdir() if p.is_file() and p.suffix.lower() == ".json")
    return sorted((p.name for p in entries), key=str.casefold)


def keyed(names, label):
    result = {}
    for name in names:
        require(name.casefold() not in result, f"{label} contains ambiguous names differing only by case: {name}")
        result[name.casefold()] = name
    return result


def save_filename(mod: str, layout: str) -> str:
    require(layout in records.RIC_LAYOUTS, "RIC layout must be v3 or v4")
    return (re.sub(r"[^a-zA-Z0-9_.-]", "_", mod) if layout == "v3" else mod) + ".json"


def saves_directory(plugin_data: Path, game_name: str, layout: str = "v4") -> Path:
    """Where RIC 1.2.4 keeps one game's saves: <MO2 plugin data>/remember_installation_choices/saves_<layout>/<game>.

    The game folder is MO2's managed game name with RIC's escape applied, for both layouts."""
    require(layout in records.RIC_LAYOUTS, "RIC layout must be v3 or v4")
    require(records.text(game_name), "the managed game's name is needed to find RIC's saves")
    return Path(plugin_data) / "remember_installation_choices" / f"saves_{layout}" / save_filename(game_name, "v3")[:-len(".json")]


def read_choice_record(path: Path, mod_dir: Path, layout: str, observed: dict) -> dict:
    """One captured choice set, shared by bulk import and per-archive installation events."""
    raw, source = read_file(path, observed)
    try:
        selected, unselected = choices(json_bytes(raw, path))
    except Refusal as ex:
        raise Refusal(f"{path.name}: {ex}") from ex
    meta = mod_dir / "meta.ini"
    metadata = read_file(meta, observed)[1] if meta.exists() else None
    if metadata is None:
        observed[meta] = None
    return {"provenance": "recorded-at-install", "selected": selected, "unselected": unselected,
            "ricSource": {"schemaVersion": 1, "recorder": "Remember Installation Choices", "layout": layout, **source},
            "installationMatch": {"status": "unverified", "modDirectory": str(mod_dir),
                                  "metadataAtImport": metadata,
                                  "reason": "Matched by folder name in caller-supplied directories; RIC records no archive, version or installation identifier, so these choices may describe an earlier installation."}}


def build(instance: Path, mods_dir: Path, ric_dir: Path, layout: str = "v4",
          merge: Path | None = None, replace: tuple[str, ...] = ()) -> dict:
    """Build a complete record in memory; unreadable inputs or conflicting replacements refuse the whole import."""
    require(layout in records.RIC_LAYOUTS, "RIC layout must be v3 or v4")
    instance, mods_dir, ric_dir = (p.resolve() for p in (instance, mods_dir, ric_dir))
    require((instance / "ModOrganizer.ini").is_file(), "the instance has no ModOrganizer.ini")
    require(mods_dir.is_dir(), "the named mods folder is unavailable")
    require(ric_dir.is_dir(), "the named RIC saves folder is unavailable")
    require(mods_dir != ric_dir, "the mods folder and RIC saves folder must differ")
    observed = {}
    _, instance_input = read_file(instance / "ModOrganizer.ini", observed)
    mod_names = directory_names(mods_dir, True)
    save_names = directory_names(ric_dir, False)
    keyed(mod_names, "the mods folder")
    saves = keyed(save_names, "the RIC saves folder")
    require(save_names, "the RIC saves folder contains no JSON files")
    candidates = {}
    for name in mod_names:
        candidates.setdefault(save_filename(name, layout).casefold(), []).append(name)

    doc = records.template("installer-choices")
    merge_evidence = None
    if merge is not None:
        merge = merge.resolve()
        raw, merge_evidence = read_file(merge, observed)
        doc = json_bytes(raw, merge)
        require(isinstance(doc, dict) and doc.get("kind") == "installer-choices",
                "the merge input is not an installer-choices record")
        try:
            problems = records.check(doc)
        except (TypeError, KeyError, AttributeError) as ex:
            raise Refusal("the merge input has malformed record fields") from ex
        require(not problems, "the merge input fails the record checker: " + "; ".join(problems))
        if "instance" in doc:
            require(isinstance(doc["instance"], str) and Path(doc["instance"]).resolve() == instance,
                    "the merge input belongs to a different instance")
        doc = copy.deepcopy(doc)
    existing = keyed(doc["mods"], "the existing record")
    replacements = {x.casefold() for x in replace}
    require(replacements <= set(existing), "--replace names a mod that is not in the existing record")
    doc["instance"] = str(instance)
    imported, unchanged, replaced, unmatched = [], [], [], []
    matched_mods = set()
    for key, filename in saves.items():
        matching = candidates.get(key, [])
        if not matching:
            unmatched.append({"file": filename, "reason": "no installed mod folder matches this RIC filename"})
            continue
        require(len(matching) == 1, f"RIC filename {filename} matches several mod folders: {', '.join(matching)}")
        name = matching[0]
        matched_mods.add(name)
        path = ric_dir / filename
        entry = read_choice_record(path, mods_dir / name, layout, observed)
        old_key = existing.get(name.casefold())
        if old_key is not None:
            old = doc["mods"][old_key]
            # Ignore extra user annotations when deciding whether the same observation was already imported.
            same = all(old.get(k) == v for k, v in entry.items())
            if same:
                unchanged.append(old_key)
                continue
            require(name.casefold() in replacements,
                    f"{name} already has a different record; review it and name it with --replace to import into the new output")
            replaced.append(old_key)
            del doc["mods"][old_key]
        doc["mods"][name] = entry
        imported.append(name)
    require(matched_mods, "no RIC save matched an installed mod folder")
    require(replacements <= {x.casefold() for x in matched_mods},
            "--replace names a mod with no matching RIC save")
    doc["ricImport"] = {
        "schemaVersion": 1, "producer": "skysteward.ricimport", "importedAt": dt.datetime.now(dt.timezone.utc).isoformat(),
        "layout": layout, "modsDirectory": str(mods_dir), "savesDirectory": str(ric_dir),
        "directoryAssociation": "caller-supplied", "instanceInput": instance_input, "mergeSource": merge_evidence,
        "importedMods": imported, "unchangedMods": unchanged, "replacedMods": replaced,
        "modsWithoutSave": [{"mod": name, "reason": "no matching RIC save; this does not establish whether the mod used a FOMOD installer"}
                            for name in mod_names if name not in matched_mods],
        "unmatchedSaves": unmatched,
        "coverage": "Only JSON saves in the named directory were considered; current installation choices and unvisited installer steps are not verified."}
    problems = records.check(doc)
    require(not problems, "the imported record fails validation: " + "; ".join(problems))
    # Refuse a recorder or installer changing any observed input during this operation.
    for path, state in observed.items():
        if state is None:
            require(not path.exists(), f"{path.name} appeared during import")
        else:
            require((digest(path.read_bytes()), path.stat().st_mtime_ns) == state,
                    f"{path.name} changed during import")
    require(directory_names(mods_dir, True) == mod_names and directory_names(ric_dir, False) == save_names,
            "the mod or RIC directory changed during import")
    return doc


def write_new(path: Path, doc: dict):
    """Publish the fully written JSON without replacing a file, even if another process creates it first."""
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, suffix=".tmp", delete=False) as f:
            temporary = Path(f.name)
            json.dump(doc, f, indent=2, ensure_ascii=False, allow_nan=False)
            f.write("\n")
            f.flush()
            os.fsync(f.fileno())
        os.link(temporary, path)
    finally:
        if temporary is not None:
            try:
                temporary.unlink(missing_ok=True)
            except OSError:
                pass  # Cleanup cannot turn a successfully published record into a reported refusal.


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="Import RIC saves into a new consolidated installer-choices record.")
    parser.add_argument("--instance", type=Path, required=True, help="target MO2 instance; must hold ModOrganizer.ini")
    parser.add_argument("--mods-dir", type=Path, required=True, help="that instance's installed mod folders")
    parser.add_argument("--ric-dir", type=Path, required=True, help="one game's saves_v4 (or saves_v3) directory, containing JSON files")
    parser.add_argument("--layout", choices=records.RIC_LAYOUTS, default="v4")
    parser.add_argument("--merge", type=Path, help="existing installer-choices record to preserve and extend")
    parser.add_argument("--replace", action="append", default=[], metavar="MOD", help="permit replacing this mod's differing record in the NEW output; repeatable")
    parser.add_argument("--out", type=Path, required=True, help="new JSON file; never overwrites")
    args = parser.parse_args(argv)
    try:
        output = args.out.resolve()
        require(not output.exists(), "the output already exists")
        require(output.suffix.lower() == ".json", "the output must be a JSON file")
        require(not any(output.is_relative_to(p.resolve()) for p in (args.mods_dir, args.ric_dir)),
                "the output must be outside the mods and RIC saves folders")
        doc = build(args.instance, args.mods_dir, args.ric_dir, args.layout, args.merge, tuple(args.replace))
        write_new(output, doc)
        info = doc["ricImport"]
        print(f"Wrote the new record: {len(info['importedMods'])} imported, {len(info['unchangedMods'])} unchanged, "
              f"{len(info['modsWithoutSave'])} mod folders without a save, {len(info['unmatchedSaves'])} unmatched saves; "
              "current installation matches remain unverified.")
        return 0
    except (OSError, ValueError, TypeError) as ex:
        print(f"REFUSED: RIC choices could not be imported ({' '.join(str(ex).split())}); check the named folders, saves and merge record, then retry with a new output file.", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
