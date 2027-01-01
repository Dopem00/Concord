#!/usr/bin/env python
# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# skysteward/installations.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: none.
"""Record one archive application, or report versions applied to each MO2 mod folder.

    python skysteward/installations.py record --instance DIR --mods-dir DIR --mod NAME
        --id ID --operation install|merge|replace --date YYYY-MM-DD --by user|assistant
        --archive FILE (--version VERSION --version-source TEXT | --version-unknown REASON)
        [--history OLD.json] [--ric-save FILE --choices-note TEXT] --out NEW.json
    python skysteward/installations.py state --history FILE [--out NEW.json]

Records completed operations supplied by the caller; never installs, downloads or changes a mod.
RIC parsing and new-file publication belong to ricimport; record validation and replay belong to records.
Version strings and Nexus identities are caller-supplied archive facts, never inferred from folder metadata.
"""
from __future__ import annotations

import argparse
import copy
import datetime as dt
import hashlib
import json
from pathlib import Path
import sys

if str(Path(__file__).resolve().parent.parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from skysteward import records, ricimport as ric


def file_digest(path: Path) -> str:
    """Archive files can be many GiB: never read one into memory as a JSON input."""
    result = hashlib.sha256()
    with path.open("rb") as stream:
        while chunk := stream.read(1024 * 1024):
            result.update(chunk)
    return result.hexdigest()


def observe_archive(path: Path, observed: dict) -> dict:
    before = path.stat()
    digest = file_digest(path)
    after = path.stat()
    ric.require((before.st_size, before.st_mtime_ns) == (after.st_size, after.st_mtime_ns),
                "the archive changed while it was hashed")
    observed[path] = (digest, after.st_mtime_ns)
    return {"file": path.name, "path": str(path), "sha256": digest}


def unchanged(observed: dict) -> None:
    for path, state in observed.items():
        if state is None:
            ric.require(not path.exists(), f"{path.name} appeared during recording")
        else:
            ric.require((file_digest(path), path.stat().st_mtime_ns) == state,
                        f"{path.name} changed during recording")


def load_history(path: Path, observed: dict) -> tuple[dict, dict]:
    raw, source = ric.read_file(path.resolve(), observed)
    doc = ric.json_bytes(raw, path)
    ric.require(isinstance(doc, dict) and doc.get("kind") == "installations", "history must be an installations record")
    ric.require(doc.get("schemaVersion") == records.INSTALLATIONS_SCHEMA,
                "history must use installations schema 2; preserve the legacy record and explicitly record known archive operations in a new ledger")
    problems = records.check(doc)
    ric.require(not problems, "history fails validation: " + "; ".join(problems))
    return doc, source


def choice_snapshot(args, instance: Path, mods_dir: Path, observed: dict, association: str = "caller-stated") -> dict:
    if args.ric_save is None and args.choices is None:
        ric.require(args.choices_note is None, "--choices-note needs --ric-save or --choices")
        return {"status": "not-applicable" if args.no_installer else "unknown",
                "reason": args.no_installer or args.choices_unknown or "No installer-choice evidence was supplied for this archive application."}
    ric.require(records.text(args.choices_note), "attaching choices requires --choices-note explaining their association with this archive application")
    if args.ric_save is not None:
        path = args.ric_save.resolve()
        names = ric.directory_names(mods_dir, True)
        matching = [n for n in names if ric.save_filename(n, args.ric_layout).casefold() == path.name.casefold()]
        ric.require(len(matching) == 1 and matching[0].casefold() == args.mod.casefold(),
                    "the RIC filename must match only the named mod folder under the chosen layout")
        choice_record = ric.read_choice_record(path, mods_dir / args.mod, args.ric_layout, observed)
        source = {k: choice_record["ricSource"][k] for k in ("path", "sha256", "modifiedAt")}
    else:
        path = args.choices.resolve()
        raw, source = ric.read_file(path, observed)
        doc = ric.json_bytes(raw, path)
        ric.require(isinstance(doc, dict) and doc.get("kind") == "installer-choices", "--choices must name an installer-choices record")
        problems = records.check(doc)
        ric.require(not problems, "choices fail validation: " + "; ".join(problems))
        ric.require("instance" not in doc or isinstance(doc["instance"], str) and Path(doc["instance"]).resolve() == instance,
                    "the choices record names a different instance")
        names = ric.keyed(doc["mods"], "the choices record")
        ric.require(args.mod.casefold() in names, "the choices record has no entry for this mod")
        choice_record = copy.deepcopy(doc["mods"][names[args.mod.casefold()]])
        ric.require(choice_record["provenance"] != "unknown", "the supplied choices are unknown; use --choices-unknown with a reason")
        if "ricSource" in choice_record:
            ric.require(Path(choice_record["installationMatch"]["modDirectory"]).resolve() == (mods_dir / args.mod).resolve(),
                        "the RIC choices belong to a different mod directory")
    return {"status": "available", "association": {"status": association, "reason": args.choices_note},
            "source": source, "record": choice_record}


def record(args, capture: dict | None = None) -> dict:
    """Build the extended ledger in memory. `capture` is the MO2 companion's {association, block}: the block is
    embedded in the event before validation, and the association says how the choices were tied to it."""
    instance, mods_dir = args.instance.resolve(), args.mods_dir.resolve()
    ric.require((instance / "ModOrganizer.ini").is_file(), "the instance has no ModOrganizer.ini")
    ric.require(records.mod_folder(args.mod) and (mods_dir / args.mod).is_dir(), "--mod must name an installed folder inside --mods-dir")
    ric.require(dt.date.fromisoformat(args.date).isoformat() == args.date, "--date must be YYYY-MM-DD")
    ric.require(records.text(args.id), "--id must name this archive application")
    observed = {}
    _, instance_source = ric.read_file(instance / "ModOrganizer.ini", observed)
    history_source = None
    doc = records.template("installations")
    if args.history:
        doc, history_source = load_history(args.history, observed)
        for key, expected in (("instance", instance), ("modsDirectory", mods_dir)):
            ric.require(doc.get(key) is None and not doc["installations"] or isinstance(doc.get(key), str) and Path(doc[key]).resolve() == expected,
                        f"the history names a different {key}")
    doc["instance"], doc["modsDirectory"] = str(instance), str(mods_dir)
    ric.require(all(row["id"] != args.id for row in doc["installations"]), "the event id already exists; keep it unchanged and use a new id")
    archive = observe_archive(args.archive.resolve(), observed)
    if args.version is not None:
        ric.require(records.text(args.version) and records.text(args.version_source), "a known --version needs --version-source describing its archive-specific source")
        archive.update(version=args.version, versionSource=args.version_source, versionUnknownReason=None)
    else:
        ric.require(records.text(args.version_unknown) and args.version_source is None, "an unknown version needs a reason and no --version-source")
        archive.update(version=None, versionSource=None, versionUnknownReason=args.version_unknown)
    identity = (args.nexus_game, args.nexus_mod, args.nexus_file)
    if any(v is not None for v in identity):
        ric.require(records.text(args.nexus_game) and type(args.nexus_mod) is int and args.nexus_mod > 0
                    and type(args.nexus_file) is int and args.nexus_file > 0 and args.nexus_unknown is None,
                    "Nexus identity needs --nexus-game, --nexus-mod and --nexus-file together, without --nexus-unknown")
        archive.update(nexus={"game": args.nexus_game, "modId": args.nexus_mod, "fileId": args.nexus_file}, nexusUnknownReason=None)
    else:
        archive.update(nexus=None, nexusUnknownReason=args.nexus_unknown or "Nexus identity was not supplied for this archive.")
    previous = next((r["id"] for r in reversed(doc["installations"]) if r["mod"].casefold() == args.mod.casefold()), None)
    event = {"id": args.id, "mod": args.mod, "date": args.date, "by": args.by,
             "recordedAt": dt.datetime.now(dt.timezone.utc).isoformat(), "operation": args.operation,
             "previousEventId": previous, "priorStateUnknown": args.prior_state_unknown, "archive": archive,
             "choices": choice_snapshot(args, instance, mods_dir, observed, (capture or {}).get("association") or "caller-stated"),
             "verification": [],
             "unverified": "The source archive was hashed; installed files and runtime behavior were not checked by this recorder.",
             "notTested": ["installed-file attribution", "in-game behavior"]}
    if capture is not None:
        event["capture"] = capture["block"]
    doc["installations"].append(event)
    doc["recordingSource"] = {"schemaVersion": 1, "producer": "skysteward.installations", "instanceInput": instance_source,
                              "historySource": history_source, "directoryAssociation": "caller-supplied"}
    problems = records.check(doc)
    ric.require(not problems, "the installation event fails validation: " + "; ".join(problems))
    unchanged(observed)
    return doc


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="Keep per-archive installation history, including MO2 Merge and Replace operations.")
    sub = parser.add_subparsers(dest="command", required=True)
    add = sub.add_parser("record", help="append a completed archive application to a new history file; never installs anything")
    add.add_argument("--instance", type=Path, required=True)
    add.add_argument("--mods-dir", type=Path, required=True)
    add.add_argument("--mod", required=True, help="destination mod folder name")
    add.add_argument("--id", required=True, help="unique id for this archive application")
    add.add_argument("--operation", required=True, choices=records.INSTALLATION_OPERATIONS)
    add.add_argument("--date", required=True, help="date of installation, YYYY-MM-DD")
    add.add_argument("--by", required=True, choices=("user", "assistant"))
    add.add_argument("--archive", type=Path, required=True, help="the source archive; hashed without extracting it")
    version = add.add_mutually_exclusive_group(required=True)
    version.add_argument("--version", help="this archive's version string, not the folder's displayed version")
    version.add_argument("--version-unknown", metavar="REASON")
    add.add_argument("--version-source", help="where this archive's version was established")
    add.add_argument("--nexus-game")
    add.add_argument("--nexus-mod", type=int)
    add.add_argument("--nexus-file", type=int)
    add.add_argument("--nexus-unknown", metavar="REASON")
    add.add_argument("--history", type=Path, help="previous schema-2 ledger to preserve and extend")
    add.add_argument("--prior-state-unknown", metavar="REASON", help="required for an initial merge into an unrecorded installation")
    choices = add.add_mutually_exclusive_group()
    choices.add_argument("--ric-save", type=Path, help="RIC's save for this mod; snapshot it after each archive installation")
    choices.add_argument("--choices", type=Path, help="consolidated installer-choices record containing this mod")
    choices.add_argument("--choices-unknown", metavar="REASON")
    choices.add_argument("--no-installer", metavar="REASON", help="record that this archive had no installer options")
    add.add_argument("--ric-layout", choices=records.RIC_LAYOUTS, default="v4")
    add.add_argument("--choices-note", help="why the supplied choices belong to this particular archive application")
    add.add_argument("--out", type=Path, required=True, help="new JSON history file; never overwrites")
    show = sub.add_parser("state", help="show archive versions retained by recorded operations; no claim about surviving files")
    show.add_argument("--history", type=Path, required=True)
    show.add_argument("--out", type=Path, help="new JSON result; otherwise prints JSON")
    args = parser.parse_args(argv)
    try:
        if args.out:
            output = args.out.resolve()
            ric.require(not output.exists() and output.suffix.lower() == ".json", "--out must be a new JSON file")
        if args.command == "record":
            ric.require(not output.is_relative_to(args.mods_dir.resolve()), "output must be outside the mods directory")
            if args.ric_save:
                ric.require(not output.is_relative_to(args.ric_save.resolve().parent), "output must be outside the RIC saves directory")
            doc = record(args)
        else:
            observed = {}
            history, source = load_history(args.history, observed)
            if args.out and history.get("modsDirectory"):
                ric.require(not output.is_relative_to(Path(history["modsDirectory"]).resolve()), "output must be outside the mods directory")
            doc = records.installation_projection(history)
            doc["historySource"] = source
            unchanged(observed)
        if args.out:
            ric.write_new(output, doc)
            print("Wrote the new installation history." if args.command == "record" else "Wrote the recorded installation state.")
        else:
            print(json.dumps(doc, indent=2, ensure_ascii=True, allow_nan=False))
        return 0
    except (OSError, ValueError, TypeError, KeyError) as ex:
        print(f"REFUSED: the installation record could not be produced ({' '.join(str(ex).split())}); check the supplied history, archive and event details, then retry with a new output file.", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
