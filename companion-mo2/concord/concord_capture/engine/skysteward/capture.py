#!/usr/bin/env python
# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# skysteward/capture.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: the Nexus page fetch removed (version lookup reads Concord's catalogue only); wording names Concord Capture.
# Reads the save format of Remember Installation Choices by miere
# (https://www.nexusmods.com/skyrimspecialedition/mods/140678); no RIC code is included.
"""Durable capture of Mod Organizer 2 installations into an instance's per-archive installation ledger.

    python skysteward/capture.py status  --records DIR [--json]
    python skysteward/capture.py answer  --records DIR --observation ID --fact operation --value install|merge|replace
    python skysteward/capture.py answer  --records DIR --observation ID --fact version (--value V [--source TEXT] | --unknown REASON)
    python skysteward/capture.py answer  --records DIR --observation ID --fact choices (--attach | --unknown REASON | --not-applicable REASON)
    python skysteward/capture.py retry   --records DIR --observation ID
    python skysteward/capture.py dismiss --records DIR --observation ID --reason TEXT
    python skysteward/capture.py process --records DIR
    python skysteward/capture.py adopt   --records DIR --history FILE
    python skysteward/capture.py latest  --records DIR
    python skysteward/capture.py gaps    --records DIR [--json]

The MO2 companion plugin (Concord Capture, companion-mo2/concord_capture) feeds a `Session` from MO2's callbacks; everything here is the
standard library only and runs without MO2. Observations are appended to a journal and fsynced before any expensive
work. Facts are resolved from that evidence; what cannot be established becomes a question for the user. Ledger
publication is serialized by a file lock and reuses installations.record, ricimport's RIC reader and records' checks.
The format is SkySteward's docs/MO2-CAPTURE.md. It makes no network request: a Nexus page is only read from
Concord's catalogue on disk (modnames.catalogue_dir), never asked for.
"""
from __future__ import annotations

import argparse
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import tempfile
import threading
import time
import uuid

if str(Path(__file__).resolve().parent.parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from skysteward import installations, modnames, records, ricimport as ric

SCHEMA = 1
PRODUCER = records.CAPTURE_PRODUCER
SUCCESS = "SUCCESS"
AUTO_RETRIES = 3
FOMOD_DIALOG = "FomodInstallerDialog"
# Dialogs MO2 2.5.2 shows during an installation that carry no installer choices (checked in its installer DLLs).
NO_CHOICE_DIALOGS = {"QueryOverwriteDialog", "SimpleInstallDialog", "MessageDialog", "FomodScreenshotDialog"}
NO_CHOICE_CLASSES = {"QMessageBox", "QInputDialog", "QProgressDialog", "QFileDialog"}
TERMINAL = ("recorded", "dismissed", "not-applied")
ENTRY_TYPES = {"started", "folder-snapshot", "archive-tree", "dialog", "dialog-watch-failed", "overwrite-choice", "ended",
               "mod-installed", "ric-checked", "answer", "processing-failed", "retry", "published", "dismissed",
               "interrupted", "note", "capture-enabled", "capture-disabled", "version-lookup"}
LEDGER_FILE = re.compile(r"^installations-(\d{6})\.json$")
CATALOGUE_GAME = ("skyrimspecialedition", 1704)   # the one game the Nexus catalogue (SkySteward's format, Concord's store) reads
# Nexus usually names a download <name>-<modId>-<version, dots as dashes>-<upload time>.<ext>. This is a habit of the
# site, not a documented contract, and users rename files: a version read this way is only ever offered as a suggestion.
NEXUS_ARCHIVE_NAME = re.compile(r"^.+?-(?P<mod>\d+)-(?P<version>\d[0-9A-Za-z]*(?:-[0-9A-Za-z]+)*?)-(?P<stamp>\d{9,11})\.(?:7z|zip|rar)$", re.I)


class Refusal(ValueError):
    pass


class Busy(RuntimeError):
    """Another process or thread holds the lock; nothing was changed."""


def require(ok, message):
    if not ok:
        raise Refusal(message)


def now_utc() -> str:
    return dt.datetime.now(dt.timezone.utc).isoformat()


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def same_path(a, b) -> bool:
    return os.path.normcase(str(Path(a).resolve())) == os.path.normcase(str(Path(b).resolve()))


def new_observation_id() -> str:
    return "mo2-" + dt.datetime.now(dt.timezone.utc).strftime("%Y%m%dT%H%M%S") + "-" + uuid.uuid4().hex[:8]


class FileLock:
    """An OS byte-range lock, released by the OS if the holder dies, so a crash never leaves a stale lock."""

    def __init__(self, path: Path, timeout: float = 30.0):
        self.path, self.timeout, self.fd = Path(path), timeout, None

    def __enter__(self):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self.fd = os.open(self.path, os.O_RDWR | os.O_CREAT, 0o644)
        deadline = time.monotonic() + self.timeout
        while True:
            try:
                self._lock(True)
                return self
            except OSError:
                if time.monotonic() >= deadline:
                    os.close(self.fd)
                    self.fd = None
                    raise Busy(f"{self.path.name} is held by another recorder")
                time.sleep(0.02)

    def _lock(self, on: bool):
        if os.name == "nt":
            import msvcrt
            os.lseek(self.fd, 0, os.SEEK_SET)
            msvcrt.locking(self.fd, msvcrt.LK_NBLCK if on else msvcrt.LK_UNLCK, 1)
        else:
            import fcntl
            fcntl.flock(self.fd, (fcntl.LOCK_EX | fcntl.LOCK_NB) if on else fcntl.LOCK_UN)

    def __exit__(self, *exc):
        try:
            self._lock(False)
        finally:
            os.close(self.fd)
            self.fd = None


def write_bytes_new(path: Path, data: bytes, mtime_ns: int | None = None) -> None:
    """Publish bytes as a new file without replacing anything (temporary file, fsync, hard link)."""
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(dir=path.parent, suffix=".tmp", delete=False) as f:
            temporary = Path(f.name)
            f.write(data)
            f.flush()
            os.fsync(f.fileno())
        os.link(temporary, path)
    finally:
        if temporary is not None:
            try:
                temporary.unlink(missing_ok=True)
            except OSError:
                pass
    if mtime_ns is not None:
        os.utime(path, ns=(mtime_ns, mtime_ns))


def replace_atomically(path: Path, doc: dict) -> None:
    """Only the pointer is ever replaced; history files are never overwritten."""
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, suffix=".tmp", delete=False) as f:
        temporary = Path(f.name)
        json.dump(doc, f, indent=2, ensure_ascii=False, allow_nan=False)
        f.write("\n")
        f.flush()
        os.fsync(f.fileno())
    os.replace(temporary, path)


def file_state(path: Path, with_hash: bool = True) -> dict:
    """{path, exists, size, mtimeNs, sha256}: enough to tell that a small file was rewritten, even with equal bytes."""
    try:
        before = path.stat()
        data = path.read_bytes() if with_hash else None
        after = path.stat()
    except FileNotFoundError:
        return {"path": str(path), "exists": False, "size": None, "mtimeNs": None, "sha256": None}
    require((before.st_size, before.st_mtime_ns) == (after.st_size, after.st_mtime_ns), f"{path.name} changed while it was read")
    return {"path": str(path), "exists": True, "size": after.st_size, "mtimeNs": after.st_mtime_ns,
            "sha256": sha256_bytes(data) if data is not None else None}


def folder_identities(mods_dir: Path) -> dict:
    """Every mod folder's file id. MO2's Replace deletes and recreates the folder, which gives it a new id."""
    result = {}
    with os.scandir(mods_dir) as entries:
        for entry in entries:
            if entry.is_dir(follow_symlinks=False):
                result[entry.name.casefold()] = {"name": entry.name, "ino": os.stat(entry.path, follow_symlinks=False).st_ino}
    return result


# ---------------------------------------------------------------- the store: journal, evidence, ledger

class Store:
    """One instance's capture folder. It belongs to the instance and lives outside the plugin folder."""

    def __init__(self, root: Path):
        self.root = Path(root).resolve()
        self.journal = self.root / "journal.jsonl"
        self.binding = self.root / "capture.json"
        self.evidence = self.root / "evidence"
        self.ledger_dir = self.root / "ledger"
        self.pointer = self.ledger_dir / "LATEST.json"
        self.journal_lock = self.root / "journal.lock"
        self.ledger_lock = self.root / "ledger.lock"

    # -- binding: one store, one instance
    def bind(self, instance: Path, mods_dir: Path) -> dict:
        instance, mods_dir = Path(instance).resolve(), Path(mods_dir).resolve()
        require(not self.root.is_relative_to(mods_dir), "the capture folder must be outside the mods folder")
        require(not self.root.is_relative_to(Path(__file__).resolve().parent.parent),
                "the capture folder must be outside the Concord Capture plugin folder; an instance's records belong to the instance")
        require((instance / "ModOrganizer.ini").is_file(), "the instance has no ModOrganizer.ini")
        with FileLock(self.journal_lock):
            if self.binding.exists():
                doc = ric.json_bytes(self.binding.read_bytes(), self.binding)
                require(isinstance(doc, dict) and doc.get("kind") == "mo2-capture-store", "capture.json is not a capture store binding")
                require(same_path(doc["instance"], instance) and same_path(doc["modsDirectory"], mods_dir),
                        "this capture folder belongs to a different MO2 instance or mods folder; choose another folder")
                return doc
            doc = {"schemaVersion": SCHEMA, "kind": "mo2-capture-store", "instance": str(instance),
                   "modsDirectory": str(mods_dir), "createdAt": now_utc(),
                   "$comment": "Concord Capture store (SkySteward's MO2 capture format, docs/MO2-CAPTURE.md). It belongs to the instance."}
            ric.write_new(self.binding, doc)
            return doc

    def bound(self) -> dict:
        require(self.binding.is_file(), "the capture folder has no capture.json; enable capture from the MO2 companion first")
        doc = ric.json_bytes(self.binding.read_bytes(), self.binding)
        require(isinstance(doc, dict) and doc.get("kind") == "mo2-capture-store" and text_all(doc, "instance", "modsDirectory"),
                "capture.json is not a capture store binding")
        return doc

    # -- journal
    def append(self, observation: str, kind: str, data: dict) -> dict:
        require(kind in ENTRY_TYPES, f"unknown journal entry type {kind}")
        entry = {"schemaVersion": SCHEMA, "entry": uuid.uuid4().hex, "observation": observation, "type": kind,
                 "at": now_utc(), "data": data}
        line = (json.dumps(entry, ensure_ascii=False, allow_nan=False, separators=(",", ":")) + "\n").encode("utf-8")
        with FileLock(self.journal_lock):
            self.root.mkdir(parents=True, exist_ok=True)
            with open(self.journal, "a+b") as f:
                if f.seek(0, os.SEEK_END):
                    f.seek(-1, os.SEEK_END)
                    if f.read(1) != b"\n":
                        f.write(b"\n")  # a torn line from a crash stays reported, and this entry starts cleanly
                f.write(line)
                f.flush()
                os.fsync(f.fileno())
        return entry

    def read(self) -> tuple[list, list]:
        try:
            data = self.journal.read_bytes()
        except FileNotFoundError:
            return [], []
        entries, problems = [], []
        for number, raw in enumerate(data.split(b"\n"), 1):
            if not raw.strip():
                continue
            try:
                entry = json.loads(raw.decode("utf-8"))
            except (ValueError, UnicodeError):
                problems.append(f"journal line {number} is unreadable (a write interrupted by a crash leaves one); it was skipped")
                continue
            if not (isinstance(entry, dict) and entry.get("schemaVersion") == SCHEMA and isinstance(entry.get("observation"), str)
                    and entry.get("type") in ENTRY_TYPES and isinstance(entry.get("data"), dict) and records.timestamp(entry.get("at"))):
                problems.append(f"journal line {number} is not a capture entry; it was skipped")
                continue
            entries.append(entry)
        return entries, problems

    def observations(self) -> tuple[list, list]:
        entries, problems = self.read()
        return fold(entries, problems), problems

    def find(self, observation: str) -> dict:
        found = [o for o in self.observations()[0] if o["id"] == observation]
        require(found, f"no observation {observation} in this capture folder")
        return found[0]

    # -- user actions
    def answer(self, observation: str, fact: str, answer: dict, via: str) -> dict:
        o = self.find(observation)
        require(o["status"] not in TERMINAL, f"{observation} is {o['status']}; its answers can no longer change the ledger")
        require(fact in ("operation", "version", "choices"), "answers are for operation, version or choices")
        if fact == "operation":
            require(set(answer) == {"value"} and answer["value"] in records.INSTALLATION_OPERATIONS, "the operation answer is install, merge or replace")
        elif fact == "version":
            require(set(answer) in ({"value", "source"}, {"unknown"}), "the version answer is a value with its source, or unknown with a reason")
            require(all(records.text(v) for v in answer.values()), "the version answer needs non-empty text")
        else:
            require(answer == {"attach": True} or (len(answer) == 1 and set(answer) <= {"unknown", "notApplicable"}
                                                   and records.text(next(iter(answer.values())))),
                    "the choices answer attaches the RIC capture, or says unknown or not applicable with a reason")
            if answer.get("attach"):
                require((o.get("ric") or {}).get("evidence") is not None, "there is no RIC capture from this installation to attach")
        return self.append(observation, "answer", {"fact": fact, "answer": answer, "by": "user", "via": via})

    def retry(self, observation: str, via: str) -> dict:
        o = self.find(observation)
        require(o["status"] == "failed", f"{observation} is {o['status']}, not failed")
        return self.append(observation, "retry", {"by": "user", "via": via})

    def dismiss(self, observation: str, reason: str, via: str) -> dict:
        o = self.find(observation)
        require(o["status"] not in TERMINAL, f"{observation} is already {o['status']}")
        require(records.text(reason), "dismissing needs a reason")
        return self.append(observation, "dismissed", {"reason": reason, "by": "user", "via": via})

    # -- ledger
    def ledger_files(self) -> dict:
        files = {}
        if self.ledger_dir.is_dir():
            for p in self.ledger_dir.iterdir():
                m = LEDGER_FILE.match(p.name)
                if m:
                    files[int(m.group(1))] = p
        return files

    def ledger_state(self, recover: bool = False) -> dict:
        """The authoritative latest ledger. A ledger file the pointer does not name is adopted only when it is the one
        successor a crash between publication and pointer update leaves; anything else is a reported conflict."""
        files = self.ledger_files()
        state = {"path": None, "sequence": 0, "sha256": None, "doc": None, "conflict": None, "recovered": None}
        if self.pointer.exists():
            pointer = ric.json_bytes(self.pointer.read_bytes(), self.pointer)
            path = self.ledger_dir / str(pointer.get("ledger"))
            seq = pointer.get("sequence")
            if not (isinstance(pointer, dict) and pointer.get("kind") == "installation-ledger-pointer" and files.get(seq) == path
                    and path.is_file() and sha256_bytes(path.read_bytes()) == pointer.get("sha256")):
                state["conflict"] = "ledger/LATEST.json does not match the ledger file it names; restore that file or review the ledger folder"
                return state
            raw = path.read_bytes()
            state.update(path=path, sequence=seq, sha256=sha256_bytes(raw), doc=ric.json_bytes(raw, path))
        newer = sorted(s for s in files if s > state["sequence"])
        if not newer:
            return state
        if recover and newer == [state["sequence"] + 1] and self._successor(files[newer[0]], state["sha256"]):
            path = files[newer[0]]
            raw = path.read_bytes()
            doc = ric.json_bytes(raw, path)
            self._write_pointer(path, newer[0], doc, state)
            state.update(path=path, sequence=newer[0], sha256=sha256_bytes(raw), doc=doc, recovered=path.name)
            return state
        state["conflict"] = ("ledger file(s) " + ", ".join(files[s].name for s in newer) + " are not named by LATEST.json"
                             " and do not extend it; move them out of the ledger folder or adopt them with capture.py adopt")
        return state

    def _successor(self, path: Path, previous_sha) -> bool:
        try:
            doc = ric.json_bytes(path.read_bytes(), path)
        except (OSError, Refusal):
            return False
        if not (isinstance(doc, dict) and doc.get("kind") == "installations" and doc.get("schemaVersion") == records.INSTALLATIONS_SCHEMA
                and not records.check(doc)):
            return False
        source = (doc.get("recordingSource") or {}).get("historySource")
        if previous_sha is None:
            return self._matches_binding(doc)
        return isinstance(source, dict) and source.get("sha256") == previous_sha

    def _matches_binding(self, doc) -> bool:
        try:
            binding = self.bound()
        except Refusal:
            return False
        return (not doc.get("installations") or same_path(doc["instance"], binding["instance"])
                and same_path(doc["modsDirectory"], binding["modsDirectory"]))

    def _write_pointer(self, path: Path, sequence: int, doc: dict, previous: dict) -> None:
        rows = doc.get("installations") or []
        replace_atomically(self.pointer, {
            "schemaVersion": SCHEMA, "kind": "installation-ledger-pointer", "ledger": path.name, "sequence": sequence,
            "sha256": sha256_bytes(path.read_bytes()), "eventCount": len(rows), "lastEventId": rows[-1]["id"] if rows else None,
            "previous": {"ledger": previous["path"].name, "sha256": previous["sha256"]} if previous.get("path") else None,
            "updatedAt": now_utc(),
            "$comment": "The authoritative latest installation ledger for this capture folder. Every earlier ledger file is kept."})

    def adopt(self, history: Path) -> Path:
        """Bring an existing or hand-recorded ledger into the chain: as the first ledger, or as the latest one's successor."""
        raw = Path(history).read_bytes()
        doc = ric.json_bytes(raw, Path(history))
        require(isinstance(doc, dict) and doc.get("kind") == "installations" and doc.get("schemaVersion") == records.INSTALLATIONS_SCHEMA,
                "only a schema-2 installations ledger can be adopted")
        problems = records.check(doc)
        require(not problems, "the ledger fails validation: " + "; ".join(problems))
        require(self._matches_binding(doc), "the ledger names a different instance or mods folder than this capture folder")
        with FileLock(self.ledger_lock):
            state = self.ledger_state(recover=True)
            require(state["conflict"] is None, state["conflict"] or "")
            if state["path"] is not None:
                source = (doc.get("recordingSource") or {}).get("historySource")
                require(isinstance(source, dict) and source.get("sha256") == state["sha256"],
                        f"the ledger does not extend the latest one ({state['path'].name}); record it with --history pointing at that file")
            sequence = state["sequence"] + 1
            path = self.ledger_dir / f"installations-{sequence:06d}.json"
            write_bytes_new(path, raw)
            self._write_pointer(path, sequence, doc, state)
            return path

    # -- processing
    def process(self, lock_timeout: float = 5.0) -> dict:
        """Publish every ready observation, each as a new ledger file, in installation order within each mod folder.
        An observation that is not ready holds the later ones into its folder; one whose folder is not known (an
        installation interrupted before MO2 named it) holds every later one. Stops at the first processing failure."""
        summary = {"published": [], "held": [], "failed": None, "conflict": None}
        with FileLock(self.ledger_lock, timeout=lock_timeout):
            state = self.ledger_state(recover=True)
            if state["conflict"]:
                summary["conflict"] = state["conflict"]
                return summary
            binding = self.bound()
            held_all, held = None, {}
            for o in self.observations()[0]:
                if o["status"] in TERMINAL:
                    continue
                ids = {row["id"] for row in (state["doc"] or {}).get("installations", [])}
                if o["id"] in ids:  # published before a crash that lost the journal entry
                    self.append(o["id"], "published", {"ledger": state["path"].name, "sha256": state["sha256"],
                                                       "sequence": state["sequence"], "eventId": o["id"], "recovered": True})
                    continue
                key = folder_key(o)
                behind = held_all or (held.get(key) if key else None)
                eligible = o["status"] == "ready" or o["status"] == "failed" and o["attemptsSinceRetry"] < AUTO_RETRIES
                if behind or not eligible:
                    summary["held"].append({"observation": o["id"], "status": o["status"], "folder": (o["ended"] or {}).get("mod"),
                                            "behind": behind})
                    if key is None:
                        held_all = held_all or o["id"]
                    else:
                        held.setdefault(key, o["id"])
                    continue
                sequence = state["sequence"] + 1
                out = self.ledger_dir / f"installations-{sequence:06d}.json"
                try:
                    doc = build_event(o, binding, state, out)
                    ric.write_new(out, doc)
                    self._write_pointer(out, sequence, doc, state)
                except (OSError, ValueError, TypeError, KeyError) as ex:
                    # A file published before the pointer moved is never removed: the next pass adopts it as the successor.
                    self.append(o["id"], "processing-failed", {"error": " ".join(str(ex).split()), "attempt": o["attemptsSinceRetry"] + 1})
                    summary["failed"] = {"observation": o["id"], "error": " ".join(str(ex).split())}
                    break
                raw = out.read_bytes()
                state.update(path=out, sequence=sequence, sha256=sha256_bytes(raw), doc=doc)
                self.append(o["id"], "published", {"ledger": out.name, "sha256": state["sha256"], "sequence": sequence, "eventId": o["id"]})
                summary["published"].append(o["id"])
        return summary

    def status(self) -> dict:
        observations, problems = self.observations()
        state = self.ledger_state(recover=False)
        counts = {}
        for o in observations:
            counts[o["status"]] = counts.get(o["status"], 0) + 1
        latest = None
        if state["path"] is not None:
            rows = state["doc"].get("installations", [])
            latest = {"path": str(state["path"]), "sequence": state["sequence"], "sha256": state["sha256"], "eventCount": len(rows)}
        binding = None
        if self.binding.is_file():
            try:
                binding = self.bound()
            except Refusal as ex:
                problems = problems + [str(ex)]
        return {"schemaVersion": SCHEMA, "kind": "mo2-capture-status", "records": str(self.root),
                "instance": binding and binding["instance"], "modsDirectory": binding and binding["modsDirectory"],
                "latestLedger": latest, "ledgerConflict": state["conflict"], "journalProblems": problems, "counts": counts,
                "observations": [summarize(o) for o in observations]}


def text_all(doc: dict, *keys) -> bool:
    return all(records.text(doc.get(k)) for k in keys)


# ---------------------------------------------------------------- folding the journal into observations

def fold(entries: list, problems: list | None = None) -> list:
    """Replay the journal. First-wins for one-time facts, so a repeated callback changes nothing."""
    problems = problems if problems is not None else []
    obs, order = {}, []
    for e in entries:
        oid, kind, data = e["observation"], e["type"], e["data"]
        if kind in ("capture-enabled", "capture-disabled") or kind == "note" and oid == "":
            continue
        if kind == "started":
            if oid in obs:
                obs[oid]["duplicates"].append("started")
                continue
            obs[oid] = {"id": oid, "started": dict(data, at=e["at"]), "folderSnapshot": None, "trees": [], "dialogs": [],
                        "watchFailures": [], "overwrite": [], "ended": None, "modInstalled": [], "ric": None, "versionLookup": None, "answers": [],
                        "failures": [], "attemptsSinceRetry": 0, "published": None, "dismissed": None, "interrupted": None,
                        "notes": [], "duplicates": []}
            order.append(oid)
            continue
        o = obs.get(oid)
        if o is None:
            problems.append(f"journal entry {e['entry']} names observation {oid}, which has no start; it was ignored")
            continue
        if kind == "folder-snapshot":
            o["folderSnapshot"] = o["folderSnapshot"] or data
        elif kind == "archive-tree":
            o["trees"].append(data)
        elif kind == "dialog":
            o["dialogs"].append(data)
        elif kind == "dialog-watch-failed":
            o["watchFailures"].append(data)
        elif kind == "overwrite-choice":
            o["overwrite"].append(data)
        elif kind in ("ended", "ric-checked", "version-lookup", "published", "dismissed", "interrupted"):
            key = {"ended": "ended", "ric-checked": "ric", "version-lookup": "versionLookup", "published": "published",
                   "dismissed": "dismissed", "interrupted": "interrupted"}[kind]
            if o[key] is None:
                o[key] = dict(data, at=e["at"])
            else:
                o["duplicates"].append(kind)
        elif kind == "mod-installed":
            o["modInstalled"].append(data)
        elif kind == "answer":
            o["answers"].append(dict(data, answeredAt=e["at"]))
        elif kind == "processing-failed":
            o["failures"].append(dict(data, at=e["at"]))
            o["attemptsSinceRetry"] += 1
        elif kind == "retry":
            o["attemptsSinceRetry"] = 0
        elif kind == "note":
            o["notes"].append(data.get("text", ""))
    result = [obs[k] for k in order]
    stale_from = None  # an earlier FOMOD run whose RIC save was never seen written may leave RIC holding stale choices
    blocked_all, blocked = None, {}   # as Store.process holds them: per mod folder, or everything behind an unknown folder
    for number, o in enumerate(result, start=1):
        o["installationOrder"] = number
        o["ricStaleRiskFrom"] = stale_from
        o["facts"], o["questions"] = resolve(o) if captured(o) else ({}, [])
        o["status"] = status_of(o)
        key = folder_key(o)
        o["blockedBy"] = (blocked_all or (blocked.get(key) if key else None)) if o["status"] not in TERMINAL else None
        if o["status"] not in TERMINAL and o["status"] != "ready":
            if key is None:
                blocked_all = blocked_all or o["id"]
            else:
                blocked.setdefault(key, o["id"])
        # RIC resets its pending save when it attaches to a new FOMOD dialog and writes it on mod-installed. A FOMOD
        # installation that succeeded but whose save was never written means RIC missed something; until RIC is seen
        # writing again, a later save could hold that run's choices.
        fomod = any(d.get("objectName") == FOMOD_DIALOG for d in o["dialogs"])
        if o["ric"] and o["ric"].get("changed"):
            stale_from = None
        elif fomod and o["ric"] is not None and (o["started"].get("ric") or {}).get("available"):
            stale_from = o["id"]
    return result


def status_of(o: dict) -> str:
    if o["published"]:
        return "recorded"
    if o["dismissed"]:
        return "dismissed"
    if o["ended"] is None:
        return "interrupted" if o["interrupted"] else "installing"
    if o["ended"].get("result") != SUCCESS:
        return "not-applied"
    if not captured(o):
        return "capturing"
    if o["questions"]:
        return "needs-details"
    if o["failures"] and o["attemptsSinceRetry"]:
        return "failed"
    return "ready"


def captured(o: dict) -> bool:
    """A successful installation whose after-the-fact checks (RIC's save, the version lookup) are both journalled."""
    return bool(o["ended"] and o["ended"].get("result") == SUCCESS and o["ric"] is not None and o["versionLookup"] is not None)


def folder_key(o: dict) -> str | None:
    """The mod folder an observation applies to, case-folded as Windows compares it; None while MO2 has not named it."""
    mod = (o["ended"] or {}).get("mod")
    return mod.casefold() if isinstance(mod, str) and mod else None


def latest_answer(o: dict, fact: str):
    found = [a for a in o["answers"] if a.get("fact") == fact]
    return found[-1]["answer"] if found else None


def resolve(o: dict) -> tuple[dict, list]:
    """Turn one installation's evidence into the ledger's facts, or questions where the evidence does not settle them."""
    facts, questions = {}, []
    for name, fn in (("operation", resolve_operation), ("version", resolve_version), ("nexus", resolve_nexus), ("choices", resolve_choices)):
        fact, question = fn(o)
        answer = latest_answer(o, name) if name != "nexus" else None
        if answer is not None:
            fact = apply_answer(name, fact, answer)
        elif question:
            questions.append(dict(question, fact=name))
        facts[name] = fact
    return facts, questions


def apply_answer(name: str, observed: dict, answer: dict) -> dict:
    """The user's answer replaces the value; the observation it corrects is kept beside it."""
    kept = {k: v for k, v in observed.items() if k != "basis"}
    if name == "operation":
        return {"basis": "user-confirmed", "value": answer["value"], "observed": kept}
    if name == "version":
        if "unknown" in answer:
            return {"basis": "unknown", "value": None, "unknownReason": answer["unknown"], "observed": kept}
        return {"basis": "user-confirmed", "value": answer["value"], "source": answer["source"], "observed": kept}
    if answer.get("attach"):
        return {"basis": "user-confirmed", "status": "available", "observed": kept}
    if "unknown" in answer:
        return {"basis": "unknown", "status": "unknown", "reason": answer["unknown"], "observed": kept}
    return {"basis": "not-applicable", "status": "not-applicable", "reason": answer["notApplicable"], "observed": kept}


def watch_active(o: dict) -> bool:
    return (o["started"].get("dialogWatch") or {}).get("status") == "active" and not o["watchFailures"]


def resolve_operation(o: dict):
    ended = o["ended"]
    before, after = ended.get("folderBefore") or {}, ended.get("folderAfter") or {}
    clicks = [c for c in o["overwrite"] if c.get("action") in ("merge", "replace", "rename")]
    watching = watch_active(o)
    evidence = []
    folder = None
    if before.get("status") == "complete" and after.get("exists"):
        first_click = min(c["monotonicNs"] for c in clicks) if clicks else None
        if first_click is not None and before["completedMonotonicNs"] >= first_click:  # a tie does not show the order
            evidence.append("The folder snapshot finished after the overwrite choice, so it cannot show the folder's earlier state.")
        elif first_click is None and not watching:
            evidence.append("Dialogs were not observed, so the folder snapshot cannot be shown to predate a Replace.")
        else:
            folder = "new" if not before["existed"] else ("same" if before["ino"] == after["ino"] else "recreated")
            evidence.append({"new": "The mod folder did not exist when the installation began.",
                             "same": "The mod folder existed before and kept its file id, so it was not deleted and recreated.",
                             "recreated": "The mod folder existed before and has a new file id: MO2 deleted and recreated it."}[folder])
    else:
        evidence.append("The mod folder's earlier state was not captured (" + (before.get("reason") or before.get("status") or "no snapshot") + ").")
    dialog = None
    if watching and clicks:
        dialog = {"merge": "merge", "replace": "replace", "rename": "install"}[clicks[-1]["action"]]
        evidence.append(f"The user chose {clicks[-1]['action'].capitalize()} in MO2's overwrite dialog.")
    elif watching and folder in ("same", "recreated"):
        evidence.append("MO2's overwrite dialog was expected for an existing folder but was not observed.")
    elif not watching:
        evidence.append("MO2's dialogs were not observed for this installation.")
    by_folder = {"new": "install", "same": "merge", "recreated": "replace"}.get(folder)
    if by_folder and dialog and by_folder != dialog:
        return {"basis": None, "value": None, "evidence": evidence}, {
            "why": f"The overwrite dialog says {dialog} but the folder's identity says {by_folder}.", "options": list(records.INSTALLATION_OPERATIONS)}
    value = by_folder or dialog
    if value is None:
        return {"basis": None, "value": None, "evidence": evidence}, {
            "why": "Whether this installation created, merged into or replaced the folder was not established.", "options": list(records.INSTALLATION_OPERATIONS)}
    return {"basis": "observed", "value": value, "evidence": evidence}, None


def name_hint(archive: str, mod_id) -> str | None:
    """A version read from a Nexus-style archive name whose mod id matches the download's, for a suggestion only."""
    m = NEXUS_ARCHIVE_NAME.match(Path(archive or "").name)
    if not m or (mod_id and str(mod_id) != m.group("mod")):
        return None
    return m.group("version").replace("-", ".")


def resolve_version(o: dict):
    meta = o["started"].get("downloadMeta") or {}
    name = Path(meta.get("path") or "the download's .meta file").name
    values = meta.get("values") or {}
    version, newest = str(values.get("version") or "").strip(), str(values.get("newestVersion") or "").strip()
    lookup = o["versionLookup"] or {}
    evidence = [f"{name}: version '{version}', newestVersion '{newest}'." if meta.get("present")
                else "MO2 has no download metadata for this archive."]
    if records.text(lookup.get("summary")):
        evidence.append(lookup["summary"])
    if lookup.get("status") == "found":
        return {"basis": "observed", "value": lookup["version"], "evidence": evidence,
                "source": f"Nexus file record (mod {lookup['modId']}, file {lookup['fileId']}) in Concord's Nexus catalogue, "
                          f"page read {lookup['page'].get('readDate') or 'at an unrecorded time'}"}, None
    if lookup.get("status") == "no-version":
        return {"basis": "unknown", "value": None, "evidence": evidence,
                "unknownReason": f"Nexus lists file {lookup['fileId']} with no version of its own, so MO2's '{version}' is the "
                                 "mod page's version, not this archive's."}, None
    hint = name_hint(o["started"].get("archive"), values.get("modID"))
    hinted = (" The suggestion is read from the archive's name, which Nexus usually builds as name-modId-version-time; "
              "check it against the file on Nexus.") if hint else ""
    if not meta.get("present"):
        return {"basis": None, "value": None, "evidence": evidence}, {
            "why": "MO2 has no download metadata for this archive, so its version is not known." + hinted, "suggestion": hint}
    if not version or version.strip("0.") == "":
        return {"basis": None, "value": None, "evidence": evidence}, {
            "why": "MO2's download metadata gives no version for this archive." + hinted, "suggestion": hint}
    if newest and version == newest:
        return {"basis": None, "value": None, "evidence": evidence}, {
            "why": "MO2 stores the mod page's version when a file's own version is missing, here they are equal, and the "
                   "Nexus file record could not settle it; confirm the archive's own version." + hinted,
            "suggestion": hint or version}
    return {"basis": "observed", "value": version, "evidence": evidence,
            "source": f"MO2 download metadata ({name}, key 'version'): the downloaded file's Nexus version as MO2 normalized it"}, None


def nexus_ids(meta: dict) -> tuple[str | None, int, int]:
    values = meta.get("values") or {}
    try:
        mod_id, file_id = int(values.get("modID") or 0), int(values.get("fileID") or 0)
    except (TypeError, ValueError):
        mod_id = file_id = 0
    # MO2 reads a missing repository as Nexus (downloadmanager.cpp), and Wabbajack's .meta files have none.
    if not (meta.get("present") and str(values.get("repository") or "Nexus") == "Nexus" and records.text(meta.get("gameNexusName"))):
        return None, 0, 0
    return meta["gameNexusName"], mod_id, file_id


def version_lookup(started: dict, store: Path | None) -> dict:
    """Find the archive's own version in the Nexus file record Concord's catalogue holds (SkySteward's
    docs/NEXUS-CATALOG.md format).

    Reads the stored page only. Concord Capture never asks Nexus (SkySteward's companion could, once, through its
    nexuscatalog program): when the stored page does not settle the version and MO2's metadata is ambiguous, the
    summary says how Concord's catalogue can read the page, behind Concord's Internet switch, and the question stays
    with the user. "fetchAllowed" stays in the result, always false, so the journal keeps SkySteward's shape."""
    meta = started.get("downloadMeta") or {}
    game, mod_id, file_id = nexus_ids(meta)
    if not game or mod_id <= 0 or file_id <= 0:
        return {"status": "not-applicable", "summary": "The download is not identified as a Nexus file, so its Nexus record was not looked up."}
    if game.casefold() != CATALOGUE_GAME[0]:
        return {"status": "not-applicable", "summary": f"The Nexus catalogue holds Skyrim Special Edition pages only, not '{game}'."}
    store = Path(store) if store else modnames.catalogue_dir()
    base = {"modId": mod_id, "fileId": file_id, "store": str(store), "fetchAllowed": False, "fetch": None}

    def read() -> dict:
        doc, ref = modnames.page_snapshot(store, mod_id)
        if doc is None:
            return dict(base, status="page-not-held", page=None,
                        summary=f"Concord's Nexus catalogue does not hold mod {mod_id}'s page.")
        if doc.get("gameId") != CATALOGUE_GAME[1] or doc.get("modId") != mod_id:
            return dict(base, status="unavailable", page=ref, summary=f"The catalogue's page for mod {mod_id} is not that Skyrim Special Edition page.")
        row = next((f for f in doc.get("files") or [] if isinstance(f, dict) and f.get("fileId") == file_id), None)
        when = ref.get("readDate") or "at an unrecorded time"
        if row is None:
            return dict(base, status="file-not-on-page", page=ref,
                        summary=f"The catalogue's page for mod {mod_id}, read {when}, does not list file {file_id}.")
        own = str(row.get("version") or "").strip()
        label = f"file {file_id} '{row.get('name') or '?'}'"
        if not own:
            return dict(base, status="no-version", page=ref, fileName=row.get("name"),
                        summary=f"The catalogue's page for mod {mod_id}, read {when}, lists {label} with no version.")
        return dict(base, status="found", version=own, page=ref, fileName=row.get("name"),
                    summary=f"The catalogue's page for mod {mod_id}, read {when}, lists {label} with version '{own}'.")

    result = read()
    values = meta.get("values") or {}
    version, newest = str(values.get("version") or "").strip(), str(values.get("newestVersion") or "").strip()
    ambiguous = not version or version.strip("0.") == "" or (newest and version == newest)
    if result["status"] in ("page-not-held", "file-not-on-page") and ambiguous:
        result["summary"] += (" Concord Capture never asks Nexus itself; with Concord's Internet switch on, Concord's catalogue "
                              f"can read mod {mod_id}'s page, and 'concord installs show' then names the file's version for your answer.")
    return result


def resolve_nexus(o: dict):
    meta = o["started"].get("downloadMeta") or {}
    values = meta.get("values") or {}
    game, mod_id, file_id = nexus_ids(meta)
    if game and mod_id > 0 and file_id > 0:
        return {"basis": "observed", "value": {"game": game, "modId": mod_id, "fileId": file_id},
                "evidence": [f"MO2 download metadata: modID {mod_id}, fileID {file_id}, game '{values.get('gameName')}' (Nexus name '{game}')."]}, None
    reason = ("MO2 has no download metadata for this archive." if not meta.get("present") else
              "MO2's download metadata does not identify a Nexus game, mod and file for this archive.")
    return {"basis": "unknown", "value": None, "unknownReason": reason, "evidence": [reason]}, None


def resolve_choices(o: dict):
    ric_check, ric_status = o["ric"], o["started"].get("ric") or {}
    names = [d.get("objectName") or "" for d in o["dialogs"]]
    fomod = FOMOD_DIALOG in names
    others = sorted({d.get("objectName") or d.get("className") or "unnamed dialog" for d in o["dialogs"]
                     if (d.get("objectName") or "") not in NO_CHOICE_DIALOGS | {FOMOD_DIALOG} and d.get("className") not in NO_CHOICE_CLASSES})
    watching = watch_active(o)
    configs = [p for t in o["trees"] for p in t.get("fomodConfigs", [])]
    evidence = []
    if not ric_status.get("available"):
        evidence.append("Remember Installation Choices was not available: " + (ric_status.get("reason") or "not detected") + ".")
    if watching:
        evidence.append("Installer dialogs seen: " + (", ".join(sorted(set(n for n in names if n))) or "none") + ".")
    if o["trees"]:
        evidence.append(f"Archive tree(s) seen: {len(o['trees'])}; FOMOD configuration: " + (", ".join(configs) or "none") + ".")
    if ric_check.get("changed"):
        evidence.append(f"RIC rewrote its save for this folder after the installation succeeded ({ric_check.get('trigger')}).")
        doubts = []
        if not watching:
            doubts.append("installer dialogs were not observed")
        elif not fomod:
            doubts.append("no FOMOD installer dialog was observed for this installation")
        if o.get("ricStaleRiskFrom"):
            doubts.append(f"an earlier FOMOD run ({o['ricStaleRiskFrom']}) never had its RIC save written, so RIC may have held its choices")
        if ric_check.get("otherStarts"):
            doubts.append("another installation started before the save was checked")
        if ric_check.get("trigger") == "recovery":
            doubts.append("the save was only checked after MO2 restarted")
        if ric_check.get("evidence") is None:
            doubts.append("the save could not be copied as evidence")
        if not doubts:
            return {"basis": "observed", "status": "available", "evidence": evidence,
                    "association": "Concord Capture (SkySteward's MO2 companion) observed MO2's FOMOD installer during this installation and saw "
                                   "Remember Installation Choices write this save after it succeeded, before any other installation began."}, None
        evidence.append("Not attached automatically: " + "; ".join(doubts) + ".")
        options = ["attach", "unknown", "not-applicable"] if ric_check.get("evidence") else ["unknown", "not-applicable"]
        return {"basis": None, "status": None, "evidence": evidence}, {
            "why": "RIC wrote a save during this installation, but " + "; ".join(doubts) + ".", "options": options}
    if fomod:
        reason = "MO2 showed its FOMOD installer, but Remember Installation Choices did not save choices during this installation."
    elif others:
        reason = "MO2 showed " + ", ".join(others) + ", whose choices Remember Installation Choices does not capture."
    elif not watching:
        reason = "Installer dialogs were not observed for this installation."
    elif o["trees"] and not configs:
        return {"basis": "not-applicable", "status": "not-applicable", "evidence": evidence,
                "reason": "No installer dialog appeared during this installation, and the archive contains no FOMOD configuration."}, None
    else:
        reason = "No installer dialog was observed, but the archive's contents were not seen" + (" or include a FOMOD configuration" if configs else "") + "."
    return {"basis": "unknown", "status": "unknown", "reason": reason, "evidence": evidence + [reason]}, None


def summarize(o: dict) -> dict:
    started, ended = o["started"], o["ended"] or {}
    return {"id": o["id"], "installationOrder": o["installationOrder"], "status": o["status"], "archive": started.get("archive"), "mod": ended.get("mod"),
            "startedAt": started.get("at"), "endedAt": ended.get("at"), "result": ended.get("result"),
            "facts": o["facts"], "questions": o["questions"], "blockedBy": o["blockedBy"],
            "lastError": o["failures"][-1]["error"] if o["failures"] and o["attemptsSinceRetry"] else None,
            "attemptsSinceRetry": o["attemptsSinceRetry"], "autoRetries": AUTO_RETRIES,
            "published": o["published"] and {k: o["published"][k] for k in ("ledger", "sequence")},
            "dismissed": o["dismissed"] and o["dismissed"].get("reason"), "notes": o["notes"]}


# ---------------------------------------------------------------- building the ledger event

def build_event(o: dict, binding: dict, state: dict, out: Path) -> dict:
    facts, started, ended = o["facts"], o["started"], o["ended"]
    mod = ended["mod"]
    rows = (state["doc"] or {}).get("installations", [])
    prior = next((r for r in reversed(rows) if r["mod"].casefold() == mod.casefold()), None)
    physical = facts["operation"]["value"]
    operation, note, prior_unknown = physical, None, None
    if physical == "install" and prior is not None:
        operation = "replace"
        note = ("The folder did not exist when this installation began although the ledger records earlier archive applications "
                "to it, so the earlier composition is gone; this is recorded as a replacement.")
    elif physical == "merge" and prior is None:
        prior_unknown = "The folder existed before Concord Capture (SkySteward's MO2 companion) recorded any archive application into it."
    version, nexus, choices = facts["version"], facts["nexus"], facts["choices"]
    archive = Path(started["archive"])
    ns = argparse.Namespace(
        instance=Path(binding["instance"]), mods_dir=Path(binding["modsDirectory"]), mod=mod, id=o["id"], operation=operation,
        date=ended["localDate"], by="user", archive=archive,
        version=version["value"] if version["basis"] != "unknown" else None,
        version_source=version.get("source") if version["basis"] != "unknown" else None,
        version_unknown=version.get("unknownReason") if version["basis"] == "unknown" else None,
        nexus_game=None, nexus_mod=None, nexus_file=None, nexus_unknown=None,
        history=state["path"], prior_state_unknown=prior_unknown,
        ric_save=None, choices=None, choices_unknown=None, no_installer=None, ric_layout="v4", choices_note=None, out=out)
    if nexus["basis"] == "observed":
        ns.nexus_game, ns.nexus_mod, ns.nexus_file = nexus["value"]["game"], nexus["value"]["modId"], nexus["value"]["fileId"]
    else:
        ns.nexus_unknown = nexus["unknownReason"]
    association = None
    if choices["status"] == "available":
        evidence = o["ric"]["evidence"]
        require(evidence is not None, "the RIC capture to attach is missing from the journal")
        ns.ric_save = Path(evidence["path"])
        require(ns.ric_save.is_file() and sha256_bytes(ns.ric_save.read_bytes()) == evidence["sha256"],
                f"the copied RIC save {ns.ric_save.name} is missing or changed in the evidence folder")
        if choices["basis"] == "observed":
            association, ns.choices_note = "ric-save-written-during-installation", choices["association"]
        else:
            association = "user-confirmed"
            ns.choices_note = "The user confirmed in Concord Capture (SkySteward's MO2 companion) that this RIC save, written during this installation, holds its choices."
    elif choices["status"] == "unknown":
        ns.choices_unknown = choices["reason"]
    else:
        ns.no_installer = choices["reason"]
    block = {"schemaVersion": 1, "producer": PRODUCER, "observationId": o["id"], "installationOrder": o["installationOrder"],
             "mo2Version": started.get("mo2Version") or "unknown",
             "companionVersion": started.get("companionVersion") or "unknown", "installationStartedAt": started["at"],
             "installationEndedAt": ended["at"], "journal": "journal.jsonl",
             "facts": {name: capture_fact(name, facts[name]) for name in ("operation", "version", "nexus", "choices")},
             "answers": [{"fact": a["fact"], "answer": a["answer"], "answeredAt": a["answeredAt"], "by": "user"} for a in o["answers"]]}
    block["facts"]["operation"]["ledgerNote"] = note
    if prior_unknown:
        block["facts"]["operation"]["evidence"].append(prior_unknown)
    return installations.record(ns, capture={"association": association, "block": block})


def capture_fact(name: str, fact: dict) -> dict:
    observed = fact.get("observed")
    evidence = list((observed or fact).get("evidence") or [])
    result = {"basis": fact["basis"], "evidence": [e for e in evidence if records.text(e)]}
    if name == "operation":
        result["value"] = fact["value"]
    if observed is not None:
        result["observedValue"] = observed.get("value") if name != "choices" else observed.get("status")
    return result


# ---------------------------------------------------------------- the live session the MO2 plugin drives

class Session:
    """Turns MO2's callbacks into journal entries. Every method is cheap (a few stats and one small file read at most);
    the folder snapshot runs on the caller's thread, which the plugin makes a worker thread."""

    def __init__(self, store: Store, *, instance: Path, mods_dir: Path, ric_dir: Path | None, ric_status: dict,
                 mo2_version: str, companion_version: str, dialog_watch: dict,
                 catalogue_store: Path | None = None):
        self.store, self.instance, self.mods_dir = store, Path(instance), Path(mods_dir)
        self.catalogue = {"store": catalogue_store}
        self.ric_dir, self.ric_status = (Path(ric_dir) if ric_dir else None), ric_status
        self.mo2_version, self.companion_version, self.dialog_watch = mo2_version, companion_version, dialog_watch
        self.lock = threading.RLock()
        self.active = None
        self.snapshots = {}      # observation -> {"status", "map", "completedMonotonicNs"}
        self.awaiting = {}       # observation -> {"mod", "ricBefore"}
        self.order = []

    def begin(self, archive: str, reinstallation: bool, current_mod: str | None, meta_path: str | None,
              meta_values: dict | None, game_nexus_name: str | None) -> str:
        with self.lock:
            for pending in list(self.awaiting):
                self._check_ric(pending, "next-installation")
            if self.active is not None:
                self.store.append(self.active, "note", {"text": "Another installation started before this one reported its end."})
                self.store.append(self.active, "interrupted", {"reason": "MO2 started another installation without ending this one."})
            oid = new_observation_id()
            meta = {"present": False, "path": meta_path, "values": None, "sha256": None, "gameNexusName": game_nexus_name}
            if meta_path and Path(meta_path).is_file():
                meta.update(present=True, values=meta_values or {})
                try:
                    meta["sha256"] = file_state(Path(meta_path))["sha256"]
                except (OSError, Refusal) as ex:
                    meta["error"] = " ".join(str(ex).split())
            self.store.append(oid, "started", {
                "archive": archive, "reinstallation": bool(reinstallation), "currentMod": current_mod,
                "instance": str(self.instance), "modsDirectory": str(self.mods_dir),
                "ricDirectory": str(self.ric_dir) if self.ric_dir else None, "ric": self.ric_status, "downloadMeta": meta,
                "mo2Version": self.mo2_version, "companionVersion": self.companion_version, "dialogWatch": self.dialog_watch,
                "monotonicNs": time.perf_counter_ns()})
            self.active = oid
            self.order.append(oid)
            self.snapshots[oid] = {"status": "running"}
            return oid

    def snapshot_folders(self, oid: str) -> None:
        """Run off the UI thread. The result is used only if it finished before any overwrite choice."""
        try:
            identities = folder_identities(self.mods_dir)
            done = time.perf_counter_ns()
            data = json.dumps(identities, ensure_ascii=False, sort_keys=True).encode("utf-8")
            path = self.store.evidence / oid / "folders-before.json"
            write_bytes_new(path, data)
            snapshot = {"status": "complete", "map": identities, "completedMonotonicNs": done}
            entry = {"status": "complete", "count": len(identities), "completedMonotonicNs": done,
                     "evidence": {"path": str(path), "sha256": sha256_bytes(data)}}
        except (OSError, ValueError) as ex:
            snapshot = {"status": "failed", "reason": " ".join(str(ex).split())}
            entry = dict(snapshot)
        with self.lock:
            self.snapshots[oid] = snapshot
        self.store.append(oid, "folder-snapshot", entry)

    def archive_tree(self, fomod_configs: list, top_level_entries: int) -> None:
        with self.lock:
            if self.active:
                self.store.append(self.active, "archive-tree", {"fomodConfigs": list(fomod_configs), "topLevelEntries": top_level_entries})

    def dialog(self, object_name: str, class_name: str) -> None:
        with self.lock:
            if self.active:
                self.store.append(self.active, "dialog", {"objectName": object_name, "className": class_name, "monotonicNs": time.perf_counter_ns()})

    def watch_failed(self, reason: str) -> None:
        with self.lock:
            if self.active:
                self.store.append(self.active, "dialog-watch-failed", {"reason": reason})

    def overwrite_choice(self, action: str, backup: bool) -> None:
        with self.lock:
            if self.active:
                self.store.append(self.active, "overwrite-choice", {"action": action, "backup": bool(backup), "monotonicNs": time.perf_counter_ns()})

    def end(self, result: str, mod: str | None, mod_path: str | None, installation_file: str | None) -> str | None:
        with self.lock:
            oid = self.active
            if oid is None:
                self.store.append("", "note", {"text": f"MO2 reported the end of an installation that was not observed ({result}, {mod})."})
                return None
            before = {"status": "not-applicable"}
            after = {"exists": False, "ino": None}
            ric_before = None
            if mod:
                snap = self.snapshots.get(oid) or {}
                if snap.get("status") == "complete":
                    found = snap["map"].get(mod.casefold())
                    before = {"status": "complete", "existed": found is not None, "ino": found and found["ino"],
                              "completedMonotonicNs": snap["completedMonotonicNs"]}
                else:
                    before = {"status": snap.get("status", "missing"), "reason": snap.get("reason") or "the folder snapshot had not finished when the installation ended"}
                path = Path(mod_path) if mod_path else self.mods_dir / mod
                try:
                    after = {"exists": path.is_dir(), "ino": os.stat(path).st_ino if path.is_dir() else None}
                except OSError:
                    after = {"exists": False, "ino": None}
                if self.ric_dir is not None:
                    try:
                        ric_before = file_state(self.ric_dir / ric.save_filename(mod, "v4"))
                    except (OSError, Refusal) as ex:
                        ric_before = {"error": " ".join(str(ex).split())}
            self.store.append(oid, "ended", {
                "result": result, "mod": mod, "modPath": mod_path, "installationFile": installation_file,
                "localDate": dt.datetime.now().astimezone().date().isoformat(), "folderBefore": before, "folderAfter": after,
                "ricBefore": ric_before, "monotonicNs": time.perf_counter_ns()})
            self.active = None
            self.snapshots.pop(oid, None)
            if result == SUCCESS and mod:
                self.awaiting[oid] = {"mod": mod, "ricBefore": ric_before}
            return oid

    def mod_installed(self, mod: str) -> str | None:
        with self.lock:
            for oid, item in self.awaiting.items():
                if item["mod"].casefold() == mod.casefold():
                    self.store.append(oid, "mod-installed", {"mod": mod})
                    return oid
            self.store.append("", "note", {"text": f"MO2 reported {mod} installed without an observed installation awaiting it."})
            return None

    def check_ric(self, oid: str, trigger: str) -> None:
        with self.lock:
            self._check_ric(oid, trigger)

    def _check_ric(self, oid: str, trigger: str) -> None:
        item = self.awaiting.pop(oid, None)
        if item is None:
            return
        others = self.order[self.order.index(oid) + 1:] if oid in self.order else []
        self.store.append(oid, "ric-checked", ric_check(self.store, oid, self.ric_dir, item["mod"], item["ricBefore"], trigger, others))

    def lookup_version(self, oid: str) -> None:
        """Run off the UI thread after a successful end: reading the stored page hashes a file (no network)."""
        o = self.store.find(oid)
        if o["versionLookup"] is not None or not (o["ended"] and o["ended"].get("result") == SUCCESS):
            return
        try:
            result = version_lookup(o["started"], self.catalogue["store"])
        except (OSError, ValueError) as ex:
            result = {"status": "unavailable", "summary": "The Nexus file record could not be read: " + " ".join(str(ex).split())}
        self.store.append(oid, "version-lookup", result)

    def recover(self) -> list:
        """After a restart: close what was interrupted, and finish the RIC check and version lookup of installations that
        ended without them."""
        done, lookups = [], []
        with self.lock:
            observations, _ = self.store.observations()
            ids = [o["id"] for o in observations]
            for o in observations:
                if o["status"] == "installing" and o["id"] != self.active:
                    self.store.append(o["id"], "interrupted", {"reason": "MO2 stopped before this installation reported its end."})
                    done.append(o["id"])
                elif o["status"] == "capturing":
                    ended = o["ended"]
                    if o["ric"] is None:
                        ric_dir = Path(o["started"]["ricDirectory"]) if o["started"].get("ricDirectory") else None
                        others = ids[ids.index(o["id"]) + 1:]
                        self.store.append(o["id"], "ric-checked", ric_check(self.store, o["id"], ric_dir, ended["mod"], ended.get("ricBefore"), "recovery", others))
                    if o["versionLookup"] is None:
                        lookups.append(o["id"])
                    done.append(o["id"])
        for oid in lookups:  # outside the session lock: a lookup may wait on Nexus
            self.lookup_version(oid)
        return done


def ric_check(store: Store, oid: str, ric_dir: Path | None, mod: str, before: dict | None, trigger: str, others: list) -> dict:
    """Did RIC write this folder's save since the installation ended? A rewrite with identical bytes still counts:
    its size or modification time moves. The bytes are copied into the capture's evidence before anything else runs."""
    if ric_dir is None:
        return {"trigger": trigger, "changed": False, "reason": "no RIC saves directory", "before": before, "after": None,
                "evidence": None, "otherStarts": others}
    path = ric_dir / ric.save_filename(mod, "v4")
    result = {"trigger": trigger, "before": before, "after": None, "changed": False, "evidence": None, "otherStarts": others}
    try:
        data = path.read_bytes()
        after = path.stat()
        state = {"path": str(path), "exists": True, "size": after.st_size, "mtimeNs": after.st_mtime_ns, "sha256": sha256_bytes(data)}
        if len(data) != after.st_size:
            raise Refusal("RIC's save changed while it was copied")
    except FileNotFoundError:
        state = {"path": str(path), "exists": False, "size": None, "mtimeNs": None, "sha256": None}
    except (OSError, Refusal) as ex:
        result.update(after={"path": str(path), "error": " ".join(str(ex).split())})
        return result
    result["after"] = state
    if not isinstance(before, dict) or "exists" not in before or not state["exists"]:
        return result  # without a readable earlier state, no write can be attributed to this installation
    changed = not before.get("exists") or (before.get("size"), before.get("mtimeNs")) != (state["size"], state["mtimeNs"])
    result["changed"] = changed
    if changed:
        copy = store.evidence / oid / ric.save_filename(mod, "v4")
        try:
            write_bytes_new(copy, data, state["mtimeNs"])
            result["evidence"] = {"path": str(copy), "sha256": state["sha256"], "originalPath": str(path)}
        except OSError as ex:
            result["evidenceError"] = " ".join(str(ex).split())
    return result


# ---------------------------------------------------------------- gaps

SEPARATOR_NAME = re.compile(r".*_separator", re.S)   # MO2 2.5.2 ModInfo::isSeparatorName
BACKUP_NAME = re.compile(r".*backup[0-9]*", re.S)      # MO2 2.5.2 ModInfo::isBackupName


def archive_name(value: str | None) -> str | None:
    """The file name of MO2's installationFile, which is a bare name inside the downloads folder or an absolute path."""
    name = re.split(r"[\\/]", value or "")[-1].strip()
    return name or None


def gaps(store: Store) -> dict:
    """Compare the mods folder with the ledger: folders with no recorded installation, folders MO2 says came from a
    different archive than the last recorded one, recorded folders that are gone, and times capture was off. It reports;
    it records nothing. Folders with a capture still in the journal are listed as pending, not as gaps."""
    binding = store.bound()
    mods_dir = Path(binding["modsDirectory"])
    require(mods_dir.is_dir(), f"the bound mods folder {mods_dir} is not there")
    state = store.ledger_state(recover=False)
    require(state["conflict"] is None, state["conflict"] or "")
    rows = (state["doc"] or {}).get("installations", [])
    last = {}
    for row in rows:
        last[row["mod"].casefold()] = row
    entries, problems = store.read()
    observations = fold(entries, list(problems))
    pending = {}
    for o in observations:
        if o["status"] not in TERMINAL:
            key = folder_key(o)
            pending.setdefault(key, []).append({"observation": o["id"], "status": o["status"], "folder": (o["ended"] or {}).get("mod"),
                                                "archive": Path(o["started"].get("archive") or "?").name})
    report = {"schemaVersion": SCHEMA, "kind": "mo2-capture-gaps", "checkedAt": now_utc(), "modsDirectory": str(mods_dir),
              "ledger": str(state["path"]) if state["path"] else None, "unrecorded": [], "differentArchive": [],
              "missingFolders": [], "pending": [p for items in pending.values() for p in items], "skipped": [],
              "captureOff": [], "journalProblems": problems,
              "limits": "Folders are compared by name and MO2's last recorded installation archive only. A gap is a lead for "
                        "the user; an installation made while capture was off can be recorded by hand and adopted."}
    seen = set()
    for folder in sorted((d for d in mods_dir.iterdir() if d.is_dir()), key=lambda d: d.name.casefold()):
        key = folder.name.casefold()
        seen.add(key)
        if SEPARATOR_NAME.fullmatch(folder.name):
            report["skipped"].append({"folder": folder.name, "reason": "an MO2 separator"})
            continue
        if BACKUP_NAME.fullmatch(folder.name):
            report["skipped"].append({"folder": folder.name, "reason": "an MO2 backup folder"})
            continue
        if key in pending:
            continue
        meta = modnames.meta_ini_general(folder / "meta.ini")
        installed = archive_name((meta or {}).get("installationfile"))
        recorded = last.get(key)
        if recorded is None:
            reason = ("MO2 keeps no meta.ini for this folder" if meta is None else
                      "MO2 names no installation archive for this folder (created in MO2 or by a tool)" if installed is None else
                      "no installation into this folder is recorded in the ledger")
            report["unrecorded"].append({"folder": folder.name, "installationFile": installed, "reason": reason})
            continue
        recorded_name = (recorded.get("archive") or {}).get("file")
        if installed is None or recorded_name is None or installed.casefold() != recorded_name.casefold():
            report["differentArchive"].append({
                "folder": folder.name, "installationFile": installed,
                "lastRecorded": {"event": recorded["id"], "archive": recorded_name, "date": recorded.get("date"), "operation": recorded.get("operation")},
                "reason": ("MO2 names no installation archive for this folder now" if installed is None else
                           "MO2's last installation archive for this folder is not the last one the ledger records")})
    for key, row in sorted(last.items()):
        if key not in seen and key not in pending:
            report["missingFolders"].append({"folder": row["mod"], "lastRecorded": {"event": row["id"], "archive": (row.get("archive") or {}).get("file"),
                                                                                  "date": row.get("date")},
                                             "reason": "the ledger records this folder but the mods folder no longer holds it (removed or renamed)"})
    off = None
    for e in entries:
        if e["type"] == "capture-disabled" and off is None:
            off = e["at"]
        elif e["type"] == "capture-enabled" and off is not None:
            report["captureOff"].append({"from": off, "until": e["at"]})
            off = None
    if off is not None:
        report["captureOff"].append({"from": off, "until": None})
    first = next((e["at"] for e in entries if e["type"] == "capture-enabled"), None)
    report["captureStarted"] = first
    return report


def render_gaps(report: dict) -> str:
    lines = [f"Mods folder: {report['modsDirectory']}", f"Ledger: {report['ledger'] or 'none yet'}",
             f"Capture first enabled: {report['captureStarted'] or 'never'}"]
    for period in report["captureOff"]:
        lines.append(f"Capture was off from {period['from']} " + (f"until {period['until']}" if period["until"] else "and still is"))
    sections = (("unrecorded", "Not recorded"), ("differentArchive", "Changed since the last recorded installation"),
                ("missingFolders", "Recorded but no longer in the mods folder"), ("pending", "Still in the capture journal"))
    for key, title in sections:
        items = report[key]
        lines.append(f"{title}: {len(items)}")
        for item in items:
            if key == "differentArchive":
                last = item["lastRecorded"]
                lines.append(f"  - {item['folder']}: MO2 says {item['installationFile'] or 'no archive'}; ledger last recorded "
                             f"{last['archive']} ({last['event']}, {last['date']})")
            elif key == "pending":
                lines.append(f"  - {item['folder'] or '?'}: {item['observation']} [{item['status']}] from {item['archive']}")
            else:
                lines.append(f"  - {item['folder']}: {item['reason']}" + (f" ({item['installationFile']})" if item.get("installationFile") else ""))
    lines.append(f"Skipped {len(report['skipped'])} separator or backup folder(s).")
    lines.append(report["limits"])
    return "\n".join(lines)


# ---------------------------------------------------------------- command line

def render(status: dict) -> str:
    lines = [f"Capture folder: {status['records']}", f"Instance: {status['instance'] or 'not bound'}"]
    latest = status["latestLedger"]
    lines.append(f"Latest ledger: {latest['path']} ({latest['eventCount']} events)" if latest else "Latest ledger: none yet")
    if status["ledgerConflict"]:
        lines.append("LEDGER CONFLICT: " + status["ledgerConflict"])
    for p in status["journalProblems"]:
        lines.append("Journal problem: " + p)
    lines.append("Counts: " + (", ".join(f"{k} {v}" for k, v in sorted(status["counts"].items())) or "no observations"))
    for o in status["observations"]:
        if o["status"] in ("recorded", "dismissed", "not-applied"):
            continue
        lines.append(f"- {o['id']} [{o['status']}] {o['mod'] or '?'} from {Path(o['archive'] or '?').name}")
        for q in o["questions"]:
            lines.append(f"    needs {q['fact']}: {q['why']}" + (f" Suggested: {q['suggestion']}." if q.get("suggestion") else ""))
        if o["lastError"]:
            lines.append(f"    last error (attempt {o['attemptsSinceRetry']}/{o['autoRetries']}): {o['lastError']}")
        if o["blockedBy"]:
            lines.append(f"    waiting for {o['blockedBy']}")
    return "\n".join(lines)


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="Review and resolve MO2 installation captures; publish them to the ledger.")
    sub = parser.add_subparsers(dest="command", required=True)
    for name, text in (("status", "show captures, questions and the latest ledger"), ("process", "publish ready captures now"),
                       ("latest", "print the authoritative latest ledger file"), ("retry", "retry a failed capture"),
                       ("dismiss", "keep a capture out of the ledger, with a reason"), ("answer", "supply a missing or corrected fact"),
                       ("adopt", "take an existing schema-2 ledger, or a hand-recorded successor, into the capture folder"),
                       ("gaps", "list mod folders the ledger does not account for, and times capture was off")):
        p = sub.add_parser(name, help=text)
        p.add_argument("--records", type=Path, required=True, help="the instance's capture folder")
        if name in ("status", "gaps"):
            p.add_argument("--json", action="store_true")
        if name in ("retry", "dismiss", "answer"):
            p.add_argument("--observation", required=True)
        if name == "dismiss":
            p.add_argument("--reason", required=True)
        if name == "adopt":
            p.add_argument("--history", type=Path, required=True)
        if name == "answer":
            p.add_argument("--fact", required=True, choices=("operation", "version", "choices"))
            p.add_argument("--value")
            p.add_argument("--source", help="where the version comes from (default: stated by the user)")
            p.add_argument("--unknown", metavar="REASON")
            p.add_argument("--not-applicable", metavar="REASON")
            p.add_argument("--attach", action="store_true", help="attach the RIC save written during this installation")
    args = parser.parse_args(argv)
    try:
        store = Store(args.records)
        require(store.root.is_dir(), "the capture folder does not exist")
        if args.command == "status":
            status = store.status()
            print(json.dumps(status, indent=2, ensure_ascii=True) if args.json else render(status))
        elif args.command == "gaps":
            report = gaps(store)
            print(json.dumps(report, indent=2, ensure_ascii=True) if args.json else render_gaps(report))
        elif args.command == "latest":
            state = store.ledger_state()
            require(state["conflict"] is None, state["conflict"] or "")
            require(state["path"] is not None, "no ledger has been published yet")
            print(state["path"])
        elif args.command == "process":
            summary = store.process(lock_timeout=30.0)
            require(summary["conflict"] is None, summary["conflict"] or "")
            print(f"Published {len(summary['published'])} installation(s)."
                  + "".join(f" Holding {h['observation']} ({h['status']}" + (f", behind {h['behind']}" if h["behind"] else "") + ")."
                            for h in summary["held"])
                  + (f" {summary['failed']['observation']} failed: {summary['failed']['error']}" if summary["failed"] else ""))
        elif args.command == "retry":
            store.retry(args.observation, "cli")
            print("Retry recorded; run process, or let the MO2 companion publish it.")
        elif args.command == "dismiss":
            store.dismiss(args.observation, args.reason, "cli")
            print("Dismissed; the observation stays in the journal and is not recorded in the ledger.")
        elif args.command == "adopt":
            print(f"Adopted as {store.adopt(args.history).name}.")
        else:
            if args.fact == "operation":
                require(args.value and not (args.unknown or args.not_applicable or args.attach or args.source), "--fact operation takes --value only")
                answer = {"value": args.value}
            elif args.fact == "version":
                require((args.value is None) != (args.unknown is None) and not (args.not_applicable or args.attach),
                        "--fact version takes --value [--source] or --unknown")
                answer = {"unknown": args.unknown} if args.unknown else {
                    "value": args.value, "source": args.source or "Stated by the user through capture.py answer"}
            else:
                chosen = [x for x in (args.attach, args.unknown, args.not_applicable) if x]
                require(len(chosen) == 1 and args.value is None and args.source is None, "--fact choices takes one of --attach, --unknown, --not-applicable")
                answer = {"attach": True} if args.attach else ({"unknown": args.unknown} if args.unknown else {"notApplicable": args.not_applicable})
            store.answer(args.observation, args.fact, answer, "cli")
            print("Answer recorded; the original observation is kept beside it.")
        return 0
    except (OSError, ValueError, TypeError, KeyError, Busy) as ex:
        print(f"REFUSED: the capture command could not complete ({' '.join(str(ex).split())}); check the capture folder and observation, then retry.", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
