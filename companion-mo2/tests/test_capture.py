# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# tests/python/test_capture.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: engine path; the four Nexus fetch tests rewritten as no-fetch tests, two tests added.
"""MO2 installation capture: callback order, Merge/Replace evidence, RIC association, recovery and serialized publication.

Everything is synthetic: MO2's callbacks are replayed against the stdlib engine in the order MO2 2.5.2's source calls
them (start, archive tree, dialogs, overwrite choice, end, then mod-installed). No MO2, RIC or game is involved.
"""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent / "concord" / "concord_capture" / "engine"   # Concord: the vendored engine
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(HERE))
from skysteward import capture as C, installations, records, ricimport
from fixtures import run, write_json
from test_ricimport import save_data

SCRIPT = ROOT / "skysteward" / "capture.py"
WATCH = {"status": "active", "verifiedFor": "test"}


def ric_save(option="Option A"):
    return {"steps": [{"title": "Main", "widgetIndex": 0, "groups": [{"title": "Pick", "widgetIndex": 0, "choices": [
        {"text": option, "widgetIndex": 0, "isChecked": True}, {"text": "Other", "widgetIndex": 1, "isChecked": False}]}]}]}


class Harness:
    """A synthetic MO2 instance plus the calls MO2 would make. Folder operations mimic MO2's: Replace deletes and
    recreates the folder, Merge writes into it."""

    def __init__(self, root: Path, watch=WATCH, ric_available=True):
        self.root = root
        self.instance = root / "instance"
        self.mods = self.instance / "mods"
        self.mods.mkdir(parents=True)
        (self.instance / "ModOrganizer.ini").write_text("[General]\n", encoding="utf-8")
        self.downloads = root / "downloads"
        self.downloads.mkdir()
        self.ric = ricimport.saves_directory(root / "plugin-data", "Synthetic Game", "v4")
        self.ric.mkdir(parents=True)
        self.catalogue = root / "nexus-catalog"   # empty unless a test stores a page; never the user's own
        self.store = C.Store(root / "capture")
        self.store.bind(self.instance, self.mods)
        self.session = self.new_session(watch, ric_available)

    def new_session(self, watch=WATCH, ric_available=True):
        session = C.Session(self.store, instance=self.instance, mods_dir=self.mods, ric_dir=self.ric,
                            ric_status={"available": ric_available, "reason": None if ric_available else "not installed"},
                            mo2_version="2.5.2", companion_version="0.1.0-test", dialog_watch=watch,
                            catalogue_store=self.catalogue)
        end = session.end

        def end_then_lookup(result, *rest):  # the plugin starts the version lookup on a worker right after the end
            oid = end(result, *rest)
            if oid and result == "SUCCESS":
                session.lookup_version(oid)
            return oid
        session.end = end_then_lookup
        return session

    def store_page(self, mod_id=9001, files=(), game_id=1704):
        write_json(self.catalogue / "pages" / str(mod_id) / "snapshot.json",
                   {"gameId": game_id, "modId": mod_id, "name": "Example", "readDate": "2026-12-01", "checkedAt": "2026-12-01T00:00:00Z",
                    "files": [{"modId": mod_id, "fileId": f, "name": f"File {f}", "version": v} for f, v in files]})

    def archive(self, name, data=None, version="1.0.0.0", newest="", mod_id=9001, file_id=1, meta=True):
        path = self.downloads / name
        path.write_bytes(data or name.encode() * 50)
        values = None
        if meta:
            values = {"gameName": "SkyrimSE", "modID": str(mod_id), "fileID": str(file_id), "version": version,
                      "newestVersion": newest, "repository": "Nexus"}
            Path(str(path) + ".meta").write_text("[General]\n" + "".join(f"{k}={v}\n" for k, v in values.items()), encoding="utf-8")
        return path, values

    def start(self, archive, values=None, reinstallation=False, current=None):
        oid = self.session.begin(str(archive), reinstallation, current, str(archive) + ".meta", values, "skyrimspecialedition")
        self.session.snapshot_folders(oid)
        return oid

    def apply(self, mod, operation, files=None):
        folder = self.mods / mod
        if operation == "replace":
            before = os.stat(folder).st_ino
            shutil.rmtree(folder)
            folder.mkdir()
            assert os.stat(folder).st_ino != before, "the test filesystem reused a folder id"
        folder.mkdir(exist_ok=True)
        for name, text in (files or {"file.txt": mod}).items():
            (folder / name).write_text(text, encoding="utf-8")
        return folder

    def install(self, archive, values, mod, operation="install", fomod=False, ric=None, click=None, dialogs=(),
                result="SUCCESS", check=True):
        """One installation through MO2's callback order. ric: a RIC save written in RIC's mod-installed handler."""
        oid = self.start(archive, values)
        self.session.archive_tree(["fomod/ModuleConfig.xml"] if fomod else [], 3)
        if fomod:
            self.session.dialog("FomodInstallerDialog", "FomodInstallerDialog")
        for d in dialogs:
            self.session.dialog(d, "QDialog")
        if click:
            self.session.dialog("QueryOverwriteDialog", "QueryOverwriteDialog")
            self.session.overwrite_choice(click, False)
        if result == "SUCCESS":
            folder = self.apply(mod, operation)
            self.session.end("SUCCESS", mod, str(folder), archive.name)
            if check:
                self.mod_installed(oid, mod, ric)
        else:
            self.session.end(result, None, None, None)
        return oid

    def mod_installed(self, oid, mod, ric=None):
        if ric is not None:
            time.sleep(0.03)  # MO2's refresh separates the end from this notification; keep mtimes distinct
            write_json(self.ric / f"{mod}.json", ric)
        self.session.mod_installed(mod)
        self.session.check_ric(oid, "mod-installed")

    def observation(self, oid):
        return self.store.find(oid)

    def ledger(self):
        state = self.store.ledger_state()
        return state["doc"] if state["doc"] else {"installations": []}

    def events(self):
        return self.ledger()["installations"]


class CaptureTestCase(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="capture-test-")
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.h = Harness(self.root)

    def published(self, expected=None):
        summary = self.h.store.process()
        self.assertIsNone(summary["conflict"])
        self.assertIsNone(summary["failed"], summary)
        if expected is not None:
            self.assertEqual(expected, len(summary["published"]), summary)
        latest = self.h.store.ledger_state()
        if latest["doc"]:
            self.assertEqual([], records.check(latest["doc"]))
        return summary


class OperationTests(CaptureTestCase):
    def test_new_folder_with_fomod_and_ric_records_an_observed_install(self):
        archive, values = self.h.archive("main.7z", version="2.0.0.0", file_id=101)
        oid = self.h.install(archive, values, "Example", fomod=True, ric=ric_save())
        self.published(1)
        event = self.h.events()[0]
        self.assertEqual((oid, "install", "2.0.0.0"), (event["id"], event["operation"], event["archive"]["version"]))
        self.assertEqual({"game": "skyrimspecialedition", "modId": 9001, "fileId": 101}, event["archive"]["nexus"])
        self.assertEqual("ric-save-written-during-installation", event["choices"]["association"]["status"])
        self.assertEqual(["Option A"], [c["option"] for c in event["choices"]["record"]["selected"]])
        self.assertEqual({"operation": "observed", "version": "observed", "nexus": "observed", "choices": "observed"},
                         {k: v["basis"] for k, v in event["capture"]["facts"].items()})
        self.assertEqual(oid, event["capture"]["observationId"])

    def test_merge_and_replace_follow_the_dialog_and_the_folder_identity(self):
        main, v1 = self.h.archive("main.7z", version="2.0.0.0", file_id=101)
        fix, v2 = self.h.archive("hotfix.7z", version="2.0.1.0", file_id=102)
        new, v3 = self.h.archive("rewrite.7z", version="3.0.0.0", file_id=103)
        self.h.install(main, v1, "Example")
        self.h.install(fix, v2, "Example", operation="merge", click="merge")
        self.h.install(new, v3, "Example", operation="replace", click="replace")
        self.published(3)
        events = self.h.events()
        self.assertEqual(["install", "merge", "replace"], [e["operation"] for e in events])
        self.assertEqual([None, events[0]["id"], events[1]["id"]], [e["previousEventId"] for e in events])
        state = records.installation_projection(self.h.ledger())
        self.assertEqual(["3.0.0.0"], [a["archive"]["version"] for a in state["mods"][0]["appliedArchives"]])

    def test_independent_archive_versions_survive_merges(self):
        for i, (name, version, op) in enumerate((("main.7z", "2.0.0.0", "install"), ("hotfix.7z", "2.0.1.0", "merge"),
                                                 ("textures.7z", "1.3.0.0", "merge"))):
            archive, values = self.h.archive(name, version=version, file_id=100 + i)
            self.h.install(archive, values, "Example", operation=op, click="merge" if op == "merge" else None)
        self.published(3)
        state = records.installation_projection(self.h.ledger())
        self.assertEqual(["2.0.0.0", "2.0.1.0", "1.3.0.0"], [a["archive"]["version"] for a in state["mods"][0]["appliedArchives"]])
        self.assertEqual([100, 101, 102], [a["archive"]["nexus"]["fileId"] for a in state["mods"][0]["appliedArchives"]])

    def test_folder_identity_settles_merge_when_the_overwrite_dialog_was_missed(self):
        (self.h.mods / "Example").mkdir()
        archive, values = self.h.archive("fix.7z")
        oid = self.h.install(archive, values, "Example", operation="merge")
        facts = self.h.observation(oid)["facts"]
        self.assertEqual(("merge", "observed"), (facts["operation"]["value"], facts["operation"]["basis"]))
        self.assertTrue(any("not observed" in e for e in facts["operation"]["evidence"]))
        self.published(1)
        event = self.h.events()[0]
        self.assertEqual("merge", event["operation"])
        self.assertIn("existed before", event["priorStateUnknown"])

    def test_dialog_and_folder_identity_disagreeing_is_asked_not_guessed(self):
        (self.h.mods / "Example").mkdir()
        archive, values = self.h.archive("fix.7z")
        oid = self.h.install(archive, values, "Example", operation="replace", click="merge")
        o = self.h.observation(oid)
        self.assertEqual("needs-details", o["status"])
        self.assertEqual(["operation"], [q["fact"] for q in o["questions"]])
        self.published(0)
        self.h.store.answer(oid, "operation", {"value": "replace"}, "test")
        self.published(1)
        fact = self.h.events()[0]["capture"]["facts"]["operation"]
        self.assertEqual(("user-confirmed", "replace", None), (fact["basis"], fact["value"], fact["observedValue"]))
        self.assertTrue(any("Merge" in e for e in fact["evidence"]), "the original observation stays beside the answer")

    def test_without_the_dialog_watch_an_existing_folder_is_asked(self):
        h = Harness(self.root / "unwatched", watch={"status": "unverified", "reason": "other MO2"})
        (h.mods / "Example").mkdir()
        archive, values = h.archive("fix.7z")
        oid = h.install(archive, values, "Example", operation="merge")
        self.assertEqual(["operation"], [q["fact"] for q in h.observation(oid)["questions"]])

    def test_a_snapshot_finishing_after_the_overwrite_click_is_not_used(self):
        (self.h.mods / "Example").mkdir()
        archive, values = self.h.archive("fix.7z")
        oid = self.h.session.begin(str(archive), False, None, str(archive) + ".meta", values, "skyrimspecialedition")
        self.h.session.dialog("QueryOverwriteDialog", "QueryOverwriteDialog")
        self.h.session.overwrite_choice("replace", False)
        self.h.session.snapshot_folders(oid)  # finished after the click: it cannot show the earlier state
        folder = self.h.apply("Example", "replace")
        self.h.session.end("SUCCESS", "Example", str(folder), archive.name)
        self.h.mod_installed(oid, "Example")
        fact = self.h.observation(oid)["facts"]["operation"]
        self.assertEqual(("replace", "observed"), (fact["value"], fact["basis"]))
        self.assertTrue(any("after the overwrite choice" in e for e in fact["evidence"]))

    def test_rename_installs_into_a_new_folder(self):
        (self.h.mods / "Example").mkdir()
        archive, values = self.h.archive("main.7z")
        oid = self.h.install(archive, values, "Example 2", click="rename")
        self.assertEqual("install", self.h.observation(oid)["facts"]["operation"]["value"])

    def test_a_recorded_folder_that_vanished_is_recorded_as_a_replacement(self):
        archive, values = self.h.archive("main.7z")
        self.h.install(archive, values, "Example")
        self.published(1)
        shutil.rmtree(self.h.mods / "Example")  # removed outside capture
        again, values2 = self.h.archive("again.7z", file_id=2)
        self.h.install(again, values2, "Example")
        self.published(1)
        event = self.h.events()[-1]
        self.assertEqual("replace", event["operation"])
        self.assertEqual("install", event["capture"]["facts"]["operation"]["value"])
        self.assertIn("recorded as a replacement", event["capture"]["facts"]["operation"]["ledgerNote"])


class OutcomeTests(CaptureTestCase):
    def test_cancelled_and_failed_installations_are_kept_out_of_the_ledger_without_blocking(self):
        a, va = self.h.archive("a.7z")
        b, vb = self.h.archive("b.7z", file_id=2)
        c, vc = self.h.archive("c.7z", file_id=3)
        first = self.h.install(a, va, "A", result="CANCELED")
        second = self.h.install(b, vb, "B", result="FAILED")
        self.h.install(c, vc, "C")
        self.published(1)
        self.assertEqual(["C"], [e["mod"] for e in self.h.events()])
        self.assertEqual(("not-applied", "not-applied"), (self.h.observation(first)["status"], self.h.observation(second)["status"]))

    def test_repeated_callbacks_record_one_event(self):
        archive, values = self.h.archive("main.7z")
        oid = self.h.install(archive, values, "Example", fomod=True, ric=ric_save())
        self.h.store.append(oid, "ended", {"result": "SUCCESS", "mod": "Other"})  # a duplicate end changes nothing
        self.h.session.mod_installed("Example")
        self.h.session.check_ric(oid, "mod-installed")
        self.published(1)
        self.published(0)
        self.assertEqual([oid], [e["id"] for e in self.h.events()])
        self.assertEqual("Example", self.h.observation(oid)["ended"]["mod"])
        self.assertIn("ended", self.h.observation(oid)["duplicates"])

    def test_mod_installed_before_end_is_never_attributed(self):
        archive, values = self.h.archive("main.7z")
        write_json(self.h.ric / "Example.json", ric_save("Old"))
        oid = self.h.start(archive, values)
        self.h.session.dialog("FomodInstallerDialog", "FomodInstallerDialog")
        folder = self.h.apply("Example", "install")
        self.h.session.mod_installed("Example")  # arrives before the end: nothing awaits it yet
        time.sleep(0.03)
        write_json(self.h.ric / "Example.json", ric_save("New"))  # RIC already wrote in its handler
        self.h.session.end("SUCCESS", "Example", str(folder), archive.name)
        self.h.session.check_ric(oid, "timeout")
        facts = self.h.observation(oid)["facts"]
        self.assertEqual("unknown", facts["choices"]["basis"])
        self.assertIn("did not save choices", facts["choices"]["reason"])

    def test_a_pending_question_holds_only_later_installations_into_its_folder(self):
        a, va = self.h.archive("a.7z", version="")
        b, vb = self.h.archive("b.7z", file_id=2)
        fix, vfix = self.h.archive("a-fix.7z", file_id=3, version="1.3.0.0")
        first = self.h.install(a, va, "A")
        other = self.h.install(b, vb, "B")
        third = self.h.install(fix, vfix, "A", operation="merge", click="merge")
        summary = self.published(1)
        self.assertEqual([other], summary["published"], "another folder's installation does not wait")
        self.assertEqual([(first, None), (third, first)], [(h["observation"], h["behind"]) for h in summary["held"]])
        self.assertEqual(first, self.h.observation(third)["blockedBy"])
        self.assertIsNone(self.h.observation(other)["blockedBy"])
        self.h.store.answer(first, "version", {"value": "1.2", "source": "the archive's readme"}, "test")
        self.published(2)
        events = self.h.events()
        self.assertEqual(["B", "A", "A"], [e["mod"] for e in events])
        self.assertEqual([2, 1, 3], [e["capture"]["installationOrder"] for e in events])
        self.assertEqual(("install", "merge"), (events[1]["operation"], events[2]["operation"]))
        self.assertEqual(events[1]["id"], events[2]["previousEventId"])
        self.assertEqual(("1.2", "the archive's readme"), (events[1]["archive"]["version"], events[1]["archive"]["versionSource"]))

    def test_a_folder_s_captured_events_out_of_installation_order_are_refused(self):
        a, va = self.h.archive("a.7z")
        fix, vfix = self.h.archive("a-fix.7z", file_id=3, version="1.3.0.0")
        self.h.install(a, va, "A")
        self.h.install(fix, vfix, "A", operation="merge", click="merge")
        self.published(2)
        doc = json.loads(json.dumps(self.h.ledger()))
        doc["installations"][0]["capture"]["installationOrder"] = 5
        self.assertTrue(any("installationOrder 2 follows" in p for p in records.check(doc)), records.check(doc))

    def test_dismissal_unblocks_and_keeps_the_observation(self):
        a, va = self.h.archive("a.7z", meta=False)
        b, vb = self.h.archive("b.7z", file_id=2)
        first = self.h.install(a, va, "A")
        self.h.install(b, vb, "B")
        self.h.store.dismiss(first, "installed by mistake and removed", "test")
        self.published(1)
        self.assertEqual("dismissed", self.h.observation(first)["status"])

    def test_failure_is_visible_retried_and_recovered(self):
        archive, values = self.h.archive("main.7z")
        oid = self.h.install(archive, values, "Example")
        moved = archive.with_name("moved.7z")
        archive.rename(moved)
        for attempt in range(1, C.AUTO_RETRIES + 1):
            summary = self.h.store.process()
            self.assertEqual(oid, summary["failed"]["observation"])
            self.assertEqual(attempt, self.h.observation(oid)["attemptsSinceRetry"])
        self.assertEqual(oid, self.h.store.process()["held"][0]["observation"], "automatic retries stop")
        self.assertEqual("failed", self.h.observation(oid)["status"])
        moved.rename(archive)
        self.h.store.retry(oid, "test")
        self.published(1)
        self.assertEqual("recorded", self.h.observation(oid)["status"])


class VersionTests(CaptureTestCase):
    def test_version_equal_to_the_page_version_is_confirmed_and_the_observation_kept(self):
        archive, values = self.h.archive("main.7z", version="2.0.0.0", newest="2.0.0.0")
        oid = self.h.install(archive, values, "Example")
        q = self.h.observation(oid)["questions"]
        self.assertEqual(("version", "2.0.0.0"), (q[0]["fact"], q[0]["suggestion"]))
        self.h.store.answer(oid, "version", {"value": "2.0", "source": "Nexus file listing"}, "test")
        self.published(1)
        event = self.h.events()[0]
        self.assertEqual("2.0", event["archive"]["version"])
        fact = event["capture"]["facts"]["version"]
        self.assertEqual("user-confirmed", fact["basis"])
        self.assertTrue(any("2.0.0.0" in e for e in fact["evidence"]))
        self.assertEqual("version", event["capture"]["answers"][0]["fact"])

    def test_missing_metadata_asks_for_the_version_and_leaves_nexus_unknown(self):
        archive, _ = self.h.archive("manual.zip", meta=False)
        oid = self.h.install(archive, None, "Manual")
        self.assertEqual(["version"], [q["fact"] for q in self.h.observation(oid)["questions"]])
        self.h.store.answer(oid, "version", {"unknown": "The user did not know."}, "test")
        self.published(1)
        event = self.h.events()[0]
        self.assertIsNone(event["archive"]["version"])
        self.assertIsNone(event["archive"]["nexus"])
        self.assertEqual(("unknown", "unknown"), (event["capture"]["facts"]["version"]["basis"], event["capture"]["facts"]["nexus"]["basis"]))

    def test_the_folder_meta_version_is_never_used(self):
        (self.h.mods / "Example").mkdir()
        (self.h.mods / "Example" / "meta.ini").write_text("[General]\nversion=99.0\n", encoding="utf-8")
        archive, values = self.h.archive("fix.7z", version="1.1.0.0")
        self.h.install(archive, values, "Example", operation="merge", click="merge")
        self.published(1)
        self.assertEqual("1.1.0.0", self.h.events()[0]["archive"]["version"])

    def test_the_catalogue_s_file_record_settles_a_version_equal_to_the_page_version(self):
        self.h.store_page(files=[(101, "2.0"), (102, "1.9")])
        archive, values = self.h.archive("main.7z", version="2.0.0.0", newest="2.0.0.0", file_id=101)
        oid = self.h.install(archive, values, "Example")
        o = self.h.observation(oid)
        self.assertEqual([], o["questions"])
        self.assertEqual(("observed", "2.0"), (o["facts"]["version"]["basis"], o["facts"]["version"]["value"]))
        self.published(1)
        archive_row = self.h.events()[0]["archive"]
        self.assertEqual("2.0", archive_row["version"])
        self.assertIn("Nexus file record (mod 9001, file 101)", archive_row["versionSource"])
        self.assertIn("2026-12-01", archive_row["versionSource"])

    def test_a_file_nexus_lists_without_a_version_is_recorded_unknown_without_asking(self):
        self.h.store_page(files=[(101, None)])
        archive, values = self.h.archive("main.7z", version="3.1.0.0", newest="3.1.0.0", file_id=101)
        oid = self.h.install(archive, values, "Example")
        self.assertEqual([], self.h.observation(oid)["questions"])
        self.published(1)
        event = self.h.events()[0]
        self.assertIsNone(event["archive"]["version"])
        self.assertIn("no version of its own", event["archive"]["versionUnknownReason"])
        self.assertIn("3.1.0.0", event["archive"]["versionUnknownReason"])
        self.assertEqual("unknown", event["capture"]["facts"]["version"]["basis"])

    # Concord: SkySteward's companion asked Nexus once (nexuscatalog, setting nexus_fetch, on by default) when the stored
    # page did not settle an ambiguous version. Concord Capture never goes online (Grok p328 must-fix 2), so SkySteward's four
    # fetch tests became the four below: nothing is asked for, the question stays, and a page Concord's catalogue
    # stores later settles the next lookup.
    def test_an_unambiguous_version_never_asks_nexus(self):
        archive, values = self.h.archive("main.7z", version="1.1.0.0", newest="2.0.0.0")
        oid = self.h.install(archive, values, "Example")
        o = self.h.observation(oid)
        self.assertEqual(("page-not-held", None, False),
                         (o["versionLookup"]["status"], o["versionLookup"]["fetch"], o["versionLookup"]["fetchAllowed"]))
        self.assertEqual(("observed", "1.1.0.0"), (o["facts"]["version"]["basis"], o["facts"]["version"]["value"]))

    def test_a_missing_page_is_never_fetched_and_the_version_is_asked(self):
        self.assertFalse(hasattr(C.modnames, "fetch_pages"))
        self.assertNotIn("subprocess", vars(C.modnames))
        archive, values = self.h.archive("main.7z", version="2.0.0.0", newest="2.0.0.0", file_id=101)
        oid = self.h.install(archive, values, "Example")
        o = self.h.observation(oid)
        self.assertEqual(("page-not-held", None, False),
                         (o["versionLookup"]["status"], o["versionLookup"]["fetch"], o["versionLookup"]["fetchAllowed"]))
        self.assertIn("never asks Nexus", o["versionLookup"]["summary"])
        self.assertEqual(["version"], [q["fact"] for q in o["questions"]])
        self.assertFalse((self.h.catalogue / "pages").exists())

    def test_a_file_uploaded_after_the_page_was_read_is_asked_not_fetched(self):
        self.h.store_page(files=[(100, "1.0")])
        archive, values = self.h.archive("main.7z", version="2.0.0.0", newest="2.0.0.0", file_id=101)
        oid = self.h.install(archive, values, "Example")
        o = self.h.observation(oid)
        self.assertEqual(("file-not-on-page", None), (o["versionLookup"]["status"], o["versionLookup"]["fetch"]))
        self.assertEqual(["version"], [q["fact"] for q in o["questions"]])

    def test_a_page_concord_s_catalogue_stores_later_settles_the_next_lookup(self):
        archive, values = self.h.archive("main.7z", version="2.0.0.0", newest="2.0.0.0", file_id=101)
        first = self.h.install(archive, values, "Example")
        self.assertEqual("page-not-held", self.h.observation(first)["versionLookup"]["status"])
        self.h.store_page(files=[(101, "2.0")])   # Concord's catalogue read the page (behind its Internet switch)
        second, values2 = self.h.archive("main2.7z", version="2.0.0.0", newest="2.0.0.0", file_id=101)
        oid = self.h.install(second, values2, "Other")
        o = self.h.observation(oid)
        self.assertEqual(("found", "2.0"), (o["versionLookup"]["status"], o["facts"]["version"]["value"]))

    def test_the_catalogue_is_concord_s_store(self):
        saved = {k: os.environ.get(k) for k in ("CONCORD_CATALOG_DIR", "LOCALAPPDATA")}
        def restore():
            for k, v in saved.items():
                if v is None:
                    os.environ.pop(k, None)
                else:
                    os.environ[k] = v
        self.addCleanup(restore)
        os.environ.pop("CONCORD_CATALOG_DIR", None)
        os.environ["LOCALAPPDATA"] = str(self.h.root / "local")
        self.assertEqual(self.h.root / "local" / "Concord" / "nexus-catalog", C.modnames.catalogue_dir())
        os.environ["CONCORD_CATALOG_DIR"] = str(self.h.root / "elsewhere")
        self.assertEqual(self.h.root / "elsewhere", C.modnames.catalogue_dir())

    def test_with_no_page_the_question_says_why_and_suggests_the_archive_name_s_version(self):
        archive, values = self.h.archive("Example Mod-9001-1-2-3-1700000000.7z", version="1.2.3.0", newest="1.2.3.0")
        oid = self.h.install(archive, values, "Example")
        o = self.h.observation(oid)
        q = o["questions"][0]
        self.assertEqual(("version", "1.2.3"), (q["fact"], q["suggestion"]))
        self.assertIn("archive's name", q["why"])
        self.assertTrue(any("never asks Nexus" in e for e in o["facts"]["version"]["evidence"]))

    def test_an_archive_name_for_another_mod_is_not_suggested(self):
        self.assertIsNone(C.name_hint("Other-1234-1-2-1700000000.7z", "9001"))
        self.assertEqual("1.2", C.name_hint("Other-1234-1-2-1700000000.7z", "1234"))
        self.assertIsNone(C.name_hint("renamed by hand.7z", "1234"))

    def test_a_wabbajack_download_without_a_repository_is_a_nexus_file(self):
        """Wabbajack writes gameName, modID and fileID but no version and no repository; MO2 reads a missing repository
        as Nexus (downloadmanager.cpp)."""
        self.h.store_page(files=[(101, "0.1")])
        archive, values = self.h.archive("Example-9001-0-1-1700000000.zip", version="", file_id=101)
        oid = self.h.install(archive, dict(values, repository=""), "Example")
        o = self.h.observation(oid)
        self.assertEqual({"game": "skyrimspecialedition", "modId": 9001, "fileId": 101}, o["facts"]["nexus"]["value"])
        self.assertEqual(("found", "0.1"), (o["versionLookup"]["status"], o["facts"]["version"]["value"]))
        self.assertEqual([], o["questions"])

    def test_no_ids_or_another_repository_is_not_a_nexus_file(self):
        for change in ({"repository": "", "fileID": "0"}, {"repository": "", "modID": ""}, {"repository": "Elsewhere"}):
            values = dict({"repository": "Nexus", "modID": "9001", "fileID": "101"}, **change)
            fact, _ = C.resolve_nexus({"started": {"downloadMeta": {"present": True, "gameNexusName": "skyrimspecialedition", "values": values}}})
            self.assertEqual("unknown", fact["basis"], change)

    def test_another_game_is_not_looked_up(self):
        lookup = C.version_lookup({"downloadMeta": {"present": True, "gameNexusName": "fallout4",
                                                    "values": {"repository": "Nexus", "modID": "1", "fileID": "2"}}}, self.h.catalogue)
        self.assertEqual("not-applicable", lookup["status"])


class GapTests(CaptureTestCase):
    def meta(self, folder, installation_file):
        (self.h.mods / folder).mkdir(exist_ok=True)
        (self.h.mods / folder / "meta.ini").write_text(f"[General]\ninstallationFile={installation_file}\n", encoding="utf-8")

    def test_gaps_name_unrecorded_changed_missing_and_pending_folders(self):
        a, va = self.h.archive("a.7z")
        c, vc = self.h.archive("c.7z", file_id=3)
        d, vd = self.h.archive("d.7z", version="", file_id=4)
        self.h.install(a, va, "A")
        self.h.install(c, vc, "C")
        self.published(2)
        self.h.install(d, vd, "D")   # waits for its version
        self.meta("A", "C:/Downloads/a-update.7z")
        shutil.rmtree(self.h.mods / "C")
        self.meta("B", "b.7z")
        (self.h.mods / "Tools_separator").mkdir()
        (self.h.mods / "A_backup2").mkdir()
        self.h.store.append("", "capture-disabled", {"by": "user"})
        self.h.store.append("", "capture-enabled", {"mo2Version": "2.5.2", "companionVersion": "test"})
        report = C.gaps(self.h.store)
        self.assertEqual([("B", "b.7z")], [(g["folder"], g["installationFile"]) for g in report["unrecorded"]])
        self.assertEqual([("A", "a-update.7z", "a.7z")], [(g["folder"], g["installationFile"], g["lastRecorded"]["archive"])
                                                         for g in report["differentArchive"]])
        self.assertEqual(["C"], [g["folder"] for g in report["missingFolders"]])
        self.assertEqual(["D"], [g["folder"] for g in report["pending"]])
        self.assertEqual({"Tools_separator", "A_backup2"}, {g["folder"] for g in report["skipped"]})
        self.assertEqual(1, len(report["captureOff"]))
        self.assertIsNotNone(report["captureOff"][0]["until"])

    def test_an_unchanged_recorded_folder_is_not_a_gap(self):
        a, va = self.h.archive("a.7z")
        self.h.install(a, va, "A")
        self.published(1)
        self.meta("A", "a.7z")
        report = C.gaps(self.h.store)
        self.assertEqual(([], [], []), (report["unrecorded"], report["differentArchive"], report["missingFolders"]))


class RicTests(CaptureTestCase):
    def test_an_unchanged_earlier_save_is_never_attached(self):
        write_json(self.h.ric / "Example.json", ric_save("From an earlier install"))
        (self.h.mods / "Example").mkdir()
        archive, values = self.h.archive("fix.7z")
        oid = self.h.install(archive, values, "Example", operation="merge", click="merge", fomod=True)
        choices = self.h.observation(oid)["facts"]["choices"]
        self.assertEqual("unknown", choices["basis"])
        self.published(1)
        self.assertEqual("unknown", self.h.events()[0]["choices"]["status"])

    def test_a_save_written_without_a_fomod_dialog_is_asked(self):
        archive, values = self.h.archive("plain.7z")
        oid = self.h.install(archive, values, "Example", ric=ric_save("Stale"))
        q = self.h.observation(oid)["questions"]
        self.assertEqual("choices", q[0]["fact"])
        self.assertIn("no FOMOD installer dialog", q[0]["why"])
        self.h.store.answer(oid, "choices", {"notApplicable": "A plain archive; the save held another mod's choices."}, "test")
        self.published(1)
        self.assertEqual("not-applicable", self.h.events()[0]["choices"]["status"])
        self.assertTrue((self.h.store.evidence / oid / "Example.json").is_file(), "the save is kept as evidence anyway")

    def test_an_earlier_unwritten_fomod_run_makes_the_next_save_doubtful(self):
        a, va = self.h.archive("a.7z")
        b, vb = self.h.archive("b.7z", file_id=2)
        first = self.h.install(a, va, "A", fomod=True)  # RIC never wrote A's save
        second = self.h.install(b, vb, "B", fomod=True, ric=ric_save())
        self.assertEqual("unknown", self.h.observation(first)["facts"]["choices"]["basis"])
        q = self.h.observation(second)["questions"]
        self.assertIn("RIC may have held its choices", q[0]["why"])
        self.h.store.answer(second, "choices", {"attach": True}, "test")
        self.published(2)
        event = self.h.events()[1]
        self.assertEqual("user-confirmed", event["choices"]["association"]["status"])
        self.assertEqual("user-confirmed", event["capture"]["facts"]["choices"]["basis"])

    def test_missing_ric_and_other_installers_stay_unknown_and_plain_archives_have_no_installer(self):
        a, va = self.h.archive("fomod.7z")
        b, vb = self.h.archive("bain.7z", file_id=2)
        c, vc = self.h.archive("plain.7z", file_id=3)
        first = self.h.install(a, va, "A", fomod=True)
        second = self.h.install(b, vb, "B", dialogs=("BainComplexInstallerDialog",))
        third = self.h.install(c, vc, "C", dialogs=("SimpleInstallDialog",))
        facts = [self.h.observation(o)["facts"]["choices"] for o in (first, second, third)]
        self.assertEqual(["unknown", "unknown", "not-applicable"], [f["basis"] for f in facts])
        self.assertIn("BainComplexInstallerDialog", facts[1]["reason"])

    def test_rapid_installs_into_one_folder_never_cross_attribute_choices(self):
        # RIC keeps one pending save. When the first installation's late mod-installed notification arrives after the
        # second FOMOD run, RIC can write either run's choices under either name, so neither is attached unasked.
        a, va = self.h.archive("main.7z")
        b, vb = self.h.archive("patch.7z", file_id=2)
        first = self.h.install(a, va, "Example", fomod=True, check=False)  # MO2's refresh has not finished
        second = self.h.start(b, vb)  # the next installation begins first: the earlier one is checked now
        self.assertEqual("next-installation", self.h.observation(first)["ric"]["trigger"])
        self.h.session.dialog("FomodInstallerDialog", "FomodInstallerDialog")
        self.h.session.dialog("QueryOverwriteDialog", "QueryOverwriteDialog")
        self.h.session.overwrite_choice("merge", False)
        folder = self.h.apply("Example", "merge")
        self.h.session.end("SUCCESS", "Example", str(folder), b.name)
        self.h.session.mod_installed("Example")  # the late notification for the first installation
        self.h.mod_installed(second, "Example", ric_save("Patch option"))
        self.assertEqual("unknown", self.h.observation(first)["facts"]["choices"]["basis"])
        self.assertIn(first, self.h.observation(second)["questions"][0]["why"])
        self.h.store.answer(second, "choices", {"attach": True}, "test")
        self.published(2)
        events = self.h.events()
        self.assertEqual(["install", "merge"], [e["operation"] for e in events])
        self.assertEqual("Patch option", events[1]["choices"]["record"]["selected"][0]["option"])
        self.assertEqual("user-confirmed", events[1]["choices"]["association"]["status"])
        self.assertEqual(events[0]["id"], events[1]["previousEventId"])

    def test_a_rewrite_with_identical_bytes_still_counts_as_this_installation_s_save(self):
        write_json(self.h.ric / "Example.json", ric_save())
        (self.h.mods / "Example").mkdir()
        archive, values = self.h.archive("again.7z")
        oid = self.h.install(archive, values, "Example", operation="merge", click="merge", fomod=True, ric=ric_save())
        self.assertEqual("observed", self.h.observation(oid)["facts"]["choices"]["basis"])


class RecoveryTests(CaptureTestCase):
    def test_restart_marks_interrupted_installations_and_checks_ended_ones(self):
        a, va = self.h.archive("a.7z")
        b, vb = self.h.archive("b.7z", file_id=2)
        ended = self.h.install(a, va, "A", fomod=True, check=False)
        write_json(self.h.ric / "A.json", ric_save())  # RIC wrote before MO2 died; our check never ran
        cut = self.h.start(b, vb)
        self.assertEqual("next-installation", self.h.observation(ended)["ric"]["trigger"])
        restarted = self.h.new_session()
        self.assertEqual([cut], restarted.recover())
        self.assertEqual("interrupted", self.h.observation(cut)["status"])
        summary = self.published(1)
        self.assertEqual([(cut, None)], [(h["observation"], h["folder"]) for h in summary["held"]])
        self.h.store.dismiss(cut, "MO2 crashed before extraction; nothing was applied", "test")
        self.published(0)

    def test_recovery_check_after_restart_is_held_for_confirmation(self):
        archive, values = self.h.archive("main.7z")
        oid = self.h.install(archive, values, "Example", fomod=True, check=False)
        time.sleep(0.03)
        write_json(self.h.ric / "Example.json", ric_save())
        self.h.new_session().recover()
        o = self.h.observation(oid)
        self.assertEqual("recovery", o["ric"]["trigger"])
        self.assertIn("after MO2 restarted", o["questions"][0]["why"])

    def test_a_crash_between_publication_and_the_pointer_is_recovered_once(self):
        a, va = self.h.archive("a.7z")
        self.h.install(a, va, "A")
        original = self.h.store._write_pointer
        self.h.store._write_pointer = lambda *args: (_ for _ in ()).throw(OSError("simulated crash"))
        summary = self.h.store.process()
        self.assertIsNotNone(summary["failed"])
        self.h.store._write_pointer = original
        self.assertTrue((self.h.store.ledger_dir / "installations-000001.json").is_file())
        self.published(0)  # the orphaned file is adopted and the event found in it
        self.assertEqual("recorded", self.h.store.observations()[0][0]["status"])
        self.assertEqual(1, len(self.h.events()))
        self.assertTrue(self.h.store.observations()[0][0]["published"]["recovered"])

    def test_a_torn_journal_line_is_reported_and_appending_continues(self):
        archive, values = self.h.archive("a.7z")
        self.h.install(archive, values, "A")
        with open(self.h.store.journal, "ab") as f:
            f.write(b'{"schemaVersion":1,"entry":"x","obser')
        b, vb = self.h.archive("b.7z", file_id=2)
        self.h.install(b, vb, "B")
        observations, problems = self.h.store.observations()
        self.assertEqual(2, len(observations))
        self.assertEqual(1, len(problems))
        self.published(2)

    def test_an_unreferenced_foreign_ledger_file_stops_publication(self):
        a, va = self.h.archive("a.7z")
        self.h.install(a, va, "A")
        self.published(1)
        write_json(self.h.store.ledger_dir / "installations-000002.json", {"kind": "installations"})
        b, vb = self.h.archive("b.7z", file_id=2)
        self.h.install(b, vb, "B")
        summary = self.h.store.process()
        self.assertIn("not named by LATEST.json", summary["conflict"])
        self.assertEqual([], summary["published"])


class LedgerTests(CaptureTestCase):
    def test_concurrent_publishers_record_each_installation_once_in_order(self):
        mods = [f"Mod {i}" for i in range(6)]
        for i, mod in enumerate(mods):
            archive, values = self.h.archive(f"{i}.7z", file_id=i + 1)
            self.h.install(archive, values, mod)
        errors = []

        def publish():
            try:
                C.Store(self.h.store.root).process(lock_timeout=60)
            except Exception as ex:  # pragma: no cover - reported below
                errors.append(ex)
        threads = [threading.Thread(target=publish) for _ in range(4)]
        children = [subprocess.Popen([sys.executable, "-E", "-s", str(SCRIPT), "process", "--records", str(self.h.store.root)],
                                     stdout=subprocess.PIPE, stderr=subprocess.PIPE) for _ in range(2)]
        for t in threads:
            t.start()
        for t in threads:
            t.join()
        for child in children:
            out, err = child.communicate(timeout=120)
            self.assertEqual(0, child.returncode, err)
        self.assertEqual([], errors)
        self.assertEqual(mods, [e["mod"] for e in self.h.events()])
        files = sorted(p.name for p in self.h.store.ledger_dir.glob("installations-*.json"))
        self.assertEqual(len(mods), len(files))
        published = [e for e in self.h.store.read()[0] if e["type"] == "published"]
        self.assertEqual(len(mods), len(published))
        pointer = json.loads(self.h.store.pointer.read_text(encoding="utf-8"))
        self.assertEqual((files[-1], len(mods)), (pointer["ledger"], pointer["eventCount"]))

    def test_every_ledger_file_is_kept_and_extends_its_predecessor(self):
        for i in range(3):
            archive, values = self.h.archive(f"{i}.7z", file_id=i + 1)
            self.h.install(archive, values, f"M{i}")
        self.published(3)
        files = sorted(self.h.store.ledger_dir.glob("installations-*.json"))
        previous = None
        for path in files:
            doc = json.loads(path.read_text(encoding="utf-8"))
            source = doc["recordingSource"]["historySource"]
            self.assertEqual(previous, source and source["sha256"])
            previous = C.sha256_bytes(path.read_bytes())

    def test_adopting_an_existing_ledger_and_a_hand_recorded_successor(self):
        mod = self.h.mods / "Old"
        mod.mkdir()
        old = self.h.downloads / "old.zip"
        old.write_bytes(b"old archive")
        first = self.root / "kept" / "history-1.json"
        rc = installations.main(["record", "--instance", str(self.h.instance), "--mods-dir", str(self.h.mods), "--mod", "Old",
                                 "--id", "old-1", "--operation", "install", "--date", "2026-11-01", "--by", "user",
                                 "--archive", str(old), "--version-unknown", "not kept", "--out", str(first)])
        self.assertEqual(0, rc)
        self.assertEqual("installations-000001.json", self.h.store.adopt(first).name)
        archive, values = self.h.archive("new.7z")
        self.h.install(archive, values, "New")
        self.published(1)
        latest = self.h.store.ledger_state()["path"]
        hand = self.root / "kept" / "history-3.json"
        rc = installations.main(["record", "--instance", str(self.h.instance), "--mods-dir", str(self.h.mods), "--mod", "Old",
                                 "--id", "old-2", "--operation", "merge", "--date", "2026-12-01", "--by", "user", "--archive", str(old),
                                 "--version-unknown", "not kept", "--history", str(latest), "--out", str(hand)])
        self.assertEqual(0, rc)
        self.assertEqual("installations-000003.json", self.h.store.adopt(hand).name)
        with self.assertRaises(C.Refusal):
            self.h.store.adopt(first)  # does not extend the latest ledger
        self.assertEqual(["old-1", self.h.events()[1]["id"], "old-2"], [e["id"] for e in self.h.events()])

    def test_a_store_belongs_to_one_instance(self):
        other = self.root / "other"
        (other / "mods").mkdir(parents=True)
        (other / "ModOrganizer.ini").write_text("[General]\n", encoding="utf-8")
        with self.assertRaises(C.Refusal):
            self.h.store.bind(other, other / "mods")
        with self.assertRaises(C.Refusal):
            C.Store(self.h.mods / "capture").bind(self.h.instance, self.h.mods)


class RecordCheckTests(CaptureTestCase):
    def event(self):
        archive, values = self.h.archive("main.7z")
        self.h.install(archive, values, "Example", fomod=True, ric=ric_save())
        self.published(1)
        return self.h.ledger()

    def test_capture_claims_must_agree_with_the_event(self):
        doc = self.event()
        event = doc["installations"][0]
        cases = {
            "observed association without a capture": lambda e: e.pop("capture"),
            "basis does not match status": lambda e: e["capture"]["facts"]["choices"].update(basis="unknown"),
            "known version marked unknown": lambda e: e["capture"]["facts"]["version"].update(basis="unknown"),
            "user-confirmed without an answer": lambda e: e["capture"]["facts"]["operation"].update(basis="user-confirmed"),
            "a different observation id": lambda e: e["capture"].update(observationId="other"),
            "operation without a mapping note": lambda e: e["capture"]["facts"]["operation"].update(value="merge"),
        }
        for label, change in cases.items():
            broken = json.loads(json.dumps(doc))
            change(broken["installations"][0])
            self.assertTrue(records.check(broken), label)
        self.assertEqual([], records.check(doc))
        self.assertEqual("ric-save-written-during-installation", event["choices"]["association"]["status"])

    def test_hand_recorded_events_keep_the_caller_stated_association(self):
        doc = self.event()
        doc["installations"][0]["choices"]["association"]["status"] = "caller-stated"
        self.assertTrue(records.check(doc), "a capture block that observed choices must say so")
        doc["installations"][0].pop("capture")
        self.assertEqual([], records.check(doc))


class CommandLineTests(CaptureTestCase):
    def cli(self, *args):
        return run([sys.executable, "-E", "-s", SCRIPT, *args], cwd=self.root)

    def test_status_answer_process_and_latest(self):
        archive, values = self.h.archive("main.7z", version="")
        oid = self.h.install(archive, values, "Example")
        status = json.loads(self.cli("status", "--records", self.h.store.root, "--json").stdout)
        self.assertEqual("mo2-capture-status", status["kind"])
        self.assertEqual("needs-details", status["observations"][0]["status"])
        text = self.cli("status", "--records", self.h.store.root).stdout
        self.assertIn("needs version", text)
        self.assertEqual(0, self.cli("answer", "--records", self.h.store.root, "--observation", oid, "--fact", "version",
                                     "--value", "1.0", "--source", "readme").returncode)
        self.assertEqual(0, self.cli("process", "--records", self.h.store.root).returncode)
        latest = self.cli("latest", "--records", self.h.store.root)
        self.assertEqual(str(self.h.store.ledger_state()["path"]), latest.stdout.strip())
        refused = self.cli("answer", "--records", self.h.store.root, "--observation", oid, "--fact", "operation", "--value", "merge")
        self.assertEqual(2, refused.returncode)
        self.assertEqual(1, len(refused.stderr.strip().splitlines()))
        self.assertIn("recorded", refused.stderr)
        self.assertNotIn("Traceback", refused.stderr)

    def test_gaps_reports_as_text_and_json(self):
        (self.h.mods / "Unrecorded").mkdir()
        report = json.loads(self.cli("gaps", "--records", self.h.store.root, "--json").stdout)
        self.assertEqual(("mo2-capture-gaps", ["Unrecorded"]), (report["kind"], [g["folder"] for g in report["unrecorded"]]))
        text = self.cli("gaps", "--records", self.h.store.root).stdout
        self.assertIn("Not recorded: 1", text)
        self.assertIn("Unrecorded: MO2 keeps no meta.ini", text)


if __name__ == "__main__":
    unittest.main()
