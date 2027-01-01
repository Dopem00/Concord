#!/usr/bin/env python
# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# skysteward/records.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: none.
"""Check an instance's own records against SkySteward's record formats, and start an empty one.

    python skysteward/records.py check FILE [FILE ...]
    python skysteward/records.py new KIND --out FILE

The formats are docs/INSTANCE-RECORDS.md. This repository owns the formats and the procedures; the records live with
the instance they describe (never here) and say what was actually installed, chosen and decided. KIND is one of:

    installer-choices   which installer options were selected for each mod, and how that is known
    installations       what was installed from which archive, and what was checked afterwards
    decisions           standing decisions with their basis kept apart: engine requirement, author advice,
                        user preference, test result, or the assistant's own judgement
    patch-candidates    patches found for a pair, each a candidate until a named check verifies or rejects it
    patch-tracking      patch filenames selected for a particular instance and profile
    pending             open work, which leaves the list only when done or dropped
    vetting             what was read and checked for a mod, and what stays unassessed

`check` reads only the named files. It reports every problem in a file as one sentence each and exits 2 when any
file has one; it never rewrites a record. What it checks is shape and honesty: required fields, the fixed
vocabularies, that an inferred or unknown value says so, and that a claim of verification names its evidence.
It does not judge whether a decision is a good one.
"""
from __future__ import annotations

import argparse
import datetime as dt
import json
import re
import sys
from pathlib import Path

SCHEMA = 1
INSTALLATIONS_SCHEMA = 2
INSTALLATION_OPERATIONS = ("install", "merge", "replace")
CHOICE_PROVENANCE = {
    "recorded-at-install": "ground truth: recorded by the mod manager or an installer plugin when the mod was installed",
    "assistant-install": "ground truth: the assistant performed the install and recorded what it selected",
    "user-stated": "the user's statement of what they selected",
    "archive-diff": "inferred: the installer's option file lists compared with the installed files",
    "unknown": "not known; nothing was reconstructed",
}
RIC_LAYOUTS = ("v4", "v3")
# How an event's embedded choices are tied to its archive application. The last two need a capture block.
CHOICE_ASSOCIATIONS = ("caller-stated", "ric-save-written-during-installation", "user-confirmed")
CAPTURE_PRODUCER = "skysteward.mo2capture"
CAPTURE_BASIS = {"operation": ("observed", "user-confirmed"), "version": ("observed", "user-confirmed", "unknown"),
                 "nexus": ("observed", "unknown"), "choices": ("observed", "user-confirmed", "unknown", "not-applicable")}
DECISION_BASIS = ("engine-requirement", "author-advice", "user-preference", "test-result", "assistant-judgement")
DECISION_STATUS = ("active", "superseded", "reversed")
CANDIDATE_STATUS = ("candidate", "verified", "rejected")
PENDING_STATUS = ("open", "done", "dropped")
ASSESSMENT = ("assessed", "unassessed")


class Problems(list):
    def need(self, ok, sentence):
        if not ok:
            self.append(sentence)
        return bool(ok)


def text(v) -> bool:
    return isinstance(v, str) and bool(v.strip())


def mod_folder(v) -> bool:
    return text(v) and v not in (".", "..") and not any(c in v for c in '/\\:\x00')


def sha256(v) -> bool:
    return isinstance(v, str) and len(v) == 64 and all(c in "0123456789abcdefABCDEF" for c in v)


def date(v) -> bool:
    if not isinstance(v, str):
        return False
    try:
        dt.date.fromisoformat(v[:10])
        return len(v) == 10 or "T" in v
    except ValueError:
        return False


def timestamp(v) -> bool:
    if not isinstance(v, str):
        return False
    try:
        return dt.datetime.fromisoformat(v).tzinfo is not None
    except ValueError:
        return False


def evidence(p: Problems, where: str, items, required: bool) -> None:
    """Evidence is a list of {path|url, and for a path its sha256, for a url its readDate}: something a later reader
    can open and tell is the same thing."""
    if items is None and not required:
        return
    if not p.need(isinstance(items, list) and (items or not required), f"{where} needs an evidence list" + (" with at least one entry" if required else "")):
        return
    for i, e in enumerate(items):
        w = f"{where} evidence {i + 1}"
        if not p.need(isinstance(e, dict) and (text(e.get("path")) != text(e.get("url"))), f"{w} names exactly one of path or url"):
            continue
        if text(e.get("path")):
            p.need(text(e.get("sha256")) and len(e["sha256"]) == 64, f"{w} gives the file's sha256, so a changed file is noticed")
        else:
            p.need(date(e.get("readDate")), f"{w} gives the date the page was read (readDate)")


def options(p: Problems, where: str, rows) -> None:
    if not p.need(isinstance(rows, list), f"{where} is a list of options"):
        return
    for i, o in enumerate(rows):
        # An installer may leave a step or a group unnamed: the record keeps what it shows, so "" is a value there.
        # A missing key is not: it would be a choice with no place in the installer.
        p.need(isinstance(o, dict) and text(o.get("option")) and all(isinstance(o.get(k), str) for k in ("step", "group")),
               f"{where} option {i + 1} names its step, group and option as the installer shows them "
               "(a step or group the installer leaves unnamed is an empty string, never a missing field)")


def ric_file(p: Problems, where: str, item) -> None:
    if not p.need(isinstance(item, dict) and text(item.get("path")), f"{where} names its file (path)"):
        return
    evidence(p, where, [item], required=True)
    p.need(date(item.get("modifiedAt")), f"{where} gives the observed file modification time (modifiedAt), not an installation date")


def check_ric_choice_source(p: Problems, where: str, mod: dict) -> None:
    source = mod.get("ricSource")
    if not p.need(isinstance(source, dict), f"{where} ricSource is an object"):
        return
    p.need(source.get("schemaVersion") == 1 and source.get("recorder") == "Remember Installation Choices"
           and source.get("layout") in RIC_LAYOUTS, f"{where} ricSource names schemaVersion 1, Remember Installation Choices and layout v4 or v3")
    p.need(mod.get("provenance") == "recorded-at-install", f"{where} RIC choices use recorded-at-install provenance")
    ric_file(p, where + " ricSource", source)
    match = mod.get("installationMatch")
    if p.need(isinstance(match, dict), f"{where} installationMatch describes the uncertainty of matching a RIC save to this installation"):
        p.need(match.get("status") == "unverified" and text(match.get("reason")) and text(match.get("modDirectory")),
               f"{where} installationMatch is unverified, with a reason and modDirectory; RIC alone cannot verify an installation")
        if p.need("metadataAtImport" in match, f"{where} installationMatch includes metadataAtImport (null when meta.ini is absent)"):
            if match["metadataAtImport"] is not None:
                ric_file(p, where + " metadataAtImport", match["metadataAtImport"])
    positions = set()
    for key in ("selected", "unselected"):
        rows = mod.get(key)
        if not p.need(isinstance(rows, list), f"{where} RIC choices keep both selected and unselected lists"):
            continue
        for row in rows:
            if not isinstance(row, dict):
                continue  # The ordinary options check reports this.
            for field, minimum in (("ricPosition", 0), ("ricWidgetIndices", -1)):
                value = row.get(field)
                if p.need(isinstance(value, list) and len(value) == 3 and all(type(n) is int and n >= minimum for n in value),
                          f"{where} each RIC option gives three {field} indices, each at least {minimum}") and field == "ricPosition":
                    position = tuple(value)
                    p.need(position not in positions, f"{where} repeats a RIC choice position; keep each captured choice once")
                    positions.add(position)
    p.need(bool(positions), f"{where} RIC source contains at least one captured choice")


def check_ric_import(doc, p: Problems) -> None:
    info = doc.get("ricImport")
    if not p.need(isinstance(info, dict), "ricImport is an object"):
        return
    p.need(info.get("schemaVersion") == 1 and info.get("producer") == "skysteward.ricimport", "ricImport names schemaVersion 1 and producer skysteward.ricimport")
    p.need(text(doc.get("instance")), "a RIC import names its target instance")
    p.need(info.get("layout") in RIC_LAYOUTS and date(info.get("importedAt")), "ricImport gives layout v4 or v3 and importedAt")
    p.need(all(text(info.get(k)) for k in ("modsDirectory", "savesDirectory", "coverage"))
           and info.get("directoryAssociation") == "caller-supplied", "ricImport names its directories and coverage, with directoryAssociation caller-supplied")
    ric_file(p, "ricImport instanceInput", info.get("instanceInput"))
    if p.need("mergeSource" in info, "ricImport gives mergeSource (null when no earlier record was merged)"):
        if info["mergeSource"] is not None:
            ric_file(p, "ricImport mergeSource", info["mergeSource"])
    for key in ("importedMods", "unchangedMods", "replacedMods"):
        names = info.get(key)
        p.need(isinstance(names, list) and all(text(n) for n in names), f"ricImport {key} lists mod folder names")
    for key, name_key in (("modsWithoutSave", "mod"), ("unmatchedSaves", "file")):
        rows = info.get(key)
        p.need(isinstance(rows, list) and all(isinstance(r, dict) and text(r.get(name_key)) and text(r.get("reason")) for r in rows),
               f"ricImport {key} lists each {name_key} with its reason")


def check_installer_choices(doc, p: Problems) -> None:
    if "ricImport" in doc:
        check_ric_import(doc, p)
    mods = doc.get("mods")
    if not p.need(isinstance(mods, dict), "mods is an object keyed by the mod folder's name"):
        return
    for name, m in mods.items():
        w = f"mod {name!r}"
        if not p.need(isinstance(m, dict), f"{w} is an object"):
            continue
        prov = m.get("provenance")
        p.need(isinstance(prov, str) and prov in CHOICE_PROVENANCE, f"{w} provenance is one of: {', '.join(CHOICE_PROVENANCE)}")
        if "ricSource" in m:
            check_ric_choice_source(p, w, m)
        if prov == "unknown":
            p.need(not m.get("selected") and not m.get("unselected"), f"{w} has unknown provenance, so it lists no options; record how the choices became known")
            continue
        options(p, f"{w} selected", m.get("selected"))
        if "unselected" in m:
            options(p, f"{w} unselected", m.get("unselected"))
        if prov == "archive-diff":
            p.need(isinstance(m.get("archive"), dict) and text(m["archive"].get("file")),
                   f"{w} was inferred from an archive, so it names that archive (archive.file, and its sha256 when known)")
            p.need(text(m.get("ambiguity")) or m.get("ambiguity") is None and "ambiguity" in m,
                   f"{w} was inferred, so it says whether any option could not be told apart (ambiguity: a sentence, or null for none)")


def check_installations(doc, p: Problems) -> None:
    rows = doc.get("installations")
    if not p.need(isinstance(rows, list), "installations is a list"):
        return
    for i, r in enumerate(rows):
        w = f"installation {i + 1}"
        if not p.need(isinstance(r, dict), f"{w} is an object"):
            continue
        p.need(text(r.get("mod")), f"{w} names the mod folder (mod)")
        p.need(date(r.get("date")), f"{w} has its date")
        p.need(r.get("by") in ("user", "assistant"), f"{w} says who installed it (by: user or assistant)")
        nid = r.get("nexusId")
        p.need(nid is None or (type(nid) is int and nid > 0), f"{w} nexusId is a positive number, or null when the mod has none or it is not known")
        arch = r.get("archive")
        if p.need(isinstance(arch, dict) and text(arch.get("file")), f"{w} names its archive (archive.file)"):
            p.need(arch.get("sha256") is None or (text(arch["sha256"]) and len(arch["sha256"]) == 64),
                   f"{w} archive sha256 is the archive's hash, or null when it was not hashed")
        checks = r.get("verification")
        if p.need(isinstance(checks, list), f"{w} has a verification list (empty when nothing was checked)"):
            for j, c in enumerate(checks):
                p.need(isinstance(c, dict) and text(c.get("check")) and text(c.get("result")),
                       f"{w} verification {j + 1} says what was checked and what the result was")
            if not checks:
                p.need(text(r.get("unverified")), f"{w} was not verified, so it says so in one sentence (unverified)")
        p.need(isinstance(r.get("notTested", []), list), f"{w} notTested is a list of what was not tested (in game, say)")
    if doc.get("schemaVersion") == INSTALLATIONS_SCHEMA:
        check_installation_events(doc, p)


def check_installation_events(doc, p: Problems) -> None:
    """Schema 2 adds archive identities and explicit folder operations; schema 1 is never guessed into it."""
    rows = doc["installations"]
    for key in ("instance", "modsDirectory"):
        p.need(text(doc.get(key)) or not rows and doc.get(key) is None, f"installations with events name {key}")
    if "recordingSource" in doc:
        source = doc["recordingSource"]
        if p.need(isinstance(source, dict), "recordingSource is an object"):
            p.need(source.get("schemaVersion") == 1 and source.get("producer") == "skysteward.installations"
                   and source.get("directoryAssociation") == "caller-supplied", "recordingSource names schemaVersion 1, producer skysteward.installations and caller-supplied directories")
            ric_file(p, "recordingSource instanceInput", source.get("instanceInput"))
            if p.need("historySource" in source, "recordingSource gives historySource (null for the first ledger)"):
                if source["historySource"] is not None:
                    ric_file(p, "recordingSource historySource", source["historySource"])
    capture_order = {}   # mod folder -> (installationOrder, event) of its latest captured event
    for i, row in enumerate(rows):
        w = f"installation event {i + 1}"
        if not isinstance(row, dict):
            continue
        p.need(text(row.get("id")), f"{w} has a stable id")
        p.need(mod_folder(row.get("mod")), f"{w} mod is a folder name, not a path")
        p.need(row.get("operation") in INSTALLATION_OPERATIONS, f"{w} operation is install, merge or replace")
        p.need("previousEventId" in row and (row["previousEventId"] is None or text(row["previousEventId"])),
               f"{w} names previousEventId (null for the first event in that folder)")
        p.need("priorStateUnknown" in row and (row["priorStateUnknown"] is None or text(row["priorStateUnknown"])),
               f"{w} gives priorStateUnknown (a reason for an unrecorded merge base, otherwise null)")
        p.need(date(row.get("date")) and len(row["date"]) == 10, f"{w} installation date is YYYY-MM-DD")
        p.need(timestamp(row.get("recordedAt")), f"{w} gives recordedAt with a timezone, separately from its installation date")
        p.need("nexusId" not in row, f"{w} keeps Nexus identity on archive.nexus, not on the destination folder")
        archive = row.get("archive")
        if isinstance(archive, dict):
            p.need(text(archive.get("path")) and sha256(archive.get("sha256")), f"{w} archive gives its path and SHA-256")
            if text(archive.get("version")):
                p.need(text(archive.get("versionSource")) and archive.get("versionUnknownReason") is None,
                       f"{w} archive version names its source and has no unknown-version reason")
            else:
                p.need("version" in archive and archive["version"] is None and text(archive.get("versionUnknownReason"))
                       and archive.get("versionSource") is None, f"{w} unknown archive version is null with versionUnknownReason")
            nexus = archive.get("nexus")
            if nexus is None:
                p.need("nexus" in archive and text(archive.get("nexusUnknownReason")), f"{w} unknown Nexus identity is null with nexusUnknownReason")
            else:
                p.need(isinstance(nexus, dict) and text(nexus.get("game"))
                       and all(type(nexus.get(k)) is int and nexus[k] > 0 for k in ("modId", "fileId"))
                       and archive.get("nexusUnknownReason") is None,
                       f"{w} archive.nexus identifies game, positive modId and fileId together")
        choices = row.get("choices")
        if not p.need(isinstance(choices, dict), f"{w} describes its own installer choices"):
            continue
        if "capture" in row:
            check_event_capture(p, w, row)
            order = row["capture"].get("installationOrder") if isinstance(row["capture"], dict) else None
            if type(order) is int and isinstance(row.get("mod"), str):
                earlier = capture_order.get(row["mod"].casefold())
                p.need(earlier is None or earlier[0] < order,
                       f"{w} capture installationOrder {order} follows that folder's earlier captured event "
                       f"({earlier and earlier[1]}); a folder's events are kept in the order of its installations")
                capture_order[row["mod"].casefold()] = (order, w)
        if choices.get("status") == "available":
            association = choices.get("association")
            if p.need(isinstance(association, dict) and association.get("status") in CHOICE_ASSOCIATIONS
                      and text(association.get("reason")), f"{w} choice association is caller-stated, ric-save-written-during-installation or user-confirmed, with a reason"):
                p.need(association["status"] == "caller-stated" or isinstance(row.get("capture"), dict),
                       f"{w} choice association {association['status']} needs the capture block that observed or confirmed it; a RIC save alone cannot establish the archive")
            ric_file(p, w + " choices source", choices.get("source"))
            choice_record = choices.get("record")
            if p.need(isinstance(choice_record, dict) and choice_record.get("provenance") != "unknown", f"{w} available choices contain a known-provenance record"):
                name = row["mod"] if isinstance(row.get("mod"), str) else "?"
                check_installer_choices({"mods": {name: choice_record}}, p)
                choice_archive = choice_record.get("archive")
                if isinstance(choice_archive, dict) and choice_archive.get("sha256") is not None:
                    captured_hash = choice_archive["sha256"]
                    p.need(sha256(captured_hash) and isinstance(archive, dict) and sha256(archive.get("sha256"))
                           and captured_hash.lower() == archive["sha256"].lower(),
                           f"{w} choices name a different or invalid archive hash; do not attach them to this application")
        else:
            p.need(choices.get("status") in ("unknown", "not-applicable") and text(choices.get("reason")),
                   f"{w} choices are available, unknown with a reason, or not-applicable with a reason")
            p.need(all(choices.get(k) is None for k in ("record", "association", "source")),
                   f"{w} unavailable choices contain no captured selections or source association")
    if not p:
        installation_projection(doc, p)


def check_event_capture(p: Problems, w: str, row: dict) -> None:
    """An event written by the MO2 companion says, per fact, whether it was observed, confirmed by the user or unknown.

    The full evidence stays in the instance's capture journal; this block keeps the basis and a readable summary."""
    cap = row["capture"]
    if not p.need(isinstance(cap, dict), f"{w} capture is an object"):
        return
    p.need(cap.get("schemaVersion") == 1 and cap.get("producer") == CAPTURE_PRODUCER,
           f"{w} capture names schemaVersion 1 and producer {CAPTURE_PRODUCER}")
    p.need(cap.get("observationId") == row.get("id"), f"{w} capture observationId is the event id, so a retried capture is never recorded twice")
    p.need(timestamp(cap.get("installationStartedAt")) and timestamp(cap.get("installationEndedAt")),
           f"{w} capture gives installationStartedAt and installationEndedAt with a timezone")
    p.need(text(cap.get("mo2Version")) and text(cap.get("companionVersion")), f"{w} capture names the MO2 and companion versions")
    p.need(type(cap.get("installationOrder")) is int and cap["installationOrder"] > 0,
           f"{w} capture installationOrder is a positive whole number: the installation's place in the capture journal")
    facts = cap.get("facts")
    if not p.need(isinstance(facts, dict) and set(facts) == set(CAPTURE_BASIS), f"{w} capture facts cover operation, version, nexus and choices"):
        return
    for name, allowed in CAPTURE_BASIS.items():
        fact = facts[name]
        if p.need(isinstance(fact, dict) and fact.get("basis") in allowed, f"{w} capture {name} basis is one of: {', '.join(allowed)}"):
            p.need(isinstance(fact.get("evidence"), list) and all(text(e) for e in fact["evidence"]),
                   f"{w} capture {name} evidence is a list of sentences (empty when nothing was observed)")
    archive = row.get("archive") if isinstance(row.get("archive"), dict) else {}
    choices = row.get("choices") if isinstance(row.get("choices"), dict) else {}
    op, version, nexus, chosen = (facts[k] if isinstance(facts[k], dict) else {} for k in ("operation", "version", "nexus", "choices"))
    p.need(op.get("value") in INSTALLATION_OPERATIONS and (op["value"] == row.get("operation") or text(op.get("ledgerNote"))),
           f"{w} capture operation value is the event's operation, or a ledgerNote explains the recorded mapping")
    p.need((version.get("basis") == "unknown") == (archive.get("version") is None),
           f"{w} capture version basis is unknown exactly when the archive version is null")
    p.need((nexus.get("basis") == "unknown") == (archive.get("nexus") is None),
           f"{w} capture nexus basis is unknown exactly when archive.nexus is null")
    expected = {"observed": "available", "user-confirmed": "available", "unknown": "unknown", "not-applicable": "not-applicable"}
    p.need(expected.get(chosen.get("basis")) == choices.get("status"), f"{w} capture choices basis matches the event's choice status")
    if choices.get("status") == "available" and isinstance(choices.get("association"), dict):
        wanted = {"observed": "ric-save-written-during-installation", "user-confirmed": "user-confirmed"}.get(chosen.get("basis"))
        p.need(choices["association"].get("status") == wanted, f"{w} choice association agrees with the capture's choices basis")
    answers = cap.get("answers")
    if p.need(isinstance(answers, list), f"{w} capture answers is a list (empty when the user supplied nothing)"):
        for i, a in enumerate(answers):
            p.need(isinstance(a, dict) and a.get("fact") in CAPTURE_BASIS and isinstance(a.get("answer"), dict)
                   and timestamp(a.get("answeredAt")) and a.get("by") == "user",
                   f"{w} capture answer {i + 1} names its fact, the answer, answeredAt and by: user")
        for name in CAPTURE_BASIS:
            fact = facts[name] if isinstance(facts[name], dict) else {}
            if fact.get("basis") == "user-confirmed":
                p.need(any(isinstance(a, dict) and a.get("fact") == name for a in answers),
                       f"{w} capture {name} is user-confirmed, so the user's answer is kept in answers")


def installation_projection(doc, p: Problems | None = None) -> dict:
    """Replay a shape-checked ledger, validating predecessor links and retaining every merge application.

    This projects recorded operations only: it does not prove that any archive's files still survive on disk.
    """
    if p is None:
        p = Problems()
    states, ids = {}, set()
    for row in doc["installations"]:
        key, event_id, op = row["mod"].casefold(), row["id"], row["operation"]
        state = states.get(key)
        previous = state["lastEventId"] if state else None
        p.need(event_id not in ids, f"installation event {event_id!r} repeats an id; append a new event instead")
        ids.add(event_id)
        p.need(row["previousEventId"] == previous, f"installation event {event_id!r} previousEventId must name the immediately preceding event for this mod ({previous!r})")
        p.need(op != "install" or state is None, f"installation event {event_id!r} installs into an already recorded folder; specify merge or replace")
        if op == "merge" and state is None:
            p.need(text(row["priorStateUnknown"]), f"installation event {event_id!r} merges without a recorded base; supply priorStateUnknown")
        else:
            p.need(row["priorStateUnknown"] is None, f"installation event {event_id!r} priorStateUnknown is only for a first merge without a recorded base")
        if state is None or op in ("install", "replace"):
            state = {"mod": row["mod"], "lastEventId": event_id, "unrecordedBase": row["priorStateUnknown"],
                     "recordedCompositionComplete": row["priorStateUnknown"] is None, "appliedArchives": [],
                     "fileAttribution": "not-assessed"}
            states[key] = state
        state["lastEventId"] = event_id
        state["appliedArchives"].append({"eventId": event_id, "operation": op, "date": row["date"], "archive": row["archive"], "choices": row["choices"]})
    return {"schemaVersion": 1, "kind": "installation-state", "instance": doc["instance"], "mods": list(states.values()),
            "basis": "Recorded archive applications since the last install or replace, in application order; surviving files and actual installed state have not been established."}


def check_decisions(doc, p: Problems) -> None:
    rows = doc.get("decisions")
    if not p.need(isinstance(rows, list), "decisions is a list"):
        return
    ids = {}
    for i, d in enumerate(rows):
        w = f"decision {d.get('id')!r}" if isinstance(d, dict) and text(d.get("id")) else f"decision {i + 1}"
        if not p.need(isinstance(d, dict) and text(d.get("id")), f"{w} has an id"):
            continue
        p.need(d["id"] not in ids, f"{w} repeats an id; a changed decision gets a new entry that supersedes the old one")
        ids[d["id"]] = d
        p.need(date(d.get("date")), f"{w} has its date")
        p.need(text(d.get("subject")) and text(d.get("decision")) and text(d.get("reason")), f"{w} states its subject, the decision and the reason")
        basis = d.get("basis")
        p.need(basis in DECISION_BASIS, f"{w} basis is one of: {', '.join(DECISION_BASIS)}")
        p.need(d.get("status") in DECISION_STATUS, f"{w} status is one of: {', '.join(DECISION_STATUS)}")
        evidence(p, w, d.get("evidence"), required=basis in ("author-advice", "test-result", "engine-requirement"))
        if "patchReview" in d:
            review = d["patchReview"]
            if p.need(isinstance(review, dict) and plugin_name(review.get("patch"))
                      and all(text(review.get(k)) for k in ("instance", "profile", "scope", "reviewer")),
                      f"{w} names the reviewed patch, instance, profile, scope and reviewer"):
                snapshot = review.get("snapshot")
                p.need(isinstance(snapshot, dict) and text(snapshot.get("path"))
                       and isinstance(d.get("evidence"), list) and snapshot in d["evidence"],
                       f"{w} links its snapshot as evidence")
                dismissed = review.get("dismissed")
                p.need(isinstance(dismissed, list) and all(text(key) for key in dismissed),
                       f"{w} lists the dismissed FormIDs for this snapshot")
        if basis == "user-preference":
            p.need(text(d.get("statedBy")), f"{w} rests on a preference, so it says whose and when it was stated (statedBy)")
    for d in ids.values():
        if d.get("supersedes") is not None:
            old = ids.get(d["supersedes"])
            p.need(old is not None and old.get("status") in ("superseded", "reversed"),
                   f"decision {d['id']!r} supersedes {d['supersedes']!r}, which must exist and be marked superseded or reversed")


def plugin_name(name):
    return text(name) and re.fullmatch(r'[^@<>:"/\\|?*\x00-\x1f][^<>:"/\\|?*\x00-\x1f]*\.(esp|esm|esl)',
                                      name, re.I) is not None


def check_tracking(doc, p: Problems) -> None:
    patches = doc.get("patches")
    if p.need(isinstance(patches, list) and all(plugin_name(n) for n in patches), "patches lists plugin filenames"):
        p.need(len({n.casefold() for n in patches}) == len(patches), "each patch is tracked once")
        p.need(not patches or text(doc.get("instance")) and text(doc.get("profile")),
               "tracked patches name their instance and profile")


def check_patch_candidates(doc, p: Problems) -> None:
    rows = doc.get("pairs")
    if not p.need(isinstance(rows, list), "pairs is a list"):
        return
    for i, r in enumerate(rows):
        w = f"pair {i + 1}"
        if not p.need(isinstance(r, dict) and isinstance(r.get("pair"), list) and len(r["pair"]) == 2 and all(text(x) for x in r["pair"]),
                      f"{w} names its two plugins"):
            continue
        w = f"pair {r['pair'][0]} + {r['pair'][1]}"
        searches = r.get("searches")
        if p.need(isinstance(searches, list) and searches, f"{w} lists the searches it rests on"):
            for j, s in enumerate(searches):
                sw = f"{w} search {j + 1}"
                if p.need(isinstance(s, dict) and s.get("kind") in ("nexus-catalogue", "local-masters", "download-archives", "installer-options", "other"),
                          f"{sw} kind is nexus-catalogue, local-masters, download-archives, installer-options or other"):
                    p.need(date(s.get("date")), f"{sw} has its date")
                    p.need(isinstance(s.get("unreadSources"), int) and s["unreadSources"] >= 0, f"{sw} gives how many sources it did not read (unreadSources, 0 when none)")
                    evidence(p, sw, s.get("evidence"), required=True)
        cands = r.get("candidates")
        if p.need(isinstance(cands, list), f"{w} has a candidates list (empty when none was found)"):
            for j, c in enumerate(cands):
                cw = f"{w} candidate {j + 1}"
                if not p.need(isinstance(c, dict) and text(c.get("file")) and c.get("status") in CANDIDATE_STATUS,
                              f"{cw} names its file and its status: {', '.join(CANDIDATE_STATUS)}"):
                    continue
                if c["status"] == "candidate":
                    p.need("verification" not in c or c["verification"] is None, f"{cw} is still a candidate, so it carries no verification")
                else:
                    v = c.get("verification")
                    if p.need(isinstance(v, dict) and text(v.get("by")) and text(v.get("what")) and date(v.get("date")),
                              f"{cw} is {c['status']}, so it says what check decided that, by which tool or person, and when (verification.by/what/date)"):
                        evidence(p, cw + " verification", v.get("evidence"), required=True)
            if not cands:
                ab = r.get("absence")
                p.need(isinstance(ab, dict) and type(ab.get("claimable")) is bool and text(ab.get("why")),
                       f"{w} found no candidate, so it says whether absence may be claimed and why (absence.claimable/why)")
                if isinstance(ab, dict) and ab.get("claimable") is True and isinstance(searches, list):
                    p.need(all(isinstance(s, dict) and s.get("unreadSources") == 0 for s in searches),
                           f"{w} claims absence although a search did not read every source")


def check_pending(doc, p: Problems) -> None:
    rows = doc.get("items")
    if not p.need(isinstance(rows, list), "items is a list"):
        return
    for i, r in enumerate(rows):
        w = f"item {r.get('id')!r}" if isinstance(r, dict) and text(r.get("id")) else f"item {i + 1}"
        if not p.need(isinstance(r, dict) and text(r.get("id")) and text(r.get("what")), f"{w} has an id and says what is to be done"):
            continue
        p.need(date(r.get("opened")), f"{w} has the date it was opened")
        p.need(r.get("status") in PENDING_STATUS, f"{w} status is one of: {', '.join(PENDING_STATUS)}")
        if r.get("status") == "open":
            p.need(text(r.get("next")), f"{w} is open, so it names the next action (next)")
        else:
            p.need(date(r.get("closed")) and text(r.get("outcome")), f"{w} is {r.get('status')}, so it has the date it closed and the outcome")


def check_vetting(doc, p: Problems) -> None:
    rows = doc.get("mods")
    if not p.need(isinstance(rows, list), "mods is a list"):
        return
    for i, r in enumerate(rows):
        w = f"mod {r.get('name')!r}" if isinstance(r, dict) and text(r.get("name")) else f"mod {i + 1}"
        if not p.need(isinstance(r, dict) and text(r.get("name")), f"{w} has a name"):
            continue
        p.need(date(r.get("date")), f"{w} has the date it was vetted")
        sources = r.get("sources")
        if p.need(isinstance(sources, list), f"{w} lists its sources (empty only when none was read)"):
            for j, s in enumerate(sources):
                sw = f"{w} source {j + 1}"
                if p.need(isinstance(s, dict) and text(s.get("what")) and s.get("reading") in ("read", "not-read", "unavailable"),
                          f"{sw} says what it is and whether it was read, not read or unavailable"):
                    if s["reading"] == "read":
                        evidence(p, sw, s.get("evidence"), required=True)
                    else:
                        p.need(text(s.get("reason")), f"{sw} was not read, so it says why")
        checks = r.get("checks")
        if p.need(isinstance(checks, list) and checks, f"{w} lists what was checked"):
            for j, c in enumerate(checks):
                cw = f"{w} check {j + 1}"
                if p.need(isinstance(c, dict) and text(c.get("question")) and c.get("state") in ASSESSMENT,
                          f"{cw} states its question and whether it was assessed or left unassessed"):
                    p.need(text(c.get("finding") if c["state"] == "assessed" else c.get("reason")),
                           f"{cw} gives its finding when assessed, or the reason when unassessed")
        p.need(r.get("verdict") is None or (isinstance(r["verdict"], dict) and text(r["verdict"].get("by")) and text(r["verdict"].get("decision"))),
               f"{w} verdict is null until someone decides, then says who decided and what")


KINDS = {
    "installer-choices": (check_installer_choices, {"mods": {}}),
    "installations": (check_installations, {"installations": []}),
    "decisions": (check_decisions, {"decisions": []}),
    "patch-tracking": (check_tracking, {"instance": None, "profile": None, "patches": []}),
    "patch-candidates": (check_patch_candidates, {"pairs": []}),
    "pending": (check_pending, {"items": []}),
    "vetting": (check_vetting, {"mods": []}),
}


def check(doc) -> list[str]:
    """Every problem with one record document, each as one sentence; an empty list means it holds."""
    p = Problems()
    if not p.need(isinstance(doc, dict), "the record is a JSON object"):
        return p
    kind = doc.get("kind")
    versions = (SCHEMA, INSTALLATIONS_SCHEMA) if kind == "installations" else (SCHEMA,)
    p.need(type(doc.get("schemaVersion")) is int and doc["schemaVersion"] in versions,
           "schemaVersion is " + " or ".join(str(v) for v in versions))
    if p.need(isinstance(kind, str) and kind in KINDS, f"kind is one of: {', '.join(KINDS)}"):
        KINDS[kind][0](doc, p)
    return p


def template(kind: str) -> dict:
    doc = {"schemaVersion": SCHEMA, "kind": kind, "$comment": f"A {kind} record; the format is SkySteward's docs/INSTANCE-RECORDS.md. This file belongs to the instance."}
    if kind == "installer-choices":
        doc["provenanceLevels"] = dict(CHOICE_PROVENANCE)
    if kind == "installations":
        doc.update(schemaVersion=INSTALLATIONS_SCHEMA, instance=None, modsDirectory=None)
    doc.update(json.loads(json.dumps(KINDS[kind][1])))
    return doc


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description="Check instance records against SkySteward's formats, or start an empty one.")
    sub = ap.add_subparsers(dest="command", required=True)
    c = sub.add_parser("check", help="check record files; exit 2 when any has a problem")
    c.add_argument("files", nargs="+", type=Path)
    n = sub.add_parser("new", help="write an empty record of one kind")
    n.add_argument("kind", choices=sorted(KINDS))
    n.add_argument("--out", required=True, type=Path)
    a = ap.parse_args(argv)
    if a.command == "new":
        if a.out.exists():
            print(f"REFUSED: {a.out} already exists; a record is never overwritten. Choose a new file.", file=sys.stderr)
            return 2
        a.out.parent.mkdir(parents=True, exist_ok=True)
        a.out.write_text(json.dumps(template(a.kind), indent=1, ensure_ascii=False) + "\n", encoding="utf-8")
        print(f"Wrote an empty {a.kind} record to {a.out}.")
        return 0
    bad = 0
    for path in a.files:
        try:
            problems = check(json.loads(path.read_text(encoding="utf-8-sig")))
        except (OSError, ValueError) as ex:
            problems = [f"the file could not be read as JSON ({' '.join(str(ex).split())})"]
        if problems:
            bad += 1
            print(f"{path}: {len(problems)} problem(s)", file=sys.stderr)
            for s in problems:
                print(f"  - {s}.", file=sys.stderr)
        else:
            print(f"{path}: holds.")
    return 2 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
