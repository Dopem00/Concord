# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# tests/python/test_installations.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: engine path.
"""Archive-level history: merges, replacements, versions and choice snapshots; synthetic inputs only."""
import contextlib
import copy
import hashlib
import io
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent / "concord" / "concord_capture" / "engine"   # Concord: the vendored engine
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(HERE))
from skysteward import installations as I, records, ricimport
from fixtures import run, write_json
from test_ricimport import save_data

SCRIPT = ROOT / "skysteward" / "installations.py"


class InstallationTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="installation-test-")
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.instance = self.root / "instance"
        self.mods = self.instance / "mods"
        self.mod = self.mods / "Merged Mod"
        self.mod.mkdir(parents=True)
        (self.instance / "ModOrganizer.ini").write_text("[General]\n", encoding="utf-8")
        (self.mod / "meta.ini").write_text("[General]\nversion=99.0\n", encoding="utf-8")
        (self.mod / "keep.txt").write_text("existing installed content", encoding="utf-8")
        self.archive = self.root / "main.zip"
        self.archive.write_bytes(b"synthetic archive bytes; no extraction")
        self.ric = write_json(self.root / "ric" / "Merged Mod.json", save_data())

    def output(self, event):
        return self.root / "history" / (event + ".json")

    def args(self, event="base", operation="install", history=None, version="2.0", archive=None, mod="Merged Mod", extra=()):
        result = ["record", "--instance", self.instance, "--mods-dir", self.mods, "--mod", mod,
                  "--id", event, "--operation", operation, "--date", "2026-12-01", "--by", "user",
                  "--archive", archive or self.archive, "--out", self.output(event)]
        result += ["--version", version, "--version-source", "archive-specific version stated by user"] if version is not None else ["--version-unknown", "The original download version was not retained."]
        if history:
            result += ["--history", history]
        return [str(a) for a in [*result, *extra]]

    def record(self, **kw):
        result = run([sys.executable, "-E", "-s", SCRIPT, *self.args(**kw)], cwd=self.root)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        path = self.output(kw.get("event", "base"))
        return path, json.loads(path.read_text(encoding="utf-8"))

    def refuse(self, containing, **kw):
        result = run([sys.executable, "-E", "-s", SCRIPT, *self.args(**kw)], cwd=self.root)
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        self.assertIn(containing, result.stderr)
        self.assertNotIn("Traceback", result.stderr)
        self.assertEqual(1, len(result.stderr.strip().splitlines()))
        self.assertFalse(self.output(kw.get("event", "base")).exists())

    def state(self, history):
        result = run([sys.executable, "-E", "-s", SCRIPT, "state", "--history", history], cwd=self.root)
        self.assertEqual(0, result.returncode, result.stderr)
        return json.loads(result.stdout)

    def test_main_hotfix_and_optional_archive_keep_independent_versions_and_ids(self):
        mod_before = {p.name: p.read_bytes() for p in self.mod.iterdir()}
        path, first = self.record(extra=("--nexus-game", "skyrimspecialedition", "--nexus-mod", 9001, "--nexus-file", 101))
        before = path.read_bytes()
        hotfix = self.root / "hotfix.zip"
        hotfix.write_bytes(b"hotfix")
        second_path, _ = self.record(event="fix", operation="merge", history=path, archive=hotfix, version="2.0.1",
                                     extra=("--nexus-game", "skyrimspecialedition", "--nexus-mod", 9001, "--nexus-file", 102))
        textures = self.root / "textures.zip"
        textures.write_bytes(b"textures")
        third_path, third = self.record(event="textures", operation="merge", history=second_path, archive=textures, version="1.3",
                                        extra=("--nexus-game", "skyrimspecialedition", "--nexus-mod", 9002, "--nexus-file", 77))
        state = self.state(third_path)
        current = state["mods"][0]
        self.assertEqual(["2.0", "2.0.1", "1.3"], [r["archive"]["version"] for r in current["appliedArchives"]])
        self.assertEqual([101, 102, 77], [r["archive"]["nexus"]["fileId"] for r in current["appliedArchives"]])
        self.assertEqual([None, "base", "fix"], [r["previousEventId"] for r in third["installations"]])
        self.assertTrue(current["recordedCompositionComplete"])
        self.assertEqual("not-assessed", current["fileAttribution"])
        self.assertNotIn("version", current)  # No invented single version for a merged folder.
        self.assertEqual(first["installations"][0], third["installations"][0])
        self.assertEqual(before, path.read_bytes())
        self.assertEqual(mod_before, {p.name: p.read_bytes() for p in self.mod.iterdir()})
        self.assertEqual([], records.check(third))

    def test_replace_resets_composition_but_retains_history(self):
        base, _ = self.record()
        merged, _ = self.record(event="fix", operation="merge", history=base, version="hotfix-A")
        replaced, doc = self.record(event="replacement", operation="replace", history=merged, version="3.0")
        self.assertEqual(["base", "fix", "replacement"], [r["id"] for r in doc["installations"]])
        self.assertEqual(["replacement"], [r["eventId"] for r in self.state(replaced)["mods"][0]["appliedArchives"]])
        self.assertEqual("fix", doc["installations"][-1]["previousEventId"])

    def test_merge_of_new_version_does_not_erase_older_application(self):
        base, _ = self.record()
        old_hash = hashlib.sha256(self.archive.read_bytes()).hexdigest()
        self.archive.write_bytes(b"different archive at the same filename")
        merged, _ = self.record(event="update", operation="merge", history=base, version="3.0-beta")
        archives = self.state(merged)["mods"][0]["appliedArchives"]
        self.assertEqual(["2.0", "3.0-beta"], [r["archive"]["version"] for r in archives])
        self.assertEqual(old_hash, archives[0]["archive"]["sha256"])
        self.assertNotEqual(old_hash, archives[1]["archive"]["sha256"])

    def test_ric_choices_are_snapshotted_per_archive_before_later_saves(self):
        extra = ("--ric-save", self.ric, "--choices-note", "Observed this save after installing the named archive.")
        base, first = self.record(extra=extra)
        before = base.read_bytes()
        changed = save_data()
        changed["steps"][0]["groups"][0]["choices"][0]["text"] = "Hotfix choice"
        write_json(self.ric, changed)
        _, second = self.record(event="fix", operation="merge", history=base, version="2.0.1", extra=extra)
        self.ric.unlink()  # The source need not survive for the recorded choices to remain readable.
        choices = [e["choices"] for e in second["installations"]]
        self.assertEqual(["Café option", "Hotfix choice"], [c["record"]["selected"][0]["option"] for c in choices])
        self.assertEqual("caller-stated", choices[0]["association"]["status"])
        self.assertEqual("unverified", choices[0]["record"]["installationMatch"]["status"])
        self.assertEqual(first["installations"][0], second["installations"][0])
        self.assertEqual(before, base.read_bytes())
        self.assertEqual([], records.check(second))

    def test_existing_consolidated_choices_keep_their_provenance(self):
        doc = records.template("installer-choices")
        doc["mods"]["Merged Mod"] = {"provenance": "user-stated", "selected": [{"step": "", "group": "Textures", "option": "2K"}]}
        source = write_json(self.root / "choices.json", doc)
        _, result = self.record(extra=("--choices", source, "--choices-note", "User identified these as the base archive's selections."))
        choices = result["installations"][0]["choices"]
        self.assertEqual(doc["mods"]["Merged Mod"], choices["record"])
        self.assertEqual(hashlib.sha256(source.read_bytes()).hexdigest(), choices["source"]["sha256"])

    def test_choices_need_an_explicit_event_association(self):
        self.refuse("requires --choices-note", extra=("--ric-save", self.ric))
        self.refuse("needs --ric-save or --choices", extra=("--choices-note", "unattached assertion"))
        other = write_json(self.ric.parent / "Other.json", save_data())
        self.refuse("must match only", extra=("--ric-save", other, "--choices-note", "claimed association"))

    def test_ric_v3_matching_refuses_ambiguous_folders(self):
        self.ric.rename(self.ric.parent / "Merged_Mod.json")
        escaped = self.ric.parent / "Merged_Mod.json"
        (self.mods / "Merged_Mod").mkdir()
        self.refuse("must match only", extra=("--ric-save", escaped, "--ric-layout", "v3", "--choices-note", "observed"))

    def test_choices_from_another_instance_or_folder_are_refused(self):
        doc = ricimport.build(self.instance, self.mods, self.ric.parent)
        doc["instance"] = str(self.root / "other-instance")
        source = write_json(self.root / "choices.json", doc)
        self.refuse("different instance", extra=("--choices", source, "--choices-note", "observed"))
        doc["instance"] = str(self.instance)
        doc["mods"]["Merged Mod"]["installationMatch"]["modDirectory"] = str(self.root / "other-mod")
        write_json(source, doc)
        self.refuse("different mod directory", extra=("--choices", source, "--choices-note", "observed"))

    def test_unknown_version_and_identity_are_not_filled_from_mod_metadata(self):
        _, doc = self.record(version=None)
        event = doc["installations"][0]
        self.assertIsNone(event["archive"]["version"])
        self.assertIsNone(event["archive"]["nexus"])
        self.assertTrue(event["archive"]["versionUnknownReason"])
        self.assertTrue(event["archive"]["nexusUnknownReason"])
        self.assertEqual("unknown", event["choices"]["status"])
        self.assertEqual([], event["verification"])
        self.assertIn("not checked", event["unverified"])

    def test_unknown_choices_and_no_installer_are_distinct(self):
        _, doc = self.record(extra=("--no-installer", "Archive contains loose files without a FOMOD."))
        self.assertEqual("not-applicable", doc["installations"][0]["choices"]["status"])
        self.assertNotIn("record", doc["installations"][0]["choices"])

    def test_version_source_and_complete_nexus_identity_are_required(self):
        self.refuse("needs --version-source", extra=("--version-source", ""))
        self.refuse("needs --nexus-game", extra=("--nexus-mod", "9001"))
        self.refuse("needs --nexus-game", extra=("--nexus-game", "skyrimspecialedition", "--nexus-mod", 9001, "--nexus-file", -1))

    def test_unrecorded_merge_base_stays_unknown_until_replace(self):
        self.refuse("supply priorStateUnknown", operation="merge")
        base, _ = self.record(operation="merge", extra=("--prior-state-unknown", "Earlier archives were not recorded."))
        merged, _ = self.record(event="fix", operation="merge", history=base)
        state = self.state(merged)["mods"][0]
        self.assertFalse(state["recordedCompositionComplete"])
        self.assertEqual("Earlier archives were not recorded.", state["unrecordedBase"])
        replaced, _ = self.record(event="replace", operation="replace", history=merged)
        self.assertTrue(self.state(replaced)["mods"][0]["recordedCompositionComplete"])

    def test_first_replace_starts_a_new_recorded_composition(self):
        path, doc = self.record(operation="replace")
        self.assertIsNone(doc["installations"][0]["previousEventId"])
        self.assertTrue(self.state(path)["mods"][0]["recordedCompositionComplete"])

    def test_repeated_install_requires_explicit_merge_or_replace(self):
        base, _ = self.record()
        self.refuse("already recorded folder", event="another", history=base, mod="merged mod")
        self.refuse("only for a first merge", event="another", history=base, operation="merge", extra=("--prior-state-unknown", "unnecessary"))

    def test_different_folders_have_independent_predecessors(self):
        (self.mods / "Other Mod").mkdir()
        base, _ = self.record()
        other, _ = self.record(event="other", history=base, mod="Other Mod")
        latest, doc = self.record(event="fix", history=other, operation="merge")
        self.assertEqual([None, None, "base"], [e["previousEventId"] for e in doc["installations"]])
        self.assertEqual(2, len(self.state(latest)["mods"]))

    def test_duplicate_event_id_refuses_without_changing_history(self):
        base, _ = self.record()
        before = base.read_bytes()
        self.refuse("event id already exists", event="attempt", history=base, operation="merge", extra=("--id", "base"))
        self.assertEqual(before, base.read_bytes())

    def test_legacy_history_still_checks_but_is_not_guessed_into_operations(self):
        legacy = {"schemaVersion": 1, "kind": "installations", "installations": [
            {"mod": "Merged Mod", "date": "2026-01-01", "by": "user", "archive": {"file": "old.zip", "sha256": None},
             "verification": [], "unverified": "Unknown prior checks"}]}
        self.assertEqual([], records.check(legacy))
        path = write_json(self.root / "legacy.json", legacy)
        self.refuse("schema 2", history=path)
        result = run([sys.executable, "-E", "-s", SCRIPT, "state", "--history", path])
        self.assertEqual(2, result.returncode)
        self.assertEqual("", result.stdout)

    def test_empty_schema2_template_can_be_bound_to_an_instance(self):
        empty = records.template("installations")
        self.assertEqual(2, empty["schemaVersion"])
        path = write_json(self.root / "empty.json", empty)
        _, doc = self.record(history=path)
        self.assertEqual(str(self.instance), doc["instance"])

    def test_chain_checker_refuses_duplicate_reordered_or_cross_folder_links(self):
        base, _ = self.record()
        _, good = self.record(event="fix", history=base, operation="merge")
        mutations = [
            lambda d: d["installations"][1].update(id="base"),
            lambda d: d["installations"].reverse(),
            lambda d: d["installations"][1].update(previousEventId="not-an-event"),
            lambda d: d["installations"][1].update(previousEventId="fix"),
            lambda d: d["installations"][1].update(mod="Other folder"),
        ]
        for change in mutations:
            doc = copy.deepcopy(good)
            change(doc)
            self.assertTrue(records.check(doc))

    def test_schema2_rejects_missing_or_malformed_archive_and_event_fields(self):
        _, good = self.record()
        fields = ("id", "mod", "operation", "previousEventId", "priorStateUnknown", "choices", "archive")
        for key in fields:
            for value in (None, [], {}, 1):
                if key in ("previousEventId", "priorStateUnknown") and value is None:
                    continue
                with self.subTest(key=key, value=value):
                    doc = copy.deepcopy(good)
                    doc["installations"][0][key] = value
                    self.assertTrue(records.check(doc))
        for key in ("version", "sha256", "path", "versionSource", "nexusUnknownReason"):
            with self.subTest(key=key):
                doc = copy.deepcopy(good)
                del doc["installations"][0]["archive"][key]
                self.assertTrue(records.check(doc))

    def test_available_choices_cannot_claim_verified_archive_association(self):
        _, good = self.record(extra=("--ric-save", self.ric, "--choices-note", "observed"))
        good["installations"][0]["choices"]["association"]["status"] = "verified"
        self.assertTrue(any("caller-stated" in p for p in records.check(good)))

    def test_choice_archive_hash_must_not_contradict_the_event_archive(self):
        doc = records.template("installer-choices")
        doc["mods"]["Merged Mod"] = {"provenance": "archive-diff", "selected": [],
                                      "archive": {"file": "another.zip", "sha256": "0" * 64}, "ambiguity": None}
        source = write_json(self.root / "choices.json", doc)
        self.refuse("different or invalid archive hash", extra=("--choices", source, "--choices-note", "claimed association"))

    def test_event_dates_and_recording_timestamps_have_distinct_valid_formats(self):
        _, good = self.record()
        for key, value in (("date", "2026-12-01T12:00:00Z"), ("recordedAt", "2026-12-01Tnonsense"),
                           ("recordedAt", "2026-12-01T12:00:00")):
            with self.subTest(key=key, value=value):
                doc = copy.deepcopy(good)
                doc["installations"][0][key] = value
                self.assertTrue(records.check(doc))

    def test_published_record_does_not_report_failure_if_temp_cleanup_is_blocked(self):
        output = self.output("published")
        with patch.object(Path, "unlink", side_effect=PermissionError("temporary file busy")):
            ricimport.write_new(output, {"complete": True})
        self.assertEqual({"complete": True}, json.loads(output.read_text(encoding="utf-8")))

    def test_history_instance_or_mods_directory_mismatch_refuses(self):
        base, original = self.record()
        for key in ("instance", "modsDirectory"):
            doc = copy.deepcopy(original)
            doc[key] = str(self.root / "elsewhere")
            path = write_json(self.root / "foreign.json", doc)
            self.refuse("different " + key, event="foreign", history=path, operation="merge")

    def test_bad_inputs_and_output_locations_leave_no_record(self):
        self.refuse("could not be produced", archive=self.root / "missing.zip")
        self.refuse("folder inside", mod="../escape")
        self.refuse("folder inside", mod=str(self.mod))
        self.refuse("outside the mods directory", extra=("--out", self.mod / "new.json"))
        self.refuse("outside the RIC saves", extra=("--ric-save", self.ric, "--choices-note", "observed", "--out", self.ric.parent / "new.json"))
        self.ric.write_text("malformed JSON", encoding="utf-8")
        self.refuse("not usable JSON", extra=("--ric-save", self.ric, "--choices-note", "observed"))
        self.assertFalse((self.mod / "new.json").exists())
        self.assertFalse((self.ric.parent / "new.json").exists())

    def test_existing_output_is_never_overwritten(self):
        base, _ = self.record()
        before = base.read_bytes()
        result = run([sys.executable, "-E", "-s", SCRIPT, *self.args(history=base, operation="merge")])
        self.assertEqual(2, result.returncode)
        self.assertEqual(before, base.read_bytes())

    def test_archive_changes_during_recording_refuse_even_if_timestamp_is_restored(self):
        original = I.choice_snapshot

        def changed(*args):
            stat = self.archive.stat()
            self.archive.write_bytes(b"archive changed under recorder")
            os.utime(self.archive, ns=(stat.st_atime_ns, stat.st_mtime_ns))
            return original(*args)

        error = io.StringIO()
        with patch.object(I, "choice_snapshot", side_effect=changed), contextlib.redirect_stderr(error):
            result = I.main(self.args())
        self.assertEqual(2, result)
        self.assertIn("changed during recording", error.getvalue())
        self.assertFalse(self.output("base").exists())

    def test_archive_is_hashed_without_reading_all_bytes_into_memory(self):
        original = Path.read_bytes

        def small_inputs_only(path):
            if path == self.archive:
                raise AssertionError("archive must be streamed")
            return original(path)

        with patch.object(Path, "read_bytes", small_inputs_only), contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(0, I.main(self.args()))
        archive = json.loads(self.output("base").read_text(encoding="utf-8"))["installations"][0]["archive"]
        self.assertEqual(hashlib.sha256(original(self.archive)).hexdigest(), archive["sha256"])

    def test_state_can_be_written_as_a_new_json_result(self):
        base, _ = self.record()
        output = self.root / "state.json"
        result = run([sys.executable, "-E", "-s", SCRIPT, "state", "--history", base, "--out", output])
        self.assertEqual(0, result.returncode, result.stderr)
        doc = json.loads(output.read_text(encoding="utf-8"))
        self.assertEqual("installation-state", doc["kind"])
        self.assertEqual(hashlib.sha256(base.read_bytes()).hexdigest(), doc["historySource"]["sha256"])
        forbidden = self.mod / "state.json"
        result = run([sys.executable, "-E", "-s", SCRIPT, "state", "--history", base, "--out", forbidden])
        self.assertEqual(2, result.returncode)
        self.assertFalse(forbidden.exists())


if __name__ == "__main__":
    unittest.main()
